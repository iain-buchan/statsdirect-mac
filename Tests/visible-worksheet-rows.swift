// Native console coverage of the production record verifier, open grid reads, file
// snapshot reads and computed worksheet placement. Only the UI transport is replaced.
import Foundation
enum MockWorld { case page }

typealias Object = [String: Any]
struct Entry { let id: String }
struct ReportChange {
    struct Item { let entry: Entry }
    let added: [Item], removed: [Item]
}
enum PropensityGuide {
    static func ask(_ grid: Document, _ method: String, _ request: Object) async throws -> Object {
        fatalError("No guide in this driver")
    }
}

@MainActor final class Document {
    let kind = "grid", workbookName = "Synthetic.xlsx"
    let workbookSourceURL: URL? = nil
    var reportEntries: [Entry]?
    var web: Document { self }
    let sheet: Object
    init(sheet: Object) { self.sheet = sheet }

    func callAsyncJavaScript(_ script: String, arguments: Object, in frame: Int?, in world: MockWorld,
                             completionHandler: (Result<Any, Error>) -> Void) {
        do {
            precondition(script.contains("worksheets()") || script.contains("columnValues"))
            var request = arguments
            request["sheet"] = sheet
            let message = try JSONSerialization.data(withJSONObject: request)
            let p = Process(), pipe = Pipe()
            p.executableURL = URL(fileURLWithPath: "/usr/bin/env")
            p.arguments = ["node", CommandLine.arguments[2], String(decoding: message, as: UTF8.self)]
            p.standardOutput = pipe
            try p.run()
            let response = pipe.fileHandleForReading.readDataToEndOfFile()
            p.waitUntilExit()
            precondition(p.terminationStatus == 0)
            let result = try JSONSerialization.jsonObject(with: response) as! Object
            if let error = result["error"] as? String { throw RunRecordR.Failure(message: error) }
            completionHandler(.success(result))
        } catch { completionHandler(.failure(error)) }
    }
}

@main struct VisibleWorksheetRows {
    static func record(_ filtered: Bool, hash: String? = "0123456789abcdef", columns: [Int] = [1]) -> Object {
        let pointers: [Object] = columns.map { number in
            var pointer: Object = ["title":"Column \(number)", "column":number, "rows":[1,6], "hasTitle":true]
            pointer["contiguousSource"] = !filtered
            pointer["hash"] = hash
            return pointer
        }
        let input: Object = ["kind":"frame", "name":"data", "file":"Synthetic.xlsx", "sheet":"Study", "columns":pointers]
        return ["version":1, "operation":"Rank", "run":"2026-01-01T00:00:00Z", "inputs":[input]]
    }

    @MainActor static func main() async throws {
        var checks = 0, failures = 0
        func check(_ ok: Bool, _ why: String) {
            checks += 1
            if !ok { failures += 1 }
            print(ok ? "PASS" : "FAIL", why)
        }
        func valid(_ record: Object) throws -> Bool {
            let bytes = try JSONSerialization.data(withJSONObject: record)
            return RunRecordR.validated(String(decoding: bytes, as: UTF8.self)) != nil
        }
        let current = record(true)
        let frame = RunRecordR.requests(in: current)[0].frame!
        check(try valid(current) && frame.columns[0].count == 5 && frame.columns[0].hasValueHash, "filtered reads budget five physical rows and require a hash check")
        let malformed: [Any] = [[], [1,4,5,6], [2,4,4,6], [2,5,4,6], [2,4,5,7], [2,4,5.5,6], [2,"4",5,6] as [Any], true, NSNull()]
        for value in malformed {
            check(RunRecordR.rowMap(value, first: 2, last: 6) == nil, "reject malformed visible rows \(value)")
        }
        check(RunRecordR.requests(in:record(true, hash:nil))[0].frame == nil, "unheld filtered frame without hash refused")

        let root = URL(fileURLWithPath: CommandLine.arguments[1], isDirectory: true)
        let cols = [[10,777,20,nil,30], [111,222,333,444,555], [1,2,3,4,5]] as [[Int?]]
        var cells: [Object] = []
        let columns: [SnapshotColumn] = cols.enumerated().map { c, values in
            let name = "Column \(c+1)"
            cells.append(["row":0,"col":c,"kind":"text","text":name])
            for (i,n) in values.enumerated() {
                if let n { cells.append(["row":i+1,"col":c,"kind":"number","text":String(n)]) }
            }
            return SnapshotColumn(col:c, rows:[0,1,2,3,4,5], kinds:[2]+values.map { $0 == nil ? 0 : 1 },
                                  nums:[.nan]+values.map { $0.map(Double.init) ?? .nan }, texts:[0:name])
        }
        let snapshot = root.appendingPathComponent("Synthetic.sdcol")
        let bytes = Snapshot.encode([SnapshotSheet(name:"Study",columns:columns)])
        func test(_ name: String, _ spans: [Object], _ f: RunRecordR.Frame, _ expected: [[String]]?) async throws {
            try bytes.write(to: snapshot)
            let sheet: Object = ["name":"Study", "rows":6, "columns":3, "cells":cells,
                                 "headerRow":true, "hiddenSpans":spans, "snapshot":snapshot.path]
            let closed = EngineWorkbookReader(path:"/Synthetic.xlsx",snapshotDirectory:root) { _ in
                ["id":"synthetic", "sheets":[sheet]]
            }
            try await closed.open()
            for path in ["file","grid"] {
                do {
                    let output: [Object]
                    if path == "file" { output = try await closed.read(f) }
                    else { output = try await RunRecordR.read(f, fromGrid:Document(sheet:sheet)) }
                    let actual = output.compactMap { $0["values"] as? [String] }
                    check(expected == actual, "\(path) \(name) \(actual)")
                } catch {
                    let message = error.localizedDescription
                    check(expected == nil && (message.contains("hidden") || message.contains("visible worksheet rows")), "\(path) \(name) \(message)")
                }
            }
            _ = await closed.close()
        }
        let off: Object = ["first":2,"last":2,"columns":false]
        let concealed: Object = ["first":1,"last":1,"columns":true]
        let kept = ["10","20","","30"], all = ["10","777","20","","30"]
        let plain = RunRecordR.requests(in:record(false))[0].frame!
        try await test("same rows", [off], frame, [kept])
        try await test("revealed candidate requires engine verification", [], frame, [all])
        try await test("changed candidate requires engine verification", [["first":3,"last":3,"columns":false]], frame, [["10","777","","30"]])
        try await test("old record without filter", [], plain, [all])
        try await test("new filter with hash", [off], plain, [kept])
        let unhashed = RunRecordR.requests(in:record(false,hash:nil))[0].frame!
        try await test("new filter without hash", [off], unhashed, nil)
        try await test("outside range", [["first":6,"last":7,"columns":false]], plain, [all])
        let b = RunRecordR.requests(in:record(true,columns:[2]))[0].frame!
        try await test("hidden column", [off,concealed], b, nil)
        var band = RunRecordR.requests(in:record(true,columns:[1,2,3,4]))[0].frame!
        band.blankBeyond = true
        let blanks = Array(repeating:"",count:4)
        try await test("relocation band", [off,concealed], band, [kept, blanks, ["1","3","4","5"], blanks])
        let full = Array(repeating:"",count:5)
        try await test("relocation after reveal", [concealed], band, [all,full,["1","2","3","4","5"],full])

        func output(_ rows: Any?, title: Bool = true) -> [Int]? {
            let source: Object = ["sheet":0, "sheetName":"Study", "columns":["A","B","C"], "width":3, "firstRow":title ? 2 : 1, "rows":6]
            var range: Object = ["firstRow":title ? 2 : 1, "lastRow":6]
            range["visibleRows"] = rows
            let cells: [Object] = (0...4).map { ["col":0,"row":$0,"text":String($0)] }
            let frame: Object = ["cells":cells, "rows":5, "columns":1, "headerRow":true]
            let plan = derivedWorksheet(source: source, range: range, frame: frame)
            return (plan?.sheet["cells"] as? [Object])?.compactMap { $0["row"] as? Int }
        }
        check(output([2,4,5,6]) == [0,1,3,4,5], "derived cells leave the gap in place")
        check(output([1,3,4,6],title:false) == [0,1,3,4,6], "untitled source gains a row for headings")
        check(output(nil) == nil, "refuse missing row map on compact output")
        for value in malformed { check(output(value) == nil, "reject malformed derived map \(value)") }
        // WebKit JSON crosses as NSNumber. A Boolean can bridge to 1 in a direct [Int] cast.
        let boolean = try JSONSerialization.jsonObject(with: Data("[true,3,4,6]".utf8))
        check(output(boolean,title:false) == nil, "a Boolean cannot identify worksheet row one")
        print("\(checks - failures)/\(checks) checks passed")
        if failures > 0 { exit(1) }
    }
}
