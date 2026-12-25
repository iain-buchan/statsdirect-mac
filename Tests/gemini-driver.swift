import Foundation

/// Where the checks keep Google's sign-in: a file of this run, never the Keychain.
final class FileKeeper: GeminiSignInKeeper {
    let file: URL
    var failRemove = false, failLoad = false
    init(_ file: URL) { self.file = file }
    var exists: Bool { FileManager.default.fileExists(atPath:file.path) }
    func load() -> Data? { failLoad ? nil : try? Data(contentsOf:file) }
    func save(_ data: Data) -> Bool { (try? data.write(to:file,options:.atomic)) != nil }
    func remove() -> Bool {
        if failRemove { return false }
        try? FileManager.default.removeItem(at:file)
        return !exists
    }
}

@main @MainActor struct GeminiChecks {
    static var count = 0
    static func expect(_ value: Bool, _ name: String, line: Int = #line) {
        if !value { print("FAIL line \(line): \(name)"); exit(1) }
        count += 1
        print("PASS \(count) \(name)")
    }
    /// The words of a refusal, which never hold anything that Google's program printed.
    static func refused(_ label: String, line: Int = #line, _ action: () async throws -> Void) async -> String {
        do { try await action() }
        catch {
            let words = error.localizedDescription
            expect(!words.contains("PRIVATE"),label + " says nothing of Antigravity's own output",line:line)
            return error is CancellationError ? "cancelled" : words
        }
        print("FAIL line \(line): unexpectedly succeeded: \(label)")
        exit(1)
    }

    static func main() async throws {
        setvbuf(stdout,nil,_IOLBF,0)
        let fixture = CommandLine.arguments[1]
        let root = URL(fileURLWithPath:CommandLine.arguments[2])
        let fm = FileManager.default
        let temp = root.appendingPathComponent("tmp")
        try fm.createDirectory(at:temp,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])
        let keeper = FileKeeper(root.appendingPathComponent("kept-sign-in"))
        final class State { var enabled = true; var valid = true; var delivered = 0; var opened = [URL]() }
        let state = State()
        func read(_ name: String) -> String { (try? String(contentsOf:root.appendingPathComponent(name),encoding:.utf8)) ?? "" }
        func lines(_ name: String) -> [String] { read(name).split(separator:"\n").map(String.init) }
        func put(_ file: String, _ value: String) throws { try Data(value.utf8).write(to:root.appendingPathComponent(file),options:.atomic) }
        func mode(_ value: String) throws { try put("mode.txt",value) }
        func logins() -> Int { lines("calls.jsonl").filter { $0 == #"["login"]"# }.count }
        func starts() -> Int { lines("calls.jsonl").filter { $0.hasPrefix(#"["acp""#) }.count }
        func rpc(_ method: String) -> Int { lines("rpc.jsonl").filter { $0 == "\"" + method + "\"" }.count }
        func prompts() -> [String] {
            lines("prompts.jsonl").compactMap { try? JSONSerialization.jsonObject(with:Data($0.utf8),options:[.fragmentsAllowed]) as? String }
        }
        func folders() -> [String] { ((try? fm.contentsOfDirectory(atPath:temp.path)) ?? []).filter { $0.hasPrefix(AntigravityProcess.folderPrefix) } }
        func configuration(_ program: String = "/usr/bin/python3", signIn: TimeInterval = 6, temp place: URL? = nil, start: TimeInterval? = nil,
                           quiet: TimeInterval = 15, idle: TimeInterval = 1, reply: TimeInterval = 3) -> GeminiConfiguration {
            GeminiConfiguration(executable:URL(fileURLWithPath:program),arguments:[fixture,root.path],start:start,quiet:quiet,idle:idle,reply:reply,restore:5,
                                signIn:signIn,temp:place ?? temp,keeper:keeper) { address in
                state.opened.append(address)
                // The stand-in's sign-in step waits for this, as Google's waits for the browser.
                let file = root.appendingPathComponent("opened.jsonl")
                let text = ((try? String(contentsOf:file,encoding:.utf8)) ?? "") + "\"opened\"\n"
                try? Data(text.utf8).write(to:file,options:.atomic)
                return true
            }
        }
        func client(_ program: String = "/usr/bin/python3", signIn: TimeInterval = 6) -> GeminiClient {
            GeminiClient(configuration:configuration(program,signIn:signIn)) { state.enabled }
        }
        let data = ApprovedAIContext(validate:{
            guard state.valid else { throw AIDataFailure.changed }
        },check:{
            guard state.valid else { throw AIDataFailure.changed }
        },delivered:{ state.delivered += 1 })
        func ask(_ app: GeminiClient, _ prompt: String = "What is a P value?", as id: String? = nil,
                 _ progress: ChatGPTTutor.ProgressHandler? = nil,
                 activity: (@MainActor (GeminiActivity) -> Void)? = nil) async throws -> ChatGPTTutor.Reply {
            try await app.ask(expected:id ?? app.recipient ?? "MISSING",context:data,prompt:prompt,progress:progress,activity:activity)
        }
        func waitUntil(_ ready: () -> Bool, line: Int = #line) async throws {
            for _ in 0..<400 {
                if ready() { return }
                try await Task.sleep(nanoseconds:15_000_000)
            }
            expect(false,"timed out waiting for a test event",line:line)
        }
        /// A connected client. With a kept sign-in no page opens.
        func connected(line: Int = #line) async throws -> GeminiClient {
            try mode("")
            let app = client()
            try await app.signIn()
            expect(app.snapshot().state == .connected && app.recipient != nil,"connected",line:line)
            return app
        }

        // What needs no program.
        let good = "https://accounts.google.com/o/oauth2/v2/auth?client_id=x&redirect_uri=http%3A%2F%2Flocalhost%3A49152%2Fback&state=s"
        expect(AntigravityProcess.signInAddress(in:"  " + good + " \r")?.absoluteString == good,"Google's sign-in address is read from its own line")
        expect(AntigravityProcess.signInAddress(in:good.replacingOccurrences(of:"localhost",with:"127.0.0.1")) != nil,"an answer to 127.0.0.1 is accepted")
        for (bad, why) in [(good.replacingOccurrences(of:"https://",with:"http://"),"not https"),
                           (good.replacingOccurrences(of:"accounts.google.com/",with:"accounts.google.com.example.test/"),"another host"),
                           (good.replacingOccurrences(of:"accounts.google.com/",with:"user@accounts.google.com/"),"a user name"),
                           (good.replacingOccurrences(of:"accounts.google.com/",with:"accounts.google.com:8443/"),"a port"),
                           (good.replacingOccurrences(of:"http%3A%2F%2Flocalhost%3A49152",with:"https%3A%2F%2Fexample.test"),"an answer sent elsewhere"),
                           (good.replacingOccurrences(of:"&redirect_uri=http%3A%2F%2Flocalhost%3A49152%2Fback",with:""),"no answer address"),
                           ("Open " + good,"words before it"), (good + "#part","a fragment"),
                           (good + String(repeating:"a",count:8000),"too long")] {
            expect(AntigravityProcess.signInAddress(in:bad) == nil,"sign-in address refused: " + why)
        }
        func question(_ rows: [[String:String]]) -> String? { try? GeminiClient.currentQuestion(rows) }
        expect(question([["role":"user","text":"Earlier"],["role":"assistant","text":"Reply"],["role":"user","text":"Now?"]]) == "Now?",
               "only the current question is taken")
        expect(question([["role":"user","text":"Q"],["role":"assistant","text":"A"]]) == nil
               && question([["role":"user","text":"Yes","permissionAcknowledgment":"true"]]) == nil
               && question([["role":"user","text":"  "]]) == nil && question([]) == nil
               && question([["role":"user","text":String(repeating:"q",count:8001)]]) == nil,"what is not a current question is refused")
        for text in ["mail me at a@b.example"," /help","nul\0here"] {
            let words = await refused("a question Antigravity would act on") { _ = try GeminiClient.currentQuestion([["role":"user","text":text]]) }
            expect(words == GeminiText.characters,"refused with Windows' words: " + text.prefix(8))
        }
        expect(["Explain this","please interpret the results","Summarise my report please.","Interpret","Please interpret the latest analysis result."]
            .allSatisfy(GeminiClient.isExplanation),"short requests to explain a result")
        expect(!["Explain normality","Explain this in the light of my earlier study","What is a P value?"].contains(where:GeminiClient.isExplanation),
               "a general question is not a request to explain the result in front")
        expect(GeminiClient.asksAboutResult("What do these results mean?") && GeminiClient.asksAboutResult("help me with interpretation")
               && !GeminiClient.asksAboutResult("Which test compares two groups?"),"questions that ask about a result")
        expect(GeminiAcp.version("1.7.0") ?? [] == [1,7,0] && GeminiAcp.version("v2.0.0-beta.3") ?? [] == [2,0,0]
               && GeminiAcp.version("agy") == nil,"Antigravity's version is read from its start")
        let bare = try ApprovedAIContext.geminiPrompt(question:"What is a P value?",purpose:.worksheet,instructions:"INSTRUCTIONS",
                                                      methods:"METHOD LIST",snapshots:[])
        expect(bare == "What is a P value?","with nothing approved Gemini is sent the question alone")
        let cells: [String:Any] = ["datasetId":"d1","rows":[["a@b.example",12]]]
        let shared = try ApprovedAIContext.geminiPrompt(question:"Which test?",purpose:.worksheet,instructions:"INSTRUCTIONS",
                                                        methods:"METHOD LIST",snapshots:[cells])
        expect(shared.contains("INSTRUCTIONS") && shared.contains(GeminiText.snapshotOnly) && shared.contains("METHOD LIST")
               && shared.contains(#""currentQuestion":"Which test?""#) && shared.contains(#""earlierMessages":[]"#)
               && !shared.contains("Answer the last user question briefly"),
               "a confirmed worksheet question that asks for a method carries its snapshot, the complete guidance and the method list")
        // Windows 5.4.13: routed as a question to Microsoft Copilot is. Any other question goes with a few sentences.
        let plain = try ApprovedAIContext.geminiPrompt(question:"Describe these observations.",purpose:.worksheet,
                                                       instructions:"INSTRUCTIONS",methods:"METHOD LIST",snapshots:[cells])
        let briefly: Bool = plain.hasPrefix("Answer the last user question briefly") && !plain.contains("INSTRUCTIONS")
        let unlisted: Bool = !plain.contains("METHOD LIST") && !plain.contains("Microsoft 365") && plain.contains(#""reference":"""#)
        let whole: Bool = plain.contains(GeminiText.snapshotOnly) && plain.contains(#"a\u0040b.example"#) && !plain.contains("@")
            && plain.contains(#""currentQuestion":"Describe these observations.""#) && plain.contains(#""earlierMessages":[]"#)
        expect(briefly && unlisted && whole && plain.contains("Use only the current worksheet record in approvedSnapshots for cells.")
               && plain.contains(" Omit code."),
               "a confirmed worksheet question that asks for no method goes with a few sentences, its snapshot and no method list")
        expect(10 * plain.utf8.count < shared.utf8.count + 10 * 4_096 && plain.utf8.count < shared.utf8.count,
               "the ordinary question is smaller than the method question (\(plain.utf8.count) against \(shared.utf8.count) UTF-8 bytes here)")
        let longList = String(repeating:"X",count:200_001)
        let listRefused = await refused("too much material") {
            _ = try ApprovedAIContext.geminiPrompt(question:"Which StatsDirect method should I use for the selected observations?",
                                                   purpose:.worksheet,instructions:"I",methods:longList,snapshots:[cells])
        }
        let notListed = try ApprovedAIContext.geminiPrompt(question:"Describe these observations.",purpose:.worksheet,instructions:"I",
                                                           methods:longList,snapshots:[cells])
        expect(listRefused == "There is too much material for Google Gemini. Select fewer cells or start a new conversation."
               && notListed.utf8.count < 2_000,"the list of menus counts towards the size limit with a method question only")
        expect(!shared.contains("@") && shared.contains(#"a\u0040b.example"#),"an at sign in shared material is escaped")
        expect(!(try ApprovedAIContext.geminiPrompt(question:"Which test?",purpose:.script,instructions:"I",methods:"METHOD LIST",
                                                   snapshots:[cells])).contains("METHOD LIST"),"only a worksheet question carries the method list")
        let result: [String:Any] = ["results":[["title":"Paired t test"]]]
        let explained = try ApprovedAIContext.geminiPrompt(question:"Explain this",purpose:.worksheet,instructions:"INSTRUCTIONS",
                                                           methods:"METHOD LIST",snapshots:[result])
        expect(explained.hasPrefix(GeminiText.resultInstructions) && !explained.contains("INSTRUCTIONS") && !explained.contains("METHOD LIST")
               && explained.contains(GeminiText.snapshotOnly),"a request to explain an approved result has its own short instructions")
        let asked = try ApprovedAIContext.geminiPrompt(question:"Is the difference clinically important?",purpose:.report,
                                                       instructions:"INSTRUCTIONS",snapshots:[result])
        let fromResults: Bool = asked.hasPrefix("Answer the last user question briefly") && !asked.contains("INSTRUCTIONS")
            && asked.contains(" Interpret supplied output, never as raw data.") && !asked.contains("Microsoft 365")
        expect(fromResults && asked.contains("\n" + GeminiText.fromResults + "\n" + GeminiText.snapshotOnly + "\n"),
               "another question about approved results is answered from them, with the brief instructions and Gemini's two sentences")
        let large = await refused("too much material") {
            _ = try ApprovedAIContext.geminiPrompt(question:"Q",purpose:.script,instructions:"I",
                                                   snapshots:[["text":String(repeating:"x",count:200_000)]])
        }
        expect(large == "There is too much material for Google Gemini. Select fewer cells or start a new conversation.","Windows' size limit and words")

        // No program, and an organisation's block.
        let none = client(root.appendingPathComponent("no-agy").path)
        expect(none.snapshot().state == .signedOut && none.detail == nil,"signed out to begin with")
        expect(await refused("no Antigravity") { try await none.signIn() } == GeminiText.missing && none.detail == GeminiText.missing
               && none.snapshot().state == .signedOut,"a missing Antigravity is said, and the state stays signed out")
        state.enabled = false
        let blocked = client()
        try await blocked.signIn()
        try await blocked.refreshAccount()
        expect(blocked.snapshot().state == .disabled && logins() == 0 && starts() == 0 && folders().isEmpty,"a blocked provider starts nothing")
        state.enabled = true

        // Sign-in: cancelled, timed out, not completed.
        try mode("login-idle")
        let waiting = client()
        let pending = Task { try await waiting.signIn() }
        try await waitUntil { waiting.isSigningIn && logins() == 1 }
        expect(waiting.snapshot().state == .signingIn,"signing in while Google's step runs")
        waiting.cancelSignIn()
        try await pending.value
        expect(waiting.detail == GeminiText.cancelled && waiting.snapshot().state == .signedOut && !keeper.exists && folders().isEmpty,
               "Cancel sign-in ends the step, keeps nothing and removes the private folder")
        let brief = client(signIn:0.5)
        try await brief.signIn()
        expect(brief.detail == GeminiText.cancelled && folders().isEmpty && state.opened.isEmpty,"a sign-in that runs out of time ends the same way")
        try mode("login-fail")
        let failing = client()
        expect(await refused("sign-in not completed") { try await failing.signIn() } == GeminiText.notCompleted
               && failing.detail == GeminiText.notCompleted && !keeper.exists && state.opened.count == 1,
               "a sign-in that Google's step did not complete keeps nothing")

        // Only Google's own address is opened, and only once.
        try mode("login-bad")
        let wary = client()
        try await wary.signIn()
        expect(state.opened.count == 1 && wary.snapshot().state == .connected,"no address that is not Google's own is opened")
        try await wary.signOut()
        expect(wary.detail == GeminiText.disconnected && !keeper.exists && folders().isEmpty && wary.snapshot().state == .signedOut,
               "Disconnect forgets the sign-in and removes the private folder")
        try mode("login-two")
        let app = client()
        var changes = 0
        app.changed = { changes += 1 }
        try await app.signIn()
        expect(state.opened.count == 2 && state.opened.last?.absoluteString.hasSuffix("state=s1") == true,"the first sign-in address is opened once")
        expect(app.snapshot().state == .connected && app.account?.email == GeminiText.account && app.modelName == "Gemini Helium"
               && changes >= 2 && app.detail == nil,"connected as Google account with Gemini Helium")
        expect(keeper.exists && lines("models.jsonl").last == "\"helium\"" && folders().count == 1,"the sign-in is kept once the connection is confirmed")
        try mode("")

        // One question, one fresh chat.
        var shown = [String]()
        let first = try await ask(app) { shown.append($0) }
        expect(first.text == "Synthetic Gemini reply." && first.model == "Gemini Helium" && first.promptVersion == "statsdirect-gemini-question-v1",
               "a reply, with its model and prompt version")
        expect(prompts().last == "What is a P value?" && state.delivered == 1 && shown.last == first.text
               && !shown.contains(where:{ $0.contains("PRIVATE") }),"the question alone was sent, and only reply text is shown")
        let chats = rpc("session/new"), servers = starts(), greetings = rpc("initialize")
        _ = try await ask(app,"Second question?")
        expect(rpc("session/new") == chats + 1 && starts() == servers && rpc("initialize") == greetings && prompts().last == "Second question?",
               "each question starts a fresh chat in the same connection")
        expect(await refused("another connection's question") { _ = try await ask(app,as:"someone-else") }
               == AIConnectionText.destinationChanged(app.snapshot(),sent:false) && prompts().count == 2,"a question for another connection is not sent")
        state.valid = false
        _ = await refused("material that changed") { _ = try await ask(app) }
        expect(prompts().count == 2 && state.delivered == 2,"material that changed stops the question before anything is written")
        state.valid = true

        // A blocked request with nothing shared names the sharing step, in each pane's own words (Windows 5.4.17).
        do {
            let blocked = GeminiText.toolBlocked
            let inWorkbook = GeminiText.failureText(blocked, nothingShared: true, worksheetButton: "Workbook not shared", report: false)
            let workbookWords = " To let Gemini see this workbook, choose Workbook not shared below, tick Share open workbook data and confirm, then send your question again."
            let inReport = GeminiText.failureText(blocked, nothingShared: true, worksheetButton: nil, report: true)
            let reportWords = " To let Gemini see your report or data, choose Sharing options below, tick what to share and confirm, then send your question again."
            let inScript = GeminiText.failureText(blocked, nothingShared: true, worksheetButton: nil, report: false)
            let questionOnly = GeminiText.failureText(blocked, nothingShared: true, worksheetButton: "Question only", report: false)
            expect(inWorkbook == blocked + workbookWords, "a blocked request with the workbook not shared names the sharing step")
            expect(inReport == blocked + reportWords, "in the report pane it names Sharing options and the report")
            expect(inScript.contains(" To let Gemini see your script or data, choose Sharing options below,"), "in the script pane it names the script")
            expect(questionOnly.contains(", choose Question only below, tick Share open workbook data and confirm,"), "the sharing button is named as it reads")
            let shared = GeminiText.failureText(blocked, nothingShared: false, worksheetButton: "Workbook not shared", report: false)
            let timedOut = GeminiText.failureText(GeminiText.timedOut, nothingShared: true, worksheetButton: "Workbook not shared", report: false)
            expect(shared == blocked && timedOut == GeminiText.timedOut, "the step is named only for a blocked request with nothing shared")
        }

        // What ends only the exchange: the connection stays, and the next question starts Antigravity's worker again.
        for (which, words) in [("tool",GeminiText.toolBlocked),("filesystem",GeminiText.toolBlocked),("tool-update",GeminiText.toolBlocked),
                               ("notify",GeminiText.unexpected),("malformed",GeminiText.unreadable),("interrupted",GeminiText.communication),
                               ("quota",GeminiText.limit),("other-error",GeminiText.incomplete),("short",GeminiText.incomplete),
                               ("image",GeminiText.incomplete),("blank",GeminiText.stoppedResponding),("slow",GeminiText.timedOut)] {
            try mode(which)
            let said = await refused(which) { _ = try await ask(app) }
            if said != words { print("SAID", said, "|", app.detail ?? "nil") }
            expect(said == words && app.snapshot().state == .connected && keeper.exists,which + ": Windows' words, and the connection stays")
        }
        try mode("idle")
        var partial = ""
        expect(await refused("a reply that stops coming") { _ = try await ask(app) { partial = $0 } } == GeminiText.stoppedResponding
               && partial.hasPrefix("first"),"text that stops coming ends the reply after the inactivity limit")
        try mode("")
        let before = logins()
        expect(try await ask(app).text == "Synthetic Gemini reply." && logins() == before && state.opened.count == 2,
               "after a failed exchange the next question works, with no new sign-in")
        // A model that thinks for longer than the inactivity limit before its first word is waited for (Windows 5.4.13):
        // its plan and its thoughts for this chat are activity. They are never shown or sent back.
        try mode("thinking")
        var seenWhileThinking = [String]()
        let thinkingFrom = ProcessInfo.processInfo.systemUptime
        let thoughtful = try await ask(app) { seenWhileThinking.append($0) }
        let waited: TimeInterval = ProcessInfo.processInfo.systemUptime - thinkingFrom
        let answered: Bool = thoughtful.text == "Synthetic Gemini reply." && waited > 1 && app.snapshot().state == .connected
        let unseen: Bool = !seenWhileThinking.contains { $0.contains("PRIVATE") } && !prompts().contains { $0.contains("PRIVATE") }
        expect(answered && unseen,
               "a reply that Gemini thinks about for longer than the inactivity limit is waited for, and its thoughts are not shown or sent back")
        try mode("thinking-elsewhere")
        let elsewhere = await refused("thoughts of another chat") { _ = try await ask(app) }
        expect(elsewhere == GeminiText.notBegun && app.snapshot().state == .connected,
               "thoughts of another chat are not activity in this one: silence in this chat still ends the reply")
        try mode("partial")
        var stoppedAt = ""
        let stopping = Task { try await ask(app) { stoppedAt = $0 } }
        try await waitUntil { stoppedAt == "first" }
        app.cancelReply()
        expect(await refused("Stop") { _ = try await stopping.value } == "cancelled" && app.snapshot().state == .connected,"Stop ends the reply and keeps the connection")
        try mode("slow")
        let busy = Task { try await ask(app) }
        try await waitUntil { app.isBusy }
        expect(await refused("a second question") { _ = try await ask(app) } == GeminiText.busy,"one question at a time")
        app.cancelReply()
        _ = await refused("Stop") { _ = try await busy.value }

        // What withdraws the connection. The sign-in is forgotten only when Google no longer accepts it.
        for (which, words, kept) in [("wrong-session",GeminiText.otherChat,true),("model-change",GeminiText.modelChanged,true),
                                     ("expired",GeminiText.signInExpired,false)] {
            let live = which == "wrong-session" ? app : try await connected()
            try mode(which)
            let opened = state.opened.count
            let said = await refused(which) { _ = try await ask(live) }
            expect(said == words && live.snapshot().state == .signedOut && live.detail == words && keeper.exists == kept && folders().isEmpty,
                   which + ": the connection is withdrawn" + (kept ? " and the sign-in kept" : " and the sign-in forgotten"))
            try await live.refreshAccount()
            expect(live.snapshot().state == .signedOut && state.opened.count == opened,"nothing reconnects by itself")
        }
        try mode("")
        let again = client()
        try await again.signIn()
        expect(state.opened.count == 3 && again.snapshot().state == .connected && keeper.exists,"with no saved sign-in Google's page opens again")
        try mode("reused")
        _ = try await ask(again)
        expect(await refused("a chat that is not fresh") { _ = try await ask(again) } == GeminiText.notFresh && keeper.exists,"a reused chat is refused")

        // The private folder: its settings and its emptiness are checked before every write.
        let guarded = try await connected()
        expect(state.opened.count == 3,"a kept sign-in connects without Google's page")
        let home = temp.appendingPathComponent(folders()[0])
        try Data("{}".utf8).write(to:home.appendingPathComponent("home/.gemini/antigravity-cli/settings.json"))
        expect(await refused("changed settings") { _ = try await ask(guarded) } == GeminiText.workspaceChanged,"changed settings stop the question")
        let crowded = try await connected()
        try Data("x".utf8).write(to:temp.appendingPathComponent(folders()[0]).appendingPathComponent("empty/AGENTS.md"))
        let sent = prompts().count
        expect(await refused("a file in the workspace") { _ = try await ask(crowded) } == GeminiText.workspaceChanged && prompts().count == sent,
               "a file in the empty workspace stops the question")

        // The policy withdrawn during a reply.
        let policed = try await connected()
        try mode("slow")
        let running = Task { try await ask(policed) }
        try await waitUntil { policed.isBusy && prompts().count == sent + 1 }
        state.enabled = false
        _ = await refused("a block during a reply") { _ = try await running.value }
        expect(policed.snapshot().state == .disabled && !keeper.exists && folders().isEmpty,"a block during a reply ends the connection and forgets the sign-in")
        state.enabled = true

        // The saved sign-in, confirmed once without a browser when the connection is first checked.
        try put("next-token.txt","token-2")
        let fresh = try await connected()
        expect(state.opened.count == 4 && keeper.exists,"signed in again")
        fresh.reset()
        expect(keeper.exists && folders().isEmpty && fresh.snapshot().state == .signedOut,"closing keeps the sign-in and removes the private folder")
        let restored = client()
        let signIns = logins()
        try await restored.refreshAccount()
        expect(restored.snapshot().state == .connected && logins() == signIns && state.opened.count == 4 && lines("tokens.jsonl").last == "\"token-2\"",
               "the next session connects with the saved sign-in, without Google's page")
        let checks = starts()
        try await restored.refreshAccount()
        expect(starts() == checks,"the saved sign-in is checked once")
        try mode("renew")
        restored.reset()
        let renewed = client()
        try await renewed.refreshAccount()
        renewed.reset()
        try mode("")
        let later = client()
        try await later.refreshAccount()
        expect(later.snapshot().state == .connected && lines("tokens.jsonl").last == "\"token-renewed\"","a sign-in that Google's program renewed is the one kept")
        later.reset()

        // A copy of Antigravity that cannot be used says nothing about the sign-in: it is kept.
        for (which, version, words) in [("","1.6.0",GeminiText.tooOld),("no-oauth","1.7.0",GeminiText.notSupported),("protocol-2","1.7.0",GeminiText.notSupported)] {
            try mode(which); try put("version.txt",version)
            let old = client()
            try await old.refreshAccount()
            expect(old.snapshot().state == .signedOut && old.detail == words && keeper.exists && folders().isEmpty,"kept: " + words.prefix(40))
            old.reset()
        }
        try mode(""); try put("version.txt","2.0.0-beta.3")
        // A sign-in that Google no longer accepts is forgotten at the check, and nothing opens.
        try put("refused.txt","token-renewed")
        let expired = client()
        try await expired.refreshAccount()
        expect(expired.snapshot().state == .signedOut && expired.detail == GeminiText.signInExpired && !keeper.exists && state.opened.count == 4,
               "an expired sign-in is forgotten when first checked, and no page opens")
        // At Continue with Google it is forgotten and Google's page opens, as at a first connection.
        try put("refused.txt",""); try put("next-token.txt","token-3")
        let third = try await connected()
        third.reset()
        try put("refused.txt","token-3"); try put("next-token.txt","token-4")
        let reconnect = client()
        try await reconnect.signIn()
        expect(reconnect.snapshot().state == .connected && state.opened.count == 6 && lines("tokens.jsonl").last == "\"token-4\"" && keeper.exists,
               "Continue with Google replaces a sign-in that Google no longer accepts")
        // A saved sign-in that cannot be read is forgotten at the check, and no page opens.
        reconnect.reset()
        _ = keeper.save(Data("not a saved sign-in".utf8))
        let unreadable = client()
        try await unreadable.refreshAccount()
        expect(unreadable.snapshot().state == .signedOut && !keeper.exists && state.opened.count == 6 && unreadable.detail == nil && folders().isEmpty,
               "an unreadable saved sign-in is forgotten, and no page opens")
        // A saved sign-in that cannot be put back into the connection's folder (here it cannot be fetched from where it is kept)
        // opens no page when first checked, says nothing, stays kept and is not tried again unasked (Windows 5.4.12).
        try put("next-token.txt","token-5")
        let keptOne = try await connected()
        keptOne.reset()
        keeper.failLoad = true
        let stuck = client()
        let stepsBefore = logins(), startsBefore = starts(), pagesBefore = state.opened.count
        try await stuck.refreshAccount()
        try await stuck.refreshAccount()
        expect(stuck.snapshot().state == .signedOut && stuck.detail == nil && keeper.exists && logins() == stepsBefore
               && starts() == startsBefore && state.opened.count == pagesBefore && folders().isEmpty,
               "a saved sign-in that cannot be put back opens no page at the first check, stays kept and is not tried again")
        try put("next-token.txt","token-6")
        try await stuck.signIn()
        expect(stuck.snapshot().state == .connected && state.opened.count == pagesBefore + 1 && logins() == stepsBefore + 1
               && lines("tokens.jsonl").last == "\"token-6\"","Continue with Google then signs in with Google's page, as at a first connection")
        keeper.failLoad = false
        try await stuck.signOut()
        expect(!keeper.exists && folders().isEmpty,"and Disconnect forgets it")

        // Gemini's level of thinking (Windows 5.4.22, tests/Learning/GeminiLevelChecks.cs). StatsDirect follows Google's own level, and asks
        // for another only when it was chosen in AI Options: then in every chat.
        try mode("")
        let defaults = UserDefaults.standard, key = GeminiClient.effortKey
        defaults.removeObject(forKey:key)
        defer { defaults.removeObject(forKey:key) }
        func form(_ value: String) throws { try put("levels.txt",value) }
        func levelsAsked() -> [String] { lines("levels.jsonl").map { $0.trimmingCharacters(in:CharacterSet(charactersIn:"\"")) } }
        func forget() { try? fm.removeItem(at:root.appendingPathComponent("levels.jsonl")) }
        func titles(_ app: GeminiClient) -> [String] { app.effortModel.map { [$0.defaultEffortTitle] + $0.efforts.map(\.title) } ?? [] }
        /// The level as AI Options names it.
        func levelShown(_ app: GeminiClient) -> String? {
            app.effortModel.map { model in model.efforts.first { $0.id == app.selectedEffort }?.title ?? model.defaultEffortTitle }
        }
        func answersOnce(_ app: GeminiClient, _ label: String, line: Int = #line) async throws {
            let reply = try await ask(app)
            expect(reply.text == "Synthetic Gemini reply." && app.recipient != nil,"answered: " + label,line:line)
        }
        let usual = ["Model default (High)","Low","Medium","High","Extra"]
        try form("plain")
        let levelled = client()
        expect(titles(levelled).isEmpty && levelShown(levelled) == nil,"no level is offered before the connection")
        try await levelled.signIn()
        expect(levelsAsked().isEmpty && titles(levelled) == usual && levelShown(levelled) == usual[0] && levelled.effortModel?.efforts[1].help == "Thinks at Medium"
               && defaults.object(forKey:key) == nil,"Google's own level by its name, then the four levels by Google's names; StatsDirect follows Google's own")
        try await answersOnce(levelled,"in the chat opened with the connection")
        try await answersOnce(levelled,"in a chat of its own")
        expect(levelsAsked().isEmpty,"no level is asked for")
        levelled.chooseEffort("medium")
        expect(levelShown(levelled) == "Medium" && defaults.string(forKey:key) == "medium","a level is kept for the next start")
        try await answersOnce(levelled,"at Medium"); try await answersOnce(levelled,"at Medium again")
        expect(levelsAsked() == ["medium","medium"] && titles(levelled)[0] == usual[0],"each chat is asked for the level once, and Google's own level keeps its name")
        levelled.chooseEffort("high")
        try await answersOnce(levelled,"at High by name")
        expect(levelsAsked().count == 2 && levelShown(levelled) == "High","a level that a new chat has already needs no request")
        levelled.chooseEffort("low")
        try await answersOnce(levelled,"at Low")
        expect(levelsAsked().count == 3 && levelsAsked().last == "low","the next chat has the level chosen last")
        levelled.chooseEffort("gone")
        expect(levelShown(levelled) == "Low" && defaults.string(forKey:key) == "low","a level that is not offered cannot be chosen")
        try await levelled.signOut()
        expect(titles(levelled).isEmpty && levelled.selectedEffort == nil && defaults.string(forKey:key) == "low","Disconnect hides the levels and keeps the setting")
        forget()
        let restarted = client()
        try await restarted.signIn()
        expect(levelsAsked() == ["low"] && levelShown(restarted) == "Low","the level is used from the first chat after a restart")
        restarted.chooseEffort("xhigh")
        try await answersOnce(restarted,"after a choice made since the connection")
        expect(levelsAsked() == ["low","xhigh"] && lines("rpc.jsonl").suffix(2) == ["\"session/set_config_option\"","\"session/prompt\""],
               "the chat that is open already is set to the new level before the question is sent")
        restarted.reset(); forget()
        let given = client()
        try await given.signIn()
        expect(levelsAsked() == ["xhigh"] && levelShown(given) == "Extra" && titles(given)[0] == usual[0],"the choice is used after another restart")
        given.chooseEffort(nil)
        expect(levelShown(given) == usual[0] && defaults.object(forKey:key) == nil,"the choice can be given up")
        try await answersOnce(given,"in the chat that had the former choice"); try await answersOnce(given,"in a new one")
        expect(levelsAsked() == ["xhigh","high"],"the chat that is open already goes back to Google's own level, and a new one has it")
        given.reset(); forget()
        for saved in [7,"gone","",String(repeating:"x",count:5000),["level":"low"]] as [Any] {
            defaults.set(saved,forKey:key)
            let odd = client()
            try await odd.signIn()
            expect(levelsAsked().isEmpty && levelShown(odd) == usual[0],"a setting that names no offered level is Google's own level")
            odd.reset()
        }
        defaults.removeObject(forKey:key)
        // The option in the other forms that Google's program may use, and a program that does not do what is asked.
        for shape in ["","no-category","groups","variant","no-medium","refused","ignored","other-model","one","toggle"] {
            try form(shape); forget()
            let app = client(), changes = lines("models.jsonl").count
            try await app.signIn()
            try await answersOnce(app,"with levels of the form " + shape); try await answersOnce(app,"again with " + shape)
            let choices = ["","one","toggle"].contains(shape) ? [] : shape == "no-medium" ? usual.filter { $0 != "Medium" } : usual
            expect(levelsAsked().isEmpty && titles(app) == choices && levelShown(app) == choices.first,"levels of the form " + shape + ": the choices, and nothing is asked for")
            guard !choices.isEmpty else { app.reset(); continue }
            let refuses = ["refused","ignored","other-model"].contains(shape)
            for (id, name) in [("low","Low"),("xhigh","Extra")] {
                forget()
                app.chooseEffort(id)
                try await answersOnce(app,"at " + name + " with " + shape)
                let reply = try await ask(app)
                let answered = reply.text == "Synthetic Gemini reply." && reply.model == "Gemini Helium"
                let asked: [String] = refuses ? [id] : [id,id], shown: String = refuses ? usual[0] : name
                let what = refuses ? "the choice is asked for once, and AI Options says what is in use" : "the choice is asked for in each chat"
                expect(answered && levelsAsked() == asked && levelShown(app) == shown,"\(shape): \(what)")
            }
            // Six chats, each with the model confirmed, and once more after each level that brought another model.
            expect(lines("models.jsonl").count - changes == (shape == "other-model" ? 8 : 6) && app.snapshot().state == .connected,shape + ": the model stays Gemini Helium")
            app.reset(); defaults.removeObject(forKey:key)
        }
        // Unusable names, a repeated level and more levels than a list can hold.
        try form("odd"); forget()
        let crowdedLevels = try await connected()
        expect(crowdedLevels.effortModel?.efforts.count == 12 && titles(crowdedLevels).prefix(5) == ["Model default","Low","Medium","extra-0","Extra 1"],
               "at most twelve levels, each once, without values that no request could name")
        crowdedLevels.reset(); try form("")

        // The wait for the first sign of an answer (Windows 5.4.23, tests/Learning/GeminiWaitChecks.cs). When Google has no capacity, its
        // program asks again by itself and says nothing meanwhile. The message names the next step.
        let own = GeminiConfiguration.standard
        expect(own.quiet == 15 && own.start == 100 && own.idle == 60 && own.reply == 180,
               "StatsDirect says after 15 seconds that Google may be busy, waits 100 seconds for the first sign of an answer, and 60 from one sign to the next")
        for shape in ["","plain"] {
            try form(shape); try mode("")
            let app = client()
            try await app.signIn()
            try mode("stall")
            let before = prompts().count
            let said = await refused("no sign of an answer") { _ = try await ask(app) }
            let advice: String = shape.isEmpty ? "" : GeminiText.otherLevel, naming: String = shape.isEmpty ? "" : ", another level included"
            let connected = app.snapshot().state == .connected, sent = prompts().count - before
            expect(said == GeminiText.notBegun + advice && connected && sent == 1,
                   "a question that brings no thought and no word is not sent again, and the message says what to do\(naming)")
            try mode("")
            try await answersOnce(app,"the next Send after the silence")
            app.reset()
        }
        try form("")
        /// One question to a client with these limits: what was said and shown, in order, and how the question ended.
        func questionWith(_ which: String, start: TimeInterval, quiet: TimeInterval, idle: TimeInterval) async throws -> (order: [String], end: String, time: TimeInterval) {
            try mode("")
            let app = GeminiClient(configuration:configuration(start:start,quiet:quiet,idle:idle,reply:12)) { state.enabled }
            try await app.signIn()
            defer { app.reset() }
            try mode(which)
            var order = [String]()
            let begun = ProcessInfo.processInfo.systemUptime
            var end = ""
            let words: ChatGPTTutor.ProgressHandler = { order.append($0) }
            let known: @MainActor (GeminiActivity) -> Void = { order.append($0 == .quiet ? "quiet" : "thinking") }
            do { end = try await ask(app,"What is a P value?",as:nil,words,activity:known).text }
            catch { end = error.localizedDescription }
            let time = ProcessInfo.processInfo.systemUptime - begun
            if which == "thinking" {
                try mode("")
                _ = try await ask(app,"What is a P value?",as:nil,words,activity:known)
                try await Task.sleep(nanoseconds:700_000_000)
            }
            expect(app.snapshot().state == .connected && !(order + [end]).contains { $0.contains("PRIVATE") },which + ": connected, and nothing that Gemini thinks is told")
            return (order,end,time)
        }
        let late = try await questionWith("slow-start",start:10,quiet:0.3,idle:0.6)
        expect(late.end == "Synthetic Gemini reply." && late.order == ["quiet","thinking","thinking","Synthetic G","Synthetic Gemini reply."],
               "an answer that begins later than the limit between signs is waited for, and the silence is told once: \(late.order)")
        let broken = try await questionWith("idle",start:10,quiet:0.3,idle:0.6)
        expect(broken.end == GeminiText.stoppedResponding && !broken.order.contains("quiet") && broken.time < 5,"an answer that breaks off is given up after the limit between signs")
        let silent = try await questionWith("stall",start:1.2,quiet:0.3,idle:0.1)
        expect(silent.end == GeminiText.notBegun && silent.order == ["quiet"] && silent.time > 1.1,"without any sign the question is given up after the longer limit")
        let pondering = try await questionWith("thinking",start:10,quiet:0.6,idle:1)
        let firstWords = pondering.order.firstIndex { $0.hasPrefix("Synthetic") } ?? 0
        expect(pondering.end == "Synthetic Gemini reply." && !pondering.order.contains("quiet") && firstWords >= 8
               && pondering.order[..<firstWords].allSatisfy { $0 == "thinking" },"Gemini that thinks, or has answered, is never called silent: \(pondering.order)")
        try mode("")

        // Keeping the sign-in, with the files that Google's program was seen to write on 21 December 2026 (by Windows): one with
        // the sign-in and an empty one beside it. The checks of StatsDirect for Windows 5.4.12, on the Mac's keeper.
        let storeKeeper = FileKeeper(root.appendingPathComponent("store-kept-sign-in"))
        let store = GeminiSignIn(keeper:storeKeeper)
        let unified = "antigravity-oauth-token-unified"
        func storeProfile(_ name: String) -> URL { root.appendingPathComponent("store-" + name) }
        func storeHome(_ name: String) -> URL { storeProfile(name).appendingPathComponent(".gemini/antigravity-cli") }
        func storeText(_ name: String) -> String? { try? String(contentsOf:storeHome(name).appendingPathComponent(unified),encoding:.utf8) }
        func storePut(_ name: String, _ file: String, _ bytes: Data) throws { try bytes.write(to:storeHome(name).appendingPathComponent(file)) }
        expect(!store.exists && !store.save(storeProfile("first")) && !store.restore(storeProfile("first")) && !storeKeeper.exists,
               "no sign-in files: nothing is kept or restored")
        try fm.createDirectory(at:storeHome("empty"),withIntermediateDirectories:true)
        try storePut("empty",unified + "-session",Data())
        expect(!store.save(storeProfile("empty")) && !store.exists,"an empty file alone is no sign-in to keep")
        try fm.createDirectory(at:storeHome("first"),withIntermediateDirectories:true)
        try storePut("first",unified,Data("MADE-UP-SIGN-IN-PELICAN-58".utf8))
        try storePut("first",unified + "-session",Data())
        try storePut("first","antigravity-oauth-token.copy of mine",Data("MADE-UP-OTHER-NAME".utf8))
        try storePut("first","settings.json",Data("MADE-UP-OTHER-FILE".utf8))
        expect(store.save(storeProfile("first")) && store.exists,"the sign-in files of a connection are kept")
        let second = store.restore(storeProfile("second"))
        let beside = try? Data(contentsOf:storeHome("second").appendingPathComponent(unified + "-session"))
        expect(second && storeText("second") == "MADE-UP-SIGN-IN-PELICAN-58" && beside?.isEmpty == true
               && (try? fm.contentsOfDirectory(atPath:storeHome("second").path))?.count == 2
               && (try? fm.contentsOfDirectory(atPath:storeProfile("second").appendingPathComponent(".gemini").path))?.count == 1,
               "the next connection's folder gets the sign-in file, the empty file beside it and nothing else")
        try storePut("second",unified,Data("MADE-UP-ALREADY-THERE".utf8))
        expect(!store.restore(storeProfile("second")) && store.exists && storeText("second") == "MADE-UP-ALREADY-THERE",
               "a file already in the folder is neither written over nor removed, and the kept sign-in stays")
        try storePut("first",unified,Data("MADE-UP-RENEWED-HERON-41".utf8))
        let renewedKept = store.save(storeProfile("first")) && store.restore(storeProfile("third"))
        expect(renewedKept && storeText("third") == "MADE-UP-RENEWED-HERON-41","a renewed sign-in replaces the kept one")
        try storePut("first",unified,Data(count:70_000))
        let oversized = store.save(storeProfile("first"))
        expect(!oversized && store.restore(storeProfile("fourth")) && storeText("fourth") == "MADE-UP-RENEWED-HERON-41",
               "an oversized file is not kept, and the kept sign-in stays as it was")
        _ = storeKeeper.save(Data("not a saved sign-in".utf8))
        expect(!store.restore(storeProfile("fifth")) && !store.exists && !fm.fileExists(atPath:storeHome("fifth").path),
               "a kept sign-in that cannot be read is removed and nothing is written")
        expect(store.remove() && !store.exists,"removing a sign-in that is not kept is no fault")

        // The fixed model.
        try mode("low-only")
        let low = client()
        try await low.signIn()
        expect(low.modelName == "Gemini Helium (Low)" && lines("models.jsonl").last == "\"helium-low\"","the low setting is used only when it is the only Helium")
        try await low.signOut()
        try mode("models-list")
        let listed = client()
        try await listed.signIn()
        let named = try await ask(listed).model
        expect(listed.modelName == "Gemini Helium (Medium)" && named == "Gemini Helium (Medium)","a plain list of models is read too")
        try await listed.signOut()
        for (which, words) in [("no-model",GeminiText.noHelium),("refuse-model",GeminiText.notConfirmed)] {
            try mode(which)
            let other = client()
            expect(await refused(which) { try await other.signIn() } == words && other.detail == words && other.snapshot().state == .signedOut
                   && !keeper.exists && folders().isEmpty,which + ": no other model is used")
        }

        // Disconnect that cannot remove the sign-in says so.
        let last = try await connected()
        keeper.failRemove = true
        try await last.signOut()
        expect(last.detail == GeminiText.signInNotRemoved && last.snapshot().state == .signedOut,"a sign-in that could not be removed is said")
        keeper.failRemove = false
        _ = keeper.remove()

        // Folders that a crashed StatsDirect left behind.
        let owned = try await connected()
        let mine = folders()
        func leave(_ name: String, lock: Bool) throws {
            let folder = temp.appendingPathComponent(name)
            try fm.createDirectory(at:folder.appendingPathComponent("home"),withIntermediateDirectories:true)
            if lock { try Data().write(to:folder.appendingPathComponent(AntigravityProcess.ownerFile)) }
        }
        try leave(AntigravityProcess.folderPrefix + "crashed",lock:true)
        try leave(AntigravityProcess.folderPrefix + "starting",lock:false)
        try leave("Someone-Else-Gemini",lock:true)
        expect(AntigravityProcess.sweepAbandoned(temp,unowned:600) == 1 && folders().sorted() == (mine + [AntigravityProcess.folderPrefix + "starting"]).sorted(),
               "an abandoned folder is removed; one in use, and one just being made, stay")
        expect(AntigravityProcess.sweepAbandoned(temp,unowned:0) == 1 && folders() == mine && fm.fileExists(atPath:temp.appendingPathComponent("Someone-Else-Gemini").path),
               "an old folder with no owner goes; nothing else is touched")
        expect(try await ask(owned).text == "Synthetic Gemini reply.","the connection in use is unharmed")
        try await owned.signOut()
        expect(folders().isEmpty && !keeper.exists,"nothing is left behind")

        // A user's report of 22 December 2026 (Windows 5.4.14). Google's Antigravity app keeps a .gemini folder in the user's home
        // folder, above every temporary folder, and other tools keep .agents and .agent there: none of them is an obstacle.
        // Google's program reads GEMINI.md, AGENTS.md and a Git repository from the folders above its working folder: only those
        // refuse, and the user is told which and what to do.
        let profile = root.resolvingSymlinksInPath().appendingPathComponent("profile")
        let library = profile.appendingPathComponent("Library")
        let caches = library.appendingPathComponent("Caches")
        let temporary = caches.appendingPathComponent("T")
        let made = temporary.appendingPathComponent("private-folder")
        try fm.createDirectory(at:made,withIntermediateDirectories:true)
        for name in [".gemini/antigravity-cli",".agents/rules",".agent/skills"] {
            try fm.createDirectory(at:profile.appendingPathComponent(name),withIntermediateDirectories:true)
        }
        for name in [".gemini/GEMINI.md",".gemini/antigravity-cli/settings.json",".agents/rules/AGENTS.md"] {
            try Data("SYNTHETIC".utf8).write(to:profile.appendingPathComponent(name))
        }
        func entries() -> [String] { (try? fm.contentsOfDirectory(atPath:temporary.path)) ?? [] }
        expect(AntigravityProcess.inheritedInstructions(made.path) == nil,
               "the folders .gemini, .agents and .agent in the user's home folder are no obstacle to Continue with Google")
        let started = try AntigravityProcess(configuration(temp:temporary))
        let working: String = started.workspace.path
        let within: Bool = working.hasPrefix(temporary.path + "/" + AntigravityProcess.folderPrefix) && working.hasSuffix("/empty")
        started.close()
        expect(within && entries() == ["private-folder"],
               "with such a home folder the connection gets its private folder in the temporary folder, and removes it when it closes")
        let obstacles: [(URL,String,Bool)] = [(profile,"AGENTS.md",false),(library,"GEMINI.md",false),(profile,".git",true),(caches,".git",false)]
        for (place, name, isFolder) in obstacles {
            let path: String = place.appendingPathComponent(name).path
            if isFolder { try fm.createDirectory(atPath:path,withIntermediateDirectories:false) }
            else { try Data("SYNTHETIC".utf8).write(to:URL(fileURLWithPath:path)) }
            let found: String? = AntigravityProcess.inheritedInstructions(made.path)
            let said: String = await refused(name + " above the temporary folder") { try AntigravityProcess(configuration(temp:temporary)).close() }
            let repository: Bool = name == ".git"
            let which: String = repository ? "inside the Git repository " + place.path + "," : "would read " + path + " as instructions"
            let remedy: String = repository ? "Set the temporary folder (TMPDIR) outside it"
                : "Move or rename that file, or set the temporary folder (TMPDIR) outside " + place.path + ","
            let framed: Bool = said.hasPrefix("Google Gemini was not started, because ") && said.hasSuffix(", then choose Continue with Google again.")
            let plain: Bool = !said.lowercased().contains("inherits") && !said.lowercased().contains("isolated") && !said.contains("Windows")
            let told: Bool = found == path && said == GeminiText.inherits(path) && framed && said.contains(which) && said.contains(remedy) && plain
            expect(told && entries() == ["private-folder"],
                   "instructions that Google's program would read from above the temporary folder stop the connection, and the user is told which and what to do: "
                    + name + (isFolder ? " folder" : " file"))
            try fm.removeItem(atPath:path)
        }
        try await antigravityInstallChecks(root)
        print("\(count) Gemini checks complete")
    }
}
