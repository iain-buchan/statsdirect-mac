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
        // The columns that are selected in the worksheet are listed as headings, with no further request (Windows 5.4.17).
        graphicalModels?.takeSelection()
    }
    /// A causal diagram that was kept as a file of its own, from File ▸ Open, Open Recent or a file given to StatsDirect: the
    /// Graphical Model Designer tab takes it, and asks first when the diagram on screen has unsaved changes.
    func openDiagramURL(_ url: URL) {
        let text: String
        do { text = try GraphicalModelsEditor.diagramText(url) }
        catch {
            let reason = (error as? GraphicalModelsEditor.NotDiagram)?.reason ?? "Check the file and try again."
            showError("Could not open '" + url.path + "' as a causal diagram. " + reason)
            return
        }
        if graphicalModels == nil { graphicalModels = GraphicalModelsEditor(viewer: self) }
        graphicalModels?.show()
        graphicalModels?.offer(text, named: url.lastPathComponent, from: url)
        noteRecentDocument(url)
    }
    /// Opens the diagram that a picture in a report carries: a double-click on the picture, or Edit Diagram in its menu. The report
    /// keeps its picture, and Add to report adds the changed diagram as a new item (Windows 5.4.19).
    func editDiagram(_ value: Any?, in doc: Document) {
        guard let text = try? GraphicalReport.carried(value) else {
            showError("The diagram in " + doc.title + " cannot be edited, because the copy of it in the picture is damaged. "
                + "Open the diagram's own file if you saved one, or draw it again.")
            return
        }
        if graphicalModels == nil { graphicalModels = GraphicalModelsEditor(viewer: self) }
        graphicalModels?.show()
        graphicalModels?.offer(text, named: doc.title, from: nil)
    }
}

extension Document {
    /// The kind of the Graphical Model Designer tab. No other document has it.
    static let diagramKind = "diagram"
    /// The Graphical Model Designer tab is never data: no analysis, assistant or Learning question reads it, and it is not offered to them.
    var isDiagram: Bool { kind == Document.diagramKind }
}

/// The Graphical Model Designer editor: one document tab, as wide as the window, beside workbooks, reports and scripts. Iain's ruling of
/// 22 December 2026: the pane docked at the right in Windows 5.4.15 left a diagram too little room; Windows 5.4.16 has the
/// same tab. Closing the tab closes the editor, after a question when the diagram has unsaved changes. It is local: it never
/// registers a tutor, analysis, generic grid or file URL message handler.
///
/// As Windows 5.4.17 has it, a diagram is kept as a file of its own (Save Diagram, Open Diagram) or added to a report. A
/// workbook that holds diagrams saved by an earlier version still shows them, and they are never written.
@MainActor final class GraphicalModelsEditor: NSObject, WKNavigationDelegate, WKScriptMessageHandlerWithReply {
    static let caption = "Graphical Model Designer"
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
    /// The diagram on screen has a variable, so there is something to print.
    private(set) var drawn = false
    /// The workbook that was last in front. The editor's own tab in front is no other workbook: the page keeps reading this one.
    private weak var lastWorkbook: Document?
    /// The names that each open workbook has had while the designer was open, by document: a workbook saved under another name
    /// is still the one that a diagram's links name.
    private var knownNames: [String: Set<String>] = [:]
    /// The open workbook in which the links to a workbook's name were last found, by that name.
    private var followed: [String: String] = [:]
    /// The diagram files of this session, by the token that the page holds for each: the page never learns where a file is.
    private var files: [String: URL] = [:]
    /// The token of the file that the diagram on screen is kept in, as the page last gave it.
    private var fileToken = ""
    /// The diagram on screen has a file of its own: Save writes to it without asking for a name.
    var hasFile: Bool { files[fileToken] != nil }
    /// A diagram file opened from the File menu, or the diagram of a picture in a report (`url` is nil and `name` the report's), and
    /// the Graphical Model Designer command, while the page was still loading.
    private var offered: (text: String, name: String, url: URL?)?
    private var selectionDue = false
    /// A file that is no diagram, with the reason as the user reads it.
    struct NotDiagram: Error { let reason: String }

    private var reloading = false
    private var requestInFlight = false
    private var reporting = false
    private var queued = false
    private static let limit = 2 << 20
    private var limit: Int { Self.limit }
    private static let channel = "graphicalModels"
    private enum Failure: LocalizedError {
        case stale, invalid, file, large, stranger
        var errorDescription: String? {
            switch self {
            case .stale: return "The workbook changed or is unavailable. Finish any cell edit, refresh and read the headings again."
            case .invalid: return "This request cannot be completed. Check the worksheet and heading range."
            case .file: return "Choose a UTF-8 diagram file of at most 2 MB."
            // Windows' sentences for a file that cannot be a diagram file (`GraphicalModelsView.ReadModelFile`), with the Mac's limit.
            case .large: return "This diagram file is larger than 2 MB."
            case .stranger: return "This is not a diagram file."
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
    /// F1 in the tab. The app takes the key before the page sees it, so it is handed on, and the page's own rule answers: its short
    /// guide, as How to opens, or nothing while one of its dialogs is open. Where the page cannot answer, and when the keyboard is in
    /// the Help pane or another window, its Help page opens instead.
    func showGuide() {
        guard ready, inFront, let viewer, viewer.window.attachedSheet == nil, !viewer.helpPane.isFocused else { showHelp(); return }
        viewer.window.makeFirstResponder(web)
        web.evaluateJavaScript("window.dispatchEvent(new KeyboardEvent('keydown', {key: 'F1', cancelable: true}))")
    }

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
    private func token(_ url: URL) -> String {
        let full = url.standardizedFileURL
        if let known = files.first(where: { $0.value == full }) { return known.key }
        let token = UUID().uuidString
        files[token] = full
        return token
    }
    /// The text of a diagram file, when the file is one: a StatsDirect causal diagram (GraphicalModelsView.ReadDiagramFile).
    static func diagramText(_ url: URL) throws -> String {
        let handle = try FileHandle(forReadingFrom: url)
        defer { try? handle.close() }
        let data = try handle.read(upToCount: limit + 1) ?? Data()
        guard data.count <= limit else { throw NotDiagram(reason: Failure.large.localizedDescription) }
        // What is not text, or is JSON of another shape than an object, is no diagram file: Windows says the same of both.
        let stranger = NotDiagram(reason: Failure.stranger.localizedDescription)
        guard let text = String(data: data, encoding: .utf8) else { throw stranger }
        // A file that is not JSON at all is refused as any unreadable file is.
        let parsed = try JSONSerialization.jsonObject(with: data, options: .fragmentsAllowed)
        guard let model = parsed as? [String: Any] else { throw stranger }
        guard model["format"] as? String == "StatsDirect-DAG" else {
            throw NotDiagram(reason: "It is not a StatsDirect causal diagram.")
        }
        return text
    }
    /// A diagram file opened from the main window, or the diagram of a picture in a report (`url` is nil, `name` is the report's):
    /// the page takes it as it takes one from Open diagram. A page that is still loading takes it when it is ready.
    func offer(_ text: String, named name: String, from url: URL?) {
        offered = (text, name, url)
        guard ready, let arguments = takeOffered() else { return }
        web.callAsyncJavaScript("return await window.statsDirectDAG.offer(text, name, file, report)", arguments: arguments, in: nil, in: .page) { _ in }
    }
    private func takeOffered() -> [String: Any]? {
        guard let given = offered else { return nil }
        offered = nil
        return ["text": given.text, "name": given.name, "file": given.url.map { token($0) } ?? "", "report": given.url == nil]
    }
    /// The Graphical Model Designer command was chosen: the headings of the columns that are selected in the worksheet are listed, with
    /// no further request. A page that is still loading lists them when it is ready.
    func takeSelection() {
        guard ready else { selectionDue = true; return }
        let current = viewer?.documents.first { $0 === lastWorkbook }
        web.callAsyncJavaScript("await window.statsDirectDAG.selected(id)", arguments: ["id": current?.id ?? ""], in: nil, in: .page) { _ in }
    }
    /// The name that the save panel suggests: the diagram's title, as far as a file can be named by it.
    static func suggestedName(_ title: String) -> String {
        let unsafe = CharacterSet(charactersIn: "/:").union(.controlCharacters).union(.newlines)
        let kept = title.unicodeScalars.filter { !unsafe.contains($0) }
        func trimmed(_ text: String) -> String {
            var name = text.trimmingCharacters(in: .whitespaces)
            while name.hasSuffix(".") { name.removeLast() }
            return name
        }
        var name = trimmed(String(String.UnicodeScalarView(kept)))
        if name.count > 80 { name = trimmed(String(name.prefix(80))) }
        return name.isEmpty || name == "Untitled" || name == "Untitled diagram" ? "Causal diagram" : name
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
        // It is no analysis, so its Help page goes with it (GraphicalReport.HelpContext on Windows).
        let entry = ReportEntry(id: UUID().uuidString, title: GraphicalReport.title, operation: "", body: body, record: nil,
                                helpPath: viewer.helpPath(forTopic: Self.helpTopic))
        return try viewer.addResult(entry).title
    }

    private func books(_ viewer: Viewer) -> [[String: Any]] {
        noteWorkbook(viewer); noteNames(viewer)
        let current = viewer.documents.first { $0 === lastWorkbook }
        return viewer.documents.filter { $0.kind == "grid" }.map { doc in
            ["id": doc.id, "name": Self.fileName(doc),
             "revision": doc.contentVersion, "active": doc === current,
             "hasModels":doc.hasGraphicalModels,
             "available": Self.available(doc)]
        }
    }
    private static func fileName(_ doc: Document) -> String { (doc.workbookName as NSString).lastPathComponent }
    private static func available(_ doc: Document) -> Bool {
        doc.gridPageReady && !doc.gridUnavailable && doc.pendingWorkbook == nil && !doc.web.isLoading
    }
    /// Names are compared without regard to capitals, as the file system and Excel compare them.
    private static func folded(_ name: String) -> String { name.precomposedStringWithCanonicalMapping.uppercased() }
    private func noteNames(_ viewer: Viewer) {
        let open = viewer.documents.filter { $0.kind == "grid" }
        knownNames = knownNames.filter { entry in open.contains { $0.id == entry.key } }
        followed = followed.filter { entry in open.contains { $0.id == entry.value } }
        for doc in open { knownNames[doc.id, default: []].insert(Self.folded(Self.fileName(doc))) }
    }

    /// Windows 5.4.19: where the columns of the diagram's links are now. The app looks, and the user confirms nothing. The page
    /// sends its links and is told, for each in the same order, a state and a place, never what a cell holds instead:
    /// - `same`: a workbook of that name is open, whichever is in front, and the column is in it at the place given, with `twin`
    ///   when another column of the row has its heading;
    /// - `changed`: the workbook is open, and the column cannot be told;
    /// - `closed`: no workbook of that name is open; `here`: neither, but the workbook in front has the column at the place given;
    /// - `unknown`: the workbook could not be read just now.
    private func linkPlaces(_ request: [String: Any], viewer: Viewer) async throws -> [[String: Any]] {
        guard let links = request["links"] as? [[String: Any]], links.count <= 80, links.allSatisfy({ link in
            ["workbook", "sheet", "column", "heading"].allSatisfy { ((link[$0] as? String)?.count ?? 2000) <= 1024 }
                && (0...1_048_576).contains(link["row"] as? Int ?? -1)
        }) else { throw Failure.invalid }
        noteWorkbook(viewer); noteNames(viewer)
        let open = viewer.documents.filter { $0.kind == "grid" }
        let front = open.first { $0 === lastWorkbook }
        // The names as they are now: a workbook that gets another one while its columns are looked for is not followed by it here. The
        // look that comes after every new name does that, unless another open workbook still has the name in the links.
        let names = Dictionary(open.map { ($0.id, Self.fileName($0)) }, uniquingKeysWith: { first, _ in first })
        func called(_ doc: Document) -> String { names[doc.id] ?? Self.fileName(doc) }
        func spot(_ place: [String: Any]) -> [String] { ["sheet", "column"].map { place[$0] as? String ?? "" } }
        var answers = [[String: Any]](repeating: ["state": "closed"], count: links.count)
        // All the links to one workbook are asked of it together, so that no two of them get the same column.
        let named = Dictionary(grouping: links.indices) { Self.folded(links[$0]["workbook"] as? String ?? "") }
        var closed: [Int] = [], taken: Set<[String]> = []
        for (name, members) in named.sorted(by: { $0.value[0] < $1.value[0] }) {
            let now = open.filter { Self.folded(called($0)) == name }
            let candidates = now.isEmpty ? open.filter { knownNames[$0.id]?.contains(name) == true } : now
            guard !candidates.isEmpty else { closed += members; continue }
            // Two open workbooks of one name: the one in front first, and each link takes the first in which its column is found.
            // Where the name has changed since, the workbook in which the links were last found comes first.
            let first = now.isEmpty ? open.first { $0.id == followed[name] } : front
            var left = members, allRead = true
            for doc in candidates.filter({ $0 === first }) + candidates.filter({ $0 !== first }) where !left.isEmpty {
                guard let places = await placesOf(left.map { links[$0] }, in: doc) else { allRead = false; continue }
                for (index, place) in zip(left, places) {
                    guard let place else { continue }
                    answers[index] = ["state": "same", "workbook": called(doc)].merging(place) { old, _ in old }
                    if doc === front { taken.insert(spot(place)) }
                }
                if places.contains(where: { $0 != nil }) { followed[Self.folded(called(doc))] = doc.id }
                left = zip(left, places).filter { $0.1 == nil }.map { $0.0 }
            }
            for index in left { answers[index] = ["state": allRead ? "changed" : "unknown"] }
        }
        if let front, !closed.isEmpty, let places = await placesOf(closed.map { links[$0] }, in: front) {
            for (at, index) in closed.enumerated() {
                guard let place = places[at], !taken.contains(spot(place)) else { continue }
                answers[index] = ["state": "here", "workbook": called(front)].merging(place) { old, _ in old }
            }
        }
        return answers
    }
    /// The places of these links in one open workbook, nil for a column that cannot be told; nil when the workbook cannot be read now.
    private func placesOf(_ links: [[String: Any]], in doc: Document) async -> [[String: Any]?]? {
        guard Self.available(doc), !doc.gridValuePending else { return nil }
        let wanted = links.map { link in link.filter { $0.key != "workbook" } }
        let found = try? await doc.web.callAsyncJavaScript("return window.statsDirectGrid.graphicalPlaces(links)",
                                                           arguments: ["links": wanted], in: nil, contentWorld: .page)
        guard let places = found as? [Any], places.count == links.count else { return nil }
        return places.map { $0 as? [String: Any] }
    }
    private func gridRequest(_ request: [String:Any], action: String, viewer: Viewer) async throws -> Any {
        guard let id = request["id"] as? String,
              let doc = viewer.documents.first(where: { $0.id == id && $0.kind == "grid" }) else { throw Failure.stale }
        let version = doc.contentVersion, name = doc.workbookName
        func valid() -> Bool {
            viewer.documents.contains { $0 === doc } && !doc.gridUnavailable && doc.gridPageReady && !doc.web.isLoading
                && !doc.gridValuePending && doc.pendingWorkbook == nil && doc.contentVersion == version && doc.workbookName == name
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
            } else if action == "selected" {
                // The headings of the columns that are selected in this workbook's worksheet, or nothing to list.
                let found = try await doc.web.callAsyncJavaScript("return window.statsDirectGrid.graphicalSelected()",
                    arguments: [:], in: nil, contentWorld: .page)
                guard valid() else { throw Failure.stale }
                if let found, !(found is NSNull) { return found }
                return NSNull()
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
        let data = try handle.read(upToCount:limit + 1) ?? Data()
        guard data.count <= limit else { throw Failure.large }
        guard let result = String(data:data, encoding:.utf8) else { throw Failure.stranger }
        return result
    }
    /// The answer to a file panel of the diagram's. StatsDirect shows the panel; a check answers in its place, and sees how the
    /// panel was set up.
    var panelAnswer: ((NSSavePanel) -> URL?)?
    private func choose(_ panel: NSSavePanel, _ window: NSWindow) async -> URL? {
        if let panelAnswer { return panelAnswer(panel) }
        guard await panel.beginSheetModal(for: window) == .OK else { return nil }
        return panel.url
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
            guard let url = await choose(panel, window) else { return NSNull() }
            let opened: [String: Any] = ["text": try read(url), "name": url.lastPathComponent, "file": token(url)]
            viewer?.noteRecentDocument(url)
            return opened
        }
        guard let text = request["text"] as? String, let title = request["title"] as? String else { throw Failure.invalid }
        let svg = action == "svg"
        // Save goes to the diagram's own file once it has one. Save As, and a diagram with no file yet, ask for a name.
        let held = svg ? nil : request["file"] as? String
        let own = held.flatMap { files[$0] }
        if let own, request["another"] as? Bool != true {
            try write(text, to: own, chosen: ChosenName(own))
            return ["name": own.lastPathComponent, "file": token(own)]
        }
        let panel = NSSavePanel()
        panel.allowedContentTypes = svg ? [.svg] : [.json]
        panel.nameFieldStringValue = own?.lastPathComponent ?? Self.suggestedName(title) + (svg ? ".svg" : ".json")
        if let own { panel.directoryURL = own.deletingLastPathComponent() }
        panel.title = svg ? "Export Diagram" : "Save Diagram"
        guard let url = await choose(panel, window) else { return false }
        try write(text, to:url, chosen:ChosenName(url))
        if svg { return true }
        viewer?.noteRecentDocument(url)
        return ["name": url.lastPathComponent, "file": token(url)]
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
            var state: [String: Any] = ["recovery": recovery ?? "", "dirty": changed, "selected": selectionDue]
            if let url = files[fileToken] { state["file"] = fileToken; state["fileName"] = url.lastPathComponent }
            if let given = takeOffered() { state["offered"] = given }
            selectionDue = false
            reply(state, nil)
        case "state":
            if let text = body["text"] as? String, text.utf8.count <= limit { recovery = text }
            fileToken = body["file"] as? String ?? ""
            changed = body["dirty"] as? Bool == true
            drawn = body["drawn"] as? Bool == true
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
        case "help":
            showHelp()
            reply(true,nil)
        case "report":
            Task { @MainActor in
                do { reply(try await self.addToReport(body["item"], viewer: viewer), nil) }
                catch { reply(nil, error.localizedDescription) }
            }
        case "check":
            Task { @MainActor in
                do { reply(try await self.linkPlaces(body, viewer: viewer), nil) }
                catch { reply(nil, error.localizedDescription) }
            }
        case "sheets","headings","bookModels","selected","open","save","svg":
            Task { @MainActor in
                do {
                    if ["sheets","headings","bookModels","selected"].contains(action) {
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
