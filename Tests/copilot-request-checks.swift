import Cocoa

/// The request to IT where nobody has set up Microsoft Copilot. The email app, the clipboard, the policy and Microsoft are all
/// stand-ins: no email is sent and the user's clipboard is not touched.
extension CopilotChecks {
    static func requestChecks(_ v: Viewer, scratch: URL) async throws {
        let organisation = ["CopilotTenantId": CopilotRegistration.organisation.tenant, "CopilotClientId": CopilotRegistration.organisation.client]
        let active = v.active, original = v.aiService, store = FixtureCredentials(), mock = FixtureHTTP()
        var managed: [String: Any] = [:], disabled = false
        AIProviderPreference.defaultProvider = .chatGPT
        v.aiService = AIService(v, credentials: store, http: mock, policy: {
            AIProviderPolicy(managed: managed, preferred: AIProviderPreference.defaultProvider, disabled: disabled)
        })
        let options = v.aiOptions
        let hidden = ProcessInfo.processInfo.environment["STATSDIRECT_TEST_HIDDEN"] == "1"
        if hidden { options.window.alphaValue = 0; options.window.ignoresMouseEvents = true }
        var drafts: [URL] = [], copies: [String] = [], browser: [URL] = [], mailWorks = true, clipboardWorks = true
        let mail = options.openEmail, copy = options.copyText, open = options.openBrowser
        options.openEmail = { drafts.append($0); return mailWorks }
        options.copyText = { copies.append($0); return clipboardWorks }
        options.openBrowser = { browser.append($0); return true }
        defer {
            options.window.performClose(nil)
            options.openEmail = mail; options.copyText = copy; options.openBrowser = open
            options.window.alphaValue = 1; options.window.ignoresMouseEvents = false
            AIProviderPreference.defaultProvider = .chatGPT
            v.aiService = original
        }
        func shown(_ view: NSView) -> Bool { view.window != nil && !view.isHiddenOrHasHiddenAncestor }
        func settled() async throws { try await wait("AI Options to settle") { !v.openingTutorConnection && !v.aiService.isCheckingAccount && options.progress.isHidden }; options.window.layoutIfNeeded() }

        // Work that must not reach the request, and must still be there afterwards.
        let worksheet = v.makeRScript(script: "QZDOC_MARKER <- 1", saved: true)
        worksheet.title = "QZFILE_MARKER"
        v.scriptAI.open(worksheet)
        v.scriptAI.input.string = "QZCHAT_MARKER"
        v.aiSharing.approve()
        let accepted = v.aiSharing.accepted, sharing = (v.aiSharing.shareDocument, v.aiSharing.shareWorkbook)

        // Every state in the handover's table, each applied while the window is open.
        v.openAIOptions()
        try await settled()
        try check(shown(options.requestBlock) && AIProviderPreference.defaultProvider == .chatGPT && options.providerPopup.titleOfSelectedItem == "ChatGPT, from OpenAI",
                  "the request is there when AI Options first opens, with ChatGPT still chosen")
        try ClaudeChecks.render(options.window, "copilot-request-first")
        try check(options.providerPopup.itemTitles == ["ChatGPT, from OpenAI", "Claude (API key)"], "Copilot is not offered as a choice before it is set up")
        enum Expected { case request, guide, neither }
        let states: [(String, [String: Any], AIProvider, Bool, Expected)] = [
            ("no setup, ChatGPT chosen", [:], .chatGPT, false, .request),
            ("no setup, Claude chosen", [:], .claude, false, .request),
            ("a saved Copilot choice that has lost its setup", [:], .copilot, false, .request),
            ("Copilot set up", organisation, .chatGPT, false, .neither),
            ("Copilot set up and chosen", organisation, .copilot, false, .neither),
            ("Copilot required", organisation.merging(["AIProvider": "MicrosoftCopilot"]) { $1 }, .chatGPT, false, .neither),
            ("ChatGPT required", ["AIProvider": "ChatGPT"], .chatGPT, false, .neither),
            ("Claude required", ["AIProvider": "Claude"], .copilot, false, .neither),
            ("online AI turned off", [:], .chatGPT, true, .neither),
            ("online AI turned off by IT", ["DisableOnlineTutor": true], .chatGPT, false, .neither),
            ("only the tenant ID", ["CopilotTenantId": CopilotRegistration.organisation.tenant], .chatGPT, false, .guide),
            ("only the client ID", ["CopilotClientId": CopilotRegistration.organisation.client], .chatGPT, false, .guide),
            ("an ID that is not a GUID", ["CopilotTenantId": "trust.example", "CopilotClientId": CopilotRegistration.organisation.client], .chatGPT, false, .guide),
            ("an ID of zeros", ["CopilotTenantId": "00000000-0000-0000-0000-000000000000", "CopilotClientId": CopilotRegistration.organisation.client], .chatGPT, false, .guide),
            ("Copilot required without its IDs", ["AIProvider": "MicrosoftCopilot"], .chatGPT, false, .guide),
            ("an unknown provider required", ["AIProvider": "Other"], .chatGPT, false, .guide),
        ]
        for (name, keys, preferred, off, expected) in states {
            AIProviderPreference.defaultProvider = preferred
            managed = keys; disabled = off
            v.aiService.synchronise()
            try await settled()
            options.refresh()
            options.window.layoutIfNeeded()
            let controls = [options.emailIT, options.copyRequest, options.setupGuide], window = options.window.contentView!.bounds
            let done = options.done.convert(options.done.bounds, to: nil)
            let top = window.height - options.providerPopup.convert(options.providerPopup.bounds, to: nil).minY
            let gap = options.providerPopup.convert(options.providerPopup.bounds, to: nil).minY - options.status.convert(options.status.bounds, to: nil).maxY
            try check(abs(done.minY - 16) < 4 && window.contains(done) && top < 80 && (expected == .request || gap < 30),
                      "\(name): the controls keep together at the top and Done is at the foot (\(Int(top)), \(Int(gap)) of \(Int(window.height)) points)")
            try check(controls.allSatisfy { shown($0) == (expected == .request) } && shown(options.policyGuide) == (expected == .guide), "\(name): \(expected)")
            if let picture = ["Copilot set up and chosen": "copilot-configured", "Copilot required": "copilot-required", "only the tenant ID": "copilot-partial-setup"][name] {
                try ClaudeChecks.render(options.window, picture)
            }
            if expected == .guide {
                try check(!shown(options.primary) && !shown(options.secondary) && !options.providerPopup.isEnabled && options.detail.stringValue.contains("Ask IT to check"),
                          "\(name): online AI stays blocked, with the explanation for IT")
            }
            if name == "a saved Copilot choice that has lost its setup" {
                try check(options.providerPopup.indexOfSelectedItem == -1 && options.detail.stringValue.hasSuffix("Choose a provider above.") && v.aiService.recipient == nil,
                          "\(name): a provider is still asked for, and none starts")
            }
            // A button pressed before the window has caught up with the settings.
            if expected != .request {
                let before = (drafts.count, copies.count)
                managed = [:]; disabled = false; AIProviderPreference.defaultProvider = .chatGPT
                v.aiService.synchronise(); try await settled(); options.refresh()
                managed = keys; disabled = off; AIProviderPreference.defaultProvider = preferred
                _ = options.emailIT.sendAction(options.emailIT.action, to: options.emailIT.target)
                _ = options.copyRequest.sendAction(options.copyRequest.action, to: options.copyRequest.target)
                try check(drafts.count == before.0 && copies.count == before.1 && !shown(options.requestBlock), "\(name): a window that is out of date prepares no request")
            }
        }

        // The request itself.
        managed = [:]; disabled = false; AIProviderPreference.defaultProvider = .chatGPT
        v.aiService.synchronise(); try await settled(); options.refresh()
        v.scriptAI.open(worksheet); v.scriptAI.input.string = "QZCHAT_MARKER"; v.aiSharing.approve()
        let calls = mock.requests.count, opened = browser.count
        options.emailIT.performClick(nil)
        guard let draft = drafts.last, let parts = URLComponents(url: draft, resolvingAgainstBaseURL: false) else { throw CopilotFailure.changed }
        let fields = Dictionary(uniqueKeysWithValues: (parts.queryItems ?? []).map { ($0.name, $0.value ?? "") })
        try check(parts.scheme == "mailto" && parts.path.isEmpty && Set(fields.keys) == ["subject", "body"], "the draft has a subject and a body, and nobody in To, Cc or Bcc")
        try check(options.requestResult.isHidden, "nothing claims that IT received an email")
        options.copyRequest.performClick(nil)
        let body = (fields["body"] ?? "").replacingOccurrences(of: "\r\n", with: "\n")
        try check(copies.last == (fields["subject"] ?? "") + "\n\n" + body && copies.last == CopilotSetupRequest.text, "the decoded draft and the copied request are the same words")
        try check(body.hasPrefix("Dear IT Support,\n\nCould you please review") && body.contains("under “Set up Microsoft Copilot for your organisation”.\n\nMany thanks.") && !draft.absoluteString.contains("%25"),
                  "the text is encoded once, with its line breaks and quotation marks")
        try check(shown(options.requestResult) && options.requestResult.stringValue == "Request copied" && options.requestText.isHidden, "the copy is confirmed")
        try ClaudeChecks.render(options.window, "copilot-request")
        mailWorks = false
        options.emailIT.performClick(nil)
        try check(shown(options.requestResult) && options.window.isVisible && options.requestResult.stringValue == "Couldn’t open your email app. Use Copy request to paste this into a support ticket.",
                  "without an email app, AI Options stays open and points to Copy request")
        clipboardWorks = false
        options.copyRequest.performClick(nil)
        try check(shown(options.requestText) && options.requestText.isSelectable && options.requestText.stringValue == CopilotSetupRequest.text && options.requestResult.stringValue.hasPrefix("Couldn’t copy"),
                  "without a clipboard, the same words can be selected")
        let sent = (drafts.map(\.absoluteString) + copies + [CopilotSetupRequest.guide]).joined(separator: "\n")
        try check(!sent.contains("QZ") && !sent.contains("_MARKER") && !sent.contains(NSUserName()), "no document, file name, chat or user name is in the request")
        clipboardWorks = true; mailWorks = true
        options.copyRequest.performClick(nil)
        try check(options.requestText.isHidden && options.requestResult.stringValue == "Request copied", "a later copy replaces the fallback")

        // Every width from the narrowest, by keyboard.
        options.window.makeFirstResponder(options.providerPopup)
        for width in [340.0, 400, 520, 760] as [CGFloat] {
            options.window.setContentSize(NSSize(width: width, height: 300)); options.refresh()
            options.window.contentView!.layoutSubtreeIfNeeded()
            let bounds = options.window.contentView!.bounds
            let visible = [options.providerPopup, options.emailIT, options.copyRequest, options.setupGuide, options.done]
            try check(bounds.width <= width + 1 && visible.allSatisfy { bounds.contains($0.convert($0.bounds, to: nil)) && $0.frame.width >= $0.intrinsicContentSize.width - 1 },
                      "at \(Int(width)) points every control is whole and inside the window (\(Int(bounds.height)) points high)")
            if width == 340 { try ClaudeChecks.render(options.window, "copilot-request-narrow") }
        }
        // A screen too short for it all: Done stays in view and the keyboard brings the rest into view.
        options.window.setContentSize(NSSize(width: 340, height: 200)); options.window.contentView!.layoutSubtreeIfNeeded()
        let short = options.window.contentView!.bounds
        func inView(_ view: NSView) -> Bool { view.visibleRect.height >= view.bounds.height - 1 && short.contains(view.convert(view.bounds, to: nil)) }
        try check(abs(short.height - 200) < 1 && inView(options.done) && !inView(options.setupGuide), "a window too short for everything keeps Done in view")
        try ClaudeChecks.render(options.window, "copilot-request-short")
        for control in [options.providerPopup, options.setupGuide, options.emailIT] {
            options.window.makeFirstResponder(control); options.window.contentView!.layoutSubtreeIfNeeded()
            try check(options.window.firstResponder === control && inView(control) && inView(options.done), "the keyboard brings \(control.title) into view")
        }
        options.refresh()
        options.window.recalculateKeyViewLoop()
        var order: [NSView] = [], next = options.providerPopup.nextKeyView
        while let view = next, view !== options.providerPopup, order.count < 60 { order.append(view); next = view.nextKeyView }
        let places = [options.emailIT, options.copyRequest, options.setupGuide, options.done].compactMap { button in order.firstIndex { $0 === button } }
        try check(places.count == 4 && places == places.sorted(), "Tab goes from the provider to the email, the copy, the guide and then Done")
        try check([options.emailIT, options.copyRequest, options.setupGuide, options.policyGuide].allSatisfy { !($0.accessibilityHelp() ?? "").isEmpty && !$0.title.isEmpty } &&
                  options.requestBlock.accessibilityLabel() == "Microsoft Copilot (work or school)", "VoiceOver has a name and an explanation for each control")

        // The guide, from the app's own Help.
        options.setupGuide.performClick(nil)
        let guide = v.root.appendingPathComponent(CopilotSetupRequest.guide)
        if FileManager.default.fileExists(atPath: guide.path) {
            try await wait("the setup guide") { !v.helpPane.web.isLoading && v.helpPane.web.url?.path.hasSuffix("/basics/copilot_setup.htm") == true }
            let heading = try await v.helpPane.web.evaluateJavaScript("document.querySelector('h1')?.textContent.trim() ?? document.title") as? String
            try check(heading == CopilotSetupRequest.guideTitle && v.helpPane.notice.stringValue.isEmpty, "IT setup guide opens the topic from the app's own Help")
        } else {
            // The shared topic comes with the Help publication. Until then the branch must not pass as finished.
            try check(ProcessInfo.processInfo.environment["STATSDIRECT_TEST_HELP_PENDING"] == "1" && v.helpPane.notice.stringValue == HelpPane.unavailableTopicMessage,
                      "PENDING: the shared Help topic basics/copilot_setup.htm is not in this build")
        }
        try check(mock.requests.count == calls && browser.count == opened && v.aiService.loginID == nil && store.items.isEmpty, "no provider was called and no sign-in started")
        try check(v.aiService.provider == .chatGPT && v.scriptAI.input.string == "QZCHAT_MARKER" && v.aiSharing.accepted == accepted &&
                  v.aiSharing.shareDocument == sharing.0 && v.aiSharing.shareWorkbook == sharing.1, "the provider, the unsent question and the sharing choices are unchanged")
        options.window.performClose(nil)
        v.openAIOptions(); try await settled()
        try check(options.requestResult.isHidden && options.requestText.isHidden, "reopening AI Options starts without an old result")
        worksheet.title = "Script"; v.scriptAI.hide(); v.helpPane.hide(); v.aiSharing.revoke(); v.remove(worksheet)
        if let active { v.tabs.selectTabViewItem(active.item) }
    }
}
