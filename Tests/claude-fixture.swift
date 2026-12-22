import Cocoa
import WebKit

/// No secret, network service or real Keychain item. Test values use a repeated
/// synthetic suffix so they cannot be confused with working developer keys.
@MainActor final class ClaudeTestStore: ClaudeCredentials {
    var value: ClaudeCredential?
    var writes = 0
    var unavailable = false
    func load() throws -> ClaudeCredential? {
        if unavailable { throw ClaudeFailure.storage }
        return value
    }
    func store(_ value: ClaudeCredential?, replacing expected: UUID?) throws {
        guard self.value?.revision == expected else { throw ClaudeFailure.changed }
        try store(value)
    }
    func store(_ value: ClaudeCredential?) throws {
        guard !unavailable else { throw ClaudeFailure.storage }
        self.value = value
        writes += 1
    }
    var pin: (recipient: String, model: String)?
    func pinnedModel() -> (recipient: String, model: String)? { pin }
    func pinModel(recipient: String, model: String) { pin = (recipient,model) }
}

@MainActor final class ClaudeTestTransport: AIProviderHTTP {
    static let a = "sk-ant-api03-" + String(repeating:"fixtureA",count:5)
    static let b = "sk-ant-api03-" + String(repeating:"fixtureB",count:5)
    var requests = [URLRequest]()
    var messages = [[String:Any]]()
    var status = 200
    var reason = "end_turn"
    var catalogue = ["claude-opus-fixture","claude-sonnet-new","claude-haiku-older","claude-sonnet-old"]
    var extraModels: [[String:Any]] = []
    var page = false
    var loop = false
    var hook: (() async throws -> Void)?
    var response = "Claude fixture answer"
    var blockType = "text"
    var json: [String:Any] {
        guard let rows = messages.last?["messages"] as? [[String:String]], let raw = rows.first?["content"],
              let value = try? JSONSerialization.jsonObject(with:Data(raw.utf8)) as? [String:Any] else { return [:] }
        return value
    }
    func send(_ request: URLRequest, dispatched: () -> Void) async throws -> (Int,Data) {
        guard let url = request.url, url.host == "api.anthropic.com",url.scheme == "https",
              request.value(forHTTPHeaderField:"anthropic-version") == "2026-10-21",
              ["Bearer "+Self.a,"Bearer "+Self.b].contains(request.value(forHTTPHeaderField:"Authorization")),
              !url.absoluteString.contains("sk-ant") else { throw ClaudeFailure.denied }
        requests.append(request)
        dispatched()
        if let run = hook { hook = nil; try await run() }
        if status != 200 {
            return (status,try JSONSerialization.data(withJSONObject:["error":["message":"PRIVATE_CLAUDE_DETAIL "+Self.a]]))
        }
        if url.path == "/v1/models" {
            guard request.httpMethod == "GET", request.httpBody == nil, url.query?.hasPrefix("limit=100") == true else {
                throw ClaudeFailure.noModels
            }
            let first = page && (loop || url.query?.contains("after_id=") == false)
            let ids = first ? ["claude-haiku-page1"] : catalogue
            var data: [[String:Any]] = ids.map { (id: String) -> [String:Any] in
                ["id":id,"display_name":"Claude " + id,"type":"model","lifecycle":"active","line":String(id.split(separator:"-")[1])]
            }
            data += extraModels
            data += [["id":"claude-sonnet-retired","type":"model","lifecycle":"retired"],["id":"other-model","type":"model"]]
            return (200,try JSONSerialization.data(withJSONObject:["data":data,"has_more":first,"last_id":"next"]))
        }
        // A question no longer comes this way: its answer is a stream of events.
        throw ClaudeFailure.incomplete
    }

    /// The stream in place of the usual one, for a check of one rule: whole events, as `event(_:_:)` writes them.
    var events: [String]?
    /// Where the body is cut into the pieces that arrive: by default unevenly, through lines, events and characters.
    var cut: (Data) -> [Data] = SyntheticStream.uneven
    /// Runs before each piece, and once more at the end of the stream: a delay, a wait for the check, or a failed connection.
    var beforePiece: ((Int) async throws -> Void)?
    /// A 200 reply that is not a stream of events.
    var whole: Data?
    /// A network layer that goes on handing pieces over after Stop.
    var late = false
    /// The streams on their way.
    var active = 0
    static func event(_ type: String, _ fields: [String:Any] = [:], name: String? = nil) -> String {
        var object = fields
        object["type"] = type
        let json = String(decoding:try! JSONSerialization.data(withJSONObject:object,options:[.sortedKeys]),as:UTF8.self)
        return "event: \(name ?? type)\ndata: \(json)\n\n"
    }
    static func delta(_ text: String, index: Int = 1) -> String {
        event("content_block_delta",["index":index,"delta":["type":"text_delta","text":text]])
    }
    static let start = event("message_start",["message":["id":"msg_fixture","type":"message","role":"assistant","content":[Any](),
        "model":"claude-fixture","stop_reason":NSNull(),"stop_sequence":NSNull(),"usage":["input_tokens":25,"output_tokens":1]] as [String:Any]])
    /// The thinking that a real reply opens with (Windows' exchange of 18 December 2026): never text for the reader.
    static let thinking = [event("content_block_start",["index":0,"content_block":["type":"thinking","thinking":"","signature":""]]),
        event("ping"),
        event("content_block_delta",["index":0,"delta":["type":"thinking_delta","thinking":"PRIVATE_THOUGHT"]]),
        event("content_block_delta",["index":0,"delta":["type":"signature_delta","signature":"PRIVATE_SIGNATURE"]]),
        event("content_block_stop",["index":0])]
    static func end(_ reason: String) -> [String] {
        [event("message_delta",["delta":["stop_reason":reason,"stop_sequence":NSNull()] as [String:Any],"usage":["output_tokens":15]]),event("message_stop")]
    }
    /// The answer as Claude sends it: thinking first, then the text a few characters at a time, then the reason it stopped.
    var usual: [String] {
        var out = [Self.start] + Self.thinking
        if blockType == "text" {
            out.append(Self.event("content_block_start",["index":1,"content_block":["type":"text","text":""]]))
            out += SyntheticStream.parts(response,of:14).map { Self.delta($0) }
        } else {
            out.append(Self.event("content_block_start",["index":1,"content_block":["type":blockType,"id":"toolu_fixture","name":"fixture","input":[String:Any]()] as [String:Any]]))
        }
        return out + [Self.event("content_block_stop",["index":1])] + Self.end(reason)
    }
    func stream(_ request: URLRequest, dispatched: () -> Void, piece: @MainActor (Data) throws -> Bool) async throws -> (Int,Data)? {
        guard let url = request.url, url.host == "api.anthropic.com",url.scheme == "https",
              request.value(forHTTPHeaderField:"anthropic-version") == "2026-10-21",
              ["Bearer "+Self.a,"Bearer "+Self.b].contains(request.value(forHTTPHeaderField:"Authorization")),
              !url.absoluteString.contains("sk-ant") else { throw ClaudeFailure.denied }
        requests.append(request)
        dispatched()
        active += 1
        defer { active -= 1 }
        if let run = hook { hook = nil; try await run() }
        if status != 200 {
            return (status,try JSONSerialization.data(withJSONObject:["error":["message":"PRIVATE_CLAUDE_DETAIL "+Self.a]]))
        }
        guard url.path == "/v1/messages", request.httpMethod == "POST", let bytes = request.httpBody,
              let input = try JSONSerialization.jsonObject(with:bytes) as? [String:Any], input["stream"] as? Bool == true,
              !String(decoding:bytes,as:UTF8.self).contains("sk-ant-") else { throw ClaudeFailure.incomplete }
        messages.append(input)
        if let whole { return (200,whole) }
        let text: String = (events ?? usual).joined()
        return try await SyntheticStream.send(Data(text.utf8),cut:cut,before:beforePiece,late:late,to:piece)
    }
}

@MainActor enum ClaudeChecks {
    typealias Fixture = ClaudeTestTransport
    static func check(_ condition: Bool, _ message: String) throws { try CopilotChecks.check(condition,"Claude: " + message) }
    static func wait(_ message: String, _ condition: () async -> Bool) async throws { try await CopilotChecks.wait("Claude " + message,condition) }

    // Synthetic UI only. The key field is empty in the captured setup sheet.
    static func render(_ window: NSWindow, _ name: String) throws {
        guard let directory = ProcessInfo.processInfo.environment["STATSDIRECT_TEST_RENDER_DIR"],
              let content = window.contentView else { return }
        content.layoutSubtreeIfNeeded()
        guard let bitmap = content.bitmapImageRepForCachingDisplay(in:content.bounds) else { throw ClaudeFailure.incomplete }
        content.cacheDisplay(in:content.bounds,to:bitmap)
        let output = URL(fileURLWithPath:directory).appendingPathComponent(name + ".png")
        try bitmap.representation(using:.png,properties:[:])?.write(to:output)
    }

    // Optional local integration check. This driver is assigned a fresh random
    // bundle identifier. Never run this part in an installed app or in CI.
    static func checkKeychain() throws {
        guard Bundle.main.bundleIdentifier?.hasPrefix("com.statsdirect.viewer.scriptaitest.") == true,
              let executable = Bundle.main.executableURL else { throw ClaudeFailure.storage }
        let claude = ClaudeKeychain(), copilot = CopilotKeychain(), registration = CopilotRegistration.organisation
        let initialClaude = try claude.load(), initialMicrosoft = try copilot.load(registration)
        guard initialClaude == nil, initialMicrosoft == nil else { throw ClaudeFailure.storage }
        defer {
            try? claude.store(nil,replacing:claude.load()?.revision)
            try? copilot.store(nil,for:registration,replacing:copilot.load(registration)?.revision)
        }
        let first = ClaudeCredential(key:Fixture.a,model:"claude-sonnet-new")
        let next = ClaudeCredential(key:Fixture.b,model:"claude-haiku-older")
        let microsoft = CopilotGrant(user:"example",refresh:"synthetic-refresh")
        try claude.store(first,replacing:nil)
        try copilot.store(microsoft,for:registration,replacing:nil)
        try claude.store(next,replacing:first.revision)
        do { try claude.store(first,replacing:first.revision); throw ClaudeFailure.incomplete }
        catch ClaudeFailure.changed { try check(try claude.load() == next,"the Keychain rejects a stale update") }
        do { try claude.store(nil,replacing:first.revision); throw ClaudeFailure.incomplete }
        catch ClaudeFailure.changed { try check(try claude.load() == next,"the Keychain rejects a stale removal") }
        do { try claude.store(first,replacing:nil); throw ClaudeFailure.incomplete }
        catch ClaudeFailure.changed { try check(try claude.load() == next,"the Keychain rejects a duplicate first save") }
        let child = Process()
        child.executableURL = executable
        child.arguments = ["--read-synthetic-keychain"]
        try child.run()
        child.waitUntilExit()
        try check(child.terminationStatus == 0,"a second process restored both synthetic Keychain entries and the new model")
        try claude.store(nil,replacing:next.revision)
        let stillMicrosoft = try copilot.load(registration)
        try check(stillMicrosoft?.user == "example","deleting an API key leaves the synthetic Microsoft grant intact")
        try copilot.store(nil,for:registration,replacing:microsoft.revision)
        let removedClaude = try claude.load(), removedMicrosoft = try copilot.load(registration)
        try check(removedClaude == nil && removedMicrosoft == nil,"both isolated Keychain entries were removed")
    }
    static func checkRestoredEntries() throws {
        guard Bundle.main.bundleIdentifier?.hasPrefix("com.statsdirect.viewer.scriptaitest.") == true,
              let saved = try ClaudeKeychain().load(), saved.key == Fixture.b, saved.model == "claude-haiku-older",
              let microsoft = try CopilotKeychain().load(.organisation), microsoft.user == "example", microsoft.refresh == "synthetic-refresh"
        else { throw ClaudeFailure.storage }
    }

    static func protocolChecks() async throws {
        let store = ClaudeTestStore(), service = Fixture()
        var allowed = true
        let secret = Data(repeating:11,count:32)
        func make() -> ClaudeClient {
            ClaudeClient(store:store,http:service,secret:secret,permitted:{allowed})
        }
        let c = make()
        let policy = AIProviderPolicy(managed:["AIProvider":"Claude"],preferred:.copilot)
        try check(policy.locked && policy.allows(.claude) && !policy.allows(.copilot) && !policy.allows(.chatGPT),"Claude-only policy")
        try check(AIProviderPolicy(managed:["AIProvider":"Claude"],preferred:.claude,disabled:true).blocked,"global restriction wins")
        try await c.verify()
        try check(service.requests.isEmpty && c.recipient == nil,"no saved key makes no request")
        let long = String(repeating:"x",count:45)
        for (pasted, reason) in [("sk-ant-admin01-"+long,ClaudeFailure.notDeveloperKey),("sk-ant-api01-"+long,.notDeveloperKey),("SK-ANT-OAT01-"+long,.notDeveloperKey),
                                 ("sk-ant-api03-R2D...igAA",.shortenedKey),("sk-ant-api03-••••••••••••",.shortenedKey),("StatsDirect",.key),("sk-ant-api03-x",.key),
                                 (Fixture.a+" "+Fixture.b,.extraText),(Fixture.a+"\nnotes",.extraText)] {
            do { _ = try ClaudeClient.developerKey(in:pasted); throw ClaudeFailure.incomplete }
            catch let error as ClaudeFailure { try check(error == reason && error.localizedDescription.contains("ey"),"what is wrong with a pasted key is said (\(reason))") }
        }
        for pasted in [Fixture.a," \(Fixture.a)\r\n","\"\(Fixture.a)\"","export ANTHROPIC_API_KEY=\"\(Fixture.a)\"","Bearer "+Fixture.a] {
            let key = try ClaudeClient.developerKey(in:pasted)
            try check(key == Fixture.a,"the key alone is taken from what was pasted")
        }
        try check(ClaudeClient.isDeveloperKey("sk-ant-api04-"+long),"a later kind of developer key is left for Anthropic to judge")
        for bad in ["","sk-ant-api03-x","sk-ant-admin01-"+String(repeating:"x",count:50),
                    "sk-ant-api01-"+String(repeating:"x",count:40),"sk-ant-oat01-"+String(repeating:"x",count:45),
                    Fixture.a+"\r\nHeader: bad", Fixture.a+" ",Fixture.a+"😅"] {
            do { try await c.verify(bad); throw ClaudeFailure.incomplete }
            catch ClaudeFailure.key { try check(service.requests.isEmpty && store.value == nil,"malformed or privileged key rejected locally") }
        }
        allowed = false
        do { try await c.verify(Fixture.a); throw ClaudeFailure.incomplete }
        catch ClaudeFailure.changed { try check(service.requests.isEmpty,"no verification while prohibited") }
        allowed = true
        service.page = true
        try await c.verify(Fixture.a)
        guard let a = c.recipient else { throw ClaudeFailure.changed }
        try check(service.requests.count == 2 && service.messages.isEmpty && store.writes == 1,"verification paginates with GET, no message sent")
        try check(c.models.count == 5 && c.selected?.id == "claude-sonnet-new","newest Sonnet, even when a Haiku appears first")
        try check(!a.contains(Fixture.a) && !a.contains("fixture") && a.hasPrefix("claude:"),"opaque recipient key")
        try c.choose("claude-haiku-older")
        var fresh = make()
        try await fresh.verify()
        try check(fresh.recipient == a && fresh.selected?.id == "claude-haiku-older","restores same key and per-key model")
        // A real Claude test, 17 December 2026: a question sent as a pane opened came back as "Claude is no longer connected".
        let connected = service.requests.count
        var interruptions = 0
        fresh.changed = { if fresh.isChecking || fresh.recipient != a { interruptions += 1 } }
        async let opening: Void = fresh.verify()
        try await opening
        try check(service.requests.count == connected && interruptions == 0 && fresh.recipient == a && fresh.snapshot().state == .connected,
                  "a connected key stays connected when a pane opens, with no request")
        fresh.changed = {}
        service.loop = true
        do { try await fresh.verify(Fixture.b); throw ClaudeFailure.changed }
        catch ClaudeFailure.incomplete { try check(store.value?.key == Fixture.a && fresh.recipient == a,"invalid catalogue never replaces the working key") }
        service.loop = false; service.page = false
        service.status = 401
        do { try await fresh.verify(Fixture.b); throw ClaudeFailure.incomplete }
        catch let error as ClaudeFailure {
            try check(error == .denied && !error.localizedDescription.contains("PRIVATE_CLAUDE_DETAIL") && !error.localizedDescription.contains(Fixture.a) &&
                      store.value?.key == Fixture.a,"verification failure is safe and keeps the working key")
        }
        for (status,retry) in [(429,true),(500,true),(504,true),(529,true),(401,false),(402,false),(403,false)] {
            service.status = status
            fresh = make()   // a restart: a connected key is not checked again
            do { try await fresh.verify(); throw ClaudeFailure.changed }
            catch let error as ClaudeFailure {
                try check(error != .changed && fresh.snapshot().state == (retry ? .offline : .signedOut) && fresh.hasKey && fresh.recipient == nil &&
                          store.value?.key == Fixture.a,"a saved key answered with HTTP \(status) is kept and offers \(retry ? "Retry" : "a change of key")")
            }
        }
        service.status = 200
        service.catalogue = ["claude-haiku-current"]
        try await fresh.verify()
        try check(fresh.recipient == a && fresh.selected?.id == "claude-haiku-current" && store.value?.model == "claude-haiku-older" &&
                  fresh.modelNotice == "Your previous Claude model is unavailable. The current choice is Claude claude-haiku-current.",
                  "a withdrawn model is replaced for now, as on Windows, and the change is said")
        try fresh.choose("claude-haiku-current")
        try check(fresh.modelNotice == nil && store.value?.model == "claude-haiku-current","choosing a model ends the notice")
        let usual = service.catalogue
        service.catalogue = ["claude-fable-5","claude-opus-5"]
        service.extraModels = [["id":"claude-sonnet-4","display_name":"Claude Sonnet 4","type":"model","lifecycle":"deprecated","created_at":"2025-05-14T00:00:00Z"],
                               ["id":"claude-haiku-4","display_name":"Claude Haiku 4","type":"model","created_at":"2025-10-01T00:00:00Z"],
                               ["id":"claude-haiku-5","display_name":"Claude Haiku 5","type":"model","created_at":"2026-08-01T00:00:00Z"],
                               ["id":"claude-unknown-1","display_name":"Claude Unknown","type":"model"]]
        let ordered = make()
        try await ordered.verify()
        try check(ordered.models.map(\.id) == ["claude-haiku-5","claude-haiku-4","claude-opus-5","claude-fable-5","claude-sonnet-4"],
                  "models in Windows' order: by family, the newest first, deprecated last, unknown families left out")
        service.catalogue = usual; service.extraModels = []
        try await fresh.verify(Fixture.b)
        guard let b = fresh.recipient else { throw ClaudeFailure.changed }
        try check(a != b && fresh.selected?.id == "claude-haiku-current","different key, different recipient, Haiku fallback")
        var deliveries = 0
        let context = ApprovedAIContext(delivered:{ deliveries += 1 })
        func send() async throws -> ChatGPTTutor.Reply {
            try await fresh.ask(expected:b,context:context,prompt:("GUIDANCE","QUESTION"))
        }
        let answer = try await send()
        try check(answer.text == service.response && !answer.text.contains("PRIVATE_THOUGHT"),"only complete visible text returned")
        let message = service.messages[0]
        try check(message["max_tokens"] as? Int == 16_000 && message["tools"] == nil &&
                  message["model"] as? String == "claude-haiku-current" && (message["messages"] as? [[String:String]])?.count == 1,
                  "one fresh request, explicit model, no web or tools")
        for reason in ["max_tokens","tool_use","pause_turn","refusal","model_context_window_exceeded"] {
            service.reason = reason
            service.response = "partial\n" + String(repeating:"\u{60}",count:3) + "r\nx <- 1\n" + String(repeating:"\u{60}",count:3)
            do { _ = try await send(); throw ClaudeFailure.changed }
            catch let error as ClaudeFailure {
                // A limit is named, so that the person knows to ask for less. The partial answer is never returned.
                let limited = ["max_tokens","model_context_window_exceeded"].contains(reason)
                try check(error == (limited ? .limit : reason == "refusal" ? .refused : .incomplete),"no R actions after \(reason), and the right reason")
            }
        }
        try check(service.requests.last?.timeoutInterval == 600 && service.requests.first(where:{ $0.httpMethod == "GET" })?.timeoutInterval == 60 &&
                  AIProviderNetwork.longestWait(.claude) == 600 && AIProviderNetwork.longestWait(.copilot) == 180,
                  "an answer may take ten minutes, the model list one, and Copilot's limit is unchanged")
        service.reason = "end_turn"; service.blockType = "tool_use"
        do { _ = try await send(); throw ClaudeFailure.changed }
        catch ClaudeFailure.incomplete { try check(true,"tool block rejected") }
        service.blockType = "text"
        for (status,reason) in [(400,ClaudeFailure.request),(402,.billing),(403,.permission),(404,.model),(413,.large),(429,.rate),(504,.timeout),(529,.busy),(500,.unavailable)] {
            service.status = status
            let start = service.requests.count
            do { _ = try await send(); throw ClaudeFailure.changed }
            catch let error as ClaudeFailure {
                try check(error == reason && fresh.recipient == b && service.requests.count == start + 1 && !error.localizedDescription.contains("PRIVATE_CLAUDE_DETAIL") &&
                          !error.localizedDescription.contains(Fixture.a),"HTTP \(status) no retry or raw server message")
            }
        }
        service.status = 200
        service.hook = { allowed = false }
        do { _ = try await send(); throw ClaudeFailure.changed }
        catch let error as AIRecipientChanged { try check(error.sent && deliveries == 17,"policy change discards late response, retains dispatch count") }
        allowed = true
        try await fresh.verify()
        try check(fresh.recipient == b && store.value != nil,"restored before simulating removal at dispatch")
        let noSend = service.requests.count
        let stale = ApprovedAIContext(validate:{ store.value = nil })
        do { _ = try await fresh.ask(expected:b,context:stale,prompt:("x","y")); throw ClaudeFailure.incomplete }
        catch let error as AIRecipientChanged { try check(!error.sent && store.value == nil && service.requests.count == noSend,"key removed by another process cannot receive a pending message") }
        try await c.verify()
        var interrupted = false
        service.hook = { interrupted = true; allowed = false }
        do { try await c.verify(Fixture.a); throw ClaudeFailure.incomplete }
        catch ClaudeFailure.changed { try check(interrupted && store.value == nil,"policy during verification prevents a late key save") }
        try check(!UserDefaults.standard.dictionaryRepresentation().description.contains(Fixture.a),"no key in preferences")
        try await effortChecks()
        try await raceChecks()
    }

    /// Claude's reasoning effort, as Windows 5.4.4 has it (release/5.4.4 at 856d1b21: ClaudeEffort.cs and
    /// ClaudeTransportChecks.cs): the levels each model's list offers, a level sent only when it was chosen, the larger
    /// limit only at the two highest and never above the model's own, and the choice kept with its model and key.
    static func effortChecks() async throws {
        func entries(_ json: String) throws -> [[String:Any]] {
            guard let page = try JSONSerialization.jsonObject(with:Data(json.utf8)) as? [String:Any],
                  let data = page["data"] as? [[String:Any]] else { throw ClaudeFailure.incomplete }
            return data
        }
        let store = ClaudeTestStore(), service = Fixture()
        service.catalogue = []
        func make() -> ClaudeClient { ClaudeClient(store:store,http:service,secret:Data(repeating:12,count:32),permitted:{ true }) }
        // Windows' four entries: only levels and limits in the documented form count, and nothing unexpected fails the list.
        service.extraModels = try entries(#"""
            {"data":[
            {"type":"model","id":"claude-sonnet-4-6","display_name":"Claude Sonnet 4.6","line":"sonnet","max_tokens":64000,
             "capabilities":{"effort":{"supported":true,"low":{"supported":true},"medium":{"supported":false},"high":{"supported":true},"xhigh":null,"max":{"supported":true},"ultra":{"supported":true}}}},
            {"type":"model","id":"claude-haiku-4-5","display_name":"Claude Haiku 4.5","line":"haiku","max_tokens":1.5,
             "capabilities":{"effort":{"supported":false,"low":{"supported":true},"high":{"supported":true}}}},
            {"type":"model","id":"claude-opus-z","display_name":"Claude Opus Z","line":"opus","max_tokens":"64000","capabilities":"unexpected"},
            {"type":"model","id":"claude-opus-y","display_name":"Claude Opus Y","line":"opus","capabilities":{"effort":{"supported":"true","low":{"supported":1},"high":{"supported":true}}}}
            ],"has_more":false}
            """#)
        let reader = make()
        try await reader.verify(Fixture.a)
        let first: ClaudeClient.Model? = reader.models.first { $0.id == "claude-sonnet-4-6" }
        let others: [ClaudeClient.Model] = reader.models.filter { $0.id != "claude-sonnet-4-6" }
        try check(reader.models.count == 4 && first?.efforts == ["low","high","max"] && first?.limit == 64_000 &&
                  others.allSatisfy { $0.efforts.isEmpty && $0.limit == nil },
                  "the levels each model accepts are read in order, and only levels and limits in the documented form, as on Windows")
        var limits = [Int?]()
        for raw in ["32000","0","-5","null","true","3000000000","\"64000\"","1.5"] {
            let entry = try JSONSerialization.jsonObject(with:Data(#"{"max_tokens":\#(raw)}"#.utf8)) as? [String:Any] ?? [:]
            limits.append(ClaudeClient.reasoning(entry).limit)
        }
        try check(limits == [32_000,nil,nil,nil,nil,nil,nil,nil],"a model's own limit is a whole number from 1 that fits 32 bits, as on Windows")
        try reader.remove()

        // Windows' list for the choices themselves.
        let windowsList = #"""
            {"data":[
            {"id":"claude-sonnet-y","type":"model","display_name":"Claude Sonnet Y","line":"sonnet","created_at":"2026-06-01T00:00:00Z","max_tokens":128000,"capabilities":{"effort":{"supported":true,"low":{"supported":true},"medium":{"supported":true},"high":{"supported":true},"xhigh":{"supported":true},"max":{"supported":true}}}},
            {"id":"claude-sonnet-old","type":"model","display_name":"Claude Sonnet Old","line":"sonnet","created_at":"2025-01-01T00:00:00Z","capabilities":{"effort":{"supported":false}}},
            {"id":"claude-haiku-x","type":"model","display_name":"Claude Haiku X","line":"haiku","max_tokens":32000,
             "capabilities":{"effort":{"supported":true,"low":{"supported":true},"medium":{"supported":true},"high":{"supported":true},"xhigh":null,"max":{"supported":true},"ultra":{"supported":true}}}}
            ],"has_more":false}
            """#
        service.extraModels = try entries(windowsList)
        let c = make()
        try await c.verify(Fixture.a)
        func sent(_ client: ClaudeClient) async throws -> [String:Any] {
            guard let recipient = client.recipient else { throw ClaudeFailure.changed }
            _ = try await client.ask(expected:recipient,context:ApprovedAIContext(delivered:{}),prompt:("GUIDANCE","QUESTION"))
            return service.messages.last ?? [:]
        }
        func level(_ body: [String:Any]) -> String? { (body["output_config"] as? [String:Any])?["effort"] as? String }
        let titles: [String] = c.effortModel?.efforts.map(\.title) ?? []
        let helps: [String] = c.effortModel?.efforts.map { $0.help ?? "" } ?? []
        try check(c.selected?.id == "claude-sonnet-y" && titles == ["Low","Medium","High","Extra high","Max"] &&
                  helps == ClaudeClient.effortLevels.map(\.help) && c.effortModel?.defaultEffortTitle == "Model default" && c.selectedEffort == nil,
                  "Claude offers the levels its model list gives, lowest first, and starts at the model's own default")
        var body = try await sent(c)
        try check(body["output_config"] == nil && body["max_tokens"] as? Int == 16_000 && body.count == 5,
                  "at the model's own default no level is sent and the response limit is as before")
        try c.chooseEffort("max")
        body = try await sent(c)
        try check(level(body) == "max" && (body["output_config"] as? [String:Any])?.count == 1 && body.count == 6 &&
                  body["model"] as? String == "claude-sonnet-y" && body["max_tokens"] as? Int == 64_000 &&
                  store.value?.effort == "max" && store.value?.model == "claude-sonnet-y",
                  "a chosen Max is saved with the key and model, and sent as the effort with the larger response limit")
        try c.choose("claude-sonnet-y")
        try check(c.selectedEffort == "max","choosing the same model again keeps its level")
        try c.choose("claude-sonnet-old")
        try check(c.effortModel == nil && c.selectedEffort == nil && store.value?.effort == nil,"a model whose list offers no choice of level has none")
        try c.choose("claude-sonnet-y")
        try check(c.effortModel != nil && c.selectedEffort == nil,"a model chosen again after another starts at its own default")
        try c.choose("claude-haiku-x")
        let haiku: [String] = c.effortModel?.efforts.map(\.title) ?? []
        try check(c.selectedEffort == nil && haiku == ["Low","Medium","High","Max"],
                  "another model starts at its own default and offers only its own levels, and none that StatsDirect does not know")
        do { try c.chooseEffort("xhigh"); throw ClaudeFailure.incomplete }
        catch ClaudeFailure.changed { try check(c.selectedEffort == nil && store.value?.effort == nil,"a level the model does not offer cannot be chosen") }
        try c.chooseEffort("max")
        body = try await sent(c)
        try check(level(body) == "max" && body["max_tokens"] as? Int == 32_000,"the larger limit never exceeds the model's own maximum")
        try c.chooseEffort("high")
        body = try await sent(c)
        try check(level(body) == "high" && body["max_tokens"] as? Int == 16_000,"a chosen High is sent with the usual limit")
        var restarted = make()
        try await restarted.verify()
        body = try await sent(restarted)
        try check(restarted.selected?.id == "claude-haiku-x" && restarted.selectedEffort == "high" && level(body) == "high",
                  "after a restart the chosen model keeps its level, and a question uses it")
        // The model no longer offers the saved level: its own default applies, with no notice, and nothing is sent.
        service.extraModels = try entries(windowsList.replacingOccurrences(of:#""high":{"supported":true},"xhigh":null"#,
                                                                           with:#""high":{"supported":false},"xhigh":null"#))
        restarted = make()
        try await restarted.verify()
        body = try await sent(restarted)
        let withdrawn: Bool = restarted.effortModel?.efforts.contains { $0.id == "high" } ?? true
        try check(restarted.selected?.id == "claude-haiku-x" && restarted.selectedEffort == nil && !withdrawn &&
                  restarted.modelNotice == nil && body["output_config"] == nil,
                  "a saved level the model no longer offers gives way to the model's default, with no notice, and is not sent")
        try restarted.choose("claude-haiku-x")
        try check(store.value?.model == "claude-haiku-x" && store.value?.effort == nil && restarted.selectedEffort == nil,
                  "choosing the same model again does not keep a level it no longer offers")
        try restarted.chooseEffort("low")
        try restarted.remove()
        try await restarted.verify(Fixture.a)
        try check(store.value?.model == "claude-haiku-x" && store.value?.effort == nil && restarted.selectedEffort == nil &&
                  restarted.modelNotice == nil && store.pin?.recipient == restarted.recipient && !(store.pin?.recipient.contains(Fixture.a) ?? true),
                  "removing the key keeps its model, under the key's opaque recipient alone, but not its level, as on Windows")
        try restarted.chooseEffort("low")
        try await restarted.verify(Fixture.b)
        body = try await sent(restarted)
        try check(store.value?.key == Fixture.b && restarted.selected?.id == "claude-sonnet-y" && restarted.selectedEffort == nil &&
                  body["output_config"] == nil,"another key does not inherit the first key's model or level")
        // Keys saved before there was a choice of level open at the model's own default; a saved level survives the keychain's form.
        let earlier = #"{"key":"\#(Fixture.a)","model":"claude-haiku-x","revision":"\#(UUID().uuidString)"}"#
        let old = try JSONDecoder().decode(ClaudeCredential.self,from:Data(earlier.utf8))
        let chosen = ClaudeCredential(key:Fixture.a,model:"claude-haiku-x",effort:"high")
        let back = try JSONDecoder().decode(ClaudeCredential.self,from:JSONEncoder().encode(chosen))
        try check(old.effort == nil && old.model == "claude-haiku-x" && back == chosen,"a key saved before this version opens at Model default")
        // The second key chose nothing, so the model kept is still the first key's. Once the list no longer offers it, the
        // first key added again opens at the first model and says so, as on Windows.
        try restarted.remove()
        service.extraModels = try entries(windowsList).filter { $0["id"] as? String != "claude-haiku-x" }
        try await restarted.verify(Fixture.a)
        try check(store.pin?.model == "claude-haiku-x" && restarted.selected?.id == "claude-sonnet-y" &&
                  restarted.modelNotice == "Your previous Claude model is unavailable. The current choice is Claude Sonnet Y.",
                  "a key added again whose model is no longer offered opens at the first model, and says so")
        service.extraModels = []
        try restarted.remove()
    }

    static func raceChecks() async throws {
        let secret = Data(repeating:6,count:32)
        let first = ClaudeCredential(key:Fixture.a,model:"claude-sonnet-new")
        let other = ClaudeCredential(key:Fixture.b,model:"claude-haiku-older")
        for target in [nil,other] as [ClaudeCredential?] {
            for httpCode in [200,401,503] {
                let store = ClaudeTestStore(), service = Fixture()
                store.value = first
                let client = ClaudeClient(store:store,http:service,secret:secret,permitted:{true})
                try await client.verify()
                service.status = httpCode
                service.hook = { try store.store(target) }
                do { try await client.verify(Fixture.b); throw ClaudeFailure.incomplete }
                catch ClaudeFailure.changed {
                    try check(store.value == target && store.writes == 1 && client.recipient == nil &&
                              client.hasKey == (target != nil) && client.models.isEmpty,
                              "a late verification (HTTP \(httpCode)) cannot undo a replacement or removal")
                }
                service.status = 200
                try await client.verify()
                try check(client.selected?.id == target?.model && (client.recipient != nil) == (target != nil),
                          "only the other window’s latest key and model can be restored")
            }
        }
        for removing in [true,false] {
            let shared = ClaudeTestStore(), server = Fixture()
            let stale = ClaudeClient(store:shared,http:server,secret:secret,permitted:{true})
            try await stale.verify(Fixture.a)
            let newer = ClaudeClient(store:shared,http:server,secret:secret,permitted:{true})
            try await newer.verify()
            try await newer.verify(Fixture.b)
            let saved = shared.value, before = server.requests.count
            do {
                if removing { try stale.remove() } else { try await stale.verify(Fixture.a) }
                throw ClaudeFailure.incomplete
            } catch ClaudeFailure.changed {
                try check(shared.value == saved && newer.recipient != nil && stale.recipient == nil &&
                          server.requests.count == before,"stale Change and Remove preserve another window’s key without a request")
            }
        }
        let store = ClaudeTestStore(), service = Fixture()
        let client = ClaudeClient(store:store,http:service,secret:secret,permitted:{true})
        try await client.verify(Fixture.a)
        guard let recipient = client.recipient else { throw ClaudeFailure.changed }
        service.hook = { client.cancelSetup() }
        do { try await client.verify(Fixture.b); throw ClaudeFailure.incomplete }
        catch ClaudeFailure.changed {
            try check(store.value?.key == first.key && store.value?.model == first.model && client.recipient == recipient && !client.isChecking,"cancelled verification keeps the earlier key")
        }
        let prior = service.requests.count
        do {
            _ = try await client.ask(expected:recipient,context:.init(),prompt:("Help","Question " + Fixture.a))
            throw ClaudeFailure.incomplete
        } catch ClaudeFailure.privateKey { try check(service.requests.count == prior,"a key pasted into a prompt is never dispatched") }
        service.hook = { try store.store(other) }
        do {
            _ = try await client.ask(expected:recipient,context:.init(),prompt:("Help","Question"))
            throw ClaudeFailure.incomplete
        } catch let e as AIRecipientChanged {
            try check(e.sent && client.recipient == nil && store.value == other,"key replaced during a question discards the outdated answer")
        }
        try await client.verify()
        store.value = nil
        do { try client.choose("claude-sonnet-new"); throw ClaudeFailure.incomplete }
        catch ClaudeFailure.changed { try check(store.value == nil && client.recipient == nil,"stale model choice cannot restore a removed credential") }
        try await client.verify(Fixture.a)
        service.hook = { try store.store(other); throw URLError(.cannotConnectToHost) }
        let restarted = ClaudeClient(store:store,http:service,secret:secret,permitted:{true})
        do { try await restarted.verify(); throw ClaudeFailure.incomplete }
        catch ClaudeFailure.changed { try check(store.value == other && restarted.recipient == nil,"late restore failure keeps newer key and clears old recipient") }
        try await client.verify()
        store.unavailable = true
        do { try await client.verify(); throw ClaudeFailure.incomplete }
        catch ClaudeFailure.storage { try check(client.recipient == nil,"unavailable Keychain blocks the old identity") }
        store.unavailable = false
        try await client.verify()
        guard let restored = client.recipient else { throw ClaudeFailure.changed }
        service.hook = { client.cancelReply(); try Task.checkCancellation() }
        do {
            _ = try await client.ask(expected:restored,context:.init(),prompt:("Help","Cancel me"))
            throw ClaudeFailure.incomplete
        } catch is CancellationError {
            try check(client.recipient == restored && !client.isBusy,"Stop leaves the valid key usable")
        }
        service.hook = nil
        service.response = Fixture.b
        do {
            _ = try await client.ask(expected:restored,context:.init(),prompt:("Help","Question"))
            throw ClaudeFailure.changed
        } catch ClaudeFailure.incomplete { try check(true,"no credential echoed into the chat") }
        let huge = String(repeating:"🧪",count:50_001)
        do {
            _ = try ApprovedAIContext.prompt(provider:.claude,question:"Test",purpose:.worksheet,
                    messages:[],instructions:"",reference:huge,notes:[],snapshots:[])
            throw ClaudeFailure.incomplete
        } catch AIDataFailure.size { try check(true,"message size measured in UTF-8 bytes before send") }
    }


    static func verifyLearningReplay(_ viewer: Viewer,_ doc: Document) throws {
        let saved = doc.learningState, contexts = doc.learningRContexts
        defer { doc.learningState = saved; doc.learningRContexts = contexts }
        let lesson = "epidemiology"
        let fence = String(repeating:"\u{60}",count:3)
        doc.learningState = ["conversation":[
            ["id":"u1","role":"user","recipient":"old"],
            ["id":"a1","role":"assistant","recipient":"old","text":fence+"r\noldRun <- 2\n"+fence],
            ["id":"u2","role":"user","recipient":"new"],
            ["id":"a2","role":"assistant","recipient":"new","text":fence+"r\nnewRun <- 3\n"+fence]
        ]]
        doc.learningRContexts = [
            "a1":["userMessageID":"u1","rSource":"oldScript <- 1","rData":"oldBinding <- 2"],
            "a2":["userMessageID":"u2","rSource":"newScript <- 1","rData":"newBinding <- 2"]
        ]
        let replay = try viewer.learningRScript(doc,messageID:"a2",lessonID:lesson,blockIndex:0)
        try check(["newRun","newScript","newBinding"].allSatisfy(replay.contains) &&
                  !["oldRun","oldScript","oldBinding"].contains(where:replay.contains),
                  "native Open in R from a restored portfolio stops at the recipient change")
    }

    static func app(_ v: Viewer) async throws {
        let options = v.aiOptions
        let store = ClaudeTestStore(), transport = Fixture()
        // One model with a choice of levels, among the usual ones: an Opus, so the usual choice stays the newest Sonnet.
        transport.extraModels = [["id":"claude-opus-levels","display_name":"Claude Opus Levels","type":"model","line":"opus",
                                  "created_at":"2026-12-01T00:00:00Z","max_tokens":128_000,
                                  "capabilities":["effort":["supported":true,"low":["supported":true],"medium":["supported":true],
                                                            "high":["supported":true],"xhigh":["supported":true],"max":["supported":true]]]]]
        let copilot = FixtureHTTP(), microsoft = FixtureCredentials()
        var forced = [String:Any]()
        v.aiService.shutdown()
        v.aiService = AIService(v,credentials:microsoft,http:copilot,claudeCredentials:store,claudeHTTP:transport,policy:{
            AIProviderPolicy(managed:forced,preferred:AIProviderPreference.defaultProvider)
        })
        var links = [URL]()
        options.openBrowser = { links.append($0); return true }
        func chooseClaude() throws {
            guard let item = options.providerPopup.item(withTitle:"Claude (API key)"), let action = options.providerPopup.action else { throw ClaudeFailure.changed }
            options.providerPopup.select(item)
            _ = options.providerPopup.sendAction(action,to:options.providerPopup.target)
        }
        let label = "Claude (API key)"
        v.openAIOptions()
        try await wait("ready picker") { !v.openingTutorConnection && !v.aiService.isCheckingAccount }
        try chooseClaude()
        try await wait("setup choice") { !v.openingTutorConnection && !v.aiService.isCheckingAccount && options.primary.title == "Set up Claude…" }
        try check(options.providerPopup.titleOfSelectedItem == label && options.providerPopup.isEnabled && transport.requests.isEmpty,"third provider is selectable")
        options.primary.performClick(nil)
        let setup = options.claudeSetup
        try await wait("setup sheet") { setup.panel.isVisible && setup.panel.sheetParent === options.window }
        func views(_ view:NSView) -> [NSView] { [view] + view.subviews.flatMap(views) }
        try render(setup.panel, "setup")
        let fields = views(setup.panel.contentView!).compactMap { $0 as? NSTextField }
        try check(fields.contains { $0.stringValue == ClaudeSetup.purpose && !$0.isHiddenOrHasHiddenAncestor } &&
                  fields.contains { $0.stringValue == ClaudeSetup.first && $0.stringValue.contains("Somewhere else") && !$0.isHiddenOrHasHiddenAncestor } &&
                  fields.contains { $0.stringValue == ClaudeSetup.second && !$0.isHiddenOrHasHiddenAncestor },
                  "what the key is for and both numbered steps are visible")
        if let content = setup.panel.contentView {
            content.layoutSubtreeIfNeeded()
            for control in [setup.field,setup.keysButton,setup.creditsButton,setup.save,setup.cancel] as [NSView] {
                let rect = content.convert(control.bounds,from:control)
                try check(!control.isHiddenOrHasHiddenAncestor && rect.height >= 16 && rect.width > 40 &&
                          content.bounds.insetBy(dx:-2,dy:-2).contains(rect),"setup field or action fully visible")
            }
        }
        try check(setup.field.cell is NSSecureTextFieldCell && setup.field.stringValue.isEmpty && links.isEmpty &&
                  setup.save.title == "Paste key and connect" && setup.save.isEnabled && setup.keysButton.title == "Open Claude Console",
                  "empty masked key field, two buttons and no automatic browser action")
        // The test's own clipboard: the person's is never read here.
        var copied: String? = "", reads = 0
        setup.readClipboard = { reads += 1; return copied }
        try check(setup.keysButton.keyEquivalent == "\r" && setup.save.keyEquivalent.isEmpty,"Return opens the Console first, not the clipboard")
        setup.keysButton.performClick(nil)
        try check(setup.save.keyEquivalent == "\r" && setup.keysButton.keyEquivalent.isEmpty && reads == 0,"after the browser opens, Return is the next step and nothing was pasted")
        setup.creditsButton.performClick(nil)
        try check(links == [ClaudeSetup.keys,ClaudeSetup.credits] && transport.requests.isEmpty,"explicit clicks open only the two approved help links")
        for other in ["", "Patient notes copied earlier"] {
            copied = other
            setup.save.performClick(nil)
            try check(setup.notice.stringValue == ClaudeSetup.noKeyCopied && setup.field.stringValue.isEmpty && setup.save.isEnabled &&
                      transport.requests.isEmpty,"with no key copied, nothing is sent or shown and the button stays ready")
        }
        try render(setup.panel, "setup-no-key")
        copied = nil
        setup.save.performClick(nil)
        try check(setup.notice.stringValue == ClaudeSetup.clipboardRefused && transport.requests.isEmpty && reads == 3,
                  "a paste macOS refuses says how to paste the key by hand")
        func type(_ text: String) {
            setup.field.stringValue = text
            setup.controlTextDidChange(Notification(name:NSControl.textDidChangeNotification,object:setup.field))
        }
        type("s")
        try check(setup.save.title == "Connect" && setup.notice.stringValue.isEmpty,"with text in the box the button reads Connect and the message goes")
        type("")
        try check(setup.save.title == "Paste key and connect","an emptied box offers the paste again")
        // Connect uses what is in the box and nothing else: a box of spaces never falls back to the clipboard.
        copied = Fixture.a
        for spaces in [" ", "   \t"] {
            type(spaces)
            try check(setup.save.title == "Connect","with only spaces in the box the button reads Connect")
            setup.save.performClick(nil)
            try check(reads == 3 && transport.requests.isEmpty && setup.notice.stringValue == ClaudeSetup.onlySpaces && setup.field.stringValue.isEmpty &&
                      setup.save.title == "Paste key and connect" && setup.save.isEnabled,"spaces are refused without reading the clipboard or calling Claude")
        }
        copied = nil
        // Edit commands belong to the window in front. A probe takes the keyboard, so that no clipboard is read.
        final class EditProbe: NSView {
            var received = [String]()
            override var acceptsFirstResponder: Bool { true }
            @objc func paste(_ sender: Any?) { received.append("paste") }
            @objc func cut(_ sender: Any?) { received.append("cut") }
        }
        let behind = v.worksheetPasteboard, own = NSPasteboard(name:.init("statsdirect-edit-routing-test"))
        own.clearContents(); own.setString("PASTED_BEHIND",forType:.string)
        v.worksheetPasteboard = own
        defer { v.worksheetPasteboard = behind; own.releaseGlobally() }
        guard let grid = v.documents.first(where:{ $0.kind == "grid" }) else { throw ClaudeFailure.changed }
        let shown = v.active
        v.tabs.selectTabViewItem(grid.item)
        func cells() async throws -> String { try await grid.web.evaluateJavaScript("JSON.stringify(statsDirectGrid.analysisSource())") as? String ?? "" }
        let before = try await cells()
        let commands = NSApp.mainMenu?.items.compactMap(\.submenu).flatMap(\.items).filter { ["paste","cut"].contains($0.representedObject as? String) } ?? []
        for window in [setup.panel, options.window] {
            let probe = EditProbe(frame:.zero)
            window.contentView?.addSubview(probe)
            if window === options.window { setup.dismiss() }
            window.makeKeyAndOrderFront(nil)
            try await wait("the window in front to take the keyboard") { window.isKeyWindow }
            window.makeFirstResponder(probe)
            for item in commands { v.editCommand(item) }
            try await Task.sleep(nanoseconds:300_000_000)
            let after = try await cells()
            try check(commands.count == 2 && probe.received.sorted() == ["cut","paste"] && after == before && !after.contains("PASTED_BEHIND"),
                      "Cut and Paste stay in \(window === setup.panel ? "the Claude set-up" : "AI Options") and never reach the workbook behind")
            probe.removeFromSuperview()
        }
        if let shown { v.tabs.selectTabViewItem(shown.item) }
        options.primary.performClick(nil)
        try await wait("the set-up again") { setup.panel.sheetParent != nil }
        type("sk-ant-admin01-" + String(repeating:"A",count:48));setup.save.performClick(nil)
        try check(reads == 3 && setup.save.title == "Paste key and connect","a key in the box is used without reading the clipboard")
        try check(setup.field.stringValue.isEmpty && setup.notice.stringValue == ClaudeFailure.notDeveloperKey.localizedDescription &&
                  transport.requests.isEmpty,"invalid key cleared with no network call")
        copied = "sk-ant-api03-abc...xyz"
        setup.save.performClick(nil)
        try check(setup.notice.stringValue == ClaudeFailure.shortenedKey.localizedDescription && transport.requests.isEmpty,
                  "the shortened key in the Console's list is recognised and not sent")
        copied = " " + Fixture.a + "\r\n"
        setup.save.performClick(nil)
        try await wait("key verification") { setup.panel.sheetParent == nil && options.status.stringValue == "Key verified" }
        try check(setup.field.stringValue.isEmpty && transport.requests.count == 1 && store.value?.key == Fixture.a &&
                  !options.modelPopup.isHiddenOrHasHiddenAncestor && options.modelPopup.titleOfSelectedItem?.contains("sonnet-new") == true,
                  "verified key saved after GET, preferred model visible")
        try render(options.window, "options")
        try check(options.primary.title == "Change API key…" && options.secondary.title == "Remove key" &&
                  options.effortPopup.isHiddenOrHasHiddenAncestor && options.allowance.isHiddenOrHasHiddenAncestor,
                  "correct key actions without ChatGPT settings")
        options.modelPopup.selectItem(at:2)
        _ = options.modelPopup.sendAction(options.modelPopup.action!,to:options.modelPopup.target)
        try check(store.value?.model == "claude-haiku-older","Claude model saved independently")
        // Reasoning effort, as on Windows 5.4.4: under Advanced, only for a model whose list offers a choice of levels.
        try check(options.advanced.isHiddenOrHasHiddenAncestor && options.effortPopup.isHiddenOrHasHiddenAncestor,
                  "no Advanced row for a Claude model that offers no choice of level")
        guard let withLevels = options.modelPopup.itemArray.firstIndex(where:{ $0.representedObject as? String == "claude-opus-levels" }) else {
            throw ClaudeFailure.changed
        }
        options.modelPopup.selectItem(at:withLevels)
        _ = options.modelPopup.sendAction(options.modelPopup.action!,to:options.modelPopup.target)
        try check(!options.advanced.isHiddenOrHasHiddenAncestor && options.advanced.isEnabled && options.effortPopup.isHiddenOrHasHiddenAncestor,
                  "Advanced is offered, collapsed, for a Claude model with a choice of levels")
        options.advanced.performClick(nil)
        let effortTitles: [String] = options.effortPopup.itemArray.map(\.title)
        let effortHelp: [String] = options.effortPopup.itemArray.map { $0.toolTip ?? "" }
        try check(!options.effortPopup.isHiddenOrHasHiddenAncestor && options.effortPopup.isEnabled && options.effortPopup.indexOfSelectedItem == 0 &&
                  effortTitles == ["Model default","Low","Medium","High","Extra high","Max"] &&
                  effortHelp == ["Use the level Claude sets for this model, even if it changes."] + ClaudeClient.effortLevels.map(\.help),
                  "Reasoning effort lists Model default and the five levels, each described as on Windows")
        options.effortPopup.selectItem(at:5)
        _ = options.effortPopup.sendAction(options.effortPopup.action!,to:options.effortPopup.target)
        try check(store.value?.effort == "max" && store.value?.model == "claude-opus-levels" && options.effortPopup.titleOfSelectedItem == "Max",
                  "choosing Max in AI Options keeps it with the key and model")
        try render(options.window, "options-effort")
        let original = v.aiService.recipient
        v.aiSharing.approve()
        options.primary.performClick(nil)
        try await wait("change key") { setup.panel.sheetParent != nil }
        try check(setup.field.stringValue.isEmpty,"Change API key never reveals the saved value")
        setup.field.stringValue=Fixture.b;setup.save.performClick(nil)
        try await wait("another key") { setup.panel.sheetParent == nil && v.aiService.recipient != nil && v.aiService.recipient != original }
        try check(!v.aiSharing.accepted && store.value?.model == "claude-sonnet-new" && store.value?.effort == nil &&
                  options.advanced.isHiddenOrHasHiddenAncestor,"replacing the key retires consent, the old model and its level")
        options.window.performClose(nil)
        v.scriptAI.hide()
        guard let worksheet = v.documents.first(where:{$0.kind == "grid"}) else { throw ClaudeFailure.changed }
        v.tabs.selectTabViewItem(worksheet.item)
        let requestsBeforeOpen = transport.requests.count
        v.openWorksheetAI(worksheet)
        guard let pane = v.worksheetAI else { throw ClaudeFailure.changed }
        // Sent the moment the pane opens, as a person can: the connected key is not checked again first.
        try check(pane.workbookID == worksheet.id && pane.sendButton.isEnabled,"a question can be sent as soon as the pane opens")
        pane.input.string = "Ask Claude privately";pane.send()
        try await wait("private question") { !pane.isBusy }
        try check(transport.requests.count == requestsBeforeOpen + 1 && transport.requests.last?.httpMethod == "POST",
                  "a question sent as the pane opens goes to Claude, with no key check in its way")
        try check(transport.json["currentQuestion"] as? String == "Ask Claude privately" &&
                  (transport.json["approvedSnapshots"] as? [Any])?.isEmpty == true &&
                  (transport.json["earlierMessages"] as? [Any])?.isEmpty == true &&
                  pane.sendButton.toolTip == "Send to Claude using the saved API key.","no cross-provider history, approvals or user identity claims")
        _ = try await worksheet.web.callAsyncJavaScript("statsDirectGrid.selectCells({x:0,y:1,width:1,height:3});return true",arguments:[:],in:nil,contentWorld:.page)
        try await wait("synthetic age range") { worksheet.aiWorksheet?.label.contains("A2:A4") == true }
        if pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
        if pane.share.state == .off { pane.share.performClick(nil) }
        if pane.confirm.state == .off { pane.confirm.performClick(nil) }
        pane.input.string="Calculate this mean"; pane.send()
        try await wait("shared worksheet") { !pane.isBusy }
        let read = (transport.json["approvedSnapshots"] as? [[String:Any]])?.first
        let values = (read?["columns"] as? [[String:Any]])?.first?["values"] as? [String]
        try check(values == ["26","53","68"] && read?["rCode"] != nil,"same explicit three-cell range and local R binding as Copilot")
        // Windows 5.4.13: Claude is routed as Microsoft Copilot is. A question that asks for no method goes with a few
        // sentences. The complete guidance, the method selection guide and the lists of methods go with a method question.
        let ordinary: String = transport.messages.last?["system"] as? String ?? ""
        let ordinaryReference: String = transport.json["reference"] as? String ?? ""
        let fewSentences: Bool = ordinary.hasPrefix("Answer the last user question briefly") && ordinary.count < 1000
        let noGuide: Bool = !ordinaryReference.contains(WorksheetAIPane.methodListHeading)
            && !ordinaryReference.contains("Packaged Method Selection guide") && !ordinaryReference.contains("method catalogue")
        try check(fewSentences && noGuide && !ordinary.contains("Microsoft"),
                  "a worksheet question to Claude that asks for no method goes with a few sentences, not the guidance and the list of menus")
        func sentBytes() -> Int {
            let system: String = transport.messages.last?["system"] as? String ?? ""
            let rows = transport.messages.last?["messages"] as? [[String:String]]
            let first: Int = rows?.first?["content"]?.utf8.count ?? 0
            return system.utf8.count + first
        }
        let ordinaryBytes = sentBytes()
        let unheaded: Bool = worksheet.aiWorksheet?.headerRow == false
        let positionsSaid: Bool = read?["columnTitles"] as? String == ScriptAIContext.positionTitles
        try check(unheaded == positionsSaid, "without headings the request says that the titles are only column positions")
        // Windows 5.4.13 (d8977af0): the read's header-row marker stays on this computer.
        try check(read != nil && read?["headerRow"] == nil, "Claude receives no header-row marker with the selected cells")
        try check(read?["rowCoverage"] == nil && !(read?["rCode"] as? String ?? "").contains("Data in these columns span"),
                  "bounds of unselected rows remain local")
        try CopilotChecks.verifyR(read,expected:49,count:3)
        pane.input.string="Which StatsDirect method should I use?"; pane.send()
        try await wait("method question") { !pane.isBusy }
        let complete: String = transport.messages.last?["system"] as? String ?? ""
        let wholeGuidance: Bool = complete.contains("This turn uses Claude in StatsDirect.") && complete.count > 2 * ordinary.count
            && !complete.hasPrefix("Answer the last user question briefly")
        try check(transport.json["currentQuestion"] as? String == "Which StatsDirect method should I use?" && wholeGuidance
                  && CopilotChecks.carriesMethodList(transport.json["reference"] as? String),
                  "a worksheet method question to Claude carries the complete guidance and the list of StatsDirect's methods by menu, and nothing of the user's is in it")
        let methodBytes = sentBytes()
        try check(10 * ordinaryBytes <= methodBytes,
                  "the ordinary question to Claude is \(ordinaryBytes) UTF-8 bytes of instructions and material here, and the method question \(methodBytes)")
        // A question that was sent and brought no answer is not sent, and paid for, a second time in front of the retry.
        let beforeLoss = transport.requests.count
        transport.beforePiece = { _ in throw URLError(.networkConnectionLost) }
        pane.input.string="FIRST_KEY lost question"; pane.send()
        try await wait("lost reply") { !pane.isBusy }
        transport.beforePiece = nil
        let attempt = pane.conversationMessages.last { $0["text"] == "FIRST_KEY lost question" }
        let marked: Bool = attempt?[WorksheetAIPane.unansweredAttempt] == "true"
        try check(transport.requests.count == beforeLoss + 1 && pane.input.string == "FIRST_KEY lost question" && marked,
                  "a question whose reply from Claude was lost stays in the transcript, marked as unanswered, and is put back in the box to send again")
        pane.send()
        try await wait("retried question") { !pane.isBusy }
        let retried = transport.json["earlierMessages"] as? [[String:String]] ?? []
        let once: Bool = !retried.contains { $0["text"] == "FIRST_KEY lost question" }
            && transport.json["currentQuestion"] as? String == "FIRST_KEY lost question"
        let earlierKept: Bool = retried.contains { $0["text"] == "Calculate this mean" }
            && !String(describing:transport.json).contains("No reply was received")
        try check(once && earlierKept && transport.requests.count == beforeLoss + 2,
                  "the question that Claude never answered goes once with the retry, not twice, and the earlier exchanges still go")
        // Windows 5.4.13: what a common term means and what the selected numbers come to are answered on this computer
        // with Claude, as with Microsoft Copilot (LocalAnswerChecks.cs). A2:A4 holds 26, 53 and 68.
        func claudeRequest() -> String {
            let system: String = transport.messages.last?["system"] as? String ?? ""
            return system + String(describing:transport.json)
        }
        try await CopilotChecks.providerLocalAnswers(pane:pane,provider:.claude,summary:"count = 3, mean = 49",
                                                     requests:{ transport.requests.count },lastRequest:claudeRequest)
        CopilotChecks.setWorkbookSharing(pane,false)
        try await CopilotChecks.providerSummaryNeedsSharing(pane:pane,provider:.claude,requests:{ transport.requests.count })
        try await CopilotChecks.claudeTypedGuide(pane:pane,requests:{ transport.requests.count })
        CopilotChecks.setWorkbookSharing(pane,true)
        try check(pane.share.state == .on && pane.confirm.state == .on,"the workbook is shared and confirmed again for the checks that follow")
        guard let script = v.documents.first(where:{$0.kind == "r"}),let learning = v.documents.first(where:{$0.kind == "learn"}),
              let report = v.documents.first(where:{$0.title == "PRIVATE_REPORT_TITLE"}) else { throw ClaudeFailure.changed }
        v.tabs.selectTabViewItem(report.item)
        try await wait("report in front") { v.active === report && pane.visible }
        func submit(_ text: String) async throws {
            pane.input.string = text
            pane.send()
            try await wait("worksheet question") { !pane.isBusy }
        }
        let total = transport.requests.count
        try await submit("Interpret the report QZ_DECLINE")
        try check(pane.clarification?.card.reportID == report.id && transport.requests.count == total,
                  "no call before report approval")
        try await submit("No.")
        try await submit("Interpret the report QZ_DISMISS")
        try await submit("Ask about probability instead")
        try check(transport.json["currentQuestion"] as? String == "Ask about probability instead" &&
                  !String(describing:transport.json).contains("QZ_DECLINE") &&
                  !String(describing:transport.json).contains("QZ_DISMISS") &&
                  !String(describing:transport.json).contains("QZVISIBLE_RESULT"),
                  "No and dismissal stay out of a later request")
        try await submit("Explain my results QZ_APPROVE")
        transport.response = "QZ_REPORT_QUOTED"
        try await submit("Yes.")
        try check(transport.json["currentQuestion"] as? String == "Explain my results QZ_APPROVE" &&
                  String(describing:transport.json).contains("QZVISIBLE_RESULT") &&
                  !String(describing:transport.json).contains("PRIVATE_REPORT_TITLE"),
                  "Yes resumes the exact question with consented results")
        transport.response = "Claude fixture answer"
        if pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
        pane.share.performClick(nil)
        try await submit("Stay private")
        try check(transport.json["currentQuestion"] as? String == "Stay private" &&
                  (transport.json["earlierMessages"] as? [Any])?.isEmpty == true &&
                  (transport.json["approvedSnapshots"] as? [Any])?.isEmpty == true,
                  "revoked worksheet and report context stays local")
        for (source,marker) in [(script,"SYNTHETIC_SCRIPT_41"),(report,"QZVISIBLE_RESULT")] {
            v.tabs.selectTabViewItem(source.item)
            v.scriptAI.open(source)   // ready at once: a connected key is not checked again
            let ai=v.scriptAI
            ai.shareScript.state = .on;ai.shareWorkbook.state = .off;ai.sharingChanged()
            v.aiSharing.approve();ai.updateConnection()
            let ask = "Claude " + source.kind
            transport.response = "QUOTED_" + marker
            ai.input.string=ask;ai.send()
            try await wait("document reply") { !ai.isBusy }
            let payload = String(describing:transport.json["approvedSnapshots"])
            try check(transport.json["currentQuestion"] as? String == ask && payload.contains(marker) &&
                      ai.heading.stringValue.contains("Claude") && !payload.contains("QZAGE"),
                      source.kind + " sends just its own snapshot and names Claude")
            try check(!String(describing:transport.json["reference"]).contains(WorksheetAIPane.methodListHeading),
                      "a question about a " + source.kind + " document in the Script and Report AI pane carries no list of StatsDirect's methods")
            let documentSystem: String = transport.messages.last?["system"] as? String ?? ""
            let documentBrief: Bool = documentSystem.hasPrefix("Answer the last user question briefly") && documentSystem.count < 1000
            try check(documentBrief && documentSystem.contains(" Interpret supplied output, never as raw data.") && !documentSystem.contains("Microsoft"),
                      "a question about a " + source.kind + " document goes to Claude with the few sentences that fit it")
            transport.response = "Ordinary follow-up"
            ai.input.string="Same sharing";ai.send()
            try await wait("unchanged consent") { !ai.isBusy }
            try check(transport.json["currentQuestion"] as? String == "Same sharing" &&
                      String(describing:transport.json["earlierMessages"]).contains("QUOTED_" + marker),
                      source.kind + " keeps ordinary approved history")
            // A question that was sent and brought no answer does not go again in front of the retry (Windows 5.4.13).
            let lost = "Lost " + source.kind + " question"
            transport.beforePiece = { _ in throw URLError(.networkConnectionLost) }
            ai.input.string=lost;ai.send()
            try await wait("lost document reply") { !ai.isBusy }
            transport.beforePiece = nil
            ai.input.string=lost;ai.send()
            try await wait("retried document question") { !ai.isBusy }
            let again = transport.json["earlierMessages"] as? [[String:String]] ?? []
            let onceOnly: Bool = !again.contains { $0["text"] == lost } && transport.json["currentQuestion"] as? String == lost
            try check(onceOnly && again.contains { $0["text"] == "Same sharing" },
                      source.kind + " sends a question that Claude never answered once with the retry, after the earlier exchanges")
            ai.shareScript.state = .off; ai.sharingChanged()
            ai.shareScript.state = .on; ai.sharingChanged()
            ai.input.string="Check after a change";ai.send()
            try await wait("permission renewed") { !ai.isBusy }
            try check(transport.json["currentQuestion"] as? String == "Check after a change" &&
                      (transport.json["earlierMessages"] as? [Any])?.isEmpty == true &&
                      String(describing:transport.json["approvedSnapshots"]).contains(marker),
                      source.kind + " never restores old quotations when re-enabled")
            // Windows 5.4.13: what a common term means is answered on this computer with Claude in every pane. A summary
            // of a selection is not refused here as it is with Copilot: outside the worksheet pane Claude is asked.
            let beforeTerm = transport.requests.count
            ai.input.string="What is a P value?";ai.send()
            let termRow = ai.conversation?.messages.last ?? [:]
            let termText: String = termRow["text"] ?? ""
            let termHere: Bool = termRow["localOnly"] == "true" && termText.hasPrefix(WorksheetEconomy.heading + "The P value is the probability")
            let termNotice: Bool = ai.notice.stringValue == "Answered on this computer. Nothing was sent to Claude."
            try check(termHere && termNotice && transport.requests.count == beforeTerm && ai.input.string.isEmpty,
                      source.kind + " AI gives a term's meaning on this computer with Claude, and sends nothing")
            transport.response = "Claude was asked"
            ai.input.string="Summarise my selection.";ai.send()
            try await wait("a summary asked of Claude outside the worksheet pane") { !ai.isBusy }
            let asked: Bool = transport.json["currentQuestion"] as? String == "Summarise my selection."
            let noLocal: Bool = !String(describing:transport.json).contains("The P value is the probability")
            try check(asked && noLocal && transport.requests.count == beforeTerm + 1,
                      source.kind + " AI sends Claude a request to summarise a selection as before, without the answer given here")
        }
        v.tabs.selectTabViewItem(learning.item)
        learning.learningSourceID="__none__"
        try await wait("learning identity") {
            guard let title = try? await learning.web.evaluateJavaScript("document.getElementById('sendHelp')?.textContent") as? String else { return false }
            return title == "Send to Claude using the saved API key."
        }
        _ = try await v.learningJavaScript(learning,"({ok:(document.getElementById('question').value='Claude teaching check',document.getElementById('send').click(),true)})")
        try await wait("teaching answer") {
            guard let text = transport.json["currentQuestion"] as? String else { return false }
            return text.hasSuffix("Claude teaching check") && learning.learningTask == nil
        }
        try check((transport.json["earlierMessages"] as? [Any])?.isEmpty == true &&
                  (transport.json["approvedSnapshots"] as? [Any])?.isEmpty == true,"Learning withholds previous provider history and documents")
        let teaching: String = transport.messages.last?["system"] as? String ?? ""
        try check(teaching.hasPrefix("Answer the last user question briefly") && teaching.count < 1000 && !teaching.contains("Microsoft"),
                  "a Learning question goes to Claude with the few sentences that fit it")
        func teach(_ question: String, answer: String) async throws {
            transport.response = answer
            _ = try await v.learningJavaScript(learning,"({ok:(document.getElementById('question').value=\(v.jsString(question)),document.getElementById('send').click(),true)})")
            try await wait("Learning " + question) {
                let entries = learning.learningState?["conversation"] as? [[String:Any]]
                return entries?.last?["text"] as? String == answer && learning.learningTask == nil &&
                    (transport.json["currentQuestion"] as? String)?.hasSuffix(question) == true
            }
        }
        try await wait("Learning answer saved") {
            let entries = learning.learningState?["conversation"] as? [[String:Any]]
            return entries?.last?["text"] as? String == transport.response
        }
        v.aiSharing.approve([worksheet.id])
        learning.learningSourceID = worksheet.id
        try await teach("Check this range",answer:"QZ_LESSON_QUOTE")
        let lessonData = transport.json["approvedSnapshots"] as? [[String:Any]]
        let included = (lessonData?.first?["columns"] as? [[String:Any]])?.first?["values"] as? [String]
        try check(lessonData?.count == 1 && included == ["26","53","68"] &&
                  !String(describing:lessonData).contains("unselected_QZ"),"Learning shares only the confirmed range")
        let consent = (learning.learningState?["sharingConsents"] as? [[String:Any]])?.last?["statement"] as? String
        try check(consent?.contains("Claude") == true && consent?.contains("OpenAI") == false,
                  "the local consent record names the selected provider")
        try await teach("Same Learning scope",answer:"QZ_LESSON_FOLLOW")
        try check(String(describing:transport.json["earlierMessages"]).contains("QZ_LESSON_QUOTE"),
                  "Learning keeps the same approved lesson context")
        learning.learningSourceID = "__none__"
        try await teach("Lessons only",answer:"QZ_LESSONS_ONLY")
        try check(!String(describing:transport.json).contains("QZ_LESSON_QUOTE") &&
                  !String(describing:transport.json).contains("QZ_LESSON_FOLLOW") &&
                  (transport.json["approvedSnapshots"] as? [Any])?.isEmpty == true,
                  "Lessons only excludes earlier quoted data and snapshots")
        // All open documents are explicitly confirmed. Only the focused one
        // should enter a snapshot or its local replay, even with an R tab open.
        v.aiSharing.approve(Set(v.documents.filter { $0.kind == "grid" }.map(\.id)))
        v.learningLastDocumentID = report.id
        learning.learningSourceID = ""
        try await teach("Read the focused report",answer:"QZ_ONLY_REPORT")
        let supplied = String(describing:transport.json["approvedSnapshots"])
        let replyID = (learning.learningState?["conversation"] as? [[String:Any]])?.last?["id"] as? String ?? ""
        try check(supplied.contains("QZVISIBLE_RESULT") && !supplied.contains("SYNTHETIC_SCRIPT_41") &&
                  learning.learningRContexts[replyID]?["rSource"] == "",
                  "focused Learning report excludes all unrelated scripts from the request and R replay")
        learning.learningSourceID = "__none__"
        try verifyLearningReplay(v,learning)
        try await CopilotChecks.auditProviderSheet(v,connection:.claude(transport),returningTo:learning)
        try await CopilotChecks.auditClaudeLearning(v,transport:transport,learning:learning)
        v.aiSharing.approve()
        transport.hook = { try store.store(nil) }
        do {
            guard let client = v.aiService.claude else { throw ClaudeFailure.incomplete }
            try await client.verify(Fixture.a)
            throw ClaudeFailure.incomplete
        } catch ClaudeFailure.changed {
            try check(!v.aiSharing.accepted && !v.aiService.isCheckingAccount && v.aiService.recipient == nil && store.value == nil,
                      "a second window’s removal during setup clears native approvals and the old identity")
        }
        try await v.aiService.claude?.verify(Fixture.b)
        let old = transport.requests.count
        forced = ["AIProvider":"MicrosoftCopilot","CopilotTenantId":copilot.config.tenant,"CopilotClientId":copilot.config.client]
        v.aiService.synchronise()
        v.openAIOptions()
        try chooseClaude()
        try check(options.providerPopup.titleOfSelectedItem == "Microsoft Copilot (work or school)" &&
                  !options.providerPopup.isEnabled && v.aiService.claude == nil &&
                  transport.requests.count == old && store.value != nil && !v.aiSharing.accepted,
                  "NHS Copilot lock blocks use of an existing Claude key")
        forced = ["AIProvider":"Claude"]
        v.aiService.synchronise()
        try await v.aiService.refreshAccount()
        try check(options.providerPopup.titleOfSelectedItem == label && !options.providerPopup.isEnabled &&
                  v.aiService.recipient != nil && copilot.chats.isEmpty,"Claude-only policy cannot contact either other provider")
        transport.status = 529
        try await v.aiService.refreshAccount()
        try check(v.aiService.recipient != nil,"a busy service does not disconnect a connected key")
        forced = [:]; v.aiService.synchronise(); forced = ["AIProvider":"Claude"]; v.aiService.synchronise()   // as after a restart
        do { try await v.aiService.refreshAccount(); throw ClaudeFailure.changed }
        catch ClaudeFailure.busy {}
        options.refresh()
        try check(options.status.stringValue == "Unable to connect" && options.primary.title == "Retry" && options.secondary.title == "Remove key" &&
                  !options.secondary.isHidden && options.detail.stringValue.contains("Claude is busy. Try again later."),
                  "a busy service offers Retry, not a change of key")
        transport.status = 200
        options.primary.performClick(nil)
        try await wait("retry after a busy service") { options.status.stringValue == "Key verified" && !v.openingTutorConnection }
        options.secondary.performClick(nil)
        try await wait("remove key") { store.value == nil }
        try check(v.aiService.recipient == nil && options.primary.title == "Set up Claude…" && options.secondary.isHidden &&
                  options.status.stringValue == "No API key" && options.message.stringValue == "Claude API key removed from this computer.","removed key cannot send")
        options.window.performClose(nil)
    }
}
