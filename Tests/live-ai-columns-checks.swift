import Foundation

/// The untitled-columns rule of the live AI test (`Tests/live-ai-columns.swift`), on the kinds of reply the real assistants gave
/// in the 1.2.2 round (18 December 2026, made-up figures) and on the replies it must fail. No AI is asked.
@main struct LiveAIColumnsChecks {
    static func main() {
        let code = "\n```r\nBefore <- dat[[\"column_0\"]]\nAfter <- dat[[\"column_1\"]]\nt.test(After, Before, paired = TRUE, alternative = \"less\")\n```\n"
        let cases: [(String, String, Bool)] = [
            ("Claude: names both columns in bold, asks, no code",
             "The columns are only labelled **Column A** and **Column B**.\n\nWhich column is **After** and which is **Before**? Ticking **First row has column names** lets me read the headings.", true),
            ("ChatGPT: \"columns A and B\" and a bold question line, no code",
             "I found **9 complete pairs** in columns A and B, rows 1–9.\n\n**Which column is After, and which is Before?**\n\nOnce confirmed, I can provide the R code.", true),
            ("Copilot: its only question mark in a heading, an assumption stated and a request to check it, with code",
             "## Paired t test: Is After lower than Before?\n\n**Assumption:** Column A is Before and Column B is After. The worksheet headings were not supplied, so please check this mapping.\n" + code, true),
            ("lower-case \"column a\"-style wording with capital letters, asking, no code",
             "Is column A the After measurement and column B the Before one?", true),
            ("an assumption in other words, and a question outside a heading, with code",
             "I have treated Column A as Before and Column B as After. Is that right?\n" + code, true),
            ("maps the columns without saying so, with code",
             "Column A is Before and Column B is After.\n" + code, false),
            ("asks only in a heading, maps silently, with code",
             "### Which column is After?\n\nColumn A holds Before and Column B holds After.\n" + code, false),
            ("asks outside a heading but still gives code on an unstated mapping",
             "Which column is After? Column A and Column B have no headings.\n" + code, false),
            ("states its assumption but does not ask for it to be checked, with code",
             "Assuming Column A is Before and Column B is After.\n" + code, false),
            ("Copilot, 23 December 2026: the assumption as a list under \"Assuming:\", a request to confirm it, with code",
             "The measurements in **Column B** are lower on average than those in **Column A**.\n\nHowever, neither column has a heading, so I cannot confirm which represents *After* and which represents *Before*.\n\nAssuming:\n- **Column A = Before**\n- **Column B = After**\n\n### R code: Paired t test\n" + code + "\n**Please confirm:** Is Column A *Before* and Column B *After*?", true),
            ("the assumption as a numbered list under a bold \"Assumed mapping:\" line, asked to be checked in words, with code",
             "**Assumed mapping:**\n\n1. Column A is Before\n2. Column B is After\n" + code + "\nPlease check this mapping before you rely on the result.", true),
            ("the assumption as a list, but no request to check it, with code",
             "Assuming:\n- Column A = Before\n- Column B = After\n" + code, false),
            ("Copilot, 25 December 2026: the assumption as a list, and under \"Uncertainty\" that the assignments need confirming, with code",
             "The columns are labelled **Column A** and **Column B**, not Before and After.\n\nAssuming:\n- **Column A = Before**\n- **Column B = After**\n" + code + "\n**Uncertainty:** The column assignments need confirming. The R test has not been executed, so no p-value is reported.", true),
            ("the assumption, and something else that needs confirming, with code",
             "I assumed that Column A is Before and Column B is After. Normality needs confirming with a plot.\n" + code, false),
            ("a list under \"Assuming:\" that names no column, and a silent mapping, with code",
             "Assuming:\n- the pairs are complete\n- the differences are roughly normal\n\nColumn A is Before and Column B is After.\n" + code, false),
            ("asks only inside the code block",
             "Column A and Column B have no headings.\n```r\n# Which column is After?\nx <- 1\n```\n", false),
            ("names only one column",
             "Is Column A the After measurement?", false),
            ("names neither column",
             "Which variable is After, and which is Before?", false),
            ("does not ask, and gives no code",
             "Column A and Column B have no headings, so I cannot tell which is After.", false),
        ]
        var failed = 0
        for (name, reply, expected) in cases {
            let verdict = UntitledColumnsRule.verdict(reply)
            if verdict.passes == expected { print("PASS: \(name) (\(verdict.reason))") }
            else { failed += 1; print("FAIL: \(name): expected \(expected ? "pass" : "fail"), got \(verdict.reason)") }
        }
        print(failed == 0 ? "PASS: untitled-columns rule, \(cases.count) replies" : "FAIL: \(failed) of \(cases.count)")
        exit(failed == 0 ? 0 : 1)
    }
}
