import Cocoa

/// The request to IT where nobody has set up Microsoft Copilot. The email app, the clipboard, the policy and Microsoft are all
/// stand-ins: no email is sent and the user's clipboard is not touched.
extension CopilotChecks {
    /// Windows 5.4.11 (ClaudeChecks.cs and CopilotChecks.cs): Claude and Microsoft Copilot have no tool to look a method up, so a
    /// worksheet method question carries StatsDirect's own list of its methods by menu, in the menus' words. On the Mac the list
    /// follows the catalogue in the request's reference, each name with its catalogue ID, and nothing of the user's is in it.
    static func carriesMethodList(_ reference: String?) -> Bool {
        guard let reference, let start = reference.range(of: "\n\n" + WorksheetAIPane.methodListHeading + "\n") else { return false }
        let list = String(reference[start.upperBound...]), lines = list.components(separatedBy: "\n")
        let variance: String = lines.first { $0.hasPrefix("Analysis › Analysis of Variance: One Way [OneWay]; Two Way [TwoWay]") } ?? ""
        let catalogue: Bool = reference.contains("\n\nEnabled StatsDirect method catalogue:\n")
        let parametric: Bool = list.contains("\nAnalysis › Parametric: Paired t [TPaired]; Single Sample t [TSingle]; Unpaired t [TUnpaired]")
        let forAll: Bool = variance.contains("Kruskal-Wallis [Kruskal]") && variance.contains("Friedman [Friedman]")
        let ends: Bool = lines.first?.hasPrefix("Data › ") == true && lines.last?.hasPrefix("Graphics: ") == true
        let clean: Bool = !list.contains("...") && !list.contains("…") && !list.contains("PRIVATE_")
        let sized: Bool = list.count > 3000 && list.count < 12000
        return catalogue && parametric && forAll && list.contains("Split Combined Groups [GroupSplit]") && ends && clean && sized
    }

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
        // On macOS 15 a push button's frame is larger than the rectangle Auto Layout places, by the margin round its bezel.
        // Positions are measured on the rectangle that is placed: in the window's coordinates, and in the view's own.
        func placed(_ view: NSView) -> NSRect { view.superview.map { $0.convert(view.alignmentRect(forFrame: view.frame), to: nil) } ?? view.convert(view.bounds, to: nil) }
        func placedInside(_ view: NSView) -> NSRect { view.superview.map { view.convert(view.alignmentRect(forFrame: view.frame), from: $0) } ?? view.bounds }
        func settled() async throws { try await wait("AI Options to settle") { !v.openingTutorConnection && !v.aiService.isCheckingAccount && options.progress.isHidden }; options.window.layoutIfNeeded() }
        // As the user chooses in the picker.
        let copilot = "Microsoft Copilot (work or school)"
        func choose(_ title: String) throws {
            guard let item = options.providerPopup.item(withTitle: title), let action = options.providerPopup.action else { throw CopilotFailure.changed }
            options.providerPopup.select(item)
            _ = options.providerPopup.sendAction(action, to: options.providerPopup.target)
            options.window.layoutIfNeeded()
        }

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
        try check(!shown(options.requestBlock) && !options.asking && AIProviderPreference.defaultProvider == .chatGPT && options.providerPopup.titleOfSelectedItem == "ChatGPT, from OpenAI",
                  "AI Options first opens on ChatGPT, without the request for Microsoft Copilot")
        try ClaudeChecks.render(options.window, "copilot-request-first")
        try check(options.providerPopup.itemTitles == ["ChatGPT, from OpenAI", copilot, "Claude (API key)", "Google Gemini (via Antigravity)"],
                  "Microsoft Copilot is listed before it is set up, to ask IT for it")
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
            ("online AI turned off by IT, with half of the Copilot settings", ["DisableOnlineTutor": true, "CopilotTenantId": CopilotRegistration.organisation.tenant], .copilot, false, .neither),
            ("online AI turned off by IT, with Copilot required", ["DisableOnlineTutor": true, "AIProvider": "MicrosoftCopilot"], .chatGPT, false, .neither),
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
            let done = placed(options.done), doneFrame = options.done.convert(options.done.bounds, to: nil)
            let top = window.height - options.providerPopup.convert(options.providerPopup.bounds, to: nil).minY
            let gap = options.providerPopup.convert(options.providerPopup.bounds, to: nil).minY - options.status.convert(options.status.bounds, to: nil).maxY
            try check(abs(done.minY - 16) < 4 && window.contains(doneFrame) && top < 80 && gap < 30,
                      "\(name): the controls keep together at the top and Done is at the foot (\(Int(top)), \(Int(gap)) of \(Int(window.height)) points)")
            let lists: Bool = options.providerPopup.itemTitles.contains(copilot)
            try check(controls.allSatisfy { !shown($0) } && !shown(options.inUse) && shown(options.policyGuide) == (expected == .guide) &&
                      lists == (v.aiService.policy.offersCopilot || expected == .request),
                      "\(name): \(expected == .request ? "Microsoft Copilot is listed and the request is kept back until it is chosen" : expected == .guide ? "the guide alone" : "neither the request nor the guide")")
            if expected == .request {
                let inUse = v.aiService.provider, needs: Bool = v.aiService.policy.needsChoice, before: String? = options.providerPopup.titleOfSelectedItem
                try choose(copilot)
                let words: String = needs ? CopilotSetupRequest.noneChosen : CopilotSetupRequest.stillUses(inUse.name)
                let alone: Bool = controls.allSatisfy { shown($0) } && !shown(options.primary) && !shown(options.status) && !shown(options.detail) && !options.paragraphs.contains { shown($0) }
                let kept: Bool = v.aiService.provider == inUse && v.aiService.policy.needsChoice == needs && AIProviderPreference.defaultProvider == preferred
                let named: Bool = options.providerPopup.titleOfSelectedItem == copilot && options.providerPopup.isEnabled && shown(options.inUse) && options.inUse.stringValue == words
                try check(options.asking && alone && kept && named,
                          "\(name): choosing Microsoft Copilot shows the request in place of the account and sign-in, and changes no provider (\(options.inUse.stringValue))")
                if name == "no setup, ChatGPT chosen" { try ClaudeChecks.render(options.window, "copilot-request-chosen") }
                // Nothing about the request is kept: without a provider in use, the window opens again with none chosen.
                if let before { try choose(before) } else { options.window.performClose(nil); v.openAIOptions(); try await settled() }
                let away: Bool = !options.asking && controls.allSatisfy { !shown($0) } && !shown(options.inUse) && shown(options.status)
                try check(away && options.providerPopup.titleOfSelectedItem == before && v.aiService.provider == inUse && AIProviderPreference.defaultProvider == preferred,
                          "\(name): " + (before == nil ? "opening the window again" : "choosing the provider in use again") + " puts the request away")
            }
            if let picture = ["Copilot set up and chosen": "copilot-configured", "Copilot required": "copilot-required", "only the tenant ID": "copilot-partial-setup"][name] {
                try ClaudeChecks.render(options.window, picture)
            }
            if expected == .guide {
                try check(!shown(options.primary) && !shown(options.secondary) && !options.providerPopup.isEnabled && options.detail.stringValue.contains("Ask IT to check"),
                          "\(name): online AI stays blocked, with the explanation for IT")
            }
            if off || keys["DisableOnlineTutor"] != nil {
                try check(options.detail.stringValue.contains(AIConnectionText.disabledHelp) && !options.detail.stringValue.contains("Ask IT to check") && v.aiService.policy.blocked,
                          "\(name): AI Options says it is turned off, and nothing else")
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
                try choose(copilot)
                let open: Bool = options.asking && shown(options.emailIT)
                managed = keys; disabled = off; AIProviderPreference.defaultProvider = preferred
                _ = options.emailIT.sendAction(options.emailIT.action, to: options.emailIT.target)
                _ = options.copyRequest.sendAction(options.copyRequest.action, to: options.copyRequest.target)
                try check(open && drafts.count == before.0 && copies.count == before.1 && !shown(options.requestBlock) && !options.asking && !shown(options.inUse),
                          "\(name): a window that is out of date prepares no request, and puts the request away")
            }
        }

        // The request itself.
        managed = [:]; disabled = false; AIProviderPreference.defaultProvider = .chatGPT
        v.aiService.synchronise(); try await settled(); options.refresh()
        // The app has one AI service. Here the one that this check replaced is still alive, and it ends the sharing when it next
        // sees the changed choice of provider: let it do so before the sharing that this check compares.
        original.synchronise()
        v.scriptAI.open(worksheet); v.scriptAI.input.string = "QZCHAT_MARKER"; v.aiSharing.approve()
        let calls = mock.requests.count, opened = browser.count
        try choose(copilot)
        try check(options.asking && shown(options.requestBlock) && options.inUse.stringValue == "Your AI provider is still ChatGPT. Choose it above to return to its account and settings.",
                  "choosing Microsoft Copilot shows the request, and says that ChatGPT is still the provider")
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
        for width in [380.0, 440, 520, 760] as [CGFloat] {
            options.window.setContentSize(NSSize(width: width, height: 300)); options.refresh()
            options.window.contentView!.layoutSubtreeIfNeeded()
            let bounds = options.window.contentView!.bounds
            let visible = [options.providerPopup, options.emailIT, options.copyRequest, options.setupGuide, options.done]
            let whole = bounds.width <= width + 1 && visible.allSatisfy {
                bounds.contains($0.convert($0.bounds, to: nil)) && $0.frame.width >= $0.intrinsicContentSize.width - 1
            }
            if !whole {
                print("Window \(bounds)")
                for view in visible { print(view.identifier as Any, view.convert(view.bounds,to:nil), view.intrinsicContentSize) }
            }
            try check(whole, "at \(Int(width)) points every control is whole and inside the window (\(Int(bounds.height)) points high)")
            if width == 380 { try ClaudeChecks.render(options.window, "copilot-request-narrow") }
        }
        // A screen too short for it all: Done stays in view and the keyboard brings the rest into view.
        options.window.setContentSize(NSSize(width: 380, height: 200)); options.window.contentView!.layoutSubtreeIfNeeded()
        let short = options.window.contentView!.bounds
        func inView(_ view: NSView) -> Bool { view.visibleRect.insetBy(dx: -0.5, dy: -0.5).contains(placedInside(view)) && short.contains(placed(view)) }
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
            // Read from the page itself: WebKit's own list of loaded files leaves out the app's address.
            let loaded = try await v.helpPane.web.evaluateJavaScript("[...document.querySelectorAll('script[src],link[href],img[src],iframe[src]')].map(e => e.src || e.href)") as? [String] ?? []
            try check(!loaded.isEmpty && loaded.allSatisfy { $0.hasPrefix(HelpResources.origin.absoluteString) || $0.hasPrefix("data:") },
                      "the guide needs nothing from the internet (\(loaded.count) files, all in the app)")
            if let folder = ProcessInfo.processInfo.environment["STATSDIRECT_TEST_RENDER_DIR"] {
                let picture = try await v.helpPane.web.takeSnapshot(configuration: nil)
                if let tiff = picture.tiffRepresentation, let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
                    try png.write(to: URL(fileURLWithPath: folder).appendingPathComponent("copilot-guide.png"))
                }
            }
        } else {
            // The shared topic comes with the Help publication. Until then the branch must not pass as finished.
            try check(ProcessInfo.processInfo.environment["STATSDIRECT_TEST_HELP_PENDING"] == "1" && v.helpPane.notice.stringValue == HelpPane.unavailableTopicMessage,
                      "PENDING: the shared Help topic basics/copilot_setup.htm is not in this build")
        }
        try check(mock.requests.count == calls && browser.count == opened && v.aiService.loginID == nil && store.items.isEmpty, "no provider was called and no sign-in started")
        try check(v.aiService.provider == .chatGPT && v.scriptAI.input.string == "QZCHAT_MARKER" && v.aiSharing.accepted == accepted &&
                  v.aiSharing.shareDocument == sharing.0 && v.aiSharing.shareWorkbook == sharing.1, "the provider, the unsent question and the sharing choices are unchanged (\(v.aiService.provider.name); question kept \(v.scriptAI.input.string == "QZCHAT_MARKER"); sharing \(accepted) to \(v.aiSharing.accepted), \(sharing) to \((v.aiSharing.shareDocument, v.aiSharing.shareWorkbook)))")
        options.window.performClose(nil)
        v.openAIOptions(); try await settled()
        try check(options.requestResult.isHidden && options.requestText.isHidden && !options.asking && !shown(options.requestBlock) &&
                  options.providerPopup.titleOfSelectedItem == "ChatGPT, from OpenAI", "reopening AI Options starts on the provider in use, without the request or an old result")
        worksheet.title = "Script"; v.scriptAI.hide(); v.helpPane.hide(); v.aiSharing.revoke(); v.remove(worksheet)
        if let active { v.tabs.selectTabViewItem(active.item) }
    }

    /// Signed in to a stand-in ChatGPT, with work open and unsent questions in all four assistants: the request takes nothing
    /// from them, asks ChatGPT nothing and leaves them as they were.
    static func requestAccountChecks(_ v: Viewer, scratch: URL) async throws {
        let active = v.active, root = URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
        let before = Set(v.documents.map(\.id)), originalChat = v.chatGPTTutor, originalService = v.aiService
        let storage = scratch.appendingPathComponent("request-account/chatgpt-mock")
        let mock = ChatGPTTutor(executable: root.appendingPathComponent("Tests/mock-use-my-ai-server.py"), storage: storage, resources: v.root.appendingPathComponent("Tutor"))
        AIProviderPreference.defaultProvider = .chatGPT
        v.chatGPTTutor = mock
        mock.changed = { [weak v] in v?.connectionChanged() }
        v.aiService = AIService(v, credentials: FixtureCredentials(), http: FixtureHTTP(), policy: { AIProviderPolicy(managed: [:], preferred: AIProviderPreference.defaultProvider) })
        let options = v.aiOptions, mail = options.openEmail, copy = options.copyText, open = options.openBrowser
        var drafts: [URL] = [], copies: [String] = [], browser = 0
        options.openEmail = { drafts.append($0); return true }
        options.copyText = { copies.append($0); return true }
        options.openBrowser = { _ in browser += 1; return true }
        defer {
            options.window.performClose(nil)
            options.openEmail = mail; options.copyText = copy; options.openBrowser = open
            v.scriptAI.hide(); v.helpPane.hide(); v.aiSharing.revoke()
            for doc in v.documents where !before.contains(doc.id) { v.remove(doc) }
            mock.changed = nil; mock.shutdown()
            v.chatGPTTutor = originalChat; v.aiService = originalService
            if let active { v.tabs.selectTabViewItem(active.item) }
        }
        func asked() -> [String] {
            ((try? String(contentsOf: storage.appendingPathComponent("requests.jsonl"), encoding: .utf8)) ?? "").split(separator: "\n").compactMap {
                (try? JSONSerialization.jsonObject(with: Data($0.utf8)) as? [String: Any])?["method"] as? String
            }
        }
        try FileManager.default.createDirectory(at: storage, withIntermediateDirectories: true)
        try Data(#"{"account":"a"}"#.utf8).write(to: storage.appendingPathComponent("auth.json"))
        try await v.aiService.refreshAccount()
        try await wait("the stand-in account") { v.aiService.snapshot().state == .connected }
        guard let recipient = v.aiService.recipient else { throw CopilotFailure.invalidAccount }

        let book = v.newDocument(kind: "grid", title: "QZBOOK_MARKER", url: v.root.appendingPathComponent("Grid/index.html"))
        try await wait("the workbook") { (try? await book.web.evaluateJavaScript("!!window.statsDirectGrid")) as? Bool == true }
        _ = try await book.web.evaluateJavaScript("statsDirectGrid.setCellText({col:0,row:0,text:'QZCELL_MARKER'}); true")
        v.openWorksheetAI(book)
        guard let worksheet = v.worksheetAI else { throw CopilotFailure.changed }
        worksheet.input.string = "QZWORKSHEET_DRAFT"
        let report = v.newDocument(kind: "report", title: "QZREPORT_MARKER"), script = v.makeRScript(script: "QZSCRIPT_MARKER <- 1", saved: true)
        v.scriptAI.open(report); v.scriptAI.input.string = "QZREPORT_DRAFT"
        v.scriptAI.open(script); v.scriptAI.input.string = "QZSCRIPT_DRAFT"
        v.openLearning()
        guard let learning = v.documents.first(where: { $0.kind == "learn" }) else { throw CopilotFailure.changed }
        try await wait("Learning") { learning.learningRendererReady }
        _ = try await v.learningJavaScript(learning, "({value:(document.getElementById('question').value='QZLEARNING_DRAFT')})")
        v.aiSharing.approve()
        let sharing = [v.aiSharing.accepted, v.aiSharing.shareDocument, v.aiSharing.shareWorkbook], revision = v.aiSharing.revision
        let worksheetSharing = [worksheet.share.state, worksheet.confirm.state]

        // What opening AI Options asks on its own, then what the three buttons add to it.
        v.openAIOptions()
        try await wait("AI Options to settle") { options.progress.isHidden && options.status.stringValue.contains("researcher-a@example.invalid") }
        try await Task.sleep(nanoseconds: 400_000_000)
        let opening = asked()
        let copilot = "Microsoft Copilot (work or school)", chatGPT = "ChatGPT, from OpenAI"
        func shown(_ view: NSView) -> Bool { view.window != nil && !view.isHiddenOrHasHiddenAncestor }
        func choose(_ title: String) throws {
            guard let item = options.providerPopup.item(withTitle: title), let action = options.providerPopup.action else { throw CopilotFailure.changed }
            options.providerPopup.select(item)
            _ = options.providerPopup.sendAction(action, to: options.providerPopup.target)
            options.window.layoutIfNeeded()
        }
        // Everything that belongs to the provider in use.
        let rest: [NSView] = [options.status, options.detail, options.primary, options.secondary, options.modelPopup, options.allowance, options.message] + options.paragraphs
        func look() -> [Bool] { rest.map { shown($0) } }
        let under: [Bool] = look()
        let account: Bool = shown(options.status) && shown(options.secondary) && options.secondary.title == "Sign Out" && !options.paragraphs.contains { !shown($0) }
        try check(!shown(options.requestBlock) && !shown(options.inUse) && options.providerPopup.titleOfSelectedItem == chatGPT && options.providerPopup.itemTitles.contains(copilot) && account,
                  "under ChatGPT the window shows the ChatGPT account and no request for Microsoft Copilot")
        try choose(copilot)
        try check(shown(options.requestBlock) && options.providerPopup.titleOfSelectedItem == copilot && options.providerPopup.isEnabled &&
                  v.aiService.provider == .chatGPT && v.aiService.snapshot().state == .connected && v.aiService.recipient == recipient,
                  "choosing Microsoft Copilot shows the request, and ChatGPT stays the provider and stays connected")
        let still: Bool = shown(options.inUse) && options.inUse.stringValue == "Your AI provider is still ChatGPT. Choose it above to return to its account and settings."
        try check(still && !look().contains(true) && shown(options.done),
                  "the request stands below the picker in place of the account, the model and the sign-in buttons, and says which provider is still chosen")
        try ClaudeChecks.render(options.window, "copilot-request-connected")
        let hidden = ProcessInfo.processInfo.environment["STATSDIRECT_TEST_HIDDEN"] == "1"
        if !hidden { options.window.makeKeyAndOrderFront(nil); try await wait("AI Options in front") { options.window.isKeyWindow } }
        // By keyboard alone: each button takes the focus and answers to the Space bar.
        for button in [options.emailIT, options.copyRequest, options.setupGuide] {
            try check(options.window.makeFirstResponder(button) && options.window.firstResponder === button, "\(button.title) takes the keyboard")
            // A window that is not in front ignores the Space bar, so the hidden run presses the button itself.
            if hidden { button.performClick(nil) }
            for type in [NSEvent.EventType.keyDown, .keyUp] where !hidden {
                guard let key = NSEvent.keyEvent(with: type, location: .zero, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: options.window.windowNumber,
                                                 context: nil, characters: " ", charactersIgnoringModifiers: " ", isARepeat: false, keyCode: 49) else { throw CopilotFailure.changed }
                options.window.sendEvent(key)
            }
            try await Task.sleep(nanoseconds: 300_000_000)
        }
        try check(drafts.count == 1 && copies.count == 1 && v.helpPane.visible, (hidden ? "pressing each button" : "the Space bar on each button") + " opens one draft, makes one copy and opens the guide (\(drafts.count), \(copies.count), \(v.helpPane.visible))")
        let sent = drafts[0].absoluteString + "\n" + (drafts[0].absoluteString.removingPercentEncoding ?? "") + "\n" + copies[0] + "\n" + (v.helpPane.web.url?.absoluteString ?? "")
        try check(!["QZ", "MARKER", "DRAFT", "researcher", "synthetic", "Example Lab", "example.invalid", recipient].contains { sent.contains($0) },
                  "no workbook, cell, report, script, unsent question or account is in the draft, the copy or the guide's address")
        try check(asked() == opening && browser == 0, "the three buttons ask ChatGPT nothing beyond what opening AI Options asks (\(opening.count) local requests)")
        try check(v.aiService.recipient == recipient && v.aiService.snapshot().state == .connected && v.aiService.provider == .chatGPT, "the account stays connected")
        try choose(chatGPT)
        try await Task.sleep(nanoseconds: 300_000_000)
        try check(!shown(options.requestBlock) && !shown(options.inUse) && look() == under && options.providerPopup.titleOfSelectedItem == chatGPT &&
                  asked() == opening && browser == 0 && v.aiService.recipient == recipient && v.aiService.snapshot().state == .connected,
                  "choosing ChatGPT again brings back its account and buttons as they were, with no new sign-in and no call")
        try check([v.aiSharing.accepted, v.aiSharing.shareDocument, v.aiSharing.shareWorkbook] == sharing && v.aiSharing.revision == revision &&
                  [worksheet.share.state, worksheet.confirm.state] == worksheetSharing, "every sharing choice is as it was")
        let question = try await v.learningJavaScript(learning, "({value:document.getElementById('question').value})")["value"] as? String
        v.scriptAI.open(report); let reportDraft = v.scriptAI.input.string
        v.scriptAI.open(script); let scriptDraft = v.scriptAI.input.string
        v.openWorksheetAI(book)
        try check([worksheet.input.string, reportDraft, scriptDraft, question] == ["QZWORKSHEET_DRAFT", "QZREPORT_DRAFT", "QZSCRIPT_DRAFT", "QZLEARNING_DRAFT"],
                  "the unsent questions in Worksheet AI Assist, Report AI, Script AI and Learning are all kept")
    }
}
