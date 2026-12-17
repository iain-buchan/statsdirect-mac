import Foundation

/// Memory-only approval, shared by every AI surface. No persisted preference can
/// restore it at launch. Selecting different data starts a new consent boundary.
@MainActor final class AISharingConsent {
    private(set) var dataDocumentID: String?
    private(set) var accepted = false
    private(set) var revision = 0
    private var approvedDataIDs: Set<String> = []
    // Remember an off/on transition even when it happens in another pane
    // and no question is sent while sharing is off.
    private(set) var historyRevision = 0
    var shareDocument = false { didSet { if oldValue && !shareDocument { historyRevision += 1 } } }
    var shareWorkbook = false { didSet { if oldValue && !shareWorkbook { historyRevision += 1 } } }
    @discardableResult func selectDataDocument(_ id: String?) -> Bool {
        guard dataDocumentID != id else { return false }
        dataDocumentID=id;revoke();return true
    }
    func accepts(_ dataIDs: Set<String> = []) -> Bool { accepted && dataIDs.isSubset(of:approvedDataIDs) }
    func approve(_ dataIDs: Set<String> = []) {
        accepted=true;approvedDataIDs.formUnion(dataIDs)
        if let dataDocumentID { approvedDataIDs.insert(dataDocumentID) }
    }
    func revoke() { accepted=false;approvedDataIDs=[];revision += 1;historyRevision += 1 }
}
