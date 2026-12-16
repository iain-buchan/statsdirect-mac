import Cocoa

/// The four assistants route through one connection. A choice of provider is
/// independent of the credentials saved by each provider. Never retry a failed
/// request through a different service.
@MainActor final class AIService {
    unowned let viewer: Viewer
    private var chat: ChatGPTTutor { viewer.chatGPTTutor }
    private var copilot: CopilotClient?
    private let policySource: () -> AIProviderPolicy
    private let credentials: CopilotCredentials
    private let http: CopilotHTTP
    private var current: AIProviderPolicy
    private var observers: [NSObjectProtocol] = []
    private var ended = false

    init(_ viewer: Viewer, credentials: CopilotCredentials? = nil, http: CopilotHTTP? = nil,
         policy: @escaping () -> AIProviderPolicy = { .current }) {
        self.viewer = viewer
        self.credentials = credentials ?? CopilotKeychain()
        self.http = http ?? CopilotNetwork()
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
        guard current.allows(.copilot), let registration = current.registration else { return }
        let store = AIConnectionStore(folder:chat.storage.deletingLastPathComponent().appendingPathComponent("AI Connection"))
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
    var isChatGPT: Bool { policy.allows(.chatGPT) }
    var runtime: TutorRuntimeInstaller? { isChatGPT ? chat.runtime : nil }
    var recipient: String? { isChatGPT ? chat.recipient : copilot?.recipient }
    var account: ChatGPTTutor.Account? { isChatGPT ? chat.account : copilot?.account }
    var isCheckingAccount: Bool { isChatGPT ? chat.isCheckingAccount : copilot?.isChecking == true }
    var loginURL: URL? { isChatGPT ? chat.loginURL : copilot?.loginURL }
    var loginID: String? { isChatGPT ? chat.loginID : (copilot?.loginURL == nil ? nil : "pending") }
    var signInEnded: Bool { isChatGPT && chat.signInEnded }
    var status: String {
        if isChatGPT { return chat.status }
        if let error = copilot?.failure { return error.localizedDescription }
        return current.blocked ? current.explanation : "Not connected"
    }
    var connectionError: String? { isChatGPT ? nil : copilot?.failure?.localizedDescription }

    func snapshot(checking: Bool = false) -> AIConnectionSnapshot {
        if isChatGPT { return chat.snapshot(checking:checking) }
        return copilot?.snapshot(checking:checking)
            ?? .init(provider:current.provider,state:.disabled,account:nil,workspace:nil,recipient:nil)
    }
    func select(_ provider: AIProvider) {
        guard !policy.blocked, !current.locked, provider != current.provider else { return }
        AIProviderPreference.defaultProvider = provider
        synchronise()
    }
    func refreshAccount() async throws {
        if isChatGPT { try await chat.refreshAccount() }
        else if let copilot { try await copilot.refreshAccount() }
        else { throw ChatGPTTutor.Failure(message:current.explanation) }
    }
    func signIn() async throws -> URL {
        if isChatGPT { return try await chat.signIn() }
        guard let copilot else { throw ChatGPTTutor.Failure(message:current.explanation) }
        return try copilot.signIn()
    }
    func cancelSignIn() async {
        if isChatGPT { await chat.cancelSignIn() }
        else { copilot?.cancelSignIn() }
    }
    func signOut() async throws {
        if isChatGPT { try await chat.signOut() }
        else { try copilot?.signOut() }
    }
    func takeAllowanceWarning(for expected: String?) -> String? {
        isChatGPT ? chat.takeAllowanceWarning(for:expected) : nil
    }
    func cancelReply() {
        if isChatGPT { chat.cancelReply() }
        else { copilot?.cancelReply() }
    }
    func shutdown() { ended = true; copilot?.reset() }

    func converse(context: String, messages: [[String:String]], tools: [[String:Any]], purpose: ChatGPTTutor.Purpose = .learning,
                  progress: ChatGPTTutor.ProgressHandler?, toolHandler: ChatGPTTutor.ToolHandler?,
                  toolDelivered: ChatGPTTutor.ToolDelivery? = nil, guidanceRefusal: String? = nil,
                  worksheetScope: ChatGPTTutor.WorksheetScope? = nil, questionNotes: [String] = [],
                  recipient expected: String?, copilotContext: CopilotContext? = nil,
                  modelReported: (@MainActor (String) -> Void)? = nil) async throws -> ChatGPTTutor.Reply {
        guard let expected, recipient == expected else {
            throw AIRecipientChanged(message:AIConnectionText.destinationChanged(snapshot(),sent:false),sent:false)
        }
        if isChatGPT {
            return try await chat.converse(context:context,messages:messages,tools:tools,purpose:purpose,progress:progress,
                                           toolHandler:toolHandler,toolDelivered:toolDelivered,guidanceRefusal:guidanceRefusal,
                                           worksheetScope:worksheetScope,questionNotes:questionNotes,recipient:expected,
                                           modelReported:modelReported)
        }
        guard let copilot, let approved = copilotContext, let last = messages.last,
              last["role"] == "user", let question = last["text"] else { throw CopilotFailure.changed }
        var instructions = try String(contentsOf:chat.resources.appendingPathComponent(purpose.instructionsFile),encoding:.utf8)
        if let worksheetScope { instructions += "\n" + worksheetScope.instructions }
        let body = try CopilotClient.body(question:question,purpose:purpose,messages:messages,instructions:instructions,
                                          reference:context,notes:questionNotes.filter { $0 != AIQuestionNotes.dataAvailable && $0 != AIQuestionNotes.reportReadable },
                                          snapshots:approved.records)
        let text = try await copilot.ask(expected:expected,question:question,body:body,context:approved)
        guard self.copilot === copilot, recipient == expected else {
            throw AIRecipientChanged(message:AIConnectionText.destinationChanged(snapshot(),sent:true),sent:true)
        }
        return ChatGPTTutor.Reply(text:text,model:AIProvider.copilot.name,responseID:"",promptVersion:"statsdirect-copilot-v1")
    }
}
