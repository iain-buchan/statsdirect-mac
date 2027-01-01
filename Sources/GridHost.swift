import Cocoa
import WebKit
import UniformTypeIdentifiers

extension Viewer: WKScriptMessageHandler {
    @objc func searchWorksheetCommands() {
        guard let doc=active,doc.kind=="grid",!doc.web.isLoading,
              window.attachedSheet==nil,NSApp.modalWindow==nil else { return }
        window.makeFirstResponder(doc.web)
        doc.web.evaluateJavaScript("window.statsDirectGrid?.showWorksheetCommands()")
    }
    @objc func newWorksheet() {
        worksheetNumber += 1
        let title = worksheetNumber == 1 ? "Untitled" : "Untitled \(worksheetNumber)"
        let doc = newDocument(kind: "grid", title: title, url: root.appendingPathComponent("Grid/index.html"))
        doc.workbookName = title + ".xlsx"
        doc.pendingWorkbook = ["name": title, "formulaCount": 0, "sheets": [["name": "Sheet 1", "rows": 100, "columns": 8, "headerRow": false, "cells": []]]]
    }
    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage) {
        if message.name == "statsDirectLearn" { handleLearning(message); return }
        if message.name == "statsDirectReport" { handleReport(message); return }
        if message.name == "statsDirectOperation" { handleOperation(message); return }
        if message.name == "statsDirectAnalysis" { handleAnalysis(message); return }
        guard message.name == "statsDirectGrid", message.frameInfo.isMainFrame, let web = message.webView, let doc = document(for: web), doc.kind == "grid", !doc.gridUnavailable,
              web.url?.standardizedFileURL == root.appendingPathComponent("Grid/index.html").standardizedFileURL,
              let body = message.body as? [String: Any], let action = body["action"] as? String else { return }
        guard doc.recoveryParent == nil || action == "ready" && !doc.gridPageReady else { return }
        switch action {
        case "ready":
            doc.gridPageReady = true
            if let commands = try? JSONEncoder().encode(worksheetCommands) {
                web.evaluateJavaScript("window.statsDirectGrid.setWorksheetCommands(\(String(decoding: commands, as: UTF8.self)))")
            }
            if doc.pendingCSV != nil { loadPendingCSV(doc) } else { loadPendingWorkbook(doc) }
        case "repeatAccent": (web as? ReportWebView)?.repeatAccent()
        case "worksheetRangesPicked": finishWorksheetRangePick(doc, body)
        case "worksheetCommand":
            if let id = body["id"] as? String { openWorksheetCommand(id, source: doc) }
        case "worksheetHelp":
            guard active === doc else { return }
            showWorksheetHelp(doc)
        case "worksheetSearchHelp":
            guard active === doc, window.attachedSheet == nil, NSApp.modalWindow == nil,
                  let query = body["query"] as? String, query.count <= 1000,
                  !query.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty else { return }
            helpPane.searchHelp(query)
        case "worksheetR":
            guard active === doc, window.attachedSheet == nil, NSApp.modalWindow == nil,
                  let external = body["external"] as? Bool else { return }
            openWorksheetInR(doc, external: external)
        case "worksheetLearn":
            guard active === doc, window.attachedSheet == nil, NSApp.modalWindow == nil else { return }
            openLearning()
        case "worksheetAI":
            guard active === doc, window.attachedSheet == nil, NSApp.modalWindow == nil else { return }
            openWorksheetAI(doc)
        case "worksheetAIMethod":
            guard active === doc, let assistant = worksheetAI, assistant.workbookID == doc.id,
                  let id = body["id"] as? String else { return }
            assistant.prepareAnalysis(id)
        case "openCSV": openCSV()
        case "openRData": openRData()
        case "saveRDS": saveRData(doc, format: "rds")
        case "saveRData": saveRData(doc, format: "RData")
        case "openExcel": openExcel()
        case "openExample": openExampleWorkbook()
        case "saveExcel": saveExcel(doc)
        case "cellValueEditing":
            doc.gridValuePending = body["pending"] as? Bool == true
        case "changed":
            if doc.worksheetRecovery?.append(body, version: doc.gridVersion) == false { doc.worksheetRecovery = nil }
            doc.gridDirty = true; doc.gridVersion += 1
            worksheetContentChanged(doc)
        case "resultsAccepted":
            doc.resultsTaken += 1
            worksheetContentChanged(doc)
        case "aiWorksheet":
            // The selection and whether the workbook holds anything, for AI Assist's label and choices. It is not an
            // edit: it leaves gridDirty and gridVersion alone, which guard shared replies, saves and offers.
            guard let state = WorksheetAIState(body), doc.aiWorksheet != state else { return }
            doc.aiWorksheet = state
            worksheetAI?.worksheetStateChanged(doc)
        case "saveDocument":
            guard active === doc, window.attachedSheet == nil, NSApp.modalWindow == nil else { return }
            saveWorksheet(doc)
        case "save": saveGrid(doc)
        case "worksheetState": doc.worksheetMenuState = body
        case "worksheetVisibilityChanged": worksheetVisibilityChanged(doc)
        case "gridContextMenu":
            doc.worksheetMenuState = body
            showGridContextMenu(for: doc, body: body)
        case "cut":
            if let text = body["text"] as? String, let token = body["token"] as? String {
                worksheetPasteboard.clearContents()
                let success = worksheetPasteboard.setString(text, forType: .string)
                if success {
                    rememberTextCells(body)
                    web.evaluateJavaScript("window.statsDirectGrid.clipboardWritten(\(jsString(token)),\(worksheetPasteboard.changeCount))")
                }
                web.evaluateJavaScript("window.statsDirectGrid.completeCut(\(jsString(token)),\(success))")
            }
        case "copy":
            if let text = body["text"] as? String {
                worksheetPasteboard.clearContents()
                let copied = worksheetPasteboard.setString(text, forType: .string)
                if copied { rememberTextCells(body) }
                if copied, let token = body["token"] as? String {
                    web.evaluateJavaScript("window.statsDirectGrid.clipboardWritten(\(jsString(token)),\(worksheetPasteboard.changeCount))")
                }
                gridStatus(doc, copied ? worksheetCopyStatus(body) : "The selection could not be copied.")
            }
        case "paste":
            guard active === doc, !doc.gridUnavailable, window.attachedSheet == nil, NSApp.modalWindow == nil,
                  let token = body["token"] as? String, UUID(uuidString: token) != nil else { return }
            if let clipboard = worksheetClipboardArguments() {
                web.evaluateJavaScript("window.statsDirectGrid?.gridContextCommand(\(jsString(token)),'paste',\(clipboard))")
            } else { gridStatus(doc, "The clipboard does not contain text to paste.") }
        default: break
        }
    }
    /// The worksheet gives other data than before: after an edit, and once the user has taken results that were on hold.
    private func worksheetContentChanged(_ doc: Document) {
        graphicalModels?.workbooksChanged()
        for guide in propensityGuides where guide.workbook === doc { guide.sourceMayHaveChanged() }
        // An edit retires AI Assist's clarifying card, as a selection change does (Windows retires it on both).
        worksheetAI?.worksheetStateChanged(doc)
    }

    func finishWorksheetValue(_ doc: Document, then completion: @escaping () -> Void) {
        doc.web.evaluateJavaScript("window.statsDirectGrid?.finishValueEdit()") { finished, _ in
            guard self.documents.contains(where: { $0 === doc }), !doc.gridUnavailable else { return }
            guard finished as? Bool == true else {
                self.status.stringValue = "Check the edited worksheet cell before continuing."
                return
            }
            completion()
        }
    }
    func saveWorksheet(_ doc: Document, onSaved: (() -> Void)? = nil) {
        guard !doc.gridUnavailable, !doc.fileBusy else { return }
        switch doc.worksheetSave {
        case .r(let format): saveRData(doc, format: format, onSaved: onSaved)
        case .csv: saveGrid(doc, onSaved: onSaved)
        case .excel: saveExcel(doc, onSaved: onSaved)
        }
    }
    /// Start beside the user's workbook. The bundled Example and new
    /// worksheets use the system save location.
    func worksheetSavePanel(for doc: Document) -> NSSavePanel {
        let panel = NSSavePanel()
        if let url = doc.openedFileURL, url.isFileURL,
           !url.resolvingSymlinksInPath().path.hasPrefix(Bundle.main.bundleURL.resolvingSymlinksInPath().path + "/") {
            let folder = url.deletingLastPathComponent()
            if FileManager.default.isWritableFile(atPath:folder.path) { panel.directoryURL = folder }
        }
        return panel
    }
    // A renderer can stop while an export is collecting its data. Do not write
    // a snapshot returned after that notification, and release any staged file.
    func discardUnavailableWorksheetSave(_ doc: Document, snapshot: Any? = nil) -> Bool {
        guard doc.gridUnavailable else { return false }
        if let id = (snapshot as? [String: Any])?["id"] as? String { SnapshotStore.shared.forget(id) }
        doc.fileBusy = false
        return true
    }
    /// The clipboard holds text only, and a worksheet reads pasted text as if it had been typed. Labels such as 1-2 that were text where they
    /// were copied stay text in any workbook: the page is given which cells they were, as long as the clipboard still has that copy.
    private func rememberTextCells(_ body: [String: Any]) {
        copiedTextCells = (body["textCells"] as? [String: Any]).map { (worksheetPasteboard.changeCount, $0) }
    }
    var textCellsOnClipboard: [String: Any]? { copiedTextCells?.changeCount == worksheetPasteboard.changeCount ? copiedTextCells?.cells : nil }
    /// The arguments of a paste command for the page: the text, and what is known of the copied cells beyond it.
    func worksheetClipboardArguments() -> String? {
        guard let text = worksheetPasteboard.string(forType: .string) else { return nil }
        if let cells = excelCellsOnClipboard() { return jsString(text) + "," + cells }
        guard var cells = textCellsOnClipboard else { return jsString(text) }
        if cells["formulas"] as? Bool == true || cells["times"] as? Bool == true { cells["changeCount"] = worksheetPasteboard.changeCount }
        guard let data = try? JSONSerialization.data(withJSONObject: cells) else { return jsString(text) }
        return jsString(text) + "," + String(decoding: data, as: UTF8.self)
    }
    func jsString(_ text: String) -> String {
        let data = try! JSONSerialization.data(withJSONObject: [text], options: [.fragmentsAllowed])
        let array = String(decoding: data, as: UTF8.self)
        return String(array.dropFirst().dropLast())
    }
    private func worksheetCopyStatus(_ body: [String:Any]) -> String {
        let rows = body["hiddenRows"] as? Int ?? 0
        let columns = body["hiddenColumns"] as? Int ?? 0
        var parts: [String] = []
        if rows > 0 { parts.append(rows == 1 ? "1 hidden row" : "\(rows) hidden rows") }
        if columns > 0 { parts.append(columns == 1 ? "1 hidden column" : "\(columns) hidden columns") }
        guard !parts.isEmpty else { return "Selection copied to clipboard" }
        let included = parts.joined(separator: " and ")
        return "Selection copied. Included data from \(included)."
    }
    func gridStatus(_ doc: Document, _ text: String) {
        doc.web.evaluateJavaScript("window.statsDirectGrid?.setStatus(\(jsString(text)))")
    }
    @objc func openCSV() {
        let panel = NSOpenPanel(); panel.allowedContentTypes = [.commaSeparatedText, UTType(filenameExtension: "tsv") ?? .tabSeparatedText]
        panel.allowsMultipleSelection = false; panel.canChooseDirectories = false
        panel.beginSheetModal(for: window) { response in
            if response == .OK, let url = panel.url { self.openCSVURL(url) }
        }
    }
    func openCSVURL(_ url: URL) {
        status.stringValue = "Opening " + url.lastPathComponent + "…"
        DispatchQueue.global(qos: .userInitiated).async {
            let result = Result { try CSVFileIO.read(url) }
            DispatchQueue.main.async {
                switch result {
                case .failure(let error): self.showError(error.localizedDescription)
                case .success(let text):
                    let doc = self.newDocument(kind: "grid", title: url.lastPathComponent, url: self.root.appendingPathComponent("Grid/index.html"))
                    doc.workbookName = url.lastPathComponent
                    doc.csvSaveName = url.deletingPathExtension().lastPathComponent + "-edited." + url.pathExtension.lowercased()
                    doc.pendingCSV = text
                    doc.openedFileURL = url
                }
            }
        }
    }
    func loadPendingCSV(_ doc: Document) {
        guard let text = doc.pendingCSV else { return }
        doc.web.evaluateJavaScript("window.statsDirectGrid.loadCSV(\(jsString(text)),\(jsString(doc.workbookName)))") { _, error in
            guard self.documents.contains(where: { $0 === doc }) else { return }
            doc.pendingCSV = nil
            guard !doc.gridUnavailable else { return }
            if let error {
                self.remove(doc)
                self.showError("CSV import failed: " + error.localizedDescription)
            } else { doc.aiWorksheet = nil; self.worksheetAI?.refreshWorksheetState(doc); self.didOpenDocument(doc); self.status.stringValue = "Opened " + doc.workbookName }
        }
    }
    func saveGrid(_ doc: Document, onSaved: (() -> Void)? = nil) {
        guard !doc.gridUnavailable, !doc.fileBusy else { return }
        if doc.gridValuePending { finishWorksheetValue(doc) { self.saveGrid(doc, onSaved: onSaved) }; return }
        let panel = worksheetSavePanel(for: doc); panel.allowedContentTypes = [.commaSeparatedText, UTType(filenameExtension: "tsv") ?? .tabSeparatedText]
        panel.message = "CSV and TSV include every cell on this sheet. Hidden and filtered data will be visible. Save as Excel to keep the worksheet layout."
        panel.nameFieldStringValue = doc.csvSaveName ?? (doc.workbookName as NSString).deletingPathExtension + ".csv"
        panel.beginSheetModal(for: window) { response in
            guard response == .OK, let url = panel.url, !doc.gridUnavailable, !doc.fileBusy else { return }
            // What the save may replace is settled as its name is accepted (pull request 77's second review; Windows 5.4.8).
            let version = doc.gridVersion, chosen = ChosenName(url); doc.fileBusy = true
            // Read after the dialog closes so the snapshot includes the latest edits.
            doc.web.evaluateJavaScript("window.statsDirectGrid.csvSnapshot(\(self.jsString(url.pathExtension.lowercased() == "tsv" ? "\t" : ",")))") { value, error in
                guard !self.discardUnavailableWorksheetSave(doc) else { return }
                guard error == nil, let snapshot = value as? [String: Any], let csv = snapshot["text"] as? String else {
                    doc.fileBusy = false; self.showError("The grid could not be saved as CSV. " + (error.map(self.javaScriptMessage) ?? "The worksheet is still loading."), worksheetReadFor: doc); return
                }
                let completeDocument = snapshot["canSaveDocument"] as? Bool == true && doc.workbookID == nil
                if !completeDocument && WorksheetSave.sameFile(doc.openedFileURL, url) {
                    doc.fileBusy = false
                    self.showError("Choose a new filename for this data copy. Save as Excel to keep all worksheets and their layout.")
                    return
                }
                DispatchQueue.global(qos: .userInitiated).async {
                    let result = Result { try CSVFileIO.write(csv, to: url, chosen: chosen) }
                    DispatchQueue.main.async {
                        doc.fileBusy = false
                        switch result {
                        case .failure(let error): self.showError(error.localizedDescription)
                        case .success:
                            self.noteRecentDocument(url)
                            if completeDocument {
                                self.noteDocumentSaved(doc, at: url)
                                doc.csvSaveName = url.lastPathComponent; doc.rDataFormat = nil
                                if doc.gridVersion == version { doc.gridDirty = false }
                            }
                            let note = completeDocument ? "Saved current worksheet" : "Exported a copy of the values. Save as Excel to keep the workbook layout and any formulas. Copy saved"
                            self.gridStatus(doc, "\(note) to \(url.lastPathComponent)")
                            self.status.stringValue = "Saved " + url.lastPathComponent
                            if completeDocument { onSaved?() }
                        }
                    }
                }
            }
        }
    }
    func htmlEscape(_ text: String) -> String {
        text.replacingOccurrences(of: "&", with: "&amp;").replacingOccurrences(of: "<", with: "&lt;").replacingOccurrences(of: ">", with: "&gt;").replacingOccurrences(of: "\"", with: "&quot;")
    }
}
