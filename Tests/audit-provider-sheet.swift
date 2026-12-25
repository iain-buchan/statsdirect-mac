import Cocoa
import WebKit

extension CopilotChecks {
    /// The person's two ticks, from a worksheet that is not shared; `state` says why it is not. A sheet with hidden rows or columns
    /// withdraws an earlier agreement, and so does the sheet that replaces it: what is in view has changed.
    static func agreeToShare(_ pane: WorksheetAIPane, _ state: String) async throws {
        if pane.share.window == nil || pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
        try await wait("sharing available") {
            pane.view.layoutSubtreeIfNeeded()
            return pane.share.window != nil && !pane.share.isHiddenOrHasHiddenAncestor && pane.share.isEnabled
        }
        try check(pane.share.state == .off && pane.confirm.state == .off, state)
        pane.share.performClick(nil)
        try await wait("privacy confirmation") {
            pane.view.layoutSubtreeIfNeeded()
            return pane.confirm.window != nil && !pane.confirm.isHiddenOrHasHiddenAncestor && pane.confirm.isEnabled && !pane.sendButton.isEnabled
        }
        pane.confirm.performClick(nil)
        try await wait("sharing confirmed") { pane.share.state == .on && pane.confirm.state == .on && pane.sendButton.isEnabled }
    }

    /// Run from either synthetic app driver before returning to its Learning checks.
    /// Capture the request sent by Worksheet AI itself rather than asking the bridge for a snapshot.
    static func auditProviderSheet(_ v: Viewer, connection: LearningAuditConnection, returningTo learner: Document) async throws {
        let provider = v.aiService.provider
        let savedAnswer: String?
        switch connection {
        case .claude(let transport) where provider == .claude: savedAnswer = transport.response
        case .gemini where provider == .gemini: savedAnswer = nil
        default: throw CopilotFailure.changed
        }
        let book = v.newDocument(kind:"grid",title:"Synthetic sheet checks",url:v.root.appendingPathComponent("Grid/index.html"))
        defer {
            if case .claude(let transport) = connection, let savedAnswer { transport.response = savedAnswer }
            v.worksheetAI?.hide()
            v.remove(book)
            v.tabs.selectTabViewItem(learner.item)
        }
        try await wait("provider audit grid ready") { book.gridPageReady && !book.web.isLoading }
        v.openWorksheetAI(book)
        guard let pane = v.worksheetAI else { throw CopilotFailure.changed }
        let cursor = "selectCells({x:0,y:1,width:1,height:1})"
        func load(_ sheet: String, _ extra: String, _ selection: String, _ label: String, hidden: String = "[]") async throws {
            let sparse = sheet == "Sparse" || sheet == "Hidden"
            _ = try await book.web.callAsyncJavaScript("""
                await statsDirectGrid.loadWorkbook({name:'Synthetic',sheets:[{name:'\(sheet)',headerRow:true,
                  rows:\(sparse ? 3 : 40002),columns:\(sparse ? 16384 : 33),hiddenSpans:\(hidden),cells:[{col:0,row:0,text:'Response',kind:'text'},
                    {col:0,row:1,text:'2',kind:'number'},{col:0,row:2,text:'4',kind:'number'},\(extra)]}]});
                return true
                """,arguments:[:],in:nil,contentWorld:.page)
            try await wait("provider sheet " + sheet) { book.aiWorksheet?.sheetName == sheet && book.aiWorksheet?.headerRow == true }
            _ = try await book.web.evaluateJavaScript("statsDirectGrid." + selection + ";true")
            try await wait("provider selection " + label) {
                pane.visible && pane.workbookID == book.id && book.aiWorksheet?.label == label &&
                !v.aiService.isCheckingAccount && pane.sendButton.isEnabled
            }
        }
        func send(_ tag: String, columns indices: [Int], values: [[String?]], warning: String? = nil, earlier: Bool = true) async throws {
            let before = connection.count
            let prompt = "Discuss these observations QZ_CHECK_" + tag
            let answer = connection.answer("QZ_REPLY_" + tag)
            pane.input.string = prompt
            pane.send()
            try await wait("provider worksheet reply " + tag) { !pane.isBusy }
            let row = pane.conversationMessages.last
            try check(connection.count == before + 1 && row?["role"] == "assistant" && row?["text"] == answer,
                      provider.name + " " + tag + " receives exactly one answer")
            let (raw, json) = try connection.capture(prompt)
            let records = json["approvedSnapshots"] as? [[String:Any]] ?? []
            let reads = try JSONDecoder().decode([WorksheetAIRead].self,from:Data((row?["reads"] ?? "").utf8))
            if let warning {
                let notice = StreamingChecks.label(pane.view, "worksheet-ai-notice")
                let exact = provider == .gemini ? raw == prompt : json["currentQuestion"] as? String == prompt
                // No cell of the worksheet left out goes, and no receipt or R binding is kept for it. The conversation so far
                // still goes with the question, as on Windows (Gemini has the question alone), except what was said before
                // sharing was withdrawn.
                let warned: Bool = exact && notice.contains(warning) && pane.noticeWarns
                let nothingKept: Bool = records.isEmpty && reads.isEmpty && row?["rData"] == nil && !raw.contains("QZ_BLOCKED")
                let earlierGoes: Bool = provider == .gemini || raw.contains("QZ_REPLY_SPARSE") == earlier
                let omitted: String = provider.name + " " + tag + " warns after the reply with no cells, receipt or binding"
                try check(warned && nothingKept && earlierGoes, omitted)
                return
            }
            let record = records.first, cols = record?["columns"] as? [[String:Any]] ?? []
            let actual = cols.map { column in (column["values"] as? [Any] ?? []).map { $0 as? String } }
            let lastRow: Int = tag == "ROW" ? 2 : 3
            let asked: Bool = json["currentQuestion"] as? String == prompt && records.count == 1
            let rows: Bool = record?["firstRow"] as? Int == 2 && record?["lastRow"] as? Int == lastRow
            let columns: Bool = cols.compactMap { $0["index"] as? Int } == indices && actual == values
            let retained: String = provider.name + " " + tag + " retains the original columns, rows and missing values only"
            try check(asked && rows && columns && !raw.contains("QZ_OUTSIDE") && reads.count == 1, retained)
            if tag == "SPARSE" {
                let binding = record?["rCode"] as? String ?? ""
                try check(record?["scope"] as? String == "worksheet" && binding.contains("column_16383") &&
                          reads.first?.ranges == ["A1 (headings)","A2:A3","XFD2:XFD3"] && reads.first?.partial == false,
                          provider.name + " sparse receipt and R binding retain XFD")
            }
        }

        try await load("TwoColumns","{col:1,row:2,text:'5',kind:'number'},{col:2,row:0,text:'QZ_OUTSIDE',kind:'text'},{col:2,row:2000,text:'17',kind:'number'}",
                       "selectColumns([[0,2]])","A:B")
        try await agreeToShare(pane, provider.name + " new worksheet starts private")
        try await send("COLUMNS",columns:[0,1],values:[["2","4"],[nil,"5"]])
        try await load("SingleRow","{col:32,row:0,text:'QZ_OUTSIDE',kind:'text'},{col:32,row:10,text:'89',kind:'number'}",
                       "selectRows([[1,2]])","2:2")
        try await send("ROW",columns:[0],values:[["2"]])
        try await load("Sparse","{col:16383,row:2,text:'5',kind:'number'}",cursor,"A2")
        try await send("SPARSE",columns:[0,16383],values:[["2","4"],[nil,"5"]])
        try await load("Large","{col:0,row:4000,text:'QZ_BLOCKED',kind:'text'}",cursor,"A2")
        try await send("LARGE",columns:[],values:[],warning:ScriptAIContext.snapshotTooLarge)
        try await load("Hidden","{col:16383,row:2,text:'QZ_BLOCKED',kind:'text'}",cursor,"A2",
                       hidden:"[{columns:true,first:16383,last:16383}]")
        try await agreeToShare(pane, provider.name + " a hidden column withdraws sharing")
        try await send("HIDDEN",columns:[],values:[],warning:ScriptAIContext.snapshotHidden,earlier:false)
        try await load("Errors","{col:1,row:2,text:'#N/A',kind:'error'},{col:0,row:3,text:'QZ_BLOCKED',kind:'text'}",cursor,"A2")
        try await agreeToShare(pane, provider.name + " a sheet with no hidden column in its place withdraws sharing")
        try await send("ERROR",columns:[],values:[],warning:ScriptAIContext.snapshotErrors,earlier:false)
    }
}
