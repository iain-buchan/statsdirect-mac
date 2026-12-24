// Compile with AISharingConsent.swift and WorksheetVisibilityAI.swift. The document
// and pane stand-ins record effects of a real host event without opening a window.
import Foundation

@MainActor final class Document {
    let id: String
    let kind: String
    var learningSourceID: String
    var learningRequestID: String?
    var stops = 0
    var refreshed = 0
    init(_ id: String, _ kind: String = "grid", source: String = "__none__") {
        self.id = id
        self.kind = kind
        learningSourceID = source
    }
}

@MainActor final class RecordingPane {
    var workbooks = [String]()
    var changed = 0
    func worksheetVisibilityChanged(_ doc: Document) { workbooks.append(doc.id) }
    func sessionSharingChanged() { changed += 1 }
}

@MainActor final class Viewer {
    var documents = [Document]()
    let aiSharing = AISharingConsent()
    let worksheetAI: RecordingPane? = RecordingPane()
    let scriptAI = RecordingPane()
    func stopLearningReply(_ doc: Document) {
        if doc.learningRequestID != nil { doc.stops += 1; doc.learningRequestID = nil }
    }
    func refreshLearningWorkspace(_ doc: Document) { doc.refreshed += 1 }
}

@main struct VisibilityTests {
    @MainActor static func main() {
        let app = Viewer(), book = Document("study"), other = Document("unrelated")
        let selected = Document("selected", "learn", source: book.id)
        let all = Document("all", "learn", source: ""), lessons = Document("none", "learn")
        app.documents = [book, other, selected, all, lessons]
        let consent = app.aiSharing
        var failures=0
        func check(_ condition: Bool, _ name: String) {
            if !condition { failures += 1 }
            print("\(condition ? "PASS" : "FAIL") \(name)")
        }
        consent.selectDataDocument(other.id)
        consent.approve([other.id, book.id])
        let revision = consent.revision, history = consent.historyRevision
        for learner in [selected, all, lessons] { learner.learningRequestID = "active" }
        app.worksheetVisibilityChanged(book)
        check(!consent.accepted && !consent.accepts([book.id]), "hiding a workbook in an approved set ends document approval")
        check(consent.revision != revision, "active reads of the previous worksheet stop")
        check(app.worksheetAI?.workbooks == [book.id], "the affected worksheet conversation is retired")
        check(app.scriptAI.changed == 1, "Script and Report are notified of the withdrawn session")
        check(selected.stops == 1 && all.stops == 1, "single and all-document Learning requests stop")
        check(lessons.stops == 0, "lessons-only requests continue")
        check(selected.refreshed == 1 && all.refreshed == 1, "Learning prompts for confirmation again")
        consent.approve([book.id])
        check(consent.accepts([book.id]) && consent.historyRevision != history, "reapproval cannot revive earlier quoted values")
        let second = consent.historyRevision
        app.worksheetVisibilityChanged(book)
        check(consent.historyRevision != second && !consent.accepted, "unhide or Undo again requires fresh context")
        selected.learningRequestID = "review"
        app.worksheetVisibilityChanged(book)
        check(selected.stops == 2, "a confirmation in flight cannot approve an old view")
        consent.selectDataDocument(book.id)
        consent.approve()
        app.worksheetVisibilityChanged(other)
        check(consent.accepts([book.id]), "a separate workbook retains its own approval")
        app.worksheetVisibilityChanged(lessons)
        app.worksheetVisibilityChanged(Document(book.id))
        check(app.worksheetAI?.workbooks.last == other.id && consent.accepts([book.id]), "non-grid and retired document events are ignored")
        if failures > 0 { exit(1) }
    }
}
