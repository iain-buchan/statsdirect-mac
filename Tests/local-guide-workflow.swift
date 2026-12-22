import Cocoa
import WebKit

extension CopilotChecks {
    /// Drive the actual worksheet, WebKit cards, paired form, native engine
    /// and permission card. An earlier test in this session may have used the
    /// fixture, but this whole journey must make zero Work IQ requests.
    static func localPairedWorkflow(_ v: Viewer, pane: WorksheetAIPane, book: Document, mock: FixtureHTTP) async throws {
        let priorDefaults = UserDefaults.standard.object(forKey:"analysisDefaults")
        defer { UserDefaults.standard.set(priorDefaults,forKey:"analysisDefaults") }
        UserDefaults.standard.set(["use-default-ci":true, "default-ci":"95", "selectGroupsByIdentifier":false],forKey:"analysisDefaults")
        let start = mock.requests.count, chats = mock.chats.count
        guard let web = pane.transcript.web else { throw CopilotFailure.changed }
        func transcript() async -> String {
            (try? await web.evaluateJavaScript("document.body.innerText")) as? String ?? ""
        }
        func press(_ id: String) async throws {
            try await wait("available inline button " + id) {
                guard !pane.isBusy else { return false }
                return (try? await web.evaluateJavaScript(
                    "!!document.querySelector('#messages section[data-worksheet-action] button#\(id):enabled')"
                )) as? Bool == true
            }
            _ = try await web.evaluateJavaScript("document.getElementById('\(id)').click(); true")
        }
        try check(book.isDistributedExample && pane.workbookID == book.id &&
                  pane.share.state == .on && pane.confirm.state == .on,
                  "the public Example enters the paired guide with its normal sharing")
        _ = try await book.web.callAsyncJavaScript("""
            statsDirectGrid.selectCells({x:0,y:1,width:2,height:9}); return true
            """, arguments:[:], in:nil, contentWorld:.page)
        try await wait("A2:B10 active for the paired guide") {
            v.active === book && book.aiWorksheet?.label == "A2:B10"
        }
        try await press("worksheet-ai-help-choose")
        try await wait("investigation choices for the selection") {
            pane.clarification?.card.dimension == "goal" && pane.guidanceFingerprint != nil
        }
        try await press("worksheet-ai-choice-within")
        try await wait("measurement scale for the repeated measurements") {
            pane.clarification?.card.dimension == "scale" && pane.guidanceFingerprint != nil
        }
        try await press("worksheet-ai-choice-interval")
        try await wait("paired check with all nine selected pairs") {
            guard pane.distribution?.card.kind.rawValue == "paired-interval" else { return false }
            return await transcript().contains("Local check found 9 complete pairs.")
        }
        try await press("worksheet-ai-card-normal")
        try await wait("the proposed paired Student t test") {
            pane.offer?.methodTitle == "Paired Student t test"
        }
        try check(mock.requests.count == start, "all local guide decisions use zero requests")
        try await press("worksheet-ai-continue")
        let run = ".paired-inputs button[type=submit]:enabled"
        try await wait("the native paired form with Run enabled") {
            guard let operation = v.active, operation.operationName == "TPaired", operation.operationSourceID == book.id,
                  !operation.web.isLoading, pane.offer == nil else { return false }
            return (try? await operation.web.evaluateJavaScript("!!document.querySelector('\(run)')")) as? Bool == true
        }
        guard let operation = v.active, operation.operationName == "TPaired" else { throw CopilotFailure.changed }
        _ = try await operation.web.evaluateJavaScript("document.querySelector('\(run)').click(); true")
        try await wait("native result attached and permission offered") {
            guard let report = v.active, report.reportEntries?.last?.operation == "TPaired",
                  pane.clarification?.card.reportID == report.id, pane.workbookID == book.id else { return false }
            let text = try? await report.web.evaluateJavaScript("document.body.innerText") as? String
            return text?.contains("56.111111") == true
        }
        try check(mock.requests.count == start && pane.clarification?.card.reportRead?.questionID == nil,
                  "Run produces the nine-pair mean and asks for interpretation consent without dispatch")
        try await press("worksheet-ai-choice-yes")
        try await wait("interpretation after Yes") {
            guard !pane.isBusy, pane.clarification == nil, pane.conversationMessages.last?["role"] == "assistant" else { return false }
            return true
        }
        let reply = pane.conversationMessages.last ?? [:], answer = reply["text"] ?? ""
        print("Paired Example local reply: " + answer)
        try check(reply["localOnly"] == "true" && reply["local"] == "true" && answer.hasPrefix(WorksheetEconomy.heading + "For the 9 complete pairs, the mean difference (first measurement minus second) was 56.111111.") &&
                  answer.contains("The 95% confidence interval for the mean difference was 29.842662 to 82.37956 (two-sided P = 0.0012). The interval excludes zero") &&
                  StreamingChecks.label(pane.view, "worksheet-ai-notice") == WorksheetEconomy.localNotice,
                  "the offer's Yes explains the real paired result on this computer, in Windows' words")
        try check(mock.requests.count == start && mock.chats.count == chats,
                  "zero Work IQ requests for Guide → paired t → Continue → Run → Yes → interpretation")
    }
}
