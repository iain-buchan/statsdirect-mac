import AppKit
import WebKit

/// The editor as a pane, and its report item (Windows 5.4.15: tests/GraphicalModels/PaneChecks.cs and ReportChecks.cs).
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

    static func paneChecks(_ v: Viewer, _ editor: GraphicalModelsPane) async throws {
        let split = v.workspaceSplit, web = editor.web
        let caption = GraphicalModelsPane.caption
        func width() -> CGFloat { editor.view.frame.width }
        func title() async throws -> String? { try await js(web, "return JSON.parse(statsDirectDAG.encode()).title") as? String }
        guard let blank = try await js(web, "return statsDirectDAG.encode()") as? String else { throw failure("No blank diagram") }

        let inSplit = editor.view.superview === split
        let noWindow = editor.floatingWindow == nil && editor.window === v.window
        try check(editor.docked && inSplit && noWindow, "Graphical models opens as a pane docked beside the documents, with no window of its own")
        let alone = try await saveRouting(editor)
        try check(alone == "save,save", "With no workbook to take the diagram, Save and Save As both keep a JSON copy")
        let whole = split.bounds.width, bar = split.dividerThickness
        let wanted = max(whole / 2, GraphicalModelsPane.dockWidth)
        let expected = min(wanted, whole - 320 - bar)
        try check(abs(width() - expected) < 1.5, "The docked pane opens at the larger of half the window and 860, and leaves the documents their least width")
        let headed = editor.heading.stringValue == caption && editor.helpButton.title == "Help"
        let controls = editor.modeButton.title == "Pop out" && editor.closeButton.accessibilityLabel() == "Close Graphical models"
        try check(headed && controls, "The pane is headed Graphical models, with Help, Pop out and Close")

        let buttons = try await js(web, """
            return [...document.querySelectorAll('.library button')].map(b=>b.textContent.trim()+'/'+b.className+'/'+b.disabled).join(' | ');
            """) as? String
        try check(buttons == "Add to report//true | Save in workbook/primary/true",
                  "Add to report stands before Save in workbook, the main action, and both wait for a diagram")
        let guide = try await js(web, """
            window.dispatchEvent(new KeyboardEvent('keydown',{key:'F1',cancelable:true}));
            const panel=document.getElementById('dialog'),open=panel.open,text=panel.textContent;
            [...document.getElementById('actions').children].at(-1).click();
            return open&&text.includes('Add to report puts the picture')&&text.includes('Pop out opens it as a separate window')&&
                text.includes('Save in workbook saves the diagram and all other changes')&&!text.includes('Keep in workbook');
            """) as? Bool
        try check(guide == true, "F1 opens the short guide, which describes Save in workbook, Add to report and the pane")

        // Close hides the pane and keeps the diagram.
        _ = try await js(web, "const t=document.getElementById('title');t.value='Kept while closed';t.dispatchEvent(new Event('change'));return true")
        try await wait("unsaved mark") { editor.changed }
        try check(editor.heading.stringValue == caption + " *", "An unsaved diagram is marked in the pane's heading")
        split.setPosition(split.bounds.width - 600 - bar, ofDividerAt: 0)
        try await wait("dragged width") { abs(width() - 600) < 1.5 }
        editor.closeButton.performClick(nil)
        let gone = !editor.visible && editor.view.superview == nil && split.arrangedSubviews.count == 1
        try check(gone && v.graphicalModels === editor && editor.ready, "Close hides the pane and keeps the editor and its page")
        v.showGraphicalModels()
        let again = try await title()
        try check(editor.docked && again == "Kept while closed" && editor.changed, "Shown again, the pane holds the same diagram with its unsaved change")
        try check(abs(width() - 600) < 1.5, "The pane comes back at the width it was dragged to")

        // Pop out and Dock move the same page between the main window and a window of its own.
        editor.modeButton.performClick(nil)
        try await wait("popped out") { editor.floating && editor.floatingWindow?.isVisible == true }
        guard let own = editor.floatingWindow else { throw failure("No window") }
        let moved = editor.view.window === own && split.arrangedSubviews.count == 1 && editor.window === own
        let marked = own.title == caption && own.isDocumentEdited && editor.modeButton.title == "Dock"
        try check(moved && marked, "Pop out opens the editor in a window of its own, named and marked as unsaved, with Dock in place of Pop out")
        let floated = try await title()
        try check(floated == "Kept while closed" && own.minSize.width == GraphicalModelsPane.narrowest, "The popped-out window holds the same page and can be as narrow as the docked pane")
        own.performClose(nil)
        try check(!editor.visible && !own.isVisible && v.graphicalModels === editor, "Closing the window hides the editor and keeps it")
        v.showGraphicalModels()
        try await wait("window again") { own.isVisible && editor.visible && editor.floating }
        editor.modeButton.performClick(nil)
        try await wait("docked again") { editor.docked && editor.view.superview === split && !own.isVisible }
        let docked = try await title()
        try check(docked == "Kept while closed" && abs(width() - 600) < 1.5 && editor.modeButton.title == "Pop out",
                  "Dock returns the same page to the pane at its earlier width")

        // The question is asked once, when StatsDirect closes. No shows the diagram again.
        editor.closeButton.performClick(nil)
        answerAlert("No")
        let stay = editor.allowsDiscard()
        try check(!stay && alertWords.contains(GraphicalModelsPane.closeQuestion) && editor.docked,
                  "Closing StatsDirect with an unsaved diagram asks Windows' question, and No returns to the diagram")
        answerAlert("Yes")
        try check(editor.allowsDiscard(), "Yes lets StatsDirect close without the diagram")

        // Help opens beside a docked diagram in its own window, and may dock again once the diagram has gone.
        try check(v.helpPane.mustFloat && v.helpPane.narrowestSide() == GraphicalModelsPane.narrowest,
                  "While the diagram is docked Help keeps clear of it, and the divider leaves the pane its least width")
        // The Help button opens the Graphical models page (Help context 1407), in a window of its own beside the docked pane.
        editor.helpButton.performClick(nil)
        try await wait("the Help page on Graphical models") {
            v.helpPane.visible && v.helpPane.web.url?.path.hasSuffix("/graphics/graphical_models.htm") == true
        }
        try await wait("the page's words") {
            try await js(v.helpPane.web, "return document.body.innerText.includes('StatsDirect for Mac from version 1.2.9')") as? Bool == true
        }
        try await wait("Help in its own window") { v.helpPane.floatingWindow?.isVisible == true }
        try check(editor.docked, "Help opens the Graphical models page, which names the Mac, in its own window while the pane stays docked")
        v.helpPane.hide()
        try await wait("Help closed") { !v.helpPane.visible }
        editor.closeButton.performClick(nil)
        try check(!v.helpPane.mustFloat && v.helpPane.narrowestSide() == 340, "With the pane closed Help docks as before")
        v.showGraphicalModels()

        try await reportChecks(v, editor)
        _ = try await web.callAsyncJavaScript("statsDirectDAG.openText(text);return true", arguments: ["text": blank], in: nil, contentWorld: .page)
        try await wait("blank again") { !editor.changed }
        try check(editor.heading.stringValue == caption, "A diagram with nothing unsaved has no mark in the heading")
    }

    /// Which of the page's two save buttons File > Save and File > Save As press, in that order, without letting them act.
    static func saveRouting(_ editor: GraphicalModelsPane) async throws -> String? {
        try await js(editor.web, """
            const by=id=>document.getElementById(id), hit=[];
            for(const id of ['saveBook','save']) by(id).click=()=>hit.push(id);
            try { statsDirectDAG.command('save');statsDirectDAG.command('saveCopy'); }
            finally { for(const id of ['saveBook','save']) delete by(id).click; }
            return hit.join(',');
            """) as? String
    }
    static func reportChecks(_ v: Viewer, _ editor: GraphicalModelsPane) async throws {
        let web = editor.web
        guard let file = Bundle.main.url(forResource: "windows-return", withExtension: "json", subdirectory: "GraphicalFixtures") else {
            throw failure("Missing return file")
        }
        let text = try editor.read(file)
        _ = try await web.callAsyncJavaScript("statsDirectDAG.openText(text);return true", arguments: ["text": text], in: nil, contentWorld: .page)
        let before = try await js(web, "return statsDirectDAG.encode()") as? String
        try check(v.documents.isEmpty, "No report is open before the diagram is added")
        _ = try await js(web, "document.getElementById('report').click();return true")
        try await wait("report item") { v.documents.contains { $0.reportEntries?.isEmpty == false } }
        guard let report = v.documents.first(where: { $0.reportEntries != nil }), let entry = report.reportEntries?.last else {
            throw failure("No report item")
        }
        try await wait("page told") { try await js(web, "return document.getElementById('notice').textContent") as? String == "Added to \(report.title)." }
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
        let rows = body.contains("<table") && has("Study!A1 (link to review)\n") && has("Prior score\n")
        let source = has("The worksheet columns are in Coaching study.xlsx.") && has("Column links to review: ")
        try check(heads && rows && source, "The variables are listed with role, worksheet column and heading, links not yet confirmed are marked, and the workbook is named")
        let front = v.active === report && editor.docked && editor.view.superview === v.workspaceSplit
        let after = try await js(web, "return statsDirectDAG.encode()") as? String
        try check(front && after == before && !editor.changed, "The report comes forward, the pane stays beside it and the diagram is unchanged")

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
              {...good,variables:[{...variable,review:'yes'}]}, {...good,exposure:5}, 'item', null];
            for(const bad of details)out.push(await send(bad));
            return out;
            """) as? [String]
        let pictures = Array(repeating: GraphicalReport.notAPicture, count: 12)
        let details = Array(repeating: GraphicalReport.malformed, count: 12)
        try check(refusals == pictures + details && report.reportEntries?.count == 1,
                  "A picture that is not the editor's own drawing, or details that are not as the editor writes them, is refused with the reason and adds nothing")
        let variable: [String: Any] = ["name": "<x>", "role": "Measured", "column": "", "heading": "", "workbook": "", "review": false]
        let none: [[String]] = []
        var item: [String: Any] = ["title": "<b>&\"'", "svg": sample, "exposure": "", "outcome": "", "sets": none, "own": NSNull()]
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
        v.remove(report)
        try await wait("report closed") { v.documents.isEmpty }
    }

    static let sample = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"40\" height=\"30\" viewBox=\"0 0 40 30\"><rect class=\"box\" x=\"0\" y=\"0\" width=\"40\" height=\"30\" fill=\"#fff\"/></svg>"
}
