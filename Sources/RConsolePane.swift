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
        self.viewer = viewer; self.document = document; sourceText = script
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
        if type == "state", event["interrupting"] as? Bool == true { event["state"] = "interrupting" }
        if type == "session" {
            journal = []; journalBytes = 0; sequence = -1; plots = [:]; chartContextKey = nil; outputText = ""; hasExecuted = false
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
            if event["origin"] as? String == "console", !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                sourceText += (!sourceText.isEmpty && !sourceText.hasSuffix("\n") ? "\n" : "") + text + (text.hasSuffix("\n") ? "" : "\n")
            }
        }
        if ["output", "inputEcho", "notice"].contains(type), let text = event["text"] as? String {
            outputText = String((outputText + text + (type == "inputEcho" ? "\n" : "")).suffix(1_000_000))
        }
        if type == "plot" { previewPlot(event); return }
        forward(event)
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
                try FileReplacement.write(Data(self.sourceText.utf8), to: url, chosen: ChosenName(url))
                self.savedSource = self.sourceText
                if let doc = self.document { self.viewer?.noteDocumentSaved(doc, at: url) }
                self.viewer?.status.stringValue = "Saved " + url.lastPathComponent
            } catch { self.viewer?.showError(error.localizedDescription) }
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
