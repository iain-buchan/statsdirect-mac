import AppKit
import WebKit

extension PropensityChecks {
    /// Analyse and AI Assist name the guide, and only the user opens it (Windows 5.4.18, tests/Propensity/GuideChecks.cs and
    /// TabChecks.cs, tests/Learning/WorksheetAnalysis.cs). `grid` is a worksheet in front with data and no guide open.
    static func suggestions(_ v: Viewer, _ grid: Document, _ sheet: String) async throws {
        // Typing in the Analyse search.
        _ = try await js(grid.web, "statsDirectGrid.showWorksheetCommands()")
        try await wait("the Analyse chooser") { try await js(grid.web, "return !!document.getElementById('worksheet-analysis-search')") as? Bool == true }
        for typed in ["propensity", "Propensity Scores", "propensity regression"] {
            _ = try await js(grid.web, """
                const field=document.getElementById('worksheet-analysis-search');
                Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(field,\(quoted(typed)));
                field.dispatchEvent(new Event('input',{bubbles:true}));
                """)
            let first = "return [...document.querySelectorAll('#worksheet-analysis-results [data-worksheet-command]')].find(e=>e.getClientRects().length)?.dataset.worksheetCommand||''"
            try await wait("Analyse finds the guide first for " + typed) { try await js(grid.web, first) as? String == PropensityGuide.command }
        }
        _ = try await js(grid.web, "document.getElementById('worksheet-analysis-search').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true,cancelable:true}))")
        try check(v.propensityGuides.isEmpty, "Analyse finds the guide first for propensity, Propensity Scores and propensity regression, and opens nothing while the user types")

        // The method list that every assistant is given, and a reply that suggests the guide.
        let menu = "Analysis › Regression and Correlation:"
        let lines = WorksheetAIPane.methodsByMenu(v.worksheetAIMethods).components(separatedBy: "\n").filter { $0.hasPrefix(menu) }
        try check(lines.count == 1 && lines.first?.hasSuffix("; " + caption + " [" + PropensityGuide.command + "]") == true,
                  "the method list that the assistants are given names it under its menu")
        try check(!v.worksheetAIMethods.contains { $0.title.hasPrefix("Graphical") }, "Graphical models stays off that list")
        let reply = WorksheetAIMarkers.read("Use this.\n[[method:\(PropensityGuide.command)]]\nThen check the balance.")
        try check(reply.ids == [PropensityGuide.command] && !reply.text.contains("[["), "a reply's suggestion of the guide is read, and its mark is not shown")

        // A suggestion opens nothing by itself, says what Continue does, and needs no particular selection.
        let documents = v.documents.count
        _ = try await js(grid.web, "statsDirectGrid.clearSelection?.()")
        var offer = try await v.prepareWorksheetAIAnalysis(PropensityGuide.command, for: grid)
        try check(offer.isGuide && offer.methodTitle == caption && offer.menuPath == "Analysis › Regression and Correlation › " + caption
                  && offer.reportTitle == nil && offer.effect == "Opens a guide in a tab of its own. You choose the variables there, whatever is selected now.",
                  "the confirmation says that it opens a guide in a tab of its own, and names no report")
        try await Task.sleep(nanoseconds: 300_000_000)
        try check(v.active === grid && v.documents.count == documents && v.propensityGuides.isEmpty, "a suggestion of the guide opens nothing by itself")
        do {
            try await v.continueWorksheetAIAnalysis(offer, for: grid) { false }
            throw failure("Continue was taken after Cancel")
        } catch is ConversationRScript.Failure { try check(v.propensityGuides.isEmpty, "a suggestion that was cancelled opens nothing") }
        offer = try await v.prepareWorksheetAIAnalysis(PropensityGuide.command, for: grid)
        try await v.continueWorksheetAIAnalysis(offer, for: grid) { true }
        guard let guide = v.activePropensity else { throw failure("Continue did not open the guide") }
        try check(v.propensityGuides.count == 1 && guide.workbook === grid && guide.sheet == sheet, "Continue to analysis opens the guide of the worksheet, as the menu does")
        try await until(guide, "q('#pool') && " + emptyRoles, "the suggested guide starts with no variable chosen, as its confirmation says")
        do {
            try await v.continueWorksheetAIAnalysis(offer, for: grid) { true }
            throw failure("Continue was taken twice")
        } catch is ConversationRScript.Failure { try check(v.propensityGuides.count == 1, "one suggestion opens the guide once") }
        try check(WorksheetAIPane.guideOpenedReply(caption) == "The " + caption + " guide is open in a tab of its own. Choose its variables there. Come back to this worksheet to ask for help with it.",
                  "the conversation then says where the guide is")
        v.closeTab()
        try await wait("the suggested guide closed") { v.propensityGuides.isEmpty && v.active === grid }
    }

    /// The Help page that the conversation names when Gemini asked for a tool with nothing shared (Windows 5.4.19,
    /// tests/Learning/GeminiPaneChecks.cs): found on this Mac, from the packaged Help.
    static func closestPages(_ v: Viewer) throws {
        func page(_ question: String, nothingShared: Bool = true, message: String = GeminiText.toolBlocked, help: URL? = nil) -> String {
            GeminiText.helpLink(message, nothingShared: nothingShared, question: question, help: help ?? v.helpFolder)
        }
        let may = "\n\nThis StatsDirect Help page may answer your question: ["
        let own = page("How do I run a propensity score analysis in StatsDirect?")
        try check(own == may + caption + "](https://www.statsdirect.com/help/regression_and_correlation/propensity_scores.htm)",
                  "a how-to question about propensity scores names this chapter of the Help, with its link")
        try check(page("How do I draw a causal diagram?").hasPrefix(may + "Graphical Model Designer (Causal Diagrams)](")
                  && page("How do I do a paired t test?").hasPrefix(may + "Paired Student t Test](")
                  && page("How do I calculate a median?").hasPrefix(may + "Central Tendency (Mean, Median, Mode)]("),
                  "other how-to questions name their closest page")
        let none = ["What is the mean of my data?", "Can you see my data?", "Which test should I use for my two columns?", "Analyse this", "", "   "]
        try check(none.allSatisfy { page($0).isEmpty }, "no page is named for a question about the user's own data")
        // Windows 5.4.19: the usual names of weighting, matching and causal diagrams, which are not in the chapters' titles.
        let weighting = ["How do I do inverse probability weighting?", "How do I fit inverse-probability weighted regression?", "How do I use IPTW?",
                         "How do I check covariate balance?", "How can I check balance with an SMD?", "How do I balance covariates after matching?",
                         "How do I use standardised mean differences in matching?", "How do I choose a caliper?",
                         "Check balance after weighting", "How do I check the balance of the weighted groups?"]
        let diagrams = ["How do I draw a DAG?", "How do I draw a directed acyclic graph?"], diagram = page("How do I draw a causal diagram?")
        try check(weighting.allSatisfy { page($0) == own } && diagrams.allSatisfy { page($0) == diagram },
                  "questions with the usual names of weighting, matching and causal diagrams name their chapter")
        let others = ["How do I use an SMD?", "How do I use an SMD for meta-analysis?", "How do I use inverse variance weighting for SMD in a meta-analysis?",
                      "How do I use IPW for missing data?", "IPW for censoring", "Inverse probability weighting for nonresponse",
                      "IPW for non-response", "IPW for attrition", "IPW for drop-out", "IPW for loss to follow-up"]
        try check(others.allSatisfy { page($0) != own },
                  "an SMD alone, a meta-analysis and weighting for missing data, censoring or people who left do not name propensity scores")
        let any = ["Check my data", "How do I check weights?", "Check balance"]
        try check(page("How do I check scale?").contains("Check Scale") && any.allSatisfy { !page($0).contains("Check Scale") },
                  "to check data, weights or balance does not name the page Check Scale, which a question about a scale names")
        try check((weighting + diagrams).allSatisfy { page($0, nothingShared: false).isEmpty && page($0, message: GeminiText.timedOut).isEmpty },
                  "the usual names give no page for a shared document or another failure")
        let median = "How do I calculate a median?"
        try check(page(median, nothingShared: false).isEmpty && page(median, message: GeminiText.timedOut).isEmpty
                  && page(median, help: v.helpFolder.appendingPathComponent("no-help-here")).isEmpty,
                  "no page is named for a shared document, another failure or a missing Help")
    }

    /// The columns of a record give the same values from a workbook that is open and from its file: numbers, dates, durations,
    /// TRUE and FALSE, text and blank cells, in both of Excel's date systems.
    static func readers(_ v: Viewer) async throws {
        guard let folder = Bundle.main.resourceURL?.appendingPathComponent("PropensityFixtures", isDirectory: true) else { throw failure("No fixtures") }
        for name in ["dates-1900.xlsx", "dates-1904.xlsx", "dates-1900.xls", "dates-1904.xls", "dates-1900.xlsb", "dates-1904.xlsb"] {
            let file = folder.appendingPathComponent(name)
            let pointers = (1...2).map { column in
                RunRecordR.Pointer(title: column == 1 ? "Value" : "Row", column: column, rows: 1...20, hasTitle: true, sheet: nil)
            }
            let frame = RunRecordR.Frame(name: "study", file: name, path: file.path, sheet: "Data", columns: pointers, mode: PropensityRecordReader.mode)
            let closed = EngineWorkbookReader(path: file.path, snapshotDirectory: SnapshotStore.shared.directory) { request in
                try await withCheckedThrowingContinuation { (reply: CheckedContinuation<[String: Any], Error>) in v.workbookRequest(request) { reply.resume(with: $0) } }
            }
            try await closed.open()
            let saved = try await closed.readPropensity(frame)
            var ordinary = frame
            ordinary.mode = "NumericReplaceMissing"
            let recorded = try await closed.read(ordinary)
            _ = await closed.close()
            let before = v.documents.count
            v.openExcelURL(file)
            try await wait("\(name) open") { v.documents.count == before + 1 && v.active?.kind == "grid" && v.active?.gridPageReady == true && v.active?.pendingWorkbook == nil }
            guard let grid = v.active else { throw failure("No workbook") }
            try await wait("\(name) read") { (try? await js(grid.web, "return statsDirectGrid.propensitySource().sheet") as? String) == "Data" }
            let shown = try await PropensityRecordReader.read(frame, fromGrid: grid)
            func text(_ columns: [[String: Any]]) throws -> [String] {
                try columns.flatMap { column -> [String] in
                    let values = column["values"] as? [Any] ?? []
                    return try [column["heading"] as? String ?? "?"] + values.map { value in
                        if value is NSNull { return "blank" }
                        if let number = value as? NSNumber { return "number " + Snapshot.jsNumber(number.doubleValue) }
                        return "text " + (try string(value))
                    }
                }
            }
            let left = try text(saved), right = try text(shown)
            for (a, b) in zip(left, right) where a != b { print("\(name): the file gives \(a) and the open workbook \(b)") }
            try check(left == right && left.count == 40 && left.contains { $0.hasPrefix("number 4") } && left.contains("blank"),
                      "\(name): the rows of a record are the same values from the open workbook and from its file")
            let live = try await RunRecordR.read(ordinary, fromGrid: grid)
            let system1904 = name.contains("1904")
            for column in [recorded[0], live[0]] {
                guard let serials = column["serials"] as? [Any], serials.count == 19 else { throw failure("Missing time serials in \(name)") }
                func days(_ row: Int) -> Double? { (serials[row - 1] as? NSNumber)?.doubleValue }
                try check((column["date1904"] as? Bool == true) == system1904 &&
                          days(3) == 45000.123456 && days(18) == 45000.1234560002 &&
                          days(7) == 0.25 && days(19) == 0.2500000002,
                          "\(name): ordinary run records retain the date system and times that differ by less than a millisecond")
            }
            try check(left[3] != left[18] && left[7] != left[19],
                      "\(name): the propensity record keeps the close date and duration pairs distinct")
            v.remove(grid)
        }
    }
    private static func string(_ value: Any) throws -> String {
        guard let value = value as? String else { throw failure("A value of another kind") }
        return value
    }
}
