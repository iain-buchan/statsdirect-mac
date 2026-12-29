import Cocoa
import CoreFoundation

/// One bounded read of a worksheet, as AI Assist's local "Data used" receipt lists it: the workbook as the
/// Document names it, the sheet, the ranges read (row-1 headings that travelled as column titles as a separate
/// "(headings)" range) and whether the read covered less than the sheet's used range. It stays in the app.
struct WorksheetAIRead: Codable, Equatable {
    let workbook: String
    let sheet: String
    let ranges: [String]
    let partial: Bool

    /// "Fictional.xlsx · Parametric · A1:B1 (headings), A2:B10 (part of the worksheet’s used range)"
    var line: String {
        [workbook, sheet, ranges.joined(separator: ", ")].joined(separator: " · ") + (partial ? " (part of the worksheet’s used range)" : "")
    }

    static func columnName(_ index: Int) -> String {
        var column = index + 1
        var letters: [UInt8] = []
        while column > 0 {
            column -= 1
            letters.append(65 + UInt8(column % 26))
            column /= 26
        }
        return String(decoding: letters.reversed(), as: UTF8.self)
    }

    /// Adjacent columns become one A1 range ("A2:B10"); others are listed separately. The row-1 headings that travelled
    /// as titles come first, as their own "(headings)" ranges, as on Windows.
    static func ranges(columns: [Int], headingColumns: [Int], firstRow: Int, lastRow: Int, hiddenRows: String? = nil) -> [String] {
        func runs(_ columns: [Int]) -> [(Int, Int)] {
            var runs: [(Int, Int)] = []
            for column in Set(columns).sorted() {
                if let last = runs.last, column == last.1 + 1 { runs[runs.count - 1].1 = column } else { runs.append((column, column)) }
            }
            return runs
        }
        func area(_ run: (Int, Int), _ top: Int, _ bottom: Int) -> String {
            let first = columnName(run.0) + String(top), last = columnName(run.1) + String(bottom)
            return first == last ? first : first + ":" + last
        }
        return runs(headingColumns).map { area($0, 1, 1) + " (headings)" } + runs(columns).map { area($0, firstRow, lastRow) + (hiddenRows.map { " (without hidden \($0))" } ?? "") }
    }
}

/// Read-only, per-question access. No document names or contents enter the
/// provider request until the pane has checked the user's sharing confirmation.
@MainActor final class ScriptAIContext {
    unowned let viewer: Viewer
    let script: Document?
    let report: Document?
    let workbook: Document?
    private let version: Int?
    private let initialSelection: WorksheetAIState?
    private let consentRevision: Int?
    private let scriptSnapshot: [String:Any]?
    private let scriptSnapshotCut: (sourceEnd: Bool, outputStart: Bool)
    private var reportSnapshot: [String:Any]?
    private let reportRevision: Int?
    private let reportResultID: String?
    private let worksheetReport: Document?
    private let worksheetReportRevision: Int?
    /// Supplied only by the source note of this question's approved foreground report.
    var reportRange: AIQuestionNotes.RecordedRange?
    private(set) var selectionFingerprint: String?
    private enum RowRequest: Equatable {
        case automatic, selection, all, count(Int)

        // Never take an override from tool arguments, earlier replies or worksheet text.
        // Unless the user expressly asks for all observations, stay inside the selection.
        init(_ question: String) {
            func contains(_ pattern: String) -> Bool {
                question.range(of: pattern, options: [.regularExpression, .caseInsensitive]) != nil
            }
            if contains(#"\b(?:selection|selected|highlighted|highlighting)\b"#) { self = .selection; return }
            self = .automatic
            guard !contains(#"\b(?:not|except|excluding|without|never|don['’]t)\b"#) else { return }
            if contains(#"\b(?:all\s+(?:the\s+)?(?:rows|pairs|observations|records|data)|(?:entire|full|whole)\s+(?:columns?|dataset|data\s+set|sample|worksheet))\b"#) {
                self = .all
                return
            }
            // "All five pairs" must not authorise nine just because it says "all".
            guard let range = question.range(of: #"\ball\s+[\p{L}\d-]+\s+(?:pairs|rows|observations|records)\b"#,
                                             options: [.regularExpression, .caseInsensitive]),
                  let token = question[range].split(whereSeparator: \.isWhitespace).dropFirst().first else { return }
            let numbers = NumberFormatter()
            numbers.locale = Locale(identifier: "en")
            numbers.numberStyle = .spellOut
            if let n = Int(token) ?? numbers.number(from: token.lowercased())?.intValue, n > 0 { self = .count(n) }
        }
    }
    private var rowRequest = RowRequest.automatic
    /// Whether the user has said in this conversation that AI Assist may read this report. When they have not, the pane
    /// is told to ask them (it ends the turn and shows StatsDirect's own question), and nothing of the report is read.
    private let worksheetReportAllowed: ((Document) -> Bool)?
    let rSource: String
    private(set) var rData = ""
    /// AI Assist's rules (the Windows LearningInfo boundary): the overview gives the workbook's structure only, so row-1
    /// headings and cell values travel only through the bounded read, and every read is recorded for the receipt.
    let worksheetAssist: Bool
    private let automaticExample: Bool
    /// The bounded reads whose results ChatGPTTutor sent for this question, in order and without repeats (worksheetAssist only).
    private(set) var reads: [WorksheetAIRead] = []
    /// Keep each binding with its own scope. A discovery read and the subsequent full read
    /// can have the same column names and different values, even within a single turn.
    private struct WorksheetInput {
        let id: String
        let code: String
        var receipt: WorksheetAIRead?
        let subset: String?
        let selected: Bool
        let matchesReport: Bool
    }
    private var pendingReads: [String:WorksheetInput] = [:]
    private var deliveredInputs: [WorksheetInput] = []
    private let active: () -> Bool
    init(viewer: Viewer, script: Document?, workbook: Document?, report: Document? = nil, reportResultID: String? = nil,
         usesSessionConsent: Bool = true, worksheetAssist: Bool = false, automaticExample: Bool = false,
         worksheetReport: Document? = nil, worksheetReportAllowed: ((Document) -> Bool)? = nil, active: @escaping () -> Bool) {
        self.rSource=script?.rConsolePane?.sourceText ?? (script?.rPane?.language == "R" ? script?.rPane?.editor.string ?? "" : "")
        self.consentRevision=usesSessionConsent ? viewer.aiSharing.revision : nil
        self.initialSelection=workbook?.aiWorksheet
        self.worksheetAssist=worksheetAssist
        self.automaticExample=automaticExample
        self.viewer=viewer; self.script=script; self.workbook=workbook; self.version=workbook?.gridVersion; self.active=active
        self.report=report; self.reportRevision=report?.reportRevision; self.reportResultID=reportResultID
        // The report in front is offered whenever the workbook is shared, by the user's own confirmation or by the automatic
        // sharing of the unchanged example workbook. Its results are read only after the user has answered Yes to
        // StatsDirect's own question about that report (Windows ScriptAIPane.cs, Iain's ruling of 29 November 2026).
        let resultsReport = worksheetAssist && workbook != nil ? worksheetReport : nil
        self.worksheetReport = resultsReport
        self.worksheetReportAllowed = resultsReport == nil ? nil : worksheetReportAllowed
        self.worksheetReportRevision = resultsReport?.reportRevision
        let captured: (snapshot: [String:Any], cut: (sourceEnd: Bool, outputStart: Bool))?
        if let script, let pane=script.rConsolePane {
            captured=Self.captureScript(script,source:pane.sourceText,output:pane.outputText,language:"R",running:pane.isBusy)
        } else if let script, let pane=script.rPane {
            captured=Self.captureScript(script,source:pane.editor.string,output:pane.console.string,language:pane.language,running:pane.isRunning)
        } else { captured=nil }
        scriptSnapshot=captured?.snapshot
        scriptSnapshotCut=captured?.cut ?? (false,false)
    }

    private static func captureScript(_ script: Document, source: String, output: String, language: String, running: Bool)
        -> (snapshot: [String:Any], cut: (sourceEnd: Bool, outputStart: Bool)) {
        let prefix = source.prefix(12000), suffix = output.suffix(8000)
        let sourceClipped = prefix.endIndex != source.endIndex, outputClipped = suffix.startIndex != output.startIndex
        let sourceCut = sourceClipped && prefix.last?.isNewline != true && !source[prefix.endIndex].isNewline
        let outputCut = outputClipped && suffix.first?.isNewline != true && !output[output.index(before:suffix.startIndex)].isNewline
        let snapshot: [String:Any] = ["documentId":script.id,"title":script.title,"kind":"script","language":language,
                                      "script":String(prefix),"output":String(suffix),"truncated":sourceClipped || outputClipped,
                                      "running":running,"snapshot":true]
        return (snapshot,(sourceCut,outputCut))
    }
    var tools: [[String:Any]] {
        let standard = TutorTools.definitions.filter { row in
            switch row["name"] as? String {
            case "statsdirect_workspace", "statsdirect_method_help": return true
            case "statsdirect_read_data": return workbook != nil
            case "statsdirect_read_document": return script != nil || report != nil
            default: return false
            }
        }.map { row in
            var tool=row
            switch tool["name"] as? String {
            case "statsdirect_workspace" where worksheetAssist:
                tool["description"]="List the approved workbook's sheets, their row and column extents, column letters and the current selection. It gives no column headings or cell values: read those with statsdirect_read_data. Hidden worksheets are not listed. When a worksheet has hidden or filtered-out rows or columns, hidden names them: reads leave them out, as StatsDirect's analyses do. Do not count hidden rows as data. No unapproved documents are exposed."
            case "statsdirect_workspace": tool["description"]="List only documents approved for this question, with worksheet headings and selections. No unapproved documents are exposed."
            case "statsdirect_read_document": tool["description"]="Read the approved, fixed report or script/output snapshot. Returns explicit bounds and truncation. Does not read other documents, run R or alter content."
            case "statsdirect_read_data" where worksheetAssist:
                tool["description"]="Read cells from the approved workbook. For its current selection, pass only the documentId returned by statsdirect_workspace. Keep reads within selected rows unless the user asks for all observations or you need the approved report's recorded range. For explicit ranges, use numeric sheetIndex and column indexes from that tool (0-based) and 1-based worksheet rows. Start with firstDataRow to read data below headings. If a request includes row 1 and it holds column names, that row supplies titles and is excluded from values. Values preserve missing cells and their original text. Rows at the end of the request that are blank in every requested column are left out and named in blankRowsOmitted. Hidden or filtered-out rows and columns are left out, as in StatsDirect's analyses, and named in hiddenLeftOut; worksheetRows then gives the rows of the values, in order. At most 32 columns and 4,000 cells per read; never silently sampled. complete describes the requested range only. Check rowCoverage.firstDataRow, lastDataRow, hasEarlierRows and hasLaterRows for those columns. Read all intended rows before using them for analysis. For R code, use the fixed .statsdirect_data bindings in the returned rCode. StatsDirect shows the user the ranges each reply read. No engine execution is available."
            case "statsdirect_read_data": tool["description"]="Read cells from the approved workbook. Defaults to its selected or used range. Rows are 1-based worksheet numbers; columns and sheetIndex are 0-based. Values preserve missing cells and their original text. Rows at the end of the request that are blank in every requested column are left out and named in blankRowsOmitted. Hidden or filtered-out rows and columns are left out, as in StatsDirect's analyses, and named in hiddenLeftOut; worksheetRows then gives the rows of the values, in order. At most 32 columns and 4,000 cells per read; never silently sampled. No engine execution is available."
            default: break
            }
            return tool
        }
        return worksheetReport == nil ? standard : standard + [ReportAIContext.worksheetAnalysisResultsTool]
    }
    func check() throws {
        try TutorPolicy.check(); try Task.checkCancellation()
        guard active() else { throw CancellationError() }
        if let consentRevision, (script != nil || report != nil || workbook != nil), viewer.aiSharing.revision != consentRevision {
            throw ChatGPTTutor.Failure(message:"The selected data document changed. Confirm sharing for the new document before sending again.")
        }
        for doc in [script,report,workbook].compactMap({$0}) {
            guard viewer.documents.contains(where:{$0 === doc}) else { throw ChatGPTTutor.Failure(message:"A shared document was closed. Send again to choose the current context.") }
        }
        if automaticExample, workbook?.isDistributedExample != true || workbook?.fileBusy != false {
            throw ChatGPTTutor.Failure(message: "The example workbook is no longer available for automatic sharing.")
        }
        if let workbook, workbook.gridVersion != version { throw ChatGPTTutor.Failure(message:"The workbook changed after confirmation. Send a new question to use its current contents.") }
    }
    // Check the edit flag and worksheet names in the same WebKit evaluation as the read, before a native state event arrives.
    private var exampleReadGuard: String {
        guard automaticExample else { return "" }
        let names = (workbook?.distributedExampleSheetNames ?? []).map { viewer.jsString($0) }.joined(separator: ",")
        return "if (grid.isWorkbookEdited?.() !== false || grid.matchesWorksheetNames?.([\(names)]) !== true) throw new Error('The example workbook has changed.'); "
    }
    // Capture the selection once, before the provider receives the question.
    func prepareWorksheetRead(for question: String) async throws {
        guard worksheetAssist, let workbook else { return }
        try check()
        let info = try await viewer.learningJavaScript(workbook,
            "({fingerprint: window.statsDirectGrid.aiSelectionFingerprint()})")
        try check()
        guard let fingerprint = info["fingerprint"] as? String else {
            throw ChatGPTTutor.Failure(message: "Check the worksheet selection and ask again.")
        }
        selectionFingerprint = fingerprint
        rowRequest = RowRequest(question)
    }

    // In the same WebKit call as the read. Changing the sheet, selection or heading
    // setting must not silently retarget a question while the model is replying.
    private var selectionGuard: String {
        guard let fingerprint = selectionFingerprint else { return "" }
        return "if (grid.aiSelectionFingerprint() !== \(viewer.jsString(fingerprint))) return {selectionError:'The worksheet selection changed. Ask the user to send the question again with the intended range selected.'}; "
    }

    private func checkSelection(_ result: [String:Any]) throws {
        if let problem = result["selectionError"] as? String { throw ChatGPTTutor.Failure(message: problem) }
    }

    /// A local statistic requires an explicit block. It must not fetch an implicit whole
    /// worksheet, names, column coverage, a report, or an R binding to discover that fact.
    func localSelection() async throws -> [String:Any]? {
        try check()
        guard worksheetAssist, let workbook, initialSelection == workbook.aiWorksheet else { throw AIDataFailure.changed }
        let read = try await viewer.learningJavaScript(workbook, """
            (() => { const grid = window.statsDirectGrid; \(exampleReadGuard)\(selectionGuard)
              return grid.localSummaryData(); })()
            """)
        try check()
        try checkSelection(read)
        guard initialSelection == workbook.aiWorksheet else { throw AIDataFailure.changed }
        switch read["blocked"] as? String {
        case nil: break
        case "hidden": throw AIDataFailure.hidden
        case "cells": throw AIDataFailure.cells(viewer.aiService.provider.name)
        default: throw AIDataFailure.selection(viewer.aiService.provider.name)
        }
        return read["empty"] as? Bool == true ? nil : read
    }

    func overview() async throws -> [String:Any] {
        try check(); var documents: [[String:Any]]=[]
        if let script { documents.append(["documentId":script.id,"title":script.title,"kind":"script","language":scriptSnapshot?["language"] as? String ?? "R","operation":script.operationName ?? ""]) }
        if let report { documents.append(["documentId":report.id,"title":reportSnapshot?["title"] as? String ?? String(report.title.prefix(200)),"kind":"report"]) }
        if let workbook {
            let info=try await viewer.learningJavaScript(workbook,
                "(() => { const grid = window.statsDirectGrid; \(exampleReadGuard)\(selectionGuard)return grid.tutorInfo(); })()")
            try check()
            try checkSelection(info)
            documents.append(["documentId":workbook.id,"title":workbook.title,"kind":"grid","worksheet":worksheetAssist ? Self.structure(info) : info])
        }
        return ["documents":documents,"sharing":documents.isEmpty ? "Question and conversation only; no application documents are shared." : "Only the listed documents are shared for this question. Reports and script/output are fixed snapshots; workbook reads are bounded and reject content changes."]
    }
    /// The overview AI Assist sends: the fields named here and nothing else, so a field added to tutorInfo later
    /// cannot leak headings. Column titles are left out; `withheld` (a heading that looks like a person identifier,
    /// which the bounded read refuses) is kept, as it carries no heading text and stops a read that would fail.
    static func structure(_ info: [String:Any]) -> [String:Any] {
        let sheetKeys: Set<String> = ["index","name","hidden","firstDataRow","lastDataRow","columnCount","columnsTruncated","selection","range","noncontiguousRows"]
        let sheets = (info["sheets"] as? [[String:Any]] ?? []).map { sheet -> [String:Any] in
            var kept = sheet.filter { sheetKeys.contains($0.key) }
            kept["columns"] = (sheet["columns"] as? [[String:Any]] ?? []).map { column -> [String:Any] in
                var shown: [String:Any] = [:]
                if let index = column["index"] { shown["index"] = index }
                if let letter = column["letter"] { shown["letter"] = letter }
                if column["withheld"] as? Bool == true { shown["withheld"] = true }
                return shown
            }
            return kept
        }
        var structure: [String:Any] = ["sheets":sheets]
        if let active = info["activeSheet"] { structure["activeSheet"] = active }
        return structure
    }
    /// The program's own lines for this question (AIQuestionNotes), from what was approved and read for it: the focused
    /// result of the shared report (the one asked about, else the selected one, else the latest) with its source when the
    /// workbook is shared too, or the shared script and its output. Read it after context(). Worksheet AI Assist adds its own.
    var questionNotes: [String] { get async {
        guard !worksheetAssist else { return [] }
        var notes: [String] = []
        if let report, let focus = reportSnapshot?["focusedResult"] as? [String:Any], let id = focus["id"] as? String,
           let entry = report.reportEntries?.first(where: { $0.id == id }) {
            // The displayed text is what the assistant is given; the result's own body covers a long result cut at 6,000 characters.
            notes += AIQuestionNotes.forReportResult(operation: entry.operation,
                body: (focus["text"] as? String ?? "") + "\n" + (entry.editedBody ?? entry.body))
            // The displayed levels of its mean interval and then of its limits of agreement, from the text sent, after the
            // agreement and direction lines (Windows QuestionLines.ForSnapshot and ForResult).
            if let mean = focus["pairedMeanConfidencePercent"] as? NSDecimalNumber { notes.append(AIQuestionNotes.meanLevel(mean)) }
            if notes.contains(AIQuestionNotes.reportAgreementIncluded), let level = focus["agreementRCodeNote"] as? String { notes.append(level) }
            if let workbook, let source = await AIQuestionNotes.dataSource(record:entry.record,in:workbook) { notes.append(source) }
        } else if let scriptSnapshot, scriptSnapshot["language"] as? String == "R" {
            notes += AIQuestionNotes.forScript(source:scriptSnapshot["script"] as? String ?? "",
                                               output:scriptSnapshot["output"] as? String ?? "",
                                               truncated:scriptSnapshot["truncated"] as? Bool == true,
                                               sourceEndsMidLine:scriptSnapshotCut.sourceEnd,
                                               outputStartsMidLine:scriptSnapshotCut.outputStart)
        }
        if workbook != nil { notes.append(AIQuestionNotes.dataAvailable) }
        return notes
    } }
    /// What the pane says after a question that went without cells because the worksheet in view could not be sent whole
    /// (Windows 5.4.12, WorksheetContext.cs). The third is the Mac's own: it does not share cells that hold errors.
    static let snapshotTooLarge = "No cells went with that question: this worksheet is too large to send whole. To include data, select the cells your question is about, at most 4,000 cells in up to 32 columns, and ask again."
    static let snapshotHidden = "No cells went with that question: this worksheet has hidden rows or columns. To include data, show them or select a block of visible cells, and ask again."
    static let snapshotErrors = "No cells went with that question: this worksheet has cells that hold errors. To include data, correct them or select a block of cells without errors, and ask again."
    /// Why this question went without cells though its workbook is shared, for the pane to show where the reply ends.
    private(set) var snapshotNotice: String?
    /// A provider without tools cannot request a narrower read later. Supply only what was explicitly approved: the
    /// selected block of cells, or, with no block selected (one cell, several separate areas), the whole worksheet in view
    /// when it can be sent whole, as on Windows from 5.4.12 ("just send the whole workbook and allow Gemini to work out
    /// what the user wants", Iain, 21 December 2026). Grid/tutor-data.mjs copilotSelection holds the rule.
    func approvedSnapshot() async throws -> ApprovedAIContext {
        try check()
        snapshotNotice = nil
        var records = [[String:Any]]()
        if let scriptSnapshot { records.append(scriptSnapshot) }
        if report != nil { records.append(try await readReport()) }
        if worksheetReport != nil {
            let page = try await readWorksheetReport([:])
            guard page["results"] != nil else { throw CancellationError() }
            records.append(page)
        }
        var read: [String:Any]?
        if let workbook {
            guard initialSelection == workbook.aiWorksheet else { throw AIDataFailure.changed }
            let selection = try await viewer.learningJavaScript(workbook, """
                (() => { const grid = window.statsDirectGrid; \(exampleReadGuard)\(selectionGuard)
                  return {fingerprint:grid.aiSelectionFingerprint(), area:grid.copilotSelection()}; })()
                """)
            try check()
            guard let fingerprint = selection["fingerprint"] as? String, let area = selection["area"] as? [String:Any] else {
                throw AIDataFailure.changed
            }
            selectionFingerprint = fingerprint
            let provider = viewer.aiService.provider.name
            switch area["blocked"] as? String {
            case nil: break
            case "hidden": throw AIDataFailure.hidden
            case "cells": throw AIDataFailure.cells(provider)
            default: throw AIDataFailure.selection(provider)
            }
            switch area["notice"] as? String {
            case "large": snapshotNotice = Self.snapshotTooLarge
            case "hidden": snapshotNotice = Self.snapshotHidden
            default: break
            }
            let whole = area["whole"] as? Bool == true
            if area["empty"] as? Bool != true {
                guard let columns = area["columns"] as? [Int], (1...32).contains(columns.count),
                      let first = area["firstRow"] as? Int, let last = area["lastRow"] as? Int,
                      (1...1_048_576).contains(first), last >= first, last <= 1_048_576,
                      (last-first+1)*columns.count <= 4000, let index = area["sheetIndex"] as? Int else {
                    throw AIDataFailure.selection(provider)
                }
                let args: [String:Any] = ["documentId":workbook.id,"sheetIndex":index,"columns":columns,"firstRow":first,"lastRow":last]
                // The whole worksheet is the program's own choice of cells, whatever rows the question's words name.
                let asked = rowRequest
                if whole { rowRequest = .automatic }
                defer { rowRequest = asked }
                let previousBindings = rData
                var data = try await call("statsdirect_read_data",args)
                if whole, data["hasStaleFormulas"] as? Bool != true, data["hasErrors"] as? Bool == true {
                    // Nothing selected asked for these cells: the question goes without them and the pane says why.
                    if let id = data["datasetId"] as? String { pendingReads.removeValue(forKey:id) }
                    // The Script host builds a local R replay binding as it reads, before this omission decision.
                    rData = previousBindings
                    snapshotNotice = Self.snapshotErrors
                    data = [:]
                }
                guard data["hasStaleFormulas"] as? Bool != true, data["hasErrors"] as? Bool != true else {
                    throw ChatGPTTutor.Failure(message:"Check the selection for cell errors or formula results that cannot be used before sharing.")
                }
                // Coverage and the subset warning describe other rows. They
                // belong to the local receipt and exported R script. Only the
                // selected cells and their usable binding go to this provider.
                // The binding the read built for the exported script (with each column's type, kept local) begins with the
                // subset comment when there is one; the provider gets the binding alone.
                if data.removeValue(forKey:"rowCoverage") != nil, let code = data["rCode"] as? String, code.hasPrefix("# "),
                   let end = code.firstIndex(of: "\n") {
                    data["rCode"] = String(code[code.index(after: end)...])
                }
                ConversationRScript.removeLocalFields(&data, units: true)
                // Without headings, or with an empty heading cell, a title is only a position ("Column A"). A real Copilot
                // guessed which one was "After". `call` has already said so, as it does for ChatGPT's reads.
                if let note = Self.titleNote(data) { data["columnTitles"] = note }
                // The read's own header-row marker stays behind, as on Windows (5.4.13, d8977af0): a real Gemini told the
                // user of it as a fault in the data. The sentence above has already said when a title is only a position.
                // The local receipt and the R script were made from the full read.
                data.removeValue(forKey: "headerRow")
                if whole, !data.isEmpty {
                    // The assistant is told that these are not a choice of columns, and which cells are highlighted when
                    // that is more than the lone cell.
                    data["scope"] = "worksheet"
                    // Empty leading rows are outside the compact whole-sheet read. They do not make it a subset.
                    if let id = data["datasetId"] as? String, let receipt = pendingReads[id]?.receipt, receipt.partial {
                        pendingReads[id]?.receipt = WorksheetAIRead(workbook:receipt.workbook, sheet:receipt.sheet,
                                                                   ranges:receipt.ranges, partial:false)
                    }
                    if let highlighted = area["highlighted"] as? String, !highlighted.isEmpty { data["highlighted"] = highlighted }
                }
                if !data.isEmpty { records.append(data); read = data }
            }
        }
        try check()
        return ApprovedAIContext(records:records, validate: { [self] in
            try check()
            if let workbook {
                let state = try await viewer.learningJavaScript(workbook, """
                    (() => { const grid = window.statsDirectGrid; \(exampleReadGuard)\(selectionGuard)
                      return {valid:!grid.copilotSelection().blocked}; })()
                    """)
                guard state["valid"] as? Bool == true, initialSelection == workbook.aiWorksheet else { throw AIDataFailure.changed }
            }
            try check()
            if let report, report.reportRevision != reportRevision { throw AIDataFailure.changed }
            if let worksheetReport {
                try checkReport(worksheetReport)
                guard worksheetReportAllowed?(worksheetReport) == true else { throw AIDataFailure.changed }
            }
        }, check: { [self] in try check() }, delivered: { [self] in
            if let read { delivered("statsdirect_read_data",read) }
        })
    }

    /// Windows' words (5.4.4) for a read with headings in which a column's heading cell is empty, so that its title is its
    /// letter. Row 1 is then the heading row, as it always is on Windows.
    static let emptyHeadingTitles = "Titles of the form \"Column A\" are column positions, not headings: row 1 of those columns holds no text. If the question asks about one column by a name that is not a title here, do not guess which it is: name the columns supplied, ask which one is meant, and say that typing a heading in row 1 names the column."
    /// The sentence a worksheet read carries when any of its titles is only a column position, as on Windows (5.4.4): every
    /// read, whether ChatGPT asks for it or it goes with the selection to Claude or Copilot. Without headings every title is
    /// a position, and the Mac's own sentence names the box; with them, only a column whose heading cell is empty, titled
    /// "Column " and its letter. None when every title is a heading.
    static func titleNote(_ read: [String:Any]) -> String? {
        if let note = read["columnTitles"] as? String { return note }   // the read's own, when the row of the headings is hidden
        if read["headerRow"] as? Bool == false { return positionTitles }
        let columns = read["columns"] as? [[String:Any]] ?? []
        let positions = columns.contains { column in
            guard let index = column["index"] as? Int else { return false }
            return column["title"] as? String == "Column " + WorksheetAIRead.columnName(index)
        }
        return positions ? emptyHeadingTitles : nil
    }
    static let positionTitles = "These titles are column positions, not the worksheet's headings, which were not supplied because First row has column names is not ticked. If the question asks about one column by a name that is not a title here, do not guess which it is: name the columns supplied, ask which one is meant, and say that ticking First row has column names supplies the headings."

    func context() async throws -> String {
        if report != nil { _ = try await readReport() }
        var payload=try await overview()
        if let scriptSnapshot { payload["currentScript"]=scriptSnapshot }
        if let reportSnapshot { payload["currentReport"]=reportSnapshot }
        var json=String(decoding:try JSONSerialization.data(withJSONObject:payload,options:[.sortedKeys]),as:UTF8.self)
        if json.count>28000 {
            // Keep the initial reference valid and bounded. Detailed worksheet
            // headings and document snapshots remain available through scoped tools.
            payload["documents"]=[script,report,workbook].compactMap{$0}.map{["documentId":$0.id,"kind":$0.kind,"title":String($0.title.prefix(200))]}
            payload["currentScript"]=nil;payload["currentReport"]=nil;payload["readDetailsWithTools"]=true
            json=String(decoding:try JSONSerialization.data(withJSONObject:payload,options:[.sortedKeys]),as:UTF8.self)
        }
        return json
    }
    private func readReport() async throws -> [String:Any] {
        try check()
        if let reportSnapshot { return reportSnapshot }
        guard let report else { throw ChatGPTTutor.Failure(message:"That report was not approved for this question.") }
        guard report.reportRevision == reportRevision else { throw ChatGPTTutor.Failure(message:"The report changed after confirmation. Send a new question to use its current contents.") }
        let snapshot=try await ReportAIContext.snapshot(viewer:viewer,document:report,resultID:reportResultID)
        try check()
        guard report.reportRevision == reportRevision else { throw ChatGPTTutor.Failure(message:"The report changed while preparing the snapshot. Send a new question to use its current contents.") }
        reportSnapshot=snapshot
        return snapshot
    }
    private func readWorksheetReport(_ arguments: [String:Any]) async throws -> [String:Any] {
        let offset: Int
        if let raw = arguments["offset"] {
            guard let number = raw as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID(),
                  let integer = raw as? Int, integer >= 0 else {
                throw ChatGPTTutor.Failure(message: "Choose a non-negative result offset.")
            }
            offset = integer
        } else { offset = 0 }
        guard let report = worksheetReport else {
            throw ChatGPTTutor.Failure(message: "There is no approved report in front for this question.")
        }
        try checkReport(report)
        guard worksheetReportAllowed?(report) == true else {
            // Nothing of the report is read or sent. The pane ends the turn here and StatsDirect asks the user itself.
            return ["state": "awaiting_permission",
                    "message": "StatsDirect is asking the user whether you may read this report. Nothing was read. Stop and wait for their answer."]
        }
        let results = try await ReportAIContext.analysisResults(viewer: viewer, document: report, offset: offset)
        try checkReport(report)
        return results
    }

    private func checkReport(_ report: Document) throws {
        try check()
        guard viewer.active === report, viewer.documents.contains(where: { $0 === report }),
              report.reportRevision == worksheetReportRevision else {
            throw ChatGPTTutor.Failure(message: "The report in front has changed. Send your question again with the report you want to use in front.")
        }
    }

    func call(_ name: String, _ arguments: [String:Any]) async throws -> [String:Any] {
        try check()
        guard let spec=tools.first(where:{$0["name"] as? String==name}),
              let schema=spec["inputSchema"] as? [String:Any], let properties=schema["properties"] as? [String:Any],
              Set(arguments.keys).isSubset(of:Set(properties.keys)),
              (schema["required"] as? [String] ?? []).allSatisfy({arguments[$0] != nil}) else { throw ChatGPTTutor.Failure(message:"This question does not allow that AI action.") }
        switch name {
        case "statsdirect_workspace": return try await overview()
        case ReportAIContext.analysisResultsToolName: return try await readWorksheetReport(arguments)
        case "statsdirect_read_document":
            if let report, arguments["documentId"] as? String==report.id { return try await readReport() }
            guard let script, arguments["documentId"] as? String==script.id, let scriptSnapshot else { throw ChatGPTTutor.Failure(message:"That document was not approved for this question.") }
            return scriptSnapshot
        case "statsdirect_read_data":
            guard let workbook, arguments["documentId"] as? String==workbook.id else { throw ChatGPTTutor.Failure(message:"That workbook was not approved for this question.") }
            var options=arguments; options.removeValue(forKey:"documentId")
            let json=String(decoding:try JSONSerialization.data(withJSONObject:options),as:UTF8.self)
            guard worksheetAssist else {
                var result=try await viewer.learningJavaScript(workbook,"(() => { const grid = window.statsDirectGrid; \(selectionGuard)return grid.tutorData(\(json)); })()")
                try checkSelection(result)
                try check()
                try Self.refuseUnavailable(result)
                result["datasetId"]=UUID().uuidString
                let code=try ConversationRScript.dataset(result)
                result["rCode"]=code; rData += code + "\n"
                ConversationRScript.removeLocalFields(&result, units: !viewer.aiService.isChatGPT)
                if let note = Self.titleNote(result) { result["columnTitles"] = note }
                return result
            }
            var scope: [String:Any] = ["selectedOnly":rowRequest == .selection, "allRows":rowRequest == .all]
            if case let .count(n) = rowRequest { scope["requestedCount"] = n }
            let sourceReport = reportRange != nil && rowRequest == .automatic ? worksheetReport : nil
            if let sourceReport, let range = reportRange {
                try checkReport(sourceReport)
                scope["report"] = ["sheet":range.sheet, "columns":range.columns, "first":range.first, "last":range.last]
            }
            let trusted = String(decoding: try JSONSerialization.data(withJSONObject: scope), as: UTF8.self)
            // The sheet's used range comes from the same evaluation as the read, so the receipt's "part of the used range"
            // agrees with the cells read. Only `data` is returned to the provider; `used` stays here.
            let evaluated=try await viewer.learningJavaScript(workbook,"""
                (() => { const grid = window.statsDirectGrid; \(exampleReadGuard)\(selectionGuard)
                  const {selectedRows, hiddenRowNames, ...data} = grid.worksheetAIData(\(json), \(trusted));
                  if (data.selectionError) return data;
                  const sheet = grid.tutorInfo().sheets.find(s => s.index === data.sheetIndex);
                  return {data, selectedRows, hiddenRowNames, used: {hidden: !!sheet.hidden, firstDataRow: sheet.firstDataRow, lastDataRow: sheet.lastDataRow, columnCount: sheet.columnCount, columns: sheet.columns.map(c => c.index)},
                          headings: data.headerRow ? grid.aiHeadingCells(data.sheetIndex, data.columns.map(c => c.index)) : []}; })()
                """)
            try check()
            if let sourceReport { try checkReport(sourceReport) }
            try checkSelection(evaluated)
            guard var result=evaluated["data"] as? [String:Any] else { throw ChatGPTTutor.Failure(message:"The worksheet could not be read. Try again.") }
            try Self.refuseUnavailable(result)
            let id=UUID().uuidString
            result["datasetId"]=id
            let subset = Self.subsetDescription(result)
            let code = (subset.map { "# " + $0 + "\n" } ?? "") + (try ConversationRScript.dataset(result))
            result["rCode"]=code
            ConversationRScript.removeLocalFields(&result, units: !viewer.aiService.isChatGPT)
            // Held until ChatGPTTutor reports the result sent (as Windows does, pull request 44): a result it refuses as
            // larger than 200,000 bytes, or holds back because Stop came first, adds neither R data nor a receipt line.
            let receipt = Self.receipt(result, used: evaluated["used"] as? [String:Any], headings: evaluated["headings"] as? [Int] ?? [], hiddenRows: evaluated["hiddenRowNames"] as? String,
                                       workbook: workbook.openedFileURL?.lastPathComponent ?? workbook.title)
            let matchesReport = reportRange.map { range in
                result["sheet"] as? String == range.sheet && result["firstRow"] as? Int == range.first &&
                result["lastRow"] as? Int == range.last && evaluated["hiddenRowNames"] == nil &&
                (result["columns"] as? [[String:Any]])?.compactMap { $0["index"] as? Int } == range.columns
            } ?? false
            pendingReads[id] = WorksheetInput(id: id, code: code, receipt: receipt, subset: subset,
                                              selected: evaluated["selectedRows"] as? Bool == true, matchesReport: matchesReport)
            if let note = Self.titleNote(result) { result["columnTitles"] = note }
            return result
        case "statsdirect_method_help":
            guard let operation=arguments["operation"] as? String, let path=viewer.analysisCatalog[operation]?["help"] as? String else { throw ChatGPTTutor.Failure(message:"Choose a documented StatsDirect method.") }
            guard let file = viewer.bundledMethodHelpFile(path) else { throw ChatGPTTutor.Failure(message:"The method help is unavailable.") }
            return ["operation":operation,"text":LearningWorkspace.plain(try String(contentsOf:file,encoding:.utf8)),"boundedExcerpt":true]
        default: throw ChatGPTTutor.Failure(message:"Unknown AI action.")
        }
    }
    /// A worksheet read holding a formula result that may be out of date or was never saved (Grid/tutor-data.mjs hasStaleFormulas)
    /// is refused before it becomes a dataset, R data, a receipt or a tool result, as the approved snapshot is (reliability audit
    /// A3): Learning, Script AI and Worksheet AI Assist reads alike.
    static func refuseUnavailable(_ data: [String:Any]) throws {
        guard data["hasStaleFormulas"] as? Bool == true else { return }
        // Where StatsDirect calculates the worksheet, the page says why the cell cannot be used (GridStore.whyUnusable).
        if let reason = data["unavailableReason"] as? String { throw ChatGPTTutor.Failure(message: reason + " The worksheet was not read.") }
        let cell = (data["unavailableCell"] as? String).map { "Cell \($0) holds" } ?? "The range holds"
        throw ChatGPTTutor.Failure(message: cell + " a formula result that may be out of date or was never saved, so the worksheet was not read. Recalculate and save the workbook in Excel, then reopen it.")
    }
    /// ChatGPTTutor sent a tool result (its ToolDelivery). A worksheet read's R data and receipt now belong to the reply;
    /// anything else, an unknown dataset or a repeat report, changes nothing.
    func delivered(_ name: String, _ result: [String:Any]) {
        guard name=="statsdirect_read_data", let id=result["datasetId"] as? String, let read=pendingReads.removeValue(forKey:id) else { return }
        deliveredInputs.append(read)
        rData += read.code + "\n"
        if let receipt=read.receipt, !reads.contains(receipt) { reads.append(receipt) }
    }

    /// Use generated coordinates only. Worksheet titles and cell text must never become R comments.
    private static func subsetDescription(_ result: [String:Any]) -> String? {
        guard let coverage = result["rowCoverage"] as? [String:Any],
              coverage["hasEarlierRows"] as? Bool == true || coverage["hasLaterRows"] as? Bool == true,
              let first = coverage["firstDataRow"] as? Int, let last = coverage["lastDataRow"] as? Int,
              let top = result["firstRow"] as? Int, let bottom = result["lastRow"] as? Int,
              let columns = result["columns"] as? [[String:Any]] else { return nil }
        let ranges = WorksheetAIRead.ranges(columns: columns.compactMap { $0["index"] as? Int }, headingColumns: [],
                                            firstRow: top, lastRow: bottom)
        let bounds = first == last ? "row \(first)" : "rows \(first) to \(last)"
        return "This snapshot covers only \(ranges.joined(separator: ", ")). Data in these columns span \(bounds)."
    }

    /// Narrow the exported snapshots only when *every* access uses a known, literal
    /// binding. A second, dynamic lookup may still use an earlier preview. Data used
    /// always lists all delivered reads, whether or not a script refers to them.
    /// nil means a lookup is ambiguous. An empty set means no lookup.
    private func referencedInputs(_ code: String) -> Set<String>? {
        guard code.contains(".statsdirect_data") else { return [] }
        let tokens = AIQuestionNotes.rTokens(code)
        let known = Set(deliveredInputs.map(\.id))
        var ids = Set<String>()
        for (i, token) in tokens.enumerated() {
            if token == "`.statsdirect_data`" || token == "\".statsdirect_data\"" || token == "'.statsdirect_data'" { return nil }
            guard token == ".statsdirect_data" else { continue }
            guard i + 5 < tokens.count, tokens[i+1] == "[", tokens[i+2] == "[",
                  tokens[i+4] == "]", tokens[i+5] == "]" else { return nil }
            let key = tokens[i+3]
            guard let quote = key.first, quote == "\"" || quote == "'", key.last == quote else { return nil }
            let id = String(key.dropFirst().dropLast())
            guard known.contains(id) else { return nil }
            ids.insert(id)
        }
        return ids
    }

    func attachWorksheetInputs(to row: inout [String:String]) {
        guard !deliveredInputs.isEmpty else { return }
        // A key that the assistant miscopied still names its snapshot, as it will when the code is opened, run or copied
        // (Windows 5.4.13, AttachWorksheetReads).
        let keys = deliveredInputs.map(\.id)
        let code = ConversationRScript.blocks(row["text"] ?? "").map { ConversationRScript.correctedKeys($0.code, keys: keys) }
            .joined(separator: "\n")
        guard !code.isEmpty else { return }
        let references = referencedInputs(code)
        let inputs: [WorksheetInput]
        if let references, !references.isEmpty {
            inputs = deliveredInputs.filter { references.contains($0.id) }
        } else { inputs = deliveredInputs }
        row["rData"] = inputs.map(\.code).joined(separator: "\n")
        var notices: [String] = []
        for input in inputs {
            guard let subset = input.subset else { continue }
            if !notices.contains(subset) { notices.append(subset) }
            let matchesVisibleReport = input.matchesReport && worksheetReport != nil &&
                viewer.active === worksheetReport && worksheetReport?.reportRevision == worksheetReportRevision
            // Keep the snapshot notice for self-contained examples too, but don't
            // interrupt an independent calculation that never uses the binding.
            if references?.isEmpty != true && !input.selected && !matchesVisibleReport { row["checkSubset"] = "true" }
        }
        if !notices.isEmpty { row["subsetNotice"] = notices.joined(separator: "\n") }
    }
    /// What a read sent, from the read's own result. With the header row on, each column's row-1 heading travelled as
    /// its title; a blank heading sends only the stand-in "Column X", not a cell. `headings` are the read columns whose
    /// row-1 cell holds text, taken by the same evaluation as the read (a heading may itself read "Column X"), so only
    /// they are listed as "(headings)", as on Windows.
    /// Hidden rows between the first and the last are named: the read left them out.
    static func receipt(_ result: [String:Any], used: [String:Any]?, headings: [Int], hiddenRows: String? = nil, workbook: String) -> WorksheetAIRead? {
        guard let sheet = result["sheet"] as? String, let first = result["firstRow"] as? Int, let last = result["lastRow"] as? Int,
              let read = result["columns"] as? [[String:Any]] else { return nil }
        let columns = read.compactMap { $0["index"] as? Int }
        guard !columns.isEmpty else { return nil }
        let headingColumns = result["headerRow"] as? Bool == true ? headings.filter(columns.contains) : []
        var whole = false
        if let used, let count = used["columnCount"] as? Int, let usedColumns = used["columns"] as? [Int],
           let firstData = used["firstDataRow"] as? Int, let lastData = used["lastDataRow"] as? Int {
            whole = used["hidden"] as? Bool != true && count <= 32 && count == usedColumns.count && Set(usedColumns).isSubset(of: Set(columns))
                && first <= firstData && last >= lastData
        }
        return WorksheetAIRead(workbook: workbook, sheet: sheet,
                               ranges: WorksheetAIRead.ranges(columns: columns, headingColumns: headingColumns, firstRow: first, lastRow: last, hiddenRows: hiddenRows),
                               partial: !whole)
    }
}
