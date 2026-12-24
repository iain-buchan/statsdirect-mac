import AppKit
import WebKit

/// Windows 5.4.19: the app looks where the columns of a diagram's links are, and the user confirms nothing.
extension GraphicalChecks {
    static func linkChecks(_ v: Viewer, _ editor: GraphicalModelsEditor, _ study: Document, _ file: URL,
                           _ capture: (String) async throws -> Void) async throws {
        let web = editor.web
        func set(_ doc: Document, _ column: Int, _ text: String) async throws {
            _ = try await doc.web.callAsyncJavaScript("statsDirectGrid.setCellText({col:col,row:0,text:text});return true;",
                                                      arguments: ["col": column, "text": text], in: nil, contentWorld: .page)
        }
        /// Each linked variable's place in words, and whether the diagram has unsaved changes.
        func links() async throws -> String {
            try await js(web, """
                return JSON.parse(statsDirectDAG.encode()).nodes.filter(n=>n.link)
                    .map(n=>n.link.workbook+'!'+n.link.sheet+'!'+n.link.column+':'+statsDirectDAG.place(n.id)).join(' ')+' | '+statsDirectDAG.kept().changed;
                """) as? String ?? ""
        }
        func wanted(_ what: String, _ columns: String, _ workbook: String = "Coaching study.xlsx", _ states: String = "same same same same same", changed: Bool = false) async throws {
            let expected = zip(columns, states.split(separator: " ")).map { "\(workbook)!Study!\($0):\($1)" }.joined(separator: " ") + " | \(changed)"
            var now = ""
            for _ in 0..<280 { now = try await links(); if now == expected { return }; try await Task.sleep(nanoseconds: 25_000_000) }
            throw failure(what + ": " + now)
        }
        func words(_ id: String) async throws -> String { try await js(web, "return document.getElementById('\(id)').textContent") as? String ?? "" }
        func hidden(_ id: String) async throws -> Bool { try await js(web, "return document.getElementById('\(id)').hidden") as? Bool ?? false }
        func open() async throws {
            guard let url = Bundle.main.url(forResource: "windows-return", withExtension: "json", subdirectory: "GraphicalFixtures") else { throw failure("Missing return file") }
            let text = try editor.read(url)
            _ = try await web.callAsyncJavaScript("statsDirectDAG.openText(text);return true", arguments: ["text": text], in: nil, contentWorld: .page)
        }

        try await set(study, 2, "Practice")
        try await open()
        try await wanted("a diagram opened beside its workbook", "ABCDE")
        try check(try await hidden("relink"), "A diagram whose workbook is open is linked to its columns without a question")

        // A column that moved is found by its heading, and the diagram follows without counting as changed.
        try await set(study, 3, "Spare"); try await set(study, 5, "Exam score")
        try await wanted("a moved column", "ABCFE")
        let caption = try await js(web, "return document.querySelector('[data-node=\"exam\"]').textContent") as? String ?? ""
        try check(caption.contains("F · Outcome") && !editor.changed, "A column that moved is found by its heading, the diagram shows its new letter, and has no unsaved change")
        try await set(study, 3, "Exam score"); try await set(study, 5, "Spare")
        try await wanted("the column moved back", "ABCDE")

        // Undo after a move goes back to the user's last edit, with the link where the column is now.
        _ = try await js(web, "document.getElementById('variable').click();const s=document.getElementById('selected');s.value='survey';s.dispatchEvent(new Event('change'));const l=document.getElementById('label');l.value='Reply';l.dispatchEvent(new Event('change'));return true")
        try await set(study, 4, "Spare"); try await set(study, 6, "Survey reply")
        try await wanted("a move after an edit", "ABCDG", changed: true)
        _ = try await js(web, "document.getElementById('undo').click();return true")
        try await wanted("Undo after a move", "ABCDG")
        let label = try await js(web, "return JSON.parse(statsDirectDAG.encode()).nodes[4].label") as? String
        try check(label == "Survey reply", "Undo takes back the edit and not the column's move")
        try await set(study, 4, "Survey reply"); try await set(study, 6, "Spare")
        try await wanted("the second column moved back", "ABCDE")

        // A heading that is there twice is not chosen for the user.
        try await set(study, 2, "Hours"); try await set(study, 5, "Practice"); try await set(study, 6, "Practice")
        try await wanted("a heading that stands twice", "ABCDE", "Coaching study.xlsx", "same same changed same same")
        try await capture("not-found")
        guard let item = try await js(web, "return statsDirectDAG.reportItem()") as? [String: Any] else { throw failure("No report item") }
        let page = try GraphicalReport.html(item)
        try check(page.contains("Study!C1 (not found)") && page.contains("Study!D1<") && page.contains("Columns not found in the workbook: Practice – Windows."),
                  "A report marks the column that is not found, and names it below the table")
        try await set(study, 2, "Practice"); try await set(study, 5, "Spare"); try await set(study, 6, "Spare")
        try await wanted("the heading in its place again", "ABCDE")

        // Whichever workbook is in front: the links are found in the one that they name.
        let copy = file.deletingLastPathComponent().appendingPathComponent("Second study.xlsx")
        try FileManager.default.copyItem(at: file, to: copy)
        v.openExcelURL(copy)
        try await wait("the second workbook") {
            guard let doc = v.active, doc.workbookName == copy.lastPathComponent else { return false }
            return doc.gridPageReady && !doc.gridUnavailable && doc.pendingWorkbook == nil && !doc.web.isLoading
        }
        guard let second = v.active else { throw failure("Missing second workbook") }
        try await wanted("the workbook behind another", "ABCDE")
        try check(v.active === second, "With another workbook in front, the links are found in the workbook that they name")

        // Two open workbooks of one name: each link takes the first in which its column is found, the one in front first.
        second.workbookName = "Coaching study.xlsx"
        try await set(second, 0, "Baseline")
        try await wanted("a column that only the workbook behind has", "ABCDE")
        try await set(second, 0, "Prior score")
        second.workbookName = "Second study.xlsx"; editor.workbooksChanged()
        try await wanted("the two names apart again", "ABCDE")

        // A workbook saved under another name while the designer is open is still the diagram's workbook.
        study.workbookName = "Renamed study.xlsx"; editor.workbooksChanged()
        try await wanted("the workbook's new name", "ABCDE", "Renamed study.xlsx")
        try check(!editor.changed, "A workbook that is saved under another name stays linked, by its new name")

        // Its workbook closed: nothing is marked, and the workbook in front with the same headings is offered.
        v.remove(study)
        try await wanted("the workbook in front offered", "ABCDE", "Renamed study.xlsx", "here here here here here")
        let offer = try await words("relink"), marks = try await js(web, "return document.getElementById('canvas').textContent.includes('not found')") as? Bool
        let shown = try await hidden("relink")
        let line = try await words("notice")
        try check(!shown && offer == "Link to Second study.xlsx" && marks == false && line == "Renamed study.xlsx is not open. To use the same columns in Second study.xlsx, choose Link to Second study.xlsx.",
                  "The workbook in front that has the same headings is offered with one button, and no column is marked")
        try await capture("relink")
        _ = try await js(web, "document.getElementById('relink').click();return true")
        try await wanted("linked to the workbook in front", "ABCDE", "Second study.xlsx", changed: true)
        let said = try await words("notice"), gone = try await hidden("relink")
        try check(gone && said == "5 variables linked to Second study.xlsx.", "Link to moves the links to the workbook in front, as one change of the user's")
        _ = try await js(web, "document.getElementById('undo').click();return true")
        try await wanted("Undo of the link", "ABCDE", "Renamed study.xlsx", "here here here here here")
        v.remove(second)
        try await wanted("no workbook open", "ABCDE", "Renamed study.xlsx", "closed closed closed closed closed")
        _ = try await js(web, "document.getElementById('variable').click();const s=document.getElementById('selected');s.value='exam';s.dispatchEvent(new Event('change'));return true")
        let info = try await words("linkInfo"), ended = try await words("notice")
        try check(ended == "The workbook of the linked columns is not open." && info == "Renamed study.xlsx / Study / D1 · Exam score. This workbook is not open.", "With no workbook open the link says where the column was, and that the workbook is not open")
        // The checks that follow want an unsaved edit, and the study open again.
        _ = try await js(web, "const l=document.getElementById('label');l.value='Exam result';l.dispatchEvent(new Event('change'));return true")
        try await wait("the edit noted") { editor.changed }
        _ = try await load(v, file)
        editor.show()
        try await wait("the designer in front again") { editor.inFront && editor.window?.isKeyWindow == true }
    }
}
