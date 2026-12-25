import Cocoa
import WebKit

extension CopilotChecks {
    // Exercise the real grid, the native pane and the request delivered to the in-process Work IQ transport.
    static func auditWorksheet(_ v: Viewer, _ book: Document, _ pane: WorksheetAIPane, _ mock: FixtureHTTP) async throws {
        var outcomes = [(Bool,String)]()
        func observe(_ value:Bool, _ description:String) {
            outcomes.append((value, description))
            print("WORKSHEET_AUDIT \(value ? "OK" : "FAIL") \(description)"); fflush(stdout)
        }
        func select(_ target:Document, _ action:String, _ label:String) async throws {
            _ = try await target.web.callAsyncJavaScript("statsDirectGrid." + action + "; return true",arguments:[:],in:nil,contentWorld:.page)
            try await wait("selection " + label) {
                target.aiWorksheet?.label == label && pane.workbookID == target.id && pane.sendButton.isEnabled
            }
        }
        func put(_ name:String,_ cells:String,_ action:String,_ label:String, wide:Bool = false, hidden:String = "[]") async throws {
            let sheet = """
                const g=statsDirectGrid;
                await g.loadWorkbook({name:'Audit',sheets:[{name:'\(name)',rows:\(wide ? 3 : 40002),columns:\(wide ? 16384 : 33),
                  headerRow:true,hiddenSpans:\(hidden),cells:[{col:0,row:0,text:'Response',kind:'text'},
                  {col:0,row:1,text:'2',kind:'number'},{col:0,row:2,text:'4',kind:'number'},\(cells)]}]});
                return true
                """
            _ = try await book.web.callAsyncJavaScript(sheet,arguments:[:],in:nil,contentWorld:.page)
            try await wait("load " + name) { book.aiWorksheet?.sheetName == name && book.aiWorksheet?.headerRow == true }
            try await select(book,action,label)
        }
        @discardableResult func ask(_ question:String) async throws -> Int {
            let start = mock.chats.count
            pane.input.string=question; pane.send()
            try await wait("settle " + question) { !pane.isBusy && mock.active == 0 }
            return mock.chats.count - start
        }
        func checkRange(_ name:String, _ indices:[Int], _ values:[[String]], _ first:Int, _ last:Int) async throws {
            let sent = try await ask("Discuss these observations \(name)")
            let block = mock.snapshots.first
            let columns = block?["columns"] as? [[String:Any]] ?? []
            let actual = columns.map { ($0["values"] as? [Any] ?? []).compactMap { $0 as? String } }
            let ok = sent == 1 && mock.snapshots.count == 1 && block?["firstRow"] as? Int == first && block?["lastRow"] as? Int == last
                && columns.compactMap { $0["index"] as? Int } == indices && actual == values && !mock.latest.contains("QZ_OUTSIDE")
            observe(ok,"\(name) requests=\(sent) columns=\(columns.compactMap { $0["index"] as? Int }) values=\(actual) rows=\(first)...\(last)")
        }
        let b3 = "{col:1,row:2,text:'5',kind:'number'}"
        let cursor = "selectCells({x:0,y:1,width:1,height:1})"
        try await put("Columns", b3 + ",{col:2,row:2000,text:'17',kind:'number'},{col:2,row:0,text:'QZ_OUTSIDE',kind:'text'}",
                      "selectColumns([[0,2]])","A:B")
        try await checkRange("whole columns",[0,1],[["2","4"],["5"]],2,3)
        try await select(book,"selectCells({x:0,y:0,width:2,height:3})","A1:B3")
        try await checkRange("rectangle control",[0,1],[["2","4"],["5"]],2,3)
        try await put("Rows","{col:32,row:10,text:'89',kind:'number'}","selectRows([[1,2]])","2:2")
        try await checkRange("whole row",[0],[["2"]],2,2)
        try await select(book,"selectCells({x:0,y:1,width:2,height:1})","A2:B2")
        try await checkRange("row control",[0,1],[["2"],[]],2,2)
        try await put("Inside","{col:1,row:2000,text:'17',kind:'number'}","selectColumns([[0,2]])","A:B")
        let tall = try await ask("Read both columns.")
        observe(tall == 0 && pane.noticeWarns,"a selected distant value refuses the oversized rectangle")
        try await put("FarRight","{col:32,row:1,text:'89',kind:'number'}","selectRows([[1,2]])","2:2")
        let wide = try await ask("Read this wide row.")
        observe(wide == 0 && pane.noticeWarns,"a populated 33rd column in the chosen row cannot be dropped")
        try await put("Sparse","{col:16383,row:2,text:'5',kind:'number'}",cursor,"A2",wide:true)
        mock.nextAnswer = "QZ_RETIRED_WORKSHEET"
        try await checkRange("sparse whole sheet",[0,16383],[["2","4"],["5"]],2,3)
        mock.nextAnswer = nil
        let read = pane.conversationMessages.last?["reads"] ?? ""
        observe(mock.snapshots.first?["scope"] as? String == "worksheet" && read.contains("A2:A3") && read.contains("XFD2:XFD3"),
                "the receipt retains both original ranges \(read)")
        _ = try await book.web.callAsyncJavaScript("""
            await statsDirectGrid.loadWorkbook({name:'Audit',sheets:[{name:'Late',rows:100,columns:8,headerRow:false,
             cells:[{col:0,row:30,text:'5176',kind:'number'},{col:7,row:31,text:'5177',kind:'number'}]}]});return true
            """,arguments:[:],in:nil,contentWorld:.page)
        try await wait("late rows") { book.aiWorksheet?.sheetName == "Late" }
        try await select(book,cursor,"A2")
        mock.nextAnswer = "QZ_RETIRED_WORKSHEET"
        try await checkRange("leading blanks",[0,7],[["5176"],["5177"]],31,32)
        mock.nextAnswer = nil
        let late = pane.conversationMessages.last?["reads"] ?? ""
        observe(late.contains("A31:A32") && late.contains("H31:H32") && !late.contains("part of"),
                "empty leading rows do not make a whole-sheet receipt partial")
        try await put("TooLarge","{col:0,row:4000,text:'94001',kind:'number'}",cursor,"A2")
        let skipped = try await ask("What context do you have?")
        let notice = StreamingChecks.label(pane.view, "worksheet-ai-notice")
        observe(skipped == 1 && notice.contains(ScriptAIContext.snapshotTooLarge) && pane.noticeWarns && mock.snapshots.isEmpty &&
                mock.latest.contains("QZ_RETIRED_WORKSHEET") && !mock.latest.contains("94001") && pane.conversationMessages.last?["reads"] == "[]",
                "a worksheet left out warns, sends no cells and keeps no receipt, and the conversation so far still goes (Windows)")
        try await put("Hidden",b3,cursor,"A2",hidden:"[{first:2,last:2}]")
        try await agreeToShare(pane,"a hidden row withdraws sharing")
        let hidden = try await ask("Check what was provided.")
        observe(hidden == 1 && mock.snapshots.isEmpty && StreamingChecks.label(pane.view,"worksheet-ai-notice").contains(ScriptAIContext.snapshotHidden),
                "hidden rows omit the whole worksheet with a visible warning")
        try await put("Errors","{col:1,row:2,text:'#N/A',kind:'error'}",cursor,"A2")
        try await agreeToShare(pane,"a sheet with no hidden row in its place withdraws sharing")
        let errors = try await ask("Do you have usable values?")
        observe(errors == 1 && mock.snapshots.isEmpty && StreamingChecks.label(pane.view,"worksheet-ai-notice").contains(ScriptAIContext.snapshotErrors),
                "worksheet errors cannot silently remove part of a snapshot")
        try await put("Script",b3,cursor,"A2")
        let script = v.makeRScript(script:"print('QZ_HIDDEN_SCRIPT')",saved:true)
        let ai = v.scriptAI
        ai.open(script); ai.shareScript.state = .off; ai.shareWorkbook.state = .on
        guard let item = ai.workbookPicker.itemArray.first(where: { $0.representedObject as? String == book.id }) else { throw CopilotFailure.changed }
        ai.workbookPicker.select(item); ai.sharingChanged(); v.aiSharing.approve([book.id]); ai.updateConnection()
        mock.nextAnswer = "QZ_RETIRED_SCRIPT"
        ai.input.string="What is on my sheet?"; ai.send()
        try await wait("approved Script reply") { !ai.isBusy && mock.active == 0 }
        observe(mock.snapshots.count == 1 && !mock.latest.contains("QZ_HIDDEN_SCRIPT") && ai.conversation?.messages.last?["text"] == "QZ_RETIRED_SCRIPT",
                "Script AI can use the approved sheet alone")
        mock.nextAnswer = nil
        _ = try await book.web.evaluateJavaScript("statsDirectGrid.setCellText({col:0,row:4000,text:'94001'});true")
        try await wait("oversized Script source") {
            (try? await book.web.evaluateJavaScript("statsDirectGrid.copilotSelection().notice")) as? String == "large"
        }
        let before = mock.chats.count
        ai.input.string="What context is available?"; ai.send()
        try await wait("omitted Script reply") { !ai.isBusy && mock.active == 0 }
        observe(mock.chats.count == before+1 && ai.notice.stringValue.contains(ScriptAIContext.snapshotTooLarge) && mock.snapshots.isEmpty &&
                mock.latest.contains("QZ_RETIRED_SCRIPT") && !mock.latest.contains("94001"),"Script AI warns and sends no cells of a worksheet left out, and the conversation so far still goes (Windows)")
        _ = try await book.web.callAsyncJavaScript("""
            await statsDirectGrid.loadWorkbook({name:'Audit',sheets:[{name:'BadScriptData',rows:100,columns:8,headerRow:false,
                cells:[{col:0,row:0,text:'40201',kind:'number'},{col:0,row:1,text:'#N/A',kind:'error'}]}]}); return true
            """,arguments:[:],in:nil,contentWorld:.page)
        try await wait("Script AI error sheet") { book.aiWorksheet?.sheetName == "BadScriptData" }
        let errorsBefore = mock.chats.count
        ai.input.string="What did you receive this time?"; ai.send()
        try await wait("Script AI omitted errors") { !ai.isBusy && mock.active == 0 }
        observe(mock.chats.count == errorsBefore+1 && ai.notice.stringValue.contains(ScriptAIContext.snapshotErrors) && mock.snapshots.isEmpty &&
                !mock.latest.contains("40201") && ai.conversation?.messages.last?["rData"] == "",
                "a worksheet omitted for errors leaves no Script AI local replay binding")
        ai.hide()
        try await auditImportedFormats(v,pane,mock,observe:observe)
        for (ok,description) in outcomes { try check(ok,description) }
    }
}

extension CopilotChecks {
    // Day and Rate are Excel-formatted numbers. Ratio, ISO text, quoted and escaped percent signs are controls.
    private static func auditImportedFormats(_ v:Viewer, _ pane:WorksheetAIPane, _ mock:FixtureHTTP,
                                             observe:(Bool,String)->Void) async throws {
        let url = URL(fileURLWithPath:FileManager.default.currentDirectoryPath).appendingPathComponent("Tests/Fixtures/Excel/ai-selection-units.xlsx")
        v.openExcelURL(url)
        try await wait("Excel units in the actual grid") {
            guard let doc=v.active, doc.workbookSourceURL == url, doc.pendingWorkbook == nil, doc.aiWorksheet?.sheetName == "Units" else { return false }
            return doc.gridPageReady && !doc.web.isLoading
        }
        guard let doc=v.active else { throw CopilotFailure.changed }
        v.openWorksheetAI(doc)
        try await wait("Units active") { pane.workbookID == doc.id && pane.visible }
        if pane.share.window == nil || pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
        try await wait("Units share") { pane.share.window != nil && pane.share.isEnabled && !pane.share.isHiddenOrHasHiddenAncestor }
        if pane.share.state == .off { pane.share.performClick(nil) }
        try await wait("Units consent") { pane.confirm.state == .on || (pane.confirm.window != nil && pane.confirm.isEnabled) }
        if pane.confirm.state == .off { pane.confirm.performClick(nil) }
        try await wait("Units approved") { pane.sendButton.isEnabled && pane.confirm.state == .on && pane.share.state == .on }
        let before = mock.requests.count
        func mean(_ col:Int, _ width:Int, _ height:Int, _ label:String) async throws -> String {
            _ = try await doc.web.evaluateJavaScript("statsDirectGrid.selectCells({x:\(col),y:1,width:\(width),height:\(height)});true")
            try await wait(label) { doc.aiWorksheet?.label == label }
            // The page publishes a new statsDirectGrid object at every render, so a wrapper put on the object of this
            // moment is lost at the next one (hosted run 51025246292: a render came between the wrapping and the
            // question, and the read went unrecorded). Every object the page publishes while the check listens is
            // wrapped as it is set.
            _ = try await doc.web.evaluateJavaScript("""
                (() => { const calls = [];
                  const keys = ['copilotSelection','worksheetAIData','tutorInfo','tutorData','aiHeadingCells','localSummaryData'];
                  const wrap = g => { if (!g) return g;
                    for (const key of keys) { const old = g[key]; if (!old || old.readAudit) continue;
                      const counted = (...a) => { calls.push(key); return old(...a) };
                      counted.readAudit = old; g[key] = counted; }
                    return g; };
                  let current = wrap(window.statsDirectGrid);
                  Object.defineProperty(window,'statsDirectGrid',{configurable:true,enumerable:true,
                    get:() => current, set:g => { current = wrap(g) }});
                  window.readAudit = {calls,keys};
                  return true; })()
                """)
            pane.input.string="What is the mean of the selected values?";pane.send()
            try await wait("local mean " + label) { !pane.isBusy }
            let calls = try await doc.web.evaluateJavaScript("""
                (() => { const {calls,keys} = window.readAudit, g = window.statsDirectGrid;
                    delete window.statsDirectGrid;
                    for (const key of keys) if (g && g[key] && g[key].readAudit) g[key] = g[key].readAudit;
                    window.statsDirectGrid = g;
                    delete window.readAudit; return calls; })()
                """) as? [String] ?? []
            let row = pane.conversationMessages.last ?? [:]
            let body = row["text"] ?? ""
            observe(calls == ["localSummaryData"] && mock.requests.count == before && row["localOnly"] == "true" && row["reads"] == nil,
                    "local \(label) no metadata, binding or dispatch, calls=\(calls) reply=\(body)")
            return body.replacingOccurrences(of:"(?<=[0-9]),(?=[0-9])",with:".",options:.regularExpression)
        }
        let both = try await mean(0,3,2,"A2:C3")
        observe(both.contains("Column A — mean = 2024-01-03.") && both.contains("Column B — mean = 37.5%.") &&
                both.contains("Column C — mean = 0.375."),"real Excel date, percentage and ordinary fraction means")
        let text = try await mean(3,1,2,"D2:D3")
        observe(text.contains(WorksheetEconomy.summaryInvalid),"ISO text is not treated as calendar data")
        let custom = try await mean(4,2,2,"E2:F3")
        observe(custom.contains("Column E — mean = 0.375.") && custom.contains("Column F — mean = 37.5%."),"quoted percent and custom percent format")
        let mixed = try await mean(6,1,2,"G2:G3")
        observe(mixed.contains(WorksheetEconomy.summaryInvalid),"mixed units do not give a misleading mean")
        let section = try await mean(7,2,2,"H2:I3")
        observe(section.contains("Column H — mean = 0.375.") && section.contains("Column I — mean = 37.5%."),"escaped percent and conditionally selected section")
        let cursor = try await mean(0,1,1,"A2")
        observe(cursor.contains(WorksheetEconomy.summaryUnavailable),"single cell cannot trigger whole-sheet fallback for a local mean")
        // What the provider is sent says which numbers are percentages held as fractions (Windows 5.4.13,
        // WorksheetValueFormat.Project). The number format itself never goes.
        _ = try await doc.web.evaluateJavaScript("statsDirectGrid.selectCells({x:1,y:1,width:2,height:2});true")
        try await wait("B2:C3") { doc.aiWorksheet?.label == "B2:C3" }
        let chats = mock.chats.count
        pane.input.string="Discuss these observations in B and C";pane.send()
        try await wait("reply about B and C") { !pane.isBusy && mock.active == 0 }
        let sent = mock.snapshots.first?["columns"] as? [[String:Any]] ?? []
        let rate = sent.first ?? [:], ratio = sent.last ?? [:]
        observe(mock.chats.count == chats+1 && sent.count == 2 && rate["unit"] as? String == "percent" &&
                rate["valuesAreFractions"] as? Bool == true && ratio["unit"] == nil && ratio["valuesAreFractions"] == nil,
                "a percentage column goes with its unit and an ordinary fraction without one: \(sent)")
    }
}
