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
    static let loadingModels = "Loading available models…"
    let modelLoading = NSTextField(labelWithString: AIOptionsWindow.loadingModels)
    let modelNote = NSTextField(wrappingLabelWithString: "")
    let advanced = NSButton(title: "Advanced", target: nil, action: nil)
    let effortPopup = NSPopUpButton(frame: .zero, pullsDown: false)
    private let advancedSlot = NSView()
    private var effortRow = NSStackView()
    private var expanded = false
    let allowance = NSTextField(wrappingLabelWithString: "")
    private var modelRow = NSStackView(), allowanceRow = NSStackView()
    private var focusWatch: NSKeyValueObservation?
    /// Where nobody has set up Microsoft Copilot, how to ask for it (CopilotSetupRequest). Nothing here contacts a provider.
    let requestBlock = NSStackView()
    private let requestButtons = NSStackView()
    let emailIT = NSButton(title: "Email IT…", target: nil, action: nil)
    let copyRequest = NSButton(title: "Copy request", target: nil, action: nil)
    let setupGuide = NSButton(title: "IT setup guide", target: nil, action: nil)
    let requestResult = NSTextField(wrappingLabelWithString: "")
    let requestText = NSTextField(wrappingLabelWithString: CopilotSetupRequest.text)
    /// The same guide beside the explanation of an incomplete or invalid policy, where there is nothing to request.
    let policyGuide = NSButton(title: "IT setup guide", target: nil, action: nil)
    /// The picker shows Microsoft Copilot where the organisation has not set it up: the window holds the request for IT, and the
    /// provider chosen before stays in use. Nothing about it is saved, so the window opens on the provider in use (Windows 5.4.15).
    private(set) var asking = false
    /// Said below the request: which provider is still chosen.
    let inUse = NSTextField(wrappingLabelWithString: "")
    /// What the window says about the action that just failed. It stands out while it is shown: a user took a refused Continue
    /// with Google for a button that did nothing (22 December 2026, Windows 5.4.14).
    private(set) var failed: String?
    /// Windows' colour on a light window. A dark window needs a lighter red to be read, and with Increase contrast the reason
    /// is in the strongest text colour, as Windows leaves it in the text colour in high contrast.
    static let failedAction = NSColor(name: nil) { appearance in
        let dark = appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
        if NSWorkspace.shared.accessibilityDisplayShouldIncreaseContrast { return dark ? .white : .black }
        return dark ? NSColor(srgbRed: 1, green: 105.0 / 255, blue: 97.0 / 255, alpha: 1) : NSColor(srgbRed: 176.0 / 255, green: 0, blue: 32.0 / 255, alpha: 1)
    }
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
    static let sharing = "Signing in shares none of your StatsDirect work. To see which provider and account will receive your question, hover over Send or move keyboard focus to it. Send shares your question and usually recent messages from the same conversation. Learning also includes relevant learning options and course excerpts. You choose and confirm which documents to share. Worksheet AI automatically shares the unchanged public Example workbook, but asks before it first reads a report. After you switch providers or accounts, confirm sharing again. Leave out information that could identify anyone."
    static let switching = "Your conversations and learning record stay on this computer when you switch provider or account or sign out. They are not sent to another account."

    /// For Claude and Copilot, which have none of StatsDirect's tools: the same words as Windows (frmAIOptions).
    static let claudeUse = "Claude uses a workspace API key. Anthropic bills API usage separately from Claude chat. Check credits and spending limits in Claude Console."
    /// For Google Gemini: the same words as Windows (frmAIOptions, 5.4.13), with the Mac's account and its size of download.
    static let geminiUse = "Google Gemini works through the Antigravity CLI, a program from Google. If it is not installed for your Mac account, Continue with Google first downloads it from Google, about 110 MB, and installs it. If you are 18 or over, sign in with a free personal Google account. Continue with Google opens your usual browser. No API key or billing setup is needed. Google’s usage limits apply."
    static let geminiPrivacy = "Google may review what you share and the replies to improve its services. Disconnect ends the StatsDirect connection. Google may keep you signed in."
    static let documentSharing = "Send includes your question and recent chat. Learning can add course material. You choose which documents to share. Workbook sharing includes selected cells and headings. Leave out identifying information."
    static let documentPrivacy = "Worksheet AI shares the unchanged public Example workbook automatically and asks before reading a report. Switching account or provider clears sharing permissions and keeps previous messages local."
    private static func notes(_ provider: AIProvider) -> [String] {
        switch provider {
        case .gemini: return [geminiUse, AIConnectionText.geminiDocuments + " " + AIConnectionText.snapshotWorkbooks, geminiPrivacy]
        case .claude: return [claudeUse, documentSharing, documentPrivacy]
        case .copilot: return [AIConnectionText.copilotContext, documentSharing, documentPrivacy]
        default: return [accountUse, sharing, switching]
        }
    }
    private func list(_ providers: [AIProvider]) {
        guard providerPopup.itemArray.compactMap({ $0.representedObject as? String }) != providers.map(\.id) else { return }
        providerPopup.removeAllItems()
        for provider in providers {
            providerPopup.addItem(withTitle: provider.optionTitle)
            providerPopup.lastItem?.representedObject = provider.id
        }
    }

    init(viewer: Viewer) {
        self.viewer = viewer
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 520, height: 420), styleMask: [.titled, .closable, .resizable],
                          backing: .buffered, defer: true)
        super.init()
        window.title = "AI Options"
        window.isReleasedWhenClosed = false
        window.delegate = self
        window.identifier = NSUserInterfaceItemIdentifier("ai-options-window")
        // Wide enough for the longest provider name, "Google Gemini (via Antigravity)", beside its label.
        window.contentMinSize = NSSize(width: 380, height: 300)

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
        list(viewer.aiService.policy.offered)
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
        inUse.identifier = NSUserInterfaceItemIdentifier("ai-options-in-use")
        inUse.isHidden = true
        message.textColor = .secondaryLabelColor
        primary.identifier = NSUserInterfaceItemIdentifier("ai-options-primary")
        secondary.identifier = NSUserInterfaceItemIdentifier("ai-options-secondary")
        primary.target = self; primary.action = #selector(primaryAction)
        secondary.target = self; secondary.action = #selector(secondaryAction)
        primary.bezelStyle = .rounded; secondary.bezelStyle = .rounded
        done.bezelStyle = .rounded; done.keyEquivalent = "\r"
        done.target = self; done.action = #selector(closeWindow)
        done.identifier = NSUserInterfaceItemIdentifier("ai-options-done")
        policyGuide.bezelStyle = .rounded
        policyGuide.identifier = NSUserInterfaceItemIdentifier("ai-options-policy-guide")
        policyGuide.target = self; policyGuide.action = #selector(openSetupGuide)
        let actions = NSStackView(views: [primary, secondary, policyGuide])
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

        buildRequestBlock()
        let stack = NSStackView(views: [headingRow, providerRow, requestBlock, inUse, status, detail, modelRow, modelNote, advancedSlot, effortRow,
                                       allowanceRow, actions, message] + notes)
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 10
        stack.setCustomSpacing(16, after: providerRow)
        stack.setCustomSpacing(16, after: requestBlock)
        stack.setCustomSpacing(16, after: message)
        stack.translatesAutoresizingMaskIntoConstraints = false
        // Done stays in view. The rest scrolls when the screen is too short for it, as with a display set to larger text.
        let content = NSView(), page = AIOptionsPage(), scroll = NSScrollView()
        page.addSubview(stack)
        scroll.documentView = page
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.drawsBackground = false
        scroll.automaticallyAdjustsContentInsets = false
        for view in [page, scroll, bottom] { view.translatesAutoresizingMaskIntoConstraints = false }
        content.addSubview(scroll); content.addSubview(bottom)
        window.contentView = content
        let whole = scroll.heightAnchor.constraint(equalTo: page.heightAnchor)
        whole.priority = .init(NSLayoutConstraint.Priority.windowSizeStayPut.rawValue - 10)
        NSLayoutConstraint.activate([
            scroll.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            scroll.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            scroll.topAnchor.constraint(equalTo: content.topAnchor),
            scroll.bottomAnchor.constraint(equalTo: bottom.topAnchor, constant: -10),
            bottom.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 20),
            bottom.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -20),
            bottom.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: -16),
            page.leadingAnchor.constraint(equalTo: scroll.contentView.leadingAnchor),
            page.trailingAnchor.constraint(equalTo: scroll.contentView.trailingAnchor),
            page.topAnchor.constraint(equalTo: scroll.contentView.topAnchor),
            stack.leadingAnchor.constraint(equalTo: page.leadingAnchor, constant: 20),
            stack.trailingAnchor.constraint(equalTo: page.trailingAnchor, constant: -20),
            stack.topAnchor.constraint(equalTo: page.topAnchor, constant: 18),
            stack.bottomAnchor.constraint(lessThanOrEqualTo: page.bottomAnchor),
            whole,
        ])
        focusWatch = window.observe(\.firstResponder) { [weak page] window, _ in
            MainActor.assumeIsolated {
                guard let page, let view = window.firstResponder as? NSView, view.isDescendant(of: page) else { return }
                view.scrollToVisible(view.bounds.insetBy(dx: 0, dy: -6))
            }
        }
        for view in [requestBlock, inUse, status, detail, modelNote, message] + notes {
            view.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        }
        allowanceRow.widthAnchor.constraint(lessThanOrEqualTo: stack.widthAnchor).isActive = true
        modelRow.widthAnchor.constraint(lessThanOrEqualTo: stack.widthAnchor).isActive = true
        modelPopup.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        effortRow.widthAnchor.constraint(lessThanOrEqualTo: stack.widthAnchor).isActive = true
        effortPopup.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        for field in [inUse, status, detail, modelNote, allowance, message] + notes { field.setContentCompressionResistancePriority(.required, for: .vertical) }
    }

    private func buildRequestBlock() {
        // The picker names Microsoft Copilot while the request shows, so the block has no heading of its own.
        let text = NSTextField(wrappingLabelWithString: CopilotSetupRequest.explanation)
        text.identifier = NSUserInterfaceItemIdentifier("ai-options-request-explanation")
        for (button, name, help, action) in [
            (emailIT, "email", "Opens an email for you to address, check and send. StatsDirect sends nothing.", #selector(emailRequest)),
            (copyRequest, "copy", "Copies the request, to paste into a support ticket.", #selector(copyRequestText)),
            (setupGuide, "guide", "Opens the instructions for IT in StatsDirect Help.", #selector(openSetupGuide))
        ] {
            button.identifier = NSUserInterfaceItemIdentifier("ai-options-request-" + name)
            button.bezelStyle = .rounded
            button.target = self; button.action = action
            button.toolTip = help
            button.setAccessibilityHelp(help)
            // A narrow window puts the buttons one below another (arrangeRequestButtons), so they must not hold it open.
            button.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
            requestButtons.addArrangedSubview(button)
        }
        policyGuide.toolTip = setupGuide.toolTip
        policyGuide.setAccessibilityHelp(setupGuide.toolTip)
        requestButtons.spacing = 8
        requestResult.identifier = NSUserInterfaceItemIdentifier("ai-options-request-result")
        requestText.identifier = NSUserInterfaceItemIdentifier("ai-options-request-text")
        requestText.isSelectable = true
        requestText.setAccessibilityLabel("Request to IT")
        requestResult.isHidden = true; requestText.isHidden = true
        requestBlock.identifier = NSUserInterfaceItemIdentifier("ai-options-request")
        requestBlock.orientation = .vertical
        requestBlock.alignment = .leading
        requestBlock.spacing = 6
        requestBlock.setAccessibilityRole(.group)
        requestBlock.setAccessibilityLabel(AIProvider.copilot.optionTitle)
        for view in [text, requestButtons, requestResult, requestText] { requestBlock.addArrangedSubview(view) }
        for field in [text, requestResult, requestText] {
            field.widthAnchor.constraint(equalTo: requestBlock.widthAnchor).isActive = true
            field.setContentCompressionResistancePriority(.required, for: .vertical)
        }
        requestButtons.widthAnchor.constraint(lessThanOrEqualTo: requestBlock.widthAnchor).isActive = true
    }

    private func arrangeRequestButtons() {
        let buttons = requestButtons.arrangedSubviews
        let width = buttons.reduce(0) { $0 + $1.intrinsicContentSize.width } + requestButtons.spacing * CGFloat(buttons.count - 1)
        let narrow = width > window.contentLayoutRect.width - 40
        requestButtons.orientation = narrow ? .vertical : .horizontal
        requestButtons.alignment = narrow ? .leading : .centerY
    }
    func windowDidResize(_ notification: Notification) { arrangeRequestButtons() }

    private var tutor: AIService { viewer.aiService }
    private var chatGPT: ChatGPTTutor { viewer.chatGPTTutor }
    /// Opens the provider's sign-in page in the user's browser. Tests record it instead, so that none opens a real page.
    var openBrowser: (URL) -> Bool = { NSWorkspace.shared.open($0) }
    /// The set-up window of Google's Antigravity CLI, which Continue with Google opens when the CLI has to be got.
    let geminiSetup = AntigravitySetupWindow()
    /// Hands the draft to the user's email app, and the request to the clipboard. Tests record them instead.
    var openEmail: (URL) -> Bool = { NSWorkspace.shared.open($0) }
    var copyText: (String) -> Bool = { NSPasteboard.general.clearContents(); return NSPasteboard.general.setString($0, forType: .string) }

    func show() {
        if !window.isVisible, !checkingOnOpen, reads?.pending != true {
            reads = nil
            // Set the state before the first draw. An opening never downloads a component or opens a browser.
            if !TutorPolicy.disabled, !tutor.policy.needsChoice, !viewer.openingTutorConnection, tutor.loginID == nil,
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
        if tutor.policy.needsChoice { window.makeFirstResponder(providerPopup) }
    }

    func refresh() {
        let checking = checkingOnOpen || (reads == nil && tutor.isCheckingAccount)
        let snapshot = tutor.snapshot(checking: checking || (viewer.openingTutorConnection && tutor.account == nil && tutor.loginID == nil))
        // A cached identity may be from a different account. Wait for this opening's check before showing its details.
        let state: AIConnectionState = checking && snapshot.state == .connected ? .restoring : snapshot.state
        let provider = snapshot.provider
        let policy = tutor.policy
        // The request no longer applies once IT has set Copilot up, fixed a provider or turned online AI off.
        if asking && !policy.asksForCopilot { asking = false }
        if window.attachedSheet != nil { claudeSetup.closeIfChanged(tutor.claude) }
        if tutor.gemini == nil { geminiSetup.shutdown() }
        list(policy.offered)
        let chosen: String? = asking ? AIProvider.copilot.id : policy.needsChoice ? nil : provider.id
        let place: Int? = chosen.flatMap { id in providerPopup.itemArray.firstIndex { $0.representedObject as? String == id } }
        providerPopup.selectItem(at: place ?? -1)
        providerPopup.isEnabled = !policy.locked && !policy.blocked && !viewer.openingTutorConnection
        providerPopup.setAccessibilityHelp(policy.explanation.isEmpty ? providerPopup.toolTip : policy.explanation)
        for (paragraph, text) in zip(paragraphs, Self.notes(provider)) { paragraph.stringValue = text }
        requestBlock.isHidden = !asking
        if requestBlock.isHidden { requestResult.stringValue = ""; requestText.isHidden = true }
        requestResult.isHidden = requestResult.stringValue.isEmpty
        policyGuide.isHidden = !policy.invalidConfiguration
        arrangeRequestButtons()
        if asking { showRequestAlone(policy, provider); return }
        inUse.isHidden = true
        status.isHidden = false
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
        if provider == .gemini, state != .disabled {
            configureGoogleConnection(state)
        }
        if let claude = tutor.claude, state != .disabled {
            primary.title = state == .offline ? AIConnectionText.retry : claude.hasKey ? "Change API key…" : "Set up Claude…"
            primary.toolTip = AIConnectionText.controlHelp(snapshot)
            primary.isHidden = state == .restoring
            primary.isEnabled = !claude.isBusy
            secondary.isHidden = !claude.hasKey || state == .restoring
            secondary.title = "Remove key"
            secondary.toolTip = "Forget this key in StatsDirect. To revoke it, use Claude Console."
            secondary.isEnabled = !claude.isChecking
            if state == .connected { status.stringValue = "Key verified" }
            if state == .signedOut { status.stringValue = claude.hasKey ? "Key not verified" : "No API key" }
            // Why, when a check failed, below what to do about it.
            detail.stringValue = [AIConnectionText.controlHelp(snapshot), state == .connected || state == .restoring ? nil : claude.failure?.localizedDescription]
                .compactMap { $0 }.joined(separator: "\n")
        }
        if policy.needsChoice {
            detail.stringValue = AIProviderPolicy.copilotNotSetUp + " Choose a provider above."
            primary.isHidden = true
        }
        if state != .disabled {
            var lines = [policy.explanation]
            if provider == .copilot {
                if state == .signedOut { detail.stringValue = AIConnectionText.controlHelp(snapshot) }
                if state == .signedOut || state == .offline, let error = tutor.connectionError { lines.append(error) }
            }
            lines.append(detail.stringValue)
            detail.stringValue = lines.filter { !$0.isEmpty }.joined(separator:"\n")
        }
        let modelsAvailable = state == .connected && provider == .chatGPT
        if modelsAvailable { readModelAndAllowance(snapshot) } else { reads = nil }
        refreshModelAndAllowance(snapshot, connected: modelsAvailable)
        // Google Gemini has one model and no choice of it: its name is shown, as on Windows.
        modelLoading.stringValue = Self.loadingModels
        if let name = tutor.gemini?.modelName, state == .connected {
            modelRow.isHidden = false
            modelPopup.isHidden = true
            modelLoading.isHidden = false
            modelLoading.stringValue = name
        }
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
            modelNote.stringValue = claude.modelNotice ?? ""
            modelNote.isHidden = modelNote.stringValue.isEmpty
        }
        // Claude's levels come with its model list: Advanced is shown only for a model that offers two or more, as on Windows.
        if let claude = tutor.claude {
            refreshEffort(state == .connected && !claude.isChecking ? claude.effortModel : nil, selected: claude.selectedEffort,
                          loading: false, enabled: !claude.isBusy, defaultHelp: "Use the level Claude sets for this model, even if it changes.")
        }
        // Google's program reports the levels of its one model (Windows 5.4.22).
        if let gemini = tutor.gemini {
            refreshEffort(state == .connected ? gemini.effortModel : nil, selected: gemini.selectedEffort,
                          loading: false, enabled: !gemini.isBusy, defaultHelp: GeminiText.followGoogle)
        }
        var activity = [String]()
        if state == .restoring || (provider == .gemini && state == .signingIn) { activity.append(status.stringValue) }
        if reads?.modelsPending == true { activity.append(modelLoading.stringValue) }
        if reads?.allowancePending == true { activity.append(allowance.stringValue) }
        showProgress(activity.joined(separator: " "))
        detail.isHidden = detail.stringValue.isEmpty
        message.isHidden = message.stringValue.isEmpty
        for paragraph in paragraphs { paragraph.isHidden = snapshot.state == .disabled || policy.needsChoice }
        done.title = snapshot.state == .disabled ? "Close" : "Done"
        status.setAccessibilityValue(status.stringValue)
        for button in [primary, secondary] {
            button.setAccessibilityHelp(button.toolTip)
            button.isEnabled = button.isEnabled && !(viewer.openingTutorConnection && snapshot.state != .signingIn)
        }
        markFailedAction()
        fitWindow()
    }

    /// The window grows to hold what it shows, as far as the screen allows. It never shrinks: its size is the user's.
    private func fitWindow() {
        guard let content = window.contentView, window.isVisible else { return }
        content.layoutSubtreeIfNeeded()
        let screen = window.screen?.visibleFrame
        let height = min(content.fittingSize.height, screen.map { $0.height - (window.frame.height - content.frame.height) } ?? .infinity)
        if height > content.frame.height {
            window.setContentSize(NSSize(width: content.frame.width, height: height))
            if let screen, window.frame.minY < screen.minY { window.setFrameOrigin(NSPoint(x: window.frame.minX, y: screen.minY)) }
        }
    }

    /// While the picker shows Microsoft Copilot where the organisation has not set it up, the window holds the request for IT
    /// and Done. Every other row and button belongs to the provider that is still in use, and waits out of sight (Windows 5.4.15).
    private func showRequestAlone(_ policy: AIProviderPolicy, _ provider: AIProvider) {
        let rest: [NSView] = [status, detail, modelRow, modelNote, advancedSlot, effortRow, allowanceRow, primary, secondary, policyGuide, message] + paragraphs
        let focus = window.firstResponder as? NSView
        let leaves: Bool = focus.map { view in rest.contains { view.isDescendant(of: $0) } } ?? false
        for view in rest { view.isHidden = true }
        // The next look at the provider in use starts its progress indicator afresh.
        showProgress("")
        inUse.stringValue = policy.needsChoice ? CopilotSetupRequest.noneChosen : CopilotSetupRequest.stillUses(provider.name)
        inUse.isHidden = false
        // The way back to the provider in use is always open.
        providerPopup.isEnabled = true
        providerPopup.setAccessibilityHelp(CopilotSetupRequest.explanation)
        done.title = "Done"
        if leaves { window.makeFirstResponder(done) }
        fitWindow()
    }

    /// The reason for the failure of an action that a button of this window started, on the message line.
    private func fail(_ reason: String) {
        message.stringValue = reason
        failed = reason.isEmpty ? nil : reason
    }

    /// A new action starts: what the last one said is gone.
    private func clearMessage() {
        message.stringValue = ""
        failed = nil
    }

    /// The reason for the action that just failed stands out, on the message line or among the connection's own lines.
    private func markFailedAction() {
        let strong = Self.failedAction
        message.textColor = failed != nil && message.stringValue == failed ? strong : .secondaryLabelColor
        let text = detail.stringValue
        guard let failed, let found = text.range(of: failed) else { return }
        let font = detail.font ?? NSFont.systemFont(ofSize: NSFont.systemFontSize)
        let shown = NSMutableAttributedString(string: text, attributes: [.font: font, .foregroundColor: NSColor.labelColor])
        shown.addAttribute(.foregroundColor, value: strong, range: NSRange(found, in: text))
        detail.attributedStringValue = shown
    }

    /// Google Gemini as Windows' AI Options has it: one button, Continue with Google… or Disconnect, Cancel Sign-in while Google's
    /// page is open, and the connection's own reason when there is none.
    private func configureGoogleConnection(_ state: AIConnectionState) {
        switch state {
        case .signedOut:
            detail.stringValue = tutor.connectionError ?? AIConnectionText.controlHelp(tutor.snapshot())
            primary.title = "Continue with Google…"
            primary.toolTip = "Opens Google sign-in in your browser, unless a saved sign-in connects without it. No question or document is sent."
            // The Antigravity CLI is missing: Google's page with the steps for installing it is one click away (Windows 5.4.13).
            if tutor.connectionError == GeminiText.missing {
                secondary.isHidden = false
                secondary.title = GeminiText.getCLI
                secondary.toolTip = GeminiText.getCLIHelp
            }
        case .signingIn:
            primary.isHidden = true
        case .connected:
            primary.title = "Disconnect"
            primary.toolTip = "Ends the connection and removes the saved Google sign-in from this computer. Conversations and learning records stay here."
            secondary.isHidden = true
        case .setup, .offline, .restoring, .disabled: break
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
        if tutor.claude == nil, tutor.gemini == nil {
            refreshEffort(connected && !loadingModels ? chatGPT.effortModel : nil, selected: chatGPT.selectedEffort, loading: loadingModels,
                          defaultHelp: "Follow the model’s recommended reasoning effort, even if it changes.")
        }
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
        guard modelPopup.isEnabled, tutor.gemini == nil else { return }
        if let client = tutor.claude {
            guard let id = modelPopup.selectedItem?.representedObject as? String else { return }
            do { try client.choose(id); clearMessage() }
            catch { fail(error.localizedDescription) }
            refresh()
            return
        }
        guard tutor.isChatGPT else { return }
        if let id = modelPopup.selectedItem?.representedObject as? String, let title = modelPopup.selectedItem?.title {
            chatGPT.chooseModel((id, title))
        } else { chatGPT.chooseModel(nil) }
        refresh()
    }

    /// Advanced and its Reasoning effort, for the model in use: ChatGPT's levels, Claude's or Gemini's.
    private func refreshEffort(_ model: AIModel?, selected: String?, loading: Bool, enabled: Bool = true, defaultHelp: String) {
        let available = (model?.efforts.count ?? 0) > 1
        if !available { expanded = false }
        advancedSlot.isHidden = !available && !loading
        advanced.isHidden = !available
        advanced.isEnabled = available
        advanced.image = NSImage(systemSymbolName: expanded ? "chevron.down" : "chevron.right", accessibilityDescription: nil)
        advanced.setAccessibilityExpanded(expanded)
        effortRow.isHidden = !expanded
        effortPopup.isEnabled = expanded && enabled
        effortPopup.removeAllItems()
        guard expanded, let model else { return }
        effortPopup.addItem(withTitle: model.defaultEffortTitle)
        effortPopup.lastItem?.toolTip = defaultHelp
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
        guard effortPopup.isEnabled else { return }
        let level = effortPopup.selectedItem?.representedObject as? String
        if let client = tutor.claude {
            do { try client.chooseEffort(level); clearMessage() }
            catch { fail(error.localizedDescription) }
            refresh()
            return
        }
        if let client = tutor.gemini {
            client.chooseEffort(level)
            clearMessage()
            refresh()
            return
        }
        guard reads?.recipient == tutor.recipient else { return }
        chatGPT.chooseEffort(level)
        refresh()
    }

    @objc private func providerChanged() {
        guard let id = providerPopup.selectedItem?.representedObject as? String, let provider = AIProvider.named(id) else { return }
        // Microsoft Copilot where nobody has set it up: the request for IT shows, and the provider in use stays as it is.
        let ask = provider == .copilot && tutor.policy.asksForCopilot
        if ask || asking {
            asking = ask
            requestResult.stringValue = ""; requestText.isHidden = true
            refresh()
            if ask { return }
        }
        guard !tutor.policy.locked, !tutor.policy.blocked, !viewer.openingTutorConnection, provider != tutor.provider || tutor.policy.needsChoice else {
            refresh()
            return
        }
        reads = nil
        clearMessage()
        expanded = false
        tutor.select(provider)
        // Selecting a provider may restore a saved connection. Installation
        // and interactive sign-in always require their own explicit button.
        if tutor.runtime?.isInstalled != false { connect(.check) }
        refresh()
    }

    @objc private func primaryAction() {
        clearMessage()
        if tutor.provider == .claude, let client = tutor.claude {
            if tutor.snapshot().state == .offline { connect(.check, pressed: true) }
            else { claudeSetup.present(for:client) }
            return
        }
        if tutor.provider == .gemini {
            switch tutor.snapshot().state {
            case .signedOut: connect(.signInAgain, pressed: true)
            case .connected:
                tutor.signOutChosen()
                Task { @MainActor in
                    try? await tutor.signOut()
                    refresh()
                }
            default: break
            }
            refresh()
            return
        }
        switch tutor.snapshot().state {
        case .signedOut: connect(tutor.connectionError == nil ? .signIn : .signInAgain, pressed: true)
        case .setup, .offline: connect(.check, pressed: true)
        case .signingIn:
            if let url = tutor.loginURL, !openBrowser(url) { fail("The browser could not open. Choose Open Browser again.") }
        case .connected: confirmSwitch()
        case .restoring, .disabled: break
        }
        refresh()
    }

    @objc private func secondaryAction() {
        clearMessage()
        if tutor.provider == .claude, let client = tutor.claude {
            do { try client.remove(); message.stringValue = "Claude API key removed from this computer." }
            catch { fail(error.localizedDescription) }
            refresh()
            return
        }
        let state = tutor.snapshot().state
        if tutor.provider == .gemini, state == .signedOut, tutor.connectionError == GeminiText.missing {
            // Google's page with the steps for the Antigravity CLI, in the user's browser, for whoever installs it themselves.
            if let page = URL(string: GeminiText.getStarted), !openBrowser(page) { fail(GeminiText.pageNotOpened) }
            // The message line shows, or goes, with what was just said.
            refresh()
            return
        }
        switch state {
        case .signingIn: Task { @MainActor in await tutor.cancelSignIn(); refresh() }
        case .offline: connect(.signInAgain, pressed: true)
        case .connected:
            tutor.signOutChosen()
            Task { @MainActor in
                do { try await tutor.signOut() } catch { fail(error.localizedDescription) }
                refresh()
            }
        default: break
        }
    }

    @objc private func closeWindow() { window.performClose(nil) }

    // Reading the policy again before each action also brings a window that is out of date up to date.
    @objc private func emailRequest() {
        guard asking, tutor.policy.asksForCopilot else { refresh(); return }
        showRequestResult(openEmail(CopilotSetupRequest.draft) ? "" : "Couldn’t open your email app. Use Copy request to paste this into a support ticket.")
    }

    @objc private func copyRequestText() {
        guard asking, tutor.policy.asksForCopilot else { refresh(); return }
        let copied = copyText(CopilotSetupRequest.text)
        showRequestResult(copied ? "Request copied" : "Couldn’t copy the request. Select the text below for your support ticket.", withText: !copied)
    }

    @objc private func openSetupGuide() {
        let policy = tutor.policy
        guard asking && policy.asksForCopilot || policy.invalidConfiguration else { refresh(); return }
        viewer.openHelp(viewer.root.appendingPathComponent(CopilotSetupRequest.guide), title: CopilotSetupRequest.guideTitle)
    }

    private func showRequestResult(_ text: String, withText: Bool = false) {
        requestResult.stringValue = text
        requestText.isHidden = !withText
        refresh()
        guard !text.isEmpty else { return }
        NSAccessibility.post(element: window, notification: .announcementRequested,
                             userInfo: [.announcement: text, .priority: NSAccessibilityPriorityLevel.high.rawValue])
    }

    private func checkAccount(pressed: Bool = false) async -> Bool {
        do { try await tutor.refreshAccount(); return true }
        catch {
            // The offline state already explains Retry. Avoid a second instruction to open this same window.
            // Keep local component repair instructions and specific service failures.
            if let failure = error as? ChatGPTTutor.Failure, failure.kind == nil { message.stringValue = "" }
            else if window.isVisible || viewer.openingTutorConnection {
                // What a check on opening finds is said plainly. What stops an action of this window's buttons stands out.
                if pressed { fail(error.localizedDescription) } else { message.stringValue = error.localizedDescription }
            }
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
    func connect(_ attempt: Attempt, showUnlessConnected: Bool = false, pressed: Bool = false) {
        guard !TutorPolicy.disabled, !viewer.openingTutorConnection else { return }
        guard !tutor.policy.needsChoice else { show(); return }
        let selected = tutor.policy
        viewer.openingTutorConnection = true
        refresh()
        Task { @MainActor [weak self] in
            guard let self else { return }
            // A set-up that the user stopped is their own choice, not a failure.
            var stopped = false
            defer {
                // A connection's own reason (Google Gemini, Microsoft Copilot, Claude) shows with its state: after a button of
                // this window, it is the reason for the action that just failed.
                let reason: String? = tutor.connectionError ?? tutor.claude?.failure?.localizedDescription
                if pressed, !stopped, failed == nil, selected == tutor.policy, tutor.snapshot().state != .connected, let reason { failed = reason }
                viewer.openingTutorConnection = false; refresh(); viewer.connectionChanged()
            }
            guard selected == tutor.policy else { return }
            if let runtime = tutor.runtime {
                guard await runtime.ensureAvailable() else {
                    message.stringValue = TutorPolicy.disabled ? AIConnectionText.disabledHelp : "AI setup cancelled. Your drafts are kept."
                    if showUnlessConnected { show() }
                    return
                }
            }
            guard selected == tutor.policy, !TutorPolicy.disabled else { return }
            // Google Gemini works through Google's Antigravity CLI. When it is missing it is got in its own window, at the user's
            // Continue with Google, as the ChatGPT component is got above (Windows 5.4.13, SetUpAsync). Sign-in follows. Never at a
            // check, which also follows the mere choice of a provider: looking at AI Options downloads nothing.
            if attempt != .check, let client = tutor.gemini, client.programMissing, let setup = client.setup {
                let ready = await geminiSetup.ensure(setup) { [weak self] in
                    guard let self else { return false }
                    return !TutorPolicy.disabled && self.tutor.gemini === client
                }
                guard ready else {
                    stopped = true
                    if tutor.gemini === client { client.setupStopped() }
                    if showUnlessConnected { show() }
                    return
                }
            }
            guard selected == tutor.policy, !TutorPolicy.disabled else { return }
            if attempt != .signInAgain {
                guard await checkAccount(pressed: pressed) else {
                    if showUnlessConnected { show() }
                    return
                }
                guard selected == tutor.policy, tutor.account == nil else { return }
                guard attempt == .signIn else { if showUnlessConnected { show() }; return }
            }
            do {
                if let client = tutor.gemini {
                    // A failure's reason is the connection's own, shown with its state.
                    try? await client.signIn()
                    return
                }
                let url = try await tutor.signIn()
                guard selected == tutor.policy, tutor.loginURL == url else { return }
                if !openBrowser(url) { throw ChatGPTTutor.Failure(message: "The browser could not open. Choose Open Browser in AI Options.") }
                message.stringValue = "Finish signing in in your browser. Nothing is sent when sign-in finishes."
            } catch is CancellationError {
                return
            } catch {
                if selected == tutor.policy {
                    if pressed { fail(error.localizedDescription) } else { message.stringValue = error.localizedDescription }
                }
            }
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
            if self.tutor.provider == provider, self.tutor.recipient == original { self.tutor.signOutChosen() }
            Task { @MainActor in
                guard self.tutor.provider == provider, self.tutor.recipient == original else { return }
                do { try await self.tutor.signOut() } catch { self.fail(error.localizedDescription); self.refresh(); return }
                self.connect(.signIn)
            }
        }
    }

    func windowWillClose(_ notification: Notification) {
        if window.attachedSheet != nil { claudeSetup.closeIfChanged(nil) }
        expanded = false
        showProgress("")
        message.stringValue = ""; chatGPT.modelNotice = nil
        failed = nil
        // Nothing about the request is kept: the window opens on the provider in use.
        asking = false
        requestResult.stringValue = ""; requestText.isHidden = true
    }
}

/// The scrolling part of AI Options, laid out from the top.
private final class AIOptionsPage: NSView { override var isFlipped: Bool { true } }

@MainActor extension Viewer {
    @objc func openAIOptions() { aiOptions.show() }

    /// A pane's connection control: Set up and Retry check the saved sign-in at once and open AI Options only if that check
    /// does not end connected; the other states open AI Options. Nothing is sent and no browser opens from here.
    func useMyAI() {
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
        } else if connectedAIRecipient != nil, aiService.snapshot().state == .signedOut {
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
