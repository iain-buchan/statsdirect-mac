import Foundation

@main struct WorksheetSaveTests {
    static func main() throws {
        var total = 0
        func check(_ ok: Bool) { precondition(ok); total += 1 }
        let names: [(String?,String?,WorksheetSave)] = [
            (nil,nil,.excel),("Data.csv",nil,.csv),("Data.tsv",nil,.csv),
            (nil,"rds",.r("rds")),(nil,"RData",.r("RData"))
        ]
        for (name,format,expected) in names {
            func route(_ count: Int, _ edits: Bool) -> WorksheetSave {
                WorksheetSave(csvName: name, rFormat: format, menu: ["sheetCount":count,"requiresWorkbook":edits])
            }
            check(route(1,false) == expected)
            check(route(1,true) == .excel)
            check(route(2,true) == .excel)
            let multi: WorksheetSave = format == "RData" ? .r("RData") : .excel
            check(route(2,false) == multi)
        }
        let fm = FileManager.default
        let directory = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try fm.createDirectory(at:directory, withIntermediateDirectories:false)
        defer { try? fm.removeItem(at:directory) }
        let file = directory.appendingPathComponent("Source.rds")
        try Data("original".utf8).write(to:file)
        let hard = directory.appendingPathComponent("Hard.rds")
        try fm.linkItem(at:file,to:hard)
        let soft = directory.appendingPathComponent("Alias.rds")
        try fm.createSymbolicLink(at:soft,withDestinationURL:file)
        check(WorksheetSave.sameFile(file,file))
        check(WorksheetSave.sameFile(file,soft))
        check(WorksheetSave.sameFile(file,hard))
        check(!WorksheetSave.sameFile(file,directory.appendingPathComponent("Copy.rds")))
        check(!WorksheetSave.sameFile(nil,file))
        print("PASS \(total) worksheet save routes and source checks")
    }
}
