import Cocoa
import WebKit

/// Only the worksheet renderer is replaceable. The original engine handle and the
/// exact typed columns it supplied belong to this open document, never to a path.
/// No recovery file, cell log or provider message is written outside this process.
@MainActor
final class WorksheetRecovery {
    let token = UUID().uuidString
    let baseline: [String: Any]
    private var images: [String: Data] = [:]
    private var imageBytes = 0
    private var stepBytes = 0
    private(set) var steps: [String] = []
    private static let imageLimit = 64 * 1024 * 1024
    private static let journalLimit = 4 * 1024 * 1024
    private static let totalLimit = 128 * 1024 * 1024
    private static let live = NSHashTable<WorksheetRecovery>.weakObjects()

    init(_ baseline: [String: Any]) {
        self.baseline = baseline
        Self.live.add(self)
    }
    private func permits(_ bytes: Int) -> Bool {
        Self.live.allObjects.reduce(bytes) { $0 + $1.imageBytes + $1.stepBytes } <= Self.totalLimit
    }
    func capture(_ id: String, data: Data) -> Bool {
        guard images[id] == nil, data.count <= Self.imageLimit - imageBytes, permits(data.count) else { return false }
        images[id] = data
        imageBytes += data.count
        return true
    }
    func append(_ body: [String: Any], version: Int) -> Bool {
        guard version == steps.count, steps.count < 512,
              body["recoveryToken"] as? String == token,
              body["recoverySequence"] as? Int == version + 1,
              let patch = body["recoveryStep"] as? String, !patch.isEmpty else { return false }
        let n = patch.utf8.count
        guard n <= 1024 * 1024, n <= Self.journalLimit - stepBytes, permits(n) else { return false }
        steps.append(patch)
        stepBytes += n
        return true
    }
    func prepare(_ target: Document) -> Bool {
        guard var sheets = baseline["sheets"] as? [[String: Any]], !sheets.isEmpty else { return false }
        let snapshot = SnapshotStore.shared
        for i in sheets.indices {
            guard let address = sheets[i]["snapshot"] as? String else { continue }
            guard let id = URL(string: address)?.lastPathComponent, address == snapshot.url(for: id),
                  let bytes = images[id] else { return false }
            let next = snapshot.registerRecovery(bytes, for: target.web)
            target.snapshotIDs.append(next)
            sheets[i]["snapshot"] = snapshot.url(for: next)
        }
        var data = baseline
        data["name"] = target.workbookName
        data["sheets"] = sheets
        data["recoverySteps"] = steps
        target.pendingWorkbook = data
        // Data and strings share storage until mutated. Never admit messages from the old page.
        let next = WorksheetRecovery(baseline)
        next.images = images
        next.imageBytes = imageBytes
        next.steps = steps
        next.stepBytes = stepBytes
        target.worksheetRecovery = next
        target.gridVersion = steps.count
        return true
    }
}

extension Document {
    var canRecoverWorksheet: Bool {
        guard gridUnavailable, gridDirty, pendingWorkbook == nil, let recovery = worksheetRecovery else { return false }
        // The version increments once more when the stopped worksheet is retired.
        return !recovery.steps.isEmpty && recovery.steps.count + 1 == gridVersion
    }
}

extension Viewer {
    @objc func recoverWorksheet(_ button: NSButton) {
        guard let old = active, old.id == button.identifier?.rawValue, old.canRecoverWorksheet,
              let recovery = old.worksheetRecovery else { return }
        guard !old.fileBusy else { status.stringValue = "Wait for the current save to finish, then try again."; return }
        // Keep the new page out of all document pickers and sharing scopes until
        // every recorded step has applied. Give it a fresh identity and no path.
        let title = old.recoveredCopy ? old.title : "Recovered – " + old.title
        let doc = Document(kind: "grid", title: title, access: root)
        doc.workbookName = old.recoveredCopy ? old.workbookName : "Recovered – " + old.workbookName
        doc.recoveredCopy = true
        doc.recoveryParent = old
        old.fileBusy = true
        restoringGrids.append(doc)
        guard recovery.prepare(doc) else { abandonWorksheetRecovery(doc); return }
        let url = root.appendingPathComponent("Grid/index.html")
        doc.initialURL = url
        doc.web.configuration.userContentController.add(self, name: "statsDirectGrid")
        openFormulaChannel(doc)
        doc.web.navigationDelegate = self
        doc.web.uiDelegate = self
        status.stringValue = "Restoring worksheet edits…"
        doc.web.loadFileURL(url, allowingReadAccessTo: root)
        DispatchQueue.main.asyncAfter(deadline: .now() + 90) { [weak self, weak doc] in
            if let doc, doc.recoveryParent != nil { self?.abandonWorksheetRecovery(doc) }
        }
    }

    func abandonWorksheetRecovery(_ doc: Document) {
        guard let previous = doc.recoveryParent else { return }
        doc.recoveryParent = nil
        restoringGrids.removeAll { $0 === doc }
        doc.web.navigationDelegate = nil
        doc.web.configuration.userContentController.removeScriptMessageHandler(forName: "statsDirectGrid")
        closeFormulaChannel(doc)
        doc.web.stopLoading()
        for id in doc.snapshotIDs { SnapshotStore.shared.forget(id) }
        doc.snapshotIDs = []
        doc.worksheetRecovery = nil
        previous.fileBusy = false
        status.stringValue = "Recovery did not finish. Your saved file is unchanged. You can try again."
    }

    func finishWorksheetRecovery(_ doc: Document, result: Result<Any, Error>) {
        guard let old = doc.recoveryParent, old.canRecoverWorksheet, old.fileBusy,
              documents.contains(where: { $0 === old }), let recovery = doc.worksheetRecovery,
              let reply = (try? result.get()) as? [String: Any],
              reply["replayed"] as? Int == recovery.steps.count,
              reply["recoveryToken"] as? String == recovery.token,
              recovery.steps.count == doc.gridVersion, doc.gridVersion + 1 == old.gridVersion
        else { abandonWorksheetRecovery(doc); return }
        let show = active === old
        doc.pendingWorkbook = nil
        doc.recoveryParent = nil
        restoringGrids.removeAll { $0 === doc }
        doc.gridDirty = true
        doc.workbookID = old.workbookID
        old.workbookID = nil
        doc.hasGraphicalModels = old.hasGraphicalModels
        doc.graphicalModelsWarning = old.graphicalModelsWarning
        old.fileBusy = false
        documents.append(doc)
        tabs.addTabViewItem(doc.item)
        if show { tabs.selectTabViewItem(doc.item) }
        remove(old)
        updateWindowMenu()
        worksheetAI?.refreshWorksheetState(doc)
        gridStatus(doc, "Recovered worksheet. Check the last edit and save a new workbook.")
        if show { status.stringValue = "Restored the worksheet edits received before the interruption." }
    }
}
