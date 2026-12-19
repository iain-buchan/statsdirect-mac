import Cocoa
import WebKit

/// The model choice and the allowance in the app, against Tests/mock-use-my-ai-server.py (synthetic accounts, models and
/// allowances; no real page opens): AI Options' Model and Allowance rows, the reply label that names the model, the early
/// line at 90% in a pane and in Learning, and the sentences for a used-up allowance, a busy service and a withdrawn model in
/// Script AI, AI Assist and Learning. Windows' specification of 12 December 2026.
@main struct AIModelAllowanceAppTests {
    @MainActor static func check(_ ok: Bool, _ message: String) throws {
        guard ok else { throw NSError(domain: "AIModel", code: 1, userInfo: [NSLocalizedDescriptionKey: message]) }
        print("PASS: " + message); fflush(stdout)
    }
    @MainActor static func wait(_ what: String, seconds: Double = 30, _ condition: () async throws -> Bool) async throws {
        let end = Date().addingTimeInterval(seconds)
        while Date() < end { if try await condition() { return }; try await Task.sleep(nanoseconds: 50_000_000) }
        throw NSError(domain: "AIModel", code: 2, userInfo: [NSLocalizedDescriptionKey: "Timed out: " + what])
    }
    @MainActor static func control<T: NSView>(_ id: String, in view: NSView) -> T? {
        if view.identifier?.rawValue == id, let match = view as? T { return match }
        for child in view.subviews { if let match: T = control(id, in: child) { return match } }
        return nil
    }
    /// The label above each message of a pane's conversation, as the page holds it.
    @MainActor static func labels(_ web: WKWebView) async -> [String] {
        let script = "Array.from(document.querySelectorAll('.message-label')).map(e => e.textContent)"
        return (try? await web.evaluateJavaScript(script)) as? [String] ?? []
    }
    /// A picture of a window, when the script that runs this driver takes them (STATSDIRECT_RETEST_SHOTS, as the retest kit does).
    @MainActor static func picture(_ window: NSWindow, _ name: String) async {
        guard let folder = ProcessInfo.processInfo.environment["STATSDIRECT_RETEST_SHOTS"] else { return }
        let shots = URL(fileURLWithPath: folder), image = shots.appendingPathComponent(name + ".png")
        try? await Task.sleep(nanoseconds: 300_000_000)
        try? "\(window.windowNumber)".write(to: shots.appendingPathComponent("request-" + name), atomically: true, encoding: .utf8)
        let end = Date().addingTimeInterval(8)
        while Date() < end, !FileManager.default.fileExists(atPath: image.path) { try? await Task.sleep(nanoseconds: 100_000_000) }
    }
    @MainActor static func transcript(_ web: WKWebView) async -> String {
        (try? await web.evaluateJavaScript("document.body.innerText")) as? String ?? ""
    }
    @MainActor static func main() {
        let app = NSApplication.shared; app.setActivationPolicy(.regular)
        UserDefaults.standard.set(false, forKey: "automaticUpdateChecks"); UserDefaults.standard.set(false, forKey: "DisableOnlineTutor")
        let v = Viewer(); app.delegate = v
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) {
            Task { @MainActor in
                do { try await run(v); print("PASS: model choice and allowance app checks completed"); fflush(stdout) }
                catch { AIModelPreference.chosen = nil; print("FAIL:", error.localizedDescription); fflush(stdout); exit(1) }
                v.closeApproved = true; app.terminate(nil)
            }
        }
        DispatchQueue.global().asyncAfter(deadline: .now() + 300) { print("FAIL: model choice and allowance app checks timed out"); fflush(stdout); exit(1) }
        app.run()
    }

    @MainActor static func run(_ v: Viewer) async throws {
        typealias T = AIConnectionText
        let manager = FileManager.default
        let root = URL(fileURLWithPath: manager.currentDirectoryPath)
        let base = root.appendingPathComponent(".build/ai-model-app-" + UUID().uuidString)
        let storage = base.appendingPathComponent("chatgpt-mock")
        try manager.createDirectory(at: storage, withIntermediateDirectories: true)
        v.learningStorageOverride = base.appendingPathComponent("Learning")
        v.chatGPTTutor.shutdown()
        v.chatGPTTutor = ChatGPTTutor(executable: root.appendingPathComponent("Tests/mock-use-my-ai-server.py"), storage: storage,
                                      resources: v.root.appendingPathComponent("Tutor"))
        v.chatGPTTutor.changed = { [weak v] in v?.connectionChanged() }
        v.aiOptions.openBrowser = { _ in true }
        AIModelPreference.chosen = nil

        func requests(_ method: String) -> [[String: Any]] {
            let text = (try? String(contentsOf: storage.appendingPathComponent("requests.jsonl"), encoding: .utf8)) ?? ""
            let all = text.split(separator: "\n").compactMap { try? JSONSerialization.jsonObject(with: Data($0.utf8)) as? [String: Any] }
            return all.filter { $0["method"] as? String == method }
        }
        func calls(_ method: String) -> Int { requests(method).count }
        func lastStart() -> [String: Any] { requests("thread/start").last?["params"] as? [String: Any] ?? [:] }
        func lastTurn() -> [String: Any] { requests("turn/start").last?["params"] as? [String: Any] ?? [:] }
        func write(_ value: [String: Any], _ name: String) throws {
            try JSONSerialization.data(withJSONObject: value).write(to: storage.appendingPathComponent(name), options: .atomic)
        }
        func signedInElsewhere(_ name: String) async throws {
            try write(["account": name], "auth.json")
            try await v.chatGPTTutor.refreshAccount()
        }
        let options = v.aiOptions
        func openOptions() async throws {
            v.openAIOptions()
            try await wait("AI Options did not finish opening") {
                options.window.isVisible && !v.chatGPTTutor.isCheckingAccount && options.progress.isHidden
            }
        }
        func shown(_ view: NSView) -> Bool { !view.isHiddenOrHasHiddenAncestor }
        func hold(_ method: String) throws -> URL {
            let gate = storage.appendingPathComponent("hold-" + method.replacingOccurrences(of: "/", with: "-"))
            try Data().write(to: gate)
            return gate
        }
        func busy(_ text: String) -> Bool {
            guard let content = options.window.contentView else { return false }
            content.layoutSubtreeIfNeeded()
            return shown(options.progress) && options.progress.isIndeterminate && options.progress.style == .spinning
                && options.progress.accessibilityLabel() == text && !options.progress.bounds.isEmpty
                && content.bounds.contains(options.progress.convert(options.progress.bounds, to: content))
                && shown(options.done) && options.done.isEnabled && content.bounds.contains(options.done.convert(options.done.bounds, to: content))
        }
        func titles() -> [String] { options.modelPopup.itemArray.map(\.title) }
        func choose(_ index: Int) {
            options.modelPopup.selectItem(at: index)
            _ = options.modelPopup.sendAction(options.modelPopup.action, to: options.modelPopup.target)
        }
        func effort(_ index: Int) {
            options.effortPopup.selectItem(at: index)
            _ = options.effortPopup.sendAction(options.effortPopup.action, to: options.effortPopup.target)
        }
        let soon = 1_797_085_800.0, later = 1_797_600_000.0
        func date(_ seconds: Double) -> Date { Date(timeIntervalSince1970: seconds) }
        func window(_ percent: Double, _ minutes: Int, _ resets: Double) -> [String: Any] {
            ["usedPercent": percent, "windowDurationMins": minutes, "resetsAt": resets]
        }
        func limits(_ primary: [String: Any], _ secondary: [String: Any]) -> [String: Any] {
            ["limitId": "codex", "primary": primary, "secondary": secondary]
        }
        let usual = limits(window(42, 300, soon), window(91, 10080, later))

        // 1. Signed out: AI Options has neither row, and reads nothing.
        try await openOptions()
        try check(options.status.stringValue == "Not signed in" && !shown(options.modelPopup) && !shown(options.allowance) && !shown(options.modelNote)
                  && !shown(options.advanced) && !shown(options.effortPopup)
                  && calls("model/list") == 0 && calls("account/rateLimits/read") == 0,
                  "signed out, AI Options shows no Model or Allowance row and reads neither")

        // 2. Delay each response independently. Inspect the actual window before yielding to the account task, then
        //    between requests. Opening again while a response is out must join the same check.
        options.window.performClose(nil)
        let initialReads = calls("account/read")
        let accountGate = try hold("account/read"), modelGate = try hold("model/list"), allowanceGate = try hold("account/rateLimits/read")
        try write(["rateLimits": usual], "control.json")
        try write(["account": "a"], "auth.json")
        v.openAIOptions()
        let connecting = "Connecting to ChatGPT…", loading = "Loading available models…", checking = "Checking allowance…"
        let identity = "Connected to ChatGPT as researcher-a@example.invalid (Example Lab)."
        try check(options.status.stringValue == connecting && !options.primary.isEnabled && !shown(options.secondary)
                  && !shown(options.modelPopup) && !shown(options.allowance) && busy(connecting),
                  "the very first frame checks the saved sign-in with a spinner and Done, without offering a second sign-in")
        try await wait("no saved sign-in check") { calls("account/read") == initialReads + 1 }
        v.openAIOptions()
        try check(busy(connecting) && calls("model/list") == 0 && calls("account/rateLimits/read") == 0, "no model or allowance read before confirmation")
        await picture(options.window, "ai-options-connecting")
        try manager.removeItem(at: accountGate)
        try await wait("no requests after confirming the account") { calls("model/list") == 1 && calls("account/rateLimits/read") == 1 }
        let both = loading + " " + checking
        try check(options.status.stringValue == identity && busy(both) && !shown(options.modelPopup) && !options.modelPopup.isEnabled && !shown(options.advanced)
                  && shown(options.modelLoading) && options.modelLoading.stringValue == loading
                  && shown(options.allowance) && options.allowance.stringValue == checking
                  && shown(options.secondary) && options.secondary.title == "Sign Out" && options.secondary.isEnabled,
                  "model loading keeps the confirmed account and Sign Out, with the chooser disabled")
        func allowanceTop() -> CGFloat {
            let content = options.window.contentView!
            content.layoutSubtreeIfNeeded()
            return content.bounds.maxY - options.allowance.convert(options.allowance.bounds, to: content).maxY
        }
        let pendingTop = allowanceTop()
        await picture(options.window, "ai-options-loading-models")
        options.done.performClick(nil)
        try check(!options.window.isVisible && options.progress.isHidden, "Done closes the window and stops its spinner during a read")
        v.openAIOptions()
        try check(busy(both) && options.status.stringValue == identity, "reopening during the same read resumes its progress")
        try manager.removeItem(at: modelGate)
        try await wait("the model list did not appear before allowance") { shown(options.modelPopup) && options.modelPopup.isEnabled }
        v.openAIOptions()
        try check(options.status.stringValue == identity && busy(checking) && shown(options.allowance)
                  && options.allowance.stringValue == checking && options.allowance.accessibilityValue() == checking
                  && options.modelPopup.isEnabled && options.modelPopup.numberOfItems == 4 && options.secondary.isEnabled
                  && abs(allowanceTop() - pendingTop) <= 1,
                  "the model can be chosen while the allowance is being checked, with the account and Sign Out still present")
        await picture(options.window, "ai-options-checking-allowance")
        options.advanced.performClick(nil)
        try check(shown(options.effortPopup) && options.effortPopup.titleOfSelectedItem == "Model default (Medium)",
                  "the first Advanced click works as soon as models arrive, even while checking the allowance")
        effort(3)
        try manager.removeItem(at: allowanceGate)
        try await wait("AI Options did not finish reading the allowance") { options.progress.isHidden && shown(options.allowance) && !shown(options.modelLoading) }
        try check(shown(options.effortPopup) && options.effortPopup.titleOfSelectedItem == "High" && v.chatGPTTutor.selectedEffort == "high",
                  "the later allowance reply leaves Advanced open and keeps the user's effort selection")
        effort(0)
        options.advanced.performClick(nil)
        let content = options.window.contentView ?? NSView()
        let modelLabel: NSTextField? = control("ai-options-model-label", in: content), allowanceLabel: NSTextField? = control("ai-options-allowance-label", in: content)
        try check(calls("account/read") == initialReads + 1 && calls("model/list") == 2 && calls("account/rateLimits/read") == 1
                  && calls("account/login/start") == 0 && calls("thread/start") == 0,
                  "opening repeatedly checks the saved account, both model pages and allowance just once, without signing in or sending")
        try check(modelLabel?.stringValue == "Model:" && shown(options.modelPopup)
                  && titles() == ["ChatGPT's default (Fixture Large)", "Fixture Large", "Fixture Small", "Fixture Mini"]
                  && options.modelPopup.indexOfSelectedItem == 0 && AIModelPreference.chosen == nil,
                  "the Model row: the provider's default named first, then each model that is not hidden, in the provider's order")
        let defaultHelp = "The model ChatGPT uses for this account unless you choose another."
        try check(options.modelPopup.itemArray.map { $0.toolTip ?? "" } == [defaultHelp, "The largest synthetic model.", "A smaller synthetic model.", ""]
                  && options.modelPopup.toolTip == defaultHelp && options.modelPopup.accessibilityHelp() == defaultHelp
                  && options.modelPopup.accessibilityLabel() == "Model",
                  "each model's description is its tooltip, and the chosen entry's is the control's tooltip and VoiceOver help")
        let fiveHour = "5-hour: 42% used, resets on \(T.day(date(soon))) at \(T.time(date(soon)))"
        let weekly = "Weekly: 91% used, resets on \(T.day(date(later))) at \(T.time(date(later)))"
        try check(allowanceLabel?.stringValue == "Allowance:" && options.allowance.stringValue == fiveHour + "\n" + weekly
                  && options.allowance.accessibilityValue() == options.allowance.stringValue && options.allowance.accessibilityLabel() == "Allowance",
                  "the Allowance row: one line for each window, the shorter first, with the percentage used and when it resets")
        options.window.contentView?.layoutSubtreeIfNeeded()
        func whole(_ field: NSTextField) -> Bool {
            guard shown(field), let cell = field.cell else { return false }
            let needed = cell.cellSize(forBounds: NSRect(x: 0, y: 0, width: field.frame.width, height: 10_000)).height
            return field.frame.height + 1 >= needed && content.bounds.insetBy(dx: -0.5, dy: -0.5).contains(field.convert(field.bounds, to: content))
        }
        try check(whole(options.allowance) && content.bounds.contains(options.modelPopup.convert(options.modelPopup.bounds, to: content))
                  && content.bounds.contains(options.done.convert(options.done.bounds, to: content)),
                  "both rows and Done are whole inside AI Options")
        await picture(options.window, "ai-options-model-and-allowance")

        // Advanced follows the model catalogue. An explicit level is independent of the provider's recommendation.
        try check(shown(options.advanced) && options.advanced.title == "Advanced" && !options.advanced.isAccessibilityExpanded()
                  && !shown(options.effortPopup) && !options.effortPopup.isEnabled, "Advanced starts collapsed below Model")
        options.advanced.performClick(nil)
        content.layoutSubtreeIfNeeded()
        let effortTitles = options.effortPopup.itemArray.map(\.title)
        try check(options.advanced.isAccessibilityExpanded() && shown(options.effortPopup) && options.effortPopup.isEnabled
                  && options.effortPopup.accessibilityLabel() == "Reasoning effort" && options.effortPopup.indexOfSelectedItem == 0
                  && effortTitles == ["Model default (Medium)", "Low", "Medium", "High", "Extra high", "Max"]
                  && AIReasoningChoice.saved == nil, "the default model offers its recommendation and usable levels in order without Ultra or Persistent")
        try check(content.bounds.contains(options.effortPopup.convert(options.effortPopup.bounds, to: content))
                  && content.bounds.contains(options.done.convert(options.done.bounds, to: content)) && whole(options.allowance),
                  "the expanded effort control, allowance and Done fit inside the window")
        await picture(options.window, "ai-options-effort")
        effort(4)
        try check(options.effortPopup.titleOfSelectedItem == "Extra high" && v.chatGPTTutor.selectedEffort == "xhigh"
                  && options.effortPopup.accessibilityHelp() == "Fixture xhigh effort." && calls("thread/start") == 0,
                  "a manual choice uses the provider id, with its description for hover and VoiceOver, without sending")
        effort(0)
        try check(AIReasoningChoice.saved == nil && v.chatGPTTutor.selectedEffort == nil, "Model default clears the explicit choice")
        effort(2)
        try check(AIReasoningChoice.saved?.effort == "medium", "explicit Medium is distinct from following the current Medium default")
        choose(3)
        try check(!shown(options.advanced) && !shown(options.effortPopup) && AIReasoningChoice.saved == nil,
                  "switching to a model with one level removes the control and forgets the old choice")

        // 3. Choosing a model saves it for this user at once: no confirmation, nothing sent, nothing read again.
        choose(2)
        options.advanced.performClick(nil)
        try check(options.effortPopup.itemArray.map(\.title) == ["Model default (Low)", "Low", "High"]
                  && options.effortPopup.indexOfSelectedItem == 0, "a different model uses its own recommendation and supported levels")
        effort(2)
        try check(AIModelPreference.chosen?.id == "fixture-small-id" && AIModelPreference.chosen?.name == "Fixture Small"
                  && options.modelPopup.titleOfSelectedItem == "Fixture Small" && options.modelPopup.toolTip == "A smaller synthetic model."
                  && options.modelPopup.accessibilityHelp() == "A smaller synthetic model." && options.window.attachedSheet == nil
                  && calls("model/list") == 2 && calls("thread/start") == 0,
                  "choosing a model saves its id and display name with no confirmation, and sends and reads nothing")
        options.window.performClose(nil)
        // The other reply order: allowance first, while a two-page list is still pending.
        let slowModels = try hold("model/list")
        v.openAIOptions()
        try await wait("allowance did not finish independently") {
            calls("model/list") == 3 && calls("account/rateLimits/read") == 2 && busy(loading)
        }
        try check(shown(options.modelLoading) && !shown(options.modelPopup) && !shown(options.advanced) && options.allowance.stringValue == fiveHour + "\n" + weekly
                  && shown(options.allowance) && options.secondary.isEnabled, "allowance is ready while models load, without offering the old list")
        await picture(options.window, "ai-options-allowance-first")
        try manager.removeItem(at: slowModels)
        try await wait("AI Options did not read again when reopened") { calls("model/list") == 4 && calls("account/rateLimits/read") == 2 }
        try await wait("AI Options did not keep the choice") {
            options.progress.isHidden && shown(options.modelPopup) && options.modelPopup.numberOfItems == 4 && options.modelPopup.titleOfSelectedItem == "Fixture Small"
        }
        try check(true, "each opening of AI Options reads the list and the allowance afresh, and the choice stays selected")
        try check(!shown(options.effortPopup) && shown(options.advanced), "reopening collapses Advanced without losing the saved choice")
        options.advanced.performClick(nil)
        try check(options.effortPopup.titleOfSelectedItem == "High", "reopening with the same account and model restores High")
        options.window.performClose(nil)

        // 4. Script AI: the chosen model goes with the next question, the reply's label names the model that answered, and
        //    the early line at 90% shows once for its window in place of the usual words.
        let script = v.makeRScript(script: "x <- c(1, 2, 3)", saved: true)
        let ai = v.scriptAI
        ai.open(script)
        try await wait("Script AI did not open") { ai.visible && ai.view.window != nil && !v.chatGPTTutor.isCheckingAccount }
        // Wait for the new script to settle, not for a fixed time (reliability audit T2). The classic script editor takes the keyboard
        // shortly after it opens; the interactive console's page, once loaded, leaves it in Script AI's question box (27b55d72).
        try await wait("the new script did not settle with the keyboard where it belongs") { () async throws -> Bool in
            if let pane = script.rPane { return v.window.firstResponder === pane.editor }
            let ready = (try? await script.web.evaluateJavaScript("document.readyState==='complete'&&!!window.StatsDirectRConsole")) as? Bool == true
            return script.rConsolePane != nil && !script.web.isLoading && ready && v.window.firstResponder === ai.input
        }
        func scriptReplies() async -> Int { (await transcript(ai.transcript.web)).components(separatedBy: "Reply from account a.").count - 1 }
        func askScript(_ question: String) async throws {
            let before = await scriptReplies()
            ai.input.string = question; ai.send()
            try await wait("Script AI's question was not answered: " + question) { let now = await scriptReplies(); return !ai.isBusy && now == before + 1 }
        }
        func failScript(_ question: String) async throws -> String {
            let turns = calls("turn/start")
            ai.showNotice(""); ai.input.string = question; ai.send()
            try await wait("Script AI's question did not fail: " + question) { !ai.isBusy && calls("turn/start") == turns + 1 && !ai.notice.stringValue.isEmpty }
            return ai.notice.stringValue
        }
        try await askScript("MODEL_QUESTION_ONE")
        try check(lastTurn()["effort"] as? String == "high" && lastStart()["effort"] == nil,
                  "Script AI sends the selected effort on the turn, not on the thread")
        let scriptLabels = await labels(ai.transcript.web)
        try check(lastStart()["model"] as? String == "fixture-small" && scriptLabels == ["You", "StatsDirect AI · fixture-small"] && calls("model/list") == 4,
                  "Script AI: the chosen model goes with the question, and the reply is labelled StatsDirect AI · and the model that answered")
        let early = T.allowanceNearlyUsed(.chatGPT, percent: 91, resets: date(later))
        try check(ai.notice.stringValue == early && early == "You have used 91% of your ChatGPT allowance. ChatGPT reports that it resets on \(T.day(date(later))) at \(T.time(date(later))). A smaller model may use less of it: choose one in AI Options.",
                  "Script AI: after a reply, a window at 90% or more is told in the status line under the conversation")
        await picture(v.window, "script-ai-model-label-and-early-line")
        let usualWords = "Reply received. Review suggested code before running it in R."
        try await askScript("MODEL_QUESTION_TWO")
        try check(ai.notice.stringValue == usualWords, "the early line shows once for its window; the next reply has the usual words")

        // 5. Failures in Script AI. The question goes back to its box, and the sentence says so where it is true.
        var reads = calls("account/rateLimits/read")
        try write(["rateLimits": limits(window(100, 300, soon), window(91, 10080, later))], "control.json")
        var told = try await failScript("FAIL_USAGE script")
        try check(told == "You have used up your ChatGPT allowance. ChatGPT reports that it resets on \(T.day(date(soon))) at \(T.time(date(soon))). Your question is back in the question box."
                  && ai.input.string == "FAIL_USAGE script" && calls("account/rateLimits/read") == reads + 1,
                  "Script AI: a used-up allowance is read afresh and told with the full window's reset time, and the question is back in its box")
        await picture(v.window, "script-ai-allowance-used-up")
        reads = calls("account/rateLimits/read")
        told = try await failScript("FAIL_OVERLOAD script")
        let rate = try await failScript("FAIL_RATE script")
        try check(told == "ChatGPT is busy. Try again in a moment. Your question is back in the question box." && rate == told
                  && ai.input.string == "FAIL_RATE script" && calls("account/rateLimits/read") == reads,
                  "Script AI: an overloaded service and a short rate limit are told as busy, with no allowance read")
        try write(["rateLimits": usual, "withdrawn": ["fixture-small"]], "control.json")
        told = try await failScript("QUESTION_FOR_A_WITHDRAWN_MODEL")
        try check(told == "ChatGPT no longer offers Fixture Small. StatsDirect has gone back to ChatGPT's default. Choose Send again."
                  && ai.input.string == "QUESTION_FOR_A_WITHDRAWN_MODEL" && AIModelPreference.chosen == nil,
                  "Script AI: a model ChatGPT no longer offers clears the choice, and the sentence names it and asks for Send again")
        let repliesBefore = await scriptReplies()
        ai.send()
        try await wait("Send again was not answered") { let now = await scriptReplies(); return !ai.isBusy && now == repliesBefore + 1 }
        let afterWithdrawal = await labels(ai.transcript.web)
        try check(lastStart()["model"] == nil && afterWithdrawal.last == "StatsDirect AI · fixture-model",
                  "Send again goes to ChatGPT's default, with no model named, and the label names the model that answered")
        // A reply stopped part-way keeps the label of the model that was writing it, as on Windows.
        ai.input.string = "HOLD_REPLY script"; ai.send()
        try await wait("the held reply did not begin") { (await transcript(ai.transcript.web)).contains("EARLY_PART") }
        ai.stop()
        try await wait("the stopped reply was not kept") { (await transcript(ai.transcript.web)).contains("Reply stopped before completion") }
        let stoppedLabels = await labels(ai.transcript.web)
        try check(stoppedLabels.last == "StatsDirect AI · fixture-model" && !ai.isBusy,
                  "Script AI: a reply stopped before completion is still labelled with the model that was writing it")
        try await Task.sleep(nanoseconds: 1_500_000_000)   // the fixture's late part for the stopped reply arrives and is dropped
        ai.input.string = ""

        // 6. AI Options, when the list no longer has the saved model: the choice is cleared and the window says so.
        AIModelPreference.chosen = ("fixture-retired", "Fixture Retired")
        try write(["rateLimits": usual], "control.json")
        try await openOptions()
        let retired = "ChatGPT no longer offers Fixture Retired. StatsDirect has gone back to ChatGPT's default."
        try await wait("AI Options did not say that the saved model has gone") { options.modelNote.stringValue == retired }
        try check(shown(options.modelNote) && AIModelPreference.chosen == nil && options.modelPopup.indexOfSelectedItem == 0
                  && titles().first == "ChatGPT's default (Fixture Large)",
                  "AI Options: a saved model the list no longer has is cleared, the first entry is shown, and the window says so")
        await picture(options.window, "ai-options-model-no-longer-offered")
        choose(3)
        try check(!shown(options.modelNote) && AIModelPreference.chosen?.id == "fixture-mini" && options.modelPopup.titleOfSelectedItem == "Fixture Mini"
                  && options.modelPopup.toolTip == nil,
                  "choosing a model takes that sentence away")
        options.window.performClose(nil)

        // 7. The list cannot be read: ChatGPT's default and the saved choice by its saved name, still selected and still sent.
        try write(["rateLimits": usual, "modelList": "error"], "control.json")
        var lists = calls("model/list")
        try await openOptions()
        try await wait("AI Options did not show the row without a list") { calls("model/list") == lists + 1 && options.modelPopup.numberOfItems == 2 }
        try check(titles() == ["ChatGPT's default", "Fixture Mini"] && options.modelPopup.indexOfSelectedItem == 1
                  && AIModelPreference.chosen?.id == "fixture-mini" && shown(options.allowance) && !shown(options.modelNote)
                  && !shown(options.advanced) && !shown(options.effortPopup),
                  "AI Options: when the list cannot be read the row has ChatGPT's default and the saved choice, still selected")
        options.window.performClose(nil)

        // 8. Learning: the model with the reply, the early line as a notice, and failures with nothing said about the question box.
        v.openLearning()
        guard let learning = v.documents.first(where: { $0.kind == "learn" }) else {
            throw NSError(domain: "AIModel", code: 3, userInfo: [NSLocalizedDescriptionKey: "Learning did not open"])
        }
        try await wait("Learning did not load") { learning.learningRendererReady }
        learning.learningSourceID = "__none__"
        func learnedEntries() -> [[String: Any]] { learning.learningState?["conversation"] as? [[String: Any]] ?? [] }
        func onPage(_ id: String, _ property: String = "textContent") async -> String {
            (try? await learning.web.evaluateJavaScript("document.getElementById('\(id)')?.\(property) ?? ''")) as? String ?? ""
        }
        func askOnPage(_ question: String) async throws {
            _ = try await v.learningJavaScript(learning, "({ok:(document.getElementById('question').value='\(question)',document.getElementById('send').click(),true)})")
        }
        try write(["rateLimits": usual, "modelList": "error",
                   "rateLimitsUpdate": limits(["usedPercent": 50], ["usedPercent": 93, "resetsAt": later + 604_800])], "control.json")
        var turns = calls("turn/start")
        lists = calls("model/list")
        try await askOnPage("LIMITS_UPDATE learning")
        try await wait("Learning's question was not answered") {
            learning.learningTask == nil && calls("turn/start") == turns + 1 && learnedEntries().last?["text"] as? String == "Reply from account a."
        }
        try check(lastStart()["model"] as? String == "fixture-mini" && learnedEntries().last?["model"] as? String == "fixture-mini" && calls("model/list") == lists,
                  "Learning: the saved choice is sent though the list could not be read, and the reply keeps the model that answered")
        let learningEarly = T.allowanceNearlyUsed(.chatGPT, percent: 93, resets: date(later + 604_800))
        try await wait("Learning did not show the early line") { await onPage("notice") == learningEarly }
        let banner = try? await learning.web.evaluateJavaScript("document.getElementById('noticeBanner').hidden") as? Bool
        try check(banner == false, "Learning: a window at 90% or more after a reply is told as a notice (an allowance update is merged without a read)")
        try await askScript("MODEL_QUESTION_AFTER_LEARNING")
        try check(ai.notice.stringValue == usualWords, "one showing covers every surface: Script AI does not repeat the line Learning showed")
        func failLearning(_ question: String, _ expected: String) async throws {
            turns = calls("turn/start")
            try await askOnPage(question)
            try await wait("Learning did not tell the failure: " + question) {
                let shown = await onPage("notice"); return learning.learningTask == nil && calls("turn/start") == turns + 1 && shown == expected
            }
        }
        try await failLearning("FAIL_RATE learning", "ChatGPT is busy. Try again in a moment.")
        let box = await onPage("question", "value")
        try check(box.isEmpty, "Learning: a busy service is told with nothing about the question box, which Learning does not refill")
        try write(["rateLimits": limits(window(100, 300, soon), window(100, 10080, later)), "modelList": "error"], "control.json")
        try await failLearning("FAIL_USAGE learning", "You have used up your ChatGPT allowance. ChatGPT reports that it resets on \(T.day(date(later))) at \(T.time(date(later))).")
        try check(true, "Learning: a used-up allowance is told with the later reset when both windows are full")

        // 9. AI Assist: the same sentences in its status line, the question back in its box, and the label on its replies.
        let workbook = v.newDocument(kind: "grid", title: "SYNTHETIC_WORKBOOK", url: v.root.appendingPathComponent("Grid/index.html"))
        try await wait("the workbook did not load") { (try? await workbook.web.evaluateJavaScript("!!window.statsDirectGrid")) as? Bool == true }
        _ = try await workbook.web.callAsyncJavaScript("""
        await statsDirectGrid.loadWorkbook({name:'SYNTHETIC_WORKBOOK',sheets:[{name:'Synthetic',rows:6,columns:2,headerRow:true,cells:[
          {col:0,row:0,text:'Before',kind:'text'},{col:1,row:0,text:'After',kind:'text'},
          ...[10,20,30].map((n,i)=>({col:0,row:i+1,text:String(n),kind:'number'})),
          ...[8,17,25].map((n,i)=>({col:1,row:i+1,text:String(n),kind:'number'}))]}]});return true;
        """, arguments: [:], in: nil, contentWorld: .page)
        v.openWorksheetAI(workbook)
        guard let pane = v.worksheetAI else { throw NSError(domain: "AIModel", code: 3, userInfo: [NSLocalizedDescriptionKey: "AI Assist did not open"]) }
        try await wait("AI Assist did not open on the workbook") { pane.visible && pane.workbookID == workbook.id && !v.chatGPTTutor.isCheckingAccount }
        guard let assistNotice: NSTextField = control("worksheet-ai-notice", in: pane.view) else {
            throw NSError(domain: "AIModel", code: 3, userInfo: [NSLocalizedDescriptionKey: "AI Assist's status line is missing"])
        }
        v.window.setContentSize(NSSize(width: 1200, height: 850)); v.window.contentView?.layoutSubtreeIfNeeded()
        func sharingOptions() { if pane.share.window == nil || pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil); pane.view.layoutSubtreeIfNeeded() } }
        sharingOptions()
        if pane.share.state == .on { pane.share.performClick(nil); pane.view.layoutSubtreeIfNeeded() }
        sharingOptions()
        if pane.questionOnly.state == .off { pane.questionOnly.performClick(nil) }
        try await wait("AI Assist did not offer Send for the question alone") { pane.sendButton.isEnabled }
        try write(["rateLimits": usual, "rateLimitsUpdate": limits(["usedPercent": 95, "resetsAt": soon + 18_000], ["usedPercent": 60, "resetsAt": later + 1_209_600])], "control.json")
        turns = calls("turn/start")
        pane.showNotice(""); pane.input.string = "FAIL_OVERLOAD assist"; pane.send()
        try await wait("AI Assist's question did not fail") { !pane.isBusy && calls("turn/start") == turns + 1 && !assistNotice.stringValue.isEmpty }
        try check(assistNotice.stringValue == "ChatGPT is busy. Try again in a moment. Your question is back in the question box."
                  && pane.input.string == "FAIL_OVERLOAD assist",
                  "AI Assist: a busy service is told in its status line, and the question is back in its box")
        turns = calls("turn/start")
        pane.input.string = "LIMITS_UPDATE assist"; pane.send()
        try await wait("AI Assist's question was not answered") {
            let text = await transcript(pane.transcript.web); return !pane.isBusy && calls("turn/start") == turns + 1 && text.contains("Reply from account a.")
        }
        let assistLabels = await labels(pane.transcript.web)
        try check(assistLabels.last == "StatsDirect AI · fixture-mini" && lastStart()["model"] as? String == "fixture-mini",
                  "AI Assist: the reply is labelled StatsDirect AI · and the model that answered")
        try check(assistNotice.stringValue == T.allowanceNearlyUsed(.chatGPT, percent: 95, resets: date(soon + 18_000)) && shown(assistNotice),
                  "AI Assist: a window at 90% or more after a reply is told in its status line")

        // 10. Another account connects while AI Options is open: the list and the allowance are read for it; the choice stays.
        try write(["rateLimits": limits(window(12, 300, soon), ["usedPercent": 3, "windowDurationMins": 43200])], "control.json")
        try await openOptions()
        try await wait("AI Options did not read the list again") { options.modelPopup.numberOfItems == 4 && options.modelPopup.titleOfSelectedItem == "Fixture Mini" }
        lists = calls("model/list"); reads = calls("account/rateLimits/read")
        try await signedInElsewhere("b")
        try await wait("AI Options did not read for the new account") {
            calls("model/list") == lists + 2 && calls("account/rateLimits/read") == reads + 1 && options.progress.isHidden
        }
        try await wait("AI Options did not show the new account's rows") { options.modelPopup.numberOfItems == 4 && shown(options.allowance) }
        try check(AIModelPreference.chosen?.id == "fixture-mini" && options.modelPopup.titleOfSelectedItem == "Fixture Mini"
                  && options.allowance.stringValue == "5-hour: 12% used, resets on \(T.day(date(soon))) at \(T.time(date(soon)))\nMonthly: 3% used",
                  "another account while AI Options is open: both are read for it, the choice stays, and a window with no reset time has none")
        options.window.performClose(nil)
        try write(["rateLimitsRead": "error", "modelList": "error"], "control.json")
        try await openOptions()
        try check(!shown(options.allowance) && options.message.isHidden && shown(options.modelPopup) && options.modelPopup.isEnabled
                  && titles() == ["ChatGPT's default", "Fixture Mini"] && options.modelPopup.indexOfSelectedItem == 1,
                  "failed refresh hides the old allowance, stops progress and leaves the saved choice usable")
        reads = calls("account/rateLimits/read")
        // No window reports a percentage: the Allowance row is hidden, with no error text.
        try write(["rateLimitsRead": "error"], "control.json")
        try await signedInElsewhere("a")
        try await wait("AI Options did not read for the account") {
            calls("account/rateLimits/read") == reads + 1 && options.modelPopup.numberOfItems == 4 && options.progress.isHidden
        }
        try check(!shown(options.allowance) && options.message.isHidden && shown(options.modelPopup),
                  "when the allowance cannot be read its row is hidden and no error is shown")
        // A failed check for a previously connected account must not present its old details, or launch the account reads.
        options.window.performClose(nil)
        lists = calls("model/list")
        try write(["accountRead": "offline"], "control.json")
        v.openAIOptions()
        try check(options.status.stringValue == connecting && !shown(options.modelPopup) && !shown(options.allowance)
                  && busy(connecting), "a previous account is rechecked before its choices can be shown again")
        try await wait("AI Options did not offer Retry") { options.status.stringValue == "Unable to connect" && options.progress.isHidden }
        try check(shown(options.primary) && options.primary.isEnabled && options.primary.title == "Retry" && options.message.isHidden
                  && !shown(options.modelPopup) && !shown(options.allowance) && calls("model/list") == lists,
                  "an unavailable connection offers Retry, with no progress or old account data")
        try write(["rateLimits": usual], "control.json")
        let retryGate = try hold("account/read")
        let previous = calls("account/read")
        options.primary.performClick(nil)
        try await wait("retry did not start") { calls("account/read") == previous + 1 }
        v.openAIOptions()
        try check(busy(connecting) && !options.primary.isEnabled, "Retry cannot launch another check while connecting")
        try manager.removeItem(at: retryGate)
        try await wait("Retry did not restore account, models and allowance") {
            options.status.stringValue == identity && shown(options.allowance) && options.progress.isHidden
        }
        try check(calls("account/read") == previous + 1 && calls("model/list") == lists + 2
                  && calls("account/login/start") == 0, "one Retry restores the account without starting a browser login")
        // Hold both responses until after Sign Out. They must not repopulate either row or affect the new account.
        options.window.performClose(nil)
        let lateModel = try hold("model/list"), lateAllowance = try hold("account/rateLimits/read")
        lists = calls("model/list"); reads = calls("account/rateLimits/read")
        v.openAIOptions()
        try await wait("AI Options did not offer Sign Out during model loading") {
            calls("model/list") == lists + 1 && calls("account/rateLimits/read") == reads + 1 && busy(both)
                && shown(options.secondary) && options.secondary.isEnabled
        }
        options.secondary.performClick(nil)
        try await wait("Sign Out did not finish while AI Options was reading") { v.chatGPTTutor.snapshot().state == .signedOut }
        try await wait("AI Options did not show signed out") { options.status.stringValue == "Not signed in" }
        try check(options.progress.isHidden && !shown(options.modelLoading) && !shown(options.allowance), "Sign Out retires both pending rows immediately")
        try write(["rateLimits": limits(window(23, 300, soon), [:])], "control.json")
        try await signedInElsewhere("b")
        try await wait("no fresh requests for the new account") {
            calls("model/list") == lists + 2 && calls("account/rateLimits/read") == reads + 2 && busy(both)
        }
        try manager.removeItem(at: lateModel)
        try manager.removeItem(at: lateAllowance)
        try await wait("the next account was blocked by the old read") {
            options.status.stringValue == "Connected to ChatGPT as researcher-b@example.invalid." && shown(options.allowance) && options.progress.isHidden
        }
        try check(calls("model/list") == lists + 3 && calls("account/rateLimits/read") == reads + 2
                  && options.allowance.stringValue.hasPrefix("5-hour: 23% used"),
                  "late replies cannot continue the old account's reads or overwrite the next account's allowance")
        options.secondary.performClick(nil)
        try await wait("second Sign Out did not finish") { options.status.stringValue == "Not signed in" }
        try check(!shown(options.modelPopup) && !shown(options.allowance) && !shown(options.modelNote) && AIModelPreference.chosen?.id == "fixture-mini"
                  && options.progress.isHidden,
                  "Sign Out at once after AI Options opens finishes; signed out, both rows go, and the choice, which is this user's, is kept")
        options.window.performClose(nil)

        // One label for everything on the assistant's side, as on Windows: StatsDirect AI, with the model for a reply that kept one.
        ai.transcript.render(["generation": "labels", "introduction": "", "messages": [
            ["id": "question", "role": "user", "text": "A question"],
            ["id": "older", "role": "assistant", "text": "A reply kept by an earlier version, with no model."],
            ["id": "own", "role": "assistant", "text": "A message StatsDirect wrote itself.", "local": true],
            ["id": "new", "role": "assistant", "text": "A new reply.", "model": "fixture-mini"]]])
        let expectedLabels = ["You", "StatsDirect AI", "StatsDirect AI", "StatsDirect AI · fixture-mini"]
        try await wait("the conversation did not show the labels") { await labels(ai.transcript.web) == expectedLabels }
        try check(true, "the panes label a question You and everything else StatsDirect AI, adding the model to a reply that kept one")
        AIModelPreference.chosen = nil
        v.chatGPTTutor.shutdown()
        try? manager.removeItem(at: base)
    }
}
