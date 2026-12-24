import AppKit
import WebKit
import CryptoKit

extension GraphicalChecks {
    static func editorChecks(_ v: Viewer, _ editor: GraphicalModelsEditor, _ doc: Document) async throws {
        let web = editor.web
        let fixtures = Bundle.main.resourceURL!.appendingPathComponent("GraphicalFixtures")
        let temp = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory:true)
        try FileManager.default.createDirectory(at:temp,withIntermediateDirectories:false)
        defer { try? FileManager.default.removeItem(at:temp) }
        let record = ProcessInfo.processInfo.environment["STATSDIRECT_GRAPH_RESULTS"].map { URL(fileURLWithPath:$0) }
        func capture(_ name:String) async throws {
            guard let record else { return }
            let picture = try await web.takeSnapshot(configuration:nil)
            guard let image = picture.tiffRepresentation, let png = NSBitmapImageRep(data:image)?.representation(using:.png,properties:[:])
            else { throw failure("No image") }
            try png.write(to:record.appendingPathComponent(name+".png"))
        }
        func test(_ name:String, input:String = "") async throws {
            let common = try String(contentsOf:fixtures.appendingPathComponent("ui-common.js"),encoding:.utf8)
            let body = try String(contentsOf:fixtures.appendingPathComponent("ui-"+name+".js"),encoding:.utf8)
            let reply = try await web.callAsyncJavaScript(common+"\n"+body+"\nreturn passed;",
                 arguments:["input":input],in:nil,contentWorld:.page)
            guard let results = reply as? [String], !results.isEmpty else { throw failure("No results from "+name) }
            for item in results { try check(true,item) }
        }
        func encode() async throws -> String {
            guard let text = try await js(web,"return statsDirectDAG.encode()") as? String else { throw failure("Encoding") }
            return text
        }
        func readDiagram(_ url:URL) async throws {
            let text = try editor.read(url)
            _ = try await web.callAsyncJavaScript("statsDirectDAG.openText(text);return true",arguments:["text":text],in:nil,contentWorld:.page)
        }
        func dragNode() async throws {
            // AppKit events go only to the in-process test window.
            guard let window=editor.window,
                  let point = try await js(web, """
                    const r=document.querySelector('[data-node="practice"]').getBoundingClientRect();
                    return [r.left+r.width/2,r.top+r.height/2];
                    """) as? [Double], point.count==2 else { throw failure("Missing Practice box") }
            let before=try await encode()
            let first=web.convert(NSPoint(x:point[0],y:web.isFlipped ? point[1] : web.bounds.height-point[1]),to:nil)
            for (n,type) in [NSEvent.EventType.leftMouseDown,.leftMouseDragged,.leftMouseDragged,.leftMouseUp].enumerated() {
                let dest=NSPoint(x:first.x+Double(min(n,2))*11, y:first.y-Double(min(n,2))*15)
                guard let evt=NSEvent.mouseEvent(with:type,location:dest,modifierFlags:[],timestamp:ProcessInfo.processInfo.systemUptime,
                    windowNumber:window.windowNumber,context:nil,eventNumber:n,clickCount:1,pressure:n==3 ? 0 : 1) else { throw failure("Could not make mouse event") }
                window.sendEvent(evt)
            }
            try await wait("AppKit drag") { try await js(web,"const p=JSON.parse(statsDirectDAG.encode()).nodes[2];return p.x>360&&p.y>218;") as? Bool == true }
            editor.command("undo")
            try await wait("AppKit Undo") { try await encode()==before }
            try check(true,"AppKit mouse drag moves Practice and native Undo restores the exact graph")
        }
        try await test("headings")
        try await test("coaching")
        try await capture("coaching")
        try await dragNode()
        try await test("pending")
        try await test("editing")
        try await test("invalid")
        // A tab made narrow, as Help or AI Assist beside it can in a small window: the diagram is stacked above the two side panels.
        let kept=web.frame, least:CGFloat=420
        web.setFrameSize(NSSize(width:least,height:kept.height))
        try await wait("narrow tab") {try await js(web,"return window.innerWidth") as? Double==Double(least)}
        try await test("narrow")
        try await capture("narrow")
        web.frame=kept
        try await wait("tab as before") {try await js(web,"return window.innerWidth") as? Double==Double(kept.width)}
        v.remove(doc)
        let studyURL = temp.appendingPathComponent("Coaching study.xlsx")
        try FileManager.default.copyItem(at:fixtures.appendingPathComponent("Coaching study.xlsx"),to:studyURL)
        let initial=try Data(contentsOf:studyURL)
        let study=try await load(v,studyURL)
        editor.show()
        try await wait("Coaching editor") {editor.inFront && editor.window?.isKeyWindow == true}
        for (name,digest) in [
            ("windows-origin","dcf7a999d9c1dfd0f6546d8d14a07bfeb14a1624bebc38b195e2880bfb3545e8"),
            ("mac-origin","80debf84e85d2ace21d7c59c329febc9be969d249b9a6d0cde155a4cba2082fd"),
            ("windows-return","fc7c7f3a4fae30036069e7ab2d7a7956d3ed44a0bcd34f30e76a5994607f1030")] {
            let url=fixtures.appendingPathComponent(name+".json")
            let original=try Data(contentsOf:url)
            try check(SHA256.hash(data:original).map {String(format:"%02x",$0)}.joined()==digest,"Exact "+name+" SHA-256")
            try await readDiagram(url)
            try await test("review",input:name)
            try check(Data(try await encode().utf8)==original,name+" its links are found with every field and the exact JSON bytes kept")
            if name=="windows-origin" {try await test("windows")}
            let output = (record ?? temp).appendingPathComponent(name=="windows-origin" ? "mac-return.json" : name+"-saved.json")
            let text=try await encode()
            try editor.write(text,to:output,chosen:ChosenName(output))
            try await readDiagram(output)
            try check(try await encode()==text,"Saved "+name+" diagram reopens identically with no loss of Unicode, signed coordinates or links")
            try await wait("the links of the reopened "+name) {
                try await js(web,"return JSON.parse(statsDirectDAG.encode()).nodes.filter(n=>n.link).every(n=>statsDirectDAG.place(n.id)==='same')") as? Bool==true
            }
            try check(try await encode()==text && !editor.changed,"Reopened "+name+" finds its columns again, which is no change to the diagram")
        }
        try await test("review",input:"windows-return")
        try await capture("roundtrip")
        guard let svg=try await js(web,"return statsDirectDAG.svg()") as? String else {throw failure("No SVG")}
        let svgFile=(record ?? temp).appendingPathComponent("graph.svg")
        try editor.write(svg,to:svgFile,chosen:ChosenName(svgFile))
        try check(svg.contains("Practice – Windows") && !svg.contains("Coaching study.xlsx") && !svg.contains("script") &&
            NSImage(contentsOf:svgFile) != nil, "SVG renders and contains the display label without source filename or executable content")
        let stale=temp.appendingPathComponent("stale.json"), free=ChosenName(stale)
        try Data("other writer".utf8).write(to:stale)
        var rejected=false
        do {try editor.write(try await encode(),to:stale,chosen:free)} catch {rejected=true}
        let after=try String(contentsOf:stale,encoding:.utf8)
        try check(rejected && after=="other writer","A newly competing file is kept intact")
        try check(try Data(contentsOf:studyURL)==initial && !study.gridDirty && study.gridVersion==0,"Workbook remains byte-identical and clean")
        _ = try await js(study.web,"statsDirectGrid.setCellText({col:2,row:0,text:'Changed practice'});return true;")
        try await test("changed")
        try await linkChecks(v,editor,study,studyURL,capture)
        try await test("sample")
        try await capture("linked")
        try await wait("edited mark on model") {editor.changed}
        let marked=editor.document?.title==GraphicalModelsEditor.caption+" *"
        try check(marked && v.graphicalModels===editor, "A changed graph is visibly marked as unsaved")
    }
}
