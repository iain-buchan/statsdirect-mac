import Cocoa
import WebKit

/// Asks the real ChatGPT, Claude or Microsoft Copilot for R about made-up figures, through the worksheet pane, opens each reply with Open in R
/// and runs that script in R. As on Windows (tests/Learning/LiveAI.cs). The person connects in AI Options: this driver never
/// enters or prints a key or an account. Requests are not kept. Replies and scripts go to STATSDIRECT_LIVE_RESULTS.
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
        let app = NSApplication.shared, environment = ProcessInfo.processInfo.environment
        app.setActivationPolicy(.regular)
        UserDefaults.standard.set(false,forKey:"automaticUpdateChecks")
        guard let name = environment["STATSDIRECT_LIVE_PROVIDER"], let provider = name == "claude" ? AIProvider.claude : name == "copilot" ? .copilot : name == "chatgpt" ? .chatGPT : nil,
              let results = environment["STATSDIRECT_LIVE_RESULTS"] else { print("FAIL: set STATSDIRECT_LIVE_PROVIDER and STATSDIRECT_LIVE_RESULTS"); exit(1) }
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
        var failed = 0
        for (i,question) in questions.enumerated() {
            let here = folder.appendingPathComponent(String(i + 1))
            try FileManager.default.createDirectory(at:here,withIntermediateDirectories:true)
            do {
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
        print("LIVE \(provider.name): \(questions.count) questions, \(failed) failed, \(http.split) replies with split brackets repaired")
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
