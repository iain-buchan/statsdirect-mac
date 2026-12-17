import Cocoa
import WebKit

extension RConsoleIntegrationTests {
    /// Qualifies the production console's AI entry point and approved snapshots
    /// against a local protocol fixture. No real account or external AI is used.
    @MainActor static func consoleAIChecks(_ viewer: Viewer, _ doc: Document) async throws -> [URL] {
        guard let pane = doc.rConsolePane else {
            throw ChatGPTTutor.Failure(message: "The AI fixture requires the production R console")
        }
        let root = URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
        let storageRoot = root.appendingPathComponent(".build/r-console-ai-" + UUID().uuidString)
        let storage = storageRoot.appendingPathComponent("chatgpt-mock")
        let originalProvider = viewer.chatGPTTutor
        let originalPolicy = UserDefaults.standard.object(forKey: "DisableOnlineTutor")
        let originalDataID = viewer.aiSharing.dataDocumentID
        let originalAnalysisSourceID = viewer.analysisSourceID
        let originalAccepted = viewer.aiSharing.accepted
        let originalApprovedIDs = Set(viewer.documents.filter {
            $0.kind == "grid" && viewer.aiSharing.accepts([$0.id])
        }.map(\.id))
        let originalShareDocument = viewer.aiSharing.shareDocument
        let originalShareWorkbook = viewer.aiSharing.shareWorkbook
        let originalDocumentIDs = Set(viewer.documents.map(\.id))
        let mock = ChatGPTTutor(executable: root.appendingPathComponent("Tests/mock-script-ai-server.py"),
                               storage: storage, resources: viewer.root.appendingPathComponent("Tutor"))
        let ai = viewer.scriptAI
        var createdDirectories: [URL] = []
        var completed = false
        defer {
            ai.hide()
            mock.changed = nil; mock.shutdown()
            viewer.chatGPTTutor = originalProvider
            for extra in viewer.documents.filter({ !originalDocumentIDs.contains($0.id) }) {
                let directory = extra.rConsolePane?.session.workingDirectory
                extra.rConsolePane?.shutdown(); extra.rPane?.shutdown(); viewer.remove(extra)
                if !completed, let directory { try? FileManager.default.removeItem(at: directory) }
            }
            viewer.tabs.selectTabViewItem(doc.item)
            viewer.analysisSourceID = originalAnalysisSourceID
            viewer.aiSharing.selectDataDocument(originalDataID)
            viewer.aiSharing.revoke()
            if originalAccepted { viewer.aiSharing.approve(originalApprovedIDs) }
            viewer.aiSharing.shareDocument = originalShareDocument
            viewer.aiSharing.shareWorkbook = originalShareWorkbook
            if let originalPolicy { UserDefaults.standard.set(originalPolicy, forKey: "DisableOnlineTutor") }
            else { UserDefaults.standard.removeObject(forKey: "DisableOnlineTutor") }
            try? FileManager.default.removeItem(at: storageRoot)
        }
        UserDefaults.standard.set(false, forKey: "DisableOnlineTutor")
        viewer.chatGPTTutor = mock
        mock.changed = { [weak viewer] in viewer?.scriptAI.updateConnection() }
        viewer.aiSharing.revoke()
        viewer.aiSharing.shareDocument = false; viewer.aiSharing.shareWorkbook = false

        func requests() -> [[String: Any]] {
            let lines = (try? String(contentsOf: storage.appendingPathComponent("requests.jsonl"), encoding: .utf8)) ?? ""
            return lines.split(separator: "\n").compactMap {
                (try? JSONSerialization.jsonObject(with: Data($0.utf8))) as? [String: Any]
            }
        }
        func turns() -> [[String: Any]] { requests().filter { $0["method"] as? String == "turn/start" } }
        func lastContext() throws -> [String: Any] {
            guard let params = turns().last?["params"] as? [String: Any],
                  let input = params["input"] as? [[String: Any]], let text = input.first?["text"] as? String,
                  let body = text.split(separator: "\n", maxSplits: 1).last,
                  let payload = try JSONSerialization.jsonObject(with: Data(body.utf8)) as? [String: Any],
                  let reference = payload["referenceContext"] as? String,
                  let context = try JSONSerialization.jsonObject(with: Data(reference.utf8)) as? [String: Any] else {
                throw ChatGPTTutor.Failure(message: "The local console AI fixture recorded no valid reference context")
            }
            return context
        }
        func transcriptText() async -> String {
            (try? await ai.transcript.web.evaluateJavaScript("document.body.innerText")) as? String ?? ""
        }
        func setSource(_ source: String) async throws {
            _ = try await evaluate(doc, """
            (() => {const input=document.getElementById('script-source');
              input.value=\(try literal(source)); input.dispatchEvent(new Event('input',{bubbles:true})); return true;})()
            """)
            try await wait("console source reaching the native AI snapshot") { pane.sourceText == source }
        }

        try await makeConsoleVisible(viewer, doc)
        try await ready(doc)
        try await console(doc, "live_keep <- 40L; cat('AI_CONSOLE_CONTEXT_READY\\n')")
        try await expectOutput(doc, "AI_CONSOLE_CONTEXT_READY\n")
        let approvedSource = "before <- c(312,242,340,388,296,254,391,402,290)\nafter <- c(300,201,232,312,220,256,328,330,231)\nconsole_ai_must_not_execute <- TRUE"
        try await setSource(approvedSource)
        let approvedOutput = String(pane.outputText.suffix(8000))
        _ = try await evaluate(doc, "document.getElementById('ai').click(); true")
        try await wait("the production console AI toolbar opening its dock") { ai.visible && ai.scriptID == doc.id }
        try check(viewer.workspaceSplit.arrangedSubviews.count == 2 && ai.view.window === viewer.window,
                  "the production WebKit console AI button opens the dock beside its own script")
        try check(turns().isEmpty && !requests().contains { $0["method"] as? String == "thread/start" },
                  "opening console AI sends no question or document contents")

        _ = try await mock.signIn(); try await mock.refreshAccount(); ai.updateConnection()
        ai.input.string = "NO_SHARING"; ai.sendButton.performClick(nil)
        try await wait("question-only console AI reply") {
            let text = await transcriptText(); return !ai.isBusy && text.contains("General R guidance")
        }
        let questionOnly = try lastContext()
        try check((questionOnly["documents"] as? [Any])?.isEmpty == true && questionOnly["currentScript"] == nil,
                  "console AI question-only mode excludes the open script and all R output")

        ai.shareScript.state = .on; ai.shareWorkbook.state = .off; ai.sharingChanged()
        let countBeforeConfirmation = turns().count
        ai.input.string = "PEFR_CONTEXT"; ai.send()
        try check(!ai.isBusy && turns().count == countBeforeConfirmation && !ai.sendButton.isEnabled,
                  "console AI refuses source and output sharing before session confirmation")
        ai.acknowledgement.performClick(nil)
        try check(viewer.aiSharing.accepted && ai.contextPanel.isHidden && ai.sendButton.isEnabled,
                  "one session confirmation enables console sharing and collapses its controls")
        ai.sendButton.performClick(nil)
        try await wait("approved console AI code reply") {
            guard !ai.isBusy else { return false }
            return (try? await ai.transcript.web.evaluateJavaScript(
                "document.querySelector('article.assistant:last-child details code:last-of-type')!==null && document.querySelector('article.assistant:last-child details').textContent.includes('wilcox.test')")) as? Bool == true
        }
        let shared = try lastContext(), snapshot = shared["currentScript"] as? [String: Any] ?? [:]
        let documents = shared["documents"] as? [[String: Any]] ?? []
        try check(documents.count == 1 && documents.first?["documentId"] as? String == doc.id
                  && snapshot["script"] as? String == approvedSource && snapshot["output"] as? String == approvedOutput
                  && approvedOutput.contains("AI_CONSOLE_CONTEXT_READY") && snapshot["snapshot"] as? Bool == true
                  && snapshot["running"] as? Bool == false,
                  "console AI receives only the approved fixed source and real R output with an idle status")

        let edited = "before <- 999\nafter <- 1"
        try await setSource(edited)
        ai.input.string = "LIVE_R_ACTIONS"; ai.sendButton.performClick(nil)
        try await wait("completed live execution controls") {
            let buttons = try? await ai.transcript.web.evaluateJavaScript("""
                Array.from(document.querySelectorAll('article.assistant:last-child [data-code=r]:not(:disabled)'), b=>b.textContent)
                """)
            return !ai.isBusy && buttons as? [String] == ["Run this block","Run this block"]
        }
        let disclosure = "document.querySelector('article.assistant:last-child details[data-r-block]')"
        let foldState = try await ai.transcript.web.evaluateJavaScript("""
            (()=>{const d=\(disclosure),s=d.querySelector('summary');return {
                open:d.open,summary:s.textContent,bulk:d.querySelector('[data-reply-code=runAllR]:enabled')?.textContent||'',
                summaryHeight:s.getBoundingClientRect().height,sectionHeight:d.getBoundingClientRect().height}})()
            """) as? [String:Any] ?? [:]
        let summaryHeight = foldState["summaryHeight"] as? Double ?? 0
        try check(foldState["open"] as? Bool == false && foldState["summary"] as? String == "Suggested R code"
                  && foldState["bulk"] as? String == "Run all blocks" && summaryHeight > 0
                  && abs((foldState["sectionHeight"] as? Double ?? -10) - summaryHeight) < 2,
                  "the folded R section occupies exactly its summary line and has no duplicate footer (\(foldState))")
        _ = try await ai.transcript.web.evaluateJavaScript("\(disclosure).querySelector('summary').click();true")
        let sessionId = pane.session.sessionId
        let documentCount = viewer.documents.count
        _ = try await evaluate(doc, "window.StatsDirectRConsole.setMode('script'); true")
        _ = try await ai.transcript.web.evaluateJavaScript("document.querySelectorAll('article.assistant:last-child [data-code=r]')[1].click(); true")
        try await expectOutput(doc, "LIVE_BLOCK_TWO:47:FALSE\n")
        try await ready(doc)
        try check(viewer.active === doc && viewer.documents.count == documentCount && pane.session.sessionId == sessionId
                  && pane.sourceText == edited && !pane.outputText.contains("LIVE_BLOCK_ONE\n"),
                  "the inline action runs only that block in the original R session and leaves the editor intact")
        _ = try await ai.transcript.web.evaluateJavaScript("\(disclosure).querySelector('[data-reply-code=runAllR]').click();true")
        try await expectOutput(doc, "LIVE_BLOCK_ONE\n")
        try await expectOutput(doc, "LIVE_BLOCK_TWO:54:TRUE\n")
        try await ready(doc)
        try check(viewer.active === doc && viewer.documents.count == documentCount && pane.session.sessionId == sessionId
                  && pane.sourceText == edited && !pane.outputText.contains(approvedSource),
                  "Run all blocks in the disclosure runs this reply's two blocks in order in the existing workspace")
        // Review of learning-v1.1.13 (5 December 2026): the page offers Run only where this pane's R blocks up to the block
        // show the code the page shows there. Under a numbered step marked 18 cuts the first block of `cut` short at the
        // console line and swallows the first mean(x); none of its blocks may run. Every block of `plain` may. In `fenceTab`
        // a closing fence followed by a tab ends the page's first block but not the pane's, so no block may run, although
        // the second is the pane's second block too. In `quoted` only the last block differs, so the three before it may run.
        // In `stray`, raw HTML that carries the code buttons' attribute is no block, and the real block may run.
        if let chat = ai.conversations[doc.id] {
            let saved = chat.messages
            let cut = "1. In the console:\n   ```r\n   x <- c(1, 2, 3)\n> mean(x)\n[1] 2\n   ```\n\nCheck the mean:\n\n```r\nmean(x)\n```\n\nNow change the data:\n\n```r\nx <- c(4, 5, 6)\n```\n\n```r\nmean(x)\n```"
            let plain = "```r\nx <- c(1, 2, 3)\n```\n\n```r\nmean(x)\n```\n\n```r\nx <- c(4, 5, 6)\n```\n\n```r\nmean(x)\n```"
            let fenceTab = "```r\nx <- 1\n```\t\n\n```r\ny <- 2\n```\n\n```r\ny <- 2\n```"
            let quoted = "```r\nx <- 1\n```\n\n```r\nmean(x)\n```\n\n```r\nx <- 5\n```\n\n> ```r\n> mean(x)\nsummary(x)\n> ```"
            let stray = "In HTML, <code> and <b data-code=r @x> mark it.\n\n```r\nmean(x)\n```"
            let replies = [("cut-block", cut), ("same-code", plain), ("fence-tab", fenceTab), ("quoted-block", quoted), ("stray-attribute", stray)]
            chat.messages += replies.map { ["id": $0.0, "role": "assistant", "text": $0.1, "rSessionID": sessionId] }
            ai.open(doc)
            let expected = "---|RRRR|---|RRR-|R"
            var offered = ""
            do {
                try await wait("Run offered where the page shows the pane's R blocks") {
                    offered = (try? await ai.transcript.web.evaluateJavaScript("""
                        ['cut-block','same-code','fence-tab','quoted-block','stray-attribute'].map(id=>Array.from(document.querySelectorAll(`[data-message-id="${id}"] [data-code=r]`),b=>b.disabled?'-':'R').join('')).join('|')
                        """)) as? String ?? ""
                    return offered == expected
                }
            } catch { throw ChatGPTTutor.Failure(message: "Run in this R session is offered as \(offered.debugDescription), not \(expected.debugDescription)") }
            try check(true, "Run in this R session is offered on a block only where the pane's R blocks up to it show the page's code: \(expected)")
            let output = pane.outputText
            let rejectedBulk: [String: Any] = ["action": "runAllR", "generation": chat.generation, "messageID": "same-code",
                                              "blocks": ["x <- 1", "mean(x)"]]
            let bulkPayload = String(decoding: try JSONSerialization.data(withJSONObject: rejectedBulk), as: UTF8.self)
            ai.showNotice("")
            _ = try await ai.transcript.web.evaluateJavaScript("window.webkit.messageHandlers.statsDirectAI.postMessage(" + bulkPayload + ");true")
            try await wait("truncated whole-reply request was refused") { ai.notice.stringValue == ConversationRScript.unmatchedNotice }
            try check(!pane.isBusy && pane.outputText == output, "a Run all request missing two displayed blocks executes nothing")
            ai.showNotice("")
            let group = "document.querySelector('[data-message-id=\"same-code\"] details')"
            _ = try await ai.transcript.web.evaluateJavaScript("""
                (()=>{const d=\(group);d.open=true;
                    const blocks=d.querySelectorAll(':scope>.code-block');
                    blocks[0].before(blocks[2]);d.querySelector('[data-reply-code=runAllR]').click();return true;})()
                """)
            try await wait("reordered whole-reply request being refused") { ai.notice.stringValue == ConversationRScript.unmatchedNotice }
            try check(!pane.isBusy && pane.outputText == output, "Run all verifies the displayed order against the saved reply")
            ai.showNotice("")
            ai.runCode(generation: chat.generation, messageID: "cut-block", blockIndex: 2, shown: "mean(x)", before: ["x <- c(1, 2, 3)", "x <- c(4, 5, 6)"])
            try check(ai.notice.stringValue == ConversationRScript.unmatchedNotice && !pane.isBusy && pane.outputText == output,
                      "asked to run the last block of a reply whose first block the page cuts short, the pane runs nothing and says so")
            // Posted as the page would post Run on the second block of `fenceTab`, where only `before` differs from the pane's
            // reading: it must reach the matcher through the page's message.
            ai.showNotice("")
            let click: [String: Any] = ["action": "runR", "generation": chat.generation, "messageID": "fence-tab", "blockIndex": 1,
                                        "before": ["x <- 1"], "code": "y <- 2"]
            let json = String(decoding: try JSONSerialization.data(withJSONObject: click), as: UTF8.self)
            _ = try await ai.transcript.web.evaluateJavaScript("window.webkit.messageHandlers.statsDirectAI.postMessage(" + json + "); true")
            try await wait("Run sent with the code before the block") {
                ai.notice.stringValue == ConversationRScript.unmatchedNotice || pane.isBusy || pane.outputText != output
            }
            try await Task.sleep(nanoseconds: 300_000_000)
            try check(ai.notice.stringValue == ConversationRScript.unmatchedNotice && !pane.isBusy && pane.outputText == output,
                      "Run in this R session sent for a block whose earlier R block the pane reads differently runs nothing and says so")
            let oneBlock = "One suggestion.\n\n```r\ncat(paste0('ONE_BLOCK_', live_keep, '\\n'))\n```"
            chat.messages.append(["id": "single-action", "role": "assistant", "text": oneBlock, "rSessionID": sessionId])
            ai.open(doc)
            let single = "document.querySelector('[data-message-id=\"single-action\"] details')"
            try await wait("one collapsed R block with its session action") {
                (try? await ai.transcript.web.evaluateJavaScript("""
                    (()=>{const d=\(single);return !!d && !d.open && !d.querySelector('[data-reply-code]')
                      && d.querySelector('[data-code=r]:enabled')?.textContent==='Run in this R session'})()
                    """)) as? Bool == true
            }
            _ = try await ai.transcript.web.evaluateJavaScript("""
                (()=>{const d=\(single);d.querySelector('summary').click();d.querySelector('[data-code=r]').click();return true})()
                """)
            try await expectOutput(doc, "ONE_BLOCK_54\n"); try await ready(doc)
            try check(pane.sourceText == edited && pane.session.sessionId == sessionId, "one-block Run uses this R session and preserves the script")
            chat.messages = saved; ai.showNotice(""); ai.open(doc)
        }

        guard let interactiveChat=ai.conversations[doc.id], let runnableID=interactiveChat.messages.last?["id"] else {
            throw ChatGPTTutor.Failure(message:"The runnable reply was not saved")
        }
        try check(pane.session.submit(source:"Sys.sleep(1)",origin:"script"),"the test starts a command in the interactive session")
        let runningCommand=pane.session.commandId
        ai.runCode(generation:interactiveChat.generation,messageID:runnableID)
        try check(pane.session.commandId == runningCommand && ai.notice.stringValue.contains("Wait for R"),
                  "Run in this R session does not queue code while another command is running")
        try await ready(doc)

        ai.input.string = "PARTIAL_LIVE_ACTION"; ai.sendButton.performClick(nil)
        try await wait("incomplete reply's visible disabled inline action") {
            (try? await ai.transcript.web.evaluateJavaScript("!!document.querySelector('article.assistant:last-child [data-code=r]:disabled')")) as? Bool == true
        }
        ai.stopButton.performClick(nil)
        try await wait("stopped reply's disabled inline action") {
            (try? await ai.transcript.web.evaluateJavaScript("!!document.querySelector('article.assistant:last-child [data-code=r]:disabled')")) as? Bool == true
        }
        let stoppedCopy = try await ai.transcript.web.evaluateJavaScript("!!document.querySelector('article.assistant:last-child [data-code=copy]:not(:disabled)')") as? Bool
        try check(stoppedCopy == true, "a stopped reply keeps Copy on its completed code, as on Windows")
        guard let conversation=ai.conversations[doc.id], let stopped=conversation.messages.last?["id"] else {
            throw ChatGPTTutor.Failure(message:"The stopped reply was not kept in its conversation")
        }
        ai.runCode(generation:conversation.generation,messageID:stopped)
        try check(ai.notice.stringValue == "This reply was stopped before it was complete. Copy the code you need, or ask again."
                  && !pane.isBusy && !pane.outputText.contains("INCOMPLETE_RAN\n"),
                  "a stopped reply cannot execute its R code, and the pane says to copy it or ask again, as on Windows")
        do {
            let board = NSPasteboard.general
            let saved = board.pasteboardItems?.map { item in
                item.types.reduce(into: [NSPasteboard.PasteboardType:Data]()) { $0[$1] = item.data(forType: $1) }
            } ?? []
            defer {
                board.clearContents()
                board.writeObjects(saved.map { data in
                    let item = NSPasteboardItem()
                    for (type, value) in data { item.setData(value, forType: type) }
                    return item
                })
            }
            try await wait("the completed fence in the stopped answer being available for copying") {
                (try? await ai.transcript.web.evaluateJavaScript(
                    "!!\(disclosure)?.querySelector('[data-code=copy]:enabled')")) as? Bool == true
            }
            board.clearContents()
            _ = try await ai.transcript.web.evaluateJavaScript("""
                (()=>{const d=\(disclosure);d.open=true;d.querySelector('[data-code=copy]').click();return true})()
                """)
            try await wait("copying the completed fence after Stop") {
                board.string(forType: .string) == "cat(paste0('INCOMPLETE_', 'RAN\\n'))"
            }
            try check(!pane.isBusy && !pane.outputText.contains("INCOMPLETE_RAN\n"), "a finished code block in a stopped reply remains available to copy without executing it")
        }

        pane.session.restart()
        try await ready(doc)
        if let directory = pane.session.workingDirectory { createdDirectories.append(directory) }
        ai.runCode(generation:interactiveChat.generation,messageID:runnableID)
        try check(pane.session.sessionId != sessionId && !pane.isBusy && pane.sourceText == edited
                  && ai.notice.stringValue.contains("earlier R session"),
                  "a reply from an earlier session cannot execute after the worker restarts")

        let other = viewer.makeRConsole()
        try await makeConsoleVisible(viewer, other)
        try await ready(other)
        if let directory = other.rConsolePane?.session.workingDirectory { createdDirectories.append(directory) }
        ai.open(other)
        try check(viewer.aiSharing.accepted && ai.acknowledgement.state == .on && ai.contextPanel.isHidden,
                  "opening another console AI dock reuses acceptance within the same data session")
        let report = viewer.newDocument(kind: "report", title: "Console AI consent fixture")
        ai.open(report)
        try check(viewer.aiSharing.accepted && ai.acknowledgement.state == .on && ai.contextPanel.isHidden,
                  "report and console AI reuse the same app-session sharing acceptance")
        _ = viewer.newDocument(kind: "grid", title: "New console AI data boundary",
                               url: viewer.root.appendingPathComponent("Grid/index.html"))
        try await wait("a different workbook revoking console AI consent") { !viewer.aiSharing.accepted }
        ai.open(doc)
        try check(ai.acknowledgement.state == .off && !ai.contextPanel.isHidden && !ai.sendButton.isEnabled,
                  "selecting a new workbook requires fresh console AI sharing confirmation")
        // A new script page that finishes loading leaves the keyboard with someone typing in Script AI. Otherwise it takes it.
        for typing in [true, false] {
            if !typing { ai.hide() }
            let late = viewer.makeRScript(script: "late <- 1", saved: true)
            if typing { ai.open(late); viewer.window.makeFirstResponder(ai.input) }
            try await wait("the new script page") {
                (try? await evaluate(late, "window.StatsDirectRConsole?.snapshot().mode === 'script'")) as? Bool == true
            }
            _ = try await evaluate(late, "true")
            try await Task.sleep(nanoseconds: 300_000_000)
            let holder: NSResponder? = viewer.window.firstResponder, expected: NSResponder = typing ? ai.input : late.web
            try check(holder === expected, typing ? "a script page that finishes loading leaves the keyboard in Script AI's question box"
                      : "a new script takes the keyboard when nobody is typing elsewhere")
            try await ready(late)
            if let directory = late.rConsolePane?.session.workingDirectory { createdDirectories.append(directory) }
        }
        completed = true
        return createdDirectories
    }
}
