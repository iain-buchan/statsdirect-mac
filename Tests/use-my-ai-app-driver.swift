import Cocoa
import WebKit

/// Use my AI in the app, against Tests/mock-use-my-ai-server.py: synthetic accounts, and no real page opens (AI Options'
/// browser opener is recorded). Help › AI Options… and Settings… with no document; sign-in from AI Options; the words on
/// hover, focus and VoiceOver in Script AI and AI Assist, in a narrow window and in two panes at once; Switch Account… with a
/// draft and a sharing approval; another account during a reply; Learning's saved conversation across accounts and a restart;
/// a private workbook and the public Example after a change; and the policy.
/// Keyboard navigation (System Settings ▸ Keyboard) for this process only, as Tests/worksheet-ai-driver.swift simulates it: while it is
/// on, every enabled, shown button takes part in Tab, as with the setting on. The system setting is neither read nor changed.
enum SimulatedKeyboardNavigation {
    nonisolated(unsafe) static var on = false
    nonisolated(unsafe) static var hooked = false
    static func set(_ value: Bool) {
        if !hooked {
            hooked = true
            let selector = #selector(getter: NSView.needsPanelToBecomeKey)
            typealias Getter = @convention(c) (AnyObject, Selector) -> Bool
            let appKit = unsafeBitCast(class_getMethodImplementation(NSButton.self, selector), to: Getter.self)
            let answer: @convention(block) (AnyObject) -> Bool = { button in SimulatedKeyboardNavigation.on || appKit(button, selector) }
            let implementation = imp_implementationWithBlock(answer)
            if let own = class_getInstanceMethod(NSButton.self, selector), own != class_getInstanceMethod(NSControl.self, selector) {
                method_setImplementation(own, implementation)
            } else {
                class_addMethod(NSButton.self, selector, implementation, "B@:")
            }
        }
        on = value
    }
}

@main struct UseMyAIAppTests {
    @MainActor static func check(_ ok: Bool, _ message: String) throws {
        guard ok else { throw NSError(domain: "UseMyAI", code: 1, userInfo: [NSLocalizedDescriptionKey: message]) }
        print("PASS: " + message); fflush(stdout)
    }
    @MainActor static func wait(_ what: String, seconds: Double = 30, _ condition: () async throws -> Bool) async throws {
        let end = Date().addingTimeInterval(seconds)
        while Date() < end { if try await condition() { return }; try await Task.sleep(nanoseconds: 50_000_000) }
        throw NSError(domain: "UseMyAI", code: 2, userInfo: [NSLocalizedDescriptionKey: "Timed out: " + what])
    }
    @MainActor static func control<T: NSView>(_ id: String, in view: NSView) -> T? {
        if view.identifier?.rawValue == id, let match = view as? T { return match }
        for child in view.subviews { if let match: T = control(id, in: child) { return match } }
        return nil
    }
    @MainActor static func menuItem(_ title: String, in menu: NSMenu) -> NSMenuItem? {
        for item in menu.items {
            if item.title == title { return item }
            if let submenu = item.submenu, let match = menuItem(title, in: submenu) { return match }
        }
        return nil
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
                do { try await run(v); print("PASS: Use my AI app checks completed"); fflush(stdout) }
                catch {
                    UserDefaults.standard.set(false, forKey: "DisableOnlineTutor")
                    print("FAIL:", error.localizedDescription); fflush(stdout); exit(1)
                }
                v.closeApproved = true; app.terminate(nil)
            }
        }
        DispatchQueue.global().asyncAfter(deadline: .now() + 300) { print("FAIL: Use my AI app checks timed out"); fflush(stdout); exit(1) }
        app.run()
    }

    @MainActor static func run(_ v: Viewer) async throws {
        let manager = FileManager.default
        let root = URL(fileURLWithPath: manager.currentDirectoryPath)
        let base = root.appendingPathComponent(".build/use-my-ai-app-" + UUID().uuidString)
        let storage = base.appendingPathComponent("chatgpt-mock")
        try manager.createDirectory(at: storage, withIntermediateDirectories: true)
        v.learningStorageOverride = base.appendingPathComponent("Learning")
        v.chatGPTTutor.shutdown()
        v.chatGPTTutor = ChatGPTTutor(executable: root.appendingPathComponent("Tests/mock-use-my-ai-server.py"), storage: storage,
                                      resources: v.root.appendingPathComponent("Tutor"))
        v.chatGPTTutor.changed = { [weak v] in v?.connectionChanged() }
        var browser: [URL] = []
        v.aiOptions.openBrowser = { url in browser.append(url); return true }

        func requests() -> [[String: Any]] {
            let text = (try? String(contentsOf: storage.appendingPathComponent("requests.jsonl"), encoding: .utf8)) ?? ""
            return text.split(separator: "\n").compactMap { try? JSONSerialization.jsonObject(with: Data($0.utf8)) as? [String: Any] }
        }
        func calls(_ method: String) -> Int { requests().filter { $0["method"] as? String == method }.count }
        /// The conversation each question carried, as the provider received it.
        func sent() -> [[String]] {
            requests().filter { $0["method"] as? String == "turn/start" }.compactMap { request -> [String]? in
                guard let params = request["params"] as? [String: Any], let input = params["input"] as? [[String: Any]],
                      let text = input.first?["text"] as? String, let json = text.split(separator: "\n", maxSplits: 1).last,
                      let payload = (try? JSONSerialization.jsonObject(with: Data(json.utf8))) as? [String: Any],
                      let conversation = payload["conversation"] as? [[String: String]] else { return nil }
                return conversation.map { $0["text"] ?? "" }
            }
        }
        func write(_ value: [String: Any], _ name: String) throws {
            try JSONSerialization.data(withJSONObject: value).write(to: storage.appendingPathComponent(name))
        }
        /// Another account signs in on this computer (the provider's own sign-in), and StatsDirect looks again.
        func signedInElsewhere(_ name: String) async throws {
            try write(["account": name], "auth.json")
            try await v.chatGPTTutor.refreshAccount()
        }
        let a = "researcher-a@example.invalid (Example Lab)", a2 = "researcher-a@example.invalid (Example Personal)"
        let b = "researcher-b@example.invalid"

        // 1. The menus open AI Options with no document: signed out, nothing downloaded, no browser.
        guard let menu = NSApp.mainMenu, let options = menuItem("AI Options…", in: menu), let settings = menuItem("Settings…", in: menu),
              let appMenu = menu.items.first?.submenu, let optionsAction = options.action, let settingsAction = settings.action else {
            throw NSError(domain: "UseMyAI", code: 3, userInfo: [NSLocalizedDescriptionKey: "AI Options… or Settings… is missing from the menus"])
        }
        try check(appMenu.items.contains(settings) && settings.keyEquivalent == "," && settings.keyEquivalentModifierMask == .command
                  && options.menu?.items.contains { $0.title == "Learning Options…" } == true,
                  "StatsDirect › Settings… (⌘,) and Help › AI Options…, beside Learning Options…, are in the menus")
        try check(!v.documents.contains { $0.kind == "learn" }, "no Learning window is open")
        for (index, (item, action)) in [(options, optionsAction), (settings, settingsAction)].enumerated() {
            NSApp.sendAction(action, to: item.target, from: item)
            try await wait("AI Options did not open from " + item.title) {
                v.aiOptions.window.isVisible && calls("account/read") > index && !v.chatGPTTutor.isCheckingAccount
            }
            try check(v.aiOptions.status.stringValue == "Not signed in" && v.aiOptions.primary.title == "Sign in to ChatGPT…"
                      && browser.isEmpty && calls("account/login/start") == 0,
                      item.title + " opens AI Options without a document: signed out, Sign in to ChatGPT…, and no browser")
            v.aiOptions.window.performClose(nil)
        }
        try check(v.aiOptions.paragraphs.map(\.stringValue) == [
            "Sign in with your own account in your browser. No API key is needed. StatsDirect AI uses the Codex allowance on your ChatGPT plan, including Free. Usage limits and workspace settings still apply. Lessons, practice, local analysis, R and help are available without signing in.",
            "Signing in shares none of your StatsDirect work. To see which provider and account will receive your question, hover over Send or move keyboard focus to it. Send shares your question and usually recent messages from the same conversation. Learning also includes relevant learning options and course excerpts. You choose and confirm which documents to share. Worksheet AI automatically shares the unchanged public Example workbook, but asks before it first reads a report. After you switch providers or accounts, confirm sharing again. Leave out information that could identify anyone.",
            "Your conversations and learning record stay on this computer when you switch provider or account or sign out. They are not sent to another account."],
                  "AI Options gives the three paragraphs agreed with Windows, word for word and in Windows' order")
        let providerLabel: NSTextField? = control("ai-options-provider-label", in: v.aiOptions.window.contentView ?? NSView())
        try check(providerLabel?.stringValue == "AI provider:" && v.aiOptions.providerPopup.titleOfSelectedItem == "ChatGPT, from OpenAI",
                  "AI Options names the provider and its company as Windows does: AI provider: ChatGPT, from OpenAI")

        // 2. Sign in from AI Options: the sign-in page opens once, and finishing sign-in sends nothing.
        NSApp.sendAction(optionsAction, to: options.target, from: options)
        try await wait("AI Options did not reopen") {
            v.aiOptions.window.isVisible && v.aiOptions.primary.title == "Sign in to ChatGPT…" && v.aiOptions.primary.isEnabled
        }
        v.aiOptions.primary.performClick(nil)
        try await wait("sign-in did not finish") { v.chatGPTTutor.account != nil && !v.openingTutorConnection }
        try check(browser.count == 1 && browser.first?.host == "auth.openai.com" && calls("turn/start") == 0 && calls("thread/start") == 0,
                  "Sign in to ChatGPT… opens the sign-in page once, and finishing sign-in sends nothing")
        try await wait("AI Options did not show the account") { v.aiOptions.status.stringValue == "Connected to ChatGPT as \(a)." }
        try check(v.aiOptions.primary.title == "Switch Account…" && v.aiOptions.secondary.title == "Sign Out"
                  && v.aiOptions.status.accessibilityValue() == v.aiOptions.status.stringValue,
                  "AI Options shows the account and its workspace, to VoiceOver too, with Switch Account… and Sign Out")
        v.aiOptions.window.performClose(nil)

        // 3. Learning (host contract 2): the page names the account each question is for and keeps that account with each
        //    message, and only what was said with the connected account since the last change goes with a question.
        v.openLearning()
        guard let learning = v.documents.first(where: { $0.kind == "learn" }) else {
            throw NSError(domain: "UseMyAI", code: 3, userInfo: [NSLocalizedDescriptionKey: "Learning did not open"])
        }
        try await wait("Learning did not load") { learning.learningRendererReady }
        learning.learningSourceID = "__none__"   // lessons only: the open documents are not part of this check
        func has(_ texts: [String], _ marker: String) -> Bool { texts.contains { $0.contains(marker) } }
        func learnedEntries() -> [[String: Any]] { learning.learningState?["conversation"] as? [[String: Any]] ?? [] }
        func learned(_ marker: String) -> [String: Any]? { learnedEntries().last { ($0["text"] as? String)?.contains(marker) == true } }
        func onPage(_ id: String, _ property: String = "textContent") async -> String {
            (try? await learning.web.evaluateJavaScript("document.getElementById('\(id)')?.\(property) ?? ''")) as? String ?? ""
        }
        func askOnPage(_ question: String) async throws {
            _ = try await v.learningJavaScript(learning, "({ok:(document.getElementById('question').value='\(question)',document.getElementById('send').click(),true)})")
        }
        func answered(_ question: String, by account: String) async throws -> [String] {
            let count = sent().count
            try await askOnPage(question)
            try await wait("Learning's question was not answered: " + question) {
                learning.learningTask == nil && sent().count == count + 1
                    && learnedEntries().last?["text"] as? String == "Reply from account \(account)." && learned(question) != nil
            }
            return sent().last ?? []
        }
        /// A question with Tutor context on lessons only, whoever the account is: what went with it.
        func answeredLessonsOnly(_ question: String) async throws -> [String] {
            learning.learningSourceID = "__none__"; v.refreshLearningWorkspace(learning)
            let count = sent().count
            try await askOnPage(question)
            try await wait("Learning's question was not answered: " + question) {
                learning.learningTask == nil && sent().count == count + 1 && learned(question) != nil
                    && learnedEntries().last?["role"] as? String == "assistant"
            }
            return sent().last ?? []
        }
        let learningRecipientA = v.chatGPTTutor.recipient
        let toA = try await answered("LEARNING_FIRST_TO_A", by: "a")
        try check(has(toA, "LEARNING_FIRST_TO_A") && learningRecipientA != nil
                  && learned("LEARNING_FIRST_TO_A")?["recipient"] as? String == learningRecipientA
                  && learned("Reply from account a.")?["recipient"] as? String == learningRecipientA,
                  "Learning sends a question to the account it shows, and keeps that account with the question and the reply")
        try await signedInElsewhere("b")
        let learningLineB = "Messages above stay on this computer. They are not sent to ChatGPT as \(b)."
        try await wait("Learning did not draw the line for account b") { await onPage("earlierMessages") == learningLineB }
        let toB = try await answered("LEARNING_QUESTION_TO_B", by: "b")
        try check(has(toB, "LEARNING_QUESTION_TO_B") && !has(toB, "LEARNING_FIRST_TO_A") && !has(toB, "account a."),
                  "after another account signs in, Learning sends it none of the earlier conversation")

        // The page still shows an account that is no longer connected: nothing is sent and the question goes back to its box.
        v.learningScript(learning, "settings", ["state": "connected", "provider": ["id": "chatgpt", "name": "ChatGPT"],
                                                "account": ["display": "researcher-stale@example.invalid", "workspace": NSNull()],
                                                "recipient": "chatgpt:" + String(repeating: "0", count: 64), "label": "Connected to ChatGPT"])
        let staleCount = sent().count
        try await askOnPage("LEARNING_FOR_A_STALE_ACCOUNT")
        let notSent = "ChatGPT is now connected as \(b). Your question was not sent and is back in the question box."
            + " Earlier messages stay on this computer and are not sent. Check the account, then choose Send."
        try await wait("Learning did not hold back a question for an account no longer connected") {
            let notice = await onPage("notice"), box = await onPage("question", "value")
            return notice == notSent && box.contains("LEARNING_FOR_A_STALE_ACCOUNT") && learned("LEARNING_FOR_A_STALE_ACCOUNT") == nil
        }
        let staleLine = await onPage("earlierMessages")
        try check(sent().count == staleCount && staleLine == learningLineB,
                  "a question for an account no longer connected is not sent, waits in its box, and the page shows the account connected now")

        // Another account signs in during Learning's reply: the reply stops, the question and the partial reply stay, and the
        // question waits in its box for the account now connected.
        let switchCount = sent().count
        try await askOnPage("SWITCH_DURING_REPLY a")
        let stoppedForA = "ChatGPT is now connected as \(a), so the reply was stopped. Your question is back in the question box."
            + " Earlier messages stay on this computer and are not sent. Check the account, then choose Send."
        try await wait("Learning's reply did not stop when another account signed in") {
            let notice = await onPage("notice"); return notice == stoppedForA && learning.learningTask == nil
        }
        try await Task.sleep(nanoseconds: 900_000_000)   // the late part, were it shown, has arrived by now
        let switchBox = await onPage("question", "value")
        try check(sent().count == switchCount + 1 && switchBox.contains("SWITCH_DURING_REPLY a") && learned("SWITCH_DURING_REPLY a") != nil
                  && (learned("EARLY_PART")?["text"] as? String)?.contains("Reply stopped before completion") == true && learned("LATE_PART") == nil,
                  "a change of account during a reply stops it, keeps the question and the partial reply, and puts the question back in its box")
        let toAAgain = try await answered("LEARNING_AGAIN_TO_A", by: "a")
        try check(has(toAAgain, "LEARNING_AGAIN_TO_A") && !has(toAAgain, "LEARNING_FIRST_TO_A") && !has(toAAgain, "_TO_B")
                  && !has(toAAgain, "account b.") && !has(toAAgain, "EARLY_PART") && !has(toAAgain, "SWITCH_DURING_REPLY"),
                  "the account now connected receives nothing said before the change, the stopped reply included")

        // Signing out during Learning's reply (Claude's retest, 12 December 2026): the reply stops in the words for an account no longer
        // connected, not those for the same account signing in again; the question goes back in its box and the partial reply stays.
        func pageText() async -> String { (try? await learning.web.evaluateJavaScript("document.body.innerText")) as? String ?? "" }
        let signOutCount = sent().count
        try await askOnPage("HOLD_REPLY learning")
        try await wait("Learning's held reply did not begin") {
            guard sent().count == signOutCount + 1 else { return false }; return (await pageText()).contains("EARLY_PART")
        }
        v.openAIOptions()
        try await wait("AI Options did not offer Sign Out during Learning's reply") {
            v.aiOptions.window.isVisible && v.aiOptions.secondary.title == "Sign Out" && !v.aiOptions.secondary.isHidden && v.aiOptions.secondary.isEnabled
        }
        v.aiOptions.secondary.performClick(nil)
        try await wait("Sign Out during Learning's reply did not finish") { v.chatGPTTutor.snapshot().state == .signedOut && learning.learningTask == nil }
        v.aiOptions.window.performClose(nil)
        try await Task.sleep(nanoseconds: 900_000_000)   // the late part, were it shown, has arrived by now
        let signOutNotice = await onPage("notice"), signOutBox = await onPage("question", "value")
        try check(signOutNotice == "ChatGPT is no longer connected, so the reply was stopped. Your question is back in the question box."
                  && signOutBox.contains("HOLD_REPLY learning")
                  && (learned("EARLY_PART")?["text"] as? String)?.contains("Reply stopped before completion") == true && learned("LATE_PART") == nil,
                  "signing out during Learning's reply stops it in the words for an account no longer connected, keeps the partial reply and "
                  + "puts the question back in its box" + (signOutNotice.isEmpty ? "" : " (the page says: " + signOutNotice + ")"))
        try await signedInElsewhere("a")
        try await wait("the same account did not connect again after Learning's Sign Out") { v.chatGPTTutor.snapshot().state == .connected }
        _ = try await v.learningJavaScript(learning, "({ok:(document.getElementById('question').value='',true)})")

        // 4. Script AI: the account on hover, focus and VoiceOver, also in a narrow window.
        let script = v.makeRScript(script: "x <- c(1, 2, 3)", saved: true)
        let ai = v.scriptAI
        ai.open(script)
        try await wait("Script AI did not open") { ai.visible && ai.view.window != nil && !v.chatGPTTutor.isCheckingAccount }
        func scriptWords(_ who: String) -> Bool {
            guard ai.connection.title == "ChatGPT", ai.connection.toolTip == "Connected to ChatGPT as \(who)." else { return false }
            guard ai.connection.accessibilityHelp() == ai.connection.toolTip else { return false }
            return ai.sendButton.toolTip == "Send to ChatGPT as \(who). (⌘Return)" && ai.sendButton.accessibilityHelp() == "Send to ChatGPT as \(who)."
        }
        func fits(_ button: NSButton) -> Bool {
            !button.isHiddenOrHasHiddenAncestor && button.frame.width + 0.5 >= button.intrinsicContentSize.width
        }
        try check(scriptWords(a), "Script AI: the provider's name beside Send; hover, focus and VoiceOver name the account and workspace")
        v.window.setContentSize(NSSize(width: 860, height: 640)); v.window.contentView?.layoutSubtreeIfNeeded()
        try check(scriptWords(a) && fits(ai.connection), "in a narrow window Script AI keeps the provider's name whole and the same words")
        // Keyboard focus on Send, or on the control that opens AI Options, shows the hover words in a note, as on Windows: inside
        // the window at its smallest, never taking focus, and hidden from VoiceOver, which reads the button's help. None shows while
        // the keyboard is in the question box. With Full Keyboard Access off for this account AppKit will not move focus to a button,
        // so the button's own focus change is then driven directly.
        func keyboardFocus(_ button: AIFocusNoteButton) { if !v.window.makeFirstResponder(button) { _ = button.becomeFirstResponder() } }
        func keyboardLeaves(_ button: AIFocusNoteButton, to view: NSView) {
            if v.window.firstResponder !== button { _ = button.resignFirstResponder() }
            v.window.makeFirstResponder(view)
        }
        func focusNoteShown(_ button: AIFocusNoteButton) -> Bool {
            guard let note = button.shownFocusNote, let content = v.window.contentView, let label = note.subviews.first as? NSTextField else { return false }
            // The button itself is in view, whole, and the note sits beside it, not over it (Claude's retest, 12 December 2026:
            // at 850 × 520 Script AI's Send was scrolled out of sight while its note showed).
            let shown = button.visibleRect, place = button.convert(button.bounds, to: content)
            return label.stringValue == button.toolTip && content.bounds.insetBy(dx: -0.5, dy: -0.5).contains(note.frame)
                && !note.isAccessibilityElement() && !label.isAccessibilityElement() && !note.acceptsFirstResponder && !note.canBecomeKeyView
                && shown.height >= button.bounds.height - 0.5 && shown.width >= button.bounds.width - 0.5
                && !note.frame.insetBy(dx: 0.5, dy: 0.5).intersects(place)
        }
        /// A Tab key press as it reaches the app from the keyboard: through the window and its first responder.
        func pressTab(_ modifiers: NSEvent.ModifierFlags = []) async {
            let characters = modifiers.contains(.shift) ? "\u{19}" : "\t"
            for type in [NSEvent.EventType.keyDown, .keyUp] {
                if let event = NSEvent.keyEvent(with: type, location: .zero, modifierFlags: modifiers,
                                                timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: v.window.windowNumber,
                                                context: nil, characters: characters, charactersIgnoringModifiers: characters,
                                                isARepeat: false, keyCode: 48) { NSApp.postEvent(event, atStart: false) }
            }
            // Until the app has taken every event posted before this one.
            var taken = false
            let monitor = NSEvent.addLocalMonitorForEvents(matching: .applicationDefined) { event in
                guard event.data1 == 0x5AB else { return event }
                taken = true; return nil
            }
            defer { if let monitor { NSEvent.removeMonitor(monitor) } }
            if let end = NSEvent.otherEvent(with: .applicationDefined, location: .zero, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                            windowNumber: 0, context: nil, subtype: 0, data1: 0x5AB, data2: 0) { NSApp.postEvent(end, atStart: false) }
            try? await wait("the app did not take the Tab key press") { taken }
            try? await Task.sleep(nanoseconds: 100_000_000)
        }
        func focusNotes(_ what: String, _ buttons: [(AIFocusNoteButton, String)], input: NSView) async throws {
            // Tab and Shift-Tab leave the question box instead of typing into it, as in Learning and on Windows; with Full Keyboard
            // Access on, Tab goes on to a control. Option-Tab still types a tab.
            if let box = input as? NSTextView {
                v.window.makeKeyAndOrderFront(nil)
                try await wait("the main window did not take the keyboard") { v.window.isKeyWindow }
                for (name, modifiers) in [("Tab", NSEvent.ModifierFlags()), ("Shift-Tab", .shift)] {
                    v.window.makeFirstResponder(box); box.string = "TAB_CHECK"
                    await pressTab(modifiers)
                    try check(box.string == "TAB_CHECK" && (!NSApp.isFullKeyboardAccessEnabled || v.window.firstResponder !== box),
                              "\(what): \(name) in the question box moves the keyboard on instead of typing into it")
                }
                v.window.makeFirstResponder(box); box.string = "TAB_CHECK"
                await pressTab(.option)
                let typed = box.string == "TAB_CHECK\t" && v.window.firstResponder === box
                if !typed { print("INFO: after Option-Tab the box holds \(box.string.debugDescription), key window \(v.window.isKeyWindow), focus \(String(describing: v.window.firstResponder))") }
                try check(typed, "\(what): Option-Tab still types a tab in the question box")
                box.string = ""
                // With Keyboard navigation on, Tab or Shift-Tab from the question box reaches each control whose note names the account
                // (Claude's retest, 12 December 2026: in Script AI nothing linked the pane's controls into the window's Tab order).
                SimulatedKeyboardNavigation.set(true)
                defer { SimulatedKeyboardNavigation.set(false); v.window.makeFirstResponder(box) }
                for (button, name) in buttons {
                    for back in [false, true] where v.window.firstResponder !== button {
                        v.window.makeFirstResponder(box)
                        for _ in 0..<12 where v.window.firstResponder !== button { await pressTab(back ? .shift : []) }
                    }
                    try check(v.window.firstResponder === button && box.string.isEmpty && focusNoteShown(button),
                              "\(what): with Keyboard navigation on, Tab or Shift-Tab from the question box reaches \(name), and its note shows")
                }
            }
            for size in [v.window.minSize, NSSize(width: 1200, height: 850)] {
                v.window.setFrame(NSRect(origin: v.window.frame.origin, size: size), display: true)
                v.window.contentView?.layoutSubtreeIfNeeded()
                v.window.makeKeyAndOrderFront(nil)
                try await wait("the main window did not take the keyboard") { v.window.isKeyWindow }
                v.window.makeFirstResponder(input)
                try check(buttons.allSatisfy { $0.0.shownFocusNote == nil }, what + ": no note while the keyboard is in the question box")
                for (button, name) in buttons {
                    keyboardFocus(button)
                    try check(focusNoteShown(button), "\(what) at \(Int(size.width)) × \(Int(size.height)): keyboard focus on \(name) brings it into view and shows its hover words in a note beside it, inside the window, not read twice by VoiceOver")
                    // Where the controls scroll, the note goes while the button is out of sight and comes back with it.
                    if let scroll = button.enclosingScrollView {
                        scroll.contentView.scroll(to: .zero); scroll.reflectScrolledClipView(scroll.contentView)
                        if button.visibleRect.isEmpty {
                            try check(button.shownFocusNote == nil, "\(what) at \(Int(size.width)) × \(Int(size.height)): the note goes while \(name) is scrolled out of sight")
                            button.scrollToVisible(button.bounds)
                            try check(focusNoteShown(button), "\(what) at \(Int(size.width)) × \(Int(size.height)): the note comes back with \(name)")
                        }
                    }
                    keyboardLeaves(button, to: input)
                    try check(button.shownFocusNote == nil, "\(what): the note goes when the keyboard leaves \(name)")
                }
            }
        }
        try await focusNotes("Script AI", [(ai.sendButton, "Send"), (ai.connection, "the control that opens AI Options")], input: ai.input)
        v.window.setContentSize(NSSize(width: 1200, height: 850)); v.window.contentView?.layoutSubtreeIfNeeded()
        ai.input.string = "SCRIPT_QUESTION_TO_A"; ai.send()
        try await wait("Script AI's question was not answered") {
            let shown = await transcript(ai.transcript.web); return !ai.isBusy && shown.contains("Reply from account a.")
        }

        // Windows' sharing words name ChatGPT. At every window size, the minimum included, each sharing control keeps its whole
        // height inside the pane: the nested workbook check box and its picker stay operable (Codex QA, 12 December 2026).
        func whole(_ box: NSView) -> Bool {
            guard !box.isHiddenOrHasHiddenAncestor, box.frame.width > 0 else { return false }
            let needed: CGFloat
            if let button = box as? NSButton, !(box is NSPopUpButton), let cell = button.cell {
                needed = cell.cellSize(forBounds: NSRect(x: 0, y: 0, width: box.frame.width, height: 10_000)).height
            } else { needed = box.intrinsicContentSize.height }
            return box.frame.height + 1 >= needed && box.convert(box.bounds, to: ai.view).maxX <= ai.view.bounds.maxX + 0.5
        }
        /// As Codex checked: the document chosen for sharing, so the confirmation shows unconfirmed; each control scrolled into
        /// view twice after layout. A short window may scroll the controls but never squeeze one: each is protected outright.
        func sharingWhole(_ what: String, _ title: String) throws {
            let controls: [NSButton] = [ai.shareScript, ai.shareWorkbook, ai.workbookPicker, ai.acknowledgement, ai.sendButton, ai.stopButton]
            try check(controls.allSatisfy { $0.contentCompressionResistancePriority(for: .vertical) == .required },
                      "\(what): every sharing control and Send, nested rows included, resists a short window outright")
            for size in [v.window.minSize, NSSize(width: 860, height: 640), NSSize(width: 1200, height: 850)] {
                v.window.setFrame(NSRect(origin: v.window.frame.origin, size: size), display: true)
                if ai.shareScript.isHiddenOrHasHiddenAncestor { ai.contextButton.performClick(nil) }
                for _ in 0..<2 {
                    v.window.contentView?.layoutSubtreeIfNeeded()
                    for control in controls { control.scrollToVisible(control.bounds) }
                }
                let shown = controls.map { whole($0) }
                try check(ai.shareScript.title == title && ai.acknowledgement.state == .off && !shown.contains(false),
                          "\(what) in a \(Int(size.width)) × \(Int(size.height)) window: Windows' sharing words and every sharing control are shown whole and can be clicked (\(shown))")
            }
        }
        // 5. Switch Account… with a draft and a sharing approval: a2 has the same email in another workspace.
        ai.shareScript.performClick(nil)
        try sharingWhole("Script AI", ScriptAIPane.shareScriptTitle)
        ai.acknowledgement.performClick(nil)
        try check(v.aiSharing.accepted, "the script is approved for sharing with the first account")
        ai.input.string = "DRAFT_KEPT_ACROSS_THE_SWITCH"
        try write(["loginAs": "a2"], "control.json")
        ai.connection.performClick(nil)
        try await wait("the provider's name did not open AI Options") {
            v.aiOptions.window.isVisible && v.aiOptions.primary.title == "Switch Account…" && v.aiOptions.primary.isEnabled
        }
        v.aiOptions.primary.performClick(nil)
        try await wait("Switch Account… did not ask first") { v.aiOptions.window.attachedSheet != nil }
        if let sheet = v.aiOptions.window.attachedSheet { v.aiOptions.window.endSheet(sheet, returnCode: .alertFirstButtonReturn) }
        try await wait("the switch did not finish") {
            v.chatGPTTutor.snapshot().workspace == "Example Personal" && !v.openingTutorConnection
        }
        v.aiOptions.window.performClose(nil)
        let lineA2 = "Messages above stay on this computer. They are not sent to ChatGPT as \(a2)."
        try await wait("the line did not appear in Script AI") { (await transcript(ai.transcript.web)).contains(lineA2) }
        try check(ai.input.string == "DRAFT_KEPT_ACROSS_THE_SWITCH" && !v.aiSharing.accepted && scriptWords(a2) && browser.count == 2,
                  "Switch Account… keeps the draft, withdraws the sharing approval, names the new workspace and opened sign-in once more")
        if ai.shareScript.state == .on { ai.shareScript.performClick(nil) }
        var before = sent().count
        ai.send()
        try await wait("the question to a2 was not answered") {
            let shown = await transcript(ai.transcript.web); return !ai.isBusy && sent().count == before + 1 && shown.contains("Reply from account a2.")
        }
        try check(sent().last == ["DRAFT_KEPT_ACROSS_THE_SWITCH"], "the same email in another workspace receives only the new question")

        // 6. Another account signs in during a reply.
        ai.input.string = "SWITCH_DURING_REPLY b"; ai.send()
        let stopped = "ChatGPT is now connected as \(b), so the reply was stopped. Your question is back in the question box."
            + " Earlier messages stay on this computer and are not sent. Check the account, then choose Send."
        try await wait("the reply did not stop when another account signed in") { !ai.isBusy && ai.notice.stringValue == stopped }
        try await Task.sleep(nanoseconds: 900_000_000)
        let shown = await transcript(ai.transcript.web)
        let lineB = "Messages above stay on this computer. They are not sent to ChatGPT as \(b)."
        // Every line is drawn from the account connected now, so the earlier line reads the same: the newest is last.
        let early = shown.range(of: "EARLY_PART")?.lowerBound, line = shown.range(of: lineB, options: .backwards)?.lowerBound
        try check(ai.input.string == "SWITCH_DURING_REPLY b", "a change of account during a reply stops it and puts the question back")
        try check(!shown.contains("LATE_PART"), "nothing that arrives late for the earlier account is shown")
        try check(early != nil && line != nil && early! < line! && shown.components(separatedBy: lineB).count == 3,
                  "the partial reply stays above the new line, and both lines name the account connected now")
        ai.input.string = "SCRIPT_QUESTION_TO_B"; before = sent().count; ai.send()
        try await wait("the question to b was not answered") {
            let shown = await transcript(ai.transcript.web); return !ai.isBusy && sent().count == before + 1 && shown.contains("Reply from account b.")
        }
        try check(sent().last == ["SCRIPT_QUESTION_TO_B"], "the next account receives none of the earlier conversation, the stopped reply included")

        // 7. AI Assist on a private workbook, beside Script AI, and the public Example.
        let workbook = v.newDocument(kind: "grid", title: "PRIVATE_WORKBOOK", url: v.root.appendingPathComponent("Grid/index.html"))
        try await wait("the workbook did not load") { (try? await workbook.web.evaluateJavaScript("!!window.statsDirectGrid")) as? Bool == true }
        _ = try await workbook.web.callAsyncJavaScript("""
        await statsDirectGrid.loadWorkbook({name:'PRIVATE_WORKBOOK',sheets:[{name:'Synthetic',rows:6,columns:2,headerRow:true,cells:[
          {col:0,row:0,text:'Before',kind:'text'},{col:1,row:0,text:'After',kind:'text'},
          ...[10,20,30].map((n,i)=>({col:0,row:i+1,text:String(n),kind:'number'})),
          ...[8,17,25].map((n,i)=>({col:1,row:i+1,text:String(n),kind:'number'}))]}]});return true;
        """, arguments: [:], in: nil, contentWorld: .page)
        // ⌘W while AI Options has the keyboard closes AI Options and nothing behind it (Codex QA, 12 December 2026: it closed
        // the workbook, or AI Assist, instead). Checked here beside the workbook, and below with AI Assist open and focused.
        func commandWClosesOnlyAIOptions(_ setting: String) async throws {
            let documents = v.documents.map { ObjectIdentifier($0) }
            let scriptShown = ai.visible, assistShown = v.worksheetAI?.visible == true
            v.openAIOptions()
            try await wait("AI Options did not take the keyboard " + setting) {
                NSApp.keyWindow === v.aiOptions.window && !v.chatGPTTutor.isCheckingAccount
            }
            guard let commandW = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: .command,
                                                  timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: v.aiOptions.window.windowNumber,
                                                  context: nil, characters: "w", charactersIgnoringModifiers: "w", isARepeat: false, keyCode: 13) else {
                throw NSError(domain: "UseMyAI", code: 3, userInfo: [NSLocalizedDescriptionKey: "⌘W could not be made"])
            }
            _ = NSApp.mainMenu?.performKeyEquivalent(with: commandW)
            try await wait("⌘W did not close AI Options " + setting) { !v.aiOptions.window.isVisible }
            try check(v.documents.map { ObjectIdentifier($0) } == documents && ai.visible == scriptShown
                      && (v.worksheetAI?.visible == true) == assistShown,
                      "⌘W in AI Options closes only AI Options " + setting + ": the documents and panes behind it stay")
        }
        try await commandWClosesOnlyAIOptions("beside the workbook")
        v.openWorksheetAI(workbook)
        guard let pane = v.worksheetAI else { throw NSError(domain: "UseMyAI", code: 3, userInfo: [NSLocalizedDescriptionKey: "AI Assist did not open"]) }
        try await wait("AI Assist did not open on the workbook") { pane.visible && pane.workbookID == workbook.id && !v.chatGPTTutor.isCheckingAccount }
        guard let connection: NSButton = control("worksheet-ai-connection", in: pane.view) else {
            throw NSError(domain: "UseMyAI", code: 3, userInfo: [NSLocalizedDescriptionKey: "AI Assist's provider control is missing"])
        }
        v.window.makeFirstResponder(pane.input)
        try check(pane.isFocused, "AI Assist has the keyboard in the main window before AI Options opens")
        try await commandWClosesOnlyAIOptions("with AI Assist open and focused")
        guard let assistConnection = connection as? AIFocusNoteButton else {
            throw NSError(domain: "UseMyAI", code: 3, userInfo: [NSLocalizedDescriptionKey: "AI Assist's connection control shows no focus note"])
        }
        try await focusNotes("AI Assist", [(pane.sendButton, "Send"), (assistConnection, "the control that opens AI Options")], input: pane.input)
        func assistWords(_ who: String?) -> Bool {
            let connected = who.map { "Connected to ChatGPT as \($0)." } ?? "Connected to ChatGPT. Account details unavailable."
            let send = who.map { "Send to ChatGPT as \($0)." } ?? "Send to ChatGPT. Account details unavailable."
            guard connection.title == "ChatGPT", connection.toolTip == connected, connection.accessibilityHelp() == connected else { return false }
            return pane.sendButton.toolTip == send && pane.sendButton.accessibilityHelp() == send && !pane.sendButton.isHidden
        }
        try check(assistWords(b) && scriptWords(b), "AI Assist and Script AI at once name the same account; without a workspace name there are no brackets")
        v.window.setContentSize(NSSize(width: 860, height: 640)); v.window.contentView?.layoutSubtreeIfNeeded()
        try check(assistWords(b) && fits(connection) && fits(pane.sendButton), "in a narrow window AI Assist keeps the provider's name and Send whole")
        v.window.setContentSize(NSSize(width: 1200, height: 850)); v.window.contentView?.layoutSubtreeIfNeeded()
        func openSharing() {
            pane.view.layoutSubtreeIfNeeded()
            if pane.share.window == nil || pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil); pane.view.layoutSubtreeIfNeeded() }
        }
        openSharing()
        if pane.share.state == .off { pane.share.performClick(nil) }
        if pane.confirm.state == .off { pane.confirm.performClick(nil) }
        try check(pane.share.state == .on && pane.confirm.state == .on, "the private workbook is shared and approved for the current account")
        pane.input.string = "WORKSHEET_QUESTION_TO_B"; before = sent().count; pane.send()
        try await wait("AI Assist's question was not answered") {
            let shown = await transcript(pane.transcript.web); return !pane.isBusy && sent().count == before + 1 && shown.contains("Reply from account b.")
        }
        let assistDraft = "ASSIST_DRAFT_KEPT"
        pane.input.string = assistDraft
        try await signedInElsewhere("anonymous")
        let lineNone = "Messages above stay on this computer. They are not sent to ChatGPT."
        try await wait("the line did not appear in AI Assist") { (await transcript(pane.transcript.web)).contains(lineNone) }
        try check(pane.confirm.state == .off && pane.input.string == assistDraft && assistWords(nil)
                  && ai.sendButton.accessibilityHelp() == "Send to ChatGPT. Account details unavailable.",
                  "another account: the private workbook needs approval again, the draft stays, and both panes say account details are unavailable")
        openSharing()
        if pane.share.state == .on { pane.share.performClick(nil) }
        pane.input.string = "WORKSHEET_QUESTION_UNIDENTIFIED"; before = sent().count; pane.send()
        try await wait("AI Assist's question to the unidentified account was not answered") {
            let shown = await transcript(pane.transcript.web); return !pane.isBusy && sent().count == before + 1 && shown.contains("Reply from account anonymous.")
        }
        let unidentified = sent().last ?? []
        try check(has(unidentified, "WORKSHEET_QUESTION_UNIDENTIFIED") && !has(unidentified, "_TO_B") && !has(unidentified, "account b."),
                  "AI Assist sends the next account none of the earlier conversation")

        let oldIDs = Set(v.documents.map(\.id))
        v.openExampleWorkbook()
        try await wait("AI Assist did not follow the public Example") {
            guard let doc = v.active, doc.workbookName == "test.xlsx", !oldIDs.contains(doc.id), doc.pendingWorkbook == nil,
                  doc.aiWorksheet?.hasData == true else { return false }
            return pane.workbookID == doc.id && pane.share.state == .on && pane.confirm.state == .on
        }
        pane.input.string = "EXAMPLE_QUESTION"; before = sent().count; pane.send()
        try await wait("the Example question was not answered") { !pane.isBusy && sent().count == before + 1 }
        try await signedInElsewhere("a")
        try await wait("the line did not appear in the Example's conversation") {
            (await transcript(pane.transcript.web)).contains("Messages above stay on this computer. They are not sent to ChatGPT as \(a).")
        }
        try check(pane.share.state == .off && pane.confirm.state == .off && v.active?.isDistributedExample == true
                  && pane.sharingButton.title != WorksheetAIPane.publicExampleSharingTitle,
                  "another account ends the public Example's automatic sharing, as New conversation does")
        // As on Windows (12 December 2026): it does not start again there by itself, and the user confirms it like any workbook.
        openSharing()
        if pane.share.state == .off { pane.share.performClick(nil) }
        if pane.confirm.state == .off { pane.confirm.performClick(nil) }
        try check(pane.share.state == .on && pane.confirm.state == .on, "the Example is shared again once the user confirms it")
        // An unchanged Example opened later is shared automatically, with the account connected now.
        let idsBeforeSecondExample = Set(v.documents.map(\.id))
        v.openExampleWorkbook()
        try await wait("AI Assist did not share an Example opened after the change of account") {
            guard let doc = v.active, doc.workbookName == "test.xlsx", !idsBeforeSecondExample.contains(doc.id), doc.pendingWorkbook == nil,
                  doc.aiWorksheet?.hasData == true else { return false }
            return pane.workbookID == doc.id && pane.share.state == .on && pane.confirm.state == .on
                && pane.sharingButton.title == WorksheetAIPane.publicExampleSharingTitle
        }
        // Signing out ends its automatic sharing too, and the same account signing in again does not bring it back.
        v.openAIOptions()
        try await wait("AI Options did not offer Sign Out") {
            v.aiOptions.window.isVisible && v.aiOptions.secondary.title == "Sign Out" && !v.aiOptions.secondary.isHidden && v.aiOptions.secondary.isEnabled
        }
        v.aiOptions.secondary.performClick(nil)
        try await wait("Sign Out did not finish") { v.chatGPTTutor.snapshot().state == .signedOut }
        v.aiOptions.window.performClose(nil)
        try check(pane.share.state == .off && pane.confirm.state == .off && pane.sharingButton.title != WorksheetAIPane.publicExampleSharingTitle,
                  "signing out ends the Example's automatic sharing")
        try await signedInElsewhere("a")
        try await wait("the same account did not connect again") { v.chatGPTTutor.snapshot().state == .connected }
        try check(pane.share.state == .off && pane.confirm.state == .off && v.active?.isDistributedExample == true
                  && pane.sharingButton.title != WorksheetAIPane.publicExampleSharingTitle,
                  "the same account signing in again does not bring back the Example's sharing")

        // 8. A brief outage after a known account (Codex QA, 12 December 2026): both panes offer Retry, the draft stays and
        // nothing is sent until a check succeeds; Retry then restores the same account, or shows the one the provider has now.
        func lineCount(_ text: String) -> Int { text.components(separatedBy: "Messages above stay on this computer.").count - 1 }
        let outageHelp = "StatsDirect could not reach ChatGPT to check your sign-in. Your draft is kept. Choose Retry."
        func outage(_ draft: String) async throws {
            try write(["accountRead": "offline"], "control.json")
            ai.input.string = draft
            _ = try? await v.chatGPTTutor.refreshAccount()
            try await wait("the outage did not show Retry") { ai.connection.title == "Retry" && connection.title == "Retry" }
            before = sent().count
            ai.send()
            try check(!ai.sendButton.isEnabled && sent().count == before && ai.input.string == draft && ai.notice.stringValue == outageHelp
                      && ai.connection.toolTip == outageHelp && connection.toolTip == outageHelp,
                      "after a failed check of a known account both panes offer Retry, keep the draft and send nothing")
            try write(["accountRead": "ok"], "control.json")
        }
        let linesBeforeOutage = lineCount(await transcript(ai.transcript.web))
        try await outage("DRAFT_DURING_OUTAGE")
        ai.connection.performClick(nil)
        try await wait("Retry did not reconnect") { ai.connection.title == "ChatGPT" && !v.openingTutorConnection }
        let linesAfterRetry = lineCount(await transcript(ai.transcript.web))
        try check(scriptWords(a) && ai.input.string == "DRAFT_DURING_OUTAGE" && !v.aiOptions.window.isVisible
                  && linesAfterRetry == linesBeforeOutage,
                  "Retry reconnects the same account without opening AI Options; the draft and the conversation carry on")
        before = sent().count; ai.send()
        try await wait("the question after Retry was not answered") {
            let shown = await transcript(ai.transcript.web); return !ai.isBusy && sent().count == before + 1 && shown.contains("Reply from account a.")
        }
        try await outage("AFTER_OUTAGE_TO_B")
        try write(["account": "b"], "auth.json")
        ai.connection.performClick(nil)
        try await wait("Retry did not show the provider's account") { scriptWords(b) && !v.openingTutorConnection }
        try await wait("the line did not appear after Retry with another account") {
            lineCount(await transcript(ai.transcript.web)) == linesBeforeOutage + 1
        }
        before = sent().count; ai.send()
        try await wait("the question after Retry with another account was not answered") {
            let shown = await transcript(ai.transcript.web); return !ai.isBusy && sent().count == before + 1 && shown.contains("Reply from account b.")
        }
        try check(sent().last == ["AFTER_OUTAGE_TO_B"], "Retry with another account starts afresh: it receives none of the earlier conversation")

        // 9. Partial identity (Codex QA with Windows, 12 December 2026): the same email throughout and only one of the ids.
        // A saved Learning turn and a document approval given to the first account do not go to the second.
        try await signedInElsewhere("w1")
        let toW1 = try await answered("LEARNING_QUESTION_TO_W1", by: "w1")
        try check(has(toW1, "LEARNING_QUESTION_TO_W1") && !has(toW1, "_TO_A") && !has(toW1, "_TO_B") && !has(toW1, "account b."),
                  "with partial identity Learning sends the account none of the conversation that went to others")
        try await signedInElsewhere("w2")
        let toW2 = try await answered("LEARNING_QUESTION_TO_W2", by: "w2")
        try check(has(toW2, "LEARNING_QUESTION_TO_W2") && !has(toW2, "_TO_W1") && !has(toW2, "account w1."),
                  "the workspace's id changes with the user's id absent and the same email: Learning sends none of the saved turn")
        v.tabs.selectTabViewItem(workbook.item)
        try await signedInElsewhere("u1")
        try await wait("AI Assist did not return to the private workbook") { pane.workbookID == workbook.id && pane.visible }
        let p = "researcher-p@example.invalid", lineP = "Messages above stay on this computer. They are not sent to ChatGPT as \(p)."
        func linesP() async -> Int { (await transcript(pane.transcript.web)).components(separatedBy: lineP).count - 1 }
        openSharing()
        if pane.share.state == .off { pane.share.performClick(nil) }
        if pane.confirm.state == .off { pane.confirm.performClick(nil) }
        try check(assistWords(p) && pane.share.state == .on && pane.confirm.state == .on, "the private workbook is approved for the account u1")
        pane.input.string = "WORKSHEET_QUESTION_TO_U1"; before = sent().count; pane.send()
        try await wait("AI Assist's question to u1 was not answered") {
            let shown = await transcript(pane.transcript.web); return !pane.isBusy && sent().count == before + 1 && shown.contains("Reply from account u1.")
        }
        let linesBeforeU2 = await linesP()
        pane.input.string = "ASSIST_DRAFT_KEPT_FOR_U2"
        try await signedInElsewhere("u2")
        try await wait("the line did not appear when the user's id changed") { await linesP() == linesBeforeU2 + 1 }
        try check(pane.confirm.state == .off && pane.input.string == "ASSIST_DRAFT_KEPT_FOR_U2" && assistWords(p),
                  "the user's id changes with the workspace's id absent and the same email: the approval is withdrawn and the draft kept")
        before = sent().count; pane.send()
        try check(!pane.sendButton.isEnabled && sent().count == before && pane.input.string == "ASSIST_DRAFT_KEPT_FOR_U2",
                  "until the second account is approved, Send is unavailable and nothing is sent")
        openSharing()
        if pane.confirm.state == .off { pane.confirm.performClick(nil) }
        try await wait("AI Assist did not offer Send after the approval was given again") { pane.sendButton.isEnabled }
        before = sent().count; pane.send()
        try await wait("AI Assist's question to u2 was not answered") {
            let shown = await transcript(pane.transcript.web); return !pane.isBusy && sent().count == before + 1 && shown.contains("Reply from account u2.")
        }
        let toU2 = sent().last ?? []
        try check(has(toU2, "ASSIST_DRAFT_KEPT_FOR_U2") && !has(toU2, "_TO_U1") && !has(toU2, "account u1."),
                  "AI Assist sends the second account none of the conversation with the first")

        // 9a. A question that never left this Mac (ChatGPT could not open the conversation, or Stop came first) is not part of
        // the conversation: it waits in its box and no later question takes it along.
        func neverSent(_ name: String, box: AIComposerInput, send: () -> Void, stop: () -> Void, busy: () -> Bool,
                       messages: () -> [[String: String]], page: WKWebView, earlier: String) async throws {
            let count = sent().count
            for (how, marker) in [("error", "REFUSED_BEFORE_SENT"), ("hold", "STOPPED_BEFORE_SENT")] {
                try write(["threadStart": how], "control.json")
                let opened = calls("thread/start")
                box.string = marker; send()
                try await wait("\(name) did not try to open a conversation") { calls("thread/start") == opened + 1 }
                if how == "hold" { stop() }
                try await wait("\(name)'s question did not come back (\(how))") { !busy() && box.string == marker }
                try await Task.sleep(nanoseconds: how == "hold" ? 1_800_000_000 : 200_000_000)   // the late answer has come by now
                let shown = await transcript(page)
                try check(sent().count == count && box.string == marker && !messages().contains { $0["text"] == marker } && !shown.contains(marker),
                          "\(name): a question \(how == "hold" ? "stopped" : "that failed") before it was sent leaves the conversation and waits in its box")
            }
            try write([:], "control.json")
            box.string = "ASKED_AFTERWARDS"; send()
            try await wait("\(name)'s next question was not answered") { !busy() && sent().count == count + 1 }
            let next = sent().last ?? []
            try check(has(next, "ASKED_AFTERWARDS") && has(next, earlier) && !has(next, "BEFORE_SENT"),
                      "\(name): the next question takes the earlier conversation along, without the two that were never sent")
        }
        try await neverSent("AI Assist", box: pane.input, send: { pane.send() }, stop: { pane.stop() }, busy: { pane.isBusy },
                            messages: { pane.conversationMessages }, page: pane.transcript.web, earlier: "ASSIST_DRAFT_KEPT_FOR_U2")
        // Once a workbook has been shared, turning sharing off leaves each question on its own, the second as well as the first.
        openSharing()
        if pane.share.state == .on { pane.share.performClick(nil) }
        for question in ["FIRST_WITHOUT_SHARING", "SECOND_WITHOUT_SHARING"] {
            before = sent().count; pane.input.string = question; pane.send()
            try await wait("AI Assist's question without sharing was not answered") { !pane.isBusy && sent().count == before + 1 }
            try check(sent().last == [question], "AI Assist: with sharing turned off, \(question) goes alone")
        }

        // Learning saves a question before its sharing is confirmed. Cancelled, it stays in the learning record only.
        let learningCount = sent().count
        learning.learningSourceID = workbook.id; v.refreshLearningWorkspace(learning)
        v.aiSharing.revoke()
        func sharingSheet(_ response: NSApplication.ModalResponse, share: Bool = false) async throws {
            try await wait("Learning did not ask about sharing") { v.window.attachedSheet != nil }
            guard let sheet = v.window.attachedSheet else { return }
            func boxes(_ view: NSView) -> [NSButton] { ((view as? NSButton).map { [$0] } ?? []) + view.subviews.flatMap(boxes) }
            if share { boxes(sheet.contentView!).first { $0.title.contains("identif") || $0.title.contains("confirm") }?.performClick(nil) }
            v.window.endSheet(sheet, returnCode: response)
        }
        _ = try await answeredLessonsOnly("LEARNING_BEFORE_CANCEL")
        learning.learningSourceID = workbook.id; v.refreshLearningWorkspace(learning)
        try await askOnPage("LEARNING_CANCELLED_SHARING")
        try await sharingSheet(.alertThirdButtonReturn)
        try await wait("Learning did not stop when sharing was cancelled") { learning.learningTask == nil && learned("LEARNING_CANCELLED_SHARING") != nil }
        try check(sent().count == learningCount + 1, "Learning: cancelling the sharing question sends nothing")
        let afterCancel = try await answeredLessonsOnly("LEARNING_AFTER_CANCEL")
        try check(has(afterCancel, "LEARNING_AFTER_CANCEL") && has(afterCancel, "LEARNING_BEFORE_CANCEL") && !has(afterCancel, "LEARNING_CANCELLED_SHARING"),
                  "Learning: the next question takes the answered ones along, without the one that was never sent")
        // A reply stopped part-way through a question that shared a workbook may quote it. It names no documents, so the record
        // of what was confirmed keeps it, and all before it, on this Mac once the workbook is no longer shared.
        func stoppedReply(_ question: String) async throws {
            learning.learningSourceID = workbook.id; v.refreshLearningWorkspace(learning)
            let count = sent().count
            try await askOnPage("HOLD_REPLY " + question)
            if !v.aiSharing.accepts([workbook.id]) { try await sharingSheet(.alertFirstButtonReturn, share: true) }
            try await wait("Learning's reply about the workbook did not begin") {
                guard sent().count == count + 1 else { return false }; return (await pageText()).contains("EARLY_PART")
            }
            _ = try await v.learningJavaScript(learning, "({ok:(document.getElementById('stop').click(),true)})")
            try await wait("Learning's reply did not stop") {
                learning.learningTask == nil && (learnedEntries().last?["text"] as? String)?.contains("Reply stopped before completion") == true
            }
            try check((learnedEntries().last?["workspaceSources"] as? [String] ?? []).isEmpty, "a stopped reply names no documents itself")
        }
        try await stoppedReply("LEARNING_WITH_A_WORKBOOK")
        let afterStop = try await answeredLessonsOnly("LEARNING_AFTER_STOP")
        try check(has(afterStop, "LEARNING_AFTER_STOP") && !has(afterStop, "EARLY_PART") && !has(afterStop, "LEARNING_WITH_A_WORKBOOK"),
                  "Learning: with lessons only again, a stopped reply that could quote the workbook stays on this Mac")
        let afterThat = try await answeredLessonsOnly("LEARNING_FOLLOW_UP")
        try check(has(afterThat, "LEARNING_FOLLOW_UP") && has(afterThat, "LEARNING_AFTER_STOP") && !has(afterThat, "EARLY_PART"),
                  "Learning: later lessons-only questions stay together")
        try await stoppedReply("LEARNING_BEFORE_A_RESTART")
        learning.learningSharedReplies = [:]   // what a restart forgets
        let afterRestart = try await answeredLessonsOnly("LEARNING_AFTER_A_RESTART")
        try check(has(afterRestart, "LEARNING_AFTER_A_RESTART") && !has(afterRestart, "EARLY_PART") && !has(afterRestart, "LEARNING_BEFORE_A_RESTART"),
                  "Learning: after a restart the record of what was confirmed still keeps that reply on this Mac")

        // Script AI, the same two ways.
        ai.open(script)
        try await wait("Script AI did not open again") { ai.visible && !ai.isBusy && !v.chatGPTTutor.isCheckingAccount }
        if ai.shareScript.state == .on { ai.shareScript.performClick(nil) }
        if ai.shareWorkbook.state == .on { ai.shareWorkbook.performClick(nil) }
        before = sent().count; ai.input.string = "SCRIPT_QUESTION_ANSWERED"; ai.send()
        try await wait("Script AI's question to u2 was not answered") { !ai.isBusy && sent().count == before + 1 }
        guard let scriptChat = ai.conversation else { throw NSError(domain: "UseMyAI", code: 3, userInfo: [NSLocalizedDescriptionKey: "Script AI has no conversation"]) }
        try await neverSent("Script AI", box: ai.input, send: { ai.send() }, stop: { ai.stop() }, busy: { ai.isBusy },
                            messages: { scriptChat.messages }, page: ai.transcript.web, earlier: "SCRIPT_QUESTION_ANSWERED")
        v.aiSharing.revoke(); v.aiSharing.shareDocument = false; v.aiSharing.shareWorkbook = false   // Learning's approval above ends here

        // Report AI, the same pane on a report: its sharing controls at every window size, the minimum included.
        let report = v.makeReport()
        try await wait("the report did not load") {
            guard !report.web.isLoading else { return false }
            return (try? await report.web.evaluateJavaScript("!!document.querySelector('[data-command=ai]')")) as? Bool == true
        }
        ai.open(report)
        try await wait("Report AI did not open") { ai.visible && ai.shareScript.title == ScriptAIPane.shareReportTitle }
        if ai.shareScript.isHiddenOrHasHiddenAncestor { ai.contextButton.performClick(nil) }
        if ai.shareScript.state == .off { ai.shareScript.performClick(nil) }
        try sharingWhole("Report AI", ScriptAIPane.shareReportTitle)

        // 10. The policy: every surface says AI is restricted, and offers no connection or Send.
        UserDefaults.standard.set(true, forKey: "DisableOnlineTutor"); v.connectionChanged()
        try check(ai.connection.title == AIConnectionText.disabled && ai.connection.toolTip == AIConnectionText.disabledHelp
                  && !ai.connection.isEnabled && !ai.sendButton.isEnabled && connection.title == AIConnectionText.disabled,
                  "restricted by policy: Script AI and AI Assist say so and offer no connection or Send")
        v.openAIOptions()
        let policyOptions = v.aiOptions
        try check(policyOptions.status.stringValue == "Not connected" && policyOptions.detail.stringValue == AIConnectionText.disabledHelp
                  && policyOptions.paragraphs.count == 3 && policyOptions.paragraphs.allSatisfy { $0.isHidden } && policyOptions.primary.isHidden
                  && policyOptions.secondary.isHidden && policyOptions.message.isHidden && policyOptions.done.title == "Close" && !policyOptions.providerPopup.isEnabled
                  && policyOptions.progress.isHidden,
                  "AI Options, as on Windows: the provider, Not connected, the restriction and Close, with no paragraphs on sharing")
        policyOptions.window.performClose(nil)
        UserDefaults.standard.set(false, forKey: "DisableOnlineTutor")
        v.openAIOptions()
        policyOptions.window.contentView?.layoutSubtreeIfNeeded()
        let column = policyOptions.paragraphs.first?.superview?.frame.width ?? 0
        try check(policyOptions.done.title == "Done" && column > 0 && policyOptions.paragraphs.allSatisfy { paragraph in
                      guard !paragraph.isHiddenOrHasHiddenAncestor, let cell = paragraph.cell else { return false }
                      let needed = cell.cellSize(forBounds: NSRect(x: 0, y: 0, width: paragraph.frame.width, height: 10_000)).height
                      return abs(paragraph.frame.width - column) <= 5 && paragraph.frame.height + 1 >= needed
                  }, "with online AI allowed again, AI Options shows its three paragraphs again, each whole at the window's width")
        policyOptions.window.performClose(nil)
        try check(browser.count == 2, "the sign-in page opened only when Sign in and Switch Account… were chosen")
        v.chatGPTTutor.shutdown()
        try? manager.removeItem(at: base)
    }
}
