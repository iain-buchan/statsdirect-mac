import Foundation

/// The packaged Help page closest to a question, found on this Mac (Windows 5.4.19, `WorksheetAIHelp.Search` and
/// `ClosestPage`). The conversation names it when Gemini, which cannot search StatsDirect Help, asked for a tool in place of
/// an answer. It is worked out after the request was blocked, and nothing more is sent to Google.
struct HelpClosestPage: Equatable {
    let title: String
    let url: String

    private static let publicHelp = "https://www.statsdirect.com/help/"
    private static let largestFile = 2_000_000
    private static let words = try! NSRegularExpression(pattern: "[\\p{L}\\p{N}]{2,}")
    private static let common: Set<String> = [
        "about", "and", "are", "can", "could", "does", "from", "have", "how", "into", "its", "please", "should", "that", "the",
        "this", "what", "when", "which", "with", "would", "your"
    ]

    /// Nil when no page is close: only a page whose title has a word of the question that few pages use counts, such as
    /// "propensity" or "median". Words such as "data" and "test" are on most pages, and a question made of those is about the
    /// user's own data. Nil too for a Help folder that is missing or damaged.
    static func find(_ question: String, in help: URL) -> HelpClosestPage? {
        guard !question.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, let index = index(in: help) else { return nil }
        let question = expanded(question)
        var asked: [String] = []
        for word in split(question) where !common.contains(word) && !asked.contains(word) { asked.append(word) }
        let count = index.documents.count
        var scores: [Int: Double] = [:]
        for word in asked.prefix(24) {
            guard let postings = index.terms[word] else { continue }
            let scale = 1 + log(Double(count + 1) / Double(postings.count + 1))
            for posting in postings where posting.count > 1 && posting[0] >= 0 && posting[0] < count {
                scores[posting[0], default: 0] += Double(posting[1]) * scale
            }
        }
        var telling = Set(asked.filter { (index.terms[$0]?.count).map { $0 * 10 <= count } ?? false })
        // "Check" is what a user does with any data: it is about the page Check Scale only when the question names a scale.
        if !has(#"\bscales?\b"#, in: question) { telling.remove("check") }
        let best = scores.sorted { $0.value == $1.value ? $0.key < $1.key : $0.value > $1.value }
        return best.lazy.compactMap { page(index.documents[$0.key], in: help) }.prefix(3)
            .first { split($0.title).contains(where: telling.contains) }
    }

    /// The question with the chapter's own name put before it, where it has one of the usual names of weighting, matching or causal
    /// diagrams, which are not in the chapters' titles (Windows 5.4.19, `ClosestPage`, whose expressions these are). It is used for
    /// this search on the Mac only: the question itself is not changed. Weighting for missing data, for censoring, for people who did
    /// not respond or left, or in a meta-analysis is another technique, and is left to the ordinary search.
    static func expanded(_ asked: String) -> String {
        func has(_ expression: String) -> Bool { Self.has(expression, in: asked) }
        var question = asked
        if has(#"\b(?:dags?|directed[\s-]+acyclic[\s-]+graphs?)\b"#) { question = "graphical model designer " + question }
        let missing = has(#"\b(?:missing[\s-]+(?:data|values?)|censor(?:ing|ed)|non[\s-]?respon(?:se|ders?)|attrition|drop[\s-]?outs?)\b"#)
        let otherUse = missing || has(#"\b(?:loss[\s-]+to[\s-]+follow[\s-]?up|meta[\s-]?analys(?:is|es)|inverse[\s-]+variance)\b"#)
        let ofCovariates = has(#"\b(?:balance|matching)\b"#)
            && has(#"\b(?:smds?|standardi[sz]ed[\s-]+mean[\s-]+differences?|covariates?)\b"#)
        let balance = ofCovariates || has(#"\bbalance\b"#) && has(#"\bweight(?:ing|ed|s)\b"#)
        let named = has(#"\b(?:iptw|ipw|inverse[\s-]+probability(?:[\s-]+of[\s-]+treatment)?[\s-]+weight(?:ing|ed|s)?|calipers?)\b"#)
        if !otherUse, balance || named { question = "propensity " + question }
        return question
    }

    /// The sentence for the conversation, or "" when there is no page to name (Windows `ScriptAIPane.GeminiHelpLink`).
    static func sentence(for question: String, in help: URL) -> String {
        guard let page = find(question, in: help) else { return "" }
        let product = " - StatsDirect"
        let title = page.title.hasSuffix(product) ? String(page.title.dropLast(product.count)) : page.title
        return "\n\nThis StatsDirect Help page may answer your question: ["
            + title.filter { $0 != "[" && $0 != "]" } + "](" + page.url + ")"
    }

    private static func has(_ expression: String, in text: String) -> Bool {
        text.range(of: expression, options: [.regularExpression, .caseInsensitive]) != nil
    }

    private static func split(_ text: String) -> [String] {
        let text = text.lowercased()
        return words.matches(in: text, range: NSRange(text.startIndex..., in: text)).compactMap { Range($0.range, in: text).map { String(text[$0]) } }
    }

    private struct Index {
        let documents: [[String: Any]]
        let terms: [String: [[Int]]]
    }

    private static func index(in help: URL) -> Index? {
        let file = help.appendingPathComponent("search-index.js"), prefix = "window.StatsDirectSearch="
        guard let size = try? file.resourceValues(forKeys: [.fileSizeKey]).fileSize, size <= largestFile,
              let text = try? String(contentsOf: file, encoding: .utf8).trimmingCharacters(in: .whitespacesAndNewlines),
              text.hasPrefix(prefix), text.hasSuffix(";"),
              let value = try? JSONSerialization.jsonObject(with: Data(text.dropFirst(prefix.count).dropLast().utf8)) as? [String: Any],
              let documents = value["documents"] as? [[String: Any]], let terms = value["terms"] as? [String: [[Int]]] else { return nil }
        return Index(documents: documents, terms: terms)
    }

    /// A page of the index that is in the packaged Help, at its address on the website.
    private static func page(_ document: [String: Any], in help: URL) -> HelpClosestPage? {
        guard let path = document["url"] as? String, let title = document["title"] as? String, !path.isEmpty,
              !path.hasPrefix("/"), !path.split(separator: "/").contains(".."),
              FileManager.default.fileExists(atPath: help.appendingPathComponent(path).path),
              let address = path.addingPercentEncoding(withAllowedCharacters: .urlPathAllowed) else { return nil }
        return HelpClosestPage(title: String(title.prefix(160)), url: publicHelp + address)
    }
}
