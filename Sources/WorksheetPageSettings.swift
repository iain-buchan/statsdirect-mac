import Foundation

/// Windows PageSetup in frmSpreadsheetGear keeps the paper and changes
/// orientation, colour and margins. The workbook stores inches, AppKit points.
struct WorksheetPageSettings: Equatable {
    struct Invalid: LocalizedError {
        var errorDescription: String? { "Check the orientation, colour and margins in Page Setup." }
    }
    let landscape: Bool, blackAndWhite: Bool
    let top: Double, bottom: Double, left: Double, right: Double

    init(_ fields: [String:Any]) throws {
        func margin(_ name: String) throws -> Double {
            guard let n=fields[name] as? NSNumber, CFGetTypeID(n) != CFBooleanGetTypeID(),
                  (0...100).contains(n.doubleValue) else { throw Invalid() }
            return n.doubleValue
        }
        guard let orientation=fields["orientation"] as? String, ["portrait","landscape"].contains(orientation),
              let bw=fields["blackAndWhite"] as? NSNumber, CFGetTypeID(bw) == CFBooleanGetTypeID() else { throw Invalid() }
        landscape=orientation=="landscape"
        blackAndWhite=bw.boolValue
        top=try margin("top")
        bottom=try margin("bottom")
        left=try margin("left")
        right=try margin("right")
    }

    var fields: [String:Any] {
        ["orientation":landscape ? "landscape" : "portrait", "blackAndWhite":blackAndWhite,
         "top":top, "bottom":bottom, "left":left, "right":right]
    }

    // Keep the page title and number even when the worksheet requests a
    // smaller margin. Never change the settings stored with the workbook.
    var paperMargins: (top:Double,bottom:Double,left:Double,right:Double) {
        (max(18,top*72), max(18,bottom*72), left*72, right*72)
    }
    func fits(width: Double, height: Double) -> Bool {
        let m=paperMargins
        return width > m.left + m.right && height > m.top + m.bottom
    }

    func printableHTML(_ body: String) -> String {
        if !blackAndWhite { return body }
        return "<style>th,td{color:black!important;background:white!important;border-color:black!important}</style>" + body
    }

    static func marginText(_ value: Double, locale: Locale = .current) -> String {
        let text=String(value)
        return text.replacingOccurrences(of: ".", with: locale.decimalSeparator ?? ".")
    }
    static func parseMargin(_ text: String, locale: Locale = .current) -> Double? {
        let decimal = text.trimmingCharacters(in: .whitespacesAndNewlines)
            .replacingOccurrences(of: locale.decimalSeparator ?? ".", with: ".")
        guard decimal.utf8.allSatisfy({ $0 == 46 || (48...57).contains($0) }),
              let value=Double(decimal), (0...100).contains(value) else { return nil }
        return value
    }
}
