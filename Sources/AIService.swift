import Cocoa

/// The four assistants route through one connection. A choice of provider is
/// independent of the credentials saved by each provider. Never retry a failed
/// request through a different service.
@MainActor final class AIService {
    unowned let viewer: Viewer
    private var chat: ChatGPTTutor { viewer.chatGPTTutor }
    private var copilot: CopilotClient?
    private(set) var claude: ClaudeClient?
    private(set) var gemini: GeminiClient?
    private let geminiConfiguration: GeminiConfiguration
    private let claudeCredentials: ClaudeCredentials
    private let claudeHTTP: AIProviderHTTP
    private let policySource: () -> AIProviderPolicy
    private let credentials: CopilotCredentials
    private let http: AIProviderHTTP
    private var current: AIProviderPolicy
    private var observers: [NSObjectProtocol] = []
    private var ended = false

    init(_ viewer: Viewer, credentials: CopilotCredentials? = nil, http: AIProviderHTTP? = nil,
         claudeCredentials: ClaudeCredentials? = nil, claudeHTTP: AIProviderHTTP? = nil,
         geminiConfiguration: GeminiConfiguration = .standard,
         policy: @escaping () -> AIProviderPolicy = { .current }) {
        self.viewer = viewer
        self.geminiConfiguration = geminiConfiguration
        self.credentials = credentials ?? CopilotKeychain()
        self.http = http ?? AIProviderNetwork(provider:.copilot)
        self.claudeCredentials = claudeCredentials ?? ClaudeKeychain()
        self.claudeHTTP = claudeHTTP ?? AIProviderNetwork(provider:.claude)
        policySource = policy
        current = policy()
        configure()
        for name in [UserDefaults.didChangeNotification, NSApplication.didBecomeActiveNotification] {
            observers.append(NotificationCenter.default.addObserver(forName:name,object:nil,queue:.main) { [weak self] _ in
                Task { @MainActor in self?.synchronise() }
            })
        }
    }
    deinit { for observer in observers { NotificationCenter.default.removeObserver(observer) } }
    private func configure() {
        guard !current.blocked, current.provider != .chatGPT else { return }
        let store = AIConnectionStore(folder:chat.storage.deletingLastPathComponent().appendingPathComponent("AI Connection"))
        if current.allows(.gemini) {
            let client = GeminiClient(configuration: geminiConfiguration) { [weak self] in
                guard let self, !self.ended else { return false }
                let policy = self.policySource()
                return policy.allows(.gemini) && policy == self.current
            }
            client.changed = { [weak viewer] in viewer?.connectionChanged() }
            gemini = client
            return
        }
        if current.allows(.claude) {
            let client = ClaudeClient(store:claudeCredentials,http:claudeHTTP,secret:store.secret()) { [weak self] in
                guard let self, !self.ended else { return false }
                let policy = self.policySource()
                return policy.allows(.claude) && policy == self.current
            }
            client.changed = { [weak viewer] in viewer?.connectionChanged() }
            claude = client
            return
        }
        guard current.allows(.copilot), let registration = current.registration else { return }
        let client = CopilotClient(registration:registration,secret:store.secret(),credentials:credentials,http:http) { [weak self] in
            guard let self, !self.ended else { return false }
            let policy = self.policySource()
            return policy.allows(.copilot) && policy.registration == registration && policy == self.current
        }
        client.changed = { [weak viewer] in viewer?.connectionChanged() }
        copilot = client
    }
    /// Also checked immediately on a send or action. A profile can change
    /// outside this process, independently of AI Options.
    func synchronise() {
        guard !ended else { return }
        let policy = policySource()
        guard current != policy else { return }
        let leavingChat = current.allows(.chatGPT)
        current = policy
        copilot?.reset()
        copilot = nil
        claude?.reset()
        claude = nil
        gemini?.reset()
        gemini = nil
        configure()
        viewer.connectedAIRecipient = nil
        viewer.lastAIRecipient = nil
        viewer.aiRecipientEnded()
        if leavingChat {
            chat.runtime?.shutdown()
            chat.shutdown()
        }
        viewer.connectionChanged()
    }
    var policy: AIProviderPolicy { synchronise(); return current }
    var provider: AIProvider { policy.provider }
    /// Hands an email draft to the user's own email program. Nothing is sent by StatsDirect.
    var openMailDraft: (URL) -> Bool = { NSWorkspace.shared.open($0) }
    /// Opens a draft to StatsDirect about an AI answer. False: no email program could open it.
    func reportAnswer() -> Bool { openMailDraft(AnswerReport.draft(provider: provider.name)) }
    var isChatGPT: Bool { policy.allows(.chatGPT) }
    var runtime: TutorRuntimeInstaller? { isChatGPT ? chat.runtime : nil }
    var recipient: String? { isChatGPT ? chat.recipient : (copilot?.recipient ?? claude?.recipient ?? gemini?.recipient) }
    var account: ChatGPTTutor.Account? {
        if isChatGPT { return chat.account }
        if let claude { return claude.recipient == nil ? nil : .init(email:"",plan:"") }
        return copilot?.account ?? gemini?.account
    }
    var isCheckingAccount: Bool { isChatGPT ? chat.isCheckingAccount : (copilot?.isChecking == true || claude?.isChecking == true || gemini?.isChecking == true) }
    var loginURL: URL? { isChatGPT ? chat.loginURL : copilot?.loginURL }
    var loginID: String? {
        if isChatGPT { return chat.loginID }
        return copilot?.loginURL != nil || gemini?.isSigningIn == true ? "pending" : nil
    }
    var signInEnded: Bool { isChatGPT && chat.signInEnded }
    var status: String {
        if isChatGPT { return chat.status }
        if let detail = gemini?.detail { return detail }
        if let error = claude?.failure { return error.localizedDescription }
        if let error = copilot?.failure { return error.localizedDescription }
        return current.blocked ? current.explanation : current.needsChoice ? AIProviderPolicy.copilotNotSetUp : "Not connected"
    }
    var connectionError: String? { isChatGPT ? nil : (copilot?.failure?.localizedDescription ?? gemini?.detail) }

    func snapshot(checking: Bool = false) -> AIConnectionSnapshot {
        if isChatGPT { return chat.snapshot(checking:checking) }
        if let gemini { return gemini.snapshot(checking:checking) }
        if let claude { return claude.snapshot(checking:checking) }
        return copilot?.snapshot(checking:checking)
            ?? .init(provider:current.provider,state:current.needsChoice ? .signedOut : .disabled,account:nil,workspace:nil,recipient:nil)
    }
    func select(_ provider: AIProvider) {
        guard !policy.blocked, !current.locked, provider != current.provider || current.needsChoice,
              current.choosable.contains(provider) else { return }
        AIProviderPreference.defaultProvider = provider
        synchronise()
    }
    func refreshAccount() async throws {
        if isChatGPT { try await chat.refreshAccount() }
        else if let gemini { try await gemini.refreshAccount() }
        else if let claude { try await claude.verify() }
        else if let copilot { try await copilot.refreshAccount() }
        else { throw ChatGPTTutor.Failure(message:current.needsChoice ? "Choose an AI provider in AI Options to reconnect." : current.explanation) }
    }
    func signIn() async throws -> URL {
        if isChatGPT { return try await chat.signIn() }
        guard let copilot else { throw ChatGPTTutor.Failure(message:current.explanation) }
        return try copilot.signIn()
    }
    func cancelSignIn() async {
        if isChatGPT { await chat.cancelSignIn() }
        else { copilot?.cancelSignIn(); gemini?.cancelSignIn() }
    }
    /// Retire a pending question as soon as the user chooses to disconnect.
    func signOutChosen() { if isChatGPT { chat.signOutChosen() } else { gemini?.cancelReply() } }
    func signOut() async throws {
        if isChatGPT { try await chat.signOut() }
        else if let gemini { try await gemini.signOut() }
        else if let claude { try claude.remove() }
        else { try copilot?.signOut() }
    }
    var copilotUsageText: String { CopilotClient.usageText }
    func takeAllowanceWarning(for expected: String?) -> String? {
        isChatGPT ? chat.takeAllowanceWarning(for:expected) : nil
    }
    func cancelReply() {
        if isChatGPT { chat.cancelReply() }
        else { copilot?.cancelReply(); claude?.cancelReply(); gemini?.cancelReply() }
    }
    func shutdown() { ended = true; copilot?.reset(); claude?.reset(); gemini?.reset() }

    func converse(context: String, messages: [[String:String]], tools: [[String:Any]], purpose: ChatGPTTutor.Purpose = .learning,
                  progress: ChatGPTTutor.ProgressHandler?, toolHandler: ChatGPTTutor.ToolHandler?,
                  toolDelivered: ChatGPTTutor.ToolDelivery? = nil, guidanceRefusal: String? = nil,
                  worksheetScope: ChatGPTTutor.WorksheetScope? = nil, questionNotes: [String] = [],
                  recipient expected: String?, providerContext: ApprovedAIContext? = nil,
                  modelReported: (@MainActor (String) -> Void)? = nil,
                  questionSent: (@MainActor () -> Void)? = nil,
                  geminiActivity: (@MainActor (GeminiActivity) -> Void)? = nil) async throws -> ChatGPTTutor.Reply {
        guard let expected, recipient == expected else {
            throw AIRecipientChanged(message:AIConnectionText.destinationChanged(snapshot(),sent:false),sent:false)
        }
        if isChatGPT {
            return try await chat.converse(context:context,messages:messages,tools:tools,purpose:purpose,progress:progress,
                                           toolHandler:toolHandler,toolDelivered:toolDelivered,guidanceRefusal:guidanceRefusal,
                                           worksheetScope:worksheetScope,questionNotes:questionNotes,recipient:expected,
                                           modelReported:modelReported,questionSent:questionSent)
        }
        guard var approved = providerContext, let last = messages.last,
              last["role"] == "user", let question = last["text"] else { throw AIDataFailure.changed }
        let delivered = approved.delivered
        approved.delivered = { delivered(); questionSent?() }
        var instructions = try String(contentsOf:chat.resources.appendingPathComponent(purpose.instructionsFile),encoding:.utf8)
        if let worksheetScope { instructions += "\n" + worksheetScope.instructions }
        let notes = questionNotes.filter { $0 != AIQuestionNotes.dataAvailable && $0 != AIQuestionNotes.reportReadable }
        // The answer is shown as it is written, through the path that shows ChatGPT's: each time the newest whole text,
        // read as the finished reply will be. Nothing is shown once the provider or the account is another.
        let shown: ChatGPTTutor.ProgressHandler? = progress.map { show in
            { [weak self] text in
                guard let self, !self.ended, self.recipient == expected else { return }
                show(ConversationRScript.joinSplitBrackets(text))
            }
        }
        if claude != nil || gemini != nil {
            let reply: ChatGPTTutor.Reply
            let sameClient: Bool
            if let client = gemini {
                // Google Gemini is sent the current question, and nothing of the conversation before it.
                let text = try GeminiClient.currentQuestion(messages)
                let prompt = try ApprovedAIContext.geminiPrompt(question:text,purpose:purpose,instructions:instructions,
                                                                 methods:purpose == .worksheet ? context : "",snapshots:approved.records)
                reply = try await client.ask(expected:expected,context:approved,prompt:prompt,progress:shown,activity:geminiActivity)
                sameClient = self.gemini === client
            } else if let client = claude {
                // Routed as a question to Microsoft Copilot is, with Claude's room for earlier messages (Windows 5.4.13).
                // A question that goes alone has nothing approved with it. Should anything be approved, it is routed as
                // any other question, so that the sentences about cells and results are never left out.
                let alone = worksheetScope == .questionOnly && approved.records.isEmpty && notes.isEmpty
                let prompt = try ApprovedAIContext.claudePrompt(question:question,purpose:purpose,messages:messages,
                                                                 instructions:instructions,reference:context,notes:notes,
                                                                 snapshots:approved.records,currentOnly:alone)
                reply = try await client.ask(expected:expected,context:approved,prompt:prompt,progress:shown)
                sameClient = self.claude === client
            } else { throw AIDataFailure.changed }
            guard sameClient, recipient == expected else {
                throw AIRecipientChanged(message:AIConnectionText.destinationChanged(snapshot(),sent:true),sent:true)
            }
            return ChatGPTTutor.Reply(text:ConversationRScript.joinSplitBrackets(reply.text),model:reply.model,responseID:reply.responseID,
                                      promptVersion:reply.promptVersion)
        }
        guard let copilot else { throw AIDataFailure.changed }
        let text = try await copilot.ask(expected:expected, question:question, purpose:purpose, messages:messages,
                                         instructions:instructions, reference:context, notes:notes, worksheetScope:worksheetScope,
                                         context:approved, progress:shown)
        guard self.copilot === copilot, recipient == expected else {
            throw AIRecipientChanged(message:AIConnectionText.destinationChanged(snapshot(),sent:true),sent:true)
        }
        return ChatGPTTutor.Reply(text:ConversationRScript.joinSplitBrackets(text),model:AIProvider.copilot.name,responseID:"",promptVersion:"statsdirect-copilot-v1")
    }
}
