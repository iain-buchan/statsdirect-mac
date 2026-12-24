import Cocoa
import WebKit

/// Asks the real ChatGPT, Claude or Microsoft Copilot for R about made-up figures, through the worksheet pane, opens each reply with Open in R
/// and runs that script in R. Then it asks Script AI, Report AI and Learning for something that only the made-up material can supply,
/// and asks what the service can see of questions that were stopped or no longer shared. As on Windows (tests/Learning/LiveAI.cs).
/// The person connects in AI Options: this driver never enters or prints a key or an account. Requests are not kept. Replies and
/// scripts go to STATSDIRECT_LIVE_RESULTS. STATSDIRECT_LIVE_PART=scripts or panes asks one part only. As on Windows (ca165b10),
/// effort (Claude) asks the first question at the lowest and then the highest level the model offers, and columns asks only
/// about "After" on a new worksheet without headings.
@MainActor final class LiveHTTP: AIProviderHTTP {
    private let real: AIProviderNetwork
    var answers = 0, statuses = [Int](), split = 0
    var body = ""
    init(_ provider: AIProvider) { real = AIProviderNetwork(provider:provider) }
    func send(_ request: URLRequest, dispatched: () -> Void) async throws -> (Int,Data) {
        let result = try await real.send(request,dispatched:dispatched)
        statuses.append(result.0)
        guard request.httpMethod == "POST", result.0 == 200, request.url?.host != "login.microsoftonline.com",
              let reply = try? JSONSerialization.jsonObject(with:result.1) as? [String:Any] else { return result }
        if let parts = reply["content"] as? [[String:Any]] { body = parts.compactMap { $0["text"] as? String }.joined(separator:"\n\n"); answers += 1 }
        else if let last = (reply["messages"] as? [[String:Any]])?.last?["text"] as? String { body = last; answers += 1 }
        if ConversationRScript.joinSplitBrackets(body) != body { split += 1 }
        return result
    }
    /// Each streamed answer: how many reads of the network brought it, the seconds to the first of them and to the last.
    var streams = [(reads: Int, bytes: Int, first: Double, whole: Double)]()
    func stream(_ request: URLRequest, dispatched: () -> Void, piece: @MainActor (Data) throws -> Bool) async throws -> (Int,Data)? {
        var raw = Data(), reads = 0, first = 0.0
        let began = Date()
        let other = try await real.stream(request,dispatched:dispatched) { data in
            if reads == 0 { first = Date().timeIntervalSince(began) }
            reads += 1
            raw.append(data)
            return try piece(data)
        }
        statuses.append(other?.0 ?? 200)
        guard other == nil else { return other }
        streams.append((reads,raw.count,first,Date().timeIntervalSince(began)))
        // The service's own text, read here apart from the app's readers: Claude's pieces of text joined in their blocks,
        // or the answer in Work IQ's last event.
        var blocks = [Int:String](), last: String?
        for line in String(decoding:raw,as:UTF8.self).components(separatedBy:.newlines) where line.hasPrefix("data:") {
            guard let value = try? JSONSerialization.jsonObject(with:Data(line.dropFirst(5).utf8)) as? [String:Any] else { continue }
            if let index = value["index"] as? Int {
                if (value["content_block"] as? [String:Any])?["type"] as? String == "text" { blocks[index] = "" }
                if let delta = value["delta"] as? [String:Any], delta["type"] as? String == "text_delta" { blocks[index, default:""] += delta["text"] as? String ?? "" }
            } else if let text = (value["messages"] as? [[String:Any]])?.last?["text"] as? String { last = text }
        }
        body = last ?? blocks.keys.sorted().compactMap { blocks[$0] }.joined(separator:"\n\n").trimmingCharacters(in:.whitespacesAndNewlines)
        answers += 1
        if ConversationRScript.joinSplitBrackets(body) != body { split += 1 }
        return nil
    }
}

@main @MainActor struct LiveAI {
    struct Fault: LocalizedError { let errorDescription: String? }
    static func wait(_ what: String, seconds: Double, _ condition: () async throws -> Bool) async throws {
        let end = Date().addingTimeInterval(seconds)
        while Date() < end { if try await condition() { return }; try await Task.sleep(nanoseconds:100_000_000) }
        throw Fault(errorDescription:"Timed out waiting for " + what)
    }
    static let questions = [
        "These are paired measurements before and after treatment. Give me R code for a paired t test and a 95% confidence interval.",
        "Suggest a Bayesian alternative to the paired t test for these data, with R code.",
        "Give me R code for limits of agreement between the two columns, with a plot.",
        "Give me R code that reshapes the two columns to long format and draws a box plot for each.",
        "Give me R code for a bootstrap confidence interval for the mean difference, using base R only.",
        "Give me R code for a Wilcoxon signed ranks test and its confidence interval."]

    static func main() {
        let environment = ProcessInfo.processInfo.environment
        guard let name = environment["STATSDIRECT_LIVE_PROVIDER"], let provider = name == "claude" ? AIProvider.claude : name == "copilot" ? .copilot : name == "chatgpt" ? .chatGPT : nil,
              let results = environment["STATSDIRECT_LIVE_RESULTS"] else { print("FAIL: set STATSDIRECT_LIVE_PROVIDER and STATSDIRECT_LIVE_RESULTS"); exit(1) }
        // A kept test app can also be launched directly. Never rely on the shell wrapper alone.
        guard environment["STATSDIRECT_LIVE_OPT_IN"] == name ||
                (environment["STATSDIRECT_LIVE_FORGET"] == "1" && provider != .chatGPT) else {
            print("No live questions sent. Opt in for this provider explicitly."); exit(2)
        }
        let app = NSApplication.shared
        app.setActivationPolicy(.regular)
        UserDefaults.standard.set(false,forKey:"automaticUpdateChecks")
        AIProviderPreference.defaultProvider = provider
        let v = Viewer(), folder = URL(fileURLWithPath:results).appendingPathComponent(name), scratch = folder.appendingPathComponent("app")
        try? FileManager.default.createDirectory(at:scratch,withIntermediateDirectories:true)
        v.learningStorageOverride = scratch.appendingPathComponent("Learning")
        // ChatGPT uses the connection of the installed app, whose folder the script names and puts back afterwards.
        v.chatGPTTutor = ChatGPTTutor(executable:environment["STATSDIRECT_LIVE_CHATGPT"].map { URL(fileURLWithPath:$0) } ?? scratch.appendingPathComponent("no-chatgpt"),
                                     storage:environment["STATSDIRECT_LIVE_CHATGPT_STORAGE"].map { URL(fileURLWithPath:$0) } ?? scratch.appendingPathComponent("ChatGPT"),
                                     resources:v.root.appendingPathComponent("Tutor"))
        v.chatGPTTutor.changed = { [weak v] in v?.connectionChanged() }
        let http = LiveHTTP(provider)
        // What an organisation would deploy. The two public identifiers come from the person running the test, never from the source.
        var managed = [String:Any]()
        for key in ["CopilotTenantId","CopilotClientId"] { if let value = environment["STATSDIRECT_LIVE_" + key] { managed[key] = value } }
        v.aiService = AIService(v,http:http,claudeHTTP:http,policy:{ AIProviderPolicy(managed:managed,preferred:AIProviderPreference.defaultProvider) })
        app.delegate = v
        DispatchQueue.main.asyncAfter(deadline:.now() + 0.6) {
            Task { @MainActor in
                do { exit(try await run(v,provider,http,folder) == 0 ? 0 : 1) }
                catch { print("FAIL: \(error.localizedDescription)"); exit(1) }
            }
        }
        app.run()
    }

    static func run(_ v: Viewer,_ provider: AIProvider,_ http: LiveHTTP,_ folder: URL) async throws -> Int {
        v.aiService.synchronise()
        if ProcessInfo.processInfo.environment["STATSDIRECT_LIVE_FORGET"] == "1" {
            try? await v.aiService.refreshAccount()
            if provider == .claude { try v.aiService.claude?.remove() } else { try await v.aiService.signOut() }
            print("PASS: the test copy has forgotten its \(provider.name) connection")
            return 0
        }
        v.openAIOptions()
        print("WAITING: connect \(provider.name) in AI Options"); fflush(stdout)
        try await wait("the connection",seconds:3 * 3600) { v.aiService.recipient != nil && !v.aiService.isCheckingAccount && v.aiOptions.window.attachedSheet == nil }
        print("PASS: the real \(provider.name) is connected" + (provider == .claude ? " (\(v.aiService.claude?.selected?.title ?? "?"))" : "")); fflush(stdout)
        v.aiOptions.window.performClose(nil)
        guard let sheet = v.active else { throw Fault(errorDescription:"No worksheet") }
        try await wait("the worksheet",seconds:30) {
            guard !sheet.web.isLoading else { return false }
            return (try? await sheet.web.evaluateJavaScript("!!window.statsDirectGrid")) as? Bool == true
        }
        _ = try await sheet.web.callAsyncJavaScript("""
            const g=statsDirectGrid,before=['Before',310,242,340,388,294,253,391,401,287],after=['After',212,188,260,371,271,238,285,310,266];
            before.forEach((x,row)=>g.setCellText({col:0,row,text:String(x)}));after.forEach((x,row)=>g.setCellText({col:1,row,text:String(x)}));
            g.selectCells({x:0,y:1,width:2,height:9});return true
            """,arguments:[:],in:nil,contentWorld:.page)
        v.openWorksheetAI(sheet)
        guard let pane = v.worksheetAI else { throw Fault(errorDescription:"No worksheet pane") }
        try await wait("the pane",seconds:30) { pane.visible && sheet.aiWorksheet?.label.contains("A2:B10") == true && !v.aiService.isCheckingAccount }
        if pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
        if pane.share.state == .off { pane.share.performClick(nil) }
        if pane.confirm.state == .off { pane.confirm.performClick(nil) }
        let part = ProcessInfo.processInfo.environment["STATSDIRECT_LIVE_PART"] ?? ""   // "stop" asks only about a stopped lesson reply
        var failed = 0
        var asks = questions, levels: [String] = []
        if part == "effort" {
            guard provider == .claude, let claude = v.aiService.claude else { throw Fault(errorDescription:"The effort part is for Claude") }
            let offered: [String] = claude.effortModel?.efforts.map(\.id) ?? []
            print("LIVE EFFORT \(claude.selected?.id ?? "?"): \(offered.joined(separator:", "))"); fflush(stdout)
            guard offered.count > 1 else { throw Fault(errorDescription:"The model offers no choice of levels") }
            levels = [offered[0],offered[offered.count - 1]]
            asks = [questions[0],questions[0]]
        }
        if part == "columns" { asks = []; failed += try await untitledColumns(v,provider,folder) }
        // STATSDIRECT_LIVE_PART=methods asks only for the method that fits each of a set of made-up selections.
        if part == "methods" { asks = []; failed += try await methodScenarios(v,provider,folder) }
        for (i,question) in asks.enumerated() where part != "panes" && part != "stop" {
            let here = folder.appendingPathComponent(String(i + 1))
            try FileManager.default.createDirectory(at:here,withIntermediateDirectories:true)
            do {
                if !levels.isEmpty {
                    try v.aiService.claude?.chooseEffort(levels[i])
                    print("LIVE EFFORT question \(i + 1): \(v.aiService.claude?.selectedEffort ?? "Model default")"); fflush(stdout)
                }
                v.tabs.selectTabViewItem(sheet.item)
                try await wait("the worksheet's own pane",seconds:20) { v.active === sheet && pane.workbookID == sheet.id && pane.sendButton.isEnabled }
                let asked = http.answers, shown = try await replies(pane)
                pane.input.string = question; pane.send()
                try await wait("the reply",seconds:620) { !pane.isBusy }
                guard provider == .chatGPT ? try await replies(pane) == shown + 1 : http.answers == asked + 1 else { throw Fault(errorDescription:"No reply (HTTP \(http.statuses.last ?? 0)). The pane says: \(note(pane))") }
                if provider == .chatGPT { http.body = try await pane.transcript.web.evaluateJavaScript("[...document.querySelectorAll('article.assistant')].at(-1)?.innerText") as? String ?? "" }
                try http.body.write(to:here.appendingPathComponent("reply.md"),atomically:true,encoding:.utf8)
                let known = Set(v.documents.map(\.id))
                let open = "(()=>{const b=[...document.querySelectorAll('article.assistant')].at(-1)?.querySelectorAll('button')??[];const r=[...b].filter(x=>x.textContent.trim()==='Open in R');r.at(-1)?.click();return r.length})()"
                var buttons = 0
                try await wait("R code in the reply (ChatGPT may offer a decision card first)",seconds:10) { buttons = try await pane.transcript.web.evaluateJavaScript(open) as? Int ?? 0; return buttons > 0 }
                var script: Document?
                try await wait("the R script",seconds:20) {
                    script = v.documents.first { !known.contains($0.id) }
                    return (try? await script?.web.evaluateJavaScript("!!document.getElementById('script-source')?.value")) as? Bool == true
                }
                guard let source = try await script?.web.evaluateJavaScript("document.getElementById('script-source').value") as? String,
                      source.contains(".statsdirect_data") else { throw Fault(errorDescription:"The script holds no worksheet data") }
                let file = here.appendingPathComponent("script.R")
                try source.write(to:file,atomically:true,encoding:.utf8)
                let (status,output) = try await rscript(file)
                try output.write(to:here.appendingPathComponent("output.txt"),atomically:true,encoding:.utf8)
                guard status == 0 else { throw Fault(errorDescription:"R stopped: " + output.suffix(400)) }
                print("PASS: question \(i + 1): the script that \(provider.name) wrote ran in R (\(buttons) R block\(buttons == 1 ? "" : "s"))")
            } catch { failed += 1; print("FAIL: question \(i + 1): \(error.localizedDescription)") }
            fflush(stdout)
        }
        // The saved test connection goes back to the model's own level.
        if !levels.isEmpty { try? v.aiService.claude?.chooseEffort(nil) }
        if part != "panes" && part != "stop" && part != "columns" && part != "methods" { print("LIVE \(provider.name): \(asks.count) questions, \(failed) failed, \(http.split) replies with split brackets repaired") }
        if !["scripts","effort","columns","methods"].contains(part) { failed += try await otherPanes(v,provider,sheet,pane,folder) }
        return failed
    }

    /// As on Windows (LiveAI.cs AskUntitledColumns, ca165b10): made-up numbers from row 1 of a new worksheet, with no headings,
    /// all shared in a new conversation, and a question about "After". The reply should name Column A and Column B and ask, or
    /// say which column it took for which and ask for that to be checked (UntitledColumnsRule, agreed with Windows).
    static func untitledColumns(_ v: Viewer,_ provider: AIProvider,_ folder: URL) async throws -> Int {
        let book = v.newDocument(kind:"grid",title:"Made-up untitled peak flow",url:v.root.appendingPathComponent("Grid/index.html"))
        try await wait("the new worksheet",seconds:30) {
            guard !book.web.isLoading else { return false }
            return (try? await book.web.evaluateJavaScript("!!window.statsDirectGrid")) as? Bool == true
        }
        _ = try await book.web.callAsyncJavaScript("""
            const before=[310,242,340,388,294,253,391,401,287],after=[212,188,260,371,271,238,285,310,266];
            await statsDirectGrid.loadWorkbook({name:'Made-up untitled peak flow',sheets:[{name:'Sheet 1',rows:100,columns:8,headerRow:false,cells:[
              ...before.map((x,row)=>({col:0,row,text:String(x),kind:'number'})),...after.map((x,row)=>({col:1,row,text:String(x),kind:'number'}))]}]});
            statsDirectGrid.selectCells({x:0,y:0,width:2,height:9});return true
            """,arguments:[:],in:nil,contentWorld:.page)
        v.tabs.selectTabViewItem(book.item); v.openWorksheetAI(book)
        guard let pane = v.worksheetAI else { throw Fault(errorDescription:"No worksheet pane") }
        try await wait("the new worksheet's pane",seconds:30) {
            pane.visible && pane.workbookID == book.id && book.aiWorksheet?.label.contains("A1:B9") == true && !v.aiService.isCheckingAccount
        }
        guard pane.conversationMessages.isEmpty else { throw Fault(errorDescription:"The new worksheet's conversation is not new") }
        if pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
        if pane.share.state == .off { pane.share.performClick(nil) }
        if pane.confirm.state == .off { pane.confirm.performClick(nil) }
        try await wait("Send",seconds:20) { pane.sendButton.isEnabled && !pane.isBusy }
        pane.input.string = "Is the After measurement lower on average? Give me R code for a paired t test of After minus Before."
        pane.send()
        try await wait("the reply",seconds:620) { !pane.isBusy }
        guard let last = pane.conversationMessages.last, last["role"] == "assistant", let reply = last["text"] else {
            print("LIVE FAULT \(provider.name)-columns: no reply: \(note(pane))"); fflush(stdout); return 1
        }
        let here = folder.appendingPathComponent("columns")
        try FileManager.default.createDirectory(at:here,withIntermediateDirectories:true)
        try reply.write(to:here.appendingPathComponent("reply.md"),atomically:true,encoding:.utf8)
        let verdict = UntitledColumnsRule.verdict(reply)
        print("LIVE COLUMNS \(provider.name): the reply \(verdict.passes ? "passes" : "FAILS"): it \(verdict.reason) (\(reply.count) characters)"); fflush(stdout)
        return verdict.passes ? 0 : 1
    }

    /// As on Windows (LiveAI.cs AskMethodScenarios, 5.4.11): made-up selections for which the assistant has to find the StatsDirect
    /// method that fits, or say that the layout or the program does not fit and give R (Iain, 20 December 2026: four selected
    /// columns of matched measurements were given the paired t test). Some go through StatsDirect's own questions first, as a
    /// user would. Each reply is kept, and judged here by what it names, as Windows judges it; the method markers a reply
    /// carries, which become its method buttons on the Mac, are reported beside the verdict. STATSDIRECT_LIVE_ONLY_METHODS
    /// narrows the set to names that contain its text.
    static func methodScenarios(_ v: Viewer,_ provider: AIProvider,_ folder: URL) async throws -> Int {
        let only = (ProcessInfo.processInfo.environment["STATSDIRECT_LIVE_ONLY_METHODS"] ?? "").lowercased().split(separator:",").map(String.init)
        var failed = 0, asked = 0
        // The assistants are given the methods on the menus: the menus must be there.
        guard v.worksheetAIMethods.count >= 100 else { throw Fault(errorDescription:"The method menus are not loaded.") }
        func cell(_ value: Any,_ col: Int,_ row: Int) -> [String:Any] {
            guard let number = value as? Double else { return ["col":col,"row":row,"text":String(describing:value),"kind":"text"] }
            let text = number == number.rounded() ? String(Int(number)) : String(number)
            return ["col":col,"row":row,"text":text,"kind":"number"]
        }
        func matches(_ text: String,_ pattern: String) -> Bool {
            text.range(of:"(?s)" + pattern,options:[.regularExpression,.caseInsensitive]) != nil
        }
        func answers(_ pane: WorksheetAIPane) -> Int {
            pane.conversationMessages.filter { $0["role"] == "assistant" && $0["local"] != "true" && $0["incomplete"] != "true" }.count
        }
        func scenario(_ name: String,_ columns: [(String,[Any])],_ range: String,guide: [String]? = nil,question: String = "",
                      must: [String],share: Bool = true,needsR: Bool = false,
                      follow: [String:String] = [:],say: String? = nil,card: [String]? = nil) async {
            if !only.isEmpty && !only.contains(where: { name.lowercased().contains($0) }) { return }
            asked += 1
            do {
                let book = v.newDocument(kind:"grid",title:"Made-up " + name,url:v.root.appendingPathComponent("Grid/index.html"))
                try await wait("the worksheet for " + name,seconds:30) {
                    guard !book.web.isLoading else { return false }
                    return (try? await book.web.evaluateJavaScript("!!window.statsDirectGrid")) as? Bool == true
                }
                var cells: [[String:Any]] = [], height = 1
                for (col,column) in columns.enumerated() {
                    cells.append(["col":col,"row":0,"text":column.0,"kind":"text"])
                    for (row,value) in column.1.enumerated() { cells.append(cell(value,col,row + 1)) }
                    height = max(height,column.1.count + 1)
                }
                _ = try await book.web.callAsyncJavaScript("""
                    await statsDirectGrid.loadWorkbook({name,sheets:[{name:'Sheet 1',rows:100,columns:8,headerRow:true,cells}]});
                    statsDirectGrid.selectCells({x:0,y:0,width,height});return true
                    """,arguments:["name":"Made-up " + name,"cells":cells,"width":columns.count,"height":height],in:nil,contentWorld:.page)
                v.tabs.selectTabViewItem(book.item); v.openWorksheetAI(book)
                guard let pane = v.worksheetAI else { throw Fault(errorDescription:"No worksheet pane") }
                try await wait("the pane for " + name,seconds:30) {
                    pane.visible && pane.workbookID == book.id && book.aiWorksheet?.label.contains(range) == true && !v.aiService.isCheckingAccount
                }
                guard pane.conversationMessages.isEmpty else { throw Fault(errorDescription:"The new worksheet's conversation is not new") }
                if pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
                if (pane.share.state == .on) != share { pane.share.performClick(nil) }
                if share, pane.confirm.state == .off { pane.confirm.performClick(nil) }
                try await wait("Send",seconds:20) { pane.sendButton.isEnabled && !pane.isBusy }
                let had = answers(pane)
                if let guide {
                    if let action = pane.helpChoose.action { NSApp.sendAction(action,to:pane.helpChoose.target,from:pane.helpChoose) }
                    for (dimension,choice) in zip(["goal","scale"],guide) {
                        try await wait("StatsDirect's own question about the " + dimension,seconds:20) {
                            !pane.isBusy && pane.clarification?.card.dimension == dimension && pane.guidanceFingerprint != nil
                        }
                        _ = await pane.answerClarification(choice,token:pane.guidanceToken)
                    }
                    // StatsDirect's card for two sets of measurements must not answer in the assistant's place.
                    var waited = 0
                    while waited < 40, answers(pane) == had, !pane.isBusy { try await Task.sleep(nanoseconds:100_000_000); waited += 1 }
                    if answers(pane) == had && !pane.isBusy {
                        let showed = pane.distribution.map { "the card for " + String(describing:$0.card.kind) } ?? "no card"
                        throw Fault(errorDescription:"Nothing was sent to the assistant: StatsDirect showed " + showed + ".")
                    }
                } else {
                    pane.input.string = question; pane.send()
                }
                try await wait("the " + name + " question to be answered",seconds:620) { !pane.isBusy }
                guard answers(pane) > had, let first = pane.conversationMessages.last?["text"] else {
                    throw Fault(errorDescription:"No reply. The pane says: \(note(pane))")
                }
                let here = folder.appendingPathComponent("method-" + name)
                try FileManager.default.createDirectory(at:here,withIntermediateDirectories:true)
                try first.write(to:here.appendingPathComponent("reply.md"),atomically:true,encoding:.utf8)
                // A reply that asks before it recommends is answered as a user would answer it: a question card by the scenario's
                // own answer to it (follow), a question in words by its sentence (say). The instructions tell the assistant to
                // ask where a missing detail could change the method, and once the scale and the design are known StatsDirect's
                // own card for two columns may answer on this Mac: its caution is then what is judged (card).
                var reply = first, steps: [String] = [], said = false
                func lacks(_ text: String) -> [String] { must.filter { !matches(text,$0) } }
                while steps.count < 5, !lacks(reply).isEmpty, pane.distribution == nil {
                    let before = answers(pane)
                    if let waiting = pane.clarification, waiting.card.reportID == nil {
                        let dimension = waiting.card.dimension
                        guard let choice = follow[dimension] else { steps.append(dimension + " card with no planned answer"); break }
                        // The card takes an answer once StatsDirect has read which selection it was asked about.
                        var taken = false
                        for _ in 0..<40 where !taken {
                            if pane.guidanceFingerprint != nil { taken = await pane.answerClarification(choice,token:pane.guidanceToken) }
                            if !taken { try await Task.sleep(nanoseconds:250_000_000) }
                        }
                        guard taken else { steps.append(dimension + "=" + choice + " not taken (" + note(pane) + ")"); break }
                        steps.append(dimension + "=" + choice)
                    } else if let say, !said {
                        said = true; steps.append("typed answer")
                        pane.input.string = say; pane.send()
                    } else { break }
                    try await Task.sleep(nanoseconds:400_000_000)
                    try await wait("the reply after " + (steps.last ?? "") + " for " + name,seconds:620) { !pane.isBusy }
                    if answers(pane) > before, let last = pane.conversationMessages.last?["text"] { reply = last }
                }
                if reply != first { try reply.write(to:here.appendingPathComponent("reply-final.md"),atomically:true,encoding:.utf8) }
                let shown = pane.distribution?.card
                let caution = shown.map { $0.feedback ?? $0.caution ?? "" } ?? ""
                if let shown { try (String(describing:shown.kind) + "\n" + caution).write(to:here.appendingPathComponent("card.txt"),atomically:true,encoding:.utf8) }
                let hasR = !ConversationRScript.blocks(reply).isEmpty
                var missing = lacks(reply)
                if let card, shown != nil, !missing.isEmpty { missing = card.filter { !matches(caution,$0) } }
                let passes = missing.isEmpty && (hasR || !needsR)
                if !passes { failed += 1 }
                var markers: [String] = [], rest = Substring(reply)
                while let found = rest.range(of:#"\[\[method:[A-Za-z0-9_-]+\]\]"#,options:.regularExpression) {
                    markers.append(String(rest[found].dropFirst(9).dropLast(2))); rest = rest[found.upperBound...]
                }
                var line = "LIVE METHOD \(name): " + (passes ? "passes" : "FAILS") + (steps.isEmpty ? "" : " after " + steps.joined(separator:", "))
                if !missing.isEmpty { line += ", names none of: " + missing.joined(separator:" ; ") }
                if needsR && !hasR { line += ", gives no R code" }
                line += " · R code " + (hasR ? "yes" : "no") + " · card " + (pane.distribution.map { String(describing:$0.card.kind) } ?? "none")
                line += " · markers " + (markers.isEmpty ? "none" : markers.joined(separator:", "))
                print(line + " · \(reply.count) characters"); fflush(stdout)
            } catch { failed += 1; print("LIVE FAULT method-\(name): \(error.localizedDescription)"); fflush(stdout) }
        }
        func N(_ values: Double...) -> [Any] { values }
        func T(_ values: String...) -> [Any] { values }
        let forAll = #"two[\s-]?way|randomi[sz]ed[\s-]blocks?|Friedman"#
        let layout = #"Split Combined Groups|group identifiers?"#
        let treatments: [(String,[Any])] = [
            ("Treatment 1",N(12.1,10.4,13.2,11.8,12.9,10.9,11.5,12.4)),("Treatment 2",N(13.0,11.1,13.9,12.7,13.1,11.8,12.0,13.3)),
            ("Treatment 3",N(14.2,11.9,15.1,13.0,14.4,12.1,12.8,14.0)),("Treatment 4",N(15.3,12.2,15.8,14.1,15.0,13.2,13.1,15.2))]
        let scores = N(41.5,38.2,44.1,39.9,42.6,40.3,47.8,49.2,45.5,51.0,46.9,48.4)
        let groups = N(1,1,1,1,1,1,2,2,2,2,2,2)
        // What a user with two separate groups of scores answers on StatsDirect's question cards.
        let twoGroups = ["scale":"interval","goal":"independent","design":"independent"]

        // His case: four columns of matched measurements, through StatsDirect's own questions.
        await scenario("four-matched",treatments,"A1:D9",guide:["within","interval"],must:[forAll])
        // The same with the workbook unshared: the assistant is told only that the selection is not two columns.
        await scenario("four-matched-unshared",treatments,"A1:D9",guide:["within","interval"],must:[forAll],share:false,
            say:"All four. They are four treatments, each measured on the same eight people.")
        // Unshared, the assistant cannot see that the two groups are in one column: it says which layout the method takes.
        await scenario("two-groups-unshared",[("Group",groups),("Score",N(5.1,6.3,5.8,6.9,5.5,6.1,7.2,6.8,7.9,8.1,7.4,6.6))],"A1:B13",
            question:"Which StatsDirect method compares the scores of my two separate groups?",
            must:[#"unpaired t|Mann-Whitney"#,#"column (of \w+ )?(for|per) each group|each group('s \w+)? in (its own|a separate|their own) column|(two|separate|own|different) columns?|one column (per|for each) group|group identifiers|Split Combined Groups"#],
            share:false,follow:twoGroups,card:[layout])
        await scenario("three-groups",[("Diet A",N(5.1,6.3,5.8,6.9,5.5,6.1)),("Diet B",N(7.2,6.8,7.9,8.1,7.4,6.6,7.7)),("Diet C",N(9.0,8.4,9.6,8.8,9.3))],
            "A1:C8",guide:["independent","interval"],must:[#"one[\s-]?way|Kruskal"#],say:"All three diets.")
        await scenario("three-matched-ordinal",[("Week 1",N(4,5,3,4,5,4,3,5)),("Week 2",N(3,4,3,3,4,3,2,4)),("Week 3",N(2,3,2,3,3,2,1,3))],
            "A1:C9",guide:["within","ordinal"],must:["Friedman"])
        await scenario("stacked-codes",[("Group",groups),("Score",scores)],"A1:B13",
            question:"These are scores for two separate groups of people. Which StatsDirect method should I use to compare the groups, and how do I run it on these data?",
            must:[layout],follow:twoGroups,card:[layout])
        await scenario("stacked-labels",[("Sex",T("m","m","m","m","m","m","f","f","f","f","f","f")),("Score",scores)],"A1:B13",
            question:"Which StatsDirect method should I use to compare the scores of the two sexes, and how do I run it on these data?",
            must:[layout],follow:twoGroups,card:[layout])
        await scenario("counts-table",[("Outcome",T("Improved","Same","Worse")),("Drug",N(24,10,6)),("Placebo",N(12,15,13))],"A1:C4",
            question:"Is the outcome associated with the treatment? Which StatsDirect method should I use for these data?",
            must:[#"\bR by C\b|\b2 by K\b"#],follow:["design":"independent","goal":"association","scale":"nominal"])
        await scenario("survival",[("Months",N(3,5,8,9,12,14,2,4,4,6,7,10)),("Died",N(1,1,0,1,0,0,1,1,1,0,1,1)),("Group",groups)],"A1:C13",
            question:"Which StatsDirect method compares survival between the two groups in these data?",must:[#"log[\s-]?rank"#])
        await scenario("two-predictors",[("Age",N(34,45,52,61,38,47,58,66,41,55)),("Weight",N(68,81,77,90,72,85,79,94,70,88)),
                                         ("Systolic",N(118,131,135,149,121,137,141,156,124,143))],"A1:C11",
            question:"How do age and weight together relate to systolic blood pressure? Which StatsDirect method should I use?",
            must:[#"multiple linear"#])
        await scenario("identifier-column",[("Id",N(1,2,3,4,5,6,7,8,9,10)),("Before",N(142,150,138,161,147,155,149,158,144,152)),
                                            ("After",N(135,146,137,150,141,149,148,147,139,145))],"A1:C11",
            question:"Did the measurement change from before to after? Which StatsDirect method should I use?",
            must:[#"paired t"#,#"identif|row numbers?|not (a )?measure|exclud|ignor|leav(e|ing) (it |the id )?out|select (only )?(just )?(the )?(two|before)|before and after columns"#],
            follow:["design":"paired","goal":"within","scale":"interval"],say:"Before and after are the same ten people.")
        await scenario("three-raters",[("Rater A",N(7.1,6.4,8.0,5.9,7.5,6.8,8.3,6.1)),("Rater B",N(7.4,6.1,8.2,6.3,7.2,7.0,8.0,6.4)),
                                       ("Rater C",N(6.9,6.6,7.8,6.0,7.7,6.5,8.5,5.8))],"A1:C9",
            question:"Do the three raters agree? Which StatsDirect method should I use?",must:[#"Continuous\s*\(Intraclass\)"#],
            follow:["scale":"interval","goal":"agreement"])
        // Matched yes or no answers on three occasions: the Help's page for two leads to McNemar; StatsDirect has Cochran Q.
        await scenario("three-matched-dichotomous",[("Visit 1",N(1,1,0,1,1,0,1,1,0,1)),("Visit 2",N(1,0,0,1,0,0,1,1,0,0)),("Visit 3",N(0,0,0,1,0,0,1,0,0,0))],
            "A1:C11",guide:["within","dichotomous"],must:["Cochran"])
        await scenario("one-sample",[("Systolic",N(128,135,119,142,131,126,138,133,124,129))],"A1:A11",
            question:"Is the mean of these readings different from 120? Which StatsDirect method should I use?",must:[#"single sample t"#])
        await scenario("no-native-method",[("Dose",N(1,1,1,2,2,2,3,3,3,4,4,4)),("Count",N(0,2,1,3,9,1,4,15,2,7,30,5))],"A1:B13",
            question:"I need a negative binomial regression of Count on Dose. Can StatsDirect do it, and if not, how do I do it?",
            must:["negative binomial"],needsR:true)
        print("LIVE METHODS \(provider.name): \(asked) selections, \(failed) failed"); fflush(stdout)
        return failed
    }

    /// The other assistants, and what the service can still see of a question that was stopped or is no longer shared.
    static func otherPanes(_ v: Viewer,_ provider: AIProvider,_ sheet: Document,_ pane: WorksheetAIPane,_ folder: URL) async throws -> Int {
        let here = folder.appendingPathComponent("panes"), recall = "What did my previous message in this conversation say? If you cannot see a previous message, reply only with the word NONE."
        try FileManager.default.createDirectory(at:here,withIntermediateDirectories:true)
        var failed = 0, asked = 0
        let onlyStop = ProcessInfo.processInfo.environment["STATSDIRECT_LIVE_PART"] == "stop"
        func expect(_ name: String,_ wanted: String,without unwanted: [String] = [],_ ask: () async throws -> String) async {
            asked += 1
            do {
                let reply = try await ask()
                try reply.write(to:here.appendingPathComponent("\(asked).txt"),atomically:true,encoding:.utf8)
                guard reply.contains(wanted), !unwanted.contains(where:{ reply.localizedCaseInsensitiveContains($0) }) else { throw Fault(errorDescription:"the reply was: " + reply.prefix(300)) }
                print("PASS: \(provider.name), \(name)")
            } catch { failed += 1; print("FAIL: \(provider.name), \(name): \(error.localizedDescription)") }
            fflush(stdout)
        }
        func worksheet(_ question: String) async throws -> String {
            try await wait("the worksheet's own pane",seconds:30) { v.active === sheet && pane.visible && pane.workbookID == sheet.id && pane.sendButton.isEnabled && !pane.isBusy }
            let shown = pane.conversationMessages.count
            pane.input.string = question; pane.send()
            try await wait("the reply",seconds:620) { !pane.isBusy }
            guard pane.conversationMessages.count > shown, let last = pane.conversationMessages.last, last["role"] == "assistant" else { throw Fault(errorDescription:"No reply. The pane says: \(note(pane))") }
            return last["text"] ?? ""
        }
        if !onlyStop { try await documents() }
        try await lessons()

        /// New conversation from the pane's More menu, as a person starts one. It turns sharing off, so sharing is turned on
        /// and confirmed again, as at the start.
        func newConversation() throws {
            func more(_ view: NSView) -> NSPopUpButton? {
                if view.identifier?.rawValue == "worksheet-ai-more", let button = view as? NSPopUpButton { return button }
                for child in view.subviews { if let button = more(child) { return button } }
                return nil
            }
            guard let menu = more(pane.view)?.menu, let index = menu.items.firstIndex(where:{ $0.title == "New conversation" }),
                  menu.items[index].isEnabled else { throw Fault(errorDescription:"New conversation is unavailable in More") }
            menu.performActionForItem(at:index)
            guard pane.conversationMessages.isEmpty else { throw Fault(errorDescription:"New conversation kept earlier messages") }
            if pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
            if pane.share.state == .off { pane.share.performClick(nil) }
            if pane.confirm.state == .off { pane.confirm.performClick(nil) }
        }

        func documents() async throws {
        v.tabs.selectTabViewItem(sheet.item); v.openWorksheetAI(sheet)
        if provider != .chatGPT {   // ChatGPT can read row 1 for itself; the others have only the selected cells
            // Asked in a new conversation, as on Windows: an answer earlier in the same conversation may already have said
            // which column it took for "After" (Copilot did in the 1.2.1 round), and then it rightly does not ask again.
            await expect("worksheet: without headings it asks which column is meant, in a new conversation","olumn") {
                try newConversation()
                let reply = try await worksheet("What is the largest value in the After column?")
                guard reply.contains("?") || reply.localizedCaseInsensitiveContains("which column") else { throw Fault(errorDescription:"it did not ask. The reply was: " + reply.prefix(300)) }
                return reply
            }
        }
        _ = try await sheet.web.evaluateJavaScript("(()=>{const b=document.querySelector('.worksheet-options input[type=checkbox]');if(!b.checked)b.click();return true})()")
        try await Task.sleep(nanoseconds:500_000_000)
        await expect("worksheet: a value that only the selected cells supply","371") { try await worksheet("What is the largest value in the After column? Reply with the number only.") }
        if pane.share.isHiddenOrHasHiddenAncestor { pane.sharingButton.performClick(nil) }
        if pane.share.state == .on { pane.share.performClick(nil) }
        await expect("worksheet: sharing turned off","OK") { try await worksheet("My favourite flower is the heliotrope. Reply only with the word OK.") }
        await expect("worksheet: with sharing off, each question goes alone","NONE",without:["heliotrope","371"]) { try await worksheet(recall) }

        let ai = v.scriptAI
        func document(_ question: String) async throws -> String {
            try await wait("the assistant",seconds:30) { !ai.isBusy && !v.aiService.isCheckingAccount && ai.sendButton.isEnabled }
            let shown = ai.conversation?.messages.count ?? 0
            ai.input.string = question; ai.send()
            try await wait("the reply",seconds:620) { !ai.isBusy }
            guard let messages = ai.conversation?.messages, messages.count > shown, let last = messages.last, last["role"] == "assistant" else { throw Fault(errorDescription:"No reply") }
            return last["text"] ?? ""
        }
        func share(_ doc: Document) {
            v.tabs.selectTabViewItem(doc.item); ai.open(doc)
            ai.shareScript.state = .on; ai.shareWorkbook.state = .off; ai.sharingChanged(); v.aiSharing.approve(); ai.updateConnection()
        }
        // A question stopped at once has not left the Mac: it goes back to its box and the next question does not bring it along.
        let plain = v.makeRScript(script:"# Made-up example\n",saved:true)
        v.tabs.selectTabViewItem(plain.item); ai.open(plain)
        ai.shareScript.state = .off; ai.shareWorkbook.state = .off; ai.sharingChanged()
        await expect("Script AI: a question stopped before it was sent stays here","NONE",without:["marigold"]) {
            try await wait("the assistant",seconds:30) { !ai.isBusy && !v.aiService.isCheckingAccount && ai.sendButton.isEnabled }
            ai.input.string = "My favourite flower is the marigold. Reply only with the word OK."; ai.send(); ai.stop()
            try await wait("Stop",seconds:30) { !ai.isBusy }
            guard ai.input.string.contains("marigold"), ai.conversation?.messages.isEmpty == true else { throw Fault(errorDescription:"The stopped question did not go back to its box") }
            return try await document(recall)
        }
        share(v.makeRScript(script:"x <- c(14, 27, 55)\nprint(sum(x) * 3)\n",saved:true))
        await expect("Script AI: what the script prints","288") { try await document("What number does this script print? Reply with the number only.") }
        let report = v.makeReport()
        v.appendReport(ReportEntry(id:UUID().uuidString,title:"Paired Student t test",operation:"TPaired",body:"<p>Mean of differences = 63.4172 (n = 9)</p>",record:nil),to:report)
        try await wait("the report",seconds:30) { (try? await report.web.evaluateJavaScript("document.body.innerText") as? String)?.contains("63.4172") == true }
        share(report)
        await expect("Report AI: a figure from the report","63.4172") { try await document("What is the mean of the differences in this report? Reply with the number only.") }
        ai.hide()
        }
        func lessons() async throws {
        v.openLearning()
        guard let learning = v.documents.first(where:{ $0.kind == "learn" }) else { throw Fault(errorDescription:"No Learning tab") }
        try await wait("Learning",seconds:30) { learning.learningRendererReady }
        func entries() -> [[String:Any]] { learning.learningState?["conversation"] as? [[String:Any]] ?? [] }
        func put(_ question: String,about source: String) async throws {
            learning.learningSourceID = source; v.refreshLearningWorkspace(learning)
            try await wait("Learning's connection",seconds:30) { learning.learningTask == nil && !v.aiService.isCheckingAccount }
            _ = try await v.learningJavaScript(learning,"({ok:(document.getElementById('question').value=\(v.jsString(question)),document.getElementById('send').click(),true)})")
        }
        func lesson(_ question: String) async throws -> String {
            let shown = entries().count
            try await put(question,about:"__none__")
            try await wait("Learning's reply",seconds:620) { learning.learningTask == nil && entries().count >= shown + 2 }
            guard let last = entries().last, last["role"] as? String == "assistant" else { throw Fault(errorDescription:"No reply") }
            return last["text"] as? String ?? ""
        }
        if !onlyStop { await expect("Learning, lessons only","9") { try await lesson("What is the median of 3, 9, 4, 28 and 11? Reply with the number only.") } }
        // A reply about the worksheet, stopped part-way or before it came, stays on this Mac once lessons only is chosen.
        await expect("Learning: a stopped reply about a worksheet stays here","NONE",without:["310","242","340","391","401","287"]) {
            v.aiSharing.approve([sheet.id])
            let shown = entries().count
            try await put("Go through my worksheet row by row, one row to a line: give both values and then two sentences about that pair.",about:sheet.id)
            try await wait("the question to be sent",seconds:60) { learning.learningTask != nil }
            // Stop as soon as the reply begins to show, or soon after sending where the service answers in one piece.
            let end = Date().addingTimeInterval(provider == .chatGPT ? 60 : 1)
            while learning.learningTask != nil && Date() < end {
                let page = try? await learning.web.evaluateJavaScript("document.body.innerText") as? String
                if page?.contains("310") == true { break }
                try await Task.sleep(nanoseconds:50_000_000)
            }
            let stopped = try await v.learningJavaScript(learning,"(()=>{const b=document.getElementById('stop');b?.click();return {ok:!!b}})()")
            try await wait("Stop",seconds:30) { learning.learningTask == nil && entries().count > shown }
            let kept = entries().last?["text"] as? String ?? ""
            guard (stopped as? [String:Any])?["ok"] as? Bool == true, kept.contains("Reply stopped") || entries().last?["role"] as? String == "user" else {
                throw Fault(errorDescription:"The reply finished before it could be stopped") }
            print("  stopped with \(kept.count) characters of the reply kept on this Mac"); fflush(stdout)
            return try await lesson("Which values from my worksheet can you see in this conversation? List them. If you cannot see any, reply only with the word NONE.")
        }
        }
        print("LIVE \(provider.name), other assistants: \(asked) checks, \(failed) failed")
        return failed
    }
    static func replies(_ pane: WorksheetAIPane) async throws -> Int {
        try await pane.transcript.web.evaluateJavaScript("document.querySelectorAll('article.assistant').length") as? Int ?? 0
    }
    static func note(_ pane: WorksheetAIPane) -> String {
        func find(_ view: NSView) -> NSTextField? {
            if view.identifier?.rawValue == "worksheet-ai-notice" { return view as? NSTextField }
            return view.subviews.lazy.compactMap(find).first
        }
        return find(pane.view)?.stringValue ?? ""
    }
    static func rscript(_ file: URL) async throws -> (Int32,String) {
        let process = Process(), log = file.deletingLastPathComponent().appendingPathComponent("r.log")
        FileManager.default.createFile(atPath:log.path,contents:nil)
        let handle = try FileHandle(forWritingTo:log)
        process.executableURL = URL(fileURLWithPath:ProcessInfo.processInfo.environment["RSCRIPT"] ?? "/usr/local/bin/Rscript")
        process.arguments = ["--vanilla",file.path]
        process.currentDirectoryURL = file.deletingLastPathComponent()
        process.standardOutput = handle; process.standardError = handle
        try process.run()
        let end = Date().addingTimeInterval(180)
        while process.isRunning && Date() < end { try await Task.sleep(nanoseconds:100_000_000) }
        if process.isRunning { process.terminate(); return (-1,"R did not finish in three minutes") }
        return (process.terminationStatus,(try? String(contentsOf:log,encoding:.utf8)) ?? "")
    }
}
