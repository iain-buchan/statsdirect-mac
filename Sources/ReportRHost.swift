import Cocoa
import WebKit

extension Viewer {
    /// Whether the shared R recipes hold one for each of the records, in their order: for results whose recipe flag did not come with
    /// a run's completed output, those of a report or notebook reopened from a file. The engine answers from the record (the `recipes`
    /// request of its script entry: the recipe its writer would use), not from the operation's name alone, so a follow-on whose recipe
    /// depends on the analysis it continued is offered Continue in R only when its saved record still says which that was, and Open
    /// Data and Settings in R otherwise, as the Windows report offers it. A result without a record has none, and so has every result
    /// when the engine cannot answer.
    func recipesAvailable(for records: [String?]) async -> [Bool] {
        let texts = records.compactMap { $0 }
        guard !texts.isEmpty else { return records.map { _ in false } }
        let answered: [Bool]? = await withCheckedContinuation { continuation in
            analysisRequest(["recipes": texts], entry: "statsdirect_r_script") { continuation.resume(returning: (try? $0.get())?["recipes"] as? [Bool]) }
        }
        guard let flags = answered, flags.count == texts.count else { return records.map { _ in false } }
        var next = flags.makeIterator()
        return records.map { $0 == nil ? false : next.next() ?? false }
    }
    func handleReport(_ message: WKScriptMessage) {
        guard message.frameInfo.isMainFrame, let web = message.webView, let doc = document(for: web),
              doc.kind == "report", doc.initialURL == nil,
              web.url?.standardizedFileURL.path == root.standardizedFileURL.path,
              let body = message.body as? [String: Any] else { return }
        if let action = body["action"] as? String, ["continueInR", "methodHelp"].contains(action) {
            performReportAction(doc, action: action, resultID: body["resultID"] as? String); return
        }
        editReport(doc, body)
    }
    func performReportAction(_ doc: Document, action: String, resultID: String?) {
        guard let entry = doc.reportEntries?.first(where: { $0.id == resultID }) else {
            // the toolbar's R button with no result to continue (a report with no recorded result): the status line says so, as on Windows
            if action == "continueInR" { status.stringValue = "No result to continue in R: run an analysis into this report first." }
            return
        }
        if action == "continueInR" { openRecordInR(entry) }
        if action == "methodHelp" { showMethodHelp(entry) }
    }
    /// Opens the help page of the method that made a result; false for text and for a result with no page.
    @discardableResult func showMethodHelp(_ entry: ReportEntry) -> Bool {
        guard let path = entry.helpPath ?? methodHelp(ofOperation: entry.operation) else { return false }
        openHelp(root.appendingPathComponent(path), title: entry.title); return true
    }
    /// F1 in a report: the topic of the result the cursor is in, which the page knows, or of the latest result while the cursor has
    /// not been in one, as the toolbar's Method Help. In text and in an empty report it is the Report window topic, as Windows's
    /// frmReportWebView.ShowTopic.
    func showReportHelp(_ doc: Document) {
        doc.web.evaluateJavaScript("window.StatsDirectMacReport?.currentResult()") { [weak self, weak doc] answer, _ in
            guard let self, let doc, self.active === doc else { return }
            let entries = doc.reportEntries ?? [], id = answer as? String
            // A page that is still loading gives no answer; its toolbar will take the latest result.
            let entry = id == nil ? entries.last : entries.first { $0.id == id }
            if let entry, self.showMethodHelp(entry) { return }
            self.helpPane.showTopic("1405")
        }
    }
    @objc func continueActiveReportInR() { if let doc = active { continueReportInR(doc) } }
    func continueResultInR(_ doc: Document, id: String) {
        guard let entry = doc.reportEntries?.first(where: { $0.id == id }) else { status.stringValue = "That result is no longer in the report"; return }
        openRecordInR(entry)
    }
    func continueReportInR(_ report: Document) {
        guard let entry = report.lastRecordEntry else { status.stringValue = "The report has no result with a record of its run to continue in R"; return }
        openRecordInR(entry)
    }
    /// Writes the R script of a result from the record of its run through the engine's writer (reading the worksheet columns the
    /// record points to when it does not hold their values) and opens it in a new R pane; a second click while the first is still
    /// reading does nothing. The script is titled by the record's own title, the operation's friendly name, as on Windows.
    func openRecordInR(_ entry: ReportEntry) {
        guard let record = entry.record else { status.stringValue = "\(entry.title) has no record of its run to continue in R"; return }
        guard !rGenerating.contains(entry.id) else { return }
        rGenerating.insert(entry.id)
        status.stringValue = "Preparing the R script for \(entry.title)…"
        Task { @MainActor in
            defer { self.rGenerating.remove(entry.id) }
            let reader = RecordFrameReader(viewer: self)
            do {
                var frames = try await reader.frames(of: record)
                @MainActor func write() async throws -> [String: Any] {
                    try await withCheckedThrowingContinuation { continuation in
                        self.analysisRequest(["record": record, "title": NSNull(), "frames": frames], entry: "statsdirect_r_script") { continuation.resume(with: $0) }
                    }
                }
                var script = try await write()
                // A column not at its recorded place may have moved along the sheet (output columns written to its left, a column inserted
                // or removed by hand): the engine names the columns it could not match, the band either side of each is read, and the
                // engine looks for the column there by its hash and title, as the Windows reader does.
                if let relocate = script["relocate"] as? [[String: Any]], !relocate.isEmpty {
                    frames = try await reader.candidates(for: relocate, in: frames, of: record)
                    script = try await write()
                }
                await reader.close()   // the engine's copies of closed workbooks go before the script shows
                guard let text = script["text"] as? String else { throw RunRecordR.Failure(message: "the engine wrote no script") }
                self.openReportInR(text: text, title: entry.title, operation: entry.operation, helpPath: entry.helpPath)
                // The Windows report's status lines, with the columns the head's NOTE lines say have changed since the analysis.
                var status = script["dataUnavailable"] as? Bool == true ? "R script opened, but its data could not be read from the workbook: see the head of the script"
                    : script["hasRecipe"] as? Bool == true ? "R script of the analysis opened" : "R script with the data and settings opened"
                let notes = text.components(separatedBy: "\n").prefix { $0.hasPrefix("#") }.filter { $0.hasPrefix("# NOTE:") }
                let changed = notes.filter { $0.contains(" has changed ") }.count, moved = notes.filter { $0.contains(" has moved ") }.count
                if changed > 0 { status += " · \(changed) column\(changed == 1 ? "" : "s") changed since the analysis: see the NOTE lines" }
                if moved > 0 { status += " · \(moved) column\(moved == 1 ? "" : "s") moved along the sheet since the analysis, found again: see the NOTE lines" }
                self.status.stringValue = status
            } catch { await reader.close(); self.showError("The R script could not be generated: " + error.localizedDescription) }
        }
    }
    /// The values of the frames a record points to and does not hold, for the engine's writer, as the Windows FrameReader finds them:
    /// from the grid showing the workbook (by path, then by name), else from the file read through the engine, else the reason; and the
    /// band of columns either side of a column the engine could not match, for the engine to find the column by its hash and title.
    /// Each frame goes to the engine with its index, by which the engine names a column to look for.
    @MainActor final class RecordFrameReader {
        unowned let viewer: Viewer
        var readers: [String: EngineWorkbookReader] = [:]
        private let cacheReads: Bool
        private let maxReadCells: Int?
        private var readCells = 0
        private var readCache: [Data: [[String: Any]]] = [:]
        private struct ReadBudgetFailure: LocalizedError {
            var errorDescription: String? { "Notebook data recovery would read too many worksheet cells. Export fewer analyses in one notebook." }
        }
        private struct CandidateSpan: Hashable {
            let sheet: String
            let rows: ClosedRange<Int>
            let hasTitle: Bool
        }
        static let reach = 64
        init(viewer: Viewer, cacheReads: Bool = false, maxReadCells: Int? = nil) {
            self.viewer = viewer; self.cacheReads = cacheReads
            self.maxReadCells = cacheReads ? maxReadCells.map { max(0, $0) } : nil
        }
        func frames(of record: String) async throws -> [[String: Any]] {
            guard let object = try? JSONSerialization.jsonObject(with: Data(record.utf8)) as? [String: Any] else { throw RunRecordR.Failure(message: "the record of the run is not readable") }
            var frames: [[String: Any]] = []
            for (index, request) in RunRecordR.requests(in: object).enumerated() {
                guard let frame = request.frame else { frames.append(["index": index, "name": request.name, "unavailable": RunRecordR.plain(request.unavailable ?? "the record does not say where its columns are")]); continue }
                do { frames.append(["index": index, "name": frame.name, "columns": try await read(frame)]) }
                catch { frames.append(["index": index, "name": frame.name, "unavailable": RunRecordR.plain(error.localizedDescription)]) }
            }
            return frames
        }
        /// The frames with the candidate columns the engine asked for: for each column to look for, the columns within reach to either
        /// side of its recorded place (as many as the cell limit allows), each read with the sheet's own title in its title row when the
        /// pointer has one, over the recorded rows. A band that cannot be read leaves the column as the engine read it.
        func candidates(for relocate: [[String: Any]], in frames: [[String: Any]], of record: String) async throws -> [[String: Any]] {
            guard let object = try? JSONSerialization.jsonObject(with: Data(record.utf8)) as? [String: Any] else { return frames }
            let requests = RunRecordR.requests(in: object)
            var result = frames
            var bands: [Int: [CandidateSpan: [Int: [String: Any]]]] = [:]
            var visited: [Int: [CandidateSpan: Set<Int>]] = [:]
            for item in relocate {
                guard let index = RunRecordR.integer(item["frame"]), index >= 0, index < requests.count, index < result.count, let frame = requests[index].frame,
                      let position = RunRecordR.integer(item["column"]), frame.columns.indices.contains(position) else { continue }
                let pointer = frame.columns[position]
                let span = CandidateSpan(sheet: pointer.sheet ?? frame.sheet, rows: pointer.rows, hasTitle: pointer.hasTitle)
                let place = pointer.column
                let reach = max(1, min(Self.reach, RunRecordR.maxFrameCells / (2 * span.rows.count)))
                let columns = ((place - reach)...(place + reach)).filter {
                    $0 != place && (1...RunRecordR.maxColumn).contains($0) && !(visited[index]?[span]?.contains($0) ?? false)
                }
                if bands[index] == nil { bands[index] = [:] }
                guard !columns.isEmpty else { continue }
                visited[index, default: [:]][span, default: []].formUnion(columns)
                let band = RunRecordR.Frame(name: frame.name, file: frame.file, path: frame.path, sheet: span.sheet,
                                            columns: columns.map { RunRecordR.Pointer(title: "", column: $0, rows: span.rows, hasTitle: false, hasValueHash: pointer.hasValueHash) }, blankBeyond: true)
                let texts: [[String: Any]]
                do { texts = try await read(band) }
                catch let error as ReadBudgetFailure { throw error }
                catch { continue }
                for (column, read) in zip(columns, texts) {
                    let values = read["values"] as? [String] ?? [], kinds = read["kinds"] as? [String] ?? [], serials = read["serials"] as? [Any]
                    let date1904 = read["date1904"] as? Bool == true
                    var candidate = span.hasTitle
                        ? RunRecordR.column(title: values.first ?? "", texts: Array(values.dropFirst()), kinds: Array(kinds.dropFirst()), serials: serials.map { Array($0.dropFirst()) }, date1904: date1904)
                        : RunRecordR.column(title: "", texts: values, kinds: kinds, serials: serials, date1904: date1904)
                    candidate["column"] = column
                    bands[index, default: [:]][span, default: [:]][column] = candidate
                }
            }
            for (index, spans) in bands {
                result[index]["candidateSets"] = spans.map { span, band -> [String: Any] in
                    ["sheet": span.sheet, "firstRow": span.rows.lowerBound, "lastRow": span.rows.upperBound, "hasTitle": span.hasTitle,
                     "columns": band.keys.sorted().compactMap { band[$0] }]
                }
            }
            return result
        }
        func read(_ frame: RunRecordR.Frame) async throws -> [[String: Any]] {
            guard cacheReads else { return try await readUncached(frame) }
            // Notebook export resolves a selected input once for every result
            // which references it. Ordinary Continue in R keeps its live reads.
            let pointer: [String: Any] = ["file": frame.file, "path": frame.path, "sheet": frame.sheet,
                                          "blankBeyond": frame.blankBeyond, "mode": frame.mode ?? "",
                                          "columns": frame.columns.map { ["title": $0.title, "column": $0.column, "sheet": $0.sheet ?? frame.sheet,
                                                                          "rows": [$0.rows.lowerBound, $0.rows.upperBound],
                                                                          "hasTitle": $0.hasTitle, "hasValueHash": $0.hasValueHash] }]
            let key = try JSONSerialization.data(withJSONObject: pointer, options: [.sortedKeys])
            if let cached = readCache[key] { return cached }
            if let limit = maxReadCells {
                let asked = frame.readCellCount
                guard asked <= limit - readCells else { throw ReadBudgetFailure() }
                // Reserve before suspending; a failed read is not retried into
                // an unbounded allocation. Cache hits consume no extra budget.
                readCells += asked
            }
            let value = try await readUncached(frame)
            readCache[key] = value
            return value
        }
        private func readUncached(_ frame: RunRecordR.Frame) async throws -> [[String: Any]] {
            let propensity = frame.mode == PropensityRecordReader.mode
            if let grid = RunRecordR.openWorkbook(path: frame.path, file: frame.file, in: viewer.documents) {
                return propensity ? try await PropensityRecordReader.read(frame, fromGrid: grid) : try await RunRecordR.read(frame, fromGrid: grid)
            }
            if !frame.path.contains("/"), viewer.documents.filter({ $0.kind == "grid" && $0.workbookSourceURL == nil && $0.workbookName == frame.file }).count > 1 {
                throw RunRecordR.Failure(message: "more than one open workbook is called \(frame.file); close the others to read it")
            }
            var isDirectory: ObjCBool = false
            guard frame.path.contains("/"), FileManager.default.fileExists(atPath: frame.path, isDirectory: &isDirectory), !isDirectory.boolValue,
                  Viewer.excelExtensions.contains(URL(fileURLWithPath: frame.path).pathExtension.lowercased()) else {
                throw RunRecordR.Failure(message: "the workbook \(frame.file) is not open and was not found at \(frame.path)")
            }
            viewer.status.stringValue = "Reading \(frame.file) for R…"
            let reader: EngineWorkbookReader
            if let open = readers[frame.path] { reader = open }
            else {
                reader = EngineWorkbookReader(path: frame.path, snapshotDirectory: SnapshotStore.shared.directory) { [viewer] request in
                    try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<[String: Any], Error>) in viewer.workbookRequest(request) { continuation.resume(with: $0) } }
                }
                try await reader.open()
                readers[frame.path] = reader
            }
            return propensity ? try await reader.readPropensity(frame) : try await reader.read(frame)
        }
        func close() async {
            for reader in readers.values { for note in await reader.close() { viewer.status.stringValue = note } }
            readers = [:]
            readCache = [:]
            readCells = 0
        }
    }
    /// The values of the frames the record points to, through a reader of its own (the native checks call this).
    func recordFrames(_ record: String) async throws -> [[String: Any]] {
        let reader = RecordFrameReader(viewer: self)
        do { let frames = try await reader.frames(of: record); await reader.close(); return frames }
        catch { await reader.close(); throw error }
    }
    func openReportInR(text: String, title: String, operation: String? = nil, helpPath: String? = nil) {
        if InteractiveRConsole.enabled {
            let doc = makeRConsole(script: text, title: title, saved: true, autoRun: true)
            doc.operationName = operation
            if let helpPath { doc.followOnDefinition = ["help": helpPath] }
            status.stringValue = "R console from " + title
            return
        }
        let doc = makeRScript(script: text, title: title, saved: true)
        doc.operationName = operation
        if let helpPath { doc.followOnDefinition = ["help": helpPath] }
        doc.rPane?.runScript()
        status.stringValue = "R script from " + title
    }
}
