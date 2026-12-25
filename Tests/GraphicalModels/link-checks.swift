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
        func wanted(_ what: String, _ columns: String, _ workbook: String = "Coaching study.xlsx", _ states: String = "same same same same same", changed: Bool = false, marked: Int = -1) async throws {
            // The link of a deleted column whose place another linked column has now: a mark stands before its workbook's name.
            let each = zip(columns, states.split(separator: " ")).enumerated().map { i, link in
                (i == marked ? "Missing column · " : "") + "\(workbook)!Study!\(link.0):\(link.1)"
            }
            let expected = each.joined(separator: " ") + " | \(changed)"
            var now = ""
            for _ in 0..<280 { now = try await links(); if now == expected { return }; try await Task.sleep(nanoseconds: 25_000_000) }
            throw failure(what + ": " + now)
        }
        /// The page has looked at the open workbooks once more, also where that changes nothing in the links. The first call lets the look start.
        func looked() async throws {
            _ = try await js(web, "return true")
            try await wait("the look at the open workbooks") { try await js(web, "return !document.getElementById('refresh').disabled") as? Bool == true }
        }
        func words(_ id: String) async throws -> String { try await js(web, "return document.getElementById('\(id)').textContent") as? String ?? "" }
        /// What Workbook links on the Total effect tab says, or nothing when it is not shown.
        func panel() async throws -> String { try await js(web, "return document.getElementById('bookLinks').hidden?'':[...document.querySelectorAll('#bookLinks p')].map(p=>p.textContent).join(' ')") as? String ?? "" }
        let onlyLinks = " The adjustment sets do not depend on the links."
        func hidden(_ id: String) async throws -> Bool { try await js(web, "return document.getElementById('\(id)').hidden") as? Bool ?? false }
        func open() async throws {
            guard let url = Bundle.main.url(forResource: "windows-return", withExtension: "json", subdirectory: "GraphicalFixtures") else { throw failure("Missing return file") }
            let text = try editor.read(url)
            _ = try await web.callAsyncJavaScript("statsDirectDAG.openText(text);return true", arguments: ["text": text], in: nil, contentWorld: .page)
        }

        try await set(study, 2, "Practice")
        try await open()
        try await wanted("a diagram opened beside its workbook", "ABCDE")
        let quiet = try await panel()
        let unasked = try await hidden("relink")
        try check(unasked && quiet.isEmpty, "A diagram whose workbook is open is linked to its columns without a question")

        // A column that moved is found by its heading, and the diagram follows without counting as changed.
        try await set(study, 3, "Spare"); try await set(study, 5, "Exam score")
        try await wanted("a moved column", "ABCFE")
        let caption = try await js(web, "return document.querySelector('[data-node=\"exam\"]').textContent") as? String ?? ""
        let moved = try await words("notice")
        try check(caption.contains("F · Outcome") && !editor.changed && moved == "1 linked column has moved in the worksheet. Its link follows it.",
                  "A column that moved is found by its heading, the diagram shows its new letter, and has no unsaved change")
        try await set(study, 3, "Exam score"); try await set(study, 5, "Spare")
        try await wanted("the column moved back", "ABCDE")

        // Another column gets the heading of a linked one: the link stays, and the variable's details say that there are two (Windows 5.4.20).
        let twin = ". Another column in this row has the same heading. Check that column C is the one you want."
        _ = try await js(web, "document.getElementById('variable').click();const s=document.getElementById('selected');s.value='practice';s.dispatchEvent(new Event('change'));return true")
        let one = try await words("linkInfo")
        try await set(study, 5, "Practice")
        try await wait("the sentence about a second column with the heading") { try await words("linkInfo") == one + twin }
        try await wanted("a link beside a second column with its heading", "ABCDE")
        try await set(study, 5, "Spare")
        try await wait("the sentence gone with the second column") { try await words("linkInfo") == one }
        try check(!editor.changed && !one.contains("Another column"), "A second column with the heading of a linked one is pointed out in the variable's details, and only while it is there")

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
        try await set(study, 5, "Practice"); try await set(study, 6, "Practice"); try await set(study, 2, "Hours")
        try await wanted("a heading that stands twice", "ABCDE", "Coaching study.xlsx", "same same changed same same")
        let why = try await words("notice"), listed = try await panel(), noOffer = try await hidden("relink")
        let named = "The linked column of Practice – Windows (Study!C1) was not found. To link again, choose Read headings and drag the right heading onto the variable." + onlyLinks
        if listed != named { print("PANEL: " + listed) }
        try check(why == "1 linked column was not found. See Workbook links." && listed == named && noOffer,
                  "Workbook links on the Total effect tab names the column that is not found, and says how to link it again")
        _ = try await js(web, "document.getElementById('total').click();return true")
        try await capture("not-found")
        guard let item = try await js(web, "return statsDirectDAG.reportItem()") as? [String: Any] else { throw failure("No report item") }
        let page = try GraphicalReport.html(item)
        try check(page.contains("Study!C1 (not found)") && page.contains("Study!D1<") && page.contains("Linked columns not found in the worksheet: Practice – Windows."),
                  "A report marks the column that is not found, and names it below the table")
        try await set(study, 2, "Practice"); try await set(study, 5, "Spare"); try await set(study, 6, "Spare")
        try await wanted("the heading in its place again", "ABCDE")
        let back = try await words("notice"), cleared = try await panel()
        try check(back == "Every linked column is found." && cleared.isEmpty, "With the heading back, the panel goes and the line below the diagram says so")

        // A deleted column: the next linked column takes its place, and two links of a diagram never share one (Windows' file rule).
        try await set(study, 2, "Exam score"); try await set(study, 3, "Survey reply"); try await set(study, 4, "Spare")
        try await wanted("a deleted column", "ABCCD", "Coaching study.xlsx", "same same changed same same", marked: 2)
        let lost = try await panel()
        guard let without = try await js(web, "return statsDirectDAG.reportItem()") as? [String: Any], let kept = try await js(web, "return statsDirectDAG.encode()") as? String else { throw failure("No diagram") }
        let reported = try GraphicalReport.html(without).replacingOccurrences(of: "<[^>]+>", with: "\n", options: .regularExpression)
        let drawing = try await js(web, "document.getElementById('variable').click();const s=document.getElementById('selected');s.value='practice';s.dispatchEvent(new Event('change'));return document.body.innerText") as? String ?? ""
        try check(lost == named && !editor.changed && !lost.contains("Missing") && !reported.contains("Missing column") && !drawing.contains("Missing column"),
                  "When a linked column is deleted, the others follow theirs, and its variable is named as not found and never linked to the next column")
        try check(reported.contains("Study!C1 (not found)") && reported.contains("Study!C1\n") && reported.contains("Study!D1\n"), "A report lists the column that is gone and the one that is now in its place")
        _ = try await web.callAsyncJavaScript("statsDirectDAG.openText(text);return true", arguments: ["text": kept], in: nil, contentWorld: .page)
        try await wanted("the saved diagram of a deleted column", "ABCCD", "Coaching study.xlsx", "same same changed same same", marked: 2)
        let reopened = try await js(web, "return statsDirectDAG.encode()") as? String
        try check(reopened == kept, "A diagram saved in that state opens again as it was")
        try await set(study, 4, "Survey reply"); try await set(study, 3, "Exam score"); try await set(study, 2, "Practice")
        try await wanted("the deleted column back", "ABCDE")
        try check(!editor.changed, "When the column is back, its link is too")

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
        try await set(second, 0, "Prior score"); try await looked()
        // The second gets another name while the designer looks for the columns in it, which takes a third of a second here. The links
        // keep their name, which the first still has.
        _ = try await js(second.web, "const g=window.statsDirectGrid,places=g.graphicalPlaces;g.graphicalPlaces=async links=>{g.graphicalPlaces=places;await new Promise(r=>setTimeout(r,300));return places(links)};return true")
        editor.workbooksChanged(); try await Task.sleep(nanoseconds: 100_000_000)
        second.workbookName = "Second study.xlsx"; try await looked()
        editor.workbooksChanged(); try await looked()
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
        _ = try await js(web, "document.getElementById('total').click();return true")
        let line = try await panel()
        try check(!shown && offer == "Link to Second study.xlsx" && marks == false && line == "The linked columns are in Renamed study.xlsx, which is not open. Second study.xlsx has the same columns." + onlyLinks,
                  "The workbook in front that has the same headings is offered with one button, and no column is marked")
        try await capture("relink")
        _ = try await js(web, "document.getElementById('relink').click();return true")
        try await wanted("linked to the workbook in front", "ABCDE", "Second study.xlsx", changed: true)
        let said = try await words("notice"), gone = try await hidden("relink")
        let none = try await panel()
        try check(gone && none.isEmpty && said == "Linked to Second study.xlsx.", "Link to moves the links to the workbook in front, as one change of the user's")
        _ = try await js(web, "document.getElementById('undo').click();return true")
        try await wanted("Undo of the link", "ABCDE", "Renamed study.xlsx", "here here here here here")
        v.remove(second)
        try await wanted("no workbook open", "ABCDE", "Renamed study.xlsx", "closed closed closed closed closed")
        _ = try await js(web, "document.getElementById('variable').click();const s=document.getElementById('selected');s.value='exam';s.dispatchEvent(new Event('change'));return true")
        let info = try await words("linkInfo")
        _ = try await js(web, "document.getElementById('total').click();return true")
        let ended = try await panel(), nothing = try await hidden("relink")
        _ = try await js(web, "document.getElementById('variable').click();return true")
        try check(nothing && ended == "The linked columns are in Renamed study.xlsx, which is not open." + onlyLinks && info == "Renamed study.xlsx / Study / D1 · Exam score. This workbook is not open.", "With no workbook open the link says where the column was, and that the workbook is not open")
        // The checks that follow want an unsaved edit, and the study open again.
        _ = try await js(web, "const l=document.getElementById('label');l.value='Exam result';l.dispatchEvent(new Event('change'));return true")
        try await wait("the edit noted") { editor.changed }
        _ = try await load(v, file)
        editor.show()
        try await wait("the designer in front again") { editor.inFront && editor.window?.isKeyWindow == true }
    }
}
