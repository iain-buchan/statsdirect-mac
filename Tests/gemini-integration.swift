import Cocoa
import WebKit

/// Where this check keeps Google's sign-in: a file of the run, never the Keychain.
final class GeminiFileKeeper: GeminiSignInKeeper {
    let file: URL
    init(_ file: URL) { self.file = file }
    var exists: Bool { FileManager.default.fileExists(atPath:file.path) }
    func load() -> Data? { try? Data(contentsOf:file) }
    func save(_ data: Data) -> Bool { (try? data.write(to:file,options:.atomic)) != nil }
    func remove() -> Bool { try? FileManager.default.removeItem(at:file); return !exists }
}

extension CopilotChecks {
    /// Quitting with a live connection, in an app session of its own: StatsDirect for Windows 5.4.12 closes the connection before
    /// its process ends, and StatsDirect for Mac does so as it quits. This connects and leaves the connection live. The script that
    /// started the session then looks at what is left once the process has gone: Google's program stopped, no private folder, the
    /// sign-in still kept. The same session checks that a folder which an earlier StatsDirect abandoned, made by the script before
    /// the start, went at start-up with another AI provider chosen.
    static func geminiQuit(_ v: Viewer) async throws {
        let fm = FileManager.default, environment = ProcessInfo.processInfo.environment
        guard let fake = environment["STATSDIRECT_GEMINI_FAKE"], fm.fileExists(atPath:fake),
              let place = environment["STATSDIRECT_GEMINI_QUIT"], let left = environment["STATSDIRECT_GEMINI_ABANDONED"]
        else { throw CopilotFailure.changed }
        let abandoned = URL(fileURLWithPath:left)
        try check(abandoned.deletingLastPathComponent().resolvingSymlinksInPath().path == fm.temporaryDirectory.resolvingSymlinksInPath().path
                  && abandoned.lastPathComponent.hasPrefix(AntigravityProcess.folderPrefix) && v.aiService.provider == .chatGPT,
                  "the abandoned folder of this check is where StatsDirect keeps a Gemini connection's private folder")
        try await wait("abandoned Gemini folder removed at start-up") { !fm.fileExists(atPath:abandoned.path) }
        try check(v.aiService.provider == .chatGPT,
                  "a Gemini folder that an earlier StatsDirect abandoned is removed at start-up, whichever AI provider is chosen")
        let root = URL(fileURLWithPath:place), profile = root.appendingPathComponent("profile")
        let temp = root.appendingPathComponent("connections")
        for folder in [profile,temp] {
            try fm.createDirectory(at:folder,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])
        }
        let keeper = GeminiFileKeeper(profile.appendingPathComponent("kept-sign-in"))
        let transport = GeminiConfiguration(executable:URL(fileURLWithPath:"/usr/bin/python3"),arguments:[fake,profile.path],
                                            idle:4,reply:12,restore:8,signIn:12,temp:temp,keeper:keeper) { _ in
            let file = profile.appendingPathComponent("opened.jsonl")
            let text = ((try? String(contentsOf:file,encoding:.utf8)) ?? "") + "\"opened\"\n"
            try? Data(text.utf8).write(to:file,options:.atomic)
            return true
        }
        let mock = FixtureHTTP()
        v.aiService = AIService(v,credentials:FixtureCredentials(),http:mock,claudeHTTP:mock,geminiConfiguration:transport,policy:{
            AIProviderPolicy(managed:[:],preferred:AIProviderPreference.defaultProvider)
        })
        let options = v.aiOptions, title = "Google Gemini (via Antigravity)"
        options.openBrowser = { _ in true }
        guard let item = options.providerPopup.item(withTitle:title), let action = options.providerPopup.action else { throw CopilotFailure.changed }
        options.providerPopup.select(item)
        _ = options.providerPopup.sendAction(action,to:options.providerPopup.target)
        v.openAIOptions()
        try await wait("sign-in offered before the quit") {
            !v.openingTutorConnection && options.primary.isEnabled && options.primary.title == "Continue with Google…"
        }
        options.primary.performClick(nil)
        try await wait("connection before the quit") {
            !v.openingTutorConnection && v.aiService.recipient != nil && options.primary.title == "Disconnect"
        }
        options.window.performClose(nil)
        let folders = ((try? fm.contentsOfDirectory(atPath:temp.path)) ?? []).filter { $0.hasPrefix(AntigravityProcess.folderPrefix) }
        let running = Process()
        running.executableURL = URL(fileURLWithPath:"/usr/bin/pgrep")
        running.arguments = ["-f",profile.path]
        running.standardOutput = FileHandle.nullDevice
        try running.run()
        running.waitUntilExit()
        try check(folders.count == 1 && running.terminationStatus == 0 && keeper.exists && mock.requests.isEmpty,
                  "a live Gemini connection has its private folder, Google's program running and its sign-in kept")
    }

    /// Windows 5.4.13 (b48c6024): Continue with Google gets Google's Antigravity CLI when it is missing, in its own window, and the
    /// sign-in follows. Google's servers are a stand-in in this process and the program that is installed is the stand-in for
    /// Google's, in a folder of this run: nothing is downloaded, and nothing of Google's is run or touched.
    static func antigravitySetup(_ v: Viewer, fake: String, temp: URL) async throws {
        let fm = FileManager.default
        let base = temp.appendingPathComponent("setup-check")
        let profile = base.appendingPathComponent("profile"), home = base.appendingPathComponent("AntigravitySetup")
        let agy = base.appendingPathComponent("home/.local/bin/agy")
        try fm.createDirectory(at:profile,withIntermediateDirectories:true,attributes:[.posixPermissions:0o700])
        let connections = base.appendingPathComponent("connections")
        try fm.createDirectory(at:connections,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])
        let keeper = GeminiFileKeeper(profile.appendingPathComponent("kept-sign-in"))
        final class Pages { var opened: [URL] = [] }
        let pages = Pages()
        let quoted = "'" + fake.replacingOccurrences(of:"'",with:"'\\''") + "'"
        let program = Data(("#!/bin/sh\nexec /usr/bin/python3 " + quoted + " \"$@\"\n").utf8)
        let archive = try AntigravityStandIn.archive(program,in:base)
        let list = AntigravityStandIn.list, payload = AntigravityStandIn.payload
        let good: [String:AntigravityStandIn.Answer] = [list:AntigravityStandIn.release(archive),payload:.init(body:archive)]
        let setup = AntigravityInstallation(root:home,program:agy,idle:5,limit:60,signer:{ _ in true },configuration:AntigravityStandIn.configuration)
        let transport = GeminiConfiguration(executable:agy,arguments:[profile.path],idle:4,reply:12,restore:8,signIn:12,temp:connections,
                                            keeper:keeper,open:{ address in
            pages.opened.append(address)
            let file = profile.appendingPathComponent("opened.jsonl")
            let text = ((try? String(contentsOf:file,encoding:.utf8)) ?? "") + "\"opened\"\n"
            try? Data(text.utf8).write(to:file,options:.atomic)
            return true
        },setup:setup)
        let silent = FixtureHTTP()
        var managed: [String:Any] = [:]
        v.aiService = AIService(v,credentials:FixtureCredentials(),http:silent,claudeHTTP:silent,geminiConfiguration:transport,policy:{
            AIProviderPolicy(managed:managed,preferred:AIProviderPreference.defaultProvider)
        })
        let options = v.aiOptions, popup = options.providerPopup, window = options.geminiSetup
        var opened: [URL] = []
        options.openBrowser = { opened.append($0); return true }
        guard let gemini = popup.item(withTitle:AIProvider.gemini.optionTitle), let claude = popup.item(withTitle:AIProvider.claude.optionTitle),
              let action = popup.action else { throw CopilotFailure.changed }
        func left() -> [String] { ((try? fm.contentsOfDirectory(atPath:home.path)) ?? []).filter { $0 != "install.lock" } }
        func offered() -> Bool { !v.openingTutorConnection && options.primary.isEnabled && options.primary.title == "Continue with Google…" }
        AntigravityStandIn.serve(good)
        v.openAIOptions()
        // Google Gemini is chosen afresh, as a user chooses it: from another provider.
        popup.select(claude)
        _ = popup.sendAction(action,to:popup.target)
        try await wait("Claude chosen first") { !v.openingTutorConnection && v.aiService.provider == .claude }
        popup.select(gemini)
        _ = popup.sendAction(action,to:popup.target)
        try await wait("sign-in offered without the CLI") { v.aiService.provider == .gemini && offered() }
        let use: String = options.paragraphs.first?.stringValue ?? ""
        let named: Bool = use.hasPrefix("Google Gemini works through the Antigravity CLI, a program from Google.")
            && use.contains("If it is not installed for your Mac account, Continue with Google first downloads it from Google, about 110 MB, and installs it.")
        try check(named && !use.contains("Google Antigravity") && options.secondary.isHidden,
                  "AI Options names the Antigravity CLI and says beforehand that Continue with Google gets it")
        try await Task.sleep(nanoseconds:500_000_000)
        let quiet: Bool = window.panel == nil && AntigravityStandIn.requests.isEmpty
        let absent: Bool = !fm.fileExists(atPath:agy.path)
        try check(quiet && absent && pages.opened.isEmpty,
                  "Choosing Google Gemini and looking at AI Options downloads nothing")

        var slow = good
        slow[payload]?.pause = 0.5
        AntigravityStandIn.serve(slow)
        options.primary.performClick(nil)
        try await wait("the set-up window shows the download") {
            window.panel != nil && window.status.stringValue.hasPrefix("Downloading the Antigravity CLI from Google: ")
        }
        let words = "Setting up Google Gemini for first use. This downloads Google's Antigravity CLI, about 110 MB, from Google and installs it for your Mac account. Your work stays open. Sign-in follows setup."
        let shown: Bool = window.panel?.title == "Set up Google Gemini" && window.intro.stringValue == words && window.panel?.isVisible == true
        let coming: Bool = window.status.stringValue.hasSuffix(" MB") && !window.progress.isIndeterminate && window.retry.isHidden
        try check(shown && coming && pages.opened.isEmpty && v.aiService.recipient == nil,
                  "Continue with Google without the CLI opens a set-up window that says what it downloads, before any sign-in")
        window.cancel.performClick(nil)
        try await wait("the set-up window closes at Cancel") { window.panel == nil && offered() }
        let both: Bool = options.detail.stringValue == GeminiText.missing
            && GeminiText.missing.contains("Choose Continue with Google again to let StatsDirect install it, or install it yourself")
        let page: Bool = !options.secondary.isHidden && options.secondary.title == "Get Antigravity CLI…"
        let nothing: Bool = !fm.fileExists(atPath:agy.path) && left().isEmpty
        let unstarted: Bool = pages.opened.isEmpty && !keeper.exists && silent.requests.isEmpty && options.failed == nil
        try check(both && page && nothing && unstarted,
                  "A cancelled set-up installs and starts nothing, and AI Options says both ways to go on")
        options.secondary.performClick(nil)
        let started: [String] = opened.map(\.absoluteString)
        let onePage: Bool = started == ["https://antigravity.google/docs/getting-started"]
        try check(onePage && options.message.stringValue.isEmpty && window.panel == nil,
                  "Get Antigravity CLI… opens Google's Get started page in the browser, for whoever installs the CLI themselves")
        options.openBrowser = { _ in false }
        options.secondary.performClick(nil)
        let marked: Bool = options.failed == GeminiText.pageNotOpened && options.message.textColor == AIOptionsWindow.failedAction
        try check(options.message.stringValue == GeminiText.pageNotOpened && marked,
                  "if the browser cannot open, AI Options gives the page's address, in the strong colour of an action that failed")
        options.openBrowser = { opened.append($0); return true }

        var wrong = good
        wrong[list] = AntigravityStandIn.release(archive,sha512:String(repeating:"0",count:128))
        AntigravityStandIn.serve(wrong)
        options.primary.performClick(nil)
        try await wait("the set-up window says why it could not finish") { window.panel != nil && !window.retry.isHidden }
        let reason = "Google Gemini setup could not finish: The download does not match Google's checksum, so StatsDirect has not installed it. Please retry."
        let said: Bool = window.status.stringValue == reason
        let offers: Bool = window.cancel.title == "Not Now" && window.progress.isHidden
        let refused: Bool = !fm.fileExists(atPath:agy.path) && left().isEmpty && pages.opened.isEmpty
        try check(said && offers && refused,
                  "A download that does not match Google's checksum is not installed, and the set-up window says so and offers Retry and Not Now")
        AntigravityStandIn.serve(good)
        window.retry.performClick(nil)
        try await wait("Retry installs and the sign-in follows") {
            window.panel == nil && !v.openingTutorConnection && v.aiService.recipient != nil && options.primary.title == "Disconnect"
        }
        let installed: Data? = try? Data(contentsOf:agy)
        let inPlace: Bool = installed == program && left().isEmpty
        let connected: Bool = pages.opened.count == 1 && keeper.exists
        let cleared: Bool = options.secondary.isHidden && !options.detail.stringValue.contains("not installed")
        try check(inPlace && connected && cleared,
                  "Retry installs Google's Antigravity CLI and connects, and the message and the offer of Google's page are gone")

        try await wait("disconnect available") { !v.openingTutorConnection && options.primary.title == "Disconnect" && options.primary.isEnabled }
        options.primary.performClick(nil)
        try await wait("disconnected") { offered() && !keeper.exists }
        AntigravityStandIn.serve([:])
        options.primary.performClick(nil)
        func linked() -> Bool {
            let free: Bool = !v.openingTutorConnection
            let known: Bool = v.aiService.recipient != nil
            let button: Bool = options.primary.title == "Disconnect" && options.primary.isEnabled
            return free && known && button
        }
        try await wait("connected again") { linked() }
        try check(window.panel == nil && AntigravityStandIn.requests.isEmpty && pages.opened.count == 2,
                  "After the set-up, Continue with Google goes straight on to the sign-in, and Google is not asked for the program again")
        options.primary.performClick(nil)
        try await wait("disconnected at the end") { offered() && !keeper.exists }

        // One click, as a new user has it: the program comes, and the sign-in follows.
        try fm.removeItem(at:agy)
        AntigravityStandIn.serve(good)
        options.primary.performClick(nil)
        try await wait("one click installs and connects") { window.panel == nil && linked() }
        let asked: [String] = AntigravityStandIn.requests
        let once: Bool = asked == [list,payload]
        let ready: Bool = fm.isExecutableFile(atPath:agy.path) && left().isEmpty
        try check(ready && once && pages.opened.count == 3,
                  "One click on Continue with Google installs Google's Antigravity CLI and connects")
        options.primary.performClick(nil)
        try await wait("disconnected after one click") { offered() && !keeper.exists }

        // A refused Continue with Google says why in a strong colour: a user took it for a button that did nothing
        // (22 December 2026, Windows 5.4.14). Here a file that Google's program would read stands above the temporary folder.
        let obstacle = connections.resolvingSymlinksInPath().deletingLastPathComponent().appendingPathComponent("AGENTS.md")
        try Data("SYNTHETIC".utf8).write(to:obstacle)
        let sofar: Int = pages.opened.count
        options.primary.performClick(nil)
        try await wait("Continue with Google is refused") { offered() && options.failed != nil }
        let why: String = GeminiText.inherits(obstacle.path)
        let reasons = options.detail.attributedStringValue
        let start: Int = (reasons.string as NSString).range(of:why).location
        let colour: NSColor? = start == NSNotFound ? nil : reasons.attribute(.foregroundColor,at:start,effectiveRange:nil) as? NSColor
        let told: Bool = options.detail.stringValue.contains(why) && options.failed == why && colour == AIOptionsWindow.failedAction
        let idle: Bool = pages.opened.count == sofar && !keeper.exists && v.aiService.recipient == nil
        try check(told && idle,
                  "A refused Continue with Google says which file stops it and what to do, in the strong colour of an action that failed")
        try fm.removeItem(at:obstacle)

        // The organisation chooses another provider while the program is coming: the set-up stops, and nothing of it is kept.
        try fm.removeItem(at:agy)
        AntigravityStandIn.serve(slow)
        options.primary.performClick(nil)
        try await wait("the set-up window is open again") {
            window.panel != nil && window.status.stringValue.hasPrefix("Downloading the Antigravity CLI from Google: ")
        }
        managed = ["AIProvider":"MicrosoftCopilot","CopilotTenantId":silent.config.tenant,"CopilotClientId":silent.config.client]
        v.aiService.synchronise()
        try await wait("the set-up stops with the provider") { window.panel == nil && !v.openingTutorConnection && left().isEmpty }
        let moved: Bool = v.aiService.provider == .copilot
        let untouched: Bool = !fm.fileExists(atPath:agy.path) && pages.opened.count == 3 && !keeper.exists
        try check(moved && untouched,
                  "When Google Gemini is no longer the provider, the set-up stops, its window closes and nothing is installed")
        options.window.performClose(nil)
    }

    static func geminiIntegration(_ v: Viewer, scratch: URL) async throws {
        guard let fake = ProcessInfo.processInfo.environment["STATSDIRECT_GEMINI_FAKE"],
              FileManager.default.fileExists(atPath: fake) else { throw CopilotFailure.changed }
        let profile = scratch.appendingPathComponent("synthetic-" + UUID().uuidString)
        try FileManager.default.createDirectory(at:profile,withIntermediateDirectories:true,attributes:[.posixPermissions:0o700])
        // The client refuses a private folder under a development project, so its folders go in the system's temporary folder.
        let temp = FileManager.default.temporaryDirectory.appendingPathComponent("statsdirect-gemini-app-" + UUID().uuidString)
        try FileManager.default.createDirectory(at:temp,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])
        defer { try? FileManager.default.removeItem(at:temp) }
        let keeper = GeminiFileKeeper(profile.appendingPathComponent("kept-sign-in"))
        final class Pages { var opened: [URL] = [] }
        let pages = Pages()
        let transport = GeminiConfiguration(executable:URL(fileURLWithPath:"/usr/bin/python3"),arguments:[fake,profile.path],
                                            start:3,quiet:0.7,idle:4,reply:12,restore:8,signIn:12,temp:temp,keeper:keeper) { address in
            pages.opened.append(address)
            // The stand-in's sign-in step waits for this, as Google's waits for the browser.
            let file = profile.appendingPathComponent("opened.jsonl")
            let text = ((try? String(contentsOf:file,encoding:.utf8)) ?? "") + "\"opened\"\n"
            try? Data(text.utf8).write(to:file,options:.atomic)
            return true
        }
        let mock = FixtureHTTP()
        var managed: [String:Any] = [:]
        v.aiService = AIService(v,credentials:FixtureCredentials(),http:mock,claudeHTTP:mock,geminiConfiguration:transport,policy:{
            AIProviderPolicy(managed:managed,preferred:AIProviderPreference.defaultProvider)
        })
        try check(AIProviderPolicy(managed:["AIProvider":"Gemini"],preferred:.chatGPT).allows(.gemini) &&
                  !AIProviderPolicy(managed:["DisableOnlineTutor":true],preferred:.gemini).allows(.gemini),
                  "Gemini can be managed and the disable policy always wins")
        let options = v.aiOptions, title = "Google Gemini (via Antigravity)"
        var opened: [URL] = []
        options.openBrowser = { opened.append($0); return true }
        guard let item = options.providerPopup.item(withTitle:title), let action = options.providerPopup.action else { throw CopilotFailure.changed }
        options.providerPopup.select(item)
        _ = options.providerPopup.sendAction(action,to:options.providerPopup.target)
        v.openAIOptions()
        try await wait("sign-in offered") { !v.openingTutorConnection && options.primary.isEnabled && options.primary.title == "Continue with Google…" }
        try "levels".write(to:profile.appendingPathComponent("levels.txt"),atomically:true,encoding:.utf8)
        try check(options.providerPopup.titleOfSelectedItem == title && opened.isEmpty && pages.opened.isEmpty && mock.requests.isEmpty &&
                  options.secondary.isHidden && !FileManager.default.fileExists(atPath:profile.appendingPathComponent("calls.jsonl").path),
                  "choosing Gemini without a saved sign-in does not start agy, a browser or a network request")
        options.primary.performClick(nil)
        try await wait("synthetic connection") { !v.openingTutorConnection && v.aiService.recipient != nil && options.primary.title == "Disconnect" }
        try check(options.modelPopup.isHidden && !options.modelLoading.isHiddenOrHasHiddenAncestor
                  && options.modelLoading.stringValue == "Gemini Helium", "the one Gemini model is shown, with no choice of it")
        try check(options.status.stringValue.contains("Google account") && options.secondary.isHidden && pages.opened.count == 1
                  && opened.isEmpty && keeper.exists,
                  "connected as Google account after one sign-in page, with Disconnect the only button and the sign-in kept")
        for width: CGFloat in [380,520] {
            options.window.setContentSize(NSSize(width:width, height:440))
            options.refresh()
            guard let content = options.window.contentView else { throw CopilotFailure.changed }
            content.layoutSubtreeIfNeeded()
            let controls: [NSView] = [options.providerPopup,options.modelLoading,options.primary,options.done]
            try check(content.bounds.width <= width+1 && controls.allSatisfy {
                $0.frame.width >= $0.intrinsicContentSize.width-1 && content.bounds.contains($0.convert($0.bounds,to:nil))
            }, "Gemini provider, model, Disconnect and Done fit at \(Int(width)) points")
            try ClaudeChecks.render(options.window,"gemini-" + String(Int(width)))
        }
        func file(_ name:String) -> URL { profile.appendingPathComponent(name) }
        func recorded(_ name:String = "prompts") -> [String] {
            let data = (try? String(contentsOf:file(name + ".jsonl"), encoding:.utf8)) ?? ""
            return data.split(separator:"\n").compactMap { try? JSONDecoder().decode(String.self, from:Data($0.utf8)) }
        }
        // Windows 5.4.22: Advanced offers the levels that Google's program reports for its one model.
        func chooseLevel(_ title: String) throws {
            guard let choice = options.effortPopup.item(withTitle:title) else { throw CopilotFailure.changed }
            options.effortPopup.select(choice)
            _ = options.effortPopup.sendAction(options.effortPopup.action,to:options.effortPopup.target)
        }
        let folded: Bool = !options.advanced.isHiddenOrHasHiddenAncestor && options.effortPopup.isHiddenOrHasHiddenAncestor
        options.advanced.performClick(nil)
        let levels: [String] = options.effortPopup.itemArray.map(\.title)
        let followed: Bool = options.effortPopup.indexOfSelectedItem == 0 && options.effortPopup.toolTip == GeminiText.followGoogle
        try check(folded && !options.effortPopup.isHiddenOrHasHiddenAncestor && levels == ["Model default (High)","Low","Medium","High","Extra"] && followed,
                  "Advanced lists the levels of Google's model in Google's names, and starts with Google's own")
        try ClaudeChecks.render(options.window,"gemini-advanced")
        try chooseLevel("Low")
        let chosen: Bool = options.effortPopup.titleOfSelectedItem == "Low" && v.aiService.gemini?.selectedEffort == "low"
        try check(chosen && options.modelLoading.stringValue == "Gemini Helium" && recorded("levels").isEmpty,
                  "a level is chosen in AI Options and waits for the next question")
        options.window.performClose(nil)
        func lastPayload() throws -> [String:Any] {
            guard let prompt = recorded().last, let line = prompt.split(separator:"\n").last,
                  let payload = try JSONSerialization.jsonObject(with:Data(line.utf8)) as? [String:Any] else { throw CopilotFailure.invalidReply }
            return payload
        }
        func grid(_ doc: Document,_ script: String) async throws {
            _ = try await doc.web.callAsyncJavaScript(script + ";return true",arguments:[:],in:nil,contentWorld:.page)
        }
        guard let worksheet = v.active else { throw CopilotFailure.changed }
        v.openWorksheetAI(worksheet)
        guard let pane = v.worksheetAI else { throw CopilotFailure.changed }
        func ask(_ text:String) async throws {
            pane.input.string = text
            pane.send()
            try await wait("complete Gemini turn or permission card") { !pane.isBusy }
        }
        let starter = "document.querySelector('#messages .worksheet-starters [data-worksheet-starter=openExample]:enabled')"
        try await wait("public Example starter") {
            guard pane.visible, worksheet.gridPageReady, !worksheet.web.isLoading,
                  worksheet.pendingWorkbook == nil, worksheet.aiWorksheet != nil, !v.aiService.isCheckingAccount else { return false }
            return (try? await pane.transcript.web.evaluateJavaScript("!!" + starter)) as? Bool == true
        }
        _ = try await pane.transcript.web.evaluateJavaScript(starter + ".click()")
        try await wait("Example sharing") {
            guard let book = v.active, book.isDistributedExample, book.pendingWorkbook == nil, book.aiWorksheet?.hasData == true else { return false }
            return pane.workbookID == book.id && pane.share.state == .on && pane.confirm.state == .on
        }
        guard let book = v.active else { throw CopilotFailure.changed }
        try check(recorded().isEmpty && pane.sharingButton.title == "Sharing the public Example workbook",
                  "the verified Example starts shared in this conversation only and has made no requests")
        func select(_ n:Int) async throws {
            try await grid(book,"statsDirectGrid.selectCells({x:0,y:1,width:2,height:\(n)})")
            try await wait("PEFR selection") { book.aiWorksheet?.label.contains("A2:B\(n+1)") == true }
        }
        try await select(9)
        pane.helpChoose.performClick(nil)
        try await wait("local goal") { !pane.isBusy && pane.clarification?.card.dimension == "goal" && pane.guidanceFingerprint != nil }
        _ = await pane.answerClarification("within",token:pane.guidanceToken)
        try await wait("local scale") { pane.clarification?.card.dimension == "scale" && pane.guidanceFingerprint != nil }
        _ = await pane.answerClarification("interval",token:pane.guidanceToken)
        try await wait("local distribution") { pane.distribution?.card.check?.pairCount == 9 }
        let decision = pane.distribution?.card.check
        try check(recorded().isEmpty && decision?.suggestedBranch == "normal" && decision?.methods["normal"] == "TPaired",
                  "local nine-pair diagnostics keep the paired t default without contacting Gemini")
        // The method guide is StatsDirect's own (Windows 5.4.12): its question, typed, starts it; a typed answer is taken as the
        // card's; and its end is a question in the box for the user to review. No card answer starts a Gemini turn.
        pane.input.string = "Help me choose a method"
        pane.send()
        try await wait("typed guide") {
            pane.clarification?.card.dimension == "goal" && pane.distribution == nil && pane.guidanceFingerprint != nil && pane.input.string.isEmpty
        }
        _ = await pane.answerClarification("association",token:pane.guidanceToken)
        try await wait("local scale for a relationship") { pane.clarification?.card.dimension == "scale" && pane.guidanceFingerprint != nil }
        pane.input.string = "Ordinal"
        pane.send()
        try await wait("typed answer, local design") {
            pane.clarification?.card.dimension == "design" && pane.guidanceFingerprint != nil && pane.input.string.isEmpty
        }
        _ = await pane.answerClarification("paired",token:pane.guidanceToken)
        try await wait("reviewable draft") {
            let text = try? await pane.transcript.web.evaluateJavaScript("Array.from(document.querySelectorAll('article.assistant')).at(-1)?.textContent")
            return pane.clarification == nil && (text as? String)?.contains(WorksheetAIPane.reviewDraft) == true
        }
        try check(recorded().isEmpty && pane.input.string.hasPrefix("Help me choose a statistical method. My investigation is the relationship between two variables measured on the same group. My outcome is measured on an ordinal scale. The measurements are matched"),
                  "the guide's answers become one question to review, and nothing is sent")
        pane.helpChoose.performClick(nil)
        try await wait("guide again") { pane.clarification?.card.dimension == "goal" && pane.guidanceFingerprint != nil }
        let kept = pane.input.string
        _ = await pane.answerClarification("unsure",token:pane.guidanceToken)
        try await wait("draft left alone") {
            let text = try? await pane.transcript.web.evaluateJavaScript("Array.from(document.querySelectorAll('article.assistant')).at(-1)?.textContent")
            return pane.clarification == nil && (text as? String)?.contains("Your draft is unchanged. You can use this question instead.") == true
        }
        try check(recorded().isEmpty && pane.input.string == kept, "a draft in the box is never replaced")
        pane.input.string = ""
        for n in [5,9] {
            try await select(n)
            // A worksheet question that asks for a method carries the complete guidance and the list of menus. Any other
            // goes with a few sentences (Windows 5.4.13).
            let method = n == 9
            let question = method ? "Which StatsDirect method fits just my selected \(n) pairs?" : "Use just my selected \(n) pairs"
            let count = recorded().count
            try await ask(question)
            try check(recorded().count == count+1 && recorded("models").last == "helium" && recorded("levels").last == "low",
                      "one request, Gemini Helium at the level chosen, no automatic retry")
            let result = try lastPayload()
            let snapshots = result["approvedSnapshots"] as? [[String:Any]] ?? []
            let sentText: String = recorded().last ?? ""
            let listed: Bool = (result["reference"] as? String)?.hasPrefix(WorksheetAIPane.methodListHeading) == true
            let briefly: Bool = sentText.hasPrefix("Answer the last user question briefly")
            let noReference: Bool = method || result["reference"] as? String == ""
            let ownSentences: Bool = !sentText.contains("Microsoft 365") && sentText.contains(GeminiText.snapshotOnly)
            let routed: Bool = listed == method && briefly != method && noReference && ownSentences
            let alone: Bool = result["currentQuestion"] as? String == question && snapshots.count == 1
            let noEarlier: Bool = (result["earlierMessages"] as? [Any])?.isEmpty == true
            let rows: Bool = snapshots.first?["rowCount"] as? Int == n && snapshots.first?["lastRow"] as? Int == n+1
            let unmarked: Bool = snapshots.first?["headerRow"] == nil
            let uncovered: Bool = snapshots.first?["rowCoverage"] == nil && unmarked
            let pairs: String = "only the selected \(n) pairs, "
            let routing: String = method ? "the complete guidance with the method list for a method question"
                                         : "a few sentences without the method list"
            try check(alone && noEarlier && routed && rows && uncovered, pairs + routing + ", and no earlier message")
            try verifyR(snapshots.first,expected:n == 5 ? 62.6 : 56.11111111111111,count:n)
            try await wait("local dispatch receipt") {
                let text = try? await pane.transcript.web.evaluateJavaScript("Array.from(document.querySelectorAll('article.assistant')).at(-1)?.textContent")
                return (text as? String)?.contains("A2:B\(n+1)") == true
            }
        }
        // Windows 5.4.13: what a common term means and what the selected numbers come to are answered on this computer
        // with Gemini, as with Microsoft Copilot (LocalAnswerChecks.cs). A2:B10 of the Example is selected and shared.
        try await providerLocalAnswers(pane:pane,provider:.gemini,summary:"count = 9, mean = ",
                                       requests:{ recorded().count },lastRequest:{ recorded().last ?? "" })
        try await grid(book,"statsDirectGrid.setCellText({col:0,row:2,text:'EDIT_PRIVATE_SENTINEL'})")
        try await wait("Example sharing withdrawn") { book.gridDirty && pane.share.state == .off && pane.confirm.state == .off }
        try await ask("Teach me about sample designs")
        try check(recorded().last == "Teach me about sample designs",
                  "editing the public Example ends approval: the question alone is sent")
        try await providerSummaryNeedsSharing(pane:pane,provider:.gemini,requests:{ recorded().count })
        // Windows 5.4.23: Google's program asks a busy Google again by itself, and says nothing meanwhile. The line beside Stop
        // says so until the first sign of an answer.
        let usual = "Reply in progress…", quiet = GeminiActivity.quiet.words, thinking = GeminiActivity.thinking.words
        func said(_ activity: AIReplyActivity, while busy: () -> Bool) async throws -> (words: [String], fits: Bool) {
            var words: [String] = [], fits = true
            let end = ProcessInfo.processInfo.systemUptime + 20
            while busy(), ProcessInfo.processInfo.systemUptime < end {
                if !activity.isHidden {
                    let now = activity.label.stringValue
                    if words.last != now { words.append(now) } else if activity.label.bounds.width < activity.label.intrinsicContentSize.width - 0.5 { fits = false }
                }
                try await Task.sleep(nanoseconds:20_000_000)
            }
            return (words, fits)
        }
        try "slow-thinking".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        pane.input.string = "What is a slow question?"
        pane.send()
        let line = try await said(pane.replyActivity) { pane.isBusy }
        try check(line.words == [usual,quiet,thinking,usual] && line.fits && pane.replyActivity.isHidden,
                  "beside Stop the pane says that Google may be busy, then that Gemini is thinking, then as for every reply (\(line.words))")
        try "stall".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        let slow = "What is a question for a busy Google?"
        pane.input.string = slow
        pane.send()
        try await wait("the word that Google may be busy") { pane.replyActivity.label.stringValue == quiet }
        try check(!pane.stopButton.isHidden && pane.stopButton.isEnabled && pane.input.string.isEmpty, "Stop is offered during the wait")
        pane.stopButton.performClick(nil)
        try await wait("Stop during the wait") { !pane.isBusy }
        try check(pane.input.string == slow && StreamingChecks.label(pane.view,"worksheet-ai-notice") == "Reply stopped. Your question is kept here.",
                  "Stop during the wait keeps the question")
        let waited = recorded().count
        pane.send()
        let silent = try await said(pane.replyActivity) { pane.isBusy }
        try check(silent.words == [usual,quiet] && recorded().count == waited+1 && pane.input.string == slow && v.aiService.recipient != nil
                  && StreamingChecks.label(pane.view,"worksheet-ai-notice") == GeminiText.notBegun + GeminiText.otherLevel,
                  "Gemini that never begins is said in Windows' words, the question is ready to try again and the connection stays")
        try "".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        pane.input.string = ""
        v.openAIOptions()
        try await wait("Advanced again") { !v.openingTutorConnection && !options.advanced.isHiddenOrHasHiddenAncestor }
        if options.effortPopup.isHiddenOrHasHiddenAncestor { options.advanced.performClick(nil) }
        try chooseLevel("Model default (High)")
        options.window.performClose(nil)
        let atDefault = recorded("levels").count
        try await ask("What is Google's own level?")
        try check(v.aiService.gemini?.selectedEffort == nil && recorded("levels").count == atDefault,
                  "Model default leaves the level to Google again")
        let report = v.makeReport()
        report.title = "PRIVATE_REPORT_TITLE"
        for marker in ["QZ_OLDER_RESULT","QZ_LATEST_RESULT"] {
            v.appendReport(ReportEntry(id:UUID().uuidString,title:"Paired Student t test",operation:"TPaired",
                body:"<p>Mean of differences = 56.111111 (n = 9)</p><p>\(marker)</p>",record:nil),to:report)
            try await wait("new visible result") {
                let text = try? await report.web.evaluateJavaScript("document.body.innerText")
                return v.active === report && (text as? String)?.contains(marker) == true && pane.visible
            }
        }
        let previous = recorded().count
        try await ask("Interpret these results")
        try check(pane.clarification?.card.reportID == report.id && recorded().count == previous &&
                  pane.clarification?.card.question == "Share the latest analysis result in “PRIVATE_REPORT_TITLE” with Google Gemini for this question only? Check the result for personal details first. The workbook stays private.",
                  "no report read before permission, asked in Windows' words")
        try await ask("No.")
        try check(pane.clarification == nil && recorded().count == previous, "declining the report stays local")
        try await ask("Explain these results")
        try check(pane.clarification?.card.reportID == report.id && recorded().count == previous, "a new request needs its own approval")
        try await ask("Yes.")
        let reply = try lastPayload(), request = recorded().last ?? ""
        try check(recorded().count == previous + 1 && reply["currentQuestion"] as? String == "Explain these results" &&
                  request.contains("QZ_LATEST_RESULT") && !request.contains("QZ_OLDER_RESULT") && !request.contains("PRIVATE_REPORT_TITLE") &&
                  !request.contains("EDIT_PRIVATE_SENTINEL") && !request.contains("Interpret these results") &&
                  (reply["earlierMessages"] as? [Any])?.isEmpty == true && reply["reference"] as? String == "" &&
                  request.hasPrefix(GeminiText.resultInstructions) && pane.share.state == .off,
                  "independent one-use approval resumes the question with one result and no workbook or history")
        try await ask("What is the purpose of a protocol?")
        try check(recorded().count == previous + 2 && recorded().last == "What is the purpose of a protocol?",
                  "the one-use result does not accompany a later turn")
        try "partial".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        pane.input.string = "Partial response"
        pane.send()
        try await wait("interruptible answer") { pane.isBusy && pane.stopButton.isEnabled && recorded().count == previous+3 }
        pane.stopButton.performClick(nil)
        try await wait("stop") { !pane.isBusy }
        // A cancelled stream leaves the worker due to restart. Hold that next worker in
        // startup, before session/prompt, and let the user compose a different question.
        let starts = recorded("tokens").count, sentBeforeStop = recorded().count
        let pending = "PRIVATE_UNSENT_GEMINI_OLD", draft = "NEW_GEMINI_DRAFT_ONLY"
        try "startup-idle".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        pane.input.string = pending
        pane.send()
        try await wait("waiting for a fresh Gemini worker before question dispatch") {
            pane.isBusy && pane.stopButton.isEnabled && recorded("tokens").count == starts + 1
        }
        pane.input.string = draft
        pane.stopButton.performClick(nil)
        try await wait("cancel before dispatch with another draft") { !pane.isBusy }
        let keptRows = pane.conversationMessages.filter { $0["text"] == WorksheetAIPane.unsentDraft + pending }
        try check(recorded().count == sentBeforeStop && pane.input.string == draft &&
                  keptRows.count == 1 && keptRows.first?["role"] == "user" && keptRows.first?["localOnly"] == "true" &&
                  keptRows.first?["context"] == nil && keptRows.first?["pendingDelivery"] == nil,
                  "Stop before Gemini dispatch keeps the old question locally and the new draft untouched")
        try await wait("readable unsent question in chat") {
            let text = try? await pane.transcript.web.evaluateJavaScript("document.getElementById('messages').innerText")
            return (text as? String)?.contains(pending) == true && (text as? String)?.contains("Unsent draft") == true
        }
        try "".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        pane.send()
        try await wait("new draft sent explicitly") { !pane.isBusy }
        try check(recorded().count == previous+4 && recorded().last == draft && !recorded().contains(where: { $0.contains(pending) }),
                  "Stop is bounded and only the explicitly submitted newer draft reaches Gemini")
        let ordinary = "PRIVATE_UNSENT_GEMINI_SINGLE"
        // Same MainActor turn. The cancelled task cannot have started its request.
        pane.input.string = ordinary
        pane.send()
        try check(pane.isBusy && pane.input.string.isEmpty, "ordinary Gemini question is waiting to send")
        pane.stop()
        try await wait("ordinary stop before dispatch") { !pane.isBusy }
        try check(pane.input.string == ordinary && !pane.conversationMessages.contains(where: { $0["text"] == ordinary }) &&
                  recorded().count == previous+4, "without a newer draft Stop restores the unsent question in the composer only")
        let hidden = "PRIVATE_UNSENT_WORKSHEET_CLOSED", waiting = "PRIVATE_UNSENT_WORKSHEET_DRAFT"
        pane.input.string = hidden
        pane.send()
        pane.input.string = waiting
        pane.hide()
        try await wait("closed Gemini pane settles") { !pane.visible && !pane.isBusy }
        pane.open(book)
        try await wait("reopened Gemini pane") { pane.visible && pane.workbookID == book.id && pane.sendButton.isEnabled }
        try check(pane.input.string == waiting && pane.conversationMessages.contains {
                      $0["text"] == WorksheetAIPane.unsentDraft + hidden && $0["localOnly"] == "true" && $0["pendingDelivery"] == nil
                  } && recorded().count == previous+4, "closing and reopening the pane keeps both drafts locally without sending")
        pane.input.string = ""
        // A request for a tool, refused while the workbook is not shared, names the sharing step in the words on the pane
        // (Windows 5.4.17: a user's selection with the workbook not shared; the message did not say how to share).
        func lastReply(_ web: WKWebView) async -> String {
            let text = try? await web.evaluateJavaScript("Array.from(document.querySelectorAll('article.assistant')).at(-1)?.textContent")
            return text as? String ?? ""
        }
        try "tool".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        let button = pane.sharingButton.title
        pane.input.string = "What is in my data?"
        pane.send()
        try await wait("Gemini's request is blocked") { !pane.isBusy }
        let workbookStep = GeminiText.toolBlocked + " To let Gemini see this workbook, choose " + button
            + " below, tick Share open workbook data and confirm, then send your question again."
        try await wait("the sharing step beside the question") { await lastReply(pane.transcript.web).contains(workbookStep) }
        let named = ["Workbook not shared", "Question only"].contains(button) && pane.sharingButton.title == button
        try check(named && pane.share.state == .off && pane.share.title.hasPrefix("Share open workbook data"),
                  "a tool request refused while the workbook is not shared names the sharing step in the words on the pane")
        let ownData = await lastReply(pane.transcript.web)
        try check(StreamingChecks.label(pane.view, "worksheet-ai-notice") == workbookStep && !ownData.contains("Help page"),
                  "the line under the question box says the same, and no Help page is named for a question about the user's own data")
        // Gemini cannot search StatsDirect Help: a how-to question that it answered with a tool request gets the closest page
        // (Windows 5.4.18). It is found on this Mac, and Gemini still received the typed question alone.
        let howTo = "How do I calculate a median?"
        pane.input.string = howTo
        pane.send()
        try await wait("Gemini's request for a how-to question is blocked") { !pane.isBusy }
        let pageNamed = workbookStep + "This StatsDirect Help page may answer your question: Central Tendency (Mean, Median, Mode)"
        func joined(_ text: String) -> String { text.split(whereSeparator: \.isNewline).joined() }
        try await wait("the Help page beside the question") { joined(await lastReply(pane.transcript.web)).contains(pageNamed) }
        let link = try await pane.transcript.web.evaluateJavaScript(
            "Array.from(document.querySelectorAll('article.assistant')).at(-1)?.querySelector('a[href]')?.href") as? String
        try check(link == "https://www.statsdirect.com/help/basic_descriptive_statistics/central_tendency.htm"
                  && StreamingChecks.label(pane.view, "worksheet-ai-notice") == workbookStep && recorded().last == howTo,
                  "a blocked how-to question names the closest Help page with its link, and nothing more was sent")
        try "".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        pane.input.string = ""
        let ai = v.scriptAI
        ai.open(report)
        try await wait("Gemini report pane") { ai.visible && !ai.isBusy && v.aiService.account != nil }
        ai.shareScript.state = .on
        ai.sharingChanged()
        v.aiSharing.approve()
        ai.updateConnection()
        func sendFromPane(_ question:String) async throws -> String {
            let old = recorded().count
            ai.input.string = question
            ai.send()
            try await wait("Gemini document reply") { !ai.isBusy }
            try check(recorded().count == old + 1, "quick Send dispatches once after opening the document (\(ai.notice.stringValue))")
            return recorded().last ?? ""
        }
        let reportPrompt = try await sendFromPane("Explain the report QZ_REPORT_ONLY")
        try check(reportPrompt.contains("QZ_LATEST_RESULT") && !reportPrompt.contains("EDIT_PRIVATE_SENTINEL") &&
                  !reportPrompt.contains(draft) && !reportPrompt.contains(pending) && !reportPrompt.contains(ordinary),
                  "Report AI uses only its own approved material")
        func documentStop(_ name:String) async throws {
            // Let the service deliver a real partial response first. Stop leaves its
            // worker due to restart on the next explicit question.
            let before = recorded().count
            try "partial".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
            ai.input.string = "Interrupt this \(name) answer"
            ai.send()
            try await wait("\(name) partial answer") {
                guard ai.isBusy, recorded().count == before+1 else { return false }
                let shown = try? await ai.transcript.web.evaluateJavaScript("Array.from(document.querySelectorAll('article.assistant')).at(-1)?.textContent")
                return (shown as? String)?.contains("first") == true
            }
            ai.stopButton.performClick(nil)
            try await wait("\(name) stream ended") {
                !ai.isBusy && v.aiService.gemini?.isBusy == false && ai.notice.stringValue.hasPrefix("Reply stopped.")
            }
            try check(ai.conversation?.messages.last?["incomplete"] == "true" &&
                      ai.conversation?.messages.last?["text"]?.contains("first") == true,
                      "\(name) Stop after dispatch keeps the interrupted answer")
            let starts = recorded("tokens").count
            let old = "PRIVATE_UNSENT_\(name)", newer = "EXPLICIT_NEW_\(name)"
            try "startup-idle".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
            ai.input.string = old
            ai.send()
            try await wait("\(name) worker before question dispatch") {
                ai.isBusy && ai.input.string.isEmpty && recorded("tokens").count == starts+1
            }
            ai.input.string = newer
            ai.stopButton.performClick(nil)
            try await wait("\(name) Stop with a second draft") {
                !ai.isBusy && v.aiService.gemini?.isBusy == false && ai.notice.stringValue.hasPrefix("Reply stopped.")
            }
            let rows = ai.conversation?.messages.filter { $0["text"] == WorksheetAIPane.unsentDraft + old } ?? []
            try check(rows.count == 1 && rows.first?["localOnly"] == "true" &&
                      rows.first?["context"] == nil && rows.first?["pendingDelivery"] == nil &&
                      ai.input.string == newer && recorded().count == before+1,
                      "\(name) Stop before dispatch keeps the old question locally and the new draft untouched")
            try "".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
            ai.send()
            try await wait("\(name) explicit newer question") { !ai.isBusy }
            let payload = try lastPayload()
            try check(recorded().count == before+2 && payload["currentQuestion"] as? String == newer &&
                      !recorded().contains(where: { $0.contains(old) }),
                      "\(name) only the newer question reaches Gemini after an explicit Send")
        }
        try await documentStop("Report")
        let script = v.makeRScript(script:"print('QZ_SCRIPT_ONLY')",saved:true)
        ai.open(script)
        ai.shareScript.state = .on
        ai.sharingChanged()
        v.aiSharing.approve()
        ai.updateConnection()
        let scriptPrompt = try await sendFromPane("Talk me through this script")
        try check(scriptPrompt.contains("QZ_SCRIPT_ONLY") && !scriptPrompt.contains("QZ_REPORT_ONLY") &&
                  !scriptPrompt.contains("QZ_LATEST_RESULT"), "Script AI keeps the approved script separate from Report AI")
        try await documentStop("Script")
        ai.shareScript.state = .off
        ai.sharingChanged()
        let plain = try await sendFromPane("What else should I learn?")
        try check(plain == "What else should I learn?", "with script sharing off the question alone is sent")
        try "tool".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        ai.input.string = "What does my script do with my data?"
        ai.send()
        try await wait("Gemini's request is blocked in the script pane") { !ai.isBusy }
        let scriptStep = GeminiText.toolBlocked
            + " To let Gemini see your script or data, choose Sharing options below, tick what to share and confirm, then send your question again."
        try await wait("the sharing step in the script pane") { await lastReply(ai.transcript.web).contains(scriptStep) }
        try check(ai.contextButton.title.contains("Sharing options") && ai.shareScript.state == .off && ai.shareWorkbook.state == .off,
                  "with nothing shared the script pane names Sharing options, which is what its button reads")
        try check(ai.notice.stringValue == scriptStep, "the script pane's line says the same as its conversation")
        try "".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        ai.input.string = ""
        // Change documents as the request is preparing its context, before it can append its usual outgoing row.
        let switching = "PRIVATE_UNSENT_SWITCH_SCRIPT", newer = "PRIVATE_UNSENT_SWITCH_NEWER", atSwitch = recorded().count
        ai.input.string = switching
        ai.send()
        ai.input.string = newer
        ai.open(report)
        try await wait("Script AI cancellation on switching to Report") {
            ai.conversations[script.id]?.messages.contains { $0["text"] == WorksheetAIPane.unsentDraft + switching && $0["localOnly"] == "true" } == true
        }
        try check(ai.input.string.isEmpty && ai.conversation?.messages.contains(where: { $0["text"]?.contains(switching) == true }) == false,
                  "switching to Report keeps both unsent drafts in Script AI")
        ai.open(script)
        try check(ai.input.string == newer && recorded().count == atSwitch,
                  "returning to Script restores the newer draft without submitting either question")
        v.openLearning()
        guard let learning = v.documents.first(where:{$0.kind == "learn"}) else { throw CopilotFailure.changed }
        try await wait("Gemini Learning") { learning.learningRendererReady }
        learning.learningSourceID = "__none__"
        try await wait("Gemini Learning account on Send") {
            let hint = try? await learning.web.evaluateJavaScript("document.getElementById('sendHelp')?.textContent")
            return (hint as? String)?.contains("Google Gemini as Google account") == true
        }
        func lesson(_ text:String) async throws -> String {
            let sent = recorded().count
            _ = try await v.learningJavaScript(learning,"({ok:(document.getElementById('question').value='\(text)',document.getElementById('send').click(),true)})")
            try await wait("Gemini lesson answer") {
                guard let messages = learning.learningState?["conversation"] as? [[String:Any]] else { return false }
                return learning.learningTask == nil && recorded().count == sent+1 && messages.last?["text"] as? String == "Synthetic Gemini reply."
            }
            return recorded().last ?? ""
        }
        func lessonLine() async -> String {
            (try? await learning.web.evaluateJavaScript("document.getElementById('chatStatus')?.textContent") as? String) ?? ""
        }
        try "slow-thinking".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        let asked = Task { @MainActor in try await lesson("What is a slow lesson?") }
        var lessonWords: [String] = []
        try await wait("the slow lesson begins") { learning.learningTask != nil }
        while learning.learningTask != nil {
            let now = await lessonLine()
            if !now.isEmpty, lessonWords.last != now { lessonWords.append(now) }
            try await Task.sleep(nanoseconds:20_000_000)
        }
        _ = try await asked.value
        let lessonEnd = await lessonLine()
        try check(lessonWords == ["The tutor is thinking…",quiet,"The tutor is thinking…"] && lessonEnd.isEmpty,
                  "Learning says that Google may be busy, and then again that the tutor is thinking (\(lessonWords), \(lessonEnd))")
        try "".write(to:file("mode.txt"),atomically:true,encoding:.utf8)
        let lessonA = try await lesson("What is variation QZ_LESSON_A?")
        try check(lessonA == "What is variation QZ_LESSON_A?", "a Learning question with no documents is sent alone, without the lesson")
        let original = v.aiService.recipient
        v.openAIOptions()
        try await wait("disconnect available") { !v.openingTutorConnection && options.primary.title == "Disconnect" && options.primary.isEnabled }
        options.primary.performClick(nil)
        try await wait("Gemini disconnected") { v.aiService.recipient == nil && options.primary.title == "Continue with Google…" }
        try check(!keeper.exists && options.detail.stringValue == GeminiText.disconnected && pages.opened.count == 1,
                  "Disconnect forgets the saved sign-in and says so")
        options.primary.performClick(nil)
        try await wait("second Gemini connection") {
            !v.openingTutorConnection && v.aiService.recipient != nil && v.aiService.recipient != original && options.primary.title == "Disconnect"
        }
        try check(pages.opened.count == 2 && keeper.exists, "after Disconnect, Continue with Google opens Google's page again")
        options.window.performClose(nil)
        try await wait("Learning after reconnecting") {
            let hint = try? await learning.web.evaluateJavaScript("document.getElementById('sendHelp')?.textContent")
            return (hint as? String)?.contains("Google Gemini as Google account") == true
        }
        let lessonB = try await lesson("Discuss standard deviation QZ_LESSON_B")
        try check(lessonB == "Discuss standard deviation QZ_LESSON_B", "nothing of the earlier connection goes with the next question")
        try await auditProviderSheet(v,connection:.gemini({ recorded() }),returningTo:learning)
        try await auditGeminiLearning(v,recorded:{ recorded() },learning:learning)
        try check(!recorded().contains(where: { $0.contains("PRIVATE_UNSENT_") }),
                  "no unsent question or private draft accompanied a later question or a different Gemini recipient")
        managed = ["AIProvider":"MicrosoftCopilot","CopilotTenantId":mock.config.tenant,"CopilotClientId":mock.config.client]
        v.aiService.synchronise()
        try check(v.aiService.provider == .copilot && v.aiService.recipient == nil && mock.requests.isEmpty && opened.isEmpty && pages.opened.count == 2,
                  "Copilot-only policy retires the Gemini connection without transferring or retrying the turn")
        try await antigravitySetup(v, fake: fake, temp: temp)
    }
}
