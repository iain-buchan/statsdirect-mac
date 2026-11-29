import Foundation

@main struct ChatGPTTutorTests {
    @MainActor static func main() async throws {
        let args = CommandLine.arguments
        let executable = URL(fileURLWithPath:args[1]), folder = URL(fileURLWithPath:args[2]), resources = URL(fileURLWithPath:args[3])
        let mode = args.count > 4 ? args[4] : "mock"
        let tutor = ChatGPTTutor(executable:executable,storage:folder,resources:resources)
        var diagnostics: [String] = []
        tutor.diagnostic = { diagnostics.append($0) }
        defer { tutor.shutdown() }
        for invalid in ["http://auth.openai.com/login","https://auth.openai.com.evil.invalid","https://user:pass@chatgpt.com/auth","file:///tmp/auth","https://example.com/"] {
            precondition(ChatGPTTutor.authenticationURL(invalid) == nil)
        }
        precondition(ChatGPTTutor.authenticationURL("https://auth.openai.com/authorize?state=example") != nil)
        let prompt = try ChatGPTTutor.prompt(context:String(repeating:"x",count:40000),messages:[["role":"system","text":"SHOULD_NOT_APPEAR"]] + (0..<50).map{["role":$0 % 2 == 0 ? "assistant":"user","text":String(repeating:"y",count:9000)]})
        precondition(!prompt.contains("SHOULD_NOT_APPEAR"))
        let payload = try JSONSerialization.jsonObject(with:Data(prompt.split(separator:"\n",maxSplits:1)[1].utf8)) as! [String:Any]
        precondition((payload["referenceContext"] as! String).count == 32000)
        precondition((payload["conversation"] as! [[String:String]]).reduce(0,{$0+$1["text"]!.count}) == 60000)
        let privatePrompt = try ChatGPTTutor.prompt(context:"",messages:[["role":"user","text":"Explain pairing","rSource":"PRIVATE_LOCAL_R_SOURCE","rData":"PRIVATE_LOCAL_WORKSHEET","id":"PRIVATE_LOCAL_ID"]])
        precondition(!privatePrompt.contains("PRIVATE_LOCAL"))
        try await tutor.refreshAccount()
        precondition(tutor.account == nil)
        let url = try await tutor.signIn()
        precondition(ChatGPTTutor.authenticationURL(url.absoluteString) != nil && tutor.loginID != nil)
        print("Protocol initialization and browser sign-in URL: valid")
        if mode == "probe" {
            await tutor.cancelSignIn(); precondition(tutor.loginID == nil)
            print("Sign-in cancellation: passed (no account credentials used)")
            return
        }
        for _ in 0..<30 where tutor.account == nil { try await Task.sleep(nanoseconds:100_000_000) }
        precondition(tutor.account?.email == "learner@example.invalid")
        var partials:[String]=[]
        let reply = try await tutor.converse(context:"Fictional paired example; [Course: paired] Paired differences",messages:[["role":"user","text":"Explain pairing"]],progress:{partials.append($0)})
        precondition(partials.contains("Analyse within-person") && partials.last == "Analyse within-person differences.")
        let repeated = ["  Complete message. ", "Complete", "Complete message.", "New text."]
        precondition(ChatGPTTutor.joinReplyTexts(repeated, streaming: true) == "Complete message.\n\nNew text.")
        precondition(ChatGPTTutor.joinReplyTexts(repeated, streaming: false) == "Complete message.\n\nComplete\n\nNew text.")
        print("PASS: repeated messages and partial repeats appear once while a reply streams")
        precondition(reply.text == "Analyse within-person differences." && reply.model == "fixture-model")
        _ = try await tutor.converse(context:"PRIVATE_SENTINEL_context",messages:[["role":"user","text":"PRIVATE_EVENT_TEST PRIVATE_SENTINEL_question"]])
        precondition(diagnostics.contains("event: other notification") && diagnostics.contains("event: thread/status/changed"))
        do { _ = try await tutor.converse(context:"",messages:[["role":"user","text":"PRIVATE_ERROR_TEST"]]); fatalError("Private error ignored") }
        catch { precondition(!error.localizedDescription.contains("PRIVATE_SENTINEL")) }
        let tools = [["type":"function","name":"statsdirect_read_data","description":"Read selected cells","inputSchema":["type":"object","properties":["documentId":["type":"string"]],"required":["documentId"],"additionalProperties":false]]] as [[String:Any]]
        var calls = 0, sent: [String] = []
        let toolReply = try await tutor.converse(context:"",messages:[["role":"user","text":"TOOL_TEST"]],tools:tools,toolHandler: { name,args in
            calls += 1; precondition(name == "statsdirect_read_data" && args["documentId"] as? String == "worksheet")
            try await Task.sleep(nanoseconds:100_000_000); return ["rows":9]
        }, toolDelivered: { name,value in sent.append(name); precondition(value["rows"] as? Int == 9) })
        // Only the one valid call was answered with a result, so only it is reported sent.
        precondition(calls == 1 && sent == ["statsdirect_read_data"] && toolReply.text == "Tool returned nine actual rows.")
        var startedTool = false, cancelledTool = false, cancelledSent = false
        let stopTool = Task { try await tutor.converse(context:"",messages:[["role":"user","text":"TOOL_CANCEL"]],tools:tools,toolHandler: { _,_ in
            startedTool = true
            do { try await Task.sleep(nanoseconds:5_000_000_000) } catch { cancelledTool = true; throw error }
            fatalError("Cancelled tool continued")
        }, toolDelivered: { _,_ in cancelledSent = true }) }
        for _ in 0..<50 where !startedTool { try await Task.sleep(nanoseconds:20_000_000) }
        precondition(startedTool); stopTool.cancel()
        do { _ = try await stopTool.value; fatalError("Tool cancellation ignored") } catch is CancellationError {}
        try await Task.sleep(nanoseconds:100_000_000); precondition(cancelledTool && !cancelledSent)
        // A result over 200,000 bytes is answered with a refusal, which is not reported sent.
        var largeSent = false
        let largeReply = try await tutor.converse(context:"",messages:[["role":"user","text":"TOOL_LARGE"]],tools:tools,toolHandler: { _,_ in
            ["text":String(repeating:"\\",count:120_000)]
        }, toolDelivered: { _,_ in largeSent = true })
        precondition(largeReply.text == "Tool returned nine actual rows." && !largeSent)
        // Stop while a large result is still being written to the pipe: the reply waits for the write, which counts as sent.
        var slowSent = false
        let slowStart = Date()
        let slow = Task { try await tutor.converse(context:"",messages:[["role":"user","text":"TOOL_SLOW_WRITE"]],tools:tools,toolHandler: { _,_ in
            ["text":String(repeating:"x",count:190_000)]
        }, toolDelivered: { _,_ in slowSent = true }) }
        try await Task.sleep(nanoseconds:400_000_000)
        slow.cancel()
        do { _ = try await slow.value; fatalError("Stop during a tool result write was ignored") } catch is CancellationError {}
        precondition(slowSent && Date().timeIntervalSince(slowStart) >= 1.2)
        // A question-only worksheet reply (Windows guidance-only): every failed call, refused by the tutor or failing in its handler,
        // takes the reply's text for Windows' worksheet tools and Windows' help text for any other tool, so its reason never reaches
        // the provider; a stopped call is Request stopped. The learning replies above keep the tutor's own texts.
        let cardTool = [["type":"function","name":"statsdirect_choose_worksheet_t_test","description":"Offer the study-design card","inputSchema":["type":"object","properties":[String:Any](),"required":[String](),"additionalProperties":false]]] as [[String:Any]]
        var cardCalls = 0, readCalls = 0
        let masked = try await tutor.converse(context:"",messages:[["role":"user","text":"TOOL_MASKED"]],tools:cardTool + tools,toolHandler: { name,args in
            if name == "statsdirect_read_data" { readCalls += 1; throw ChatGPTTutor.Failure(message:"PRIVATE_SENTINEL_read_failure") }
            cardCalls += 1; precondition(name == "statsdirect_choose_worksheet_t_test")
            switch args["mode"] as? String {
            case "fail": throw ChatGPTTutor.Failure(message:"PRIVATE_SENTINEL_card_failure")
            case "stop": throw CancellationError()
            default: return ["state":"awaiting_design"]
            }
        }, guidanceRefusal:"The analysis proposal could not be staged.")
        precondition(cardCalls == 3 && readCalls == 1 && masked.text == "Tool returned nine actual rows.")
        print("Dynamic tool round trip, allowlist, thread/turn correlation, duplicate rejection, running-tool cancellation and sent-result reporting passed")
        print("Question-only worksheet replies answer every failed call with Windows' guidance-only texts, the worksheet tools' or the help text, and a stopped call with Request stopped.; learning replies keep the tutor's own")
        let limited = Task { try await tutor.converse(context:"",messages:[["role":"user","text":"LIMIT_TEST"]]) }
        do { _ = try await limited.value; fatalError("Usage limit not detected") }
        catch { precondition(error.localizedDescription.contains("allowance") && !error.localizedDescription.contains("SECRET")) }
        let cancelled = Task { try await tutor.converse(context:"",messages:[["role":"user","text":"CANCEL_TEST"]]) }
        try await Task.sleep(nanoseconds:250_000_000); cancelled.cancel()
        do { _ = try await cancelled.value; fatalError("Cancellation ignored") } catch is CancellationError {} catch { throw error }
        let afterCancel = try await tutor.converse(context:"",messages:[["role":"user","text":"Explain pairing again"]])
        precondition(afterCancel.text == "Analyse within-person differences.")
        try await tutor.signOut(); precondition(tutor.account == nil)
        do { _ = try await tutor.converse(context:"",messages:[["role":"user","text":"Not signed in"]]); fatalError("Unsigned request sent") }
        catch { precondition(error.localizedDescription.contains("signing in")) }
        _ = try await tutor.signIn()
        for _ in 0..<30 where tutor.account == nil { try await Task.sleep(nanoseconds:100_000_000) }
        do { _ = try await tutor.converse(context:"",messages:[["role":"user","text":"DISCONNECT_TEST"]]); fatalError("Disconnect ignored") }
        catch { precondition(error.localizedDescription.contains("disconnect")) }
        try await tutor.refreshAccount(); precondition(tutor.account == nil)
        _ = try await tutor.signIn()
        for _ in 0..<30 where tutor.account == nil { try await Task.sleep(nanoseconds:100_000_000) }
        // A result queued for the pipe whose write then fails (the runtime stopped reading) is not reported sent, and
        // the app survives the broken pipe.
        var failedSent = false
        do {
            _ = try await tutor.converse(context:"",messages:[["role":"user","text":"TOOL_WRITE_FAIL"]],tools:tools,toolHandler: { _,_ in ["rows":9] },
                                         toolDelivered: { _,_ in failedSent = true })
            fatalError("A failed tool result write was ignored")
        } catch { precondition(!failedSent && error.localizedDescription.contains("disconnected")) }
        try await tutor.refreshAccount(); precondition(tutor.account == nil)
        _ = try await tutor.signIn()
        for _ in 0..<30 where tutor.account == nil { try await Task.sleep(nanoseconds:100_000_000) }
        print("Tool results are reported sent only once written: a failed pipe write is not, and a Stop waits for a write in progress")
        do { _ = try await tutor.converse(context:"",messages:[["role":"user","text":"PRIVATE_PARSE_TEST"]]); fatalError("Malformed response ignored") }
        catch { precondition(!error.localizedDescription.contains("PRIVATE_SENTINEL")) }
        let diagnosticFile = folder.appendingPathComponent("test-diagnostics.json")
        try JSONSerialization.data(withJSONObject:diagnostics).write(to:diagnosticFile)
        let saved = try String(contentsOf:diagnosticFile,encoding:.utf8)
        precondition(!saved.contains("PRIVATE_SENTINEL") && !saved.contains("learner@example.invalid") && !saved.contains("SECRET"))
        print("PASS: persisted diagnostics exclude unknown method text, private parameters, questions, account values, raw errors and malformed responses")
        print("OAuth completion, response framing, thread correlation, context bounds, limit errors, cancellation, retry, sign-out and process-disconnect recovery passed")
    }
}
