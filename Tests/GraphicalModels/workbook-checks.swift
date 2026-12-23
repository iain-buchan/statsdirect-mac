import AppKit
import WebKit

extension GraphicalChecks {
    // Only read prepared, synthetic fixtures. All XLSX writes go to a new directory.
    static func workbookChecks(_ v: Viewer, _ path: String) async throws {
        let files = FileManager.default
        let source = URL(fileURLWithPath:path, isDirectory:true)
        let destination = source.appendingPathComponent("result-\(UUID().uuidString)", isDirectory:true)
        try files.createDirectory(at:destination,withIntermediateDirectories:false)
        print("Workbook results \(destination.path)"); fflush(stdout)
        let fixtures = Bundle.main.resourceURL!.appendingPathComponent("GraphicalFixtures")
        let common = try String(contentsOf:fixtures.appendingPathComponent("ui-common.js"),encoding:.utf8)
        let test = try String(contentsOf:fixtures.appendingPathComponent("ui-workbook.js"),encoding:.utf8)
        func exercise(_ editor: GraphicalModelsEditor, _ route: String) async throws {
            let switching = ["switch", "switch-failed", "switch-update", "switch-dirty", "saved-switch",
                             "switch-keyboard", "switch-escape", "switch-restored"].contains(route)
            let body = switching ? try String(contentsOf:fixtures.appendingPathComponent("ui-switch.js"),encoding:.utf8) : test
            let values = try await editor.web.callAsyncJavaScript(common+"\n"+body+"\nreturn passed;",
                arguments:["route":route],in:nil,contentWorld:.page)
            guard let results = values as? [String], !results.isEmpty else { throw failure("No checks for "+route) }
            for name in results { try check(true,route+" "+name) }
        }
        // Send only to this test window's focused WebKit view. Never post to
        // the system or whichever app or window happens to be in front.
        func press(_ editor:GraphicalModelsEditor, _ key:String, _ code:UInt16) throws {
            guard let window=editor.window, let target=window.firstResponder as? NSView,
                  target === editor.web || target.isDescendant(of:editor.web) else {
                throw failure("The diagram editor does not have keyboard focus")
            }
            for type in [NSEvent.EventType.keyDown,.keyUp] {
                guard let event=NSEvent.keyEvent(with:type,location:.zero,modifierFlags:[],
                        timestamp:ProcessInfo.processInfo.systemUptime,windowNumber:window.windowNumber,
                        context:nil,characters:key,charactersIgnoringModifiers:key,isARepeat:false,keyCode:code)
                else { throw failure("Could not make editor key event") }
                if type == .keyDown { target.keyDown(with:event) } else { target.keyUp(with:event) }
            }
        }
        func capture(_ editor:GraphicalModelsEditor, _ route:String) async throws {
            let image = try await editor.web.takeSnapshot(configuration:nil)
            guard let bytes=image.tiffRepresentation,let data=NSBitmapImageRep(data:bytes)?.representation(using:.png,properties:[:])
            else { throw failure("Missing image") }
            try data.write(to:destination.appendingPathComponent(route+".png"))
        }
        func save(_ doc: Document,_ name: String) async throws {
            let file=destination.appendingPathComponent(name+".xlsx")
            var done=false
            v.saveExcel(doc,to:file) {done=true}
            try await wait("native Excel save "+name) {
                if let sheet=v.window.attachedSheet {throw failure("Unexpected sheet during save: \(sheet.title)")}
                if !done && !doc.fileBusy && !doc.preparingGraphicalSave {
                    let notice=try await v.graphicalModels?.web.evaluateJavaScript("document.getElementById('notice').textContent")
                    throw failure("Save stopped: \(String(describing: notice))")
                }
                return done
            }
            try check(!doc.gridDirty && files.fileExists(atPath:file.path),"Saved "+name+" through the native Excel writer")
        }
        let excelSheets = ["excel-cell":"Study", "excel-mac":"Study amended", "excel-win":"Study revised",
                           "excel-heading":"Study revised", "excel-deleted":"Study amended"]
        func checkExcelGrid(_ doc: Document, _ route: String, _ name: String, _ sheet: String) async throws {
            try check(doc.hasGraphicalModels && doc.graphicalModelsWarning == nil,
                      route+" recognises the workbook model library without warnings")
            // Inspect the synthetic cells directly in the worksheet, independently of the
            // saved diagram's heading snapshots. No observations go to the editor.
            let inserted = name != "excel-cell"
            let columns = inserted ? "[0,1,2,3,4,5]" : "[0,1,2,3,4]"
            let values = try await js(doc.web, """
                return statsDirectGrid.columnValues({sheet:0,sheetName:'\(sheet)',columns:\(columns),first:1,last:3})
                    .columns.map(c=>c.values);
                """) as? [[String]]
            var headings = ["Prior score","Coaching","Practice","Exam score","Survey reply"]
            if name == "excel-heading" { headings[2] = "Practice hours" }
            if inserted { headings.insert("",at:2) }
            guard let values, values.count == headings.count, values.allSatisfy({ $0.count == 3 }) else {
                throw failure(route+" missing worksheet cells")
            }
            try check(values.map { $0[0] } == headings,route+" has the expected headings on "+sheet)
            if name == "excel-deleted" {
                try check(values[2].allSatisfy { $0.isEmpty } && values[3][2].isEmpty,
                          route+" has the recreated Practice heading at D1 and a blank D3")
            } else if inserted {
                try check(values[2].allSatisfy { $0.isEmpty } && Double(values[3][2]) == 3,
                          route+" has a blank inserted column C and the original Practice value in D3")
            } else {
                try check(Double(values[2][2]) == 187.25,route+" retains Excel's C3 edit to 187.25")
            }
            if name == "excel-win" || name == "excel-heading" {
                try check(Double(values[0][1]) == 43,route+" retains Excel's A2 edit to 43")
            }
        }
        for raw in try String(contentsOf:source.appendingPathComponent("cases.txt"),encoding:.utf8).split(separator:"\n") {
            let route=String(raw)
            let name=route.hasPrefix("saved-") ? String(route.dropFirst(6)) : route
            print("Loading "+route); fflush(stdout)
            let doc: Document
            if route=="create" {
                v.showGraphicalModels()
                try await wait("empty editor") { v.graphicalModels?.ready == true }
                guard let editor=v.graphicalModels else {throw failure("No editor")}
                try await exercise(editor,route)
                // The example's workbook opens behind the diagram that asked for it.
                guard editor.inFront, let created=v.documents.first(where:{$0.kind=="grid"}) else {throw failure("No sample workbook behind the diagram")}
                doc=created
                try check(doc.hasGraphicalModels && doc.gridDirty && doc.workbookID == nil,"Attached a model before the first Excel save")
                let csv=try await js(doc.web,"return window.statsDirectGrid.csvSnapshot()") as? [String:Any]
                try check(csv?["canSaveDocument"] as? Bool == false,"CSV can export data without marking the new model saved")
                for current in [true,false] {
                    let r=try await js(doc.web,"return await window.statsDirectGrid.rDataSnapshot(\(current))") as? [String:Any]
                    guard let id=r?["id"] as? String else { throw failure("Missing R snapshot") }
                    SnapshotStore.shared.forget(id)
                    try check(r?["canSaveDocument"] as? Bool == false && doc.gridDirty,"R export keeps the new model dirty, current sheet only = \(current)")
                }
                // Save in workbook is one step, as on Windows: the diagram's edits go into the workbook, then the workbook's own save opens.
                let third="JSON.parse(statsDirectDAG.encode()).nodes[2]"
                let was=try await js(editor.web,"return \(third).label") as? String ?? ""
                func rename(_ label:String) async throws {
                    let quoted=String(data:try JSONEncoder().encode(label),encoding:.utf8) ?? "''"
                    _ = try await js(editor.web,"""
                        const id=\(third).id, by=n=>document.getElementById(n);
                        const set=(n,v)=>{by(n).value=v;by(n).dispatchEvent(new Event('change',{bubbles:true}));};
                        by('variable').click();set('selected',id);set('label',\(quoted));return true;
                        """)
                }
                try await rename("Pressed save")
                try await wait("an unsaved diagram edit") {editor.hasUnsavedDiagram(in:doc)}
                _ = try await js(editor.web,"document.getElementById('saveBook').click();return true;")
                try await wait("the workbook's save panel") {v.window.attachedSheet is NSSavePanel}
                let panel=v.window.attachedSheet as? NSSavePanel
                let named=panel?.nameFieldStringValue.hasSuffix(".xlsx") == true
                let stored = !editor.hasUnsavedDiagram(in:doc) && doc.gridDirty && editor.inFront
                panel?.cancel(nil)
                try await wait("save panel closed") {v.window.attachedSheet == nil}
                let kept=try await js(editor.web,"return statsDirectDAG.stored() && \(third).label==='Pressed save'") as? Bool == true
                try check(named && stored && kept,"Save in workbook puts the diagram's edits into the workbook and asks for the workbook's file name over the diagram, in one step")
                let routed=try await saveRouting(editor)
                try check(routed=="saveBook,save","With a workbook to take the diagram, Save goes into the workbook and Save As keeps a JSON copy, as on Windows")
                try await rename(was)
                try await wait("the earlier name, unsaved") {editor.hasUnsavedDiagram(in:doc)}
                _ = try await js(editor.web,"await statsDirectDAG.keep();return true;")
                try await wait("the diagram stored as before") {!editor.hasUnsavedDiagram(in:doc)}
            } else {
                let input=["repair":"Coaching study","switch":"trial","switch-keyboard":"trial"][route] ?? route
                let file=(route.hasPrefix("saved-") ? destination : source).appendingPathComponent(input+".xlsx")
                guard files.fileExists(atPath:file.path) else { throw failure("Missing fixture "+route) }
                doc=try await load(v,file)
                if let sheet=excelSheets[name] { try await checkExcelGrid(doc,route,name,sheet) }
                if route == "excel-stripped" {
                    try check(doc.graphicalModelsWarning?.contains("missing") == true &&
                              !doc.hasGraphicalModels && v.graphicalModels == nil,
                              "Missing custom XML with orphaned names warns and opens no diagram")
                    let heading = try await js(doc.web, """
                        return statsDirectGrid.columnValues({sheet:0,sheetName:'Study amended',columns:[3],first:1,last:1}).columns[0].values[0]
                        """)
                    try check(heading as? String == "Practice","Worksheet remains readable after custom XML removal")
                    v.remove(doc)
                    continue
                }
                if ["bad-id","duplicate-id"].contains(route) {
                    try check(doc.graphicalModelsWarning != nil && v.graphicalModels == nil,route+" warns without installing an invalid model")
                    v.remove(doc)
                    continue
                }
                try await wait("automatic editor") { v.graphicalModels?.ready == true }
                guard let editor=v.graphicalModels else { throw failure("No editor") }
                try await wait("local editor bridge") { try await js(editor.web,"return !!window.statsDirectDAG") as? Bool==true }
                // A workbook that holds a diagram opens with the Graphical models tab behind it.
                let behind = v.active === doc && editor.document != nil && !editor.inFront
                try check(behind, route+" opens with the Graphical models tab behind its workbook, which stays in front")
                // The keyboard reaches the diagram once its tab is chosen.
                if route=="switch-keyboard" {
                    editor.show()
                    // The tab coming to the front refreshes the workbook list, and the selector waits while it does. The first call
                    // lets that refresh start; the key is typed once it has finished.
                    _ = try await js(editor.web,"return true")
                    try await wait("the workbook list refreshed") {
                        try await js(editor.web,"return !document.getElementById('diagrams').disabled&&!document.getElementById('refresh').disabled") as? Bool == true
                    }
                }
                try await exercise(editor,route)
                if route=="switch" {
                    try check(!doc.gridDirty && !editor.hasUnsavedDiagram(in:doc),
                              "Clean switches, Cancel and Discard leave the stored workbook unchanged")
                    let revision=doc.gridVersion
                    do {
                        // Decline an update through the real busy-document guard.
                        doc.fileBusy=true
                        defer { doc.fileBusy=false }
                        try await exercise(editor,"switch-failed")
                    }
                    try check(!doc.gridDirty && doc.gridVersion==revision && editor.hasUnsavedDiagram(in:doc),
                              "Refused update leaves the workbook unchanged and the original diagram dirty")
                    try await exercise(editor,"switch-update")
                    try check(doc.gridDirty && doc.gridVersion==revision+1 && !editor.hasUnsavedDiagram(in:doc),
                              "Update commits once to the workbook and opens a clean diagram")
                    try await exercise(editor,"switch-dirty")
                    try check(doc.gridDirty && doc.gridVersion==revision+1 && !editor.hasUnsavedDiagram(in:doc),
                              "Changing clean diagrams in a dirty workbook does not store another copy")
                }
                if route=="switch-keyboard" {
                    try press(editor,"2",19)
                    try await exercise(editor,"switch-escape")
                    try press(editor,"\u{1b}",53)
                    try await exercise(editor,"switch-restored")
                }
                if ["windows-return","saved-create","trial","excel-win","excel-mac","excel-deleted"].contains(route) {
                    try await capture(editor,route)
                }
            }
            if excelSheets[route] != nil || ["windows-origin","multiple","create","repair","broken","mac-origin","moved","letters","renamed","switch"].contains(route) {
                if excelSheets[route] != nil || route=="windows-origin" || route=="repair" {
                    try await wait("dirty diagram in its own document") {v.graphicalModels?.hasUnsavedDiagram(in:doc) == true}
                    try check(!doc.gridDirty,"An uncommitted diagram edit alone requires a save before workbook close")
                }
                try await save(doc,"saved-"+route)
                if route=="mac-origin" {try await save(doc,"saved-"+route)}
            }
            if route=="trial", let editor=v.graphicalModels {
                func openNext(_ name:String) async throws -> Document {
                    v.openExcelURL(source.appendingPathComponent(name))
                    try await wait("additional workbook "+name) {
                        guard let item=v.active, item.workbookName==name else {return false}
                        return item.gridPageReady && !item.gridUnavailable && item.pendingWorkbook==nil && !item.web.isLoading
                    }
                    guard let next=v.active else { throw failure("Missing new workbook") }
                    return next
                }
                let second=try await openNext("mac-origin.xlsx")
                try check(editor===v.graphicalModels,"An existing clean editor is reused")
                try await exercise(editor,"refresh-race")
                try await exercise(editor,"switch-to-new")
                let third=try await openNext("windows-origin.xlsx")
                try await exercise(editor,"keep-unsaved")
                try check(editor.hasUnsavedDiagram(in:second) && !editor.hasUnsavedDiagram(in:third),"Unsaved work belongs to the original document")
                try await save(third,"different-workbook")
                try await exercise(editor,"after-other-save")
                v.remove(third)
                v.remove(second)
            }
            v.graphicalModels?.shutdown()
            v.remove(doc)
            try await wait("closed and detached") { v.graphicalModels==nil && v.documents.isEmpty }
        }
    }
}
