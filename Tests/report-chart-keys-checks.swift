import Cocoa
import WebKit

/// The editing keys act on the chart that was clicked last or that has the focus, and leave a chart in a line of text where it is
/// (Windows 5.4.20's editor). Clicks and keys go through the app, as a person's do.
extension ReportExportTests {
    private static func chart(_ name: String) -> String {
        "<svg xmlns='http://www.w3.org/2000/svg' width='120' height='60' viewBox='0 0 120 60'><rect width='120' height='60' fill='#ddd'/><text x='10' y='30'>\(name)</text></svg>"
    }
    /// Each block with its text; a chart is its letter in square brackets.
    @MainActor private static func shown(_ doc: Document) async throws -> String {
        let one = "c=>c.nodeType===3?c.data:c.matches('.report-media')?'['+c.querySelector('svg').textContent.trim()+']':c.localName==='br'?'':c.textContent"
        let block = "n=>n.nodeType===3?'LOOSE '+n.data:n.matches('.report-media')?one(n):n.localName+':'+[...n.childNodes].map(one).join('')"
        let script = "(()=>{const one=\(one);return [...document.querySelectorAll('#report-results>.report-entry')].flatMap(e=>[...e.childNodes].filter(n=>n.nodeType!==3||n.data.trim()).map(\(block))).join(' ')})()"
        let seen = try await doc.web.evaluateJavaScript(script) as? String ?? ""
        return seen.replacingOccurrences(of: "\u{a0}", with: " ")
    }
    @MainActor private static func reaches(_ doc: Document, _ expected: String) async throws -> String {
        let deadline = Date().addingTimeInterval(8); var seen = ""
        repeat { try await Task.sleep(nanoseconds: 60_000_000); seen = try await shown(doc) } while seen != expected && Date() < deadline
        return seen
    }
    @MainActor private static func key(_ code: CGKeyCode) {
        for down in [true, false] {
            guard let made = CGEvent(keyboardEventSource: nil, virtualKey: code, keyDown: down) else { continue }
            made.flags = []
            if let event = NSEvent(cgEvent: made) { NSApp.postEvent(event, atStart: false) }
        }
    }
    @MainActor private static func click(_ v: Viewer, _ doc: Document, chart number: Int) async throws {
        let place = "(()=>{const r=document.querySelectorAll('#report-results svg')[\(number)].getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2]})()"
        let at = try await doc.web.evaluateJavaScript(place) as! [Double]
        pressPage(v, doc.web, at: at)
    }
    /// True as soon as the page says so, whatever time a busy machine takes.
    @MainActor private static func until(_ doc: Document, _ condition: String) async throws -> Bool {
        let deadline = Date().addingTimeInterval(8)
        repeat {
            if try await doc.web.evaluateJavaScript("!!(\(condition))") as? Bool == true { return true }
            try await Task.sleep(nanoseconds: 60_000_000)
        } while Date() < deadline
        return false
    }
    @MainActor private static func report(_ v: Viewer, _ body: String) async throws -> Document {
        let doc = try await oneResult(v, body)
        for _ in 0..<50 where !(NSApp.isActive && v.window.isKeyWindow) {
            NSApp.activate(ignoringOtherApps: true); v.window.makeKeyAndOrderFront(nil)
            try await Task.sleep(nanoseconds: 100_000_000)
        }
        return doc
    }

    @MainActor static func keysOnCharts(_ v: Viewer) async throws {
        let pause: UInt64 = 250_000_000, two = chart("A") + chart("B")
        let backspace: CGKeyCode = 51, delete: CGKeyCode = 117, letter: CGKeyCode = 7, enter: CGKeyCode = 36, tab: CGKeyCode = 48, down: CGKeyCode = 125
        // One chart is selected, and the next key comes at once after a click on the other.
        let quick: [(String, CGKeyCode, String)] = [("Backspace", backspace, "[A]"), ("Delete", delete, "[A]"), ("a letter", letter, "[A] [B] p:x"), ("Return", enter, "[A] [B] p:")]
        for (name, code, expected) in quick {
            let doc = try await report(v, two)
            try await click(v, doc, chart: 0); try await settled(doc); try await Task.sleep(nanoseconds: pause)
            try await click(v, doc, chart: 1); key(code)
            let seen = try await reaches(doc, expected)
            precondition(seen == expected, "\(name) at once after a click on another chart: \(seen)")
            v.remove(doc)
        }
        // The focus on a chart, from the Tab key, while another is selected.
        for (body, expected) in [(two, "[A]"), ("<p>Words</p>" + two, "p:Words [A]")] {
            let doc = try await report(v, body)
            try await click(v, doc, chart: 0); try await settled(doc); try await Task.sleep(nanoseconds: pause)
            var focus = ""
            for _ in 0..<4 where focus != "B" {
                key(tab); try await Task.sleep(nanoseconds: pause)
                focus = try await doc.web.evaluateJavaScript("document.activeElement.matches('.report-media')?document.activeElement.querySelector('svg').textContent.trim():''") as? String ?? ""
            }
            if focus != "B" { print("NOTE: the Tab key does not reach a chart with this Mac's keyboard settings"); v.remove(doc); break }
            key(backspace)
            let seen = try await reaches(doc, expected)
            precondition(seen == expected, "Backspace with the focus on another chart than the selected one: \(seen)")
            v.remove(doc)
        }
        // Return with a chart selected in a line of text: the text after the chart goes to the next line, and the chart stays.
        let lines: [(String, String, String)] = [
            ("<p>Before " + chart("A") + " after</p>", "p:Before [A] p: after", "p:Before [A] p:xafter"),
            ("<p>Before " + chart("A") + "</p>", "p:Before [A] p:", "p:Before [A] p:x"),
            ("<p>One</p>" + chart("A") + "<p>Two</p>", "p:One [A] p: p:Two", "p:One [A] p:x p:Two")]
        for (body, broken, written) in lines {
            let doc = try await report(v, body), before = try await shown(doc)
            try await click(v, doc, chart: 0); try await settled(doc); try await Task.sleep(nanoseconds: pause)
            key(enter)
            let first = try await reaches(doc, broken)
            precondition(first == broken, "Return with a chart selected in \(before): \(first)")
            key(letter)
            let second = try await reaches(doc, written)
            precondition(second == written, "a letter after Return with a chart selected in \(before): \(second)")
            let steps = try await told(doc, steps: 2)
            precondition(steps == 2, "Return and a letter are two steps of Undo, not \(steps)")
            _ = try await doc.web.evaluateJavaScript("StatsDirectReportEditor.command('undo')")
            _ = try await reaches(doc, broken)
            _ = try await doc.web.evaluateJavaScript("StatsDirectReportEditor.command('undo')")
            let undone = try await reaches(doc, before)
            precondition(undone == before, "Undo of Return with a chart selected: \(undone)")
            v.remove(doc)
        }
        // The Down arrow from the last line of text goes below the chart that ends the report.
        let ends = try await report(v, "<h3>Kept result</h3>" + chart("A"))
        _ = try await ends.web.evaluateJavaScript("(()=>{const n=document.querySelector('#report-results h3').firstChild;document.getElementById('report-results').focus();getSelection().collapse(n,n.length)})()")
        try await settled(ends); try await Task.sleep(nanoseconds: pause)
        key(down); try await Task.sleep(nanoseconds: pause); key(letter)
        let below = try await reaches(ends, "h3:Kept result [A] p:x")
        precondition(below == "h3:Kept result [A] p:x", "the Down arrow above the last chart, then a letter: \(below)")
        v.remove(ends)
        print("PASS: keys at once after a click on another chart, with the focus on a chart, Return at a chart in a line, and Down to below the last chart"); fflush(stdout)
        try await clicksBesideASelectedChart(v)
    }

    /// To WebKit a selected chart is a caret at the nearest text. A click just there left the chart selected, and that caret was drawn as well.
    @MainActor private static func clicksBesideASelectedChart(_ v: Viewer) async throws {
        let text = "(()=>{const r=document.querySelector('#report-results p').getBoundingClientRect();return [r.right-5,r.y+r.height/2]})()"
        let low = "(()=>{const r=[...document.querySelectorAll('#report-results svg')].at(-1).getBoundingClientRect();return [r.x+r.width/2,r.bottom+60]})()"
        let caret = "getComputedStyle(document.querySelector('#report-results>.report-entry')).caretColor"
        let cases: [(String, String, String, String)] = [
            ("at the end of the text above it", "<p>Words</p>" + chart("A"), text, "p:Wordsx [A]"),
            ("below the last of two charts", chart("A") + chart("B"), low, "[A] [B] p:x")]
        for (name, body, place, expected) in cases {
            let doc = try await report(v, body)
            try await click(v, doc, chart: 0)
            let selected = try await until(doc, "document.querySelector('.report-media-selected')")
            precondition(selected, "a click marks the chart as selected")
            let sized = try await until(doc, "!document.querySelector('.report-picture-tools').hidden")
            precondition(sized, "the toolbar has the width of the selected chart")
            let hidden = try await doc.web.evaluateJavaScript(caret) as? String ?? ""
            precondition(hidden == "rgba(0, 0, 0, 0)", "no caret is drawn while a chart is selected: \(hidden)")
            // WebKit sends a press on the scroll bar as a mousedown without a selectstart.
            let gone = try await doc.web.evaluateJavaScript("document.documentElement.dispatchEvent(new MouseEvent('mousedown',{bubbles:true}));getSelection().isCollapsed") as? Bool
            precondition(gone == false, "the chart stays selected after a press on the scroll bar")
            let at = try await doc.web.evaluateJavaScript(place) as! [Double]
            _ = try await doc.web.evaluateJavaScript("window.pressed=0;document.addEventListener('click',()=>setTimeout(()=>window.pressed++));0")
            pressPage(v, doc.web, at: at)
            let pressed = try await until(doc, "window.pressed")
            precondition(pressed, "the page has the click \(name)")
            key(7)
            let seen = try await reaches(doc, expected)
            precondition(seen == expected, "a click \(name), with a chart selected, then a letter: \(seen)")
            let drawn = try await doc.web.evaluateJavaScript(caret) as? String ?? ""
            precondition(drawn != "rgba(0, 0, 0, 0)", "the caret is drawn again once no chart is selected")
            v.remove(doc)
        }
        print("PASS: a click beside a selected chart puts the caret there"); fflush(stdout)
        try await clicksBesideCharts(v)
    }
}
