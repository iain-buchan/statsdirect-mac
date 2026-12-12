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
    /// The provider as AI Options lists it: "ChatGPT, from OpenAI".
    var optionTitle: String { company.isEmpty ? name : name + ", from " + company }
    /// The providers the chooser offers, in order.
    static let available: [AIProvider] = [.chatGPT]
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
        guard let who = identity(snapshot) else { return "Send to \(snapshot.provider.name). Account details unavailable." }
        return "Send to \(snapshot.provider.name) as \(who)."
    }
    /// "Connected to ChatGPT as {A} ({W})."
    static func connected(_ snapshot: AIConnectionSnapshot) -> String {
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
        switch snapshot.state {
        case .disabled: return disabledHelp
        case .signedOut: return chooseProvider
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
    /// Learning until host contract 2: the page keeps a question that was not answered in its conversation, not in the
    /// question box, so these words do not say that it is back there.
    static func destinationChangedInLearning(_ snapshot: AIConnectionSnapshot, sent: Bool) -> String {
        let name = snapshot.provider.name
        let earlier = " Earlier messages stay on this computer and are not sent. Check the account, then ask again."
        guard snapshot.state == .connected else {
            return sent ? "\(name) is no longer connected, so the reply was stopped." : "\(name) is no longer connected. Your question was not sent."
        }
        guard let who = identity(snapshot) else {
            return "\(name) is now connected. Account details unavailable. " + (sent ? "The reply was stopped." : "Your question was not sent.") + earlier
        }
        return sent ? "\(name) is now connected as \(who), so the reply was stopped." + earlier
                    : "\(name) is now connected as \(who). Your question was not sent." + earlier
    }
    static func signInAgain(_ provider: AIProvider) -> String { "Sign in again…" }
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
    mutating func reset() { recipient = nil; localUpTo = 0 }
    func shareable(_ messages: [[String: String]]) -> [[String: String]] { Array(messages.dropFirst(min(localUpTo, messages.count))) }
}

/// Learning's saved conversation and the accounts it went to, kept by the host until the shared Learning page records each
/// message's recipient itself (host contract 2). The page sends its history as role and text only, so the host remembers a
/// digest of each question and reply a recipient received: SHA-256 of the recipient key with the message, which the
/// file never holds, so the file names no account and holds no text. Only earlier messages recorded for the current
/// recipient travel with a question, with the bundled lesson text the page shows; everything else, older history included,
/// stays on this computer, after a restart too.
@MainActor final class AILearningHistory {
    private let file: URL
    private var digests: [String]
    private var known: Set<String>
    private static let limit = 20_000
    init(file: URL) {
        self.file = file
        digests = ((try? JSONSerialization.jsonObject(with: Data(contentsOf: file))) as? [String]) ?? []
        known = Set(digests)
    }
    /// The page puts "[Lesson context: <title>]" on a line before a message's text; the digest is of the text after it.
    static func text(_ message: [String: String]) -> String {
        let text = message["text"] ?? ""
        guard text.hasPrefix("[Lesson context: "), let end = text.range(of: "]\n") else { return text }
        return String(text[end.upperBound...])
    }
    private static func digest(_ message: [String: String], _ recipient: String) -> String {
        let value = [recipient, message["role"] ?? "", text(message)].joined(separator: "\u{1F}")
        return SHA256.hash(data: Data(value.utf8)).prefix(16).map { String(format: "%02x", $0) }.joined()
    }
    /// What travels with the question (the last message) to `recipient`.
    func shareable(_ messages: [[String: String]], with recipient: String, lessonTexts: Set<String>) -> [[String: String]] {
        guard let question = messages.last else { return [] }
        return messages.dropLast().filter { message in
            known.contains(Self.digest(message, recipient)) || (message["role"] == "assistant" && lessonTexts.contains(Self.text(message)))
        } + [question]
    }
    func record(_ messages: [[String: String]], for recipient: String) {
        for message in messages {
            let value = Self.digest(message, recipient)
            if known.insert(value).inserted { digests.append(value) }
        }
        if digests.count > Self.limit { digests.removeFirst(digests.count - Self.limit); known = Set(digests) }
        guard let data = try? JSONSerialization.data(withJSONObject: digests) else { return }
        try? FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? data.write(to: file, options: .atomic)
    }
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
