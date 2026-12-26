import Cocoa
import WebKit
import PDFKit

@main @MainActor
struct GraphicalChecks {
    static var passes = 0

    static func failure(_ name: String) -> NSError {
        NSError(domain: "GraphicalChecks", code: 1, userInfo: [NSLocalizedDescriptionKey: name])
    }

    static func check(_ ok: Bool, _ name: String) throws {
        guard ok else { throw failure(name) }
        passes += 1
        print("PASS: \(name)"); fflush(stdout)
    }

    static func wait(_ name: String, _ condition: @escaping () async throws -> Bool) async throws {
        let deadline = Date().addingTimeInterval(30)
        while !(try await condition()) {
            guard Date() < deadline else { throw failure("Timed out waiting for \(name)") }
            try await Task.sleep(nanoseconds: 50_000_000)
        }
    }

    static func js(_ web: WKWebView, _ body: String) async throws -> Any? {
        try await web.callAsyncJavaScript(body, arguments: [:], in: nil, contentWorld: .page)
    }

    // Launch the AppKit process in a fresh home even when reusing a compiled test app.
    static func isolatedRun() throws -> Int32 {
        let files = FileManager.default
        let root = files.temporaryDirectory.appendingPathComponent("graph-tests-\(UUID().uuidString)", isDirectory: true)
        try files.createDirectory(at: root, withIntermediateDirectories: false)
        defer { try? files.removeItem(at: root) }
        let test = Process()
        test.executableURL = Bundle.main.executableURL
        test.arguments = ["-NSApplicationCrashOnExceptions", "YES", "--run-tests", "--isolated"]
        var env = ProcessInfo.processInfo.environment
        for key in ["HOME", "CFFIXED_USER_HOME", "TMPDIR", "STATSDIRECT_R_FOLDER", "STATSDIRECT_R_WORKING_FOLDER"] {
            env[key] = root.path
        }
        test.environment = env
        try test.run()
        test.waitUntilExit()
        return test.terminationStatus
    }

    static func main() {
        guard CommandLine.arguments.contains("--run-tests") else { print("Use Scripts/test-graphical-models.sh"); exit(2) }
        if !CommandLine.arguments.contains("--isolated") {
            do { exit(try isolatedRun()) }
            catch { print("FAIL: \(error.localizedDescription)"); exit(1) }
        }
        UserDefaults.standard.set(false, forKey: "automaticUpdateChecks")
        UserDefaults.standard.set(true, forKey: "DisableOnlineTutor")
        let app = NSApplication.shared
        app.setActivationPolicy(.regular)
        let viewer = Viewer()
        app.delegate = viewer
        DispatchQueue.global().asyncAfter(deadline: .now() + 240) {
            print("FAIL: native graphical model checks exceeded 240 seconds"); fflush(stdout); exit(1)
        }
        Task { @MainActor in
            do {
                try await run(viewer)
                print("PASS: native graphical model checks (\(passes))"); fflush(stdout); exit(0)
            } catch {
                print("FAIL after \(passes) checks: \(error.localizedDescription)")
                print((error as NSError).userInfo)
                fflush(stdout); exit(1)
            }
        }
        app.run()
    }

    static func load(_ v: Viewer, _ url: URL) async throws -> Document {
        v.window.makeKeyAndOrderFront(nil)
        v.openExcelURL(url)
        try await wait("the native import of \(url.lastPathComponent)") {
            guard let doc = v.active, v.documents.filter({ !$0.isDiagram }).count == 1, doc.workbookName == url.lastPathComponent,
                  doc.gridPageReady, !doc.gridUnavailable, doc.pendingWorkbook == nil, !doc.web.isLoading else { return false }
            return try await js(doc.web, "return window.statsDirectGrid?.graphicalSheets()?.length > 0") as? Bool == true
        }
        guard let doc = v.active else { throw failure("Missing imported workbook") }
        return doc
    }

    // Exercise the real model editor -> native host -> Grid round trip. A UI refresh must
    // never validate a request captured by an older picker, even with the same file name.
    static let bridge = """
        const send = request => window.webkit.messageHandlers.graphicalModels.postMessage(request);
        const refused = request => send(request).then(() => false, () => true);
        const [book] = await send({action:'catalog'});
        const sheets = await send({...book,action:'sheets'});
        const sheet = sheets[0];
        const read = (row,from,to) => ({...book,action:'headings',sheet,row,from,to});
        """

    static func run(_ v: Viewer) async throws {
        try await wait("startup worksheet") {
            guard v.finishedLaunching, let doc = v.active else { return false }
            return doc.kind == "grid" && doc.gridPageReady && doc.pendingWorkbook == nil && !doc.web.isLoading
        }
        try check(!v.automaticUpdates && v.updateCheckTask == nil && v.documents.count == 1, "Offline startup with a single worksheet")
        guard let graphics = NSApp.mainMenu?.items.first(where: { $0.submenu?.title == "Graphics" })?.submenu,
              let i = graphics.items.firstIndex(where: { $0.title == "Graphical Model Designer" }),
              i > 1, i + 2 < graphics.items.count else { throw failure("Graphics menu position") }
        let items = graphics.items
        try check(items.filter { $0.title == "Graphical Model Designer" }.count == 1 &&
                  items[i-2].title == "Forest (Meta-analysis)" && items[i-1].title == "Funnel (Compare Units)" &&
                  items[i+1].title == "Histogram" &&
                  items[i+2].title == "Histogram (Text)", "Graphical Model Designer occurs once between Funnel and both Histogram commands, as on Windows")
        try check(items[i-1].representedObject as? String == "FunnelPlot" && items[i-1].action == #selector(Viewer.openAnalysisOperation(_:)) &&
                  items[i+1].representedObject as? String == "HistogramPlot" &&
                  items[i+2].representedObject as? String == "HistogramPlotText" &&
                  [items[i+1], items[i+2]].allSatisfy { $0.action == #selector(Viewer.openAnalysisOperation(_:)) },
                  "The funnel and both histogram commands open their analyses")
        let commands = v.worksheetCommands + v.worksheetAIMethods
        try check(v.worksheetAIMethods.contains { $0.id == "TPaired" } &&
                  !commands.contains { [$0.id, $0.label, $0.title].contains { $0.replacingOccurrences(of: " ", with: "").lowercased().hasPrefix("graphicalmodel") } },
                  "The worksheet and AI catalogues retain paired t and omit the local editor")
        for doc in v.documents { v.remove(doc) }
        if let directory = ProcessInfo.processInfo.environment["STATSDIRECT_DAG_BOOK_TESTS"] {
            return try await workbookChecks(v,directory)
        }
        graphics.update()
        try check(v.active == nil && v.documents.isEmpty && items[i].isEnabled && v.validateMenuItem(items[i]),
                  "The menu command is enabled with no workbook")
        graphics.performActionForItem(at: i)
        try await wait("the editor in its tab") { v.graphicalModels?.ready == true && v.graphicalModels?.window?.isVisible == true }
        guard let opened = v.graphicalModels else { throw failure("Missing model editor") }
        try check(try await js(opened.web, """
            return (await window.webkit.messageHandlers.graphicalModels.postMessage({action:'catalog'})).length === 0;
            """) as? Bool == true, "A blank editor opens without a workbook")
        let editor = try await fileChecks(v, try await tabChecks(v, opened))
        let web = editor.web
        guard let testGraph = Bundle.main.url(forResource:"windows-return", withExtension:"json", subdirectory:"GraphicalFixtures") else { throw failure("Missing return file") }
        let model = try editor.read(testGraph)
        let detached = try await web.callAsyncJavaScript("""
            statsDirectDAG.openText(text);
            const label = document.getElementById('title');
            label.value='Detached diagram';
            label.dispatchEvent(new Event('change'));
            const changed=JSON.parse(statsDirectDAG.encode()).title==='Detached diagram';
            document.getElementById('undo').click();
            const ok=changed && text===statsDirectDAG.encode() &&
                JSON.parse(text).nodes.every(n=>statsDirectDAG.place(n.id)!=='same');
            document.getElementById('new').click();
            return ok;
            """,arguments:["text":model],in:nil,contentWorld:.page)
        try check(detached as? Bool == true, "A Windows-edited file opens without a workbook and allows editing and Undo, with no column said to be found")
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: root) }
        func fixture(_ name: String) throws -> URL {
            guard let url = Bundle.main.url(forResource: name, withExtension: nil, subdirectory: "GraphicalFixtures") else {
                throw failure("Missing fixture \(name)")
            }
            let target = root.appendingPathComponent(name)
            try FileManager.default.copyItem(at: url, to: target)
            return target
        }

        let copy = try await load(v, fixture("10x10.xls"))
        try check(copy.workbookDataCopy, "Legacy XLS opens as a values-only workbook")
        try check(try await js(web, bridge + """
            const result = await send(read(0,'A','B'));
            return sheet.lettersOnly && await refused(read(1,'A','B')) &&
                result.entries.map(e=>e.column).join(',') === 'A,B' && result.entries.every(e=>!e.heading);
            """) as? Bool == true, "A values-only import allows column letters and refuses heading cells")
        v.remove(copy)
        let url = try fixture("Headings.xlsx")
        let original = try Data(contentsOf: url)
        let doc = try await load(v, url)
        let revision = doc.gridVersion
        try check(!doc.workbookDataCopy && !doc.gridDirty && v.active === doc, "Native Excel sheet imported without converting to a data copy")
        try check(try await js(web, bridge + """
            return book.active && book.available && book.name === 'Headings.xlsx' &&
                sheets.length === 2 && sheet.name === 'Study' && sheet.active && !sheet.hidden && !sheet.lettersOnly &&
                sheet.columns === 17 && sheets[1].name === 'Private' && sheets[1].hidden;
            """) as? Bool == true, "Picker identifies active Study sheet and hidden Private sheet")
        try check(try await js(web, bridge + """
            const q = read(1,'A','P');
            return await refused({...q, sheet:sheets[1]}) && await refused({...q, sheet:{...sheet, version:sheet.version+1}}) &&
                await refused({...q, sheet:{...sheet, revision:sheet.revision+1}}) && await refused({...q, name:'Different.xlsx'});
            """) as? Bool == true, "Hidden sheet, stale grid versions and wrong workbook name are refused")
        let result = try await js(web, bridge + """
            window.oldRequest = read(1,'A','P');
            const result = await send(window.oldRequest);
            if (result.sheet !== 'Study' || result.version !== sheet.version || result.revision !== sheet.revision)
                throw Error('Wrong sheet or version');
            return result.entries;
            """)
        guard let entries = result as? [[String:String]] else { throw failure("No heading entries") }
        try check(entries.map { $0["column"] ?? "" } == "ABCDEFGHIJKLMNOP".map(String.init), "Only A through P returned, in order")
        try check(entries.prefix(7).map { $0["heading"] ?? "?" } == ["Prior score","Coaching","Practice","Exam score","Survey reply","Coaching",""],
                  "Exact headings, duplicate labels and a genuine blank survive the bridge")
        try check(entries.map { $0["skipped"] ?? "?" } ==
                  ["","","","","","","","Hidden","Merged","Merged","Formula","Error","Too long","","Formula","Formula"],
                  "Hidden, merged, formula, array dependent, Excel error and 513-unit headings are excluded")
        try check(entries[13]["heading"]?.utf16.count == 512 && !String(describing: entries).contains("SENTINEL") &&
                  entries.allSatisfy { $0["skipped"] == "" || $0["heading"] == "" },
                  "512 UTF-16 units allowed and no skipped or neighbouring value returned")
        try check(try await js(web, bridge + """
            const filtered = await send(read(2,'A','P')), letters = await send(read(0,'A','P'));
            return filtered.entries.length === 16 && filtered.entries.every(e=>e.skipped==='Hidden'&&!e.heading) &&
                letters.entries.length === 16 && letters.entries.every(e=>!e.heading && e.skipped===(e.column==='H'?'Hidden':''));
            """) as? Bool == true, "Filtered row never returns values and row 0 keeps hidden-column protection")
        let clean = try await js(doc.web, "return !statsDirectGrid.isWorkbookEdited()") as? Bool
        try check(clean == true && !doc.gridDirty && doc.gridVersion == revision && v.active === doc,
                  "Heading reads leave the worksheet active and unedited")
        _ = try await js(doc.web, "statsDirectGrid.setCellText({col:0,row:0,text:'Revised prior'});return true;")
        try await wait("A1 edit") { doc.gridVersion > revision && doc.gridDirty && !doc.gridValuePending }
        try check(try await js(web, bridge + """
            return await refused(window.oldRequest) && await refused({...window.oldRequest, revision:book.revision}) &&
                (await send(read(1,'A','A'))).entries[0].heading === 'Revised prior';
            """) as? Bool == true, "Changed heading rejects both stale workbook and stale sheet before a fresh read")
        v.remove(doc)
        let fresh = try await load(v, url)
        try check(try await js(web, bridge + """
            return await refused(window.oldRequest) && (await send(read(1,'A','A'))).entries[0].heading === 'Prior score';
            """) as? Bool == true, "Same-name reopen leaves the old document request invalid")
        try check(try Data(contentsOf: url) == original && !fresh.gridDirty && v.active === fresh && v.documents.filter({ !$0.isDiagram }).count == 1,
                  "The source file is byte-identical and only its pristine worksheet is open")
        try await selectionChecks(v, editor, fresh)
        editor.show()
        try await wait("the diagram's tab in front again") { editor.inFront && editor.window?.isKeyWindow == true }
        try await editorChecks(v, editor, fresh)
    }
}
