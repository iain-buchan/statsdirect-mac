import Foundation
import WebKit

/// How this Mac writes dates, decimals and money, by which the worksheet and the forms read what is typed in them (Grid/typed-entry.mjs):
/// 5/6/2020 is 5 June in the United Kingdom and 6 May in the United States.
enum WorksheetRegion {
    static var script: WKUserScript {
        let json = (try? JSONSerialization.data(withJSONObject: settings())).map { String(decoding: $0, as: UTF8.self) }
        return WKUserScript(source: "window.statsDirectRegion=\(json ?? "undefined")", injectionTime: .atDocumentStart, forMainFrameOnly: true)
    }
    static func settings(region: Locale = .current, language: Locale = Locale(identifier: Locale.preferredLanguages.first ?? "en")) -> [String: Any] {
        let dates = DateFormatter(), money = NumberFormatter()
        dates.locale = region; dates.dateStyle = .short; dates.timeStyle = .none
        money.locale = region; money.numberStyle = .currency
        // The pattern of a short date, such as dd/MM/y, without quoted words or the marks of right-to-left writing.
        func plain(_ text: String?) -> String { (text ?? "").replacingOccurrences(of: "'[^']*'|\\p{Cf}", with: "", options: .regularExpression) }
        let pattern = plain(dates.dateFormat)
        var order = "", separator = ""
        for letter in pattern {
            let part = letter == "L" ? "m" : letter.lowercased()
            if "dmy".contains(part) { if !order.contains(part) { order += part } }
            else if order.count == 1, separator.isEmpty, !letter.isWhitespace { separator = String(letter) }
        }
        dates.locale = language
        let names = [dates.monthSymbols, dates.shortMonthSymbols, dates.standaloneMonthSymbols, dates.shortStandaloneMonthSymbols]
        let months = names.flatMap { $0 ?? [] }.map { $0.lowercased(with: language).trimmingCharacters(in: CharacterSet(charactersIn: ".")) }
        return ["order": order.count == 3 ? order : "dmy", "separator": separator, "decimalComma": region.decimalSeparator == ",",
                "decimalSeparator": region.decimalSeparator ?? ".", "groupingSeparator": region.groupingSeparator ?? "",
                "currency": plain(money.currencySymbol).precomposedStringWithCompatibilityMapping, "months": months.count == 48 ? months : []]
    }
    /// The same for the formula engine, which reads the text of a cell as Excel does in the region (FormulaEngine, Region.cs): with the months
    /// named in the region's own language, whatever this Mac speaks, and as they stand alone ("grudzień", not "grudnia").
    static func formulas(region: Locale = .current) -> [String: Any] {
        var settings = settings(region: region, language: region)
        settings["months"] = Array((settings["months"] as? [String] ?? []).suffix(24))
        let dates = DateFormatter(), money = NumberFormatter()
        dates.locale = region; dates.dateStyle = .long; dates.timeStyle = .none
        money.locale = region; money.numberStyle = .currency
        // December 25, 1979, not 25 December 1979.
        let long = (dates.dateFormat ?? "").filter { "Mdy".contains($0) }
        settings["monthFirst"] = long.hasPrefix("M") && long.hasSuffix("y")
        let amount = money.positiveFormat ?? ""
        if let sign = amount.firstIndex(of: "\u{A4}"), let figure = amount.firstIndex(of: "0") { settings["currencyBehind"] = sign > figure }
        return settings
    }
}
