import AppKit
import WebKit

extension Document {
    /// The kind of a Propensity Scores and Regression tab. No other document has it.
    static let propensityKind = "propensity"
    var isPropensity: Bool { kind == Document.propensityKind }
    /// The tabs that work on this computer alone and are not documents: a diagram and a propensity analysis. No analysis,
    /// assistant or Learning question reads them, and they are not offered to them.
    var isLocalTool: Bool { isDiagram || isPropensity }
}

extension Viewer {
    func propensityGuide(_ doc: Document) -> PropensityGuide? { propensityGuides.first { $0.document === doc } }
    /// The analysis whose tab is the document in front.
    var activePropensity: PropensityGuide? { active.flatMap(propensityGuide) }

    /// Analysis ▸ Regression and Correlation ▸ Propensity Scores and Regression (Windows 5.4.18, frmMain.ShowPropensity): a
    /// guided analysis of the worksheet in front, in a tab of its own. It opens no workbook, changes no sheet and takes no
    /// variable from the selection: the guide starts empty.
    @objc func showPropensityScores() {
        guard activePropensity == nil, window.attachedSheet == nil, NSApp.modalWindow == nil else { return }
        guard let grid = active, grid.kind == "grid" else { showError(PropensityGuide.noWorksheet); return }
        openPropensity(grid)
    }
    /// The guide of the worksheet in view of this workbook: the one that is open for it, or a new one.
    func openPropensity(_ grid: Document) {
        Task { @MainActor [weak self] in
            do { _ = try await self?.bringPropensity(for: grid) } catch { self?.showError(error.localizedDescription) }
        }
    }
    /// False, with nothing opened, when another document came in front while the worksheet answered. Throws why it cannot open,
    /// in words for the user.
    func bringPropensity(for grid: Document) async throws -> Bool {
        guard !grid.gridUnavailable else { throw PropensityGuide.Refused(Self.stoppedWorksheetMessage) }
        guard grid.gridPageReady, grid.pendingWorkbook == nil else { throw PropensityGuide.Refused(PropensityGuide.loading) }
        let answer: [String: Any]
        do { answer = try await PropensityGuide.ask(grid, "propensitySource") }
        catch let refusal as PropensityGuide.Refused { throw refusal }
        catch { throw PropensityGuide.Refused(PropensityGuide.unreadable) }
        guard let sheet = answer["sheet"] as? String, active === grid, window.attachedSheet == nil else { return false }
        if let open = propensityGuides.first(where: { $0.workbook === grid && $0.sheet == sheet }) {
            tabs.selectTabViewItem(open.document.item)
        } else { PropensityGuide(viewer: self, workbook: grid, sheet: sheet).show() }
        return true
    }
    /// The Help page of the method that made a result, for a result that does not carry its own.
    func methodHelp(ofOperation operation: String) -> String? {
        operation == PropensityGuide.operation ? PropensityGuide.helpPath : analysisCatalog[operation]?["help"] as? String
    }
}

/// The page of a guide. It has no context menu, as on Windows, and asks its tab when the user tries to save it.
final class PropensityWebView: WKWebView {
    var saveRequested: (() -> Void)?
    override func willOpenMenu(_ menu: NSMenu, with event: NSEvent) { menu.removeAllItems() }
    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        let keys = event.modifierFlags.intersection([.command, .shift, .option, .control]).subtracting(.shift)
        if keys == .command, event.charactersIgnoringModifiers?.lowercased() == "s" { saveRequested?(); return true }
        return super.performKeyEquivalent(with: event)
    }
}

/// Propensity Scores and Regression (Windows 5.4.18, frmPropensity): one tab for each worksheet, as wide as the window. The page is
/// Windows' own (Content/Propensity, byte for byte): it fits the score, matches or weights, and draws the balance in the page,
/// from one snapshot of the worksheet. It starts with nothing chosen, never writes to the worksheet, and neither R nor an
/// assistant has any part in it. A result goes to the report with a record of the design and of the worksheet rows it used, and
/// never a data value. The guide is not a document: there is nothing to save, and it closes with its workbook.
@MainActor final class PropensityGuide: NSObject, WKNavigationDelegate, WKScriptMessageHandler {
    static let caption = "Propensity Scores and Regression"
    /// The menu command's name, which AI Assist and Analyse know it by, and the operation of its results.
    static let command = "propensity-scores", operation = "PropensityMatchedAnalysis"
    /// regression_and_correlation/propensity_scores.htm, by its Help context number and as results keep it.
    static let helpTopic = "1408", helpPath = "Help/regression_and_correlation/propensity_scores.htm"

    static let noWorksheet = "Please open or select a data workbook first."
    static let loading = "The worksheet is still loading. Choose this command again when it is ready."
    static let unreadable = "Cannot read the original worksheet. Check that it is still open."
    private static let changed = "The worksheet has changed. Reload the data and review your design again."
    private static let opening = "Opening analysis…", adding = "Adding the result to the report…"
    private static let stopped = "The analysis could not run. Close this tab and choose Analysis, Regression and Correlation, Propensity Scores and Regression again."
    private static let scriptOpened = "R script opened in a separate tab."
    private static let prompts = [
        "exposure": "Select treatment or exposure (1 column)", "outcome": "Select outcome (1 column)",
        "baseline": "Select baseline variables (1 or more columns)", "id": "Select record ID (1 column)"
    ]
    private static let channel = "propensity"

    /// A refusal, in the words that the user reads in the page.
    struct Refused: LocalizedError {
        let message: String
        init(_ message: String) { self.message = message }
        var errorDescription: String? { message }
    }
    /// The worksheet as the page holds it. The stamp answers at once while nothing in the workbook has changed.
    /// The worksheet as it was read, and as the page has it: without the rounding of the worksheet's arithmetic.
    private struct Snapshot { var stamp: String; let text: String; let page: String; let book: String }

    private weak var viewer: Viewer?
    let document: Document
    /// The workbook, for as long as it is open, and the name of the worksheet: worksheets keep their names while a workbook is open.
    private(set) weak var workbook: Document?
    let sheet: String
    private let web: PropensityWebView
    private let cover = NSBox(), coverText = NSTextField(wrappingLabelWithString: PropensityGuide.opening)
    private var snapshot: Snapshot?
    private var navigated = false, loaded = false, failed = false, closed = false, stale = false, checkQueued = false
    /// A result is on its way to the report; columns are being chosen on the worksheet.
    private(set) var writing = false, picking = false
    private var returning = false
    /// What the page asks for, and the checks of its worksheet, happen one at a time and in order.
    private var turn: Task<Void, Never>?

    init(viewer: Viewer, workbook: Document, sheet: String) {
        self.viewer = viewer; self.workbook = workbook; self.sheet = sheet
        let name = Self.book(workbook) + " / " + sheet
        document = Document(kind: Document.propensityKind,
                            title: viewer.propensityGuides.isEmpty ? Self.caption : Self.caption + " · " + name, access: viewer.root)
        document.tip = Self.caption + " · " + name
        let config = WKWebViewConfiguration()
        config.websiteDataStore = .nonPersistent()
        config.preferences.javaScriptCanOpenWindowsAutomatically = false
        // As for every document page: no http(s) or ws(s) load, whatever the page holds.
        if let block = Document.networkBlock { config.userContentController.add(block) }
        config.userContentController.addUserScript(WKUserScript(source: Self.bridge, injectionTime: .atDocumentStart, forMainFrameOnly: true))
        web = PropensityWebView(frame: viewer.tabs.bounds, configuration: config)
        super.init()
        web.navigationDelegate = self
        web.configuration.userContentController.add(self, name: Self.channel)
        web.saveRequested = { [weak self] in self?.saveRequested() }
        let view = NSView(frame: viewer.tabs.bounds)
        web.autoresizingMask = [.width, .height]
        view.addSubview(web)
        cover.boxType = .custom; cover.borderWidth = 0; cover.fillColor = .windowBackgroundColor
        cover.frame = view.bounds; cover.autoresizingMask = [.width, .height]
        coverText.alignment = .center; coverText.isSelectable = false
        coverText.translatesAutoresizingMaskIntoConstraints = false
        cover.contentView?.addSubview(coverText)
        view.addSubview(cover)
        if let room = cover.contentView {
            NSLayoutConstraint.activate([
                coverText.centerXAnchor.constraint(equalTo: room.centerXAnchor),
                coverText.centerYAnchor.constraint(equalTo: room.centerYAnchor),
                coverText.widthAnchor.constraint(lessThanOrEqualTo: room.widthAnchor, multiplier: 0.8)
            ])
        }
        document.web = web
        document.item.view = view
    }
    /// The workbook's name as the user knows it: its file, or the name it was given when it has none.
    static func book(_ workbook: Document) -> String { (workbook.workbookName as NSString).lastPathComponent }

    func show() {
        guard let viewer else { return }
        viewer.propensityGuides.append(self)
        viewer.documents.append(document)
        viewer.tabs.addTabViewItem(document.item)
        viewer.tabs.selectTabViewItem(document.item)
        viewer.updateWindowMenu()
        do { web.loadHTMLString(try Self.page(in: viewer.root.appendingPathComponent("Propensity", isDirectory: true)), baseURL: nil) }
        catch { fail() }
    }

    // MARK: The page

    /// The page as Windows builds it: only the program's own style sheet and scripts are allowed in it, by a word made for this
    /// tab. The worksheet's text is sent to it as a message, and is never written into it.
    static func page(in folder: URL) throws -> String {
        func asset(_ name: String) throws -> String { try String(contentsOf: folder.appendingPathComponent(name), encoding: .utf8) }
        let nonce = Data((0..<24).map { _ in UInt8.random(in: .min ... .max) }).base64EncodedString()
        let policy = "default-src 'none'; base-uri 'none'; form-action 'none'; style-src 'nonce-\(nonce)'; script-src 'nonce-\(nonce)'; img-src data:"
        var html = try asset("index.html")
        func put(_ contents: String, for placeholder: String) throws {
            guard html.contains(placeholder) else { throw CocoaError(.fileReadCorruptFile) }
            html = html.replacingOccurrences(of: placeholder, with: contents)
        }
        try put("<meta http-equiv=\"Content-Security-Policy\" content=\"\(policy)\">", for: "<!--CSP-->")
        try put("<style nonce=\"\(nonce)\">" + asset("style.css") + "</style>", for: "<link rel=\"stylesheet\" href=\"style.css\">")
        for file in ["engine.js", "app.js"] {
            try put("<script nonce=\"\(nonce)\">" + asset(file) + "</script>", for: "<script src=\"\(file)\"></script>")
        }
        return html
    }
    /// The page speaks to its host as it does in Windows' browser control. The settings of a design cross as their own text, so
    /// that the record holds exactly the numbers that the page used.
    private static let bridge = """
    (() => {
      // What is typed stays as typed (as Grid/build.mjs says for the worksheet); a misspelt word in a note is marked, not changed.
      document.documentElement.setAttribute('spellcheck', 'false');
      addEventListener('focusin', event => {
        if (event.target.matches?.('textarea')) { event.target.setAttribute('spellcheck', 'true'); event.target.setAttribute('autocorrect', 'off'); }
      }, true);
      const listeners = [], host = window.webkit.messageHandlers.\(channel);
      const webview = Object.freeze({
        postMessage: message => host.postMessage(message.spec === undefined ? message : {...message, spec: JSON.stringify(message.spec)}),
        addEventListener: (type, listener) => { if (type === 'message') listeners.push(listener); }
      });
      Object.defineProperty(window, 'chrome', {value: Object.freeze({webview})});
      Object.defineProperty(window, 'statsDirectPropensity', {value: text => { const data = JSON.parse(text); for (const listener of listeners) listener({data}); }});
    })();
    """
    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction, decisionHandler: @escaping (WKNavigationActionPolicy) -> Void) {
        // The page is loaded once. Nothing takes its place: no link, no dropped file, no Reload.
        let first = !navigated && action.targetFrame?.isMainFrame == true && action.request.url?.absoluteString == "about:blank"
        if first { navigated = true }
        decisionHandler(first ? .allow : .cancel)
    }
    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        guard !closed, !failed else { return }
        loaded = true
        uncover()
    }
    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) { fail() }
    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) { fail() }
    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) { fail() }
    private func fail() {
        guard !closed else { return }
        failed = true
        showCover(Self.stopped)
    }
    private func showCover(_ text: String) { coverText.stringValue = text; cover.isHidden = false }
    private func uncover() {
        guard !failed else { return }
        cover.isHidden = true
        focusPage()
    }
    /// The keyboard goes to the page of the tab in front, and never away from Help, the calculator or an assistant.
    private func focusPage() {
        guard let viewer, loaded, cover.isHidden, viewer.active === document, viewer.window.attachedSheet == nil,
              !viewer.helpPane.isFocused, !viewer.calculatorPane.isFocused, !viewer.scriptAI.isFocused else { return }
        viewer.window.makeFirstResponder(web)
    }
    private func post(_ message: [String: Any]) {
        guard let data = try? JSONSerialization.checkedData(withJSONObject: message) else { return }
        post(text: String(decoding: data, as: UTF8.self))
    }
    private func post(text: String) {
        guard !closed, !failed else { return }
        web.callAsyncJavaScript("window.statsDirectPropensity(text)", arguments: ["text": text], in: nil, in: .page, completionHandler: nil)
    }
    private func markStale(_ message: String) {
        stale = true
        post(["type": "stale", "message": message])
    }

    // MARK: The tab

    /// The tab came to the front. The user ends a choice of columns by coming back without one.
    func broughtToFront() {
        guard !returning, let viewer else { return }
        if picking { viewer.dismissWorksheetRangePicker(for: document) }
        else { sourceMayHaveChanged() }
        focusPage()
    }
    // The print layout omits the stale notice. Do not print an old design while
    // its workbook is being checked, or after it has changed or disappeared.
    private var checkingSource = false
    var canPrint: Bool {
        loaded && !failed && !closed && !writing && !picking && !stale && !checkQueued && !checkingSource
            && snapshot != nil && source != nil
    }
    func showHelp() { viewer?.helpPane.showTopic(Self.helpTopic) }
    /// The guide is not a document: what the user means to keep is kept in a report.
    func saveRequested() {
        guard !writing, !stale else { return }
        post(["type": "error", "message": "Use Design report or Run, then save the report to keep the analysis."])
    }
    /// The tab's close button, Close in the File menu or in the page. A result on its way to the report arrives first.
    func requestClose() {
        guard !writing || failed else { NSSound.beep(); return }
        close()
    }
    /// The workbook has closed: an analysis does not outlive its data. A result on its way to the report is finished first.
    func workbookClosed() { if !writing { close() } }
    /// The worksheet's page stopped, with the workbook still in its tab.
    func workbookStopped() {
        picking = false
        if !stale { markStale(Self.unreadable) }
    }
    private func close() {
        guard !closed else { return }
        closed = true
        turn?.cancel()
        web.configuration.userContentController.removeScriptMessageHandler(forName: Self.channel)
        guard let viewer else { return }
        viewer.dismissWorksheetRangePicker(for: document)
        viewer.propensityGuides.removeAll { $0 === self }
        if viewer.documents.contains(where: { $0 === document }) { viewer.remove(document) }
    }

    // MARK: The worksheet

    /// The workbook while its worksheet can be read.
    private var source: Document? {
        guard let viewer, let workbook, viewer.documents.contains(where: { $0 === workbook }), !workbook.gridUnavailable,
              workbook.gridPageReady, workbook.pendingWorkbook == nil else { return nil }
        return workbook
    }
    /// Asks a workbook's page, which finishes a cell edit first. What it refuses is thrown in the words it gives.
    static func ask(_ grid: Document, _ name: String, _ request: [String: Any] = [:]) async throws -> [String: Any] {
        let answer = try await grid.web.callAsyncJavaScript("return window.statsDirectGrid[name](request)",
                                                            arguments: ["name": name, "request": request], in: nil, contentWorld: .page)
        guard let answer = answer as? [String: Any] else { throw CocoaError(.fileReadCorruptFile) }
        if let refused = answer["refused"] as? String { throw Refused(refused) }
        return answer
    }
    private func read(known: String? = nil) async throws -> (stamp: String, text: String?, book: String) {
        guard let grid = source else { throw CocoaError(.fileNoSuchFile) }
        let book = Self.book(grid)
        var request: [String: Any] = ["sheet": sheet, "book": book]
        if let known { request["known"] = known }
        let answer = try await Self.ask(grid, "propensitySheet", request)
        guard let stamp = answer["stamp"] as? String else { throw CocoaError(.fileReadCorruptFile) }
        return (stamp, answer["text"] as? String, book)
    }
    /// Keeps the tab attached to its own worksheet, as it was when the page read it.
    private func checkSource() async throws {
        if !stale, var held = snapshot {
            do {
                let now = try await read(known: held.stamp)
                if now.text == nil || now.text == held.text {
                    held.stamp = now.stamp
                    snapshot = held
                    return
                }
            } catch let refusal as Refused { stale = true; throw refusal }
            catch { /* The worksheet can no longer be read. */ }
        }
        stale = true
        throw Refused(Self.changed)
    }
    /// The workbook was edited, or the tab has come to the front: a worksheet that has changed since is reloaded before going on.
    func sourceMayHaveChanged() {
        guard !closed, !stale, !checkQueued, !writing, !picking, snapshot != nil else { return }
        checkQueued = true
        later { [weak self] in
            guard let self else { return }
            self.checkQueued = false
            guard !self.stale, !self.writing, !self.picking, self.viewer?.active === self.document else { return }
            self.checkingSource = true
            defer { self.checkingSource = false }
            do { try await self.checkSource() } catch { self.markStale(error.localizedDescription) }
        }
    }
    private func later(_ work: @escaping @MainActor () async -> Void) {
        let before = turn
        turn = Task { @MainActor [weak self] in
            await before?.value
            guard let self, !self.closed else { return }
            await work()
        }
    }

    // MARK: What the page asks for

    func userContentController(_ controller: WKUserContentController, didReceive message: WKScriptMessage) {
        guard message.name == Self.channel, message.webView === web, message.frameInfo.isMainFrame, !closed, !failed, !writing, !picking,
              let request = message.body as? [String: Any], let type = request["type"] as? String else { return }
        switch type {
        case "load": later { [weak self] in await self?.load() }
        case "help": if viewer?.active === document { showHelp() }
        case "pick":
            picking = true
            let role = request["role"] as? String ?? ""
            later { [weak self] in await self?.pick(role) }
        case "selection": later { [weak self] in await self?.useSelection() }
        case "editScript":
            guard let spec = request["spec"] as? String, spec.hasPrefix("{"), spec.utf16.count <= 1 << 20 else {
                post(["type": "error", "message": "Review the analysis settings before opening the R script."]); return
            }
            writing = true
            showCover("Preparing the R script…")
            later { [weak self] in await self?.finish(spec, reportHTML: nil) }
        case "report":
            let html = request["html"] as? String ?? "", spec = request["spec"] as? String ?? ""
            guard html.utf16.count + spec.utf16.count <= 4 << 20 else {
                post(["type": "error", "message": "This analysis is too large for the report."]); return
            }
            guard !html.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty, !html.contains("\0"), html.utf16.count <= 2 << 20,
                  spec.hasPrefix("{"), spec.utf16.count <= 1 << 20 else {
                post(["type": "error", "message": "Review the analysis settings and try running again."]); return
            }
            writing = true
            showCover(Self.adding)
            later { [weak self] in await self?.finish(spec, reportHTML: html) }
        case "close": DispatchQueue.main.async { [weak self] in self?.requestClose() }
        default: break
        }
    }
    private func load() async {
        do {
            let read = try await read()
            guard let text = read.text, let viewer else { throw CocoaError(.fileReadCorruptFile) }
            let answer: [String: Any] = try await withCheckedThrowingContinuation { continuation in
                viewer.analysisRequest(["propensitySheet": text], entry: "statsdirect_r_script") { continuation.resume(with: $0) }
            }
            guard let grid = source else { throw CocoaError(.fileReadCorruptFile) }
            let page = answer["text"] as? String ?? text   // as it was read when no value has rounding to take out
            snapshot = Snapshot(stamp: read.stamp, text: text, page: page, book: read.book)
            stale = false
            document.tip = Self.caption + " · " + read.book + " / " + sheet
            viewer.updateWindowMenu()
            // Only the distributed Example, unedited, is the worked example that the page knows.
            let example = grid.isDistributedExample && sheet == "Regression"
            post(text: "{\"example\":\(example)," + page.dropFirst())
        } catch { markStale((error as? Refused)?.message ?? Self.unreadable) }
    }
    /// The columns that are selected in the worksheet already, on the user's word.
    private func useSelection() async {
        do { try await checkSource() } catch { markStale(error.localizedDescription); return }
        do {
            guard let viewer, let grid = source, let book = snapshot?.book else { throw CocoaError(.fileNoSuchFile) }
            // An older range is not used again when the last selection was made in another workbook.
            if let last = viewer.documents.first(where: { $0.id == viewer.analysisSourceID }), last !== grid {
                throw Refused("The last selection was in another workbook. Select columns on \(sheet) in \(book), then return to this tab.")
            }
            let answer = try await Self.ask(grid, "propensitySelection", ["sheet": sheet, "book": book])
            post(["type": "selection", "letters": answer["letters"] as? [String] ?? []])
        } catch { post(["type": "error", "message": (error as? Refused)?.message ?? "Could not read the worksheet or settings. Check them and try again."]) }
    }
    /// The worksheet's selection bar, for the columns of one role. What was selected before is always confirmed for this role.
    private func pick(_ role: String) async {
        do {
            guard let label = Self.prompts[role] else { throw Refused("Choose the role for the column first.") }
            try await checkSource()
            guard let viewer, let grid = source, let book = snapshot?.book else { throw CocoaError(.fileNoSuchFile) }
            guard try await Self.ask(grid, "propensitySource")["sheet"] as? String == sheet else {
                throw Refused("Activate \(sheet) in \(book) before selecting columns.")
            }
            guard viewer.active === document, viewer.window.attachedSheet == nil, NSApp.modalWindow == nil, grid.worksheetRangePick == nil else {
                throw Refused("Finish the current task and return to this analysis before selecting columns.")
            }
            let token = UUID().uuidString
            let request: [String: Any] = ["token": token, "steps": [["key": role, "label": label, "max": 1]],
                                          "columns": ["sheet": sheet, "book": book, "multiple": role == "baseline"]]
            grid.worksheetRangePick = (document.id, "", token, false)
            do {
                _ = try await grid.web.callAsyncJavaScript("return window.statsDirectGrid.startWorksheetRangePick(request)",
                                                           arguments: ["request": request], in: nil, contentWorld: .page)
            } catch { grid.worksheetRangePick = nil; throw error }
            guard grid.worksheetRangePick?.token == token else { return }
            guard viewer.active === document else { viewer.dismissWorksheetRangePicker(for: document); return }
            viewer.tabs.selectTabViewItem(grid.item)
            viewer.window.makeFirstResponder(grid.web)
        } catch {
            picking = false
            if stale { markStale(error.localizedDescription) }
            else { post(["type": "error", "message": (error as? Refused)?.message ?? "Could not select columns. Check the worksheet and try again."]) }
        }
    }
    /// The selection bar has closed, with the columns that were chosen or with none. The guide comes back to the front, unless the
    /// user went elsewhere.
    func picked(_ letters: [String]?, from grid: Document? = nil) {
        guard picking, !closed else { return }
        if let viewer, let grid, viewer.active === grid {
            returning = true
            viewer.tabs.selectTabViewItem(document.item)
            returning = false
            focusPage()
        }
        later { [weak self] in
            guard let self else { return }
            self.picking = false
            do {
                try await self.checkSource()
                if let letters { self.post(["type": "selection", "letters": letters]) } else { self.post(["type": "cancelled"]) }
            } catch { self.markStale(error.localizedDescription) }
        }
    }
    /// Ask the same writer as Continue in R, binding its single input to this exact worksheet.
    /// The engine's validated record points only to treatment, baseline and outcome columns. It
    /// never requests the identifiers. A missing or changed source must not yield a partial script.
    private func script(_ record: String, viewer: Viewer, grid: Document) async throws -> String {
        let refused = Refused("Could not prepare the complete R script. Check the worksheet and review the design again.")
        guard let run = try JSONSerialization.jsonObject(with: Data(record.utf8)) as? [String: Any],
              run["operation"] as? String == Self.operation, let plan = run["parameters"] as? [String: Any],
              plan["includeEffect"] as? Bool == true else { throw refused }
        let requests = RunRecordR.requests(in: run)
        guard requests.count == 1, let frame = requests[0].frame, frame.mode == PropensityRecordReader.mode,
              frame.sheet == sheet, source === grid else { throw refused }
        let columns = try await PropensityRecordReader.read(frame, fromGrid: grid)
        let input: [String: Any] = ["index": 0, "name": frame.name, "columns": columns]
        let answer: [String: Any] = try await withCheckedThrowingContinuation { continuation in
            viewer.analysisRequest(["record": record, "frames": [input]], entry: "statsdirect_r_script") { continuation.resume(with: $0) }
        }
        try await checkSource()
        guard answer["hasRecipe"] as? Bool == true, answer["dataUnavailable"] as? Bool == false,
              let text = answer["text"] as? String, !text.isEmpty else { throw refused }
        return text
    }

    /// Only Run and Design report append a result. Edit R script opens a new, unexecuted script.
    private func finish(_ spec: String, reportHTML html: String?) async {
        var refusal: String?
        do {
            try await checkSource()
            guard let viewer, let grid = source, viewer.active === document else { throw Refused("Return to this analysis tab and try again.") }
            guard let sheetText = snapshot?.page else { throw Refused(Self.changed) }
            let design: [String: Any] = ["spec": spec, "path": grid.workbookSourceURL?.path ?? grid.workbookName, "sheet": sheetText]
            let answer: [String: Any] = try await withCheckedThrowingContinuation { continuation in
                viewer.analysisRequest(["propensity": design], entry: "statsdirect_r_script") { continuation.resume(with: $0) }
            }
            if let refused = answer["refused"] as? String { throw Refused(refused) }
            guard let record = answer["record"] as? String, RunRecordR.validated(record) != nil else { throw Refused("Could not record the analysis settings.") }
            if let html {
                let converted = try await ReportImporter.convert(html: html, resources: viewer.root)
                guard let body = converted["html"] as? String, !body.isEmpty, (converted["warnings"] as? [String] ?? []).isEmpty else {
                    throw Refused("Could not import the complete result.")
                }
                let recipe = await viewer.recipesAvailable(for: [record]).first ?? false
                try await checkSource()
                guard !closed else { return }
                _ = try viewer.addResult(ReportEntry(id: UUID().uuidString, title: Self.caption, operation: Self.operation, body: body,
                                                     record: record, recipe: recipe, helpPath: Self.helpPath))
            } else {
                let text = try await script(record, viewer: viewer, grid: grid)
                guard !closed, !failed, source === grid, viewer.active === document else {
                    throw Refused("Return to this analysis tab and try again.")
                }
                // makeRScript opens the editable script, unlike openReportInR which runs it.
                let tab = viewer.makeRScript(script: text, title: Self.caption, saved: true)
                tab.operationName = Self.operation
                tab.followOnDefinition = ["help": Self.helpPath]
                viewer.status.stringValue = Self.scriptOpened
            }
        } catch {
            refusal = error is Refused || error is ReportFull ? error.localizedDescription
                : html == nil ? "Could not prepare the R script. Check the worksheet and review the design again."
                : "Could not confirm that the result reached the report. Check the report before running again."
        }
        writing = false
        guard !closed else { return }
        guard source != nil || workbook?.gridUnavailable == true else { close(); return }
        uncover()
        if let refusal {
            if stale { markStale(refusal) } else { post(["type": "error", "message": refusal]) }
        } else {
            post(["type": "reported", "message": html == nil ? Self.scriptOpened : "Result added to the report."])
        }
    }
}
