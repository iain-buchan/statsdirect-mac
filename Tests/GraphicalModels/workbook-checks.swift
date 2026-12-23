import AppKit
import WebKit

extension GraphicalChecks {
    // Only read prepared, synthetic fixtures. All XLSX writes go to a new directory. As Windows 5.4.17 has it, the diagrams
    // that an earlier version saved in a workbook are shown and never written: an edit made in the editor stays there, and the
    // workbook's own save keeps the stored diagrams as they were.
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
            let switching = ["switch", "switch-keyboard", "switch-escape", "switch-restored"].contains(route)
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
                if !done && !doc.fileBusy {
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
            do {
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
                let opened=doc.gridVersion
                try await exercise(editor,route)
                if route=="switch" {
                    try check(!doc.gridDirty && doc.gridVersion==opened && !editor.changed,
                              "Choosing among the workbook's diagrams, Cancel and Discard leave the workbook unchanged and nothing unsaved")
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
            if excelSheets[route] != nil || ["windows-origin","multiple","repair","broken","mac-origin","moved","letters","renamed"].contains(route) {
                if excelSheets[route] != nil || route=="windows-origin" || route=="multiple" {
                    try await wait("an unsaved diagram edit") {v.graphicalModels?.changed == true}
                    try check(!doc.gridDirty,"An edit to a diagram from the workbook changes nothing in the workbook, which is not asked to be saved for it")
                }
                try await save(doc,"saved-"+route)
                if route=="mac-origin" {try await save(doc,"saved-"+route)}
                if route=="windows-origin", let editor=v.graphicalModels {
                    // The workbook's name changed with its save: the diagram is still that workbook's, and its edit is still unsaved.
                    try await wait("the workbook's new name under the toolbar") {
                        try await js(editor.web,"return document.getElementById('subtitle').textContent") as? String == "Unsaved changes · saved-windows-origin.xlsx"
                    }
                    try check(editor.changed && !doc.gridDirty,"After the workbook's own save the diagram's edit is still unsaved: Save diagram keeps it as a file")
                }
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
                try check(editor.changed && !second.gridDirty && !third.gridDirty,"Unsaved work stays in the editor: neither workbook is changed by it")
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
