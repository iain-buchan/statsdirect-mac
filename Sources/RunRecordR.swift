import Cocoa
import WebKit

// The record of a run is the engine's (RunRecord, shared with Windows): the report keeps its JSON text with each result, and the
// R script is written from it on demand by the engine's RScriptWriter (the statsdirect_r_script entry). This file supplies what the
// engine cannot know: the record's friendly title for the entry, the validation of records read back from files, and the values of
// the worksheet columns a record points to when it does not hold them: from the grid when the workbook is open, else from the file
// read through the engine, else the reason they could not be read. Which recipe a record has is the engine's to say, from its copy of
// the shared manifest (the completed snapshot's flag, and Viewer.recipesAvailable for records read back from files).
enum RunRecordR {
    /// The open worksheet a record's input names, found as the Windows reader finds it (frmMain.FindOrOpenGrid with
    /// WindowInformation.IsFile): a saved workbook by its full path alone, so another open file of the same name is never taken
    /// for it and the file itself is read instead (reliability audit A5); a workbook that had never been saved by its name,
    /// among the open workbooks never saved, and only when one alone has that name.
    @MainActor static func openWorkbook(path: String, file: String, in documents: [Document]) -> Document? {
        let grids = documents.filter { $0.kind == "grid" }
        if path.contains("/") {
            let resolved = URL(fileURLWithPath: path).resolvingSymlinksInPath().path
            return grids.first { grid in
                guard let url = grid.workbookSourceURL else { return false }
                return url.path == path || url.resolvingSymlinksInPath().path == resolved
            }
        }
        let name = path.isEmpty ? file : path
        let named = grids.filter { $0.workbookSourceURL == nil && !name.isEmpty && $0.workbookName == name }
        return named.count == 1 ? named[0] : nil
    }
    /// The open worksheet a result's record names, its inputs first and then its source, by the same rule (the AI pane's offer of
    /// the result's workbook).
    @MainActor static func resultWorkbook(_ record: [String: Any], in documents: [Document]) -> Document? {
        var places = record["inputs"] as? [[String: Any]] ?? []
        if let source = record["source"] as? [String: Any] { places.append(source) }
        for place in places {
            let file = place["file"] as? String ?? "", path = place["path"] as? String ?? ""
            if let grid = openWorkbook(path: path.isEmpty ? file : path, file: file, in: documents) { return grid }
        }
        return nil
    }
    struct Failure: LocalizedError { let message: String; var errorDescription: String? { message } }
    static let maxColumn = 16384, maxRow = 1_048_576
    /// The most cells one frame, and a record's frames together, may point to: a record read from a file could otherwise ask the open
    /// grid or the engine's reader for whole worksheets many times over (500 frames of 500 columns over every row) on one click.
    static let maxFrameCells = 2_000_000, maxRecordCells = 5_000_000
    /// The record's `title`, the operation's friendly name, which titles the entry as on Windows.
    static func title(of record: String) -> String? {
        guard let object = try? JSONSerialization.jsonObject(with: Data(record.utf8)) as? [String: Any], let title = object["title"] as? String, !title.isEmpty else { return nil }
        return title
    }
    /// A whole number, as the record's version, columns and rows are (a JSON boolean is not one).
    static func integer(_ value: Any?) -> Int? {
        guard let n = value as? NSNumber, CFGetTypeID(n) != CFBooleanGetTypeID(), n.doubleValue.isFinite, n.doubleValue == n.doubleValue.rounded(), abs(n.doubleValue) < 1e15 else { return nil }
        return n.intValue
    }

    // MARK: The frames a record points to

    /// A column the record points to: its 1-based worksheet column and rows, the title row counted in when hasTitle (as Windows records it).
    struct Pointer {
        var title: String
        var column: Int
        var rows: ClosedRange<Int>
        var hasTitle: Bool
        var sheet: String? = nil
        var hasValueHash: Bool = false
        /// The first row of data.
        var firstRow: Int { hasTitle ? rows.lowerBound + 1 : rows.lowerBound }
        // Charge the entire physical span to the read budget. If a filter has
        // changed, the usual hash check and script warning apply to visible values.
        var count: Int { max(0, rows.upperBound - firstRow + 1) }
        func checkVisibility(_ currentCount: Int) throws {
            if currentCount == count || (hasValueHash && currentCount > 0 && currentCount < count) { return }
            throw Failure(message: "the visible worksheet rows have changed since the analysis")
        }
    }
    static func rowMap(_ raw: Any?, first: Int, last: Int) -> [Int]? {
        guard let list = raw as? [Any], !list.isEmpty, list.count <= last - first + 1 else { return nil }
        var rows: [Int] = [], previous = first - 1
        for item in list {
            guard let n = integer(item), n > previous, n <= last else { return nil }
            rows.append(n)
            previous = n
        }
        return rows
    }
    struct ReadSpan: Hashable {
        let sheet: String
        let rows: ClosedRange<Int>
    }
    /// A frame read from a worksheet whose values the record does not hold, so they are read again by its pointers.
    struct Frame {
        var name: String
        var file: String
        var path: String
        var sheet: String
        var columns: [Pointer]
        /// A column beyond the sheet's width read as blank cells rather than refused: for the band read either side of a column's
        /// recorded place when the column is looked for along the sheet.
        var blankBeyond = false
        /// How the run read its columns, as the record names it. Propensity Scores and Regression keeps whole columns by row number.
        var mode: String? = nil

        // Each bridge call reads a rectangular span. Only group columns whose data rows are identical.
        var reads: [ReadSpan: Set<Int>] {
            var reads: [ReadSpan: Set<Int>] = [:]
            for pointer in columns where pointer.count > 0 {
                let span = ReadSpan(sheet: pointer.sheet ?? sheet, rows: pointer.firstRow...pointer.rows.upperBound)
                reads[span, default: []].insert(pointer.column)
            }
            return reads
        }
        var readCellCount: Int {
            reads.reduce(0) { $0 + $1.key.rows.count * $1.value.count }
        }
    }
    /// A frame to read, or why it cannot be, by input name.
    struct Request {
        var name: String
        var frame: Frame?
        var unavailable: String?
    }
    /// The frame inputs whose values must be read (kind "frame" and not among the record's `data`, under the input's own name or,
    /// for a frame asked once per pass of a loop, the key its `held` names), in prompt order; a name asked in several passes gives
    /// several requests of that name, in order, and the engine takes the frames supplied in that order. A pointer the
    /// record does not describe within the worksheet's bounds, or a frame pointing at more cells than can be read (its distinct
    /// columns over each range of data rows, alone or with the frames before it), makes its frame unavailable with the reason, so nothing
    /// is read by it; the script still opens, its Data line saying why.
    static func requests(in record: [String: Any]) -> [Request] {
        let held = record["data"] as? [String: Any] ?? [:]
        var requests: [Request] = []
        var cells = 0
        for input in record["inputs"] as? [[String: Any]] ?? [] {
            guard input["kind"] as? String == "frame", let name = input["name"] as? String, held[input["held"] as? String ?? name] == nil else { continue }
            let file = input["file"] as? String ?? ""
            let path = (input["path"] as? String).flatMap { $0.isEmpty ? nil : $0 } ?? file
            var columns: [Pointer] = []
            var reason: String?
            for column in input["columns"] as? [[String: Any]] ?? [] {
                let title = column["title"] as? String ?? ""
                guard let index = integer(column["column"]), (1...maxColumn).contains(index), let rows = column["rows"] as? [Any], rows.count == 2,
                      let first = integer(rows[0]), let last = integer(rows[1]), first >= 1, first <= last, last <= maxRow else {
                    reason = "the record does not say where \(title.isEmpty ? "a column" : title) is"; break
                }
                let titled = column["hasTitle"] as? Bool ?? false
                let verify = (column["hash"] as? String)?.count == 16
                if column["contiguousSource"] as? Bool == false && !verify { reason = "the recorded filtered values cannot be verified"; break }
                columns.append(Pointer(title: title, column: index, rows: first...last, hasTitle: titled,
                                       sheet: column["sheet"] as? String, hasValueHash: verify))
            }
            if reason == nil, columns.isEmpty { reason = "the record names no columns" }
            let frame = Frame(name: name, file: file, path: path, sheet: input["sheet"] as? String ?? "", columns: columns, mode: input["mode"] as? String)
            if reason == nil {
                let asked = frame.readCellCount
                cells += asked
                if asked > maxFrameCells || cells > maxRecordCells { reason = "the record points at more cells than can be read" }
            }
            requests.append(Request(name: name, frame: reason == nil ? frame : nil, unavailable: reason))
        }
        return requests
    }

    // MARK: Reading the open grid

    /// A cell's text as the grid gives it (a number as the grid shows it).
    static func text(_ cell: Any) -> String {
        if let s = cell as? String { return s }
        if let n = cell as? NSNumber, CFGetTypeID(n) != CFBooleanGetTypeID() { return Snapshot.jsNumber(n.doubleValue) }
        return ""
    }
    /// The texts and kinds of a frame's columns from the grid showing its workbook, by sheet name (the only key the record holds),
    /// through the grid's own column reader (window.statsDirectGrid.columnValues), so the cells come back as the form read them.
    @MainActor static func read(_ frame: Frame, fromGrid document: Document) async throws -> [[String: Any]] {
        func call(_ script: String, _ arguments: [String: Any]) async throws -> [String: Any] {
            try await withCheckedThrowingContinuation { continuation in
                document.web.callAsyncJavaScript(script, arguments: arguments, in: nil, in: .page) { result in
                    switch result {
                    case .failure(let error): continuation.resume(throwing: Failure(message: ((error as NSError).userInfo["WKJavaScriptExceptionMessage"] as? String) ?? error.localizedDescription))
                    case .success(let value): continuation.resume(returning: value as? [String: Any] ?? [:])
                    }
                }
            }
        }
        let info = try await call("return {sheets: window.statsDirectGrid.worksheets()}", [:])
        let sheets = info["sheets"] as? [[String: Any]] ?? []
        for name in Set(frame.columns.map { $0.sheet ?? frame.sheet }) {
            guard sheets.contains(where: { ($0["name"] as? String) == name && $0["index"] is Int }) else {
                throw Failure(message: "the worksheet \(name) is no longer in \(document.workbookName)")
            }
        }
        let plan = frame.reads.map { (span: $0.key, columns: $0.value.sorted()) }
        let requests: [[String: Any]] = plan.map { span, columns in
            let index = sheets.first(where: { ($0["name"] as? String) == span.sheet })?["index"] as? Int ?? -1
            return ["sheet": index, "sheetName": span.sheet, "columns": columns.map { $0 - 1 }, "first": span.rows.lowerBound, "last": span.rows.upperBound, "blankBeyond": frame.blankBeyond]
        }
        // Read every span in one turn of the grid, so an edit cannot split the input across two worksheet revisions.
        let response = try await call("return {results: requests.map(request => window.statsDirectGrid.columnValues(request))}", ["requests": requests])
        guard let results = response["results"] as? [[String: Any]], results.count == plan.count else { throw Failure(message: "the worksheet did not return the selected rows") }
        var rowMaps: [ReadSpan: [Int]] = [:]
        var obtained: [ReadSpan: [Int: [String: Any]]] = [:]
        for ((span, columns), result) in zip(plan, results) {
            guard let read = result["columns"] as? [[String: Any]], read.count == columns.count else { throw Failure(message: "the worksheet did not return the selected columns") }
            if let refusal = result["refusal"] as? String, !refusal.isEmpty { throw Failure(message: inSentence(refusal)) }
            if (result["errors"] as? Int ?? 0) > 0 { throw Failure(message: "the selection contains Excel errors") }
            if (result["uncached"] as? Int ?? 0) > 0 { throw Failure(message: "the selection holds formula cells whose results are not saved") }
            if let raw = result["visibleRows"] {
                guard let rows = rowMap(raw, first: span.rows.lowerBound, last: span.rows.upperBound) else {
                    throw Failure(message: "invalid visible worksheet rows")
                }
                rowMaps[span] = rows
            }
            obtained[span] = Dictionary(uniqueKeysWithValues: zip(columns, read))
        }
        return try frame.columns.map { pointer in
            guard pointer.count > 0 else { return ["title": pointer.title, "values": [String](), "kinds": [String]()] }
            let span = ReadSpan(sheet: pointer.sheet ?? frame.sheet, rows: pointer.firstRow...pointer.rows.upperBound)
            let expected = rowMaps[span]?.count ?? pointer.count
            try pointer.checkVisibility(expected)
            guard let column = obtained[span]?[pointer.column], let values = column["values"] as? [Any], let kinds = column["kinds"] as? [String],
                  values.count == expected, kinds.count == expected else { throw Failure(message: "the worksheet did not return the selected rows") }
            return Self.column(title: pointer.title, texts: values.map(text), kinds: kinds, serials: column["serials"] as? [Any], date1904: column["date1904"] as? Bool == true)
        }
    }
    /// A column as the engine reads it (FullEngine/RScriptIO.cs): its texts and kinds, and where it has dates or times the number of each.
    static func column(title: String, texts: [String], kinds: [String], serials: [Any]?, date1904: Bool) -> [String: Any] {
        var column: [String: Any] = ["title": title, "values": texts, "kinds": kinds]
        if date1904 { column["date1904"] = true }
        if let serials, serials.count == texts.count { column["serials"] = serials }
        return column
    }

    // MARK: Records read back from files

    /// A record read from a file, kept as the JSON text it was saved with (the engine reads it exactly as it was written, its
    /// properties in their order) when it is one Windows or this program could have written: an object of version 1 naming an
    /// operation, its frame inputs pointing within the worksheet's bounds, its run time (and its source's modification time) an ISO
    /// 8601 timestamp and at most the HTML import envelope (30 MB). Structural text stays bounded to 4,096 characters;
    /// complete cell-value arrays may hold longer text. A control character in a title or name is no bar:
    /// the engine's writer makes each one a space in the script's comment lines and escapes it in its string literals (U+0000, which
    /// R cannot hold in a string, becomes a space there too).
    static func validated(_ raw: String) -> String? {
        guard raw.utf8.count <= 30_000_000, let object = try? JSONSerialization.jsonObject(with: Data(raw.utf8)) as? [String: Any] else { return nil }
        guard integer(object["version"]) == 1, let operation = object["operation"] as? String, isOperationName(operation) else { return nil }
        if let inputs = object["inputs"], !(inputs is NSNull) {
            let limit = object["notebookImport"] is [String: Any] ? 20_000 : 500
            guard let list = inputs as? [Any], list.count <= limit else { return nil }
            for item in list {
                guard let input = item as? [String: Any] else { return nil }
                guard input["kind"] as? String == "frame" else { continue }
                let held = completeHeldFrame(input, record: object)
                if let columns = input["columns"], !(columns is NSNull) {
                    guard let list = columns as? [Any], list.count <= (held ? maxColumn : 500) else { return nil }
                    for item in list {
                        guard let column = item as? [String: Any] else { return nil }
                        if let c = column["column"], !(c is NSNull) { guard let n = integer(c), (1...maxColumn).contains(n) else { return nil } }
                        if let r = column["rows"], !(r is NSNull) {
                            // A held frame may also record no rows at all, [first, first - 1]: since 5.3.6 the writer keeps a run's frames up
                            // to the last row holding a value in any of them, so a selection blank in every row and not under a title keeps
                            // none. Windows's readers take that range; its values are the held ones, never read again by the pointers.
                            guard let rows = r as? [Any], rows.count == 2, let a = integer(rows[0]), let b = integer(rows[1]), a >= 1, a <= maxRow,
                                  (a <= b && b <= maxRow) || (held && (b < 0 || b == a - 1)) else { return nil }
                        }
                        if let h = column["hash"], !(h is NSNull) {
                            guard let hash = h as? String, hash.count == 16, hash.unicodeScalars.allSatisfy({ ($0.value >= 0x30 && $0.value <= 0x39) || ($0.value >= 0x61 && $0.value <= 0x66) }) else { return nil }
                        }
                    }
                }
            }
        }
        guard textsWithinBounds(object, depth: 0) else { return nil }
        guard let run = object["run"] as? String, isTimestamp(run) else { return nil }
        if let source = object["source"] as? [String: Any], let modified = source["modified"], !(modified is NSNull) {
            guard let text = modified as? String, isTimestamp(text) else { return nil }
        }
        return raw
    }
    /// A reason this program gives for a frame it could not read, with any control character made a space, as the writer makes
    /// those of the record's own texts in its comment lines (a workbook's name on disk may hold anything but a slash).
    static func plain(_ reason: String) -> String {
        String(String.UnicodeScalarView(reason.unicodeScalars.map { $0.value < 0x20 || $0.value == 0x7F ? " " : $0 }))
    }
    /// What the worksheet says of a cell that cannot be used (GridStore.whyUnusable), for a place inside a sentence.
    static func inSentence(_ refusal: String) -> String {
        let text: String = refusal.hasSuffix(".") ? String(refusal.dropLast()) : refusal
        return text.prefix(1).lowercased() + text.dropFirst()
    }
    /// An ISO 8601 timestamp as the record's `run` and `source.modified` are written (C# "o": 2026-10-10T22:30:15.1234567+01:00; the
    /// fraction and the offset may be absent), which the writer puts in the script's head as a date, never as the text itself.
    static func isTimestamp(_ s: String) -> Bool {
        s.range(of: "^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\\.[0-9]{1,9})?(Z|[+-][0-9]{2}:[0-9]{2})?$", options: .regularExpression) != nil
    }
    static func isOperationName(_ s: String) -> Bool {
        s.count <= 100 && s.unicodeScalars.allSatisfy { ($0.value >= 0x30 && $0.value <= 0x39) || ($0.value >= 0x41 && $0.value <= 0x5A) || ($0.value >= 0x61 && $0.value <= 0x7A) || $0.value == 0x5F }
    }
    private static func completeHeldFrame(_ input: [String: Any], record: [String: Any]) -> Bool {
        guard let name = input["held"] as? String ?? input["name"] as? String,
              let data = record["data"] as? [String: Any], let held = data[name] as? [String: Any],
              let columns = input["columns"] as? [[String: Any]], !columns.isEmpty, held.count == columns.count else { return false }
        var used = Set<String>()
        for column in columns {
            let title = column["title"] as? String ?? ""
            var key = title, suffix = 2
            while !used.insert(key).inserted { key = title + "_\(suffix)"; suffix += 1 }
            guard held[key] is [Any] else { return false }
        }
        return true
    }
    private static func textsWithinBounds(_ value: Any, depth: Int, cellValues: Bool = false) -> Bool {
        guard depth <= 32 else { return false }
        if let s = value as? String { return cellValues || s.count <= 4096 }
        if let items = value as? [Any] { return items.allSatisfy { textsWithinBounds($0, depth: depth + 1, cellValues: cellValues) } }
        if let pairs = value as? [String: Any] { return pairs.allSatisfy {
            $0.key.count <= 4096 && textsWithinBounds($0.value, depth: depth + 1,
                cellValues: cellValues || ($0.key == "data" && $0.value is [String: Any]) || ($0.key == "values" && $0.value is [Any]))
        } }
        return true
    }

    /// A result of a saved report's metadata block (`statsdirect-report-data`, written by this program or by Windows).
    struct SavedEntry {
        var id: String
        var title: String
        var operation: String
        var helpPath: String?
        /// The number of its help topic, which Windows saves in place of a page (`helpContextId`; 0 is none).
        var helpTopic: Int?
        var html: String
        var record: String?
    }
    /// The most results a StatsDirect report file holds and opens again: 10,000, as on Windows since 5.4.7 (reliability audit D2).
    static let reportResultLimit = 10_000
    /// A count as report messages give it, with a thousands separator (10,001), as Windows gives it (dc510bdd).
    static func reportCount(_ count: Int) -> String { count.formatted(.number.locale(Locale(identifier: "en_GB"))) }
    /// The results a saved report's block holds, with their records as the raw JSON text (validated), and how many records could
    /// not be read; nil when the block is not a version 1 block of at most `reportResultLimit` entries.
    static func savedEntries(block: String) -> (entries: [SavedEntry], unreadableRecords: Int)? {
        guard let object = try? JSONSerialization.jsonObject(with: Data(block.utf8)) as? [String: Any], integer(object["version"]) == 1,
              let list = object["entries"] as? [Any], list.count <= reportResultLimit else { return nil }
        let raw = recordTexts(inBlock: block) ?? []
        var entries: [SavedEntry] = []
        var unreadable = 0
        for (i, item) in list.enumerated() {
            guard let item = item as? [String: Any] else { return nil }
            let id = (item["id"] as? String).flatMap { $0.count <= 100 && !$0.isEmpty ? $0 : nil } ?? UUID().uuidString
            let title = (item["title"] as? String).flatMap { $0.isEmpty ? nil : String($0.prefix(500)) } ?? "Report"
            let operation = (item["operation"] as? String).flatMap { isOperationName($0) ? $0 : nil } ?? ""
            let helpPath = (item["helpPath"] as? String).flatMap { $0.hasPrefix("Help/") && !$0.contains("..") && $0.count <= 500 ? $0 : nil }
            var record: String?
            if let given = item["record"], !(given is NSNull) {
                if i < raw.count, let text = raw[i], let valid = validated(text) { record = valid } else { unreadable += 1 }
            }
            entries.append(SavedEntry(id: id, title: title, operation: operation, helpPath: helpPath, helpTopic: integer(item["helpContextId"]), html: item["html"] as? String ?? "", record: record))
        }
        return (entries, unreadable)
    }
    /// The raw text of each entry's `record` in a block, `entries[i].record`, found by walking the block's structure without
    /// rebuilding it (JSONSerialization would reorder the record's properties); nil for an entry without an object there.
    static func recordTexts(inBlock block: String) -> [String?]? {
        let bytes = Array(block.utf8)
        var p = 0
        let entriesKey = Array("\"entries\"".utf8), recordKey = Array("\"record\"".utf8)
        func skipWhitespace() { while p < bytes.count, bytes[p] == 0x20 || bytes[p] == 0x09 || bytes[p] == 0x0A || bytes[p] == 0x0D { p += 1 } }
        func skipString() -> Bool {
            guard p < bytes.count, bytes[p] == 0x22 else { return false }
            p += 1
            while p < bytes.count {
                if bytes[p] == 0x5C { p += 2; continue }
                if bytes[p] == 0x22 { p += 1; return true }
                p += 1
            }
            return false
        }
        /// Walks an object's members, handing each key's bytes and the position of its value to `member`, which consumes the value.
        func object(_ member: ([UInt8]) -> Bool) -> Bool {
            skipWhitespace()
            guard p < bytes.count, bytes[p] == 0x7B else { return false }
            p += 1; skipWhitespace()
            if p < bytes.count, bytes[p] == 0x7D { p += 1; return true }
            while true {
                skipWhitespace()
                let keyStart = p
                guard skipString() else { return false }
                let key = Array(bytes[keyStart..<p])
                skipWhitespace()
                guard p < bytes.count, bytes[p] == 0x3A else { return false }
                p += 1
                guard member(key) else { return false }
                skipWhitespace()
                guard p < bytes.count else { return false }
                if bytes[p] == 0x2C { p += 1; continue }
                if bytes[p] == 0x7D { p += 1; return true }
                return false
            }
        }
        func array(_ element: () -> Bool) -> Bool {
            skipWhitespace()
            guard p < bytes.count, bytes[p] == 0x5B else { return false }
            p += 1; skipWhitespace()
            if p < bytes.count, bytes[p] == 0x5D { p += 1; return true }
            while true {
                guard element() else { return false }
                skipWhitespace()
                guard p < bytes.count else { return false }
                if bytes[p] == 0x2C { p += 1; continue }
                if bytes[p] == 0x5D { p += 1; return true }
                return false
            }
        }
        func skipValue() -> Bool {
            skipWhitespace()
            guard p < bytes.count else { return false }
            switch bytes[p] {
            case 0x22: return skipString()
            case 0x7B: return object { _ in skipValue() }
            case 0x5B: return array { skipValue() }
            default:
                let start = p
                while p < bytes.count, ![0x2C, 0x7D, 0x5D, 0x20, 0x09, 0x0A, 0x0D].contains(bytes[p]) { p += 1 }
                return p > start
            }
        }
        var texts: [String?] = []
        let ok = object { key in
            guard key == entriesKey else { return skipValue() }
            return array {
                var text: String?
                skipWhitespace()
                guard p < bytes.count, bytes[p] == 0x7B else { return skipValue() }
                let ok = object { key in
                    guard key == recordKey else { return skipValue() }
                    skipWhitespace()
                    let start = p
                    guard skipValue() else { return false }
                    if bytes[start] == 0x7B { text = String(decoding: bytes[start..<p], as: UTF8.self) }
                    return true
                }
                texts.append(text)
                return ok
            }
        }
        return ok ? texts : nil
    }
}

/// Reads the columns a record points to from a workbook file through the engine (statsdirect_workbook "open": one typed columnar
/// snapshot per sheet, decoded with Snapshot), for a workbook that is not open in the program. The engine's private copy and the
/// snapshot files are removed by `close`.
final class EngineWorkbookReader {
    typealias Invoke = ([String: Any]) async throws -> [String: Any]
    /// The snapshot's cell kinds by code, as the grid names them.
    static let kinds = ["blank", "number", "text", "datetime", "timespan", "boolean", "error"]
    let path: String
    let snapshotDirectory: URL
    private let invoke: Invoke
    private var id: String?
    private struct Sheet {
        let name: String
        let snapshot: String?
        let formulaRegions: [(columns: ClosedRange<Int>, rows: ClosedRange<Int>)]
        let hidden: Bool, date1904: Bool
        /// The file's hidden rows and columns, 0-based.
        let hiddenSpans: [(columns: Bool, places: ClosedRange<Int>)]
    }
    private struct ReadColumn: Hashable {
        let span: RunRecordR.ReadSpan
        let column: Int
    }
    private var sheets: [Sheet] = []
    private var decoded: [String: [Int: SnapshotColumn]] = [:]
    var file: String { URL(fileURLWithPath: path).lastPathComponent }

    init(path: String, snapshotDirectory: URL, invoke: @escaping Invoke) {
        self.path = path; self.snapshotDirectory = snapshotDirectory; self.invoke = invoke
    }
    func open() async throws {
        do {
            let result = try await invoke(["action": "open", "path": path, "snapshot": snapshotDirectory.path])
            id = result["id"] as? String
            sheets = (result["sheets"] as? [[String: Any]] ?? []).map { sheet in
                let regions: [(columns: ClosedRange<Int>, rows: ClosedRange<Int>)] = (sheet["formulaRegions"] as? [[String: Any]] ?? []).compactMap { region in
                    guard let c0 = RunRecordR.integer(region["firstColumn"]), let c1 = RunRecordR.integer(region["lastColumn"]),
                          let r0 = RunRecordR.integer(region["firstRow"]), let r1 = RunRecordR.integer(region["lastRow"]),
                          c0 >= 0, c1 >= c0, c1 < RunRecordR.maxColumn, r0 >= 0, r1 >= r0, r1 < RunRecordR.maxRow else { return nil }
                    return (c0...c1, r0...r1)
                }
                let hidden: [(columns: Bool, places: ClosedRange<Int>)] = (sheet["hiddenSpans"] as? [[String: Any]] ?? []).compactMap { span in
                    guard let first = RunRecordR.integer(span["first"]), let last = RunRecordR.integer(span["last"]), first <= last else { return nil }
                    return (span["columns"] as? Bool == true, first...last)
                }
                return Sheet(name: sheet["name"] as? String ?? "", snapshot: sheet["snapshot"] as? String, formulaRegions: regions,
                             hidden: sheet["hidden"] as? Bool == true, date1904: sheet["date1904"] as? Bool == true, hiddenSpans: hidden)
            }
        } catch {
            if (error as NSError).userInfo["workbookErrorCode"] as? String == "workbookPassword" { throw RunRecordR.Failure(message: "\(file) needs its password to open") }
            throw error
        }
    }
    /// The texts and kinds of the frame's columns, row by row within each pointer's rows: a number as the grid shows it, a blank
    /// cell as nothing, any other kind as its text. Only the open worksheet can certify formula results. A closed workbook
    /// may have perfectly plausible but incorrect saved results even when the calculation mode is automatic.
    func read(_ frame: RunRecordR.Frame) async throws -> [[String: Any]] {
        var output: [[String: Any]] = []
        var reads: [ReadColumn: (texts: [String], kinds: [String], serials: [Any]?)] = [:]
        var ordinals: [String: [Int: [UInt32: Int]]] = [:]
        for pointer in frame.columns {
            let name = pointer.sheet ?? frame.sheet
            guard let sheet = sheets.first(where: { $0.name == name }) else { throw RunRecordR.Failure(message: "the worksheet \(name) is no longer in \(file)") }
            guard let snapshot = sheet.snapshot else { throw RunRecordR.Failure(message: "the worksheet \(name) of \(file) has no cells") }
            guard pointer.count > 0 else { output.append(["title": pointer.title, "values": [String](), "kinds": [String]()]); continue }
            guard !sheet.hidden else { throw RunRecordR.Failure(message: "the worksheet is hidden") }
            let start = pointer.firstRow - 1, end = pointer.rows.upperBound
            var omitted = IndexSet()
            for span in sheet.hiddenSpans where !span.columns {
                let lo = max(start,span.places.lowerBound), hi = min(end-1,span.places.upperBound)
                if lo <= hi { omitted.insert(integersIn: lo...hi) }
            }
            let actual = end - start - omitted.count
            try pointer.checkVisibility(actual)
            if sheet.hiddenSpans.contains(where: { $0.columns && $0.places.contains(pointer.column-1) }) {
                guard frame.blankBeyond else { throw RunRecordR.Failure(message: "a column of the worksheet is hidden") }
                output.append(["title": "", "values": Array(repeating: "", count: actual),
                               "kinds": Array(repeating: "blank", count: actual)])
                continue
            }
            let key = ReadColumn(span: RunRecordR.ReadSpan(sheet: name, rows: pointer.firstRow...pointer.rows.upperBound), column: pointer.column)
            if let read = reads[key] {
                output.append(RunRecordR.column(title: pointer.title, texts: read.texts, kinds: read.kinds, serials: read.serials, date1904: sheet.date1904)); continue
            }
            let c = pointer.column - 1, cells = try await columns(of: sheet)[c]
            if ordinals[snapshot]?[c] == nil {
                var index: [UInt32: Int] = [:]
                for (i, row) in (cells?.rows ?? []).enumerated() { index[row] = i }
                ordinals[snapshot, default: [:]][c] = index
            }
            let index = ordinals[snapshot]?[c] ?? [:]
            let formulaRows = sheet.formulaRegions.filter { $0.columns.contains(c) }.map(\.rows).sorted { $0.lowerBound < $1.lowerBound }
            var region = 0
            var texts: [String] = [], kinds: [String] = [], serials: [Any]?
            texts.reserveCapacity(pointer.count); kinds.reserveCapacity(pointer.count)
            for row in (pointer.firstRow - 1)..<pointer.rows.upperBound {
                if omitted.contains(row) { continue }
                let i = index[UInt32(row)]
                let kind = i.map { Int(cells?.kinds[$0] ?? 0) } ?? 0
                if kind == 6 { throw RunRecordR.Failure(message: "the selection contains Excel errors") }
                var text: String
                if let cells, let i, kind == 1, cells.nums[i].isFinite { text = Snapshot.jsNumber(cells.nums[i]) }
                else { text = kind == 0 ? "" : i.flatMap { cells?.texts[$0] } ?? "" }
                while region < formulaRows.count && formulaRows[region].upperBound < row { region += 1 }
                if i.flatMap({ cells?.formulas[$0] }) != nil || region < formulaRows.count && formulaRows[region].contains(row) {
                    // A saved result can be stale even when it is deliberately blank.
                    // Closed-file replay has no local worker to verify it.
                    if text.isEmpty && i.flatMap({ cells?.extras[$0] }) != "{\"savedEmpty\":true}" {
                        throw RunRecordR.Failure(message: "the workbook holds formula cells whose results are not saved")
                    }
                    throw RunRecordR.Failure(message: "open the workbook in StatsDirect to recalculate the formula cells, then try again")
                }
                // The number and the label of a date or a time, as an analysis of the open worksheet has them (Grid/analysis-source.mjs).
                if kind == 3 || kind == 4 {
                    if let cells, let i, let serial = PropensityRecordReader.timeSerial(
                        kind: kind, number: cells.nums[i], text: text, date1904: sheet.date1904) {
                        if serials == nil { serials = Array(repeating: NSNull(), count: actual) }
                        serials?[texts.count] = serial
                    }
                    text = kind == 3 ? text.hasSuffix(" 00:00:00") ? String(text.prefix(10)) : text : PropensityRecordReader.shownDuration(text)
                }
                kinds.append(kind < Self.kinds.count ? Self.kinds[kind] : "text")
                texts.append(text)
            }
            reads[key] = (texts, kinds, serials)
            output.append(RunRecordR.column(title: pointer.title, texts: texts, kinds: kinds, serials: serials, date1904: sheet.date1904))
        }
        return output
    }
    private func columns(of sheet: Sheet) async throws -> [Int: SnapshotColumn] {
        guard let snapshot = sheet.snapshot else { return [:] }
        if let known = decoded[snapshot] { return known }
        let url = URL(fileURLWithPath: snapshot)
        let contents = try await Task.detached { try Snapshot.decode(Data(contentsOf: url)) }.value
        guard let decodedSheet = contents.first else { throw RunRecordR.Failure(message: "the worksheet \(sheet.name) of \(file) could not be decoded") }
        let columns = decodedSheet.columns.reduce(into: [Int: SnapshotColumn]()) { $0[$1.col] = $1 }
        decoded[snapshot] = columns
        return columns
    }
    /// The whole columns that a recorded propensity analysis points to, as the file's worksheet holds them now: what
    /// Grid/propensity-sheet.mjs gives for a workbook that is open, with the same refusals.
    func readPropensity(_ frame: RunRecordR.Frame) async throws -> [[String: Any]] {
        let end = try PropensityRecordReader.lastRow(of: frame)
        guard let sheet = sheets.first(where: { $0.name == frame.sheet }) else { throw RunRecordR.Failure(message: "the worksheet \(frame.sheet) is no longer in \(file)") }
        guard !sheet.hidden else { throw RunRecordR.Failure(message: "the worksheet \(frame.sheet) is hidden") }
        if sheet.hiddenSpans.contains(where: { !$0.columns && $0.places.lowerBound < end }) { throw RunRecordR.Failure(message: "a row of the worksheet is hidden") }
        let held = try await columns(of: sheet)
        return try frame.columns.map { pointer in
            let c = pointer.column - 1, cells = held[c]
            if sheet.hiddenSpans.contains(where: { $0.columns && $0.places.contains(c) }) { throw RunRecordR.Failure(message: "a column of the worksheet is hidden") }
            var values = [Any](repeating: NSNull(), count: end)
            if sheet.formulaRegions.contains(where: { $0.columns.contains(c) && $0.rows.lowerBound < end }) {
                throw RunRecordR.Failure(message: "open the workbook in StatsDirect to recalculate the formula cells, then try again")
            }
            for (i, row) in (cells?.rows ?? []).enumerated() where row < UInt32(end) {
                guard let cells else { break }
                let r = Int(row), kind = Int(cells.kinds[i]), text = cells.texts[i] ?? ""
                if cells.formulas[i] != nil {
                    throw RunRecordR.Failure(message: "open the workbook in StatsDirect to recalculate the formula cells, then try again")
                }
                if kind != 0 { values[r] = try PropensityRecordReader.cell(kind: kind, number: cells.nums[i], text: text, date1904: sheet.date1904) }
            }
            return ["heading": PropensityRecordReader.heading(values[0]), "values": Array(values.dropFirst())]
        }
    }
    /// Closes the engine's copy and removes the snapshot files it wrote; returns a note for any file that was not removed.
    func close() async -> [String] {
        var notes: [String] = []
        if let id { _ = try? await invoke(["action": "close", "id": id]) }
        let store = snapshotDirectory.standardizedFileURL.path
        for sheet in sheets {
            guard let snapshot = sheet.snapshot else { continue }
            let url = URL(fileURLWithPath: snapshot).standardizedFileURL
            if url.path.hasPrefix(store + "/"), url.pathExtension == "sdcol" { try? FileManager.default.removeItem(at: url) }
            else { notes.append("A worksheet snapshot was left at " + url.path) }
        }
        sheets = []; id = nil; decoded = [:]
        return notes
    }
}

/// A report that already holds the most sections StatsDirect saves and opens again refuses a further result or text section, with
/// Windows' words (reliability audit D2; ReportEditor host.js FULL in 5.4.7).
struct ReportFull: LocalizedError {
    static let message = "This report holds 10,000 sections, the most StatsDirect can save and open again. Save it and start a new report for further results."
    var errorDescription: String? { Self.message }
    @MainActor static func holdsMost(_ report: Document) -> Bool { (report.reportEntries?.count ?? 0) >= RunRecordR.reportResultLimit }
    /// Reliability audit D2 (Codex's retest of Windows dc510bdd; as Windows 6b0f75f7): why an Undo or Redo is refused, when the sections
    /// it would bring back take the report past the most StatsDirect can save and open again; nil when the step may be taken. It counts
    /// what the step would do: the sections it removes that are present, and those it brings back that are not.
    @MainActor static func stepRefusal(_ report: Document, _ change: ReportChange, undo: Bool) -> String? {
        let entries = report.reportEntries ?? [], present = Set(entries.map(\.id))
        let removing = Set((undo ? change.added : change.removed).map(\.entry.id)).intersection(present)
        let restoring = Set((undo ? change.removed : change.added).map(\.entry.id)).subtracting(present)
        let after = entries.count - removing.count + restoring.count
        guard !restoring.isEmpty, after > RunRecordR.reportResultLimit else { return nil }
        return stepRefused(undo: undo, sections: restoring.count, after: after)
    }
    /// Windows' sentence for an Undo (host.js undoRefused). Results added after a step are outside the edit history, so on the Mac a Redo
    /// can bring back a text section too (Add Text, Undo, then results); Windows' Redo never adds one.
    static func stepRefused(undo: Bool, sections: Int, after: Int) -> String {
        let what = undo ? (sections == 1 ? "bringing back the deleted section" : "bringing back \(RunRecordR.reportCount(sections)) deleted sections")
                        : (sections == 1 ? "adding the text section again" : "adding \(RunRecordR.reportCount(sections)) text sections again")
        return "Nothing was \(undo ? "undone" : "redone"): \(what) would take this report to \(RunRecordR.reportCount(after)) sections, more than the 10,000 StatsDirect can save and open again."
    }
    /// Windows' sentence for an HTML or notebook save of more sections than StatsDirect opens again (host.js savable, 6b0f75f7): such a
    /// file is never written.
    static func notSaved(_ count: Int) -> String {
        "This report has \(RunRecordR.reportCount(count)) sections, more than the 10,000 StatsDirect can open again, so it was not saved. Delete sections, then save it again."
    }
}
