import Cocoa
import WebKit

extension CopilotChecks {
    static func geminiIntegration(_ v: Viewer, scratch: URL) async throws {
        guard let fake = ProcessInfo.processInfo.environment["STATSDIRECT_GEMINI_FAKE"],
              FileManager.default.fileExists(atPath: fake) else { throw CopilotFailure.changed }
        let profile = scratch.appendingPathComponent("synthetic-" + UUID().uuidString)
        try FileManager.default.createDirectory(at:profile,withIntermediateDirectories:true,attributes:[.posixPermissions:0o700])
        let transport = GeminiConfiguration(executable:URL(fileURLWithPath:"/usr/bin/python3"),arguments:[fake,profile.path],idle:4,timeout:12)
        let mock = FixtureHTTP()
        var managed: [String:Any] = [:]
        v.aiService = AIService(v,credentials:FixtureCredentials(),http:mock,claudeHTTP:mock,geminiConfiguration:transport,policy:{
            AIProviderPolicy(managed:managed,preferred:AIProviderPreference.defaultProvider)
        })
        try check(AIProviderPolicy(managed:["AIProvider":"Gemini"],preferred:.chatGPT).allows(.gemini) &&
                  !AIProviderPolicy(managed:["DisableOnlineTutor":true],preferred:.gemini).allows(.gemini),
                  "Gemini can be managed and the disable policy always wins")
        let options = v.aiOptions, title = "Google Gemini"
        var opened: [URL] = []
        options.openBrowser = { opened.append($0); return true }
        guard let item = options.providerPopup.item(withTitle:title), let action = options.providerPopup.action else { throw CopilotFailure.changed }
        options.providerPopup.select(item)
        _ = options.providerPopup.sendAction(action,to:options.providerPopup.target)
        v.openAIOptions()
        try await wait("sign-in offered") { !v.openingTutorConnection && options.primary.isEnabled && options.primary.title == "Continue with Google" }
        try check(options.providerPopup.titleOfSelectedItem == title && opened.isEmpty && mock.requests.isEmpty &&
                  !FileManager.default.fileExists(atPath:profile.appendingPathComponent("calls.jsonl").path),
                  "choosing Gemini without a prior connection does not start agy, a browser or a network request")
        options.primary.performClick(nil)
        try await wait("synthetic connection") { !v.openingTutorConnection && v.aiService.recipient != nil && options.secondary.title == "Disconnect" }
        try check(options.modelPopup.isEnabled && options.modelPopup.numberOfItems == 2, "only Gemini models offered after connection")
        try check(options.status.stringValue.contains("learner@example.test") && !options.googleTerms.isHidden,
                  "Gemini identity and Antigravity terms visible")
        for width: CGFloat in [340,520] {
            options.window.setContentSize(NSSize(width:width, height:440))
            options.refresh()
            guard let content = options.window.contentView else { throw CopilotFailure.changed }
            content.layoutSubtreeIfNeeded()
            let controls: [NSView] = [options.providerPopup,options.modelPopup,options.secondary,options.done]
            try check(content.bounds.width <= width+1 && controls.allSatisfy {
                $0.frame.width >= $0.intrinsicContentSize.width-1 && content.bounds.contains($0.convert($0.bounds,to:nil))
            }, "Gemini provider, model, disconnect and Done fit at \(Int(width)) points")
            try ClaudeChecks.render(options.window,"gemini-" + String(Int(width)))
        }
        guard let modelAction = options.modelPopup.action else { throw CopilotFailure.changed }
        options.modelPopup.selectItem(at:1)
        _ = options.modelPopup.sendAction(modelAction,to:options.modelPopup.target)
        options.window.performClose(nil)
        func file(_ name:String) -> URL { profile.appendingPathComponent(name) }
        func recorded(_ name:String = "prompts") -> [String] {
            let data = (try? String(contentsOf:file(name + ".jsonl"), encoding:.utf8)) ?? ""
            return data.split(separator:"\n").compactMap { try? JSONDecoder().decode(String.self, from:Data($0.utf8)) }
        }
        func lastPayload() throws -> [String:Any] {
            guard let prompt = recorded().last, let line = prompt.split(separator:"\n").last,
                  let payload = try JSONSerialization.jsonObject(with:Data(line.utf8)) as? [String:Any] else { throw CopilotFailure.invalidReply }
            return payload
        }
        func grid(_ doc: Document,_ script: String) async throws {
            _ = try await doc.web.callAsyncJavaScript(script + ";return true",arguments:[:],in:nil,contentWorld:.page)
        }
        guard let worksheet = v.active else { throw CopilotFailure.changed }
        v.openWorksheetAI(worksheet)
        guard let pane = v.worksheetAI else { throw CopilotFailure.changed }
        func ask(_ text:String) async throws {
            pane.input.string = text
            pane.send()
            try await wait("complete Gemini turn or permission card") { !pane.isBusy }
        }
        let starter = "document.querySelector('#messages .worksheet-starters [data-worksheet-starter=openExample]:enabled')"
        try await wait("public Example starter") {
            guard pane.visible, worksheet.gridPageReady, !worksheet.web.isLoading,
                  worksheet.pendingWorkbook == nil, worksheet.aiWorksheet != nil, !v.aiService.isCheckingAccount else { return false }
            return (try? await pane.transcript.web.evaluateJavaScript("!!" + starter)) as? Bool == true
        }
        _ = try await pane.transcript.web.evaluateJavaScript(starter + ".click()")
        try await wait("Example sharing") {
            guard let book = v.active, book.isDistributedExample, book.pendingWorkbook == nil, book.aiWorksheet?.hasData == true else { return false }
            return pane.workbookID == book.id && pane.share.state == .on && pane.confirm.state == .on
        }
        guard let book = v.active else { throw CopilotFailure.changed }
        try check(recorded().isEmpty && pane.sharingButton.title == "Sharing the public Example workbook",
                  "the verified Example starts shared in this conversation only and has made no requests")
        func select(_ n:Int) async throws {
            try await grid(book,"statsDirectGrid.selectCells({x:0,y:1,width:2,height:\(n)})")
            try await wait("PEFR selection") { book.aiWorksheet?.label.contains("A2:B\(n+1)") == true }
        }
        try await select(9)
        pane.helpChoose.performClick(nil)
        try await wait("local goal") { !pane.isBusy && pane.clarification?.card.dimension == "goal" && pane.guidanceFingerprint != nil }
        _ = await pane.answerClarification("within",token:pane.guidanceToken)
        try await wait("local scale") { pane.clarification?.card.dimension == "scale" && pane.guidanceFingerprint != nil }
        _ = await pane.answerClarification("interval",token:pane.guidanceToken)
        try await wait("local distribution") { pane.distribution?.card.check?.pairCount == 9 }
        let decision = pane.distribution?.card.check
        try check(recorded().isEmpty && decision?.suggestedBranch == "normal" && decision?.methods["normal"] == "TPaired",
                  "local nine-pair diagnostics keep the paired t default without contacting Gemini")
        for n in [5,9] {
            try await select(n)
            let question = "Use just my selected \(n) pairs"
            let count = recorded().count
            try await ask(question)
            try check(recorded().count == count+1 && recorded("models").last == "gemini-hydrogen",
                      "one request, selected Gemini model, no automatic retry")
            let result = try lastPayload()
            let snapshots = result["approvedSnapshots"] as? [[String:Any]] ?? []
            try check(result["currentQuestion"] as? String == question && snapshots.count == 1 &&
                      snapshots.first?["rowCount"] as? Int == n && snapshots.first?["lastRow"] as? Int == n+1 &&
                      snapshots.first?["rowCoverage"] == nil,
                      "only the selected \(n) pairs, without unselected bounds")
            try verifyR(snapshots.first,expected:n == 5 ? 62.6 : 56.11111111111111,count:n)
            try await wait("local dispatch receipt") {
                let text = try? await pane.transcript.web.evaluateJavaScript("Array.from(document.querySelectorAll('article.assistant')).at(-1)?.textContent")
                return (text as? String)?.contains("A2:B\(n+1)") == true
            }
        }
        try await grid(book,"statsDirectGrid.setCellText({col:0,row:2,text:'EDIT_PRIVATE_SENTINEL'})")
        try await wait("Example sharing withdrawn") { book.gridDirty && pane.share.state == .off && pane.confirm.state == .off }
        try await ask("Teach me about sample designs")
        let afterEdit = try lastPayload()
        try check((afterEdit["approvedSnapshots"] as? [Any])?.isEmpty == true &&
                  (afterEdit["earlierMessages"] as? [Any])?.isEmpty == true &&
                  recorded().last?.contains("EDIT_PRIVATE_SENTINEL") == false,
                  "editing the public Example ends approval and excludes earlier data")
        let report = v.makeReport()
        report.title = "PRIVATE_REPORT_TITLE"
        for marker in ["QZ_OLDER_RESULT","QZ_LATEST_RESULT"] {
            v.appendReport(ReportEntry(id:UUID().uuidString,title:"Paired Student t test",operation:"TPaired",
                body:"<p>Mean of differences = 56.111111 (n = 9)</p><p>\(marker)</p>",record:nil),to:report)
            try await wait("new visible result") {
                let text = try? await report.web.evaluateJavaScript("document.body.innerText")
                return v.active === report && (text as? String)?.contains(marker) == true && pane.visible
            }
        }
        let previous = recorded().count
        try await ask("Interpret these results")
        try check(pane.clarification?.card.reportID == report.id && recorded().count == previous, "no report read before permission")
        try await ask("No.")
        try check(pane.clarification == nil && recorded().count == previous, "declining the report stays local")
        try await ask("Explain these results")
        try check(pane.clarification?.card.reportID == report.id && recorded().count == previous, "a new request needs its own approval")
        try await ask("Yes.")
        let reply = try lastPayload(), request = recorded().last ?? ""
        try check(recorded().count == previous + 1 && reply["currentQuestion"] as? String == "Explain these results" &&
                  request.contains("QZ_LATEST_RESULT") && !request.contains("QZ_OLDER_RESULT") && !request.contains("PRIVATE_REPORT_TITLE") &&
                  !request.contains("EDIT_PRIVATE_SENTINEL") && !request.contains("Interpret these results") &&
                  (reply["earlierMessages"] as? [Any])?.isEmpty == true && pane.share.state == .off,
                  "independent one-use approval resumes the question with one result and no workbook or history")
        try await ask("What is the purpose of a protocol?")
        try check(recorded().count == previous + 2 && recorded().last?.contains("QZ_LATEST_RESULT") == false,
                  "the one-use result does not accompany a later turn")
        try "partial".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        pane.input.string = "Partial response"
        pane.send()
        try await wait("interruptible answer") { pane.isBusy && pane.stopButton.isEnabled && recorded().count == previous+3 }
        pane.stopButton.performClick(nil)
        try await wait("stop and drain") { !pane.isBusy && recorded("rpc").contains("session/cancel") }
        try "".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        try await ask("A new question after Stop")
        try check(recorded().count == previous+4 && recorded().last?.contains("Partial response") == false,
                  "Stop is bounded, does not retry and leaves the next question usable")
        let ai = v.scriptAI
        ai.open(report)
        try await wait("Gemini report pane") { ai.visible && !ai.isBusy && v.aiService.account != nil }
        ai.shareScript.state = .on
        ai.sharingChanged()
        v.aiSharing.approve()
        ai.updateConnection()
        func sendFromPane(_ question:String) async throws -> String {
            let old = recorded().count
            ai.input.string = question
            ai.send()
            try await wait("Gemini document reply") { !ai.isBusy }
            try check(recorded().count == old + 1, "quick Send dispatches once after opening the document (\(ai.notice.stringValue))")
            return recorded().last ?? ""
        }
        let reportPrompt = try await sendFromPane("Explain the report QZ_REPORT_ONLY")
        try check(reportPrompt.contains("QZ_LATEST_RESULT") && !reportPrompt.contains("EDIT_PRIVATE_SENTINEL") &&
                  !reportPrompt.contains("A new question after Stop"), "Report AI uses only its own approved material")
        let script = v.makeRScript(script:"print('QZ_SCRIPT_ONLY')",saved:true)
        ai.open(script)
        ai.shareScript.state = .on
        ai.sharingChanged()
        v.aiSharing.approve()
        ai.updateConnection()
        let scriptPrompt = try await sendFromPane("Talk me through this script")
        try check(scriptPrompt.contains("QZ_SCRIPT_ONLY") && !scriptPrompt.contains("QZ_REPORT_ONLY") &&
                  !scriptPrompt.contains("QZ_LATEST_RESULT"), "Script AI keeps the approved script separate from Report AI")
        ai.shareScript.state = .off
        ai.sharingChanged()
        let plain = try await sendFromPane("What else should I learn?")
        try check(!plain.contains("QZ_SCRIPT_ONLY") && !plain.contains("Talk me through this script"),
                  "turning off script sharing retires its excerpts and previous questions")
        v.openLearning()
        guard let learning = v.documents.first(where:{$0.kind == "learn"}) else { throw CopilotFailure.changed }
        try await wait("Gemini Learning") { learning.learningRendererReady }
        learning.learningSourceID = "__none__"
        try await wait("Gemini Learning account on Send") {
            let hint = try? await learning.web.evaluateJavaScript("document.getElementById('sendHelp')?.textContent")
            return (hint as? String)?.contains("Google Gemini as learner@example.test") == true
        }
        func lesson(_ text:String) async throws -> String {
            let sent = recorded().count
            _ = try await v.learningJavaScript(learning,"({ok:(document.getElementById('question').value='\(text)',document.getElementById('send').click(),true)})")
            try await wait("Gemini lesson answer") {
                guard let messages = learning.learningState?["conversation"] as? [[String:Any]] else { return false }
                return learning.learningTask == nil && recorded().count == sent+1 && messages.last?["text"] as? String == "Synthetic Gemini reply."
            }
            return recorded().last ?? ""
        }
        let lessonA = try await lesson("What is variation QZ_LESSON_A?")
        try check(lessonA.contains("QZ_LESSON_A") && !lessonA.contains("QZ_SCRIPT_ONLY") && !lessonA.contains("QZ_LATEST_RESULT") &&
                  !lessonA.contains("EDIT_PRIVATE_SENTINEL"), "lessons-only mode includes no open documents")
        let original = v.aiService.recipient
        v.openAIOptions()
        try await wait("disconnect available") { !v.openingTutorConnection && options.secondary.title == "Disconnect" && options.secondary.isEnabled }
        options.secondary.performClick(nil)
        try await wait("Gemini disconnected") { v.aiService.recipient == nil && options.primary.title == "Continue with Google" }
        try "second@example.test".write(to:file("next-account.txt"),atomically:true,encoding:.utf8)
        options.primary.performClick(nil)
        try await wait("second Gemini account") {
            !v.openingTutorConnection && v.aiService.recipient != nil && v.aiService.recipient != original && options.status.stringValue.contains("second@example.test")
        }
        options.window.performClose(nil)
        try await wait("new Learning identity") {
            let hint = try? await learning.web.evaluateJavaScript("document.getElementById('sendHelp')?.textContent")
            return (hint as? String)?.contains("Google Gemini as second@example.test") == true
        }
        let lessonB = try await lesson("Discuss standard deviation QZ_LESSON_B")
        try check(lessonB.contains("QZ_LESSON_B") && !lessonB.contains("QZ_LESSON_A") && !lessonB.contains("learner@example.test") &&
                  !lessonB.contains("QZ_LATEST_RESULT"), "no account A history or document permission in account B's question")
        managed = ["AIProvider":"MicrosoftCopilot","CopilotTenantId":mock.config.tenant,"CopilotClientId":mock.config.client]
        v.aiService.synchronise()
        try check(v.aiService.provider == .copilot && v.aiService.recipient == nil && mock.requests.isEmpty && opened.isEmpty,
                  "Copilot-only policy retires the Gemini connection without transferring or retrying the turn")
    }
}
