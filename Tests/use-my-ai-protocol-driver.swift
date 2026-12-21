import Foundation

/// Use my AI below the panes: the words of Learning host contract 2, the recipient key, a saved sign-in across launches and an
/// updated component, offline versus signed out, the setup state, and binding a question, its stream and its tool calls to the
/// account shown. Every account is synthetic (Tests/mock-use-my-ai-server.py); nothing here signs in to a real service.
@main struct UseMyAIProtocolTests {
    static func check(_ ok: Bool, _ message: String) {
        guard ok else { print("FAIL: " + message); fflush(stdout); exit(1) }
        print("PASS: " + message); fflush(stdout)
    }
    static func lines(_ file: URL) -> [[String: Any]] {
        let text = (try? String(contentsOf: file, encoding: .utf8)) ?? ""
        return text.split(separator: "\n").compactMap { try? JSONSerialization.jsonObject(with: Data($0.utf8)) as? [String: Any] }
    }
    static func write(_ value: [String: Any], to file: URL) throws {
        try JSONSerialization.data(withJSONObject: value).write(to: file)
    }
    @MainActor static func waitFor(_ seconds: Double = 5, _ condition: () -> Bool) async throws -> Bool {
        let end = Date().addingTimeInterval(seconds)
        while Date() < end { if condition() { return true }; try await Task.sleep(nanoseconds: 50_000_000) }
        return condition()
    }
    static func snapshot(_ state: AIConnectionState, _ account: String? = nil, _ workspace: String? = nil,
                         provider: AIProvider = .chatGPT) -> AIConnectionSnapshot {
        AIConnectionSnapshot(provider: provider, state: state, account: account, workspace: workspace, recipient: state == .connected ? "key" : nil)
    }

    static func words() {
        typealias T = AIConnectionText
        let titles: [(AIConnectionState, String, String)] = [
            (.signedOut, "Use my AI…", "Choose an AI provider and sign in. Your draft is kept."),
            (.setup, "Set up ChatGPT…", "StatsDirect needs to install the ChatGPT component before it can check your saved sign-in. Your draft is kept."),
            (.restoring, "Connecting to ChatGPT…", "Checking your saved ChatGPT sign-in. Your draft is kept."),
            (.signingIn, "Finish ChatGPT sign-in…", "Finish signing in to ChatGPT in your browser. Your draft is kept and is not sent."),
            (.offline, "Retry", "StatsDirect could not reach ChatGPT to check your sign-in. Your draft is kept. Choose Retry."),
            (.disabled, "AI restricted by policy", "Online AI is disabled by your organisation. Local analysis, R, lessons and help remain available."),
        ]
        for (state, title, help) in titles {
            check(T.controlTitle(snapshot(state)) == title && T.controlHelp(snapshot(state)) == help, "contract 2 words for \(state.rawValue): \(title)")
        }
        check(T.signIn(.chatGPT) == "Sign in to ChatGPT…" && T.signInAgain(.chatGPT) == "Sign in again…", "AI Options' sign-in words")
        let a = snapshot(.connected, "researcher-a@example.invalid", "Example Lab"), b = snapshot(.connected, "researcher-b@example.invalid")
        let none = snapshot(.connected)
        check(T.controlTitle(a) == "ChatGPT", "connected, the control is the compact provider name")
        check(T.send(a) == "Send to ChatGPT as researcher-a@example.invalid (Example Lab)."
              && T.connected(a) == "Connected to ChatGPT as researcher-a@example.invalid (Example Lab).",
              "Send and the connection name the account and its workspace")
        check(T.send(b) == "Send to ChatGPT as researcher-b@example.invalid." && T.connected(b) == "Connected to ChatGPT as researcher-b@example.invalid.",
              "without a workspace name there are no brackets")
        check(T.send(none) == "Send to ChatGPT. Account details unavailable." && T.connected(none) == "Connected to ChatGPT. Account details unavailable.",
              "without an identity the words say that account details are unavailable")
        let earlier = " Earlier messages stay on this computer and are not sent. Check the account, then choose Send."
        check(T.destinationChanged(a, sent: false) == "ChatGPT is now connected as researcher-a@example.invalid (Example Lab). Your question was not sent and is back in the question box." + earlier
              && T.destinationChanged(a, sent: true) == "ChatGPT is now connected as researcher-a@example.invalid (Example Lab), so the reply was stopped. Your question is back in the question box." + earlier,
              "a changed account, before sending and during a reply")
        check(T.destinationChanged(none, sent: false) == "ChatGPT is now connected. Account details unavailable. Your question was not sent and is back in the question box." + earlier
              && T.destinationChanged(none, sent: true) == "ChatGPT is now connected. Account details unavailable. The reply was stopped and your question is back in the question box." + earlier,
              "a changed account without an identity")
        check(T.destinationChanged(snapshot(.signedOut), sent: false) == "ChatGPT is no longer connected. Your question was not sent and is back in the question box."
              && T.destinationChanged(snapshot(.signedOut), sent: true) == "ChatGPT is no longer connected, so the reply was stopped. Your question is back in the question box.",
              "a connection that ended, before sending and during a reply")
        check(T.signedInAgain(.chatGPT) == "You signed in to ChatGPT again, so the reply was stopped. Your question is back in the question box.",
              "the same account signing in again during a reply (host contract 2)")
        check(T.earlierMessagesStay(b) == "Messages above stay on this computer. They are not sent to ChatGPT as researcher-b@example.invalid."
              && T.earlierMessagesStay(none) == "Messages above stay on this computer. They are not sent to ChatGPT.",
              "the line where a conversation's account changes")
        // A second (mock) provider: the interface carries its name everywhere, with nothing particular to ChatGPT.
        let mock = AIProvider(id: "mockai", name: "Mock AI")
        let other = snapshot(.connected, "researcher-a@example.invalid", provider: mock)
        check(T.send(other) == "Send to Mock AI as researcher-a@example.invalid." && T.controlTitle(other) == "Mock AI"
              && T.controlTitle(snapshot(.signingIn, provider: mock)) == "Finish Mock AI sign-in…",
              "a second provider is named in its own words")
    }

    static func keys(_ work: URL) throws {
        let one = Data(repeating: 1, count: 32), two = Data(repeating: 2, count: 32)
        let a = AIRecipient.key(provider: "chatgpt", userID: "user-synthetic-a", accountID: "workspace-synthetic-a", secret: one)
        check(a != nil && a == AIRecipient.key(provider: "chatgpt", userID: "user-synthetic-a", accountID: "workspace-synthetic-a", secret: one),
              "the recipient key is the same for the same person and workspace")
        check(a != AIRecipient.key(provider: "chatgpt", userID: "user-synthetic-a", accountID: "workspace-synthetic-a2", secret: one),
              "another workspace of the same person is another recipient")
        check(a != AIRecipient.key(provider: "chatgpt", userID: "user-synthetic-b", accountID: "workspace-synthetic-a", secret: one),
              "another person in the same workspace is another recipient")
        check(a != AIRecipient.key(provider: "mockai", userID: "user-synthetic-a", accountID: "workspace-synthetic-a", secret: one),
              "the same ids with a second provider are another recipient")
        check(a != AIRecipient.key(provider: "chatgpt", userID: "user-synthetic-a", accountID: "workspace-synthetic-a", secret: two),
              "the key depends on this computer's secret")
        check(AIRecipient.key(provider: "chatgpt", userID: "", accountID: "workspace-synthetic-a", secret: one) == nil
              && AIRecipient.key(provider: "chatgpt", userID: "user-synthetic-a", accountID: "", secret: one) == nil,
              "with an id missing there is no stable key")
        check(!(a ?? "").contains("synthetic") && !(a ?? "").contains("@"), "the key shows neither the service's ids nor an email")
        // First use on a fresh profile. Foundation stops the process if a write asks to be both atomic and not
        // overwriting (Codex's finding of 12 December 2026), so this is also the check that first use survives.
        let manager = FileManager.default
        let folder = work.appendingPathComponent("store")
        let store = AIConnectionStore(folder: folder)
        let secret = store.secret()
        func mode(_ path: String) -> Int? { (try? manager.attributesOfItem(atPath: path)[.posixPermissions] as? NSNumber)?.intValue }
        check(secret.count == 32 && store.secret() == secret && AIConnectionStore(folder: folder).secret() == secret
              && mode(folder.appendingPathComponent("recipient-secret").path) == 0o600 && mode(folder.path) == 0o700,
              "on a fresh profile the recipient secret is made: 32 random bytes, kept for later launches, readable by this user only")
        // Many writers at first use, in this process: one secret.
        let racing = work.appendingPathComponent("store-threads")
        let results = UnsafeMutablePointer<Data>.allocate(capacity: 16)
        results.initialize(repeating: Data(), count: 16)
        DispatchQueue.concurrentPerform(iterations: 16) { results[$0] = AIConnectionStore(folder: racing).secret() }
        let all = (0..<16).map { results[$0] }
        results.deinitialize(count: 16); results.deallocate()
        let leftovers = (try? manager.contentsOfDirectory(atPath: racing.path))?.filter { $0 != "recipient-secret" } ?? ["unreadable"]
        check(all.allSatisfy { $0.count == 32 && $0 == all[0] } && AIConnectionStore(folder: racing).secret() == all[0] && leftovers.isEmpty,
              "sixteen threads making the secret at first use all get the one secret, and no temporary file is left")
        // Two launches at first use: separate processes.
        let shared = work.appendingPathComponent("store-processes")
        let processes = (0..<4).map { _ -> (Process, Pipe) in
            let process = Process(), pipe = Pipe()
            process.executableURL = URL(fileURLWithPath: CommandLine.arguments[0])
            process.arguments = ["--write-secret", shared.path]
            process.standardOutput = pipe
            return (process, pipe)
        }
        for (process, _) in processes { try process.run() }
        let printed = processes.map { process, pipe -> String in
            let data = pipe.fileHandleForReading.readDataToEndOfFile(); process.waitUntilExit()
            return String(decoding: data, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
        }
        check(printed.allSatisfy { $0.count == 64 && $0 == printed[0] } && hex(AIConnectionStore(folder: shared).secret()) == printed[0],
              "four launches making the secret at the same moment all use the one secret")
        // A damaged secret is replaced whole, never used.
        let damaged = work.appendingPathComponent("store-damaged")
        try manager.createDirectory(at: damaged, withIntermediateDirectories: true)
        try Data([1, 2, 3, 4, 5]).write(to: damaged.appendingPathComponent("recipient-secret"))
        let replaced = AIConnectionStore(folder: damaged).secret()
        check(replaced.count == 32 && (try? Data(contentsOf: damaged.appendingPathComponent("recipient-secret"))) == replaced,
              "a damaged secret is replaced whole")
    }
    static func hex(_ data: Data) -> String { data.map { String(format: "%02x", $0) }.joined() }

    @MainActor static func main() async throws {
        let args = CommandLine.arguments
        if args.count == 3, args[1] == "--write-secret" {
            print(hex(AIConnectionStore(folder: URL(fileURLWithPath: args[2])).secret())); fflush(stdout); exit(0)
        }
        let mockServer = URL(fileURLWithPath: args[1]), work = URL(fileURLWithPath: args[2]), resources = URL(fileURLWithPath: args[3])
        let manager = FileManager.default
        let home = work.appendingPathComponent("chatgpt-mock")
        try manager.createDirectory(at: home, withIntermediateDirectories: true)
        let log = home.appendingPathComponent("requests.jsonl"), auth = home.appendingPathComponent("auth.json")
        let control = home.appendingPathComponent("control.json")
        func calls(_ method: String) -> Int { lines(log).filter { $0["method"] as? String == method }.count }
        func signedIn(_ name: String) throws { try write(["account": name], to: auth) }
        UserDefaults.standard.set(false, forKey: "DisableOnlineTutor")

        words()
        try keys(work)

        // Launch 1: no saved sign-in, then a browser sign-in (the fixture completes it as account a).
        let first = ChatGPTTutor(executable: mockServer, storage: home, resources: resources)
        try await first.refreshAccount()
        check(first.snapshot().state == .signedOut && first.recipient == nil, "with no saved sign-in the connection is signed out")
        _ = try await first.signIn()
        check(try await waitFor { first.account != nil }, "a browser sign-in connects")
        let a = first.snapshot()
        check(a.state == .connected && AIConnectionText.send(a) == "Send to ChatGPT as researcher-a@example.invalid (Example Lab).",
              "account/read's agreed paths give the account, its workspace name and the recipient (result.userId, result.workspaceRouting.chatgptAccountId, result.account.workspaceName)")
        let recipientA = first.recipient!
        check(!recipientA.contains("researcher") && !recipientA.contains("synthetic"), "the recipient key carries neither the email nor the service's ids")
        first.shutdown()
        check(first.snapshot().state == .signedOut && first.snapshot().account == nil, "quitting stops the component and clears the shown account")

        // Launch 2: the same CODEX_HOME, a new process. The saved sign-in is used again, with no browser sign-in.
        let logins = calls("account/login/start")
        let second = ChatGPTTutor(executable: mockServer, storage: home, resources: resources)
        try await second.refreshAccount()
        check(second.snapshot().state == .connected && second.recipient == recipientA && calls("account/login/start") == logins,
              "a second launch restores the saved sign-in as the same recipient without signing in again")
        second.shutdown()

        // An updated component: another executable, as a new TutorRuntime version folder is, with the same CODEX_HOME.
        let updated = work.appendingPathComponent("TutorRuntime/0.178.0-updated/bin/codex-app-server")
        try manager.createDirectory(at: updated.deletingLastPathComponent(), withIntermediateDirectories: true)
        try manager.copyItem(at: mockServer, to: updated)
        let tutor = ChatGPTTutor(executable: updated, storage: home, resources: resources)
        defer { tutor.shutdown() }
        try await tutor.refreshAccount()
        check(tutor.snapshot().state == .connected && tutor.recipient == recipientA && calls("account/login/start") == logins,
              "an updated component checks the saved sign-in again and keeps the recipient, with no sign-in")

        // The same email in another workspace is another recipient, and a question bound to the first is never sent there.
        try signedIn("a2"); try await tutor.refreshAccount()
        let recipientA2 = tutor.recipient!
        check(recipientA2 != recipientA && AIConnectionText.send(tutor.snapshot()) == "Send to ChatGPT as researcher-a@example.invalid (Example Personal).",
              "the same email with a changed workspace is a different recipient, and Send says which workspace")
        let turns = calls("turn/start")
        do {
            _ = try await tutor.converse(context: "", messages: [["role": "user", "text": "PRIVATE_QUESTION_FOR_A"]], recipient: recipientA)
            check(false, "a question bound to another workspace was sent")
        } catch let changed as AIRecipientChanged {
            check(!changed.sent && changed.message == AIConnectionText.destinationChanged(tutor.snapshot(), sent: false) && calls("turn/start") == turns,
                  "the account is checked again just before sending: another recipient sends nothing (recipientChanged, not sent)")
        }

        // Partial identity (Codex QA with Windows, 12 December 2026). With one of the two ids absent, the recipient stands only
        // while everything the service reports stays the same: the same email does not show that it is the same recipient.
        func partial(_ from: String, _ to: String, _ what: String, sameEmail: Bool = true) async throws {
            try signedIn(from); try await tutor.refreshAccount()
            let first = tutor.recipient
            try await tutor.refreshAccount()
            check(first != nil && tutor.recipient == first, "\(what): checking the unchanged account again keeps its recipient")
            try signedIn(to); try await tutor.refreshAccount()
            let turnsBefore = calls("turn/start"), marker = "PRIVATE_QUESTION_BOUND_TO_" + from.uppercased()
            check(tutor.snapshot().state == .connected && tutor.recipient != nil && tutor.recipient != first,
                  "\(what): the second account is another recipient" + (sameEmail ? " although the email is the same" : ""))
            do {
                _ = try await tutor.converse(context: "", messages: [["role": "user", "text": marker]], recipient: first)
                check(false, "\(what): a question bound to the first account was sent to the second")
            } catch let changed as AIRecipientChanged {
                check(!changed.sent && calls("turn/start") == turnsBefore && !lines(log).contains { "\($0)".contains(marker) },
                      "\(what): a question bound to the first account is not sent to the second (recipientChanged, not sent)")
            }
        }
        try await partial("w1", "w2", "the workspace's id changes and the user's id is absent")
        try await partial("u1", "u2", "the user's id changes and the workspace's id is absent")
        try await partial("n1", "n2", "the email changes and neither id is given", sameEmail: false)
        try await partial("a", "a-unrouted", "the workspace's id stops being reported")
        try await partial("a-unrouted", "a", "the workspace's id starts being reported")
        // An outage does not change who the account is: Retry with the same report keeps the recipient.
        try signedIn("w1"); try await tutor.refreshAccount()
        let partialBeforeOutage = tutor.recipient
        try write(["accountRead": "offline"], to: control)
        do { try await tutor.refreshAccount() } catch {}
        try write(["accountRead": "ok"], to: control)
        try await tutor.refreshAccount()
        check(partialBeforeOutage != nil && tutor.recipient == partialBeforeOutage,
              "with partial identity, Retry after an outage with the same report keeps the recipient")
        // A reply in progress stops when the workspace's id changes with the user's id absent.
        do {
            _ = try await tutor.converse(context: "", messages: [["role": "user", "text": "SWITCH_DURING_REPLY w2"]], recipient: tutor.recipient)
            check(false, "a reply continued after the workspace's id changed")
        } catch let changed as AIRecipientChanged {
            check(changed.sent && tutor.recipient != partialBeforeOutage, "with partial identity, a reply stops when a known id changes during it")
        }
        // Signing out and in again, or a new start, gives a new recipient for an account without both ids.
        try signedIn("w1"); try await tutor.refreshAccount()
        let w1Again = tutor.recipient
        try FileManager.default.removeItem(at: auth); try await tutor.refreshAccount()
        check(tutor.snapshot().state == .signedOut, "the partial account signs out")
        try signedIn("w1"); try await tutor.refreshAccount()
        check(w1Again != nil && tutor.recipient != nil && tutor.recipient != w1Again,
              "with partial identity, a sign-out ends the recipient: the next sign-in is a new one even with the same report")
        let restarted = ChatGPTTutor(executable: mockServer, storage: home, resources: resources)
        try await restarted.refreshAccount()
        check(restarted.recipient != nil && restarted.recipient != tutor.recipient,
              "with partial identity, a new start is a new recipient, as for an account the service does not identify")
        restarted.shutdown()

        // During a reply another account signs in: the reply stops, and what arrives for the earlier account is dropped.
        try signedIn("a"); try await tutor.refreshAccount()
        var shown: [String] = []
        do {
            _ = try await tutor.converse(context: "", messages: [["role": "user", "text": "SWITCH_DURING_REPLY b"]],
                                         progress: { shown.append($0) }, recipient: recipientA)
            check(false, "a reply continued after the account changed")
        } catch let changed as AIRecipientChanged {
            check(changed.sent && changed.message == "ChatGPT is now connected as researcher-b@example.invalid, so the reply was stopped. Your question is back in the question box. Earlier messages stay on this computer and are not sent. Check the account, then choose Send.",
                  "a change of account during a reply stops it and says so")
        }
        try await Task.sleep(nanoseconds: 900_000_000)
        check(shown.contains { $0.contains("EARLY_PART") } && !shown.contains { $0.contains("LATE_PART") } && tutor.recipient != recipientA,
              "late reply events for the earlier account are dropped")

        // A tool call that arrives for the earlier account after the change is refused, and its handler never runs.
        try signedIn("a"); try await tutor.refreshAccount()
        var handled = 0
        let tool: [String: Any] = ["type": "function", "name": "statsdirect_method_help", "description": "Synthetic.",
                                   "inputSchema": ["type": "object", "properties": [String: Any](), "additionalProperties": false]]
        do {
            _ = try await tutor.converse(context: "", messages: [["role": "user", "text": "SWITCH_DURING_REPLY b WITH_LATE_TOOL"]],
                                         tools: [tool], toolHandler: { _, _ in handled += 1; return ["ok": true] }, recipient: recipientA)
            check(false, "a reply continued after the account changed")
        } catch is AIRecipientChanged {}
        check(try await waitFor { lines(log).contains { $0["id"] as? String == "late-tool" } }, "the late tool call was answered")
        let late = lines(log).first { $0["id"] as? String == "late-tool" }
        check(handled == 0 && (late?["result"] as? [String: Any])?["success"] as? Bool == false,
              "a late tool call for the earlier account is refused without running StatsDirect's handler")

        // Signed out during a reply.
        try signedIn("a"); try await tutor.refreshAccount()
        do {
            _ = try await tutor.converse(context: "", messages: [["role": "user", "text": "SWITCH_DURING_REPLY signed-out"]], recipient: recipientA)
            check(false, "a reply continued after sign-out")
        } catch let changed as AIRecipientChanged {
            check(changed.sent && changed.message == "ChatGPT is no longer connected, so the reply was stopped. Your question is back in the question box."
                  && tutor.snapshot().state == .signedOut, "a sign-out elsewhere during a reply stops it")
        }

        // Sign Out in AI Options during a reply: stopped for the same reason and in the same words as a sign-out elsewhere.
        try signedIn("a"); try await tutor.refreshAccount()
        final class Started { var early = false }
        let started = Started()
        let held = Task { @MainActor in
            try await tutor.converse(context: "", messages: [["role": "user", "text": "HOLD_REPLY"]],
                                     progress: { if $0.contains("EARLY_PART") { started.early = true } }, recipient: recipientA)
        }
        check(try await waitFor { started.early }, "the held reply began")
        try await tutor.signOut()
        do {
            _ = try await held.value
            check(false, "a reply continued after Sign Out")
        } catch let changed as AIRecipientChanged {
            check(changed.sent && changed.message == "ChatGPT is no longer connected, so the reply was stopped. Your question is back in the question box."
                  && tutor.snapshot().state == .signedOut, "Sign Out during a reply stops it and says so")
        }

        // Sign Out before ChatGPT's component has acknowledged the question (Windows 5.4.11, `3fabfe5d`: there a question
        // cancelled at that moment stops the component, and the sign-out then met a stopped component, failed and left the
        // saved sign-in in place). The Mac leaves its component running: the sign-out goes to it and removes the saved
        // sign-in, and the turn is interrupted when its acknowledgement arrives.
        try signedIn("a"); try await tutor.refreshAccount()
        let acknowledgement = home.appendingPathComponent("hold-acknowledgement")
        try Data().write(to: acknowledgement)
        let earlier = lines(log).count
        let called = { (line: [String: Any]) in line["method"] as? String }
        let unacknowledged = Task { @MainActor in
            try await tutor.converse(context: "", messages: [["role": "user", "text": "HOLD_ACKNOWLEDGEMENT"]], recipient: recipientA)
        }
        check(try await waitFor { lines(log).dropFirst(earlier).contains { called($0) == "turn/start" } },
              "the question was written, and its acknowledgement is withheld")
        try await tutor.signOut()
        do {
            _ = try await unacknowledged.value
            check(false, "a reply continued after Sign Out before the question was acknowledged")
        } catch let changed as AIRecipientChanged {
            check(changed.sent && changed.message == "ChatGPT is no longer connected, so the reply was stopped. Your question is back in the question box."
                  && tutor.snapshot().state == .signedOut, "Sign Out before the question is acknowledged stops the reply and says so")
        }
        let since = Array(lines(log).dropFirst(earlier))
        let signOuts = since.filter { called($0) == "account/logout" }.count
        let startedAgain = since.contains { called($0) == "initialize" }, interrupted = since.contains { called($0) == "turn/interrupt" }
        check(!FileManager.default.fileExists(atPath: auth.path) && signOuts == 1 && !startedAgain && !interrupted,
              "the component that had not acknowledged the question keeps running and forgets the saved sign-in")
        try FileManager.default.removeItem(at: acknowledgement)
        check(try await waitFor { lines(log).dropFirst(earlier).contains { called($0) == "turn/interrupt" } },
              "the turn acknowledged after Sign Out is interrupted")

        // No identity: a fresh key for each connection, so nothing older is sent to it.
        try signedIn("anonymous"); try await tutor.refreshAccount()
        let anonymous = tutor.recipient
        check(tutor.snapshot().state == .connected && AIConnectionText.send(tutor.snapshot()) == "Send to ChatGPT. Account details unavailable."
              && anonymous?.hasPrefix("chatgpt:session-") == true, "an account without identity connects with a random key of its own")
        let again = ChatGPTTutor(executable: mockServer, storage: home, resources: resources)
        try await again.refreshAccount()
        check(again.recipient != nil && again.recipient != anonymous, "the same unidentified account in a new connection is a new recipient")
        again.shutdown()

        // Offline is not signed out: an error keeps the saved sign-in, and Retry restores it.
        try signedIn("a"); try write(["accountRead": "offline"], to: control)
        let offline = ChatGPTTutor(executable: mockServer, storage: home, resources: resources)
        defer { offline.shutdown() }
        var raw = ""
        do { try await offline.refreshAccount(); check(false, "an account/read error was taken for an answer") }
        catch { raw = error.localizedDescription }
        check(offline.snapshot().state == .offline && !raw.contains("workspace routing") && !raw.contains("(401)"),
              "an account/read error is offline, not signed out, and its raw message is not shown")
        try write(["accountRead": "ok"], to: control)
        try await offline.refreshAccount()
        check(offline.snapshot().state == .connected && offline.recipient == recipientA, "Retry checks the saved sign-in again and connects")

        // A refused sign-in is signed out, whichever of the two agreed shapes says so.
        let store = AIConnectionStore(folder: work.appendingPathComponent("AI Connection"))
        check(store.hadCheckedSignIn("chatgpt"), "a checked sign-in is recorded, without any identity")
        for shape in ["refused", "relogin"] {
            try signedIn("a"); try write(["accountRead": shape], to: control)
            let refused = ChatGPTTutor(executable: mockServer, storage: home, resources: resources)
            try await refused.refreshAccount()
            check(refused.snapshot().state == .signedOut && refused.signInEnded && !store.hadCheckedSignIn("chatgpt")
                  && !refused.status.contains("refresh token"),
                  "a refused sign-in (\(shape)) is signed out and clears the record, without showing the raw message")
            refused.shutdown()
            store.setCheckedSignIn("chatgpt", true)
        }
        try write(["accountRead": "ok"], to: control)

        // Codex QA, 12 December 2026: the account changes while the question is being prepared, after the check and before
        // turn/start, when no reply exists yet that the change could stop. Nothing is sent, and the caller does not wait.
        try signedIn("a"); try await tutor.refreshAccount()
        try write(["threadStartSwitchTo": "b"], to: control)
        let turnsBeforePreparation = calls("turn/start"), preparing = Date()
        do {
            _ = try await tutor.converse(context: "", messages: [["role": "user", "text": "PRIVATE_QUESTION_PREPARED_FOR_A"]], recipient: recipientA)
            check(false, "a question prepared for one account was sent after another signed in")
        } catch let changed as AIRecipientChanged {
            check(!changed.sent && changed.message == AIConnectionText.destinationChanged(tutor.snapshot(), sent: false)
                  && calls("turn/start") == turnsBeforePreparation && Date().timeIntervalSince(preparing) < 10
                  && !lines(log).contains { "\($0)".contains("PRIVATE_QUESTION_PREPARED_FOR_A") },
                  "an account change while the question is being prepared sends nothing, says so, and the caller does not wait")
        }
        try write(["accountRead": "ok"], to: control)

        // Codex QA: a failed check of a known account is offline. What was shown is cleared (the panes offer Retry), the
        // saved sign-in is kept, and a check that succeeds restores the account, or shows the one the provider has now.
        try signedIn("a"); try await tutor.refreshAccount()
        try write(["accountRead": "offline"], to: control)
        do { try await tutor.refreshAccount(); check(false, "a failed check was taken for an answer") } catch {}
        let outage = tutor.snapshot()
        check(outage.state == .offline && outage.account == nil && tutor.recipient == nil && AIConnectionText.controlTitle(outage) == "Retry"
              && store.hadCheckedSignIn("chatgpt"),
              "a failed check of a known account shows Retry, clears the shown account and keeps the saved sign-in")
        do {
            _ = try await tutor.converse(context: "", messages: [["role": "user", "text": "PRIVATE_QUESTION_DURING_OUTAGE"]], recipient: recipientA)
            check(false, "a question was sent while the account could not be confirmed")
        } catch {
            check(!lines(log).contains { "\($0)".contains("PRIVATE_QUESTION_DURING_OUTAGE") }, "nothing is sent until a check succeeds")
        }
        try write(["accountRead": "ok"], to: control)
        try await tutor.refreshAccount()
        check(tutor.snapshot().state == .connected && tutor.recipient == recipientA, "Retry restores the same account")
        try write(["accountRead": "offline"], to: control)
        do { try await tutor.refreshAccount() } catch {}
        try signedIn("b"); try write(["accountRead": "ok"], to: control)
        try await tutor.refreshAccount()
        check(tutor.snapshot().state == .connected && tutor.recipient != recipientA
              && AIConnectionText.send(tutor.snapshot()) == "Send to ChatGPT as researcher-b@example.invalid.",
              "Retry after the provider's account changed shows the account it has now")
        // A check that fails during a reply stops the reply: its account can no longer be confirmed.
        try signedIn("a"); try await tutor.refreshAccount()
        do {
            _ = try await tutor.converse(context: "", messages: [["role": "user", "text": "SWITCH_DURING_REPLY offline"]], recipient: tutor.recipient)
            check(false, "a reply continued after its account could not be confirmed")
        } catch let changed as AIRecipientChanged {
            check(changed.sent && changed.message == "ChatGPT is no longer connected, so the reply was stopped. Your question is back in the question box."
                  && tutor.snapshot().state == .offline, "a failed check during a reply stops it, and the connection offers Retry")
        }
        try write(["accountRead": "ok"], to: control)
        try await tutor.refreshAccount()

        // Setup: the component for this version is missing. A saved sign-in (StatsDirect's record, or on the first start
        // after this update the component's own file) makes it setup; without one it is signed out. A passive check
        // downloads nothing.
        let runtime = TutorRuntimeInstaller(resources: resources, root: work.appendingPathComponent("missing-runtime"))
        let setup = ChatGPTTutor(executable: runtime.executable, storage: home, resources: resources, runtime: runtime)
        try await setup.refreshAccount()
        check(!runtime.isInstalled && setup.snapshot().state == .setup && !manager.fileExists(atPath: runtime.root.path),
              "a missing component with a checked sign-in is setup, and checking it downloads nothing")
        store.setCheckedSignIn("chatgpt", false)
        check(setup.snapshot().state == .setup, "on the first start after this update the component's saved sign-in file counts (it is never read)")
        try manager.removeItem(at: auth)
        check(setup.snapshot().state == .signedOut, "with no saved sign-in a missing component is signed out")

        // Nothing StatsDirect keeps about the connection holds an account's identity.
        for file in (try manager.contentsOfDirectory(at: work.appendingPathComponent("AI Connection"), includingPropertiesForKeys: nil)) {
            let data = try Data(contentsOf: file)
            check(!String(decoding: data, as: UTF8.self).contains("researcher") && !String(decoding: data, as: UTF8.self).contains("synthetic"),
                  "\(file.lastPathComponent) holds no email or service id")
        }
        print("PASS: Use my AI protocol checks completed"); fflush(stdout)
    }
}
