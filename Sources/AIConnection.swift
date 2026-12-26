import CryptoKit
import Foundation

/// Use my AI: the provider-neutral face of the app's one AI connection, shared by Worksheet AI Assist, Script AI, Report AI,
/// Learning and Help › AI Options…. ChatGPT is the first provider; the chooser lists others once their integrations exist.
/// A provider integration supplies identity, sign-in, restore and sign-out and its chat operations; StatsDirect keeps control
/// of sharing, the tools offered and R actions. The states, the recipient rule and the words are those agreed with Windows
/// for Learning host contract 2 (12 December 2026).
struct AIProvider: Equatable, Hashable {
    let id: String
    let name: String
    /// The company that receives the questions. AI Options names it beside the provider, as on Windows (12 December 2026).
    var company: String = ""
    static let chatGPT = AIProvider(id: "chatgpt", name: "ChatGPT", company: "OpenAI")
    static let claude = AIProvider(id:"claude",name:"Claude",company:"Anthropic")
    static let gemini = AIProvider(id: "gemini", name: "Google Gemini", company: "Google")
    static let copilot = AIProvider(id: "microsoftcopilot", name: "Microsoft Copilot", company: "Microsoft")
    /// The provider as AI Options lists it: "ChatGPT, from OpenAI".
    var optionTitle: String {
        if self == .gemini { return name + " (via Antigravity)" }
        if self == .copilot { return "Microsoft Copilot (work or school)" }
        if self == .claude { return "Claude (API key)" }
        return company.isEmpty ? name : name + ", from " + company
    }
    /// The providers the chooser offers, in order.
    static let available: [AIProvider] = [.chatGPT, .copilot, .claude, .gemini]
    static func named(_ id: String?) -> AIProvider? { available.first { $0.id == id } }
}

enum AIConnectionState: String, Equatable {
    /// An administrator policy turns online AI off.
    case disabled
    /// No saved sign-in, or the service refused it (expired or revoked).
    case signedOut
    /// The component must be installed or updated before the saved sign-in can be checked.
    case setup
    /// The saved sign-in is being checked.
    case restoring
    /// A browser sign-in is open.
    case signingIn
    /// Checked and ready: the only state with a recipient, and the only one in which questions are sent.
    case connected
    /// The check could not finish (network, time limit, component not starting). The saved sign-in may still be good.
    case offline
}

/// What one connection shows: the provider, the state and the account that would receive a question. The display fields are
/// for people to read only: never saved, exported, put in diagnostics or sent to the model. `recipient` binds a question, its
/// stream, tool calls and permission cards to the account that will actually receive them.
struct AIConnectionSnapshot: Equatable {
    let provider: AIProvider
    let state: AIConnectionState
    /// The account's display identity (an email address), or nil when the provider supplied none.
    let account: String?
    /// A verified workspace name, when the provider supplies one.
    let workspace: String?
    /// An opaque key for the provider account and workspace (AIRecipient). Nil unless connected.
    let recipient: String?
}

/// The connection's words, shared by every pane and AI Options so that they read the same. They are the words of Learning
/// host contract 2 (HOST-CONTRACT.md, agreed with Windows on 12 December 2026); change them there first.
enum AIConnectionText {
    static let chooseProvider = "Choose an AI provider and sign in. Your draft is kept."
    static let useMyAI = "Use my AI…"
    static func signIn(_ provider: AIProvider) -> String { "Sign in to \(provider.name)…" }
    static func setUp(_ provider: AIProvider) -> String { "Set up \(provider.name)…" }
    static func connecting(_ provider: AIProvider) -> String { "Connecting to \(provider.name)…" }
    static func finishSignIn(_ provider: AIProvider) -> String { "Finish \(provider.name) sign-in…" }
    static let retry = "Retry"
    static let disabled = "AI restricted by policy"
    /// Google Gemini, in Windows' words (5.4.12).
    static let geminiReview = "Google may review shared content. Leave out confidential information. Earlier messages are not sent again."
    static let geminiDocuments = "Gemini receives your current question. Worksheet AI automatically shares the unchanged public Example workbook, but asks before it first reads a report. Other documents require confirmation. Shared names and excerpts may be included. Earlier messages and lessons stay here. Leave out confidential or identifying information."
    static let geminiLearning = " Google may review shared content. Leave out confidential information and anything that could identify someone. Each question starts a new chat."
    static let copilotContext = "Copilot may also use Microsoft 365 content you can access."
    static let snapshotWorkbooks = "Sharing includes workbook names. With one workbook, Send includes the selected block of cells, or the whole worksheet in view when no block is selected, with the sheet name and row 1 headings. At most 4,000 cells in up to 32 columns are sent."
    static func snapshotDocuments(_ provider: AIProvider) -> String {
        provider.name + " receives the shared document names and may receive excerpts of shared scripts, output and reports."
    }
    /// What a provider without StatsDirect's tools is sent, said wherever sharing is confirmed. Empty for ChatGPT.
    static func snapshotSharing(_ provider: AIProvider) -> String {
        if provider == .chatGPT { return "" }
        let extra = provider == .copilot ? " " + copilotContext : provider == .gemini ? " " + geminiReview : ""
        return " " + snapshotWorkbooks + extra
    }
    static let disabledHelp = "Online AI is disabled by your organisation. Local analysis, R, lessons and help remain available."

    /// "{A} ({W})", without the brackets when there is no workspace name; nil without an account to show.
    static func identity(_ snapshot: AIConnectionSnapshot) -> String? {
        let account = snapshot.account?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        guard !account.isEmpty else { return nil }
        let workspace = snapshot.workspace?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        return workspace.isEmpty ? account : "\(account) (\(workspace))"
    }
    /// "Send to ChatGPT as {A} ({W})." Said on hover, keyboard focus and to VoiceOver by every Send.
    static func send(_ snapshot: AIConnectionSnapshot) -> String {
        if snapshot.provider == .claude { return "Send to Claude using the saved API key." }
        guard let who = identity(snapshot) else { return "Send to \(snapshot.provider.name). Account details unavailable." }
        return "Send to \(snapshot.provider.name) as \(who)."
    }
    /// "Connected to ChatGPT as {A} ({W})."
    static func connected(_ snapshot: AIConnectionSnapshot) -> String {
        if snapshot.provider == .claude { return "Connected to Claude using the saved API key." }
        guard let who = identity(snapshot) else { return "Connected to \(snapshot.provider.name). Account details unavailable." }
        return "Connected to \(snapshot.provider.name) as \(who)."
    }
    /// The title of a pane's connection control. Connected, it is the compact provider name, which opens AI Options.
    static func controlTitle(_ snapshot: AIConnectionSnapshot) -> String {
        switch snapshot.state {
        case .disabled: return disabled
        case .signedOut: return useMyAI
        case .setup: return setUp(snapshot.provider)
        case .restoring: return connecting(snapshot.provider)
        case .signingIn: return finishSignIn(snapshot.provider)
        case .offline: return retry
        case .connected: return snapshot.provider.name
        }
    }
    /// What the connection control says on hover, keyboard focus and to VoiceOver.
    static func controlHelp(_ snapshot: AIConnectionSnapshot) -> String {
        let name = snapshot.provider.name
        if snapshot.provider == .claude {
            switch snapshot.state {
            case .signedOut, .setup: return "Set up your Claude API key in AI Options. Your draft is kept."
            case .restoring: return "Checking your saved Claude API key. Your draft is kept."
            case .offline: return "StatsDirect could not reach Claude to check your API key. Your draft is kept. Choose Retry."
            default: break
            }
        }
        switch snapshot.state {
        case .disabled: return disabledHelp
        case .signedOut:
            if snapshot.provider == .copilot { return "Sign in with your Microsoft 365 work or school account. Your draft is kept." }
            return AIProviderPolicy.current.locked ? "Sign in to use AI. Your draft is kept." : chooseProvider
        case .setup: return "StatsDirect needs to install the \(name) component before it can check your saved sign-in. Your draft is kept."
        case .restoring: return "Checking your saved \(name) sign-in. Your draft is kept."
        case .signingIn: return "Finish signing in to \(name) in your browser. Your draft is kept and is not sent."
        case .offline: return "StatsDirect could not reach \(name) to check your sign-in. Your draft is kept. Choose Retry."
        case .connected: return connected(snapshot)
        }
    }
    /// Told when the account that would receive a question is not the one the user was shown. Nothing is resent. `sent`:
    /// the change came during a reply, which was stopped (the question had gone to the earlier account).
    static func destinationChanged(_ snapshot: AIConnectionSnapshot, sent: Bool) -> String {
        let name = snapshot.provider.name
        let earlier = " Earlier messages stay on this computer and are not sent. Check the account, then choose Send."
        guard snapshot.state == .connected else {
            return sent ? "\(name) is no longer connected, so the reply was stopped. Your question is back in the question box."
                        : "\(name) is no longer connected. Your question was not sent and is back in the question box."
        }
        guard let who = identity(snapshot) else {
            return "\(name) is now connected. Account details unavailable. "
                + (sent ? "The reply was stopped and your question is back in the question box." : "Your question was not sent and is back in the question box.")
                + earlier
        }
        return sent ? "\(name) is now connected as \(who), so the reply was stopped. Your question is back in the question box." + earlier
                    : "\(name) is now connected as \(who). Your question was not sent and is back in the question box." + earlier
    }
    /// A reply stopped because the same account signed in again (host contract 2, the last row of its table).
    static func signedInAgain(_ provider: AIProvider) -> String {
        (provider == .claude || provider == .gemini ? "Your \(provider.name) connection changed" : "You signed in to \(provider.name) again")
            + ", so the reply was stopped. Your question is back in the question box."
    }
    static func signInAgain(_ provider: AIProvider) -> String { "Sign in again…" }

    // The model choice and the allowance (the version after Windows 5.3.44; the words and rules are Windows' specification of
    // 12 December 2026, 20:55 UTC, and both apps must match: change them there first).

    /// AI Options, first entry of the Model row: the model the provider marks as its default, by its display name.
    static func defaultModel(_ provider: AIProvider, name: String?) -> String {
        guard let name, !name.isEmpty else { return "\(provider.name)'s default" }
        return "\(provider.name)'s default (\(name))"
    }
    /// The saved model is no longer offered. `sendAgain`: said after a question failed for it; AI Options leaves that out.
    static func modelWithdrawn(_ provider: AIProvider, model: String, sendAgain: Bool) -> String {
        "\(provider.name) no longer offers \(model). StatsDirect has gone back to \(provider.name)'s default." + (sendAgain ? " Choose Send again." : "")
    }
    /// A question failed for a model that is no longer the saved choice (the user chose another while the question was out):
    /// nothing is cleared, so nothing is said about going back to the default.
    static func modelNotOffered(_ provider: AIProvider, model: String) -> String {
        "\(provider.name) no longer offers \(model). Choose Send again."
    }
    /// One line of the provider's text for the screen, as Windows cleans it (AIAccount.Line): control and invisible
    /// formatting characters removed, trimmed, and cut to `maximum` characters with an ellipsis. Nil when nothing is left.
    static func line(_ text: String?, maximum: Int = 120) -> String? {
        let kept = (text ?? "").unicodeScalars.filter { $0.properties.generalCategory != .control && $0.properties.generalCategory != .format }
        let line = String(String.UnicodeScalarView(kept)).trimmingCharacters(in: .whitespacesAndNewlines)
        if line.isEmpty { return nil }
        return line.count <= maximum ? line : String(line.prefix(maximum - 1)) + "…"
    }
    /// A model id or name the app will send or save: at most 256 characters, with no control character and, unless
    /// `allowBlank` (the model's own name, for which the id then stands), not blank.
    static func usableModelName(_ text: String, allowBlank: Bool = false) -> Bool {
        if !allowBlank, text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { return false }
        return text.utf16.count <= 256 && !text.unicodeScalars.contains { $0.properties.generalCategory == .control }
    }
    /// Neither app offers or sends this model, listed or not.
    static let reservedModel = "gpt-reserve"
    /// The allowance is used up. `resets`: the reset time of the window that is full, when the provider reports one.
    static func allowanceUsedUp(_ provider: AIProvider, resets: Date?) -> String {
        "You have used up your \(provider.name) allowance." + (resets.map { " " + resetSentence(provider, $0) } ?? "")
    }
    static func busy(_ provider: AIProvider) -> String { "\(provider.name) is busy. Try again in a moment." }
    /// The early line, shown once for each allowance window when 90% or more of it is used.
    static func allowanceNearlyUsed(_ provider: AIProvider, percent: Int, resets: Date?) -> String {
        "You have used \(percent)% of your \(provider.name) allowance." + (resets.map { " " + resetSentence(provider, $0) } ?? "")
            + " A smaller model may use less of it: choose one in AI Options."
    }
    private static func resetSentence(_ provider: AIProvider, _ date: Date) -> String {
        "\(provider.name) reports that it resets on \(day(date)) at \(time(date))."
    }
    /// Added to the allowance and busy sentences only by a surface that has really put the question back.
    static let questionBack = "Your question is back in the question box."
    /// A failed reply's words in an AI pane. `questionBack`: the pane has just put the question back in its box.
    static func failure(_ error: Error, questionBack back: Bool) -> String {
        let text = error.localizedDescription
        guard back, let kind = (error as? ChatGPTTutor.Failure)?.kind, kind != .modelWithdrawn else { return text }
        return text + " " + questionBack
    }
    /// Weekday, day and month in this Mac's format, with no year; local time.
    static func day(_ date: Date, locale: Locale = .current, timeZone: TimeZone = .current) -> String {
        let formatter = DateFormatter()
        formatter.locale = locale; formatter.timeZone = timeZone
        formatter.setLocalizedDateFormatFromTemplate("EEEEdMMMM")
        return formatter.string(from: date)
    }
    /// This Mac's short time; local time.
    static func time(_ date: Date, locale: Locale = .current, timeZone: TimeZone = .current) -> String {
        let formatter = DateFormatter()
        formatter.locale = locale; formatter.timeZone = timeZone
        formatter.dateStyle = .none; formatter.timeStyle = .short
        return formatter.string(from: date)
    }
    /// A window's name from its length in minutes: "5-hour", "Daily", "Weekly", "Monthly" or "3-day"; nil with no length.
    static func windowName(minutes: Int?) -> String? {
        guard let minutes, minutes > 0 else { return nil }
        if minutes < 1440 { return "\(max(1, minutes / 60))-hour" }
        if minutes == 1440 { return "Daily" }
        if minutes == 10080 { return "Weekly" }
        if (40320...44640).contains(minutes) { return "Monthly" }
        return "\(max(1, Int((Double(minutes) / 1440).rounded())))-day"
    }
    /// AI Options, one line of the Allowance row: "{Window}: {n}% used, resets on {day} at {time}".
    static func allowanceLine(_ window: AIAllowanceWindow) -> String {
        var line = "\(window.percent ?? 0)% used"
        if let name = windowName(minutes: window.minutes) { line = name + ": " + line }
        if let resets = window.resets { line += ", resets on \(day(resets)) at \(time(resets))" }
        return line
    }
    /// The line in a conversation where its recipient changes.
    static func earlierMessagesStay(_ snapshot: AIConnectionSnapshot) -> String {
        guard let who = identity(snapshot) else { return "Messages above stay on this computer. They are not sent to \(snapshot.provider.name)." }
        return "Messages above stay on this computer. They are not sent to \(snapshot.provider.name) as \(who)."
    }
}

/// The recipient key: the same for the same person and workspace across restarts, app updates and component updates, and
/// different for any other. It is made from the service's own ids, never the email, mixed with a random secret kept only on
/// this computer, so a key saved in a record identifies no one. With an id missing the caller uses a fresh random key for the
/// connection, so that nothing older is sent.
enum AIRecipient {
    static func key(provider: String, userID: String, accountID: String, secret: Data) -> String? {
        let user = userID.trimmingCharacters(in: .whitespacesAndNewlines), account = accountID.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !user.isEmpty, !account.isEmpty, !secret.isEmpty else { return nil }
        let code = HMAC<SHA256>.authenticationCode(for: Data([provider, user, account].joined(separator: "\u{1F}").utf8),
                                                   using: SymmetricKey(data: secret))
        return provider + ":" + Data(code).prefix(16).map { String(format: "%02x", $0) }.joined()
    }
    /// A key for one connection whose account the service does not identify.
    static func unidentified(provider: String) -> String { provider + ":session-" + UUID().uuidString.lowercased() }
}

/// The account that would receive a question is not the one the user was shown (Learning's tutorError reason
/// "recipientChanged"). `sent`: the question had already gone to the earlier account, whose reply was then stopped;
/// otherwise nothing was sent. Either way the question goes back into the question box and nothing is resent.
struct AIRecipientChanged: LocalizedError {
    let message: String
    let sent: Bool
    /// The user signed out. The reply stops before the account is cleared, so the words come with it: read from the connection at that
    /// moment, it still looks connected to the same account (Claude's retest, 12 December 2026).
    var signedOut = false
    var errorDescription: String? { message }
}

/// A native pane's conversation and the account its history went to. When another account connects, the conversation
/// starts afresh at a line that says so: messages above it stay on this computer and only those below it travel.
struct AIRecipientBinding {
    /// The account this conversation's history went to, once a question has been sent.
    private(set) var recipient: String?
    /// Messages before this index stay on this computer.
    private(set) var localUpTo = 0
    /// Whether `current`, a connected account, is not the one this conversation's history went to.
    func isStale(for current: String?) -> Bool { current != nil && recipient != nil && recipient != current }
    mutating func bind(_ current: String?) { recipient = current }
    mutating func startFresh(at count: Int) { recipient = nil; localUpTo = count }
    // Revoking sharing leaves the transcript and local R dependencies intact.
    // A later approval authorises new material only, even for the same account.
    mutating func keepHistoryLocal(through count: Int) { localUpTo = max(localUpTo, count) }
    mutating func reset() { recipient = nil; localUpTo = 0 }
    func shareable(_ messages: [[String: String]]) -> [[String: String]] { Array(messages.dropFirst(min(localUpTo, messages.count))) }
}

/// StatsDirect's own small records about the connection, beside the provider's folder (never inside a workbook, a record or a
/// log): the recipient secret, and whether this computer had a checked sign-in (no identity), which tells setup from signed out.
struct AIConnectionStore {
    let folder: URL
    private var secretFile: URL { folder.appendingPathComponent("recipient-secret") }
    private func signedInFile(_ provider: String) -> URL { folder.appendingPathComponent("\(provider)-checked-sign-in") }

    /// The secret, made on first use. Foundation cannot write a file both atomically and without overwriting (it stops the
    /// process), so the secret is written whole to a private temporary file, readable by this user only from its creation,
    /// and then linked into place. The link fails if another launch or thread got there first, and that secret, complete
    /// when it was linked, is used instead: two writers at first use end with one secret. A damaged secret (not 32 bytes)
    /// is replaced whole. Without a usable secret no key is stable, so every connection is treated as unidentified and
    /// nothing older is sent.
    func secret() -> Data {
        func stored() -> Data? {
            guard let data = try? Data(contentsOf: secretFile), data.count == 32 else { return nil }
            return data
        }
        if let data = stored() { return data }
        var bytes = [UInt8](repeating: 0, count: 32)
        guard SecRandomCopyBytes(kSecRandomDefault, bytes.count, &bytes) == errSecSuccess else { return Data() }
        do { try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700]) }
        catch { return Data() }
        let temporary = folder.appendingPathComponent(".recipient-secret-" + UUID().uuidString).path
        let descriptor = open(temporary, O_WRONLY | O_CREAT | O_EXCL | O_NOFOLLOW, 0o600)
        guard descriptor >= 0 else { return Data() }
        defer { unlink(temporary) }
        let written = bytes.withUnsafeBytes { write(descriptor, $0.baseAddress, $0.count) }
        let synced = fsync(descriptor) == 0
        close(descriptor)
        guard written == 32, synced else { return Data() }
        if link(temporary, secretFile.path) != 0 {
            if let data = stored() { return data }
            guard rename(temporary, secretFile.path) == 0 else { return Data() }
        }
        // What is in place: this writer's secret, or another's that replaced a damaged one at the same moment.
        return stored() ?? Data()
    }
    func hadCheckedSignIn(_ provider: String) -> Bool { FileManager.default.fileExists(atPath: signedInFile(provider).path) }
    func setCheckedSignIn(_ provider: String, _ value: Bool) {
        if value {
            guard !hadCheckedSignIn(provider) else { return }
            try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            try? Data().write(to: signedInFile(provider), options: .atomic)
        } else { try? FileManager.default.removeItem(at: signedInFile(provider)) }
    }
}

/// The app-wide preference for which provider future launches use.
enum AIProviderPreference {
    static let key = "aiDefaultProvider"
    static var defaultProvider: AIProvider {
        get { AIProvider.named(UserDefaults.standard.string(forKey: key)) ?? .chatGPT }
        set { UserDefaults.standard.set(newValue.id, forKey: key) }
    }
}

/// A model the provider offers, as model/list describes it. `id` is what is saved, `name` its display name, `help` its description.
struct AIModel: Equatable {
    let id: String
    /// The model's own name (model/list's `model`), which thread/start takes. Usually the same as `id`.
    let slug: String
    let name: String
    let help: String
    let isDefault: Bool
    let efforts: [AIReasoningEffort]
    let recommendedEffort: String?

    func offers(_ level: String) -> Bool { efforts.count > 1 && efforts.contains { $0.id == level } }

    var defaultEffortTitle: String {
        guard let recommendedEffort, let option = efforts.first(where: { $0.id == recommendedEffort }) else { return "Model default" }
        return "Model default (\(option.title))"
    }
}

/// The order, descriptions and recommendation belong to this model's catalogue entry.
struct AIReasoningEffort: Equatable {
    let id: String
    let help: String?
    /// The provider's own name for the level, where it gives one: Google's program does.
    var name: String? = nil
    var title: String { name ?? (id == "xhigh" ? "Extra high" : id.prefix(1).uppercased() + id.dropFirst()) }

    static func options(_ rows: Any?) -> [Self] {
        var seen: Set<String> = []
        return (rows as? [Any] ?? []).compactMap { row in
            // The pinned component maps Ultra to another effort for a single assistant and Persistent to
            // disabled. Neither is a level StatsDirect can request by that name (0.177.1, reasoning_effort.rs).
            guard let value = row as? [String: Any], let id = value["reasoningEffort"] as? String, id != "ultra", id != "persistent",
                  id.utf8.count <= 32, id.wholeMatch(of: #/[a-z][a-z0-9_-]*/#) != nil, seen.insert(id).inserted else { return nil }
            return Self(id: id, help: AIConnectionText.line(value["description"] as? String, maximum: 2048))
        }
    }
}

/// One explicit override. The key for a verified recipient covers both user and workspace, without storing either id.
/// No override means the provider chooses the recommended effort, even if the recommendation changes.
struct AIReasoningChoice: Equatable {
    let recipient: String
    let modelID: String
    let effort: String
    static let key = "aiReasoningEffort"
    static var saved: Self? {
        get {
            guard let value = UserDefaults.standard.dictionary(forKey: key) as? [String: String],
                  let recipient = value["recipient"], let model = value["model"], let effort = value["effort"] else { return nil }
            return Self(recipient: recipient, modelID: model, effort: effort)
        }
        set {
            guard let value = newValue else { UserDefaults.standard.removeObject(forKey: key); return }
            UserDefaults.standard.set(["recipient": value.recipient, "model": value.modelID, "effort": value.effort], forKey: key)
        }
    }
}

/// One window of the allowance, as the provider reports it. `usedPercent` is kept from 0 to 100 and shown rounded down. A
/// window with no percentage is not shown, and its other values are kept for a later update to complete.
struct AIAllowanceWindow: Equatable {
    var usedPercent: Double?
    var minutes: Int?
    var resets: Date?
    init(usedPercent: Double?, minutes: Int?, resets: Date?) {
        self.usedPercent = usedPercent.map { min(100, max(0, $0)) }; self.minutes = minutes; self.resets = resets
    }
    var percent: Int? { usedPercent.map { Int($0.rounded(.down)) } }
}

/// The allowance of the connected account: the `rateLimits` of account/rateLimits/read, with later updates merged.
struct AIAllowance: Equatable {
    var primary: AIAllowanceWindow?
    var secondary: AIAllowanceWindow?
    /// The provider's name for this limit, so that an update for another limit is not merged into it.
    var limitID: String = "codex"
    /// The windows that report a percentage, the shorter first; a window with no length keeps its place after those with one.
    var windows: [(slot: String, window: AIAllowanceWindow)] {
        let both = [("primary", primary), ("secondary", secondary)].compactMap { slot, window in
            window.flatMap { $0.usedPercent == nil ? nil : (slot: slot, window: $0) }
        }
        return both.enumerated().sorted { a, b in
            switch (a.element.window.minutes, b.element.window.minutes) {
            case let (x?, y?) where x != y: return x < y
            case (_?, nil): return true
            case (nil, _?): return false
            default: return a.offset < b.offset
            }
        }.map(\.element)
    }
}

/// The model the user chose in AI Options, for this Mac's user and not for one account: its id, and the display name it had
/// then. Nothing saved means the provider's default.
enum AIModelPreference {
    static let idKey = "aiModelID", nameKey = "aiModelName"
    static var chosen: (id: String, name: String)? {
        get {
            // A saved id the app would never send (unusable, or the reserved model) counts as no choice.
            guard let id = UserDefaults.standard.string(forKey: idKey), AIConnectionText.usableModelName(id),
                  id != AIConnectionText.reservedModel else { return nil }
            return (id, AIConnectionText.line(UserDefaults.standard.string(forKey: nameKey)) ?? id)
        }
        set {
            if let newValue {
                UserDefaults.standard.set(newValue.id, forKey: idKey); UserDefaults.standard.set(newValue.name, forKey: nameKey)
            } else {
                UserDefaults.standard.removeObject(forKey: idKey); UserDefaults.standard.removeObject(forKey: nameKey)
            }
        }
    }
}
