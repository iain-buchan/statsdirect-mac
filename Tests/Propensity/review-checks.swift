import Cocoa
import WebKit

/// What the guide asks for again before it runs (Codex's audit of 24 December 2026, corrected in Windows 5.4.19): the columns, when
/// their places have changed and two have the same heading, and the approval of the rows that are left out. The guide of 1.2.11 took
/// the other column of that heading, 2.24 in place of 2.20 with these data, and ran through the step tabs without the approval.
extension PropensityChecks {
    /// A column of a worksheet by its number, heading first. An empty value leaves its cell blank.
    private static func cells(_ column: Int, _ heading: String, _ values: [String]) -> [(Int, Int, String)] {
        ([heading] + values).enumerated().filter { !$0.element.isEmpty }.map { (column, $0.offset, $0.element) }
    }

    static func reviewChecks(_ v: Viewer) async throws {
        let people = 0..<34
        let arm = people.map { String($0 % 2) }
        // The outcome of the eighth person, in worksheet row 9, is missing.
        let response = people.map { $0 == 7 ? "" : String(Double(2 * ($0 % 2)) + Double($0) / 7) }
        let other = people.map { String(($0 * 17 + 3) % 13) }
        let chosen = people.map { String(($0 * $0 + 5 * $0 + 8) % 23) }

        let book = v.newWorksheetForTests()
        try await wait("a worksheet to review") { book.gridPageReady && book.pendingWorkbook == nil && v.active === book }
        try await type(book, cells(0, "Arm", arm) + cells(1, "Response", response) + cells(2, "Score", other) + cells(3, "Score", chosen))
        let guide = try await open(v, guides: 1)
        func reports() -> Int { v.documents.reduce(0) { $0 + ($1.kind == "report" ? $1.reportEntries?.count ?? 0 : 0) } }
        let earlier = reports()

        try await sample(guide, baseline: "D")
        try await press(guide, "#next")
        let refused = "q('nav [data-step=\"2\"]').hasAttribute('aria-current') && q('#notice').textContent.includes('excluded')"
        try await until(guide, refused, "rows are left out only with approval")
        try await press(guide, "#exclusions")
        try await reviewed(guide)

        try await press(guide, "nav [data-step='2']")
        try await until(guide, "q('#exclusions')?.checked", "the approval is still given on the way back")
        try await press(guide, "#exclusions")
        try await until(guide, "!q('#exclusions').checked", "the approval withdrawn")
        let later = "[3,4,5].every(n=>q('nav [data-step=\"'+n+'\"]').disabled)"
        try check(try await holds(guide, later + " && !q('#run') && !q('#design')"), "without the approval of left-out rows, no later step can be opened from the step tabs")
        try await press(guide, "#next")
        try await until(guide, refused, "Next asks for the approval again")
        try check(reports() == earlier, "no result is made from rows that are not approved")

        // The two columns are cut and pasted one place to the right. A Score is now in column D again, but it is the other one.
        try await front(v, book)
        try await type(book, cells(2, "Extra", other) + cells(3, "Score", other) + cells(4, "Score", chosen))
        try await front(v, guide.document)
        try await until(guide, "q('#reload')", "the moved columns are noticed")
        try await press(guide, "#reload")
        try await until(guide, "q('#pool') && !q('#reload')", "Reload worksheet")
        let asks = "q('#notice').textContent.includes('An assigned heading is duplicated. Choose your columns again.')"
        try check(try await holds(guide, emptyRoles + " && " + asks), "after columns with the same heading have moved, Reload worksheet asks for the columns again")

        try await sample(guide, baseline: "E")
        try await press(guide, "#exclusions")
        try await reviewed(guide)
        try await press(guide, "#run")
        try await wait("the result in the report") { v.active?.kind == "report" && reports() == earlier + 1 && !guide.writing }
        guard let output = v.active, let entry = output.reportEntries?.last else { throw failure("No result") }
        let right = entry.body.contains("treated minus control, 2.20.")
        if !right { print("The report says: " + entry.body.replacingOccurrences(of: "<[^>]+>", with: " ", options: .regularExpression).prefix(2000)) }
        let settings = object(entry.record)["parameters"] as? [String: Any] ?? [:]
        let rows = settings["rows"] as? [Int] ?? []
        try check(right && rows == (2...35).filter { $0 != 9 }, "the column chosen again gives its own estimate, from the 33 complete rows")

        v.closeDocument(guide.document)
        v.remove(output)
        book.gridDirty = false
        v.remove(book)
        try await wait("the review closed") { v.propensityGuides.isEmpty && !v.documents.contains { $0 === book || $0 === output } }
    }

    /// The columns by letter, their coding and the design, up to the approval of the rows that are left out.
    private static func sample(_ guide: PropensityGuide, baseline: String) async throws {
        for letter in ["A", "B", baseline] { try await column(guide, letter) }
        try await until(guide, "role('exposure')==='A' && role('outcome')==='B' && role('baseline')===\(quoted(baseline))", "columns A, B and \(baseline) chosen")
        try await press(guide, "#next")
        try await choose(guide, "#treated", "1")
        try await choose(guide, "#scale", "continuous")
        try await choose(guide, "#type" + baseline, "continuous")
        try await press(guide, "#next")
        try await press(guide, "#weight")
        try await press(guide, "[name='target'][value='ATT']")
        try await press(guide, "#confirmStudy")
        try await until(guide, "q('#exclusions') && !q('#exclusions').checked", "the left-out row needs approval")
    }

    /// The fit, with its balance and overlap accepted, as far as the outcome with Run.
    private static func reviewed(_ guide: PropensityGuide) async throws {
        try await press(guide, "#next")
        try await press(guide, "#allLinear")
        try await press(guide, "#next")
        try await press(guide, "#tab1")
        try await until(guide, "q('#accept') && !q('#accept').checked", "the design to review")
        try await press(guide, "#accept")
        try await press(guide, "#next")
        try await until(guide, "q('#run') && !q('#run').disabled", "the reviewed outcome")
    }
}
