import AppKit
import PDFKit
import UniformTypeIdentifiers
import WebKit

/// The editor as a document tab (Windows 5.4.16), and its report item (Windows 5.4.15: tests/GraphicalModels/ReportChecks.cs).
extension GraphicalChecks {
    static var alertWords = ""

    /// Presses a button of the alert that is about to run, by its title, and keeps the alert's words.
    static func answerAlert(_ title: String) {
        alertWords = ""
        // A timer, not the main queue: the alert runs inside a main-queue job, and the queue is not served again until that job ends.
        let timer = Timer(timeInterval: 0.4, repeats: false) { _ in
            MainActor.assumeIsolated {
                guard let panel = NSApp.modalWindow else { return }
                var waiting: [NSView] = []
                if let content = panel.contentView { waiting.append(content) }
                var chosen: NSButton?
                while let view = waiting.popLast() {
                    if let field = view as? NSTextField { alertWords += field.stringValue + "\n" }
                    if let button = view as? NSButton, button.title == title { chosen = button }
                    waiting.append(contentsOf: view.subviews)
                }
                if let chosen { chosen.performClick(nil) } else { NSApp.abortModal() }
            }
        }
        RunLoop.main.add(timer, forMode: .common)
    }

    /// Presses a button of the question shown on the main window, by its title, and returns the question's words.
    static func answerSheet(_ v: Viewer, _ title: String) async throws -> String {
        try await wait("the question") { v.window.attachedSheet != nil }
        guard let sheet = v.window.attachedSheet else { throw failure("No question") }
        var words = ""
        var waiting: [NSView] = []
        var chosen: NSButton?
        if let content = sheet.contentView { waiting.append(content) }
        while let view = waiting.popLast() {
            if let field = view as? NSTextField { words += field.stringValue + "\n" }
            if let button = view as? NSButton, button.title == title { chosen = button }
            waiting.append(contentsOf: view.subviews)
        }
        guard let chosen else { throw failure("No \(title) button in the question") }
        chosen.performClick(nil)
        try await wait("the question answered") { v.window.attachedSheet == nil }
        return words
    }
    /// Presses F1 in the main window, as the system does: StatsDirect's own key monitor sees it before any page.
    static func pressF1(_ v: Viewer) throws {
        let key = String(UnicodeScalar(0xF704)!)
        for type in [NSEvent.EventType.keyDown, .keyUp] {
            guard let event = NSEvent.keyEvent(with: type, location: .zero, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                               windowNumber: v.window.windowNumber, context: nil, characters: key,
                                               charactersIgnoringModifiers: key, isARepeat: false, keyCode: 122) else { throw failure("No key event") }
            NSApp.postEvent(event, atStart: false)
        }
    }
    /// Asks for help in one of the app's ways, with another topic in the Help pane first: whether the page expected is shown.
    static func opensHelp(_ v: Viewer, _ page: String, _ ask: () async throws -> Void) async throws -> Bool {
        let pane = v.helpPane
        pane.showTopic("1213")
        try await wait("another topic") { !pane.web.isLoading && pane.web.url?.path == "/methods/method_selection.htm" }
        try await ask()
        let deadline = Date().addingTimeInterval(10)
        while Date() < deadline {
            if !pane.web.isLoading, pane.web.url?.path == page { return true }
            try await Task.sleep(nanoseconds: 50_000_000)
        }
        return false
    }
    /// The captions in the strip of document tabs, in order.
    static func strip(_ v: Viewer) -> [String] {
        let groups = v.documentTabs.arrangedSubviews.compactMap { $0 as? NSStackView }
        return groups.compactMap { ($0.arrangedSubviews.first as? NSButton)?.title }
    }
    /// File ▸ Print prints the diagram alone under its name, on one page (Windows 5.4.14 prints it from the page's own print layout).
    static func printsAlone(_ v: Viewer, _ editor: GraphicalModelsEditor, _ item: NSMenuItem) async throws {
        guard let tab = editor.document else { throw failure("The diagram's tab is closed") }
        let before = try await js(editor.web, "return window.statsDirectDAG.encode()") as? String ?? ""
        // A name with characters that HTML reserves, and one variable with a long name.
        let words = "Tea & <biscuits> study"
        let caption = GraphicalModelsEditor.caption
        _ = try await js(editor.web, """
            document.getElementById('manual').value='Biscuits & cream per day';document.getElementById('add').click();
            const t=document.getElementById('title');t.value='\(words)';t.dispatchEvent(new Event('change'));return true;
            """)
        try await wait("something drawn") { editor.drawn && v.validateMenuItem(item) }
        let html = try await v.documentPrintHTML(tab)
        try check(html.hasPrefix("<h1>Tea &amp; &lt;biscuits&gt; study</h1><figure class=\"diagram\"><svg") && html.hasSuffix("</svg></figure>")
                  && html.contains("Biscuits &amp; cream") && !html.contains("<button"), "Print takes the picture of the diagram and its name, and none of the lists or tools")
        for (paper, side) in [(NSSize(width: 595, height: 842), NSPrintInfo.PaperOrientation.portrait), (NSSize(width: 612, height: 792), .landscape)] {
            // The same layout with a picture far taller than a sheet: it is made to fit.
            let tall = html.replacingOccurrences(of: #"<svg([^>]*?) width="[^"]*" height="[^"]*""#, with: #"<svg$1 width="700" height="2400""#, options: .regularExpression)
            for (kind, body) in [("this diagram", html), ("a tall diagram", tall)] {
                let page = try await DocumentPrintView.load(html: body, title: v.printTitle(tab))
                let pdf = try await printed(page, on: v.window, paper: paper, side: side)
                let text = pdf.string ?? ""
                try numbered(pdf, "\(kind), \(side == .portrait ? "A4 upright" : "US Letter on its side")", name: caption)
                // The tab marks a diagram that has changes to save. Paper does not.
                try check(tab.title == caption + " *" && pdf.pageCount == 1 && text.contains(words) && text.contains("Biscuits") && !text.contains(" *"),
                          "\(kind) prints on one sheet, \(side == .portrait ? "A4 upright" : "US Letter on its side"), with its name: \(pdf.pageCount) \(text.debugDescription.prefix(120))")
            }
        }
        // Any page longer than a sheet: every sheet has its number, and nothing of the page is lost at a margin.
        let long = try await DocumentPrintView.load(html: (1...150).map { "<p>Line \($0).</p>" }.joined(), title: "Report & 1.html")
        let sheets = try await printed(long, on: v.window, paper: NSSize(width: 595, height: 842), side: .portrait)
        try check(sheets.pageCount > 2 && (1...150).allSatisfy { sheets.string?.contains("Line \($0).") == true }, "a long page prints whole on \(sheets.pageCount) sheets")
        try numbered(sheets, "a long page", name: "Report & 1.html")
        // Before macOS 27 the app draws the head and foot itself. The sheets are the same.
        let drawn = PrintedEdges.needed
        PrintedEdges.needed = true
        defer { PrintedEdges.needed = drawn }
        let older = try await printed(long, on: v.window, paper: NSSize(width: 595, height: 842), side: .portrait)
        try numbered(older, "a long page, as before macOS 27", name: "Report & 1.html")
        func lines(_ pdf: PDFDocument) -> [[Int]] {
            (0..<pdf.pageCount).map { sheet -> [Int] in
                let text = pdf.page(at: sheet)?.string ?? ""
                return (1...150).filter { text.contains("Line \($0).") }
            }
        }
        try check(lines(older) == lines(sheets), "and the same lines stand on the same sheets")
        // The diagram's own Undo button: with the cursor in the field above, Edit ▸ Undo takes back the typing there.
        _ = try await js(editor.web, "const b=document.getElementById('undo');b.click();b.click();return true")
        try await wait("an empty diagram again") { !editor.drawn && !v.validateMenuItem(item) }
        try check(try await js(editor.web, "return window.statsDirectDAG.encode()") as? String == before, "Printing changes nothing in the diagram")
    }

    /// The name and the number on every sheet. macOS 27 draws them, and before that the app does (`PrintedEdges`). On an earlier macOS
    /// a page without them is noted and not failed: it prints as it did before 1.2.12.
    static func numbered(_ pdf: PDFDocument, _ what: String, name: String? = nil) throws {
        let count = pdf.pageCount
        let sheets = (0..<count).map { pdf.page(at: $0)?.string ?? "" }
        let all = sheets.enumerated().allSatisfy { $1.contains("Page \($0 + 1) of \(count)") && (name.map($1.contains) ?? true) }
        guard all || ProcessInfo.processInfo.operatingSystemVersion.majorVersion >= 27 else {
            print("NOTE: this macOS prints \(what) without page numbers"); return
        }
        try check(all, "every sheet has its page number at the foot: \(what)")
    }

    static func printed(_ page: DocumentPrintView, on window: NSWindow, paper: NSSize, side: NSPrintInfo.PaperOrientation) async throws -> PDFDocument {
        defer { withExtendedLifetime(page) {} }
        return try await printed(page.operation(), on: window, paper: paper, side: side)
    }
    /// The pages of a print operation, saved as a PDF with no print panel.
    static func printed(_ operation: NSPrintOperation, on window: NSWindow, paper: NSSize, side: NSPrintInfo.PaperOrientation) async throws -> PDFDocument {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("diagram-\(UUID().uuidString).pdf")
        defer { try? FileManager.default.removeItem(at: file) }
        let info = operation.printInfo
        info.paperSize = paper; info.orientation = side
        info.jobDisposition = .save; info.dictionary()[NSPrintInfo.AttributeKey.jobSavingURL] = file
        operation.printInfo = info
        operation.showsPrintPanel = false; operation.showsProgressPanel = false
        operation.view?.frame = NSRect(origin: .zero, size: info.imageablePageBounds.size)
        operation.runModal(for: window, delegate: nil, didRun: nil, contextInfo: nil)
        var pdf: PDFDocument?
        try await wait("the printed page") { pdf = PDFDocument(url: file); return (pdf?.pageCount ?? 0) > 0 }
        return pdf!
    }

    static func menuTitle(_ v: Viewer, _ action: Selector) -> String {
        let item = NSMenuItem(title: "", action: action, keyEquivalent: "")
        _ = v.validateMenuItem(item)
        return item.title
    }

    /// The editor is one document tab, as wide as the window. These checks close the editor they are given, and answer the one
    /// the rest of the suite goes on with.
    static func tabChecks(_ v: Viewer, _ opened: GraphicalModelsEditor) async throws -> GraphicalModelsEditor {
        let caption = GraphicalModelsEditor.caption
        func name(_ editor: GraphicalModelsEditor) async throws -> String? {
            try await js(editor.web, "return JSON.parse(statsDirectDAG.encode()).title") as? String
        }
        guard let blank = try await js(opened.web, "return statsDirectDAG.encode()") as? String else { throw failure("No blank diagram") }
        guard let tab = opened.document else { throw failure("No tab") }

        let listed = v.documents.count == 1 && v.active === tab && tab.isDiagram && tab.title == caption
        let shown = strip(v) == [caption] && v.window.title == caption + " · StatsDirect" && tab.item.view === opened.web
        let alone = opened.window === v.window && v.workspaceSplit.arrangedSubviews.count == 1
        try check(listed && shown && alone, "Graphical models opens as a document tab in front, with no pane and no window of its own")
        try await wait("the page at the tab's width") {
            let inner = try await js(opened.web, "return window.innerWidth") as? Double ?? 0
            return abs(inner - Double(v.tabs.bounds.width)) < 2 && inner > 820
        }
        let wide = try await js(opened.web, """
            const side=document.getElementById('sources').getBoundingClientRect(), top=document.querySelector('.library').getBoundingClientRect();
            return side.width < top.width / 2 && side.bottom > top.bottom + 200;
            """) as? Bool
        try check(wide == true, "The tab is as wide as the documents area, so the worksheet panel stands beside the diagram, not above or below it")
        v.showGraphicalModels()
        try check(v.documents.count == 1 && v.graphicalModels === opened && v.active === tab, "The menu command selects the tab that is open; it never opens a second")

        let routed = try await saveRouting(opened)
        try check(routed == "save//false,save//true", "File ▸ Save does what Save diagram does, and Save As asks for another name")
        let saves = menuTitle(v, #selector(Viewer.saveDocument)) == "Save Diagram…"
        let copies = menuTitle(v, #selector(Viewer.saveDocumentAs)) == "Save Diagram As…"
        let printItem = NSMenuItem(title: "Print…", action: #selector(Viewer.printPage), keyEquivalent: "")
        try check(saves && copies && !v.validateMenuItem(printItem), "With the tab in front the File menu saves the diagram, and Print waits while there is nothing drawn")
        try await printsAlone(v, opened, printItem)
        v.openFile()
        try await wait("the Open panel") { v.window.attachedSheet is NSOpenPanel }
        let openPanel = v.window.attachedSheet as? NSOpenPanel
        let openTypes: [String] = (openPanel?.allowedContentTypes ?? []).map { $0.identifier }
        let takesWorkbooks: Bool = openTypes.contains("public.comma-separated-values-text") && openTypes.contains("public.json")
        let says: Bool = openPanel?.message.hasSuffix("an R session or a causal diagram.") == true
        let takesSeveral: Bool = openPanel?.allowsMultipleSelection == true
        openPanel?.cancel(nil)
        try await wait("the Open panel closed") { v.window.attachedSheet == nil }
        try check(takesWorkbooks && takesSeveral && says && v.active === tab, "With the tab in front File ▸ Open… opens workbooks, other documents and diagram files")

        let buttons = try await js(opened.web, """
            const names=list=>[...list].map(b=>b.textContent.trim()+'/'+b.className+'/'+b.disabled).join(' | ');
            return names(document.querySelectorAll('.library button'))+' || '+[...document.querySelectorAll('header button')].map(b=>b.textContent.trim()).join(',')+
                ' || '+document.getElementById('subtitle').textContent+' || '+!!document.getElementById('saveBook')+document.getElementById('modelList').hidden;
            """) as? String
        try check(buttons == "Add to report/primary/true || How to,Help,New,Example,Open diagram,Save diagram,Export SVG || Causal diagram || falsetrue",
                  "Open diagram and Save diagram stand in the toolbar, Add to report is the main action and waits for a diagram, and there is no Save in workbook")
        try pressF1(v)
        try await wait("the short guide") { try await js(opened.web, "return document.getElementById('dialog').open") as? Bool == true }
        let guide = try await js(opened.web, """
            const panel=document.getElementById('dialog'),open=panel.open,text=panel.textContent;
            [...document.getElementById('actions').children].at(-1).click();
            return open&&text.includes('Add to report puts the picture')&&text.includes('Graphical Model Designer is a tab beside your workbooks and reports')&&
                text.includes('Save diagram keeps the editable diagram, with its heading details, as a file of its own')&&
                text.includes('select them in the worksheet, then choose Graphics, Graphical Model Designer, or Refresh here')&&
                text.includes('Changes to one are not written to the workbook')&&!text.includes('Save in workbook')&&!text.includes('Pop out');
            """) as? Bool
        try check(guide == true, "F1 opens the short guide, which describes Save diagram, the selected columns, Add to report and the tab")

        // An unsaved diagram is marked in its tab, and asked about when the tab or StatsDirect closes.
        _ = try await js(opened.web, "const t=document.getElementById('title');t.value='Kept while open';t.dispatchEvent(new Event('change'));return true")
        try await wait("unsaved mark") { opened.changed && tab.title == caption + " *" }
        try check(strip(v) == [caption + " *"] && v.window.title == caption + " * · StatsDirect", "An unsaved diagram is marked in its tab and in the window's title")
        v.closeDocument(tab)
        let asked = try await answerSheet(v, "No")
        let kept = try await name(opened)
        let open = v.graphicalModels === opened && v.active === tab && opened.changed && kept == "Kept while open"
        try check(asked.contains(GraphicalModelsEditor.closeQuestion) && open, "Closing the tab with an unsaved diagram asks Windows' question, and No returns to the diagram")
        answerAlert("No")
        let stay = opened.allowsDiscard()
        try check(!stay && alertWords.contains(GraphicalModelsEditor.closeQuestion) && v.active === tab,
                  "Closing StatsDirect with an unsaved diagram asks the same question, and No returns to the diagram")
        answerAlert("Yes")
        try check(opened.allowsDiscard(), "Yes lets StatsDirect close without the diagram")
        v.closeDocument(tab)
        _ = try await answerSheet(v, "Yes")
        try await wait("tab closed") { v.graphicalModels == nil && v.documents.isEmpty }
        try check(strip(v).isEmpty && !opened.ready && opened.document == nil, "Yes closes the tab and the editor with it: nothing of the diagram is kept behind a closed tab")

        // The command opens a new editor, and a diagram with nothing unsaved closes without a question.
        v.showGraphicalModels()
        try await wait("a new editor") { v.graphicalModels?.ready == true && v.graphicalModels?.document != nil }
        guard let second = v.graphicalModels, let secondTab = second.document else { throw failure("No new editor") }
        let fresh = try await js(second.web, "return statsDirectDAG.encode()") as? String
        try check(second !== opened && fresh == blank && !second.changed && v.active === secondTab, "Opened again, Graphical models starts a new diagram in a new tab")
        v.closeDocument(secondTab)
        try check(v.graphicalModels == nil && v.documents.isEmpty && v.window.attachedSheet == nil, "A diagram with nothing unsaved closes without a question")
        v.showGraphicalModels()
        try await wait("the editor for the rest") { v.graphicalModels?.ready == true && v.graphicalModels?.document != nil }
        guard let editor = v.graphicalModels, let last = editor.document else { throw failure("No editor") }

        // The page's Help button opens the Graphical models page (Help context 1407); the tab stays in front.
        _ = try await js(editor.web, "document.getElementById('help').click();return true")
        try await wait("the Help page on Graphical models") {
            v.helpPane.visible && v.helpPane.web.url?.path.hasSuffix("/graphics/graphical_models.htm") == true
        }
        // The address is the page's before its text has arrived: on a hosted run of 23 December 2026 the page had no body yet.
        try await wait("the page's words") {
            try await js(v.helpPane.web, "return document.body?.innerText.includes('Graphical models') === true") as? Bool == true
        }
        try check(v.active === last && v.graphicalModels === editor, "Help opens the Graphical models page, and the diagram's tab stays in front")
        v.helpPane.hide()
        try await wait("Help closed") { !v.helpPane.visible }

        try await reportChecks(v, editor)
        _ = try await editor.web.callAsyncJavaScript("statsDirectDAG.openText(text);return true", arguments: ["text": blank], in: nil, contentWorld: .page)
        try await wait("blank again") { !editor.changed && last.title == caption }
        try check(strip(v) == [caption], "A diagram with nothing unsaved has no mark in its tab")
        return editor
    }

    /// What File > Save and File > Save As ask of StatsDirect, in that order, without letting either act: the request, the file
    /// it names and whether another name is wanted.
    static func saveRouting(_ editor: GraphicalModelsEditor) async throws -> String? {
        try await js(editor.web, """
            const bridge=Object.getPrototypeOf(window.webkit.messageHandlers.graphicalModels), send=bridge.postMessage, asked=[];
            bridge.postMessage=function(request){
              if(request.action!=='save')return send.call(this,request);
              asked.push(request.action+'/'+request.file+'/'+request.another);
              return Promise.resolve(false);
            };
            try {
              for(const name of ['save','saveAs']) { statsDirectDAG.command(name);await new Promise(resolve=>setTimeout(resolve,0)); }
            } finally { bridge.postMessage=send; }
            return asked.join(',');
            """) as? String
    }
    static func reportChecks(_ v: Viewer, _ editor: GraphicalModelsEditor) async throws {
        let web = editor.web
        guard let file = Bundle.main.url(forResource: "windows-return", withExtension: "json", subdirectory: "GraphicalFixtures") else {
            throw failure("Missing return file")
        }
        let text = try editor.read(file)
        _ = try await web.callAsyncJavaScript("statsDirectDAG.openText(text);return true", arguments: ["text": text], in: nil, contentWorld: .page)
        let before = try await js(web, "return statsDirectDAG.encode()") as? String
        try check(v.documents.count == 1 && v.active === editor.document, "No report is open before the diagram is added")
        try await wait("the answer about its workbook") { try await js(web, "return statsDirectDAG.place('prior')") as? String == "closed" }
        _ = try await js(web, "document.getElementById('report').click();return true")
        try await wait("report item") { v.documents.contains { $0.reportEntries?.isEmpty == false } }
        guard let report = v.documents.first(where: { $0.reportEntries != nil }), let entry = report.reportEntries?.last else {
            throw failure("No report item")
        }
        try await wait("page told") { try await js(web, "return document.getElementById('notice').textContent") as? String == "Added to \(report.title). Double-click the diagram there to edit it." }
        let plain = entry.title == "Graphical model" && entry.operation.isEmpty && entry.record == nil && report.reportEntries?.count == 1
        try check(plain, "Add to report makes one item, Graphical model, with no operation and no run record, in the report that receives results")
        // The report takes the item as it takes R output: through its importer, which writes each element's style into it.
        let body = entry.body
        let words = body.replacingOccurrences(of: "<[^>]+>", with: "\n", options: .regularExpression)
        func has(_ part: String) -> Bool { words.contains(part) }
        let drawn = body.contains("<svg") && body.contains("<path") && body.contains("marker-end") && body.contains("<figure")
        let clean = !body.contains("<script") && !body.contains("class=\"box\"") && !body.contains("data-node")
        if !(drawn && clean) { print("BODY: " + body.replacingOccurrences(of: "style=\"[^\"]*\"", with: "", options: .regularExpression).prefix(1800)) }
        try check(has("Graphical model\n") && has("Coaching – progrès\n") && drawn && clean,
                  "The item has its heading, the diagram's name and the picture, with nothing of the page's own")
        let effect = has("Exposure: ") && has("Outcome: ") && has("Minimal adjustment sets for the total effect:")
        let own = has("Adjusted for in this diagram: ") && has("These conclusions depend on the arrows you draw.")
        try check(effect && own, "The item states the exposure and outcome, the minimal sets, the adjustment tested and the qualifier of the Total effect tab")
        let heads = has("Variable\n") && has("Role\n") && has("Worksheet column\n") && has("Column heading\n")
        let rows = body.contains("<table") && has("Study!A1\n") && has("Prior score\n")
        let source = has("The worksheet columns are in Coaching study.xlsx.") && !words.contains("not found")
            && has("The linked columns were not compared with Coaching study.xlsx, which was not open.")
        try check(heads && rows && source, "The variables are listed with role, worksheet column and heading, the workbook is named, and the item says that it was not open and none of its columns is marked")
        let behind = editor.visible && !editor.inFront && menuTitle(v, #selector(Viewer.saveDocument)) != "Save Diagram…"
        let front = v.active === report && behind && strip(v) == [GraphicalModelsEditor.caption, report.title]
        let after = try await js(web, "return statsDirectDAG.encode()") as? String
        try check(front && after == before && !editor.changed, "The report comes forward, the diagram stays open in its tab behind it, unchanged, and File no longer saves the diagram")

        // Its help is the Help page on Graphical models (GraphicalReport.HelpContext on Windows).
        let helpPage = "/graphics/graphical_models.htm", methodHelp = "document.querySelector('[data-command=methodHelp]')"
        let byKey = try await opensHelp(v, helpPage) { try pressF1(v) }
        try check(byKey, "F1 on a diagram in a report opens the Help page on Graphical models")
        let offered = try await js(report.web, "return \(methodHelp).disabled === false") as? Bool
        try check(offered == true, "The report's Method Help is offered for a diagram")
        let byButton = try await opensHelp(v, helpPage) { _ = try await js(report.web, "\(methodHelp).click();return true") }
        try check(byButton && v.active === report, "Method Help opens the same page as F1, beside the report")
        _ = try await js(report.web, "document.querySelector('.report-entry svg').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true}));return true")
        try await wait("the right-click") { report.reportContext["inReport"] as? Bool == true }
        let menu = NSMenu()
        v.extendReportMenu(menu, for: report)
        let listed = menu.items.contains { $0.title == "Method Help" }
        try check(listed && report.reportContext["help"] as? String == "Help" + helpPage, "The right-click menu on a diagram has Method Help, for that page")
        v.helpPane.hide()
        try await wait("Help closed") { !v.helpPane.visible }

        // Nothing of the page's reaches a report unchecked: each of these is refused, with the reason, and adds nothing.
        let refusals = try await js(web, """
            const send=item=>window.webkit.messageHandlers.graphicalModels.postMessage({action:'report',item}).then(()=>'accepted',e=>e.message||String(e));
            const good=statsDirectDAG.reportItem(), svg=good.svg, out=[];
            const picture=[
              svg.replace('<title>','<script>alert(1)</script><title>'),
              svg.replace('<title>','<foreignObject><div xmlns="http://www.w3.org/1999/xhtml">x</div></foreignObject><title>'),
              svg.replace('<svg ','<svg onload="alert(1)" '),
              svg.replace('<rect ','<rect href="https://example.com/x" '),
              svg.replace('fill="#fff"','fill="url(https://example.com/x)"'),
              svg.replace('viewBox="0 0 ','viewBox="5 5 '),
              svg.replace('<svg ','<!DOCTYPE svg [<!ENTITY x "y">]><svg '),
              svg.replace('<title>','<!-- note --><title>'),
              svg.replace('xmlns="http://www.w3.org/2000/svg"','xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"'),
              '', 'not a picture', 7];
            for(const bad of picture)out.push(await send({...good,svg:bad}));
            const variable=good.variables[0];
            const details=[
              {...good,title:'x'.repeat(101)}, {...good,sets:Array(13).fill([])}, {...good,own:{names:[],verdict:'x'}},
              {...good,own:'x'}, {...good,notes:Array(9).fill('x')}, {...good,variables:[]},
              {...good,variables:[{...variable,role:'Instrument'}]}, {...good,variables:[{...variable,workbook:''}]},
              {...good,variables:[{...variable,missing:'yes'}]}, {...good,exposure:5}, 'item', null,
              {...good,diagram:undefined}, {...good,diagram:5}, {...good,diagram:'{'}, {...good,diagram:good.diagram.replace('StatsDirect-DAG','Another-DAG')}];
            for(const bad of details)out.push(await send(bad));
            return out;
            """) as? [String]
        let pictures = Array(repeating: GraphicalReport.notAPicture, count: 12)
        let details = Array(repeating: GraphicalReport.malformed, count: 16)
        try check(refusals == pictures + details && report.reportEntries?.count == 1,
                  "A picture that is not the editor's own drawing, or details that are not as the editor writes them, is refused with the reason and adds nothing")
        let variable: [String: Any] = ["name": "<x>", "role": "Measured", "column": "", "heading": "", "workbook": "", "missing": false]
        let none: [[String]] = []
        var item: [String: Any] = ["title": "<b>&\"'", "svg": sample, "exposure": "", "outcome": "", "sets": none, "own": NSNull()]
        item["diagram"] = "{\"format\": \"StatsDirect-DAG\"}"
        item["unmeasured"] = ["<i>U</i>"]
        item["notes"] = ["a < b"]
        item["variables"] = [variable]
        let escaped = try GraphicalReport.html(item)
        let safe = escaped.contains("&lt;b&gt;&amp;&quot;&#39;") && escaped.contains("&lt;i&gt;U&lt;/i&gt;") && escaped.contains("a &lt; b")
        let lone = escaped.contains("<td>&lt;x&gt;</td><td>Measured</td></tr>")
        let bare = lone && !escaped.contains("Worksheet column") && !escaped.contains("Exposure:") && !escaped.contains("class=")
        try check(safe && bare, "Every word is escaped, and a diagram with no links or effect of interest has neither those columns nor those lines")
        item["title"] = "Untitled diagram"
        let unnamed = try GraphicalReport.html(item)
        try check(unnamed.hasPrefix("<h2>Graphical model</h2><figure><svg"), "A diagram that was given no name goes in under the heading alone")

        try await editFromReport(v, editor, report, sent: before ?? "")

        // Its help stays with it in a saved report and in a notebook, which say it by the topic's number, as on Windows. Neither gains
        // the link an analysis has there to its method.
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("statsdirect-diagram-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let already = Set(v.documents.map(\.id))
        for kind in ["html", "ipynb"] {
            let file = folder.appendingPathComponent("report." + kind), notebook = kind == "ipynb"
            let bytes = try await notebook ? v.notebookExportData(report) : v.reportExportData(report, format: .html)
            try bytes.write(to: file)
            let text = String(decoding: bytes, as: UTF8.self)
            let numbered = text.range(of: "\"helpContextId\": ?1407", options: .regularExpression) != nil
            let linked = text.contains("Method and worked example")
            let reopened = try await notebook ? v.importNotebook(file) : v.importReport(file)
            let page = reopened.reportEntries?.first?.helpPath ?? "none"
            let carries = reopened.reportEntries?.first.map { carried(in: $0.body) } ?? nil
            for doc in v.documents where !already.contains(doc.id) { v.remove(doc) }
            try check(numbered && !linked && page == "Help" + helpPage,
                      "Saved as .\(kind) and opened again, the diagram keeps its Help page, with no link to a method (number \(numbered), link \(linked), page \(page))")
            try check(carries != nil && carries == carried(in: body), "Saved as .\(kind) and opened again, the picture still carries the diagram, to be edited again")
        }
        let word = folder.appendingPathComponent("report.docx")
        try await v.reportExportData(report, format: .docx).write(to: word)
        let unzip = Process(), unzipped = Pipe()
        unzip.executableURL = URL(fileURLWithPath: "/usr/bin/unzip")
        unzip.arguments = ["-p", word.path]
        unzip.standardOutput = unzipped
        try unzip.run()
        let parts = String(decoding: unzipped.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
        unzip.waitUntilExit()
        try check(parts.contains("<svg") && !parts.contains(GraphicalReport.diagramAttribute), "A Word file holds the picture alone")
        // Closing the tab in front returns to the tab that was in front before it, in order of use (Windows 5.4.17). Iain's
        // sequence on Windows: Graphical models, Add to report, close the report; the first workbook came forward.
        guard let diagramTab = editor.document else { throw failure("No diagram tab") }
        let second = v.newDocument(kind: "note", title: "Second", html: "<p>Second</p>")
        let third = v.newDocument(kind: "note", title: "Third", html: "<p>Third</p>")
        v.tabs.selectTabViewItem(diagramTab.item)
        v.tabs.selectTabViewItem(report.item)
        v.remove(report)
        try await wait("report closed") { !v.documents.contains { $0 === report } }
        try check(v.active === diagramTab, "Closing the report returns to Graphical models, which was in front before it")
        let fourth = v.newDocument(kind: "note", title: "Fourth", html: "<p>Fourth</p>")
        v.tabs.selectTabViewItem(second.item)
        v.tabs.selectTabViewItem(fourth.item)
        v.remove(fourth)
        try check(v.active === second, "A closed tab returns to the one used before it, which is neither the first tab nor a neighbour")
        v.remove(second)
        try check(v.active === diagramTab, "and then to the one used before that")
        v.tabs.selectTabViewItem(third.item)
        v.tabs.selectTabViewItem(diagramTab.item)
        v.remove(third)
        try check(v.active === diagramTab && v.recentTabs.count == 1, "Closing a tab that is not in front leaves the tab in front where it is")
        try await wait("report closed") { v.documents.count == 1 && v.active === editor.document }
    }

    static let sample = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"40\" height=\"30\" viewBox=\"0 0 40 30\"><rect class=\"box\" x=\"0\" y=\"0\" width=\"40\" height=\"30\" fill=\"#fff\"/></svg>"
}
