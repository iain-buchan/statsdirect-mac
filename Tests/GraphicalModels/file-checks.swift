import AppKit
import UniformTypeIdentifiers
import WebKit

/// Diagrams as files of their own, and the headings of the selected columns (Windows 5.4.17: tests/GraphicalModels/FileChecks.cs).
extension GraphicalChecks {
    /// The file panels the editor would have shown, as they were set up, and the place each is answered with.
    final class Panels {
        var asked: [String] = []
        var answer: URL?
    }

    static func words(_ web: WKWebView, _ id: String) async throws -> String {
        try await js(web, "return document.getElementById('" + id + "').textContent") as? String ?? ""
    }
    static func clickPage(_ web: WKWebView, _ id: String) async throws {
        _ = try await js(web, "document.getElementById('" + id + "').click();return true")
    }
    static func rename(_ web: WKWebView, _ title: String) async throws {
        let script = "const t=document.getElementById('title');t.value=title;t.dispatchEvent(new Event('change'));return true"
        _ = try await web.callAsyncJavaScript(script, arguments: ["title": title], in: nil, contentWorld: .page)
    }
    /// What the page holds: the diagram's name, its file's name and whether it has unsaved changes.
    static func held(_ web: WKWebView) async throws -> String {
        let script = "const k=statsDirectDAG.kept();return JSON.parse(statsDirectDAG.encode()).title+'|'+k.file+'|'+k.changed"
        return try await js(web, script) as? String ?? ""
    }
    /// Answers the page's question by the value of one of its buttons, and returns the question with its buttons.
    static func answerPage(_ web: WKWebView, _ value: String) async throws -> String {
        let reply = try await web.callAsyncJavaScript("""
            const panel=document.getElementById('dialog'), from=performance.now();
            while(!panel.open) {
              if(performance.now()-from>7000) throw Error('No question');
              await new Promise(resolve=>setTimeout(resolve,25));
            }
            const buttons=[...document.getElementById('actions').children];
            const words=document.getElementById('question').textContent+' | '+document.getElementById('detail').textContent+' | '+
              buttons.map(b=>b.textContent).join(',');
            const button=buttons.find(b=>b.value===value);
            if(!button) throw Error('No answer '+value);
            const closed=new Promise(resolve=>panel.addEventListener('close',resolve,{once:true}));
            button.click();
            await closed;
            return words;
            """, arguments: ["value": value], in: nil, contentWorld: .page)
        return reply as? String ?? ""
    }
    /// Watches for the page's next save request. `saveSeen` then answers with the request and StatsDirect's reply, once the
    /// page has taken the reply.
    static func watchSave(_ web: WKWebView) async throws {
        _ = try await js(web, """
            const bridge=Object.getPrototypeOf(window.webkit.messageHandlers.graphicalModels), send=bridge.postMessage;
            window.saveSeen=new Promise(resolve=>{
              bridge.postMessage=function(request) {
                const answer=send.call(this,request);
                if(request.action==='save') {
                  bridge.postMessage=send;
                  const told=got=>({file:request.file,another:request.another===true,name:got?got.name:'',token:got?got.file:'',done:!!got});
                  answer.then(got=>setTimeout(()=>resolve(told(got)),0),error=>resolve({failed:String(error.message||error)}));
                }
                return answer;
              };
            });
            return true;
            """)
    }
    static func saveSeen(_ web: WKWebView) async throws -> [String: Any] {
        let reply = try await js(web, """
            const late=new Promise((_,refuse)=>setTimeout(()=>refuse(Error('No save request')),10000));
            return await Promise.race([window.saveSeen,late]);
            """)
        return reply as? [String: Any] ?? [:]
    }

    /// These checks may close the editor they are given, and answer the one the rest of the suite goes on with: a new, unchanged
    /// diagram with no file.
    static func fileChecks(_ v: Viewer, _ first: GraphicalModelsEditor) async throws -> GraphicalModelsEditor {
        var editor = first
        var web = editor.web
        let caption = GraphicalModelsEditor.caption
        let files = FileManager.default
        let base = files.temporaryDirectory.resolvingSymlinksInPath()
        let folder = base.appendingPathComponent("diagram-files-" + UUID().uuidString, isDirectory: true)
        try files.createDirectory(at: folder, withIntermediateDirectories: false)
        defer { try? files.removeItem(at: folder) }
        let panels = Panels()
        let answering: (NSSavePanel) -> URL? = { panel in
            let kind = panel is NSOpenPanel ? "open" : "save"
            let types = panel.allowedContentTypes.map { $0.identifier }.joined(separator: ",")
            let own = panel.directoryURL?.resolvingSymlinksInPath().path == folder.path
            // An open panel has a name field too, which nobody sees.
            let name = panel is NSOpenPanel ? "" : panel.nameFieldStringValue
            panels.asked.append([kind, types, name, own ? "own folder" : "any folder"].joined(separator: "|"))
            return panels.answer
        }
        editor.panelAnswer = answering
        func text(_ url: URL) throws -> String { try String(contentsOf: url, encoding: .utf8) }
        func encoded() async throws -> String { try await js(web, "return statsDirectDAG.encode()") as? String ?? "" }
        func note() async throws -> String { try await words(web, "subtitle") }

        let long = String(repeating: "x", count: 90)
        let names: [(String, String)] = [("Kept study", "Kept study"), ("", "Causal diagram"), ("Untitled", "Causal diagram"),
                                         ("Untitled diagram", "Causal diagram"), (" a/b:c\n. ", "abc"), (long, String(long.prefix(80)))]
        try check(names.allSatisfy { GraphicalModelsEditor.suggestedName($0.0) == $0.1 },
                  "The name offered for a diagram's file is its title, as far as a file can be named by it, or Causal diagram")

        // A diagram with no file: Save diagram asks for a name, and a cancelled panel changes nothing.
        let blank = try await note()
        guard let fixture = Bundle.main.url(forResource: "windows-return", withExtension: "json", subdirectory: "GraphicalFixtures") else {
            throw failure("Missing return file")
        }
        let source = try editor.read(fixture)
        _ = try await web.callAsyncJavaScript("statsDirectDAG.openText(text);return true", arguments: ["text": source], in: nil, contentWorld: .page)
        let loose = try await note()
        try await rename(web, "Kept study")
        try await wait("the unsaved note") { try await note() == "Unsaved changes" && editor.changed }
        try check(blank == "Causal diagram" && loose == "Not saved as a file" && !editor.hasFile,
                  "Under the toolbar a new diagram, a diagram with no file and one with unsaved changes each say what they are")
        try await watchSave(web)
        try await clickPage(web, "save")
        let cancelled = try await saveSeen(web)
        let asksOnce = panels.asked == ["save|public.json|Kept study.json|any folder"]
        let nothing = cancelled["done"] as? Bool == false && cancelled["file"] as? String == "" && cancelled["another"] as? Bool == false
        let empty = try files.contentsOfDirectory(atPath: folder.path).isEmpty
        let still = try await note() == "Unsaved changes" && editor.changed && !editor.hasFile
        try check(asksOnce && nothing && empty && still,
                  "Save diagram asks for a name the first time, offering the diagram's title, and a cancelled panel writes nothing and keeps the edits unsaved")

        // The first save writes the file; later saves go to the same file without asking.
        let one = folder.appendingPathComponent("Kept study.json")
        panels.answer = one
        try await watchSave(web)
        try await clickPage(web, "save")
        let firstSave = try await saveSeen(web)
        guard let token = firstSave["token"] as? String else { throw failure("No file token") }
        try await wait("the saved state") { !editor.changed && editor.hasFile }
        let written = try text(one) == (try await encoded())
        let named = firstSave["name"] as? String == "Kept study.json" && panels.asked.count == 2
        let told = try await note() == "Saved · Kept study.json"
        let said = try await words(web, "notice") == "Saved Kept study.json."
        let plain = editor.document?.title == caption && menuTitle(v, #selector(Viewer.saveDocument)) == "Save Diagram"
        try check(written && named && told && said && plain,
                  "The first save writes the diagram to the chosen file: the tab is unmarked, the file is named under the toolbar and File ▸ Save needs no name")
        let page = try await js(web, "return statsDirectDAG.encode()+JSON.stringify(statsDirectDAG.kept())") as? String ?? "/"
        let hidden = UUID(uuidString: token) != nil && !page.contains(folder.lastPathComponent) && !page.contains("/")
        try check(hidden, "The page knows its file by a token and a name: it never learns the folder")

        try await rename(web, "Kept study 2")
        try await wait("the unsaved note with the file") { try await note() == "Unsaved changes · Kept study.json" && editor.changed }
        let marked = editor.document?.title == caption + " *"
        try await watchSave(web)
        v.saveDocument()
        let again = try await saveSeen(web)
        try await wait("saved again") { !editor.changed }
        let same = again["file"] as? String == token && again["token"] as? String == token && again["another"] as? Bool == false
        let kept = try text(one) == (try await encoded()) && text(one).contains("Kept study 2")
        let quiet = panels.asked.count == 2
        let resaved = try await note() == "Saved · Kept study.json"
        try check(marked && same && kept && quiet && resaved, "With a file of its own, File ▸ Save writes to the same file and asks for nothing")

        // Save As asks for another name, beside the diagram's own file, and the diagram is then that file's.
        let two = folder.appendingPathComponent("Second copy.json")
        let before = try Data(contentsOf: one)
        panels.answer = two
        try await watchSave(web)
        v.saveDocumentAs()
        let copy = try await saveSeen(web)
        guard let second = copy["token"] as? String else { throw failure("No second token") }
        let offered = panels.asked.count == 3 && panels.asked[2] == "save|public.json|Kept study.json|own folder"
        let other = copy["another"] as? Bool == true && copy["name"] as? String == "Second copy.json" && second != token
        let copied = try await encoded()
        let both = try Data(contentsOf: one) == before && text(two) == copied
        let moved = try await note() == "Saved · Second copy.json"
        try check(offered && other && both && moved,
                  "File ▸ Save As asks for another name, offering the diagram's own name and folder, and leaves the first file as it was")
        try await rename(web, "Kept study 3")
        try await wait("an edit to the copy") { editor.changed }
        try await watchSave(web)
        try await clickPage(web, "save")
        let third = try await saveSeen(web)
        let follows = third["file"] as? String == second && panels.asked.count == 3
        let apart = try Data(contentsOf: one) == before && text(two).contains("Kept study 3")
        try check(follows && apart, "After Save As, Save diagram writes to the new file, and the first file is no longer the diagram's")
        panels.answer = nil
        let stray = try await js(web, """
            const request={action:'save',text:statsDirectDAG.encode(),title:'Stray',file:'made-up',another:false};
            return await window.webkit.messageHandlers.graphicalModels.postMessage(request);
            """) as? Bool
        let unknown = stray == false && panels.asked.count == 4 && panels.asked[3] == "save|public.json|Stray.json|any folder"
        let pair = try files.contentsOfDirectory(atPath: folder.path).sorted() == ["Kept study.json", "Second copy.json"]
        try check(unknown && pair, "A file token that StatsDirect did not give names no file: a name is asked for, and nothing is written without one")

        // Open diagram asks about unsaved changes first, and then the diagram is its file's.
        let returned = folder.appendingPathComponent("windows-return.json")
        try files.copyItem(at: fixture, to: returned)
        try await rename(web, "Changed before open")
        try await wait("an edit before Open") { editor.changed }
        try await clickPage(web, "open")
        let question = try await answerPage(web, "")
        let asks = question == "Discard unsaved changes? | Save the diagram first if you want to keep your edits. | Cancel,Discard"
        let stays = try await held(web) == "Changed before open|Second copy.json|true"
        try check(asks && stays && panels.asked.count == 4, "Open diagram asks before unsaved changes are lost, and Cancel keeps them and opens no panel")
        panels.answer = returned
        try await clickPage(web, "open")
        _ = try await answerPage(web, "yes")
        try await wait("the opened file") { try await held(web).hasSuffix("|windows-return.json|false") }
        try await wait("the opened state") { !editor.changed && editor.hasFile }
        let panel = panels.asked.count == 5 && panels.asked[4].hasPrefix("open|public.json||")
        let exact = try await encoded() == source
        let fresh = try await note() == "Saved · windows-return.json"
        let unmarked = try await js(web, "return JSON.parse(statsDirectDAG.encode()).nodes.every(n=>['','closed'].includes(statsDirectDAG.place(n.id)))") as? Bool == true
        let noticed = try await words(web, "notice") == "Opened windows-return.json."
        if !(panel && exact && fresh && unmarked && noticed) {
            print("OPENED: \(panel) \(exact) \(fresh) \(unmarked) \(noticed) \(panels.asked.last ?? "") | \(try await words(web, "notice"))")
        }
        try check(panel && exact && fresh && unmarked && noticed,
                  "Discard opens the chosen file exactly as it was written, names it under the toolbar and says nothing about columns whose workbook is not open")
        try await watchSave(web)
        try await clickPage(web, "save")
        let direct = try await saveSeen(web)
        let straight = direct["done"] as? Bool == true && direct["name"] as? String == "windows-return.json" && panels.asked.count == 5
        try check(straight && (try Data(contentsOf: returned)) == Data(source.utf8), "A diagram that was opened from a file saves to that file, byte for byte")
        let stranger = folder.appendingPathComponent("not-a-diagram.json")
        try Data("{\"format\":\"Other\",\"nodes\":[]}".utf8).write(to: stranger)
        panels.answer = stranger
        try await clickPage(web, "open")
        try await wait("the refusal") {
            try await js(web, "return document.getElementById('notice').classList.contains('warn')") as? Bool == true && panels.asked.count == 6
        }
        let onScreen = try await encoded()
        let unchanged = try await held(web).hasSuffix("|windows-return.json|false") && onScreen == source
        try check(unchanged, "A file that is no diagram is refused by Open diagram, and the diagram on screen stays, with its file")

        // File ▸ Open: a diagram file opens in the Graphical models tab, as Open diagram opens it.
        v.openDocumentURLs([two])
        try await wait("the file from the File menu") { try await held(web) == "Kept study 3|Second copy.json|false" }
        let front = v.active === editor.document && v.documents.count == 1 && panels.asked.count == 6
        let fromMenu = try await note()
        try check(front && fromMenu == "Saved · Second copy.json", "File ▸ Open opens a diagram file in the Graphical models tab, with no panel of the editor's")
        try await rename(web, "Changed before File Open")
        try await wait("an edit before File Open") { editor.changed }
        v.openDocumentURLs([one])
        let fileQuestion = try await answerPage(web, "")
        let refused = try await held(web) == "Changed before File Open|Second copy.json|true"
        try check(fileQuestion.hasPrefix("Discard unsaved changes? | ") && refused, "File ▸ Open asks the same question, and Cancel keeps the diagram and its edits")
        v.openDocumentURLs([one])
        _ = try await answerPage(web, "yes")
        try await wait("the first file again") { try await held(web) == "Kept study 2|Kept study.json|false" }
        let discarded = try await note()
        try check(discarded == "Saved · Kept study.json", "Discard opens the file that was asked for")
        let broken = folder.appendingPathComponent("broken.json")
        try Data("{\"format\":".utf8).write(to: broken)
        let missing = folder.appendingPathComponent("missing.json")
        let list = folder.appendingPathComponent("a-list.json")
        try Data("[1, 2]".utf8).write(to: list)
        let notText = folder.appendingPathComponent("not-text.json")
        try Data([0x7B, 0xFF, 0xFE, 0x7D]).write(to: notText)
        let large = folder.appendingPathComponent("large.json")
        try Data(repeating: 0x20, count: (2 << 20) + 1).write(to: large)
        var reasons: [String] = []
        for refusedFile in [stranger, broken, missing, list, notText, large] {
            v.openDocumentURLs([refusedFile])
            let said = try await answerSheet(v, "OK")
            let opening = "Could not open '" + refusedFile.path + "' as a causal diagram. "
            // The alert's words are its heading and its message, each on a line of its own.
            let rest = said.components(separatedBy: opening).last ?? ""
            reasons.append(said.contains(opening) ? rest.components(separatedBy: "\n").first ?? "" : said)
        }
        let retry = "Check the file and try again."
        let noFile = "This is not a diagram file."
        let expected = ["It is not a StatsDirect causal diagram.", retry, retry, noFile, noFile, "This diagram file is larger than 2 MB."]
        let because = reasons == expected
        let intact = try await held(web) == "Kept study 2|Kept study.json|false"
        if !because { print("REASONS: \(reasons)") }
        try check(because && intact, "A file that is no diagram, one that is not JSON, one that is missing, a list, one that is not text and one over 2 MB are each refused with the reason, and the diagram stays")

        // With no Graphical models tab open, the file opens one.
        guard let tab = editor.document else { throw failure("No tab") }
        v.closeDocument(tab)
        try await wait("the tab closed") { v.graphicalModels == nil && v.documents.isEmpty }
        v.openDocumentURLs([two])
        try await wait("a new editor with the file") { v.graphicalModels?.ready == true && v.graphicalModels?.hasFile == true }
        guard let reopened = v.graphicalModels else { throw failure("No editor for the file") }
        editor = reopened
        web = editor.web
        editor.panelAnswer = answering
        try await wait("the file in the new tab") { try await held(web) == "Kept study 3|Second copy.json|false" }
        let alone = v.active === editor.document && v.documents.count == 1 && !editor.changed && editor !== first
        let inNewTab = try await note()
        try check(alone && inNewTab == "Saved · Second copy.json", "With no Graphical models tab open, File ▸ Open opens one with the diagram and its file")

        // A page that had to be loaded again keeps the diagram, its unsaved edit and its file.
        try await rename(web, "Before the reload")
        try await wait("the edit told to StatsDirect") { editor.changed }
        try await wait("the edit kept for recovery") { try await held(web) == "Before the reload|Second copy.json|true" }
        _ = try await js(web, "await new Promise(resolve=>setTimeout(resolve,0));return true")
        editor.webViewWebContentProcessDidTerminate(web)
        try await wait("the page loaded again") {
            guard editor.ready else { return false }
            return (try? await held(web)) == "Before the reload|Second copy.json|true"
        }
        try await wait("the note after the reload") { (try? await note()) == "Unsaved changes · Second copy.json" }
        try await watchSave(web)
        v.saveDocument()
        let restored = try await saveSeen(web)
        let sameFile = restored["done"] as? Bool == true && restored["name"] as? String == "Second copy.json" && panels.asked.count == 6
        try check(sameFile && (try text(two)).contains("Before the reload"), "After the page is loaded again the diagram is still its file's: Save writes there without asking")

        try await clickPage(web, "new")
        try await wait("a new diagram") { try await note() == "Causal diagram" && !editor.hasFile && !editor.changed }
        let asksAgain = menuTitle(v, #selector(Viewer.saveDocument)) == "Save Diagram…"
        try check(asksAgain && editor.document?.title == caption, "New starts a diagram with no file, and File ▸ Save asks for a name again")
        editor.panelAnswer = nil
        return editor
    }

    /// The Graphics command lists the headings of the columns that are selected in the worksheet. These checks leave one cell
    /// selected, no headings listed and the diagram empty.
    static func selectionChecks(_ v: Viewer, _ editor: GraphicalModelsEditor, _ doc: Document) async throws {
        let web = editor.web
        func select(_ script: String) async throws { _ = try await js(doc.web, "statsDirectGrid." + script + ";return true") }
        func listed() async throws -> String {
            try await js(web, """
                const scope=document.getElementById('scope');
                const names=[...document.querySelectorAll('#headings button')].map(b=>b.dataset.column+':'+b.querySelector('span').textContent+(b.disabled?'!':''));
                return names.join(' ')+' | '+(scope.hidden?'':scope.textContent)+' | '+document.getElementById('row').value;
                """) as? String ?? ""
        }
        /// The Graphics menu's command, chosen with the workbook in front.
        func choose() async throws {
            v.tabs.selectTabViewItem(doc.item)
            try await wait("the workbook in front") { v.active === doc }
            v.showGraphicalModels()
            try await wait("the diagram in front") { editor.inFront }
        }
        /// The same request once more, awaited, for a selection that lists nothing.
        func settle() async throws {
            _ = try await web.callAsyncJavaScript("await statsDirectDAG.selected(id);return true", arguments: ["id": doc.id], in: nil, contentWorld: .page)
        }
        let revision = doc.gridVersion

        try await select("selectCells({x:2,y:3,width:1,height:1})")
        try await choose()
        try await settle()
        let none = try await listed()
        try check(none.hasPrefix(" |  | "), "One selected cell is no choice of columns: the command lists no headings")

        try await select("selectColumns([[1,4]])")
        try await choose()
        try await wait("the selected columns") { try await listed() == "B:Coaching C:Practice D:Exam score | 3 columns from your worksheet selection · Only row 1 | 1" }
        let status = try await words(web, "notice")
        let unasked = try await js(web, "return !document.getElementById('dialog').open") as? Bool == true
        let told = status == "The columns you selected are listed under Column headings. Click one to add it, or choose Add remaining."
        try check(told && unasked && !doc.gridDirty && doc.gridVersion == revision,
                  "Graphical models lists the headings of the selected columns with no further request, and leaves the worksheet as it was")
        try await clickPage(web, "remaining")
        try await wait("the added columns found") {
            try await js(web, "return JSON.parse(statsDirectDAG.encode()).nodes.every(n=>statsDirectDAG.place(n.id)==='same')") as? Bool == true
        }
        let linked = try await js(web, """
            const nodes=JSON.parse(statsDirectDAG.encode()).nodes;
            return nodes.map(n=>n.label+'@'+n.link.workbook+'/'+n.link.sheet+'/'+n.link.column+n.link.row).join(' ');
            """) as? String
        try await clickPage(web, "undo")
        let undone = try await js(web, "return JSON.parse(statsDirectDAG.encode()).nodes.length") as? Int == 0
        let expected = ["Coaching@Headings.xlsx/Study/B1", "Practice@Headings.xlsx/Study/C1", "Exam score@Headings.xlsx/Study/D1"]
        try check(linked == expected.joined(separator: " ") && undone, "Add remaining makes variables of the listed columns, each linked to its column")

        // Columns added with Command held from the cell where the cursor stood: the cell is not a column of the selection.
        try await select("selectCells({x:6,y:8,width:1,height:1})")
        try await select("selectColumns([[1,2],[3,4]],true)")
        try await choose()
        try await wait("the columns without the cursor's cell") {
            try await listed() == "B:Coaching D:Exam score | 2 columns from your worksheet selection · Only row 1 | 1"
        }
        try check(true, "The cell where the cursor stood when columns were added with Command held is not listed as a column")
        // The other readers of the selection leave that cell out too: an analysis, AI Assist and the worksheet's data for R.
        let readers = try await js(doc.web, """
            const one=fn=>{ try { return fn(); } catch(error) { return 'refused: '+error.message; } };
            const grid=statsDirectGrid, read=()=>JSON.stringify([one(()=>grid.analysisSource()),one(()=>grid.worksheetAISelection()),
              one(()=>grid.aiSelectionFingerprint()),one(()=>grid.worksheetRImport())]);
            const column={x:1,y:0,width:1,height:13}, cursor={x:6,y:8,width:1,height:1};
            grid.selectCells(column);
            const alone=read();
            grid.selectCells(cursor);
            grid.selectCells({...column,stack:[cursor]});
            const added=read();
            grid.selectCells(column);
            grid.selectCells({...cursor,stack:[column]});
            const chosen=read();
            return [alone===added, alone!==chosen, alone.length>40&&!alone.includes('refused')];
            """) as? [Bool]
        try check(readers == [true, true, true],
                  "An analysis, AI Assist and the data for R read a column added to the cursor's cell as the column alone; a cell chosen after the column stays")

        try await select("selectCells({x:0,y:3,width:5,height:1})")
        try await choose()
        try await wait("the selected row") {
            try await listed() == "A:12.375 B:TRUE C:12,375 D:FALSE E:1.25e-8 | 5 columns from your worksheet selection · Only row 4 | 4"
        }
        try check(true, "A selection within one row lists those cells as the headings, and the row is shown")
        let shown = try await listed()
        try await select("selectCells({x:0,y:1,width:5,height:1})")
        try await choose()
        try await settle()
        let after = try await listed()
        try check(after == shown, "A selection in a hidden row lists nothing: no cell of a hidden row is read")

        try await select("selectColumns([[7,11]])")
        try await choose()
        try await wait("the skipped columns") {
            try await listed() == "H:Hidden! I:Merged! J:Merged! K:Formula! | 0 columns from your worksheet selection · 4 skipped · Only row 1 | 1"
        }
        let warned = try await js(web, """
            const line=document.getElementById('notice');
            return line.classList.contains('warn')&&line.textContent.startsWith('No usable headings in the columns you selected.');
            """) as? Bool == true
        try check(warned, "Hidden, merged and formula headings of selected columns are listed as skipped, with the reason and no value")

        // Refresh lists the columns that are selected now.
        try await select("selectColumns([[4,5]])")
        try await clickPage(web, "refresh")
        try await wait("the selection after Refresh") { try await listed() == "E:Survey reply | 1 column from your worksheet selection · Only row 1 | 1" }
        try check(true, "Refresh lists the headings of the columns that are selected in the worksheet now")

        try await select("selectCells({x:0,y:5,width:1,height:1})")
        _ = try await js(web, "document.getElementById('row').dispatchEvent(new Event('input'));return true")
        try await settle()
        let cleared = try await listed().hasPrefix(" |  | ")
        let empty = try await js(web, "return JSON.parse(statsDirectDAG.encode()).nodes.length") as? Int == 0
        try check(cleared && empty && !editor.changed && !doc.gridDirty && doc.gridVersion == revision,
                  "Listing headings changes neither the worksheet nor the diagram")
    }
}
