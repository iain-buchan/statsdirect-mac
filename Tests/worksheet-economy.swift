import Cocoa
import WebKit

extension CopilotChecks {
    static func worksheetEconomyRules() throws {
        for q in ["What is a p-value?", "What does power mean?", "What is statistical power?", "What is a mean?",
                  "What is the median?", "What is a standard deviation?", "What is a confidence interval?"] {
            guard case .definition(let text) = WorksheetEconomy.intent(q), !text.isEmpty else {
                try check(false,"missing local answer for " + q); return
            }
            try check(WorksheetEconomy.intent("Ask Copilot: " + q) == .other,"explicit request bypasses the local definition for " + q)
        }
        for q in ["Summarise my selection", "Describe the selected pairs", "What is the mean of the selected values?",
                  "What is the standard deviation of this selection?"] {
            try check(WorksheetEconomy.intent(q) == .summary, "full local selection intent for " + q)
        }
        for q in ["How does power depend on the prevalence?", "What does a difference of 2 mean?", "What is the mean age?",
                  "Summarise my selection excluding zero", "Describe the rows from yesterday", "Interpret these results in R",
                  "Explain this report to my patient", "Use the median to summarise my selection", "Explain why this p-value changed",
                  "Ask Copilot: Summarise my selection", "What does this mean for the patient?"] {
            try check(WorksheetEconomy.intent(q) == .other,"no canned answer for " + q)
        }
        func summary(_ v: [Any], text: Bool = false, end: Int? = nil, overrides: [String:Any] = [:]) -> String {
            var data: [String:Any] = ["complete":true,"hasStaleFormulas":false,"hasErrors":false,"firstRow":2,"lastRow":v.count+1,
                                    "columns":[["index":26, "values":v]]]
            data.merge(overrides) { _, new in new }
            return WorksheetEconomy.summary(data,includesText:text,selectionLastRow:end)
        }
        let age = summary(["26","53",NSNull(),"68"])
        try check(age.contains("AA2:AA5") && age.contains("n = 3, mean = 49, median = 53, range 26 to 68") &&
                  age.contains("sample SD = 21.283") && age.contains("Missing 1"),"selection only, missing row kept, sample SD")
        let trimmed = summary(["26",NSNull(),"53"], end:6, overrides:["blankRowsOmitted":"Rows 5 to 6 are blank in every requested column and were left out."])
        try check(trimmed.contains("AA2:AA6") && trimmed.contains("n = 2, mean = 39.5") && trimmed.contains("Missing 3"),
                  "interior and trailing selected blanks retained in count without becoming zeros")
        try check(summary(["26"],end:6).hasPrefix("Select one") && summary(["26"],end:1).hasPrefix("Select one") &&
                  summary(["26"],end:4002,overrides:["blankRowsOmitted":"…"]).hasPrefix("Select one"),
                  "unexpected shortened and over-limit ranges are refused")
        try check(summary(["-1","1"]).contains("median = 0") && summary(["1","1"]).contains("sample SD = 0") &&
                  summary(["0","0"]).contains("mean = 0"),"even median and constant or zero selections")
        try check(summary(["7"]).contains("n = 1, mean = 7") && !summary(["7"]).contains("SD") &&
                  summary([NSNull()]).contains("No numeric observations"),"singleton and empty selections")
        try check(summary(["1e200","-1e200","3"]).contains("mean = 1,") && !summary(["1e200","-1e200"]).contains("inf"),
                  "large finite values, cancellation and sample variance scaling")
        try check(summary(["1000000000000","1000000000001"]).contains("sample SD = 0.70710678") &&
                  summary(["10000000000000000","10000000000000002"]).contains("sample SD = 1.4142136"),
                  "a large common offset does not erase small differences")
        try check(summary(["1e308","-1e308","3e-20"]).contains("mean = 1E-20") &&
                  summary(["1e308","1e308"]).contains("median = 1E+308"),
                  "extreme finite data keep a small term after cancellation and a finite median")
        for value in [summary(["NaN"]),summary(["Inf"]),summary(["twelve"]),summary(["01"],text:true),
                      summary(["4"],overrides:["complete":false]),summary(["4"],overrides:["hasStaleFormulas":true]),
                      summary(["4"],overrides:["hasErrors":true]),summary(["4"],overrides:["lastRow":6]),
                      summary([true]),summary(Array(repeating:"0",count:4001))] {
            try check(value.hasPrefix("Select one"),"ambiguous, incomplete or unsafe selection has no numerical answer")
        }
        let mean = "Mean of differences = 56.111111 (n = 9)"
        let ci = "95% CI = 29.842662 to 82.37956"
        func interpret(_ text: String, op: String = "TPaired", cut: Bool = false) -> String? {
            WorksheetEconomy.pairedInterpretation(["text":text,"operation":op,"truncated":cut])
        }
        let good = mean + "\n" + ci
        let positive = interpret(good + "\n99% Limits of agreement = -31 to 144")
        try check(positive?.contains("95% confidence interval") == true && positive?.contains("above zero") == true &&
                  positive?.contains("9 paired differences") == true, "confidence interval kept distinct from agreement limits")
        try check(interpret("Mean of differences = −1,2 (n = 10)\n99% CI = −2,05 to −0,35")?.contains("below zero") == true &&
                  interpret("Mean of differences = 0 (n = 8)\n90% CI = -1 to 1")?.contains("includes zero") == true,
                  "decimal commas and negative and inconclusive intervals")
        for value in [interpret(good,op:"Other"),interpret(good,cut:true),interpret(mean),interpret(good + "\n" + ci),
                      interpret(good + "\n" + mean),interpret(mean+"\n95% CI = 10 to 20"),interpret(mean+"\n100% CI = 1 to 90"),
                      interpret(mean+"\n95% Limits of agreement = -10 to 120")] {
            try check(value == nil, "only one complete, unambiguous paired result qualifies")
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
        let first = mock.requests.count
        try await submit("What is a confidence interval?")
        try check(mock.requests.count == first && pane.clarification == nil && pane.conversationMessages.last?["localOnly"] == "true",
                  "a definition in front of a report needs no report access or provider request")
        v.tabs.selectTabViewItem(book.item)
        try await wait("Example for local summary") { v.active === book && pane.workbookID == book.id && pane.share.state == .on }
        for n in [5,9] {
            _ = try await book.web.callAsyncJavaScript("statsDirectGrid.selectCells({x:0,y:1,width:2,height:\(n)}); return true",arguments:[:],in:nil,contentWorld:.page)
            try await wait("Example selection") { book.aiWorksheet?.label == "A2:B\(n+1)" }
            try await submit("Summarise my selection")
            let answer = pane.conversationMessages.last
            let body = answer?["text"] ?? ""
            try check(answer?["localOnly"] == "true" && answer?["reads"] == nil && body.contains("A2:A\(n+1)") &&
                      body.contains("B2:B\(n+1)") && body.components(separatedBy:"n = \(n),").count == 3 &&
                      mock.requests.count == first, "local Example summary has only \(n) rows, no provider call or delivery receipt")
        }
        _ = try await book.web.callAsyncJavaScript("statsDirectGrid.selectCells({x:0,y:1,width:2,height:11}); return true",arguments:[:],in:nil,contentWorld:.page)
        try await wait("Example trailing blanks") { book.aiWorksheet?.label == "A2:B12" }
        try await submit("Describe the selected values")
        let trimmed = pane.conversationMessages.last?["text"] ?? ""
        try check(trimmed.contains("A2:A12") && trimmed.contains("B2:B12") && trimmed.components(separatedBy:"Missing 2").count == 3 &&
                  trimmed.components(separatedBy:"n = 9,").count == 3 && mock.requests.count == first,
                  "the two trailing blank rows of A2:B12 are missing in both local summaries")
        _ = try await book.web.callAsyncJavaScript("statsDirectGrid.selectColumns([[0,2]]); return true",arguments:[:],in:nil,contentWorld:.page)
        try await wait("Example whole columns") { book.aiWorksheet?.label == "A:B" }
        try await submit("Summarise my selection")
        let whole = pane.conversationMessages.last?["text"] ?? ""
        try check(whole.contains("A2:A10") && whole.contains("B2:B10") && whole.components(separatedBy:"Missing 0").count == 3 &&
                  whole.components(separatedBy:"n = 9,").count == 3 && mock.requests.count == first,
                  "whole columns stop at the end of the selected columns, not the last row of another variable")
        _ = try await book.web.callAsyncJavaScript("statsDirectGrid.selectCells({x:0,y:1,width:1,height:1}); return true",arguments:[:],in:nil,contentWorld:.page)
        try await wait("cursor after summary") { book.aiWorksheet?.singleCell == true }
        try await submit("What is a standard deviation?")
        try await wait("Ask Copilot available after local answer") {
            (try? await pane.transcript.web.evaluateJavaScript("!!document.getElementById('worksheet-ai-method-ask-copilot')")) as? Bool == true
        }
        _ = try await pane.transcript.web.evaluateJavaScript("document.getElementById('worksheet-ai-method-ask-copilot').click()")
        let explicit = "Ask Copilot: What is a standard deviation?"
        try await wait("explicit question staged") { pane.input.string == explicit }
        try check(first == mock.requests.count,"explicit action stages without dispatching")
        try await submit(explicit)
        try check(mock.latestJSON["currentQuestion"] as? String == explicit && !mock.latest.contains("Summarise my selection") &&
                  !mock.latest.contains("A2:A10") && !mock.latest.contains("What is a confidence interval?"),
                  "explicit request sent without local question, answer or selected data")
        v.tabs.selectTabViewItem(report.item)
        v.appendReport(ReportEntry(id:UUID().uuidString,title:"Paired Student t test",operation:"TPaired",
            body:"<p>Mean of differences = 56.111111 (n = 9)</p><p>95% CI = 29.842662 to 82.37956</p><p>QZ_ONLY_LATEST</p>",record:nil),to:report)
        try await wait("latest paired result") {
            let text = try? await report.web.evaluateJavaScript("document.body.innerText")
            return v.active === report && (text as? String)?.contains("QZ_ONLY_LATEST") == true && pane.visible
        }
        let prior = mock.requests.count
        try await submit("Interpret these results")
        try check(pane.clarification?.card.reportID == report.id && mock.requests.count == prior,"local interpretation waits for the report permission")
        try await submit("Yes.")
        try check(mock.requests.count == prior && pane.conversationMessages.last?["text"]?.contains("above zero") == true,
                  "approved paired result is interpreted locally")
        share(false)
        try await submit("Summarise my selection")
        try check(mock.requests.count == prior && pane.conversationMessages.last?["text"]?.contains("not shared") == true,
                  "no approval means no selection summary")
        try await submit("Explain this report QZ_DECLINE")
        try check(pane.clarification?.card.reportRead?.latestRecipient != nil && mock.requests.count == prior,
                  "independent permission waits for one latest result only")
        try await submit("No.")
        try check(pane.clarification == nil && mock.requests.count == prior,"decline sends nothing")
        let once = "Ask Copilot: Explain this report QZ_SEND"
        try await submit(once)
        mock.nextAnswer = "QZ_ONETIME_REPLY"
        try await submit("Yes")
        try check(pane.share.state == .off && mock.latestJSON["currentQuestion"] as? String == once &&
                  mock.latest.contains("QZ_ONLY_LATEST") && !mock.latest.contains("QZVISIBLE_RESULT") &&
                  !mock.latest.contains("QZ_DECLINE") && !mock.latest.contains("PRIVATE_REPORT_TITLE") &&
                  !mock.latest.contains("above zero") && mock.snapshots.count == 1 &&
                  mock.snapshots.first?["total"] == nil && mock.snapshots.first?["columns"] == nil,
                  "one question carries only its approved latest result with no workbook or prior chat")
        let sent = mock.requests.count
        try await submit("Explain this report QZ_STALE")
        try check(pane.clarification?.card.reportID == report.id && sent == mock.requests.count,"one-question grant was spent")
        report.reportRevision += 1
        try await submit("Yes.")
        try check(pane.clarification == nil && mock.requests.count == sent,"report changed after permission card, no request")
        share(true)
        try await submit("How could the study design affect precision?")
        try check(mock.latestJSON["currentQuestion"] as? String == "How could the study design affect precision?" &&
                  !mock.latest.contains("QZ_STALE") && !mock.latest.contains("QZ_ONETIME_REPLY") && !mock.latest.contains("QZ_SEND") &&
                  !mock.latest.contains("QZ_ONLY_LATEST") && !mock.latest.contains("QZ_DECLINE"),
                  "subsequent sharing does not replay single-use, declined or stale questions or results")
    }
}
