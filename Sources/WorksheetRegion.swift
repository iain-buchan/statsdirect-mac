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
}
