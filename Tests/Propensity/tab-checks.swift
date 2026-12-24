import AppKit
import WebKit

/// The guide's tab among the other documents, and what the worksheet reader accepts (Windows: tests/Propensity/TabChecks.cs).
extension PropensityChecks {
    static func offered(_ v: Viewer, _ action: Selector) -> (title: String, enabled: Bool) {
        let item = NSMenuItem(title: "", action: action, keyEquivalent: "")
        let enabled = v.validateMenuItem(item)
        return (item.title, enabled)
    }

    static func tabChecks(_ v: Viewer) async throws {
        let menu = try menuItem("Analysis", "Regression and Correlation").submenu?.items ?? []
        let last = menu.last, before = menu.dropLast().last
        try check(last?.title == caption && before?.title.hasPrefix("Cox") == true && menu.filter { $0.title == caption }.count == 1,
                  "Propensity Scores and Regression is the last command of Regression and Correlation, after Cox")
        try check(last?.toolTip?.contains("match or weight two groups") == true, "the command's tip says what it does")
        let listed = v.worksheetCommands.filter { $0.title == caption }
        try check(listed.count == 1 && listed.first?.id == PropensityGuide.command && listed.first?.path == ["Analysis", "Regression and Correlation"],
                  "listed once among the worksheet commands, by its command name")

        guard let blank = v.active else { throw failure("No worksheet") }
        let sheetName = try await js(blank.web, "return statsDirectGrid.propensitySource().sheet") as? String ?? ""
        var guide = try await open(v, guides: 1)
        let explained = "document.body.innerText.includes('Use column headings in row 1 with one observation per row below.') && document.body.innerText.includes('Example workbook')"
        try await until(guide, "q('#reload') && " + explained, "an empty worksheet is explained, with the way to the worked example")
        try check(try await holds(guide, "!q('#pool') && !q('#next')"), "nothing can be chosen from an empty worksheet")
        let whole = guide.document.item.view?.frame.width ?? 0
        try check(v.strip(caption) && v.window.title == caption + " · StatsDirect" && whole > 820 && v.workspaceSplit.arrangedSubviews.count == 1,
                  "the guide is a tab as wide as the documents area, with no pane and no window of its own")

        try await front(v, blank)
        var cells: [(Int, Int, String)] = [(0, 0, "Group"), (1, 0, "Score"), (2, 0, "Age"), (4, 0, "Smoker")]
        for r in 1...12 {
            cells.append((0, r, r % 2 == 0 ? "treated" : "control"))
            cells.append((1, r, String(10.5 + Double(r))))
            cells.append((2, r, r == 3 ? "*" : String(30 + r)))
            cells.append((3, r, "no heading"))
            cells.append((4, r, r % 3 == 0 ? "TRUE" : "FALSE"))
        }
        try await type(blank, cells)
        try await front(v, guide.document)
        try await press(guide, "#reload")
        try await until(guide, "q('#pool') && ['A','B','C','E'].every(c=>q('[data-column='+c+']')) && !q('[data-column=D]') && " + emptyRoles,
                        "after Reload worksheet the headed columns are listed, the column without a heading is not, and nothing is chosen")
        try check(try await holds(guide, "!/again/i.test(q('#notice').innerText)"), "the first worksheet that can be read is not announced as a change to an earlier choice")

        // The File menu of the tab in front: the guide is not a document, so there is nothing to save; Close and Print are its own.
        let save = offered(v, #selector(Viewer.saveDocument)), saveAs = offered(v, #selector(Viewer.saveDocumentAs))
        try check(!save.enabled && !saveAs.enabled && save.title == "Save" && saveAs.title == "Save As…", "Save and Save As are shown and not offered while the guide is in front")
        try check(offered(v, #selector(Viewer.printPage)).enabled && offered(v, #selector(Viewer.closeTab)).enabled, "Close and Print are offered")
        try check(guide.document.tip == caption + " · " + PropensityGuide.book(blank) + " / " + sheetName, "the tab's tip names the workbook and the worksheet")
        guide.saveRequested()
        try await until(guide, "q('#notice').innerText.includes('Use Design report or Run, then save the report to keep the analysis.')",
                        "a request to save says where the analysis is kept")

        // F1 pressed in the page opens the chapter, as the Help button and the Help menu do.
        for entry in ["F1", "Help button", "Help menu"] {
            switch entry {
            case "F1": _ = try await page(guide, "document.dispatchEvent(new KeyboardEvent('keydown',{key:'F1',bubbles:true,cancelable:true}))")
            case "Help button": try await press(guide, "#helpBtn")
            default: v.currentMethodHelp()
            }
            try await wait("the chapter, by the " + entry) {
                guard v.helpPane.visible, v.helpPane.web.url?.path.hasSuffix("/regression_and_correlation/propensity_scores.htm") == true else { return false }
                return try await js(v.helpPane.web, "return document.readyState==='complete'&&document.querySelector('h1')?.innerText.trim()===\(quoted(caption))") as? Bool == true
            }
            v.helpPane.hide()
            try await wait("Help closed") { !v.helpPane.visible }
        }
        try check(v.activePropensity === guide, "F1, the Help button and the Help menu open the chapter of this analysis, and the guide stays in front when Help closes")

        // What the reader gives the page: the values as they are, every row in its place.
        let held = try await read(blank, sheetName)
        let numbers = held.columns["B"]?.last as? Double == 22.5 && held.columns["C"]?[2] as? String == "*"
        let words = held.columns["A"]?.first as? String == "control" && held.columns["E"]?[2] as? String == "TRUE" && held.columns["E"]?.first as? String == "FALSE"
        try check(held.names.map(\.0) == ["A", "B", "C", "E"] && held.columns["A"]?.count == 12 && numbers && words,
                  "numbers, text, an asterisk and logical values arrive as they are, row by row")

        // A selection made with Command held from the first click keeps the cursor's cell as its first area: that cell is not a
        // choice of its column. A single cell added later is a choice.
        func selected(_ first: String, _ then: String, _ expected: String, _ label: String) async throws {
            try await front(v, blank)
            try await grid(blank, "selectCells(\(first))")
            try await grid(blank, "selectCells(\(then))")
            try await front(v, guide.document)
            try await press(guide, "[data-role='baseline']")
            try await press(guide, "#useSelection")
            try await until(guide, "role('baseline')===" + quoted(expected), label)
            _ = try await page(guide, "for(let i=0;i<40&&q('[data-remove]');i++)q('[data-remove]').click()")
            try await until(guide, emptyRoles, "the chosen columns are removed again")
            try check(true, label)
        }
        let cursor = "{x:0,y:0,width:1,height:1}", block = "x:1,y:2,width:2,height:2", b2 = "{x:1,y:1,width:1,height:1}"
        try await selected(cursor, "{\(block),stack:[\(cursor)]}", "B,C", "the cell where the cursor stood before columns were added with Command held is not taken as a column")
        try await selected("{\(block)}", "{x:4,y:1,width:1,height:1,stack:[{\(block)}]}", "B,C,E", "a single cell added afterwards with Command held is a choice of its column")
        try await selected(b2, "{x:4,y:1,width:1,height:1,stack:[\(b2)]}", "B,E", "single cells chosen with Command held are each a choice of their column")

        // One tab for each worksheet, and the closing order.
        try await front(v, blank)
        let again = try await open(v, guides: 1)
        try check(again === guide, "the command chosen again from the same worksheet returns to its tab")
        try await front(v, blank)
        try await front(v, guide.document)
        v.closeTab()
        try await wait("the guide closed") { v.propensityGuides.isEmpty && !v.documents.contains { $0.isPropensity } }
        try check(v.active === blank && blank.gridPageReady, "Close ends the analysis at once and the worksheet comes back")

        guide = try await open(v, guides: 1)
        try await press(guide, "#close")
        try await wait("the page's own Close") { v.propensityGuides.isEmpty && v.active === blank }
        try check(true, "Close in the page ends the analysis")
        try await suggestions(v, blank, sheetName)
        try closestPages(v)
        try await refusals(v, blank, sheetName)

        // With a report in front there is no worksheet to analyse: the command says so and opens nothing.
        v.newReport()
        try await wait("a report in front") { v.active?.kind == "report" }
        guard let report = v.active else { throw failure("No report") }
        try command(v)
        let said = try await answer(v)
        try check(said.contains("Please open or select a data workbook first.") && v.propensityGuides.isEmpty && v.active === report,
                  "with a report in front the command asks for a data workbook, and the report stays in front")
        v.remove(report)
        v.remove(blank)
    }

    /// What the reader refuses, each with what to do, and a guide whose worksheet changes under it.
    static func refusals(_ v: Viewer, _ doc: Document, _ name: String) async throws {
        try await front(v, doc)
        let guide = try await open(v, guides: 1)
        try await until(guide, "q('#pool')", "the variables")
        try await press(guide, "[data-role='exposure']")
        try await column(guide, "A")
        try await until(guide, "role('exposure')==='A'", "a treatment")
        try await front(v, doc)
        try await type(doc, [(1, 2, "13.5")])
        try await front(v, guide.document)
        try await until(guide, "q('#reload') && document.body.innerText.includes('The worksheet has changed. Reload the data and review your design again.')",
                        "an edit is noticed when the guide comes back to the front")
        try await press(guide, "#reload")
        try await until(guide, "q('#pool') && !q('#reload')", "Reload worksheet")
        try check(try await holds(guide, "role('exposure')==='A'"), "after an edit the guide asks for a reload, and the variables that are still there keep their roles")

        // The page's process ends: the tab says what to do, and can still be closed.
        guide.webViewWebContentProcessDidTerminate(guide.document.web)
        try check(!guide.canPrint && v.active === guide.document, "a page that stopped cannot be printed")
        v.closeTab()
        try await wait("the stopped guide closed") { v.propensityGuides.isEmpty }
        try check(v.active === doc, "the tab of a page that stopped can still be closed")

        // Closing the workbook ends its guides: an analysis cannot outlive its data.
        let other = v.newWorksheetForTests()
        try await wait("another worksheet") { other.gridPageReady && other.pendingWorkbook == nil && v.active === other }
        try await type(other, [(0, 0, "Visit"), (1, 0, "Weight"), (0, 1, "1"), (1, 1, "70.5")])
        let first = try await open(v, guides: 1)
        try await front(v, doc)
        let second = try await open(v, guides: 2)
        let otherSheet = try await js(other.web, "return statsDirectGrid.propensitySource().sheet") as? String ?? ""
        try check(first.document.title == caption && second.document.title == caption + " · " + PropensityGuide.book(doc) + " / " + name && second !== first,
                  "another workbook gets a guide of its own, named after the workbook and the worksheet")
        try await until(first, "q('[data-column=A]') && q('[data-column=B]') && !q('[data-column=C]') && q('#source').innerText.includes(\(quoted(otherSheet)))",
                        "each guide keeps to its own worksheet")
        other.gridDirty = false
        v.remove(other)
        try await wait("the guide of the closed workbook gone") { v.propensityGuides.count == 1 && v.propensityGuides.first === second }
        try check(!v.documents.contains { $0 === first.document } && v.documents.contains { $0 === second.document },
                  "closing a workbook closes the guides of its worksheets and no other")
        v.closeDocument(second.document)
        try await wait("no guide") { v.propensityGuides.isEmpty }
    }
}

extension Viewer {
    func strip(_ caption: String) -> Bool {
        let groups = documentTabs.arrangedSubviews.compactMap { $0 as? NSStackView }
        return groups.contains { ($0.arrangedSubviews.first as? NSButton)?.title == caption }
    }
    func newWorksheetForTests() -> Document { newWorksheet(); return documents[documents.count - 1] }
}
