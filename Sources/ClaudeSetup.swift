import Cocoa

/// Two steps, as on Windows (frmClaudeSetup): create and copy a key in the browser, then one button that pastes, checks and
/// saves it. Only these two links leave the sheet, each on its own click. The clipboard is read only when Paste key and
/// connect is chosen with the box empty. A saved key is never shown, and the check asks for the model list only.
@MainActor final class ClaudeSetup: NSObject, NSTextFieldDelegate {
    static let keys = URL(string:"https://platform.claude.com/keys/api-keys")!
    static let credits = URL(string:"https://support.claude.com/en/articles/17154008-monthly-api-credits-for-max-ultra-and-team-plans")!
    static let purpose = "StatsDirect connects to Claude with a key from your Claude Console account. Anthropic charges for this use separately from a Claude subscription."
    static let first = "1. Choose Create key in Claude Console, then copy the key. If asked where you’ll use it, choose Somewhere else or Continue with an API key."
    /// The last sentence is the Mac's own: macOS asks before an app reads what another app copied.
    static let second = "2. Come back here and choose Paste key and connect. You can also paste the key into the box yourself. macOS may ask whether StatsDirect can paste what you copied."
    static let explanation = "StatsDirect checks the key with Anthropic, then saves it in your Mac keychain. This sends no question or document."
    static let pasteAndConnect = "Paste key and connect", connect = "Connect"
    static let noKeyCopied = "No Claude API key has been copied. Create a key in Claude Console, copy it, then choose Paste key and connect."
    static let onlySpaces = "The box contained only spaces. Paste your Claude API key or choose Paste key and connect."
    static let clipboardRefused = "macOS did not let StatsDirect read what you copied. Click in the box, press ⌘V, then choose Connect."
    static let refusedKey = "Claude did not accept this key. Create a new key in Claude Console, copy it, then try again."
    let panel = NSPanel(contentRect:NSRect(x:0,y:0,width:510,height:400),styleMask:[.titled],backing:.buffered,defer:false)
    let field = NSSecureTextField()
    let keysButton = NSButton(title:"Open Claude Console",target:nil,action:nil)
    let creditsButton = NSButton(title:"Use the monthly API credits in your Claude plan",target:nil,action:nil)
    let save = NSButton(title:ClaudeSetup.pasteAndConnect,target:nil,action:nil)
    let cancel = NSButton(title:"Cancel",target:nil,action:nil)
    let notice = NSTextField(wrappingLabelWithString:"")
    /// The copied text, "" when there is none, or nil when macOS kept it back. Tests supply their own, so none reads the real clipboard.
    var readClipboard: () -> String? = {
        guard NSPasteboard.general.availableType(from:[.string]) != nil else { return "" }
        guard let text = NSPasteboard.general.string(forType:.string), !text.isEmpty else { return nil }
        return text
    }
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
        field.placeholderString = "Claude API key"
        field.setAccessibilityLabel("Claude API key")
        field.setAccessibilityHelp(Self.explanation)
        field.identifier = NSUserInterfaceItemIdentifier("claude-key")
        field.isEditable = true
        field.isSelectable = true
        field.delegate = self
        keysButton.target = self; keysButton.action = #selector(openKeys)
        creditsButton.target = self; creditsButton.action = #selector(openCredits)
        for button in [keysButton,creditsButton] { button.setAccessibilityHelp("Opens in your browser.") }
        creditsButton.isBordered = false
        creditsButton.contentTintColor = .linkColor
        save.target = self; save.action = #selector(verify)
        cancel.target = self; cancel.action = #selector(dismiss)
        cancel.keyEquivalent = "\u{1B}"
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
        add(NSTextField(wrappingLabelWithString:Self.purpose))
        add(NSStackView(views:[creditsButton,NSView()]))
        add(NSTextField(wrappingLabelWithString:Self.first))
        add(NSStackView(views:[keysButton,NSView()]))
        add(NSTextField(wrappingLabelWithString:Self.second))
        add(field)
        let note = NSTextField(wrappingLabelWithString:Self.explanation)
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
        panel.title = client.hasKey ? "Change Claude API key" : "Set up Claude"
        clearKey()
        notice.stringValue = ""
        setBusy(false)
        setNext(keysButton)
        panel.contentView?.layoutSubtreeIfNeeded()
        let height = panel.contentView?.fittingSize.height ?? 400
        panel.setContentSize(NSSize(width:510,height:max(400,height)))
        options.window.beginSheet(panel)
        panel.makeFirstResponder(field)
    }
    func closeIfChanged(_ current: ClaudeClient?) {
        if panel.sheetParent != nil && (current == nil || current !== client) { dismiss() }
    }
    /// Return opens the Console first, so that it cannot read the clipboard by accident; then it connects.
    private func setNext(_ button: NSButton) {
        keysButton.keyEquivalent = button === keysButton ? "\r" : ""
        save.keyEquivalent = button === save ? "\r" : ""
    }
    private func say(_ text: String) {
        notice.stringValue = text
        guard !text.isEmpty else { return }
        NSAccessibility.post(element:panel,notification:.announcementRequested,
                             userInfo:[.announcement:text,.priority:NSAccessibilityPriorityLevel.high.rawValue])
    }
    private func clearKey() {
        field.stringValue = ""
        save.title = Self.pasteAndConnect
    }
    func controlTextDidChange(_ notification: Notification) {
        let empty = field.stringValue.isEmpty
        save.title = empty ? Self.pasteAndConnect : Self.connect
        if !empty { notice.stringValue = ""; setNext(save) }
    }
    @objc private func openKeys() {
        guard open(Self.keys) else { return }
        // The next step on returning from the browser.
        setNext(save)
    }
    @objc private func openCredits() { open(Self.credits) }
    @discardableResult private func open(_ url: URL) -> Bool {
        guard let client, options.viewer.aiService.policy.allows(.claude), options.viewer.aiService.claude === client else { dismiss(); return false }
        guard options.openBrowser(url) else { say("The browser could not open this page. Check your default browser and try again."); return false }
        return true
    }
    private func setBusy(_ busy: Bool) {
        field.isEnabled = !busy
        save.isEnabled = !busy
        keysButton.isEnabled = !busy
        if busy { activity.startAnimation(nil) } else { activity.stopAnimation(nil) }
    }
    @objc func dismiss() {
        clearKey()
        operation?.cancel()
        operation = nil
        client?.cancelSetup()
        client = nil
        panel.sheetParent?.endSheet(panel)
    }
    @objc private func verify() {
        guard let client, operation == nil, options.viewer.aiService.policy.allows(.claude),
              options.viewer.aiService.claude === client else { return }
        // What the button says is what happens: only Paste key and connect, with nothing in the box, reads the clipboard.
        var entered = field.stringValue
        clearKey()
        guard client.observedVersion == originalVersion else {
            say(ClaudeFailure.changed.localizedDescription)
            return
        }
        if entered.isEmpty {
            guard let copied = readClipboard() else {
                say(Self.clipboardRefused)
                panel.makeFirstResponder(field)
                return
            }
            // Anything else on the clipboard is left alone and is never shown or sent.
            guard copied.contains("sk-ant-") else { say(Self.noKeyCopied); return }
            entered = copied
        } else if entered.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty {
            say(Self.onlySpaces)
            panel.makeFirstResponder(field)
            return
        }
        let key: String
        do { key = try ClaudeClient.developerKey(in:entered) }
        catch {
            say(error.localizedDescription)
            panel.makeFirstResponder(field)
            return
        }
        setBusy(true)
        say("Verifying Claude API key…")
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
                self.say(error as? ClaudeFailure == .denied ? Self.refusedKey : (error as? ClaudeFailure ?? .connection).localizedDescription)
                self.panel.makeFirstResponder(self.field)
            }
        }
    }
}
