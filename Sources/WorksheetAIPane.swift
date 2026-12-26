import Cocoa

/// What the grid page tells AI Assist about a workbook: the active sheet, its selection as an A1 address, whether the
/// workbook holds anything and whether row 1 holds the column names. It stays in the app; nothing here is sent to the
/// provider.
struct WorksheetAIState: Equatable {
    let sheet: Int
    let sheetName: String
    let sheetNames: [String]
    let label: String
    let singleCell: Bool
    let hasData: Bool
    /// "First row has column names": it changes what a distribution card reads, so a change is a new state.
    let headerRow: Bool

    init(sheet: Int, sheetName: String, sheetNames: [String], label: String, singleCell: Bool, hasData: Bool, headerRow: Bool) {
        self.sheet = sheet; self.sheetName = sheetName; self.sheetNames = sheetNames
        self.label = label; self.singleCell = singleCell; self.hasData = hasData
        self.headerRow = headerRow
    }

    /// The page's message or bridge result, checked as GridHost checks every grid message.
    init?(_ body: [String: Any]) {
        guard let sheet = body["sheet"] as? Int, let name = body["sheetName"] as? String, name.count <= 256,
              let names = body["sheetNames"] as? [String], names.indices.contains(sheet), names[sheet] == name,
              let label = body["label"] as? String, label.count <= 200,
              let single = body["singleCell"] as? Bool, let hasData = body["hasData"] as? Bool,
              let headerRow = body["headerRow"] as? Bool else { return nil }
        self.init(sheet: sheet, sheetName: name, sheetNames: names, label: label, singleCell: single, hasData: hasData, headerRow: headerRow)
    }

    /// "Selection: Sheet 1!A1:B20" or "Current cell: Sheet 1!B3", as the Windows pane writes it; nil when nothing is selected.
    var caption: String? {
        label.isEmpty ? nil : (singleCell ? "Current cell: " : "Selection: ") + sheetName + "!" + label
    }
}

/// A fixed question from the bundled method-selection guide or the assistant.
struct WorksheetAIClarification: Equatable {
    struct Option: Equatable {
        let id: String
        let label: String
        let answer: String
        var hint: String? = nil
    }
    /// Button answers for the current investigation in one workbook conversation.
    struct Answers {
        private var choices: [String: String] = [:]

        func value(for dimension: String) -> String? {
            if let choice = choices[dimension], choice != "unsure" { return choice }
            guard dimension == "design" else { return nil }
            switch choices["goal"] {
            case "within": return "paired"
            case "independent": return "independent"
            default: return nil
            }
        }

        func answer(for dimension: String) -> String? {
            guard let id = value(for: dimension) else { return nil }
            return WorksheetAIClarification.make(dimension)?.options.first(where: { $0.id == id })?.answer
        }

        mutating func record(_ choice: String, for dimension: String) {
            // The first known goal can follow a scale answer or a request for help.
            // Only replacing an established goal starts a different investigation.
            if dimension == "goal", let previous = value(for: "goal"), previous != choice {
                choices.removeAll()
            }
            choices[dimension] = choice
        }

        func needsDescription(for dimension: String) -> Bool {
            choices[dimension] == "unsure" && value(for: dimension) == nil
        }

        /// The answers given, in the words that joined the conversation (Windows Details), and the details answered with
        /// I'm not sure (Windows UnsureDetails).
        var details: [String] { ["goal", "scale", "design"].compactMap { answer(for: $0) } }
        var unsureDetails: [String] { ["goal", "scale", "design"].filter { needsDescription(for: $0) } }

        mutating func useComparisonHint(_ goal: String) {
            guard value(for: "goal") == nil else { return }
            switch (goal, value(for: "design")) {
            case ("within", nil), ("within", "paired"), ("independent", nil), ("independent", "independent"):
                choices["goal"] = goal
            default: break
            }
        }

        var comparisonKind: WorksheetAIDistribution.Kind? {
            switch choices["goal"] {
            case "within": return .paired
            case "independent": return .independent
            default: return nil
            }
        }

        var reference: String {
            let dimensions = ["goal", "scale", "design"]
            let answers = dimensions.compactMap { answer(for: $0) }
            var text = answers.isEmpty ? "" : "Confirmed study details for this method selection:\n" + answers.joined(separator: "\n") + "\n\n"
            // The details answered with I'm not sure, named as Windows names them (ScriptAIPane.cs, unsureStudyDetails):
            // the assistant works each out from what the user says, and that card is not shown again.
            let unsure = dimensions.filter { needsDescription(for: $0) }
            if !unsure.isEmpty {
                text += "unsureStudyDetails: [" + unsure.map { "\"" + $0 + "\"" }.joined(separator: ", ") + "]\n\n"
            }
            return text
        }

        var nextNominalQuestion: String? {
            guard value(for: "scale") == "nominal" else { return nil }
            switch value(for: "goal") {
            case "within":
                return "You’ve selected paired measurements with unordered categories. Do both conditions use the same categories? If so, how many categories are possible?"
            case "association":
                return "You’ve selected a relationship between two variables, with one measured in unordered categories. How is the other variable measured?"
            default:
                return nil
            }
        }
    }

    let dimension: String
    let question: String
    let options: [Option]
    /// An already established comparison in the user's prose, conveyed with a scale question.
    var comparisonHint: String? = nil
    struct ReportRead: Equatable {
        let id: String
        /// Nil for an offer that stands for the report as it is when Yes is chosen.
        let revision: Int?
        let questionID: String?
        /// A grant independent of workbook sharing lasts for exactly this question and recipient.
        var latestRecipient: String? = nil
    }
    /// A permission card is for an existing question and an exact report revision. An interpretation offer has no question
    /// yet, and only for Microsoft Copilot and Google Gemini is it for an exact revision.
    var reportRead: ReportRead? = nil
    var reportID: String? { reportRead?.id }

    /// StatsDirect's own question before AI Assist first reads a report's results (Windows ReportPermissionCard): one line
    /// that names the report, with Yes and No. It is a card, drawn on this Mac and never sent, so the report's title does
    /// not join the conversation.
    @MainActor static func reportPermission(for report: Document, revision: Int, questionID: String) -> WorksheetAIClarification {
        .init(dimension: "report", question: "May I read the report “\(report.title)”?", options: [
            .init(id: "yes", label: "Yes", answer: "Yes, read the report."),
            .init(id: "no", label: "No", answer: "No, do not read the report.")
        ], reportRead: .init(id: report.id, revision: revision, questionID: questionID))
    }

    @MainActor static func latestPermission(for report: Document, revision: Int, questionID: String?,
                                            provider: AIProvider, recipient: String) -> WorksheetAIClarification {
        // Windows' words (5.4.12 LatestResultCard). The card is Google Gemini's alone.
        return .init(dimension: "report",
                     question: "Share the latest analysis result in “\(report.title)” with \(provider.name) for this question only? "
                        + "Check the result for personal details first. The workbook stays private.",
                     options: [.init(id: "yes", label: "Yes", answer: geminiInterpretation),
                               .init(id: "no", label: "No", answer: "No, do not read the report.")],
                     reportRead: .init(id:report.id, revision:revision, questionID:questionID, latestRecipient:recipient))
    }

    /// A typed answer to the scale question that means Interval or ratio (Windows MatchTypedAnswer): the option's label or
    /// its answer sentence, "interval", "ratio", the two joined by "or" or "/", and "continuous" in the forms users write.
    /// Continuous measurements are on an interval or ratio scale, and many users know that word and not the Help's.
    static func typedIntervalAnswer(_ text: String) -> Bool {
        var answer = text.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        while answer.hasSuffix(".") { answer.removeLast() }
        let words = answer.replacingOccurrences(of: "/", with: " / ").split(whereSeparator: \.isWhitespace).joined(separator: " ")
        return ["interval", "ratio", "interval / ratio", "interval or ratio", "continuous", "continuous data",
                "continuous measurement", "continuous measurements", "my outcome is measured on an interval or ratio scale"].contains(words)
    }

    /// What Yes asks Google Gemini for, which is sent a question and never a card's own sentence about a method.
    static let geminiInterpretation = "Please interpret the latest analysis result."
    /// A typed answer that is one of the card's own (Windows MatchTypedAnswer): an answer's label or its sentence, or for
    /// the scale card the words users write for an interval or ratio scale.
    func typedAnswer(_ text: String) -> Option? {
        let typed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if let option = options.first(where: {
            typed.caseInsensitiveCompare($0.label) == .orderedSame || typed.caseInsensitiveCompare($0.answer) == .orderedSame
        }) { return option }
        return dimension == "scale" && Self.typedIntervalAnswer(typed) ? options.first { $0.id == "interval" } : nil
    }

    /// StatsDirect's offer to interpret an analysis that has just run (Windows InterpretationOfferCard): its question about
    /// the report with the purpose added. Yes and No work as for that question, and Yes also asks the assistant for the
    /// interpretation. The report's name is on the card only, never in the conversation. As on Windows, a report that has
    /// changed since the offer is read as it stands, except for Microsoft Copilot and Google Gemini, which are sent a copy of
    /// the result: their Yes can only refer to the version shown.
    @MainActor static func interpretationOffer(for report: Document, method: String, provider: AIProvider) -> WorksheetAIClarification {
        .init(dimension: "report", question: "May I read the report “\(report.title)” and interpret the results?", options: [
            .init(id: "yes", label: "Yes", answer: provider == .gemini ? geminiInterpretation : "Yes, read the report and interpret the results of the \(method) analysis."),
            .init(id: "no", label: "No", answer: "No, do not read the report.")
        ], reportRead: .init(id: report.id, revision: provider == .gemini || provider == .copilot ? report.reportRevision : nil, questionID: nil))
    }

    static let tool = "statsdirect_clarify_worksheet_analysis"
    static let studyDescriptionQuestion = "What did you measure, and what would you like to find out? For example, you could say, ‘I measured blood pressure before and after treatment and want to know whether it changed.’"

    static var definition: [String: Any] {
        TutorTools.tool(tool, "Show a fixed set of clickable answers for the next missing detail: goal, outcome scale or study design. Wait for the user's answer before suggesting a method. Does not inspect the worksheet or run an analysis.",
                        ["dimension": ["type": "string", "enum": ["goal", "scale", "design"]],
                         "goal": ["type": "string", "enum": ["within", "independent"],
                                  "description": "Only for a scale question. Include this when the user's prose already establishes a comparison of paired conditions or of two independent groups, respectively."]], required: ["dimension"])
    }

    static func make(_ dimension: String) -> WorksheetAIClarification? {
        switch dimension {
        case "goal":
            return .init(dimension: dimension, question: "What sort of investigation are you tackling?", options: [
                .init(id: "independent", label: "Comparison of two independent groups",
                      answer: "My investigation is a comparison of two independent groups.",
                      hint: "e.g. Birth weights of babies from a group of Asian mothers compared with those from a group of European mothers."),
                .init(id: "within", label: "Comparison of response of a group under different conditions",
                      answer: "My investigation is a comparison of response of a group under different conditions.",
                      hint: "e.g. Lying diastolic blood pressure in a group of subjects when they took drug X compared with when they took drug Y."),
                .init(id: "association", label: "Relationship between two variables measured on the same group",
                      answer: "My investigation is the relationship between two variables measured on the same group.",
                      hint: "e.g. Age vs. serum creatinine in a group of patients with rheumatoid disease."),
                .init(id: "agreement", label: "Assess agreement", answer: "I want to assess agreement between measurements.",
                      hint: "e.g. Two methods or two observers measuring the same subjects."),
                .init(id: "unsure", label: "I’m not sure", answer: "I am not sure what sort of investigation this is. Help me work it out.")])
        case "scale":
            return .init(dimension: dimension, question: "Select a measurement scale", options: [
                .init(id: "interval", label: "Interval or ratio", answer: "My outcome is measured on an interval or ratio scale.",
                      // The first sentence is the Help's guidance for users who look for Continuous (Iain's approved note of 3 December 2026); Windows shows the same words.
                      hint: "Choose this for continuous measurements such as blood pressure. An interval scale is a scale with a fixed and defined interval e.g. temperature in degrees Celsius. Ratio scales possess all properties of interval scales plus an absolute zero point e.g. temperature in kelvin."),
                .init(id: "ordinal", label: "Ordinal", answer: "My outcome is measured on an ordinal scale.",
                      hint: "Scale for ordering subjects from low to high with any ties attributed to lack of measurement sensitivity e.g. pain score from a questionnaire."),
                .init(id: "nominal-ordered", label: "Nominal with order", answer: "My outcome is measured on a nominal scale with order.",
                      hint: "Scale for grouping into categories with order e.g. mild, moderate or severe. This can be difficult to separate from ordinal."),
                .init(id: "nominal", label: "Nominal without order", answer: "My outcome is measured on a nominal scale without order.",
                      hint: "Scale for grouping into unique categories e.g. blood group."),
                .init(id: "dichotomous", label: "Dichotomous", answer: "My outcome is dichotomous.",
                      hint: "As for nominal but two categories only e.g. surgery / no surgery."),
                .init(id: "unsure", label: "I’m not sure", answer: "I am not sure of the measurement scale. Help me identify it.")])
        case "design":
            return .init(dimension: dimension, question: "How were the observations collected?", options: [
                .init(id: "paired", label: "Matched observations", answer: "The measurements are matched on the same people or units."),
                .init(id: "independent", label: "Separate groups", answer: "The observations come from separate, independent groups."),
                .init(id: "repeated", label: "Repeated or grouped observations", answer: "The observations are repeated over more than two occasions or grouped within clusters. Ask which applies if needed."),
                .init(id: "unsure", label: "I’m not sure", answer: "I am not sure how the observations are related. Help me identify the study design.")])
        default: return nil
        }
    }
}

/// The size and distribution cards use the engine's local check of the selected columns. Only the card's presentation
/// and choices are derived here, following the Windows worksheet decision cards. The evidence stays on this Mac.
struct WorksheetAIDistribution {
    enum Kind: String { case choose, paired = "paired-interval", independent = "independent-interval" }

    /// The engine's card for the selection as the grid read it, or for no reading when it could not be read.
    struct Check {
        let sizeKnown: Bool
        let canCheck: Bool
        let largeSample: Bool?
        let diagnostics: [String]
        let suggestedBranch: String?
        let recommendation: String?
        let equalSampleCount: Int?
        /// The counts the card read: the complete pairs of a paired card, the two group sizes of an independent one. Nil unread.
        let pairCount: Int?
        let groupSizes: (first: Int, second: Int)?
        let normality: String?
        /// Each branch's operation and Windows' advice for it; the feedback for a branch of the other size.
        let methods: [String: String]
        let advice: [String: String]
        let conflict: String?

        init?(_ reply: [String: Any], kind: Kind) {
            guard reply["kind"] as? String == kind.rawValue, let sizeKnown = reply["sizeKnown"] as? Bool,
                  let canCheck = reply["canCheck"] as? Bool, let methods = reply["methods"] as? [String: String],
                  let advice = reply["advice"] as? [String: String] else { return nil }
            self.sizeKnown = sizeKnown; self.canCheck = canCheck; self.methods = methods; self.advice = advice
            let large = reply["largeSample"] as? Bool
            largeSample = large
            let values = reply["values"] as? [String: Any]
            // The card's words are the engine's, which holds Windows' own text (FullEngine/MeasurementChecks.cs).
            diagnostics = reply["diagnostics"] as? [String] ?? []
            suggestedBranch = reply["suggestedBranch"] as? String
            recommendation = reply["recommendation"] as? String
            normality = reply["normality"] as? String
            pairCount = kind == .paired ? values?["count"] as? Int : nil
            let first = values?["first"] as? [String: Any], second = values?["second"] as? [String: Any]
            if kind == .independent, let a = first?["count"] as? Int, let b = second?["count"] as? Int { groupSizes = (a, b) }
            else { groupSizes = nil }
            if let count = first?["count"] as? Int, count > 0, count == second?["count"] as? Int {
                equalSampleCount = count
            } else {
                equalSampleCount = nil
            }
            conflict = reply["conflict"] as? String
        }
    }

    /// The paired card's plot of the differences (Windows 5.3.43): the grid's reading of the card's own selection
    /// (Grid/measurement-columns.mjs pairedDifferencePlot), which the conversation page draws on the card with Windows'
    /// module (Learn/paired-difference-plot.mjs). Up to 100 differences in row order, or the counts of 16 equal bins
    /// above that. It goes to the card and no further.
    struct Plot {
        let first: String, second: String
        let count: Int
        let min: Double, max: Double
        let values: [Double]?
        let bins: [Int]?

        init?(_ reply: [String: Any]) {
            guard let first = reply["first"] as? String, let second = reply["second"] as? String,
                  let count = reply["count"] as? Int, count > 0, let min = reply["min"] as? Double, let max = reply["max"] as? Double,
                  min.isFinite, max.isFinite, min <= max else { return nil }
            let values = (reply["values"] as? [Double]).flatMap { $0.count == count && $0.allSatisfy(\.isFinite) ? $0 : nil }
            let bins = (reply["bins"] as? [Int]).flatMap { !$0.isEmpty && $0.allSatisfy { $0 >= 0 } && $0.reduce(0, +) == count ? $0 : nil }
            guard (values == nil) != (bins == nil) else { return nil }
            self.first = first; self.second = second; self.count = count; self.min = min; self.max = max
            self.values = values; self.bins = bins
        }

        /// What the page's pairedDifferencePlot takes.
        var payload: [String: Any] {
            var plot: [String: Any] = ["first": first, "second": second, "count": count, "min": min, "max": max]
            if let values { plot["values"] = values }
            if let bins { plot["bins"] = bins }
            return plot
        }

        /// The plot in words, as the page describes it to assistive technology: shown by the pane's own controls when the
        /// conversation page cannot be displayed.
        var summary: String {
            func text(_ value: Double) -> String { value.formatted(.number.precision(.significantDigits(1...6))) }
            let pairs: String = count == 1 ? "pair" : "pairs"
            let caption: String = "\(first) − \(second) · \(count) complete \(pairs)"
            if let values {
                let listed: String = values.sorted().map(text).joined(separator: ", ")
                return caption + "\nPaired differences, in ascending order: " + listed + "."
            }
            let counts: String = (bins ?? []).map(String.init).joined(separator: ", ")
            let range: String = "Histogram from " + text(min) + " to " + text(max)
            return caption + "\n" + range + ". Counts from left to right: " + counts + "."
        }
    }

    let kind: Kind
    var check: Check?
    var feedback: String?
    /// What the card says while nothing else is said there (Windows 5.4.11, IntervalDecision.LayoutCaution and the feedback a
    /// card is drawn with): that one of its two columns may hold group labels, group codes or row numbers and not
    /// measurements, or that three or more columns of measurements are selected. It stops no choice.
    var caution: String?
    var confirmedIndependent: Bool
    /// The plot while the paired card shows it. A new reading of the selection starts without one.
    var plot: Plot?

    init(kind: Kind, check: Check? = nil, caution: String? = nil, confirmedIndependent: Bool = false) {
        self.kind = kind
        self.check = check
        self.caution = caution
        self.confirmedIndependent = confirmedIndependent
    }

    /// Windows 5.4.11 (ScriptAIPane.WorksheetAnalysis.cs SeveralMeasurementColumns): the Help's two comparisons, and this
    /// card, are for two sets of measurements. With this many columns of measurements selected, or more, the card does
    /// not apply (Iain, 20 December 2026: four selected columns of matched measurements were given the paired t test).
    static let severalMeasurementColumns = 3
    /// What the card's tool tells the assistant of such a selection (Windows TwoColumnsOnly). It says only that the
    /// selection is not two columns: with the workbook unshared the assistant is told nothing else of the selection.
    static func twoColumnsOnly(_ notDone: String) -> String {
        notDone + ", and the current selection is not two columns. "
            + "If the user is comparing more than two groups or more than two sets of matched measurements, recommend a method for them all and stage it. "
            + "If they want to compare two, ask them to select those two columns first."
    }
    /// What goes with a comparison's answers that StatsDirect handed to the assistant in place of the card (Windows
    /// SelectionNotTwoColumns), as the reference's selectionNote.
    static let selectionNotTwoColumns = "StatsDirect's card for two sets of measurements was not shown, because the current selection is not two columns. "
        + "If the user is comparing more than two groups or more than two sets of matched measurements, recommend a method for them all. "
        + "If they want to compare two, ask them to select those two columns first."
    /// The methods that compare two columns of measurements (Windows ScriptAIPane.cs, the staging tool's check). Windows
    /// refuses to stage one of them on three or more columns of measurements and tells the assistant. The Mac's assistant
    /// stages nothing: it names methods, and the user chooses one from the reply. So the Mac refuses that choice, and
    /// tells the user, in the card's words.
    static let twoColumnMethods: Set<String> = ["TPaired", "TUnpaired", "ZUnpaired", "Wilcoxon", "MannWhitney", "Smirnov", "VarianceRatio"]
    /// What the card says when one of its branches is chosen for a selection it does not compare (Windows 5.4.11 and
    /// 5.4.12, SeveralColumnsFeedback): three or more columns of measurements, counted on this Mac; or, where the cells
    /// may not be read for the card (Google Gemini without the workbook's data), a selection whose address is not one
    /// or two columns. Nil for a selection the card may compare.
    static let notTwoColumnsUnread = "This card compares two sets of measurements. Select the two columns to compare, or type your question below."
    static func severalColumnsFeedback(count: Int, span: Int?, paired: Bool, mayCheck: Bool) -> String? {
        guard mayCheck else {
            let wide = span.map { $0 >= severalMeasurementColumns } ?? true
            return wide ? notTwoColumnsUnread : nil
        }
        guard count >= severalMeasurementColumns else { return nil }
        let sets = paired ? "sets of matched measurements" : "groups"
        let first = "\(count) columns of measurements are selected. This card compares two \(sets): select the two columns to compare. "
        return first + "To compare all \(count), type your question below."
    }
    static func twoColumnMethodNotice(_ columns: Int) -> String {
        "\(columns) columns of measurements are selected. This method compares two: select the two columns to compare. "
            + "To compare all \(columns), type your question below."
    }

    static let tool = "statsdirect_choose_worksheet_t_test"
    /// Windows' guidance-only answer to any refusal of the card's tool (ChatGPTTutor.cs:369), which says nothing about the workbook.
    static let questionOnlyRefusal = "The analysis proposal could not be staged."
    static var definition: [String: Any] {
        TutorTools.tool(tool, "Open the Help decision tree for a quantitative comparison of two groups or two sets of measurements. It is not for more than two. Omit design when the study design is unclear. Use paired for matched pairs and independent for two independent samples. The card considers the relevant counts and distributions locally. This tool shares no diagnostic data and runs no analysis.",
                        ["design": ["type": "string", "enum": ["paired", "independent"]]])
    }

    /// Windows' aria label for the card, which the pane's choices take while it is shown.
    var accessibilityLabel: String {
        switch kind {
        case .choose: return "Study design"
        case .paired: return "Paired interval measurements"
        case .independent: return "Independent interval measurements"
        }
    }

    var question: String? { kind == .choose ? "Were these measurements taken from the same people or units?" : nil }

    var pairingQuestion: String? {
        guard kind == .independent, !confirmedIndependent, let count = check?.equalSampleCount else { return nil }
        return "Both columns hold \(count) observation\(count == 1 ? "" : "s"). Are you sure these are independent groups and not paired measurements on the same people or units?"
    }

    /// Results precede the choice. Equal-size samples first ask whether the comparison is paired.
    var lines: [String] {
        guard let check else { return [] }
        var lines = check.diagnostics
        if !check.sizeKnown && lines.isEmpty {
            lines.append(kind == .paired ? "How many complete pairs are there?" : "How many observations are there in each group?")
        }
        if pairingQuestion == nil, check.recommendation == nil {
            if let normality = check.normality { lines.append(normality) }
            lines.append("Select one:")
        }
        return lines
    }

    /// Windows' canPlot (5.3.43): a paired card that has counted at least one complete pair can plot their differences.
    var canPlot: Bool { kind == .paired && (check?.pairCount ?? 0) > 0 }

    /// As on Windows since 5.3.43, a paired card that can plot offers the plot itself in place of the advice to look at one,
    /// and a paired card that counted no pairs says nothing about plots.
    var plotAdvice: String? {
        guard let check, pairingQuestion == nil else { return nil }
        if kind == .paired, canPlot || !check.diagnostics.isEmpty { return nil }
        if check.diagnostics.isEmpty { return "Look at plots of the data before you choose." }
        return "Also look at plots of the data."
    }

    /// Offer only choices that fit the counts. Non-normal inference remains available for large samples.
    var buttons: [(choice: String, title: String)] {
        guard kind != .choose else { return [("paired", "Same people or units"), ("independent", "Separate groups")] }
        guard let check else { return [] }
        if pairingQuestion != nil { return [("check", "Yes, independent groups"), ("paired", "No, they are paired")] }
        let paired = kind == .paired
        var buttons: [(choice: String, title: String)] = []
        // Windows draws the plot's button first, and renames it while the plot is shown.
        if canPlot { buttons.append(("plot", plot == nil ? "Plot paired differences" : "Hide paired differences")) }
        if check.canCheck { buttons.append(("check", paired ? "Check selected pairs" : "Check two sample columns")) }
        if check.largeSample != false { buttons.append(("large", "Large sample (n > 100)")) }
        if check.largeSample != true {
            buttons.append(("normal", "Small to medium sample from a normal distribution"))
            buttons.append(("non-normal", "Small to medium sample from a non-normal distribution"))
        } else {
            buttons.append(("non-normal", paired ? "Non-normal differences" : "Non-normal distributions within groups"))
        }
        buttons.append(("back", "Change design"))
        return buttons.map { $0.choice == check.suggestedBranch ? (choice: $0.choice, title: "Suggested · " + $0.title) : $0 }
    }

    static let branches = ["large", "normal", "non-normal"]

    /// The record the conversation keeps after Continue to analysis (Windows DecisionRecord, ScriptAIPane.WorksheetAnalysis.cs,
    /// 5.3.43): the method, the worksheet and the selection at Continue and, after a sample card, its counts and the reason
    /// for the branch. As on Windows, the card's own verdict leads the reason when the branch is the suggested one or the
    /// card suggested none. `card` and `branch`: the sample card the method was chosen on, when there was one.
    static func decisionRecord(method: String, worksheet: String, selection: String,
                               card: WorksheetAIDistribution?, branch: String?) -> [String: String] {
        var place = worksheet + " · " + selection.replacingOccurrences(of: "$", with: "")
        var reason = branch.flatMap { card?.check?.advice[$0] }
        if let card, let check = card.check {
            if card.kind == .paired, let pairs = check.pairCount {
                place += pairs == 1 ? " · 1 complete pair" : " · \(pairs) complete pairs"
                if let verdict = check.recommendation, check.suggestedBranch == branch || check.suggestedBranch == nil {
                    reason = verdict + (reason.map { " " + $0 } ?? "")
                }
            } else if card.kind == .independent, let sizes = check.groupSizes {
                place += " · Group sizes \(sizes.first) and \(sizes.second)"
            }
        }
        var record = ["method": method, "selection": place]
        if let reason, !reason.isEmpty { record["reason"] = reason }
        return record
    }
}

/// A button that can wrap its title to the width it is given instead of widening the pane, as the buttons of Windows' page
/// wrap: a distribution card's choices, and the methods a reply names.
class WorksheetAIWrappingButton: NSButton {
    var wrapsTitle = false {
        didSet {
            guard wrapsTitle else { return }
            if !(self is WorksheetAIWrappingCheckbox) { bezelStyle = .flexiblePush }
            cell?.wraps = true
            cell?.lineBreakMode = .byWordWrapping
            setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        }
    }

    var availableTitleWidth: CGFloat = 0 {
        didSet {
            if availableTitleWidth != oldValue { invalidateIntrinsicContentSize() }
        }
    }

    override var intrinsicContentSize: NSSize {
        let natural = super.intrinsicContentSize
        // Measure against the pane's width. Using the button's frame here would feed a layout result back into Auto Layout.
        guard wrapsTitle, let cell, availableTitleWidth > 0, availableTitleWidth < natural.width else { return natural }
        let available = NSRect(x: 0, y: 0, width: availableTitleWidth, height: natural.height)
        let cellWidth = frame(forAlignmentRect: available).width
        let needed = cell.cellSize(forBounds: NSRect(x: 0, y: 0, width: cellWidth, height: 10_000))
        let alignmentHeight = alignmentRect(forFrame: CGRect(origin: .zero, size: needed)).height
        return NSSize(width: natural.width, height: max(natural.height, alignmentHeight))
    }
}

/// A check box whose title wraps to the pane's width: the sharing panel's confirmations are sentences, and the first names
/// the workbook.
final class WorksheetAIWrappingCheckbox: WorksheetAIWrappingButton {}

/// An answer button on the clarification or distribution card. It belongs to the card it was drawn for: a selection
/// change, an edit or a new card retires the token, so a click that arrives late is refused rather than sent.
final class WorksheetAIChoiceButton: WorksheetAIWrappingButton {
    var token = ""
    var choice = ""
    /// Set on the paired card's plot button: whether its plot is shown.
    var expanded: Bool?
}

/// The paired card's plot among the pane's own controls: its description in words, which the conversation page replaces
/// with the drawing (inlineActions).
final class WorksheetAIPlotLabel: NSTextField {
    var plot: WorksheetAIDistribution.Plot?
}

/// The pane's content in its scroll view, flipped so that it starts at the top however much of it the pane shows.
@MainActor private final class WorksheetAIPaneContent: NSView {
    override var isFlipped: Bool { true }
}

/// Worksheet conversations and consent are scoped to a document ID. A running
/// request owns its original conversation even while the user changes tabs.
@MainActor final class WorksheetAIPane: NSObject {
    private final class Conversation {
        var generation = UUID().uuidString
        var messages: [[String: String]] = []
        var draft = ""
        // Welcome shortcuts retire once chat starts. A cancelled or refused local choice can offer a retry.
        var showsMethodChoices = true
        var usedMethodReply: String?
        // Turning the workbook's sharing off, or clearing its confirmation, forgets the reports the user allowed.
        var share = false { didSet { if !share { forgetReports() } } }
        var confirmed = false {
            didSet {
                if oldValue && !confirmed { binding.keepHistoryLocal(through:messages.count) }
                if !confirmed { forgetReports() }
            }
        }
        /// The reports whose analysis results the user has said AI Assist may read, by document ID. A new conversation
        /// starts without any, so that StatsDirect asks again.
        var reportsAllowed: Set<String> = []
        /// The allowed report the assistant last read in this conversation (set when the report tool returns results,
        /// as on Windows): its analysis gives later questions from the worksheet's own tab their program lines
        /// (AIQuestionNotes) while it stays open and allowed.
        var reportForNotes: String?
        var conversationKey = UUID()
        func forgetReports() { reportsAllowed.removeAll(); reportForNotes = nil; conversationKey = UUID() }
        var sendCurrentQuestionOnly = false
        var hasSharedWorkbook = false
        /// The draft a Quick answers item put in the box, while it stands (Windows QuickDraft).
        var quickDraft: String?
        var clarificationAnswers = WorksheetAIClarification.Answers()
        var awaitsMethodDetail = false
        /// StatsDirect asked for the study in the user's own words after I'm not sure on the investigation card, and the
        /// description has not been answered yet. What the user types next continues the method selection (Windows
        /// ScriptAIPane.cs, AwaitsStudyDescription).
        var awaitsStudyDescription = false
        var mayAutoShareExample = true
        /// The bundled example was approved by the app for this conversation.
        var exampleShared = false
        /// The account this conversation's history went to (Use my AI).
        var binding = AIRecipientBinding()

        var scope: ChatGPTTutor.WorksheetScope {
            if confirmed { return .workbook }
            return sendCurrentQuestionOnly || hasSharedWorkbook ? .questionOnly : .conversation
        }
    }
    /// What one question staged through its tools, one card at most, as on Windows; shown only if its reply completes.
    private final class RequestState {
        var clarification: WorksheetAIClarification?
        var distribution: WorksheetAIDistribution.Kind?
        var requestedWorksheetData = false
        var declinedRedundantCard = false
        var waiting: Bool { clarification != nil || distribution != nil }
        /// The report the assistant asked to read before the user had allowed it: the turn ends on StatsDirect's question.
        var reportToAsk: (document: Document, revision: Int)?
    }
    /// The distribution card a method offer was chosen from: the branch, the selection the card was read for and the
    /// token it was drawn with. Change sample choice returns to it; any other end of the offer retires it.
    private struct OfferOrigin {
        let card: WorksheetAIDistribution
        let workbookID: String
        let fingerprint: String
        let token: String
        let branch: String
    }
    /// A distribution card's reading of the live selection, or the text to show the user instead.
    private enum CardRead {
        case read(WorksheetAIDistribution.Check, fingerprint: String?, caution: String?)
        case refused(String)
    }

    static let guidanceQuestion = "Help me choose a statistical method."
    static let stoppedBeforeText = "[Reply stopped before any text.]"
    /// A question that came back unsent while the box already held the user's next draft stays readable in its own
    /// conversation, under Windows' words, and goes with no later question (Windows 5.4.13). The row is rebuilt without any
    /// sharing label, pending delivery, R binding or permission from the attempted send.
    static func unsentQuestion(_ question: String, id: String) -> [String: String] {
        ["id": id, "role": "user", "text": unsentDraft + question, "localOnly": "true"]
    }
    /// Windows' texts around the question about a report (ScriptAIPane.WorksheetAnalysis.cs:267-268).
    static let reportNotReadReply = "I have not read the report."
    static let continueQuestion = "Continue to analysis."
    /// What the conversation says once Continue has opened a method. Windows' reply with the Mac's place for the setup: a tab.
    /// What takes that reply's place once the analysis has run (Windows CompletedNotice). The report is not named: the
    /// conversation is sent with later questions, and a report's title stays on this Mac.
    static func analysisRanReply(_ method: String, offerFollows: Bool) -> String {
        "The \(method) analysis has run. Its results are in the report." + (offerFollows ? "" : " Ask here if you would like help with them.")
    }
    static func guideOpenedReply(_ method: String) -> String {
        "The \(method) guide is open in a tab of its own. Choose its variables there. Come back to this worksheet to ask for help with it."
    }
    static func analysisOpenedReply(_ method: String) -> String {
        "The \(method) setup is open in its own tab. Check its options and choose Run. StatsDirect asks for any other data or settings it needs. Ask here if you would like help with the result."
    }
    static let worksheetReadBeforeReportNote = "I have read the worksheet cells listed under Data used."
    static let noReply = "[No reply was received.]"

    unowned let viewer: Viewer
    let view = NSView()
    let transcript: AIConversationView
    let input = AIComposerInput()
    /// Windows' wording (ScriptAIPane.cs, the worksheet pane): the workbook's name follows in plain parentheses (updateControls).
    static let shareTitle = "Share open workbook data with ChatGPT"
    let share = WorksheetAIWrappingCheckbox(checkboxWithTitle: WorksheetAIPane.shareTitle, target: nil, action: nil)
    let confirm = WorksheetAIWrappingCheckbox(checkboxWithTitle: "This workbook contains no information that identifies people.", target: nil, action: nil)
    let questionOnly = WorksheetAIWrappingCheckbox(checkboxWithTitle: "Send only the current question", target: nil, action: nil)
    let sendButton = AIFocusNoteButton(title: "Send", target: nil, action: nil)
    let stopButton = NSButton(title: "Stop", target: nil, action: nil)
    let replyActivity = AIReplyActivity()
    let selectionLabel = NSTextField(wrappingLabelWithString: "")
    let chooseMethod = NSButton(title: "Browse methods", target: nil, action: nil)
    let helpChoose = NSButton(title: "Help me choose a method", target: nil, action: nil)
    let guidance = NSStackView()
    private let compareRow = NSStackView()
    private let clarifyBox = NSStackView()
    private let distributionBox = NSStackView()
    private let connection = AIFocusNoteButton(title: AIConnectionText.useMyAI, target: nil, action: nil)
    private let workbookLabel = NSTextField(labelWithString: "")
    private let newConversationItem = NSMenuItem(title: "New conversation", action: nil, keyEquivalent: "")
    private let browseItem = NSMenuItem(title: "Browse methods", action: nil, keyEquivalent: "")
    private let accountItem = NSMenuItem(title: "AI Options…", action: nil, keyEquivalent: "")
    // Microsoft Copilot's routine answers on this computer, and its requests since launch (Windows 5.4.12).
    private let quickItem = NSMenuItem(title: "Quick answers on this computer", action: nil, keyEquivalent: "")
    private let copilotDraftItem = NSMenuItem(title: "Prepare draft for Copilot", action: nil, keyEquivalent: "")
    private let copilotUsageItem = NSMenuItem(title: "", action: nil, keyEquivalent: "")
    private let reportItem = NSMenuItem(title: AnswerReport.command, action: nil, keyEquivalent: "")
    /// Under a question that stayed here: "On this computer · Nothing sent to Copilot", or to Claude or Gemini.
    static func localContext(_ provider: AIProvider) -> String {
        "On this computer · Nothing sent to " + WorksheetEconomy.localProvider(provider)
    }
    /// The first line of a question that was stopped before it went, kept beside the draft typed since (Windows 5.4.13).
    static let unsentDraft = "Unsent draft\n"
    /// The mark of a question Microsoft Copilot did not answer (see ApprovedAIContext.unansweredAttempt).
    static let unansweredAttempt = ApprovedAIContext.unansweredAttempt
    let sharingButton = WorksheetAIWrappingButton(title: "Workbook not shared", target: nil, action: nil)
    private let sharingPanel = NSStackView()
    private static let sharingWarningText = "Remove names, IDs and anything else that could identify someone before sharing."
    private let sharingWarning = NSTextField(wrappingLabelWithString: WorksheetAIPane.sharingWarningText)
    private let conversationHint = NSTextField(wrappingLabelWithString: "")
    private let notice = NSTextField(wrappingLabelWithString: "")
    private let methods = NSStackView()
    private let horizontalInset: CGFloat = 10
    private var availableChoiceWidth: CGFloat = 0
    private let offerLabel = NSTextField(wrappingLabelWithString: "")
    private let offerDetails = NSTextField(wrappingLabelWithString: "")
    private let proceed = NSButton(title: "Continue", target: nil, action: nil)
    private let changeSample = NSButton(title: "Change sample choice", target: nil, action: nil)
    private let changeDesign = NSButton(title: "Change design", target: nil, action: nil)
    private let offerPanel = NSStackView()
    private let paneStack = NSStackView()
    private var nativeActionWidths: [NSLayoutConstraint] = []
    private var nativeActionFallback = false
    private var inlineButtons: [String: (token: String, button: NSButton)] = [:]
    private var conversations: [String: Conversation] = [:]
    private(set) var workbookID: String?
    private var pendingWorkbookID: String?
    private var requestID: UUID?
    private var task: Task<Void, Never>?
    private var stopRequested = false
    private var partial = ""
    /// The model writing the reply now in progress, as ChatGPT named it when the reply began: a stopped reply keeps it.
    private var answeringModel = ""
    private(set) var offer: WorksheetAIAnalysisOffer?
    private var offerTask: Task<Void, Never>?
    /// The offer whose Continue is waiting for the page: a second press meanwhile is dropped, as Windows' Continue retires the
    /// card's token before it opens the method (ScriptAIPane.WorksheetAnalysis.cs:393-397).
    private var continuing: String?
    /// The clarification shown at the end of the conversation, and the workbook whose conversation asked it.
    private(set) var clarification: (card: WorksheetAIClarification, workbookID: String)?
    /// The analysis that Continue opened, until it has run (Windows OpenedAnalysis): its tab, the conversation and the
    /// reply that says its setup is open.
    private var openedAnalysis: (operationID: String, chat: Conversation, workbookID: String, method: String, noticeID: String)?
    /// The distribution card shown in the conversation, and its workbook. An interval card is drawn once the
    /// selection has been read for it.
    private(set) var distribution: (card: WorksheetAIDistribution, workbookID: String)?
    private var offerOrigin: OfferOrigin?
    /// Set when a choice on the distribution card, Change sample choice, Change design, Continue or Cancel is taken with the
    /// keyboard focus on it: whatever is drawn in its place (the next card once it has been read, the method offer, the card
    /// again, the study-design question, or the general choices) takes the focus on its first button, as Windows' page moves it
    /// (Learning/conversation.mjs:112, :227). Cleared once that is drawn, when a question is sent, or when the choice is
    /// refused and what held the focus stays (inFront).
    private var cardFocus = false { didSet { if !cardFocus { offerFocusMovedTo = nil } } }
    /// Where AppKit put the keyboard focus that was on the offer when the pane hid the offer to pass that focus on: the next
    /// control of the pane's key view chain (linkKeyViews), or the window. Focus still there is the card's to pass on.
    private weak var offerFocusMovedTo: NSResponder?
    /// What the choices below the conversation showed when last drawn, so that a card, question or choices drawn in their place
    /// is scrolled into view (reveal) and the same card drawn again with a new token is not.
    private var drawnGuidance = ""
    /// What a pane too short for its controls scrolls into view once the drawing in hand has been laid out (reveal).
    private weak var revealTarget: NSView?
    /// The token every answer button of the current card carries.
    private(set) var guidanceToken = UUID().uuidString
    /// The exact selection, sheet and revisions the current token was issued for (worksheetAISelection, as JSON). A click
    /// is accepted only while the live grid still matches it; until it has been read, clicks are refused.
    private(set) var guidanceFingerprint: String?
    private var renderedEmpty = false
    private var renderedStarters = false
    private var checkingAccountOnOpen = false
    private var expanded = false
    private(set) var visible = false
    private var width: CGFloat = 460

    private var conversation: Conversation? { workbookID.flatMap { conversations[$0] } }
    /// The shown conversation's generation, which each click on its page carries.
    var conversationGeneration: String? { conversation?.generation }
    var conversationMessages: [[String: String]] { conversation?.messages ?? [] }
    private var workbook: Document? { viewer.documents.first { $0.id == workbookID && $0.kind == "grid" } }
    var isBusy: Bool { task != nil }
    var isFocused: Bool {
        visible && (viewer.window.firstResponder as? NSView)?.isDescendant(of: view) == true
    }
    /// Whether the keyboard focus is where a card left it: on its choices or the offer, on the window itself once the focused
    /// button has gone with what it was on, or where AppKit moved it as the pane hid the offer that held it. Focus the user has
    /// since put elsewhere is not taken back.
    private var focusLeftOnCard: Bool {
        guard let responder = viewer.window.firstResponder, responder !== viewer.window, responder !== offerFocusMovedTo else { return true }
        return (responder as? NSView).map { $0.isDescendant(of: guidance) || $0.isDescendant(of: offerPanel) } ?? false
    }

    init(viewer: Viewer) {
        self.viewer = viewer
        transcript = AIConversationView(root: viewer.root)
        super.init()

        let label = NSTextField(labelWithString: "AI Assist")
        label.font = .systemFont(ofSize: NSFont.systemFontSize, weight: .semibold)
        let close = NSButton(title: "Close", target: self, action: #selector(hide))
        let more = NSPopUpButton(frame: .zero, pullsDown: true)
        more.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-more")
        more.setAccessibilityLabel("More AI Assist options")
        more.addItem(withTitle: "More")
        more.menu?.autoenablesItems = false
        newConversationItem.target = self
        newConversationItem.action = #selector(newConversation)
        browseItem.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-browse-methods")
        browseItem.target = self
        browseItem.action = #selector(browseMethods)
        accountItem.target = self
        accountItem.action = #selector(openAIOptions)
        more.menu?.addItem(newConversationItem)
        more.menu?.addItem(browseItem)
        more.menu?.addItem(accountItem)
        let quick = NSMenu()
        quick.autoenablesItems = false
        for (index, draft) in ([WorksheetEconomy.summaryDraft, WorksheetEconomy.resultDraft] + WorksheetEconomy.termDrafts).enumerated() {
            if index == 2 { quick.addItem(.separator()) }
            let item = NSMenuItem(title: draft.title, action: #selector(useQuickDraft(_:)), keyEquivalent: "")
            item.target = self
            item.representedObject = draft.question
            quick.addItem(item)
        }
        quickItem.identifier = NSUserInterfaceItemIdentifier("copilot-quick")
        quickItem.submenu = quick
        copilotDraftItem.identifier = NSUserInterfaceItemIdentifier("copilot-draft")
        copilotDraftItem.target = self
        copilotDraftItem.action = #selector(prepareCopilotDraft)
        copilotDraftItem.toolTip = WorksheetEconomy.draftHelp
        copilotUsageItem.identifier = NSUserInterfaceItemIdentifier("copilot-usage")
        copilotUsageItem.isEnabled = false
        reportItem.identifier = NSUserInterfaceItemIdentifier("report-answer")
        reportItem.target = self
        reportItem.action = #selector(reportAnswer)
        for item in [quickItem, copilotDraftItem, copilotUsageItem, reportItem] { more.menu?.addItem(item) }
        transcript.reportAnswer = { [weak self] in
            guard let self, self.hasAIAnswer else { return nil }
            return { [weak self] in self?.reportAnswer() }
        }
        more.menu?.delegate = self
        input.changed = { [weak self] in self?.draftEdited() }
        let headerBar = NSStackView(views: [label, workbookLabel, NSView(), more, close])
        headerBar.spacing = 6
        label.setContentHuggingPriority(.required, for: .horizontal)
        label.setContentCompressionResistancePriority(.required, for: .horizontal)
        workbookLabel.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-workbook")
        workbookLabel.lineBreakMode = .byTruncatingTail
        workbookLabel.setContentHuggingPriority(.required, for: .horizontal)
        workbookLabel.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        selectionLabel.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-selection")
        selectionLabel.font = .systemFont(ofSize: NSFont.smallSystemFontSize)
        selectionLabel.textColor = .secondaryLabelColor
        selectionLabel.lineBreakMode = .byTruncatingTail
        selectionLabel.maximumNumberOfLines = 1
        selectionLabel.isHidden = true
        let header = NSStackView(views: [headerBar, selectionLabel])
        header.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-header")
        header.orientation = .vertical
        header.alignment = .leading
        header.spacing = 5
        header.detachesHiddenViews = true
        header.translatesAutoresizingMaskIntoConstraints = false
        sharingWarning.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-sharing-warning")
        for box in [share, confirm, questionOnly] { box.wrapsTitle = true }
        sharingWarning.font = .systemFont(ofSize: NSFont.smallSystemFontSize)
        for control in [sharingWarning, share, confirm, questionOnly, conversationHint] { sharingPanel.addArrangedSubview(control) }
        sharingPanel.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-sharing-options")
        sharingButton.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-sharing-state")
        sharingButton.wrapsTitle = true
        sharingButton.imagePosition = .imageTrailing
        sharingPanel.orientation = .vertical
        sharingPanel.alignment = .leading
        sharingPanel.spacing = 5
        sharingPanel.detachesHiddenViews = true

        let composer = NSScrollView()
        composer.hasVerticalScroller = true
        composer.borderType = .bezelBorder
        composer.documentView = input
        input.isRichText = false
        input.importsGraphics = false
        input.font = .systemFont(ofSize: 13)
        input.textContainerInset = NSSize(width: 5, height: 5)
        input.isVerticallyResizable = true
        input.autoresizingMask = [.width]
        input.textContainer?.widthTracksTextView = true
        let replyLabel = NSTextField(labelWithString: "Your reply")
        replyLabel.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-reply-label")
        replyLabel.font = .systemFont(ofSize: NSFont.smallSystemFontSize)
        input.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-reply-field")
        input.setAccessibilityLabel(replyLabel.stringValue)
        input.send = { [weak self] in self?.send() }
        replyActivity.label.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-reply-activity")
        stopButton.controlSize = .small
        let replyHeading = NSStackView(views: [replyLabel, NSView(), stopButton, replyActivity])
        replyHeading.spacing = 6
        replyHeading.detachesHiddenViews = true
        // Use the space above and below the reply label for Stop, keeping the original conversation height.
        replyHeading.heightAnchor.constraint(greaterThanOrEqualToConstant: stopButton.intrinsicContentSize.height).isActive = true
        // Keep Stop in place when the status changes to the shorter “Stopping…”.
        let statusWidth = replyActivity.label.widthAnchor.constraint(greaterThanOrEqualToConstant: replyActivity.label.intrinsicContentSize.width)
        statusWidth.priority = .defaultHigh
        statusWidth.isActive = true
        let actions = NSStackView(views: [sendButton, connection, sharingButton])
        actions.spacing = 6
        actions.detachesHiddenViews = true
        proceed.target = self; proceed.action = #selector(continueAnalysis)
        let cancel = NSButton(title: "Cancel", target: self, action: #selector(cancelOffer))
        cancel.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-cancel")
        proceed.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-continue")
        offerLabel.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-confirmation")
        // A method chosen on a distribution card also shows the card's check and Windows' advice for the branch, with the
        // way back to the card on a row of its own, so a narrow dock is not widened. A paired or unpaired t test offered
        // otherwise has Windows' way back to the study-design question there instead (Learning/conversation.mjs:221-222).
        offerDetails.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-offer-details")
        changeSample.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-change-sample")
        changeSample.target = self; changeSample.action = #selector(changeSampleChoice)
        changeDesign.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-change-design")
        changeDesign.target = self; changeDesign.action = #selector(changeDesignChoice)
        let offerActions = NSStackView(views: [proceed, cancel])
        offerPanel.orientation = .vertical
        offerPanel.alignment = .leading
        offerPanel.spacing = 4
        offerPanel.detachesHiddenViews = true
        for part in [offerLabel, offerDetails, offerActions, changeSample, changeDesign] { offerPanel.addArrangedSubview(part) }
        offerLabel.widthAnchor.constraint(equalTo: offerPanel.widthAnchor).isActive = true
        offerDetails.widthAnchor.constraint(equalTo: offerPanel.widthAnchor).isActive = true
        offerPanel.isHidden = true
        // Windows' aria label for its confirmation of a method (Learning/conversation.mjs:122), as the choices carry the cards'.
        offerPanel.setAccessibilityElement(true)
        offerPanel.setAccessibilityRole(.group)
        offerPanel.setAccessibilityLabel("Proposed worksheet method")
        methods.orientation = .vertical
        methods.alignment = .leading
        methods.spacing = 3
        methods.detachesHiddenViews = true

        // These controls describe the worksheet actions. AppKit also presents them if the web transcript cannot load.
        helpChoose.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-help-choose")
        chooseMethod.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-choose-method")
        helpChoose.setAccessibilityHelp("Asks AI Assist to help choose a statistical method.")
        chooseMethod.setAccessibilityHelp("Lists the StatsDirect methods to choose from locally.")
        // Both method choices need their full title at the minimum pane width.
        for button in [helpChoose, chooseMethod] { compareRow.addArrangedSubview(button) }
        compareRow.orientation = .vertical
        compareRow.alignment = .leading
        compareRow.spacing = 4
        clarifyBox.orientation = .vertical
        clarifyBox.alignment = .leading
        clarifyBox.spacing = 3
        clarifyBox.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-clarification")
        distributionBox.orientation = .vertical
        distributionBox.alignment = .leading
        distributionBox.spacing = 3
        distributionBox.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-distribution")
        guidance.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-choices")
        guidance.orientation = .vertical
        // Each part fills the choices' width from their leading edge, as Windows' card fills the conversation, so a card's text
        // wraps however often the part is shown again. A stack view takes no .width alignment (it keeps none, and a part then took
        // its content's width at the trailing edge), so each part is given the width.
        guidance.alignment = .leading
        guidance.spacing = 4
        guidance.detachesHiddenViews = true
        for part in [compareRow, clarifyBox, distributionBox] {
            part.isHidden = true
            guidance.addArrangedSubview(part)
            part.widthAnchor.constraint(equalTo: guidance.widthAnchor).isActive = true
        }
        guidance.setAccessibilityElement(true)
        guidance.setAccessibilityRole(.group)
        guidance.setAccessibilityLabel("Suggested next steps")

        notice.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-notice")
        notice.font = .systemFont(ofSize: NSFont.smallSystemFontSize)
        notice.textColor = .secondaryLabelColor
        notice.isHidden = true
        let replyFooter = NSStackView(views: [notice, replyHeading, composer, actions])
        replyFooter.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-reply-footer")
        replyFooter.orientation = .vertical
        replyFooter.alignment = .leading
        replyFooter.spacing = 5
        replyFooter.setCustomSpacing(2, after: replyHeading)
        replyFooter.detachesHiddenViews = true
        replyFooter.translatesAutoresizingMaskIntoConstraints = false

        conversationHint.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-conversation-hint")
        conversationHint.font = notice.font
        conversationHint.textColor = .secondaryLabelColor
        let history = transcript.view
        let stack = paneStack
        // R code is opened from its own buttons under Suggested R code in the conversation, as on Windows, whose row of code
        // buttons below the conversation is hidden for a worksheet (ScriptAIPane.cs, replyCodeActions). Iain, 4 December 2026.
        for part in [sharingPanel, history] {
            stack.addArrangedSubview(part)
        }
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 7
        stack.detachesHiddenViews = true
        stack.translatesAutoresizingMaskIntoConstraints = false
        // The conversation and its controls can scroll at minimum window height. The reply stays visible below them.
        let scroller = NSScrollView()
        scroller.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-body")
        scroller.hasVerticalScroller = true
        // Reserve space for a legacy scrollbar as the card grows. Overlay scrollbars still hide normally.
        scroller.autohidesScrollers = false
        scroller.drawsBackground = false
        scroller.translatesAutoresizingMaskIntoConstraints = false
        let content = WorksheetAIPaneContent()
        content.translatesAutoresizingMaskIntoConstraints = false
        content.addSubview(stack)
        content.postsFrameChangedNotifications = true
        NotificationCenter.default.addObserver(self, selector: #selector(contentWidthChanged(_:)),
                                               name: NSView.frameDidChangeNotification, object: content)
        scroller.documentView = content
        view.addSubview(header)
        view.addSubview(scroller)
        view.addSubview(replyFooter)
        for item in [headerBar, selectionLabel] {
            item.widthAnchor.constraint(equalTo: header.widthAnchor).isActive = true
        }
        for item in [sharingPanel, history] {
            item.widthAnchor.constraint(equalTo: stack.widthAnchor).isActive = true
        }
        for item in [notice, replyHeading, composer] {
            item.widthAnchor.constraint(equalTo: replyFooter.widthAnchor).isActive = true
        }
        actions.widthAnchor.constraint(lessThanOrEqualTo: replyFooter.widthAnchor).isActive = true
        for item in [sharingWarning, conversationHint] {
            item.widthAnchor.constraint(equalTo: sharingPanel.widthAnchor).isActive = true
        }
        let clip = scroller.contentView
        let fill = content.heightAnchor.constraint(equalTo: clip.heightAnchor)
        fill.priority = NSLayoutConstraint.Priority(rawValue: NSLayoutConstraint.Priority.defaultLow.rawValue + 1)
        NotificationCenter.default.addObserver(self, selector: #selector(keepNarrowest), name: NSSplitView.didResizeSubviewsNotification,
                                               object: viewer.workspaceSplit)
        NSLayoutConstraint.activate([
            header.topAnchor.constraint(equalTo: view.topAnchor, constant: 8),
            header.leadingAnchor.constraint(equalTo: clip.leadingAnchor, constant: horizontalInset),
            header.trailingAnchor.constraint(equalTo: clip.trailingAnchor, constant: -horizontalInset),
            scroller.topAnchor.constraint(equalTo: header.bottomAnchor, constant: 6),
            scroller.bottomAnchor.constraint(equalTo: replyFooter.topAnchor, constant: -3),
            scroller.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            scroller.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            replyFooter.bottomAnchor.constraint(equalTo: view.bottomAnchor, constant: -8),
            replyFooter.leadingAnchor.constraint(equalTo: clip.leadingAnchor, constant: horizontalInset),
            replyFooter.trailingAnchor.constraint(equalTo: clip.trailingAnchor, constant: -horizontalInset),
            content.topAnchor.constraint(equalTo: clip.topAnchor),
            content.leadingAnchor.constraint(equalTo: clip.leadingAnchor),
            content.widthAnchor.constraint(equalTo: clip.widthAnchor),
            content.heightAnchor.constraint(greaterThanOrEqualTo: clip.heightAnchor),
            fill,
            stack.topAnchor.constraint(equalTo: content.topAnchor, constant: 8),
            stack.bottomAnchor.constraint(equalTo: content.bottomAnchor, constant: -8),
            stack.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: horizontalInset),
            stack.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -horizontalInset),
            composer.heightAnchor.constraint(equalToConstant: 68),
            history.heightAnchor.constraint(greaterThanOrEqualToConstant: 90)
        ])
        for item in [workbookLabel, selectionLabel, sharingWarning, offerLabel, offerDetails, conversationHint, notice] {
            item.setContentCompressionResistancePriority(.required, for: .vertical)
        }
        history.setContentHuggingPriority(.defaultLow, for: .vertical)
        connection.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-connection")
        connection.target = self; connection.action = #selector(connect)
        sharingButton.target = self; sharingButton.action = #selector(toggleSharingOptions)
        share.target = self; share.action = #selector(sharingChanged)
        confirm.target = self; confirm.action = #selector(sharingChanged)
        questionOnly.target = self; questionOnly.action = #selector(sharingChanged)
        sendButton.target = self; sendButton.action = #selector(send)
        stopButton.target = self; stopButton.action = #selector(stop)
        chooseMethod.target = self; chooseMethod.action = #selector(chooseLocalMethod)
        helpChoose.target = self; helpChoose.action = #selector(askForGuidance)
        transcript.openR = { [weak self] generation, message, block, shown, before in
            self?.openReply(generation, message, block, shown, before)
        }
        transcript.unmatched = { [weak self] generation in
            if let self, self.conversation?.generation == generation { self.showNotice(ConversationRScript.unmatchedNotice) }
        }
        transcript.copyCode = { [weak self] generation, message, code in
            self?.copyReply(generation, message, code) ?? false
        }
        transcript.worksheetStarter = { [weak self] generation, starter in
            self?.chooseWorkbookStarter(starter, generation: generation)
        }
        transcript.worksheetAction = { [weak self] generation, token, id in
            self?.chooseInlineAction(generation: generation, token: token, id: id)
        }
        transcript.worksheetDisplayFailed = { [weak self] failed in
            self?.setNativeActionFallback(failed)
        }
        updateControls()
    }

    func open(_ doc: Document) {
        guard doc.kind == "grid", !TutorPolicy.disabled else { return }
        viewer.scriptAI.hide()
        viewer.helpPane.hide()
        let reopened = !visible
        if !visible {
            visible = true
            viewer.workspaceSplit.addArrangedSubview(view)
            viewer.workspaceSplit.adjustSubviews()
            let split = viewer.workspaceSplit.bounds.width
            viewer.workspaceSplit.setPosition(max(320, split - width - viewer.workspaceSplit.dividerThickness), ofDividerAt: 0)
        }
        activeDocumentChanged(doc)
        // Hidden, the pane drew nothing for the page's reports, so shown again it draws its choices for the selection as it
        // now stands. Already shown, it keeps what it shows unless the page's state has changed (Windows' Open for the same
        // document keeps the card, ScriptAIPane.cs:182 and :217).
        if reopened { worksheetStateChanged(doc) }
        refreshWorksheetState(doc)
        viewer.window.makeFirstResponder(input)
        if reopened, canShowWorkbookStarters {
            reveal(transcript.view)
            transcript.revealWorksheetActions()
        }
        guard !checkingAccountOnOpen else { return }
        checkingAccountOnOpen = true
        updateControls()
        Task { @MainActor [weak self] in
            guard let self else { return }
            defer { checkingAccountOnOpen = false; updateControls() }
            guard !TutorPolicy.disabled else { return }
            do { try await viewer.aiService.refreshAccount() }
            catch { if visible { showNotice(error.localizedDescription) } }
        }
    }

    func activeDocumentChanged(_ doc: Document) {
        guard visible, doc.kind == "grid" else { return }
        if doc.id != workbookID { cancelAnalysis() }
        if isBusy {
            pendingWorkbookID = doc.id
            updateControls()
            return
        }
        select(doc.id)
    }

    private func select(_ id: String) {
        guard workbookID != id else { updateControls(); return }
        conversation?.draft = input.string
        conversation?.conversationKey = UUID()
        workbookID = id
        guidanceToken = UUID().uuidString
        guidanceFingerprint = nil
        cardFocus = false
        clarification = nil
        distribution = nil
        var opening = ""
        if conversations[id] == nil {
            let chat = Conversation()
            // The example workbook as distributed holds the published example data only, so its conversation starts with
            // sharing on and confirmed, as on Windows (ScriptAIPane.cs Open). A change to the workbook withdraws that
            // (reviewExampleSharing).
            if !TutorPolicy.disabled, viewer.documents.first(where: { $0.id == id })?.isDistributedExample == true {
                chat.share = true
                chat.confirmed = true
                chat.exampleShared = true
            }
            conversations[id] = chat
        }
        if reviewExampleSharing(announce: false) { opening = Self.exampleChangedNotice }
        input.string = conversation?.draft ?? ""
        expanded = conversation?.share == true && conversation?.confirmed != true
        showNotice(opening)
        if let doc = workbook, doc.aiWorksheet == nil { refreshWorksheetState(doc) }
        render()
    }

    func documentClosed(_ doc: Document) {
        conversations.removeValue(forKey: doc.id)
        if pendingWorkbookID == doc.id { pendingWorkbookID = nil }
        if clarification?.workbookID == doc.id { clarification = nil }
        if distribution?.workbookID == doc.id { distribution = nil }
        guard workbookID == doc.id else {
            if visible, doc.kind == "grid" { updateControls() }
            return
        }
        cancelAnalysis()
        if isBusy { stop() }
        workbookID = nil
        input.string = ""
        if let active = viewer.active, active !== doc, active.kind == "grid" { activeDocumentChanged(active) }
        else if !viewer.documents.contains(where: { $0.kind == "grid" }) { hide() }
        else { render() }
    }

    /// The grid page reported a new selection, an edit, a load, a sheet switch or a change of "First row has column
    /// names" (GridHost "aiWorksheet").
    static let publicExampleSharingTitle = "Sharing the public Example workbook"
    /// What a question or an answer that needs the assistant is told while sharing is ticked and not yet confirmed.
    static let confirmSharingFirst = "Check the workbook for person identifiers, then confirm before sending."
    static let exampleChangedNotice = "The example workbook has changed, so its sharing is off. Check its data and confirm sharing again."

    /// Ends the automatic sharing of an example workbook that is no longer as distributed, as Windows' ReviewExampleSharing
    /// does. Sharing it again then takes the user's own confirmation, as for any workbook. Returns whether the sharing of
    /// the conversation shown ended. While the pane is hidden that conversation waits: nothing is sent from a hidden pane,
    /// and shown again it says why its sharing is off.
    @discardableResult
    private func reviewExampleSharing(announce: Bool = true) -> Bool {
        var currentEnded = false
        for (id, chat) in conversations where chat.exampleShared {
            if viewer.documents.first(where: { $0.id == id })?.isDistributedExample == true { continue }
            let current = id == workbookID
            if current, !visible { continue }
            chat.mayAutoShareExample = false
            chat.exampleShared = false
            chat.share = false
            chat.confirmed = false
            guard current else { continue }
            currentEnded = true
            guard announce else { continue }
            stop()
            // Windows 5.4.11 (ClearWorksheetAnalysisForSharing): a card that waits for an answer and a proposed method stay
            // when an edit ends the example's automatic sharing. Only the question about reading a report goes (sharingChanged).
            if clarification?.card.reportID != nil { clarification = nil }
            expanded = false
            showNotice(Self.exampleChangedNotice)
            render()
        }
        return currentEnded
    }

    /// A workbook is known to be the distributed example only once its file has been checked, which is after AI Assist, if
    /// shown, has followed the new document and started its conversation. A conversation not yet used takes the example's
    /// sharing then.
    func exampleWorkbookOpened(_ doc: Document) {
        guard !TutorPolicy.disabled, doc.isDistributedExample, let chat = conversations[doc.id], chat.mayAutoShareExample,
              chat.messages.isEmpty, !chat.share, !chat.sendCurrentQuestionOnly else { return }
        chat.share = true
        chat.confirmed = true
        chat.exampleShared = true
        guard doc.id == workbookID else { return }
        expanded = false
        updateControls()
    }

    private static let visibilityNotice = "Visible rows or columns changed. Workbook sharing is off. Review the visible data before sharing again."

    /// Keep the transcript, local R inputs and draft. A new approval covers the
    /// new view alone, including for a workbook whose chat is not in front.
    func worksheetVisibilityChanged(_ doc: Document) {
        guard let chat = conversations[doc.id], chat.confirmed else { return }
        chat.mayAutoShareExample = false
        chat.exampleShared = false
        chat.share = false
        chat.confirmed = false // withdraw report permissions and retire shared history
        chat.clarificationAnswers = .init()
        chat.awaitsMethodDetail = false
        chat.awaitsStudyDescription = false
        guard doc.id == workbookID else { return }
        stop()
        clarification = nil
        distribution = nil
        cardFocus = false
        cancelAnalysis()
        expanded = false
        showNotice(Self.visibilityNotice)
        if visible { render() }
    }

    func worksheetStateChanged(_ doc: Document) {
        reviewExampleSharing()
        conversations[doc.id]?.conversationKey = UUID()
        guard visible, doc.id == workbookID else { return }
        // As on Windows (RefreshWorksheetContents), a workbook left without data ends the card or offer that waited for an answer.
        if !hasData(doc), !renderedEmpty, offer != nil || distribution != nil || clarification != nil {
            clarification = nil
            distribution = nil
            cancelAnalysis()
            showNotice("")
        }
        // A card belongs to the selection and contents it was drawn for: a late click on its previous buttons is
        // refused, and the card is drawn again with a new token (an interval card once it has been read again, unless
        // the live selection is still the one it was read for).
        issueGuidanceToken()
        // The conversation is drawn again only when the workbook becomes empty or stops being empty (its introduction
        // changes); a selection change redraws only the label and the choices.
        if !hasData(doc) != renderedEmpty { render() } else { renderGuidance(); updateControls() }
    }

    /// A new token for the current card, with the live selection it belongs to read from the grid. An interval card is
    /// read again, as Windows reads it on every selection or content change: only the newest reading is drawn, with a
    /// token of its own, so a click on the card as it stood before is refused. An interval card already read for the live
    /// selection stays as it is, with its token, its feedback and its confirmation of equal-sized independent groups (Windows
    /// WithCurrentWorksheetSelection, ScriptAIPane.WorksheetAnalysis.cs). `changed`: the caller knows the live
    /// selection is not the one the card was read for.
    private func issueGuidanceToken(changed: Bool = false) {
        if !changed, let doc = workbook, let shown = distribution, shown.workbookID == doc.id, shown.card.kind != .choose,
           shown.card.check != nil, guidanceFingerprint != nil {
            Task { @MainActor [weak self] in
                let live = await self?.selectionFingerprint(doc)
                // Compared with the reading the card shows by then: a check or a newer reading may have replaced it.
                guard let self, self.workbookID == doc.id, let shown = self.distribution, shown.workbookID == doc.id,
                      shown.card.kind != .choose, shown.card.check != nil, let read = self.guidanceFingerprint, live != read else { return }
                self.issueGuidanceToken(changed: true)
                self.renderGuidance()
            }
            return
        }
        let token = UUID().uuidString
        guidanceToken = token
        guidanceFingerprint = nil
        guard let doc = workbook else { return }
        if let shown = distribution, shown.workbookID == doc.id, shown.card.kind != .choose {
            let kind = shown.card.kind
            Task { @MainActor [weak self] in
                guard let read = await self?.readCard(doc, kind, confirm: false), let self, self.guidanceToken == token,
                      self.workbookID == doc.id, self.distribution?.workbookID == doc.id, self.distribution?.card.kind == kind else { return }
                switch read {
                case .read(let check, let fingerprint, let caution):
                    // A different selection clears feedback and any confirmation of equal-sized independent groups.
                    self.distribution = (WorksheetAIDistribution(kind: kind, check: check, caution: caution), doc.id)
                    self.guidanceToken = UUID().uuidString
                    self.guidanceFingerprint = fingerprint
                    self.renderGuidance()
                case .refused(let message):
                    // Not even an unread card could be drawn: the engine did not answer.
                    self.distribution = nil
                    self.render()
                    self.showNotice(message)
                }
            }
            return
        }
        guard clarification?.workbookID == doc.id || distribution?.workbookID == doc.id else { return }
        Task { @MainActor [weak self] in
            guard let self, let fingerprint = await self.selectionFingerprint(doc), self.guidanceToken == token else { return }
            self.guidanceFingerprint = fingerprint
        }
    }

    /// The grid's exact selection, with whole rows and columns as compact slices, its sheet and the workbook and sheet
    /// revisions, which every edit changes (Grid/ai-selection.mjs selectionFingerprint).
    private func selectionFingerprint(_ doc: Document) async -> String? {
        let web = doc.web
        let value = try? await web.evaluateJavaScript("window.statsDirectGrid.aiSelectionFingerprint()")
        guard doc.web === web, viewer.documents.contains(where: { $0 === doc }) else { return nil }
        return value as? String
    }

    /// An interval card's local check of the live selection (Windows ReadSelection): the page reads the two selected
    /// columns as an analysis of them would, with the click fingerprint of the same moment (Grid/measurement-columns.mjs),
    /// and the engine checks them. For the user's Check (`confirm`), a selection the page or the engine refuses comes
    /// back as its text, for the card; otherwise the card is drawn without a check, as Windows draws a selection it
    /// cannot read. Nil when the workbook has gone.
    /// Windows 5.4.12 (CanCheckWorksheetSelection): with Google Gemini a card checks cells on this computer only where Send
    /// would give Google those cells: the workbook shared and confirmed, more than a lone cell selected, and a block, or
    /// the whole worksheet in view, that can be sent. With any other assistant a card may always check.
    private func mayCheckSelection(_ doc: Document) async -> Bool {
        guard viewer.aiService.provider == .gemini else { return true }
        guard !TutorPolicy.disabled, doc === workbook, conversation?.scope == .workbook, doc.aiWorksheet?.singleCell == false else { return false }
        let area = (try? await doc.web.callAsyncJavaScript(
            "return window.statsDirectGrid?.copilotSelection ? window.statsDirectGrid.copilotSelection() : null",
            arguments: [:], in: nil, contentWorld: .page)) as? [String: Any]
        guard let area, viewer.aiService.provider == .gemini, conversation?.scope == .workbook else { return false }
        return area["blocked"] == nil && area["empty"] as? Bool != true
    }

    private func readCard(_ doc: Document, _ kind: WorksheetAIDistribution.Kind, confirm: Bool) async -> CardRead? {
        let paired = kind == .paired, web = doc.web
        if !(await mayCheckSelection(doc)) {
            // No cell is read: the card asks for the sample size and distribution, and offers no check.
            let fingerprint = await selectionFingerprint(doc)
            guard !confirm, doc.web === web, viewer.documents.contains(where: { $0 === doc }) else { return nil }
            guard let check = try? await measurementCheck(kind, read: nil, checks: false) else {
                return .refused("The worksheet could not be read. Try again.")
            }
            return .read(check, fingerprint: fingerprint, caution: nil)
        }
        let page = (try? await web.callAsyncJavaScript(
            "return window.statsDirectGrid?.aiMeasurementColumns ? await window.statsDirectGrid.aiMeasurementColumns(design) : null",
            arguments: ["design": paired ? "paired" : "independent"], in: nil, contentWorld: .page)) as? [String: Any]
        // The paired differences' snapshot file is the engine's to read once; it is forgotten however the check ends.
        let snapshot = (page?["snapshot"] as? [String: Any])?["id"] as? String
        defer { if let snapshot { SnapshotStore.shared.forget(snapshot) } }
        guard doc.web === web, viewer.documents.contains(where: { $0 === doc }) else { return nil }
        let unreadable = "The worksheet could not be read. Try again."
        var refusal = page == nil ? unreadable : page?["error"] as? String
        var read: [String: Any]?
        if refusal == nil, let page {
            if paired, let pairs = page["pairs"] as? Int {
                if pairs == 0 { read = ["differences": [Double]()] }
                else if let snapshot, let file = SnapshotStore.shared.file(for: snapshot) { read = ["snapshot": file.path, "pairs": pairs] }
            } else if !paired, let samples = page["samples"] as? [[String: Any]] {
                let columns = samples.compactMap { sample -> [String: Any]? in
                    guard let count = sample["count"] as? Int, let values = sample["values"] as? [Double] else { return nil }
                    return ["count": count, "values": values]
                }
                if columns.count == 2 { read = ["samples": columns] }
            }
            if read == nil { refusal = unreadable }
        }
        // Windows 5.4.11: three or more selected columns of measurements are named as that in place of the selection's
        // refusal, on the card as it is drawn and at its Check; and a column of the two that may not hold measurements is
        // cautioned about (Grid/measurement-columns.mjs `several` and `caution`).
        let several = page?["several"] as? String
        if confirm, let refusal { return .refused(several ?? refusal) }
        let caution = several ?? page?["caution"] as? String
        var fingerprint = page?["fingerprint"] as? String
        if page == nil { fingerprint = await selectionFingerprint(doc) }
        do {
            return .read(try await measurementCheck(kind, read: read), fingerprint: fingerprint, caution: caution)
        } catch {
            if confirm || read == nil { return .refused(error.localizedDescription) }
            // A reading the engine could not check leaves the card unread, as an unreadable selection does.
            guard let check = try? await measurementCheck(kind, read: nil) else { return .refused(error.localizedDescription) }
            return .read(check, fingerprint: fingerprint, caution: caution)
        }
    }

    /// Windows 5.4.11 (frmSpreadsheetGear.MeasurementDiagnostics.cs CountSelectedMeasurementColumns and
    /// SelectedColumnSpan; Grid/measurement-columns.mjs selectedMeasurementColumns): how many of the selected columns hold
    /// a number in the selected rows, counted on this Mac and sent nowhere, and how many columns the selection spans
    /// (nil for whole rows), with the click fingerprint of the same call. Zero while the worksheet cannot be read, as on
    /// Windows. Nil when the workbook has gone.
    private func selectedMeasurementColumns(_ doc: Document) async -> (count: Int, span: Int?, fingerprint: String?)? {
        let web = doc.web
        let reply = (try? await web.callAsyncJavaScript(
            "return window.statsDirectGrid?.aiSelectedMeasurementColumns ? window.statsDirectGrid.aiSelectedMeasurementColumns() : null",
            arguments: [:], in: nil, contentWorld: .page)) as? [String: Any]
        guard doc.web === web, viewer.documents.contains(where: { $0 === doc }) else { return nil }
        return (reply?["count"] as? Int ?? 0, reply?["span"] as? Int, reply?["fingerprint"] as? String)
    }

    /// What the reference says of the selection (Windows 5.4.11, ScriptAIPane.cs, the question's initial context). With
    /// the workbook shared the assistant has the selection's address; how many columns it spans is said outright, as
    /// selectedColumns: the Help's two comparisons are for two sets of measurements, and nothing is read from the cells
    /// for it. An answer that StatsDirect handed over in place of its card for two sets of measurements says why, as
    /// selectionNote, in the same words as the card's tool: with the workbook unshared the assistant is told nothing
    /// else of the selection. A question sent alone carries neither.
    private func selectionReference(_ workbook: Document, shared: Bool, questionOnly: Bool, notTwoColumns: Bool) async -> String {
        var lines = ""
        if shared, !questionOnly, let span = await selectedMeasurementColumns(workbook)?.span { lines += "selectedColumns: \(span)\n\n" }
        if !questionOnly, notTwoColumns { lines += "selectionNote: " + WorksheetAIDistribution.selectionNotTwoColumns + "\n\n" }
        return lines
    }

    /// The paired card's plot for the live selection, with the click fingerprint of the same call
    /// (Grid/measurement-columns.mjs pairedDifferencePlot): the plot, or the text to show on the card instead. Nil when the
    /// workbook has gone.
    private func readPlot(_ doc: Document) async -> (plot: WorksheetAIDistribution.Plot?, refusal: String?, fingerprint: String?)? {
        let web = doc.web
        let reply = (try? await web.callAsyncJavaScript(
            "return window.statsDirectGrid?.aiPairedDifferencePlot ? window.statsDirectGrid.aiPairedDifferencePlot() : null",
            arguments: [:], in: nil, contentWorld: .page)) as? [String: Any]
        guard doc.web === web, viewer.documents.contains(where: { $0 === doc }) else { return nil }
        let unreadable = "The worksheet could not be read. Try again."
        guard let reply else { return (nil, unreadable, await selectionFingerprint(doc)) }
        let fingerprint = reply["fingerprint"] as? String
        if let refusal = reply["error"] as? String { return (nil, refusal, fingerprint) }
        guard let plot = (reply["plot"] as? [String: Any]).flatMap(WorksheetAIDistribution.Plot.init) else { return (nil, unreadable, fingerprint) }
        return (plot, nil, fingerprint)
    }

    /// The engine's card for a reading (statsdirect_measurement_check), its numbers in the user's format as the calculator
    /// gives them (main.swift), computed off the main thread. `read` nil is a selection that could not be read.
    private func measurementCheck(_ kind: WorksheetAIDistribution.Kind, read: [String: Any]?,
                                  checks: Bool = true) async throws -> WorksheetAIDistribution.Check {
        let culture = Locale.current.identifier.components(separatedBy: "@")[0].replacingOccurrences(of: "_", with: "-")
        // The pinned engine uses this argument to calculate sizes as independent samples. The pane asks about pairing
        // only when the counts match, using the engine's counts to validate both the sample size and the design choice.
        let request: [String: Any] = ["design": kind == .paired ? "paired" : "independent", "culture": culture,
                                      "separateSamples": kind == .independent, "read": read ?? NSNull()]
        // JSONSerialization would end the app on a number JSON cannot hold; the page sends only finite ones.
        guard JSONSerialization.isValidJSONObject(request) else { throw ChatGPTTutor.Failure(message: "The worksheet could not be read. Try again.") }
        var reply = try await withCheckedThrowingContinuation { continuation in
            viewer.analysisRequest(request, entry: "statsdirect_measurement_check") { continuation.resume(with: $0) }
        }
        if !checks { reply["canCheck"] = false }
        guard let check = WorksheetAIDistribution.Check(reply, kind: kind) else { throw ChatGPTTutor.Failure(message: "The worksheet could not be read. Try again.") }
        return check
    }

    /// Asks the page for its state when the pane has not heard from it: a workbook loaded before the pane opened, or a
    /// load that has just finished (the page posts only when its state changes, and a new empty sheet's does not). A
    /// state the pane already has changes nothing, as for the page's own posts (GridHost); a load clears it first.
    func refreshWorksheetState(_ doc: Document) {
        let web = doc.web
        web.evaluateJavaScript("window.statsDirectGrid && window.statsDirectGrid.aiWorksheetState ? window.statsDirectGrid.aiWorksheetState() : null") { [weak self, weak doc] value, _ in
            guard let self, let doc, doc.web === web, let body = value as? [String: Any], let state = WorksheetAIState(body),
                  doc.aiWorksheet != state else { return }
            doc.aiWorksheet = state
            self.worksheetStateChanged(doc)
        }
    }

    /// An empty workbook is offered the example and the workbook Help. While a file is still loading, or before the
    /// page has reported, an opened file counts as having data and an untouched new sheet as empty.
    private func hasData(_ doc: Document) -> Bool {
        if let pending = doc.pendingCSV { return !pending.isEmpty }
        if let pending = doc.pendingWorkbook {
            // A file read by the engine brings cells or a snapshot; File ▸ New Data Workbook brings an empty sheet.
            return (pending["sheets"] as? [[String: Any]] ?? []).contains { sheet in
                sheet["snapshot"] is String || !((sheet["cells"] as? [Any]) ?? []).isEmpty
            }
        }
        if let state = doc.aiWorksheet { return state.hasData }
        return doc.openedFileURL != nil || doc.gridVersion > 0 || doc.gridDirty
    }

    /// AI Assist is closed, or gives its place to the AI pane of a script or report. As Windows' Hide, this ends the card,
    /// question or offer that waited for an answer, with the notice line: a refusal shown for it does not outlive it.
    @objc func hide() {
        guard visible else { return }
        if offer != nil || distribution != nil || clarification != nil { showNotice("") }
        cancelAnalysis()
        distribution = nil
        clarification = nil
        putAway()
    }

    /// Help opens in AI Assist's place here and beside it on Windows, where the card stays. The card, question or offer is
    /// therefore kept, and shown again with AI Assist for the selection as it then stands (open).
    func makeRoomForHelp() { putAway() }

    private func putAway() {
        guard visible else { return }
        conversation?.draft = input.string
        cardFocus = false
        width = view.frame.width
        visible = false
        pendingWorkbookID = nil
        stop()
        view.removeFromSuperview()
        viewer.workspaceSplit.adjustSubviews()
        viewer.giveKeyboardToDocument()
    }

    /// The narrowest the divider can make the pane: the split's delegate (HelpPane) stops it 340 points from the right edge.
    private var narrowest: CGFloat { 340 - viewer.workspaceSplit.dividerThickness }

    /// A smaller window shares its width out between the documents and the pane, as the split's delegate has it, which can leave
    /// the pane narrower than the divider can make it and than its rows need. The pane gets that width back while the documents keep
    /// the delegate's 320 points, as Windows' dock keeps at least its minimum length (330 for this pane) when its window is resized
    /// (ToolDockHost.cs:61, :66-84; ScriptAIPane.cs:108).
    @objc private func keepNarrowest() {
        let split = viewer.workspaceSplit
        guard visible, view.superview === split, view.frame.width < narrowest - 0.5,
              split.bounds.width - narrowest - split.dividerThickness >= 320 else { return }
        split.setPosition(split.bounds.width - narrowest - split.dividerThickness, ofDividerAt: 0)
    }

    @objc private func contentWidthChanged(_ notification: Notification) {
        guard let content = notification.object as? NSView else { return }
        let width = max(0, content.bounds.width - 2 * horizontalInset)
        guard width != availableChoiceWidth else { return }
        availableChoiceWidth = width
        for stack in [methods, clarifyBox, distributionBox, sharingPanel] {
            for case let button as WorksheetAIWrappingButton in stack.arrangedSubviews {
                button.availableTitleWidth = width
            }
        }
        updateSharingButtonWidth()
    }

    private func updateSharingButtonWidth() {
        let actions = [sendButton, connection].filter { !$0.isHidden }.reduce(CGFloat(0)) { $0 + $1.intrinsicContentSize.width + 6 }
        sharingButton.availableTitleWidth = max(0, availableChoiceWidth - actions)
    }

    func shutdown() {
        offerTask?.cancel()
        task?.cancel()
        requestID = nil
        task = nil
        transcript.shutdown()
    }

    func showNotice(_ message: String, warning: Bool = false) {
        notice.stringValue = message
        notice.isHidden = message.isEmpty
        AIStatusStyle.apply(to: notice, text: message, warning: warning)
    }
    /// A Send that sent nothing, or a question that went without its cells (Windows 5.4.12).
    func warn(_ message: String) { showNotice(message, warning: true) }
    var noticeWarns: Bool { notice.drawsBackground }

    @objc private func connect() {
        guard !waitingForChatGPT, !TutorPolicy.disabled else { return }
        viewer.useMyAI()
    }
    @objc private func openAIOptions() { viewer.openAIOptions() }

    /// Another account is connected: each conversation whose history went to the earlier one starts afresh below a line that
    /// says so. Messages above it stay on this computer, sharing needs confirming again (recipientEnded has ended it), report
    /// permissions are withdrawn, and a card the earlier account's reply left is withdrawn.
    /// While a reply is still settling (the tutor has stopped it) nothing moves: what it leaves belongs above the line, so the
    /// line is drawn when the request finishes.
    private func noteRecipient(_ snapshot: AIConnectionSnapshot) {
        guard let current = snapshot.recipient, !isBusy else { return }
        var changed = false
        for (id, chat) in conversations where chat.binding.isStale(for: current) {
            chat.messages.append(["id": UUID().uuidString, "role": "assistant", "text": "", "local": "true", "aiBoundary": "true"])
            chat.binding.startFresh(at: chat.messages.count)
            chat.confirmed = false
            chat.forgetReports()
            chat.hasSharedWorkbook = false
            chat.clarificationAnswers = .init()
            chat.awaitsMethodDetail = false
            chat.awaitsStudyDescription = false
            if id == workbookID, clarification != nil || distribution != nil {
                clarification = nil
                distribution = nil
                cardFocus = false
                issueGuidanceToken(changed: true)
            }
            changed = true
        }
        if changed, visible { render() }
    }

    /// The account that questions went to signed out, or another took its place (Viewer.connectionChanged). As on Windows
    /// (ScriptAIPane.RecipientChanged, 12 December 2026), nothing allowed for it counts in any conversation: a workbook's
    /// sharing needs confirming again, permission to read reports is withdrawn, and the public Example's automatic sharing ends
    /// as after New conversation, so it does not start again there by itself. An unchanged Example opened later is shared as
    /// usual. The messages stay; noteRecipient draws the line where another account takes over.
    func recipientEnded() {
        for chat in conversations.values {
            if chat.exampleShared {
                chat.mayAutoShareExample = false
                chat.exampleShared = false
                chat.share = false
            }
            chat.confirmed = false
            chat.forgetReports()
        }
        if visible { updateControls() }
    }

    /// A saved account is being looked up and none is known yet. A later check of a known account (each send makes one)
    /// changes nothing the user can see.
    private var waitingForChatGPT: Bool {
        viewer.aiService.account == nil && (checkingAccountOnOpen || viewer.aiService.isCheckingAccount)
    }
    private var startingMessage: String { "Connecting to " + viewer.aiService.provider.name + "… Your draft is kept here." }
    static let startingNotice = "Connecting to ChatGPT… Your draft is kept here."

    @objc private func toggleSharingOptions() {
        let focused = viewer.window.firstResponder === sharingButton
        expanded.toggle()
        updateControls()
        guard expanded else { return }
        if focused, share.isEnabled {
            view.layoutSubtreeIfNeeded()
            viewer.window.makeFirstResponder(share.state == .on && confirm.state == .off ? confirm : share)
        }
        reveal(sharingPanel)
    }

    @objc private func sharingChanged() {
        guard let chat = conversation, !isBusy else { return }
        let focused = (viewer.window.firstResponder as? NSView)?.isDescendant(of: sharingPanel) == true
        chat.conversationKey = UUID()
        let previousScope = chat.scope
        let wasSharing = chat.share
        // The user's own choice replaces automatic approval.
        chat.mayAutoShareExample = false
        chat.exampleShared = false
        chat.share = share.state == .on
        chat.confirmed = chat.share && confirm.state == .on
        chat.sendCurrentQuestionOnly = questionOnly.state == .on
        if chat.confirmed || (wasSharing && !chat.share) { expanded = false }
        if chat.share && !chat.confirmed { expanded = true }
        // Windows 5.4.11 (ScriptAIPane.WorksheetAnalysis.cs ClearWorksheetAnalysisForSharing): a card that waits for an answer
        // stays when the user changes what is shared. The guide's questions and a proposed method hold nothing that sharing
        // governs, and an answer that needs the assistant is sent only once sharing is confirmed (submissionContext). Without
        // the card the conversation would still ask for an answer that could no longer be given. The question about reading
        // a report goes: it is asked only of a workbook whose sharing is confirmed, and its text is on the card, not in the
        // conversation.
        if let waiting = clarification, waiting.workbookID == workbookID, let read = waiting.card.reportRead,
           chat.scope != previousScope || read.latestRecipient != nil {
            clarification = nil
            showNotice("")
            render()
        }
        // Google Gemini's size and distribution card checks cells only while Send would share them: it is read again.
        if guideStaysHere, chat.scope != previousScope, let shown = distribution, shown.workbookID == workbookID, shown.card.kind != .choose {
            issueGuidanceToken(changed: true)
        }
        // With nothing shared there is nothing to confirm, so the reminder to confirm sharing goes too.
        if !chat.share, notice.stringValue == Self.confirmSharingFirst { showNotice("") }
        updateControls()
        if chat.share && !chat.confirmed { reveal(sharingPanel) }
        else if focused, !expanded { viewer.window.makeFirstResponder(sharingButton) }
    }

    @objc private func newConversation() {
        guard let chat = conversation, !isBusy else { return }
        cardFocus = false
        cancelAnalysis()
        clarification = nil
        distribution = nil
        chat.generation = UUID().uuidString
        chat.messages.removeAll()
        chat.binding.reset()
        chat.showsMethodChoices = true
        chat.usedMethodReply = nil
        chat.hasSharedWorkbook = false
        chat.clarificationAnswers = .init()
        chat.awaitsMethodDetail = false
        chat.awaitsStudyDescription = false
        chat.mayAutoShareExample = false
        // The scope control shows the reset. Report permissions are cleared with workbook sharing.
        expanded = false
        chat.exampleShared = false
        chat.share = false
        chat.confirmed = false
        chat.forgetReports()
        chat.draft = ""
        input.string = ""
        showNotice("")
        render()
    }

    func updateControls() {
        let chat = conversation
        let scope = chat?.scope
        let tutor = viewer.aiService
        let disabled = TutorPolicy.disabled
        let name = workbook.map(displayName(for:)) ?? "No workbook selected"
        workbookLabel.stringValue = name.replacingOccurrences(of: "\n", with: " · ")
        workbookLabel.toolTip = name
        let caption = workbook?.aiWorksheet?.caption
        selectionLabel.stringValue = caption ?? ""
        selectionLabel.toolTip = caption
        selectionLabel.isHidden = caption == nil || disabled
        // Windows' words: the workbook's name before "with ChatGPT".
        share.title = "Share open workbook data" + (workbook == nil ? "" : " (" + name + ")") + " with " + tutor.provider.name
        share.state = chat?.share == true ? .on : .off
        confirm.state = chat?.confirmed == true ? .on : .off
        share.isEnabled = !disabled && !isBusy && chat != nil
        confirm.isHidden = chat?.share != true
        confirm.isEnabled = share.isEnabled && chat?.share == true
        questionOnly.state = chat?.sendCurrentQuestionOnly == true ? .on : .off
        questionOnly.isHidden = disabled || chat?.share == true || chat?.hasSharedWorkbook == true
        questionOnly.isEnabled = share.isEnabled
        sharingPanel.isHidden = !expanded || disabled
        conversationHint.isHidden = disabled || chat == nil || chat?.share == true
        conversationHint.stringValue = scope == .questionOnly
            ? "Include the full question each time. Earlier messages aren’t sent."
            : "Your question and recent chat are sent. Workbook data stays on this Mac."
        let sharesPublicExample = !disabled && scope == .workbook && workbook?.isDistributedExample == true
        let confirmationNeeded = chat?.share == true && chat?.confirmed != true
        // Without StatsDirect's tools the selected range goes with Send. Say so before consent, and whenever sharing is
        // reviewed, the unchanged public Example included, as on Windows.
        let snapshotWords = AIConnectionText.snapshotSharing(tutor.provider)
        sharingWarning.stringValue = Self.sharingWarningText + snapshotWords
        sharingWarning.isHidden = !confirmationNeeded && (snapshotWords.isEmpty || chat?.share != true && !sharesPublicExample)
        if disabled { sharingButton.title = "Sharing unavailable" }
        else if sharesPublicExample { sharingButton.title = Self.publicExampleSharingTitle }
        else if confirmationNeeded { sharingButton.title = "Confirm workbook sharing" }
        else if scope == .workbook { sharingButton.title = "Workbook shared" }
        else if scope == .questionOnly { sharingButton.title = "Question only" }
        else { sharingButton.title = "Workbook not shared" }
        sharingButton.image = disabled ? nil
            : NSImage(systemSymbolName: expanded ? "chevron.down" : "chevron.right", accessibilityDescription: nil)
        sharingButton.isEnabled = !disabled && chat != nil
        sharingButton.setAccessibilityLabel(sharingButton.title)
        sharingButton.setAccessibilityHelp("Shows or hides sharing options for this workbook.")
        // Use my AI: the control names the provider and, connected, sits beside Send and opens AI Options. Hover, keyboard
        // focus and VoiceOver say which account receives questions.
        let snapshot = tutor.snapshot(checking: waitingForChatGPT)
        connection.title = AIConnectionText.controlTitle(snapshot)
        connection.toolTip = AIConnectionText.controlHelp(snapshot)
        connection.setAccessibilityHelp(connection.toolTip)
        connection.isEnabled = !disabled && !waitingForChatGPT
        let connected = tutor.account != nil
        newConversationItem.isEnabled = !isBusy && chat != nil
        updateBrowseItem()
        updateCopilotMenu()
        reportItem.isHidden = !hasAIAnswer
        accountItem.isHidden = disabled
        accountItem.isEnabled = !disabled
        connection.isHidden = false
        sendButton.isHidden = !connected || disabled
        sendButton.isEnabled = !disabled && !isBusy && connected && chat != nil && !confirmationNeeded
        sendButton.toolTip = connected ? AIConnectionText.send(snapshot) : AIConnectionText.controlHelp(snapshot)
        sendButton.setAccessibilityHelp(sendButton.toolTip)
        noteRecipient(snapshot)
        stopButton.isHidden = !isBusy
        stopButton.isEnabled = isBusy
        updateSharingButtonWidth()
        replyActivity.update(busy: isBusy, stopping: stopRequested)
        chooseMethod.isEnabled = !isBusy && !disabled && workbook != nil
        helpChoose.isEnabled = !isBusy && !disabled && chat != nil && (scope != .questionOnly || !waitingForChatGPT)
        if disabled { showNotice(TutorPolicy.message) }
        else if !waitingForChatGPT, AIProvider.available.contains(where: { notice.stringValue == "Connecting to " + $0.name + "… Your draft is kept here." }) { showNotice("") }
        // A policy that disables AI reaches the pane here: the card and the other choices go with it.
        if renderedStarters != canShowWorkbookStarters { render() }
        else if disabled, !guidance.isHidden { renderGuidance() }
        else { refreshInlineActions() }
        linkKeyViews()
    }

    @objc func send() {
        // Windows gives the reason on Send too (ScriptAIPane.SendQuestionAsync).
        if visible, !isBusy, TutorPolicy.disabled { showNotice(TutorPolicy.message); return }
        let draft = input.string
        let question = draft.trimmingCharacters(in: .whitespacesAndNewlines)
        // A Quick answers draft that was edited, or that would now go to another provider, is not sent on the first press
        // (Windows ConfirmEditedQuickDraft).
        if !isBusy, let chat = conversation, let quick = chat.quickDraft,
           viewer.aiService.isChatGPT || draft != quick {
            chat.quickDraft = nil
            showNotice(WorksheetEconomy.changedNotice)
            return
        }
        if offer == nil, clarification?.card.reportRead != nil {
            var choice = question.lowercased()
            while choice.hasSuffix(".") { choice.removeLast() }
            if choice == "yes" || choice == "no" {
                if choice == "yes", submissionContext(question, typed: true) == nil { return }
                _ = answerReportPermission(choice, token: guidanceToken, typed: true)
                return
            }
        }
        // Google Gemini (Windows 5.4.12 TryStartGeminiGuide, TryAnswerTypedWorksheetClarification): the method guide is
        // StatsDirect's own, on this computer. Its own question starts it, and a typed answer that is one of a card's
        // answers is taken as that answer. Nothing is sent.
        if guideStaysHere, visible, !isBusy, !TutorPolicy.disabled, let chat = conversation {
            if Self.startsGuide(question) {
                guard let document = workbook, hasData(document) else { showNotice(Self.guideNeedsData); return }
                if viewer.active !== document { viewer.tabs.selectTabViewItem(document.item) }
                guard workbook === document, conversation === chat, let goal = WorksheetAIClarification.make("goal") else { return }
                input.string = ""
                chat.draft = ""
                showNotice("")
                startGuide(goal, in: chat, document: document)
                return
            }
            if offer == nil, let pending = clarification, pending.workbookID == workbookID, pending.card.reportRead == nil,
               let option = pending.card.typedAnswer(question) {
                let token = guidanceToken
                Task { @MainActor [weak self] in
                    guard let self, self.conversation === chat, self.input.string == draft,
                          await self.answerClarification(option.id, token: token, typed: true),
                          self.conversation === chat, self.input.string == draft else { return }
                    self.input.string = ""
                    chat.draft = ""
                }
                return
            }
        }
        if clarification?.card.dimension == "scale" {
            if WorksheetAIClarification.typedIntervalAnswer(question) {
                guard let (_, chat) = submissionContext(question, typed: true) else { return }
                let token = guidanceToken
                Task { @MainActor [weak self] in
                    guard let self, self.conversation === chat, self.input.string == draft,
                          await self.answerClarification("interval", token: token),
                          self.conversation === chat, self.input.string == draft else { return }
                    self.input.string = ""
                    chat.draft = ""
                }
                return
            }
        }
        // The shortcuts of Microsoft Copilot, Claude and Google Gemini (Windows TryCopilotShortcut, 5.4.13): the method guide
        // and the meaning of a term are given on this computer, with or without a connected account, and send nothing.
        // Gemini's typed start of the method guide is its own, above.
        if !viewer.aiService.isChatGPT, visible, !isBusy, !TutorPolicy.disabled, let chat = conversation, !question.isEmpty {
            if viewer.aiService.provider != .gemini, WorksheetEconomy.asksForGuide(question), chat.scope != .questionOnly {
                guard let workbook, hasData(workbook) else { showNotice(WorksheetEconomy.guideNeedsData); return }
                guard viewer.active === workbook else { showNotice(WorksheetEconomy.guideNeedsWorksheet); return }
                if chat.showsMethodChoices, clarification == nil, distribution == nil, offer == nil {
                    input.string = ""
                    chat.draft = ""
                    chat.quickDraft = nil
                    askForGuidance()
                    return
                }
            } else if let answer = WorksheetEconomy.definition(question) {
                input.string = ""
                chat.draft = ""
                chat.quickDraft = nil
                cardFocus = false
                cancelAnalysis()
                clarification = nil
                distribution = nil
                appendLocalAnswer(question, answer, in: chat)
                return
            }
        }
        conversation?.quickDraft = nil
        submit(question, typed: true)
    }

    /// The card that shares only the latest analysis result, with the workbook kept private, is Google Gemini's alone
    /// (Windows 5.4.12 LatestResultCard).
    private var supportsLatestResult: Bool { viewer.aiService.provider == .gemini }

    /// Google Gemini's method guide is StatsDirect's own, on this computer, whatever is shared: only Send, or Yes on the
    /// card about a report, starts a Gemini turn (Windows 5.4.12 SendQuestionAsync).
    private var guideStaysHere: Bool { viewer.aiService.provider == .gemini }
    private func guideAvailable(_ chat: Conversation) -> Bool { guideStaysHere || chat.scope != .questionOnly }
    static let guideNeedsData = "Enter data or choose Open example workbook to start the method guide."
    static let reviewDraft = "Review the question below. Add any study details you want to include before choosing Send."
    static let draftUnchanged = "Your draft is unchanged. You can use this question instead.\n\n"
    static let noCellsRead = " Choose the sample size and distribution below. No cell values were read."

    /// The guide's own question or its button's words, typed, with or without closing punctuation.
    static func startsGuide(_ text: String) -> Bool {
        var typed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        while let last = typed.last, ".?!".contains(last) { typed.removeLast() }
        typed = typed.trimmingCharacters(in: .whitespacesAndNewlines)
        return ["Help me choose a statistical method", "Help me choose a method"].contains { typed.caseInsensitiveCompare($0) == .orderedSame }
    }

    /// Windows 5.4.12 (DraftGeminiMethodQuestion): the answers chosen become one question in the question box, for the user
    /// to review, add to and send. Only those answers are proposed: nothing of the conversation or of a document.
    private func draftGeminiQuestion(_ answer: String, _ answers: WorksheetAIClarification.Answers, typed: Bool, in chat: Conversation) {
        let unsure = answers.unsureDetails.compactMap { WorksheetAIClarification.make($0)?.options.first { $0.id == "unsure" }?.answer }
        let question = ([Self.guidanceQuestion] + answers.details + unsure).joined(separator: " ")
        chat.clarificationAnswers = answers
        chat.awaitsMethodDetail = false
        chat.awaitsStudyDescription = false
        cardFocus = false
        cancelAnalysis()
        clarification = nil
        distribution = nil
        if typed { input.string = ""; chat.draft = "" }
        var guidance = answers.needsDescription(for: "goal") ? WorksheetAIClarification.studyDescriptionQuestion + " " : ""
        if input.string.isEmpty {
            input.string = question
            chat.draft = question
            guidance += Self.reviewDraft
        } else {
            // An unrelated draft is never replaced, and never joined to a new question.
            guidance += Self.draftUnchanged + question
        }
        appendLocalExchange(answer, reply: guidance, in: chat)
        render()
        viewer.window.makeFirstResponder(input)
        input.setSelectedRange(NSRange(location: (input.string as NSString).length, length: 0))
    }

    /// A question answered on this computer for Microsoft Copilot, Claude or Google Gemini. Neither row ever travels: no
    /// account, later message or later grant promotes a local exchange to outbound history (Windows FinishLocal).
    private func appendLocalAnswer(_ question: String, _ answer: String, in chat: Conversation) {
        chat.messages.append(["id": UUID().uuidString, "role": "user", "text": question, "localOnly": "true",
                              "context": Self.localContext(viewer.aiService.provider)])
        chat.messages.append(["id": UUID().uuidString, "role": "assistant", "text": WorksheetEconomy.heading + answer,
                              "local": "true", "localOnly": "true"])
        chat.awaitsStudyDescription = false
        chat.awaitsMethodDetail = false
        showNotice(WorksheetEconomy.localNotice(for: viewer.aiService.provider))
        render()
        if !nativeActionFallback { reveal(transcript.view) }
    }

    /// The More menu's items for the answers on this computer: for Microsoft Copilot, Claude and Google Gemini (Windows
    /// 5.4.13). The count of requests and the paired t test's explanation are Copilot's alone.
    private func updateCopilotMenu() {
        let tutor = viewer.aiService, provider = tutor.provider
        let show = !tutor.isChatGPT && !TutorPolicy.disabled
        for item in [quickItem, copilotDraftItem] { item.isHidden = !show }
        copilotUsageItem.isHidden = !show || provider != .copilot
        guard show else { return }
        if provider == .copilot { copilotUsageItem.title = tutor.copilotUsageText }
        copilotDraftItem.title = WorksheetEconomy.draftTitle(for: provider)
        copilotDraftItem.toolTip = WorksheetEconomy.draftHelp(for: provider)
        // Summarise the selection and Explain the latest paired t test need a connected account, as on Windows. They are
        // the first two items, and the separator follows them.
        let connected = tutor.account != nil
        for (index, item) in (quickItem.submenu?.items ?? []).prefix(3).enumerated() {
            item.isHidden = !connected || (index == 1 && provider != .copilot)
        }
        let draft = input.string.trimmingCharacters(in: .whitespacesAndNewlines)
        quickItem.isEnabled = !isBusy && input.string.isEmpty && conversation != nil
        copilotDraftItem.isEnabled = !isBusy && !draft.isEmpty && conversation != nil
            && !draft.lowercased().hasPrefix(WorksheetEconomy.prefix(for: provider).lowercased())
    }

    @objc private func useQuickDraft(_ item: NSMenuItem) {
        guard visible, !viewer.aiService.isChatGPT, !TutorPolicy.disabled, !isBusy, input.string.isEmpty,
              let question = item.representedObject as? String, let chat = conversation else { return }
        input.string = question
        chat.draft = question
        chat.quickDraft = question
        viewer.window.makeFirstResponder(input)
        showNotice(WorksheetEconomy.quickNotice)
    }

    /// Stage the draft for the provider itself: Copilot, Claude or Gemini. The user still chooses Send, with the current
    /// sharing choices in force.
    @objc private func prepareCopilotDraft() {
        let draft = input.string, provider = viewer.aiService.provider
        guard visible, !viewer.aiService.isChatGPT, !TutorPolicy.disabled, !isBusy,
              !draft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, let chat = conversation else { return }
        chat.quickDraft = nil
        input.string = WorksheetEconomy.prefix(for: provider) + draft
        chat.draft = input.string
        viewer.window.makeFirstResponder(input)
        showNotice(WorksheetEconomy.draftNotice(for: provider))
    }

    private func draftEdited() {
        defer { updateCopilotMenu() }
        guard let chat = conversation, let quick = chat.quickDraft, quick != input.string else { return }
        if input.string.isEmpty { chat.quickDraft = nil }
        if notice.stringValue == WorksheetEconomy.quickNotice {
            showNotice(input.string.isEmpty ? "" : WorksheetEconomy.editedNotice)
        }
    }

    private func mayOfferLatestResult(_ chat: Conversation) -> Bool {
        supportsLatestResult && !chat.share && !chat.sendCurrentQuestionOnly && viewer.aiService.recipient != nil
    }

    /// What a clicked answer is told in the conversation when the assistant must take it further and no account is
    /// connected. The first sentence is Windows' (ChatGPTTutor.cs).
    private var connectMessage: String { "Connect to " + viewer.aiService.provider.name + " first. Then choose your answer again." }
    static let connectFirstReply = "Connect to ChatGPT first. Then choose your answer again."

    private func submissionContext(_ question: String, typed: Bool, explainInConversation: Bool = false) -> (Document, Conversation)? {
        guard visible, !isBusy, !TutorPolicy.disabled, let workbook, let chat = conversation else { return nil }
        // An example workbook that has changed is no longer shared: the question waits for the user to look again.
        if reviewExampleSharing() { return nil }
        if chat.exampleShared, workbook.fileBusy { showNotice("Wait for the example workbook to finish saving."); return nil }
        guard !question.isEmpty else { warn("Enter a question for AI."); return nil }
        guard question.count <= 8000 else { showNotice("Shorten the question to 8,000 characters."); return nil }
        guard viewer.aiService.account != nil else {
            // The typed question stays in the composer and a clicked answer keeps its card.
            guard !waitingForChatGPT else { showNotice(startingMessage); return nil }
            if !typed, explainInConversation {
                // An answer on a question card: say what is needed in the conversation, beside the card, which stays,
                // and open the connection dialog as Use my ChatGPT does (Windows ScriptAIPane.cs SendAsync starts its
                // set-up here too). Until 1.1.21 the only sign was the small notice under the conversation, and the
                // card looked unanswered.
                if chat.messages.suffix(2).map({ $0["text"] ?? "" }) != [question, connectMessage] {
                    appendLocalExchange(question, reply: connectMessage, in: chat)
                    render()
                }
                connect()
                return nil
            }
            if !typed, input.string.isEmpty { input.string = question; chat.draft = question }
            let snapshot = viewer.aiService.snapshot()
            showNotice(snapshot.state == .signedOut ? "Choose Use my AI… first." : AIConnectionText.controlHelp(snapshot)); return nil
        }
        // A conversation whose history went to another account starts afresh before anything is sent.
        if chat.binding.isStale(for: viewer.aiService.recipient) {
            noteRecipient(viewer.aiService.snapshot())
            if !typed, input.string.isEmpty { input.string = question; chat.draft = question }
            showNotice(AIConnectionText.destinationChanged(viewer.aiService.snapshot(), sent: false)); return nil
        }
        guard !chat.share || chat.confirmed else { warn(Self.confirmSharingFirst); return nil }
        return (workbook, chat)
    }

    /// The program's own lines for a question sent with the workbook shared (AIQuestionNotes): what the analysis in the
    /// report included, the displayed levels of its mean interval and limits of agreement, where it read its data, that the report in front
    /// can be read, and that the shared workbook can be read. The report is the one in front once the user has
    /// allowed it. With a report in front that they have not allowed, nothing is said of any report: the question is
    /// about that one, and StatsDirect has still to ask. With the worksheet in front it is the allowed report the
    /// assistant last read in this conversation, while it is still open, without the line about the report in front.
    /// Nothing at all travels without sharing (the caller's condition). The rules are those of Windows 5.3.35.
    private static func questionNotes(reportInFront: Document?, chat: Conversation, viewer: Viewer, workbook: Document,
                                      context: ScriptAIContext) async -> [String] {
        var notes: [String] = []
        if let report = reportInFront {
            if chat.reportsAllowed.contains(report.id) {
                notes += await AIQuestionNotes.forReport(report,viewer:viewer,workbook:workbook) { context.reportRange = $0 }
                notes.append(AIQuestionNotes.reportReadable)
            }
        } else if let id = chat.reportForNotes {
            if chat.reportsAllowed.contains(id), let report = viewer.documents.first(where: { $0.id == id }), report.reportEntries != nil {
                notes += await AIQuestionNotes.forReport(report,viewer:viewer,workbook:workbook)
            } else { chat.reportForNotes = nil }
        }
        return notes + [AIQuestionNotes.dataAvailable]
    }

    /// Sends the current question. Fixed answers and permission acknowledgments leave the draft in the composer.
    @discardableResult
    private func submit(_ question: String, typed: Bool, helpTopic: MethodHelpTopic? = nil,
                        answers: WorksheetAIClarification.Answers? = nil,
                        resuming: (questionID: String, acknowledgement: String)? = nil,
                        latestGrant: WorksheetAIClarification.ReportRead? = nil,
                        explainInConversation: Bool = false, notTwoColumns: Bool = false) -> Bool {
        guard let (workbook, chat) = submissionContext(question, typed: typed, explainInConversation: explainInConversation) else { return false }
        let scope = chat.scope
        let shared = scope == .workbook
        let currentQuestionOnly = scope == .questionOnly
        let recipient = viewer.aiService.recipient
        let provider = viewer.aiService.provider
        // Routine answers are given on this computer (Windows 5.4.12 for Microsoft Copilot, 5.4.13 for Claude and Google
        // Gemini): a summary of the selected block for a typed request that names the selection. The numbers are worked
        // out here, exact, and nothing leaves the computer. The explanation of the paired t test in front is Copilot's.
        let localSummary = !viewer.aiService.isChatGPT && typed && resuming == nil && latestGrant == nil
            && WorksheetEconomy.asksForSummary(question)
        let localExplanation = provider == .copilot && latestGrant == nil && WorksheetEconomy.asksForExplanation(question)
        let singleResult = latestGrant != nil
        if let latestGrant {
            guard mayOfferLatestResult(chat), latestGrant.latestRecipient == recipient, let report = viewer.active,
                  report.reportEntries != nil, latestGrant.id == report.id, latestGrant.revision == report.reportRevision else { return false }
        }
        let visibleID = UUID().uuidString
        var visibleRow = ["id": visibleID, "role": "user", "text": resuming?.acknowledgement ?? question,
                          "context": shared ? "Shared for this question: " + workbook.title
                              : currentQuestionOnly ? "Question only" : "Chat only · No workbook shared"]
        let usesSnapshots = !viewer.aiService.isChatGPT
        if singleResult { visibleRow["context"] = "Latest result only · No workbook shared" }
        if resuming != nil { visibleRow["permissionAcknowledgment"] = "true" }
        else if usesSnapshots {
            // The report card is local. Do not put its question into the next
            // request if the user declines, dismisses it or the read goes stale.
            visibleRow["pendingDelivery"] = "true"
        }
        let questionID = resuming?.questionID ?? visibleID
        // Only the part of the conversation that went to this account travels with the question.
        var history = chat.binding.shareable(chat.messages).filter {
            $0["permissionAcknowledgment"] != "true" && $0["localOnly"] != "true" && $0[Self.unansweredAttempt] != "true"
        }
        let messages: [[String: String]]
        if let resuming {
            guard let index = history.firstIndex(where: {
                $0["id"] == resuming.questionID && $0["role"] == "user" && $0["text"] == question
            }) else { return false }
            // Keep any Data used receipt in the history, but make the exact original question the current user message.
            let original = history.remove(at: index)
            messages = history + [original]
        } else {
            messages = history + [visibleRow]
        }
        let answeringGuideCard = offer == nil && clarification.map { $0.workbookID == workbook.id && $0.card.reportRead == nil } == true
        // As on Windows, the focus does not follow a card across a reply.
        cardFocus = false
        cancelAnalysis()
        clarification = nil
        distribution = nil
        let token = UUID()
        let replyID = token.uuidString
        chat.showsMethodChoices = false
        // A typed answer continues the method selection in hand while a question about it is open: the assistant's about a
        // remaining detail, a card of the guide, or StatsDirect's own for the study in the user's words after “I’m not
        // sure”. The answers, and with them the cards that are not shown again, last no longer than that: a later typed
        // question that answers nothing asked starts afresh, as on Windows (ScriptAIPane.cs, SendAsync). Question-only
        // mode excludes its history.
        let continuesGuide = chat.awaitsMethodDetail || answeringGuideCard || chat.awaitsStudyDescription
        let continuation = answers ?? (typed && continuesGuide ? chat.clarificationAnswers : nil)
        // Google Gemini is sent the current question alone: the answers given on cards are in the question the user reviewed.
        let confirmedAnswers = currentQuestionOnly || provider == .gemini ? nil : continuation
        if let confirmedAnswers { chat.clarificationAnswers = confirmedAnswers }
        else if typed || question == Self.guidanceQuestion { chat.clarificationAnswers = .init() }
        chat.awaitsMethodDetail = false
        // The description that answers StatsDirect's own question. The question stays open until a reply to it arrives.
        let describesStudy = typed && chat.awaitsStudyDescription && confirmedAnswers?.needsDescription(for: "goal") == true
        if shared && !usesSnapshots { chat.hasSharedWorkbook = true }
        requestID = token
        stopRequested = false
        partial = ""
        answeringModel = ""
        if typed { input.string = ""; chat.draft = "" }
        // The report in front is offered whenever the workbook is shared, by the user's own confirmation or by the automatic
        // sharing of the unchanged example workbook. The first call for a report the user has not allowed reads nothing:
        // the turn is ended here and StatsDirect asks its own question (Windows ScriptAIPane.cs ReadWorksheetReportAsync).
        let fromReport = viewer.active?.reportEntries != nil
        // With the workbook kept private, Google Gemini is offered the latest result for a question that asks about one
        // (Windows 5.4.12, SendQuestionAsync latestReport).
        let asksOfReport = provider == .gemini && !shared ? GeminiClient.isExplanation(question) || GeminiClient.asksAboutResult(question)
            : ApprovedAIContext.asksAboutReport(question)
        let wantsReport = !usesSnapshots || resuming != nil || singleResult || asksOfReport
            || localExplanation || (provider == .copilot && WorksheetEconomy.asksCopilotToExplain(question))
        let reportInFront = (shared || mayOfferLatestResult(chat)) && fromReport && wantsReport ? viewer.active : nil
        let reportRevision = reportInFront?.reportRevision
        let continuationKey = chat.conversationKey
        let staged = RequestState()
        let context = ScriptAIContext(viewer: viewer, script: nil, workbook: shared ? workbook : nil,
                                      usesSessionConsent: false, worksheetAssist: true, automaticExample: shared && chat.exampleShared,
                                      worksheetReport: singleResult ? nil : reportInFront, worksheetReportAllowed: { [weak self, weak chat] report in
            if chat?.reportsAllowed.contains(report.id) == true { return true }
            staged.reportToAsk = (report, report.reportRevision)
            Task { @MainActor [weak self] in
                guard let self, self.requestID == token else { return }
                self.task?.cancel()
            }
            return false
        }) { [weak self, weak chat] in
            guard let self, self.acceptsRequest(token), let chat else { return false }
            if let grant = latestGrant {
                guard let reportInFront, self.viewer.active === reportInFront,
                      reportInFront.reportRevision == grant.revision, reportInFront.id == grant.id,
                      self.viewer.documents.contains(where: { $0 === reportInFront }),
                      self.mayOfferLatestResult(chat), grant.latestRecipient == self.viewer.aiService.recipient else { return false }
            }
            return !shared || (chat.share && chat.confirmed)
        }
        // The distribution cards are offered in both modes, as on Windows: they are completed on this Mac and send
        // nothing. They need the workbook in front, with data, and not being opened or saved.
        func cardReady() -> Bool { !TutorPolicy.disabled && viewer.active === workbook && hasData(workbook) && !workbook.fileBusy }
        let offersCard = cardReady()
        // A fixed answer needs the conversation containing its question. A normal chat can do this without any worksheet reads.
        let offersClarification = !currentQuestionOnly && offersCard
        let tools = (shared ? context.tools : []) + (offersCard ? [WorksheetAIDistribution.definition] : [])
            + (offersClarification ? [WorksheetAIClarification.definition] : [])
        let answersReference = confirmedAnswers?.reference ?? ""
        // Windows 5.4.11: whether three or more columns of measurements are selected, for the card's tool.
        func severalColumnsSelected() async -> Bool {
            (await selectedMeasurementColumns(workbook)?.count ?? 0) >= WorksheetAIDistribution.severalMeasurementColumns
        }
        // Stages a distribution card for the reply to show, in Windows' order of checks (ScriptAIPane.cs). The result
        // tells the assistant only that the card waits for the user.
        let stageCard: ChatGPTTutor.ToolHandler = { _, args in
            try context.check()
            guard offersCard, cardReady() else { throw ChatGPTTutor.Failure(message: "Choose an active worksheet before offering a study-design choice.") }
            guard !staged.waiting else { throw ChatGPTTutor.Failure(message: "A worksheet action is already waiting.") }
            let requestedDesign = args["design"] as? String
            guard args.isEmpty || (args.count == 1 && (requestedDesign == "paired" || requestedDesign == "independent")) else {
                throw ChatGPTTutor.Failure(message: "Omit design or set it to paired or independent.")
            }
            if let scale = confirmedAnswers?.answer(for: "scale"), confirmedAnswers?.value(for: "scale") != "interval" {
                staged.declinedRedundantCard = true
                return ["state": "not_applicable", "answer": scale,
                        "message": "No card was shown. Use the confirmed scale and ask only for details relevant to that scale."]
            }
            if let goal = confirmedAnswers?.value(for: "goal"), goal == "association" || goal == "agreement" {
                return ["state": "not_applicable",
                        "message": "No card was shown. Use the confirmed goal to continue with an association or agreement method."]
            }
            let kind: WorksheetAIDistribution.Kind
            switch confirmedAnswers?.value(for: "design") ?? requestedDesign {
            case "paired": kind = .paired
            case "independent": kind = .independent
            case nil: kind = .choose
            default:
                return ["state": "not_applicable",
                        "message": "No card was shown. The confirmed design needs a more specific question about repetitions or clusters."]
            }
            // Windows 5.4.11: nor is it shown for three or more columns of measurements: it compares two. The assistant is
            // told only that the selection is not the card's two columns.
            if await severalColumnsSelected() {
                try context.check()
                return ["state": "not_applicable",
                        "message": WorksheetAIDistribution.twoColumnsOnly("No card was shown: the card compares two columns of measurements")]
            }
            try context.check()
            guard cardReady() else { throw ChatGPTTutor.Failure(message: "Choose an active worksheet before offering a study-design choice.") }
            guard !staged.waiting else { throw ChatGPTTutor.Failure(message: "A worksheet action is already waiting.") }
            staged.distribution = kind
            return kind == .choose
                ? ["state": "awaiting_design", "message": "Ask the user to choose “Same people or units” or “Separate groups” in the chat."]
                : ["state": "awaiting_distribution", "message": "The decision card is shown. It checks the two selected columns on the user's computer, with a Shapiro–Wilk test of normality for smaller samples, and suggests a branch. If two columns are not selected, ask the user to select them and choose the card's Check button. Do not ask the user whether the data are normally distributed. Ask them to review the card."]
        }
        let handler: ChatGPTTutor.ToolHandler?
        if shared || offersCard {
            handler = { name, args in
                if name == WorksheetAIDistribution.tool { return try await stageCard(name, args) }
                if name == WorksheetAIClarification.tool {
                    guard offersClarification else { throw ChatGPTTutor.Failure(message: "This question does not allow that AI action.") }
                    try context.check()
                    guard let dimension = args["dimension"] as? String,
                          var card = WorksheetAIClarification.make(dimension) else { throw ChatGPTTutor.Failure(message: "Choose goal, scale or design.") }
                    if args.count != 1 {
                        guard args.count == 2, dimension == "scale", let goal = args["goal"] as? String,
                              goal == "within" || goal == "independent" else {
                            throw ChatGPTTutor.Failure(message: "Set goal to within or independent only when asking for scale.")
                        }
                        card.comparisonHint = goal
                    }
                    if let answer = confirmedAnswers?.answer(for: dimension) {
                        staged.declinedRedundantCard = true
                        return ["state": "already_answered", "answer": answer,
                                "message": "No card was shown. Use this confirmed answer and continue with the next relevant detail or method."]
                    }
                    if confirmedAnswers?.needsDescription(for: dimension) == true {
                        if dimension == "goal" {
                            return ["state": "user_unsure", "message": "No card was shown. The user has seen these answers and chose I'm not sure, and StatsDirect asked them to describe the study in their own words. Do not show this list again and do not tell the user to select from it. Work this detail out from their description, say what you concluded, and continue with the next missing detail or the method. Ask one plain question only if the description leaves it open."]
                        }
                        return ["state": "user_unsure", "message": "No card was shown. The user has seen these answers and chose I'm not sure. Do not show this list again and do not tell the user to select from it. Use what they have described, or ask about a concrete feature of their study in everyday language. Then say what you concluded and continue with the next missing detail or the method."]
                    }
                    guard !staged.waiting else { throw ChatGPTTutor.Failure(message: "A worksheet action is already waiting.") }
                    staged.clarification = card
                    return ["state": "awaiting_clarification",
                            "message": "The question and its answers are shown in the chat. Ask the user to choose an answer."]
                }
                guard shared else { throw ChatGPTTutor.Failure(message: WorksheetAIDistribution.questionOnlyRefusal) }
                if name == "statsdirect_read_data" { staged.requestedWorksheetData = true }
                let result = try await context.call(name, args)
                // Results came back from the allowed report in front: it is the report this conversation last read.
                if name == ReportAIContext.analysisResultsToolName, result["results"] != nil, let report = reportInFront {
                    chat.reportForNotes = report.id
                }
                return result
            }
        } else { handler = nil }
        // The tutor reports each result it sent; only then does a read join Data used and the reply's R data.
        let delivered: ChatGPTTutor.ToolDelivery?
        if shared { delivered = { name, value in context.delivered(name, value) } } else { delivered = nil }
        let progress: ChatGPTTutor.ProgressHandler = { [weak self] text in
            guard let self, self.acceptsRequest(token) else { return }
            self.partial = text
            self.replyActivity.gemini = nil
            self.render()
        }
        var sent = false
        task = Task { @MainActor [weak self] in
            guard let self else { return }
            defer {
                // A one-question grant is spent even on Stop or a failed stream.
                // Include the original question as well as the acknowledgement
                // and any partial answer, so a later approval cannot replay them.
                if singleResult {
                    for i in chat.messages.indices where [questionID, visibleID, replyID].contains(chat.messages[i]["id"] ?? "") {
                        chat.messages[i]["localOnly"] = "true"
                    }
                }
                // A late partial response and its receipt can arrive after the
                // first history cutoff. They also belong to the retired view.
                if shared && !chat.confirmed {
                    chat.binding.keepHistoryLocal(through: chat.messages.count)
                    chat.forgetReports()
                }
                finishRequest(token)
            }
            @MainActor func answerLocally(_ text: String) throws {
                try context.check()
                guard viewer.aiService.provider == provider, !viewer.aiService.isChatGPT,
                      viewer.aiService.recipient == recipient else { throw AIDataFailure.changed }
                // The question, the Yes that allowed its report and the answer all stay on this computer.
                for i in chat.messages.indices where [questionID, visibleID].contains(chat.messages[i]["id"] ?? "") {
                    chat.messages[i]["localOnly"] = "true"
                    chat.messages[i]["pendingDelivery"] = nil
                    if chat.messages[i]["id"] == questionID { chat.messages[i]["context"] = Self.localContext(provider) }
                }
                chat.messages.append(["id":replyID, "role":"assistant", "text":WorksheetEconomy.heading + text, "local":"true",
                                      "localOnly":"true"])
                chat.awaitsStudyDescription = false
                chat.awaitsMethodDetail = false
                showNotice(WorksheetEconomy.localNotice(for: provider))
            }
            do {
                try context.check()
                if localSummary {
                    var block: [String:Any]?
                    if shared {
                        // The selected block alone, read on this Mac with its cells' own kinds: with no block selected
                        // nothing is read, and the worksheet is not looked through (Windows 5.4.13). Nothing is
                        // dispatched, and no receipt is written.
                        try await context.prepareWorksheetRead(for: question)
                        block = try await context.localSelection()
                    }
                    let text = (block?["columns"] as? [[String:Any]])?.contains { $0["rText"] as? Bool == true } ?? false
                    try answerLocally(WorksheetEconomy.summary(question, block, includesText: text))
                    return
                }
                if localExplanation, reportInFront == nil {
                    try answerLocally(WorksheetEconomy.needsReport)
                    return
                }
                // Google Gemini with the workbook kept private is asked for each question: its Yes covers one result once.
                if usesSnapshots, let reportInFront, !singleResult,
                   (provider == .gemini && !shared) || !chat.reportsAllowed.contains(reportInFront.id) {
                    // These providers have no report-request tool. Ask locally, before
                    // sending even the question. Yes resumes this exact turn.
                    guard viewer.active === reportInFront, reportInFront.reportRevision == reportRevision,
                          viewer.aiService.recipient == recipient else { throw AIDataFailure.changed }
                    askToReadReport(reportInFront,revision:reportInFront.reportRevision,questionID:questionID,
                                    in:chat,context:context,replyID:replyID,workbook:workbook)
                    if localExplanation { showNotice(WorksheetEconomy.staysHere) }
                    return
                }
                // Explain from the approved result alone, without looking up worksheet data. Any other result is not
                // explained here and is not sent either: the user asks Copilot in so many words.
                var latestPage: [String:Any]?
                if let reportInFront, singleResult || (localExplanation && chat.reportsAllowed.contains(reportInFront.id)) {
                    @MainActor func requireReport() throws {
                        try context.check()
                        guard viewer.active === reportInFront, reportInFront.reportRevision == reportRevision,
                              viewer.documents.contains(where: { $0 === reportInFront }),
                              viewer.aiService.recipient == recipient,
                              singleResult || chat.reportsAllowed.contains(reportInFront.id) else { throw AIDataFailure.changed }
                    }
                    try requireReport()
                    // The one-question grant covers one result alone. The local explanation reads the newest page, as on Windows.
                    latestPage = try await ReportAIContext.analysisResults(viewer:viewer, document:reportInFront, offset:0, latestOnly:singleResult)
                    try requireReport()
                    if localExplanation, let latestPage {
                        try answerLocally(WorksheetEconomy.pairedExplanation(latestPage) ?? WorksheetEconomy.otherResult)
                        return
                    }
                }
                if shared { try await context.prepareWorksheetRead(for: question) }
                var approved = usesSnapshots ? try await context.approvedSnapshot() : nil
                if singleResult {
                    guard let latestPage else { throw AIDataFailure.changed }
                    approved?.records = [latestPage]
                } else if provider == .copilot && !currentQuestionOnly && !shared && !chat.hasSharedWorkbook && reportInFront == nil
                            && approved?.records.isEmpty == true && chat.conversationKey == continuationKey {
                    // A Work IQ conversation continues only while nothing is shared (Windows CopilotScope).
                    approved?.conversationKey = continuationKey
                }
                if let deliver = approved?.delivered {
                    approved?.delivered = {
                        deliver()
                        if shared { chat.hasSharedWorkbook = true }
                        if let index = chat.messages.firstIndex(where: { $0["id"] == questionID }) {
                            chat.messages[index]["pendingDelivery"] = nil
                        }
                    }
                }
                // The program's own lines are made as the question is sent, where Windows makes them: the displayed level
                // of the limits of agreement is read from the allowed report's own results.
                let questionNotes = shared && (!usesSnapshots || reportInFront != nil) ? await Self.questionNotes(reportInFront:reportInFront,chat:chat,viewer:viewer,
                                                                      workbook:workbook,context:context) : []
                try context.check()
                let reference: String
                if provider == .gemini {
                    // Only a confirmed worksheet question carries the method list to Gemini (Windows 5.4.12).
                    reference = shared && !singleResult && !(reportInFront != nil && GeminiClient.isExplanation(question))
                        ? Self.methodListHeading + "\n" + Self.methodsByMenu(viewer.worksheetAIMethods) : ""
                } else if singleResult {
                    reference = "Only the latest displayed analysis result was approved for this question. No workbook data or earlier chat is available."
                } else {
                    reference = answersReference
                        + (await selectionReference(workbook, shared: shared && context.snapshotNotice == nil, questionOnly: currentQuestionOnly, notTwoColumns: notTwoColumns))
                        + methodReference(helpTopic:helpTopic)
                }
                try context.check()
                // Without sharing, tool failures must not reveal private workbook details.
                let reply = try await viewer.aiService.converse(context: reference,
                    messages: singleResult ? Array(messages.suffix(1)) : currentQuestionOnly ? [visibleRow] : messages,
                    tools: tools, purpose: .worksheet,
                    progress: progress, toolHandler: handler, toolDelivered: delivered,
                    guidanceRefusal: shared ? nil : WorksheetAIDistribution.questionOnlyRefusal, worksheetScope: singleResult ? .conversation : scope,
                    questionNotes: questionNotes, recipient: recipient, providerContext: approved,
                    modelReported: { [weak self] model in
                        if let self, self.acceptsRequest(token) { self.answeringModel = model }
                    }, questionSent: { [weak self] in
                        sent = true
                        // A shared workbook whose cells could not go with the question is said as the question goes
                        // (Windows 5.4.13), and again where the reply ends.
                        if let self, self.requestID == token, self.workbookID == workbook.id, let omitted = context.snapshotNotice {
                            self.warn(omitted)
                        }
                    }, geminiActivity: { [weak self] now in
                        if let self, self.acceptsRequest(token) { self.replyActivity.gemini = now }
                    })
                try context.check()
                if usesSnapshots, shared, let reportInFront { chat.reportForNotes = reportInFront.id }
                // A turn that ended on StatsDirect's question about the report shows that question, not the assistant's words.
                if let report = staged.reportToAsk {
                    askToReadReport(report.document, revision: report.revision, questionID: questionID,
                                    in: chat, context: context, replyID: replyID, workbook: workbook)
                    return
                }
                var row = ["id": replyID, "role": "assistant", "text": reply.text,
                           "reads": Self.encode(context.reads), "fromReport": fromReport ? "true" : "false"]
                // A fixed nominal answer can lead to a local follow-up when the assistant tries to
                // repeat a card. Do not repeat that follow-up after the user answers it in text.
                if !typed, staged.declinedRedundantCard, !staged.waiting, context.reads.isEmpty,
                   WorksheetAIMarkers.read(reply.text).ids.isEmpty,
                   ConversationRScript.blocks(reply.text).isEmpty, let next = confirmedAnswers?.nextNominalQuestion {
                    row["text"] = next
                    row["local"] = "true"
                }
                chat.awaitsMethodDetail = !staged.waiting && confirmedAnswers != nil
                    && WorksheetAIMarkers.read(reply.text).ids.isEmpty
                    && row["text"]?.contains("?") == true
                if describesStudy { chat.awaitsStudyDescription = false }
                // A reply that tried to use worksheet inputs without receiving any can still explain the method.
                context.attachWorksheetInputs(to: &row)
                if staged.requestedWorksheetData && context.rData.isEmpty { row["unavailableRInputs"] = "true" }
                // The reply names the model that answered, as Learning's does. A message StatsDirect wrote keeps its plain label.
                if row["local"] == nil { row["model"] = reply.model }
                chat.messages.append(row)
                if let card = staged.clarification, workbookID == workbook.id {
                    clarification = (card, workbook.id)
                    issueGuidanceToken()
                }
                // A staged interval card reads the selection as it now stands, not as it was when the card was staged.
                if let kind = staged.distribution, workbookID == workbook.id {
                    distribution = (WorksheetAIDistribution(kind: kind), workbook.id)
                    issueGuidanceToken()
                }
                // The early line about the allowance, once for each window, shows under the conversation when it is due.
                // A shared workbook whose cells could not go with the question is said here, where the reply ends.
                let allowance = viewer.aiService.takeAllowanceWarning(for: recipient)
                if let unsent = context.snapshotNotice { warn(allowance.map { unsent + " " + $0 } ?? unsent) }
                else if let allowance { showNotice(allowance) }
                else { showNotice("") }
            } catch {
                // The receipt survives a reply that stops or fails once cells have been read, as on Windows. Its fields
                // stay in the app: ChatGPTTutor sends only each row's role and text.
                let stopped = Task.isCancelled || error is CancellationError
                // A question that never left this Mac is not part of the conversation, so no later question takes it along,
                // whatever stopped it. A question about a report stays on this Mac until its own Yes, as on Windows.
                let accountChanged = error is AIRecipientChanged
                if !sent, resuming == nil || accountChanged {
                    // The box can already hold the user's next draft. A copy of this question then stays in its own
                    // conversation, marked as never sent (Windows 5.4.13): before, it was lost.
                    let draft = conversation === chat ? input.string : chat.draft
                    if !accountChanged, typed, resuming == nil, !draft.isEmpty, draft != question,
                       let index = chat.messages.firstIndex(where: { $0["id"] == visibleID }) {
                        chat.messages[index] = Self.unsentQuestion(question, id: visibleID)
                    } else {
                        chat.messages.removeAll { $0["id"] == visibleID }
                    }
                    if conversation !== chat, chat.draft.isEmpty { chat.draft = question }
                }
                // A question that Microsoft Copilot, Claude or Google Gemini was sent and did not answer stays in the transcript,
                // with any receipt of what was read for it. Neither goes before the same question sent again, so that it is not
                // sent, and paid for, a second time (Windows 5.4.13).
                let unanswered = sent && !accountChanged && usesSnapshots && partial.isEmpty
                if unanswered, let index = chat.messages.firstIndex(where: { $0["id"] == questionID }) {
                    chat.messages[index][Self.unansweredAttempt] = "true"
                }
                if stopped, chat.confirmed, let report = staged.reportToAsk {
                    // StatsDirect stopped the turn itself, to ask whether the report may be read.
                    askToReadReport(report.document, revision: report.revision, questionID: questionID,
                                    in: chat, context: context, replyID: replyID, workbook: workbook)
                    return
                }
                let reads = Self.encode(context.reads)
                // Why a Gemini reply ended stays beside its question (Windows 5.4.12). It is never sent with a later one.
                // A blocked request with nothing shared says how to share, naming the sharing button as it reads (Windows 5.4.17).
                let turnReason = provider == .gemini && !stopped ? (error as? GeminiFailure).flatMap { $0.kind == .turn ? $0.message : nil } : nil
                // The conversation then also names the Help page closest to the question (Windows 5.4.18): Gemini cannot search
                // StatsDirect Help. The line under the question box says the same without the page.
                let sharingButtonWords = currentQuestionOnly ? "Question only" : "Workbook not shared"
                let nothingShared = !shared && !singleResult
                let geminiLine = turnReason.map {
                    GeminiText.failureText($0, nothingShared: nothingShared, worksheetButton: sharingButtonWords, report: false)
                }
                let geminiReason = geminiLine.map {
                    $0 + GeminiText.helpLink(turnReason ?? "", nothingShared: nothingShared, question: question, help: self.viewer.helpFolder)
                }
                if !partial.isEmpty {
                    // An incomplete reply: its completed code can still be copied, or opened in R for review, as on Windows
                    // (ScriptAIPane.cs). It keeps the worksheet values read for it, which that code may use. A blank line puts
                    // the mark in a paragraph of its own, as Learning and Windows do, wherever the reply stopped.
                    var row = ["id": replyID, "role": "assistant", "text": partial + ConversationRScript.closingFence(partial) + "\n\n[Reply stopped before completion.]"
                                   + (geminiReason.map { " " + $0 } ?? ""),
                               "incomplete": "true", "reads": reads]
                    if !answeringModel.isEmpty { row["model"] = answeringModel }
                    context.attachWorksheetInputs(to: &row)
                    if staged.requestedWorksheetData && context.rData.isEmpty { row["unavailableRInputs"] = "true" }
                    chat.messages.append(row)
                } else if sent, let geminiReason {
                    chat.messages.append(["id": replyID, "role": "assistant", "text": geminiReason, "incomplete": "true",
                                          "permissionAcknowledgment": "true"])
                } else if !context.reads.isEmpty {
                    var row = ["id": replyID, "role": "assistant", "text": stopped ? Self.stoppedBeforeText : Self.noReply,
                               "incomplete": "true", "reads": reads]
                    if unanswered { row[Self.unansweredAttempt] = "true" }
                    chat.messages.append(row)
                }
                if stopped {
                    // An example workbook that changed during the reply stopped it (reviewExampleSharing). The notice that
                    // says why its sharing is off stays: the notice about the stop would replace it a moment later.
                    let explainsSharing = notice.stringValue == Self.exampleChangedNotice || notice.stringValue == Self.visibilityNotice
                    // As on Windows, the question waits in the composer unless something else was typed since.
                    if input.string.isEmpty, workbookID == workbook.id {
                        input.string = question; chat.draft = question
                        if !explainsSharing { showNotice("Reply stopped. Your question is kept here.") }
                    } else if !explainsSharing { showNotice("Reply stopped.") }
                } else {
                    // The allowance and busy sentences say that the question is back only when it has been put back.
                    let back = conversation === chat && input.string.isEmpty
                    if back { input.string = question; chat.draft = question }
                    // A question that never left says so where it cannot be missed.
                    showNotice(geminiLine ?? AIConnectionText.failure(error, questionBack: back), warning: !sent)
                }
            }
        }
        // The visible Yes is an acknowledgement, not another copy of the user’s question.
        chat.messages.append(visibleRow)
        chat.binding.bind(recipient)
        showNotice("")
        render()
        reveal(transcript.view)
        return true
    }

    /// StatsDirect's question about the report is its card alone (Windows AskToReadReport): no assistant message is added
    /// for it, so the report's title is never sent. A turn that had already read worksheet cells keeps a line for its Data
    /// used note. The question the user asked stays in the conversation.
    private func askToReadReport(_ report: Document, revision: Int, questionID: String, in chat: Conversation,
                                 context: ScriptAIContext, replyID: String, workbook: Document) {
        if !context.reads.isEmpty {
            chat.messages.append(["id": replyID, "role": "assistant", "text": Self.worksheetReadBeforeReportNote,
                                  "reads": Self.encode(context.reads)])
        }
        partial = ""
        if conversation === chat, workbookID == workbook.id, viewer.documents.contains(where: { $0 === report }) {
            distribution = nil
            if mayOfferLatestResult(chat), let recipient = viewer.aiService.recipient {
                clarification = (.latestPermission(for:report, revision:revision, questionID:questionID,
                                                    provider:viewer.aiService.provider, recipient:recipient), workbook.id)
            } else {
                clarification = (.reportPermission(for: report, revision: revision, questionID: questionID), workbook.id)
            }
            issueGuidanceToken()
        }
        showNotice("")
    }

    /// Yes on a read request resumes the original question. Yes on an interpretation offer starts that interpretation.
    /// Without an account the card stays for after the sign-in, which Yes opens (Windows ScriptAIPane.SendQuestionAsync).
    /// No reads nothing and sends nothing.
    private func answerReportPermission(_ choice: String, token: String, typed: Bool = false) -> Bool {
        guard visible, !isBusy, !TutorPolicy.disabled, token == guidanceToken, let workbook, workbookID == workbook.id,
              let pending = clarification, pending.workbookID == workbook.id, let read = pending.card.reportRead,
              let option = pending.card.options.first(where: { $0.id == choice }), let chat = conversation else { return false }
        if typed {
            input.string = ""
            chat.draft = ""
        }
        cardFocus = false
        guard choice == "yes" else {
            clarification = nil
            appendLocalExchange(option.answer, reply: Self.reportNotReadReply, in: chat, localOnly: true)
            render()
            return false
        }
        let permitted = read.latestRecipient.map { mayOfferLatestResult(chat) && viewer.aiService.recipient == $0 }
            ?? (chat.scope == .workbook)
        guard permitted, let report = viewer.active, report.reportEntries != nil,
              report.id == read.id, read.revision == nil || report.reportRevision == read.revision else {
            clarification = nil
            render()
            showNotice("The report or its sharing changed. Bring the report to the front and send your question again.")
            return false
        }
        guard viewer.aiService.account != nil else {
            if waitingForChatGPT { showNotice(startingMessage) } else { connect() }
            return false
        }
        clarification = nil
        let resume: (questionID: String, acknowledgement: String)?
        let question: String
        if let questionID = read.questionID {
            guard let original = chat.messages.first(where: { $0["id"] == questionID && $0["role"] == "user" })?["text"] else {
                render()
                return false
            }
            resume = (questionID, option.answer)
            question = original
        } else {
            resume = nil
            question = option.answer
        }
        if read.latestRecipient != nil {
            chat.conversationKey = UUID()
            return submit(question, typed:false, resuming:resume, latestGrant:read)
        }
        let inserted = chat.reportsAllowed.insert(read.id).inserted
        if inserted { chat.conversationKey = UUID() }
        if submit(question, typed: false, resuming: resume) { return true }
        if inserted { chat.reportsAllowed.remove(read.id) }
        render()
        return false
    }

    @objc func stop() {
        guard let task else { return }
        stopRequested = true
        task.cancel()
        updateControls()
    }

    private func acceptsRequest(_ token: UUID) -> Bool {
        visible && requestID == token && task?.isCancelled == false
    }

    private func finishRequest(_ token: UUID) {
        guard requestID == token else { return }
        requestID = nil
        task = nil
        stopRequested = false
        partial = ""
        let next = pendingWorkbookID
        pendingWorkbookID = nil
        noteRecipient(viewer.aiService.snapshot())
        if visible, let next, viewer.documents.contains(where: { $0.id == next }) { select(next) }
        render()
    }

    private static func encode(_ reads: [WorksheetAIRead]) -> String {
        (try? JSONEncoder().encode(reads)).map { String(decoding: $0, as: UTF8.self) } ?? "[]"
    }

    private static func decode(_ reads: String) -> [WorksheetAIRead]? {
        try? JSONDecoder().decode([WorksheetAIRead].self, from: Data(reads.utf8))
    }

    private func displayName(for document: Document) -> String {
        func filename(_ doc: Document) -> String { doc.openedFileURL?.lastPathComponent ?? doc.title }
        func folder(_ doc: Document) -> String? { doc.openedFileURL?.deletingLastPathComponent().standardizedFileURL.path }
        let name = filename(document)
        let matches = viewer.documents.filter {
            $0.kind == "grid" && filename($0).caseInsensitiveCompare(name) == .orderedSame
        }
        guard matches.count > 1 else { return name }
        let parent = folder(document)
        let location = parent.map { ($0 as NSString).abbreviatingWithTildeInPath } ?? "Unsaved workbook"
        let copies = matches.filter { folder($0) == parent }
        if copies.count > 1, let index = copies.firstIndex(where: { $0 === document }) {
            return name + "\n" + location + " · Open copy \(index + 1)"
        }
        return name + "\n" + location
    }

    private enum MethodHelpTopic: String {
        case guide = "methods/method_selection.htm"
        case independent = "methods/comparison_of_two_independent_groups.htm"
        case within = "methods/comparison_response_different_conditions.htm"
        case pairedNominal = "methods/methods_paired_nominal_without_order.htm"
        case association = "methods/relationship_two_variables_measured_on_same_group.htm"
        case agreement = "agreement/agreement_analyses.htm"

        var title: String {
            switch self {
            case .guide: return "Method Selection"
            case .independent: return "Comparison of Two Independent Groups"
            case .within: return "Comparison of Response Under Different Conditions"
            case .pairedNominal: return "Paired Nominal Measurements Without Order"
            case .association: return "Relationship Between Two Variables"
            case .agreement: return "Agreement Analyses"
            }
        }
    }

    private func methodReference(helpTopic: MethodHelpTopic?) -> String {
        func text(for topic: MethodHelpTopic) -> String {
            let url = viewer.root.appendingPathComponent("Help/" + topic.rawValue)
            return (try? String(contentsOf: url, encoding: .utf8)).map(LearningWorkspace.plain) ?? ""
        }
        let topic = helpTopic == .guide ? nil : helpTopic
        let guideLimit = topic == nil ? 9_000 : 5_000
        var reference = "Packaged Method Selection guide:\n" + String(text(for: .guide).prefix(guideLimit))
        if let topic {
            reference += "\n\nPackaged \(topic.title) guide (\(topic.rawValue)):\n" + String(text(for: topic).prefix(5_000))
        }
        let catalogue = viewer.worksheetAIMethods.map { $0.id + ": " + $0.title }.joined(separator: "\n")
        return reference + "\n\nEnabled StatsDirect method catalogue:\n" + String(catalogue.prefix(21_000))
            + "\n\n" + Self.methodListHeading + "\n" + Self.methodsByMenu(viewer.worksheetAIMethods)
    }

    /// Windows 5.4.11 (ChatGPTTutor.Snapshots.cs MethodListHeading, WorksheetCommandPicker.Catalogue): StatsDirect's
    /// methods by menu, a line for each menu, in the menus' own words and order, for the assistant to name methods and
    /// say where they are. Windows gives it to Claude and Microsoft Copilot, which there have no tool to look a method
    /// up. On the Mac no assistant has such a tool, so all three are given it, after the catalogue of IDs and titles;
    /// each name is followed by its catalogue ID in square brackets, which ties the two lists together. It holds
    /// nothing of the user's.
    static let methodListHeading = "StatsDirect's methods, by menu:"
    static func methodsByMenu(_ commands: [WorksheetCommand]) -> String {
        // A menu's dots, which say that a dialog follows, are not part of a method's name.
        func trimmed(_ text: String) -> String {
            var name = Substring(text)
            while let last = name.last, last == "." || last == "…" || last == " " { name.removeLast() }
            return String(name)
        }
        var menus: [(path: String, names: [String])] = []
        for command in commands {
            let name = trimmed(command.label) + " [" + command.id + "]"
            let path = command.path.map(trimmed).joined(separator: " › ")
            if let at = menus.firstIndex(where: { $0.path == path }) {
                if !menus[at].names.contains(name) { menus[at].names.append(name) }
            } else {
                menus.append((path, [name]))
            }
        }
        return menus.map { $0.path + ": " + $0.names.joined(separator: "; ") }.joined(separator: "\n")
    }

    private func latestReply() -> [String: String]? {
        guard let reply = conversation?.messages.last, reply["role"] == "assistant", reply["incomplete"] != "true" else { return nil }
        return reply
    }

    private func render() {
        let latest = latestReply()
        let empty = workbook.map { !hasData($0) } ?? false
        // An emptied workbook drops its card and offers no methods, as on Windows, whose ClearWorksheetAnalysis also clears the
        // notice line (ScriptAIPane.WorksheetAnalysis.cs:219, :441-445).
        if empty, clarification?.card.reportID == nil, clarification?.workbookID == workbookID || distribution?.workbookID == workbookID {
            if clarification?.workbookID == workbookID { clarification = nil }
            if distribution?.workbookID == workbookID { distribution = nil }
            showNotice("")
        }
        for button in methods.arrangedSubviews { methods.removeArrangedSubview(button); button.removeFromSuperview() }
        if !isBusy, offer == nil, !empty, let latest, latest["fromReport"] != "true",
           latest["id"] != conversation?.usedMethodReply, let reply = latest["text"] {
            let catalogue = viewer.worksheetAIMethods
            var seen = Set<String>()
            for id in WorksheetAIMarkers.read(reply).ids {
                guard seen.insert(id).inserted, let method = catalogue.first(where: { $0.id == id }) else { continue }
                let button = WorksheetAIWrappingButton(title: method.title, target: self, action: #selector(pickMethod(_:)))
                button.identifier = NSUserInterfaceItemIdentifier(id)
                button.setAccessibilityHelp(method.isGuide ? "Review what this guide does before it opens."
                                            : "Review the selection and report destination for this analysis.")
                // Some titles are wider than the narrowest pane ("Friedman and Cochran (nonparametric two-way ANOVA) tests").
                button.wrapsTitle = true
                button.availableTitleWidth = availableChoiceWidth
                methods.addArrangedSubview(button)
                button.widthAnchor.constraint(lessThanOrEqualTo: methods.widthAnchor).isActive = true
                if methods.arrangedSubviews.count == 4 { break }
            }
        }
        methods.isHidden = methods.arrangedSubviews.isEmpty
        // Hidden with the keyboard focus on it, the offer gives the focus to the next shown control of the key view chain: when
        // that focus is the card's to pass on, it still counts as left on the card (focusLeftOnCard).
        let passing = cardFocus && (viewer.window.firstResponder as? NSView)?.isDescendant(of: offerPanel) == true
        offerPanel.isHidden = offer == nil
        if passing, offerPanel.isHidden { offerFocusMovedTo = viewer.window.firstResponder }
        renderGuidance(refreshTranscript: false)
        var rows: [[String: Any]] = (conversation?.messages ?? []).map { row in
            let body = row["text"] ?? ""
            let stripped = row["role"] == "assistant" ? WorksheetAIMarkers.read(body).text : body
            var shown: [String: Any] = ["id": row["id"] ?? "", "role": row["role"] ?? "assistant",
                                        "text": row["aiBoundary"] == "true" ? AIConnectionText.earlierMessagesStay(viewer.aiService.snapshot()) : stripped,
                                        "context": row["context"] ?? ""]
            // A reply stopped before it was complete keeps Copy and Open in R on its completed code, as on Windows.
            if row["incomplete"] == "true" { shown["incomplete"] = true }
            if row["local"] == "true" { shown["local"] = true }
            if let model = row["model"], !model.isEmpty { shown["model"] = model }
            if row["unavailableRInputs"] == "true" { shown["unavailableRInputs"] = true }
            if let notice = row["subsetNotice"] { shown["subsetNotice"] = notice }
            if row["role"] == "assistant", let reads = row["reads"].flatMap(Self.decode), !reads.isEmpty {
                shown["dataUsed"] = reads.map(\.line)
            }
            if row["role"] == "assistant", let data = row["decision"]?.data(using: .utf8),
               let record = (try? JSONSerialization.jsonObject(with: data)) as? [String: String] {
                shown["worksheetDecision"] = record
            }
            return shown
        }
        if !partial.isEmpty, let requestID {
            rows.append(["id": requestID.uuidString, "role": "assistant", "text": WorksheetAIMarkers.read(partial).text, "pending": true])
        }
        let showStarters = canShowWorkbookStarters
        if showStarters, !renderedStarters { reveal(transcript.view) }
        renderedEmpty = empty
        renderedStarters = showStarters
        transcript.render(["generation": conversation?.generation ?? "", "messages": rows, "collapseR": true,
                           "worksheetStarters": showStarters,
                           "worksheetActions": inlineActions(),
                           "introduction": empty ? "This workbook is empty."
                               : guideStaysHere ? "What statistical question would you like to ask?"
                               : "Ask for help analysing this workbook. You can choose a method, review the selection and run it locally."])
        updateControls()
    }

    func setNativeActionFallback(_ shown: Bool) {
        guard nativeActionFallback != shown else { return }
        nativeActionFallback = shown
        // The offer goes above the sharing options; the guidance and the methods go below the conversation.
        let parts: [(NSView, NSView?)] = [(offerPanel, sharingPanel), (guidance, nil), (methods, nil)]
        if shown {
            paneStack.detachesHiddenViews = false
            defer { paneStack.detachesHiddenViews = true }
            for (part, before) in parts {
                if let before {
                    guard let index = paneStack.arrangedSubviews.firstIndex(of: before) else { continue }
                    paneStack.insertArrangedSubview(part, at: index)
                } else {
                    paneStack.addArrangedSubview(part)
                }
                let width = part.widthAnchor.constraint(equalTo: paneStack.widthAnchor)
                width.isActive = true
                nativeActionWidths.append(width)
            }
        } else {
            NSLayoutConstraint.deactivate(nativeActionWidths)
            nativeActionWidths.removeAll()
            for (part, _) in parts {
                paneStack.removeArrangedSubview(part)
                part.removeFromSuperview()
            }
        }
        linkKeyViews()
        refreshInlineActions()
    }

    private func refreshInlineActions() {
        if let generation = conversation?.generation {
            transcript.updateWorksheetActions(inlineActions(), generation: generation)
        }
    }

    /// Project the displayed controls into the conversation. Both presentations retain the same actions and guards.
    private func inlineActions() -> [[String: Any]] {
        inlineButtons.removeAll(keepingCapacity: true)
        guard !nativeActionFallback, visible, !isBusy, !TutorPolicy.disabled else { return [] }
        var cards: [[String: Any]] = []
        func add(_ id: String, _ label: String, _ token: String, _ part: NSStackView) {
            guard !part.isHidden else { return }
            var items: [[String: Any]] = []
            func collect(_ view: NSView) {
                guard !view.isHidden else { return }
                if let stack = view as? NSStackView { stack.arrangedSubviews.forEach(collect); return }
                guard let name = view.identifier?.rawValue else { return }
                if let figure = view as? WorksheetAIPlotLabel {
                    if let plot = figure.plot { items.append(["kind": "plot", "id": name, "plot": plot.payload]) }
                } else if let field = view as? NSTextField, !field.stringValue.isEmpty {
                    var item: [String: Any] = ["kind": "text", "id": name, "text": field.stringValue]
                    if name.hasSuffix("-feedback") { item["emphasis"] = "status" }
                    else if name.contains("-hint-") { item["emphasis"] = "secondary" }
                    else if name.hasSuffix("-pairing") || name.hasSuffix("-question") || name == "worksheet-ai-confirmation" {
                        item["emphasis"] = "heading"
                    }
                    items.append(item)
                } else if let button = view as? NSButton {
                    let key = id == "methods" ? "worksheet-ai-method-" + name : name
                    inlineButtons[key] = (token, button)
                    var item: [String: Any] = ["kind": "button", "id": key, "text": button.title, "enabled": button.isEnabled]
                    if let help = button.accessibilityHelp(), !help.isEmpty { item["help"] = help }
                    if let expanded = (button as? WorksheetAIChoiceButton)?.expanded { item["expanded"] = expanded }
                    items.append(item)
                }
            }
            part.arrangedSubviews.forEach(collect)
            if !items.isEmpty { cards.append(["id": id, "label": label, "token": token, "items": items]) }
        }
        if let offer { add("confirm", "Proposed worksheet method", offer.id, offerPanel) }
        else if !guidance.isHidden {
            if !clarifyBox.isHidden { add("clarify", "Analysis question", guidanceToken, clarifyBox) }
            else if !distributionBox.isHidden, let card = distribution?.card {
                let kind = card.kind == .choose ? "choose" : card.kind == .paired ? "paired-interval" : "independent-interval"
                add(kind, card.accessibilityLabel, guidanceToken, distributionBox)
            } else { add("compare", "Choose a worksheet method", guidanceToken, compareRow) }
        }
        if let id = latestReply()?["id"] { add("methods", "Suggested methods", guidanceToken + ":" + id, methods) }
        return cards
    }

    private func chooseInlineAction(generation: String, token: String, id: String) {
        guard !nativeActionFallback, visible, !isBusy, !TutorPolicy.disabled, conversation?.generation == generation,
              let command = inlineButtons[id], command.token == token, command.button.isEnabled,
              let action = command.button.action else { return }
        NSApp.sendAction(action, to: command.button.target, from: command.button)
    }

    /// One card at a time, as on Windows, and none while a reply runs or a method waits for confirmation.
    private func renderGuidance(refreshTranscript: Bool = true) {
        defer {
            linkKeyViews()
            if refreshTranscript { refreshInlineActions() }
        }
        // Drawing the card again (a new token) must not drop the keyboard focus on one of its answers, and focus on a card
        // that goes passes to whatever is drawn in its place.
        let focused = (viewer.window.firstResponder as? WorksheetAIChoiceButton).flatMap {
            $0.isDescendant(of: clarifyBox) || $0.isDescendant(of: distributionBox) ? $0.choice : nil
        }
        let follows = focused != nil || cardFocus && focusLeftOnCard
        for box in [clarifyBox, distributionBox] {
            for part in box.arrangedSubviews { box.removeArrangedSubview(part); part.removeFromSuperview() }
        }
        // Nothing is drawn while an offer or a reply is shown: focus on a card that goes waits for the offer to take it. It
        // does not follow a card across a reply, as on Windows.
        // The question about a report does not depend on what the workbook holds (Windows VisibleWorksheetAction).
        let asksAboutReport = clarification.map { $0.card.reportID != nil && $0.workbookID == workbookID } ?? false
        guard visible, !isBusy, offer == nil, !TutorPolicy.disabled, let workbook, hasData(workbook) || asksAboutReport else {
            for part in [compareRow, clarifyBox, distributionBox] { part.isHidden = true }
            guidance.isHidden = true
            drawnGuidance = ""
            if follows, canShowWorkbookStarters {
                passCardFocus(to: transcript.web)
                transcript.focusWorksheetStarter()
                cardFocus = false
            } else if focused != nil, !isBusy { cardFocus = true }
            return
        }
        let card = clarification.flatMap { $0.workbookID == workbook.id ? $0.card : nil }
        let decision = card != nil ? nil : distribution.flatMap { $0.workbookID == workbook.id ? $0.card : nil }
        compareRow.isHidden = card != nil || decision != nil || conversation?.showsMethodChoices != true
        clarifyBox.isHidden = card == nil
        // An interval card is drawn once the selection has been read for it.
        distributionBox.isHidden = decision.map { $0.kind != .choose && $0.check == nil } ?? true
        guidance.setAccessibilityLabel(card != nil ? "Analysis question"
            : decision?.accessibilityLabel ?? "Choose a worksheet method")
        if let decision, !distributionBox.isHidden { drawDistribution(decision, focused: focused, follows: follows) }
        if let card {
            let question = NSTextField(wrappingLabelWithString: card.question)
            question.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-clarification-question")
            clarifyBox.addArrangedSubview(question)
            question.widthAnchor.constraint(equalTo: clarifyBox.widthAnchor).isActive = true
            var restored = false
            for option in card.options {
                let button = WorksheetAIChoiceButton(title: option.label, target: self, action: #selector(chooseAnswer(_:)))
                button.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-choice-" + option.id)
                button.token = guidanceToken
                button.choice = option.id
                button.wrapsTitle = true
                button.availableTitleWidth = availableChoiceWidth
                clarifyBox.addArrangedSubview(button)
                button.widthAnchor.constraint(lessThanOrEqualTo: clarifyBox.widthAnchor).isActive = true
                if let hint = option.hint {
                    let detail = NSTextField(wrappingLabelWithString: hint)
                    detail.font = .systemFont(ofSize: NSFont.smallSystemFontSize)
                    detail.textColor = .secondaryLabelColor
                    detail.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-hint-" + option.id)
                    clarifyBox.addArrangedSubview(detail)
                    detail.widthAnchor.constraint(equalTo: clarifyBox.widthAnchor).isActive = true
                    button.setAccessibilityHelp(hint)
                }
                if option.id == focused { restored = viewer.window.makeFirstResponder(button) }
            }
            // Focus on an offer drawn over the question, ended with the keyboard, passes to its first answer, as on Windows.
            if follows, !restored, let first = clarifyBox.arrangedSubviews.first(where: { $0 is WorksheetAIChoiceButton }) {
                passCardFocus(to: first)
            }
        }
        guidance.isHidden = [compareRow, clarifyBox, distributionBox].allSatisfy(\.isHidden)
        // A card, question or set of choices drawn in place of what was shown is scrolled into view in a short pane, as Windows'
        // conversation follows a card it adds; the same one drawn again, with a new token, a new reading or feedback, is not.
        let drawn = guidance.isHidden ? "" : card?.question ?? decision?.kind.rawValue ?? "choices"
        if drawn != drawnGuidance {
            drawnGuidance = drawn
            if !drawn.isEmpty, nativeActionFallback { reveal(guidance) }
        }
        // An interval card not yet read takes the focus when its reading is drawn.
        guard !guidance.isHidden else { if focused != nil { cardFocus = true }; return }
        // Focus that was on a card that has gone moves to the first of the general choices, as on Windows.
        if follows, card == nil, decision == nil, let first = compareRow.arrangedSubviews.first {
            passCardFocus(to: first)
        }
        cardFocus = false
    }

    /// Gives the focus that was on a card to `target`, drawn in its place, once the target is in the window: a stack view
    /// attaches a part shown again only when it next lays out. In a short pane the target is scrolled into view.
    private func passCardFocus(to target: NSView) {
        if target.window == nil { view.layoutSubtreeIfNeeded() }
        viewer.window.makeFirstResponder(target)
        reveal(target)
    }

    /// In a pane shorter than its controls (the window at its minimum size), scrolls `part` into view once what is being drawn has
    /// been laid out, then the button with the keyboard focus if the pane has it: a card, question or offer drawn in place of what was
    /// shown, and the control the focus passes to. Nothing scrolls in a pane tall enough, or once the part has gone. The newest part
    /// asked for wins.
    private func reveal(_ part: NSView) {
        let scheduled = revealTarget != nil
        revealTarget = part
        guard !scheduled else { return }
        Task { @MainActor [weak self] in
            guard let self, let part = self.revealTarget else { return }
            self.revealTarget = nil
            guard self.visible, part.window === self.viewer.window, !part.isHiddenOrHasHiddenAncestor else { return }
            self.view.layoutSubtreeIfNeeded()
            part.scrollToVisible(part.bounds)
            if let focused = self.viewer.window.firstResponder as? NSButton, focused.isDescendant(of: self.view), !focused.isHiddenOrHasHiddenAncestor {
                focused.scrollToVisible(focused.bounds)
            }
        }
    }

    /// Tab and Shift-Tab take the keyboard through the pane in its visual order, as through Help's toolbar (HelpPane
    /// linkNavigationKeyViews): from the header through the conversation and its choices to the reply field and its buttons.
    /// The pane joins the window after the window has made its
    /// key view loop, so without this Tab reaches nothing in it. Linked again whenever the choices are drawn, as a card's and the
    /// methods' buttons are made for each drawing; hidden and disabled controls keep their place, and AppKit's Tab passes over
    /// them, so what updateControls shows or enables needs no new link. The rest of the window's key view loop is left as it is.
    private func linkKeyViews() {
        var controls: [NSView] = []
        func collect(_ part: NSView) {
            if part is NSButton || part === input || part === transcript.web { controls.append(part); return }
            if let stack = part as? NSStackView { stack.arrangedSubviews.forEach(collect) }
            else if let scroll = part as? NSScrollView { if let document = scroll.documentView { collect(document) } }
            else { part.subviews.forEach(collect) }
        }
        view.subviews.forEach(collect)
        for (previous, next) in zip(controls, controls.dropFirst()) { previous.nextKeyView = next }
    }

    /// A distribution card as Windows lays it out (Learning/conversation.mjs): its paragraphs, the recommendation under
    /// its heading, any feedback, then its choices, whose titles wrap to the card's width. `follows`: the keyboard focus
    /// was on the card, or on what this card replaces.
    private func drawDistribution(_ card: WorksheetAIDistribution, focused: String?, follows: Bool) {
        func paragraph(_ text: String, _ id: String) -> NSTextField {
            let field = NSTextField(wrappingLabelWithString: text)
            field.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-distribution-" + id)
            distributionBox.addArrangedSubview(field)
            field.widthAnchor.constraint(equalTo: distributionBox.widthAnchor).isActive = true
            return field
        }
        if let question = card.question { _ = paragraph(question, "question") }
        for (index, line) in card.lines.enumerated() { _ = paragraph(line, "line-\(index)") }
        if let question = card.pairingQuestion {
            paragraph(question, "pairing").font = .boldSystemFont(ofSize: NSFont.systemFontSize)
        } else if let check = card.check, let recommendation = check.recommendation {
            let size = NSFont.systemFontSize
            let text = NSMutableAttributedString(string: (check.suggestedBranch != nil ? "Suggested branch" : "Review the differences") + "\n",
                                                 attributes: [.font: NSFont.boldSystemFont(ofSize: size)])
            text.append(NSAttributedString(string: recommendation, attributes: [.font: NSFont.systemFont(ofSize: size)]))
            paragraph("", "recommendation").attributedStringValue = text
        }
        if let advice = card.plotAdvice { _ = paragraph(advice, "plot-advice") }
        if let plot = card.plot {
            // Under the card's results and above its feedback and choices, where Windows' page appends the figure.
            let figure = WorksheetAIPlotLabel(wrappingLabelWithString: plot.summary)
            figure.plot = plot
            figure.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-distribution-plot")
            distributionBox.addArrangedSubview(figure)
            figure.widthAnchor.constraint(equalTo: distributionBox.widthAnchor).isActive = true
        }
        if let feedback = card.feedback ?? card.caution {
            paragraph(feedback, "feedback").font = .systemFont(ofSize: NSFont.systemFontSize, weight: .semibold)
        }
        var restored = false
        for (choice, title) in card.buttons {
            let button = WorksheetAIChoiceButton(title: title, target: self, action: #selector(chooseCard(_:)))
            button.identifier = NSUserInterfaceItemIdentifier("worksheet-ai-card-" + choice)
            button.token = guidanceToken
            button.choice = choice
            button.wrapsTitle = true
            button.availableTitleWidth = availableChoiceWidth
            if choice == card.check?.suggestedBranch { button.font = .boldSystemFont(ofSize: NSFont.systemFontSize) }
            if choice == "plot" {
                button.expanded = card.plot != nil
                button.setAccessibilityExpanded(card.plot != nil)
            }
            distributionBox.addArrangedSubview(button)
            button.widthAnchor.constraint(lessThanOrEqualTo: distributionBox.widthAnchor).isActive = true
            if choice == focused { restored = viewer.window.makeFirstResponder(button) }
        }
        // As on Windows, focus that was on the card moves to its first choice when its own choice has gone, and so does focus
        // that was on the card or offer this one replaces.
        if follows, !restored, let first = distributionBox.arrangedSubviews.first(where: { $0 is WorksheetAIChoiceButton }) {
            passCardFocus(to: first)
        }
    }

    @objc private func chooseCard(_ button: WorksheetAIChoiceButton) {
        let choice = button.choice, token = button.token
        cardFocus = (viewer.window.firstResponder as? NSView)?.isDescendant(of: distributionBox) == true
        Task { @MainActor [weak self] in _ = await self?.answerCard(choice, token: token) }
    }

    /// One choice on the distribution card (Windows ChooseWorksheetAction). As for the clarifying question, a token
    /// from an earlier card refuses the click, and so does any difference between the live grid and the selection and
    /// revisions the card was drawn for: the card is then read and drawn again, and the click is dropped. With another document
    /// in front of the workbook the click is refused with Windows' notice and the card kept (inFront). Returns whether the click
    /// was taken.
    @discardableResult
    func answerCard(_ choice: String, token: String) async -> Bool {
        func current() -> (Document, WorksheetAIDistribution)? {
            guard visible, !isBusy, offer == nil, !TutorPolicy.disabled, token == guidanceToken, let workbook, workbookID == workbook.id,
                  let shown = distribution, shown.workbookID == workbook.id else { return nil }
            // Refuse a branch that contradicts the card's counts or pending pairing decision even if a hidden
            // choice arrives. Other hidden controls are ignored.
            let isBranch = shown.card.check != nil && WorksheetAIDistribution.branches.contains(choice)
            guard isBranch || shown.card.buttons.contains(where: { $0.choice == choice }) else { return nil }
            return (workbook, shown.card)
        }
        guard let before = current(), inFront(before.0), let expected = guidanceFingerprint else { return false }
        let live = await selectionFingerprint(before.0)
        guard let (workbook, card) = current(), workbook === before.0 else { return false }
        guard live == expected else {
            issueGuidanceToken(changed: true)
            renderGuidance()
            return false
        }
        guard inFront(workbook) else { return false }
        // As on Windows, a choice the card takes clears the notice line (ScriptAIPane.WorksheetAnalysis.cs:402).
        switch choice {
        case "paired", "independent":
            if let chat = conversation, chat.clarificationAnswers.value(for: "scale") == "interval" {
                // An explicit design change replaces a goal carried by the scale card.
                chat.clarificationAnswers.record(choice == "paired" ? "within" : "independent", for: "goal")
                chat.clarificationAnswers.record("interval", for: "scale")
                chat.clarificationAnswers.record(choice, for: "design")
            } else if choice == "paired", card.pairingQuestion != nil {
                conversation?.clarificationAnswers.record("within", for: "goal")
            }
            distribution = (WorksheetAIDistribution(kind: choice == "paired" ? .paired : .independent), workbook.id)
            issueGuidanceToken()
            showNotice("")
            renderGuidance()
        case "back":
            // The study-design question for the same selection: a new token, and the fingerprint just matched.
            distribution = (WorksheetAIDistribution(kind: .choose), workbook.id)
            guidanceToken = UUID().uuidString
            showNotice("")
            renderGuidance()
        case "plot":
            // Windows 5.3.43 (ScriptAIPane.WorksheetAnalysis.cs, "plot"): the button shows the plot of the card's own selection,
            // or hides it. The card keeps no differences, so they are read again with the click fingerprint of the same call,
            // and a selection that is no longer the card's refuses the click as it refuses a branch. The card keeps its
            // reading and its feedback and takes a new token.
            var updated = card
            if card.plot != nil { updated.plot = nil }
            else {
                guard await mayCheckSelection(workbook) else { return false }
                guard let read = await readPlot(workbook) else { return false }
                guard token == guidanceToken, offer == nil, distribution?.workbookID == workbook.id, distribution?.card.kind == card.kind else { return true }
                guard inFront(workbook) else { return false }
                guard read.fingerprint == expected else {
                    issueGuidanceToken(changed: true)
                    renderGuidance()
                    return false
                }
                guard let plot = read.plot else { showCardFeedback(read.refusal ?? "The worksheet could not be read. Try again."); return true }
                updated.plot = plot
            }
            distribution = (updated, workbook.id)
            guidanceToken = UUID().uuidString
            showNotice("")
            renderGuidance()
        case "check":
            // A check redraws the live evidence. Only the explicit Yes to an equal-size pairing question confirms that
            // selection as independent. A newer selection wins, and another document brought in front refuses the click.
            let read = await readCard(workbook, card.kind, confirm: true)
            let latest = await selectionFingerprint(workbook)
            guard token == guidanceToken, offer == nil, distribution?.workbookID == workbook.id, distribution?.card.kind == card.kind else { return true }
            guard inFront(workbook) else { return false }
            guard latest == expected else {
                issueGuidanceToken(changed: true)
                renderGuidance()
                return false
            }
            switch read {
            case .refused(let message): showCardFeedback(message)
            case .read(let check, let fingerprint, let caution):
                guard fingerprint == expected else {
                    issueGuidanceToken(changed: true)
                    renderGuidance()
                    return false
                }
                distribution = (WorksheetAIDistribution(kind: card.kind, check: check, caution: caution,
                                                        confirmedIndependent: card.pairingQuestion != nil), workbook.id)
                guidanceToken = UUID().uuidString
                guidanceFingerprint = fingerprint
                showNotice("")
                renderGuidance()
            case nil: break
            }
        default:
            guard let check = card.check else { return false }
            // Windows 5.4.11 (ChooseWorksheetAction): a method for two sets of measurements is not offered for three or
            // more. The columns are counted now, with the click fingerprint of the same call: a selection that is no
            // longer the card's refuses the click, as it refuses the plot.
            let mayCheck = await mayCheckSelection(workbook)
            let selected = await selectedMeasurementColumns(workbook)
            guard token == guidanceToken, offer == nil, distribution?.workbookID == workbook.id, distribution?.card.kind == card.kind else { return true }
            guard inFront(workbook), let selected else { return false }
            if let counted = selected.fingerprint, counted != expected {
                issueGuidanceToken(changed: true)
                renderGuidance()
                return false
            }
            let paired = card.kind == .paired
            if let several = WorksheetAIDistribution.severalColumnsFeedback(count: selected.count, span: selected.span, paired: paired, mayCheck: mayCheck) {
                showCardFeedback(several)
                return true
            }
            if card.pairingQuestion != nil {
                showCardFeedback("First say whether the two columns are independent groups or paired measurements.")
                return true
            }
            // A known size refuses the other size's branch; the non-normal branch remains open.
            if let large = check.largeSample, large != (choice == "large"), choice != "non-normal" {
                showCardFeedback(check.conflict ?? "")
                return true
            }
            guard let method = check.methods[choice], viewer.worksheetAIMethods.contains(where: { $0.id == method }) else {
                distribution = nil
                conversation?.showsMethodChoices = true
                render()
                showNotice("That method is unavailable. Choose another method in Analyse.")
                return true
            }
            prepareAnalysis(method, from: OfferOrigin(card: card, workbookID: workbook.id, fingerprint: expected, token: token, branch: choice))
            await offerTask?.value
            // Refused when the card is still shown with its token and no offer took its place: another document came in front
            // while the offer was prepared (prepareAnalysis).
            return offer != nil || guidanceToken != token || distribution?.workbookID != workbook.id
        }
        return true
    }

    /// Feedback on the distribution card keeps its token, as Windows' `with { Feedback }` does: the evidence is unchanged.
    private func showCardFeedback(_ message: String) {
        guard let shown = distribution else { return }
        var card = shown.card
        card.feedback = message
        distribution = (card, shown.workbookID)
        showNotice("")
        renderGuidance()
        // Windows' feedback paragraph is a live region (role="status").
        NSAccessibility.post(element: viewer.window as Any, notification: .announcementRequested,
                             userInfo: [.announcement: message, .priority: NSAccessibilityPriorityLevel.high.rawValue])
    }

    @objc private func chooseAnswer(_ button: WorksheetAIChoiceButton) {
        let choice = button.choice, token = button.token
        Task { @MainActor [weak self] in _ = await self?.answerClarification(choice, token: token) }
    }

    /// Sends the fixed sentence of one answer to the current clarifying question. A token from an earlier card, a
    /// changed workbook, another document in front of it (inFront) or a switch to question-only sending refuses the
    /// click. So does any difference between the
    /// live grid and the selection and revisions the card was drawn for, as on Windows: the page reports a selection
    /// only once it settles and only when its short caption changes, so a click can arrive before that report or after
    /// a change the caption does not show. A refused card is drawn again with a new token. Returns whether it was sent.
    @discardableResult
    func answerClarification(_ choice: String, token: String, typed: Bool = false) async -> Bool {
        if clarification?.card.reportID != nil { return answerReportPermission(choice, token: token) }
        func current() -> (Document, String, WorksheetAIClarification.Option)? {
            guard visible, !isBusy, !TutorPolicy.disabled, token == guidanceToken, let workbook, workbookID == workbook.id,
                  !workbook.fileBusy, let pending = clarification, pending.workbookID == workbook.id,
                  let option = pending.card.options.first(where: { $0.id == choice }) else { return nil }
            return (workbook, pending.card.dimension, option)
        }
        guard let before = current(), inFront(before.0), let expected = guidanceFingerprint else { return false }
        let live = await selectionFingerprint(before.0)
        guard let after = current(), after.0 === before.0, let chat = conversation else { return false }
        let (document, dimension, option) = after
        guard live == expected else {
            issueGuidanceToken()
            renderGuidance()
            return false
        }
        guard inFront(document) else { return false }
        guard guideAvailable(chat) else {
            showNotice("Type your full question in question-only mode."); return false
        }
        var answers = chat.clarificationAnswers
        answers.record(option.id, for: dimension)
        let choseInterval = dimension == "scale" && option.id == "interval"
        if choseInterval, let hint = clarification?.card.comparisonHint {
            answers.useComparisonHint(hint)
        }
        if dimension == "goal", option.id == "unsure", !guideStaysHere {
            chat.clarificationAnswers = answers
            chat.awaitsMethodDetail = false
            chat.awaitsStudyDescription = true
            chat.showsMethodChoices = false
            clarification = nil
            let needsConnection = viewer.aiService.account == nil
            let signIn = needsConnection ? " Connect to " + viewer.aiService.provider.name + " to send your reply." : ""
            appendLocalExchange(option.answer, reply: WorksheetAIClarification.studyDescriptionQuestion + signIn, in: chat)
            render()
            viewer.window.makeFirstResponder(input)
            if needsConnection { connect() }
            return true
        }
        if choseInterval, answers.value(for: "goal") == nil, !answers.needsDescription(for: "goal"),
           let goal = WorksheetAIClarification.make("goal") {
            chat.clarificationAnswers = answers
            appendLocalExchange(option.answer, reply: "The measurement scale is set. What sort of investigation are you tackling?", in: chat)
            clarification = (goal, document.id)
            issueGuidanceToken()
            render()
            return true
        }
        if dimension == "goal", answers.comparisonKind != nil, answers.value(for: "scale") == nil, !answers.needsDescription(for: "scale"),
           let next = WorksheetAIClarification.make("scale") {
            chat.clarificationAnswers = answers
            appendLocalExchange(option.answer, reply: "Select a measurement scale for the outcome. Choose one of the answers below.", in: chat)
            clarification = (next, document.id)
            issueGuidanceToken()
            render()
            return true
        }
        // Windows 5.4.11: the size and distribution card compares two sets of measurements. With three or more columns of
        // measurements selected it is not shown: the answer goes to the assistant with the others, and the assistant
        // works out the method for them all (Iain, 20 December 2026: four selected columns of matched measurements were
        // given the paired t test).
        var severalSets = false
        if answers.comparisonKind != nil {
            guard let selected = await selectedMeasurementColumns(document) else { return false }
            guard current()?.0 === document, conversation === chat, guideAvailable(chat),
                  inFront(document) else { return false }
            guard selected.fingerprint == nil || selected.fingerprint == expected else {
                issueGuidanceToken()
                renderGuidance()
                return false
            }
            severalSets = selected.count >= WorksheetAIDistribution.severalMeasurementColumns
        }
        if !severalSets, choseInterval || dimension == "goal", answers.value(for: "scale") == "interval",
           let kind = answers.comparisonKind {
            guard let reading = await readCard(document, kind, confirm: false) else { return false }
            let latest = await selectionFingerprint(document)
            guard current()?.0 === document, conversation === chat, guideAvailable(chat),
                  inFront(document) else { return false }
            guard latest == expected else {
                issueGuidanceToken()
                renderGuidance()
                return false
            }
            switch reading {
            case .read(let check, let fingerprint, let caution):
                guard fingerprint == expected else {
                    issueGuidanceToken()
                    renderGuidance()
                    return false
                }
                let comparison = kind == .paired ? "a comparison of response of a group under different conditions"
                    : "a comparison of two independent groups"
                let detail = !check.canCheck && guideStaysHere && !check.sizeKnown && check.diagnostics.isEmpty ? Self.noCellsRead
                    : check.sizeKnown || !check.diagnostics.isEmpty ? " It has checked your two selected columns on your computer."
                    : " Select the two columns of measurements and it will check them on your computer."
                chat.clarificationAnswers = answers
                appendLocalExchange(option.answer,
                                    reply: "The card below follows the Help's method selection for \(comparison), measured on an interval or ratio scale." + detail,
                                    in: chat)
                clarification = nil
                distribution = (WorksheetAIDistribution(kind: kind, check: check, caution: caution), document.id)
                guidanceToken = UUID().uuidString
                guidanceFingerprint = fingerprint
                render()
                return true
            case .refused(let message):
                showNotice(message)
                return false
            }
        }
        let helpTopic: MethodHelpTopic?
        switch (dimension, option.id, answers.value(for: "goal")) {
        case ("scale", "nominal", "within"): helpTopic = .pairedNominal
        case ("scale", "unsure", "within"): helpTopic = .within
        case ("scale", "unsure", "association"): helpTopic = .association
        case ("scale", "unsure", "agreement"): helpTopic = .agreement
        case ("scale", "unsure", _): helpTopic = .independent
        default: helpTopic = nil
        }
        if guideStaysHere {
            // Windows 5.4.12 (ApplyWorksheetAction): the questions that remain are asked here, then one question is drafted
            // for the user to review and send.
            let next: String?
            switch dimension {
            case "goal" where option.id == "association" || option.id == "agreement": next = "scale"
            case "scale" where answers.value(for: "design") == nil && option.id != "unsure": next = "design"
            default: next = nil
            }
            guard let next, let card = WorksheetAIClarification.make(next) else {
                draftGeminiQuestion(option.answer, answers, typed: typed, in: chat)
                return true
            }
            chat.clarificationAnswers = answers
            appendLocalExchange(option.answer, reply: card.question, in: chat)
            clarification = (card, document.id)
            issueGuidanceToken()
            render()
            return true
        }
        return submit(option.answer, typed: false, helpTopic: helpTopic, answers: answers, explainInConversation: true,
                      notTwoColumns: severalSets)
    }

    private func appendLocalExchange(_ question: String, reply: String, in chat: Conversation, localOnly: Bool = false) {
        var questionRow = ["id": UUID().uuidString, "role": "user", "text": question]
        var replyRow = ["id": UUID().uuidString, "role": "assistant", "text": reply, "local": "true"]
        if localOnly {
            questionRow["permissionAcknowledgment"] = "true"
            replyRow["permissionAcknowledgment"] = "true"
        }
        chat.messages.append(questionRow)
        chat.messages.append(replyRow)
        showNotice("")
        if !nativeActionFallback { reveal(transcript.view) }
    }

    @objc private func askForGuidance() {
        guard visible, !isBusy, !TutorPolicy.disabled, conversation?.showsMethodChoices == true,
              clarification == nil, distribution == nil, offer == nil,
              let document = workbook, hasData(document) else { return }
        if viewer.active !== document { viewer.tabs.selectTabViewItem(document.item) }
        guard workbook === document, let chat = conversation else { return }
        guard guideAvailable(chat), let goal = WorksheetAIClarification.make("goal") else {
            submit(Self.guidanceQuestion, typed: false)
            return
        }
        cardFocus = viewer.window.firstResponder === helpChoose
        startGuide(goal, in: chat, document: document)
    }

    private func startGuide(_ goal: WorksheetAIClarification, in chat: Conversation, document: Document) {
        cancelAnalysis()
        distribution = nil
        chat.clarificationAnswers = .init()
        chat.awaitsMethodDetail = false
        chat.awaitsStudyDescription = false
        appendLocalExchange(Self.guidanceQuestion, reply: "What sort of investigation are you tackling? Choose one of the answers below.", in: chat)
        clarification = (goal, document.id)
        issueGuidanceToken()
        render()
    }

    private var canShowWorkbookStarters: Bool {
        visible && !isBusy && offer == nil && !TutorPolicy.disabled && workbook.map { !hasData($0) } == true
    }

    private func chooseWorkbookStarter(_ starter: AIConversationView.WorksheetStarter, generation: String) {
        guard canShowWorkbookStarters, generation == conversation?.generation, let workbook else { return }
        // The grid posts changes on a delay. Check its current state before acting on a button rendered earlier.
        Task { @MainActor [weak self, weak workbook] in
            guard let self, let workbook else { return }
            let version = workbook.gridVersion
            let hasData = try? await workbook.web.evaluateJavaScript("window.statsDirectGrid?.aiWorksheetState?.()?.hasData") as? Bool
            guard hasData == false, workbook === self.workbook, workbook.gridVersion == version,
                  self.canShowWorkbookStarters, generation == self.conversation?.generation else { return }
            switch starter {
            case .openExample: self.viewer.openExampleWorkbook()
            case .workbookHelp: self.viewer.openHelp(self.viewer.root.appendingPathComponent("Help/basics/worksheet.htm"), title: "Workbook")
            }
        }
    }

    @objc private func pickMethod(_ button: NSButton) {
        guard let method = button.identifier?.rawValue else { return }
        prepareAnalysis(method, from: nil, namedInReply: true)
    }

    @objc private func chooseLocalMethod() {
        guard visible, !isBusy, !TutorPolicy.disabled, conversation?.showsMethodChoices == true, let workbook else { return }
        cancelAnalysis()
        showMethodList(workbook)
    }

    /// The list that Analyse on the worksheet toolbar opens, with the workbook of this conversation in front. A report that was in
    /// front stays the one that receives the results (worksheetAIReportDestination).
    private func showMethodList(_ workbook: Document) {
        viewer.tabs.selectTabViewItem(workbook.item)
        viewer.window.makeFirstResponder(workbook.web)
        workbook.web.callAsyncJavaScript("window.statsDirectGrid.showWorksheetCommands(methods)",
            arguments: ["methods": viewer.worksheetAIMethods.map(\.id)], in: nil, in: .page) { _ in }
    }

    /// More ▸ Browse methods: the same list at any time in a conversation about a workbook that holds data (Windows
    /// ScriptAIPane.BrowseWorksheetMethods). A card on show stays until a method is chosen, and that method's confirmation then takes
    /// its place.
    @objc private func browseMethods() {
        guard visible, !isBusy, !TutorPolicy.disabled, let workbook, hasData(workbook) else { return }
        showMethodList(workbook)
    }

    /// Whether the conversation holds an answer from the AI, which can be reported to StatsDirect.
    private var hasAIAnswer: Bool { conversation?.messages.contains(where: AnswerReport.isAnswer) == true }
    @objc private func reportAnswer() {
        if !viewer.aiService.reportAnswer() { showNotice(AnswerReport.noMail) }
    }

    private func updateBrowseItem() {
        browseItem.isHidden = workbook.map { !hasData($0) } ?? true
        browseItem.isEnabled = !isBusy && !TutorPolicy.disabled
    }

    /// A method chosen from the list.
    func prepareAnalysis(_ method: String) { prepareAnalysis(method, from: nil, replacesCard: true) }

    /// Offers a method for the current selection. `origin` is the distribution card the method was chosen on (Windows
    /// ConfirmWorksheetAnalysis with the decision and branch): the offer then also shows the card's check and Windows'
    /// advice for the branch, with Change sample choice, and takes the card's place; an error preparing it, or a selection
    /// that changed since the card was read, clears the card. Another document brought in front while the page answered
    /// refuses the card's branch as the click would have been refused (inFront), the card kept with its token and no offer.
    /// `namedInReply`: the method was chosen from the assistant's reply. Windows 5.4.11 does not let the assistant stage a
    /// method that compares two columns of measurements on three or more of them, unless data are selected by group
    /// identifiers (Analysis Options), where the columns are not one for each group. The Mac's assistant stages nothing,
    /// so its suggestion is refused here, when the user takes it up, and the user is told. A method the user chose from
    /// the Analyse list is their own choice, as on Windows.
    private func prepareAnalysis(_ method: String, from origin: OfferOrigin?, namedInReply: Bool = false, replacesCard: Bool = false) {
        guard visible, !isBusy, let workbook, viewer.active === workbook, !TutorPolicy.disabled else {
            showNotice("Select the worksheet you want to analyse."); return
        }
        cancelAnalysis()
        let byIdentifier = SavedOptions.read(SavedOptions.analysis)["selectGroupsByIdentifier"] as? Bool ?? false
        let checksColumns = namedInReply && !byIdentifier && WorksheetAIDistribution.twoColumnMethods.contains(method)
        offerTask = Task { @MainActor [weak self] in
            guard let self else { return }
            if checksColumns {
                guard let selected = await selectedMeasurementColumns(workbook), !Task.isCancelled, visible,
                      workbookID == workbook.id else { return }
                if selected.count >= WorksheetAIDistribution.severalMeasurementColumns {
                    showNotice(WorksheetAIDistribution.twoColumnMethodNotice(selected.count))
                    return
                }
            }
            do {
                let prepared = try await viewer.prepareWorksheetAIAnalysis(method, for: workbook)
                guard !Task.isCancelled, visible, workbookID == workbook.id else { return }
                if let origin {
                    // The card the branch was chosen on must still be the one shown, and the offer must be for the selection
                    // it was read for: a change the page has not yet reported is read in the same call as the selection. A
                    // changed one clears the card, with the offer's text, for the general choices, as Windows refuses a card's
                    // target that changed (WorksheetAnalysisProposal.cs:41, ScriptAIPane.WorksheetAnalysis.cs:405-410).
                    guard guidanceToken == origin.token, distribution?.workbookID == workbook.id else { return }
                    guard inFront(workbook) else { return }
                    distribution = nil
                    guard prepared.fingerprint == origin.fingerprint else {
                        conversation?.showsMethodChoices = true
                        render()
                        showNotice(WorksheetAICardChanged.message)
                        return
                    }
                    offerDetails.stringValue = ((origin.card.check?.diagnostics ?? []) + [origin.card.check?.advice[origin.branch] ?? ""])
                        .filter { !$0.isEmpty }.joined(separator: "\n")
                }
                if replacesCard { clarification = nil; distribution = nil }
                offer = prepared
                offerOrigin = origin
                offerDetails.isHidden = origin == nil
                changeSample.isHidden = origin == nil
                changeDesign.isHidden = origin != nil || prepared.design == nil
                var lines = [prepared.methodTitle, "Menu: " + prepared.menuPath, "Worksheet: " + prepared.worksheetName]
                lines.append("Selection: " + prepared.selectionLabel)
                if let report = prepared.reportTitle { lines.append("Report: " + report) }
                if let effect = prepared.effect { lines.append(effect) }
                offerLabel.stringValue = lines.joined(separator: "\n")
                showNotice("")
                render()
                // A branch taken with the keyboard leaves the focus on Continue, the offer's first button, as on Windows.
                if cardFocus, focusLeftOnCard { passCardFocus(to: proceed) }
                cardFocus = false
                reveal(offerPanel)
            } catch {
                guard !Task.isCancelled else { return }
                if let origin, guidanceToken == origin.token, distribution?.workbookID == workbook.id {
                    // Another document brought in front while the page answered refuses the branch before anything the preparation
                    // found, as Windows applies its rule before it makes the offer (:331-335): a report brought forward changes the
                    // report destination, which would otherwise end the card as a change. The card is kept with its token.
                    guard inFront(workbook) else { return }
                    distribution = nil
                    conversation?.showsMethodChoices = true
                    render()
                }
                showNotice(error.localizedDescription)
            }
        }
    }

    @objc func continueAnalysis() {
        // With another document in front, Continue is refused and the offer kept, as on Windows (inFront): when it is pressed,
        // and again once the page has answered (WorksheetAINotInFront). A press while one is waiting for the page is dropped.
        guard let offer, let workbook, !isBusy, !TutorPolicy.disabled, continuing != offer.id, inFront(workbook) else { return }
        cardFocus = (viewer.window.firstResponder as? NSView)?.isDescendant(of: offerPanel) == true
        // An offer chosen on a distribution card opens only for the reading the card showed.
        let origin = offerOrigin
        offerTask?.cancel()
        continuing = offer.id
        offerTask = Task { @MainActor [weak self] in
            guard let self else { return }
            defer { if continuing == offer.id { continuing = nil } }
            do {
                try await viewer.continueWorksheetAIAnalysis(offer, for: workbook, fingerprint: origin?.fingerprint) {
                    !Task.isCancelled && self.visible && self.workbookID == workbook.id && self.offer?.id == offer.id
                }
                // The method opens in a tab in front, which takes the keyboard focus, as Windows' dialog takes it once Continue
                // has retired the confirmation and cleared the notice line (ScriptAIPane.WorksheetAnalysis.cs:393-397, :441-445).
                // A guide's tab has taken the focus itself (PropensityGuide.broughtToFront).
                if let opened = viewer.active, opened !== workbook, !opened.isLocalTool { viewer.window.makeFirstResponder(opened.web) }
                cardFocus = false
                conversation?.showsMethodChoices = false
                // The card goes and the method starters stay retired, so the conversation says where the analysis went, as on
                // Windows (ScriptAIPane.WorksheetAnalysis.cs, Continue). Two local lines: nothing is sent. They are added only
                // once the method has opened, so a refused Continue leaves the conversation as it was.
                openedAnalysis = nil
                if let chat = conversation, workbookID == workbook.id {
                    appendLocalExchange(Self.continueQuestion, reply: offer.isGuide ? Self.guideOpenedReply(offer.methodTitle)
                                        : Self.analysisOpenedReply(offer.methodTitle), in: chat)
                    // Windows 5.3.43: under that line the conversation keeps the method, the selection at Continue and, after a
                    // sample card, its counts and the reason for the choice. The record is a field of the row beside its text,
                    // and only a row's role and text travel with a later question (ChatGPTTutor.prompt): it stays on this Mac.
                    let record = WorksheetAIDistribution.decisionRecord(
                        method: offer.methodTitle, worksheet: offer.worksheetName, selection: offer.selectionLabel,
                        card: origin?.card, branch: origin?.branch)
                    if let data = try? JSONSerialization.data(withJSONObject: record, options: [.sortedKeys]) {
                        chat.messages[chat.messages.count - 1]["decision"] = String(decoding: data, as: UTF8.self)
                    }
                    // Followed until it has run, when the conversation says so and may offer an interpretation.
                    if let opened = viewer.active, opened !== workbook, opened.kind == "operation", let notice = chat.messages.last?["id"] {
                        openedAnalysis = (opened.id, chat, workbook.id, offer.methodTitle, notice)
                    }
                }
                conversation?.usedMethodReply = latestReply()?["id"]
                cancelAnalysis()
                showNotice("")
            } catch is WorksheetAINotInFront {
                // Another document came in front while the page answered: refused as a press would be then, the offer kept
                // for Continue once the workbook is in front again.
                guard !Task.isCancelled else { return }
                _ = inFront(workbook)
            } catch {
                guard !Task.isCancelled else { return }
                // Any refusal ends the offer and the card it came from, a selection that no longer matches the card's reading
                // (WorksheetAICardChanged) included: the general choices come back with the refusal in the notice line, as on
                // Windows, whose Continue clears the card before it opens (ScriptAIPane.WorksheetAnalysis.cs:393-398, :405-410).
                conversation?.showsMethodChoices = true
                cancelAnalysis()
                showNotice(error.localizedDescription)
            }
        }
    }

    /// An analysis has run and its result is in a report. When it is the one Continue opened, the conversation says so in
    /// place of the reply that its setup is open and, where AI Assist could read the report on a Yes (ChatGPT connected,
    /// this workbook shared with its sharing confirmed, the report in front), StatsDirect offers an interpretation with
    /// its question about the report: an offer, never an automatic read (Iain, 3 December 2026; Windows
    /// ShowCompletedAnalysis). It never takes the place of another card or interrupts a reply. Called from the code
    /// that placed the result, so the conversation's part waits until that code has returned.
    func analysisRan(_ analysis: Document, in report: Document) {
        guard let opened = openedAnalysis, opened.operationID == analysis.id else { return }
        openedAnalysis = nil
        Task { @MainActor [weak self] in
            guard let self, let index = opened.chat.messages.firstIndex(where: { $0["id"] == opened.noticeID }) else { return }
            // The line is brought up to date in its conversation even when the pane has moved to another workbook meanwhile.
            let shown = self.visible && self.conversation === opened.chat && self.workbookID == opened.workbookID
            let noticeIsLast = index == opened.chat.messages.count - 1
            let offers = shown && !self.isBusy && self.clarification == nil && self.distribution == nil && self.offer == nil
                && !TutorPolicy.disabled && self.viewer.aiService.account != nil
                && (opened.chat.scope == .workbook || self.mayOfferLatestResult(opened.chat))
                && report.reportEntries != nil && self.viewer.active === report
            guard noticeIsLast || offers else { return }
            if noticeIsLast { opened.chat.messages[index]["text"] = Self.analysisRanReply(opened.method, offerFollows: offers) }
            if offers {
                if self.mayOfferLatestResult(opened.chat), let recipient = self.viewer.aiService.recipient {
                    self.clarification = (.latestPermission(for:report, revision:report.reportRevision, questionID:nil,
                                                             provider:self.viewer.aiService.provider, recipient:recipient), opened.workbookID)
                } else {
                    self.clarification = (.interpretationOffer(for: report, method: opened.method,
                                                               provider: self.viewer.aiService.provider), opened.workbookID)
                }
                self.issueGuidanceToken()
            }
            if shown {
                self.render()
                if !self.nativeActionFallback { self.reveal(self.transcript.view) }
            }
        }
    }

    /// Cancel, and every other end of an offer: a method chosen on a distribution card takes the card with it.
    @objc func cancelAnalysis() {
        offerTask?.cancel()
        offerTask = nil
        offerOrigin = nil
        if offer != nil { offer = nil; render() }
    }

    /// The offer's Cancel, a Mac control (Windows' confirm card has none). Keyboard focus on the offer as it goes passes to the
    /// first button of what is drawn in its place, as after Change sample choice or a refused Continue (Windows moves focus
    /// inside a card that goes the same way, Learning/conversation.mjs:112, :227). Focus elsewhere, where a mouse press leaves
    /// it, stays there; an offer ended from code (cancelAnalysis) moves no focus. The notice line is cleared with the offer, as
    /// Windows clears it whenever a worksheet action ends (ScriptAIPane.WorksheetAnalysis.cs:441-445): a refusal shown for the
    /// offer, such as the one for another document in front, does not outlive it.
    @objc private func cancelOffer() {
        guard offer != nil else { return }
        cardFocus = (viewer.window.firstResponder as? NSView)?.isDescendant(of: offerPanel) == true
        conversation?.showsMethodChoices = true
        cancelAnalysis()
        showNotice("")
    }

    @objc private func changeSampleChoice() {
        cardFocus = (viewer.window.firstResponder as? NSView)?.isDescendant(of: offerPanel) == true
        Task { @MainActor [weak self] in _ = await self?.changeSample() }
    }

    /// Change sample choice (Windows' confirm "sample"): back from the offer to the distribution card it came from, as
    /// it was while the live selection is the one the card was read for, otherwise read again. Refused, the offer kept, while
    /// another document is in front (inFront): when it is pressed, and again once the page has answered. Returns whether it
    /// went back.
    @discardableResult
    func changeSample() async -> Bool {
        guard visible, !isBusy, !TutorPolicy.disabled, let workbook, let origin = offerOrigin, origin.workbookID == workbook.id,
              let shown = offer, continuing != shown.id, inFront(workbook) else { return false }
        let live = await selectionFingerprint(workbook)
        guard visible, !isBusy, !TutorPolicy.disabled, offer === shown, offerOrigin != nil, self.workbook === workbook else { return false }
        guard inFront(workbook) else { return false }
        // The card is drawn in the offer's place as the offer goes, so focus on the offer passes to it.
        var card = origin.card
        card.feedback = nil
        distribution = (card, workbook.id)
        cancelAnalysis()
        if let live, live == origin.fingerprint {
            guidanceToken = UUID().uuidString
            guidanceFingerprint = live
        } else { issueGuidanceToken(changed: true) }
        render()
        showNotice("")
        return true
    }

    @objc private func changeDesignChoice() {
        cardFocus = (viewer.window.firstResponder as? NSView)?.isDescendant(of: offerPanel) == true
        backToDesign()
    }

    /// Change design (Windows' confirm "change", ScriptAIPane.WorksheetAnalysis.cs:390-392): from the offer of a paired or
    /// unpaired t test that no distribution card made, back to the study-design question, for the live selection and with a new
    /// token, whose fingerprint is read as for the question the assistant offers. It takes the place of the offer, and of any
    /// clarifying question under it, as Windows shows one card at a time. Like Change sample choice, it is dropped while the offer's
    /// Continue waits for the page, as Windows' Continue retires the confirmation before it opens the method (:393-397). Returns
    /// whether it went back.
    @discardableResult
    func backToDesign() -> Bool {
        guard visible, !isBusy, !TutorPolicy.disabled, let workbook, offerOrigin == nil, let shown = offer, shown.design != nil,
              continuing != shown.id, inFront(workbook) else { return false }
        if clarification?.workbookID == workbook.id { clarification = nil }
        distribution = (WorksheetAIDistribution(kind: .choose), workbook.id)
        cancelAnalysis()
        issueGuidanceToken()
        render()
        showNotice("")
        return true
    }

    /// Whether `workbook` is the document in front. Windows refuses a card's choice, and Continue, while another window is in front
    /// of the card's workbook, keeping the card, with this notice (ScriptAIPane.WorksheetAnalysis.cs:331-335): the pane stays with
    /// its workbook while an analysis brings its report forward. Windows takes a choice without waiting; the Mac waits for the
    /// grid's page, so a choice that waits is held to this both when it is made and once the page has answered, and a document
    /// brought in front in between refuses it in the same way.
    private func inFront(_ workbook: Document) -> Bool {
        guard viewer.active !== workbook else { return true }
        // What was clicked stays, so the keyboard focus stays where it is. The notice names the workbook by the first line the
        // pane shows for it, its file name, on one line as Windows' window caption is.
        cardFocus = false
        let name = displayName(for: workbook).components(separatedBy: "\n")[0]
        showNotice("Activate “" + name + "” to continue this analysis.")
        return false
    }

    private func openReply(_ generation: String, _ messageID: String, _ blockIndex: Int, _ shown: String?, _ before: [String]?) {
        guard !TutorPolicy.disabled, !isBusy, let chat = conversation, chat.generation == generation,
              let index = chat.messages.firstIndex(where: { $0["id"] == messageID && $0["role"] == "assistant" }) else { return }
        guard chat.messages[index]["unavailableRInputs"] != "true" else { return }
        var block = blockIndex
        if let shown {
            block = ConversationRScript.findBlock(ConversationRScript.readBlocks(chat.messages[index]["text"] ?? ""), position: blockIndex, shown: shown, before: before)
            guard block >= 0 else { showNotice(ConversationRScript.unmatchedNotice); return }
        }
        do {
            let script = try ConversationRScript.build(chat.messages, messageIndex: index, blockIndex: block, currentReplyOnly: true)
            let open = { [weak self] in
                guard let self, !TutorPolicy.disabled, !isBusy, conversation?.generation == generation else { return }
                viewer.makeRScript(script: script, title: "AI suggestion", allowReportOutput: true, prepareAIScriptPackages: true)
                viewer.status.stringValue = "Review the suggested R code before choosing Run."
            }
            // An exact selection already records the user's choice. For any other
            // subset, let them decide without silently widening or changing the read.
            if chat.messages[index]["checkSubset"] == "true", let notice = chat.messages[index]["subsetNotice"] {
                guard viewer.window.attachedSheet == nil else { return }
                let alert = NSAlert()
                alert.messageText = "Open R code for only these rows?"
                alert.informativeText = notice + "\n\nTo use all observations, cancel and ask for the full columns."
                let escape = Self.cancelByDefault(alert)
                alert.beginSheetModal(for: viewer.window) { response in
                    if let escape { NSEvent.removeMonitor(escape) }
                    if response == .alertSecondButtonReturn { open() }
                }
            } else { open() }
        } catch { showNotice(error.localizedDescription) }
    }

    /// Adds Cancel and Open subset in R to the rows question and makes Cancel the highlighted default, as Windows' No is.
    /// NSAlert gives a button titled Cancel the Escape key in place of Return, so Cancel takes Return here and a key monitor
    /// keeps Escape. It takes only Escape in this alert's own window while that window is a sheet. The caller removes the
    /// returned monitor when the sheet ends.
    static func cancelByDefault(_ alert: NSAlert) -> Any? {
        let cancel = alert.addButton(withTitle: "Cancel")
        alert.addButton(withTitle: "Open subset in R").keyEquivalent = ""
        cancel.keyEquivalent = "\r"
        let window = alert.window
        return NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak window, weak cancel] event in
            let handled = MainActor.assumeIsolated { () -> Bool in
                guard event.keyCode == 53, let window, event.window === window, window.sheetParent != nil, let cancel else { return false }
                cancel.performClick(nil)
                return true
            }
            return handled ? nil : event
        }
    }

    private func copyReply(_ generation: String, _ messageID: String, _ shown: String) -> Bool {
        guard let chat = conversation, chat.generation == generation, shown.utf8.count <= 200_000,
              let place = chat.messages.firstIndex(where: { $0["id"] == messageID && $0["role"] == "assistant" }) else { return false }
        let blocks = ConversationRScript.readBlocks(chat.messages[place]["text"] ?? "")
        let index = ConversationRScript.findBlock(blocks, position: -1, shown: shown, rOnly: false)
        // Copies nothing and says so, as the Script AI pane does (HOST-CONTRACT.md, Code blocks).
        guard index >= 0 else { showNotice(ConversationRScript.unmatchedNotice); return false }
        // Code that reads worksheet values takes the fixed values it reads with it, before the code (Windows 5.4.10).
        let copied = ConversationRScript.forClipboard(chat.messages, messageIndex: place, code: blocks[index].text)
        viewer.worksheetPasteboard.clearContents()
        return viewer.worksheetPasteboard.setString(copied, forType: .string)
    }
}

extension Viewer {
    func openWorksheetAI(_ doc: Document) {
        guard !TutorPolicy.disabled else { gridStatus(doc, TutorPolicy.message); return }
        if worksheetAI == nil { worksheetAI = WorksheetAIPane(viewer: self) }
        worksheetAI?.open(doc)
    }
}

extension WorksheetAIPane: NSMenuDelegate {
    /// The More menu's Copilot items follow the provider, the connection and the draft as the menu opens, and Browse methods follows
    /// what the workbook holds. The report of an answer is there once there is one.
    func menuNeedsUpdate(_ menu: NSMenu) { updateCopilotMenu(); updateBrowseItem(); reportItem.isHidden = !hasAIAnswer }
}
