import Cocoa
import WebKit

/// Reporting an unsuitable AI answer to StatsDirect (Windows 5.4.30, AnswerReportChecks): last in the More menu of AI Assist and of the
/// assistant beside an R script, and in the right-click menu of a conversation, once there is an answer from the AI. The draft holds
/// nothing of the conversation, the worksheet or the account. No service is reached and no email program opens: the checks take the draft.
extension CopilotChecks {
    /// Closes the menu that a right-click opens at once, and keeps it when it has closed. With STATSDIRECT_TEST_HOLD_MENU it stays for
    /// so many seconds, for a picture of it.
    @MainActor final class MenuProbe: NSObject {
        var menu: NSMenu?
        private var tracking: NSMenu?
        let hold = Double(ProcessInfo.processInfo.environment["STATSDIRECT_TEST_HOLD_MENU"] ?? "") ?? 0
        @objc func opened(_ note: Notification) {
            guard let menu = note.object as? NSMenu else { return }
            tracking = menu
            DispatchQueue.main.asyncAfter(deadline: .now() + hold) { menu.cancelTracking() }
        }
        @objc func closed(_ note: Notification) {
            guard let ended = note.object as? NSMenu, ended === tracking else { return }
            menu = ended
        }
    }
    /// The lines of the menu that WebKit opens for a right-click over an element of a page. None where no menu opens.
    static func rightClick(_ web: WKWebView, _ element: String) async throws -> [NSMenuItem] {
        // A new conversation is hidden until it has been drawn, and nobody can click on it before.
        try await wait("the page to right-click at \(element)") { !web.isHiddenOrHasHiddenAncestor }
        let name = String(decoding: try JSONEncoder().encode(element), as: UTF8.self)
        let place = """
            (()=>{const e=document.querySelector(\(name));if(!e)return null;e.scrollIntoView({block:'center'});const r=e.getBoundingClientRect();
            const left=Math.max(r.left,0),top=Math.max(r.top,0),bottom=Math.min(r.bottom,innerHeight),x=left+Math.min((Math.min(r.right,innerWidth)-left)/2,30);
            const y=[top+12,(top+bottom)/2,bottom-12].find(y=>e.contains(document.elementFromPoint(x,y)));if(y===undefined)return null;
            window.rightClicked=false;document.addEventListener('contextmenu',x=>{window.rightClicked=x.isTrusted},{once:true,capture:true});
            return [x,y]})()
            """
        guard let at = try await web.evaluateJavaScript(place) as? [Double], let window = web.window else {
            try check(false, "nothing to right-click at \(element)"); return []
        }
        let probe = MenuProbe(), center = NotificationCenter.default
        center.addObserver(probe, selector: #selector(MenuProbe.opened(_:)), name: NSMenu.didBeginTrackingNotification, object: nil)
        center.addObserver(probe, selector: #selector(MenuProbe.closed(_:)), name: NSMenu.didEndTrackingNotification, object: nil)
        defer { center.removeObserver(probe) }
        let point = web.convert(NSPoint(x: at[0], y: web.isFlipped ? at[1] : web.bounds.height - at[1]), to: nil)
        for type in [NSEvent.EventType.rightMouseDown, .rightMouseUp] {
            guard let event = NSEvent.mouseEvent(with: type, location: point, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                                 windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: 1,
                                                 pressure: type == .rightMouseDown ? 1 : 0) else { throw CopilotFailure.changed }
            window.sendEvent(event)
        }
        var arrived = false
        for _ in 0..<60 where !arrived {
            try await Task.sleep(nanoseconds: 50_000_000)
            arrived = (try? await web.evaluateJavaScript("window.rightClicked")) as? Bool == true
        }
        let hit = window.contentView?.superview.flatMap { $0.hitTest($0.convert(point, from: nil)) }
        if !arrived { try check(false, "the right-click at \(element) reaches the page: \(at) in \(web.bounds), zoom \(web.pageZoom), on \(hit.map { String(describing: type(of: $0)) } ?? "nothing")") }
        for _ in 0..<(20 + Int(probe.hold * 20)) where probe.menu == nil { try await Task.sleep(nanoseconds: 50_000_000) }
        return probe.menu?.items.filter { !$0.isSeparatorItem && !$0.isHidden } ?? []
    }
    static func choose(_ item: NSMenuItem?) throws {
        guard let item, item.isEnabled, let action = item.action else { throw CopilotFailure.changed }
        NSApp.sendAction(action, to: item.target, from: item)
    }

    static func answerReportChecks(_ v: Viewer) async throws {
        let command = "Report an AI answer…", asked = "How do I compare two independent groups?"
        let store = ClaudeTestStore(), transport = ClaudeTestTransport()
        v.aiService.shutdown()
        v.aiService = AIService(v, credentials: FixtureCredentials(), http: FixtureHTTP(), claudeCredentials: store, claudeHTTP: transport, policy: {
            AIProviderPolicy(managed: ["AIProvider": "Claude"], preferred: .claude)
        })
        var drafts: [String] = [], mail = true
        v.aiService.openMailDraft = { guard mail else { return false }; drafts.append($0.absoluteString); return true }
        v.aiService.synchronise()
        try await v.aiService.claude?.verify(ClaudeTestTransport.a)
        try await wait("Claude for the report of an answer") { v.aiService.recipient != nil && !v.aiService.isCheckingAccount }
        v.aiSharing.approve()
        func control(_ view: NSView, _ id: String) -> NSView? {
            if view.identifier?.rawValue == id { return view }
            for child in view.subviews { if let found = control(child, id) { return found } }
            return nil
        }
        /// The More button of a pane as its menu opens, with the lines that show.
        func more(_ view: NSView, _ id: String) throws -> (button: NSPopUpButton, lines: [NSMenuItem]) {
            guard let button = control(view, id) as? NSPopUpButton, let menu = button.menu else { throw CopilotFailure.changed }
            menu.delegate?.menuNeedsUpdate?(menu)
            return (button, menu.items.dropFirst().filter { !$0.isHidden && !$0.isSeparatorItem })
        }
        func offers(_ lines: [NSMenuItem]) -> Bool { lines.contains { $0.title == command } }

        // AI Assist on a worksheet.
        guard let worksheet = v.documents.first(where: { $0.kind == "grid" }) else { throw CopilotFailure.changed }
        v.tabs.selectTabViewItem(worksheet.item)
        v.openWorksheetAI(worksheet)
        guard let pane = v.worksheetAI else { throw CopilotFailure.changed }
        try await wait("the worksheet pane for the report") { pane.visible && !worksheet.web.isLoading && worksheet.aiWorksheet != nil && !pane.isBusy }
        _ = try await worksheet.web.callAsyncJavaScript("['PRIVATE_LABEL','26','53','68'].forEach((text,row)=>statsDirectGrid.setCellText({col:0,row,text}));return true",
                                                        arguments: [:], in: nil, contentWorld: .page)
        let page: WKWebView = pane.transcript.web, menu = "worksheet-ai-more"
        try choose(more(pane.view, menu).lines.first { $0.title == "New conversation" })
        let before: Int = transport.messages.count
        let empty: [NSMenuItem] = try await rightClick(page, "body")
        try check(!offers(try more(pane.view, menu).lines) && !offers(empty), "without an answer neither the More menu nor the right-click menu offers a report")
        try check(!empty.contains { $0.title == "Reload" }, "the page of a conversation offers no Reload: \(empty.map(\.title))")
        pane.input.string = "What is a standard deviation?"
        pane.send()
        try await wait("the answer on this computer") { !pane.isBusy && pane.conversationMessages.last?["role"] == "assistant" }
        let own: [NSMenuItem] = try await rightClick(page, ".message.assistant")
        try check(transport.messages.count == before && !offers(try more(pane.view, menu).lines) && !offers(own),
                  "what StatsDirect answers on this computer is no AI answer to report")
        pane.input.string = asked
        pane.send()
        try await wait("Claude's answer") { !pane.isBusy && transport.messages.count == before + 1 && pane.conversationMessages.last?["role"] == "assistant" }
        let answer: String = pane.conversationMessages.last?["text"] ?? ""
        var lines: [NSMenuItem] = try more(pane.view, menu).lines
        try check(!answer.isEmpty && lines.last?.title == command && lines.last?.isEnabled == true, "with an answer the report is the last line of the More menu")
        try choose(lines.last)
        let version: String = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? ""
        let head = "mailto:info@statsdirect.com?subject=AI%20answer%20in%20StatsDirect&body="
        guard drafts.count == 1, drafts[0].hasPrefix(head), let body = String(drafts[0].dropFirst(head.count)).removingPercentEncoding else {
            try check(false, "the report opens one email draft to StatsDirect: \(drafts)"); return
        }
        let wanted = "I would like to report an AI answer in StatsDirect \(version) for Mac.\r\nAI provider: Claude\r\n\r\n"
            + "What is wrong with the answer:\r\n\r\n\r\nThe answer (optional; please leave out anything confidential):\r\n\r\n"
        try check(!version.isEmpty && drafts[0].count < 1000 && body == wanted,
                  "the report is an email draft to StatsDirect with the version and the provider: \(body.replacingOccurrences(of: "\r\n", with: " / "))")
        let secrets: [String] = [worksheet.title, "PRIVATE_LABEL", asked, answer, v.aiService.recipient ?? "", v.aiService.account?.email ?? ""]
        try check(secrets.allSatisfy { $0.isEmpty || body.range(of: $0, options: .caseInsensitive) == nil },
                  "nothing of the question, the answer, the workbook or the account is in the draft")
        lines = try await rightClick(page, ".message.assistant:last-of-type")
        try check(lines.last?.title == command && !lines.contains { $0.title == "Reload" }, "the right-click menu ends with the report: \(lines.map(\.title))")
        try choose(lines.last)
        try check(drafts.count == 2 && drafts[1] == drafts[0], "the right-click menu opens the same draft")
        mail = false
        pane.input.string = "My next question"
        try choose(more(pane.view, menu).lines.last)
        let notice: String = (control(pane.view, "worksheet-ai-notice") as? NSTextField)?.stringValue ?? ""
        try check(drafts.count == 2 && notice == "Couldn’t open your email app. Please write to info@statsdirect.com." && pane.input.string == "My next question",
                  "without an email app the pane gives the address and keeps the next question: \(notice)")
        pane.input.string = ""
        try choose(more(pane.view, menu).lines.first { $0.title == "New conversation" })
        let again: [NSMenuItem] = try await rightClick(page, "body")
        try check(!offers(try more(pane.view, menu).lines) && !offers(again), "a new conversation has nothing to report")

        // The assistant beside an R script.
        mail = true
        let script = v.makeRScript(script: "print('PRIVATE_SCRIPT')", saved: true), ai = v.scriptAI
        v.tabs.selectTabViewItem(script.item)
        ai.open(script)
        try await wait("the script pane for the report") { ai.visible && ai.scriptID == script.id && !ai.isBusy }
        try check(!offers(try more(ai.view, "script-ai-more").lines), "a script's conversation starts with nothing to report")
        // The question alone: what earlier checks left ticked to share would wait here for the user's agreement.
        for box in [ai.shareScript, ai.shareWorkbook] { box.state = .off }
        ai.sharingChanged()
        ai.input.string = asked
        ai.send()
        try await wait("Claude's answer beside the script") { !ai.isBusy && ai.conversation?.messages.last?["role"] == "assistant" }
        lines = try more(ai.view, "script-ai-more").lines
        try check(lines.last?.title == command, "beside a script the report is the last line of the More menu too: \(lines.map(\.title))")
        try choose(lines.last)
        lines = try await rightClick(ai.transcript.web, ".message.assistant:last-of-type")
        try choose(lines.last)
        try check(drafts.count == 4 && drafts.allSatisfy { $0 == drafts[0] }, "both menus beside a script open the same draft: \(lines.map(\.title))")
        mail = false
        try choose(more(ai.view, "script-ai-more").lines.last)
        try check(ai.notice.stringValue == AnswerReport.noMail, "without an email app the script pane gives the address")

        // Learning: the tutor's conversation only, and not for the study guide that opens a lesson.
        mail = true
        v.openLearning()
        guard let learning = v.documents.first(where: { $0.kind == "learn" }) else { throw CopilotFailure.changed }
        try await wait("Learning for the report") { learning.learningRendererReady && !learning.web.isLoading }
        learning.learningSourceID = "__none__"
        func inPage(_ code: String) async -> Any? { try? await learning.web.evaluateJavaScript(code) }
        try await wait("Claude named in Learning") { (await inPage("document.getElementById('sendHelp')?.textContent") as? String)?.contains("Claude") == true }
        let answers = "[...document.querySelectorAll('#messages .message:not(.user) .message-label')].map(x=>x.textContent).join('|')"
        // The last lesson: earlier checks may have asked the tutor in the first one.
        _ = await inPage("[...document.querySelectorAll('#lessons [data-lesson]')].at(-1).click();true")
        try await wait("a lesson with nothing but its study guide") {
            let labels = (await inPage(answers) as? String ?? "").split(separator: "|")
            return !labels.isEmpty && labels.allSatisfy { $0.hasPrefix("STUDY GUIDE") }
        }
        let guides = await inPage(answers) as? String ?? "?"
        let guide: [NSMenuItem] = try await rightClick(learning.web, "#messages")
        try check(!offers(guide), "a lesson's study guide is no AI answer to report: \(guides)")
        let questions: Int = transport.messages.count
        _ = try await v.learningJavaScript(learning, "({ok:(document.getElementById('question').value=\(v.jsString(asked)),document.getElementById('send').click(),true)})")
        try await wait("the tutor's answer") { transport.messages.count == questions + 1 && learning.learningTask == nil }
        try await wait("the tutor's answer on the page") { await inPage("!document.getElementById('streamedReply')&&" + answers + ".includes('TUTOR')") as? Bool == true }
        var beside: [NSMenuItem] = []
        for element in ["#lessons", "main h1"] { beside += try await rightClick(learning.web, element) }
        try check(!offers(beside), "the lessons beside the tutor keep the browser's own menu: \(beside.map(\.title))")
        let reply = "#messages .message:not(.user):last-of-type"
        lines = try await rightClick(learning.web, reply)
        try check(lines.last?.title == command, "the report ends the right-click menu over the tutor's conversation: \(lines.map(\.title))")
        try choose(lines.last)
        try check(drafts.count == 5 && drafts[4] == drafts[0], "Learning opens the same draft")
        mail = false
        try choose(try await rightClick(learning.web, reply).last)
        try await wait("Learning's notice") { await inPage("document.getElementById('notice')?.textContent") as? String == AnswerReport.noMail }
        try check(drafts.count == 5, "without an email app Learning gives the address")
        _ = try? await learning.web.evaluateJavaScript("window.webkit.messageHandlers.statsDirectLearn.postMessage({action:'answerMenu',answer:true});true")
        let left: [NSMenuItem] = try await rightClick(learning.web, "#lessons")
        try check(!offers(left), "the page answers anew for each right-click")

        // What counts as an answer, and the name of each provider in the draft.
        let yes: [[String: String]] = [["role": "assistant", "text": "x", "model": "m"], ["role": "assistant", "text": "x", "incomplete": "true"]]
        let no: [[String: String]] = [["role": "user", "text": "x"], ["role": "assistant", "text": "x", "local": "true", "model": "m"],
                                     ["role": "assistant", "text": "x", "localOnly": "true"],
                                     ["role": "assistant", "text": WorksheetAIPane.noReply, "incomplete": "true"],
                                     ["role": "assistant", "text": WorksheetAIPane.stoppedBeforeText, "incomplete": "true"],
                                     ["role": "assistant", "text": "x", "incomplete": "true", "permissionAcknowledgment": "true"]]
        try check(yes.allSatisfy(AnswerReport.isAnswer) && !no.contains(where: AnswerReport.isAnswer), "a finished or stopped reply is an answer from the AI, and StatsDirect's own lines are not")
        let names: [String] = [AIProvider.chatGPT, .copilot, .claude, .gemini].map { AnswerReport.body(provider: $0.name, version: "1.3.5").components(separatedBy: "\n")[1] }
        try check(names == ["AI provider: ChatGPT", "AI provider: Microsoft Copilot", "AI provider: Claude", "AI provider: Google Gemini"], "the draft names each provider: \(names)")
    }
}
