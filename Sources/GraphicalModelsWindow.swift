import AppKit
import WebKit
import UniformTypeIdentifiers

extension Viewer {
    var activeGraphEditor: GraphicalModelsWindow? {
        guard let editor = graphicalModels, editor.window?.isKeyWindow == true else { return nil }
        return editor
    }
    @objc func showGraphicalModels() {
        if graphicalModels == nil { graphicalModels = GraphicalModelsWindow(viewer: self) }
        graphicalModels?.window?.makeKeyAndOrderFront(nil)
    }
}

/// A separate local editor. It never registers a tutor, analysis, generic grid or file URL message handler.
@MainActor final class GraphicalModelsWindow: NSWindowController, NSWindowDelegate, WKNavigationDelegate, WKScriptMessageHandlerWithReply {
    private weak var viewer: Viewer?
    let web: WKWebView
    private let page: URL
    private(set) var ready = false
    private var recovery: String?
    private var changed = false
    private var boundWorkbook: String?
    func hasUnsavedDiagram(in doc: Document) -> Bool { changed && boundWorkbook == doc.id }

    private var reloading = false
    private var requestInFlight = false
    private var queued = false
    private let limit = 2 << 20
    private static let channel = "graphicalModels"
    private enum Failure: LocalizedError {
        case stale, invalid, file
        var errorDescription: String? {
            switch self {
            case .stale: return "The workbook changed or is unavailable. Finish any cell edit, refresh and read the headings again."
            case .invalid: return "This request cannot be completed. Check the worksheet and heading range."
            case .file: return "Choose a UTF-8 diagram file of at most 2 MB."
            }
        }
    }

    init(viewer: Viewer) {
        self.viewer = viewer
        page = viewer.root.appendingPathComponent("GraphicalModels/index.html").standardizedFileURL
        let config = WKWebViewConfiguration()
        config.websiteDataStore = .nonPersistent()
        web = WKWebView(frame: .zero, configuration: config)
        let display = viewer.window.screen?.visibleFrame.size ?? NSSize(width: 1250, height: 800)
        let size = NSSize(width: min(1370, display.width - 32), height: min(855, display.height - 70))
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: size),
            styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
        super.init(window: window)
        window.title = "Graphical models"
        window.isReleasedWhenClosed = false
        window.minSize = NSSize(width: 850, height: 545)
        window.tabbingMode = .disallowed
        window.contentView = web
        window.delegate = self
        window.center()
        web.navigationDelegate = self
        web.configuration.userContentController.addScriptMessageHandler(self, contentWorld: .page, name: Self.channel)
        load()
    }
    required init?(coder: NSCoder) { fatalError("Use init(viewer:)") }
    private func load() { web.loadFileURL(page, allowingReadAccessTo: page.deletingLastPathComponent()) }

    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction,
                 decisionHandler: @escaping (WKNavigationActionPolicy) -> Void) {
        // Among other things this prevents Reload discarding the user's diagram.
        decisionHandler(!ready && action.navigationType == .other && action.targetFrame?.isMainFrame == true
            && action.request.url?.standardizedFileURL == page ? .allow : .cancel)
    }
    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        ready = false
        if !reloading { reloading = true; load() }
    }
    func command(_ name: String) {
        guard ready, let viewer else { return }
        web.evaluateJavaScript("window.statsDirectDAG.command(\(viewer.jsString(name)))")
    }
    func workbooksChanged() {
        guard ready, !queued else { return }
        queued = true
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            self.queued = false
            self.command("catalog")
        }
    }
    func openWorkbook(_ doc:Document) {
        guard ready else { return }
        web.callAsyncJavaScript("await window.statsDirectDAG.openWorkbook(id)", arguments:["id":doc.id], in:nil, in:.page) { [weak self] result in
            if case .success = result { self?.window?.makeKeyAndOrderFront(nil) }
        }
    }
    func workbookSaved(_ doc:Document) {
        guard ready else { return }
        web.callAsyncJavaScript("await window.statsDirectDAG.workbookSaved(id)", arguments:["id":doc.id], in:nil, in:.page) { _ in }
    }
    func prepareWorkbookSave(_ doc:Document, completion:@escaping (Bool)->Void) {
        web.callAsyncJavaScript("return await window.statsDirectDAG.prepareWorkbookSave(id)", arguments:["id":doc.id], in:nil, in:.page) { result in
            completion((try? result.get()) as? Bool == true)
        }
    }
    func windowDidBecomeKey(_ notification: Notification) { workbooksChanged() }
    func windowShouldClose(_ sender: NSWindow) -> Bool { allowsDiscard() }
    func windowWillClose(_ notification: Notification) {
        ready = false
        web.configuration.userContentController.removeScriptMessageHandler(forName: Self.channel, contentWorld: .page)
        viewer?.graphicalModels = nil
    }
    func allowsDiscard() -> Bool {
        guard !requestInFlight, window?.attachedSheet == nil else { window?.makeKeyAndOrderFront(nil); return false }
        guard changed else { return true }
        window?.makeKeyAndOrderFront(nil)
        let alert = NSAlert()
        alert.messageText = "Save changes to the diagram?"
        alert.informativeText = "Closing without saving will discard your edits."
        alert.addButton(withTitle: "Save…")
        alert.addButton(withTitle: "Cancel")
        alert.addButton(withTitle: "Discard").hasDestructiveAction = true
        switch alert.runModal() {
        case .alertFirstButtonReturn: command("save"); return false
        case .alertThirdButtonReturn: return true
        default: return false
        }
    }

    private func books(_ viewer: Viewer) -> [[String: Any]] {
        viewer.documents.filter { $0.kind == "grid" }.map { doc in
            ["id": doc.id, "name": (doc.workbookName as NSString).lastPathComponent,
             "revision": doc.gridVersion, "active": doc === viewer.active,
             "hasModels":doc.hasGraphicalModels, "warning":doc.graphicalModelsWarning ?? "",
             "canEmbed":doc.csvSaveName == nil && doc.rDataFormat == nil && doc.graphicalModelsWarning == nil,
             "available": doc.gridPageReady && !doc.gridUnavailable && doc.pendingWorkbook == nil && !doc.web.isLoading]
        }
    }
    private func gridRequest(_ request: [String:Any], action: String, viewer: Viewer) async throws -> Any {
        guard let id = request["id"] as? String,
              let doc = viewer.documents.first(where: { $0.id == id && $0.kind == "grid" }) else { throw Failure.stale }
        let version = doc.gridVersion, name = doc.workbookName
        func valid() -> Bool {
            viewer.documents.contains { $0 === doc } && !doc.gridUnavailable && doc.gridPageReady && !doc.web.isLoading
                && !doc.gridValuePending && doc.pendingWorkbook == nil && doc.gridVersion == version && doc.workbookName == name
                && request["revision"] as? Int == version && request["name"] as? String == (name as NSString).lastPathComponent
                && doc.web.url?.standardizedFileURL == viewer.root.appendingPathComponent("Grid/index.html").standardizedFileURL
        }
        guard valid() else { throw Failure.stale }
        let result: Any?
        do {
            if action == "bookModels" {
                guard doc.hasGraphicalModels else { return NSNull() }
                result=try await doc.web.callAsyncJavaScript("return window.statsDirectGrid.graphicalBook(name)",
                    arguments:["name":(name as NSString).lastPathComponent],in:nil,contentWorld:.page)
            } else if action == "storeModel" {
                guard !doc.fileBusy, doc.rDataFormat == nil, doc.csvSaveName == nil, doc.graphicalModelsWarning == nil,
                      var model = request["model"] as? [String:Any] else { throw Failure.stale }
                model["workbookName"]=(name as NSString).lastPathComponent
                doc.fileBusy=true
                defer { doc.fileBusy=false }
                let stored=try await doc.web.callAsyncJavaScript("return window.statsDirectGrid.storeGraphicalModel(model)",
                    arguments:["model":model],in:nil,contentWorld:.page)
                guard viewer.documents.contains(where: { $0 === doc }), let stored else { throw Failure.stale }
                doc.hasGraphicalModels=true
                doc.gridDirty=true
                doc.gridVersion += 1
                viewer.worksheetAI?.worksheetStateChanged(doc)
                viewer.gridStatus(doc, "Diagram added to this workbook. Save the Excel workbook to keep it on disk.")
                return ["library":stored, "revision":doc.gridVersion]
            } else if action == "sheets" {
                result = try await doc.web.evaluateJavaScript("window.statsDirectGrid.graphicalSheets()")
            } else {
                guard let sheet = request["sheet"] as? [String:Any], let index = sheet["index"] as? Int,
                      let row = request["row"] as? Int, (0...1048576).contains(row),
                      let from = request["from"] as? String, let to = request["to"] as? String,
                      from.count <= 3, to.count <= 3 else { throw Failure.invalid }
                result = try await doc.web.callAsyncJavaScript(
                    "return window.statsDirectGrid.graphicalHeadings(index, row, first, last, expected)",
                    arguments: ["index":index,"row":row,"first":from,"last":to,"expected":sheet], in:nil, contentWorld:.page)
            }
        } catch {
            if let message=(error as NSError).userInfo["WKJavaScriptExceptionMessage"] as? String {
                throw NSError(domain:"GraphicalModels",code:1,userInfo:[NSLocalizedDescriptionKey:String(message.prefix(240))])
            }
            throw Failure.stale
        }
        guard valid(), let result else { throw Failure.stale }
        return result
    }

    // The same local, permission-preserving file writer used for the app's other exports.
    func write(_ text: String, to url: URL, chosen: ChosenName) throws {
        guard text.utf8.count <= limit else { throw Failure.file }
        try FileReplacement.write(Data(text.utf8), to:url, chosen:chosen)
    }
    func read(_ url: URL) throws -> String {
        let handle = try FileHandle(forReadingFrom: url)
        defer { try? handle.close() }
        guard let data = try handle.read(upToCount:limit + 1), data.count <= limit,
              let result = String(data:data, encoding:.utf8) else { throw Failure.file }
        return result
    }
    private func fileRequest(_ request: [String:Any], action: String) async throws -> Any {
        guard let window, !requestInFlight else { throw Failure.invalid }
        requestInFlight = true
        defer { requestInFlight = false }
        if action == "open" {
            let panel = NSOpenPanel()
            panel.allowedContentTypes = [.json]
            panel.allowsMultipleSelection = false
            panel.canChooseDirectories = false
            guard await panel.beginSheetModal(for: window) == .OK, let url = panel.url else { return NSNull() }
            return try read(url)
        }
        guard let text = request["text"] as? String, let title = request["title"] as? String else { throw Failure.invalid }
        let svg = action == "svg"
        let panel = NSSavePanel()
        panel.allowedContentTypes = svg ? [.svg] : [.json]
        let safe = title.components(separatedBy:CharacterSet(charactersIn:"/:\n\r")).joined(separator:"-")
        panel.nameFieldStringValue = String(safe.prefix(64)) + (svg ? ".svg" : ".json")
        panel.title = svg ? "Export Diagram" : "Save Diagram"
        guard await panel.beginSheetModal(for:window) == .OK, let url = panel.url else { return false }
        try write(text, to:url, chosen:ChosenName(url))
        return true
    }
    func userContentController(_ controller: WKUserContentController, didReceive message: WKScriptMessage,
                               replyHandler reply: @escaping @MainActor @Sendable (Any?,String?) -> Void) {
        guard let viewer, message.name == Self.channel, message.webView === web, message.frameInfo.isMainFrame,
              message.frameInfo.request.url?.standardizedFileURL == page,
              let body = message.body as? [String:Any], let action = body["action"] as? String else {
            reply(nil, Failure.invalid.localizedDescription); return
        }
        switch action {
        case "ready":
            ready = true; reloading = false
            reply(["recovery":recovery ?? "", "dirty":changed], nil)
        case "state":
            if let text = body["text"] as? String, text.utf8.count <= limit { recovery = text }
            boundWorkbook = body["source"] as? String
            changed = body["dirty"] as? Bool == true
            window?.isDocumentEdited = changed
            reply(true,nil)
        case "catalog": reply(books(viewer),nil)
        case "sample":
            // A new document of known synthetic headings. Never reuse a workbook by its name.
            let name = "Coaching study.xlsx"
            let doc = viewer.newDocument(kind:"grid", title:name, url:viewer.root.appendingPathComponent("Grid/index.html"))
            doc.workbookName = name
            let labels = ["Prior score","Coaching","Practice","Exam score","Survey reply"]
            let cells: [[String:Any]] = labels.enumerated().map { ["col":$0.offset,"row":0,"kind":"text","text":$0.element] }
            doc.pendingWorkbook = ["name":name, "formulaCount":0,
                "sheets":[["name":"Study","rows":100,"columns":8,"headerRow":true,"cells":cells]]]
            reply(doc.id,nil)
        case "return":
            if let id = body["id"] as? String, let doc = viewer.documents.first(where: { $0.id == id && $0.kind == "grid" }) {
                viewer.tabs.selectTabViewItem(doc.item)
            }
            viewer.window.makeKeyAndOrderFront(nil)
            reply(true,nil)
        case "saveWorkbook":
            guard let id=body["id"] as? String, let doc=viewer.documents.first(where: { $0.id == id && $0.kind == "grid" }),
                  doc.hasGraphicalModels, !doc.fileBusy, !doc.gridUnavailable, window?.attachedSheet == nil,
                  viewer.window.attachedSheet == nil else { reply(nil,Failure.stale.localizedDescription);return }
            reply(true,nil)
            viewer.tabs.selectTabViewItem(doc.item)
            viewer.window.makeKeyAndOrderFront(nil)
            viewer.saveExcel(doc)
        case "sheets","headings","bookModels","storeModel","open","save","svg":
            Task { @MainActor in
                do {
                    if ["sheets","headings","bookModels","storeModel"].contains(action) {
                        reply(try await self.gridRequest(body,action:action,viewer:viewer), nil)
                    } else {
                        reply(try await self.fileRequest(body,action:action), nil)
                    }
                } catch { reply(nil,error.localizedDescription) }
            }
        default: reply(nil,Failure.invalid.localizedDescription)
        }
    }
}
