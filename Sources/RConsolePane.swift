import Cocoa
import WebKit
import PDFKit
import UniformTypeIdentifiers

enum InteractiveRConsolePrototype {
    static var enabled: Bool { Bundle.main.object(forInfoDictionaryKey: "StatsDirectInteractiveConsolePrototype") as? Bool == true }
}

enum InteractiveRConsole {
    static var enabled: Bool {
        InteractiveRConsolePrototype.enabled || Bundle.main.object(forInfoDictionaryKey: "StatsDirectInteractiveRConsole") as? Bool == true
    }
    static var supportFolder: URL {
        if InteractiveRConsolePrototype.enabled {
            return FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("StatsDirect Console Prototype")
        }
        if let path = ProcessInfo.processInfo.environment["STATSDIRECT_R_FOLDER"], !path.isEmpty {
            return URL(fileURLWithPath: (path as NSString).expandingTildeInPath, isDirectory: true)
        }
        return FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("StatsDirect Viewer")
    }
    static var privateLibrary: URL { supportFolder.appendingPathComponent("R Library", isDirectory: true) }
}

extension RExternalScript {
    /// Where each R.app or RStudio launch gets its "External R-<UUID>" folder, for StatsDirect's copy of the script and its
    /// start-up file, which go when that R has finished with them. R itself works in the user's home folder.
    static var launchRoot: URL { InteractiveRConsole.supportFolder.appendingPathComponent("R Sessions", isDirectory: true) }
}

/// A presentation layer only: R executes in its own worker, never in WebKit.
@MainActor final class RConsolePane: NSObject, WKScriptMessageHandler {
    private weak var viewer: Viewer?
    private weak var document: Document?
    let session: RConsoleSession
    private(set) var sourceText: String
    /// Counts the editor's reports, so that a read of the editor which a newer report overtook is not applied (reliability audit R1).
    private var sourceRevision = 0
    /// Tests hold the editor's answer to check the order of events; nil reads the page.
    var editorReadOverride: ((@escaping @MainActor (Any?) -> Void) -> Void)?
    private(set) var outputText = ""
    var scriptName: String
    private var savedSource: String
    private var autoRun: Bool
    private var rendererReady = false
    private var desiredMode: String
    private let allowReportOutput: Bool
    private var addingReportOutput = false
    private var setupRequest: UUID?
    private var closed = false
    private var chartCopyRequest = 0
    private var chartSaveRequest = 0
    private var journal: [[String: Any]] = []
    private var journalBytes = 0
    private var sequence = -1
    private var hasExecuted = false
    var prepareAIScriptPackages = false
    /// The session file this console was opened from or last saved as: Save then saves the session (Windows 5.4.10).
    private(set) var sessionFileURL: URL?
    /// The Script as StatsDirect made or opened it, or as it was last saved: an edit of the user's is a difference from it
    /// (a command typed in the Console adds to the Script).
    private var baselineSource: String
    /// The console was opened on code an assistant wrote (an AI suggestion, a tutor example): running that script is work
    /// of the user's own, where running a script StatsDirect itself wrote is not.
    var aiWrittenScript = false
    /// Code an assistant wrote has run since the session was opened or last saved: work that saving the Script as an R
    /// file does not keep.
    private var aiRan = false
    /// The console shows an R file: it was opened from one, or its Script was saved as one.
    private var showsScriptFile: Bool { sessionFileURL == nil && document?.openedFileURL != nil }
    enum CloseQuestion { case none, script, session }
    /// What closing the console asks, as Windows decides it (frmScript.QuestionOnClose). A session is asked about only when
    /// it holds work of the user's own: a changed Script or assistant code that has run. A console that only ran a script
    /// StatsDirect wrote closes without a question. A console that shows an R file still asks about that file's unsaved
    /// changes, and one with no file in which R has shown nothing asks about its script, as both always have.
    var closeQuestion: CloseQuestion {
        let changed = sourceText != baselineSource
        if sessionFileURL != nil { return changed || aiRan ? .session : .none }
        if showsScriptFile { return changed ? .script : aiRan ? .session : .none }
        if !changed && !aiRan { return .none }
        return hasExecuted || !plots.isEmpty ? .session : .script
    }
    /// AI Assist ran a suggestion in this console.
    func noteAssistantCodeRan() { aiRan = true }
    /// Work of the user's own that only saving the session keeps: Close and Quit ask "Save this R session?".
    var hasOwnWork: Bool { closeQuestion == .session }
    /// Quit's general question covers this console: unsaved script edits, or a command still running.
    var asksAtQuit: Bool { closeQuestion == .script || isBusy }
    /// StatsDirect's own commands at R's prompt, by command ID: what R wrote for each, and who hears its end.
    private struct Service { var output = ""; var errors = ""; let completion: @MainActor (String, String, String) -> Void }
    private var services: [String: Service] = [:]
    /// The session this console was opened from: its entries are shown until R is first ready, and its variables loaded then.
    private var restored: RSessionContents?
    private var restoredFolder: URL?
    /// A PNG chart of the opened session, by plot key: the file as the session held it, saved again as it was.
    private var restoredPictures: [String: URL] = [:]
    /// The worksheet data file of a script that came from Windows in a session, where this console keeps it.
    private(set) var sessionDataFile: URL?
    private(set) var savingSession = false
    /// The user chose Don't Save for this console while quitting, so the quit does not ask about it again.
    var discardAtQuit = false
    /// The opened session's packages and variables are being loaded.
    private var restoring = false
    /// An opened session is not yet as its file left it: R has still to start, or is loading its packages and variables.
    var sessionLoading: Bool { restored != nil || restoring }
    /// The session file holds R variables; and it holds some that this console's R does not, because the session was opened
    /// without them or they could not be loaded. Such a file is not replaced unasked (saveSession).
    private var sessionFileHasVariables = false, sessionVariablesLeftInFile = false
    private struct Plot { let url: URL; let page: Int; let mime: String; let commandID: String? }
    private struct ReportRun {
        let commandID: String
        let number: Int
        let origin: String
        let preview: String
        var status: String?
        var outputOmitted = false
        var choice: [String: Any] { ["commandId": commandID, "number": number, "origin": origin, "preview": preview] }
    }
    private var reportRuns: [String: ReportRun] = [:]
    private var reportRunNumber = 0
    private var activeReportRun: String?
    private var plots: [String: Plot] = [:]
    private var chartContextKey: String?
    private var pdfWindows: [String: RConsolePDFWindow] = [:]
    private var svgWindows: [String: RConsoleSVGWindow] = [:]
    var isBusy: Bool { session.isBusy || session.state == "continuation" }
    var hasUnsavedChanges: Bool { sourceText != savedSource }
    var hasWorkspace: Bool { hasExecuted && session.isRunning }

    init(viewer: Viewer, document: Document, script: String, saved: Bool, autoRun: Bool, startInScript: Bool = false,
         allowReportOutput: Bool = false) {
        self.viewer = viewer; self.document = document; sourceText = script; baselineSource = script
        desiredMode = startInScript ? "script" : "console"
        self.allowReportOutput = allowReportOutput
        savedSource = saved ? script : ""; self.autoRun = autoRun; scriptName = document.title
        session = RConsoleSession(worker: Bundle.main.bundleURL.appendingPathComponent("Contents/MacOS/RConsoleWorker"),
                                  bootstrap: viewer.root.appendingPathComponent("R/console-bootstrap.R"),
                                  privateLibrary: InteractiveRConsole.privateLibrary)
        super.init()
        session.onEvent = { [weak self] event in self?.receive(event) }
        document.web.configuration.userContentController.add(self, name: "statsDirectRConsole")
        // Bind the actual card under the pointer to its retained plot/revision.
        // Image bytes can be identical across distinct charts, so they cannot
        // identify which card's native popup the user requested.
        document.web.configuration.userContentController.addUserScript(WKUserScript(source: """
        document.addEventListener('contextmenu', event => {
          const state = window.StatsDirectRConsole?.snapshot();
          if (!state?.sessionId) return;
          const image = event.target instanceof Element ? event.target.closest('figure.plot img') : null;
          const figure = image?.closest('figure.plot');
          window.webkit.messageHandlers.statsDirectRConsole.postMessage({
            protocolVersion: 1, sessionId: state.sessionId, generation: state.generation,
            action: 'chartContext', plotId: figure?.dataset.plotId ?? null,
            revision: figure ? Number(figure.dataset.revision) : null
          });
        }, true);
        """, injectionTime: .atDocumentEnd, forMainFrameOnly: true))
    }

    func load() {
        guard let document, let viewer else { return }
        rendererReady = false
        let url = viewer.root.appendingPathComponent("RConsole/index.html")
        document.initialURL = url
        document.web.loadFileURL(url, allowingReadAccessTo: document.access)
    }
    func focusInput() { document?.web.evaluateJavaScript("window.StatsDirectRConsole?.focusInput()") }
    func showConsoleOutput() {
        desiredMode = "console"
        document?.web.evaluateJavaScript("window.StatsDirectRConsole?.setMode('console')")
    }
    func shutdown() {
        closed = true
        if let setupRequest { RConsoleSetup.shared.cancel(setupRequest); self.setupRequest = nil }
        session.onEvent = nil; session.close()
        let windows = Array(pdfWindows.values); pdfWindows.removeAll()
        for window in windows { window.onClose = nil; window.close() }
        let vectorWindows = Array(svgWindows.values); svgWindows.removeAll()
        for window in vectorWindows { window.onClose = nil; window.close() }
        document?.web.configuration.userContentController.removeScriptMessageHandler(forName: "statsDirectRConsole")
        endServices("stopped")
        // What an opened session's file was copied into is temporary, like every other file of the console (ruling of 19 December 2026).
        if let restoredFolder { try? FileManager.default.removeItem(at: restoredFolder); self.restoredFolder = nil }
    }
    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        guard let document, message.webView === document.web, message.frameInfo.isMainFrame,
              let body = message.body as? [String: Any], body["protocolVersion"] as? Int == 1,
              let action = body["action"] as? String else { return }
        if action == "ready" {
            rendererReady = true
            if session.generation == 0 { startConsole() }
            else {
                // Restore original execution origins for command recall. The
                // shared model replays these events before applying the current
                // edited Script, so console echoes cannot duplicate its source.
                if var replay = journal.first {
                    replay["script"] = sourceText
                    replay["events"] = Array(journal.dropFirst())
                    // A reloaded console keeps Add output to report dimmed until the same addition finishes.
                    replay["addingOutput"] = addingReportOutput
                    if allowReportOutput {
                        replay["reportRuns"] = reportRuns.values.filter { $0.status != nil }.map(\.choice)
                        replay["omittedReportRuns"] = reportRuns.values.filter(\.outputOmitted).map(\.commandID)
                    }
                    deliver(replay)
                }
            }
            // WebKit gives the page the keyboard when a script focuses one of its fields. A page that has just loaded must not
            // take it from someone who is already typing elsewhere in the window, as in Script AI's question box.
            let typing = document.web.window?.firstResponder is NSText
            document.web.evaluateJavaScript("window.StatsDirectRConsole?.setMode('\(desiredMode)',\(!typing))")
            return
        }
        guard body["sessionId"] as? String == session.sessionId, body["generation"] as? Int == session.generation else {
            if action == "addOutputToReport" { reportAddFinished() }
            return
        }
        switch action {
        case "modeChanged":
            if let mode = body["mode"] as? String, ["console", "script"].contains(mode) { desiredMode = mode }
        case "chartContext":
            chartContextKey = nil
            if let id = body["plotId"] as? String, let revision = body["revision"] as? Int,
               revision >= 0, plots[id + ":" + String(revision)] != nil {
                chartContextKey = id + ":" + String(revision)
            }
        case "submit":
            if let text = body["source"] as? String {
                let scriptRun = body["origin"] as? String == "script"
                session.submit(source: text, origin: scriptRun ? "script" : "console",
                               preparePackages: scriptRun && prepareAIScriptPackages)
            }
        case "inputReply":
            if let id = body["requestId"] as? String, let text = body["text"] as? String { session.reply(requestId: id, text: text) }
        case "interrupt": session.interrupt()
        case "restart":
            if !session.isRunning && session.state == "stopped" { startConsole(); return }
            let alert = NSAlert(); alert.messageText = "Restart R?"
            alert.informativeText = "R variables will be cleared. Your script remains available."
            alert.addButton(withTitle: "Restart R"); alert.addButton(withTitle: "Cancel")
            alert.beginSheetModal(for: viewer!.window) { [weak self] response in
                guard let self else { return }
                if response == .alertFirstButtonReturn { self.autoRun = false; self.startConsole() }
                else { self.load() } // Restore authoritative state after the cancelled restart.
            }
        case "scriptChanged":
            // Every edit is kept, whatever its size: 8 MiB is R's limit for running a script, which the session applies when
            // it is run (reliability audit R1).
            if let text = body["source"] as? String { sourceText = text; sourceRevision += 1 }
        case "saveScript":
            if let text = body["source"] as? String { sourceText = text; sourceRevision += 1 }; presentSavePanel()
        case "openInR":
            if let text = body["source"] as? String { sourceText = text; sourceRevision += 1 }
            viewer?.openConsoleInExternalR(document)
        case "addOutputToReport":
            if let id = body["commandId"] as? String { addOutputToReport(id) } else { reportAddFinished() }
        case "clearOutput":
            guard allowReportOutput else { return }
            let latest = activeReportRun.flatMap { reportRuns[$0] }
            reportRuns.removeAll()
            if var latest {
                latest.outputOmitted = true
                reportRuns[latest.commandID] = latest
            }
            var event: [String: Any] = ["type": "clearOutput"]
            event["commandId"] = activeReportRun
            forward(event)
        case "ai": viewer?.scriptAI.open(document)
        case "help":
            if let viewer, let path = viewer.methodHelpPath(document) { viewer.openHelp(viewer.root.appendingPathComponent(path), title: document.title) }
            else { viewer?.helpLibrary() }
        case "openPlot", "copyPlot":
            guard let id = body["plotId"] as? String, let revision = body["revision"] as? Int,
                  let plot = plots[id + ":" + String(revision)] else {
                forward(["type": "notice", "text": "This chart is no longer available in this console."]); return
            }
            if action == "openPlot" { openChart(plot) }
            else { copyChart(plot) }
        default: break
        }
    }

    private var canExportReportRun: Bool { !closed && ["ready", "stopped"].contains(session.state) }

    /// The page dims Add output to report and the run picker when it asks. It hears here when the host has
    /// finished, or has declined the request, so that a later click is never dropped without a sign.
    private func reportAddFinished() {
        guard !addingReportOutput, rendererReady else { return }
        document?.web.evaluateJavaScript("window.StatsDirectRConsole?.reportAddFinished()")
    }

    private func addOutputToReport(_ commandID: String) {
        guard !addingReportOutput else { return }   // the page stays dimmed for the addition in progress
        guard allowReportOutput, canExportReportRun,
              let run = reportRuns[commandID], let status = run.status,
              let viewer, let document, viewer.active === document else { reportAddFinished(); return }
        let generation = session.generation, sequence = self.sequence, destination = viewer.currentReportDestination
        addingReportOutput = true
        Task { @MainActor [weak self] in
            guard let self else { return }
            defer { addingReportOutput = false; reportAddFinished() }
            let isCurrent = {
                self.canExportReportRun && self.session.generation == generation && self.sequence == sequence
            }
            guard isCurrent() else { return }
            do {
                let output = try await document.web.callAsyncJavaScript(
                    "return window.StatsDirectRConsole?.reportOutput(commandID);",
                    arguments: ["commandID": commandID], in: nil, contentWorld: .page) as? [String: Any]
                guard isCurrent() else { return }
                guard let entries = output?["entries"] as? [[String: Any]], !entries.isEmpty, entries.count <= 500 else {
                    throw LegacyReportError("The chosen R run has no output left in the console.")
                }
                let parts = try reportParts(entries, commandID: commandID)
                let origin = switch run.origin {
                case "script": "script"
                case "continueInR": "Continue in R"
                default: "console command"
                }
                var details = [scriptName + " · Run \(run.number) (\(origin))"]
                switch status {
                case "ok": break
                case "interrupted": details.append("This R run was interrupted.")
                case "stopped": details.append("The R session stopped during this run.")
                default: details.append("This R run ended with an error.")
                }
                if run.outputOmitted || output?["omitted"] as? Bool == true {
                    details.append("Some output or charts from this run are unavailable in the console.")
                }
                await viewer.addROutputToReport(parts, from: document, to: destination, runDetails: details, isCurrent: isCurrent)
            } catch {
                if isCurrent() { viewer.status.stringValue = error.localizedDescription }
            }
        }
    }

    private func reportParts(_ entries: [[String: Any]], commandID: String) throws -> [RReportOutputPart] {
        var bytes = 0
        return try entries.map { entry in
            let invalid = LegacyReportError("The selected R output is no longer available.")
            if entry["kind"] as? String == "text", let value = entry["text"] as? String {
                bytes += value.utf8.count
                guard bytes <= 30_000_000 else { throw invalid }
                return .text(value)
            }
            guard entry["kind"] as? String == "plot", let id = entry["plotId"] as? String,
                  let revision = entry["revision"] as? Int, let plot = plots["\(id):\(revision)"],
                  plot.commandID == commandID, let preview = entry["preview"] as? String else { throw invalid }
            bytes += preview.utf8.count
            guard bytes <= 30_000_000 else { throw invalid }
            let svg = plot.mime == "image/svg+xml"
            let prefix = svg ? "data:image/svg+xml;base64," : "data:image/png;base64,"
            guard preview.hasPrefix(prefix), let data = Data(base64Encoded: String(preview.dropFirst(prefix.count))),
                  !data.isEmpty else { throw invalid }
            return svg ? .svg(data) : .png(data)
        }
    }

    private func startConsole() {
        guard !closed, let viewer else { return }
        if let setupRequest { RConsoleSetup.shared.cancel(setupRequest); self.setupRequest = nil }
        session.prepareForSetup()
        let generation = session.generation
        setupRequest = RConsoleSetup.shared.ensureReady(resources: viewer.root, library: InteractiveRConsole.privateLibrary) { [weak self] result in
            guard let self, !self.closed, self.session.generation == generation else { return }
            self.setupRequest = nil
            switch result {
            case .success: self.session.start()
            case .failure(let error): self.session.setupFailed(error.localizedDescription)
            }
        }
    }

    func extendChartMenu(_ menu: NSMenu) {
        guard !closed, let key = chartContextKey, let plot = plots[key] else { return }
        chartContextKey = nil // Never reuse the last image's context for text.
        menu.removeAllItems()
        menu.autoenablesItems = false
        for (title, command) in [("Copy Chart", "copy"),
                                 ("Save Chart as SVG…", "saveSVG"),
                                 ("Save Chart as PNG…", "savePNG")] {
            let item = NSMenuItem(title: title, action: #selector(chartMenuAction(_:)), keyEquivalent: "")
            item.target = self
            item.representedObject = ["key": key, "command": command, "sessionId": session.sessionId, "generation": session.generation]
            item.isEnabled = command != "saveSVG" || plot.mime == "image/svg+xml"
            menu.addItem(item)
        }
    }

    @objc private func chartMenuAction(_ sender: NSMenuItem) {
        guard !closed, sender.isEnabled, let token = sender.representedObject as? [String: Any],
              token["sessionId"] as? String == session.sessionId, token["generation"] as? Int == session.generation,
              let document, viewer?.documents.contains(where: { $0 === document }) == true,
              let key = token["key"] as? String, let plot = plots[key] else { return }
        switch token["command"] as? String {
        case "copy": copyChart(plot)
        case "saveSVG": saveChart(plot, key: key, asPNG: false)
        case "savePNG": saveChart(plot, key: key, asPNG: true)
        default: break
        }
    }

    private func copyChart(_ plot: Plot) {
        chartCopyRequest += 1
        if plot.mime == "image/svg+xml" {
            let sessionID = session.sessionId, generation = session.generation
            let request = chartCopyRequest, pasteboardChange = NSPasteboard.general.changeCount
            Task { @MainActor [weak self] in
                guard let self, self.isCurrentChart(plot, sessionID: sessionID, generation: generation) else { return }
                do {
                    let svg = try RChartExport.svgData(from: plot.url)
                    let png = try await RChartExport.pngData(fromSVG: svg)
                    guard self.isCurrentChart(plot, sessionID: sessionID, generation: generation),
                          self.chartCopyRequest == request, NSPasteboard.general.changeCount == pasteboardChange else { return }
                    guard let image = NSImage(data: png) else { throw LegacyReportError("The chart PNG could not be read.") }
                    try ReportImageClipboard.write(image: image, svg: svg, to: .general)
                } catch {
                    guard self.isCurrentChart(plot, sessionID: sessionID, generation: generation), self.chartCopyRequest == request else { return }
                    self.forward(["type": "notice", "text": "The SVG chart could not be copied: " + error.localizedDescription])
                    if self.viewer?.window.attachedSheet == nil { self.viewer?.showError("The SVG chart could not be copied: " + error.localizedDescription) }
                }
            }
        } else if let pdf = try? Data(contentsOf: plot.url) {
            let board = NSPasteboard.general; board.clearContents(); board.setData(pdf, forType: .pdf)
            if let document = PDFDocument(data: pdf), let page = document.page(at: plot.page),
               let png = preview(page, in: document) { board.setData(png, forType: .png) }
        } else {
            forward(["type": "notice", "text": "The chart PDF could not be read. Its file may have been moved or deleted."])
        }
    }

    private func isCurrentChart(_ plot: Plot, sessionID: String, generation: Int) -> Bool {
        guard !closed, session.sessionId == sessionID, session.generation == generation,
              let document, viewer?.documents.contains(where: { $0 === document }) == true else { return false }
        return plots.values.contains { $0.url == plot.url && $0.page == plot.page && $0.mime == plot.mime }
    }

    private func saveChart(_ plot: Plot, key: String, asPNG: Bool) {
        guard let owner = viewer?.window, owner.attachedSheet == nil else { return }
        chartSaveRequest += 1
        let request = chartSaveRequest
        let sessionID = session.sessionId, generation = session.generation
        Task { @MainActor [weak self, weak owner] in
            guard let self, let owner, self.isCurrentChart(plot, sessionID: sessionID, generation: generation) else { return }
            let data: Data
            do {
                if plot.mime == "image/svg+xml" {
                    let svg = try RChartExport.svgData(from: plot.url)
                    data = asPNG ? try await RChartExport.pngData(fromSVG: svg) : svg
                } else {
                    guard asPNG, let pdf = PDFDocument(url: plot.url), let page = pdf.page(at: plot.page) else {
                        throw LegacyReportError("This chart has no SVG image to save.")
                    }
                    let bounds = page.bounds(for: .mediaBox), width = ceil(bounds.width * 2), height = ceil(bounds.height * 2)
                    guard width.isFinite, height.isFinite, width >= 1, height >= 1,
                          width * height <= CGFloat(RChartExport.maximumPixels) else {
                        throw LegacyReportError("The chart is too large to render as PNG.")
                    }
                    data = try withExtendedLifetime(pdf) {
                        try RChartExport.pngData(fromImage: page.thumbnail(of: NSSize(width: width, height: height), for: .mediaBox))
                    }
                }
            } catch {
                if self.isCurrentChart(plot, sessionID: sessionID, generation: generation), self.chartSaveRequest == request,
                   owner.attachedSheet == nil {
                    self.viewer?.showError("The chart could not be prepared for export: " + error.localizedDescription)
                }
                return
            }
            guard self.isCurrentChart(plot, sessionID: sessionID, generation: generation), self.chartSaveRequest == request,
                  self.viewer?.window === owner, owner.attachedSheet == nil else { return }
            let panel = NSSavePanel()
            panel.title = asPNG ? "Save Chart as PNG" : "Save Chart as SVG"
            panel.allowedContentTypes = [asPNG ? .png : .svg]
            panel.nameFieldStringValue = asPNG ? "R chart.png" : "R chart.svg"
            panel.beginSheetModal(for: owner) { [weak self, weak owner] response in
                guard let self, let owner, self.viewer?.window === owner,
                      self.isCurrentChart(plot, sessionID: sessionID, generation: generation), self.chartSaveRequest == request,
                      self.plots[key]?.url == plot.url, response == .OK, let target = panel.url else { return }
                do {
                    try FileReplacement.write(data, to: target, chosen: ChosenName(target))
                    self.viewer?.status.stringValue = "Chart saved as " + target.lastPathComponent
                } catch { self.viewer?.showError("The chart could not be saved: " + error.localizedDescription) }
            }
        }
    }
    private func openChart(_ plot: Plot) {
        let key = plot.url.path
        do {
            if plot.mime == "image/svg+xml" {
                if let existing = svgWindows[key] { existing.present(); return }
                let window = try RConsoleSVGWindow(url: plot.url, title: scriptName + " · R chart")
                window.onClose = { [weak self] in self?.svgWindows.removeValue(forKey: key) }
                svgWindows[key] = window; window.present(); return
            }
            if let existing = pdfWindows[key] { existing.present(page: plot.page); return }
            let window = try RConsolePDFWindow(url: plot.url, page: plot.page, title: scriptName + " · R chart")
            window.onClose = { [weak self] in self?.pdfWindows.removeValue(forKey: key) }
            pdfWindows[key] = window
            window.present(page: plot.page)
        } catch {
            forward(["type": "notice", "text": "The chart could not be opened: " + error.localizedDescription])
            viewer?.showError("The chart could not be opened: " + error.localizedDescription)
        }
    }

    private func receive(_ input: [String: Any]) {
        var event = input
        let type = event["type"] as? String ?? ""
        // StatsDirect's own command at R's prompt: its echo, output and end stay out of the Console, the Script and the report
        // runs. R's state is still shown, so the console looks busy while a session's variables are saved or loaded.
        if type == "inputEcho", event["origin"] as? String == "service" { return }
        if type != "state", let id = event["commandId"] as? String, services[id] != nil {
            if type == "output", let text = event["text"] as? String {
                if event["stream"] as? String == "stderr" { services[id]?.errors += text } else { services[id]?.output += text }
            }
            if type == "commandFinished" { endService(id, event["status"] as? String ?? "error") }
            return
        }
        if type == "session" || type == "exited" || (type == "state" && event["state"] as? String == "stopped") { endServices("stopped") }
        if type == "state", event["interrupting"] as? Bool == true { event["state"] = "interrupting" }
        if type == "session" {
            journal = []; journalBytes = 0; sequence = -1; plots = [:]; chartContextKey = nil; outputText = ""; hasExecuted = false
            restoredPictures = [:]
            reportRuns.removeAll(); reportRunNumber = 0; activeReportRun = nil
            event["script"] = sourceText
            event["capabilities"] = ["plotMimes": ["image/svg+xml", "application/pdf"], "ai": true, "help": true,
                                     "openInR": true, "openPlot": true, "copyPlot": true, "addOutputToReport": allowReportOutput]
            event["addingOutput"] = addingReportOutput
        }
        if type == "exited" { RConsoleSetup.shared.invalidate(library: InteractiveRConsole.privateLibrary) }
        if allowReportOutput { trackReportRun(&event, type: type) }
        if type == "inputEcho", let text = event["text"] as? String {
            hasExecuted = true
            if event["origin"] as? String == "script", aiWrittenScript { aiRan = true }
            if event["origin"] as? String == "console", !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                sourceText += (!sourceText.isEmpty && !sourceText.hasSuffix("\n") ? "\n" : "") + text + (text.hasSuffix("\n") ? "" : "\n")
            }
        }
        if ["output", "inputEcho", "notice"].contains(type), let text = event["text"] as? String {
            outputText = String((outputText + text + (type == "inputEcho" ? "\n" : "")).suffix(1_000_000))
        }
        if type == "plot" { previewPlot(event); return }
        forward(event)
        if type == "session" { showRestoredSession() }
        if type == "state", event["state"] as? String == "ready" { loadRestoredSession() }
        if type == "state", event["state"] as? String == "ready", autoRun {
            autoRun = false
            if !sourceText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { session.submit(source: sourceText, origin: "script") }
        }
    }
    private func trackReportRun(_ event: inout [String: Any], type: String) {
        let id = event["commandId"] as? String
        if type == "inputEcho", let id, !id.isEmpty, reportRuns[id] == nil,
           let origin = event["origin"] as? String, ["console", "script", "continueInR"].contains(origin),
           let source = event["text"] as? String {
            reportRunNumber += 1
            let line = source.drop(while: \.isWhitespace).prefix(while: { !$0.isNewline }).trimmingCharacters(in: .whitespaces)
            var units = line.utf16.prefix(45)
            if let last = units.last, (0xd800...0xdbff).contains(last) { units = units.dropLast() }
            let preview = String(decoding: units, as: UTF16.self) + (units.count < line.utf16.count ? "…" : "")
            reportRuns[id] = ReportRun(commandID: id, number: reportRunNumber, origin: origin, preview: preview)
            activeReportRun = id
            if reportRuns.count > 500, let oldest = reportRuns.values.min(by: { $0.number < $1.number }) {
                reportRuns.removeValue(forKey: oldest.commandID)
            }
        } else if type == "commandFinished", let id {
            finishReportRun(id, status: event["status"] as? String ?? "error", event: &event)
        } else if type == "exited" || (type == "state" && event["state"] as? String == "stopped"),
                  let id = activeReportRun {
            finishReportRun(id, status: "stopped", event: &event)
        }
    }

    private func finishReportRun(_ id: String, status: String, event: inout [String: Any]) {
        guard var run = reportRuns[id], run.status == nil else { return }
        run.status = status
        reportRuns[id] = run
        if activeReportRun == id { activeReportRun = nil }
        event["reportRun"] = run.choice
    }

    private func forward(_ input: [String: Any]) {
        var event = input; sequence += 1
        event["seq"] = sequence; event["protocolVersion"] = 1
        event["sessionId"] = session.sessionId; event["generation"] = session.generation
        journal.append(event)
        journalBytes += (try? JSONSerialization.data(withJSONObject: event).count) ?? 0
        // Keep the session envelope for renderer recovery. Full R code is held separately.
        while journalBytes > 12 * 1024 * 1024, journal.count > 2 {
            let removed = journal.remove(at: 1)
            journalBytes -= (try? JSONSerialization.data(withJSONObject: removed).count) ?? 0
            if let type = removed["type"] as? String, ["output", "plot"].contains(type), let id = removed["commandId"] as? String {
                reportRuns[id]?.outputOmitted = true
            }
        }
        if !journal.isEmpty { journal[0]["script"] = sourceText }
        if rendererReady { deliver(event) }
    }
    private func deliver(_ event: [String: Any]) {
        guard let data = try? JSONSerialization.data(withJSONObject: event), let json = String(data: data, encoding: .utf8) else { return }
        document?.web.evaluateJavaScript("window.StatsDirectRConsole?.receive(\(json))")
    }
    private func previewPlot(_ event: [String: Any]) {
        let commandID = event["commandId"] as? String
        func noteOmission() {
            if let commandID { reportRuns[commandID]?.outputOmitted = true }
        }
        guard let path = event["path"] as? String, let directory = session.plotsFolder else { noteOmission(); return }
        let url = URL(fileURLWithPath: path).resolvingSymlinksInPath().standardizedFileURL
        guard url.path.hasPrefix(directory.resolvingSymlinksInPath().path + "/"),
              let size = try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize, size < 64 * 1024 * 1024 else { noteOmission(); return }
        let id = event["id"] as? String ?? url.lastPathComponent
        let revision = event["revision"] as? Int ?? 1
        if url.pathExtension.lowercased() == "svg" {
            do {
                let data = try Data(contentsOf: url)
                _ = try ReportImageClipboard.svgMarkup(data)
                let preview = "data:image/svg+xml;base64," + data.base64EncodedString()
                plots[id + ":" + String(revision)] = Plot(url: url, page: 0, mime: "image/svg+xml", commandID: commandID)
                var plot: [String: Any] = ["type": "plot", "plotId": id, "revision": revision, "mime": "image/svg+xml",
                                          "preview": preview, "label": "R chart"]
                plot["commandId"] = commandID
                forward(plot)
            } catch {
                noteOmission()
                forward(["type": "notice", "text": "The SVG chart could not be displayed: " + error.localizedDescription])
            }
            return
        }
        guard let pdf = PDFDocument(url: url) else { noteOmission(); return }
        for index in 0..<min(pdf.pageCount, 20) {
            guard let page = pdf.page(at: index), let png = preview(page, in: pdf) else { noteOmission(); continue }
            let pageID = id + ":page-" + String(index + 1)
            let preview = "data:image/png;base64," + png.base64EncodedString()
            plots[pageID + ":" + String(revision)] = Plot(url: url, page: index, mime: "application/pdf", commandID: commandID)
            var plot: [String: Any] = ["type": "plot", "plotId": pageID, "revision": revision, "mime": "application/pdf",
                                      "preview": preview,
                                      "label": "R chart" + (pdf.pageCount > 1 ? " · page \(index + 1) of \(pdf.pageCount)" : "")]
            plot["commandId"] = commandID
            forward(plot)
        }
        if pdf.pageCount > 20 {
            noteOmission()
            forward(["type": "notice", "text": "Showing the first 20 pages; Open vector PDF includes every page."])
        }
    }
    private func preview(_ page: PDFPage, in document: PDFDocument) -> Data? {
        // PDFPage and lazy NSImage drawing do not retain their PDFDocument.
        // Keep it alive until the bitmap has actually been rendered.
        withExtendedLifetime(document) {
            let image = page.thumbnail(of: NSSize(width: 1000, height: 850), for: .mediaBox)
            guard let tiff = image.tiffRepresentation, let bitmap = NSBitmapImageRep(data: tiff) else { return nil }
            return bitmap.representation(using: .png, properties: [:])
        }
    }
    /// The editor's text as it is now: File Save and Close read it afresh, so that an edit whose message is still on its way
    /// is included (reliability audit R1). Without a page to ask, the text last received stands.
    func readSource(_ then: @escaping @MainActor () -> Void) {
        let revision = sourceRevision
        let apply: @MainActor (Any?) -> Void = { [weak self] value in
            // A newer edit reported meanwhile stands, and an editor not yet filled from this pane answers null.
            if let self, self.sourceRevision == revision, let text = value as? String { self.sourceText = text }
            then()
        }
        if let editorReadOverride { editorReadOverride(apply); return }
        guard let web = document?.web else { then(); return }
        web.evaluateJavaScript("window.StatsDirectRConsole?.script()") { value, _ in apply(value) }
    }
    func saveScript() { readSource { [weak self] in self?.presentSavePanel() } }
    private func presentSavePanel() {
        guard let viewer else { return }
        let panel = NSSavePanel(); panel.allowedContentTypes = [UTType(filenameExtension: "r")!]
        let name = (scriptName as NSString).lastPathComponent
        panel.nameFieldStringValue = (name as NSString).pathExtension.lowercased() == "r" ? name : name + ".R"
        panel.beginSheetModal(for: viewer.window) { [weak self] response in
            guard let self, response == .OK, let url = panel.url else { return }
            do {
                var text = self.sourceText
                if let data = self.sessionDataFile, FileManager.default.fileExists(atPath: data.path) {
                    // As Windows saves such a script: its data file goes beside it as <name>.worksheet-data.csv, the script
                    // begins with the line that names it, and its code reads it there (not in this console's temporary folder).
                    let beside = url.deletingPathExtension().appendingPathExtension("worksheet-data.csv")
                    try FileReplacement.write(try Data(contentsOf: data, options: .mappedIfSafe), to: beside, chosen: ChosenName(beside))
                    text = RSessionScriptData.replacingLiterals(in: text, valued: data.path, with: beside.path)
                    text = RSessionScriptData.withMarker(text, name: beside.lastPathComponent)
                }
                try FileReplacement.write(Data(text.utf8), to: url, chosen: ChosenName(url))
                self.savedSource = self.sourceText
                // The window now shows an R file, so Save saves that file; the Script's edits are kept in it.
                self.sessionFileURL = nil; self.baselineSource = self.sourceText
                if let doc = self.document { self.viewer?.noteDocumentSaved(doc, at: url) }
                self.viewer?.status.stringValue = "Saved " + url.lastPathComponent
            } catch { self.viewer?.showError(error.localizedDescription) }
        }
    }
}

// MARK: R sessions (the .sdrsession file shared with Windows 5.4.10; RSessionFile.swift)
// The rules and the Console's words are Windows' (StatsDirectUI/UI/frmScript.Session.cs and R-SESSION-FILE.md in the engine).
extension RConsolePane {
    private func endService(_ id: String, _ status: String) {
        guard let service = services.removeValue(forKey: id) else { return }
        service.completion(status, service.output, service.errors)
    }
    private func endServices(_ status: String) { for id in Array(services.keys) { endService(id, status) } }

    /// Runs StatsDirect's own code at R's prompt and hands over what it wrote. R shows as busy meanwhile, and Stop stops
    /// it. The command is given to R before this returns, so nothing else can reach the prompt first.
    private func startService(_ code: String, completion: @escaping @MainActor (Result<String, Error>) -> Void) {
        guard let id = session.service(code) else { completion(.failure(RSessionFailure(message: RSessionFormat.busyNotice))); return }
        services[id] = Service { status, output, errors in
            let reason = errors.trimmingCharacters(in: .whitespacesAndNewlines)
            switch status {
            case "ok": completion(.success(output))
            case "interrupted": completion(.failure(RSessionFailure(message: "R was stopped before it had finished.")))
            case "stopped": completion(.failure(RSessionFailure(message: "R stopped before it had finished.")))
            default: completion(.failure(RSessionFailure(message: reason.isEmpty ? "R reported an error." : reason)))
            }
        }
    }
    private func runService(_ code: String) async throws -> String {
        try await withCheckedThrowingContinuation { continuation in startService(code) { continuation.resume(with: $0) } }
    }
    /// A line of StatsDirect's own in the Console.
    private func sayNotice(_ text: String, show: Bool = false) {
        outputText = String((outputText + text + "\n").suffix(1_000_000))
        forward(["type": "notice", "text": text])
        if show { showConsoleOutput() }
    }
    /// A session is saved only while R is idle at its prompt, or is not running (it then has no variables). While R is
    /// busy or waiting for an answer nothing is written, and the Console says so.
    private var saveRefusal: String? {
        restoring || (session.isRunning && session.state != "ready") ? RSessionFormat.busyNotice : nil
    }

    /// Binds a console that has just been made to the session file it was opened from.
    func adoptSession(_ contents: RSessionContents, file: URL, folder: URL, data: URL?) {
        restored = contents; restoredFolder = folder; sessionFileURL = file; sessionDataFile = data
        sessionFileHasVariables = contents.workspace != nil || contents.variablesDeclined
        sessionVariablesLeftInFile = sessionFileHasVariables
    }

    /// Save R Session (to the session's own file) or Save R Session As…. A session file whose variables this console's R
    /// does not hold (it was opened without them, they could not be loaded, or R is no longer running) is not replaced
    /// unasked: the user chooses the name, and the system asks before a file is replaced. `then` hears whether the
    /// session was saved.
    func saveSession(as ask: Bool, then: (@MainActor (Bool) -> Void)? = nil) {
        guard viewer != nil, !closed, !savingSession else { then?(false); return }
        if let refusal = saveRefusal { sayNotice(refusal, show: true); then?(false); return }
        readSource { [weak self] in
            guard let self, let viewer = self.viewer, !self.closed else { then?(false); return }
            let unheld: Bool = self.sessionVariablesLeftInFile || (self.sessionFileHasVariables && !self.session.isRunning)
            let leavesVariables: Bool = self.sessionFileURL != nil && unheld
            if !ask, !leavesVariables, let url = self.sessionFileURL { self.writeSession(to: url, chosen: ChosenName(url), then: then); return }
            let panel = NSSavePanel(); panel.title = "Save R Session"
            if leavesVariables { panel.message = "This R does not hold the saved file's variables." }
            panel.allowedContentTypes = [RSessionFormat.contentType]; panel.isExtensionHidden = false
            // "R Console 1: Example.R" offers "Example.sdrsession"; a session offers its own name.
            var stem: String = self.scriptName.components(separatedBy: ": ").last ?? self.scriptName
            stem = stem.replacingOccurrences(of: "/", with: "-")
            if let file = self.sessionFileURL { stem = file.deletingPathExtension().lastPathComponent }
            if ["r", RSessionFormat.fileExtension].contains((stem as NSString).pathExtension.lowercased()) { stem = (stem as NSString).deletingPathExtension }
            panel.nameFieldStringValue = stem + "." + RSessionFormat.fileExtension
            if let folder = self.sessionFileURL?.deletingLastPathComponent() { panel.directoryURL = folder }
            panel.beginSheetModal(for: viewer.window) { [weak self] response in
                guard let self, response == .OK, let url = panel.url else { then?(false); return }
                self.writeSession(to: url, chosen: ChosenName(url), then: then)
            }
        }
    }

    /// Writes the session as the file the user chose (the save panel's answer, or the session's own file).
    func writeSession(to url: URL, chosen: ChosenName, then: (@MainActor (Bool) -> Void)?) {
        guard let viewer, let document, !closed, !savingSession else { then?(false); return }
        if let refusal = saveRefusal { sayNotice(refusal, show: true); then?(false); return }
        savingSession = true; document.fileBusy = true
        viewer.status.stringValue = "Saving \(url.lastPathComponent)…"
        Task { @MainActor in
            var failure: Error?
            do { try await self.composeSession(to: url, chosen: chosen) } catch { failure = error }
            self.savingSession = false; document.fileBusy = false
            if let failure {
                let reason = failure.localizedDescription
                viewer.status.stringValue = "The R session was not saved"
                if reason == RSessionFormat.busyNotice { self.sayNotice(reason, show: true) }
                else if !self.closed {
                    // Windows' own messages already say that nothing was saved
                    let whole: Bool = reason.contains("not saved") || reason.contains("save the session again")
                    var message: String = reason
                    if !whole { message = "The R session was not saved. " + reason }
                    viewer.showError(message)
                }
            } else { viewer.status.stringValue = "Saved " + url.lastPathComponent }
            then?(failure == nil)
        }
    }

    /// The picture of a chart for a session file, and its kind: an SVG as R drew it, a session's PNG as it came, and for
    /// a chart from the PDF device the picture the Console shows. Nil for one that is gone or larger than a session holds.
    private func sessionPicture(_ key: String, in work: URL) -> (file: URL, mime: String)? {
        guard let plot = plots[key] else { return nil }
        var file = plot.url, mime = "image/svg+xml"
        if let original = restoredPictures[key] { file = original; mime = "image/png" }
        else if plot.mime != "image/svg+xml" {
            guard let pdf = PDFDocument(url: plot.url), let page = pdf.page(at: plot.page), let png = preview(page, in: pdf) else { return nil }
            file = work.appendingPathComponent("chart-" + UUID().uuidString + ".png")
            guard (try? png.write(to: file)) != nil else { return nil }
            mime = "image/png"
        }
        guard let values = try? file.resourceValues(forKeys: [.fileSizeKey]), let size = values.fileSize, size <= RSessionFormat.chartLimit else { return nil }
        return (file, mime)
    }

    private func composeSession(to url: URL, chosen: ChosenName) async throws {
        guard let viewer, let document else { throw RSessionFailure(message: "The R console has closed.") }
        let script = sourceText
        let work = try RSessionFolders.make(RSessionFolders.dataPrefix)
        defer { try? FileManager.default.removeItem(at: work) }
        var transcript: [[String: Any]] = []
        if rendererReady {
            let snapshot = try await document.web.callAsyncJavaScript("return window.StatsDirectRConsole?.snapshot() ?? null;",
                                                                    arguments: [:], in: nil, contentWorld: .page) as? [String: Any]
            transcript = snapshot?["transcript"] as? [[String: Any]] ?? []
        }
        // R's variables, as R itself saves them, with its version and the packages it has attached, newest first
        var rVersion = "", packages: [String] = [], workspace: URL?
        let running = session.isRunning
        if running {
            let file = work.appendingPathComponent("workspace.RData"), facts = work.appendingPathComponent("r.txt")
            do { _ = try await runService(RSessionFormat.saveCode(workspace: file, facts: facts)) }
            catch let failure as RSessionFailure where failure.message == RSessionFormat.busyNotice { throw failure }
            catch { throw RSessionFailure(message: "R could not save its variables, so the session was not saved.") }
            guard FileManager.default.fileExists(atPath: file.path), let answer = RSessionFormat.saveFacts(facts) else {
                throw RSessionFailure(message: "R could not save its variables, so the session was not saved.")
            }
            workspace = file; rVersion = answer.rVersion; packages = answer.packages
        }
        let console = RSessionFormat.consoleEntries(transcript) { self.sessionPicture($0, in: work) }
        let consoleText = String(decoding: try JSONSerialization.data(withJSONObject: ["entries": console.entries]), as: UTF8.self)
        // In the file the Script names its data by the entry's bare name, under the line that marks it: no path of this
        // Mac is in the file, and each computer puts its own in on opening.
        var scriptText = script, data: URL?, dataNote = ""
        if let kept = sessionDataFile {
            if FileManager.default.fileExists(atPath: kept.path) {
                data = kept
                scriptText = RSessionScriptData.replacingLiterals(in: script, valued: kept.path, with: RSessionFormat.dataEntry)
                scriptText = RSessionScriptData.withMarker(scriptText, name: RSessionFormat.dataEntry)
            } else { dataNote = " The worksheet data the Script reads are no longer there, so they are not in it." }
        }
        let title = url.deletingPathExtension().lastPathComponent
        let description = try RSessionFormat.description(title: title, saved: Date(), rVersion: rVersion, packages: packages,
                                                         workspace: workspace != nil, data: data != nil)
        var entries: [[String: Any]] = [["name": "session.json", "text": description], ["name": "script.R", "text": scriptText],
                                        ["name": "console.json", "text": consoleText]]
        for chart in console.charts { entries.append(["name": chart.entry, "file": chart.file.path]) }
        if let workspace { entries.append(["name": "workspace.RData", "file": workspace.path]) }
        if let data { entries.append(["name": RSessionFormat.dataEntry, "file": data.path]) }
        let staging = try FileReplacement.stagingFolder(beside: url, chosen: chosen)
        defer { try? FileManager.default.removeItem(at: staging) }
        let staged = staging.appendingPathComponent("file.tmp")
        let written = try await viewer.rSessionRequest(["write": ["destination": staged.path, "entries": entries] as [String: Any]])
        // The hash remembered is of the file as written here, before it is put in place
        guard let hash = written["sha256"] as? String else { throw RSessionFailure(message: "The file could not be checked after it was written.") }
        try FileReplacement.install(staged, at: url, chosen: chosen)
        RSessionTrust.add(hash)
        // The Script as it was saved: an edit made while the file was being written is still the user's unsaved work.
        sessionFileURL = url; baselineSource = script; savedSource = script; aiRan = false
        sessionFileHasVariables = workspace != nil; sessionVariablesLeftInFile = false
        viewer.noteRSessionSaved(document, at: url)
        var saved: String = "(the R session is saved as " + url.lastPathComponent
        if workspace == nil { saved += ", without R's variables: R is not running" }
        saved += ")"
        sayNotice(saved + dataNote)
    }

    /// What the session file's Console held, followed by the notice that says so. Shown each time R starts until it is
    /// first ready: StatsDirect prepares R and then starts it, and each step clears the Console. Nothing here is run, and
    /// a chart is only ever shown as a picture.
    private func showRestoredSession() {
        guard let restored else { return }
        restoredPictures = [:]
        var charts = 0, unshown = 0
        for entry in restored.entries {
            let run = (entry["run"] as? Int).map { "saved-run-\($0)" }
            let text: String = entry["text"] as? String ?? ""
            var event: [String: Any]
            switch entry["type"] as? String {
            case "input":
                let prompt: String = entry["prompt"] as? String ?? "> "
                event = ["type": "inputEcho", "text": text, "prompt": prompt, "origin": "saved"]
                outputText = String((outputText + text + "\n").suffix(1_000_000))
            case "output":
                let stream: String = entry["stream"] as? String == "stderr" ? "stderr" : "stdout"
                event = ["type": "output", "stream": stream, "text": text]
                outputText = String((outputText + text).suffix(1_000_000))
            case "notice":
                event = ["type": "notice", "text": text]
                outputText = String((outputText + text + "\n").suffix(1_000_000))
            case "chart":
                guard let path = entry["file"] as? String, let data = try? Data(contentsOf: URL(fileURLWithPath: path)) else { unshown += 1; continue }
                let file = URL(fileURLWithPath: path), id = "saved-chart-\(charts + 1)"
                var label: String = entry["label"] as? String ?? ""
                if label.trimmingCharacters(in: .whitespaces).isEmpty { label = "R chart" }
                if entry["mime"] as? String == "image/png" {
                    // The Console's own chart commands work on SVG and PDF: a PNG is given a PDF page of itself for them,
                    // and is saved again as the PNG it came as.
                    let copy = file.deletingPathExtension().appendingPathExtension("pdf")
                    guard let image = NSImage(data: data), let page = PDFPage(image: image) else { unshown += 1; continue }
                    let pdf = PDFDocument(); pdf.insert(page, at: 0)
                    guard pdf.write(to: copy) else { unshown += 1; continue }
                    plots[id + ":1"] = Plot(url: copy, page: 0, mime: "application/pdf", commandID: run)
                    restoredPictures[id + ":1"] = file
                    let preview: String = "data:image/png;base64," + data.base64EncodedString()
                    event = ["type": "plot", "plotId": id, "revision": 1, "mime": "application/pdf", "preview": preview, "label": label]
                } else {
                    guard (try? ReportImageClipboard.svgMarkup(data)) != nil else { unshown += 1; continue }
                    plots[id + ":1"] = Plot(url: file, page: 0, mime: "image/svg+xml", commandID: run)
                    let preview: String = "data:image/svg+xml;base64," + data.base64EncodedString()
                    event = ["type": "plot", "plotId": id, "revision": 1, "mime": "image/svg+xml", "preview": preview, "label": label]
                }
                charts += 1
            default: continue
            }
            if let run { event["commandId"] = run }
            forward(event)
        }
        sayNotice(RSessionFormat.openingNotice(savedUtc: restored.savedUtc))
        if unshown == 1 { sayNotice("One chart could not be shown and was left out.") }
        else if unshown > 1 { sayNotice(String(unshown) + " charts could not be shown and were left out.") }
    }

    /// R is ready for the first time since the session was opened: the packages it had attached are attached, oldest
    /// first, and then its variables loaded. From now on a restart clears the Console as it does for any other.
    private func loadRestoredSession() {
        guard let contents = restored, let folder = restoredFolder else { return }
        restored = nil
        let wanted = folder.appendingPathComponent("packages.txt"), answer = folder.appendingPathComponent("restored.txt")
        let names: String = contents.packages.map { $0 + "\n" }.joined()
        try? Data(names.utf8).write(to: wanted)
        try? FileManager.default.removeItem(at: answer)
        restoring = true
        startService(RSessionFormat.loadCode(wanted: wanted, workspace: contents.workspace, result: answer)) { [weak self] result in
            // The copy of the variables has served its purpose; the charts stay until the console closes.
            if let file = contents.workspace { try? FileManager.default.removeItem(at: file) }
            guard let self else { return }
            self.restoring = false
            guard !self.closed else { return }
            var lines: [String] = []
            if case .success = result { lines = RSessionFormat.lines(answer) ?? [] }
            guard lines.count >= 2 else {
                self.sayNotice("R could not load the saved session's packages and variables. The Script and the Console's output are as they were saved.")
                return
            }
            if lines[0] == "loaded" { self.sessionVariablesLeftInFile = false; self.hasExecuted = true }
            if lines[0] == "failed" { self.sayNotice("R could not load the saved variables. The Script and the Console's output are as they were saved.") }
            else if contents.variablesDeclined { self.sayNotice("R's variables were not loaded, as you chose.") }
            if !contents.rVersion.isEmpty, lines[1] != contents.rVersion {
                var versions: String = "This session was saved with R " + contents.rVersion
                versions += "; this is R " + lines[1] + "."
                self.sayNotice(versions)
            }
            if lines.count > 2 {
                var notice = "These packages were loaded in the saved session and are not installed here: "
                if lines.count == 3 { notice = "This package was loaded in the saved session and is not installed here: " }
                let missing: String = lines.dropFirst(2).joined(separator: ", ")
                self.sayNotice(notice + missing + ".")
            }
        }
    }
}

extension Viewer {
    @discardableResult func openConsoleInExternalR(_ doc: Document) -> URL? {
        guard documents.contains(where: { $0 === doc }), let pane = doc.rConsolePane else { return nil }
        return openScriptInExternalR(pane.sourceText, name: pane.scriptName, launchRoot: RExternalScript.launchRoot, document: doc)
    }
    /// R+ and the console's Open in R (rule 6.2): RStudio gets one new file in R Scripts, R.app runs a copy that goes
    /// when R ends, and with neither the script is saved in R Scripts. Returns the script file written now, if any.
    @discardableResult func openScriptInExternalR(_ source: String, name: String, launchRoot: URL,
                                                   document: Document, echo: Bool = true) -> URL? {
        let save: (Viewer, String) -> URL? = { viewer, note in
            do {
                let url = try RExternalScript.saveFallback(source, name: name, echo: echo)
                viewer.status.stringValue = "Saved \(url.path)" + note; return url
            } catch { viewer.showError("Open in R failed: \(error.localizedDescription)"); return nil }
        }
        guard RExternalScript.opensExternally else { return save(self, "") }
        let open: () -> URL? = { [weak self, weak document] in
            guard let self, let document, self.documents.contains(where: { $0 === document }) else { return nil }
            return RExternalScript.open(source, name: name, launchRoot: launchRoot, echo: echo) { [weak self, weak document] text in
                guard let self, let document, self.documents.contains(where: { $0 === document }) else { return }
                self.status.stringValue = text
            }
        }
        guard RRuntime.executable() == nil else { return open() }
        RInstaller.shared.ensureInstalled { [weak self, weak document] installed in
            guard let self, let document, self.documents.contains(where: { $0 === document }) else { return }
            // Without R, nothing can open the script: keep it in R Scripts, as when no R application is installed.
            _ = installed ? open() : save(self, "; install RStudio or R to open it")
        }
        return nil
    }
    @objc func newRConsolePrototype() { makeRConsole() }
    @discardableResult func makeRConsole(script: String = "", title: String? = nil, saved: Bool = false, autoRun: Bool = false,
                                        startInScript: Bool = false, allowReportOutput: Bool = false) -> Document {
        var number = 1
        while documents.contains(where: { $0.kind == "r" && ($0.title == "R Console \(number)" || $0.title.hasPrefix("R Console \(number): ")) }) { number += 1 }
        let doc = newDocument(kind: "r", title: "R Console \(number)" + (title.map { ": " + $0 } ?? ""))
        let pane = RConsolePane(viewer: self, document: doc, script: script, saved: saved, autoRun: autoRun,
                                startInScript: startInScript, allowReportOutput: allowReportOutput)
        doc.rConsolePane = pane
        pane.load()
        return doc
    }
}
