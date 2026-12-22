import Foundation
import CryptoKit

/// One approved question. A new conversation receives the same bounded, consent-filtered
/// history as the other snapshot providers. Work IQ already has that history on a verified
/// continuation. In either case the current snapshots travel intact, with this turn's R IDs.
///
/// A long conversation carries on as on Windows (5.4.13, CopilotContinuation.cs). Once the approved history is at one of
/// its limits (40 messages with the question, or 60,000 characters) the oldest message leaves with each new question, so
/// what an earlier conversation was given can no longer be matched whole. The question then starts a new conversation
/// with the latest complete pairs alone, up to ten of them and 30,000 characters, and the questions after it continue
/// that one until its own rows reach a limit.
@MainActor struct CopilotTurn {
    /// No prompt, workbook cells, approval or service conversation ID is persisted.
    struct Session {
        let id: String
        let turn: Int
        let grant: UUID
        let scope: SHA256.Digest
        let history: SHA256.Digest
        /// Above zero only after a new start at a history limit: the rows that start supplied and those of each turn since.
        let windowRows: Int
        /// The reference material this service conversation already holds in full. True for what went with its first message.
        let references: [SHA256.Digest:Bool]
    }
    /// One request: the conversation it continues, if any, and the earlier rows that conversation holds as it goes.
    struct Plan {
        let session: Session?
        let body: Data
        fileprivate let rows: [[String:String]]
        fileprivate let supplied: SHA256.Digest?
    }
    /// Windows' sentence for a question that needs the menu list its conversation already has.
    static let unchangedList = "Use the unchanged StatsDirect menu list supplied at the start of this conversation."
    /// The same, where the list went with a later question of the conversation (on the Mac a conversation can continue
    /// from an ordinary question to one about methods).
    static let unchangedListEarlier = "Use the unchanged StatsDirect menu list supplied earlier in this conversation."
    private let scope: SHA256.Digest?
    private let history: [[String:String]]
    private let atLimit: Bool
    private let snapshots: [[String:Any]]
    private let question: String
    private let guidance: String
    private let reference: String

    private static func digest(_ value: Any) throws -> SHA256.Digest {
        SHA256.hash(data:try JSONSerialization.data(withJSONObject:value,options:[.sortedKeys]))
    }
    private static func length(_ rows: [[String:String]]) -> Int { rows.reduce(0) { $0 + ($1["text"]?.count ?? 0) } }
    // A question about older turns can need the whole approved window (Windows' HistoryRequest).
    private static let historyRequest = try! NSRegularExpression(pattern:
        #"\b(earlier|previously|originally|recap|conversation|chat history|discussion|so far|"#
        + #"(?:at|from) the (?:very )?(?:start|beginning)|(?:everything|all) (?:that )?(?:we|I|you) (?:have )?(?:discussed|asked|covered|said)|"#
        + #"(?:first|second|original|prior|previous|past|all|oldest|last \d+) (?:turns?|messages?|questions?|replies|reply|answers?|responses?|examples?|steps?|results?)|"#
        + #"(?:turn|message|question|answer|response) (?:number )?\d+)\b"#, options:[.caseInsensitive])

    init(question: String, purpose: ChatGPTTutor.Purpose, messages: [[String:String]], instructions: String,
         reference: String, notes: [String], worksheetScope: ChatGPTTutor.WorksheetScope?, context: ApprovedAIContext) throws {
        guard !question.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty else { throw ChatGPTTutor.Failure(message:"Enter a question.") }
        guard messages.last?["role"] == "user", messages.last?["text"]?.utf8.elementsEqual(question.utf8) == true else {
            throw AIDataFailure.changed
        }
        let single = worksheetScope == .questionOnly
        guard !single || (context.records.isEmpty && notes.isEmpty) else { throw AIDataFailure.changed }
        self.question = question
        snapshots = context.records
        let history = single ? [] : ApprovedAIContext.recent(question:question,messages:messages)
        self.history = history
        let atLimit = history.count == 39 || question.count + Self.length(history) >= 60_000
        self.atLimit = atLimit
        // Only whole pairs can be matched later: an answer before each question, counted back from this one, and an
        // even number of them unless a limit has cut the first.
        let paired = history.reversed().enumerated().allSatisfy { $1["role"] == ($0 % 2 == 0 ? "assistant" : "user") }
            && (history.count % 2 == 0 || atLimit)
        // At a limit a question about the earlier conversation has the whole approved window, in a conversation of its own.
        let wantsHistory = atLimit
            && Self.historyRequest.firstMatch(in:question,range:NSRange(question.startIndex...,in:question)) != nil
        // This is the host's complete, approved context before the prompt is shortened.
        // A changed recipient, document, range, answer, permission or clipped history
        // cannot be hidden by the shortening. The host must opt in for every turn.
        // A Work IQ conversation continues only while nothing is shared: no cells, no result and none of the program's
        // own lines (Windows CopilotScope).
        if let key = context.conversationKey, !single, context.records.isEmpty, notes.isEmpty, paired, !wantsHistory {
            scope = try Self.digest([key.uuidString, context.conversationRevision ?? "", purpose.serviceName,
                                     worksheetScope?.instructions ?? "", instructions, reference, notes,
                                     Self.comparableSnapshots(context.records)] as [Any])
        } else { scope = nil }
        let compact = try SnapshotGuidance(provider:.copilot, question:question, purpose:purpose, messages:messages, history:history,
                                          instructions:instructions, reference:reference,
                                          notes:notes, snapshots:context.records, currentOnly:single)
        self.guidance = compact.text
        self.reference = compact.reference
    }

    /// Every worksheet read generates a fresh ID. Ignore only that ID and its exact
    /// assignment target when comparing snapshots. Keep the values, types, column
    /// names, R vectors and every other byte of the approved records in the check.
    private static func comparableSnapshots(_ records: [[String:Any]]) -> [[String:Any]] {
        records.map { record in
            guard let id = record["datasetId"] as? String, UUID(uuidString:id) != nil,
                  let code = record["rCode"] as? String, let binding = code.range(of:".statsdirect_data[[\"" + id + "\"]] <- setNames(")
            else { return record }
            var copy = record
            copy["datasetId"] = "<turn>"
            copy["rCode"] = code.replacingCharacters(in:binding,with:".statsdirect_data[[\"<turn>\"]] <- setNames(")
            return copy
        }
    }

    /// How this question goes: on in the conversation `session` describes, when that conversation holds exactly the rows
    /// the approved history now ends with, or else in a new one.
    func plan(after session: Session?, grant: UUID) throws -> Plan {
        let supplied = reference.isEmpty ? nil : try Self.digest([reference])
        if let session, let scope, session.grant == grant, session.scope == scope, !history.isEmpty,
           atLimit == (session.windowRows > 0) {
            // After a new start at a limit the conversation holds the rows of that start and of each turn since. One
            // older row must still be in the approved history: without it the limit may have cut into those rows.
            let keep = atLimit ? session.windowRows : history.count
            let held = Array(history.suffix(keep))
            if !(atLimit && keep >= history.count), try Self.digest(held) == session.history {
                // The conversation already has every earlier message. It keeps the instructions on each question, and has
                // the reference material again only when it is not what the conversation was given before.
                if let supplied, let atStart = session.references[supplied] {
                    let list = reference.contains("\n" + WorksheetAIPane.methodListHeading + "\n")
                    let note = list ? (atStart ? Self.unchangedList : Self.unchangedListEarlier) : nil
                    return Plan(session:session, body:try body(rows:[], reference:"", note:note), rows:held, supplied:nil)
                }
                return Plan(session:session, body:try body(rows:[], reference:reference, note:nil), rows:held, supplied:supplied)
            }
        }
        var rows = history
        if scope != nil, atLimit {
            // The latest complete pairs, leaving at least one older row in the approved history.
            var kept = 0, length = question.count
            while kept < 20, kept + 2 < history.count {
                length += Self.length(Array(history[(history.count - kept - 2)..<(history.count - kept)]))
                if length > 30_000 { break }
                kept += 2
            }
            rows = Array(history.suffix(kept))
        }
        return Plan(session:nil, body:try body(rows:rows, reference:reference, note:nil), rows:rows, supplied:supplied)
    }

    func completed(_ plan: Plan, id: String, turn: Int, grant: UUID, answer: String) -> Session? {
        // A subsequent request must start over if applying the history limits
        // or normalising the answer has changed what is available locally.
        let rows = plan.rows
        guard let scope, rows.count + 2 <= 39, question.count <= 8_000, answer.count <= 8_000,
              answer.count < 60_000 - question.count - Self.length(rows),
              !answer.contains(".statsdirect_data"), ConversationRScript.joinSplitBrackets(answer).utf8.elementsEqual(answer.utf8),
              let sent = try? Self.digest(rows + [["role":"user","text":question],["role":"assistant","text":answer]])
        else { return nil }
        var references = plan.session?.references ?? [:]
        if let supplied = plan.supplied, references[supplied] == nil { references[supplied] = plan.session == nil }
        return Session(id:id,turn:turn,grant:grant,scope:scope,history:sent,
                       windowRows:atLimit ? rows.count + 2 : 0,references:references)
    }

    /// The whole approved request, as a conversation that holds nothing yet would have it.
    func whole() throws -> Data { try body(rows:history, reference:reference, note:nil) }

    private func body(rows: [[String:String]], reference: String, note: String?) throws -> Data {
        let material: [String:Any] = ["earlierMessages":rows, "approvedSnapshots":snapshots,
                                      "reference":reference, "currentQuestion":question]
        let json = try JSONSerialization.data(withJSONObject:material,options:[.sortedKeys])
        return try CopilotClient.body(prompt:guidance + "\n" + (note.map { $0 + "\n" } ?? "") + String(decoding:json,as:UTF8.self))
    }
}
