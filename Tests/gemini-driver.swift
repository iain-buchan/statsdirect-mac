import Foundation

@main @MainActor struct GeminiChecks {
    static var count = 0
    static func expect(_ value: Bool, _ name:String, line:Int = #line) {
        if !value { print("FAIL line \(line): \(name)"); exit(1) }
        count += 1
        print("PASS \(count) \(name)")
    }
    static func refused(_ label: String, _ action: () async throws -> Void) async -> Error {
        do { try await action() }
        catch {
            expect(!error.localizedDescription.contains("PRIVATE"),label)
            return error
        }
        print("FAIL unexpectedly succeeded: \(label)")
        exit(1)
    }

    static func main() async throws {
        let fixture = CommandLine.arguments[1]
        let root = URL(fileURLWithPath:CommandLine.arguments[2])
        let folder = root.appendingPathComponent("Gemini")
        let config = GeminiConfiguration(executable:URL(fileURLWithPath:"/usr/bin/python3"),arguments:[fixture,root.path],
                                         idle:1.25,timeout:4)
        final class Access { var enabled = true; var valid = true; var delivered = 0; var checks = 0 }
        let access = Access()
        func client() -> GeminiClient {
            GeminiClient(folder:folder,configuration:config) { access.enabled }
        }
        func read(_ name:String) -> String { (try? String(contentsOf:root.appendingPathComponent(name),encoding:.utf8)) ?? "" }
        func put(_ file:String,_ value:String) throws {
            try Data(value.utf8).write(to:root.appendingPathComponent(file),options:.atomic)
        }
        func mode(_ value:String) throws { try put("mode.txt",value) }
        func prompts() -> Int { read("prompts.jsonl").split(separator:"\n").count }
        func calls(_ args:String) -> Int { read("calls.jsonl").split(separator:"\n").filter { $0 == args }.count }
        let prompt = (instructions:"Use the approved sample.",json:#"{"currentQuestion":"What is the mean?","approvedSnapshots":[{"rows":[12,41,108,76,76]}]}"#)
        let app = client()
        let data = ApprovedAIContext(validate:{
            guard access.valid else { throw AIDataFailure.changed }
        },check:{
            access.checks += 1
            guard access.valid else { throw AIDataFailure.changed }
        },delivered:{ access.delivered += 1 })
        func ask(_ id:String? = nil, _ progress:ChatGPTTutor.ProgressHandler? = nil) async throws -> ChatGPTTutor.Reply {
            try await app.ask(expected:id ?? app.recipient ?? "MISSING",context:data,prompt:prompt,progress:progress)
        }
        func restore() async throws {
            try mode("")
            try await app.refreshAccount()
            expect(app.recipient != nil && app.snapshot().state == .connected,"checked connection ready")
        }
        func waitUntil(_ ready:() -> Bool) async throws {
            for _ in 0..<200 {
                if ready() { return }
                try await Task.sleep(nanoseconds:15_000_000)
            }
            expect(false,"timed out waiting for test event")
        }

        let absent = GeminiConfiguration(executable:root.appendingPathComponent("no-such-driver"))
        let setup = GeminiClient(folder:folder,configuration:absent){true}
        try await setup.refreshAccount()
        expect(setup.snapshot().state == .setup && setup.recipient == nil,"missing installation offers setup")
        try await app.refreshAccount()
        expect(app.snapshot().state == .signedOut && read("calls.jsonl").isEmpty,"no launch before consent to connect")
        access.enabled = false
        _ = await refused("policy blocks sign-in") { try await app.signIn() }
        expect(app.snapshot().state == .disabled && read("calls.jsonl").isEmpty,"policy stops component startup")
        access.enabled = true
        try mode("login-idle")
        let login = Task { try await app.signIn() }
        try await waitUntil { app.isSigningIn && !read("calls.jsonl").isEmpty }
        app.cancelSignIn()
        _ = await refused("cancel sign-in") { try await login.value }
        expect(app.snapshot().state == .signedOut && !app.isBusy,"cancelled connection stays disconnected")
        try mode("")
        try await app.signIn()
        expect(app.snapshot().state == .connected && app.account?.email == "learner@example.test","confirmed account")
        expect(prompts() == 0 && calls(#"["login"]"#) == 2,"no prompt for sign-in")
        let id = app.recipient!
        expect(!id.contains("@") && id.hasPrefix("gemini:"),"recipient is opaque")
        expect(app.models.map(\.title) == ["Gemini Helium","Gemini Hydrogen"],"Gemini models only")
        _ = await refused("unadvertised model refused") { try app.choose("paid-other") }
        try app.choose("gemini-hydrogen")
        let answer = "Mean 62.6.\n\n📚"
        try put("reply.txt",answer)
        var shown = [String]()
        let reply = try await ask(nil){ shown.append($0) }
        expect(reply.text == answer && shown.count == 2 && shown.last == answer && reply.model == "Gemini Hydrogen","only assistant text streamed, including UTF-8")
        expect(prompts() == 1 && access.delivered == 1 && read("models.jsonl").contains("gemini-hydrogen"),"single dispatch to chosen model")
        let sent = try JSONDecoder().decode(String.self,from:Data(read("prompts.jsonl").utf8))
        expect(sent.hasSuffix(prompt.json) && !sent.contains("@") && !sent.contains("PRIVATE"),"approved snapshot only, no account or thought")
        try await restore()
        expect(app.recipient == id && app.selected?.id == "gemini-hydrogen","refresh keeps same live recipient and model")
        try mode("reorder")
        _ = try await ask()
        expect(read("models.jsonl").split(separator:"\n").allSatisfy { $0.contains("gemini-hydrogen") },"late option events and order do not switch models")
        expect(prompts() == 2 && access.delivered == 2 && read("rpc.jsonl").components(separatedBy:"session/new").count == 4,
               "fresh sessions for every question")
        _ = await refused("refuse wrong recipient") { _ = try await ask("another") }
        expect(prompts() == 2 && access.delivered == 2,"wrong recipient sends nothing")
        _ = await refused("refuse oversized input") {
            _ = try await app.ask(expected:id,context:data,prompt:("",String(repeating:"a",count:200_000)))
        }
        expect(prompts() == 2 && access.delivered == 2,"oversize sends nothing")
        try await restore()
        access.valid = false
        _ = await refused("permission revoked") { _ = try await ask() }
        expect(prompts() == 2 && access.delivered == 2,"no data sent after refusal")
        access.valid = true
        try await restore()
        let stale = ApprovedAIContext(validate:{ access.valid = false },check:{
            guard access.valid else { throw AIDataFailure.changed }
        },delivered:{ access.delivered += 1 })
        _ = await refused("stale after validation") { _ = try await app.ask(expected:app.recipient!,context:stale,prompt:prompt) }
        expect(prompts() == 2 && access.delivered == 2,"rechecked before dispatch")
        expect(app.recipient == id && app.snapshot().state == .connected,"local validation failures preserve sign-in")
        access.valid = true
        try await restore()
        try mode("external")
        let before = app.recipient
        let switched = await refused("recipient switch before dispatch") { _ = try await ask() }
        expect((switched as? AIRecipientChanged)?.sent == false && app.recipient == nil && prompts() == 2,"changed account cannot take the pending question")
        try await restore()
        expect(app.account?.email == "changed@example.test" && app.recipient != before,"fresh recipient after switch")
        try mode("status-change")
        try put("account.txt","prior@example.test")
        _ = await refused("refresh detects switched account") { try await app.refreshAccount() }
        try await restore()
        try mode("status-change")
        let during = await refused("recipient switch during reply") { _ = try await ask() }
        expect((during as? AIRecipientChanged)?.sent == true && app.recipient == nil && prompts() == 3,"account switch cannot complete earlier reply")
        try await restore()

        try mode("partial")
        var partial = ""
        let pending = Task { try await ask(nil) { partial = $0 } }
        try await waitUntil { partial == "first" }
        let same = app.recipient
        let stoppedAt = Date()
        app.cancelReply()
        _ = await refused("Stop interrupts stalled reply") { _ = try await pending.value }
        expect(Date().timeIntervalSince(stoppedAt) < 0.8 && !app.isBusy,"Stop bounded and no stranded task")
        expect(app.recipient == same && app.snapshot().state == .connected,"agent acknowledges Stop without a fresh sign-in")
        try await restore()
        try mode("idle")
        let started = Date()
        let stalled = await refused("idle despite private thought messages") { _ = try await ask() }
        expect(stalled as? GeminiFailure == .timeout && Date().timeIntervalSince(started) < 3.5,"idle bounded")
        expect(app.snapshot().state == .offline,"stuck agent offers manual Retry")
        try await restore()
        expect(calls(#"["login"]"#) == 2 && app.recipient != same,"retry after stall uses existing sign-in and a fresh recipient")
        _ = try await ask()
        expect(prompts() == 6 && access.delivered == 6,"one new explicit question succeeds after interruption and timeout")
        var observed = [String]()
        let revoked = await refused("revoke while streaming") {
            _ = try await ask(nil){ observed.append($0); access.valid = false }
        }
        expect(revoked is AIDataFailure && observed.count == 1 && observed.last != answer,"no later chunk after revocation")
        access.valid = true
        try await restore()
        _ = await refused("policy changes mid-stream") {
            _ = try await ask(nil){ _ in access.enabled = false }
        }
        expect(app.recipient == nil && app.snapshot().state == .disabled,"policy blocks pending answer")
        access.enabled = true
        for which in ["tool","filesystem","tool-update","interrupted","malformed","wrong-session","short","no-model","signed-out","refuse-model","reused","ambiguous"] {
            try await restore()
            if which == "refuse-model" { try app.choose("gemini-hydrogen") }
            try mode(which)
            let count = prompts()
            let error = await refused("agent rejected \(which)") { _ = try await ask() }
            if ["tool","filesystem","tool-update"].contains(which) { expect(error as? GeminiFailure == .tool,"blocked \(which)") }
            let expectedCount = ["no-model","signed-out","refuse-model","reused","ambiguous"].contains(which) ? count : count+1
            expect(prompts() == expectedCount && access.delivered == expectedCount && !app.isBusy,"no retry or false receipt \(which)")
        }
        try await restore()
        let noStart = prompts()
        let duringValidation = ApprovedAIContext(validate:{
            try put("account.txt","another@example.test")
        },delivered:{ access.delivered += 1 })
        _ = await refused("account changed during validation") {
            _ = try await app.ask(expected:app.recipient!,context:duringValidation,prompt:prompt)
        }
        expect(prompts() == noStart && access.delivered == noStart,"nothing sent to a changed account")
        try await restore()
        try mode("stall-writing")
        let large = Task { @MainActor in
            try await app.ask(expected:app.recipient!,context:data,prompt:("",String(repeating:"x",count:195_000)))
        }
        try await waitUntil { access.delivered > noStart }
        let beforeStop = Date()
        app.cancelReply()
        _ = await refused("cancelled blocked pipe") { _ = try await large.value }
        expect(Date().timeIntervalSince(beforeStop) < 0.8 && !app.isBusy,"agent that stops reading cannot block Stop")
        expect(prompts() == noStart && access.delivered == noStart+1,"partial pipe write accounted for once without an automatic retry")
        try await restore()
        try mode("partial")
        let secondPending = Task { try await ask() }
        try await waitUntil { prompts() > noStart }
        try await app.signOut()
        _ = await refused("pending sign-out") { _ = try await secondPending.value }
        expect(app.recipient == nil && !app.isBusy && app.snapshot().state == .signedOut,"sign-out retires the pending process")
        try mode("")
        try await app.signIn()
        try mode("no-email")
        _ = await refused("account details no longer available") { try await app.refreshAccount() }
        try await app.refreshAccount()
        let opaque = app.recipient
        expect(app.snapshot().state == .connected && app.account?.email == "" && opaque != nil,"no account details remains connection-scoped")
        app.reset()
        try await app.refreshAccount()
        expect(app.recipient != opaque && app.recipient != nil,"connection key is never reused after process restart")
        let second = client()
        try await second.refreshAccount()
        expect(second.recipient != app.recipient && second.recipient != nil && calls(#"["login"]"#) == 3,
               "restore in new app instance uses no interactive login or old grants")
        let previous = prompts()
        let refreshing = Task { try await app.refreshAccount() }
        try await waitUntil { app.isChecking }
        let quick = try? await ask()
        try await refreshing.value
        expect(quick != nil && prompts() == previous+1,"Send while a pane passively checks the same account dispatches exactly once")
        try mode("status-idle")
        let paused = Task { try await app.refreshAccount() }
        try await waitUntil { app.isChecking }
        let fastSend = Task { try await ask() }
        try await Task.sleep(for:.milliseconds(65))
        let stopped = Date()
        app.cancelReply()
        let interrupted = await refused("Stop during passive check") { _ = try await fastSend.value }
        expect(interrupted is CancellationError && Date().timeIntervalSince(stopped) < 0.8 &&
               prompts() == previous+1,"Stop while checking an account makes no request and needs no provider response")
        paused.cancel()
        _ = try? await paused.value
        try mode("no-email")
        try await app.refreshAccount()
        try mode("")
        let switchedAccount = Task { try await app.refreshAccount() }
        try await waitUntil { app.isChecking }
        _ = await refused("recipient changed before quick Send") { _ = try await ask() }
        _ = try? await switchedAccount.value
        expect(app.recipient == nil && prompts() == previous+1,"a changed account loses the pending question without a retry")
        try await second.signOut()
        expect(app.recipient == nil && second.recipient == nil && read("account.txt") != "","disconnect invalidates other instance without global account logout")
        let callCount = read("calls.jsonl")
        try await app.refreshAccount()
        expect(read("calls.jsonl") == callCount && app.recipient == nil,"disconnect persists without a new process")
        expect(try FileManager.default.contentsOfDirectory(atPath:folder.path).isEmpty,"private profiles removed on reset")
        print("Gemini offline checks passed \(count), prompts \(prompts())")
    }
}
