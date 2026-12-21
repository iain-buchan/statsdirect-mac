import Foundation

/// No live service, credentials or account. Exercise the real client against a
/// stateful Work IQ stand-in. Counts refer to these HTTP bodies, never billing.
extension CopilotChecks {
    static func economyChecks(_ viewer: Viewer? = nil) async throws {
        let config = CopilotRegistration.organisation, store = FixtureCredentials(), mock = FixtureHTTP()
        var allowed = true, deliveries = 0
        let client = CopilotClient(registration:config,secret:Data(repeating:7,count:32),credentials:store,http:mock) { allowed }
        store.items[config.key] = CopilotGrant(user:mock.user,refresh:"synthetic")
        try await client.refreshAccount()
        guard let recipient = client.recipient else { throw CopilotFailure.invalidAccount }
        let source = viewer?.root ?? URL(fileURLWithPath:FileManager.default.currentDirectoryPath).appendingPathComponent("Content")
        let instructions = try String(contentsOf:source.appendingPathComponent("Tutor/worksheet-instructions.txt"),encoding:.utf8)
        let guide = try String(contentsOf:source.appendingPathComponent("Help/methods/method_selection.htm"),encoding:.utf8)
        let reference = "Packaged Method Selection guide:\n" + String(LearningWorkspace.plain(guide).prefix(9_000))
            + "\n\nEnabled StatsDirect method catalogue:\nTPaired: Paired Student t test\n\n"
            + WorksheetAIPane.methodListHeading + "\nAnalysis › Parametric: Paired t [TPaired]"
        var previous = [String:[[String:Any]]]()
        var wrongTurn = false, truncate = false
        mock.events = { id, prompt in
            let n = (previous[id]?.count ?? 0) / 2 + 1
            let answer = "A synthetic answer to turn \(n)."
            previous[id,default:[]] += [FixtureHTTP.message(prompt,id:"q\(n)"),FixtureHTTP.message(answer,id:"a\(n)")]
            var events = [FixtureHTTP.update(id,"A synthetic answer")]
            if !truncate {
                events.append(FixtureHTTP.event(["id":id,"turnCount":wrongTurn ? n-1 : n,"messages":previous[id]!]))
            }
            return events
        }
        var history = [[String:String]](), context = ApprovedAIContext(delivered:{deliveries += 1},conversationKey:UUID())
        func ask(_ question: String, scope: ChatGPTTutor.WorksheetScope = .conversation,
                 prefix: String = "", notes: [String] = []) async throws {
            let rows = history + [["role":"user","text":question,"pendingDelivery":"true"]]
            let answer = try await client.ask(expected:recipient,question:question,purpose:.worksheet,messages:rows,
                instructions:instructions + "\n" + scope.instructions,reference:prefix + reference,notes:notes,
                worksheetScope:scope,context:context)
            history += [["role":"user","text":question],["role":"assistant","text":answer]]
        }
        let sample = [
            "How would seasonality change the sampling design?",
            "Can you give me a counterexample?",
            "Does that address sampling bias?",
            "How would I explain this to a patient group?",
            "Which StatsDirect method compares the paired measurements?"
        ]
        var baselineBytes = 0
        for (i,q) in sample.enumerated() {
            let base = try CopilotClient.body(question:q,purpose:.worksheet,messages:history + [["role":"user","text":q]],
                instructions:instructions + "\n" + ChatGPTTutor.WorksheetScope.conversation.instructions,
                reference:reference,notes:[],snapshots:[])
            baselineBytes += base.count + 2 // plus POST /conversations {}
            try await ask(q)
            try check(mock.opened == 1 && mock.chats.count == i+1 && deliveries == i+1 &&
                      history.last?["text"] == "A synthetic answer to turn \(i+1).",
                      "Copilot continues only the expected turn (\(i+1)), with one receipt")
            try check(mock.latestJSON["currentQuestion"] as? String == q &&
                      (mock.latestJSON["earlierMessages"] as? [Any])?.isEmpty == true &&
                      !mock.latest.contains("A synthetic answer"),"no duplicate provider history on turn \(i+1)")
            try check(mock.latest.contains("Paired t [TPaired]") == (i == sample.count - 1) && !mock.latest.contains("TPaired: Paired Student"),
                      "method IDs only for the method question and never twice")
        }
        let work = mock.requests.filter { $0.url?.host == "workiq.svc.cloud.microsoft" }
        let compactBytes = work.reduce(0) { $0 + ($1.httpBody?.count ?? 0) }
        print("SIMULATED Copilot remote-only sample: old chats=\(sample.count), creates=\(sample.count), bytes=\(baselineBytes); compact chats=\(mock.chats.count), creates=\(mock.opened), bytes=\(compactBytes)")
        try check(work.count == 1 + sample.count && compactBytes * 10 <= baselineBytes,"over 90% less input in the synthetic follow-up series")
        try check(mock.chats.allSatisfy { ($0["contextualResources"] as? [String:[String:Bool]])?["webContext"]?["isWebEnabled"] == false },
                  "web grounding disabled on every continued turn")
        history[0]["text"] = "Corrected context"
        try await ask("After correction")
        try check(mock.opened == 2 && mock.latest.contains("Corrected context"),"corrected history forces a new conversation")
        context.conversationKey = UUID()
        history = [["role":"user","text":"DECLINED","pendingDelivery":"true"],["role":"assistant","text":"LOCAL_DATA","local":"true"],
                   ["role":"user","text":"ONE_OFF","localOnly":"true"],["role":"user","text":"ACKNOWLEDGMENT","permissionAcknowledgment":"true"]]
        try await ask("After sharing changed")
        try check(mock.opened == 3 && ["Corrected context","LOCAL_DATA","DECLINED","ONE_OFF","ACKNOWLEDGMENT"].allSatisfy { !mock.latest.contains($0) },
                  "changed permission starts afresh with no local, dismissed or withdrawn material")
        history.removeAll()
        try await ask("After a new conversation")
        try check(mock.opened == 4 && !mock.latest.contains("After sharing changed"),"empty history never reuses an earlier conversation")
        try await ask("One-off",scope:.questionOnly,prefix:"PRIVATE_SELECTION")
        try check(mock.opened == 5 && !mock.latest.contains("After a new conversation") && !mock.latest.contains("PRIVATE_SELECTION"),
                  "current question only cannot inherit history, selection details or a service ID")
        history.removeAll()
        let oneShot = ApprovedAIContext(records:[["results":["APPROVED_RESULT"]]],delivered:{deliveries += 1})
        context = oneShot
        try await ask("Interpret the approved result")
        try check(mock.opened == 6 && mock.latest.contains("APPROVED_RESULT"),"one-time grant permits its result for this turn")
        history.removeAll()
        context = ApprovedAIContext(delivered:{deliveries += 1},conversationKey:UUID())
        try await ask("Unshared follow-up")
        try check(mock.opened == 7 && mock.snapshots.isEmpty && !mock.latest.contains("APPROVED_RESULT"),"one-time report permission cannot continue into another turn")
        let beforeStale = mock.requests.count
        context.validate = { throw AIDataFailure.changed }
        do { try await ask("Changed selection"); try check(false,"stale send should fail") }
        catch AIDataFailure.changed {
            try check(mock.requests.count == beforeStale && deliveries == mock.chats.count,"stale continuation sends nothing")
        }
        context.validate = {}
        try await ask("After stale selection")
        try check(mock.opened == 8 && !mock.latest.contains("Changed selection"),"stale continuation retired")
        let beforeWrong = mock.chats.count
        wrongTurn = true
        do { try await ask("Misdirected"); try check(false,"old final turn should fail") }
        catch CopilotFailure.invalidReply {
            try check(mock.chats.count == beforeWrong + 1 && mock.opened == 8,"earlier turn count refused without retry")
        }
        wrongTurn = false
        try await ask("Manual question after failure")
        try check(mock.opened == 9 && !mock.latest.contains("Misdirected"),"failed conversation never resumed")
        truncate = true
        do { try await ask("Cut short"); try check(false,"interruption expected") }
        catch CopilotFailure.interrupted { try check(mock.opened == 9,"no automatic retry of interrupted turn") }
        truncate = false
        try await ask("Next manual question")
        try check(mock.opened == 10,"fresh start after interruption")
        mock.duringChat = { client.cancelReply() }
        do { try await ask("Stop here"); try check(false,"cancellation expected") }
        catch is CancellationError { try check(mock.opened == 10,"Stop works on continued streams") }
        try await ask("Follow-up after Stop")
        try check(mock.opened == 11 && !mock.latest.contains("Stop here"),"Stop retires the server conversation")
        store.items[config.key] = CopilotGrant(user:mock.user,refresh:"new-grant")
        try await ask("Same user, new grant")
        try check(mock.opened == 12,"another session's new grant blocks server conversation reuse")
        context.validate = { allowed = false }
        let policyCount = mock.requests.count
        do { try await ask("Retired policy"); try check(false,"policy refusal expected") }
        catch let error as AIRecipientChanged {
            try check(!error.sent && mock.requests.count == policyCount,"policy checked at dispatch on a follow-up")
        }
        allowed = true
        context.validate = {}
        try await ask("Check the updated context",prefix:"selectedColumns: 2\n\n")
        let lastOpen = mock.opened
        try await ask("New reference",prefix:"selectedColumns: 3\n\n")
        try check(mock.opened == lastOpen + 1,"different selection references cannot resume")
        try await economySelectionChecks()
        try economyBoundaries(reference)
    }

    private static func economyBoundaries(_ reference: String) throws {
        let grant = UUID(), key = UUID()
        let start = [["role":"user","text":"First"],["role":"assistant","text":"Answer"]]
        func prepare(_ q: String, _ history: [[String:String]], _ purpose: ChatGPTTutor.Purpose = .worksheet,
                     scope: ChatGPTTutor.WorksheetScope? = .conversation, notes: [String] = [], guide: String = "",
                     records: [[String:Any]] = []) throws -> CopilotTurn {
            try CopilotTurn(question:q,purpose:purpose,messages:history + [["role":"user","text":q]],instructions:"",
                            reference:guide,notes:notes,worksheetScope:scope,
                            context:ApprovedAIContext(records:records,conversationKey:key))
        }
        func prompt(_ turn: CopilotTurn) throws -> String {
            let body = try JSONSerialization.jsonObject(with:turn.body(continuing:false)) as? [String:Any]
            guard let value = (body?["message"] as? [String:String])?["text"] else { throw CopilotFailure.invalidReply }
            return value
        }
        let first = try prepare("First",[])
        guard let session = first.completed(id:"id",turn:1,grant:grant,answer:"Answer") else { throw CopilotFailure.invalidReply }
        try check(try prepare("Next",start).matches(session,grant:grant),"identical approved context matches")
        try check(try !prepare("Next",start,.learning).matches(session,grant:grant),"different pane cannot continue")
        try check(try !prepare("Next",start,scope:.workbook).matches(session,grant:grant),"new permission mode cannot continue, even without data")
        try check(try !prepare("Next",start,notes:["A newly authorised report"]).matches(session,grant:grant),"changed report notes start over")
        try check(try !prepare("Next",start).matches(session,grant:UUID()),"session bound to the active grant")
        try check(first.completed(id:"id",turn:1,grant:grant,answer:String(repeating:"a",count:8_001)) == nil,
                  "a clipped assistant answer cannot be continued unchanged")
        try check(first.completed(id:"id",turn:1,grant:grant,answer:".statsdirect_data[[old]]") == nil,
                  "a reply using an R handle cannot be continued with an obsolete binding")
        let many = Array(repeating:start,count:19).flatMap { $0 }
        try check(try prepare("Follow-up",many).completed(id:"id",turn:1,grant:grant,answer:"Response") == nil,
                  "no service continuity past the approved message limit")
        let large = (0..<8).map { ["role": $0 % 2 == 0 ? "user" : "assistant", "text":String(repeating:"Z",count:7_490)] }
        let bounded = try prepare("First",large)
        guard let full = bounded.completed(id:"id",turn:1,grant:grant,answer:"Answer") else { throw CopilotFailure.invalidReply }
        try check(try !prepare(String(repeating:"X",count:100),large + start).matches(full,grant:grant),
                  "a longer question squeezing older history out of the 60,000-character budget discards remote history")
        let method = try prompt(prepare("What test?",[],guide:"Confirmed study details: matched\n\n" + reference))
        try check(method.contains("Confirmed study details: matched") && method.contains("TPaired") && method.contains("[[method:ID]]"),
                  "a focused method question retains confirmed answers, exact IDs and the marker rule")
        let unsure = try prompt(prepare("I measured a difference",[],guide:"unsureStudyDetails: [\"goal\"]\n\n" + reference))
        try check(unsure.contains("Never repeat the choices") && unsure.contains("one concrete follow-up")
                  && unsure.contains("nor a normality test alone"),"uncertain investigation uses one targeted follow-up instead of looping")
        let choosing = try prompt(prepare("Which method suits paired measurements?",[],guide:reference))
        try check(choosing.contains("TPaired") && !choosing.contains("bayesian_level"),"choosing a paired method alone does not request Bayesian R")
        let limited = try prompt(prepare("What test?",[],scope:.questionOnly,guide:"PRIVATE_PREFIX" + reference))
        try check(!limited.contains("PRIVATE_PREFIX") && limited.contains("TPaired"),
                  "current question can use packaged methods without any prior study details")
        let bayes = try prompt(prepare("What about a Bayesian alternative?",[],guide:reference))
        try check(bayes.contains("bayesian_level") && bayes.contains("agreement_level") && bayes.contains("both limits visible")
                  && bayes.contains("ask if unknown") && !bayes.contains("TPaired"),
                  "paired interval instructions include independent levels, refusal to guess and complete plot guidance")
        try check(bayes.contains("Never infer it from agreement, history or settings") && bayes.contains("Let R print new figures")
                  && bayes.contains("omit unless included originally or requested") && bayes.contains("ylim = range(c(d, mean(d), loa), finite = TRUE)"),
                  "no inferred report level, invented numbers, unsolicited or clipped agreement chart")
        let followUp = try prompt(prepare("Use 90% instead.",[["role":"user","text":"Bayesian alternative"],start[1]],guide:reference))
        try check(followUp.contains("A Bayesian override changes only bayesian_level"),"short follow-up retains the paired-level rule")
        let lesson = try prompt(prepare("Explain this example",[],.learning,scope:nil,guide:"PUBLIC_TOPIC\nMETHOD CATALOGUE:\nMENU"))
        try check(lesson.contains("PUBLIC_TOPIC") && !lesson.contains("MENU"),"lesson reference preserved without unrelated menu list")
        let report = try prompt(prepare("Explain this result",[],.report,scope:nil))
        try check(report.contains("Interpret the focused result") && !report.contains("bayesian_level"),"ordinary report skips alternative-code instructions")
        let script = try prompt(prepare("Fix this error",[],.script,scope:nil))
        try check(script.contains("Respect the script language") && script.contains("complete fenced R"),"script keeps language and R safeguards")
        try check(script.contains("overwrites files or data") && script.contains("top-level requireNamespace")
                  && script.contains("https://cran.r-project.org") && script.contains("Define aliases before use"),
                  "R code keeps overwrite, CRAN and fixed alias guidance")
        let table: [String:Any] = ["datasetId":UUID().uuidString]
        let displayed: [String:Any] = ["results":[["operation":"TPaired","text":"Mean of differences = 2"]]]
        let selected = try prompt(prepare("Use these measurements",[],scope:.workbook,records:[table]))
        let oneResult = try prompt(prepare("Interpret these results",[],records:[displayed]))
        let combined = try prompt(prepare("Interpret these results",[],scope:.workbook,records:[displayed,table]))
        let fromScript = try prompt(prepare("Bayesian alternative",[],.script,scope:nil,records:[["script":"t.test(a,b,paired=TRUE)"],table]))
        try check(selected.contains("left minus right") && selected.contains("Name both columns")
                  && [oneResult,combined,fromScript].allSatisfy { !$0.contains("left minus right") && $0.contains("Verify the original subtraction order") },
                  "worksheet default subtraction never supplies the missing direction of a report or source script")
        try check([oneResult,combined].allSatisfy { $0.contains("Non-significance is not equivalence") && $0.contains("Never reconstruct measurements") }
                  && fromScript.contains("conf.level"),"report and script keep their distinct interpretation and interval rules")
        try check([selected,lesson,script,report].allSatisfy {
            $0.contains("No personal clinical advice") && $0.contains("Never claim execution or verification")
        },"clinical and execution safeguards apply on all four surfaces")
    }

    private static func economySelectionChecks() async throws {
        let config = CopilotRegistration.organisation, store = FixtureCredentials(), mock = FixtureHTTP()
        let client = CopilotClient(registration:config,secret:Data(repeating:7,count:32),credentials:store,http:mock,permitted:{true})
        store.items[config.key] = CopilotGrant(user:mock.user,refresh:"test")
        try await client.refreshAccount()
        guard let recipient = client.recipient else { throw CopilotFailure.invalidAccount }
        let key = UUID()
        var turns = [String:Int]()
        mock.events = { id, prompt in
            turns[id, default:0] += 1
            return [FixtureHTTP.last(id,prompt:prompt,"Current answer",turns:turns[id]!)]
        }
        var history = [[String:String]]()
        func select(_ values: [Int], at first: Int = 2, approved: UUID? = nil) async throws {
            let id = UUID().uuidString, question = "What about this sample?"
            var record: [String:Any] = ["sheet":"Ages","firstRow":first,"lastRow":first+values.count-1,"datasetId":id,
                                       "columns":[["index":0,"values":values] as [String:Any]]]
            record["rCode"] = try ConversationRScript.dataset(record)
            let context = ApprovedAIContext(records:[record],conversationKey:approved ?? key)
            let row = ["role":"user","text":question]
            let answer = try await client.ask(expected:recipient,question:question,purpose:.worksheet,messages:history+[row],
                                                instructions:"",reference:"",notes:[],worksheetScope:.workbook,context:context)
            history += [row,["role":"assistant","text":answer]]
            try check(mock.snapshots.first?["datasetId"] as? String == id && mock.latest.contains(".statsdirect_data"),
                      "only the current R binding is attached to the selected snapshot")
        }
        try await select([26,53,68])
        try await select([26,53,68])
        try check(mock.opened == 1,"identical selection and fresh R ID can continue with unchanged permission")
        try await select([26,53,67])
        try check(mock.opened == 2,"even one changed value requires a new conversation")
        try await select([26,53,67],at:3)
        try check(mock.opened == 3,"same values on different rows require a new conversation")
        try await select([26,53,67],at:3,approved:UUID())
        try check(mock.opened == 4,"off and back on with identical history forces a new conversation")
        let before = mock.requests.count
        do {
            _ = try await client.ask(expected:recipient,question:"Private",purpose:.worksheet,messages:[["role":"user","text":"Private"]],
                                     instructions:"",reference:"",notes:[],worksheetScope:.questionOnly,
                                     context:ApprovedAIContext(records:[["text":"PRIVATE"]],conversationKey:key))
            try check(false,"private snapshots should be refused")
        } catch AIDataFailure.changed { try check(mock.requests.count == before,"question-only rejects any snapshot before opening a conversation") }
        do {
            _ = try await client.ask(expected:recipient,question:"Oversize",purpose:.worksheet,messages:[["role":"user","text":"Oversize"]],
                                     instructions:"",reference:"",notes:[],worksheetScope:.workbook,
                                     context:ApprovedAIContext(records:[["text":String(repeating:"Z",count:200_000)]]))
            try check(false,"oversize snapshot should be refused")
        } catch CopilotFailure.size { try check(mock.requests.count == before,"oversized input refused without sampling or remote call") }
    }
}
