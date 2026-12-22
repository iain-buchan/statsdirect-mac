import Foundation

/// Microsoft Copilot's routine answers on this computer, by Windows' rules and in Windows' words (5.4.12:
/// ScriptAIPane.Copilot.cs, CopilotLocalSummary.cs, CopilotLocalResult.cs). Only complete, unambiguous requests
/// qualify: additional words can change the statistical question, so anything else goes to the provider as usual.
/// From Windows 5.4.13 Claude and Google Gemini are answered here too: what a common term means, and what the selected
/// numbers come to. Two things stay Copilot's: the explanation of a paired t test, because Claude and Gemini explain a
/// result of any kind themselves and a fixed text in its place would be a loss, and the count of Copilot requests.
enum WorksheetEconomy {
    static let prefix = "Ask Copilot: "
    static let heading = "**StatsDirect · on this computer**\n\n"
    static let quickNotice = "Press Send for a local answer. This question will stay on this computer."
    static let editedNotice = "Edited draft. Review before sending to the selected provider."
    static let changedNotice = "This draft has changed. Press Send again only if you want to use the selected provider."
    static let localNotice = "Answered on this computer. Nothing was sent to Copilot."
    static let draftNotice = "Review sharing before pressing Send. This request can use Copilot credits."
    static let draftHelp = "Review the draft and sharing choices before sending. A Copilot request can use credits."
    /// The provider as these texts name it (Windows LocalProvider).
    static func localProvider(_ provider: AIProvider) -> String {
        provider == .copilot ? "Copilot" : provider == .claude ? "Claude" : "Gemini"
    }
    /// "Ask Claude: " in front of a question sends it to the provider (Windows ProviderPrefix).
    static func prefix(for provider: AIProvider) -> String { "Ask " + localProvider(provider) + ": " }
    static func localNotice(for provider: AIProvider) -> String {
        "Answered on this computer. Nothing was sent to " + localProvider(provider) + "."
    }
    static func draftTitle(for provider: AIProvider) -> String { "Prepare draft for " + localProvider(provider) }
    /// What a request costs, under the box after Prepare draft (Windows RequestCost).
    static func draftNotice(for provider: AIProvider) -> String {
        let cost: String = provider == .copilot ? "This request can use Copilot credits."
            : provider == .claude ? "This request is charged to your Claude API key." : "This request counts towards Google's usage limits."
        return "Review sharing before pressing Send. " + cost
    }
    /// The draft item's tool tip (Windows DraftCost).
    static func draftHelp(for provider: AIProvider) -> String {
        let cost: String = provider == .copilot ? "A Copilot request can use credits."
            : provider == .claude ? "A Claude request is charged to your API key." : "A Gemini request counts towards Google's usage limits."
        return "Review the draft and sharing choices before sending. " + cost
    }
    static let pairedOfferAnswer = "Yes, read the report and interpret the results of the Paired Student t test analysis."
    static let needsReport = "For a local explanation, bring the paired t test report to the front and check that it is available to AI Assist."
    static let staysHere = "This explanation stays on this computer."
    static let otherResult = "I can explain a complete paired t test here. For another result, type a specific question or start it with “Ask Copilot: ” and review sharing before sending."
    static let summaryElsewhere = "Select the numeric cells and ask in the worksheet pane."
    static let guideNeedsData = "Open the example workbook or enter some data to use the method guide."
    static let guideNeedsWorksheet = "Bring the worksheet to the front to use the method guide."
    static let whenReportReady = "When the report is ready, ask for an explanation of the result."
    /// The More menu's drafts: the first two need a connected account, the rest are term meanings.
    static let summaryDraft = (title: "Summarise the selection", question: "Summarise my selection.")
    static let resultDraft = (title: "Explain the latest paired t test", question: "Explain the latest result.")
    static let termDrafts: [(title: String, question: String)] = [
        ("Mean and median", "What is the difference between the mean and median?"),
        ("Standard deviation", "What is a standard deviation?"),
        ("Standard error", "What is a standard error?"),
        ("Confidence interval", "What is a confidence interval?"),
        ("P value", "What is a P value?"),
        ("Paired t test", "What is a paired t test?")]

    private static func regex(_ pattern: String) -> NSRegularExpression {
        // The patterns are constants of this file.
        try! NSRegularExpression(pattern: pattern, options: [.caseInsensitive])
    }
    private static func match(_ expression: NSRegularExpression, _ text: String) -> NSTextCheckingResult? {
        expression.firstMatch(in: text, range: NSRange(text.startIndex..., in: text))
    }
    private static func collapsed(_ text: String) -> String {
        text.trimmingCharacters(in: .whitespacesAndNewlines).split(whereSeparator: \.isWhitespace).joined(separator: " ")
    }

    private static let explainResult = regex(#"\A(?:(?:please|help me|can you|could you) )?(?:explain|interpret|summari[sz]e)(?: (?:(?:the|this|my|these) )?(?:it|this|that|these|results?|report|output|analysis|latest (?:analysis )?result|paired (?:student )?t[ -]test(?: results?)?))?(?: please)?[.?!]*\z"#)
    /// A short request to explain the result in front, or the Yes of the paired t test's own offer.
    static func asksForExplanation(_ question: String) -> Bool {
        (question.count <= 180 && match(explainResult, question) != nil)
            || question.caseInsensitiveCompare(pairedOfferAnswer) == .orderedSame
    }
    /// "Ask Copilot: explain this result": the report in front is considered for the question that goes to Copilot.
    static func asksCopilotToExplain(_ question: String) -> Bool {
        guard question.count <= 200, question.lowercased().hasPrefix(prefix.lowercased()) else { return false }
        return match(explainResult, String(question.dropFirst(prefix.count)).trimmingCharacters(in: .whitespacesAndNewlines)) != nil
    }

    private static let guide = regex(#"\A(?:please )?help me choose (?:a )?(?:statistical )?(?:method|test)[.?!]*\z"#)
    static func asksForGuide(_ question: String) -> Bool { question.count <= 100 && match(guide, question) != nil }

    // Only "what does … mean" ends in a verb. "Arithmetic mean" and "standard error of the mean" keep their last word
    // (Windows 5.4.13, ScriptAIPane.Copilot.cs): the term is the first group, or the second after "what does".
    private static let defined = regex(#"\A(?:please )?(?:(?:what is|what's|define|explain) (?:(?:a|an|the) )?(.+)|what does (?:(?:a|an|the) )?(.+) mean)\z"#)
    /// The meaning of one of twelve terms, for a question that asks for nothing else.
    static func definition(_ question: String) -> String? {
        guard question.count <= 160 else { return nil }
        var q = question.trimmingCharacters(in: .whitespacesAndNewlines)
        while let last = q.last, "?!.".contains(last) { q.removeLast() }
        q = collapsed(q.lowercased())
        guard let found = match(defined, q), let term = Range(found.range(at: 1), in: q) ?? Range(found.range(at: 2), in: q) else { return nil }
        switch String(q[term]) {
        case "mean", "arithmetic mean":
            return "Add the observations and divide by their number. An extreme value can shift the mean substantially."
        case "median":
            return "Order the observations and take the middle value. With an even number, average the two middle values."
        case "difference between the mean and median", "difference between mean and median":
            return "The mean uses every value. The median is the middle of the ordered values. For 1, 2 and 12 the mean is 5 and the median is 2. An extreme value usually affects the mean more."
        case "standard deviation", "sd":
            return "The standard deviation describes the spread of individual observations around their mean, in the same units as the observations. A larger value indicates greater spread."
        case "standard error", "standard error of the mean", "sem":
            return "A standard error estimates how much an estimate would vary across repeated samples. For a mean of independent, identically distributed observations, divide the sample standard deviation by the square root of the sample size."
        case "confidence interval", "95% confidence interval", "ci":
            return "A confidence interval shows a range of values compatible with the data and the model. Under its assumptions, a 95% interval procedure would cover the true parameter in about 95% of repeated samples."
        case "p", "p value", "p-value", "pvalue":
            return "The P value is the probability, under the null hypothesis and the test assumptions, of a test statistic at least as extreme as the one observed. It does not give the probability that the null hypothesis is true."
        case "paired t test", "paired t-test", "paired student t test":
            return "A paired t test uses the difference within each pair to test a specified mean difference, usually zero. Different pairs should be independent. For small samples, look for strong skew or outliers in the differences."
        case "interquartile range", "iqr":
            return "Subtract the lower quartile from the upper quartile. This describes the spread of the middle half of the ordered observations."
        case "null hypothesis":
            return "The null hypothesis specifies a claim to test, such as a mean paired difference of zero. A large P value alone cannot establish that claim."
        case "statistical power":
            return "Power is the probability of rejecting the null hypothesis for a specified alternative and significance level. It depends on the study design, sample size and variability."
        case "correlation":
            return "Correlation measures association. Pearson’s correlation describes linear association and Spearman’s describes association between ranks. A strong correlation does not establish causation or agreement."
        default: return nil
        }
    }

    // A request must name the selection. General questions about statistics, requests for code and questions about a
    // particular named variable are not taken over.
    private static let summaryRequest = regex(#"\A(?:please )?(?:(?:what is|what's|calculate|compute|find|give me|show me|tell me) )?(?:the )?(?<stat>summary|summarise|summarize|mean|average|median|count|sum|minimum|maximum|smallest|largest)(?: value)? (?:(?:of|for|in) )?(?:(?:the|my|this|these) )?(?:(?:current )?selection|selected (?:numeric )?(?:values|cells|numbers|data|range|columns?))(?: please)?[.?!]?\z"#)
    private static func statistic(_ question: String) -> String {
        guard !question.isEmpty, question.count <= 256 else { return "" }
        let q = collapsed(question)
        guard let found = match(summaryRequest, q), let stat = Range(found.range(withName: "stat"), in: q) else { return "" }
        return q[stat].lowercased()
    }
    static func asksForSummary(_ question: String) -> Bool { !statistic(question).isEmpty }

    static let summaryUnavailable = "I need one available selection of numeric cells. You can also use the worksheet’s summary statistics directly."
    static let summaryInvalid = "I could not summarise this selection. Check for text, errors or stale formulas and select only numeric data."
    /// The summary of the selected block uses a consent-checked, local typed read. No unselected
    /// cell is looked up. `includesText` is the read's own mark of a cell that is not a number (the Mac sends numbers as
    /// their text). With First row has column names ticked the read leaves row 1 out and says so.
    static func summary(_ question: String, _ data: [String: Any]?, includesText: Bool) -> String {
        let stat = statistic(question)
        guard !stat.isEmpty, let data else { return summaryUnavailable }
        guard data["complete"] as? Bool == true, data["hasErrors"] as? Bool != true, data["hasStaleFormulas"] as? Bool != true,
              !includesText, let first = data["firstRow"] as? Int, let rows = data["rowCount"] as? Int,
              first >= 1, (1...4000).contains(rows), first <= 1_048_577 - rows, data["lastRow"] as? Int == first + rows - 1,
              let columns = data["columns"] as? [[String: Any]], (1...32).contains(columns.count), rows * columns.count <= 4000,
              let start = columns[0]["index"] as? Int, start >= 0, start + columns.count <= 16384 else { return summaryInvalid }
        var blanks = !((data["blankRowsOmitted"] as? String) ?? "").isEmpty
        let headings = data["headingsOmitted"] != nil
        var lines = [String]()
        for column in columns {
            guard column["index"] as? Int == start + lines.count, let cells = column["values"] as? [Any], cells.count == rows
            else { return summaryInvalid }
            let kind = column["localKind"] as? String ?? "number"
            guard ["number","datetime","percent"].contains(kind), column["rText"] as? Bool != true else { return summaryInvalid }
            let dates = kind == "datetime" ? CalendarValues() : nil
            if dates != nil && stat == "sum" { return "A sum of calendar dates is not meaningful. Ask for a mean or median instead." }
            var numbers = [Double](), total = 0.0, correction = 0.0
            numbers.reserveCapacity(rows)
            for cell in cells {
                if cell is NSNull { blanks = true; continue }
                guard let text = cell as? String else { return summaryInvalid }
                if text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { blanks = true; continue }
                // StatsDirect's own missing value is not a measurement.
                guard let raw = dates == nil ? Double(text) : dates?.seconds(text), raw.isFinite,
                      raw != -Double.greatestFiniteMagnitude else { return summaryInvalid }
                let x = kind == "percent" ? raw * 100 : raw
                guard x.isFinite else { return summaryInvalid }
                // The engine's compensated sum (AccurateSum).
                let next = total + x
                correction += abs(total) >= abs(x) ? (total - next) + x : (x - next) + total
                total = next
                numbers.append(x)
            }
            if numbers.isEmpty { return "At least one selected column has no numeric values. Select columns with numeric data." }
            guard let result = describe(stat, numbers, total + correction, dates, kind == "percent") else {
                return "These numbers exceed the range of this calculation. Check their scale before trying again."
            }
            lines.append("Column " + WorksheetAIRead.columnName(start + lines.count) + " — " + result + ".")
        }
        if headings { lines.append("Text headings in row 1 were excluded.") }
        if blanks { lines.append("Blank cells were excluded from each column separately.") }
        return lines.joined(separator: "\n\n")
    }

    /// Fifteen significant figures in the user's number format, as Windows writes them ("G15").
    private static func show(_ value: Double) -> String { String(format: "%.15G", locale: Locale.current, value) }
    // Excel dates are civil times. Use a fixed calendar clock so daylight-saving transitions do not shift the mean.
    // Match only the engine's typed date representation, never parse ordinary text as a calendar value.
    private final class CalendarValues {
        private let clock = DateFormatter()
        init() {
            clock.locale = Locale(identifier:"en_US_POSIX")
            clock.calendar = Calendar(identifier:.gregorian)
            clock.timeZone = TimeZone(secondsFromGMT:0)
            clock.dateFormat = "yyyy-MM-dd HH:mm:ss"
            clock.isLenient = false
        }
        func seconds(_ value: String) -> Double? {
            let parts = value.split(separator:".", omittingEmptySubsequences:false)
            guard parts.count == 1 || parts.count == 2 else { return nil }
            let full = String(parts[0]) + (parts[0].count == 10 ? " 00:00:00" : "")
            guard full.count == 19, let date = clock.date(from:full), clock.string(from:date) == full else { return nil }
            var time = date.timeIntervalSinceReferenceDate
            if parts.count == 2 {
                guard (1...7).contains(parts[1].count), parts[1].allSatisfy(\.isNumber),
                      let fraction = Double("0." + parts[1]) else { return nil }
                time += fraction
            }
            return time
        }
        func display(_ seconds: Double) -> String {
            let milliseconds = (seconds * 1000).rounded()
            let whole = floor(milliseconds / 1000)
            let full = clock.string(from:Date(timeIntervalSinceReferenceDate:whole))
            let fraction = Int(milliseconds - whole * 1000)
            if fraction != 0 { return full + String(format:".%03d", fraction) }
            return full.hasSuffix(" 00:00:00") ? String(full.prefix(10)) : full
        }
    }

    private static func describe(_ stat: String, _ numbers: [Double], _ sum: Double, _ dates: CalendarValues?, _ percent: Bool) -> String? {
        func show(_ x: Double) -> String {
            dates?.display(x) ?? (WorksheetEconomy.show(x) + (percent ? "%" : ""))
        }
        let n = numbers.count
        if stat == "count" { return "count = \(n)" }
        let values = numbers.sorted()
        if stat == "largest" || stat == "maximum" { return "maximum = " + show(values[n - 1]) }
        if stat == "smallest" || stat == "minimum" { return "minimum = " + show(values[0]) }
        var median = values[n / 2]
        if n % 2 == 0 {
            let lower = values[n / 2 - 1], middle = lower + median
            median = middle.isFinite ? middle / 2 : lower / 2 + median / 2
        }
        if stat == "median" { return "median = " + show(median) }
        guard sum.isFinite else { return nil }
        if stat == "sum" { return "sum = " + show(sum) }
        let mean = sum / Double(n)
        if stat == "mean" || stat == "average" { return "mean = " + show(mean) }
        return "count = \(n), mean = \(show(mean)), median = \(show(median)), minimum = \(show(values[0])), maximum = \(show(values[n - 1]))" + (dates == nil ? ", sum = \(show(sum))" : "")
    }

    // The paired t test's result as displayed in the editor. No heading, label, chart or other free text of an editable
    // report is ever put into the answer.
    private static let number = #"[+-]?[0-9]+(?:[.,][0-9]+)?(?:[Ee][+-]?[0-9]+)?"#
    private static let paired = try! NSRegularExpression(pattern:
        #"\A(?:Paired t test )?For differences (?:(?<pair>between) [^:=]+ and [^:=]+|listed in [^:=]+): "#
        + "Mean of differences = (?<mean>" + number + #") \(n = (?<n>[0-9]+)\) "#
        + "Standard deviation = (?<sd>" + number + ") Standard error = (?<se>" + number + ") "
        + #"(?<level>[0-9]+(?:[.,][0-9]+)?)% CI = (?<low>"# + number + ") to (?<high>" + number + ") "
        + "df = (?<df>[0-9]+) t = (?<t>" + number + ") "
        + "One sided P [=<>] (?<one>" + number + ") Two sided P (?<op>[=<>]) (?<p>" + number + ")"
        + #"(?: Power \(for [0-9.,]+% significance\) (?:[=<>] [0-9.,]+%|\*))?"#
        + "(?: (?<agreement>Two sample analysis of agreement) [0-9.,]+% Limits of agreement = "
        + number + " to " + number + #"(?: .*)?)?\z"#)

    /// The explanation of the paired t test at the top of an approved page of results, newest first. Nil when the
    /// result in front is incomplete, ambiguous or another analysis: no earlier result is looked for.
    static func pairedExplanation(_ page: [String: Any]) -> String? {
        guard page["offset"] as? Int == 0, let row = (page["results"] as? [[String: Any]])?.first,
              row["operation"] as? String == "TPaired", row["truncated"] as? Bool == false,
              let displayed = row["text"] as? String, !displayed.isEmpty, displayed.utf16.count <= 6000 else { return nil }
        let text = collapsed(displayed).replacingOccurrences(of: "−", with: "-").replacingOccurrences(of: "–", with: "-")
        guard let found = match(paired, text), text.components(separatedBy: "Mean of differences =").count == 2 else { return nil }
        func field(_ key: String) -> String {
            Range(found.range(withName: key), in: text).map { String(text[$0]) } ?? ""
        }
        func read(_ key: String) -> Double? {
            Double(field(key).replacingOccurrences(of: ",", with: ".")).flatMap { $0.isFinite ? $0 : nil }
        }
        func sign(_ x: Double) -> Int { x > 0 ? 1 : x < 0 ? -1 : 0 }
        guard let n = Int(field("n")), n >= 2, let df = Int(field("df")), df == n - 1,
              let mean = read("mean"), let t = read("t"), sign(mean) == sign(t),
              let sd = read("sd"), sd > 0, let se = read("se"), se > 0,
              let level = read("level"), level > 0, level < 100,
              let low = read("low"), let high = read("high"), low < high, mean >= low, mean <= high,
              let one = read("one"), one > 0, one <= 0.5, let p = read("p"), p > 0, p <= 1 else { return nil }
        let estimate = found.range(withName: "pair").location != NSNotFound
            ? "For the \(n) complete pairs, the mean difference (first measurement minus second) was \(field("mean")). "
                + (mean > 0 ? "The first measurement was higher on average."
                   : mean < 0 ? "The first measurement was lower on average." : "The two sample means were equal.")
            : "For the \(n) differences listed in the report, the mean was \(field("mean"))."
        let interval = low > 0 || high < 0
            ? "The interval excludes zero, supporting a difference in the population means."
            : "The interval includes zero. These data are compatible with no mean difference, but do not establish equivalence."
        var answer = estimate + "\n\nThe \(field("level"))% confidence interval for the mean difference was "
            + "\(field("low")) to \(field("high")) (two-sided P \(field("op")) \(field("p"))). \(interval)"
            + "\n\nThe paired t test assumes independent pairs and approximately normally distributed differences."
        if found.range(withName: "agreement").location != NSNotFound {
            answer += " The limits of agreement describe variation in individual differences. The confidence interval above concerns their mean."
        }
        return answer
    }
}
