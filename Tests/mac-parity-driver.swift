import Cocoa
import WebKit
import PDFKit

@main struct MacParityTests {
    static func trace(_ text: String) {
        print("TRACE [\(ISO8601DateFormatter().string(from: Date()))]: \(text)"); fflush(stdout)
    }
    @MainActor static func scriptState(_ v: Viewer, _ doc: Document, _ phase: String) {
        let pane = doc.rPane!
        let operations = v.documents.filter { $0.scriptOwner === doc }.map {
            ["id": $0.id, "ready": String($0.operationReady), "job": $0.analysisJobID ?? "nil", "completed": $0.completedJobID ?? "nil"]
        }
        trace("\(phase): language=\(pane.language), running=\(pane.isRunning), state=\(pane.state.stringValue), file=\(pane.scriptFileName), active=\(v.active?.kind ?? "nil"), modal=\(NSApp.modalWindow?.title ?? "nil"), sheet=\(v.window.attachedSheet?.title ?? "nil"), operations=\(operations), source=\(pane.editor.string.debugDescription), console=\(pane.console.string.debugDescription)")
    }
    @MainActor static func check(_ value: Bool, _ text: String) throws {
        guard value else { throw NSError(domain:"MacParity",code:1,userInfo:[NSLocalizedDescriptionKey:text]) }
        print("PASS: " + text); fflush(stdout)
    }
    @MainActor static func wait(_ name: String = "native condition", _ condition: () async throws -> Bool) async throws {
        let end = Date().addingTimeInterval(45)
        while Date() < end { if try await condition() { return }; try await Task.sleep(nanoseconds:80_000_000) }
        throw NSError(domain:"MacParity",code:2,userInfo:[NSLocalizedDescriptionKey:"Timed out: " + name])
    }
    @MainActor static func js(_ doc: Document, _ code: String) async throws -> Any? { try await doc.web.evaluateJavaScript(code) }
    @MainActor static func yes(_ doc: Document, _ code: String) async throws -> Bool { try await js(doc,code) as? Bool == true }
    @MainActor static func main() {
        let app=NSApplication.shared;app.setActivationPolicy(.regular)
        UserDefaults.standard.set(false,forKey:"automaticUpdateChecks")
        // A saved value that is not one, as in a damaged preferences file, must cost only itself: the rest of this suite runs with it.
        UserDefaults.standard.set(["use-default-ci":true,"default-ci":"95","decp":Date(),"pdecp":"many"],forKey:"analysisDefaults")
        // The window opens where it was closed, as the app itself has it.
        UserDefaults.standard.set("60 90 900 560 0 0 4000 3000 ",forKey:"NSWindow Frame "+Viewer.windowPlace)
        let viewer=Viewer();viewer.keepsWindowPlace=true;app.delegate=viewer
        // Sample off the main thread so a blocked AppKit/WebKit call is visible.
        // The independent fatal watchdog below must still fire if sample stalls.
        let diagnostic = DispatchWorkItem {
            let folder = ProcessInfo.processInfo.environment["STATSDIRECT_PARITY_DIAGNOSTICS"] ?? FileManager.default.temporaryDirectory.path
            let path = URL(fileURLWithPath: folder).appendingPathComponent("sample-timeout.txt")
            trace("parity still running after 210 seconds; sampling PID \(ProcessInfo.processInfo.processIdentifier)")
            let sample = Process()
            sample.executableURL = URL(fileURLWithPath: "/usr/bin/sample")
            sample.arguments = [String(ProcessInfo.processInfo.processIdentifier), "2", "-file", path.path]
            do { try sample.run(); sample.waitUntilExit() }
            catch { trace("process sample failed: \(error)") }
            if let output = try? String(contentsOf: path, encoding: .utf8) { print(output); fflush(stdout) }
        }
        DispatchQueue.global().asyncAfter(deadline:.now()+210, execute:diagnostic)
        DispatchQueue.main.asyncAfter(deadline:.now()+0.5) { Task { @MainActor in
            do { try await run(viewer); print("PASS: Mac parity native suite"); fflush(stdout) }
            catch {
                print("FAIL: \(error)"); fflush(stdout)
                for doc in viewer.documents where doc.rPane != nil { scriptState(viewer, doc, "failure snapshot") }
                exit(1)
            }
            diagnostic.cancel()
            viewer.closeApproved=true;app.terminate(nil)
        } }
        DispatchQueue.global().asyncAfter(deadline:.now()+240) { print("FAIL: Mac parity timeout"); fflush(stdout); exit(1) }
        app.run()
    }
    @MainActor static func windowPlace(_ v: Viewer) async throws {
        let saved={ UserDefaults.standard.string(forKey:"NSWindow Frame "+Viewer.windowPlace) ?? "" }
        try check(v.window.frame.size==NSSize(width:900,height:560),"the window opens at the size it was closed with \(v.window.frame)")
        v.window.setFrame(NSRect(x:v.window.frame.minX+10,y:v.window.frame.minY+20,width:910,height:570),display:true)
        try await wait("the window's new place in the preferences") { saved().hasPrefix("\(Int(v.window.frame.minX)) \(Int(v.window.frame.minY)) 910 570 ") }
        try check(true,"a moved or resized window is remembered")
    }
    /// A value that JSON has no form for is refused where a page's values are written: the system's encoder ends the app on one.
    @MainActor static func unwritableValues(_ v: Viewer) async throws {
        guard let doc=v.active else { throw NSError(domain:"MacParity",code:3,userInfo:[NSLocalizedDescriptionKey:"no document"]) }
        v.operationScript(doc,"noSuchMethod",["value":Double.nan,"other":[Double.infinity]])
        try check((try? LearningRecordFile.data(["value":Double.nan]))==nil && !LearningRecordFile.fits(["value":-Double.infinity]) && LearningRecordFile.fits(["value":1.5]),
                  "a value that JSON cannot hold is refused and the app goes on")
    }
    /// Graphics Options: the page in the app, what it saves, and that Cancel saves nothing. The charts of this suite are then drawn with them.
    @MainActor static func graphicsOptions(_ v: Viewer) async throws {
        func set(_ doc:Document,_ name:String,_ value:String) async throws {
            _=try await js(doc,"""
            (()=>{const field=document.querySelector('[name=\(name)]'),proto=field.tagName==='SELECT'?HTMLSelectElement.prototype:HTMLInputElement.prototype;
              Object.getOwnPropertyDescriptor(proto,'value').set.call(field,'\(value)');field.dispatchEvent(new Event(field.tagName==='SELECT'?'change':'input',{bubbles:true}));return true;})()
            """)
        }
        func open() async throws -> Document {
            v.openAnalysisOperation("GraphicsOptions",label:"Graphics Options",sourceID:nil);let page=v.active!
            try await wait("the graphics options") { try await yes(page,"!!document.querySelector('.settings-form [name=markers],.settings-form [name=shape9]')") }
            return page
        }
        // A window too low for the whole form: its fields scroll, and Save stays in view below them.
        let size=v.window.contentView!.frame.size
        v.window.setContentSize(NSSize(width:size.width,height:600))
        let page=try await open()
        try await wait("the lower window") { try await yes(page,"innerHeight<600") }
        let wrong=try await js(page,"""
            (()=>{const body=document.querySelector('.prompt-body'),save=document.querySelector('.settings-form .actions button[type=submit]'),root=document.documentElement;
              return Object.entries({save:save.textContent==='Save options',inView:save.getBoundingClientRect().bottom<=innerHeight,scrolls:body.scrollHeight>body.clientHeight,
                page:root.scrollHeight<=innerHeight+1,series:document.querySelectorAll('.settings-form input[type=color]').length===10,first:document.querySelector('[name=colour0]').value==='#40699c',
                colour:[...document.querySelectorAll('label')].some(l=>l.textContent.includes('Do not use colour in graphs'))}).filter(([,ok])=>!ok).map(([name])=>name)
                .concat([save.textContent,save.getBoundingClientRect().bottom,innerHeight,body.scrollHeight,body.clientHeight,root.scrollHeight,document.querySelector('[name=colour0]').value]).join(' ');})()
            """) as? String ?? ""
        try check(wrong.hasPrefix("Save options "),"Graphics Options shows Windows' choices, scrolls and keeps Save in view [\(wrong)]")
        // What is seen in the middle of each box is its colour, however this macOS draws such a field. A series is a closed section, whose
        // fields have no size on macOS 15: each is opened, as the user does.
        var unseen:[String]=[]
        for series in 0..<10 {
            let field=try await js(page,"""
                (()=>{const f=document.querySelector('[name=colour\(series)]');for(const d of document.querySelectorAll('details'))d.open=d.contains(f);f.scrollIntoView({block:'center'});const r=f.getBoundingClientRect(),s=getComputedStyle(f);
                  return [r.x+r.width/2,r.y+r.height/2,parseInt(f.value.slice(1),16),f.clientWidth-parseFloat(s.paddingLeft)-parseFloat(s.paddingRight),f.clientHeight-parseFloat(s.paddingTop)-parseFloat(s.paddingBottom)];})()
                """) as? [Double] ?? []
            guard field.count==5 else { unseen.append("\(series): no field");continue }
            let image=try await page.web.takeSnapshot(configuration:nil)
            guard let data=image.tiffRepresentation,let picture=NSBitmapImageRep(data:data) else { unseen.append("\(series): no picture");continue }
            let scale=Double(picture.pixelsWide)/Double(page.web.bounds.width)
            let middle=picture.colorAt(x:Int(field[0]*scale),y:Int(field[1]*scale))?.usingColorSpace(.sRGB)
            // One step to a line: Swift 6.1 gave up on the shorter form.
            func part(_ colour:CGFloat?) -> Int { guard let colour else { return -1 };return Int((Double(colour)*255.0).rounded()) }
            let seen:[Int]=[part(middle?.redComponent),part(middle?.greenComponent),part(middle?.blueComponent)]
            let value:Int=Int(field[2])
            let red:Int=(value>>16)&255,green:Int=(value>>8)&255,blue:Int=value&255
            let chosen:[Int]=[red,green,blue]
            let off:Int=max(abs(seen[0]-chosen[0]),max(abs(seen[1]-chosen[1]),abs(seen[2]-chosen[2])))
            // The picture is in the screen's own colours, a little off the page's.
            if field[3]<30 || field[4]<14 || off>45 { unseen.append("\(series): \(chosen) seen as \(seen), room \(field[3]) by \(field[4])") }
        }
        try check(unseen.isEmpty,"each colour is seen in its box \(unseen)")
        try check(try await yes(page,"[...document.querySelectorAll('input,textarea')].every(field=>!field.spellcheck)"),"what is typed in a form is not changed")
        v.window.setContentSize(size)
        try await set(page,"labelFamily","Verdana");try await set(page,"titleFamily","Georgia");try await set(page,"colour0","#c81e64")
        _=try await js(page,"document.querySelector('[name=boxAxes]').click();document.querySelector('.settings-form .actions button[type=submit]').click()")
        try await wait("saved graphics options") { UserDefaults.standard.dictionary(forKey:SavedOptions.graphics) != nil }
        let saved=SavedOptions.read(SavedOptions.graphics)
        try check(saved["labelFont"] as? String=="Verdana;0;15pt" && saved["titleFont"] as? String=="Georgia;1;22pt" && saved["boxAxes"] as? Bool==true && saved["useColour"] as? Bool==true
            && (saved["markers"] as? String)?.hasPrefix("1;200,30,100;1;0;0;6|2;158,65,62;")==true,"the choices are saved in the form that Windows uses \(saved)")
        try await wait("the page after saving") { try await yes(page,"document.body.innerText.includes('Graphics options saved')&&document.body.innerText.includes('including after restarting StatsDirect')") }
        try check(v.status.stringValue=="Graphics options saved · Applied to new charts","the status line says what was saved")
        v.remove(page)
        let again=try await open()
        try check(try await yes(again,"document.querySelector('[name=labelFamily]').value==='Verdana'&&document.querySelector('[name=colour0]').value==='#c81e64'&&document.querySelector('[name=boxAxes]').checked"),"the page opens with the saved choices")
        try await set(again,"labelFamily","Courier New")
        _=try await js(again,"[...document.querySelectorAll('.settings-form .actions button')].find(b=>b.textContent==='Cancel').click()")
        try await wait("the cancelled page") { try await yes(again,"document.body.innerText.includes('Changes cancelled')") }
        try check(NSDictionary(dictionary:SavedOptions.read(SavedOptions.graphics)).isEqual(to:saved),"Cancel saves nothing")
        v.remove(again)
    }
    @MainActor static func run(_ v: Viewer) async throws {
        try await windowPlace(v)
        v.window.setContentSize(NSSize(width:1180,height:850))
        try await unwritableValues(v)
        try await graphicsOptions(v)
        let folder=FileManager.default.temporaryDirectory.appendingPathComponent("sd-parity-"+UUID().uuidString)
        try FileManager.default.createDirectory(at:folder,withIntermediateDirectories:true)
        defer { try? FileManager.default.removeItem(at:folder) }
        let text=folder.appendingPathComponent("Notes.txt")
        try "Text\u{FEFF} report\n<svg onload='bad'> & café\nFirst\tSecond\n12\t34".write(to:text,atomically:true,encoding:.utf16)
        let report=try await v.importReport(text)
        try await wait { try await yes(report,"!!window.StatsDirectReportEditor") }
        let visible=try await js(report,"document.body.innerText") as? String ?? ""
        try check(visible.contains("<svg onload='bad'> & café") && visible.contains("12") && visible.contains("Text\u{FEFF} report"),"UTF-16 plain text report opens as literal editable content")
        try check(try await yes(report,"!document.querySelector('[onload]')"),"text report markup is never interpreted as active HTML")

        let tsv=folder.appendingPathComponent("Sample.tsv")
        try "before\tafter\n312\t300\n242\t201\n340\t232\n388\t312\n296\t220\n254\t256\n391\t328\n402\t330\n290\t231\n".write(to:tsv,atomically:true,encoding:.utf8)
        v.openDocumentURLs([tsv])
        try await wait { v.documents.contains { $0.openedFileURL == tsv && $0.pendingCSV == nil } }
        let grid=v.documents.first { $0.openedFileURL == tsv }!
        try check(try await yes(grid,"statsDirectGrid.csvSnapshot('\\t').text.includes('before\\tafter')"),"File/Open TSV decodes two actual columns and exports tabs")
        // Select All takes the extent of the worksheet the grid last drew, so it is sent again until the opened file's
        // two columns are selected: one sent before the grid has drawn the file selects the empty sheet's extent.
        try await wait {
            if try await yes(grid,"statsDirectGrid.analysisSource().selection.length===2") { return true }
            _=try await js(grid,"statsDirectGrid.editCommand('selectAll','')")
            return false
        }
        let printable=try await v.documentPrintHTML(grid)
        let page=try await DocumentPrintView.load(html:printable,title:grid.title)
        let pdf=try await page.web.pdf(configuration:WKPDFConfiguration())
        let output=PDFDocument(data:pdf)
        try check((output?.pageCount ?? 0)>0 && output?.string?.contains("312") == true && output?.string?.contains("231") == true,"worksheet PDF print snapshot includes first and last selected data, beyond canvas rendering")
        try check(v.validateMenuItem(NSMenuItem(title:"Print",action:#selector(Viewer.printPage),keyEquivalent:"")),"Print is enabled for worksheet documents")

        v.analysisSourceID=grid.id
        let item=NSMenuItem(title:"Paired t",action:nil,keyEquivalent:"");item.representedObject="TPaired"
        v.openAnalysisOperation(item);let paired=v.active!
        try await wait { try await yes(paired,"!!document.querySelector('input[name=paired-agreement]')") }
        try check(try await yes(paired,"""
            (()=>{const input=document.getElementById('analysis-repeat'),row=input.closest('.analysis-repeat'),hint=document.getElementById(input.getAttribute('aria-describedby'));
                return !input.checked&&hint.textContent.includes('new data')&&row.getBoundingClientRect().bottom<document.querySelector('.paired-inputs').getBoundingClientRect().top;})()
            """),"repeat starts off, explains the next run and has room above the analysis form")
        _=try await js(paired,"document.getElementById('analysis-repeat').click();document.querySelector('input[name=paired-agreement]').click();document.querySelector('.paired-inputs button[type=submit]').click()")
        try await wait { report.reportEntries!.count == 2 && paired.analysisJobID != nil && paired.completedJobID == nil }
        try check(paired.repeatAnalysis && report.reportEntries!.last!.body.contains("<svg"),"repeat mode keeps the agreement result in the active report and starts another acquisition")
        try check(report.reportEntries!.last!.body.contains("font-family:'Verdana'") && !report.reportEntries!.last!.body.contains("font-family:'Arial'"),"its chart is drawn with the saved graphics options")
        try check(try await yes(grid,"statsDirectGrid.analysisSource().selection.length===0"),"repeat mode clears the previous worksheet selection")
        try await Task.sleep(nanoseconds:700_000_000)
        try check(report.reportEntries!.count==2,"repeat waits for new input without creating duplicate results")
        try await wait("repeat form ready for a new selection") { try await yes(paired,"!!document.querySelector('.paired-inputs button[type=submit]:not(:disabled)')") }
        v.tabs.selectTabViewItem(grid.item)
        v.window.contentView?.layoutSubtreeIfNeeded()
        _=try await js(grid,"statsDirectGrid.setCellText({col:0,row:1,text:'322'})")
        // A real heading drag selects worksheet columns even if a cell editor
        // held focus. Select All intentionally targets that editor's text.
        _=try await grid.web.callAsyncJavaScript("""
        await new Promise(r=>setTimeout(r,100));
        const b=document.querySelector('canvas').getBoundingClientRect();
        if(b.width<=0||b.height<=0)throw new Error('Worksheet canvas has no laid-out area');
        const y=b.y+18,x=c=>b.x+48+c*178+89;
        const send=(type,c,buttons)=>document.elementFromPoint(x(c),y).dispatchEvent(new MouseEvent(type,{bubbles:true,clientX:x(c),clientY:y,button:0,buttons}));
        send('mousedown',0,1);send('mousemove',1,1);send('mouseup',1,0);return true;
        """,arguments:[:],in:nil,contentWorld:.page)
        try await wait("new worksheet column selection") { try await yes(grid,"statsDirectGrid.analysisSource().selection.length===2") }
        v.tabs.selectTabViewItem(paired.item)
        // The empty chooser already contains a .selection element. Wait for
        // the asynchronous worksheet refresh to render the new column names
        // before clicking Run; existence alone can submit the old empty input.
        try await wait("repeat form reflects the new selection") {
            try await yes(paired,"document.querySelector('.paired-inputs .selection')?.textContent.includes('before → after') && !!document.querySelector('.paired-inputs button[type=submit]:not(:disabled)')")
        }
        _=try await js(paired,"document.querySelector('.paired-inputs button[type=submit]').click()")
        try await wait("second repeat result") { report.reportEntries!.count==3 && paired.analysisJobID != nil && paired.completedJobID == nil }
        try check(report.reportEntries![1].body.contains("56.111111") && report.reportEntries!.last!.body.contains("57.222222"),"second batch run reads the newly selected edited data")
        // The form draws its Cancel after the native side knows that the repeat waits for new input: wait for the button.
        try await wait("the repeat form offers Cancel while it waits for new input") { try await yes(paired,"!!document.querySelector('.cancel button')") }
        _=try await js(paired,"document.querySelector('.cancel button').click()")
        try await wait { paired.analysisJobID == nil }
        try check(paired.analysisCancelled && report.reportEntries!.count==3,"cancelling the repeat ends the loop and retains the first report")

        let script=v.makeRScript(script:"Console.WriteLine(Math.Sqrt(81));",title:"C# check",language:"CSharp")
        scriptState(v,script,"C#: created")
        script.rPane!.runScript()
        scriptState(v,script,"C#: Run returned")
        try await wait("C# completion") { !script.rPane!.isRunning }
        scriptState(v,script,"C#: completed")
        try check(script.rPane!.console.string.contains("9") && script.rPane!.state.stringValue=="Script complete","native C# script Run produces visible console output")
        scriptState(v,script,"VB: before setLanguage")
        script.rPane!.setLanguage("VB")
        scriptState(v,script,"VB: after setLanguage")
        try check(script.rPane!.language=="VB","idle script changes to VB before execution")
        script.rPane!.editor.string="Console.WriteLine(6 * 7)"
        scriptState(v,script,"VB: after replacing source, before Run")
        script.rPane!.runScript()
        scriptState(v,script,"VB: Run returned")
        try await wait("VB completion") { !script.rPane!.isRunning }
        scriptState(v,script,"VB: completed")
        try check(script.rPane!.console.string.contains("42") && script.rPane!.scriptFileName.hasSuffix(".vb"),"native language switch executes VB and changes the save extension")
        try check(script.rPane!.openInR()==nil,"Open in R cannot accidentally execute a C# or VB script")
        let scriptHTML=try await v.documentPrintHTML(script)
        try check(scriptHTML.contains("Console.WriteLine(6 * 7)"),"script printing uses current edited source")
        let file=folder.appendingPathComponent("saved.cs");try "Console.WriteLine(123);".write(to:file,atomically:true,encoding:.utf8)
        v.openDocumentURLs([file]);let opened=v.active!
        try check(opened.rPane?.language=="CSharp" && opened.rPane?.isRunning==false && opened.rPane?.console.string.isEmpty==true,"opening a C# file chooses its language and does not execute it")

        for (doc,language) in [(opened,"CSharp"),(script,"VB")] {
            let context=ScriptAIContext(viewer:v,script:doc,workbook:nil,active:{true})
            let overview=try await context.overview()
            let metadata=(overview["documents"] as! [[String:Any]])[0]
            let snapshot=try await context.call("statsdirect_read_document",["documentId":doc.id])
            try check(metadata["language"] as? String==language && snapshot["language"] as? String==language && context.rSource.isEmpty,"AI context names \(language) correctly and excludes it from R replay")
        }

        let xls=folder.appendingPathComponent("export.xls")
        v.status.stringValue="Another save in the same folder has not finished, so nothing was replaced. Try again in a moment."
        v.exportLegacyExcel(grid,to:xls)
        try await wait { !grid.fileBusy }
        try check(v.status.stringValue=="Exported export.xls","an Excel 97-2003 data copy that succeeds replaces the reason an earlier save failed in the window's status line")
        try check(FileManager.default.fileExists(atPath:xls.path) && grid.openedFileURL==tsv,"native legacy Excel export writes a separate data copy and preserves source identity")
    }
}
