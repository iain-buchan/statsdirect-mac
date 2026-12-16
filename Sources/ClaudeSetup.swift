import Cocoa

/// Only these links can leave the setup sheet. Open them in the user's browser
/// on an explicit click. No clipboard read, automatic paste or account lookup.
@MainActor final class ClaudeSetup: NSObject {
    static let keys = URL(string:"https://platform.claude.com/keys/api-keys")!
    static let credits = URL(string:"https://support.claude.com/en/articles/17154008-monthly-api-credits-for-max-ultra-and-team-plans")!
    static let guide = "In Claude Console, choose Keys → Create key. If asked where you’ll use it, choose Somewhere else or Continue with an API key. The local-machine option is for command-line sign-in."
    static let instructions = "Create a developer key for one approved workspace. Never use an admin key. Paste the key only in the box below."
    static let billing = "Claude API use draws on Console credits. Some plans include credits. Check your balance and billing before sending."
    let panel = NSPanel(contentRect:NSRect(x:0,y:0,width:510,height:400),styleMask:[.titled],backing:.buffered,defer:false)
    let field = NSSecureTextField()
    let keysButton = NSButton(title:"Open Claude Console…",target:nil,action:nil)
    let creditsButton = NSButton(title:"About API credits…",target:nil,action:nil)
    let save = NSButton(title:"Verify and save",target:nil,action:nil)
    let cancel = NSButton(title:"Cancel",target:nil,action:nil)
    let notice = NSTextField(wrappingLabelWithString:"")
    private let activity = NSProgressIndicator()
    private unowned let options: AIOptionsWindow
    private weak var client: ClaudeClient?
    private var originalVersion: UUID?
    private var operation: Task<Void,Never>?

    init(_ options: AIOptionsWindow) {
        self.options = options
        super.init()
        panel.title = "Set up Claude"
        panel.isReleasedWhenClosed = false
        field.placeholderString = "Workspace API key"
        field.setAccessibilityLabel("Claude workspace API key")
        field.identifier = NSUserInterfaceItemIdentifier("claude-key")
        field.isEditable = true
        field.isSelectable = true
        keysButton.target = self; keysButton.action = #selector(openKeys)
        creditsButton.target = self; creditsButton.action = #selector(openCredits)
        save.target = self; save.action = #selector(verify)
        cancel.target = self; cancel.action = #selector(dismiss)
        save.keyEquivalent = "\r"; cancel.keyEquivalent = "\u{1B}"
        activity.style = .spinning
        activity.controlSize = .small
        activity.isDisplayedWhenStopped = false
        let stack = NSStackView()
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 10
        stack.translatesAutoresizingMaskIntoConstraints = false
        let content = NSView()
        panel.contentView = content
        content.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.leadingAnchor.constraint(equalTo:content.leadingAnchor,constant:20),
            stack.trailingAnchor.constraint(equalTo:content.trailingAnchor,constant:-20),
            stack.topAnchor.constraint(equalTo:content.topAnchor,constant:18),
            stack.bottomAnchor.constraint(equalTo:content.bottomAnchor,constant:-18)
        ])
        func add(_ view: NSView) {
            stack.addArrangedSubview(view)
            view.widthAnchor.constraint(equalTo:stack.widthAnchor).isActive = true
            view.setContentCompressionResistancePriority(.required,for:.vertical)
        }
        let heading = NSTextField(labelWithString:"Use Claude with an API key")
        heading.font = .boldSystemFont(ofSize:15)
        add(heading)
        add(NSTextField(wrappingLabelWithString:Self.guide))
        add(NSTextField(wrappingLabelWithString:Self.billing))
        add(NSStackView(views:[keysButton,creditsButton,NSView()]))
        add(NSTextField(wrappingLabelWithString:Self.instructions))
        add(field)
        let note = NSTextField(wrappingLabelWithString:"StatsDirect checks the available models with Anthropic, then saves the verified key in your Mac keychain. No question or document is sent during setup.")
        note.font = .systemFont(ofSize:NSFont.smallSystemFontSize)
        note.textColor = .secondaryLabelColor
        add(note)
        notice.setAccessibilityLabel("Key verification")
        notice.heightAnchor.constraint(greaterThanOrEqualToConstant:40).isActive = true
        add(notice)
        add(NSStackView(views:[activity,NSView(),cancel,save]))
        panel.initialFirstResponder = field
    }

    func present(for client: ClaudeClient) {
        guard panel.sheetParent == nil, options.window.attachedSheet == nil else { return }
        self.client = client
        originalVersion = client.observedVersion
        field.stringValue = ""
        notice.stringValue = ""
        setBusy(false)
        panel.contentView?.layoutSubtreeIfNeeded()
        let height = panel.contentView?.fittingSize.height ?? 400
        panel.setContentSize(NSSize(width:510,height:max(400,height)))
        options.window.beginSheet(panel)
        panel.makeFirstResponder(field)
    }
    func closeIfChanged(_ current: ClaudeClient?) {
        if panel.sheetParent != nil && (current == nil || current !== client) { dismiss() }
    }
    @objc private func openKeys() { open(Self.keys) }
    @objc private func openCredits() { open(Self.credits) }
    private func open(_ url: URL) {
        guard let client, options.viewer.aiService.policy.allows(.claude), options.viewer.aiService.claude === client else { dismiss(); return }
        if !options.openBrowser(url) { notice.stringValue = "The browser could not open. Try again." }
    }
    private func setBusy(_ busy: Bool) {
        field.isEnabled = !busy
        save.isEnabled = !busy
        if busy { activity.startAnimation(nil) } else { activity.stopAnimation(nil) }
    }
    @objc func dismiss() {
        field.stringValue = ""
        operation?.cancel()
        operation = nil
        client?.cancelSetup()
        client = nil
        panel.sheetParent?.endSheet(panel)
    }
    @objc private func verify() {
        guard let client, operation == nil, options.viewer.aiService.policy.allows(.claude),
              options.viewer.aiService.claude === client else { return }
        let key = field.stringValue.trimmingCharacters(in:.whitespacesAndNewlines)
        field.stringValue = ""
        guard client.observedVersion == originalVersion else {
            notice.stringValue = ClaudeFailure.changed.localizedDescription
            return
        }
        guard ClaudeClient.isDeveloperKey(key) else {
            notice.stringValue = ClaudeFailure.key.localizedDescription
            panel.makeFirstResponder(field)
            return
        }
        setBusy(true)
        notice.stringValue = "Checking the available Claude models…"
        operation = Task { @MainActor [weak self] in
            guard let self, !Task.isCancelled else { return }
            do {
                try await client.verify(key)
                guard !Task.isCancelled, self.client === client else { return }
                self.operation = nil
                self.dismiss()
                self.options.refresh()
            } catch {
                guard !Task.isCancelled, self.client === client else { return }
                self.operation = nil
                self.setBusy(false)
                self.notice.stringValue = (error as? ClaudeFailure ?? .connection).localizedDescription
                self.panel.makeFirstResponder(self.field)
            }
        }
    }
}
