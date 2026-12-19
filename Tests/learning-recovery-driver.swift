import Cocoa
import WebKit
import Darwin

@main struct LearningRecoveryTests {
    @MainActor static func main() {
        let app = NSApplication.shared; app.setActivationPolicy(.regular)
        let v = Viewer(); app.delegate = v
        let root = URL(fileURLWithPath:FileManager.default.currentDirectoryPath)
        let work = root.appendingPathComponent(".build/learning-recovery-" + UUID().uuidString)
        v.learningStorageOverride = work.appendingPathComponent("Learning")
        v.chatGPTTutor = ChatGPTTutor(executable:root.appendingPathComponent("Tests/mock-chatgpt-server.py"),storage:work.appendingPathComponent("chatgpt-mock"),resources:v.root.appendingPathComponent("Tutor"))
        DispatchQueue.main.asyncAfter(deadline:.now()+0.5) {
            Task { @MainActor in
                do { try await run(v); print("PASS: Learning streaming selection, isolated renderer recovery, restrictions and bridge lifecycle") }
                catch { print("FAIL:",error.localizedDescription,(error as NSError).userInfo); fflush(stdout); exit(1) }
                fflush(stdout); v.closeApproved = true; app.terminate(nil)
            }
        }
        app.run()
    }
    static func check(_ value: Bool, _ name: String) throws {
        if !value { throw ChatGPTTutor.Failure(message:name) }
    }
    @MainActor static func wait(_ name: String, _ predicate: () async throws -> Bool) async throws {
        for _ in 0..<200 {
            if try await predicate() { return }
            try await Task.sleep(nanoseconds:100_000_000)
        }
        throw ChatGPTTutor.Failure(message:"Timed out: " + name)
    }
    @MainActor static func yes(_ v: Viewer,_ d: Document,_ expression: String) async -> Bool {
        (try? await v.learningJavaScript(d,"({ok:!!(\(expression))})"))?["ok"] as? Bool == true
    }
    @MainActor static func crash(_ v: Viewer,_ d: Document) async throws -> WKWebView {
        let old = d.web
        // Test-only WebKit SPI identifies this isolated renderer; never kill by name.
        try check(old.responds(to:NSSelectorFromString("_webProcessIdentifier")),"WebKit renderer PID test hook unavailable")
        let pid = (old.value(forKey:"_webProcessIdentifier") as? NSNumber)?.int32Value ?? 0
        try check(pid > 1 && pid != getpid(),"Invalid test renderer PID")
        try check(kill(pid,SIGKILL) == 0,"Cannot terminate isolated test renderer")
        try await wait("renderer termination callback") { d.learningNeedsRecovery && !d.learningRendererReady }
        return old
    }
    @MainActor static func reopen(_ v: Viewer,_ d: Document,_ old: WKWebView) async throws {
        v.openLearning()
        try await wait("fresh Learning page") { guard d.learningRendererReady && d.web !== old else { return false }; return await yes(v,d,"window.statsDirectLearn && document.getElementById('messages')") }
        try check(v.documents.filter{$0.kind == "learn"}.count == 1,"Recovery created duplicate documents")
        try check(!d.web.configuration.websiteDataStore.isPersistent,"Recovered page must use nonpersistent storage")
        try check(d.web.navigationDelegate === v && d.web.uiDelegate === v,"Recovered page lost delegates")
        try check(!d.web.configuration.preferences.javaScriptCanOpenWindowsAutomatically,"Recovered page permits automatic popups")
        try check(old.navigationDelegate == nil && old.uiDelegate == nil && v.document(for:old) == nil,"Stale renderer remains attached")
    }
    @MainActor static func begin(_ v: Viewer,_ d: Document,_ id: String,_ text: String) {
        d.learningRequestID = id
        v.learningScript(d,"partial",["id":id,"text":text])
        v.learningScript(d,"resumeReply",d.learningReplyEvent!)
    }
    @MainActor static func run(_ v: Viewer) async throws {
        // Reproduce the short hosted-runner viewport. Previously the chat shrank
        // to its padding and WebKit returned empty text for a real DOM selection.
        v.window.setContentSize(NSSize(width:850,height:520))
        v.window.contentView?.layoutSubtreeIfNeeded()
        v.openLearning(); let d = v.documents.first{$0.kind == "learn"}!
        try await wait("initial Learning page") { guard d.learningState != nil else { return false }; return await yes(v,d,"document.getElementById('messages')") }
        let fixture = try String(contentsOfFile:"Tests/learning-selection.js",encoding:.utf8)
        // Installing the fixture returns a function unless explicitly discarded;
        // WebKit cannot bridge JavaScript functions back to Swift.
        _ = try await d.web.evaluateJavaScript(fixture + "\n;void 0;")
        let selection = try await d.web.callAsyncJavaScript("try { return await runLearningSelectionChecks() } catch (error) { return {error: String(error), stack: error.stack} }",arguments:[:],in:nil,contentWorld:.page) as! [String:Any]
        try check(selection["error"] == nil,"Selection fixture: \(selection)")
        try check((selection["checks"] as? [String])?.count == 11,"Selection checks did not complete")
        print("PASS:",(selection["checks"] as! [String]).joined(separator:"; ")); fflush(stdout)
        try await wait("saved selection fixture") { (d.learningState?["conversation"] as? [[String:Any]])?.contains{$0["id"] as? String == "stopped-fixture"} == true }
        // Preserve the most recent host-held draft and settings, not an older file.
        _ = try await v.learningJavaScript(d,"({ok:(document.getElementById('question').value='Keep my draft',document.getElementById('question').dispatchEvent(new Event('input')),true)})")
        try await wait("saved draft") { d.learningState?["draft"] as? String == "Keep my draft" }
        begin(v,d,"crash-partial","Received before the crash.")
        try await wait("first partial") { await yes(v,d,"document.getElementById('streamedReply')?.textContent.includes('Received before')") }
        let old = try await crash(v,d)
        v.learningScript(d,"partial",["id":"crash-partial","text":"Received before the crash. More arrived while the renderer was stopped."])
        try await reopen(v,d,old)
        try await wait("latest partial and draft restored") { await yes(v,d,"document.getElementById('streamedReply')?.textContent.includes('More arrived') && document.getElementById('question').value==='Keep my draft'") }
        try check((d.learningState?["conversation"] as? [[String:Any]])?.contains{$0["id"] as? String == "selection-fixture"} == true,"Saved history lost")
        let complete = "**Recovered reply**\n\n```r\nx <- c(2, 4, 6)\nmean(x)\n```"
        v.learningScript(d,"reply",["id":"crash-partial","text":complete,"model":"fixture-model"]); d.learningRequestID = nil
        try await wait("completed reply acknowledged") { guard d.learningReplyEvent == nil else { return false }; return await yes(v,d,"document.querySelectorAll('[data-code=r]').length===1") }
        let count = v.documents.filter{$0.kind == "r"}.count
        _ = try await v.learningJavaScript(d,"({ok:document.querySelector('[data-code=r]').click()===undefined})")
        try await wait("single working Open in R bridge") { v.documents.filter{$0.kind == "r"}.count == count+1 }
        try await Task.sleep(nanoseconds:200_000_000)
        try await wait("unexecuted console ready for tutor code") { v.active?.rConsolePane?.session.state == "ready" }
        try check(v.documents.filter{$0.kind == "r"}.count == count+1 && v.active?.rConsolePane?.sourceText.contains("x <- c(2, 4, 6)\nmean(x)") == true,"Duplicate or incorrect Open in R handler")
        try check(v.active?.rConsolePane?.hasWorkspace == false && v.active?.rConsolePane?.isBusy == false,"Tutor code ran without Run")
        v.tabs.selectTabViewItem(d.item)
        let restrictions = try await d.web.callAsyncJavaScript("let blocked=false;try{await fetch('https://example.invalid/private-test')}catch{blocked=true}return {blocked,csp:document.querySelector('meta[http-equiv=\"Content-Security-Policy\"]').content}",arguments:[:],in:nil,contentWorld:.page) as! [String:Any]
        try check(restrictions["blocked"] as? Bool == true && (restrictions["csp"] as? String)?.contains("frame-src 'none'") == true,"External resource restrictions lost")
        let url = d.web.url
        d.web.load(URLRequest(url:URL(string:"https://example.invalid/blocked-navigation")!))
        try await Task.sleep(nanoseconds:250_000_000)
        try check(d.web.url == url,"External navigation was allowed")
        print("PASS: actual isolated renderer crash preserves history, draft and latest partial; fresh security settings, CSP and one Open in R bridge")
        // A completed reply arriving after the renderer has died must also replay once.
        begin(v,d,"crash-completed","Waiting for completion.")
        let second = try await crash(v,d)
        v.learningScript(d,"reply",["id":"crash-completed","text":"Completed while the renderer was down.","model":"fixture-model"]); d.learningRequestID = nil
        try await reopen(v,d,second)
        try await wait("completion replayed once") { (d.learningState?["conversation"] as? [[String:Any]])?.filter{$0["id"] as? String == "crash-completed"}.count == 1 && d.learningReplyEvent == nil }
        // A subsequent real protocol request works after both recoveries.
        _ = try await v.chatGPTTutor.signIn()
        try await wait("fixture sign-in") { v.chatGPTTutor.account != nil }
        v.learningSettings(d)
        _ = try await v.learningJavaScript(d,"({ok:(document.getElementById('question').value='PRIVATE_EVENT_TEST Explain pairing after recovery.',document.getElementById('send').click(),true)})")
        try await wait("new streamed reply after recovery") { (d.learningState?["conversation"] as? [[String:Any]])?.last?["text"] as? String == "Analyse within-person differences." && d.learningTask == nil }
        let saved = try String(contentsOf:v.learningFolder.appendingPathComponent("portfolio.json"),encoding:.utf8)
        try check(!saved.contains("PRIVATE_SENTINEL") && saved.contains("event: other notification"),"Private protocol text reached persistent portfolio diagnostics")
        print("PASS: completion during renderer failure replays once; later protocol streaming and safe persistent diagnostics work")
        // The text that had come ends inside R code. The block is closed before the notice, as the page and Windows close it
        // (closingFence in the shared package), so that the notice is not shown as code.
        let cut = "Retain this partial when the failed tab is closed.\n\n```r\nkept_code <- 1"
        begin(v,d,"close-after-crash",cut)
        _ = try await crash(v,d); v.remove(d); v.openLearning()
        let reopened = v.documents.first{$0.kind == "learn"}!
        try await wait("closed failed tab restored") { (reopened.learningState?["conversation"] as? [[String:Any]])?.contains{($0["text"] as? String)?.contains("Retain this partial") == true} == true }
        let texts = (reopened.learningState?["conversation"] as? [[String:Any]])?.compactMap { $0["text"] as? String } ?? []
        let kept: String = texts.first { $0.contains("Retain this partial") } ?? ""
        let wanted: String = cut + "\n```\n\n[Reply stopped before completion.]"
        let closed: Bool = kept == wanted
        try check(closed, "A reply cut inside R code was kept without its block closed before the notice")
        try check(reopened.learningSourceID == "__none__", "Reopening granted document sharing")
        print("PASS: closing and reopening a failed tab retains received text, with its R block closed before the notice, without restoring sharing consent")
        // Reliability audit C2: a reply stopped because the shared workbook changed ends on the page, with one terminal event kept
        // for recovery, as Windows ends it.
        begin(v,reopened,"workbook-switch","Partial reply while workbook A was shared.")
        try await wait("pending reply shown") { await yes(v,reopened,"document.getElementById('streamedReply')?.textContent.includes('workbook A')") }
        let standIn = Task<Void, Never> { _ = try? await Task.sleep(nanoseconds: 60_000_000_000) }
        reopened.learningTask = standIn
        let oldWorkspace = LearningWorkspace(v,reopened,"workbook-switch")
        v.selectAIDataDocument("reliability-c2-workbook-b")
        try await wait("reply ended on the page after the switch") {
            (reopened.learningState?["conversation"] as? [[String:Any]])?.contains { $0["id"] as? String == "workbook-switch" && ($0["text"] as? String)?.contains("[Reply stopped before completion.]") == true } == true
        }
        let ended = reopened.learningReplyEvent.map { $0["action"] as? String == "tutorError" } ?? true
        let notice = await yes(v,reopened,"document.body.innerText.includes('No further document content will be shared')")
        try check(ended && notice, "A reply stopped by a change of workbook did not end on the page")
        // Codex's retest: the request ends at once. The provider's task is stopped, the workspace reads no more for it, and a fragment
        // or Stop for it still queued changes neither the page nor the event kept for recovery; a new question then runs as usual.
        try check(standIn.isCancelled && reopened.learningTask == nil && reopened.learningRequestID == nil && (try? oldWorkspace.check()) == nil,
                  "The stopped request was still live: its task, request or workspace")
        v.learningScript(reopened,"partial",["id":"workbook-switch","text":"LATE_FRAGMENT queued before the switch."])
        _ = try await v.learningJavaScript(reopened,"(()=>{window.webkit.messageHandlers.statsDirectLearn.postMessage({action:'cancel',id:'workbook-switch'});return {ok:true}})()")
        try await Task.sleep(nanoseconds: 400_000_000)
        let keptEvent = reopened.learningReplyEvent, keptMessage = (keptEvent?["value"] as? [String:Any])?["message"] as? String ?? ""
        let lateShown = await yes(v,reopened,"document.body.innerText.includes('LATE_FRAGMENT')")
        // The event kept for recovery is the switch's end, or none once the page has saved that end in its record (the save case
        // clears it then); either way the late fragment and Stop changed nothing.
        let savedEnd = (reopened.learningState?["conversation"] as? [[String:Any]])?.contains { $0["id"] as? String == "workbook-switch" && ($0["text"] as? String)?.contains("[Reply stopped before completion.]") == true } == true
        let keptOrSaved = keptEvent == nil ? savedEnd : keptEvent?["action"] as? String == "tutorError" && keptMessage.contains("No further document content")
        try check(keptOrSaved && !lateShown,
                  "A queued fragment or Stop changed a reply that had ended: \(keptEvent?["action"] ?? "none"), \(keptMessage), saved end \(savedEnd), shown \(lateShown)")
        begin(v,reopened,"after-switch","NEW_QUESTION_PARTIAL after the switch.")
        try await wait("the next question's reply shown") { await yes(v,reopened,"document.getElementById('streamedReply')?.textContent.includes('NEW_QUESTION_PARTIAL')") }
        v.learningScript(reopened,"partial",["id":"workbook-switch","text":"LATE_FRAGMENT again."])
        let current = (reopened.learningReplyEvent?["value"] as? [String:Any])?["id"] as? String
        let lateAgain = await yes(v,reopened,"document.body.innerText.includes('LATE_FRAGMENT')")
        try check(current == "after-switch" && !lateAgain,
                  "A fragment of the stopped request reached the next question")
        v.learningScript(reopened,"tutorError",["id":"after-switch","message":"Test question ended."]); reopened.learningRequestID = nil
        print("PASS: reliability audit C2: a Learning reply stopped because the shared workbook changed ends on the page, its partial text kept, with one terminal event for recovery")
        print("PASS: reliability audit C2 (Codex's retest): the stopped request ends at once (task cancelled, no further workspace reads); a fragment or Stop for it still queued changes neither the page nor recovery, and the next question is unaffected")
        // Codex's second retest (C2-early): a question refused before it becomes a request (another account, practice under way, the
        // tutor turned off) still gets its refusal on the page and in recovery, without another question's partial reply; and Stop
        // without the running question's id stops nothing.
        // An earlier question's partial reply, kept for recovery. It is set here, as a save by the page may already have cleared the
        // event of the last question.
        reopened.learningReplyEvent = ["action":"partial","value":["id":"earlier-question","text":"EARLIER_PARTIAL"],"partial":"EARLIER_PARTIAL"]
        _ = try await v.learningJavaScript(reopened,"(()=>{const l=window.statsDirectLearn;window.__refusals=[];l.__tutorError=l.tutorError;l.tutorError=x=>{window.__refusals.push(x);return l.__tutorError(x)};return {ok:true}})()")
        func ask(_ id: String) async throws {
            _ = try await v.learningJavaScript(reopened,"(()=>{window.webkit.messageHandlers.statsDirectLearn.postMessage({action:'ask',id:'\(id)',recipient:'stale-recipient@example.invalid',lesson:'none',messages:[],profile:'Test',stage:'Test'});return {ok:true}})()")
        }
        try await ask("early-refusal")
        try await wait("an early refusal kept for recovery") { (reopened.learningReplyEvent?["value"] as? [String:Any])?["id"] as? String == "early-refusal" }
        let refusal = reopened.learningReplyEvent, refusalValue = refusal?["value"] as? [String:Any]
        try check(refusal?["action"] as? String == "tutorError" && refusalValue?["reason"] as? String == "recipientChanged" && refusalValue?["sent"] as? Bool == false
                  && refusal?["partial"] as? String == "" && reopened.learningRequestID == nil && reopened.learningTask == nil,
                  "An early refusal was not kept for recovery as its own event, without the earlier reply's text: \(refusal ?? [:])")
        try await wait("the early refusal reached the page") { await yes(v,reopened,"window.__refusals.some(r=>r.id==='early-refusal'&&r.reason==='recipientChanged'&&r.sent===false)") }
        let stateBeforePractice = reopened.learningState
        reopened.learningState?["quiz"] = ["mode":"test","completedAt":NSNull()]
        try await ask("early-practice")
        try await wait("a refusal during practice reached the page") { await yes(v,reopened,"window.__refusals.some(r=>r.id==='early-practice'&&/independent practice/.test(r.message))") }
        reopened.learningState = stateBeforePractice
        let refusalsBeforeStop = try await v.learningJavaScript(reopened,"({n:window.__refusals.length})")["n"] as? Int
        _ = try await v.learningJavaScript(reopened,"(()=>{window.webkit.messageHandlers.statsDirectLearn.postMessage({action:'cancel'});return {ok:true}})()")
        try await Task.sleep(nanoseconds: 400_000_000)
        let refusalsAfterStop = try await v.learningJavaScript(reopened,"({n:window.__refusals.length})")["n"] as? Int
        try check(refusalsAfterStop == refusalsBeforeStop && (reopened.learningReplyEvent?["value"] as? [String:Any])?["id"] as? String == "early-practice",
                  "A Stop without the running question's id ended something: \(refusalsBeforeStop ?? -1) then \(refusalsAfterStop ?? -1)")
        _ = try await v.learningJavaScript(reopened,"(()=>{const l=window.statsDirectLearn;l.tutorError=l.__tutorError;delete l.__tutorError;delete window.__refusals;return {ok:true}})()")
        print("PASS: reliability audit C2 (Codex's second retest): a question refused before it becomes a request (another account, practice under way) gets its refusal on the page and in recovery without an earlier reply's text, and a Stop without the running question's id stops nothing")
        // Codex's third retest (C2, same turn): a question sent and then stopped by a change of workbook before its task first runs
        // leaves no diagnostic handler, task or request behind; the next question is then answered as usual.
        let lessonID = (v.learningLessons + v.providerLessons).first?["id"] as? String ?? ""
        let recipient = v.aiService.recipient ?? ""
        try check(!lessonID.isEmpty && !recipient.isEmpty && v.aiService.snapshot().state == .connected, "The same-turn check needs a lesson and the fixture account")
        let sameTurn: [String:Any] = ["id":"same-turn","recipient":recipient,"lesson":lessonID,"messages":[["role":"user","content":"SAME_TURN question."]],"profile":"Test","stage":"Test"]
        v.chatGPTTutor.diagnostic = nil
        v.askLearningTutor(reopened,sameTurn)
        let sameTurnTask = reopened.learningTask
        try check(sameTurnTask != nil && reopened.learningRequestID == "same-turn", "The same-turn question did not start")
        v.selectAIDataDocument("reliability-c2-workbook-c")
        await sameTurnTask?.value
        let handlerLeft = v.chatGPTTutor.diagnostic != nil
        try check(!handlerLeft && reopened.learningTask == nil && reopened.learningRequestID == nil,
                  "A question stopped before its task first ran left something behind: handler \(handlerLeft), task \(reopened.learningTask != nil), request \(reopened.learningRequestID ?? "none")")
        try check(reopened.learningReplyEvent?["action"] as? String == "tutorError" && (reopened.learningReplyEvent?["value"] as? [String:Any])?["id"] as? String == "same-turn",
                  "The same-turn question's end was not kept for recovery")
        _ = try await v.learningJavaScript(reopened,"({ok:(document.getElementById('question').value='PRIVATE_EVENT_TEST After the same-turn stop.',document.getElementById('send').click(),true)})")
        try await wait("the next question answered after the same-turn stop") {
            ((reopened.learningState?["conversation"] as? [[String:Any]])?.last?["text"] as? String)?.hasPrefix("Analyse within-person differences.") == true && reopened.learningTask == nil
        }
        try check(v.chatGPTTutor.diagnostic == nil && reopened.learningRequestID == nil, "The next question left its diagnostic handler or request behind")
        print("PASS: reliability audit C2 (Codex's third retest): a question sent and stopped by a change of workbook in the same turn, before its task runs, leaves no diagnostic handler, task or request, and the next question is answered as usual")
        try await d4(v,reopened)
    }
    /// Reliability audit D4, as on Windows: the Learning record is replaced only as this window last read or wrote it.
    @MainActor static func d4(_ v: Viewer,_ d: Document) async throws {
        let record = v.learningFolder.appendingPathComponent("portfolio.json")
        func copies() -> [URL] {
            ((try? FileManager.default.contentsOfDirectory(at:v.learningFolder,includingPropertiesForKeys:nil)) ?? []).filter { $0.lastPathComponent.hasPrefix("portfolio-conflict-") }
        }
        func text(_ url: URL) -> String { String(decoding:(try? Data(contentsOf:url)) ?? Data(),as:UTF8.self) }
        func post(_ state: [String:Any], _ revision: Int64) async throws {
            let json = String(decoding:try JSONSerialization.data(withJSONObject:state),as:UTF8.self)
            _ = try await v.learningJavaScript(d,"(()=>{window.webkit.messageHandlers.statsDirectLearn.postMessage({action:'save',state:\(json),revision:\(revision)});return {ok:true}})()")
            try await Task.sleep(nanoseconds:400_000_000)
        }
        try await Task.sleep(nanoseconds:800_000_000)
        let before = try Data(contentsOf:record)
        var stored = try JSONSerialization.jsonObject(with:before) as! [String:Any]
        // A save that changes only updatedAt is not written, as when a second window merely opens the record.
        stored["updatedAt"] = "2026-12-19T00:00:00.000Z"
        try await post(stored, 1_734_567_890_123_001)
        let unchanged = try Data(contentsOf:record) == before
        // Another window saves; this window's next save keeps that record and saves its own separately.
        var other = stored; other["reliabilityD4"] = "Saved by another window"; other["updatedAt"] = "2026-12-19T00:00:01.000Z"
        let otherData = try LearningRecordFile.data(other)
        try otherData.write(to:record,options:.atomic)
        var mine = stored; mine["reliabilityD4"] = "This window's change"; mine["updatedAt"] = "2026-12-19T00:00:02.000Z"
        // Host contract 3 (learning-v3.0.0): saveFailed carries the reason as its message, and the host sends no separate notice. A
        // recorder wraps the page's saveFailed and notice. This save's revision is not the page's own, so the page shows nothing for it.
        _ = try await v.learningJavaScript(d,"(()=>{const l=window.statsDirectLearn;window.__saveFailed=[];window.__notices=[];l.__saveFailed=l.saveFailed;l.saveFailed=x=>{window.__saveFailed.push(x);return l.__saveFailed?.(x)};l.__notice=l.notice;l.notice=x=>{window.__notices.push(x);return l.__notice?.(x)};return {ok:true}})()")
        try await post(mine, 1_734_567_890_123_002)
        let calls = try await v.learningJavaScript(d,"({failed:JSON.stringify(window.__saveFailed),notices:JSON.stringify(window.__notices)})")
        let failed = (try? JSONSerialization.jsonObject(with:Data(((calls["failed"] as? String) ?? "[]").utf8))) as? [[String:Any]] ?? []
        let notices = (try? JSONSerialization.jsonObject(with:Data(((calls["notices"] as? String) ?? "[]").utf8))) as? [Any] ?? []
        let reason = failed.first?["message"] as? String ?? ""
        let carried = failed.count == 1 && (failed[0]["revision"] as? NSNumber)?.int64Value == 1_734_567_890_123_002 && failed[0]["copy"] as? Bool == true
            && reason.contains("changed in another window") && reason.contains("portfolio-conflict-")
        let noticeRule = notices.isEmpty
        _ = try await v.learningJavaScript(d,"(()=>{const l=window.statsDirectLearn;l.notice=l.__notice;delete l.__notice;if(l.__saveFailed)l.saveFailed=l.__saveFailed;else delete l.saveFailed;delete l.__saveFailed;delete window.__saveFailed;delete window.__notices;return {ok:true}})()")
        try check(carried && noticeRule, "A failed save's reason did not come in saveFailed's message, or a separate notice was sent: \(failed), \(notices.count) notices")
        print("PASS: Learning host contract 3: a save that keeps another window's record sends saveFailed with its revision, copy true and the reason as its message, and no separate notice")
        let keptOther = try Data(contentsOf:record) == otherData, first = copies()
        // Read the copy now: this window's later save rewrites it, and the copies are removed before the checks.
        let firstText = first.first.map(text) ?? ""
        // Later changes in this window replace only its own copy; another portfolio gets a copy of its own.
        mine["reliabilityD4"] = "This window's later change"; try await post(mine, 1_734_567_890_123_003)
        let reused = copies().count == 1 && text(copies()[0]).contains("later change")
        var another = mine; another["id"] = "reliability-d4-another-portfolio"; try await post(another, 1_734_567_890_123_004)
        let separate = copies().count == 2 && copies().contains { text($0).contains("reliability-d4-another-portfolio") } && copies().contains { text($0).contains("later change") && !text($0).contains("reliability-d4-another-portfolio") }
        let stillOther = try Data(contentsOf:record) == otherData
        for copy in copies() { try? FileManager.default.removeItem(at:copy) }
        try before.write(to:record,options:.atomic)
        try check(unchanged, "A save that changes only updatedAt rewrote the Learning record")
        try check(keptOther && stillOther && first.count == 1 && firstText.contains("This window's change") && reused && separate,
                  "Another window's Learning record was replaced, or this window's was not saved separately: kept \(keptOther) \(stillOther), copies \(first.count), reused \(reused), separate \(separate)")
        // The page's own saves (host contract 3, learning-v3.0.0). The page's diagnostics callback makes it save its record under its
        // own latest revision. A save that would replace another window's record shows that a separate copy was saved, with the reason
        // as the page's notice; once a later save succeeds, the page says it was saved on this Mac and the reason goes.
        func pageSave(_ marker: String?) async throws {
            var diagnostics = stored["diagnostics"] as? [String:Any] ?? [:]
            if let marker { diagnostics["reliabilityD4"] = marker }
            let json = String(decoding:try JSONSerialization.data(withJSONObject:diagnostics),as:UTF8.self)
            _ = try await v.learningJavaScript(d,"(()=>{window.statsDirectLearn.diagnostics(\(json));return {ok:true}})()")
            try await Task.sleep(nanoseconds:800_000_000)
        }
        func saveStatus() async throws -> String { try await v.learningJavaScript(d,"({text:document.getElementById('saveStatus')?.textContent??''})")["text"] as? String ?? "" }
        let reasonShown = "document.body.innerText.includes('changed in another window') && document.body.innerText.includes('portfolio-conflict-')"
        try otherData.write(to:record,options:.atomic)
        try await pageSave("PAGE_CONFLICT")
        let pageKept = try Data(contentsOf:record) == otherData, pageCopies = copies(), pageCopyText = pageCopies.first.map(text) ?? ""
        let copyStatus = try await saveStatus(), shown = await yes(v,d,reasonShown)
        try before.write(to:record,options:.atomic)
        try await pageSave("PAGE_SAVED")
        let savedStatus = try await saveStatus(), cleared = await yes(v,d,"!(" + reasonShown + ")"), written = text(record).contains("PAGE_SAVED")
        for copy in copies() { try? FileManager.default.removeItem(at:copy) }
        try await pageSave(nil)
        try check(pageKept && pageCopies.count == 1 && pageCopyText.contains("PAGE_CONFLICT") && copyStatus == "Saved a separate copy. Export your record before closing." && shown,
                  "The page's own save over another window's record did not keep that record, save one copy and show why: kept \(pageKept), copies \(pageCopies.count), status '\(copyStatus)', reason shown \(shown)")
        try check(written && savedStatus == "Saved on this Mac" && cleared,
                  "The page's next successful save was not written, shown as saved on this Mac, or did not clear the reason: written \(written), status '\(savedStatus)', reason cleared \(cleared)")
        print("PASS: Learning host contract 3 with the page's own saves: a save over another window's record keeps it, saves one separate copy and the page shows that, with the reason as its notice; the next successful save shows 'Saved on this Mac' and the reason goes")
        print("PASS: reliability audit D4: a Learning save that changes only updatedAt is not written; after another window saves the record, this window keeps it and saves its own separately (one copy for the window and portfolio, a new one for another portfolio), and says where, as Windows does")
    }
}
