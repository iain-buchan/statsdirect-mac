import Cocoa
import WebKit

/// WebKit asks the system which buttons of the mouse are down and tells the page. During these checks it hears of the test's own button.
extension NSEvent {
    nonisolated(unsafe) fileprivate static var testButtons = 0
    @objc dynamic fileprivate class func buttonsOfTheTest() -> Int { testButtons }
    fileprivate static func exchangeButtons() {
        method_exchangeImplementations(class_getClassMethod(NSEvent.self, #selector(getter: NSEvent.pressedMouseButtons))!, class_getClassMethod(NSEvent.self, #selector(NSEvent.buttonsOfTheTest))!)
    }
}

/// A click beside a chart lets go of it and puts the caret there, where what is typed next has a place: in the text on that side, or in a line that is opened
/// there (Windows' editor). Most cases, their places and expected texts are those of `BesideCharts`, `ChosenBesideCharts` and `SelectedWithTheMouse` in Windows'
/// tests/WebReports/ClickMouse.cs, which ran in Chromium, and the lines that lose their text follow its `RowsBesideCharts`. The bullets, composed text, Option
/// and Command with the deleting keys, the shortcut menu and the scroll bar are the Mac's own. WebKit gets presses, drags and keys as the app gives them. It drops
/// letters where its caret stands directly beside a chart, and tells the page of no more than the key.
extension ReportExportTests {
    private static let helpers = """
    window.cm={
      root:document.getElementById('report-results'),
      entries(){return [...this.root.querySelectorAll('.report-entry')]},
      at(i,sel,n,side){
        const entry=this.entries()[i],el=sel?entry.querySelector(sel):entry,box=el.getBoundingClientRect();let r=box;
        if(n>=0){const range=new Range(),all=el.firstChild.length;range.setStart(el.firstChild,n===all?n-1:n);range.setEnd(el.firstChild,n===all?n:n+1);
          const c=range.getBoundingClientRect();r={left:n===all?c.right:c.left,top:c.top,height:c.height};}
        let x=n>=0?r.left+0.4:box.left+Math.min(35,box.width/2),y=r.top+r.height/2;
        switch(side){
          case 'left':x=2;break;
          case 'right':x=document.documentElement.clientWidth-3;break;
          case 'end':x+=40;break; // behind the last letter of a line
          case 'below':y=innerHeight-15;if(y<=entry.getBoundingClientRect().bottom)throw Error('the end of the report is off the screen');break;
          case 'before':x=box.left-60;break;
          case 'after':x=box.right+60;break;
          case 'bullet':x=el.closest('li').getBoundingClientRect().left-10;if(el.matches('li'))y=box.top+9;break; // at the item's first line, or at the height of its chart
          case 'above':y=el.closest('.report-media').getBoundingClientRect().top+3;break; // in the frame, over the chart and under it
          case 'under':y=el.closest('.report-media').getBoundingClientRect().bottom-3;break;
        }
        if(x<0||x>=innerWidth||y<0||y>=innerHeight)throw Error('off the screen '+x+' '+y);
        return [x,y];
      },
      lines(){return this.entries().map(el=>{const c=el.cloneNode(true);c.querySelectorAll('.report-media').forEach(m=>m.replaceWith('#'));
        return [...c.childNodes].map(n=>n.textContent.replaceAll('\\u00a0',' ')).join('/')}).join('|')},
      text(){return getSelection().toString().replace(/\\s+/g,' ').trim()},
      choose(text){const walker=document.createTreeWalker(this.root,NodeFilter.SHOW_TEXT);let node;while((node=walker.nextNode())&&!node.data.includes(text));
        const range=new Range(),at=node.data.indexOf(text);range.setStart(node,at);range.setEnd(node,at+text.length);getSelection().removeAllRanges();getSelection().addRange(range)},
      put(){const walker=document.createTreeWalker(this.root,NodeFilter.SHOW_TEXT);let node;while((node=walker.nextNode())&&!node.data.includes('^'));if(!node)return false;
        const at=node.data.indexOf('^'),range=new Range();node.deleteData(at,1);
        if(node.data)range.setStart(node,at);else{range.setStartBefore(node);node.remove();}
        getSelection().removeAllRanges();getSelection().addRange(range);return true}, // the caret at the ^ of the test's text
      cut(){return StatsDirectReportEditor.cutPrepared(StatsDirectReportEditor.prepareClipboard(true).token)}, // the app's Cut without the clipboard
      saved(){return this.entries().map(el=>StatsDirectReportEditor.serialize(el)).join('')},
      tools(){return !document.querySelector('.report-picture-tools').hidden},
      chosen(){return !!this.root.querySelector('.report-media-selected')&&this.tools()},
      free(){return !this.root.querySelector('.report-media-selected')&&!this.tools()&&getSelection().isCollapsed},
      held(){const s=getSelection(),chart=this.root.querySelector('.report-media');return !!chart&&!s.isCollapsed&&s.containsNode(chart)},
      caret(){const s=getSelection(),a=document.activeElement;return [s.rangeCount,s.anchorNode?.nodeName,s.anchorOffset,s.focusNode?.nodeName,s.focusOffset,a?.id||a?.className||a?.localName].join(' ')}
    };
    window.pressed=0;window.addEventListener('click',()=>setTimeout(()=>window.pressed++),true); // at the window: the page stops a click on a chart below it
    window.menus=[];window.addEventListener('contextmenu',event=>{event.preventDefault();menus.push(cm.held());});0
    """

    @MainActor static func clicksBesideCharts(_ v: Viewer) async throws {
        NSEvent.exchangeButtons(); defer { NSEvent.exchangeButtons() }
        var checks = 0, wrong: [String] = []
        var doc: Document! = nil
        func js(_ script: String) async throws -> Any {
            do { return try await doc.web.evaluateJavaScript(script) ?? NSNull() }
            catch { throw NSError(domain: "clicks beside charts", code: 1, userInfo: [NSLocalizedDescriptionKey: "\(script.prefix(160)): \((error as NSError).userInfo["WKJavaScriptExceptionMessage"] ?? error)"]) }
        }
        /// True as soon as the page says so, whatever time a busy machine takes.
        func comes(_ condition: String, seconds: Double = 4) async throws -> Bool {
            let deadline = Date().addingTimeInterval(seconds)
            repeat {
                if try await js("!!(\(condition))") as? Bool == true { return true }
                try await Task.sleep(nanoseconds: 40_000_000)
            } while Date() < deadline
            return false
        }
        func expect(_ name: String, _ ok: Bool) async throws {
            checks += 1
            guard !ok else { return }
            let lines = try await js("cm.lines()"), caret = try await js("cm.caret()+' chosen '+cm.chosen()+' tools '+cm.tools()")
            wrong.append("\(name): \(lines) caret \(caret)"); print("OBSERVED \(wrong.last!)"); fflush(stdout)
        }
        func load(_ html: String...) async throws { try await loadAll(html) }
        func loadAll(_ html: [String]) async throws {
            if doc != nil { v.remove(doc) }
            doc = v.makeReport(); doc.reportEditing = true
            doc.reportEntries = html.enumerated().map { ReportEntry(id: "beside-\($0.offset)", title: "Result \($0.offset)", operation: "", body: $0.element, record: nil) }
            v.renderReport(doc); try await settled(doc)
            v.window.makeKeyAndOrderFront(nil); v.window.makeFirstResponder(doc.web)
            for _ in 0..<50 where !(NSApp.isActive && v.window.isKeyWindow) {
                NSApp.activate(ignoringOtherApps: true); v.window.makeKeyAndOrderFront(nil); try await Task.sleep(nanoseconds: 100_000_000)
            }
            _ = try await js(helpers)
            _ = try await js("cm.root.focus({preventScroll:true});getSelection().collapse(cm.root,0);0")
        }
        func at(_ entry: Int, _ target: String = "", _ offset: Int = -1, _ side: String = "") async throws -> [Double] {
            try await js("cm.at(\(entry),\(v.jsString(target)),\(offset),\(v.jsString(side)))") as! [Double]
        }
        func send(_ kind: NSEvent.EventType, _ place: [Double], _ count: Int = 1, _ flags: NSEvent.ModifierFlags = []) {
            let web = doc.web, y = web.isFlipped ? CGFloat(place[1]) : web.bounds.height - CGFloat(place[1])
            let event = NSEvent.mouseEvent(with: kind, location: web.convert(NSPoint(x: CGFloat(place[0]), y: y), to: nil), modifierFlags: flags, timestamp: ProcessInfo.processInfo.systemUptime,
                windowNumber: v.window.windowNumber, context: nil, eventNumber: 0, clickCount: count, pressure: kind == .leftMouseUp || kind == .rightMouseUp ? 0 : 1)!
            NSEvent.testButtons = kind == .leftMouseDown || kind == .leftMouseDragged ? 1 : kind == .rightMouseDown ? 2 : 0
            switch kind {
            case .leftMouseDown: web.mouseDown(with: event)
            case .leftMouseDragged: web.mouseDragged(with: event)
            case .rightMouseDown: web.rightMouseDown(with: event)
            case .rightMouseUp: web.rightMouseUp(with: event)
            default: web.mouseUp(with: event)
            }
        }
        func click(_ place: [Double], _ count: Int = 1) async throws {
            _ = try await js("window.pressed=0")
            for n in 1...count { send(.leftMouseDown, place, n); send(.leftMouseUp, place, n) }
            let pressed = try await comes("window.pressed>=\(count)")
            if !pressed { try await expect("the page has the click", false) }
            try await Task.sleep(nanoseconds: 40_000_000)
        }
        func drag(_ a: [Double], _ b: [Double]) async throws {
            send(.leftMouseDown, a)
            for i in 1...8 { send(.leftMouseDragged, [a[0] + (b[0] - a[0]) * Double(i) / 8, a[1] + (b[1] - a[1]) * Double(i) / 8]); try await Task.sleep(nanoseconds: 12_000_000) }
            send(.leftMouseUp, b); try await settled(doc)
        }
        func key(_ characters: String, _ code: UInt16, _ modifiers: NSEvent.ModifierFlags = []) {
            let flags = code == 125 ? modifiers.union([.function, .numericPad]) : modifiers // as the arrow keys have them
            for kind in [NSEvent.EventType.keyDown, .keyUp] {
                v.window.sendEvent(NSEvent.keyEvent(with: kind, location: .zero, modifierFlags: flags, timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: v.window.windowNumber,
                    context: nil, characters: characters, charactersIgnoringModifiers: characters, isARepeat: false, keyCode: code)!)
            }
        }
        /// By a key; without one, as dictation and the emoji panel do; or composed, as an accent and an input method do.
        func typed(_ name: String, _ lines: String, _ way: String = "typing") async throws {
            let client = doc.web as AnyObject as? NSTextInputClient, here = NSRange(location: NSNotFound, length: 0)
            switch way {
            case "typing": key("x", 7)
            case "composed text": client?.setMarkedText("k", selectedRange: NSRange(location: 1, length: 0), replacementRange: here); client?.insertText("x", replacementRange: here)
            default: client?.insertText("x", replacementRange: here)
            }
            let there = try await comes("cm.lines()===\(v.jsString(lines))")
            try await expect("\(way) after \(name), wanted \(lines)", there)
        }
        /// A click alone changes nothing: the app has no more steps of Undo than before it.
        func unchanged(_ name: String, _ steps: Int) async throws {
            try await settled(doc)
            try await expect("\(name) leaves the document unchanged, \(doc.reportUndo.count) steps of Undo", doc.reportUndo.count == steps)
        }
        func free(_ name: String, _ place: [Double], _ lines: String) async throws {
            let chosen = try await comes("cm.chosen()"), steps = doc.reportUndo.count
            try await expect("before \(name) the chart is selected", chosen)
            try await click(place)
            let gone = try await comes("cm.free()", seconds: 1.5)
            try await expect("\(name) lets go of the chart", gone)
            try await unchanged(name, steps)
            try await typed(name, lines)
        }

        let first = "<p>alpha bravo charlie</p>", second = "<p>delta echo foxtrot</p>"
        let table = "<table><tbody><tr><th>Visit</th><th>Number</th></tr><tr><td>Before</td><td>123456</td></tr></tbody></table>"
        func svg(_ style: String) -> String { "<svg xmlns='http://www.w3.org/2000/svg' width='136' height='66' style='\(style)' viewBox='0 0 136 66'><rect width='136' height='66' fill='#4753a4'/></svg>" }
        // The frame of a chart at the left begins at the chart: only a centred one has room on both sides.
        let chart = svg("margin-left:0px;margin-right:auto"), middle = svg("margin-left:auto;margin-right:auto")
        let line = "<p>\(middle)</p>", bold = "<p><b><i>delta</i> echo</b> foxtrot</p>"
        let cases: [(name: String, html: [String], entry: Int, target: String, offset: Int, side: String, typed: String)] = [
            ("a click right of a chart", [first + chart + second], 0, "svg", -1, "after", "alpha bravo charlie/#/xdelta echo foxtrot"),
            ("a click left of a chart", [first + middle + second], 0, "svg", -1, "before", "alpha bravo charliex/#/delta echo foxtrot"),
            ("a click in the right margin", [first + chart + second], 0, "svg", -1, "right", "alpha bravo charlie/#/xdelta echo foxtrot"),
            ("a click in the left margin", [first + chart + second], 0, "svg", -1, "left", "alpha bravo charliex/#/delta echo foxtrot"),
            ("a click right of a chart in a paragraph", [first + line + bold], 0, "svg", -1, "after", "alpha bravo charlie/#/xdelta echo foxtrot"),
            ("a click left of a chart in a paragraph", [first + line + bold], 0, "svg", -1, "before", "alpha bravo charliex/#/delta echo foxtrot"),
            ("a click right of the chart that ends a result", [first + chart, second], 0, "svg", -1, "after", "alpha bravo charlie/#/x|delta echo foxtrot"),
            ("a click left of the chart that begins a result", [middle + first], 0, "svg", -1, "before", "x/#/alpha bravo charlie"),
            ("a click right of the first of two charts", [first + chart + chart], 0, "svg", -1, "after", "alpha bravo charlie/#/x/#"),
            ("a click right of a chart before a table", [chart + table], 0, "svg", -1, "after", "#/x/VisitNumberBefore123456"),
            ("a click right of a chart in a line of text", ["<p>alpha\(chart)bravo</p>"], 0, "svg", -1, "after", "alpha#xbravo"),
            ("a click left of a chart in a line of text", ["<p>alpha\(middle)bravo</p>"], 0, "svg", -1, "before", "alphax#bravo"),
            // Beside such a chart there is no place for typing: Chromium misplaces or drops the letters, WebKit drops them. The caret goes to the text beside the
            // whole line, or a line is opened there.
            ("a click right of a chart that ends a line of text", ["<p>alpha\(chart)</p>"], 0, "svg", -1, "after", "alpha#/x"),
            ("a click right of two charts that end a line of text", ["<p>alpha\(chart)\(chart)</p>"], 0, ".report-media:last-child svg", -1, "after", "alpha##/x"),
            ("a click left of a chart that begins a line of text", ["<p>\(middle)bravo</p>"], 0, "svg", -1, "before", "x/#bravo"),
            ("a click below a result that ends with such a line", ["<p>alpha\(chart)</p>"], 0, "", -1, "below", "alpha#/x"),
            // A click on the heading selects the whole result, which the next letter replaces; one beside a chart in the heading does not.
            ("a click right of a chart that ends the heading", ["<h1>Title\(chart)</h1>" + second], 0, "svg", -1, "after", "Title#/xdelta echo foxtrot"),
            ("a click left of a chart that begins the heading", ["<h1>\(middle)Title</h1>" + second], 0, "svg", -1, "before", "x/#Title/delta echo foxtrot"),
            ("a click right of a chart alone in the heading", ["<h1>\(chart)</h1>" + second], 0, "svg", -1, "after", "#/xdelta echo foxtrot"),
            ("a click right of the only chart", [chart], 0, "svg", -1, "after", "#/x"),
            ("a click at the end of the text above", [first + chart], 0, "p", 19, "", "alpha bravo charliex/#"),
            ("a click in the margin beside the text above", [first + chart], 0, "p", 19, "right", "alpha bravo charliex/#"),
            ("a click at the start of the text below", [first + chart + second], 0, "p:last-child", 0, "", "alpha bravo charlie/#/xdelta echo foxtrot"),
            ("a click in the margin beside the text below", [chart + second], 0, "p", 0, "left", "#/xdelta echo foxtrot")]
        for resized in [false, true] {
            for c in cases {
                try await loadAll(c.html)
                if resized {
                    let marker = try await at(c.entry, ".report-chart-resize")
                    try await drag(marker, [marker[0] + 44, marker[1] + 22])
                    // On macOS 15 the click that ends this drag goes to the chart's frame, as the pointer has left the marker. On newer versions the test sends one there.
                    _ = try await js("cm.root.querySelector('.report-media').dispatchEvent(new MouseEvent('click',{bubbles:true,cancelable:true,detail:1,clientX:\(marker[0] + 44),clientY:\(marker[1] + 22)}));0")
                    let larger = try await comes("cm.root.querySelector('svg').getBoundingClientRect().width>150")
                    try await expect("the marker's drag makes the chart larger", larger)
                    let steps = try await told(doc, steps: 1)
                    try await expect("the marker's drag is one step of Undo, not \(steps)", steps == 1)
                } else { try await click(at(c.entry, "svg")) }
                try await free((resized ? "a drag of the marker and " : "") + c.name, at(c.entry, c.target, c.offset, c.side), c.typed)
            }
        }
        // No chart is selected: a click on the bullet of a list item that begins with a chart, in the chart's frame, in the page's margin beside it, and beside charts
        // that are alone in a line. What is typed goes in front of the chart or behind it, inside the same item, cell or quotation; beside charts that are alone
        // in a line to the text beside that line. Between two of them either end will do, as long as the letters stay together.
        let two = "<p>\(middle)\(middle)</p>", last = ".report-media:last-child svg"
        func list(_ item: String, _ next: String = "") -> [String] { [first + "<ul><li>\(item)</li>\(next)</ul>" + second] }
        func around(_ text: String) -> String { "alpha bravo charlie/\(text)/delta echo foxtrot" }
        let places: [(name: String, html: [String], target: String, side: String, typed: [String])] = [
            ("the bullet of a chart with text", list(chart + "golf", "<li>hotel</li>"), "li", "bullet", [around("x#golfhotel")]),
            ("the bullet, at the height of the chart", list(chart + "golf", "<li>hotel</li>"), "svg", "bullet", [around("x#golfhotel")]),
            ("the page's margin beside that bullet", list(chart + "golf", "<li>hotel</li>"), "svg", "left", [around("x#golfhotel")]),
            ("the frame above that chart", list(chart + "golf", "<li>hotel</li>"), "svg", "above", [around("x#golfhotel")]),
            ("the frame under that chart", list(chart + "golf", "<li>hotel</li>"), "svg", "under", [around("#xgolfhotel")]),
            ("the right of that chart", list(chart + "golf", "<li>hotel</li>"), "svg", "after", [around("#xgolfhotel")]),
            ("the bullet of a chart alone", list(chart, "<li>hotel</li>"), "svg", "bullet", [around("x#hotel")]),
            ("the frame under a chart alone in its item", list(chart, "<li>hotel</li>"), "svg", "under", [around("#xhotel")]),
            ("the bullet of a paragraph that begins with a chart", list("<p>\(chart)golf</p>"), "li", "bullet", [around("x#golf")]),
            ("the bullet of a paragraph with a chart alone", list("<p>\(chart)</p>"), "svg", "bullet", [around("x#")]),
            ("the number of a chart with a paragraph after it", [first + "<ol><li>\(chart)<p>golf</p></li></ol>" + second], "svg", "bullet", [around("x#golf")]),
            ("the bullet of the second item", list("golf", "<li>\(chart)hotel</li>"), "svg", "bullet", [around("golfx#hotel")]),
            ("the bullet in a report that is only that list", ["<ul><li>\(chart)golf</li></ul>"], "svg", "bullet", ["x#golf"]),
            ("the page's margin beside a chart in a quotation", [first + "<blockquote>\(chart)golf</blockquote>" + second], "svg", "left", [around("x#golf")]),
            ("the right of a chart alone in a quotation", [first + "<blockquote>\(chart)</blockquote>" + second], "svg", "after", ["alpha bravo charlie/#/xdelta echo foxtrot"]),
            ("the right of the first of two charts alone in a line", [first + two + second], "svg", "after", ["alpha bravo charlie/##/xdelta echo foxtrot"]),
            ("the left of the second of them", [first + two + second], last, "before", ["alpha bravo charliex/##/delta echo foxtrot"]),
            ("the place between them", [first + two + second], "svg", "under", ["alpha bravo charliex/##/delta echo foxtrot", "alpha bravo charlie/##/xdelta echo foxtrot"]),
            ("the right of the first of two charts that are the whole report", [two], "svg", "after", ["##/x"]),
            ("the left of the second of two charts that are the whole report", [two], last, "before", ["x/##"]),
            ("the page's right margin beside two charts before another result", [first + two, second], last, "right", ["alpha bravo charlie/##/x|delta echo foxtrot"]),
            ("the right of the second of three charts", [first + "<p>\(middle)\(middle)\(middle)</p>" + second], ".report-media:nth-child(2) svg", "after", ["alpha bravo charlie/###/xdelta echo foxtrot"]),
            ("the left of the second of two charts in the heading", ["<h1>\(middle)\(middle)</h1>" + second], last, "before", ["x/##/delta echo foxtrot"]),
            ("the right of the first of two charts in a list item", list(two), "svg", "after", [around("##x")]),
            ("the page's left margin beside the second of two charts in a cell", [first + "<table><tbody><tr><td>\(two)</td></tr></tbody></table>" + second], last, "left", [around("x##")])]
        for c in places {
            try await loadAll(c.html); let steps = doc.reportUndo.count
            try await click(at(0, c.target, -1, c.side))
            try await expect("a click at \(c.name) selects nothing", comes("cm.free()", seconds: 1.5)); try await unchanged("a click at \(c.name)", steps)
            key("x", 7); let there = try await comes("[\(c.typed.map(v.jsString).joined(separator: ","))].includes(cm.lines())")
            try await expect("typing after a click at \(c.name), wanted \(c.typed.joined(separator: " or "))", there)
        }
        // The selected chart shares its line with others: the letters go into the line's own text over the other charts, after them first, then before them, else into
        // a line of their own below. The caret that Return, Backspace or Delete leaves beside another chart gets the same as after a click there, and an emptied
        // line or list item keeps it.
        let keys: [String: (String, UInt16)] = ["Return": ("\r", 36), "Backspace": ("\u{7f}", 51), "Delete": ("\u{F728}", 117), "Down": ("\u{F701}", 125)]
        let three = "<p>\(middle)\(middle)\(middle)</p>", second3 = ".report-media:nth-child(2) svg"
        let onCharts: [(name: String, html: [String], target: String, keys: [String], typed: String)] = [
            ("the first of two charts alone in a line", [first + two + second], "svg", [], around("##/x")),
            ("the second of two charts alone in a line", [first + two + second], last, [], around("##/x")),
            ("the second of three charts alone in a line", [first + three + second], second3, [], around("###/x")),
            ("the first of two charts before the text of their line", [first + "<p>\(middle)\(middle)golf</p>" + second], "svg", [], around("##xgolf")),
            ("the first of two charts after the text of their line", [first + "<p>golf\(middle)\(middle)</p>" + second], "svg", [], around("golfx##")),
            ("the second of two charts after the text of their line", [first + "<p>golf\(middle)\(middle)</p>" + second], last, [], around("golfx##")),
            ("a chart before a line break", [first + "<p>\(middle)<br>golf</p>" + second], "svg", [], around("#xgolf")),
            ("the first of two charts in the heading", ["<h1>\(middle)\(middle)</h1>" + second], "svg", [], "##/x/delta echo foxtrot"),
            ("the second of two charts in a list item", list(two), last, [], around("##x")),
            ("the first of two charts in a cell", [first + "<table><tbody><tr><td>\(two)</td></tr></tbody></table>" + second], "svg", [], around("##x")),
            ("the second of two charts that end a result", [first + two, second], last, [], "alpha bravo charlie/##/x|delta echo foxtrot"),
            ("the first of two charts, then Return", [first + two + second], "svg", ["Return"], around("#/x/#")),
            ("the first of two charts before the text of their line, then Return", [first + "<p>\(middle)\(middle)golf</p>" + second], "svg", ["Return"], around("#/x/#golf")),
            ("the second of three charts, then Backspace", [first + three + second], second3, ["Backspace"], "alpha bravo charlie/##/xdelta echo foxtrot"),
            ("the second of three charts that end a report, then Delete", [first + three], second3, ["Delete"], "alpha bravo charlie/##/x"),
            ("the only chart of a list item, then Backspace", list(chart), "svg", ["Backspace"], around("x")),
            ("the second of two charts, in bold, then Delete", ["<p>alpha\(middle)<b>\(middle)</b></p>"], "b svg", ["Delete"], "alpha#/x"),
            ("the only chart of a paragraph, then Delete", [first + line + line], "svg", ["Delete"], "alpha bravo charlie/x/#")]
        for c in onCharts { for way in ["typing", "text without a key", "composed text"] {
            try await loadAll(c.html); try await click(at(0, c.target)); let on = try await comes("cm.chosen()")
            try await expect("a click selects \(c.name)", on)
            for k in c.keys { key(keys[k]!.0, keys[k]!.1); try await settled(doc) }
            try await typed(c.name, c.typed, way)
        } }
        // Two clicks where there is no word, or three: the caret stays where the first put it, and three at the end of a line select that line only.
        let clicks: [(name: String, html: [String], target: String, offset: Int, side: String, count: Int, typed: String)] = [
            ("two clicks in the margin beside a chart", [first + chart + second], "svg", -1, "left", 2, "alpha bravo charliex/#/delta echo foxtrot"),
            ("two clicks right of a chart", [first + chart + second], "svg", -1, "after", 2, "alpha bravo charlie/#/xdelta echo foxtrot"),
            ("three clicks below the chart that ends the report", [first + chart], "", -1, "below", 3, "alpha bravo charlie/#/x"),
            ("two clicks in the margin beside a line of text", [first + chart], "p", 0, "left", 2, "xalpha bravo charlie/#"),
            ("two clicks in the right margin above a chart", [first + chart + second], "p", 19, "right", 2, "alpha bravo charliex/#/delta echo foxtrot"),
            ("two clicks at the end of the text above a chart", [first + chart + second], "p", 19, "end", 2, "alpha bravo charliex/#/delta echo foxtrot"),
            ("three clicks at the end of the text above a chart", [first + chart + second], "p", 19, "end", 3, "x/#/delta echo foxtrot"),
            ("two clicks on a word above a chart", [first + chart + second], "p", 8, "", 2, "alpha x charlie/#/delta echo foxtrot"),
            ("two clicks at the end of a result", [first, second], "p", 19, "end", 2, "alpha bravo charliex|delta echo foxtrot"),
            ("three clicks at the end of a result", [first, second], "p", 19, "end", 3, "x|delta echo foxtrot")]
        for c in clicks {
            try await loadAll(c.html); let steps = doc.reportUndo.count
            try await click(at(0, c.target, c.offset, c.side), c.count); try await unchanged(c.name, steps); try await typed(c.name, c.typed)
        }
        // What is typed over a selection made with the mouse, which may begin on the page around the report, end on a chart or leave a table.
        typealias Place = (entry: Int, target: String, offset: Int, side: String)
        let whole = first + chart + second, golf = "<p>golf hotel</p>", end = "p:last-of-type", cells = "<table><tbody><tr><td>one</td><td>two</td></tr></tbody></table>"
        let over: [(name: String, html: [String], from: Place, to: Place, selected: String, keys: [String], way: String, typed: String)] = [
            ("from the text above a chart to the chart", [whole], (0, "p", 6, ""), (0, "svg", -1, ""), "bravo charlie", [], "typing", "alpha x/#/delta echo foxtrot"),
            ("from the text below a chart to the chart", [whole], (0, end, 5, ""), (0, "svg", -1, ""), "delta", [], "typing", "alpha bravo charlie/#/x echo foxtrot"),
            ("from the text above a chart to the chart", [whole], (0, "p", 6, ""), (0, "svg", -1, ""), "bravo charlie", [], "text without a key", "alpha x/#/delta echo foxtrot"),
            ("from the text above a chart to the chart", [whole], (0, "p", 6, ""), (0, "svg", -1, ""), "bravo charlie", [], "composed text", "alpha x/#/delta echo foxtrot"),
            ("from the text above a chart to the chart, then Return", [whole], (0, "p", 6, ""), (0, "svg", -1, ""), "bravo charlie", ["Return"], "typing", "alpha /x/#/delta echo foxtrot"),
            ("from the text above a chart to the text below it", [whole], (0, "p", 6, ""), (0, end, 6, ""), "bravo charlie delta", [], "typing", "alpha xecho foxtrot"),
            ("from the text above a chart to the text below it", [whole], (0, "p", 6, ""), (0, end, 6, ""), "bravo charlie delta", [], "composed text", "alpha x/echo foxtrot"),
            ("from the text of a result to a chart in the next", [first, chart + second], (0, "p", 6, ""), (1, "svg", -1, ""), "bravo charlie", [], "typing", "alpha x|#/delta echo foxtrot"),
            ("from the left margin", [whole], (0, "p", 0, "left"), (0, "p", 5, ""), "alpha", [], "typing", "x bravo charlie/#/delta echo foxtrot"),
            ("from the right margin", [whole], (0, "p", 19, "right"), (0, "p", 12, ""), "charlie", [], "typing", "alpha bravo x/#/delta echo foxtrot"),
            ("from below the report", [whole], (0, "", -1, "below"), (0, end, 6, ""), "echo foxtrot", [], "typing", "alpha bravo charlie/#/delta x"),
            ("of the last line, from its end to the chart above it", [first + line + golf], (0, end, 10, ""), (0, "svg", -1, ""), "golf hotel", [], "typing", "alpha bravo charlie/#/x"),
            ("of the last line, from its end to the chart above it", [first + line + golf], (0, end, 10, ""), (0, "svg", -1, ""), "golf hotel", [], "text without a key", "alpha bravo charlie/#/x"),
            ("of the last line, from its end to the chart above it", [first + line + golf], (0, end, 10, ""), (0, "svg", -1, ""), "golf hotel", [], "composed text", "alpha bravo charlie/#/x"),
            ("of the line between two charts, from its end to the first", [line + golf + line], (0, "p:nth-of-type(2)", 10, ""), (0, "svg", -1, ""), "golf hotel", [], "typing", "#/x/#"),
            ("of the last line, from its end to a chart that ends the line above", ["<p>alpha\(middle)</p>" + golf], (0, end, 10, ""), (0, "svg", -1, ""), "golf hotel", ["Return"], "typing", "alpha#//x"),
            ("of nothing, from the start of a line to the two charts above it", [first + "<p>\(middle)\(middle)</p>" + second], (0, "p:last-of-type", 0, ""), (0, "svg", -1, ""), "", ["Backspace"], "typing", "alpha bravo charlie/#/xdelta echo foxtrot"),
            ("of nothing, from the start of a result to the chart that ends the one before", [first + chart, chart + second], (1, "p", 0, ""), (0, "svg", -1, ""), "", ["Backspace"], "typing", "alpha bravo charlie/#|xdelta echo foxtrot"),
            ("from a table cell to the page beside it", [cells + second], (0, "td:last-child", 0, ""), (0, "td:last-child", 3, "right"), "two", [], "typing", "onex/delta echo foxtrot"),
            ("of a whole line, then Delete", [whole], (0, "p", 0, ""), (0, "p", 19, ""), "alpha bravo charlie", ["Delete"], "typing", "x/#/delta echo foxtrot"),
            ("of the last line of a result, then Delete", [first + golf, second], (0, end, 0, ""), (0, end, 10, ""), "golf hotel", ["Delete"], "typing", "alpha bravo charlie/x|delta echo foxtrot"),
            ("of a word in a line, then Delete", [first + golf], (0, "p", 6, ""), (0, "p", 11, ""), "bravo", ["Delete"], "typing", "alpha x charlie/golf hotel"),
            ("of the last word of a line, then Backspace", [first + golf], (0, "p", 12, ""), (0, "p", 19, ""), "charlie", ["Backspace"], "typing", "alpha bravo x/golf hotel"),
            ("of the first word of a line, then Delete", [first + golf], (0, "p", 0, ""), (0, "p", 5, ""), "alpha", ["Delete"], "typing", "x bravo charlie/golf hotel"),
            ("of a line within a result, then Backspace", [first + golf + second], (0, "p:nth-of-type(2)", 0, ""), (0, "p:nth-of-type(2)", 10, ""), "golf hotel", ["Backspace"], "typing", "alpha bravo charlie/x/delta echo foxtrot")]
        for c in over {
            let name = "a selection \(c.name)"
            try await loadAll(c.html); let steps = doc.reportUndo.count
            try await drag(at(c.from.entry, c.from.target, c.from.offset, c.from.side), at(c.to.entry, c.to.target, c.to.offset, c.to.side))
            let there = try await comes("cm.text()===\(v.jsString(c.selected))", seconds: 1.5), text = there ? c.selected : try await js("cm.text()")
            try await expect("\(name) has \(text), wanted \(c.selected)", there); try await unchanged(name, steps)
            for k in c.keys { key(keys[k]!.0, keys[k]!.1); try await settled(doc) }
            try await typed(name, c.typed, c.way)
        }
        // A line that keeps a chart and loses its text stays open for what is typed next, in the place of that text. Nothing of the open row is saved. Another
        // Delete takes the next chart and no more.
        let kept: [(name: String, html: [String], typed: String)] = [
            ("before the chart that begins a report", ["<p>golf hotel\(middle)</p>" + second], "x#/delta echo foxtrot"),
            ("before a chart, the whole report", ["<p>golf hotel\(middle)</p>"], "x#"),
            ("before a chart below a line of text", [first + "<p>golf hotel\(middle)</p>" + second], around("x#")),
            ("before two charts", [first + "<p>golf hotel\(middle)\(middle)</p>" + second], around("x##")),
            ("between two charts", [first + "<p>\(middle)golf hotel\(middle)</p>" + second], around("#x#")),
            ("after a chart", [first + "<p>\(middle)golf hotel</p>" + second], around("#x")),
            ("after the chart that ends a result", [first + "<p>\(middle)golf hotel</p>", second], "alpha bravo charlie/#x|delta echo foxtrot"),
            ("in bold after a chart", ["<p>\(middle)<b>golf hotel</b></p>" + second], "#x/delta echo foxtrot"),
            ("in the heading before its chart", ["<h1>golf hotel\(middle)</h1>" + second], "x#/delta echo foxtrot"),
            ("in a list item before its chart", list("golf hotel\(middle)"), around("x#")),
            ("in a list item above a list with a chart", list("golf hotel<ul><li>\(middle)</li></ul>"), around("x#")),
            ("in a cell after its chart", [first + "<table><tbody><tr><td>\(middle)golf hotel</td></tr></tbody></table>" + second], around("#x")),
            ("in a quotation before its chart", [first + "<blockquote>golf hotel\(middle)</blockquote>" + second], around("x#"))]
        for c in kept { for (how, way) in [("Backspace", "typing"), ("Delete", "text without a key"), ("Cut", "composed text")] {
            try await loadAll(c.html); _ = try await js("cm.choose('golf hotel');0"); try await Task.sleep(nanoseconds: 40_000_000)
            if how == "Cut" { _ = try await js("cm.cut()") } else { key(keys[how]!.0, keys[how]!.1) }
            try await settled(doc); let clean = try await comes("!/golf|data-report-caret|<br/.test(cm.saved())", seconds: 1.5)
            try await expect("\(how) of the text \(c.name) saves no empty row", clean); try await typed("\(how) of the text \(c.name)", c.typed, way)
        } }
        try await load(first + "<p>golf hotel\(middle)\(middle)</p>" + second); _ = try await js("cm.choose('golf hotel');0"); try await Task.sleep(nanoseconds: 40_000_000)
        for _ in 1...2 { key(keys["Delete"]!.0, keys["Delete"]!.1); try await settled(doc) }
        try await typed("Delete of the text before two charts, and again", around("x#"))
        // The keys that delete, one after the other, at the caret (^) or over the words "golf hotel". Each takes one thing, a line break, an empty line, a chart or a
        // word, with Option and Command too, and what is typed next stands at the caret. In a report without any other text a second Backspace took out every chart.
        let gap = "<p><br></p>", empty = "<p>^<br></p>", below = "<p>^delta echo</p>", title = "<h1>golf hotel</h1>\(middle)"
        let aboveChart = [first + empty + line + second], aboveTwo = [first + empty + gap + line + second], belowTwo = [first + line + gap + empty + second]
        let aboveTable = [first + empty + "<table><tbody><tr><td>\(middle)one</td><td>two</td></tr></tbody></table>" + second]
        let onlyPair = [line + golf + line], pair = [first + line + golf + line + second]
        let deleted: [(name: String, html: [String], keys: String, typed: String)] = [
            ("in the empty line above a chart", aboveChart, "Delete", "alpha bravo charliex/#/delta echo foxtrot"),
            ("in the empty line above a chart", aboveChart, "Delete Delete", "alpha bravo charlie/x/delta echo foxtrot"),
            ("in the empty line above a chart", aboveChart, "Option+Delete", "alpha bravo charliex/#/delta echo foxtrot"),
            ("at the line break before a chart", ["<p>alpha^<br>\(middle)</p>" + second], "Delete", "alphax#/delta echo foxtrot"),
            ("in the first of two empty lines above a chart", aboveTwo, "Option+Delete", "alpha bravo charlie/x/#/delta echo foxtrot"),
            ("in the last of two empty lines below a chart", belowTwo, "Option+Backspace", "alpha bravo charlie/#/x/delta echo foxtrot"),
            ("before a space and a chart", ["<p>golf^ \(middle)hotel</p>" + second], "Option+Delete", "golfx hotel/delta echo foxtrot"),
            ("after a chart and a space", ["<p>golf\(middle) ^hotel</p>" + second], "Option+Backspace", "golf xhotel/delta echo foxtrot"),
            ("in the empty line above a table that begins with a chart", aboveTable, "Option+Delete", "alpha bravo charlie/x/#onetwo/delta echo foxtrot"),
            ("at the start of the text below a chart", [first + line + below], "Command+Backspace", "alpha bravo charlie/x/delta echo"),
            ("at the start of the text below two charts", [first + chart + chart + below], "Command+Backspace", "alpha bravo charlie/#/xdelta echo"),
            ("at the start of the text below a table", [first + cells + below], "Command+Backspace", "alpha bravo charlie/onetwoxdelta echo"),
            ("within a line of text", ["<p>alpha ^bravo</p>" + second], "Command+Backspace", "xbravo/delta echo foxtrot"),
            ("over the title above the only chart", [title], "Backspace Backspace", "x/#"),
            ("over the title above the only chart", [title], "Delete Option+Backspace", "x/#"),
            ("over the title above the only chart", [title], "Delete Command+Backspace", "x/#"),
            ("over the title of two results without other text", [title, middle], "Backspace Backspace", "x/#|#"),
            ("over the text before the only chart", ["<p>golf hotel\(middle)</p>"], "Backspace Backspace", "x#"),
            ("over the text of the only list item", ["<ul><li>golf hotel\(middle)</li></ul>"], "Backspace Backspace", "x#"),
            ("over the text between the only two charts", ["<p>\(middle)golf hotel\(middle)</p>"], "Backspace Backspace", "x#"),
            ("over the text between the only two charts", ["<p>\(middle)golf hotel\(middle)</p>"], "Delete Option+Backspace", "x#"),
            ("over the line between the only two charts", onlyPair, "Backspace Backspace", "x/#"),
            ("over the line between the only two charts", onlyPair, "Backspace Option+Backspace", "x/#"),
            ("over the line between the only two charts", onlyPair, "Backspace Command+Backspace", "x/#"),
            ("over the line between two charts", pair, "Backspace Backspace", "alpha bravo charlie/x/#/delta echo foxtrot"),
            ("over the line between two charts", pair, "Backspace Backspace Down", "alpha bravo charlie/#/xdelta echo foxtrot"),
            ("over the text above a line break and a chart", ["<p>golf hotel<br>\(middle)</p>" + second], "Delete Delete", "x/#/delta echo foxtrot"),
            ("over the text between two charts in a list item", list("\(middle)golf hotel\(middle)"), "Backspace Backspace", around("x#"))]
        for c in deleted {
            let name = "\(c.keys) \(c.name)"
            try await loadAll(c.html); _ = try await js("cm.put()||cm.choose('golf hotel');0"); try await Task.sleep(nanoseconds: 40_000_000)
            for k in c.keys.split(separator: " ") {
                let part = k.split(separator: "+"), what = keys[String(part.last!)]!
                key(what.0, what.1, part.count == 1 ? [] : part[0] == "Option" ? .option : .command); try await settled(doc)
            }
            let clean = try await comes("!cm.saved().includes('data-report-caret')", seconds: 1.5); try await expect("\(name) saves no mark of an empty line", clean)
            try await typed(name, c.typed)
        }
        // Beside the last chart Backspace deletes it, and only one empty line is left. Beside the first there is nothing to delete.
        try await load(line); try await click(at(0, "svg", -1, "before")); key(keys["Backspace"]!.0, keys["Backspace"]!.1); try await settled(doc)
        try await typed("a click left of the only chart and Backspace", "x/#")
        try await load(first + line); try await click(at(0, "svg", -1, "after")); key(keys["Backspace"]!.0, keys["Backspace"]!.1); try await settled(doc)
        let one = try await comes("cm.root.querySelectorAll('[data-report-caret]').length<=1&&!cm.saved().includes('data-report-caret')")
        try await expect("a click right of the last chart and Backspace leave no marked line behind", one); try await typed("a click right of the last chart and Backspace", "alpha bravo charlie/x")
        // A line that lost all its text goes when the caret leaves it, and Undo brings the text back.
        try await load(first + golf, second); try await drag(at(0, end, 0), at(0, end, 10)); key(keys["Delete"]!.0, keys["Delete"]!.1); try await settled(doc)
        try await click(at(1, "p", 5)); let emptied = try await comes("cm.lines()==='alpha bravo charlie|delta echo foxtrot'")
        try await expect("an emptied line goes when the caret leaves it", emptied)
        _ = try await js("StatsDirectReportEditor.command('undo');0"); let undone = try await comes("cm.lines()==='alpha bravo charlie/golf hotel|delta echo foxtrot'")
        try await expect("Undo brings the text of an emptied line back", undone)
        // Beside a chart that is not selected the click does the same. A second click there opens no second line.
        try await load(first + chart, second)
        try await click(at(0, "svg", -1, "after")); try await click(at(0, "svg", -1, "after")); try await click(at(0, "svg", -1, "after"), 2)
        var ok = try await comes("cm.free()&&cm.lines()==='alpha bravo charlie/#/|delta echo foxtrot'")
        try await expect("clicks beside a chart that is not selected open one line", ok)
        try await unchanged("clicks beside a chart that is not selected", 0)
        try await click(at(1, "p", 5)); ok = try await comes("cm.lines()==='alpha bravo charlie/#|delta echo foxtrot'")
        try await expect("the opened line goes when the caret leaves it", ok)
        // A drag that starts there does not take the chart along, as it did.
        try await load(first + chart + second); try await drag(at(0, "svg", -1, "after"), at(0, "p", 6))
        ok = try await comes("cm.lines()==='alpha bravo charlie/#/delta echo foxtrot'"); try await expect("a drag from beside a chart leaves the chart where it is", ok)
        try await unchanged("a drag from beside a chart", 0)
        // The chart itself is still dragged: to the start of the text above it.
        try await click(at(0, "svg")); ok = try await comes("cm.chosen()"); try await expect("a click selects the chart that will be dragged", ok)
        try await drag(at(0, "svg"), at(0, "p", 0)); ok = try await comes("cm.lines().indexOf('#')>=0&&cm.lines().indexOf('#')<cm.lines().indexOf('charlie')")
        try await expect("a drag of the chart moves it", ok)
        // The width box of the toolbar has the keyboard when the click comes.
        try await load(first + chart + second); try await click(at(0, "svg"))
        _ = try await comes("cm.chosen()"); _ = try await js("document.querySelector('[data-format=\"pictureWidth\"]').focus();0")
        ok = try await comes("cm.tools()&&document.activeElement.dataset.format==='pictureWidth'"); try await expect("the width box belongs to the selected chart", ok)
        try await click(at(0, "p", 19)); ok = try await comes("cm.free()&&document.activeElement===cm.root")
        try await expect("a click at the text above from the width box", ok); try await typed("the width box", "alpha bravo charliex/#/delta echo foxtrot")
        // The Tab key gives the chart's frame the keyboard.
        try await load(first + chart + second); _ = try await js("cm.root.querySelector('.report-media').focus();0"); try await click(at(0, "svg", -1, "after"))
        ok = try await comes("cm.free()&&document.activeElement===cm.root"); try await expect("a click beside a chart with the keyboard", ok)
        // In a larger selection a click beside the chart puts the caret there too.
        try await load("<h1>Title</h1>" + first + chart + second); try await click(at(0, "h1", 2))
        ok = try await comes("cm.root.querySelectorAll('.report-media-selected').length===1&&!getSelection().isCollapsed")
        try await expect("a click on the heading selects the result with its chart", ok)
        try await click(at(0, "svg", -1, "after")); ok = try await comes("cm.free()"); try await expect("a click beside the chart of a selected result", ok)
        try await unchanged("a click beside the chart of a selected result", 0)
        // All of a report without any text.
        try await load(chart, chart); _ = try await js("StatsDirectReportEditor.selectAll();0")
        ok = try await comes("cm.root.querySelectorAll('.report-media-selected').length===2"); try await expect("two charts are selected", ok)
        try await click(at(1, "", -1, "below")); ok = try await comes("cm.free()"); try await expect("a click below lets go of both charts", ok)
        // A click on the chart itself, also one from assistive technology on its frame, selects it.
        try await load(first + chart + second); _ = try await js("cm.root.querySelector('.report-media').click();0")
        ok = try await comes("cm.chosen()"); try await expect("an assistive click on the frame selects the chart", ok)
        try await click(at(0, "svg", -1, "after")); try await click(at(0, "svg")); ok = try await comes("cm.chosen()"); try await expect("a click on the chart selects it again", ok)
        // The Copy and Cut of the shortcut menu need the selected chart when the menu opens. On a Mac it also opens with the Control key and the left
        // button. Here the page keeps the menu from opening.
        let presses: [(name: String, down: NSEvent.EventType, up: NSEvent.EventType, flags: NSEvent.ModifierFlags)] = [
            ("the right button", .rightMouseDown, .rightMouseUp, []), ("the Control key", .leftMouseDown, .leftMouseUp, .control)]
        for (name, down, up, flags) in presses {
            try await load(first + chart + second); try await click(at(0, "svg")); _ = try await comes("cm.chosen()")
            let on = try await at(0, "svg"); send(down, on, 1, flags); send(up, on, 1, flags)
            ok = try await comes("menus.length===1"); try await expect("\(name) asks for the shortcut menu", ok)
            ok = try await comes("menus[0]===true", seconds: 0); try await expect("the chart is selected when its shortcut menu opens, with \(name)", ok)
        }
        // The toolbar works on the selected chart, so a press there keeps it.
        func tool(_ selector: String) async throws -> [Double] {
            try await js("(()=>{const b=document.querySelector('#report-toolbar \(selector)').getBoundingClientRect();if(!b.width)throw Error('the toolbar shows no such button');return [b.x+b.width/2,b.y+b.height/2]})()") as! [Double]
        }
        try await load(first + chart + second); try await click(at(0, "svg")); _ = try await comes("cm.chosen()")
        try await click(tool("[data-format=\"pictureWidth\"]")); ok = try await comes("cm.tools()&&document.activeElement.dataset.format==='pictureWidth'")
        try await expect("a click into the width box keeps the chart", ok)
        _ = try await js("document.activeElement.select();0"); for (letter, code) in [("2", UInt16(19)), ("4", 21), ("0", 29), ("\r", 36)] { key(letter, code) }
        ok = try await comes("cm.chosen()&&Math.round(cm.root.querySelector('svg').getBoundingClientRect().width)===240")
        try await expect("a width typed in the box with Return resizes the chart and goes back to it", ok)
        key("\u{7f}", 51); ok = try await comes("cm.lines()==='alpha bravo charlie/delta echo foxtrot'"); try await expect("Backspace then takes out the selected chart", ok)

        try await pressesOnTheScrollBar(v, load: { try await loadAll([$0]) }, js: js, press: { send(.leftMouseDown, $0); send(.leftMouseUp, $0) }, click: { try await click($0) },
                                        chart: chart, comes: { try await comes($0, seconds: 2) }, expect: expect)
        v.remove(doc)
        precondition(wrong.isEmpty, "\(wrong.count) of \(checks) checks of clicks beside a chart: \(wrong.joined(separator: " ;; "))")
        print("PASS: \(checks) checks of clicks beside a chart, selected, resized or not: the caret, the typed text, drags, the marker, the width box, the shortcut menu and the scroll bar"); fflush(stdout)
    }

    /// A press on the scroll bar is no press on the page: the chart stays selected. WebKit tells the page of it as a press at that place, but starts no
    /// selection. A bar that takes no room in the page is there only for a moment after the page has scrolled.
    @MainActor private static func pressesOnTheScrollBar(_ v: Viewer, load: (String) async throws -> Void, js: (String) async throws -> Any, press: ([Double]) -> Void, click: ([Double]) async throws -> Void,
                                                         chart: String, comes: (String) async throws -> Bool, expect: (String, Bool) async throws -> Void) async throws {
        try await load("<p>alpha</p>" + chart + String(repeating: "<p>one more line</p>", count: 90))
        try await click(try await js("cm.at(0,'svg',-1,'')") as! [Double])
        let chosen = try await comes("cm.chosen()"); try await expect("a chart is selected in a long report", chosen)
        let listen = "window.told=[];for(const kind of ['pointerdown','mousedown','selectstart'])document.addEventListener(kind,e=>told.push(kind),true);"
        let bar = try await js("(()=>{\(listen)const e=document.documentElement;scrollBy(0,30);return [innerWidth-6,60,innerWidth-e.clientWidth]})()") as! [Double]
        try await Task.sleep(nanoseconds: 120_000_000)
        press([bar[0], bar[1]])
        try await Task.sleep(nanoseconds: 700_000_000)
        let seen = try await js("told.join(' ')") as? String ?? "", kept = try await comes("cm.chosen()"), onBar = !seen.contains("selectstart")
        print("NOTE: the scroll bar takes \(bar[2]) points of the page; a press there: \(seen); the chart is \(kept ? "still" : "no longer") selected"); fflush(stdout)
        if bar[2] > 0 { try await expect("a press beside the page is one on the scroll bar", onBar) }
        if onBar { try await expect("the chart stays selected after a press on the scroll bar", kept) }
    }
}
