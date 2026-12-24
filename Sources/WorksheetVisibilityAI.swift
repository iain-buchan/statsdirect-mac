import Foundation

@MainActor extension Viewer {
    /// A visible range can shrink or grow without changing a cell. Treat both as
    /// a change of scope, including Undo, so reapproval cannot replay old values.
    func worksheetVisibilityChanged(_ doc: Document) {
        guard doc.kind == "grid", documents.contains(where: { $0 === doc }) else { return }
        worksheetAI?.worksheetVisibilityChanged(doc)
        let shared = aiSharing.accepts([doc.id])
        if shared {
            // The session revision guards Script and Report turns. Its history
            // revision guards earlier messages and Learning's stored receipts.
            aiSharing.revoke()
            scriptAI.sessionSharingChanged()
        }
        for lesson in documents where lesson.kind == "learn" && lesson.learningSourceID != "__none__" {
            // Approval can be on its way to disk and not granted yet. Stop the
            // pending request too, before it can authorise the previous view.
            if shared || lesson.learningSourceID.isEmpty || lesson.learningSourceID == doc.id {
                stopLearningReply(lesson)
                refreshLearningWorkspace(lesson)
            }
        }
    }
}
