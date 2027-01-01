import Cocoa
import WebKit

extension AnalysisWorkflowTests {
    // The hospital example in the same columns as the Regression sheet.
    enum ResponseChange { case edit, hide, filter }
    @MainActor static func poissonWorksheet(_ viewer: Viewer, changeAfterResponse: ResponseChange? = nil, refreshOnForm: Bool = false) async throws {
        let grid = viewer.newDocument(kind:"grid",title:"Hospital example",url:viewer.root.appendingPathComponent("Grid/index.html"))
        defer { viewer.remove(grid) }
        let fixture = URL(fileURLWithPath: FileManager.default.currentDirectoryPath).appendingPathComponent("Tests/RScriptExamples/PoissonRegressionFunnelPlot.json")
        let example = try JSONSerialization.jsonObject(with: Data(contentsOf:fixture)) as! [String:Any]
        try await wait { try await yes(grid,"!!window.statsDirectGrid") }
        _ = try await grid.web.callAsyncJavaScript("""
        const columns = ['response','exposure','predictors'].flatMap(name=>inputs.find(x=>x.name===name).columns);
        await statsDirectGrid.loadWorkbook({name:'Hospitals',sheets:[{name:'Regression',rows:31,columns:101,headerRow:true,
          cells:columns.flatMap((c,i)=>[c.title,...c.values].map((v,row)=>({col:i+97,row,text:String(v),kind:row?'number':'text'})))}]});
        return true;
        """,arguments:["inputs":example["inputs"]!],in:nil,contentWorld:.page)
        try await wait { try await yes(grid,"""
        (()=>{const tab=document.querySelector('.sheetbar [aria-selected=true]');
          return tab?.textContent==='Regression' && tab.getBoundingClientRect().top >= document.querySelector('.canvas').getBoundingClientRect().bottom-1;
        })()
        """) }
        let report = viewer.makeReport()
        defer { viewer.remove(report) }
        viewer.openAnalysisOperation("PoissonRegression",label:"Poisson regression",sourceID:grid.id)
        let form = viewer.active!
        defer { viewer.remove(form) }
        let submit = "document.querySelector('main[data-operation-state=input] form button[type=submit]:not(:disabled)')"
        try await wait { try await yes(form,"!!\(submit) && document.querySelector('form').innerText.includes('Counts of events and exposure')") }
        _ = try await js(form,"[...document.querySelectorAll('form label')].find(l=>l.innerText.includes('Counts of events and exposure')).querySelector('input').click();true")
        try await wait { try await yes(form,"!!\(submit) && !!document.querySelector('form input[type=radio]:checked')") }
        _ = try await js(form,submit+".click();true")
        for (title,x,width) in [("EVENTS",97,1),("EXPOSURE",98,1),("PREDICTORS",99,2)] {
            try await wait {
                guard viewer.active === grid else { return false }
                return try await yes(grid,"document.querySelector('.range-picker strong')?.textContent.includes('\(title)') && document.querySelector('.range-picker button').disabled")
            }
            if title == "EVENTS" && changeAfterResponse == nil {
                _ = try await js(grid,"statsDirectGrid.selectColumns([[0,1]]);true")
                try await wait { try await yes(grid,"document.querySelector('.range-picker button')?.disabled === false") }
                _ = try await js(grid,"document.querySelector('.range-picker button').click();true")
                try await wait { try await yes(grid,"document.querySelector('.range-picker [role=alert]')?.innerText.includes('Column A has no visible data')") }
                try check(viewer.active === grid && form.completedJobID == nil, "An empty answer leaves the worksheet question open for correction")
            }
            if let changeAfterResponse, title == "EXPOSURE" {
                switch changeAfterResponse {
                case .edit: _ = try await js(grid,"statsDirectGrid.setCellText({col:97,row:2,text:'25'});true")
                case .hide:
                    let changed = try await yes(grid,"(()=>{statsDirectGrid.selectRows([[2,3]]);return statsDirectGrid.worksheetCommand('hideRows').changed})()")
                    try check(changed,"Hide a selected hospital after choosing the response")
                case .filter:
                    let changed = try await yes(grid,"(()=>{statsDirectGrid.selectColumns([[97,98]]);return statsDirectGrid.worksheetCommand('autoFilter',{column:97,mode:'equals',query:'11',header:true}).changed})()")
                    try check(changed,"Filter hospitals after choosing the response")
                }
            }
            _ = try await js(grid,"statsDirectGrid.selectColumns([[\(x),\(x+width)]]);true")
            try await wait { try await yes(grid,"document.querySelector('.range-picker button')?.disabled === false") }
            if refreshOnForm && title == "EXPOSURE" {
                _ = try await js(grid,"statsDirectGrid.setCellText({col:98,row:0,text:'Bed-days after refresh'});true")
                _ = try await js(grid,"document.querySelector('.range-picker button:last-of-type').click();true")
                try await wait {
                    guard viewer.active === form else { return false }
                    return try await yes(form,"!!document.querySelector('form .column-chooser')")
                }
                // Take the first click as soon as the refreshed worksheet arrives. The
                // new heading distinguishes the rendered source from the previous one.
                _ = try await js(form,"""
                (()=>{const op=statsDirectOperation, set=op.setSource;
                  op.setSource=s=>{
                    op.setSource=set;
                    set(s);
                    if(!s || s.pickedRevision)return;
                    const label=[...document.querySelectorAll('form .column-chooser label')].find(
                      l=>l.querySelector('span')?.textContent==='CU · Bed-days after refresh');
                    label?.querySelector('input').click();
                  };
                  [...document.querySelectorAll('form button')].find(b=>b.textContent==='Refresh worksheet').click();return true})()
                """)
                try await wait { try await yes(form,"""
                document.querySelectorAll('form .column-chooser input:checked').length===1 &&
                  document.querySelector('form .column-chooser input:checked + span')?.textContent==='CU · Bed-days after refresh' &&
                  !!\(submit)
                """) }
                try check(try await yes(form,"document.querySelector('form .selection')?.textContent==='Selected order: Bed-days after refresh'"),
                          "The first click on CU after Refresh worksheet selects the updated exposure column")
                _ = try await js(form,submit+".click();true")
            } else {
                _ = try await js(grid,"document.querySelector('.range-picker button').click();true")
            }
            if changeAfterResponse != nil && title == "EXPOSURE" {
                try await wait {
                    guard viewer.active === form else { return false }
                    return try await yes(form,"document.body.innerText.includes('worksheet changed after an earlier selection')")
                }
                viewer.cancelOperation(form)
                try await wait { form.analysisJobID == nil }
                try check(form.completedJobID == nil && (report.reportEntries ?? []).isEmpty,
                          refreshOnForm ? "Back to form and Refresh worksheet cannot combine an earlier response with edited data" :
                          "An edit between Poisson selections returns to the form without combining two versions of the data")
                return
            }
        }
        try await wait { form.completedJobID != nil && report.reportEntries?.count == 1 }
        let completed: [String:Any] = try await withCheckedThrowingContinuation { continuation in
            viewer.analysisRequest(["action":"poll","id":form.completedJobID!],entry:"statsdirect_operation") { continuation.resume(with:$0) }
        }
        let history = completed["history"] as? [[String:Any]]
        for (name,columns) in [("response",[97]),("exposure",[98]),("predictors",[99,100])] {
            let steps = history?.filter { $0["name"] as? String == name }
            let input = steps?.first?["value"] as? [String:Any]
            let range = input?["range"] as? [String:Any]
            try check(steps?.count == 1 && range?["columns"] as? [Int] == columns &&
                      range?["firstRow"] as? Int == 2 && range?["lastRow"] as? Int == 31,
                      "Poisson regression took \(name) once from the correct columns and rows without returning for a second confirmation")
        }
    }

    @MainActor static func optionalWorksheetInput(_ viewer: Viewer) async throws {
        let grid = viewer.newDocument(kind:"grid",title:"Survival data",url:viewer.root.appendingPathComponent("Grid/index.html"))
        defer { viewer.remove(grid) }
        let fixture = URL(fileURLWithPath: FileManager.default.currentDirectoryPath).appendingPathComponent("Tests/RScriptExamples/CoxRegression.json")
        let example = try JSONSerialization.jsonObject(with: Data(contentsOf:fixture)) as! [String:Any]
        try await wait { try await yes(grid,"!!window.statsDirectGrid") }
        _ = try await grid.web.callAsyncJavaScript("""
        const data=inputs.flatMap(i=>i.columns??[]);
        await statsDirectGrid.loadWorkbook({name:'Study',sheets:[{name:'Study',rows:81,columns:3,headerRow:true,
          cells:data.flatMap((c,col)=>[c.title,...c.values].map((v,row)=>({col,row,text:String(v),kind:row?'number':'text'})))}]});
        return true;
        """,arguments:["inputs":example["inputs"]!],in:nil,contentWorld:.page)
        try await wait { try await yes(grid,"statsDirectGrid.analysisSource().sheetName==='Study'") }
        viewer.openAnalysisOperation("CoxRegression",label:"Cox regression",sourceID:grid.id)
        let form = viewer.active!
        defer { viewer.remove(form) }
        for (col, role) in ["TIMES","EVENTS","PREDICTORS","STRATA"].enumerated() {
            try await wait {
                guard viewer.active === grid else { return false }
                return try await yes(grid,"document.querySelector('.range-picker strong')?.textContent.includes('\(role)') && document.querySelector('.range-picker button').disabled")
            }
            if role == "STRATA" {
                _ = try await js(grid,"[...document.querySelectorAll('.range-picker button')].find(b=>b.textContent==='Skip').click();true")
            } else {
                _ = try await js(grid,"statsDirectGrid.selectColumns([[\(col),\(col+1)]]);true")
                try await wait { try await yes(grid,"document.querySelector('.range-picker button')?.disabled === false") }
                _ = try await js(grid,"document.querySelector('.range-picker button').click();true")
            }
        }
        try await wait {
            guard viewer.active === form else { return false }
            return try await yes(form,"document.body.innerText.includes('Centre continuous covariates')")
        }
        try check(form.analysisJobID != nil && grid.worksheetRangePick == nil,
                  "Cox regression takes three worksheet answers and an explicit Skip, then asks for the model setting on the form")
        viewer.cancelOperation(form)
        try await wait { form.analysisJobID == nil }
    }

    @MainActor static func worksheetEditSafety(_ viewer: Viewer) async throws {
        let grid = viewer.newDocument(kind: "grid", title: "Edit fixture", url: viewer.root.appendingPathComponent("Grid/index.html"))
        defer { if viewer.documents.contains(where: { $0 === grid }) { viewer.remove(grid) } }
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: folder) }
        try await wait { try await yes(grid, "!!window.statsDirectGrid") }
        _ = try await js(grid, "statsDirectGrid.selectCells({x:1,y:2,width:1,height:1});true")
        try await wait { try await yes(grid, "document.querySelector('.formula label').textContent==='B3'") }
        func type(_ value: String) async throws {
            _ = try await grid.web.callAsyncJavaScript("""
            const field=document.querySelector('#cellValue');
            field.focus();
            Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(field,value);
            field.dispatchEvent(new InputEvent('input',{bubbles:true,data:value}));return true;
            """,arguments:["value":value],in:nil,contentWorld:.page)
            try await wait { grid.gridValuePending }
        }
        func button(_ title: String, in view: NSView?) -> NSButton? {
            if let b = view as? NSButton, b.title == title { return b }
            for child in view?.subviews ?? [] { if let b = button(title,in:child) { return b } }
            return nil
        }
        let hasChangeAlert = { button("Discard Changes",in:viewer.window.attachedSheet?.contentView) != nil }
        try await type("first draft")
        viewer.closeDocument(grid)
        try await wait { hasChangeAlert() }
        let sheet = viewer.window.attachedSheet!
        try check(sheet.defaultButtonCell?.title == "Save…" && button("Discard Changes",in:sheet.contentView)?.hasDestructiveAction == true,
                  "the default action on a dirty worksheet is Save and discard is marked destructive")
        button("Cancel",in:sheet.contentView)?.performClick(nil)
        try await wait { viewer.window.attachedSheet == nil && grid.gridDirty }
        try check(try await yes(grid,"statsDirectGrid.csvData().includes('first draft')"), "cancelling Close retains the edit that was still in the value field")
        viewer.closeDocument(grid)
        try await wait { hasChangeAlert() }
        button("Save…",in:viewer.window.attachedSheet?.contentView)?.performClick(nil)
        try await wait { viewer.window.attachedSheet is NSSavePanel }
        (viewer.window.attachedSheet as? NSSavePanel)?.cancel(nil)
        try await wait { viewer.window.attachedSheet == nil }
        try check(viewer.documents.contains(where: { $0 === grid }) && grid.gridDirty, "cancelling the Save panel keeps the dirty worksheet open")
        try await type("B3 export café")
        let target = folder.appendingPathComponent("Typed values.xlsx")
        var saved = false
        viewer.saveExcel(grid,to:target) { saved = true }
        try await wait { saved && !grid.fileBusy && !grid.gridDirty }
        try check(try Data(contentsOf:target).prefix(2) == Data([0x50,0x4b]), "Excel Save captures a pending cell edit and writes a real XLSX")
        let delayed = folder.appendingPathComponent("Snapshot before next edit.xlsx")
        // The first snapshot after this is held once it has been taken; later ones pass straight through.
        try await swapGridFunction(grid,"excelSnapshot","""
        snapshot=>async (...args)=>{
          if(window.worksheetSaveHeld) return snapshot(...args);
          window.worksheetSaveHeld=true;
          const captured=await snapshot(...args);
          await new Promise(resolve=>{window.releaseWorksheetSave=resolve;});
          return captured;
        }
        """)
        // The page builds its bridge object afresh after every redraw. One is forced here, so the hold is tested across a
        // redraw on every run (on the hosted runner one landed here by chance; see swapGridFunction).
        _ = try await js(grid,"window.bridgeBeforeRedraw=window.statsDirectGrid;statsDirectGrid.setStatus('Redrawn before the held save');true")
        try await wait { try await yes(grid,"window.statsDirectGrid!==window.bridgeBeforeRedraw") }
        saved = false
        viewer.saveExcel(grid,to:delayed) { viewer.closeSavedWorksheet(grid); saved = true }
        try await wait { try await yes(grid,"typeof window.releaseWorksheetSave==='function'") }
        _ = try await js(grid,"statsDirectGrid.setCellText({col:1,row:2,text:'next edit'});true")
        try await wait { grid.gridDirty }
        _ = try await js(grid,"window.releaseWorksheetSave();true")
        try await wait { saved && !grid.fileBusy }
        try check(grid.gridDirty && viewer.documents.contains(where: { $0 === grid }),
                  "a completed save cannot clear a later edit or close the worksheet containing it")
        let throughClose = folder.appendingPathComponent("Snapshot before next edit-edited.xlsx")
        viewer.closeDocument(grid)
        try await wait { hasChangeAlert() }
        button("Save…",in:viewer.window.attachedSheet?.contentView)?.performClick(nil)
        try await wait { viewer.window.attachedSheet is NSSavePanel }
        let panel = viewer.window.attachedSheet as! NSSavePanel
        try await wait {
            panel.directoryURL?.resolvingSymlinksInPath().standardizedFileURL.path == folder.resolvingSymlinksInPath().standardizedFileURL.path &&
            [throughClose.lastPathComponent,throughClose.deletingPathExtension().lastPathComponent].contains(panel.nameFieldStringValue)
        }
        try check(true,"the system Save panel starts in the user's workbook folder with a fresh filename")
        if CommandLine.arguments.contains("--exercise-save-panel") {
            print("READY: confirm this test app's Save panel for \(throughClose.path)"); fflush(stdout)
        } else {
            // Only the desktop walkthrough presses the system-owned Save button.
            panel.cancel(nil)
            try await wait { viewer.window.attachedSheet == nil && grid.gridDirty }
            viewer.saveExcel(grid,to:throughClose) { viewer.closeSavedWorksheet(grid) }
        }
        try await wait { !viewer.documents.contains(where: { $0 === grid }) }
        try check(FileManager.default.fileExists(atPath:throughClose.path), "the successful save writes the chosen file before closing the worksheet")
        viewer.openDocumentURLs([target])
        try await wait {
            guard let next = viewer.active, next.openedFileURL == target, next.pendingWorkbook == nil else { return false }
            return try await yes(next, "window.statsDirectGrid?.columnValues({columns:[1],first:3,last:3}).columns[0].values[0]==='B3 export café'")
        }
        try check(viewer.active?.gridDirty == false, "reopening the saved file restores the exact typed value at B3")
        if let reopened = viewer.active { viewer.remove(reopened) }
        for (url, expected) in [(delayed,"B3 export café"),(throughClose,"next edit")] {
            viewer.openDocumentURLs([url])
            try await wait {
                guard let doc = viewer.active, doc.openedFileURL == url, doc.pendingWorkbook == nil else { return false }
                return try await js(doc,"window.statsDirectGrid?.columnValues({columns:[1],first:3,last:3}).columns[0].values[0]") as? String == expected
            }
            if let doc = viewer.active { viewer.remove(doc) }
        }
        try check(true, "both the delayed snapshot and the later Save from Close contain their respective cell values")

        // Reliability audit D6: closing an edited contingency table while it calculates asks first. The running job is a stand-in.
        let table = viewer.newDocument(kind: "analysis", title: "Edited table")
        defer { if viewer.documents.contains(where: { $0 === table }) { table.analysisJobID = nil; viewer.remove(table) } }
        let tableAlert = { button("Close Table",in:viewer.window.attachedSheet?.contentView) != nil }
        table.gridDirty = true; table.analysisJobID = "reliability-d6"
        viewer.closeDocument(table)
        try await wait { tableAlert() || table.analysisCancelled }
        try check(tableAlert() && !table.analysisCancelled && !table.operationClosing, "reliability audit D6: closing an edited table while it calculates asks before anything is cancelled")
        button("Cancel",in:viewer.window.attachedSheet?.contentView)?.performClick(nil)
        try await wait { viewer.window.attachedSheet == nil }
        try check(viewer.documents.contains(where: { $0 === table }) && table.analysisJobID == "reliability-d6" && !table.analysisCancelled && !table.operationClosing,
                  "Cancel keeps the edited table and its calculation")
        viewer.closeDocument(table)
        try await wait { tableAlert() }
        button("Close Table",in:viewer.window.attachedSheet?.contentView)?.performClick(nil)
        try await wait { viewer.window.attachedSheet == nil && table.analysisCancelled }
        try check(table.operationClosing && viewer.documents.contains(where: { $0 === table }), "Close Table cancels the calculation once, and the table closes when the engine stops")
        table.analysisJobID = nil; table.analysisCancelled = false; table.operationClosing = false
        viewer.closeDocument(table)
        try await wait { tableAlert() }
        button("Close Table",in:viewer.window.attachedSheet?.contentView)?.performClick(nil)
        try await wait { !viewer.documents.contains(where: { $0 === table }) }
        let clean = viewer.newDocument(kind: "analysis", title: "Unedited table")
        defer { if viewer.documents.contains(where: { $0 === clean }) { clean.analysisJobID = nil; viewer.remove(clean) } }
        clean.analysisJobID = "reliability-d6-clean"
        viewer.closeDocument(clean)
        try check(viewer.window.attachedSheet == nil && clean.analysisCancelled && clean.operationClosing, "an unedited table that is calculating closes without a question, as before")
        try check(true, "reliability audit D6: an idle edited table still asks and closes on Close Table")
    }

    /// Edit ▸ Select All takes in every row used on the sheet, here down to row 299 where the counts end at row 5. The analysis takes the
    /// data, as on Windows: the next steps offer rows 2 to 5, and the record, read again from the worksheet, gives an R script with the 4
    /// values of each column and nothing after them. Labels whose last row is typed below them end at their data too.
    @MainActor static func worksheetSelectAll(_ viewer: Viewer) async throws {
        let grid = viewer.newDocument(kind: "grid", title: "Select All fixture", url: viewer.root.appendingPathComponent("Grid/index.html"))
        defer { viewer.remove(grid) }
        grid.workbookName = "Blood groups.xlsx"   // a workbook that was never saved is found again by its name, if no other open one has it
        try await wait { try await yes(grid, "!!window.statsDirectGrid") }
        _ = try await grid.web.callAsyncJavaScript("""
        const column = (col, values) => values.map((value, row) => ({col, row, text: String(value), kind: typeof value === 'number' ? 'number' : 'text'}));
        await statsDirectGrid.loadWorkbook({name:'Blood groups',sheets:[{name:'Data',rows:299,columns:4,headerRow:true,cells:[
          ...column(0,['Group','O','A','B','AB']), ...column(1,['Observed',67,83,29,8]), ...column(2,['Expected',.44,.45,.08,.03]),
          {col:3,row:0,text:'Elsewhere',kind:'text'}, {col:3,row:298,text:'1',kind:'number'}
        ]}]});
        return true;
        """, arguments: [:], in: nil, contentWorld: .page)
        guard let appMenu = NSApp.mainMenu, let selectAll = item(appMenu, "selectAll") else { return try check(false, "Edit ▸ Select All is in the menu") }
        viewer.tabs.selectTabViewItem(grid.item)
        viewer.window.makeFirstResponder(grid.web)
        // Select All takes the extent of the worksheet as last drawn, so it is chosen again until the loaded one has been.
        try await wait {
            if try await yes(grid, "(()=>{const s=statsDirectGrid.analysisSource();return s.name==='Blood groups / Data'&&s.selection.length===4&&s.range?.last===299;})()") { return true }
            viewer.editCommand(selectAll)
            return false
        }
        let report = viewer.makeReport()
        defer { viewer.remove(report) }
        viewer.openAnalysisOperation("ChiSquareGoodnessOfFit", label: "Chi-square goodness of fit test", sourceID: grid.id)
        guard let form = viewer.active, form.kind == "operation" else { return try check(false, "the goodness of fit form opens") }
        defer { viewer.remove(form) }

        /// The step whose heading holds `heading`: ticks that column alone, and gives the rows the step offered before `last` is typed.
        func choose(_ heading: String, column: Int, last: Int? = nil) async throws -> String {
            let boxes = "[...document.querySelectorAll('main[data-operation-state=input] .column-chooser input[type=checkbox]')]"
            let rows = "[...document.querySelectorAll('main[data-operation-state=input] .row-range input')]"
            try await wait {
                try await yes(form, "[...document.querySelectorAll('main[data-operation-state=input] form h2')].some(h=>h.textContent.includes(\(viewer.jsString(heading))))&&\(boxes).length===4&&\(rows).length===2")
            }
            _ = try await js(form, "\(boxes).forEach((box,i)=>{if(box.checked!==(i===\(column)))box.click();});true")
            try await wait { try await yes(form, "\(boxes).every((box,i)=>box.checked===(i===\(column)))") }
            let offered = try await js(form, "\(rows).map(input=>input.value).join('-')") as? String ?? "?"
            if let last {
                _ = try await js(form, "(()=>{const end=\(rows)[1];Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(end,'\(last)');end.dispatchEvent(new Event('input',{bubbles:true}));return true})()")
                try await wait { try await yes(form, "\(rows)[1].value==='\(last)'") }
            }
            let button = "document.querySelector('main[data-operation-state=input] form button[type=submit]:not(:disabled)')"
            try await wait { try await yes(form, "!!" + button) }
            _ = try await js(form, button + ".click();true")
            return offered
        }
        let first = try await choose("Select observed counts", column: 1)
        let second = try await choose("Select cell probabilities", column: 2)
        let third = try await choose("Select category names", column: 0, last: 299)
        try await wait { form.completedJobID != nil && report.reportEntries?.count == 1 }
        try check(first == "2-299" && second == "2-5" && third == "2-5",
                  "after Edit ▸ Select All of a sheet used to row 299 the first step takes rows 2 to 299, and the later steps offer the 4 rows of data (\(first), \(second), \(third))")
        let entry = report.reportEntries![0]
        try check(entry.body.contains("17.048101"), "the goodness of fit test of the 4 counts gives chi-square 17.048101, as R does")

        guard let text = entry.record, var record = try JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any],
              let inputs = record["inputs"] as? [[String: Any]] else { return try check(false, "the result has a record of its run") }
        let selected = inputs.compactMap { ($0["columns"] as? [[String: Any]])?.first?["rows"] as? [Int] }
        // The first selection keeps its extent. The two matched inputs end with the four observations,
        // even when the last row for the labels was typed as 299. See selection_end_checks in test_shared_engine_update.py.
        try check(selected == [[1, 299], [1, 5], [1, 5]],
                  "the matched probabilities and group names end at row 5 in the saved record (\(selected))")
        record["data"] = nil   // the record of a large selection holds no values: the script reads them from the worksheet again
        let pointers = String(decoding: try JSONSerialization.data(withJSONObject: record), as: UTF8.self)
        let frames = try await viewer.recordFrames(pointers)
        for (name, record) in [("held in the record", text), ("read again from the worksheet", pointers)] {
            let answer: [String: Any] = try await withCheckedThrowingContinuation { continuation in
                viewer.analysisRequest(["record": record, "title": NSNull(), "frames": record == text ? [] : frames], entry: "statsdirect_r_script") { continuation.resume(with: $0) }
            }
            let script = answer["text"] as? String ?? ""
            let vectors = ["observed <- c(67, 83, 29, 8) ", "expected <- c(0.44, 0.45, 0.08, 0.03) ", "names <- c(\"O\", \"A\", \"B\", \"AB\") "]
            if !vectors.allSatisfy(script.contains) { print("SCRIPT:", script.prefix(1500)) }
            try check(vectors.allSatisfy(script.contains) && !script.contains("# NOTE:"),
                      "the R script of that result has the 4 values of each column and no blank rows (values \(name))")
        }
    }

    @MainActor static func worksheetRangePicking(_ viewer: Viewer) async throws {
        try await poissonWorksheet(viewer)
        for change in [ResponseChange.edit, .hide, .filter] { try await poissonWorksheet(viewer, changeAfterResponse: change) }
        try await poissonWorksheet(viewer, changeAfterResponse: .edit, refreshOnForm: true)
        try await optionalWorksheetInput(viewer)
        let grid = viewer.newDocument(kind:"grid",title:"Picker fixture",url:viewer.root.appendingPathComponent("Grid/index.html"))
        defer { viewer.remove(grid) }
        try await wait { try await yes(grid,"!!window.statsDirectGrid") }
        _ = try await js(grid,"""
        statsDirectGrid.applyWorkbook({name:'Pick data',sheets:[
          {name:'First',rows:100,columns:4,headerRow:true,cells:[{col:0,row:0,text:'Unused',kind:'text'}]},
          {name:'Measurements',rows:100,columns:4,headerRow:true,cells:[
            ...['Before','After','Weight'].map((text,col)=>({col,row:0,text,kind:'text'})),
            ...[[10,8,1],[13,10,2],[15,14,3],[22,17,4]].flatMap((r,y)=>r.map((n,col)=>({col,row:y+1,text:String(n),kind:'number'})))
          ]}]});true
        """)
        try await wait { try await yes(grid,"statsDirectGrid.analysisSource().name==='Pick data / First'") }
        let report = viewer.makeReport()
        defer { viewer.remove(report) }
        viewer.openAnalysisOperation("TPaired",label:"Paired Student t test",sourceID:grid.id)
        let form = viewer.active!
        defer { viewer.remove(form) }
        func begin(_ owner: Document, field: Int = 0) async throws {
            let pickerButton = "[...document.querySelectorAll('button')].filter(b=>b.textContent==='Select cells in worksheet…')[\(field)]"
            try await wait { try await yes(owner,"!!("+pickerButton+")") }
            _ = try await js(owner,"("+pickerButton+").focus();("+pickerButton+").click();true")
            try await wait {
                guard viewer.active === grid else { return false }
                return try await yes(grid,"!!document.querySelector('.range-picker')")
            }
        }
        func select(_ x: Int, _ y: Int, _ width: Int, _ height: Int) async throws {
            _ = try await grid.web.callAsyncJavaScript("""
            statsDirectGrid.selectCells({x,y,width,height});
            return true;
            """,arguments:["x":x,"y":y,"width":width,"height":height],in:nil,contentWorld:.page)
            // The picker clears its message when the label of the selection changes, so a key sent before the label
            // has caught up with the selection can have its message cleared at once: wait for the label itself.
            func cell(_ column: Int, _ row: Int) -> String { String(UnicodeScalar(UInt8(65 + column))) + String(row + 1) }
            let label = width == 1 && height == 1 ? cell(x,y) : cell(x,y) + ":" + cell(x + width - 1,y + height - 1)
            try await wait { try await yes(grid,"document.querySelector('.range-picker [aria-live] span')?.textContent==='\(label)' && !!document.querySelector('.range-picker button:not(:disabled)') && !document.querySelector('.range-picker button').disabled") }
        }
        func keyboard(_ key: String) async throws {
            _ = try await grid.web.callAsyncJavaScript("""
            document.querySelector('.canvas canvas').dispatchEvent(new KeyboardEvent('keydown',{key,bubbles:true,cancelable:true}));return true;
            """,arguments:["key":key],in:nil,contentWorld:.page)
        }
        func measurements() async throws {
            _ = try await js(grid,"[...document.querySelectorAll('.sheetbar button')].find(b=>b.textContent==='Measurements').click();true")
            try await wait { try await yes(grid,"statsDirectGrid.tutorInfo().sheets.length===2 && document.querySelector('.sheetbar [aria-selected=true]').textContent==='Measurements'") }
        }
        try await wait { form.analysisJobID != nil }
        let originalJob = form.analysisJobID
        try await begin(form)
        let originalSize = viewer.window.contentRect(forFrameRect: viewer.window.frame).size
        defer { viewer.window.setContentSize(originalSize) }
        let minimum = viewer.window.contentRect(forFrameRect:NSRect(origin:.zero,size:viewer.window.minSize)).size
        viewer.window.setContentSize(minimum)
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        try await wait { try await yes(grid,"""
        (()=>{const picker=document.querySelector('.range-picker'), a=picker?.getBoundingClientRect();
          return a && innerWidth<=850 && a.width<=innerWidth && [...picker.querySelectorAll('button')].every(b=>{
            const r=b.getBoundingClientRect();return r.left>=0 && r.right<=innerWidth && r.bottom<=innerHeight && r.width>=b.scrollWidth;
          }) && document.querySelector('.canvas')?.getBoundingClientRect().height>85;})()
        """) }
        try check(true,"the range prompt and both buttons fit in a narrow window with the worksheet still visible")
        viewer.window.setContentSize(originalSize)
        try await measurements()
        try await select(0,1,2,4)
        try await keyboard("Escape")
        try await wait {
            guard viewer.active === form else { return false }
            return try await yes(grid,"document.querySelector('.sheetbar [aria-selected=true]').textContent==='First' && document.querySelector('#cellValue').disabled")
        }
        try await wait { try await yes(form,"document.activeElement?.textContent==='Select cells in worksheet…'") }
        try check(originalJob == form.analysisJobID && form.operationSourceSnapshot?["sheetName"] as? String == "First", "Escape returns to the same paired form and restores its original worksheet and selection")
        try await begin(form)
        // F1 here is for the analysis that waits for the columns, as on Windows, not for the worksheet they are picked on.
        viewer.currentMethodHelp()
        try await wait { viewer.helpPane.web.url?.path == "/parametric_methods/paired_t.htm" }
        try check(viewer.active === grid, "F1 while columns are being picked opens the topic of the analysis that waits for them")
        viewer.helpPane.hide()
        try await wait { !viewer.helpPane.visible }
        try await measurements()
        try await select(0,0,2,1)
        try await keyboard("Enter")
        try await wait { try await yes(grid,"document.querySelector('.range-picker [role=alert]')?.textContent.includes('only column names')===true") }
        try await select(0,1,3,4)
        try await keyboard("Enter")
        try await wait { try await yes(grid,"document.querySelector('.range-picker [role=alert]')?.textContent.includes('1 to 2 columns')===true") }
        try check(viewer.active === grid, "headings alone and a wider-than-allowed range explain the error beside the selection")
        try await select(0,1,2,4)
        try await wait { try await yes(grid,"!document.querySelector('.range-picker [role=alert]')") }
        if let path = ProcessInfo.processInfo.environment["STATSDIRECT_WORKSHEET_PICKER_SCREENSHOT"] {
            let image = try await grid.web.takeSnapshot(configuration:nil)
            if let tiff = image.tiffRepresentation, let png = NSBitmapImageRep(data:tiff)?.representation(using:.png,properties:[:]) {
                try png.write(to:URL(fileURLWithPath:path))
            }
        }
        try await keyboard("Enter")
        try await wait { viewer.active === form && form.operationSourceSnapshot?["sheetName"] as? String == "Measurements" }
        try check(form.operationSourceSnapshot?["screen"] == nil && form.operationSourceSnapshot?["pickedRevision"] != nil,
                  "the chooser sends the chosen sheet and revision without copying worksheet cells to the form")
        let run = "document.querySelector('.paired-inputs button[type=submit]:not(:disabled)')"
        try await wait { try await yes(form,"!!"+run) }
        _ = try await js(form,run+".click();true")
        try await wait { form.completedJobID != nil && report.reportEntries?.count == 1 }
        let completed: [String:Any] = try await withCheckedThrowingContinuation { continuation in
            viewer.analysisRequest(["action":"poll","id":form.completedJobID!],entry:"statsdirect_operation") { continuation.resume(with:$0) }
        }
        let history = completed["history"] as? [[String:Any]]
        let input = history?.first { $0["name"] as? String == "data" }?["value"] as? [String:Any]
        let range = input?["range"] as? [String:Any], source = input?["worksheet"] as? [String:Any]
        let columns = input?["columns"] as? [[String:Any]]
        let actualValues = columns?.map { ($0["values"] as? [Any] ?? []).compactMap { Int(String(describing:$0)) } }
        try check(range?["columns"] as? [Int] == [0,1] && range?["firstRow"] as? Int == 2 && range?["lastRow"] as? Int == 5 &&
                  source?["sheetName"] as? String == "Measurements" && actualValues == [[10,13,15,22],[8,10,14,17]],
                  "one Run uses both selected worksheet columns and the four actual rows in their original order")

        // This analysis has different variable names and starts with the data.
        // The second question must not reuse the selection from the first.
        viewer.tabs.selectTabViewItem(grid.item)
        viewer.openAnalysisOperation("SimpleLinearRegression",label:"Simple linear regression",sourceID:grid.id)
        let regression = viewer.active!
        defer { viewer.remove(regression) }
        for (role,col) in [("OUTCOME",1), ("PREDICTOR",0)] {
            try await wait {
                guard viewer.active === grid else { return false }
                return try await yes(grid,"document.querySelector('.range-picker strong')?.textContent.includes('\(role)') && document.querySelector('.range-picker button').disabled")
            }
            try await select(col,1,1,4)
            try await keyboard("Enter")
        }
        try await wait { regression.completedJobID != nil }
        let fit: [String:Any] = try await withCheckedThrowingContinuation { continuation in
            viewer.analysisRequest(["action":"poll","id":regression.completedJobID!],entry:"statsdirect_operation") { continuation.resume(with:$0) }
        }
        let inputs = (fit["history"] as? [[String:Any]] ?? []).compactMap { item in
            (item["value"] as? [String:Any])?["columns"] as? [[String:Any]]
        }
        try check(inputs.count == 2 && inputs.flatMap { $0 }.compactMap { $0["title"] as? String } == ["After","Before"],
                  "Simple regression accepts outcome then predictor on the worksheet, once each, in the requested order")

        // The weighted summary offers worksheet output destinations and must leave those choices on the form.
        viewer.tabs.selectTabViewItem(grid.item)
        _ = try await js(grid, "statsDirectGrid.selectCells({x:0,y:1,width:1,height:4});true")
        viewer.openAnalysisOperation("WeightedUnivariateSummary",label:"Weighted univariate summary",sourceID:grid.id)
        let weights = viewer.active!
        defer { viewer.remove(weights) }
        try await wait { try await yes(weights,"document.body.innerText.includes('Select weights') && !!document.querySelector('.column-chooser')") }
        try await begin(weights)
        try await select(2,1,1,4)
        try await keyboard("Enter")
        try await wait {
            guard viewer.active === weights else { return false }
            return try await yes(weights,"[...document.querySelectorAll('.column-chooser label')].some(l=>l.textContent.includes('Weight') && l.querySelector('input:checked'))")
        }
        let submit = "document.querySelector('main[data-operation-state=input] form button[type=submit]:not(:disabled)')"
        try await wait { try await yes(weights,"!!"+submit) }
        _ = try await weights.web.callAsyncJavaScript("""
        const operation=statsDirectOperation, original=operation.update;
        let state, lastButton, lastToken;
        operation.update=s=>{state=s;original(s);};
        try {
          const button=()=>document.querySelector('main[data-operation-state=input] form button[type=submit]:not(:disabled)');
          lastButton=button();lastButton.click();
          const until=Date.now()+20000;
          while(Date.now()<until) {
            if(state?.state==='complete') return true;
            if(state?.state==='failed' || state?.prompt?.error) throw new Error(state.error || state.prompt.error);
            if(state?.state==='input' && state.token!==lastToken) {
              if(state.prompt.kind==='grid') throw new Error('Unexpected data prompt: '+state.prompt.prompt);
              const next=button();
              if(next && next!==lastButton && next.form.checkValidity()) {
                lastToken=state.token;lastButton=next;next.click();
              }
            }
            await new Promise(resolve=>setTimeout(resolve,50));
          }
          throw new Error('Weighted summary stopped at '+(state?.prompt?.name||state?.state)+' · '+document.body.innerText);
        } finally { operation.update=original; }
        """,arguments:[:],in:nil,contentWorld:.page)
        try await wait { weights.completedJobID != nil }
        let weightedRun: [String:Any] = try await withCheckedThrowingContinuation { continuation in
            viewer.analysisRequest(["action":"poll","id":weights.completedJobID!],entry:"statsdirect_operation") { continuation.resume(with:$0) }
        }
        let weightAnswer = (weightedRun["history"] as? [[String:Any]])?.first { $0["name"] as? String == "weights" }?["value"] as? [String:Any]
        let weightColumns = weightAnswer?["columns"] as? [[String: Any]]
        try check(weightColumns?.first?["title"] as? String == "Weight" &&
                  (weightColumns?.first?["values"] as? [Any])?.map { String(describing:$0) } == ["1","2","3","4"],
                  "the completed weighted summary uses the four actual weights selected in column C")

        // Feed a two-field descriptor to the same renderer the engine uses. Each picker
        // still crosses the real native form/worksheet bridge. No synthetic answer is submitted.
        viewer.tabs.selectTabViewItem(grid.item)
        viewer.openAnalysisOperation("TPaired",label:"Combined input fixture",sourceID:grid.id)
        let combined = viewer.active!
        defer { viewer.remove(combined) }
        try await wait { try await yes(combined,"!!document.querySelector('.paired-inputs')") }
        _ = try await js(combined,"""
        const field=(name,prompt)=>({name,prompt,kind:'grid',mode:'Numeric',minColumns:1,maxColumns:1,clearSelection:true});
        statsDirectOperation.update({state:'input',prompt:{kind:'form',name:'combined-range-fixture',title:'Choose ranges',fields:[
            field('first','First measurements'),field('second','Second measurements'),
            {name:'retain',prompt:'Keep option',kind:'boolean',defaultValue:true}
        ]}});true
        """)
        for (i, x, y, height) in [(0,0,1,2),(1,1,2,3)] {
            try await begin(combined,field:i)
            try await select(x,y,1,height)
            try await keyboard("Enter")
            try await wait {
                guard viewer.active === combined else { return false }
                return try await yes(combined,"statsDirectOperation.tutorSnapshot().inputs.find(i=>i.name==='" + (i == 0 ? "first" : "second") + "')?.value?.request?.first===\(y+1)")
            }
        }
        try check(try await yes(combined,"""
        (()=>{const inputs=statsDirectOperation.tutorSnapshot().inputs, value=name=>inputs.find(i=>i.name===name)?.value;
            const a=value('first').request,b=value('second').request;
            return a.sheetName==='Measurements' && b.sheetName===a.sheetName && a.columns.join()==='0' && a.first===2 && a.last===3 &&
                b.columns.join()==='1' && b.first===3 && b.last===5 && value('retain')===true;})()
        """),"combined-form fields keep independent row and column choices and the other options")

        // A worksheet closed while its page is still opening the picker. The page's late answer asked for the closed tab, which
        // ended the app (StatsDirect for Mac 1.1.21 to 1.2.11).
        let closing = viewer.newDocument(kind:"grid",title:"Closing fixture",url:viewer.root.appendingPathComponent("Grid/index.html"))
        defer { if viewer.documents.contains(where: { $0 === closing }) { viewer.remove(closing) } }
        try await wait { try await yes(closing,"!!window.statsDirectGrid") }
        _ = try await js(closing,"""
        statsDirectGrid.applyWorkbook({name:'Closing data',sheets:[
          {name:'Only',rows:100,columns:4,headerRow:true,cells:[{col:0,row:0,text:'Unused',kind:'text'}]}]});true
        """)
        try await wait { try await yes(closing,"statsDirectGrid.analysisSource().name==='Closing data / Only'") }
        try await swapGridFunction(closing,"startWorksheetRangePick","()=>()=>new Promise(answer=>{window.answerPick=answer;})")
        viewer.openAnalysisOperation("TPaired",label:"Closing worksheet fixture",sourceID:closing.id)
        let left = viewer.active!
        defer { viewer.remove(left) }
        let pickerButton = "[...document.querySelectorAll('button')].find(b=>b.textContent==='Select cells in worksheet…')"
        try await wait {
            guard left.operationSourceSnapshot != nil else { return false }
            return try await yes(left,"!!"+pickerButton)
        }
        _ = try await js(left,pickerButton+".click();true")
        try await wait { try await yes(closing,"!!window.answerPick") }
        viewer.remove(closing)
        _ = try await js(closing,"answerPick(true);true")
        _ = try await js(closing,"true")   // the page's answer to the app comes before its answer to this
        try await wait { try await yes(left,"document.body.innerText.includes('The worksheet was closed.')") }
        try check(viewer.active === left,"a worksheet closed while its range picker was opening stays closed, and the form says so")
    }
}
