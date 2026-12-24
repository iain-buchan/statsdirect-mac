import Cocoa
import PDFKit
import WebKit

extension ReportExportTests {
    // The key of each letter, as a real press has it.
    static let keyCodes: [String: UInt16] = ["a": 0, "s": 1, "d": 2, "f": 3, "h": 4, "g": 5, "z": 6, "x": 7, "c": 8, "v": 9, "b": 11, "q": 12, "w": 13, "e": 14, "r": 15, "y": 16, "t": 17,
        "o": 31, "u": 32, "i": 34, "\r": 36, "p": 35, "l": 37, "j": 38, "k": 40, "n": 45, "m": 46, " ": 49, "\u{7f}": 51]

    @MainActor static func deletions(_ v: Viewer, output: URL) async throws {
        let report = v.makeReport()
        let first = ReportEntry(id: "delete-first", title: "First result", operation: "TPaired", body: """
        <h1 id="delete-heading">First result</h1><p id="delete-text">Alpha <strong>formatted finding</strong> Omega</p>
        <table id="delete-table"><tbody><tr><th colspan="2">Merged heading</th></tr><tr><td>Label A</td><td>12.5</td></tr><tr><td>Keep B</td><td>27</td></tr></tbody></table>
        <svg id="delete-svg" viewBox="0 0 300 150" width="300" height="150" style="width:240px;height:auto"><text x="20" y="70">Vector chart</text></svg>
        <p id="delete-tail">Unselected ending</p>
        """, record: #"{"version":1,"operation":"TPaired","title":"First result","run":"2026-10-11T03:00:00+01:00","inputs":[{"name":"data","prompt":"Select data","kind":"entered","columns":[{"title":"x","values":[1,2]}]}],"parameters":{},"values":{}}"#, recipe: true, annotation: "Keep these notes")
        let middle = ReportEntry(id: "delete-middle", title: "Middle result", operation: "Example", body: "<h1 id='middle-heading'>Middle result</h1><p id='middle-text'>Middle finding</p>", record: nil)
        let last = ReportEntry(id: "delete-last", title: "Last result", operation: "", body: "<h1 id='last-heading'>Last result</h1><p id='last-text'>Last finding retained</p><img id='delete-raster' width='1' height='1' src='data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII='>", record: nil)
        func js(_ script: String) async throws -> Any { try await report.web.evaluateJavaScript(script) ?? NSNull() }
        func check(_ expression: String, _ message: String) async throws {
            let ok = try await js(expression) as? Bool == true
            if !ok { print("Deletion failure:", message, try await js("document.getElementById('report-results').innerHTML")); fflush(stdout) }
            precondition(ok, message)
        }
        func reset(_ entries: [ReportEntry]? = nil) async throws {
            report.reportEntries = entries ?? [first, middle, last]; report.reportUndo = []; report.reportRedo = []; report.reportEditing = true
            v.renderReport(report); try await settled(report)
        }
        func key(_ name: String, modifiers: String = "") async throws {
            _ = try await js("document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key:\(v.jsString(name)),bubbles:true,cancelable:true\(modifiers)}))")
            try await settled(report)
        }
        func undo() async throws { _ = try await js("StatsDirectReportEditor.command('undo')"); try await settled(report) }
        func redo() async throws { _ = try await js("StatsDirectReportEditor.command('redo')"); try await settled(report) }
        func select(_ selector: String, caret: Bool? = nil) async throws {
            _ = try await js("(()=>{const p=document.querySelector(\(v.jsString(selector)));p.closest('.report-body').focus();const r=document.createRange();r.selectNodeContents(p);\(caret.map { "r.collapse(\($0));" } ?? "")const s=getSelection();s.removeAllRanges();s.addRange(r);})()")
        }
        func click(_ selector: String, shift: Bool = false) async throws {
            _ = try await js("document.querySelector(\(v.jsString(selector))).dispatchEvent(new MouseEvent('click',{bubbles:true,shiftKey:\(shift)}))")
        }
        func nativeBackspace() async throws {
            v.window.makeKeyAndOrderFront(nil)
            v.window.makeFirstResponder(report.web)
            let event = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                windowNumber: v.window.windowNumber, context: nil, characters: "\u{7f}", charactersIgnoringModifiers: "\u{7f}", isARepeat: false, keyCode: 51)!
            v.window.sendEvent(event); try await settled(report)
        }
        try await reset()
        try await check("![...document.querySelectorAll('button')].some(b=>/Remove result|Remove plot|Undo removal/.test(b.textContent))", "Obsolete removal controls remain")
        try await click("#delete-svg"); try await nativeBackspace()
        try await check("!document.getElementById('delete-svg')&&!!document.getElementById('delete-table')", "Native Backspace did not delete the selected SVG")
        precondition(report.reportUndo.count == 1)
        // A real Edit menu undo must route to the same history.
        let menu = NSMenuItem(title: "Undo", action: #selector(Viewer.editCommand(_:)), keyEquivalent: "z"); menu.representedObject = "undo"
        v.editCommand(menu)
        // The native menu posts to the editor, and the host then sends the restored entry back to WebKit.
        let restoredSVG = "document.getElementById('delete-svg')?.style.width==='240px'"
        let deadline = ContinuousClock.now + .seconds(5)
        while ContinuousClock.now < deadline {
            if report.reportUndo.isEmpty, try await js(restoredSVG) as? Bool == true { break }
            try await Task.sleep(for: .milliseconds(25))
        }
        try await check(restoredSVG, "Menu undo did not restore SVG sizing")
        precondition(report.reportUndo.isEmpty && report.reportRedo.count == 1, "Menu undo did not update the report history")
        try await redo(); try await undo()
        try await click("#delete-raster"); try await key("Delete")
        try await check("!document.getElementById('delete-raster')", "Forward Delete did not remove raster")
        try await undo()
        for backward in [true, false] {
            _ = try await js("(()=>{const p=document.getElementById('delete-svg').closest('.report-media'),r=document.createRange();r.selectNode(p);r.collapse(\(!backward));const s=getSelection();p.closest('.report-body').focus();s.removeAllRanges();s.addRange(r);})()")
            try await key(backward ? "Backspace" : "Delete")
            try await check("!document.getElementById('delete-svg')", "Adjacent-caret chart deletion failed")
            try await undo()
        }
        try await select("#delete-tail", caret: true); try await key("Backspace")
        try await check("!document.getElementById('delete-svg')", "Backspace at the following paragraph did not delete the adjacent chart")
        try await undo()
        // A word between the caret and the chart prevents atomic chart removal.
        try await select("#delete-tail", caret: false); let count = report.reportUndo.count
        try await key("Backspace"); precondition(report.reportUndo.count == count)
        try await check("!!document.getElementById('delete-svg')", "Caret deletion skipped intervening text")
        print("PASS: selected SVG/raster Delete, real native Backspace, adjacent carets and native menu undo"); fflush(stdout)

        try await reset()
        try await select("#delete-text strong"); try await key("Delete")
        try await click("#middle-heading"); try await key("Backspace")
        precondition(report.reportEntries!.map(\.id) == [first.id, last.id] && report.reportUndo.count == 2)
        v.appendReport(ReportEntry(id: "delete-later", title: "Later output", operation: "Later", body: "<h1>Later output</h1><p>New engine result</p>", record: nil)); try await settled(report)
        try await undo()
        precondition(report.reportEntries!.map(\.id) == [first.id, middle.id, last.id, "delete-later"])
        try await check("!document.getElementById('delete-text').textContent.includes('formatted finding')", "Undo removal also undid earlier text edit")
        try await undo()
        try await check("document.getElementById('delete-text').textContent.includes('formatted finding')&&document.body.textContent.includes('New engine result')", "Undo text lost later engine output")
        try await redo(); try await redo(); try await undo(); try await undo()
        try await click("#delete-heading"); try await click("#last-heading", shift: true); try await key("Backspace")
        precondition(report.reportEntries!.map(\.id) == ["delete-later"])
        try await undo()
        precondition(report.reportEntries!.map(\.id) == [first.id, middle.id, last.id, "delete-later"])
        // The notes of the earlier separate field are text of the result now, and come back with it.
        precondition((report.reportEntries!.first!.editedBody ?? report.reportEntries!.first!.body).contains(first.annotation) && report.reportEntries!.first!.operation == first.operation)
        precondition(report.reportEntries!.first!.record != nil && report.reportEntries!.first!.record == first.record)
        print("PASS: chronological text/result undo/redo, grouped heading selection, original order/metadata and later engine output"); fflush(stdout)

        try await reset()
        _ = try await js("(()=>{const t=document.getElementById('delete-table'),r=document.createRange();t.closest('.report-body').focus();r.setStart(t.rows[1].cells[0].firstChild,6);r.setEnd(t.rows[1].cells[1].firstChild,2);const s=getSelection();s.removeAllRanges();s.addRange(r);})()")
        try await key("Delete")
        try await check("(()=>{const t=document.getElementById('delete-table');return t.rows.length===3&&t.rows[0].cells[0].colSpan===2&&t.rows[1].cells[0].textContent==='Label '&&t.rows[1].cells[1].textContent==='.5'&&t.rows[2].textContent==='Keep B27';})()", "Partial table deletion damaged unselected or merged cells")
        try await undo()
        _ = try await js("(()=>{const a=document.getElementById('delete-tail').firstChild,b=document.getElementById('last-text').firstChild,r=document.createRange();a.parentElement.closest('.report-body').focus();r.setStart(a,11);r.setEnd(b,5);const s=getSelection();s.removeAllRanges();s.addRange(r);})()")
        try await key("Backspace")
        precondition(report.reportEntries!.map(\.id) == [first.id, last.id] && report.reportUndo.count == 1 && report.reportUndo.last!.edits.count == 2)
        try await check("document.getElementById('delete-tail').textContent==='Unselected '&&document.getElementById('last-text').textContent==='finding retained'&&!!document.getElementById('delete-table')", "Cross-result deletion damaged the surviving edges")
        try await undo(); try await redo(); try await undo()
        try await select("#delete-tail", caret: false); try await key("a", modifiers: ",metaKey:true"); try await key("Delete")
        precondition(report.reportEntries!.isEmpty)
        try await check("document.activeElement.id==='report-results'&&!document.getElementById('report-empty').hidden", "All-deleted report lost its keyboard focus or empty state")
        let empty = String(decoding: try await v.reportExportData(report, format: .html), as: UTF8.self)
        precondition(!empty.contains("First result") && !empty.contains("Middle finding") && !empty.contains("New analysis results"))
        try await key("z", modifiers: ",metaKey:true")
        precondition(report.reportEntries!.map(\.id) == [first.id, middle.id, last.id])
        try await key("z", modifiers: ",metaKey:true,shiftKey:true")
        precondition(report.reportEntries!.isEmpty); try await undo()
        try await reset([ReportEntry(id: "empty-result", title: "Empty", operation: "", body: "", record: nil)])
        try await select(".report-body"); try await key("a", modifiers: ",metaKey:true"); try await key("Delete")
        precondition(report.reportEntries!.isEmpty); try await key("z", modifiers: ",metaKey:true")
        precondition(report.reportEntries!.first!.id == "empty-result")
        print("PASS: partial/merged tables, mixed deletion across results, Command-A, all-deleted and initially empty reports, keyboard undo/redo"); fflush(stdout)

        try await reset()
        try await select("#delete-text strong")
        _ = try await js("document.activeElement.dispatchEvent(new InputEvent('beforeinput',{inputType:'deleteContentForward',bubbles:true,cancelable:true}))")
        try await settled(report); precondition(report.reportUndo.count == 1)
        try await check("!document.getElementById('delete-text').textContent.includes('formatted finding')", "Contextual/accessibility deletion failed")
        try await select("#delete-tail")
        try await key("Backspace", modifiers: ",isComposing:true"); precondition(report.reportUndo.count == 1)
        _ = try await js("document.querySelector('[data-format=fontSize]').focus()")
        try await key("z", modifiers: ",metaKey:true"); try await key("Backspace"); precondition(report.reportUndo.count == 1)
        try await check("!StatsDirectReportEditor.menuCommand('undo')&&!StatsDirectReportEditor.menuCommand('selectAll')", "Toolbar input commands escaped into report history")
        _ = try await js("StatsDirectReportEditor.setEditing(false)")
        try await select("#delete-tail"); try await key("Backspace"); try await key("z", modifiers: ",metaKey:true")
        precondition(report.reportUndo.count == 1)
        try await check("document.getElementById('delete-tail').textContent==='Unselected ending'", "Read-only selection was deleted")
        _ = try await js("StatsDirectReportEditor.setEditing(true)")
        try await click("#middle-heading"); try await key("Delete"); try await undo()
        // Notes of an earlier version are text of their result now, editable and exported with it.
        try await check("document.querySelector('#result-delete-first .report-note')?.textContent==='Keep these notes'", "Earlier notes were not carried into the result")
        // Add text is structural editing too, with the same chronology.
        v.editReport(report, ["action": "addText"]); try await settled(report)
        let addedID = report.reportEntries!.last!.id
        try await undo(); precondition(!report.reportEntries!.contains { $0.id == addedID })
        try await redo(); precondition(report.reportEntries!.last!.id == addedID)
        print("PASS: beforeinput deletion, composition/read-only/input guards, earlier notes carried into the result, and Add text undo"); fflush(stdout)

        try await reset()
        try await click("#middle-heading"); try await key("Delete")
        for format in ReportFormat.allCases { try await v.reportExportData(report, format: format).write(to: output.appendingPathComponent("selection-deleted." + format.rawValue)) }
        let html = try String(contentsOf: output.appendingPathComponent("selection-deleted.html"), encoding: .utf8)
        precondition(html.contains("First result") && html.contains("Last finding retained") && !html.contains("Middle finding") && html.contains("<svg") && html.contains("colspan=\"2\""))
        let pdf = PDFDocument(url: output.appendingPathComponent("selection-deleted.pdf"))!
        precondition(pdf.string!.contains("First result") && !pdf.string!.contains("Middle finding"))
        let reopened = try await v.importReport(output.appendingPathComponent("selection-deleted.html")); try await settled(reopened)
        let visible = try await reopened.web.evaluateJavaScript("document.getElementById('report-results').textContent") as! String
        precondition(visible.contains("Last finding retained") && !visible.contains("Middle finding") && !reopened.reportDirty)
        v.remove(reopened); v.tabs.selectTabViewItem(report.item)
        print("PASS: deleted results stay absent in HTML/PDF/DOCX and reopened HTML; surviving tables and vector charts remain"); fflush(stdout)
        try await typingWhereResultsWere(v)
        try await typingAnywhereOnThePage(v)
    }

    /// What is typed where a whole result was lands in the report, in the order typed and with its spaces, however the result was
    /// taken out, and after Undo. Until 1.2.12 it came out backwards or without its spaces: each letter was put into a result by
    /// itself, which left the caret outside every result. Real key events, as fast as they can be sent.
    @MainActor static func typingWhereResultsWere(_ v: Viewer) async throws {
        let words = "one two three"
        let names = [("one", "First"), ("two", "Second"), ("three", "Third")]
        let results = names.map { name, title in
            ReportEntry(id: "typing-" + name, title: title + " result", operation: "", body: "<h3 id='typing-\(name)-title'>\(title) result</h3><p>\(title) finding</p>", record: nil)
        }
        func page(_ doc: Document, _ script: String) async throws -> Any { try await doc.web.evaluateJavaScript(script) ?? NSNull() }
        func press(_ doc: Document, _ keys: String, flags: NSEvent.ModifierFlags = []) {
            v.window.makeKeyAndOrderFront(nil); v.window.makeFirstResponder(doc.web)
            for key in keys.map(String.init) {
                let code = keyCodes[key.lowercased()]!
                for type in [NSEvent.EventType.keyDown, .keyUp] {
                    v.window.sendEvent(NSEvent.keyEvent(with: type, location: .zero, modifierFlags: flags, timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: v.window.windowNumber,
                        context: nil, characters: key, charactersIgnoringModifiers: key, isARepeat: false, keyCode: code)!)
                }
            }
        }
        // Every result with its paragraphs, a line each; anything outside a result is named.
        func shown(_ doc: Document) async throws -> String {
            try await page(doc, "[...document.getElementById('report-results').childNodes].map(n=>n.nodeType!==1||!n.matches('.report-entry')?'OUTSIDE '+n.textContent:n.dataset.resultId.replace(/^text-.*/,'text')+': '+[...n.childNodes].map(c=>c.nodeType===1?c.innerText.trim():'LOOSE '+c.data).join(' | ')).join(' / ')") as? String ?? ""
        }
        func expect(_ doc: Document, _ expected: String, ids: [String], _ message: String) async throws {
            let deadline = Date().addingTimeInterval(8)
            var seen = "", held: [String] = [], kept = false
            repeat {
                try await Task.sleep(nanoseconds: 60_000_000)
                seen = try await shown(doc); held = doc.reportEntries!.map { $0.id.hasPrefix("text-") ? "text" : $0.id }
                let bodies = doc.reportEntries!.map { ($0.editedBody ?? $0.body).replacingOccurrences(of: "&nbsp;", with: " ") }
                kept = !expected.contains(words) || bodies.contains { $0.contains(words) }
            } while (seen != expected || held != ids || !kept) && Date() < deadline
            if seen != expected || held != ids || !kept { print("Typing failure:", message, "\n  page:", seen, "\n  report:", held, kept); fflush(stdout) }
            precondition(seen == expected && held == ids && kept, message)
        }
        func report(_ count: Int) async throws -> Document {
            let doc = v.makeReport(); doc.reportEntries = Array(results.prefix(count)); doc.reportUndo = []; doc.reportRedo = []; doc.reportEditing = true
            v.renderReport(doc); try await settled(doc)
            _ = try await page(doc, "document.getElementById('report-results').focus()"); return doc
        }
        func choose(_ doc: Document, _ name: String) async throws {
            _ = try await page(doc, "document.getElementById('typing-\(name)-title').click()"); try await settled(doc)
        }
        for (label, keys) in [("Return", "\r"), ("Delete", "\u{7f}")] {
            let only = try await report(1)
            try await choose(only, "one"); press(only, keys + words)
            try await expect(only, "text: " + words, ids: ["text"], "\(label) over the only result, then typing")
            v.remove(only)
            let all = try await report(3)
            _ = try await page(all, "StatsDirectReportEditor.menuCommand('selectAll')"); try await settled(all); press(all, keys + words)
            try await expect(all, "text: " + words, ids: ["text"], "\(label) over every result, then typing")
            v.remove(all)
        }
        let two = try await report(2)
        try await choose(two, "one"); press(two, "\r" + words)
        try await expect(two, "typing-two: \(words) | Second result | Second finding", ids: ["typing-two"], "Return over the first result, then typing")
        v.remove(two)
        let three = try await report(3)
        try await choose(three, "two"); press(three, "\r")
        try await expect(three, "typing-one: First result | First finding |  / typing-three: Third result | Third finding", ids: ["typing-one", "typing-three"], "Return over the middle result leaves an empty line in its place")
        precondition(three.reportUndo.count == 1, "Return over a result is one step of Undo")
        press(three, words)
        try await expect(three, "typing-one: First result | First finding | \(words) / typing-three: Third result | Third finding", ids: ["typing-one", "typing-three"], "typing where the middle result was")
        for _ in 0..<2 { _ = try await page(three, "StatsDirectReportEditor.command('undo')"); try await settled(three) }
        try await expect(three, "typing-one: First result | First finding / typing-two: Second result | Second finding / typing-three: Third result | Third finding",
                         ids: results.map(\.id), "Undo brings the result back in its place")
        v.remove(three)
        // Results end with tables and charts more often than with a paragraph, and one may be a chart alone. The words go after the last
        // of the result before, or before the first of the one after, and never into the chart.
        let table = "<table><tbody><tr><td>Mean</td><td>12.5</td></tr></tbody></table>"
        let chart = "<svg xmlns='http://www.w3.org/2000/svg' width='120' height='60' viewBox='0 0 120 60'><rect width='120' height='60' fill='#ddd'/></svg>"
        for (label, keys) in [("Return", "\r"), ("Delete", "\u{7f}")] {
            for (ending, markup, after) in [("a table", "<h3>Kept result</h3>" + table, true), ("a chart", "<h3>Kept result</h3>" + chart, true), ("a chart alone", chart, true), ("a chart alone", chart, false), ("a table alone", table, false)] {
                let kept = ReportEntry(id: "typing-kept", title: "Kept result", operation: "", body: markup, record: nil)
                let beside = try await report(1)
                beside.reportEntries = after ? [kept, results[0]] : [results[0], kept]
                v.renderReport(beside); try await settled(beside)
                _ = try await page(beside, "document.getElementById('report-results').focus()")
                try await choose(beside, "one"); press(beside, keys + words)
                let place = after ? "r.setStartAfter(m);r.setEnd(e,e.childNodes.length)" : "r.setStart(e,0);r.setEndBefore(m)"
                let script = "(()=>{const list=document.querySelectorAll('#report-results>.report-entry'),e=list[0],x=e.querySelector('table,svg'),m=x.closest('.report-media')||x,r=document.createRange();\(place);return list.length+' '+document.getElementById('report-results').childNodes.length+' '+r.toString().replace(/\\u00a0/g,' ').trim()+' '+m.textContent.includes('one')})()"
                let deadline = Date().addingTimeInterval(8)
                var seen = "", held = false
                repeat {
                    try await Task.sleep(nanoseconds: 60_000_000)
                    seen = try await page(beside, script) as? String ?? ""
                    held = beside.reportEntries!.map(\.id) == ["typing-kept"] && beside.reportEntries![0].editedBody?.replacingOccurrences(of: "&nbsp;", with: " ").contains(words) == true
                } while (seen != "1 1 \(words) false" || !held) && Date() < deadline
                let markupSeen = try await page(beside, "document.getElementById('report-results').innerHTML") as? String ?? ""
                precondition(seen == "1 1 \(words) false" && held, "\(label) over a result \(after ? "after" : "before") \(ending), then typing: \(seen), in the report \(held): \(markupSeen.prefix(900))")
                v.remove(beside)
            }
        }
        // A click below a report that ends with a chart: the nearest text is above the chart, or there is none.
        for markup in ["<h3>Kept result</h3>" + chart, chart] {
            let ended = try await report(1)
            ended.reportEntries = [ReportEntry(id: "typing-kept", title: "Kept result", operation: "", body: markup, record: nil)]
            v.renderReport(ended); try await settled(ended)
            let below = try await page(ended, "(()=>{const r=document.querySelector('#report-results>.report-entry').getBoundingClientRect();return [r.x+40,r.bottom+20]})()") as! [Double]
            v.window.makeKeyAndOrderFront(nil); v.window.makeFirstResponder(ended.web)
            let place = ended.web.convert(NSPoint(x: below[0], y: ended.web.isFlipped ? below[1] : ended.web.bounds.height - below[1]), to: nil)
            for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
                let event = NSEvent.mouseEvent(with: type, location: place, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: v.window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
                if type == .leftMouseDown { ended.web.mouseDown(with: event) } else { ended.web.mouseUp(with: event) }
            }
            let line = "document.querySelector('#report-results>.report-entry').lastElementChild.localName+' '+(getSelection().anchorNode?.parentElement===document.querySelector('#report-results>.report-entry'))"
            var deadline = Date().addingTimeInterval(8), seen = ""
            repeat { try await Task.sleep(nanoseconds: 60_000_000); seen = try await page(ended, line) as? String ?? "" } while seen != "p true" && Date() < deadline
            press(ended, words); deadline = Date().addingTimeInterval(8)
            var typed = "", held = false
            repeat {
                try await Task.sleep(nanoseconds: 60_000_000)
                typed = (try await page(ended, "document.querySelector('#report-results>.report-entry').lastElementChild.textContent") as? String ?? "").replacingOccurrences(of: "\u{a0}", with: " ")
                held = ended.reportEntries!.count == 1 && ended.reportEntries![0].editedBody?.replacingOccurrences(of: "&nbsp;", with: " ").contains("<p>" + words) == true
            } while (typed != words || !held) && Date() < deadline
            precondition(seen == "p true" && typed == words && held, "a click below a chart that ends the report, then typing: \(seen), \(typed), \(ended.reportEntries!.last?.editedBody?.suffix(300) ?? "no edit")")
            v.remove(ended)
        }
        // Return within one result, or from the middle of one to the middle of the next, is the browser's own.
        let plain = try await report(1)
        _ = try await page(plain, "(()=>{const p=document.querySelector('#result-typing-one p'),r=document.createRange();r.selectNodeContents(p);r.collapse(false);const s=getSelection();s.removeAllRanges();s.addRange(r)})()")
        press(plain, "\r" + words)
        try await expect(plain, "typing-one: First result | First finding | " + words, ids: ["typing-one"], "Return at the end of a paragraph, then typing")
        v.remove(plain)
        let undone = try await report(1)
        try await choose(undone, "one"); press(undone, "\u{7f}"); try await settled(undone)
        _ = try await page(undone, "StatsDirectReportEditor.command('undo')"); try await settled(undone); press(undone, words)
        try await expect(undone, "typing-one: \(words)First result | First finding", ids: ["typing-one"], "typing after a deleted result was brought back")
        v.remove(undone)
        // A new report: typed, emptied and typed again; a new line or a space first; and a press on its words "Type here…".
        for (keys, expected, label) in [("ab c\u{7f}\u{7f}\u{7f}\u{7f}", "text: " + words, "typing, deleting it all and typing again"), ("\r\r", "text:  |  | " + words, "two new lines first"), (" ", "text: " + words, "a space first")] {
            let fresh = try await report(0)
            press(fresh, keys + words)
            try await expect(fresh, expected, ids: ["text"], "a new report: " + label)
            v.remove(fresh)
        }
        let invited = try await report(0)
        _ = try await page(invited, "getSelection().removeAllRanges();document.activeElement.blur()")
        let place = try await page(invited, "(()=>{const r=document.querySelector('#report-empty p').getBoundingClientRect();return [r.x+40,r.y+r.height/2]})()") as! [Double]
        v.window.makeKeyAndOrderFront(nil)
        let spot = invited.web.convert(NSPoint(x: place[0], y: invited.web.isFlipped ? place[1] : invited.web.bounds.height - place[1]), to: nil)
        // Given to the page itself, as in the picture checks: a window that is not active takes the first press for itself.
        for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
            let event = NSEvent.mouseEvent(with: type, location: spot, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: v.window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: type == .leftMouseDown ? 1 : 0)!
            if type == .leftMouseDown { invited.web.mouseDown(with: event) } else { invited.web.mouseUp(with: event) }
        }
        try await settled(invited); press(invited, words)
        try await expect(invited, "text: " + words, ids: ["text"], "a press on the words of a new report puts the caret where they say")
        v.remove(invited)
        print("PASS: typing where whole results were, after Return, Delete and Undo, in a report left empty and in a new one"); fflush(stdout)
    }

    // A real click anywhere on the page, then words: they are in the report, in one piece, at the nearest place. WebKit alone does so only
    // within the editable region, which ends part of the way down the page, and only where there is text.
    @MainActor static func typingAnywhereOnThePage(_ v: Viewer) async throws {
        let words = "one two three"
        let title = "<h3>Kept result</h3>", table = "<table><tbody><tr><td>Mean</td><td>12.5</td></tr></tbody></table>"
        let chart = "<svg xmlns='http://www.w3.org/2000/svg' width='120' height='60' viewBox='0 0 120 60'><rect width='120' height='60' fill='#ddd'/></svg>"
        let beside = "(()=>{const r=document.querySelector('#report-results>.report-entry:last-child p').getBoundingClientRect();return [2,r.y+r.height/2]})()"
        let low = "[60,innerHeight-12]", onChart = "(()=>{const r=document.querySelector('#report-results svg').getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2]})()"
        func entry(_ i: Int, _ edge: String) -> String { "(()=>{const r=document.querySelectorAll('#report-results>.report-entry')[\(i)].getBoundingClientRect();return [r.x+60,\(edge)]})()" }
        func page(_ doc: Document, _ script: String) async throws -> Any { try await doc.web.evaluateJavaScript(script) ?? NSNull() }
        func press(_ keys: String) {
            for key in keys.map(String.init) {
                for type in [NSEvent.EventType.keyDown, .keyUp] {
                    v.window.sendEvent(NSEvent.keyEvent(with: type, location: .zero, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: v.window.windowNumber,
                        context: nil, characters: key, charactersIgnoringModifiers: key, isARepeat: false, keyCode: keyCodes[key]!)!)
                }
            }
        }
        // Each result as its blocks: a chart, a table, or the text of a paragraph.
        func shape(_ doc: Document) async throws -> String {
            let script = "[...document.querySelectorAll('#report-results>.report-entry')].map(e=>[...e.childNodes].filter(n=>n.nodeType!==3||n.data.trim()).map(n=>n.nodeType===3?'LOOSE '+n.data:n.matches('.report-media')?'chart':n.matches('table')?'table':n.localName+':'+n.textContent).join(' ')).join(' / ')"
            return (try await page(doc, script) as? String ?? "").replacingOccurrences(of: "\u{a0}", with: " ")
        }
        func reaches(_ doc: Document, _ expected: String) async throws -> String {
            let deadline = Date().addingTimeInterval(8); var seen = ""
            repeat { try await Task.sleep(nanoseconds: 60_000_000); seen = try await shape(doc) } while seen != expected && Date() < deadline
            return seen
        }
        func click(_ doc: Document, _ place: String) async throws {
            let at = try await page(doc, place) as! [Double]
            let spot = doc.web.convert(NSPoint(x: at[0], y: doc.web.isFlipped ? at[1] : doc.web.bounds.height - at[1]), to: nil)
            v.window.makeKeyAndOrderFront(nil); v.window.makeFirstResponder(doc.web)
            for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
                let event = NSEvent.mouseEvent(with: type, location: spot, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: v.window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: type == .leftMouseDown ? 1 : 0)!
                if type == .leftMouseDown { doc.web.mouseDown(with: event) } else { doc.web.mouseUp(with: event) }
            }
            try await settled(doc); try await Task.sleep(nanoseconds: 120_000_000)
        }
        let cases: [(String, [String], String, String)] = [
            ("low on the page, below text", [title + "<p>Finding</p>"], low, "h3:Kept result p:Finding" + words),
            ("low on the page, below a chart", [title + chart], low, "h3:Kept result chart p:" + words),
            ("low on the page, below a chart alone", [chart], low, "chart p:" + words),
            ("low on the page, below a table", [title + table], low, "h3:Kept result table p:" + words),
            ("above the first result, at its left edge", [title + "<p>Finding</p>"], "(()=>{const r=document.querySelector('#report-results h3').getBoundingClientRect();return [r.x+1,document.getElementById('report-results').getBoundingClientRect().top-4]})()", "h3:" + words + "Kept result p:Finding"),
            ("on a chart alone", [chart], onChart, "chart p:" + words),
            ("on a chart between paragraphs", [title + chart + "<p>After it</p>"], onChart, "h3:Kept result chart p:" + words + " p:After it"),
            ("in the margin beside a result whose neighbour above ends with a chart", [title + chart, title + "<p>Finding</p>"], beside, "h3:Kept result chart / h3:Kept result p:" + words + "Finding"),
            ("between two charts, under the first", [chart, chart], entry(0, "r.bottom+10"), "chart p:" + words + " / chart"),
            ("between two charts, over the second", [chart, chart], entry(1, "r.top+12"), "chart / p:" + words + " chart")]
        for (label, bodies, place, expected) in cases {
            let doc = v.makeReport(); doc.reportEditing = true
            doc.reportEntries = bodies.enumerated().map { ReportEntry(id: "place-\($0.offset)", title: "Kept result", operation: "", body: $0.element, record: nil) }
            v.renderReport(doc); try await settled(doc)
            if place == low {
                let below = try await page(doc, "document.getElementById('report-results').getBoundingClientRect().bottom<innerHeight-12") as? Bool
                precondition(below == true, "\(label): the click is below the editable region")
            }
            let before = try await shape(doc)
            try await click(doc, place)
            precondition(doc.reportUndo.isEmpty && doc.reportEntries!.allSatisfy { $0.editedBody == nil }, "\(label): a click alone changes nothing")
            press(words)
            let seen = try await reaches(doc, expected)
            precondition(seen == expected, "\(label), then typing: \(seen)")
            // The page tells the app a moment after it has changed.
            func held() -> Bool { doc.reportEntries!.contains { $0.editedBody?.replacingOccurrences(of: "&nbsp;", with: " ").contains(words) == true } }
            let told = Date().addingTimeInterval(8)
            while !held() && Date() < told { try await Task.sleep(nanoseconds: 60_000_000) }
            precondition(held() && doc.reportUndo.count == 1, "\(label): the words are in the report \(held()), as one step of Undo, \(doc.reportUndo.count)")
            _ = try await page(doc, "StatsDirectReportEditor.command('undo')")
            let undone = try await reaches(doc, before)
            precondition(undone == before, "\(label), Undo: \(undone)")
            v.remove(doc)
        }
        // The line that a click opened and left empty is not saved with a change elsewhere in the result.
        let left = v.makeReport(); left.reportEditing = true
        left.reportEntries = [ReportEntry(id: "place-0", title: "Kept result", operation: "", body: title + chart, record: nil)]
        v.renderReport(left); try await settled(left); try await click(left, low)
        let opened = try await shape(left)
        precondition(opened == "h3:Kept result chart p:", "a line is open below the chart: \(opened)")
        _ = try await page(left, "(()=>{const t=document.querySelector('#report-results h3').firstChild,s=getSelection();s.collapse(t,t.length)})()")
        press("s")
        let changed = try await reaches(left, "h3:Kept results chart p:")
        let deadline = Date().addingTimeInterval(8)
        while left.reportEntries![0].editedBody == nil && Date() < deadline { try await Task.sleep(nanoseconds: 60_000_000) }
        let body = left.reportEntries![0].editedBody ?? "none"
        precondition(changed == "h3:Kept results chart p:" && body.contains("Kept results") && body.hasSuffix("</svg>"), "a line left empty is not saved: \(body.suffix(200))")
        v.remove(left)
        // A new report has the keyboard and its caret from the start, also when the keyboard was outside the tabs (in Help or the AI pane).
        let elsewhere = NSTextField(frame: NSRect(x: 4, y: 4, width: 120, height: 22))
        v.window.contentView!.addSubview(elsewhere); v.window.makeFirstResponder(elsewhere)
        defer { elsewhere.removeFromSuperview() }
        v.newReport()
        let fresh = v.active!
        precondition(fresh.kind == "report" && fresh.reportEntries?.isEmpty == true, "a new report is in front")
        try await settled(fresh)
        press(words)
        let typed = try await reaches(fresh, "p:" + words)
        precondition(typed == "p:" + words, "typing in a new report without a click: \(typed), in the other field \(elsewhere.stringValue)")
        v.remove(fresh)
        print("PASS: typing after a click anywhere on the page, on a chart and beside one, and in a new report without a click"); fflush(stdout)
    }
}
