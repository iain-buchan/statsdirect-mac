import Foundation

struct CopilotIdentity {
    let grant: CopilotGrant
    let display: String
    let access: String
    let expires: Date

    /// Only used on the direct HTTPS response from our fixed v2 token endpoint.
    /// OIDC Core 3.1.3.7(6) permits the TLS server check here. Never accept an
    /// ID or access token from a redirect, the renderer or a saved identity.
    static func fromTokenResponse(_ data: Data, registration: CopilotRegistration, nonce: String?, previous: CopilotGrant?) throws -> Self {
        guard let value = try? JSONSerialization.jsonObject(with: data) as? [String:Any],
              (value["token_type"] as? String)?.lowercased() == "bearer",
              let access = value["access_token"] as? String, !access.isEmpty,
              access.rangeOfCharacter(from: .whitespacesAndNewlines) == nil,
              let refresh = (value["refresh_token"] as? String) ?? previous?.refresh, !refresh.isEmpty,
              let raw = value["id_token"] as? String, let lifetime = value["expires_in"] as? Int, lifetime > 0 else {
            throw CopilotFailure.invalidAccount
        }
        let parts = raw.split(separator: ".", omittingEmptySubsequences: false)
        guard parts.count == 3, parts.allSatisfy({ !$0.isEmpty }) else { throw CopilotFailure.invalidAccount }
        var encoded = parts[1].replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        encoded += String(repeating: "=", count: (4 - encoded.count % 4) % 4)
        let now = Date()
        guard let payload = Data(base64Encoded: encoded),
              let claims = try? JSONSerialization.jsonObject(with: payload) as? [String:Any],
              claims["iss"] as? String == "https://login.microsoftonline.com/\(registration.tenant)/v2.0",
              (claims["tid"] as? String)?.lowercased() == registration.tenant,
              (claims["aud"] as? String)?.lowercased() == registration.client,
              claims["azp"] == nil || (claims["azp"] as? String)?.lowercased() == registration.client,
              let exp = claims["exp"] as? Double, exp > now.timeIntervalSince1970,
              (claims["nbf"] as? Double ?? 0) <= now.timeIntervalSince1970 + 60,
              let subject = claims["sub"] as? String, !subject.isEmpty,
              let user = (claims["oid"] as? String)?.lowercased(), UUID(uuidString: user) != nil,
              user != "00000000-0000-0000-0000-000000000000",
              nonce == nil || claims["nonce"] as? String == nonce,
              previous == nil || previous?.user == user else { throw CopilotFailure.invalidAccount }
        let name = (claims["preferred_username"] as? String) ?? (claims["name"] as? String) ?? ""
        let display = String(name.unicodeScalars.filter { !CharacterSet.controlCharacters.contains($0) }.prefix(254))
        return Self(grant: .init(user: user, refresh: refresh), display: display, access: access,
                    expires: min(now.addingTimeInterval(TimeInterval(lifetime)), Date(timeIntervalSince1970: exp)))
    }
}

struct CopilotRequest {
    static let base = "https://workiq.svc.cloud.microsoft/rest/conversations"
    static func token(_ config: CopilotRegistration, parameters: [String:String]) -> URLRequest {
        var fields = parameters
        fields["client_id"] = config.client
        fields["scope"] = CopilotSignIn.scope
        let allowed = CharacterSet(charactersIn: "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~")
        let form = fields.map { key,value in key + "=" + (value.addingPercentEncoding(withAllowedCharacters: allowed) ?? "") }.joined(separator: "&")
        var request = URLRequest(url: URL(string:"https://login.microsoftonline.com/\(config.tenant)/oauth2/v2.0/token")!)
        request.httpMethod = "POST"
        request.httpBody = Data(form.utf8)
        request.setValue("application/x-www-form-urlencoded", forHTTPHeaderField: "Content-Type")
        return request
    }
    static func workIQ(_ access: String, conversation: String? = nil, body: Data = Data("{}".utf8)) throws -> URLRequest {
        var endpoint = base
        if let conversation {
            // Treat service ids as opaque single path components.
            let allowed = CharacterSet(charactersIn:"abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~")
            guard (1...1024).contains(conversation.utf8.count), ![".",".."].contains(conversation),
                  conversation.rangeOfCharacter(from:.controlCharacters) == nil,
                  let component = conversation.addingPercentEncoding(withAllowedCharacters:allowed) else { throw CopilotFailure.invalidReply }
            // The answer comes as server-sent events, each with the conversation as it then stands.
            endpoint += "/" + component + "/chatOverStream"
        }
        var request = URLRequest(url: URL(string:endpoint)!,timeoutInterval:150)
        request.httpMethod = "POST"
        request.setValue("Bearer " + access, forHTTPHeaderField: "Authorization")
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = body
        return request
    }
    /// Whether a 403's body is Work IQ's exhausted quota, by Windows' rule: at most 1,024 bytes, an object at the root, and
    /// exactly one "error" field whose value is the string QuotaExhausted. Every other field is ignored. A repeated "error"
    /// field is not trusted, whatever its values.
    static func quotaExhausted(_ body: Data) -> Bool {
        guard body.count <= 1024, let root = try? JSONSerialization.jsonObject(with:body) as? [String:Any],
              let code = root["error"] as? String, code == "QuotaExhausted" else { return false }
        return rootFields(body)?.filter { $0 == "error" }.count == 1
    }
    /// The names of the root object's fields as written, repeats included. JSONSerialization keeps one of a repeated name
    /// and does not say so. Nil when the text nests more than eight levels, as Windows' reader refuses it.
    private static func rootFields(_ body: Data) -> [String]? {
        let bytes = [UInt8](body)
        var names = [String](), depth = 0, quoted = false, escaped = false, wantsName = false, start = 0
        for (i,byte) in bytes.enumerated() {
            if quoted {
                if escaped { escaped = false }
                else if byte == 0x5C { escaped = true }
                else if byte == 0x22 {
                    quoted = false
                    guard depth == 1, wantsName else { continue }
                    wantsName = false
                    guard let name = try? JSONSerialization.jsonObject(with:Data(bytes[start...i]),options:.fragmentsAllowed) as? String
                    else { return nil }
                    names.append(name)
                }
                continue
            }
            switch byte {
            case 0x22: quoted = true; start = i
            case 0x7B, 0x5B:
                depth += 1
                if depth > 8 { return nil }
                if depth == 1 { wantsName = byte == 0x7B }
            case 0x7D, 0x5D: depth -= 1
            case 0x2C: if depth == 1 { wantsName = true }
            default: break
            }
        }
        return names
    }
    static func result(_ response: (Int,Data), creating: Bool) throws -> [String:Any] {
        switch response.0 {
        case 200: break
        case 201 where creating: break
        case 401: throw CopilotFailure.expired
        case 403:
            // A 403 has several causes. Only Work IQ's exact code names an exhausted quota (Windows CopilotClient.Chat.cs,
            // QuotaExhaustedAsync). The reply recorded on 21 December 2026 is {"error":"QuotaExhausted","message":"..."}.
            // Only the code is read: the server's text is never shown or kept, and a word in it is never taken for a code.
            throw quotaExhausted(response.1) ? CopilotFailure.quota : CopilotFailure.denied
        case 404: throw CopilotFailure.denied
        case 413: throw CopilotFailure.size
        case 429: throw CopilotFailure.busy
        default: throw CopilotFailure.unavailable
        }
        guard let object = try? JSONSerialization.jsonObject(with: response.1) as? [String:Any] else { throw CopilotFailure.invalidReply }
        return object
    }
}

/// A reply from Work IQ's chatOverStream as it arrives. Microsoft's page ("copilotConversation: chatOverStream", read
/// 18 December 2026) and a real exchange (Windows, 18 December 2026) agree on what matters here: the data of every event
/// is the whole conversation as it then stands, never a piece to add. While Copilot writes, an event counts no turn and
/// holds one message, the answer so far; the last event counts the turn and holds the question and then the answer. So
/// the newest answer replaces the one shown and nothing is added to it, and the question that comes back is never shown.
/// The stream has no mark of its own for its end: a reply is whole only when the stream ended with no error and its
/// last event is that last kind.
/// Every rule here is the one StatsDirect for Windows applies to the same stream (CopilotClient.Chat.cs, StreamAsync and
/// Answer), so that one stream gives one result on both.
struct CopilotReplyStream {
    private struct Conversation {
        var turns: Int?
        /// The text of each message, where it has one.
        var texts: [String?]?
    }
    let conversation: String
    /// What was sent: the guidance, the material and the question, as UTF-16 units, which is how Windows compares it.
    private let prompt: [UInt16]
    private let expectedTurn: Int
    // Every update repeats the text so far, so a stream is far larger than its answer: about 500 times, for an answer of
    // 2,600 characters. The time allowed, not this size, is what ends a long answer.
    private var events = ServerSentEvents(streamLimit:1_073_741_824,eventLimit:4_194_304)
    private var newest: Conversation?
    /// The answer so far.
    private(set) var text = ""

    init(conversation: String, prompt: String, expectedTurn: Int = 1) {
        self.expectedTurn = expectedTurn
        self.conversation = conversation
        self.prompt = Array(prompt.utf16)
    }
    /// Takes the next piece of the body. Of the events that it completed, the newest alone says what the answer now is.
    mutating func take(_ piece: Data) throws {
        do {
            let arrived = try events.take(piece)
            for event in arrived { newest = try read(event) }
            if !arrived.isEmpty, let newest, let answer = answer(newest,complete:false) { text = answer }
        }
        catch is ServerSentEventsFailure { throw CopilotFailure.invalidReply }
        catch is StreamJSON.Mismatch { throw CopilotFailure.invalidReply }
    }
    /// The body ended with no error from the network: the whole answer, or the reason there is none. The stream has no
    /// closing event. A turn is complete when the stream ends after the event that counts the turn, which holds the
    /// question and then the answer; one that ends on an update was cut short, and what it showed is not an answer.
    func finish() throws -> String {
        guard let newest, newest.turns == expectedTurn else { throw CopilotFailure.interrupted }
        guard let texts = newest.texts, texts.count >= 2, let answer = answer(newest,complete:true) else { throw CopilotFailure.invalidReply }
        return answer
    }
    /// Work IQ can label both the question that comes back and the answer as a response message. The answer is the last
    /// message. The question is never an answer: not whole, not as the service may have reworded its line ends, and, while
    /// the answer is still arriving, not a beginning of it either.
    private func answer(_ conversation: Conversation, complete: Bool) -> String? {
        guard let text = conversation.texts?.last ?? nil, !StreamText.isBlank(text) else { return nil }
        let units = Array(text.utf16)
        if units == prompt || units.starts(with:prompt.prefix(64)) { return nil }
        return !complete && prompt.starts(with:units) ? nil : text
    }
    private func read(_ event: ServerSentEvent) throws -> Conversation {
        guard let value = try? JSONSerialization.jsonObject(with:event.data) as? [String:Any] else { throw CopilotFailure.invalidReply }
        let id = try StreamJSON.string(value,"id"), turns = try StreamJSON.integer(value,"turnCount")
        let texts = try StreamJSON.list(value,"messages")?.map { message -> String? in
            if message is NSNull { return nil }
            guard let message = message as? [String:Any] else { throw StreamJSON.Mismatch() }
            return try StreamJSON.string(message,"text")
        }
        // Work IQ's updates count zero even on a follow-up. A counted event must
        // close exactly our turn, never an earlier reply or a skipped turn.
        guard id == conversation, turns == nil || turns == 0 || turns == expectedTurn else { throw CopilotFailure.invalidReply }
        return Conversation(turns:turns,texts:texts)
    }
}
