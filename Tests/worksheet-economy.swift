import Cocoa
import WebKit

/// Microsoft Copilot's routine answers on this computer, by Windows' rules and in Windows' words (5.4.12).
extension CopilotChecks {
    static func worksheetEconomyRules() throws {
        // Windows 5.4.13: the words for Claude and Google Gemini, and Copilot's own unchanged.
        let copilotTexts: Bool = WorksheetEconomy.prefix(for: .copilot) == WorksheetEconomy.prefix
            && WorksheetEconomy.localNotice(for: .copilot) == WorksheetEconomy.localNotice
        let copilotCosts: Bool = WorksheetEconomy.draftNotice(for: .copilot) == WorksheetEconomy.draftNotice
            && WorksheetEconomy.draftHelp(for: .copilot) == WorksheetEconomy.draftHelp
        let copilotLabels: Bool = WorksheetEconomy.draftTitle(for: .copilot) == "Prepare draft for Copilot"
            && WorksheetAIPane.localContext(.copilot) == "On this computer · Nothing sent to Copilot"
        try check(copilotTexts && copilotCosts && copilotLabels, "Copilot's words for the answers on this computer are unchanged")
        let claudeTexts: Bool = WorksheetEconomy.prefix(for: .claude) == "Ask Claude: "
            && WorksheetEconomy.localNotice(for: .claude) == "Answered on this computer. Nothing was sent to Claude."
        let claudeNotice: String = "Review sharing before pressing Send. This request is charged to your Claude API key."
        let claudeHelp: String = "Review the draft and sharing choices before sending. A Claude request is charged to your API key."
        let claudeCosts: Bool = WorksheetEconomy.draftNotice(for: .claude) == claudeNotice && WorksheetEconomy.draftHelp(for: .claude) == claudeHelp
        let claudeLabels: Bool = WorksheetEconomy.draftTitle(for: .claude) == "Prepare draft for Claude"
            && WorksheetAIPane.localContext(.claude) == "On this computer · Nothing sent to Claude"
        try check(claudeTexts && claudeCosts && claudeLabels, "the words for Claude are Windows' (5.4.13)")
        let geminiTexts: Bool = WorksheetEconomy.prefix(for: .gemini) == "Ask Gemini: "
            && WorksheetEconomy.localNotice(for: .gemini) == "Answered on this computer. Nothing was sent to Gemini."
        let geminiNotice: String = "Review sharing before pressing Send. This request counts towards Google's usage limits."
        let geminiHelp: String = "Review the draft and sharing choices before sending. A Gemini request counts towards Google's usage limits."
        let geminiCosts: Bool = WorksheetEconomy.draftNotice(for: .gemini) == geminiNotice && WorksheetEconomy.draftHelp(for: .gemini) == geminiHelp
        let geminiLabels: Bool = WorksheetEconomy.draftTitle(for: .gemini) == "Prepare draft for Gemini"
            && WorksheetAIPane.localContext(.gemini) == "On this computer · Nothing sent to Gemini"
        try check(geminiTexts && geminiCosts && geminiLabels, "the words for Google Gemini are Windows' (5.4.13)")
        for lead in ["Ask Claude: ", "Ask Gemini: "] {
            let sentOn: Bool = WorksheetEconomy.definition(lead + "What is a P value?") == nil
                && !WorksheetEconomy.asksForSummary(lead + "Summarise my selection.")
                && !WorksheetEconomy.asksForGuide(lead + "Help me choose a statistical method.")
            try check(sentOn, "a question that starts with “" + lead + "” is not answered on this computer")
        }
        for q in ["What is a p-value?", "What is statistical power?", "What is a mean?", "What is the median?",
                  "What is the arithmetic mean?", "What does arithmetic mean mean?", "What is the standard error of the mean?",
                  "What is a standard deviation?", "What is a confidence interval?", "define IQR", "Please explain correlation.",
                  "What is the difference between the mean and median?", "What does standard error mean?", "what's   a P value?!"] {
            try check(WorksheetEconomy.definition(q)?.isEmpty == false, "local meaning for " + q)
            try check(WorksheetEconomy.definition("Ask Copilot: " + q) == nil, "an explicit request bypasses the local meaning for " + q)
        }
        try check(WorksheetEconomy.definition("What is a P value?")?.hasPrefix("The P value is the probability, under the null hypothesis") == true
                  && WorksheetEconomy.definition("What is the mean?") == "Add the observations and divide by their number. An extreme value can shift the mean substantially.",
                  "the meanings are Windows' sentences")
        // Windows 5.4.13: a term that ends in "mean" keeps its last word.
        try check(WorksheetEconomy.definition("What is the arithmetic mean?") == WorksheetEconomy.definition("What is the mean?")
                  && WorksheetEconomy.definition("What is the standard error of the mean?") == WorksheetEconomy.definition("What is a standard error?")
                  && WorksheetEconomy.definition("What does the standard error of the mean mean?") == WorksheetEconomy.definition("What is a standard error?")
                  && WorksheetEconomy.definition("define arithmetic mean")?.hasPrefix("Add the observations") == true
                  && WorksheetEconomy.definition("What does arithmetic mean?") == nil,
                  "the arithmetic mean and the standard error of the mean are answered on this computer")
        for q in ["What does power mean?", "How does power depend on the prevalence?", "What does a difference of 2 mean?",
                  "What is the mean age?", "Explain why this p-value changed", "What is a variance?",
                  "What is a confidence interval? " + String(repeating: "x", count: 160)] {
            try check(WorksheetEconomy.definition(q) == nil, "no canned meaning for " + q)
        }
        for q in ["Summarise my selection.", "summarize the selection", "What is the mean of the selected values?",
                  "median of selection", "count the selected cells", "Please give me the sum of my selected numbers please.",
                  "largest value in the current selection"] {
            try check(WorksheetEconomy.asksForSummary(q), "local summary request: " + q)
        }
        for q in ["Describe the selected pairs", "Summarise my selection excluding zero", "Ask Copilot: Summarise my selection",
                  "What is the standard deviation of this selection?", "Use the median to summarise my selection", "What is the mean age?"] {
            try check(!WorksheetEconomy.asksForSummary(q), "not a local summary request: " + q)
        }
        for q in ["Explain the latest result.", "Interpret these results", "explain", "Please explain this report",
                  "summarise the paired t test results", "Can you interpret it please?", WorksheetEconomy.pairedOfferAnswer] {
            try check(WorksheetEconomy.asksForExplanation(q), "local explanation request: " + q)
        }
        for q in ["Explain this report to my patient", "Interpret these results in R", "What does this mean for the patient?",
                  "Ask Copilot: Explain the latest result."] {
            try check(!WorksheetEconomy.asksForExplanation(q), "not a local explanation request: " + q)
        }
        try check(WorksheetEconomy.asksCopilotToExplain("Ask Copilot: Explain this report") && !WorksheetEconomy.asksCopilotToExplain("Explain this report")
                  && !WorksheetEconomy.asksCopilotToExplain("Ask Copilot: Explain this report to my patient"),
                  "a prefixed request to explain the result is recognised for the report question")
        try check(WorksheetEconomy.asksForGuide("Help me choose a method") && WorksheetEconomy.asksForGuide("please help me choose a statistical test?")
                  && !WorksheetEconomy.asksForGuide("Help me choose") && !WorksheetEconomy.asksForGuide("Help me choose a method for survival data"),
                  "only the plain request starts the method guide")

        func summary(_ v: [Any], ask: String = "Summarise my selection.", text: Bool = false, overrides: [String:Any] = [:]) -> String {
            var data: [String:Any] = ["complete":true,"hasStaleFormulas":false,"hasErrors":false,"firstRow":2,"lastRow":v.count+1,
                                    "rowCount":v.count,"columns":[["index":26, "values":v]]]
            data.merge(overrides) { _, new in new }
            return WorksheetEconomy.summary(ask, data, includesText:text)
        }
        try check(summary(["26","53",NSNull(),"68"]) == "Column AA — count = 3, mean = 49, median = 53, minimum = 26, maximum = 68, sum = 147.\n\nBlank cells were excluded from each column separately.",
                  "the summary of one column with a blank cell, in Windows' form")
        try check(summary(["26","53","68"], ask:"What is the mean of the selected values?") == "Column AA — mean = 49."
                  && summary(["26","53","68"], ask:"median of selection") == "Column AA — median = 53."
                  && summary(["26","53","68","70"], ask:"median of selection") == "Column AA — median = 60.5."
                  && summary(["26","53","68"], ask:"count the selected cells") == "Column AA — count = 3."
                  && summary(["26","53","68"], ask:"sum of selection") == "Column AA — sum = 147."
                  && summary(["26","53","68"], ask:"smallest value in the selection") == "Column AA — minimum = 26."
                  && summary(["26","53","68"], ask:"maximum of my selected data") == "Column AA — maximum = 68.",
                  "one statistic when one is asked for")
        let two = WorksheetEconomy.summary("Summarise my selection.", ["complete":true,"hasStaleFormulas":false,"hasErrors":false,"firstRow":2,"lastRow":3,
            "rowCount":2,"headingsOmitted":"Row 1 is configured as column headings.","blankRowsOmitted":"Rows 4 to 5 are blank.",
            "columns":[["index":0,"values":["1","3"]],["index":1,"values":["2","4"]]]], includesText:false)
        try check(two == "Column A — count = 2, mean = 2, median = 2, minimum = 1, maximum = 3, sum = 4.\n\nColumn B — count = 2, mean = 3, median = 3, minimum = 2, maximum = 4, sum = 6.\n\nText headings in row 1 were excluded.\n\nBlank cells were excluded from each column separately.",
                  "two columns, with the lines about headings and blank cells")
        try check(summary(["1e200","-1e200","3"], ask:"mean of selection") == "Column AA — mean = 1."
                  && summary(["1e308","1e308"], ask:"median of selection") == "Column AA — median = 1E+308.",
                  "the compensated sum keeps a small term, and the median of two large values stays finite")
        try check(summary(["1e308","1e308"]) == "These numbers exceed the range of this calculation. Check their scale before trying again."
                  && summary([NSNull(),"  "]) == "At least one selected column has no numeric values. Select columns with numeric data.",
                  "a sum out of range and a column without numbers are said")
        try check(WorksheetEconomy.summary("Summarise my selection.", nil, includesText:false) == WorksheetEconomy.summaryUnavailable
                  && WorksheetEconomy.summary("How are you?", ["complete":true], includesText:false) == WorksheetEconomy.summaryUnavailable,
                  "no selected block, or no request, has no summary")
        for value in [summary(["NaN"]), summary(["Inf"]), summary(["twelve"]), summary(["01"],text:true), summary([true]),
                      summary(["4"],overrides:["complete":false]), summary(["4"],overrides:["hasStaleFormulas":true]),
                      summary(["4"],overrides:["hasErrors":true]), summary(["4"],overrides:["lastRow":6]),
                      summary(["4"],overrides:["columns":[["index":3,"values":["4"]],["index":5,"values":["4"]]]]),
                      summary(Array(repeating:"0",count:4001))] {
            try check(value == WorksheetEconomy.summaryInvalid, "an incomplete, unsafe or non-numeric selection has no numerical answer")
        }

        // The engine's own report (Tests/paired-engine-report.html), as the editor displays it.
        let displayed = "Paired t test\n\nFor differences between PEFR Before and PEFR After:\nMean of differences = 56.111111  (n = 9)\nStandard deviation = 34.173983\nStandard error = 11.391328\n\n95% CI = 29.842662 to 82.37956\n\ndf =  8\nt = 4.925774\n\nOne sided P = 0.0006\nTwo sided P = 0.0012\n\nPower (for 5% significance) = 98.98%"
        func explain(_ text: String, op: String = "TPaired", cut: Bool = false, offset: Int = 0) -> String? {
            WorksheetEconomy.pairedExplanation(["offset":offset,"results":[["text":text,"operation":op,"truncated":cut]]])
        }
        try check(explain(displayed) == "For the 9 complete pairs, the mean difference (first measurement minus second) was 56.111111. The first measurement was higher on average.\n\nThe 95% confidence interval for the mean difference was 29.842662 to 82.37956 (two-sided P = 0.0012). The interval excludes zero, supporting a difference in the population means.\n\nThe paired t test assumes independent pairs and approximately normally distributed differences.",
                  "the paired t test in front is explained in Windows' words")
        let agreement = explain(displayed + "\n\nTwo sample analysis of agreement\n\n95% Limits of agreement = -10.868664 to 123.090886")
        try check(agreement?.hasSuffix(" The limits of agreement describe variation in individual differences. The confidence interval above concerns their mean.") == true,
                  "limits of agreement are kept apart from the interval for the mean")
        let listed = explain("For differences listed in Change:\nMean of differences = −0,5 (n = 10)\nStandard deviation = 2,1\nStandard error = 0,66\n90% CI = −1,7 to 0,7\ndf = 9\nt = −0,75\nOne sided P = 0,2362\nTwo sided P = 0,4724\nPower (for 5% significance) *")
        try check(listed?.hasPrefix("For the 10 differences listed in the report, the mean was -0,5.") == true
                  && listed?.contains("The 90% confidence interval for the mean difference was -1,7 to 0,7 (two-sided P = 0,4724). The interval includes zero.") == true,
                  "a column of differences, decimal commas and an interval that includes zero")
        for value in [explain(displayed,op:"Other"), explain(displayed,cut:true), explain(displayed,offset:4),
                      explain(displayed + "\n\nA note typed into the report"), explain(displayed + "\n" + displayed),
                      explain(displayed.replacingOccurrences(of:"df =  8",with:"df =  7")),
                      explain(displayed.replacingOccurrences(of:"t = 4.925774",with:"t = -4.925774")),
                      explain(displayed.replacingOccurrences(of:"95% CI = 29.842662",with:"95% CI = 59.842662")),
                      explain("Mean of differences = 56.111111 (n = 9)\n95% CI = 29.842662 to 82.37956")] {
            try check(value == nil, "only one complete, consistent paired t test qualifies")
        }
    }

    static func worksheetEconomyChecks(_ v: Viewer, pane: WorksheetAIPane, mock: FixtureHTTP, book: Document, report: Document) async throws {
        try worksheetEconomyRules()
        func submit(_ q: String) async throws {
            pane.input.string = q
            pane.send()
            try await wait(q) { !pane.isBusy }
        }
        func share(_ yes: Bool) {
            if pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
            if (pane.share.state == .on) != yes { pane.share.performClick(nil) }
            if yes && pane.confirm.state == .off { pane.confirm.performClick(nil) }
        }
        func notice() -> String { StreamingChecks.label(pane.view, "worksheet-ai-notice") }
        func last() -> [String:String] { pane.conversationMessages.last ?? [:] }
        let first = mock.requests.count
        try await submit("What is a confidence interval?")
        try check(mock.requests.count == first && pane.clarification == nil && last()["localOnly"] == "true"
                  && last()["text"]?.hasPrefix(WorksheetEconomy.heading + "A confidence interval shows a range") == true
                  && notice() == WorksheetEconomy.localNotice,
                  "a term's meaning in front of a report needs no report access and no provider request (notice \(notice()))")
        v.tabs.selectTabViewItem(book.item)
        try await wait("Example for local summary") { v.active === book && pane.workbookID == book.id && pane.share.state == .on }
        for n in [5,9] {
            _ = try await book.web.callAsyncJavaScript("statsDirectGrid.selectCells({x:0,y:1,width:2,height:\(n)}); return true",arguments:[:],in:nil,contentWorld:.page)
            try await wait("Example selection") { book.aiWorksheet?.label == "A2:B\(n+1)" }
            try await submit("Summarise my selection.")
            let body = last()["text"] ?? ""
            try check(last()["localOnly"] == "true" && last()["reads"] == nil && body.hasPrefix(WorksheetEconomy.heading + "Column A — count = \(n), mean = ")
                      && body.contains("\n\nColumn B — count = \(n), mean = ") && mock.requests.count == first,
                      "the local summary of the Example has only \(n) rows, no provider call and no Data used line (\(body))")
        }
        _ = try await book.web.callAsyncJavaScript("statsDirectGrid.selectCells({x:0,y:1,width:2,height:11}); return true",arguments:[:],in:nil,contentWorld:.page)
        try await wait("Example trailing blanks") { book.aiWorksheet?.label == "A2:B12" }
        try await submit("What is the mean of the selected values?")
        let trimmed = last()["text"] ?? ""
        try check(trimmed.contains("Column A — mean = ") && trimmed.contains("Column B — mean = ") && !trimmed.contains("count =")
                  && trimmed.hasSuffix("Blank cells were excluded from each column separately.") && mock.requests.count == first,
                  "one statistic for A2:B12, whose two blank rows are said (\(trimmed))")
        _ = try await book.web.callAsyncJavaScript("statsDirectGrid.selectCells({x:0,y:1,width:1,height:1}); return true",arguments:[:],in:nil,contentWorld:.page)
        try await wait("cursor after summary") { book.aiWorksheet?.singleCell == true }
        try await submit("Summarise my selection.")
        try check(last()["text"] == WorksheetEconomy.heading + WorksheetEconomy.summaryUnavailable && mock.requests.count == first,
                  "with no block selected there is no local summary, and the whole worksheet is not summarised in its place")

        // The More menu: quick drafts, the draft for Copilot and the requests since launch.
        func control(_ view: NSView, _ id: String) -> NSView? {
            if view.identifier?.rawValue == id { return view }
            for child in view.subviews { if let found = control(child, id) { return found } }
            return nil
        }
        guard let more = control(pane.view, "worksheet-ai-more") as? NSPopUpButton, let menu = more.menu else {
            try check(false, "the More menu is present"); return
        }
        func item(_ id: String) -> NSMenuItem? { menu.items.first { $0.identifier?.rawValue == id } }
        menu.delegate?.menuNeedsUpdate?(menu)
        // The count is of every question sent to Copilot since this run of the program started, in any window.
        func requests() -> Int? {
            guard let title = item("copilot-usage")?.title, title.hasPrefix("Copilot requests since launch · ") else { return nil }
            return Int(title.dropFirst("Copilot requests since launch · ".count))
        }
        let counted = requests()
        try check(item("copilot-quick")?.isHidden == false && item("copilot-draft")?.isHidden == false
                  && counted != nil && item("copilot-usage")?.isEnabled == false,
                  "More shows Copilot's quick answers, its draft item and the requests since launch (\(item("copilot-usage")?.title ?? "none"))")
        guard let term = item("copilot-quick")?.submenu?.items.first(where: { $0.title == "Standard deviation" }), let action = term.action else {
            try check(false, "Quick answers lists Standard deviation"); return
        }
        NSApp.sendAction(action, to: term.target, from: term)
        try check(pane.input.string == "What is a standard deviation?" && notice() == WorksheetEconomy.quickNotice,
                  "a quick answer is put in the box as a draft, with the line that it stays here")
        pane.send()
        try await wait("quick answer") { !pane.isBusy }
        try check(last()["text"]?.hasPrefix(WorksheetEconomy.heading + "The standard deviation describes the spread") == true
                  && pane.input.string.isEmpty && mock.requests.count == first, "Send answers the unchanged draft on this computer")
        NSApp.sendAction(action, to: term.target, from: term)
        let edited = "What is a standard deviation in my study of 12 patients?"
        pane.input.string = edited
        let rows = pane.conversationMessages.count
        pane.send()
        try check(notice() == WorksheetEconomy.changedNotice && pane.input.string == edited && pane.conversationMessages.count == rows
                  && mock.requests.count == first, "an edited quick draft is not sent on the first press")
        menu.delegate?.menuNeedsUpdate?(menu)
        guard let draft = item("copilot-draft"), draft.isEnabled, let prepare = draft.action else {
            try check(false, "Prepare draft for Copilot is available for a draft"); return
        }
        pane.input.string = "What is a standard deviation?"
        NSApp.sendAction(prepare, to: draft.target, from: draft)
        let explicit = "Ask Copilot: What is a standard deviation?"
        try check(pane.input.string == explicit && notice() == WorksheetEconomy.draftNotice && mock.requests.count == first,
                  "Prepare draft for Copilot stages the question without sending it")
        let asked = mock.chats.count
        try await submit(explicit)
        try check(mock.chats.count == asked + 1 && mock.latestJSON["currentQuestion"] as? String == explicit
                  && !mock.latest.contains("Summarise my selection") && !mock.latest.contains("Column A —")
                  && !mock.latest.contains("What is a confidence interval?") && !mock.latest.contains("StatsDirect · on this computer"),
                  "the explicit request goes to Copilot without any local question or answer")
        menu.delegate?.menuNeedsUpdate?(menu)
        try check(requests() == (counted ?? -2) + 1, "the count rises by one for the one question sent, and not for the answers given here (\(item("copilot-usage")?.title ?? "none"))")

        // The paired t test in front, with the engine's own report text.
        v.tabs.selectTabViewItem(report.item)
        let engine = try String(contentsOfFile: "Tests/paired-engine-report.html", encoding: .utf8)
        v.appendReport(ReportEntry(id:UUID().uuidString,title:"Paired Student t test",operation:"TPaired",body:engine,record:nil),to:report)
        try await wait("latest paired result") {
            let text = try? await report.web.evaluateJavaScript("document.body.innerText")
            return v.active === report && (text as? String)?.contains("Power (for 5% significance)") == true && pane.visible
        }
        let prior = mock.requests.count
        report.reportRevision += 1
        try await submit("Explain the latest result.")
        try check(pane.clarification?.card.reportID == report.id && pane.clarification?.card.reportRead?.latestRecipient == nil
                  && mock.requests.count == prior && notice() == WorksheetEconomy.staysHere,
                  "the local explanation waits for the report's own Yes and says that it stays here (notice \(notice()))")
        try await submit("Yes.")
        try check(mock.requests.count == prior && last()["localOnly"] == "true"
                  && last()["text"]?.hasPrefix(WorksheetEconomy.heading + "For the 9 complete pairs, the mean difference (first measurement minus second) was 56.111111.") == true
                  && last()["text"]?.contains("The interval excludes zero") == true && notice() == WorksheetEconomy.localNotice,
                  "the approved paired t test is explained on this computer (\(last()["text"] ?? ""))")
        v.appendReport(ReportEntry(id:UUID().uuidString,title:"Unpaired t test",operation:"TUnpaired",
            body:"<p>Mean difference = 3 QZ_OTHER_RESULT</p>",record:nil),to:report)
        try await wait("another result in front") {
            let text = try? await report.web.evaluateJavaScript("document.body.innerText")
            return (text as? String)?.contains("QZ_OTHER_RESULT") == true
        }
        try await submit("Explain the latest result.")
        if pane.clarification != nil { try await submit("Yes.") }
        try check(mock.requests.count == prior && last()["text"] == WorksheetEconomy.heading + WorksheetEconomy.otherResult,
                  "another analysis is neither explained here nor sent (\(last()["text"] ?? ""))")
        share(false)
        try await submit("Summarise my selection.")
        try check(mock.requests.count == prior && last()["text"] == WorksheetEconomy.heading + WorksheetEconomy.summaryUnavailable,
                  "with the workbook not shared there is no selection summary")
        try await submit("Explain the latest result.")
        try check(mock.requests.count == prior && pane.clarification == nil && last()["text"] == WorksheetEconomy.heading + WorksheetEconomy.needsReport,
                  "with the workbook not shared no report is read, and Copilot is offered no result-only card")
        let sent = mock.chats.count
        try await submit("How could the study design affect precision?")
        try check(mock.chats.count == sent + 1 && mock.latestJSON["currentQuestion"] as? String == "How could the study design affect precision?"
                  && !mock.latest.contains("For the 9 complete pairs") && !mock.latest.contains("56.111111") && !mock.latest.contains("QZ_OTHER_RESULT") && !mock.latest.contains("Column A —")
                  && !mock.latest.contains("Explain the latest result") && !mock.latest.contains("StatsDirect · on this computer"),
                  "a later question carries no local question, answer or result (chats \(mock.chats.count - sent), question \(mock.latestJSON["currentQuestion"] as? String ?? "none"), notice \(notice()))")
        share(true)
    }
}

/// Claude and Google Gemini answer on this computer what Microsoft Copilot does (Windows 5.4.13, LocalAnswerChecks.cs):
/// what a common term means and what the selected numbers come to. Nothing is sent for such a question, and the user can
/// still send it to the provider. The explanation of a paired t test and the count of requests stay Copilot's.
extension CopilotChecks {
    private static func found(_ view: NSView, _ id: String) -> NSView? {
        if view.identifier?.rawValue == id { return view }
        for child in view.subviews { if let inside = found(child, id) { return inside } }
        return nil
    }
    private static func moreMenu(_ pane: WorksheetAIPane) throws -> NSMenu {
        guard let more = found(pane.view, "worksheet-ai-more") as? NSPopUpButton, let menu = more.menu else {
            throw ChatGPTTutor.Failure(message: "the More menu is present")
        }
        return menu
    }
    private static func paneNotice(_ pane: WorksheetAIPane) -> String { StreamingChecks.label(pane.view, "worksheet-ai-notice") }
    private static func paneAsk(_ pane: WorksheetAIPane, _ question: String) async throws {
        pane.input.string = question
        pane.send()
        try await wait(question) { !pane.isBusy }
    }
    static func setWorkbookSharing(_ pane: WorksheetAIPane, _ yes: Bool) {
        if pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
        if (pane.share.state == .on) != yes { pane.share.performClick(nil) }
        if yes && pane.confirm.state == .off { pane.confirm.performClick(nil) }
    }

    /// The caller has the provider connected, the worksheet pane open on a workbook that is shared and confirmed, and one
    /// block of numbers selected. `summary` is a part of the summary that only the selected numbers give.
    static func providerLocalAnswers(pane: WorksheetAIPane, provider: AIProvider, summary: String,
                                     requests: () -> Int, lastRequest: () -> String) async throws {
        let name: String = provider == .claude ? "Claude" : "Gemini"
        let cost: String = provider == .claude ? "This request is charged to your Claude API key."
                                               : "This request counts towards Google's usage limits."
        func last() -> [String:String] { pane.conversationMessages.last ?? [:] }
        let menu = try moreMenu(pane)
        func item(_ id: String) -> NSMenuItem? { menu.items.first { $0.identifier?.rawValue == id } }
        func quick(_ title: String) -> NSMenuItem? { item("copilot-quick")?.submenu?.items.first { $0.title == title } }
        let start = requests()
        pane.input.string = ""
        menu.delegate?.menuNeedsUpdate?(menu)
        let offered: Bool = item("copilot-quick")?.isHidden == false && item("copilot-quick")?.isEnabled == true
        let draftShown: Bool = item("copilot-draft")?.isHidden == false && item("copilot-draft")?.isEnabled == false
        let named: Bool = item("copilot-draft")?.title == "Prepare draft for " + name
        let copilotsOwn: Bool = item("copilot-usage")?.isHidden == true && quick("Explain the latest paired t test")?.isHidden == true
        let terms: Bool = quick("Summarise the selection")?.isHidden == false && quick("P value")?.isHidden == false
        try check(offered && draftShown && named && copilotsOwn && terms,
                  "the More menu offers " + name + " the quick answers and a draft for " + name
                  + ", without Copilot's count of requests or its paired t test explanation")

        guard let term = quick("Standard deviation"), let choose = term.action else {
            throw ChatGPTTutor.Failure(message: "Quick answers lists Standard deviation for " + name)
        }
        NSApp.sendAction(choose, to: term.target, from: term)
        let drafted: Bool = pane.input.string == "What is a standard deviation?" && paneNotice(pane) == WorksheetEconomy.quickNotice
        try check(drafted && requests() == start, "choosing a quick answer with " + name + " prepares a draft without sending")
        let edited: String = pane.input.string + " How should I handle clustering?"
        pane.input.string = edited
        let rows = pane.conversationMessages.count
        pane.send()
        let held: Bool = pane.input.string == edited && pane.conversationMessages.count == rows
        try check(held && requests() == start && paneNotice(pane) == WorksheetEconomy.changedNotice,
                  "an edited quick draft does not silently become a request to " + name)

        try await paneAsk(pane, "What is a standard deviation?")
        let meaning = last()
        let meaningText: String = meaning["text"] ?? ""
        let defined: Bool = meaning["localOnly"] == "true" && meaningText.hasPrefix(WorksheetEconomy.heading)
            && meaningText.contains("spread of individual observations")
        let saidSo: Bool = paneNotice(pane) == "Answered on this computer. Nothing was sent to " + name + "."
        let questionRow = pane.conversationMessages.dropLast().last ?? [:]
        let labelled: Bool = questionRow["text"] == "What is a standard deviation?" && questionRow["localOnly"] == "true"
            && questionRow["context"] == "On this computer · Nothing sent to " + name
        try check(defined && saidSo && labelled && requests() == start && pane.input.string.isEmpty,
                  "a definition is answered on this computer, sends nothing to " + name + " and says so")

        try await paneAsk(pane, "Summarise my selection.")
        let summed = last()
        let sum: String = summed["text"] ?? ""
        let local: Bool = summed["localOnly"] == "true" && summed["reads"] == nil && sum.hasPrefix(WorksheetEconomy.heading)
        try check(local && sum.contains(summary) && requests() == start && saidSo,
                  "the selected numbers are summarised on this computer with " + name + ", and nothing is sent (" + sum + ")")

        // The same question goes to the provider when the user asks for that.
        pane.input.string = "What is a median?"
        menu.delegate?.menuNeedsUpdate?(menu)
        guard let draft = item("copilot-draft"), let prepare = draft.action else {
            throw ChatGPTTutor.Failure(message: "the draft item for " + name + " is present")
        }
        try check(draft.isEnabled && item("copilot-quick")?.isEnabled == false, "a typed question can be prepared as a draft for " + name)
        NSApp.sendAction(prepare, to: draft.target, from: draft)
        let staged: String = "Ask " + name + ": What is a median?"
        let costSaid: Bool = paneNotice(pane) == "Review sharing before pressing Send. " + cost
        let helpSaid: Bool = draft.toolTip?.hasPrefix("Review the draft and sharing choices before sending. A " + name + " request ") == true
        try check(pane.input.string == staged && requests() == start && costSaid && helpSaid,
                  "the draft for " + name + " names the provider and says what a request costs")
        menu.delegate?.menuNeedsUpdate?(menu)
        try check(item("copilot-draft")?.isEnabled == false, "a draft for " + name + " is not prepared twice")
        pane.send()
        try await wait("the prepared draft is sent to " + name) { !pane.isBusy && requests() == start + 1 }
        let sent: String = lastRequest()
        let reply = last()
        // Nothing of the exchanges that stayed here: neither question, neither answer, nor their heading.
        let stayed: [String] = ["What is a standard deviation?", "spread of individual observations", "Summarise my selection",
                                summary, "on this computer**", "clustering"]
        let travelled: [String] = stayed.filter { sent.range(of: $0, options: .caseInsensitive) != nil }
        let answered: Bool = reply["role"] == "assistant" && reply["localOnly"] != "true"
        try check(sent.contains("What is a median?") && answered && travelled.isEmpty,
                  "the question sent to " + name + " carries none of the exchanges that stayed on this computer ("
                  + travelled.joined(separator: ", ") + ")")
    }

    /// With the workbook not shared no summary is made, and nothing is sent. The caller has ended the sharing.
    static func providerSummaryNeedsSharing(pane: WorksheetAIPane, provider: AIProvider, requests: () -> Int) async throws {
        let name: String = provider == .claude ? "Claude" : "Gemini"
        let start = requests()
        try await paneAsk(pane, "Summarise my selection.")
        let row = pane.conversationMessages.last ?? [:]
        let refused: Bool = row["text"] == WorksheetEconomy.heading + WorksheetEconomy.summaryUnavailable && row["localOnly"] == "true"
        try check(refused && requests() == start,
                  "with the workbook not shared no summary is made, and nothing is sent to " + name)
    }

    /// With Claude the typed request for help in choosing a method opens the method guide, as with Copilot. A new
    /// conversation offers the guide; the conversation is new again afterwards.
    static func claudeTypedGuide(pane: WorksheetAIPane, requests: () -> Int) async throws {
        let menu = try moreMenu(pane)
        guard let fresh = menu.items.first(where: { $0.title == "New conversation" }), let begin = fresh.action else {
            throw ChatGPTTutor.Failure(message: "New conversation is in the More menu")
        }
        NSApp.sendAction(begin, to: fresh.target, from: fresh)
        let start = requests()
        pane.input.string = "Help me choose a statistical method."
        pane.send()
        try await wait("the method guide with Claude") { !pane.isBusy && pane.clarification?.card.dimension == "goal" }
        let answers: Int = pane.clarification?.card.options.count ?? 0
        try check(requests() == start && answers > 1 && pane.input.string.isEmpty,
                  "the typed request for a method opens the method guide with Claude and sends nothing")
        NSApp.sendAction(begin, to: fresh.target, from: fresh)
    }
}
