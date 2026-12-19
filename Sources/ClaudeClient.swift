import Foundation

enum ClaudeFailure: Error, LocalizedError, Equatable {
    case key, notDeveloperKey, shortenedKey, extraText, privateKey, denied, savedKeyDenied, permission, billing, request, storage, checking, rate, busy,
         timeout, connection, interrupted, unavailable, large, noModels, model, limit, refused, incomplete, changed
    /// Claude was out of reach, busy or failing. That says nothing about the key: a saved key is offered Retry, as on Windows.
    var serviceUnavailable: Bool { [.connection,.interrupted,.timeout,.rate,.busy,.unavailable].contains(self) }
    private static let balance = "Check the Claude API credit balance and spending limit in the Claude Console."
    var errorDescription: String? {
        switch self {
        case .privateKey: return "Remove the Claude API key from the question or shared material."
        // What is wrong with a pasted key, in Windows' words (ClaudeClient.ValidateKey).
        case .key: return "Paste the full key beginning with sk-ant- from Claude Console. A key name or ID cannot be used."
        case .notDeveloperKey: return "Use a workspace developer API key, not an admin, compliance or sign-in key."
        case .shortenedKey: return "That looks like a hidden or shortened key. Create a new key and copy it in full when it first appears."
        case .extraText: return "Copy just the Claude API key in one line, without spaces or additional text."
        case .denied: return "Claude did not accept the API key. Check the key in AI Options."
        case .savedKeyDenied: return "Claude did not accept the saved API key. Change it in AI Options."
        case .permission: return "This API key does not have permission to use Claude or the selected model. Check workspace access in the Claude Console."
        case .billing: return Self.balance
        case .request: return "Claude could not accept the request. Check the model and size of the question. " + Self.balance
        case .storage: return "StatsDirect could not access the Claude key in your Mac keychain. Check Keychain Access and try again."
        case .checking: return "Wait for the current Claude key check to finish."
        case .rate: return "Claude reached a rate or usage limit. Try again later or check the spending limit in the Claude Console."
        case .busy: return "Claude is busy. Try again later."
        case .timeout: return "Claude took too long to respond. Try again later."
        case .connection: return "Could not reach Claude. Check your connection and try again."
        case .interrupted: return "The connection to Claude was lost before the reply was complete. Try again."
        case .unavailable: return "Claude could not complete the request. Try again later."
        case .large: return "The question and its context are too long for Claude. Share less material."
        case .noModels: return "No supported Claude text models are available for this API key."
        case .model: return "This Claude model is unavailable. Choose another model in AI Options."
        case .limit: return "Claude reached its response limit. Ask for a shorter answer or share less material."
        case .refused: return "Claude declined this request."
        case .incomplete: return "Claude did not return a usable response."
        case .changed: return "The saved Claude key changed in another window. Check AI Options and try again."
        }
    }
}

/// API credentials are separate from the macOS user's Microsoft and ChatGPT
/// profiles. A model choice travels with its key, never with the document.
struct ClaudeCredential: Codable, Equatable {
    let key: String
    let model: String
    /// The reasoning effort chosen for this key and model. None: the level Claude sets for the model. An entry saved before
    /// there was a choice has none.
    var effort: String? = nil
    private(set) var revision = UUID()
}
@MainActor protocol ClaudeCredentials {
    func load() throws -> ClaudeCredential?
    func store(_ value: ClaudeCredential?, replacing expected: UUID?) throws
    /// The model last chosen, under the opaque recipient key of the key it was chosen with and nothing of the key itself.
    /// It outlives Remove key, so the same key added again opens at that model; a level is not kept. As Windows keeps
    /// claude-model.json (ChatGPTTutor.Claude.cs, 5.4.4).
    func pinnedModel() -> (recipient: String, model: String)?
    func pinModel(recipient: String, model: String)
}
extension ClaudeCredentials {
    func pinnedModel() -> (recipient: String, model: String)? {
        guard let value = UserDefaults.standard.dictionary(forKey:"claudeModel") as? [String:String],
              let recipient = value["recipient"], let model = value["model"] else { return nil }
        return (recipient,model)
    }
    func pinModel(recipient: String, model: String) {
        UserDefaults.standard.set(["recipient":recipient,"model":model],forKey:"claudeModel")
    }
}
@MainActor struct ClaudeKeychain: ClaudeCredentials {
    private let entry = ProviderKeychainItem(service:"Claude",account:"workspace-api")
    func load() throws -> ClaudeCredential? {
        do {
            guard let bytes = try entry.read() else { return nil }
            return try JSONDecoder().decode(ClaudeCredential.self,from:bytes)
        } catch { throw ClaudeFailure.storage }
    }
    func store(_ value: ClaudeCredential?, replacing expected: UUID?) throws {
        do { try entry.write(try value.map { try JSONEncoder().encode($0) },revision:value?.revision,replacing:expected) }
        catch KeychainFailure.changed { throw ClaudeFailure.changed }
        catch { throw ClaudeFailure.storage }
    }
}

@MainActor final class ClaudeClient {
    struct Model: Equatable {
        let id: String
        let title: String
        /// The reasoning efforts the list offers for this model, in the order of `effortLevels`: none unless it offers two.
        var efforts: [String] = []
        /// The model's own max_tokens, where the list gives one.
        var limit: Int? = nil
    }
    /// The models think before they answer, and that thinking counts towards the same limit as the answer.
    static let maxTokens = 16_000
    /// The levels offered, in Windows' order and words (5.4.4). Any other level in the list is ignored.
    static let effortLevels: [(id: String, help: String)] = [
        ("low","The quickest and least costly answers, with the least thinking."),
        ("medium","A balance of speed, cost and depth."),
        ("high","More thinking, for complex questions."),
        ("xhigh","Longer thinking for the hardest questions. Slower, and uses more API credit."),
        ("max","As much thinking as the response limit allows. The slowest, and uses the most API credit.")]
    /// What the model list says of a model's reasoning effort and response limit, by Windows' rules (ClaudeClient.cs, 5.4.4):
    /// a level is offered when capabilities.effort and that level are each marked supported with JSON true, and a choice
    /// only when two or more are. The limit is a whole number from 1 that fits 32 bits. Any other shape there means no
    /// level or no limit; it never fails the list.
    static func reasoning(_ entry: [String:Any]) -> (efforts: [String], limit: Int?) {
        func supported(_ value: Any?) -> Bool {
            guard let item = value as? [String:Any], let flag = item["supported"] as? NSNumber else { return false }
            return CFGetTypeID(flag) == CFBooleanGetTypeID() && flag.boolValue
        }
        var limit: Int?
        if let number = entry["max_tokens"] as? NSNumber, CFGetTypeID(number) != CFBooleanGetTypeID(),
           let whole = Int32(exactly:number.doubleValue), whole > 0 { limit = Int(whole) }
        guard let capabilities = entry["capabilities"] as? [String:Any], supported(capabilities["effort"]),
              let effort = capabilities["effort"] as? [String:Any] else { return ([],limit) }
        let offered: [String] = effortLevels.map(\.id).filter { supported(effort[$0]) }
        return (offered.count > 1 ? offered : [],limit)
    }
    /// Model default keeps 16,000 tokens. The two highest levels may think for longer: 64,000, or the model's own limit
    /// when that is smaller. As on Windows.
    static func tokens(for effort: String?, limit: Int?) -> Int {
        guard effort == "xhigh" || effort == "max" else { return maxTokens }
        return min(64_000,limit ?? 64_000)
    }
    /// Seconds. A list of models is quick; a long answer may need minutes. Stop still ends it at once.
    static let modelListWait: TimeInterval = 60, answerWait: TimeInterval = 600
    /// The families offered, in the order of choice for a new key.
    static let families = ["sonnet","haiku","opus","fable","mythos"]
    private let store: ClaudeCredentials
    private let http: AIProviderHTTP
    private let permitted: () -> Bool
    private let secret: Data
    private var active: ClaudeCredential?
    // Also remember what a failed restore showed. A later Change or Remove
    // must not silently replace a different key saved by another process.
    private(set) var observedVersion: UUID?
    private var revision = UUID()
    private var verification: Task<Void,Error>?
    private var operation: Task<String,Error>?
    private var dispatched = false
    private(set) var models: [Model] = []
    private(set) var failure: ClaudeFailure?
    private(set) var hasKey = false
    var changed: () -> Void = {}
    var isChecking: Bool { verification != nil }
    var isBusy: Bool { verification != nil || operation != nil }
    /// The saved model, or the first in the list when the service no longer offers it. The saved choice is kept, and
    /// modelNotice says what is in use until the person chooses.
    var selected: Model? { active.flatMap { saved in models.first { $0.id == saved.model } ?? models.first } }
    var modelNotice: String? {
        guard let active, let selected, selected.id != active.model else { return nil }
        return "Your previous Claude model is unavailable. The current choice is \(selected.title)."
    }
    /// The level saved with this key and model, while the model in use still offers it. Otherwise none: the model's own
    /// level, with no notice, as on Windows.
    var selectedEffort: String? {
        guard let active, let effort = active.effort, let model = selected, model.id == active.model,
              model.efforts.contains(effort) else { return nil }
        return effort
    }
    /// The model in use and its levels, as AI Options shows them; nil when it offers no choice. The list does not say which
    /// level is the model's default, so the first item names none.
    var effortModel: AIModel? {
        guard let model = selected, model.efforts.count > 1 else { return nil }
        let efforts: [AIReasoningEffort] = model.efforts.compactMap { id in
            Self.effortLevels.first { $0.id == id }.map { AIReasoningEffort(id:$0.id,help:$0.help) }
        }
        return AIModel(id:model.id,slug:model.id,name:model.title,help:"",isDefault:false,efforts:efforts,recommendedEffort:nil)
    }
    var recipient: String? {
        guard permitted(), !isChecking, let active, selected != nil else { return nil }
        return recipientKey(for:active.key)
    }
    // The HMAC secret is local. No key fragment or account identifier goes
    // into records, tooltips, logs, the question, or the conversation.
    private func recipientKey(for key: String) -> String? {
        AIRecipient.key(provider:AIProvider.claude.id,userID:key,accountID:"api.anthropic.com",secret:secret)
    }
    init(store: ClaudeCredentials, http: AIProviderHTTP, secret: Data, permitted: @escaping () -> Bool) {
        self.store=store
        self.http=http
        self.secret=secret
        self.permitted=permitted
    }
    func snapshot(checking: Bool = false) -> AIConnectionSnapshot {
        let state: AIConnectionState
        if !permitted() { state = .disabled }
        else if checking || isChecking { state = .restoring }
        else if recipient != nil { state = .connected }
        else if failure?.serviceUnavailable == true { state = .offline }
        else { state = .signedOut }
        return .init(provider:.claude,state:state,account:nil,workspace:nil,recipient:state == .connected ? recipient : nil)
    }
    /// The key in what someone pasted, or what is wrong with it. Only the shape is checked here: the model list then
    /// establishes whether the key works. A new kind of developer key is let through; the kinds that Anthropic documents
    /// for other uses (admin, compliance and sign-in, 17 December 2026) are not.
    static func developerKey(in pasted: String) throws -> String {
        var key = pasted.trimmingCharacters(in:.whitespacesAndNewlines)
        for prefix in ["export ANTHROPIC_API_KEY=", "ANTHROPIC_API_KEY=", "Bearer ", "x-api-key:"] where key.lowercased().hasPrefix(prefix.lowercased()) {
            key = key.dropFirst(prefix.count).trimmingCharacters(in:.whitespacesAndNewlines)
            break
        }
        if key.count > 1, let quote = key.first, quote == "\"" || quote == "'", key.last == quote {
            key = key.dropFirst().dropLast().trimmingCharacters(in:.whitespacesAndNewlines)
        }
        if ["sk-ant-admin","sk-ant-api01","sk-ant-oat"].contains(where:{ key.lowercased().hasPrefix($0) }) { throw ClaudeFailure.notDeveloperKey }
        if key.contains("...") || key.contains(where:{ "…•*".contains($0) }) { throw ClaudeFailure.shortenedKey }
        guard key.utf8.count >= 20, key.hasPrefix("sk-ant-") else { throw ClaudeFailure.key }
        guard key.utf8.count <= 512, key.utf8.allSatisfy({
            (48...57).contains($0) || (65...90).contains($0) || (97...122).contains($0) || $0 == 45 || $0 == 95
        }) else { throw ClaudeFailure.extraText }
        return key
    }
    static func isDeveloperKey(_ value: String) -> Bool { (try? developerKey(in:value)) == value }
    private func check(_ version: UUID) throws {
        guard permitted(), revision == version else { throw ClaudeFailure.changed }
        try Task.checkCancellation()
    }
    private func request(_ endpoint: String, key: String, payload: Data? = nil) throws -> URLRequest {
        guard Self.isDeveloperKey(key), let url = URL(string:"https://api.anthropic.com/v1/" + endpoint) else { throw ClaudeFailure.key }
        var request = URLRequest(url:url,timeoutInterval:payload == nil ? Self.modelListWait : Self.answerWait)
        request.httpMethod = payload == nil ? "GET" : "POST"
        request.setValue("Bearer " + key,forHTTPHeaderField:"Authorization")
        request.setValue("2026-10-21",forHTTPHeaderField:"anthropic-version")
        if let payload {
            request.httpBody = payload
            request.setValue("application/json",forHTTPHeaderField:"Content-Type")
        }
        return request
    }
    private func object(_ response:(Int,Data)) throws -> [String:Any] {
        // Service errors may echo the question or credential. Map only known
        // statuses, never propagate the raw server or URLSession error.
        switch response.0 {
        case 200: break
        default:
            let error = (try? JSONSerialization.jsonObject(with:response.1) as? [String:Any])?["error"] as? [String:Any]
            let type = error?["type"] as? String, code = (error?["details"] as? [String:Any])?["error_code"] as? String
            if response.0 == 401 || type == "authentication_error" { throw ClaudeFailure.denied }
            if response.0 == 402 || type == "billing_error" || code == "enforced_spend_limit_reached" { throw ClaudeFailure.billing }
            switch response.0 {
            case 400: throw ClaudeFailure.request
            case 403: throw ClaudeFailure.permission
            case 404: throw ClaudeFailure.model
            case 413: throw ClaudeFailure.large
            case 429: throw ClaudeFailure.rate
            case 504: throw ClaudeFailure.timeout
            case 529: throw ClaudeFailure.busy
            default: throw ClaudeFailure.unavailable
            }
        }
        guard let result = try? JSONSerialization.jsonObject(with:response.1) as? [String:Any] else { throw ClaudeFailure.incomplete }
        return result
    }
    private func catalogue(for key: String, version: UUID, replacing saved: ClaudeCredential?) async throws -> [Model] {
        var result = [(model:Model,priority:Int,released:String)](), cursor = "", visited = Set<String>()
        for _ in 0..<20 {
            try check(version)
            guard try store.load() == saved else { throw ClaudeFailure.changed }
            let query = cursor.isEmpty ? "" : "&after_id=" + cursor
            let request = try request("models?limit=100" + query,key:key)
            let response = try await http.send(request) {}
            try check(version)
            // Another window can replace or remove the credential while
            // even an unsuccessful request is in flight.
            guard try store.load() == saved else { throw ClaudeFailure.changed }
            let page = try object(response)
            guard let data = page["data"] as? [[String:Any]], let more = page["has_more"] as? Bool else { throw ClaudeFailure.incomplete }
            for value in data {
                guard value["type"] as? String == "model", let id = value["id"] as? String,
                      id.range(of:#"^claude-[a-z0-9._-]{2,120}\z"#,options:.regularExpression) != nil,
                      !id.contains(key), !result.contains(where:{ $0.model.id == id }) else { continue }
                let lifecycle = value["lifecycle"] as? String ?? "active"
                guard ["active","deprecated"].contains(lifecycle) else { continue }
                let title = AIConnectionText.line(value["display_name"] as? String) ?? id
                guard !title.contains(key) else { continue }
                // The advertised family. Older catalogues can describe it only in the display name.
                let family = value["line"] as? String ?? title.lowercased().split(separator:" ").map(String.init).first { Self.families.contains($0) }
                guard let family, let place = Self.families.firstIndex(of:family) else { continue }
                let reasoning = Self.reasoning(value)
                result.append((Model(id:id,title:title,efforts:reasoning.efforts,limit:reasoning.limit),place + (lifecycle == "deprecated" ? Self.families.count : 0),value["created_at"] as? String ?? ""))
            }
            if !more {
                guard !result.isEmpty else { throw ClaudeFailure.noModels }
                // In order of family, the newest of each first. The times are ISO 8601 in UTC, so their text sorts by date.
                return result.enumerated().sorted {
                    ($0.element.priority,$1.element.released,$0.offset) < ($1.element.priority,$0.element.released,$1.offset)
                }.map(\.element.model)
            }
            guard let next = page["last_id"] as? String, next.range(of:#"^[a-zA-Z0-9._-]{1,160}\z"#,options:.regularExpression) != nil,
                  visited.insert(next).inserted else { throw ClaudeFailure.incomplete }
            cursor = next
        }
        throw ClaudeFailure.incomplete
    }
    /// Only a GET of the model catalogue may be made during setup. Keep the
    /// last working key if the replacement fails or the sheet is cancelled.
    func verify(_ key: String? = nil) async throws {
        guard permitted(), !secret.isEmpty else { throw ClaudeFailure.changed }
        if let verification {
            guard key == nil else { throw ClaudeFailure.checking }
            return try await verification.value
        }
        guard operation == nil else {
            if key != nil { throw ClaudeFailure.checking }
            return
        }
        let version = revision
        let saved: ClaudeCredential?
        do { saved = try store.load() }
        catch {
            active = nil; models = []; failure = .storage
            changed()
            throw ClaudeFailure.storage
        }
        if key != nil && observedVersion != saved?.revision {
            invalidateCredential()
            throw ClaudeFailure.changed
        }
        observedVersion = saved?.revision
        hasKey = saved != nil
        // As on Windows (ChatGPTTutor.Claude.cs, RestoreClaudeAsync): a key that is already connected and still the saved one
        // is not checked again each time a pane opens. The check used to take the connection away for as long as it ran, and
        // a question sent meanwhile came back as "Claude is no longer connected" (a real Claude test, 17 December 2026).
        if key == nil, let active, active == saved, selected != nil { return }
        let task = Task { @MainActor in
            try self.check(version)
            guard let value = key ?? saved?.key else {
                self.active = nil; self.models = []; self.failure = nil
                return
            }
            guard Self.isDeveloperKey(value) else { throw ClaudeFailure.key }
            let offered = try await self.catalogue(for:value,version:version,replacing:saved)
            try self.check(version)
            guard try self.store.load() == saved else { throw ClaudeFailure.changed }
            let choice: ClaudeCredential
            if let saved, saved.key == value {
                choice = saved
            } else {
                // A key added again opens at the model last chosen with it, or says that model is unavailable, as on Windows.
                let pinned = self.store.pinnedModel()
                let model = pinned.flatMap { $0.recipient == self.recipientKey(for:value) ? $0.model : nil } ?? offered[0].id
                choice = ClaudeCredential(key:value,model:model)
                try self.store.store(choice,replacing:saved?.revision)
            }
            self.hasKey = true
            self.observedVersion = choice.revision
            self.active = choice
            self.models = offered
            self.failure = nil
        }
        verification = task
        changed()
        defer { if revision == version { verification = nil; changed() } }
        do { try await task.value; try check(version) }
        catch {
            guard version == revision else { throw ClaudeFailure.changed }
            var reason = Self.reason(error)
            do {
                let latest = try store.load()
                hasKey = latest != nil
                observedVersion = latest?.revision
                if saved != latest || (active != nil && active != latest) { reason = .changed }
            } catch { reason = .storage }
            if key == nil || reason == .changed || reason == .storage {
                active = nil; models = []; failure = reason
            }
            throw reason
        }
    }
    private static func reason(_ error: Error) -> ClaudeFailure {
        if let reason = error as? ClaudeFailure { return reason }
        switch error as? CopilotFailure {
        case .timeout?: return .timeout
        // The reply had begun when the connection went: it was not one that could not be made.
        case .interrupted?: return .interrupted
        default: return .connection
        }
    }
    private func invalidateCredential() {
        let latest = try? store.load()
        active = nil
        observedVersion = latest?.revision
        hasKey = latest != nil
        models = []
        failure = .changed
        changed()
    }
    func choose(_ id: String) throws {
        guard permitted(), !isBusy, let active, models.contains(where:{$0.id == id}) else { throw ClaudeFailure.changed }
        // Another model returns to its own level. Choosing the same model again keeps the level while the model still
        // offers it, as on Windows (ChooseClaudeModel, 5.4.4).
        let value = ClaudeCredential(key:active.key,model:id,effort:id == active.model ? selectedEffort : nil)
        do { try store.store(value,replacing:active.revision) }
        catch ClaudeFailure.changed { invalidateCredential(); throw ClaudeFailure.changed }
        if let pin = recipientKey(for:active.key) { store.pinModel(recipient:pin,model:id) }
        observedVersion = value.revision
        self.active = value
        failure = nil
        changed()
    }
    /// A level for the model in use, kept with the key and that model. None returns to the model's own level. It applies
    /// from the next question.
    func chooseEffort(_ level: String?) throws {
        guard permitted(), !isBusy, let active, let model = selected,
              level.map({ model.efforts.contains($0) }) ?? true else { throw ClaudeFailure.changed }
        let value = ClaudeCredential(key:active.key,model:model.id,effort:level)
        do { try store.store(value,replacing:active.revision) }
        catch ClaudeFailure.changed { invalidateCredential(); throw ClaudeFailure.changed }
        if let pin = recipientKey(for:active.key) { store.pinModel(recipient:pin,model:model.id) }
        observedVersion = value.revision
        self.active = value
        failure = nil
        changed()
    }
    func cancelSetup() {
        guard verification != nil else { return }
        revision = UUID()
        verification?.cancel()
        verification = nil
        changed()
    }
    func cancelReply() { operation?.cancel() }
    func reset() {
        revision = UUID()
        operation?.cancel()
        verification?.cancel()
        verification = nil
        active = nil
        models = []
        failure = nil
    }
    func remove() throws {
        guard permitted() else { throw ClaudeFailure.changed }
        do { try store.store(nil,replacing:observedVersion) }
        catch ClaudeFailure.changed { invalidateCredential(); throw ClaudeFailure.changed }
        observedVersion = nil
        hasKey = false
        reset()
        changed()
    }
    /// `progress` is given the text so far each time more of the answer has come: the whole of it, never a piece to add.
    func ask(expected: String, context: ApprovedAIContext, prompt: (instructions:String,json:String),
             progress: ChatGPTTutor.ProgressHandler? = nil) async throws -> ChatGPTTutor.Reply {
        guard !isBusy else { throw ClaudeFailure.checking }
        let version = revision
        dispatched = false
        let task = Task { @MainActor in
            try self.check(version)
            guard let active = self.active, let model = self.selected, self.recipient == expected else { throw ClaudeFailure.changed }
            guard !prompt.json.contains(active.key), !prompt.instructions.contains(active.key) else {
                throw ClaudeFailure.privateKey
            }
            // A chosen level goes as output_config; Model default sends none. As on Windows (5.4.4).
            let effort: String? = self.selectedEffort
            var body: [String:Any] = [
                "model":model.id,"max_tokens":Self.tokens(for:effort,limit:model.limit),"stream":true,
                "system":prompt.instructions + "\nUse the user JSON as reference and answer currentQuestion.",
                "messages":[["role":"user","content":prompt.json]]
            ]
            if let effort { body["output_config"] = ["effort":effort] }
            let payload = try JSONSerialization.data(withJSONObject:body)
            let request = try self.request("messages",key:active.key,payload:payload)
            // The policy, the key and its model: checked before the question goes, before any of its answer is shown and
            // before the whole answer is given.
            @MainActor func current() throws {
                try self.check(version)
                guard self.recipient == expected, try self.store.load() == active else { throw ClaudeFailure.changed }
            }
            try await context.validate()
            try current()
            var reply = ClaudeReplyStream(), shown = ""
            let other = try await self.http.stream(request,dispatched:{
                self.dispatched = true
                context.delivered()
            }) { piece in
                // Nothing that arrives after Stop is read, whatever the network layer hands on.
                try Task.checkCancellation()
                // What had to hold before the question went must hold before any of its answer is shown. A change stops
                // the reply at that moment, and nothing that comes later is shown.
                try current()
                try context.check()
                let ended = try reply.take(piece)
                // What a declined message had begun to say is taken back. Any other shows all that came before it is
                // judged, so that one cut short at a limit keeps its last words. As on Windows (ClaudeClient.cs).
                let text = ended && reply.refused ? "" : try reply.shown(without:active.key)
                if text != shown { shown = text; progress?(text) }
                return ended
            }
            try current()
            try context.check()
            // Anything but a stream of events is an error with its status, or is no answer.
            if let other { _ = try self.object(other); throw ClaudeFailure.incomplete }
            // A stream that ended before the message's own end was cut off, whatever it had shown.
            guard reply.stopped else { throw ClaudeFailure.interrupted }
            return try reply.complete(without:active.key)
        }
        operation = task
        changed()
        defer { operation = nil; changed() }
        do {
            let text = try await withTaskCancellationHandler { try await task.value } onCancel: { task.cancel() }
            try check(version)
            return ChatGPTTutor.Reply(text:text,model:selected?.title ?? "Claude",responseID:"",promptVersion:"statsdirect-claude-v1")
        } catch {
            let saved = version == revision && permitted() ? try? store.load() : nil
            if version != revision || !permitted() || recipient != expected || saved != active || (error as? ClaudeFailure) == .changed {
                if version == revision { active = nil; models = []; hasKey = saved != nil; observedVersion = saved?.revision; failure = .changed }
                throw AIRecipientChanged(message:AIConnectionText.destinationChanged(snapshot(),sent:dispatched),sent:dispatched)
            }
            if Task.isCancelled || error is CancellationError { throw CancellationError() }
            if let reason = error as? AIDataFailure { throw reason }
            // The pane's own check of its documents stopped the reply: its sentence says what changed.
            if let reason = error as? ChatGPTTutor.Failure { throw reason }
            let reason = Self.reason(error)
            if reason == .denied { active = nil; models = []; failure = .savedKeyDenied }
            throw reason
        }
    }
}
