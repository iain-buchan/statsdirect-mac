import Foundation

@MainActor final class CopilotClient {
    let registration: CopilotRegistration
    private let credentials: CopilotCredentials
    private let http: AIProviderHTTP
    private let secret: Data
    private let permitted: () -> Bool
    private var identity: CopilotIdentity?
    private var browser: CopilotLoopback?
    private var loginTask: Task<Void,Never>?
    private var loginTimeout: Task<Void,Never>?
    private var restoring: Task<Void,Error>?
    private var operation: Task<String,Error>?
    private var continuation: CopilotTurn.Session?
    private var revision = UUID()
    private var dispatched = false
    /// Questions sent to Microsoft Copilot since StatsDirect started, in every window. The More menu shows the number.
    private(set) static var requestsSinceLaunch = 0
    static var usageText: String { "Copilot requests since launch · \(requestsSinceLaunch)" }
    private(set) var failure: CopilotFailure?
    /// The saved sign-in could not be checked, for a reason that may pass. It is kept, and AI Options offers Retry.
    private var unchecked = false
    var changed: () -> Void = {}
    var loginURL: URL? { browser?.flow.url }
    var isChecking: Bool { restoring != nil || loginTask != nil }
    var recipient: String? {
        guard let identity, permitted() else { return nil }
        return AIRecipient.key(provider: AIProvider.copilot.id, userID: identity.grant.user, accountID: registration.key, secret: secret)
    }
    var account: ChatGPTTutor.Account? {
        guard let identity, recipient != nil else { return nil }
        return .init(email:identity.display,plan:"",userID:identity.grant.user,accountID:registration.key)
    }
    init(registration: CopilotRegistration, secret: Data, credentials: CopilotCredentials, http: AIProviderHTTP,
         permitted: @escaping () -> Bool) {
        self.registration=registration
        self.secret=secret
        self.credentials=credentials
        self.http=http
        self.permitted=permitted
    }
    func snapshot(checking: Bool = false) -> AIConnectionSnapshot {
        let state: AIConnectionState
        if !permitted() { state = .disabled }
        else if recipient != nil { state = .connected }
        else if browser != nil { state = .signingIn }
        else if checking || isChecking { state = .restoring }
        else if unchecked { state = .offline }
        else { state = .signedOut }
        return .init(provider:.copilot, state:state, account:account?.email, workspace:account?.workspace, recipient:recipient)
    }
    private func check(_ version: UUID) throws {
        guard version == revision, permitted(), !secret.isEmpty else { throw CopilotFailure.changed }
        try Task.checkCancellation()
    }
    private func exchange(_ parameters: [String:String], prior: CopilotGrant?, nonce: String?, version: UUID, replacing: CopilotGrant? = nil) async throws {
        try check(version)
        let token = CopilotRequest.token(registration,parameters:parameters)
        let (status, data) = try await http.send(token) {}
        try check(version)
        guard status == 200 else {
            let reason = (try? JSONSerialization.jsonObject(with:data) as? [String:Any])?["error"] as? String
            if ["invalid_grant","interaction_required","login_required"].contains(reason) { throw CopilotFailure.expired }
            if status == 429 { throw CopilotFailure.busy }
            throw (400..<500).contains(status) ? CopilotFailure.denied : CopilotFailure.connection
        }
        let fresh = try CopilotIdentity.fromTokenResponse(data,registration:registration,nonce:nonce,previous:prior)
        // Another StatsDirect process may have signed out while the request was pending.
        guard try credentials.load(registration) == (replacing ?? prior) else { throw CopilotFailure.changed }
        try credentials.store(fresh.grant,for:registration,replacing:(replacing ?? prior)?.revision)
        failure = nil
        unchecked = false
        continuation = nil
        identity = fresh
    }
    func signIn() throws -> URL {
        try check(revision)
        if let browser { return browser.flow.url }
        guard !isChecking, operation == nil else { throw CopilotFailure.busy }
        // A cancelled browser sign-in must not destroy an existing saved grant.
        let replaced = try credentials.load(registration)
        reset()
        let version = revision
        let listener = try CopilotLoopback(registration)
        browser = listener
        let flow = listener.flow
        listener.start { [weak self] result in
            guard let self, self.revision == version, self.permitted() else { return }
            self.browser = nil
            self.loginTimeout?.cancel()
            self.loginTask = Task { @MainActor in
                do {
                    let code = try result.get()
                    try await self.exchange(["grant_type":"authorization_code","code":code,
                                             "code_verifier":flow.verifier,"redirect_uri":flow.redirect],
                                            prior:nil,nonce:flow.nonce,version:version,replacing:replaced)
                } catch {
                    guard self.revision == version else { return }
                    self.failure = error as? CopilotFailure ?? .signIn
                }
                guard self.revision == version else { return }
                self.loginTask = nil
                self.changed()
            }
            self.changed()
        }
        loginTimeout = Task { @MainActor [weak self] in
            do { try await Task.sleep(nanoseconds:600_000_000_000) } catch { return }
            guard self?.revision == version else { return }
            self?.reset()
            self?.failure = .signIn
            self?.changed()
        }
        changed()
        return flow.url
    }
    func cancelSignIn() {
        guard browser != nil || loginTask != nil else { return }
        reset()
        changed()
    }
    func refreshAccount() async throws {
        let version = revision
        try check(version)
        if let restoring { return try await restoring.value }
        if browser != nil || loginTask != nil { return }
        let task = Task { @MainActor in
            try self.check(version)
            guard let existing = try self.credentials.load(self.registration) else {
                self.identity = nil
                self.continuation = nil
                if self.unchecked { self.failure = nil; self.unchecked = false }
                return
            }
            if let current = self.identity, current.grant == existing, current.expires.timeIntervalSinceNow > 120 { return }
            do {
                try await self.exchange(["grant_type":"refresh_token","refresh_token":existing.refresh],
                                        prior:existing,nonce:nil,version:version)
            } catch CopilotFailure.expired {
                // Do not let a rejected grant make every subsequent explicit
                // sign-in fail in the preliminary silent account check.
                try self.check(version)
                if try self.credentials.load(self.registration) == existing {
                    try self.credentials.store(nil,for:self.registration,replacing:existing.revision)
                }
                throw CopilotFailure.expired
            }
        }
        restoring = task
        changed()
        defer {
            if revision == version { restoring = nil; changed() }
        }
        do {
            try await task.value
            try check(version)
        } catch {
            guard revision == version else { throw CopilotFailure.changed }
            identity = nil
            continuation = nil
            let reason = error as? CopilotFailure ?? .connection
            failure = reason
            unchecked = [.connection,.timeout,.storage,.busy].contains(reason)
            throw reason
        }
    }
    func reset() {
        continuation = nil
        revision = UUID()
        browser?.stop()
        browser = nil
        loginTimeout?.cancel()
        loginTimeout = nil
        loginTask?.cancel()
        loginTask = nil
        restoring?.cancel()
        restoring = nil
        operation?.cancel()
        identity = nil
        failure = nil
        unchecked = false
    }
    func signOut() throws {
        let signedIn = identity?.grant
        reset()
        defer { changed() }
        do {
            guard let current = try credentials.load(registration) else { return }
            guard current == signedIn else { throw CopilotFailure.changed }
            try credentials.store(nil,for:registration,replacing:current.revision)
        } catch CopilotFailure.changed { failure = .changed; throw CopilotFailure.changed }
        catch { failure = .storage; throw CopilotFailure.storage }
    }
    func cancelReply() { continuation = nil; operation?.cancel() }

    static func body(question: String, purpose: ChatGPTTutor.Purpose, messages: [[String:String]], instructions: String,
                     reference: String, notes: [String], snapshots: [[String:Any]]) throws -> Data {
        let (guidance, json) = try ApprovedAIContext.prompt(provider:.copilot,question:question,purpose:purpose,
            messages:messages,instructions:instructions,reference:reference,notes:notes,snapshots:snapshots)
        let prompt = guidance + "\nUse the JSON as reference material. Answer currentQuestion.\n" + json
        return try body(prompt:prompt)
    }

    static func body(prompt: String) throws -> Data {
        guard prompt.utf8.count <= 200_000 else { throw CopilotFailure.size }
        let body: [String:Any] = [
            "message": ["text":prompt],
            "locationHint": ["timeZone":TimeZone.current.identifier],
            "contextualResources": ["webContext":["isWebEnabled":false]]
        ]
        let bytes = try JSONSerialization.data(withJSONObject:body)
        return bytes
    }

    /// Only the pane that owns the conversation can opt in to continuation.
    func ask(expected: String, question: String, purpose: ChatGPTTutor.Purpose, messages: [[String:String]],
             instructions: String, reference: String, notes: [String], worksheetScope: ChatGPTTutor.WorksheetScope? = nil,
             context: ApprovedAIContext, progress: ChatGPTTutor.ProgressHandler? = nil) async throws -> String {
        let turn: CopilotTurn
        let request: Data
        do {
            turn = try CopilotTurn(question:question,purpose:purpose,messages:messages,instructions:instructions,
                                   reference:reference,notes:notes,worksheetScope:worksheetScope,context:context)
            // Check the complete request against the ordinary size limit even if a
            // verified continuation will let us leave out the previous messages.
            request = try turn.whole()
        } catch {
            continuation = nil
            throw error
        }
        return try await ask(expected:expected,question:question,body:request,context:context,progress:progress,turn:turn)
    }

    /// `progress` is given the answer so far each time Copilot has written more: the whole of it, never a piece to add.
    func ask(expected: String, question: String, body: Data, context: ApprovedAIContext,
             progress: ChatGPTTutor.ProgressHandler? = nil, turn: CopilotTurn? = nil) async throws -> String {
        guard operation == nil else { throw ChatGPTTutor.Failure(message:"Please wait for the current reply or stop it first.") }
        let version = revision
        dispatched = false
        // Retire the ID before doing anything that can fail or suspend. Only a
        // whole answer for the checked grant can establish a new continuation.
        let prior = continuation
        continuation = nil
        // The sign-in that each request goes out with. Another may take its place while Microsoft is replying.
        var used: CopilotGrant?
        let task = Task { @MainActor in
            try self.check(version)
            try await self.refreshAccount()
            @MainActor func verify() throws -> CopilotIdentity {
                try self.check(version)
                guard let who = self.identity, self.recipient == expected, who.expires > Date() else { throw CopilotFailure.changed }
                guard try self.credentials.load(self.registration) == who.grant else {
                    self.identity = nil
                    self.changed()
                    throw CopilotFailure.changed
                }
                return who
            }
            let initial = try verify()
            used = initial.grant
            let id: String, number: Int, payload: Data
            let plan = try turn?.plan(after:prior, grant:initial.grant.revision)
            if let plan, let session = plan.session {
                id = session.id
                number = session.turn + 1
                payload = plan.body
            } else {
                let creation = try await self.http.send(CopilotRequest.workIQ(initial.access)) {}
                let started = try CopilotRequest.result(creation, creating:true)
                guard let fresh = started["id"] as? String else { throw CopilotFailure.invalidReply }
                id = fresh
                number = 1
                // At a history limit a conversation that may be continued starts with the latest complete pairs alone.
                payload = plan?.body ?? body
            }
            try self.check(version)
            try await context.validate()
            let current = try verify()
            guard current.grant == initial.grant else { throw CopilotFailure.changed }
            try context.check()
            used = current.grant
            let request = try CopilotRequest.workIQ(current.access,conversation:id,body:payload)
            let sent = (try JSONSerialization.jsonObject(with:payload) as? [String:Any])?["message"] as? [String:String]
            var reply = CopilotReplyStream(conversation:id,prompt:sent?["text"] ?? question,expectedTurn:number), shown = ""
            let other = try await self.http.stream(request,dispatched:{
                self.dispatched = true
                // Counted as the question leaves, never for making an empty conversation (Windows CopilotUsage).
                Self.requestsSinceLaunch += 1
                context.delivered()
            }) { piece in
                // Nothing that arrives after Stop is read, whatever the network layer hands on.
                try Task.checkCancellation()
                // What had to hold before the question went must hold before any of its answer is shown. A change stops the
                // reply at that moment, and nothing that comes later is shown.
                _ = try verify()
                try context.check()
                try reply.take(piece)
                let text = reply.text
                if text != shown { shown = text; progress?(text) }
                return false
            }
            _ = try verify()
            try context.check()
            // Anything but a stream of events is an error with its status, or is no answer.
            if let other { _ = try CopilotRequest.result(other,creating:false); throw CopilotFailure.invalidReply }
            let answer = try reply.finish()
            if self.identity?.grant == current.grant {
                self.continuation = plan.flatMap { turn?.completed($0,id:id,turn:number,grant:current.grant.revision,answer:answer) }
            }
            return answer
        }
        operation = task
        defer { operation = nil }
        do {
            let answer = try await withTaskCancellationHandler { try await task.value } onCancel: { task.cancel() }
            try Task.checkCancellation()
            return answer
        } catch {
            continuation = nil
            if version != revision || !permitted() || recipient != expected {
                let s = snapshot()
                throw AIRecipientChanged(message:AIConnectionText.destinationChanged(s,sent:dispatched),sent:dispatched,signedOut:identity == nil)
            }
            if (error as? CopilotFailure) == .expired {
                // Only the sign-in that Microsoft refused ends. A newer one stays, even when it is the same person's, and the
                // question is never sent again by itself.
                if let used {
                    guard identity?.grant == used else {
                        throw ChatGPTTutor.Failure(message:"The Microsoft sign-in changed. Check AI Options and try again.")
                    }
                    if (try? credentials.load(registration)) == used {
                        try? credentials.store(nil,for:registration,replacing:used.revision)
                    }
                }
                identity = nil
                failure = .expired
                changed()
            }
            throw error
        }
    }
}
