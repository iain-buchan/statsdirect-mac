import Cocoa
import WebKit

/// A click beside a chart lets go of it and puts the caret there (Windows 5.4.33's editor). The cases, the places and the expected texts are those of
/// `BesideCharts` in Windows' tests/WebReports/ClickMouse.cs, which ran in Chromium; the edges of a line of text, the shortcut menu and the scroll bar
/// are the Mac's own. Here WebKit gets presses, drags and keys as the app gives them.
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
          case 'below':y=innerHeight-15;if(y<=entry.getBoundingClientRect().bottom)throw Error('the end of the report is off the screen');break;
          case 'before':x=box.left-60;break;
          case 'after':x=box.right+60;break;
        }
        if(x<0||x>=innerWidth||y<0||y>=innerHeight)throw Error('off the screen '+x+' '+y);
        return [x,y];
      },
      lines(){return this.entries().map(el=>{const c=el.cloneNode(true);c.querySelectorAll('.report-media').forEach(m=>m.replaceWith('#'));
        return [...c.childNodes].map(n=>n.textContent.replaceAll('\\u00a0',' ')).join('/')}).join('|')},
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
        func key(_ characters: String, _ code: UInt16) {
            for kind in [NSEvent.EventType.keyDown, .keyUp] {
                v.window.sendEvent(NSEvent.keyEvent(with: kind, location: .zero, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: v.window.windowNumber,
                    context: nil, characters: characters, charactersIgnoringModifiers: characters, isARepeat: false, keyCode: code)!)
            }
        }
        func typed(_ name: String, _ lines: String) async throws {
            key("x", 7)
            let there = try await comes("cm.lines()===\(v.jsString(lines))")
            try await expect("typing after \(name), wanted \(lines)", there)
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
            // Beside such a chart there is no place for typing: Chromium misplaces or drops the letters, WebKit drops them. On the Mac the caret goes to the line's text.
            ("a click right of a chart that ends a line of text", ["<p>alpha\(chart)</p>"], 0, "svg", -1, "after", "alphax#"),
            ("a click right of two charts that end a line of text", ["<p>alpha\(chart)\(chart)</p>"], 0, ".report-media:last-child svg", -1, "after", "alphax##"),
            ("a click left of a chart that begins a line of text", ["<p>\(middle)bravo</p>"], 0, "svg", -1, "before", "#xbravo"),
            ("a click below a result that ends with such a line", ["<p>alpha\(chart)</p>"], 0, "", -1, "below", "alphax#"),
            // A click on the heading selects the whole result, which the next letter replaces; one beside a chart in the heading does not.
            ("a click right of a chart that ends the heading", ["<h1>Title\(chart)</h1>" + second], 0, "svg", -1, "after", "Titlex#/delta echo foxtrot"),
            ("a click left of a chart that begins the heading", ["<h1>\(middle)Title</h1>" + second], 0, "svg", -1, "before", "#xTitle/delta echo foxtrot"),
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
