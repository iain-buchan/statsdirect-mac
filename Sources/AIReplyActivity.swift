import Cocoa

/// The text carries the status for VoiceOver. The spinner has a fixed place so
/// changing Reduce Motion during a reply leaves the text and buttons in place.
@MainActor final class AIReplyActivity: NSView {
    private static let replyingText = "Reply in progress…"
    /// What is known of the question in hand while Gemini has not begun its answer.
    var gemini: GeminiActivity? {
        didSet { if gemini != oldValue, replying { update(busy: true) } }
    }
    let label = NSTextField(labelWithString: AIReplyActivity.replyingText)
    let spinner = NSProgressIndicator()
    private let reduceMotion: () -> Bool
    /// Whether the window can be seen. The spinner rests while it cannot. Tests replace this, so that a covered
    /// window, another Space or a locked screen does not change what they find.
    var windowIsVisible: (NSWindow) -> Bool = { $0.occlusionState.contains(.visible) } {
        didSet { refreshAnimation() }
    }
    private var replying = false

    init(reduceMotion: @escaping () -> Bool = { NSWorkspace.shared.accessibilityDisplayShouldReduceMotion }) {
        self.reduceMotion = reduceMotion
        super.init(frame: .zero)
        isHidden = true
        label.font = .systemFont(ofSize: NSFont.smallSystemFontSize)
        label.textColor = .secondaryLabelColor
        label.lineBreakMode = .byTruncatingTail
        label.allowsExpansionToolTips = true   // the narrowest dock cuts the end of the words about a busy Google
        label.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        spinner.style = .spinning
        spinner.controlSize = .mini
        spinner.isIndeterminate = true
        spinner.isDisplayedWhenStopped = false
        spinner.isHidden = true
        spinner.setAccessibilityElement(false)
        for view in [spinner, label] {
            view.translatesAutoresizingMaskIntoConstraints = false
            addSubview(view)
        }
        NSLayoutConstraint.activate([
            spinner.leadingAnchor.constraint(equalTo: leadingAnchor),
            spinner.centerYAnchor.constraint(equalTo: centerYAnchor),
            spinner.widthAnchor.constraint(equalToConstant: 12),
            spinner.heightAnchor.constraint(equalTo: spinner.widthAnchor),
            label.leadingAnchor.constraint(equalTo: spinner.trailingAnchor, constant: 4),
            label.topAnchor.constraint(equalTo: topAnchor),
            label.bottomAnchor.constraint(equalTo: bottomAnchor),
            label.trailingAnchor.constraint(equalTo: trailingAnchor)
        ])
        NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(refreshAnimation),
            name: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification, object: nil)
    }

    required init?(coder: NSCoder) { nil }

    func update(busy: Bool, stopping: Bool = false) {
        replying = busy && !stopping
        if !busy { gemini = nil }
        let text = stopping ? "Stopping…" : gemini?.words ?? Self.replyingText
        if label.stringValue != text { label.stringValue = text }
        isHidden = !busy
        refreshAnimation()
    }

    override func viewWillMove(toWindow newWindow: NSWindow?) {
        if let window {
            NotificationCenter.default.removeObserver(self, name: NSWindow.didChangeOcclusionStateNotification, object: window)
        }
        super.viewWillMove(toWindow: newWindow)
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        if let window {
            NotificationCenter.default.addObserver(self, selector: #selector(refreshAnimation),
                name: NSWindow.didChangeOcclusionStateNotification, object: window)
        }
        refreshAnimation()
    }

    override func viewDidHide() { super.viewDidHide(); refreshAnimation() }
    override func viewDidUnhide() { super.viewDidUnhide(); refreshAnimation() }

    @objc private func refreshAnimation() {
        let visible = window.map(windowIsVisible) ?? false
        let animate = replying && !isHiddenOrHasHiddenAncestor && visible && !reduceMotion()
        if animate && spinner.isHidden {
            spinner.isHidden = false
            spinner.startAnimation(nil)
        } else if !animate && !spinner.isHidden {
            spinner.stopAnimation(nil)
            spinner.isHidden = true
        }
    }
}
