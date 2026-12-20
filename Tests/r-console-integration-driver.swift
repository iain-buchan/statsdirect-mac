import Cocoa
import PDFKit
import WebKit

/// A scrolling fixture records UI messages but never creates an R worker.
@MainActor private final class ConsoleScrollBridge: NSObject, WKScriptMessageHandler {
    var messages: [[String: Any]] = []
    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        if let body = message.body as? [String: Any] { messages.append(body) }
    }
}

/// Exercises the actual WebKit page, native message handler and embedded-R
/// worker together. Commands enter through the same controls as user input.
@main struct RConsoleIntegrationTests {
    @MainActor static var sessionFolders: [URL] = []
    /// R's working directory for this test, standing in for the user's home folder, which a test never writes in.
    @MainActor static var workFolder: URL?

    @MainActor static func check(_ ok: Bool, _ message: String) throws {
        guard ok else { throw NSError(domain: "RConsoleIntegration", code: 1, userInfo: [NSLocalizedDescriptionKey: message]) }
        print("PASS: " + message); fflush(stdout)
    }
    @MainActor static func wait(_ name: String, seconds: TimeInterval = 20, _ condition: () async throws -> Bool) async throws {
        let deadline = Date().addingTimeInterval(seconds)
        while Date() < deadline {
            if try await condition() { return }
            try await Task.sleep(nanoseconds: 40_000_000)
        }
        throw NSError(domain: "RConsoleIntegration", code: 2, userInfo: [NSLocalizedDescriptionKey: "Timed out waiting for " + name])
    }
    static func literal(_ value: Any) throws -> String {
        String(decoding: try JSONSerialization.data(withJSONObject: value, options: [.fragmentsAllowed, .withoutEscapingSlashes]), as: UTF8.self)
    }
    @MainActor static func evaluate(_ doc: Document, _ code: String) async throws -> Any {
        try await doc.web.evaluateJavaScript(code) ?? NSNull()
    }
    @MainActor static func snapshot(_ doc: Document) async throws -> [String: Any] {
        try await evaluate(doc, "window.StatsDirectRConsole?.snapshot()") as? [String: Any] ?? [:]
    }
    @MainActor static func webViews(_ view: NSView) -> [WKWebView] {
        (view as? WKWebView).map { [$0] } ?? view.subviews.flatMap(webViews)
    }
    @MainActor static func vectorWindows() -> [NSWindow] {
        NSApp.windows.filter { $0.identifier?.rawValue == "StatsDirectRConsoleSVG" && $0.isVisible }
    }
    @MainActor static func vectorBytes(_ window: NSWindow) -> Data? {
        guard let controller = window.windowController as? RConsoleSVGWindow else { return nil }
        return try? Data(contentsOf: controller.fileURL)
    }
    @MainActor static func renderedOutput(_ doc: Document) async throws -> String {
        let state = try await snapshot(doc)
        return (state["transcript"] as? [[String: Any]] ?? [])
            .filter { $0["kind"] as? String == "output" }.compactMap { $0["text"] as? String }.joined()
    }
    @MainActor static func ready(_ doc: Document) async throws {
        try await wait("native and rendered ready prompts") { try await readyState(doc) }
        let diagnosticsScript = """
        (()=>{
          if(window.__consoleTestErrors)return true;
          const errors=window.__consoleTestErrors=[];
          const record=value=>{errors.push(value);if(errors.length>20)errors.shift();};
          addEventListener('error',event=>record({message:event.message,file:event.filename,line:event.lineno,column:event.colno,stack:event.error?.stack||''}));
          addEventListener('unhandledrejection',event=>record({rejection:String(event.reason),stack:event.reason?.stack||''}));
          return true;
        })()
        """
        if !doc.web.configuration.userContentController.userScripts.contains(where: { $0.source == diagnosticsScript }) {
            doc.web.configuration.userContentController.addUserScript(WKUserScript(source: diagnosticsScript, injectionTime: .atDocumentStart, forMainFrameOnly: true))
        }
        _ = try await evaluate(doc, diagnosticsScript)
    }
    @MainActor static func makeConsoleVisible(_ viewer: Viewer, _ doc: Document) async throws {
        viewer.tabs.selectTabViewItem(doc.item)
        NSApp.unhide(nil)
        viewer.window.orderFrontRegardless()
        viewer.window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        try await wait("foreground WebKit console visibility before exercising rendered controls") {
            guard !doc.web.isLoading else { return false }
            return (try? await evaluate(doc, "document.visibilityState === 'visible' && typeof window.StatsDirectRConsole?.snapshot === 'function'")) as? Bool == true
        }
    }
    @MainActor static func failureDiagnostics(_ viewer: Viewer) async {
        guard let doc = viewer.active else { print("INFO: Failure diagnostics: no active document"); fflush(stdout); return }
        if let pane = doc.rConsolePane {
            print("INFO: Native console diagnostics: document=\(doc.id), state=\(pane.session.state), request=\(pane.session.inputRequestId ?? "nil"), command=\(pane.session.commandId ?? "nil"), session=\(pane.session.sessionId), generation=\(pane.session.generation), running=\(pane.session.isRunning), loading=\(doc.web.isLoading)")
        } else { print("INFO: Active diagnostic document: \(doc.kind), \(doc.id), loading=\(doc.web.isLoading)") }
        do {
            let detail = try await evaluate(doc, """
            (()=>{
              const state=window.StatsDirectRConsole?.snapshot(),input=document.getElementById('console-input'),panel=document.getElementById('console-panel'),log=document.getElementById('transcript');
              return {snapshot:state?{...state,outputText:state.outputText.slice(-3000),history:state.history.slice(-6).map(text=>text.slice(-1000)),transcript:state.transcript.slice(-6)}:null,
                input:input?{disabled:input.disabled,hidden:input.hidden,value:input.value.slice(-500),selectionStart:input.selectionStart,selectionEnd:input.selectionEnd,clientHeight:input.clientHeight}:null,
                panelHidden:panel?.hidden,visibility:document.visibilityState,hasFocus:document.hasFocus(),readyState:document.readyState,activeElement:document.activeElement?.id,
                transcript:log?{top:log.scrollTop,height:log.scrollHeight,clientHeight:log.clientHeight}:null,errors:window.__consoleTestErrors||[]};
            })()
            """)
            print("INFO: WebKit console diagnostics: \(try literal(detail))")
        } catch { print("INFO: WebKit diagnostic evaluation failed: \(error.localizedDescription)") }
        fflush(stdout)
    }
    @MainActor static func console(_ doc: Document, _ source: String) async throws {
        _ = try await evaluate(doc, """
        (() => {
          StatsDirectRConsole.setMode('console');
          const input = document.getElementById('console-input');
          input.value = \(try literal(source)); input.dispatchEvent(new Event('input', {bubbles:true}));
          document.getElementById('run').click(); return true;
        })()
        """)
    }
    @MainActor static func expectOutput(_ doc: Document, _ marker: String) async throws {
        try await wait("R output " + marker) {
            let idle = try await readyState(doc), output = try await renderedOutput(doc)
            return idle && output.contains(marker)
        }
    }
    @MainActor static func post(_ doc: Document, _ action: String, fields: [String: Any] = [:], envelope: [String: Any]? = nil) async throws {
        let current = try await snapshot(doc)
        var body: [String: Any] = ["protocolVersion": 1, "action": action,
                                   "sessionId": current["sessionId"] ?? "", "generation": current["generation"] ?? -1]
        if let envelope { body["sessionId"] = envelope["sessionId"]; body["generation"] = envelope["generation"] }
        for (key, value) in fields { body[key] = value }
        _ = try await evaluate(doc, "window.webkit.messageHandlers.statsDirectRConsole.postMessage(\(try literal(body))); true")
    }
    @MainActor static func cleanup(_ viewer: Viewer) async {
        let hadLegacyWorker = viewer.documents.contains { $0.rPane?.isRunning == true }
        for doc in viewer.documents { doc.rConsolePane?.shutdown(); doc.rPane?.close() }
        // Closing removes each console's own folder; R's working directory keeps what R wrote there. These folders were
        // made solely by this test, so remove them after their workers have exited.
        await RConsoleSession.waitForPendingShutdowns()
        if hadLegacyWorker { try? await Task.sleep(nanoseconds: 1_000_000_000) }
        for url in sessionFolders { try? FileManager.default.removeItem(at: url) }
        sessionFolders = []
        if let workFolder { try? FileManager.default.removeItem(at: workFolder) }
        workFolder = nil
    }
    @MainActor static func main() {
        let work = FileManager.default.temporaryDirectory.appendingPathComponent("StatsDirect-R-work-" + UUID().uuidString, isDirectory: true)
        try? FileManager.default.createDirectory(at: work, withIntermediateDirectories: true)
        setenv("STATSDIRECT_R_WORKING_FOLDER", work.path, 1); workFolder = work
        let app = NSApplication.shared; app.setActivationPolicy(.regular)
        UserDefaults.standard.set(false, forKey: "automaticUpdateChecks")
        let viewer = Viewer(); app.delegate = viewer
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) {
            Task { @MainActor in
                var passed = false
                do {
                    try check(viewer.documents.count == 1 && viewer.active?.kind == "grid"
                              && viewer.active?.title == "Untitled" && viewer.active?.gridDirty == false,
                              "startup opens one active blank workbook without creating an R document")
                    try check(InteractiveRConsole.enabled && !InteractiveRConsolePrototype.enabled,
                              "the normal release enables the interactive console without prototype identity or disabling automatic updates")
                    if CommandLine.arguments.contains("--session-gaps-only") { try await sessionGapChecks(viewer) }
                    else if CommandLine.arguments.contains("--release-tail-only") {
                        sessionFolders += try await consoleDocumentChecks(viewer)
                        try await graphicsDeviceChecks(viewer)
                        try await historyRecallChecks(viewer)
                        try await transcriptFollowingChecks(viewer)
                    }
                    else if CommandLine.arguments.contains("--scroll-only") { try await transcriptFollowingChecks(viewer) }
                    else if CommandLine.arguments.contains("--session-file-only") { sessionFolders += try await consoleSessionChecks(viewer) }
                    else if CommandLine.arguments.contains("--history-only") { try await historyRecallChecks(viewer) }
                    else if CommandLine.arguments.contains("--report-output-only") { try await reportOutputChecks(viewer) }
                    else if CommandLine.arguments.contains("--ai-only") {
                        let console = viewer.makeRConsole()
                        try await makeConsoleVisible(viewer, console)
                        try await ready(console)
                        if let directory = console.rConsolePane?.session.sessionFolder { sessionFolders.append(directory) }
                        sessionFolders += try await consoleAIChecks(viewer, console)
                    }
                    else if !CommandLine.arguments.contains("--startup-only") { try await run(viewer) }
                    passed = true; print("PASS: live WebKit interactive R console integration completed"); fflush(stdout)
                }
                catch {
                    print("FAIL: " + error.localizedDescription); fflush(stdout)
                    await failureDiagnostics(viewer)
                }
                await cleanup(viewer)
                if passed { viewer.closeApproved = true; app.terminate(nil) }
                else { exit(1) }
            }
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 180) {
            Task { @MainActor in
                print("FAIL: interactive R console integration watchdog timed out"); fflush(stdout)
                await cleanup(viewer); exit(1)
            }
        }
        app.run()
    }

    @MainActor static func run(_ viewer: Viewer) async throws {
        try check(RRuntime.executable() != nil, "R is installed for the real runtime integration test")
        viewer.window.setContentSize(NSSize(width: 1100, height: 800))
        let doc = viewer.makeRConsole(), pane = doc.rConsolePane!
        defer { pane.shutdown() }
        try await makeConsoleVisible(viewer, doc)
        try await ready(doc)
        if let directory = pane.session.sessionFolder { sessionFolders.append(directory) }
        try check((try await snapshot(doc))["sessionId"] as? String == pane.session.sessionId,
                  "WebKit and native transport agree on the active session")

        try await console(doc, "saved <- 41; cat('INITIAL_READY\\n')")
        try await expectOutput(doc, "INITIAL_READY\n")
        try await console(doc, "cat('PERSIST=', saved + 1, '\\n', sep='')")
        try await expectOutput(doc, "PERSIST=42\n")
        try check(pane.sourceText.contains("saved <- 41") && pane.outputText.contains("PERSIST=42"),
                  "console commands use one persistent R workspace and reach native AI snapshots")

        try await console(doc, "reloadCounter <- if (exists('reloadCounter')) reloadCounter + 1 else 1; cat('RECOVERY_READY\\n')")
        try await expectOutput(doc, "RECOVERY_READY\n")
        let recoverySource = pane.sourceText, recoveryOutput = try await renderedOutput(doc)
        let previousTimeOrigin = try await evaluate(doc, "performance.timeOrigin") as? Double ?? 0
        pane.load()
        try await wait("a reloaded WebKit document") {
            let timeOrigin = try? await evaluate(doc, "performance.timeOrigin") as? Double
            return !doc.web.isLoading && (timeOrigin ?? 0) > previousTimeOrigin
        }
        try await makeConsoleVisible(viewer, doc)
        try await wait("replayed renderer state") {
            let state = try await snapshot(doc), output = try await renderedOutput(doc)
            return state["state"] as? String == "ready" && state["script"] as? String == recoverySource && output == recoveryOutput
        }
        try check(pane.sourceText == recoverySource, "renderer reload restores exact source and output without duplicating input echoes")
        try await console(doc, "stopifnot(saved == 41, reloadCounter == 1); cat('RECOVERY_NO_RERUN\\n')")
        try await expectOutput(doc, "RECOVERY_NO_RERUN\n")
        try check(true, "renderer recovery preserves the existing R workspace and does not rerun commands")

        let beforeRejectedSource = pane.sourceText
        try await console(doc, "saved <- -999\u{0}; cat('NUL_MUST_NOT_RUN\\n')")
        try await ready(doc)
        try check(pane.sourceText == beforeRejectedSource,
                  "a rejected NUL submission restores the ready prompt without entering executable history")
        try await console(doc, "stopifnot(saved == 41); cat('NUL_REJECTION_RECOVERED\\n')")
        try await expectOutput(doc, "NUL_REJECTION_RECOVERED\n")

        try await console(doc, "if (TRUE) {")
        try await wait("continuation prompt") { (try await snapshot(doc))["state"] as? String == "continuation" }
        let continuationID = pane.session.commandId
        try await console(doc, "continued <- saved + 1; cat('CONTINUED=', continued, '\\n', sep='')")
        try await wait("second continuation prompt") { (try await snapshot(doc))["state"] as? String == "continuation" }
        try check(pane.session.commandId == continuationID, "multiline input retains its original command identity")
        try await console(doc, "}")
        try await expectOutput(doc, "CONTINUED=42\n")
        try check(true, "multiline R input executes only after the expression is complete")

        try await console(doc, "answer <- readline('Colour? '); cat('ANSWER=', answer, '\\n', sep='')")
        try await wait("readline input request") { (try await snapshot(doc))["state"] as? String == "input" }
        try await wait("rendered readline input is enabled before entering an unsent draft") {
            try await evaluate(doc, "!document.getElementById('console-input').disabled && StatsDirectRConsole.snapshot().state === 'input'") as? Bool == true
        }
        let beforeAnswer = pane.sourceText, reply = "chartreuse-reply-token-741"
        let clearCommand = pane.session.commandId, clearRequest = pane.session.inputRequestId, clearState = pane.session.state
        let cleared = try await evaluate(doc, """
        (() => {
          const input = document.getElementById('console-input');
          input.value = 'unsent answer draft'; input.dispatchEvent(new Event('input', {bubbles:true}));
          input.focus(); input.setSelectionRange(2, 10, 'backward');
          const draft = input.value, selection = [input.selectionStart, input.selectionEnd, input.selectionDirection];
          const before = StatsDirectRConsole.snapshot();
          const retained = ({transcript, outputText, trimmed, ...state}) => JSON.stringify(state);
          StatsDirectRConsole.clearOutput();
          const after = StatsDirectRConsole.snapshot();
          return {
            hadTranscript: before.transcript.length > 0 && before.state === 'input' && !!before.requestId,
            emptyOutput: after.transcript.length === 0 && after.outputText === '' && !after.trimmed,
            retainedState: retained(before) === retained(after),
            retainedDraft: input.value === draft,
            retainedSelection: JSON.stringify([input.selectionStart, input.selectionEnd, input.selectionDirection]) === JSON.stringify(selection),
            retainedFocus: document.activeElement === input
          };
        })()
        """) as? [String: Any] ?? [:]
        try await wait("cleared rendered R transcript") {
            try await evaluate(doc, "document.querySelectorAll('#transcript .input-entry, #transcript .output-entry, #transcript .plot').length === 0 && document.getElementById('transcript').textContent.includes('Enter R commands below')") as? Bool == true
        }
        let clearPreserved = ["hadTranscript", "emptyOutput", "retainedState", "retainedDraft", "retainedSelection", "retainedFocus"].allSatisfy { cleared[$0] as? Bool == true }
                  && pane.sourceText == beforeAnswer && pane.session.commandId == clearCommand
                  && pane.session.inputRequestId == clearRequest && pane.session.state == clearState
        if !clearPreserved {
            print("INFO: Clear Output flags=\(cleared); native source unchanged=\(pane.sourceText == beforeAnswer), command unchanged=\(pane.session.commandId == clearCommand), request unchanged=\(pane.session.inputRequestId == clearRequest), state before=\(clearState), state after=\(pane.session.state)")
            fflush(stdout)
        }
        try check(clearPreserved,
                  "Clear Output removes only the rendered transcript while preserving the unsent draft, selection, focus, script, history, session and pending real R question")
        try await console(doc, reply)
        try await expectOutput(doc, "ANSWER=" + reply + "\n")
        let afterAnswer = try await snapshot(doc)
        try check(pane.sourceText == beforeAnswer && !(afterAnswer["history"] as? [String] ?? []).contains(reply)
                  && !(afterAnswer["script"] as? String ?? "").contains(reply),
                  "readline answers appear in output but never become executable script or command history")

        try await console(doc, "shortAnswer <- readline('Short answer? '); cat('RETRY=', shortAnswer, '\\n', sep='')")
        try await wait("bounded readline answer request") { (try await snapshot(doc))["state"] as? String == "input" }
        let retryRequest = pane.session.inputRequestId!, sourceBeforeRetry = pane.sourceText
        try await console(doc, String(repeating: "🙂", count: 100_000))
        try await wait("the same input request after oversized answer rejection") {
            let state = try await snapshot(doc)
            return state["state"] as? String == "input" && state["requestId"] as? String == retryRequest
        }
        try check(pane.session.inputRequestId == retryRequest && pane.sourceText == sourceBeforeRetry,
                  "an oversized UTF-8 answer retains the original native and WebKit request for retry")
        try await console(doc, "short-retry-answer")
        try await expectOutput(doc, "RETRY=short-retry-answer\n")
        try check(pane.sourceText == sourceBeforeRetry, "a valid retry answers the original question without entering the script")

        try await console(doc, "repeat { Sys.sleep(0.03) }; loopSentinel <- TRUE")
        try await wait("running loop") { (try await snapshot(doc))["state"] as? String == "busy" }
        _ = try await evaluate(doc, "document.getElementById('stop').click(); true")
        try await ready(doc)
        try await console(doc, "stopifnot(saved == 41, !exists('loopSentinel')); cat('LOOP_STOP_PRESERVED\\n')")
        try await expectOutput(doc, "LOOP_STOP_PRESERVED\n")
        try check(true, "Stop unwinds a running loop and preserves R variables")

        try await console(doc, "stoppedAnswer <- readline('Stop answer? '); inputSentinel <- TRUE")
        try await wait("second readline request") { (try await snapshot(doc))["state"] as? String == "input" }
        let retiredRequest = pane.session.inputRequestId!
        _ = try await evaluate(doc, "document.getElementById('stop').click(); true")
        try await ready(doc)
        try await post(doc, "inputReply", fields: ["requestId": retiredRequest, "text": "must-not-execute"])
        try await console(doc, "stopifnot(saved == 41, !exists('stoppedAnswer'), !exists('inputSentinel')); cat('INPUT_STOP_PRESERVED\\n')")
        try await expectOutput(doc, "INPUT_STOP_PRESERVED\n")
        try check(true, "Stop cancels readline without submitting an answer or running following code, and rejects its stale reply")

        let board = NSPasteboard.general
        let clipboard = board.pasteboardItems?.map { item in
            item.types.reduce(into: [NSPasteboard.PasteboardType: Data]()) { $0[$1] = item.data(forType: $1) }
        } ?? []
        defer {
            board.clearContents()
            board.writeObjects(clipboard.map { values in
                let item = NSPasteboardItem(); for (type, data) in values { item.setData(data, forType: type) }; return item
            })
        }
        func plotEntries() async throws -> [[String: Any]] {
            (try await snapshot(doc))["transcript"] as? [[String: Any]] ?? []
        }
        func svgDataURI(_ value: String) throws -> Data {
            let prefix = "data:image/svg+xml;base64,"
            guard value.hasPrefix(prefix), let data = Data(base64Encoded: String(value.dropFirst(prefix.count))), !data.isEmpty else {
                throw NSError(domain:"RConsoleIntegration",code:3,userInfo:[NSLocalizedDescriptionKey:"The chart does not contain an original SVG image"])
            }
            return data
        }
        func inlineSVG(_ index: Int) async throws -> Data {
            let source = try await evaluate(doc, "Array.from(document.querySelectorAll('figure.plot img'))[\(index)].src") as? String ?? ""
            return try svgDataURI(source)
        }
        let nativeSVGType = NSPasteboard.PasteboardType("public.svg-image")
        func copyPlot(_ index: Int) async throws -> Data {
            let prior = board.changeCount
            _ = try await evaluate(doc, "Array.from(document.querySelectorAll('figure.plot'))[\(index)].querySelectorAll('button')[1].click(); true")
            try await wait("original SVG and Office SVG with PNG fallback") {
                board.changeCount != prior && board.data(forType: nativeSVGType) != nil
                    && board.data(forType: ReportImageClipboard.officeSVGType) != nil
                    && !(board.data(forType: .png)?.isEmpty ?? true)
            }
            return board.data(forType: nativeSVGType)!
        }
        func retainedSVGURL(matching expected: Data) throws -> URL {
            let files = try FileManager.default.contentsOfDirectory(at: pane.session.plotsFolder!, includingPropertiesForKeys: nil)
            guard let file = files.first(where: { $0.pathExtension == "svg" && (try? Data(contentsOf: $0)) == expected }) else {
                throw NSError(domain: "RConsoleIntegration", code: 7, userInfo: [NSLocalizedDescriptionKey: "The original SVG asset was not retained in the R session"])
            }
            return file
        }
        try await console(doc, "plot(1:5, 1:5, main='Console integration chart')")
        try await wait("first inline SVG chart") {
            let idle = try await readyState(doc), entries = try await plotEntries()
            return idle && entries.filter { $0["kind"] as? String == "plot" }.count == 1
        }
        try await wait("decoded inline preview") {
            (try await evaluate(doc, "!!document.querySelector('figure.plot img')?.complete && document.querySelector('figure.plot img').naturalWidth > 0")) as? Bool == true
        }
        let copiedOriginalSVG = try await copyPlot(0), originalSVG = try await inlineSVG(0)
        let canonicalOriginalSVG = Data(try ReportImageClipboard.svgMarkup(originalSVG).utf8)
        func svgClipboardMatches(_ expected: Data, label: String) -> Bool {
            let actualTypes = board.pasteboardItems?.first?.types ?? []
            print("INFO: \(label) combined image clipboard types: \(actualTypes.map(\.rawValue).joined(separator: ", "))")
            fflush(stdout)
            let png = board.data(forType: .png)
            let bitmap = png.flatMap { NSBitmapImageRep(data: $0) }
            return board.pasteboardItems?.count == 1 && board.data(forType: nativeSVGType) == expected
                && board.data(forType: ReportImageClipboard.officeSVGType) == expected
                && actualTypes.contains(.png) && (bitmap?.pixelsWide ?? 0) > 0 && (bitmap?.pixelsHigh ?? 0) > 0
                && !actualTypes.contains(.fileURL)
        }
        let firstPlot = (try await plotEntries()).first { $0["kind"] as? String == "plot" }
        try check(firstPlot?["mime"] as? String == "image/svg+xml" && copiedOriginalSVG == originalSVG,
                  "Copy chart preserves the exact original SVG bytes without Office XML rewriting")
        try check(svgClipboardMatches(originalSVG, label: "Original chart"),
                  "one Copy chart publishes original SVG under both Mac and Office types alongside a valid PNG fallback")
        let importedClipboardSVG = try ReportImageClipboard.svgHTML(from: board)
        try check(importedClipboardSVG.map { Data($0.utf8) } == canonicalOriginalSVG,
                  "the report clipboard reader prefers the original vector markup over the PNG fallback")

        let guardBoard = NSPasteboard.withUniqueName()
        defer { guardBoard.releaseGlobally() }
        let guardDirectory = pane.session.sessionFolder!.appendingPathComponent("clipboard-guards", isDirectory: true)
        try FileManager.default.createDirectory(at: guardDirectory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: guardDirectory) }
        let invalidSVG = guardDirectory.appendingPathComponent("invalid.svg")
        try Data("<html/>".utf8).write(to: invalidSVG)
        let wrongExtension = guardDirectory.appendingPathComponent("chart.txt")
        try originalSVG.write(to: wrongExtension)
        let directorySVG = guardDirectory.appendingPathComponent("directory.svg", isDirectory: true)
        try FileManager.default.createDirectory(at: directorySVG, withIntermediateDirectories: true)
        let largeSVG = guardDirectory.appendingPathComponent("large.svg")
        _ = FileManager.default.createFile(atPath: largeSVG.path, contents: nil)
        let sparseFile = try FileHandle(forWritingTo: largeSVG)
        try sparseFile.truncate(atOffset: UInt64(ReportImageClipboard.maximumBytes + 1)); try sparseFile.close()
        let invalidURLs = [URL(string: "https://example.invalid/chart.svg")!, wrongExtension, invalidSVG,
                           directorySVG, largeSVG, guardDirectory.appendingPathComponent("missing.svg")]
        var rejectedAll = true
        for url in invalidURLs {
            guardBoard.clearContents(); guardBoard.setString("clipboard must survive", forType: .string)
            let prior = guardBoard.changeCount
            do { try ReportImageClipboard.writeSVGFile(url, to: guardBoard); rejectedAll = false }
            catch { }
            rejectedAll = rejectedAll && guardBoard.changeCount == prior && guardBoard.string(forType: .string) == "clipboard must survive"
        }
        try check(rejectedAll, "invalid, missing, nonlocal, oversized and non-SVG chart files leave the existing clipboard unchanged")
        _ = try await evaluate(doc, """
        (() => {
          const figure = document.querySelector('figure.plot');
          window.__chartFocusFixture = {figure, buttons: [...figure.querySelectorAll('button')]};
          return true;
        })()
        """)
        for (index, action) in ["Open chart", "Copy chart"].enumerated() {
            let focused = try await evaluate(doc, """
            (() => {
              const button = window.__chartFocusFixture.buttons[\(index)];
              button.focus();
              document.dispatchEvent(new Event('selectionchange'));
              return document.activeElement === button;
            })()
            """) as? Bool == true
            try check(focused, "\(action) can receive focus before console output arrives")
            let marker = "CHART_FOCUS_HOST_OUTPUT_\(index)"
            // Submit through the native session so the command input cannot take focus.
            try check(pane.session.submit(source: "cat('\(marker)\\n')", origin: "script"), "R accepts host output while \(action) is focused")
            try await expectOutput(doc, marker + "\n")
            try await wait("native R output repaints the transcript while \(action) is focused") {
                try await evaluate(doc, "[...document.querySelectorAll('pre.output-entry')].some(node => node.textContent.includes('\(marker)'))") as? Bool == true
            }
            let keptFocus = try await evaluate(doc, """
            (() => {
              const {figure, buttons} = window.__chartFocusFixture;
              const paintedFigure = document.querySelector('figure.plot');
              const paintedButtons = [...paintedFigure.querySelectorAll('button')];
              return figure === paintedFigure && buttons.every((button, i) => button === paintedButtons[i])
                && document.activeElement === buttons[\(index)];
            })()
            """) as? Bool == true
            try check(keptFocus, "\(action) keeps keyboard focus and both original chart buttons survive native R output")
        }
        _ = try await evaluate(doc, "window.__chartFocusFixture.buttons[0].click(); delete window.__chartFocusFixture; true")
        try await wait("the native SVG window") { vectorWindows().count == 1 }
        let vectorWindow = vectorWindows()[0]
        defer { vectorWindow.performClose(nil) }
        guard let originalPlotURL = (vectorWindow.windowController as? RConsoleSVGWindow)?.fileURL else {
            throw NSError(domain: "RConsoleIntegration", code: 7, userInfo: [NSLocalizedDescriptionKey: "The native SVG window has no original chart file"])
        }
        guard let vectorWeb = vectorWindow.contentView.flatMap({ webViews($0).first }) else {
            throw NSError(domain:"RConsoleIntegration",code:3,userInfo:[NSLocalizedDescriptionKey:"The SVG window has no WebView"])
        }
        try await wait("the original SVG image in the chart WebView") {
            if let detail = (vectorWindow.windowController as? RConsoleSVGWindow)?.loadError {
                throw NSError(domain:"RConsoleIntegration",code:4,userInfo:[NSLocalizedDescriptionKey:"The native SVG window failed to load: " + detail])
            }
            return (try? await vectorWeb.evaluateJavaScript("!!document.querySelector('img')?.complete && document.querySelector('img').naturalWidth > 0 && document.querySelector('img').src.startsWith('data:image/svg+xml;base64,')")) as? Bool == true
        }
        let windowImageSource = try await vectorWeb.evaluateJavaScript("document.querySelector('img').src") as? String ?? ""
        let windowSVG = try svgDataURI(windowImageSource)
        try check(vectorBytes(vectorWindow) == originalSVG && windowSVG == originalSVG,
                  "Open chart displays the original SVG in a visible native WebView window")
        try await chartZoomChecks(vectorWindow)
        viewer.window.makeKeyAndOrderFront(nil)
        try await console(doc, "abline(a=0, b=1, col='red', lwd=3)")
        try await wait("updated chart snapshot") {
            let idle = try await readyState(doc), entries = try await plotEntries()
            return idle && entries.filter { $0["kind"] as? String == "plot" }.count == 2
        }
        try await wait("decoded updated SVG image") {
            (try await evaluate(doc, "document.querySelectorAll('figure.plot img').length === 2 && document.querySelectorAll('figure.plot img')[1].complete && document.querySelectorAll('figure.plot img')[1].naturalWidth > 0")) as? Bool == true
        }
        let firstStillOriginalSVG = try await copyPlot(0)
        let earlierSVGPreserved = svgClipboardMatches(originalSVG, label: "Earlier chart after abline")
        let updatedSVG = try await copyPlot(1), updatedOriginalSVG = try await inlineSVG(1)
        let updatedPlotURL = try retainedSVGURL(matching: updatedOriginalSVG)
        try check(firstStillOriginalSVG == originalSVG && updatedPlotURL != originalPlotURL
                  && (try Data(contentsOf: originalPlotURL)) == originalSVG
                  && updatedOriginalSVG != originalSVG && updatedSVG == updatedOriginalSVG,
                  "plot then abline creates a new inline SVG while earlier charts retain their original SVG mapping")
        try check(earlierSVGPreserved && svgClipboardMatches(updatedOriginalSVG, label: "Updated chart"),
                  "both SVG clipboard representations and PNG preserve the selected earlier or updated chart version")
        let earlierExportSVG = try RChartExport.svgData(from: originalPlotURL), updatedExportSVG = try RChartExport.svgData(from: updatedPlotURL)
        try check(earlierExportSVG == originalSVG && updatedExportSVG == updatedOriginalSVG && earlierExportSVG != updatedExportSVG,
                  "Save SVG exports the exact original bytes of the selected earlier or updated chart revision")
        let earlierExportPNG = try await RChartExport.pngData(fromSVG: earlierExportSVG), updatedExportPNG = try await RChartExport.pngData(fromSVG: updatedExportSVG)
        let earlierExportBitmap = NSBitmapImageRep(data: earlierExportPNG), updatedExportBitmap = NSBitmapImageRep(data: updatedExportPNG)
        let earlierIntrinsicSize = NSImage(data: earlierExportSVG)?.size ?? .zero, updatedIntrinsicSize = NSImage(data: updatedExportSVG)?.size ?? .zero
        try check(earlierExportPNG.starts(with: [137, 80, 78, 71, 13, 10, 26, 10]) && updatedExportPNG.starts(with: [137, 80, 78, 71, 13, 10, 26, 10])
                  && earlierIntrinsicSize.width > 0 && earlierIntrinsicSize.height > 0 && updatedIntrinsicSize.width > 0 && updatedIntrinsicSize.height > 0
                  && earlierExportBitmap?.pixelsWide == Int(ceil(earlierIntrinsicSize.width * 2))
                  && earlierExportBitmap?.pixelsHigh == Int(ceil(earlierIntrinsicSize.height * 2))
                  && updatedExportBitmap?.pixelsWide == Int(ceil(updatedIntrinsicSize.width * 2))
                  && updatedExportBitmap?.pixelsHigh == Int(ceil(updatedIntrinsicSize.height * 2))
                  && earlierExportBitmap?.bitsPerSample == 8 && updatedExportBitmap?.bitsPerSample == 8 && earlierExportPNG != updatedExportPNG,
                  "Save PNG exports valid distinct eight-bit images at twice the intrinsic size of each selected chart revision")
        if let folder = ProcessInfo.processInfo.environment["STATSDIRECT_R_EXPORT_QA"] {
            let output = URL(fileURLWithPath: folder, isDirectory: true)
            try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)
            for (name, data) in [("earlier.svg", earlierExportSVG), ("earlier.png", earlierExportPNG),
                                 ("updated.svg", updatedExportSVG), ("updated.png", updatedExportPNG)] {
                try data.write(to: output.appendingPathComponent(name), options: .atomic)
            }
        }

        func chartContextMenu(_ index: Int?) async throws -> NSMenu {
            _ = try await doc.web.callAsyncJavaScript("""
            const target = index === null ? document.getElementById('console-input') : document.querySelectorAll('figure.plot img')[index];
            target.dispatchEvent(new MouseEvent('contextmenu', {bubbles:true, cancelable:true, button:2}));
            await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
            return true;
            """, arguments: ["index": index.map { $0 as Any } ?? NSNull()], in: nil, contentWorld: .page)
            let menu = NSMenu()
            menu.addItem(withTitle: "Standard text command", action: nil, keyEquivalent: "")
            pane.extendChartMenu(menu)
            return menu
        }
        func performChartAction(_ menu: NSMenu, _ prefix: String) throws {
            guard let item = menu.items.first(where: { $0.title.hasPrefix(prefix) }), let action = item.action else {
                throw NSError(domain: "RConsoleIntegration", code: 6, userInfo: [NSLocalizedDescriptionKey: "Missing native chart menu command: " + prefix])
            }
            guard NSApp.sendAction(action, to: item.target, from: item) else { throw CocoaError(.featureUnsupported) }
        }
        func waitForMenuCopy(_ expected: Data, previousChange: Int, label: String) async throws {
            try await wait(label + " SVG and PNG clipboard copy") {
                board.changeCount != previousChange && board.data(forType: nativeSVGType) == expected
                    && board.data(forType: ReportImageClipboard.officeSVGType) == expected
                    && !(board.data(forType: .png)?.isEmpty ?? true)
            }
        }
        let popoutMenu = NSMenu(); popoutMenu.addItem(withTitle: "Browser image command", action: nil, keyEquivalent: "")
        let popoutController = vectorWindow.windowController as! RConsoleSVGWindow
        popoutController.prepareChartMenu(popoutMenu)
        let clipboardBeforePopoutCopy = board.changeCount
        try performChartAction(popoutMenu, "Copy Chart")
        try await waitForMenuCopy(originalSVG, previousChange: clipboardBeforePopoutCopy, label: "Popout chart")
        try check(popoutMenu.items.map(\.title) == ["Copy Chart", "Save Chart as SVG…", "Save Chart as PNG…"]
                  && popoutMenu.items.allSatisfy { ($0.target as? RConsoleSVGWindow) === popoutController && $0.action != nil }
                  && svgClipboardMatches(originalSVG, label: "Popout chart context-menu copy"),
                  "the separate chart window uses the same three native popup commands in order and copies its retained original SVG")
        let earlierChartMenu = try await chartContextMenu(0)
        try check(earlierChartMenu.items.map(\.title) == ["Copy Chart", "Save Chart as SVG…", "Save Chart as PNG…"],
                  "the injected context-menu bridge offers only native Copy Chart, Save SVG and Save PNG in that order")
        let clipboardBeforeEarlierCopy = board.changeCount
        try performChartAction(earlierChartMenu, "Copy Chart")
        try await waitForMenuCopy(originalSVG, previousChange: clipboardBeforeEarlierCopy, label: "Earlier chart context menu")
        try check(svgClipboardMatches(originalSVG, label: "Earlier image context-menu copy"),
                  "right-click Copy on an earlier chart copies that exact original SVG rather than the latest chart")
        _ = try await evaluate(doc, "document.querySelector('figure.plot button').click(); true")
        try await wait("card Open original chart window") { vectorWindow.isKeyWindow }
        try check(vectorWindows().count == 1 && vectorBytes(vectorWindow) == originalSVG,
                  "the retained Open chart card button targets the original chart and reuses its native SVG window")
        viewer.window.makeKeyAndOrderFront(nil)
        try performChartAction(earlierChartMenu, "Save Chart as SVG")
        try await wait("native chart Save SVG panel") { viewer.window.attachedSheet is NSSavePanel }
        let cancelledSave = viewer.window.attachedSheet as! NSSavePanel
        try check(cancelledSave.nameFieldStringValue.hasSuffix(".svg") && cancelledSave.allowedContentTypes.contains { $0.identifier == "public.svg-image" },
                  "right-click Save opens a real SVG save dialog instead of downloading an image-data URL")
        cancelledSave.cancel(nil)
        try await wait("cancelled chart Save panel closes") { viewer.window.attachedSheet == nil }
        try check((try Data(contentsOf: originalPlotURL)) == originalSVG,
                  "cancelling Save SVG leaves the original chart file unchanged")
        try performChartAction(earlierChartMenu, "Save Chart as PNG")
        try await wait("native chart Save PNG panel") { viewer.window.attachedSheet is NSSavePanel }
        let cancelledPNGSave = viewer.window.attachedSheet as! NSSavePanel
        try check(cancelledPNGSave.nameFieldStringValue.hasSuffix(".png") && cancelledPNGSave.allowedContentTypes.contains { $0.identifier == "public.png" },
                  "right-click Save PNG opens a real PNG save dialog for the selected original chart")
        cancelledPNGSave.cancel(nil)
        try await wait("cancelled chart PNG Save panel closes") { viewer.window.attachedSheet == nil }
        try check((try Data(contentsOf: originalPlotURL)) == originalSVG && (try Data(contentsOf: updatedPlotURL)) == updatedOriginalSVG,
                  "cancelling Save PNG preserves both earlier and updated original SVG assets")
        // Successful Save is checked through the real macOS dialog in desktop
        // QA. Forcing a remote NSSavePanel's acceptance bypasses that UI path.
        let updatedChartMenu = try await chartContextMenu(1)
        let clipboardBeforeUpdatedCopy = board.changeCount
        try performChartAction(updatedChartMenu, "Copy Chart")
        try await waitForMenuCopy(updatedOriginalSVG, previousChange: clipboardBeforeUpdatedCopy, label: "Updated chart context menu")
        try check(svgClipboardMatches(updatedOriginalSVG, label: "Updated image context-menu copy"),
                  "the context-menu bridge identifies the updated image separately from its earlier chart version")
        let textMenu = try await chartContextMenu(nil)
        try check(textMenu.items.map(\.title) == ["Standard text command"],
                  "right-clicking ordinary console text retains the supplied standard menu without stale chart actions")
        try await post(doc, "chartContext", fields: ["preview": "data:image/svg+xml;base64,PHN2Zy8+"])
        _ = try await doc.web.callAsyncJavaScript("await new Promise(resolve => requestAnimationFrame(resolve)); return true", arguments: [:], in: nil, contentWorld: .page)
        let unknownMenu = NSMenu(); unknownMenu.addItem(withTitle: "Standard text command", action: nil, keyEquivalent: "")
        pane.extendChartMenu(unknownMenu)
        try check(unknownMenu.items.map(\.title) == ["Standard text command"],
                  "unregistered image previews cannot create native chart commands or access a file")
        let pointerGate = pane.session.workingDirectory.appendingPathComponent("pointer-output-gate")
        try await console(doc, "cat('POINTER_READY\\n'); while (!file.exists('pointer-output-gate')) Sys.sleep(0.02); cat('POINTER_OUTPUT\\n')")
        try await wait("R waiting to emit output during a chart click") {
            (try await renderedOutput(doc)).contains("POINTER_READY\n")
        }
        _ = try await evaluate(doc, """
        (() => {
          const button = document.querySelector('figure.plot button');
          window.__rConsolePointerOpen = button;
          button.dispatchEvent(new PointerEvent('pointerdown', {bubbles:true, pointerId:71, button:0, isPrimary:true}));
          button.focus(); document.dispatchEvent(new Event('selectionchange')); return true;
        })()
        """)
        try Data("go".utf8).write(to: pointerGate, options: .atomic)
        try await expectOutput(doc, "POINTER_OUTPUT\n")
        let survivesOutput = try await doc.web.callAsyncJavaScript("""
        await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
        const button = window.__rConsolePointerOpen;
        return button.isConnected && document.querySelector('figure.plot button') === button;
        """, arguments: [:], in: nil, contentWorld: .page) as? Bool == true
        try check(survivesOutput, "real R output arriving during pointer-down preserves the original chart action until pointer-up")
        _ = try await evaluate(doc, """
        (() => {
          const button = window.__rConsolePointerOpen;
          button.dispatchEvent(new PointerEvent('pointerup', {bubbles:true, pointerId:71, button:0, isPrimary:true}));
          button.click(); delete window.__rConsolePointerOpen; return true;
        })()
        """)
        try await wait("the reused native SVG window") { vectorWindow.isKeyWindow }
        try check(vectorWindows().count == 1 && vectorWindows().first === vectorWindow
                  && vectorBytes(vectorWindow) == originalSVG,
                  "opening an earlier chart after abline reuses its SVG window and preserves that chart version")
        let documentCountBeforeChartClose = viewer.documents.count
        viewer.closeTab()
        try await wait("the SVG window to close") { !vectorWindow.isVisible }
        try check(viewer.documents.count == documentCountBeforeChartClose && viewer.documents.contains { $0 === doc }
                  && pane.session.isRunning,
                  "the native Close command closes the SVG window and retains the R console document and workspace")
        viewer.window.makeKeyAndOrderFront(nil)

        try await console(doc, "cat(paste0('WHEEL_ROW_', seq_len(120), collapse='\\n'), '\\n', sep='')")
        try await expectOutput(doc, "WHEEL_ROW_120\n")
        try await wait("long, scrollable console history") {
            (try await evaluate(doc, "document.getElementById('transcript').scrollHeight > document.getElementById('transcript').clientHeight * 4")) as? Bool == true
        }
        let sourceBeforeWheel = pane.sourceText
        let wheel = try await doc.web.callAsyncJavaScript("""
        const log = document.getElementById('transcript'), input = document.getElementById('console-input');
        const prompt = document.getElementById('prompt'), row = document.querySelector('.input-row');
        const source = StatsDirectRConsole.snapshot().script, history = JSON.stringify(StatsDirectRConsole.snapshot().history);
        const sendWheel = (target, deltaY, deltaMode=0, fields={}) => {
          const event = new WheelEvent('wheel', {bubbles:true, cancelable:true, deltaY, deltaMode, ...fields});
          target.dispatchEvent(event); return event.defaultPrevented;
        };
        const settle = () => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
        StatsDirectRConsole.setMode('console'); input.value = draft;
        input.dispatchEvent(new Event('input', {bubbles:true})); input.focus(); input.setSelectionRange(5,8);
        await settle();
        log.scrollTop = log.scrollHeight;
        const bottom = log.scrollTop, upPrevented = sendWheel(input,-120), afterUp = log.scrollTop;
        const downPrevented = sendWheel(prompt,120), afterDown = log.scrollTop;
        log.scrollTop = 0; const topPrevented = sendWheel(row,-120), atTop = log.scrollTop;
        const middle = Math.min(log.scrollHeight-log.clientHeight, log.clientHeight*2+200);
        log.scrollTop = middle; const pixelPrevented = sendWheel(row,-1,0), pixelDistance = middle-log.scrollTop;
        log.scrollTop = middle; const linePrevented = sendWheel(input,-1,1), lineDistance = middle-log.scrollTop;
        log.scrollTop = middle; const pagePrevented = sendWheel(prompt,-1,2), pageDistance = middle-log.scrollTop;
        const shortDraftPreserved = input.value === draft && document.activeElement === input && input.selectionStart === 5 && input.selectionEnd === 8;
        const unchangedSource = StatsDirectRConsole.snapshot().script === source && JSON.stringify(StatsDirectRConsole.snapshot().history) === history;

        const longDraft = Array.from({length:200},(_,i)=>'# unsent multiline draft '+i).join('\\n');
        input.value = longDraft; input.dispatchEvent(new Event('input',{bubbles:true})); input.focus(); await settle();
        input.scrollTop = (input.scrollHeight-input.clientHeight)/2; log.scrollTop = middle;
        const localInput = input.scrollTop, localLog = log.scrollTop, localPrevented = sendWheel(input,80);
        const textareaLocal = input.scrollHeight > input.clientHeight && !localPrevented && log.scrollTop === localLog && input.scrollTop === localInput && input.value === longDraft;
        input.scrollTop = input.scrollHeight; log.scrollTop = middle;
        const downStart = log.scrollTop, textareaDownPrevented = sendWheel(input,80), textareaDown = log.scrollTop;
        input.scrollTop = 0; log.scrollTop = middle;
        const upStart = log.scrollTop, textareaUpPrevented = sendWheel(input,-80), textareaUp = log.scrollTop;
        const multilinePreserved = input.value === longDraft && document.activeElement === input;
        log.scrollTop = middle; const modifiersStart = log.scrollTop;
        const ignored = [{ctrlKey:true},{metaKey:true},{shiftKey:true},{deltaX:300}].every(fields=>!sendWheel(input,-80,0,fields));
        const modifiersUntouched = ignored && log.scrollTop === modifiersStart && input.value === longDraft;

        StatsDirectRConsole.setMode('script');
        const script = document.getElementById('script-source'), scriptText = script.value, scriptLog = log.scrollTop;
        const scriptPrevented = sendWheel(script,80);
        const scriptUntouched = !scriptPrevented && script.value === scriptText && log.scrollTop === scriptLog && StatsDirectRConsole.snapshot().mode === 'script';
        StatsDirectRConsole.setMode('console'); input.value = draft;
        input.dispatchEvent(new Event('input',{bubbles:true})); input.focus(); input.setSelectionRange(5,8);
        return {
          forwardsUpDown:upPrevented && afterUp < bottom && downPrevented && Math.abs(afterDown-bottom)<1,
          topBounded:!topPrevented && atTop===0,
          units:pixelPrevented && linePrevented && pagePrevented && pixelDistance>0 && lineDistance>pixelDistance*8 && lineDistance<100 && Math.abs(pageDistance-log.clientHeight)<2,
          shortDraftPreserved, unchangedSource, textareaLocal,
          textareaBoundaries:textareaDownPrevented && textareaDown>downStart && textareaUpPrevented && textareaUp<upStart && multilinePreserved,
          modifiersUntouched, scriptUntouched,
          finalSource:StatsDirectRConsole.snapshot().script === source && JSON.stringify(StatsDirectRConsole.snapshot().history) === history
        };
        """, arguments: ["draft":"# unsubmitted draft\nsqrt(144)"], in: nil, contentWorld: .page) as? [String:Any] ?? [:]
        try check(wheel["forwardsUpDown"] as? Bool == true && wheel["topBounded"] as? Bool == true,
                  "wheel input over the prompt, input row and short draft scrolls console history in both directions and respects its top boundary")
        try check(wheel["units"] as? Bool == true, "pixel, line and page wheel deltas scroll console history in their expected units")
        try check(wheel["shortDraftPreserved"] as? Bool == true && wheel["unchangedSource"] as? Bool == true,
                  "prompt wheel scrolling preserves unsent draft text, selection, keyboard focus, script and command history")
        try check(wheel["textareaLocal"] as? Bool == true && wheel["textareaBoundaries"] as? Bool == true,
                  "a multiline draft retains native textarea scrolling until its boundary, then forwards wheel movement to console history")
        try check(wheel["modifiersUntouched"] as? Bool == true && wheel["scriptUntouched"] as? Bool == true,
                  "modified or horizontal wheel gestures and the Script view retain their normal browser behavior")
        try check(wheel["finalSource"] as? Bool == true && pane.sourceText == sourceBeforeWheel,
                  "wheel handling never changes or executes the editable R source")

        try await console(doc, "cat('PALETTE_STDOUT\\n'); warning('PALETTE_WARNING', immediate.=TRUE); stop('PALETTE_ERROR')")
        try await expectOutput(doc, "PALETTE_ERROR")
        // The console model can be ready before the next animation frame enables the input.
        try await wait("rendered palette output and enabled command prompt") {
            (try await evaluate(doc, """
            !document.getElementById('console-input').disabled && document.getElementById('prompt').textContent.trim() === '>' &&
            Array.from(document.querySelectorAll('.output-entry.stdout')).some(x=>x.textContent.includes('PALETTE_STDOUT')) &&
            Array.from(document.querySelectorAll('.output-entry.stderr')).some(x=>x.textContent.includes('PALETTE_WARNING') && x.textContent.includes('PALETTE_ERROR'))
            """)) as? Bool == true
        }
        let palette = try await evaluate(doc, """
        (() => {
          const code = Array.from(document.querySelectorAll('.input-entry:not(.reply) pre:not(.echo-prompt)')).find(x=>x.textContent.includes('PALETTE_STDOUT'));
          const echoPrompt = code?.closest('.input-entry').querySelector('.echo-prompt');
          const stdout = Array.from(document.querySelectorAll('.output-entry.stdout')).find(x=>x.textContent.includes('PALETTE_STDOUT'));
          const stderr = Array.from(document.querySelectorAll('.output-entry.stderr')).find(x=>x.textContent.includes('PALETTE_ERROR'));
          const notice = Array.from(document.querySelectorAll('.notice')).find(x=>x.textContent.includes('NUL character'));
          const reply = Array.from(document.querySelectorAll('.input-entry.reply pre:not(.echo-prompt)')).find(x=>x.textContent.includes('chartreuse-reply-token-741'));
          const prompt = document.getElementById('prompt'), input = document.getElementById('console-input');
          const color = node => node ? getComputedStyle(node).color : '';
          const colors = {code:color(code),echoPrompt:color(echoPrompt),prompt:color(prompt),input:color(input),reply:color(reply),stdout:color(stdout),stderr:color(stderr),notice:color(notice)};
          const scriptBefore = StatsDirectRConsole.snapshot().script;
          StatsDirectRConsole.setMode('script'); colors.script = color(document.getElementById('script-source'));
          StatsDirectRConsole.setMode('console');
          return {
            blue:['code','echoPrompt','prompt','input','reply','script'].every(role=>colors[role]==='rgb(6, 69, 173)'),
            stdout:colors.stdout==='rgb(32, 33, 36)',stderr:colors.stderr==='rgb(163, 36, 36)',notice:colors.notice==='rgb(96, 117, 131)',
            markers:echoPrompt?.textContent.trim()==='>' && prompt.textContent.trim()==='>' && stdout?.textContent.includes('PALETTE_STDOUT') && stderr?.textContent.includes('PALETTE_WARNING') && stderr?.textContent.includes('PALETTE_ERROR') && notice?.textContent.includes('NUL character'),
            sourceUnchanged:StatsDirectRConsole.snapshot().script===scriptBefore,colors
          };
        })()
        """) as? [String:Any] ?? [:]
        if palette["blue"] as? Bool != true || palette["stdout"] as? Bool != true ||
            palette["stderr"] as? Bool != true || palette["notice"] as? Bool != true {
            print("INFO: R console palette: \(palette["colors"] ?? [:])")
        }
        try check(palette["blue"] as? Bool == true,
                  "echoed R code, replies, prompts, current input and Script editor use the shared dark-blue code color")
        try check(palette["stdout"] as? Bool == true && palette["stderr"] as? Bool == true && palette["notice"] as? Bool == true,
                  "real R stdout is near black, warnings and errors are red, and application notices are muted gray")
        try check(palette["markers"] as? Bool == true && palette["sourceUnchanged"] as? Bool == true,
                  "palette roles retain actual R prompt, output and diagnostic text without changing source")

        let originalSession = pane.session.sessionId
        let script = "scriptValue <- saved + 9; cat('SCRIPT_SHARED=', scriptValue, '\\n', sep='')\n"
        _ = try await evaluate(doc, """
        (() => {
          StatsDirectRConsole.setMode('script');
          const source = document.getElementById('script-source');
          source.value = \(try literal(script)); source.setSelectionRange(0,0);
          source.dispatchEvent(new Event('input', {bubbles:true}));
          document.getElementById('run').click(); return true;
        })()
        """)
        try await expectOutput(doc, "SCRIPT_SHARED=50\n")
        try check(pane.sourceText == script && pane.session.sessionId == originalSession,
                  "Run Script uses the existing console workspace without duplicating script text")
        try await console(doc, "cat('SCRIPT_VARIABLE=', scriptValue, '\\n', sep='')")
        try await expectOutput(doc, "SCRIPT_VARIABLE=50\n")

        let scriptBeforeRestart = pane.sourceText, oldEnvelope = try await snapshot(doc), oldGeneration = pane.session.generation
        _ = try await evaluate(doc, "document.getElementById('restart').click(); true")
        try await wait("Restart confirmation") { viewer.window.attachedSheet != nil }
        viewer.window.endSheet(viewer.window.attachedSheet!, returnCode: .alertFirstButtonReturn)
        try await wait("new R generation") { pane.session.generation > oldGeneration }
        try await ready(doc)
        if let directory = pane.session.sessionFolder { sessionFolders.append(directory) }
        let restartedScript = try await snapshot(doc)["script"] as? String
        try check(pane.session.sessionId != originalSession && pane.sourceText == scriptBeforeRestart
                  && restartedScript == scriptBeforeRestart,
                  "Restart creates a fresh workspace and preserves the editable script")
        let clipboardBeforeStaleMenu = board.changeCount
        let windowsBeforeStaleMenu = vectorWindows().count
        for prefix in ["Copy Chart", "Save Chart as SVG", "Save Chart as PNG"] { try performChartAction(earlierChartMenu, prefix) }
        try await post(doc, "chartContext", fields: ["preview": "data:image/svg+xml;base64," + originalSVG.base64EncodedString()], envelope: oldEnvelope)
        _ = try await doc.web.callAsyncJavaScript("await new Promise(resolve => requestAnimationFrame(resolve)); return true", arguments: [:], in: nil, contentWorld: .page)
        let retiredMenu = NSMenu(); retiredMenu.addItem(withTitle: "Standard text command", action: nil, keyEquivalent: "")
        pane.extendChartMenu(retiredMenu)
        try check(board.changeCount == clipboardBeforeStaleMenu && vectorWindows().count == windowsBeforeStaleMenu
                  && viewer.window.attachedSheet == nil && retiredMenu.items.map(\.title) == ["Standard text command"],
                  "Restart retires old Copy, Save SVG, Save PNG and bridge previews without copying or saving charts")
        try check((try Data(contentsOf: originalPlotURL)) == originalSVG && (try Data(contentsOf: updatedPlotURL)) == updatedOriginalSVG
                  && svgClipboardMatches(updatedOriginalSVG, label: "Copied chart after Restart"),
                  "Restart retains both original chart files while the combined SVG and PNG clipboard remains available")
        try await post(doc, "submit", fields: ["source": "staleSentinel <- TRUE", "origin": "console"], envelope: oldEnvelope)
        try await console(doc, "cat('RESTART_CLEAR=', !exists('saved') && !exists('scriptValue') && !exists('staleSentinel'), '\\n', sep='')")
        try await expectOutput(doc, "RESTART_CLEAR=TRUE\n")
        try check(!pane.sourceText.contains("staleSentinel <- TRUE"), "retired-generation bridge commands cannot alter the new workspace or script")
        sessionFolders += try await consoleAIChecks(viewer, doc)
        sessionFolders += try await consoleDocumentChecks(viewer)
        pane.shutdown()
        try check((try Data(contentsOf: originalPlotURL)) == originalSVG && (try Data(contentsOf: updatedPlotURL)) == updatedOriginalSVG
                  && svgClipboardMatches(updatedOriginalSVG, label: "Copied chart after console shutdown"),
                  "closing R retains its original chart assets and leaves both SVG clipboard types and PNG available")

        try await graphicsDeviceChecks(viewer)
        try await reportOutputChecks(viewer)
        try await historyRecallChecks(viewer)
        try await transcriptFollowingChecks(viewer)
        try await sessionGapChecks(viewer)
    }

    @MainActor static func sessionGapChecks(_ viewer: Viewer) async throws {
        sessionFolders += try await consoleQuestionChecks(viewer)
        sessionFolders += try await consoleSessionChecks(viewer)
        let count = try await rConsoleShutdownChecks(
            worker: Bundle.main.bundleURL.appendingPathComponent("Contents/MacOS/RConsoleWorker"),
            bootstrap: viewer.root.appendingPathComponent("R/console-bootstrap.R"),
            workingRoot: FileManager.default.temporaryDirectory,
            privateLibrary: InteractiveRConsole.privateLibrary)
        try check(count > 0, "the real R session shutdown regression checks complete")

        let doc = viewer.makeRConsole(title: "App quit cleanup"), pane = doc.rConsolePane!
        try await makeConsoleVisible(viewer, doc)
        try await ready(doc)
        if let folder = pane.session.sessionFolder { sessionFolders.append(folder) }
        try await console(doc, "repeat Sys.sleep(0.02)")
        try await wait("the app-quit fixture's running worker") { pane.session.state == "busy" }
        var completed = false
        let pending = viewer.prepareConsoleTermination { completed = true }
        try check(pending && !completed && pane.session.state == "stopped",
                  "app quit retires active consoles immediately and defers exit without blocking the main thread")
        try await wait("all R workers and startup probes to finish before app exit", seconds: 5) { completed }
        try check(!RConsoleSession.hasPendingShutdowns,
                  "app quit completion waits for all retired R workers and their internal cleanup")
    }

    @MainActor static func chartZoomChecks(_ window: NSWindow) async throws {
        guard let controller = window.windowController as? RConsoleSVGWindow, let content = window.contentView else {
            throw LegacyReportError("The chart zoom test has no native SVG window.")
        }
        func button(_ identifier: String, in view: NSView) -> NSButton? {
            if let button = view as? NSButton, button.identifier?.rawValue == identifier { return button }
            return view.subviews.compactMap { button(identifier, in: $0) }.first
        }
        guard let zoomIn = button("RChartZoomIn", in: content), let zoomOut = button("RChartZoomOut", in: content),
              let percent = button("RChartZoomPercent", in: content), let fit = button("RChartZoomFit", in: content) else {
            throw LegacyReportError("The chart window has no usable zoom controls.")
        }
        let web = controller.web, original = try Data(contentsOf: controller.fileURL)
        try await wait("enabled chart zoom controls") { zoomIn.isEnabled && fit.isEnabled }
        func frame() async throws {
            _ = try await web.callAsyncJavaScript("await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)));return true", arguments: [:], in: nil, contentWorld: .page)
        }
        func screenshot() async throws -> Data {
            let image = try await web.takeSnapshot(configuration: nil)
            guard let tiff = image.tiffRepresentation else { throw LegacyReportError("The chart zoom snapshot is unavailable.") }
            return tiff
        }
        fit.performClick(nil); try await frame()
        let fitted = try await screenshot()
        zoomIn.performClick(nil); try await frame()
        let enlarged = try await screenshot()
        try check(web.allowsMagnification && web.magnification > 1.2 && percent.title == "125%" && enlarged != fitted,
                  "the native chart Zoom In control visibly enlarges the rendered vector chart and updates its percentage")
        zoomOut.performClick(nil); try await frame()
        try check(abs(web.magnification - 1) < 0.001 && percent.title == "100%",
                  "Zoom Out reverses the chart enlargement without changing its image source")
        web.setMagnification(2, centeredAt: NSPoint(x: web.bounds.midX, y: web.bounds.midY)); try await frame()
        if percent.title != "200%" { print("INFO: Native chart magnification=\(web.magnification), displayed percentage=\(percent.title)"); fflush(stdout) }
        try check(percent.title == "200%", "native magnification changes used by trackpad zoom update the chart percentage")
        func key(_ characters: String, code: UInt16) -> Bool {
            guard let event = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: .command, timestamp: 0,
                windowNumber: window.windowNumber, context: nil, characters: characters,
                charactersIgnoringModifiers: characters, isARepeat: false, keyCode: code) else { return false }
            return web.performKeyEquivalent(with: event)
        }
        let plus = key("=", code: 24), afterPlus = web.magnification
        let minus = key("-", code: 27), afterMinus = web.magnification
        let reset = key("0", code: 29)
        try check(plus && minus && reset && afterPlus > 2 && abs(afterMinus - 2) < 0.001 && abs(web.magnification - 1) < 0.001,
                  "Command-plus, Command-minus and Command-zero operate the chart zoom and Fit controls")
        for _ in 0..<20 { zoomIn.performClick(nil) }
        try check(web.magnification <= 8 && !zoomIn.isEnabled, "chart enlargement has a bounded maximum with a disabled Zoom In control")
        for _ in 0..<40 { zoomOut.performClick(nil) }
        try check(web.magnification >= 0.25 && !zoomOut.isEnabled, "chart reduction has a bounded minimum with a disabled Zoom Out control")
        fit.performClick(nil); try await frame()
        let source = try await web.evaluateJavaScript("document.querySelector('img').src") as? String ?? ""
        let prefix = "data:image/svg+xml;base64,"
        let renderedOriginal = source.hasPrefix(prefix) ? Data(base64Encoded: String(source.dropFirst(prefix.count))) : nil
        try check(web.magnification == 1 && percent.title == "100%" && renderedOriginal == original
                  && (try Data(contentsOf: controller.fileURL)) == original
                  && !web.configuration.defaultWebpagePreferences.allowsContentJavaScript,
                  "Fit restores the complete inert vector chart and all zooming preserves the original SVG bytes for copy and export")
    }

    @MainActor static func historyRecallChecks(_ viewer: Viewer) async throws {
        let continued = "historyReplayCounter <- if (exists('historyReplayCounter')) historyReplayCounter + 1 else 1\ncontinuedValue <- 41\ncat('HISTORY_CONTINUED_READY\\n')\n"
        viewer.openReportInR(text: continued, title: "History recall checks")
        guard let doc = viewer.active, let pane = doc.rConsolePane else {
            throw NSError(domain: "RConsoleIntegration", code: 9, userInfo: [NSLocalizedDescriptionKey: "Continue in R did not open the interactive console"])
        }
        defer { pane.shutdown() }
        try await makeConsoleVisible(viewer, doc)
        try await expectOutput(doc, "HISTORY_CONTINUED_READY\n")
        if let directory = pane.session.sessionFolder { sessionFolders.append(directory) }
        func recall(_ expected: String) async throws -> Bool {
            try await doc.web.callAsyncJavaScript("""
            StatsDirectRConsole.setMode('console');
            const input=document.getElementById('console-input'),draft='# unsent history draft';
            input.value=draft;input.dispatchEvent(new Event('input',{bubbles:true}));input.focus();input.setSelectionRange(draft.length,draft.length);
            input.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowUp',bubbles:true,cancelable:true}));
            const recalled=input.value;
            input.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowDown',bubbles:true,cancelable:true}));
            return recalled===expected&&input.value===draft;
            """, arguments: ["expected": expected], in: nil, contentWorld: .page) as? Bool == true
        }
        func setScript(_ source: String) async throws {
            _ = try await evaluate(doc, """
            (()=>{StatsDirectRConsole.setMode('script');const input=document.getElementById('script-source');
            input.value=\(try literal(source));input.setSelectionRange(0,0);input.dispatchEvent(new Event('input',{bubbles:true}));return true;})()
            """)
            try await wait("edited Script source reaches the native host") { pane.sourceText == source }
        }
        let initialHistory = try await snapshot(doc)["history"] as? [String]
        let continuedRecalled = try await recall(continued)
        try check(initialHistory == [continued] && pane.sourceText == continued && continuedRecalled,
                  "Continue in R executes and recalls the complete multiline batch through Up and Down without duplicating its Script source")
        let unexecuted = "unexecutedHistorySentinel <- TRUE\n# This source has not been run\n"
        try await setScript(unexecuted)
        try check((try await snapshot(doc))["history"] as? [String] == [continued]
                  && !pane.outputText.contains("unexecutedHistorySentinel"),
                  "editing an unexecuted Script does not add it or internal startup work to command history")
        let script = "scriptReplayCounter <- if (exists('scriptReplayCounter')) scriptReplayCounter + 1 else 1\nscriptValue <- continuedValue + 1\nhistoryAnswer <- readline('History answer? ')\ncat('HISTORY_SCRIPT=', scriptValue, '\\n', sep='')\n"
        try await setScript(script)
        _ = try await evaluate(doc, "document.getElementById('run').click(); true")
        try await wait("history Script readline request") { (try await snapshot(doc))["state"] as? String == "input" }
        let answer = "history-answer-must-not-be-source"
        try await console(doc, answer)
        try await expectOutput(doc, "HISTORY_SCRIPT=42\n")
        let scriptRecalled = try await recall(script)
        try check((try await snapshot(doc))["history"] as? [String] == [continued, script]
                  && pane.sourceText == script && !pane.sourceText.contains(answer) && scriptRecalled,
                  "Run Script recalls its whole multiline batch while excluding readline answers and preserving the single editable source")
        let command = "historyConsoleCounter <- if (exists('historyConsoleCounter')) historyConsoleCounter + 1 else 1; cat('HISTORY_CONSOLE_READY\\n')"
        try await console(doc, command)
        try await expectOutput(doc, "HISTORY_CONSOLE_READY\n")
        try await setScript(unexecuted)
        let historyBeforeReload = try await snapshot(doc)["history"] as? [String], outputBeforeReload = try await renderedOutput(doc)
        let sessionBeforeReload = pane.session.sessionId, commandBeforeReload = pane.session.commandId
        let previousTimeOrigin = try await evaluate(doc, "performance.timeOrigin") as? Double ?? 0
        pane.load()
        try await wait("history renderer reload and replay") {
            let origin = try? await evaluate(doc, "performance.timeOrigin") as? Double
            let state = try await snapshot(doc)
            return !doc.web.isLoading && (origin ?? 0) > previousTimeOrigin && state["state"] as? String == "ready"
                && state["script"] as? String == unexecuted && state["history"] as? [String] == historyBeforeReload
        }
        try await makeConsoleVisible(viewer, doc)
        let outputAfterReload = try await renderedOutput(doc), commandRecalled = try await recall(command)
        try check(historyBeforeReload == [continued, script, command] && pane.sourceText == unexecuted
                  && pane.session.sessionId == sessionBeforeReload && pane.session.commandId == commandBeforeReload
                  && outputAfterReload == outputBeforeReload && commandRecalled,
                  "renderer recovery retains executed console and Script history, current unexecuted edits and output without submitting R again")
        try await console(doc, "stopifnot(historyReplayCounter == 1, scriptReplayCounter == 1, historyConsoleCounter == 1, !exists('unexecutedHistorySentinel')); cat('HISTORY_RELOAD_NO_RERUN\\n')")
        try await expectOutput(doc, "HISTORY_RELOAD_NO_RERUN\n")
        try check(true, "history recovery preserves the live R workspace and runs no previous batch or unexecuted edit")
    }

    @MainActor static func transcriptFollowingChecks(_ viewer: Viewer) async throws {
        let doc = viewer.newDocument(kind: "console-scroll-fixture", title: "Console scroll fixture"), bridge = ConsoleScrollBridge()
        doc.web.configuration.userContentController.add(bridge, name: "statsDirectRConsole")
        defer {
            doc.web.configuration.userContentController.removeScriptMessageHandler(forName: "statsDirectRConsole")
            viewer.remove(doc)
        }
        doc.web.loadFileURL(viewer.root.appendingPathComponent("RConsole/index.html"), allowingReadAccessTo: viewer.root)
        try await makeConsoleVisible(viewer, doc)
        try await wait("worker-free console renderer") { try await evaluate(doc, "typeof window.StatsDirectRConsole?.snapshot === 'function'") as? Bool == true }
        _ = try await evaluate(doc, """
        (()=>{
          const descriptor=Object.getOwnPropertyDescriptor(HTMLImageElement.prototype,'src');
          const f=window.__scrollFixture={descriptor,pending:[],generation:-1,seq:0,source:'preserved <- 42\\n# Scroll fixture source\\n'};
          Object.defineProperty(HTMLImageElement.prototype,'src',{...descriptor,set(value){
            if(typeof value==='string'&&value.startsWith('data:image/'))f.pending.push({image:this,value});else descriptor.set.call(this,value);
          }});
          f.send=event=>StatsDirectRConsole.receive({protocolVersion:1,sessionId:'scroll-fixture',generation:f.generation,seq:++f.seq,...event});
          f.output=Array.from({length:150},(_,i)=>'Scroll fixture line '+i).join('\\n');
          f.addPlot=()=>f.send({type:'plot',plotId:'delayed-'+f.generation,revision:3,mime:'image/svg+xml',label:'Delayed SVG',preview:'data:image/svg+xml;base64,'+btoa('<svg xmlns="http://www.w3.org/2000/svg" width="800" height="1800"><rect width="800" height="1800" fill="lightblue"/></svg>')});
          f.begin=(plot=true,clear=true)=>{
            getSelection().removeAllRanges();document.dispatchEvent(new Event('selectionchange'));
            const input=document.getElementById('console-input'),log=document.getElementById('transcript');
            input.value='';input.dispatchEvent(new Event('input',{bubbles:true}));
            if(clear){StatsDirectRConsole.clearOutput();log.scrollTop=log.scrollHeight;log.dispatchEvent(new Event('scroll'));}
            f.generation++;f.seq=0;f.send({type:'session',script:f.source,capabilities:{openPlot:true,copyPlot:true}});
            f.send({type:'state',state:'ready'});f.send({type:'output',stream:'stdout',text:f.output});if(plot)f.addPlot();
          };
          f.position=()=>document.getElementById('transcript').scrollTop;
          f.gap=()=>{const log=document.getElementById('transcript');return log.scrollHeight-log.scrollTop-log.clientHeight;};
          f.begin();
        })()
        """)
        func frames() async throws {
            _ = try await doc.web.callAsyncJavaScript("await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)));return true", arguments: [:], in: nil, contentWorld: .page)
        }
        func followEnd() async throws {
            _ = try await evaluate(doc, "(()=>{const log=document.getElementById('transcript');log.scrollTop=0;log.dispatchEvent(new Event('scroll'));log.scrollTop=log.scrollHeight;log.dispatchEvent(new Event('scroll'));return true})()")
            try await frames()
        }
        func begin() async throws -> Int {
            _ = try await evaluate(doc, "window.__scrollFixture.begin(); true")
            try await frames(); try await followEnd()
            return try await pending()
        }
        func pending() async throws -> Int {
            let index = try await evaluate(doc, "window.__scrollFixture.pending.length-1") as? Int ?? -1
            guard index >= 0, try await evaluate(doc, "window.__scrollFixture.pending[\(index)].image.isConnected&&!window.__scrollFixture.pending[\(index)].image.hasAttribute('src')") as? Bool == true else {
                throw NSError(domain: "RConsoleIntegration", code: 10, userInfo: [NSLocalizedDescriptionKey: "The scroll fixture did not retain a genuinely undecoded current SVG image"])
            }
            return index
        }
        func release(_ index: Int) async throws {
            _ = try await doc.web.callAsyncJavaScript("const f=window.__scrollFixture,p=f.pending[index];f.descriptor.set.call(p.image,p.value);await p.image.decode();return true", arguments: ["index": index], in: nil, contentWorld: .page)
            try await frames()
        }
        func result(_ source: String) async throws -> Bool { try await evaluate(doc, source) as? Bool == true }
        try await frames(); try await followEnd()
        let first = try await pending()
        _ = try await evaluate(doc, "(()=>{const input=document.getElementById('console-input');input.value=Array.from({length:30},(_,i)=>'Unsent draft '+i).join('\\n');input.dispatchEvent(new Event('input',{bubbles:true}));return true})()")
        try await release(first)
        try check(try await result("window.__scrollFixture.gap()<=2&&document.getElementById('console-input').clientHeight>=140"),
                  "a genuinely delayed SVG decode and multiline draft growth keep a following reader at the final console bottom")
        try check(try await result("(()=>{const f=window.__scrollFixture,s=StatsDirectRConsole.snapshot(),card=document.querySelector('figure.plot');return s.script===f.source&&s.history.length===0&&card.dataset.plotId==='delayed-'+f.generation&&card.dataset.revision==='3'&&Array.from(card.querySelectorAll('button')).map(b=>b.textContent).join('|')==='Open chart|Copy chart'})()")
                  && doc.rConsolePane == nil && bridge.messages.allSatisfy { !["submit", "inputReply"].contains($0["action"] as? String ?? "") },
                  "scroll following preserves script, history, exact chart identity and Open/Copy controls without starting or submitting native R")
        let upward = try await begin()
        _ = try await evaluate(doc, "(()=>{const f=window.__scrollFixture,log=document.getElementById('transcript');log.scrollTop-=200;log.dispatchEvent(new Event('scroll'));f.before=f.position();return true})()")
        try await release(upward)
        try check(try await result("Math.abs(window.__scrollFixture.position()-window.__scrollFixture.before)<=2&&window.__scrollFixture.gap()>200"),
                  "scrolling up before delayed chart decoding preserves the reader's chosen position")
        let selected = try await begin()
        _ = try await evaluate(doc, "(()=>{const f=window.__scrollFixture,range=document.createRange(),node=document.querySelector('.output-entry').firstChild;range.setStart(node,0);range.setEnd(node,19);getSelection().addRange(range);document.dispatchEvent(new Event('selectionchange'));f.selected=getSelection().toString();f.before=f.position();return true})()")
        try await release(selected)
        try check(try await result("getSelection().toString()===window.__scrollFixture.selected&&Math.abs(window.__scrollFixture.position()-window.__scrollFixture.before)<=2"),
                  "delayed chart layout leaves selected transcript text and its reading position intact")
        let pressed = try await begin()
        _ = try await evaluate(doc, "(()=>{const f=window.__scrollFixture;document.querySelector('figure.plot').dispatchEvent(new PointerEvent('pointerdown',{bubbles:true,pointerId:91,button:0,buttons:1}));f.before=f.position();return true})()")
        try await release(pressed)
        try check(try await result("Math.abs(window.__scrollFixture.position()-window.__scrollFixture.before)<=2"),
                  "a held pointer prevents a delayed chart from moving the transcript underneath the press")
        _ = try await evaluate(doc, "document.dispatchEvent(new PointerEvent('pointerup',{bubbles:true,pointerId:91,button:0,buttons:0}));true")
        let detached = try await begin()
        _ = try await evaluate(doc, "window.__scrollFixture.begin(false);true")
        try await frames()
        _ = try await evaluate(doc, "(()=>{const f=window.__scrollFixture,log=document.getElementById('transcript');log.scrollTop=100;log.dispatchEvent(new Event('scroll'));f.before=f.position();return true})()")
        try await release(detached)
        try check(try await result("!window.__scrollFixture.pending[\(detached)].image.isConnected&&Math.abs(window.__scrollFixture.position()-window.__scrollFixture.before)<=2&&document.querySelectorAll('figure.plot').length===0"),
                  "a detached earlier SVG cannot scroll or restore a chart in the next console generation")
        _ = try await evaluate(doc, "(()=>{const f=window.__scrollFixture;StatsDirectRConsole.clearOutput();f.send({type:'output',stream:'stdout',text:f.output});f.addPlot();return true})()")
        try await frames(); try await release(try await pending())
        try check(try await result("window.__scrollFixture.gap()<=2"),
                  "Clear Output restores following for the next decoded chart after reading earlier lines")
        _ = try await evaluate(doc, "(()=>{const log=document.getElementById('transcript');log.scrollTop=100;log.dispatchEvent(new Event('scroll'));window.__scrollFixture.begin(true,false);return true})()")
        try await frames(); try await release(try await pending())
        try check(try await result("window.__scrollFixture.gap()<=2"),
                  "a new console generation follows its final chart even when the previous generation was scrolled up")
        _ = try await evaluate(doc, "StatsDirectRConsole.setMode('script');document.getElementById('run').click();window.__scrollFixture.send({type:'state',state:'ready'});true")
        try await frames()
        try await wait("recorded Script submission in the worker-free fixture") { bridge.messages.filter { $0["action"] as? String == "submit" }.count == 1 }
        try check(try await result("StatsDirectRConsole.snapshot().mode==='console'&&window.__scrollFixture.gap()<=2")
                  && bridge.messages.first { $0["action"] as? String == "submit" }?["source"] as? String == "preserved <- 42\n# Scroll fixture source\n",
                  "Script Run returns to Console at the bottom without hidden layout cancelling following")
        _ = try await evaluate(doc, "(()=>{const f=window.__scrollFixture,log=document.getElementById('transcript');log.scrollTop=100;log.dispatchEvent(new Event('scroll'));f.before=f.position();StatsDirectRConsole.setMode('script');document.getElementById('run').click();f.send({type:'state',state:'ready'});return true})()")
        try await frames()
        try check(try await result("StatsDirectRConsole.snapshot().mode==='console'&&Math.abs(window.__scrollFixture.position()-window.__scrollFixture.before)<=2"),
                  "Script Run preserves an intentionally earlier Console reading position")
        let submissionsBeforeConsole = bridge.messages.filter { $0["action"] as? String == "submit" }.count
        _ = try await evaluate(doc, """
        (()=>{const f=window.__scrollFixture,input=document.getElementById('console-input');
        input.value='';input.dispatchEvent(new Event('input',{bubbles:true}));
        input.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}));return true;})()
        """)
        try await frames()
        try check(try await result("Math.abs(window.__scrollFixture.position()-window.__scrollFixture.before)<=2")
                  && bridge.messages.filter { $0["action"] as? String == "submit" }.count == submissionsBeforeConsole,
                  "an empty console submission leaves the earlier reading position and native command count unchanged")
        _ = try await evaluate(doc, """
        (()=>{const f=window.__scrollFixture,input=document.getElementById('console-input');
        input.value='print(42)';input.dispatchEvent(new Event('input',{bubbles:true}));
        input.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}));
        f.send({type:'inputEcho',origin:'console',text:'print(42)'});
        f.send({type:'output',stream:'stdout',text:'\\nNEW_CONSOLE_RESULT 42\\n'+f.output});
        f.send({type:'state',state:'ready'});return true;})()
        """)
        try await frames()
        try check(try await result("window.__scrollFixture.gap()<=2&&document.getElementById('console-input').value===''&&StatsDirectRConsole.snapshot().history.at(-1)==='print(42)'")
                  && bridge.messages.filter { $0["action"] as? String == "submit" }.count == submissionsBeforeConsole + 1,
                  "pressing Enter for an explicit console command resumes following and brings its new results into view after reading earlier output")
        _ = try await evaluate(doc, """
        (()=>{const f=window.__scrollFixture,log=document.getElementById('transcript');
        log.scrollTop=100;log.dispatchEvent(new Event('scroll'));f.before=f.position();
        f.send({type:'output',stream:'stdout',text:'\\nBACKGROUND_OUTPUT\\n'+f.output});return true;})()
        """)
        try await frames()
        try check(try await result("Math.abs(window.__scrollFixture.position()-window.__scrollFixture.before)<=2"),
                  "background output still preserves an intentionally earlier reading position after explicit console following")
        _ = try await evaluate(doc, "window.__scrollFixture.send({type:'inputRequested',requestId:'scroll-answer',prompt:'Answer? '});true")
        try await frames()
        _ = try await evaluate(doc, """
        (()=>{const f=window.__scrollFixture,input=document.getElementById('console-input');
        input.value='yes';input.dispatchEvent(new Event('input',{bubbles:true}));
        input.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}));
        f.send({type:'inputEcho',origin:'input',text:'yes'});f.send({type:'output',stream:'stdout',text:'\\nREPLY_RESULT\\n'+f.output});
        f.send({type:'state',state:'ready'});return true;})()
        """)
        try await frames()
        try check(try await result("window.__scrollFixture.gap()<=2&&!StatsDirectRConsole.snapshot().history.includes('yes')")
                  && bridge.messages.contains { $0["action"] as? String == "inputReply" && $0["text"] as? String == "yes" },
                  "an explicitly submitted R answer follows its resulting output while staying out of executable history")
        _ = try await evaluate(doc, "(()=>{const f=window.__scrollFixture;Object.defineProperty(HTMLImageElement.prototype,'src',f.descriptor);document.dispatchEvent(new PointerEvent('pointercancel',{bubbles:true,pointerId:91}));getSelection().removeAllRanges();delete window.__scrollFixture;return true})()")
    }

    @MainActor static func reportOutputChecks(_ viewer: Viewer) async throws {
        let other = viewer.makeReport(), destination = viewer.makeReport()
        let source = """
        # SCRIPT_SOURCE_NOT_REPORT_OUTPUT
        cat('keep & <text>\\n')
        plot(1:3, pch=16); dev.off(); plot(1:3, pch=16); dev.off()
        """
        let doc = viewer.makeRScript(script: source, title: "Worksheet AI example", allowReportOutput: true)
        let pane = doc.rConsolePane!
        defer { viewer.remove(doc); viewer.remove(destination); viewer.remove(other) }
        try await makeConsoleVisible(viewer, doc)
        try await ready(doc)
        guard let directory = pane.session.sessionFolder else { throw CocoaError(.fileNoSuchFile) }
        sessionFolders.append(directory)
        try check(try await evaluate(doc, "document.getElementById('add-output-to-report').hidden && document.getElementById('report-run').hidden") as? Bool == true,
                  "worksheet AI review starts in Script with the report action and picker available only in Console")
        try await wait("the Script Run button and reviewed code are displayed") {
            try await evaluate(doc, "!document.getElementById('run').disabled && document.getElementById('script-source').value.includes('SCRIPT_SOURCE_NOT_REPORT_OUTPUT')") as? Bool == true
        }
        _ = try await evaluate(doc, "document.getElementById('run').click(); true")
        try await expectOutput(doc, "keep & <text>")
        try await wait("two real R chart previews and a single reportable run") {
            try await evaluate(doc, """
                (() => {
                  const charts = [...document.querySelectorAll('figure.plot img')], add = document.getElementById('add-output-to-report');
                  const picker = document.getElementById('report-run');
                  return charts.length === 2 && charts.every(img => img.complete && img.naturalWidth > 0) && !add.hidden && !add.disabled
                    && picker.hidden && picker.options.length === 1;
                })()
                """) as? Bool == true
        }
        try check(true, "one reportable run enables Add output to report without showing a picker")
        try await console(doc, "cat('LATEST_REPORT_RUN\\n')")
        try await expectOutput(doc, "LATEST_REPORT_RUN")
        try await console(doc, "invisible(NULL)")
        try await ready(doc)

        func waitForChoices(_ newest: Int, _ earlier: Int) async throws {
            try await wait("two retained R report choices with the newest output-bearing run selected") {
                try await evaluate(doc, """
                    (() => {
                      const picker = document.getElementById('report-run'), add = document.getElementById('add-output-to-report');
                      return !picker.hidden && !picker.disabled && !add.disabled && picker.selectedIndex === 0 && picker.options.length === 2
                        && picker.options[0].textContent.startsWith('Run \(newest) · ') && picker.options[1].textContent.startsWith('Run \(earlier) · ');
                    })()
                    """) as? Bool == true
            }
        }
        // Each export clicks twice at once: the page dims the button and the picker on the first click, so the
        // second cannot be sent and then dropped by the host; both come back when the host says it has finished.
        func exportRun(_ index: Int? = nil, entryCount: Int) async throws {
            let choose = index.map { "document.getElementById('report-run').selectedIndex = \($0); " } ?? ""
            let dimmed = try await evaluate(doc, choose + """
                (() => {
                  const add = document.getElementById('add-output-to-report'), picker = document.getElementById('report-run');
                  add.click();
                  const dimmed = add.disabled && picker.disabled && add.getAttribute('aria-busy') === 'true';
                  add.click();
                  return dimmed;
                })()
                """) as? Bool == true
            try check(dimmed, "Add output to report and the run picker are dimmed as soon as the button is clicked")
            try await wait("one chosen R run reaches the last selected report") {
                !destination.web.isLoading && destination.reportEntries?.count == entryCount
            }
            try await wait("Add output to report is available again once the report has the output") {
                try await evaluate(doc, """
                    (() => {
                      const add = document.getElementById('add-output-to-report'), picker = document.getElementById('report-run');
                      return !add.disabled && !picker.disabled && add.getAttribute('aria-busy') === 'false';
                    })()
                    """) as? Bool == true
            }
            try check(destination.reportEntries?.count == entryCount, "a second click during the addition adds nothing more")
        }
        func lastReportMatches(_ condition: String) async throws -> Bool {
            try await evaluate(destination, """
                (() => {
                  const report = document.querySelector('.report-entry:last-of-type');
                  return !!report && (\(condition));
                })()
                """) as? Bool == true
        }

        try await waitForChoices(2, 1)
        try await exportRun(entryCount: 1)
        let newestMatches = try await lastReportMatches("""
            report.textContent.includes('LATEST_REPORT_RUN') && report.textContent.includes('· Run 2 (console command)')
            && !report.textContent.includes('keep & <text>') && !report.querySelector('svg')
            """)
        try check(viewer.active === destination && other.reportEntries?.isEmpty == true && newestMatches,
                  "Add output defaults to the latest run with output, skips a silent run and uses the last selected report")

        try await makeConsoleVisible(viewer, doc)
        let previousTimeOrigin = try await evaluate(doc, "performance.timeOrigin") as? Double ?? 0
        pane.load()
        try await wait("the R console renderer is replaced before restoring the run picker") {
            let time = try? await evaluate(doc, "performance.timeOrigin") as? Double
            return !doc.web.isLoading && (time ?? 0) > previousTimeOrigin
        }
        try await ready(doc)
        try await waitForChoices(2, 1)
        let repeated = try await evaluate(doc, """
            (() => {
              const [first, second] = [...document.querySelectorAll('figure.plot img')].map(img => {
                const parsed = new DOMParser().parseFromString(atob(img.src.split(',')[1]), 'image/svg+xml');
                return new Set([...parsed.querySelectorAll('[id]')].map(node => node.id));
              });
              return [...first].some(id => second.has(id));
            })()
            """) as? Bool ?? false
        try check(repeated, "the two real R charts reuse source SVG IDs")
        try await exportRun(1, entryCount: 2)
        let checkResult = try await evaluate(destination, #"""
            (() => {
              const report = document.querySelector('.report-entry:last-of-type'), charts = [...report.querySelectorAll('svg')];
              const ids = charts.map(chart => new Set([...chart.querySelectorAll('[id]')].map(node => node.id)));
              const scoped = charts.every((chart, index) => [...chart.querySelectorAll('*')].every(node =>
                [...node.attributes].every(attr => [...attr.value.matchAll(/url\(#([^)]*)\)/g)].every(ref => ids[index].has(ref[1])))));
              return report.textContent.includes('keep & <text>') && report.textContent.includes('· Run 1 (script)')
                && report.querySelector('text')?.namespaceURI !== 'http://www.w3.org/1999/xhtml'
                && !report.textContent.includes('LATEST_REPORT_RUN') && !report.textContent.includes('SCRIPT_SOURCE_NOT_REPORT_OUTPUT')
                && charts.length === 2 && ids.every(set => set.size > 0) && [...ids[0]].every(id => !ids[1].has(id)) && scoped;
            })()
            """#) as? Bool == true
        try check(checkResult, "the earlier run remains selectable after renderer reload and exports only its text and two separately isolated SVG charts")
        try await makeConsoleVisible(viewer, doc)
        let stale: [String: Any] = ["sessionId": "stale session", "generation": 0]
        let realID = try await evaluate(doc, "document.getElementById('report-run').value") as? String ?? ""
        try await post(doc, "addOutputToReport", fields: ["commandId": realID], envelope: stale)
        try await post(doc, "addOutputToReport", fields: ["commandId": "unknown"])
        try await Task.sleep(nanoseconds: 200_000_000)
        try check(destination.reportEntries?.count == 2 && other.reportEntries?.isEmpty == true,
                  "stale and unknown R run requests cannot add another report entry")
        try check(try await evaluate(doc, "(() => { const add = document.getElementById('add-output-to-report'); return !add.disabled && add.getAttribute('aria-busy') === 'false'; })()") as? Bool == true,
                  "a declined request leaves Add output to report available")

        // Windows holds its report editor's reply to see the toolbar while the report has not yet taken the output.
        // Here the report takes the output when its conversion returns, so that is what is held.
        final class HeldConversion { var count = 0; var release: CheckedContinuation<Void, Never>? }
        let held = HeldConversion()
        ReportImporter.holdForTesting = { held.count += 1; await withCheckedContinuation { held.release = $0 } }
        func reportControls(dimmed: Bool) async throws -> Bool {
            try await evaluate(doc, """
                (() => {
                  const add = document.getElementById('add-output-to-report'), picker = document.getElementById('report-run');
                  return add.disabled === \(dimmed) && picker.disabled === \(dimmed) && add.getAttribute('aria-busy') === '\(dimmed)';
                })()
                """) as? Bool == true
        }
        _ = try await evaluate(doc, "document.getElementById('add-output-to-report').click(); true")
        do {
            defer { ReportImporter.holdForTesting = nil; held.release?.resume(); held.release = nil }
            try await wait("the addition reaches the report and is held there") { held.release != nil }
            let dimmedWhileHeld = try await reportControls(dimmed: true)
            try check(dimmedWhileHeld && destination.reportEntries?.count == 2,
                      "Add output to report and the run picker stay dimmed while the report has not yet taken the output")
            try await post(doc, "addOutputToReport", fields: ["commandId": realID])
            try await Task.sleep(nanoseconds: 200_000_000)
            let dimmedAfterSecond = try await reportControls(dimmed: true)
            try check(held.count == 1 && dimmedAfterSecond && destination.reportEntries?.count == 2,
                      "a second request during a held addition starts nothing and does not end the wait")
            let heldTimeOrigin = try await evaluate(doc, "performance.timeOrigin") as? Double ?? 0
            pane.load()
            try await wait("the R console renderer is replaced during the held addition") {
                let time = try? await evaluate(doc, "performance.timeOrigin") as? Double
                return !doc.web.isLoading && (time ?? 0) > heldTimeOrigin
            }
            try await ready(doc)
            try await wait("a console reloaded during the addition lists its runs again") {
                try await evaluate(doc, "document.getElementById('report-run').options.length === 2") as? Bool == true
            }
            let dimmedAfterReload = try await reportControls(dimmed: true)
            try check(held.count == 1 && dimmedAfterReload && destination.reportEntries?.count == 2,
                      "a console reloaded during a held addition comes back dimmed, with nothing added")
        }
        try await wait("the held output reaches the report once it is released") { destination.reportEntries?.count == 3 }
        try await wait("Add output to report returns after the held addition") { try await reportControls(dimmed: false) }
        try await Task.sleep(nanoseconds: 200_000_000)
        try check(held.count == 1 && destination.reportEntries?.count == 3 && other.reportEntries?.isEmpty == true,
                  "a held addition adds its output exactly once")

        // An addition the console cannot supply must also bring the controls back, with nothing added.
        try await makeConsoleVisible(viewer, doc)
        let refusalArmed = try await evaluate(doc, """
            (() => {
              const api = window.StatsDirectRConsole, real = api.reportOutput;
              api.reportOutput = () => { api.reportOutput = real; return {entries: []}; };
              document.getElementById('add-output-to-report').click();
              return api.reportOutput !== real || document.getElementById('add-output-to-report').disabled;
            })()
            """) as? Bool == true
        try check(refusalArmed, "the console is asked for output it will not supply")
        try await wait("a refused addition says why") { viewer.status.stringValue == "The chosen R run has no output left in the console." }
        try await wait("Add output to report returns after a refused addition") { try await reportControls(dimmed: false) }
        try check(destination.reportEntries?.count == 3 && viewer.active === doc,
                  "a refused addition leaves the report as it was and the console in front")

        _ = try await evaluate(doc, "StatsDirectRConsole.clearOutput(); true")
        try await wait("report-run choices clear with the old transcript") {
            try await evaluate(doc, "document.getElementById('add-output-to-report').disabled && document.getElementById('report-run').options.length === 0") as? Bool == true
        }
        let budget = 200_000
        let line = String(repeating: "x", count: 79) + "\n"
        let lastRow = "TAIL_ORIGINAL_LAST_ROW\n"
        let longOutput = "TAIL_ORIGINAL_FIRST_ROW\n" + String(repeating: line, count: 2_625) + lastRow
        try await console(doc, "cat(paste0('TAIL_ORIGINAL_FIRST_ROW\\n', strrep(paste0(strrep('x', 79L), '\\n'), 2625L), 'TAIL_ORIGINAL_LAST_ROW\\n'))")
        try await expectOutput(doc, lastRow)
        try check(try await renderedOutput(doc) == String(longOutput.suffix(budget)),
                  "a real R command exceeding the transcript budget retains its latest output")

        let nextOutput = "TAIL_NEXT_COMMAND_RESULT\n"
        let nextCommand = "cat('TAIL_NEXT_COMMAND_RESULT\\n')"
        try await console(doc, nextCommand)
        try await expectOutput(doc, nextOutput)
        let keptCount = budget - nextCommand.utf16.count - nextOutput.utf16.count
        let expectedEarlier = String(longOutput.suffix(keptCount))
        try await waitForChoices(5, 4)
        let displayed = try await evaluate(doc, "[...document.querySelectorAll('pre.output-entry')].map(node => node.textContent).join('')") as? String
        try check(displayed == expectedEarlier + nextOutput, "the next real R command keeps the earlier visible output tail and adds its own result")
        try await exportRun(1, entryCount: 4)
        let reported = try await evaluate(destination, "[...document.querySelectorAll('.report-entry:last-of-type pre')].map(node => node.textContent).join('')") as? String
        let hasOmissionNotice = try await lastReportMatches("report.textContent.includes('Some output or charts from this run are unavailable in the console.')")
        try check(reported == expectedEarlier && hasOmissionNotice,
                  "exporting a truncated earlier run retains only its visible tail and includes its omission notice")

        try await makeConsoleVisible(viewer, doc)
        try await console(doc, "cat('BEFORE_RUN_CLEAR\\n'); while(!file.exists('continue-report-test')) Sys.sleep(0.05); cat('AFTER_RUN_CLEAR\\n'); Sys.sleep(30)")
        try await wait("real R output before clearing during a run") {
            let output = try await renderedOutput(doc)
            return pane.session.isBusy && output.contains("BEFORE_RUN_CLEAR")
        }
        _ = try await evaluate(doc, "StatsDirectRConsole.clearOutput(); true")
        try await wait("old output is cleared while the same R run remains active") {
            let output = try await renderedOutput(doc)
            return pane.session.isBusy && output.isEmpty
        }
        // R looks for the file in its working directory.
        let gate = pane.session.workingDirectory.appendingPathComponent("continue-report-test")
        try Data().write(to: gate)
        defer { try? FileManager.default.removeItem(at: gate) }
        try await wait("output after clearing the live R run") {
            let output = try await renderedOutput(doc)
            return pane.session.isBusy && output.contains("AFTER_RUN_CLEAR")
        }
        _ = try await evaluate(doc, "document.getElementById('stop').click(); true")
        try await expectOutput(doc, "AFTER_RUN_CLEAR")
        try await wait("the interrupted run is the only export choice") {
            try await evaluate(doc, "document.getElementById('report-run').options.length === 1 && !document.getElementById('add-output-to-report').disabled") as? Bool == true
        }
        try await exportRun(entryCount: 5)
        try check(try await lastReportMatches("""
                  report.textContent.includes('AFTER_RUN_CLEAR') && !report.textContent.includes('BEFORE_RUN_CLEAR')
                  && report.textContent.includes('This R run was interrupted.')
                  && report.textContent.includes('Some output or charts from this run are unavailable in the console.')
                  """),
                  "an interrupted run reports both its status and output lost when the transcript was cleared")
    }

    @MainActor static func graphicsDeviceChecks(_ viewer: Viewer) async throws {
        let doc = viewer.makeRConsole(title: "Graphics device checks"), pane = doc.rConsolePane!
        defer { pane.shutdown() }
        try await makeConsoleVisible(viewer, doc)
        try await ready(doc)
        // Files R names without a folder go in R's working directory; the console's own folder holds its chart files.
        let directory = pane.session.workingDirectory
        if let own = pane.session.sessionFolder { sessionFolders.append(own) }
        try await narrowConsoleChecks(viewer, doc)

        var command = 0
        func renderedPlotsReady() async throws {
            try await wait("rendered graphics-device previews match the retained transcript") {
                try await evaluate(doc, """
                (() => {
                  const images = Array.from(document.querySelectorAll('figure.plot img'));
                  const expected = StatsDirectRConsole.snapshot().transcript.filter(entry => entry.kind === 'plot').length;
                  return images.length === expected && images.every(image => image.complete && image.naturalWidth > 0);
                })()
                """) as? Bool == true
            }
        }
        func newPlots(_ source: String) async throws -> [Data] {
            try await renderedPlotsReady()
            let previous = try await evaluate(doc, "document.querySelectorAll('figure.plot img').length") as? Int ?? 0
            command += 1
            let marker = "DEVICE_CASE_\(command)_FINISHED"
            try await console(doc, source + "; cat('\(marker)\\n')")
            try await expectOutput(doc, marker + "\n")
            try await renderedPlotsReady()
            let sources = try await evaluate(doc, "Array.from(document.querySelectorAll('figure.plot img')).slice(\(previous)).map(image => image.src)") as? [String] ?? []
            return try sources.map { source in
                let prefix = "data:image/svg+xml;base64,"
                guard source.hasPrefix(prefix), let data = Data(base64Encoded: String(source.dropFirst(prefix.count))) else {
                    throw NSError(domain: "RConsoleIntegration", code: 8, userInfo: [NSLocalizedDescriptionKey: "A graphics-device preview is not original SVG"])
                }
                _ = try ReportImageClipboard.svgMarkup(data)
                return data
            }
        }
        func contains(_ svg: Data, _ text: String) -> Bool { String(decoding: svg, as: UTF8.self).contains(text) }
        func points(_ svg: Data) -> Int { String(decoding: svg, as: UTF8.self).components(separatedBy: "<circle ").count - 1 }
        func pdfPages(_ name: String) -> Int { PDFDocument(url: directory.appendingPathComponent(name))?.pageCount ?? 0 }

        let closed = try await newPlots("plot(1:3, pch=16, main='Closed final page'); mtext('Final close annotation'); grDevices::dev.off()")
        try check(closed.count == 1 && points(closed[0]) == 3 && contains(closed[0], "Final close annotation"),
                  "qualified dev.off preserves one completed final SVG page and its last annotation in the same submission")
        let characterClosed = try await newPlots("plot(1:3, pch=16, main='Character device close'); characterDeviceID <- dev.cur(); mtext('Character close final'); grDevices::dev.off(as.character(dev.cur()))")
        let afterCharacterClose = try await newPlots("grDevices::pdf('character-reused.pdf'); stopifnot(dev.cur() == characterDeviceID); plot(1:4, pch=16, main='After character close'); mtext('Fresh character ID page'); dev.off()")
        let characterCloseMatches = characterClosed.count == 1 && points(characterClosed[0]) == 3 && contains(characterClosed[0], "Character close final")
                  && afterCharacterClose.count == 1 && points(afterCharacterClose[0]) == 4 && contains(afterCharacterClose[0], "Fresh character ID page")
                  && pdfPages("character-reused.pdf") == 1
        if !characterCloseMatches {
            print("INFO: character close previews=\(characterClosed.count), points=\(characterClosed.map { points($0) }), annotation=\(characterClosed.map { contains($0, "Character close final") }); reused previews=\(afterCharacterClose.count), points=\(afterCharacterClose.map { points($0) }), annotation=\(afterCharacterClose.map { contains($0, "Fresh character ID page") }), PDF pages=\(pdfPages("character-reused.pdf"))")
            fflush(stdout)
        }
        try check(characterCloseMatches,
                  "a character-valued device number closes with its complete annotation and allows the same device ID to register a fresh named PDF page")
        let allClosed = try await newPlots("plot(1:4, pch=16, main='Graphics off final page'); mtext('Final graphics off annotation'); graphics.off()")
        try check(allClosed.count == 1 && points(allClosed[0]) == 4 && contains(allClosed[0], "Final graphics off annotation"),
                  "graphics.off preserves the completed final page without an empty or intermediate preview")

        let pdf = try await newPlots("grDevices::pdf('named-device.pdf'); plot(1:5, pch=16, main='Named PDF page'); mtext('PDF final annotation'); dev.off()")
        try check(pdf.count == 1 && points(pdf[0]) == 5 && contains(pdf[0], "PDF final annotation") && pdfPages("named-device.pdf") == 1,
                  "an explicitly named PDF writes its real one-page file and emits exactly one complete five-point SVG preview")
        let png = try await newPlots("grDevices::png('named-device.png', type='quartz', width=400, height=300); plot(1:6, pch=16, main='Named PNG page'); mtext('PNG final annotation'); dev.off()")
        let pngData = try Data(contentsOf: directory.appendingPathComponent("named-device.png")), bitmap = NSBitmapImageRep(data: pngData)
        try check(png.count == 1 && points(png[0]) == 6 && contains(png[0], "PNG final annotation")
                  && pngData.starts(with: [137, 80, 78, 71, 13, 10, 26, 10]) && bitmap?.pixelsWide == 400 && bitmap?.pixelsHigh == 300,
                  "an explicitly named native PNG writes a valid 400 by 300 raster and emits exactly one complete six-point SVG preview")
        let svg = try await newPlots("svglite::svglite('named-device.svg'); plot(1:7, pch=16, main='Named SVG page'); mtext('SVG final annotation'); dev.off()")
        let namedSVG = try Data(contentsOf: directory.appendingPathComponent("named-device.svg"))
        _ = try ReportImageClipboard.svgMarkup(namedSVG)
        try check(svg.count == 1 && points(svg[0]) == 7 && contains(svg[0], "SVG final annotation")
                  && points(namedSVG) == 7 && contains(namedSVG, "SVG final annotation"),
                  "an explicitly named SVG retains its real seven-point vector file and emits one complete independent preview")

        let noncurrent = try await newPlots("""
        grDevices::pdf('older-device.pdf'); older <- dev.cur(); plot(1:3, pch=16, main='Older device');
        grDevices::pdf('newer-device.pdf'); newer <- dev.cur(); plot(1:4, pch=16, main='Newer device');
        grDevices::dev.off(which=older); stopifnot(dev.cur() == newer); abline(h=2, col='red');
        mtext('Newer final annotation'); dev.off()
        """)
        try check(noncurrent.count == 2 && points(noncurrent[0]) == 3 && points(noncurrent[1]) == 4
                  && contains(noncurrent[0], "Older device") && !contains(noncurrent[0], "Newer final annotation")
                  && contains(noncurrent[1], "Newer final annotation")
                  && !String(decoding: noncurrent[0], as: UTF8.self).uppercased().contains("#FF0000")
                  && String(decoding: noncurrent[1], as: UTF8.self).uppercased().contains("#FF0000")
                  && pdfPages("older-device.pdf") == 1 && pdfPages("newer-device.pdf") == 1,
                  "closing a named noncurrent device preserves the newer active device and emits no unrelated or duplicate chart")
        let firstReuse = try await newPlots("grDevices::pdf('reused-device.pdf'); reusedID <- dev.cur(); plot(1:3, pch=16, main='Reused device'); dev.off()")
        let retainedSource = try await evaluate(doc, "Array.from(document.querySelectorAll('figure.plot img')).at(-1).src") as? String
        let reusedIndex = try await evaluate(doc, "document.querySelectorAll('figure.plot img').length - 1") as? Int ?? -1
        let secondReuse = try await newPlots("grDevices::pdf('reused-device.pdf'); stopifnot(dev.cur() == reusedID); plot(1:3, pch=16, main='Reused device'); dev.off()")
        let retainedAfterReuse = try await evaluate(doc, "document.querySelectorAll('figure.plot img')[\(reusedIndex)].src") as? String
        try check(firstReuse.count == 1 && secondReuse.count == 1 && points(firstReuse[0]) == 3 && points(secondReuse[0]) == 3
                  && retainedSource != nil && retainedSource == retainedAfterReuse && pdfPages("reused-device.pdf") == 1,
                  "reusing a closed device ID and filename emits a fresh identical page while retaining the earlier chart asset")

        let panels = try await newPlots("par(mfrow=c(1,2)); plot(1:3, pch=16, main='Closed left panel'); plot(3:1, pch=16, main='Closed right panel'); dev.off()")
        try check(panels.count == 1 && points(panels[0]) == 6 && contains(panels[0], "Closed left panel") && contains(panels[0], "Closed right panel"),
                  "closing a completed two-panel base page preserves both panels in one SVG")
        let grid = try await newPlots("grid::grid.newpage(); grid::grid.text('Closed grid first'); grid::grid.newpage(); grid::grid.text('Closed grid second'); graphics.off()")
        try check(grid.count == 2 && contains(grid[0], "Closed grid first") && contains(grid[1], "Closed grid second"),
                  "closing grid graphics preserves both completed physical pages without blank snapshots")
        let cleared = try await newPlots("plot(1:8, pch=16, main='Before globals cleared'); mtext('Private capture survives'); rm(list=ls(all.names=TRUE), envir=.GlobalEnv); dev.off(); stopifnot(length(ls(all.names=TRUE)) == 0)")
        let afterClear = try await newPlots("plot(1:9, pch=16, main='After globals cleared'); mtext('Capture still active'); graphics.off()")
        try check(cleared.count == 1 && points(cleared[0]) == 8 && contains(cleared[0], "Private capture survives")
                  && afterClear.count == 1 && points(afterClear[0]) == 9 && contains(afterClear[0], "Capture still active"),
                  "clearing every learner global leaves private capture active for the closing page and subsequent graphics")
        let identical = try await newPlots("plot(1:3, pch=16, main='Identical charts'); dev.off(); plot(1:3, pch=16, main='Identical charts'); dev.off()")
        let identicalCards = Array(((try await snapshot(doc))["transcript"] as? [[String: Any]] ?? []).filter { $0["kind"] as? String == "plot" }.suffix(2))
        let expectedKeys = identicalCards.map { ($0["plotId"] as? String ?? "") + ":" + String($0["revision"] as? Int ?? -1) }
        var contextKeys: [String] = [], exactMenus = true
        for index in 0..<2 {
            _ = try await doc.web.callAsyncJavaScript("""
            const figures = Array.from(document.querySelectorAll('figure.plot')).slice(-2);
            figures[index].querySelector('img').dispatchEvent(new MouseEvent('contextmenu', {bubbles:true, cancelable:true, button:2}));
            await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
            return true;
            """, arguments: ["index": index], in: nil, contentWorld: .page)
            let menu = NSMenu(); menu.addItem(withTitle: "Standard text command", action: nil, keyEquivalent: "")
            pane.extendChartMenu(menu)
            let keys = menu.items.map { ($0.representedObject as? [String: Any])?["key"] as? String ?? "" }
            contextKeys.append(keys.first ?? "")
            exactMenus = exactMenus && menu.items.map(\.title) == ["Copy Chart", "Save Chart as SVG…", "Save Chart as PNG…"]
                && index < expectedKeys.count && keys.allSatisfy { $0 == expectedKeys[index] }
        }
        try check(identical.count == 2 && identical[0] == identical[1] && points(identical[0]) == 3
                  && expectedKeys.count == 2 && expectedKeys[0] != expectedKeys[1] && contextKeys == expectedKeys && exactMenus,
                  "right-clicking either of two byte-identical SVG charts binds all three popup actions to that card's distinct plot identity and revision")
    }

    @MainActor static func narrowConsoleChecks(_ viewer: Viewer, _ doc: Document) async throws {
        let originalFrame = viewer.window.frame, originalMinimum = viewer.window.minSize
        defer { viewer.window.minSize = originalMinimum; viewer.window.setFrame(originalFrame, display: true) }
        viewer.window.minSize = NSSize(width: 300, height: 500)
        try await console(doc, "narrowValue <- 41; cat('NARROW_READY\\n')")
        try await expectOutput(doc, "NARROW_READY\n")
        try check(try await evaluate(doc, "document.getElementById('add-output-to-report').hidden") as? Bool == true,
                  "ordinary R consoles hide Add output to report")
        let nativeHorizontalInset = Double((viewer.window.contentView?.bounds.width ?? 0) - doc.web.bounds.width)
        for (pass, width) in [420, 320, 420, 320, 900].enumerated() {
            viewer.window.setContentSize(NSSize(width: CGFloat(width), height: 700))
            viewer.window.contentView?.layoutSubtreeIfNeeded()
            var previousViewport: (native: Double, web: Double)?
            var stableViewportSamples = 0
            try await wait("settled native/WebKit console width \(width), pass \(pass + 1)") {
                viewer.window.contentView?.layoutSubtreeIfNeeded()
                let nativeWidth = Double(doc.web.bounds.width)
                let webWidth = try await evaluate(doc, "window.innerWidth") as? Double ?? 0
                let contentWidth = Double(viewer.window.contentView?.bounds.width ?? 0)
                let matches = abs(contentWidth-Double(width)) <= 1
                    && abs(nativeWidth-(Double(width)-nativeHorizontalInset)) <= 1
                    && nativeWidth > 200 && webWidth > 200 && abs(nativeWidth-webWidth) <= 1
                if matches {
                    if let previousViewport,
                       abs(previousViewport.native - nativeWidth) <= 0.5,
                       abs(previousViewport.web - webWidth) <= 0.5 {
                        stableViewportSamples += 1
                    } else { stableViewportSamples = 1 }
                } else { stableViewportSamples = 0 }
                previousViewport = (nativeWidth, webWidth)
                return stableViewportSamples >= 3
            }
            let nativeScrollerStyle = NSScroller.preferredScrollerStyle == .legacy ? "legacy" : "overlay"
            let layout = try await doc.web.callAsyncJavaScript("""
            // callAsyncJavaScript awaits this asynchronous body; evaluateJavaScript does not await a returned Promise.
            const frame = () => new Promise(resolve => {
              const timeout = setTimeout(resolve, 100);
              requestAnimationFrame(() => { clearTimeout(timeout); resolve(); });
            });
            const toolbar = document.querySelector('.toolbar');
            const rect = bounds => ({left:bounds.left, right:bounds.right, top:bounds.top, bottom:bounds.bottom,
              width:bounds.width, height:bounds.height});
            const viewport = () => {
              const outer = toolbar.getBoundingClientRect(), style = getComputedStyle(toolbar);
              const left = outer.left+toolbar.clientLeft, top = outer.top+toolbar.clientTop;
              return {outer:rect(outer),
                clip:{left, top, right:left+toolbar.clientWidth, bottom:top+toolbar.clientHeight,
                  width:toolbar.clientWidth, height:toolbar.clientHeight},
                outerDisplay:style.display, inlineHeight:toolbar.style.height, cssHeight:style.height, minHeight:style.minHeight,
                clientWidth:toolbar.clientWidth, clientHeight:toolbar.clientHeight,
                scrollWidth:toolbar.scrollWidth, scrollHeight:toolbar.scrollHeight,
                scrollLeft:toolbar.scrollLeft, scrollTop:toolbar.scrollTop,
                horizontalScrollbar:Math.max(0,toolbar.offsetHeight-toolbar.clientHeight-parseFloat(style.borderTopWidth)-parseFloat(style.borderBottomWidth)),
                verticalScrollbar:Math.max(0,toolbar.offsetWidth-toolbar.clientWidth-parseFloat(style.borderLeftWidth)-parseFloat(style.borderRightWidth))};
            };
            const geometry = () => {
              // Capture the header, main and footer together, before any mode or Run-label change.
              const view = viewport(), mainElement = document.querySelector('main');
              const main = mainElement.getBoundingClientRect(), footer = document.querySelector('footer').getBoundingClientRect();
              const expectedMainGap = Number.parseFloat(getComputedStyle(mainElement).marginTop) || 0;
              const mainGap = main.top-view.outer.bottom, footerGap = footer.top-main.bottom;
              const needsScroll = toolbar.scrollWidth>toolbar.clientWidth;
              return {...view, main:rect(main), footer:rect(footer), expectedMainGap, mainGap, footerGap,
                needsScroll, didScroll:toolbar.scrollLeft>0,
                noVerticalOverflow:toolbar.scrollHeight<=toolbar.clientHeight+1,
                noVerticalScrollbar:view.verticalScrollbar<=1,
                noBodyOverflow:document.documentElement.scrollWidth<=document.documentElement.clientWidth+1 && document.body.scrollWidth<=document.documentElement.clientWidth+1,
                nativeScroll:['auto','scroll'].includes(getComputedStyle(toolbar).overflowX),
                nativeScrollbarWhenNeeded:!needsScroll || nativeScrollerStyle!=='legacy' || view.horizontalScrollbar>0,
                paneLayout:main.height>0 && Math.abs(mainGap-expectedMainGap)<=1 && Math.abs(footerGap)<=1 && footer.bottom<=window.innerHeight+1,
                wideHeightWhenFits:needsScroll || Math.abs(view.outer.height-42)<=1,
                wideRecovery:requestedWidth!==900 || (!needsScroll && view.horizontalScrollbar<=1 && Math.abs(view.outer.height-42)<=1)};
            };
            const settle = async () => {
              const deadline = performance.now()+2000;
              let previous = '', stable = 0;
              do {
                await frame();
                const sample = geometry();
                const key = JSON.stringify([sample.outer, sample.clip, sample.main, sample.footer,
                  sample.scrollWidth, sample.scrollHeight, sample.inlineHeight]);
                stable = key===previous ? stable+1 : 1;
                previous = key;
                if (stable>=3) return true;
              } while (performance.now()<deadline);
              return false;
            };
            const inspectMode = async mode => {
              toolbar.scrollLeft=0; toolbar.scrollTop=0;
              const settledGeometry = await settle();
              const buttons = Array.from(toolbar.querySelectorAll('button:not([hidden])')), failedButtons = [];
              let reachable = buttons.length>0;
              for (let index=0; index<buttons.length; index++) {
                const button=buttons[index];
                button.scrollIntoView({block:'nearest',inline:'nearest'});
                const deadline=performance.now()+2000;
                let sample;
                do {
                  await frame();
                  const bounds=button.getBoundingClientRect(), view=viewport(), clip=view.clip;
                  const hit=document.elementFromPoint((bounds.left+bounds.right)/2,(bounds.top+bounds.bottom)/2);
                  sample={index,id:button.id,button:rect(bounds),...view,
                    hit:hit ? hit.tagName+(hit.id ? '#'+hit.id : '') : null,
                    display:getComputedStyle(button).display,hidden:button.hidden,
                    reachable:bounds.width>0 && bounds.height>0 && bounds.left>=clip.left-1 && bounds.right<=clip.right+1
                      && bounds.top>=clip.top && bounds.bottom<=clip.bottom && button.contains(hit)};
                  if (sample.reachable) break;
                } while (performance.now()<deadline);
                if (!sample.reachable) { reachable=false; failedButtons.push(sample); break; }
              }
              const sample=geometry();
              const actualMode=StatsDirectRConsole.snapshot().mode;
              const modeWorks=actualMode===mode && (mode==='script'
                ? !document.getElementById('script-panel').hidden && !document.getElementById('script-source').disabled
                : document.activeElement===document.getElementById('console-input'));
              return {...sample,mode,actualMode,runLabel:document.getElementById('run').textContent,
                settledGeometry,reachable,failedButtons,buttonCount:buttons.length,modeWorks};
            };
            StatsDirectRConsole.focusInput();
            const initialConsole=await inspectMode('console');
            const scriptTab=document.getElementById('script-tab');
            scriptTab.scrollIntoView({block:'nearest',inline:'nearest'}); await frame(); scriptTab.click();
            const script=await inspectMode('script');
            const consoleTab=document.getElementById('console-tab');
            consoleTab.scrollIntoView({block:'nearest',inline:'nearest'}); await frame(); consoleTab.click();
            StatsDirectRConsole.focusInput();
            const restoredConsole=await inspectMode('console');
            const modeLayouts={initialConsole,script,restoredConsole}, modes=Object.values(modeLayouts);
            const flags=['reachable','settledGeometry','noBodyOverflow','nativeScroll','noVerticalOverflow',
              'noVerticalScrollbar','nativeScrollbarWhenNeeded','paneLayout','wideHeightWhenFits','wideRecovery'];
            const aggregate=Object.fromEntries(flags.map(name=>[name,modes.every(sample=>sample[name])]));
            return {...restoredConsole,...aggregate,modeLayouts,
              everyRequiredScrollWorked:modes.every(sample=>!sample.needsScroll || sample.didScroll),
              requestedWidth,resizePass,nativeViewportWidth,nativeHorizontalInset,nativeScrollerStyle,
              viewportWidth:window.innerWidth,finalScrollLeft:toolbar.scrollLeft,finalScrollTop:toolbar.scrollTop,
              scriptWorks:script.modeWorks,consoleWorks:initialConsole.modeWorks && restoredConsole.modeWorks};
            """, arguments: ["requestedWidth": width, "resizePass": pass + 1, "nativeViewportWidth": Double(doc.web.bounds.width), "nativeHorizontalInset": nativeHorizontalInset, "nativeScrollerStyle": nativeScrollerStyle], in: nil, contentWorld: .page) as? [String: Any] ?? [:]
            let narrowWorks = ["reachable", "settledGeometry", "everyRequiredScrollWorked", "noBodyOverflow", "nativeScroll", "scriptWorks", "consoleWorks", "noVerticalOverflow", "noVerticalScrollbar", "nativeScrollbarWhenNeeded", "paneLayout", "wideHeightWhenFits", "wideRecovery"].allSatisfy { layout[$0] as? Bool == true }
                && (layout["needsScroll"] as? Bool != true || layout["didScroll"] as? Bool == true)
            // Keep one machine-readable viewport record per pass, including successful classic-scrollbar checks.
            print("INFO: narrow toolbar viewport: \(try literal(layout))"); fflush(stdout)
            // Each resize pass has a unique marker, so previous output cannot satisfy a repeated-width check.
            let marker = "\(width)_\(pass + 1)"
            try await console(doc, "cat('NARROW_CONSOLE_\(marker)=', narrowValue+1, '\\n', sep='')")
            try await expectOutput(doc, "NARROW_CONSOLE_\(marker)=42\n")
            let narrowScript = "cat('NARROW_SCRIPT_\(marker)=', narrowValue+2, '\\n', sep='')"
            _ = try await evaluate(doc, """
            (() => {
              document.getElementById('script-tab').click();
              const source = document.getElementById('script-source');
              source.value = \(try literal(narrowScript));
              source.setSelectionRange(0,0); source.dispatchEvent(new Event('input', {bubbles:true}));
              document.getElementById('run').scrollIntoView({block:'nearest', inline:'nearest'}); document.getElementById('run').click(); return true;
            })()
            """)
            try await expectOutput(doc, "NARROW_SCRIPT_\(marker)=43\n")
            try check(narrowWorks,
                      "at \(width) points (resize pass \(pass + 1)) every toolbar control remains reachable by horizontal scroll while Console, Script and the persistent R workspace work without body overflow")
        }
    }

    @MainActor static func readyState(_ doc: Document) async throws -> Bool {
        let current = try await snapshot(doc)
        return doc.rConsolePane?.session.state == "ready" && current["state"] as? String == "ready"
    }
}
