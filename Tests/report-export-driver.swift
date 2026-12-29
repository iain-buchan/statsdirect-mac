import Cocoa
import CryptoKit
import PDFKit

@main struct ReportExportTests {
    // A failed integration check should exit with a diagnostic, not raise a
    // Swift trap and leave a macOS "quit unexpectedly" dialog on the desktop.
    static func precondition(_ ok:Bool,_ message:String="Report check failed",file:StaticString=#fileID,line:UInt=#line) {
        guard ok else {print("FAIL: \(message) (\(file):\(line))");fflush(stdout);exit(1)}
    }

    @MainActor static func main() {
        guard CommandLine.arguments.count>1 else {
            print("Run this test host with Scripts/test-report-export.sh and an output directory.");exit(2)
        }
        let app=NSApplication.shared;app.setActivationPolicy(.regular)
        let viewer=Viewer();app.delegate=viewer
        UserDefaults.standard.set(false,forKey:"automaticUpdateChecks")
        DispatchQueue.main.asyncAfter(deadline:.now()+0.5) {
            Task { @MainActor in
                do {
                    if let index=CommandLine.arguments.firstIndex(where:{$0=="--legacy-file" || $0=="--report-file"}),index+1<CommandLine.arguments.count {
                        try await archived(viewer, url:URL(fileURLWithPath:CommandLine.arguments[index+1]), output:URL(fileURLWithPath:CommandLine.arguments[1]))
                    } else if CommandLine.arguments.contains("--release-tail-only") {try await releaseTail(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--notebook-import-only") {try await notebookImports(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--notebook-only") {try await notebooks(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--network-only") {try await networkIsolation(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--saving-only") {try await reportSaving(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--help-links-only") {try await helpLinkRoundTrips(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--office-clipboard-only") {try await officeClipboard(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--single-region-only") {try await singleRegion(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--raster-readback-only") {try await rasterReadbackRegression(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--images-only") {try await imageEditing(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--svg-isolation-only") {try await importedRCharts(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]));try await reportSanitizing(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--deletion-only") {try await deletions(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--chart-clicks-only") {try await clicksBesideCharts(viewer)}
                    else if CommandLine.arguments.contains("--presentation-only") {try await presentation(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--creole-only") {try await creolePresentation(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--alignment-only") {try await chartAlignment(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--transfer-only") {try await transfers(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--legacy-only") {try await legacy(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))}
                    else if CommandLine.arguments.contains("--records-only") {try await runRecords(viewer, output:URL(fileURLWithPath:CommandLine.arguments[1]))} else {try await run(viewer)}
                    print("PASS: native report exports");fflush(stdout)}
                catch {print("FAIL:",error.localizedDescription,(error as NSError).userInfo);fflush(stdout);exit(1)}
                if !CommandLine.arguments.contains("--stay-open") {viewer.closeApproved=true;app.terminate(nil)}
            }
        }
        app.run()
    }
    @MainActor static func run(_ v: Viewer) async throws {
        let output=URL(fileURLWithPath:CommandLine.arguments[1]);try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true)
        // Which records the shared recipes cover is the engine's answer (the recipe its writer would use for the record), in the order asked,
        // a result without a record having none: an ordinary method by its name, a follow-on routed by its parent only when the record names
        // the analysis it continued or lets the writer infer it, and nothing unreadable.
        let covered=await v.recipesAvailable(for:[#"{"operation":"TPaired"}"#,nil,#"{"operation":"Ranv","parameters":{}}"#,#"{"operation":"ProbitMore","rootOperation":"Logit"}"#,
            #"{"operation":"ProbitMore","parameters":{}}"#,#"{"operation":"PCRScores","rootOperation":"PCRCovariance"}"#,#"{"operation":"PCRScores"}"#,"not a record"])
        precondition(covered==[true,false,true,true,false,true,false,false],"nested parentFiles routing must preserve ordinary and routed R recipe availability, by the record: \(covered)")
        let noRecords=await v.recipesAvailable(for:[nil,nil])
        precondition(noRecords==[false,false],"results without a record have no recipe")
        func dataset(_ columns:[[Int]]) -> [String:Any] {
            ["complete":true,"rowCount":columns[0].count,"columns":columns.enumerated().map{["title":$0.offset==0 ? "Before":"After","values":$0.element,"index":$0.offset]}]
        }
        for (operation,values) in [("TPaired",[[312,242,340,388,296,254,391,402,290],[300,201,232,312,220,256,328,330,231]]),("Chi2by2",[[12,3],[8,17]])] {
            let result=try await TutorTools.run(operation:operation,dataset:dataset(values),agreement:operation=="TPaired",studyType:"neither",preferences:[:]) { request in
                try await withCheckedThrowingContinuation { c in v.analysisRequest(request,entry:"statsdirect_operation"){c.resume(with:$0)} }
            }
            let entryID=UUID().uuidString
            // The engine's record of the run and its recipe flag come with the completed output, as the hosts take them.
            let record=result["record"] as? String
            precondition(record != nil && result["recipe"] as? Bool == true,"\(operation): the completed output must carry the record of the run and its recipe flag")
            let body="<section class='engine-report'>"+(result["html"] as! String)+"</section>"
            // Keep the paired entry's help metadata for Method Help after reopening.
            // Mac exports omit generated footers; authored report links remain content.
            v.appendReport(ReportEntry(id:entryID,title:operation,operation:operation,body:body,record:record,recipe:true,helpPath:operation=="TPaired" ? v.analysisCatalog[operation]?["help"] as? String : nil))
        }
        // LOESS runs its script through R, and its chart is the SVG R drew (square, 432 by 432 points): it must reach the pane and every export like the engine's SVG charts.
        do {
            func check(_ ok:Bool,_ message:String) throws { if !ok { throw NSError(domain:"ReportExportTests",code:1,userInfo:[NSLocalizedDescriptionKey:message]) } }
            let y=[12,13,11,15,14,13,12,16,15,14,13,12,11,11,13,14], x=[90,85,60,95,80,70,65,99,92,88,75,55,50,48,77,83]
            func frame(_ title:String,_ values:[Int]) -> [String:Any] { ["source":"Export test","columns":[["title":title,"values":values]]] }
            func request(_ body:[String:Any]) async throws -> [String:Any] { try await withCheckedThrowingContinuation { c in v.analysisRequest(body,entry:"statsdirect_operation"){c.resume(with:$0)} } }
            let id=UUID().uuidString
            var output=try await request(["action":"start","id":id,"operation":"LOESS"])
            let deadline=Date().addingTimeInterval(60)
            while Date()<deadline, !["complete","failed","cancelled"].contains(output["state"] as? String ?? "") {
                if output["state"] as? String=="input", let prompt=output["prompt"] as? [String:Any], let token=output["token"] {
                    try check((prompt["error"] as? String ?? "").isEmpty,"LOESS prompt error: \(prompt)")
                    let name=prompt["name"] as? String ?? "", kind=prompt["kind"] as? String ?? ""
                    let value:Any = name=="outcome" ? frame("Hgb",y) : name=="predictors" ? frame("eGFR",x) : name=="saveRScript" ? true
                        : kind=="boolean" ? (prompt["defaultValue"] as? Bool ?? false) : kind=="option" ? ((prompt["options"] as? [[String:Any]])?.first?["value"] ?? "") : (prompt["defaultValue"] ?? "")
                    output=try await request(["action":"answer","id":id,"token":token,"value":value])
                } else { try await Task.sleep(nanoseconds:50_000_000); output=try await request(["action":"poll","id":id]) }
            }
            _=try? await request(["action":"release","id":id])
            try check(output["state"] as? String=="complete","LOESS did not complete: \(output["error"] ?? "")")
            let html=output["html"] as? String ?? ""
            try check(html.contains("<svg") && html.contains("</svg>") && !html.contains("data:image/png;base64,") && html.contains("userdir &lt;-") && html.contains("Residual Standard Error"),"LOESS report lacks R's SVG chart or script")
            v.appendReport(ReportEntry(id:UUID().uuidString,title:"LOESS",operation:"LOESS",body:"<section class='engine-report'>"+html+"</section>",record:nil))
            print("PASS: LOESS through R: the report carries R's chart as inline SVG and the script");fflush(stdout)
        }
        let rows=(1...65).map{"<tr><td>Observation \($0)</td><td>\($0).25</td><td>-2.5</td><td>1.2e-7</td></tr>"}.joined()
        v.appendReport(ReportEntry(id:UUID().uuidString,title:"Export table checks",operation:"",body:"<h1>Export table checks</h1><table><thead><tr><th rowspan='2'>Measurement</th><th colspan='3'>Results</th></tr><tr><th>Estimate</th><th>Difference</th><th>P value</th></tr></thead><tbody>\(rows)</tbody></table><p><strong>All report entries included</strong> — α = 0.05, 95% CI, χ<sup>2</sup> and CO<sub>2</sub>.</p>",record:nil))
        let report=v.active!
        for _ in 0..<100 where report.web.isLoading {try await Task.sleep(nanoseconds:100_000_000)}
        let chartFonts=try await report.web.evaluateJavaScript("[...document.querySelectorAll('.engine-report svg text')].every(el=>getComputedStyle(el).fontFamily.includes('Arial'))") as! Bool
        precondition(chartFonts,"New engine SVG charts must use Arial")
        precondition(try await report.web.evaluateJavaScript("getComputedStyle(document.querySelector('.report-body .ci')).color==='rgb(0, 0, 255)'&&getComputedStyle(document.querySelector('.report-body .pval')).color==='rgb(0, 127, 0)'") as? Bool == true,"real paired-test and chi-square output uses the Creole palette")
        try await report.web.evaluateJavaScript("window.scrollTo(0,0)")
        let picture = try await report.web.takeSnapshot(configuration: nil)
        if let tiff = picture.tiffRepresentation, let bitmap = NSBitmapImageRep(data: tiff), let png = bitmap.representation(using: .png, properties: [:]) {
            try png.write(to: output.appendingPathComponent("creole-native-preview.png"))
        }
        for format in ReportFormat.allCases {
            let data=try await v.reportExportData(report,format:format)
            try data.write(to:output.appendingPathComponent("combined-report."+format.rawValue))
            if format == .html {
                let html=String(decoding:data,as:UTF8.self)
                precondition(html.contains("56.111111")&&html.contains("8.64")&&html.contains("Observation 65"))
                let footers = try await report.web.callAsyncJavaScript("return new DOMParser().parseFromString(html,'text/html').querySelectorAll('article.report-entry .report-links').length;",
                    arguments:["html":html],in:nil,contentWorld:.defaultClient) as? Int
                precondition(html.contains("<svg") && footers == 0,"Mac HTML keeps vector charts without manufacturing method-help footers")
                precondition(html.contains("Residual Standard Error")&&html.contains("svglite"),"the LOESS report's inline SVG chart must survive HTML export")
                precondition(!html.contains("onclick=") && !html.contains("statsDirectReport.postMessage") && !html.contains("file:///"))
                print("PASS: HTML contains every result and inline vector charts including R's, without generated help footers, app handlers or file paths")
            }
            if format == .pdf {
                let pdf=PDFDocument(data:data)!,text=pdf.string ?? ""
                precondition(pdf.pageCount>1&&text.contains("56.111111")&&text.contains("Observation 65")&&text.contains("All report entries included"))
                for i in 0..<pdf.pageCount {let rect=pdf.page(at:i)!.bounds(for:.mediaBox);precondition(rect.height<900&&rect.width<650)}
                print("PASS: paginated PDF contains all results across \(pdf.pageCount) A4 pages")
            }
            print("Wrote",format.rawValue,data.count,"bytes");fflush(stdout)
        }
        // Exercise the actual WebKit selection path without changing the system clipboard.
        try await report.web.evaluateJavaScript("document.querySelector('.report-body').focus();window.getSelection().selectAllChildren(document.querySelector('.report-body'))")
        guard let copied=try await v.reportScript(report,method:"clipboard") else { throw LegacyReportError("The report selection was empty during clipboard verification.") }
        let clipboard=try JSONSerialization.jsonObject(with:Data(copied.utf8)) as! [String:String]
        precondition(clipboard["html"]!.contains("data:image/png;base64,") && !clipboard["html"]!.contains("<svg"))
        precondition(clipboard["html"]!.contains("x:str=\"Observation 65\"") && clipboard["html"]!.contains("mso-number-format"))
        precondition(clipboard["text"]!.contains("Observation 65\t65.25\t-2.5\t1.2e-7"))
        precondition(!clipboard["text"]!.contains("220240") && !clipboard["html"]!.contains("Continue in R"))
        try Data(clipboard["html"]!.utf8).write(to:output.appendingPathComponent("clipboard.html"))
        try await report.web.evaluateJavaScript("let row=document.querySelector('table').rows[1];let range=document.createRange();range.selectNodeContents(row);let sel=window.getSelection();sel.removeAllRanges();sel.addRange(range);")
        // Use the actual native clipboard path: it passes the editor's selected
        // fragment so partial cells cannot inherit a whole result's help link.
        let partialBoard=NSPasteboard.withUniqueName();defer {partialBoard.releaseGlobally()}
        precondition(try await v.transferReportClipboard(report,command:"copy",pasteboard:partialBoard))
        precondition(partialBoard.string(forType:.string)=="3\t17\t20" && (partialBoard.string(forType:.html)?.contains("<table") ?? false),"partial table clipboard must contain only the selected row")
        try await report.web.evaluateJavaScript("window.getSelection().removeAllRanges()")
        let empty=try await v.reportScript(report,method:"clipboard")
        precondition(empty==nil)
        print("PASS: full report, partial table row and empty selection clipboard paths; numbers, labels, chart and TSV")
        // Reopened standalone HTML must support all export formats too.
        let reopened=try await v.importReport(output.appendingPathComponent("combined-report.html"))
        for _ in 0..<100 where reopened.web.isLoading {try await Task.sleep(nanoseconds:100_000_000)}
        // The saved page carries the results' metadata block (as the Windows report writes it); reopening keeps the results apart
        // with the records of their runs, verbatim, so Continue in R works again, and marks their R availability.
        let savedHTML=try String(contentsOf:output.appendingPathComponent("combined-report.html"),encoding:.utf8)
        precondition(savedHTML.contains("<meta name=\"statsdirect-report-format\" content=\"1\">") && savedHTML.contains("<script type=\"application/json\" id=\"statsdirect-report-data\">") && savedHTML.contains("\"version\":1"),"the saved HTML must carry the report metadata block")
        // Each result's `html` in the block is the markup of its block in the exported page, with the presentation resolved, as the
        // Windows report saves each `.report-body` and rebuilds the result from it when it opens the file: not the editor's own markup.
        let blockText=savedHTML.components(separatedBy:"<script type=\"application/json\" id=\"statsdirect-report-data\">").last!.components(separatedBy:"</script>")[0]
        let blockEntries=((try? JSONSerialization.jsonObject(with:Data(blockText.utf8))) as? [String:Any])?["entries"] as? [[String:Any]] ?? []
        let exportedBlocks=(try? await withCheckedThrowingContinuation { (c:CheckedContinuation<Any,Error>) in report.web.callAsyncJavaScript("return Object.fromEntries([...new DOMParser().parseFromString(html,'text/html').querySelectorAll('article.report-entry[id]')].map(a=>[a.id,a.innerHTML]))",arguments:["html":savedHTML],in:nil,in:.defaultClient) { c.resume(with:$0) } }) as? [String:String] ?? [:]
        precondition(blockEntries.count==4 && exportedBlocks.count==4,"the block and the page must hold the four results: \(blockEntries.count), \(exportedBlocks.count)")
        for (i,entry) in blockEntries.enumerated() {
            let html=entry["html"] as? String ?? "", id=entry["id"] as? String ?? ""
            precondition(html==exportedBlocks["result-"+id] && html.contains("style=\"") && html != report.reportEntries![i].body,"result \(i)'s html in the block must be its exported block's inner markup with the presentation resolved")
        }
        print("PASS: each result's html in the metadata block is its exported block's markup, as the Windows report saves and reopens it");fflush(stdout)
        let restored=reopened.reportEntries ?? []
        precondition(restored.count==4 && restored[0].operation=="TPaired" && restored[0].record != nil && restored[0].recipe && restored[1].operation=="Chi2by2" && restored[1].record != nil && restored[1].recipe && restored[2].record==nil && restored[3].record==nil,"reopened entries: \(restored.map{($0.operation,$0.record != nil,$0.recipe)})")
        precondition(restored[0].record==report.reportEntries![0].record && restored[1].record==report.reportEntries![1].record,"a reopened record must be the saved text verbatim")
        let reopenedR=try await reopened.web.evaluateJavaScript("[...document.querySelectorAll('.report-entry')].map(e=>e.dataset.r||'')") as! [String]
        precondition(reopenedR==["recipe","recipe","",""],"data-r after reopening: \(reopenedR)")
        print("PASS: the saved HTML carries the metadata block, and reopening restores each result with its record of the run and its R availability");fflush(stdout)
        let roundtrip=try await v.reportExportData(reopened,format:.docx)
        try roundtrip.write(to:output.appendingPathComponent("reopened-report.docx"))
        print("PASS: standalone HTML reopens and exports to DOCX")
        v.tabs.selectTabViewItem(report.item)
        try await editing(v, report: report, output: output)
        try await singleRegion(v, output: output)
        try await macReportControls(v)
        try await chartResizing(v, report: report, output: output)
        try await transfers(v, output: output)
        try await deletions(v, output: output)
        try await legacy(v, output: output)
        try await semanticContainers(v, output: output)
        try await stylesheetPresentation(v, output: output)
        try await presentation(v, output: output)
        try await runRecords(v, output: output)
        try await creolePresentation(v, output: output)
        try await chartAlignment(v, output: output)
        try await reportSaving(v, output: output)
        try await importedRCharts(v, output: output)
        try await reportSanitizing(v, output: output)
        try await imageEditing(v, output: output)
        try await notebooks(v, output: output)
        try await notebookImports(v, output: output)
        try await networkIsolation(v, output: output)
        try await helpLinkRoundTrips(v, output: output)
        try await officeClipboard(v, output: output)
        await printedElsewhere()
    }

    /// AppKit can report the end of printing on WebKit's print thread, not the main one: the export ends as reported.
    @MainActor static func printedElsewhere() async {
        let printer=ReportPDFPrinter()
        nonisolated(unsafe) let operation=NSPrintOperation(view:NSView())
        var reason=""
        do {
            _=try await withCheckedThrowingContinuation { (pending: CheckedContinuation<Data,Error>) in
                printer.start("<p>Twelve</p>",pending)
                Thread.detachNewThread { printer.printed(operation,success:false,contextInfo:nil) }
            }
        } catch { reason=error.localizedDescription }
        precondition(reason=="PDF printing did not complete.","the end of printing reported off the main thread: \(reason)")
        print("PASS: the end of printing can be reported on another thread than the main one");fflush(stdout)
    }

    /// Resume the remaining release checks after a qualified report prefix.
    /// The default CI path above continues to run the complete suite.
    @MainActor static func releaseTail(_ v: Viewer, output: URL) async throws {
        try await imageEditing(v, output: output)
        try await notebooks(v, output: output)
        try await notebookImports(v, output: output)
        try await networkIsolation(v, output: output)
        try await helpLinkRoundTrips(v, output: output)
        try await officeClipboard(v, output: output)
        await printedElsewhere()
    }

    @MainActor static func macReportControls(_ v: Viewer) async throws {
        let report=v.makeReport();try await settled(report)
        func waitForToolbar(_ predicate: String, _ message: String) async throws {
            let deadline = Date().addingTimeInterval(5)
            while Date() < deadline {
                if (try? await report.web.evaluateJavaScript(predicate)) as? Bool == true { return }
                try await Task.sleep(for: .milliseconds(50))
            }
            let actual = (try? await report.web.evaluateJavaScript("""
                (() => {
                  const selection = getSelection(), anchor = selection?.anchorNode;
                  const selected = (anchor?.nodeType === 1 ? anchor : anchor?.parentElement)?.closest('.report-entry');
                  const r = document.querySelector('[data-command=continueInR]');
                  const help = document.querySelector('[data-command=methodHelp]');
                  return JSON.stringify({ ready: document.readyState, selected: selected?.dataset.resultId ?? null,
                    r: r && { disabled: r.disabled, how: r.dataset.how, target: r.dataset.target, title: r.title },
                    helpDisabled: help?.disabled ?? null });
                })()
                """)) as? String ?? "toolbar state unavailable"
            throw NSError(domain: "ReportControls", code: 1, userInfo: [NSLocalizedDescriptionKey: "\(message) — \(actual)"])
        }
        precondition(report.reportEditing && !report.reportDirty && report.reportEntries!.isEmpty,"empty report starts editable and clean")
        precondition(try await report.web.evaluateJavaScript("document.getElementById('report-results').isContentEditable&&!document.querySelector('#report-edit-toggle,[data-command=addText],.report-annotation')") as? Bool == true,"no Edit, Add text or separate notes controls")
        try await report.web.evaluateJavaScript("(()=>{const r=document.getElementById('report-results');r.focus();getSelection().selectAllChildren(r.querySelector('p'));document.execCommand('insertText',false,'A new interpretation');})()")
        try await settled(report)
        precondition(report.reportEntries?.count==1 && report.reportDirty && (report.reportEntries?.first?.body.contains("A new interpretation") ?? false),"typing directly creates report text")
        v.editReport(report,["action":"undoText"]);try await settled(report)
        precondition(report.reportEntries!.isEmpty,"typing into a blank report can be undone")
        v.editReport(report,["action":"redoText"]);try await settled(report)
        precondition(try await report.web.evaluateJavaScript("document.getElementById('report-results').textContent.includes('A new interpretation')") as? Bool==true,"blank-report typing can be redone")
        // After Redo the caret is in the restored text, as after typing it, so the button is disabled for that text; until 1.2.12 it was
        // in no result.
        try await waitForToolbar("(()=>{const b=document.querySelector('[data-command=continueInR]');return b.disabled&&b.dataset.how==='selection'&&b.dataset.target===document.querySelector('.report-entry').dataset.resultId;})()", "after Redo the caret is in the restored text")
        // The R button is disabled while the report has no recorded result (data-how none), its tooltip saying why; the native handler
        // still answers a request with no result in the status line, as the Windows one does for its menu and shortcut
        _=try await report.web.evaluateJavaScript("getSelection().removeAllRanges();document.activeElement?.blur()")
        try await waitForToolbar("document.querySelector('[data-command=continueInR]').dataset.how==='none'", "with the cursor in no result the R button has none")
        precondition(try await report.web.evaluateJavaScript("(()=>{const b=document.querySelector('[data-command=continueInR]');return b.disabled&&b.dataset.how==='none'&&b.dataset.target===''&&b.title==='Continue in R: run an analysis into this report first'&&document.querySelector('[data-command=methodHelp]').disabled;})()") as? Bool==true,"plain report text disables the R button, with the reason in its tooltip, and Help")
        v.performReportAction(report,action:"continueInR",resultID:nil)
        precondition(v.status.stringValue=="No result to continue in R: run an analysis into this report first.","a request with no result says so in the status line: \(v.status.stringValue)")
        v.appendReport(ReportEntry(id:"mac-result",title:"Paired measurements",operation:"TPaired",body:"<p id='mac-analysis'>Paired result</p>",record:"{\"schema\":\"statsdirect.run-record\",\"version\":1,\"operation\":\"TPaired\",\"title\":\"Paired measurements\",\"parameters\":[]}",recipe:true,helpPath:"Help/parametric_methods/paired_t.htm"));try await settled(report)
        try await waitForToolbar("!!document.querySelector('#mac-analysis') && !!document.querySelector('[data-command=continueInR]')", "the appended result and toolbar are ready")
        try await report.web.evaluateJavaScript("getSelection().selectAllChildren(document.getElementById('mac-analysis'))")
        try await waitForToolbar("(()=>{const b=document.querySelector('[data-command=continueInR]');return !b.disabled&&b.dataset.how==='selection'&&b.dataset.target==='mac-result'&&b.title.startsWith('Continue in R: the result the cursor is in')&&!document.querySelector('[data-command=methodHelp]').disabled;})()", "toolbar Help and R follow the selected result")
        try await report.web.evaluateJavaScript("getSelection().selectAllChildren(document.querySelector('.report-entry p'))")
        // the cursor in a text entry: Help has nothing; the R button is disabled for that entry (how selection, no record) rather than
        // continuing another result, its tooltip saying to put the cursor in a result
        let textId=report.reportEntries!.first!.id
        try await waitForToolbar("(()=>{const b=document.querySelector('[data-command=continueInR]');return b.disabled&&b.dataset.how==='selection'&&b.dataset.target===\(v.jsString(textId))&&b.title==='Continue in R: put the cursor in a result; this text has no record of a run'&&document.querySelector('[data-command=methodHelp]').disabled;})()", "the R button is disabled for the text entry the cursor is in, with the reason in its tooltip, and Help has nothing")
        // the cursor in no entry: the latest result with a record, not the last entry (a text entry appended after it)
        v.appendReport(ReportEntry(id:"mac-note",title:"Note",operation:"",body:"<p id='mac-note-text'>A note</p>",record:nil));try await settled(report)
        try await waitForToolbar("!!document.querySelector('#mac-note-text') && !!document.querySelector('[data-command=continueInR]')", "the appended note and toolbar are ready")
        _=try await report.web.evaluateJavaScript("getSelection().removeAllRanges();document.activeElement?.blur()")
        try await waitForToolbar("(()=>{const b=document.querySelector('[data-command=continueInR]');return !b.disabled&&b.dataset.how==='latest'&&b.dataset.target==='mac-result'&&b.title.startsWith('Continue in R: the result the cursor is in');})()", "with the cursor in no result the R button takes the latest result that has a record, not the last entry")
        print("PASS: Mac default editing, direct typing with undo/redo, no Edit/Add text/notes controls, contextual toolbar Help and R");fflush(stdout)
    }

    @MainActor static func presentation(_ v: Viewer, output: URL) async throws {
        func check(_ ok:Bool,_ message:String="Report presentation check failed") throws {
            guard ok else {throw NSError(domain:"ReportPresentation",code:1,userInfo:[NSLocalizedDescriptionKey:message])}
        }
        try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true)
        let report=v.makeReport()
        report.reportEntries=[ReportEntry(id:UUID().uuidString,title:"Copy/export presentation",operation:"",body:"""
        <section class="presentation-fixture">
        <h2>Custom heading</h2><p>Custom paragraph</p>
        <table class="plain"><thead><tr><th>Plain heading</th><th>Value</th></tr></thead><tbody>
        <tr><td>Precision</td><td>12.500</td></tr><tr><td>Percentage</td><td>95.00%</td></tr>
        <tr><td>Exponent</td><td>1.20e-7</td></tr><tr><td>Negative</td><td>−2.50</td></tr>
        <tr><td>Identifier</td><td>0012</td></tr><tr><td>Long identifier</td><td>1234567890123456</td></tr><tr><td>Formula text</td><td>=1+1</td></tr>
        </tbody></table>
        <table class="custom"><colgroup><col style="width:220px"><col style="width:140px"></colgroup><tbody><tr><td class="special">Custom cell</td><td>Row fill</td></tr></tbody></table>
        <pre>Preformatted  spaces\n<strong style="color:#cc0000">Bold second line</strong> <code style="font-family:Arial">Explicit code font</code></pre>
        </section>
        """,record:nil)]
        v.renderReport(report);try await settled(report)
        try await report.web.evaluateJavaScript("""
        (()=>{const s=document.createElement('style');s.textContent=`
        .presentation-fixture h2{font:normal 16pt Georgia;color:#663399;margin:12px 0 8px;text-align:center}
        .presentation-fixture p{font:normal 12pt Arial;margin:8px 0 12px;line-height:1.5}
        .presentation-fixture .plain,.presentation-fixture .plain th,.presentation-fixture .plain td{font:normal 10pt Arial;color:#222222;background:transparent;border:none;text-align:left;padding:2px 4px}
        .presentation-fixture .plain thead{background:transparent}
        .presentation-fixture .plain th{text-decoration:underline}
        .presentation-fixture .custom{border:2px solid #008000}
        .presentation-fixture .custom tr{background:#ddffee}
        .presentation-fixture .custom td{border:none}
        .presentation-fixture .custom .special{font:normal 18pt Georgia;color:#663399;background:#ffff00;text-align:center;vertical-align:middle;padding:6px 10px;border-top:2px solid #cc0000;border-bottom:3px dashed #0000cc;border-left:1px dotted #660066;border-right:none}
        .presentation-fixture pre{font:normal 14pt Georgia;white-space:pre-wrap;color:#224466;margin:10px 0;line-height:1.25}
        `;document.head.append(s);})()
        """)
        let description="""
        (()=>{const names=['fontFamily','fontSize','fontWeight','fontStyle','color','backgroundColor','textAlign','textDecorationLine','verticalAlign','paddingTop','paddingRight','paddingBottom','paddingLeft','borderTopStyle','borderTopWidth','borderTopColor','borderBottomStyle','borderBottomWidth','borderBottomColor','borderLeftStyle','borderLeftWidth','borderLeftColor','borderRightStyle'];
        const cells=[...document.querySelectorAll('.report-body td,.report-body th')];return JSON.stringify(cells.map(el=>{const c=getComputedStyle(el);return [el.textContent.trim(),Object.fromEntries(names.map(n=>[n,c[n]]))]}));})()
        """
        let expected=try await report.web.evaluateJavaScript(description) as! String
        try Data(expected.utf8).write(to:output.appendingPathComponent("presentation-live.json"))
        let before=try await report.web.evaluateJavaScript("document.querySelector('.report-body').innerHTML") as! String,revision=report.reportRevision
        for format in ReportFormat.allCases {
            let data=try await v.reportExportData(report,format:format)
            try data.write(to:output.appendingPathComponent("presentation-report."+format.rawValue))
            if format == .pdf {
                let pdf=PDFDocument(data:data)!
                try check(pdf.string!.contains("Custom cell") && pdf.string!.contains("Bold second line"))
                let fonts=pdf.findString("Custom cell",withOptions:[]).compactMap{$0.attributedString?.attribute(.font,at:0,effectiveRange:nil) as? NSFont}
                let plainFonts=pdf.findString("Plain heading",withOptions:[]).compactMap{$0.attributedString?.attribute(.font,at:0,effectiveRange:nil) as? NSFont}
                // WebKit fits the page; PDFKit returns the scaled font. Compare
                // the original 18pt/10pt ratio, not an assumed printer scale.
                try check(!plainFonts.isEmpty && fonts.contains{$0.fontName.contains("Georgia") && abs($0.pointSize/plainFonts[0].pointSize-1.8)<0.02},"PDF changed the custom cell font or relative size")
            }
        }
        let after=try await report.web.evaluateJavaScript("document.querySelector('.report-body').innerHTML") as! String
        try check(after==before)
        try check(report.reportRevision==revision)
        let reopened=try await v.importReport(output.appendingPathComponent("presentation-report.html"));try await settled(reopened)
        let imported=try await reopened.web.evaluateJavaScript(description) as! String
        try Data(imported.utf8).write(to:output.appendingPathComponent("presentation-reopened.json"))
        try check(imported==expected,"HTML reopen changed table presentation")
        try await v.reportExportData(reopened,format:.docx).write(to:output.appendingPathComponent("presentation-reopened.docx"))
        v.remove(reopened)
        v.tabs.selectTabViewItem(report.item)
        try await report.web.evaluateJavaScript("window.getSelection().selectAllChildren(document.querySelector('.report-body'))")
        let direct=try await v.reportScript(report,method:"clipboard")!
        let directHTML=(try JSONSerialization.jsonObject(with:Data(direct.utf8)) as! [String:String])["html"]!
        try Data(directHTML.utf8).write(to:output.appendingPathComponent("presentation-direct.html"))
        try await report.web.evaluateJavaScript("StatsDirectReportEditor.setEditing(true);document.querySelector('.report-body').focus();window.getSelection().selectAllChildren(document.querySelector('.report-body'))")
        let board=NSPasteboard.withUniqueName();defer{board.releaseGlobally()}
        _ = try await v.transferReportClipboard(report,command:"copy",pasteboard:board)
        let publicHTML=board.string(forType:.html)!,privateHTML=board.string(forType:Viewer.reportFragmentType)!
        try Data(publicHTML.utf8).write(to:output.appendingPathComponent("presentation-clipboard.html"))
        try Data(privateHTML.utf8).write(to:output.appendingPathComponent("presentation-private.html"))
        for (name,html,kind) in [("private",privateHTML,Viewer.reportFragmentType),("public",publicHTML,NSPasteboard.PasteboardType.html),("direct",directHTML,NSPasteboard.PasteboardType.html)] {
            let target=v.makeReport();target.reportEntries=[ReportEntry(id:UUID().uuidString,title:"Paste",operation:"",body:"<p id='paste-here'><br></p>",record:nil)]
            v.renderReport(target);try await settled(target)
            try await target.web.evaluateJavaScript("StatsDirectReportEditor.setEditing(true);document.querySelector('.report-body').focus();const r=document.createRange();r.selectNodeContents(document.getElementById('paste-here'));r.collapse(true);window.getSelection().removeAllRanges();window.getSelection().addRange(r)")
            board.clearContents();board.setString(html,forType:kind)
            _ = try await v.transferReportClipboard(target,command:"paste",pasteboard:board);try await settled(target)
            let pasted=try await target.web.evaluateJavaScript(description) as! String
            try Data(pasted.utf8).write(to:output.appendingPathComponent("presentation-\(name)-paste.json"))
            if name=="private" {try check(pasted==expected,"Private clipboard changed table styles or borders")}
            else {
                // Office receives the visible collapsed-border outline on its
                // outside cells. Other presentation must still match exactly.
                func withoutBorders(_ json:String) throws -> String {
                    var cells=try JSONSerialization.jsonObject(with:Data(json.utf8)) as! [[Any]]
                    for i in cells.indices {cells[i][1]=(cells[i][1] as! [String:String]).filter{!$0.key.hasPrefix("border")}}
                    return String(decoding:try JSONSerialization.data(withJSONObject:cells,options:.sortedKeys),as:UTF8.self)
                }
                try check(try withoutBorders(pasted)==withoutBorders(expected),"Office clipboard changed text or cell presentation")
                let edges=try await target.web.evaluateJavaScript("(()=>{const t=[...document.querySelectorAll('.report-body table')].at(-1),a=getComputedStyle(t.rows[0].cells[0]),b=getComputedStyle(t.rows[0].cells[1]);return a.borderTopColor==='rgb(204, 0, 0)'&&a.borderTopWidth==='2px'&&a.borderBottomStyle==='dashed'&&a.borderBottomColor==='rgb(0, 0, 204)'&&a.borderBottomWidth==='3px'&&a.borderLeftColor==='rgb(0, 128, 0)'&&b.borderRightColor==='rgb(0, 128, 0)'&&b.borderTopWidth==='2px';})()") as! Bool
                try check(edges,"Office clipboard changed the visible collapsed table borders")
            }
            try check(target.reportUndo.count==1,"Pasting styled content should be one undo")
            try await target.web.evaluateJavaScript("StatsDirectReportEditor.command('undo')");try await settled(target)
            let count=try await target.web.evaluateJavaScript("document.querySelectorAll('.report-body table').length") as! Int
            try check(count==0)
            v.remove(target)
        }
        v.remove(report)
        print("PASS: HTML/PDF/DOCX retain report styles, private/public/direct copy preserve table fonts and per-side borders, pasted content undoes as one edit; Office values and Word properties checked separately");fflush(stdout)
    }

    @MainActor static func stylesheetPresentation(_ v: Viewer, output: URL) async throws {
        let report=v.makeReport()
        report.reportEntries=[ReportEntry(id:UUID().uuidString,title:"Stylesheet presentation",operation:"",body:"""
        <p id="fresh-default">New report default font</p>
        <p><span class="ci">CSS confidence interval</span> <span class="pval">CSS P value</span> <span class="warn">CSS warning</span></p>
        <p class="custom-face">Custom Georgia face</p><p class="custom-face" style="font-family:'Times New Roman';font-size:18.5pt;color:#c00000">Inline font override</p>
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 240 80" width="240" height="80"><text x="10" y="40" font-family="Georgia" font-size="18">Custom chart face</text></svg>
        """,record:nil)]
        v.renderReport(report);try await settled(report)
        try await report.web.evaluateJavaScript("""
        (()=>{const s=document.createElement('style');s.textContent='.report-body .ci{color:#0000ff}.report-body .pval{color:#008000}.report-body .warn{color:#ff0000}.report-body .custom-face{font-family:Georgia;font-size:13.5pt;font-style:italic}';document.head.append(s);})()
        """)
        let computed=try await report.web.evaluateJavaScript("""
        (()=>{const style=s=>getComputedStyle(document.querySelector(s));return {font:style('#fresh-default').fontFamily,ci:style('.ci').color,pval:style('.pval').color,warn:style('.warn').color,custom:style('.custom-face').fontFamily,chart:style('.report-body svg text').fontFamily};})()
        """) as! [String:String]
        precondition(computed["font"]!.hasPrefix("Arial") && computed["custom"]!.contains("Georgia") && computed["chart"]!.contains("Georgia"))
        precondition(computed["ci"]=="rgb(0, 0, 255)" && computed["pval"]=="rgb(0, 128, 0)" && computed["warn"]=="rgb(255, 0, 0)")
        // The region holds content only: resizing the window and exporting change nothing in it.
        let snapshotScript="""
        (()=>{const body=document.querySelector('.report-body'),copy=body.cloneNode(true);copy.querySelectorAll('.report-controls').forEach(e=>e.remove());return {raw:body.innerHTML,content:copy.innerHTML};})()
        """
        let initial=try await report.web.evaluateJavaScript(snapshotScript) as! [String:String],revision=report.reportRevision
        let frame=v.window.frame
        v.window.setFrame(NSRect(x:frame.minX,y:frame.minY,width:frame.width+80,height:frame.height),display:true)
        try await settled(report)
        let resized=try await report.web.evaluateJavaScript(snapshotScript) as! [String:String]
        v.window.setFrame(frame,display:true);try await settled(report)
        precondition(initial["content"]==resized["content"] && report.reportRevision==revision,"Window resizing must not change report content")
        let before=try await report.web.evaluateJavaScript(snapshotScript) as! [String:String]
        for format in ReportFormat.allCases {try await v.reportExportData(report,format:format).write(to:output.appendingPathComponent("stylesheet-report."+format.rawValue))}
        let after=try await report.web.evaluateJavaScript(snapshotScript) as! [String:String]
        if before["content"] != after["content"] || report.reportRevision != revision {
            print("EXPORT DIAGNOSTICS: revision \(revision) -> \(report.reportRevision)")
            print("BEFORE: \(before["content"]!)");print("AFTER: \(after["content"]!)");fflush(stdout)
        }
        precondition(before["content"]==after["content"] && report.reportRevision==revision,"Export must not style or revise the live document")
        let reopened=try await v.importReport(output.appendingPathComponent("stylesheet-report.html"));try await settled(reopened)
        try await v.reportExportData(reopened,format:.docx).write(to:output.appendingPathComponent("stylesheet-reopened.docx"))
        let preserved=try await reopened.web.evaluateJavaScript("getComputedStyle(document.querySelector('.report-body svg text')).fontFamily.includes('Georgia')") as! Bool
        precondition(preserved,"Reopening must retain an existing custom chart font")
        v.remove(reopened);v.remove(report)
        print("PASS: new report Arial default, existing custom report/chart faces, stylesheet colours, HTML/PDF/DOCX export/reopen and unchanged live document/revision; Word styles checked separately")
    }

    @MainActor static func semanticContainers(_ v: Viewer, output: URL) async throws {
        let wrappers = ["main", "header", "footer", "aside", "nav", "figure", "figcaption", "address", "report-output"]
        let body = wrappers.map { tag in
            """
            <\(tag) style="font-family:Georgia;color:#245580">
            <h2>\(tag) heading</h2><p>\(tag) before <strong>bold</strong> and <a href="https://www.statsdirect.com/help/">help link</a>.</p>
            <table><thead><tr><th colspan="2">\(tag) merged heading</th></tr></thead><tbody><tr><td rowspan="2">\(tag) label</td><td>12.5</td></tr><tr><td>18.75</td></tr></tbody></table>
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 240 100" width="240" height="100" aria-label="\(tag) chart"><rect x="5" y="5" width="230" height="90" fill="#e0efff"/><text x="120" y="55" text-anchor="middle">\(tag) chart</text></svg>
            <ol><li>\(tag) first step</li><li>\(tag) second step</li></ol><p>\(tag) after</p>
            </\(tag)>
            """
        }.joined()
        let report = v.makeReport()
        report.reportEntries = [ReportEntry(id: UUID().uuidString, title: "Semantic containers", operation: "", body: body, record: nil)]
        v.renderReport(report); try await settled(report)
        let count = try await report.web.evaluateJavaScript("document.querySelectorAll('.report-body table').length") as! Int
        precondition(count == wrappers.count)
        for format in ReportFormat.allCases {
            let data = try await v.reportExportData(report, format: format)
            try data.write(to: output.appendingPathComponent("semantic-containers." + format.rawValue))
            if format == .pdf {
                let text = PDFDocument(data: data)?.string ?? ""
                precondition(wrappers.allSatisfy { text.contains($0 + " merged heading") && text.contains($0 + " chart") })
            }
        }
        let reopened = try await v.importReport(output.appendingPathComponent("semantic-containers.html"))
        try await settled(reopened)
        let retained = try await reopened.web.evaluateJavaScript("({main:!!document.querySelector('.report-body main'),aside:!!document.querySelector('.report-body aside'),tables:document.querySelectorAll('.report-body table').length,charts:document.querySelectorAll('.report-body svg').length})") as! [String: Any]
        precondition(retained["main"] as? Bool == true && retained["aside"] as? Bool == true && retained["tables"] as? Int == wrappers.count && retained["charts"] as? Int == wrappers.count)
        try await v.reportExportData(reopened, format: .docx).write(to: output.appendingPathComponent("semantic-containers-reopened.docx"))
        v.remove(reopened); v.remove(report)
        print("PASS: semantic HTML containers retain all tables/charts through native HTML/PDF export and import; DOCX structures checked separately")
    }

    /// Waits until the report page has loaded and its editor is ready, and until what the editor has sent has reached the host: a
    /// script run in the page answers only after the messages the page sent before it (reliability audit T2). At the deadline it
    /// fails, saying what it found, rather than going on as if the page were ready.
    @MainActor static func settled(_ doc: Document, line: Int = #line) async throws {
        struct NotSettled: LocalizedError { let errorDescription: String? }
        let deadline = Date().addingTimeInterval(15)
        while doc.web.isLoading {
            guard Date() < deadline else { throw NotSettled(errorDescription: "Line \(line): the report page was still loading after 15 seconds (host revision \(doc.reportRevision), \(doc.reportEntries?.count ?? 0) results)") }
            try await Task.sleep(nanoseconds: 50_000_000)
        }
        // Readiness is asked again until the deadline, so that a page whose editor comes a moment later is waited for (Codex's retest).
        while try await doc.web.evaluateJavaScript("document.readyState==='complete'&&" + (doc.kind == "report" ? "!!window.StatsDirectReportEditor" : "true")) as? Bool != true {
            guard Date() < deadline else { throw NotSettled(errorDescription: "Line \(line): the report editor was not ready after 15 seconds (expected a complete page with its editor; host revision \(doc.reportRevision))") }
            try await Task.sleep(nanoseconds: 50_000_000)
        }
        try await Task.sleep(nanoseconds: 100_000_000)
    }
    /// Waits, at most 15 seconds, until the host has a newer revision than `revision` whose last result's edited text is as expected,
    /// then fails saying what it expected and what it found (reliability audit T2, Codex's retest): a missing or wrong edit never passes.
    @MainActor static func hostEdit(_ doc: Document, after revision: Int, line: Int = #line, _ expected: String, _ matches: (String?) -> Bool) async throws {
        struct NoEdit: LocalizedError { let errorDescription: String? }
        let deadline = Date().addingTimeInterval(15)
        while !(doc.reportRevision > revision && matches(doc.reportEntries?.last?.editedBody)) {
            guard Date() < deadline else {
                throw NoEdit(errorDescription: "Line \(line): expected \(expected) after host revision \(revision); found revision \(doc.reportRevision) with edited text \(doc.reportEntries?.last?.editedBody.map { String($0.prefix(400)) } ?? "nil")")
            }
            try await Task.sleep(nanoseconds: 50_000_000)
        }
    }
    @MainActor static func editing(_ v: Viewer, report: Document, output: URL) async throws {
        let id=UUID().uuidString
        var trace:[String]=[]
        func stage(_ label:String) async throws {
            let dom=try await report.web.evaluateJavaScript("(()=>{const r=document.getElementById('report-results');const all=[...r.children],from=all.findIndex(c=>c.getAttribute('aria-label')==='Editing checks');return all.slice(Math.max(0,from)).map(c=>c.outerHTML.slice(0,c.outerHTML.indexOf('>')+1)+'['+[...c.children].map(k=>k.tagName+(k.id?'#'+k.id:'')).join(',')+']').join(' | ')})()") as? String ?? "?"
            trace.append("\(label): active=\(try await report.web.evaluateJavaScript("document.activeElement?.tagName+'.'+(document.activeElement?.id||document.activeElement?.className||'')") as? String ?? "?") undo=\(report.reportUndo.count) :: \(dom.prefix(3000))")
        }
        v.appendReport(ReportEntry(id:id,title:"Editing checks",operation:"",body:"<p id='edit-note'>Original interpretation</p><p id='edit-align'>Aligned note</p><p id='edit-heading'>Editable heading</p><p id='edit-bullet'>Interpretation bullet</p><p id='edit-number'>Interpretation step</p><p id='edit-font'>Formatting sample</p><p id='edit-super'>Superscript sample</p><p id='edit-sub'>Subscript sample</p><p id='edit-clear'>Clear sample</p><p id='edit-typing'>Typing: </p><p id='edit-indent'>Indented interpretation</p><p id='edit-nested'>Nested bullet</p><table><tr><th>Measure</th><th>Value</th></tr><tr><td>Estimate</td><td>12.5</td></tr></table>",record:nil))
        try await settled(report)
        var edits = report.reportRevision
        try await report.web.evaluateJavaScript("StatsDirectReportEditor.setEditing(true);let p=document.getElementById('edit-note');document.getElementById('report-results').focus();window.getSelection().selectAllChildren(p);document.execCommand('insertText',false,'Edited interpretation');")
        try await settled(report)
        try await hostEdit(report, after: edits, "the edited interpretation") { $0?.contains("Edited interpretation") == true }
        precondition(report.reportDirty)
        let marked=try await report.web.evaluateJavaScript("(()=>{const r=document.getElementById('report-results');return r.isContentEditable&&r.spellcheck&&r.getAttribute('autocorrect')==='off';})()") as? Bool
        precondition(marked==true,"a misspelt word in a report is marked and not changed")
        edits = report.reportRevision
        try await report.web.evaluateJavaScript("window.getSelection().selectAllChildren(document.getElementById('edit-note'));StatsDirectReportEditor.command('bold');StatsDirectReportEditor.command('underline');")
        try await settled(report)
        try await hostEdit(report, after: edits, "the edited interpretation in bold and underlined") { body in
            guard let body else { return false }
            return body.contains("Edited interpretation") && (body.contains("<b>") || body.contains("bold")) && (body.contains("<u>") || body.contains("underline"))
        }
        let formatted=report.reportEntries!.last!.editedBody!
        edits = report.reportRevision
        try await report.web.evaluateJavaScript("StatsDirectReportEditor.command('undo');")
        try await settled(report)
        try await hostEdit(report, after: edits, "the formatting undone") { $0 != formatted }
        edits = report.reportRevision
        try await report.web.evaluateJavaScript("StatsDirectReportEditor.command('redo');")
        try await settled(report)
        try await hostEdit(report, after: edits, "the formatting redone") { $0 == formatted }
        try await report.web.evaluateJavaScript("window.getSelection().selectAllChildren(document.getElementById('edit-align'));StatsDirectReportEditor.command('justifyCenter');")
        try await settled(report)
        edits = report.reportRevision
        try await report.web.evaluateJavaScript("window.getSelection().selectAllChildren(document.getElementById('edit-heading'));StatsDirectReportEditor.command('formatBlock','h2');window.getSelection().selectAllChildren(document.getElementById('edit-bullet'));StatsDirectReportEditor.command('insertUnorderedList');window.getSelection().selectAllChildren(document.getElementById('edit-number'));StatsDirectReportEditor.command('insertOrderedList');")
        try await settled(report)
        try await hostEdit(report, after: edits, "a heading, a bulleted list and a numbered list") { body in
            guard let body else { return false }
            return body.contains("<h2") && body.contains("<ul") && body.contains("<ol")
        }
        // Exercise the real focus change into font controls, not only direct commands.
        let controls=try await report.web.evaluateJavaScript("""
        (()=>{
          const editor=StatsDirectReportEditor,sel=window.getSelection(),p=document.getElementById('edit-font');
          p.closest('.report-body').focus();sel.selectAllChildren(p);
          const font=document.querySelector('[data-format=fontName]');font.dispatchEvent(new MouseEvent('mousedown',{bubbles:true}));font.focus();font.value='Times New Roman';font.dispatchEvent(new Event('change'));
          const size=document.querySelector('[data-format=fontSize]');size.dispatchEvent(new MouseEvent('mousedown',{bubbles:true}));size.focus();size.value='18.5';size.dispatchEvent(new Event('change'));
          editor.command('italic');editor.command('strikeThrough');editor.command('foreColor','#c00000');editor.command('hiliteColor','#ffff00');editor.command('lineSpacing','2');
          const leaf=[...p.querySelectorAll('*')].findLast(el=>el.textContent==='Formatting sample')||p,c=getComputedStyle(leaf);
          return {font:c.fontFamily,size:c.fontSize,color:c.color,background:[...p.querySelectorAll('*'),p].map(el=>getComputedStyle(el).backgroundColor).find(c=>c!=='rgba(0, 0, 0, 0)'),line:p.style.lineHeight,selection:sel.toString()};
        })()
        """) as! [String:Any]
        print("Editor formatting:",controls);fflush(stdout)
        try await stage("controls")
        precondition((controls["font"] as! String).contains("Times New Roman") && abs(Double((controls["size"] as! String).replacingOccurrences(of:"px",with:""))!-24.6667)<0.02)
        precondition(controls["color"] as! String=="rgb(192, 0, 0)" && controls["background"] as! String=="rgb(255, 255, 0)" && controls["line"] as! String=="2" && controls["selection"] as! String=="Formatting sample")
        try await settled(report)
        try await hostEdit(report, after: edits, "the sample in Times New Roman with double line spacing") { body in
            guard let body else { return false }
            return body.contains("Times New Roman") && body.contains("line-height")
        }
        let sized=report.reportEntries!.last!.editedBody!
        edits = report.reportRevision
        try await report.web.evaluateJavaScript("StatsDirectReportEditor.command('undo');")
        try await settled(report)
        try await hostEdit(report, after: edits, "the last formatting undone") { $0 != sized }
        edits = report.reportRevision
        try await report.web.evaluateJavaScript("StatsDirectReportEditor.command('redo');")
        try await settled(report)
        try await hostEdit(report, after: edits, "the last formatting redone") { $0 == sized }
        try await stage("sized undo/redo")
        try await report.web.evaluateJavaScript("""
        (()=>{
          const e=StatsDirectReportEditor,s=window.getSelection();
          s.selectAllChildren(document.getElementById('edit-super'));e.command('superscript');
          s.selectAllChildren(document.getElementById('edit-sub'));e.command('subscript');
          s.selectAllChildren(document.getElementById('edit-clear'));e.command('bold');e.command('foreColor','#c00000');e.command('removeFormat');
          s.selectAllChildren(document.getElementById('edit-indent'));e.command('indent');e.command('outdent');e.command('indent');
          s.selectAllChildren(document.getElementById('edit-nested'));e.command('insertUnorderedList');e.command('indent');
          const p=document.getElementById('edit-typing');s.selectAllChildren(p);s.collapseToEnd();e.command('fontSize','20');document.execCommand('insertText',false,'Larger typing');
        })()
        """)
        try await settled(report)
        let typed=try await report.web.evaluateJavaScript("getComputedStyle(document.getElementById('edit-typing').lastElementChild).fontSize") as! String
        precondition(abs(Double(typed.replacingOccurrences(of:"px",with:""))!-26.6667)<0.02)
        try await stage("second batch")
        // Native Format dispatch uses the same selection as the toolbar.
        try await report.web.evaluateJavaScript("window.getSelection().selectAllChildren(document.getElementById('edit-align'))")
        let menu=NSMenuItem(title:"Right",action:#selector(Viewer.reportFormatCommand(_:)),keyEquivalent:"");menu.representedObject=["command":"justifyRight","value":""]
        precondition(v.validateMenuItem(menu));v.reportFormatCommand(menu);try await settled(report)
        let right=try await report.web.evaluateJavaScript("document.getElementById('edit-align').style.textAlign") as! String
        precondition(right=="right")
        try await stage("justifyRight")
        try await report.web.evaluateJavaScript("StatsDirectReportEditor.command('justifyCenter');")
        try await settled(report)
        try await stage("justifyCenter")
        let chartHTML=try await report.web.evaluateJavaScript("document.querySelector('.report-body svg').outerHTML") as! String
        try await report.web.evaluateJavaScript("window.getSelection().selectAllChildren(document.querySelector('.report-entry'));StatsDirectReportEditor.command('fontSize','48');")
        let chartAfter=try await report.web.evaluateJavaScript("document.querySelector('.report-body svg').outerHTML") as! String
        precondition(chartHTML==chartAfter,"formatting a result must leave its chart unchanged")
        try await stage("fontSize 48")
        let noteBefore=try await report.web.evaluateJavaScript("document.getElementById('edit-note')?.outerHTML ?? 'missing'") as! String
        let modelBefore=report.reportEntries!.first(where:{$0.id==id})?.editedBody ?? "nil"
        v.appendReport(ReportEntry(id:UUID().uuidString,title:"Later result",operation:"",body:"<p>Later result retained</p>",record:nil))
        try await settled(report)
        if !(report.reportEntries!.first(where:{$0.id==id})?.editedBody ?? "").contains("Edited interpretation") {
            print("Editing entry before append (DOM):", noteBefore); print("Editing entry before append (model):", modelBefore.prefix(600))
            print("Editing entry after append (model):", (report.reportEntries!.first(where:{$0.id==id})?.editedBody ?? "nil").prefix(600)); print("Entries:", report.reportEntries!.map{$0.id}, "undo:", report.reportUndo.count)
            try await stage("append"); for line in trace {print(line)}; fflush(stdout)
        }
        precondition(report.reportEntries!.first(where:{$0.id==id})!.editedBody!.contains("Edited interpretation"))
        let visible=try await report.web.evaluateJavaScript("document.body.innerText") as! String
        precondition(visible.contains("Edited interpretation") && visible.contains("Later result retained"))
        // Selected chart deletion uses the same history as text formatting.
        try await report.web.evaluateJavaScript("(()=>{const picture=document.querySelector('.report-body svg');picture.dispatchEvent(new MouseEvent('click',{bubbles:true}));document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key:'Backspace',bubbles:true,cancelable:true}));})()")
        try await settled(report)
        let hiddenHTML=String(decoding:try await v.reportExportData(report,format:.html),as:UTF8.self)
        // The deleted picture is the engine's agreement chart; the LOESS chart R drew (an inline SVG too) stays.
        precondition(hiddenHTML.components(separatedBy:"<svg").count==2 && hiddenHTML.contains("svglite"),"only the agreement chart should be gone; the LOESS SVG stays")
        v.editReport(report,["action":"undoText"]);try await settled(report)
        precondition(try await report.web.evaluateJavaScript("document.querySelectorAll('#report-results svg').length") as? Int==2,"undo did not restore the deleted chart in the report pane")
        for format in ReportFormat.allCases {
            let data=try await v.reportExportData(report,format:format)
            try data.write(to:output.appendingPathComponent("edited-report."+format.rawValue))
            if format == .html { let html=String(decoding:data,as:UTF8.self);precondition(html.contains("Edited interpretation") && html.contains("<svg") && !html.contains("contenteditable=") && !html.contains("id=\"report-toolbar\"")) }
            if format == .pdf { precondition(PDFDocument(data:data)!.string!.contains("Edited interpretation")) }
        }
        let reopened=try await v.importReport(output.appendingPathComponent("edited-report.html"));try await settled(reopened)
        let reopenedText=try await reopened.web.evaluateJavaScript("document.body.innerText") as! String
        precondition(reopenedText.contains("Edited interpretation"))
        let restored=try await reopened.web.evaluateJavaScript("(()=>{const p=[...document.querySelectorAll('.report-body p')].find(el=>el.textContent==='Formatting sample'),leaf=[...p.querySelectorAll('*')].at(-1)||p,c=getComputedStyle(leaf);return {font:c.fontFamily,size:c.fontSize,color:c.color,line:getComputedStyle(p).lineHeight}})()") as! [String:Any]
        precondition((restored["font"] as! String).contains("Times New Roman") && restored["color"] as! String=="rgb(192, 0, 0)" && abs(Double((restored["size"] as! String).replacingOccurrences(of:"px",with:""))!-24.6667)<0.02)
        precondition(reopened.reportEntries != nil && !reopened.reportDirty)
        print("PASS: report typing, formatting, native undo/redo, append preservation, plot removal/restore, edited HTML/PDF/DOCX and editable HTML reopen");fflush(stdout)
    }

    // The report is one editable region: results are blocks in it, selection and commands cross them,
    // Clear formatting works as a word processor's, and help, R and chart sizing live in the host's menus.
    @MainActor static func singleRegion(_ v: Viewer, output: URL) async throws {
        let report=v.makeReport(),a="region-a",b="region-b"
        let alphaRecord=#"{"version":1,"operation":"TPaired","title":"Alpha","run":"2026-10-11T03:00:00+01:00","inputs":[],"parameters":{},"values":{}}"#
        report.reportEntries=[
            ReportEntry(id:a,title:"Alpha",operation:"TPaired",body:"<h1 id='sr-a-h'>Alpha</h1><p id='sr-a1'>Alpha one</p><p id='sr-a2' style='text-align:right;font-size:18pt'><b>Alpha</b> <span style='color:#ff0000'>two</span></p>",record:alphaRecord,recipe:true,helpPath:"Help/parametric_methods/paired_t.htm"),
            ReportEntry(id:b,title:"Beta",operation:"",body:"<h1 id='sr-b-h'>Beta heading</h1><p id='sr-b1' style='font-style:italic'>Beta <u>one</u></p><svg id='sr-svg' viewBox='0 0 100 40' width='100'><rect x='62' y='6' width='30' height='28' style='fill:#cfd8dc;stroke:#37474f'/><text x='30' y='22' style='font-family:&quot;Arial&quot;;font-size:10px;text-anchor:middle;fill:#102a43' transform='rotate(0)'><tspan dy='0.35em'>Chart</tspan></text></svg><p id='sr-b2'>Beta two</p>",record:nil)]
        report.reportEditing=true;v.renderReport(report);try await settled(report)
        func js(_ script:String) async throws -> Any {try await report.web.evaluateJavaScript(script) ?? NSNull()}
        func check(_ expression:String,_ reason:String) async throws {
            let ok=try await js(expression) as? Bool == true
            if !ok {print("Region failure:",reason,try await js("document.getElementById('report-results').innerHTML"));fflush(stdout)}
            precondition(ok,reason)
        }
        try await check("(()=>{const r=document.getElementById('report-results');return r.isContentEditable&&r.classList.contains('report-body')&&document.querySelectorAll('#report-results [contenteditable=\"true\"]').length===0&& [...r.querySelectorAll('.report-controls,.report-links,button,input,select,.report-annotation')].every(c=>c.classList.contains('report-chart-resize')&&c.parentElement.classList.contains('report-media'));})()","the region is the one editable element and holds no controls but a chart's corner marker")
        try await check("(()=>{const e=document.getElementById('result-region-a');return e.dataset.resultId==='region-a'&&e.dataset.help==='Help/parametric_methods/paired_t.htm'&&e.dataset.r==='recipe'&&e.getAttribute('aria-label')==='Alpha'&& !document.getElementById('result-region-b').dataset.r;})()","result blocks carry their id, help and R availability")
        // A selection from one result into the next, formatted in one step: both results change, one undo restores both.
        _ = try await js("(()=>{const r=document.createRange(),a=document.getElementById('sr-a2').lastChild.firstChild,b=document.getElementById('sr-b1').firstChild;document.getElementById('report-results').focus();r.setStart(a,1);r.setEnd(b,3);const s=getSelection();s.removeAllRanges();s.addRange(r);StatsDirectReportEditor.command('underline');})()")
        try await settled(report)
        precondition(report.reportUndo.last!.edits.count==2,"a command across two results is one transaction of two edits")
        // Creole headings are already underlined by their stylesheet; WebKit
        // need not insert a redundant inline underline inside the heading.
        try await check("(()=>{const underlined=root=>getComputedStyle(root).textDecorationLine.includes('underline')||!!root.querySelector('u,[style*=\"underline\"]');return underlined(document.getElementById('sr-a2'))&&underlined(document.getElementById('sr-b-h'))&&underlined(document.getElementById('sr-b1'));})()","the selection crossed the result boundary")
        _ = try await js("StatsDirectReportEditor.command('undo')");try await settled(report)
        try await check("!document.querySelector('#sr-a2 u,#sr-a2 [style*=\"underline\"],#sr-b-h u,#sr-b-h [style*=\"underline\"]')&&document.getElementById('sr-b1').querySelectorAll('u').length===1","undo restored both results")
        // Clear formatting with a caret clears the paragraph at the caret: inline elements, inline styles and the block's own styles.
        _ = try await js("(()=>{const r=document.createRange(),n=document.getElementById('sr-a2').lastChild.firstChild;document.getElementById('report-results').focus();r.setStart(n,1);r.collapse(true);const s=getSelection();s.removeAllRanges();s.addRange(r);StatsDirectReportEditor.command('removeFormat');})()")
        try await settled(report)
        try await check("(()=>{const p=document.getElementById('sr-a2');return p.textContent==='Alpha two'&& !p.querySelector('b,span,font')&& !p.getAttribute('style')&& !!document.getElementById('sr-a1')&&document.getElementById('sr-b1').getAttribute('style')==='font-style:italic';})()","caret Clear formatting cleared only its paragraph")
        _ = try await js("StatsDirectReportEditor.command('undo')");try await settled(report)
        try await check("document.getElementById('sr-a2').getAttribute('style')==='text-align:right;font-size:18pt'&& !!document.querySelector('#sr-a2 b')","undo restored the paragraph's formatting")
        // With a selection it clears every block the selection touches, across results, passing over the chart and keeping the heading.
        let svgBefore=try await js("document.getElementById('sr-svg').outerHTML") as! String
        _ = try await js("(()=>{const r=document.createRange(),a=document.getElementById('sr-a2').firstChild.firstChild,b=document.getElementById('sr-b2').firstChild;document.getElementById('report-results').focus();r.setStart(a,2);r.setEnd(b,4);const s=getSelection();s.removeAllRanges();s.addRange(r);StatsDirectReportEditor.command('removeFormat');})()")
        try await settled(report)
        // The partly selected paragraph loses its own styles and the formatting of the selected text; the unselected start keeps its bold.
        try await check("(()=>{const a=document.getElementById('sr-a2'),b1=document.getElementById('sr-b1');return !a.getAttribute('style')&&a.lastChild.nodeType===3&&a.lastChild.textContent==='pha two'&&a.textContent==='Alpha two'&&!b1.getAttribute('style')&&!b1.querySelector('u')&&document.getElementById('sr-b-h').tagName==='H1'&&document.getElementById('sr-svg').outerHTML===\(v.jsString(svgBefore));})()","selection Clear formatting cleared every touched block, kept the heading and passed over the chart")
        precondition(report.reportUndo.last!.edits.count==2)
        _ = try await js("StatsDirectReportEditor.command('undo')");try await settled(report)
        // What a right-click is on reaches the host: the result, its help and R, and whether a chart is there.
        _ = try await js("document.getElementById('sr-b1').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true}))");try await settled(report)
        let context=try await js("StatsDirectReportEditor.contextTarget()") as! [String:Any]
        precondition(context["resultId"] as? String==b && context["inReport"] as? Bool==true && context["picture"] as? Bool==false && (context["help"] is NSNull||context["help"]==nil) && report.reportContext["resultId"] as? String==b,"context target \(context) / host \(report.reportContext)")
        _ = try await js("document.getElementById('sr-svg').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true}))");try await settled(report)
        precondition(report.reportContext["picture"] as? Bool==true && report.reportContext["resultId"] as? String==b)
        _ = try await js("document.getElementById('sr-a1').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true}))");try await settled(report)
        precondition(report.reportContext["help"] as? String=="Help/parametric_methods/paired_t.htm" && report.reportContext["r"] as? String=="recipe")
        let menu=NSMenu();v.extendReportMenu(menu,for:report)
        let titles=menu.items.map(\.title)
        precondition(titles.starts(with:["Method Help","AI Assistance…","Continue in R","Select Result","Select All Results"]),"context menu items: \(titles)")
        // A chart under the pointer can be saved as a file, as on Windows: the menu offers SVG and PNG for a vector chart, and the
        // editor gives the chart's own markup (xmlns ensured) and a PNG drawn at twice its size on the page.
        _ = try await js("document.getElementById('sr-svg').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true}))");try await settled(report)
        let chartMenu=NSMenu();v.extendReportMenu(chartMenu,for:report)
        precondition(chartMenu.items.map(\.title).contains("Save Chart as SVG…") && chartMenu.items.map(\.title).contains("Save Chart as PNG…") && report.reportContext["chartKind"] as? String=="svg","chart save items: \(chartMenu.items.map(\.title))")
        func asyncJS(_ script:String) async throws -> Any { try await withCheckedThrowingContinuation { (c:CheckedContinuation<Any,Error>) in report.web.callAsyncJavaScript(script,arguments:[:],in:nil,in:.page) { c.resume(with:$0) } } }
        let markup=try await asyncJS("return await StatsDirectReportEditor.chartImage('svg')") as? String ?? ""
        precondition(markup.hasPrefix("<svg") && markup.contains("xmlns=\"http://www.w3.org/2000/svg\"") && markup.contains(">Chart<"),"chart markup: \(markup.prefix(160))")
        // Inspect the actual canvas before PNG encoding so a failed hosted run distinguishes
        // missing layout, incomplete image decoding and native colour conversion.
        let raster=try await asyncJS("""
        const draw=CanvasRenderingContext2D.prototype.drawImage,diagnostic={};
        CanvasRenderingContext2D.prototype.drawImage=function(image,...args){
          Object.assign(diagnostic,{complete:image.complete,naturalWidth:image.naturalWidth,naturalHeight:image.naturalHeight,canvasWidth:this.canvas.width,canvasHeight:this.canvas.height});
          const result=draw.call(this,image,...args),pixels=this.getImageData(0,0,this.canvas.width,this.canvas.height).data;
          let ink=0;for(let i=0;i<pixels.length;i+=4)if(pixels[i+3]>0&&Math.min(pixels[i],pixels[i+1],pixels[i+2])<242)ink++;
          diagnostic.canvasInk=ink;return result;
        };
        try {diagnostic.url=await StatsDirectReportEditor.chartImage('png',2);}
        finally {CanvasRenderingContext2D.prototype.drawImage=draw;}
        const rect=document.getElementById('sr-svg').getBoundingClientRect();
        return {...diagnostic,width:rect.width,height:rect.height};
        """) as! [String:Any]
        let pngURL=raster["url"] as? String ?? ""
        let displayed=raster["width"] as! Double,displayedHeight=raster["height"] as! Double
        let pngData=Data(base64Encoded:String(pngURL.dropFirst("data:image/png;base64,".count))) ?? Data()
        try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true)
        try pngData.write(to:output.appendingPathComponent("single-region-chart.png"))
        try markup.write(to:output.appendingPathComponent("single-region-chart.svg"),atomically:true,encoding:.utf8)
        var diagnostic=raster;diagnostic.removeValue(forKey:"url")
        diagnostic["webFrame"]=NSStringFromRect(report.web.frame);diagnostic["webHidden"]=report.web.isHiddenOrHasHiddenAncestor
        let details=String(data:try JSONSerialization.data(withJSONObject:diagnostic,options:[.sortedKeys]),encoding:.utf8)!
        let bitmap=NSBitmapImageRep(data:pngData)
        precondition(displayed>10 && displayedHeight>10 && pngURL.hasPrefix("data:image/png;base64,") && bitmap != nil && abs(Double(bitmap!.pixelsWide)-displayed*2)<3 && abs(Double(bitmap!.pixelsHigh)-displayedHeight*2)<3,"chart PNG geometry: \(details)")
        var pngInk=0,conversionFailures=0
        for y in 0..<bitmap!.pixelsHigh { for x in 0..<bitmap!.pixelsWide {
            if let color=bitmap!.colorAt(x:x,y:y)?.usingColorSpace(.deviceRGB) {
                if color.alphaComponent>0 && min(color.redComponent,color.greenComponent,color.blueComponent)<0.95 {pngInk+=1}
            } else {conversionFailures+=1}
        } }
        if pngInk<=50 || CommandLine.arguments.contains("--raster-diagnostics") {await rasterDiagnostics(report,markup:markup)}
        precondition(pngInk>50 && conversionFailures==0,"saved chart PNG is blank: \(pngInk) inked pixels, \(conversionFailures) colour conversion failures; \(details); SVG: \(markup)")
        // The saved markup is the chart as other programs read it: text styling as attributes, baseline shifts folded in, and it draws the same pixels.
        // Wait for SVG decoding before sampling its canvas pixels. Keep both the nonblank
        // and exact-pixel assertions, with the input markup in any failure diagnostic.
        let same=try await asyncJS("""
        return (()=>{const el=document.getElementById('sr-svg'),out=StatsDirectReportEditor.exportableSvg(el);
          if(out.querySelector('[style]')||!out.getAttribute('height'))return {styled:!!out.querySelector('[style]'),height:out.getAttribute('height')};
          const draw=async markup=>{const img=new Image();img.src='data:image/svg+xml;charset=utf-8,'+encodeURIComponent(markup);await img.decode();if(!img.naturalWidth||!img.naturalHeight)throw new Error('SVG has no decoded dimensions: '+markup);const c=document.createElement('canvas');c.width=200;c.height=80;const x=c.getContext('2d',{willReadFrequently:true});x.drawImage(img,0,0,200,80);return x.getImageData(0,0,200,80).data;};
          const copy=el.cloneNode(true);copy.setAttribute('xmlns','http://www.w3.org/2000/svg');
          const original=new XMLSerializer().serializeToString(copy),exported=new XMLSerializer().serializeToString(out);
          return Promise.all([draw(original),draw(exported)]).then(([a,b])=>{let inked=0,differ=0;for(let i=3;i<a.length;i+=4){if(a[i]||b[i])inked++;if(a[i]!==b[i]||a[i-1]!==b[i-1]||a[i-2]!==b[i-2]||a[i-3]!==b[i-3])differ++;}return inked>50&&differ===0?{inked,differ}:{inked,differ,original,exported};});})()
        """) as? [String:Any] ?? [:]
        precondition((same["inked"] as? Int ?? 0)>50 && (same["differ"] as? Int ?? 1)==0,"exportable SVG pixels: \(same)")
        // Distinct SVG bytes exercise cold decoding, rather than repeatedly reading a cached image.
        let cold=try await asyncJS("""
        const rect=document.querySelector('#sr-svg rect'),fill=rect.getAttribute('style'),counts=[];
        try {for(let i=0;i<12;i++){
          rect.style.fill=`rgb(${30+i},80,120)`;
          const image=new Image();image.src=await StatsDirectReportEditor.chartImage('png',2);await image.decode();
          const canvas=document.createElement('canvas');canvas.width=image.naturalWidth;canvas.height=image.naturalHeight;
          const context=canvas.getContext('2d',{willReadFrequently:true});context.drawImage(image,0,0);const pixels=context.getImageData(0,0,canvas.width,canvas.height).data;
          let ink=0;for(let p=0;p<pixels.length;p+=4)if(pixels[p+3]>0&&Math.min(pixels[p],pixels[p+1],pixels[p+2])<242)ink++;
          counts.push(ink);
        }} finally {rect.setAttribute('style',fill);}
        return counts;
        """) as! [Int]
        precondition(cold.count==12 && cold.allSatisfy{$0>50},"cold SVG-to-PNG exports are blank: \(cold)")
        _ = try await js("document.getElementById('sr-a1').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true}))");try await settled(report)
        let textMenu=NSMenu();v.extendReportMenu(textMenu,for:report)
        precondition(!textMenu.items.map(\.title).contains("Save Chart as PNG…"),"chart items offered without a chart")
        // Typing on past the last result stays in that result; a result is revealed below the toolbar.
        _ = try await js("(()=>{const p=document.getElementById('sr-b2'),r=document.createRange();document.getElementById('report-results').focus();r.selectNodeContents(p);r.collapse(false);const s=getSelection();s.removeAllRanges();s.addRange(r);document.execCommand('insertParagraph');document.execCommand('insertText',false,'Tail text');})()")
        try await settled(report)
        try await check("document.getElementById('result-region-b').textContent.includes('Tail text')&&[...document.getElementById('report-results').children].every(e=>e.matches('.report-entry[data-result-id]'))","text typed after the last result belongs to it")
        precondition((report.reportEntries!.last!.editedBody ?? "").contains("Tail text"))
        precondition(try await js("StatsDirectReportEditor.reveal('region-b')&&document.getElementById('report-results').style.getPropertyValue('--reveal-room')!==''") as? Bool==true)
        // A report that fits the window stays at the top when a result is revealed.
        _ = try await js("window.scrollTo(0,0)")
        try await check("(()=>{StatsDirectReportEditor.reveal('region-a');return window.scrollY===0&&document.getElementById('report-results').style.getPropertyValue('--reveal-room')==='0px';})()","revealing the first result of a short report scrolled the window")
        // A result after a tall one lands with its top just below the toolbar, and stays there when more of it arrives.
        _ = try await js("(()=>{const a=document.getElementById('result-region-a');const tall=document.createElement('p');tall.id='sr-tall';tall.style.height='2000px';tall.textContent='Tall';a.append(tall);})()")
        try await check("(()=>{const e=StatsDirectReportEditor,b=document.getElementById('result-region-b'),bar=document.getElementById('report-toolbar'),gap=bar.getBoundingClientRect().height+8;e.reveal('region-b');const top=b.getBoundingClientRect().top;if(!(window.scrollY>0&&top>=gap-1&&top<=gap+40))return false;e.extend('region-b','<p id=\"sr-b-more\">More output</p>');e.reveal('region-b');const again=b.getBoundingClientRect().top;return window.scrollY>0&&again>=gap-1&&again<=gap+40&&!!document.getElementById('sr-b-more');})()","a result after a tall one, or given more output, is not at the toolbar")
        _ = try await js("document.getElementById('sr-tall').remove();document.getElementById('sr-b-more').remove();window.scrollTo(0,0)")
        // Ctrl+Y / ⌘Y redoes, as Word does on either platform.
        let undoCount=report.reportUndo.count
        _ = try await js("(()=>{const p=document.getElementById('sr-a1'),r=document.createRange();document.getElementById('report-results').focus();r.selectNodeContents(p);r.collapse(false);const s=getSelection();s.removeAllRanges();s.addRange(r);document.execCommand('insertText',false,' redo me');})()")
        try await settled(report)
        precondition(report.reportUndo.count==undoCount+1 && (report.reportEntries!.first!.editedBody ?? "").contains("redo me"))
        _ = try await js("StatsDirectReportEditor.command('undo')");try await settled(report)
        precondition(!(report.reportEntries!.first!.editedBody ?? "").contains("redo me") && report.reportRedo.count==1)
        _ = try await js("document.getElementById('report-results').dispatchEvent(new KeyboardEvent('keydown',{key:'y',metaKey:true,bubbles:true,cancelable:true}))");try await settled(report)
        precondition((report.reportEntries!.first!.editedBody ?? "").contains("redo me") && report.reportRedo.isEmpty,"⌘Y did not redo")
        // A host that loads another report into the same page (the Windows window) replaces every block: the results the editor knew before are forgotten, so the first edit of the new report is not reported as their removal.
        let c="region-c"
        report.reportEntries=[ReportEntry(id:c,title:"Gamma",operation:"",body:"<h1 id='sr-c-h'>Gamma</h1><p id='sr-c1'>Gamma one</p>",record:nil)];report.reportUndo=[];report.reportRedo=[]
        _ = try await js("(()=>{const root=document.getElementById('report-results');root.replaceChildren();StatsDirectReportEditor.replaceEntries([{id:'region-c',html:\"<article class='report-entry' id='result-region-c' data-result-id='region-c' aria-label='Gamma'><h1 id='sr-c-h'>Gamma</h1><p id='sr-c1'>Gamma one</p></article>\"}],['region-c']);const p=document.getElementById('sr-c1'),r=document.createRange();root.focus();r.selectNodeContents(p);r.collapse(false);const s=getSelection();s.removeAllRanges();s.addRange(r);document.execCommand('insertText',false,' edited');})()")
        try await settled(report)
        precondition(report.reportUndo.count==1 && (report.reportEntries!.first!.editedBody ?? "").contains("Gamma one edited"),"the first edit after a load was lost: \(report.reportUndo.count) changes")
        report.reportEntries=[ReportEntry(id:a,title:"Alpha",operation:"TPaired",body:"<h1 id='sr-a-h'>Alpha</h1><p id='sr-a1'>Alpha one</p>",record:nil,helpPath:"Help/parametric_methods/paired_t.htm")];report.reportUndo=[];report.reportRedo=[];v.renderReport(report);try await settled(report)
        let exported=String(decoding:try await v.reportExportData(report,format:.html),as:UTF8.self)
        let helpFooters = try await report.web.callAsyncJavaScript("return new DOMParser().parseFromString(html,'text/html').querySelectorAll('article.report-entry .report-links').length;",
            arguments:["html":exported],in:nil,contentWorld:.defaultClient) as? Int
        precondition(helpFooters == 0 && !exported.contains("data-help") && !exported.contains("contenteditable") && !exported.contains("<button"),"the saved report omits generated method footers and editing attributes")
        let savedHelp = output.appendingPathComponent("single-region-help-metadata.html")
        try Data(exported.utf8).write(to:savedHelp)
        let reopenedHelp = try await v.importReport(savedHelp); try await settled(reopenedHelp)
        precondition(reopenedHelp.reportEntries?.first?.helpPath == "Help/parametric_methods/paired_t.htm",
                     "saved method-help metadata remains available after reopening without a generated footer")
        v.remove(reopenedHelp)
        v.remove(report)
        print("PASS: one editable region: no controls in the report, commands and Clear formatting across results, context target with help/R/chart, text after the last result, reveal, and saved method-help metadata without generated footers");fflush(stdout)
        try await rasterReadbackRegression(v,output:output)
    }

    @MainActor static func chartResizing(_ v: Viewer, report: Document, output: URL) async throws {
        v.tabs.selectTabViewItem(report.item)
        try await report.web.evaluateJavaScript("StatsDirectReportEditor.setEditing(true)")
        let original=try await report.web.evaluateJavaScript("document.querySelector('.report-body svg').innerHTML") as! String
        let originalViewBox=try await report.web.evaluateJavaScript("document.querySelector('.report-body svg').getAttribute('viewBox')") as! String
        let undoCount=report.reportUndo.count
        // The chart is selected by a click; the toolbar's width field and Fit then size it. Nothing sits in the report itself.
        try await report.web.evaluateJavaScript("(()=>{const s=document.querySelector('.report-body svg');s.dispatchEvent(new MouseEvent('click',{bubbles:true}));})()")
        // Nothing sits in the report but the chart's corner marker, shown while editing.
        let none=try await report.web.evaluateJavaScript("!document.querySelector('.report-body .report-chart-sizing')&&[...document.querySelectorAll('.report-body .report-controls')].every(c=>c.classList.contains('report-chart-resize'))&&getComputedStyle(document.querySelector('.report-body .report-media>.report-chart-resize')).display!=='none'") as! Bool
        precondition(none,"only the chart's corner marker may be in the report, and it must show while editing")
        // the toolbar follows the selection after the editor's selectionchange turn: wait for it rather than read it in the click's own turn
        var enabled=false
        for _ in 0..<50 where !enabled { try await Task.sleep(nanoseconds: 100_000_000); enabled=try await report.web.evaluateJavaScript("(()=>{const i=document.querySelector('[data-format=pictureWidth]');return !i.disabled&&Number(i.value)>0;})()") as! Bool }
        precondition(enabled,"the toolbar width field follows the selected chart")
        try await report.web.evaluateJavaScript("(()=>{const input=document.querySelector('[data-format=pictureWidth]');input.focus();input.value='324';input.dispatchEvent(new Event('change',{bubbles:true}));})()")
        try await settled(report)
        precondition(report.reportUndo.count==undoCount+1)
        let width=try await report.web.evaluateJavaScript("document.querySelector('.report-body svg').getBoundingClientRect().width") as! Double
        precondition(abs(width-324)<1)
        let fieldHandled=try await report.web.evaluateJavaScript("StatsDirectReportEditor.menuCommand('undo')") as! Bool
        precondition(!fieldHandled,"Width-field Undo must stay in the text input")
        try await report.web.evaluateJavaScript("document.querySelector('.report-body .report-media').focus()")
        let handled=try await report.web.evaluateJavaScript("StatsDirectReportEditor.menuCommand('undo')") as! Bool
        precondition(handled);try await settled(report)
        precondition(report.reportUndo.count==undoCount)
        try await report.web.evaluateJavaScript("StatsDirectReportEditor.command('redo')");try await settled(report)
        let redone=try await report.web.evaluateJavaScript("document.querySelector('.report-body svg').style.width") as! String
        precondition(redone=="324px")
        // New Mac charts are left aligned: the free edge follows the pointer; Escape cancels a drag.
        let dragged=try await report.web.evaluateJavaScript("""
        (()=>{const h=document.querySelector('.report-body .report-media>.report-chart-resize'),s=h.parentElement.querySelector('svg'),before=s.getBoundingClientRect().width,r=h.getBoundingClientRect(),x=r.left+r.width/2,y=r.top+r.height/2;
          const ev=(type,target,dx)=>target.dispatchEvent(new PointerEvent(type,{bubbles:true,cancelable:true,pointerId:7,button:0,clientX:x+dx,clientY:y}));
          ev('pointerdown',h,0);ev('pointermove',document,30);ev('pointerup',document,30);const after=s.getBoundingClientRect().width;
          ev('pointerdown',h,0);ev('pointermove',document,40);document.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true,cancelable:true}));const cancelled=s.getBoundingClientRect().width;
          return {before,after,cancelled,left:parseFloat(h.style.left)>0};})()
        """) as! [String:Any]
        try await settled(report)
        precondition(abs((dragged["after"] as! Double)-(dragged["before"] as! Double)-30)<2 && abs((dragged["cancelled"] as! Double)-(dragged["after"] as! Double))<1 && dragged["left"] as? Bool==true,"corner marker drag: \(dragged)")
        precondition(report.reportUndo.count==undoCount+2,"a drag is one undo step and a cancelled drag none")
        // With the focus on the marker, arrow keys adjust the size, Shift in larger steps; the toolbar field follows.
        let keyed=try await report.web.evaluateJavaScript("(()=>{const h=document.querySelector('.report-body .report-media>.report-chart-resize'),s=h.parentElement.querySelector('svg'),before=s.getBoundingClientRect().width;h.focus();h.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowRight',bubbles:true,cancelable:true}));h.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowLeft',shiftKey:true,bubbles:true,cancelable:true}));return {before,after:s.getBoundingClientRect().width,field:Number(document.querySelector('[data-format=pictureWidth]').value)};})()") as! [String:Any]
        try await settled(report)
        precondition(abs((keyed["after"] as! Double)-(keyed["before"] as! Double)+20)<1 && abs((keyed["field"] as! Double)-(keyed["after"] as! Double))<1,"corner marker keys: \(keyed)")
        precondition(report.reportUndo.count==undoCount+4)
        // A click on the marker (no drag) selects its picture, so Delete removes the picture as a click on the picture would.
        try await report.web.evaluateJavaScript("(()=>{const h=document.querySelector('.report-body .report-media>.report-chart-resize'),r=h.getBoundingClientRect(),x=r.left+r.width/2,y=r.top+r.height/2,ev=type=>h.dispatchEvent(new PointerEvent(type,{bubbles:true,cancelable:true,pointerId:8,button:0,clientX:x,clientY:y}));window.__markedChart=h.parentElement.querySelector('svg');ev('pointerdown');ev('pointerup');})()")
        try await settled(report)
        let clicked=try await report.web.evaluateJavaScript("(()=>{const selected=!!document.querySelector('.report-media-selected'),region=document.activeElement===document.getElementById('report-results');document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key:'Delete',bubbles:true,cancelable:true}));const gone=!window.__markedChart.isConnected;delete window.__markedChart;return {selected,region,gone};})()") as! [String:Any]
        try await settled(report)
        precondition(clicked["selected"] as? Bool==true && clicked["region"] as? Bool==true && clicked["gone"] as? Bool==true,"marker click then Delete: \(clicked)")
        precondition(report.reportUndo.count==undoCount+5)
        try await report.web.evaluateJavaScript("StatsDirectReportEditor.command('undo')");try await settled(report)
        precondition(try await report.web.evaluateJavaScript("document.querySelectorAll('.report-body .report-media svg').length") as? Int==2 && report.reportUndo.count==undoCount+4)
        // The context menu's commands act on the selected chart too.
        try await report.web.evaluateJavaScript("(()=>{document.querySelector('.report-body svg').dispatchEvent(new MouseEvent('click',{bubbles:true}));StatsDirectReportEditor.command('pictureWidth','320');})()")
        try await settled(report)
        try await report.web.evaluateJavaScript("StatsDirectReportEditor.command('pictureFit')")
        try await settled(report)
        let fit=try await report.web.evaluateJavaScript("document.querySelector('.report-body svg').style.width") as! String
        precondition(fit=="100%")
        try await report.web.evaluateJavaScript("StatsDirectReportEditor.command('undo')");try await settled(report)
        let retained=try await report.web.evaluateJavaScript("document.querySelector('.report-body svg').innerHTML") as! String
        precondition(retained==original,"Resizing changed chart contents")
        let narrow=try await report.web.evaluateJavaScript("(()=>{const s=document.querySelector('.report-body svg'),p=s.closest('.report-media'),before=s.getBoundingClientRect();p.style.width='240px';const b=s.getBoundingClientRect();p.style.removeProperty('width');return b.width<=240&&Math.abs(b.width/b.height-before.width/before.height)<0.01&&s.style.width==='320px';})()") as! Bool
        precondition(narrow)
        let png=try await report.web.evaluateJavaScript("(()=>{const c=document.createElement('canvas');c.width=100;c.height=50;const x=c.getContext('2d',{willReadFrequently:true});x.fillStyle='#197c70';x.fillRect(0,0,100,50);return c.toDataURL('image/png');})()") as! String
        v.appendReport(ReportEntry(id:UUID().uuidString,title:"Raster picture resize",operation:"",body:"<p>Raster picture resize</p><img alt='Raster resize check' src='\(png)'>",record:nil));try await settled(report)
        try await report.web.evaluateJavaScript("(()=>{const img=document.querySelector('.report-body img[alt=\"Raster resize check\"]');img.dispatchEvent(new MouseEvent('click',{bubbles:true}));const input=document.querySelector('[data-format=pictureWidth]');input.value='200';input.dispatchEvent(new Event('change'));})()")
        try await settled(report)
        let raster=try await report.web.evaluateJavaScript("(()=>{const b=document.querySelector('.report-body img[alt=\"Raster resize check\"]').getBoundingClientRect();return b.width===200&&b.height===100;})()") as! Bool
        precondition(raster)
        for format in ReportFormat.allCases {
            let data=try await v.reportExportData(report,format:format)
            try data.write(to:output.appendingPathComponent("resized-report."+format.rawValue))
        }
        try await report.web.evaluateJavaScript("document.querySelector('.report-body').focus();window.getSelection().selectAllChildren(document.querySelector('.report-body'))")
        guard let copied=try await v.reportScript(report,method:"clipboard") else { throw LegacyReportError("The resized report selection was empty during clipboard verification.") }
        let clipboard=try JSONSerialization.jsonObject(with:Data(copied.utf8)) as! [String:String]
        precondition(clipboard["html"]!.contains("width: 320px")&&clipboard["html"]!.contains("width: 200px"))
        let reopened=try await v.importReport(output.appendingPathComponent("resized-report.html"));try await settled(reopened)
        let restored=try await reopened.web.evaluateJavaScript("(()=>{const s=document.querySelector('.report-body svg'),i=document.querySelector('.report-body img[alt=\"Raster resize check\"]');return s.style.width==='320px'&&Math.abs(s.getBoundingClientRect().width-320)<1&&i.style.width==='200px'&&i.getBoundingClientRect().height===100;})()") as! Bool
        precondition(restored)
        let bounds=try await reopened.web.evaluateJavaScript("document.querySelector('.report-body svg').getAttribute('viewBox')") as! String
        precondition(bounds==originalViewBox,"HTML reopening changed the generated chart's bounds or text alignment")
        try (await v.reportExportData(reopened,format:.docx)).write(to:output.appendingPathComponent("resized-reopened-report.docx"))
        print("PASS: chart and picture sizing from the toolbar and the context menu's commands, single-step native undo/redo, responsive proportions, clipboard and HTML/PDF/DOCX persistence; no controls in the report");fflush(stdout)
    }

    @MainActor static func archived(_ v: Viewer, url: URL, output: URL) async throws {
        try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true)
        let original=try Data(contentsOf:url)
        let parsed=url.pathExtension.lowercased()=="rtf" ? try LegacyReport.read(original):nil
        let doc=try await v.importReport(url);try await settled(doc)
        let counts=try await doc.web.evaluateJavaScript("({svg:[...document.querySelectorAll('.report-body svg')].filter(s=>!s.parentElement.closest('svg')).length,images:document.querySelectorAll('.report-body img').length,tables:document.querySelectorAll('.report-body table').length,unreadable:document.querySelectorAll('.report-import-warning').length,text:document.querySelector('.report-body').innerText.length})") as! [String:Any]
        print("Archived report:",original.count,"bytes; source picture formats:",parsed?.pictures.map(\.format) ?? [],"; imported counts:",counts);fflush(stdout)
        precondition((counts["unreadable"] as! Int)==0,"Archived report contains a failed conversion")
        if let parsed {precondition((counts["svg"] as! Int)+(counts["images"] as! Int)==parsed.pictures.count,"Archived picture count differs")}
        let fonts=try await doc.web.evaluateJavaScript("[...new Set([...document.querySelectorAll('.report-body svg text')].map(t=>getComputedStyle(t).fontFamily))]")
        print("Archived chart fonts:", fonts as Any)
        let labelsInside=try await doc.web.evaluateJavaScript("[...document.querySelectorAll('.report-body svg')].every(s=>{const v=s.viewBox.baseVal,m=s.getCTM().inverse();return [...s.querySelectorAll('text')].every(t=>{const b=t.getBBox(),a=m.multiply(t.getCTM());return [[b.x,b.y],[b.x+b.width,b.y],[b.x,b.y+b.height],[b.x+b.width,b.y+b.height]].every(([x,y])=>{const p=new DOMPoint(x,y).matrixTransform(a);return p.x>=v.x-0.01&&p.y>=v.y-0.01&&p.x<=v.x+v.width+0.01&&p.y<=v.y+v.height+0.01})})})") as! Bool
        precondition(labelsInside,"A substituted chart font clips a label at the SVG boundary")
        for format in ReportFormat.allCases {
            let data=try await v.reportExportData(doc,format:format)
            try data.write(to:output.appendingPathComponent("archived-report."+format.rawValue))
            if format == .pdf {precondition(PDFDocument(data:data)?.pageCount ?? 0 > 0)}
            print("PASS: archived report",format.rawValue,"export",data.count,"bytes");fflush(stdout)
        }
        let unchanged=try Data(contentsOf:url);precondition(unchanged==original)
        print("PASS: archived RTF imports with all pictures, exports in every supported format, and remains byte-identical");fflush(stdout)
    }

    @MainActor static func legacy(_ v: Viewer, output: URL) async throws {
        let fixtures=URL(fileURLWithPath:FileManager.default.currentDirectoryPath).appendingPathComponent("Tests/Fixtures/Reports")
        let layoutSource=try LegacyReport.read(Data(contentsOf:fixtures.appendingPathComponent("layout.rtf")))
        precondition(layoutSource.tableRows==[[1200,6000],[1200,2400,4200,6000],[1200,2400,4200,6000]])
        var layout=try await v.importReport(fixtures.appendingPathComponent("layout.rtf"));try await settled(layout)
        for cycle in 0..<3 {
            let state=try await layout.web.evaluateJavaScript("(()=>{const r=document.querySelector('.legacy-report'),t=r.querySelector('table'),p=[...r.querySelectorAll('p')].find(p=>p.textContent.includes('Body at'));return {body:getComputedStyle(p).fontSize,cell:getComputedStyle(t.rows[1].cells[1].querySelector('p')).fontSize,span:t.rows[0].cells[1].colSpan,header:t.rows[0].cells[1].tagName,align:getComputedStyle(t.rows[1].cells[1].querySelector('p')).textAlign,columns:[...t.rows[1].cells].every((c,i)=>Math.abs(c.getBoundingClientRect().x-t.rows[2].cells[i].getBoundingClientRect().x)<1)}})()") as! [String:Any]
            precondition(state["body"] as! String=="16px" && state["cell"] as! String=="14px" && state["span"] as! Int==3 && state["header"] as! String=="TH" && state["align"] as! String=="right" && state["columns"] as! Bool)
            for format in cycle==0 ? ReportFormat.allCases:[.html] {
                let data=try await v.reportExportData(layout,format:format)
                try data.write(to:output.appendingPathComponent("legacy-layout."+format.rawValue))
            }
            if cycle<2 {layout=try await v.importReport(output.appendingPathComponent("legacy-layout.html"));try await settled(layout)}
        }
        try await layout.web.evaluateJavaScript("StatsDirectReportEditor.setEditing(true);const p=[...document.querySelectorAll('.legacy-report p')].find(p=>p.textContent.includes('Body at'));window.getSelection().selectAllChildren(p);StatsDirectReportEditor.command('fontSize','20');")
        try await settled(layout)
        let custom=output.appendingPathComponent("legacy-custom.html")
        try await v.reportExportData(layout,format:.html).write(to:custom)
        let customReport=try await v.importReport(custom);try await settled(customReport)
        let customSize=try await customReport.web.evaluateJavaScript("(()=>{const p=[...document.querySelectorAll('.legacy-report p')].find(p=>p.textContent.includes('Body at'));return getComputedStyle([...p.querySelectorAll('*')].at(-1)||p).fontSize})()") as! String
        precondition(abs(Double(customSize.replacingOccurrences(of:"px",with:""))!-26.6667)<0.02,"Reopening must retain user formatting on imported RTF")
        print("PASS: RTF point sizing, spanning headers, numerical alignment and stable layout through two HTML reopenings");fflush(stdout)
        let original=try Data(contentsOf:fixtures.appendingPathComponent("legacy-charts.rtf"))
        let parsed=try LegacyReport.read(original)
        precondition(parsed.pictures.count==2 && parsed.pictures.map(\.format)==["emf","wmf"])
        precondition(parsed.html.contains("<table") && parsed.html.contains("12.5") && parsed.html.contains("α") && parsed.html.contains("χ"))
        precondition(!parsed.html.contains("!!help!") && !parsed.html.contains("Hidden inline") && parsed.html.contains("Visible again"))
        let binary=try LegacyReport.read(Data(contentsOf:fixtures.appendingPathComponent("binary-picture.rtf")))
        precondition(binary.pictures.count==1 && binary.pictures[0].data==parsed.pictures[0].data)
        for invalid in ["not rtf", "{\\rtf1 unclosed", "{\\rtf1 {\\pict\\emfblip\\bin99 short}}", "{\\rtf1 text}junk"] {
            do { _=try LegacyReport.read(Data(invalid.utf8));precondition(false,"Malformed RTF accepted") } catch {}
        }
        let doc=try await v.importReport(fixtures.appendingPathComponent("legacy-charts.rtf"));try await settled(doc)
        let state=try await doc.web.evaluateJavaScript("({text:document.body.innerText,charts:document.querySelectorAll('.report-body svg').length,table:document.querySelectorAll('.report-body table').length})") as! [String:Any]
        precondition(state["charts"] as! Int==2 && state["table"] as! Int==1)
        precondition((state["text"] as! String).contains("WMF chart") && (state["text"] as! String).contains("EMF chart") && !(state["text"] as! String).contains("could not be converted"))
        let chartFont=try await doc.web.evaluateJavaScript("getComputedStyle(document.querySelector('.report-body svg text')).fontFamily") as! String
        precondition(chartFont.contains("Calibri") && chartFont.contains("Arial") && chartFont.contains("sans-serif"), "Calibri chart lost its portable font fallback")
        for format in ReportFormat.allCases {
            let data=try await v.reportExportData(doc,format:format)
            try data.write(to:output.appendingPathComponent("legacy-converted."+format.rawValue))
            if format == .pdf {let pdf=PDFDocument(data:data)!;precondition(pdf.string!.contains("12.5") && pdf.string!.contains("EMF chart") && pdf.string!.contains("WMF chart"))}
            if format == .html {precondition(String(decoding:data,as:UTF8.self).contains("Calibri, Carlito, Arial, Helvetica, sans-serif"))}
        }
        let reopened=try await v.importReport(output.appendingPathComponent("legacy-converted.html"));try await settled(reopened)
        let reopenedFont=try await reopened.web.evaluateJavaScript("getComputedStyle(document.querySelector('.report-body svg text')).fontFamily") as! String
        precondition(reopenedFont==chartFont,"Saved HTML lost the chart font fallback")
        let oldHTML=try await ReportImporter.convert(html:"<svg><text font-family='CALIBRI'>Previously imported chart</text></svg>",resources:v.root)["html"] as! String
        precondition(oldHTML.contains("Calibri, Carlito, Arial, Helvetica, sans-serif"))
        let edgeHTML=try await ReportImporter.convert(html:"<svg width='200' height='60' viewBox='0 0 200 60'><text x='195' y='25' font-family='CALIBRI' font-size='20'>Edge label</text></svg>",resources:v.root)["html"] as! String
        let viewPattern=try NSRegularExpression(pattern:"viewBox=\"([^\"]+)\"")
        let viewMatch=viewPattern.firstMatch(in:edgeHTML,range:NSRange(edgeHTML.startIndex...,in:edgeHTML))!
        let viewValues=edgeHTML[Range(viewMatch.range(at:1),in:edgeHTML)!].split(separator:" ").compactMap{Double($0)}
        precondition(viewValues.count==4 && viewValues[0]+viewValues[2]>250 && edgeHTML.contains("x=\"195\""),"Viewport must fit the full label without moving the recorded text")
        let unchanged=try Data(contentsOf:fixtures.appendingPathComponent("legacy-charts.rtf"))
        precondition(unchanged==original)
        let standard=try await v.importReport(fixtures.appendingPathComponent("standard-wmf.rtf"));try await settled(standard)
        let standardCharts=try await standard.web.evaluateJavaScript("document.querySelectorAll('.report-body svg').length") as! Int
        precondition(standardCharts==1)
        let raster=try await v.importReport(fixtures.appendingPathComponent("raster-picture.rtf"));try await settled(raster)
        let rasterLoaded=try await raster.web.evaluateJavaScript("[...document.querySelectorAll('.report-body img')].some(img=>img.complete&&img.naturalWidth===2)") as! Bool
        precondition(rasterLoaded)
        let damaged=try await v.importReport(fixtures.appendingPathComponent("damaged-picture.rtf"));try await settled(damaged)
        let damagedText=try await damaged.web.evaluateJavaScript("document.body.innerText") as! String
        precondition(damagedText.contains("Keep this text") && damagedText.contains("could not be converted") && damagedText.contains("Still readable"))
        let attack="<html><head><style>@import url(https://example.invalid/style);p{font-weight:bold;background-image:url(https://example.invalid/image)}</style></head><body><script>window.attack=true</script><p onclick='alert(1)'>Safe text</p><img src='https://example.invalid/image'><svg><foreignObject><iframe src='https://example.invalid'></iframe></foreignObject><text>Safe chart</text></svg><a href='javascript:alert(1)'>Unsafe link</a><a href='file:///etc/passwd'>Local link</a></body></html>"
        let cleaned=try await ReportImporter.convert(html:attack,resources:v.root)["html"] as! String
        precondition(cleaned.contains("Safe text") && cleaned.contains("Safe chart") && !cleaned.contains("onclick") && !cleaned.contains("<script") && !cleaned.contains("foreignObject") && !cleaned.contains("file://") && !cleaned.contains("example.invalid") && !cleaned.contains("javascript:"))
        v.tabs.selectTabViewItem(doc.item)
        print("PASS: RTF tables/Unicode/hidden fields, EMF and WMF SVG charts, binary pictures, malformed input, visible conversion failures, original preservation, export and offline HTML sanitization");fflush(stdout)
    }
}

// The record of a run from the worksheet and Continue in R, through the real form, the grid and the engine (the Windows FrameReader's
// path on the Mac): a TPaired run on two columns of the example workbook leaves pointers to the file with the columns' hashes and opens
// an R pane headed by the method's friendly name; a run over the embedding threshold on a worksheet typed in is read back from the open
// grid, notes one edited cell and forgets it after undo, follows the workbook through Save As, is read from the saved file through the
// engine once the grid is closed, and says when the file is not where the record says; the menus follow the recipe flag; a report saved
// by Windows reopens with its records, dropping one that does not validate; a reopened follow-on takes its R label from its record, as
// the Windows report does.
extension ReportExportTests {
    @MainActor static func runRecords(_ v: Viewer, output: URL) async throws {
        try FileManager.default.createDirectory(at:output,withIntermediateDirectories:true)   // run alone (--records-only) in a fresh tree, nothing else has made it
        func check(_ ok:Bool,_ message:String) throws { if !ok { throw NSError(domain:"ReportExportTests",code:1,userInfo:[NSLocalizedDescriptionKey:message]) } }
        func wait(_ what:String, timeout:TimeInterval=30, _ condition:() async throws -> Bool) async throws {
            let deadline=Date().addingTimeInterval(timeout)
            while Date()<deadline { if try await condition() { return }; try await Task.sleep(nanoseconds:50_000_000) }
            throw NSError(domain:"ReportExportTests",code:1,userInfo:[NSLocalizedDescriptionKey:"timed out waiting for \(what) · status: \(v.status.stringValue)"])
        }
        func js(_ doc:Document,_ script:String) async throws -> [String:Any] { try await v.learningJavaScript(doc,script) }
        func asyncJS(_ doc:Document,_ script:String) async throws -> Any {
            try await withCheckedThrowingContinuation { (c:CheckedContinuation<Any,Error>) in doc.web.callAsyncJavaScript(script,arguments:[:],in:nil,in:.page) { c.resume(with:$0) } }
        }
        func record(_ entry:ReportEntry) throws -> [String:Any] {
            guard let text=entry.record, let object=try JSONSerialization.jsonObject(with:Data(text.utf8)) as? [String:Any] else { throw NSError(domain:"ReportExportTests",code:1,userInfo:[NSLocalizedDescriptionKey:"\(entry.title) carries no readable record"]) }
            return object
        }
        func definedHash(_ texts:[String]) -> String { SHA256.hash(data:Data(texts.joined(separator:"\n").utf8)).map{String(format:"%02x",$0)}.joined().prefix(16).description }
        // A form run on the grid's current worksheet: use the preselected separate ranges, or choose columns and rows
        // through the form's own controls. Every other prompt uses its default (No to a yes/no question).
        func runForm(_ grid:Document, operation:String, columns:[Int]=[], rows:(Int,Int)?=nil) async throws -> Document {
            let d=v.newDocument(kind:"operation",title:operation+" record fixture",url:v.root.appendingPathComponent("Grid/operation.html"))
            d.operationSourceID=grid.id
            try await wait("the \(operation) form") { d.operationReady && d.operationSourceSnapshot != nil }
            _=try await js(d,"(()=>{const update=statsDirectOperation.update;statsDirectOperation.update=s=>{window.recordState=s;update(s);};return {ok:true};})()")
            d.operationName=operation; v.startOperation(d)
            var answered=Set<Int>(); let deadline=Date().addingTimeInterval(90)
            while d.completedJobID==nil && Date()<deadline {
                let state=(try? await js(d,"({state:window.recordState?.state??'',kind:window.recordState?.prompt?.kind??'',token:window.recordState?.token??-1,error:window.recordState?.prompt?.error??'',failure:window.recordState?.error??''})")) ?? [:]
                try check((state["failure"] as? String ?? "").isEmpty && state["state"] as? String != "failed","\(operation) failed: \(state["failure"] ?? "")")
                if state["state"] as? String=="input", let token=state["token"] as? Int, token>=0, !answered.contains(token) {
                    try check((state["error"] as? String ?? "").isEmpty,"\(operation) rejected an answer: \(state["error"] ?? "")")
                    // The update callback sees engine prompts before React renders
                    // them. Some prompts (paired agreement) are answered entirely
                    // by the form and never have a visible control to click.
                    let ready=try await js(d,"({ok:!!document.querySelector('main[data-operation-token=\"\(token)\"][data-operation-state=\"input\"] form')})")
                    guard ready["ok"] as? Bool == true else { try await Task.sleep(nanoseconds:50_000_000);continue }
                    let kind=state["kind"] as? String ?? ""
                    if kind=="grid", let rows {
                        try await wait("the column chooser") { (try? await js(d,"({ok:document.querySelectorAll('.column-chooser input').length>0})"))?["ok"] as? Bool == true }
                        _=try await js(d,"(()=>{const inputs=document.querySelectorAll('.column-chooser input');for(const i of \(columns)){if(!inputs[i].checked)inputs[i].click();}return {ok:true};})()")
                        _=try await js(d,"(()=>{const inputs=document.querySelectorAll('.row-range input'),set=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;[\(rows.0),\(rows.1)].forEach((value,i)=>{set.call(inputs[i],String(value));inputs[i].dispatchEvent(new Event('input',{bubbles:true}));});return {ok:true};})()")
                        try await wait("the row range") { (try? await js(d,"({ok:document.querySelectorAll('.row-range input')[0].value==='\(rows.0)'&&document.querySelectorAll('.row-range input')[1].value==='\(rows.1)'})"))?["ok"] as? Bool == true }
                    } else if kind=="grid" {
                        try await wait("the selected ranges") {
                            (try? await js(d,"(()=>{const summaries=[...document.querySelectorAll('.slice-summary')];return {ok:summaries.length===2&&summaries.every(s=>s.textContent.includes('2600 rows of data'))};})()"))?["ok"] as? Bool == true
                        }
                    } else if kind=="boolean" { _=try await js(d,"({ok:(document.querySelectorAll('.yesno input')[1].click(),true)})") }
                    _=try await js(d,"({ok:(document.querySelector('form').requestSubmit(),true)})")
                    answered.insert(token)
                }
                try await Task.sleep(nanoseconds:50_000_000)
            }
            try check(d.completedJobID != nil,"\(operation) did not complete through the form · status: \(v.status.stringValue)")
            if let pending=d.pendingResult { v.keepResult(d,id:pending.id) }
            return d
        }
        // Continue in R on a result: the text of the R pane it opens and the status line, the pane closed afterwards.
        func continueInR(_ report:Document, id:String) async throws -> (text:String, status:String) {
            let before=v.documents.filter{$0.kind=="r"}.count
            v.continueResultInR(report,id:id)
            try await wait("the R script", timeout:60) { v.documents.filter{$0.kind=="r"}.count>before && (v.status.stringValue.hasPrefix("R script") || v.status.stringValue.hasPrefix("The R script")) }
            let pane=v.documents.last{$0.kind=="r"}!
            try check(pane.rConsolePane != nil,"Continue in R uses the production interactive console")
            let text=pane.rConsolePane?.sourceText ?? "", status=v.status.stringValue
            v.remove(pane)
            return (text,status)
        }
        func headLines(_ text:String) -> [String] { Array(text.components(separatedBy:"\n").prefix{$0.hasPrefix("#")}) }
        let report=v.makeReport()

        // 1. A run from the example workbook: pointers to the file, the sheet, the columns and rows, each column hashed as defined.
        let example=v.root.appendingPathComponent("Examples/test.xlsx")
        v.openExcelURL(example)
        try await wait("the example workbook", timeout:60) { v.documents.contains{$0.kind=="grid" && $0.workbookName=="test.xlsx" && $0.pendingWorkbook==nil && $0.workbookSourceURL != nil} }
        let grid=v.documents.last{$0.kind=="grid" && $0.workbookName=="test.xlsx"}!
        try await wait("the grid") { (try? await js(grid,"({ok:!!window.statsDirectGrid&&statsDirectGrid.tutorInfo().sheets[0].name==='Parametric'})"))?["ok"] as? Bool == true }
        let cells=try await js(grid,"statsDirectGrid.columnValues({columns:[0,1],first:2,last:10})")
        let texts=(cells["columns"] as! [[String:Any]]).map{($0["values"] as! [Any]).map{"\($0)"}}
        try check(texts[0]==["312","242","340","388","296","254","391","402","290"] && texts[1].first=="300","the Parametric sheet's PEFR columns were not read: \(texts)")
        let form=try await runForm(grid,operation:"TPaired",columns:[0,1],rows:(2,10)); defer { v.remove(form) }
        try await wait("the result in the report") { (report.reportEntries?.count ?? 0)>=1 }
        let paired=report.reportEntries!.last!
        let r1=try record(paired), source=r1["source"] as! [String:Any], input=(r1["inputs"] as! [[String:Any]])[0], pointers=input["columns"] as! [[String:Any]]
        let examplePath=example.resolvingSymlinksInPath().path
        try check(paired.operation=="TPaired" && paired.title=="Paired Student t test" && paired.recipe && r1["operation"] as? String=="TPaired","the entry: \(paired.title), recipe \(paired.recipe)")
        try check(source["file"] as? String=="test.xlsx" && source["path"] as? String==examplePath && source["unsaved"]==nil,"the record's source: \(source)")
        try check(input["kind"] as? String=="frame" && input["sheet"] as? String=="Parametric" && input["file"] as? String=="test.xlsx" && input["path"] as? String==examplePath && pointers.count==2,"the frame input: \(input)")
        for (i,pointer) in pointers.enumerated() {
            try check(pointer["column"] as? Int==i+1 && pointer["rows"] as? [Int]==[1,10] && pointer["hasTitle"] as? Bool==true && pointer["hash"] as? String==definedHash(texts[i]) && pointer["values"]==nil,"pointer \(i): \(pointer) (expected hash \(definedHash(texts[i])))")
        }
        try check((r1["data"] as? [String:Any])?["data"] != nil && (r1["parameters"] as? [String:Any])?["gamma"] as? Double==0.95,"the small run keeps its values and the confidence level as a proportion")
        for _ in 0..<100 where report.web.isLoading {try await Task.sleep(nanoseconds:100_000_000)}
        try await wait("the rendered block") { (try? await js(report,"({ok:document.querySelector('.report-entry[data-result-id=\"\(paired.id)\"]')?.dataset.r==='recipe'})"))?["ok"] as? Bool == true }
        print("PASS: a form run from the example workbook records pointers to the file, sheet, columns and rows with the columns' hashes, and its block offers Continue in R");fflush(stdout)
        // 2. Continue in R: the pane opens with the short script headed by the method's friendly name; the values came with the record.
        var r=try await continueInR(report,id:paired.id)
        try check(r.text.hasPrefix("# Paired Student t test, from StatsDirect, ") && r.text.contains("# Data: \"test.xlsx\", sheet \"Parametric\", the values the analysis used.") && r.text.contains("before <- c(312, 242, 340, 388, 296, 254, 391, 402, 290)   # PEFR Before, column 1, rows 1 to 10\n") && r.text.contains("confidence <- 0.95\n") && r.text.contains("t.test(before, after, paired = TRUE, conf.level = confidence)"),"the script: \(r.text.prefix(400))")
        try check(r.status=="R script of the analysis opened","status after Continue in R: \(r.status)")
        print("PASS: Continue in R on the form's result opens the R pane with the short script of the paired t test, headed by its friendly name");fflush(stdout)
        v.remove(grid)

        // 3. A worksheet typed in, over the embedding threshold: read back from the open grid, one edited cell noted, undo forgotten.
        v.newWorksheet()
        let big=v.documents.last{$0.kind=="grid"}!
        try await wait("the new worksheet") { (try? await js(big,"({ok:!!window.statsDirectGrid})"))?["ok"] as? Bool == true }
        _=try await asyncJS(big,"await statsDirectGrid.loadWorkbook({name:'Big',sheets:[{name:'Sheet1',columns:2,rows:2601,headerRow:true,cells:[{col:0,row:0,text:'x',kind:'text'},{col:1,row:0,text:'y',kind:'text'}].concat(Array.from({length:2600},(_,r)=>[{col:0,row:r+1,text:String(100+Math.sin(r)*10),kind:'number'},{col:1,row:r+1,text:String(101+Math.cos(r)*10),kind:'number'}]).flat())}]});return true;")
        try await wait("the typed worksheet") { (try? await js(big,"({ok:statsDirectGrid.analysisSource().columns?.length===2&&statsDirectGrid.tutorInfo().sheets[0].lastDataRow===2601})"))?["ok"] as? Bool == true }
        let unsavedName=big.workbookName
        let bigForm=try await runForm(big,operation:"TPaired",columns:[0,1],rows:(2,2601)); defer { v.remove(bigForm) }
        try await wait("the second result") { (report.reportEntries?.count ?? 0)>=2 }
        let unsaved=report.reportEntries!.last!, r2=try record(unsaved), input2=(r2["inputs"] as! [[String:Any]])[0]
        try check(r2["source"] as? [String:String]==["file":unsavedName] || (r2["source"] as? [String:Any]).map{$0["file"] as? String==unsavedName && $0["unsaved"] as? Bool==true && $0["path"]==nil}==true,"the unsaved record's source: \(r2["source"] ?? "")")
        try check(input2["file"] as? String==unsavedName && input2["path"] as? String==unsavedName && r2["data"]==nil && ((input2["columns"] as! [[String:Any]])[0]["rows"] as? [Int])==[1,2601],"the unsaved record's frame: \(input2)")
        r=try await continueInR(report,id:unsaved.id)
        try check(r.text.range(of:"# Data: \"\(unsavedName)\", sheet \"Sheet1\", read on \\d+ \\w+ 20\\d\\d \\d\\d:\\d\\d\\.",options:.regularExpression) != nil && !r.text.contains("# NOTE:") && !r.text.contains("could not be read") && r.text.contains("   # x, column 1, rows 1 to 2601\n") && r.status=="R script of the analysis opened","the re-read from the open grid: \(headLines(r.text)) · \(r.status)")
        _=try await js(big,"({ok:(statsDirectGrid.setCellText({col:1,row:7,text:'99.5'}),true)})")
        r=try await continueInR(report,id:unsaved.id)
        let notes=headLines(r.text).filter{$0.hasPrefix("# NOTE:")}
        try check(notes==["# NOTE: \"y\" has changed in the workbook since the analysis ran; these are its values now."] && r.text.contains(", 99.5, ") && r.text.contains("# Data: \"\(unsavedName)\", sheet \"Sheet1\", read on ") && r.status=="R script of the analysis opened · 1 column changed since the analysis: see the NOTE lines","after one edited cell: \(notes) · \(r.status)")
        _=try await js(big,"({ok:(statsDirectGrid.undo(),true)})")
        r=try await continueInR(report,id:unsaved.id)
        try check(!r.text.contains("# NOTE:") && !r.text.contains(", 99.5, ") && r.status=="R script of the analysis opened","after undo: \(headLines(r.text)) · \(r.status)")
        print("PASS: a run over the embedding threshold is read back from the open grid under the recorded mode: no NOTE, one NOTE for the one edited column, none after undo");fflush(stdout)
        // 3b. The columns moved along the sheet (a column inserted to their left, as an analysis writing its results there would): the record's
        //     pointers are stale, and the columns are found again one to the right by their hash and title, noted as moved with their new place
        _=try await asyncJS(big,"await statsDirectGrid.loadWorkbook({name:'Big',sheets:[{name:'Sheet1',columns:3,rows:2601,headerRow:true,cells:[{col:0,row:0,text:'inserted',kind:'text'},{col:1,row:0,text:'x',kind:'text'},{col:2,row:0,text:'y',kind:'text'}].concat(Array.from({length:2600},(_,r)=>[{col:1,row:r+1,text:String(100+Math.sin(r)*10),kind:'number'},{col:2,row:r+1,text:String(101+Math.cos(r)*10),kind:'number'}]).flat())}]});return true;")
        try await wait("the shifted worksheet") { (try? await js(big,"({ok:statsDirectGrid.analysisSource().columns?.length===3})"))?["ok"] as? Bool == true }
        r=try await continueInR(report,id:unsaved.id)
        let moved=headLines(r.text).filter{$0.hasPrefix("# NOTE:")}
        try check(moved==["# NOTE: \"x\" has moved along the sheet since the analysis ran, by columns inserted or removed to its left; its values are as they were.","# NOTE: \"y\" has moved along the sheet since the analysis ran, by columns inserted or removed to its left; its values are as they were."]
                  && r.text.contains("   # x, column 2, rows 1 to 2601\n") && r.text.contains("   # y, column 3, rows 1 to 2601\n") && r.text.contains("\nbefore <- c(100, ") && !r.text.contains(" has changed ")
                  && r.status.contains("2 columns moved along the sheet since the analysis, found again"),"after a column inserted to the left: \(headLines(r.text)) · \(r.status) · \(r.text.components(separatedBy:"\n").filter{$0.hasPrefix("before") || $0.hasPrefix("after")}.map{String($0.prefix(60)) + " … " + String($0.suffix(45))})")
        print("PASS: after a column is inserted to the left of the data, both columns are found again one to the right by hash and title, noted as moved with their new places, their values as they were");fflush(stdout)
        // the worksheet as it was, for the checks that follow
        _=try await asyncJS(big,"await statsDirectGrid.loadWorkbook({name:'Big',sheets:[{name:'Sheet1',columns:2,rows:2601,headerRow:true,cells:[{col:0,row:0,text:'x',kind:'text'},{col:1,row:0,text:'y',kind:'text'}].concat(Array.from({length:2600},(_,r)=>[{col:0,row:r+1,text:String(100+Math.sin(r)*10),kind:'number'},{col:1,row:r+1,text:String(101+Math.cos(r)*10),kind:'number'}]).flat())}]});return true;")
        try await wait("the worksheet restored") { (try? await js(big,"({ok:statsDirectGrid.analysisSource().columns?.length===2})"))?["ok"] as? Bool == true }
        // 4. Save As: the Document and the grid take the file's name and path, and a later run points at the file.
        let renamed=output.appendingPathComponent("renamed.xlsx"); try? FileManager.default.removeItem(at:renamed)
        v.saveExcel(big,to:renamed)
        try await wait("Save As", timeout:60) { !big.fileBusy && big.workbookName=="renamed.xlsx" }
        let renamedPath=renamed.resolvingSymlinksInPath().path
        let gridName=try await js(big,"({name:statsDirectGrid.tutorInfo().workbook})")["name"] as? String
        try check(big.workbookSourceURL?.path==renamedPath && !big.workbookDataCopy && big.title=="renamed.xlsx" && gridName=="renamed.xlsx" && FileManager.default.fileExists(atPath:renamedPath),"after Save As: \(big.workbookName), \(big.workbookSourceURL?.path ?? "nil"), grid \(gridName ?? "nil")")
        // Windows c01cb8f: a tab's caption follows the document's name after a save and its tooltip gives the file's path.
        func tab(_ doc: Document) -> NSButton? { v.documentTabs.arrangedSubviews.compactMap{($0 as? NSStackView)?.arrangedSubviews.first as? NSButton}.first{$0.identifier?.rawValue==doc.id} }
        try check(tab(big)?.title=="renamed.xlsx" && tab(big)?.toolTip==renamed.path && v.windowsMenu.items.contains{$0.title=="renamed.xlsx"},"the workbook's tab after Save As: \(tab(big)?.title ?? "none") · \(tab(big)?.toolTip ?? "none")")
        let captioned=v.makeReport(); let captionedName=captioned.title
        try check(tab(captioned)?.title==captionedName && tab(captioned)?.toolTip==captionedName,"a new report's tab: \(tab(captioned)?.title ?? "none") · \(tab(captioned)?.toolTip ?? "none")")
        let savedReport=output.appendingPathComponent("Saved report.html"); try? FileManager.default.removeItem(at:savedReport)
        v.noteDocumentSaved(captioned,at:savedReport)
        try check(captioned.title=="Saved report" && tab(captioned)?.title=="Saved report" && tab(captioned)?.toolTip==savedReport.path && v.windowsMenu.items.contains{$0.title=="Saved report"} && !v.windowsMenu.items.contains{$0.title==captionedName},"the report's tab after a save: \(tab(captioned)?.title ?? "none") · \(tab(captioned)?.toolTip ?? "none")")
        // Windows 238dcf64: Save writes the report's own HTML file again without asking once it has one; Save As is the panel.
        try await settled(captioned)
        try check(captioned.reportFileURL==savedReport && !FileManager.default.fileExists(atPath:savedReport.path),"the report's own file before Save")
        v.saveReport(captioned)
        try await wait("Save to the report's own file") { !captioned.fileBusy && FileManager.default.fileExists(atPath:savedReport.path) }
        let savedHTML=try String(contentsOf:savedReport,encoding:.utf8)
        precondition(!savedHTML.contains("autocorrect"),"the editor's own setting is in the saved report")
        try check(savedHTML.contains("<html") && !captioned.reportDirty && v.status.stringValue=="Saved Saved report.html","Save wrote \(savedHTML.count) bytes · \(v.status.stringValue)")
        v.remove(captioned); v.activeReportID=report.id
        print("PASS: Save writes a report's own HTML file again without asking; Save As is the panel with the format choice");fflush(stdout)
        print("PASS: tab captions follow the document's file after a save, workbook by name and report by stem, with the file's path as the tooltip, and the Window menu follows");fflush(stdout)
        let savedForm=try await runForm(big,operation:"TPaired",columns:[0,1],rows:(2,2601)); defer { v.remove(savedForm) }
        try await wait("the third result") { (report.reportEntries?.count ?? 0)>=3 }
        let saved=report.reportEntries!.last!, r3=try record(saved), source3=r3["source"] as! [String:Any], input3=(r3["inputs"] as! [[String:Any]])[0]
        let modified=(try? FileManager.default.attributesOfItem(atPath:renamedPath)[.modificationDate] as? Date) ?? .distantPast
        let formatter=ISO8601DateFormatter(); formatter.formatOptions=[.withInternetDateTime,.withFractionalSeconds]
        let recordedModified=(source3["modified"] as? String).flatMap{formatter.date(from:String($0.prefix(23))+String($0.suffix(6)))}
        try check(source3["file"] as? String=="renamed.xlsx" && source3["path"] as? String==renamedPath && input3["file"] as? String=="renamed.xlsx" && input3["path"] as? String==renamedPath && recordedModified.map{abs($0.timeIntervalSince(modified))<1.5}==true,"the record after Save As: \(source3), \(input3["path"] ?? "") · modified \(source3["modified"] ?? "") vs \(modified)")
        print("PASS: Save As renames the Document and the grid, and the next run records the saved file with its modification time");fflush(stdout)
        // 5. The grid closed: the saved file is read through the engine (its snapshots removed); the earlier unsaved record cannot be read;
        //    a record whose path is wrong says so.
        let store=SnapshotStore.shared.directory
        let snapshotsBefore=(try? FileManager.default.contentsOfDirectory(atPath:store.path).filter{$0.hasSuffix(".sdcol")}.count) ?? 0
        v.remove(big)
        r=try await continueInR(report,id:saved.id)
        let snapshotsAfter=(try? FileManager.default.contentsOfDirectory(atPath:store.path).filter{$0.hasSuffix(".sdcol")}.count) ?? 0
        try check(r.text.contains("# Data: \"renamed.xlsx\", sheet \"Sheet1\", read on ") && !r.text.contains("# NOTE:") && !r.text.contains("could not be read") && r.text.contains("   # x, column 1, rows 1 to 2601\n") && r.status=="R script of the analysis opened" && snapshotsAfter==snapshotsBefore,"the re-read from the closed workbook: \(headLines(r.text)) · \(r.status) · snapshots \(snapshotsBefore) → \(snapshotsAfter)")
        r=try await continueInR(report,id:unsaved.id)
        try check(r.text.contains("# Data: \"\(unsavedName)\", sheet \"Sheet1\" could not be read (the workbook \(unsavedName) is not open and was not found at \(unsavedName)): put the values in by hand.") && r.text.contains("before <- NULL   # x, column 1, rows 1 to 2601: not read, see above") && r.status=="R script opened, but its data could not be read from the workbook: see the head of the script","the unsaved record after the grid closed: \(headLines(r.text)) · \(r.status)")
        let wrongPath=saved.record!.replacingOccurrences(of:renamedPath,with:"/no/such/renamed.xlsx")
        try check(wrongPath != saved.record,"the record names the saved path")
        let wrong=ReportEntry(id:UUID().uuidString,title:"Moved file",operation:"TPaired",body:"<p>Moved file</p>",record:wrongPath,recipe:true)
        report.reportEntries!.append(wrong); report.reportRevision += 1; v.renderReport(report)
        r=try await continueInR(report,id:wrong.id)
        try check(r.text.contains("could not be read (the workbook renamed.xlsx is not open and was not found at /no/such/renamed.xlsx): put the values in by hand.") && r.status=="R script opened, but its data could not be read from the workbook: see the head of the script","a record pointing at a missing file: \(headLines(r.text)) · \(r.status)")
        print("PASS: with the grid closed, the saved workbook is read through the engine and its snapshots cleaned up; an unsaved or moved workbook is reported as not found");fflush(stdout)
        // Reliability audit A5: an open workbook of the same name in another folder is never taken for the recorded one, by Continue
        // in R or by the AI pane's offer of the result's workbook; the recorded file is read instead, and with both open its path wins.
        let otherFolder=output.appendingPathComponent("other-study"); try FileManager.default.createDirectory(at:otherFolder,withIntermediateDirectories:true)
        let other=otherFolder.appendingPathComponent("renamed.xlsx"); try? FileManager.default.removeItem(at:other)
        v.newWorksheet()
        let twin=v.documents.last{$0.kind=="grid"}!
        try await wait("the second worksheet") { (try? await js(twin,"({ok:!!window.statsDirectGrid})"))?["ok"] as? Bool == true }
        _=try await asyncJS(twin,"await statsDirectGrid.loadWorkbook({name:'Twin',sheets:[{name:'Sheet1',columns:2,rows:4,headerRow:true,cells:[{col:0,row:0,text:'x',kind:'text'},{col:1,row:0,text:'y',kind:'text'},{col:0,row:1,text:'90',kind:'number'},{col:0,row:2,text:'75',kind:'number'},{col:0,row:3,text:'81',kind:'number'},{col:1,row:1,text:'40',kind:'number'},{col:1,row:2,text:'45',kind:'number'},{col:1,row:3,text:'33',kind:'number'}]}]})")
        v.saveExcel(twin,to:other)
        try await wait("the other file saved", timeout:60) { !twin.fileBusy && twin.workbookName=="renamed.xlsx" }
        try check(twin.workbookSourceURL?.path==other.resolvingSymlinksInPath().path && RunRecordR.openWorkbook(path:renamedPath,file:"renamed.xlsx",in:v.documents)==nil
                  && RunRecordR.resultWorkbook(r3,in:v.documents)==nil,"A5: the open file of the same name in another folder is not the recorded workbook")
        r=try await continueInR(report,id:saved.id)
        try check(r.text.contains("# Data: \"renamed.xlsx\", sheet \"Sheet1\", read on ") && !r.text.contains("# NOTE:") && !r.text.contains("could not be read")
                  && r.text.contains("\nbefore <- c(100, ") && !r.text.contains("before <- c(90"),"A5, the recorded file read with only the same-named one open: \(headLines(r.text)) · \(r.status)")
        v.openExcelURL(renamed)
        try await wait("the recorded file open again", timeout:60) { v.documents.contains { $0.kind=="grid" && $0.workbookSourceURL?.path==renamedPath && !$0.fileBusy } }
        let reopened=v.documents.first{$0.kind=="grid" && $0.workbookSourceURL?.path==renamedPath}!
        try await wait("the reopened grid") { (try? await js(reopened,"({ok:statsDirectGrid.analysisSource().columns?.length===2})"))?["ok"] as? Bool == true }
        try check(RunRecordR.openWorkbook(path:renamedPath,file:"renamed.xlsx",in:v.documents) === reopened && RunRecordR.resultWorkbook(r3,in:v.documents) === reopened,"A5: with both open, the recorded path is the one found")
        r=try await continueInR(report,id:saved.id)
        try check(!r.text.contains("# NOTE:") && !r.text.contains("could not be read") && r.text.contains("\nbefore <- c(100, ") && !r.text.contains("before <- c(90"),"A5, with both open: \(headLines(r.text)) · \(r.status)")
        v.remove(reopened); v.remove(twin)
        // A workbook never saved is found by its name only when one open workbook never saved has that name.
        v.newWorksheet(); let firstNamesake=v.documents.last{$0.kind=="grid"}!
        v.newWorksheet(); let secondNamesake=v.documents.last{$0.kind=="grid"}!
        firstNamesake.workbookName=unsavedName; secondNamesake.workbookName=unsavedName
        try check(RunRecordR.openWorkbook(path:unsavedName,file:unsavedName,in:v.documents)==nil,"A5: two open unsaved workbooks of the recorded name are not guessed between")
        r=try await continueInR(report,id:unsaved.id)
        try check(r.text.contains("could not be read (more than one open workbook is called \(unsavedName); close the others to read it)"),"A5, two unsaved namesakes: \(headLines(r.text))")
        v.remove(secondNamesake)
        try check(RunRecordR.openWorkbook(path:unsavedName,file:unsavedName,in:v.documents) === firstNamesake,"A5: one open unsaved workbook of the recorded name is found by it")
        v.remove(firstNamesake)
        print("PASS: reliability audit A5: a same-named workbook in another folder is never read or offered for the recorded one, the recorded path wins when both are open, and an unsaved workbook is found by name only when its name is unique");fflush(stdout)
        // 6. The menus follow the recipe flag: a record for a method without a recipe offers the data and settings.
        let bare=ReportEntry(id:UUID().uuidString,title:"Some method",operation:"NoSuchMethod",body:"<p>No recipe</p>",record:"{\"version\":1,\"operation\":\"NoSuchMethod\",\"title\":\"Some method\",\"run\":\"2026-10-11T03:00:00+01:00\",\"inputs\":[{\"name\":\"data\",\"prompt\":\"Select data\",\"kind\":\"entered\",\"columns\":[{\"title\":\"Peak flow (1st)\",\"values\":[1,null,3]}]}],\"parameters\":{\"k\":2},\"values\":{}}",recipe:false)
        report.reportEntries!.append(bare); report.reportRevision += 1; v.renderReport(report)
        for _ in 0..<100 where report.web.isLoading {try await Task.sleep(nanoseconds:100_000_000)}
        try await wait("the data-only block") { (try? await js(report,"({ok:document.querySelector('.report-entry[data-result-id=\"\(bare.id)\"]')?.dataset.r==='data'})"))?["ok"] as? Bool == true }
        v.tabs.selectTabViewItem(report.item)
        func checkRToolbar(_ id:String, label:String) async throws {
            try await settled(report)
            _=try await report.web.evaluateJavaScript("getSelection().selectAllChildren(document.getElementById(\(v.jsString("result-"+id))))")
            try await wait("the contextual R toolbar action: \(label)") {
                (try? await js(report,"(()=>{const b=document.querySelector('[data-command=continueInR]');return {ok:b&&!b.disabled&&b.title.startsWith(\(v.jsString(label)))};})()"))?["ok"] as? Bool == true
            }
        }
        try await checkRToolbar(bare.id,label:"Open Data and Settings in R")
        report.reportContext=["inReport":true,"resultId":bare.id,"r":"data"]; var menu=NSMenu(); v.extendReportMenu(menu,for:report)
        try check(menu.items.contains{$0.title=="Open Data and Settings in R"} && !menu.items.contains{$0.title=="Continue in R"},"the context menu without a recipe: \(menu.items.map(\.title))")
        report.reportContext=["inReport":true,"resultId":saved.id,"r":"recipe"]; menu=NSMenu(); v.extendReportMenu(menu,for:report)
        try check(menu.items.contains{$0.title=="Continue in R"},"the context menu with a recipe: \(menu.items.map(\.title))")
        r=try await continueInR(report,id:bare.id)
        try check(!r.text.hasPrefix("# Paired") && r.text.contains("peak_flow_1st <- c(1, NA, 3)   # Peak flow (1st)\n") && r.text.contains("k <- 2   # k\n") && r.text.hasSuffix("# Add your analysis here.\n") && r.status=="R script with the data and settings opened","the data-and-settings script: \(r.text.prefix(300)) · \(r.status)")
        let recipeEntry=ReportEntry(id:UUID().uuidString,title:"Paired Student t test",operation:"TPaired",body:"<p>Recipe</p>",record:paired.record,recipe:true)
        report.reportEntries!.append(recipeEntry); report.reportRevision += 1; v.renderReport(report)
        v.tabs.selectTabViewItem(report.item)
        try await checkRToolbar(recipeEntry.id,label:"Continue in R")
        print("PASS: the contextual toolbar and menus offer Continue in R for a method with a recipe and Open Data and Settings in R otherwise, and the latter opens the data and settings alone");fflush(stdout)
        // 7. A report saved by Windows (its metadata block alone, helpContextId, no helpPath) reopens with its records; a record that does
        //    not validate (version 2, a 17-character hash, column 0) is dropped with an import note.
        let fixture=URL(fileURLWithPath:FileManager.default.currentDirectoryPath).appendingPathComponent("Tests/Fixtures/Reports/windows-report.html")
        let windows=try await v.importReport(fixture); try await settled(windows)
        let entries=windows.reportEntries ?? []
        try check(entries.count==3 && entries[0].operation=="TPaired" && entries[0].record != nil && entries[0].recipe && entries[0].title=="Paired Student t test" && entries[1].operation=="Chi2by2" && entries[1].record==nil && !entries[1].recipe && entries[2].record==nil,"the Windows report's entries: \(entries.map{($0.operation,$0.record != nil,$0.recipe,$0.helpPath ?? "")})")
        try check(entries[0].body.contains("run record was not readable") && entries[0].body.contains("Mean difference"),"the import note and the converted result: \(entries[0].body.prefix(300))")
        let windowsR=try await windows.web.evaluateJavaScript("[...document.querySelectorAll('.report-entry')].map(e=>e.dataset.r||'')") as? [String]
        try check(windowsR==["recipe","",""],"data-r of the Windows report: \(windowsR ?? [])")
        let windowsRecord=try record(entries[0])
        try check((windowsRecord["source"] as? [String:Any])?["path"] as? String=="C:\\Users\\Example\\Documents\\test.xlsx" && entries[0].record!.contains("\"hash\":\"9f86d081884c7d65\""),"the Windows record is kept as written")
        r=try await continueInR(windows,id:entries[0].id)
        try check(r.text.hasPrefix("# Paired Student t test, from StatsDirect, ") && r.text.contains("# Data: \"test.xlsx\", sheet \"Agreement\", the values the analysis used.") && r.text.contains("before <- c(190, 220, 260, 210") && r.status=="R script of the analysis opened","Continue in R on the Windows record: \(headLines(r.text)) · \(r.status)")
        print("PASS: a report saved by Windows reopens with its valid record (Continue in R works from its kept values) and drops the invalid one with an import note");fflush(stdout)
        // Its analyses keep their help, though the file has the number of a topic and no page: Method Help is offered for them, not for text.
        func helpPages(_ doc:Document) async throws -> [String] {
            let kept=(doc.reportEntries ?? []).map { $0.helpPath ?? "" }
            let offered=try await doc.web.evaluateJavaScript("[...document.querySelectorAll('.report-entry')].map(e=>e.dataset.help||'')") as? [String]
            try check(offered==kept,"the page offers the help its results have: \(offered ?? []) for \(kept)")
            return kept
        }
        let windowsPages=try await helpPages(windows)
        try check(windowsPages==["Help/parametric_methods/paired_t.htm","Help/chi_square_tests/22.htm",""],"the help pages of a report saved by Windows: \(windowsPages)")
        v.tabs.selectTabViewItem(windows.item)
        func methodHelpButton(in index:Int, dimmed:Bool) async throws {
            _=try await windows.web.evaluateJavaScript("getSelection().selectAllChildren(document.getElementById(\(v.jsString("result-"+entries[index].id))))")
            try await wait("Method Help \(dimmed ? "dimmed" : "offered") in section \(index+1) of a Windows report") {
                (try? await js(windows,"({ok:document.querySelector('[data-command=methodHelp]')?.disabled===\(dimmed)})"))?["ok"] as? Bool == true
            }
        }
        try await methodHelpButton(in:2,dimmed:true)
        try await methodHelpButton(in:0,dimmed:false)
        _=try await windows.web.evaluateJavaScript("document.querySelector('[data-command=methodHelp]').click()")
        try await wait("the page of the paired t test in the Help pane") { v.helpPane.visible && v.helpPane.web.url?.path.hasSuffix("/parametric_methods/paired_t.htm") == true }
        v.helpPane.hide()
        print("PASS: the analyses of a report saved by Windows keep their help: Method Help is offered for them and opens their page");fflush(stdout)
        v.remove(windows)
        // An analysis saved with no number, as the Mac saved it until 1.2.12, goes by its name. What Windows adds to an analysis under a
        // name the menus do not have goes by the number saved with it, and so does a diagram, which is no analysis.
        var numbered=try String(contentsOf:fixture,encoding:.utf8)
        for (saved,varied) in [("\"operation\":\"TPaired\",\"helpContextId\":1239","\"operation\":\"TPaired\",\"helpContextId\":0"),
                               ("\"operation\":\"Chi2by2\",\"helpContextId\":1048","\"operation\":\"LogisticRegressionClassification\",\"helpContextId\":1276"),
                               ("\"title\":\"Note\",\"operation\":\"\",\"helpContextId\":0","\"title\":\"Graphical model\",\"operation\":\"\",\"helpContextId\":1407")] {
            try check(numbered.components(separatedBy:saved).count==2,"the Windows report has \(saved) once")
            numbered=numbered.replacingOccurrences(of:saved,with:varied)
        }
        let numberedFile=output.appendingPathComponent("windows-help-numbers.html")
        try numbered.write(to:numberedFile,atomically:true,encoding:.utf8)
        let varied=try await v.importReport(numberedFile); try await settled(varied)
        let variedPages=try await helpPages(varied)
        try check(variedPages==["Help/parametric_methods/paired_t.htm","Help/regression_and_correlation/logistic.htm","Help/graphics/graphical_models.htm"],"the help of a result with no number, one the menus do not have and a diagram: \(variedPages)")
        print("PASS: a result with no help number, one the menus do not have and a diagram in a report saved by Windows reopen with their Help pages");fflush(stdout)
        // Saved here, each has the number by which Windows opens its help, F1 and Help on its right-click menu alike.
        let savedHere=String(decoding:try await v.reportExportData(varied,format:.html),as:UTF8.self)
        let savedNumbers=(Viewer.savedReport(in:savedHere)?.entries ?? []).map { $0.helpTopic ?? -1 }
        try check(savedNumbers==[1239,1276,1407],"the help numbers a saved report gives Windows: \(savedNumbers)")
        print("PASS: a report saved here gives Windows the help number of every analysis and diagram");fflush(stdout)
        v.remove(varied)
        // 8. A record read from a file is refused when its run time or its source's modification time is not a timestamp. A control
        //    character in a string or key is no bar: the engine's writer makes each one a space in the script's comment lines and
        //    escapes it in its string literals, so such a record validates as written, and a live one is written as a script whose
        //    head stays one comment where the character was.
        let plain="{\"version\":1,\"operation\":\"TPaired\",\"title\":\"Paired Student t test\",\"run\":\"2026-10-11T03:00:00.1234567+01:00\",\"source\":{\"file\":\"a.xlsx\",\"path\":\"/tmp/a.xlsx\",\"modified\":\"2026-10-01T08:00:00.0000000+01:00\"},\"inputs\":[{\"name\":\"data\",\"prompt\":\"Select data\",\"kind\":\"entered\",\"columns\":[{\"title\":\"x\",\"values\":[1,2,3]}]}],\"parameters\":{\"gamma\":0.95},\"values\":{\"t\":1.5}}"
        try check(RunRecordR.validated(plain)==plain,"a plain record validates")
        let refused:[(String,String)]=[("a run time that is not a timestamp",plain.replacingOccurrences(of:"2026-10-11T03:00:00.1234567+01:00",with:"11 Oct 2026")),
            ("a modification time that is not a timestamp",plain.replacingOccurrences(of:"2026-10-01T08:00:00.0000000+01:00",with:"yesterday")),
            ("no run time",plain.replacingOccurrences(of:"\"run\":\"2026-10-11T03:00:00.1234567+01:00\",",with:""))]
        for (what,text) in refused { try check(text != plain && RunRecordR.validated(text)==nil,"a record with \(what) must be refused") }
        let neutralised:[(String,String)]=[("a line feed in the title",plain.replacingOccurrences(of:"\"Paired Student t test\"",with:"\"Paired\\nsystem(\\\"echo INJECTED\\\")\"")),
            ("a tab in a key",plain.replacingOccurrences(of:"\"gamma\"",with:"\"gam\\tma\"")),("DEL in a column title",plain.replacingOccurrences(of:"\"title\":\"x\"",with:"\"title\":\"x\\u007f\"")),
            ("a carriage return in a value",plain.replacingOccurrences(of:"[1,2,3]",with:"[1,\"a\\rb\",3]")),("a line feed in the file name",plain.replacingOccurrences(of:"\"file\":\"a.xlsx\"",with:"\"file\":\"a\\n.xlsx\""))]
        for (what,text) in neutralised { try check(text != plain && RunRecordR.validated(text)==text,"a record with \(what) validates as written") }
        // U+0000, which R cannot hold in a string, is no bar either: the writer makes it a space in its comment lines and its literals alike
        let nul=plain.replacingOccurrences(of:"\"title\":\"x\"",with:"\"title\":\"x\\u0000y\"")
        try check(nul != plain && RunRecordR.validated(nul)==nul && RunRecordR.validated(plain.replacingOccurrences(of:"\"gamma\"",with:"\"ga\\u0000mma\"")) != nil,"a record with a NUL in a value or a key validates as written")
        for stamp in ["2026-10-11T03:00:00+01:00","2026-10-11T02:00:00Z","2026-10-11T02:00:00.123Z","2026-10-11T03:00:00"] {
            try check(RunRecordR.validated(plain.replacingOccurrences(of:"2026-10-11T03:00:00.1234567+01:00",with:stamp)) != nil,"a record run at \(stamp) validates")
        }
        let broken=ReportEntry(id:UUID().uuidString,title:"Broken title",operation:"TPaired",body:"<p>Broken</p>",record:neutralised[0].1,recipe:true)
        report.reportEntries!.append(broken); report.reportRevision += 1; v.renderReport(report)
        let r8=try await continueInR(report,id:broken.id)
        let lines8=r8.text.split(separator:"\n",omittingEmptySubsequences:false).map(String.init)
        try check(r8.status=="R script of the analysis opened" && (lines8.first ?? "").hasPrefix("# Paired system(\"echo INJECTED\"), from StatsDirect, ") && !lines8.contains{ $0.hasPrefix("system(") },"a live record with a line feed in its title is written with the break as a space, the head one comment: \(headLines(r8.text)) · \(r8.status)")
        let nulEntry=ReportEntry(id:UUID().uuidString,title:"NUL title",operation:"TPaired",body:"<p>NUL</p>",record:nul,recipe:true)
        report.reportEntries!.append(nulEntry); report.reportRevision += 1; v.renderReport(report)
        let r8n=try await continueInR(report,id:nulEntry.id)
        try check(r8n.status=="R script of the analysis opened" && r8n.text.contains("   # x y") && !r8n.text.contains("\\u0000") && !r8n.text.unicodeScalars.contains{$0.value==0},"a live record with a NUL in a column title is scripted with the NUL as a space: \(headLines(r8n.text)) · \(r8n.status)")
        print("PASS: a record without a timestamp is refused from a file; one with a control character in a string or key, NUL included, validates, and a live one is scripted with the character made a space");fflush(stdout)
        // 9. A record pointing at more cells than can be read (its columns over the rows they span, alone or with the frames before it)
        //    leaves the frame unread with the reason; the script still opens and says so.
        func wholeColumns(_ columns:Int) -> String { (1...columns).map{"{\"title\":\"c\($0)\",\"column\":\($0),\"rows\":[1,1048576],\"hasTitle\":true,\"hash\":\"9f86d081884c7d65\"}"}.joined(separator:",") }
        func frameInput(_ name:String,_ columns:Int) -> String { "{\"name\":\"\(name)\",\"prompt\":\"Select data\",\"kind\":\"frame\",\"mode\":\"NumericReplaceMissing\",\"file\":\"renamed.xlsx\",\"path\":\"\(renamedPath)\",\"sheet\":\"Sheet1\",\"columns\":[\(wholeColumns(columns))]}" }
        func recordWith(_ inputs:[String]) -> String { "{\"version\":1,\"operation\":\"TPaired\",\"title\":\"Paired Student t test\",\"run\":\"2026-10-11T03:00:00+01:00\",\"inputs\":[\(inputs.joined(separator:","))],\"parameters\":{\"gamma\":0.95},\"values\":{}}" }
        func requests(_ record:String) throws -> [RunRecordR.Request] { RunRecordR.requests(in:(try JSONSerialization.jsonObject(with:Data(record.utf8)) as? [String:Any]) ?? [:]) }
        let vast=recordWith([frameInput("data",500)])
        try check(RunRecordR.validated(vast) != nil,"a record pointing at 500 whole columns validates: the bound is on what is read")
        let vastRequests=try requests(vast)
        try check(vastRequests.count==1 && vastRequests[0].frame==nil && vastRequests[0].unavailable=="the record points at more cells than can be read","the requests of a vast frame: \(vastRequests.map{($0.frame != nil,$0.unavailable ?? "")})")
        let whole=try requests(recordWith((1...5).map{frameInput("data\($0)",1)}))
        try check(whole.map{$0.frame != nil}==[true,true,true,true,false] && whole[4].unavailable=="the record points at more cells than can be read","five whole columns, one per frame: the fifth takes the record past what can be read: \(whole.map{$0.frame != nil})")
        try check(try requests(recordWith([frameInput("data",1)])).allSatisfy{$0.frame != nil && $0.frame!.columns.count==1},"one whole column is read")
        let vastEntry=ReportEntry(id:UUID().uuidString,title:"Vast",operation:"TPaired",body:"<p>Vast</p>",record:vast,recipe:true)
        report.reportEntries!.append(vastEntry); report.reportRevision += 1; v.renderReport(report)
        r=try await continueInR(report,id:vastEntry.id)
        try check(r.text.contains("# Data: \"renamed.xlsx\", sheet \"Sheet1\" could not be read (the record points at more cells than can be read): put the values in by hand.") && r.text.contains("before <- NULL   # c1, column 1, rows 1 to 1048576: not read, see above") && r.status=="R script opened, but its data could not be read from the workbook: see the head of the script","the vast record's script: \(headLines(r.text)) · \(r.status)")
        print("PASS: a record pointing at more cells than can be read leaves the frame unread with the reason, and the script still opens");fflush(stdout)
        // 10. A workbook whose formula cells lose their saved results: a run on a formula column with its results saved, the file then
        //     edited outside the run's columns and saved by this program through its streaming patcher (which keeps the formulas and
        //     drops their results for Excel to recalculate; the fixture's worksheet extension list routes the save there, as any
        //     worksheet extension list does) and the grid closed: the record's columns cannot be read from the file, as the grid refuses such
        //     cells, so the script says so rather than reading blanks and noting that the column changed. Unedited, a save has nothing
        //     to merge and copies the workbook as opened, with its saved results.
        let formulaFixture=URL(fileURLWithPath:FileManager.default.currentDirectoryPath).appendingPathComponent("Tests/Fixtures/Excel/formula-column.xlsx")
        let formulas=output.appendingPathComponent("formulas.xlsx"); try? FileManager.default.removeItem(at:formulas); try FileManager.default.copyItem(at:formulaFixture,to:formulas)
        let formulasPath=formulas.resolvingSymlinksInPath().path
        v.openExcelURL(formulas)
        try await wait("the formula workbook", timeout:60) { v.documents.contains{$0.kind=="grid" && $0.workbookName=="formulas.xlsx" && $0.pendingWorkbook==nil && $0.workbookSourceURL != nil} }
        let formulaGrid=v.documents.last{$0.kind=="grid" && $0.workbookName=="formulas.xlsx"}!
        try await wait("the formula grid") { (try? await js(formulaGrid,"({ok:!!window.statsDirectGrid&&statsDirectGrid.tutorInfo().sheets[0].lastDataRow===2601})"))?["ok"] as? Bool == true }
        // (StatsDirect works the formulas out before an analysis may take their results.)
        var formulaCells:[String:Any]=[:]
        try await wait("the results of the formula grid") {
            formulaCells=try await js(formulaGrid,"statsDirectGrid.columnValues({columns:[1],first:2,last:3})")
            return formulaCells["uncached"] as? Int==0
        }
        let formulaValues=(formulaCells["columns"] as? [[String:Any]])?.first?["values"] as? [Any] ?? []
        try check(formulaValues.map{"\($0)"}==["200","216.82941969615794"] && formulaCells["uncached"] as? Int==0,"the formula column's saved results: \(formulaCells)")
        let countBefore=report.reportEntries?.count ?? 0
        let formulaForm=try await runForm(formulaGrid,operation:"TPaired",columns:[0,1],rows:(2,2601)); defer { v.remove(formulaForm) }
        try await wait("the formula run's result") { (report.reportEntries?.count ?? 0)>countBefore }
        let formulaEntry=report.reportEntries!.last!, rf=try record(formulaEntry), formulaInput=(rf["inputs"] as? [[String:Any]])?.first ?? [:]
        try check(rf["data"]==nil && formulaInput["path"] as? String==formulasPath && formulaInput["file"] as? String=="formulas.xlsx","the formula run's record points at the file: \(formulaInput)")
        r=try await continueInR(report,id:formulaEntry.id)
        try check(r.text.contains("# Data: \"formulas.xlsx\", sheet \"Sheet1\", read on ") && !r.text.contains("# NOTE:") && r.text.contains("   # y, column 2, rows 1 to 2601\n") && r.status=="R script of the analysis opened","the formula run read back from the open grid: \(headLines(r.text)) · \(r.status)")
        let sizeBefore=(try? FileManager.default.attributesOfItem(atPath:formulasPath)[.size] as? Int) ?? 0
        let opened=try Data(contentsOf:formulas)
        v.saveExcel(formulaGrid,to:formulas)   // saveExcel(_:to:) marks the grid busy before it returns
        try await wait("the unedited save of the formula workbook", timeout:60) { !formulaGrid.fileBusy }
        try check(formulaGrid.workbookSourceURL?.path==formulasPath && (try? Data(contentsOf:formulas))==opened,"an unedited save in place copies the workbook as opened, with its saved results")
        _=try await js(formulaGrid,"({ok:(statsDirectGrid.setCellText({col:3,row:0,text:'checked'}),true)})")   // D1, outside the run's columns
        v.saveExcel(formulaGrid,to:formulas)
        try await wait("the save of the formula workbook", timeout:60) { !formulaGrid.fileBusy }
        let sizeAfter=(try? FileManager.default.attributesOfItem(atPath:formulasPath)[.size] as? Int) ?? 0
        try check(formulaGrid.workbookSourceURL?.path==formulasPath && sizeAfter>0 && sizeAfter != sizeBefore,"the edited workbook was saved in place through the streaming patcher: \(sizeBefore) → \(sizeAfter) bytes")
        v.remove(formulaGrid)
        r=try await continueInR(report,id:formulaEntry.id)
        try check(r.text.contains("# Data: \"formulas.xlsx\", sheet \"Sheet1\" could not be read (the workbook holds formula cells whose results are not saved): put the values in by hand.") && !r.text.contains("# NOTE:") && r.text.contains("after <- NULL   # y, column 2, rows 1 to 2601: not read, see above") && r.status=="R script opened, but its data could not be read from the workbook: see the head of the script","the formula workbook after its streaming save: \(headLines(r.text)) · \(r.status)")
        print("PASS: a closed workbook whose formula cells lost their saved results is reported as unreadable, as the grid refuses such cells, with no NOTE of a change");fflush(stdout)
        // 11. Which R label a reopened follow-on gets is its record's to say, not its operation's, as on Windows (ReportView asks
        //     RRecipes.Find(record)): a follow-on whose recipe is its parent's has one only while its record names the analysis it
        //     continued, or its settings identify that analysis. The saved file does not carry the label, so a report that holds four
        //     such follow-ons as recipes (records of real runs, two with that name taken out as an earlier version saved them) is saved
        //     and reopened: the principal component scores without the name come back as data and settings, with the writer's reason
        //     at the head of their script, and the regression ANOVA without it keeps the recipe its settings identify.
        let scoresRecord=#"{"version":1,"operation":"PCRScores","rootOperation":"PCRCovariance","title":"Principal component scores","run":"2026-11-09T20:34:22.9751340\u002B00:00","inputs":[{"name":"data","prompt":"","inherited":true,"kind":"entered","columns":[{"title":"First","values":[1,2,4,3,5,7,6,8]},{"title":"Second","values":[3,1,4,6,5,8,7,9]},{"title":"Third","values":[2,3,1,4,6,5,8,7]}]}],"parameters":{"ci":0.95,"correctForReversal":false},"values":{}}"#
        let anovaRecord=#"{"version":1,"operation":"Ranv","rootOperation":"SimpleLinearRegression","title":"Analysis of variance from regression","run":"2026-11-09T20:34:23.0202390\u002B00:00","inputs":[{"name":"y","prompt":"","inherited":true,"kind":"entered","columns":[{"title":"Selected Y","values":[3,4,5,7,9,11]}]},{"name":"x","prompt":"","inherited":true,"kind":"entered","columns":[{"title":"Selected X","values":[1,2,3,4,5,6]}]}],"parameters":{"gamma":0.95},"values":{"reg_sum":46.41428571428571,"reg_df":"1","reg_mean":46.41428571428571,"res_sum":1.085714285714289,"res_df":4,"res_mean":0.27142857142857224,"tot_sum":47.5,"tot_df":5,"f":170.9999999999995,"p":0.0001974305681318189,"r":0.9771428571428571,"mse":0.5209880722517285}}"#
        func unnamed(_ text:String,_ parent:String) throws -> String {
            let cut=text.replacingOccurrences(of:"\"rootOperation\":\"\(parent)\",",with:"")
            try check(cut != text && !cut.contains("rootOperation") && RunRecordR.validated(text)==text && RunRecordR.validated(cut)==cut,"the follow-on record continuing \(parent) validates with and without that name")
            return cut
        }
        let followOns:[(title:String,operation:String,record:String,recipe:Bool)]=[
            ("Scores, analysis named","PCRScores",scoresRecord,true),("Scores, analysis not named","PCRScores",try unnamed(scoresRecord,"PCRCovariance"),false),
            ("ANOVA, analysis not named","Ranv",try unnamed(anovaRecord,"SimpleLinearRegression"),true),("ANOVA, analysis named","Ranv",anovaRecord,true)]
        let followOnReport=v.makeReport()
        followOnReport.reportEntries=followOns.map{ReportEntry(id:UUID().uuidString,title:$0.title,operation:$0.operation,body:"<p>\($0.title)</p>",record:$0.record,recipe:true)}
        followOnReport.reportRevision += 1; v.renderReport(followOnReport); try await settled(followOnReport)
        let followOnFile=output.appendingPathComponent("follow-on-records.html")
        try await v.reportExportData(followOnReport,format:.html).write(to:followOnFile)
        let followOnBlock=try String(contentsOf:followOnFile,encoding:.utf8).components(separatedBy:"<script type=\"application/json\" id=\"statsdirect-report-data\">").last!.components(separatedBy:"</script>")[0]
        let followOnSaved=((try? JSONSerialization.jsonObject(with:Data(followOnBlock.utf8))) as? [String:Any])?["entries"] as? [[String:Any]] ?? []
        try check(followOnSaved.count==4 && followOnSaved.allSatisfy{$0["recipe"]==nil && $0["record"] is [String:Any]} && followOns.allSatisfy{followOnBlock.contains($0.record)},"the saved report carries each follow-on's record as written and nothing of its label: \(followOnSaved.map{$0.keys.sorted()})")
        let followOnReopened=try await v.importReport(followOnFile); try await settled(followOnReopened)
        let followOnBack=followOnReopened.reportEntries ?? []
        try check(followOnBack.map(\.record)==followOns.map{Optional($0.record)} && followOnBack.map(\.operation)==followOns.map(\.operation) && followOnBack.map(\.title)==followOns.map(\.title),"the follow-ons reopen with their records as saved: \(followOnBack.map{($0.title,$0.operation,$0.record?.count ?? -1)})")
        try check(followOnBack.map(\.recipe)==followOns.map(\.recipe),"the reopened follow-ons' recipe flags follow their records: \(followOnBack.map(\.recipe))")
        let followOnR=try await followOnReopened.web.evaluateJavaScript("[...document.querySelectorAll('.report-entry')].map(e=>e.dataset.r||'')") as? [String] ?? []
        try check(followOnR==followOns.map{$0.recipe ? "recipe" : "data"},"data-r of the reopened follow-ons: \(followOnR)")
        v.tabs.selectTabViewItem(followOnReopened.item)
        for (i,entry) in followOnBack.enumerated() {
            let label=followOns[i].recipe ? "Continue in R" : "Open Data and Settings in R", other=followOns[i].recipe ? "Open Data and Settings in R" : "Continue in R"
            followOnReopened.reportContext=["inReport":true,"resultId":entry.id,"r":followOnR[i]]; let followOnMenu=NSMenu(); v.extendReportMenu(followOnMenu,for:followOnReopened)
            try check(followOnMenu.items.contains{$0.title==label} && !followOnMenu.items.contains{$0.title==other},"the context menu of \(entry.title): \(followOnMenu.items.map(\.title))")
            _=try await followOnReopened.web.evaluateJavaScript("getSelection().selectAllChildren(document.getElementById(\(v.jsString("result-"+entry.id))))")
            try await wait("the toolbar's R action for \(entry.title): \(label)") {
                (try? await js(followOnReopened,"(()=>{const b=document.querySelector('[data-command=continueInR]');return {ok:!!b&&!b.disabled&&b.title.startsWith(\(v.jsString(label+":")))&&b.dataset.target===\(v.jsString(entry.id))};})()"))?["ok"] as? Bool == true
            }
        }
        r=try await continueInR(followOnReopened,id:followOnBack[0].id)
        try check(r.text.hasPrefix("# Principal component scores, from StatsDirect, ") && r.text.contains("\n# Principal components and scale reliability, as the help shows them in R.\n") && r.text.contains("prcomp(") && !r.text.contains("does not identify its original analysis") && r.status=="R script of the analysis opened","Continue in R on the reopened scores that name their analysis: \(headLines(r.text)) · \(r.status)")
        r=try await continueInR(followOnReopened,id:followOnBack[1].id)
        try check(r.text.hasPrefix("# Principal component scores, from StatsDirect, ") && r.text.contains("\n# The saved result does not identify its original analysis. Rerun that analysis to reproduce this follow-on in R.\n") && r.text.contains("first <- c(1, 2, 4, 3, 5, 7, 6, 8)   # First\n") && !r.text.contains("prcomp(") && r.text.hasSuffix("# Add your analysis here.\n") && r.status=="R script with the data and settings opened","the reopened scores that name no analysis open as data and settings: \(headLines(r.text)) · \(r.status)")
        let anovaUnnamed=try await continueInR(followOnReopened,id:followOnBack[2].id)
        r=try await continueInR(followOnReopened,id:followOnBack[3].id)
        try check(r.text.hasPrefix("# Analysis of variance from regression, from StatsDirect, ") && r.text.contains("fit <- lm(y ~ x)\n") && r.status=="R script of the analysis opened" && anovaUnnamed.text==r.text && anovaUnnamed.status==r.status,"the reopened regression ANOVA continues in R the same with or without the name of its analysis: \(headLines(anovaUnnamed.text)) · \(anovaUnnamed.status) · \(headLines(r.text)) · \(r.status)")
        v.remove(followOnReopened); v.remove(followOnReport); v.activeReportID=report.id
        print("PASS: reopened follow-ons take their R label from the record, as the Windows report does: principal component scores saved without the analysis they continued reopen as data and settings, with the writer's reason at the head of their script, and the regression ANOVA keeps the recipe its settings identify");fflush(stdout)
        // 12. The same rule over every follow-on the shared manifest routes by its parent, and through both ways a saved result comes
        //     back, the saved report and the notebook: Codex's routing fixtures (Tests/report-recipe-routing-checks.swift).
        try await recipeRouting(v, output: output); v.activeReportID=report.id

        // A result too large to embed its values must keep both physical row spans when saved and reopened.
        let sliceReport=v.makeReport()
        v.newWorksheet()
        let sliceGrid=v.documents.last{$0.kind=="grid"}!
        try await wait("the separate-range worksheet") { (try? await js(sliceGrid,"({ok:!!window.statsDirectGrid})"))?["ok"] as? Bool == true }
        _=try await asyncJS(sliceGrid,"""
            await statsDirectGrid.loadWorkbook({name:'Separate ranges',sheets:[{name:'Sheet1',columns:1,rows:11600,headerRow:false,cells:[
              ...Array.from({length:2600},(_,i)=>({col:0,row:i,text:String(100+i),kind:'number'})),
              {col:0,row:5000,text:'999999',kind:'number'},
              ...Array.from({length:2600},(_,i)=>({col:0,row:9000+i,text:String(100+i-(i%2===0?1:3)),kind:'number'}))
            ]}]});return true;
            """)
        try await wait("both spans in the worksheet") { (try? await js(sliceGrid,"({ok:statsDirectGrid.tutorInfo().sheets[0].lastDataRow===11600})"))?["ok"] as? Bool == true }
        let sliceWorkbook=output.appendingPathComponent("separate-ranges.xlsx")
        v.saveExcel(sliceGrid,to:sliceWorkbook)
        try await wait("the saved separate-range workbook", timeout:60) { !sliceGrid.fileBusy && sliceGrid.workbookSourceURL==sliceWorkbook.resolvingSymlinksInPath() }
        // Select the bottom span first to catch accidental sorting by row and grouping by column.
        _=try await js(sliceGrid,"({ok:(statsDirectGrid.selectCells({x:0,y:0,width:1,height:2600,stack:[{x:0,y:9000,width:1,height:2600}]}),true)})")
        try await wait("both selected spans") { (try? await js(sliceGrid,"({ok:statsDirectGrid.analysisSource().slices?.length===2})"))?["ok"] as? Bool == true }
        let sliceForm=try await runForm(sliceGrid,operation:"TPaired")
        v.remove(sliceForm)
        try await wait("the separate-range result") { sliceReport.reportEntries?.count==1 }
        let sliceEntry=sliceReport.reportEntries!.first!, sliceRecord=try record(sliceEntry)
        let sliceInput=(sliceRecord["inputs"] as? [[String:Any]])?.first
        let slicePointers=sliceInput?["columns"] as? [[String:Any]] ?? []
        try check(sliceRecord["data"]==nil && sliceInput?["path"] as? String==sliceWorkbook.resolvingSymlinksInPath().path
                  && slicePointers.compactMap{$0["column"] as? Int}==[1,1]
                  && slicePointers.compactMap{$0["rows"] as? [Int]}==[[9001,11600],[1,2600]],
                  "the large separate-range result must store ordered pointers and no embedded values: \(slicePointers)")
        let sliceFile=output.appendingPathComponent("separate-ranges.html")
        try await settled(sliceReport)
        try await v.reportExportData(sliceReport,format:.html).write(to:sliceFile)
        v.remove(sliceReport);v.remove(sliceGrid)
        let sliceReopened=try await v.importReport(sliceFile)
        try check(sliceReopened.reportEntries?.first?.record==sliceEntry.record && sliceReopened.reportEntries?.first?.recipe==true,
                  "the reopened report retains the large result's ordered record and R recipe")
        let snapshotFiles = { Set((try? FileManager.default.contentsOfDirectory(atPath:store.path))?.filter{$0.hasSuffix(".sdcol")} ?? []) }
        let sliceSnapshots=snapshotFiles()
        let sliceScript=try await continueInR(sliceReopened,id:sliceReopened.reportEntries!.first!.id)
        let upper=(0..<2600).map{String(100+$0)}.joined(separator:", ")
        let lower=(0..<2600).map{String(100+$0-($0.isMultiple(of:2) ? 1 : 3))}.joined(separator:", ")
        try check(sliceScript.text.contains("before <- c(\(lower))") && sliceScript.text.contains("after <- c(\(upper))")
                  && !sliceScript.text.contains("# NOTE:") && !sliceScript.text.contains("could not be read")
                  && sliceScript.status=="R script of the analysis opened" && snapshotFiles()==sliceSnapshots,
                  "the reopened result must read only the exact spans from the closed workbook in saved order: \(headLines(sliceScript.text)) · \(sliceScript.status)")
        print("PASS: a saved and reopened result re-reads both 2,600-row spans of one closed worksheet column, in selection order, and removes its snapshots");fflush(stdout)
        try await settled(sliceReopened)
        let notebookFile=output.appendingPathComponent("closed-separate-ranges.ipynb")
        try await v.writeReportNotebook(sliceReopened,to:notebookFile)
        let notebookBytes=try Data(contentsOf:notebookFile)
        let notebook=try JSONSerialization.jsonObject(with:notebookBytes) as? [String:Any]
        let notebookMetadata=notebook?["metadata"] as? [String:Any]
        let statsdirect=notebookMetadata?["statsdirect"] as? [String:Any]
        let notebookEntries=statsdirect?["entries"] as? [[String:Any]] ?? []
        let datasets=(notebookEntries.first?["datasets"] as? [[String:Any]] ?? [])
            .filter{$0["kind"] as? String=="frame" && $0["name"] as? String=="data"}
        let columns=datasets.first?["columns"] as? [[String:Any]] ?? []
        let resolved=datasets.first?["resolvedPointer"] as? [String:Any]
        let resolvedColumns=resolved?["Columns"] as? [[String:Any]] ?? []
        let upperValues=Array(100..<2700), lowerValues=(0..<2600).map{100+$0-($0.isMultiple(of:2) ? 1 : 3)}
        try check(notebookEntries.count==1 && datasets.count==1 && columns.count==2
                  && columns.compactMap{$0["values"] as? [Int]}==[lowerValues,upperValues]
                  && columns.allSatisfy{$0["verifiedAgainstRun"] as? Bool==true && $0["moved"] as? Bool==false}
                  && resolvedColumns.compactMap{$0["Column"] as? Int}==[1,1]
                  && resolvedColumns.compactMap{$0["FirstRow"] as? Int}==[9001,1]
                  && resolvedColumns.compactMap{$0["LastRow"] as? Int}==[11600,2600]
                  && snapshotFiles()==sliceSnapshots,
                  "the notebook exported only the two verified closed-workbook spans, in acquisition order")
        let notebookCells=notebook?["cells"] as? [[String:Any]] ?? []
        let code=notebookCells.filter{$0["cell_type"] as? String=="code"}.compactMap { cell in
            cell["source"] as? String ?? (cell["source"] as? [String])?.joined()
        }
        try check(!code.isEmpty,"the closed-workbook notebook includes R replay")
        let notebookScript=output.appendingPathComponent("closed-separate-ranges.R")
        try code.joined(separator:"\n\n").write(to:notebookScript,atomically:true,encoding:.utf8)
        let replay=try RInstallProcess.run("/usr/bin/env",["Rscript","--vanilla",notebookScript.path],timeout:60)
        try replay.output.write(to:output.appendingPathComponent("closed-separate-ranges-r.log"),atomically:true,encoding:.utf8)
        try check(replay.status==0 && replay.output.contains("Mean of differences = -2  (n = 2600)")
                  && replay.output.contains("95% CI = -2.038463 to -1.961537"),
                  "the exported R cells reproduce the closed-workbook result: \(replay.output)")
        print("PASS: a notebook exported from the reopened report preserves both verified spans and runs its paired replay in R");fflush(stdout)

        // Change just one selected cell on disk, then test a missing file. Neither can replace the successful export.
        let originalWorkbook=try Data(contentsOf:sliceWorkbook)
        defer { try? originalWorkbook.write(to:sliceWorkbook,options:.atomic) }
        v.openExcelURL(sliceWorkbook)
        try await wait("the separate-range workbook reopened for one edit",timeout:60) {
            v.documents.contains{$0.kind=="grid" && $0.workbookSourceURL?.path==sliceWorkbook.resolvingSymlinksInPath().path && $0.pendingWorkbook==nil}
        }
        guard let changedGrid=v.documents.last(where:{$0.workbookSourceURL?.path==sliceWorkbook.resolvingSymlinksInPath().path}) else {
            throw NSError(domain:"ReportExportTests",code:1,userInfo:[NSLocalizedDescriptionKey:"the separate-range workbook could not be reopened"])
        }
        try await wait("the reopened worksheet values") {
            (try? await js(changedGrid,"({ok:statsDirectGrid.columnValues({columns:[0],first:9001,last:9001}).columns[0].values[0]==='99'})"))?["ok"] as? Bool==true
        }
        _=try await js(changedGrid,"({ok:(statsDirectGrid.setCellText({col:0,row:9000,text:'333333'}),true)})")
        try await wait("the selected cell changed") {
            (try? await js(changedGrid,"({ok:statsDirectGrid.columnValues({columns:[0],first:9001,last:9001}).columns[0].values[0]==='333333'})"))?["ok"] as? Bool==true && changedGrid.gridDirty
        }
        v.saveExcel(changedGrid,to:sliceWorkbook)
        try await wait("the edited workbook saved",timeout:60) { !changedGrid.fileBusy && !changedGrid.gridDirty }
        v.remove(changedGrid)
        func refusesNotebook(_ reason:String) async throws {
            var failure=""
            do { try await v.writeReportNotebook(sliceReopened,to:notebookFile) }
            catch { failure=error.localizedDescription }
            try check(failure.contains(reason) && (try Data(contentsOf:notebookFile))==notebookBytes && snapshotFiles()==sliceSnapshots,
                      "a notebook replacement must refuse \(reason), preserving the prior export and cleaning up: \(failure)")
        }
        try await refusesNotebook("differs from the values used by the original analysis")
        try FileManager.default.removeItem(at:sliceWorkbook)
        try await refusesNotebook("is not open and was not found")
        print("PASS: one changed span or a missing closed workbook refuses notebook replacement and cleans up snapshots");fflush(stdout)
        v.remove(sliceReopened); v.activeReportID=report.id
    }
}
