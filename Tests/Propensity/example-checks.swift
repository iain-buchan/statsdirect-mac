import AppKit
import WebKit

/// The worked example of the Help page in the real application (Windows: tests/Propensity/GuideChecks.cs and ExampleChecks.cs):
/// the training data of the Example workbook, weighting for the people who were trained, then matching without and with a
/// caliper, each result in the report and on in R.
extension PropensityChecks {
    /// What a user may type about eligibility: plain text, whatever characters it holds.
    static let eligibility = "Unemployed adults <25 & over, enrolled 1975 to 1977; earnings \"measured\" in 1978"

    static func fixture(_ name: String) throws -> URL {
        guard let url = Bundle.main.url(forResource: name, withExtension: nil, subdirectory: "PropensityFixtures") else { throw failure("Missing fixture \(name)") }
        return url
    }
    /// The teaching data (614 people, 185 of them trained): what Windows' own tests compare the workbook with.
    static func people() throws -> [[String]] {
        let text = try String(contentsOf: fixture("lalonde.csv"), encoding: .utf8).replacingOccurrences(of: "\r", with: "")
        return text.split(separator: "\n").dropFirst().map { $0.split(separator: ",", omittingEmptySubsequences: false).map(String.init) }
    }
    /// MatchIt's pairs for these data with linear terms, as Windows recorded them: treated then control, as places among the 614.
    static func referencePairs(caliper: Bool) throws -> [[Int]] {
        let lines = try String(contentsOf: fixture("matching-reference.txt"), encoding: .utf8).replacingOccurrences(of: "\r", with: "").components(separatedBy: "\n")
        guard let at = lines.firstIndex(of: "case\tlinear,largest," + (caliper ? "0.2" : "0")) else { throw failure("No reference pairs") }
        func row(_ key: String) -> [Int] {
            let line = lines[(at + 1)...].prefix { !$0.hasPrefix("case\t") }.first { $0.hasPrefix(key + "\t") } ?? ""
            return line.dropFirst(key.count + 1).split(separator: ",").compactMap { Int($0) }
        }
        return zip(row("treated"), row("control")).map { [$0, $1] }
    }

    static func exampleChecks(_ v: Viewer) async throws {
        v.openExampleWorkbook()
        try await wait("the Example workbook") {
            guard let doc = v.active, doc.kind == "grid", doc.gridPageReady, doc.pendingWorkbook == nil else { return false }
            return doc.isDistributedExample
        }
        guard let book = v.active else { throw failure("No Example workbook") }
        try await sheet(book, "Regression")
        try await teachingData(book)

        let guide = try await open(v, guides: 1)
        try await until(guide, "q('#pool') && " + emptyRoles, "a new analysis starts with no variable chosen")
        try check(try await holds(guide, "!q('#accept') && !q('#run') && !q('#design')"), "no analysis runs and no report is offered on opening")
        let policy = try await page(guide, "return q('meta[http-equiv=Content-Security-Policy]').content") as? String ?? ""
        try check(policy.hasPrefix("default-src 'none';"), "the page's own policy denies everything it does not name")
        let reached = try await page(guide, "try{await fetch('https://www.statsdirect.com/');return 'reached'}catch{return 'refused'}") as? String
        try check(reached == "refused", "a web request from the page is refused")

        try await choosing(v, guide, book)
        try await press(guide, "#next")
        try await until(guide, "q('#treated')?.value==='' && q('#scale')?.value===''", "no coding of the treatment or the outcome is supplied")
        try await choose(guide, "#treated", "1")
        try await choose(guide, "#scale", "continuous")
        try await press(guide, "#detect")
        try await press(guide, "#next")
        try await until(guide, "q('#weight') && !q('#weight').checked && !q('#match').checked && !q('#confirmStudy').checked", "the method and the design await a choice")
        try await press(guide, "#weight")
        try await press(guide, "[name='target'][value='ATT']")
        try await choose(guide, "#plan", eligibility)
        _ = try await page(guide, "q('#plan').dispatchEvent(new FocusEvent('focusin',{bubbles:true}))")
        try check(try await holds(guide, "q('#plan').spellcheck && q('#plan').getAttribute('autocorrect')==='off' && [...document.querySelectorAll('input')].every(field=>!field.spellcheck)"),
                  "typed values are not changed, and a misspelt word in the note is marked only")
        try await press(guide, "#confirmStudy")
        try await press(guide, "#next")
        try await press(guide, "#allLinear")
        try await press(guide, "#next")
        try await press(guide, "#tab1")
        try await until(guide, "q('#accept') && !q('#accept').checked && !document.body.innerText.includes('1,214.07')", "the effect is withheld while the design is reviewed")
        try await printing(v, guide)

        let design = try await report(v, guide, effect: false, pairs: 0)
        let text = design.record ?? ""
        try check(!text.contains("NSW1") && !text.contains("9930.046") && !text.contains("Unemployed"), "the record of a design holds no value of the data and not the typed note")
        try await until(guide, "q('#accept') && !q('#accept').checked", "the reviewed design is still there")
        let weighted = try await report(v, guide, effect: true, pairs: 0)

        try await press(guide, "nav [data-step='2']")
        try await press(guide, "#match")
        try await tick(guide, "[name='target'][value='ATT']")
        try await tick(guide, "#confirmStudy")
        try await press(guide, "#next")
        try await until(guide, "q('#order')?.value==='' && !q('#noCaliper').checked && !q('#useCaliper').checked", "no matching order or distance is supplied")
        try await choose(guide, "#order", "largest")
        try await press(guide, "#noCaliper")
        if try await holds(guide, "q('#allLinear') && !q('#allLinear').disabled") { try await press(guide, "#allLinear") }
        try await press(guide, "#next")
        try await press(guide, "#tab1")
        try await until(guide, "q('#accept') && !q('#accept').checked", "matching is reviewed on its own")
        let matched = try await report(v, guide, effect: true, pairs: 185)

        try await press(guide, "nav [data-step='3']")
        try await press(guide, "#useCaliper")
        try await until(guide, "q('#caliper')?.value===''", "no caliper width is supplied")
        try await choose(guide, "#caliper", "0.2")
        try await press(guide, "#next")
        try await press(guide, "#tab1")
        try await until(guide, "q('#accept') && !q('#accept').checked", "a changed caliper asks for the review again")
        let caliper = try await report(v, guide, effect: true, pairs: 117)
        let reports = v.documents.filter { $0.kind == "report" }
        try check(reports.count == 1 && reports.first?.reportEntries?.count == 4 && book.isDistributedExample && !book.gridDirty,
                  "all the results are in one report, and the Example workbook is as it was")

        guard let output = reports.first else { throw failure("No report") }
        try await inR(v, output, weighted, pairs: 0)
        try await inR(v, output, matched, pairs: 185)
        try await inR(v, output, caliper, pairs: 117)
        try await afterwards(v, guide, book, matched, caliper)
    }

    /// Every value of the training columns against the file that Windows' tests hold, and the columns before them.
    static func teachingData(_ book: Document) async throws {
        let held = try await read(book, "Regression"), people = try people()
        let letters = ["CI", "CJ", "CK", "CL", "CM", "CN", "CO", "CP", "CQ", "CR"]
        let headings = ["Training ID", "Training", "Age (training)", "Education", "Race (training)", "Married", "No diploma", "Earnings 1974", "Earnings 1975", "Earnings 1978"]
        let block = held.names.filter { letters.contains($0.0) }
        try check(held.names.count > 20 && block.map(\.0) == letters && block.map(\.1) == headings,
                  "the training variables are columns CI to CR")
        var differences = 0
        for (j, letter) in letters.enumerated() {
            let values = held.columns[letter] ?? []
            guard values.count >= people.count else { throw failure("Column \(letter) is short") }
            for (i, person) in people.enumerated() {
                let expected = person[j]
                let same = (values[i] as? String).map { $0 == expected } ?? ((values[i] as? Double).map { abs($0 - (Double(expected) ?? .nan)) < 1e-9 } ?? false)
                if !same { differences += 1 }
            }
            if values.dropFirst(people.count).contains(where: { !($0 is NSNull) }) { differences += 1 }
        }
        try check(people.count == 614 && differences == 0, "all 614 people of the worked example are read as they are, in their own rows")
    }

    /// Roles by the selection bar, by the worksheet's selection and by the list, and the selections that are refused.
    static func choosing(_ v: Viewer, _ guide: PropensityGuide, _ book: Document) async throws {
        func bar(_ press: String) async throws {
            _ = try await js(book.web, "[...document.querySelectorAll('.range-picker button')].find(b=>b.textContent===\(quoted(press))).click();return true")
        }
        func pick(_ role: String) async throws {
            try await PropensityChecks.press(guide, "[data-role='\(role)']")
            try await PropensityChecks.press(guide, "#pick")
            try await wait("the worksheet's selection bar") {
                guard v.active === book else { return false }
                return try await js(book.web, "return !!document.querySelector('.range-picker')") as? Bool == true
            }
        }
        func back(_ label: String) async throws {
            try await wait(label) { v.active === guide.document && book.worksheetRangePick == nil && !guide.picking }
            try await until(guide, "q('#pick') && !q('#pick').disabled", "the guide's controls are back")
        }
        try await pick("exposure")
        let asked = try await js(book.web, "return document.querySelector('.range-picker').innerText") as? String ?? ""
        try check(asked.contains("Select treatment or exposure (1 column)"), "the worksheet's own selection bar asks for the treatment column")
        // F1 is then for the analysis that waits for the columns, as on Windows, and not for the worksheet they are picked on.
        v.currentMethodHelp()
        try await wait("the chapter, during a pick") {
            v.helpPane.visible && v.helpPane.web.url?.path == "/regression_and_correlation/propensity_scores.htm"
        }
        try check(v.active === book && guide.picking, "F1 while columns are being picked opens the chapter of this analysis, and the pick goes on")
        v.helpPane.hide()
        try await wait("Help closed") { !v.helpPane.visible }
        try await bar("Cancel")
        try await back("Cancel returns to the guide")
        try check(try await holds(guide, emptyRoles), "Cancel in the selection bar chooses nothing and returns to the guide")

        // CJ and CK are columns 89 and 90 of the worksheet: 88 and 89 from nought.
        try await pick("exposure")
        try await grid(book, "selectCells({x:87,y:1,width:2,height:2})")
        try await wait("the selection shown") { try await js(book.web, "return document.querySelector('.range-picker span').textContent.includes('CJ')") as? Bool == true }
        try await bar("Use selection")
        try await wait("the refusal in the bar") {
            try await js(book.web, "return document.querySelector('.range-picker [role=alert]')?.textContent.includes('just one visible column')===true") as? Bool == true
        }
        try check(v.active === book && guide.picking, "two columns are refused for the treatment, in the bar, where the selection can be corrected")
        try await grid(book, "selectCells({x:87,y:2,width:1,height:2})")
        try await wait("the corrected selection") { try await js(book.web, "return !document.querySelector('.range-picker [role=alert]')") as? Bool == true }
        try await bar("Use selection")
        try await back("Use selection returns to the guide")
        try await until(guide, "role('exposure')==='CJ' && !role('outcome') && !role('baseline') && !role('id')", "the treatment")
        try check(true, "the column chosen on the worksheet becomes the treatment, and nothing else is chosen")

        // Coming back to the guide's tab ends a choice that is still open.
        try await pick("outcome")
        try await front(v, guide.document)
        try await back("coming back ends the choice")
        let kept = try await holds(guide, "role('exposure')==='CJ' && !role('outcome')")
        let closed = try await js(book.web, "return !document.querySelector('.range-picker')") as? Bool
        try check(kept && closed == true,
                  "coming back to the guide ends the choice of columns and keeps the roles")

        // A selection on another worksheet assigns nothing, and says where to select.
        try await column(guide, "CR")
        try await front(v, book)
        try await sheet(book, "Nonparametric")
        try await front(v, guide.document)
        try await until(guide, "q('#pool') && q('#source').innerText.includes('Regression')", "another worksheet in view does not change the guide's own")
        try await press(guide, "[data-role='baseline']")
        try await press(guide, "#useSelection")
        try await until(guide, "q('#notice').innerText.includes('Select columns on Regression') && role('baseline')===''", "a selection on another worksheet assigns nothing")
        try await press(guide, "#pick")
        try await until(guide, "q('#notice').innerText.includes('Activate Regression in ')", "the selection bar needs the guide's worksheet in view")
        try check(v.active === guide.document, "columns are chosen only on the guide's own worksheet, and the guide says which that is")
        try await front(v, book)
        try await sheet(book, "Regression")
        // The last column with a heading and the empty one after it, wherever a later version of the workbook ends.
        guard let last = try await read(book, "Regression").names.last?.0 else { throw failure("No column with a heading") }
        let end = columnNumber(last)
        try await grid(book, "selectCells({x:\(end - 1),y:1,width:2,height:1})")
        try await front(v, guide.document)
        try await press(guide, "#useSelection")
        try await until(guide, "q('#notice').innerText.includes('Column \(columnLetters(end + 1)) is hidden or has no heading') && role('baseline')===''", "a selection with a column that has no heading assigns nothing")
        try await front(v, book)
        try await grid(book, "selectCells({x:88,y:2,width:7,height:2})")
        try await front(v, guide.document)
        try check(try await holds(guide, "role('baseline')===''"), "a new selection on the worksheet never assigns columns on its own")
        try await press(guide, "#useSelection")
        try await until(guide, "role('baseline')==='CK,CL,CM,CN,CO,CP,CQ' && role('outcome')==='CR' && !role('id')", "seven baseline variables from the worksheet's selection")
        try await press(guide, "[data-role='id']")
        try await column(guide, "CI")
        try await until(guide, "role('id')==='CI'", "the record ID")
        try check(true, "baseline variables come from the worksheet's selection, and the outcome and the record ID from the list")
    }

    /// The step in view, printed to a file: the design's own words and charts are on the paper, and the buttons are not.
    static func printing(_ v: Viewer, _ guide: PropensityGuide) async throws {
        let config = WKPDFConfiguration()
        let data = try await guide.document.web.pdf(configuration: config)
        try check(guide.canPrint && data.starts(with: Data("%PDF".utf8)), "the step in view can be printed")
        let rules = try await page(guide, "return [...document.styleSheets].some(s=>[...s.cssRules].some(r=>r.conditionText==='print'||r.media?.mediaText==='print'))") as? Bool
        try check(rules == true, "the page has its own print layout")
    }

    /// The optional editor uses the reviewed rows, but neither submits the R script nor creates a result.
    static func editScript(_ v: Viewer, _ guide: PropensityGuide, pairs: Int) async throws -> String {
        let tabs = v.documents.count
        func results() -> [String] { v.documents.flatMap { ($0.reportEntries ?? []).map(\.id) } }
        let before = results(), sharing = v.aiSharing
        let revision = sharing.revision, history = sharing.historyRevision, approved = sharing.accepted
        let document = sharing.shareDocument, workbook = sharing.shareWorkbook
        try await until(guide, "q('#run') && !q('#run').disabled && q('#editScript') && !q('#editScript').disabled", "Run and Edit R script are both available")
        try await press(guide, "#editScript")
        try await wait("the standalone R editor") { !guide.writing && v.active?.kind == "r" }
        guard let tab = v.active, let pane = tab.rConsolePane else { throw failure("No editable R tab") }
        try check(v.documents.count == tabs + 1 && results() == before && v.propensityGuides.contains(where: { $0 === guide }),
                  "Edit R script opens one new tab, leaves the guide open and creates no report or result")
        try check(tab.operationName == PropensityGuide.operation && v.methodHelpPath(tab) == PropensityGuide.helpPath,
                  "the editor keeps the method's own Help")
        try await wait("a ready R editor without running the script") {
            guard pane.session.state == "ready", !tab.web.isLoading else { return false }
            return try await js(tab.web, "return window.StatsDirectRConsole?.snapshot()?.state === 'ready'") as? Bool == true
        }
        let code = pane.sourceText
        let idle = try await js(tab.web, """
            const s=StatsDirectRConsole.snapshot(), editor=document.getElementById('script-source');
            return s.mode==='script' && !s.history.length && !s.transcript.some(e=>e.kind==='input') &&
                !!editor && !editor.readOnly && !editor.disabled && editor.value===s.script && s.script.includes('d <- data.frame(');
            """) as? Bool
        try check(idle == true && !pane.isBusy && !pane.hasWorkspace && !pane.aiWrittenScript,
                  "Script is editable and ready with no command, execution or prior workspace")
        let top = try await js(tab.web, """
            const editor=document.getElementById('script-source');
            return document.activeElement===editor && editor.selectionStart===0 && editor.selectionEnd===0 && editor.scrollTop===0 && editor.scrollHeight>editor.clientHeight;
            """) as? Bool
        try check(top == true, "a long script opens at its first line, where its settings are")
        let method = pairs == 0 ? "lm(outcome ~ treated" : "matching <- list("
        try check(code.contains(method) && code.contains("includeEffect <- TRUE") && code.contains("d <- data.frame(") &&
                  !code.contains("NSW1") && !code.contains("PSID") && !code.contains(eligibility),
                  "the reviewed analysis has data and its own method without person IDs or the eligibility note")
        try check(sharing.revision == revision && sharing.historyRevision == history && sharing.accepted == approved &&
                  sharing.shareDocument == document && sharing.shareWorkbook == workbook,
                  "opening the editor does not change sharing or consent")
        _ = try await js(tab.web, """
            const editor=document.getElementById('script-source');
            editor.value+='# local edit'; editor.dispatchEvent(new Event('input',{bubbles:true})); return true;
            """)
        try await wait("local edits in the R tab") { pane.sourceText.hasSuffix("# local edit") }
        try check(pane.hasUnsavedChanges && !pane.hasWorkspace && results() == before, "editing the script stays local and never runs it")
        v.remove(tab)
        try await front(v, guide.document)
        try await until(guide, "q('#run') && !q('#run').disabled && q('#editScript') && !q('#editScript').disabled", "return to the unchanged reviewed design")
        return code
    }

    /// Presses Design report or Run and checks the item that reaches the report.
    static func report(_ v: Viewer, _ guide: PropensityGuide, effect: Bool, pairs: Int) async throws -> ReportEntry {
        let earlier = v.documents.first { $0.kind == "report" }?.reportEntries?.count ?? 0
        let tabs = v.documents.count, opens = earlier == 0 ? 1 : 0
        try check(try await holds(guide, "!q('#editScript')"), "Edit R script stays unavailable before final review")
        var draft: String?
        if effect {
            try await press(guide, "#accept")
            try await press(guide, "#next")
            draft = try await editScript(v, guide, pairs: pairs)
        }
        try await press(guide, effect ? "#run" : "#design")
        try await wait("the result in the report") { v.active?.kind == "report" && v.active?.reportEntries?.count == earlier + 1 && !guide.writing }
        guard let output = v.active, let entry = output.reportEntries?.last, let record = entry.record else { throw failure("No result with a record") }
        try check(v.documents.count == tabs + opens && v.propensityGuides.first === guide, "the report comes to the front, the guide stays open behind it, and no R window opens")
        try check(entry.title == caption && entry.operation == "PropensityMatchedAnalysis" && entry.recipe && entry.helpPath == PropensityGuide.helpPath,
                  "the result has the analysis name, its Help page and a recipe for Continue in R")

        if let draft {
            // Only the first comment, the time of the run, may differ.
            let replay = try await script(v, entry)["text"] as? String ?? ""
            try check(draft.drop(while: { $0 != "\n" }) == replay.drop(while: { $0 != "\n" }),
                      "Edit R script and Continue in R use identical data, settings and code")
        }
        let run = object(record), settings = run["parameters"] as? [String: Any] ?? [:]
        let input = (run["inputs"] as? [[String: Any]])?.first ?? [:], columns = input["columns"] as? [[String: Any]] ?? []
        let plan = settings["target"] as? String == "ATT" && settings["includeEffect"] as? Bool == effect && settings["exposure"] as? String == "CJ"
        let sizes = (settings["vars"] as? [Any])?.count == 7 && (settings["rows"] as? [Any])?.count == 614 && columns.count == (effect ? 9 : 8)
        try check(run["title"] as? String == caption && input["sheet"] as? String == "Regression" && input["mode"] as? String == "PropensityRows" && plan && sizes,
                  effect ? "the record keeps the design, its rows and the released outcome" : "the record of a design keeps no pointer to the outcome")
        let matching = settings["matching"] as? [String: Any]
        if pairs == 0 { try check(matching == nil, "a weighted design has no pairs") }
        else {
            let made = matching?["pairs"] as? [[Int]] ?? [], width = matching?["caliper"] as? Double
            try check(made.count == pairs && made == (try referencePairs(caliper: pairs != 185)) && matching?["order"] as? String == "largest" && width == (pairs == 185 ? nil : 0.2),
                      "the \(pairs) pairs are the ones MatchIt chooses, with their order and caliper")
        }

        let place = "document.getElementById('result-'+\(quoted(entry.id)))"
        try await wait("the result on the report's page") { try await js(output.web, "const e=\(place);return !!e?.querySelector('table')&&!!e?.querySelector('svg')") as? Bool == true }
        let shown = try await js(output.web, "return (\(place)).innerText") as? String ?? ""
        let numbers = shown.replacingOccurrences(of: ",", with: "").replacingOccurrences(of: "−", with: "-").filter { !$0.isWhitespace }
        let wanted = pairs == 185 ? ["894.37", "-495.12", "2283.86"] : pairs == 117 ? ["1770.60", "-56.03", "3597.23"] : ["1214.07", "-350.28", "2778.43"]
        try check(shown.contains("614") && shown.contains("185") && shown.contains("429") && shown.contains(eligibility), "the people and the typed note reach the report as they are")
        if effect, !wanted.allSatisfy({ numbers.contains($0) }) { print("The report says: " + shown.prefix(2500)) }
        if effect { try check(numbers.contains("95%") && wanted.allSatisfy { numbers.contains($0) }, "the report gives \(wanted[0]) with 95% interval \(wanted[1]) to \(wanted[2])") }
        else { try check(!numbers.contains(wanted[0]), "the report of a design withholds the comparison") }
        let clean = try await js(output.web, "const e=\(place);return e.querySelectorAll('svg').length>=3&&!e.querySelector('script,iframe,input,[onclick],[onerror]')") as? Bool
        try check(clean == true, "three charts, and no control or script of the page, are in the result")
        try await front(v, guide.document)
        return entry
    }

    /// The script behind Continue in R, from the worksheet as it is now.
    static func script(_ v: Viewer, _ entry: ReportEntry) async throws -> [String: Any] {
        let record = entry.record ?? ""
        let frames = try await v.recordFrames(record)
        return try await withCheckedThrowingContinuation { continuation in
            v.analysisRequest(["record": record, "title": NSNull(), "frames": frames], entry: "statsdirect_r_script") { continuation.resume(with: $0) }
        }
    }
    static func inR(_ v: Viewer, _ report: Document, _ entry: ReportEntry, pairs: Int) async throws {
        let written = try await script(v, entry), text = written["text"] as? String ?? ""
        let method = pairs == 0 ? "lm(outcome ~ treated" : "matching <- list("
        try check(written["hasRecipe"] as? Bool == true && written["dataUnavailable"] as? Bool != true && text.contains("d <- data.frame(") && text.contains(method) && !text.contains("NSW1"),
                  "Continue in R writes the whole analysis from the open workbook, with no record ID in it")
        let before = v.documents.count
        v.performReportAction(report, action: "continueInR", resultID: entry.id)
        try await wait("the R tab") { v.documents.count == before + 1 && v.active !== report && v.status.stringValue.hasPrefix("R script of the analysis opened") }
        guard let tab = v.active, tab.operationName == PropensityGuide.operation else { throw failure("No R tab") }
        try check(v.methodHelpPath(tab) == PropensityGuide.helpPath, "Continue in R opens the script in a tab of its own, with this method's Help")
        v.remove(tab)

        let rscript = ProcessInfo.processInfo.environment["R_SCRIPT"] ?? "/usr/local/bin/Rscript"
        guard FileManager.default.isExecutableFile(atPath: rscript) else { throw failure("R is needed for these checks: set R_SCRIPT to Rscript") }
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: folder) }
        let estimate = pairs == 185 ? "894.36" : pairs == 117 ? "1770.59" : "1214.07122329"
        let test = pairs == 0 ? "stopifnot(nrow(d)==614, sum(d$treated)==185, abs(difference - \(estimate)) < 1e-6)"
            : "stopifnot(nrow(d)==614, identical(fittedPairs,selected), nrow(matched_pairs)==\(pairs), abs(as.numeric(effect[3]) - \(estimate)) < 0.02)"
        let file = folder.appendingPathComponent("analysis.R")
        try (text + "\n" + test + "\ncat('CHECKED\\n')\n").write(to: file, atomically: true, encoding: .utf8)
        let run = Process(), pipe = Pipe()
        run.executableURL = URL(fileURLWithPath: rscript)
        run.arguments = ["--vanilla", file.path]
        run.currentDirectoryURL = folder
        run.standardOutput = pipe; run.standardError = pipe
        try run.run()
        let output = try await Task.detached { try pipe.fileHandleForReading.readToEnd() ?? Data() }.value
        run.waitUntilExit()
        let said = String(decoding: output, as: UTF8.self)
        if run.terminationStatus != 0 || !said.contains("CHECKED") { print("R said: " + said.suffix(2500)) }
        try check(run.terminationStatus == 0 && said.contains("CHECKED"), "R arrives at the same \(pairs == 0 ? "weighted" : "matched") estimate, \(pairs == 0 ? "for 185 trained people" : "from the same \(pairs) pairs")")
    }

    /// The workbook saved, closed, changed and gone: what Continue in R answers, and what the guide does.
    static func afterwards(_ v: Viewer, _ guide: PropensityGuide, _ book: Document, _ matched: ReportEntry, _ caliper: ReportEntry) async throws {
        try await front(v, book)
        let before = book.gridVersion
        // Row 2 of the worksheet is the first person: Age (training) is 37.
        try await edit(book, column: 88, row: 1, "38")
        try await wait("the edit") { book.gridVersion > before && !book.gridValuePending }
        try await front(v, guide.document)
        try await until(guide, "q('#reload') && document.body.innerText.includes('The worksheet has changed. Reload the data and review your design again.')", "an edit to the worksheet is noticed")
        try check(try await holds(guide, "!q('#run') || q('#run').disabled || q('#run').closest('[inert]')!=null"), "an analysis of a worksheet that has changed cannot be run")
        try check(try await holds(guide, "!q('#editScript') || q('#editScript').disabled || q('#editScript').closest('[inert]')!=null"), "a stale guide cannot open an R script")
        let printOffered = offered(v, #selector(Viewer.printPage)).enabled
        try check(!guide.canPrint && !printOffered, "the pre-edit design cannot be printed from the stale guide")
        let changed = try await script(v, matched), text = changed["text"] as? String ?? ""
        try check(changed["dataUnavailable"] as? Bool == true && text.contains("A worksheet column has changed since this analysis.") && !text.contains("d <- data.frame("),
                  "Continue in R refuses a column that has changed since the analysis")
        try await edit(book, column: 88, row: 1, "37")
        let restored = try await script(v, matched), refusal = restored["dataUnavailable"] as? Bool == true ? restored["text"] as? String ?? "" : ""
        try check(refusal.isEmpty, "with the value as it was, Continue in R writes the script again\(refusal.isEmpty ? "" : ": " + refusal.prefix(300))")
        try await press(guide, "#reload")
        try await until(guide, "role('exposure')==='CJ' && !q('#run') && !q('#reload')", "Reload worksheet restarts the review with the same variables")
        try check(guide.canPrint && offered(v, #selector(Viewer.printPage)).enabled, "printing returns after a successful reload")
        v.closeDocument(guide.document)

        // The same workbook from its file, once it is closed: every result is read again without the grid.
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("Training study.xlsx")
        try? FileManager.default.removeItem(at: file)
        var saved = false
        v.saveExcel(book, to: file) { saved = true }
        try await wait("the workbook saved") { saved && !book.fileBusy }
        v.remove(book)
        try await wait("no workbook open") { !v.documents.contains { $0.kind == "grid" } }
        func saying(_ path: String) throws -> ReportEntry {
            var run = object(caliper.record), inputs = run["inputs"] as? [[String: Any]] ?? []
            guard !inputs.isEmpty else { throw failure("No input in the record") }
            inputs[0]["path"] = path
            run["inputs"] = inputs
            let record = String(decoding: try JSONSerialization.data(withJSONObject: run), as: UTF8.self)
            return ReportEntry(id: caliper.id, title: caliper.title, operation: caliper.operation, body: "", record: record)
        }
        let read = try await script(v, saying(file.path)), again = read["text"] as? String ?? ""
        try check(read["dataUnavailable"] as? Bool != true && again.contains("d <- data.frame("), "a workbook that is closed is read again from its file")
        let gone = try await script(v, saying(file.path + ".gone.xlsx")), lost = gone["text"] as? String ?? ""
        try check(gone["dataUnavailable"] as? Bool == true && lost.contains("Open the original workbook") && !lost.contains("d <- data.frame("),
                  "Continue in R says to open the workbook when it is neither open nor where it was")
        try? FileManager.default.removeItem(at: file)
    }
    /// Types over one cell of the worksheet, by its place from nought: row 1 is the row below the headings.
    static func edit(_ book: Document, column: Int, row: Int, _ text: String) async throws {
        let before = book.gridVersion
        _ = try await js(book.web, "statsDirectGrid.setCellText({col:\(column),row:\(row),text:\(quoted(text))});return true")
        try await wait("the cell") { book.gridVersion > before && !book.gridValuePending }
    }
}
