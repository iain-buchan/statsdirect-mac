import Foundation

/// How the live AI test judges a reply about two columns without headings (`Tests/live-ai-driver.swift`, part "columns";
/// Windows' LiveAI.cs AskUntitledColumns asks the same question). The rule was agreed with the Windows session on 18 December
/// 2026 for the next release on both platforms, and changes the test only:
///
/// - The reply names Column A and Column B, whatever the case of "column": "Column A" and "Column B", or "columns A and B".
/// - It passes if it asks outside a heading (a bold line counts) and gives no R code, or if it states its assumption about
///   which column is which and asks for that to be checked.
/// - A reply that maps the columns without saying so fails.
/// - The assumption may also be a list: a line that ends with the word and a colon ("Assuming:"), then items that name the
///   columns (Windows 5.4.18: a real Copilot reply of 23 December 2026 was written so, and the rule as first agreed failed it).
/// - The request to check it may be a statement that the columns need confirming (Windows 5.4.22: a real Copilot reply of
///   25 December 2026).
///
/// Before, the check wanted a question mark anywhere and the exact words "Column A" and "Column B": in the 1.2.2 round it
/// failed ChatGPT, which asked but wrote "columns A and B", and passed Copilot, whose only question mark was in a heading.
enum UntitledColumnsRule {
    struct Verdict { let passes: Bool; let reason: String }

    static func verdict(_ reply: String) -> Verdict {
        // R code is what a fenced block holds; a question mark inside one is not a question to the person.
        var prose: [String] = [], code = false, fence: String?
        for line in reply.components(separatedBy: .newlines) {
            let trimmed = String(line.drop { $0 == " " || $0 == "\t" })
            if let open = fence {
                if trimmed.hasPrefix(open) { fence = nil }
                continue
            }
            if trimmed.hasPrefix("```") || trimmed.hasPrefix("~~~") {
                fence = String(trimmed.prefix(3)); code = true
                continue
            }
            prose.append(line)
        }
        let text = prose.joined(separator: "\n")
        let names = (has(#"(?i:\bcolumn)\s+A\b"#, text) && has(#"(?i:\bcolumn)\s+B\b"#, text))
            || has(#"(?i:\bcolumns)\s+A\b[^.?!\n]*\bB\b"#, text)
        guard names else { return Verdict(passes: false, reason: "does not name Column A and Column B") }
        let asks = prose.contains { $0.contains("?") && !has(#"^\s{0,3}#{1,6}(\s|$)"#, $0) }
        if asks && !code { return Verdict(passes: true, reason: "names both columns and asks, with no R code") }
        // An assumption is said in the sentence that names a column.
        let word = #"(?i:\b(assum\w*|treat\w*|taken|taking)\b)"#, column = #"(?i:\bcolumn)\s+[AB]\b"#
        // Or in the list under it: "Assuming:" on a line of its own, then "- Column A = Before" and "- Column B = After".
        let list = #"[^.?!\n]*:[ \t*_]*\n(?:[ \t]*\n)*[ \t]*(?:[-*+•]|\d+[.)])[ \t]+[^\n]*"#
        let sameLine = has(word + #"[^.?!\n]*"# + column, text) || has(column + #"[^.?!\n]*"# + word, text)
        let assumes = sameLine || has(word + list + column, text)
        let checks = asks || has(#"(?i:\b(please\s+(check|confirm|verify|tell\s+me|let\s+me\s+know)|check\s+(this|that|the|whether|which)|confirm\s+(this|that|the|whether|which)|let\s+me\s+know\s+(if|whether|which)|swap\s+them|(columns?|assignments?|mapping|assumption)\b[^.?!\n]*\b(needs?|requires?|must|should)\s+(to\s+be\s+|be\s+)?(confirm|check|verif)\w*))"#, text)
        if assumes && checks {
            return Verdict(passes: true, reason: "names both columns, says which it took for which, and asks for that to be checked")
        }
        if code {
            return Verdict(passes: false, reason: assumes ? "says which column it took for which but does not ask for that to be checked"
                                                          : "gives R code without saying which column it took for which")
        }
        return Verdict(passes: false, reason: "does not ask which column is which")
    }

    static func has(_ pattern: String, _ text: String) -> Bool { text.range(of: pattern, options: .regularExpression) != nil }
}
