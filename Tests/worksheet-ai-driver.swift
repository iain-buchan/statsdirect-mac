import Cocoa
import WebKit

@main struct WorksheetAIChecks {
    @MainActor static func check(_ condition: Bool, _ message: String) throws {
        guard condition else { throw ChatGPTTutor.Failure(message: message) }
        print("PASS: " + message)
        fflush(stdout)
    }

    /// What a card and its offer show that must never reach the provider (the mock's CARD_WORDS, the same list). The mock checks every
    /// question's prompt for them, cardsStayLocal the whole request log and the preflight the log of its cases. They are the card's own
    /// fixed texts that occur nowhere else ("Suggested · ", recommendation headings, the pairing question, "Change sample choice"), and markers of every line that carries what was read or computed from the selected cells, or chosen on the
    /// card: each line of the check (the count with Shapiro–Wilk, the shape and skewness lines above 100 pairs, each sample's count),
    /// each of the 15 recommendation texts Windows' SuggestPairedBranch gives (from its nine returns), the four conflict texts, the six advice texts, the refusals
    /// that describe the cells (a cell that is not numeric, a difference too large to check, Excel errors, stale formula results)
    /// and the offer's label (its "Menu: " line, with the method, sheet, selection and report). requireMarked holds every card and card
    /// offer the suite draws to this list. None of them occurs in what legitimately reaches a request: the instructions, the Help page
    /// sent as reference (raw or as text), the tool descriptions, the method catalogue, or the mock's replies and tool results
    /// ("complete pairs" does, so it is no marker).
    static let cardWords = ["Suggested · ", "Suggested branch", "Review the differences", "Change sample choice",
                            "Both columns hold", "Yes, independent groups", "No, they are paired", "First say whether the two columns",
                            "Local check found", "Shapiro–Wilk W =", "Shape check ·", "Excess kurtosis", "Column 1: n =", "Column 2: n =",
                            "Too few complete pairs", "All the differences are the same",
                            "The shape checks found no substantial departure", "The shape checks flagged", "The box-plot check flagged",
                            "The skewness check flagged", "The normality check could not assess", "evidence against a normal distribution",
                            "Evidence against a normal distribution",
                            "The local check found",
                            "The large-sample branch recommends", "This branch assumes", "The signed-rank test concerns",
                            "The Help routes large", "The unpaired t test compares means", "compares relative ordering",
                            "is not numeric", "too large to check", "The selection contains Excel errors", "before analysing formula cells",
                            "for viewing only (≈)", "is on hold, because its result", "shows the error", "holds the error",
                            "This card compares two",
                            "Menu: "]

    /// The lines a card or a card's offer may show without a card word: the questions, the prompts for a size or a distribution not
    /// yet known, the titles of the choices, and the refusals that name only the selection's shape or a request that could not be
    /// read. None of them says anything read or computed from the cells, or chosen on the card.
    static let plainCardLines: Set<String> = [
        "Were these measurements taken from the same people or units?", "Same people or units", "Separate groups",
        "How many complete pairs are there?", "How many observations are there in each group?",
        "Select one:", "Look at plots of the data before you choose.", "Also look at plots of the data.",
        "Plot paired differences", "Hide paired differences",
        "Check selected pairs", "Check two sample columns", "Change design",
        "Large sample (n > 100)", "Small to medium sample from a normal distribution",
        "Small to medium sample from a non-normal distribution", "Non-normal differences", "Non-normal distributions within groups",
        "Select two visible columns of matched measurements, over the same rows.",
        "Select the two visible sample columns, over the same rows.",
        "The worksheet could not be read. Try again.", "The measurements to check are not in a recognised form.", "Set design to paired or independent."]
    /// Windows 5.4.11's caution for a card's two columns (frmSpreadsheetGear.MeasurementDiagnostics.cs ColumnProfile and
    /// SelectedMeasurementLayoutCaution), worked out here from the cells as the fixtures write them, apart from the page: no
    /// numbers beside three or more (group labels), two to four repeated whole numbers beside measurements (group codes), or
    /// six or more whole numbers in order beside a column that is not (row numbers or identifiers). Nil when nothing stands out.
    static func layoutCaution(_ first: [Double?], _ second: [Double?]) -> String? {
        struct Profile {
            var count = 0, whole = true, inOrder = true, start = 0.0, last = 0.0, distinct: [Double] = []
            init(_ values: [Double?]) {
                for case let value? in values {
                    if count == 0 { start = value } else if value != last + 1 { inOrder = false }
                    last = value
                    count += 1
                    if value != value.rounded(.down) { whole = false }
                    if distinct.count < 7, !distinct.contains(value) { distinct.append(value) }
                }
            }
            var looksMeasured: Bool { count > 0 && (!whole || distinct.count >= 7) }
        }
        func text(_ value: Double) -> String { String(format: "%.0f", value) }
        let split = " This card compares two columns of measurements. To make a column for each group, use Split Combined Groups, under Organizing on the Data menu. Or type your question below."
        func caution(_ column: Profile, _ position: Int, _ other: Profile) -> String? {
            if column.count == 0 {
                return other.count >= 3 ? "Column \(position) holds no numbers, so it may hold group labels and not measurements." + split : nil
            }
            let codes = column.distinct.count
            if column.whole, (2...4).contains(codes), column.count >= 6, column.count >= 3 * codes, other.looksMeasured {
                let items = column.distinct.sorted().map(text)
                let list = items.dropLast().joined(separator: ", ") + " and " + items[items.count - 1]
                return "Column \(position) holds only the values \(list), so it may hold group codes and not measurements." + split
            }
            if column.whole, column.inOrder, column.count >= 6, !(other.whole && other.inOrder) {
                return "Column \(position) holds the whole numbers \(text(column.start)) to \(text(column.last)) in order, so it may hold row numbers or identifiers and not measurements."
                    + " This card compares two columns of measurements: select the two columns to compare."
            }
            return nil
        }
        let a = Profile(first), b = Profile(second)
        return caution(a, 1, b) ?? caution(b, 2, a)
    }

    /// The cards and the card offers requireMarked has held to cardWords.
    @MainActor static var markedCards = 0, markedOffers = 0

    /// Holds the card or the card's offer on screen to cardWords: every line it shows that is not one of plainCardLines must hold a
    /// card word, so that the checks of every request would catch it. The card's paragraphs and the offer's details count line by
    /// line, as the engine gives them separately (each line of the check, the recommendation under its heading, the advice); the
    /// offer's label is one text. Fails naming each line without one.
    @MainActor static func requireMarked(_ pane: WorksheetAIPane, _ what: String) throws {
        pane.view.window?.contentView?.layoutSubtreeIfNeeded()
        func tree(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(tree) }
        let shown: [NSView] = tree(pane.view).filter { !$0.isHiddenOrHasHiddenAncestor }
        func field(_ id: String) -> NSTextField? { shown.first(where: { $0.identifier?.rawValue == id }) as? NSTextField }
        var lines: [String] = [], label: [String] = []
        let box: NSView? = shown.first(where: { $0.identifier?.rawValue == "worksheet-ai-distribution" })
        if let box {
            // Each paragraph once, without a text field AppKit 15 draws a button's title with (paneTexts), and each button's title.
            lines += paneTexts(in: box).map(\.stringValue)
            lines += tree(box).compactMap { ($0 as? NSButton)?.title }
        }
        if let details = field("worksheet-ai-offer-details") {
            lines.append(details.stringValue)
            label = [field("worksheet-ai-confirmation")?.stringValue ?? ""]
        }
        let carried: [String] = lines.flatMap { $0.components(separatedBy: "\n") }.filter { !plainCardLines.contains($0) } + label
        let unmarked: [String] = carried.filter { line in !line.isEmpty && !cardWords.contains(where: line.contains) }
        guard unmarked.isEmpty else {
            throw ChatGPTTutor.Failure(message: what + " shows what was read, computed or chosen on this Mac with no card word to catch it in a request: "
                                       + unmarked.map(\.debugDescription).joined(separator: ", "))
        }
        if box != nil { markedCards += 1 }
        if !label.isEmpty { markedOffers += 1 }
    }

    @MainActor static func wait(_ message: String, until condition: () async -> Bool) async throws {
        for _ in 0..<300 {
            if await condition() { return }
            try await Task.sleep(for: .milliseconds(50))
        }
        throw ChatGPTTutor.Failure(message: message)
    }

    @MainActor static func main() {
        let app = NSApplication.shared
        app.setActivationPolicy(.regular)
        UserDefaults.standard.set(false, forKey: "automaticUpdateChecks")
        UserDefaults.standard.set(false, forKey: "DisableOnlineTutor")
        let viewer = Viewer()
        app.delegate = viewer
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) {
            Task { @MainActor in
                do { try await run(viewer) }
                catch { print("FAIL: " + error.localizedDescription); exit(1) }
                viewer.closeApproved = true
                app.terminate(nil)
            }
        }
        // Generous for a loaded build Mac: the distribution cards' cases more than doubled the run, and the preflight's 31 cases
        // through the worksheet UI add about a minute more.
        DispatchQueue.global().asyncAfter(deadline: .now() + 900) {
            print("FAIL: Worksheet AI test timed out"); exit(1)
        }
        app.run()
    }

    @MainActor static func run(_ viewer: Viewer) async throws {
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("worksheet-ai-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let storage = directory.appendingPathComponent("chatgpt-mock")
        let root = URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
        viewer.chatGPTTutor.shutdown()
        viewer.chatGPTTutor = ChatGPTTutor(executable: root.appendingPathComponent("Tests/mock-worksheet-ai-server.py"),
                                         storage: storage, resources: viewer.root.appendingPathComponent("Tutor"))
        viewer.chatGPTTutor.changed = { [weak viewer] in viewer?.worksheetAI?.updateControls() }
        defer { viewer.chatGPTTutor.shutdown() }
        viewer.window.setContentSize(NSSize(width: 1350, height: 850))

        let h = WorksheetAIHarness(viewer: viewer, directory: directory, storage: storage, root: root)
        try await h.startsWithSavedConnection()
        if CommandLine.arguments.contains("--inline-worksheet-only") {
            try await h.inlineWorksheetControls()
            return
        }
        if CommandLine.arguments.contains("--clarification-progress-only") {
            try await h.clarificationProgress()
            return
        }
        h.pane.setNativeActionFallback(true)
        let arguments = CommandLine.arguments
        if arguments.contains("--report-r-only") || arguments.contains("--public-sharing-only") {
            guard let previous = viewer.active else {
                throw ChatGPTTutor.Failure(message: "The startup worksheet is unavailable")
            }
            try Data("{}".utf8).write(to: storage.appendingPathComponent("workbooks.json"))
            try await h.toolbar(previous, "worksheetAI")
            try await h.wait("AI Assist did not reopen for the report check") {
                h.pane.visible && h.pane.workbookID == previous.id
            }
            if arguments.contains("--public-sharing-only") {
                let example = try await h.openSharedExample()
                try await h.checkPublicExampleSharing(example)
                let edited = try await h.openSharedExample()
                try await h.grid(edited, "statsDirectGrid.setCellText({col:0,row:1,text:'723'})")
                try await h.wait("The edited example did not return to an unshared state") {
                    !edited.isDistributedExample && h.pane.share.state == .off && h.pane.confirm.state == .off
                        && h.pane.sharingButton.title == "Workbook not shared" && !h.shown("worksheet-ai-sharing-warning")
                        && h.label("worksheet-ai-notice") == WorksheetAIPane.exampleChangedNotice
                }
                try check(true, "editing the example withdraws approval and shows the unshared scope")
            } else {
                try await h.reportResults(previous, pairedROnly: true)
            }
            return
        }
        let (first, second) = try await h.sharedReads()
        try await h.methodPicker(first, second)
        let report = try await h.followsWorkbooks(first, second)
        try await h.closeAndQuestionOnly(first, second)
        try await h.methodMarkers()
        try await h.selectionAndOverview(first)
        try await h.clarificationCard(first)
        try await h.agreementHelp(first)
        try await h.reportResults(first)
        try await h.bayesianReportLevel(first)
        try await h.stoppedAndRefusedReads(first)
        try await h.headingsAndHeldReads(first)
        try await h.emptyWorkbooks(first)
        let cards = try await h.cardWorkbook()
        try await h.designAndStaleClicks(cards)
        try await h.largePairsAndNarrowDock(cards)
        try await h.shapeChecks(cards)
        try await h.headerRowSetting(cards)
        try await h.unreadableSelections(cards)
        try await h.independentCards(cards)
        try await h.stagedCards(cards)
        try await h.cardsInReplies(cards)
        try await h.cardsStayLocal(first, cards)
        try await h.offersHeldToTheCard(cards)
        try await h.keyboardCards(cards)
        try await h.narrowCards(cards)
        try await h.severalColumns(cards)
        try await h.shortPane(cards)
        try await h.designAndActivation(cards, report)
        try await h.heldPage(cards)
        try await h.cardNeedsWorkbookInFront(cards, report)
        try await h.exampleSharing(returningTo: viewer.active!)
        let (qz, pefr) = try await h.questionOnlyCards()

        // Codex's preflight of the distribution cards through the worksheet UI, with Continue to the report its offer names. It is a
        // function of its own: inside this one, already long, it made the compiler take more than ten minutes.
        try await preflight(viewer, h.pane, storage: storage, root: root, report: report)

        try await h.policyAndCleanup(first, cards, qz, report, pefrToken: pefr.token)
        try check(markedCards > 0 && markedOffers > 0, "on each of the \(markedCards) cards and \(markedOffers) card offers drawn, every line that carries "
                  + "what was read, computed or chosen on this Mac holds a card word")
    }

    // Codex's preflight of the distribution cards (Tests/Fixtures/distribution: base R 4.6.1, 26 paired and 5 independent cases)
    // through the worksheet UI. Every case sits in its own pair of columns of one real worksheet, under headings in row 1 with
    // "First row has column names" ticked (D1); the page's own hooks select each pair, as whole columns or as a rectangle from the
    // headings down, and the card reads it as the pane reads any selection. The pane keeps only the card's text, so the numbers are
    // held to R, at the preflight's tolerance (2e-10 relative, absolute below 1), through the engine's reply to the pane's own request
    // for that same reading, which must be exactly the check the pane drew. The card's text is held to Windows' with W and P as R's
    // values give them; every branch is refused with Windows' feedback or offers its method with Windows' advice, and Change sample
    // choice returns to the same card. Continue then routes a result to the report its offer names: an open one, or a new one.
    @MainActor static func preflight(_ viewer: Viewer, _ pane: WorksheetAIPane, storage: URL, root: URL, report: Document) async throws {
        // The driver's helpers, as run defines them for the rest of this suite.
        func control<T: NSView>(_ id: String, in view: NSView) -> T? {
            if view.identifier?.rawValue == id, let match = view as? T { return match }
            for child in view.subviews {
                if let match: T = control(id, in: child) { return match }
            }
            return nil
        }
        func views<T: NSView>(_ type: T.Type, in view: NSView) -> [T] {
            ((view as? T).map { [$0] } ?? []) + view.subviews.flatMap { views(type, in: $0) }
        }
        func label(_ id: String) -> String {
            viewer.window.contentView?.layoutSubtreeIfNeeded()
            return (control(id, in: pane.view) as NSTextField?)?.stringValue ?? ""
        }
        func grid(_ doc: Document, _ script: String) async throws {
            _ = try await doc.web.callAsyncJavaScript(script + "; return true;", arguments: [:], in: nil, contentWorld: .page)
        }
        func text(_ pane: WorksheetAIPane) async -> String {
            (try? await pane.transcript.web.evaluateJavaScript("document.body.innerText")) as? String ?? ""
        }
        func requestLines() -> [String] {
            ((try? String(contentsOf: storage.appendingPathComponent("requests.jsonl"), encoding: .utf8)) ?? "")
                .split(separator: "\n").map(String.init)
        }
        // Windows WorksheetAnalysisDataTraffic: the questions and tool results that reached the provider.
        func dataTraffic() -> [String] {
            requestLines().filter { line in
                guard let request = (try? JSONSerialization.jsonObject(with: Data(line.utf8))) as? [String: Any] else { return false }
                return request["method"] as? String == "turn/start" || request["result"] != nil
            }
        }
        // The shown card as Windows' WorksheetActionSnapshot gives it: its kind, its buttons' token, its paragraphs and its choices
        // with their titles.
        struct Card {
            let kind: String, token: String, lines: [String], choices: [String], titles: [String]
            var text: String { (lines + titles).joined(separator: "\n") }
        }
        func card() -> Card? {
            viewer.window.contentView?.layoutSubtreeIfNeeded()
            guard let box: NSView = control("worksheet-ai-distribution", in: pane.view), !box.isHiddenOrHasHiddenAncestor,
                  let kind = pane.distribution?.card.kind.rawValue else { return nil }
            let buttons = views(WorksheetAIChoiceButton.self, in: box)
            return Card(kind: kind, token: buttons.first?.token ?? "", lines: paneTexts(in: box).map(\.stringValue),
                        choices: buttons.map(\.choice), titles: buttons.map(\.title))
        }
        func feedback(_ text: String, _ message: String) async throws {
            try await wait(message + ": " + label("worksheet-ai-distribution-feedback").debugDescription) {
                label("worksheet-ai-distribution-feedback") == text
            }
            try requireMarked(pane, "The card with its feedback (\(pane.selectionLabel.stringValue))")
        }
        let previous = viewer.active, requestsBefore = requestLines().count
        let fixtureFolder = root.appendingPathComponent("Tests/Fixtures/distribution")
        func fixtureTable(_ name: String) throws -> [[String: String]] {
            let lines = try String(contentsOf: fixtureFolder.appendingPathComponent(name), encoding: .utf8).split(separator: "\n").map(String.init)
            guard let header = lines.first?.components(separatedBy: "\t") else { throw ChatGPTTutor.Failure(message: name + " is empty") }
            return lines.dropFirst().map { line in
                let fields = line.components(separatedBy: "\t")
                var row: [String: String] = [:]
                for (index, column) in header.enumerated() { row[column] = index < fields.count ? fields[index] : "" }
                return row
            }
        }
        struct Fixture {
            let paired: Bool, name: String, index: Int
            let rows: [(first: String, second: String)]
        }
        // The cases in the oracle's order, each with its cells as the oracle wrote them ("" for a missing value).
        var fixtures: [Fixture] = []
        for (file, paired) in [("paired-input.tsv", true), ("independent-input.tsv", false)] {
            var order: [String] = [], cells: [String: [(first: String, second: String)]] = [:]
            for row in try fixtureTable(file) {
                let name = row["case"] ?? ""
                if cells[name] == nil { order.append(name); cells[name] = [] }
                guard Int(row["row"] ?? "") == cells[name]!.count + 1 else { throw ChatGPTTutor.Failure(message: file + " lists the rows of " + name + " out of order") }
                cells[name]!.append((row["first"] ?? "", row["second"] ?? ""))
            }
            for name in order { fixtures.append(Fixture(paired: paired, name: name, index: fixtures.count, rows: cells[name]!)) }
        }
        var expected: [String: [String: String]] = [:]
        for file in ["paired-expected.tsv", "independent-expected.tsv"] { for row in try fixtureTable(file) { expected[row["case"] ?? ""] = row } }
        try check(fixtures.filter(\.paired).count == 26 && fixtures.filter { !$0.paired }.count == 5 && Set(fixtures.map(\.name)) == Set(expected.keys),
                  "the preflight's 26 paired and 5 independent cases each have R's expected values")

        func letters(_ index: Int) -> String {
            var column = index + 1, name = ""
            while column > 0 { column -= 1; name = String(Character(UnicodeScalar(UInt8(65 + column % 26)))) + name; column /= 26 }
            return name
        }
        var fixtureCells: [[String: Any]] = []
        func put(_ col: Int, _ heading: String, _ texts: [String]) {
            fixtureCells.append(["col": col, "row": 0, "text": heading, "kind": "text"])
            for (row, text) in texts.enumerated() where !text.isEmpty { fixtureCells.append(["col": col, "row": row + 1, "text": text, "kind": "number"]) }
        }
        // The oracle's overflow, 1e308 minus -1e308, in the pair after the cases.
        let overflow = Fixture(paired: true, name: "overflow", index: fixtures.count, rows: [("1e+308", "-1e+308")])
        for fixture in fixtures + [overflow] {
            put(2 * fixture.index, fixture.name + " first", fixture.rows.map { $0.first })
            put(2 * fixture.index + 1, fixture.name + " second", fixture.rows.map { $0.second })
        }
        let book = viewer.newDocument(kind: "grid", title: "Preflight fixtures", url: viewer.root.appendingPathComponent("Grid/index.html"))
        book.workbookName = "Preflight fixtures.xlsx"
        book.pendingWorkbook = ["name": "Preflight fixtures", "formulaCount": 0,
                                "sheets": [["name": "Preflight", "rows": 1100, "columns": 2 * overflow.index + 2, "headerRow": true, "cells": fixtureCells]]]
        try await wait("AI Assist did not follow the fixture workbook") {
            pane.workbookID == book.id && book.pendingWorkbook == nil && book.aiWorksheet?.hasData == true && book.aiWorksheet?.headerRow == true
        }
        pane.view.layoutSubtreeIfNeeded()
        if pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
        pane.share.performClick(nil)
        pane.confirm.performClick(nil)
        let headerOption = "document.querySelector('.worksheet-options input[type=checkbox]')"
        let ticked = try await book.web.evaluateJavaScript(headerOption + ".checked") as? Bool
        let stored = try await book.web.evaluateJavaScript("statsDirectGrid.excelData().sheets[0].cells.length") as? Int
        try check(ticked == true && stored == fixtureCells.count && pane.share.state == .on && pane.confirm.state == .on,
                  "the \(stored ?? 0) cells load into one worksheet, each case in its own pair of columns under its headings, with First row has column names ticked")

        // Windows' mapping and texts (StatsDirectUI/UI/Learning/ScriptAIPane.WorksheetAnalysis.cs Method, Advice, Conflict and
        // SuggestPairedBranch; Learning/conversation.mjs for the choices), and the five methods' titles and menu paths in Analyse.
        let branches = ["large", "normal", "non-normal"]
        let methodFor: [Bool: [String: String]] = [true: ["large": "TPaired", "normal": "TPaired", "non-normal": "Wilcoxon"],
                                                   false: ["large": "ZUnpaired", "normal": "TUnpaired", "non-normal": "MannWhitney"]]
        let adviceFor: [Bool: [String: String]] = [
            true: ["large": "The large-sample branch recommends the paired t test for the mean difference.",
                   "normal": "The paired t test addresses the mean difference. This branch assumes approximately normal differences.",
                   "non-normal": "The signed-rank test concerns a shift in location and assumes roughly symmetric differences. If the aim is specifically to estimate or test the mean difference, consider whether this answers your question."],
            false: ["large": "The Help routes large, well-behaved samples to the two-sample Z test for the difference in means.",
                    "normal": "The unpaired t test compares means. Consider the spread in each group before using an equal-variance result.",
                    "non-normal": "Mann–Whitney compares relative ordering between groups. Use that question to decide whether it fits your goal."]]
        let conflictFor: [Bool: [Bool: String]] = [   // by design (paired), then by size (more than 100)
            true: [true: "The local check found more than 100 complete pairs. Choose the large-sample route for the mean difference or the non-normal route for Wilcoxon signed ranks.",
                   false: "The local check found at most 100 complete pairs. Choose the branch for the distribution of the differences."],
            false: [true: "The local check found more than 100 observations in each sample. Review their distributions before choosing a method.",
                    false: "The local check found at most 100 observations in at least one sample. Choose the branch for the distributions within groups."]]
        func branchTitle(_ branch: String, paired: Bool, large: Bool) -> String {
            switch branch {
            case "large": return "Large sample (n > 100)"
            case "normal": return "Small to medium sample from a normal distribution"
            default:
                return large ? (paired ? "Non-normal differences" : "Non-normal distributions within groups")
                    : "Small to medium sample from a non-normal distribution"
            }
        }
        let methodTitles = ["TPaired": "Paired Student t test", "Wilcoxon": "Wilcoxon signed ranks test",
                            "ZUnpaired": "Unpaired two-sample z(normal distribution) test", "MannWhitney": "Mann-Whitney U (two-sample Wilcoxon) test",
                            "TUnpaired": "Unpaired Student t test"]
        let menuPaths = ["TPaired": "Analysis › Parametric › Paired t", "Wilcoxon": "Analysis › Nonparametric › Wilcoxon Signed Ranks",
                         "ZUnpaired": "Analysis › Parametric › Unpaired z", "MannWhitney": "Analysis › Nonparametric › Mann-Whitney",
                         "TUnpaired": "Analysis › Parametric › Unpaired t"]
        let tooLarge = "A paired difference is too large to check. Rescale the measurements and try again."
        func independentVerdict(_ first: Double?, _ second: Double?) -> [String] {
            let against = [first, second].map { $0.map { $0 < 0.05 } }
            switch (against[0], against[1]) {
            case (nil, nil): return []
            case (_, nil):
                return [(against[0] == true ? "Evidence" : "No evidence") + " against a normal distribution in column 1. No result for column 2."]
            case (nil, _):
                return [(against[1] == true ? "Evidence" : "No evidence") + " against a normal distribution in column 2. No result for column 1."]
            case (true?, true?): return ["Evidence against a normal distribution in both columns."]
            case (true?, false?): return ["Evidence against a normal distribution in column 1 only."]
            case (false?, true?): return ["Evidence against a normal distribution in column 2 only."]
            case (false?, false?): return ["No evidence against a normal distribution in either column."]
            }
        }
        // SuggestPairedBranch from the oracle's count, variation, warnings and P: the branch the card suggests and the reason it gives.
        func pairedReason(_ n: Int, varying: Bool, outlier: Bool, skew: Bool, heavy: Bool, p: Double?) -> (branch: String?, reason: String) {
            if n < 3 { return (nil, "Too few complete pairs to assess the distribution.") }
            if !varying { return (nil, "All the differences are the same, so there is no variation to test.") }
            if n > 100 {
                let signals = [("far-out differences", outlier), ("pronounced skew", skew), ("heavy tails", heavy)].filter { $0.1 }.map { $0.0 }
                if signals.isEmpty { return ("large", "The shape checks found no substantial departure from a normal distribution.") }
                return (nil, "The shape checks flagged " + signals.joined(separator: ", ") + "."
                        + (skew ? " Wilcoxon signed ranks assumes roughly symmetric differences." : ""))
            }
            if outlier { return (nil, "The box-plot check flagged an unusually distant difference.") }
            if skew { return (nil, "The skewness check flagged an uneven shape. Wilcoxon signed ranks assumes roughly symmetric differences.") }
            guard let p else { return (nil, "The normality check could not assess these differences.") }
            if p < 0.05 { return ("non-normal", "Evidence against a normal distribution of the differences.") }
            return ("normal", "No evidence against a normal distribution of the differences.")
        }
        // Every text of Windows' rule holds a card word, whether a case below draws it or not: each recommendation SuggestPairedBranch
        // can give (by count, variation, warnings and P), and each advice and conflict text.
        let fixedRuleTexts: [String] = adviceFor.values.flatMap { $0.values } + conflictFor.values.flatMap { $0.values }
        var ruleTexts: Set<String> = Set(fixedRuleTexts)
        for n in [2, 50, 101] {
            for varying in [false, true] {
                for warnings in 0..<8 {
                    for p in [nil, 0.01, 0.5] as [Double?] {
                        ruleTexts.insert(pairedReason(n, varying: varying, outlier: warnings & 1 != 0, skew: warnings & 2 != 0, heavy: warnings & 4 != 0, p: p).reason)
                    }
                }
            }
        }
        let unmarkedRule: [String] = ruleTexts.filter { text in !cardWords.contains(where: text.contains) }.sorted()
        try check(unmarkedRule.isEmpty, "each of the \(ruleTexts.count) recommendation, advice and conflict texts of Windows' rule holds a card word"
                  + (unmarkedRule.isEmpty ? "" : ": not " + unmarkedRule.map(\.debugDescription).joined(separator: ", ")))
        // The preflight's comparison: both unavailable, or within 2e-10 of R's value relative to it (absolute below 1).
        func agrees(_ actual: Double?, _ wanted: Double?) -> Bool {
            guard let actual, let wanted else { return actual == nil && wanted == nil }
            return abs(actual - wanted) <= 2e-10 * max(1, abs(wanted))
        }
        func decimal(_ text: String?) -> Double? { text.flatMap { $0.isEmpty ? nil : Double($0) } }
        // .NET's G4 and G3 for these values are C's %G, as the engine's own test renders them.
        func g4(_ x: Double) -> String { String(format: "%.4G", x) }
        func g3(_ x: Double) -> String { String(format: "%.3G", x) }
        func normality(_ w: Double?, _ p: Double?) -> String {
            guard let w, let p else { return "" }
            return ". Shapiro–Wilk W = \(g4(w)), P = \(g4(p))."
        }

        struct Selected { let caption: String, offer: String, columns: [Int] }
        // Even cases as whole columns (selectColumns), odd ones as a rectangle from the headings to the case's last row (selectCells).
        func selectPair(_ fixture: Fixture) async throws -> Selected {
            let left = 2 * fixture.index, a = letters(left), b = letters(left + 1), bottom = fixture.rows.count + 1, whole = fixture.index % 2 == 0
            let caption = whole ? "Selection: Preflight!\(a):\(b)" : "Selection: Preflight!\(a)1:\(b)\(bottom)"
            try await grid(book, "statsDirectGrid." + (whole ? "selectColumns([[\(left),\(left + 2)]])" : "selectCells({x:\(left),y:0,width:2,height:\(bottom)})"))
            try await wait("The selection label did not show " + caption + " for " + fixture.name) { pane.selectionLabel.stringValue == caption }
            return Selected(caption: caption, offer: whole ? "Columns \(a):\(b)" : "\(a)1:\(b)\(bottom)", columns: [left, left + 1])
        }
        // The card drawn for the live selection: of this kind, read, with the live token and the fingerprint of its reading, and
        // each of its lines that carries data marked (requireMarked).
        func cardFor(_ kind: String, _ what: String) async throws -> Card {
            let live = (try? await book.web.evaluateJavaScript("window.statsDirectGrid.aiSelectionFingerprint()")) as? String
            for _ in 0..<300 {
                if let drawn = card(), drawn.kind == kind, drawn.token == pane.guidanceToken, live != nil, pane.guidanceFingerprint == live,
                   pane.distribution?.card.check != nil {
                    try requireMarked(pane, "The \(kind) card (\(pane.selectionLabel.stringValue))")
                    return drawn
                }
                try await Task.sleep(for: .milliseconds(50))
            }
            throw ChatGPTTutor.Failure(message: what + ": " + (card()?.text.debugDescription ?? "no card") + ", notice " + label("worksheet-ai-notice").debugDescription)
        }
        func confirmedCard(_ counting: Card, _ what: String) async throws -> Card {
            for _ in 0..<300 {
                if let drawn = card(), drawn.kind == "independent-interval", drawn.token == pane.guidanceToken, drawn.token != counting.token,
                   pane.distribution?.card.confirmedIndependent == true, pane.distribution?.card.pairingQuestion == nil {
                    try requireMarked(pane, "The confirmed independent card (\(pane.selectionLabel.stringValue))")
                    return drawn
                }
                try await Task.sleep(for: .milliseconds(50))
            }
            throw ChatGPTTutor.Failure(message: "The pairing question did not confirm \(what): " + (card()?.text.debugDescription ?? "no card")
                                       + ", feedback " + label("worksheet-ai-distribution-feedback").debugDescription)
        }
        // The pane's own request for the live selection (WorksheetAIPane readCard and measurementCheck): the page's reading of the two
        // selected columns, with the paired differences as a snapshot file, and the engine's check of it, unrounded values included.
        let culture = Locale.current.identifier.components(separatedBy: "@")[0].replacingOccurrences(of: "_", with: "-")
        func engineCheck(paired: Bool, separateSamples: Bool) async throws -> (page: [String: Any], reply: [String: Any]?) {
            let page = try await book.web.callAsyncJavaScript("return await window.statsDirectGrid.aiMeasurementColumns(design)",
                arguments: ["design": paired ? "paired" : "independent"], in: nil, contentWorld: .page) as? [String: Any] ?? [:]
            let snapshot = (page["snapshot"] as? [String: Any])?["id"] as? String
            defer { if let snapshot { SnapshotStore.shared.forget(snapshot) } }
            var read: [String: Any]?
            if page["error"] == nil, paired, let pairs = page["pairs"] as? Int {
                if pairs == 0 { read = ["differences": [Double]()] }
                else if let snapshot, let file = SnapshotStore.shared.file(for: snapshot) { read = ["snapshot": file.path, "pairs": pairs] }
            } else if page["error"] == nil, !paired, let samples = page["samples"] as? [[String: Any]] { read = ["samples": samples] }
            guard let read else { return (page, nil) }
            let request: [String: Any] = ["design": paired ? "paired" : "independent", "culture": culture, "separateSamples": separateSamples, "read": read]
            let reply = try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<[String: Any], Error>) in
                viewer.analysisRequest(request, entry: "statsdirect_measurement_check") { continuation.resume(with: $0) }
            }
            return (page, reply)
        }
        // D1: the reading starts below the headings and stops at the case's last value.
        func readRows(_ page: [String: Any], _ fixture: Fixture) -> Bool {
            let last = (fixture.rows.lastIndex { !$0.first.isEmpty || !$0.second.isEmpty } ?? -1) + 2
            return page["headerRow"] as? Bool == true && page["firstRow"] as? Int == 2 && page["lastRow"] as? Int == last
        }
        // A choice on the live card, clicked as the user clicks it; handled once the card is drawn again (the button gone) or an offer shows.
        func press(_ choice: String, _ what: String) async throws {
            guard let button: WorksheetAIChoiceButton = control("worksheet-ai-card-" + choice, in: pane.view), !button.isHiddenOrHasHiddenAncestor,
                  button.isEnabled, button.token == pane.guidanceToken else {
                throw ChatGPTTutor.Failure(message: "The card for \(what) shows no live \(choice) button: " + (card()?.text.debugDescription ?? "no card"))
            }
            button.performClick(nil)
            try await wait("Choosing \(choice) for \(what) was not handled") { button.superview == nil || pane.offer != nil }
        }
        var offers: [String: [String]] = [:], mismatches: [String] = []
        // Every branch of a read card: first each one the oracle does not allow, which must be refused with the card's conflict text and
        // keep its token; then each allowed one, which must offer its method (title, catalogue id, menu path, sheet, selection, report)
        // with the card's check and Windows' advice, after which Change sample choice must return to the same card.
        func branchesOf(_ fixture: Fixture, _ before: Card, _ parsed: WorksheetAIDistribution.Check, allowed: Set<String>,
                        _ selected: Selected) async throws -> (offered: [String], refused: [String], problems: [String]) {
            var offered: [String] = [], refused: [String] = [], problems: [String] = []
            for branch in branches.filter({ !allowed.contains($0) }) + branches.filter({ allowed.contains($0) }) {
                let token = pane.guidanceToken
                if allowed.contains(branch) {
                    try await press(branch, fixture.name)
                } else {
                    if before.choices.contains(branch) { problems.append("the card shows conflicting branch " + branch) }
                    _ = await pane.answerCard(branch, token: token)
                }
                guard let offer = pane.offer else {
                    let shown = label("worksheet-ai-distribution-feedback")
                    guard !shown.isEmpty else {
                        throw ChatGPTTutor.Failure(message: "Choosing \(branch) for \(fixture.name) gave neither an offer nor feedback: "
                                                   + (card()?.text.debugDescription ?? "no card") + ", notice " + label("worksheet-ai-notice").debugDescription)
                    }
                    try requireMarked(pane, "The card's feedback on \(branch) for \(fixture.name)")
                    refused.append(branch)
                    if shown != parsed.conflict || card()?.token != token { problems.append("\(branch) refused with \(shown.debugDescription), token kept \(card()?.token == token)") }
                    continue
                }
                let method = methodFor[fixture.paired]![branch]!
                let id = Mirror(reflecting: offer).children.first(where: { $0.label == "methodID" })?.value as? String
                try requireMarked(pane, "The \(branch) offer for \(fixture.name)")
                offered.append(branch)
                offers[fixture.name, default: []].append(branch + " " + (id ?? "?"))
                let destination = viewer.currentReportDestination?.title ?? "New report"
                let confirmation = label("worksheet-ai-confirmation"), details = label("worksheet-ai-offer-details")
                let sample: NSButton? = control("worksheet-ai-change-sample", in: pane.view)
                var wrong: [String] = []
                if offer.methodTitle != methodTitles[method] || id != method { wrong.append("method \(offer.methodTitle) (\(id ?? "no id"))") }
                if confirmation != [methodTitles[method]!, "Menu: " + menuPaths[method]!, "Worksheet: Preflight", "Selection: " + selected.offer,
                                    "Report: " + destination].joined(separator: "\n") { wrong.append("confirmation " + confirmation.debugDescription) }
                if details != (parsed.diagnostics + [adviceFor[fixture.paired]![branch]!]).joined(separator: "\n") { wrong.append("details " + details.debugDescription) }
                if card() != nil || sample?.title != "Change sample choice" || sample?.isHiddenOrHasHiddenAncestor != false { wrong.append("the card or Change sample choice") }
                if !wrong.isEmpty { problems.append("\(branch) offer: " + wrong.joined(separator: "; ")) }
                sample?.performClick(nil)
                let back = try await cardFor(before.kind, "Change sample choice did not return to the card for \(fixture.name) after \(branch)")
                if back.lines != before.lines || back.titles != before.titles || back.choices != before.choices || back.token == token || pane.offer != nil {
                    problems.append("Change sample choice after \(branch) returned " + back.text.debugDescription)
                }
            }
            return (offered, refused, problems)
        }
        // The card the pane drew is the engine's check of the reading, field by field.
        func same(_ parsed: WorksheetAIDistribution.Check, _ reply: [String: Any]) -> Bool {
            guard parsed.suggestedBranch == reply["suggestedBranch"] as? String, parsed.largeSample == reply["largeSample"] as? Bool,
                  parsed.conflict == reply["conflict"] as? String, parsed.sizeKnown == reply["sizeKnown"] as? Bool, parsed.canCheck == reply["canCheck"] as? Bool
            else { return false }
            return parsed.methods == (reply["methods"] as? [String: String] ?? [:]) && parsed.advice == (reply["advice"] as? [String: String] ?? [:])
        }
        // Windows' size rule for a read card: the size known, its conflict text, and each branch's method and advice.
        func windows(_ parsed: WorksheetAIDistribution.Check, paired: Bool, large: Bool) -> Bool {
            parsed.largeSample == large && parsed.conflict == conflictFor[paired]![large] && parsed.methods == methodFor[paired]! && parsed.advice == adviceFor[paired]!
        }
        func record(_ fixture: Fixture, _ problems: [String], _ summary: String) throws {
            if problems.isEmpty { try check(true, summary); return }
            print("MISMATCH: preflight \(fixture.name): " + problems.joined(separator: " | "))
            fflush(stdout)
            mismatches.append(fixture.name)
        }

        // One paired card, staged by the assistant, then every paired case selected in turn.
        let pairedFixtures = fixtures.filter(\.paired), independentFixtures = fixtures.filter { !$0.paired }
        _ = try await selectPair(pairedFixtures[0])
        pane.input.string = "FIXTURE_PAIRED_A"
        pane.send()
        _ = try await cardFor("paired-interval", "The staged paired card did not read " + pairedFixtures[0].name)
        try check((await text(pane)).contains("Check the fixture paired card below.") && !pane.isBusy && pane.clarification == nil,
                  "the tool stages one paired card, which reads the first case's columns when the reply completes")
        let quietPaired = dataTraffic()
        for fixture in pairedFixtures {
            let row = expected[fixture.name] ?? [:]
            let selected = try await selectPair(fixture)
            let drawn = try await cardFor("paired-interval", "The card did not read " + fixture.name + " at " + selected.caption)
            guard let parsed = pane.distribution?.card.check else { throw ChatGPTTutor.Failure(message: "The card for \(fixture.name) has no check") }
            let (page, answer) = try await engineCheck(paired: true, separateSamples: false)
            guard let reply = answer else { throw ChatGPTTutor.Failure(message: "The page did not read \(fixture.name): \(page)") }
            var problems: [String] = []
            func expect(_ ok: Bool, _ what: @autoclosure () -> String) { if !ok { problems.append(what()) } }
            let n = Int(row["n"] ?? "") ?? -1, large = n > 100, varying = row["varying"] == "TRUE"
            let w = decimal(row["W"]), p = decimal(row["P"])
            let outlier = row["fenceWarning"] == "TRUE", skew = row["skewWarning"] == "TRUE", heavy = row["heavyTailWarning"] == "TRUE"
            let values = reply["values"] as? [String: Any] ?? [:], shape = values["shape"] as? [String: Any]
            expect(readRows(page, fixture), "rows read \(page["firstRow"] ?? "none") to \(page["lastRow"] ?? "none"), header row \(page["headerRow"] ?? "none")")
            expect(values["count"] as? Int == n, "n \(values["count"] ?? "none")")
            expect(agrees(values["w"] as? Double, w) && agrees(values["p"] as? Double, p), "W \(values["w"] ?? "none"), P \(values["p"] ?? "none")")
            expect(values["hasVariation"] as? Bool == varying, "variation \(values["hasVariation"] ?? "none")")
            expect(values["hasPotentialOutlier"] as? Bool == outlier && values["hasSkewSignal"] as? Bool == skew && (shape?["hasHeavyTails"] as? Bool ?? false) == heavy,
                   "warnings: far-out \(values["hasPotentialOutlier"] ?? "none"), skew \(values["hasSkewSignal"] ?? "none"), heavy tails \(shape?["hasHeavyTails"] ?? "none")")
            expect((shape != nil) == !(row["Q1"] ?? "").isEmpty, "shape \(shape.map { "\($0)" } ?? "none")")
            if let shape, !(row["Q1"] ?? "").isEmpty {
                expect(agrees(shape["lowerQuartile"] as? Double, decimal(row["Q1"])) && agrees(shape["upperQuartile"] as? Double, decimal(row["Q3"]))
                       && shape["farOutCount"] as? Int == Int(row["farOut"] ?? "") && agrees(shape["skewness"] as? Double, decimal(row["skewness"]))
                       && agrees(shape["excessKurtosis"] as? Double, decimal(row["excessKurtosis"])), "shape \(shape)")
            }
            let suggested = (row["suggestedBranch"] ?? "").isEmpty ? nil : row["suggestedBranch"]
            let (branch, reason) = pairedReason(n, varying: varying, outlier: outlier, skew: skew, heavy: heavy, p: p)
            expect(branch == suggested, "Windows' rule gives \(branch ?? "no branch") from the oracle's values, which suggest \(suggested ?? "no branch")")
            expect(reply["suggestedBranch"] as? String == suggested && parsed.suggestedBranch == suggested, "suggested \(parsed.suggestedBranch ?? "no branch")")
            // The card as Windows writes it: the count, with W and P as R's values give them; above 100 pairs the shape lines
            // (D3: a skewness at rounding noise is the engine's own); then the reason under its heading.
            let unavailable = n >= 3 && varying ? "Shapiro–Wilk could not be calculated for these differences."
                : "Shapiro–Wilk needs at least three finite differences with some variation."
            var lines = [(n == 1 ? "Local check found 1 complete pair" : "Local check found \(n) complete pairs")
                         + (w != nil ? normality(w, p) : large ? "" : ". " + unavailable)]
            if let farOut = row["farOut"], !farOut.isEmpty {
                lines.append("Shape check · \(farOut) beyond the 3× IQR fences")
                if let skewness = decimal(row["skewness"]), let kurtosis = decimal(row["excessKurtosis"]) {
                    let shown = abs(skewness) < 1e-10 ? (shape?["skewness"] as? Double).map(g3) ?? "none" : g3(skewness)
                    lines.append("Skewness \(shown) · Excess kurtosis \(g3(kurtosis))")
                }
            }
            let verdict = (suggested != nil ? "Suggested branch" : "Review the differences") + "\n" + reason
            // Since Windows 5.3.43 a card that counted pairs offers their plot first, in place of the advice to look at one.
            // Since Windows 5.4.11 the card ends with its caution where one of the case's two columns may not hold measurements.
            let caution = WorksheetAIChecks.layoutCaution(fixture.rows.map { Double($0.first) }, fixture.rows.map { Double($0.second) })
            expect(drawn.lines == lines + [verdict] + (caution.map { [$0] } ?? []), "card text \(drawn.lines)")
            let visible = large ? ["large", "non-normal"] : ["normal", "non-normal"]
            let titles = (n > 0 ? ["Plot paired differences"] : []) + visible.map { ($0 == suggested ? "Suggested · " : "") + branchTitle($0, paired: true, large: large) }
                + ["Change design"]
            expect(drawn.choices == (n > 0 ? ["plot"] : []) + visible + ["back"] && drawn.titles == titles, "choices \(drawn.titles)")
            // The card the pane drew is the engine's check of this reading, and its size rule is Windows'.
            expect(same(parsed, reply), "the pane's check differs from the engine's reply \(reply)")
            expect(windows(parsed, paired: true, large: large), "size \(parsed.largeSample.map { "\($0)" } ?? "unknown"), its conflict, methods or advice")
            let allowed = Set((row["allowed"] ?? "").components(separatedBy: ","))
            let outcome = try await branchesOf(fixture, drawn, parsed, allowed: allowed, selected)
            problems += outcome.problems
            expect(Set(outcome.offered) == allowed, "offered \(outcome.offered), refused \(outcome.refused), but the oracle allows \(allowed.sorted())")
            let warnings = [("far-out", outlier), ("skew", skew), ("heavy tails", heavy)].filter { $0.1 }.map { $0.0 }
            let alsoCompared = (w != nil ? ", W, P" : "") + (shape != nil && !(row["Q1"] ?? "").isEmpty ? ", quartiles, far-out count, skewness, kurtosis" : "")
            try record(fixture, problems, "preflight \(fixture.name) (paired, \(selected.caption.dropFirst(11))): n \(n)\(alsoCompared) "
                       + (alsoCompared.isEmpty ? "agrees" : "agree") + " with R; warnings "
                       + (warnings.isEmpty ? "none" : warnings.joined(separator: ", ")) + "; suggests \(suggested ?? "no branch"); Windows' card text; "
                       + outcome.refused.map { $0 + " refused" }.joined(separator: ", ") + (outcome.refused.isEmpty ? "" : "; ")
                       + outcome.offered.map { $0 + " offers " + methodFor[true]![$0]! }.joined(separator: ", ") + " with Windows' advice; Change sample choice returns")
        }

        // The oracle's overflow through Check, and D1: with the option unticked, row 1 is read, and refused as the analysis refuses it.
        _ = try await selectPair(overflow)
        let unread = try await cardFor("paired-interval", "The card did not show the overflowing pair unread")
        let refusedOverflow = try await engineCheck(paired: true, separateSamples: false)
        try check(unread.lines.first == "How many complete pairs are there?" && unread.choices.first == "check" && unread.titles.first == "Check selected pairs"
                  && refusedOverflow.page["error"] as? String == tooLarge && refusedOverflow.reply == nil,
                  "the oracle's 1e308 and -1e308 leave the paired card unread, with Check selected pairs")
        try await press("check", "the overflowing pair")
        try await feedback(tooLarge, "Check did not refuse 1e308 minus -1e308")
        try check(card()?.choices.first == "check", "Check refuses 1e308 minus -1e308 with Windows' text, and stays offered")
        let pefr = pairedFixtures[0]
        _ = try await selectPair(pefr)
        let headed = try await cardFor("paired-interval", "The card did not read pefr again")
        try await grid(book, headerOption + ".click()")
        try await wait("The page did not report First row has column names unticked") { book.aiWorksheet?.headerRow == false }
        let unheaded = try await cardFor("paired-interval", "Unticking First row has column names did not read pefr again")
        try await press("check", "pefr without its headings")
        try await feedback("Cell A1: ‘pefr first’ is not numeric. Correct it or use * for a missing value. If row 1 holds column names, tick “First row has column names”.",
                           "Check did not refuse pefr's heading read as data")
        try await grid(book, headerOption + ".click()")
        try await wait("The page did not report First row has column names ticked") { book.aiWorksheet?.headerRow == true }
        let reheaded = try await cardFor("paired-interval", "Ticking First row has column names did not read pefr again")
        try check(unheaded.lines.first == "How many complete pairs are there?" && reheaded.lines == headed.lines && reheaded.token != headed.token,
                  "the headings are read as data only with First row has column names unticked, when Check names cell A1 and the setting")

        // Continue with an open report as the current destination: the card's offer names it, Continue opens the analysis for the
        // selected columns with it as the destination, and running it adds the result to that report and to no other.
        let savedDefaults = UserDefaults.standard.object(forKey: "analysisDefaults")
        defer { UserDefaults.standard.set(savedDefaults, forKey: "analysisDefaults") }
        UserDefaults.standard.set(["use-default-ci": true, "default-ci": "95", "selectGroupsByIdentifier": false], forKey: "analysisDefaults")
        // The data an analysis ran on, as the engine recorded its inputs (as Tests/analysis-workflow-driver.swift reads them).
        func dataColumns(_ run: Document) async throws -> [[Any]] {
            guard let job = run.completedJobID else { return [] }
            let history = try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<[String: Any], Error>) in
                viewer.analysisRequest(["action": "poll", "id": job], entry: "statsdirect_operation") { continuation.resume(with: $0) }
            }
            let data = (history["history"] as? [[String: Any]] ?? []).first(where: { $0["name"] as? String == "data" })?["value"] as? [String: Any]
            return (data?["columns"] as? [[String: Any]] ?? []).map { $0["values"] as? [Any] ?? [] }
        }
        // A recorded input column's usable values: the form records the cells' texts, an empty or * cell being missing.
        func numbers(_ values: [Any]) -> [Double] {
            values.compactMap { value in (value as? String).flatMap { Double($0) } ?? (value as? NSNumber)?.doubleValue }.filter { $0.isFinite && $0 != -Double.greatestFiniteMagnitude }
        }
        func cellValues(_ fixture: Fixture) -> [[Double]] {
            [fixture.rows.compactMap { Double($0.first) }, fixture.rows.compactMap { Double($0.second) }]
        }
        func continued(_ what: String, destination: String) async throws -> Document {
            let before = viewer.documents.count
            (control("worksheet-ai-continue", in: pane.view) as NSButton?)?.performClick(nil)
            try await wait("Continue did not open " + what) { viewer.documents.count == before + 1 && viewer.active?.kind == "operation" }
            let run = viewer.active!
            try await wait("The \(what) form did not show its report destination") {
                let shown = (try? await run.web.evaluateJavaScript("document.querySelector('main header p')?.textContent ?? ''")) as? String
                return run.operationSourceSnapshot != nil && shown == "Report destination: " + destination
            }
            return run
        }
        func finished(_ run: Document, _ what: String, until done: () -> Bool) async throws {
            for _ in 0..<600 {
                if run.completedJobID != nil && done() { return }
                try await Task.sleep(for: .milliseconds(50))
            }
            let page = (try? await run.web.evaluateJavaScript("document.body.innerText")) as? String ?? ""
            throw ChatGPTTutor.Failure(message: what + " did not reach its report: " + String(page.prefix(600)).debugDescription)
        }
        let routed = viewer.makeReport()
        viewer.tabs.selectTabViewItem(book.item)
        try await wait("AI Assist did not return to the fixture workbook") { viewer.active === book && pane.workbookID == book.id }
        _ = try await cardFor("paired-interval", "The card did not keep pefr while the report opened")
        try await press("normal", "pefr")
        guard let routedOffer = pane.offer else { throw ChatGPTTutor.Failure(message: "Small or medium did not offer the paired t test for pefr") }
        try check(viewer.currentReportDestination === routed && routedOffer.reportTitle == routed.title
                  && label("worksheet-ai-confirmation").hasSuffix("\nSelection: Columns A:B\nReport: " + routed.title),
                  "with \(routed.title) open as the current report, the card's paired t offer for pefr names it")
        let others = viewer.documents.filter { $0.reportEntries != nil && $0 !== routed }.map { ($0, $0.reportEntries?.count ?? 0) }
        let quietRouting = dataTraffic()
        let pairedRun = try await continued("the paired t test", destination: routed.title)
        try check(pairedRun.operationName == "TPaired" && pairedRun.operationSourceID == book.id
                  && pairedRun.operationReportDestination == .existing(id: routed.id, title: routed.title)
                  && pairedRun.operationSourceSnapshot?["selection"] as? [Int] == [0, 1] && pane.offer == nil && pane.distribution == nil,
                  "Continue opens the paired t test for pefr's two selected columns with \(routed.title) as its destination, and retires the card")
        try await wait("The paired t test did not offer Run") {
            (try? await pairedRun.web.evaluateJavaScript("!!document.querySelector('.paired-inputs button[type=submit]:not(:disabled)')")) as? Bool == true
        }
        _ = try await pairedRun.web.evaluateJavaScript("document.querySelector('.paired-inputs button[type=submit]').click(); true")
        try await finished(pairedRun, "The paired t result") { routed.reportEntries?.count == 1 }
        let pairedColumns = try await dataColumns(pairedRun), pairedEntry = routed.reportEntries![0]
        let pairedValues = pairedColumns.map(numbers), untouched = others.allSatisfy { $0.0.reportEntries?.count == $0.1 }
        let reportCount = viewer.documents.filter { $0.reportEntries != nil }.count, routingQuiet = dataTraffic() == quietRouting
        let routedRight = pairedEntry.operation == "TPaired" && pairedEntry.body.contains("56.111111") && pairedValues == cellValues(pefr)
            && pairedValues.map(\.count) == [9, 9] && untouched && reportCount == others.count + 1 && routingQuiet
        try check(routedRight, "running it on pefr's nine pairs adds the paired t result (mean difference 56.111111) to \(routed.title) and to no other report, and sends nothing"
                  + (routedRight ? "" : " (operation \(pairedEntry.operation), mean difference shown \(pairedEntry.body.contains("56.111111")), values \(pairedValues),"
                  + " other reports unchanged \(untouched), reports \(reportCount) for \(others.count) others, quiet \(routingQuiet); data \(String(describing: pairedColumns).prefix(300)))"))
        viewer.remove(pairedRun)
        try check(dataTraffic() == quietPaired, "checking the paired cases, their branches, offers and the analysis sends nothing to the provider")

        // One independent card, staged by the assistant, then every independent case, with confirmation for equal sample sizes.
        viewer.tabs.selectTabViewItem(book.item)
        try await wait("AI Assist did not return to the fixture workbook after the paired t test") { viewer.active === book && pane.workbookID == book.id && !pane.isBusy }
        // The fixture workbook is shared with its sharing confirmed and the assistant is connected, so once the analysis has run
        // the conversation says so and StatsDirect offers to interpret the result on its card. No is answered on this Mac.
        let ranLine = WorksheetAIPane.analysisRanReply(routedOffer.methodTitle, offerFollows: true)
        let interpretRouted = "May I read the report “\(routed.title)” and interpret the results?"
        try await wait("The conversation did not say that the paired t test had run: card \(String(describing: pane.clarification?.card.question))") {
            let shown = await text(pane)
            return shown.contains(ranLine) && !shown.contains("Ask here if you would like help with them.") && !shown.contains("setup is open in its own tab")
                && pane.clarification?.card.reportID == routed.id
        }
        try check(pane.clarification?.card.question == interpretRouted && dataTraffic() == quietPaired,
                  "once the paired t test has run for the shared workbook, the conversation says its results are in the report and StatsDirect asks whether it may read \(routed.title) and interpret the results; nothing is sent")
        (control("worksheet-ai-choice-no", in: pane.view) as NSButton?)?.performClick(nil)
        try await wait("No to the offer to interpret was not answered on this Mac for the fixture workbook") {
            let shown = await text(pane)
            return pane.clarification == nil && shown.contains(WorksheetAIPane.reportNotReadReply)
        }
        try check(dataTraffic() == quietPaired, "No to the offer to interpret reads nothing and sends nothing")
        _ = try await selectPair(independentFixtures[0])
        pane.input.string = "FIXTURE_INDEPENDENT_A"
        pane.send()
        _ = try await cardFor("independent-interval", "The staged independent card did not count " + independentFixtures[0].name)
        try check((await text(pane)).contains("Check the fixture independent card below.") && !pane.isBusy && pane.clarification == nil,
                  "the tool stages one independent card, which counts the first independent case when the reply completes")
        let quietIndependent = dataTraffic()
        for fixture in independentFixtures {
            let row = expected[fixture.name] ?? [:]
            let selected = try await selectPair(fixture)
            let counting = try await cardFor("independent-interval", "The card did not count " + fixture.name + " at " + selected.caption)
            var problems: [String] = []
            func expect(_ ok: Bool, _ what: @autoclosure () -> String) { if !ok { problems.append(what()) } }
            let n1 = Int(row["n1"] ?? "") ?? -1, n2 = Int(row["n2"] ?? "") ?? -1, large = row["large"] == "TRUE"
            let w1 = decimal(row["W1"]), p1 = decimal(row["P1"]), w2 = decimal(row["W2"]), p2 = decimal(row["P2"])
            let counted = ["Column 1: n = \(n1)" + normality(w1, p1), "Column 2: n = \(n2)" + normality(w2, p2)]
            let drawn: Card
            let caution = WorksheetAIChecks.layoutCaution(fixture.rows.map { Double($0.first) }, fixture.rows.map { Double($0.second) })
            let cautioned: [String] = caution.map { [$0] } ?? []
            if n1 == n2 && n1 > 0 {
                let pairing = "Both columns hold \(n1) observation\(n1 == 1 ? "" : "s"). Are you sure these are independent groups and not paired measurements on the same people or units?"
                expect(counting.lines == counted + [pairing] + cautioned && counting.choices == ["check", "paired"]
                       && counting.titles == ["Yes, independent groups", "No, they are paired"],
                       "pairing prompt \(counting.lines), \(counting.titles)")
                _ = await pane.answerCard("normal", token: counting.token)
                try await feedback("First say whether the two columns are independent groups or paired measurements.",
                                   "A branch bypassed the pairing question for " + fixture.name)
                try await press("check", fixture.name)
                drawn = try await confirmedCard(counting, fixture.name)
            } else {
                drawn = counting
            }
            guard let parsed = pane.distribution?.card.check else { throw ChatGPTTutor.Failure(message: "The confirmed card for \(fixture.name) has no check") }
            let (page, answer) = try await engineCheck(paired: false, separateSamples: true)
            guard let reply = answer else { throw ChatGPTTutor.Failure(message: "The page did not read \(fixture.name): \(page)") }
            let values = reply["values"] as? [String: Any] ?? [:]
            let a = values["first"] as? [String: Any] ?? [:], b = values["second"] as? [String: Any] ?? [:]
            expect(readRows(page, fixture), "rows read \(page["firstRow"] ?? "none") to \(page["lastRow"] ?? "none"), header row \(page["headerRow"] ?? "none")")
            expect(a["count"] as? Int == n1 && agrees(a["w"] as? Double, w1) && agrees(a["p"] as? Double, p1), "column 1 \(a)")
            expect(b["count"] as? Int == n2 && agrees(b["w"] as? Double, w2) && agrees(b["p"] as? Double, p2), "column 2 \(b)")
            let visible = large ? ["large", "non-normal"] : ["normal", "non-normal"]
            let titles = visible.map { branchTitle($0, paired: false, large: large) } + ["Change design"]
            expect(drawn.lines == counted + independentVerdict(p1, p2) + ["Select one:", "Also look at plots of the data."] + cautioned
                   && drawn.choices == visible + ["back"] && drawn.titles == titles, "card \(drawn.lines), \(drawn.titles)")
            expect(same(parsed, reply) && parsed.recommendation == nil && parsed.suggestedBranch == nil, "the pane's check differs from the engine's reply \(reply)")
            expect(windows(parsed, paired: false, large: large), "size \(parsed.largeSample.map { "\($0)" } ?? "unknown"), its conflict, methods or advice")
            let allowed = Set((row["allowedWhenSeparate"] ?? "").components(separatedBy: ","))
            let outcome = try await branchesOf(fixture, drawn, parsed, allowed: allowed, selected)
            problems += outcome.problems
            expect(Set(outcome.offered) == allowed, "offered \(outcome.offered), refused \(outcome.refused), but the oracle allows \(allowed.sorted())")
            try record(fixture, problems, "preflight \(fixture.name) (independent, \(selected.caption.dropFirst(11))): n \(n1) and \(n2)"
                       + (w1 != nil || w2 != nil ? " with W and P" : "") + " agree with R; \(large ? "" : "not ")large once confirmed as separate samples; Windows' card text; "
                       + outcome.refused.map { $0 + " refused" }.joined(separator: ", ") + (outcome.refused.isEmpty ? "" : "; ")
                       + outcome.offered.map { $0 + " offers " + methodFor[false]![$0]! }.joined(separator: ", ") + " with Windows' advice; Change sample choice returns")
        }
        try check(dataTraffic() == quietIndependent, "checking the independent cases, their branches and offers sends nothing to the provider")
        let named = ["pefr", "small_bimodal", "normal_101", "large_skewed", "uneven_missing", "n101_n101"]
        try check(named.allSatisfy { offers[$0] != nil } && expected["large_skewed"]?["suggestedBranch"] == "",
                  "the offers name Windows' methods with its advice: " + named.map { $0 + " (" + (offers[$0] ?? []).joined(separator: ", ") + ")" }.joined(separator: ", ")
                  + ", large_skewed suggesting no branch")

        // Continue with no report open: the offer says New report, and the result goes to a new report.
        viewer.remove(routed)
        if viewer.documents.contains(where: { $0 === report }) { viewer.remove(report) }
        viewer.tabs.selectTabViewItem(book.item)
        try await wait("AI Assist did not return to the fixture workbook with no report open") {
            viewer.active === book && pane.workbookID == book.id && viewer.currentReportDestination == nil
        }
        guard let uneven = independentFixtures.first(where: { $0.name == "uneven_missing" }) else { throw ChatGPTTutor.Failure(message: "No uneven_missing case") }
        let unevenSelection = try await selectPair(uneven)
        _ = try await cardFor("independent-interval", "The card did not count uneven_missing again")
        try await press("normal", "uneven_missing")
        guard let newOffer = pane.offer else { throw ChatGPTTutor.Failure(message: "Small or medium did not offer the unpaired t test for uneven_missing") }
        try check(newOffer.reportTitle == "New report" && label("worksheet-ai-confirmation").hasSuffix("\nSelection: " + unevenSelection.offer + "\nReport: New report"),
                  "with no report open, the card's unpaired t offer for uneven_missing says New report")
        let quietNew = dataTraffic()
        let unpairedRun = try await continued("the unpaired t test", destination: "New report")
        try check(unpairedRun.operationName == "TUnpaired" && unpairedRun.operationSourceID == book.id && unpairedRun.operationReportDestination == .new
                  && unpairedRun.operationSourceSnapshot?["selection"] as? [Int] == unevenSelection.columns && pane.offer == nil && pane.distribution == nil,
                  "Continue opens the unpaired t test for uneven_missing's two selected columns with a new report as its destination")
        try await finished(unpairedRun, "The unpaired t result") { viewer.documents.contains { $0.reportEntries?.count == 1 } }
        let created = viewer.documents.filter { $0.reportEntries != nil }
        let unpairedColumns = try await dataColumns(unpairedRun)
        let unpairedValues = unpairedColumns.map(numbers), newQuiet = dataTraffic() == quietNew
        let newDestination = created.count == 1 && unpairedRun.operationReportDestination == .existing(id: created[0].id, title: created[0].title)
        let newRight = newDestination && created[0].reportEntries?.first?.operation == "TUnpaired" && unpairedValues == cellValues(uneven)
            && unpairedValues == [[1, 2, 4, 6, 8], [0, 1, 2]] && newQuiet
        try check(newRight, "running it on uneven_missing's 5 and 3 values puts the unpaired t result in a new report, \(created.first?.title ?? "none"), and sends nothing"
                  + (newRight ? "" : " (reports \(created.map(\.title)), destination \(String(describing: unpairedRun.operationReportDestination)),"
                  + " operation \(created.first?.reportEntries?.first?.operation ?? "none"), values \(unpairedValues), quiet \(newQuiet);"
                  + " data \(String(describing: unpairedColumns).prefix(300)))"))
        viewer.remove(unpairedRun)
        for made in created { viewer.remove(made) }

        viewer.remove(book)
        if let previous, viewer.documents.contains(where: { $0 === previous }) {
            viewer.tabs.selectTabViewItem(previous.item)
            if previous.kind == "grid" { try await wait("AI Assist did not return to the workbook open before the fixtures") { pane.workbookID == previous.id } }
        }
        let traffic = requestLines()[requestsBefore...].joined(separator: "\n")
        try check(!(cardWords + fixtures.flatMap { [$0.name + " first", $0.name + " second"] }).contains(where: traffic.contains),
                  "no request carries a fixture's heading or any card's wording")
        try check(mismatches.isEmpty, "every one of the preflight's 26 paired and 5 independent cases agrees with R and Windows through the worksheet UI"
                  + (mismatches.isEmpty ? "" : ": mismatched " + mismatches.joined(separator: ", ")))
    }
}

/// The text fields drawn in `view`, without any inside a button. AppKit on macOS 15 draws a push button's title with a text field
/// of its own, which belongs to the button as its title does (GitHub's runner, CI run 46142390207); AppKit on macOS 27 draws it
/// without one. A paragraph of the pane is never inside a button, and its buttons are checked by their titles.
@MainActor func paneTexts(in view: NSView) -> [NSTextField] {
    var found: [NSTextField] = []
    if let field = view as? NSTextField { found.append(field) }
    if view is NSButton { return found }
    for child in view.subviews { found += paneTexts(in: child) }
    return found
}

/// What every part of the worksheet AI run shares: the app, the mock's folder, and the helpers run once defined inline. Each
/// part is a function of its own: as one async function of about 300 suspension points, run took the Swift compiler more
/// than four minutes, almost all of it lowering that one coroutine.
@MainActor final class WorksheetAIHarness {
    let viewer: Viewer
    let directory: URL
    let storage: URL
    let root: URL
    /// AI Assist, once the worksheet toolbar has opened it (it is never replaced).
    var pane: WorksheetAIPane { viewer.worksheetAI! }
    let checkbox = "document.querySelector('.worksheet-options input[type=checkbox]').click()"
    let unpaired = "Select two visible columns of matched measurements, over the same rows."
    let chooseLine = "Were these measurements taken from the same people or units?"

    init(viewer: Viewer, directory: URL, storage: URL, root: URL) {
        self.viewer = viewer; self.directory = directory; self.storage = storage; self.root = root
    }

    func check(_ condition: Bool, _ message: String) throws { try WorksheetAIChecks.check(condition, message) }
    func wait(_ message: String, until condition: () async -> Bool) async throws {
        try await WorksheetAIChecks.wait(message, until: condition)
    }

    func openWorkbook(in folder: String, value: String) async throws -> Document {
        let location = directory.appendingPathComponent(folder, isDirectory: true)
        try FileManager.default.createDirectory(at: location, withIntermediateDirectories: true)
        let file = location.appendingPathComponent("Fictional.xlsx")
        let path = file.resolvingSymlinksInPath()
        try FileManager.default.copyItem(at: viewer.root.appendingPathComponent("Examples/test.xlsx"), to: file)
        viewer.openExcelURL(file)
        try await wait("Workbook did not open from " + folder) {
            guard let doc = viewer.active, doc.openedFileURL?.resolvingSymlinksInPath() == path,
                  doc.pendingWorkbook == nil, !doc.web.isLoading else { return false }
            // The file-open callback can finish before React replaces the bridge's initial sheet bindings.
            // The CSV snapshot and the edit hook are bound to the same sheet; keep the selection empty.
            return (try? await doc.web.evaluateJavaScript(
                "window.statsDirectGrid?.csvSnapshot().text.startsWith('PEFR Before,')")) as? Bool == true
        }
        let doc = viewer.active!
        _ = try await doc.web.callAsyncJavaScript("""
            statsDirectGrid.setCellText({col:0,row:0,text:'Score'});
            statsDirectGrid.setCellText({col:0,row:1,text:value});
            return true;
            """, arguments: ["value": value], in: nil, contentWorld: .page)
        try await wait("The imported worksheet did not retain the fixture edits in " + folder) {
            guard doc.gridVersion >= 2 else { return false }
            let data = try? await doc.web.evaluateJavaScript(
                "window.statsDirectGrid.tutorData({columns:[0], firstRow:2, lastRow:2}).columns[0]")
            guard let column = data as? [String: Any] else { return false }
            return column["title"] as? String == "Score" && column["values"] as? [String] == [value]
        }
        return doc
    }
    func toolbar(_ doc: Document, _ id: String) async throws {
        _ = try await doc.web.evaluateJavaScript("document.querySelector('[data-command=\(id)]').click()")
    }
    func text(_ pane: WorksheetAIPane) async -> String {
        (try? await pane.transcript.web.evaluateJavaScript("document.body.innerText")) as? String ?? ""
    }
    func control<T: NSView>(_ id: String, in view: NSView) -> T? {
        if view.identifier?.rawValue == id, let match = view as? T { return match }
        for child in view.subviews {
            if let match: T = control(id, in: child) { return match }
        }
        return nil
    }
    // Windows pull request 40, engine-independent part: the live selection, the Data used receipt (headings, Stop
    // and failure), Reply in progress, the clarifying card, the structure-only overview and the empty-workbook choices.
    func grid(_ doc: Document, _ script: String) async throws {
        _ = try await doc.web.callAsyncJavaScript(script + "; return true;", arguments: [:], in: nil, contentWorld: .page)
    }
    func exists(_ name: String) -> Bool { FileManager.default.fileExists(atPath: storage.appendingPathComponent(name).path) }
    // A stack view detaches a hidden control only at its next layout pass, so "not shown" is hidden or absent.
    func shown(_ id: String) -> Bool {
        let found: NSView? = control(id, in: pane.view)
        return found?.isHiddenOrHasHiddenAncestor == false
    }
    // The receipt under the latest reply only: its Data used lines, or whether that reply has no receipt.
    func lastReceipt() async -> (lines: [String], none: Bool) {
        let value = (try? await pane.transcript.web.evaluateJavaScript("""
            (() => { const rows = document.querySelectorAll('article.assistant'), last = rows[rows.length - 1];
              return last ? {lines: [...last.querySelectorAll(':scope > details[data-receipt] li')].map(item => item.textContent),
                             none: !last.querySelector(':scope > details[data-receipt]')} : {lines: [], none: false}; })()
            """)) as? [String: Any]
        return ((value?["lines"] as? [String]) ?? [], value?["none"] as? Bool == true)
    }
    func assistantRows() async -> Int {
        (try? await pane.transcript.web.evaluateJavaScript("document.querySelectorAll('article.assistant').length")) as? Int ?? -1
    }
    // The distribution cards' checks. What reached the provider: every request, and the questions and tool results
    // among them (Windows WorksheetAnalysisDataTraffic).
    func requestLines() -> [String] {
        ((try? String(contentsOf: storage.appendingPathComponent("requests.jsonl"), encoding: .utf8)) ?? "")
            .split(separator: "\n").map(String.init)
    }
    /// How many requests of one kind have reached the provider.
    func requested(_ method: String) -> Int {
        requestLines().filter { line in
            ((try? JSONSerialization.jsonObject(with: Data(line.utf8))) as? [String: Any])?["method"] as? String == method
        }.count
    }
    func dataTraffic() -> [String] {
        requestLines().filter { line in
            guard let request = (try? JSONSerialization.jsonObject(with: Data(line.utf8))) as? [String: Any] else { return false }
            return request["method"] as? String == "turn/start" || request["result"] != nil
        }
    }
    func sendOrdinaryAnswer(_ answer: String, _ name: String, offersReport: Bool = false) async throws {
        let before = dataTraffic().count
        let expected = storage.appendingPathComponent("ordinary-typed-answer.json")
        try JSONSerialization.data(withJSONObject: ["text": answer.trimmingCharacters(in: .whitespacesAndNewlines),
                                                    "name": name, "reportTool": offersReport])
            .write(to: expected, options: .atomic)
        pane.input.string = answer
        pane.send()
        try await wait("The typed answer did not reach ordinary chat: " + name) {
            guard !pane.isBusy, pane.clarification == nil, pane.offer == nil,
                  !FileManager.default.fileExists(atPath: expected.path) else { return false }
            return (await text(pane)).contains("Ordinary typed answer: " + name)
        }
        try check(dataTraffic().count == before + 1, name + ": ordinary chat sends one question and reads nothing")
    }
    func views<T: NSView>(_ type: T.Type, in view: NSView) -> [T] {
        ((view as? T).map { [$0] } ?? []) + view.subviews.flatMap { views(type, in: $0) }
    }
    func label(_ id: String) -> String {
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        return (control(id, in: pane.view) as NSTextField?)?.stringValue ?? ""
    }
    // The shown card as Windows' WorksheetActionSnapshot gives it: its kind, its buttons' token, its paragraphs and its
    // choices with their titles.
    struct Card {
        let kind: String, token: String, lines: [String], choices: [String], titles: [String]
        var text: String { (lines + titles).joined(separator: "\n") }
    }
    func card() -> Card? {
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        guard let box: NSView = control("worksheet-ai-distribution", in: pane.view), !box.isHiddenOrHasHiddenAncestor,
              let kind = pane.distribution?.card.kind.rawValue else { return nil }
        let buttons = views(WorksheetAIChoiceButton.self, in: box)
        return Card(kind: kind, token: buttons.first?.token ?? "", lines: paneTexts(in: box).map(\.stringValue),
                    choices: buttons.map(\.choice), titles: buttons.map(\.title))
    }
    /// The records kept after Continue to analysis, as the conversation page shows them under their replies: each one's parts,
    /// element by element.
    func decisionRecords() async -> [[String]] {
        (try? await pane.transcript.web.callAsyncJavaScript("""
            return Array.from(document.querySelectorAll('#messages article.assistant > .worksheet-decision'),
                              record => Array.from(record.children, part => part.tagName + ':' + part.textContent));
            """, arguments: [:], in: nil, contentWorld: .page)) as? [[String]] ?? []
    }
    /// The paired card's plot among the pane's own controls: its description in words.
    func plotLabel() -> WorksheetAIPlotLabel? { control("worksheet-ai-distribution-plot", in: pane.view) }
    /// The paired card's plot button and figure as the conversation page shows them; nil while the page shows no such card.
    func plotFigure() async -> [String: Any]? {
        (try? await pane.transcript.web.callAsyncJavaScript("""
            const section = document.querySelector('#messages section[data-worksheet-action="paired-interval"]');
            const button = document.getElementById('worksheet-ai-card-plot');
            if (!section || !section.contains(button)) return null;
            const figure = section.querySelector('figure.paired-difference-plot');
            return {title: button.textContent, expanded: button.getAttribute('aria-expanded'), figure: !!figure,
                    caption: figure?.querySelector('figcaption')?.textContent ?? '', dots: figure?.querySelectorAll('svg circle').length ?? 0,
                    bars: figure?.querySelectorAll('svg rect').length ?? 0, label: figure?.querySelector('svg')?.getAttribute('aria-label') ?? '',
                    id: figure?.id ?? '', width: figure?.getBoundingClientRect().width ?? 0,
                    lanes: new Set(Array.from(figure?.querySelectorAll('svg circle') ?? [], dot => dot.getAttribute('cy'))).size,
                    first: section.querySelector('button') === button,
                    aboveChoices: !!figure && Array.from(section.querySelectorAll('button'))
                        .every(choice => !!(figure.compareDocumentPosition(choice) & Node.DOCUMENT_POSITION_FOLLOWING)),
                    belowResults: !!figure && Array.from(section.querySelectorAll('p.worksheet-action-text'))
                        .every(line => !!(figure.compareDocumentPosition(line) & Node.DOCUMENT_POSITION_PRECEDING))};
            """, arguments: [:], in: nil, contentWorld: .page)) as? [String: Any]
    }
    // Windows WaitForWorksheetEvidence: the card of this kind, drawn with the live token and its selection read, holding
    // every piece of evidence and none of `absent`, and each of its lines that carries data marked (requireMarked). A failure
    // shows the card as it stood.
    @discardableResult func waitCard(_ kind: String, _ evidence: [String], _ message: String, absent: [String] = []) async throws -> Card {
        for _ in 0..<300 {
            if let shown = card(), shown.kind == kind, shown.token == pane.guidanceToken, pane.guidanceFingerprint != nil,
               evidence.allSatisfy(shown.text.contains), !absent.contains(where: shown.text.contains) {
                try WorksheetAIChecks.requireMarked(pane, "The \(kind) card (\(pane.selectionLabel.stringValue))")
                return shown
            }
            try await Task.sleep(for: .milliseconds(50))
        }
        throw ChatGPTTutor.Failure(message: message + ": " + (card()?.text.debugDescription ?? "no card"))
    }
    // Windows ClickWorksheetAction: the live card's button, clicked as the user would.
    func click(_ choice: String) throws {
        guard let button: WorksheetAIChoiceButton = control("worksheet-ai-card-" + choice, in: pane.view),
              !button.isHiddenOrHasHiddenAncestor, button.token == pane.guidanceToken else {
            throw ChatGPTTutor.Failure(message: "The card shows no live \(choice) button")
        }
        button.performClick(nil)
    }
    func feedback(_ text: String, _ message: String) async throws {
        try await wait(message + ": " + label("worksheet-ai-distribution-feedback").debugDescription) {
            label("worksheet-ai-distribution-feedback") == text
        }
        try WorksheetAIChecks.requireMarked(pane, "The card with its feedback (\(pane.selectionLabel.stringValue))")
    }
    // The offer of a method chosen on a card: its confirmation and the card's check and advice beneath it, each line that carries
    // data marked (requireMarked).
    func offered(_ title: String) async throws -> String {
        var shown = ""
        for _ in 0..<300 {
            if pane.offer?.methodTitle == title {
                shown = label("worksheet-ai-confirmation") + "\n" + label("worksheet-ai-offer-details")
                if shown.hasPrefix(title) {
                    try WorksheetAIChecks.requireMarked(pane, "The \(title) offer (\(pane.selectionLabel.stringValue))")
                    return shown
                }
            }
            try await Task.sleep(for: .milliseconds(50))
        }
        throw ChatGPTTutor.Failure(message: "The \(title) offer did not appear: offer \(pane.offer?.methodTitle ?? "none"), notice "
                                   + label("worksheet-ai-notice").debugDescription + ", card " + (card()?.text.debugDescription ?? "none"))
    }
    func button(_ title: String) -> NSButton? {
        views(NSButton.self, in: pane.view).first { $0.title == title && !$0.isHiddenOrHasHiddenAncestor }
    }
    private var optionsMenu: NSMenu? {
        let more: NSPopUpButton? = control("worksheet-ai-more", in: pane.view)
        return more?.menu
    }

    private func newConversation() throws {
        guard let menu = optionsMenu,
              let index = menu.items.firstIndex(where: { $0.title == "New conversation" }),
              menu.items[index].isEnabled else {
            throw ChatGPTTutor.Failure(message: "New conversation is unavailable in More")
        }
        menu.performActionForItem(at: index)
    }

    private func openSharingOptions() {
        pane.view.layoutSubtreeIfNeeded()
        if pane.share.window == nil || pane.share.isHiddenOrHasHiddenAncestor {
            pane.sharingButton.performClick(nil)
            pane.view.layoutSubtreeIfNeeded()
        }
    }

    func select(_ doc: Document, _ script: String, _ caption: String) async throws {
        try await grid(doc, "statsDirectGrid." + script)
        try await wait("The selection label did not show " + caption) { pane.selectionLabel.stringValue == caption }
    }

    /// AI Assist pressed in the worksheet toolbar with the pane already open, as the user does to get back to the composer:
    /// once the pane has asked the page for its state, and a reading that would follow has had time to land, the card must
    /// be exactly as it was, with its token, its text, its feedback and its check (Windows keeps a card whose selection is
    /// unchanged, ScriptAIPane.WorksheetAnalysis.cs:296, and its test WorksheetAnalysis.cs:432-434).
    func keptThroughToolbar(_ doc: Document, _ what: String) async throws {
        guard let before = card(), let reading = pane.distribution?.card.check else {
            throw ChatGPTTutor.Failure(message: "No read card before AI Assist was pressed for " + what)
        }
        let feedback: String = label("worksheet-ai-distribution-feedback")
        viewer.window.makeFirstResponder(nil)
        try await toolbar(doc, "worksheetAI")
        try await wait("AI Assist in the toolbar did not reach the open pane") { viewer.window.firstResponder === pane.input }
        try await grid(doc, "0")                          // after the pane's own request for the page's state
        try await Task.sleep(for: .milliseconds(1000))     // a reading the engine would make lands well within this
        let after: Card? = card(), now: WorksheetAIDistribution.Check? = pane.distribution?.card.check
        let kept: Bool = after?.token == before.token && after?.text == before.text && after?.choices == before.choices
            && label("worksheet-ai-distribution-feedback") == feedback && now?.largeSample == reading.largeSample
            && now?.canCheck == reading.canCheck && pane.guidanceToken == before.token && pane.offer == nil
        try check(kept, "AI Assist pressed in the toolbar with the pane open keeps " + what
                  + (kept ? "" : ": card \(after?.text.debugDescription ?? "none"), token kept \(after?.token == before.token)"))
    }

    /// A branch of the other size chosen again on the card as it stands: refused with the card's feedback, the card and its
    /// token kept, and no offer.
    func refusedAgain(_ choice: String, _ conflict: String, _ message: String) async throws {
        guard let before = card(), !before.choices.contains(choice) else {
            throw ChatGPTTutor.Failure(message: "The conflicting \(choice) branch is visible")
        }
        _ = await pane.answerCard(choice, token: before.token)
        try check(pane.offer == nil && label("worksheet-ai-distribution-feedback") == conflict && card()?.token == before.token, message)
    }

    /// The live card's button given the keyboard focus, as Tab gives it with Full Keyboard Access, then pressed as Space presses
    /// it. False when this Mac's buttons cannot take the focus; the button is pressed all the same.
    func pressWithFocus(_ choice: String) throws -> Bool {
        guard let button: WorksheetAIChoiceButton = control("worksheet-ai-card-" + choice, in: pane.view),
              !button.isHiddenOrHasHiddenAncestor, button.token == pane.guidanceToken else {
            throw ChatGPTTutor.Failure(message: "The card shows no live \(choice) button")
        }
        return pressWithFocus(button)
    }

    /// Any shown button of the pane (the offer's Continue or Cancel) given the keyboard focus and pressed, as above.
    func pressWithFocus(_ button: NSButton) -> Bool {
        let focused: Bool = viewer.window.makeFirstResponder(button) && viewer.window.firstResponder === button
        button.performClick(nil)
        return focused
    }

    /// Whether the first choice of the card now drawn has the keyboard focus.
    func focusOnFirstChoice() -> Bool {
        guard let responder = viewer.window.firstResponder as? WorksheetAIChoiceButton, let shown = card() else { return false }
        return responder.choice == shown.choices.first && responder.token == pane.guidanceToken && !responder.isHiddenOrHasHiddenAncestor
    }

    /// A check of where the keyboard focus went (Windows moves it to the first button of whatever replaces a card that held it,
    /// Learning/conversation.mjs:112 and :227). Buttons take the focus only with Full Keyboard Access, so without it the check
    /// is reported and skipped, as the earlier focus checks are. The focus then goes back to the composer.
    func checkFocus(_ focusable: Bool, _ condition: Bool, _ message: String) throws {
        if focusable { try check(condition, message) }
        else { print("INFO: buttons do not take keyboard focus here (Full Keyboard Access is off); not exercised: " + message) }
        viewer.window.makeFirstResponder(pane.input)
    }
}

extension WorksheetAIHarness {
    private func runExamplePairedAgreement(_ workbook: Document, into report: Document, entries: Int) async throws -> Document {
        viewer.tabs.selectTabViewItem(workbook.item)
        try await select(workbook, "selectColumns([[0,2]])", "Selection: Parametric!A:B")
        let offer = try await viewer.prepareWorksheetAIAnalysis("TPaired", for: workbook)
        try await viewer.continueWorksheetAIAnalysis(offer, for: workbook) { true }
        guard let operation = viewer.active, operation.kind == "operation", operation.operationName == "TPaired" else {
            throw ChatGPTTutor.Failure(message: "Worksheet report interpretation could not open the native paired t test.")
        }
        try await runPairedAgreement(operation, into: report, entries: entries)
        return operation
    }

    /// Ticks Agreement analysis on the open paired t test, runs it and waits for its result in the report.
    private func runPairedAgreement(_ operation: Document, into report: Document, entries: Int) async throws {
        try await wait("The paired t test did not offer Run and Agreement analysis") {
            (try? await operation.web.evaluateJavaScript("""
                !!document.querySelector('.paired-inputs button[type=submit]:not(:disabled)')
                  && !!document.querySelector('input[name=paired-agreement]:not(:disabled)')
                """)) as? Bool == true
        }
        _ = try await operation.web.evaluateJavaScript("""
            if (!document.querySelector('input[name=paired-agreement]').checked) {
                document.querySelector('input[name=paired-agreement]').click();
            }
            true
            """)
        try await wait("Agreement analysis was not checked") {
            (try? await operation.web.evaluateJavaScript("document.querySelector('input[name=paired-agreement]').checked")) as? Bool == true
        }
        _ = try await operation.web.evaluateJavaScript("document.querySelector('.paired-inputs button[type=submit]').click(); true")
        try await wait("The native paired t test did not append its result to the selected report") {
            operation.completedJobID != nil && report.reportEntries?.count == entries
        }
    }

    // StatsDirect's own question before AI Assist first reads a report (Windows 5.3.24): the card alone, naming the
    // report, with Yes and No.
    func awaitReportCard(_ report: Document, _ what: String) async throws {
        let question = "May I read the report “\(report.title)”?"
        try await wait("StatsDirect did not ask before reading the report: " + what) {
            guard !pane.isBusy, pane.clarification?.card.reportID == report.id else { return false }
            return label("worksheet-ai-clarification-question") == question
                && (control("worksheet-ai-choice-yes", in: pane.view) as NSButton?)?.title == "Yes"
                && (control("worksheet-ai-choice-no", in: pane.view) as NSButton?)?.title == "No"
        }
    }
    func answerReport(_ id: String) throws {
        guard let answer: NSButton = control("worksheet-ai-choice-" + id, in: pane.view),
              !answer.isHiddenOrHasHiddenAncestor, answer.isEnabled else {
            throw ChatGPTTutor.Failure(message: "The question about the report does not show its answer " + id)
        }
        answer.performClick(nil)
    }

    /// The level of a paired Bayesian alternative (Windows 5.3.31): a report AI Assist may not read yet is read only through
    /// StatsDirect's question, and the read result then gives its mean interval's displayed level. The cases are those of the
    /// walkthrough of 5 December 2026 (A3: a 99% result run from the card, its offer to interpret not taken), Windows' test
    /// (tests/Learning/QuestionLines.cs CheckWorksheetBayesianReportLevels) and the review of both.
    func bayesianReportLevel(_ previous: Document) async throws {
        let defaults = UserDefaults.standard
        let savedDefaults = defaults.object(forKey: "analysisDefaults")
        let workbook = try await openSharedExample()
        var fixtures = [workbook]
        defer {
            if let savedDefaults { defaults.set(savedDefaults, forKey: "analysisDefaults") }
            else { defaults.removeObject(forKey: "analysisDefaults") }
            for doc in fixtures.reversed() where viewer.documents.contains(where: { $0 === doc }) { viewer.remove(doc) }
            returnTo(previous)
        }
        let question = "Show me a Bayesian alternative", override = "Show me a Bayesian alternative with a 90% credible interval."
        // The Example's rows as the engine displays them (Tests/mock-worksheet-ai-server.py INTERVALS and LIMITS); the 99.9%
        // row, for a fixture only, is R's interval at that level, written the same way.
        let intervals = ["90": "34.92839 to 77.293832", "95": "29.842662 to 82.37956", "99": "17.888795 to 94.333428",
                         "99.9": "-1.316051 to 113.538273"]
        let limits = ["90": "-0.100089 to 112.322311", "95": "-10.868665 to 123.090887", "99": "-31.915236 to 144.137458"]
        let expectedCredible = ["90": "34.928390 to 77.293832", "95": "29.842662 to 82.379560", "99": "17.888795 to 94.333428"]
        let expectedPrediction = ["90": "-10.874534 to 123.096756", "95": "-26.957017 to 139.179240",
                                  "99": "-64.758466 to 176.980689"]
        func level(_ percent: String) {
            defaults.set(["use-default-ci": true, "default-ci": percent, "selectGroupsByIdentifier": false], forKey: "analysisDefaults")
        }
        func report(_ name: String) -> Document {
            let made = viewer.makeReport()
            made.title = "QZREPORTTITLE Bayesian " + name
            fixtures.append(made)
            return made
        }
        // For the mock: what the report displays, newest first: each result's mean interval level (nil without that row) and
        // its agreement level.
        func expect(_ results: [(ci: String?, loa: String)]) throws {
            let rows: [[String: Any]] = results.map { ["ci": $0.ci.map { $0 as Any } ?? NSNull(), "loa": $0.loa] }
            try JSONSerialization.data(withJSONObject: rows).write(to: storage.appendingPathComponent("bayesian-expected"), options: .atomic)
        }
        func send(_ text: String) {
            pane.input.string = text
            pane.send()
        }
        func shows(_ report: Document, _ rows: [String]) async throws {
            try await wait("\(report.title) did not show " + rows.joined(separator: "; ")) {
                guard viewer.active === report, !report.web.isLoading,
                      let shown = (try? await report.web.evaluateJavaScript("document.getElementById('report-results')?.innerText")) as? String
                else { return false }
                return rows.allSatisfy(shown.contains)
            }
        }
        // A question about a report AI Assist may not read yet: StatsDirect's card, and nothing of the report or its levels sent.
        func ask(_ text: String, _ report: Document, _ what: String) async throws {
            let replies = await assistantRows(), sent = dataTraffic().count
            send(text)
            try await awaitReportCard(report, what)
            let requests = dataTraffic().dropFirst(sent).joined(separator: "\n")
            let results = Array(intervals.values) + Array(limits.values) + ["56.111111"]
            try check((await assistantRows()) == replies && !requests.contains(report.title)
                      && !requests.contains("pairedMeanConfidencePercent") && !requests.contains("pairedAgreementConfidencePercent")
                      && !results.contains(where: requests.contains)
                      && !requests.contains("included agreement") && !requests.contains("did not include agreement"),
                      what + ": StatsDirect asks before any result or its confidence level is sent")
        }
        func refuse(_ what: String, typed: String? = nil) async throws {
            let quiet = dataTraffic(), replies = await assistantRows()
            if let typed {
                send(typed)
            } else {
                try answerReport("no")
            }
            try await wait("No was not answered on this Mac: " + what) {
                guard !pane.isBusy, pane.clarification == nil, (await assistantRows()) == replies + 1 else { return false }
                return (await text(pane)).contains(WorksheetAIPane.reportNotReadReply)
            }
            try check(dataTraffic() == quiet, what + ": No sends neither the report nor a request")
            if typed != nil {
                try check(pane.input.string.isEmpty, what + ": the reply field clears")
            }
        }
        func answered(_ reply: String, _ what: String) async throws {
            try await wait("The mock did not answer: " + what) {
                guard !pane.isBusy, pane.clarification == nil else { return false }
                return (await text(pane)).contains(reply)
            }
            try check(true, what)
        }
        func runSuggestion(bayesian: String, agreement: String? = nil, for destination: Document) async throws {
            let before = viewer.documents.count
            guard let web = pane.transcript.web else { throw ChatGPTTutor.Failure(message: "The conversation web view is unavailable") }
            try await wait("The newest Bayesian reply did not offer its R script") {
                (try? await web.evaluateJavaScript("""
                    !!document.querySelector('article.assistant:last-of-type details[data-r-block] [data-code=r]')
                    """)) as? Bool == true
            }
            _ = try await web.evaluateJavaScript("""
                (() => {
                    const block = document.querySelector('article.assistant:last-of-type details[data-r-block]');
                    block.open = true; block.querySelector('[data-code=r]').click();
                    return true;
                })()
                """)
            try await wait("Open in R did not present the Bayesian script") {
                guard let doc = viewer.active, let console = doc.rConsolePane else { return false }
                return viewer.documents.count == before + 1 && console.session.state == "ready" && !doc.web.isLoading
            }
            let review = viewer.active!
            fixtures.append(review)
            let console = review.rConsolePane!
            let source = console.sourceText
            let lines = source.components(separatedBy: "\n")
            let expectedAgreement = agreement.map { lines.contains("agreement_level <- 0.\($0)") }
                ?? !lines.contains { $0.hasPrefix("agreement_level") }
            let expectedRun = agreement.map { "\(bayesian)% Bayesian and \($0)% agreement intervals and chart" }
                ?? "\(bayesian)% Bayesian intervals without an agreement chart"
            try check(lines.contains("bayesian_level <- 0.\(bayesian)") && expectedAgreement && !console.hasWorkspace,
                      "the reviewed script sets the levels for \(expectedRun)")
            try await wait("The reviewed Bayesian script did not offer Run") {
                (try? await review.web.evaluateJavaScript("""
                    !!window.StatsDirectRConsole && !!document.querySelector('#run:not(:disabled)')
                    """)) as? Bool == true
            }
            _ = try await review.web.evaluateJavaScript("""
                window.StatsDirectRConsole.setMode('script');
                document.getElementById('run').click();
                """)
            var output = [
                "Credible \(bayesian)%: \(expectedCredible[bayesian]!)",
                "P(mean > 0): 0.9994222",
                "Predictive \(bayesian)%: \(expectedPrediction[bayesian]!)"
            ]
            if let agreement {
                output.append("Agreement \(agreement)%: \(limits[agreement]!)")
                output.append("Mean difference and \(agreement)% limits of agreement")
            }
            let expectedPlot = agreement == nil ? "!document.querySelector('figure.plot')" : """
                Array.from(document.querySelectorAll('figure.plot img')).some(image => image.complete && image.naturalWidth > 0)
                """
            try await wait("R did not return \(expectedRun)") {
                guard console.session.state == "ready", console.hasWorkspace, output.allSatisfy(console.outputText.contains),
                      !console.outputText.contains("Error") else { return false }
                if agreement == nil, console.outputText.contains("Agreement ") { return false }
                return (try? await review.web.evaluateJavaScript(expectedPlot)) as? Bool == true
            }
            try check(console.sourceText == source, "R ran the unchanged script with \(expectedRun)")
            viewer.remove(review)
            viewer.tabs.selectTabViewItem(destination.item)
            try await wait("The document did not return in front for the same conversation") {
                viewer.active === destination && pane.workbookID == workbook.id && !pane.isBusy
            }
        }
        func reviseBayesianLevel(_ report: Document, original: String) async throws {
            let replies = await assistantRows()
            send(override)
            try await answered("Use the requested 90% credible interval and the report’s \(original)% limits of agreement.",
                               "the 90% follow-up keeps the approved report’s \(original)% agreement level without a new permission question")
            let after = await assistantRows()
            try check(after == replies + 1, "the 90% question gets one new reply in the same conversation")
            try await runSuggestion(bayesian: "90", agreement: original, for: report)
        }
        func followUp(_ report: Document, original: String) async throws {
            try await runSuggestion(bayesian: original, agreement: original, for: report)
            try await reviseBayesianLevel(report, original: original)
            send("Show me another Bayesian alternative to this result.")
            try await answered("Earlier Bayesian script using a single level.",
                               "the mock provides a legacy \(original)% answer with one level for all intervals")
            try await reviseBayesianLevel(report, original: original)
        }

        func runGuidedPairedAgreement(into destination: Document) async throws {
            // The new report opens in front; the question about the selection is asked with the worksheet in front again.
            viewer.tabs.selectTabViewItem(workbook.item)
            try await select(workbook, "selectColumns([[0,2]])", "Selection: Parametric!A:B")
            try await wait("The worksheet was not in front for the card") { viewer.active === workbook }
            send("FIXTURE_PAIRED_A")
            _ = try await waitCard("paired-interval", ["Local check found 9 complete pairs."], "The card did not check the Example's nine pairs")
            try click("normal")
            _ = try await offered("Paired Student t test")
            let opened = viewer.documents.count
            pane.continueAnalysis()
            try await wait("Continue did not open the paired t test") {
                viewer.documents.count == opened + 1 && viewer.active?.kind == "operation" && viewer.active?.operationName == "TPaired"
            }
            let operation = viewer.active!
            fixtures.append(operation)
            try await runPairedAgreement(operation, into: destination, entries: 1)
            let interpret = "May I read the report “\(destination.title)” and interpret the results?"
            try await wait("StatsDirect did not offer to interpret the paired t test: card \(String(describing: pane.clarification?.card.question))") {
                pane.clarification?.card.reportID == destination.id && pane.clarification?.card.question == interpret && viewer.active === destination
            }
        }

        // W4: the selected worksheet columns start a standalone 95% analysis even with a 99% report default.
        level("99")
        try await select(workbook, "selectColumns([[0,2]])", "Selection: Parametric!A:B")
        try await wait("The Example worksheet was not in front for W4") { viewer.active === workbook }
        send("Show me a Bayesian analysis of the paired differences in the selected columns.")
        try await answered("I use PEFR Before minus PEFR After and a 95% credible interval.",
                           "W4: the standalone answer names both columns in left-minus-right order and uses 95%")
        try await runSuggestion(bayesian: "95", for: workbook)
        for answer in ["yes", "no"] {
            try await sendOrdinaryAnswer(answer, "no card, typed " + answer)
        }

        // A3 exactly: a 99% paired t with agreement, run from AI Assist's card through Continue; StatsDirect's offer to
        // interpret it is showing and not taken, and the question is typed instead. The live reply read the selection and gave a
        // 95% interval (walkthrough of 5 December 2026).
        let a3 = report("A3")
        try await runGuidedPairedAgreement(into: a3)
        try await shows(a3, ["99% CI = " + intervals["99"]!, "99% Limits of agreement = " + limits["99"]!])
        try expect([("99", "99")])
        try await ask(question, a3, "A3: the question typed while the offer to interpret the 99% result shows")
        for nearMiss in ["Yes please.", "yes please", "Yes. Please", " Y ", "yes!"] {
            try await sendOrdinaryAnswer(nearMiss, "report card, typed " + nearMiss.trimmingCharacters(in: .whitespaces),
                                         offersReport: true)
            try await ask(question, a3, "A3 after ordinary chat, still unapproved")
        }
        for answer in ["yes", "no"] {
            viewer.tabs.selectTabViewItem(workbook.item)
            try await wait("The worksheet did not return in front") { viewer.active === workbook }
            // The confirmation of a method chosen from the list takes the place of the question about the report, as on Windows
            // (ScriptAIPane.BrowseWorksheetMethods): no Yes typed after it can allow the report to be read.
            pane.prepareAnalysis("TPaired")
            try await wait("The analysis offer did not take the report card's place") {
                pane.offer != nil && pane.clarification == nil && pane.guidance.isHidden
            }
            // Try Yes with the report in front. No is tried with the worksheet in front.
            if answer == "yes" { viewer.tabs.selectTabViewItem(a3.item) }
            try await wait("The report card came back under the offer") {
                viewer.active === (answer == "yes" ? a3 : workbook) && pane.offer != nil
                    && pane.clarification == nil && pane.guidance.isHidden
            }
            try await sendOrdinaryAnswer(answer, "analysis offer in the report card's place, typed " + answer, offersReport: answer == "yes")
            try check(!(await text(pane)).contains(WorksheetAIPane.reportNotReadReply),
                      "typing " + answer + " under an analysis offer adds no local report refusal")
            viewer.tabs.selectTabViewItem(a3.item)
            try await wait("The unapproved report was not in front") { viewer.active === a3 }
            try await ask(question, a3, "A3 after the analysis offer, still unapproved")
        }
        try await refuse("A3, typed No with full stops", typed: " \t nO..\n")
        try await ask(question, a3, "A3 asked again")
        let permission = pane.guidanceToken
        // Stop the mock process to model a pane with no account and a report card already in view.
        viewer.chatGPTTutor.shutdown()
        let whileDisconnected = dataTraffic()
        send(" YES. ")
        try await wait("Typed Yes without an account did not keep its draft and permission card") {
            viewer.chatGPTTutor.account == nil && !pane.isBusy && pane.guidanceToken == permission
                && pane.clarification?.card.reportID == a3.id && pane.input.string == " YES. "
                && label("worksheet-ai-notice") == "Choose Use my AI… first."
        }
        try check(dataTraffic() == whileDisconnected, "typed Yes without an account keeps the card and draft and sends nothing")
        // The Yes button without an account keeps them too, and opens the sign-in (Windows ScriptAIPane.SendQuestionAsync).
        let lists = requested("model/list"), allowances = requested("account/rateLimits/read")
        try answerReport("yes")
        try await wait("Yes clicked without an account did not open AI Options and keep its card") {
            viewer.aiOptions.window.isVisible && pane.clarification?.card.reportID == a3.id && pane.input.string == " YES. "
        }
        try await wait("AI Options did not read the model list and the allowance once the saved account was back, after Yes") {
            viewer.chatGPTTutor.account != nil && requested("model/list") > lists && requested("account/rateLimits/read") > allowances
        }
        viewer.aiOptions.window.performClose(nil)
        try await wait("AI Options did not close after Yes, or the saved account was not checked") {
            !viewer.aiOptions.window.isVisible && !viewer.openingTutorConnection
                && viewer.chatGPTTutor.account != nil && !viewer.chatGPTTutor.isCheckingAccount
        }
        try check(dataTraffic() == whileDisconnected && pane.clarification?.card.reportID == a3.id && pane.input.string == " YES. ",
                  "Yes clicked without an account keeps the card and the draft, opens AI Options and sends nothing")
        try await viewer.chatGPTTutor.refreshAccount()
        try check(viewer.chatGPTTutor.account != nil && pane.input.string == " YES. ",
                  "the mock account reconnects and the approval draft is still ready")
        let sent = dataTraffic().count
        pane.send()
        try check(pane.clarification == nil && pane.input.string.isEmpty && pane.isBusy,
                  "the retained typed Yes retires the permission card and clears the reply field when it can send")
        send("YeS..")
        try check(pane.input.string == "YeS..", "a second typed Yes while replying stays in the reply field")
        try await answered("Verified 99% paired interval and 99% agreement from the approved report.",
                           "A3: typed YES. resumes the original question with the approved 99% result")
        let traffic = dataTraffic().dropFirst(sent)
        let starts = traffic.filter {
            let request = (try? JSONSerialization.jsonObject(with: Data($0.utf8))) as? [String: Any]
            return request?["method"] as? String == "turn/start"
        }
        try check(starts.count == 1, "two successive typed Yes answers start only one reply")
        let transcript = await text(pane)
        try check(transcript.contains("Yes, read the report.") && !transcript.contains("YES.") && !transcript.contains("YeS..")
                    && !traffic.contains(where: { $0.contains("YES.") || $0.contains("YeS..") }),
                  "the typed words are neither sent nor shown in the conversation, which uses the button's acknowledgement")
        try check(!requestLines().joined(separator: "\n").contains(a3.title), "A3: no request carries the report's title")
        try await followUp(a3, original: "99")

        let interpretation = report("Interpretation")
        try await runGuidedPairedAgreement(into: interpretation)
        try expect([("99", "99")])
        // Revised after the offer: Yes reads the report as it now stands, as on Windows. Only Microsoft Copilot and Google Gemini,
        // which are sent a copy of the result, hold their Yes to the version shown.
        guard let offered = interpretation.reportEntries?.last else { throw ChatGPTTutor.Failure(message: "The interpretation report has no result") }
        let revision = interpretation.reportRevision
        viewer.updateReportText(interpretation, id: offered.id, html: offered.body + "<p>Added after the offer</p>", refresh: true)
        try await wait("The revised report lost its offer to interpret") {
            interpretation.reportRevision > revision && !pane.isBusy && pane.clarification?.card.reportID == interpretation.id
                && pane.clarification?.card.reportRead?.revision == nil
        }
        send("yes")
        try await answered("Interpreted the paired t result after typed Yes.",
                           "typed Yes on the interpretation offer sends its interpretation request and reads the approved result")
        try check(pane.input.string.isEmpty, "accepting the interpretation offer clears the reply field")

        // The other levels, each in a report of its own not yet allowed: No sends nothing; Yes gives the result's own level.
        var reports: [String: Document] = [:]
        for percent in ["90", "95"] {
            level(percent)
            let made = report(percent + "%")
            reports[percent] = made
            fixtures.append(try await runExamplePairedAgreement(workbook, into: made, entries: 1))
            try await shows(made, ["\(percent)% CI = " + intervals[percent]!, "\(percent)% Limits of agreement = " + limits[percent]!])
            try expect([(percent, percent)])
            try await ask(question, made, "the \(percent)% report")
            try await refuse("the \(percent)% report", typed: percent == "90" ? "no" : nil)
            try await ask(question, made, "the \(percent)% report asked again")
            if percent == "95", let result = made.reportEntries?.last {
                for typed in [true, false] {
                    let quiet = dataTraffic()
                    viewer.updateReportText(made, id: result.id, html: result.body + "<p>Test revision</p>", refresh: true)
                    if typed { send("yes") }
                    else { try answerReport("yes") }
                    try await wait("The changed report’s old permission card did not retire") {
                        !pane.isBusy && pane.clarification == nil
                            && label("worksheet-ai-notice") == "The report or its sharing changed. Bring the report to the front and send your question again."
                    }
                    try check(pane.input.string.isEmpty && dataTraffic() == quiet,
                              "\(typed ? "typed" : "clicked") Yes for an earlier report revision sends no request or report")
                    viewer.updateReportText(made, id: result.id, html: nil, refresh: true)
                    try await shows(made, ["95% CI = " + intervals["95"]!])
                    try await ask(question, made, "the 95% report after the stale Yes")
                }
            }
            try answerReport("yes")
            try await answered("Verified \(percent)% paired interval and \(percent)% agreement from the approved report.",
                               "after Yes the read \(percent)% result gives its level, \(percent)")
            if percent == "95" { try await followUp(made, original: percent) }
        }

        // A re-run at 99% in the allowed 95% report: each result gives its own level, the newer first; no question is asked.
        level("99")
        let allowed = reports["95"]!
        viewer.tabs.selectTabViewItem(allowed.item)
        fixtures.append(try await runExamplePairedAgreement(workbook, into: allowed, entries: 2))
        try await shows(allowed, ["99% CI = " + intervals["99"]!, "95% CI = " + intervals["95"]!])
        try expect([("99", "99"), ("95", "95")])
        send(question)
        try await answered("Verified 99% paired interval and 99% agreement from the approved report, ahead of the earlier 95% result.",
                           "a later 99% result in the allowed 95% report gives its own level, ahead of the earlier result's")

        // A requested 90% credible interval, asked of a 99% report not yet allowed: the same question first, and the read keeps
        // the result's own levels beside the request.
        let report99 = report("99%")
        let run99 = try await runExamplePairedAgreement(workbook, into: report99, entries: 1)
        fixtures.append(run99)
        try await shows(report99, ["99% CI = " + intervals["99"]!, "99% Limits of agreement = " + limits["99"]!])
        guard let latest = report99.reportEntries?.last else { throw ChatGPTTutor.Failure(message: "The 99% paired result is unavailable") }
        try expect([("99", "99")])
        try await ask(override, report99, "a requested 90% credible interval over the 99% report")
        try answerReport("yes")
        try await answered("Use the requested 90% credible interval and the report’s 99% limits of agreement.",
                           "a requested 90% credible interval reaches the mock with the read result's own 99% level")

        // Windows' fixtures: a mean interval at one level and agreement at another. The level is the mean interval's, read from
        // what is displayed, not from the run record (a 99% run's, kept with each). A 99.9% mean interval must reach the mock
        // in the tool result's own text as the decimal 99.9, not 99.900000000000006.
        for (ci, loa) in [("95", "99"), ("99", "95"), ("99.9", "95")] {
            let mixed = report("\(ci)% mean and \(loa)% agreement")
            viewer.appendReport(ReportEntry(id: UUID().uuidString, title: "Paired Student t test", operation: "TPaired",
                body: "<p>Mean of differences = 56.111111 (n = 9)</p><p>\(ci)% CI = \(intervals[ci]!)</p><p>\(loa)% Limits of agreement = \(limits[loa]!)</p>",
                record: latest.record), to: mixed)
            try await shows(mixed, ["\(ci)% CI = " + intervals[ci]!, "\(loa)% Limits of agreement = " + limits[loa]!])
            try expect([(ci, loa)])
            try await ask(question, mixed, "Windows' result with a \(ci)% mean interval and \(loa)% agreement")
            try answerReport("yes")
            try await answered("Verified \(ci)% paired interval and \(loa)% agreement from the approved report.",
                               "a \(ci)% mean interval beside \(loa)% agreement gives \(ci)")
        }

        // No mean interval row: no level, whatever the run record or the analysis settings say, and the mock asks.
        let limitsOnly = report("Limits Only")
        viewer.appendReport(ReportEntry(id: UUID().uuidString, title: latest.title, operation: "TPaired",
            body: "<p>Mean of differences = 56.111111</p><p>99% Limits of agreement = -31.915236 to 144.137458</p>",
            record: latest.record), to: limitsOnly)
        try await shows(limitsOnly, ["99% Limits of agreement = " + limits["99"]!])
        try expect([(nil, "99")])
        try await ask(question, limitsOnly, "a paired result with no mean interval row")
        try answerReport("yes")
        try await answered("What level should I use for the mean credible interval?",
                           "a read result with no mean interval row has no level, despite its 99% record and the 99% setting")

        // A report is drawn again whenever a result is added to it, and StatsDirect's offer to interpret the new result can
        // be answered in that moment: the level is waited for, not lost.
        viewer.renderReport(limitsOnly)
        let drawing = limitsOnly.web.isLoading
        let whileDrawing = await AIQuestionNotes.forReport(limitsOnly, viewer: viewer, workbook: workbook)
        try check(drawing && whileDrawing.contains(AIQuestionNotes.agreementLevel(NSDecimalNumber(string: "99"))),
                  "a question sent while the allowed report is being drawn again still carries the displayed level of its limits of agreement")
        try check(!whileDrawing.contains(where: { $0.hasPrefix("For this result: the displayed confidence interval for the mean difference") }),
                  "a paired result that displays no interval for the mean gives the question no mean level line")
        // Windows 5.3.36 (QuestionLines.ForResult, e8ab4490): a result that displays one interval for the mean has the
        // question name its level, after the direction and before the agreement level.
        let both99 = await AIQuestionNotes.forReport(report99, viewer: viewer, workbook: workbook)
        try check(Array(both99.prefix(4)) == [AIQuestionNotes.reportAgreementIncluded, AIQuestionNotes.pairedDirectionAbove,
                                              AIQuestionNotes.meanLevel(NSDecimalNumber(string: "99")), AIQuestionNotes.agreementLevel(NSDecimalNumber(string: "99"))],
                  "the worksheet question names the 99% level of the mean's interval and then the 99% agreement level (\(both99.count) lines)")
    }

    /// The live 1.1.23 failure, replayed through the real grid, mock provider, WebKit and R handoff.
    /// The model deliberately gives no warning of a subset, even after it has read both snapshots.
    func worksheetCoverage(_ workbook: Document, runR: Bool) async throws {
        let notice = "This snapshot covers only A2:B6. Data in these columns span rows 2 to 10."
        func clickOpen() async throws {
            _ = try await pane.transcript.web.evaluateJavaScript("""
                (() => {
                    const code = document.querySelector('article.assistant:last-of-type details[data-r-block]');
                    code.open = true;
                    code.querySelector('[data-code=r]').click();
                    return true;
                })()
                """)
        }
        func choose(_ title: String) async throws {
            func action() -> NSButton? {
                guard let view = viewer.window.attachedSheet?.contentView else { return nil }
                return views(NSButton.self, in: view).first { $0.title == title && $0.isEnabled }
            }
            try await wait("Missing partial-data decision: " + title) { action() != nil }
            try check(viewer.active === workbook, "a partial read cannot open a script before the decision")
            action()?.performClick(nil)
            try await wait("Partial-data decision stayed open") { viewer.window.attachedSheet == nil }
        }
        /// Return or Escape as a person presses it on the question: posted to the app's queue, so the app's own key handling
        /// (the default button and the Escape monitor) meets it. Cancel must be the highlighted default and take both keys.
        func declineByKey(_ code: UInt16, _ key: String, _ label: String) async throws {
            try await wait("Missing partial-data decision before " + label) { viewer.window.attachedSheet != nil }
            guard let sheet = viewer.window.attachedSheet, let content = sheet.contentView else { return }
            let buttons = views(NSButton.self, in: content)
            let cancel = buttons.first { $0.title == "Cancel" }
            let open = buttons.first { $0.title == "Open subset in R" }
            try check(cancel?.keyEquivalent == "\r" && open?.keyEquivalent == "",
                      "Cancel is the highlighted default of the partial-data decision; Open subset in R has no key")
            let documents = viewer.documents.count
            viewer.window.makeKeyAndOrderFront(nil)
            NSApp.activate(ignoringOtherApps: true)
            try await wait("The partial-data decision did not become key before " + label) { sheet.isKeyWindow }
            for type in [NSEvent.EventType.keyDown, .keyUp] {
                if let event = NSEvent.keyEvent(with: type, location: .zero, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                                windowNumber: sheet.windowNumber, context: nil, characters: key,
                                                charactersIgnoringModifiers: key, isARepeat: false, keyCode: code) {
                    NSApp.postEvent(event, atStart: false)
                }
            }
            try await wait(label + " left the partial-data decision open") { viewer.window.attachedSheet == nil }
            try await Task.sleep(for: .milliseconds(300))
            try check(viewer.active === workbook && viewer.documents.count == documents,
                      label + " cancels the partial-data decision: the workbook stays in front and nothing opens or runs")
        }
        for name in ["PEFR_PREVIEW", "PEFR_OLD_BINDING", "PEFR_RETRY", "PEFR_COLUMNS", "PEFR_SELECTED", "PEFR_ALL"] {
            let subset = name == "PEFR_PREVIEW" || name == "PEFR_OLD_BINDING" || name == "PEFR_SELECTED"
            if name == "PEFR_COLUMNS" {
                try await select(workbook, "selectColumns([[0,2]])", "Selection: Parametric!A:B")
            } else if name == "PEFR_SELECTED" {
                try await select(workbook, "selectCells({x:0,y:1,width:2,height:5})", "Selection: Parametric!A2:B6")
            }
            switch name {
            case "PEFR_SELECTED": pane.input.string = "Give me R code for the paired t test of PEFR Before and PEFR After using only the rows I have selected."
            case "PEFR_ALL": pane.input.string = "Use all nine pairs for the paired t test of PEFR Before and PEFR After."
            default: pane.input.string = name
            }
            pane.send()
            try await wait("PEFR coverage reply did not finish for " + name) {
                guard !pane.isBusy else { return false }
                return (try? await pane.transcript.web.evaluateJavaScript("""
                    (() => { const row = document.querySelector('article.assistant:last-of-type');
                      return !!row?.innerText.includes('Check \(name) finished.') &&
                        !!row.querySelector('details[data-r-block]:not([open]) [data-code=r]:enabled');
                    })()
                    """)) as? Bool == true
            }
            let visible = try await pane.transcript.web.evaluateJavaScript("""
                document.querySelector('article.assistant:last-of-type .worksheet-subset')?.innerText ?? ''
                """) as? String
            let receipt = await lastReceipt()
            try check(visible == (subset ? notice : "") &&
                      receipt.lines.count == (["PEFR_RETRY", "PEFR_OLD_BINDING"].contains(name) ? 2 : 1)
                      && receipt.lines.contains { $0.contains(subset ? "A2:B6" : "A2:B10") },
                      name + " exposes the bound rows with the code folded and retains all delivered reads")
            try await clickOpen()
            if name == "PEFR_OLD_BINDING" || name == "PEFR_PREVIEW" {
                if name == "PEFR_OLD_BINDING" {
                    try await declineByKey(36, "\r", "Return")
                    try await clickOpen()
                    try await declineByKey(53, "\u{1b}", "Escape")
                    try await clickOpen()
                }
                try await choose("Cancel")
                try check(viewer.active === workbook, name + " Cancel keeps the workbook in front")
                if name == "PEFR_OLD_BINDING" { continue }
                try await clickOpen()
                try await choose("Open subset in R")
            }
            try await wait("No reviewable R code for " + name) {
                guard let doc = viewer.active, let console = doc.rConsolePane, !doc.web.isLoading else { return false }
                return console.session.state == "ready" && console.sourceText.contains("t.test(")
            }
            let review = viewer.active!, console = review.rConsolePane!
            let code = console.sourceText
            try check(code.contains("# " + notice) == subset && !console.hasWorkspace &&
                      code.contains(subset ? "c(312, 242, 340, 388, 296)" : "c(312, 242, 340, 388, 296, 254, 391, 402, 290)") &&
                      code.components(separatedBy: " <- setNames(list(").count == 2,
                      name + " exports only the correct frozen data, with the scope in R for a subset")
            if runR {
                _ = try await review.web.evaluateJavaScript("""
                    window.StatsDirectRConsole.setMode('script'); document.getElementById('run').click(); true
                    """)
                try await wait("R did not reproduce PEFR for " + name) {
                    console.session.state == "ready" && console.hasWorkspace &&
                    console.outputText.contains(subset ? "62.6" : "56.111") &&
                    console.outputText.contains(subset ? "df = 4" : "df = 8") &&
                    console.outputText.contains(subset ? "0.01922" : "0.001156")
                }
                try check(!console.outputText.contains("Error"), name + " runs unchanged in R with the expected n, difference and P")
            }
            viewer.remove(review)
            viewer.tabs.selectTabViewItem(workbook.item)
            try await wait("AI Assist lost the original worksheet") { viewer.active === workbook && pane.workbookID == workbook.id }
        }
        try await checkSelectionScope(workbook)
        try await checkUnavailableResults()
        try await checkHiddenCells()
        viewer.tabs.selectTabViewItem(workbook.item)
        try await wait("AI Assist did not return to the original worksheet") { viewer.active === workbook && pane.workbookID == workbook.id }
        try await grid(workbook, "statsDirectGrid.clearSelection()")
        try await wait("The coverage fixture left a selection") { pane.selectionLabel.isHidden }
    }

    // A2:B6 is selected. Simulate a provider bypassing the default read, before it
    // has any values. Every refusal must leave both the R input and receipt empty.
    func checkSelectionScope(_ workbook: Document) async throws {
        let wide: [String:Any] = ["documentId":workbook.id, "columns":[0,1], "firstRow":1, "lastRow":10]
        func make(_ question: String) async throws -> ScriptAIContext {
            let context = ScriptAIContext(viewer: viewer, script: nil, workbook: workbook, usesSessionConsent: false,
                                          worksheetAssist: true, automaticExample: true) { true }
            try await context.prepareWorksheetRead(for: question)
            return context
        }
        func refused(_ context: ScriptAIContext, _ name: String, _ args: [String:Any],
                     _ reason: String, _ what: String) async throws {
            do { _ = try await context.call(name, args) }
            catch let error as ChatGPTTutor.Failure {
                try check(error.message.contains(reason) && context.rData.isEmpty && context.reads.isEmpty, what)
                return
            }
            throw ChatGPTTutor.Failure(message: "Unexpectedly allowed: " + what)
        }
        for question in ["Compare PEFR before and after.", "Use all five pairs.", "Use all 5 pairs.",
                         "Use all the selected pairs.", "Only these rows, not all nine pairs."] {
            let scoped = try await make(question)
            try await refused(scoped, "statsdirect_read_data", wide, "rows 2 to 6", "wider first request refused for " + question)
        }
        let scoped = try await make("Use only my selection.")
        let neutral = try await make("Compare PEFR before and after.")
        try await refused(neutral, "statsdirect_read_data", ["documentId":workbook.id, "columns":[2]], "selected cells",
                          "a bounded selection also protects its columns without a selection keyword")
        var spoof = wide
        spoof["allRows"] = true
        try await refused(scoped, "statsdirect_read_data", spoof, "does not allow", "a tool cannot grant itself all rows")
        var headed = wide
        headed["lastRow"] = 6
        let five = try await scoped.call("statsdirect_read_data", headed)
        try check(five["rowCount"] as? Int == 5 && five["firstRow"] as? Int == 2 && five["headingsOmitted"] != nil,
                  "requesting headings with the selected five rows sends exactly five observations")
        try check(five["headerRow"] as? Bool == true && five["columnTitles"] == nil,
                  "a Worksheet AI Assist read whose columns all have headings has no sentence about titles")
        let full = try await make("Please use all rows.")
        let nine = try await full.call("statsdirect_read_data", wide)
        try check(nine["rowCount"] as? Int == 9, "an explicit full-data question can still read all nine pairs")
        try await select(workbook, "selectCells({x:0,y:1,width:2,height:9})", "Selection: Parametric!A2:B10")
        try await refused(scoped, "statsdirect_workspace", [:], "selection changed", "the metadata cannot silently adopt a changed selection")
        try await refused(scoped, "statsdirect_read_data", ["documentId":workbook.id], "selection changed",
                          "a changed selection cannot retarget the pending read or populate a binding")
    }

    /// Reliability audit A3. Without a workbook session, refuse A4 = B4*2 even if the file saved 30.
    /// The literal rows above it are usable. Entering the same formula on a fresh sheet starts the native
    /// session and verifies the full read.
    func checkUnavailableResults() async throws {
        let book = viewer.newDocument(kind: "grid", title: "STALE_WORKBOOK", url: viewer.root.appendingPathComponent("Grid/index.html"))
        try await wait("the stale-result worksheet") { (try? await book.web.evaluateJavaScript("!!window.statsDirectGrid")) as? Bool == true }
        func shows(_ line: String) async -> Bool { ((try? await book.web.evaluateJavaScript("statsDirectGrid.csvData()")) as? String)?.contains(line) == true }
        func load(_ a4: String?, edit: Bool = false) async throws {
            let fourth = a4 ?? "{col:0,row:3,text:'',kind:'blank'}"
            _ = try await book.web.evaluateJavaScript("statsDirectGrid.applyWorkbook({name:'STALE_WORKBOOK',formulaCount:\(a4 == nil ? 0 : 1),sheets:[{name:'S',rows:6,columns:2,headerRow:true,cells:[{col:0,row:0,text:'Response',kind:'text'},{col:0,row:1,text:'10',kind:'number'},{col:0,row:2,text:'20',kind:'number'},\(fourth),{col:1,row:3,text:'15',kind:'number'}]}]});true")
            if a4 == nil {
                // Use the page's formula-entry path rather than injecting the result or a mock session.
                _ = try await book.web.callAsyncJavaScript("""
                const session = window.statsDirectFormulaSession, w = session.workbook;
                if (!w.sheets[0].store.type([[0, 3, '=B4*2']])) throw Error('A4 was not entered');
                w.changed();
                await session.queue;
                if (session.info?.engine !== 'csharp' || statsDirectGrid.calculationStatus().status !== 'ready')
                    throw Error('A4 was not verified by the formula engine');
                return true;
                """, arguments: [:], in: nil, contentWorld: .page)
                try await wait("the calculated 30 in A4") { await shows("30,15") }
            } else {
                // With no session csvData suppresses a saved value. Wait for the new page before editing it.
                try await wait("the worksheet with B4 = 15") { await shows(",15") }
                if edit {
                    _ = try await book.web.evaluateJavaScript("statsDirectGrid.setCellText({col:1,row:3,text:'50'});true")
                    try await wait("the edit of B4") { await shows(",50") }
                }
            }
        }
        func make() async throws -> ScriptAIContext {
            let context = ScriptAIContext(viewer: viewer, script: nil, workbook: book, usesSessionConsent: false,
                                          worksheetAssist: true, automaticExample: false) { true }
            try await context.prepareWorksheetRead(for: "Please use all rows.")
            return context
        }
        func values(_ read: [String:Any]) -> [String] { ((read["columns"] as? [[String:Any]])?.first?["values"] as? [Any] ?? []).compactMap { $0 as? String } }
        let missing = "{col:0,row:3,text:'',kind:'blank',formula:'B4*2'}", cached = "{col:0,row:3,text:'30',kind:'number',formula:'B4*2'}"
        let explicit: [String:Any] = ["documentId": book.id, "columns": [0], "firstRow": 2, "lastRow": 4]
        let implicit: [String:Any] = ["documentId": book.id, "columns": [0], "firstRow": 2]
        let cases: [(String, Bool, [String:Any], String)] = [(missing, false, explicit, "A2:A4 with A4's result never saved"),
            (missing, false, implicit, "rows from 2 with no last row and A4's result never saved"),
            (cached, false, explicit, "A2:A4 with an unverified saved 30"), (cached, false, implicit, "the unverified saved 30 without a last row"),
            (cached, true, explicit, "A2:A4 after an edit made A4's saved result stale"), (cached, true, implicit, "rows from 2 with no last row after the edit")]
        for (a4, edited, args, what) in cases {
            try await load(a4, edit: edited)
            let context = try await make()
            do { _ = try await context.call("statsdirect_read_data", args) }
            catch let error as ChatGPTTutor.Failure {
                try check(error.message == "Formula results are on hold. The formulas of this workbook are not calculated here. The worksheet was not read."
                          && context.rData.isEmpty && context.reads.isEmpty, "A3: Worksheet AI Assist refuses " + what + " before any R input or receipt (\(error.message))")
                continue
            }
            throw ChatGPTTutor.Failure(message: "A3: Worksheet AI Assist read allowed: " + what)
        }
        try await load(missing)
        let shorter = try await make().call("statsdirect_read_data", ["documentId": book.id, "columns": [0], "firstRow": 2, "lastRow": 3])
        try check(values(shorter) == ["10", "20"] && (shorter["rCode"] as? String)?.contains("c(10, 20)") == true,
                  "A3 control: Worksheet AI Assist reads a deliberately shorter range above the missing result")
        try await load(nil)
        let valid = try await make().call("statsdirect_read_data", implicit)
        try check(values(valid) == ["10", "20", "30"] && (valid["rCode"] as? String)?.contains("c(10, 20, 30)") == true && valid["unavailableCell"] == nil,
                  "A3 control: Worksheet AI Assist reads the verified result with its R binding")
        viewer.remove(book)
    }

    /// Hidden rows and columns are left out of a read and named (Windows 5.4.22; the example is its tests/Learning/HiddenCellChecks.cs): a real
    /// ChatGPT had counted a row that the user could not see.
    func checkHiddenCells() async throws {
        let book = viewer.newDocument(kind: "grid", title: "HIDDEN_WORKBOOK", url: viewer.root.appendingPathComponent("Grid/index.html"))
        try await wait("the worksheet with hidden cells") { (try? await book.web.evaluateJavaScript("!!window.statsDirectGrid")) as? Bool == true }
        let before = [10, 12, 9, 777, 14, 11, 13, 8, 15, 12, 888], after = [12, 13, 12, 1, 15, 14, 15, 9, 18, 15, 2]
        var cells = ["Before", "After", "SECRET HEADING", "Site"].enumerated().map { "{col:\($0.offset),row:0,text:'\($0.element)',kind:'text'}" }
        for i in before.indices {
            cells += [(0, "\(before[i])", "number"), (1, "\(after[i])", "number"), (2, "SECRET \(i)", "text"), (3, "\(i % 2)", "number")]
                .map { "{col:\($0.0),row:\(i + 1),text:'\($0.1)',kind:'\($0.2)'}" }
        }
        _ = try await book.web.evaluateJavaScript("statsDirectGrid.applyWorkbook({name:'HIDDEN_WORKBOOK',sheets:[{name:'Trial',rows:20,columns:6,headerRow:true,hiddenSpans:[{first:4,last:4},{first:11,last:11},{columns:true,first:2,last:2}],cells:[\(cells.joined(separator: ","))]},{name:'SECRET SHEET',rows:5,columns:2,hidden:true,cells:[{col:0,row:0,text:'5',kind:'number'}]}]});true")
        try await wait("the example with hidden cells") { ((try? await book.web.evaluateJavaScript("JSON.stringify(statsDirectGrid.tutorInfo())")) as? String)?.contains("Rows 5 and 12") == true }
        let context = ScriptAIContext(viewer: viewer, script: nil, workbook: book, usesSessionConsent: false, worksheetAssist: true, automaticExample: false) { true }
        try await context.prepareWorksheetRead(for: "Please use all rows.")
        func text(_ value: [String:Any]) throws -> String { String(decoding: try JSONSerialization.data(withJSONObject: value, options: [.sortedKeys, .withoutEscapingSlashes]), as: UTF8.self) }
        let overview = try text(try await context.call("statsdirect_workspace", [:]))
        try check(overview.contains("\"hidden\":\"Rows 5 and 12 and column C are hidden. Reads leave out hidden rows and columns, as StatsDirect's analyses do.\"")
                  && overview.contains("\"Trial\"") && !overview.contains("SECRET"), "the workbook's summary names the hidden rows and columns, and no hidden worksheet or heading")
        let read = try await context.call("statsdirect_read_data", ["documentId": book.id, "sheetIndex": 0, "columns": [0, 1, 2], "firstRow": 2, "lastRow": 12])
        let sent = try text(read), columns = (read["columns"] as? [[String:Any]] ?? []).map { ($0["values"] as? [Any] ?? []).compactMap { $0 as? String }.joined(separator: " ") }
        // The random dataset identifier occurs in both the result and the R code. It can itself contain 777 or 888.
        // Exclude just that complete UUID, and check the whole remaining payload, including the R code.
        guard let id = read["datasetId"] as? String, UUID(uuidString: id) != nil else { return try check(false, "the worksheet read has a dataset identifier") }
        func excludesHidden(_ payload: String, _ identifier: String) -> Bool {
            let body = payload.replacingOccurrences(of: identifier, with: "<dataset>")
            return !["SECRET", "777", "888", "hiddenRowNames"].contains(where: body.contains)
        }
        let probe = "77788800-0000-4000-8000-000000000000"
        let replay = sent.replacingOccurrences(of: id, with: probe)
        try check(excludesHidden(replay, probe) && !excludesHidden(replay + "777", probe) && !excludesHidden(replay + "888", probe),
                  "hidden-cell checks distinguish the dataset identifier from hidden values")
        try check(columns == ["10 12 9 14 11 13 8 15 12", "12 13 12 15 14 15 9 18 15"] && excludesHidden(sent, id),
                  "hidden rows and a hidden column are not read, not even when they are asked for: \(columns)")
        let left = "Rows 5 and 12 and column C are hidden in the worksheet and left out, as in StatsDirect's analyses."
        try check(read["hiddenLeftOut"] as? String == left && read["worksheetRows"] as? String == "2-4, 6-11" && read["firstRow"] as? Int == 2 && read["lastRow"] as? Int == 11
                  && read["blankRowsOmitted"] as? String == "Rows 12 to 12 are blank or hidden in every requested column and were left out.",
                  "what was left out is named, and the rows of the values are given")
        let code = read["rCode"] as? String ?? ""
        try check(code.hasPrefix("# " + left + "\n") && code.contains("c(10, 12, 9, 14, 11, 13, 8, 15, 12)"), "the R data hold the same rows and say what is not among them")
        context.delivered("statsdirect_read_data", read)
        try check(context.reads.first?.ranges == ["A1:B1 (headings)", "A2:B11 (without hidden row 5)"] && context.reads.first?.partial == true,
                  "Data used says so too: \(context.reads.first?.line ?? "nothing")")
        for (arguments, message) in [(["columns": [2]], "Column C is hidden, and hidden columns are not read."), (["columns": [0], "firstRow": 5, "lastRow": 5], "Row 5 is hidden, and hidden rows are not read."),
                                     (["sheetIndex": 1, "columns": [0]], "That worksheet is hidden.")] as [([String:Any], String)] {
            var refusal = ""
            do { _ = try await context.call("statsdirect_read_data", arguments.merging(["documentId": book.id]) { $1 }) } catch { refusal = viewer.javaScriptMessage(error) }
            try check(refusal.contains(message) && !refusal.contains("SECRET"), "a read of hidden cells alone is refused with their place and the next step: \(refusal)")
        }
        // The analysis of a report used a row that is hidden now, and a read would leave it out: as on Windows (ReportSourceRange.Note),
        // the question does not name its range. The workbook has a place of its own, since hiding rows ends an agreement to share.
        let path = "/HIDDEN_WORKBOOK.xlsx"
        book.workbookSourceURL = URL(fileURLWithPath: path)
        try await wait("the names of the worksheets") { book.aiWorksheet?.sheetNames.contains("Trial") == true }
        func named(_ last: Int) async throws -> String? {
            let columns: [[String:Any]] = [1, 2].map { ["column": $0, "rows": [1, last], "hasTitle": true] }
            let input: [String:Any] = ["kind": "frame", "path": path, "sheet": "Trial", "columns": columns]
            let record = String(decoding: try JSONSerialization.data(withJSONObject: ["inputs": [input]]), as: UTF8.self)
            return await AIQuestionNotes.dataSource(record: record, in: book)
        }
        let shown = try await named(4), hidden = try await named(6)
        try check(shown?.contains("columns A and B, rows 2 to 4") == true && hidden == nil,
                  "the range of a report's analysis is named only while none of its rows is hidden: \(shown ?? "nothing")")
        viewer.remove(book)
    }

    /// A user-approved report can legitimately analyse fewer than all rows. Exercise
    /// the range validation with the real open workbook and a synthetic run record.
    func reportSubsetCoverage(_ workbook: Document, report: Document) async throws {
        let context = ScriptAIContext(viewer: viewer, script: nil, workbook: workbook, usesSessionConsent: false,
                                      worksheetAssist: true, worksheetReport: report, worksheetReportAllowed: { _ in true }) { true }
        let pointers: [[String:Any]] = [1, 2].map { ["column": $0, "rows": [1, 6], "hasTitle": true] }
        let frame: [String:Any] = ["kind": "frame", "path": workbook.workbookSourceURL?.path ?? "",
                                    "sheet": "Parametric", "columns": pointers]
        let record = String(decoding: try JSONSerialization.data(withJSONObject: ["inputs": [frame]]), as: UTF8.self)
        func read(_ last: Int, _ columns: [Int] = [0,1]) async throws -> String {
            let data = try await context.call("statsdirect_read_data", ["documentId": workbook.id, "sheetIndex": 0,
                                                                        "columns": columns, "firstRow": 2, "lastRow": last])
            context.delivered("statsdirect_read_data", data)
            return data["datasetId"] as? String ?? "missing"
        }
        func reply(_ code: String) -> [String:String] {
            var row = ["text": "~~~r\n\(code)\n~~~"]
            context.attachWorksheetInputs(to: &row)
            return row
        }
        let prior = try await read(6)
        try check(reply(".statsdirect_data[['\(prior)']]")["checkSubset"] == "true",
                  "a report in front without a verified range cannot exempt a partial read")
        let note = await AIQuestionNotes.dataSource(record: record, in: workbook) { context.reportRange = $0 }
        let selected = try await read(6)
        let matched = reply("d <- .statsdirect_data [[ '\(selected)' ]]")
        try check(note?.contains("columns A and B, rows 2 to 6") == true && viewer.active === report &&
                  matched["subsetNotice"] != nil && matched["checkSubset"] == nil && matched["rData"]?.contains(prior) == false,
                  "the approved report's exact rows excluding headings stay visible without a second permission")
        let reversed = try await read(6, [1,0]), shorter = try await read(5)
        try check([reversed, shorter].allSatisfy { reply(".statsdirect_data[[\"\($0)\"]]")["checkSubset"] == "true" },
                  "a different column order or shorter read cannot reuse the report range")
        let full = try await read(10)
        let literal = reply("# .statsdirect_data[['\(prior)']]\nprint(\".statsdirect_data[['\(prior)']]\")\nd <- .statsdirect_data[['\(full)']]")
        try check(literal["subsetNotice"] == nil && literal["rData"]?.contains(prior) == false &&
                  literal["rData"]?.contains(full) == true,
                  "comments and strings mentioning a preview do not override a full executable binding")
        // A miscopied key names the snapshot it means (Windows 5.4.13, AttachWorksheetReads).
        let slipped = String(full.dropLast())
        let oneRight = reply("a <- .statsdirect_data[['\(shorter)']]\nb <- .statsdirect_data[[\"\(slipped)\"]]")
        let keepsBoth: Bool = oneRight["rData"]?.contains(shorter) == true && oneRight["rData"]?.contains(full) == true
        try check(keepsBoth && oneRight["rData"]?.contains(prior) == false && oneRight["rData"]?.contains(reversed) == false,
                  "a reply whose code names one read correctly and miscopies the key of another keeps both snapshots and no other")
        let oneSlip = reply("b <- .statsdirect_data[[\"\(slipped)\"]]")
        let keepsMeant: Bool = oneSlip["rData"]?.contains(full) == true && oneSlip["rData"]?.contains(shorter) == false
        try check(keepsMeant && oneSlip["rData"]?.contains(prior) == false && oneSlip["text"]?.contains(slipped + "\"") == true,
                  "a reply whose code miscopies the key of one read keeps only the snapshot that the code means, and its text is unchanged")
        let dynamic = reply("a <- .statsdirect_data[[key]]\nb <- .statsdirect_data[['\(full)']]")
        try check(dynamic["checkSubset"] == "true" && dynamic["rData"]?.contains(prior) == true &&
                  dynamic["rData"]?.contains(full) == true,
                  "a literal full read cannot hide another, ambiguous snapshot lookup")
        // A smaller, unrelated selection underneath the report cannot defeat
        // reproduction of the approved range, or authorise a larger one.
        try await grid(workbook, "statsDirectGrid.selectCells({x:0,y:2,width:2,height:2})")
        try await context.prepareWorksheetRead(for: "Reproduce the reported result.")
        let allowed = try await read(6)
        try check(reply(".statsdirect_data[['\(allowed)']]")["checkSubset"] == nil,
                  "the exact approved report rows still work over an unrelated worksheet selection")
        let beyond = try? await read(10)
        try check(beyond == nil, "an approved five-row report cannot authorise a nine-row read")
        try await grid(workbook, "statsDirectGrid.clearSelection()")
    }

    func reportResults(_ previous: Document, pairedROnly: Bool = false) async throws {
        let workbook = try await openSharedExample()
        var fixtures = [workbook]
        defer {
            if !pairedROnly {
                for doc in fixtures.reversed() where viewer.documents.contains(where: { $0 === doc }) { viewer.remove(doc) }
                returnTo(previous)
            }
        }
        let decoy = viewer.makeReport()
        // The reports' titles are marked: StatsDirect's question names the report on its card, and no request may carry it.
        decoy.title = "QZREPORTTITLE Decoy"
        fixtures.append(decoy)
        let other = ReportEntry(id: UUID().uuidString, title: "Another result", operation: "TPaired",
                                body: "<p>PRIVATE_OTHER_REPORT_VALUE</p>", record: nil)
        viewer.appendReport(other, to: decoy)

        func start(_ marker: String) {
            pane.input.string = marker
            pane.send()
        }
        func awaitReply(_ expected: String) async throws {
            try await wait("The report results request did not finish: " + expected) {
                guard !pane.isBusy else { return false }
                return (await text(pane)).contains(expected)
            }
        }
        func waitForReport(_ report: Document, entries: Int) async throws {
            try await wait("The report's result blocks did not render") {
                guard viewer.active === report, !report.web.isLoading else { return false }
                let count = try? await report.web.evaluateJavaScript(
                    "document.querySelectorAll('#report-results > article.report-entry').length")
                return count as? Int == entries
            }
        }

        func sentNothingOfReports() -> Bool {
            let sent = requestLines().joined(separator: "\n")
            return !sent.contains("QZREPORTTITLE") && !sent.contains("PRIVATE_OTHER_REPORT_VALUE") && !sent.contains("_REPORT_NOTE")
                && !sent.contains("PRIVATE_CHART_LABEL") && !sent.contains("PRIVATE_NATIVE_RECORD_VALUE")
        }
        // A reply that is new: the same words may already stand in the conversation from an earlier turn.
        func awaitNewReply(_ expected: String, after replies: Int) async throws {
            try await wait("The report results request did not finish: " + expected) {
                guard !pane.isBusy, (await assistantRows()) > replies else { return false }
                return (await text(pane)).contains(expected)
            }
        }
        // Asks about a report the user has not allowed and checks what the turn left: the question kept, no assistant
        // message, nothing of the report sent, and the card.
        func asksFirst(_ marker: String, _ report: Document, _ what: String) async throws {
            let replies = await assistantRows()
            start(marker)
            try await awaitReportCard(report, what)
            let shown = await text(pane)
            let after = await assistantRows()
            try check(after == replies && shown.contains(marker) && !shown.contains("MODEL_WORDS_AFTER_REPORT_ASK")
                      && !shown.contains(report.title) && pane.input.string.isEmpty && label("worksheet-ai-notice").isEmpty
                      && sentNothingOfReports(),
                      what + ": the first request for a report's results reads nothing; StatsDirect asks “May I read the report” on a card, adds no reply of its own, and sends neither the report's title nor anything in it")
        }
        func refuses(_ what: String) async throws {
            let quiet = requestLines().count
            let replies = await assistantRows()
            try answerReport("no")
            try await wait("No did not answer the question about the report") {
                guard pane.clarification == nil else { return false }
                return (await assistantRows()) == replies + 1
            }
            let shown = await text(pane)
            try check(shown.contains("No, do not read the report.") && shown.contains(WorksheetAIPane.reportNotReadReply)
                      && requestLines().count == quiet && !pane.isBusy,
                      what + ": No is answered on this Mac with “I have not read the report.” and nothing is sent")
        }

        viewer.tabs.selectTabViewItem(workbook.item)
        try await wait("AI Assist did not follow the example for the no-selection check") {
            pane.workbookID == workbook.id && viewer.active === workbook && workbook.pendingWorkbook == nil
        }
        try await grid(workbook, "statsDirectGrid.clearSelection()")
        try await wait("The example still showed a selection before the first worksheet question") { pane.selectionLabel.isHidden }
        start("REPORT_E0_NO_SELECTION")
        try await awaitReply("Read nine pairs without a selection or report permission.")
        let initialReceipt = await lastReceipt()
        try check(initialReceipt.lines.count == 1 && initialReceipt.lines[0].contains("A1:B1 (headings), A2:B10")
                  && sentNothingOfReports(),
                  "without selection or report permission, workbook metadata and a bounded read still find the requested nine pairs")
        try await worksheetCoverage(workbook, runR: pairedROnly)

        viewer.tabs.selectTabViewItem(decoy.item)
        try await waitForReport(decoy, entries: 1)
        try await asksFirst("REPORT_AUTO_EXAMPLE", decoy, "under the example workbook's automatic sharing")
        try await refuses("under the example workbook's automatic sharing")
        try await asksFirst("REPORT_AUTO_EXAMPLE", decoy, "after No, the next question about results")
        try await refuses("asked a second time")
        viewer.tabs.selectTabViewItem(workbook.item)
        try await wait("AI Assist did not return to the worksheet") { pane.workbookID == workbook.id && viewer.active === workbook }
        pane.sharingButton.performClick(nil)
        try await wait("The expanded example sharing options are unavailable") { !pane.confirm.isHiddenOrHasHiddenAncestor }
        try check(pane.sharingButton.title == "Sharing the public Example workbook" && !shown("worksheet-ai-sharing-warning"),
                  "the approved example uses the brief sharing wording while report approval remains separate")
        if pairedROnly {
            // The reported failure happened with the Example's original automatic sharing still active.
            pane.sharingButton.performClick(nil)
        } else {
            let warning = "Remove names, IDs and anything else that could identify someone before sharing."
            pane.confirm.performClick(nil)
            try check(pane.share.state == .on && pane.confirm.state == .off && !pane.sendButton.isEnabled,
                      "clearing example confirmation requires the user's approval before sending")
            try await wait("Clearing confirmation did not restore the ordinary warning") {
                paneTexts(in: pane.view).contains { !$0.isHiddenOrHasHiddenAncestor && $0.stringValue == warning }
            }
            pane.confirm.performClick(nil)
            try check(pane.share.state == .on && pane.confirm.state == .on && pane.sendButton.isEnabled,
                      "reselecting the confirmation makes the example's sharing the user's own")
        }
        start("REPORT_FROM_WORKSHEET")
        try await awaitReply("The report tool was not available.")
        try check(true, "the last report destination does not authorise a report when the worksheet is in front")

        let report = viewer.makeReport()
        report.title = "QZREPORTTITLE Results"
        fixtures.append(report)
        let older = (1...4).map { index in
            let long = index == 1 ? "<p>" + String(repeating: "x", count: 7_000) + "</p>" : ""
            let title = index == 1 ? String(repeating: "e\u{301}", count: 99) + "x🙂Tail" : "Earlier result \(index)"
            let method = index == 1 ? String(repeating: "e\u{301}", count: 100) + "🙂" : "TPaired"
            return ReportEntry(id: UUID().uuidString, title: title, operation: method,
                body: "<p>Older result marker \(index)"
                    + "<span style='opacity:0'><span style='opacity:1'>PRIVATE_TRANSPARENT_RESULT_TEXT</span></span></p>" + long
                    + "<p class='report-note'>PRIVATE_EMBEDDED_REPORT_NOTE</p>"
                    + "<aside class='report-import-warning'>PRIVATE_REPORT_IMPORT_NOTE</aside>"
                    + "<p hidden>PRIVATE_HIDDEN_RESULT_TEXT</p><p style='display:none'>PRIVATE_STYLE_HIDDEN_RESULT_TEXT</p>"
                    + "<svg viewBox='0 0 100 50'><text x='0' y='14'>PRIVATE_CHART_LABEL</text></svg>",
                record: #"{"fixture":"PRIVATE_NATIVE_RECORD_VALUE"}"#)
        }
        let note = ReportEntry(id: UUID().uuidString, title: "Text", operation: "",
                               body: "<p>PRIVATE_STANDALONE_REPORT_NOTE</p>", record: nil)
        report.reportEntries = older + [note]
        viewer.renderReport(report)

        let quiet = dataTraffic()
        let operation = try await runExamplePairedAgreement(workbook, into: report, entries: 6)
        fixtures.append(operation)
        try await waitForReport(report, entries: 6)
        let resultBody = report.reportEntries?.last?.body ?? ""
        try check(resultBody.contains("56.111111") && resultBody.contains("123.090887") && resultBody.contains("<svg")
                  && dataTraffic() == quiet,
                  "running the native paired t test adds the mean difference and agreement chart to the report without sending data")
        viewer.updateReportText(report, id: older[3].id,
                                html: "<p>Edited displayed statistic 44.5</p><p class='report-note'>PRIVATE_EMBEDDED_REPORT_NOTE</p>",
                                refresh: true)
        try await wait("The edited statistic did not render") {
            (try? await report.web.evaluateJavaScript("document.getElementById('report-results').innerText.includes('44.5')")) as? Bool == true
        }

        try await asksFirst("REPORT_RESULTS", report,
                            pairedROnly ? "under the Example's automatic sharing" : "under the user's own confirmation")
        try answerReport("yes")
        try await awaitReply("Read the front report results only. The mean difference was 56.111111.")
        try await reportSubsetCoverage(workbook, report: report)
        try check((await text(pane)).contains("Yes, read the report.") && pane.clarification == nil
                  && !requestLines().joined(separator: "\n").contains("QZREPORTTITLE"),
                  "Yes stays visible locally and sends the original question, then worksheet AI reads the permitted results with bounded pages without sending the report title")

        // As in the live no-selection failure, the front report is about Parametric, while the live grid is now showing
        // Agreement with no cells selected. The source note must still point the provider to Parametric A2:B10.
        viewer.tabs.selectTabViewItem(workbook.item)
        try await grid(workbook, "Array.from(document.querySelectorAll('.sheetbar button')).find(b => b.textContent === 'Agreement').click()")
        try await wait("The worksheet did not switch to unselected Agreement") {
            workbook.aiWorksheet?.sheetName == "Agreement" && pane.selectionLabel.isHidden
        }
        viewer.tabs.selectTabViewItem(report.item)
        try await waitForReport(report, entries: 6)
        if pairedROnly { pane.setNativeActionFallback(false) }
        start("REPORT_PAIRED_R")
        try await awaitReply("Paired PEFR posterior and agreement in base R.")
        let inlineMethodsAbsent = try await pane.transcript.web.evaluateJavaScript("""
            !document.querySelector('#messages [data-worksheet-action=compare], #messages [data-worksheet-action=methods]')
            """) as? Bool
        try check(inlineMethodsAbsent == true && !shown("TPaired")
                  && !shown("worksheet-ai-help-choose") && !shown("worksheet-ai-choose-method"),
                  "the report follow-up shows its R explanation without a paired t test suggestion or repeated method starters")
        let pairedReceipt = await lastReceipt()
        try check(pairedReceipt.lines.count == 1 && pairedReceipt.lines[0].contains("Parametric · A1:B1 (headings), A2:B10")
                  && !pairedReceipt.lines[0].contains("B11"),
                  "the consented report reads the recorded Parametric columns and headings while unselected Agreement is in the workbook")
        _ = try await pane.transcript.web.evaluateJavaScript("""
            (() => {
              const reply = document.querySelector('article.assistant:last-of-type');
              reply.querySelector('details[data-r-block]').open = true;
              reply.querySelector('[data-code=r]').click();
              return true;
            })()
            """)
        try await wait("Open in R did not create a ready review tab for the paired analysis") {
            guard let review = viewer.active, let console = review.rConsolePane, console.session.state == "ready" else { return false }
            return !review.web.isLoading
        }
        let review = viewer.active!
        fixtures.append(review)
        let source = review.rConsolePane?.sourceText ?? ""
        let datasetAssignment = source.split(separator: "\n").first { $0.hasPrefix(".statsdirect_data[[") }
        let binding = datasetAssignment?.components(separatedBy: " <- ").first
        try check(binding.map { source.contains("pefr <- " + $0) } == true
                  && source.contains("c(312, 242, 340, 388, 296, 254, 391, 402, 290)")
                  && source.contains("c(300, 201, 232, 312, 220, 256, 328, 330, 231)")
                  && source.contains("before <- pefr[[\"column_0\"]]")
                  && source.contains("after <- pefr[[\"column_1\"]]")
                  && source.contains("difference <- before[keep] - after[keep]")
                  && source.contains("agreement <- bias + qnorm")
                  && !source.contains("install.packages") && !source.contains("BayesFactor")
                  && review.rConsolePane?.hasWorkspace == false && pane.workbookID == workbook.id,
                  "Open in R carries all nine frozen pairs, the posterior and Bland–Altman code, with no package dependency or execution")
        if pairedROnly, let console = review.rConsolePane {
            let ran = try await review.web.evaluateJavaScript("""
                (() => {
                  const run = document.getElementById('run');
                  if (!window.StatsDirectRConsole || !run || run.disabled) return false;
                  window.StatsDirectRConsole.setMode('script');
                  run.click();
                  return true;
                })()
                """) as? Bool
            try check(ran == true, "Run starts the exported script in the real R console")
            let expected = ["29.84266", "82.37956", "0.9994222", "-26.95702", "139.17924", "-10.86866", "123.09089"]
            try await wait("The exported script did not produce the expected posterior, agreement limits and chart in R") {
                guard console.session.state == "ready" && console.hasWorkspace
                    && !console.outputText.contains("Error")
                    && expected.allSatisfy({ console.outputText.contains($0) }) else { return false }
                return (try? await review.web.evaluateJavaScript("""
                    Array.from(document.querySelectorAll('figure.plot img')).some(image => image.complete && image.naturalWidth > 0)
                    """)) as? Bool == true
            }
            try check(true, "real R runs the frozen nine pairs and gives the expected credible interval, probability, prediction interval, agreement limits and plot")
        }
        viewer.tabs.selectTabViewItem(report.item)
        try await waitForReport(report, entries: 6)
        if pairedROnly {
            // Leave the valid review open so this check also catches use of an earlier reply's snapshot.
            let documentCount = viewer.documents.count
            start("REPORT_HEADING_ONLY_R")
            try await awaitReply("The worksheet read returned no observations.")
            let noRead = await lastReceipt()
            let referenceOnly = try await pane.transcript.web.evaluateJavaScript("""
                (() => {
                  const reply = document.querySelector('article.assistant:last-of-type');
                  const disclosure = reply?.querySelector('details[data-r-block]');
                  if (disclosure) disclosure.open = true;
                  const open = reply?.querySelector('[data-code=r]');
                  return reply?.querySelector('code')?.textContent.includes('difference <- before - after')
                    && (!open || open.disabled || !open.getClientRects().length);
                })()
                """) as? Bool
            try check(referenceOnly == true && button("Open in R")?.isEnabled != true && noRead.none && noRead.lines.isEmpty
                      && viewer.active === report && viewer.documents.count == documentCount && report.reportEntries?.count == 6
                      && pane.workbookID == workbook.id && pane.share.state == .on && pane.confirm.state == .on
                      && pane.clarification == nil,
                      "a headings-only read leaves the code as reference, with no Open in R action in the conversation or below it, and preserves report and consent")
            // Let normal shutdown close the review window.
            return
        }
        viewer.remove(review)
        viewer.tabs.selectTabViewItem(workbook.item)
        try await grid(workbook, "Array.from(document.querySelectorAll('.sheetbar button')).find(b => b.textContent === 'Parametric').click()")
        try await wait("The worksheet did not return to Parametric") { workbook.aiWorksheet?.sheetName == "Parametric" }
        try await select(workbook, "selectColumns([[0,2]])", "Selection: Parametric!A:B")
        viewer.tabs.selectTabViewItem(report.item)
        try await waitForReport(report, entries: 6)

        start("REPORT_SWITCH")
        try await wait("The provider did not hold the report read for a tab change") { pane.isBusy && exists("report-switch-ready") }
        viewer.tabs.selectTabViewItem(decoy.item)
        try Data().write(to: storage.appendingPathComponent("report-switch-release"))
        try await awaitReply("The changed report was refused.")
        try check(true, "a report switch cannot retarget a pending worksheet AI read")

        viewer.tabs.selectTabViewItem(report.item)
        try await waitForReport(report, entries: 6)
        start("REPORT_EDIT")
        try await wait("The provider did not hold the report read for an edit") { pane.isBusy && exists("report-edit-ready") }
        viewer.updateReportText(report, id: older[3].id, html: "<p>PRIVATE_NEW_EDIT_VALUE</p>", refresh: true)
        try Data().write(to: storage.appendingPathComponent("report-edit-release"))
        try await awaitReply("The changed report was refused.")
        try check(true, "a report changed after sending cannot be read by that request")

        // Yes is for one report: another report in front is asked about on its own.
        viewer.updateReportText(report, id: older[3].id, html: "<p>Edited displayed statistic 44.5</p>", refresh: true)
        viewer.tabs.selectTabViewItem(decoy.item)
        try await waitForReport(decoy, entries: 1)
        try await asksFirst("REPORT_ASK_AGAIN", decoy, "another report, while the first is allowed")
        try await refuses("for the other report")

        // A turn that had already read worksheet cells keeps one line for its Data used note, above the question.
        let beforeNote = await assistantRows()
        start("REPORT_AFTER_READ")
        try await awaitReportCard(decoy, "after the assistant read worksheet cells in the same turn")
        let noteReceipt = await lastReceipt()
        let noteRows = await assistantRows()
        let noteText = await text(pane)
        try check(noteRows == beforeNote + 1 && noteText.contains(WorksheetAIPane.worksheetReadBeforeReportNote)
                  && !noteReceipt.none && !noteReceipt.lines.isEmpty && !noteText.contains("MODEL_WORDS_AFTER_REPORT_ASK"),
                  "a turn that read worksheet cells before asking for the report keeps “I have read the worksheet cells listed under Data used.” with its receipt")
        try await refuses("after the worksheet read")

        // Clearing the confirmation forgets the answer: StatsDirect asks again for the report it had been allowed to read.
        viewer.tabs.selectTabViewItem(workbook.item)
        try await wait("The worksheet did not return before the confirmation was cleared") { pane.workbookID == workbook.id && viewer.active === workbook }
        if pane.confirm.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
        pane.confirm.performClick(nil)
        pane.confirm.performClick(nil)
        try check(pane.share.state == .on && pane.confirm.state == .on, "the confirmation was cleared and given again")
        viewer.tabs.selectTabViewItem(report.item)
        try await waitForReport(report, entries: 6)
        start("REPORT_AFTER_READ_RESUME")
        try await awaitReportCard(report, "after confirmation was cleared and the new question read worksheet cells")
        var repliesBeforeYes = await assistantRows()
        try answerReport("yes")
        try await awaitNewReply("Read the report again after asking again.", after: repliesBeforeYes)
        try check(true, "Yes resumes the exact question after its Data used receipt without duplicating it")

        viewer.tabs.selectTabViewItem(workbook.item)
        try await wait("The original worksheet did not return") { pane.workbookID == workbook.id && viewer.active === workbook }
        // The program's lines about the allowed report's analysis (agreement included, the direction of the paired
        // difference) travel with a later question from the worksheet's own tab; the mock provider checks every question's.
        start("REPORT_NOTES_WORKSHEET")
        try await awaitReply("The report's lines came with the worksheet in front.")
        try check(true, "each shared question carries StatsDirect's own lines: that the workbook can be read; and, once the user has allowed a report, whether its analysis included agreement and which way the paired difference runs, also from the worksheet's tab. Nothing is said of a report before the Yes, and nothing without sharing")
        openSharingOptions()
        pane.share.performClick(nil)
        viewer.tabs.selectTabViewItem(report.item)
        try await waitForReport(report, entries: 6)
        start("REPORT_UNSHARED")
        try await awaitReply("The report tool was not available.")
        try check((await text(pane)).contains("The mean difference was 56.111111."),
                  "turning sharing off retains the local transcript and withholds its quoted result and the report tool")

        // Turning sharing off forgot the answer too: with sharing on again StatsDirect asks again.
        viewer.tabs.selectTabViewItem(workbook.item)
        try await wait("The worksheet did not return before sharing was turned on again") { pane.workbookID == workbook.id && viewer.active === workbook }
        openSharingOptions()
        pane.share.performClick(nil)
        pane.confirm.performClick(nil)
        try check(pane.share.state == .on && pane.confirm.state == .on && pane.sendButton.isEnabled, "sharing was turned on and confirmed again")
        viewer.tabs.selectTabViewItem(report.item)
        try await waitForReport(report, entries: 6)
        try await asksFirst("REPORT_ASK_AGAIN", report, "after sharing was turned off and on again")
        repliesBeforeYes = await assistantRows()
        try answerReport("yes")
        try await awaitNewReply("Read the report again after asking again.", after: repliesBeforeYes)

        // A new conversation starts without any allowed report.
        try newConversation()
        try check(pane.share.state == .off && pane.confirm.state == .off && pane.sharingButton.title == "Workbook not shared"
                  && pane.share.isHiddenOrHasHiddenAncestor,
                  "New conversation turns off a confirmed workbook's sharing, and collapses the sharing options")
        openSharingOptions()
        pane.share.performClick(nil)
        pane.confirm.performClick(nil)
        try check(pane.share.state == .on && pane.confirm.state == .on && pane.sendButton.isEnabled, "the workbook is shared again in the new conversation")
        try await asksFirst("REPORT_ASK_AGAIN", report, "in a new conversation, with the workbook shared again")
        try await refuses("in the new conversation")
    }

    func startsWithSavedConnection() async throws {
        guard let blank = viewer.active, blank.kind == "grid", blank.openedFileURL == nil else {
            throw ChatGPTTutor.Failure(message: "StatsDirect did not start with a blank worksheet")
        }
        try FileManager.default.createDirectory(at: storage, withIntermediateDirectories: true)
        try Data().write(to: storage.appendingPathComponent("saved-account"))
        let hold = storage.appendingPathComponent("hold-account-read")
        try Data().write(to: hold)
        defer { try? FileManager.default.removeItem(at: hold) }
        try await wait("The startup worksheet toolbar did not load") {
            (try? await blank.web.evaluateJavaScript("!!document.querySelector('[data-command=worksheetAI]')")) as? Bool == true
        }
        try await toolbar(blank, "worksheetAI")
        try await wait("The saved account check did not start") {
            viewer.worksheetAI != nil
                && FileManager.default.fileExists(atPath: storage.appendingPathComponent("account-read-started").path)
        }
        guard let button: NSButton = control("worksheet-ai-connection", in: pane.view) else {
            throw ChatGPTTutor.Failure(message: "The AI Assist connection button is missing")
        }
        try check(button.title == "Connecting to ChatGPT…" && !button.isEnabled && !button.isHiddenOrHasHiddenAncestor
                  && pane.sendButton.isHidden && !pane.sendButton.isEnabled,
                  "AI Assist shows its disabled connection action in place of Send while a saved account is checked")
        button.performClick(nil)
        try check(!viewer.openingTutorConnection && viewer.window.attachedSheet == nil && !viewer.aiOptions.window.isVisible,
                  "the starting button cannot open AI Options")
        pane.input.string = "KEEP_WHILE_CONNECTING"
        let existingRequests = dataTraffic().count
        pane.send()
        try check(pane.input.string == "KEEP_WHILE_CONNECTING" && dataTraffic().count == existingRequests,
                  "the draft stays in the composer while the saved account is checked")
        try await wait("The local workbook starters were not available during the account check") {
            await starterButtons() == ["Open example workbook", "Workbook help"]
        }
        try FileManager.default.removeItem(at: hold)
        try await wait("The saved ChatGPT account did not become ready") {
            !button.isHidden && button.title == "ChatGPT" && button.isEnabled
                && !pane.sendButton.isHidden && pane.sendButton.title == "Send" && pane.sendButton.isEnabled
        }
        // Use my AI: connected, the provider's name stays beside Send, and both say which account receives questions.
        try check(button.toolTip?.hasPrefix("Connected to ChatGPT") == true && pane.sendButton.toolTip?.hasPrefix("Send to ChatGPT") == true
                  && pane.sendButton.accessibilityHelp() == pane.sendButton.toolTip && button.accessibilityHelp() == button.toolTip,
                  "connected, AI Assist keeps the provider beside Send, and hover, focus and VoiceOver name the account")
        if let header: NSStackView = control("worksheet-ai-header", in: pane.view),
           let more: NSPopUpButton = control("worksheet-ai-more", in: header),
           let workbookLabel: NSTextField = control("worksheet-ai-workbook", in: header) {
            try check(header.superview === pane.view && workbookLabel.window === viewer.window
                      && more.menu?.item(withTitle: "AI Options…")?.isEnabled == true
                      && more.menu?.item(withTitle: "New conversation")?.isEnabled == true,
                      "the compact header holds the workbook and native More actions")
        } else {
            throw ChatGPTTutor.Failure(message: "The compact AI Assist header is missing")
        }
        let loggedInAgain = requestLines().contains { line in
            let request = (try? JSONSerialization.jsonObject(with: Data(line.utf8))) as? [String: Any]
            return request?["method"] as? String == "account/login/start"
        }
        try check(viewer.chatGPTTutor.account != nil && !loggedInAgain && pane.input.string == "KEEP_WHILE_CONNECTING",
                  "the existing account becomes usable without signing in again and the draft is ready to send")
        pane.input.string = ""
        viewer.window.makeFirstResponder(pane.input)
        pane.hide()
        try check(viewer.active != nil && viewer.window.firstResponder === viewer.active?.web, "the worksheet has the keyboard when AI Assist is closed")
    }

    func sharedReads() async throws -> (Document, Document) {
        let first = try await openWorkbook(in: "Workbook A", value: "142741")
        try await toolbar(first, "worksheetAI")
        try await wait("Worksheet toolbar did not open AI Assist") { viewer.worksheetAI?.workbookID == first.id }
        try check(pane.share.state == .off && pane.confirm.state == .off && pane.sharingButton.title == "Workbook not shared"
                  && !shown("worksheet-ai-sharing-warning") && pane.share.isHiddenOrHasHiddenAncestor,
                  "worksheet sharing starts off with the detailed permission controls collapsed")
        let longFolder = "Workbook B " + String(repeating: "extended context ", count: 7) + "archive"
        let second = try await openWorkbook(in: longFolder, value: "281593")
        try check(pane.workbookID == second.id && pane.share.state == .off, "opening a workbook follows it without authorising it")
        let workbookLabel: NSTextField? = control("worksheet-ai-workbook", in: pane.view)
        let labelB = workbookLabel?.stringValue ?? ""
        try check(labelB.contains("Fictional.xlsx · ") && labelB.contains(longFolder) && !labelB.contains("Workbook A")
                  && !labelB.contains("\n"),
                  "the compact workbook label distinguishes same-named Excel files on one line")
        let dock = pane.view.frame.width
        do {
            defer { applySize("normal", dock: dock) }
            applySize("minimum", dock: dock)
            guard let workbookLabel else { throw ChatGPTTutor.Failure(message: "The compact workbook header is missing") }
            let labelFrame = pane.view.convert(workbookLabel.bounds, from: workbookLabel)
            try check(viewer.window.frame.size == viewer.window.minSize && !labelFrame.isEmpty
                      && pane.view.bounds.insetBy(dx: -0.5, dy: -0.5).contains(labelFrame)
                      && workbookLabel.toolTip?.contains("Fictional.xlsx\n") == true
                      && workbookLabel.toolTip?.contains(longFolder) == true
                      && pane.share.title.contains(longFolder)
                      && pane.sharingButton.title == "Workbook not shared" && replyFooterFrames() != nil,
                      "a long duplicate workbook keeps its full tooltip and consent name while the compact header and reply controls fit at minimum size")
        }
        try JSONSerialization.data(withJSONObject: ["A": first.id, "B": second.id])
            .write(to: storage.appendingPathComponent("workbooks.json"))
        try await viewer.chatGPTTutor.refreshAccount()
        try await wait("ChatGPT was still checking the saved account") { !viewer.chatGPTTutor.isCheckingAccount }

        for (doc, name) in [(first, "A"), (second, "B")] {
            viewer.tabs.selectTabViewItem(doc.item)
            try check(workbookLabel?.stringValue.contains("Workbook " + name) == true,
                      "switching to workbook \(name) displays its folder")
            try check(pane.share.state == .off && pane.confirm.state == .off, "each workbook needs its own approval")
            openSharingOptions()
            pane.share.performClick(nil)
            try check(!pane.sendButton.isEnabled && pane.sharingButton.title == "Confirm workbook sharing"
                      && shown("worksheet-ai-sharing-warning") && !pane.confirm.isHiddenOrHasHiddenAncestor
                      && pane.confirm.title == "This workbook contains no information that identifies people.",
                      "worksheet sharing requires visible confirmation before sending")
            pane.confirm.performClick(nil)
            pane.input.string = "READ_" + name
            pane.send()
            try await wait("The mock could not read its approved workbook " + name) {
                guard !pane.isBusy else { return false }
                return (await text(pane)).contains("Synthetic workbook \(name) data checked.")
            }
        }
        try check(true, "the mock verified bidirectional workbook-data isolation and exact approved cells")
        return (first, second)
    }

    /// Copy and Open in R use only the block this pane reads in the saved reply (HOST-CONTRACT.md, Code blocks). A click that
    /// does not carry the code before the block, or one on a block the page shows with other code, copies or opens nothing
    /// and says so.
    func unmatchedSuggestedCode() async throws {
        let web: WKWebView = pane.transcript.web, tabs = viewer.documents.count, block = "document.querySelector('details[data-r-block]')"
        guard let messageID = try await web.evaluateJavaScript("\(block).closest('[data-message-id]').dataset.messageId") as? String,
              let code = try await web.evaluateJavaScript("\(block).querySelector('code').textContent") as? String,
              let generation = pane.conversationGeneration else { throw ChatGPTTutor.Failure(message: "No Suggested R code to click") }
        // Posted as the page posts Open in R on the reply's first R block, with a `before` that has an entry too many, then
        // with one that is not a list.
        for before in [[code] as Any, NSNull()] {
            let click: [String: Any] = ["action": "openR", "generation": generation, "messageID": messageID, "blockIndex": 0, "before": before, "code": code]
            let json = String(decoding: try JSONSerialization.data(withJSONObject: click), as: UTF8.self)
            pane.showNotice("")
            _ = try await web.evaluateJavaScript("window.webkit.messageHandlers.statsDirectAI.postMessage(\(json)); true")
            try await wait("Open in R with `before` \(before) did not say it could not match the block") {
                label("worksheet-ai-notice") == ConversationRScript.unmatchedNotice
            }
            try await Task.sleep(nanoseconds: 300_000_000)
            try check(viewer.documents.count == tabs,
                      "Open in R on Suggested R code whose `before` is \(before is NSNull ? "not a list" : "not the R code before it") opens nothing and says so")
        }
        let board = NSPasteboard.withUniqueName(), originalBoard = viewer.worksheetPasteboard
        viewer.worksheetPasteboard = board
        defer { viewer.worksheetPasteboard = originalBoard; board.releaseGlobally() }
        board.clearContents(); board.setString("unchanged", forType: .string)
        pane.showNotice("")
        // The page shows the block with a line that the saved reply does not have.
        func clickChanged(_ button: String) -> String {
            """
            (()=>{const b=\(block),c=b.querySelector('code');b.open=true;
            if(!c.textContent.endsWith('changed_on_the_page <- TRUE'))c.textContent+='\\nchanged_on_the_page <- TRUE';
            b.querySelector('[data-code=\(button)]').click();return true})()
            """
        }
        _ = try await web.evaluateJavaScript(clickChanged("copy"))
        try await wait("Copy on a block the pane cannot match did not say so") { label("worksheet-ai-notice") == ConversationRScript.unmatchedNotice }
        try await Task.sleep(nanoseconds: 300_000_000)
        let copyLabel = try await web.evaluateJavaScript("\(block).querySelector('[data-code=copy]').textContent") as? String
        try check(board.string(forType: .string) == "unchanged" && copyLabel == "Copy",
                  "Copy on Suggested R code the pane cannot match copies nothing, says so, and the page does not say Copied")
        pane.showNotice("")
        _ = try await web.evaluateJavaScript(clickChanged("r"))
        try await wait("Open in R on a block the pane cannot match did not say so") { label("worksheet-ai-notice") == ConversationRScript.unmatchedNotice }
        try await Task.sleep(nanoseconds: 300_000_000)
        try check(viewer.documents.count == tabs, "Open in R on Suggested R code the pane cannot match opens nothing and says so")
        _ = try await web.callAsyncJavaScript("document.querySelector('details[data-r-block] code').textContent = code; return true",
                                              arguments: ["code": code], in: nil, contentWorld: .page)
        pane.showNotice("")
    }

    /// More ▸ Browse methods opens the Analyse list at any time in a conversation about a workbook that holds data, as on Windows.
    private func browseMethods(_ workbook: Document) async throws {
        func item() -> NSMenuItem? {
            optionsMenu.map { $0.delegate?.menuNeedsUpdate?($0) }
            return optionsMenu?.items.first { $0.title == "Browse methods" }
        }
        func browse() throws {
            guard let menu = optionsMenu, let item = item(), !item.isHidden, item.isEnabled else {
                throw ChatGPTTutor.Failure(message: "Browse methods is unavailable in More")
            }
            menu.performActionForItem(at: menu.index(of: item))
        }
        let search = "!!document.getElementById('worksheet-analysis-search')"
        func listed(_ open: Bool) async throws {
            try await wait("The Analyse list did not " + (open ? "open" : "close")) {
                (try? await workbook.web.evaluateJavaScript(search)) as? Bool == open
            }
        }
        let titles = optionsMenu?.items.map(\.title) ?? []
        try check(item() != nil && titles.firstIndex(of: "Browse methods") == titles.firstIndex(of: "New conversation").map { $0 + 1 },
                  "Browse methods stands after New conversation in More: \(titles)")
        let quiet = dataTraffic(), rows = pane.conversationMessages.count, count = viewer.documents.count
        // A report in front stays the one that receives the results.
        let report = viewer.makeReport()
        try check(viewer.active === report && pane.workbookID == workbook.id, "a new report is in front of the conversation's workbook")
        try browse()
        try await listed(true)
        try check(viewer.active === workbook && pane.offer == nil && viewer.currentReportDestination === report,
                  "Browse methods opens the list in the workbook of the conversation, and \(report.title) still receives the results")
        // A list that is closed without a choice changes nothing.
        _ = try await workbook.web.evaluateJavaScript("""
            document.getElementById('worksheet-analysis-search').dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))
            """)
        try await listed(false)
        try check(pane.offer == nil && pane.conversationMessages.count == rows, "closing the list leaves the conversation as it was")
        // A question on show stays until a method is chosen, and then gives its place to that method's confirmation.
        try newConversation()
        try await wait("New conversation did not restore the opening choices") { shown("worksheet-ai-help-choose") }
        _ = try await workbook.web.evaluateJavaScript("window.statsDirectGrid.editCommand('selectAll', '')")
        pane.helpChoose.performClick(nil)
        try await wait("Help me choose did not show its question") { pane.clarification?.workbookID == workbook.id }
        try browse()
        try await listed(true)
        try check(pane.clarification != nil && pane.offer == nil, "a question on show stays while the list is open")
        _ = try await workbook.web.evaluateJavaScript("""
            (() => { const field = document.getElementById('worksheet-analysis-search');
            Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(field, 'paired t');
            field.dispatchEvent(new Event('input', {bubbles:true})); })()
            """)
        try await wait("Paired t did not appear in the list") {
            (try? await workbook.web.evaluateJavaScript("!!document.querySelector('[data-worksheet-command=TPaired]')")) as? Bool == true
        }
        _ = try await workbook.web.evaluateJavaScript("document.querySelector('[data-worksheet-command=TPaired]').click()")
        try await wait("The chosen method was not offered") { pane.offer != nil }
        try check(pane.clarification == nil && pane.distribution == nil && pane.offer?.reportTitle == report.title
                  && viewer.documents.count == count + 1 && dataTraffic() == quiet,
                  "the chosen method's confirmation takes the question's place, names \(report.title) and sends nothing")
        pane.cancelAnalysis()
        // Without data there is nothing to analyse, and the item goes.
        viewer.newWorksheet()
        guard let empty = viewer.active, empty !== workbook, empty.kind == "grid" else {
            throw ChatGPTTutor.Failure(message: "File, New Data Workbook opened no workbook")
        }
        try await wait("The empty workbook was not followed") { pane.workbookID == empty.id }
        try check(item()?.isHidden == true, "Browse methods is not offered for an empty workbook")
        viewer.remove(empty)
        viewer.remove(report)
        viewer.tabs.selectTabViewItem(workbook.item)
        try await wait("AI Assist did not return to the workbook") { pane.workbookID == workbook.id }
        try check(item()?.isHidden == false, "Browse methods returns with a workbook that holds data")
    }

    func methodPicker(_ first: Document, _ second: Document) async throws {
        let folded = try await pane.transcript.web.evaluateJavaScript("!!document.querySelector('details[data-r-block]:not([open])')") as? Bool
        try check(folded == true, "suggested R code is collapsed in the worksheet reply")
        try check(button("Open in R") == nil,
                  "the pane has no Open in R button below the conversation: R code is opened from Suggested R code, as on Windows")
        try await unmatchedSuggestedCode()
        _ = try await pane.transcript.web.evaluateJavaScript("""
            document.querySelector('details[data-r-block]').open = true;
            document.querySelector('[data-code=r]').click();
            """)
        try await wait("Open in R did not create a review tab") { viewer.active?.rConsolePane != nil }
        let review = viewer.active!
        try check(review.rConsolePane?.sourceText.contains("mean(2:4)") == true && review.rConsolePane?.hasWorkspace == false
                  && pane.workbookID == second.id && viewer.window.attachedSheet == nil,
                  "Open in R creates an unexecuted review tab for independent code without a subset prompt or retargeting the worksheet dock")
        viewer.remove(review)
        viewer.tabs.selectTabViewItem(second.item)
        try check(!shown("worksheet-ai-help-choose") && !shown("worksheet-ai-choose-method"),
                  "an ordinary reply leaves the worksheet conversation free of the opening method shortcuts")
        try await browseMethods(second)
        try newConversation()
        try await wait("New conversation did not restore the opening choices") {
            shown("worksheet-ai-help-choose") && shown("worksheet-ai-choose-method")
        }
        openSharingOptions()
        pane.share.performClick(nil)
        pane.confirm.performClick(nil)
        let count = viewer.documents.count
        _ = try await second.web.evaluateJavaScript("window.statsDirectGrid.editCommand('selectAll', '')")
        pane.chooseMethod.performClick(nil)
        try await wait("Choose a method did not open the native Analyse catalogue") {
            (try? await second.web.evaluateJavaScript("!!document.getElementById('worksheet-analysis-search')")) as? Bool == true
        }
        _ = try await second.web.evaluateJavaScript("""
            const field = document.getElementById('worksheet-analysis-search');
            Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(field, 'paired t');
            field.dispatchEvent(new Event('input', {bubbles:true}));
            """)
        try await wait("Paired t did not appear in the method picker") {
            (try? await second.web.evaluateJavaScript("!!document.querySelector('[data-worksheet-command=TPaired]')")) as? Bool == true
        }
        _ = try await second.web.evaluateJavaScript("document.querySelector('[data-worksheet-command=TPaired]').click()")
        try await wait("The method picker did not create a local confirmation") { pane.offer != nil }
        try check(viewer.documents.count == count, "choosing a method waits for Continue before opening an analysis")
        let confirmation: NSTextField? = control("worksheet-ai-confirmation", in: pane.view)
        let proceed: NSButton? = control("worksheet-ai-continue", in: pane.view)
        try check(confirmation?.stringValue.contains("Menu: Analysis › Parametric") == true,
                  "the inline confirmation gives the method's menu path")
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        if let proceed {
            let action = pane.view.convert(proceed.bounds, from: proceed)
            let history = pane.view.convert(pane.transcript.view.bounds, from: pane.transcript.view)
            let above = pane.view.isFlipped ? action.maxY <= history.minY : action.minY >= history.maxY
            try check(above && !proceed.isHiddenOrHasHiddenAncestor,
                      "Continue appears above the transcript beside the worksheet controls")
        } else { throw ChatGPTTutor.Failure(message: "The visible Continue button was not found") }
        // Ended from code, as a workbook switch or a new question ends it, an offer passes no keyboard focus on, even from
        // Continue; nor does Cancel pressed with the mouse while the focus is elsewhere (with the keyboard, see independentCards).
        let codeFocus: Bool = proceed.map { viewer.window.makeFirstResponder($0) && viewer.window.firstResponder === $0 } ?? false
        pane.cancelAnalysis()
        try checkFocus(codeFocus, pane.offer == nil && viewer.window.firstResponder !== pane.helpChoose,
                       "an offer ended from code passes no keyboard focus on to the general choices, even from Continue")
        pane.prepareAnalysis("TPaired")
        try await wait("The paired t test was not offered again") { pane.offer != nil }
        viewer.window.makeFirstResponder(nil)
        button("Cancel")?.performClick(nil)
        try check(pane.offer == nil && viewer.window.firstResponder === viewer.window,
                  "Cancel pressed with the mouse ends the offer and leaves the keyboard focus where it was")
    }

    func followsWorkbooks(_ first: Document, _ second: Document) async throws -> Document {
        viewer.tabs.selectTabViewItem(second.item)
        pane.input.string = "Keep this draft for B"
        viewer.tabs.selectTabViewItem(first.item)
        try check(pane.share.state == .on && pane.confirm.state == .on, "returning restores the workbook's approval")
        pane.input.string = "FINISH_A"
        pane.send()
        try await wait("The fixture did not start a read in A") {
            (await text(pane)).contains("Reading A after the switch.")
        }
        viewer.tabs.selectTabViewItem(second.item)
        try Data().write(to: storage.appendingPathComponent("finish-stream"))
        try await wait("A's reply did not finish before following B") { !pane.isBusy && pane.workbookID == second.id }
        try check(pane.input.string == "Keep this draft for B", "natural reply completion follows the most recent workbook")
        viewer.tabs.selectTabViewItem(first.item)
        try await wait("A did not keep its completed response") {
            (await text(pane)).contains("Synthetic workbook A data checked after switching.")
        }
        try check(true, "a streamed data read after switching stays scoped to the original approved workbook")
        pane.input.string = "STOP_A"
        pane.send()
        try await wait("The fixture did not stream in A") {
            guard pane.isBusy else { return false }
            return (await text(pane)).contains("Streaming for A.")
        }
        viewer.tabs.selectTabViewItem(second.item)
        let report = viewer.makeReport()
        try check(pane.workbookID == first.id && pane.isBusy, "a report and a new workbook do not retarget a streaming reply")
        pane.stop()
        try await wait("Stop did not switch to the pending workbook") { !pane.isBusy && pane.workbookID == second.id }
        try check(pane.input.string == "Keep this draft for B", "following the last workbook restores its own draft")
        let restored = await text(pane)
        try check(!restored.contains("Streaming for A."), "the stopped partial reply stays in its original transcript")
        viewer.tabs.selectTabViewItem(first.item)
        try await wait("The stopped reply was lost") { (await text(pane)).contains("Reply stopped before completion") }
        return report
    }

    func closeAndQuestionOnly(_ first: Document, _ second: Document) async throws {
        pane.input.string = "CLOSE_A"
        pane.send()
        try await wait("The fixture did not start the reply to close") {
            (await text(pane)).contains("Close-test stream for A.")
        }
        viewer.tabs.selectTabViewItem(second.item)
        pane.hide()
        try await wait("Closing the pane did not interrupt the reply and reject a late read") {
            !pane.isBusy && FileManager.default.fileExists(atPath: storage.appendingPathComponent("close-read-rejected").path)
        }
        try check(!pane.visible && pane.workbookID == first.id, "closing the dock stops sharing without switching the hidden conversation")
        try await toolbar(second, "worksheetAI")
        try await wait("The reopened dock did not follow the active workbook") { pane.visible && pane.workbookID == second.id }
        try check(!(await text(pane)).contains("Close-test stream for A."), "the reopened dock does not show the other workbook's partial reply")
        viewer.tabs.selectTabViewItem(first.item)
        try await wait("Closing the dock lost the original stopped reply") {
            let transcript = await text(pane)
            return transcript.contains("Close-test stream for A.") && transcript.contains("Reply stopped before completion")
        }
        openSharingOptions()
        pane.share.performClick(nil)
        openSharingOptions()
        let questionHint: NSTextField? = control("worksheet-ai-conversation-hint", in: pane.view)
        try check(pane.sharingButton.title == "Question only" && questionHint?.isHiddenOrHasHiddenAncestor == false
                  && questionHint?.stringValue.localizedCaseInsensitiveContains("full question each time") == true,
                  "question-only mode explains that each send needs the full question")
        pane.input.string = "QUESTION_ONLY"
        pane.send()
        try await wait("Question-only mode did not send a clean payload") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("General guidance without workbook data.")
        }
        try check(true, "question-only payload omits workbook, data tools and earlier chat")
        let questionOnlyReceipt = await lastReceipt()
        try check(questionOnlyReceipt.none && questionOnlyReceipt.lines.isEmpty, "a reply that reads no cells has no Data used details")
        // New conversation ends that: with nothing shared in the new conversation, the chat is sent again, from its start.
        try newConversation()
        try check(pane.sharingButton.title == "Workbook not shared", "a new conversation after sharing was withdrawn returns to the chat without workbook")
        pane.input.string = "NEW_CHAT_A"
        pane.send()
        try await wait("The new conversation's first question was not answered") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("NEW_CHAT_A answered.")
        }
        try check(true, "the new conversation sends none of the earlier, shared conversation")
    }

    func methodMarkers() async throws {
        // Markers wherever a real reply puts them: after a sentence, in a list item, in backticks; never inside code.
        let cases: [(String, String, [String])] = [
            ("Use this.\n[[method:TPaired]]\nThen check.", "Use this.\n\nThen check.", ["TPaired"]),
            ("I haven't run the test. [[method:TPaired]]", "I haven't run the test.", ["TPaired"]),
            ("Try [[method:TPaired]] or `[[method:Wilcoxon]]` here.", "Try or here.", ["TPaired", "Wilcoxon"]),
            ("- [[method:TPaired]]\n  1. `[[method:Wilcoxon]]`\n> [[method:TPaired]]", "\n\n", ["TPaired", "Wilcoxon", "TPaired"]),
            ("[[method:TPaired]] is the paired test", " is the paired test", ["TPaired"]),
            ("Use the guide.\n[[method:propensity-scores]]", "Use the guide.\n", ["propensity-scores"]),
            ("```r\n# [[method:TPaired]]\n```\n[[method:Wilcoxon]]", "```r\n# [[method:TPaired]]\n```\n", ["Wilcoxon"]),
            ("~~~~\n[[method:TPaired]]\n~~~\n[[method:TPaired]]\n~~~~\nafter [[method:Wilcoxon]]", "~~~~\n[[method:TPaired]]\n~~~\n[[method:TPaired]]\n~~~~\nafter", ["Wilcoxon"]),
            ("1. ```r\n   x <- '[[method:TPaired]]'\n   ```\n[[method:TPaired]]", "1. ```r\n   x <- '[[method:TPaired]]'\n   ```\n", ["TPaired"]),
            ("Inline ```code``` then [[method:TPaired]]", "Inline ```code``` then", ["TPaired"]),
            ("No marker: [[method:]] [[method:T Paired]] [method:TPaired]", "No marker: [[method:]] [[method:T Paired]] [method:TPaired]", [])
        ]
        for (reply, shown, ids) in cases {
            let read = WorksheetAIMarkers.read(reply)
            guard read.text == shown, read.ids == ids else {
                throw ChatGPTTutor.Failure(message: "Method markers misread in \(reply.debugDescription): \(read.text.debugDescription) \(read.ids)")
            }
        }
        try check(true, "method markers are read after a sentence, in a list item and in backticks, and never inside code (\(cases.count) cases)")
        pane.input.string = "INLINE_MARKER"
        pane.send()
        try await wait("The reply with markers inside its text did not arrive") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("Marker reply for the paired design.")
        }
        let markerReply = await text(pane)
        let paired: NSButton? = control("TPaired", in: pane.view), plot: NSButton? = control("BoxWhiskerPlot", in: pane.view)
        let code = try await pane.transcript.web.evaluateJavaScript(
            "document.querySelector('article.assistant:last-of-type code').textContent") as? String
        try check(!markerReply.contains("[[method:") && markerReply.contains("Marker reply for the paired design.")
                  && markerReply.contains("shows the pairs")
                  && paired?.isHiddenOrHasHiddenAncestor == false && plot?.isHiddenOrHasHiddenAncestor == false
                  && code?.contains("# [[method:TPaired]] stays in code") == true,
                  "a marker inside a sentence or in backticks is not shown, still offers its method, and code keeps its text")
    }

    func selectionAndOverview(_ first: Document) async throws {
        viewer.tabs.selectTabViewItem(first.item)
        try await wait("AI Assist did not return to workbook A") { pane.workbookID == first.id && !pane.isBusy }
        let beforeHeading = first.gridVersion
        try await grid(first, "statsDirectGrid.setCellText({col:1,row:0,text:'Qzheading'})")
        try await wait("The heading edit did not settle") { first.gridVersion > beforeHeading }

        try await grid(first, "statsDirectGrid.selectCells({x:1,y:2,width:1,height:1})")
        try await wait("The selection label did not show the current cell") {
            pane.selectionLabel.stringValue == "Current cell: Parametric!B3" && !pane.selectionLabel.isHidden
        }
        try check(true, "the pane's label follows the current cell")
        try await grid(first, "statsDirectGrid.selectCells({x:0,y:1,width:2,height:4})")
        try await wait("The selection label did not show the selected range") { pane.selectionLabel.stringValue == "Selection: Parametric!A2:B5" }
        let header: NSStackView? = control("worksheet-ai-header", in: pane.view)
        try check(header?.superview === pane.view && header.map(pane.selectionLabel.isDescendant(of:)) == true,
                  "the compact header shows the selected range in A1 notation")
        try await grid(first, "statsDirectGrid.clearSelection()")
        try await wait("Clearing the selection did not hide the label") { pane.selectionLabel.isHidden }
        try check(true, "with nothing selected the label is hidden")

        // Share A again: the earlier question-only check turned its sharing off.
        openSharingOptions()
        pane.share.performClick(nil)
        pane.confirm.performClick(nil)
        try check(pane.replyActivity.isHidden && pane.stopButton.isHidden, "Stop and progress are hidden while AI Assist is idle")
        guard let replyLabel: NSTextField = control("worksheet-ai-reply-label", in: pane.view) else {
            throw ChatGPTTutor.Failure(message: "The worksheet reply heading is missing.")
        }
        func replyPosition() -> NSRect {
            viewer.window.contentView?.layoutSubtreeIfNeeded()
            return pane.view.convert(replyLabel.bounds, from: replyLabel)
        }
        let idlePosition = replyPosition()
        pane.input.string = "OVERVIEW_A"
        pane.send()
        try check(pane.isBusy && !pane.replyActivity.isHidden && pane.replyActivity.label.stringValue == "Reply in progress…"
                  && !pane.stopButton.isHidden && pane.stopButton.isEnabled,
                  "Reply in progress… appears beside Stop as soon as a question is sent")
        try check(replyPosition() == idlePosition, "showing Stop and reply progress keeps Your reply in place")
        try await wait("The overview reply did not finish") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("Overview checked for A.")
        }
        try check(pane.replyActivity.isHidden && pane.replyActivity.spinner.isHidden && pane.stopButton.isHidden,
                  "Stop and progress go when the reply completes")
        try check(exists("overview-checked"), "the shared overview gives sheets, extents, column letters and the selection, but no headings or cell values")
        let overviewRead = try JSONSerialization.jsonObject(with: Data(contentsOf: storage.appendingPathComponent("overview-read.json"))) as? [String: Any]
        let headings = overviewRead?["headerRow"] as? Bool == true
        try check(headings && (overviewRead?["titles"] as? [String]) == ["Score", "Qzheading"],
                  "the row-1 headings travel only as the titles of a bounded read")
        let overviewLines = await lastReceipt().lines
        try check(overviewLines == ["Fictional.xlsx · Parametric · A1:B1 (headings), A2:B3 (part of the worksheet’s used range)"],
                  "Data used lists the range read and the headings sent as titles: \(overviewLines)")
        let summary = try await pane.transcript.web.evaluateJavaScript("document.querySelector('article > details[data-receipt] > summary').textContent") as? String
        try check(summary == "Data used", "the receipt is a Data used disclosure under the reply")
    }

    func clarificationCard(_ first: Document) async throws {
        pane.input.string = "CLARIFY_A"
        pane.send()
        try await wait("The clarifying question did not appear") { !pane.isBusy && pane.clarification != nil }
        let question: NSTextField? = control("worksheet-ai-clarification-question", in: pane.view)
        let independent: NSButton? = control("worksheet-ai-choice-independent", in: pane.view), unsure: NSButton? = control("worksheet-ai-choice-unsure", in: pane.view)
        let removed: [NSButton?] = ["means", "ordered", "proportions"].map { control("worksheet-ai-choice-" + $0, in: pane.view) }
        let general: NSButton? = control("worksheet-ai-help-choose", in: pane.view)
        try check(question?.stringValue == "What sort of investigation are you tackling?"
                  && independent?.title == "Comparison of two independent groups" && unsure?.title == "I’m not sure"
                  && removed.allSatisfy({ $0 == nil }) && pane.clarification?.card.options.map(\.id) == ["independent", "within", "association", "agreement", "unsure"]
                  && independent?.isHiddenOrHasHiddenAncestor == false && general?.isHiddenOrHasHiddenAncestor != false,
                  "the assistant's clarifying question shows its fixed answers below the reply, in place of the general choices"
                  + " (\(question?.stringValue ?? "no question"); \(independent?.title ?? "no first answer"); \(unsure?.title ?? "no unsure"); general shown: \(general?.isHiddenOrHasHiddenAncestor == false))")
        try await wait("The card's selection was not read") { pane.guidanceFingerprint != nil }
        // A click that arrives before the page reports a new selection, which it does once the selection settles.
        let earlyToken = pane.guidanceToken
        try await grid(first, "statsDirectGrid.selectCells({x:1,y:1,width:1,height:2})")
        let early = await pane.answerClarification("independent", token: earlyToken)
        let earlyTranscript = await text(pane)
        try check(!early && pane.clarification != nil && !pane.isBusy && !earlyTranscript.contains("My investigation is a comparison of two independent groups."),
                  "a click delivered before the page reports a new selection is refused against the live grid")
        // Areas are listed in the order selected, the current one last. Five read "A1,B1,C1,D1,…", so a change to the
        // fifth, the current one, leaves the caption, and the page, quiet.
        try await grid(first, "statsDirectGrid.selectCells({x:4,y:0,width:1,height:1,stack:[0,1,2,3].map(x => ({x, y:0, width:1, height:1}))})")
        try await wait("The five-area selection was not shown") { pane.selectionLabel.stringValue == "Selection: Parametric!A1,B1,C1,D1,…" }
        try await wait("The card's selection was not read again") { pane.guidanceFingerprint != nil }
        let captionToken = pane.guidanceToken
        try await grid(first, "statsDirectGrid.selectCells({x:5,y:0,width:1,height:1,stack:[0,1,2,3].map(x => ({x, y:0, width:1, height:1}))})")
        try await Task.sleep(for: .milliseconds(400))
        try check(pane.guidanceToken == captionToken, "the page reports nothing for a change its short caption does not show")
        let hidden = await pane.answerClarification("independent", token: captionToken)
        try check(!hidden && pane.clarification != nil && !pane.isBusy, "a click after a change the caption does not show is refused against the live grid")
        // Sparse whole rows: 2, 3, 6 and 2, 4, 6 share the caption "2:6 (some rows)" but not the fingerprint.
        try await grid(first, "statsDirectGrid.selectRows([[1,3],[5,6]])")
        try await wait("The sparse rows were not shown") { pane.selectionLabel.stringValue == "Selection: Parametric!2:6 (some rows)" }
        try await wait("The card's selection was not read for the sparse rows") { pane.guidanceFingerprint != nil }
        let rowsToken = pane.guidanceToken
        try await grid(first, "statsDirectGrid.selectRows([[1,2],[3,4],[5,6]])")
        try await Task.sleep(for: .milliseconds(400))
        try check(pane.guidanceToken == rowsToken, "the page reports nothing when sparse rows change under the same caption")
        let sparse = await pane.answerClarification("independent", token: rowsToken)
        try check(!sparse && pane.clarification != nil, "a click after sparse rows changed under the same caption is refused against the live grid")
        // The header-row setting changes what a read sends without advancing any revision. The page reports it, as a
        // distribution card must be read again, and the live grid would refuse the click anyway.
        try await wait("The card's selection was not read after the sparse-row refusal") { pane.guidanceFingerprint != nil }
        let headerToken = pane.guidanceToken
        try await grid(first, "document.querySelector('.worksheet-options input[type=checkbox]').click()")
        try await Task.sleep(for: .milliseconds(400))
        try check(pane.guidanceToken != headerToken, "the page reports a change of the header-row setting, which draws the card again")
        let afterToggle = await pane.answerClarification("independent", token: headerToken)
        try check(!afterToggle && pane.clarification != nil, "a click after the header-row setting changed is refused against the live grid")
        try await grid(first, "document.querySelector('.worksheet-options input[type=checkbox]').click()")
        let headerRestored = try await first.web.evaluateJavaScript("document.querySelector('.worksheet-options input[type=checkbox]').checked") as? Bool
        try check(headerRestored == true, "the header-row setting is back on for the reads that follow")
        let staleToken = pane.guidanceToken
        try await grid(first, "statsDirectGrid.selectCells({x:0,y:1,width:1,height:3})")
        try await wait("A selection change did not retire the card's token") { pane.guidanceToken != staleToken }
        let afterSelection = await pane.answerClarification("independent", token: staleToken)
        try check(!afterSelection && pane.clarification != nil && !pane.isBusy,
                  "a late click on the card drawn before the selection changed is refused")
        let editToken = pane.guidanceToken, beforeEdit = first.gridVersion
        try await grid(first, "statsDirectGrid.setCellText({col:2,row:4,text:'5'})")
        try await wait("An edit did not retire the card's token") { first.gridVersion > beforeEdit && pane.guidanceToken != editToken }
        let afterEdit = await pane.answerClarification("independent", token: editToken)
        try check(!afterEdit && pane.clarification != nil, "a late click on the card drawn before an edit is refused")
        try await wait("The card's selection was not read after the edit") { pane.guidanceFingerprint != nil }
        // Keyboard focus on an answer stays on it when the card is drawn again. Buttons take focus only with Full
        // Keyboard Access, so without it the check is reported and skipped.
        let focusTarget: NSButton? = control("worksheet-ai-choice-within", in: pane.view)
        if let focusTarget, viewer.window.makeFirstResponder(focusTarget), viewer.window.firstResponder === focusTarget {
            let focusToken = pane.guidanceToken
            try await grid(first, "statsDirectGrid.selectCells({x:2,y:2,width:1,height:1})")
            try await wait("A selection change did not draw the card again") { pane.guidanceToken != focusToken }
            let responder = viewer.window.firstResponder as? WorksheetAIChoiceButton
            try check(responder?.choice == "within" && responder?.token == pane.guidanceToken && responder !== focusTarget,
                      "keyboard focus stays on the same answer when the card is drawn again")
            try await wait("The card's selection was not read after the redraw") { pane.guidanceFingerprint != nil }
        } else {
            print("INFO: answer buttons do not take keyboard focus here (Full Keyboard Access is off); focus across a redraw not exercised")
        }
        let current: NSButton? = control("worksheet-ai-choice-independent", in: pane.view)
        let turns = startedTools().count
        current?.performClick(nil)
        try await wait("The independent investigation did not bring up clarification of scale locally") {
            pane.clarification?.card.dimension == "scale" && pane.guidanceFingerprint != nil
        }
        try check((await text(pane)).contains("My investigation is a comparison of two independent groups.")
                  && !pane.isBusy && startedTools().count == turns,
                  "the independent investigation opens a local scale card even when the tutor asked the goal")
    }

    func agreementHelp(_ previous: Document) async throws {
        viewer.newWorksheet()
        guard let workbook = viewer.active, workbook !== previous, workbook.kind == "grid" else {
            throw ChatGPTTutor.Failure(message: "The agreement Help fixture did not open a worksheet")
        }
        try await wait("AI Assist did not follow the agreement Help worksheet") {
            pane.visible && pane.workbookID == workbook.id && workbook.pendingWorkbook == nil && !workbook.web.isLoading
        }
        // The load callback can finish before React rebinds the bridge to its sheet.
        // Wait for the live grid to report the range before editing the fixture.
        try await select(workbook, "selectCells({x:0,y:0,width:1,height:2})", "Selection: Sheet 1!A1:A2")
        try await grid(workbook, "statsDirectGrid.setCellText({col:0,row:0,text:'7'})")
        try await wait("The agreement Help worksheet did not receive data") { workbook.aiWorksheet?.hasData == true }
        try check(pane.share.state == .off, "the agreement Help regression uses a workbook with sharing off")

        func clickAnswer(_ choice: String, for dimension: String) async throws {
            try await wait("The agreement Help flow did not show its \(dimension) card") {
                !pane.isBusy && pane.clarification?.card.dimension == dimension && pane.guidanceFingerprint != nil
            }
            guard let answer: NSButton = control("worksheet-ai-choice-" + choice, in: pane.view),
                  answer.isEnabled, !answer.isHiddenOrHasHiddenAncestor else {
                throw ChatGPTTutor.Failure(message: "The agreement Help flow did not show the \(choice) answer")
            }
            answer.performClick(nil)
        }

        pane.input.string = "Help me choose a method for two measurements."
        pane.send()
        try await clickAnswer("agreement", for: "goal")
        try await clickAnswer("unsure", for: "scale")
        try await wait("The unsure agreement answer did not send the Agreement Help topic") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("Agreement Help reached the provider.")
        }
        try check(pane.share.state == .off && pane.clarification == nil,
                  "Assess agreement then I’m not sure sends the packaged Agreement Help on the scale follow-up, without workbook data")

        try newConversation()
        pane.input.string = "For a new investigation, help me identify the measurement scale."
        pane.send()
        try await clickAnswer("unsure", for: "scale")
        try await wait("The new conversation still used the previous agreement goal") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("Independent-groups Help reached the provider.")
        }
        try check(true, "New conversation clears the agreement goal for other measurement-scale follow-ups")

        pane.input.string = "SCROLL_LONG"
        pane.send()
        try await wait("The long unshared reply did not reach the transcript") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("End of the first long reply.")
        }
        let scrolledUp = try await pane.transcript.web.evaluateJavaScript("""
            (() => { const chat = document.getElementById('messages'); chat.scrollTop = 0;
                    return chat.scrollHeight > chat.clientHeight * 2 && chat.scrollTop === 0; })()
            """) as? Bool
        try check(scrolledUp == true, "the transcript can be scrolled up before the next question")
        pane.input.string = "SCROLL_LATEST"
        pane.send()
        let tailVisible = """
            (() => { const chat = document.getElementById('messages');
                    return chat.scrollHeight - chat.clientHeight - chat.scrollTop < 3; })()
            """
        try await wait("The newest reply did not scroll into view while streaming") {
            guard pane.isBusy, (await text(pane)).contains("Streaming the newest reply.") else { return false }
            return (try? await pane.transcript.web.evaluateJavaScript(tailVisible)) as? Bool == true
        }
        try check(true, "sending after reading an older reply brings the streaming reply into view")
        let shrank = try await pane.transcript.web.evaluateJavaScript("""
            (() => { const chat = document.getElementById('messages'); const top = chat.scrollTop;
                chat.style.height = (chat.clientHeight - 125) + 'px'; chat.scrollTop = top;
                return chat.clientHeight > 0 && chat.scrollHeight - chat.clientHeight - chat.scrollTop > 80; })()
            """) as? Bool
        try check(shrank == true, "shrinking the transcript hides the end of the streaming reply")
        try Data().write(to: storage.appendingPathComponent("shrink-scroll-reply"))
        do {
            try await wait("The reply went out of view when the transcript shrank") {
                guard pane.isBusy, (await text(pane)).contains("The reply grew when the view got shorter.") else { return false }
                return (try? await pane.transcript.web.evaluateJavaScript(tailVisible)) as? Bool == true
            }
        } catch {
            let state = try await pane.transcript.web.evaluateJavaScript("""
                (() => { const chat = document.getElementById('messages');
                    return JSON.stringify({top:chat.scrollTop, height:chat.clientHeight, extent:chat.scrollHeight,
                        latest:chat.lastElementChild?.textContent, selection:!window.getSelection().isCollapsed}); })()
                """) as? String
            throw ChatGPTTutor.Failure(message: "\(error.localizedDescription). Still busy: \(pane.isBusy). \(state ?? "")")
        }
        try check(true, "the transcript keeps following the reply after the viewport shrinks")
        _ = try await pane.transcript.web.evaluateJavaScript("""
            (() => { const chat = document.getElementById('messages'); chat.style.removeProperty('height'); chat.scrollTop = 0; })()
            """)
        try Data().write(to: storage.appendingPathComponent("advance-scroll-reply"))
        try await wait("The chat jumped away from earlier messages during a reply") {
            guard pane.isBusy, (await text(pane)).contains("The reply grew while reading.") else { return false }
            return (try? await pane.transcript.web.evaluateJavaScript("document.getElementById('messages').scrollTop < 3")) as? Bool == true
        }
        try check(true, "scrolling up during a reply preserves the earlier reading position")
        _ = try await pane.transcript.web.evaluateJavaScript("(() => {const chat = document.getElementById('messages'); chat.scrollTop = chat.scrollHeight;})()")
        try Data().write(to: storage.appendingPathComponent("finish-scroll-reply"))
        try await wait("The completed reply did not stay in view") {
            guard !pane.isBusy, (await text(pane)).contains("End of the latest reply.") else { return false }
            return (try? await pane.transcript.web.evaluateJavaScript(tailVisible)) as? Bool == true
        }
        try check(!(await text(pane)).contains("General guidance · No worksheet cells read for this reply"),
                  "a reply that reads no worksheet cells stays in view and has no empty receipt")

        returnTo(previous)
        try await wait("AI Assist did not return to the worksheet before the agreement Help check") {
            pane.workbookID == previous.id
        }
        viewer.remove(workbook)
    }

    func stoppedAndRefusedReads(_ first: Document) async throws {
        pane.input.string = "READ_STOP_A"
        pane.send()
        try await wait("The fixture did not read before stopping") { exists("read-served") }
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        let stopPosition = pane.view.convert(pane.stopButton.bounds, from: pane.stopButton)
        pane.stop()
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        try check(!pane.isBusy || pane.view.convert(pane.stopButton.bounds, from: pane.stopButton) == stopPosition,
                  "Stop stays in place while the status changes to Stopping")
        try check(!pane.isBusy || pane.replyActivity.label.stringValue == "Stopping…", "Stop shows that the reply is stopping")
        try check(pane.replyActivity.spinner.isHidden, "requesting Stop immediately stops the worksheet spinner")
        try await wait("Stop did not end the reply") { !pane.isBusy }
        try check(pane.replyActivity.isHidden, "Reply in progress… goes when the reply is stopped")
        let readLine = "Fictional.xlsx · Parametric · A1 (headings), A2 (part of the worksheet’s used range)"
        let stoppedLines = await lastReceipt().lines
        try check((await text(pane)).contains("[Reply stopped before any text.]") && stoppedLines == [readLine],
                  "a reply stopped after a read but before any text keeps its Data used receipt: \(stoppedLines)")
        try check(pane.input.string == "READ_STOP_A", "after Stop the question waits in the composer, as on Windows")

        // Stopped after a sent read and some streamed text: the partial text keeps the receipt.
        pane.input.string = "READ_TEXT_STOP_A"
        pane.send()
        try await wait("The fixture did not stream after its read") {
            guard exists("text-streamed") else { return false }
            return (await text(pane)).contains("Partial text after a read.")
        }
        pane.stop()
        try await wait("Stop did not end the streamed reply") { !pane.isBusy }
        let streamedLines = await lastReceipt().lines
        try check((await text(pane)).contains("[Reply stopped before completion.]") && streamedLines == [readLine],
                  "a reply stopped after a read and some text keeps its partial text and its receipt: \(streamedLines)")

        pane.input.string = "READ_FAIL_A"
        pane.send()
        try await wait("The failed reply did not end") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("[No reply was received.]")
        }
        let failedLines = await lastReceipt().lines
        try check(pane.replyActivity.isHidden && pane.replyActivity.spinner.isHidden, "a failed reply clears worksheet progress")
        try check(failedLines == [readLine] && pane.input.string == "READ_FAIL_A",
                  "a reply that fails after a read keeps its receipt and returns the question to the composer: \(failedLines)")
        pane.input.string = ""

        // Codex's boundary: two cells within the grid's character limit whose result exceeds the tutor's byte limit.
        let beforeBig = first.gridVersion
        _ = try await first.web.callAsyncJavaScript("""
            const cell = '\\\\'.repeat(20000);
            statsDirectGrid.setCellText({col:3,row:1,text:cell});
            statsDirectGrid.setCellText({col:3,row:2,text:cell});
            return true;
            """, arguments: [:], in: nil, contentWorld: .page)
        try await wait("The large cells did not settle") { first.gridVersion >= beforeBig + 2 }
        pane.input.string = "READ_BIG_A"
        pane.send()
        try await wait("The refused read did not end its reply") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("Big read refused.")
        }
        let big = await lastReceipt()
        try check(big.lines.isEmpty && big.none, "a read the tutor refuses as too large never appears in Data used: \(big.lines)")

        // A read that was sent, then one refused as too large, in one reply: only the first counts, in Data used and in
        // the R data that Open in R gives the reply's code.
        pane.input.string = "READ_MIX_A"
        pane.send()
        try await wait("The mixed reply did not finish") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("Mixed reads.")
        }
        let mixed = await lastReceipt()
        try check(mixed.lines == [readLine], "after a sent read and a refused one, Data used lists only the sent read: \(mixed.lines)")
        _ = try await pane.transcript.web.evaluateJavaScript("""
            (() => { const rows = document.querySelectorAll('article.assistant'), last = rows[rows.length - 1];
              last.querySelector('details[data-r-block]').open = true; last.querySelector('[data-code=r]').click(); return true; })()
            """)
        try await wait("Open in R did not open the mixed reply's code") { viewer.active?.rConsolePane != nil && viewer.active !== first }
        let mixedReview = viewer.active!
        let mixedSource = mixedReview.rConsolePane?.sourceText ?? ""
        try check(mixedSource.contains("142741") && !mixedSource.contains(String(repeating: "\\", count: 100)),
                  "Open in R carries the sent read's values and none of the refused read's")
        viewer.remove(mixedReview)
        viewer.tabs.selectTabViewItem(first.item)
        try await wait("AI Assist did not return to workbook A after Open in R") { pane.workbookID == first.id }
    }

    func headingsAndHeldReads(_ first: Document) async throws {
        let readLine = "Fictional.xlsx · Parametric · A1 (headings), A2 (part of the worksheet’s used range)"
        // A real heading that reads like the stand-in still counts (Codex's recheck); a blank one does not (the node
        // and receipt-rule checks).
        let beforeHeadings = first.gridVersion
        try await grid(first, "statsDirectGrid.setCellText({col:2,row:0,text:'Column C'})")
        try await wait("The heading edit did not settle") { first.gridVersion > beforeHeadings }
        pane.input.string = "READ_PLACEHOLDER_A"
        pane.send()
        try await wait("The heading read did not finish") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("Placeholder heading read.")
        }
        let placeholder = await lastReceipt().lines
        try check(placeholder == ["Fictional.xlsx · Parametric · C1 (headings), C2 (part of the worksheet’s used range)"],
                  "a heading that reads \"Column C\" is listed as sent: \(placeholder)")

        // The same boundary without a provider: a read waits until the tutor reports its result sent, as it does not
        // when Stop comes first or the result is refused.
        let direct = ScriptAIContext(viewer: viewer, script: nil, workbook: first, usesSessionConsent: false, worksheetAssist: true) { true }
        let held = try await direct.call("statsdirect_read_data", ["documentId": first.id, "columns": [0], "firstRow": 2, "lastRow": 2])
        try check(direct.reads.isEmpty && direct.rData.isEmpty,
                  "a read made but not reported sent adds neither a Data used line nor R data")
        direct.delivered("statsdirect_read_data", held)
        direct.delivered("statsdirect_read_data", held)
        direct.delivered("statsdirect_workspace", held)
        let heldID = held["datasetId"] as? String ?? "missing"
        try check(WorksheetAIRead.ranges(columns: [3, 0, 1], headingColumns: [0, 3], firstRow: 2, lastRow: 5)
                  == ["A1 (headings)", "D1 (headings)", "A2:B5", "D2:D5"]
                  && ScriptAIContext.receipt(["sheet": "S", "firstRow": 2, "lastRow": 3, "headerRow": true,
                                              "columns": [["index": 0, "title": "Before"], ["index": 2, "title": "Column C"]]],
                                             used: nil, headings: [0], workbook: "W.xlsx")?.ranges == ["A1 (headings)", "A2:A3", "C2:C3"]
                  && ScriptAIContext.receipt(["sheet": "S", "firstRow": 2, "lastRow": 3, "headerRow": true,
                                              "columns": [["index": 0, "title": "Before"], ["index": 2, "title": "Column C"]]],
                                             used: nil, headings: [0, 2], workbook: "W.xlsx")?.ranges == ["A1 (headings)", "C1 (headings)", "A2:A3", "C2:C3"]
                  && ScriptAIContext.receipt(["sheet": "S", "firstRow": 2, "lastRow": 3, "headerRow": false,
                                              "columns": [["index": 0, "title": "Column A"]]],
                                             used: nil, headings: [0], workbook: "W.xlsx")?.ranges == ["A2:A3"],
                  "receipts group adjacent columns and list the headings whose cells hold text, whatever their text")
        try check(direct.reads.map(\.line) == [readLine] && direct.rData.components(separatedBy: heldID).count == 2 && direct.rData.contains("142741"),
                  "once reported sent, the read joins Data used and the R data, once")

        let rowsBefore = await assistantRows()
        let dock = pane.view.frame.width
        applySize("narrowest", dock: dock)
        pane.input.string = "HOLD_A"
        pane.send()
        try await wait("The held question did not reach the fixture") {
            (try? String(contentsOf: storage.appendingPathComponent("requests.jsonl"), encoding: .utf8))?.contains("HOLD_A") == true
        }
        try await wait("The conversation did not fit the narrowest worksheet dock") {
            guard let web = pane.transcript.web, let width = try? await web.evaluateJavaScript("window.innerWidth") as? Double else { return false }
            return abs(width - Double(web.bounds.width)) < 2 && abs(pane.view.frame.width - (340 - viewer.workspaceSplit.dividerThickness)) < 0.5
        }
        let activity = pane.replyActivity
        // Not to depend on whether this Mac's screen shows the test window.
        activity.windowIsVisible = { _ in true }
        let status = activity.label
        let stop = pane.view.convert(pane.stopButton.bounds, from: pane.stopButton)
        let indicator = pane.view.convert(activity.bounds, from: activity)
        try check(!activity.isHiddenOrHasHiddenAncestor && status.stringValue == "Reply in progress…"
                  && status.identifier?.rawValue == "worksheet-ai-reply-activity"
                  && activity.spinner.isHidden == NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
                  && status.bounds.width >= status.intrinsicContentSize.width - 0.5 && indicator.maxX <= pane.view.bounds.maxX
                  && stop.maxX <= indicator.minX && pane.stopButton.isEnabled,
                  "the narrowest worksheet dock shows Stop, the full status and the motion-aware indicator on one row")
        // The longest words of the line, for a busy Google, may be cut there, but not their first sentence. Stop stays in view.
        activity.gemini = .quiet
        pane.view.layoutSubtreeIfNeeded()
        let sentence = NSTextField(labelWithString: "Google may be busy.")
        sentence.font = status.font
        let stopNow = pane.view.convert(pane.stopButton.bounds, from: pane.stopButton)
        try check(status.stringValue == GeminiActivity.quiet.words && status.bounds.width >= sentence.intrinsicContentSize.width + 12
                  && stopNow.width >= stop.width - 0.5 && stopNow.minX >= 0 && pane.view.convert(activity.bounds, from: activity).maxX <= pane.view.bounds.maxX,
                  "the narrowest worksheet dock says that Google may be busy beside Stop")
        activity.gemini = nil
        _ = snapshot("pending-reply")
        applySize("normal", dock: dock)
        pane.stop()
        try await wait("Stop did not end the held reply") { !pane.isBusy }
        try check(await assistantRows() == rowsBefore && pane.replyActivity.isHidden, "Stop before any read or text adds no reply and no receipt")
        // One sentence of StatsDirect's own names the receipt and is an ordinary message of the conversation: the line a turn
        // keeps when it read worksheet cells and then asked for a report. It is set aside before looking for receipt wording.
        let log = ((try? String(contentsOf: storage.appendingPathComponent("requests.jsonl"), encoding: .utf8)) ?? "")
            .replacingOccurrences(of: WorksheetAIPane.worksheetReadBeforeReportNote, with: "")
        try check(!log.isEmpty && !log.contains("Data used") && !log.contains("(headings)") && !log.contains("part of the worksheet"),
                  "no receipt reaches the provider in any request, including the shared follow-ups after it")
    }

    func starterButtons() async -> [String] {
        (try? await pane.transcript.web.evaluateJavaScript("""
            [...document.querySelectorAll('#messages [role="group"][aria-label="Getting started with a workbook"] > button')]
                .filter(button => button.getClientRects().length && !button.disabled)
                .map(button => button.textContent)
            """)) as? [String] ?? []
    }

    func checkWorkbookStarterPresentation(_ workbook: Document) async throws {
        let web = pane.transcript.web!
        let dock = pane.view.frame.width
        defer { applySize("normal", dock: dock) }

        let accessibility = """
            (() => {
                const group = document.querySelector('#messages .worksheet-starters');
                const buttons = [...group.children];
                const names = ['Open example workbook', 'Workbook help'];
                const descriptions = ['Opens the bundled example workbook in a new tab.', 'Opens the Help topic about workbooks.'];
                if (group.getAttribute('role') !== 'group' || group.getAttribute('aria-label') !== 'Getting started with a workbook'
                    || group.closest('[aria-hidden=true]') || buttons.length !== 2) return false;
                const previous = document.activeElement;
                try {
                    return buttons.every((button, index) => {
                        button.focus({preventScroll: true});
                        return button.tagName === 'BUTTON' && button.type === 'button' && !button.disabled && button.tabIndex === 0
                            && button.textContent === names[index] && button.title === descriptions[index]
                            && document.activeElement === button;
                    });
                } finally {
                    document.activeElement?.blur();
                    previous?.focus({preventScroll: true});
                }
            })()
            """
        try await wait("The empty workbook did not expose two named, described and focusable buttons in the starter group") {
            (try? await web.evaluateJavaScript(accessibility)) as? Bool == true
        }
        try check(true, "the starter group and both controls expose accessible names, descriptions and keyboard focus in the transcript")
        let narrowest = 340 - viewer.workspaceSplit.dividerThickness
        let layout = """
            (() => {
                const messages = document.getElementById('messages');
                const group = messages?.querySelector('.worksheet-starters');
                if (!group || group.children.length !== 2) return null;
                const viewport = messages.getBoundingClientRect();
                const buttons = [...group.children];
                const rects = buttons.map(button => button.getBoundingClientRect());
                const [a, b] = rects;
                const overlaps = Math.min(a.right, b.right) - Math.max(a.left, b.left) > 0.5
                    && Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 0.5;
                const complete = buttons.every((button, index) => {
                    const range = document.createRange();
                    range.selectNodeContents(button);
                    const words = [...range.getClientRects()];
                    const rect = rects[index];
                    return rect.width > 0 && rect.height > 0 && rect.left >= viewport.left - 0.5
                        && rect.right <= viewport.right + 0.5 && words.length > 0 && words.every(word =>
                            word.left >= rect.left - 0.5 && word.right <= rect.right + 0.5
                            && word.top >= rect.top - 0.5 && word.bottom <= rect.bottom + 0.5);
                });
                return {width: window.innerWidth, fits: complete && !overlaps && messages.scrollWidth <= messages.clientWidth};
            })()
            """
        for size in ["narrowest", "minimum"] {
            applySize(size, dock: dock)
            var observation = "no starter layout"
            do {
                try await wait("The starter buttons did not fit at \(size)") {
                    guard let result = (try? await web.evaluateJavaScript(layout)) as? [String: Any] else { return false }
                    observation = "layout \(result), native width \(web.bounds.width), dock \(pane.view.frame.width)"
                    return pane.workbookID == workbook.id && viewer.active === workbook
                        && abs(pane.view.frame.width - narrowest) <= 0.5
                        && abs((result["width"] as? Double ?? 0) - Double(web.bounds.width)) < 2
                        && result["fits"] as? Bool == true
                }
            } catch {
                throw ChatGPTTutor.Failure(message: "\(error.localizedDescription): \(observation)")
            }
            try check(size != "minimum" || viewer.window.frame.size == viewer.window.minSize,
                      "both starter buttons and all their text fit at \(size) width without overlap or horizontal scrolling")
        }
    }

    private func clickInlineClarification(_ id: String, dimension: String? = nil) async throws {
        try await wait("The live inline button \(id) did not appear") {
            guard !pane.isBusy, pane.clarification?.card.dimension == dimension,
                  dimension == nil || pane.guidanceFingerprint != nil else { return false }
            return (try? await pane.transcript.web.callAsyncJavaScript("""
                const button = document.getElementById(id);
                return button instanceof HTMLButtonElement && !button.disabled
                    && !!button.closest('#messages section[data-worksheet-action]')
                    && button.getClientRects().length > 0;
                """, arguments: ["id": id], in: nil, contentWorld: .page)) as? Bool == true
        }
        _ = try await pane.transcript.web.callAsyncJavaScript("""
            const button = document.getElementById(id);
            if (!(button instanceof HTMLButtonElement) || button.disabled)
                throw Error('No active inline action: ' + id);
            button.click();
            return true;
            """, arguments: ["id": id], in: nil, contentWorld: .page)
    }

    func clarificationProgress() async throws {
        guard let blank = viewer.active else {
            throw ChatGPTTutor.Failure(message: "The startup worksheet is unavailable")
        }
        try await toolbar(blank, "worksheetAI")
        try await wait("AI Assist did not reopen for the method selection check") {
            pane.visible && pane.workbookID == blank.id
        }
        let example = try await openSharedExample()
        try JSONSerialization.data(withJSONObject: ["Example": example.id])
            .write(to: storage.appendingPathComponent("workbooks.json"))
        try await select(example, "selectColumns([[0,2]])", "Selection: Parametric!A:B")

        func verify(_ answer: String, marker: String) async throws {
            try await wait("The mock tools did not reach the reply: \(answer)") {
                guard !pane.isBusy, pane.clarification == nil, pane.distribution == nil,
                      FileManager.default.fileExists(atPath: storage.appendingPathComponent(marker).path)
                else { return false }
                let noCard = (try? await pane.transcript.web.evaluateJavaScript(
                    "!document.querySelector('#messages section[data-worksheet-action]')")) as? Bool == true
                let reply = await text(pane)
                return noCard && reply.contains(answer)
                    && !reply.contains("Please select the study design shown below.")
                    && !reply.contains("Could you select the investigation goal shown in the chat?")
            }
        }

        try await clickInlineClarification("worksheet-ai-help-choose")
        try await clickInlineClarification("worksheet-ai-choice-within", dimension: "goal")
        try await clickInlineClarification("worksheet-ai-choice-nominal", dimension: "scale")
        try await verify("Do both conditions use the same categories?", marker: "paired-nominal-progress-checked")
        try check(true, "paired nominal guidance holds the goal, scale and pairing, rejects the t-test card and asks a useful follow-up")

        try check(replyFooterFrames() != nil && pane.sendButton.isEnabled,
                  "the labelled reply field and Send are visible below the transcript when a typed answer is needed")
        try check(viewer.window.makeFirstResponder(pane.input) && pane.input.string.isEmpty,
                  "the reply editor takes keyboard focus without inserting its label into the draft")
        let answer = "Yes, both conditions use the same two categories."
        pane.input.insertText(answer, replacementRange: pane.input.selectedRange())
        try check(pane.input.string == answer, "the reply editor accepts the typed answer")
        let beforeNewline = dataTraffic()
        await press(36, "\r", [.shift])
        try check(pane.input.string == answer + "\n" && !pane.isBusy && dataTraffic() == beforeNewline,
                  "Shift+Return inserts a newline in the reply without sending it")
        await press(36, "\r")
        try await verify("The paired design and scale still apply.", marker: "paired-nominal-text-checked")
        try check(pane.input.string.isEmpty, "Return sends the typed detail and continues the guide without reopening an answered card")

        try newConversation()
        openSharingOptions()
        pane.share.performClick(nil)
        pane.confirm.performClick(nil)
        try await wait("The new conversation did not accept explicit workbook sharing") {
            pane.share.state == .on && pane.confirm.state == .on && pane.sendButton.isEnabled
        }
        pane.input.string = "METHOD_SELECTION_RESTART"
        pane.send()
        try await clickInlineClarification("worksheet-ai-choice-association", dimension: "goal")
        try await clickInlineClarification("worksheet-ai-choice-nominal", dimension: "scale")
        try await verify("How is the other variable measured?", marker: "association-progress-checked")
        try check(true, "a fresh conversation can set a new goal and ask specifically about the other variable")
        try await unsureMethodGuide()
        try await intervalAnswerRouting(example)
    }

    private func unsureMethodGuide() async throws {
        let description = "I measured pain before and after treatment in the same patients."
        for signedIn in [false, true] {
            try newConversation()
            if !signedIn { viewer.chatGPTTutor.shutdown() }
            let quiet = dataTraffic(), lists = requested("model/list"), limits = requested("account/rateLimits/read")
            pane.input.string = description
            try await clickInlineClarification("worksheet-ai-help-choose")
            try await wait("The investigation card did not settle") {
                pane.clarification?.card.dimension == "goal" && pane.guidanceFingerprint != nil
            }
            let originalToken = pane.guidanceToken
            try await clickInlineClarification("worksheet-ai-choice-unsure", dimension: "goal")
            try await wait("I’m not sure left the investigation list on screen instead of asking about the study") {
                guard !pane.isBusy, pane.clarification == nil, pane.distribution == nil else { return false }
                let noButtons = (try? await pane.transcript.web.evaluateJavaScript(
                    "!document.querySelector('#worksheet-ai-help-choose, #worksheet-ai-choice-unsure')")) as? Bool == true
                let reply = await text(pane)
                return noButtons && reply.contains("What did you measure, and what would you like to find out?")
            }
            if !signedIn {
                try await wait("Selecting I’m not sure while signed out did not open AI Options") {
                    viewer.aiOptions.window.isVisible
                }
                try check((await text(pane)).contains("Connect to ChatGPT to send your reply.") && pane.input.string == description,
                          "AI Options keeps the study question visible and preserves the typed draft")
                // AI Options looks at the saved account when it opens (no browser, no download); the mock account returns.
                // While its window is open it then reads the model list and the allowance for that account. A slow machine
                // reaches that point before the window is closed and a fast one need not, so wait for it here: the question
                // that follows must be answered after those two reads as well.
                try await wait("AI Options did not read the model list and the allowance once the saved account was back") {
                    viewer.chatGPTTutor.account != nil && requested("model/list") > lists
                        && requested("account/rateLimits/read") > limits
                }
                try check(viewer.aiOptions.window.isVisible && dataTraffic() == quiet && pane.input.string == description,
                          "open AI Options reads the model list and the allowance for the saved account, and sends nothing else")
                viewer.aiOptions.window.performClose(nil)
                try await wait("AI Options did not close after I’m not sure, or the saved account was not checked") {
                    !viewer.aiOptions.window.isVisible && !viewer.openingTutorConnection
                        && viewer.chatGPTTutor.account != nil && !viewer.chatGPTTutor.isCheckingAccount
                }
            }
            let rows = await assistantRows()
            pane.helpChoose.performClick(nil)
            let late = await pane.answerClarification("unsure", token: originalToken)
            let displayedRows = await assistantRows()
            try check(!late && pane.clarification == nil && displayedRows == rows && dataTraffic() == quiet
                      && pane.input.string == description && viewer.window.firstResponder === pane.input,
                      "I’m not sure retires the card once, focuses the existing draft and sends nothing, signed in: \(signedIn)")
            pane.send()
            try await clickInlineClarification("worksheet-ai-choice-interval", dimension: "scale")
            try await wait("The description of the paired study did not reach the local size and shape check") {
                guard !pane.isBusy, pane.distribution?.card.kind == .paired else { return false }
                return (await self.text(self.pane)).contains("Local check found 9 complete pairs.")
            }
            try check(pane.share.state == .off && exists("unsure-goal-declined"),
                      "the assistant cannot repeat the declined goal list and a description advances to the paired check")
        }

        // A quantitative description can go straight to the paired distribution card, without
        // another button answer recording the goal. Check a later typed turn as well.
        try newConversation()
        try await clickInlineClarification("worksheet-ai-help-choose")
        try await clickInlineClarification("worksheet-ai-choice-unsure", dimension: "goal")
        try await wait("The local study question did not retire its card and focus the reply") {
            guard pane.clarification == nil, viewer.window.firstResponder === pane.input else { return false }
            return (await self.text(self.pane)).contains(WorksheetAIClarification.studyDescriptionQuestion)
        }
        pane.input.string = "I measured blood pressure in the same patients before and after treatment and want to know whether it changed."
        pane.send()
        try await wait("The blood pressure description did not reach the paired distribution card") {
            guard !pane.isBusy, pane.distribution?.card.kind == .paired else { return false }
            return (await self.text(self.pane)).contains("Local check found 9 complete pairs.")
        }
        let followUp = "What should I do next for these same patients?"
        for fresh in [false, true] {
            if fresh { try newConversation() }
            pane.input.string = followUp
            pane.send()
            try await wait("The assistant did not finish the follow-up about the same patients") {
                guard !pane.isBusy else { return false }
                return (await self.text(self.pane)).contains("Follow-up checked.")
            }
            // The answers last no longer than the method selection, as on Windows (tests/Learning/WorksheetUnsure.cs).
            try check(pane.clarification?.card.dimension == "goal" && pane.distribution == nil,
                      fresh ? "a new conversation can ask the investigation question again"
                          : "once a method has been offered, a new typed question starts a fresh method selection, and the assistant may offer the list again")
        }
    }

    private func intervalAnswerRouting(_ example: Document) async throws {
        func restartUnshared() async throws {
            try newConversation()
            try await wait("The interval route did not start a new conversation without workbook data") {
                !pane.isBusy && pane.share.state == .off && pane.sharingButton.title == "Workbook not shared"
            }
        }

        func expectPaired() async throws {
            try await wait("The interval route did not reach the local paired check") {
                guard !pane.isBusy, pane.clarification == nil,
                      pane.distribution?.card.kind.rawValue == "paired-interval" else { return false }
                return (await text(pane)).contains("Local check found 9 complete pairs. Shapiro–Wilk W = 0.9393, P = 0.5746.")
            }
        }

        let privateWords = ["test.xlsx", "PEFR Before", "PEFR After", "Parametric!A:B", "Card checks", "Group X", "Group Y", "Cards!Y1:Z8"]
        try JSONSerialization.data(withJSONObject: privateWords).write(to: storage.appendingPathComponent("private.json"))
        try await restartUnshared()
        try await clickInlineClarification("worksheet-ai-help-choose")
        try await clickInlineClarification("worksheet-ai-choice-within", dimension: "goal")
        try await wait("The guided scale card was not ready for typed input") {
            pane.clarification?.card.dimension == "scale" && pane.guidanceFingerprint != nil
        }
        let quiet = dataTraffic()
        pane.input.string = "Interval or ratio"
        pane.send()
        try await expectPaired()
        try check(pane.input.string.isEmpty && dataTraffic() == quiet,
                  "typing Interval or ratio after the paired goal checks nine pairs locally and consumes the reply")

        try await restartUnshared()
        try await clickInlineClarification("worksheet-ai-help-choose")
        try await clickInlineClarification("worksheet-ai-choice-within", dimension: "goal")
        try await wait("The scale card was not ready for an ordinary answer") {
            pane.clarification?.card.dimension == "scale" && pane.guidanceFingerprint != nil
        }
        try await sendOrdinaryAnswer("yes", "measurement-scale card, typed yes")

        try await restartUnshared()
        try await select(example, "selectCells({x:4,y:0,width:1,height:1,stack:[0,1,2,3].map(x => ({x, y:0, width:1, height:1}))})",
                         "Selection: Parametric!A1,B1,C1,D1,…")
        try await clickInlineClarification("worksheet-ai-help-choose")
        try await clickInlineClarification("worksheet-ai-choice-within", dimension: "goal")
        try await wait("The scale card was not drawn for the five-area selection") {
            pane.clarification?.card.dimension == "scale" && pane.guidanceFingerprint != nil
        }
        let readyToCheck = dataTraffic()
        let drawn = pane.guidanceToken
        // A change to the fifth area leaves the caption unchanged. The live fingerprint still has to reject the answer.
        try await grid(example, "statsDirectGrid.selectCells({x:5,y:0,width:1,height:1,stack:[0,1,2,3].map(x => ({x, y:0, width:1, height:1}))})")
        try check(pane.guidanceToken == drawn, "the fifth-area change has not replaced the scale card")
        pane.input.string = "Interval/ratio"
        pane.send()
        try await wait("The stale typed reply did not refresh the scale card") {
            pane.guidanceToken != drawn && pane.clarification?.card.dimension == "scale" && pane.guidanceFingerprint != nil
        }
        try check(pane.input.string == "Interval/ratio" && pane.distribution == nil && !pane.isBusy && dataTraffic() == readyToCheck,
                  "a stale typed scale answer is refused without losing the draft or sending it")
        let stale = pane.guidanceToken
        try await select(example, "selectColumns([[0,2]])", "Selection: Parametric!A:B")
        try await wait("The retained draft is still waiting for the new selection") {
            pane.guidanceToken != stale && pane.guidanceFingerprint != nil
        }
        pane.send()
        try await expectPaired()
        try check(pane.input.string.isEmpty && dataTraffic() == readyToCheck,
                  "the retained Interval/ratio reply uses the refreshed selection locally")

        try await restartUnshared()
        pane.input.string = "I measured the same people before and after treatment. Which test fits?"
        pane.send()
        try await wait("The assistant did not offer the scale card for the paired comparison in prose") {
            !pane.isBusy && pane.clarification?.card.dimension == "scale" && pane.guidanceFingerprint != nil
        }
        let afterHintedScale = dataTraffic()
        try await clickInlineClarification("worksheet-ai-choice-interval", dimension: "scale")
        try await expectPaired()
        try check(dataTraffic() == afterHintedScale,
                  "the model's scale card uses the stated paired goal and checks the nine pairs without another model call")

        let groups = try await cardWorkbook()
        try await restartUnshared()
        try await select(groups, "selectCells({x:24,y:0,width:2,height:8})", "Selection: Cards!Y1:Z8")
        pane.input.string = "What statistical method should I use for this measurement?"
        pane.send()
        try await wait("The assistant did not offer the scale card without a study goal") {
            !pane.isBusy && pane.clarification?.card.dimension == "scale" && pane.guidanceFingerprint != nil
        }
        let afterUnhintedScale = dataTraffic()
        try await clickInlineClarification("worksheet-ai-choice-interval", dimension: "scale")
        try await clickInlineClarification("worksheet-ai-choice-independent", dimension: "goal")
        try await wait("The selected independent goal did not go straight to the size and distribution card") {
            guard !pane.isBusy, pane.clarification == nil,
                  pane.distribution?.card.kind.rawValue == "independent-interval" else { return false }
            let shown = await text(pane)
            return shown.contains("Column 1: n = 7. Shapiro–Wilk W = 0.978, P = 0.9493.")
                && shown.contains("Column 2: n = 4. Shapiro–Wilk W = 0.9929, P = 0.9719.")
        }
        try check(dataTraffic() == afterUnhintedScale,
                  "an unhinted scale needs one local goal question, then retains the scale and checks both samples")

        try await restartUnshared()
        pane.input.string = "Help me choose a method for two measurements."
        pane.send()
        try await clickInlineClarification("worksheet-ai-choice-agreement", dimension: "goal")
        try await clickInlineClarification("worksheet-ai-choice-interval", dimension: "scale")
        try await wait("The quantitative agreement path did not reach the assistant") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("The confirmed goal is agreement. Consider the agreement between the measurements.")
        }
        try check(pane.clarification == nil && pane.distribution == nil,
                  "a known agreement goal keeps its quantitative scale without opening a paired or independent test card")
    }

    // Exercise the normal WebKit controls before selecting the native recovery controls for the existing suites.
    func inlineWorksheetControls() async throws {
        guard let original = viewer.active else {
            throw ChatGPTTutor.Failure(message: "The startup worksheet was unavailable for the inline tests")
        }
        let originalIDs = Set(viewer.documents.map(\.id))
        func guidedStartersAreRetired() async -> Bool {
            guard pane.visible, pane.offer == nil, pane.guidance.isHidden else { return false }
            let retired = try? await pane.transcript.web.evaluateJavaScript("""
                (() => {
                    const messages = document.getElementById('messages');
                    return !!messages && [...messages.querySelectorAll('article.assistant')].some(reply =>
                        reply.innerText.includes('It has checked your two selected columns'))
                        && !messages.querySelector('[data-worksheet-action=compare], [data-worksheet-action=confirm], '
                            + '#worksheet-ai-help-choose, #worksheet-ai-choose-method');
                })()
                """)
            return retired as? Bool == true
        }

        func action(_ kind: String, has id: String, after reply: String = "") async -> String? {
            let value = try? await pane.transcript.web.callAsyncJavaScript("""
                const transcript = document.getElementById('messages');
                const section = transcript?.querySelector('section[data-worksheet-action]');
                const control = document.getElementById(id);
                if (section?.dataset.worksheetAction !== kind || !section.contains(control) || !control.getClientRects().length)
                    return null;
                if (reply && (!section.previousElementSibling?.matches('article.assistant')
                    || !section.previousElementSibling.innerText.includes(reply))) return null;
                return section.dataset.token ?? null;
                """, arguments: ["kind": kind, "id": id, "reply": reply], in: nil, contentWorld: .page)
            return value as? String
        }

        func pressInline(_ id: String) async throws {
            _ = try await pane.transcript.web.callAsyncJavaScript("""
                const button = document.getElementById(id);
                if (!(button instanceof HTMLButtonElement) || button.disabled
                    || !button.closest('#messages section[data-worksheet-action]')) throw Error('No active inline action: ' + id);
                button.click();
                return true;
                """, arguments: ["id": id], in: nil, contentWorld: .page)
        }

        func buttonsInViewport(_ kind: String, names: [String]) async -> Bool {
            let web = pane.transcript.web!
            let clip = web.visibleRect
            guard !web.isHiddenOrHasHiddenAncestor, !clip.isEmpty else { return false }
            let top = web.isFlipped ? clip.minY - web.bounds.minY : web.bounds.maxY - clip.maxY
            let visible = try? await web.callAsyncJavaScript("""
                const transcript = document.getElementById('messages');
                const section = transcript?.querySelector(kind === 'empty' ? '.worksheet-starters' : 'section[data-worksheet-action]');
                if (!section || (kind !== 'empty' && section.dataset.worksheetAction !== kind)) return false;
                const bounds = transcript.getBoundingClientRect();
                const buttons = [...section.querySelectorAll('button')];
                return buttons.length === names.length && buttons.every((button, index) => {
                    const frame = button.getBoundingClientRect();
                    return button.textContent.trim() === names[index] && frame.width > 0 && frame.height > 0
                        && frame.top >= Math.max(bounds.top, nativeTop) - 1
                        && frame.bottom <= Math.min(bounds.bottom, nativeBottom) + 1
                        && frame.left >= bounds.left - 1 && frame.right <= bounds.right + 1;
                });
                """, arguments: ["kind": kind, "names": names, "nativeTop": Double(top), "nativeBottom": Double(top + clip.height)],
                in: nil, contentWorld: .page)
            return visible as? Bool == true
        }

        viewer.newWorksheet()
        guard let blank = viewer.active, blank.kind == "grid", blank !== original else {
            throw ChatGPTTutor.Failure(message: "The inline tests could not create a new blank worksheet")
        }
        try await wait("The blank worksheet's AI Assist toolbar command did not load") {
            (try? await blank.web.evaluateJavaScript("""
                !!document.querySelector('[data-command=worksheetAI]:not([disabled])')
                """)) as? Bool == true
        }
        try await toolbar(blank, "worksheetAI")
        let starters = ["Open example workbook", "Workbook help"]
        try await wait("The first blank conversation did not show both starters in its visible transcript") {
            guard pane.visible, pane.workbookID == blank.id, !pane.isBusy else { return false }
            return await buttonsInViewport("empty", names: starters)
        }
        try check(!shown("worksheet-ai-open-example") && !shown("worksheet-ai-workbook-help"),
                  "normal blank AI Assist opens with both starters visible in the transcript and no native footer duplicates")

        pane.input.string = "SCROLL_LONG"
        pane.send()
        try await wait("The long mock reply did not settle on a blank worksheet with its inline starters") {
            guard !pane.isBusy, (await text(pane)).contains("End of the first long reply.") else { return false }
            return await starterButtons() == starters
        }
        let earlier = try await pane.transcript.web.evaluateJavaScript("""
            (() => {
                const transcript = document.getElementById('messages');
                const section = transcript.querySelector('.worksheet-starters');
                transcript.scrollTop = 0;
                return transcript.scrollTop === 0 && section.getBoundingClientRect().top > transcript.getBoundingClientRect().bottom;
            })()
            """) as? Bool
        try check(earlier == true, "scrolling back in a long blank-workbook chat can take both starters out of view")
        pane.hide()
        try await toolbar(blank, "worksheetAI")
        try await wait("Reopening a blank workbook left its starters below the reading position") {
            guard pane.visible, pane.workbookID == blank.id else { return false }
            return await buttonsInViewport("empty", names: starters)
        }
        try check(true, "reopening AI Assist on the same blank workbook brings its starters into view without user scrolling")

        _ = try await pane.transcript.web.evaluateJavaScript("""
            document.querySelector('#messages .worksheet-starters [data-worksheet-starter=openExample]:enabled').click()
            """)
        try await wait("The inline Open example workbook button did not open the bundled workbook") {
            guard let doc = viewer.active, doc.workbookName == "test.xlsx", !originalIDs.contains(doc.id),
                  pane.workbookID == doc.id, doc.pendingWorkbook == nil, doc.aiWorksheet?.hasData == true else { return false }
            return await buttonsInViewport("compare", names: ["Help me choose a method", "Browse methods"])
        }
        guard let example = viewer.active else {
            throw ChatGPTTutor.Failure(message: "The bundled workbook did not stay in front for the inline tests")
        }
        let welcome = await text(pane)
        try check(welcome.contains("Ask for help analysing this workbook.")
                  && !shown("worksheet-ai-help-choose") && !shown("worksheet-ai-choose-method"),
                  "both populated-workbook actions are visible with the welcome text and have no native footer duplicates")

        let firstGuide = try await pane.transcript.web.evaluateJavaScript("""
            (() => {
                const button = document.getElementById('worksheet-ai-help-choose');
                window.oldInlineGuide = button;
                return button.closest('section[data-worksheet-action]').dataset.token;
            })()
            """) as? String
        viewer.tabs.selectTabViewItem(blank.item)
        try await wait("AI Assist did not switch to the blank workbook") {
            guard pane.workbookID == blank.id else { return false }
            return await starterButtons() == starters
        }
        viewer.tabs.selectTabViewItem(example.item)
        try await wait("Returning to a workbook did not renew its worksheet action token") {
            guard pane.workbookID == example.id,
                  let token = await action("compare", has: "worksheet-ai-help-choose") else { return false }
            return token != firstGuide
        }
        let oldGuideRefused = try await pane.transcript.web.callAsyncJavaScript("""
            const stale = window.oldInlineGuide;
            if (!stale || stale.isConnected) throw Error('The previous workbook button was not detached');
            stale.click();
            delete window.oldInlineGuide;
            return await window.webkit.messageHandlers.statsDirectAICopy.postMessage({});
            """, arguments: [:], in: nil, contentWorld: .page) as? Bool
        try check(oldGuideRefused == false && pane.clarification == nil,
                  "a detached workbook button stays stale when switching away and back")

        try await select(example, "selectColumns([[0,2]])", "Selection: Parametric!A:B")
        let quiet = dataTraffic()
        try await pressInline("worksheet-ai-help-choose")
        let goal = "What sort of investigation are you tackling?"
        try await wait("The investigation answers did not follow the local question in the transcript") {
            guard pane.clarification?.card.dimension == "goal", pane.guidanceFingerprint != nil else { return false }
            return await action("clarify", has: "worksheet-ai-choice-within", after: goal) != nil
        }
        try check(!shown("worksheet-ai-choice-within"), "the investigation answer is an inline button beneath the local question")
        try await pressInline("worksheet-ai-choice-within")

        let scale = "Select a measurement scale for the outcome."
        try await wait("The selected investigation did not show the inline scale answers") {
            guard pane.clarification?.card.dimension == "scale", pane.guidanceFingerprint != nil else { return false }
            return await action("clarify", has: "worksheet-ai-choice-interval", after: scale) != nil
        }
        // A stale ordinal answer would send to the provider. The live interval choice below stays local.
        let oldToken = try await pane.transcript.web.evaluateJavaScript("""
            (() => {
                const button = document.getElementById('worksheet-ai-choice-ordinal');
                window.oldInlineScaleAnswer = button;
                return button.closest('section[data-worksheet-action]').dataset.token;
            })()
            """) as? String
        try await select(example, "selectCells({x:0,y:0,width:2,height:10})", "Selection: Parametric!A1:B10")
        try await wait("The inline scale answer retained its old token after selecting a different range") {
            guard pane.guidanceFingerprint != nil,
                  let token = await action("clarify", has: "worksheet-ai-choice-interval", after: scale) else { return false }
            return token != oldToken
        }
        let acknowledged = try await pane.transcript.web.callAsyncJavaScript("""
            const stale = window.oldInlineScaleAnswer;
            if (!stale || stale.isConnected) throw Error('The old inline scale answer was not detached');
            stale.click();
            delete window.oldInlineScaleAnswer;
            return await window.webkit.messageHandlers.statsDirectAICopy.postMessage({});
            """, arguments: [:], in: nil, contentWorld: .page) as? Bool
        try check(acknowledged == false && pane.clarification?.card.dimension == "scale" && pane.distribution == nil,
                  "the native bridge refuses the detached scale answer carrying the former selection token")

        try await pressInline("worksheet-ai-choice-interval")
        try await wait("The live interval answer did not open the paired card under the local reply") {
            guard pane.distribution?.card.kind.rawValue == "paired-interval",
                  (await text(pane)).contains("Local check found 9 complete pairs.") else { return false }
            return await action("paired-interval", has: "worksheet-ai-card-normal", after: "It has checked your two selected columns") != nil
        }
        try check(!shown("worksheet-ai-card-normal"), "the paired diagnostics and method choices appear under their reply in the transcript")
        // The plot of the paired differences (Windows 5.3.43), drawn by Windows' own module in the conversation page: the card's
        // first button, collapsed; pressed, one point for each of the Example workbook's nine pairs under the card's results
        // and above its choices, the tie at 76 stacked; pressed again, gone.
        try await wait("The paired card's plot button did not reach the conversation") { await plotFigure()?["title"] as? String == "Plot paired differences" }
        let closedPlot = await plotFigure(), closedText = await text(pane)
        let collapsed: Bool = closedPlot?["figure"] as? Bool == false && closedPlot?["expanded"] as? String == "false"
        let leads: Bool = closedPlot?["first"] as? Bool == true
        let adviceGone: Bool = !closedText.contains("Also look at a plot of the differences.")
        try check(collapsed && leads && adviceGone,
                  "the paired card in the conversation offers Plot paired differences first, collapsed, in place of the advice to look at a plot")
        try await pressInline("worksheet-ai-card-plot")
        try await wait("Plot paired differences drew no plot in the conversation") { await plotFigure()?["figure"] as? Bool == true }
        let openPlot = await plotFigure() ?? [:], pagePlot = pane.distribution?.card.plot
        let plotToken = await action("paired-interval", has: "worksheet-ai-card-normal")
        let pefr: [Double] = [12, 41, 108, 76, 76, -2, 63, 72, 59]
        let readAsR: Bool = pagePlot?.values == pefr && pagePlot?.min == -2 && pagePlot?.max == 108
        let stacked: Bool = openPlot["dots"] as? Int == 9 && openPlot["bars"] as? Int == 0 && openPlot["lanes"] as? Int == 2
        let caption: String = openPlot["caption"] as? String ?? "", spoken: String = openPlot["label"] as? String ?? ""
        let named: Bool = caption == "PEFR Before − PEFR After · 9 complete pairs"
        let described: Bool = spoken.hasPrefix(caption + ". Paired differences, in ascending order: ") && spoken.hasSuffix("2, 12, 41, 59, 63, 72, 76, 76, 108.")
        let placed: Bool = openPlot["id"] as? String == "worksheet-ai-distribution-plot" && (openPlot["width"] as? Double ?? 0) > 100
        let ordered: Bool = openPlot["aboveChoices"] as? Bool == true && openPlot["belowResults"] as? Bool == true
        var drawnMessage: String = "Plot paired differences draws PEFR Before − PEFR After for the nine complete pairs (R: 12, 41, 108, 76, 76, -2, 63, 72, 59) "
        drawnMessage += "under the card's results and above its choices, the two 76s stacked, and describes them in words: \(openPlot)"
        try check(readAsR && stacked && named && described && placed && ordered, drawnMessage)
        let renamed: Bool = openPlot["title"] as? String == "Hide paired differences" && openPlot["expanded"] as? String == "true"
        let stillFirst: Bool = openPlot["first"] as? Bool == true
        try check(renamed && stillFirst && plotToken == pane.guidanceToken,
                  "with the plot shown the button reads Hide paired differences and says it is expanded, and the card's choices carry its new token")
        // The plot has a blue for each appearance. Only this window's appearance is changed, and it is put back.
        func plotColours() async -> [String] {
            (try? await pane.transcript.web.callAsyncJavaScript("""
                const figure = document.querySelector('figure.paired-difference-plot');
                const dot = figure?.querySelector('svg circle'), words = figure?.querySelector('svg text');
                if (!dot || !words) return [];
                return [getComputedStyle(figure).color, getComputedStyle(dot).fill, getComputedStyle(words).fill,
                        getComputedStyle(document.documentElement).backgroundColor,
                        String(matchMedia('(prefers-color-scheme: dark)').matches)];
                """, arguments: [:], in: nil, contentWorld: .page)) as? [String] ?? []
        }
        let plotWindow: NSWindow? = pane.view.window
        let appearanceBefore: NSAppearance? = plotWindow?.appearance
        plotWindow?.appearance = NSAppearance(named: .aqua)
        try await wait("The conversation did not take the light appearance") { await plotColours().last == "false" }
        let light: [String] = await plotColours()
        plotWindow?.appearance = NSAppearance(named: .darkAqua)
        try await wait("The conversation did not take the dark appearance") { await plotColours().last == "true" }
        let dark: [String] = await plotColours()
        plotWindow?.appearance = appearanceBefore
        let lightBlue: Bool = light.count == 5 && light[0] == "rgb(23, 94, 121)" && light[1] == light[0]
        let darkBlue: Bool = dark.count == 5 && dark[0] == "rgb(124, 196, 221)" && dark[1] == dark[0]
        let wordsFollow: Bool = light.count == 5 && dark.count == 5 && light[2] != dark[2] && light[3] != dark[3]
        try check(lightBlue && darkBlue && wordsFollow,
                  "the plot is drawn in its darker blue on the light appearance and its lighter blue on the dark one, and its words and ground follow the appearance: \(light) \(dark)")
        try await pressInline("worksheet-ai-card-plot")
        try await wait("Hide paired differences left the plot in the conversation") {
            guard let now = await plotFigure() else { return false }
            let gone: Bool = now["figure"] as? Bool == false
            let closed: Bool = now["title"] as? String == "Plot paired differences" && now["expanded"] as? String == "false"
            return gone && closed
        }
        try check(pane.distribution?.card.plot == nil, "Hide paired differences takes the plot out of the conversation")

        try await pressInline("worksheet-ai-card-normal")
        try await wait("The paired branch did not show its worksheet confirmation inside the transcript") {
            guard pane.offer?.methodTitle == "Paired Student t test",
                  let token = await action("confirm", has: "worksheet-ai-confirmation") else { return false }
            let reply = await text(pane)
            return !token.isEmpty && reply.contains("A1:B10")
        }
        try check(!shown("worksheet-ai-continue"), "the method confirmation and Continue are part of the transcript")
        try await pressInline("worksheet-ai-continue")
        try await wait("The inline Continue button did not render paired t for the selected workbook") {
            guard let operation = viewer.active, operation.operationName == "TPaired",
                  operation.operationSourceID == example.id, !operation.web.isLoading, pane.offer == nil else { return false }
            return (try? await operation.web.evaluateJavaScript(
                "!!document.querySelector('.paired-inputs button[type=submit]:not(:disabled)')")) as? Bool == true
        }
        guard let operation = viewer.active, operation.operationName == "TPaired" else {
            throw ChatGPTTutor.Failure(message: "The paired t form was not active after Continue")
        }
        try await wait("Method starters reappeared after Continue opened the paired t form") {
            guard viewer.active === operation, pane.workbookID == example.id else { return false }
            return await guidedStartersAreRetired()
        }
        try check(true, "Continue retires both method starters while the paired t form is open")
        try await wait("The conversation did not say where the paired t test opened after Continue") {
            let shown = await text(pane)
            return shown.contains(WorksheetAIPane.continueQuestion) && shown.contains(WorksheetAIPane.analysisOpenedReply("Paired Student t test"))
        }
        try check(true, "after Continue the conversation says that the paired t test setup is open in its own tab and what to do next")
        // Windows 5.3.43: under that line the conversation keeps the method, the selection at Continue with the card's count,
        // and the reason: the card's verdict, since the branch taken is the one it suggested, then the branch's advice.
        let keptRecords = await decisionRecords(), keptParts = keptRecords.last ?? []
        let oneRecord: Bool = keptRecords.count == 1 && keptParts.count == 3
        let keptMethod: Bool = keptParts.first == "STRONG:Paired Student t test"
        let keptPlace: String = keptParts.count == 3 ? keptParts[1] : ""
        let keptSelection: Bool = keptPlace.hasPrefix("DIV:Selection at Continue · ") && keptPlace.hasSuffix(" · A1:B10 · 9 complete pairs")
        var expectedReason: String = "P:No evidence against a normal distribution of the differences. The paired t test addresses the mean difference. "
        expectedReason += "This branch assumes approximately normal differences."
        let keptReason: Bool = keptParts.last == expectedReason
        try check(oneRecord && keptMethod && keptSelection && keptReason,
                  "after Continue the conversation keeps the method, the selection at Continue with its nine complete pairs, and the reason for the choice: \(keptParts)")
        // Running it: the conversation says the analysis has run in place of that reply, and for the shared example workbook
        // StatsDirect offers to interpret the result with its question about the report. No is answered on this Mac.
        _ = try await operation.web.evaluateJavaScript("document.querySelector('.paired-inputs button[type=submit]').click(); true")
        try await wait("The conversation did not say that the paired t test had run") {
            let shown = await text(pane)
            return shown.contains("The Paired Student t test analysis has run. Its results are in the report.")
                && !shown.contains("setup is open in its own tab")
        }
        guard let ranReport = viewer.active, ranReport.reportEntries != nil else {
            throw ChatGPTTutor.Failure(message: "The report was not in front after the paired t test ran")
        }
        let interpret = "May I read the report “\(ranReport.title)” and interpret the results?"
        try await wait("StatsDirect did not offer to interpret the paired t test: card \(String(describing: pane.clarification?.card.question))") {
            guard pane.clarification?.card.reportID == ranReport.id, pane.clarification?.card.question == interpret else { return false }
            return await action("clarify", has: "worksheet-ai-choice-no") != nil
        }
        // The conversation without its card: the card is drawn in the page, and only it may name the report.
        let offered = (try? await pane.transcript.web.evaluateJavaScript("""
            (() => {
                const page = document.body.cloneNode(true);
                page.querySelectorAll('section[data-worksheet-action]').forEach(card => card.remove());
                return page.textContent;
            })()
            """)) as? String ?? ranReport.title
        let offerQuiet = dataTraffic() == quiet
        try check(!offered.contains("Ask here if you would like help with them.") && !offered.contains(ranReport.title) && offerQuiet,
                  "once the paired t test has run, the conversation says its results are in the report and StatsDirect asks on a card, which alone names the report, whether it may read it and interpret the results; nothing is sent"
                  + " (help line \(offered.contains("Ask here if you would like help with them.")), title in the conversation \(offered.contains(ranReport.title)), quiet \(offerQuiet))")
        try await pressInline("worksheet-ai-choice-no")
        try await wait("No to the offer to interpret was not answered on this Mac") {
            let shown = await text(pane)
            return pane.clarification == nil && shown.contains("No, do not read the report.") && shown.contains(WorksheetAIPane.reportNotReadReply)
        }
        try check(dataTraffic() == quiet, "No to the offer reads nothing and sends nothing")
        viewer.remove(ranReport)

        viewer.closeDocument(operation)
        try await wait("Closing the paired t form did not retire the operation") {
            !viewer.documents.contains(where: { $0 === operation })
        }
        viewer.tabs.selectTabViewItem(example.item)
        try await wait("Method starters reappeared after closing the paired t form and returning to the workbook") {
            guard viewer.active === example, pane.workbookID == example.id,
                  pane.selectionLabel.stringValue == "Selection: Parametric!A1:B10" else { return false }
            return await guidedStartersAreRetired()
        }
        try check(true, "returning to the worksheet keeps its guided replies with both method starters retired")
        try check(dataTraffic() == quiet, "the full inline method sequence opens the local analysis without sending worksheet data")
    }

    func emptyWorkbooks(_ first: Document) async throws {
        viewer.newWorksheet()
        guard let blank = viewer.documents.last(where: { $0.kind == "grid" && $0.openedFileURL == nil }) else {
            throw ChatGPTTutor.Failure(message: "The new worksheet was not created")
        }
        try await wait("The empty workbook's choices did not appear") {
            guard pane.workbookID == blank.id, blank.pendingWorkbook == nil else { return false }
            return await starterButtons() == ["Open example workbook", "Workbook help"]
        }
        let browse: NSButton? = control("worksheet-ai-choose-method", in: pane.view)
        try check((await text(pane)).contains("This workbook is empty.")
                  && browse?.isHiddenOrHasHiddenAncestor != false && !shown("worksheet-ai-help-choose"),
                  "an empty workbook offers the example and workbook Help inside the chat")
        try await checkWorkbookStarterPresentation(blank)
        _ = try await pane.transcript.web.evaluateJavaScript("window.oldStarter = document.querySelector('[data-worksheet-starter=workbookHelp]'); true")
        try await grid(blank, "statsDirectGrid.setCellText({col:0,row:0,text:'7'})")
        try await wait("Data did not bring back the general choices") {
            let guide: NSButton? = control("worksheet-ai-help-choose", in: pane.view)
            guard guide?.isHiddenOrHasHiddenAncestor == false else { return false }
            return await starterButtons().isEmpty
        }
        let titled: NSButton? = control("worksheet-ai-help-choose", in: pane.view), chooser: NSButton? = control("worksheet-ai-choose-method", in: pane.view)
        try check(!(await text(pane)).contains("This workbook is empty.") && titled?.title == "Help me choose a method"
                  && chooser?.title == "Browse methods" && chooser?.isHiddenOrHasHiddenAncestor == false,
                  "a workbook with data offers Help me choose a method and Browse methods")
        let guide: NSButton? = control("worksheet-ai-help-choose", in: pane.view)
        guide?.performClick(nil)
        try await wait("Help me choose a method did not show its investigation question") {
            guard !pane.isBusy, pane.clarification?.card.dimension == "goal" else { return false }
            let shown = await text(pane)
            return shown.contains("Help me choose a statistical method.") && shown.contains("StatsDirect")
        }
        try check(!(await text(pane)).contains("General guidance · No worksheet cells read for this reply"),
                  "local guidance needs no empty Data used notice")

        viewer.newWorksheet()
        guard let blank2 = viewer.documents.last(where: { $0.kind == "grid" && $0.openedFileURL == nil && $0 !== blank }) else {
            throw ChatGPTTutor.Failure(message: "The second new worksheet was not created")
        }
        try await wait("The second empty workbook's choices did not appear") {
            guard pane.workbookID == blank2.id, blank2.pendingWorkbook == nil, !pane.transcript.web.isHidden else { return false }
            return await starterButtons() == ["Open example workbook", "Workbook help"]
        }
        // Queue an acknowledged, harmless message on the same WebKit bridge after the stale click.
        let acknowledgment = try await pane.transcript.web.callAsyncJavaScript("""
            if (!window.oldStarter || window.oldStarter.isConnected) throw Error('The stale starter was not detached');
            window.oldStarter.click();
            delete window.oldStarter;
            return await window.webkit.messageHandlers.statsDirectAICopy.postMessage({});
            """, arguments: [:], in: nil, contentWorld: .page) as? Bool
        try check(acknowledgment == false, "WebKit acknowledged the probe queued after the detached starter click")
        try await wait("The stale starter retargeted the dock or opened Help on the new empty workbook") {
            guard pane.visible, pane.workbookID == blank2.id, viewer.active === blank2, !viewer.helpPane.visible else { return false }
            return await starterButtons() == ["Open example workbook", "Workbook help"]
        }
        try check(true, "a starter from the previous workbook cannot replace the new workbook's AI Assist")
        _ = try await pane.transcript.web.evaluateJavaScript("document.querySelector('[data-worksheet-starter=openExample]').click(); true")
        try await wait("Open example workbook did not open test.xlsx in AI Assist") {
            guard let example = viewer.documents.last(where: { $0.kind == "grid" && $0.workbookName == "test.xlsx" }),
                  example.pendingWorkbook == nil, pane.workbookID == example.id else { return false }
            let choices: NSButton? = control("worksheet-ai-help-choose", in: pane.view)
            return choices?.isHiddenOrHasHiddenAncestor == false
        }
        try check(true, "Open example workbook opens test.xlsx, which AI Assist follows with its general choices")
        guard let example = viewer.active, example.workbookName == "test.xlsx" else {
            throw ChatGPTTutor.Failure(message: "The example workbook is no longer active")
        }
        try await conversationMethodSelection(example)
        viewer.tabs.selectTabViewItem(blank2.item)
        try await wait("AI Assist did not follow the empty workbook again") {
            guard pane.workbookID == blank2.id else { return false }
            return await starterButtons() == ["Open example workbook", "Workbook help"]
        }
        _ = try await pane.transcript.web.evaluateJavaScript("document.querySelector('[data-worksheet-starter=workbookHelp]').click(); true")
        try await wait("Workbook help did not open the workbook topic") {
            viewer.helpPane.visible && viewer.helpPane.web.url?.path.hasSuffix("basics/worksheet.htm") == true
        }
        try check(!pane.visible, "Workbook help opens the workbook topic in the dock in place of AI Assist")
        viewer.tabs.selectTabViewItem(first.item)
        try await toolbar(first, "worksheetAI")
        try await wait("AI Assist did not reopen on workbook A") { pane.visible && pane.workbookID == first.id }
    }

    func checkPublicExampleSharing(_ example: Document) async throws {
        let publicTitle = "Sharing the public Example workbook"
        let warning = "worksheet-ai-sharing-warning"
        try check(example.isDistributedExample && pane.share.state == .on && pane.confirm.state == .on
                  && pane.share.title == "Share open workbook data (test.xlsx) with ChatGPT" && pane.sendButton.title == "Send"
                  && pane.sharingButton.title == publicTitle && !shown(warning) && label("worksheet-ai-notice").isEmpty,
                  "the verified example starts shared with the public workbook wording in the sharing control")
        pane.sharingButton.performClick(nil)
        try await wait("The Example sharing controls did not expand") {
            viewer.window.contentView?.layoutSubtreeIfNeeded()
            return pane.share.window != nil && pane.confirm.window != nil
                && !pane.share.isHiddenOrHasHiddenAncestor && !pane.confirm.isHiddenOrHasHiddenAncestor
        }
        let titles = views(NSButton.self, in: pane.view).filter { !$0.isHiddenOrHasHiddenAncestor }.map(\.title)
        let labels = paneTexts(in: pane.view).filter { !$0.isHiddenOrHasHiddenAncestor }.map(\.stringValue)
        let transcript = await text(pane)
        try check((titles + labels).filter { $0 == publicTitle }.count == 1 && !transcript.contains(publicTitle) && !shown(warning),
                  "the expanded Example sharing controls show the wording once and omit the ordinary warning")
        openSharingOptions()
        pane.share.performClick(nil)
        try check(pane.share.state == .off && pane.sharingButton.title == "Workbook not shared"
                  && !shown(warning) && pane.share.isHiddenOrHasHiddenAncestor && label("worksheet-ai-notice").isEmpty,
                  "turning sharing off restores the unshared status and collapses the detailed controls")
        openSharingOptions()
        pane.share.performClick(nil)
        try check(pane.confirm.state == .off && pane.sharingButton.title == "Confirm workbook sharing" && shown(warning)
                  && label(warning) == "Remove names, IDs and anything else that could identify someone before sharing."
                  && !pane.sendButton.isEnabled,
                  "the Example shows the ordinary warning while explicit sharing awaits confirmation")
        pane.confirm.performClick(nil)
        try check(pane.sharingButton.title == publicTitle && pane.confirm.state == .on && pane.sendButton.isEnabled
                  && pane.share.isHiddenOrHasHiddenAncestor,
                  "manual approval for the unchanged Example restores the public workbook wording and collapses the controls")
        openSharingOptions()
        pane.share.performClick(nil)
    }

    func conversationMethodSelection(_ example: Document) async throws {
        try await select(example, "selectColumns([[0,2]])", "Selection: Parametric!A:B")
        try await checkPublicExampleSharing(example)
        // From here the example's own names are private: the chat that follows carries its conversation, and none of them.
        try JSONSerialization.data(withJSONObject: ["PEFR Before", "PEFR After", "test.xlsx", "Local check found"]).write(to: storage.appendingPathComponent("private.json"))
        try await select(example, "selectCells({x:0,y:1,width:1,height:2})", "Selection: Parametric!A2:A3")
        let turns = startedTools().count
        pane.helpChoose.performClick(nil)
        try await wait("The worksheet did not show its local investigation card") {
            !pane.isBusy && pane.clarification?.card.dimension == "goal" && pane.guidanceFingerprint != nil
        }
        // A provider-dependent answer still opens the connection dialog and keeps the card and any draft.
        let goalToken = pane.guidanceToken, agreementAnswer = "I want to assess agreement between measurements."
        func connectReplies() async -> Int { await text(pane).components(separatedBy: WorksheetAIPane.connectFirstReply).count - 1 }
        let beforeAgreement = dataTraffic()
        for attempt in ["Assess agreement without an account", "a second Assess agreement without an account"] {
            // Stop the mock process to model a pane with no account. The dialog's own account check starts it again.
            viewer.chatGPTTutor.shutdown()
            let sent = await pane.answerClarification("agreement", token: goalToken)
            try await wait("\(attempt) did not explain in the conversation and open the connection dialog") {
                let replies = await connectReplies(), shown = await text(pane)
                return !pane.isBusy && replies == 1 && shown.contains(agreementAnswer) && viewer.aiOptions.window.isVisible
            }
            try check(!sent && pane.guidanceToken == goalToken && pane.clarification?.card.dimension == "goal"
                      && pane.input.string.isEmpty && dataTraffic() == beforeAgreement,
                      "\(attempt) keeps the card, explains once in the conversation, opens AI Options, fills no draft and sends nothing")
            viewer.aiOptions.window.performClose(nil)
            try await wait("AI Options did not close, or the saved account was not checked") {
                !viewer.aiOptions.window.isVisible && !viewer.openingTutorConnection
                    && viewer.chatGPTTutor.account != nil && !viewer.chatGPTTutor.isCheckingAccount
            }
        }
        try check(viewer.chatGPTTutor.account != nil && pane.guidanceToken == goalToken && pane.clarification?.card.dimension == "goal",
                  "the mock account is connected again with the investigation card still ready")
        let within: NSButton? = control("worksheet-ai-choice-within", in: pane.view)
        let hint: NSTextField? = control("worksheet-ai-hint-within", in: pane.view)
        try check(within?.title == "Comparison of response of a group under different conditions"
                  && within?.isHiddenOrHasHiddenAncestor == false && hint?.stringValue.contains("drug X") == true,
                  "the investigation button and example use the bundled Method Selection wording")
        within?.performClick(nil)
        try await wait("The comparison did not open the local measurement-scale card") {
            !pane.isBusy && pane.clarification?.card.dimension == "scale" && pane.guidanceFingerprint != nil
        }
        try check(pane.clarification?.card.options.map(\.id) == ["interval", "ordinal", "nominal-ordered", "nominal", "dichotomous", "unsure"],
                  "the local scale card offers the six Help choices including Dichotomous")
        // The scale card's first description (Iain's approved note of 3 December 2026) and the typed answers that mean it.
        let intervalHint = pane.clarification?.card.options.first.map { "\($0.hint ?? "")" } ?? ""
        let typedInterval = ["continuous", "Continuous.", "continuous data", "Continuous measurement", "continuous measurements", "interval", "Ratio",
                             "interval/ratio", "interval / ratio", "Interval or ratio", "My outcome is measured on an interval or ratio scale."]
        let typedOther = ["", "ordinal", "not continuous", "continuous or ordinal", "interval scale of pain"]
        try check(intervalHint == "Choose this for continuous measurements such as blood pressure. An interval scale is a scale with a fixed and defined interval e.g. temperature in degrees Celsius. Ratio scales possess all properties of interval scales plus an absolute zero point e.g. temperature in kelvin."
                  && typedInterval.allSatisfy(WorksheetAIClarification.typedIntervalAnswer)
                  && !typedOther.contains(where: WorksheetAIClarification.typedIntervalAnswer),
                  "Interval or ratio is described as the choice for continuous measurements, in Windows' words, and a typed continuous, interval or ratio answers the scale question as that choice")
        try await select(example, "selectColumns([[0,2]])", "Selection: Parametric!A:B")
        try await wait("The scale card did not catch up with the new range") { pane.guidanceFingerprint != nil }
        (control("worksheet-ai-choice-interval", in: pane.view) as NSButton?)?.performClick(nil)
        _ = try await waitCard("paired-interval", ["Local check found 9 complete pairs."],
                               "The interval answer did not check the newly selected columns")
        let localTranscript = await text(pane)
        try check(localTranscript.contains("My outcome is measured on an interval or ratio scale.")
                  && localTranscript.contains("It has checked your two selected columns on your computer.")
                  && startedTools().count == turns && pane.share.state == .off,
                  "outcome scale starts the PEFR comparison locally using the selection made between the questions")
    }

    func cardWorkbook() async throws -> Document {
        // Windows 5.3.22's distribution decision cards (Windows pull requests 40 to 42): the study-design question and the
        // paired and independent interval cards, which the engine checks on this Mac. The texts are the Windows cards' and
        // tests' (W:tests/Learning/WorksheetAnalysis.cs); the engine's own test holds their numbers to R 4.6.1.
        var cells: [[String: Any]] = []
        func column(_ col: Int, _ heading: String, _ values: [String]) {
            cells.append(["col": col, "row": 0, "text": heading, "kind": "text"])
            for (row, text) in values.enumerated() {
                cells.append(["col": col, "row": row + 1, "text": text, "kind": Double(text) == nil ? "text" : "number"])
            }
        }
        func texts(_ values: [Int]) -> [String] { values.map(String.init) }
        let spread = Array(-5...5) + [1000]                        // Windows' D1:E13: one far-out difference in 12
        let symmetric = Array(repeating: -1, count: 25) + Array(repeating: 0, count: 51) + Array(repeating: 1, count: 25)
        func rate(_ middle: Int) -> [Int] {                        // one far-out difference in 1,000 or 1,001 pairs
            zip(-3...3, [16, 94, 234, middle, 234, 94, 16]).flatMap { Array(repeating: $0.0, count: $0.1) } + [8]
        }
        column(0, "Other Before", texts(spread.map { 20 + $0 })); column(1, "Other After", texts(spread.map { _ in 20 }))
        column(6, "Boundary before", texts((1...101).map { $0 + $0 % 5 }) + ["102"]); column(7, "Boundary after", texts(Array(1...101)))
        column(9, "Heavy before", texts(symmetric + [-4, 4])); column(10, "Heavy after", texts(Array(repeating: 0, count: 103)))
        column(12, "Outlier before", texts(symmetric + [30])); column(13, "Outlier after", texts(Array(repeating: 0, count: 102)))
        column(18, "Rate before", texts(rate(311))); column(19, "Rate after", texts(Array(repeating: 0, count: 1000)))
        column(21, "Rate before", texts(rate(312))); column(22, "Rate after", texts(Array(repeating: 0, count: 1001)))
        column(24, "Group X", texts(Array(2...8))); column(25, "Group Y", texts([1, 3, 5, 7]))
        column(27, "Large X", texts(Array(2...102))); column(28, "Large Y", texts(Array(stride(from: 1, through: 203, by: 2))))
        column(30, "Uneven X", texts(Array(2...102))); column(31, "Uneven Y", texts([1, 3, 5, 7]))
        column(36, "Big before", ["1e+308"]); column(37, "Big after", ["-1e+308"])
        column(39, "Text before", ["1", "2", "3", "abc", "5"]); column(40, "Text after", ["1", "1", "1", "1", "1"])
        for (row, pair) in zip([11, 14, 17, 22, 23], [10, 11, 15, 20, 19]).enumerated() {   // numbers in row 1 too
            cells += [["col": 42, "row": row, "text": String(pair.0), "kind": "number"], ["col": 43, "row": row, "text": String(pair.1), "kind": "number"]]
        }
        // Windows 5.4.11 (severalColumns): four sets of matched measurements in AT to AW, a column of group codes beside
        // measurements in AY and AZ, and a column of group labels beside measurements in BB and BC.
        let weeks = [["5.1", "6.2", "5.8", "7.4", "6.9", "5.5", "6.1", "7.2"], ["5.6", "6.0", "6.3", "7.1", "7.4", "5.2", "6.6", "7.9"],
                     ["6.1", "6.4", "6.0", "7.7", "7.0", "5.9", "6.2", "8.1"], ["6.3", "6.9", "6.4", "8.0", "7.3", "6.0", "6.8", "8.4"]]
        for (index, values) in weeks.enumerated() { column(45 + index, "Week \(index + 1)", values) }
        column(50, "Arm code", texts([1, 2, 1, 2, 1, 2, 1, 2])); column(51, "Coded score", weeks[0])
        column(53, "Arm", ["a", "b", "a", "b", "a", "b", "a", "b"]); column(54, "Labelled score", weeks[1])
        let cards = viewer.newDocument(kind: "grid", title: "Card checks", url: viewer.root.appendingPathComponent("Grid/index.html"))
        cards.workbookName = "Card checks.xlsx"
        cards.pendingWorkbook = ["name": "Card checks", "formulaCount": 0,
                                 "sheets": [["name": "Cards", "rows": 1100, "columns": 56, "headerRow": true, "cells": cells]]]
        try await wait("AI Assist did not follow the card workbook") {
            pane.workbookID == cards.id && cards.pendingWorkbook == nil && cards.aiWorksheet?.hasData == true
        }
        openSharingOptions()
        pane.share.performClick(nil)
        pane.confirm.performClick(nil)
        return cards
    }

    func designAndStaleClicks(_ cards: Document) async throws {
        // The tool without a design: Windows' study-design question, then Same people or units checks the selection at once.
        try await select(cards, "selectCells({x:24,y:0,width:2,height:8})", "Selection: Cards!Y1:Z8")
        pane.input.string = "DESIGN_A"
        pane.send()
        let design = try await waitCard("choose", [chooseLine], "The study-design question did not appear")
        try check(design.choices == ["paired", "independent"] && design.titles == ["Same people or units", "Separate groups"]
                  && pane.clarification == nil && pane.guidance.accessibilityLabel() == "Study design" && !shown("worksheet-ai-help-choose"),
                  "the tool without a design shows Windows' study-design question in place of the general choices")
        let designReceipt = await lastReceipt()
        try check(designReceipt.none && designReceipt.lines.isEmpty, "offering a card reads no cells, and the reply says so")
        let quiet = dataTraffic()
        // Pressed with the keyboard, as each choice of this part is: the focus moves on to whatever replaces it.
        let designFocus: Bool = try pressWithFocus("paired")
        let four = try await waitCard("paired-interval", ["Local check found 4 complete pairs. Shapiro–Wilk W = 0.9929, P = 0.9719.", "Suggested branch"],
                                      "Same people or units did not check Y1:Z8 as pairs")
        try check(four.titles == ["Plot paired differences", "Suggested · Small to medium sample from a normal distribution",
                                  "Small to medium sample from a non-normal distribution", "Change design"] && four.token != design.token
                  && pane.guidance.accessibilityLabel() == "Paired interval measurements" && dataTraffic() == quiet,
                  "Same people or units checks the selection on this Mac at once, suggests a branch and sends nothing")
        try checkFocus(designFocus, focusOnFirstChoice(), "the keyboard focus on Same people or units moves to the paired card's first choice once its reading is drawn")

        // The plot of the paired differences (Windows 5.3.43). The card's first button reads the differences of the card's own
        // selection and shows them on the card, and the same button hides them. The card keeps its reading and takes a new
        // token each time; nothing is sent. This session shows the pane's own controls, where the plot is its description in
        // words; the conversation page's drawing is checked in the inline session.
        let offersPlot: Bool = four.choices.first == "plot" && pane.distribution?.card.plot == nil && plotLabel() == nil
        let noAdvice: Bool = !four.lines.contains { $0.contains("plot") }
        try check(offersPlot && noAdvice, "a paired card that has counted its pairs offers Plot paired differences first, in place of the advice to look at a plot")
        let plotted = await pane.answerCard("plot", token: four.token)
        try await wait("Plot paired differences drew no plot") { pane.distribution?.card.plot != nil && plotLabel() != nil }
        let drawnPlot = pane.distribution?.card.plot, withPlot = card(), words = plotLabel()?.stringValue ?? ""
        let fourValues: [Double] = drawnPlot?.values ?? []
        let fourRead: Bool = plotted && drawnPlot?.count == 4 && fourValues.count == 4 && drawnPlot?.bins == nil
        let fourRange: Bool = drawnPlot?.min == fourValues.min() && drawnPlot?.max == fourValues.max()
        let fourCaption: String = (drawnPlot?.first ?? "?") + " − " + (drawnPlot?.second ?? "?") + " · 4 complete pairs\nPaired differences, in ascending order: "
        let fourWords: Bool = words.hasPrefix(fourCaption) && words == drawnPlot?.summary
        // Since Windows 5.4.11 the card ends with its caution: Group X holds the whole numbers 2 to 8 in order beside 1, 3, 5, 7.
        // The plot stands under the card's results and above the caution.
        let groupCaution = "Column 1 holds the whole numbers 2 to 8 in order, so it may hold row numbers or identifiers and not measurements."
            + " This card compares two columns of measurements: select the two columns to compare."
        let fourLines: Bool = four.lines.last == groupCaution && withPlot?.lines == Array(four.lines.dropLast()) + [words, groupCaution]
        try check(fourRead && fourRange && fourWords && fourLines,
                  "Plot paired differences reads the four complete pairs of the card's selection and shows them under the card's results: \(words)")
        let fourRenamed: Bool = withPlot?.titles.first == "Hide paired differences" && withPlot?.choices == four.choices
        let fourRest: Bool = Array((withPlot?.titles ?? []).dropFirst()) == Array(four.titles.dropFirst())
        let fourToken: Bool = withPlot?.token != four.token && withPlot?.token == pane.guidanceToken && pane.guidanceFingerprint != nil
        let fourQuiet: Bool = dataTraffic() == quiet
        try check(fourRenamed && fourRest && fourToken && fourQuiet,
                  "with the plot shown the button reads Hide paired differences, the card keeps its reading and choices on a new token, and nothing is sent")
        let stalePlot = await pane.answerCard("plot", token: four.token)
        try check(!stalePlot && pane.distribution?.card.plot != nil, "a press on the plot button of the card as it stood before is refused")
        let hidden = await pane.answerCard("plot", token: pane.guidanceToken)
        try await wait("Hide paired differences left the plot on the card") { pane.distribution?.card.plot == nil && plotLabel() == nil }
        let restored: Card? = card()
        let asBefore: Bool = restored?.titles == four.titles && restored?.lines == four.lines
        try check(hidden && asBefore && restored?.token != withPlot?.token, "Hide paired differences takes the plot away and leaves the card as it was")
        // Shown again, for the selection change that follows: a card read for another selection starts without a plot.
        _ = await pane.answerCard("plot", token: pane.guidanceToken)
        try await wait("The plot was not drawn a second time") { pane.distribution?.card.plot != nil }
        let replotted = pane.guidanceToken

        // Stale clicks (Windows' WorksheetAnalysis.cs:432-448): a selection change before the page reports it, then an edit.
        try await grid(cards, "statsDirectGrid.selectCells({x:0,y:0,width:2,height:13})")
        let earlyBranch = await pane.answerCard("normal", token: replotted)
        try check(!earlyBranch && pane.offer == nil, "a branch clicked before the page reports a new selection is refused against the live grid")
        // The page's report comes once the selection settles, and reads the card again too; an edit before it would put
        // the report off until after the edit.
        try await wait("The page did not report A1:B13") { pane.selectionLabel.stringValue == "Selection: Cards!A1:B13" }
        let twelve = try await waitCard("paired-interval", ["Local check found 12 complete pairs. Shapiro–Wilk W = 0.3371, P = 1.396E-06.",
            "Review the differences\nThe box-plot check flagged an unusually distant difference."],
            "A1:B13 was not checked")
        try check(twelve.token != four.token && twelve.token != replotted && !twelve.choices.contains("check") && !twelve.titles.contains { $0.hasPrefix("Suggested · ") },
                  "the card is read again for the new selection, so a stale click cannot skip its box-plot warning")
        let closedByChange = pane.distribution?.card.plot == nil && plotLabel() == nil
        let oldPlot = await pane.answerCard("plot", token: replotted)
        let offeredAfresh: Bool = twelve.titles.first == "Plot paired differences" && pane.distribution?.card.plot == nil
        try check(closedByChange && offeredAfresh && !oldPlot,
                  "a new selection closes the plot: the card read for it offers Plot paired differences afresh, and the earlier card's button is refused")
        let beforeCardEdit = cards.gridVersion
        try await grid(cards, "statsDirectGrid.setCellText({col:0,row:12,text:'26'})")
        try await wait("The edit did not retire the card's token") { cards.gridVersion > beforeCardEdit && pane.guidanceToken != twelve.token }
        let edited = await pane.answerCard("normal", token: twelve.token)
        let six = try await waitCard("paired-interval", ["Local check found 12 complete pairs. Shapiro–Wilk W = 0.9669, P = 0.8757.",
                                                         "Suggested · Small to medium sample from a normal distribution"], "The edited pairs were not checked again")
        try check(!edited && six.token != twelve.token, "an edit checks the selection again, and a click on the card drawn before it is refused")

        // A branch offers its method with the card's check and Windows' advice; Change sample choice comes back to the card.
        let branchFocus: Bool = try pressWithFocus("normal")
        let pairedOffer = try await offered("Paired Student t test")
        let sample: NSButton? = control("worksheet-ai-change-sample", in: pane.view)
        let designButton: NSButton? = control("worksheet-ai-change-design", in: pane.view)
        try check(pairedOffer.contains("Menu: Analysis › Parametric › Paired t") && pairedOffer.contains("Selection: A1:B13")
                  && pairedOffer.contains("Local check found 12 complete pairs. Shapiro–Wilk W = 0.9669, P = 0.8757.\nThe paired t test addresses the mean difference. This branch assumes approximately normal differences.")
                  && card() == nil && sample?.title == "Change sample choice" && sample?.isHiddenOrHasHiddenAncestor == false
                  && designButton?.isHiddenOrHasHiddenAncestor == true,
                  "Small or medium offers the paired t test with the card's check and Windows' advice, in place of the card, with Change sample choice and not "
                  + "Change design (Learning/conversation.mjs:221-222)")
        let proceed: NSButton? = control("worksheet-ai-continue", in: pane.view)
        try checkFocus(branchFocus, proceed != nil && viewer.window.firstResponder === proceed, "the keyboard focus on a branch moves to Continue, the first button of its offer")
        let sampleFocus: Bool = sample.map { viewer.window.makeFirstResponder($0) && viewer.window.firstResponder === $0 } ?? false
        sample?.performClick(nil)
        let returned = try await waitCard("paired-interval", ["Local check found 12 complete pairs. Shapiro–Wilk W = 0.9669, P = 0.8757."],
                                          "Change sample choice did not return to the card")
        try check(pane.offer == nil && returned.token != six.token, "Change sample choice returns to the card as it was, with a new token")
        try checkFocus(sampleFocus, focusOnFirstChoice(), "the keyboard focus on Change sample choice moves to the first choice of the card it returns to")
    }

    func largePairsAndNarrowDock(_ cards: Document) async throws {
        // More than 100 pairs: the shape checks instead of Shapiro–Wilk; the size conflict; Wilcoxon still offered (PR 41).
        try await select(cards, "selectCells({x:6,y:0,width:2,height:103})", "Selection: Cards!G1:H103")
        let large = try await waitCard("paired-interval", ["Local check found 101 complete pairs\nShape check · 0 beyond the 3× IQR fences\nSkewness 0.0175 · Excess kurtosis -1.3",
            "Suggested branch\nThe shape checks found no substantial departure from a normal distribution."],
            "G1:H103 was not checked as 101 pairs")
        try check(large.titles == ["Plot paired differences", "Suggested · Large sample (n > 100)", "Non-normal differences", "Change design"] && !large.text.contains("W ="),
                  "above 100 pairs the card gives Windows' shape checks without Shapiro–Wilk and suggests the large-sample branch")
        // Above 100 pairs the plot is a histogram: the grid sends the counts of 16 equal bins and no values.
        _ = await pane.answerCard("plot", token: large.token)
        try await wait("The plot of 101 pairs was not drawn") { pane.distribution?.card.plot != nil && plotLabel() != nil }
        let binned = pane.distribution?.card.plot, histogram = plotLabel()?.stringValue ?? ""
        let counts: [Int] = binned?.bins ?? []
        let binnedAll: Bool = binned?.count == 101 && binned?.values == nil && counts.count == 16 && counts.reduce(0, +) == 101
        let countsText: String = "Counts from left to right: " + counts.map(String.init).joined(separator: ", ") + "."
        let binnedWords: Bool = histogram.contains(" · 101 complete pairs\nHistogram from ") && histogram.hasSuffix(countsText)
        try check(binnedAll && binnedWords,
                  "above 100 pairs Plot paired differences gives the counts of 16 equal bins holding all 101 pairs, and no values: \(histogram)")
        _ = await pane.answerCard("plot", token: pane.guidanceToken)
        try await wait("The histogram was not hidden") { pane.distribution?.card.plot == nil }
        // Showing and hiding the plot gave the card new tokens; its reading is the same.
        let largeToken = pane.guidanceToken
        _ = await pane.answerCard("normal", token: largeToken)
        try await feedback("The local check found more than 100 complete pairs. Choose the large-sample route for the mean difference or the non-normal route for Wilcoxon signed ranks.",
                           "Small or medium above 100 pairs gave no feedback")
        try check(pane.offer == nil && card()?.token == largeToken && largeToken != large.token, "a branch of the other size gets Windows' feedback on the card, which keeps its token")
        try await keptThroughToolbar(cards, "the paired card for G1:H103 and its conflict feedback")
        try click("non-normal")
        let wilcoxon = try await offered("Wilcoxon signed ranks test")
        try check(wilcoxon.contains("Menu: Analysis › Nonparametric › Wilcoxon Signed Ranks")
                  && wilcoxon.contains("The signed-rank test concerns a shift in location and assumes roughly symmetric differences. If the aim is specifically to estimate or test the mean difference, consider whether this answers your question."),
                  "Wilcoxon signed ranks stays available above 100 pairs, with Windows' advice")
        _ = await pane.changeSample()
        try await waitCard("paired-interval", ["Local check found 101 complete pairs"], "Change sample choice did not return to the 101 pairs")
        // Since Windows 5.4.11 the card then says what it says while nothing else is said there: Boundary after holds 1 to 101 in order.
        try check(label("worksheet-ai-distribution-feedback") == "Column 2 holds the whole numbers 1 to 101 in order, so it may hold row numbers or identifiers and not measurements."
                  + " This card compares two columns of measurements: select the two columns to compare.",
                  "the card comes back without its earlier feedback, with its caution about the whole numbers in order")
        try click("large")
        let largeOffer = try await offered("Paired Student t test")
        try check(largeOffer.contains("The large-sample branch recommends the paired t test for the mean difference."),
                  "the large-sample branch offers the paired t test with Windows' advice")
        _ = await pane.changeSample()
        try await select(cards, "selectCells({x:6,y:0,width:2,height:101})", "Selection: Cards!G1:H101")
        try await waitCard("paired-interval", ["Local check found 100 complete pairs. Shapiro–Wilk W = 0.8876, P = 3.853E-07.",
            "Suggested branch\nEvidence against a normal distribution of the differences.",
            "Suggested · Small to medium sample from a non-normal distribution"], "G1:H101 was not checked as 100 pairs")
        try check(true, "at exactly 100 pairs Shapiro–Wilk still decides, and suggests the non-normal branch")

        // In the narrowest dock the split allows (its delegate, HelpPane, stops the divider 340 points from the right edge),
        // the card's widest title is wider than the pane's content: it wraps within the pane instead of widening it.
        let split = viewer.workspaceSplit, dock = pane.view.frame.width
        split.setPosition(split.bounds.width - 300 - split.dividerThickness, ofDividerAt: 0)
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        let cardButtons = views(WorksheetAIChoiceButton.self, in: pane.view)
        let widest = cardButtons.map { $0.cell?.cellSize.width ?? 0 }.max() ?? 0
        let fitted = cardButtons.allSatisfy { button in
            let frame = pane.view.convert(button.bounds, from: button)
            let title = button.cell?.cellSize(forBounds: NSRect(x: 0, y: 0, width: button.frame.width, height: 10_000)).height ?? .infinity
            return frame.minX >= -0.5 && frame.maxX <= pane.view.bounds.width + 0.5 && button.frame.height >= title - 0.5
        }
        let paragraphs = paneTexts(in: control("worksheet-ai-distribution", in: pane.view) ?? NSView()).allSatisfy { field in
            (field.cell?.cellSize(forBounds: NSRect(x: 0, y: 0, width: field.frame.width, height: 10_000)).height ?? .infinity) <= field.frame.height + 0.5
        }
        let measured = cardButtons.map { button in
            "\(button.choice) \(pane.view.convert(button.bounds, from: button)) title \(button.cell?.cellSize(forBounds: NSRect(x: 0, y: 0, width: button.frame.width, height: 10_000)) ?? .zero)"
        }
        let narrow = cardButtons.map(\.choice) == ["plot", "normal", "non-normal", "back"] && pane.view.frame.width < dock && pane.view.frame.width - 20 < widest && fitted && paragraphs
        try check(narrow, "in the narrowest dock the card's titles and text wrap within the pane instead of widening it"
                  + (narrow ? "" : " (pane \(pane.view.frame.width), widest title \(widest), fitted \(fitted), paragraphs \(paragraphs): \(measured))"))
        split.setPosition(split.bounds.width - dock - split.dividerThickness, ofDividerAt: 0)
        viewer.window.contentView?.layoutSubtreeIfNeeded()
    }

    func shapeChecks(_ cards: Document) async throws {
        // Heavy tails, and a far-out difference with skew: no branch suggested, and Wilcoxon still offered.
        try await select(cards, "selectCells({x:9,y:0,width:2,height:104})", "Selection: Cards!J1:K104")
        let heavy = try await waitCard("paired-interval", ["Local check found 103 complete pairs\nShape check · 0 beyond the 3× IQR fences\nSkewness 0 · Excess kurtosis 5.61",
            "Review the differences\nThe shape checks flagged heavy tails."],
            "J1:K104 was not checked")
        try check(!heavy.titles.contains { $0.hasPrefix("Suggested · ") }, "heavy tails above 100 pairs suggest no branch")
        // Keyboard focus on a choice stays on it when the card is read and drawn again. Buttons take focus only with
        // Full Keyboard Access, so without it the check is reported and skipped.
        let cardFocus: WorksheetAIChoiceButton? = control("worksheet-ai-card-non-normal", in: pane.view)
        let focusable = cardFocus.map { viewer.window.makeFirstResponder($0) && viewer.window.firstResponder === $0 } ?? false
        try await select(cards, "selectCells({x:12,y:0,width:2,height:103})", "Selection: Cards!M1:N103")
        try await waitCard("paired-interval", ["Local check found 102 complete pairs\nShape check · 1 beyond the 3× IQR fences\nSkewness 9.15 · Excess kurtosis 86.7",
            "The shape checks flagged far-out differences, pronounced skew, heavy tails. Wilcoxon signed ranks assumes roughly symmetric differences."],
            "M1:N103 was not checked")
        if focusable {
            let responder = viewer.window.firstResponder as? WorksheetAIChoiceButton
            try check(responder?.choice == "non-normal" && responder?.token == pane.guidanceToken && responder !== cardFocus,
                      "keyboard focus stays on the same choice when the card is read and drawn again")
        } else {
            print("INFO: card buttons do not take keyboard focus here (Full Keyboard Access is off); focus across a redraw not exercised")
        }
        try click("non-normal")
        _ = try await offered("Wilcoxon signed ranks test")
        _ = await pane.changeSample()
        try check(true, "a far-out difference with skew and heavy tails still leaves Wilcoxon signed ranks to choose")
        try await select(cards, "selectCells({x:18,y:0,width:2,height:1001})", "Selection: Cards!S1:T1001")
        try await waitCard("paired-interval", ["Local check found 1000 complete pairs\nShape check · 1 beyond the 3× IQR fences\nSkewness 0.241 · Excess kurtosis 1.11",
                                               "The shape checks flagged far-out differences."], "S1:T1001 was not checked")
        try await select(cards, "selectCells({x:21,y:0,width:2,height:1002})", "Selection: Cards!V1:W1002")
        try await waitCard("paired-interval", ["Local check found 1001 complete pairs\nShape check · 1 beyond the 3× IQR fences",
                                               "Suggested · Large sample (n > 100)"], "V1:W1002 was not checked")
        try check(true, "one far-out difference flags 1,000 pairs but not 1,001 (Windows' 0.1% rule)")
    }

    func headerRowSetting(_ cards: Document) async throws {
        // "First row has column names" decides whether row 1 is checked, as it does for the analysis; a heading read as
        // data is refused as the analysis would refuse it, naming the cell and the setting.
        try await select(cards, "selectCells({x:42,y:0,width:2,height:5})", "Selection: Cards!AQ1:AR5")
        let headed = try await waitCard("paired-interval", ["Local check found 4 complete pairs. Shapiro–Wilk W = 0.8634, P = 0.2725."], "AQ1:AR5 was not checked without row 1")
        try await grid(cards, checkbox)
        let toggled = await pane.answerCard("normal", token: headed.token)
        try await waitCard("paired-interval", ["Local check found 5 complete pairs. Shapiro–Wilk W = 0.9609, P = 0.814."], "Row 1 was not checked with the setting off")
        try check(!toggled, "turning off First row has column names checks row 1 too, and a click on the card drawn before is refused")
        try await select(cards, "selectCells({x:0,y:0,width:2,height:13})", "Selection: Cards!A1:B13")
        try await waitCard("paired-interval", ["How many complete pairs are there?\nSelect one:\nLook at plots of the data before you choose.",
                                               "Check selected pairs"], "A heading read as data did not leave the card unread")
        try click("check")
        try await feedback("Cell A1: ‘Other Before’ is not numeric. Correct it or use * for a missing value. If row 1 holds column names, tick “First row has column names”.",
                           "Check did not name the heading cell")
        try check(card()?.choices.first == "check", "Check refuses a heading read as data, naming the cell and the setting, and stays offered")
        let beforeHeader = dataTraffic()
        try await grid(cards, checkbox)
        try await waitCard("paired-interval", ["Local check found 12 complete pairs. Shapiro–Wilk W = 0.9669, P = 0.8757."], "Ticking the setting did not check the pairs")
        // Since Windows 5.4.11 the card then says what stands out in its two columns: with the edit above, Other Before holds
        // the whole numbers 15 to 26 in order beside a column that does not.
        try check(label("worksheet-ai-distribution-feedback") == "Column 1 holds the whole numbers 15 to 26 in order, so it may hold row numbers or identifiers and not measurements."
                  + " This card compares two columns of measurements: select the two columns to compare." && dataTraffic() == beforeHeader,
                  "ticking the setting checks the pairs again on this Mac, without the feedback and with the card's caution, and sends nothing")
    }

    func unreadableSelections(_ cards: Document) async throws {
        try check(pane.share.state == .on && pane.confirm.state == .on,
                  "the compound selection is tested with workbook sharing confirmed")
        let trafficBeforeChecks = dataTraffic()
        // Selections that cannot be read leave the card unread; Check gives Windows' text, which each new selection clears.
        // Since Windows 5.4.11 a selection with three or more columns of measurements is named as that, on the card as it is
        // drawn and at its Check: rows 1 to 13 hold numbers in 31 of the sheet's columns. A1:C13 holds them in two of its
        // three columns, and the two areas are single columns over different rows: both keep the selection's refusal.
        let rowsOfMany = "31 columns of measurements are selected. This card compares two sets of matched measurements: select the two columns to compare."
            + " To compare all 31, type your question below."
        for (script, caption, refusal) in [("selectCells({x:0,y:0,width:1,height:1})", "Current cell: Cards!A1", unpaired),
                                           ("selectCells({x:0,y:0,width:3,height:13})", "Selection: Cards!A1:C13", unpaired),
                                           ("selectCells({x:1,y:1,width:1,height:12,stack:[{x:0,y:0,width:1,height:13}]})", "Selection: Cards!A1:A13,B2:B13", unpaired),
                                           ("selectRows([[0,13]])", "Selection: Cards!1:13", rowsOfMany)] {
            try await select(cards, script, caption)
            try await waitCard("paired-interval", ["How many complete pairs are there?", "Check selected pairs"] + (refusal == unpaired ? [] : [refusal]),
                               caption + " did not leave the card unread", absent: [unpaired])
            try click("check")
            try await feedback(refusal, caption + " was not refused")
        }
        try check(pane.offer == nil && dataTraffic() == trafficBeforeChecks,
                  "with sharing confirmed, single-cell, three-column, disjoint and whole-row checks refuse locally without offering a method or contacting the provider")
        // Since Windows 5.4.12 two single columns chosen separately over the same rows are read as the two columns of one
        // range are, in whichever order they were chosen: A1:A13 with B1:B13 is checked as A1:B13 was.
        for (script, caption) in [("selectCells({x:1,y:0,width:1,height:13,stack:[{x:0,y:0,width:1,height:13}]})", "Selection: Cards!A1:A13,B1:B13"),
                                  ("selectCells({x:0,y:0,width:1,height:13,stack:[{x:1,y:0,width:1,height:13}]})", "Selection: Cards!B1:B13,A1:A13")] {
            try await select(cards, script, caption)
            try await waitCard("paired-interval", ["Local check found 12 complete pairs. Shapiro–Wilk W = 0.9669, P = 0.8757."],
                               caption + " was not checked as two columns of one range are", absent: [unpaired])
        }
        try check(dataTraffic() == trafficBeforeChecks, "two columns chosen separately over the same rows are checked on this Mac, the left one first")
        // The card's branch then offers its method for both ranges, in the order they were chosen, as Windows opens a method
        // for the selection as it stands (frmMain.OpenReviewedWorksheetCommand); Change sample choice returns to the card.
        // The first signed candidate of Mac 1.2.7 refused the branch: AI Assist offered a method for one rectangle only.
        // Both selections give the same reading, so the card is awaited by the live selection's fingerprint before the click:
        // a click on the card drawn for the selection before is refused and the card read again.
        let chosenSecond = try await cards.web.evaluateJavaScript("window.statsDirectGrid.aiSelectionFingerprint()") as? String
        try await wait("The card was not read for B1:B13 with A1:A13") { chosenSecond != nil && pane.guidanceFingerprint == chosenSecond }
        try await waitCard("paired-interval", ["Local check found 12 complete pairs. Shapiro–Wilk W = 0.9669, P = 0.8757."],
                           "B1:B13 with A1:A13 was not read before the branch")
        try click("normal")
        let separate = try await offered("Paired Student t test")
        try check(separate.contains("\nSelection: B1:B13,A1:A13\n") && dataTraffic() == trafficBeforeChecks,
                  "the card's branch for two columns chosen separately offers the paired t test for both ranges, in the order chosen")
        _ = await pane.changeSample()
        try await waitCard("paired-interval", ["Local check found 12 complete pairs. Shapiro–Wilk W = 0.9669, P = 0.8757."],
                           "Change sample choice did not return to the card for the two ranges")
        try await select(cards, "selectCells({x:36,y:0,width:2,height:2})", "Selection: Cards!AK1:AL2")
        try await waitCard("paired-interval", ["How many complete pairs are there?"], "AK1:AL2 did not leave the card unread", absent: [unpaired])
        try click("check")
        try await feedback("A paired difference is too large to check. Rescale the measurements and try again.", "The overflow was not refused")
        try await select(cards, "selectCells({x:39,y:0,width:2,height:6})", "Selection: Cards!AN1:AO6")
        try await waitCard("paired-interval", ["How many complete pairs are there?"], "AN1:AO6 did not leave the card unread", absent: ["too large"])
        try click("check")
        try await feedback("Cell AN5: ‘abc’ is not numeric. Correct it or use * for a missing value.", "Text in a pair was not refused")
        try await keptThroughToolbar(cards, "the paired card for AN1:AO6 and its Check feedback")
        try check(true, "Check refuses a difference too large to check and text in a pair, with the cell named, as the analysis would")
        // Areas are listed in the order selected, the current one last. Five read "A1,B1,C1,D1,…", so a change to the
        // fifth, the current one, leaves the caption, and the page, quiet.
        try await select(cards, "selectCells({x:4,y:0,width:1,height:1,stack:[0,1,2,3].map(x => ({x, y:0, width:1, height:1}))})", "Selection: Cards!A1,B1,C1,D1,…")
        let areas = try await waitCard("paired-interval", ["How many complete pairs are there?"], "Five areas did not leave the card unread", absent: ["Cell AN5"])
        try await grid(cards, "statsDirectGrid.selectCells({x:5,y:0,width:1,height:1,stack:[0,1,2,3].map(x => ({x, y:0, width:1, height:1}))})")
        try await Task.sleep(for: .milliseconds(400))
        try check(pane.guidanceToken == areas.token, "the page reports nothing for a change its short caption does not show")
        let unseen = await pane.answerCard("check", token: areas.token)
        try check(!unseen && pane.guidanceToken != areas.token, "a click after a change the caption does not show is refused against the live grid, and the card is read again")
    }

    func independentCards(_ cards: Document) async throws {
        try await waitCard("paired-interval", ["Change design"], "The card was not read again after the refused click")
        try click("back")
        let chosen = try await waitCard("choose", [chooseLine], "Change design did not return to the study-design question")
        try check(!chosen.text.contains("How many complete pairs"), "Change design returns to the study-design question without the evidence")
        try click("independent")
        let unread = try await waitCard("independent-interval", ["How many observations are there in each group?\nSelect one:", "Check two sample columns"],
                                       "Separate groups did not give the unread independent card")
        try check(unread.choices == ["check", "large", "normal", "non-normal", "back"], "an unread card offers all three Help choices")
        try click("check")
        try await feedback("Select the two visible sample columns, over the same rows.", "The independent Check was not refused")
        try await select(cards, "selectCells({x:24,y:0,width:2,height:8})", "Selection: Cards!Y1:Z8")
        let counts = try await waitCard("independent-interval", ["Column 1: n = 7. Shapiro–Wilk W = 0.978, P = 0.9493.\nColumn 2: n = 4. Shapiro–Wilk W = 0.9929, P = 0.9719.\nNo evidence against a normal distribution in either column.\nSelect one:\nAlso look at plots of the data."],
                                        "Y1:Z8 was not counted as two samples")
        try check(counts.choices == ["normal", "non-normal", "back"]
                  && counts.titles == ["Small to medium sample from a normal distribution",
                                       "Small to medium sample from a non-normal distribution", "Change design"]
                  && pane.guidance.accessibilityLabel() == "Independent interval measurements",
                  "unequal columns go straight to the two small-sample choices with the normality verdict")
        let smallConflict = "The local check found at most 100 observations in at least one sample. Choose the branch for the distributions within groups."
        try await refusedAgain("large", smallConflict, "a delayed Large sample choice is refused for the 7 and 4 observations")
        try await keptThroughToolbar(cards, "the independent card for Y1:Z8 and its conflict feedback")
        try click("non-normal")
        let mannWhitney = try await offered("Mann-Whitney U (two-sample Wilcoxon) test")
        try check(mannWhitney.contains("Menu: Analysis › Nonparametric › Mann-Whitney")
                  && mannWhitney.contains("Mann–Whitney compares relative ordering between groups. Use that question to decide whether it fits your goal."),
                  "the non-normal branch offers Mann–Whitney with Windows' advice")
        _ = await pane.changeSample()
        let kept = try await waitCard("independent-interval", ["Column 1: n = 7"], "Change sample choice did not return to the samples")
        try check(kept.choices == counts.choices, "Change sample choice retains the same two small-sample choices")

        let equalSelection = "selectCells({x:0,y:0,width:2,height:13})"
        try await select(cards, equalSelection, "Selection: Cards!A1:B13")
        let pairing = try await waitCard("independent-interval", ["Both columns hold 12 observations."], "Equal columns did not ask whether they are paired")
        try check(pairing.choices == ["check", "paired"] && pairing.titles == ["Yes, independent groups", "No, they are paired"]
                  && !pairing.text.contains("Select one:"), "equal columns show only the pairing decision first")
        try await refusedAgain("normal", "First say whether the two columns are independent groups or paired measurements.",
                               "a delayed distribution branch cannot bypass the pairing decision")
        try click("paired")
        let paired = try await waitCard("paired-interval", ["Local check found 12 complete pairs.", "Plot paired differences"],
                                        "No, they are paired did not check the same columns as matched pairs")
        try check(paired.token != pairing.token && pane.selectionLabel.stringValue == "Selection: Cards!A1:B13",
                  "No, they are paired keeps the selection but reads paired diagnostics on a new card")
        try click("back")
        _ = try await waitCard("choose", [chooseLine], "Change design did not return from the paired comparison")
        try click("independent")
        let askAgain = try await waitCard("independent-interval", ["Both columns hold 12 observations."], "Choosing independent asked no pairing question")
        try click("check")
        let confirmed = try await waitCard("independent-interval", ["Select one:", "Also look at plots of the data."],
                                           "Yes, independent groups did not show the distribution choices", absent: ["Both columns hold"])
        try check(confirmed.token != askAgain.token && confirmed.choices == ["normal", "non-normal", "back"],
                  "Yes, independent groups confirms the selected samples and reveals the small-sample choices")
        try click("normal")
        _ = try await offered("Unpaired Student t test")
        _ = await pane.changeSample()
        try await waitCard("independent-interval", ["Column 1: n = 12", "Select one:"],
                           "Change sample choice lost the independent confirmation", absent: ["Both columns hold"])

        try await select(cards, "selectCells({x:0,y:0,width:1,height:1})", "Current cell: Cards!A1")
        try await waitCard("independent-interval", ["How many observations are there in each group?", "Check two sample columns"],
                           "The card did not retire the confirmed samples for the intermediate selection")
        try await select(cards, equalSelection, "Selection: Cards!A1:B13")
        try await waitCard("independent-interval", ["Both columns hold 12 observations.", "Yes, independent groups"],
                           "A new selection did not reopen the pairing question")
        try check(true, "an intervening selection retires the pairing confirmation")

        try await select(cards, "selectCells({x:27,y:0,width:2,height:103})", "Selection: Cards!AB1:AC103")
        pane.input.string = "INDEPENDENT_A"
        pane.send()
        let large = try await waitCard("independent-interval", ["Column 1: n = 101\nColumn 2: n = 102", "Large sample (n > 100)"],
                                       "The tool did not stage the independent card for AB1:AC103")
        let independentReply = await text(pane)
        try check(independentReply.contains("Check the independent card below.") && pane.clarification == nil
                  && large.choices == ["large", "non-normal", "back"],
                  "an independent card with two large groups omits the small-sample wording")
        try await refusedAgain("normal", "The local check found more than 100 observations in each sample. Review their distributions before choosing a method.",
                               "a delayed Small to medium choice is refused for 101 and 102 observations")
        try click("large")
        let zTest = try await offered("Unpaired two-sample z(normal distribution) test")
        try check(zTest.contains("Menu: Analysis › Parametric › Unpaired z")
                  && zTest.contains("The Help routes large, well-behaved samples to the two-sample Z test for the difference in means."),
                  "more than 100 in each sample offers the z test with Windows' advice")
        _ = await pane.changeSample()
        try await select(cards, "selectCells({x:30,y:0,width:2,height:102})", "Selection: Cards!AE1:AF102")
        try await waitCard("independent-interval", ["Column 1: n = 101\nColumn 2: n = 4. Shapiro–Wilk W = 0.9929, P = 0.9719.",
                                                   "No evidence against a normal distribution in column 2. No result for column 1."],
                           "AE1:AF102 was not counted with the single-column verdict")
        try await refusedAgain("large", smallConflict, "the large-sample branch needs more than 100 in each sample")
        try await select(cards, "selectCells({x:24,y:0,width:2,height:8})", "Selection: Cards!Y1:Z8")
        try await waitCard("independent-interval", ["Column 1: n = 7", "Select one:"], "Y1:Z8 was not counted again")
        try click("normal")
        let unpairedT = try await offered("Unpaired Student t test")
        try check(unpairedT.contains("Menu: Analysis › Parametric › Unpaired t")
                  && unpairedT.contains("The unpaired t test compares means. Consider the spread in each group before using an equal-variance result."),
                  "Small to medium offers the unpaired t test with Windows' advice")
        let cancelFocus: Bool = button("Cancel").map(pressWithFocus) ?? false
        try await wait("Cancel did not return to the general choices") { pane.offer == nil && shown("worksheet-ai-help-choose") }
        try check(pane.distribution == nil && card() == nil, "Cancel dismisses the offer and the card it came from")
        try checkFocus(cancelFocus, viewer.window.firstResponder === pane.helpChoose,
                       "the keyboard focus on Cancel moves to Help me choose a method, the first of the general choices")
        // Continue for two ranges chosen separately: the method opens with each range's column, in the order chosen, as
        // Analyse opens it for separate ranges. Asked of the viewer as the pane asks it for a card's branch, for Browse
        // methods and for a method the assistant proposes. Rows that are not consecutive are still refused.
        try await select(cards, "selectCells({x:24,y:0,width:1,height:8,stack:[{x:25,y:0,width:1,height:8}]})", "Selection: Cards!Z1:Z8,Y1:Y8")
        let twoRanges = try await viewer.prepareWorksheetAIAnalysis("TUnpaired", for: cards)
        let beforeTwoRanges = viewer.documents.count
        try await viewer.continueWorksheetAIAnalysis(twoRanges, for: cards, isCurrent: { true })
        try await wait("Continue did not open the unpaired t test for two ranges") {
            viewer.documents.count == beforeTwoRanges + 1 && viewer.active?.kind == "operation" && viewer.active?.operationSourceSnapshot != nil
        }
        let twoRangesRun = viewer.active!
        let sliceList: [[String: Any]] = twoRangesRun.operationSourceSnapshot?["slices"] as? [[String: Any]] ?? []
        let slices: [[Int]] = sliceList.map { [$0["column"] as? Int ?? -1, $0["firstRow"] as? Int ?? -1, $0["lastRow"] as? Int ?? -1] }
        let twoRangesOpened: Bool = twoRangesRun.operationName == "TUnpaired" && twoRangesRun.operationSourceID == cards.id
        try check(twoRanges.selectionLabel == "Z1:Z8,Y1:Y8" && twoRangesOpened && slices == [[25, 1, 8], [24, 1, 8]],
                  "a method chosen in AI Assist for two ranges chosen separately opens with both, in the order chosen: \(twoRanges.selectionLabel) \(slices)")
        viewer.remove(twoRangesRun)
        viewer.tabs.selectTabViewItem(cards.item)
        try await wait("AI Assist did not return to the card workbook") { viewer.active === cards && pane.workbookID == cards.id && !pane.isBusy }
        try await grid(cards, "statsDirectGrid.selectRows([[0,2],[5,7]])")
        var mixedRefusal = ""
        do { _ = try await viewer.prepareWorksheetAIAnalysis("TUnpaired", for: cards) } catch { mixedRefusal = error.localizedDescription }
        try check(mixedRefusal == "Select worksheet cells, worksheet columns, or consecutive rows before choosing a method. Use one kind of selection.",
                  "rows that are not consecutive are refused before a method is offered: \(mixedRefusal.debugDescription)")
    }

    func stagedCards(_ cards: Document) async throws {
        // A design, with Windows' validation and one staged card a reply; then a method that is not available.
        try await select(cards, "selectCells({x:0,y:0,width:2,height:13})", "Selection: Cards!A1:B13")
        pane.input.string = "PAIRED_A"
        pane.send()
        try await waitCard("paired-interval", ["Local check found 12 complete pairs. Shapiro–Wilk W = 0.9669, P = 0.8757."], "The paired card was not staged and checked")
        let pairedReply = await text(pane)
        try check(pane.clarification == nil && pairedReply.contains("Check the paired card below."),
                  "the tool refuses a bad design, an extra argument and a second card, and stages one paired card")
        guard let unavailable = viewer.worksheetCommands.firstIndex(where: { $0.id == "Wilcoxon" }) else {
            throw ChatGPTTutor.Failure(message: "Wilcoxon is not in the Analyse catalogue")
        }
        viewer.worksheetCommands[unavailable].disabled = true
        let unavailableFocus: Bool = try pressWithFocus("non-normal")
        try await wait("An unavailable method did not clear the card") {
            pane.distribution == nil && label("worksheet-ai-notice") == "That method is unavailable. Choose another method in Analyse."
        }
        viewer.worksheetCommands[unavailable].disabled = false
        try check(pane.offer == nil, "a branch whose method is unavailable clears the card with Windows' text")
        try checkFocus(unavailableFocus, viewer.window.firstResponder === pane.helpChoose,
                       "the keyboard focus on a branch whose method is unavailable moves to Help me choose a method, the first of the general choices")
        pane.input.string = "CLARIFY_THEN_CARD_A"
        pane.send()
        try await wait("The clarifying question did not appear") { !pane.isBusy && pane.clarification != nil }
        try check(pane.distribution == nil && card() == nil, "after a clarifying question, the reply's card tool is refused: one card a reply")
    }

    func cardsInReplies(_ cards: Document) async throws {
        // Hidden while a reply runs; read when it completes, not when it was staged; dropped by Stop and by a new send.
        pane.input.string = "HOLD_CARD_A"
        pane.send()
        try await wait("The card reply did not stage its card") {
            guard exists("card-staged") else { return false }
            return (await text(pane)).contains("Card staged; reply still running.")
        }
        try check(pane.isBusy && card() == nil && !shown("worksheet-ai-help-choose"), "no card or choices show while the reply runs")
        try await grid(cards, "statsDirectGrid.selectCells({x:6,y:0,width:2,height:103})")
        try await wait("The selection label did not follow during the reply") { pane.selectionLabel.stringValue == "Selection: Cards!G1:H103" }
        try Data().write(to: storage.appendingPathComponent("card-release"))
        try await waitCard("paired-interval", ["Local check found 101 complete pairs"], "The completed reply's card was not read")
        try check(!pane.isBusy, "the card staged during a reply is read when the reply completes")
        openSharingOptions()
        pane.share.performClick(nil)
        try check(card()?.kind == "paired-interval" && pane.share.state == .off, "changing the sharing options keeps the card, which sends nothing")
        openSharingOptions()
        pane.share.performClick(nil)
        pane.confirm.performClick(nil)
        let rowsBeforeHold = await assistantRows(), holds = requestLines().filter { $0.contains("HOLD_A") }.count
        pane.input.string = "HOLD_A"
        pane.send()
        try check(card() == nil, "a new question hides the card at once")
        try await wait("The held question did not reach the fixture") { requestLines().filter { $0.contains("HOLD_A") }.count > holds }
        pane.stop()
        try await wait("Stop did not end the held reply") { !pane.isBusy }
        let rowsAfterHold = await assistantRows()
        try check(pane.distribution == nil && card() == nil && rowsAfterHold == rowsBeforeHold, "after Stop the card does not come back")
        pane.input.string = "STOP_CARD_A"
        pane.send()
        try await wait("The card reply did not stream before Stop") {
            guard exists("stop-card-staged") else { return false }
            return (await text(pane)).contains("Card staged before Stop.")
        }
        pane.stop()
        try await wait("Stop did not end the card reply") { !pane.isBusy }
        let stoppedCard = await text(pane)
        try check(pane.distribution == nil && stoppedCard.contains("[Reply stopped before completion.]")
                  && !shown("worksheet-ai-help-choose"), "Stop drops the pending card without repeating the opening shortcuts")
    }

    func cardsStayLocal(_ first: Document, _ cards: Document) async throws {
        // The card never travels: no card wording in any request, and no card choice in the conversation (Windows :120-126).
        pane.input.string = "AFTER_CARD_A"
        pane.send()
        try await wait("The follow-up did not finish") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("Follow-up without the card.")
        }
        let cardLog = requestLines().joined(separator: "\n")
        try check(!WorksheetAIChecks.cardWords.contains(where: cardLog.contains),
                  "no request carries a card's wording, and the follow-up's conversation holds no card choice")

        // A new conversation, hiding the dock and switching workbook each retire the card.
        for retire in ["New conversation", "Close", "workbook"] {
            pane.input.string = "DESIGN_A"
            pane.send()
            try await waitCard("choose", [chooseLine], "The study-design question did not appear before " + retire)
            switch retire {
            case "New conversation":
                let wasShared = pane.share.state == .on && pane.confirm.state == .on
                try newConversation()
                // A new conversation starts with the workbook's sharing off, as on Windows. The checks that follow share
                // the card workbook, so it is shared again here.
                try check(wasShared && pane.share.state == .off && pane.confirm.state == .off && pane.sharingButton.title == "Workbook not shared",
                          "New conversation turns off the sharing of the card workbook, which the user had confirmed")
                openSharingOptions()
                pane.share.performClick(nil)
                pane.confirm.performClick(nil)
                try check(pane.share.state == .on && pane.confirm.state == .on, "the card workbook is shared again after New conversation")
            case "Close":
                pane.hide()
                try await toolbar(cards, "worksheetAI")
                try await wait("AI Assist did not reopen on the card workbook") { pane.visible && pane.workbookID == cards.id }
            default:
                viewer.tabs.selectTabViewItem(first.item)
                try await wait("AI Assist did not follow workbook A") { pane.workbookID == first.id }
                viewer.tabs.selectTabViewItem(cards.item)
                try await wait("AI Assist did not return to the card workbook") { pane.workbookID == cards.id }
            }
            try check(pane.distribution == nil && card() == nil, retire == "workbook" ? "switching workbook retires the card" : retire + " retires the card")
        }
    }

    /// An offer chosen on a card stands on the card's reading (Windows binds its proposal to the card's selection and version,
    /// frmSpreadsheetGear.WorksheetAnalysis.cs:18-35): a change of "First row has column names" after the branch, or of the
    /// selection before the offer is prepared, refuses it as Windows refuses a target that changed (ScriptAIPane.WorksheetAnalysis.cs
    /// :393-398 and :405-410): the offer and its card go, the notice gives the offer's text, the general choices come back with
    /// the keyboard focus that was on the card or the offer, and nothing opens or is sent.
    func offersHeldToTheCard(_ cards: Document) async throws {
        // What a refusal leaves: no offer and no card, the general choices, and nothing opened.
        func cleared(_ documents: Int) -> Bool {
            pane.offer == nil && pane.distribution == nil && card() == nil && shown("worksheet-ai-help-choose")
                && viewer.documents.count == documents && viewer.active === cards
        }
        try await select(cards, "selectCells({x:42,y:0,width:2,height:5})", "Selection: Cards!AQ1:AR5")
        pane.input.string = "PAIRED_A"
        pane.send()
        let headed: String = "Local check found 4 complete pairs. Shapiro–Wilk W = 0.8634, P = 0.2725."
        try await waitCard("paired-interval", [headed], "The paired card was not staged for AQ1:AR5")
        try click("normal")
        _ = try await offered("Paired Student t test")
        let proceed: NSButton? = control("worksheet-ai-continue", in: pane.view)
        let continueFocus: Bool = proceed.map { viewer.window.makeFirstResponder($0) && viewer.window.firstResponder === $0 } ?? false
        let documents: Int = viewer.documents.count, quiet: [String] = dataTraffic()
        try await grid(cards, checkbox)
        try await wait("The page did not report First row has column names unticked") { cards.aiWorksheet?.headerRow == false }
        pane.showNotice("")
        proceed?.performClick(nil)
        try await wait("Continue after the header toggle was not refused: notice \(label("worksheet-ai-notice").debugDescription)") {
            label("worksheet-ai-notice") == WorksheetAICardChanged.message && pane.offer == nil
        }
        try check(cleared(documents) && dataTraffic() == quiet,
                  "Continue after First row has column names was unticked is refused as on Windows: the offer and its card go, the notice gives the offer's text, the general choices come back, and nothing opens or is sent")
        try checkFocus(continueFocus, viewer.window.firstResponder === pane.helpChoose,
                       "the keyboard focus on a refused Continue moves to Help me choose a method, the first of the general choices")
        try await grid(cards, checkbox)
        try await wait("The page did not report First row has column names ticked") { cards.aiWorksheet?.headerRow == true }
        pane.input.string = "PAIRED_A"
        pane.send()
        try await waitCard("paired-interval", [headed], "The paired card was not staged again for AQ1:AR5")

        // The selection changed between the branch click and the offer's preparation, which the page reports only once it
        // settles: made inside the very page call that captures the selection for the offer, by wrapping it once.
        _ = try await cards.web.callAsyncJavaScript("""
            const grid = window.statsDirectGrid, original = grid.worksheetAISelection;
            grid.worksheetAISelection = () => {
              grid.worksheetAISelection = original; window.statsDirectTestMoved = true;
              grid.selectCells({x:0,y:0,width:2,height:13}); return original();
            };
            return true;
            """, arguments: [:], in: nil, contentWorld: .page)
        let raced: [String] = dataTraffic(), opened: Int = viewer.documents.count
        pane.showNotice("")
        let raceFocus: Bool = try pressWithFocus("normal")
        try await wait("An offer for a selection changed under the card was not refused: notice \(label("worksheet-ai-notice").debugDescription)") {
            label("worksheet-ai-notice") == WorksheetAICardChanged.message
        }
        let moved = try await cards.web.evaluateJavaScript("window.statsDirectTestMoved === true") as? Bool
        try await wait("The page did not report A1:B13") { pane.selectionLabel.stringValue == "Selection: Cards!A1:B13" }
        try check(moved == true && cleared(opened) && dataTraffic() == raced,
                  "an offer whose selection changed between the branch click and its preparation is refused as on Windows: the card goes, the notice gives the offer's text, the general choices come back, and nothing opens or is sent")
        try checkFocus(raceFocus, viewer.window.firstResponder === pane.helpChoose,
                       "the keyboard focus on a branch whose offer is refused as it is prepared moves to Help me choose a method, the first of the general choices")
        pane.input.string = "PAIRED_A"
        pane.send()
        try await waitCard("paired-interval", ["Local check found 12 complete pairs. Shapiro–Wilk W = 0.9669, P = 0.8757."], "The paired card was not staged for A1:B13")

        // An error preparing the offer clears the card, with the error in the notice line, and the focus that was on the branch
        // moves to the first of the general choices.
        pane.showNotice("")
        cards.fileBusy = true
        let errorFocus: Bool = try pressWithFocus("normal")
        try await wait("An error preparing the offer did not clear the card") {
            pane.distribution == nil && label("worksheet-ai-notice") == WorksheetAICardChanged.message
        }
        cards.fileBusy = false
        try check(pane.offer == nil && card() == nil && shown("worksheet-ai-help-choose"), "an error preparing the offer clears the card and shows the error in the notice line")
        try checkFocus(errorFocus, viewer.window.firstResponder === pane.helpChoose,
                       "the keyboard focus on a branch whose offer cannot be prepared moves to Help me choose a method, the first of the general choices")
    }

    func cardNeedsWorkbookInFront(_ cards: Document, _ report: Document) async throws {
        // The card is offered only with the workbook in front (Windows: the grid must be the active window).
        viewer.tabs.selectTabViewItem(report.item)
        pane.input.string = "NO_CARD_A"
        pane.send()
        try await wait("The shared question without the workbook in front did not finish") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("No card offered.")
        }
        openSharingOptions()
        pane.share.performClick(nil)
        pane.input.string = "NO_CARD_QO"
        pane.send()
        try await wait("The question-only question without the workbook in front did not finish") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).components(separatedBy: "No card offered.").count == 3
        }
        try check(pane.workbookID == cards.id, "with another document in front, neither mode offers the card's tool, nor the clarifying question's")
    }

    /// A private workbook's cards without sharing, in one of the two modes: the chat without workbook (the default; the
    /// conversation travels) or the current question alone (Windows guidance-only: the card's tool alone). The cards are
    /// completed on this Mac and nothing about the workbook is in any request. The PEFR values of the example workbook,
    /// shifted, under private names.
    func privateCards(strict: Bool) async throws -> Document {
        let tag = strict ? "QZPRIVATE" : "QZCHAT"
        var privateCells: [[String: Any]] = [["col": 0, "row": 0, "text": "Qzbefore", "kind": "text"], ["col": 1, "row": 0, "text": "Qzafter", "kind": "text"]]
        for (row, pair) in zip([312, 242, 340, 388, 296, 254, 391, 402, 290], [300, 201, 232, 312, 220, 256, 328, 330, 231]).enumerated() {
            privateCells += [["col": 0, "row": row + 1, "text": String(100_000 + pair.0), "kind": "number"],
                             ["col": 1, "row": row + 1, "text": String(100_000 + pair.1), "kind": "number"]]
        }
        let secret = [tag + "_BOOK", tag + "_SHEET", "Qzbefore", "Qzafter", "100312", "100300", "Local check found", "W = 0.9393",
                      "W = 0.919", "W = 0.8906"]
        try JSONSerialization.data(withJSONObject: secret).write(to: storage.appendingPathComponent("private.json"))
        let qz = viewer.newDocument(kind: "grid", title: tag + "_BOOK", url: viewer.root.appendingPathComponent("Grid/index.html"))
        qz.workbookName = tag + "_BOOK.xlsx"
        qz.pendingWorkbook = ["name": tag + "_BOOK", "formulaCount": 0,
                              "sheets": [["name": tag + "_SHEET", "rows": 100, "columns": 8, "headerRow": true, "cells": privateCells]]]
        try await wait("AI Assist did not follow the private workbook") {
            pane.workbookID == qz.id && qz.pendingWorkbook == nil && qz.aiWorksheet?.hasData == true
        }
        try await select(qz, "selectColumns([[0,2]])", "Selection: " + tag + "_SHEET!A:B")
        if strict {
            openSharingOptions()
            pane.questionOnly.performClick(nil)
            try check(pane.sharingButton.title == "Question only", "current-question mode remains available without workbook sharing")
        } else {
            try check(pane.share.state == .off && pane.questionOnly.state == .off && pane.sharingButton.title == "Workbook not shared",
                      "a private workbook starts unshared, in the chat without workbook")
        }
        let start = requestLines().count
        pane.input.string = "PAIRED_QO"
        pane.send()
        let local = try await waitCard("paired-interval", ["Local check found 9 complete pairs. Shapiro–Wilk W = 0.9393, P = 0.5746.",
            "Suggested branch\nNo evidence against a normal distribution of the differences."],
            "The question-only card did not check the whole columns")
        let localReply = await text(pane)
        try check(local.titles == ["Plot paired differences", "Suggested · Small to medium sample from a normal distribution",
                                   "Small to medium sample from a non-normal distribution", "Change design"] && localReply.contains("Decision card offered without workbook data."),
                  "question only offers exactly the card's tool, answers every refused call with Windows' guidance-only texts (the help text for a tool not offered), and the card checks whole columns A:B to their last values")
        let quietQuestion = dataTraffic()
        _ = await pane.answerCard("large", token: local.token)
        try await feedback("The local check found at most 100 complete pairs. Choose the branch for the distribution of the differences.", "Large sample at 9 pairs gave no feedback")
        try click("normal")
        let questionOffer = try await offered("Paired Student t test")
        try check(questionOffer.contains("Selection: Columns A:B")
                  && questionOffer.contains("The paired t test addresses the mean difference. This branch assumes approximately normal differences."),
                  "in question-only mode a branch offers its method on this Mac")
        _ = await pane.changeSample()
        try await waitCard("paired-interval", ["Local check found 9 complete pairs."], "Change sample choice did not return in question-only mode")
        try click("back")
        try await waitCard("choose", [chooseLine], "Change design did not work in question-only mode")
        try click("independent")
        try await waitCard("independent-interval", ["Column 1: n = 9. Shapiro–Wilk W = 0.919, P = 0.3843.\nColumn 2: n = 9. Shapiro–Wilk W = 0.8906, P = 0.2023.",
                                                   "Both columns hold 9 observations.", "Yes, independent groups"],
                           "Separate groups did not count the private columns")
        try click("check")
        try await waitCard("independent-interval", ["Column 2: n = 9. Shapiro–Wilk W = 0.8906, P = 0.2023."], "Yes, independent groups did not work in question-only mode",
                           absent: ["Both columns hold"])
        try click("back")
        try await waitCard("choose", [chooseLine], "Change design did not return again")
        try click("paired")
        try await waitCard("paired-interval", ["Local check found 9 complete pairs."], "Same people or units did not check the private pairs again")
        try click("non-normal")
        _ = try await offered("Wilcoxon signed ranks test")
        let documents = viewer.documents.count
        pane.continueAnalysis()
        try await wait("Continue did not open Wilcoxon signed ranks") { viewer.documents.count == documents + 1 && viewer.active?.kind == "operation" }
        let operation = viewer.active!
        try check(operation.operationName == "Wilcoxon" && operation.operationSourceID == qz.id && pane.offer == nil && pane.distribution == nil
                  && dataTraffic() == quietQuestion,
                  "Continue opens the chosen method for the private workbook on this Mac, retires the card and sends nothing")
        viewer.remove(operation)
        // A question-only question after the card's choices, while the private list holds: nothing of the card may go with it.
        viewer.tabs.selectTabViewItem(qz.item)
        try await wait("AI Assist did not return to the private workbook") { pane.workbookID == qz.id && !pane.isBusy }
        pane.input.string = "QZ_AFTER_CARDS"
        pane.send()
        try await wait("The question after the private card's choices was not answered") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("General guidance without workbook data.")
        }
        try check(pane.distribution == nil && pane.offer == nil, "a question after the private card's choices is answered with no card")
        // The record kept after Continue (the method, Columns A:B with its nine complete pairs, and the branch's advice: the
        // card suggested the other branch, so its verdict is left out) is shown in the conversation and stays on this Mac:
        // only a row's text travels with a later question.
        let privateRecord = await decisionRecords().last ?? []
        let sentSince = dataTraffic().dropFirst(quietQuestion.count).joined(separator: "\n")
        let leaked = ["Selection at Continue", "complete pairs", "Columns A:B", "signed-rank test concerns"].filter { sentSince.contains($0) }
        let privateMethod: Bool = privateRecord.count == 3 && privateRecord.first == "STRONG:Wilcoxon signed ranks test"
        let privatePlace: String = privateRecord.count == 3 ? privateRecord[1] : ""
        let privateSelection: Bool = privatePlace.hasPrefix("DIV:Selection at Continue · ") && privatePlace.hasSuffix(" · Columns A:B · 9 complete pairs")
        var privateAdvice: String = "P:The signed-rank test concerns a shift in location and assumes roughly symmetric differences. If the aim is "
        privateAdvice += "specifically to estimate or test the mean difference, consider whether this answers your question."
        let privateReason: Bool = privateRecord.last == privateAdvice
        let stayedHere: Bool = sentSince.contains("QZ_AFTER_CARDS") && leaked.isEmpty
        try check(privateMethod && privateSelection && privateReason && stayedHere,
                  "the record kept after Continue is shown under its line and none of it goes with the next question (record \(privateRecord), sent \(leaked))")
        if !strict {
            // The box, ticked mid-chat: the next send is the current question alone.
            openSharingOptions()
            // The sharing panel's sentences wrap to the pane's width instead of widening it or being cut short.
            let oneLine = NSButton(checkboxWithTitle: "x", target: nil, action: nil).intrinsicContentSize.height
            let width = pane.confirm.availableTitleWidth
            pane.confirm.availableTitleWidth = 180
            let wrapped = pane.confirm.intrinsicContentSize.height
            pane.confirm.availableTitleWidth = width
            try check(pane.confirm.title == "This workbook contains no information that identifies people."
                      && wrapped >= 2 * oneLine - 4 && pane.share.title == "Share open workbook data (" + tag + "_BOOK) with ChatGPT",
                      "the sharing check boxes explain confirmation, name the workbook, and wrap in a narrow pane (one line \(oneLine), wrapped \(wrapped))")
            pane.questionOnly.performClick(nil)
            try check(pane.sharingButton.title == "Question only", "Send only the current question can be ticked during a chat")
            pane.input.string = "BOX_MIDCHAT"
            pane.send()
            try await wait("The question after ticking the box was not answered") {
                guard !pane.isBusy else { return false }
                return (await text(pane)).contains("BOX_MIDCHAT answered.")
            }
        }
        let questionLog = requestLines()[start...].joined(separator: "\n")
        try check(!secret.contains(where: questionLog.contains),
                  "no request \(strict ? "in question-only mode" : "in the chat without workbook, whose conversation travels,") carries the workbook, its sheet, headings, cells or the card's wording")
        return qz
    }

    func questionOnlyCards() async throws -> (Document, WorksheetAIHarness.Card) {
        // The default mode first, then the current question alone, each on a private workbook of its own.
        let chat = try await privateCards(strict: false)
        viewer.remove(chat)
        let qz = try await privateCards(strict: true)

        // The example workbook's PEFR columns, whole (Windows' A:B case): nine pairs, as Windows and R give them.
        guard let example = viewer.documents.last(where: { $0.kind == "grid" && $0.workbookName == "test.xlsx" }) else {
            throw ChatGPTTutor.Failure(message: "The example workbook is not open")
        }
        try JSONSerialization.data(withJSONObject: ["PEFR Before", "PEFR After", "test.xlsx", "Local check found"]).write(to: storage.appendingPathComponent("private.json"))
        viewer.tabs.selectTabViewItem(example.item)
        try await wait("AI Assist did not follow the example workbook") { pane.workbookID == example.id }
        try await select(example, "selectColumns([[0,2]])", "Selection: Parametric!A:B")
        pane.input.string = "PAIRED_QO"
        pane.send()
        let pefr = try await waitCard("paired-interval", ["Local check found 9 complete pairs. Shapiro–Wilk W = 0.9393, P = 0.5746.",
                                                          "Suggested · Small to medium sample from a normal distribution"], "The example's PEFR columns were not checked")
        try check(!pefr.choices.contains("check"), "the example's PEFR columns A:B give Windows' 9 pairs, W = 0.9393 and P = 0.5746 (R 4.6.1: 0.939305, 0.574604)")
        return (qz, pefr)
    }

    /// Automatic approval belongs only to the first conversation of an official example opened in StatsDirect.
    func exampleSharing(returningTo previous: Document) async throws {
        let original = viewer.root.appendingPathComponent("Examples/test.xlsx")
        let copyFile = directory.appendingPathComponent("Example copy.xlsx")
        try FileManager.default.copyItem(at: original, to: copyFile)
        try check(DistributedExample.verifiedContents(original) != nil && DistributedExample.verifiedContents(copyFile) != nil
                  && DistributedExample.verifiedContents(viewer.root.appendingPathComponent("Grid/index.html")) == nil,
                  "the packaged example and its renamed copy match the hash, while an unrelated file does not")
        let privateFile = storage.appendingPathComponent("private.json")
        let identitiesFile = storage.appendingPathComponent("workbooks.json")
        let oldPrivate = try? Data(contentsOf: privateFile)
        let oldIdentities = try Data(contentsOf: identitiesFile)
        defer {
            if let oldPrivate { try? oldPrivate.write(to: privateFile) }
            else { try? FileManager.default.removeItem(at: privateFile) }
            try? oldIdentities.write(to: identitiesFile)
        }

        viewer.openExcelURL(copyFile)
        try await wait("AI Assist did not follow the renamed example copy") {
            guard let doc = viewer.active, doc.openedFileURL == copyFile, doc.pendingWorkbook == nil else { return false }
            return pane.workbookID == doc.id && doc.aiWorksheet?.hasData == true
        }
        let copy = viewer.active!
        try check(!copy.isDistributedExample && pane.share.state == .off && pane.confirm.state == .off
                  && pane.sharingButton.title == "Workbook not shared" && !shown("worksheet-ai-sharing-warning"),
                  "normal Open never approves or applies the Example wording to a byte-identical copy")
        try await exampleQuestion("EXAMPLE_RENAMED_COPY", privateTexts: [copyFile.lastPathComponent, "PEFR Before", "PEFR After"])

        let fresh = try await openSharedExample()
        try newConversation()
        try check(label("worksheet-ai-notice").isEmpty && pane.sharingButton.title == "Workbook not shared"
                  && !shown("worksheet-ai-sharing-warning"), "New conversation returns to the unshared status")
        viewer.tabs.selectTabViewItem(copy.item)
        try await wait("AI Assist did not return to the unshared copy") { pane.workbookID == copy.id }
        viewer.tabs.selectTabViewItem(fresh.item)
        try await wait("AI Assist did not return to the example's new conversation") { pane.workbookID == fresh.id }
        try check(pane.share.state == .off && pane.confirm.state == .off && pane.sharingButton.title == "Workbook not shared",
                  "a new conversation starts unshared before the first send and stays unshared when the workbook is reselected")
        let freshEdit = "PRIVATE_CELL_AFTER_NEW_EXAMPLE_CHAT"
        try await grid(fresh, "statsDirectGrid.setCellText({col:0,row:1,text:'\(freshEdit)'})")
        try await wait("The edit in the new example conversation was not registered") { fresh.gridVersion > 0 }
        try await exampleQuestion("EXAMPLE_NEW_CONVERSATION", privateTexts: ["test.xlsx", freshEdit, "PEFR Before"])
        try testExampleShareNeedsConfirmation()
        viewer.remove(fresh)
        viewer.remove(copy)

        try await visibilityRevokesSharing(identitiesFile: identitiesFile, privateFile: privateFile)
        let edited = try await openSharedExample()
        try setExampleIdentity(edited, at: identitiesFile)
        pane.input.string = "EXAMPLE_SHARED"
        pane.send()
        try await wait("The question about the shared example workbook was not answered") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("Example shared reply.")
        }
        try check(true, "a question about the verified bundled example offers the workbook's reading tools")
        let exampleVersion = edited.gridVersion
        let automaticContext = ScriptAIContext(viewer: viewer, script: nil, workbook: edited,
                                               usesSessionConsent: false, worksheetAssist: true, automaticExample: true) { true }
        let changed = "PRIVATE_CELL_AFTER_EXAMPLE_EDIT"
        try await grid(edited, "statsDirectGrid.setCellText({col:0,row:1,text:'\(changed)'})")
        try await wait("A change to the example workbook did not withdraw its sharing") {
            !edited.isDistributedExample && pane.share.state == .off && pane.confirm.state == .off
                && label("worksheet-ai-notice") == WorksheetAIPane.exampleChangedNotice
        }
        try check(pane.sharingButton.title == "Question only" && !shown("worksheet-ai-sharing-warning"),
                  "editing the shared example ends sharing and keeps earlier shared messages behind")
        try await examplePageRejectsPrematureRead(automaticContext, workbook: edited, before: exampleVersion)
        try await exampleQuestion("EXAMPLE_AFTER_CHANGE", privateTexts: ["test.xlsx", changed, "PEFR Before"])
        try testExampleShareNeedsConfirmation()
        viewer.remove(edited)

        // Windows 5.4.11: a card of the guide that waits for its answer stays when an edit ends the example's automatic sharing.
        let guided = try await openSharedExample()
        pane.helpChoose.performClick(nil)
        try await wait("Help me choose a method did not ask what sort of investigation this is for the shared example") {
            !pane.isBusy && pane.clarification?.card.dimension == "goal" && pane.guidanceFingerprint != nil
        }
        try await grid(guided, "statsDirectGrid.setCellText({col:0,row:1,text:'FICTIONAL_CELL_WHILE_A_CARD_WAITS'})")
        try await wait("An edit while a card of the guide waited did not withdraw the example's sharing") {
            !guided.isDistributedExample && pane.share.state == .off && pane.confirm.state == .off
                && label("worksheet-ai-notice") == WorksheetAIPane.exampleChangedNotice
        }
        try check(pane.clarification?.card.dimension == "goal", "the guide's card stays when an edit ends the example's sharing, which the notice explains")
        try await wait("The guide's card that stayed did not take its answer") {
            if pane.clarification?.card.dimension == "scale" { return true }
            _ = await pane.answerClarification("within", token: pane.guidanceToken)
            return pane.clarification?.card.dimension == "scale"
        }
        try check(true, "and the card that stayed takes its answer: the question about the measurement scale follows")
        viewer.remove(guided)

        let unedited = try await openSharedExample()
        let saved = directory.appendingPathComponent("Private example Save As.xlsx")
        try await saveSharedExample(unedited, to: saved)
        try check(DistributedExample.verifiedContents(saved) != nil,
                  "Save As withdraws automatic approval even when the saved workbook is still byte-identical")
        try await exampleQuestion("EXAMPLE_AFTER_SAVE", privateTexts: [saved.lastPathComponent, "PEFR Before", "PEFR After"])
        viewer.remove(unedited)

        for change in ExampleChange.allCases {
            try await exampleSharingDuringReply(change, identitiesFile: identitiesFile)
        }
        returnTo(previous)
        try await wait("The document in front before the example checks did not come back") {
            viewer.active === previous && !pane.isBusy && (previous.kind != "grid" || pane.workbookID == previous.id)
        }
    }

    /// Brings an earlier document back to the front if it is still open. Opening the Example closes an untouched start-up
    /// worksheet, and an NSTabView raises an exception when asked for a closed tab: AppKit hides it, and the app crashes later.
    func returnTo(_ doc: Document) {
        if viewer.documents.contains(where: { $0 === doc }) { viewer.tabs.selectTabViewItem(doc.item) }
    }

    func openSharedExample() async throws -> Document {
        let oldIDs = Set(viewer.documents.map(\.id))
        viewer.openExampleWorkbook()
        try await wait("AI Assist did not follow the new bundled example") {
            guard let doc = viewer.active, doc.workbookName == "test.xlsx", !oldIDs.contains(doc.id),
                  doc.pendingWorkbook == nil, doc.aiWorksheet?.hasData == true else { return false }
            return pane.workbookID == doc.id && pane.share.state == .on && pane.confirm.state == .on
        }
        let doc = viewer.active!
        try check(doc.isDistributedExample && pane.sendButton.title == "Send"
                  && pane.sharingButton.title == "Sharing the public Example workbook" && label("worksheet-ai-notice").isEmpty
                  && !viewer.aiSharing.accepts([doc.id]),
                  "the verified example opened through the Help action starts shared only in its worksheet conversation")
        return doc
    }

    // A hide followed by Undo leaves the same visible data.
    // Both transitions must retire the old grant even though the values
    // and the visible positions are identical again by the next send.
    func visibilityRevokesSharing(identitiesFile: URL, privateFile: URL) async throws {
        let old = try? Data(contentsOf:privateFile)
        let book = try await openSharedExample()
        defer {
            viewer.remove(book)
            if let old { try? old.write(to:privateFile) }
            else { try? FileManager.default.removeItem(at:privateFile) }
        }
        try setExampleIdentity(book, at:identitiesFile)
        try Data("[]".utf8).write(to:privateFile)
        pane.input.string = "EXAMPLE_SHARED"
        pane.send()
        try await wait("The mock did not inspect the unchanged Example") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains("Example shared reply.")
        }
        let draft = "UNSENT_AFTER_ROW_HIDE"
        pane.input.string = draft
        let grant = viewer.aiSharing
        grant.approve([book.id])
        let before = grant.historyRevision
        try await grid(book, """
            const g=statsDirectGrid;
            g.selectCells({x:0,y:3,width:1,height:1});
            if (!g.worksheetCommand('hideRows').changed) throw Error('Hide refused');
            """)
        try await wait("Hiding a row did not withdraw both grants") {
            !grant.accepted && grant.historyRevision > before && self.pane.share.state == .off
        }
        try check(pane.input.string == draft, "the draft stays local when a row is hidden")
        try check(pane.sharingButton.title == "Question only", "the next question omits the previously shared workbook")
        grant.approve([book.id])
        try await grid(book, "statsDirectGrid.undo()")
        try await wait("Undo did not withdraw the narrower sharing grant") {
            !grant.accepted && book.worksheetMenuState["hiddenRows"] as? Bool == false
        }
        try check(pane.confirm.state == .off, "Undo never restores an earlier confirmation")
        try await exampleQuestion("EXAMPLE_AFTER_CHANGE", privateTexts: [draft, "test.xlsx", "PEFR Before", "Example shared reply."])
    }

    func setExampleIdentity(_ doc: Document, at file: URL) throws {
        let data = try Data(contentsOf: file)
        guard var identities = try JSONSerialization.jsonObject(with: data) as? [String: String] else {
            throw ChatGPTTutor.Failure(message: "Worksheet mock workbook identities are unavailable")
        }
        identities["Example"] = doc.id
        try JSONSerialization.data(withJSONObject: identities).write(to: file, options: .atomic)
    }

    func exampleQuestion(_ question: String, privateTexts: [String]) async throws {
        try JSONSerialization.data(withJSONObject: privateTexts)
            .write(to: storage.appendingPathComponent("private.json"), options: .atomic)
        let before = dataTraffic().count
        pane.input.string = question
        pane.send()
        try await wait("The unshared example question \(question) was not answered") {
            guard !pane.isBusy else { return false }
            return (await text(pane)).contains(question + " answered.")
        }
        let traffic = dataTraffic().dropFirst(before).joined(separator: "\n")
        try check(traffic.contains(question) && !privateTexts.contains(where: traffic.contains),
                  "the unshared \(question) request contains neither the workbook name nor its protected contents")
    }

    func examplePageRejectsPrematureRead(_ context: ScriptAIContext, workbook: Document, before: Int) async throws {
        let editedVersion = workbook.gridVersion
        // The edit has reached WebKit, but model the interval before its change notification reaches the Swift host.
        workbook.gridVersion = before
        defer { workbook.gridVersion = editedVersion }
        try context.check()
        let requests: [(String, [String: Any])] = [
            ("statsdirect_workspace", [:]),
            ("statsdirect_read_data", ["documentId": workbook.id, "columns": [0], "firstRow": 2, "lastRow": 2]),
        ]
        for (name, arguments) in requests {
            var pageError: String?
            do { _ = try await context.call(name, arguments) }
            catch { pageError = viewer.javaScriptMessage(error) }
            try check(pageError?.localizedCaseInsensitiveContains("example workbook has changed") == true,
                      "\(name) is refused by WebKit while the native example version still appears unedited: \(pageError ?? "no refusal")")
        }
    }

    func testExampleShareNeedsConfirmation() throws {
        openSharingOptions()
        pane.share.performClick(nil)
        let before = requestLines().count
        pane.input.string = "EXAMPLE_SHARE_WITHOUT_CONFIRMATION"
        pane.send()
        try check(pane.share.state == .on && pane.confirm.state == .off && !pane.sendButton.isEnabled
                  && !pane.isBusy && requestLines().count == before && pane.input.string == "EXAMPLE_SHARE_WITHOUT_CONFIRMATION",
                  "checking Share after an edit sends neither the question nor cells until the user confirms")
        pane.confirm.performClick(nil)
        try check(pane.confirm.state == .on && pane.sendButton.isEnabled && pane.sendButton.title == "Send"
                  && pane.sharingButton.title == "Workbook shared",
                  "explicit confirmation can share the edited example as an ordinary workbook")
        openSharingOptions()
        pane.share.performClick(nil)
    }

    func saveSharedExample(_ doc: Document, to destination: URL) async throws {
        viewer.saveExcel(doc, to: destination)
        try await wait("Save As did not complete for the bundled example") {
            !doc.fileBusy && doc.openedFileURL == destination
        }
        try check(FileManager.default.fileExists(atPath: destination.path) && !doc.isDistributedExample
                  && pane.share.state == .off && pane.confirm.state == .off
                  && pane.sharingButton.title != "Sharing the public Example workbook" && !shown("worksheet-ai-sharing-warning"),
                  "a successful Save As under a private filename withdraws automatic example sharing")
    }

    enum ExampleChange: String, CaseIterable {
        case save, edit, rename

        var privateText: String {
            switch self {
            case .save: "Private held example Save As.xlsx"
            case .edit: "PRIVATE_CELL_DURING_EXAMPLE_REPLY"
            case .rename: "PRIVATE_RENAMED_EXAMPLE_SHEET"
            }
        }
    }

    func exampleSharingDuringReply(_ change: ExampleChange, identitiesFile: URL) async throws {
        let doc = try await openSharedExample()
        try setExampleIdentity(doc, at: identitiesFile)
        let action = change.rawValue
        let marker = "EXAMPLE_DURING_" + action.uppercased()
        let privateText = change.privateText
        let before = dataTraffic().count
        pane.input.string = marker
        pane.send()
        try await wait("The earlier public metadata for \(marker) did not reach the mock") {
            pane.isBusy && exists("example-\(action)-read-ready")
        }
        switch change {
        case .save:
            try await saveSharedExample(doc, to: directory.appendingPathComponent(privateText))
        case .edit:
            try await grid(doc, "statsDirectGrid.setCellText({col:0,row:1,text:'\(privateText)'})")
            try await wait("The edit while the example reply was active did not withdraw sharing") {
                doc.gridVersion > 0 && pane.share.state == .off && pane.confirm.state == .off
            }
        case .rename:
            // The Mac grid has no rename command. Inject the changed name through its normal workbook load path.
            try await grid(doc, """
                const data = window.statsDirectGrid.excelData();
                data.sheets[0].name = '\(privateText)';
                window.statsDirectGrid.applyWorkbook(data)
                """)
            try await wait("The renamed example sheet did not reach the native worksheet state") {
                doc.aiWorksheet?.sheetNames.first == privateText
            }
            // The pane withdraws the sharing when the page's state reaches it, which is after the names reach the document:
            // wait for that, and say what was seen if it does not come.
            var seen = ""
            do {
                try await wait("") {
                    seen = "grid version \(doc.gridVersion), still the example \(doc.isDistributedExample), share \(pane.share.state == .on), "
                        + "confirm \(pane.confirm.state == .on), notice “\(label("worksheet-ai-notice"))”"
                    return doc.gridVersion == 0 && !doc.isDistributedExample && pane.share.state == .off
                        && pane.confirm.state == .off && label("worksheet-ai-notice") == WorksheetAIPane.exampleChangedNotice
                }
            } catch {
                throw ChatGPTTutor.Failure(message: "A changed sheet name did not retire the example's automatic approval with its notice while the reply was active. Seen: " + seen)
            }
            try check(true, "a sheet name alone retires automatic approval and explains why while the reply is active")
        }
        try Data().write(to: storage.appendingPathComponent("example-\(action)-read-release"))
        try await wait("The mock did not observe refused reads after the example \(action)") {
            !pane.isBusy && exists("example-\(action)-read-refused")
        }
        let traffic = dataTraffic().dropFirst(before).joined(separator: "\n")
        try check(traffic.contains(marker) && !traffic.contains(privateText),
                  "late metadata and cell requests after the example \(action) cannot disclose the new private name or data")
        if change == .rename {
            try await exampleQuestion("EXAMPLE_RENAMED_SHEET", privateTexts: ["test.xlsx", privateText, "PEFR Before"])
        }
        viewer.remove(doc)
    }

    func policyAndCleanup(_ first: Document, _ cards: Document, _ qz: Document, _ report: Document, pefrToken: String) async throws {
        // A policy that disables AI hides the card and refuses its clicks. Setting it can end the ChatGPT connection, so it comes last.
        UserDefaults.standard.set(true, forKey: "DisableOnlineTutor")
        pane.updateControls()
        let disabledClick = await pane.answerCard("normal", token: pefrToken)
        try check(card() == nil && !disabledClick, "a policy that disables AI hides the card and refuses its clicks")
        let unsent = dataTraffic(), draft = pane.input.string
        pane.input.string = "KEEP_THIS_QUESTION"
        pane.send()
        try check(label("worksheet-ai-notice") == TutorPolicy.message && pane.input.string == "KEEP_THIS_QUESTION" && !pane.isBusy && dataTraffic() == unsent,
                  "Return in the reply field under that policy gives the reason, as Send does on Windows, keeps the question and sends nothing")
        pane.input.string = draft
        UserDefaults.standard.set(false, forKey: "DisableOnlineTutor")
        try? FileManager.default.removeItem(at: storage.appendingPathComponent("private.json"))
        viewer.remove(qz)
        viewer.remove(cards)
        viewer.tabs.selectTabViewItem(first.item)
        try await wait("AI Assist did not return to workbook A after the card checks") { pane.workbookID == first.id }
        if viewer.documents.contains(where: { $0 === report }) { viewer.remove(report) }   // the preflight's routing closes it to leave no report open
        viewer.tabs.selectTabViewItem(first.item)
        try await toolbar(first, "worksheetLearn")
        try await wait("Learn did not open from the toolbar") { viewer.active?.kind == "learn" }
        try check(pane.workbookID == first.id, "Learning opens from the toolbar without retargeting worksheet AI")
        UserDefaults.standard.set(true, forKey: "DisableOnlineTutor")
        pane.updateControls()
        try check(!pane.sendButton.isEnabled && !pane.share.isEnabled, "managed online AI disable blocks worksheet sending and sharing")
        UserDefaults.standard.set(false, forKey: "DisableOnlineTutor")
    }
}

// The cards with the keyboard and in a narrow window: Codex's preflight checklist asks for both in the Mac build
// (distribution-preflight/README.md:11).
extension WorksheetAIHarness {
    /// Whether the run prints the routes Tab takes through the pane (pass --keyboard-report after the app's path to
    /// Scripts/test-worksheet-ai.sh).
    var keyboardReport: Bool { CommandLine.arguments.contains("--keyboard-report") }

    /// Keyboard navigation (System Settings ▸ Keyboard), on for this process only while it is set. With it off, as on this Mac, AppKit
    /// lets a view take part in Tab only when it needs its window to be key to take keys (needsPanelToBecomeKey: text and web views),
    /// so no button does; with it on, every enabled, shown button does. While this is set the driver gives NSButton that answer,
    /// and otherwise leaves the question to AppKit. The system setting is neither read nor changed.
    nonisolated(unsafe) static var keyboardNavigation = false
    nonisolated(unsafe) static var keyboardNavigationHooked = false
    func keyboardNavigation(_ on: Bool) {
        if !Self.keyboardNavigationHooked {
            Self.keyboardNavigationHooked = true
            let selector = #selector(getter: NSView.needsPanelToBecomeKey)
            typealias Getter = @convention(c) (AnyObject, Selector) -> Bool
            let appKit = unsafeBitCast(class_getMethodImplementation(NSButton.self, selector), to: Getter.self)
            let answer: @convention(block) (AnyObject) -> Bool = { button in WorksheetAIHarness.keyboardNavigation || appKit(button, selector) }
            let implementation = imp_implementationWithBlock(answer)
            if let own = class_getInstanceMethod(NSButton.self, selector), own != class_getInstanceMethod(NSControl.self, selector) {
                method_setImplementation(own, implementation)
            } else {
                class_addMethod(NSButton.self, selector, implementation, "B@:")
            }
        }
        Self.keyboardNavigation = on
    }

    /// A key pressed and released as a person's reaches the window, built as Tests/help-pane-driver.swift:246 builds its Tab, with the
    /// characters the system gives: under Shift, Tab's backtab in charactersIgnoringModifiers too, from which AppKit takes the
    /// direction. WebKit takes the focus and hands it on in its own time, so a press that leaves the focus in a web view waits.
    func press(_ code: UInt16, _ characters: String, _ modifiers: NSEvent.ModifierFlags = []) async {
        let window: NSWindow = viewer.window
        for type in [NSEvent.EventType.keyDown, .keyUp] {
            if let event = NSEvent.keyEvent(with: type, location: .zero, modifierFlags: modifiers, timestamp: ProcessInfo.processInfo.systemUptime,
                                            windowNumber: window.windowNumber, context: nil, characters: characters,
                                            charactersIgnoringModifiers: characters, isARepeat: false, keyCode: code) {
                window.sendEvent(event)
            }
        }
        try? await Task.sleep(for: .milliseconds(window.firstResponder is WKWebView ? 400 : 10))
    }
    static let backtab = String(UnicodeScalar(UInt8(0x19)))
    /// Tab (keyCode 48), Shift-Tab (back) and their Control forms, which leave a text view whose Tab types a tab.
    func tab(back: Bool = false, control: Bool = false) async {
        var modifiers: NSEvent.ModifierFlags = back ? [.shift] : []
        if control { modifiers.insert(.control) }
        await press(48, back ? Self.backtab : "\t", modifiers)
    }
    /// Space (keyCode 49), which presses the focused button.
    func space() async { await press(49, " ") }

    /// Where the keyboard focus is, as the routes name it.
    func focusName(_ responder: NSResponder?) -> String {
        guard let responder else { return "nothing" }
        if responder === viewer.window { return "the window" }
        if responder === pane.input { return "the composer" }
        if responder === pane.transcript.web { return "the transcript" }
        if let web = responder as? WKWebView {
            return viewer.documents.first(where: { $0.web === web }).map { "the page of " + $0.title } ?? "a web page"
        }
        if let button = responder as? NSButton { return "[" + button.title + "]" }
        if let view = responder as? NSView, let id = view.identifier?.rawValue, !id.isEmpty { return id }
        return String(describing: type(of: responder))
    }

    /// The pane's controls a keyboard user meets, in its visual order (its stack top to bottom, each row leading to trailing): its
    /// buttons, the composer and the transcript, the shown ones only.
    func paneControls() -> [NSView] {
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        var found: [NSView] = []
        func walk(_ view: NSView) {
            guard !view.isHidden, view.window != nil else { return }
            if view is NSButton || view === pane.input || view === pane.transcript.web { found.append(view); return }
            if let stack = view as? NSStackView { stack.arrangedSubviews.forEach(walk) }
            else if let scroll = view as? NSScrollView { if let document = scroll.documentView { walk(document) } }
            else { view.subviews.forEach(walk) }
        }
        pane.view.subviews.forEach(walk)
        return found
    }

    /// The buttons a keyboard user must reach in the pane as it stands, in its visual order: the card's choices, the general choices,
    /// the offer's buttons and the clarifying question's answers, each group with what is shown of it.
    func keyboardTargets() -> [(group: String, buttons: [NSView])] {
        let controls = paneControls()
        func inside(_ id: String) -> [NSView] {
            guard let box: NSView = control(id, in: pane.view) else { return [] }
            return controls.filter { $0.isDescendant(of: box) }
        }
        let choices: [NSButton] = [pane.helpChoose, pane.chooseMethod]
        let general: [NSView] = controls.filter { control in choices.contains { $0 === control } }
        let proceed: NSButton? = control("worksheet-ai-continue", in: pane.view)
        let offer: [NSView] = proceed?.superview?.superview.map { panel in controls.filter { $0.isDescendant(of: panel) } } ?? []
        let groups: [(group: String, buttons: [NSView])] = [("card", inside("worksheet-ai-distribution")), ("general choices", general),
                                                              ("offer", offer), ("clarification", inside("worksheet-ai-clarification"))]
        return groups.filter { !$0.buttons.isEmpty }
    }

    /// Where Tab, or Shift-Tab with `back`, takes the focus from `start`, press by press, until it stays or comes round again. Tab leaves
    /// the composer as it leaves Learning's question box and Windows' (Claude's retest, 12 December 2026); were anything typed there, it
    /// is taken out again.
    func route(from start: NSView, back: Bool = false, presses: Int = 40) async -> (steps: [String], visited: [NSResponder]) {
        _ = viewer.window.makeFirstResponder(start)
        var current: NSResponder? = viewer.window.firstResponder
        var visited: [NSResponder] = current.map { [$0] } ?? []
        var steps: [String] = [], inPage = 0
        for _ in 0..<presses {
            let inComposer = current === pane.input, draft = pane.input.string
            await tab(back: back)
            if inComposer { pane.input.string = draft }
            let now = viewer.window.firstResponder
            let key = back ? "Shift-Tab" : "Tab"
            if now === current, now is WKWebView, inPage < 3 { inPage += 1; continue }
            if inPage > 0 { steps.append(key + " pressed \(inPage + 1) times in the page" + (now === current ? "" : " then")) }
            inPage = 0
            if now === current { steps.append(key + " stays"); break }
            steps.append(key + " → " + focusName(now))
            guard let now, !visited.contains(where: { $0 === now }) else { steps.append("(round again)"); break }
            visited.append(now)
            current = now
        }
        return (steps, visited)
    }

    /// The keyboard's routes through the pane as it stands: Tab in the composer; from each control before the choices, in the pane's
    /// visual order, the route Tab takes and how many of each group's buttons it meets; and Shift-Tab back from each group's last
    /// button. Printed with --keyboard-report.
    @discardableResult
    func measureKeyboard(_ state: String) async -> [String] {
        let setting = Self.keyboardNavigation ? "Keyboard navigation on (this process)" : "Keyboard navigation as set on this Mac (off)"
        let controls = paneControls(), targets = keyboardTargets()
        let end = controls.firstIndex { $0 === pane.transcript.web }.map { $0 + 1 }
            ?? controls.firstIndex { $0.isDescendant(of: pane.guidance) } ?? controls.count
        var lines: [String] = []
        let draft = pane.input.string
        _ = viewer.window.makeFirstResponder(pane.input)
        pane.input.string = ""
        await tab()
        let typed = pane.input.string, kept = viewer.window.firstResponder === pane.input
        lines.append("in the composer Tab " + (typed == "\t" && kept ? "types a tab and keeps the focus"
                                                : "gives \(typed.debugDescription) and the focus to \(focusName(viewer.window.firstResponder))"))
        pane.input.string = draft
        for start in controls[..<end] where (start as? NSControl)?.isEnabled != false {
            let (steps, visited) = await route(from: start)
            let met = targets.map { "\($0.group) \($0.buttons.filter { button in visited.contains { $0 === button } }.count)/\($0.buttons.count)" }
            lines.append("from \(focusName(start)): " + (steps.isEmpty ? "no press" : steps.joined(separator: ", ")) + " · reached " + met.joined(separator: ", "))
        }
        for group in targets {
            guard let last = group.buttons.last else { continue }
            let (steps, _) = await route(from: last, back: true)
            lines.append("back from \(focusName(last)): " + steps.joined(separator: ", "))
        }
        if keyboardReport { for line in lines { print("KEYBOARD: \(setting) · \(state) · " + line) } }
        fflush(stdout)
        _ = viewer.window.makeFirstResponder(pane.input)
        return lines
    }

    /// Space pressed on the focused button and the keyboard focus put at once on `elsewhere`, before anything the press began has run:
    /// the user moving on while a card is read or comes back.
    func spaceThenFocus(_ elsewhere: NSResponder) {
        let window: NSWindow = viewer.window
        for type in [NSEvent.EventType.keyDown, .keyUp] {
            if let event = NSEvent.keyEvent(with: type, location: .zero, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                            windowNumber: window.windowNumber, context: nil, characters: " ", charactersIgnoringModifiers: " ",
                                            isARepeat: false, keyCode: 49) {
                window.sendEvent(event)
            }
        }
        window.makeFirstResponder(elsewhere)
    }
}

extension WorksheetAIHarness {
    /// The keyboard in the pane, in each state it must get through (the study-design question, the paired card, the offer, the
    /// general choices and the clarifying question), then the keyboard alone from a card to its method, and focus the user moves
    /// elsewhere. Tab reached nothing in the pane before it linked its controls (linkKeyViews): it joins the window after the
    /// window has made its key view loop.
    func keyboardCards(_ cards: Document) async throws {
        if keyboardReport {
            let window: NSWindow = viewer.window
            print("KEYBOARD: the window: key \(window.isKeyWindow), autorecalculatesKeyViewLoop \(window.autorecalculatesKeyViewLoop), initial first responder "
                  + focusName(window.initialFirstResponder) + ", the composer's next key view " + focusName(pane.input.nextKeyView))
        }
        try await select(cards, "selectCells({x:24,y:0,width:2,height:8})", "Selection: Cards!Y1:Z8")
        pane.input.string = "DESIGN_A"
        pane.send()
        _ = try await waitCard("choose", [chooseLine], "The study-design question did not appear for the keyboard's routes")
        try await checkRoutes("the study-design question", "card")
        try click("paired")
        _ = try await waitCard("paired-interval", ["Local check found 4 complete pairs."], "The paired card did not appear for the keyboard's routes")
        try await checkRoutes("the paired card", "card")
        try click("normal")
        _ = try await offered("Paired Student t test")
        try await checkRoutes("the offer", "offer")
        button("Cancel")?.performClick(nil)
        try await wait("Cancel did not bring back the general choices for the keyboard's routes") { pane.offer == nil && shown("worksheet-ai-help-choose") }
        try await checkRoutes("the general choices", "general choices")
        pane.input.string = "CLARIFY_THEN_CARD_A"
        pane.send()
        try await wait("The clarifying question did not appear for the keyboard's routes") { !pane.isBusy && pane.clarification != nil }
        try await checkRoutes("the clarifying question", "clarification")
        try await keyboardOnlyPath(cards)
        try await focusMovedElsewhere(cards)
    }

    /// The routes in the pane as it stands. With Keyboard navigation off, as on this Mac, Tab passes over buttons as it does on every
    /// Mac: Tab in the composer types no tab but moves on, as from Learning's question box and Windows' (Option-Tab types one; Claude's
    /// retest, 12 December 2026), and from More Tab reaches the transcript and then the composer.
    /// With it on, Tab from More meets every enabled control of the pane in visual order (Tab leaves
    /// the composer too), the buttons of the card, the general choices, the offer or the clarifying question among them; from each
    /// control before the choices it meets every one that follows; and Shift-Tab from the last retraces the route to the first.
    func checkRoutes(_ state: String, _ group: String) async throws {
        if keyboardReport { for on in [false, true] { keyboardNavigation(on); await measureKeyboard(state) } }
        keyboardNavigation(false)
        defer { keyboardNavigation(false); viewer.window.makeFirstResponder(pane.input) }
        guard let first = paneControls().first else { throw ChatGPTTutor.Failure(message: "The pane shows no control for the keyboard") }
        let draft = pane.input.string
        pane.input.string = ""
        viewer.window.makeFirstResponder(pane.input)
        await tab()
        // With nothing in the conversation to take the keyboard, WebKit can pass it straight back to the composer.
        let after = viewer.window.firstResponder
        let movedOn = pane.input.string.isEmpty && (after === pane.transcript.web || after === pane.input)
        viewer.window.makeFirstResponder(pane.input)
        await press(48, "\t", [.option])
        let typed = pane.input.string == "\t" && viewer.window.firstResponder === pane.input
        pane.input.string = draft
        let plain = await route(from: first)
        let passed = plain.visited.count == 3 && plain.visited[1] === pane.transcript.web && plain.visited[2] === pane.input
        // In steps, for Swift 6.1 on GitHub's runner (as below).
        let offMet: Bool = movedOn && typed && passed
        var offMessage: String = "\(state), Keyboard navigation off as on this Mac: Tab in the composer types no tab, Option-Tab types one, "
        offMessage += "and from More Tab passes over the buttons to the transcript and then the composer"
        if !offMet { offMessage += ": after Tab in the composer the focus is on " + focusName(after) + "; " + plain.steps.joined(separator: ", ") }
        try check(offMet, offMessage)
        keyboardNavigation(true)
        let controls = paneControls().filter { ($0 as? NSControl)?.isEnabled != false }
        let buttons = keyboardTargets().first(where: { $0.group == group })?.buttons ?? []
        func same(_ visited: [NSResponder], _ expected: ArraySlice<NSView>) -> Bool {
            visited.count == expected.count && zip(visited, expected).allSatisfy { $0 === $1 }
        }
        let forward = await route(from: controls[0])
        let end = controls.firstIndex { $0 === pane.transcript.web }.map { $0 + 1 } ?? controls.count
        var stopped: [String] = []
        for index in 1..<end {
            let from = await route(from: controls[index])
            if !same(from.visited, controls[index...]) { stopped.append("from \(focusName(controls[index])): " + from.steps.joined(separator: ", ")) }
        }
        let back = await route(from: controls[controls.count - 1], back: true)
        let reached = !buttons.isEmpty && buttons.allSatisfy { button in forward.visited.contains { $0 === button } }
        let inOrder = same(forward.visited, controls[...]), retraced = same(back.visited, ArraySlice(controls.reversed()))
        // In steps: as one expression, Swift 6.1 (Xcode 16.4, as on GitHub's runner) cannot type-check it in reasonable time.
        let met: Bool = reached && inOrder && stopped.isEmpty && retraced
        let others: Int = end - 1
        var message: String = "\(state), Keyboard navigation on: Tab from More meets the pane's \(controls.count) controls in visual order, "
        message += "every one of the \(buttons.count) buttons of the \(group) among them (Tab out of the composer too); "
        message += "from each of the \(others) other controls before the choices Tab meets every one that follows; Shift-Tab retraces the route"
        if !met {
            message += ": Tab " + forward.steps.joined(separator: ", ") + "; Shift-Tab " + back.steps.joined(separator: ", ")
            if !stopped.isEmpty { message += "; " + stopped.joined(separator: "; ") }
        }
        try check(met, message)
    }

    /// The keyboard alone, from a card to its method, with Keyboard navigation on: Tab from the transcript to the
    /// study-design question's first answer and Space; the paired card is read with the focus on its first choice (as the mouse path
    /// in designAndStaleClicks); Space on the suggested first branch; the offer comes with the focus on Continue; Tab past Cancel to
    /// Change sample choice and Shift-Tab back to Continue (Change sample choice follows Continue and Cancel, on its own row); Tab to it
    /// again and Space: the card comes back with the focus on its first choice; Space on the branch again, and Space on
    /// Continue: the method opens for the selection with the report its offer names, as the preflight's mouse path checks.
    func keyboardOnlyPath(_ cards: Document) async throws {
        keyboardNavigation(true)
        defer { keyboardNavigation(false) }
        func focused(_ choice: String) -> Bool {
            (viewer.window.firstResponder as? WorksheetAIChoiceButton).map { $0.choice == choice && $0.token == pane.guidanceToken && !$0.isHiddenOrHasHiddenAncestor } ?? false
        }
        try await select(cards, "selectCells({x:24,y:0,width:2,height:8})", "Selection: Cards!Y1:Z8")
        pane.input.string = "DESIGN_A"
        pane.send()
        _ = try await waitCard("choose", [chooseLine], "The study-design question did not appear for the keyboard alone")
        viewer.window.makeFirstResponder(pane.transcript.web)
        var presses: [String] = []
        while !focused("paired"), presses.count < 12 {
            await tab()
            presses.append("Tab → " + focusName(viewer.window.firstResponder))
        }
        try check(focused("paired"), "with the keyboard alone, from the transcript " + presses.joined(separator: ", ") + " reaches the study-design question's first answer")
        await space()
        _ = try await waitCard("paired-interval", ["Local check found 4 complete pairs."], "Space on Same people or units did not read the paired card")
        try check(focusOnFirstChoice(), "Space on Same people or units reads the paired card with the focus on its first choice")
        // The first choice is the card's plot (Windows 5.3.43): Space shows it and again hides it with the focus kept, and Tab
        // moves on to the suggested branch.
        let onPlot = focused("plot")
        await space()
        try await wait("Space on Plot paired differences drew no plot") { pane.distribution?.card.plot != nil }
        await settle { focused("plot") }
        let keptOpen: Bool = focused("plot") && (viewer.window.firstResponder as? NSButton)?.title == "Hide paired differences"
        await space()
        try await wait("Space on Hide paired differences kept the plot") { pane.distribution?.card.plot == nil }
        await settle { focused("plot") }
        let keptClosed: Bool = focused("plot") && (viewer.window.firstResponder as? NSButton)?.title == "Plot paired differences"
        try check(onPlot && keptOpen && keptClosed,
                  "Space on Plot paired differences shows the plot and Space again hides it, with the keyboard focus kept on the button")
        await tab()
        let onBranch = focused("normal")
        await space()
        let offer = try await offered("Paired Student t test")
        let proceed: NSButton? = control("worksheet-ai-continue", in: pane.view), sample: NSButton? = control("worksheet-ai-change-sample", in: pane.view)
        try check(onBranch && proceed != nil && viewer.window.firstResponder === proceed && offer.contains("Selection: Y1:Z8"),
                  "the first small-sample choice is the suggested branch, and Space on it offers the paired t test with the focus on Continue")
        await tab(); await tab()
        let onSample = sample != nil && viewer.window.firstResponder === sample
        await tab(back: true); await tab(back: true)
        try check(onSample && viewer.window.firstResponder === proceed, "Tab reaches Change sample choice past Cancel, and Shift-Tab goes back to Continue")
        await tab(); await tab()
        await space()
        _ = try await waitCard("paired-interval", ["Local check found 4 complete pairs."], "Space on Change sample choice did not return to the card")
        try check(pane.offer == nil && focusOnFirstChoice(), "Space on Change sample choice returns to the card with the focus on its first choice")
        await tab()
        await space()
        _ = try await offered("Paired Student t test")
        let destination = viewer.currentReportDestination, before = viewer.documents.count
        let named = destination?.title ?? "New report"
        try check(viewer.window.firstResponder === proceed && pane.offer?.reportTitle == named,
                  "Space on the branch again offers the method with the focus on Continue and \(named) as its report")
        await space()
        try await wait("Space on Continue did not open the paired t test") { viewer.documents.count == before + 1 && viewer.active?.kind == "operation" }
        let run = viewer.active!
        try await wait("The paired t test opened with the keyboard did not show its report destination") {
            let shown = (try? await run.web.evaluateJavaScript("document.querySelector('main header p')?.textContent ?? ''")) as? String
            return run.operationSourceSnapshot != nil && shown == "Report destination: " + named
        }
        let routed = run.operationName == "TPaired" && run.operationSourceID == cards.id
            && run.operationReportDestination == (destination.map { .existing(id: $0.id, title: $0.title) } ?? .new)
            && run.operationSourceSnapshot?["selection"] as? [Int] == [24, 25] && pane.offer == nil && pane.distribution == nil
        try check(routed, "Space on Continue opens the paired t test for Y1:Z8's two columns with \(named) as its destination, as the mouse path does, and retires the card"
                  + (routed ? "" : " (operation \(run.operationName ?? "none"), destination \(String(describing: run.operationReportDestination)), selection "
                     + String(describing: run.operationSourceSnapshot?["selection"]) + ")"))
        // Windows' dialog takes the keyboard once Continue has retired its confirmation (ScriptAIPane.WorksheetAnalysis.cs:393-397).
        try check(viewer.window.firstResponder === run.web, "the paired t test opened with Space on Continue has the keyboard focus, as Windows' dialog takes it, "
                  + "not the pane's next control: " + focusName(viewer.window.firstResponder))
        viewer.remove(run)
        viewer.tabs.selectTabViewItem(cards.item)
        try await wait("AI Assist did not return to the card workbook after the keyboard's method") { viewer.active === cards && pane.workbookID == cards.id }
    }

    /// Focus the user puts elsewhere while a card is read, or while the card comes back after Change sample choice, is left there
    /// (Keyboard navigation on): the pane passes on only the focus a card or the offer had, or that AppKit moved on as the offer went.
    func focusMovedElsewhere(_ cards: Document) async throws {
        keyboardNavigation(true)
        defer { keyboardNavigation(false); viewer.window.makeFirstResponder(pane.input) }
        pane.input.string = "DESIGN_A"
        pane.send()
        _ = try await waitCard("choose", [chooseLine], "The study-design question did not appear for the focus moved elsewhere")
        guard let answer: WorksheetAIChoiceButton = control("worksheet-ai-card-paired", in: pane.view), viewer.window.makeFirstResponder(answer) else {
            throw ChatGPTTutor.Failure(message: "Same people or units did not take the keyboard focus")
        }
        spaceThenFocus(pane.input)
        _ = try await waitCard("paired-interval", ["Local check found 4 complete pairs."], "Space on Same people or units did not read the paired card")
        try check(viewer.window.firstResponder === pane.input,
                  "Space on Same people or units with the focus then put in the composer before the card is read: the focus stays in the composer")
        try click("normal")
        _ = try await offered("Paired Student t test")
        guard let sample: NSButton = control("worksheet-ai-change-sample", in: pane.view), viewer.window.makeFirstResponder(sample) else {
            throw ChatGPTTutor.Failure(message: "Change sample choice did not take the keyboard focus")
        }
        spaceThenFocus(cards.web)
        _ = try await waitCard("paired-interval", ["Local check found 4 complete pairs."], "Space on Change sample choice did not return to the card")
        try check(pane.offer == nil && viewer.window.firstResponder === cards.web,
                  "Space on Change sample choice with the focus then put on the worksheet before the card comes back: the focus stays on the worksheet")
    }
}

extension WorksheetAIHarness {
    /// An accessibility element's role, its label, title and value, its children and its parent, for the views, elements and
    /// windows AppKit gives the pane's tree.
    func accessibility(_ element: Any) -> (role: String, words: [String], children: [Any], parent: Any?) {
        func words(_ label: String?, _ title: String?, _ value: Any?) -> [String] {
            var words: [String] = []
            if let label, !label.isEmpty { words.append("label " + label.debugDescription) }
            if let title, !title.isEmpty { words.append("title " + title.debugDescription) }
            if let value = value as? String, !value.isEmpty { words.append("value " + value.debugDescription) }
            if let value = value as? NSAttributedString, value.length > 0 { words.append("value " + value.string.debugDescription) }
            return words
        }
        if let view = element as? NSView {
            return (view.accessibilityRole()?.rawValue ?? "?", words(view.accessibilityLabel(), view.accessibilityTitle(), view.accessibilityValue()),
                    view.accessibilityChildren() ?? [], view.accessibilityParent())
        }
        if let item = element as? NSAccessibilityElement {
            return (item.accessibilityRole()?.rawValue ?? "?", words(item.accessibilityLabel(), item.accessibilityTitle(), item.accessibilityValue()),
                    item.accessibilityChildren() ?? [], item.accessibilityParent())
        }
        if let cell = element as? NSCell {
            return (cell.accessibilityRole()?.rawValue ?? "?", words(cell.accessibilityLabel(), cell.accessibilityTitle(), cell.accessibilityValue()),
                    cell.accessibilityChildren() ?? [], cell.accessibilityParent())
        }
        if let window = element as? NSWindow {
            return (window.accessibilityRole()?.rawValue ?? "?", words(window.accessibilityLabel(), window.accessibilityTitle(), nil), [], nil)
        }
        return (String(describing: type(of: element)), [], [], nil)
    }

    /// What the pane shows to accessibility from `element` down: each element's role and its label, title or value.
    func accessibilityTree(_ element: Any, depth: Int = 0) -> [String] {
        let shown = accessibility(element)
        var lines = [String(repeating: "  ", count: depth) + shown.role + (shown.words.isEmpty ? "" : " " + shown.words.joined(separator: ", "))]
        if depth < 4 { for child in shown.children { lines += accessibilityTree(child, depth: depth + 1) } }
        return lines
    }

    /// The pane's shown buttons and text fields at the size it has: what cannot be seen whole once scrolled into view, overlaps
    /// another, lies outside the pane, does not show its whole title or text, or scrolls sideways. Empty when the layout holds. On
    /// this macOS a view does not clip to its own bounds, so visibleRect is the part of the pane's visible area the view could draw
    /// in: a control is seen whole when its layout area lies within it.
    func layoutProblems() async -> [String] {
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        let width = pane.view.bounds.width
        // AppKit can extend button frames beyond their layout area for the bezel. Check the area Auto Layout
        // places, in pane content coordinates for overlap and in view coordinates for clipping.
        let content: NSView = ((control("worksheet-ai-body", in: pane.view) as NSScrollView?))?.documentView ?? pane.view
        var problems: [String] = [], frames: [(String, NSView, NSRect)] = []
        @discardableResult
        func seen(_ part: NSView, _ name: String) -> NSRect {
            let layoutBounds: NSRect
            if part is NSButton, let parent = part.superview {
                layoutBounds = part.convert(part.alignmentRect(forFrame: part.frame), from: parent)
            } else {
                layoutBounds = part.bounds
            }
            let region = part.isDescendant(of: content) ? content : pane.view
            frames.append((name, part, region.convert(layoutBounds, from: part)))
            part.scrollToVisible(layoutBounds)
            let visible = part.visibleRect.intersection(layoutBounds)
            let frame = pane.view.convert(layoutBounds, from: part)
            if layoutBounds.isEmpty || visible != layoutBounds {
                problems.append(name + " cannot be seen whole: \(visible) of \(layoutBounds)")
            }
            if frame.minX < -0.5 || frame.maxX > width + 0.5 { problems.append(name + " lies outside the pane: \(frame) in \(width)") }
            return layoutBounds
        }
        for button in views(NSButton.self, in: pane.view) where !button.isHiddenOrHasHiddenAncestor && button.window != nil {
            let name = "[" + button.title + "]"
            let layout = seen(button, name)
            if let choice = button as? WorksheetAIWrappingButton, choice.wrapsTitle {
                // The wrapped cell size includes bezel insets. Compare it with the full control bounds.
                let controlSize = button.bounds.size
                let needed = choice.cell?.cellSize(forBounds: NSRect(x: 0, y: 0, width: controlSize.width, height: 10_000)).height ?? .infinity
                if needed > controlSize.height + 0.5 { problems.append(name + " shows \(controlSize.height) of its wrapped title's \(needed)") }
            } else {
                let natural = button.intrinsicContentSize
                if natural.width > layout.width + 0.5 || natural.height > layout.height + 0.5 {
                    problems.append(name + " is \(layout.size) for its title's \(natural)")
                }
            }
        }
        for field in paneTexts(in: pane.view) where !field.isHiddenOrHasHiddenAncestor && field.window != nil && !field.stringValue.isEmpty {
            let name = field.stringValue.prefix(40).debugDescription
            seen(field, name)
            if field.cell?.wraps == true {
                let needed = field.cell?.cellSize(forBounds: NSRect(x: 0, y: 0, width: field.bounds.width, height: 10_000)).height ?? .infinity
                if needed > field.bounds.height + 0.5 { problems.append(name + " shows \(field.bounds.height) of its text's \(needed)") }
            } else if field !== pane.replyActivity.label, field.intrinsicContentSize.width > field.bounds.width + 0.5 {
                let compactContext = ["worksheet-ai-workbook", "worksheet-ai-selection"].contains(field.identifier?.rawValue ?? "")
                if !compactContext || field.toolTip != field.stringValue {
                    problems.append(name + " is \(field.bounds.width) wide for its text's \(field.intrinsicContentSize.width)")
                }
            }
        }
        for (index, (name, part, frame)) in frames.enumerated() {
            // Controls in the scrolling body can only overlap one another. The reply footer is outside that clip.
            for (other, second, rect) in frames[(index + 1)...]
                where part.isDescendant(of: content) == second.isDescendant(of: content)
                && !part.isDescendant(of: second) && !second.isDescendant(of: part)
                && frame.insetBy(dx: 0.5, dy: 0.5).intersects(rect.insetBy(dx: 0.5, dy: 0.5)) {
                problems.append(name + " overlaps " + other + ": \(frame) and \(rect)")
            }
        }
        // The card, the clarifying question, the general choices and the offer fill the pane's width from its leading margin, as
        // Windows' cards fill its conversation.
        if let stack = content.subviews.first(where: { $0 is NSStackView }) {
            let proceed: NSButton? = control("worksheet-ai-continue", in: pane.view)
            let parts: [(String, NSView?)] = [("the card", control("worksheet-ai-distribution", in: pane.view)),
                                              ("the clarifying question", control("worksheet-ai-clarification", in: pane.view)),
                                              ("the general choices", pane.helpChoose.superview),
                                              ("the offer", proceed?.superview?.superview)]
            for (name, part) in parts {
                guard let part, !part.isHiddenOrHasHiddenAncestor, part.window != nil else { continue }
                let frame = content.convert(part.bounds, from: part)
                if abs(frame.minX - stack.frame.minX) > 0.5 || abs(frame.width - stack.frame.width) > 0.5 {
                    problems.append(name + " does not fill the pane's width from its leading margin: \(frame) in \(stack.frame)")
                }
            }
        }
        let sideways = (try? await pane.transcript.web.evaluateJavaScript("document.scrollingElement.scrollWidth - document.scrollingElement.clientWidth")) as? Int ?? 0
        if sideways > 0 { problems.append("the transcript scrolls sideways by \(sideways)") }
        if let scroller = (control("worksheet-ai-body", in: pane.view) as NSScrollView?), let document = scroller.documentView {
            if document.frame.width > scroller.contentView.bounds.width + 0.5 || scroller.hasHorizontalScroller {
                problems.append("the pane scrolls sideways: its content is \(document.frame.width) wide in \(scroller.contentView.bounds.width)")
            }
            scroller.contentView.scroll(to: .zero)
            scroller.reflectScrolledClipView(scroller.contentView)
        }
        return problems
    }

    /// Pictures of the pane as it is drawn now, taken from its own views (cacheDisplay; no screen capture): the pane with the card,
    /// the clarifying question, the choices or the offer scrolled into view, and, when the pane scrolls, its whole content. Their paths.
    func snapshot(_ name: String) -> [String] {
        let folder = root.appendingPathComponent(".build/worksheet-ai-narrow", isDirectory: true)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        let parts: [NSView?] = [control("worksheet-ai-distribution", in: pane.view), control("worksheet-ai-clarification", in: pane.view),
                                (control("worksheet-ai-continue", in: pane.view) as NSButton?)?.superview?.superview, pane.guidance]
        if let shown = parts.compactMap({ $0 }).first(where: { !$0.isHiddenOrHasHiddenAncestor }) { shown.scrollToVisible(shown.bounds) }
        var paths: [String] = []
        func picture(_ view: NSView, _ file: String) {
            guard let image = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { return }
            view.cacheDisplay(in: view.bounds, to: image)
            let url = folder.appendingPathComponent(file + ".png")
            if let data = image.representation(using: .png, properties: [:]), (try? data.write(to: url)) != nil { paths.append(url.path) }
        }
        picture(pane.view, name)
        if let scroller = (control("worksheet-ai-body", in: pane.view) as NSScrollView?), let document = scroller.documentView,
           document.frame.height > scroller.contentView.bounds.height + 0.5 {
            picture(document, name + "-whole")
        }
        ((control("worksheet-ai-body", in: pane.view) as NSScrollView?)).map { $0.contentView.scroll(to: .zero); $0.reflectScrolledClipView($0.contentView) }
        return paths
    }
}

extension WorksheetAIHarness {
    /// The sizes the narrow checks use: the suite's own (the pane 460 points wide), the narrowest pane the divider allows in that
    /// window (its delegate, HelpPane, stops it 340 points from the right edge, where a drag ends), and the window at its minimum
    /// size, the pane as the window leaves it.
    func applySize(_ size: String, dock: CGFloat) {
        let window: NSWindow = viewer.window, split = viewer.workspaceSplit
        func layout() { window.contentView?.layoutSubtreeIfNeeded(); split.layoutSubtreeIfNeeded() }
        func narrowest() {
            let limit = split.delegate?.splitView?(split, constrainMaxCoordinate: split.bounds.width, ofSubviewAt: 0) ?? split.bounds.width - 340
            split.setPosition(limit, ofDividerAt: 0)
        }
        window.setContentSize(NSSize(width: 1350, height: 850)); layout()
        split.setPosition(split.bounds.width - dock - split.dividerThickness, ofDividerAt: 0); layout()
        switch size {
        case "narrowest": narrowest()
        case "minimum":
            let frame = window.frame
            window.setFrame(NSRect(x: frame.minX, y: frame.maxY - window.minSize.height, width: window.minSize.width, height: window.minSize.height), display: true)
        default: break
        }
        layout()
    }

    /// What `element` and every element under it give accessibility: the role, and the title, label and text of each.
    func accessibilityElements(_ element: Any, depth: Int = 0) -> [(role: String, title: String, text: String)] {
        let shown = accessibility(element)
        func text(_ value: Any?) -> String { (value as? String) ?? (value as? NSAttributedString)?.string ?? "" }
        var title = "", label = "", value = ""
        if let view = element as? NSView { title = view.accessibilityTitle() ?? ""; label = view.accessibilityLabel() ?? ""; value = text(view.accessibilityValue()) }
        else if let cell = element as? NSCell { title = cell.accessibilityTitle() ?? ""; label = cell.accessibilityLabel() ?? ""; value = text(cell.accessibilityValue()) }
        var found = [(role: shown.role, title: title.isEmpty ? label : title, text: value)]
        if depth < 6 { for child in shown.children { found += accessibilityElements(child, depth: depth + 1) } }
        return found
    }

    /// What a state gives accessibility, as Windows' page gives it: the choices are a group with Windows' aria label for what they
    /// show (Learning/conversation.mjs:122-127), and so is the offer ('Proposed worksheet method'); each of their buttons is a button
    /// titled with the text the suite holds to Windows'; and every paragraph of the card, the question and the offer is static text
    /// with its whole text.
    func checkAccessibility(_ state: String, group label: String) throws {
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        var problems: [String] = []
        let proceed: NSButton? = control("worksheet-ai-continue", in: pane.view)
        let offer = proceed.flatMap { $0.isHiddenOrHasHiddenAncestor ? nil : $0.superview?.superview }
        let box: NSView = offer ?? pane.guidance
        if box.accessibilityRole() != .group || box.accessibilityLabel() != label {
            problems.append("its group is \(box.accessibilityRole()?.rawValue ?? "none") labelled \((box.accessibilityLabel() ?? "nothing").debugDescription)")
        }
        let elements = accessibilityElements(box).dropFirst()
        for button in views(NSButton.self, in: box) where !button.isHiddenOrHasHiddenAncestor {
            if !elements.contains(where: { $0.role == NSAccessibility.Role.button.rawValue && $0.title == button.title }) {
                problems.append("no button titled \(button.title.debugDescription)")
            }
        }
        for field in paneTexts(in: box) where !field.isHiddenOrHasHiddenAncestor && !field.stringValue.isEmpty {
            if !elements.contains(where: { $0.role == NSAccessibility.Role.staticText.rawValue && $0.text == field.stringValue }) {
                problems.append("no static text reading \(field.stringValue.prefix(60).debugDescription)")
            }
        }
        if let proceed, offer != nil, (proceed.accessibilityParent() as? NSView) !== offer { problems.append("Continue is outside the offer's group") }
        try check(problems.isEmpty, "\(state): the pane gives accessibility a group labelled \(label.debugDescription), as Windows' page does, with each of its "
                  + "buttons by its title and each of its paragraphs as text" + (problems.isEmpty ? "" : ": " + problems.joined(separator: "; ")))
    }

    /// Each card state in the narrowest pane the divider allows and at the window's minimum size (where the pane keeps that width, the
    /// split would otherwise share it out to 287.5 points): no button cut off, overlapping or outside the pane once scrolled into view,
    /// every title and text whole, nothing scrolling sideways (layoutProblems); pictures of each, and at the suite's size, in
    /// .build/worksheet-ai-narrow; and what each state gives accessibility (checkAccessibility).
    func narrowCards(_ cards: Document) async throws {
        let window: NSWindow = viewer.window, split = viewer.workspaceSplit, dock = pane.view.frame.width
        let narrowest = 340 - split.dividerThickness
        var pictures: [String] = [], states: [String] = []
        func measure(_ state: String, _ name: String, _ label: String) async throws {
            var failures: [String] = [], widths: [String] = []
            for size in ["normal", "narrowest", "minimum"] {
                applySize(size, dock: dock)
                let problems = await layoutProblems()
                pictures += snapshot(state + "-" + size)
                widths.append(size + " \(pane.view.frame.width)")
                if size != "normal", abs(pane.view.frame.width - narrowest) > 0.5 { failures.append(size + ": the pane is \(pane.view.frame.width) wide") }
                if size == "minimum", window.frame.size != window.minSize { failures.append("the window is \(window.frame.size), not its minimum \(window.minSize)") }
                if !problems.isEmpty { failures.append(size + " (pane \(pane.view.frame.size)): " + problems.joined(separator: "; ")) }
            }
            applySize("normal", dock: dock)
            try check(failures.isEmpty, "\(name): in the narrowest pane the divider allows (\(narrowest) points), and at the window's minimum size, where the pane keeps "
                      + "that width, no button is cut off, overlaps another or lies outside the pane once scrolled into view, every title and text shows whole, the "
                      + "card fills the pane's width from its leading margin and nothing scrolls sideways" + (failures.isEmpty ? "" : ": " + failures.joined(separator: " | ")))
            try checkAccessibility(name, group: label)
            states.append(state)
        }
        try await select(cards, "selectCells({x:0,y:0,width:1,height:1})", "Current cell: Cards!A1")
        pane.input.string = "DESIGN_A"
        pane.send()
        _ = try await waitCard("choose", [chooseLine], "The study-design question did not appear for the narrow checks")
        try await measure("choose", "the study-design question", "Study design")
        try click("paired")
        _ = try await waitCard("paired-interval", ["How many complete pairs are there?", "Check selected pairs"], "The unread paired card did not appear")
        try await measure("paired-unread", "the paired card unread", "Paired interval measurements")
        try await select(cards, "selectCells({x:24,y:0,width:2,height:8})", "Selection: Cards!Y1:Z8")
        _ = try await waitCard("paired-interval", ["Local check found 4 complete pairs.", "Suggested branch"], "The read paired card did not appear")
        try await measure("paired-read", "the paired card read, with its recommendation", "Paired interval measurements")
        try await select(cards, "selectCells({x:6,y:0,width:2,height:103})", "Selection: Cards!G1:H103")
        _ = try await waitCard("paired-interval", ["Local check found 101 complete pairs"], "The paired card for more than 100 pairs did not appear")
        try await measure("paired-large", "the paired card for more than 100 pairs", "Paired interval measurements")
        _ = await pane.answerCard("normal", token: pane.guidanceToken)
        try await feedback("The local check found more than 100 complete pairs. Choose the large-sample route for the mean difference or the non-normal route for Wilcoxon signed ranks.",
                           "The conflict feedback did not appear for the narrow checks")
        try await measure("paired-feedback", "the paired card with its conflict feedback", "Paired interval measurements")
        try click("large")
        _ = try await offered("Paired Student t test")
        try await measure("offer", "the offer with the card's check and advice", "Proposed worksheet method")
        _ = await pane.changeSample()
        _ = try await waitCard("paired-interval", ["Local check found 101 complete pairs"], "Change sample choice did not return for the narrow checks")
        try click("back")
        _ = try await waitCard("choose", [chooseLine], "Change design did not return for the narrow checks")
        try click("independent")
        _ = try await waitCard("independent-interval", [], "Separate groups did not draw the independent card")
        try await select(cards, "selectCells({x:0,y:0,width:2,height:13})", "Selection: Cards!A1:B13")
        _ = try await waitCard("independent-interval", ["Both columns hold 12 observations.", "Yes, independent groups"],
                               "The independent card did not ask about the equal sample sizes")
        try await measure("independent-unconfirmed", "the independent card asking about pairing", "Independent interval measurements")
        try click("check")
        _ = try await waitCard("independent-interval", ["Column 1: n = 12"], "The independent card was not confirmed", absent: ["Both columns hold"])
        try await measure("independent-confirmed", "the independent card confirmed as separate samples", "Independent interval measurements")
        try click("non-normal")
        _ = try await offered("Mann-Whitney U (two-sample Wilcoxon) test")
        button("Cancel")?.performClick(nil)
        try await wait("Cancel did not bring back the general choices for the narrow checks") { pane.offer == nil && shown("worksheet-ai-help-choose") }
        try await measure("general", "the general choices", "Choose a worksheet method")
        pane.input.string = "CLARIFY_THEN_CARD_A"
        pane.send()
        try await wait("The clarifying question did not appear for the narrow checks") { !pane.isBusy && pane.clarification != nil }
        try await measure("clarification", "the clarifying question", "Analysis question")
        // The methods a reply names, four of the widest titles among them, wider than the narrowest pane: their titles wrap.
        pane.input.string = "LONG_METHODS"
        pane.send()
        let long = ["Friedman and Cochran (nonparametric two-way ANOVA) tests", "Chi-square 2-by-k test with user-defined scores for trend",
                    "Tests for signs of departure from normal distributions", "Two way hierarchical (nested) analysis of variance"]
        try await wait("The methods with long titles did not appear for the narrow checks") {
            !pane.isBusy && long.allSatisfy { title in button(title) != nil }
        }
        try await measure("methods", "the methods a reply names, with titles wider than the narrowest pane", "Choose a worksheet method")
        guard let scroller = (control("worksheet-ai-body", in: pane.view) as NSScrollView?) else {
            throw ChatGPTTutor.Failure(message: "The worksheet AI pane has no scroll view")
        }
        let previousStyle = scroller.scrollerStyle
        defer { scroller.scrollerStyle = previousStyle }
        scroller.scrollerStyle = .legacy
        applySize("minimum", dock: dock)
        let legacyProblems = await layoutProblems()
        try check(legacyProblems.isEmpty, "the minimum pane keeps the titles and controls within the legacy scrollbar's viewport"
                  + (legacyProblems.isEmpty ? "" : ": " + legacyProblems.joined(separator: "; ")))
        scroller.scrollerStyle = previousStyle
        applySize("normal", dock: dock)
        try check(states.count == 11 && pictures.count >= 33 && abs(pane.view.frame.width - dock) < 0.5 && window.frame.size != window.minSize,
                  "pictures of the pane in the \(states.count) states, at the suite's size, in the narrowest pane and at the window's minimum size, are in "
                  + ".build/worksheet-ai-narrow (\(pictures.count) files), and the window and the pane are back at the suite's size")
    }
}

extension WorksheetAIHarness {
    /// Polls for up to two seconds, for what the pane does once the drawing in hand has been laid out.
    func settle(_ condition: () -> Bool) async {
        for _ in 0..<40 {
            if condition() { return }
            try? await Task.sleep(for: .milliseconds(50))
        }
    }

    /// The labelled footer and its controls must be inside the pane and below the scrolling conversation.
    private func replyFooterFrames() -> [NSRect]? {
        viewer.window.contentView?.layoutSubtreeIfNeeded()
        guard let scroller = (control("worksheet-ai-body", in: pane.view) as NSScrollView?),
              let footer: NSStackView = control("worksheet-ai-reply-footer", in: pane.view),
              let label: NSTextField = control("worksheet-ai-reply-label", in: footer),
              let composer = pane.input.enclosingScrollView,
              footer.superview === pane.view, composer.isDescendant(of: footer), pane.sendButton.isDescendant(of: footer),
              pane.sharingButton.isDescendant(of: footer),
              pane.input.identifier?.rawValue == "worksheet-ai-reply-field",
              label.stringValue == "Your reply", pane.input.accessibilityLabel() == label.stringValue else { return nil }
        let viewport = pane.view.convert(scroller.bounds, from: scroller)
        let footerFrame = pane.view.convert(footer.bounds, from: footer)
        let below = pane.view.isFlipped ? footerFrame.minY >= viewport.maxY - 0.5 : footerFrame.maxY <= viewport.minY + 0.5
        guard below else { return nil }
        let parts: [NSView] = [label, composer, pane.sendButton, pane.sharingButton]
        var frames: [NSRect] = []
        for part in parts {
            guard part.window === viewer.window, !part.isHiddenOrHasHiddenAncestor else { return nil }
            let bounds = part is NSButton && part.superview != nil
                ? part.convert(part.alignmentRect(forFrame: part.frame), from: part.superview) : part.bounds
            let frame = pane.view.convert(bounds, from: part)
            guard !frame.isEmpty, pane.view.bounds.insetBy(dx: -0.5, dy: -0.5).contains(frame),
                  part.visibleRect.insetBy(dx: -0.5, dy: -0.5).contains(bounds) else { return nil }
            frames.append(frame)
        }
        let send = frames[2], sharing = frames[3]
        guard abs(send.midY - sharing.midY) <= 2, !send.intersects(sharing) else { return nil }
        return frames
    }

    /// A pane too short for its controls (the window at its minimum size): with the body at its top, where the conversation's
    /// controls are, a card drawn at its foot comes into view without the user scrolling, and so does the control the keyboard
    /// focus passes to, the offer's Continue at the top of the pane among them (Keyboard navigation on). Windows' conversation
    /// follows a card it adds. On Mac the reply footer stays visible while the body scrolls.
    /// Windows 5.4.11 (ScriptAIPane.cs, ScriptAIPane.WorksheetAnalysis.cs, frmSpreadsheetGear.MeasurementDiagnostics.cs; Iain,
    /// 20 December 2026: four selected columns of matched measurements were given the paired t test). The Help's two
    /// comparisons, the card and the methods for two sets of measurements are not for more than two. With four columns of
    /// measurements selected: the reference says how many columns the selection spans and lists the methods by menu, the card's
    /// tool shows no card and says only that the selection is not two columns, a method for two that a reply names is refused
    /// when the user takes it up (unless data are selected by group identifiers), a card already shown says that it compares
    /// two, and the answers to the guide's own questions go to the assistant, with StatsDirect's note, in place of the card. A
    /// card whose two columns may hold group codes, group labels or row numbers says so, and stops no choice.
    func severalColumns(_ cards: Document) async throws {
        func several(_ columns: Int, paired: Bool) -> String {
            "\(columns) columns of measurements are selected. This card compares two " + (paired ? "sets of matched measurements" : "groups")
                + ": select the two columns to compare. To compare all \(columns), type your question below."
        }
        let split = " This card compares two columns of measurements. To make a column for each group, use Split Combined Groups, under Organizing on the Data menu. Or type your question below."
        let pairedT = "Paired Student t test", friedman = "Friedman and Cochran (nonparametric two-way ANOVA) tests"
        func takeUp(_ title: String, _ what: String) throws {
            guard let method = button(title) else { throw ChatGPTTutor.Failure(message: "The reply's \(title) button is not shown for " + what) }
            method.performClick(nil)
        }
        func cancelOffer(_ what: String) async throws {
            button("Cancel")?.performClick(nil)
            try await wait("Cancel did not withdraw the offer of " + what) { pane.offer == nil && button(pairedT) != nil }
        }

        // The card's tool, and what the reference says, with the workbook shared.
        try check(pane.share.state == .on && pane.confirm.state == .on, "the card workbook is shared for the checks of several columns")
        try await select(cards, "selectCells({x:45,y:0,width:4,height:9})", "Selection: Cards!AT1:AW9")
        pane.input.string = "SEVERAL_CARD_A"
        pane.send()
        try await wait("The reply about four columns of measurements did not arrive") { !pane.isBusy && button(pairedT) != nil && button(friedman) != nil }
        let severalReply = await text(pane)
        try check(pane.distribution == nil && card() == nil && severalReply.contains("More than two sets of matched measurements."),
                  "with four columns of measurements selected the reference says that the selection spans 4 columns and lists StatsDirect's methods "
                  + "by menu with their catalogue IDs, and the card's tool shows no card and says only that the selection is not two columns")

        // A method for two that the reply names is not offered for four columns of measurements; a method for them all is.
        let methodNotice = "4 columns of measurements are selected. This method compares two: select the two columns to compare. To compare all 4, type your question below."
        try takeUp(pairedT, "four columns")
        try await wait("The paired t test was not refused for four columns of measurements: notice " + label("worksheet-ai-notice").debugDescription
                       + ", offer " + (pane.offer?.methodTitle ?? "none")) { label("worksheet-ai-notice") == methodNotice }
        await settle { false }
        try check(pane.offer == nil && button(pairedT) != nil && button(friedman) != nil,
                  "the paired t test named in a reply is not offered for four selected columns of measurements, and the notice says that it compares two")
        try takeUp(friedman, "four columns")
        try await wait("Friedman was not offered for four columns of measurements: notice " + label("worksheet-ai-notice").debugDescription) {
            pane.offer?.methodTitle == friedman
        }
        try check(label("worksheet-ai-notice").isEmpty, "a method for all four columns that the reply names is offered, and the notice is cleared")
        try await cancelOffer("Friedman")
        // With data selected by group identifiers the columns are not one for each group: the suggestion stands.
        let defaults = UserDefaults.standard, savedDefaults = defaults.dictionary(forKey: "analysisDefaults")
        defaults.set((savedDefaults ?? [:]).merging(["selectGroupsByIdentifier": true]) { _, new in new }, forKey: "analysisDefaults")
        try takeUp(pairedT, "four columns with group identifiers")
        try await wait("With data selected by group identifiers the paired t test was not offered: notice " + label("worksheet-ai-notice").debugDescription) {
            pane.offer?.methodTitle == pairedT
        }
        if let savedDefaults { defaults.set(savedDefaults, forKey: "analysisDefaults") } else { defaults.removeObject(forKey: "analysisDefaults") }
        try await cancelOffer("the paired t test with group identifiers")
        // With two of the columns selected the same suggestion is taken up.
        try await select(cards, "selectCells({x:45,y:0,width:2,height:9})", "Selection: Cards!AT1:AU9")
        try takeUp(pairedT, "two columns")
        try await wait("The paired t test was not offered for two of the columns: notice " + label("worksheet-ai-notice").debugDescription) {
            pane.offer?.methodTitle == pairedT
        }
        try check(pane.offer?.selectionLabel == "AT1:AU9", "with two of the columns selected the paired t test is offered for them")
        try await cancelOffer("the paired t test")

        // A card shown for two columns says of four that it compares two, as it is drawn and at its Check.
        pane.input.string = "INDEPENDENT_A"
        pane.send()
        _ = try await waitCard("independent-interval", ["Both columns hold 8 observations."], "The independent card for AT1:AU9 did not appear")
        try check(label("worksheet-ai-distribution-feedback").isEmpty && pane.distribution?.card.caution == nil,
                  "two columns of measurements are read without a caution")
        let quiet = dataTraffic()
        for (script, caption) in [("selectCells({x:45,y:0,width:4,height:9})", "Selection: Cards!AT1:AW9"), ("selectColumns([[45,49]])", "Selection: Cards!AT:AW")] {
            try await select(cards, script, caption)
            let unread = try await waitCard("independent-interval", [several(4, paired: false)], "The card did not say that four columns are selected (" + caption + ")",
                                            absent: ["Both columns hold", "Column 1: n ="])
            try check(unread.choices.contains("check") && label("worksheet-ai-distribution-feedback") == several(4, paired: false),
                      "the independent card says of four selected columns of measurements that it compares two groups (" + caption + ")")
            // Windows 5.4.11 (ChooseWorksheetAction): a branch of the card offers no method for two on four columns.
            for branch in ["large", "normal", "non-normal"] {
                let taken = await pane.answerCard(branch, token: pane.guidanceToken)
                let said = pane.distribution?.card.feedback
                try check(taken && pane.offer == nil && said == several(4, paired: false),
                          "the card's \(branch) branch offers no method for four columns of measurements and says that the card compares two (" + caption + ")")
            }
            try click("check")
            try await feedback(several(4, paired: false), "Check did not say that four columns are selected (" + caption + ")")
        }
        // The same rule where the cells may not be read for the card (Windows 5.4.12, Google Gemini without the workbook's
        // data): only the selection's address is used, and whole rows name no columns.
        let unreadText = "This card compares two sets of measurements. Select the two columns to compare, or type your question below."
        func rule(_ count: Int, _ span: Int?, _ mayCheck: Bool) -> String? {
            WorksheetAIDistribution.severalColumnsFeedback(count: count, span: span, paired: true, mayCheck: mayCheck)
        }
        let unreadWide = rule(0, 3, false) == unreadText && rule(9, nil, false) == unreadText
        let unreadTwo = rule(9, 2, false) == nil && rule(0, 1, false) == nil
        let readRule = rule(3, 3, true) == several(3, paired: true) && rule(2, 5, true) == nil && rule(2, nil, true) == nil
        try check(unreadWide && unreadTwo && readRule,
                  "a branch is refused for three or more columns of measurements where the cells are read, and by the selection's address alone where they may not be")
        // Three columns of which only two hold measurements are refused as any selection that is not two columns.
        try await select(cards, "selectCells({x:48,y:0,width:3,height:9})", "Selection: Cards!AW1:AY9")
        _ = try await waitCard("independent-interval", [], "The card was not drawn again for AW1:AY9", absent: ["columns of measurements are selected"])
        try click("check")
        try await feedback("Select the two visible sample columns, over the same rows.", "Check did not refuse three columns of which two hold measurements")

        // A column of group codes beside measurements: the card reads both, says what stands out, and stops no choice.
        let codes = "Column 1 holds only the values 1 and 2, so it may hold group codes and not measurements." + split
        try await select(cards, "selectCells({x:50,y:0,width:2,height:9})", "Selection: Cards!AY1:AZ9")
        _ = try await waitCard("independent-interval", [codes, "Both columns hold 8 observations."], "The card did not caution about the column of group codes")
        try click("check")
        let coded = try await waitCard("independent-interval", ["Column 1: n = 8", codes], "The confirmed card did not keep the caution about group codes", absent: ["Both columns hold"])
        try check(coded.choices.contains("normal") && coded.choices.contains("non-normal") && label("worksheet-ai-distribution-feedback") == codes,
                  "a column of two repeated whole numbers beside measurements is cautioned about as group codes, with Split Combined Groups, and the card keeps its choices")
        // A column of group labels: the analysis refuses its first cell, and the card names the column.
        let labels = "Column 1 holds no numbers, so it may hold group labels and not measurements." + split
        try await select(cards, "selectCells({x:53,y:0,width:2,height:9})", "Selection: Cards!BB1:BC9")
        _ = try await waitCard("independent-interval", [labels], "The card did not caution about the column of group labels", absent: ["Column 1: n ="])
        try click("check")
        try await feedback("Cell BB2: ‘a’ is not numeric. Correct it or use * for a missing value.", "Check did not name the first label")
        // The whole numbers in order beside measurements: row numbers or identifiers.
        let numbered = "Column 1 holds the whole numbers 2 to 102 in order, so it may hold row numbers or identifiers and not measurements."
            + " This card compares two columns of measurements: select the two columns to compare."
        try await select(cards, "selectCells({x:27,y:0,width:2,height:103})", "Selection: Cards!AB1:AC103")
        _ = try await waitCard("independent-interval", [numbered], "The card did not caution about the whole numbers in order")
        try check(dataTraffic() == quiet, "the counts of columns and the cautions are worked out on this Mac: nothing was sent for them")

        // The guide's own questions, with the workbook not shared: the answers for four columns of measurements go to the
        // assistant in place of the card, with StatsDirect's note that the selection is not two columns and nothing else of it.
        try newConversation()
        try check(pane.share.state == .off && pane.distribution == nil, "a new conversation starts without the card and with the workbook not shared")
        try await select(cards, "selectCells({x:45,y:0,width:4,height:9})", "Selection: Cards!AT1:AW9")
        let beforeGuide = dataTraffic()
        pane.helpChoose.performClick(nil)
        try await wait("Help me choose a method did not ask what sort of investigation this is") {
            !pane.isBusy && pane.clarification?.card.dimension == "goal" && pane.guidanceFingerprint != nil
        }
        let goalSent = await pane.answerClarification("within", token: pane.guidanceToken)
        try await wait("The measurement scale was not asked for on this Mac") { pane.clarification?.card.dimension == "scale" && pane.guidanceFingerprint != nil }
        try check(goalSent && dataTraffic() == beforeGuide, "the investigation and the question about the measurement scale stay on this Mac")
        let scaleSent = await pane.answerClarification("interval", token: pane.guidanceToken)
        try check(scaleSent, "the measurement scale answered for four columns of measurements is taken")
        try await wait("The answers for four columns of measurements did not reach the assistant with StatsDirect's note") {
            guard !pane.isBusy, button(friedman) != nil else { return false }
            return (await text(pane)).contains("SELECTION_NOTE_SEEN")
        }
        try check(pane.distribution == nil && card() == nil && pane.clarification == nil,
                  "with four columns of measurements selected the paired comparison's answers go to the assistant in place of the card for two, "
                  + "with StatsDirect's note that the selection is not two columns and, unshared, nothing else about it")

        // Windows 5.4.11 (fe86f678): a card that waits for an answer stays when the user changes what is shared, and an answer
        // that needs the assistant goes only once sharing is confirmed. Before, the card went and the conversation still
        // asked for an answer. A report of its own takes the result of the analysis run below, so that the results counted by
        // the checks that follow stay as they are.
        let ownReport = viewer.makeReport()
        viewer.tabs.selectTabViewItem(cards.item)
        try await wait("AI Assist did not return to the card workbook from the new report") { viewer.active === cards && pane.workbookID == cards.id && !pane.isBusy }
        try newConversation()
        try await select(cards, "selectCells({x:45,y:0,width:4,height:9})", "Selection: Cards!AT1:AW9")
        pane.helpChoose.performClick(nil)
        try await wait("Help me choose a method did not ask what sort of investigation this is before the sharing changes") {
            !pane.isBusy && pane.clarification?.card.dimension == "goal" && pane.guidanceFingerprint != nil
        }
        func waiting(_ dimension: String) -> Bool { pane.clarification?.card.dimension == dimension && pane.clarification?.card.reportID == nil }
        openSharingOptions()
        pane.share.performClick(nil)
        try check(pane.share.state == .on && pane.confirm.state == .off && waiting("goal"),
                  "the guide's card stays when Share open workbook data is ticked, and sharing waits for its confirmation")
        let goalTaken = await pane.answerClarification("within", token: pane.guidanceToken)
        try await wait("The measurement scale was not asked for while sharing waited for its confirmation") { waiting("scale") && pane.guidanceFingerprint != nil }
        let heldTraffic = dataTraffic()
        let heldAnswer = await pane.answerClarification("interval", token: pane.guidanceToken)
        await settle { false }
        let heldNotice: Bool = label("worksheet-ai-notice") == WorksheetAIPane.confirmSharingFirst
        try check(goalTaken && !heldAnswer && heldNotice && waiting("scale") && !pane.isBusy && dataTraffic() == heldTraffic,
                  "before sharing is confirmed an answer that needs the assistant asks for the confirmation, nothing goes to the assistant, and the card stays to be answered again"
                  + " (taken \(heldAnswer), notice \(label("worksheet-ai-notice").debugDescription), card \(pane.clarification?.card.dimension ?? "none"))")
        openSharingOptions()
        pane.share.performClick(nil)
        try check(pane.share.state == .off && waiting("scale") && label("worksheet-ai-notice").isEmpty,
                  "switching sharing off again keeps the card and takes the reminder to confirm away")
        openSharingOptions()
        pane.share.performClick(nil)
        try check(pane.share.state == .on && pane.confirm.state == .off && waiting("scale") && label("worksheet-ai-notice").isEmpty,
                  "the card stays when sharing is ticked a second time")
        openSharingOptions()
        pane.confirm.performClick(nil)
        try check(pane.confirm.state == .on && waiting("scale"), "the card stays when sharing is confirmed")
        try Data().write(to: storage.appendingPathComponent("shared-scale-answer"))
        var sharedAnswer = false
        try await wait("Once sharing was confirmed the answer on the card that stayed did not reach the assistant: notice " + label("worksheet-ai-notice").debugDescription) {
            if !sharedAnswer, !pane.isBusy, waiting("scale") { sharedAnswer = await pane.answerClarification("interval", token: pane.guidanceToken) }
            guard sharedAnswer, !pane.isBusy, button(friedman) != nil else { return false }
            return (await text(pane)).contains("SHARED_SCALE_SEEN")
        }
        try check(pane.clarification == nil && pane.distribution == nil && !FileManager.default.fileExists(atPath: storage.appendingPathComponent("shared-scale-answer").path),
                  "once sharing is confirmed, the answer on the card that stayed goes to the assistant, which is then told that the shared selection spans 4 columns")
        // A proposed method stays too.
        try takeUp(friedman, "the shared four columns")
        try await wait("Friedman was not offered for the shared four columns: notice " + label("worksheet-ai-notice").debugDescription) {
            pane.offer?.methodTitle == friedman && pane.offer?.reportTitle == ownReport.title
        }
        openSharingOptions()
        pane.confirm.performClick(nil)
        try check(pane.confirm.state == .off && pane.offer?.methodTitle == friedman, "a proposed method stays when the confirmation of sharing is withdrawn")
        openSharingOptions()
        pane.share.performClick(nil)
        try check(pane.share.state == .off && pane.confirm.state == .off && pane.offer?.methodTitle == friedman, "a proposed method stays when sharing is switched off")
        openSharingOptions()
        pane.share.performClick(nil)
        pane.confirm.performClick(nil)
        try check(pane.share.state == .on && pane.confirm.state == .on && pane.offer?.methodTitle == friedman, "and when the workbook is shared and confirmed again")

        // Windows 5.4.11 (fd651ae2): an analysis that offers further analyses (multiple comparisons after Friedman or an
        // analysis of variance) is reported to the conversation when it has run, with the offer to interpret its results for
        // a shared workbook. On the Mac the further analyses are opened from the finished form, and the conversation is told
        // where the result is placed.
        let quietRun = dataTraffic(), documentsBefore = viewer.documents.count
        (control("worksheet-ai-continue", in: pane.view) as NSButton?)?.performClick(nil)
        try await wait("Continue did not open the Friedman form") { viewer.documents.count == documentsBefore + 1 && viewer.active?.kind == "operation" }
        let friedmanRun = viewer.active!
        try await wait("The conversation did not say that the Friedman setup is open") { (await text(pane)).contains(WorksheetAIPane.analysisOpenedReply(friedman)) }
        var seenForm = ""
        do {
            try await wait("") {
                if friedmanRun.completedJobID != nil { return true }
                let pressed = (try? await friedmanRun.web.evaluateJavaScript("""
                    (() => {
                        const run = document.querySelector('main[data-operation-state=input] form button[type=submit]:not(:disabled)');
                        if (run) run.click();
                        return (run ? 'pressed · ' : 'waiting · ') + document.body.innerText.slice(0, 400);
                    })()
                    """)) as? String ?? ""
                seenForm = pressed
                if pressed.hasPrefix("pressed") { try? await Task.sleep(for: .milliseconds(300)) }
                return false
            }
        } catch {
            throw ChatGPTTutor.Failure(message: "The Friedman analysis did not run from its form. Seen: " + seenForm.debugDescription)
        }
        let friedmanRan = WorksheetAIPane.analysisRanReply(friedman, offerFollows: true)
        let interpretFriedman = "May I read the report “\(ownReport.title)” and interpret the results?"
        try await wait("The conversation did not say that the Friedman analysis had run, with the offer to interpret it: card "
                       + String(describing: pane.clarification?.card.question)) {
            let shown = await text(pane)
            return shown.contains(friedmanRan) && !shown.contains("Ask here if you would like help with them.") && !shown.contains("setup is open in its own tab")
                && pane.clarification?.card.reportID == ownReport.id
        }
        let friedmanEntries: Bool = ownReport.reportEntries?.count == 1 && ownReport.reportEntries?.first?.operation == "Friedman"
        try check(pane.clarification?.card.question == interpretFriedman && friedmanEntries && viewer.active === ownReport && dataTraffic() == quietRun,
                  "once Friedman, which offers further analyses, has run for the shared workbook, the conversation says its results are in the report "
                  + "and StatsDirect asks whether it may read \(ownReport.title) and interpret them; nothing is sent")
        (control("worksheet-ai-choice-no", in: pane.view) as NSButton?)?.performClick(nil)
        try await wait("No to the offer to interpret Friedman was not answered on this Mac") {
            let shown = await text(pane)
            return pane.clarification == nil && shown.contains(WorksheetAIPane.reportNotReadReply)
        }
        try check(dataTraffic() == quietRun, "No to that offer reads nothing and sends nothing")
        viewer.remove(friedmanRun)
        viewer.remove(ownReport)
        viewer.tabs.selectTabViewItem(cards.item)
        try await wait("AI Assist did not return to the card workbook after Friedman") { viewer.active === cards && pane.workbookID == cards.id && !pane.isBusy }
        try newConversation()
        try check(pane.share.state == .off && pane.offer == nil && pane.clarification == nil, "a new conversation follows the checks of sharing changes, with the workbook not shared")
        // The checks that follow share the card workbook.
        openSharingOptions()
        pane.share.performClick(nil)
        pane.confirm.performClick(nil)
        try check(pane.share.state == .on && pane.confirm.state == .on, "the card workbook is shared again after the checks of several columns")
    }

    func shortPane(_ cards: Document) async throws {
        let dock = pane.view.frame.width
        guard let scroller = (control("worksheet-ai-body", in: pane.view) as NSScrollView?), let content = scroller.documentView else {
            throw ChatGPTTutor.Failure(message: "The pane has no scroll view")
        }
        func top() { scroller.contentView.scroll(to: .zero); scroller.reflectScrolledClipView(scroller.contentView) }
        func inView(_ view: NSView?) -> Bool {
            guard let view, !view.isHiddenOrHasHiddenAncestor, view.window != nil else { return false }
            let clip = scroller.contentView
            return clip.bounds.insetBy(dx: -0.5, dy: -0.5).contains(clip.convert(view.bounds, from: view))
        }
        func focused() -> NSButton? { viewer.window.firstResponder as? NSButton }
        keyboardNavigation(true)
        defer { keyboardNavigation(false); applySize("normal", dock: dock); top(); viewer.window.makeFirstResponder(pane.input) }
        applySize("minimum", dock: dock)
        // The paired card for more than 100 pairs is the tallest: drawn below the conversation, its choices lie below the pane's
        // foot while the pane is at its top.
        try await select(cards, "selectCells({x:6,y:0,width:2,height:103})", "Selection: Cards!G1:H103")
        top()
        viewer.window.makeFirstResponder(pane.input)
        pane.input.string = "PAIRED_A"
        pane.send()
        let large = try await waitCard("paired-interval", ["Local check found 101 complete pairs"], "The paired card for G1:H103 did not appear in the short pane")
        guard let box: NSView = control("worksheet-ai-distribution", in: pane.view),
              let answer = views(WorksheetAIChoiceButton.self, in: box).first(where: { $0.choice == large.choices.first { $0 != "plot" } }) else {
            throw ChatGPTTutor.Failure(message: "The paired card for G1:H103 shows no choice")
        }
        let clip = scroller.contentView.bounds.height, whole = content.frame.height
        let foot = content.convert(answer.bounds, from: answer).maxY
        // Since Windows 5.4.11 this card ends its text with a caution (Boundary after holds the whole numbers 1 to 101 in order),
        // which makes it taller than the pane at its minimum: the card is then shown from its top, where its reading starts,
        // and its choices are reached by scrolling or by the keyboard, as checked below. A card that fits shows its first branch.
        func cardShown() -> Bool {
            let shown = scroller.contentView.bounds, frame = content.convert(box.bounds, from: box)
            return inView(answer) || (frame.height > shown.height && abs(shown.minY - frame.minY) <= 0.5)
        }
        await settle { cardShown() }
        try check(whole > clip + 50 && foot > clip && cardShown(),
                  "in a pane \(clip) points tall whose content is \(whole), the paired card drawn at its foot (its first branch to \(foot)) comes into view without "
                  + "scrolling, from its top when it is taller than the pane; the card's choices are \(large.choices)")
        let clipView = scroller.contentView
        let revealed = clipView.bounds.origin
        let footerFrames = replyFooterFrames()
        top()
        let atTop = replyFooterFrames()
        let topOffset = clipView.bounds.minY
        clipView.scroll(to: NSPoint(x: 0, y: whole - clip))
        scroller.reflectScrolledClipView(clipView)
        let atBottom = replyFooterFrames()
        let scrolled = clipView.bounds.minY - topOffset
        clipView.scroll(to: revealed)
        scroller.reflectScrolledClipView(clipView)
        try check(scrolled > 25 && footerFrames != nil && footerFrames == atTop && atTop == atBottom,
                  "at minimum window height, the reply label, composer, Send and sharing status stay visible and fixed as the body scrolls")
        viewer.window.makeFirstResponder(answer)
        await space()
        _ = try await offered("Paired Student t test")
        let proceed: NSButton? = control("worksheet-ai-continue", in: pane.view)
        // The offer's confirmation (its method, menu, sheet, selection and report) as well as Continue: Continue alone stays in view
        // at every scroll position this pane allows, so only the confirmation shows the offer was scrolled into view.
        let confirmation: NSTextField? = control("worksheet-ai-confirmation", in: pane.view)
        await settle { focused() === proceed && inView(proceed) && inView(confirmation) }
        try check(focused() === proceed && inView(proceed) && inView(confirmation),
                  "Space on the card's first branch (\(answer.choice)): the offer at the top of the pane comes into view, its confirmation with it, "
                  + "with the focus on Continue")
        await tab(); await tab()
        await space()
        _ = try await waitCard("paired-interval", ["Local check found 101 complete pairs"], "Space on Change sample choice did not return to the card in the short pane")
        await settle { focusOnFirstChoice() && inView(focused()) }
        try check(pane.offer == nil && focusOnFirstChoice() && inView(focused()),
                  "Space on Change sample choice: the card comes back at the foot of the pane, its first choice in view with the focus")
        await tab()
        await space()
        _ = try await offered("Paired Student t test")
        await tab()
        await space()
        try await wait("Cancel did not bring back the general choices in the short pane") { pane.offer == nil && shown("worksheet-ai-help-choose") }
        await settle { focused() === pane.helpChoose && inView(pane.helpChoose) }
        try check(focused() === pane.helpChoose && inView(pane.helpChoose),
                  "Space on Cancel: Help me choose a method, the first of the general choices, has the focus and is in view")
    }

    /// Windows' Change design on the offer of a paired or unpaired t test that no card made (Learning/conversation.mjs:221-222,
    /// ScriptAIPane.WorksheetAnalysis.cs:266-276, :390-392), and its rule for a card's choices, Change sample choice, Change design
    /// and Continue, and a clarifying question's answers, while another document is in front of the card's workbook (:331-335): each
    /// is refused with Windows' notice, the card, question or offer kept; with the workbook in front again each is taken, and a card's
    /// choice clears the notice (:402).
    func designAndActivation(_ cards: Document, _ report: Document) async throws {
        keyboardNavigation(true)
        defer { keyboardNavigation(false); viewer.window.makeFirstResponder(pane.input) }
        func toReport() async throws {
            viewer.tabs.selectTabViewItem(report.item)
            try await wait("The report did not come in front of the card workbook") { viewer.active === report && pane.workbookID == cards.id }
        }
        func toCards() async throws {
            viewer.tabs.selectTabViewItem(cards.item)
            try await wait("The card workbook did not come back in front") { viewer.active === cards && pane.workbookID == cards.id }
        }
        func notice() -> String { label("worksheet-ai-notice") }
        try await select(cards, "selectCells({x:24,y:0,width:2,height:8})", "Selection: Cards!Y1:Z8")
        let quiet = dataTraffic()
        let activate = "Activate “" + label("worksheet-ai-workbook").components(separatedBy: "\n")[0] + "” to continue this analysis."
        pane.prepareAnalysis("TPaired")
        _ = try await offered("Paired Student t test")
        let design: NSButton? = control("worksheet-ai-change-design", in: pane.view)
        let sample: NSButton? = control("worksheet-ai-change-sample", in: pane.view)
        try check(design?.title == "Change design" && design?.isHiddenOrHasHiddenAncestor == false && sample?.isHiddenOrHasHiddenAncestor == true,
                  "the paired t test offered without a card has Windows' Change design, not Change sample choice")

        try await toReport()
        let documents = viewer.documents.count
        design?.performClick(nil)
        let refusedDesign = notice()
        showNoticeCleared()
        pane.continueAnalysis()
        try await Task.sleep(for: .milliseconds(300))
        try check(refusedDesign == activate && notice() == activate && pane.offer?.methodTitle == "Paired Student t test" && card() == nil
                  && viewer.documents.count == documents && viewer.active === report,
                  "with a report in front of the workbook, Change design and Continue are each refused with Windows' notice “\(activate)” and the offer is kept")
        try await toCards()
        let designFocus: Bool = design.map { pressWithFocus($0) } ?? false
        let chosen = try await waitCard("choose", [chooseLine], "Change design did not go back to the study-design question")
        try check(pane.offer == nil && notice().isEmpty && chosen.choices == ["paired", "independent"],
                  "with the workbook in front, Change design goes back to the study-design question in the offer's place and clears the notice")
        try checkFocus(designFocus, focusOnFirstChoice(), "the keyboard focus on Change design moves to the study-design question's first answer")

        try await toReport()
        let token = chosen.token
        let paired = await pane.answerCard("paired", token: token)
        try check(!paired && notice() == activate && card()?.kind == "choose" && card()?.token == token,
                  "with the report in front, Same people or units is refused with Windows' notice and the question is kept with its token")
        try await toCards()
        try click("paired")
        let four = try await waitCard("paired-interval", ["Local check found 4 complete pairs."], "Same people or units did not check Y1:Z8 with the workbook in front")
        try check(notice().isEmpty, "with the workbook in front, Same people or units is taken and clears the notice")

        try await toReport()
        let branch = await pane.answerCard("normal", token: four.token)
        let refusedBranch = notice()
        try await toCards()
        try check(!branch && refusedBranch == activate && pane.offer == nil && card()?.token == four.token,
                  "with the report in front, a branch is refused with Windows' notice, before its offer is prepared, and the card is kept")
        try click("normal")
        _ = try await offered("Paired Student t test")
        try check(notice().isEmpty && design?.isHiddenOrHasHiddenAncestor == true, "the branch's offer clears the notice and has no Change design")
        try await toReport()
        let wentBack = await pane.changeSample()
        try check(!wentBack && notice() == activate && pane.offer != nil, "with the report in front, Change sample choice is refused with Windows' notice and the offer is kept")
        try await toCards()
        sample?.performClick(nil)
        let returned = try await waitCard("paired-interval", ["Local check found 4 complete pairs."], "Change sample choice did not return with the workbook in front")
        try check(pane.offer == nil && notice().isEmpty, "with the workbook in front, Change sample choice returns to the card and clears the notice")
        try await toReport()
        let back = await pane.answerCard("back", token: returned.token)
        try check(!back && notice() == activate && card()?.kind == "paired-interval", "with the report in front, the card's Change design is refused with Windows' notice")
        try await toCards()
        try click("back")
        _ = try await waitCard("choose", [chooseLine], "The card's Change design did not go back with the workbook in front")
        try check(notice().isEmpty && dataTraffic() == quiet,
                  "with the workbook in front, the card's Change design goes back to the study-design question and clears the notice; nothing was sent")

        pane.prepareAnalysis("Wilcoxon")
        _ = try await offered("Wilcoxon signed ranks test")
        try check(design?.isHiddenOrHasHiddenAncestor == true && sample?.isHiddenOrHasHiddenAncestor == true,
                  "a method other than the paired or unpaired t test offered without a card has neither Change design nor Change sample choice")
        button("Cancel")?.performClick(nil)
        try await wait("Cancel did not end the Wilcoxon offer") { pane.offer == nil }

        // Let the shared question freeze its selection at Send. Hold the next
        // fingerprint, the one the clarification card is still waiting for.
        let preparing = try await holdNext(cards, "aiSelectionFingerprint", milliseconds: 3000, skipping: 1)
        pane.input.string = "CLARIFY_THEN_CARD_A"
        pane.send()
        try await wait("The clarifying question did not appear while its selection was being checked") {
            !pane.isBusy && pane.clarification != nil && preparing.taken
        }
        try await toReport()
        guard let box: NSView = control("worksheet-ai-clarification", in: pane.view),
              let option = views(WorksheetAIChoiceButton.self, in: box).first,
              pane.guidanceFingerprint == nil, option.token == pane.guidanceToken else {
            throw ChatGPTTutor.Failure(message: "The live clarifying question did not have a pending selection check")
        }
        let traffic = dataTraffic()
        let sent = await pane.answerClarification(option.choice, token: option.token)
        try check(!sent && notice() == activate && pane.clarification != nil && !pane.isBusy && pane.guidanceToken == option.token,
                  "with the report in front, an answer is refused with Windows' notice even while the question's selection is being checked")
        try await toCards()
        try await wait("The clarifying question's held selection check did not finish") { pane.guidanceFingerprint != nil }
        try check(dataTraffic() == traffic, "the refused answer sent nothing")
    }

    /// The notice line emptied by the test, so that the next refusal is seen on its own.
    func showNoticeCleared() { pane.showNotice("") }
}

/// The page's call the suite holds (holdNext), told when the page has taken it, while the page is still answering.
@MainActor final class WorksheetAIHeldCall: NSObject, WKScriptMessageHandler {
    private(set) var taken = false
    func userContentController(_ controller: WKUserContentController, didReceive message: WKScriptMessage) { taken = true }
}

extension WorksheetAIHarness {
    /// A delayed grid capture: the page's next call to `method` of statsDirectGrid keeps the page busy for `milliseconds` before
    /// it answers, as a large worksheet keeps it busy reading a selection. The page says when it has taken the call, before the
    /// delay, and records when it took it and when it answered by this Mac's clock (statsDirectHeld). It assigns statsDirectGrid
    /// again as it draws, so the delay is put on whatever it assigns until the call has been taken; releaseHold takes it off a page
    /// that was never asked.
    func holdNext(_ doc: Document, _ method: String, milliseconds: Int = 1500, skipping: Int = 0) async throws -> WorksheetAIHeldCall {
        let held = WorksheetAIHeldCall(), controller = doc.web.configuration.userContentController
        controller.removeScriptMessageHandler(forName: "statsDirectHeldCall")
        controller.add(held, name: "statsDirectHeldCall")
        _ = try await doc.web.callAsyncJavaScript("""
            let current = window.statsDirectGrid, pending = true, remaining = skip;
            window.statsDirectHeld = null;
            const release = () => {
              pending = false;
              Object.defineProperty(window, 'statsDirectGrid', {value: current, writable: true, configurable: true, enumerable: true});
            };
            window.statsDirectReleaseHold = release;
            const hold = grid => {
              if (!grid || !pending || typeof grid[method] !== 'function') return grid;
              const original = grid[method];
              grid[method] = function (...args) {
                if (pending && remaining-- === 0) {
                  const start = Date.now();
                  release();
                  window.webkit?.messageHandlers?.statsDirectHeldCall?.postMessage(method);
                  while (Date.now() < start + delay) {}
                  window.statsDirectHeld = {method, start, end: Date.now()};
                }
                return original.apply(this, args);
              };
              return grid;
            };
            Object.defineProperty(window, 'statsDirectGrid', {configurable: true, enumerable: true,
              get: () => current, set: grid => { current = hold(grid); }});
            current = hold(current);
            return true;
            """, arguments: ["method": method, "delay": milliseconds, "skip": skipping], in: nil, contentWorld: .page)
        return held
    }

    /// The hold holdNext put on a page that has not taken it, taken off.
    func releaseHold(_ doc: Document) async throws {
        _ = try await doc.web.callAsyncJavaScript("window.statsDirectReleaseHold?.(); return true;", arguments: [:], in: nil, contentWorld: .page)
    }

    /// The names of the tools each conversation the suite's mock was asked to start was offered, in order.
    func startedTools() -> [Set<String>] {
        requestLines().compactMap { line in
            guard let request = (try? JSONSerialization.jsonObject(with: Data(line.utf8))) as? [String: Any],
                  request["method"] as? String == "thread/start", let params = request["params"] as? [String: Any],
                  let tools = params["dynamicTools"] as? [[String: Any]] else { return nil }
            return Set(tools.compactMap { $0["name"] as? String })
        }
    }

    /// Codex's review of 2c9cbc0c: a choice taken with the workbook in front, then a report brought in front while the grid's page
    /// is still answering for it (holdNext). Continue, with the report its offer names brought forward so, opened the method from
    /// that report's tab and gave it the focus. Windows takes these choices without waiting, and refuses each while another window
    /// is in front (ScriptAIPane.WorksheetAnalysis.cs:331-335); the Mac holds each choice that waits for the page to that rule when
    /// it is made and again once the page has answered: a card's answer, its branch (the offer prepared, whichever report comes
    /// forward), its Check, Change sample choice, Continue and a clarifying question's answer are each refused with Windows' notice,
    /// and keep their card, question or offer, Continue's offer unconsumed; a card's answer or a question's answer clicked with the
    /// report in front is refused at once, before the page is asked. With the workbook in front again each is taken. A second
    /// Continue, or Change design, while Continue waits is dropped, as Windows retires the confirmation before it opens the method
    /// (:393-397); Continue clears the notice (:441-445) and retires the opening method shortcuts.
    func heldPage(_ cards: Document) async throws {
        func notice() -> String { label("worksheet-ai-notice") }
        func toCards() async throws {
            viewer.tabs.selectTabViewItem(cards.item)
            try await wait("The card workbook did not come back in front") { viewer.active === cards && pane.workbookID == cards.id }
        }
        func toReport(_ report: Document) async throws {
            viewer.tabs.selectTabViewItem(report.item)
            try await wait("\(report.title) did not come in front") { viewer.active === report && pane.workbookID == cards.id }
        }
        guard let named = viewer.currentReportDestination else { throw ChatGPTTutor.Failure(message: "No report is open for the held page") }
        // A report brought in front once the page has taken the held call: when, by this Mac's clock.
        func reportWhileHeld(_ held: WorksheetAIHeldCall, _ what: String, _ report: Document) async throws -> Double {
            try await wait("The page did not take the held call for " + what) { held.taken }
            try await toReport(report)
            return Date().timeIntervalSince1970 * 1000
        }
        // The page's record of the held call: it answers this only after that call.
        func answered(_ what: String) async throws -> (start: Double, end: Double) {
            var record: [String: Any]?
            try await wait("The page did not answer the held call for " + what) {
                record = (try? await cards.web.evaluateJavaScript("window.statsDirectHeld")) as? [String: Any]
                return record != nil
            }
            return ((record?["start"] as? NSNumber)?.doubleValue ?? .nan, (record?["end"] as? NSNumber)?.doubleValue ?? .nan)
        }
        func during(_ at: Double, _ span: (start: Double, end: Double)) -> Bool { span.start <= at && at <= span.end }
        defer { cards.web.configuration.userContentController.removeScriptMessageHandler(forName: "statsDirectHeldCall") }

        try await toCards()
        try await select(cards, "selectCells({x:24,y:0,width:2,height:8})", "Selection: Cards!Y1:Z8")
        let activate = "Activate “" + label("worksheet-ai-workbook").components(separatedBy: "\n")[0] + "” to continue this analysis."
        pane.input.string = "DESIGN_A"
        pane.send()
        let design = try await waitCard("choose", [chooseLine], "The study-design question did not appear for the held page")
        showNoticeCleared()

        // An answer on the card clicked with the report in front: refused at once, before the page is asked, so the workbook
        // brought back while the page would have been answering does not let it through.
        var held = try await holdNext(cards, "aiSelectionFingerprint")
        try await toReport(named)
        try click("paired")
        try await Task.sleep(for: .milliseconds(300))
        try await toCards()
        try await Task.sleep(for: .milliseconds(1800))
        try check(!held.taken && notice() == activate && card()?.kind == "choose" && card()?.token == design.token && pane.offer == nil,
                  "Same people or units clicked with \(named.title) in front: refused at once with Windows' notice, before the page is asked, and the "
                  + "workbook brought back meanwhile does not let it through; the question is kept with its token")
        try await releaseHold(cards)
        showNoticeCleared()

        // An answer on the card: the click's own reading of the selection held (answerCard).
        held = try await holdNext(cards, "aiSelectionFingerprint")
        try click("paired")
        var at = try await reportWhileHeld(held, "Same people or units", named)
        var span = try await answered("Same people or units")
        await settle { notice() == activate }
        try check(during(at, span) && notice() == activate && card()?.kind == "choose" && card()?.token == design.token && pane.offer == nil,
                  "Same people or units, then \(named.title) brought in front while the page read the selection for it: refused with Windows' notice, "
                  + "the question kept with its token")
        try await toCards()
        try click("paired")
        let four = try await waitCard("paired-interval", ["Local check found 4 complete pairs."], "Same people or units was not taken with the workbook in front again")
        try check(notice().isEmpty, "with the workbook in front again, Same people or units is taken and clears the notice")

        // A branch: the page held while its offer is prepared (prepareAnalysis).
        held = try await holdNext(cards, "worksheetAISelection")
        try click("normal")
        at = try await reportWhileHeld(held, "the branch's offer", named)
        span = try await answered("the branch's offer")
        await settle { notice() == activate }
        try check(during(at, span) && notice() == activate && pane.offer == nil && card()?.kind == "paired-interval" && card()?.token == four.token,
                  "a branch, then the report brought in front while the page read the selection for its offer: refused with Windows' notice, no offer, "
                  + "the card kept with its token")
        // The same with another report, not the one the offer would name: bringing it forward also makes it the report destination
        // (Viewer.tabView(_:didSelect:)), which the offer's preparation would otherwise take as a change that ends the card.
        let other = viewer.makeReport()
        try await toReport(named)
        try await toCards()
        showNoticeCleared()
        try check(viewer.currentReportDestination === named, "\(named.title) is the report destination again, with \(other.title) open beside it")
        held = try await holdNext(cards, "worksheetAISelection")
        try click("normal")
        at = try await reportWhileHeld(held, "the branch's offer, with another report", other)
        span = try await answered("the branch's offer, with another report")
        await settle { !notice().isEmpty }
        try check(during(at, span) && notice() == activate && pane.offer == nil && card()?.kind == "paired-interval" && card()?.token == four.token
                  && viewer.currentReportDestination === other,
                  "a branch, then \(other.title), not the report the offer would name, brought in front while the page read the selection, which also changes "
                  + "the report destination: refused with Windows' notice, no offer, the card kept with its token" + " (notice \(notice().debugDescription))")
        viewer.remove(other)
        try await toReport(named)
        try await toCards()
        try click("normal")
        _ = try await offered("Paired Student t test")
        guard let kept = pane.offer else { throw ChatGPTTutor.Failure(message: "The branch offered nothing with the workbook in front again") }
        try check(notice().isEmpty && kept.reportTitle == named.title,
                  "with the workbook in front again, the branch offers the paired t test for \(named.title) and clears the notice")

        // Change sample choice: the page held while it reads the selection (changeSample).
        let sample: NSButton? = control("worksheet-ai-change-sample", in: pane.view)
        held = try await holdNext(cards, "aiSelectionFingerprint")
        sample?.performClick(nil)
        at = try await reportWhileHeld(held, "Change sample choice", named)
        span = try await answered("Change sample choice")
        await settle { notice() == activate }
        try check(during(at, span) && notice() == activate && pane.offer === kept && card() == nil,
                  "Change sample choice, then the report brought in front while the page read the selection: refused with Windows' notice, the offer kept")
        try await toCards()
        showNoticeCleared()

        // Continue (Codex's case): the page held while it reads the selection and source the method opens with, and the report the
        // offer names brought in front meanwhile.
        let proceed: NSButton? = control("worksheet-ai-continue", in: pane.view)
        let documents = viewer.documents.count
        held = try await holdNext(cards, "worksheetAISelection")
        proceed?.performClick(nil)
        at = try await reportWhileHeld(held, "Continue", named)
        span = try await answered("Continue")
        await settle { notice() == activate || viewer.documents.count != documents }
        try check(during(at, span) && notice() == activate && viewer.documents.count == documents && viewer.active === named
                  && pane.offer === kept && shown("worksheet-ai-continue"),
                  "Continue, then \(named.title), the report its offer names, brought in front while the page read the selection: refused with Windows' notice, "
                  + "nothing opened from the report's tab, the offer kept")
        try await toCards()
        // The offer was left unconsumed: Continue takes it, and a second press while the page answers the first is dropped.
        held = try await holdNext(cards, "worksheetAISelection")
        proceed?.performClick(nil)
        try await wait("The page did not take the held call for Continue with the workbook in front") { held.taken }
        proceed?.performClick(nil)
        _ = try await answered("Continue with the workbook in front")
        try await wait("Continue did not open the paired t test with the workbook in front again") {
            viewer.documents.count > documents && viewer.active?.kind == "operation"
        }
        let run = viewer.active!
        await settle { viewer.window.firstResponder === run.web }
        let opened = viewer.documents.count == documents + 1 && run.operationName == "TPaired" && run.operationSourceID == cards.id
            && run.operationReportDestination == .existing(id: named.id, title: named.title) && pane.offer == nil && pane.distribution == nil
            && notice().isEmpty && viewer.window.firstResponder === run.web
        try check(opened, "with the workbook in front again, the kept offer's Continue opens the paired t test once, for \(named.title), with the focus, "
                  + "and clears the notice; a second press while the page answered was dropped"
                  + (opened ? "" : " (documents \(viewer.documents.count) for \(documents), operation \(run.operationName ?? "none"), destination "
                     + String(describing: run.operationReportDestination) + ", notice \(notice().debugDescription), focus " + focusName(viewer.window.firstResponder) + ")"))
        viewer.remove(run)
        try await toCards()

        // Change design while Continue waits for the page: dropped, and the method opens.
        pane.prepareAnalysis("TPaired")
        _ = try await offered("Paired Student t test")
        let designButton: NSButton? = control("worksheet-ai-change-design", in: pane.view)
        let beforeDesign = viewer.documents.count
        held = try await holdNext(cards, "worksheetAISelection")
        proceed?.performClick(nil)
        try await wait("The page did not take the held call for Continue before Change design") { held.taken }
        designButton?.performClick(nil)
        _ = try await answered("Continue before Change design")
        try await wait("Continue did not open the paired t test with Change design pressed while it waited") {
            viewer.documents.count > beforeDesign && viewer.active?.kind == "operation"
        }
        let designRun = viewer.active!
        try check(designButton?.title == "Change design" && viewer.documents.count == beforeDesign + 1 && designRun.operationName == "TPaired"
                  && pane.offer == nil && card() == nil,
                  "Change design pressed while Continue waited for the page is dropped: the paired t test opens, and no study-design question replaces it")
        viewer.remove(designRun)
        try await toCards()

        try await toReport(named)
        try check(!shown("worksheet-ai-help-choose") && !shown("worksheet-ai-choose-method"),
                  "after the method opens, its report has no repeated opening shortcuts")
        try await toCards()

        // Confirmation on the independent card: the page held while it reads equal-size samples again.
        try await select(cards, "selectCells({x:0,y:0,width:2,height:13})", "Selection: Cards!A1:B13")
        pane.input.string = "DESIGN_A"
        pane.send()
        _ = try await waitCard("choose", [chooseLine], "The study-design question did not appear again for the held page")
        try click("independent")
        let separate = try await waitCard("independent-interval", ["Both columns hold 12 observations.", "Yes, independent groups"],
                                          "The independent card did not ask about pairing for the held page")
        held = try await holdNext(cards, "aiMeasurementColumns")
        try click("check")
        at = try await reportWhileHeld(held, "Yes, independent groups", named)
        span = try await answered("Yes, independent groups")
        await settle { notice() == activate }
        try check(during(at, span) && notice() == activate && card()?.token == separate.token && card()?.text.contains("Both columns hold") == true,
                  "Yes, independent groups, then the report brought in front while the page read the samples: refused with Windows' notice, "
                  + "the card kept unconfirmed with its token")
        try await toCards()
        try click("check")
        _ = try await waitCard("independent-interval", ["Column 1: n = 12", "Select one:"], "Yes was not taken with the workbook in front again",
                               absent: ["Both columns hold"])
        try check(notice().isEmpty, "with the workbook in front again, Yes confirms the card and clears the notice")

        // A clarifying question's answer: clicked with the report in front (refused at once), then with the page held while it reads
        // the selection (answerClarification).
        pane.input.string = "CLARIFY_THEN_CARD_A"
        pane.send()
        try await wait("The clarifying question did not appear for the held page") { !pane.isBusy && pane.clarification != nil && pane.guidanceFingerprint != nil }
        guard let box: NSView = control("worksheet-ai-clarification", in: pane.view), let option = views(WorksheetAIChoiceButton.self, in: box).first else {
            throw ChatGPTTutor.Failure(message: "The clarifying question shows no answer for the held page")
        }
        let traffic = dataTraffic()
        held = try await holdNext(cards, "aiSelectionFingerprint")
        try await toReport(named)
        option.performClick(nil)
        try await Task.sleep(for: .milliseconds(300))
        try await toCards()
        try await Task.sleep(for: .milliseconds(1800))
        try check(!held.taken && notice() == activate && pane.clarification != nil && !pane.isBusy && dataTraffic() == traffic,
                  "an answer to the clarifying question clicked with the report in front: refused at once with Windows' notice, before the page is asked, "
                  + "and the workbook brought back meanwhile does not let it through; the question is kept and nothing is sent")
        try await releaseHold(cards)
        showNoticeCleared()
        held = try await holdNext(cards, "aiSelectionFingerprint")
        option.performClick(nil)
        at = try await reportWhileHeld(held, "the clarifying question's answer", named)
        span = try await answered("the clarifying question's answer")
        await settle { notice() == activate }
        try check(during(at, span) && notice() == activate && pane.clarification != nil && !pane.isBusy && dataTraffic() == traffic,
                  "an answer to the clarifying question, then the report brought in front while the page read the selection: refused with Windows' notice, "
                  + "the question kept, nothing sent")
        try await toCards()

        // AI Assist closed with that refusal shown, then opened again from the worksheet's toolbar: the notice line is clear, as
        // Windows' Hide clears its status line with the worksheet action (ScriptAIPane.cs:625).
        pane.hide()
        try await toolbar(cards, "worksheetAI")
        try await wait("AI Assist did not open again from the card workbook's toolbar") { pane.visible && pane.workbookID == cards.id }
        try check(notice().isEmpty && pane.clarification == nil,
                  "AI Assist closed with a question and a refusal shown and opened again from the toolbar: the question is over and the notice line is clear")

        // Help opens in AI Assist's place on the Mac and beside it on Windows, where the question stays: here it is shown again.
        func ask() async throws -> String {
            pane.input.string = "CLARIFY_THEN_CARD_A"
            pane.send()
            try await wait("The clarifying question did not appear for the Help page") { !pane.isBusy && pane.clarification != nil && pane.guidanceFingerprint != nil }
            return pane.clarification?.card.question ?? ""
        }
        let question = try await ask()
        viewer.methodSelectionHelp()
        try await wait("Help did not take AI Assist's place") { viewer.helpPane.visible && !pane.visible }
        try await toolbar(cards, "worksheetAI")
        try await wait("AI Assist did not come back after Help") { pane.visible && pane.workbookID == cards.id && pane.guidanceFingerprint != nil }
        try check(!question.isEmpty && pane.clarification?.card.question == question && label("worksheet-ai-clarification-question") == question,
                  "Help opened in AI Assist's place: the question is kept, and shown again with AI Assist")

        // A workbook left without data ends the question (Windows RefreshWorksheetContents).
        let selected = cards.aiWorksheet?.label
        _ = try await cards.web.evaluateJavaScript("statsDirectGrid.editCommand('selectAll',''); true")
        try await wait("Select All did not reach AI Assist") { cards.aiWorksheet?.label != selected }
        _ = try await cards.web.evaluateJavaScript("statsDirectGrid.editCommand('clear',''); true")
        try await wait("The emptied workbook kept its question") { cards.aiWorksheet?.hasData == false && pane.clarification == nil }
        _ = try await cards.web.evaluateJavaScript("statsDirectGrid.undo(); true")
        try await wait("Undo did not bring the card workbook's data back") { cards.aiWorksheet?.hasData == true }
        try check(pane.clarification == nil && !pane.isBusy, "a workbook emptied of data ends the question, and Undo does not bring it back")
    }
}
