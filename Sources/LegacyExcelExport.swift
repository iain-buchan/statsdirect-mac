import Cocoa
import UniformTypeIdentifiers

extension Viewer {
    @objc func exportActiveLegacyExcel() {
        guard let doc = active, doc.kind == "grid", !doc.gridUnavailable, !doc.fileBusy else { return }
        let panel = worksheetSavePanel(for: doc); panel.allowedContentTypes = [UTType(filenameExtension: "xls")!]
        panel.nameFieldStringValue = (doc.workbookName as NSString).deletingPathExtension + "-data.xls"
        panel.message = "Export all worksheets as an Excel 97–2003 data copy. Hidden and filtered cells will be visible. Values and data types are kept. Formulas, formatting, charts and macros stay in the original workbook. XLS is limited to 65,536 rows and 256 columns."
        panel.beginSheetModal(for: window) { response in
            guard response == .OK, let url = panel.url, !doc.gridUnavailable else { return }
            guard !self.isImportedWorkbookSource(url, document: doc) else { self.showError("Choose a new filename to keep the original intact."); return }
            self.exportLegacyExcel(doc, to: url)
        }
    }
    func exportLegacyExcel(_ doc: Document, to url: URL) {
        guard !doc.gridUnavailable, !doc.fileBusy else { return }
        // What the copy may replace is settled now, as its name is accepted (pull request 77's second review; Windows 5.4.8).
        let chosen = ChosenName(url)
        doc.fileBusy = true
        doc.web.callAsyncJavaScript("return window.statsDirectGrid.excelSnapshot(true)", arguments: [:], in: nil, in: .page) { result in
            guard !self.discardUnavailableWorksheetSave(doc, snapshot: try? result.get()) else { return }
            guard case .success(let value) = result, let info = value as? [String: Any], let id = info["id"] as? String, let file = SnapshotStore.shared.file(for: id) else {
                doc.fileBusy = false; self.showError("The worksheet could not be read for XLS export.", worksheetReadFor: doc); return
            }
            var request: [String: Any] = ["action": "exportXls", "path": url.path, "snapshot": file.path, "existing": chosen.taken]
            if let version = chosen.engineRequest { request["chosen"] = version }
            if let workbook = doc.workbookID { request["id"] = workbook }
            self.workbookRequest(request) { result in
                SnapshotStore.shared.forget(id); doc.fileBusy = false
                switch result {
                case .success: self.noteRecentDocument(url); self.gridStatus(doc, "Exported a data copy to " + url.lastPathComponent); self.status.stringValue = "Exported " + url.lastPathComponent
                case .failure(let error): self.showError(error.localizedDescription)
                }
                // Exporting a data copy does not mark a richer source document saved.
            }
        }
    }
}
