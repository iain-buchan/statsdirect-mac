import Cocoa

/// Help › AI Options… (and StatsDirect › Settings…): the app-wide place for Use my AI. It needs no document. It shows the
/// provider that StatsDirect uses now and when it next opens, the state of the connection and the account that receives
/// questions, and the actions to connect, switch account and sign out. Each pane's connection control comes here too.
@MainActor final class AIOptionsWindow: NSObject, NSWindowDelegate {
    unowned let viewer: Viewer
    let window: NSWindow
    let providerPopup = NSPopUpButton(frame: .zero, pullsDown: false)
    let status = NSTextField(wrappingLabelWithString: "")
    let detail = NSTextField(wrappingLabelWithString: "")
    let message = NSTextField(wrappingLabelWithString: "")
    let primary = NSButton(title: "", target: nil, action: nil)
    let secondary = NSButton(title: "", target: nil, action: nil)
    let done = NSButton(title: "Done", target: nil, action: nil)
    /// The model that answers, and the account's allowance: both rows show only while connected (Windows' specification of
    /// 12 December 2026 for the version after 5.3.44; the words are in AIConnectionText).
    let modelPopup = NSPopUpButton(frame: .zero, pullsDown: false)
    let modelNote = NSTextField(wrappingLabelWithString: "")
    let allowance = NSTextField(wrappingLabelWithString: "")
    private var modelRow = NSStackView(), allowanceRow = NSStackView()
    /// The account the model list and the allowance were last read for while this window was open.
    private var readFor: String?
    private var reading = false
    /// The paragraphs on account use, sharing and switching. As on Windows, they are hidden when the organisation turns online AI off.
    private(set) var paragraphs: [NSTextField] = []

    /// The three paragraphs agreed with Windows on 12 December 2026, word for word and in Windows' order. Keyboard focus on Send shows
    /// its words in a note (AIFocusNoteButton), so the sentence on hover and keyboard focus holds on the Mac too.
    static let accountUse = "Sign in with your own account in your browser. No API key is needed. StatsDirect AI uses the Codex allowance on your ChatGPT plan, including Free. Usage limits and workspace settings still apply. Lessons, practice, local analysis, R and help are available without signing in."
    static let sharing = "Signing in shares none of your work. To see which provider and account will receive your question, hover over Send or move keyboard focus to it. Send shares your question and usually recent messages from the same conversation. Learning also includes relevant learning options and course excerpts. You choose and confirm which documents to share. Worksheet AI automatically shares the unchanged public Example workbook, but asks before it first reads a report. After you switch accounts, confirm sharing again. Leave out information that could identify anyone."
    static let switching = "Your conversations and learning record stay on this computer when you switch account or sign out. They are not sent to another account."

    init(viewer: Viewer) {
        self.viewer = viewer
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 520, height: 420), styleMask: [.titled, .closable, .resizable],
                          backing: .buffered, defer: true)
        super.init()
        window.title = "AI Options"
        window.isReleasedWhenClosed = false
        window.delegate = self
        window.identifier = NSUserInterfaceItemIdentifier("ai-options-window")
        window.contentMinSize = NSSize(width: 340, height: 300)

        let heading = NSTextField(labelWithString: "Use my AI")
        heading.font = .boldSystemFont(ofSize: 15)
        let providerLabel = NSTextField(labelWithString: "AI provider:")
        providerLabel.identifier = NSUserInterfaceItemIdentifier("ai-options-provider-label")
        for provider in AIProvider.available {
            providerPopup.addItem(withTitle: provider.optionTitle)
            providerPopup.lastItem?.representedObject = provider.id
        }
        providerPopup.identifier = NSUserInterfaceItemIdentifier("ai-options-provider")
        providerPopup.target = self; providerPopup.action = #selector(providerChanged)
        providerPopup.toolTip = "The provider StatsDirect uses for AI Assist, Script AI, Report AI and Learning, now and when it next opens."
        providerPopup.setAccessibilityLabel("AI provider")
        providerPopup.setAccessibilityHelp(providerPopup.toolTip)
        let providerRow = NSStackView(views: [providerLabel, providerPopup])
        providerRow.spacing = 8

        status.identifier = NSUserInterfaceItemIdentifier("ai-options-status")
        status.font = .boldSystemFont(ofSize: NSFont.systemFontSize)
        status.setAccessibilityLabel("Connection")
        detail.identifier = NSUserInterfaceItemIdentifier("ai-options-detail")
        message.identifier = NSUserInterfaceItemIdentifier("ai-options-message")
        message.textColor = .secondaryLabelColor
        primary.identifier = NSUserInterfaceItemIdentifier("ai-options-primary")
        secondary.identifier = NSUserInterfaceItemIdentifier("ai-options-secondary")
        primary.target = self; primary.action = #selector(primaryAction)
        secondary.target = self; secondary.action = #selector(secondaryAction)
        primary.bezelStyle = .rounded; secondary.bezelStyle = .rounded
        done.bezelStyle = .rounded; done.keyEquivalent = "\r"
        done.target = self; done.action = #selector(closeWindow)
        done.identifier = NSUserInterfaceItemIdentifier("ai-options-done")
        let actions = NSStackView(views: [primary, secondary])
        actions.spacing = 8

        let modelLabel = NSTextField(labelWithString: "Model:")
        modelLabel.identifier = NSUserInterfaceItemIdentifier("ai-options-model-label")
        modelPopup.identifier = NSUserInterfaceItemIdentifier("ai-options-model")
        modelPopup.target = self; modelPopup.action = #selector(modelChanged)
        modelPopup.setAccessibilityLabel("Model")
        modelRow = NSStackView(views: [modelLabel, modelPopup])
        modelRow.spacing = 8
        modelNote.identifier = NSUserInterfaceItemIdentifier("ai-options-model-note")
        modelNote.textColor = .secondaryLabelColor
        let allowanceLabel = NSTextField(labelWithString: "Allowance:")
        allowanceLabel.identifier = NSUserInterfaceItemIdentifier("ai-options-allowance-label")
        allowance.identifier = NSUserInterfaceItemIdentifier("ai-options-allowance")
        allowance.setAccessibilityLabel("Allowance")
        allowanceRow = NSStackView(views: [allowanceLabel, allowance])
        allowanceRow.spacing = 8; allowanceRow.alignment = .firstBaseline

        var notes: [NSTextField] = []
        for text in [Self.accountUse, Self.sharing, Self.switching] {
            let note = NSTextField(wrappingLabelWithString: text)
            note.font = .systemFont(ofSize: NSFont.smallSystemFontSize)
            note.textColor = .secondaryLabelColor
            notes.append(note)
        }
        paragraphs = notes
        let bottom = NSStackView(views: [NSView(), done])
        bottom.distribution = .fill

        let stack = NSStackView(views: [heading, providerRow, status, detail, modelRow, modelNote, allowanceRow, actions, message] + notes + [bottom])
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 10
        stack.setCustomSpacing(16, after: providerRow)
        stack.setCustomSpacing(16, after: message)
        stack.translatesAutoresizingMaskIntoConstraints = false
        let content = NSView()
        content.addSubview(stack)
        window.contentView = content
        NSLayoutConstraint.activate([
            stack.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 20),
            stack.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -20),
            stack.topAnchor.constraint(equalTo: content.topAnchor, constant: 18),
            stack.bottomAnchor.constraint(lessThanOrEqualTo: content.bottomAnchor, constant: -16),
        ])
        for view in [status, detail, modelNote, message, bottom] + notes {
            view.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        }
        allowanceRow.widthAnchor.constraint(lessThanOrEqualTo: stack.widthAnchor).isActive = true
        modelRow.widthAnchor.constraint(lessThanOrEqualTo: stack.widthAnchor).isActive = true
        modelPopup.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        for field in [status, detail, modelNote, allowance, message] + notes { field.setContentCompressionResistancePriority(.required, for: .vertical) }
    }

    private var tutor: ChatGPTTutor { viewer.chatGPTTutor }
    /// Opens the provider's sign-in page in the user's browser. Tests record it instead, so that none opens a real page.
    var openBrowser: (URL) -> Bool = { NSWorkspace.shared.open($0) }

    func show() {
        // Each opening reads the model list and the allowance afresh for the connected account (refresh starts the read).
        if !window.isVisible { readFor = nil }
        refresh()
        if !window.isVisible { window.center() }
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        readModelAndAllowance(tutor.snapshot())
        // A look at the saved account opens no browser and downloads nothing (refreshAccount returns at once without the
        // component); it only brings the shown account up to date.
        guard !TutorPolicy.disabled, !viewer.openingTutorConnection, tutor.loginID == nil else { return }
        Task { @MainActor [weak self] in
            guard let self else { return }
            do { try await tutor.refreshAccount() } catch { if window.isVisible { message.stringValue = error.localizedDescription } }
            refresh()
        }
    }

    func refresh() {
        let snapshot = tutor.snapshot(checking: viewer.openingTutorConnection && tutor.account == nil && tutor.loginID == nil)
        let provider = snapshot.provider
        if let index = providerPopup.itemArray.firstIndex(where: { $0.representedObject as? String == AIProviderPreference.defaultProvider.id }) {
            providerPopup.selectItem(at: index)
        }
        providerPopup.isEnabled = AIProvider.available.count > 1 && snapshot.state != .disabled
        detail.stringValue = ""
        primary.isHidden = false; secondary.isHidden = true
        primary.isEnabled = true; secondary.isEnabled = true
        switch snapshot.state {
        case .disabled:
            // As on Windows: the provider, the account and the restriction, with one Close button. "AI restricted by policy" is
            // what the panes' buttons say.
            status.stringValue = "Not connected"
            detail.stringValue = AIConnectionText.disabledHelp
            message.stringValue = ""
            primary.isHidden = true
        case .signedOut:
            status.stringValue = "Not signed in"
            detail.stringValue = (tutor.signInEnded ? ChatGPTTutor.signInEnded + " " : "")
                + "Sign in with your \(provider.name) account in your browser. No API key is needed."
            primary.title = AIConnectionText.signIn(provider)
            primary.toolTip = "Opens \(provider.name) sign-in in your browser, after any setup the component needs."
        case .setup:
            status.stringValue = "Setup needed"
            detail.stringValue = AIConnectionText.controlHelp(snapshot)
            primary.title = AIConnectionText.setUp(provider)
            primary.toolTip = "Installs the \(provider.name) component, then checks your saved sign-in. No browser opens before that check."
        case .restoring:
            status.stringValue = AIConnectionText.connecting(provider)
            detail.stringValue = AIConnectionText.controlHelp(snapshot)
            primary.title = AIConnectionText.connecting(provider)
            primary.isEnabled = false
            primary.toolTip = detail.stringValue
        case .signingIn:
            status.stringValue = AIConnectionText.finishSignIn(provider)
            detail.stringValue = "Complete sign-in in your browser, then return to StatsDirect. Drafts are kept and nothing is sent when sign-in finishes."
            primary.title = "Open Browser"
            primary.toolTip = "Opens the \(provider.name) sign-in page again."
            secondary.isHidden = false
            secondary.title = "Cancel Sign-in"
            secondary.toolTip = "Stops this sign-in. Nothing is sent."
        case .offline:
            status.stringValue = "Not connected"
            detail.stringValue = AIConnectionText.controlHelp(snapshot)
            primary.title = AIConnectionText.retry
            primary.toolTip = "Checks your saved \(provider.name) sign-in again. Nothing is sent."
            // A check that keeps failing (the workspace lookup's 401 can persist) must not leave anyone stuck here.
            secondary.isHidden = false
            secondary.title = AIConnectionText.signInAgain(provider)
            secondary.toolTip = "Opens \(provider.name) sign-in in your browser without checking the saved sign-in first."
        case .connected:
            status.stringValue = AIConnectionText.connected(snapshot)
            if let plan = tutor.account?.plan, !plan.isEmpty { detail.stringValue = "Plan: " + plan.capitalized }
            primary.title = "Switch Account…"
            primary.toolTip = "Signs out of this \(provider.name) account and opens sign-in for another."
            secondary.isHidden = false
            secondary.title = "Sign Out"
            secondary.toolTip = "Signs out of \(provider.name) on this computer. Conversations and learning records stay here."
        }
        refreshModelAndAllowance(snapshot)
        detail.isHidden = detail.stringValue.isEmpty
        message.isHidden = message.stringValue.isEmpty
        for paragraph in paragraphs { paragraph.isHidden = snapshot.state == .disabled }
        done.title = snapshot.state == .disabled ? "Close" : "Done"
        status.setAccessibilityValue(status.stringValue)
        for button in [primary, secondary] {
            button.setAccessibilityHelp(button.toolTip)
            button.isEnabled = button.isEnabled && !(viewer.openingTutorConnection && snapshot.state != .signingIn)
        }
        if let content = window.contentView, window.isVisible {
            content.layoutSubtreeIfNeeded()
            let fitting = content.fittingSize
            if fitting.height > content.frame.height { window.setContentSize(NSSize(width: content.frame.width, height: fitting.height)) }
        }
    }

    /// The Model and Allowance rows. While this window is open and connected, the list and the allowance are read once for
    /// the account (again when another account connects, and at each opening); nothing is polled.
    private func refreshModelAndAllowance(_ snapshot: AIConnectionSnapshot) {
        let connected = snapshot.state == .connected
        modelRow.isHidden = !connected
        let lines = connected ? (tutor.allowance?.windows ?? []).map { AIConnectionText.allowanceLine($0.window) } : []
        allowance.stringValue = lines.joined(separator: "\n")
        allowanceRow.isHidden = lines.isEmpty
        allowance.setAccessibilityValue(allowance.stringValue)
        modelNote.stringValue = connected ? tutor.modelNotice ?? "" : ""
        modelNote.isHidden = modelNote.stringValue.isEmpty
        guard connected else { return }
        let provider = snapshot.provider, chosen = AIModelPreference.chosen, listed = tutor.models
        // Items go into the menu themselves: NSPopUpButton's addItem(withTitle:) drops an earlier item of the same title,
        // and two models may share a display name.
        func entry(_ title: String, id: String?, help: String?) {
            let item = NSMenuItem(title: title, action: nil, keyEquivalent: "")
            item.representedObject = id
            item.toolTip = help
            modelPopup.menu?.addItem(item)
        }
        modelPopup.removeAllItems()
        entry(AIConnectionText.defaultModel(provider, name: listed?.first { $0.isDefault }?.name), id: nil,
              help: "The model \(provider.name) uses for this account unless you choose another.")
        for model in listed ?? [] { entry(model.name, id: model.id, help: model.help.isEmpty ? nil : model.help) }
        // The list could not be read: a saved choice stays by its saved name, still selected and still sent.
        if listed == nil, let chosen { entry(chosen.name, id: chosen.id, help: nil) }
        let selected = chosen.flatMap { choice in modelPopup.itemArray.firstIndex { $0.representedObject as? String == choice.id } } ?? 0
        modelPopup.selectItem(at: selected)
        let help = modelPopup.selectedItem?.toolTip
        modelPopup.toolTip = help
        modelPopup.setAccessibilityHelp(help)
        readModelAndAllowance(snapshot)
    }

    private func readModelAndAllowance(_ snapshot: AIConnectionSnapshot) {
        guard window.isVisible, !reading, snapshot.state == .connected, let recipient = snapshot.recipient, recipient != readFor else { return }
        readFor = recipient; reading = true
        Task { @MainActor [weak self] in
            guard let self else { return }
            await tutor.refreshModels()
            await tutor.refreshAllowance()
            reading = false
            refresh()
        }
    }

    /// A change applies from the next question, with no confirmation. The first entry is the provider's default: nothing saved.
    @objc private func modelChanged() {
        if let id = modelPopup.selectedItem?.representedObject as? String, let title = modelPopup.selectedItem?.title {
            AIModelPreference.chosen = (id, title)
        } else { AIModelPreference.chosen = nil }
        tutor.modelNotice = nil
        refresh()
    }

    @objc private func providerChanged() {
        guard let id = providerPopup.selectedItem?.representedObject as? String, let provider = AIProvider.named(id) else { return }
        AIProviderPreference.defaultProvider = provider
        refresh()
    }

    @objc private func primaryAction() {
        message.stringValue = ""
        switch tutor.snapshot().state {
        case .signedOut: connect(.signIn)
        case .setup, .offline: connect(.check)
        case .signingIn:
            if let url = tutor.loginURL, !openBrowser(url) { message.stringValue = "The browser could not open. Choose Open Browser again." }
        case .connected: confirmSwitch()
        case .restoring, .disabled: break
        }
        refresh()
    }

    @objc private func secondaryAction() {
        message.stringValue = ""
        switch tutor.snapshot().state {
        case .signingIn: Task { @MainActor in await tutor.cancelSignIn(); refresh() }
        case .offline: connect(.signInAgain)
        case .connected:
            Task { @MainActor in
                do { try await tutor.signOut() } catch { message.stringValue = error.localizedDescription }
                refresh()
            }
        default: break
        }
    }

    @objc private func closeWindow() { window.performClose(nil) }

    enum Attempt {
        /// Set up and Retry: set up the component if it needs it and check the saved sign-in; never open a browser.
        case check
        /// Sign in: the same, then the browser only if that check finds no account.
        case signIn
        /// Sign in again (offline): the browser without the check that keeps failing.
        case signInAgain
    }
    /// One attempt serves every pane and AI Options. Nothing is sent when it finishes.
    func connect(_ attempt: Attempt, showUnlessConnected: Bool = false) {
        guard !TutorPolicy.disabled, !viewer.openingTutorConnection else { return }
        viewer.openingTutorConnection = true
        refresh()
        Task { @MainActor [weak self] in
            guard let self else { return }
            defer { viewer.openingTutorConnection = false; refresh(); viewer.connectionChanged() }
            if let runtime = tutor.runtime {
                guard await runtime.ensureAvailable() else {
                    message.stringValue = TutorPolicy.disabled ? AIConnectionText.disabledHelp : "AI setup cancelled. Your drafts are kept."
                    if showUnlessConnected { show() }
                    return
                }
            }
            guard !TutorPolicy.disabled else { return }
            if attempt != .signInAgain {
                do { try await tutor.refreshAccount() }
                catch {
                    message.stringValue = error.localizedDescription
                    if showUnlessConnected { show() }
                    return
                }
                guard tutor.account == nil else { return }
                guard attempt == .signIn else { if showUnlessConnected { show() }; return }
            }
            do {
                let url = try await tutor.signIn()
                if !openBrowser(url) { throw ChatGPTTutor.Failure(message: "The browser could not open. Choose Open Browser in AI Options.") }
                message.stringValue = "Finish signing in in your browser. Nothing is sent when sign-in finishes."
            } catch { message.stringValue = error.localizedDescription }
        }
    }

    private func confirmSwitch() {
        let provider = tutor.provider
        let alert = NSAlert()
        alert.messageText = "Switch \(provider.name) account?"
        alert.informativeText = "StatsDirect signs out of \(provider.name) on this computer, then opens sign-in in your browser. " + Self.switching
        alert.addButton(withTitle: "Switch Account"); alert.addButton(withTitle: "Cancel")
        alert.beginSheetModal(for: window) { [weak self] response in
            guard let self, response == .alertFirstButtonReturn else { return }
            Task { @MainActor in
                do { try await self.tutor.signOut() } catch { self.message.stringValue = error.localizedDescription; self.refresh(); return }
                self.connect(.signIn)
            }
        }
    }

    func windowWillClose(_ notification: Notification) { message.stringValue = ""; tutor.modelNotice = nil }
}

@MainActor extension Viewer {
    @objc func openAIOptions() { aiOptions.show() }

    /// A pane's connection control: Set up and Retry check the saved sign-in at once and open AI Options only if that check
    /// does not end connected; the other states open AI Options. Nothing is sent and no browser opens from here.
    func useMyAI() {
        switch chatGPTTutor.snapshot().state {
        case .setup, .offline: aiOptions.connect(.check, showUnlessConnected: true)
        case .restoring: break
        default: openAIOptions()
        }
    }

    /// Every surface that shows the connection follows it: Learning, the docked panes and AI Options.
    func connectionChanged() {
        // The rule of Windows' LearningConnection.ReviewRecipient (12 December 2026). Sign-in grants no sharing, and an
        // approval given for one account is not one for another. What was confirmed before anyone was connected was meant for
        // the account then connecting. A lost connection usually comes back as the same person, but signing out is final.
        if let current = chatGPTTutor.recipient {
            if current != connectedAIRecipient {
                let another = lastAIRecipient.map { $0 != current } ?? false
                connectedAIRecipient = current; lastAIRecipient = current
                if another { aiRecipientEnded() }
            }
        } else if connectedAIRecipient != nil, chatGPTTutor.snapshot().state == .signedOut {
            connectedAIRecipient = nil
            aiRecipientEnded()
        }
        for doc in documents where doc.kind == "learn" { learningSettings(doc) }
        scriptAI.updateConnection()
        worksheetAI?.updateControls()
        if aiOptions.window.isVisible { aiOptions.refresh() }
    }

    /// The account that questions went to signed out, or another took its place: what was allowed for it ends in every
    /// assistant (the session's document approval, and in AI Assist each conversation's sharing and report permissions).
    private func aiRecipientEnded() {
        aiSharing.revoke(); scriptAI.sharingWithdrawn(); worksheetAI?.recipientEnded()
        // Learning's tutor context goes back to the lessons only (Windows: SourceId "__none__"): a document goes to the next
        // account only when it is chosen and confirmed again.
        for doc in documents where doc.kind == "learn" { doc.learningSourceID = "__none__"; refreshLearningWorkspace(doc) }
    }
}
