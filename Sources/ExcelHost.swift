import Cocoa
import WebKit
import UniformTypeIdentifiers

private typealias WorkbookFunction = @convention(c) (UnsafePointer<CChar>?) -> UnsafeMutablePointer<CChar>?
private typealias CopiedCellsFunction = @convention(c) (UnsafeRawPointer?, Int) -> UnsafeMutablePointer<CChar>?
private typealias WorkbookFreeFunction = @convention(c) (UnsafeMutablePointer<CChar>?) -> Void
private let workbookQueue = DispatchQueue(label: "StatsDirect.Excel", qos: .userInitiated)

extension Viewer {
    static let excelExtensions = ["xlsx", "xls", "xlsb", "xlsm", "xlt", "xltx", "xltm"]
    private func workbookFunctions() throws -> (invoke: WorkbookFunction, free: WorkbookFreeFunction) {
        if libraryHandle == nil {
            libraryHandle = dlopen(Bundle.main.bundleURL.appendingPathComponent("Contents/Frameworks/StatsDirectEngine.dylib").path, RTLD_NOW | RTLD_LOCAL)
        }
        guard let handle = libraryHandle, let invokeSymbol = dlsym(handle, "statsdirect_workbook"), let freeSymbol = dlsym(handle, "statsdirect_workbook_free") else {
            throw NSError(domain: "StatsDirect.Excel", code: 1, userInfo: [NSLocalizedDescriptionKey: "The Excel component could not be loaded. Rebuild the viewer."])
        }
        return (unsafeBitCast(invokeSymbol, to: WorkbookFunction.self), unsafeBitCast(freeSymbol, to: WorkbookFreeFunction.self))
    }
    nonisolated private static func answer(_ free: WorkbookFreeFunction, _ ask: () -> UnsafeMutablePointer<CChar>?) throws -> String {
        guard let pointer = ask() else { throw NSError(domain: "StatsDirect.Excel", code: 2, userInfo: [NSLocalizedDescriptionKey: "The Excel component could not start."]) }
        defer { free(pointer) }
        return String(cString: pointer)
    }
    /// What the clipboard has of cells copied in Excel: the cells themselves, or only what Excel showed of them once the workbook is closed, as text
    /// and as a table in RTF. Nil for every other copy, and for text that was copied in Excel while a cell was edited.
    enum ExcelCopy { case cells, shown }
    private static let excelCells = NSPasteboard.PasteboardType("com.microsoft.Embed-Source")
    var excelCopy: ExcelCopy? {
        let board = worksheetPasteboard
        if board.availableType(from: [Self.excelCells]) != nil {
            return board.data(forType: .init("com.microsoft.appbundleid")).map { String(decoding: $0, as: UTF8.self).hasPrefix("com.microsoft.Excel") } == true ? .cells : nil
        }
        guard board.availableType(from: [.html]) == nil, let table = board.data(forType: .rtf) else { return nil }
        return table.prefix(65_536).range(of: Data("\\trowd \\trgaph30\\trleft-30".utf8)) != nil ? .shown : nil
    }
    /// Cells copied in Excel, for the page beside their text: `{"excel":…}` with the cells, or with null where they cannot be had, and nil for a copy
    /// that was not made in Excel. The text has only what Excel shows, 3.14 for 3.14159. Excel gives its own cells when they are asked for, in the user's
    /// whole workbook. The engine reads the copied range alone, in memory (FullEngine/WorkbookClipboard.cs), and the page uses it where it agrees with
    /// the text (Grid/excel-clipboard.mjs). All of this belongs to the user's Paste command, so it ends before the command does.
    func excelCellsOnClipboard() -> String? {
        guard let kind = excelCopy else { return nil }
        guard kind == .cells else { return "{\"excel\":null,\"closed\":true}" }
        let unavailable = "{\"excel\":null}", version = worksheetPasteboard.changeCount
        guard let copy = worksheetPasteboard.data(forType: Self.excelCells), worksheetPasteboard.changeCount == version,
              let functions = try? workbookFunctions(), let symbol = dlsym(libraryHandle, "statsdirect_workbook_copied_cells") else { return unavailable }
        let read = unsafeBitCast(symbol, to: CopiedCellsFunction.self)
        let answer = try? Self.answer(functions.free) { copy.withUnsafeBytes { read($0.baseAddress, $0.count) } }
        guard let answer, !answer.hasPrefix("{\"error\"") else { return unavailable }
        return "{\"excel\":\(answer)}"
    }
    // Runs on the serial workbook queue; uses only the supplied entry points and JSON,
    // never Viewer's main-actor state. Resolve the library functions on the main actor first.
    nonisolated private static func call(_ functions: (invoke: WorkbookFunction, free: WorkbookFreeFunction), _ json: String) throws -> [String: Any] {
        let response = try answer(functions.free) { json.withCString { functions.invoke($0) } }
        guard let object = try JSONSerialization.jsonObject(with: Data(response.utf8)) as? [String: Any] else { throw CocoaError(.fileReadCorruptFile) }
        if let message = object["error"] as? String {
            throw NSError(domain: "StatsDirect.Excel", code: 3, userInfo: [NSLocalizedDescriptionKey: message, "workbookErrorCode": object["code"] as? String ?? ""])
        }
        return object
    }
    func workbookRequest(_ request: [String: Any], completion: @escaping (Result<[String: Any], Error>) -> Void) {
        do {
            let data = try JSONSerialization.checkedData(withJSONObject: request)
            let json = String(decoding: data, as: UTF8.self)
            let functions = try workbookFunctions()
            workbookQueue.async {
                let result = Result { try Viewer.call(functions, json) }
                DispatchQueue.main.async { completion(result) }
            }
        } catch { completion(.failure(error)) }
    }
    // Validate against the immutable source package before committing a structural grid edit.
    // The grid token also checks every sheet's revision, so edits made during the check
    // cannot be overwritten by the result of an earlier analysis.
    func writeAnalysisFrames(_ request: [String: Any], to doc: Document, completion: @escaping @MainActor (Result<Any, Error>) -> Void) {
        doc.web.callAsyncJavaScript("return window.statsDirectGrid.prepareWriteFrames(request)", arguments: ["request": request], in: nil, in: .page) { prepared in
            guard case .success(let value) = prepared, let info = value as? [String: Any], let token = info["token"] as? String else {
                if case .failure(let error) = prepared { completion(.failure(error)) }
                else { completion(.failure(CocoaError(.fileReadCorruptFile))) }
                return
            }
            @MainActor func commit() {
                guard self.documents.contains(where: { $0 === doc }) else { completion(.failure(CocoaError(.userCancelled))); return }
                doc.web.callAsyncJavaScript("return window.statsDirectGrid.writeFrames(request)", arguments: ["request": ["token": token]], in: nil, in: .page) { result in completion(result) }
            }
            if info["validate"] as? Bool == true {
                guard let id = doc.workbookID else { completion(.failure(CocoaError(.fileReadNoSuchFile))); return }
                self.status.stringValue = "Checking worksheet column insertion…"
                var request: [String: Any] = ["action": "validateInserts", "id": id, "inserts": info["inserts"] ?? []]
                request["worksheetEdits"] = info["worksheetEdits"]
                self.workbookRequest(request) { result in
                    switch result {
                    case .success: commit()
                    case .failure(let error):
                        doc.web.callAsyncJavaScript("window.statsDirectGrid.cancelWriteFrames(token)", arguments: ["token": token], in: nil, in: .page) { _ in completion(.failure(error)) }
                    }
                }
            } else { commit() }
        }
    }
    // At quit: the engine deletes its private copy of each open workbook. Waits for the queue
    // so a save in progress finishes first.
    func closeOpenWorkbooks() {
        let ids = documents.compactMap { $0.workbookID }
        guard !ids.isEmpty, let functions = try? workbookFunctions() else { return }
        workbookQueue.sync {
            for id in ids { _ = try? Viewer.call(functions, "{\"action\":\"close\",\"id\":\"\(id)\"}") }
        }
    }
    @objc func openExcel() {
        let panel = NSOpenPanel(); panel.allowedContentTypes = Self.excelExtensions.compactMap { UTType(filenameExtension: $0) }
        panel.allowsMultipleSelection = false; panel.canChooseDirectories = false
        panel.beginSheetModal(for: window) { response in
            if response == .OK, let url = panel.url { self.openExcelURL(url) }
        }
    }
    @objc func openExampleWorkbook() {
        let url = root.appendingPathComponent("Examples/test.xlsx")
        guard let contents = DistributedExample.verifiedContents(url) else { openExcelURL(url); return }
        // The engine opens on its worker queue. Give it exactly the bytes we checked, even if the bundle file changes.
        let folder = SnapshotStore.shared.directory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        let verifiedCopy = folder.appendingPathComponent(url.lastPathComponent)
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false,
                                                    attributes: [.posixPermissions: 0o700])
            try contents.write(to: verifiedCopy)
            openExcelURL(url, password: nil, verifiedCopy: verifiedCopy)
        } catch {
            try? FileManager.default.removeItem(at: folder)
            openExcelURL(url)
        }
    }
    func openExcelURL(_ url: URL, password: String? = nil) {
        openExcelURL(url, password: password, verifiedCopy: nil)
    }
    private func openExcelURL(_ url: URL, password: String?, verifiedCopy: URL?) {
        status.stringValue = "Opening \(url.lastPathComponent)…"
        let source = url.resolvingSymlinksInPath()
        // The engine writes each sheet's cells to a typed snapshot file; the grid fetches them by id.
        var request: [String: Any] = ["action": "open", "path": (verifiedCopy ?? source).path, "snapshot": SnapshotStore.shared.directory.path,
                                      "region": WorksheetRegion.formulas()]
        if let password { request["password"] = password }
        workbookRequest(request) { result in
            defer {
                if let verifiedCopy { try? FileManager.default.removeItem(at: verifiedCopy.deletingLastPathComponent()) }
            }
            switch result {
            case .failure(let error):
                if (error as NSError).userInfo["workbookErrorCode"] as? String == "workbookPassword" {
                    self.askWorkbookPassword(url, retry: password != nil)
                } else { self.status.stringValue = "Excel import failed"; self.showError(error.localizedDescription) }
            case .success(var workbook):
                let doc = self.newDocument(kind: "grid", title: url.lastPathComponent, url: self.root.appendingPathComponent("Grid/index.html"), openedFileURL: url)
                doc.workbookID = workbook["id"] as? String
                doc.workbookName = url.lastPathComponent
                doc.workbookSourceURL = source
                doc.workbookDataCopy = workbook["dataCopy"] as? Bool == true
                doc.hasGraphicalModels = workbook["graphicalModels"] is [String:Any]
                doc.graphicalModelsWarning = workbook["graphicalModelsWarning"] as? String
                self.stageSnapshots(in: &workbook, for: doc)
                doc.pendingWorkbook = workbook
                if verifiedCopy != nil, !doc.workbookDataCopy,
                   let sheets = workbook["sheets"] as? [[String: Any]], !sheets.isEmpty {
                    let names = sheets.compactMap { $0["name"] as? String }
                    if names.count == sheets.count { doc.distributedExampleSheetNames = names }
                }
                self.status.stringValue = "Opened \(url.lastPathComponent)"
            }
        }
    }
    func askWorkbookPassword(_ url: URL, retry: Bool) {
        let alert = NSAlert()
        alert.messageText = retry ? "The workbook password was not accepted" : "Enter the workbook password"
        alert.informativeText = "\(url.lastPathComponent) needs its opening password. The password is used only to open this file and is not saved."
        alert.addButton(withTitle: "Open"); alert.addButton(withTitle: "Cancel")
        let field = NSSecureTextField(frame: NSRect(x: 0, y: 0, width: 320, height: 24))
        field.placeholderString = "Workbook password"
        field.setAccessibilityLabel("Workbook password")
        alert.accessoryView = field
        alert.window.initialFirstResponder = field
        status.stringValue = "Waiting for workbook password"
        alert.beginSheetModal(for: window) { response in
            let password = field.stringValue
            field.stringValue = ""
            if response == .alertFirstButtonReturn { self.openExcelURL(url, password: password) }
            else { self.status.stringValue = "Opening cancelled" }
        }
    }
    // Values-only exports must never replace the source, including a selected filesystem alias.
    func isImportedWorkbookSource(_ url: URL, document: Document) -> Bool {
        guard document.workbookDataCopy, let source = document.workbookSourceURL else { return false }
        return WorksheetSave.sameFile(source, url)
    }
    // Sheets whose cells sit in a snapshot file (written by the engine or by R import) are
    // registered with the snapshot store, which serves them to the grid by id and deletes
    // them once the document has loaded or closes.
    func stageSnapshots(in workbook: inout [String: Any], for doc: Document) {
        workbook["sheets"] = (workbook["sheets"] as? [[String: Any]] ?? []).map { sheet -> [String: Any] in
            var sheet = sheet
            if let path = sheet["snapshot"] as? String {
                let id = SnapshotStore.shared.register(URL(fileURLWithPath: path)); doc.snapshotIDs.append(id)
                sheet["snapshot"] = SnapshotStore.shared.url(for: id)
            }
            return sheet
        }
    }
    func loadPendingWorkbook(_ doc: Document) {
        guard var workbook = doc.pendingWorkbook else { return }
        if doc.recoveryParent == nil {
            let sheets = workbook["sheets"] as? [[String: Any]] ?? []
            let fresh = doc.workbookID == nil && doc.openedFileURL == nil && sheets.count == 1 &&
                (sheets.first?["cells"] as? [Any])?.isEmpty == true && doc.snapshotIDs.isEmpty
            let backed = doc.workbookID != nil && !doc.workbookDataCopy && !sheets.isEmpty && sheets.count == doc.snapshotIDs.count
            if (fresh || backed) && doc.gridVersion == 0 && !doc.gridDirty && doc.rDataFormat == nil && doc.csvSaveName == nil {
                doc.worksheetRecovery = WorksheetRecovery(workbook)
                SnapshotStore.shared.capture(doc)
            }
        }
        workbook["recoveryToken"] = doc.worksheetRecovery?.token
        doc.web.callAsyncJavaScript("return window.statsDirectGrid.loadWorkbook(data)", arguments: ["data": workbook], in: nil, in: .page) { result in
            guard self.documents.contains(where: { $0 === doc }) || self.restoringGrids.contains(where: { $0 === doc }) else { return }
            for id in doc.snapshotIDs { SnapshotStore.shared.forget(id) }; doc.snapshotIDs = []
            if doc.recoveryParent != nil { self.finishWorksheetRecovery(doc, result: result); return }
            guard !doc.gridUnavailable else { return }
            switch result {
            case .failure(let error):
                doc.worksheetRecovery = nil
                self.showError("The worksheet could not be displayed: " + self.javaScriptMessage(error))
            case .success:
                doc.pendingWorkbook = nil
                doc.aiWorksheet = nil
                self.worksheetAI?.exampleWorkbookOpened(doc)
                self.worksheetAI?.refreshWorksheetState(doc)
                self.didOpenDocument(doc)
                if let warning = doc.graphicalModelsWarning { self.gridStatus(doc, warning) }
                if doc.hasGraphicalModels && self.active === doc {
                    // A workbook that holds a diagram opens with the Graphical Model Designer tab behind it.
                    if self.graphicalModels == nil {
                        self.graphicalModels = GraphicalModelsEditor(viewer: self)
                        self.graphicalModels?.show(focus: false)
                    }
                    else { self.graphicalModels?.openWorkbook(doc) }
                } else { self.graphicalModels?.workbooksChanged() }
            }
        }
    }
    func javaScriptMessage(_ error: Error) -> String {
        (error as NSError).userInfo["WKJavaScriptExceptionMessage"] as? String ?? error.localizedDescription
    }
    @objc func saveActiveExcel() { if let doc = active, doc.kind == "grid" { saveExcel(doc) } }
    @objc func exportActiveCSV() { if let doc = active, doc.kind == "grid" { saveGrid(doc) } }
    func saveExcel(_ doc: Document, onSaved: (() -> Void)? = nil) {
        guard !doc.gridUnavailable, !doc.fileBusy else { return }
        let panel = worksheetSavePanel(for: doc); panel.allowedContentTypes = [UTType(filenameExtension: "xlsx")!]
        let stem = (doc.workbookName as NSString).deletingPathExtension
        panel.nameFieldStringValue = stem + (doc.workbookDataCopy ? "-data.xlsx" : "-edited.xlsx")
        if doc.rDataFormat != nil {
            panel.message = "Excel keeps the worksheet layout and all rows. R row names, factor levels and other R attributes may be lost. Your original R file is unchanged."
        } else if doc.csvSaveName != nil {
            panel.message = "Save as Excel to keep all worksheets, formulas, hidden rows and formatting. The original text file is unchanged."
        }
        if doc.workbookDataCopy { panel.message = "Save the imported values as a new workbook. The original keeps its formulas, formatting, macros and any password protection." }
        panel.beginSheetModal(for: window) { response in
            guard response == .OK, let url = panel.url, !doc.gridUnavailable else { return }
            guard !self.isImportedWorkbookSource(url, document: doc) else {
                self.showError("Choose a new filename to keep the original workbook intact.")
                return
            }
            self.saveExcel(doc, to: url, onSaved: onSaved)
        }
    }
    /// Writes every worksheet to the file through the engine. The saved file is then the grid's own: the Document and the grid take
    /// its name and path, so a later analysis records that file (as a Windows run records the grid's saved path), and a record's
    /// pointers are read back from it when the grid is closed.
    func saveExcel(_ doc: Document, to url: URL, chosen: ChosenName? = nil, onSaved: (() -> Void)? = nil) {
        guard !doc.gridUnavailable, !doc.fileBusy else { return }
        // What the workbook may replace is settled now, as its name is accepted, and sent to the engine as "existing" and "chosen"
        // (pull request 77's second review; Windows 5.4.8): a name that was free is only ever added, and a file is replaced only
        // while it is the version that was there.
        let chosen = chosen ?? ChosenName(url)
        guard !doc.recoveredCopy || !chosen.taken else {
            showError("Save the recovered workbook under a new name first. The existing file has been kept.")
            return
        }
        if doc.gridValuePending { finishWorksheetValue(doc) { self.saveExcel(doc, to: url, chosen: chosen, onSaved: onSaved) }; return }
        // The diagrams that an earlier version saved in the workbook are kept as they were: the editor writes none (Windows 5.4.17).
        writeExcel(doc, to:url, chosen:chosen, onSaved:onSaved)
    }

    private func writeExcel(_ doc: Document, to url: URL, chosen: ChosenName, onSaved: (() -> Void)?) {
        guard !doc.gridUnavailable, !doc.gridValuePending, !doc.fileBusy else { return }
        let version = doc.gridVersion
        doc.fileBusy = true
        // The grid stores a typed snapshot of the cells to write; the engine reads it by path.
        doc.web.callAsyncJavaScript("return window.statsDirectGrid.excelSnapshot(false, outputName)", arguments: ["outputName": url.lastPathComponent], in: nil, in: .page) { result in
            guard !self.discardUnavailableWorksheetSave(doc, snapshot: try? result.get()) else { return }
            guard case .success(let value) = result, let info = value as? [String: Any], let snapshotID = info["id"] as? String, let file = SnapshotStore.shared.file(for: snapshotID) else {
                doc.fileBusy = false
                if case .failure(let error) = result { self.showError("The workbook could not be read from the grid. " + self.javaScriptMessage(error), worksheetReadFor: doc) }
                else { self.showError("The workbook could not be read from the grid.", worksheetReadFor: doc) }
                return
            }
            var request: [String: Any] = ["action": "save", "path": url.path, "snapshot": file.path, "existing": chosen.taken]
            if let version = chosen.engineRequest { request["chosen"] = version }
            if let id = doc.workbookID { request["id"] = id }
            if let inserts = info["inserts"] as? [[String: Any]], !inserts.isEmpty { request["inserts"] = inserts }
            request["worksheetEdits"] = info["worksheetEdits"]
            // The formula results the grid holds (Grid/engine-calculation.mjs, holdsForSave): the writer marks them, so the hold outlasts the save.
            request["holds"] = info["holds"]
            // The first IRR of several ranges as the cells stand (severalRates there): the answer names it, if the file itself does not show one.
            request["severalRates"] = info["severalRates"]
            if let models = info["graphicalModels"] as? [String:Any], let anchors = info["graphicalAnchors"] as? [String:Any] {
                request["graphicalModels"] = models
                request["graphicalAnchors"] = anchors
            } else if doc.hasGraphicalModels {
                SnapshotStore.shared.forget(snapshotID)
                doc.fileBusy = false
                self.gridStatus(doc, "Workbook not saved. The diagrams could not be read safely.")
                return
            }
            self.gridStatus(doc, "Saving Excel workbook…")
            self.workbookRequest(request) { result in
                SnapshotStore.shared.forget(snapshotID)
                doc.fileBusy = false
                switch result {
                case .failure(let error): self.gridStatus(doc, "Excel save failed"); self.showError(error.localizedDescription)
                case .success(let saved):
                    if version == doc.gridVersion { doc.gridDirty = false }
                    guard self.documents.contains(where: { $0 === doc }) else { return }
                    doc.recoveredCopy = false
                    doc.csvSaveName = nil
                    doc.rDataFormat = nil
                    doc.workbookName = url.lastPathComponent; doc.workbookSourceURL = url.resolvingSymlinksInPath(); doc.workbookDataCopy = false
                    self.noteRecentDocument(url); self.noteDocumentSaved(doc, at: url)
                    doc.web.evaluateJavaScript("window.statsDirectGrid?.renameWorkbook?.(\(self.jsString(doc.workbookName)))")
                    self.graphicalModels?.workbooksChanged()
                    let missing = saved["uncachedFormulas"] as? Int ?? 0
                    var note = "Saved all worksheets to " + url.lastPathComponent
                    if missing > 0 { note += ". Excel calculates \(missing == 1 ? "one formula" : "\(missing) formulas") when it opens the file." }
                    // A formula that came with the file, or one whose range has become several (FullEngine/WorkbookTabs.cs, SeveralRates).
                    if let cell = saved["severalRates"] as? String {
                        note += missing > 0 ? " " : ". "
                        note += "Excel for Mac may close when it opens this workbook, because of the IRR of several ranges in \(cell). Excel for Windows opens it."
                    }
                    self.gridStatus(doc, note)
                    self.status.stringValue = "Saved " + url.lastPathComponent   // replaces the reason an earlier save failed
                    onSaved?()
                }
            }
        }
    }
}
