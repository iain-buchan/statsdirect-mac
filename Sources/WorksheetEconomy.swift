import Foundation

/// Only complete, unambiguous questions are answered here. Matching “mean” inside
/// a clinical question, for example, would silently change what the user asked.
enum WorksheetEconomy {
    enum Intent: Equatable {
        case definition(String), summary, interpret, other
    }

    static let prefix = "Ask Copilot: "
    static func words(_ question: String) -> String {
        question.trimmingCharacters(in: CharacterSet.whitespacesAndNewlines.union(CharacterSet(charactersIn: ".?!")))
            .lowercased().split(whereSeparator: \.isWhitespace).joined(separator: " ")
    }

    static func asksForInterpretation(_ question: String) -> Bool {
        let q = words(question)
        return ["explain", "interpret", "explain this", "interpret this", "explain it", "what does this mean",
                "what do these results mean", "explain these results", "interpret these results",
                "interpret the results", "interpret my results", "interpret the report", "explain this report",
                "explain the results", "explain my results", "explain the report", "interpret this report",
                "explain the latest result", "interpret the latest result", "interpret this result",
                "explain this result", "interpret results", "explain results"].contains(q)
            || q == "yes, read the report and interpret the results of the paired student t test analysis"
    }

    static func intent(_ question: String) -> Intent {
        let q = words(question)
        if asksForInterpretation(q) { return .interpret }
        if let answer = definition(q) { return .definition(answer) }
        let summary = #"^(?:please )?(?:(?:summari[sz]e|describe|(?:give me )?(?:a )?summary (?:of|for)) (?:my |this |the )?(?:selection|selected (?:data|values|columns?|cells|rows|pairs))|(?:what is |calculate |find )?(?:the )?(?:mean|average|median|standard deviation|sd|range|minimum|maximum) (?:of|for) (?:my |this |the )?(?:selection|selected (?:values|data|cells|rows|column)))$"#
        if q.range(of:summary,options:.regularExpression) != nil { return .summary }
        return .other
    }

    static func asksForGuide(_ question: String) -> Bool {
        ["help me choose a statistical method", "help me choose a method", "help me choose",
         "help me choose an analysis", "choose a statistical method"].contains(words(question))
    }

    private static func definition(_ q: String) -> String? {
        var term = q
        if let start = ["what is ", "what's ", "what’s ", "define ", "explain "].first(where:q.hasPrefix) {
            term.removeFirst(start.count)
        } else if q.hasPrefix("what does "), q.hasSuffix(" mean") {
            term = String(q.dropFirst(10).dropLast(5))
        }
        if let article = ["a ", "an ", "the "].first(where:term.hasPrefix) { term.removeFirst(article.count) }
        switch term {
        case "mean", "arithmetic mean", "average":
            return "The arithmetic mean is the sum of the observed values divided by their count. A few extreme values can move it substantially."
        case "median":
            return "The median is the middle value after sorting the observations. For an even count, take the mean of the two middle values."
        case "standard deviation", "sd":
            return "The standard deviation measures how spread out observations are around their mean, in the same units as the observations. It is the square root of the variance."
        case "variance", "sample variance":
            return "The sample variance is the sum of squared distances from the sample mean divided by one less than the number of observations. Its units are squared."
        case "standard error", "standard error of the mean", "sem":
            return "A standard error estimates how much an estimate would vary across repeated samples. For the mean of independent, identically distributed observations, divide the sample standard deviation by the square root of the sample size."
        case "p value", "p-value", "p–value":
            return "A P value is the probability, assuming the null hypothesis and the test model, of a test statistic at least as extreme as the one observed. It does not give the probability that the null hypothesis is true."
        case "confidence interval", "ci", "95% confidence interval":
            return "A confidence interval gives a range of values compatible with the data and model. In repeated sampling under the model, a 95% confidence interval procedure covers the true value about 95% of the time."
        case "limits of agreement", "bland–altman plot", "bland-altman plot":
            return "A Bland–Altman plot shows each paired difference against the mean of its two measurements. For approximately normal differences with stable spread, the usual 95% limits of agreement are the mean difference plus and minus about 1.96 standard deviations of the differences. These describe individual differences."
        case "paired t test", "paired t-test", "paired student t test":
            return "A paired t test tests a hypothesis about the mean of the differences within matched pairs, usually that it is zero. It assumes independent pairs and, for exact small-sample inference, normally distributed differences."
        case "t test", "t-test":
            return "A t test compares a mean or a difference in means with a hypothesised value relative to its standard error. Use a paired test for matched observations and a two-sample test for independent groups."
        case "power", "statistical power":
            return "Power is the probability that a test rejects the null hypothesis for a specified alternative. It depends on the effect size, variability, study design, sample size and significance level."
        case "null hypothesis":
            return "The null hypothesis is the claim tested by a statistical test, such as a mean paired difference of zero. A failure to reject it does not establish that it is true."
        case "type i error", "type 1 error":
            return "A type I error occurs when a test rejects a true null hypothesis. The significance level sets the intended upper limit on that probability."
        case "type ii error", "type 2 error":
            return "A type II error occurs when a test fails to reject a false null hypothesis. Its probability for a particular alternative is one minus the power for that alternative."
        case "correlation", "pearson correlation", "pearson's correlation":
            return "Correlation describes how variables vary together. Pearson’s correlation ranges from −1 to 1 and measures linear association. Zero can still accompany a nonlinear relationship, and association alone does not establish causation."
        default: return nil
        }
    }

    /// Use only the data returned by the same consent-checked, error-checked
    /// rectangle as the remote provider. Numeric-looking categories stay text.
    static func summary(_ data: [String:Any]?, includesText: Bool, selectionLastRow: Int? = nil) -> String {
        let unavailable = "Select one visible rectangle of numeric measurements and ask again. Include any missing cells in their original positions."
        guard let data, !includesText, data["complete"] as? Bool == true,
              data["hasStaleFormulas"] as? Bool == false, data["hasErrors"] as? Bool == false,
              let first = data["firstRow"] as? Int, let last = data["lastRow"] as? Int,
              first >= 1, last >= first, last <= 1_048_576,
              let columns = data["columns"] as? [[String:Any]], (1...32).contains(columns.count) else { return unavailable }
        let end = selectionLastRow ?? last
        guard end >= last, end <= 1_048_576, (end-first+1)*columns.count <= 4000,
              end == last || data["blankRowsOmitted"] is String else { return unavailable }
        var lines = [String]()
        for column in columns {
            guard let index = column["index"] as? Int, (0...16383).contains(index),
                  let raw = column["values"] as? [Any], raw.count == last-first+1 else { return unavailable }
            var numbers = [Double]()
            for cell in raw where !(cell is NSNull) {
                guard let text = cell as? String, let value = Double(text), value.isFinite else { return unavailable }
                numbers.append(value)
            }
            let letter = WorksheetAIRead.columnName(index)
            let range = letter + String(first) + ":" + letter + String(end)
            guard let summary = describe(numbers) else { return unavailable }
            lines.append("**" + range + "**  " + summary + ". Missing " + String(end - first + 1 - numbers.count) + ".")
        }
        return lines.joined(separator:"\n\n")
    }

    /// Compensated sum keeps small terms when large terms cancel. Only
    /// normalise extreme magnitudes, by an exact binary scale. For the SD
    /// first remove a common offset so large, close values stay distinct.
    private static func describe(_ numbers: [Double]) -> String? {
        guard !numbers.isEmpty else { return "No numeric observations" }
        let sorted = numbers.sorted(), n = numbers.count, mid = n / 2
        let low = sorted[0], high = sorted[n-1], magnitude = max(abs(low), abs(high))
        let scale = magnitude == 0 || (-480...480).contains(magnitude.exponent) ? 1.0
            : Double(sign:.plus, exponent:magnitude.exponent, significand:1)
        func average(_ values: [Double]) -> Double {
            var sum = 0.0, compensation = 0.0
            for x in values {
                let next = sum + x
                compensation += abs(sum) >= abs(x) ? (sum - next) + x : (x - next) + sum
                sum = next
            }
            return (sum + compensation) / Double(n)
        }
        let values = scale == 1 ? numbers : numbers.map { $0 / scale }
        // Sum the original values where possible. For a large pair of
        // opposite signs, scaling first could underflow a small third term.
        let rawMean = average(numbers)
        let mean = rawMean.isFinite ? rawMean : average(values) * scale
        let a = sorted[(n-1)/2], b = sorted[mid]
        let median = (a + b).isFinite ? (a + b) / 2 : a / 2 + b / 2
        func compact(_ x: Double) -> String { String(format:"%.8g", locale:Locale(identifier:"en_US_POSIX"), x) }
        let close = low < high && compact(low) == compact(high)
        func show(_ x: Double) -> String { close ? String(x) : compact(x) }
        var line = "n = \(n), mean = \(show(mean)), median = \(show(median)), range \(show(low)) to \(show(high))"
        if n > 1 {
            let offset = values[0]
            let differences = values.map { $0 - offset }
            let centre = average(differences)
            let square = differences.reduce(0.0) { $0 + ($1 - centre) * ($1 - centre) }
            let sd = sqrt(square / Double(n-1)) * scale
            guard sd.isFinite else { return nil }
            line += ", sample SD = " + compact(sd)
        }
        return line
    }

    /// A native paired result only. Require one unambiguous displayed mean
    /// with count and its own two-sided interval. Never derive a level from
    /// the limits of agreement or use a hidden run record.
    static func pairedInterpretation(_ result: [String:Any]) -> String? {
        guard result["operation"] as? String == "TPaired", result["truncated"] as? Bool == false,
              let text = result["text"] as? String, text.utf16.count <= 6000 else { return nil }
        let lines = text.components(separatedBy:.newlines).map { $0.split(whereSeparator: \.isWhitespace).joined(separator:" ") }
        let number = #"[+−–-]?(?:[0-9]+(?:[.,][0-9]+)?|[.,][0-9]+)(?:[eE][+−-]?[0-9]+)?"#
        func fields(_ pattern: String, key: String) -> [String]? {
            let rows = lines.filter { $0.contains(key) }
            guard rows.count == 1, let row = rows.first,
                  let regex = try? NSRegularExpression(pattern:"^" + pattern + "$"),
                  let match = regex.firstMatch(in:row,range:NSRange(row.startIndex...,in:row)) else { return nil }
            return (1..<match.numberOfRanges).compactMap { Range(match.range(at:$0),in:row).map { String(row[$0]) } }
        }
        func value(_ s: String) -> Double? {
            let text = s.replacingOccurrences(of:",",with:".").replacingOccurrences(of:"−",with:"-").replacingOccurrences(of:"–",with:"-")
            return Double(text).flatMap { $0.isFinite ? $0 : nil }
        }
        guard let mean = fields(#"Mean of differences *= *("# + number + #") *\(n *= *([0-9]+)\)"#, key:"Mean of differences"),
              mean.count == 2, let m = value(mean[0]), let n = Int(mean[1]), (2...1_048_576).contains(n),
              let ci = fields(#"([0-9]+(?:[.,][0-9]+)?) *% *CI *= *("# + number + #") +to +("# + number + ")", key:"% CI"),
              ci.count == 3, let level = value(ci[0]), level > 0 && level < 100,
              let low = value(ci[1]), let high = value(ci[2]), low <= m && m <= high && low < high else { return nil }
        let direction = low > 0 ? "The whole interval is above zero, suggesting a positive population mean difference."
                      : high < 0 ? "The whole interval is below zero, suggesting a negative population mean difference."
                      : "The displayed interval includes zero. This does not establish that the two measurements agree."
        return "The latest result is a paired t test. It reports a mean difference of \(mean[0]) across \(n) paired differences. The \(ci[0])% confidence interval for the population mean difference is \(ci[1]) to \(ci[2]). \(direction) The sign follows the subtraction order used in the report."
    }
}
