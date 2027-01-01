import Cocoa
import WebKit

@main struct ScriptAITests {
    @MainActor static func check(_ ok: Bool,_ message: String) throws {
        guard ok else { throw NSError(domain:"ScriptAI",code:1,userInfo:[NSLocalizedDescriptionKey:message]) }
        print("PASS: "+message);fflush(stdout)
    }
    @MainActor static func wait(file: StaticString = #fileID, line: UInt = #line, _ condition: () async throws -> Bool) async throws {
        let end=Date().addingTimeInterval(30)
        while Date()<end { if try await condition() { return };try await Task.sleep(nanoseconds:50_000_000) }
        throw NSError(domain:"ScriptAI",code:2,userInfo:[NSLocalizedDescriptionKey:"Timed out waiting for script AI at \(file):\(line)"])
    }
    @MainActor static func buttons(_ view:NSView) -> [NSButton] { (view as? NSButton).map{[$0]} ?? view.subviews.flatMap(buttons) }
    @MainActor static func main() {
        let app=NSApplication.shared;app.setActivationPolicy(.regular)
        UserDefaults.standard.set(false,forKey:"automaticUpdateChecks");UserDefaults.standard.set(false,forKey:"DisableOnlineTutor")
        let v=Viewer();app.delegate=v
        DispatchQueue.main.asyncAfter(deadline:.now()+0.5) {
            Task { @MainActor in
                do { try await run(v);print("PASS: script AI native and consent checks completed");fflush(stdout) }
                catch { print("FAIL:",error.localizedDescription);fflush(stdout);exit(1) }
                if !CommandLine.arguments.contains("--stay-open") { v.closeApproved=true;app.terminate(nil) }
            }
        }
        DispatchQueue.global().asyncAfter(deadline:.now()+160) { if !CommandLine.arguments.contains("--stay-open") { print("FAIL: script AI timed out");fflush(stdout);exit(1) } }
        app.run()
    }
    /// The More button beside a script, and the lines of its menu that show.
    @MainActor static func more(_ view: NSView) -> (hidden: Bool, lines: [String])? {
        if view.identifier?.rawValue == "script-ai-more", let button = view as? NSPopUpButton, let menu = button.menu {
            menu.delegate?.menuNeedsUpdate?(menu)
            return (button.isHidden, menu.items.dropFirst().filter { !$0.isHidden }.map(\.title))
        }
        for child in view.subviews { if let found = more(child) { return found } }
        return nil
    }
    @MainActor static func text(_ ai: ScriptAIPane) async -> String {
        (try? await ai.transcript.web.evaluateJavaScript("document.body.innerText")) as? String ?? ""
    }
    @MainActor static func js(_ ai: ScriptAIPane,_ source: String) async throws -> Any {
        try await ai.transcript.web.evaluateJavaScript(source) ?? NSNull()
    }
    // Exercise both settings in the test window without changing the Mac's accessibility preferences.
    @MainActor static func checkReplyMotion(_ window: NSWindow) async throws {
        var reduced = false
        var seen = true
        let activity = AIReplyActivity(reduceMotion: { reduced })
        activity.windowIsVisible = { _ in seen }
        let host = NSView(frame: NSRect(x: 0, y: 0, width: 200, height: 30))
        activity.frame = host.bounds
        host.addSubview(activity)
        activity.update(busy: true)
        try check(activity.spinner.isHidden, "an unattached activity does not spin")
        window.contentView!.addSubview(host)
        defer { host.removeFromSuperview() }
        try await wait { !activity.spinner.isHidden }
        host.layoutSubtreeIfNeeded()
        let frame = activity.label.frame
        // AppKit can expose the label itself or its text cell as the static text.
        let children = activity.accessibilityChildren() ?? []
        let child = children.first as AnyObject?
        try check(activity.spinner.style == .spinning && activity.spinner.isIndeterminate
                  && !activity.spinner.isAccessibilityElement() && !activity.spinner.canBecomeKeyView
                  && children.count == 1 && (child === activity.label || child === activity.label.cell)
                  && activity.label.accessibilityValue() == "Reply in progress…",
                  "the native spinner is decorative and the status text stays accessible")
        func setMotionReduced(_ value: Bool) {
            reduced = value
            NSWorkspace.shared.notificationCenter.post(name: NSWorkspace.accessibilityDisplayOptionsDidChangeNotification, object: nil)
            host.layoutSubtreeIfNeeded()
        }
        setMotionReduced(true)
        try check(activity.spinner.isHidden && !activity.label.isHiddenOrHasHiddenAncestor && activity.label.frame == frame,
                  "Reduce Motion keeps the text in place and stops animation during a reply")
        setMotionReduced(false)
        try check(!activity.spinner.isHidden && activity.label.frame == frame, "motion resumes without shifting the label")
        // A covered window, another Space and a locked screen all arrive as this notice.
        func setWindowSeen(_ value: Bool) {
            seen = value
            NotificationCenter.default.post(name: NSWindow.didChangeOcclusionStateNotification, object: window)
        }
        setWindowSeen(false)
        try check(activity.spinner.isHidden && !activity.isHidden && activity.label.frame == frame,
                  "a window that cannot be seen rests the spinner and keeps the words")
        setWindowSeen(true)
        try check(!activity.spinner.isHidden && activity.label.frame == frame, "the spinner resumes when the window is seen again")
        host.isHidden = true
        try check(activity.spinner.isHidden, "hiding a busy pane stops its spinner")
        host.isHidden = false
        try check(!activity.spinner.isHidden, "showing the pane again resumes a pending reply")
        host.removeFromSuperview()
        try check(activity.spinner.isHidden, "detaching a busy pane stops its spinner")
    }
    @MainActor static func run(_ v: Viewer) async throws {
        let root=URL(fileURLWithPath:FileManager.default.currentDirectoryPath)
        let storage=root.appendingPathComponent(".build/script-ai-mock-"+UUID().uuidString+"/chatgpt-mock")
        v.chatGPTTutor.shutdown()
        v.chatGPTTutor=ChatGPTTutor(executable:root.appendingPathComponent("Tests/mock-script-ai-server.py"),storage:storage,resources:v.root.appendingPathComponent("Tutor"))
        v.chatGPTTutor.changed={ [weak v] in v?.scriptAI.updateConnection() }
        func requests() -> [[String:Any]] {
            let text=(try? String(contentsOf:storage.appendingPathComponent("requests.jsonl"),encoding:.utf8)) ?? ""
            return text.split(separator:"\n").compactMap{try? JSONSerialization.jsonObject(with:Data($0.utf8)) as? [String:Any]}
        }
        func turns() -> Int { requests().filter{$0["method"] as? String=="turn/start"}.count }
        v.window.setContentSize(NSSize(width:1200,height:850))
        let workbook=v.newDocument(kind:"grid",title:"PRIVATE_WORKBOOK",url:v.root.appendingPathComponent("Grid/index.html"))
        try await wait { (try? await workbook.web.evaluateJavaScript("!!window.statsDirectGrid")) as? Bool==true }
        _=try await workbook.web.callAsyncJavaScript("""
        await statsDirectGrid.loadWorkbook({name:'PRIVATE_WORKBOOK',sheets:[{name:'Fictional',rows:10,columns:3,headerRow:true,cells:[
          {col:0,row:0,text:'Before',kind:'text'},{col:1,row:0,text:'After',kind:'text'},{col:2,row:0,text:'NHS number',kind:'text'},
          ...[10,20,30].map((n,i)=>({col:0,row:i+1,text:String(n),kind:'number'})),
          ...[8,17,25].map((n,i)=>({col:1,row:i+1,text:String(n),kind:'number'})),
          {col:2,row:1,text:'FAKE-IDENTIFIER',kind:'text'}]}]});return true;
        """,arguments:[:],in:nil,contentWorld:.page)
        v.analysisSourceID=workbook.id
        let original = "PRIVATE_SCRIPT <- c(1, 2, 3)"
        let first=v.makeRScript(script:original,saved:true)
        let editor = first.rPane!.editor
        let pair = "t.test(before, after, paired = TRUE)\nd <- before - after\n"
        let limits = "loa <- mean(d) + c(-1, 1) * qnorm(0.975) * sd(d)"
        let padding = "#" + String(repeating:" ",count:12_000 - pair.count - limits.count - 2) + "\n"
        let source = pair + padding + limits
        editor.string = source + " / sqrt(length(d))"
        let cut = ScriptAIContext(viewer:v,script:first,workbook:nil,active:{ true })
        let cutNotes = await cut.questionNotes
        try check(cutNotes.isEmpty,"the approved Script AI snapshot cannot turn a clipped mean interval into agreement evidence")
        editor.string = source + "\n# A later statement is outside the approved snapshot"
        let atBoundary = ScriptAIContext(viewer:v,script:first,workbook:nil,active:{ true })
        let boundaryNotes = await atBoundary.questionNotes
        try check(boundaryNotes == [AIQuestionNotes.scriptAgreementIncluded],
                  "the approved Script AI snapshot keeps complete agreement evidence before the cutoff")
        editor.string = original
        try check(editor.string == original,"the snapshot tests restore the script used by the mock conversation")
        let ai=v.scriptAI
        let output=root.appendingPathComponent(".build/script-ai-layout-output",isDirectory:true)
        try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true)
        func captureLayout(_ name:String) throws {
            v.window.contentView!.layoutSubtreeIfNeeded()
            if let bitmap=ai.view.bitmapImageRepForCachingDisplay(in:ai.view.bounds) {
                ai.view.cacheDisplay(in:ai.view.bounds,to:bitmap)
                let captured=NSImage(size:ai.view.bounds.size);captured.addRepresentation(bitmap)
                let image=NSImage(size:ai.view.bounds.size,flipped:false) { rect in
                    NSColor.windowBackgroundColor.setFill();rect.fill()
                    captured.draw(in:rect,from:.zero,operation:.sourceOver,fraction:1);return true
                }
                try NSBitmapImageRep(data:image.tiffRepresentation!)?.representation(using:.png,properties:[:])?.write(to:output.appendingPathComponent(name+".png"))
            }
        }
        func frame(_ view:NSView) -> NSRect { ai.view.convert(view.bounds,from:view) }
        func ordered(_ views:[NSView]) -> Bool {
            let frames=views.map(frame)
            return zip(frames,frames.dropFirst()).allSatisfy{$0.minY >= $1.maxY-1}
        }
        let icon=buttons(first.rPane!.view).first{$0.accessibilityLabel()=="AI assistance"}
        try check(icon != nil,"R script toolbar has an accessible AI icon")
        icon!.performClick(nil)
        try await wait { ai.visible && ai.view.window != nil }
        v.window.contentView!.layoutSubtreeIfNeeded()
        try check(ordered([ai.contextPanel,ai.input.enclosingScrollView!,ai.sendButton,ai.transcript.view]),"sharing, question, Send and conversation appear in that vertical order")
        try check(ai.scriptID==first.id && v.workspaceSplit.arrangedSubviews.count==2,"AI icon opens conversation dock beside the current script")
        try await checkReplyMotion(v.window)
        try check(ai.shareScript.state == .off && ai.shareWorkbook.state == .off && !ai.sendButton.isEnabled,"sharing starts off and unsigned Send is disabled")
        try await Task.sleep(nanoseconds:150_000_000)
        try check(turns()==0 && !requests().contains{$0["method"] as? String=="thread/start"},"opening the dock sends no question, document metadata or data")
        try check(more(ai.view)?.hidden == true,"with ChatGPT, More is not shown beside a script before there is an answer")
        _=try await v.chatGPTTutor.signIn();try await v.chatGPTTutor.refreshAccount()
        ai.input.string="NO_SHARING";ai.sendButton.performClick(nil)
        // Reliability audit D5: the next question, typed while the first is on its way, stays in the box.
        ai.input.string="NEXT_DRAFT"
        try await wait { (await text(ai)).contains("General R guidance") }
        try check(ai.input.string=="NEXT_DRAFT","reliability audit D5: a next question typed while the first is being sent stays in the box (Script and Report AI share this send)")
        // The local draft and the question sent are checked apart: the draft is never sent with the first question.
        func sentText() -> String { requests().filter{$0["method"] as? String=="turn/start"}.map{String(describing:$0)}.joined() }
        try check(sentText().contains("NO_SHARING") && !sentText().contains("NEXT_DRAFT"),"reliability audit D5: only the question sent goes out, not the next draft (Script AI, sharing off)")
        ai.input.string=""
        try check(turns()==1,"question-only round trip excludes script and workbook names/content")
        try await wait { !ai.isBusy }
        let answered = more(ai.view)
        try check(answered?.hidden == false && answered?.lines == [AnswerReport.command],"with an answer, More is there to report it to StatsDirect: \(answered?.lines ?? [])")
        ai.shareScript.performClick(nil);ai.shareWorkbook.performClick(nil)
        try check(!ai.sendButton.isEnabled && !ai.acknowledgement.isHidden,"sharing requires a separate no-identifiers confirmation")
        ai.input.string="  DATA_TEST \n";ai.send()
        try check(turns()==1 && !ai.isBusy,"native Send also refuses document sharing without confirmation")
        v.window.contentView!.layoutSubtreeIfNeeded()
        try captureLayout("sharing-expanded")
        let expandedHistoryHeight=ai.transcript.view.frame.height
        ai.acknowledgement.performClick(nil)
        v.window.contentView!.layoutSubtreeIfNeeded()
        try check(ai.sendButton.isEnabled,"confirming the selected content enables Send")
        try check(ai.notice.stringValue.isEmpty,"confirming sharing clears the earlier reminder to confirm")
        try check(ai.contextPanel.isHidden && ai.contextButton.title.contains("script and R output + workbook"),"confirmation collapses the boxes into a compact sharing summary")
        try check(ai.transcript.view.frame.height > expandedHistoryHeight+60 && v.window.firstResponder === ai.input,"collapsed sharing gives the conversation more space and focuses the question")
        try check(ordered([ai.contextButton,ai.input.enclosingScrollView!,ai.sendButton,ai.transcript.view]),"the question stays below the compact sharing summary and above the conversation")
        try captureLayout("sharing-confirmed")
        ai.contextButton.performClick(nil)
        try check(!ai.contextPanel.isHidden && ai.acknowledgement.state == .on && ai.sendButton.isEnabled,"sharing can be reviewed without discarding confirmation")
        ai.shareWorkbook.performClick(nil)
        try check(!ai.contextPanel.isHidden && ai.acknowledgement.state == .on && ai.sendButton.isEnabled,"changing selected context within the same data session reuses acceptance")
        ai.shareWorkbook.performClick(nil)
        ai.sendButton.performClick(nil)
        try await wait { (await text(ai)).contains("three approved worksheet rows") }
        try check(turns()==2 && ai.acknowledgement.state == .on && ai.sendButton.isEnabled,"session acceptance remains valid for follow-up questions")
        try check(ai.input.string.isEmpty,"reliability audit D5: a question sent as typed leaves the box, with the spaces and line breaks around it")
        try check(ai.contextPanel.isHidden && ai.contextButton.title.contains("Sharing:"),"reply keeps the session sharing controls collapsed")
        ai.contextButton.performClick(nil)
        try check(!ai.contextPanel.isHidden && ai.acknowledgement.state == .on,"compact review preserves the session acceptance")
        ai.contextButton.performClick(nil)
        try check(first.rPane!.editor.string=="PRIVATE_SCRIPT <- c(1, 2, 3)","AI reply and suggested code do not alter or run the script")
        try check((await text(ai)).contains("Shared for this question:") && ai.conversations[first.id]!.messages.contains{$0["context"]?.contains("PRIVATE_WORKBOOK")==true},"conversation records the actual shared scope locally")
        var context=ScriptAIContext(viewer:v,script:first,workbook:workbook,active:{true})
        try check(!context.tools.contains{["statsdirect_run_analysis","statsdirect_open_analysis"].contains($0["name"] as? String ?? "")},"assistant exposes only read-only tools")
        do { _=try await context.call("statsdirect_run_analysis",[:]);throw NSError(domain:"ScriptAI",code:1,userInfo:[NSLocalizedDescriptionKey:"AI could run an analysis"]) }
        catch let error as NSError { try check(error.localizedDescription.contains("does not allow"),"unapproved write/execute tools are refused") }
        do { _=try await context.call("statsdirect_read_data",["documentId":workbook.id,"columns":[2],"firstRow":2,"lastRow":2]);throw NSError(domain:"ScriptAI",code:1,userInfo:[NSLocalizedDescriptionKey:"Identifier read succeeded"]) }
        catch { let detail=(error as NSError).userInfo["WKJavaScriptExceptionMessage"] as? String ?? error.localizedDescription;try check(detail.localizedCaseInsensitiveContains("identifier"),"identifier-heading protection remains active after consent") }
        let unrelated=v.newDocument(kind:"grid",title:"NOT_SHARED",url:v.root.appendingPathComponent("Grid/index.html"))
        try check(!v.aiSharing.accepted && !ai.sendButton.isEnabled,"selecting a different data document resets acceptance")
        do { _=try await context.context();throw ChatGPTTutor.Failure(message:"Old data consent survived") }
        catch { try check(error.localizedDescription.contains("selected data document changed"),"changing data invalidates an in-flight document scope") }
        context=ScriptAIContext(viewer:v,script:first,workbook:workbook,active:{true})
        do { _=try await context.call("statsdirect_read_data",["documentId":unrelated.id]);throw NSError(domain:"ScriptAI",code:1,userInfo:[NSLocalizedDescriptionKey:"Unapproved document read succeeded"]) }
        catch { try check(error.localizedDescription.contains("not approved"),"new or unrelated documents do not enter the approved scope") }
        first.rPane!.editor.string="CHANGED_AFTER_CONSENT <- 99"
        let snapshot=try await context.call("statsdirect_read_document",["documentId":first.id])
        try check(snapshot["script"] as? String=="PRIVATE_SCRIPT <- c(1, 2, 3)","script edits during a reply do not expand the shared snapshot")
        workbook.gridVersion+=1
        do { _=try await context.call("statsdirect_workspace",[:]);throw NSError(domain:"ScriptAI",code:1,userInfo:[NSLocalizedDescriptionKey:"Stale workbook allowed"]) }
        catch { try check(error.localizedDescription.contains("changed after confirmation"),"changed workbooks require a new sharing decision") }
        ai.input.string="Keep this unsent question."
        let large=v.makeRScript(script:String(repeating:"x",count:20000),saved:true)
        let bounded=try await ScriptAIContext(viewer:v,script:large,workbook:nil,active:{true}).call("statsdirect_read_document",["documentId":large.id])
        try check((bounded["script"] as? String)?.count==12000 && bounded["truncated"] as? Bool==true,"large scripts return explicit bounded excerpts")
        try check(ai.scriptID==large.id && ai.conversations[large.id]?.messages.isEmpty==true && ai.shareScript.state == .on,"a different script has its own conversation and inherits the session context choice")
        v.tabs.selectTabViewItem(first.item)
        try check((await text(ai)).contains("three approved worksheet rows") && ai.scriptID==first.id,"returning to a script restores its conversation")
        try check(ai.input.string=="Keep this unsent question.","switching scripts preserves the unsent question")
        v.helpPane.contents()
        try check(!ai.visible && v.helpPane.visible && v.workspaceSplit.arrangedSubviews.count==2,"Help and AI share the right-hand dock without squeezing in a third pane")
        ai.open(first)
        try check(ai.visible && !v.helpPane.visible && v.workspaceSplit.arrangedSubviews.count==2,"AI reopens beside the script and preserves its conversation")
        try check(ai.input.string=="Keep this unsent question.","closing and reopening the dock preserves the unsent question")
        v.window.setContentSize(NSSize(width:980,height:620));v.window.contentView!.layoutSubtreeIfNeeded()
        ai.view.layoutSubtreeIfNeeded()
        try check(ai.view.bounds.width>=340 && ai.input.enclosingScrollView!.frame.height>=80 && ai.transcript.view.frame.height>=95,"composer, context and conversation fit the minimum docked window")
        func buttonTitles(_ view: NSView) -> [String] {
            view.subviews.flatMap { sub -> [String] in ((sub as? NSButton).map { [$0.title] } ?? []) + buttonTitles(sub) }
        }
        let nativeTitles = buttonTitles(ai.view)
        try check(!nativeTitles.contains("Copy R code") && !nativeTitles.contains("Open R code") && !nativeTitles.contains("Run in this R session"),
                  "the AI dock has no row of R buttons under the conversation, as on Windows: the R actions are in Suggested R code")
        let controls=ai.contextButton.superview!,controlsScroll=controls.enclosingScrollView!
        let composerBox=controls.convert(ai.input.enclosingScrollView!.bounds,from:ai.input.enclosingScrollView!)
        controls.scrollToVisible(composerBox)
        try check(controlsScroll.documentVisibleRect.contains(composerBox),"the full question box remains reachable in a short dock")
        controls.scrollToVisible(controls.convert(ai.contextPanel.bounds,from:ai.contextPanel))
        try captureLayout("short-dock")
        ai.shareScript.state = .off;ai.shareWorkbook.state = .off;ai.sharingChanged()
        _=try await js(ai,"window.getSelection().removeAllRanges();document.getElementById('messages').scrollTop=1e9;true")
        try check(ai.replyActivity.isHidden && ai.replyActivity.spinner.isHidden, "Script AI starts with no reply activity")
        // The checks below must not depend on whether this Mac's screen shows the test window.
        ai.replyActivity.windowIsVisible = { _ in true }
        ai.input.string="STREAM_TEST";ai.send()
        try await wait { (await text(ai)).contains("STREAM_STEP_0") }
        let activity = ai.replyActivity
        v.window.contentView?.layoutSubtreeIfNeeded()
        try check(!activity.isHiddenOrHasHiddenAncestor && activity.label.stringValue == "Reply in progress…"
                  && activity.spinner.isHidden == NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
                  && activity.enclosingScrollView == nil && activity.label.bounds.width >= activity.label.intrinsicContentSize.width - 0.5
                  && ai.stopButton.isEnabled, "Script AI shows reply progress in the fixed heading above the conversation")
        let progressFrame = frame(activity)
        try captureLayout("reply-in-progress")
        let history=ai.transcript.view
        func atBottom() async throws -> Bool { try await js(ai,"(()=>{const e=document.getElementById('messages');return e.scrollHeight-e.clientHeight-e.scrollTop<3})()") as? Bool == true }
        func advance(_ step:Int) async throws {
            try Data().write(to:storage.appendingPathComponent("stream-step-\(step)"))
            try await wait { (await text(ai)).contains("STREAM_STEP_\(step+1)") }
        }
        try check(try await atBottom(),"a reader at the bottom follows a growing streamed reply")
        let streamingComposerFrame=frame(ai.input.enclosingScrollView!),streamingHistoryFrame=frame(history)
        _=try await js(ai,"window.getSelection().removeAllRanges();document.getElementById('messages').scrollTop=120;true")
        let readingOrigin=try await js(ai,"document.getElementById('messages').scrollTop") as! Double
        try await advance(0)
        try check(abs((try await js(ai,"document.getElementById('messages').scrollTop") as! Double)-readingOrigin)<1,"streaming preserves an earlier reading position without a selection")
        let select="""
        (()=>{const walker=document.createTreeWalker(document.getElementById('messages'),NodeFilter.SHOW_TEXT);let n;const phrase='Paired measurements, 95% confidence intervals, and Unicode α 🧪.';while(n=walker.nextNode()){const i=n.textContent.indexOf(phrase);if(i>=0){window.getSelection().setBaseAndExtent(n,i+phrase.length,n,i);return phrase;}}throw Error('Selection fixture missing')})()
        """
        let selected=try await js(ai,select) as! String
        let selectedOrigin=try await js(ai,"document.getElementById('messages').scrollTop") as! Double
        try await advance(1)
        let selection=try await js(ai,"window.getSelection().toString()") as! String
        let afterSelectionTop=try await js(ai,"document.getElementById('messages').scrollTop") as! Double
        try check(selection==selected && abs(afterSelectionTop-selectedOrigin)<1,"streaming preserves selected Unicode text and its reading position")
        try check(frame(ai.input.enclosingScrollView!)==streamingComposerFrame && frame(history)==streamingHistoryFrame,"reply chunks do not move the question box or conversation pane")
        try check(!activity.isHidden && frame(activity) == progressFrame && activity.label.stringValue == "Reply in progress…",
                  "streaming leaves the activity text and position unchanged")
        let board=NSPasteboard.general
        let saved=board.pasteboardItems?.map { item in item.types.reduce(into:[NSPasteboard.PasteboardType:Data]()){$0[$1]=item.data(forType:$1)} } ?? []
        v.window.makeFirstResponder(ai.transcript.web)
        NSApp.sendAction(NSSelectorFromString("copy:"),to:ai.transcript.web,from:nil)
        try await wait { board.string(forType:.string)==selected }
        let copied=board.string(forType:.string)
        board.clearContents();board.writeObjects(saved.map { data in let item=NSPasteboardItem();for(type,value) in data {item.setData(value,forType:type)};return item })
        try check(copied==selected,"selected conversation text copies from the WebView during streaming")
        _=try await js(ai,"document.getElementById('messages').scrollTop=1e9;true")
        let selectedBottomOrigin=try await js(ai,"document.getElementById('messages').scrollTop") as! Double
        try await advance(2)
        let sameSelection=try await js(ai,"window.getSelection().toString()") as! String
        let afterBottomTop=try await js(ai,"document.getElementById('messages').scrollTop") as! Double
        try check(sameSelection==selected && abs(afterBottomTop-selectedBottomOrigin)<1,"an active selection suppresses following even at the bottom")
        _=try await js(ai,"window.getSelection().removeAllRanges();document.getElementById('messages').scrollTop=1e9;true")
        try await advance(3)
        try check(try await atBottom(),"following resumes when the reader clears selection and returns to the bottom")
        _=try await js(ai,select)
        _=try await js(ai,"document.getElementById('messages').scrollTop=\(readingOrigin);true")
        try Data().write(to:storage.appendingPathComponent("stream-step-4"))
        try await wait { !ai.isBusy }
        try check(activity.isHidden && activity.spinner.isHidden, "finishing a script reply clears the activity")
        try await wait { (try? await js(ai,"!!document.querySelector('[data-code=r]:not(:disabled)')")) as? Bool == true }
        let finalSelection=try await js(ai,"window.getSelection().toString()") as! String
        let afterFinishTop=try await js(ai,"document.getElementById('messages').scrollTop") as! Double
        try check(finalSelection==selected && abs(afterFinishTop-readingOrigin)<1,"finishing the HTML reply preserves reading and selection")
        try check(try await js(ai,"getComputedStyle(document.querySelector('pre code')).fontFamily.includes('monospace')") as? Bool == true,"R code is formatted in the WebView")
        let turnsBeforeCancel=turns()
        ai.input.string="CANCEL_TEST";v.window.makeKeyAndOrderFront(nil);NSApp.activate(ignoringOtherApps:true)
        try await wait {
            v.window.makeFirstResponder(ai.input)
            return ai.isFocused
        }
        let sendEvent=NSEvent.keyEvent(with:.keyDown,location:.zero,modifierFlags:.command,timestamp:0,windowNumber:v.window.windowNumber,context:nil,characters:"\r",charactersIgnoringModifiers:"\r",isARepeat:false,keyCode:36)!
        NSApp.postEvent(sendEvent,atStart:false)
        do { try await wait { turns()==turnsBeforeCancel+1 } }
        catch {
            // what stood in the way of the send: the pane's notice and state, for a timeout's diagnosis
            print("DIAGNOSTIC Command-Return: turns \(turns()) (before \(turnsBeforeCancel)), focused \(ai.isFocused), busy \(ai.isBusy), account \(v.chatGPTTutor.account != nil), keyWindow is viewer \(NSApp.keyWindow === v.window), notice: \(ai.notice.stringValue)");fflush(stdout)
            throw error
        }
        try check(!first.rPane!.isRunning && first.rPane!.editor.string=="CHANGED_AFTER_CONSENT <- 99","Command-Return in the AI composer sends the question without running R")
        ai.stopButton.performClick(nil)
        try check(!ai.isBusy,"Stop cancels the assistant without stopping R")
        try check(activity.isHidden && activity.spinner.isHidden, "Stop clears the script reply indicator")
        UserDefaults.standard.set(true,forKey:"DisableOnlineTutor");ai.updateConnection()
        try check(!ai.sendButton.isEnabled && !ai.connection.isEnabled,"institutional AI policy disables connection and Send")
        UserDefaults.standard.set(false,forKey:"DisableOnlineTutor")
        // Enforcing the policy intentionally shuts down the provider and clears
        // its account. Reconnect the fixture before testing subsequent replies.
        _ = try await v.chatGPTTutor.signIn()
        try await v.chatGPTTutor.refreshAccount()
        ai.updateConnection()
        try await checkRReplay(v,first,workbook,sentText)
        try await checkFenceLanguageReplay(v,first)
        try await checkCodeBlockMatching(v,first)
        try await checkCutBlockClicks(v,first)
        ai.newConversation()
        try check(ai.contextPanel.isHidden,"a new conversation reuses the accepted app session")
        try check(ai.conversations[first.id]?.messages.isEmpty==true && ai.shareScript.state == .off && ai.shareWorkbook.state == .off,"New conversation removes prior context from subsequent prompts")
        let nativeMenus=NSApp.mainMenu!.items.compactMap(\.submenu)
        let menuTitles=nativeMenus.map(\.title)
        try check(menuTitles==["StatsDirect","File","Edit","Format","Worksheet","Data","Analysis","Graphics","Window","Help"],
                  "the macOS menu bar retains every application menu, with Window before Help")
        let file=nativeMenus.first{$0.title=="File"}!
        let close=file.items.first{$0.action==#selector(Viewer.closeTab)}!
        try check(close.keyEquivalent=="w" && close.keyEquivalentModifierMask == .command,
                  "the native File menu retains Command-W")
        v.window.makeFirstResponder(ai.input)
        try check(NSApp.sendAction(close.action!,to:close.target,from:close),"the native File menu invokes Close Document")
        try check(!ai.visible && v.documents.contains(where:{$0===first}),"Command-W closes a focused AI dock without closing the script")
        ai.open(first);v.remove(first)
        try check(!ai.visible && ai.scriptID==nil && ai.conversations[first.id]==nil,"closing a script closes its AI dock and releases its conversation")
        let content=v.window.contentView!
        content.layoutSubtreeIfNeeded()
        let tabFrame=v.documentTabScroll.frame
        let tabTopGap=content.isFlipped ? tabFrame.minY-content.bounds.minY : content.bounds.maxY-tabFrame.maxY
        let duplicateMenus=buttons(content).filter{menuTitles.contains($0.identifier?.rawValue ?? "")}
        try check((0...8).contains(tabTopGap) && tabFrame.height>0 &&
                  v.documentTabScroll.documentView === v.documentTabs &&
                  v.documentTabs.arrangedSubviews.count==v.documents.count && duplicateMenus.isEmpty,
                  "the top row in the window contains document tabs and no duplicate application menus")
        let help=nativeMenus.first{$0.title=="Help"}!
        let example=help.items.first{$0.action==#selector(Viewer.openExampleWorkbook)}!
        let helpSections=help.items.suffix(6).map{$0.isSeparatorItem ? "|" : $0.title}
        try check(helpSections==["|","Example workbook","|","Check for Updates…","|","About StatsDirect…"] && help.items.last?.action==#selector(Viewer.showAbout),"Example workbook has its own section before updates, with About last in Help")
        try check(NSApp.sendAction(example.action!,to:example.target,from:example),"the Help menu invokes the example workbook command")
        try await wait {
            guard let doc=v.active,doc.workbookName=="test.xlsx",doc.workbookID != nil else { return false }
            return (try? await doc.web.evaluateJavaScript("!!window.statsDirectGrid && statsDirectGrid.csvData().includes('PEFR')")) as? Bool==true
        }
        try check(true,"Help opens the bundled example workbook with its PEFR data")
        // Last, because a worksheet of its own changes the documents that the accepted sharing covered.
        try await checkColumnTitleNotes(v)
        try await checkUnavailableResults(v)
        if CommandLine.arguments.contains("--stay-open") { v.window.setContentSize(NSSize(width:1200,height:850));ai.open(large) }
    }
    @MainActor static func checkRReplay(_ v: Viewer,_ first: Document,_ workbook: Document,_ sentText: () -> String) async throws {
        let ai=v.scriptAI
        ai.newConversation()
        first.rPane!.editor.string="before <- c(312,242,340,388,296,254,391,402,290)\nafter <- c(300,201,232,312,220,256,328,330,231)"
        ai.shareScript.state = .on;ai.sharingChanged();if !v.aiSharing.accepted { ai.acknowledgement.performClick(nil) }
        ai.input.string="PEFR_CONTEXT";ai.sendButton.performClick(nil)
        // Reliability audit D5 (Codex's retest): a line break and spaces typed after the question while it is sent begin the next one.
        ai.input.string="PEFR_CONTEXT\n  "
        try check(ai.isBusy,"the question is sent and its reply is being written")
        let latest="document.querySelector('article.assistant:last-of-type')"
        let section=latest+".querySelector('details[data-r-block]')"
        try await wait {
            guard !ai.isBusy else { return false }
            return (try? await js(ai,"!!\(section)?.querySelector('[data-reply-code=copyAllR]:not(:disabled)')")) as? Bool == true
        }
        try check(try await js(ai,"(()=>{const a=\(latest),d=\(section);return a.querySelectorAll('details[data-r-block]').length===1 && !d.open && d.firstElementChild.textContent==='Suggested R code' && Array.from(d.querySelectorAll('.code-block[role=group]'), g=>g.getAttribute('aria-label')).join(',')==='R block 1,R block 2' && d.querySelectorAll('[data-code=r]').length===2 && a.innerText.includes('Then analyse') && !a.innerText.includes('wilcox.test')})()") as? Bool == true,
                  "two R blocks share one closed section while the prose between them remains visible")
        _=try await js(ai,"\(section).querySelector('summary').click();true")
        // Refresh the actual web view with the same reply, as happens when another turn streams.
        _=try await js(ai,"window.preRedrawAction=\(section).querySelector('[data-reply-code=copyAllR]');window.preRedrawAction.focus();true")
        ai.transcript.revealWorksheetActions()
        try await wait { (try? await js(ai,"!window.preRedrawAction.isConnected && \(section).open && document.activeElement===\(section).querySelector('[data-reply-code=copyAllR]')")) as? Bool == true }
        try check(true,"redrawing the conversation keeps the reader’s section open and keyboard focus on the same action")
        let chat=ai.conversations[first.id]!,reply=chat.messages.last!,generation=chat.generation
        let board=NSPasteboard.general
        let saved=board.pasteboardItems?.map { item in item.types.reduce(into:[NSPasteboard.PasteboardType:Data]()){$0[$1]=item.data(forType:$1)} } ?? []
        func restoreBoard() { board.clearContents();board.writeObjects(saved.map { data in let item=NSPasteboardItem();for(type,value) in data {item.setData(value,forType:type)};return item }) }
        board.clearContents()
        _=try await js(ai,"\(section).querySelector('[data-reply-code=copyAllR]').click();true")
        try await wait { board.string(forType:.string)?.contains("wilcox.test") == true }
        let copiedReply=board.string(forType:.string) ?? "",replyBlocks=ConversationRScript.blocks(reply["text"]!).map(\.code)
        restoreBoard()
        try check(replyBlocks.count==2 && copiedReply==replyBlocks.joined(separator:"\n\n") && copiedReply.hasPrefix("d <- before - after\n\nt.test(")
                  && copiedReply.contains("wilcox.test") && !copiedReply.contains("Then analyse") && !copiedReply.contains("AI suggestion") && !copiedReply.contains("before <- c(312"),
                  "Copy all R code inside the section copies this reply's two blocks with their original whitespace")
        first.rPane!.editor.string="before <- 999\nafter <- 1"
        _=try await js(ai,"\(section).querySelector('[data-reply-code=openAllR]').click();true")
        try await wait { v.active !== first && v.active?.rPane != nil }
        let full=v.active!.rPane!.editor.string
        try check(full.contains("before <- c(312") && !full.contains("before <- 999") && full.contains("d <- before - after") && full.contains("wilcox.test"),"Open all in R uses the approved source and both R blocks even after the editor changes")
        try check(v.active!.rPane!.isRunning == false,"opening the complete AI suggestion does not run it")
        ai.open(first)

        ai.openCode(generation:generation,messageID:reply["id"]!,blockIndex:1)
        try check(v.active!.rPane!.editor.string==full && !v.active!.rPane!.isRunning,"per-block Open in R includes the earlier definition block and source")
        ai.open(first);ai.shareScript.state = .off;ai.shareWorkbook.state = .off;ai.sharingChanged()
        try check(ai.input.string=="PEFR_CONTEXT\n  ","reliability audit D5: a line break and spaces typed after a question while it is sent stay in the box")
        try check(sentText().contains("PEFR_CONTEXT") && !sentText().contains("PEFR_CONTEXT\\n"),"reliability audit D5: the shared question went out as typed, without what was typed after it (Script AI, sharing on)")
        ai.input.string="PEFR_FOLLOWUP";ai.sendButton.performClick(nil)
        try await wait { (try? await js(ai,"!!\(section)?.querySelector('code')?.textContent.includes('length(d)==9')")) as? Bool == true }
        let single=try await js(ai,"(()=>{const d=\(section);return !d.open && !d.querySelector('[data-reply-code]') && d.querySelectorAll('[data-code]').length===2;})()") as? Bool
        try check(single == true,"a one-block follow-up has only Copy and Open in R inside its own closed section")
        _=try await js(ai,"\(section).querySelector('summary').click();true")
        board.clearContents()
        _=try await js(ai,"\(section).querySelector('[data-code=copy]').click();true")
        try await wait { board.string(forType:.string)?.contains("length(d)==9") == true }
        let copiedFollowUp=board.string(forType:.string)
        restoreBoard()
        try check(copiedFollowUp=="stopifnot(length(d)==9)\nmean(d)","Copy R code takes the latest reply only, without earlier replies' code")
        _=try await js(ai,"\(section).querySelector('[data-code=r]').click();true")
        try await wait { v.active !== first && v.active?.rPane != nil }
        try check(v.active!.rPane!.editor.string.contains("before <- c(312") && v.active!.rPane!.editor.string.contains("d <- before - after"),"question-only follow-up retains earlier approved R dependencies locally")
        ai.open(first)
        ai.openCode(generation:generation,messageID:reply["id"]!,blockIndex:1)
        try check(!v.active!.rPane!.editor.string.contains("length(d)==9"),"older reply excludes later follow-up code")
        ai.open(first);ai.newConversation()
        let count=v.documents.count
        ai.openCode(generation:generation,messageID:reply["id"]!,blockIndex:1)
        try check(v.documents.count==count,"queued code click from an old conversation is rejected")
        let context=ScriptAIContext(viewer:v,script:nil,workbook:workbook,active:{true})
        let read=try await context.call("statsdirect_read_data",["documentId":workbook.id,"columns":[0,1],"firstRow":2,"lastRow":4])
        try check((read["rCode"] as? String)?.contains("column_1")==true && context.rData.contains("10, 20, 30"),"read_data supplies explicit R bindings from the exact bounded worksheet read")
    }

    /// Reliability audit A3. Without a workbook session, refuse A4 = B4*2 even if the file saved 30.
    /// The literal rows above it are usable. Entering the same formula on a fresh sheet starts the native
    /// session and verifies the full read.
    @MainActor static func checkUnavailableResults(_ v: Viewer) async throws {
        let book=v.newDocument(kind:"grid",title:"STALE_WORKBOOK",url:v.root.appendingPathComponent("Grid/index.html"))
        try await wait { (try? await book.web.evaluateJavaScript("!!window.statsDirectGrid")) as? Bool==true }
        func shows(_ line: String) async -> Bool { ((try? await book.web.evaluateJavaScript("statsDirectGrid.csvData()")) as? String)?.contains(line)==true }
        func load(_ a4: String?, edit: Bool = false) async throws {
            let fourth = a4 ?? "{col:0,row:3,text:'',kind:'blank'}"
            _=try await book.web.evaluateJavaScript("statsDirectGrid.applyWorkbook({name:'STALE_WORKBOOK',formulaCount:\(a4 == nil ? 0 : 1),sheets:[{name:'S',rows:6,columns:2,headerRow:true,cells:[{col:0,row:0,text:'Response',kind:'text'},{col:0,row:1,text:'10',kind:'number'},{col:0,row:2,text:'20',kind:'number'},\(fourth),{col:1,row:3,text:'15',kind:'number'}]}]});true")
            if a4 == nil {
                // Use the page's formula-entry path rather than injecting the result or a mock session.
                _ = try await book.web.callAsyncJavaScript("""
                const session = window.statsDirectFormulaSession, w = session.workbook;
                if (!w.sheets[0].store.type([[0, 3, '=B4*2']])) throw Error('A4 was not entered');
                w.changed();
                await session.queue;
                if (session.info?.engine !== 'csharp' || statsDirectGrid.calculationStatus().status !== 'ready')
                    throw Error('A4 was not verified by the formula engine');
                return true;
                """, arguments: [:], in: nil, contentWorld: .page)
                try await wait { await shows("30,15") }
            } else {
                // With no session csvData suppresses a saved value. Wait for the new page before editing it.
                try await wait { await shows(",15") }
                if edit {
                    _ = try await book.web.evaluateJavaScript("statsDirectGrid.setCellText({col:1,row:3,text:'50'});true")
                    try await wait { await shows(",50") }
                }
            }
        }
        func values(_ read: [String:Any]) -> [String] { ((read["columns"] as? [[String:Any]])?.first?["values"] as? [Any] ?? []).compactMap { $0 as? String } }
        let missing="{col:0,row:3,text:'',kind:'blank',formula:'B4*2'}", cached="{col:0,row:3,text:'30',kind:'number',formula:'B4*2'}"
        let explicit:[String:Any]=["documentId":book.id,"columns":[0],"firstRow":2,"lastRow":4], implicit:[String:Any]=["documentId":book.id,"columns":[0],"firstRow":2]
        let cases:[(String,Bool,[String:Any],String)]=[(missing,false,explicit,"A2:A4 with A4's result never saved"),(missing,false,implicit,"rows from 2 with no last row and A4's result never saved"),
                                                       (cached,false,explicit,"A2:A4 with an unverified saved 30"),(cached,false,implicit,"the unverified saved 30 without a last row"),
                                                       (cached,true,explicit,"A2:A4 after an edit made A4's saved result stale"),(cached,true,implicit,"rows from 2 with no last row after the edit")]
        for (a4,edited,args,what) in cases {
            try await load(a4,edit:edited)
            let context=ScriptAIContext(viewer:v,script:nil,workbook:book,active:{true})
            do { _=try await context.call("statsdirect_read_data",args); throw NSError(domain:"ScriptAI",code:1,userInfo:[NSLocalizedDescriptionKey:"A3: Script AI read allowed: "+what]) }
            catch let error as ChatGPTTutor.Failure {
                try check(error.message == "Formula results are on hold. The formulas of this workbook are not calculated here. The worksheet was not read." && context.rData.isEmpty && context.reads.isEmpty,"A3: Script AI refuses "+what+" before any R data (\(error.message))")
            }
        }
        try await load(missing)
        let shortContext=ScriptAIContext(viewer:v,script:nil,workbook:book,active:{true})
        let shorter=try await shortContext.call("statsdirect_read_data",["documentId":book.id,"columns":[0],"firstRow":2,"lastRow":3])
        try check(values(shorter)==["10","20"] && shortContext.rData.contains("c(10, 20)"),"A3 control: Script AI reads a deliberately shorter range above the missing result")
        try await load(nil)
        let validContext=ScriptAIContext(viewer:v,script:nil,workbook:book,active:{true})
        let valid=try await validContext.call("statsdirect_read_data",implicit)
        try check(values(valid)==["10","20","30"] && validContext.rData.contains("c(10, 20, 30)") && valid["unavailableCell"]==nil,"A3 control: Script AI reads the verified result with its R binding")
        v.remove(book)
    }

    /// As on Windows 5.4.4 (64ba2c31): a worksheet read whose titles are only column positions says so, ChatGPT's own reads
    /// included. With First row has column names not ticked the Mac's sentence names the box; with it ticked, a column whose
    /// heading cell is empty is titled by its letter and the read carries Windows' sentence.
    @MainActor static func checkColumnTitleNotes(_ v: Viewer) async throws {
        let unticked = ScriptAIContext.titleNote(["headerRow":false,"columns":[["index":0,"title":"Before"]]])
        let empty = ScriptAIContext.titleNote(["headerRow":true,"columns":[["index":0,"title":"Before"],["index":27,"title":"Column AB"]]])
        let headed = ScriptAIContext.titleNote(["headerRow":true,"columns":[["index":0,"title":"Before"],["index":2,"title":"Column B"]]])
        try check(unticked == ScriptAIContext.positionTitles && empty == ScriptAIContext.emptyHeadingTitles && headed == nil,
                  "titles are called positions only when they are: all of them without headings, and with headings a column titled by its own letter")
        let book=v.newDocument(kind:"grid",title:"TITLES_WORKBOOK",url:v.root.appendingPathComponent("Grid/index.html"))
        try await wait { (try? await book.web.evaluateJavaScript("!!window.statsDirectGrid")) as? Bool==true }
        func read(headerRow: Bool, headings: [String]) async throws -> [String:Any] {
            let cells = headings.enumerated().filter { !$0.element.isEmpty }.map { "{col:\($0.offset),row:0,text:'\($0.element)',kind:'text'}" } +
                ["...[10,20,30].map((n,i)=>({col:0,row:i+1,text:String(n),kind:'number'}))",
                 "...[8,17,25].map((n,i)=>({col:1,row:i+1,text:String(n),kind:'number'}))"]
            _=try await book.web.callAsyncJavaScript("""
            await statsDirectGrid.loadWorkbook({name:'TITLES_WORKBOOK',sheets:[{name:'Fictional',rows:10,columns:2,headerRow:\(headerRow),cells:[\(cells.joined(separator:","))]}]});return true;
            """,arguments:[:],in:nil,contentWorld:.page)
            let context=ScriptAIContext(viewer:v,script:nil,workbook:book,active:{true})
            return try await context.call("statsdirect_read_data",["documentId":book.id,"columns":[0,1],"firstRow":2,"lastRow":4])
        }
        func titles(_ read: [String:Any]) -> [String] { (read["columns"] as? [[String:Any]] ?? []).compactMap { $0["title"] as? String } }
        let none = try await read(headerRow:false,headings:[])
        try check(titles(none) == ["Column A","Column B"] && none["columnTitles"] as? String == ScriptAIContext.positionTitles,
                  "a ChatGPT read without headings says that its titles are column positions, naming the box")
        let one = try await read(headerRow:true,headings:["Before",""])
        try check(titles(one) == ["Before","Column B"] && one["columnTitles"] as? String == ScriptAIContext.emptyHeadingTitles,
                  "with headings, a column whose heading cell is empty is titled by its letter, and the read says so in Windows' words")
        let both = try await read(headerRow:true,headings:["Before","After"])
        try check(titles(both) == ["Before","After"] && both["columnTitles"] == nil,"a read whose columns all have headings has no such sentence")
        v.remove(book)
    }

    @MainActor static func checkFenceLanguageReplay(_ v:Viewer,_ first:Document) async throws {
        let ai=v.scriptAI
        let firstCode="fence_first_r <- c(17, 23, 41)"
        let pythonCode="PYTHON_FENCE_ONLY = [101, 103, 107]"
        let selectedCode="fence_selected_third <- sum(fence_first_r)"
        let reply="""
        ```r echo=FALSE
        \(firstCode)
        ```
        ```python
        \(pythonCode)
        ```
        ```r
        \(selectedCode)
        ```
        """
        let messageID="fence-language-"+UUID().uuidString
        // Load the completed fixture through retained native conversation state,
        // just as a restored reply is rendered; keep the real WebView bridge.
        ai.conversations[first.id]!.messages.append(["id":messageID,"role":"assistant","text":reply])
        ai.open(first)
        let row="document.querySelector('[data-message-id=\""+messageID+"\"]')"
        try await wait { (try? await js(ai,"(()=>{const row=\(row);return row?.querySelectorAll('.code-block').length===3&&row.querySelectorAll('[data-code=r]:not(:disabled)').length===2})()")) as? Bool == true }
        try check(try await js(ai,"(()=>{const a=\(row),d=a.querySelector('details');return d.querySelectorAll('[data-code=r]').length===2 && a.querySelector(':scope .message-body>.code-block code')?.textContent.includes('PYTHON_FENCE_ONLY') && !d.querySelector('code').textContent.includes('PYTHON_FENCE_ONLY')})()") as? Bool == true,"the two R blocks are grouped in order while the Python block stays in the explanation")
        let count=v.documents.count
        _=try await js(ai,"\(row).querySelectorAll('[data-code=r]')[1].click();true")
        try await wait { v.documents.count==count+1 && v.active?.rPane != nil && v.active !== first }
        let opened=v.active!,pane=opened.rPane!,source=pane.editor.string
        try check(source.contains(firstCode) && source.hasSuffix(selectedCode+"\n") && !source.contains(pythonCode) && !source.contains("PYTHON_FENCE_ONLY"),"The second DOM Open in R click reaches the native host and selects the third fenced block, retaining earlier R context and excluding Python")
        try check(pane.editor.isEditable && !pane.isRunning,"Opening the metadata-fenced R suggestion leaves an editable script and runs nothing")
        v.remove(opened);v.tabs.selectTabViewItem(first.item);ai.open(first)
    }

    /// A click on a block's own buttons uses only the block this pane reads in the saved reply (the shared rule,
    /// Learning/code-blocks.mjs): the page's text finds the block, the reply's own text is what is copied or opened.
    @MainActor static func checkCodeBlockMatching(_ v:Viewer,_ first:Document) async throws {
        let ai=v.scriptAI
        let stepped="stepped_value <- 4"
        let tabbed="tab_fn <- function(x) {\n\tx + 1\n}"
        let python="PY_BLOCK_ONLY = [2, 3, 5]"
        // A fence four spaces under a numbered step, a Tab-indented line, another language, and a block with no closing fence.
        let reply="Steps:\n\n1. Define it:\n    ```r\n    \(stepped)\n    ```\n\n```r\n\(tabbed)\n```\n\n```python\n\(python)\n```\n\n```r\nunfinished_block <- TRUE"
        let messageID="code-blocks-"+UUID().uuidString
        ai.conversations[first.id]!.messages.append(["id":messageID,"role":"assistant","text":reply])
        ai.open(first)
        let row="document.querySelector('[data-message-id=\""+messageID+"\"]')"
        func shownBlocks() async throws { try await wait { (try? await js(ai,"(()=>{const row=\(row);return row?.querySelectorAll('.code-block').length===4&&row.querySelectorAll('[data-code=r]:not(:disabled)').length===3})()")) as? Bool == true } }
        func copyButton(_ index: Int) -> String {
            let block = index == 2 ? "\(row).querySelector('.message-body>.code-block')" : "\(row).querySelectorAll('details .code-block')[\(index == 3 ? 2 : index)]"
            return block + ".querySelector('[data-code=copy]')"
        }
        try await shownBlocks()
        let board=NSPasteboard.general
        let saved=board.pasteboardItems?.map { item in item.types.reduce(into:[NSPasteboard.PasteboardType:Data]()){$0[$1]=item.data(forType:$1)} } ?? []
        func restoreBoard() { board.clearContents();board.writeObjects(saved.map { data in let item=NSPasteboardItem();for(type,value) in data {item.setData(value,forType:type)};return item }) }
        let noticeBefore=ai.notice.stringValue
        board.clearContents();board.setString("unchanged",forType:.string)
        _=try await js(ai,copyButton(1)+".click();true")
        try await wait { (try? await js(ai,copyButton(1)+".textContent==='Copied'")) as? Bool == true }
        let copiedTab=board.string(forType:.string)
        _=try await js(ai,copyButton(2)+".click();true")
        try await wait { (try? await js(ai,copyButton(2)+".textContent==='Copied'")) as? Bool == true }
        let copiedPython=board.string(forType:.string)
        try check(copiedTab==tabbed,"Copy on a block with a Tab-indented line copies the reply's own text, tab included, and the page then says Copied")
        try check(copiedPython==python,"Copy on a block in another language copies that block")
        let count=v.documents.count
        _=try await js(ai,"\(row).querySelectorAll('[data-code=r]')[0].click();true")
        try await wait { v.documents.count==count+1 && v.active?.rPane != nil && v.active !== first }
        let opened=v.active!,source=opened.rPane!.editor.string
        try check(source.hasSuffix(stepped+"\n") && !source.contains("tab_fn") && opened.rPane!.editor.isEditable && !opened.rPane!.isRunning,
                  "Open in R on a block fenced four spaces under a numbered step opens that block for review and runs nothing")
        v.remove(opened);v.tabs.selectTabViewItem(first.item);ai.open(first)
        try await shownBlocks()
        board.clearContents();board.setString("unchanged",forType:.string);ai.showNotice("")
        _=try await js(ai,copyButton(3)+".click();true")
        try await wait { ai.notice.stringValue==ConversationRScript.unmatchedNotice }
        try await Task.sleep(nanoseconds:300_000_000)
        let label=try await js(ai,copyButton(3)+".textContent") as? String
        let afterUnmatched=board.string(forType:.string)
        ai.showNotice("")
        let before=v.documents.count
        _=try await js(ai,"\(row).querySelectorAll('[data-code=r]')[2].click();true")
        try await wait { ai.notice.stringValue==ConversationRScript.unmatchedNotice }
        let openedNothing=v.documents.count==before
        restoreBoard();ai.showNotice(noticeBefore)
        try check(afterUnmatched=="unchanged" && label=="Copy","Copy on a block the pane cannot match (no closing fence) copies nothing, says so, and the page does not say Copied")
        try check(openedNothing,"Open in R on a block the pane cannot match opens nothing and says so")
    }
    /// The review of learning-v1.1.13 (5 December 2026). Under a numbered step, marked 18 ends a fence at an R console line
    /// at the left margin; the stray closing fence then swallows the next block, "mean(x)". The page shows the R blocks
    /// x <- c(1, 2, 3) (cut short), x <- c(4, 5, 6) and mean(x); this pane reads four. Matching the last click by its text
    /// alone would open the pane's first mean(x), in a script without x <- c(4, 5, 6). Every R block of that reply must
    /// open nothing and say so. A closing fence followed by a tab ends the page's first block but not the pane's, so the
    /// page's second block, y <- 2, is the pane's second block too, after a first block that holds the fence lines: only
    /// the code the page sends for the R blocks before it (`before`) tells them apart. A reply the page shows as the pane
    /// reads it opens the clicked block with each R block before it, however often their code repeats. Raw HTML in a reply
    /// that carries the code buttons' attribute is not a block: the page renders and its real block opens.
    @MainActor static func checkCutBlockClicks(_ v:Viewer,_ first:Document) async throws {
        let ai=v.scriptAI
        let cut="1. In the console:\n   ```r\n   x <- c(1, 2, 3)\n> mean(x)\n[1] 2\n   ```\n\nCheck the mean:\n\n```r\nmean(x)\n```\n\nNow change the data:\n\n```r\nx <- c(4, 5, 6)\n```\n\n```r\nmean(x)\n```"
        let plain="```r\nx <- c(1, 2, 3)\n```\n\n```r\nmean(x)\n```\n\n```r\nx <- c(4, 5, 6)\n```\n\n```r\nmean(x)\n```"
        let fenceTab="```r\nx <- 1\n```\t\n\n```r\ny <- 2\n```\n\n```r\ny <- 2\n```"
        let stray="In HTML, <code> and <b data-code=r @x> mark it.\n\n```r\nmean(x)\n```"
        let cutID="cut-block-"+UUID().uuidString,plainID="same-code-"+UUID().uuidString
        let tabID="fence-tab-"+UUID().uuidString,strayID="stray-attribute-"+UUID().uuidString
        ai.conversations[first.id]!.messages.append(contentsOf:[["id":cutID,"role":"assistant","text":cut],["id":plainID,"role":"assistant","text":plain],
                                                                ["id":tabID,"role":"assistant","text":fenceTab],["id":strayID,"role":"assistant","text":stray]])
        func rButtons(_ id: String) -> String { "document.querySelector('[data-message-id=\""+id+"\"]').querySelectorAll('[data-code=r]')" }
        // The page's R blocks of each reply, as marked 18 shows them.
        let ids=[cutID,plainID,tabID,strayID]
        let expected=["x <- c(1, 2, 3)|x <- c(4, 5, 6)|mean(x)","x <- c(1, 2, 3)|mean(x)|x <- c(4, 5, 6)|mean(x)","x <- 1|y <- 2|y <- 2","mean(x)"].joined(separator:" / ")
        let perReply=ids.map { "Array.from(\(rButtons($0)),b=>b.closest('.code-block')?.querySelector('code')?.textContent??'(none)').join('|')" }
        let pageBlocks="["+perReply.joined(separator:",")+"].join(' / ')"
        var seen=""
        func shown() async throws {
            do { try await wait { seen=(try? await js(ai,pageBlocks)) as? String ?? ""; return seen==expected } }
            catch { throw NSError(domain:"ScriptAI",code:3,userInfo:[NSLocalizedDescriptionKey:"The page shows the R blocks "+seen.debugDescription+", not "+expected.debugDescription]) }
        }
        ai.open(first)
        try await shown()
        let noticeBefore=ai.notice.stringValue
        func refused(_ id: String,_ index: Int,_ what: String) async throws {
            ai.showNotice("")
            let count=v.documents.count
            _=try await js(ai,"\(rButtons(id))[\(index)].click();true")
            try await wait { ai.notice.stringValue==ConversationRScript.unmatchedNotice || v.documents.count != count }
            try await Task.sleep(nanoseconds:300_000_000)
            let opened=v.documents.count==count ? "" : v.active?.rPane?.editor.string ?? "?"
            let detail=opened.isEmpty ? "" : "; it opened a script ending: "+String(opened.suffix(160)).debugDescription
            try check(opened.isEmpty && ai.notice.stringValue==ConversationRScript.unmatchedNotice,"Open in R on R block \(index+1) of "+what+" opens nothing and says so"+detail)
            if !opened.isEmpty { v.remove(v.active!);v.tabs.selectTabViewItem(first.item);ai.open(first) }
        }
        for index in 0..<3 { try await refused(cutID,index,"a reply whose first block the page cuts short") }
        try await refused(tabID,1,"a reply whose first block ends at a closing fence followed by a tab, where only `before` differs from the pane's")
        for index in [0,2] { try await refused(tabID,index,"a reply whose first block ends at a closing fence followed by a tab") }
        // Posted as the page posts Open in R on the plain reply's second block: a `before` that is not a list, or a `code`
        // that is not text, matches nothing; a page that sends no `before` is matched by position and text.
        let generation=ai.conversations[first.id]!.generation
        func post(_ click: [String:Any]) async throws {
            var message: [String:Any]=["action":"openR","generation":generation,"messageID":plainID,"blockIndex":1]
            message.merge(click) { $1 }
            _=try await js(ai,"window.webkit.messageHandlers.statsDirectAI.postMessage("+String(decoding:try JSONSerialization.data(withJSONObject:message),as:UTF8.self)+");true")
        }
        for (click,what) in [(["before":NSNull(),"code":"mean(x)"] as [String:Any],"a `before` that is not a list"),
                             (["before":["x <- c(1, 2, 3)"],"code":NSNull()] as [String:Any],"a `code` that is not text")] {
            ai.showNotice("")
            let count=v.documents.count
            try await post(click)
            try await wait { ai.notice.stringValue==ConversationRScript.unmatchedNotice || v.documents.count != count }
            try await Task.sleep(nanoseconds:300_000_000)
            let openedNothing=v.documents.count==count
            if !openedNothing { v.remove(v.active!);v.tabs.selectTabViewItem(first.item);ai.open(first) }
            try check(openedNothing && ai.notice.stringValue==ConversationRScript.unmatchedNotice,"Open in R sent with "+what+" opens nothing and says so")
        }
        ai.showNotice(noticeBefore)
        // The script's part for the selected reply: its R blocks up to the clicked one, each under its label (ConversationRScript.build).
        let plainBlocks=["x <- c(1, 2, 3)","mean(x)","x <- c(4, 5, 6)","mean(x)"]
        func selected(_ count: Int,_ blocks: [String]) -> String { (0..<count).map { "\n# Selected message — R block \($0+1)\n"+blocks[$0]+"\n" }.joined() }
        func opens(_ click: () async throws -> Void,_ suffix: String,_ what: String) async throws {
            let count=v.documents.count
            try await click()
            try await wait { v.documents.count==count+1 && v.active?.rPane != nil && v.active !== first }
            let opened=v.active!,source=opened.rPane!.editor.string
            try check(source.hasSuffix(suffix) && !opened.rPane!.isRunning,what+" opens that block with each R block before it, and runs nothing")
            v.remove(opened);v.tabs.selectTabViewItem(first.item);ai.open(first)
            try await shown()
        }
        for index in [1,3] {
            try await opens({ _=try await js(ai,"\(rButtons(plainID))[\(index)].click();true") },selected(index+1,plainBlocks),
                            "Open in R on R block \(index+1) of a reply that repeats mean(x)")
        }
        try await opens({ try await post(["code":"mean(x)"]) },selected(2,plainBlocks),"Open in R sent with no `before`, as an older page sends it,")
        try await opens({ _=try await js(ai,"\(rButtons(strayID))[0].click();true") },selected(1,["mean(x)"]),
                        "Open in R on the R block of a reply whose text carries the code buttons' attribute in raw HTML")
    }

}
