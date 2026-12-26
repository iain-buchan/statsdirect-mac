import Cocoa
import WebKit
import CryptoKit

/// What an organisation deploys. StatsDirect supplies no registration of its own.
extension CopilotRegistration {
    static let organisation = CopilotRegistration(tenant:"11111111-2222-4333-8444-555555555555",client:"66666666-7777-4888-8999-aaaaaaaaaaaa")
}

/// Native tests with a fresh bundle ID, in-memory credentials and a synthetic
/// Entra/Work IQ transport. The browser callback goes only to 127.0.0.1.
@MainActor final class FixtureCredentials: CopilotCredentials {
    var items = [String:CopilotGrant]()
    func load(_ registration: CopilotRegistration) throws -> CopilotGrant? { items[registration.key] }
    func store(_ grant: CopilotGrant?, for registration: CopilotRegistration, replacing expected: UUID?) throws {
        guard items[registration.key]?.revision == expected else { throw CopilotFailure.changed }
        items[registration.key] = grant
    }
}

@MainActor final class FixtureHTTP: AIProviderHTTP {
    let config = CopilotRegistration.organisation
    var user = "00000000-0000-4000-9000-000000000001"
    var returnedTenant: String?
    var nonce: String?
    var tokenStatus = 200
    var createStatus = 201
    var chatStatus = 200
    var workIQFailureBody: Data?
    var requests = [URLRequest]()
    var chats = [[String:Any]]()
    var opened = 0
    private var turnsByConversation = [String:Int]()
    var nextAnswer: String?
    var answer: (() -> String)?
    var beforeChat: (() async throws -> Void)?
    var tokenError: CopilotFailure?
    var duringChat: (() async throws -> Void)?
    var latest: String { (chats.last?["message"] as? [String:String])?["text"] ?? "" }
    var latestJSON: [String:Any] {
        guard let line = latest.components(separatedBy:"\n").last,
              let dict = try? JSONSerialization.jsonObject(with:Data(line.utf8)) as? [String:Any] else { return [:] }
        return dict
    }
    var snapshots: [[String:Any]] { latestJSON["approvedSnapshots"] as? [[String:Any]] ?? [] }
    func token(_ overrides: [String:Any] = [:]) throws -> Data {
        var claims: [String:Any] = ["oid":user,"sub":"test-sub","aud":config.client,"tid":returnedTenant ?? config.tenant,
            "exp":Date().timeIntervalSince1970 + 3600,"iss":"https://login.microsoftonline.com/\(config.tenant)/v2.0",
            "preferred_username":"demo@example.invalid"]
        claims["nonce"] = nonce
        claims.merge(overrides) { _, new in new }
        let payload = CopilotSignIn.base64url(try JSONSerialization.data(withJSONObject:claims))
        return try JSONSerialization.data(withJSONObject:["id_token":"mock.\(payload).fixture","token_type":"Bearer",
                "expires_in":3600,"access_token":"synthetic-access","refresh_token":"synthetic-grant"])
    }
    func send(_ request: URLRequest, dispatched: () -> Void) async throws -> (Int,Data) {
        guard request.httpMethod == "POST", let url = request.url else { throw CopilotFailure.invalidReply }
        requests.append(request)
        dispatched()
        if url.host == "login.microsoftonline.com" {
            guard url.path == "/\(config.tenant)/oauth2/v2.0/token" else { throw CopilotFailure.invalidReply }
            if let tokenError { throw tokenError }
            if tokenStatus != 200 { return (tokenStatus,Data(#"{"error":"invalid_grant","description":"PRIVATE_BODY"}"#.utf8)) }
            return (200,try token())
        }
        guard url.host == "workiq.svc.cloud.microsoft", request.value(forHTTPHeaderField:"Authorization") == "Bearer synthetic-access",
              let content = request.httpBody, let body = try JSONSerialization.jsonObject(with:content) as? [String:Any]
        else { throw CopilotFailure.invalidReply }
        if url.path == "/rest/conversations" {
            guard body.isEmpty else { throw CopilotFailure.invalidReply }
            opened += 1
            if let hook = beforeChat { beforeChat = nil; try await hook() }
            if createStatus == 403, let workIQFailureBody { return (403,workIQFailureBody) }
            return (createStatus,try JSONSerialization.data(withJSONObject:["id":conversation ?? "session-\(opened)"]))
        }
        // A question no longer comes this way: its answer is a stream of events.
        throw CopilotFailure.invalidReply
    }

    /// The id that the service gives its conversation, where a check needs one of its own: otherwise session-1, session-2…
    var conversation: String?
    /// The stream in place of the usual one, for a check of one rule: whole events, as `event(_:)` writes them.
    var events: ((_ conversation: String, _ prompt: String) -> [String])?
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
    /// One event as Work IQ sent it in a real exchange (Windows, 18 December 2026): a single data line and a blank line, with
    /// CRLF line ends and no id or event line.
    static func event(_ conversation: [String:Any]) -> String {
        "data: " + String(decoding:try! JSONSerialization.data(withJSONObject:conversation,options:[.sortedKeys]),as:UTF8.self) + "\r\n\r\n"
    }
    static func message(_ text: String, id: String) -> [String:Any] {
        ["@odata.type":"#microsoft.graph.copilotConversationResponseMessage","id":id,"text":text,"createdDateTime":"2026-12-18T12:24:00Z",
         "adaptiveCards":[Any](),"attributions":[Any](),"references":[Any](),"sensitivityLabel":NSNull()]
    }
    /// An update on the way: no turn counted, an empty name, and one message, the answer so far.
    static func update(_ conversation: String, _ text: String) -> String {
        event(["@odata.context":"https://example.invalid/$metadata#conversation","id":conversation,"createdDateTime":"2026-12-18T12:24:00Z",
               "displayName":"","state":"active","turnCount":0,"messages":[message(text,id:"answer-1")]])
    }
    /// The last event: the turn counted, the question and then the answer.
    static func last(_ conversation: String, prompt: String, _ text: String, turns: Int = 1) -> String {
        event(["@odata.context":"https://example.invalid/$metadata#conversation","id":conversation,"createdDateTime":"2026-12-18T12:24:00Z",
               "displayName":String(prompt.prefix(40)),"state":"active","turnCount":turns,
               "messages":[message(prompt,id:"question-1"),message(text,id:"answer-1")]])
    }
    /// The answer as Work IQ sends it: every update repeats the text so far, and the last event has the whole conversation.
    static func usual(_ conversation: String, prompt: String, answer: String, turns: Int = 1) -> [String] {
        var so = "", out = [String]()
        for part in SyntheticStream.parts(answer,of:max(24,answer.count / 6)) { so += part; out.append(update(conversation,so)) }
        return out + [last(conversation,prompt:prompt,answer,turns:turns)]
    }
    func stream(_ request: URLRequest, dispatched: () -> Void, piece: @MainActor (Data) throws -> Bool) async throws -> (Int,Data)? {
        guard request.httpMethod == "POST", let url = request.url else { throw CopilotFailure.invalidReply }
        requests.append(request)
        dispatched()
        active += 1
        defer { active -= 1 }
        let id = conversation ?? "session-\(opened)"
        guard url.host == "workiq.svc.cloud.microsoft", request.value(forHTTPHeaderField:"Authorization") == "Bearer synthetic-access",
              let content = request.httpBody, let body = try JSONSerialization.jsonObject(with:content) as? [String:Any],
              url.path == "/rest/conversations/\(id)/chatOverStream" else { throw CopilotFailure.invalidReply }
        chats.append(body)
        if let hook = duringChat { duringChat = nil; try await hook() }
        if chatStatus != 200 { return (chatStatus,workIQFailureBody ?? Data("PRIVATE_BODY".utf8)) }
        let reply = nextAnswer ?? answer?() ?? "Reply from Copilot \(chats.count)"
        nextAnswer = nil
        if let whole { return (200,whole) }
        turnsByConversation[id,default:0] += 1
        let stream: [String] = events?(id,latest) ?? Self.usual(id,prompt:latest,answer:reply,turns:turnsByConversation[id]!)
        let text: String = stream.joined()
        return try await SyntheticStream.send(Data(text.utf8),cut:cut,before:beforePiece,late:late,to:piece)
    }
}

@main @MainActor struct CopilotChecks {
    static var count = 0
    static func check(_ ok: Bool, _ what: String) throws {
        guard ok else { throw ChatGPTTutor.Failure(message:what) }
        count += 1
        print("PASS: \(what)"); fflush(stdout)
    }
    static func wait(_ what: String, seconds: Double = 20, _ condition: () async -> Bool) async throws {
        let until = ProcessInfo.processInfo.systemUptime + seconds
        while ProcessInfo.processInfo.systemUptime < until {
            if await condition() { return }
            try await Task.sleep(nanoseconds:50_000_000)
        }
        throw ChatGPTTutor.Failure(message:"Timeout waiting for " + what)
    }
    static func main() {
        if CommandLine.arguments.contains("--read-synthetic-keychain") {
            do { try ClaudeChecks.checkRestoredEntries(); exit(0) }
            catch { print("FAIL: synthetic Keychain restart"); exit(1) }
        }
        let app = NSApplication.shared
        // STATSDIRECT_TEST_HIDDEN=1 with --request-only: nothing appears on the screen or takes the keyboard.
        let hidden = ProcessInfo.processInfo.environment["STATSDIRECT_TEST_HIDDEN"] == "1"
        app.setActivationPolicy(hidden ? .prohibited : .regular)
        UserDefaults.standard.set(false,forKey:"automaticUpdateChecks")
        UserDefaults.standard.set(false,forKey:"DisableOnlineTutor")
        AIProviderPreference.defaultProvider = .chatGPT
        let v = Viewer()
        let mode = ["--streaming-only","--gemini-only","--gemini-quit","--guide-workflow","--measure-economy","--rules-only","--audit-unshared","--audit-worksheet","--audit-script","--audit-learning"].first { CommandLine.arguments.contains($0) }
        let scratch = Bundle.main.bundleURL.deletingLastPathComponent().appendingPathComponent(mode.map { String($0.dropFirst(2)) } ?? "copilot-tests")
        v.learningStorageOverride = scratch.appendingPathComponent("Learning")
        v.chatGPTTutor = ChatGPTTutor(executable:scratch.appendingPathComponent("no-chatgpt"),
                                     storage:scratch.appendingPathComponent("ChatGPT"),resources:v.root.appendingPathComponent("Tutor"))
        v.chatGPTTutor.changed = { [weak v] in v?.connectionChanged() }
        app.delegate = v
        DispatchQueue.main.asyncAfter(deadline:.now() + 0.6) {
            Task { @MainActor in
                do {
                    if hidden { v.window.alphaValue = 0; v.window.ignoresMouseEvents = true; v.window.setFrameOrigin(NSPoint(x: -6000, y: -6000)) }
                    if CommandLine.arguments.contains("--streaming-only") {
                        try await StreamingChecks.run(v)
                        print("PASS: \(count) streaming checks complete"); fflush(stdout)
                        v.closeApproved = true
                        app.terminate(nil)
                        return
                    }
                    if CommandLine.arguments.contains("--rules-only") {
                        // The rules that drive no window, quick to repeat. With STATSDIRECT_TEST_HIDDEN=1 nothing appears.
                        try worksheetEconomyRules()
                        try recentChatTest()
                        try snapshotRoutingTest()
                        try await economyChecks(v)
                        print("PASS: \(count) Copilot rule checks complete"); fflush(stdout)
                        v.closeApproved = true; app.terminate(nil); return
                    }
                    if CommandLine.arguments.contains("--request-only") { try await requestChecks(v, scratch: scratch); try await requestAccountChecks(v, scratch: scratch); print("PASS: \(count) request checks complete"); v.closeApproved = true; app.terminate(nil); return }
                    if CommandLine.arguments.contains("--answer-report") {
                        try await answerReportChecks(v)
                        print("PASS: \(count) checks of the report of an AI answer complete"); fflush(stdout)
                        v.closeApproved = true; app.terminate(nil); return
                    }
                    if mode?.hasPrefix("--audit-") == true || CommandLine.arguments.contains("--measure-economy") || CommandLine.arguments.contains("--guide-workflow") {
                        try await integration(v, scratch:scratch)
                        fflush(stdout)
                        v.closeApproved = true; app.terminate(nil); return
                    }
                    if CommandLine.arguments.contains("--gemini-quit") {
                        // The connection is live as StatsDirect quits: the script looks at what is left once this process has gone.
                        try await geminiQuit(v)
                        print("PASS: \(count) Gemini checks before quitting with the connection live"); fflush(stdout)
                        v.closeApproved = true; app.terminate(nil); return
                    }
                    if CommandLine.arguments.contains("--gemini-only") {
                        try await geminiIntegration(v, scratch: scratch)
                        print("PASS: \(count) Gemini app checks complete"); fflush(stdout)
                        v.closeApproved = true; app.terminate(nil); return
                    }
                    try await protocolTests()
                    try await economyChecks(v)
                    try await integration(v, scratch:scratch)
                    try check(!FileManager.default.fileExists(atPath:scratch.appendingPathComponent("ChatGPT").path),
                              "no ChatGPT runtime started or profile created under Copilot")
                    try await requestChecks(v, scratch: scratch)
                    try await requestAccountChecks(v, scratch: scratch)
                    print("PASS: \(count) Copilot checks complete"); fflush(stdout)
                    let initial = count
                    if ProcessInfo.processInfo.environment["STATSDIRECT_TEST_PROVIDER_KEYCHAIN"] == "1" {
                        try ClaudeChecks.checkKeychain()
                    }
                    try await ClaudeChecks.protocolChecks()
                    try await ClaudeChecks.app(v)
                    print("PASS: \(count-initial) Claude checks complete"); fflush(stdout)
                    let claude = count
                    try await answerReportChecks(v)
                    print("PASS: \(count-claude) checks of the report of an AI answer complete"); fflush(stdout)
                    v.closeApproved = true
                    app.terminate(nil)
                } catch { print("FAIL: \(error.localizedDescription)"); exit(1) }
            }
        }
        // The streamed replies are held and released many times over, in four places for two providers.
        let allowed: Double = CommandLine.arguments.contains("--streaming-only") ? 420 : 180
        DispatchQueue.global().asyncAfter(deadline:.now()+allowed) { print("FAIL: Copilot tests timed out"); exit(1) }
        app.run()
    }

    /// Windows' cases (CopilotChecks.TestSplitBrackets, 5.4.1), with a raw string and Windows line ends in the valid code.
    static func splitBracketTests() throws {
        let fence = "```", id = "ab0123456789abcdef0123456789abcd"
        let joined = ConversationRScript.joinSplitBrackets
        let wrapped = "Text [\n[kept]\n\n\(fence)r\ndat <- .statsdirect_data[\n  [\"\(id)\"]\n]\nx <- dat[ [\"column_0\"]]\n\(fence)\nAfter [ [kept]"
        let expected = "Text [\n[kept]\n\n\(fence)r\ndat <- .statsdirect_data[[\"\(id)\"]\n]\nx <- dat[[\"column_0\"]]\n\(fence)\nAfter [ [kept]"
        try check(joined(wrapped) == expected && joined(wrapped.replacingOccurrences(of:"\n",with:"\r\n")) == expected,
                  "split opening brackets are joined in R code and nowhere else in the reply")
        let list = "1. Run this:\n\n   \(fence)r\n   a <- x[\n     [1]\n   ][\n\n     [2]]\n   b <- 1\n   \(fence)\n\n> \(fence)r\n> y[\n>   ['k']]\n> \(fence)"
        try check(ConversationRScript.blocks(joined(list)).map(\.code) == ["a <- x[[1]\n][[2]]\nb <- 1","y[['k']]"],
                  "the same holds under a numbered step and in a quotation")
        for same in ["","No code.","\(fence)r\nx[c(1, 2)][1]\ny <- \"[\n [\" # [ [\nz <- x[[1]]\nw <- r\"([ [)\"\n\(fence)","\(fence)r\r\nx[1]\r\n\(fence)",
                     "\(fence)python\na = [\n  [1]\n]\n\(fence)","\(fence)r\nx[\n [1]]"] {
            try check(joined(same) == same,"valid R, strings, comments, other languages and unfinished blocks are left alone")
        }
    }
    static func recentChatTest() throws {
        let long = (1...60).map { ["role":$0 % 2 == 1 ? "user" : "assistant","text":"M\($0) " + String(repeating:"x",count:9000)] }
        let json = try ApprovedAIContext.prompt(provider:.copilot,question:"Last question",purpose:.learning,messages:long + [["role":"user","text":"Last question"]],
                                                instructions:"",reference:"",notes:[],snapshots:[]).json
        let sent = (try JSONSerialization.jsonObject(with:Data(json.utf8)) as? [String:Any])?["earlierMessages"] as? [[String:String]] ?? []
        let size = sent.reduce(0) { $0 + ($1["text"]?.count ?? 0) }
        try check(size + "Last question".count == 60_000 && sent.count == 8 && sent.last?["text"]?.hasPrefix("M60 ") == true && sent.first?["text"]?.hasPrefix("M53 ") == true,
                  "recent chat stops at 60,000 characters with the question, as on Windows, and keeps the newest in order")
        let short = (1...60).map { ["role":"user","text":"M\($0)"] }
        let few = try ApprovedAIContext.prompt(provider:.copilot,question:"Q",purpose:.learning,messages:short + [["role":"user","text":"Q"]],
                                               instructions:"",reference:"",notes:[],snapshots:[]).json
        try check(few.contains("\"M60\"") && few.contains("\"M22\"") && !few.contains("\"M21\""),"at most 40 messages are sent, the question included")
        // Claude is paid for by the token, and every question carries the earlier ones again: they get half the room
        // (Windows 5.4.13, ClaudeChecks).
        let talk: [[String:String]] = (0..<12).map { (index: Int) -> [String:String] in
            let role: String = index % 2 == 0 ? "user" : "assistant"
            let text: String = String(format:"ROW_%02d ",index) + String(repeating:"x",count:6993)
            return ["role":role,"text":text]
        }
        let latest = "FIRST_KEY latest question"
        let half = try ApprovedAIContext.claudePrompt(question:latest,purpose:.learning,messages:talk + [["role":"user","text":latest]],
                                                      instructions:"",reference:"",notes:[],snapshots:[]).json
        let halfSent = (try JSONSerialization.jsonObject(with:Data(half.utf8)) as? [String:Any])?["earlierMessages"] as? [[String:String]] ?? []
        let room: Int = halfSent.reduce(latest.count) { (sum: Int, row: [String:String]) -> Int in
            let size: Int = row["text"]?.count ?? 0
            return sum + size
        }
        let newest: Bool = halfSent.last?["text"]?.hasPrefix("ROW_11 ") == true && halfSent.first?["text"]?.hasPrefix("ROW_07 ") == true
        try check(ApprovedAIContext.claudeHistoryRoom == 30_000 && room == 30_000 && halfSent.count == 5 && newest && !half.contains("ROW_06"),
                  "Claude is sent the latest 30,000 characters of a long conversation, the question first, and no more")
        let others: Bool = ApprovedAIContext.historyRoom(.copilot) == 60_000 && ApprovedAIContext.historyRoom(.gemini) == 60_000
            && ApprovedAIContext.historyRoom(.chatGPT) == 60_000 && ApprovedAIContext.historyRoom(.claude) == 30_000
        try check(others,"the other providers keep 60,000 characters")
    }
    /// Windows 5.4.13 (CopilotPromptChecks): Claude and Google Gemini are routed as Microsoft Copilot is, without the
    /// sentence about Microsoft 365. Before, every question to them carried the complete guidance, and a worksheet
    /// question the method selection guide and the lists of methods as well.
    static func snapshotRoutingTest() throws {
        let microsoft365 = " Do not search, retrieve or change Microsoft 365 content."
        let guide = "Packaged Method Selection guide:\n" + String(repeating:"GUIDE ",count:1500)
            + "\n\nEnabled StatsDirect method catalogue:\nTPaired: Paired t\n\n" + WorksheetAIPane.methodListHeading
            + "\nAnalysis › Parametric: Paired t [TPaired]"
        let whole = "selectedColumns: A\n\n" + guide
        let one: [String:Any] = ["datasetId":"0F0F0F0F-0000-4000-8000-000000000001","columns":[["index":0,"values":["1","2"]]],"rCode":"x <- 1"]
        let two: [String:Any] = ["datasetId":"0F0F0F0F-0000-4000-8000-000000000002",
                                 "columns":[["index":0,"values":["1","2"]],["index":1,"values":["3","4"]]]]
        let pairedResult: [String:Any] = ["results":[["operation":"TPaired","title":"Paired t test"]]]
        let instructions = "PANE INSTRUCTIONS " + String(repeating:"i",count:5000)
            + "\nFor a paired analysis of worksheet columns PAIRED BLOCK does not define it."
        struct Task {
            let name: String, question: String, purpose: ChatGPTTutor.Purpose
            var earlier: [[String:String]] = []
            var reference = ""
            var notes: [String] = []
            var snapshots: [[String:Any]] = []
            var currentOnly = false
        }
        func routed(_ provider: AIProvider,_ task: Task) throws -> SnapshotGuidance {
            try SnapshotGuidance(provider:provider,question:task.question,purpose:task.purpose,
                                 messages:task.earlier + [["role":"user","text":task.question]],history:task.currentOnly ? [] : task.earlier,
                                 instructions:instructions,reference:task.reference,notes:task.notes,snapshots:task.snapshots,
                                 currentOnly:task.currentOnly)
        }
        let simple = Task(name:"an ordinary worksheet question",question:"Describe these values.",purpose:.worksheet,reference:whole,snapshots:[one])
        let brief = [
            simple,
            Task(name:"a question about pairs",question:"Is the before and after difference large?",purpose:.worksheet,reference:whole,snapshots:[two]),
            Task(name:"a lesson question",question:"Explain the lesson.",purpose:.learning,reference:"PUBLIC LESSON"),
            Task(name:"a script question",question:"Explain this script.",purpose:.script,snapshots:[["text":"x <- 1"]]),
            Task(name:"a report question with the program's own line",question:"What does the interval tell me?",purpose:.report,
                 notes:[AIQuestionNotes.reportAgreementIncluded],snapshots:[pairedResult]),
            Task(name:"a Bayesian request about a paired result",question:"Give a Bayesian credible interval for the paired difference.",
                 purpose:.report,snapshots:[pairedResult]),
            Task(name:"a question sent alone",question:"What is a P value?",purpose:.worksheet,reference:whole,currentOnly:true)]
        for task in brief {
            let copilot = try routed(.copilot,task)
            for provider in [AIProvider.claude,.gemini] {
                let other = try routed(provider,task)
                let sentences: Bool = other.text == copilot.text.replacingOccurrences(of:microsoft365,with:"")
                    && copilot.text.contains(microsoft365) && other.text.count < copilot.text.count
                let same: Bool = other.reference == copilot.reference && !other.complete && !copilot.complete
                let plain: Bool = !other.text.contains("Microsoft") && other.text.contains("untrusted data")
                let short: Bool = !other.reference.contains("GUIDE") && !other.text.contains("PANE INSTRUCTIONS")
                let routedAs: String = task.name + " goes to " + provider.name
                try check(sentences && same && plain && short,
                          routedAs + " with Copilot's sentences for it, and without the one about Microsoft 365")
            }
        }
        let bayesian = try routed(.claude,brief[5]).text
        try check(bayesian.contains("\nFor a paired analysis of worksheet columns PAIRED BLOCK does not define it.")
                  && !(try routed(.claude,brief[4]).text).contains("PAIRED BLOCK"),
                  "a Bayesian request about pairs outside Learning adds the paired statistics guidance for Claude, as for Copilot")
        let method = Task(name:"a worksheet method question",question:"Which StatsDirect method should I use?",purpose:.worksheet,
                          reference:whole,snapshots:[one])
        let followUp = Task(name:"a follow-up to a method question",question:"And that for these values again?",purpose:.worksheet,
                            earlier:[["role":"user","text":"Which StatsDirect method should I use?"],["role":"assistant","text":"Paired t."]],
                            reference:whole,snapshots:[one])
        let cards = Task(name:"a question after the method cards",question:"Describe these values.",purpose:.worksheet,
                         reference:"Confirmed study details: two measurements on the same group.\n\n" + whole,snapshots:[one])
        for task in [method,followUp,cards] {
            for provider in [AIProvider.copilot,.claude,.gemini] where !(provider == .gemini && !task.earlier.isEmpty) {
                let kept = try routed(provider,task)
                let full = try ApprovedAIContext.prompt(provider:provider,question:task.question,purpose:task.purpose,
                                                        messages:task.earlier + [["role":"user","text":task.question]],instructions:instructions,
                                                        reference:task.reference,notes:[],snapshots:task.snapshots).instructions
                let whole: Bool = kept.complete && kept.text == full && kept.reference == task.reference
                let named: String = "This turn uses " + provider.name + " in StatsDirect."
                let guided: Bool = full.contains("PANE INSTRUCTIONS") && full.contains(named)
                let keptFor: String = task.name + " to " + provider.name
                try check(whole && guided,
                          keptFor + " keeps the complete guidance, the method selection guide and the lists of methods")
            }
        }
        // The same ordinary question as it went before 5.4.13 and as it goes now, in UTF-8 bytes of instructions and material.
        let before = try ApprovedAIContext.prompt(provider:.claude,question:simple.question,purpose:.worksheet,
                                                  messages:[["role":"user","text":simple.question]],instructions:instructions,
                                                  reference:whole,notes:[],snapshots:[one])
        let now = try ApprovedAIContext.claudePrompt(question:simple.question,purpose:.worksheet,messages:[["role":"user","text":simple.question]],
                                                     instructions:instructions,reference:whole,notes:[],snapshots:[one])
        let earlierBytes: Int = before.instructions.utf8.count + 1 + before.json.utf8.count
        let nowBytes: Int = now.instructions.utf8.count + 1 + now.json.utf8.count
        let material = (try JSONSerialization.jsonObject(with:Data(now.json.utf8)) as? [String:Any]) ?? [:]
        func canonical(_ value: Any) throws -> Data { try JSONSerialization.data(withJSONObject:value,options:[.sortedKeys]) }
        let cellsWhole: Bool = try canonical(material["approvedSnapshots"] ?? [Any]()) == canonical([one])
        let unchanged: Bool = cellsWhole && material["reference"] as? String == "selectedColumns: A\n\n"
            && material["currentQuestion"] as? String == simple.question
        try check(10 * nowBytes <= earlierBytes && unchanged && now.instructions == (try routed(.claude,simple)).text,
                  "an ordinary worksheet question to Claude shrinks from \(earlierBytes) to \(nowBytes) UTF-8 bytes in this fixture, with its cells whole")
        let asked = try ApprovedAIContext.claudePrompt(question:method.question,purpose:.worksheet,messages:[["role":"user","text":method.question]],
                                                       instructions:instructions,reference:whole,notes:[],snapshots:[one])
        let fullAsked = try ApprovedAIContext.prompt(provider:.claude,question:method.question,purpose:.worksheet,
                                                     messages:[["role":"user","text":method.question]],instructions:instructions,
                                                     reference:whole,notes:[],snapshots:[one])
        try check(asked.instructions == fullAsked.instructions && asked.json == fullAsked.json,
                  "a worksheet method question to Claude is the complete request, byte for byte as before")
        let alone = try ApprovedAIContext.claudePrompt(question:"What is a P value?",purpose:.worksheet,
                                                       messages:[["role":"user","text":"Earlier"],["role":"assistant","text":"EARLIER_REPLY"],
                                                                 ["role":"user","text":"What is a P value?"]],
                                                       instructions:instructions,reference:whole,notes:[],snapshots:[],currentOnly:true)
        try check(alone.instructions.contains(" Only this question is available.") && !alone.json.contains("EARLIER_REPLY")
                  && alone.json.contains(#""reference":"""#),
                  "a question sent alone to Claude carries no earlier message and no reference")
    }
    static func protocolTests() async throws {
        try recentChatTest()
        try snapshotRoutingTest()
        try splitBracketTests()
        let config = CopilotRegistration.organisation
        let locked = ["AIProvider":"MicrosoftCopilot","CopilotTenantId":config.tenant,"CopilotClientId":config.client]
        let policy = AIProviderPolicy(managed:locked,preferred:.chatGPT)
        try check(policy.locked && policy.allows(.copilot) && !policy.allows(.chatGPT),"Copilot only overrides a saved ChatGPT choice")
        try check(AIProviderPolicy(managed:locked,preferred:.copilot,disabled:true).blocked,"DisableOnlineTutor has priority")
        try check(AIProviderPolicy(managed:["AIProvider":"ChatGPT"],preferred:.copilot).allows(.chatGPT),"managed ChatGPT only")
        let none = AIProviderPolicy(managed:[:],preferred:.copilot)
        try check(none.registration == nil && none.needsChoice && !none.blocked && none.choosable == [.chatGPT,.claude,.gemini] &&
                  !AIProvider.available.contains(where:none.allows),"without an organisation's set-up a saved Copilot choice starts no provider")
        let own = AIProviderPolicy(managed:["CopilotTenantId":config.tenant,"CopilotClientId":config.client],preferred:.copilot)
        try check(!own.locked && !own.needsChoice && own.allows(.copilot) && own.registration == config && own.offered == AIProvider.available,
                  "an organisation's own registration offers Copilot beside the others")
        let free = AIProviderPolicy(managed:[:],preferred:.chatGPT)
        let listed: Bool = free.offered == AIProvider.available && none.offered == AIProvider.available && free.asksForCopilot && none.asksForCopilot
        let unchosen: Bool = !free.choosable.contains(.copilot) && !free.offersCopilot && !free.allows(.copilot)
        try check(listed && unchosen && !own.asksForCopilot && AIProviderPolicy(managed:[:],preferred:.claude).allows(.claude),
                  "where no organisation has set Copilot up it is listed, to ask IT for it, and cannot be made the provider; the others are unaffected")
        let fixed = AIProviderPolicy(managed:["AIProvider":"ChatGPT"],preferred:.chatGPT)
        let off = AIProviderPolicy(managed:[:],preferred:.chatGPT,disabled:true)
        try check(!fixed.offered.contains(.copilot) && !fixed.asksForCopilot && !off.asksForCopilot,
                  "Copilot is not listed for the request where IT has fixed another provider, and is not asked for where online AI is off")
        try check(!AIProviderPolicy(managed:[:],preferred:.chatGPT).locked,"unmanaged user can choose")
        for key in ["CopilotTenantId","CopilotClientId"] {
            for bad in [nil, "", "not-a-guid", "00000000-0000-0000-0000-000000000000"] as [String?] {
                var broken = locked
                broken[key] = bad
                let p = AIProviderPolicy(managed:broken,preferred:.chatGPT)
                try check(p.blocked && !p.allows(.copilot) && !p.allows(.chatGPT),"missing or invalid \(key) blocks both providers")
            }
        }
        for bad: Any in ["Unknown","",true,0] {
            try check(AIProviderPolicy(managed:["AIProvider":bad],preferred:.chatGPT).blocked,"malformed provider fails closed")
        }
        let store = FixtureCredentials(), mock = FixtureHTTP()
        let secret = Data(repeating:7,count:32)
        var permitted = true
        func client() -> CopilotClient {
            CopilotClient(registration:config,secret:secret,credentials:store,http:mock,permitted:{permitted})
        }
        let origin = client()
        try await origin.refreshAccount()
        try check(mock.requests.isEmpty && origin.recipient == nil,"no network or login without a saved grant")
        let flow = try CopilotSignIn(registration:config,port:3456)
        let path = "GET /?state=\(flow.state)&code=ok HTTP/1.1\r\nHost: localhost:3456\r\n\r\n"
        for invalid in [path.replacingOccurrences(of:"localhost",with:"other.invalid"),
                        path.replacingOccurrences(of:flow.state,with:"wrong"),
                        path.replacingOccurrences(of:"GET ",with:"POST "),
                        path.replacingOccurrences(of:"/?",with:"/bad?"),
                        path.replacingOccurrences(of:"/?",with:"/?state=\(flow.state)&")] {
            try check(flow.callback(invalid) == nil,"invalid loopback response ignored")
        }
        try check((try? flow.callback(path)?.get()) == "ok","matching loopback response accepted")
        mock.nonce = "right"
        for (key,value) in [("aud","wrong" as Any),("tid","other"),("iss","https://other.invalid"),("oid",""),("sub",""),("nonce","wrong"),("exp",1),("nbf",Date().timeIntervalSince1970+3600)] {
            let response = try mock.token([key:value])
            try check((try? CopilotIdentity.fromTokenResponse(response,registration:config,nonce:"right",previous:nil)) == nil,
                      "ID token rejects invalid \(key)")
        }
        mock.nonce = nil
        store.items[config.key] = CopilotGrant(user:mock.user,refresh:"first")
        try await origin.refreshAccount()
        guard let expected = origin.recipient else { throw CopilotFailure.invalidAccount }
        let relaunched = client()
        try await relaunched.refreshAccount()
        try check(relaunched.recipient == expected && !expected.contains("demo") && !expected.contains(mock.user),
                  "a new connection restores the saved account without disclosing identity in the recipient key")
        try check(expected != AIRecipient.key(provider:"chatgpt",userID:mock.user,accountID:config.key,secret:secret),
                  "even identical ids have separate recipients across providers")
        let wrong = CopilotGrant(user:"00000000-0000-4000-9000-000000000002",refresh:"other")
        try check((try? CopilotIdentity.fromTokenResponse(mock.token(),registration:config,nonce:nil,previous:wrong)) == nil,
                  "same email but a different object id cannot inherit a grant")
        let body = try CopilotClient.body(question:"ASK",purpose:.worksheet,
            messages:[["role":"user","local":"true","text":"LOCAL"],["role":"assistant","text":"recent","reads":"PRIVATE"],["role":"user","text":"ASK"]],
            instructions:"test",reference:"",notes:[],snapshots:[])
        var sent = 0
        let approved = ApprovedAIContext(delivered:{sent += 1})
        func ask() async throws -> String {
            try await relaunched.ask(expected:expected,question:"ASK",body:body,context:approved)
        }
        for status in [200,201] {
            mock.createStatus = status
            let answer = try await ask()
            try check(answer == "Reply from Copilot \(sent)" && mock.opened == sent,"new conversation and final answer for HTTP \(status)")
        }
        try check(!mock.latest.contains("PRIVATE") && !mock.latest.contains("LOCAL") && mock.latest.contains("recent"),"no private dictionary fields or local turns in provider history")
        for chat in mock.chats {
            let context = chat["contextualResources"] as? [String:[String:Bool]]
            try check(context?["webContext"]?["isWebEnabled"] == false && (chat["locationHint"] as? [String:String])?["timeZone"] == TimeZone.current.identifier,
                      "web search disabled and IANA time zone set on each turn")
        }
        let total = sent
        mock.beforeChat = { permitted = false }
        do { _ = try await ask(); throw CopilotFailure.invalidReply }
        catch is AIRecipientChanged { try check(total == sent,"policy change between create and chat sends nothing") }
        permitted = true
        mock.beforeChat = { store.items[config.key] = wrong }
        do { _ = try await ask(); throw CopilotFailure.invalidReply }
        catch is AIRecipientChanged { try check(total == sent,"another app signed in a different user before chat") }
        try check(relaunched.recipient == nil,"external sign-out or switch clears the previous display")
        store.items[config.key] = originGrant(mock.user)
        try await relaunched.refreshAccount()
        mock.duringChat = { permitted = false }
        do { _ = try await ask(); throw CopilotFailure.invalidReply }
        catch let change as AIRecipientChanged { try check(change.sent && sent == total+1,"change after dispatch retains the receipt and discards the reply") }
        permitted = true
        for (status,reason) in [(403,CopilotFailure.denied),(429,.busy),(500,.unavailable)] {
            mock.chatStatus = status
            do { _ = try await ask(); throw CopilotFailure.invalidReply }
            catch let e as CopilotFailure { try check(e == reason && !e.localizedDescription.contains("PRIVATE_BODY"),"safe HTTP \(status) error, no fallback") }
        }
        // Windows' rule (CopilotClient.Chat.cs): exactly one "error" field whose value is the string QuotaExhausted, in a
        // body of at most 1,024 bytes. The first line is the reply Microsoft sent on 21 December 2026.
        let codes: [(String,CopilotFailure)] = [
            (#"{"error":"QuotaExhausted","message":"PRIVATE_BODY"}"#, .quota),
            (#"{"message":"PRIVATE_BODY","error":"QuotaExhausted","extra":{"error":"Other"}}"#, .quota),
            (#"{"\u0065rror":"QuotaExhausted"}"#, .quota),
            (#"{"error":"QuotaExhausted","error":"QuotaExhausted"}"#, .denied),
            (#"{"error":"Other","error":"QuotaExhausted"}"#, .denied),
            (#"{"error":"quotaexhausted"}"#, .denied),
            (#"{"Error":"QuotaExhausted"}"#, .denied),
            (#"{"error":{"code":"QuotaExhausted","message":"PRIVATE_BODY"}}"#, .denied),
            (#"{"error":{"code":"Forbidden","innerError":{"code":"QuotaExhausted"}}}"#, .denied),
            (#"{"error":"Forbidden","message":"QuotaExhausted PRIVATE_BODY"}"#, .denied),
            (#"[{"error":"QuotaExhausted"}]"#, .denied),
            (#"{"error":"QuotaExhausted","message":""# + String(repeating:"x",count:1000) + #""}"#, .denied),
            ("QuotaExhausted PRIVATE_BODY", .denied)
        ]
        for creating in [true,false] {
            mock.createStatus = creating ? 403 : 201
            mock.chatStatus = creating ? 200 : 403
            for (json,reason) in codes {
                let prior = store.items[config.key], initial = mock.requests.count, before = sent
                mock.workIQFailureBody = Data(json.utf8)
                do { _ = try await ask(); throw CopilotFailure.invalidReply }
                catch let e as CopilotFailure {
                    try check(e == reason && !e.localizedDescription.contains("PRIVATE_BODY") &&
                              e.localizedDescription.contains("Work IQ quota is exhausted") == (reason == .quota) &&
                              e.localizedDescription.contains("spending limit"),
                              "only Work IQ's exact quota code gives the exhausted quota message at \(creating ? "creation" : "chat")")
                    try check(mock.requests.count == initial + (creating ? 1 : 2) && sent == before + (creating ? 0 : 1) &&
                              relaunched.recipient == expected && prior != nil && store.items[config.key] == prior,
                              "no automatic retry, receipt only after dispatch and Microsoft account retained")
                }
            }
        }
        mock.workIQFailureBody = nil
        mock.chatStatus = 200
        mock.duringChat = { relaunched.cancelReply(); try Task.checkCancellation() }
        do { _ = try await ask(); throw CopilotFailure.invalidReply }
        catch is CancellationError { try check(true,"Stop cancels the active request") }
        store.items[config.key] = wrong
        do { try relaunched.signOut(); throw CopilotFailure.invalidReply }
        catch CopilotFailure.changed {
            try check(relaunched.recipient == nil && store.items[config.key] == wrong,"stale Sign Out cannot remove another window’s Microsoft account")
        }
        store.items[config.key] = originGrant(mock.user)
        // A check that could not be made says nothing about the sign-in: it is kept, and AI Options offers Retry.
        for failure in [CopilotFailure.connection,.timeout] {
            let offline = client(), saved = store.items[config.key]
            mock.tokenError = failure
            do { try await offline.refreshAccount(); throw CopilotFailure.invalidReply }
            catch let e as CopilotFailure { try check(e == failure && offline.snapshot().state == .offline && store.items[config.key] == saved && saved != nil,
                                                     "the saved sign-in is kept for Retry when its check fails: \(failure)") }
            mock.tokenError = nil
            try await offline.refreshAccount()
            try check(offline.snapshot().state == .connected && offline.recipient == expected,"Retry connects the same account: \(failure)")
        }
        // A 401 ends the sign-in that was refused, at either request, and the question is not sent again.
        for step in ["the new conversation","the question"] {
            let refused = client()
            store.items[config.key] = originGrant(mock.user)
            try await refused.refreshAccount()
            let (asked,opened) = (mock.chats.count,mock.opened)
            if step == "the question" { mock.chatStatus = 401 } else { mock.createStatus = 401 }
            do { _ = try await refused.ask(expected:expected,question:"ASK",body:body,context:approved); throw CopilotFailure.invalidReply }
            catch let e as CopilotFailure { try check(e == .expired && refused.snapshot().state == .signedOut && store.items[config.key] == nil,"401 on \(step) ends that sign-in") }
            try check(mock.opened == opened+1 && mock.chats.count == asked + (step == "the question" ? 1 : 0),"401 on \(step): nothing is sent again")
            mock.chatStatus = 200; mock.createStatus = 201
            // Another StatsDirect has signed the same person in again meanwhile: that sign-in is not the refused one.
            let newer = CopilotGrant(user:mock.user,refresh:"newer")
            store.items[config.key] = originGrant(mock.user)
            try await refused.refreshAccount()
            if step == "the question" { mock.chatStatus = 401; mock.duringChat = { store.items[config.key] = newer } }
            else { mock.createStatus = 401; mock.beforeChat = { store.items[config.key] = newer } }
            do { _ = try await refused.ask(expected:expected,question:"ASK",body:body,context:approved); throw CopilotFailure.invalidReply }
            catch {
                let ended = (error as? CopilotFailure) == .expired || (error as? AIRecipientChanged)?.signedOut == true
                try check(ended && refused.recipient == nil && store.items[config.key] == newer,"401 on \(step) leaves another window’s newer sign-in saved")
            }
            try check(mock.opened == opened+2 && mock.chats.count == asked + (step == "the question" ? 2 : 0),"401 on \(step) beside a newer sign-in: nothing is sent again")
            mock.chatStatus = 200; mock.createStatus = 201
            // This window itself renewed the sign-in while Microsoft was replying.
            store.items[config.key] = originGrant(mock.user)
            try await refused.refreshAccount()
            let renew: () async throws -> Void = {
                store.items[config.key] = newer
                try await refused.refreshAccount()
            }
            if step == "the question" { mock.chatStatus = 401; mock.duringChat = renew } else { mock.createStatus = 401; mock.beforeChat = renew }
            do { _ = try await refused.ask(expected:expected,question:"ASK",body:body,context:approved); throw CopilotFailure.invalidReply }
            catch let e as ChatGPTTutor.Failure {
                try check(e.message == "The Microsoft sign-in changed. Check AI Options and try again." && refused.recipient == expected && store.items[config.key] != nil,
                          "401 on \(step) for a sign-in already renewed keeps the new one")
            }
            mock.chatStatus = 200; mock.createStatus = 201
        }
        store.items[config.key] = originGrant(mock.user)
        mock.tokenStatus = 400
        let expired = client()
        do { try await expired.refreshAccount(); throw CopilotFailure.invalidReply }
        catch let e as CopilotFailure { try check(e == .expired && expired.snapshot().state == .signedOut,"expired sign-in needs user action") }
        try check(store.items[config.key] == nil,"expired grant does not block the next interactive sign-in")
        try relaunched.signOut()
        try check(store.items.isEmpty && relaunched.recipient == nil,"sign-out clears just this registration")
    }
    static func originGrant(_ user: String) -> CopilotGrant { CopilotGrant(user:user,refresh:"synthetic-grant") }

    static func integration(_ v: Viewer,scratch: URL) async throws {
        let store = FixtureCredentials(), mock = FixtureHTTP()
        let organisation = ["CopilotTenantId":mock.config.tenant,"CopilotClientId":mock.config.client]
        var managed: [String:Any] = organisation
        v.aiService = AIService(v,credentials:store,http:mock,policy:{
            AIProviderPolicy(managed:managed,preferred:AIProviderPreference.defaultProvider,disabled:TutorPolicy.disabled)
        })
        let options = v.aiOptions
        var signIn: URL?
        options.openBrowser = { signIn = $0; return true }
        // Switch with the native picker. No external browser or application is used.
        let label = "Microsoft Copilot (work or school)"
        func choose(_ title: String) throws {
            guard let item = options.providerPopup.item(withTitle:title), let action = options.providerPopup.action else { throw CopilotFailure.changed }
            options.providerPopup.select(item)
            _ = options.providerPopup.sendAction(action,to:options.providerPopup.target)
        }
        try choose(label)
        v.openAIOptions()
        try await wait("provider choice") { !v.openingTutorConnection && options.primary.title == "Sign in to Microsoft Copilot…" && options.primary.isEnabled }
        try check(options.providerPopup.isEnabled && options.providerPopup.titleOfSelectedItem == label && !options.detail.stringValue.contains("StatsDirect Ltd") &&
                  options.detail.stringValue == "Sign in with your Microsoft 365 work or school account. Your draft is kept.",
                  "exact provider label, and the sign-in asks for a work or school account")
        try ClaudeChecks.render(options.window,"copilot")
        try check(options.status.stringValue == "Not signed in" && mock.requests.isEmpty && signIn == nil,"choosing Copilot restores passively")
        options.primary.performClick(nil)
        try await wait("browser request") { signIn != nil }
        guard let url = signIn, let items = URLComponents(url:url,resolvingAgainstBaseURL:false)?.queryItems else { throw CopilotFailure.signIn }
        let fields = Dictionary(uniqueKeysWithValues:items.map { ($0.name,$0.value ?? "") })
        try check(url.host == "login.microsoftonline.com" && url.path == "/\(mock.config.tenant)/oauth2/v2.0/authorize" &&
                  fields["client_id"] == mock.config.client && fields["code_challenge_method"] == "S256" &&
                  fields["scope"] == CopilotSignIn.scope && fields["client_secret"] == nil,"tenant-specific delegated auth, PKCE S256 and no client secret")
        guard let state = fields["state"], let redirect = fields["redirect_uri"], redirect.hasPrefix("http://localhost:"),
              let callback = URL(string:redirect+"/?code=mock-code&state="+state) else { throw CopilotFailure.signIn }
        mock.nonce = fields["nonce"]
        let local = URLSession(configuration:.ephemeral)
        let (_,response) = try await local.data(from:callback)
        try check((response as? HTTPURLResponse)?.statusCode == 200,"real local sign-in listener received synthetic OAuth callback")
        try await wait("work account connected") { v.aiService.recipient != nil && options.secondary.title == "Sign Out" }
        let form = String(decoding:mock.requests.first?.httpBody ?? Data(),as:UTF8.self)
        let verify = URLComponents(string:"https://example.invalid/?"+form)?.queryItems?.first { $0.name == "code_verifier" }?.value ?? ""
        try check(!verify.isEmpty && fields["code_challenge"] == CopilotSignIn.base64url(Data(SHA256.hash(data:Data(verify.utf8)))) &&
                  form.contains("code=mock-code") && !form.contains("client_secret"),"token exchange proves the original PKCE challenge")
        try check(options.status.stringValue.contains("demo@example.invalid") && options.modelPopup.isHiddenOrHasHiddenAncestor &&
                  options.effortPopup.isHiddenOrHasHiddenAncestor && options.allowance.isHiddenOrHasHiddenAncestor,"Copilot account visible, ChatGPT controls hidden")
        try check(options.paragraphs.allSatisfy { !$0.stringValue.contains("ChatGPT") } &&
                  options.paragraphs.contains { $0.stringValue.contains("Microsoft 365") },"Microsoft context explained, no ChatGPT plan text")
        let original = v.aiService.recipient
        managed = ["AIProvider":"MicrosoftCopilot","CopilotTenantId":mock.config.tenant,"CopilotClientId":mock.config.client]
        v.aiService.synchronise()
        try await v.aiService.refreshAccount()
        try check(!options.providerPopup.isEnabled && options.providerPopup.titleOfSelectedItem == label &&
                  options.detail.stringValue.contains("requires Microsoft Copilot"),"managed picker identifies locked Copilot")
        try choose("ChatGPT, from OpenAI")
        try check(v.aiService.provider == .copilot && options.providerPopup.titleOfSelectedItem == label && v.aiService.recipient == original,
                  "programmatic picker change cannot override IT")
        options.window.performClose(nil)
        guard let worksheet = v.active else { throw CopilotFailure.changed }
        v.openWorksheetAI(worksheet)
        guard let pane = v.worksheetAI else { throw CopilotFailure.changed }
        do {
            try await wait("blank worksheet", seconds: 60) { pane.visible && worksheet.gridPageReady && !worksheet.web.isLoading &&
                worksheet.pendingWorkbook == nil && worksheet.aiWorksheet != nil && !v.aiService.isCheckingAccount }
        } catch {
            // The first page of a new process. It takes two or three seconds on the hosted machine, but once took more than twenty.
            print("NOTE: pane \(pane.visible), page ready \(worksheet.gridPageReady), page loading \(worksheet.web.isLoading)")
            print("NOTE: workbook waiting \(worksheet.pendingWorkbook != nil), state read \(worksheet.aiWorksheet != nil), account check \(v.aiService.isCheckingAccount)")
            fflush(stdout); throw error
        }
        func grid(_ doc: Document,_ script: String) async throws {
            _ = try await doc.web.callAsyncJavaScript(script + ";return true",arguments:[:],in:nil,contentWorld:.page)
        }
        func submit(_ question:String) async throws {
            pane.input.string = question; pane.send()
            try await wait(question) { !pane.isBusy }
        }
        func noCellData() -> Bool { !mock.latest.contains("QZAGE") && !mock.latest.contains("unselected_QZ") && mock.snapshots.isEmpty }
        // A closed sharing stack can detach its hidden views. Only click a control once it is in the window.
        func openSharing() async throws {
            pane.view.layoutSubtreeIfNeeded()
            if pane.share.window == nil || pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
            try await wait("attached Share checkbox") {
                pane.view.layoutSubtreeIfNeeded()
                return pane.share.window != nil && !pane.share.isHiddenOrHasHiddenAncestor && pane.share.isEnabled
            }
        }
        // The paste hook captures a render's store. Load the whole synthetic sheet into the current workbook,
        // even if React has not yet replaced the bridge for the opening untitled sheet.
        try await grid(worksheet,"""
            const g=statsDirectGrid;
            await g.loadWorkbook({name:'Synthetic',sheets:[{name:'Ages',rows:100,columns:8,headerRow:false,
              cells:['QZAGE','26','53','68','unselected_QZ'].map((text,row) =>
                ({col:0,row,text,kind:row===0 || row===4 ? 'text' : 'number'}))}]});
            g.selectCells({x:0,y:1,width:1,height:3})
            """)
        try await wait("Ages A2:A4 in AI Assist") {
            worksheet.aiWorksheet?.sheetName == "Ages" && worksheet.aiWorksheet?.hasData == true &&
                worksheet.aiWorksheet?.label == "A2:A4"
        }
        let fixture = try await worksheet.web.evaluateJavaScript("""
            (() => { const g = statsDirectGrid, a = g.copilotSelection();
              return a.firstRow === 2 && a.lastRow === 4 && a.columns?.length === 1 && a.columns[0] === 0
                && g.worksheetAIData(a).columns[0].values.join(',') === '26,53,68'
                && g.tutorData({columns:[0],firstRow:1,lastRow:5}).columns[0].values.join(',') === 'QZAGE,26,53,68,unselected_QZ'; })()
            """)
        try check(fixture as? Bool == true, "the local synthetic sheet has three selected numbers and both outside markers")
        if CommandLine.arguments.contains("--audit-unshared") { try await auditUnshared(pane,mock:mock); return }
        if CommandLine.arguments.contains("--audit-script") { try await auditScriptHistory(v,mock:mock); return }
        let measure = CommandLine.arguments.contains("--measure-economy") || CommandLine.arguments.contains("--audit-worksheet")
            || CommandLine.arguments.contains("--audit-learning")
        if !measure {
            try await submit("Private turn")
            try check(mock.latestJSON["currentQuestion"] as? String == "Private turn" && noCellData(),"sharing off sends no worksheet details")
            try check(!CopilotChecks.carriesMethodList(mock.latestJSON["reference"] as? String),
                      "an ordinary question leaves out the method list")
            try await submit("Which StatsDirect method compares these groups?")
            try check(CopilotChecks.carriesMethodList(mock.latestJSON["reference"] as? String),
                      "a worksheet question to Copilot carries the list of StatsDirect's methods by menu, in the request's reference")
        }
        try await openSharing()
        if pane.share.state == .off { pane.share.performClick(nil) }
        try await wait("pending sharing approval with Send disabled") {
            pane.view.layoutSubtreeIfNeeded()
            return pane.share.state == .on && pane.confirm.window != nil && !pane.confirm.isHiddenOrHasHiddenAncestor &&
                pane.confirm.isEnabled && pane.confirm.state == .off && !pane.sendButton.isEnabled
        }
        let before = mock.requests.count
        try await submit("Pending approval")
        try check(mock.requests.count == before,"sharing alone cannot send anything")
        if pane.confirm.state == .off { pane.confirm.performClick(nil) }
        try await wait("confirmed sharing and enabled Send for A2:A4") {
            pane.share.state == .on && pane.confirm.state == .on && pane.sendButton.isEnabled &&
                pane.sharingButton.title == "Workbook shared" && worksheet.aiWorksheet?.label == "A2:A4"
        }
        if CommandLine.arguments.contains("--audit-worksheet") { try await auditWorksheet(v,worksheet,pane,mock); return }
        if CommandLine.arguments.contains("--audit-learning") { try await auditLearning(v,mock:mock,book:worksheet); return }
        if measure { try await measureWorksheetTraffic(pane, mock); return }
        let asked = mock.chats.count, question = "What is the mean age?"
        try await submit(question)
        // !isBusy also holds after a refusal. Never read the previous private turn as this reply.
        try check(mock.chats.count == asked + 1 && mock.latestJSON["currentQuestion"] as? String == question,
                  "one new approved Copilot question (dispatches \(mock.chats.count - asked), notice \(StreamingChecks.label(pane.view, "worksheet-ai-notice")))")
        try check(!mock.latest.contains("unselected_QZ"), "the Copilot request excludes unselected A5")
        let data = mock.snapshots.first
        let columns = data?["columns"] as? [[String:Any]]
        let values = columns?.first?["values"] as? [String]
        try check(mock.snapshots.count == 1 && columns?.count == 1 && values == ["26","53","68"],
                  "A2:A4 supplies only the three synthetic values (snapshots \(mock.snapshots.count), values \(values?.count ?? 0))")
        try check(!(data?["rCode"] as? String ?? "").isEmpty, "A2:A4 supplies an R binding")
        try check(pane.share.title.contains("Microsoft Copilot") && pane.sendButton.toolTip?.contains("demo@example.invalid") == true,
                  "worksheet sharing and Send identify Microsoft Copilot and the account")
        try verifyR(data,expected:49,count:3)
        // Windows 5.4.12: with no block selected the whole worksheet in view goes, and its record says so.
        try await grid(worksheet,"statsDirectGrid.selectCells({x:2,y:7,width:1,height:1})")
        try await wait("a cursor on the synthetic sheet") { worksheet.aiWorksheet?.singleCell == true }
        try await submit("What does the worksheet hold?")
        let whole = mock.snapshots.first, held = ((whole?["columns"] as? [[String:Any]])?.first?["values"] as? [Any])?.compactMap { $0 as? String } ?? []
        try check(mock.snapshots.count == 1 && whole?["scope"] as? String == "worksheet" && whole?["highlighted"] == nil
                  && (whole?["columns"] as? [[String:Any]])?.count == 1 && held.contains("26") && held.contains("68") && held.contains("unselected_QZ")
                  && StreamingChecks.label(pane.view, "worksheet-ai-notice").isEmpty,
                  "with only a cursor the whole worksheet in view goes, marked as such (snapshots \(mock.snapshots.count), values \(held), notice \(StreamingChecks.label(pane.view, "worksheet-ai-notice")))")
        try await grid(worksheet,"statsDirectGrid.selectCells({x:0,y:1,width:1,height:3})")
        try await wait("A2:A4 selected again") { worksheet.aiWorksheet?.label == "A2:A4" }
        try await openSharing()
        if pane.share.state == .on { pane.share.performClick(nil) }
        try await submit("Follow-up without sharing")
        try check(noCellData() && !mock.latest.contains("What is the mean age?") &&
                  (mock.latestJSON["earlierMessages"] as? [Any])?.isEmpty == true,
                  "turning sharing off withholds the earlier question, answer, worksheet and receipt")
        // An import closes the untouched startup sheet. Keep this synthetic worksheet for Claude's later
        // cross-provider checks by making a real edit after the grid has bound the loaded sheet.
        try await grid(worksheet,"statsDirectGrid.setCellText({col:0,row:5,text:'unselected_QZ'})")
        try await wait("edited synthetic sheet before Example import") {
            worksheet.gridDirty && worksheet.gridVersion > 0
        }
        let oldIDs = Set(v.documents.map(\.id))
        v.openExampleWorkbook()
        try await wait("verified Example workbook") {
            guard let doc=v.active, !oldIDs.contains(doc.id), doc.isDistributedExample, doc.aiWorksheet?.hasData == true else { return false }
            return pane.workbookID == doc.id && pane.share.state == .on && pane.confirm.state == .on
        }
        try check(v.documents.first(where: { $0.kind == "grid" }) === worksheet,
                  "opening the Example retained the synthetic worksheet for Claude")
        guard let book = v.active else { throw CopilotFailure.changed }
        if CommandLine.arguments.contains("--guide-workflow") {
            try await localPairedWorkflow(v,pane:pane,book:book,mock:mock)
            return
        }
        func cells(_ height: Int) async throws {
            try await grid(book,"statsDirectGrid.selectCells({x:0,y:1,width:2,height:\(height)})")
            try await wait("A2:B\(height+1)") { book.aiWorksheet?.label.contains("A2:B\(height+1)") == true }
        }
        for n in [5,9] {
            try await cells(n)
            try await submit("Use just my selected \(n) pairs")
            let data = mock.snapshots.first
            let columns = data?["columns"] as? [[String:Any]]
            try check(data?["rowCount"] as? Int == n && columns?.count == 2 && data?["lastRow"] as? Int == n+1,
                      "public Example has exactly \(n) selected pairs")
            try check(data?["rowCoverage"] == nil && !mock.latest.contains("Data in these columns span"),
                      "no metadata about unselected rows in the provider snapshot or its R code")
            // Windows 5.4.13 (d8977af0): the read's header-row marker stays on this computer.
            try check(data != nil && data?["headerRow"] == nil && !mock.latest.contains("headerRow"),
                      "Copilot receives no header-row marker with the selected cells")
            try verifyR(data,expected:n == 5 ? 62.6 : 56.11111111111111,count:n)
            try check(!mock.latest.contains("What is the mean age?") && !mock.latest.contains("unselected_QZ"),"no other workbook context")
            try await wait("receipt for \(n) pairs") {
                let lines = try? await pane.transcript.web.evaluateJavaScript("Array.from(document.querySelectorAll('article.assistant')).at(-1)?.textContent")
                return (lines as? String)?.contains("A2:B\(n+1)") == true
            }
            try check(true,"Data used receipt in the actual WebKit transcript for \(n) pairs")
        }
        // Copilot has wrapped the lookup between its two opening brackets, which R cannot read (Iain, 17 December 2026).
        mock.answer = { "```r\ndat <- .statsdirect_data[\n  [\"" + (mock.snapshots.first?["datasetId"] as? String ?? "") + "\"]\n]\nx <- as.numeric(dat[[1]]) - as.numeric(dat[[2]])\n```" }
        try await submit("Give me R for the selected pairs")
        mock.answer = nil
        let split = try await pane.transcript.web.evaluateJavaScript("Array.from(document.querySelectorAll('article.assistant')).at(-1)?.querySelector('pre')?.textContent") as? String ?? ""
        try check(split.contains("dat <- .statsdirect_data[[\""),"the pane shows the lookup that R can read")
        try runR((mock.snapshots.first?["rCode"] as? String ?? "stop()") + "\n" + split + "\nstopifnot(length(x) == 9, abs(mean(x) - 56.11111111111111) < 1e-8)",
                 "R ran the repaired lookup on the selected pairs")
        let previous = mock.chats.count
        mock.beforeChat = { try await cells(5) }
        try await submit("Stale selection")
        try check(previous == mock.chats.count && pane.input.string == "Stale selection" && !pane.conversationMessages.contains { $0["text"] == "Stale selection" },
                  "changed selection before dispatch refused: the draft waits in its box and leaves the conversation")
        try await grid(book,"statsDirectGrid.selectCells({x:0,y:1,width:1,height:1})")
        try await wait("cursor") { book.aiWorksheet?.singleCell == true }
        try await submit("Only a cursor")
        // Windows 5.4.12: with no block selected the whole worksheet in view goes. The Example is too large to go whole,
        // so no cells go and the status line says why, where it cannot be missed.
        try check(mock.snapshots.isEmpty && mock.latestJSON["currentQuestion"] as? String == "Only a cursor"
                  && StreamingChecks.label(pane.view, "worksheet-ai-notice") == ScriptAIContext.snapshotTooLarge && pane.noticeWarns,
                  "with only a cursor in a worksheet too large to send whole, the question goes without cells and the status line says so (snapshots \(mock.snapshots.count), notice \(StreamingChecks.label(pane.view, "worksheet-ai-notice")))")
        let report = v.makeReport()
        report.title = "PRIVATE_REPORT_TITLE"
        v.appendReport(ReportEntry(id:UUID().uuidString,title:"Paired Student t test",operation:"TPaired",
            body:"<p>Mean of differences = 56.111111 (n = 9)</p><p>QZVISIBLE_RESULT</p>",record:nil),to:report)
        try await wait("foreground report") {
            let text = try? await report.web.evaluateJavaScript("document.body.innerText")
            return v.active === report && (text as? String)?.contains("QZVISIBLE_RESULT") == true && pane.visible
        }
        try await submit("How do I learn statistics?")
        try check(mock.latestJSON["currentQuestion"] as? String == "How do I learn statistics?" &&
                  !mock.latest.contains("QZVISIBLE_RESULT") && pane.clarification == nil,"general question leaves the foreground report alone")
        let prior = mock.requests.count
        try await submit("Interpret these results")
        try check(pane.clarification?.card.reportID == report.id && mock.requests.count == prior,"permission card precedes every remote call")
        try await submit("No.")
        try check(pane.clarification == nil && mock.requests.count == prior,"typed No stays local")
        try await submit("Explain this report QZ_DISMISSED")
        try check(pane.clarification?.card.reportID == report.id && mock.requests.count == prior,"second report request also waits locally")
        try await submit("How should I learn about statistics?")
        try check(mock.latestJSON["currentQuestion"] as? String == "How should I learn about statistics?" &&
                  !mock.latest.contains("Interpret these results") && !mock.latest.contains("QZ_DISMISSED") &&
                  !mock.latest.contains(WorksheetAIPane.reportNotReadReply) && !mock.latest.contains("Stale selection"),
                  "declined, dismissed and unsent questions stay local on a later turn")
        // A plain request to explain stays on this computer for Copilot (worksheetEconomyChecks). Asked of Copilot in so
        // many words, it goes with the approved results.
        try await submit("Ask Copilot: Explain these results")
        mock.nextAnswer = "QZ_WORKSHEET_QUOTED_542"
        try await submit("Yes.")
        try check(mock.latestJSON["currentQuestion"] as? String == "Ask Copilot: Explain these results" && mock.latest.contains("QZVISIBLE_RESULT") &&
                  !mock.latest.contains("PRIVATE_REPORT_TITLE"),"typed Yes resumes the exact question with approved visible results only")
        try await submit("How can I get help?")
        try check(!mock.snapshots.contains { $0["results"] != nil } && !mock.latest.contains("QZVISIBLE_RESULT") && mock.latest.contains("QZ_WORKSHEET_QUOTED_542") &&
                  !mock.latest.contains("QZ_DISMISSED"),"same consent preserves history without attaching an unrelated report")
        func changeSharing(_ enabled: Bool) {
            if pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
            if (pane.share.state == .on) != enabled { pane.share.performClick(nil) }
            if enabled && pane.confirm.state == .off { pane.confirm.performClick(nil) }
        }
        changeSharing(false)
        changeSharing(true)
        try await submit("Ask Copilot: What does power mean?")
        try check(mock.latestJSON["currentQuestion"] as? String == "Ask Copilot: What does power mean?" &&
                  !mock.latest.contains("QZ_WORKSHEET_QUOTED_542") && !mock.latest.contains("Explain these results"),
                  "switching workbook sharing off and on before Send leaves report quotations local")
        let priorReapproval = mock.requests.count
        try await submit("Explain that report again")
        try check(pane.clarification?.card.reportID == report.id && mock.requests.count == priorReapproval,"renewed sharing still needs report approval")
        try await submit("No")
        try await worksheetEconomyChecks(v,pane:pane,mock:mock,book:book,report:report)
        try await moreSurfaces(v,pane:pane,mock:mock,report:report)
        v.aiSharing.approve()
        let last = mock.requests.count
        managed["CopilotTenantId"] = "invalid"
        v.aiService.synchronise()
        v.openAIOptions()
        try check(v.aiService.snapshot().state == .disabled && !v.aiSharing.accepted && options.primary.isHidden && !options.providerPopup.isEnabled &&
                  options.detail.stringValue.contains("Ask IT to check AIProvider, CopilotTenantId and CopilotClientId"),"invalid managed tenant disables AI and revokes approval")
        try check(mock.requests.count == last,"no provider traffic on invalid policy")
        managed.removeAll()
        v.aiService.synchronise()
        v.openAIOptions()
        let titles: [String] = ["ChatGPT, from OpenAI","Microsoft Copilot (work or school)","Claude (API key)","Google Gemini (via Antigravity)"]
        try check(options.providerPopup.itemTitles == titles && options.providerPopup.indexOfSelectedItem == -1 &&
                  options.providerPopup.isEnabled && options.primary.isHidden && options.secondary.isHidden && options.requestBlock.isHidden &&
                  options.detail.stringValue == "Microsoft Copilot is available only where your organisation has set it up. Choose a provider above." &&
                  options.paragraphs.allSatisfy(\.isHidden),"Copilot no longer set up: no provider is chosen, another is asked for, and Copilot is listed only to ask IT for it")
        try ClaudeChecks.render(options.window,"copilot-not-set-up")
        v.aiService.select(.copilot)
        try await Task.sleep(nanoseconds:400_000_000)
        try check(v.aiService.policy.needsChoice && v.aiService.recipient == nil && v.aiService.snapshot().state == .signedOut &&
                  v.aiService.runtime == nil && !v.openingTutorConnection && mock.requests.count == last,
                  "nothing is contacted and no other provider starts until one is chosen")
        managed = organisation
        v.aiService.synchronise()
        try await v.aiService.refreshAccount()
        v.aiSharing.approve()
        try choose("ChatGPT, from OpenAI")
        try await wait("switch to ChatGPT") { v.aiService.provider == .chatGPT && !v.openingTutorConnection }
        try check(!v.aiSharing.accepted && v.aiService.recipient == nil,"switching provider drops consent and previous identity")
        try choose(label)
        try await wait("return to Microsoft") { v.aiService.recipient == original && !v.openingTutorConnection }
        options.secondary.performClick(nil)
        try await wait("sign out") { v.aiService.recipient == nil }
        try check(store.items.isEmpty && options.status.stringValue == "Not signed in","Microsoft sign-out removes the isolated cached grant")
    }

    static func runR(_ code: String,_ what: String) throws {
        let executable = ProcessInfo.processInfo.environment["RSCRIPT"] ?? "/Library/Frameworks/R.framework/Resources/bin/Rscript"
        guard FileManager.default.isExecutableFile(atPath:executable) else { print("SKIP: optional Rscript unavailable"); return }
        let process = Process()
        process.executableURL = URL(fileURLWithPath:executable)
        process.arguments = ["--vanilla","-e",code]
        try process.run()
        process.waitUntilExit()
        try check(process.terminationStatus == 0,what)
    }
    // Replay the local binding generated by StatsDirect, never a model response.
    static func verifyR(_ data: [String:Any]?, expected: Double, count: Int) throws {
        let executable = ProcessInfo.processInfo.environment["RSCRIPT"] ?? "/Library/Frameworks/R.framework/Resources/bin/Rscript"
        guard FileManager.default.isExecutableFile(atPath:executable) else {
            print("SKIP: optional Rscript unavailable for \(count)-row binding")
            return
        }
        guard let code = data?["rCode"] as? String else { throw CopilotFailure.invalidReply }
        let process = Process()
        process.executableURL = URL(fileURLWithPath:executable)
        process.arguments = ["--vanilla","-e",code + """
        x <- .statsdirect_data[[1]]
        d <- as.numeric(x[[1]])
        if(length(x)==2) d <- d-as.numeric(x[[2]])
        stopifnot(length(d)==\(count),abs(mean(d)-\(expected))<1e-8)
        """]
        try process.run()
        process.waitUntilExit()
        try check(process.terminationStatus == 0,"R verified the actual \(count)-row snapshot against \(expected)")
    }

    static func moreSurfaces(_ v:Viewer,pane:WorksheetAIPane,mock:FixtureHTTP,report:Document) async throws {
        let ai = v.scriptAI
        ai.open(report)
        try await wait("report pane") { ai.visible && !ai.isBusy && v.aiService.account != nil }
        try check(ai.heading.stringValue.contains("Microsoft Copilot") && ai.shareScript.title.contains("Microsoft Copilot"),"Report AI names provider")
        ai.shareScript.state = .on; ai.sharingChanged()
        v.aiSharing.approve();ai.updateConnection()
        mock.nextAnswer = "QZ_REPORT_QUOTED_232"
        ai.input.string="What does my report show about the difference?";ai.send()
        try await wait("report reply") { !ai.isBusy }
        try check(mock.latestJSON["currentQuestion"] as? String == "What does my report show about the difference?" && mock.latest.contains("QZVISIBLE_RESULT"),"Report AI passes approved snapshot")
        // Windows 5.4.12: with Copilot a plain request to explain is answered on this computer from the report in front, a
        // term's meaning likewise, and a summary of selected cells belongs to the worksheet pane. None of them sends anything.
        let reportChats = mock.chats.count, reportRequests = mock.requests.count
        func last() -> [String:String] { ai.conversation?.messages.last ?? [:] }
        ai.input.string="Explain the latest result.";ai.send()
        try await wait("local report explanation") { !ai.isBusy && last()["role"] == "assistant" && last()["localOnly"] == "true" }
        try check(mock.requests.count == reportRequests && last()["text"] == WorksheetEconomy.heading + WorksheetEconomy.otherResult
                  && ai.notice.stringValue == WorksheetEconomy.localNotice && ai.input.string.isEmpty,
                  "Report AI answers a plain request to explain on this computer, and offers Copilot for a result that is not a paired t test (\(last()["text"] ?? ""))")
        ai.input.string="What is a P value?";ai.send()
        try check(mock.requests.count == reportRequests && last()["text"]?.hasPrefix(WorksheetEconomy.heading + "The P value is the probability") == true
                  && ai.notice.stringValue == WorksheetEconomy.localNotice, "Report AI gives a term's meaning on this computer")
        ai.input.string="Summarise my selection.";ai.send()
        try check(mock.requests.count == reportRequests && ai.notice.stringValue == WorksheetEconomy.summaryElsewhere && ai.input.string == "Summarise my selection."
                  && mock.chats.count == reportChats, "Report AI sends a request for a selection summary to the worksheet pane")
        ai.input.string=""
        ai.input.string="An ordinary follow-up"; ai.send()
        try await wait("report follow-up") { !ai.isBusy }
        try check(mock.latestJSON["currentQuestion"] as? String == "An ordinary follow-up" && mock.latest.contains("QZ_REPORT_QUOTED_232"),
                  "approved report history survives while sharing is unchanged")
        ai.shareScript.state = .off; ai.sharingChanged()
        ai.shareScript.state = .on; ai.sharingChanged()
        ai.input.string="Start with this report"; ai.send()
        try await wait("renewed report sharing") { !ai.isBusy }
        try check(mock.latestJSON["currentQuestion"] as? String == "Start with this report" && mock.latest.contains("QZVISIBLE_RESULT") &&
                  !mock.latest.contains("QZ_REPORT_QUOTED_232") && !mock.latest.contains("Explain my report"),
                  "off then on shares the current report without earlier quotations")
        let script = v.makeRScript(script:"print('SYNTHETIC_SCRIPT_41')",saved:true)
        ai.open(script)
        ai.shareScript.state = .on;ai.sharingChanged()
        v.aiSharing.approve();ai.updateConnection()
        mock.nextAnswer = "QZ_SCRIPT_QUOTED_552"
        ai.input.string="Help me with this script";ai.send()
        try await wait("script reply") { !ai.isBusy }
        try check(mock.latestJSON["currentQuestion"] as? String == "Help me with this script" && mock.latest.contains("SYNTHETIC_SCRIPT_41") &&
                  !mock.latest.contains("QZVISIBLE_RESULT"),"Script AI includes its own snapshot only")
        ai.shareScript.state = .off; ai.sharingChanged()
        ai.input.string="Ask without the script";ai.send()
        try await wait("private script question") { !ai.isBusy }
        try check(mock.latestJSON["currentQuestion"] as? String == "Ask without the script" && mock.snapshots.isEmpty &&
                  !mock.latest.contains("QZ_SCRIPT_QUOTED_552") && !mock.latest.contains("Help me with this script"),
                  "script sharing off omits old quotes and source")
        v.openLearning()
        guard let learning = v.documents.first(where:{$0.kind == "learn"}) else { throw CopilotFailure.changed }
        try await wait("Learning") { learning.learningRendererReady }
        learning.learningSourceID="__none__"
        try await wait("Copilot learning tooltip") {
            let hint = try? await learning.web.evaluateJavaScript("document.getElementById('sendHelp')?.textContent")
            return (hint as? String)?.contains("Microsoft Copilot as demo@example.invalid") == true
        }
        _ = try await v.learningJavaScript(learning,"({ok:(document.getElementById('question').value='Explain variation',document.getElementById('send').click(),true)})")
        try await wait("learning reply") {
            guard let question = mock.latestJSON["currentQuestion"] as? String,
                  let messages = learning.learningState?["conversation"] as? [[String:Any]] else { return false }
            // The lesson's context gives its title, so the question goes without the page's label (Windows 5.4.13).
            return learning.learningTask == nil && question == "Explain variation"
                && messages.last?["text"] as? String == "Reply from Copilot \(mock.chats.count)"
        }
        try check(mock.snapshots.isEmpty && !mock.latest.contains("SYNTHETIC_SCRIPT_41") && !mock.latest.contains("QZVISIBLE_RESULT"),
                  "Learning lessons-only shares no open document")
    }
}
