import Cocoa

extension CopilotChecks {
    /// Begin on the Ages A2:A4 fixture, before any sharing or questions in this workbook.
    /// Keep measuring the released binary even when one expectation fails.
    static func auditUnshared(_ pane: WorksheetAIPane, mock: FixtureHTTP) async throws {
        let oldEvents = mock.events, oldAnswer = mock.nextAnswer
        defer { mock.events = oldEvents; mock.nextAnswer = oldAnswer }
        mock.events = nil
        var results = [(Bool,String)]()
        func expect(_ pass: Bool, _ item: String) { results.append((pass,item)) }
        func history() -> [[String:String]] { mock.latestJSON["earlierMessages"] as? [[String:String]] ?? [] }
        func counts() -> (requests:Int, sessions:Int, chats:Int, bytes:Int) {
            let requests = mock.requests.filter { $0.url?.host == "workiq.svc.cloud.microsoft" }
            return (requests.count,mock.opened,mock.chats.count,requests.reduce(0) { $0 + ($1.httpBody?.count ?? 0) })
        }
        func metric(_ label:String, _ since:(requests:Int,sessions:Int,chats:Int,bytes:Int), extra:String = "") {
            let now = counts()
            print("COPILOT_AUDIT WorksheetPane \(label) chats=\(now.chats-since.chats) conversations=\(now.sessions-since.sessions) requests=\(now.requests-since.requests) bytes=\(now.bytes-since.bytes) \(extra)")
        }
        func submit(_ question:String, answer:String = "Synthetic reply.", retry:Bool = false) async throws {
            if !retry { pane.input.string = question }
            mock.nextAnswer = answer
            pane.send()
            try await wait("worksheet reply \(question)") { !pane.isBusy && mock.active == 0 }
            mock.nextAnswer = nil
        }
        func matches(_ question:String, shared:Bool) -> Bool {
            guard mock.latestJSON["currentQuestion"] as? String == question,
                  mock.latest.components(separatedBy:question).count == 2,
                  !mock.latest.contains("unselected_QZ") else { return false }
            if !shared { return mock.snapshots.isEmpty && !mock.latest.contains("QZAGE") }
            let snapshot = mock.snapshots.first, columns = snapshot?["columns"] as? [[String:Any]]
            return mock.snapshots.count == 1 && snapshot?["firstRow"] as? Int == 2 && snapshot?["lastRow"] as? Int == 4
                && columns?.count == 1 && columns?.first?["values"] as? [String] == ["26","53","68"]
        }
        try await wait("fresh unshared worksheet ready") {
            pane.visible && !pane.isBusy && pane.sendButton.isEnabled && pane.share.state == .off && pane.conversationMessages.isEmpty
        }
        let start = counts()
        var transcript = [[String:String]](), starts = [Int](), rows = [Int](), restarted = [[String:String]]()
        var clean = true
        for n in 1...23 {
            // Not "question 21": those words ask about an earlier turn (Windows' HistoryRequest), and such a question has
            // the whole approved window in a conversation of its own.
            let question = "Ordinary point \(n).", answer = "Reply number \(n)."
            try await submit(question,answer:answer)
            clean = clean && matches(question,shared:false) && pane.conversationMessages.last?["text"] == answer
            starts.append(mock.opened-start.sessions)
            rows.append(history().count+1)
            if n == 21 { restarted = history() }
            transcript += [["role":"user","text":question],["role":"assistant","text":answer]]
        }
        metric("history",start,extra:"rows21to23=\(rows.suffix(3))")
        expect(clean && mock.chats.count == start.chats+23 && starts == Array(repeating:1,count:20)+[2,2,2],
               "23 unshared worksheet questions use two conversations without worksheet data")
        expect(rows == Array(repeating:1,count:20)+[21,1,1] && restarted == Array(transcript[20..<40]),
               "turn 21 restores exactly the ten latest pairs, then two question-only payloads continue that session")
        let referenceTurn = counts()
        try await submit("Please return to my earlier question about sampling.")
        metric("explicit reference",referenceTurn,extra:"historyRows=\(history().count)")
        // The whole approved window as every provider has it, in a conversation of its own (Windows HistoryRequest).
        expect(mock.opened == referenceTurn.sessions+1 && history() == Array(transcript.suffix(39)),
               "a question about the earlier conversation has the whole approved window in a new conversation")

        for (question,phrase) in [("What is the arithmetic mean?","divide by their number"),
                                  ("What is the standard error of the mean?","square root of the sample size")] {
            let origin = counts(), sent = mock.requests.count
            try await submit(question)
            metric(question,origin)
            let last = pane.conversationMessages.last
            expect(mock.requests.count == sent && last?["localOnly"] == "true" && last?["text"]?.contains(phrase) == true,
                   "\(question) is answered locally without sending anything")
        }
        var compact = [Int](), guided = [Int]()
        for (question,method) in [("What is model fit?",false),("How likely is a run of heads?",false),
                                  ("Fit a model to these observations.",true),("Run a paired t test.",true)] {
            let origin = counts()
            try await submit(question)
            let bytes = counts().bytes-origin.bytes
            if method { guided.append(bytes) } else { compact.append(bytes) }
            metric(question,origin)
            let included = carriesMethodList(mock.latestJSON["reference"] as? String)
            // The first request for a method in a conversation has the guide for choosing and the whole menu list. The next
            // has one sentence in their place, because the conversation already holds both. An ordinary question has neither
            // the material nor the sentence.
            let first = guided.count == 1
            let stands = mock.latest.contains(CopilotTurn.unchangedListEarlier), named = mock.latest.contains("Use the unchanged StatsDirect menu list")
            let list = method ? (first ? included && !named : !included && stands) : !included && !named
            let guide: Bool = mock.latest.contains("Packaged Method Selection guide"), wantsGuide: Bool = method && first
            let once: Bool = mock.chats.count == origin.chats+1 && matches(question,shared:false)
            let definitions: Bool = mock.latest.contains("What is the arithmetic mean?")
                || mock.latest.contains("What is the standard error of the mean?")
            var detail: String = "appropriate method guide and no local definitions for " + question
            detail += " [list \(included), sentence \(stands), any sentence \(named), guide \(guide), once \(once)]"
            expect(once && list && guide == wantsGuide && !definitions, detail)
        }
        expect(compact.max()! < guided.min()! && guided[1] < guided[0],
               "model fit and run of heads use smaller payloads than a request for a method, and the second such request is smaller than the first")

        func openSharing() async throws {
            pane.view.layoutSubtreeIfNeeded()
            if pane.share.window == nil || pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
            try await wait("worksheet sharing checkbox ready") {
                pane.view.layoutSubtreeIfNeeded()
                return pane.share.window != nil && !pane.share.isHiddenOrHasHiddenAncestor && pane.share.isEnabled
            }
        }
        for shared in [false,true] {
            let scope = shared ? "SHARED" : "PRIVATE"
            if shared {
                try await openSharing()
                pane.share.performClick(nil)
                try await wait("sharing awaits explicit confirmation") {
                    pane.view.layoutSubtreeIfNeeded()
                    return pane.share.state == .on && pane.confirm.window != nil && !pane.confirm.isHiddenOrHasHiddenAncestor
                        && pane.confirm.isEnabled && pane.confirm.state == .off && !pane.sendButton.isEnabled
                }
                let sent = mock.requests.count
                try await submit("QZ_UNAPPROVED_WORKBOOK")
                expect(mock.requests.count == sent, "Share without confirmation sends nothing")
                pane.confirm.performClick(nil)
                try await wait("confirmed worksheet sharing") { pane.confirm.state == .on && pane.sendButton.isEnabled }
            }
            let complete = "QZ_COMPLETE_\(scope)", answer = "QZ_FINISHED_\(scope)"
            try await submit(complete,answer:answer)
            expect(matches(complete,shared:shared) && !mock.latest.contains("QZ_UNAPPROVED_WORKBOOK"),
                   "worksheet \(scope) includes only the permitted current data")
            let broken = "QZ_INTERRUPTED_\(scope)", quote = "QZ_RETRY_REPLY_\(scope)"
            let origin = counts()
            mock.events = { _,_ in [] }
            try await submit(broken)
            mock.events = nil
            let recent = pane.conversationMessages
            let receipt = recent.last { $0["text"] == broken }
            let read = recent.last?["reads"]?.contains("A2:A4") == true
            metric("empty \(scope)",origin)
            let opensFirst: Int = origin.sessions + (shared ? 1 : 0)
            let sentOnce: Bool = mock.chats.count == origin.chats+1 && mock.opened == opensFirst && matches(broken,shared:shared)
            let kept: Bool = pane.input.string == broken && receipt?["role"] == "user" && receipt?["pendingDelivery"] == nil
            expect(sentOnce && kept && read == shared,
                   "empty \(scope) stream keeps the local receipt and returns the question without another request")
            let beforeRetry = counts()
            try await submit(broken,answer:quote,retry:true)
            metric("retry \(scope)",beforeRetry,extra:"historyRows=\(history().count)")
            let carried = history()
            let most: Int = shared ? 39 : 20
            let again: Bool = mock.chats.count == origin.chats+2 && mock.opened == beforeRetry.sessions+1 && matches(broken,shared:shared)
            let bounded: Bool = carried.count <= most && (shared || carried.count.isMultiple(of:2))
            let repeated: Bool = carried.contains(where: { $0["text"] == broken || $0["text"] == WorksheetAIPane.noReply })
            expect(again && carried.last?["text"] == answer && bounded && !repeated,
                   "explicit \(scope) retry uses a new conversation with the interrupted question exactly once")
            let follow = "QZ_FOLLOW_\(scope)"
            try await submit(follow,answer:"QZ_SECOND_REPLY_\(scope)")
            expect(matches(follow,shared:shared) && mock.opened == beforeRetry.sessions+(shared ? 2 : 1) &&
                   (shared ? history().last?["text"] == quote : history().isEmpty),
                   "only a successfully retried unshared conversation can continue (\(scope))")
        }
        try await openSharing()
        pane.share.performClick(nil)
        try await wait("question-only after withdrawing the shared workbook") { pane.share.state == .off && pane.sendButton.isEnabled }
        let withdrawn = counts()
        for n in 1...2 {
            let question = "QZ_PUBLIC_ONLY_\(n)"
            try await submit(question)
            expect(mock.opened == withdrawn.sessions+n && matches(question,shared:false) && history().isEmpty &&
                   !mock.latest.contains("_SHARED") && !mock.latest.contains("A2:A4"),
                   "withdrawal enforces Mac question-only mode with no shared data, history or conversation \(n)")
        }
        metric("withdrawn",withdrawn)
        // A new conversation is sent the menu list whole again: the sentence that stands for it belongs to the
        // conversation that holds the list.
        let fresh = counts()
        try await submit("Fit a model to these observations.")
        metric("method request in a new conversation",fresh)
        expect(mock.opened == fresh.sessions+1 && carriesMethodList(mock.latestJSON["reference"] as? String) &&
               !mock.latest.contains("Use the unchanged StatsDirect menu list") && history().isEmpty,
               "a new conversation is sent the menu list whole again")
        for (ok,what) in results where !ok { print("COPILOT_AUDIT mismatch \(what)") }
        for (ok,what) in results { try check(ok,what) }
    }
}
