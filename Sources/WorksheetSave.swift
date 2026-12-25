import Foundation

/// One decision for the File menu, toolbar, keyboard shortcut and Save on close.
/// A data-only export must never discard layout changes or replace its own source.
enum WorksheetSave: Equatable {
    case excel, csv, r(String)

    init(csvName: String?, rFormat: String?, menu: [String:Any]) {
        if menu["requiresWorkbook"] as? Bool == true { self = .excel; return }
        if let format = rFormat {
            if format.lowercased() == "rds" && Self.multiple(menu) { self = .excel; return }
            self = .r(format)
        } else if csvName != nil && !Self.multiple(menu) { self = .csv }
        else { self = .excel }
    }

    private static func multiple(_ menu: [String:Any]) -> Bool {
        (menu["sheetCount"] as? Int ?? 1) > 1
    }

    var title: String {
        switch self {
        case .excel: return "Save Excel…"
        case .csv: return "Save CSV or TSV…"
        case .r: return "Save R Data…"
        }
    }

    static func sameFile(_ source: URL?, _ target: URL) -> Bool {
        guard let source, source.isFileURL, target.isFileURL else { return false }
        let a = source.standardizedFileURL.resolvingSymlinksInPath()
        let b = target.standardizedFileURL.resolvingSymlinksInPath()
        if a.path.caseInsensitiveCompare(b.path) == .orderedSame { return true }
        guard let id = try? a.resourceValues(forKeys: [.fileResourceIdentifierKey]).fileResourceIdentifier,
              let other = try? b.resourceValues(forKeys: [.fileResourceIdentifierKey]).fileResourceIdentifier else { return false }
        return (id as? NSObject)?.isEqual(other) == true
    }
}
