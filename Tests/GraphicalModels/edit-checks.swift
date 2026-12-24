import AppKit
import WebKit

/// A diagram in a report opens in the Graphical Model Designer again, by a double-click or by Edit Diagram in its menu (Windows 5.4.19:
/// tests/GraphicalModels/ReportChecks.cs and tests/WebReports/DiagramPictures.cs).
extension GraphicalChecks {
    /// The diagram that the first picture of an item carries, as text; nil when none does.
    static func carried(in body: String) -> String? {
        let pattern = "<svg [^>]*\\b" + GraphicalReport.diagramAttribute + "=\"([^\"]*)\""
        guard let expression = try? NSRegularExpression(pattern: pattern) else { return nil }
        let whole = NSRange(location: 0, length: (body as NSString).length)
        guard let found = expression.firstMatch(in: body, range: whole) else { return nil }
        let value = (body as NSString).substring(with: found.range(at: 1))
        return value.replacingOccurrences(of: "&quot;", with: "\"").replacingOccurrences(of: "&amp;", with: "&")
    }
    static func parsed(_ text: String) -> NSDictionary? {
        (try? JSONSerialization.jsonObject(with: Data(text.utf8))) as? NSDictionary
    }
    private static func doubleClick(_ report: Document, _ picture: Int) async throws {
        _ = try await report.web.callAsyncJavaScript("""
            const s=document.querySelectorAll('.report-entry .report-media svg')[picture];s.scrollIntoView({block:'center'});
            const r=s.getBoundingClientRect(),clientX=r.left+r.width/2,clientY=r.top+r.height/2;
            document.elementFromPoint(clientX,clientY).dispatchEvent(new MouseEvent('dblclick',{bubbles:true,cancelable:true,clientX,clientY}));
            return true
            """, arguments: ["picture": picture], in: nil, contentWorld: .page)
    }

    static func editFromReport(_ v: Viewer, _ editor: GraphicalModelsEditor, _ report: Document, sent: String) async throws {
        let web = editor.web
        func note() async throws -> String { try await words(web, "notice") }
        guard let body = report.reportEntries?.first?.body, let copy = carried(in: body) else { throw failure("The picture carries no diagram") }
        try check(parsed(copy) == parsed(sent) && body.components(separatedBy: GraphicalReport.diagramAttribute).count == 2,
                  "The picture in the report carries the diagram that the page sent, once")
        // A name with what a report's sanitizer acts on, and what a JSON string may hold.
        let awkward = "a --> b ]]> </title><b>&amp; url(http://invalid.example/x) \"q\" 'r' \\ / \u{2013} Gr\u{F6}\u{DF}e \u{1F600}\n\t"
        var model = parsed(sent) as? [String: Any] ?? [:]
        model["title"] = awkward
        let text = String(decoding: try JSONSerialization.data(withJSONObject: model, options: .prettyPrinted), as: UTF8.self)
        let line = try GraphicalReport.carried(text)
        let plain = line.unicodeScalars.allSatisfy { $0.value >= 32 && $0.value < 127 && !"<>&'(".unicodeScalars.contains($0) }
        try check(plain && parsed(line) == model as NSDictionary && (try GraphicalReport.carried(line)) == line,
                  "On one line of plain ASCII, without the characters that a sanitizer acts on, and it reads and writes back as it was")
        var item: [String: Any] = ["title": "A", "svg": sample, "diagram": text, "exposure": "", "outcome": "", "sets": [[String]](), "own": NSNull()]
        item["unmeasured"] = [String](); item["notes"] = [String]()
        item["variables"] = [["name": "x", "role": "Measured", "column": "", "heading": "", "workbook": "", "review": false] as [String: Any]]
        let through = try await ReportImporter.convert(html: GraphicalReport.html(item), resources: v.root)["html"] as? String ?? ""
        try check(carried(in: through).flatMap(parsed)?["title"] as? String == awkward, "The report takes such a diagram whole, its name as it was")
        // Of a page's pictures only one with a diagram of the designer keeps the attribute, and only on the picture itself.
        let attribute = " " + GraphicalReport.diagramAttribute + "=\""
        let small = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 20 10\" width=\"20\" height=\"10\""
        let another = "{&quot;format&quot;:&quot;Another-DAG&quot;}", ours = "{&quot;format&quot;:&quot;StatsDirect-DAG&quot;}"
        let others = small + attribute + another + "\"><rect width=\"5\" height=\"5\"/></svg>" + small + attribute + "{not JSON\"><rect width=\"5\" height=\"5\"/></svg>"
            + small + "><g" + attribute + ours + "\"><rect width=\"5\" height=\"5\"/></g></svg><p" + attribute + ours + "\">A paragraph</p>"
        let taken = try await ReportImporter.convert(html: others, resources: v.root)["html"] as? String ?? ""
        try check(taken.components(separatedBy: "<svg").count == 4 && !taken.contains(GraphicalReport.diagramAttribute),
                  "Another format, broken text, and the attribute on another element are removed from a report")

        let revision = report.reportRevision, dirty = report.reportDirty
        func shown(_ what: String, _ said: String) async throws {
            try await wait("the designer in front: " + what) { v.active === editor.document }
            try await wait(what) { try await note() == said }
        }
        // The diagram that is on screen: it stays, with its undo, its file and its checked links.
        try await doubleClick(report, 0)
        try await shown("the same diagram", "This is the diagram in \(report.title).")
        let still = try await js(web, "return !document.getElementById('dialog').open && statsDirectDAG.encode()") as? String
        try check(still == sent && !editor.changed, "A double-click on the diagram that is on screen shows it, without a question")
        // Other work on screen is asked about first.
        try await rename(web, "Changed in the designer")
        try await wait("the change noted") { editor.changed }
        v.tabs.selectTabViewItem(report.item)
        try await doubleClick(report, 0)
        let question = try await answerPage(web, "")
        let kept = try await held(web)
        try check(question.hasPrefix("Discard unsaved changes?") && kept.hasPrefix("Changed in the designer|") && v.active === editor.document,
                  "With other work on screen it asks first, and Cancel keeps that work")
        // Edit Diagram in the report's menu asks the page for the diagram under the pointer, and goes the same way.
        v.tabs.selectTabViewItem(report.item)
        report.reportContext = [:]
        _ = try await js(report.web, "document.querySelector('.report-entry .report-media svg').dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true}));return true")
        try await wait("the right-click") { report.reportContext["diagram"] as? Bool == true }
        let menu = NSMenu()
        v.extendReportMenu(menu, for: report)
        let titles = menu.items.map(\.title)
        guard let at = titles.firstIndex(of: "Edit Diagram") else { throw failure("No Edit Diagram: " + titles.joined(separator: ", ")) }
        try check(Array(titles[(at + 1)...].prefix(3)) == ["Copy Chart", "Save Chart as SVG…", "Save Chart as PNG…"], "A right-click on a diagram offers Edit Diagram, above copying and saving its picture")
        let saved = try await js(report.web, "return await StatsDirectReportEditor.chartImage('svg',1)") as? String ?? ""
        try check(saved.contains("<svg") && !saved.contains(GraphicalReport.diagramAttribute), "Save Chart as SVG writes the picture alone")
        v.reportContextAction(menu.items[at])
        let again = try await answerPage(web, "yes")
        try await shown("the diagram of the report", "Opened the diagram in \(report.title). Add to report adds the changed diagram as a new item. Confirm the column links before relying on them.")
        let now = try await js(web, "return statsDirectDAG.encode()") as? String, state = try await held(web)
        try check(again.hasPrefix("Discard unsaved changes?") && now == sent && state.hasSuffix("||false") && !editor.changed && !editor.hasFile,
                  "Edit Diagram opens it as it was put there, without unsaved changes and without a file of its own")
        // A copy that was damaged outside StatsDirect names the report and the way on, and the diagram on screen stays.
        v.editDiagram("{\"format\":\"StatsDirect-DAG\"}", in: report)
        try await shown("a damaged copy", "The diagram in \(report.title) cannot be edited, because the copy of it in the picture is damaged. Open the diagram's own file if you saved one, or draw it again.")
        let safe = try await js(web, "return statsDirectDAG.encode()") as? String
        try check(safe == sent, "A damaged copy is refused with the way on, and the diagram on screen stays")
        try check(report.reportRevision == revision && report.reportDirty == dirty && report.reportEntries?.count == 1, "The report is unchanged by all of this")

        // A copy within StatsDirect keeps the diagram; other programs get the picture. The clipboard is one of the test's own.
        v.tabs.selectTabViewItem(report.item)
        let clipboard = NSPasteboard.withUniqueName()
        defer { clipboard.releaseGlobally() }
        for whole in [true, false] {
            _ = try await js(report.web, whole ? "StatsDirectReportEditor.selectAll();return true" : """
                const r=document.createRange();r.selectNode(document.querySelector('.report-entry .report-media'));
                getSelection().removeAllRanges();getSelection().addRange(r);return true
                """)
            guard try await v.transferReportClipboard(report, command: "copy", pasteboard: clipboard) else { throw failure("Nothing was copied") }
            var own = "", others = ""
            for type in clipboard.types ?? [] {
                let held = clipboard.data(forType: type).map { String(decoding: $0, as: UTF8.self) } ?? ""
                if type == Viewer.reportFragmentType { own = held } else { others += held }
            }
            try check(own.contains(GraphicalReport.diagramAttribute) && others.contains("<img") && !others.contains(GraphicalReport.diagramAttribute),
                      (whole ? "A copy of the report" : "A copy of the picture alone") + " carries the diagram for StatsDirect's own paste, and not for other programs")
        }
        _ = try await js(report.web, "getSelection().removeAllRanges();return true")

        // The Help says that a copied item can be edited in another report too.
        let open = Set(v.documents.map(\.id)), second = v.makeReport()
        defer { for doc in v.documents where !open.contains(doc.id) { v.remove(doc) } }
        try await wait("a second report") {
            (try? await js(second.web, "return document.readyState==='complete' && !!window.StatsDirectReportEditor && !!document.querySelector('.report-body')")) as? Bool == true
        }
        _ = try await js(second.web, "document.querySelector('.report-body').focus();getSelection().selectAllChildren(document.querySelector('.report-body'));return true")
        guard try await v.transferReportClipboard(second, command: "paste", pasteboard: clipboard) else { throw failure("Nothing was pasted") }
        try await wait("the picture in the second report") { second.reportEntries?.contains { $0.body.contains("<svg") } == true }
        let moved = second.reportEntries?.lazy.compactMap { carried(in: $0.body) }.first
        try check(moved == copy && report.reportEntries?.count == 1, "Pasted into another report, the picture carries the same diagram there")
        try await doubleClick(second, 0)
        try await shown("the diagram of the second report", "This is the diagram in \(second.title).")
        v.tabs.selectTabViewItem(report.item)

        // A report prints from its own tab, with its name, the date and the page number, as the other documents do.
        let pages = try await printed(report.web.pagePrintOperation(title: v.printTitle(report)), on: v.window, paper: NSSize(width: 595, height: 842), side: .portrait)
        try numbered(pages, "a report", name: report.title)
        try check(pages.string?.contains("StatsDirect-DAG") == false, "A printed report shows the picture and not the diagram that it carries")
    }
}
