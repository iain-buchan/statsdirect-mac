import Cocoa
import WebKit
import UniformTypeIdentifiers
import Darwin

@MainActor
final class Document {
    let id = UUID().uuidString
    let kind: String
    var web: WKWebView
    let item: NSTabViewItem
    var title: String
    var access: URL
    var initialURL: URL?
    var openedFileURL: URL?
    /// The file the document was opened from or last saved to, shown as its tab's tooltip (as the Windows tabs do).
    var savedPath: String? { (openedFileURL ?? reportSourceURL)?.path }
    /// The tooltip of a tab that is not a file: what a Propensity Scores and Regression tab works on.
    var tip: String?
    var rPane: RPane?
    var rConsolePane: RConsolePane?
    var worksheetPrintInfo: NSPrintInfo?
    var worksheetMenuState: [String:Any] = [:]
    var gridDirty = false
    var gridValuePending = false
    var gridPageReady = false
    var gridCacheDeadline: TimeInterval?
    var gridCacheCheckQueued = false
    weak var gridReadErrorPanel: NSWindow?
    var gridUnavailable = false
    var gridVersion = 0
    /// How often the user has taken StatsDirect's results for those that were on hold. That is no edit, with nothing to save or to recover,
    /// so gridVersion stays; but what was read of the worksheet before is out of date, and contentVersion says so.
    var resultsTaken = 0
    var contentVersion: Int { gridVersion + resultsTaken }
    var worksheetRecovery: WorksheetRecovery?
    weak var recoveryParent: Document?
    var recoveredCopy = false
    /// The workbook came through the bundled example action and its file was verified (DistributedExample).
    var distributedExampleSheetNames: [String]?
    /// Automatic sharing ends on an edit, a sheet name change or a successful Save As.
    var isDistributedExample: Bool { distributedExampleSheetNames != nil && pendingWorkbook == nil && gridVersion == 0 }
    /// The grid page's latest selection and empty-workbook state for AI Assist (GridHost "aiWorksheet"); local only.
    var aiWorksheet: WorksheetAIState? {
        didSet {
            if pendingWorkbook == nil, let verifiedNames = distributedExampleSheetNames,
               let aiWorksheet, aiWorksheet.sheetNames != verifiedNames {
                distributedExampleSheetNames = nil
            }
        }
    }
    var workbookID: String?
    /// The formula session of a worksheet that did not come from an Excel file with one of its own (FormulaHost.swift).
    var formulaSessionID: String?
    var workbookName = "Untitled.xlsx"
    var workbookSourceURL: URL?
    var workbookDataCopy = false
    var hasGraphicalModels = false
    var graphicalModelsWarning: String?
    var pendingWorkbook: [String: Any]?
    var snapshotIDs: [String] = []
    var pendingCSV: String?
    var csvSaveName: String?
    var rDataFormat: String?
    var worksheetSave: WorksheetSave {
        WorksheetSave(csvName: csvSaveName, rFormat: rDataFormat, menu: worksheetMenuState)
    }
    var fileBusy = false
    weak var scriptOwner: Document?
    var managedScript: String?
    var managedLanguage: String?
    var repeatAnalysis = false
    var analysisJobID: String?
    var analysisCancelled = false
    var worksheetRangePick: (formID: String, jobID: String, token: String, updatesFormSource: Bool)?
    var returningFromRangePick = false
    // While the form validates the last choice, keep its worksheet in front.
    var advancingWorksheetID: String?
    var worksheetPickerPaused = false
    // Independent of any inherited write-back target from a parent analysis.
    var firstWorksheetRead: [String: Any]?
    var operationName: String?
    var parentJobID: String?
    var parentDocumentID: String?
    var completedJobID: String?
    var followOnDefinition: [String: Any]?
    var operationReady = false
    var operationClosing = false
    var operationStarting = false
    var operationRevision = 0
    var learningTask: Task<Void, Never>?
    var learningResourceTask: Task<Void, Never>?
    var learningRequestID: String?
    // Document scope is local to each Learning window; session consent lives on Viewer.
    var learningSourceID = "__none__" {
        didSet {
            // Choosing every open document adds to what was shared. Any other change ends it.
            guard oldValue != learningSourceID, !learningSourceID.isEmpty else { return }
            learningSharedReplies = learningSharedReplies.filter { $0.value.documents.isEmpty }
        }
    }
    // The documents that each reply of this session could use: proof of continuing permission. Never saved in a portfolio.
    var learningSharedReplies: [String:(documents: Set<String>, revision: Int)] = [:]
    // Each lesson's conversation with Microsoft Copilot, while no document is shared with it and sharing has not changed
    // (Windows 5.4.13, LearningService.tutorScopes). Held in memory only: neither the key nor Microsoft's ID is saved.
    var learningCopilotScopes: [String:(key: UUID, sharing: Int, history: Int)] = [:]
    var learningContextRevision = 0
    var learningState: [String: Any]?
    /// The Learning record as this window last read or wrote it, and the separate copy it saves when another window has saved the
    /// record since: one for each window and portfolio (reliability audit D4, as Windows' LearningService keeps it).
    var learningFileVersion: LearningFileVersion?
    var learningConflictCopy: (url: URL, portfolioID: String)?
    var learningRendererReady = false
    var learningNeedsRecovery = false
    var learningReplyEvent: [String:Any]?
    var learningRContexts: [String:[String:String]] = [:]
    var learningBridgeGeneration = UUID().uuidString
    var initialLearningView: String?
    var initialOperationSource: [String: Any]?
    var operationSourceID: String?
    var operationReportDestination: WorksheetAIReportDestination?
    var operationSourceSnapshot: [String: Any]?
    var operationInputRange: [String: Any]?
    // The worksheet revision of the run's first column read (Grid/analysis-source.mjs readRevision) with the sheet it read and,
    // as "document", the grid document it read: results are written into that sheet, and its original columns copied beside
    // them, only while it is unchanged, whichever worksheet the form shows by then.
    var operationInputRevision: [String: Any]?
    var operationHasSliceInput = false
    var operationSliceOutput: (documentID: String, target: [String: Any])?
    var includeSourceColumns = true
    // Where an analysis writes its output frames: a Windows placement name, or "new" for a new document.
    var outputPlacement: String?
    // The grid document the form's worksheet snapshot was taken from, and whether the data step was entered rather than selected.
    var operationSnapshotSourceID: String?
    var operationInputEntered = false
    var reportEntries: [ReportEntry]?
    // The result the R menu continues: the last entry, when it carries the record of its run.
    var lastRecordEntry: ReportEntry? { reportEntries?.last.flatMap { $0.record == nil ? nil : $0 } }
    // The result, help, R and chart under the pointer at the last right-click (from the editor's context message).
    var reportContext: [String: Any] = [:]
    var reportUndo: [ReportChange] = []
    var reportRedo: [ReportChange] = []
    var reportEditing = true
    var reportRevision = 0
    var reportSavedRevision = 0
    var reportDirty: Bool { reportRevision != reportSavedRevision }
    var reportSourceURL: URL?
    /// The SHA-256 of the report's own file as this window last read or wrote it (reliability audit D1).
    var reportFileDigest: Data?
    /// Original notebook metadata retained separately from the recovered run records.
    var notebookImportProvenance: String?
    /// The HTML file a report is saved to again by Save: the one it was saved as, else the one it was opened from.
    var reportFileURL: URL? {
        guard kind == "report" else { return nil }
        return [openedFileURL, reportSourceURL].compactMap { $0 }.first { ["html", "htm"].contains($0.pathExtension.lowercased()) }
    }
    var reportImportNotice: String?
    var pendingResult: ReportEntry?
    var scrollToResultID: String?
    var hasSVG = false
    // A report's find bar, above its page, shown by Edit > Find… (ReportFind.swift).
    var findBar: ReportFindBar?
    init(kind: String, title: String, access: URL) {
        self.kind = kind; self.title = title; self.access = access
        let view = Self.makeWebView()
        if ["grid", "operation"].contains(kind) { view.configuration.userContentController.addUserScript(WorksheetRegion.script) }
        web = view
        item = NSTabViewItem(identifier: id)
        view.document = self
        item.label = title
        item.view = kind == "report" || (kind == "r" && InteractiveRConsole.enabled) ? reportFindHost() : web
    }
    /// Document pages load only their own files, data: URLs and snapshots. The Windows report view answers every other
    /// request with 403; here a content rule list blocks every http(s) and ws(s) load, whatever markup an imported
    /// report or notebook carries (poster, background, image and CSS URLs). It is compiled once at launch and given to
    /// every web view made before it was ready.
    static var networkBlock: WKContentRuleList?
    static func compileNetworkBlock(_ ready: @escaping (WKContentRuleList) -> Void) {
        // WebKit's filter grammar has no alternation, so one rule per scheme (matching is case-insensitive by default).
        let rules = #"[{"trigger":{"url-filter":"^http://"},"action":{"type":"block"}},{"trigger":{"url-filter":"^https://"},"action":{"type":"block"}},{"trigger":{"url-filter":"^ws://"},"action":{"type":"block"}},{"trigger":{"url-filter":"^wss://"},"action":{"type":"block"}}]"#
        WKContentRuleListStore.default().compileContentRuleList(forIdentifier: "statsdirect-network-block", encodedContentRuleList: rules) { list, error in
            guard let list else { NSLog("The network block rules did not compile: %@", error?.localizedDescription ?? "unknown error"); return }
            networkBlock = list; ready(list)
        }
    }
    static func makeWebView() -> ReportWebView {
        let config = WKWebViewConfiguration()
        config.websiteDataStore = .nonPersistent()
        config.preferences.javaScriptCanOpenWindowsAutomatically = false
        config.mediaTypesRequiringUserActionForPlayback = .all
        config.setURLSchemeHandler(SnapshotStore.shared, forURLScheme: SnapshotStore.scheme)
        if let networkBlock { config.userContentController.add(networkBlock) }
        return ReportWebView(frame: .zero, configuration: config)
    }
}

// The web view of every document; for a report it adds the result's help, R script, selection and chart sizing
// to the context menu, from what the editor reported at the right-click.
final class ReportWebView: WKWebView {
    weak var document: Document?
    /// Said by the Learning page just before its right-click menu opens (learningHostScript): the tutor's conversation is under the
    /// pointer and holds an answer from the AI.
    var overAnswer = false
    /// The key pressed last. WebKit refuses an accent (Option-E) where a page has no place for text, before the page hears of the
    /// key. The page then makes one, a line in a report or the cell of a worksheet, and asks for the key once more (Report/editor.mjs,
    /// firstKey in Grid/build.mjs). It is sent as soon as WebKit takes text again, which it does a moment later, unless another key
    /// has been pressed since.
    private var lastKey: NSEvent?
    override func keyDown(with event: NSEvent) { lastKey = event; super.keyDown(with: event) }
    /// The page of a report hears that the keyboard goes before WebKit lets go of the selection, and that it is back after WebKit has
    /// put the caret at the start of the report: typing goes on where the caret was (keyboard, Content/Mac/report-host.js).
    override func resignFirstResponder() -> Bool { tellKeyboard(false); return super.resignFirstResponder() }
    override func becomeFirstResponder() -> Bool { let taken = super.becomeFirstResponder(); if taken { tellKeyboard(true) }; return taken }
    private func tellKeyboard(_ here: Bool) {
        if document?.kind == "report" { evaluateJavaScript("window.StatsDirectMacReport?.keyboard(\(here))") }
    }
    func repeatAccent(tries: Int = 30) {
        guard let key = lastKey, key.characters?.isEmpty == true, tries > 0 else { return }
        guard inputContext != nil else {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.01) { [weak self] in self?.repeatAccent(tries: tries - 1) }
            return
        }
        guard let copy = key.cgEvent?.copy(), let again = NSEvent(cgEvent: copy) else { return }
        lastKey = nil
        NSApp.postEvent(again, atStart: true)
    }
    override func willOpenMenu(_ menu: NSMenu, with event: NSEvent) {
        super.willOpenMenu(menu, with: event)
        if let document, document.kind != "help" { Self.removeNavigation(from: menu) }
        if let document, document.kind == "report", let viewer = NSApp.delegate as? Viewer { viewer.extendReportMenu(menu, for: document) }
        document?.rConsolePane?.extendChartMenu(menu)
        if overAnswer, document?.kind == "learn" { AnswerReport.extend(menu, target: self, action: #selector(reportAnswer)) }
        overAnswer = false
    }
    /// Back, Forward and Reload have no place in a page that is part of the app.
    static func removeNavigation(from menu: NSMenu) {
        let navigationItems: Set<String> = ["WKMenuItemIdentifierGoBack", "WKMenuItemIdentifierGoForward", "WKMenuItemIdentifierReload"]
        for item in menu.items {
            // Legacy WebKit actions have the corresponding Back, Forward and Reload tags.
            let navigationTag = [9, 10, 12].contains(item.tag) && item.action == NSSelectorFromString("forwardContextMenuAction:")
            if navigationItems.contains(item.identifier?.rawValue ?? "") || navigationTag { menu.removeItem(item) }
        }
    }
    @objc private func reportAnswer() {
        guard let document, let viewer = NSApp.delegate as? Viewer, !viewer.aiService.reportAnswer() else { return }
        viewer.learningScript(document, "notice", AnswerReport.noMail)
    }
}

@MainActor
final class Viewer: NSObject, NSApplicationDelegate, WKNavigationDelegate, WKUIDelegate, NSTabViewDelegate, NSMenuItemValidation, NSWindowDelegate {
    var window: NSWindow!
    var worksheetPasteboard = NSPasteboard.general
    /// Which cells were text in the copy that a worksheet put on the clipboard last, and the clipboard's change count then (GridHost.swift).
    var copiedTextCells: (changeCount: Int, cells: [String: Any])?
    var closeApproved = false
    /// Quit is asking, console by console, whether to save each R session with work of the user's own (RSessionHost.swift).
    var reviewingRSessions = false
    private var consoleQuitPending = false
    var tabs: NSTabView!
    let workspaceSplit = NSSplitView()
    let documentSplit = NSSplitView()
    lazy var helpPane = HelpPane(root: root.appendingPathComponent("Help"))
    /// The packaged Help.
    var helpFolder: URL { root.appendingPathComponent("Help", isDirectory: true) }
    var graphicalModels: GraphicalModelsEditor?
    var propensityGuides: [PropensityGuide] = []
    let calculatorPane = CalculatorPane()
    let aiSharing=AISharingConsent()
    lazy var scriptAI = ScriptAIPane(viewer: self)
    var worksheetAI: WorksheetAIPane?
    var helpKeyMonitor: Any?
    let documentTabs = NSStackView()
    let documentTabScroll = NSScrollView()
    private var workspaceAboveStatus: NSLayoutConstraint!
    private var workspaceBottomEdge: NSLayoutConstraint!
    var status: NSTextField!
    var documents: [Document] = []
    var restoringGrids: [Document] = []
    var finishedLaunching = false
    /// The window opens where it was closed, at the same size, as on Windows. The app turns this on as it starts; a test copy opens the
    /// same way each time. macOS brings a place that is off the screens now connected back onto them.
    var keepsWindowPlace = false
    static let windowPlace = "StatsDirect main window"
    var pendingOpenURLs: [URL] = []
    var startupWorksheetID: String?
    var recentDocumentsMenu: NSMenu?
    lazy var aiService = AIService(self)
    lazy var chatGPTTutor: ChatGPTTutor = {
        let tutor = ChatGPTTutor.bundled()
        tutor.changed = { [weak self] in self?.connectionChanged() }
        return tutor
    }()
    /// Help › AI Options… and StatsDirect › Settings…: app-wide, with no document needed.
    lazy var aiOptions = AIOptionsWindow(viewer: self)
    /// The account that last received questions, so that another account gets fresh approval for documents.
    var lastAIRecipient: String?
    /// The account connected now, until it signs out. A lost connection leaves it: that usually comes back as the same person.
    var connectedAIRecipient: String?
    var learningLastDocumentID: String?
    // Native test hosts inject an isolated writable portfolio directory.
    var learningStorageOverride: URL?
    var openingTutorConnection = false
    var windowsMenu: NSMenu!
    var running = false
    var reportNumber = 0
    var activeReportID: String?
    var updateCheckTask: Task<Void, Never>?
    var updateDownloadTask: Task<Void, Never>?
    var updateDownloadSheet: NSWindow?
    var pendingUpdateNotice: UpdateNotice?
    var offeredUpdate = false
    var updateHostStopped = false
    var stagedUpdate: (StagedUpdate, URL)?
    // Results whose R script is being generated (one pane per click).
    var rGenerating = Set<String>()
    var libraryHandle: UnsafeMutableRawPointer?
    var formulaChannel: FormulaChannel?
    var root: URL { Bundle.main.resourceURL!.appendingPathComponent("Content") }
    var engineInfo: [String: String] {
        guard let data = try? Data(contentsOf: root.appendingPathComponent("engine-info.json")),
              let info = try? JSONSerialization.jsonObject(with: data) as? [String: String] else { return [:] }
        return info
    }
    var engineVersion: String { engineInfo["version"] ?? "unknown" }
    var engineRevision: String { String((engineInfo["commit"] ?? "unknown").prefix(12)) }
    var active: Document? { documents.first { $0.item === tabs.selectedTabViewItem } }
    /// The open tabs in the order in which they were last in front, the latest first: where a closing tab returns to.
    var recentTabs: [NSTabViewItem] = []
    var worksheetNumber = 0
    var analysisCatalog: [String: [String: Any]] = [:]
    var worksheetCommands: [WorksheetCommand] = []
    var analysisSourceID: String?
    func nextAnalysisTitle(_ title: String) -> String {
        let openTitles = Set(documents.filter { $0.kind == "operation" || $0.kind == "analysis" }.map(\.title))
        if !openTitles.contains(title) { return title }
        var number = 2
        while openTitles.contains("\(title) · \(number)") { number += 1 }
        return "\(title) · \(number)"
    }
    func applicationDidFinishLaunching(_ notification: Notification) {
        Document.compileNetworkBlock { [weak self] list in self?.documents.forEach { $0.web.configuration.userContentController.add(list) } }
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 1180, height: 850), styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
        window.title = "StatsDirect"
        window.delegate = self
        window.minSize = NSSize(width: 850, height: 520)
        let container = NSView(); window.contentView = container
        tabs = NSTabView(); tabs.tabViewType = .noTabsNoBorder; tabs.delegate = self
        documentTabs.orientation = .horizontal; documentTabs.alignment = .centerY; documentTabs.spacing = 4
        documentTabScroll.documentView = documentTabs
        documentTabScroll.hasHorizontalScroller = true; documentTabScroll.autohidesScrollers = true
        documentTabScroll.scrollerStyle = .overlay; documentTabScroll.drawsBackground = false
        status = NSTextField(labelWithString: "Ready")
        status.font = .systemFont(ofSize: 11); status.textColor = .secondaryLabelColor
        status.lineBreakMode = .byTruncatingTail
        workspaceSplit.isVertical = true; workspaceSplit.dividerStyle = .thin
        documentSplit.isVertical = false; documentSplit.dividerStyle = .thin
        documentSplit.addArrangedSubview(tabs)
        workspaceSplit.addArrangedSubview(documentSplit)
        helpPane.attach(to: workspaceSplit, owner: window)
        helpPane.willShow = { [weak self] in
            self?.scriptAI.hide()
            self?.worksheetAI?.makeRoomForHelp()
        }
        helpPane.didHide = { [weak self] in self?.giveKeyboardToDocument() }
        calculatorPane.attach(to: documentSplit, owner: window)
        calculatorPane.didHide = { [weak self] in self?.giveKeyboardToDocument() }
        calculatorPane.showHelp = { [weak self] in self?.calculatorHelp() }
        calculatorPane.evaluate = { [weak self] expression, completion in
            let culture = Locale.current.identifier.components(separatedBy:"@")[0].replacingOccurrences(of:"_",with:"-")
            self?.analysisRequest(["expression":expression,"culture":culture],entry:"statsdirect_calculator") { output in
                completion(output.map { $0["result"] as? String ?? "" })
            }
        }
        helpKeyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            if [36,76].contains(event.keyCode), event.modifierFlags.contains(.command),
               let self, event.window === self.window {
                if self.scriptAI.isFocused { self.scriptAI.send(); return nil }
                if let assistant = self.worksheetAI, assistant.isFocused { assistant.send(); return nil }
            }
            if event.keyCode == 122 { self?.currentMethodHelp(); return nil }; return event
        }
        for view in [documentTabScroll, workspaceSplit, status!] {
            view.translatesAutoresizingMaskIntoConstraints = false
            container.addSubview(view)
        }
        workspaceAboveStatus = status.topAnchor.constraint(equalTo: workspaceSplit.bottomAnchor, constant: 7)
        workspaceBottomEdge = workspaceSplit.bottomAnchor.constraint(equalTo: container.bottomAnchor, constant: -8)
        NSLayoutConstraint.activate([
            documentTabScroll.topAnchor.constraint(equalTo: container.topAnchor, constant: 4),
            documentTabScroll.leadingAnchor.constraint(equalTo: container.leadingAnchor, constant: 8),
            documentTabScroll.trailingAnchor.constraint(equalTo: container.trailingAnchor, constant: -8),
            documentTabScroll.heightAnchor.constraint(equalToConstant: 36),
            workspaceSplit.topAnchor.constraint(equalTo: documentTabScroll.bottomAnchor, constant: 2),
            workspaceSplit.leadingAnchor.constraint(equalTo: container.leadingAnchor, constant: 8),
            workspaceSplit.trailingAnchor.constraint(equalTo: container.trailingAnchor, constant: -8),
            workspaceAboveStatus,
            status.heightAnchor.constraint(equalToConstant: 16),
            status.leadingAnchor.constraint(equalTo: container.leadingAnchor, constant: 16),
            status.trailingAnchor.constraint(equalTo: container.trailingAnchor, constant: -16),
            status.bottomAnchor.constraint(equalTo: container.bottomAnchor, constant: -8)
        ])
        if let icon = NSImage(contentsOf: root.appendingPathComponent("Brand/statsdirect.png")) { NSApp.applicationIconImage = icon }
        setupMenu()
        newWorksheet()
        startupWorksheetID = active?.id
        if !keepsWindowPlace || !window.setFrameUsingName(Self.windowPlace) { window.center() }
        if keepsWindowPlace { window.setFrameAutosaveName(Self.windowPlace) }
        window.makeKeyAndOrderFront(nil); NSApp.activate(ignoringOtherApps: true)
        finishedLaunching = true
        let requested = pendingOpenURLs; pendingOpenURLs = []
        openDocumentURLs(requested)
        // Data that R sessions which did not end normally left behind (rule 6.2): the files of R.app launches that
        // have ended, the private folders of console workers that have gone, and the R session folders of a StatsDirect
        // that has ended. Nothing a running R uses is touched. Then what an earlier version left in its R Sessions
        // folders (RSessionFolders.removeLegacySessionFiles), while no other StatsDirect or R console runs.
        // And the private folders of Google Gemini connections whose StatsDirect ended without removing them, whichever AI
        // provider is chosen now (Windows 5.4.12): a running StatsDirect's own folder is left.
        let roots = externalRSessionRoots, scripts = RExternalScript.scriptsFolder
        let geminiFolders = GeminiConfiguration.standard.temp.resolvingSymlinksInPath()
        DispatchQueue.global(qos: .utility).async {
            AntigravityProcess.sweepAbandoned(geminiFolders, unowned: 600)
            RExternalScript.removeLeftovers(in: roots)
            RExternalScript.removeStaleTemporaries(in: scripts)
            RConsoleSession.removeLeftoverPrivateFolders()
            RSessionFolders.removeLeftovers(RSessionFolders.sessionPrefix)
            RSessionFolders.removeLeftovers(RSessionFolders.dataPrefix)
            RSessionFolders.removeLegacySessionFiles(in: roots) {
                RProcessIdentity.anyRunning(named: "StatsDirect", except: getpid()) || RProcessIdentity.anyRunning(named: "RConsoleWorker")
            }
        }
        if !InteractiveRConsolePrototype.enabled { startUpdateChecks() }
    }
    /// The R Sessions folders: where R.app and RStudio launches get their folders (RExternalScript.launchRoot), and where
    /// an earlier version's script windows had theirs, when that differs.
    var externalRSessionRoots: [URL] {
        [InteractiveRConsole.supportFolder,
         FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("StatsDirect Viewer")]
            .map { $0.appendingPathComponent("R Sessions", isDirectory: true) }
    }
    func setupMenu() {
        let main = NSMenu()
        func menu(_ title: String) -> NSMenu {
            let item = NSMenuItem(); main.addItem(item)
            let menu = NSMenu(title: title); item.submenu = menu; return menu
        }
        func add(_ menu: NSMenu, _ title: String, _ action: Selector, _ key: String = "", target: AnyObject? = nil) {
            let item = NSMenuItem(title: title, action: action, keyEquivalent: key)
            item.target = target ?? self; menu.addItem(item)
        }
        let app = menu("StatsDirect")
        add(app, "About StatsDirect", #selector(showAbout))
        app.addItem(.separator())
        // The Mac's settings are Use my AI's for now: Settings… opens AI Options, as Help › AI Options… does.
        add(app, "Settings…", #selector(openAIOptions), ",")
        add(app, "Automatically Check for Updates", #selector(toggleAutomaticUpdates))
        app.addItem(.separator())
        add(app, "Hide StatsDirect", #selector(NSApplication.hide(_:)), "h", target: NSApp)
        add(app, "Hide Others", #selector(NSApplication.hideOtherApplications(_:)), "h", target: NSApp)
        app.items.last?.keyEquivalentModifierMask = [.command, .option]
        add(app, "Show All", #selector(NSApplication.unhideAllApplications(_:)), target: NSApp)
        app.addItem(.separator())
        add(app, "Quit StatsDirect", #selector(NSApplication.terminate(_:)), "q", target: NSApp)
        let file = menu("File")
        add(file, "New Data Workbook", #selector(newWorksheet), "n")
        add(file, "New Report", #selector(newReport))
        add(file, "New R Session", #selector(newRTab), "r")
        if InteractiveRConsole.enabled {
            add(file, "New C# Script", #selector(newCSharpScript))
            add(file, "New VB Script", #selector(newVBScript))
        }
        if InteractiveRConsolePrototype.enabled { add(file, "New R Console (Prototype)", #selector(newRConsolePrototype), "") }
        file.addItem(.separator())
        add(file, "Open…", #selector(openFile), "o")
        addRecentDocumentsMenu(to: file)
        file.addItem(.separator())
        add(file, "Save…", #selector(saveDocument), "s")
        let saveAs = NSMenuItem(title: "Save As…", action: #selector(saveDocumentAs), keyEquivalent: "S"); saveAs.target = self
        saveAs.keyEquivalentModifierMask = [.command, .shift]; file.addItem(saveAs)
        add(file, "Save R Session", #selector(saveRSession))
        add(file, "Save R Session As…", #selector(saveRSessionAs))
        let export = NSMenu(title: "Export")
        let exportItem = NSMenuItem(title: "Export", action: nil, keyEquivalent: "")
        exportItem.submenu = export; file.addItem(exportItem)
        add(export, "Excel Workbook (.xlsx)…", #selector(saveActiveExcel))
        add(export, "Excel 97–2003 Data Copy (.xls)…", #selector(exportActiveLegacyExcel))
        add(export, "Current Worksheet as CSV or TSV…", #selector(exportActiveCSV))
        add(export, "Current Worksheet as RDS…", #selector(saveActiveRDS))
        add(export, "All Worksheets as RData…", #selector(saveActiveRData))
        export.addItem(.separator())
        add(export, "Chart as SVG…", #selector(saveChartSVG))
        add(file, "Export Jupyter notebook…", #selector(exportReportNotebook))
        add(file, "Print…", #selector(printPage), "p")
        file.addItem(.separator()); add(file, "Close Document", #selector(closeTab), "w")
        let edit = menu("Edit")
        for (title, command, key) in [("Undo", "undo", "z"), ("Redo", "redo", "z"), ("Cut", "cut", "x"), ("Copy", "copy", "c"), ("Paste", "paste", "v"), ("Select All", "selectAll", "a")] {
            if command == "cut" { edit.addItem(.separator()) }
            let item = NSMenuItem(title: title, action: #selector(editCommand(_:)), keyEquivalent: key)
            item.target = self; item.representedObject = command
            if command == "redo" { item.keyEquivalentModifierMask = [.command, .shift] }
            edit.addItem(item)
        }
        edit.addItem(.separator())
        add(edit, "Find…", #selector(showReportFind), "f")
        add(edit, "Find Next", #selector(findReportNext), "g")
        add(edit, "Find Previous", #selector(findReportPrevious), "g"); edit.items.last?.keyEquivalentModifierMask = [.command, .shift]
        add(edit, "Replace…", #selector(showReportReplace), "f"); edit.items.last?.keyEquivalentModifierMask = [.command, .option]
        add(edit, "Use Selection for Find", #selector(useReportSelectionForFind), "e")
        populateReportFormatMenu(menu("Format"))
        addSheetCommands(to: menu("Worksheet"))
        worksheetCommands.removeAll()
        for title in ["Data", "Analysis", "Graphics"] {
            let operations = menu(title)
            populateOperationMenu(operations)   // the Windows menu places the Calculator in its own section before Options
            if title == "Analysis" {
                let search=NSMenuItem(title:"Search Worksheet Commands…",action:#selector(searchWorksheetCommands),keyEquivalent:"A")
                search.target=self;search.keyEquivalentModifierMask=[.command,.shift]
                operations.insertItem(search,at:0)
                operations.insertItem(.separator(),at:1)
            }
        }
        windowsMenu = menu("Window")
        windowsMenu.addItem(NSMenuItem(title: "Minimize", action: #selector(NSWindow.performMiniaturize(_:)), keyEquivalent: "m"))
        windowsMenu.addItem(NSMenuItem(title: "Zoom", action: #selector(NSWindow.performZoom(_:)), keyEquivalent: ""))
        windowsMenu.addItem(.separator())
        for (name, action, key) in [("Next Document", #selector(nextTab), "]"), ("Previous Document", #selector(previousTab), "[")] {
            let item = NSMenuItem(title: name, action: action, keyEquivalent: key)
            item.target = self
            item.keyEquivalentModifierMask = [.command, .shift]
            windowsMenu.addItem(item)
        }
        windowsMenu.addItem(.separator())
        add(windowsMenu, "Bring All to Front", #selector(NSApplication.arrangeInFront(_:)), target: NSApp)
        let help = menu("Help")
        add(help, "Learning", #selector(openLearning))
        add(help, "Learning Options…", #selector(openLearningOptions))
        add(help, "AI Options…", #selector(openAIOptions))
        help.addItem(.separator())
        add(help, "Contents and Index…", #selector(helpLibrary), "?")
        add(help, "Method Selection…", #selector(methodSelectionHelp))
        help.addItem(.separator())
        add(help, "Example workbook", #selector(openExampleWorkbook))
        help.addItem(.separator())
        add(help, "Check for Updates…", #selector(checkUpdates))
        help.addItem(.separator())
        add(help, "About StatsDirect…", #selector(showAbout))
        NSApp.mainMenu = main
        NSApp.windowsMenu = windowsMenu
        updateWindowMenu()
    }
    func validateMenuItem(_ menuItem: NSMenuItem) -> Bool {
        if menuItem.action == #selector(runSheetCommand(_:)) {
            guard let action = (menuItem.representedObject as? [String:String])?["command"], let doc = active else { return false }
            menuItem.state = sheetCommandState(action, doc)
            return sheetCommandEnabled(action, doc)
        }
        if let editor = activeGraphEditor {
            // Save asks for a name the first time, and then saves to the same file (Windows 5.4.17).
            if menuItem.action == #selector(saveDocument) { menuItem.title = editor.hasFile ? "Save Diagram" : "Save Diagram…"; return editor.ready }
            if menuItem.action == #selector(saveDocumentAs) { menuItem.title = "Save Diagram As…"; return editor.ready }
            if menuItem.action == #selector(editCommand(_:)), editor.hasKeyboard { return editor.ready }
            if menuItem.action == #selector(printPage), !helpPane.isFocused { return editor.ready && editor.drawn }
        }
        if let guide = activePropensity {
            // Its results are kept in a report: Save and Save As are shown and not offered (Windows 5.4.18).
            if menuItem.action == #selector(saveDocument) { menuItem.title = "Save"; return false }
            if menuItem.action == #selector(saveDocumentAs) { menuItem.title = "Save As…"; return false }
            if menuItem.action == #selector(printPage), !helpPane.isFocused { return guide.canPrint }
            if menuItem.action == #selector(currentMethodHelp) { return true }
        }
        if menuItem.action == #selector(searchWorksheetCommands) {
            return active?.kind == "grid" && active?.gridUnavailable == false && active?.web.isLoading == false && window.attachedSheet == nil && NSApp.modalWindow == nil
        }
        if menuItem.action == #selector(saveDocument), NSApp.keyWindow?.windowController is RConsoleSVGWindow {
            menuItem.title = "Save SVG…"; return true
        }
        if menuItem.action == #selector(saveDocument), NSApp.keyWindow?.windowController is RConsolePDFWindow {
            menuItem.title = "Save PDF…"; return true
        }
        if menuItem.action == #selector(checkUpdates) {
            return !updateHostStopped && updateCheckTask == nil && updateDownloadTask == nil && window.attachedSheet == nil
        }
        if menuItem.action == #selector(toggleAutomaticUpdates) { menuItem.state = automaticUpdates ? .on : .off; return true }
        if menuItem.action == #selector(currentMethodHelp) { return calculatorPane.isFocused || active?.operationName != nil || active?.kind == "analysis" }
        if menuItem.action == #selector(reportFormatCommand(_:)) {
            guard !calculatorPane.isFocused, !helpPane.isFocused, !scriptAI.isFocused, let doc=active,doc.kind=="report",!doc.web.isLoading,window.attachedSheet==nil else {return false}
            return doc.reportEditing
        }
        if menuItem.action == #selector(showReportFind) { return findableDocument != nil }
        if [#selector(findReportNext), #selector(findReportPrevious)].contains(menuItem.action) {
            return findableReport != nil || findableDocument?.rConsolePane != nil || findableDocument?.kind == "grid"
        }
        if menuItem.action == #selector(showReportReplace), let doc = findableDocument, doc.kind == "grid" {
            return sheetCommandEnabled("replace", doc)
        }
        if isReportFindItem(menuItem) { return findableReport != nil }
        if menuItem.action == #selector(editCommand(_:)) { return calculatorPane.isFocused || helpPane.isFocused || scriptAI.isFocused || active != nil }
        if menuItem.action == #selector(closeTab), calculatorPane.isFocused || helpPane.isFocused || scriptAI.isFocused
            || (NSApp.keyWindow != nil && NSApp.keyWindow !== window) { return true }
        if menuItem.action == #selector(back) { return helpPane.web.canGoBack }
        if menuItem.action == #selector(forward) { return helpPane.web.canGoForward }
        if [#selector(exportReportHTML), #selector(exportReportPDF), #selector(exportReportDOCX)].contains(menuItem.action) { return active?.kind == "report" && active?.fileBusy == false && active?.web.isLoading == false }
        if menuItem.action == #selector(exportReportNotebook) { return active?.kind == "report" && active?.fileBusy == false && active?.web.isLoading == false && window.attachedSheet == nil }
        if menuItem.action == #selector(saveChartSVG) { return active?.hasSVG == true }
        if [#selector(saveActiveExcel), #selector(exportActiveLegacyExcel), #selector(exportActiveCSV), #selector(saveActiveRDS), #selector(saveActiveRData)].contains(menuItem.action) { return active?.kind == "grid" && active?.gridUnavailable == false }
        if menuItem.action == #selector(printPage) { if helpPane.isFocused { return true }; return active != nil && active?.kind != "operation" }
        if [#selector(saveRSession), #selector(saveRSessionAs)].contains(menuItem.action) { return active?.rConsolePane != nil && active?.fileBusy == false && window.attachedSheet == nil }
        // A console that shows a session file: Save saves the session (Windows 5.4.10).
        if menuItem.action == #selector(saveDocument), active?.rConsolePane?.sessionFileURL != nil {
            menuItem.title = "Save"
            return active?.fileBusy == false
        }
        if menuItem.action == #selector(saveDocument) {
            guard let doc = active else { return false }
            switch doc.kind {
            case "learn": menuItem.title = "Export Learning Record…"
            case "r": menuItem.title = doc.rPane?.language == "R" ? "Save R Script…" : "Save Script…"
            case "grid": menuItem.title = doc.worksheetSave.title
            case "analysis": menuItem.title = "Save Table…"
            case "report": menuItem.title = doc.reportFileURL == nil ? "Save Report…" : "Save Report"
            default: menuItem.title = "Save PDF…"
            }
            return doc.kind != "operation" && !doc.fileBusy && !doc.gridUnavailable
        }
        if menuItem.action == #selector(saveDocumentAs) { menuItem.title = active?.kind == "report" ? "Save Report As…" : "Save As…"; return active != nil && active?.kind != "operation" && active?.fileBusy == false && active?.gridUnavailable == false }
        if [#selector(closeTab), #selector(printPage), #selector(saveDocument)].contains(menuItem.action) { return active != nil }
        return true
    }
    // Switch selection in place. Only rebuild buttons, constraints and
    // menu entries if the visible document identities or captions changed.
    private func refreshDocumentSelection() -> Bool {
        let items = windowsMenu.items.filter { $0.action == #selector(selectDocument(_:)) }
        let views = documentTabs.arrangedSubviews
        guard items.count == documents.count, views.count == documents.count else { return false }
        let current = active
        for (index, doc) in documents.enumerated() {
            let item = items[index]
            guard item.representedObject as? String == doc.id, item.title == doc.title,
                  let group = views[index] as? NSStackView,
                  let select = group.arrangedSubviews.first as? NSButton,
                  select.identifier?.rawValue == doc.id, select.title == doc.title,
                  select.toolTip == (doc.tip ?? doc.savedPath ?? doc.title) else { return false }
            let chosen = current === doc
            item.state = chosen ? .on : .off
            group.layer?.backgroundColor = (chosen ? NSColor.controlAccentColor.withAlphaComponent(0.16) : NSColor.controlBackgroundColor).cgColor
            group.layer?.borderColor = NSColor.separatorColor.cgColor
            select.font = .systemFont(ofSize: 12, weight: chosen ? .semibold : .regular)
            select.setAccessibilityLabel(doc.title + (chosen ? ", selected document" : ", document"))
            if chosen { group.scrollToVisible(group.bounds) }
        }
        return true
    }
    func updateWindowMenu() {
        if refreshDocumentSelection() { return }
        updateDocumentTabs()
        let selectDocumentAction = #selector(selectDocument(_:))
        for item in windowsMenu.items where item.action == selectDocumentAction {
            windowsMenu.removeItem(item)
        }
        guard let previous = windowsMenu.items.firstIndex(where: { $0.action == #selector(previousTab) }) else { return }
        for (offset, doc) in documents.enumerated() {
            let item = NSMenuItem(title: doc.title, action: selectDocumentAction, keyEquivalent: "")
            item.target = self
            item.representedObject = doc.id
            item.state = active === doc ? .on : .off
            windowsMenu.insertItem(item, at: previous + 1 + offset)
        }
    }
    func updateDocumentTabs() {
        for view in documentTabs.arrangedSubviews { documentTabs.removeArrangedSubview(view); view.removeFromSuperview() }
        var width: CGFloat = 0
        var selected: NSView?
        for doc in documents {
            let group = NSStackView(); group.orientation = .horizontal; group.spacing = 0
            group.wantsLayer = true; group.layer?.cornerRadius = 6
            group.layer?.backgroundColor = (active === doc ? NSColor.controlAccentColor.withAlphaComponent(0.16) : NSColor.controlBackgroundColor).cgColor
            group.layer?.borderColor = NSColor.separatorColor.cgColor; group.layer?.borderWidth = 0.5
            let select = NSButton(title: doc.title, target: self, action: #selector(selectDocumentTab(_:)))
            select.identifier = NSUserInterfaceItemIdentifier(doc.id); select.isBordered = false
            select.font = .systemFont(ofSize: 12, weight: active === doc ? .semibold : .regular)
            select.cell?.lineBreakMode = .byTruncatingTail; select.toolTip = doc.tip ?? doc.savedPath ?? doc.title
            select.setAccessibilityLabel(doc.title + (active === doc ? ", selected document" : ", document"))
            let titleWidth = min(240, max(90, (doc.title as NSString).size(withAttributes: [.font: NSFont.systemFont(ofSize: 12, weight: .semibold)]).width + 20))
            group.widthAnchor.constraint(equalToConstant: titleWidth + 26).isActive = true
            select.widthAnchor.constraint(equalToConstant: titleWidth).isActive = true
            let close = NSButton(title: "×", target: self, action: #selector(closeDocumentTab(_:)))
            close.identifier = NSUserInterfaceItemIdentifier(doc.id); close.isBordered = false
            close.font = .systemFont(ofSize: 17); close.toolTip = "Close " + doc.title
            close.setAccessibilityLabel("Close " + doc.title); close.widthAnchor.constraint(equalToConstant: 26).isActive = true
            for button in [select, close] { button.refusesFirstResponder = true; group.addArrangedSubview(button) }
            group.heightAnchor.constraint(equalToConstant: 30).isActive = true
            documentTabs.addArrangedSubview(group); width += titleWidth + 30
            if active === doc { selected = group }
        }
        documentTabs.frame = NSRect(x: 0, y: 0, width: max(1, width), height: 32)
        documentTabs.layoutSubtreeIfNeeded()
        if let selected { selected.scrollToVisible(selected.bounds) }
    }
    /// A tab's caption follows its document's name and its tooltip the file's path, as the Windows tabs do (c01cb8f).
    func retitleDocument(_ doc: Document, _ title: String) {
        doc.title = title; doc.item.label = title
        if doc.kind == "r" { doc.rPane?.scriptName = title; doc.rConsolePane?.scriptName = title }
        updateWindowMenu()
        if active === doc { window.title = "\(title) · StatsDirect" }
    }
    /// After a save the document is captioned by its file: a workbook by the file's name, a report or script by its stem.
    func noteDocumentSaved(_ doc: Document, at url: URL) {
        doc.openedFileURL = url
        retitleDocument(doc, doc.kind == "grid" ? url.lastPathComponent : url.deletingPathExtension().lastPathComponent)
        if doc.kind == "grid" {
            if doc.distributedExampleSheetNames != nil {
                doc.distributedExampleSheetNames = nil
                worksheetAI?.worksheetStateChanged(doc)
            }
            worksheetAI?.updateControls()
        }
    }
    @objc func selectDocumentTab(_ sender: NSButton) {
        if let doc = documents.first(where: { $0.id == sender.identifier?.rawValue }) { tabs.selectTabViewItem(doc.item) }
    }
    @objc func closeDocumentTab(_ sender: NSButton) {
        if let doc = documents.first(where: { $0.id == sender.identifier?.rawValue }) { closeDocument(doc) }
    }
    @objc func selectDocument(_ sender: NSMenuItem) {
        guard let doc = documents.first(where: { $0.id == sender.representedObject as? String }) else { return }
        tabs.selectTabViewItem(doc.item)
        if window.isMiniaturized { window.deminiaturize(nil) }
        window.makeKeyAndOrderFront(nil)
    }
    @objc func nextTab() { cycleTab(1) }
    @objc func previousTab() { cycleTab(-1) }
    func cycleTab(_ delta: Int) {
        guard let doc = active, let index = documents.firstIndex(where: { $0 === doc }), !documents.isEmpty else { return }
        tabs.selectTabViewItem(documents[(index + delta + documents.count) % documents.count].item)
    }
    // Background WKWebViews can suspend page timers. Coalesce rapid
    // switches into at most one weak wake-up per worksheet document.
    private func scheduleGridCacheCheck(_ doc: Document) {
        guard !doc.gridCacheCheckQueued, let deadline = doc.gridCacheDeadline else { return }
        doc.gridCacheCheckQueued = true
        DispatchQueue.main.asyncAfter(deadline: .now() + max(0, deadline - ProcessInfo.processInfo.systemUptime)) { [weak self, weak doc] in
            guard let self, let doc else { return }
            doc.gridCacheCheckQueued = false
            guard self.active !== doc, self.documents.contains(where: { $0 === doc }),
                  let due = doc.gridCacheDeadline else { return }
            if ProcessInfo.processInfo.systemUptime < due { self.scheduleGridCacheCheck(doc); return }
            doc.gridCacheDeadline = nil
            doc.web.evaluateJavaScript("window.statsDirectGrid?.releaseCalculationCache?.()")
        }
    }
    func tabView(_ tabView: NSTabView, didSelect tabViewItem: NSTabViewItem?) {
        if let last = recentTabs.first, last !== tabViewItem,
           let previous = documents.first(where: { $0.item === last }), previous.kind == "grid" {
            previous.gridCacheDeadline = ProcessInfo.processInfo.systemUptime + 15
            scheduleGridCacheCheck(previous)
        }
        active?.gridCacheDeadline = nil
        if let tabViewItem, recentTabs.first !== tabViewItem {
            recentTabs.removeAll { $0 === tabViewItem }
            recentTabs.insert(tabViewItem, at: 0)
        }
        graphicalModels?.workbooksChanged()
        let learningIsActive = active?.kind == "learn"
        if status.isHidden != learningIsActive {
            (learningIsActive ? workspaceAboveStatus : workspaceBottomEdge)?.isActive = false
            status.isHidden = learningIsActive
            (learningIsActive ? workspaceBottomEdge : workspaceAboveStatus)?.isActive = true
        }
        if let doc = active {
            if doc.kind == "grid" { analysisSourceID=doc.id;selectAIDataDocument(doc.id) }
            worksheetAI?.activeDocumentChanged(doc)
            scriptAI.activeDocumentChanged(doc)
            if doc.kind == "operation", !doc.returningFromRangePick {
                if documents.contains(where: { $0.worksheetRangePick?.formID == doc.id }) {
                    dismissWorksheetRangePicker(for: doc)
                } else if doc.operationReady && doc.repeatAnalysis { refreshOperationSource(doc) }
            }
            if doc.kind == "learn" { recoverLearningRenderer(doc); refreshLearningWorkspace(doc) }
            else if !doc.isLocalTool { learningLastDocumentID = doc.id }
            propensityGuide(doc)?.broughtToFront()
        }
        if let doc = active, doc.kind == "grid" { analysisSourceID = doc.id }
        if let doc = active, doc.reportEntries != nil { activeReportID = doc.id }
        window.title = active.map { "\($0.title) · StatsDirect" } ?? "StatsDirect"
        status.stringValue = running ? "Running analysis…" : "\(openDocuments) · \(active?.kind.capitalized ?? "Ready")"
        if windowsMenu != nil { updateWindowMenu() }
        giveKeyboardToDocument()
    }
    /// The document in front has the keyboard, so that one can go on typing after a change of tabs and when a pane has been closed. AppKit
    /// left it with the window, and what was typed then was lost. Someone typing in a pane beside the documents keeps it.
    func giveKeyboardToDocument() {
        guard let doc = active, let shown = doc.item.view else { return }
        if let held = window.firstResponder as? NSView, held.window === window,
           !held.isDescendant(of: tabs) || held.isDescendant(of: shown) { return }
        window.makeFirstResponder(doc.rPane?.editor ?? doc.web)
    }
    @discardableResult
    func newDocument(kind: String, title: String, url: URL? = nil, html: String? = nil, access: URL? = nil, openedFileURL: URL? = nil) -> Document {
        let doc = Document(kind: kind, title: title, access: access ?? root)
        // Set the path before AppKit creates and measures the new tab.
        doc.openedFileURL = openedFileURL
        if kind == "report" && url == nil { doc.web.configuration.userContentController.add(self, name: "statsDirectReport") }
        if kind == "grid" { doc.web.configuration.userContentController.add(self, name: "statsDirectGrid"); openFormulaChannel(doc) }
        if kind == "operation" { doc.web.configuration.userContentController.add(self, name: "statsDirectOperation") }
        if kind == "learn" { doc.web.configuration.userContentController.add(self, name: "statsDirectLearn"); doc.web.configuration.userContentController.addUserScript(learningHostScript) }
        if kind == "analysis" { doc.web.configuration.userContentController.add(self, name: "statsDirectAnalysis") }
        doc.hasSVG = html?.contains("<svg") == true
        doc.initialURL = url; doc.web.navigationDelegate = self; doc.web.uiDelegate = self
        documents.append(doc)
        tabs.addTabViewItem(doc.item)
        tabs.selectTabViewItem(doc.item)
        if let url { doc.web.loadFileURL(url, allowingReadAccessTo: doc.access) }
        else if let html { doc.web.loadHTMLString(html, baseURL: root) }
        updateWindowMenu(); return doc
    }
    // Every caller's page goes through ShowTopic, as Windows's HelpService.Show sends it there, so a missing page shows the
    // help contents with Windows's status line.
    func openHelp(_ url: URL, title: String) {
        helpPane.showTopic(file: url)
    }
    @objc func helpLibrary() { helpPane.contents() }
    @objc func methodSelectionHelp() { helpPane.showTopic("1213") }
    /// F1: help for what is in front, as the ShowHelp of each window on Windows.
    @objc func currentMethodHelp() {
        if calculatorPane.isFocused { calculatorHelp(); return }
        if let guide = activePropensity { guide.showHelp(); return }
        guard let doc = active else { helpLibrary(); return }
        switch doc.kind {
        case "grid": showWorksheetHelp(doc)
        case "report": showReportHelp(doc)
        case "r": showScriptHelp(doc)
        case "learn": helpPane.showTopic("1403")
        case Document.diagramKind: graphicalModels?.showGuide()
        default:
            if let path = methodHelpPath(doc) { openHelp(root.appendingPathComponent(path), title: doc.title) }
            else if doc.kind == "analysis" { chiSquareHelp() }
            else { helpLibrary() }
        }
    }
    /// Help and F1 in a workbook: the worksheet's topic. While its columns are being picked, the topic of the analysis that waits for
    /// them, as on Windows (SDApplication.ShowHelp: the operation that is running, else 1040 for a grid).
    func showWorksheetHelp(_ doc: Document) {
        let form = documents.first { $0.id == doc.worksheetRangePick?.formID }
        if let guide = form.flatMap(propensityGuide) { guide.showHelp() }
        else if let form, let path = methodHelpPath(form) { openHelp(root.appendingPathComponent(path), title: form.title) }
        else { helpPane.showTopic("1040") }
    }
    /// Help and F1 in a script window, as Windows's frmScript.HelpTopic: the topic of the result whose script it holds; the
    /// R script window's own topic when the window is empty or its script belongs to no result.
    func showScriptHelp(_ doc: Document) {
        let script = doc.rConsolePane?.sourceText ?? doc.rPane?.editor.string ?? ""
        if !script.isEmpty, let path = methodHelpPath(doc) { openHelp(root.appendingPathComponent(path), title: doc.title) }
        else { helpPane.showTopic("1401") }
    }
    @objc func showAbout() {
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0.2.0"
        NSApp.orderFrontStandardAboutPanel(options: [
            .applicationName: "StatsDirect",
            .applicationIcon: NSImage(contentsOf: root.appendingPathComponent("Brand/statsdirect.png")) ?? NSApp.applicationIconImage!,
            .applicationVersion: "\(version) · macOS",
            .version: "",
            .credits: NSAttributedString(string: "Calculation engine: StatsDirect \(engineVersion)\nEngine revision: \(engineRevision)\nStatsDirect for macOS.", attributes: [.font: NSFont.systemFont(ofSize: 12)])
        ])
    }
    @objc func editCommand(_ sender: NSMenuItem) {
        guard let command = sender.representedObject as? String else { return }
        if let editor = activeGraphEditor, editor.hasKeyboard, ["undo","redo"].contains(command) {
            editor.command(command)
            return
        }
        let fallback = { NSApp.sendAction(NSSelectorFromString(command + ":"), to: nil, from: self) }
        if window.attachedSheet != nil || NSApp.modalWindow != nil { _ = fallback(); return }
        // AI Options, floating tools and every other window in front keep Edit in their own responder chain. An unsupported
        // command must not reach a worksheet, script or AI composer whose main window retains its first responder behind
        // them: a pasted Claude key went into the workbook (Iain, 17 December 2026).
        if let key = NSApp.keyWindow, key !== window {
            _ = key.firstResponder?.tryToPerform(NSSelectorFromString(command + ":"), with: self)
            return
        }
        if calculatorPane.isFocused || helpPane.isFocused || scriptAI.isFocused || worksheetAI?.isFocused == true || active?.findBar?.isFocused == true { _ = fallback(); return }
        if let doc=active, doc.kind=="report", ["copy","cut","paste"].contains(command), window.attachedSheet==nil { reportClipboardCommand(doc, command: command); return }
        if let doc=active, doc.kind=="report", doc.reportEditing, ["undo","redo","selectAll"].contains(command), window.attachedSheet==nil {
            doc.web.evaluateJavaScript("StatsDirectReportEditor.menuCommand(\(jsString(command)))") { handled, error in
                if error != nil || handled as? Bool != true { _ = fallback() }
            }; return
        }
        // The table of a form takes cells copied in Excel with their full values. Every other paste there is the page's own.
        if command == "paste", let doc = active, doc.kind == "operation" || doc.kind == "analysis", excelCopy != nil, let clipboard = worksheetClipboardArguments() {
            doc.web.evaluateJavaScript("(window.statsDirectOperation ?? window.statsDirectChiSquare)?.pasteKeys?.(\(clipboard))") { handled, _ in
                if handled as? Bool != true { _ = fallback() }
            }; return
        }
        guard let doc = active, doc.kind == "grid" else { _ = fallback(); return }
        guard !doc.gridUnavailable else { return }
        let clipboard = command == "paste" ? worksheetClipboardArguments() : nil
        doc.web.evaluateJavaScript("window.statsDirectGrid?.editCommand(\(jsString(command)),\(clipboard ?? "undefined"))") { handled, error in
            if self.active === doc, self.window.isKeyWindow, self.window.attachedSheet == nil, NSApp.modalWindow == nil,
               error != nil || handled as? Bool != true { _ = fallback() }
        }
    }
    @objc func newRTab() {
        makeRScript()
    }
    @objc func newCSharpScript() { makeRScript(language: "CSharp") }
    @objc func newVBScript() { makeRScript(language: "VB") }
    @discardableResult func makeRScript(script: String = "", title: String? = nil, saved: Bool = false, language: String = "R",
                                        allowReportOutput: Bool = false, prepareAIScriptPackages: Bool = false) -> Document {
        if language == "R", InteractiveRConsole.enabled {
            let doc = makeRConsole(script: script, title: title, saved: saved, startInScript: true, allowReportOutput: allowReportOutput)
            doc.rConsolePane?.prepareAIScriptPackages = prepareAIScriptPackages
            // Code an assistant wrote: running it is work of the user's own (the R session's close question).
            doc.rConsolePane?.aiWrittenScript = prepareAIScriptPackages
            return doc
        }
        var number = 1
        while documents.contains(where: { $0.kind == "r" && ($0.title == "R Script \(number)" || $0.title.hasPrefix("R Script \(number): ")) }) { number += 1 }
        let name = "R Script \(number)" + (title.map { ": " + $0 } ?? "")
        let doc = newDocument(kind: "r", title: name)
        let pane = RPane(script: script, saved: saved, allowReportOutput: allowReportOutput); pane.scriptName = name
        pane.prepareAIScriptPackages = prepareAIScriptPackages
        doc.rPane = pane; doc.item.view = pane.view
        if allowReportOutput {
            pane.reportOutput = { [weak self, weak doc, weak pane] parts, generation, revision in
                guard let self, let doc, let pane, self.active === doc else { return }
                await self.addROutputToReport(parts, from: doc, to: self.currentReportDestination) {
                    pane.hasCurrentReportOutput(generation: generation, revision: revision)
                }
            }
        }
        pane.showHelp = { [weak self, weak doc] in if let self, let doc { self.showScriptHelp(doc) } }
        pane.languageChanged = { [weak self, weak doc] language in
            guard let self, let doc else { return }
            let label = language == "CSharp" ? "C#" : language
            self.retitleDocument(doc, doc.title.replacingOccurrences(of: "^(R|C#|VB) Script", with: label + " Script", options: .regularExpression))
        }
        pane.scriptSaved = { [weak self, weak doc] url in
            guard let self, let doc else { return }; self.noteDocumentSaved(doc, at: url)
        }
        pane.runManagedScript = { [weak self, weak doc] code, language in
            guard let self, let doc else { return }; self.runManagedScript(doc, code: code, language: language)
        }
        pane.cancelManagedScript = { [weak self, weak doc] in
            guard let self, let doc, let run = self.documents.first(where: { $0.scriptOwner === doc }), let id = run.analysisJobID else { return }
            run.analysisCancelled = true; self.operationRequest(["action": "cancel", "id": id], doc: run, id: id)
        }
        pane.showAI = { [weak self, weak doc] in if let self, let doc { self.scriptAI.open(doc) } }
        pane.setLanguage(language)
        window.makeFirstResponder(pane.editor)
        return doc
    }
    func openRScriptURL(_ url: URL) {
        do {
            let script = try String(contentsOf: url, encoding: .utf8)
            let language = url.pathExtension.lowercased() == "cs" ? "CSharp" : url.pathExtension.lowercased() == "vb" ? "VB" : "R"
            let doc = makeRScript(script: script, title: url.lastPathComponent, saved: true, language: language)
            doc.rPane?.scriptFileName = url.lastPathComponent
            didOpenDocument(doc, url: url)
            status.stringValue = "Opened " + url.lastPathComponent + ". Choose Run to run the script."
        } catch { showError(error.localizedDescription) }
    }
    @objc func closeTab() {
        if let svg = NSApp.keyWindow?.windowController as? RConsoleSVGWindow { svg.close(); return }
        if let pdf = NSApp.keyWindow?.windowController as? RConsolePDFWindow { pdf.close(); return }
        // Close acts in the window that has the keyboard, so the Index picker, popped-out Help or floating Calculator
        // closes before a pane that keeps focus in the main window behind it.
        if helpPane.isFocused, NSApp.keyWindow !== window { helpPane.closeFocused(); return }
        if calculatorPane.isFocused, NSApp.keyWindow !== window { calculatorPane.hide(); return }
        // Any other window that has the keyboard, AI Options for one, closes as its close button would. Script AI and AI Assist
        // count as focused by the main window's focus alone, so this comes before them: ⌘W in AI Options closed the workbook or
        // AI Assist behind it (Codex QA, 12 December 2026). A sheet has no close button, so ⌘W there only beeps.
        if let key = NSApp.keyWindow, key !== window { key.performClose(nil); return }
        if scriptAI.isFocused { scriptAI.hide(); return }
        if worksheetAI?.isFocused == true { worksheetAI?.hide(); return }
        if calculatorPane.isFocused { calculatorPane.hide(); return }
        if helpPane.isFocused { helpPane.closeFocused(); return }
        guard let doc = active else { return }
        closeDocument(doc)
    }
    func closeDocument(_ doc: Document, sourceRead: Bool = false, tableConfirmed: Bool = false) {
        // The Graphical Model Designer tab asks about its own unsaved diagram.
        if doc.isDiagram { graphicalModels?.requestClose(); return }
        if let guide = propensityGuide(doc) { guide.requestClose(); return }
        if doc.fileBusy { showError("Please wait for the file save to finish."); return }
        // The unsaved-edits check of an R console reads its editor afresh first (reliability audit R1).
        if let pane = doc.rConsolePane, !sourceRead {
            pane.readSource { [weak self] in
                if let self, self.documents.contains(where: { $0 === doc }) { self.closeDocument(doc, sourceRead: true) }
            }
            return
        }
        if doc.gridValuePending && !doc.gridUnavailable {
            finishWorksheetValue(doc) { self.closeDocument(doc) }
            return
        }
        if let id = doc.analysisJobID {
            if doc.kind == "operation" {
                doc.operationClosing = true; doc.analysisCancelled = true
                if !doc.operationStarting { operationRequest(["action": "cancel", "id": id], doc: doc, id: id) }
            } else if doc.kind == "analysis" && doc.gridDirty && !tableConfirmed {
                // Reliability audit D6: an edited table asks first, as an idle one does. Close Table cancels the calculation and the
                // table closes when the engine stops; Cancel leaves both as they were.
                confirmTableClose(doc)
            } else { doc.operationClosing = true; cancelAnalysis(doc) }
            return
        }
        if doc.kind == "report" && doc.reportDirty {
            let alert = NSAlert(); alert.messageText = "Save changes to \(doc.title)?"
            if let file = doc.reportFileURL { alert.informativeText = "Save the report to \(file.lastPathComponent) before closing."; alert.addButton(withTitle: "Save") }
            else { alert.informativeText = "Save this report as HTML to keep its editable contents. PDF and Word exports are separate copies."; alert.addButton(withTitle: "Save…") }
            alert.addButton(withTitle: "Discard Changes"); alert.addButton(withTitle: "Cancel")
            alert.beginSheetModal(for: window) { response in
                if response == .alertFirstButtonReturn { self.saveReport(doc) { if !doc.reportDirty { self.remove(doc) } } }
                else if response == .alertSecondButtonReturn { self.remove(doc) }
            }
        } else if doc.kind == "analysis" && doc.gridDirty {
            if tableConfirmed { remove(doc) } else { confirmTableClose(doc) }
        } else if let pane = doc.rConsolePane, pane.savingSession {
            status.stringValue = "Please wait for the R session to be saved."
        } else if let pane = doc.rConsolePane, pane.hasOwnWork {
            // Asked only for work of the user's own; a console that only ran the script StatsDirect made closes without a question (Windows 5.4.10).
            askToSaveRSession(pane) { proceed in if proceed, self.documents.contains(where: { $0 === doc }) { self.remove(doc) } }
        } else if let pane = doc.rConsolePane, pane.asksAtQuit {
            // Unsaved edits of a script that is not a session (an R file, or a script R has not run) are asked about as they
            // always were; so is closing while a command is still running.
            let alert = NSAlert(); alert.messageText = "Close this R console?"
            if pane.closeQuestion == .script { alert.informativeText = "Unsaved script edits and R variables will be discarded. Save the script first to keep your commands." }
            else { alert.informativeText = "R is still running a command. Closing the console stops it." }
            alert.addButton(withTitle: "Close R Console"); alert.addButton(withTitle: "Cancel")
            alert.beginSheetModal(for: window) { response in if response == .alertFirstButtonReturn { self.remove(doc) } }
        } else if let pane = doc.rPane, pane.hasUnsavedChanges || pane.isRunning {
            let alert = NSAlert(); alert.messageText = pane.language == "R" ? "Close this R session?" : "Close this script?"
            alert.informativeText = pane.language == "R" ? "Unsaved script edits and R variables will be discarded. Any running script will stop." : "Unsaved script edits will be discarded. A running script will be asked to cancel at its next engine checkpoint."
            alert.addButton(withTitle: pane.language == "R" ? "Close R Session" : "Close Script"); alert.addButton(withTitle: "Cancel")
            alert.beginSheetModal(for: window) { response in if response == .alertFirstButtonReturn { self.remove(doc) } }
        } else if doc.canRecoverWorksheet {
            let alert = NSAlert()
            alert.messageText = "Discard recoverable worksheet edits?"
            alert.informativeText = "Choose Cancel to return to the worksheet and recover the edits."
            alert.addButton(withTitle: "Cancel")
            alert.addButton(withTitle: "Discard Changes").hasDestructiveAction = true
            alert.beginSheetModal(for: window) { response in
                if response == .alertSecondButtonReturn && !doc.fileBusy { self.remove(doc) }
            }
        } else if doc.gridUnavailable {
            remove(doc)
        } else if doc.gridDirty {
            let alert = NSAlert()
            alert.messageText = "Save changes to \(doc.title)?"
            alert.informativeText = "Save your worksheet edits before closing this document."
            alert.addButton(withTitle: "Save…")
            alert.addButton(withTitle: "Discard Changes").hasDestructiveAction = true
            alert.addButton(withTitle: "Cancel")
            alert.beginSheetModal(for: window) { response in
                if response == .alertFirstButtonReturn {
                    self.saveWorksheet(doc) { self.closeSavedWorksheet(doc) }
                } else if response == .alertSecondButtonReturn { self.remove(doc) }
            }
        } else { remove(doc) }
    }
    private func confirmTableClose(_ doc: Document) {
        let alert = NSAlert(); alert.messageText = "Close the contingency table?"
        alert.informativeText = "Unsaved counts and labels will be discarded. Use Save Table to keep a CSV copy. Reports remain open."
        alert.addButton(withTitle: "Close Table"); alert.addButton(withTitle: "Cancel")
        // The answer goes through the close routine again, once: a calculation still running is cancelled, and one that finished
        // while the question was open is not.
        alert.beginSheetModal(for: window) { response in
            if response == .alertFirstButtonReturn, self.documents.contains(where: { $0 === doc }) { self.closeDocument(doc, tableConfirmed: true) }
        }
    }
    func closeSavedWorksheet(_ doc: Document) {
        if !doc.gridDirty && !doc.gridValuePending && documents.contains(where: { $0 === doc }) { remove(doc) }
    }
    func remove(_ doc: Document) {
        doc.worksheetRecovery = nil
        for guide in propensityGuides where guide.workbook === doc { guide.workbookClosed() }
        if let pick = doc.worksheetRangePick, let form = documents.first(where: { $0.id == pick.formID }) {
            operationScript(form, "worksheetRangesPicked", ["token": pick.token, "error": "The worksheet was closed."])
        }
        // A page still opening its range picker can answer after this, and would then ask for the closed tab, which ends the app.
        doc.worksheetRangePick = nil
        if doc.kind == "operation" { dismissWorksheetRangePicker(for: doc) }
        if doc.kind == "learn" { retainLearningReplyOnClose(doc) }
        if let id = doc.workbookID { workbookRequest(["action": "close", "id": id]) { _ in } }
        closeFormulaChannel(doc)
        if let id = doc.completedJobID { doc.completedJobID = nil; analysisRequest(["action": "release", "id": id], entry: "statsdirect_operation") { _ in } }
        for id in doc.snapshotIDs { SnapshotStore.shared.forget(id) }; doc.snapshotIDs = []
        doc.web.configuration.userContentController.removeScriptMessageHandler(forName: "statsDirectReport")
        doc.web.configuration.userContentController.removeScriptMessageHandler(forName: "statsDirectGrid")
        doc.web.configuration.userContentController.removeScriptMessageHandler(forName: "statsDirectAnalysis")
        doc.web.configuration.userContentController.removeScriptMessageHandler(forName: "statsDirectOperation")
        doc.web.configuration.userContentController.removeScriptMessageHandler(forName: "statsDirectLearn")
        doc.learningRequestID = nil; doc.learningTask?.cancel(); doc.learningTask = nil
        doc.learningResourceTask?.cancel(); doc.learningResourceTask = nil
        doc.rPane?.close()
        doc.rConsolePane?.shutdown()
        doc.web.stopLoading(); documents.removeAll { $0 === doc }
        scriptAI.documentClosed(doc)
        worksheetAI?.documentClosed(doc)
        // Closing the tab in front returns to the tab that was in front before it, in order of use and for every kind of
        // tab (Windows 5.4.17). An NSTabView left to itself chooses by position. The earlier tab is chosen first, so the
        // tab view never makes a choice of its own that would bring some other tab forward for a moment.
        recentTabs.removeAll { $0 === doc.item }
        if tabs.selectedTabViewItem === doc.item, let earlier = recentTabs.first(where: { tabs.tabViewItems.contains($0) }) {
            tabs.selectTabViewItem(earlier)
        }
        tabs.removeTabViewItem(doc.item)
        graphicalModels?.workbooksChanged()
        updateWindowMenu(); status.stringValue = openDocuments
    }
    private var openDocuments: String { documents.count == 1 ? "1 open document" : "\(documents.count) open documents" }
    @objc func back() { helpPane.back() }
    @objc func forward() { helpPane.forward() }
    /// File ▸ Open… opens documents whatever tab is in front, as on Windows. A diagram file is opened with the Graphical
    /// models tab's own Open JSON button.
    @objc func openFile() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = (Self.excelExtensions + ["csv", "tsv", "rds", "rdata", "rda", "r", "cs", "vb", "html", "htm", "rtf", "txt", "ipynb", "sdw", "json", RSessionFormat.fileExtension]).compactMap { UTType(filenameExtension: $0) }
        panel.allowsMultipleSelection = true; panel.canChooseDirectories = false
        panel.message = "Open Excel, CSV or R data, a script, an HTML or legacy RTF report, a StatsDirect Jupyter notebook, an R session or a causal diagram."
        panel.beginSheetModal(for: window) { response in
            guard response == .OK else { return }
            self.openDocumentURLs(panel.urls)
        }
    }
    func endRun() { running = false }
    func number(_ value: Double, places: Int = 6) -> String {
        if !value.isFinite { return "—" }
        if value != 0 && abs(value) < pow(10, -Double(places)) { return String(format: "%.4g", value) }
        return String(format: "%.*f", places, value).replacingOccurrences(of: "\\.?0+$", with: "", options: .regularExpression)
    }
    func page(_ title: String, _ body: String, bodyClass: String = "", additionalCSS: String = "") -> String {
        let css = (try? String(contentsOf: root.appendingPathComponent("workspace.css"), encoding: .utf8)) ?? ""
        return "<!doctype html><html lang='en'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'><title>\(htmlEscape(title))</title><style>\(css)\n\(additionalCSS)</style></head><body class='\(htmlEscape(bodyClass))'>\(body)</body></html>"
    }
    @objc func printPage() {
        if let svg = NSApp.keyWindow?.windowController as? RConsoleSVGWindow { svg.printSVG(); return }
        if let pdf = NSApp.keyWindow?.windowController as? RConsolePDFWindow { pdf.printPDF(); return }
        if helpPane.isFocused { helpPane.printHelp(); return }
        guard let doc = active else { return }
        if doc.kind == "grid" { worksheetPrintPreview(doc); return }
        if doc.rPane != nil || doc.rConsolePane != nil || doc.kind == "analysis" || doc.isDiagram {
            Task { @MainActor in
                do {
                    let html = try await self.documentPrintHTML(doc)
                    let printable = try await DocumentPrintView.load(html: html, title: self.printTitle(doc))
                    printable.print(in: self.window)
                } catch { self.showError("The document could not be printed: " + self.javaScriptMessage(error)) }
            }
            return
        }
        // The step in view: the page's own print layout leaves its step bar and buttons out.
        if let guide = propensityGuide(doc), !guide.canPrint { return }
        doc.web.pagePrintOperation(title: doc.title).runModal(for: window, delegate: nil, didRun: nil, contextInfo: nil)
    }
    /// Save As always asks where: for a report with the format choice (HTML, or a Word or PDF copy), for anything else as Save does.
    @objc func saveDocumentAs() {
        if let editor = activeGraphEditor { editor.command("saveAs"); return }
        if let svg = NSApp.keyWindow?.windowController as? RConsoleSVGWindow { svg.saveSVG(); return }
        if let pdf = NSApp.keyWindow?.windowController as? RConsolePDFWindow { pdf.savePDF(); return }
        if let doc = active, doc.kind == "report" { saveReportAs(doc); return }
        if let pane = active?.rConsolePane, pane.sessionFileURL != nil { pane.saveSession(as: true); return }
        saveDocument()
    }
    @objc func saveDocument() {
        if let editor = activeGraphEditor { editor.command("save"); return }
        if let svg = NSApp.keyWindow?.windowController as? RConsoleSVGWindow { svg.saveSVG(); return }
        if let pdf = NSApp.keyWindow?.windowController as? RConsolePDFWindow { pdf.savePDF(); return }
        // A console that shows a session file saves the session; one that shows an R file, or none, saves its script (Windows 5.4.10).
        if let pane = active?.rConsolePane { if pane.sessionFileURL != nil { pane.saveSession(as: false) } else { pane.saveScript() }; return }
        if let pane = active?.rPane { pane.saveScript(); return }
        guard let doc = active else { return }
        if doc.kind == "learn" { doc.web.evaluateJavaScript("window.statsDirectLearn?.exportRecord()"); return }
        if doc.kind == "grid" {
            if window.attachedSheet == nil && NSApp.modalWindow == nil { saveWorksheet(doc) }
            return
        }
        if doc.kind == "analysis" { saveAnalysisTable(doc); return }
        if doc.kind == "report" { saveReport(doc); return }
        let panel = NSSavePanel(); panel.allowedContentTypes = [.pdf]; panel.nameFieldStringValue = "\(doc.title).pdf"
        panel.beginSheetModal(for: window) { response in
            if response == .OK, let url = panel.url {
                let chosen = ChosenName(url)   // what the PDF may replace, as its name is chosen (Windows 5.4.8)
                doc.web.createPDF { result in
                    do { try FileReplacement.write(try result.get(), to: url, chosen: chosen); self.status.stringValue = "Saved \(url.lastPathComponent). Use Print for paginated output." }
                    catch { self.showError(error.localizedDescription) }
                }
            }
        }
    }
    func showError(_ message: String, worksheetReadFor doc: Document? = nil) {
        status.stringValue = message
        let alert = NSAlert(); alert.messageText = "StatsDirect"; alert.informativeText = message
        doc?.gridReadErrorPanel = alert.window
        alert.beginSheetModal(for: window)
    }
    func document(for web: WKWebView) -> Document? { documents.first { $0.web === web } ?? restoringGrids.first { $0.web === web } }
    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) { if let doc = document(for:webView), !doc.learningNeedsRecovery, (error as NSError).code != NSURLErrorCancelled { showError(error.localizedDescription) } }
    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) { if let doc = document(for:webView), !doc.learningNeedsRecovery, (error as NSError).code != NSURLErrorCancelled { showError(error.localizedDescription) } }
    func webView(_ webView: WKWebView, decidePolicyFor action: WKNavigationAction, decisionHandler: @escaping (WKNavigationActionPolicy) -> Void) {
        guard let url = action.request.url, let doc = document(for: webView) else { decisionHandler(.cancel); return }
        guard !doc.gridUnavailable else { decisionHandler(.cancel); return }
        // An open worksheet is a document, including when a link is dropped on
        // its WebKit view. Loading another page here would discard its edits.
        if doc.kind == "grid", doc.gridPageReady, action.targetFrame?.isMainFrame == true {
            if action.navigationType == .linkActivated, url.isFileURL,
               url.resolvingSymlinksInPath().path.hasPrefix(root.appendingPathComponent("Help").resolvingSymlinksInPath().path + "/") {
                openHelp(url, title: url.deletingPathExtension().lastPathComponent)
            }
            decisionHandler(.cancel)
            return
        }
        // Live document state belongs to its renderer. App-controlled fresh loads
        // still work, but browser history and reload must not replace that state.
        if doc.kind != "help", action.targetFrame?.isMainFrame != false,
           action.navigationType == .reload || action.navigationType == .backForward {
            decisionHandler(.cancel)
            return
        }
        if url.isFileURL {
            let path = url.resolvingSymlinksInPath().path
            let base = doc.access.resolvingSymlinksInPath().path
            guard path == base || path.hasPrefix(base + "/") else { decisionHandler(.cancel); return }
            if doc.kind != "help" && path.hasPrefix(root.appendingPathComponent("Help").path + "/") {
                decisionHandler(.cancel)
                openHelp(url, title: url.deletingPathExtension().lastPathComponent.replacingOccurrences(of:"_",with:" "))
            } else { decisionHandler(.allow) }
        } else if url.scheme == "about" { decisionHandler(.allow) }
        else {
            if action.navigationType == .linkActivated && ["https","http","mailto"].contains(url.scheme ?? "") { NSWorkspace.shared.open(url) }
            decisionHandler(.cancel)
        }
    }
    func webView(_ webView: WKWebView, createWebViewWith configuration: WKWebViewConfiguration, for action: WKNavigationAction, windowFeatures: WKWindowFeatures) -> WKWebView? {
        if let url = action.request.url, url.isFileURL { openHelp(url, title: url.deletingPathExtension().lastPathComponent) }
        return nil
    }
    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        guard let doc = document(for: webView) else { return }
        if let id = doc.scrollToResultID {
            doc.scrollToResultID = nil
            webView.evaluateJavaScript("StatsDirectReportEditor.reveal(\(jsString(id)))")
        }
        if doc.kind == "help", webView.url?.lastPathComponent != "help-index.html" {
            webView.evaluateJavaScript("document.querySelector('h1')?.textContent?.trim() || document.title") { value, _ in
                if let name = value as? String, !name.isEmpty {
                    doc.title = "Help · \(name)"; doc.item.label = doc.title; self.updateWindowMenu()
                    if self.active === doc { self.window.title = "\(doc.title) · StatsDirect" }
                }
            }
        }
    }
    func windowShouldClose(_ sender: NSWindow) -> Bool {
        if reviewRSessions(then: { [weak self] in self?.window.performClose(nil) }) { return false }
        let allowed = approveApplicationClose()
        if !allowed { endRSessionReview() }
        closeApproved = allowed
        if allowed {
            // Discard has already been confirmed. Do not leave an editable
            // window behind once the document host has shut down.
            graphicalModels?.shutdown()
            stopUpdateHost()
            helpPane.shutdown(); calculatorPane.shutdown(); scriptAI.shutdown()
        }
        return allowed
    }
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        if consoleQuitPending { return .terminateLater }
        // Each R console with work of the user's own is asked about first, in tab order; the quit resumes when all are settled.
        if reviewRSessions(then: { NSApp.terminate(nil) }) { return .terminateCancel }
        guard approveApplicationClose() else { endRSessionReview(); cancelStagedUpdate(); return .terminateCancel }
        stopUpdateHost()
        if prepareConsoleTermination(completion: { sender.reply(toApplicationShouldTerminate: true) }) {
            consoleQuitPending = true
            return .terminateLater
        }
        return .terminateNow
    }
    /// Stop every console before allowing the host process to exit. Tab close
    /// and Restart use the same bounded retirement without blocking the UI.
    @discardableResult func prepareConsoleTermination(completion: @escaping @MainActor () -> Void) -> Bool {
        for doc in documents { doc.rConsolePane?.shutdown() }
        guard RConsoleSession.hasPendingShutdowns else { return false }
        // AppKit runs a modal loop after terminateLater. A new Swift Task on
        // the main actor cannot make progress there; use its modal-safe callback.
        RConsoleSession.whenShutdownComplete(completion)
        return true
    }
    private func approveApplicationClose() -> Bool {
        if documents.contains(where: { $0.fileBusy }) { showError("Please wait for the file save to finish."); return false }
        if running { showError("Please wait for the running analysis to finish, or cancel it from its form."); return false }
        if closeApproved { return true }
        if graphicalModels?.allowsDiscard() == false { return false }
        if documents.contains(where: { $0.rConsolePane?.asksAtQuit == true || $0.rPane?.hasUnsavedChanges == true || $0.rPane?.isRunning == true || $0.canRecoverWorksheet || (!$0.gridUnavailable && ($0.gridDirty || $0.gridValuePending)) || $0.reportDirty || $0.analysisJobID != nil }) {
            let alert = NSAlert(); alert.messageText = "Quit with unsaved work?"
            alert.informativeText = "Unsaved report, worksheet and R script edits will be lost. Open analyses and R sessions will stop."
            alert.addButton(withTitle: "Cancel")
            alert.addButton(withTitle: "Quit and Discard").hasDestructiveAction = true
            if alert.runModal() != .alertSecondButtonReturn { return false }
        }
        return true
    }
    func applicationWillTerminate(_ notification: Notification) {
        helpPane.shutdown()
        calculatorPane.shutdown()
        scriptAI.shutdown()
        worksheetAI?.shutdown()
        if let helpKeyMonitor { NSEvent.removeMonitor(helpKeyMonitor) }
        RInstaller.shared.shutdown()
        aiService.shutdown()
        chatGPTTutor.runtime?.shutdown()
        chatGPTTutor.shutdown()
        for doc in documents { doc.rPane?.close(); doc.rConsolePane?.shutdown() }
        // Leftovers of R sessions that have ended without removing them (rule 6.2); a running R keeps its own. This
        // StatsDirect's consoles have already removed their private folders while Quit waited for them.
        RExternalScript.removeLeftovers(in: externalRSessionRoots)
        RExternalScript.removeStaleTemporaries(in: RExternalScript.scriptsFolder)
        RConsoleSession.removeLeftoverPrivateFolders()
        // This StatsDirect's own R session folders, and those of any StatsDirect that ended without removing its own.
        RSessionFolders.removeLeftovers(RSessionFolders.sessionPrefix, this: .current)
        RSessionFolders.removeLeftovers(RSessionFolders.dataPrefix, this: .current)
        closeOpenWorkbooks()
        SnapshotStore.shared.shutdown()
        launchStagedUpdate()
    }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
}
MainActor.assumeIsolated {
    guard !UpdateInstaller.runIfRequested() else { return }
    let app = NSApplication.shared; app.setActivationPolicy(.regular)
    let delegate = Viewer(); delegate.keepsWindowPlace = true; app.delegate = delegate; app.run()
}
