import Cocoa

/// Help › AI Options… (and StatsDirect › Settings…): the app-wide place for Use my AI. It needs no document. It shows the
/// provider that StatsDirect uses now and when it next opens, the state of the connection and the account that receives
/// questions, and the actions to connect, switch account and sign out. Each pane's connection control comes here too.
@MainActor final class AIOptionsWindow: NSObject, NSWindowDelegate {
    unowned let viewer: Viewer
    let window: NSWindow
    lazy var claudeSetup = ClaudeSetup(self)
    let providerPopup = NSPopUpButton(frame: .zero, pullsDown: false)
    let status = NSTextField(wrappingLabelWithString: "")
    let progress = NSProgressIndicator()
    let detail = NSTextField(wrappingLabelWithString: "")
    let message = NSTextField(wrappingLabelWithString: "")
    let primary = NSButton(title: "", target: nil, action: nil)
    let secondary = NSButton(title: "", target: nil, action: nil)
    let done = NSButton(title: "Done", target: nil, action: nil)
    /// The model that answers, and the account's allowance: both rows show only while connected (Windows' specification of
    /// 12 December 2026 for the version after 5.3.44; the words are in AIConnectionText).
    let modelPopup = NSPopUpButton(frame: .zero, pullsDown: false)
    let modelLoading = NSTextField(labelWithString: "Loading available models…")
    let modelNote = NSTextField(wrappingLabelWithString: "")
    let advanced = NSButton(title: "Advanced", target: nil, action: nil)
    let effortPopup = NSPopUpButton(frame: .zero, pullsDown: false)
    private let advancedSlot = NSView()
    private var effortRow = NSStackView()
    private var expanded = false
    let allowance = NSTextField(wrappingLabelWithString: "")
    private var modelRow = NSStackView(), allowanceRow = NSStackView()
    /// One opening checks the saved sign-in first, then reads the confirmed account's two rows.
    /// Bringing the window forward (even closing and reopening during a read) shares that work.
    private var checkingOnOpen = false
    private final class AccountReads {
        let recipient: String
        var modelsPending = true
        var allowancePending = true
        var pending: Bool { modelsPending || allowancePending }
        var unconfirmedAllowance: AIAllowance?
        init(_ recipient: String) { self.recipient = recipient }
    }
    private var reads: AccountReads?
    /// The paragraphs on account use, sharing and switching. As on Windows, they are hidden when the organisation turns online AI off.
    private(set) var paragraphs: [NSTextField] = []

    /// The three paragraphs agreed with Windows on 12 December 2026, word for word and in Windows' order. Keyboard focus on Send shows
    /// its words in a note (AIFocusNoteButton), so the sentence on hover and keyboard focus holds on the Mac too.
    static let accountUse = "Sign in with your own account in your browser. No API key is needed. StatsDirect AI uses the Codex allowance on your ChatGPT plan, including Free. Usage limits and workspace settings still apply. Lessons, practice, local analysis, R and help are available without signing in."
    static let sharing = "Signing in shares none of your work. To see which provider and account will receive your question, hover over Send or move keyboard focus to it. Send shares your question and usually recent messages from the same conversation. Learning also includes relevant learning options and course excerpts. You choose and confirm which documents to share. Worksheet AI automatically shares the unchanged public Example workbook, but asks before it first reads a report. After you switch providers or accounts, confirm sharing again. Leave out information that could identify anyone."
    static let switching = "Your conversations and learning record stay on this computer when you switch provider or account or sign out. They are not sent to another account."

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
        progress.identifier = NSUserInterfaceItemIdentifier("ai-options-progress")
        progress.style = .spinning
        progress.controlSize = .small
        progress.isIndeterminate = true
        progress.isDisplayedWhenStopped = false
        progress.isHidden = true
        let headingRow = NSStackView(views: [heading, progress])
        headingRow.spacing = 8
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
        modelLoading.identifier = NSUserInterfaceItemIdentifier("ai-options-model-loading")
        modelRow = NSStackView(views: [modelLabel, modelLoading, modelPopup])
        modelRow.spacing = 8
        // Replacing the loading label with the picker must not move the actions under the pointer.
        modelRow.heightAnchor.constraint(greaterThanOrEqualToConstant: modelPopup.intrinsicContentSize.height).isActive = true
        modelNote.identifier = NSUserInterfaceItemIdentifier("ai-options-model-note")
        modelNote.textColor = .secondaryLabelColor
        advanced.identifier = NSUserInterfaceItemIdentifier("ai-options-advanced")
        advanced.target = self; advanced.action = #selector(toggleAdvanced)
        advanced.isBordered = false
        advanced.imagePosition = .imageLeading
        advanced.setAccessibilityRole(.disclosureTriangle)
        advanced.setAccessibilityLabel("Advanced")
        advanced.setAccessibilityHelp("Show or hide the reasoning effort for this model.")
        // Keep the allowance in place as the model list arrives. The disclosure itself stays hidden until
        // the provider has returned at least two choices for this model.
        advanced.translatesAutoresizingMaskIntoConstraints = false
        advancedSlot.addSubview(advanced)
        NSLayoutConstraint.activate([
            advanced.leadingAnchor.constraint(equalTo: advancedSlot.leadingAnchor),
            advanced.trailingAnchor.constraint(equalTo: advancedSlot.trailingAnchor),
            advanced.topAnchor.constraint(equalTo: advancedSlot.topAnchor),
            advanced.bottomAnchor.constraint(equalTo: advancedSlot.bottomAnchor)
        ])
        let effortLabel = NSTextField(labelWithString: "Reasoning effort:")
        effortPopup.identifier = NSUserInterfaceItemIdentifier("ai-options-effort")
        effortPopup.setAccessibilityLabel("Reasoning effort")
        effortPopup.target = self; effortPopup.action = #selector(effortChanged)
        effortRow = NSStackView(views: [effortLabel, effortPopup])
        effortRow.spacing = 8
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

        let stack = NSStackView(views: [headingRow, providerRow, status, detail, modelRow, modelNote, advancedSlot, effortRow,
                                       allowanceRow, actions, message] + notes + [bottom])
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
        effortRow.widthAnchor.constraint(lessThanOrEqualTo: stack.widthAnchor).isActive = true
        effortPopup.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        for field in [status, detail, modelNote, allowance, message] + notes { field.setContentCompressionResistancePriority(.required, for: .vertical) }
    }

    private var tutor: AIService { viewer.aiService }
    private var chatGPT: ChatGPTTutor { viewer.chatGPTTutor }
    /// Opens the provider's sign-in page in the user's browser. Tests record it instead, so that none opens a real page.
    var openBrowser: (URL) -> Bool = { NSWorkspace.shared.open($0) }

    func show() {
        if !window.isVisible, !checkingOnOpen, reads?.pending != true {
            reads = nil
            // Set the state before the first draw. An opening never downloads a component or opens a browser.
            if !TutorPolicy.disabled, !viewer.openingTutorConnection, tutor.loginID == nil,
               !tutor.isCheckingAccount, tutor.runtime?.isInstalled != false {
                checkingOnOpen = true
                Task { @MainActor [weak self] in
                    guard let self else { return }
                    // An intervening check by another pane reports its result through connectionChanged.
                    if !tutor.isCheckingAccount { _ = await checkAccount() }
                    checkingOnOpen = false
                    if window.isVisible { refresh() }
                }
            }
        }
        refresh()
        if !window.isVisible { window.center() }
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
    }

    func refresh() {
        let checking = checkingOnOpen || (reads == nil && tutor.isCheckingAccount)
        let snapshot = tutor.snapshot(checking: checking || (viewer.openingTutorConnection && tutor.account == nil && tutor.loginID == nil))
        // A cached identity may be from a different account. Wait for this opening's check before showing its details.
        let state: AIConnectionState = checking && snapshot.state == .connected ? .restoring : snapshot.state
        let provider = snapshot.provider
        let policy = tutor.policy
        if window.attachedSheet != nil { claudeSetup.closeIfChanged(tutor.claude) }
        if let index = providerPopup.itemArray.firstIndex(where: { $0.representedObject as? String == provider.id }) {
            providerPopup.selectItem(at: index)
        }
        providerPopup.isEnabled = !policy.locked && !policy.blocked && !viewer.openingTutorConnection
        providerPopup.setAccessibilityHelp(policy.explanation.isEmpty ? providerPopup.toolTip : policy.explanation)
        paragraphs.first?.stringValue = provider == .copilot
            ? "Use your Microsoft 365 work or school account. Copilot can use Microsoft 365 content you have access to. StatsDirect turns off web search for each question. Copilot receives approved snapshots, including one explicitly selected range, and cannot call StatsDirect tools."
            : Self.accountUse
        if provider == .claude {
            paragraphs.first?.stringValue = ClaudeSetup.billing + " Use an API key for one approved workspace. Only approved snapshots are available to Claude. It cannot call StatsDirect tools."
        }
        detail.stringValue = ""
        primary.isHidden = false; secondary.isHidden = true
        primary.isEnabled = true; secondary.isEnabled = true
        switch state {
        case .disabled:
            // As on Windows: the provider, the account and the restriction, with one Close button. "AI restricted by policy" is
            // what the panes' buttons say.
            status.stringValue = "Not connected"
            detail.stringValue = policy.explanation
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
            primary.isHidden = true
            primary.isEnabled = false
        case .signingIn:
            status.stringValue = AIConnectionText.finishSignIn(provider)
            detail.stringValue = "Complete sign-in in your browser, then return to StatsDirect. Drafts are kept and nothing is sent when sign-in finishes."
            primary.title = "Open Browser"
            primary.toolTip = "Opens the \(provider.name) sign-in page again."
            secondary.isHidden = false
            secondary.title = "Cancel Sign-in"
            secondary.toolTip = "Stops this sign-in. Nothing is sent."
        case .offline:
            status.stringValue = "Unable to connect"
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
        if let claude = tutor.claude, state != .disabled {
            primary.title = claude.hasKey ? "Change API key…" : "Set up Claude…"
            primary.toolTip = "Show how to create and verify a Claude workspace key."
            primary.isHidden = false
            primary.isEnabled = !claude.isBusy
            secondary.isHidden = !claude.hasKey && state != .offline
            secondary.title = "Remove key"
            secondary.toolTip = "Remove the Claude API key from this Mac’s keychain."
            secondary.isEnabled = !claude.isChecking
            switch state {
            case .connected:
                status.stringValue = "Key verified"
                detail.stringValue = "Connected to Claude using the saved API key."
            case .restoring:
                status.stringValue = "Checking Claude API key…"
                detail.stringValue = ""
            case .offline:
                status.stringValue = "Unable to connect"
                detail.stringValue = claude.failure?.localizedDescription ?? ClaudeFailure.connection.localizedDescription
                primary.title = "Retry"
                primary.toolTip = "Check the saved Claude API key again."
                secondary.title = "Change API key…"
                secondary.toolTip = "Set up a different Claude API key."
            default:
                status.stringValue = claude.hasKey ? "Check Claude API key" : "API key needed"
                detail.stringValue = claude.failure?.localizedDescription ?? "Use a developer key from Claude Console. No subscription sign-in is required."
            }
        }
        if state != .disabled {
            var lines = [policy.explanation]
            if provider == .copilot {
                if state == .signedOut { detail.stringValue = "Sign in with your Microsoft 365 work or school account. Your draft is kept." }
                if policy.registration == .preview { lines.append("StatsDirect Ltd preview. Only accounts in this tenant can sign in.") }
                if state == .signedOut || state == .offline, let error = tutor.connectionError { lines.append(error) }
            }
            lines.append(detail.stringValue)
            detail.stringValue = lines.filter { !$0.isEmpty }.joined(separator:"\n")
        }
        let modelsAvailable = state == .connected && provider == .chatGPT
        if modelsAvailable { readModelAndAllowance(snapshot) } else { reads = nil }
        refreshModelAndAllowance(snapshot, connected: modelsAvailable)
        if let claude = tutor.claude, !claude.models.isEmpty, !claude.isChecking {
            modelRow.isHidden = false
            modelLoading.isHidden = true
            modelPopup.isHidden = false
            modelPopup.isEnabled = !claude.isBusy
            modelPopup.removeAllItems()
            for model in claude.models {
                let item = NSMenuItem(title:model.title,action:nil,keyEquivalent:"")
                item.representedObject = model.id
                item.toolTip = model.id
                modelPopup.menu?.addItem(item)
            }
            modelPopup.selectItem(at:claude.models.firstIndex(where:{ $0.id == claude.selected?.id }) ?? -1)
        }
        var activity = [String]()
        if state == .restoring { activity.append(status.stringValue) }
        if reads?.modelsPending == true { activity.append(modelLoading.stringValue) }
        if reads?.allowancePending == true { activity.append(allowance.stringValue) }
        showProgress(activity.joined(separator: " "))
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

    private func showProgress(_ activity: String) {
        progress.setAccessibilityLabel(activity)
        if !activity.isEmpty {
            if progress.isHidden { progress.isHidden = false; progress.startAnimation(nil) }
        } else {
            progress.stopAnimation(nil)
            progress.isHidden = true
        }
    }

    private func refreshModelAndAllowance(_ snapshot: AIConnectionSnapshot, connected: Bool) {
        let loadingModels = reads?.modelsPending == true
        modelRow.isHidden = !connected
        modelLoading.isHidden = !loadingModels
        modelPopup.isHidden = loadingModels
        modelPopup.isEnabled = connected && !loadingModels
        let current = connected && chatGPT.allowance != reads?.unconfirmedAllowance ? chatGPT.allowance : nil
        let lines = (current?.windows ?? []).map { AIConnectionText.allowanceLine($0.window) }
        allowance.stringValue = reads?.allowancePending == true ? "Checking allowance…" : lines.joined(separator: "\n")
        allowanceRow.isHidden = allowance.stringValue.isEmpty
        allowance.setAccessibilityValue(allowance.stringValue)
        modelNote.stringValue = connected ? chatGPT.modelNotice ?? "" : ""
        modelNote.isHidden = modelNote.stringValue.isEmpty
        refreshEffort(connected: connected, loading: loadingModels)
        guard connected, !loadingModels else { return }
        let provider = snapshot.provider, chosen = AIModelPreference.chosen, listed = chatGPT.models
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
    }

    private func readModelAndAllowance(_ snapshot: AIConnectionSnapshot) {
        guard window.isVisible, let recipient = snapshot.recipient, recipient != reads?.recipient else { return }
        // Neither response depends on the other. Bind completions to this opening and account so that a
        // delayed answer after Sign Out or Switch Account cannot finish a new account's progress.
        let request = AccountReads(recipient)
        reads = request
        Task { @MainActor [weak self] in
            guard let self, reads === request else { return }
            if tutor.recipient == recipient { await chatGPT.refreshModels() }
            request.modelsPending = false
            if reads === request, window.isVisible { refresh() }
        }
        Task { @MainActor [weak self] in
            guard let self, reads === request else { return }
            if tutor.recipient == recipient {
                // A failure leaves the tutor's cache intact. Don't present that older allowance as a new reading.
                let previous = chatGPT.allowance
                if !(await chatGPT.refreshAllowance()) { request.unconfirmedAllowance = previous }
            }
            request.allowancePending = false
            if reads === request, window.isVisible { refresh() }
        }
    }

    /// A change applies from the next question, with no confirmation. The first entry is the provider's default: nothing saved.
    @objc private func modelChanged() {
        guard modelPopup.isEnabled else { return }
        if let client = tutor.claude {
            guard let id = modelPopup.selectedItem?.representedObject as? String else { return }
            do { try client.choose(id); message.stringValue = "" }
            catch { message.stringValue = error.localizedDescription }
            refresh()
            return
        }
        guard tutor.isChatGPT else { return }
        if let id = modelPopup.selectedItem?.representedObject as? String, let title = modelPopup.selectedItem?.title {
            chatGPT.chooseModel((id, title))
        } else { chatGPT.chooseModel(nil) }
        refresh()
    }

    private func refreshEffort(connected: Bool, loading: Bool) {
        let model = connected && !loading ? chatGPT.effortModel : nil
        let available = (model?.efforts.count ?? 0) > 1
        if !available { expanded = false }
        advancedSlot.isHidden = !available && !loading
        advanced.isHidden = !available
        advanced.isEnabled = available
        advanced.image = NSImage(systemSymbolName: expanded ? "chevron.down" : "chevron.right", accessibilityDescription: nil)
        advanced.setAccessibilityExpanded(expanded)
        effortRow.isHidden = !expanded
        effortPopup.isEnabled = expanded
        effortPopup.removeAllItems()
        guard expanded, let model else { return }
        let selected = chatGPT.selectedEffort
        effortPopup.addItem(withTitle: model.defaultEffortTitle)
        effortPopup.lastItem?.toolTip = "Follow the model’s recommended reasoning effort, even if it changes."
        for option in model.efforts {
            let item = NSMenuItem(title: option.title, action: nil, keyEquivalent: "")
            item.representedObject = option.id
            item.toolTip = option.help
            effortPopup.menu?.addItem(item)
            if option.id == selected { effortPopup.select(item) }
        }
        effortPopup.toolTip = effortPopup.selectedItem?.toolTip
        effortPopup.setAccessibilityHelp(effortPopup.toolTip)
    }

    @objc private func toggleAdvanced() {
        guard advanced.isEnabled else { return }
        expanded.toggle()
        refresh()
    }

    @objc private func effortChanged() {
        guard effortPopup.isEnabled, reads?.recipient == tutor.recipient else { return }
        chatGPT.chooseEffort(effortPopup.selectedItem?.representedObject as? String)
        refresh()
    }

    @objc private func providerChanged() {
        guard let id = providerPopup.selectedItem?.representedObject as? String, let provider = AIProvider.named(id) else { return }
        guard !tutor.policy.locked, !tutor.policy.blocked, !viewer.openingTutorConnection, provider != tutor.provider else {
            refresh()
            return
        }
        reads = nil
        message.stringValue = ""
        expanded = false
        tutor.select(provider)
        // Selecting a provider may restore a saved connection. Installation
        // and interactive sign-in always require their own explicit button.
        if tutor.runtime?.isInstalled != false { connect(.check) }
        refresh()
    }

    @objc private func primaryAction() {
        message.stringValue = ""
        if tutor.provider == .claude, let client = tutor.claude {
            if tutor.snapshot().state == .offline { connect(.check) }
            else { claudeSetup.present(for:client) }
            return
        }
        switch tutor.snapshot().state {
        case .signedOut: connect(tutor.connectionError == nil ? .signIn : .signInAgain)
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
        if tutor.provider == .claude, let client = tutor.claude {
            if tutor.snapshot().state == .offline { claudeSetup.present(for:client) }
            else {
                let alert = NSAlert()
                let expected = client.observedVersion
                alert.messageText = "Remove the Claude API key from this Mac?"
                alert.informativeText = "The key stays active in Claude Console. You will need to enter a key to use Claude here again."
                alert.addButton(withTitle:"Remove key")
                alert.addButton(withTitle:"Cancel")
                alert.beginSheetModal(for:window) { [weak self] result in
                    guard let self, result == .alertFirstButtonReturn, self.tutor.claude === client else { return }
                    guard client.observedVersion == expected else {
                        self.message.stringValue = ClaudeFailure.changed.localizedDescription
                        self.refresh()
                        return
                    }
                    do { try client.remove() } catch { self.message.stringValue = error.localizedDescription }
                    self.refresh()
                }
            }
            return
        }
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

    private func checkAccount() async -> Bool {
        do { try await tutor.refreshAccount(); return true }
        catch {
            // The offline state already explains Retry. Avoid a second instruction to open this same window.
            // Keep local component repair instructions and specific service failures.
            if let failure = error as? ChatGPTTutor.Failure, failure.kind == nil { message.stringValue = "" }
            else if window.isVisible || viewer.openingTutorConnection { message.stringValue = error.localizedDescription }
            return false
        }
    }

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
        let selected = tutor.policy
        viewer.openingTutorConnection = true
        refresh()
        Task { @MainActor [weak self] in
            guard let self else { return }
            defer { viewer.openingTutorConnection = false; refresh(); viewer.connectionChanged() }
            guard selected == tutor.policy else { return }
            if let runtime = tutor.runtime {
                guard await runtime.ensureAvailable() else {
                    message.stringValue = TutorPolicy.disabled ? AIConnectionText.disabledHelp : "AI setup cancelled. Your drafts are kept."
                    if showUnlessConnected { show() }
                    return
                }
            }
            guard selected == tutor.policy, !TutorPolicy.disabled else { return }
            if attempt != .signInAgain {
                guard await checkAccount() else {
                    if showUnlessConnected { show() }
                    return
                }
                guard selected == tutor.policy, tutor.account == nil else { return }
                guard attempt == .signIn else { if showUnlessConnected { show() }; return }
            }
            do {
                let url = try await tutor.signIn()
                guard selected == tutor.policy, tutor.loginURL == url else { return }
                if !openBrowser(url) { throw ChatGPTTutor.Failure(message: "The browser could not open. Choose Open Browser in AI Options.") }
                message.stringValue = "Finish signing in in your browser. Nothing is sent when sign-in finishes."
            } catch { message.stringValue = error.localizedDescription }
        }
    }

    private func confirmSwitch() {
        let provider = tutor.provider, original = tutor.recipient
        let alert = NSAlert()
        alert.messageText = "Switch \(provider.name) account?"
        alert.informativeText = "StatsDirect signs out of \(provider.name) on this computer, then opens sign-in in your browser. " + Self.switching
        alert.addButton(withTitle: "Switch Account"); alert.addButton(withTitle: "Cancel")
        alert.beginSheetModal(for: window) { [weak self] response in
            guard let self, response == .alertFirstButtonReturn else { return }
            Task { @MainActor in
                guard self.tutor.provider == provider, self.tutor.recipient == original else { return }
                do { try await self.tutor.signOut() } catch { self.message.stringValue = error.localizedDescription; self.refresh(); return }
                self.connect(.signIn)
            }
        }
    }

    func windowWillClose(_ notification: Notification) {
        if window.attachedSheet != nil { claudeSetup.closeIfChanged(nil) }
        expanded = false
        showProgress("")
        message.stringValue = ""; chatGPT.modelNotice = nil
    }
}

@MainActor extension Viewer {
    @objc func openAIOptions() { aiOptions.show() }

    /// A pane's connection control: Set up and Retry check the saved sign-in at once and open AI Options only if that check
    /// does not end connected; the other states open AI Options. Nothing is sent and no browser opens from here.
    func useMyAI() {
        if aiService.provider == .claude { openAIOptions(); return }
        switch aiService.snapshot().state {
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
        if let current = aiService.recipient {
            if current != connectedAIRecipient {
                let another = lastAIRecipient.map { $0 != current } ?? false
                connectedAIRecipient = current; lastAIRecipient = current
                if another { aiRecipientEnded() }
            }
        } else if connectedAIRecipient != nil, aiService.snapshot().state == .signedOut ||
                    (aiService.provider == .claude && aiService.snapshot().state == .setup) {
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
    func aiRecipientEnded() {
        aiSharing.revoke(); scriptAI.sharingWithdrawn(); worksheetAI?.recipientEnded()
        // Learning's tutor context goes back to the lessons only (Windows: SourceId "__none__"): a document goes to the next
        // account only when it is chosen and confirmed again.
        for doc in documents where doc.kind == "learn" { doc.learningSourceID = "__none__"; refreshLearningWorkspace(doc) }
    }
}
