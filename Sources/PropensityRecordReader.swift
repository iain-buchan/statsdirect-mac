import Foundation
import WebKit

/// The columns of a recorded propensity analysis as its worksheet holds them now, for its script in R and for a notebook. The
/// record keeps the design and the worksheet rows, never a value, so the values are read again: whole columns from row 1, a blank
/// cell as nothing and text as text, so that every row keeps its place (Windows 5.4.18, PropensityRecord.Read). The engine
/// compares each column with the one that was analysed. Nothing is read while the worksheet, a row or a column of it is hidden.
enum PropensityRecordReader {
    static let mode = "PropensityRows"

    /// The last worksheet row of the columns: every one of them runs from the heading in row 1 to the same row, on one worksheet.
    static func lastRow(of frame: RunRecordR.Frame) throws -> Int {
        guard let end = frame.columns.first?.rows.upperBound, (5...50_001).contains(end), frame.columns.count <= 61,
              (end - 1) * frame.columns.count <= 500_000,
              frame.columns.allSatisfy({ $0.hasTitle && $0.rows == 1...end && ($0.sheet ?? frame.sheet) == frame.sheet }) else {
            throw RunRecordR.Failure(message: "the record does not describe a worksheet of this analysis")
        }
        return end
    }
    /// From the worksheet of a workbook that is open (Grid/propensity-sheet.mjs, propensityColumns).
    @MainActor static func read(_ frame: RunRecordR.Frame, fromGrid grid: Document) async throws -> [[String: Any]] {
        let end = try lastRow(of: frame)
        let answer = try await PropensityGuide.ask(grid, "propensityColumns",
                                                   ["sheet": frame.sheet, "columns": frame.columns.map(\.column), "end": end])
        guard let columns = answer["columns"] as? [[String: Any]], columns.count == frame.columns.count else {
            throw RunRecordR.Failure(message: "the worksheet did not return the recorded columns")
        }
        return columns
    }

    /// A cell of a workbook that is read from its file, as the grid gives it: the engine's kinds are 1 a number, 3 a date, 4 a
    /// duration, 5 TRUE or FALSE and 6 an error. A date and a duration are the numbers that the file holds.
    static func cell(kind: Int, number: Double, text: String, date1904: Bool) throws -> Any {
        switch kind {
        case 1 where number.isFinite: return number == 0 ? 0 : number
        case 3, 4: return timeSerial(kind: kind, number: number, text: text, date1904: date1904) ?? text
        case 5: return text.uppercased()
        case 6: throw RunRecordR.Failure(message: "the worksheet contains Excel errors")
        default: return text
        }
    }
    static func heading(_ value: Any) -> String {
        if let number = value as? Double { return Snapshot.jsNumber(number).trimmingCharacters(in: .whitespacesAndNewlines) }
        return (value as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
    }

    // As in Grid/store.mjs, the label can hide part of a millisecond. Only reconstruct
    // a date or duration from its text when the workbook supplied no serial number.
    static func timeSerial(kind: Int, number: Double, text: String, date1904: Bool) -> Double? {
        if number.isFinite { return number }
        return kind == 3 ? dateSerial(text, date1904: date1904) : durationDays(text)
    }

    // The same conversions as Grid/serial.mjs, whose comments explain them; Tests/Propensity compares the two.
    private static let day = 86_400_000.0
    private static let datePattern = try? NSRegularExpression(pattern: "^([0-9]{4})-([0-9]{2})-([0-9]{2})(?:[ T]([0-9]{2}):([0-9]{2})(?::([0-9]{2})(?:\\.([0-9]{1,7})[0-9]*)?)?)?Z?$")
    private static let durationPattern = try? NSRegularExpression(pattern: "^(-)?(?:([0-9]+)\\.)?([0-9]+):([0-5][0-9]):([0-5][0-9])(?:\\.([0-9]{1,7}))?$")
    private static func parts(_ text: String, _ pattern: NSRegularExpression?) -> [String?]? {
        guard let match = pattern?.firstMatch(in: text, range: NSRange(text.startIndex..., in: text)) else { return nil }
        return (0..<match.numberOfRanges).map { Range(match.range(at: $0), in: text).map { String(text[$0]) } }
    }
    private static func fraction(_ digits: String?) -> Double {
        guard let digits, let value = Double(digits.padding(toLength: 7, withPad: "0", startingAt: 0)) else { return 0 }
        return value / 10_000
    }
    static func dateSerial(_ text: String, date1904: Bool) -> Double? {
        guard let m = parts(text, datePattern) else { return nil }
        let n = m[1...6].map { Int($0 ?? "0") ?? 0 }
        let year = n[0], month = n[1], date = n[2], hour = n[3], minute = n[4], second = n[5]
        let leapDay = !date1904 && year == 1900 && month == 2 && date == 29
        guard year >= 1899, hour <= 23, minute <= 59, second <= 59, let days = leapDay ? dayNumber(1900, 3, 1) : dayNumber(year, month, date) else { return nil }
        let clock = Double(((hour * 60 + minute) * 60 + second) * 1000) + fraction(m[7]).rounded(.towardZero)
        var serial = (Double(days) * day + clock) / day
        serial -= date1904 ? 1462 : leapDay || serial < 61 ? 1 : 0
        return serial >= (date1904 ? 0 : 1) ? serial : nil
    }
    static func durationDays(_ text: String) -> Double? {
        guard let m = parts(text, durationPattern) else { return nil }
        let n = m[2...5].map { Double($0 ?? "0") ?? 0 }
        let value = (n[0] * day + ((n[1] * 60 + n[2]) * 60 + n[3]) * 1000 + fraction(m[6])) / day
        return m[1] == nil ? value : -value
    }
    /// 25:30:00 for 1.01:30:00, as the worksheet shows it.
    static func shownDuration(_ text: String) -> String {
        guard let m = parts(text, durationPattern), let days = Int(m[2] ?? "0"), let hours = Int(m[3] ?? "0") else { return text }
        var digits = m[6] ?? ""
        while digits.hasSuffix("0") { digits.removeLast() }
        let total = String(days * 24 + hours)
        let sign: String = m[1] ?? "", minutes: String = m[4] ?? "", seconds: String = m[5] ?? "", padding: String = total.count < 2 ? "0" : ""
        let clock = "\(sign)\(padding)\(total):\(minutes):\(seconds)"
        return digits.isEmpty ? clock : "\(clock).\(digits)"
    }
    /// Days from 30 December 1899 to a date of the Gregorian calendar, or nil when there is no such date.
    private static func dayNumber(_ year: Int, _ month: Int, _ day: Int) -> Int? {
        let leap = year % 4 == 0 && (year % 100 != 0 || year % 400 == 0)
        let lengths = [31, leap ? 29 : 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31]
        guard (1...12).contains(month), (1...lengths[month - 1]).contains(day) else { return nil }
        let y = year - 1
        let before = y * 365 + y / 4 - y / 100 + y / 400 + lengths[..<(month - 1)].reduce(0, +) + day
        return before - 693_594   // 30 December 1899 is day 693,594
    }
}
