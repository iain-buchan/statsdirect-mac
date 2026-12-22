import Cocoa

extension CopilotChecks {
    /// The real Script AI composer, transcript, approval gate and stream callbacks, with only
    /// Entra and Work IQ replaced. Count request bodies, not credits or the length of replies.
    static func auditScriptHistory(_ v: Viewer, mock: FixtureHTTP) async throws {
        let marker = "QZ_PRIVATE_SCRIPT_1222"
        let script = v.makeRScript(script:"print('\(marker)')",saved:true)
        let pane = v.scriptAI
        pane.open(script)
        pane.shareScript.state = .off
        pane.shareWorkbook.state = .off
        pane.sharingChanged()
        try await wait("Copilot Script AI ready") {
            pane.visible && pane.scriptID == script.id && !pane.isBusy && pane.sendButton.isEnabled
                && v.aiService.provider == .copilot && v.aiService.recipient != nil
        }
        let previousEvents = mock.events, previousAnswer = mock.nextAnswer
        defer {
            mock.events = previousEvents
            mock.nextAnswer = previousAnswer
            pane.hide()
        }
        mock.events = nil
        var results = [(Bool,String)]()
        func expect(_ pass:Bool, _ item:String) { results.append((pass,item)) }
        func metric(_ label:String, since:Int, extra:String = "") {
            let work = mock.requests.dropFirst(since).filter { $0.url?.host == "workiq.svc.cloud.microsoft" }
            let bytes = work.reduce(0) { $0 + ($1.httpBody?.count ?? 0) }
            let starts = work.filter { $0.url?.path == "/rest/conversations" }.count
            print("COPILOT_AUDIT ScriptPane \(label) chats=\(work.count-starts) conversations=\(starts) requests=\(work.count) bytes=\(bytes) \(extra)")
        }

        func history() -> [[String:String]] {
            mock.latestJSON["earlierMessages"] as? [[String:String]] ?? []
        }
        func dispatched(_ question: String, sharing: Bool) -> Bool {
            guard mock.latestJSON["currentQuestion"] as? String == question,
                  mock.latest.components(separatedBy:question).count == 2,
                  mock.latest.contains(marker) == sharing else { return false }
            if !sharing { return mock.snapshots.isEmpty }
            return mock.snapshots.count == 1 && mock.snapshots.first?["documentId"] as? String == script.id
                && mock.snapshots.first?["kind"] as? String == "script"
                && (mock.snapshots.first?["script"] as? String)?.contains(marker) == true
        }
        func submit(_ question:String, answer:String, sharing:Bool, retry:Bool = false) async throws {
            let count = mock.chats.count
            if !retry { pane.input.string = question }
            mock.nextAnswer = answer
            pane.send()
            try await wait("Script AI reply for \(question)") { !pane.isBusy && mock.active == 0 }
            if mock.chats.count != count+1 || !dispatched(question,sharing:sharing) ||
                pane.conversation?.messages.last?["text"] != answer {
                expect(false,"Script AI sent the wrong question, scope or number of requests for \(question) (\(pane.notice.stringValue))")
            }
        }
        let offset = mock.requests.count, opened = mock.opened, chats = mock.chats.count
        var conversations = [Int](), rows = [Int](), transferred = [[String:String]](), expected = [[String:String]]()
        for number in 1...23 {
            // Not "question 21": those words ask about an earlier turn (Windows' HistoryRequest).
            let question = "Ordinary script point \(number).", answer = "Script reply \(number)."
            try await submit(question,answer:answer,sharing:false)
            conversations.append(mock.opened-opened)
            rows.append(history().count+1)
            if number == 21 { transferred = history() }
            if (11...20).contains(number) {
                expected.append(["role":"user","text":question])
                expected.append(["role":"assistant","text":answer])
            }
        }
        let work = mock.requests.dropFirst(offset).filter { $0.url?.host == "workiq.svc.cloud.microsoft" }
        metric("history",since:offset,extra:"rows21to23=\(rows.suffix(3))")
        expect(mock.chats.count == chats+23 && work.count == 25 &&
                  conversations == Array(repeating:1,count:20)+[2,2,2],
                  "Script AI sends 23 questions through two conversations, with one restart on turn 21")
        expect(rows == Array(repeating:1,count:20)+[21,1,1] && transferred == expected,
                  "Script AI restart sends only the ten newest complete pairs and no unapproved script")

        for shared in [false,true] {
            let scope = shared ? "SHARED" : "PRIVATE"
            let retry = "QZ_RETRY_SCRIPT_\(scope)", quote = "QZ_QUOTED_SCRIPT_\(scope)"
            if shared {
                v.aiSharing.revoke()
                pane.shareScript.state = .on
                pane.sharingChanged()
                let before = mock.requests.count
                pane.input.string = "QZ_UNCONFIRMED_SCRIPT"
                pane.send()
                expect(!pane.isBusy && mock.requests.count == before && !pane.sendButton.isEnabled,
                          "an unchecked confirmation sends no question, history or script")
                v.aiSharing.approve()
                pane.updateConnection()
                let sessions = mock.opened
                try await submit("QZ_APPROVED_SCRIPT",answer:"QZ_SCRIPT_EVIDENCE",sharing:true)
                expect(mock.opened == sessions+1 && !mock.latest.contains("QZ_UNCONFIRMED_SCRIPT"),
                          "confirmed script alone starts a fresh conversation and excludes the blocked draft")
            }
            let before = mock.chats.count, starts = mock.opened, beforeEmpty = mock.requests.count
            mock.events = { _,_ in [] }
            pane.input.string = retry
            pane.send()
            try await wait("empty Script AI stream \(scope)") { !pane.isBusy && mock.active == 0 }
            mock.events = nil
            let receipt = pane.conversation?.messages.last
            metric("empty \(scope)",since:beforeEmpty)
            let opensFirst: Int = starts + (shared ? 1 : 0)
            let sentOnce: Bool = mock.chats.count == before+1 && mock.opened == opensFirst && dispatched(retry,sharing:shared)
            let kept: Bool = pane.input.string == retry && receipt?["text"] == retry && receipt?["role"] == "user"
                && receipt?["pendingDelivery"] == nil
            let named: Bool = receipt?["context"]?.contains(script.title) == true
            expect(sentOnce && kept && named == shared,
                      "Script AI retains the \(scope) sent question and local receipt after an empty stream, without retry")
            let sessions = mock.opened, beforeRetry = mock.requests.count
            try await submit(retry,answer:quote,sharing:shared,retry:true)
            let carried = history()
            metric("retry \(scope)",since:beforeRetry,extra:"historyRows=\(carried.count)")
            let most: Int = shared ? 39 : 20
            let latest: String = shared ? "QZ_SCRIPT_EVIDENCE" : "Script reply 23."
            let again: Bool = mock.opened == sessions+1 && mock.chats.count == before+2 && carried.last?["text"] == latest
            let bounded: Bool = carried.count <= most && (shared || carried.count.isMultiple(of:2))
            let repeated: Bool = carried.contains(where: { $0["text"] == retry })
            expect(again && bounded && !repeated,
                      "explicit \(scope) retry sends the question once in a new conversation with only finished history")
            try await submit("QZ_CONTINUE_SCRIPT_\(scope)",answer:"QZ_FOLLOWED_SCRIPT_\(scope)",sharing:shared)
            expect(mock.opened == sessions+(shared ? 2 : 1) && (shared ? history().last?["text"] == quote : history().isEmpty),
                      "only the unshared script conversation continues after a successful retry (\(scope))")
        }

        pane.shareScript.state = .off
        pane.sharingChanged()
        let clean = mock.opened, withdrawn = mock.requests.count
        for n in 1...2 {
            try await submit("QZ_WITHDRAWN_\(n)",answer:"QZ_ONLY_PUBLIC_\(n)",sharing:false)
            expect(mock.opened == clean+1 && history().isEmpty && !mock.latest.contains("SCRIPT_SHARED")
                      && !mock.latest.contains("QZ_APPROVED_SCRIPT") && !mock.latest.contains("QZ_SCRIPT_EVIDENCE"),
                      "Script AI after withdrawal sends no previous shared prompt, quotation or script, turn \(n)")
        }
        metric("withdrawn",since:withdrawn)
        for (ok,what) in results where !ok { print("COPILOT_AUDIT mismatch \(what)") }
        for (ok,what) in results { try check(ok,what) }
    }
}
