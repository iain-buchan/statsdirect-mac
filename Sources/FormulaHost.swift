import Cocoa
import WebKit

// The formula engine of the worksheet page. The workbook reader opens a session of the engine for every .xlsx it reads
// (FullEngine/WorkbookFormulaSession.cs); any other worksheet gets one here, when the first formula is typed in it. The page
// sends its session each edit (Grid/formula-session.mjs) and shows its results (Grid/engine-calculation.mjs).
//
// The page reaches the session through this channel. A request goes to the session of the workbook its own document shows:
// the page names no workbook, so it can reach no other. The environment variable STATSDIRECT_FORMULA_ENGINE set to "off"
// leaves the engine out: formulas are then neither calculated nor typed. With STATSDIRECT_FORMULA_LOG naming a file, what
// the page notes of the session's work (times taken, and anything that ended the session) is added to that file, a line of
// JSON at a time.
private typealias FormulaFunction = @convention(c) (UnsafePointer<CChar>?, UnsafePointer<CChar>?) -> UnsafeMutablePointer<CChar>?
private typealias FormulaFreeFunction = @convention(c) (UnsafeMutablePointer<CChar>?) -> Void
// One request at a time, apart from the reading and saving of workbooks: a long save keeps no edit waiting.
private let formulaQueue = DispatchQueue(label: "StatsDirect.Formula", qos: .userInitiated)

@MainActor final class FormulaChannel: NSObject, WKScriptMessageHandlerWithReply {
    static let name = "statsDirectFormula"
    static let enabled = ProcessInfo.processInfo.environment["STATSDIRECT_FORMULA_ENGINE"] != "off"
    private weak var viewer: Viewer?
    private var functions: (invoke: FormulaFunction, free: FormulaFreeFunction)?
    private var log: FileHandle?

    init(viewer: Viewer) {
        self.viewer = viewer
        if let path = ProcessInfo.processInfo.environment["STATSDIRECT_FORMULA_LOG"], !path.isEmpty {
            if !FileManager.default.fileExists(atPath: path) { FileManager.default.createFile(atPath: path, contents: nil) }
            log = FileHandle(forWritingAtPath: path)
            _ = try? log?.seekToEnd()
        }
    }

    private func engine() -> (invoke: FormulaFunction, free: FormulaFreeFunction)? {
        if let functions { return functions }
        guard let viewer else { return nil }
        if viewer.libraryHandle == nil {
            viewer.libraryHandle = dlopen(Bundle.main.bundleURL.appendingPathComponent("Contents/Frameworks/StatsDirectEngine.dylib").path, RTLD_NOW | RTLD_LOCAL)
        }
        guard let handle = viewer.libraryHandle, let invoke = dlsym(handle, "statsdirect_formula"), let free = dlsym(handle, "statsdirect_formula_free") else { return nil }
        functions = (unsafeBitCast(invoke, to: FormulaFunction.self), unsafeBitCast(free, to: FormulaFreeFunction.self))
        return functions
    }

    func userContentController(_ userContentController: WKUserContentController, didReceive message: WKScriptMessage,
                               replyHandler reply: @escaping @MainActor @Sendable (Any?, String?) -> Void) {
        guard message.name == Self.name, message.frameInfo.isMainFrame, let viewer, let web = message.webView, let doc = viewer.document(for: web), doc.kind == "grid",
              web.url?.standardizedFileURL == viewer.root.appendingPathComponent("Grid/index.html").standardizedFileURL,
              let body = message.body as? [String: Any] else { reply(nil, "The formula session is not available here."); return }
        if let line = body["log"] as? String {
            if let log, line.utf8.count <= 1 << 20, !line.contains("\n") {
                let stamp = String(format: "%.3f", Date().timeIntervalSince1970)
                log.write(Data(("{\"at\":\(stamp),\"workbook\":\((doc.formulaSessionID ?? doc.workbookID).map { "\"\($0)\"" } ?? "null"),\"entry\":\(line)}\n").utf8))
            }
            reply(nil, nil)
            return
        }
        if let stored = body["open"] as? String {
            openSession(doc, snapshot: stored, viewer: viewer, reply: reply)
            return
        }
        // A worksheet that is being restored has its workbook only when all its edits are back (WorksheetRecovery.swift).
        guard let request = body["request"] as? String, let id = doc.formulaSessionID ?? doc.workbookID ?? doc.recoveryParent?.workbookID, let functions = engine() else { reply(nil, "The formula session is not available."); return }
        let asked = DispatchTime.now().uptimeNanoseconds
        formulaQueue.async {
            let began = DispatchTime.now().uptimeNanoseconds
            let pointer = id.withCString { workbook in request.withCString { functions.invoke(workbook, $0) } }
            let answer = pointer.map { String(cString: $0) }
            if let pointer { functions.free(pointer) }
            let ended = DispatchTime.now().uptimeNanoseconds
            DispatchQueue.main.async {
                guard let answer else { reply(nil, "The formula engine could not start."); return }
                // hostMs: inside the engine, with the reply made into text; waitMs: before the engine was free to begin.
                reply(["reply": answer, "hostMs": Double(ended - began) / 1e6, "waitMs": Double(began - asked) / 1e6], nil)
            }
        }
    }

    // A session with the values that the page has stored as a snapshot. The formulas follow as edits (Grid/formula-session.mjs, begin).
    private func openSession(_ doc: Document, snapshot: String, viewer: Viewer, reply: @escaping @MainActor @Sendable (Any?, String?) -> Void) {
        guard let file = SnapshotStore.shared.file(for: snapshot) else { reply(nil, "The worksheet could not be read."); return }
        let id = UUID().uuidString
        viewer.closeFormulaSession(doc)
        doc.formulaSessionID = id
        viewer.workbookRequest(["action": "session", "id": id, "snapshot": file.path, "region": WorksheetRegion.formulas()]) { result in
            SnapshotStore.shared.forget(snapshot)
            switch result {
            case .success(let answer): reply(answer["formulaSession"], nil)
            case .failure(let error): reply(nil, error.localizedDescription)
            }
        }
    }
}

extension Viewer {
    // The way from the page of a worksheet to the formula engine. Every such page needs it before it loads.
    func openFormulaChannel(_ doc: Document) {
        guard FormulaChannel.enabled else { return }
        let channel = formulaChannel ?? FormulaChannel(viewer: self)
        formulaChannel = channel
        doc.web.configuration.userContentController.addScriptMessageHandler(channel, contentWorld: .page, name: FormulaChannel.name)
    }

    func closeFormulaChannel(_ doc: Document) {
        closeFormulaSession(doc)
        guard FormulaChannel.enabled else { return }
        doc.web.configuration.userContentController.removeScriptMessageHandler(forName: FormulaChannel.name, contentWorld: .page)
    }

    // The session that openSession made for a worksheet. That of a workbook read from a file goes with the workbook.
    func closeFormulaSession(_ doc: Document) {
        guard let id = doc.formulaSessionID else { return }
        doc.formulaSessionID = nil
        workbookRequest(["action": "close", "id": id]) { _ in }
    }
}
