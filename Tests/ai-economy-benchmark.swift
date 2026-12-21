import Foundation

// The same synthetic worksheet, questions and small simulated answers on the base and candidate.
// Report traffic at the boundary of Work IQ. These are measurements of input, never a bill.
extension CopilotChecks {
    static func measureWorksheetTraffic(_ pane: WorksheetAIPane, _ fixture: FixtureHTTP) async throws {
        let questions = [
            "What is a mean?", "What is a standard deviation?", "What is the median?",
            "Summarise my selection.", "What is a confidence interval?",
            "What is the mean of the selected values?", "What is a p-value?",
            "What does power mean?", "What is the standard deviation of this selection?",
            "Ask Copilot: How could the sampling design influence these estimates?",
            "How would you present that to colleagues in two sentences?",
            "Could a small sample make that recommendation unreliable?"
        ]
        fixture.answer = { "In this made-up example the sample is small. Check whether it represents the population." }
        let initial = fixture.requests.count
        for (i,question) in questions.enumerated() {
            let previous = pane.conversationMessages.count, sent = fixture.requests.count
            pane.input.string = question
            pane.send()
            try await wait("completed answer \(i)") {
                !pane.isBusy && pane.conversationMessages.count >= previous + 2 && pane.conversationMessages.last?["role"] == "assistant"
            }
            let requests = fixture.requests.dropFirst(sent).filter { $0.url?.host == "workiq.svc.cloud.microsoft" }
            let chat = requests.filter { $0.url?.lastPathComponent == "chatOverStream" }
            let bytes = requests.reduce(0) { $0 + ($1.httpBody?.count ?? 0) }
            let last = pane.conversationMessages.last ?? [:]
            try check(chat.count <= 1 && last["incomplete"] != "true" && !(last["text"] ?? "").isEmpty,
                      "one complete reply per question in this synthetic conversation")
            if !chat.isEmpty {
                try check(!fixture.latest.contains("unselected_QZ") && !fixture.latest.contains("QZVISIBLE_RESULT"),
                          "out-of-range sentinel absent at dispatch")
            }
            print("MEASURE turn=\(i+1) chats=\(chat.count) requests=\(requests.count) bytes=\(bytes)")
        }
        let work = fixture.requests.dropFirst(initial).filter { $0.url?.host == "workiq.svc.cloud.microsoft" }
        let total = work.reduce(0) { $0 + ($1.httpBody?.count ?? 0) }
        let conversations = work.filter { $0.url?.lastPathComponent == "conversations" }.count
        let dispatched = work.count - conversations
        print("MEASURE total questions=\(questions.count) chats=\(dispatched) conversations=\(conversations) requests=\(work.count) bytes=\(total)")
        // Windows' rules (5.4.12): the five meanings and the two selection summaries are answered on this computer. The other
        // five go to Copilot, each with the selected cells, so each opens its own conversation (a Work IQ conversation
        // continues only while nothing is shared).
        try check(dispatched == 5 && conversations == 5 && work.count == 10,
                  "seven of the twelve questions send nothing, and each of the other five opens one conversation (chats \(dispatched), conversations \(conversations))")
        try check(total < 604_855, "less HTTP input than the same 12 questions on Mac 8fdeb4ee (\(total) bytes against 604,855)")
    }
}
