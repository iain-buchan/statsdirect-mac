import Cocoa
import WebKit
import PDFKit

@MainActor
private final class WorksheetMenuProbe: NSObject {
    var menu: NSMenu?
    private var tracking: NSMenu?
    @objc func opened(_ notification: Notification) {
        guard let menu = notification.object as? NSMenu, menu.title == "Worksheet" else { return }
        tracking = menu
        DispatchQueue.main.async { menu.cancelTracking() }
    }
    @objc func closed(_ notification: Notification) {
        guard let ended = notification.object as? NSMenu, ended === tracking else { return }
        menu = ended; tracking = nil
    }
}

@main struct AnalysisWorkflowTests {
    @MainActor static func check(_ ok: Bool, _ text: String) throws {
        guard ok else { throw NSError(domain: "AnalysisWorkflow", code: 1, userInfo: [NSLocalizedDescriptionKey: text]) }
        print("PASS: " + text); fflush(stdout)
    }
    @MainActor static func wait(file: StaticString = #fileID, line: UInt = #line, _ condition: () async throws -> Bool) async throws {
        let end = Date().addingTimeInterval(30)
        while Date() < end { if try await condition() { return }; try await Task.sleep(nanoseconds: 100_000_000) }
        throw NSError(domain: "AnalysisWorkflow", code: 2, userInfo: [NSLocalizedDescriptionKey: "Timed out at \(file):\(line) waiting for the analysis workflow"])
    }
    @MainActor static func js(_ doc: Document, _ script: String) async throws -> Any? { try await doc.web.evaluateJavaScript(script) }
    @MainActor static func yes(_ doc: Document, _ script: String) async throws -> Bool { try await js(doc, script) as? Bool == true }
    /// The worksheet page builds `window.statsDirectGrid` afresh after every redraw, so a function swapped on that object is lost
    /// when a redraw lands between the swap and the app's next call. Hosted run 50771471819 lost the hold in
    /// worksheet-ux-driver.swift in that way: the save it was to hold completed and closed the worksheet, and the wait for the
    /// hold timed out. This applies the swap to the object in use and to every object the page builds after it. `replacement`
    /// is a JavaScript expression for a function that takes the page's own function and returns the one to use in its place.
    @MainActor static func swapGridFunction(_ doc: Document, _ name: String, _ replacement: String) async throws {
        _ = try await js(doc, """
        (()=>{
          const make=\(replacement);
          let live=window.statsDirectGrid;
          const swap=api=>{ if(api) api.\(name)=make(api.\(name)); return api; };
          Object.defineProperty(window,'statsDirectGrid',{configurable:true,get:()=>live,set:api=>{live=swap(api);}});
          swap(live);
        })();true
        """)
    }
    @MainActor static func item(_ menu: NSMenu, _ operation: String) -> NSMenuItem? {
        for item in menu.items {
            if item.representedObject as? String == operation { return item }
            if let sub = item.submenu, let found = self.item(sub, operation) { return found }
        }
        return nil
    }
    @MainActor static func main() {
        let app = NSApplication.shared; app.setActivationPolicy(.regular)
        UserDefaults.standard.set(false, forKey: "automaticUpdateChecks")
        UserDefaults.standard.set(["use-default-ci":true, "default-ci":"95", "selectGroupsByIdentifier":false], forKey: "analysisDefaults")
        let viewer = Viewer(); app.delegate = viewer
        DispatchQueue.main.asyncAfter(deadline: .now()+0.5) {
            Task { @MainActor in
                do {
                    if CommandLine.arguments.contains("--worksheet-commands-only") { try await worksheetCommands(viewer) }
                    else if CommandLine.arguments.contains("--worksheet-context-only") { try await worksheetContext(viewer) }
                    else if CommandLine.arguments.contains("--worksheet-save-only") { try await worksheetEditSafety(viewer) }
                    else if CommandLine.arguments.contains("--worksheet-picker-only") { try await worksheetRangePicking(viewer) }
                    else if CommandLine.arguments.contains("--worksheet-ux-only") {
                        try await worksheetContext(viewer); try await worksheetEditSafety(viewer); try await worksheetRangePicking(viewer)
                    }
                    else if CommandLine.arguments.contains("--worksheet-select-all-only") { try await worksheetSelectAll(viewer) }
                    else if CommandLine.arguments.contains("--worksheet-repeat-only") { try await worksheetRepeat(viewer) }
                    else if CommandLine.arguments.contains("--worksheet-writeback-only") { try await worksheetWriteback(viewer); try await worksheetApplyFunction(viewer) }
                    else if CommandLine.arguments.contains("--worksheet-transform-only") { try await worksheetApplyFunction(viewer) }
                    else if CommandLine.arguments.contains("--trend-scores-only") { try await chiSquareTrendScores(viewer) }
                    else if CommandLine.arguments.contains("--worksheet-formulas-only") { try await worksheetFormulas(viewer) }
                    else {
                        try await run(viewer)
                        try await chiSquareTrendScores(viewer)
                        try await worksheetCommands(viewer)
                        try await worksheetContext(viewer)
                        try await worksheetEditSafety(viewer)
                        try await worksheetRangePicking(viewer)
                        try await worksheetSelectAll(viewer)
                        try await worksheetRepeat(viewer)
                        try await worksheetWriteback(viewer)
                        try await worksheetApplyFunction(viewer)
                        try await worksheetFormulas(viewer)
                    }
                    print("PASS: selection and combined analysis workflows"); fflush(stdout)
                }
                catch {
                    for grid in viewer.documents where grid.kind == "grid" {
                        print("GRID:", (try? await js(grid,"JSON.stringify({source:window.statsDirectGrid?.analysisSource(),gesture:window.analysisGesture,focus:document.hasFocus(),visibility:document.visibilityState})")) as Any)
                    }
                    if let doc=viewer.active {
                        print("SOURCE SNAPSHOT:",doc.operationSourceSnapshot as Any)
                        print("STATE:", (try? await js(doc,"JSON.stringify({state:window.formState,html:document.body.innerText})")) as Any)
                    }
                    print("FAIL: \(error)"); fflush(stdout); exit(1)
                }
                viewer.closeApproved = true; app.terminate(nil)
            }
        }
        // Only for a program that hangs: every wait has its own limit of 30 s. On GitHub's Macs the checks of 1.3.0 already took 164 s.
        DispatchQueue.global().asyncAfter(deadline: .now()+480) { print("FAIL: analysis workflows timed out"); fflush(stdout); exit(1) }
        app.run()
    }
    @MainActor static func worksheetContext(_ viewer: Viewer) async throws {
        viewer.window.setContentSize(NSSize(width: 1180, height: 850))
        viewer.openExampleWorkbook()
        try await wait {
            guard let grid = viewer.active, grid.kind == "grid", grid.pendingWorkbook == nil else { return false }
            return try await yes(grid, "window.statsDirectGrid?.tutorInfo().sheets.some(s=>s.name==='Parametric')===true")
        }
        let grid = viewer.active!
        let clipboard = NSPasteboard.withUniqueName()
        let originalClipboard = viewer.worksheetPasteboard
        viewer.worksheetPasteboard = clipboard
        defer { viewer.worksheetPasteboard = originalClipboard; clipboard.releaseGlobally() }
        viewer.window.makeKeyAndOrderFront(nil)
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        // The page reports the loaded workbook's sheets before React has drawn their tabs (as in the follow-on driver):
        // wait for the first tab, then click it.
        try await wait { try await yes(grid, "!!document.querySelector('[role=tablist] [role=tab]')") }
        _ = try await js(grid, "document.querySelector('[role=tablist] [role=tab]').click();true")
        try await wait { try await yes(grid,"!!document.querySelector('.canvas canvas')") }
        let probe = WorksheetMenuProbe()
        let center = NotificationCenter.default
        center.addObserver(probe, selector: #selector(WorksheetMenuProbe.opened(_:)), name: NSMenu.didBeginTrackingNotification, object: nil)
        center.addObserver(probe, selector: #selector(WorksheetMenuProbe.closed(_:)), name: NSMenu.didEndTrackingNotification, object: nil)
        defer { center.removeObserver(probe) }

        func selectForMenu(_ selection: [String: Any]) async throws {
            _ = try await grid.web.callAsyncJavaScript("""
            statsDirectGrid.selectCells(selection);
            let timer;
            try {
                await Promise.race([
                    new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))),
                    new Promise((_, reject) => {
                        timer = setTimeout(() => reject(new Error('Worksheet selection did not render before the context menu')), 3000);
                    })
                ]);
            } finally {
                clearTimeout(timer);
            }
            return true;
            """, arguments: ["selection": selection], in: nil, contentWorld: .page)
        }

        func rightClick(selectImmediately selection: [String: Any]? = nil, x: Int = 48 + 75, y: Int = 36 + 14) async throws {
            probe.menu = nil
            _ = try await grid.web.callAsyncJavaScript("""
            const canvas = document.querySelector('.canvas canvas');
            const box = canvas.getBoundingClientRect();
            const clientX = box.left + x, clientY = box.top + y;
            const target = document.elementFromPoint(clientX, clientY);
            if (!target) throw new Error('Worksheet cell is outside the view');
            if (selection) statsDirectGrid.selectCells(selection);
            target.dispatchEvent(new MouseEvent('contextmenu', {bubbles:true,cancelable:true,button:2,clientX,clientY}));
            return true;
            """, arguments: ["selection": selection.map { $0 as Any } ?? NSNull(), "x": x, "y": y], in: nil, contentWorld: .page)
            try await wait { probe.menu != nil }
        }
        try await rightClick(y: 18)
        _ = try checkWorksheetMenu(probe.menu)
        try check(try await yes(grid,"statsDirectGrid.worksheetAISelection().columns.join(',')==='0'"), "a secondary click on the column heading targets the entire column")
        try await rightClick(x: 20, y: 36 + 29 + 14)
        _ = try checkWorksheetMenu(probe.menu)
        try check(try await yes(grid,"(()=>{const s=statsDirectGrid.worksheetAISelection();return s.rowCount===1 && s.firstRow===1 && !s.range;})()"), "a secondary click on row number 2 targets just that row")
        let twoByTwo = ["x": 0, "y": 0, "width": 2, "height": 2]
        let hasTwoByTwo = """
        (() => {
            const {selection, range} = statsDirectGrid.analysisSource();
            return selection.join(',') === '0,1' && range?.first === 1 && range?.last === 2;
        })()
        """
        // Glide still sees C5 when the context event and selectCells run in the same task.
        try await selectForMenu(["x": 2, "y": 4, "width": 1, "height": 1])
        try check(try await yes(grid, "document.querySelector('.formula label')?.textContent === 'C5'"),
                  "the previous worksheet selection rendered before the context-menu race")
        try await rightClick(selectImmediately: twoByTwo)
        let menu = try checkWorksheetMenu(probe.menu)
        try check(try await yes(grid, hasTwoByTwo), "right-click preserves a selection that Glide has not rendered yet")
        let token = (menu.items.first?.representedObject as? [String: String])?["token"]
        try check(token != nil,"worksheet clipboard menu acts on the right-click selection")
        let originalSheets = try await js(grid,"JSON.stringify(statsDirectGrid.tutorInfo().sheets.map(s=>s.name))") as? String
        func perform(_ title: String, from menu: NSMenu) throws {
            guard let item = menu.item(withTitle: title), item.isEnabled, let action = item.action,
                  NSApp.sendAction(action, to:item.target, from:item) else {
                throw NSError(domain:"WorksheetMenu",code:1,userInfo:[NSLocalizedDescriptionKey:"Could not invoke "+title])
            }
        }
        let expectedCopy = try await js(grid, "statsDirectGrid.copyText()") as! String
        try perform("Copy", from:menu)
        try await wait { clipboard.string(forType:.string) == expectedCopy }
        try check(expectedCopy.contains("\t") && expectedCopy.contains("\n"), "the native Copy command puts the entire two-by-two selection on a private pasteboard")
        probe.menu = nil
        viewer.window.makeFirstResponder(grid.web)
        _ = try await js(grid, "document.querySelector('.canvas canvas').focus();true")
        let handled = try await yes(grid, "!document.querySelector('.canvas canvas').dispatchEvent(new KeyboardEvent('keydown',{key:'F10',shiftKey:true,bubbles:true,cancelable:true}))")
        try check(handled,"the focused worksheet handles Shift-F10")
        try await wait { probe.menu != nil }
        let keyboardMenu = try checkWorksheetMenu(probe.menu)
        try await selectForMenu(["x":2,"y":4,"width":1,"height":1])
        try perform("Clear Contents", from:keyboardMenu)
        try await wait { try await yes(grid, "document.querySelector('footer [role=status]').textContent.includes('selection changed')") }
        try await selectForMenu(twoByTwo)
        try check(try await js(grid,"statsDirectGrid.copyText()") as? String == expectedCopy, "an expired keyboard menu explains the changed selection and leaves the original cells intact")

        // Route a native mouse event to this test window only. The recorded DOM event must be trusted.
        func nativeClick(down: NSEvent.EventType, up: NSEvent.EventType, flags: NSEvent.ModifierFlags = []) async throws -> NSMenu {
            probe.menu = nil
            let point = try await js(grid,"window.trustedWorksheetMenu=false; document.addEventListener('contextmenu',e=>{window.trustedWorksheetMenu=e.isTrusted},{once:true,capture:true}); (()=>{const r=document.querySelector('.canvas canvas').getBoundingClientRect();return [r.left+123,r.top+50]})()") as! [Double]
            let web = grid.web
            let location = web.convert(NSPoint(x:point[0],y:web.isFlipped ? point[1] : web.bounds.height-point[1]),to:nil)
            for type in [down,up] {
                guard let event = NSEvent.mouseEvent(with:type, location:location, modifierFlags:flags, timestamp:ProcessInfo.processInfo.systemUptime,
                                                     windowNumber:viewer.window.windowNumber, context:nil, eventNumber:0, clickCount:1,
                                                     pressure:type == down ? 1 : 0) else {
                    throw NSError(domain:"WorksheetMenu",code:2,userInfo:[NSLocalizedDescriptionKey:"Could not create a native mouse event"])
                }
                viewer.window.sendEvent(event)
            }
            try await wait { probe.menu != nil }
            return try checkWorksheetMenu(probe.menu)
        }
        let nativeMenu = try await nativeClick(down:.rightMouseDown,up:.rightMouseUp)
        try check(try await yes(grid,"window.trustedWorksheetMenu && "+hasTwoByTwo), "an AppKit secondary click opens the editing menu and preserves the highlighted cells")
        try perform("Cut", from:nativeMenu)
        try await wait { try await js(grid,"statsDirectGrid.copyText()") as? String == "\t\n\t" }
        try check(clipboard.string(forType:.string)==expectedCopy, "native Cut copies every cell before clearing the selection")
        _ = try await js(grid,"statsDirectGrid.undo();true")
        try await wait { try await js(grid,"statsDirectGrid.copyText()") as? String == expectedCopy }
        // Reliability audit A8 (19 Dec 2026): Edit → Copy puts a field holding a quote in quotes and ends an empty last row, so that
        // Edit → Paste of the copy clears that row instead of leaving what was there. (A draft's Copy threw: Codex's probe.)
        guard let editMenu = NSApp.mainMenu, let copyItem = item(editMenu, "copy"), let pasteItem = item(editMenu, "paste") else {
            throw NSError(domain: "AnalysisWorkflow", code: 1, userInfo: [NSLocalizedDescriptionKey: "Edit → Copy or Paste missing"])
        }
        func values(_ column: Int) async throws -> String {
            try await js(grid, "statsDirectGrid.columnValues({columns:[\(column)],first:1,last:2}).columns[0].values.join('|')") as? String ?? "?"
        }
        _ = clipboard.clearContents(); _ = clipboard.setString("Group \"A\"\n\n", forType: .string)
        try await selectForMenu(["x": 0, "y": 0, "width": 1, "height": 2])
        viewer.editCommand(pasteItem)
        try await wait { try await values(0) == "Group \"A\"|" }
        try await selectForMenu(["x": 0, "y": 0, "width": 1, "height": 2])
        _ = clipboard.clearContents()
        viewer.editCommand(copyItem)
        try await wait { clipboard.string(forType: .string) == "\"Group \"\"A\"\"\"\n\n" }
        let before = try await values(1)
        try check(!before.hasSuffix("|"), "the paste target's second row holds a value before the paste")
        try await selectForMenu(["x": 1, "y": 0, "width": 1, "height": 2])
        viewer.editCommand(pasteItem)
        try await wait { try await values(1) == "Group \"A\"|" }
        try check(true, "Edit → Copy quotes a field holding a quote and ends an empty last row; Edit → Paste of it reads the quote back and clears that row (audit A8)")
        _ = try await js(grid, "statsDirectGrid.undo();statsDirectGrid.undo();true")
        try await selectForMenu(twoByTwo)
        try await wait { try await js(grid,"statsDirectGrid.copyText()") as? String == expectedCopy }
        _ = clipboard.setString("context reload canary",forType:.string)
        let controlMenu = try await nativeClick(down:.leftMouseDown,up:.leftMouseUp,flags:.control)
        try check(try await yes(grid,"window.trustedWorksheetMenu && "+hasTwoByTwo), "Control-click opens the native editing menu on the highlighted cells")
        try perform("Paste",from:controlMenu)
        try await wait { try await yes(grid,"statsDirectGrid.columnValues({columns:[0],first:1,last:1}).columns[0].values[0]==='context reload canary'") }
        _ = try await nativeClick(down:.leftMouseDown,up:.leftMouseUp,flags:.control)
        try check(try await yes(grid,"window.trustedWorksheetMenu && !document.querySelector('#portal textarea, #portal input') && "+hasTwoByTwo),
                  "repeated Control-click reopens the worksheet menu and keeps the cell editor closed")
        _ = try await js(grid,"window.worksheetReloadProbe=true")
        try check(try await yes(grid,"statsDirectGrid.columnValues({columns:[0],first:1,last:1}).columns[0].values[0]==='context reload canary'"),"worksheet Paste changes the selected Example workbook cell before reload")
        grid.web.reload()
        try await Task.sleep(nanoseconds: 500_000_000)
        let afterSheets = try await js(grid,"JSON.stringify(statsDirectGrid.tutorInfo().sheets.map(s=>s.name))") as? String
        try check(afterSheets == originalSheets && originalSheets != nil,"worksheet reload retains the Example workbook sheets")
        try check(try await yes(grid,"window.worksheetReloadProbe===true&&statsDirectGrid.columnValues({columns:[0],first:1,last:1}).columns[0].values[0]==='context reload canary'"),"worksheet reload preserves the web view and the unsaved edit")
        _ = try await js(grid,"location.assign('about:blank');setTimeout(()=>{window.afterWorksheetNavigation=true},150);true")
        try await wait { try await yes(grid,"window.afterWorksheetNavigation===true && window.worksheetReloadProbe===true") }
        try check(try await yes(grid,"statsDirectGrid.columnValues({columns:[0],first:1,last:1}).columns[0].values[0]==='context reload canary'"),
                  "main-frame navigation also preserves unsaved cells")

        try await selectForMenu(["x": 0, "y": 0, "width": 1, "height": 1,
                                 "stack": [["x": 1, "y": 2, "width": 1, "height": 1]]])
        try await rightClick()
        let compound = try checkWorksheetMenu(probe.menu)
        try check(["Cut","Copy","Paste","Clear Contents","Paste Special…"].allSatisfy { compound.item(withTitle:$0)?.isEnabled == false }
            && compound.item(withTitle: "Select All")?.isEnabled == true,
            "compound selections keep both ranges and disable worksheet clipboard and clear actions")

        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: directory) }
        let target = directory.appendingPathComponent("Existing.xlsx")
        let saved = Data("test output must be preserved".utf8)
        try saved.write(to: target)
        viewer.openAnalysisOperation("TPaired",label:"Paired Student t test",sourceID:grid.id)
        let waitingForm = viewer.active!
        defer { viewer.remove(waitingForm) }
        try await wait { waitingForm.operationSnapshotSourceID == grid.id && waitingForm.operationSourceSnapshot != nil }
        viewer.tabs.selectTabViewItem(grid.item)
        try await swapGridFunction(grid,"excelSnapshot","()=>()=>new Promise(resolve=>{window.finishInterruptedExport=resolve})")
        viewer.saveExcel(grid,to:target)
        try await wait { try await yes(grid,"typeof window.finishInterruptedExport==='function'") }
        // WebKit owns this PID and provides it directly on its test window. Never select a process by name.
        let selector = NSSelectorFromString("_webProcessIdentifier")
        if grid.web.responds(to: selector), let pid = grid.web.value(forKey:"_webProcessIdentifier") as? NSNumber, pid.int32Value > 1 {
            try check(kill(pid.int32Value,SIGKILL)==0, "terminated this test worksheet's WebKit renderer using its own PID")
            try await wait { grid.gridUnavailable }
        } else {
            print("SKIP: WebKit did not expose its renderer PID; exercising the termination delegate")
            viewer.webViewWebContentProcessDidTerminate(grid.web)
            _ = try await js(grid,"window.finishInterruptedExport({});true")
        }
        try check(grid.gridUnavailable && grid.item.view !== grid.web, "terminated worksheet shows an unavailable notice instead of an empty grid")
        try await wait { !grid.fileBusy }
        try await wait { viewer.window.attachedSheet == nil }
        try check((try? Data(contentsOf: target)) == saved, "a save already in progress leaves the previous file intact when the renderer stops")
        let staged = directory.appendingPathComponent("Interrupted.sdcol")
        try Data([1,2,3]).write(to:staged)
        let id = SnapshotStore.shared.register(staged)
        try check(viewer.discardUnavailableWorksheetSave(grid,snapshot:["id":id]) && SnapshotStore.shared.file(for:id) == nil && !FileManager.default.fileExists(atPath:staged.path),
                  "a snapshot that arrives after termination is released without writing the destination")
        // Reliability audit C4: an upload the page stops while its body is being written leaves no file; one not stopped is kept.
        let snapshots = { Set((try? FileManager.default.contentsOfDirectory(atPath: SnapshotStore.shared.directory.path)) ?? []) }
        let beforeUploads = snapshots()
        let stopped = StandInSnapshotUpload(body: Data(repeating: 7, count: 4_000_000))
        SnapshotStore.shared.webView(waitingForm.web, start: stopped); SnapshotStore.shared.webView(waitingForm.web, stop: stopped)
        let kept = StandInSnapshotUpload(body: Data(repeating: 8, count: 1_000))
        SnapshotStore.shared.webView(waitingForm.web, start: kept)
        try await wait { kept.events.contains("finish") }
        try await Task.sleep(nanoseconds: 500_000_000)
        let keptID = (try? JSONSerialization.jsonObject(with: kept.data) as? [String: Any])?["id"] as? String
        let keptFile = keptID.flatMap { SnapshotStore.shared.file(for: $0) }
        try check(stopped.events.isEmpty && keptFile != nil && snapshots().subtracting(beforeUploads) == [keptFile!.lastPathComponent],
                  "reliability audit C4: an upload the page stops while it is written leaves no snapshot file, and one not stopped is stored")
        SnapshotStore.shared.forget(keptID!)
        try await wait { try await yes(waitingForm,"document.body.innerText.includes('The source worksheet stopped')") }
        try check(waitingForm.operationSourceSnapshot == nil,"an analysis waiting for the stopped worksheet invalidates its input and tells the user")
        // The engine may deliver progress after the worksheet's termination notification.
        viewer.operationScript(waitingForm, "update", ["state": "running", "progress": "Checking the analysis inputs"])
        try await wait { try await yes(waitingForm, "document.querySelector('main[data-operation-state=running] section h2')?.textContent === 'Checking the analysis inputs'") }
        try check(try await yes(waitingForm, "Array.from(document.querySelectorAll('[role=alert]')).some(p=>p.textContent.includes('The source worksheet stopped'))"),
                  "an engine update after worksheet termination preserves the warning about lost input")
        viewer.saveExcel(grid, to: target)
        try check(!grid.fileBusy && (try? Data(contentsOf: target)) == saved, "Save cannot overwrite an existing file after a worksheet termination")
        let recover = grid.item.view?.subviews.compactMap { $0 as? NSButton }.first { $0.title == "Reopen Saved Workbook" }
        try check(recover != nil, "the stopped worksheet offers its saved workbook in place")
        recover?.performClick(nil)
        try await wait {
            guard let reopened = viewer.active, reopened !== grid, reopened.kind == "grid", reopened.pendingWorkbook == nil else { return false }
            return try await yes(reopened, "window.statsDirectGrid?.tutorInfo().sheets.some(s=>s.name==='Parametric')===true")
        }
        guard let reopened = viewer.active else { try check(false, "reopened the saved workbook"); return }
        try check(!reopened.gridUnavailable && reopened.distributedExampleSheetNames == nil, "reopening loads the original sheets without granting worksheet sharing")
        waitingForm.operationSourceID = reopened.id
        viewer.refreshOperationSource(waitingForm)
        try await wait {
            guard waitingForm.operationSourceSnapshot != nil, waitingForm.operationSnapshotSourceID == reopened.id else { return false }
            return try await yes(waitingForm, "!document.body.innerText.includes('The source worksheet stopped')")
        }
        try check(true, "refreshing the analysis from the reopened workbook clears the source warning")
        let formulas = viewer.newDocument(kind:"grid",title:"Formula clipboard",url:viewer.root.appendingPathComponent("Grid/index.html"))
        defer { viewer.remove(formulas) }
        try await wait { try await yes(formulas,"!!window.statsDirectGrid") }
        _ = try await js(formulas,"statsDirectGrid.applyWorkbook({name:'Formula',formulaCount:1,sheets:[{name:'Data',headerRow:false,rows:100,columns:3,cells:[{col:0,row:0,kind:'number',text:'2',formula:'1+1'}]}]});true")
        try await wait { try await yes(formulas,"statsDirectGrid.analysisSource().name==='Formula / Data'") }
        func keyboardMenuAt(_ col: Int) async throws -> NSMenu {
            probe.menu=nil
            _ = try await js(formulas,"statsDirectGrid.selectCells({x:\(col),y:0,width:1,height:1});true")
            try await wait { try await yes(formulas,"document.querySelector('.formula label').textContent==='" + (col == 0 ? "A1" : "B1") + "'") }
            _ = try await js(formulas,"document.querySelector('.canvas canvas').dispatchEvent(new KeyboardEvent('keydown',{key:'ContextMenu',bubbles:true,cancelable:true}));true")
            try await wait { probe.menu != nil }
            return try checkWorksheetMenu(probe.menu)
        }
        let locked = try await keyboardMenuAt(0)
        try check(locked.item(withTitle:"Copy")?.isEnabled == true && ["Cut","Paste","Clear Contents"].allSatisfy { locked.item(withTitle:$0)?.isEnabled == false },
                  "a formula cell can be copied, with actions that change it disabled")
        clipboard.clearContents()
        _ = clipboard.setData(Data([1]),forType:.png)
        let imageOnly = try await keyboardMenuAt(1)
        try check(imageOnly.item(withTitle:"Paste")?.isEnabled == false, "the worksheet menu disables Paste for an image-only clipboard")
        // WebKit can return a read error just before notifying its delegate of a
        // renderer exit. Exercise that order for the legacy XLS exporter too.
        let legacy = directory.appendingPathComponent("Existing.xls")
        try saved.write(to: legacy)
        try await swapGridFunction(formulas,"excelSnapshot","()=>async()=>{throw new Error('interrupted test read')}")
        viewer.exportLegacyExcel(formulas, to: legacy)
        try await wait { formulas.gridReadErrorPanel?.sheetParent === viewer.window && !formulas.fileBusy }
        viewer.webViewWebContentProcessDidTerminate(formulas.web)
        try await wait { viewer.window.attachedSheet == nil && formulas.gridUnavailable }
        try check(try Data(contentsOf:legacy) == saved, "an interrupted legacy Excel export keeps the previous file and leaves recovery available")
    }

    @MainActor static func checkWorksheetMenu(_ menu: NSMenu?) throws -> NSMenu {
        try check(menu?.items.filter { !$0.isSeparatorItem }.map { $0.title } == ["Cut", "Copy", "Paste", "Clear Contents", "Select All",
            "Insert", "Delete", "Fill", "Paste Special…", "Row", "Column", "Freeze Panes", "AutoFilter",
            "Sort…", "Go To Cell…", "Replace…", "Format Cells…", "Default Font…", "Comment",
            "Rename Sheet…", "Lock Sheet", "Sheet Settings…", "Summary…", "Export to R (clipboard)", "Page Setup…", "Print Preview"],"the actual worksheet context menu offers editing actions and no Reload")
        for axis in ["Row", "Column"] {
            try check(menu?.item(withTitle: axis)?.submenu?.items.map { $0.title } == (axis == "Column" ? ["Hide", "Unhide", "Auto-fit Width"] : ["Hide", "Unhide"]),"worksheet visibility commands for " + axis)
        }
        return menu!
    }

    @MainActor static func worksheetRepeat(_ viewer: Viewer) async throws {
        let grid = viewer.newDocument(kind: "grid", title: "Repeat fixture", url: viewer.root.appendingPathComponent("Grid/index.html"))
        defer { viewer.remove(grid) }
        try await wait { try await yes(grid, "!!window.statsDirectGrid") }
        _ = try await grid.web.callAsyncJavaScript("""
        await statsDirectGrid.loadWorkbook({name:'Repeat fixture',sheets:[{name:'Data',rows:100,columns:3,headerRow:true,cells:[
          {col:0,row:0,text:'Before',kind:'text'},{col:1,row:0,text:'After',kind:'text'},
          ...[10,14,19,24].map((n,i)=>({col:0,row:i+1,text:String(n),kind:'number'})),
          ...[9,'invalid',7,10,13,15].map((n,i)=>({col:1,row:i+7,text:String(n),kind:typeof n==='number'?'number':'text'}))
        ]}]});
        return true;
        """, arguments: [:], in: nil, contentWorld: .page)
        try await wait { try await yes(grid, "statsDirectGrid.analysisSource().name==='Repeat fixture / Data'") }
        func select(_ first: [String: Int], then second: [String: Int]) async throws {
            _ = try await grid.web.callAsyncJavaScript("""
            statsDirectGrid.selectCells({...second, stack: [first]});
            return true;
            """, arguments: ["first": first, "second": second], in: nil, contentWorld: .page)
        }
        let before = ["x": 0, "y": 1, "width": 1, "height": 4]
        let after = ["x": 1, "y": 9, "width": 1, "height": 4]
        try await select(before, then: ["x": 1, "y": 7, "width": 1, "height": 4])
        let report = viewer.makeReport()
        defer { viewer.remove(report) }
        viewer.openAnalysisOperation("TPaired", label: "Paired Student t test", sourceID: grid.id)
        guard let form = viewer.active, form.kind == "operation" else {
            try check(false, "the repeat fixture opens the paired t form"); return
        }
        defer { viewer.remove(form) }

        func ranges(_ expected: [String]) async throws -> Bool {
            try await form.web.callAsyncJavaScript("""
            return [...document.querySelectorAll('.worksheet-slice legend')].map(item => item.textContent.trim()).join('|') === expected.join('|')
                && !document.body.innerText.includes('Reading these rows…');
            """, arguments: ["expected": expected], in: nil, contentWorld: .page) as? Bool == true
        }
        func run() async throws {
            let button = "document.querySelector('.paired-inputs button[type=submit]:not(:disabled)')"
            try await wait { try await yes(form, "!!" + button) }
            _ = try await js(form, button + ".click();true")
        }
        func pointers(_ entry: ReportEntry) throws -> [[Int]] {
            guard let record = entry.record,
                  let object = try JSONSerialization.jsonObject(with: Data(record.utf8)) as? [String: Any],
                  let inputs = object["inputs"] as? [[String: Any]],
                  let columns = inputs.first(where: { $0["name"] as? String == "data" })?["columns"] as? [[String: Any]] else { return [] }
            return columns.compactMap { pointer in
                guard let column = pointer["column"] as? Int, let rows = pointer["rows"] as? [Int] else { return nil }
                return [column] + rows
            }
        }

        try await wait { try await ranges(["1. A2:A5", "2. B8:B11"]) }
        let originalJob = form.analysisJobID
        _ = try await js(form, "document.querySelector('button[aria-label=\"Move range 2 up\"]').click();true")
        try await wait { try await ranges(["1. B8:B11", "2. A2:A5"]) }
        try await run()
        try await wait { try await yes(form, "document.querySelector('.paired-inputs [role=alert]')?.textContent.includes('is not numeric') === true") }
        try await wait { try await ranges(["1. B8:B11", "2. A2:A5"]) }
        try check(form.analysisJobID == originalJob && report.reportEntries?.isEmpty != false,
                  "a refused numeric slice restores the chosen bounds and order in the same run")

        _ = try await js(form, """
        const inputs = document.querySelectorAll('.worksheet-slice:first-of-type input[type=number]');
        const set = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
        for (const [field, value] of [[inputs[1], '13'], [inputs[0], '10']]) {
          set.call(field, value); field.dispatchEvent(new Event('input', {bubbles:true}));
        }
        document.querySelector('#analysis-repeat').click();true
        """)
        try await wait { try await ranges(["1. B10:B13", "2. A2:A5"]) }
        try await wait { form.repeatAnalysis }
        try await run()
        try await wait {
            guard let job = form.analysisJobID, job != originalJob, report.reportEntries?.count == 1 else { return false }
            return try await yes(form, "!!document.querySelector('.paired-inputs') && !document.querySelector('.worksheet-slice')")
        }
        try check(try pointers(report.reportEntries![0]) == [[2,10,13], [1,2,5]],
                  "the corrected first result records both worksheet slices in the restored order")
        try check(try await yes(grid, "(()=>{const s=statsDirectGrid.analysisSource();return !s.slices && !s.selection.length;})()"),
                  "Start another run clears the worksheet selection before a fresh data prompt")

        try await select(before, then: after)
        _ = try await js(form, "[...document.querySelectorAll('button')].find(button=>button.textContent==='Refresh worksheet').click();true")
        try await wait { try await ranges(["1. A2:A5", "2. B10:B13"]) }
        _ = try await js(form, "document.querySelector('#analysis-repeat').click();true")
        try await wait { !form.repeatAnalysis }
        try await run()
        try await wait { form.completedJobID != nil && report.reportEntries?.count == 2 }
        try check(try pointers(report.reportEntries![1]) == [[1,2,5], [2,10,13]],
                  "the repeat uses the newly acquired slices in the new order")

        // An answer the engine refuses must not strand the run. Two answers can reach the engine for one step, as when the
        // form's own reading of the selected data and a press of its button meet: hosted run 50929195085 left the Friedman
        // form of the worksheet AI suite at "Starting analysis…" for a result that had already come, because the host stopped
        // asking for the run's state once the second answer was refused. Here the page's first answer is sent twice.
        try await select(before, then: after)
        viewer.openAnalysisOperation("TPaired", label: "Paired Student t test", sourceID: grid.id)
        guard let twice = viewer.active, twice.kind == "operation", twice !== form else {
            try check(false, "the repeat fixture opens a second paired t form"); return
        }
        defer { viewer.remove(twice) }
        try await wait {
            try await yes(twice, """
            [...document.querySelectorAll('.worksheet-slice legend')].map(item => item.textContent.trim()).join('|') === '1. A2:A5|2. B10:B13'
              && !document.body.innerText.includes('Reading these rows…')
              && !!document.querySelector('.paired-inputs button[type=submit]:not(:disabled)')
            """)
        }
        let entriesBefore = viewer.documents.reduce(0) { $0 + ($1.reportEntries?.count ?? 0) }
        _ = try await js(twice, """
        (() => {
          const handler = window.webkit.messageHandlers.statsDirectOperation, post = handler.postMessage.bind(handler);
          window.answersSent = 0; window.refusals = [];
          Object.getPrototypeOf(handler).postMessage = function (message) {
            post(message);
            if (message && message.action === 'answer' && ++window.answersSent === 1) post(message);
          };
          const operation = window.statsDirectOperation, error = operation.error;
          operation.error = text => { window.refusals.push(text); error(text); };
          document.querySelector('.paired-inputs button[type=submit]:not(:disabled)').click();
          return true;
        })()
        """)
        // The host passes the two answers to the engine on separate threads, so either may arrive first. The engine takes one
        // and refuses the other. When it refuses the later one the form is told, and the host asks for the run's state again
        // (the fault was a form left waiting at that point). When it refuses the earlier one the host has already moved on
        // from that request, and the form is told nothing. Hosted run 50972411964 met the second order, which this check
        // did not allow for at first. In either order the run ends once.
        try await wait { twice.completedJobID != nil && viewer.documents.reduce(0) { $0 + ($1.reportEntries?.count ?? 0) } == entriesBefore + 1 }
        let refusalText = "That input step has already changed. Use the current form."
        let refusals = try await js(twice, "window.refusals.join('|')") as? String ?? "?"
        try check(refusals.isEmpty || refusals == refusalText,
                  "of two answers to one step the engine takes one, and the form is told of the refusal at most once (told: \(refusals.isEmpty ? "no" : "yes"))")
        try await wait {
            try await yes(twice, "document.querySelector('main').dataset.operationState === 'complete' && !document.body.innerText.includes('That input step has already changed')")
        }
        try check(twice.analysisJobID == nil && report.reportEntries?.count == 3 && (try pointers(report.reportEntries![2])) == [[1,2,5], [2,10,13]],
                  "and the run goes on to its result all the same: one report entry, the form complete, and no refusal left showing")
    }

    @MainActor static func run(_ v: Viewer) async throws {
        v.window.setContentSize(NSSize(width: 1180, height: 850))
        v.window.contentView?.layoutSubtreeIfNeeded()
        v.workspaceSplit.adjustSubviews(); v.documentSplit.adjustSubviews()
        let grid = v.newDocument(kind: "grid", title: "Selection fixture", url: v.root.appendingPathComponent("Grid/index.html"))
        try await wait { try await yes(grid, "!!window.statsDirectGrid && !!document.querySelector('canvas')") }
        _ = try await grid.web.callAsyncJavaScript("""
        await statsDirectGrid.loadWorkbook({name:'Selected measurements',sheets:[{name:'Data',rows:100,columns:6,headerRow:true,cells:[
          {col:0,row:0,text:'Before',kind:'text'},{col:1,row:0,text:'After',kind:'text'},
          ...[12,3,4,7,8].map((n,i)=>({col:0,row:i+1,text:String(n),kind:'number'})),
          ...[8,17,9,11,13].map((n,i)=>({col:1,row:i+1,text:String(n),kind:'number'})),
          {col:5,row:99,text:'999',kind:'number'}]},
          {name:'Other sheet',rows:100,columns:6,cells:[]}]});return true;
        """, arguments: [:], in: nil, contentWorld: .page)
        // loadWorkbook schedules React updates; wait for the fixture's metadata,
        // then exercise one actual gesture, never a direct selection API or retry.
        try await wait { try await yes(grid,"statsDirectGrid.analysisSource().name==='Selected measurements / Data'&&statsDirectGrid.analysisSource().columns.length===6") }
        var expectedColumns=[Int](),expectedRange:[String:Int]?
        func matches(_ source:[String:Any]) -> Bool {
            source["selection"] as? [Int] == expectedColumns && source["range"] as? [String:Int] == expectedRange
        }
        // Whole columns 0...last, or the rectangle over 0-based grid rows `rows` of them (`rectangle` is rows 1...2, A2:B3).
        func select(_ last: Int, rectangle: Bool = false, rows span: ClosedRange<Int>? = nil) async throws {
            let rows = span ?? (rectangle ? 1...2 : nil)
            expectedColumns=Array(0...last); expectedRange=rows.map { ["first": $0.lowerBound + 1, "last": $0.upperBound + 1] }
            v.window.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps:true)
            v.tabs.selectTabViewItem(grid.item)
            v.window.contentView!.layoutSubtreeIfNeeded()
            v.window.makeFirstResponder(grid.web)
            try await wait {
                guard v.window.isKeyWindow && NSApp.isActive else { return false }
                return try await yes(grid,"document.hasFocus()&&document.querySelector('canvas').getBoundingClientRect().width>0")
            }
            _ = try await grid.web.callAsyncJavaScript("""
            if(!window.analysisGestureInstalled){
              for(const type of ['focus','blur'])window.addEventListener(type,e=>window.analysisGesture?.events.push({type,time:performance.now(),trusted:e.isTrusted}));
              window.analysisGestureInstalled=true;
            }
            window.analysisGesture={expected:Array.from({length:last+1},(_,i)=>i),rectangle,events:[]};
            // Match the grid gesture suite: timers alone do not establish a
            // rendered frame. Bound the frame wait so a suspended view fails.
            const settle=async()=>{
              await new Promise(r=>setTimeout(r,65));let timer;
              try{await Promise.race([new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r))),new Promise((_,reject)=>{timer=setTimeout(()=>reject(new Error('Worksheet did not render before the gesture')),3000);})]);}
              finally{clearTimeout(timer);}
            };
            await settle();
            const b=document.querySelector('canvas').getBoundingClientRect(),x=c=>b.x+48+c*178+89;
            const y=r=>b.y+(r<0?18:36+r*29+14);
            window.analysisGesture.bounds=b.toJSON();
            const send=(type,c,r,buttons,shiftKey=false)=>{
              const target=document.elementFromPoint(x(c),y(r));if(!target)throw new Error('Worksheet gesture has no hit target');
              window.analysisGesture.events.push({type,column:c,row:r,buttons,target:target.tagName,selection:statsDirectGrid.analysisSource().selection});
              target.dispatchEvent(new MouseEvent(type,{bubbles:true,cancelable:true,clientX:x(c),clientY:y(r),button:0,buttons,shiftKey}));
            };
            send('mousemove',0,startRow,0);send('mousedown',0,startRow,1);await new Promise(r=>setTimeout(r,65));
            if(rectangle){send('mouseup',0,startRow,0);send('mousedown',last,endRow,1,true);await new Promise(r=>setTimeout(r,65));send('mouseup',last,endRow,0,true);}
            else{for(let i=1;i<=8;i++){send('mousemove',last*i/8,endRow,1);await new Promise(r=>setTimeout(r,30));}send('mouseup',last,endRow,0);}
            // Frame readiness is required before the gesture. Afterwards the
            // native caller waits for actual selection state; WebKit can pause
            // frame callbacks when the user returns to another app after mouse-up.
            window.analysisGesture.after=statsDirectGrid.analysisSource();return true;
            """, arguments: ["last":last, "rectangle":rows != nil, "startRow":rows?.lowerBound ?? -1, "endRow":rows?.upperBound ?? -1], in:nil, contentWorld:.page)
            try await wait { matches(try await js(grid,"statsDirectGrid.analysisSource()") as? [String:Any] ?? [:]) }
            try check(matches(try await js(grid,"statsDirectGrid.analysisSource()") as? [String:Any] ?? [:]),"one worksheet gesture selects \(expectedColumns), range \(expectedRange as Any), before analysis")
        }
        func open(_ name: String) async throws -> Document {
            let source=try await js(grid,"statsDirectGrid.analysisSource()") as? [String:Any] ?? [:]
            print("SELECTION before \(name):",source["selection"] as Any,"range:",source["range"] as Any);fflush(stdout)
            try check(matches(source),"\(name) dispatch retains the exact worksheet selection")
            v.analysisSourceID = grid.id; let menu = item(NSApp.mainMenu!, name)!
            try check(NSApp.sendAction(menu.action!, to:menu.target, from:menu), "\(name) starts from its analysis menu")
            let doc=v.active!
            try await wait { doc.operationSourceSnapshot != nil }
            try check(matches(doc.operationSourceSnapshot!),"\(name) receives the exact selected worksheet snapshot")
            return doc
        }
        try await select(1)
        let unpaired = try await open("TUnpaired")
        try await wait { unpaired.completedJobID != nil }
        let report = v.documents.last { $0.kind == "report" }!
        try check(report.reportEntries?.count == 1, "unpaired t uses two highlighted columns without a confirmation step")
        let history: [String:Any] = try await withCheckedThrowingContinuation { c in
            v.analysisRequest(["action":"poll", "id":unpaired.completedJobID!], entry:"statsdirect_operation") { c.resume(with:$0) }
        }
        let inputs = history["history"] as! [[String:Any]]
        let data = inputs.first { $0["name"] as? String == "data" }!["value"] as! [String:Any]
        let columns = data["columns"] as! [[String:Any]]
        try check(columns.count == 2 && (columns[0]["values"] as! [Any]).count == 5, "analysis uses exactly the selected columns and their used rows")
        try check(inputs.first { $0["name"] as? String == "gamma" }?["value"] as? Double == 95, "saved 95% confidence needs no separate click")

        try await select(1, rectangle:true)
        let selection = try await js(grid,"statsDirectGrid.analysisSource()") as! [String:Any]
        try check((selection["selection"] as? [Int]) == [0,1] && (selection["range"] as? [String:Int]) == ["first":2,"last":3], "fixture selects exactly four worksheet cells")
        let table = try await open("Chi2by2")
        try await wait { try await yes(table, "!!document.querySelector('.analysis-form .grid')") }
        try await wait { try await yes(table, "!document.querySelector('.analysis-form fieldset[aria-busy=true]')") }
        try check(try await yes(table, "document.querySelector('.analysis-form').innerText.includes('2 rows × 2 columns')&&!document.body.innerText.includes('Continue →')&&!document.body.innerText.includes('has not been copied')"), "chi-square table and study options share one Run form")
        _ = try await js(table, "const original=statsDirectOperation.update;statsDirectOperation.update=s=>{window.formState=s;original(s);};document.querySelector('input[name=\"choice-study_type\"]:last-of-type');true")
        _ = try await js(table, "[...document.querySelectorAll('label')].find(l=>l.textContent==='Neither').querySelector('input').click();true")
        try await wait { try await yes(table, "[...document.querySelectorAll('label')].some(l=>l.textContent.includes('Calculate Fisher')&&l.querySelector('input[type=checkbox]'))") }
        try await wait { try await yes(table, "!document.querySelector('.analysis-form button[type=submit]').disabled") }
        try check(table.pendingResult == nil, "changing study type only updates the form; it does not run the calculation")
        _ = try await js(table, "[...document.querySelectorAll('label')].find(l=>l.textContent.includes('Calculate Fisher')).querySelector('input').click();true")
        try await Task.sleep(nanoseconds:600_000_000)
        try await wait { try await yes(table, "!document.querySelector('.analysis-form button[type=submit]').disabled") }
        _ = try await js(table, "document.querySelector('.analysis-form button[type=submit]').click();true")
        try await wait { table.pendingResult != nil }
        try check(report.reportEntries?.count == 1, "instant results stay in the input window until Add to report")
        let completed = try await js(table, "window.formState") as! [String:Any]
        let values = completed["values"] as! [String:Any]
        try check(abs((values["chi"] as! Double)-8.64)<1e-10, "highlighted four cells reach chi-square in their original row/column orientation")
        let answers = completed["history"] as! [[String:Any]]
        try check(answers.first { $0["name"] as? String == "doFisher" }?["value"] as? Bool == true, "Fisher checkbox is honoured by the calculation")
        v.keepResult(table, id:table.pendingResult!.id); try await wait { report.reportEntries?.count == 2 }
        try check(report.reportEntries?.count == 2, "results append to the same active report")

        try await select(0)
        let weighted = try await open("WeightedUnivariateSummary")
        try await wait { try await yes(weighted, "!!document.querySelector('.column-chooser')&&document.body.innerText.includes('Select weights')") }
        try check(try await yes(weighted, "document.querySelectorAll('.column-chooser input:checked').length===0"), "the weights prompt asks for its own column instead of reusing the measurement selection")
        v.remove(weighted)
        try await select(2)
        let wide = try await open("TUnpaired")
        try await wait { try await yes(wide, "!!document.querySelector('.column-chooser')") }
        try check(try await yes(wide, "document.querySelectorAll('.column-chooser input:checked').length===0"), "a wider selection is not silently cropped for other analyses")
        v.remove(wide)

        try await select(1)
        let box = try await open("BoxWhiskerPlot")
        try await wait { try await yes(box, "!!document.querySelector('select[name=method]')") }
        try check(try await yes(box, "JSON.stringify([...document.querySelector('select[name=method]').options].map(o=>o.value))===JSON.stringify(['1','7','2','6','3','4','5'])&&document.querySelector('input[name=confidence]').value==='95'&&document.querySelector('input[name=confidence]').disabled&&!document.querySelector('.column-chooser')"), "box plot uses the selection automatically and offers all seven methods, including Tukey hinges, with the saved 95% default")
        if let path = ProcessInfo.processInfo.environment["STATSDIRECT_TEST_SCREENSHOT"] {
            let image = try await box.web.takeSnapshot(configuration:nil)
            if let tiff=image.tiffRepresentation, let bitmap=NSBitmapImageRep(data:tiff), let png=bitmap.representation(using:.png,properties:[:]) { try png.write(to:URL(fileURLWithPath:path)) }
        }
        _ = try await js(box, """
        window.chooseBox=(name,value)=>{const e=document.querySelector(`[name=${name}]`);Object.getOwnPropertyDescriptor(e.tagName==='SELECT'?HTMLSelectElement.prototype:HTMLInputElement.prototype,'value').set.call(e,value);e.dispatchEvent(new Event(e.tagName==='SELECT'?'change':'input',{bubbles:true}));};
        chooseBox('method','4');true
        """)
        try await wait { try await yes(box, "document.querySelector('[name=innerFence]').disabled&&document.querySelector('[name=outerFence]').disabled") }
        _ = try await js(box, "chooseBox('method','3');true")
        try await wait { try await yes(box, "!document.querySelector('[name=confidence]').disabled&&!document.querySelector('[name=innerFence]').disabled") }
        _ = try await js(box, "chooseBox('confidence','99');chooseBox('title','Selected measurements');document.querySelector('[name=automaticAxisTitle]').click();true")
        try await wait { try await yes(box, "!document.querySelector('[name=x]').disabled") }
        _ = try await js(box, "chooseBox('x','Value (units)');chooseBox('orientation','Vertical');document.querySelector('[name=markMeanAndMedian]').click();document.querySelectorAll('form details').forEach(e=>e.open=true);chooseBox('series0','First measurement');chooseBox('minimum','20');chooseBox('maximum','0');document.querySelector('form button[type=submit]').click();true")
        try await wait { try await yes(box, "document.querySelector('[role=alert]')?.textContent.includes('minimum smaller')===true") }
        try check(try await yes(box, "document.querySelector('[name=title]').value==='Selected measurements'&&document.querySelector('[name=method]').value==='3'&&document.querySelector('[name=confidence]').value==='99'&&document.querySelector('[name=markMeanAndMedian]').checked"), "invalid box plot axis limits retain the chosen method, confidence and labels")
        _ = try await js(box, "document.querySelectorAll('form details').forEach(e=>e.open=true);chooseBox('minimum','0');chooseBox('maximum','20');document.querySelector('form button[type=submit]').click();true")
        try await wait { box.completedJobID != nil }
        let boxReport = report.reportEntries!.last!
        try check(boxReport.body.contains("<svg") && boxReport.body.contains("Selected measurements") && boxReport.body.contains("Value (units)") && boxReport.body.contains("First measurement"), "box plot options draw one SVG in the active report with the chosen chart, axis and series labels")
        v.continueResultInR(report, id:boxReport.id)
        try await wait { v.active?.rConsolePane != nil }
        let script = v.active!, r = script.rConsolePane!
        let oneSVG = "(()=>{const s=window.StatsDirectRConsole?.snapshot(),plots=s?.transcript.filter(e=>e.kind==='plot')||[],images=Array.from(document.querySelectorAll('figure.plot img'));return s?.state==='ready'&&plots.length===1&&plots[0].mime==='image/svg+xml'&&images.length===1&&images[0].src.startsWith('data:image/svg+xml;base64,')&&images[0].complete&&images[0].naturalWidth>0})()"
        try await wait { let rendered=try await yes(script,oneSVG);return r.session.state == "ready" && rendered }
        try check(try await yes(script,oneSVG), "Continue in R displays exactly one decoded SVG chart for the chosen box plot")
        try check(r.sourceText.contains("box_settings <- list(") && r.sourceText.contains("Selected measurements") && r.sourceText.contains("First measurement"), "box plot script retains the recorded choices and edited labels")
        v.remove(script)

        try await select(1)
        let histogram = try await open("HistogramPlot")
        try await wait { try await yes(histogram, "!!document.querySelector('[name=title0]')&&!!document.querySelector('[name=title1]')") }
        try check(try await yes(histogram, "document.querySelector('[name=title0]').value!==document.querySelector('[name=title1]').value&&!document.querySelector('.column-chooser')"), "histogram uses the two selected columns and presents their independent chart labels")
        _ = try await js(histogram, """
        document.querySelectorAll('form details').forEach(e=>e.open=true);
        window.setHistogram=(name,value)=>{const e=document.querySelector(`[name=${name}]`);Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(e,value);e.dispatchEvent(new Event('input',{bubbles:true}));};
        setHistogram('title0','First selected histogram');setHistogram('title1','Second selected histogram');setHistogram('x0','First measurement');setHistogram('x1','Second measurement');setHistogram('bins','1');document.querySelector('form button[type=submit]').click();true
        """)
        try await wait { try await yes(histogram, "document.querySelector('[role=alert]')?.textContent.includes('automatic bins')===true") }
        try check(try await yes(histogram, "document.querySelector('[name=title0]').value==='First selected histogram'&&document.querySelector('[name=title1]').value==='Second selected histogram'"), "histogram validation retains the labels for both series")
        _ = try await js(histogram, "setHistogram('bins','4');document.querySelector('form button[type=submit]').click();true")
        try await wait { histogram.completedJobID != nil }
        let histogramReport = report.reportEntries!.last!
        try check(["First selected histogram", "Second selected histogram", "First measurement", "Second measurement"].allSatisfy { histogramReport.body.contains($0) }, "the report draws both histograms with their edited chart and axis labels")
        v.continueResultInR(report, id:histogramReport.id)
        try await wait { v.active?.rConsolePane != nil }
        let histogramScript = v.active!, hr = histogramScript.rConsolePane!
        try await wait { let rendered=try await yes(histogramScript,oneSVG);return hr.session.state == "ready" && rendered }
        try check(try await yes(histogramScript,oneSVG), "Continue in R shows the two requested histogram panels in one decoded SVG chart")
        try check(hr.sourceText.contains("First selected histogram") && hr.sourceText.contains("Second selected histogram"), "histogram replay retains both selected titles")
        v.remove(histogramScript)

        func refuses(_ offer: WorksheetAIAnalysisOffer, _ condition: String, current: Bool = true) async throws {
            let count = v.documents.count
            do {
                try await v.continueWorksheetAIAnalysis(offer, for: grid, isCurrent: { current })
                try check(false, "Worksheet AI opened an analysis after \(condition)")
            } catch is ConversationRScript.Failure {
                try check(v.documents.count == count, "Worksheet AI refuses to open an analysis after \(condition)")
            }
        }
        func prepare() async throws -> WorksheetAIAnalysisOffer {
            try await v.prepareWorksheetAIAnalysis("TPaired", for: grid)
        }

        let methods = Set(v.worksheetAIMethods.map(\.id))
        try check(methods.contains("TPaired") && methods.contains("BoxWhiskerPlot")
                  && methods.isDisjoint(with: ["calculator", "AnalysisOptions", "MetaCalculationOptions", "MetaPlotOptions"]),
                  "Worksheet AI offers only enabled methods from Analyse")
        try await select(1, rectangle: true)
        let cancelled = try await prepare()
        try await refuses(cancelled, "the user cancels", current: false)
        let staleSelection = try await prepare()
        _ = try await js(grid, "statsDirectGrid.clearSelection()")
        try await refuses(staleSelection, "the selection changes")
        let staleSheet = try await prepare()
        _ = try await js(grid, "document.querySelector('.sheetbar button:last-child').click()")
        try await wait { try await yes(grid, "statsDirectGrid.worksheetAISelection().sheetName==='Other sheet'") }
        try await refuses(staleSheet, "the worksheet changes with no cells selected")
        _ = try await js(grid, "document.querySelector('.sheetbar button:first-child').click()")
        try await wait { try await yes(grid, "statsDirectGrid.worksheetAISelection().sheetName==='Data'") }
        let staleData = try await prepare()
        let originalVersion = grid.gridVersion
        _ = try await js(grid, "statsDirectGrid.setCellText({col:5,row:99,text:'1000'})")
        try await wait { grid.gridVersion != originalVersion }
        try await refuses(staleData, "worksheet data changes")
        let staleReport = try await prepare()
        let otherReport = v.makeReport()
        v.tabs.selectTabViewItem(grid.item)
        try await refuses(staleReport, "the report destination changes")

        // The report the offer names in front of the worksheet when the page answers: Windows refuses Continue while another
        // window is in front (ScriptAIPane.WorksheetAnalysis.cs:331-335). Nothing opens from the report's tab, and the offer is
        // not used up, so Continue takes it once the worksheet is in front again.
        try await select(1, rectangle: true)
        let behind = try await prepare()
        v.tabs.selectTabViewItem(otherReport.item)
        let beforeBehind = v.documents.count
        do {
            try await v.continueWorksheetAIAnalysis(behind, for: grid, isCurrent: { true })
            try check(false, "Worksheet AI opened an analysis with the report its offer names in front of the worksheet")
        } catch is WorksheetAINotInFront {
            try check(v.documents.count == beforeBehind && v.active === otherReport,
                      "Worksheet AI opens nothing while the report its offer names is in front of the worksheet")
        }
        try await select(1, rectangle: true)
        try await v.continueWorksheetAIAnalysis(behind, for: grid, isCurrent: { true })
        guard let reopened = v.active, reopened.kind == "operation" else { try check(false, "Worksheet AI did not open the kept offer"); return }
        try check(v.documents.count == beforeBehind + 1 && reopened.operationSourceID == grid.id
                  && reopened.operationReportDestination == .existing(id: otherReport.id, title: otherReport.title),
                  "the offer refused with the report in front is not used up: with the worksheet in front, Continue opens it for that report")
        v.remove(reopened)

        try await select(1, rectangle: true)
        let confirmed = try await prepare()
        try check(confirmed.worksheetName == "Data" && confirmed.selectionLabel == "A2:B3"
                  && confirmed.reportTitle == otherReport.title && confirmed.methodTitle == "Paired Student t test",
                  "Worksheet AI shows the exact sheet, selection, method and report in the confirmation")
        try await v.continueWorksheetAIAnalysis(confirmed, for: grid, isCurrent: { true })
        guard let aiAnalysis = v.active else { try check(false, "Worksheet AI has no active operation form"); return }
        try await wait { try await yes(aiAnalysis, "!!document.querySelector('.paired-inputs button[type=submit]:not(:disabled)')") }
        try check(aiAnalysis.operationSourceID == grid.id && matches(aiAnalysis.operationSourceSnapshot ?? [:]),
                  "Continue opens the standard paired t setup with the confirmed worksheet selection")
        try await refuses(confirmed, "the same confirmation is used a second time")
        v.tabs.selectTabViewItem(report.item)
        let existingCount = report.reportEntries?.count
        v.tabs.selectTabViewItem(aiAnalysis.item)
        _ = try await js(aiAnalysis, "document.querySelector('.paired-inputs button[type=submit]').click()")
        try await wait { otherReport.reportEntries?.count == 1 }
        try check(report.reportEntries?.count == existingCount && otherReport.reportEntries?.last?.operation == "TPaired",
                  "Worksheet AI keeps the confirmed destination even when another report becomes active")

        let versionBeforeOutput = grid.gridVersion
        let gridsBeforeOutput = v.documents.filter { $0.kind == "grid" }.count
        aiAnalysis.outputPlacement = "ReplaceSelection"
        let frame: [String: Any] = [
            "name": "AI test output",
            "rows": 2,
            "columns": 1,
            "headerRow": true,
            "cells": [
                ["col": 0, "row": 0, "text": "Output", "kind": "text"],
                ["col": 0, "row": 1, "text": "4242", "kind": "number"]
            ]
        ]
        v.showOperationReport(aiAnalysis, ["frames": [frame], "placement": "ReplaceSelection"])
        try await wait { v.documents.filter { $0.kind == "grid" }.count == gridsBeforeOutput + 1 }
        try check(grid.gridVersion == versionBeforeOutput && otherReport.reportEntries?.count == 2,
                  "Worksheet AI routes output columns to a separate workbook and leaves the source unchanged")

        // A selection of the column names alone, A1:B1 with First row has column names ticked, contains no data, though row 2
        // holds 12 and 8. The form asks the worksheet for no row (Grid/operation-data.mjs worksheetRows), says why and lets the
        // user select data; a rectangle that takes in data rows reads exactly those rows. Each read recorded is the form's own
        // request as the grid takes it (OperationHost fetchOperationColumns calls statsDirectGrid.columnValues), so the test
        // cannot pass on a form that read row 2 and then had its one pair refused.
        // (Each check is built in steps: Swift 6.1, as on GitHub's runner, cannot type-check long single expressions in time.)
        func recordColumnReads() async throws {
            _ = try await grid.web.callAsyncJavaScript("""
                if (!window.statsDirectColumnReads) {
                  window.statsDirectColumnReads = [];
                  // The page assigns statsDirectGrid again as it draws, so each grid it assigns is recorded too.
                  let current = window.statsDirectGrid;
                  const record = grid => {
                    if (!grid || typeof grid.columnValues !== 'function' || grid.columnValues.recorded) return grid;
                    const original = grid.columnValues;
                    grid.columnValues = Object.assign(function (request) {
                      window.statsDirectColumnReads.push(JSON.parse(JSON.stringify(request)));
                      return original.apply(this, arguments);
                    }, {recorded: true});
                    return grid;
                  };
                  Object.defineProperty(window, 'statsDirectGrid', {configurable: true, enumerable: true, get: () => current, set: grid => { current = record(grid); }});
                  current = record(current);
                }
                window.statsDirectColumnReads.length = 0;
                return true;
                """, arguments: [:], in: nil, contentWorld: .page)
        }
        // The reads recorded since recordColumnReads, as "columns [0, 1] rows 2–3; …", or "none".
        func columnReads() async throws -> String {
            let reads: [[String: Any]] = try await js(grid, "window.statsDirectColumnReads") as? [[String: Any]] ?? []
            var parts: [String] = []
            for request in reads {
                let columns: [Int] = request["columns"] as? [Int] ?? []
                let first: Int = request["first"] as? Int ?? 0
                let last: Int = request["last"] as? Int ?? 0
                parts.append("columns \(columns) rows \(first)–\(last)")
            }
            return parts.isEmpty ? "none" : parts.joined(separator: "; ")
        }
        func results() -> Int {
            var count = 0
            for doc in v.documents where doc.kind == "report" { count += doc.reportEntries?.count ?? 0 }
            return count
        }
        func explains(_ doc: Document) async throws -> Bool {
            try await yes(doc, "[...document.querySelectorAll('.no-data[role=alert]')].some(e=>e.textContent.startsWith('The selection holds only the column names in row 1, so it contains no data.'))")
        }
        func alerts(_ doc: Document) async throws -> Int { try await js(doc, "document.querySelectorAll('[role=alert]').length") as? Int ?? -1 }
        func pointed(_ doc: Document) async throws -> Bool { try await yes(doc, "document.activeElement?.classList.contains('no-data')===true") }
        func pressRun(_ doc: Document) async throws {
            _ = try await js(doc, "document.querySelector('.paired-inputs button[type=submit]').click();true")
        }

        // The paired t test from Analyse: no worksheet rows shown, the reason instead, and Run reads nothing.
        try await select(1, rows: 0...0)
        let resultsBefore = results()
        try await recordColumnReads()
        let headings = try await open("TPaired")
        try await wait { try await yes(headings, "!!document.querySelector('.paired-inputs button[type=submit]:not(:disabled)')") }
        try await pressRun(headings)
        try await Task.sleep(nanoseconds: 1_000_000_000)
        let headingReads = try await columnReads()
        let headingsUnread: Bool = headingReads == "none" && headings.completedJobID == nil && results() == resultsBefore
        try check(headingsUnread, "Run in the paired t test asks the worksheet for no row of the column names alone (A1:B1), so not for row 2's 12 and 8 (reads: \(headingReads))")
        try await wait { try await explains(headings) }
        let noRowsShown = try await yes(headings, "!document.body.innerText.includes('Worksheet rows')&&[...document.querySelectorAll('.row-range input')].every(i=>i.value==='')")
        let headingAlerts = try await alerts(headings), headingPointed = try await pointed(headings)
        let saidOnce: Bool = headingAlerts == 1 && headingPointed
        try check(noRowsShown && saidOnce, "the form shows no worksheet rows for them and says once that the selection contains no data, with Refresh worksheet to take a new one; Run points to it (alerts: \(headingAlerts))")

        // Selecting the data and pressing Refresh worksheet lets the same form read exactly the rows selected.
        try await select(1, rows: 0...2)
        v.tabs.selectTabViewItem(headings.item)
        try await recordColumnReads()
        _ = try await js(headings, "[...document.querySelectorAll('button')].find(b=>b.textContent==='Refresh worksheet').click();true")
        try await wait { try await yes(headings, "document.body.innerText.includes('Worksheet rows 2–3')") }
        try await pressRun(headings)
        try await wait { headings.completedJobID != nil }
        let refreshedReads = try await columnReads()
        let reported: Bool = refreshedReads == "columns [0, 1] rows 2–3" && results() == resultsBefore + 1
        try check(reported, "with the names and two data rows (A1:B3) selected and the worksheet refreshed, the same form reads exactly rows 2–3 and reports the paired t test (reads: \(refreshedReads))")
        v.remove(headings)

        // The unpaired t test takes two selected columns without asking. For the column names alone it reads no row and says why
        // once; its Continue reads nothing either and points to the reason; with data selected and the worksheet refreshed, it takes
        // the selection without asking again.
        try await select(1, rows: 0...0)
        try await recordColumnReads()
        let unpairedHeadings = try await open("TUnpaired")
        try await wait { try await explains(unpairedHeadings) }
        try await Task.sleep(nanoseconds: 1_000_000_000)
        let unpairedReads = try await columnReads(), unpairedAlerts = try await alerts(unpairedHeadings)
        let unpairedQuiet: Bool = unpairedReads == "none" && unpairedAlerts == 1
        let unpairedWaiting: Bool = unpairedHeadings.completedJobID == nil && results() == resultsBefore + 1
        try check(unpairedQuiet && unpairedWaiting, "the unpaired t test, which takes two selected columns without asking, reads no row of the column names alone and says why once (reads: \(unpairedReads); alerts: \(unpairedAlerts))")
        _ = try await js(unpairedHeadings, "document.querySelector('.actions button.primary[type=submit]').click();true")
        try await Task.sleep(nanoseconds: 500_000_000)
        let continuedReads = try await columnReads(), continuedAlerts = try await alerts(unpairedHeadings), continuedPointed = try await pointed(unpairedHeadings)
        let continued: Bool = continuedReads == "none" && continuedAlerts == 1 && continuedPointed
        try check(continued, "its Continue reads nothing either and points to the reason, without saying it twice (reads: \(continuedReads); alerts: \(continuedAlerts))")
        try await select(1, rows: 0...2)
        v.tabs.selectTabViewItem(unpairedHeadings.item)
        try await recordColumnReads()
        _ = try await js(unpairedHeadings, "[...document.querySelectorAll('button')].find(b=>b.textContent==='Refresh worksheet').click();true")
        try await wait { unpairedHeadings.completedJobID != nil }
        let unpairedRefreshed = try await columnReads(), resultsAfterUnpaired: Int = resultsBefore + 2
        let unpairedRan: Bool = unpairedRefreshed == "columns [0, 1] rows 2–3" && results() == resultsAfterUnpaired
        try check(unpairedRan, "with A1:B3 selected and the worksheet refreshed, the unpaired t test takes the selection without asking again: exactly rows 2–3, reported (reads: \(unpairedRefreshed))")
        v.remove(unpairedHeadings)

        // One cell by itself is where the cursor stands, not data: Windows asks for the data then (IGrid.HasSelection). The user-defined
        // function takes a selected column without asking, and with the cursor in A3 it took that one row. It waits with no column
        // chosen, and a column ticked in the form has all its rows. The same holds with the cursor on a column's name.
        for (row, place) in [(2, "a value"), (0, "a column's name")] {
            v.tabs.selectTabViewItem(grid.item)
            _ = try await js(grid, "statsDirectGrid.selectCells({x:0,y:\(row),width:1,height:1});true")
            try await wait { try await yes(grid, "document.querySelector('.formula label').textContent==='A\(row + 1)'") }
            expectedColumns = []; expectedRange = nil
            try await recordColumnReads()
            let cursor = try await open("ApplyFunction")
            try await wait { try await yes(cursor, "document.querySelectorAll('.column-chooser input').length===6") }
            try await Task.sleep(nanoseconds: 700_000_000)
            let cursorReads = try await columnReads()
            let nothingTaken = try await yes(cursor, "!document.querySelector('.column-chooser input:checked')&&!document.querySelector('.no-data')")
            try check(cursorReads == "none" && nothingTaken, "with only the cursor on \(place), the user-defined function takes no data and lists the columns to choose (reads: \(cursorReads))")
            _ = try await js(cursor, "document.querySelector('.column-chooser input').click();true")
            try await wait { try await yes(cursor, "document.querySelectorAll('.column-chooser input:checked').length===1") }
            let allRows = try await js(cursor, "[...document.querySelectorAll('.row-range input')].map(i=>i.value).join('–')") as? String ?? ""
            try check(allRows == "2–6", "a column ticked there has all its rows, 2–6 (shown: \(allRows))")
            v.remove(cursor)
        }

        // Continue from Worksheet AI opens the paired t test for the column names alone, which reads none of the rows below them.
        try await select(1, rows: 0...0)
        try await recordColumnReads()
        let headingOffer = try await prepare()
        try await v.continueWorksheetAIAnalysis(headingOffer, for: grid, isCurrent: { true })
        guard let aiHeadings = v.active, aiHeadings.kind == "operation" else { try check(false, "Worksheet AI did not open the paired t test for A1:B1"); return }
        try await wait { try await yes(aiHeadings, "!!document.querySelector('.paired-inputs button[type=submit]:not(:disabled)')") }
        try await pressRun(aiHeadings)
        try await Task.sleep(nanoseconds: 1_000_000_000)
        let aiReads = try await columnReads()
        let aiUnread: Bool = aiReads == "none" && aiHeadings.completedJobID == nil
        try check(aiUnread, "Continue from Worksheet AI on the column names alone opens the paired t test, whose Run reads no worksheet row (reads: \(aiReads))")
        try await wait { try await explains(aiHeadings) }
        let aiAlerts = try await alerts(aiHeadings), aiPointed = try await pointed(aiHeadings)
        let aiHeadingsWaiting: Bool = aiAlerts == 1 && aiPointed && aiHeadings.completedJobID == nil
        try check(aiHeadingsWaiting, "it says once that the selection contains no data, as the form opened from Analyse does, and Run points to it (alerts: \(aiAlerts))")
        v.remove(aiHeadings)

        // A rectangle of the names and one data row reads exactly that row.
        try await select(1, rows: 0...1)
        try await recordColumnReads()
        let oneRow = try await open("TPaired")
        try await wait { try await yes(oneRow, "document.body.innerText.includes('Worksheet rows 2–2')") }
        try await pressRun(oneRow)
        try await wait { try await columnReads() != "none" }
        let oneRowReads = try await columnReads()
        try check(oneRowReads == "columns [0, 1] rows 2–2", "a rectangle of the names and one data row (A1:B2) reads exactly row 2 of the selected columns (reads: \(oneRowReads))")
        v.remove(oneRow)

        // A generic frame with independent lengths uses all active areas,
        // including a one-cell area. The same selection exceeds Quick Summary's limit.
        v.tabs.selectTabViewItem(grid.item)
        _ = try await grid.web.callAsyncJavaScript("""
        await statsDirectGrid.loadWorkbook({name:'Independent',sheets:[{name:'Offsets',rows:30,columns:4,headerRow:false,cells:[
          {col:0,row:0,text:'12',kind:'number'},{col:0,row:1,text:'18',kind:'number'},
          {col:1,row:4,text:'6',kind:'number'},{col:1,row:5,text:'9',kind:'number'},{col:1,row:6,text:'15',kind:'number'},
          {col:3,row:2,text:'21',kind:'number'}]}]});
        statsDirectGrid.selectCells({x:3,y:2,width:1,height:1,stack:[{x:0,y:0,width:1,height:2},{x:1,y:4,width:1,height:3}]});
        return true;
        """,arguments:[:],in:nil,contentWorld:.page)
        try await recordColumnReads()
        v.openAnalysisOperation("QuickSummary",label:"Quick Summary",sourceID:grid.id)
        let quick = v.active!
        try await wait { try await yes(quick,"document.querySelectorAll('.worksheet-slice').length===3") }
        _ = try await js(quick,"document.querySelector('.actions button.primary[type=submit]').click();true")
        try await wait { try await yes(quick,"document.querySelector('[role=alert]')?.textContent?.includes('Choose one worksheet column')===true") }
        try check(try await columnReads() == "none","a single-column method refuses all three areas before any worksheet read")
        v.remove(quick)
        v.openAnalysisOperation("UnivariateSummary",label:"Univariate Summary",sourceID:grid.id)
        let summary = v.active!
        try await wait { try await yes(summary,"document.querySelectorAll('.worksheet-slice').length===3") }
        _ = try await js(summary,"document.querySelector('.actions button.primary[type=submit]').click();true")
        try await wait { try await yes(summary,"!document.querySelector('.worksheet-slices')") }
        let exact = try await yes(grid,"JSON.stringify(window.statsDirectColumnReads.at(-1)?.slices?.map(s=>[s.column,s.firstRow,s.lastRow]))==='[[0,1,2],[1,5,7],[3,3,3]]'")
        try check(exact,"the generic worksheet form reads each independent range, including the singleton, in acquisition order")
        v.remove(summary)
    }
}

extension AnalysisWorkflowTests {
    /// The R by C form's trend scores are typed as text. A word among them reached the engine's JSON as NaN, which ended the app
    /// (StatsDirect for Mac 1.2.11 and earlier).
    @MainActor static func chiSquareTrendScores(_ viewer: Viewer) async throws {
        let form = viewer.showChiSquare(sourceID: "none")   // no worksheet, so no selection is copied into the table meanwhile
        defer { viewer.remove(form) }
        func press(_ title: String) async throws {
            _ = try await js(form, "[...document.querySelectorAll('button')].find(b=>b.textContent==='\(title)').click();true")
        }
        func rowScores(_ text: String) async throws {
            _ = try await js(form, """
            (()=>{const box=[...document.querySelectorAll('label')].find(l=>l.textContent.startsWith('Row scores')).querySelector('input');
              Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(box,'\(text)');
              box.dispatchEvent(new Event('input',{bubbles:true}));return true;})()
            """)
        }
        func message(_ text: String) async throws -> Bool {
            try await yes(form, "document.querySelector('footer .error')?.textContent.startsWith('\(text)')===true")
        }
        try await wait {
            guard !viewer.running else { return false }
            return try await yes(form, "!!window.statsDirectChiSquare")
        }
        try await press("Load help example")
        _ = try await js(form, "[...document.querySelectorAll('label')].find(l=>l.textContent==='Specify trend scores').querySelector('input').click();true")
        try await wait { try await yes(form, "[...document.querySelectorAll('label')].some(l=>l.textContent.startsWith('Row scores'))") }
        try await rowScores("1, two, 3, 4")
        try await press("Run analysis →")
        try await wait { try await message("Row scores: enter one number per category") }
        try check(form.analysisJobID == nil && !viewer.running, "a word among the trend scores is explained in the form and nothing is run")

        // The same request from a page that does not check it.
        _ = try await js(form, """
        window.webkit.messageHandlers.statsDirectAnalysis.postMessage({action:'run',
          input:{counts:[[1,2],[3,4]],specify_scores:true,rowScores:[1,NaN],columnScores:[1,2]}});true
        """)
        try await wait { try await message("StatsDirect could not read one of the values entered") }
        try check(form.analysisJobID == nil && !viewer.running, "a value JSON cannot hold is refused before the engine and the app keeps running")

        try await rowScores("1, 2, 4, 8")
        try await press("Run analysis →")
        try await wait { form.pendingResult != nil }
        try check(form.analysisJobID == nil && !viewer.running, "the corrected scores run")
    }
    /// Chooses one of the options of the step on show by its words.
    @MainActor static func choose(_ form: Document, _ label: String) async throws {
        try await wait {
            try await form.web.callAsyncJavaScript("""
            const option = [...document.querySelectorAll('main[data-operation-state=input] form .choices label')].find(el => el.textContent.trim() === label);
            const radio = option?.querySelector('input:enabled');
            if (radio && !radio.checked) radio.click();
            return radio?.checked === true;
            """, arguments: ["label": label], in: nil, contentWorld: .page) as? Bool == true
        }
    }
    @MainActor static func worksheetWriteback(_ viewer: Viewer) async throws {
        let grid = viewer.newDocument(kind: "grid", title: "Output fixture", url: viewer.root.appendingPathComponent("Grid/index.html"))
        defer { viewer.remove(grid) }
        try await wait { try await yes(grid, "!!window.statsDirectGrid") }
        _ = try await grid.web.callAsyncJavaScript("""
        const headers = ['First', 'Second', 'Visit date', 'Sentinel'];
        const numbers = (col, y, values) => values.map((value, i) => ({col,row:y+i,text:String(value),kind:typeof value==='number'?'number':'text'}));
        await statsDirectGrid.loadWorkbook({name:'Output fixture',sheets:[{name:'Data',rows:100,columns:4,headerRow:true,cells:[
          ...headers.map((text,col)=>({col,row:0,text,kind:'text'})),
          ...numbers(0,1,[99,8,2,10,4]),
          ...numbers(1,8,[11,14,21,31]),
          ...numbers(1,14,[41,'invalid',51,61]),
          ...['2026-01-03','2026-01-06','2026-01-09','2026-01-15'].map((text,i)=>({col:2,row:4+i,text,kind:'datetime'})),
          {col:3,row:12,text:'preserve',kind:'text'}
        ]}]});
        return true;
        """, arguments: [:], in: nil, contentWorld: .page)
        // The workbook's name changes at once, but csvData reads the sheet of the page as last drawn. Wait for the last cell.
        try await wait { try await yes(grid, "statsDirectGrid.analysisSource().name==='Output fixture / Data' && statsDirectGrid.csvData().includes('preserve')") }
        let original = try await js(grid, "statsDirectGrid.csvData()") as! String
        let report = viewer.makeReport()
        defer { viewer.remove(report) }

        func select(_ column: Int, _ firstRow: Int, stack: [[String: Int]] = []) async throws {
            _ = try await grid.web.callAsyncJavaScript("""
            statsDirectGrid.selectCells({x:column,y:firstRow-1,width:1,height:4,stack});
            return true;
            """, arguments: ["column": column, "firstRow": firstRow, "stack": stack], in: nil, contentWorld: .page)
        }
        func open(_ name: String) throws -> Document {
            viewer.openAnalysisOperation(name, label: name, sourceID: grid.id)
            guard let form = viewer.active, form.kind == "operation" else {
                throw NSError(domain: "AnalysisWorkflow", code: 1, userInfo: [NSLocalizedDescriptionKey: "Could not open \(name)"])
            }
            return form
        }
        func click(_ form: Document, button title: String) async throws {
            _ = try await form.web.callAsyncJavaScript("""
            const button = [...document.querySelectorAll('button')].find(b=>b.textContent===title && !b.disabled);
            if (!button) throw new Error('Missing button: '+title);
            button.click();
            return true;
            """, arguments: ["title": title], in: nil, contentWorld: .page)
        }
        func submit(_ form: Document) async throws {
            let button = "document.querySelector('main[data-operation-state=input] form button[type=submit]:not(:disabled)')"
            try await wait { try await yes(form, "!!" + button) }
            _ = try await js(form, button + ".click();true")
        }
        func prompt(_ form: Document, contains message: String) async throws -> Bool {
            try await form.web.callAsyncJavaScript("""
            return [...document.querySelectorAll('main[data-operation-state=input] form h2')].some(el=>el.textContent.includes(message));
            """, arguments: ["message": message], in: nil, contentWorld: .page) as? Bool == true
        }
        func fill(_ form: Document, _ message: String, _ value: String) async throws {
            try await wait { try await prompt(form, contains: message) }
            _ = try await form.web.callAsyncJavaScript("""
            const heading = [...document.querySelectorAll('main[data-operation-state=input] form h2')].find(el=>el.textContent.includes(message));
            const input = heading.closest('.prompt-body').querySelector('input[aria-label=Value]');
            Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(input,value);
            input.dispatchEvent(new Event('input',{bubbles:true}));
            return true;
            """, arguments: ["message": message, "value": value], in: nil, contentWorld: .page)
        }
        func placeAfterSelection(_ form: Document) async throws {
            let selector = "document.querySelector('select[name=output-placement]')"
            try await wait { try await yes(form, "!!\(selector)?.querySelector('option[value=AfterSelection]')") }
            _ = try await js(form, "(()=>{const select=\(selector);select.value='AfterSelection';select.dispatchEvent(new Event('change',{bubbles:true}));return true})()")
            try await wait { form.outputPlacement == "AfterSelection" }
        }
        func countWorksheets() -> Int { viewer.documents.filter { $0.kind == "grid" }.count }
        func assertSourceUnchanged(_ message: String, worksheets: Int) async throws {
            let current = try await js(grid, "statsDirectGrid.csvData()") as? String
            if countWorksheets() != worksheets || current != original {
                let titles: [String] = viewer.documents.filter { $0.kind == "grid" }.map { $0.title }
                print("INFO: \(worksheets) worksheets before, now \(titles)")
                print("INFO: cells before \(original.prefix(300)) and now \(current ?? "unreadable")")
            }
            try check(countWorksheets() == worksheets && current == original, message)
        }
        func undoWrite(_ operation: String) async throws {
            viewer.tabs.selectTabViewItem(grid.item)
            guard let appMenu = NSApp.mainMenu, let undo = item(appMenu, "undo") else {
                throw NSError(domain: "AnalysisWorkflow", code: 1, userInfo: [NSLocalizedDescriptionKey: "Edit → Undo missing"])
            }
            viewer.editCommand(undo)
            try await wait { try await js(grid, "statsDirectGrid.csvData()") as? String == original }
            try check(true, "\(operation): Undo restores all worksheet cells and removes the inserted column")
        }

        let numericRange = ["x": 0, "y": 2, "width": 1, "height": 4]
        // Separate ranges, on rows of their own: the results go after the last of their columns, from the top of the worksheet
        // (Windows 5.4.19). Until 1.2.12 this was refused.
        try await select(1, 9, stack: [numericRange])
        let before = countWorksheets()
        let apart = try open("ConvertUnits")
        try await wait { try await yes(apart, "document.querySelectorAll('.worksheet-slice').length===2 && !document.querySelector('[role=alert]') && document.querySelector('select[name=output-placement]')?.value==='AfterSelection'") }
        try await submit(apart)
        try await choose(apart, "Barrels, oil to Gallon (US)")
        try await submit(apart)
        try await wait { apart.completedJobID != nil }
        // The run is complete a moment before its columns are written, here and below.
        try await wait { try await yes(grid, "statsDirectGrid.columnValues({columns:[2],first:1,last:1}).columns[0].values[0]!=='Visit date'") }
        let beside = try await yes(grid, """
        (()=>{const columns=statsDirectGrid.columnValues({columns:[0,1,2,3,4,5],first:1,last:13}).columns.map(c=>c.values);
          return columns[0][0]==='First' && columns[1][0]==='Second' && columns[1][8]==='11'
            && columns[2].slice(0,6).join('|')==='First {Gallon (US)}|336|84|420|168|' && columns[3].slice(0,6).join('|')==='Second {Gallon (US)}|462|588|882|1302|'
            && columns[4][0]==='Visit date' && columns[5][12]==='preserve';})()
        """)
        if !beside { print("INFO: the worksheet is", try await js(grid, "statsDirectGrid.csvData()") as? String ?? "unreadable") }
        try check(beside && countWorksheets() == before, "Convert Units: results from separate ranges go after the last of their columns, from the top, and nothing is overwritten")
        viewer.remove(apart)
        try await undoWrite("Convert Units from separate ranges")

        let required: [(String,Int,Int,String,[String])] = [
            ("Rank", 0, 3, "Rank: First", ["3","1","4","2"]),
            ("Dates", 2, 5, "Visit date~Days from", ["2","5","8","14"])
        ]
        for (operation, column, firstRow, title, values) in required {
            let worksheets = countWorksheets(), results = report.reportEntries?.count ?? 0
            try await select(column, firstRow)
            let form = try open(operation)
            defer { viewer.remove(form) }
            try await placeAfterSelection(form)
            if operation == "Rank" {
                try await wait { try await prompt(form, contains: "Select tie correction") }
            } else {
                try await fill(form, "Time or date from", "2026-01-01")
            }
            try await submit(form)
            try await wait { form.completedJobID != nil && report.reportEntries?.count == results + 1 }
            let output = try await grid.web.callAsyncJavaScript("""
            const result=statsDirectGrid.columnValues({columns:[column+1],first:1,last:firstRow+4}).columns[0];
            return result.title.startsWith(title) && result.values.slice(1, firstRow-1).every(cell=>cell==='')
                && result.values.slice(firstRow-1, firstRow+3).join(',')===values.join(',') && result.values[firstRow+3]==='';
            """, arguments: ["column": column, "firstRow": firstRow, "title": title, "values": values], in: nil, contentWorld: .page) as? Bool == true
            try check(output && countWorksheets() == worksheets,
                      "\(operation): a rectangle writes its header and exact aligned values after the source column")
            try await undoWrite(operation)
        }

        func enableSummaryOutput(_ form: Document) async throws {
            try await wait {
                try await yes(form, "[...document.querySelectorAll('form label')].some(label=>label.textContent.includes('Also save to worksheet?') && label.querySelector('input:not(:disabled)'))")
            }
            _ = try await js(form, """
            (()=>{const box=[...document.querySelectorAll('form label')].find(l=>l.textContent.includes('Also save to worksheet?')).querySelector('input');
              if(!box.checked)box.click();return true})()
            """)
        }

        // Sort opens a sorted copy of one block: areas that are apart are refused by name (Windows 5.4.19).
        try await select(1, 9, stack: [numericRange])
        let unsorted = try open("SortInPlace"), sheets = countWorksheets()
        try await wait { try await yes(unsorted, "document.querySelector('[role=alert]')?.textContent==='Sort works on one block of cells, and you selected separate areas: A3:A6, B9:B12. Select one block, then press Refresh worksheet.'") }
        try await assertSourceUnchanged("Sort: separate areas are refused by name, and nothing is sorted", worksheets: sheets)
        viewer.remove(unsorted)

        // The optional output of an accepted disjoint input goes to its own worksheet, when that is chosen, without touching the source.
        try await select(1, 9, stack: [numericRange])
        let worksheets = countWorksheets(), results = report.reportEntries?.count ?? 0
        let summary = try open("UnivariateSummary")
        try await wait { try await yes(summary, "!!document.querySelector('.worksheet-slice')&&document.querySelector('select[name=output-placement]')?.value==='AfterSelection'") }
        _ = try await js(summary, "(()=>{const select=document.querySelector('select[name=output-placement]');select.value='new';select.dispatchEvent(new Event('change',{bubbles:true}));return true})()")
        try await wait { summary.outputPlacement == "new" }
        try await submit(summary)
        try await enableSummaryOutput(summary)
        try await submit(summary)
        try await wait { summary.completedJobID != nil && countWorksheets() == worksheets + 1 && report.reportEntries?.count == results + 1 }
        let output = viewer.documents.last { $0.kind == "grid" && $0 !== grid }!
        defer { viewer.remove(output) }
        try await wait { try await yes(output, "window.statsDirectGrid?.analysisSource().columns.includes('Mean')===true") }
        let summaryValues = try await yes(output, """
        (()=>{const bridge = statsDirectGrid, columns = bridge.analysisSource().columns;
          const output = bridge.columnValues({columns:[columns.indexOf('Title'),columns.indexOf('Mean')],first:2,last:3}).columns;
          return output[0].values.join(',')==='First,Second' && output[1].values.map(Number).join(',')==='6,19.25';})()
        """)
        try check(summaryValues, "Univariate Summary: the new worksheet records both titles and the expected means")
        try await assertSourceUnchanged("Univariate Summary: accepted separate ranges write an independent worksheet and preserve the source", worksheets: worksheets + 1)
        viewer.remove(summary)

        // A rejected separate-range answer must not force a new sheet when corrected to a rectangle.
        try await select(1, 15, stack: [numericRange])
        let corrected = try open("UnivariateSummary")
        defer { viewer.remove(corrected) }
        try await wait { try await yes(corrected, "document.querySelectorAll('.worksheet-slice').length===2") }
        try await submit(corrected)
        try await wait { try await yes(corrected, "document.querySelector('[role=alert]')?.textContent.includes('is not numeric')===true") }
        try await select(0, 3)
        try await click(corrected, button: "Refresh worksheet")
        try await wait { corrected.operationSourceSnapshot?["slices"] == nil }
        try check(!corrected.operationHasSliceInput, "a rejected separate range does not mark the run as having accepted slice input")
        try await placeAfterSelection(corrected)
        try await submit(corrected)
        try await enableSummaryOutput(corrected)
        try await submit(corrected)
        try await wait { corrected.completedJobID != nil && report.reportEntries?.count == results + 2 }
        let after = try await js(grid, "statsDirectGrid.csvData()") as? String
        try check(after != original && countWorksheets() == worksheets + 1,
                  "Univariate Summary: the corrected rectangle writes into the selected original worksheet")
        try await undoWrite("Univariate Summary")
    }
}

extension AnalysisWorkflowTests {
    @MainActor static func worksheetApplyFunction(_ viewer: Viewer) async throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let workbook = directory.appendingPathComponent("Transform fixture.xlsx")
        let seed = viewer.newDocument(kind: "grid", title: "Transform fixture", url: viewer.root.appendingPathComponent("Grid/index.html"))
        try await wait { try await yes(seed, "!!window.statsDirectGrid") }
        _ = try await seed.web.callAsyncJavaScript("""
        const numeric = (col,row,values) => values.map((value,i)=>({col,row:row+i,text:String(value),kind:'number'}));
        await statsDirectGrid.loadWorkbook({name:'Transform fixture',sheets:[{name:'NoTitles',rows:100,columns:8,headerRow:false,cells:[
          ...numeric(0,0,[10,20,30,40]), ...numeric(3,5,[1,3,7,9]),
          {col:1,row:2,text:'gap sentinel',kind:'text'}, {col:6,row:10,text:'end sentinel',kind:'text'}
        ]}]});
        return true;
        """, arguments: [:], in: nil, contentWorld: .page)
        try await wait { try await yes(seed, "statsDirectGrid.analysisSource().name==='Transform fixture / NoTitles'") }
        viewer.status.stringValue = "StatsDirect has not saved \(workbook.lastPathComponent), because that file changed while it was being saved."
        viewer.saveExcel(seed, to: workbook)
        try await wait { !seed.fileBusy && seed.workbookSourceURL == workbook.resolvingSymlinksInPath() }
        try check(viewer.status.stringValue == "Saved " + workbook.lastPathComponent, "a workbook save that succeeds replaces the reason an earlier save failed in the window's status line")
        let saved = try Data(contentsOf: workbook)
        viewer.remove(seed)
        viewer.openExcelURL(workbook)
        try await wait {
            guard let grid = viewer.active, grid.kind == "grid", grid.workbookID != nil,
                  grid.workbookSourceURL == workbook.resolvingSymlinksInPath(), grid.pendingWorkbook == nil else { return false }
            return try await yes(grid, "window.statsDirectGrid?.analysisSource().name==='Transform fixture.xlsx / NoTitles' && statsDirectGrid.csvData().includes('end sentinel')")
        }
        let grid = viewer.active!
        defer { viewer.remove(grid) }
        try check(try await yes(grid, "statsDirectGrid.analysisSource().hasTitle===false"), "the reopened Excel transform fixture has no worksheet headers")
        let original = try await js(grid, "statsDirectGrid.csvData()") as? String
        let report = viewer.makeReport()
        defer { viewer.remove(report) }
        let a = ["x": 0, "y": 0, "width": 1, "height": 4], d = ["x": 3, "y": 5, "width": 1, "height": 4]

        func submit(_ form: Document) async throws {
            try await wait {
                try await yes(form, """
                (() => {
                    const button = document.querySelector('main[data-operation-state=input] form button[type=submit]:enabled');
                    if (!button) return false;
                    button.click();
                    return true;
                })()
                """)
            }
        }
        func text(_ form: Document, _ name: String, _ title: String, _ value: String) async throws {
            var editedToken = ""
            do {
                try await wait {
                    editedToken = try await form.web.callAsyncJavaScript("""
                    const main = document.querySelector('main[data-operation-state=input]');
                    const body = main?.querySelector('form h2')?.closest('.prompt-body');
                    const input = body?.querySelector('input[aria-label=Value]:enabled');
                    if (!input || !body.querySelector('h2').textContent.includes(title)) return null;
                    const token = main.dataset.operationToken;
                    Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(input,value);
                    input.dispatchEvent(new Event('input',{bubbles:true}));
                    return token;
                    """, arguments: ["title": title, "value": value], in: nil, contentWorld: .page) as? String ?? ""
                    return !editedToken.isEmpty
                }
                // Editing a field schedules an engine preview. Wait for its next prompt token and
                // the accepted value before pressing Run, even on a busy WebKit process.
                try await wait {
                    try await form.web.callAsyncJavaScript("""
                    const main = document.querySelector('main[data-operation-state=input]');
                    const field = window.statsDirectOperation?.tutorSnapshot().inputs.find(i => i.name === name);
                    return !!main?.querySelector('form button[type=submit]:enabled') &&
                        main.dataset.operationToken !== editedToken && field?.value === value;
                    """, arguments: ["name": name, "value": value, "editedToken": editedToken], in: nil, contentWorld: .page) as? Bool == true
                }
            } catch {
                let shown = try? await js(form, "document.body.innerText")
                print("Apply Function was waiting for \(title) (\(name)). Visible form:", shown ?? "unavailable")
                throw error
            }
        }

        for scenario in ["forward", "reverse", "replace", "new", "changed", "single", "single-changed"] {
            let reverse = scenario == "reverse", replacing = scenario == "replace", single = scenario.hasPrefix("single")
            let first = reverse ? d : a, last = reverse ? a : d
            _ = try await grid.web.callAsyncJavaScript("""
            statsDirectGrid.selectCells({...last,stack:single?[]:[first]});return true;
            """, arguments: ["first": first, "last": last, "single": single], in: nil, contentWorld: .page)
            viewer.openAnalysisOperation("ApplyFunction", label: "Apply Function", sourceID: grid.id)
            guard let form = viewer.active, form.kind == "operation" else {
                try check(false, "Apply Function opens for separate ranges"); return
            }
            defer { viewer.remove(form) }
            if !single {
                try await wait {
                    try await form.web.callAsyncJavaScript("""
                    const ranges = window.statsDirectOperation?.tutorSnapshot().inputs.find(i => i.name === 'data')?.value?.request?.slices;
                    return ranges?.length === 2 && ranges[0].column === first.x && ranges[0].firstRow === first.y+1 && ranges[0].lastRow === first.y+first.height &&
                        ranges[1].column === last.x && ranges[1].firstRow === last.y+1 && ranges[1].lastRow === last.y+last.height &&
                        document.querySelector('select[name=output-placement]')?.value === 'AfterSelection';
                    """, arguments: ["first": first, "last": last], in: nil, contentWorld: .page) as? Bool == true
                }
                try check(try await yes(form, "['new','AfterSelection','BeforeSelection','ReplaceSelection','LastColumn','FirstColumn'].every(place=>[...document.querySelector('select[name=output-placement]').options].some(o=>o.value===place))"),
                          "Apply Function offers separate areas the places that it offers one range (\(scenario))")
            }
            if scenario == "new" || replacing {
                let place = replacing ? "ReplaceSelection" : "new"
                _ = try await form.web.callAsyncJavaScript("""
                const select=document.querySelector('select[name=output-placement]');select.value=place;
                select.dispatchEvent(new Event('change',{bubbles:true}));return true;
                """, arguments: ["place": place], in: nil, contentWorld: .page)
                try await wait { form.outputPlacement == place }
            }
            let docsBefore = Set(viewer.documents.filter { $0.kind == "grid" }.map(\.id))
            let reportsBefore = report.reportEntries?.count ?? 0
            if !single { try await submit(form) }
            try await text(form, "expression", "Enter an expression", single ? "X1*2" : "X1-X2")
            if scenario == "forward" {
                _ = try await js(grid, "statsDirectGrid.selectCells({x:4,y:0,width:1,height:4});true")
            }
            if scenario == "changed" {
                _ = try await js(grid, "statsDirectGrid.setCellText({col:6,row:10,text:'edited sentinel'});true")
                try await wait { try await yes(grid, "statsDirectGrid.csvData().includes('edited sentinel')") }
            }
            if scenario == "single-changed" {
                // Reliability audit A1: D7 changes from 3 to 30 after the form read D6:D9, so results computed from 3 must not
                // be written beside 30, nor the original columns copied beside them.
                _ = try await js(grid, "statsDirectGrid.setCellText({col:3,row:6,text:'30'});true")
                try await wait { try await yes(grid, "statsDirectGrid.columnValues({columns:[3],first:7,last:7}).columns[0].values[0]==='30'") }
            }
            let sourceBeforeOutput = try await js(grid, "statsDirectGrid.csvData()") as? String
            try await submit(form)
            try await text(form, "new_column_name", "New column name", "Paired difference")
            try await submit(form)
            try await wait { form.completedJobID != nil && report.reportEntries?.count == reportsBefore + 1 }

            let expected = (reverse ? [-9,-17,-23,-31] : [9,17,23,31]).map(String.init).joined(separator: ",")
            if scenario == "new" || scenario == "changed" {
                guard let results = viewer.documents.first(where: { $0.kind == "grid" && !docsBefore.contains($0.id) }) else {
                    try check(false, "Apply Function opened its result on a new worksheet (\(scenario))"); return
                }
                defer { viewer.remove(results) }
                try await wait { try await yes(results, "window.statsDirectGrid?.analysisSource().columns.includes('Paired difference')===true") }
                let values = try await js(results, "statsDirectGrid.columnValues({columns:[0],first:2,last:5}).columns[0].values.join(',')") as? String
                let sourceUnchanged = try await js(grid, "statsDirectGrid.csvData()") as? String == sourceBeforeOutput
                try check(values == expected && sourceUnchanged, "Apply Function keeps the source and places exact values in a new worksheet (\(scenario))")
                if scenario == "changed" {
                    try check(report.reportEntries?.last?.body.contains("The worksheet has changed") == true,
                              "an edit after acquisition explains why Apply Function opened a new worksheet")
                }
            } else if scenario == "single-changed" {
                guard let results = viewer.documents.first(where: { $0.kind == "grid" && !docsBefore.contains($0.id) }) else {
                    try check(false, "Apply Function opened its results in a new worksheet when the source changed after the read"); return
                }
                defer { viewer.remove(results) }
                try await wait { try await yes(results, "window.statsDirectGrid?.analysisSource().columns.includes('Paired difference')===true") }
                let values = try await js(results, "statsDirectGrid.columnValues({columns:[0],first:2,last:5}).columns[0].values.join(',')") as? String
                let width = try await js(results, "statsDirectGrid.analysisSource().columns.length") as? Int
                let sourceUnchanged = try await js(grid, "statsDirectGrid.csvData()") as? String == sourceBeforeOutput
                let body = report.reportEntries?.last?.body ?? ""
                let explained = body.contains("(the worksheet changed after the analysis read it)") && body.contains("without the original columns.")
                try check(values == "2,6,14,18" && width == 1 && sourceUnchanged && explained,
                          "an edit after the one-range read leaves the worksheet as edited and opens the results alone, with the reason (values \(values ?? "none"), width \(width.map(String.init) ?? "none"), unchanged \(sourceUnchanged), explained \(explained))")
                print("PASS: one-range Apply Function refuses to write or copy beside a cell edited after its read (audit A1)")
            } else if single {
                let values = try await js(grid, "statsDirectGrid.columnValues({columns:[4],first:1,last:9}).columns[0].values.join(',')") as? String
                try check(values == ",,,,,2,6,14,18", "one-range Apply Function still writes beside the original data rows on an unheaded worksheet")
            } else {
                // After the last of the selected columns, A and D, in either order of selecting them. In place of them, the one result
                // takes the place of the first alone: D, which was selected too, and what lies between them stay.
                let column = replacing ? 0 : 4, end = replacing ? 6 : 7
                let pasted = try await grid.web.callAsyncJavaScript("""
                const read = (column, first, last) => statsDirectGrid.columnValues({columns:[column], first, last}).columns[0].values;
                const data = read(column, 1, 6);
                return data[0] === 'Paired difference' && data.slice(1,5).join(',') === expected && data[5] === '' &&
                  read(end, 11, 11)[0] === 'end sentinel' && read(1, 3, 3)[0] === 'gap sentinel' && read(3, 6, 9).join(',') === '1,3,7,9' &&
                  (column === 0 || read(0, 1, 4).join(',') === '10,20,30,40');
                """, arguments: ["column": column, "end": end, "expected": expected], in: nil, contentWorld: .page) as? Bool == true
                try check(pasted, "Apply Function writes \(replacing ? "in place of the first selected column alone" : "after the last selected column"), with title row 1 and four exact values (\(scenario))")
            }
            if scenario != "new" {
                viewer.tabs.selectTabViewItem(grid.item)
                guard let appMenu = NSApp.mainMenu, let undo = item(appMenu, "undo") else {
                    try check(false, "Apply Function has the native Undo command"); return
                }
                viewer.editCommand(undo)
                try await wait { try await js(grid, "statsDirectGrid.csvData()") as? String == original }
                try check(true, "one native Undo restores the worksheet, including every shifted cell (\(scenario))")
            }
        }
        // Two results in place of two columns that were selected apart: each takes the place of one, and the columns between them stay
        // (Windows 5.4.19).
        _ = try await grid.web.callAsyncJavaScript("statsDirectGrid.selectCells({...last,stack:[first]});return true;",
                                                   arguments: ["first": a, "last": d], in: nil, contentWorld: .page)
        viewer.openAnalysisOperation("ConvertUnits", label: "Convert Units", sourceID: grid.id)
        let convert = viewer.active!
        try await wait { try await yes(convert, "document.querySelectorAll('.worksheet-slice').length===2 && !!document.querySelector('select[name=output-placement]')") }
        _ = try await js(convert, "(()=>{const select=document.querySelector('select[name=output-placement]');select.value='ReplaceSelection';select.dispatchEvent(new Event('change',{bubbles:true}));return true})()")
        try await wait { convert.outputPlacement == "ReplaceSelection" }
        try await submit(convert)
        try await choose(convert, "Barrels, oil to Gallon (US)")
        try await submit(convert)
        try await wait { convert.completedJobID != nil }
        try await wait { try await yes(grid, "statsDirectGrid.columnValues({columns:[0],first:1,last:1}).columns[0].values[0]!=='A'") }
        let inPlace = try await yes(grid, """
        (()=>{const read = column => statsDirectGrid.columnValues({columns:[column],first:1,last:11}).columns[0].values;
          return read(0).join('|')==='A {Gallon (US)}|420|840|1260|1680||||||' && read(3).join('|')==='D {Gallon (US)}|42|126|294|378||||||'
            && read(1)[2]==='gap sentinel' && read(6)[10]==='end sentinel';})()
        """)
        if !inPlace { print("INFO: the worksheet is", try await js(grid, "statsDirectGrid.csvData()") as? String ?? "unreadable") }
        try check(inPlace, "Convert Units: in place of two columns selected apart, each result takes the place of one and the columns between them stay")
        viewer.remove(convert)
        viewer.tabs.selectTabViewItem(grid.item)
        if let appMenu = NSApp.mainMenu, let undo = item(appMenu, "undo") { viewer.editCommand(undo) }
        try await wait { try await js(grid, "statsDirectGrid.csvData()") as? String == original }
        try check(true, "one Undo brings both replaced columns back")

        // Whole columns on a sheet where another column is longer (Iain, 24 December 2026; Windows 5.4.19): the results end with the data
        // of the selected columns and have * for a missing value among them. Windows filled them with * down to the sheet's last row.
        for (count, expression, expected) in [(1, "X1*2", "2|4|*|8|10||||||"), (2, "X1+X2", "11|22|*|44|*||||||")] {
            let sheet = viewer.newDocument(kind: "grid", title: "Whole columns", url: viewer.root.appendingPathComponent("Grid/index.html"))
            defer { viewer.remove(sheet) }
            try await wait { try await yes(sheet, "!!window.statsDirectGrid") }
            _ = try await sheet.web.callAsyncJavaScript("""
            const columns = [['a',1,2,'',4,5], ['b',10,20,30,40], ['c',1,2,3,4,5,6,7,8,9,10,11]];
            await statsDirectGrid.loadWorkbook({name:'Whole columns',sheets:[{name:'Data',rows:20,columns:5,headerRow:true,
              cells:columns.flatMap((values,col)=>values.map((value,row)=>({col,row,text:String(value),kind:row?'number':'text'}))).filter(cell=>cell.text!=='')}]});
            return true;
            """, arguments: [:], in: nil, contentWorld: .page)
            try await wait { try await yes(sheet, "statsDirectGrid.analysisSource().columns.length>=3") }
            viewer.tabs.selectTabViewItem(sheet.item)
            _ = try await js(sheet, "statsDirectGrid.selectColumns([[0,\(count)]]);true")
            viewer.openAnalysisOperation("ApplyFunction", label: "Apply Function", sourceID: sheet.id)
            let form = viewer.active!
            defer { viewer.remove(form) }
            try await text(form, "expression", "Enter an expression", expression)
            try await submit(form)
            try await text(form, "new_column_name", "New column name", "Result")
            try await submit(form)
            try await wait { form.completedJobID != nil }
            let read = "statsDirectGrid.columnValues({columns:[\(count)],first:1,last:12}).columns[0].values.join('|')"
            try await wait { (try await js(sheet, read) as? String)?.hasPrefix("Result|") == true }
            let written = try await js(sheet, read) as? String
            try check(written == "Result|" + expected, "whole columns with a longer one beside them: the results end with the data, with * for a missing value among them (\(expression): \(written ?? "unreadable"))")
        }

        // Reliability audit A1, Codex's retest of 19 Dec 2026: Start another run refreshes the form's source while a run is under
        // way. The run read First; the form then shows Second, unedited like First (the same version in the same workbook
        // revision). The results belong to First: written beside First's Weight column, Second left alone. In a new worksheet
        // they open alone, as the form's source no longer describes the sheet read. Unswitched (the control), the new worksheet
        // holds the original column beside the results.
        for run in ["after", "new-switched", "new-control"] {
            let switched = run != "new-control", toNew = run != "after"
            let two = viewer.newDocument(kind: "grid", title: "Two sheets", url: viewer.root.appendingPathComponent("Grid/index.html"))
            defer { viewer.remove(two) }
            try await wait { try await yes(two, "!!window.statsDirectGrid") }
            _ = try await two.web.callAsyncJavaScript("""
            const weights = values => [{col:0,row:0,text:'Weight',kind:'text'}, ...values.map((v,i)=>({col:0,row:i+1,text:String(v),kind:'number'}))];
            await statsDirectGrid.loadWorkbook({name:'Two sheets',sheets:[{name:'First',rows:4,columns:2,headerRow:true,cells:weights([2,5,3])},{name:'Second',rows:4,columns:2,headerRow:true,cells:weights([9,8,7])}]});
            return true;
            """, arguments: [:], in: nil, contentWorld: .page)
            try await wait { try await yes(two, "statsDirectGrid.analysisSource().sheetName==='First' && document.querySelectorAll('.sheetbar [role=tab]').length===2") }
            viewer.tabs.selectTabViewItem(two.item)
            _ = try await js(two, "statsDirectGrid.selectCells({x:0,y:1,width:1,height:3,stack:[]});true")
            viewer.openAnalysisOperation("ApplyFunction", label: "Apply Function", sourceID: two.id)
            guard let form = viewer.active, form.kind == "operation" else { try check(false, "Apply Function opens on First (\(run))"); return }
            defer { form.repeatAnalysis = false; viewer.remove(form) }
            if toNew {
                try await wait { try await yes(form, "!!document.querySelector('select[name=output-placement] option[value=new]')") }
                _ = try await js(form, """
                (()=>{const select=document.querySelector('select[name=output-placement]');select.value='new';
                  select.dispatchEvent(new Event('change',{bubbles:true}));return true;})()
                """)
                try await wait { form.outputPlacement == "new" }
            }
            let docsBefore = Set(viewer.documents.filter { $0.kind == "grid" }.map(\.id))
            let reportsBefore = report.reportEntries?.count ?? 0
            try await text(form, "expression", "Enter an expression", "X1*2")
            if switched {
                // As a user would: tick Start another run, show Second with its own Weight cells selected, return to the form.
                form.repeatAnalysis = true
                viewer.tabs.selectTabViewItem(two.item)
                _ = try await js(two, "document.querySelectorAll('.sheetbar [role=tab]')[1].click();true")
                try await wait { try await yes(two, "statsDirectGrid.analysisSource().sheetName==='Second'") }
                _ = try await js(two, "statsDirectGrid.selectCells({x:0,y:1,width:1,height:3,stack:[]});true")
                viewer.tabs.selectTabViewItem(form.item)
                try await wait { form.operationSourceSnapshot?["sheetName"] as? String == "Second" }
            }
            try await submit(form)
            try await text(form, "new_column_name", "New column name", "Double")
            try await submit(form)
            try await wait { report.reportEntries?.count == reportsBefore + 1 }
            form.repeatAnalysis = false
            let sheets = try await js(two, "[0,1].map(i=>statsDirectGrid.columnValues({sheet:i,sheetName:['First','Second'][i],columns:[0,1],first:1,last:4}).columns.map(c=>c.values.join(',')).join(' | ')).join(' || ')") as? String ?? ""
            let body = report.reportEntries?.last?.body ?? ""
            if toNew {
                guard let results = viewer.documents.first(where: { $0.kind == "grid" && !docsBefore.contains($0.id) }) else {
                    try check(false, "Apply Function opened its results in a new worksheet (\(run))"); return
                }
                defer { viewer.remove(results) }
                try await wait { try await yes(results, "window.statsDirectGrid?.analysisSource().columns.includes('Double')===true") }
                let opened = try await js(results, "(()=>{const s=statsDirectGrid.analysisSource();return s.columns.map((t,i)=>statsDirectGrid.columnValues({columns:[i],first:1,last:4}).columns[0].values.join(',')).join(' | ');})()") as? String ?? ""
                let alone = run == "new-switched"
                let expected = alone ? "Double,4,10,6" : "Weight,2,5,3 | Double,4,10,6"
                let reason = !alone || body.contains("without the original columns. The form now shows a different worksheet from the one the analysis read.")
                try check(opened == expected && sheets == "Weight,2,5,3 | ,,, || Weight,9,8,7 | ,,," && reason,
                          "Apply Function's new worksheet after a read of First (\(run)): opened \(opened), sheets \(sheets), reason given \(reason)")
            } else {
                try check(sheets == "Weight,2,5,3 | Double,4,10,6 || Weight,9,8,7 | ,,," && body.contains("in worksheet First"),
                          "Apply Function writes First's results into First after the form moved to Second (sheets \(sheets))")
            }
            print("PASS: Apply Function keeps a run's results with the sheet it read when Start another run refreshes the form (audit A1, \(run))")
        }
        // Reliability audit D2, Codex's retest of 690c4451: a result that a full report refuses ends the run there. Start another run does
        // not begin again, and the source worksheet keeps its selection; with room, the result goes in and the next run begins as before.
        do {
            let source = viewer.newDocument(kind: "grid", title: "Full report source", url: viewer.root.appendingPathComponent("Grid/index.html"))
            defer { viewer.remove(source) }
            try await wait { try await yes(source, "!!window.statsDirectGrid") }
            _ = try await source.web.callAsyncJavaScript("""
            await statsDirectGrid.loadWorkbook({name:'Full report source',sheets:[{name:'Data',rows:4,columns:2,headerRow:true,cells:[{col:0,row:0,text:'Weight',kind:'text'},{col:0,row:1,text:'2',kind:'number'},{col:0,row:2,text:'5',kind:'number'},{col:0,row:3,text:'3',kind:'number'}]}]});
            return true;
            """, arguments: [:], in: nil, contentWorld: .page)
            try await wait { try await yes(source, "statsDirectGrid.analysisSource().sheetName==='Data'") }
            viewer.tabs.selectTabViewItem(source.item)
            _ = try await js(source, "statsDirectGrid.selectCells({x:0,y:1,width:1,height:3,stack:[]});true")
            // The grid draws again after a selection and installs statsDirectGrid afresh, so these checks read the grid's own state
            // (Codex's note on round 10): A2:A4 is one rectangle, column 0 with rows 2 to 4; cleared, there is no selection or slice.
            let selected = "(()=>{const s=statsDirectGrid.analysisSource();return s.selection.length===1&&s.selection[0]===0&&s.range?.first===2&&s.range?.last===4;})()"
            let cleared = "(()=>{const s=statsDirectGrid.analysisSource();return !s.slices&&!s.selection.length;})()"
            try await wait { try await yes(source, selected) }
            viewer.openAnalysisOperation("ApplyFunction", label: "Apply Function", sourceID: source.id)
            guard let form = viewer.active, form.kind == "operation" else { try check(false, "Apply Function opens for the full-report check"); return }
            defer { form.repeatAnalysis = false; viewer.remove(form) }
            try await wait { try await yes(form, "!!document.querySelector('select[name=output-placement]')") }
            let kept = report.reportEntries ?? []
            defer { report.reportEntries = kept; viewer.renderReport(report) }
            func filler(_ count: Int) -> [ReportEntry] {
                (0..<count).map { ReportEntry(id: "d2-repeat-filler-\($0)", title: "Filler", operation: "", body: "<p>Filler</p>", record: nil) }
            }
            report.reportEntries = kept + filler(10_000 - kept.count)
            viewer.activeReportID = report.id
            form.repeatAnalysis = true
            viewer.finishOperationReport(form, ["html": "<p>Refused result</p>"], frames: [], note: nil)
            try await Task.sleep(nanoseconds: 1_000_000_000)
            let keptSelection = try await yes(source, selected)
            try check(report.reportEntries?.count == 10_000 && !(report.reportEntries ?? []).contains { $0.body.contains("Refused result") } && keptSelection
                      && form.repeatAnalysis && viewer.active === form,
                      "A result a full report refuses ends the run, with no further run and the source's selection (A2:A4) kept: \(report.reportEntries?.count ?? 0) sections, selection kept \(keptSelection)")
            report.reportEntries = kept + filler(9_999 - kept.count)
            viewer.finishOperationReport(form, ["html": "<p>Accepted result</p>"], frames: [], note: nil)
            // Start another run clears the source's selection for the next run and brings the form to the front. Bounded, and on a
            // timeout the check says what was in front and what the grid held.
            var repeated = false
            for _ in 0..<200 where !repeated {
                repeated = try await yes(source, cleared) && viewer.active === form
                if !repeated { try await Task.sleep(nanoseconds: 100_000_000) }
            }
            form.repeatAnalysis = false
            let gridState = try await js(source, "JSON.stringify(statsDirectGrid.analysisSource())") as? String ?? ""
            try check(repeated && report.reportEntries?.count == 10_000 && report.reportEntries?.last?.body.contains("Accepted result") == true,
                      "With room for one more, the result goes in and Start another run goes on to the next run: \(report.reportEntries?.count ?? 0) sections, in front \(viewer.active?.kind ?? "nothing") '\(viewer.active?.title ?? "")', form in front \(viewer.active === form), grid \(gridState.prefix(400))")
            print("PASS: reliability audit D2 (Codex's retest of 690c4451): a result a full report refuses ends the run there, with no further run and the source worksheet's selection kept; with room, the result goes in and Start another run begins the next run")
        }
        try check(try Data(contentsOf: workbook) == saved, "Apply Function did not alter the saved XLSX before Save")
    }
}

/// A snapshot upload as the page makes one, for reliability audit C4.
final class StandInSnapshotUpload: NSObject, WKURLSchemeTask {
    let request: URLRequest
    var events: [String] = []
    var data = Data()
    init(body: Data) {
        var request = URLRequest(url: URL(string: SnapshotStore.scheme + "://blob/")!)
        request.httpMethod = "POST"; request.httpBody = body
        self.request = request
    }
    func didReceive(_ response: URLResponse) { events.append("response") }
    func didReceive(_ data: Data) { events.append("data"); self.data.append(data) }
    func didFinish() { events.append("finish") }
    func didFailWithError(_ error: Error) { events.append("fail") }
}

extension AnalysisWorkflowTests {
    /// Formulas in a new worksheet that was never saved (Mac 1.4.0). The numbers and the formulas go in by real key events. Their
    /// results are there at once, also in the worksheet that Recover Worksheet brings back, and an analysis takes them.
    @MainActor static func worksheetFormulas(_ viewer: Viewer) async throws {
        let codes: [Character: UInt16] = ["D": 2, "\t": 48, "0": 29, "1": 18, "2": 19, "3": 20, "4": 21, "5": 23, "6": 22, "7": 26, "8": 28, "9": 25, "=": 24, "*": 28, "A": 0,
            "\r": 36, "\u{F700}": 126, "\u{F703}": 124]
        func press(_ grid: Document, _ keys: String, pause: UInt64 = 40) async throws {
            viewer.window.makeKeyAndOrderFront(nil); viewer.window.makeFirstResponder(grid.web)
            for key in keys {
                let arrow = key == "\u{F700}" || key == "\u{F703}", shifted = "*AD".contains(key)
                let flags: NSEvent.ModifierFlags = arrow ? [.function, .numericPad] : shifted ? .shift : []
                for type in [NSEvent.EventType.keyDown, .keyUp] {
                    viewer.window.sendEvent(NSEvent.keyEvent(with: type, location: .zero, modifierFlags: flags, timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: viewer.window.windowNumber,
                        context: nil, characters: String(key), charactersIgnoringModifiers: String(key), isARepeat: false, keyCode: codes[key]!)!)
                }
                if pause > 0 { try await Task.sleep(nanoseconds: pause * 1_000_000) }
            }
        }
        /// Keys that come faster than the page can take them, from cell (x, y) on. The page is at work for 60 of every 70 ms. `click` selects the cell by the mouse.
        func hurried(_ grid: Document, _ x: Int, _ y: Int, _ keys: String, click: Bool = false) async throws {
            _ = try await js(grid, "statsDirectGrid.selectCells({x:\(click ? 0 : x),y:\(y),width:1,height:1});document.querySelector('.canvas canvas').focus();window.typedKeys=0;" +
                "window.countKeys??=()=>{window.typedKeys++};addEventListener('keydown',window.countKeys,true);" +
                "window.atWork=setInterval(()=>{const end=performance.now()+60;while(performance.now()<end);},70);true")
            if click {
                let place = try await js(grid, "(()=>{const r=document.querySelector('.canvas canvas').getBoundingClientRect();return [r.left+48+\(x)*178+60,r.top+36+\(y)*29+14]})()") as? [Double] ?? [0, 0]
                let location = grid.web.convert(NSPoint(x: place[0], y: grid.web.isFlipped ? place[1] : grid.web.bounds.height - place[1]), to: nil)
                for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
                    viewer.window.sendEvent(NSEvent.mouseEvent(with: type, location: location, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: viewer.window.windowNumber,
                        context: nil, eventNumber: 0, clickCount: 1, pressure: type == .leftMouseDown ? 1 : 0)!)
                }
            }
            try await press(grid, keys, pause: 0)
            // Reading the cells ends an open entry, so nothing is read before the page has taken every key.
            try await wait { (try await js(grid, "window.typedKeys") as? Int ?? 0) >= keys.count }
            _ = try await js(grid, "clearInterval(window.atWork);removeEventListener('keydown',window.countKeys,true);true")
        }
        func column(_ grid: Document, _ index: Int, _ rows: Int) async throws -> String {
            try await js(grid, "(()=>{try{return statsDirectGrid.columnValues({columns:[\(index)],first:1,last:\(rows)}).columns[0].values.join(' ')}catch(error){return String(error.message)}})()") as? String ?? ""
        }
        func shows(_ grid: Document, _ index: Int, _ expected: String, _ message: String) async throws {
            let rows = expected.split(separator: " ").count, end = Date().addingTimeInterval(15)
            var seen = ""
            repeat { try await Task.sleep(nanoseconds: 50_000_000); seen = try await column(grid, index, rows) } while seen != expected && Date() < end
            try check(seen == expected, message + (seen == expected ? "" : " (wanted \(expected), found \(seen))"))
        }

        viewer.newWorksheet()
        guard let grid = viewer.active, grid.kind == "grid" else { try check(false, "a new worksheet opens"); return }
        try await wait { try await yes(grid, "!!document.querySelector('.canvas canvas') && window.statsDirectGrid?.analysisSource().name.endsWith(' / Sheet 1')") }
        try check(grid.workbookID == nil && grid.openedFileURL == nil, "the new worksheet has no file")
        viewer.window.makeKeyAndOrderFront(nil); viewer.window.makeFirstResponder(grid.web)
        _ = try await js(grid, "statsDirectGrid.selectCells({x:0,y:0,width:1,height:1});document.querySelector('.canvas canvas').focus();true")
        try await press(grid, "12\r15\r21\r8\r")
        try await shows(grid, 0, "12 15 21 8", "numbers typed in a new worksheet")
        try await press(grid, "\u{F700}\u{F700}\u{F700}\u{F700}\u{F703}=A1*2\r")
        try await shows(grid, 1, "24", "=A1*2 typed in a worksheet that was never saved shows its result")
        try await press(grid, "=A2*2\r=A3*2\r=A4*2\r")
        try await shows(grid, 1, "24 30 42 16", "formulas typed one below the other show their results")

        // A cell, its editor and the focus once changed hands in later steps of the page, and a key that came before them was lost: 15 became 5.
        let many = (101...140).map(String.init)
        try await hurried(grid, 3, 0, many.joined(separator: "\r") + "\r")
        try await shows(grid, 3, many.joined(separator: " "), "forty numbers typed without a pause keep every digit, also where the worksheet scrolls")
        try await hurried(grid, 4, 0, "=D1*2\r=D2*2\r=D3*2\r")
        try await shows(grid, 4, "202 204 206", "formulas typed without a pause keep every character")
        try await hurried(grid, 5, 0, "12\t34\t56\r")
        for (index, value) in [(5, "12"), (6, "34"), (7, "56")] { try await shows(grid, index, value, "\(value), typed with Tab and without a pause, keeps its digits") }
        try await hurried(grid, 2, 1, "987\r", click: true)
        try check(try await js(grid, "statsDirectGrid.columnValues({columns:[2],first:2,last:2}).columns[0].values.join()") as? String == "987", "a number typed straight after a click keeps its digits")
        // React would draw what the app selects in a later step of the page, and a key that came before it went to the cell of before.
        try check(try await js(grid, "(()=>{const at=()=>document.querySelector('label[for=cellValue]').textContent,seen=[];statsDirectGrid.selectCells({x:6,y:3,width:1,height:1});seen.push(at());" +
            "statsDirectGrid.worksheetCommand('goToCell',{address:'H2'});seen.push(at());statsDirectGrid.editCommand('selectAll');seen.push(at());return seen.join(' ')})()") as? String == "G4 H2 A1",
            "a cell that the app selects is shown before the next key can come")

        guard grid.web.responds(to: NSSelectorFromString("_webProcessIdentifier")), let pid = grid.web.value(forKey: "_webProcessIdentifier") as? NSNumber, pid.int32Value > 1 else {
            try check(false, "WebKit gives the number of this worksheet's own renderer"); return
        }
        try check(kill(pid.int32Value, SIGKILL) == 0, "ended the renderer of the worksheet with typed formulas by its own number")
        try await wait { grid.gridUnavailable }
        let recover = grid.item.view?.subviews.compactMap { $0 as? NSButton }.first { $0.title == "Recover Worksheet" }
        try check(recover != nil, "the stopped worksheet offers Recover Worksheet")
        recover?.performClick(nil)
        try await wait {
            guard let next = viewer.active, next !== grid, next.kind == "grid", next.recoveredCopy, next.recoveryParent == nil, next.pendingWorkbook == nil else { return false }
            return try await yes(next, "!!document.querySelector('.canvas canvas')")
        }
        let recovered = viewer.active!
        try await shows(recovered, 1, "24 30 42 16", "the recovered worksheet has the results of its formulas")
        viewer.window.makeKeyAndOrderFront(nil); viewer.window.makeFirstResponder(recovered.web)
        _ = try await js(recovered, "statsDirectGrid.selectCells({x:0,y:0,width:1,height:1});document.querySelector('.canvas canvas').focus();true")
        try await press(recovered, "20\r")
        try await shows(recovered, 1, "40 30 42 16", "a number typed after the recovery changes the formula that reads it")

        // Typed as a person types: the next digit comes when the value field has opened for the first.
        _ = try await js(recovered, "statsDirectGrid.selectCells({x:1,y:3,width:1,height:1});document.querySelector('.canvas canvas').focus();true")
        try await press(recovered, "7")
        try await wait { try await yes(recovered, "document.activeElement?.id==='cellValue' && document.activeElement.value==='7'") }
        try await Task.sleep(nanoseconds: 300_000_000)
        try await press(recovered, "8\r")
        try await shows(recovered, 1, "40 30 42 78", "78 typed digit by digit over a formula takes its place")
        _ = try await js(recovered, "statsDirectGrid.undo();true")
        try await shows(recovered, 1, "40 30 42 16", "one Undo brings the formula back")

        // (What is open stays open until the end, so that a failure can be described.)
        let report = viewer.makeReport(), results = report.reportEntries?.count ?? 0
        viewer.tabs.selectTabViewItem(recovered.item)
        _ = try await js(recovered, "statsDirectGrid.selectCells({x:1,y:0,width:1,height:4});true")
        viewer.openAnalysisOperation("UnivariateSummary", label: "Univariate Summary", sourceID: recovered.id)
        let summary = viewer.active!
        let go = "document.querySelector('main[data-operation-state=input] form button[type=submit]:not(:disabled)')"
        // The form asks for the column, unless the selection has answered that, and for what to calculate.
        try await wait {
            if report.reportEntries?.count == results + 1 { return true }
            if try await yes(summary, "!!" + go) { _ = try await js(summary, go + ".click();true") }
            return false
        }
        let text = (report.reportEntries?.last?.body ?? "").replacingOccurrences(of: "<[^>]+>|&nbsp;", with: " ", options: .regularExpression).split(whereSeparator: { $0.isWhitespace }).joined(separator: " ")
        let missing = ["Valid data 4", "Sum 128", "Mean 32"].filter { !text.contains($0) }
        try check(missing.isEmpty, "Univariate Summary takes the results of the four formulas: sum 128, mean 32" + (missing.isEmpty ? "" : " (not found: \(missing.joined(separator: ", ")) in \(text.prefix(500)))"))

        // A form that reads the worksheet again, as when its calculation ends, leaves the number that somebody is typing alone.
        viewer.tabs.selectTabViewItem(recovered.item)
        _ = try await js(recovered, "statsDirectGrid.selectCells({x:2,y:0,width:1,height:1});document.querySelector('.canvas canvas').focus();true")
        try await press(recovered, "13")
        var refreshed = false
        viewer.refreshOperationSource(summary) { refreshed = true }
        try await wait { refreshed }
        try await press(recovered, "8\r")
        try await shows(recovered, 2, "138", "a number typed while a form reads the worksheet keeps all its digits")
        for doc in [summary, report, recovered] { viewer.remove(doc) }
    }
}
