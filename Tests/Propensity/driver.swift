import Cocoa
import WebKit

/// Propensity Scores and Regression in the real application (Windows 5.4.18: tests/Propensity/TabChecks.cs and GuideChecks.cs).
/// Run by Scripts/test-propensity.sh. Nothing is sent as keystrokes, and no assistant, account or web page is used.
@main @MainActor
struct PropensityChecks {
    static var passes = 0
    static let caption = "Propensity Scores and Regression"
    static let emptyRoles = "['exposure','outcome','baseline','id'].every(k=>role(k)==='')"

    static func failure(_ name: String) -> NSError { NSError(domain: "PropensityChecks", code: 1, userInfo: [NSLocalizedDescriptionKey: name]) }
    static func check(_ ok: Bool, _ name: String) throws {
        guard ok else { throw failure(name) }
        passes += 1
        print("PASS: \(name)"); fflush(stdout)
    }
    static func wait(_ name: String, seconds: Double = 60, _ condition: @escaping () async throws -> Bool) async throws {
        let deadline = Date().addingTimeInterval(seconds)
        while !(try await condition()) {
            guard Date() < deadline else { throw failure("Timed out waiting for \(name)") }
            try await Task.sleep(nanoseconds: 50_000_000)
        }
    }
    static func js(_ web: WKWebView, _ body: String) async throws -> Any? {
        try await web.callAsyncJavaScript(body, arguments: [:], in: nil, contentWorld: .page)
    }
    static func quoted(_ text: String) -> String {
        let data = (try? JSONSerialization.data(withJSONObject: [text])) ?? Data()
        return String(String(decoding: data, as: UTF8.self).dropFirst().dropLast())
    }
    static func object(_ text: String?) -> [String: Any] {
        (text.flatMap { try? JSONSerialization.jsonObject(with: Data($0.utf8)) } as? [String: Any]) ?? [:]
    }

    // MARK: The guide's page, by its own controls

    static func page(_ guide: PropensityGuide, _ code: String) async throws -> Any? {
        try await js(guide.document.web, "const q=s=>document.querySelector(s),role=x=>q('[data-role='+x+']')?.dataset.bound;" + code)
    }
    static func holds(_ guide: PropensityGuide, _ condition: String) async throws -> Bool {
        try await page(guide, "return !!(" + condition + ")") as? Bool == true
    }
    static func until(_ guide: PropensityGuide, _ condition: String, _ label: String) async throws {
        do { try await wait(label) { try await holds(guide, condition) } }
        catch {
            print("The page says: " + String((try? await page(guide, "return document.body.innerText") as? String)??.suffix(1500) ?? "nothing"))
            throw error
        }
    }
    static func press(_ guide: PropensityGuide, _ selector: String) async throws {
        let target = quoted(selector)
        try await until(guide, "q(\(target)) && !q(\(target)).disabled", selector + " enabled")
        _ = try await page(guide, "q(\(target)).click()")
        try await Task.sleep(nanoseconds: 60_000_000)
    }
    static func choose(_ guide: PropensityGuide, _ selector: String, _ value: String) async throws {
        let target = quoted(selector), text = quoted(value)
        try await until(guide, "q(\(target)) && !q(\(target)).disabled", selector + " editable")
        let taken = try await page(guide, """
            const e=q(\(target)); e.value=\(text); if(e.value!==\(text))return false;
            for(const type of ['input','change'])e.dispatchEvent(new Event(type,{bubbles:true}));
            return true;
            """) as? Bool
        try check(taken == true, "choose \(selector) = \(value)")
        try await Task.sleep(nanoseconds: 60_000_000)
    }
    static func column(_ guide: PropensityGuide, _ letter: String) async throws {
        let selector = "[data-column='\(letter)']"
        if !(try await holds(guide, "q(\(quoted(selector)))")) { try await choose(guide, "#search", letter) }
        try await press(guide, selector)
    }
    static func tick(_ guide: PropensityGuide, _ selector: String) async throws {
        if !(try await holds(guide, "q(\(quoted(selector)))?.checked")) { try await press(guide, selector) }
    }

    // MARK: The application around it

    static func menuItem(_ path: String...) throws -> NSMenuItem {
        var menu = NSApp.mainMenu, found: NSMenuItem?
        for title in path {
            guard let item = menu?.items.first(where: { ($0.submenu?.title ?? $0.title) == title || $0.title == title }) else { throw failure("No menu item \(title)") }
            found = item; menu = item.submenu
        }
        guard let found else { throw failure("No menu item") }
        return found
    }
    /// The menu command, as the user chooses it with the document in front.
    static func command(_ v: Viewer) throws {
        let item = try menuItem("Analysis", "Regression and Correlation", caption)
        guard v.validateMenuItem(item), let action = item.action else { throw failure("The command is not offered") }
        NSApp.sendAction(action, to: item.target, from: item)
    }
    static func open(_ v: Viewer, guides: Int) async throws -> PropensityGuide {
        try command(v)
        try await wait("the command opens the guide as the tab in front") { v.activePropensity != nil && v.propensityGuides.count == guides }
        guard let guide = v.activePropensity else { throw failure("No guide") }
        try await until(guide, "document.readyState==='complete' && (q('#pool') || q('#reload'))", "the guide has read its worksheet")
        return guide
    }
    static func front(_ v: Viewer, _ doc: Document) async throws {
        v.tabs.selectTabViewItem(doc.item)
        try await wait("\(doc.title) in front") { v.active === doc }
    }
    /// Answers the message on the main window with OK, and gives its words.
    static func answer(_ v: Viewer) async throws -> String {
        try await wait("the message") { v.window.attachedSheet != nil }
        guard let sheet = v.window.attachedSheet else { throw failure("No message") }
        var words: [String] = [], waiting: [NSView] = [], button: NSButton?
        if let content = sheet.contentView { waiting.append(content) }
        while let view = waiting.popLast() {
            if let field = view as? NSTextField { words.append(field.stringValue) }
            if let one = view as? NSButton, one.title == "OK" { button = one }
            waiting.append(contentsOf: view.subviews)
        }
        guard let button else { throw failure("No OK button") }
        button.performClick(nil)
        try await wait("the message closed") { v.window.attachedSheet == nil }
        return words.joined(separator: "\n")
    }
    static func grid(_ doc: Document, _ script: String) async throws { _ = try await js(doc.web, "statsDirectGrid." + script + ";return true") }
    /// Cells of a new workbook, by address, typed one after the other.
    static func type(_ doc: Document, _ cells: [(Int, Int, String)]) async throws {
        let before = doc.gridVersion
        let list = cells.map { "[\($0.0),\($0.1),\(quoted($0.2))]" }.joined(separator: ",")
        _ = try await js(doc.web, "for(const [col,row,text] of [\(list)])statsDirectGrid.setCellText({col,row,text});return true")
        try await wait("the cells") { doc.gridVersion > before && !doc.gridValuePending }
    }
    static func sheet(_ doc: Document, _ name: String) async throws {
        try await wait("the worksheet tab \(name)") {
            try await js(doc.web, "const tab=[...document.querySelectorAll('.sheetbar [role=tab]')].find(b=>b.textContent.trim()===\(quoted(name))); if(!tab)return false;tab.click();return true") as? Bool == true
        }
        try await wait("the worksheet \(name)") { try await js(doc.web, "return statsDirectGrid.propensitySource().sheet") as? String == name }
    }
    /// What the worksheet reader answers: the columns by letter, or why it refuses.
    static func read(_ doc: Document, _ name: String) async throws -> (columns: [String: [Any]], names: [(String, String)], refused: String?) {
        let answer = try await js(doc.web, "return statsDirectGrid.propensitySheet({sheet:\(quoted(name)),book:'Book'})") as? [String: Any] ?? [:]
        let columns = object(answer["text"] as? String)["columns"] as? [[String: Any]] ?? []
        var values: [String: [Any]] = [:]
        for column in columns { values[column["letter"] as? String ?? ""] = column["values"] as? [Any] ?? [] }
        return (values, columns.map { ($0["letter"] as? String ?? "", $0["name"] as? String ?? "") }, answer["refused"] as? String)
    }

    /// The number of a worksheet column from its letters, and the letters from its number: A is 1 and CR is 96.
    static func columnNumber(_ letters: String) -> Int {
        var number = 0
        for letter in letters.unicodeScalars { number = number * 26 + Int(letter.value) - 64 }
        return number
    }
    static func columnLetters(_ number: Int) -> String {
        var rest = number, letters = ""
        while rest > 0 { rest -= 1; letters = String(UnicodeScalar(UInt8(65 + rest % 26))) + letters; rest /= 26 }
        return letters
    }

    // MARK: The run

    /// The application runs in a fresh home, away from the user's own settings and files.
    static func isolatedRun() throws -> Int32 {
        let files = FileManager.default
        let root = files.temporaryDirectory.appendingPathComponent("propensity-tests-\(UUID().uuidString)", isDirectory: true)
        try files.createDirectory(at: root, withIntermediateDirectories: false)
        defer { try? files.removeItem(at: root) }
        let test = Process()
        test.executableURL = Bundle.main.executableURL
        test.arguments = ["-NSApplicationCrashOnExceptions", "YES", "--run-tests", "--isolated"]
        var environment = ProcessInfo.processInfo.environment
        for key in ["HOME", "CFFIXED_USER_HOME", "TMPDIR", "STATSDIRECT_R_FOLDER", "STATSDIRECT_R_WORKING_FOLDER"] { environment[key] = root.path }
        test.environment = environment
        try test.run()
        test.waitUntilExit()
        return test.terminationStatus
    }
    static func main() {
        guard CommandLine.arguments.contains("--run-tests") else { print("Use Scripts/test-propensity.sh"); exit(2) }
        if !CommandLine.arguments.contains("--isolated") {
            do { exit(try isolatedRun()) } catch { print("FAIL: \(error.localizedDescription)"); exit(1) }
        }
        UserDefaults.standard.set(false, forKey: "automaticUpdateChecks")
        UserDefaults.standard.set(true, forKey: "DisableOnlineTutor")
        let app = NSApplication.shared
        app.setActivationPolicy(.regular)
        let viewer = Viewer()
        app.delegate = viewer
        DispatchQueue.global().asyncAfter(deadline: .now() + 900) { print("FAIL: the checks exceeded 900 seconds"); fflush(stdout); exit(1) }
        Task { @MainActor in
            do {
                try await wait("the start-up worksheet") {
                    guard viewer.finishedLaunching, let doc = viewer.active else { return false }
                    return doc.kind == "grid" && doc.gridPageReady && doc.pendingWorkbook == nil && !doc.web.isLoading
                }
                viewer.window.makeKeyAndOrderFront(nil)
                try await tabChecks(viewer)
                try await readers(viewer)
                try await reviewChecks(viewer)
                try await exampleChecks(viewer)
                print("PASS: Propensity Scores and Regression checks (\(passes))"); fflush(stdout); exit(0)
            } catch {
                print("FAIL after \(passes) checks: \(error.localizedDescription)")
                fflush(stdout); exit(1)
            }
        }
        app.run()
    }
}
