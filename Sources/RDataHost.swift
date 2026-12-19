import Cocoa
import WebKit
import UniformTypeIdentifiers

extension Viewer {
    @objc func openRData() {
        let panel = NSOpenPanel(); panel.allowedContentTypes = ["rds", "rdata", "rda"].compactMap { UTType(filenameExtension: $0) }
        panel.allowsMultipleSelection = false; panel.canChooseDirectories = false
        panel.beginSheetModal(for: window) { response in
            guard response == .OK, let url = panel.url else { return }
            self.openRDataURL(url)
        }
    }
    func openRDataURL(_ url: URL) {
        guard RRuntime.executable() != nil else {
            RInstaller.shared.ensureInstalled { [weak self] installed in if installed { self?.openRDataURL(url) } }
            return
        }
        let script = root.appendingPathComponent("R/data-files.R")
        let snapshots = SnapshotStore.shared.directory
        status.stringValue = "Opening " + url.lastPathComponent + "…"
        DispatchQueue.global(qos: .userInitiated).async {
            let result = Result { try RDataFileIO.read(url, script: script, snapshots: snapshots) }
            DispatchQueue.main.async {
                switch result {
                case .failure(let error): self.showError(error.localizedDescription)
                case .success(var workbook):
                    let doc = self.newDocument(kind: "grid", title: url.lastPathComponent, url: self.root.appendingPathComponent("Grid/index.html"))
                    doc.workbookName = url.lastPathComponent
                    self.stageSnapshots(in: &workbook, for: doc)
                    doc.pendingWorkbook = workbook
                    doc.openedFileURL = url
                    doc.rDataFormat = url.pathExtension.lowercased() == "rds" ? "rds" : "RData"
                    self.status.stringValue = "Opened " + url.lastPathComponent
                }
            }
        }
    }
    @objc func saveActiveRDS() { if let doc = active, doc.kind == "grid" { saveRData(doc, format: "rds") } }
    @objc func saveActiveRData() { if let doc = active, doc.kind == "grid" { saveRData(doc, format: "RData") } }
    func saveRData(_ doc: Document, format: String, onSaved: (() -> Void)? = nil) {
        guard !doc.gridUnavailable, !doc.fileBusy else { return }
        if doc.gridValuePending { finishWorksheetValue(doc) { self.saveRData(doc, format: format, onSaved: onSaved) }; return }
        guard RRuntime.executable() != nil else {
            RInstaller.shared.ensureInstalled { [weak self, weak doc] installed in
                guard installed, let self, let doc, self.documents.contains(where: { $0 === doc }) else { return }
                self.saveRData(doc, format: format, onSaved: onSaved)
            }
            return
        }
        let panel = worksheetSavePanel(for: doc); panel.allowedContentTypes = (format == "rds" ? ["rds"] : ["rdata", "rda"]).compactMap { UTType(filenameExtension: $0) }
        panel.nameFieldStringValue = (doc.workbookName as NSString).deletingPathExtension + "-edited." + format
        panel.message = format == "rds" ? "Save the current worksheet as one R table." : "Save all worksheets as named R tables."
        panel.beginSheetModal(for: window) { response in
            guard response == .OK, let url = panel.url, !doc.gridUnavailable, !doc.fileBusy else { return }
            // Whether the file may be replaced is settled as its name is accepted (pull request 77's second review).
            let version = doc.gridVersion, replacing = FileReplacement.isTaken(url); doc.fileBusy = true
            // The grid stores the cells as a typed snapshot and returns the table manifest.
            doc.web.callAsyncJavaScript("return window.statsDirectGrid.rDataSnapshot(single)", arguments: ["single": format == "rds"], in: nil, in: .page) { result in
                guard !self.discardUnavailableWorksheetSave(doc, snapshot: try? result.get()) else { return }
                guard case .success(let value) = result, let snapshot = value as? [String: Any], let tables = snapshot["tables"] as? [[String: Any]],
                      let snapshotID = snapshot["id"] as? String, let file = SnapshotStore.shared.file(for: snapshotID) else {
                    doc.fileBusy = false
                    if case .failure(let error) = result { self.showError("The R tables could not be read. " + self.javaScriptMessage(error), worksheetReadFor: doc) }
                    else { self.showError("The R tables could not be read.", worksheetReadFor: doc) }
                    return
                }
                let script = self.root.appendingPathComponent("R/data-files.R")
                DispatchQueue.global(qos: .userInitiated).async {
                    let result = Result { try RDataFileIO.write(snapshot: file, tables: tables, to: url, format: format.lowercased(), script: script, replacing: replacing) }
                    DispatchQueue.main.async {
                        SnapshotStore.shared.forget(snapshotID)
                        doc.fileBusy = false
                        switch result {
                        case .failure(let error): self.showError(error.localizedDescription)
                        case .success:
                            self.noteRecentDocument(url)
                            if snapshot["canSaveDocument"] as? Bool == true && doc.workbookID == nil {
                                self.noteDocumentSaved(doc, at: url)
                                doc.rDataFormat = format; doc.csvSaveName = nil
                                if doc.gridVersion == version { doc.gridDirty = false }
                            }
                            self.gridStatus(doc, "Saved " + String(tables.count) + " R table(s) to " + url.lastPathComponent)
                            self.status.stringValue = "Saved " + url.lastPathComponent
                            if snapshot["canSaveDocument"] as? Bool == true && doc.workbookID == nil { onSaved?() }
                        }
                    }
                }
            }
        }
    }
}
