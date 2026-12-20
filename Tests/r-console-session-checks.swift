import Cocoa
import CryptoKit
import WebKit

// Conditions are built in short typed statements: the hosted runner's older compiler gives up on long ones.
extension RConsoleIntegrationTests {
    @MainActor static func sheetButton(_ viewer: Viewer, _ title: String) -> NSButton? {
        func find(_ view: NSView) -> NSButton? {
            if let button = view as? NSButton, button.title == title { return button }
            for child in view.subviews { if let found = find(child) { return found } }
            return nil
        }
        return viewer.window.attachedSheet?.contentView.flatMap(find)
    }
    @MainActor static func sheetText(_ viewer: Viewer) -> String {
        func texts(_ view: NSView) -> [String] {
            var found: [String] = []
            if let field = view as? NSTextField { found.append(field.stringValue) }
            for child in view.subviews { found += texts(child) }
            return found
        }
        guard let content = viewer.window.attachedSheet?.contentView else { return "" }
        return texts(content).joined(separator: "\n")
    }
    @MainActor static func answerSheet(_ viewer: Viewer, _ title: String, expecting text: String) async throws {
        try await wait("the question \"" + text + "\"") { sheetText(viewer).contains(text) && sheetButton(viewer, title) != nil }
        sheetButton(viewer, title)?.performClick(nil)
        try await wait("the question to close after " + title) { viewer.window.attachedSheet == nil }
    }
    static func sha256(_ url: URL) throws -> String {
        SHA256.hash(data: try Data(contentsOf: url)).map { String(format: "%02x", $0) }.joined()
    }
    static func sessionEntries(_ list: [[String: Any]], _ key: String, _ value: String) -> [[String: Any]] {
        list.filter { $0[key] as? String == value }
    }
    static func anyText(_ list: [[String: Any]], containing part: String) -> Bool {
        for entry in list { if let text = entry["text"] as? String, text.contains(part) { return true } }
        return false
    }
    static func anyText(_ list: [[String: Any]], equal whole: String) -> Bool {
        for entry in list { if let text = entry["text"] as? String, text == whole { return true } }
        return false
    }
    @MainActor static func transcript(_ doc: Document) async throws -> [[String: Any]] {
        try await snapshot(doc)["transcript"] as? [[String: Any]] ?? []
    }

    /// R sessions (.sdrsession, shared with Windows 5.4.10): what the host adds to the file, then a real console saved,
    /// closed, opened again with its variables, opened from elsewhere with the question about variables, and a script
    /// that reads a worksheet data file as Windows writes it.
    @MainActor static func consoleSessionChecks(_ viewer: Viewer) async throws -> [URL] {
        let originalIDs = Set(viewer.documents.map(\.id))
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("StatsDirect-console-sessions-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        var directories: [URL] = [], completed = false
        defer {
            if !completed { sessionFolders += directories }
            if let sheet = viewer.window.attachedSheet { viewer.window.endSheet(sheet, returnCode: .cancel) }
            for doc in viewer.documents.filter({ !originalIDs.contains($0.id) }) { doc.rConsolePane?.shutdown(); viewer.remove(doc) }
            try? FileManager.default.removeItem(at: folder)
        }
        try sessionFormatChecks(folder)

        // --- A console of the user's own, saved
        let doc = viewer.makeRConsole(script: "# A script StatsDirect made.\nmade <- 1\n", saved: true)
        guard let pane = doc.rConsolePane else { throw LegacyReportError("The session fixture did not create an R console") }
        try await makeConsoleVisible(viewer, doc); try await ready(doc)
        if let directory = pane.session.sessionFolder { directories.append(directory) }
        try check(!pane.hasOwnWork && pane.closeQuestion == .none && pane.sessionFileURL == nil, "a console showing only the script StatsDirect made has no work of the user's own")
        try await console(doc, "kept <- 41 + 1; cat('SESSION_OUT', kept, '\\n')"); try await expectOutput(doc, "SESSION_OUT 42")
        try await console(doc, "plot(1:3, main = 'SESSION_CHART')")
        try await wait("the session's chart") {
            let plots = sessionEntries(try await transcript(doc), "kind", "plot")
            return plots.isEmpty ? false : try await readyState(doc)
        }
        try check(pane.hasOwnWork && pane.closeQuestion == .session, "a Console command adds to the Script, which is work of the user's own")
        let file = folder.appendingPathComponent("My analysis.sdrsession")
        try await console(doc, "Sys.sleep(1.5)")
        try await wait("R to be busy") { pane.session.state != "ready" }
        var refused: Bool?
        pane.writeSession(to: file, chosen: ChosenName(file)) { refused = !$0 }
        try await wait("the refusal of a save while R is busy") { refused != nil }
        let busyNotices = sessionEntries(try await transcript(doc), "kind", "notice")
        let saidBusy: Bool = anyText(busyNotices, equal: "R is busy or is waiting for an answer. Finish or stop that command first.")
        let nothingWritten: Bool = !FileManager.default.fileExists(atPath: file.path)
        try check(refused == true && nothingWritten && pane.hasOwnWork && saidBusy,
                  "while R is busy nothing is written, and the Console says so in the words Windows uses")
        try await wait("R to be idle again") { try await readyState(doc) }
        var savedOK: Bool?
        pane.writeSession(to: file, chosen: ChosenName(file)) { savedOK = $0 }
        try await wait("the session to be saved", seconds: 40) { savedOK != nil }
        let firstHash = try sha256(file)
        let bound: Bool = pane.sessionFileURL == file && doc.openedFileURL == file
        let captioned: Bool = doc.title.hasPrefix("R Console ") && doc.title.hasSuffix(": My analysis.sdrsession")
        let settled: Bool = !pane.hasOwnWork && !pane.savingSession && !doc.fileBusy
        try check(savedOK == true && bound && captioned && settled && RSessionTrust.contains(firstHash),
                  "a saved session leaves no unsaved work, captions its console with the file's name and is listed as written here")
        let readFolder = folder.appendingPathComponent("read-1")
        let first = try await viewer.rSessionRequest(["read": ["file": file.path, "folder": readFolder.path]])
        let firstEntries = first["entries"] as? [[String: Any]] ?? []
        let firstTitle: String = first["title"] as? String ?? ""
        try check(first["script"] as? String == pane.sourceText && first["platform"] as? String == "mac" && firstTitle == "My analysis",
                  "the file holds the Script as the editor has it, the file's name as its title, and says which platform wrote it")
        let firstInputs = sessionEntries(firstEntries, "type", "input")
        let firstCommand: Bool = (firstInputs.first?["text"] as? String ?? "").hasPrefix("kept <- 41 + 1") && firstInputs.first?["run"] as? Int == 1
        let firstOutput: Bool = anyText(sessionEntries(firstEntries, "type", "output"), containing: "SESSION_OUT 42")
        let firstCharts: Int = sessionEntries(firstEntries, "type", "chart").count
        let firstVersion: String = first["rVersion"] as? String ?? ""
        let firstPackages: [String] = first["packages"] as? [String] ?? []
        let attached: Bool = firstPackages.last == "base" && firstPackages.contains("stats") && firstPackages.contains("methods")
        let firstVariables: Bool = first["workspace"] is String && firstVersion.contains(".") && attached
        try check(firstCommand && firstOutput && firstCharts == 1 && firstVariables,
                  "the file holds the Console's commands, output and chart, R's variables, and the packages R had attached, newest first")
        let savedNotice: Bool = anyText(sessionEntries(try await transcript(doc), "kind", "notice"), equal: "(the R session is saved as My analysis.sdrsession)")
        try check(savedNotice, "the Console says the session is saved, in the words Windows uses")

        // --- The question on closing and on quitting
        try await console(doc, "second <- 2"); try await wait("the second command") { pane.hasOwnWork }
        try await wait("R to be idle after the second command") { try await readyState(doc) }
        viewer.closeDocument(doc)
        try await answerSheet(viewer, "Cancel", expecting: "Save this R session?")
        let stillOpen: Bool = viewer.documents.contains { $0 === doc }
        try check(sheetText(viewer).isEmpty && stillOpen, "Cancel leaves the console open")
        // Quit asks once for each console with work of the user's own, in tab order (others may be open from earlier checks).
        let owing = viewer.documents.filter { $0.rConsolePane?.hasOwnWork == true }
        var review = false
        let mineOwes: Bool = owing.contains { $0 === doc }
        try check(mineOwes && viewer.reviewRSessions(then: { review = true }), "quitting asks about a console with work of the user's own")
        var earlier: NSWindow?
        var position = 0
        for expected in owing {
            position += 1
            try await wait("the quit's question for console " + String(position)) {
                guard let sheet = viewer.window.attachedSheet, sheet !== earlier, viewer.active === expected else { return false }
                return sheetText(viewer).contains("The Script, the Console's output and charts, and R's variables are kept only if you save the session.")
            }
            let titled: Bool = sheetText(viewer).contains("Save this R session?")
            let buttons: Bool = sheetButton(viewer, "Save") != nil && sheetButton(viewer, "Don't Save") != nil && sheetButton(viewer, "Cancel") != nil
            let message: String = "console " + String(position) + " of " + String(owing.count) + ", in tab order, is asked with Save, Don't Save and Cancel"
            try check(!review && titled && buttons, message)
            earlier = viewer.window.attachedSheet
            sheetButton(viewer, "Don't Save")?.performClick(nil)
        }
        try await wait("the quit to go on after the last Don't Save") { review }
        let allMarked: Bool = owing.allSatisfy { $0.rConsolePane?.discardAtQuit == true }
        try check(allMarked && !viewer.reviewRSessions(then: {}), "a console answered with Don't Save is not asked about twice in one quit")
        viewer.endRSessionReview()
        try check(!pane.discardAtQuit && pane.hasOwnWork, "a quit that did not happen leaves the console's work to be asked about again")
        try await wait("the last question to close") { viewer.window.attachedSheet == nil }
        viewer.tabs.selectTabViewItem(doc.item)
        viewer.closeDocument(doc)
        try await answerSheet(viewer, "Save", expecting: "Save this R session?")
        try await wait("the saved console to close", seconds: 40) { !viewer.documents.contains { $0 === doc } }
        let secondHash = try sha256(file)
        try check(secondHash != firstHash && RSessionTrust.contains(secondHash), "Save from the question saves the session to its file and then closes the console")

        // --- Opened again on this Mac: no question, variables back, nothing run
        func open(_ url: URL, answer: String? = nil) async throws -> Document {
            let before = Set(viewer.documents.map(\.id))
            viewer.openRSessionURL(url)
            if let answer { try await answerSheet(viewer, answer, expecting: "Load this session's R variables?") }
            try await wait("the session to open") { viewer.documents.contains { !before.contains($0.id) && $0.rConsolePane?.sessionFileURL == url } }
            guard let opened = viewer.documents.first(where: { !before.contains($0.id) }), let openedPane = opened.rConsolePane else {
                throw LegacyReportError("The session did not open in a console")
            }
            try await makeConsoleVisible(viewer, opened)
            try await wait("the opened session's R", seconds: 60) { openedPane.sessionLoading ? false : try await readyState(opened) }
            if let directory = openedPane.session.sessionFolder { directories.append(directory) }
            return opened
        }
        func discard(_ doc: Document) async throws {
            viewer.closeDocument(doc)
            if doc.rConsolePane?.hasOwnWork == true { try await answerSheet(viewer, "Don't Save", expecting: "Save this R session?") }
            try await wait("the console to close") { !viewer.documents.contains { $0 === doc } }
        }
        let reopened = try await open(file)
        guard let reopenedPane = reopened.rConsolePane else { throw LegacyReportError("The reopened session has no console") }
        let restoredState = try await snapshot(reopened)
        let restoredEntries = restoredState["transcript"] as? [[String: Any]] ?? []
        let restoredHistory: [String] = restoredState["history"] as? [String] ?? ["?"]
        let reopenedCaption: Bool = reopened.title.hasPrefix("R Console ") && reopened.title.hasSuffix(": My analysis.sdrsession")
        let reopenedScript: Bool = reopenedPane.sourceText.contains("kept <- 41 + 1") && reopenedPane.sourceText.contains("second <- 2")
        try check(reopenedCaption && !reopenedPane.hasOwnWork && restoredHistory.isEmpty && reopenedScript,
                  "a session written here opens without a question, with its Script, and with no unsaved work")
        var openingAt = -1, lastSavedAt = -1, place = 0
        for entry in restoredEntries {
            let text: String = entry["text"] as? String ?? ""
            if entry["kind"] as? String == "notice", text.hasPrefix("Saved R session of "), text.hasSuffix(". Nothing was run again.") { openingAt = place }
            if entry["origin"] as? String == "saved" || entry["kind"] as? String == "plot" { lastSavedAt = place }
            place += 1
        }
        let openingNotice: Bool = openingAt > lastSavedAt && lastSavedAt >= 0
        let savedInputs = sessionEntries(sessionEntries(restoredEntries, "kind", "input"), "origin", "saved")
        let savedCommand: Bool = (savedInputs.first?["text"] as? String ?? "").hasPrefix("kept <- 41 + 1")
        let savedOutput: Bool = anyText(sessionEntries(restoredEntries, "kind", "output"), containing: "SESSION_OUT 42")
        let savedCharts: Int = sessionEntries(sessionEntries(restoredEntries, "kind", "plot"), "mime", "image/svg+xml").count
        try check(openingNotice && savedCommand && savedOutput && savedCharts == 1,
                  "the Console shows what the file held, followed by the notice that nothing was run again")
        try await wait("the saved chart's picture") {
            try await evaluate(reopened, "(()=>{const images=document.querySelectorAll('#transcript figure.plot img');return images.length===1&&images[0].complete&&images[0].naturalWidth>0;})()") as? Bool == true
        }
        try check(true, "the saved chart is drawn again from the file's own SVG")
        try await console(reopened, "cat('KEPT', kept + second, exists('made'), '\\n')"); try await expectOutput(reopened, "KEPT 44 FALSE")
        try check(reopenedPane.hasWorkspace && reopenedPane.hasOwnWork, "R's variables are back, and the script was not run to make them")
        try await wait("R idle before saving again") { try await readyState(reopened) }
        var again: Bool?
        reopenedPane.saveSession(as: false) { again = $0 }
        try await wait("Save in a session's console", seconds: 40) { again != nil }
        let second = try await viewer.rSessionRequest(["read": ["file": file.path, "folder": folder.appendingPathComponent("read-2").path]])
        let secondEntries = second["entries"] as? [[String: Any]] ?? []
        let secondCharts: Int = sessionEntries(secondEntries, "type", "chart").count
        let secondNotices: Bool = anyText(sessionEntries(secondEntries, "type", "notice"), containing: "Nothing was run again")
        try check(again == true && viewer.window.attachedSheet == nil && secondNotices && anyText(secondEntries, containing: "KEPT 44") && secondCharts == 1,
                  "Save in a console that shows a session file saves the session again, with the Console as it stands: earlier entries, chart and notices")
        try await discard(reopened)

        // --- From elsewhere: the question about variables
        try? FileManager.default.removeItem(at: RSessionTrust.file)
        viewer.openRSessionURL(file)
        try await wait("the question about variables") { sheetText(viewer).contains("Load this session's R variables?") }
        let warned: Bool = sheetText(viewer).contains("This R session was not saved by StatsDirect on this computer. Saved R variables can contain code that runs when they are loaded. Load them only if you trust where the file came from.")
        let loadKey: String = sheetButton(viewer, "Load Variables")?.keyEquivalent ?? "?"
        let withoutKey: String = sheetButton(viewer, "Open Without Variables")?.keyEquivalent ?? "?"
        let choices: Bool = loadKey == "" && withoutKey == "\r" && sheetButton(viewer, "Cancel") != nil
        try check(warned && choices, "a session file this Mac did not write asks before its variables are loaded, in the words Windows uses, and Return opens it without them")
        let count = viewer.documents.count
        sheetButton(viewer, "Cancel")?.performClick(nil)
        try await wait("the cancelled question") { viewer.window.attachedSheet == nil }
        try await Task.sleep(nanoseconds: 300_000_000)
        try check(viewer.documents.count == count, "Cancel opens nothing")
        let without = try await open(file, answer: "Open Without Variables")
        guard let withoutPane = without.rConsolePane else { throw LegacyReportError("The session opened without variables has no console") }
        try await console(without, "cat('HAS', exists('kept'), '\\n')"); try await expectOutput(without, "HAS FALSE")
        try check(anyText(try await transcript(without), equal: "R's variables were not loaded, as you chose."),
                  "Open Without Variables shows the Script and the Console without loading variables into R, and says so in the words Windows uses")
        try await wait("R idle before the save that asks for a name") { try await readyState(without) }
        let before = try sha256(file)
        var named: Bool?
        withoutPane.saveSession(as: false) { named = $0 }
        try await wait("the file name question") { viewer.window.attachedSheet is NSSavePanel }
        viewer.window.endSheet(viewer.window.attachedSheet!, returnCode: .cancel)
        try await wait("the cancelled save") { named != nil }
        let unchanged: Bool = try sha256(file) == before
        try check(named == false && unchanged, "Save then asks for a file name instead of writing over the file that still holds the variables")
        try await discard(without)
        // R stopped: the file's variables are no longer in any R, so Save asks for a name here too
        let stopped = try await open(file, answer: "Load Variables")
        guard let stoppedPane = stopped.rConsolePane else { throw LegacyReportError("The session opened for the stopped-R check has no console") }
        try await console(stopped, "cat('HAS', exists('kept'), kept, '\\n')"); try await expectOutput(stopped, "HAS TRUE 42")
        try check(true, "Load Variables loads them")
        try await wait("R idle before it is stopped") { try await readyState(stopped) }
        stoppedPane.session.shutdown()
        try await wait("R to stop") { !stoppedPane.session.isRunning }
        var afterStop: Bool?
        stoppedPane.saveSession(as: false) { afterStop = $0 }
        try await wait("the file name question once R has stopped") { viewer.window.attachedSheet is NSSavePanel }
        viewer.window.endSheet(viewer.window.attachedSheet!, returnCode: .cancel)
        try await wait("the cancelled save after R stopped") { afterStop != nil }
        let stillUnchanged: Bool = try sha256(file) == before
        try check(afterStop == false && stillUnchanged, "with R stopped, Save asks for a file name instead of replacing the file's variables with none")
        let plainFile = folder.appendingPathComponent("Without R.sdrsession")
        var plainSaved: Bool?
        stoppedPane.writeSession(to: plainFile, chosen: ChosenName(plainFile)) { plainSaved = $0 }
        try await wait("the session saved without R", seconds: 40) { plainSaved != nil }
        let plain = try await viewer.rSessionRequest(["read": ["file": plainFile.path, "folder": folder.appendingPathComponent("read-plain").path]])
        let plainEmpty: Bool = plain["workspace"] is NSNull && plain["rVersion"] as? String == "" && (plain["packages"] as? [String] ?? ["?"]).isEmpty
        let plainNotice: Bool = anyText(try await transcript(stopped), equal: "(the R session is saved as Without R.sdrsession, without R's variables: R is not running)")
        try check(plainSaved == true && plainEmpty && plainNotice, "a session saved while R is not running has no variables, and the Console says so")
        try await discard(stopped)

        // --- A script that reads a worksheet data file, as Windows writes it
        let csv = "x,y\n1,2\n3,4\n"
        let reader = "worksheet_data <- utils::read.csv(file(\"script.worksheet-data.csv\", encoding = \"native.enc\"))\n"
        let windowsScript: String = "# StatsDirect worksheet data: script.worksheet-data.csv\n" + reader + "cat('DATA_ROWS', nrow(worksheet_data), '\\n')\n"
        var described: [String: Any] = ["format": "statsdirect-r-session", "version": 1, "savedUtc": "2026-12-20T12:00:00Z", "title": "From Windows"]
        described["app"] = ["platform": "windows", "version": "5.4.10"]
        described["r"] = ["version": "0.0.1", "packages": ["NoSuchPackageHere", "stats4", "stats", "base"]]
        described["script"] = "script.R"; described["console"] = "console.json"; described["workspace"] = NSNull(); described["data"] = "script.worksheet-data.csv"
        let description = String(decoding: try JSONSerialization.data(withJSONObject: described), as: UTF8.self)
        let bitmap = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: 6, pixelsHigh: 4, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true,
                                      isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)
        guard let pngData = bitmap?.representation(using: .png, properties: [:]) else { throw LegacyReportError("The PNG fixture could not be made") }
        let png = folder.appendingPathComponent("picture.png")
        try pngData.write(to: png)
        let record: [String: Any] = ["entries": [
            ["type": "input", "prompt": "> ", "text": "plot(1)", "run": 1],
            ["type": "chart", "entry": "charts/0001.png", "mime": "image/png", "label": "", "run": 1]]]
        let recordText = String(decoding: try JSONSerialization.data(withJSONObject: record), as: UTF8.self)
        let fromWindows = folder.appendingPathComponent("From Windows.sdrsession")
        let windowsEntries: [[String: Any]] = [
            ["name": "session.json", "text": description], ["name": "script.R", "text": windowsScript.replacingOccurrences(of: "\n", with: "\r\n")],
            ["name": "console.json", "text": recordText], ["name": "charts/0001.png", "file": png.path],
            ["name": "script.worksheet-data.csv", "text": csv]]
        _ = try await viewer.rSessionRequest(["write": ["destination": fromWindows.path, "entries": windowsEntries] as [String: Any]])
        let data = try await open(fromWindows)
        guard let dataPane = data.rConsolePane, let kept = dataPane.sessionDataFile else { throw LegacyReportError("The session's data file was not kept") }
        let editorCall: String = "file(" + RSessionScriptData.literal(kept.path) + ", encoding"
        let editorScript: Bool = !dataPane.sourceText.contains("# StatsDirect worksheet data") && dataPane.sourceText.contains(editorCall)
        let keptCSV: String = try String(contentsOf: kept, encoding: .utf8)
        try check(viewer.window.attachedSheet == nil && editorScript && keptCSV == csv && !dataPane.hasOwnWork,
                  "a session with a data file and no variables opens without a question; the editor's script reads the file where this console keeps it")
        try await wait("the notice about a package that is not installed") {
            anyText(try await transcript(data), equal: "This package was loaded in the saved session and is not installed here: NoSuchPackageHere.")
        }
        let versionNotice: Bool = anyText(try await transcript(data), containing: "This session was saved with R 0.0.1; this is R ")
        try check(versionNotice, "the Console names a package that is not installed here and an R of another version, in the words Windows uses")
        try await wait("the PNG chart's picture") {
            try await evaluate(data, "(()=>{const images=document.querySelectorAll('#transcript figure.plot img');return images.length===1&&images[0].complete&&images[0].naturalWidth>0;})()") as? Bool == true
        }
        try check(true, "a PNG chart from a session is shown")
        dataPane.session.submit(source: dataPane.sourceText, origin: "script"); try await expectOutput(data, "DATA_ROWS 2")
        try await console(data, "cat('ATTACHED', 'package:stats4' %in% search(), '\\n')"); try await expectOutput(data, "ATTACHED TRUE")
        try await wait("R idle before the data session is saved") { try await readyState(data) }
        let resaved = folder.appendingPathComponent("Saved on the Mac.sdrsession")
        var dataSaved: Bool?
        dataPane.writeSession(to: resaved, chosen: ChosenName(resaved)) { dataSaved = $0 }
        try await wait("the data session to be saved", seconds: 40) { dataSaved != nil }
        let third = try await viewer.rSessionRequest(["read": ["file": resaved.path, "folder": folder.appendingPathComponent("read-3").path]])
        let thirdScript: String = third["script"] as? String ?? ""
        let thirdHead: Bool = thirdScript.hasPrefix("# StatsDirect worksheet data: script.worksheet-data.csv\n" + reader) && !thirdScript.contains(kept.path)
        var thirdCSV = ""
        if let path = third["data"] as? String { thirdCSV = (try? String(contentsOfFile: path, encoding: .utf8)) ?? "" }
        let thirdPackages: [String] = third["packages"] as? [String] ?? []
        let thirdOrder: Bool = thirdPackages.first == "stats4" && thirdPackages.last == "base"
        try check(dataSaved == true && thirdHead && thirdCSV == csv && thirdOrder,
                  "saved again, the script names its data file by the bare name under the marker line, the file travels with it, and the package attached last is listed first")
        let thirdCharts = sessionEntries(third["entries"] as? [[String: Any]] ?? [], "type", "chart")
        var thirdPicture = Data()
        if let path = thirdCharts.first?["file"] as? String { thirdPicture = (try? Data(contentsOf: URL(fileURLWithPath: path))) ?? Data() }
        try check(thirdCharts.count == 1 && thirdCharts.first?["mime"] as? String == "image/png" && thirdPicture == pngData,
                  "the PNG chart is saved again as the PNG it came as")
        try await discard(data)

        // --- Whose work it is: a script StatsDirect wrote, and one an assistant wrote
        let own = viewer.makeRConsole(script: "cat('MADE_BY_STATSDIRECT\\n')\n", saved: true)
        guard let ownPane = own.rConsolePane else { throw LegacyReportError("The fixture for a script StatsDirect wrote has no console") }
        try await makeConsoleVisible(viewer, own); try await ready(own)
        if let directory = ownPane.session.sessionFolder { directories.append(directory) }
        ownPane.session.submit(source: ownPane.sourceText, origin: "script"); try await expectOutput(own, "MADE_BY_STATSDIRECT")
        try await wait("R idle after the script StatsDirect wrote") { try await readyState(own) }
        try check(ownPane.closeQuestion == .none && !ownPane.asksAtQuit, "running a script StatsDirect wrote is not work of the user's own")
        viewer.closeDocument(own)
        try await wait("that console to close without a question") { !viewer.documents.contains { $0 === own } }
        try check(viewer.window.attachedSheet == nil, "a console that only ran a script StatsDirect wrote closes without a question")
        let suggested = viewer.makeRScript(script: "cat('MADE_BY_AN_ASSISTANT\\n')\n", title: "AI suggestion", saved: false, prepareAIScriptPackages: true)
        guard let suggestedPane = suggested.rConsolePane else { throw LegacyReportError("The fixture for an assistant's script has no console") }
        try await makeConsoleVisible(viewer, suggested); try await ready(suggested)
        if let directory = suggestedPane.session.sessionFolder { directories.append(directory) }
        try check(suggestedPane.closeQuestion == .none, "opening an assistant's code without running it asks nothing")
        suggestedPane.session.submit(source: suggestedPane.sourceText, origin: "script"); try await expectOutput(suggested, "MADE_BY_AN_ASSISTANT")
        try await wait("R idle after the assistant's script") { try await readyState(suggested) }
        try check(suggestedPane.closeQuestion == .session, "running a script an assistant wrote is work of the user's own")
        try await discard(suggested)
        completed = true
        return directories
    }

    /// What the host itself writes, without R.
    @MainActor static func sessionFormatChecks(_ folder: URL) throws {
        let path = "/tmp/a folder/it's \"here\"/script.worksheet-data.csv"
        let literal: String = RSessionScriptData.literal(path)
        let odd: String = RSessionScriptData.literal("a\\b\u{202E}c\td")
        try check(literal == "\"/tmp/a folder/it's \\\"here\\\"/script.worksheet-data.csv\"" && odd == "\"a\\\\b\\u{202e}c\\u{9}d\"",
                  "a path is written as one R string literal, with quotes, backslashes and unseen characters escaped")
        let lineOne = "# file(\"data.csv\") stays in a comment\nd <- utils::read.csv(file(\"data.csv\", encoding = \"native.enc\"))\n"
        let lineTwo = "e <- 'data.csv'; raw <- r\"(data.csv)\"; `data.csv` <- 1; other <- \"my data.csv\"; odd <- \"data\\x2ecsv\"\n"
        let code: String = lineOne + lineTwo
        let placed = RSessionScriptData.replacingLiterals(in: code, valued: "data.csv", with: path)
        let single: String = "'/tmp/a folder/it\\'s \\\"here\\\"/script.worksheet-data.csv'"
        var expected: String = code.replacingOccurrences(of: "file(\"data.csv\", encoding", with: "file(" + literal + ", encoding")
        expected = expected.replacingOccurrences(of: "e <- 'data.csv'", with: "e <- " + single)
        expected = expected.replacingOccurrences(of: "odd <- \"data\\x2ecsv\"", with: "odd <- " + literal)
        try check(placed == expected, "a script's data file name is replaced in every string literal that holds it, in the quotes it had, and nowhere else")
        let back = RSessionScriptData.replacingLiterals(in: placed, valued: path, with: "data.csv")
        let plain: String = code.replacingOccurrences(of: "\"data\\x2ecsv\"", with: "\"data.csv\"")
        try check(back == plain, "saving puts the bare name back where the real path stood")
        let marked = RSessionScriptData.withMarker("#!/usr/bin/env Rscript\nx <- 1\n", name: "script.worksheet-data.csv")
        let afterShebang: Bool = marked == "#!/usr/bin/env Rscript\n# StatsDirect worksheet data: script.worksheet-data.csv\nx <- 1\n"
        let takenOut: Bool = RSessionScriptData.withoutMarker(marked) == "#!/usr/bin/env Rscript\nx <- 1\n"
        let first: Bool = RSessionScriptData.withMarker("x <- 1\n", name: "d.csv") == "# StatsDirect worksheet data: d.csv\nx <- 1\n"
        let later = "x <- 1\n# StatsDirect worksheet data: d.csv\n"
        let onlyFirst: Bool = RSessionScriptData.withoutMarker(later) == later
        try check(afterShebang && takenOut && first && onlyFirst,
                  "the line that names the data file goes first, after any #! line, and only that line is taken out for the editor")
        let page: [[String: Any]] = [
            ["kind": "input", "text": "name <- readline('Name? ')", "prompt": "> ", "origin": "console", "commandId": "c1"],
            ["kind": "question", "text": "Name? ", "requestId": "q1", "commandId": "c1"],
            ["kind": "input", "text": "Ann", "prompt": "", "origin": "input", "requestId": "q1", "commandId": "c1"],
            ["kind": "output", "text": "[1] 1\n", "stream": "stdout", "commandId": "c2"],
            ["kind": "output", "text": "", "stream": "stdout", "commandId": "c2"],
            ["kind": "output", "text": "[1] 2\n", "stream": "stdout", "commandId": "c2"],
            ["kind": "output", "text": "oops", "stream": "stderr", "commandId": "c2"],
            ["kind": "plot", "plotId": "p1", "revision": 1, "label": "R chart", "commandId": "c2"],
            ["kind": "plot", "plotId": "p1", "revision": 2, "label": "R chart", "commandId": "c2"],
            ["kind": "plot", "plotId": "pdf", "revision": 1, "label": "R chart"],
            ["kind": "plot", "plotId": "png", "revision": 1],
            ["kind": "question", "text": "Never answered? ", "requestId": "q2"],
            ["kind": "notice", "text": "A notice"]]
        let drawn = folder.appendingPathComponent("drawn.svg"), picture = folder.appendingPathComponent("picture-in-list.png")
        let listed = RSessionFormat.consoleEntries(page) { key in
            if key == "p1:2" { return (drawn, "image/svg+xml") }
            if key == "png:1" { return (picture, "image/png") }
            return nil
        }
        var kinds: [String] = []
        for entry in listed.entries {
            var kind: String = entry["type"] as? String ?? ""
            if let run = entry["run"] as? Int { kind += ":" + String(run) } else { kind += ":-" }
            kinds.append(kind)
        }
        let expectedKinds: [String] = ["input:1", "input:1", "output:2", "output:2", "chart:2", "chart:-", "output:-", "notice:-"]
        let answered: Bool = listed.entries[1]["prompt"] as? String == "Name? " && listed.entries[1]["text"] as? String == "Ann"
        let merged: Bool = listed.entries[2]["text"] as? String == "[1] 1\n[1] 2\n" && listed.entries[3]["stream"] as? String == "stderr"
        let svgChart: Bool = listed.entries[4]["entry"] as? String == "charts/0001.svg" && listed.entries[4]["mime"] as? String == "image/svg+xml"
        let pngChart: Bool = listed.entries[5]["entry"] as? String == "charts/0002.png" && listed.entries[5]["mime"] as? String == "image/png" && listed.entries[5]["label"] as? String == ""
        let twoCharts: Bool = listed.charts.count == 2 && listed.charts[0].file == drawn && listed.charts[1].entry == "charts/0002.png"
        try check(kinds == expectedKinds && answered && merged && svgChart && pngChart && twoCharts,
                  "the Console's entries are listed as the file holds them: a question and its answer as one input, output in one piece, runs numbered, each chart once and only those that can be written")
        let long: [[String: Any]] = Array(repeating: ["kind": "notice", "text": "n"], count: 600)
        try check(RSessionFormat.consoleEntries(long) { _ in nil }.entries.count == 500, "a session's Console record holds at most 500 entries")
        let names: [String] = ["stats4", "bad name", "stats", "stats4", "9lives", "base"]
        let text = try RSessionFormat.description(title: "My analysis", saved: Date(timeIntervalSince1970: 1_797_768_000), rVersion: "", packages: names, workspace: false, data: false)
        let described = try JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any] ?? [:]
        let app = described["app"] as? [String: Any] ?? [:]
        let r = described["r"] as? [String: Any] ?? [:]
        let headed: Bool = described["format"] as? String == "statsdirect-r-session" && described["version"] as? Int == 1 && described["title"] as? String == "My analysis"
        let stamped: Bool = described["savedUtc"] as? String == "2026-12-20T12:00:00Z" && app["platform"] as? String == "mac"
        let empty: Bool = described["workspace"] is NSNull && described["data"] is NSNull && r["version"] as? String == ""
        let named: Bool = described["script"] as? String == "script.R" && described["console"] as? String == "console.json"
        try check(headed && stamped && named && empty && r["packages"] as? [String] == ["stats4", "stats", "base"],
                  "a session describes itself in the shared form: null for what it does not hold, an empty R version when R was not running, package names as R gave them")
        let full = try RSessionFormat.description(title: "t", saved: Date(), rVersion: "4.6.1", packages: [], workspace: true, data: true)
        let fullObject = try JSONSerialization.jsonObject(with: Data(full.utf8)) as? [String: Any] ?? [:]
        try check(fullObject["workspace"] as? String == "workspace.RData" && fullObject["data"] as? String == "script.worksheet-data.csv",
                  "the variables and the worksheet data have the entry names both platforms use")
        let facts = folder.appendingPathComponent("facts.txt")
        try Data("4.6.1\r\nstats4\r\nstats\r\nbase\r\n".utf8).write(to: facts)
        let answer = RSessionFormat.saveFacts(facts)
        let answerPackages: [String] = answer?.packages ?? []
        try check(answer?.rVersion == "4.6.1" && answerPackages == ["stats4", "stats", "base"] && RSessionFormat.saveFacts(folder.appendingPathComponent("none.txt")) == nil,
                  "R's own account of its version and attached packages is read line by line")
        let notice: String = RSessionFormat.openingNotice(savedUtc: "2026-12-20T12:00:00Z")
        let form = DateFormatter(); form.locale = Locale(identifier: Locale.current.identifier); form.dateFormat = "d MMMM yyyy, HH:mm"
        let when: String = form.string(from: Date(timeIntervalSince1970: 1_797_768_000))
        let dated: Bool = notice == "Saved R session of " + when + ". Nothing was run again." && when.contains(" 2026, ") && when.hasSuffix(":00")
        try check(dated, "the notice that follows a saved session's Console gives the time it was saved, in the form Windows uses: " + notice)
        let trust = folder.appendingPathComponent("trust.json"), hash = String(repeating: "ab", count: 32)
        RSessionTrust.add("not a hash", to: trust); RSessionTrust.add(hash.uppercased(), to: trust); RSessionTrust.add(hash, to: trust)
        let once: Bool = RSessionTrust.hashes(in: trust) == [hash] && RSessionTrust.contains(hash.uppercased(), in: trust)
        let other: Bool = RSessionTrust.contains(String(repeating: "cd", count: 32), in: trust)
        let mode: Int = try FileManager.default.attributesOfItem(atPath: trust.path)[.posixPermissions] as? Int ?? 0
        try check(once && !other && mode == 0o600, "the list of session files this Mac wrote keeps each hash once, readable by its owner alone")
    }
}
