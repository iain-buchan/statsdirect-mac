import Cocoa
import WebKit
import UniformTypeIdentifiers
import PDFKit
import CryptoKit

private struct ReportExportError: LocalizedError {
    let errorDescription: String?
    init(_ message: String) { errorDescription=message }
}

enum ReportFormat: String, CaseIterable {
    case html, pdf, docx
    var label: String { switch self { case .html: return "HTML report (.html)"; case .pdf: return "PDF document (.pdf)"; case .docx: return "Word document (.docx)" } }
    var contentType: UTType { UTType(filenameExtension:rawValue)! }
}

@MainActor private final class ReportFormatPicker: NSObject {
    let panel: NSSavePanel
    let popup = NSPopUpButton(frame:NSRect(x:0,y:0,width:240,height:28))
    var format: ReportFormat { ReportFormat.allCases[popup.indexOfSelectedItem] }
    init(panel: NSSavePanel, format: ReportFormat) {
        self.panel=panel; super.init()
        popup.addItems(withTitles:ReportFormat.allCases.map(\.label))
        popup.selectItem(at:ReportFormat.allCases.firstIndex(of:format)!)
        popup.target=self; popup.action=#selector(changed)
        popup.setAccessibilityLabel("Report format")
        let view=NSStackView(views:[NSTextField(labelWithString:"Format:"),popup])
        view.orientation = .horizontal; view.spacing=12; view.frame=NSRect(x:0,y:0,width:320,height:36)
        panel.accessoryView=view; panel.isExtensionHidden=false
        changed()
    }
    @objc func changed() {
        let name=panel.nameFieldStringValue as NSString
        let stem=ReportFormat.allCases.contains(where:{$0.rawValue==name.pathExtension.lowercased()}) ? name.deletingPathExtension : String(name)
        panel.allowedContentTypes=[format.contentType]
        panel.nameFieldStringValue=stem+"."+format.rawValue
    }
}

extension Viewer {
    func reportScript(_ doc: Document, method: String, format: String = "html", fragment: String? = nil, nativeImage: Bool = false) async throws -> String? {
        let script=try String(contentsOf:root.appendingPathComponent("Report/export.js"),encoding:.utf8)
        var options: [String: Any] = ["title":doc.title,"helpRoot":root.appendingPathComponent("Help",isDirectory:true).absoluteString,"format":format]
        // Help belongs in the Mac toolbar/context menu, including after a
        // saved report is reopened. Do not manufacture links in its content.
        if method == "capture" { options["includeMethodLinks"] = false }
        if let fragment { options["fragment"] = fragment }
        if nativeImage { options["nativeImage"] = true }
        return try await withCheckedThrowingContinuation { continuation in
            doc.web.callAsyncJavaScript(script+"\nreturn await StatsDirectReportExport."+method+"(options);",arguments:["options":options],in:nil,in:.defaultClient) { result in
                switch result {
                case .success(let value): continuation.resume(returning:value as? String)
                case .failure(let error):
                    let detail=(error as NSError).userInfo["WKJavaScriptExceptionMessage"] as? String ?? error.localizedDescription
                    continuation.resume(throwing:ReportExportError(detail))
                }
            }
        }
    }

    @objc func exportReportHTML() { if let doc=active, doc.kind=="report" { saveReport(doc,format:.html) } }
    @objc func exportReportPDF() { if let doc=active, doc.kind=="report" { saveReport(doc,format:.pdf) } }
    @objc func exportReportDOCX() { if let doc=active, doc.kind=="report" { saveReport(doc,format:.docx) } }

    /// Save: the report's own HTML file written again without asking once it has one, as the Windows report window saves; a report
    /// without a file, or a save with a format chosen (the Export items), goes through Save As.
    func saveReport(_ doc: Document, format: ReportFormat? = nil, completion: (() -> Void)? = nil) {
        guard !doc.fileBusy else { return }
        guard !doc.web.isLoading else { showError("Wait for the report to finish loading, then save it."); return }
        if format == nil, let url=doc.reportFileURL { writeReport(doc,to:url,format:.html,ownFile:true,completion:completion) }
        else { saveReportAs(doc,format:format,completion:completion) }
    }
    /// Save As: the panel offers HTML, and Word and PDF copies; HTML becomes the report's own file, the others leave it where it was.
    func saveReportAs(_ doc: Document, format: ReportFormat? = nil, completion: (() -> Void)? = nil) {
        guard !doc.fileBusy else { return }
        guard !doc.web.isLoading else { showError("Wait for the report to finish loading, then save it."); return }
        let panel=NSSavePanel()
        panel.title="Save Report"; panel.prompt="Save"
        panel.nameFieldStringValue=doc.reportFileURL?.deletingPathExtension().lastPathComponent ?? doc.title.replacingOccurrences(of:"/",with:"-")
        if let folder=doc.reportFileURL?.deletingLastPathComponent() { panel.directoryURL=folder }
        let picker=ReportFormatPicker(panel:panel,format:format ?? .html)
        panel.beginSheetModal(for:window) { [picker] response in
            guard response == .OK, let url=panel.url else { return }
            guard url.pathExtension.lowercased() != "rtf" else { self.showError("Legacy RTF reports can only be read. Choose HTML, PDF or Word for the saved copy."); return }
            self.writeReport(doc,to:url,format:picker.format,chosen:ChosenName(url),completion:completion)
        }
    }
    func writeReport(_ doc: Document, to url: URL, format: ReportFormat, ownFile: Bool = false, chosen: ChosenName? = nil, completion: (() -> Void)? = nil) {
        // The report as Save was chosen: its revision and results (reliability audit D3). What a copy may replace is settled then
        // too, as its name is accepted and before the report is captured: a name that was free is only ever added (pull request 77's
        // second review), and a file only while it is the version that was there (Windows 5.4.8). Save replaces the report's own
        // file only as the checks below allow. Every copy is written as the data files are (FileReplacement), keeping a replaced
        // file's access.
        let revision=doc.reportRevision, entries=doc.reportEntries ?? [], chosen=ownFile ? ChosenName.own : (chosen ?? ChosenName(url))
        doc.fileBusy=true; self.status.stringValue="Saving \(format.rawValue.uppercased()) report…"
        Task { @MainActor in
            defer { doc.fileBusy=false }
            do {
                let data=try await self.reportExportData(doc,format:format,entries:entries)
                // Reliability audit D1: Save replaces the report's own file only as this window last read or wrote it. When another
                // window, another copy of StatsDirect or another program has saved over it since, Save As keeps both.
                if ownFile {
                    // The check and the replacement are one step for every copy of StatsDirect saving in that folder. Where the
                    // folder cannot be locked, the file is not replaced (Codex's retest): the report keeps its changes for Save As.
                    let state: ReportFileState
                    do {
                        state = try await FolderLock.holding(folderOf: url) { () throws -> ReportFileState in
                            let state = self.reportFileState(doc, at: url)
                            if state == .unchanged { try FileReplacement.write(data, to: url, chosen: .own) }
                            return state
                        }
                    } catch is FolderLock.Unavailable { state = .unlockable }
                    guard state == .unchanged else {
                        self.status.stringValue="Report not saved"; self.reportFileConflict(doc,at:url,state:state,completion:completion); return
                    }
                } else { try FileReplacement.write(data, to: url, chosen: chosen) }
                if format == .html {
                    self.noteRecentDocument(url); self.noteDocumentSaved(doc,at:url)
                    doc.reportSavedRevision=revision; doc.reportFileDigest=Self.reportDigest(data)
                }
                self.status.stringValue="Saved " + url.lastPathComponent
                completion?()
            } catch { self.showError("The report could not be saved: " + error.localizedDescription) }
        }
    }
    static func reportDigest(_ data: Data) -> Data { Data(SHA256.hash(data: data)) }
    enum ReportFileState { case unchanged, changed, unreadable, unlockable }
    /// Whether a report's own file still holds the version this window last read or wrote (reliability audit D1). A file that is
    /// there but cannot be read cannot be shown to be unchanged; one deleted meanwhile is written again, as nothing is replaced.
    func reportFileState(_ doc: Document, at url: URL) -> ReportFileState {
        guard let known = doc.reportFileDigest else { return .unchanged }
        do { return Self.reportDigest(try Data(contentsOf: url)) == known ? .unchanged : .changed }
        catch let error as CocoaError where error.code == .fileReadNoSuchFile { return .unchanged }
        catch { return .unreadable }
    }
    func reportFileConflict(_ doc: Document, at url: URL, state: ReportFileState = .changed, completion: (() -> Void)?) {
        let alert = NSAlert()
        if state == .unreadable {
            alert.messageText = "\(url.lastPathComponent) could not be read to check that it is unchanged."
            alert.informativeText = "Another window or program may have saved over it, and saving now would replace that version, so choose Save As… to keep this report."
        } else if state == .unlockable {
            alert.messageText = "StatsDirect cannot check that no other window is saving \(url.lastPathComponent) at the same time."
            alert.informativeText = "Its folder does not allow the lock StatsDirect uses, so the file is unchanged. Choose Save As… to keep this report in another folder."
        } else {
            alert.messageText = "\(url.lastPathComponent) was changed by another window or program."
            alert.informativeText = "It changed after this report was last opened or saved here. Saving now would replace that version, so choose Save As… to keep both."
        }
        alert.addButton(withTitle: "Save As…"); alert.addButton(withTitle: "Cancel")
        alert.beginSheetModal(for: window) { response in
            if response == .alertFirstButtonReturn, self.documents.contains(where: { $0 === doc }) { self.saveReportAs(doc, format: .html, completion: completion) }
        }
    }
    func reportExportData(_ doc: Document, format: ReportFormat) async throws -> Data {
        try await reportExportData(doc, format: format, entries: doc.reportEntries ?? [])
    }
    /// The report in a format. An HTML file stores `entries`, the report's results as Save was chosen, with the page.
    func reportExportData(_ doc: Document, format: ReportFormat, entries: [ReportEntry]) async throws -> Data {
        guard doc.kind=="report", !doc.web.isLoading else { throw ReportExportError("Wait for the report to finish loading, then try again.") }
        // Reliability audit D2: a report file holds at most 10,000 sections, the most StatsDirect opens again, here and on Windows. A report
        // cannot grow past that (ReportFull), so this is a defence: such a file is never written (Windows 6b0f75f7).
        if format == .html, entries.count > RunRecordR.reportResultLimit {
            throw ReportExportError(ReportFull.notSaved(entries.count))
        }
        // An isolated JS world prevents imported HTML from replacing the export code or receiving native messages.
        guard let value=try await reportScript(doc,method:"capture",format:format == .docx ? "docx":"html") else { throw ReportExportError("The report returned no exportable content.") }
        switch format {
        case .html:
            let data = Data(try await reportMetadata(doc, in: value, entries: entries).utf8)
            guard data.count <= 30_000_000 else { throw ReportExportError("The report and its saved analysis provenance exceed the 30 MB HTML import limit. Export a smaller report or a Jupyter notebook instead.") }
            return data
        case .docx:
            guard let data=Data(base64Encoded:value), data.starts(with:[0x50,0x4b]) else { throw ReportExportError("The Word document could not be created.") }
            return data
        case .pdf: return try await ReportPDFPrinter.render(value)
        }
    }
    /// The saved HTML carries the report's results as the Windows report writes them: a format marker in the head and, before the
    /// body's end, an inert JSON block with each result's id, title, operation, help, markup and the record of its run (the engine's
    /// text as it is), so a reopened report keeps its results apart and can continue them in R. A result's `html` is the markup of its
    /// block in the exported page, with the presentation resolved as the page shows it (what the Windows report takes from each
    /// `.report-body`, and rebuilds the result from when it opens the file). `<` is escaped so nothing can end the block.
    func reportMetadata(_ doc: Document, in html: String, entries frozen: [ReportEntry]? = nil) async throws -> String {
        guard let blocks = await exportedBlocks(doc, in: html) else {
            throw ReportExportError("The report's results could not be read from the page, so it was not saved. Save it again.")
        }
        let results = frozen ?? doc.reportEntries ?? []
        // Reliability audit D3: the stored results are those of the page written. They are the report's as Save was chosen, and
        // the page's result blocks must be theirs, in order; a report changed in between is not written (Windows checks the same).
        // The one block left out is the blank text block the editor keeps for the caret in a report with no such result; once it
        // holds anything (words the host has not yet been sent, say), it is a change like any other.
        let caret = "result-text-" + doc.id, caretIsResult = results.contains { "result-" + $0.id == caret }
        let pageIDs = blocks.filter { block in !(block.id == caret && block.blank && !caretIsResult) }.map(\.id)
        guard pageIDs == results.map({ "result-" + $0.id }) else {
            throw ReportExportError("The report changed while it was being saved, so it was not saved. Save it again.")
        }
        let exported = Dictionary(blocks.map { ($0.id, $0.html) }, uniquingKeysWith: { first, _ in first })
        var records: [String: String] = [:]
        let entries = results.map { entry -> [String: Any] in
            var item: [String: Any] = ["id": entry.id, "title": entry.title, "operation": entry.operation, "helpContextId": savedHelpTopic(entry), "html": exported["result-" + entry.id] ?? entry.editedBody ?? entry.body]
            if let helpPath = entry.helpPath { item["helpPath"] = helpPath }
            if let record = entry.record, (try? JSONSerialization.jsonObject(with: Data(record.utf8))) is [String: Any] {
                let token = "statsdirect-record-" + UUID().uuidString; records[token] = record; item["record"] = token
            }
            return item
        }
        var metadata: [String: Any] = ["version": 1, "entries": entries]
        // This is a JSON string on purpose: its original numeric literals and
        // run provenance survive save/open without a Foundation number rewrite.
        if let provenance = doc.notebookImportProvenance { metadata["notebookImportProvenance"] = provenance }
        guard let data = try? JSONSerialization.data(withJSONObject: metadata, options: [.withoutEscapingSlashes]) else { return html }
        // Each token is replaced by its record in one pass over the block. Replacing them one at a time copied the whole block once
        // for each record, so a report of thousands of results took minutes to save (reliability audit D2).
        let block = recordsInserted(String(decoding: data, as: UTF8.self), records).replacingOccurrences(of: "<", with: "\\u003c")
        var page = html
        if let head = page.range(of: "<head[^>]*>", options: .regularExpression) { page.insert(contentsOf: "<meta name=\"statsdirect-report-format\" content=\"1\">", at: head.upperBound) }
        let script = "<script type=\"application/json\" id=\"statsdirect-report-data\">" + block + "</script>"
        if let end = page.range(of: "</body>", options: .backwards) { page.insert(contentsOf: script, at: end.lowerBound) } else { page += script }
        return page
    }
    /// The inner markup of each result's block (`article.report-entry`) in an exported page, by the block's id, parsed by the report's
    /// own web view in the isolated world the export runs in, in page order; nil when it cannot be parsed.
    /// The result blocks of a captured page, in order; `blank` marks one with no words and nothing else to show.
    func exportedBlocks(_ doc: Document, in html: String) async -> [(id: String, html: String, blank: Bool)]? {
        await withCheckedContinuation { continuation in
            doc.web.callAsyncJavaScript("return [...new DOMParser().parseFromString(html,'text/html').querySelectorAll('article.report-entry[id]')].map(a=>[a.id,a.innerHTML,a.textContent.trim()===''&&!a.querySelector('img,svg,canvas,picture,video,audio,object,embed,iframe,table,hr,math,input,textarea,select')?'blank':''])",
                                        arguments: ["html": html], in: nil, in: .defaultClient) { result in
                guard let rows = (try? result.get()) as? [[String]], rows.allSatisfy({ $0.count == 3 }) else { continuation.resume(returning: nil); return }
                continuation.resume(returning: rows.map { (id: $0[0], html: $0[1], blank: $0[2] == "blank") })
            }
        }
    }
}

/// A results block with each quoted record token (`"statsdirect-record-…"`) replaced by the record's own text, in one pass. A token
/// that is not one of `records` (text in a result that only looks like one) is left as it is.
func recordsInserted(_ block: String, _ records: [String: String]) -> String {
    guard !records.isEmpty else { return block }
    let bytes = Array(block.utf8), marker = Array("\"statsdirect-record-".utf8)
    var out: [UInt8] = []; out.reserveCapacity(bytes.count + records.values.reduce(0) { $0 + $1.utf8.count })
    var i = 0
    while i < bytes.count {
        if bytes[i] == 0x22, i + marker.count <= bytes.count, bytes[i..<(i + marker.count)].elementsEqual(marker),
           let close = bytes[(i + marker.count)...].firstIndex(of: 0x22),
           let record = records[String(decoding: bytes[(i + 1)..<close], as: UTF8.self)] {
            out.append(contentsOf: record.utf8); i = close + 1
        } else { out.append(bytes[i]); i += 1 }
    }
    return String(decoding: out, as: UTF8.self)
}

/// WebKit's print pipeline paginates tables and retains vector charts. createPDF alone produces a single tall page.
@MainActor final class ReportPDFPrinter: NSObject, WKNavigationDelegate {
    private var web: WKWebView!
    private var continuation: CheckedContinuation<Data,Error>?
    private var keepAlive: ReportPDFPrinter?
    private var timeout: DispatchWorkItem?
    private let folder=FileManager.default.temporaryDirectory.appendingPathComponent("StatsDirect-PDF-"+UUID().uuidString)
    private var file: URL { folder.appendingPathComponent("report.pdf") }
    static func render(_ html: String) async throws -> Data {
        let printer=ReportPDFPrinter()
        return try await withCheckedThrowingContinuation { printer.start(html,$0) }
    }
    func start(_ html: String, _ continuation: CheckedContinuation<Data,Error>) {
        self.continuation=continuation; keepAlive=self
        do { try FileManager.default.createDirectory(at:folder,withIntermediateDirectories:true,attributes:[.posixPermissions:0o700]) }
        catch { finish(.failure(error)); return }
        let config=WKWebViewConfiguration(); config.websiteDataStore = .nonPersistent(); config.defaultWebpagePreferences.allowsContentJavaScript=false
        web=WKWebView(frame:NSRect(x:0,y:0,width:698,height:960),configuration:config);web.navigationDelegate=self
        let timer=DispatchWorkItem { [weak self] in self?.finish(.failure(ReportExportError("PDF preparation timed out. Try a smaller report."))) }
        timeout=timer;DispatchQueue.main.asyncAfter(deadline:.now()+60,execute:timer)
        web.loadHTMLString(html,baseURL:nil)
    }
    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        guard continuation != nil else { return }
        let info=NSPrintInfo()
        info.paperSize=NSSize(width:595.28,height:841.89)
        info.topMargin=36;info.bottomMargin=36;info.leftMargin=36;info.rightMargin=36
        info.horizontalPagination = .fit;info.verticalPagination = .automatic
        info.isHorizontallyCentered=false;info.isVerticallyCentered=false
        info.jobDisposition = .save
        info.dictionary()[NSPrintInfo.AttributeKey.jobSavingURL]=file
        let operation=webView.printOperation(with:info)
        operation.showsPrintPanel=false;operation.showsProgressPanel=false
        // The asynchronous callback retains this renderer until all pages have been written.
        operation.runModal(for:NSApp.mainWindow ?? NSWindow(),delegate:self,didRun:#selector(printed(_:success:contextInfo:)),contextInfo:nil)
    }
    /// WebKit prints from a thread of its own, and AppKit can report the end of the operation there.
    @objc nonisolated func printed(_ operation: NSPrintOperation, success: Bool, contextInfo: UnsafeMutableRawPointer?) {
        Task { @MainActor in self.completed(success) }
    }
    private func completed(_ success: Bool) {
        guard continuation != nil else { return }
        do {
            guard success else { throw ReportExportError("PDF printing did not complete.") }
            let data=try Data(contentsOf:file)
            guard let pdf=PDFDocument(data:data),pdf.pageCount>0 else { throw ReportExportError("No PDF pages were produced.") }
            finish(.success(data))
        } catch { finish(.failure(error)) }
    }
    func webView(_ webView: WKWebView, didFail navigation: WKNavigation!, withError error: Error) { finish(.failure(error)) }
    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) { finish(.failure(error)) }
    private func finish(_ result: Result<Data,Error>) {
        guard let pending=continuation else { return };continuation=nil
        timeout?.cancel();web?.stopLoading();web?.navigationDelegate=nil
        try? FileManager.default.removeItem(at:folder)
        pending.resume(with:result);keepAlive=nil
    }
}

/// An advisory lock on a folder, which every copy of StatsDirect takes before it checks a file there and replaces it: a report saved
/// over its own file (reliability audit D1) and the Learning record (D4). The folder, unlike the file, is the same before and after
/// the replacement. It is opened for search alone, so a folder that may be written but not listed is locked too. A folder that cannot
/// be locked is not written without the lock: Unavailable is thrown instead (Codex's retest). On a drive that cannot lock a folder,
/// such as an SMB share, the lock is a file on this Mac named for the folder (FileReplacement.folderLock).
enum FolderLock {
    struct Unavailable: LocalizedError {
        var errorDescription: String? { "StatsDirect could not lock the folder it saves in, so nothing there was replaced." }
    }
    /// Tests make every folder unlockable, as on a volume without such locks.
    static var unavailableForTesting = false
    private static func openFolder(_ folder: URL) throws -> Int32 {
        let descriptor = unavailableForTesting ? -1 : FileReplacement.folderLock(folder)
        guard descriptor >= 0 else { throw Unavailable() }
        return descriptor
    }
    @MainActor static func holding<T>(folderOf url: URL, timeout: TimeInterval = 20, _ body: () throws -> T) async throws -> T {
        let folder = try openFolder(url.deletingLastPathComponent())
        defer { close(folder) }
        let deadline = Date().addingTimeInterval(timeout)
        while flock(folder, LOCK_EX | LOCK_NB) != 0 {
            guard errno == EWOULDBLOCK || errno == EINTR else { throw Unavailable() }
            guard Date() < deadline else { throw ReportExportError("Another copy of StatsDirect is saving a report in this folder. Save again in a moment.") }
            try await Task.sleep(nanoseconds: 50_000_000)
        }
        return try body()
    }
    /// The same lock for a small file written at once, waiting up to `timeout` for another copy of StatsDirect to finish.
    static func holdingNow<T>(_ folder: URL, timeout: TimeInterval = 5, _ body: () throws -> T) throws -> T {
        let locked = try openFolder(folder)
        defer { close(locked) }
        let deadline = Date().addingTimeInterval(timeout)
        while flock(locked, LOCK_EX | LOCK_NB) != 0 {
            guard errno == EWOULDBLOCK || errno == EINTR else { throw Unavailable() }
            guard Date() < deadline else { throw ReportExportError("Another copy of StatsDirect is saving in the same folder. Try again in a moment.") }
            usleep(20_000)
        }
        return try body()
    }
}
