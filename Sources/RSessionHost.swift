import Cocoa

// Saving and opening R sessions (the .sdrsession file shared with Windows 5.4.10; RSessionFile.swift), and the question
// asked when an R console with work of the user's own is closed or StatsDirect quits.
extension Viewer {
    /// The engine's reader and writer of session files (FullEngine/RSessionFile.cs).
    func rSessionRequest(_ request: [String: Any]) async throws -> [String: Any] {
        try await withCheckedThrowingContinuation { continuation in
            analysisRequest(["rSession": request], entry: "statsdirect_r_script") { continuation.resume(with: $0) }
        }
    }

    @objc func saveRSession() { active?.rConsolePane?.saveSession(as: false) }
    @objc func saveRSessionAs() { active?.rConsolePane?.saveSession(as: true) }

    /// After a session is saved its console is captioned as one opened from that file is: "R Console 1: name.sdrsession".
    func noteRSessionSaved(_ doc: Document, at url: URL) {
        doc.openedFileURL = url
        let console = doc.title.range(of: "^R Console [0-9]+", options: .regularExpression).map { String(doc.title[$0]) + ": " } ?? ""
        retitleDocument(doc, console + url.lastPathComponent)
        noteRecentDocument(url)
    }

    /// Opens a session file in a new R console. Nothing it holds is run: the Script and the earlier Console entries are
    /// shown, a fresh R starts, its packages are attached and its variables loaded. A file this Mac did not write asks
    /// before its variables are loaded, because loading saved R variables can run code.
    func openRSessionURL(_ url: URL) {
        guard InteractiveRConsole.enabled else { showError("This StatsDirect cannot open R sessions."); return }
        let same = url.standardizedFileURL
        if let open = documents.first(where: { $0.rConsolePane?.sessionFileURL?.standardizedFileURL == same }) { tabs.selectTabViewItem(open.item); return }
        status.stringValue = "Opening \(url.lastPathComponent)…"
        Task { @MainActor in
            var folder: URL?
            do {
                let made = try RSessionFolders.make(RSessionFolders.sessionPrefix)
                folder = made
                let answer = try await self.rSessionRequest(["read": ["file": url.path, "folder": made.path]])
                guard var script = answer["script"] as? String else { throw RSessionFailure(message: "The R session could not be read.") }
                let savedEntries: [[String: Any]] = answer["entries"] as? [[String: Any]] ?? []
                let savedPackages: [String] = answer["packages"] as? [String] ?? []
                var contents = RSessionContents(savedUtc: answer["savedUtc"] as? String, entries: savedEntries, workspace: nil,
                                                packages: savedPackages, rVersion: answer["rVersion"] as? String ?? "")
                if let path = answer["workspace"] as? String { contents.workspace = URL(fileURLWithPath: path) }
                if let workspace = contents.workspace, !RSessionTrust.contains(answer["sha256"] as? String ?? "") {
                    let alert = NSAlert(); alert.messageText = "Load this session's R variables?"
                    alert.informativeText = "This R session was not saved by StatsDirect on this computer. Saved R variables can contain code that runs when they are loaded. Load them only if you trust where the file came from."
                    alert.addButton(withTitle: "Load Variables"); alert.addButton(withTitle: "Open Without Variables"); alert.addButton(withTitle: "Cancel")
                    // Open Without Variables is the default, as on Windows: Return never loads variables, and Escape cancels.
                    alert.buttons[0].keyEquivalent = ""; alert.buttons[1].keyEquivalent = "\r"
                    switch await alert.beginSheetModal(for: self.window) {
                    case .alertFirstButtonReturn: break
                    case .alertSecondButtonReturn:
                        try? FileManager.default.removeItem(at: workspace)
                        contents.workspace = nil; contents.variablesDeclined = true
                    default:
                        try? FileManager.default.removeItem(at: made)
                        self.status.stringValue = ""
                        return
                    }
                }
                var data: URL?
                if let path = answer["data"] as? String {
                    // In the editor the script reads its data file where this console keeps it, and the line that names
                    // the file is left out; saving the session puts both back (Windows 5.4.10).
                    let file = URL(fileURLWithPath: path)
                    data = file
                    script = RSessionScriptData.withoutMarker(script)
                    script = RSessionScriptData.replacingLiterals(in: script, valued: RSessionFormat.dataEntry, with: file.path)
                }
                let doc = self.makeRConsole(script: script, title: url.lastPathComponent, saved: true)
                doc.rConsolePane?.adoptSession(contents, file: url, folder: made, data: data)
                self.didOpenDocument(doc, url: url)
                self.status.stringValue = "Opened " + url.lastPathComponent + ". Nothing was run again."
            } catch {
                if let folder { try? FileManager.default.removeItem(at: folder) }
                self.status.stringValue = ""
                self.showError(error.localizedDescription)
            }
        }
    }

    /// The question for an R console with work of the user's own, on closing it and on quitting (Windows 5.4.10). `then`
    /// hears true when the console may go: the session was saved, or the user chose not to save it. A save that does not
    /// happen (R is busy, or the save is cancelled or fails) leaves the console open.
    func askToSaveRSession(_ pane: RConsolePane, then: @escaping @MainActor (Bool) -> Void) {
        let alert = NSAlert(); alert.messageText = "Save this R session?"
        alert.informativeText = "The Script, the Console's output and charts, and R's variables are kept only if you save the session."
        alert.addButton(withTitle: "Save"); alert.addButton(withTitle: "Don't Save"); alert.addButton(withTitle: "Cancel")
        alert.beginSheetModal(for: window) { response in
            if response == .alertFirstButtonReturn { pane.saveSession(as: false, then: then) }
            else { then(response == .alertSecondButtonReturn) }
        }
    }

    /// The R consoles Quit still has to ask about, in tab order.
    private var rSessionsToReview: [Document] {
        documents.filter { $0.rConsolePane.map { $0.hasOwnWork && !$0.discardAtQuit } ?? false }
    }

    /// Quit and the window's close button ask once for each R console with work of the user's own, in tab order, and
    /// Cancel in any of them stops the quit. True when the asking has begun or is under way: `resume` runs once every such
    /// console has been saved or is to be discarded.
    func reviewRSessions(then resume: @escaping @MainActor () -> Void) -> Bool {
        if reviewingRSessions { return true }
        guard !closeApproved, !rSessionsToReview.isEmpty else { return false }
        reviewingRSessions = true
        reviewNextRSession(resume)
        return true
    }
    private func reviewNextRSession(_ resume: @escaping @MainActor () -> Void) {
        guard let doc = rSessionsToReview.first, let pane = doc.rConsolePane else { reviewingRSessions = false; resume(); return }
        tabs.selectTabViewItem(doc.item)
        askToSaveRSession(pane) { [weak self] proceed in
            guard let self else { return }
            if proceed {
                if pane.hasOwnWork { pane.discardAtQuit = true }
                self.reviewNextRSession(resume)
            } else { self.endRSessionReview(); self.cancelStagedUpdate() }
        }
    }
    /// The quit did not go ahead: a later one asks again about every R session.
    func endRSessionReview() {
        reviewingRSessions = false
        for doc in documents { doc.rConsolePane?.discardAtQuit = false }
    }
}
