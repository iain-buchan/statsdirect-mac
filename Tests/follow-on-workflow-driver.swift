import Cocoa
import WebKit

// Parents use the recorded input fixtures. Every follow-on is launched by its real
// WebKit button and completed through the rendered controls and native host.
// Where the suite stands, for the line its time limit prints. Written on the main thread, read on the limit's own thread.
final class FollowOnStage: @unchecked Sendable {
    private let lock = NSLock()
    private var text = "starting"
    func set(_ value: String) { lock.lock(); text = value; lock.unlock() }
    func get() -> String { lock.lock(); defer { lock.unlock() }; return text }
}

@main struct FollowOnWorkflowTests {
    static let stage = FollowOnStage()
    // A stall on a hosted runner used to leave only "timed out" (5, 18 and 22 December 2026). Say where the suite stood,
    // whether the main thread still answers, and what the main thread was doing.
    static func stalled() -> Never {
        let answered = DispatchSemaphore(value: 0)
        DispatchQueue.main.async { answered.signal() }
        let responsive = answered.wait(timeout: .now() + 5) == .success
        print("FAIL: follow-on suite timed out at: \(stage.get()); the main thread \(responsive ? "answers" : "does not answer")"); fflush(stdout)
        let file = NSTemporaryDirectory() + "follow-on-stall-\(getpid()).txt"
        let sampler = Process()
        sampler.executableURL = URL(fileURLWithPath: "/usr/bin/sample")
        sampler.arguments = ["\(getpid())", "2", "-file", file]
        sampler.standardOutput = FileHandle.nullDevice; sampler.standardError = FileHandle.nullDevice
        if (try? sampler.run()) != nil { sampler.waitUntilExit() }
        if let text = try? String(contentsOfFile: file, encoding: .utf8) {
            let lines = text.components(separatedBy: "\n")
            let start = lines.firstIndex { $0.contains("Call graph:") } ?? 0
            let end = min(lines.count, start + 70)
            print(lines[start..<end].joined(separator: "\n")); fflush(stdout)
        }
        exit(1)
    }
    @MainActor static func check(_ ok: Bool, _ message: String) throws {
        if !ok { throw NSError(domain: "FollowOnWorkflow", code: 1, userInfo: [NSLocalizedDescriptionKey: message]) }
    }
    @MainActor static func wait(_ condition: () async throws -> Bool) async throws {
        let deadline = Date().addingTimeInterval(45)
        while Date() < deadline {
            if try await condition() { return }
            try await Task.sleep(nanoseconds: 50_000_000)
        }
        throw NSError(domain: "FollowOnWorkflow", code: 2, userInfo: [NSLocalizedDescriptionKey: "Timed out waiting for follow-on form"])
    }
    @MainActor static func request(_ v: Viewer, _ body: [String: Any]) async throws -> [String: Any] {
        try await withCheckedThrowingContinuation { continuation in
            v.analysisRequest(body, entry: "statsdirect_operation") { continuation.resume(with: $0) }
        }
    }
    @MainActor static func settled(_ v: Viewer, _ id: String) async throws -> [String: Any] {
        var result: [String: Any] = [:]
        try await wait {
            result = try await request(v, ["action": "poll", "id": id])
            return result["state"] as? String != "running"
        }
        return result
    }
    @MainActor static func main() {
        let app = NSApplication.shared; app.setActivationPolicy(.regular)
        UserDefaults.standard.set(false, forKey: "automaticUpdateChecks")
        UserDefaults.standard.set(["use-default-ci": true, "default-ci": "95", "selectGroupsByIdentifier": false], forKey: "analysisDefaults")
        let v = Viewer(); app.delegate = v
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) {
            Task { @MainActor in
                do { try await run(v); print("PASS: native follow-on workflow suite"); fflush(stdout) }
                catch { print("FAIL: \(error)"); fflush(stdout); exit(1) }
                v.closeApproved = true; app.terminate(nil)
            }
        }
        // STATSDIRECT_FOLLOW_ON_LIMIT (seconds) shortens the limit so that the line it prints can itself be checked.
        let configured = ProcessInfo.processInfo.environment["STATSDIRECT_FOLLOW_ON_LIMIT"].flatMap { Double($0) }
        let limit: Double = configured ?? 600
        DispatchQueue.global().asyncAfter(deadline: .now() + limit) { stalled() }
        app.run()
    }
    @MainActor static func run(_ v: Viewer) async throws {
        v.window.setContentSize(NSSize(width: 1180, height: 850))
        let url = URL(fileURLWithPath: FileManager.default.currentDirectoryPath).appendingPathComponent("Tests/form-follow-on-fixtures.json")
        let fixtures = (try JSONSerialization.jsonObject(with: Data(contentsOf: url)) as! [String: Any])["fixtures"] as! [[String: Any]]
        let byName = Dictionary(uniqueKeysWithValues: fixtures.map { ($0["operation"] as! String, $0) })
        let report = v.makeReport()
        var parents: [String: Document] = [:], outputs: [String: [String: Any]] = [:]
        var tested = Set<String>(), paths = 0
        // Seed the full parent context through the real engine, without substituting
        // hand-made results. Its form remains open just as after a normal calculation.
        for fixture in fixtures where fixture["parent"] == nil {
            stage.set("the parent \(fixture["operation"] as? String ?? "?")")
            let operation = fixture["operation"] as! String, id = UUID().uuidString
            _ = try await request(v, ["action": "start", "id": id, "operation": operation])
            var state = try await settled(v, id)
            for step in fixture["steps"] as! [[String: Any]] {
                let prompt = state["prompt"] as? [String: Any] ?? [:]
                try check(state["state"] as? String == "input" && prompt["kind"] as? String == step["kind"] as? String && prompt["name"] as? String == step["name"] as? String, "Parent fixture changed: \(operation): \(state)")
                _ = try await request(v, ["action": "answer", "id": id, "token": state["token"]!, "value": step["value"]!])
                state = try await settled(v, id)
            }
            try check(state["state"] as? String == "complete", "Parent failed: \(operation): \(state)")
            let parent = v.newDocument(kind: "operation", title: operation, url: v.root.appendingPathComponent("Grid/operation.html"))
            // These parents were calculated from entered fixtures. Do not read
            // the startup worksheet: its asynchronous ready callback could run
            // after we bind the completed job and accidentally restart the fit.
            parent.operationSourceID = "entered-fixture"
            try await wait { parent.operationReady }
            parent.operationName = operation; parent.completedJobID = id
            parent.operationInputEntered = true
            v.operationScript(parent, "configure", v.analysisCatalog[operation]!)
            v.operationScript(parent, "update", state)
            parents[operation] = parent; outputs[operation] = state
            print("Prepared native parent: \(operation)"); fflush(stdout)
        }

        func follow(_ parent: Document, _ suggestion: [String: Any], writesToSource: Bool = false, answers: [[String: Any]]? = nil) async throws -> (Document, [String: Any]) {
            let name = suggestion["operation"] as! String, title = suggestion["title"] as! String
            let fixture = byName[name]!, previous = Set(v.documents.map(\.id))
            let steps: Any = answers ?? fixture["steps"]!
            let count = report.reportEntries!.count
            stage.set("\(parent.operationName!) → \(name): looking for its button on the parent's form")
            v.tabs.selectTabViewItem(parent.item)
            do {
                try await wait { try await parent.web.evaluateJavaScript("Array.from(document.querySelectorAll('.follow-on button')).some(b=>b.textContent===\(v.jsString(title)))") as? Bool == true }
            } catch {
                print("Parent diagnostic \(parent.operationName!) → \(name):", (try? await parent.web.evaluateJavaScript("document.body.innerText")) ?? "no page"); fflush(stdout)
                throw error
            }
            stage.set("\(parent.operationName!) → \(name): pressing its button and waiting for its form")
            _ = try await parent.web.evaluateJavaScript("Array.from(document.querySelectorAll('.follow-on button')).find(b=>b.textContent===\(v.jsString(title))).click();true")
            try await wait { v.documents.contains { !previous.contains($0.id) && $0.operationName == name } }
            let child = v.documents.first { !previous.contains($0.id) && $0.operationName == name }!
            do {
                stage.set("\(parent.operationName!) → \(name): waiting for its form to start")
                try await wait { child.operationReady && !child.operationStarting && (child.completedJobID != nil || child.analysisJobID != nil) }
                try check(child.parentJobID == parent.completedJobID, "\(name) opened on another parent's result")
                var final: [String: Any] = [:]
                var answered = Set<String>()
                let ready = "!!document.querySelector('form button[type=submit]:not(:disabled)') && !document.querySelector('form fieldset:disabled')"
                for _ in 0..<30 {
                    guard let id = child.completedJobID ?? child.analysisJobID else { throw NSError(domain: name, code: 1) }
                    stage.set("\(parent.operationName!) → \(name): reading the state of its run")
                    let state = try await settled(v, id)
                    if state["state"] as? String == "complete" { final = state; break }
                    try check(state["state"] as? String == "input", "\(name) failed: \(state)")
                    let prompt = state["prompt"] as! [String: Any]
                    try check(prompt["error"] as? String == nil, "\(name) rejected its inputs: \(prompt)")
                    // Fill the visible React inputs using native setters/events. Never
                    // send a prepared answer directly across the operation bridge.
                    stage.set("\(parent.operationName!) → \(name): filling its form")
                    var token = state["token"] as! Int
                    if let answers, prompt["kind"] as? String == "form" {
                        // Answers given for this run: one question at a time, reading the form again after each, because a choice
                        // can change which questions the form asks (the funnel plot asks for a target only with its first plot).
                        var form = prompt
                        for step in answers {
                            let wanted = step["name"] as? String ?? ""
                            let fields = form["fields"] as? [[String: Any]] ?? []
                            guard fields.contains(where: { $0["name"] as? String == wanted }) else { continue }
                            _ = try await child.web.callAsyncJavaScript(Self.fillControls, arguments: ["prompt": form, "steps": steps, "only": wanted], in: nil, contentWorld: .page)
                            try await wait { try await child.web.evaluateJavaScript(ready) as? Bool == true }
                            let again = try await settled(v, id)
                            try check(again["state"] as? String == "input", "\(name) left its form after \(wanted): \(again)")
                            form = again["prompt"] as! [String: Any]; token = again["token"] as! Int
                            answered.insert(wanted)
                        }
                        let asked = (form["fields"] as? [[String: Any]] ?? []).compactMap { $0["name"] as? String }
                        try check(Set(asked).isSubset(of: answered), "\(name) asks a question this run has no answer for: \(asked), answered \(answered.sorted())")
                    } else {
                        _ = try await child.web.callAsyncJavaScript(Self.fillControls, arguments: ["prompt": prompt, "steps": steps, "only": NSNull()], in: nil, contentWorld: .page)
                        if let asked = prompt["name"] as? String { answered.insert(asked) }
                        try await wait { try await child.web.evaluateJavaScript(ready) as? Bool == true }
                    }
                    stage.set("\(parent.operationName!) → \(name): submitting its form and waiting for the next state")
                    _ = try await child.web.evaluateJavaScript("document.querySelector('form').requestSubmit();true")
                    try await wait {
                        if child.completedJobID != nil { return true }
                        let next = try await request(v, ["action": "poll", "id": id])
                        return next["state"] as? String != "input" || next["token"] as? Int != token
                    }
                }
                try check(final["state"] as? String == "complete", "\(name) did not finish")
                if let answers {
                    let given = Set(answers.compactMap { $0["name"] as? String })
                    try check(answered == given, "\(name) asked for \(answered.sorted()), not for the answers of this run: \(given.sorted())")
                }
                stage.set("\(parent.operationName!) → \(name): waiting for its report entry")
                try await wait { child.completedJobID != nil && report.reportEntries!.count == count + 1 }
                try check(v.active === report && report.reportEntries!.last!.operation == name, "\(name) did not append to the active report")
                let html = final["html"] as? String ?? "", frames = final["frames"] as? [[String: Any]] ?? []
                try check(!html.isEmpty || !frames.isEmpty, "\(name) produced no result")
                try check(!html.contains("Error rendering"), "\(name) report failed to render")
                if !frames.isEmpty {
                    let sheets = v.documents.filter { !previous.contains($0.id) && $0.kind == "grid" }
                    // Every frame of one operation opens in ONE new worksheet document, as Windows holds them in the one sheet picked.
                    let expected = writesToSource ? 0 : (frames.contains { ($0["columns"] as? Int ?? 0) > 0 } ? 1 : 0)
                    try check(sheets.count == expected, "\(name) lost worksheet output (expected \(expected) new sheets for \(frames.count) frames, got \(sheets.count); entered=\(child.operationInputEntered), source=\(child.operationSnapshotSourceID ?? "none"))")
                    for sheet in sheets { v.remove(sheet) }
                }
                try check(v.methodHelpPath(child) != nil, "\(name) lost inherited help")
                tested.insert(name); paths += 1
                print("PASS native follow-on: \(parent.operationName!) → \(name)"); fflush(stdout)
                return (child, final)
            } catch {
                print("Follow-on diagnostic \(name):", (try? await child.web.evaluateJavaScript("document.body.innerText")) ?? "no page"); fflush(stdout)
                throw error
            }
        }

        for fixture in fixtures where fixture["parent"] == nil {
            stage.set("the parent \(fixture["operation"] as? String ?? "?")")
            let name = fixture["operation"] as! String, parent = parents[name]!, output = outputs[name]!
            for suggestion in output["suggestions"] as! [[String: Any]] {
                let (child, result) = try await follow(parent, suggestion)
                // Exercise a second link, including refitting a polynomial before
                // using its updated fit and a post-hoc test after another post-hoc.
                if child.operationName == "PolynomialRegressionChangeDegree" || (name == "OneWay" && child.operationName == "Tukey") {
                    for next in result["suggestions"] as! [[String: Any]] {
                        let (grandchild, _) = try await follow(child, next)
                        v.remove(grandchild)
                    }
                }
                v.remove(child)
            }
        }
        let expected = Set(fixtures.filter { $0["parent"] != nil }.map { $0["operation"] as! String })
        try check(tested == expected, "Missing native follow-ons: \(expected.subtracting(tested))")
        // Change both the visible worksheet and workbook after the fit. The
        // follow-on must still insert after its original selected columns.
        let source = v.newDocument(kind: "grid", title: "Original Cox data", url: v.root.appendingPathComponent("Grid/index.html"))
        try await wait { try await source.web.evaluateJavaScript("!!window.statsDirectGrid") as? Bool == true }
        stage.set("the checks on the original worksheet after the follow-ons")
        let cox = parents["CoxRegression"]!, coxOutput = outputs["CoxRegression"]!
        let dataSteps = byName["CoxRegression"]!["steps"] as! [[String: Any]]
        let columns = ["times", "events", "predictors"].map { name in
            ((dataSteps.first { $0["name"] as? String == name }!["value"] as! [String: Any])["columns"] as! [[String: Any]])[0]["values"]!
        }
        _ = try await source.web.callAsyncJavaScript(#"""
        await statsDirectGrid.loadWorkbook({name:'Cox data',sheets:[
          {name:'Original',rows:13,columns:4,headerRow:true,cells:[
            ...['times','events','predictor','note'].map((text,col)=>({col,row:0,text,kind:'text'})),
            ...columns.flatMap((c,col)=>c.map((n,i)=>({col,row:i+1,text:String(n),kind:'number'}))),
            {col:3,row:1,text:'keep original note',kind:'text'}]},
          {name:'Other',rows:3,columns:2,headerRow:false,cells:[{col:0,row:0,text:'do not change',kind:'text'}]}]});
        return true;
        """#, arguments: ["columns": columns], in: nil, contentWorld: .page)
        try await wait { try await source.web.evaluateJavaScript("statsDirectGrid.analysisSource().sheetName==='Original'") as? Bool == true }
        var snapshot = try await source.web.evaluateJavaScript("statsDirectGrid.analysisSource()") as! [String: Any]
        snapshot["selection"] = [0, 1, 2]
        cox.operationSourceID = source.id; cox.operationSnapshotSourceID = source.id; cox.operationSourceSnapshot = snapshot
        cox.operationInputEntered = false; cox.operationInputRange = ["columns": [0, 1, 2], "firstRow": 2, "lastRow": 13]
        // The page reports the loaded workbook's first sheet before React has drawn its sheet tabs: wait for the tab, then click it.
        func sheetTab(_ index: Int) async throws {
            try await wait { try await source.web.evaluateJavaScript("document.querySelectorAll('.sheetbar button').length > \(index)") as? Bool == true }
            _ = try await source.web.evaluateJavaScript("document.querySelectorAll('.sheetbar button')[\(index)].click();true")
        }
        try await sheetTab(1)
        try await wait { try await source.web.evaluateJavaScript("statsDirectGrid.analysisSource().sheetName==='Other'") as? Bool == true }
        let otherBefore = try await source.web.evaluateJavaScript("statsDirectGrid.csvData()") as! String
        let unrelated = v.newDocument(kind: "grid", title: "Unrelated workbook", url: v.root.appendingPathComponent("Grid/index.html"))
        try await wait { try await unrelated.web.evaluateJavaScript("!!window.statsDirectGrid") as? Bool == true }
        let unrelatedBefore = try await unrelated.web.evaluateJavaScript("statsDirectGrid.csvData()") as! String
        let baseline = (coxOutput["suggestions"] as! [[String: Any]]).first { $0["operation"] as? String == "CoxBaselineToWorksheet" }!
        let (exported, _) = try await follow(cox, baseline, writesToSource: true)
        try check(exported.operationSourceSnapshot?["sheetName"] as? String == "Original", "Export changed the source for the next follow-on")
        let otherAfter = try await source.web.evaluateJavaScript("statsDirectGrid.csvData()") as! String
        let unrelatedAfter = try await unrelated.web.evaluateJavaScript("statsDirectGrid.csvData()") as! String
        try check(otherAfter == otherBefore && unrelatedAfter == unrelatedBefore, "Follow-on changed an unrelated sheet or workbook")
        try await sheetTab(0)
        try await wait { try await source.web.evaluateJavaScript("statsDirectGrid.analysisSource().sheetName==='Original'") as? Bool == true }
        let csv = try await source.web.evaluateJavaScript("statsDirectGrid.csvData()") as! String
        let headings = csv.components(separatedBy: .newlines)[0].components(separatedBy: ",")
        try check(Array(headings.prefix(3)) == ["times", "events", "predictor"] && headings.count > 4 && headings.last == "note" && csv.contains("keep original note"), "Follow-on ignored the original selected columns: \(headings)")
        print("PASS: follow-on writes to the original worksheet/range after changing sheet and workbook; unrelated data preserved")
        v.remove(exported); v.remove(source); v.remove(unrelated)
        try await funnelFromWorksheet(v, byName["LogisticRegression"]!, "LogisticRegressionFunnelPlot", columns: ["total", "response", "predictors", "unit"],
            titles: ["operations", "deaths", "older", "urgent", "hospital"], units: 8, plot: "proportion", target: 0.05, follow)
        try await funnelFromWorksheet(v, byName["PoissonRegression"]!, "PoissonRegressionFunnelPlot", columns: ["response", "exposure", "predictors", "unit"],
            titles: ["Infections", "Bed-days", "Surgical", "Intensive care", "Hospital"], units: 10, plot: "rate", target: 2, follow)
        print("PASS: \(paths) native parent/follow-on paths; all \(tested.count) follow-on operations; one active report; inherited help and worksheet output")
        for parent in parents.values { v.remove(parent) }
    }

    typealias Follow = @MainActor (Document, [String: Any], Bool, [[String: Any]]?) async throws -> (Document, [String: Any])

    // The funnel plot that follows a logistic regression (Windows 5.4.16) or a Poisson regression (5.4.28), from a worksheet: the
    // invented hospitals of the Windows reference example. The regression is calculated from the worksheet's own values and its form
    // stands on that worksheet, as after a run from it. Funnel plot is pressed three times: as offered, observed/expected with an
    // allowance for over-dispersion, and about a typed target. The second time the plot after a logistic regression leaves out the
    // hospital of fewer than 100 cases, as in the Windows test (5.4.35), and the report says so and still lists it; the plot of rates
    // has no such question. Each time the hospitals' column is ticked under Worksheet columns. The
    // numbers are those of the same runs with the column entered, which the engine and R suites check.
    @MainActor static func funnelFromWorksheet(_ v: Viewer, _ regression: [String: Any], _ operation: String, columns order: [String], titles expectedTitles: [String],
                                               units: Int, plot: String, target typed: Double, _ follow: Follow) async throws {
        let name = regression["operation"] as! String, label = "\(name): the funnel plot"
        stage.set("\(label) from a worksheet")
        let exampleURL = URL(fileURLWithPath: FileManager.default.currentDirectoryPath).appendingPathComponent("Tests/RScriptExamples/\(operation).json")
        let example = try JSONSerialization.jsonObject(with: Data(contentsOf: exampleURL)) as! [String: Any]
        var inputs: [String: [[String: Any]]] = [:]
        for input in example["inputs"] as! [[String: Any]] { inputs[input["name"] as! String] = input["columns"] as? [[String: Any]] }
        let columns: [[String: Any]] = order.flatMap { inputs[$0]! }
        let titles = columns.map { $0["title"] as! String }, rows = (columns[0]["values"] as! [Any]).count
        try check(titles == expectedTitles, "The Windows example of \(operation) changed its columns: \(titles)")
        let sheet = v.newDocument(kind: "grid", title: "Hospitals", url: v.root.appendingPathComponent("Grid/index.html"))
        try await wait { try await sheet.web.evaluateJavaScript("!!window.statsDirectGrid") as? Bool == true }
        _ = try await sheet.web.callAsyncJavaScript(#"""
        const rows=columns[0].values.length+1;
        await statsDirectGrid.loadWorkbook({name:'Hospitals',sheets:[{name:'Hospitals',rows,columns:columns.length,headerRow:true,cells:[
          ...columns.map((c,col)=>({col,row:0,text:c.title,kind:'text'})),
          ...columns.flatMap((c,col)=>c.values.map((n,i)=>({col,row:i+1,text:String(n),kind:typeof n==='number'?'number':'text'})))]}]});
        return true;
        """#, arguments: ["columns": columns], in: nil, contentWorld: .page)
        try await wait { try await sheet.web.evaluateJavaScript("statsDirectGrid.analysisSource().sheetName==='Hospitals'") as? Bool == true }
        var snapshot = try await sheet.web.evaluateJavaScript("statsDirectGrid.analysisSource()") as! [String: Any]
        snapshot["selection"] = [0, 1, 2, 3]
        // The regression of the worksheet's values, through the engine.
        func calculated(_ operation: String, _ steps: [[String: Any]], parent: String? = nil) async throws -> (String, [String: Any]) {
            let id = UUID().uuidString
            var start: [String: Any] = ["action": "start", "id": id, "operation": operation]
            if let parent { start["parent"] = parent }
            _ = try await request(v, start)
            var state = try await settled(v, id)
            for step in steps {
                let prompt = state["prompt"] as? [String: Any] ?? [:]
                let asked = state["state"] as? String == "input" && prompt["name"] as? String == step["name"] as? String
                try check(asked, "\(operation) did not ask for \(step["name"] ?? "?"): \(state)")
                _ = try await request(v, ["action": "answer", "id": id, "token": state["token"]!, "value": step["value"]!])
                state = try await settled(v, id)
            }
            try check(state["state"] as? String == "complete", "\(operation) did not finish: \(state)")
            return (id, state)
        }
        var parentSteps: [[String: Any]] = []
        for step in regression["steps"] as! [[String: Any]] {
            var step = step
            if let name = step["name"] as? String, let own = inputs[name] { step["value"] = ["source": "Hospitals", "columns": own] }
            parentSteps.append(step)
        }
        let (job, fitted) = try await calculated(name, parentSteps)
        let parent = v.newDocument(kind: "operation", title: name, url: v.root.appendingPathComponent("Grid/operation.html"))
        // The form is given its worksheet as StatsDirect gives it when a form is opened from one (`initialOperationSource`): the
        // page's ready message then sets the source at once. Left to read the worksheet itself, the form ends that read by
        // starting its analysis, and the read is asynchronous: when it ended after the completed job was bound below, the
        // job was released and the fit begun again, and the follow-on's button never came (a hosted run of 23 December 2026).
        parent.operationSourceID = sheet.id; parent.initialOperationSource = snapshot
        try await wait { parent.operationReady }
        try check(parent.initialOperationSource == nil, "The form took the worksheet it was given when its page was ready")
        parent.operationSnapshotSourceID = sheet.id; parent.operationSourceSnapshot = snapshot
        parent.operationName = name; parent.completedJobID = job
        parent.operationInputEntered = false; parent.operationInputRange = ["columns": [0, 1, 2, 3], "firstRow": 2, "lastRow": rows + 1]
        v.operationScript(parent, "configure", v.analysisCatalog[name]!)
        v.operationScript(parent, "update", fitted)
        let offered = (fitted["suggestions"] as! [[String: Any]]).first { $0["operation"] as? String == operation }
        guard let funnel = offered else { throw NSError(domain: "FollowOnWorkflow", code: 3, userInfo: [NSLocalizedDescriptionKey: "Funnel plot is not offered after \(name)"]) }
        try check(funnel["title"] as? String == "Funnel plot", "The follow-on is called Funnel plot: \(funnel)")
        let unit: [String: Any] = ["name": "unit", "kind": "grid", "value": ["source": "Hospitals", "columns": inputs["unit"]!]]
        func option(_ name: String, _ value: String) -> [String: Any] { ["name": name, "kind": "option", "value": value] }
        func dispersion(_ value: Bool) -> [String: Any] { ["name": "overdispersion", "kind": "boolean", "value": value] }
        let target: [String: Any] = ["name": "target", "kind": "number", "value": typed]
        let leavesOut = operation == "LogisticRegressionFunnelPlot"
        func cases(_ least: Int) -> [[String: Any]] { leavesOut ? [["name": "leastcases", "kind": "integer", "value": least]] : [] }
        let runs: [(String, [[String: Any]])] = [
            ("as offered", [unit, option("plot", plot), option("targetkind", "overall"), dispersion(false)] + cases(1)),
            ("observed/expected with over-dispersion", [unit, option("plot", "ratio"), dispersion(true)] + cases(100)),
            ("a typed target", [unit, option("plot", plot), option("targetkind", "typed"), target, dispersion(false)] + cases(1))]
        for (run, answers) in runs {
            stage.set("\(label) from a worksheet, \(run)")
            let (child, result) = try await follow(parent, funnel, false, answers)
            let (reference, entered) = try await calculated(operation, answers, parent: job)
            let values = result["values"] as? NSDictionary, expected = entered["values"] as? NSDictionary
            let html = result["html"] as? String ?? ""
            let names = (inputs["unit"]![0]["values"] as! [String])
            let listed = Set(names).allSatisfy { html.contains($0) }
            try check(values != nil && values == expected, "\(label), \(run), from the worksheet differs from the same run with the column entered: \(String(describing: values)) against \(String(describing: expected))")
            try check(values?["units"] as? Double == Double(units) && html.contains("Units (\(titles.last!)) = \(units)<"), "\(label), \(run), reads \(units) hospitals from the worksheet column: \(String(describing: values))")
            try check(listed && html.contains("<svg"), "\(label), \(run), lists the hospitals and draws its chart")
            let note = "1 unit with fewer than 100 cases is not shown on the plot. It is in the table and in all the calculations."
            let left = leavesOut && run == runs[1].0
            try check(html.contains(note) == left && html.contains("not shown") == left, "\(label), \(run), \(left ? "says which units the plot leaves out" : "leaves no unit out")")
            try check(child.operationSnapshotSourceID == sheet.id, "\(label), \(run), stands on the regression's worksheet")
            _ = try await request(v, ["action": "release", "id": reference])
            v.remove(child)
            print("PASS: \(label) from a worksheet, \(run): \(units) hospitals from the ticked column, the numbers of the entered run, table and chart"); fflush(stdout)
        }
        v.remove(parent); v.remove(sheet)
    }

    static let fillControls = #"""
    const tick=()=>new Promise(r=>setTimeout(r,0));
    const change=async(input,value)=>{
      if(!input)throw new Error('Missing input control');
      if(input.type==='checkbox'||input.type==='radio'){if(input.checked!==Boolean(value))input.click();}
      else {Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(input,String(value));input.dispatchEvent(new Event('input',{bubbles:true}));}
      await tick();
    };
    async function fill(p,root){
      if(p.kind==='form'){
        const children=Array.from(root.children).filter(e=>e.classList.contains('embedded-prompt'));
        for(let i=0;i<p.fields.length;i++)if(only==null||p.fields[i].name===only)await fill(p.fields[i],children[i]);
        return;
      }
      const step=steps.find(s=>s.kind===p.kind&&(s.name===p.name||(s.name==null&&s.prompt===p.prompt)));
      if(!step)throw new Error('Unexpected follow-on prompt: '+JSON.stringify(p));
      const v=step.value;
      if(p.kind==='boolean'){
        const box=root.querySelector('input[type=checkbox]');
        if(box)await change(box,v);else await change(root.querySelectorAll('.yesno input')[v?0:1],true);
      } else if(['option','options','selectList'].includes(p.kind)){
        const inputs=root.querySelectorAll('.choices input'),offset=p.kind==='selectList'&&p.allowNone&&!p.multiple?1:0;
        if(offset&&v.length===0)await change(inputs[0],true);
        for(let i=0;i<p.options.length;i++){
          const key=p.options[i].value,wanted=p.kind==='options'?v[key]:p.kind==='option'?String(v)===String(key):v.includes(Number(key));
          if(inputs[i+offset].type==='checkbox'||wanted)await change(inputs[i+offset],wanted);
        }
      } else if(p.kind==='fields'){
        const inputs=root.querySelectorAll('.fields input');
        for(let i=0;i<p.fields.length;i++)await change(inputs[i],v[p.fields[i].name]);
      } else if(p.kind==='grid'){
        // A follow-on that asks for a column of its own (the funnel plot's unit of each row). The parents here were entered,
        // so the column is entered too: its name, then each cell typed in the cell editor with Return to move down.
        if(v.columns.length!==1)throw new Error('The suite enters one column: '+p.name);
        const chooser=root.querySelector('.column-chooser');
        if(chooser){
          // The parent came from a worksheet: the column is ticked under Worksheet columns, as a person does.
          const wanted=' \u00b7 '+v.columns[0].title;
          const label=Array.from(chooser.querySelectorAll('label')).find(l=>l.querySelector('span').textContent.endsWith(wanted));
          if(!label)throw new Error('The worksheet offers no column '+v.columns[0].title+': '+chooser.textContent);
          await change(label.querySelector('input'),true);
          return;
        }
        const names=root.querySelector('details');names.open=true;
        for(let i=0;i<100&&!names.querySelector('.field input');i++)await new Promise(r=>setTimeout(r,20));
        const until=async(test,what)=>{
          for(let i=0;i<400;i++){if(test())return;await new Promise(r=>setTimeout(r,25));}
          throw new Error('Entering the column '+p.name+': '+what+' (the editor reads "'+editor.textContent+'" and holds "'+cell.value+'")');
        };
        const editor=root.querySelector('.cell-editor'),cell=editor.querySelector('input');
        const at=row=>editor.textContent.startsWith('Row '+(row+1)+',');
        const key=name=>cell.dispatchEvent(new KeyboardEvent('keydown',{key:name,bubbles:true}));
        // The grid takes no typing while it loads.
        await until(()=>!root.querySelector('fieldset:disabled'),'its grid is still loading');
        await change(names.querySelector('.field input'),v.columns[0].title);
        const values=v.columns[0].values.map(String);
        // The table opens with twelve rows; a longer column needs its "+ 10 rows" button first, until a row is left below it.
        const held=()=>Number(root.querySelector('.grid-tools span').textContent.split(' ')[0]);
        const more=Array.from(root.querySelectorAll('.grid-tools button')).find(b=>b.textContent==='+ 10 rows');
        while(held()<=values.length){const before=held();more.click();await until(()=>held()>before,'the table took no more rows');}
        await until(()=>at(0)&&cell.value==='','the editor does not start on an empty first row');
        for(let i=0;i<values.length;i++){
          await change(cell,values[i]);
          key('Enter');await tick();
          // Nothing more is typed until the editor shows the next row, empty. A value typed while it still shows the last one
          // is not a change when the two are equal (North, North), and on a slow hosted runner of 23 December 2026 the column
          // then reached the engine short of its rows.
          await until(()=>at(i+1)&&cell.value==='','the editor did not move to an empty row '+(i+2));
        }
        // The column is read back from the grid, last row first, before the form is submitted.
        for(let i=values.length-1;i>=0;i--){
          key('ArrowUp');await tick();
          await until(()=>at(i)&&cell.value===values[i],'row '+(i+1)+' does not hold '+values[i]);
        }
      } else await change(root.querySelector('.field input'),v);
    }
    for(let attempt=0;attempt<100&&!document.querySelector('form');attempt++)await new Promise(r=>setTimeout(r,20));
    await fill(prompt,document.querySelector('form'));
    await new Promise(r=>setTimeout(r,450)); // allow combined-form validation previews to settle
    return true;
    """#
}
