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
        panel.message = format == "rds" ? "Save visible rows and columns on this sheet as one R table." : "Save visible rows and columns on visible worksheets as named R tables."
        panel.message = (panel.message ?? "") + " Hidden and filtered data and worksheet layout are omitted."
        panel.beginSheetModal(for: window) { response in
            guard response == .OK, let url = panel.url, !doc.gridUnavailable, !doc.fileBusy else { return }
            // What the save may replace is settled as its name is accepted (pull request 77's second review; Windows 5.4.8).
            let version = doc.gridVersion, chosen = ChosenName(url); doc.fileBusy = true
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
                let completeDocument = snapshot["canSaveDocument"] as? Bool == true && doc.workbookID == nil
                if !completeDocument && WorksheetSave.sameFile(doc.openedFileURL, url) {
                    SnapshotStore.shared.forget(snapshotID)
                    doc.fileBusy = false
                    self.showError("Choose a new filename for this data copy. The original may contain data omitted from this export.")
                    return
                }
                let script = self.root.appendingPathComponent("R/data-files.R")
                DispatchQueue.global(qos: .userInitiated).async {
                    let result = Result { try RDataFileIO.write(snapshot: file, tables: tables, to: url, format: format.lowercased(), script: script, chosen: chosen) }
                    DispatchQueue.main.async {
                        SnapshotStore.shared.forget(snapshotID)
                        doc.fileBusy = false
                        switch result {
                        case .failure(let error): self.showError(error.localizedDescription)
                        case .success:
                            self.noteRecentDocument(url)
                            if completeDocument {
                                self.noteDocumentSaved(doc, at: url)
                                doc.rDataFormat = format; doc.csvSaveName = nil
                                if doc.gridVersion == version { doc.gridDirty = false }
                            }
                            let note = completeDocument ? "Saved" : "Exported visible data only. Workbook changes remain unsaved. Saved"
                            self.gridStatus(doc, "\(note) \(tables.count) R table(s) to \(url.lastPathComponent)")
                            self.status.stringValue = "Saved " + url.lastPathComponent
                            if completeDocument { onSaved?() }
                        }
                    }
                }
            }
        }
    }
}
