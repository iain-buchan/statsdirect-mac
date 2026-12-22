import AppKit
import WebKit
import UniformTypeIdentifiers

extension Viewer {
    /// The editor takes Open, Save, Undo and Redo while the keyboard is in it: in its own window when popped out, in its page
    /// when docked.
    var activeGraphEditor: GraphicalModelsPane? {
        guard let editor = graphicalModels, editor.hasKeyboard else { return nil }
        return editor
    }
    @objc func showGraphicalModels() {
        if graphicalModels == nil { graphicalModels = GraphicalModelsPane(viewer: self) }
        graphicalModels?.show()
    }
}

/// The Graphical models editor: a pane at the right of the main window that can be popped out as a window, as Windows 5.4.15
/// has it (GraphicalModelsView.cs). Close hides it and keeps the diagram until StatsDirect closes, which is when an unsaved
/// diagram is asked about, once. It is local: it never registers a tutor, analysis, generic grid or file URL message handler.
@MainActor final class GraphicalModelsPane: NSObject, NSWindowDelegate, WKNavigationDelegate, WKScriptMessageHandlerWithReply {
    static let caption = "Graphical models"
    static let closeQuestion = "Discard your unsaved diagram changes and close? Choose No to return to the diagram and save it."
    /// Windows' lengths: docked, the pane opens at the larger of half the window and 860 and is never dragged narrower than 420;
    /// popped out, its window opens at 1460 by 950 where the screen has the room.
    static let dockWidth: CGFloat = 860
    static let narrowest: CGFloat = 420
    /// graphics/graphical_models.htm, by its Help context number.
    static let helpTopic = "1407"

    private weak var viewer: Viewer?
    let view = NSView(frame: NSRect(x: 0, y: 0, width: 860, height: 600))
    let web: WKWebView
    let heading = NSTextField(labelWithString: GraphicalModelsPane.caption)
    let helpButton = NSButton(title: "Help", target: nil, action: nil)
    let modeButton = NSButton(title: "Pop out", target: nil, action: nil)
    let closeButton = NSButton(title: "×", target: nil, action: nil)
    private(set) var visible = false
    private(set) var floating = false
    private(set) var floatingWindow: NSWindow?
    private var width: CGFloat = 0
    private let page: URL
    private(set) var ready = false
    private var recovery: String?
    private(set) var changed = false
    private var boundWorkbook: String?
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

    /// Docked beside the documents and showing.
    var docked: Bool { visible && !floating }
    /// The window the pane is in, which takes its file panels: the main window when docked, its own when popped out, none when closed.
    var window: NSWindow? { visible ? (floating ? floatingWindow : viewer?.window) : nil }
    var hasKeyboard: Bool {
        guard visible, let window = view.window, window.isKeyWindow else { return false }
        if window === floatingWindow { return true }
        guard let responder = window.firstResponder as? NSView else { return false }
        return responder.isDescendant(of: view)
    }

    init(viewer: Viewer) {
        self.viewer = viewer
        page = viewer.root.appendingPathComponent("GraphicalModels/index.html").standardizedFileURL
        let config = WKWebViewConfiguration()
        config.websiteDataStore = .nonPersistent()
        web = WKWebView(frame: .zero, configuration: config)
        super.init()
        heading.font = .systemFont(ofSize: 12, weight: .semibold)
        heading.lineBreakMode = .byTruncatingTail
        heading.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        heading.setAccessibilityIdentifier("graphical-models-heading")
        helpButton.target = self; helpButton.action = #selector(showHelp)
        helpButton.toolTip = "Open the Help page on Graphical models"
        modeButton.target = self; modeButton.action = #selector(toggleMode)
        closeButton.target = self; closeButton.action = #selector(hide)
        closeButton.setAccessibilityLabel("Close Graphical models")
        closeButton.toolTip = "Close Graphical models. The diagram is kept until StatsDirect closes."
        let top = NSStackView()
        top.spacing = 6
        top.addView(heading, in: .leading)
        for button in [helpButton, modeButton, closeButton] {
            button.controlSize = .small
            top.addView(button, in: .trailing)
        }
        top.translatesAutoresizingMaskIntoConstraints = false
        web.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(top); view.addSubview(web)
        // The pane can be dragged or laid out narrower than its heading row for a moment: the row gives way, not the layout.
        let trailing = top.trailingAnchor.constraint(equalTo: view.trailingAnchor, constant: -6)
        trailing.priority = .defaultHigh
        NSLayoutConstraint.activate([
            top.topAnchor.constraint(equalTo: view.topAnchor, constant: 5),
            top.leadingAnchor.constraint(equalTo: view.leadingAnchor, constant: 8), trailing,
            web.topAnchor.constraint(equalTo: top.bottomAnchor, constant: 5),
            web.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            web.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            web.bottomAnchor.constraint(equalTo: view.bottomAnchor)
        ])
        view.autoresizingMask = [.width, .height]
        showMode()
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

    private func showMode() {
        modeButton.title = floating ? "Dock" : "Pop out"
        modeButton.toolTip = floating ? "Dock Graphical models beside the workspace" : "Open Graphical models in a separate window"
    }
    private func showChanged() {
        heading.stringValue = changed ? Self.caption + " *" : Self.caption
        floatingWindow?.isDocumentEdited = changed
    }
    private func makeWindow(_ viewer: Viewer) -> NSWindow {
        let display = viewer.window.screen?.visibleFrame.size ?? NSSize(width: 1250, height: 800)
        let size = NSSize(width: min(1460, display.width - 32), height: min(950, display.height - 70))
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: size),
            styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
        window.title = Self.caption
        window.isReleasedWhenClosed = false
        window.minSize = NSSize(width: Self.narrowest, height: 360)
        window.tabbingMode = .disallowed
        window.delegate = self
        window.center()
        floatingWindow = window
        return window
    }
    /// Puts the pane where it is to show: beside the documents, or in its own window. The page is moved, never loaded again.
    private func place() {
        guard let viewer else { return }
        let split = viewer.workspaceSplit
        if view.superview === split { width = view.frame.width }
        view.removeFromSuperview()
        view.translatesAutoresizingMaskIntoConstraints = true
        view.autoresizingMask = [.width, .height]
        if floating {
            let window = floatingWindow ?? makeWindow(viewer)
            window.contentView = view
            window.orderFront(nil)
        } else {
            floatingWindow?.contentView = nil
            floatingWindow?.orderOut(nil)
            // One pane is docked beside the documents at a time on the Mac: AI Assist and a docked Help give way to the diagram,
            // as they do to each other. Help asked for while the diagram is docked opens in its own window (HelpPane.keepsClear).
            viewer.scriptAI.hide()
            viewer.worksheetAI?.hide()
            if viewer.helpPane.visible && viewer.helpPane.view.superview === split { viewer.helpPane.hide() }
            split.addArrangedSubview(view)
            split.adjustSubviews()
            let whole = split.bounds.width, bar = split.dividerThickness
            let wanted = width > 0 ? width : max(whole / 2, Self.dockWidth)
            let given = min(wanted, whole - 320 - bar)
            split.setPosition(max(320, whole - given - bar), ofDividerAt: 0)
        }
        split.adjustSubviews()
        showMode(); showChanged()
    }
    /// Shows the pane where it last was. Asked for from the menu it takes the keyboard; opened with a workbook it does not.
    func show(focus: Bool = true) {
        guard let viewer else { return }
        if !visible { visible = true; place() }
        if focus {
            let window = floating ? floatingWindow : viewer.window
            window?.makeKeyAndOrderFront(nil)
            if window?.attachedSheet == nil { window?.makeFirstResponder(web) }
        } else if floating { floatingWindow?.orderFront(nil) }
        workbooksChanged()
    }
    /// Close: the pane goes and the diagram stays, until StatsDirect closes.
    @objc func hide() {
        guard visible, let viewer else { return }
        let split = viewer.workspaceSplit
        visible = false
        if floating { floatingWindow?.orderOut(nil) } else {
            if view.superview === split { width = view.frame.width }
            view.removeFromSuperview()
            split.adjustSubviews()
        }
        if viewer.window.isVisible { (viewer.window.attachedSheet ?? viewer.window).makeKeyAndOrderFront(nil) }
    }
    /// Another pane is taking the place beside the documents. A popped-out editor stays where it is.
    func giveWay() { if docked { hide() } }
    @objc func toggleMode() {
        guard visible, window?.attachedSheet == nil else { return }
        floating.toggle()
        place()
        show()
    }
    @objc func showHelp() { viewer?.helpPane.showTopic(Self.helpTopic) }
    /// StatsDirect is closing, or a test has finished with the editor: the page and its window go.
    func shutdown() {
        ready = false; visible = false
        web.configuration.userContentController.removeScriptMessageHandler(forName: Self.channel, contentWorld: .page)
        view.removeFromSuperview()
        floatingWindow?.delegate = nil
        floatingWindow?.close()
        viewer?.workspaceSplit.adjustSubviews()
        if viewer?.graphicalModels === self { viewer?.graphicalModels = nil }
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
    /// A workbook that holds a diagram opens with the pane.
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
    func windowDidBecomeKey(_ notification: Notification) { workbooksChanged() }
    func windowShouldClose(_ sender: NSWindow) -> Bool { hide(); return false }
    /// Asked once, when StatsDirect closes (GraphicalModelsView.cs:130). No shows the diagram again, to be saved.
    func allowsDiscard() -> Bool {
        guard !requestInFlight, !reporting, window?.attachedSheet == nil else { show(); return false }
        guard changed else { return true }
        show()
        let alert = NSAlert()
        alert.messageText = Self.closeQuestion
        // No is the answer Return gives: it loses nothing.
        alert.addButton(withTitle: "No")
        alert.addButton(withTitle: "Yes").hasDestructiveAction = true
        if alert.runModal() == .alertSecondButtonReturn { return true }
        show()
        return false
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
