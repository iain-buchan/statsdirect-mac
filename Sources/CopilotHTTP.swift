import Foundation

/// Dispatch a single POST. Validate the response without surfacing tokens,
/// prompts, tenant details, service error bodies or browser query strings.
@MainActor protocol CopilotHTTP {
    func post(_ request: URLRequest, dispatched: () -> Void) async throws -> (Int, Data)
}

private final class NoCopilotRedirects: NSObject, URLSessionTaskDelegate {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

@MainActor final class CopilotNetwork: CopilotHTTP {
    private let session: URLSession
    init() {
        let config = URLSessionConfiguration.ephemeral
        config.httpShouldSetCookies = false
        config.httpCookieStorage = nil
        config.urlCredentialStorage = nil
        config.urlCache = nil
        config.timeoutIntervalForResource = 180
        session = URLSession(configuration: config, delegate: NoCopilotRedirects(), delegateQueue: nil)
    }
    deinit { session.invalidateAndCancel() }
    func post(_ request: URLRequest, dispatched: () -> Void) async throws -> (Int, Data) {
        try Task.checkCancellation()
        guard let url = request.url, url.scheme == "https", url.port == nil,
              url.host == "login.microsoftonline.com" || url.host == "workiq.svc.cloud.microsoft" else { throw CopilotFailure.connection }
        // Resume and record the hand-off on this same actor, with no suspension
        // between the caller's last consent/identity check and dispatch.
        let transfer = Transfer()
        return try await withTaskCancellationHandler {
            try Task.checkCancellation()
            return try await withCheckedThrowingContinuation { continuation in
                let task = session.dataTask(with:request) { data, response, error in
                    if (error as? URLError)?.code == .cancelled { continuation.resume(throwing:CancellationError()); return }
                    guard error == nil, let data, let http = response as? HTTPURLResponse, http.url == url else {
                        continuation.resume(throwing:CopilotFailure.connection); return
                    }
                    guard data.count <= 4_000_000 else { continuation.resume(throwing:CopilotFailure.invalidReply); return }
                    continuation.resume(returning:(http.statusCode, data))
                }
                transfer.task = task
                task.resume()
                dispatched()
            }
        } onCancel: { Task { @MainActor in transfer.task?.cancel() } }
    }
    @MainActor private final class Transfer { var task: URLSessionDataTask? }
}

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
            endpoint += "/" + component + "/chat"
        }
        var request = URLRequest(url: URL(string:endpoint)!,timeoutInterval:150)
        request.httpMethod = "POST"
        request.setValue("Bearer " + access, forHTTPHeaderField: "Authorization")
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = body
        return request
    }
    static func result(_ response: (Int,Data), creating: Bool) throws -> [String:Any] {
        switch response.0 {
        case 200: break
        case 201 where creating: break
        case 401: throw CopilotFailure.expired
        case 403, 404: throw CopilotFailure.denied
        case 413: throw CopilotFailure.size
        case 429: throw CopilotFailure.busy
        default: throw CopilotFailure.connection
        }
        guard let object = try? JSONSerialization.jsonObject(with: response.1) as? [String:Any] else { throw CopilotFailure.invalidReply }
        return object
    }
    static func answer(_ response: (Int,Data), conversation: String, question: String) throws -> String {
        let object = try result(response, creating: false)
        guard object["id"] as? String == conversation, let messages = object["messages"] as? [[String:Any]],
              messages.count >= 2, let text = messages.last?["text"] as? String, text.utf8.count <= 1_000_000,
              text != question, !text.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty else { throw CopilotFailure.invalidReply }
        return text
    }
}
