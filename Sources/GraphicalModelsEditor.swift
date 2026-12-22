import AppKit
import WebKit
import UniformTypeIdentifiers

extension Viewer {
    /// The editor takes Open, Save and Save As while its tab is the document in front.
    var activeGraphEditor: GraphicalModelsEditor? {
        guard let editor = graphicalModels, editor.inFront else { return nil }
        return editor
    }
    @objc func showGraphicalModels() {
        if graphicalModels == nil { graphicalModels = GraphicalModelsEditor(viewer: self) }
        graphicalModels?.show()
    }
}

extension Document {
    /// The kind of the Graphical models tab. No other document has it.
    static let diagramKind = "diagram"
    /// The Graphical models tab is never data: no analysis, assistant or Learning question reads it, and it is not offered to them.
    var isDiagram: Bool { kind == Document.diagramKind }
}

/// The Graphical models editor: one document tab, as wide as the window, beside workbooks, reports and scripts. Iain's ruling of
/// 22 December 2026: the pane docked at the right in Windows 5.4.15 left a diagram too little room; Windows 5.4.16 has the
/// same tab. Closing the tab closes the editor, after a question when the diagram has unsaved changes. It is local: it never
/// registers a tutor, analysis, generic grid or file URL message handler.
@MainActor final class GraphicalModelsEditor: NSObject, WKNavigationDelegate, WKScriptMessageHandlerWithReply {
    static let caption = "Graphical models"
    static let closeQuestion = "Discard your unsaved diagram changes and close? Choose No to return to the diagram and save it."
    /// graphics/graphical_models.htm, by its Help context number.
    static let helpTopic = "1407"

    private weak var viewer: Viewer?
    let web: WKWebView
    /// The editor's tab, while it is open.
    private(set) var document: Document?
    private let page: URL
    private(set) var ready = false
    private var recovery: String?
    private(set) var changed = false
    private var boundWorkbook: String?
    /// The workbook that was last in front. The editor's own tab in front is no other workbook: the page keeps reading this one.
    private weak var lastWorkbook: Document?
    func hasUnsavedDiagram(in doc: Document) -> Bool { changed && boundWorkbook == doc.id }

    private var reloading = false
    private var requestInFlight = false
    private var reporting = false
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

    var visible: Bool { document != nil }
    /// The window the tab is in, which takes its file panels and its question.
    var window: NSWindow? { visible ? viewer?.window : nil }
    /// The tab is the document in front, and no other window has the keyboard.
    var inFront: Bool {
        guard let viewer, let doc = document, viewer.active === doc else { return false }
        guard let key = NSApp.keyWindow else { return true }
        return key === viewer.window || key === viewer.window.attachedSheet
    }
    /// The keyboard is in the diagram's page: Undo and Redo then belong to the diagram.
    var hasKeyboard: Bool {
        guard inFront, let viewer, let responder = viewer.window.firstResponder as? NSView else { return false }
        return responder.isDescendant(of: web)
    }
    /// The tab's caption, marked while the diagram has unsaved changes.
    var title: String { changed ? Self.caption + " *" : Self.caption }

    init(viewer: Viewer) {
        self.viewer = viewer
        page = viewer.root.appendingPathComponent("GraphicalModels/index.html").standardizedFileURL
        let config = WKWebViewConfiguration()
        config.websiteDataStore = .nonPersistent()
        config.preferences.javaScriptCanOpenWindowsAutomatically = false
        // As for every document page: no http(s) or ws(s) load, whatever the page holds.
        if let block = Document.networkBlock { config.userContentController.add(block) }
        // The page lays its diagram out as it loads, which may be behind a workbook: it is given the room a tab has.
        web = WKWebView(frame: viewer.tabs.bounds, configuration: config)
        super.init()
        web.navigationDelegate = self
        web.configuration.userContentController.addScriptMessageHandler(self, contentWorld: .page, name: Self.channel)
        load()
    }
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

    private func noteWorkbook(_ viewer: Viewer) {
        if let doc = viewer.active, doc.kind == "grid" { lastWorkbook = doc }
    }
    private func showChanged() {
        guard let viewer, let doc = document, doc.title != title else { return }
        viewer.retitleDocument(doc, title)
    }
    /// Opens the tab, or selects it. Asked for from the menu it comes to the front and takes the keyboard; opened with a
    /// workbook that holds a diagram it is added behind that workbook.
    func show(focus: Bool = true) {
        guard let viewer else { return }
        noteWorkbook(viewer)
        if document == nil {
            let doc = Document(kind: Document.diagramKind, title: title, access: viewer.root)
            // The tab shows the editor's own page, which answers to this class alone.
            doc.web = web
            doc.item.view = web
            document = doc
            viewer.documents.append(doc)
            viewer.tabs.addTabViewItem(doc.item)
            viewer.updateWindowMenu()
        }
        if focus, let doc = document {
            viewer.tabs.selectTabViewItem(doc.item)
            if viewer.window.isMiniaturized { viewer.window.deminiaturize(nil) }
            viewer.window.makeKeyAndOrderFront(nil)
            if viewer.window.attachedSheet == nil { viewer.window.makeFirstResponder(web) }
        }
        workbooksChanged()
    }
    private func discardQuestion() -> NSAlert {
        let alert = NSAlert()
        alert.messageText = Self.closeQuestion
        // No is the answer Return gives: it loses nothing.
        alert.addButton(withTitle: "No")
        alert.addButton(withTitle: "Yes").hasDestructiveAction = true
        return alert
    }
    /// The tab's close button, or Close in the File menu. An unsaved diagram is asked about first, in its tab; No leaves it open.
    func requestClose() {
        guard let viewer, let doc = document else { return }
        guard !requestInFlight, !reporting, viewer.window.attachedSheet == nil else { NSSound.beep(); return }
        guard changed else { shutdown(); return }
        viewer.tabs.selectTabViewItem(doc.item)
        discardQuestion().beginSheetModal(for: viewer.window) { [weak self] response in
            if response == .alertSecondButtonReturn { self?.shutdown() }
        }
    }
    /// Asked once more when StatsDirect closes with an unsaved diagram. No returns to the diagram, to be saved.
    func allowsDiscard() -> Bool {
        guard visible else { return true }
        guard !requestInFlight, !reporting, window?.attachedSheet == nil else { show(); return false }
        guard changed else { return true }
        show()
        return discardQuestion().runModal() == .alertSecondButtonReturn
    }
    /// The tab has closed, or StatsDirect is closing: the page goes, and its tab with it.
    func shutdown() {
        ready = false
        web.configuration.userContentController.removeScriptMessageHandler(forName: Self.channel, contentWorld: .page)
        let doc = document
        document = nil
        guard let viewer else { return }
        if viewer.graphicalModels === self { viewer.graphicalModels = nil }
        if let doc, viewer.documents.contains(where: { $0 === doc }) { viewer.remove(doc) }
    }
    @objc func showHelp() { viewer?.helpPane.showTopic(Self.helpTopic) }

    func command(_ name: String) {
        guard ready, let viewer else { return }
        web.evaluateJavaScript("window.statsDirectDAG.command(\(viewer.jsString(name)))")
    }
    func workbooksChanged() {
        if let viewer { noteWorkbook(viewer) }
        guard ready, !queued else { return }
        queued = true
        DispatchQueue.main.async { [weak self] in
            guard let self else { return }
            self.queued = false
            self.command("catalog")
        }
    }
    /// A workbook that holds a diagram has opened while the editor is open: the page takes its diagram, if nothing unsaved is lost.
    func openWorkbook(_ doc:Document) {
        guard ready else { return }
        web.callAsyncJavaScript("await window.statsDirectDAG.openWorkbook(id)", arguments:["id":doc.id], in:nil, in:.page) { [weak self] result in
            if case .success = result { self?.show(focus: false) }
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
    /// The picture, the adjustment check and the variables go into the report that receives results, as one item
    /// (GraphicalModelsView.AddToReport). One thing at a time: a save or a file panel that is open, or an item on its way, is
    /// finished first. The answer is the report's name; a refusal says why, in the page's status line.
    private func addToReport(_ item: Any?, viewer: Viewer) async throws -> String {
        guard !requestInFlight, !reporting, window?.attachedSheet == nil, viewer.window.attachedSheet == nil else {
            throw GraphicalReport.Refused(GraphicalReport.busy)
        }
        reporting = true
        defer { reporting = false }
        let html = try GraphicalReport.html(item)
        let converted: [String: Any]
        do { converted = try await ReportImporter.convert(html: html, resources: viewer.root) }
        catch { throw GraphicalReport.Refused(GraphicalReport.failed) }
        guard let body = converted["html"] as? String, !body.isEmpty else { throw GraphicalReport.Refused(GraphicalReport.failed) }
        let entry = ReportEntry(id: UUID().uuidString, title: GraphicalReport.title, operation: "", body: body, record: nil)
        return try viewer.addResult(entry).title
    }

    private func books(_ viewer: Viewer) -> [[String: Any]] {
        noteWorkbook(viewer)
        let current = viewer.documents.first { $0 === lastWorkbook }
        return viewer.documents.filter { $0.kind == "grid" }.map { doc in
            ["id": doc.id, "name": (doc.workbookName as NSString).lastPathComponent,
             "revision": doc.gridVersion, "active": doc === current,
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
            showChanged()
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
            // The example's workbook opens behind the diagram that asked for it.
            if let own = document { viewer.tabs.selectTabViewItem(own.item) }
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
            // The file name is asked for over the diagram, which stays in front.
            viewer.window.makeKeyAndOrderFront(nil)
            viewer.saveExcel(doc)
        case "help":
            showHelp()
            reply(true,nil)
        case "report":
            Task { @MainActor in
                do { reply(try await self.addToReport(body["item"], viewer: viewer), nil) }
                catch { reply(nil, error.localizedDescription) }
            }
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
