import Foundation
import Security

enum GeminiFailure: Error, LocalizedError {
    case missing, untrusted, profile, signedOut, changed, busy, timeout, connection, model, tool, incomplete, size
    var errorDescription: String? {
        switch self {
        case .missing: return "Install Google Antigravity CLI (agy) for this Mac user, then choose Retry."
        case .untrusted: return "StatsDirect could not verify Google’s signature on Antigravity CLI."
        case .profile: return "StatsDirect could not prepare a private folder for Gemini."
        case .signedOut: return "Continue with Google to use Gemini."
        case .changed: return "Your Gemini connection changed. Check the account before sending again."
        case .busy: return "Please wait for Gemini or stop the current reply."
        case .timeout: return "Gemini took too long to respond. The request was stopped."
        case .connection: return "StatsDirect could not connect to Google Antigravity. Check the installation and choose Retry."
        case .model: return "Google Antigravity did not confirm an available Gemini model. Check AI Options."
        case .tool: return "Gemini requested an action outside this chat. StatsDirect stopped the reply."
        case .incomplete: return "Gemini did not return a complete answer. Check the connection before trying again."
        case .size: return "There is too much material for Gemini. Select fewer cells or start a new conversation."
        }
    }
}

struct GeminiConfiguration {
    let executable: URL
    let arguments: [String]
    let idle, timeout: TimeInterval
    private let verifyGoogle: Bool

    static let standard = GeminiConfiguration()
    private init() {
        executable = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".local/bin/agy")
        arguments = []
        idle = 45
        timeout = 180
        verifyGoogle = true
    }

    /// Constructor injection for offline subprocess tests. No command or flag comes from a document or preference.
    init(executable: URL, arguments: [String] = [], idle: TimeInterval = 45, timeout: TimeInterval = 180) {
        self.executable = executable
        self.arguments = arguments
        self.idle = idle
        self.timeout = timeout
        verifyGoogle = false
    }

    var installed: Bool { FileManager.default.isExecutableFile(atPath:executable.path) }
    func check() throws {
        guard installed else { throw GeminiFailure.missing }
        if verifyGoogle {
            var code: SecStaticCode?, requirement: SecRequirement?
            let rule = #"anchor apple generic and certificate leaf[subject.O] = "Google LLC""#
            guard SecStaticCodeCreateWithPath(executable.resolvingSymlinksInPath() as CFURL, [], &code) == errSecSuccess, let code,
                  SecRequirementCreateWithString(rule as CFString, [], &requirement) == errSecSuccess, let requirement,
                  SecStaticCodeCheckValidity(code, [], requirement) == errSecSuccess else { throw GeminiFailure.untrusted }
        }
    }
}

/// Only the official CLI manages sign-in. The ACP process gets a disposable home, no inherited credentials,
/// no user configuration, an empty directory for each new conversation, and no application capabilities.
private struct GeminiProfile {
    let folder: URL
    let environment: [String:String]
    init(parent: URL) throws {
        let fm = FileManager.default
        let folder = parent.appendingPathComponent("agent-" + UUID().uuidString)
        let home = folder.appendingPathComponent("home")
        let temp = folder.appendingPathComponent("tmp")
        let prefs = home.appendingPathComponent(".gemini/antigravity-cli")
        let blocked = ["command","read_file","write_file","mcp","read_url","execute_url","download_url"].map { $0 + "(*)" }
        let settings: [String:Any] = ["agentMode":"","toolPermission":"strict","allowNonWorkspaceAccess":false,
                                      "permissions":["deny":blocked],"useG1Credits":false,"disableSlashCommands":true]
        let permissions: [FileAttributeKey:Any] = [.posixPermissions:0o700]
        do {
            try fm.createDirectory(at:parent,withIntermediateDirectories:true,attributes:permissions)
            let attributes = try fm.attributesOfItem(atPath:parent.path)
            guard attributes[.type] as? FileAttributeType == .typeDirectory,
                  attributes[.ownerAccountID] as? UInt32 == getuid() else { throw GeminiFailure.profile }
            try fm.setAttributes(permissions,ofItemAtPath:parent.path)
            try fm.createDirectory(at:folder,withIntermediateDirectories:false,attributes:permissions)
            try fm.createDirectory(at:prefs,withIntermediateDirectories:true,attributes:permissions)
            try fm.createDirectory(at:temp,withIntermediateDirectories:false,attributes:permissions)
            try JSONSerialization.data(withJSONObject:settings).write(to:prefs.appendingPathComponent("settings.json"),options:.withoutOverwriting)
        } catch {
            try? fm.removeItem(at:folder)
            throw GeminiFailure.profile
        }
        self.folder = folder
        environment = ["HOME":home.path,"TMPDIR":temp.path,"XDG_CONFIG_HOME":home.appendingPathComponent(".config").path,
                       "XDG_CACHE_HOME":home.appendingPathComponent(".cache").path,"XDG_DATA_HOME":home.appendingPathComponent(".local/share").path,
                       "PATH":"/usr/bin:/bin:/usr/sbin:/sbin","LANG":"en_US.UTF-8","NO_COLOR":"1"]
    }
    func workspace() throws -> URL {
        let path = folder.appendingPathComponent("work-" + UUID().uuidString)
        do { try FileManager.default.createDirectory(at:path,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700]) }
        catch { throw GeminiFailure.profile }
        return path
    }
    func remove() { try? FileManager.default.removeItem(at:folder) }
}

/// Nonblocking pipes keep Stop responsive even if the other end never reads stdin or never completes a line.
/// Commands and protocol diagnostics are private. No raw stderr, credentials or agent errors reach the UI.
@MainActor private final class GeminiProcess {
    private let process = Process(), input = Pipe(), output = Pipe()
    private var buffer = Data()
    private var serial = 0
    private var seen = Set<String>()
    private var promptPending = false
    private var stopped = false
    private(set) var session: String?
    private let configuration: GeminiConfiguration
    private var readFD: Int32 { output.fileHandleForReading.fileDescriptor }
    private var writeFD: Int32 { input.fileHandleForWriting.fileDescriptor }
    private var now: TimeInterval { ProcessInfo.processInfo.systemUptime }
    var running: Bool { !stopped && process.isRunning }
    typealias Object = [String:Any]

    init(_ configuration: GeminiConfiguration, _ profile: GeminiProfile, arguments: [String]) throws {
        self.configuration = configuration
        process.executableURL = configuration.executable
        process.arguments = configuration.arguments + arguments
        process.environment = profile.environment
        process.currentDirectoryURL = try profile.workspace()
        process.standardInput = input
        process.standardOutput = output
        process.standardError = FileHandle.nullDevice
        guard fcntl(writeFD,F_SETNOSIGPIPE,1) == 0,
              fcntl(writeFD,F_SETFL,O_NONBLOCK) == 0,
              fcntl(readFD,F_SETFL,O_NONBLOCK) == 0 else { throw GeminiFailure.connection }
        do { try process.run() } catch { throw GeminiFailure.connection }
        if arguments.first != "acp" { try? input.fileHandleForWriting.close() }
    }

    func stop() {
        guard !stopped else { return }
        stopped = true
        if process.isRunning, promptPending, let session {
            try? reply(["jsonrpc":"2.0","method":"session/cancel","params":["sessionId":session]])
        }
        try? input.fileHandleForWriting.close()
        try? output.fileHandleForReading.close()
        if process.isRunning {
            process.terminate()
            let child = process
            DispatchQueue.main.asyncAfter(deadline:.now()+0.4) {
                if child.isRunning { _ = kill(child.processIdentifier, SIGKILL) }
            }
        }
    }

    private func next() throws -> Int {
        var chunk = [UInt8](repeating:0,count:32768)
        let count = Darwin.read(readFD,&chunk,chunk.count)
        if count > 0 { buffer.append(contentsOf:chunk.prefix(count)) }
        else if count < 0 && errno != EAGAIN && errno != EINTR { throw GeminiFailure.connection }
        return count
    }

    func status(limit: TimeInterval) async throws -> (Int32,String) {
        let deadline = now + limit
        while true {
            try Task.checkCancellation()
            guard !stopped, now < deadline else { throw GeminiFailure.timeout }
            let bytes = try next()
            guard buffer.count <= 32_768 else { throw GeminiFailure.connection }
            if bytes == 0 && !process.isRunning {
                return (process.terminationStatus,String(decoding:buffer,as:UTF8.self))
            }
            if bytes <= 0 { try await Task.sleep(nanoseconds:15_000_000) }
        }
    }

    private func reply(_ object: Object) throws {
        var bytes = try JSONSerialization.data(withJSONObject:object)
        bytes.append(10)
        _ = bytes.withUnsafeBytes { Darwin.write(writeFD,$0.baseAddress,bytes.count) }
    }

    /// A cooperative Stop keeps the same authenticated process. Wait for the exact outstanding
    /// response without showing late text. A stuck, partially written or disconnected pipe is retired.
    func cancelPrompt() async -> Bool {
        guard running, promptPending, let session else { return false }
        try? reply(["jsonrpc":"2.0","method":"session/cancel","params":["sessionId":session]])
        let end = now + 0.35
        while running && now < end {
            if let boundary = buffer.firstIndex(of:10) {
                let line = buffer.prefix(upTo:boundary)
                buffer.removeSubrange(...boundary)
                guard let packet = (try? JSONSerialization.jsonObject(with:line)) as? Object else { return false }
                if packet["method"] != nil { continue }
                guard packet["id"] as? Int == serial, let result = packet["result"] as? Object,
                      let reason = result["stopReason"] as? String, ["cancelled","end_turn"].contains(reason) else { return false }
                promptPending = false
                return true
            }
            guard let size = try? next(), size != 0, buffer.count <= 1_000_000 else { return false }
            if size < 0 { try? await Task.sleep(nanoseconds:10_000_000) }
        }
        return false
    }

    /// Only one RPC may be pending. Keep all permission and delivery checks on the main actor.
    func request(_ method: String, _ params: Object, check: () throws -> Void = {},
                 dispatched: () -> Void = {}, onText: ((String) -> Void)? = nil) async throws -> Object {
        serial += 1
        let deadline = now + configuration.timeout
        var idle = now + configuration.idle
        func current() throws {
            try Task.checkCancellation()
            guard !stopped else { throw CancellationError() }
            guard now < deadline, now < idle else { throw GeminiFailure.timeout }
            try check()
        }
        var data = try JSONSerialization.data(withJSONObject:["jsonrpc":"2.0","id":serial,"method":method,"params":params])
        data.append(10)
        var sent = 0
        while sent < data.count {
            try current()
            let count = data.withUnsafeBytes { Darwin.write(writeFD,$0.baseAddress! + sent,data.count - sent) }
            if count > 0 {
                if sent == 0 { dispatched() }
                sent += count
            } else if count < 0 && (errno == EAGAIN || errno == EINTR) {
                try await Task.sleep(nanoseconds:10_000_000)
            } else { throw GeminiFailure.connection }
        }
        promptPending = method == "session/prompt"
        var answer = "", received = 0
        while true {
            try current()
            guard let end = buffer.firstIndex(of:10) else {
                let n = try next()
                guard n != 0 else { throw GeminiFailure.incomplete }
                if n < 0 { try await Task.sleep(nanoseconds:15_000_000) }
                else { received += n }
                guard buffer.count <= 1_000_000, received <= 4_000_000 else { throw GeminiFailure.size }
                continue
            }
            let line = buffer.prefix(upTo:end)
            buffer.removeSubrange(...end)
            if line.isEmpty { continue }
            guard let packet = (try? JSONSerialization.jsonObject(with:line)) as? Object,
                  packet["jsonrpc"] as? String == "2.0" else { throw GeminiFailure.incomplete }
            if let event = packet["method"] as? String {
                if let id = packet["id"] {
                    if event == "session/request_permission" {
                        try reply(["jsonrpc":"2.0","id":id,"result":["outcome":["outcome":"cancelled"]]])
                    } else {
                        try reply(["jsonrpc":"2.0","id":id,"error":["code":-32601,"message":"Unsupported"]])
                    }
                    throw GeminiFailure.tool
                }
                guard event == "session/update", let info = packet["params"] as? Object, let session,
                      info["sessionId"] as? String == session, let update = info["update"] as? Object else { continue }
                switch update["sessionUpdate"] as? String {
                case "tool_call","tool_call_update": throw GeminiFailure.tool
                case "agent_message_chunk":
                    guard method == "session/prompt", let content = update["content"] as? Object, content["type"] as? String == "text",
                          let text = content["text"] as? String, !text.isEmpty else { continue }
                    guard answer.utf8.count + text.utf8.count <= 1_000_000 else { throw GeminiFailure.size }
                    answer += text
                    idle = now + configuration.idle
                    onText?(answer)
                default: break
                }
                continue
            }
            guard packet["id"] as? Int == serial else { throw GeminiFailure.incomplete }
            if let error = packet["error"] as? Object {
                if error["code"] as? Int == -32000 { throw GeminiFailure.signedOut }
                throw GeminiFailure.connection
            }
            guard var result = packet["result"] as? Object else { throw GeminiFailure.incomplete }
            if method == "session/new" {
                guard let id = result["sessionId"] as? String, !id.isEmpty, id.utf8.count <= 512, seen.insert(id).inserted else { throw GeminiFailure.incomplete }
                session = id
            }
            if method == "session/prompt" {
                guard result["stopReason"] as? String == "end_turn", !answer.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty
                else { throw GeminiFailure.incomplete }
                result["answer"] = answer
                promptPending = false
            }
            return result
        }
    }
}

/// Each connection has its own agent, recipient key and model choice. Each question starts a fresh ACP session.
/// The only history comes from StatsDirect's approved context. Never use the agent's resume or fork features.
@MainActor final class GeminiClient {
    struct Model: Equatable { let id, title: String }
    private typealias Object = [String:Any]
    private let folder: URL
    private let configuration: GeminiConfiguration
    private let permitted: () -> Bool
    private var profile: GeminiProfile?
    private var agent, command: GeminiProcess?
    private var generation = UUID()
    private var verification: Task<Void,Error>?
    private var reply: Task<ChatGPTTutor.Reply,Error>?
    private var active: String?
    private var approval: Data?
    private var marker: URL { folder.appendingPathComponent("connected") }
    private(set) var isSigningIn = false
    private(set) var failure: GeminiFailure?
    private(set) var models = [Model]()
    private(set) var selected: Model?
    private var verified: ChatGPTTutor.Account?
    var account: ChatGPTTutor.Account? { recipient == nil ? nil : verified }
    var changed: () -> Void = {}
    var isChecking: Bool { verification != nil && !isSigningIn }
    var isBusy: Bool { verification != nil || reply != nil }
    var recipient: String? {
        guard permitted(), agent?.running == true, let approval, (try? Data(contentsOf:marker)) == approval else { return nil }
        return active
    }

    init(folder: URL, configuration: GeminiConfiguration = .standard, permitted: @escaping () -> Bool) {
        self.folder = folder
        self.configuration = configuration
        self.permitted = permitted
        // The supported CLI exposes no stable user + workspace IDs for this sign-in. AIRecipient.unidentified
        // intentionally requires a new grant on a fresh connection, even if the display email is the same.
    }

    func snapshot(checking: Bool = false) -> AIConnectionSnapshot {
        let state: AIConnectionState
        if !permitted() { state = .disabled }
        else if isSigningIn { state = .signingIn }
        else if !configuration.installed || failure == .untrusted { state = .setup }
        else if isChecking || checking { state = .restoring }
        else if recipient != nil { state = .connected }
        else if let failure, failure != .signedOut, failure != .changed { state = .offline }
        else { state = .signedOut }
        return .init(provider:.gemini,state:state,account:state == .connected ? account?.email : nil,workspace:nil,
                     recipient:state == .connected ? recipient : nil)
    }

    private func check(_ version: UUID) throws {
        try Task.checkCancellation()
        guard generation == version, permitted() else { throw GeminiFailure.changed }
    }

    private func run(_ args: [String], version: UUID) async throws -> (Int32,String) {
        try check(version)
        guard let profile else { throw GeminiFailure.changed }
        let action = try GeminiProcess(configuration, profile, arguments:args)
        command = action
        defer {
            action.stop()
            if command === action { command = nil }
        }
        let result = try await action.status(limit:args.count == 1 ? configuration.timeout : min(15,configuration.timeout))
        try check(version)
        return result
    }

    private func identity(_ version: UUID) async throws -> ChatGPTTutor.Account {
        let (status, output) = try await run(["login","--status"],version:version)
        if status == 1 { throw GeminiFailure.signedOut }
        guard status == 0 else { throw GeminiFailure.connection }
        // The exit status is the documented contract. Show an account only when the status contains one email.
        let addresses = Set(output.matches(of: #/[\w.+-]+@[\w.-]+\.[a-zA-Z]{2,}/#).map { String($0.output).lowercased() })
        guard addresses.count <= 1 else { throw GeminiFailure.changed }
        return .init(email:addresses.first ?? "",plan:"")
    }

    private func readModels(_ result: Object) throws -> ([Model],String) {
        guard let options = result["configOptions"] as? [Object],
              let model = options.first(where:{ $0["id"] as? String == "model" && $0["type"] as? String == "select" }),
              let values = model["options"] as? [Object], let current = model["currentValue"] as? String else { throw GeminiFailure.model }
        var list = [Model](), seen = Set<String>()
        for item in values.flatMap({ $0["options"] as? [Object] ?? [$0] }) {
            guard let id = item["value"] as? String, let name = item["name"] as? String,
                  AIConnectionText.usableModelName(id), AIConnectionText.usableModelName(name) else { continue }
            guard seen.insert(id).inserted else { throw GeminiFailure.model }
            guard name.lowercased().hasPrefix("gemini ") else { continue }
            list.append(.init(id:id,title:name))
        }
        guard !list.isEmpty else { throw GeminiFailure.model }
        return (list,current)
    }

    private func newSession(_ version: UUID) async throws -> ([Model],String) {
        try check(version)
        guard let profile, let agent else { throw GeminiFailure.changed }
        let result = try await agent.request("session/new",["cwd":try profile.workspace().path,"mcpServers":[]]) {
            try self.check(version)
        }
        return try readModels(result)
    }

    private func connect(interactive: Bool) async throws {
        if let verification, !interactive { return try await verification.value }
        guard !isBusy else { throw GeminiFailure.busy }
        guard permitted() else { throw GeminiFailure.changed }
        let oldMarker = try? Data(contentsOf:marker)
        if !interactive && oldMarker == nil {
            reset()
            failure = configuration.installed ? nil : .missing
            return
        }
        if interactive || recipient == nil { reset() }
        let version = generation
        isSigningIn = interactive
        let task = Task { @MainActor in
            try self.check(version)
            try self.configuration.check()
            if self.profile == nil { self.profile = try GeminiProfile(parent:self.folder) }
            if interactive {
                let (status, _) = try await self.run(["login"],version:version)
                guard status == 0 else { throw GeminiFailure.signedOut }
            }
            let identity = try await self.identity(version)
            if let active = self.active, self.recipient == active, self.account == identity { return }
            if self.active != nil { throw GeminiFailure.changed }
            guard let profile = self.profile else { throw GeminiFailure.changed }
            let agent = try GeminiProcess(self.configuration, profile, arguments:["acp","--sandbox","--disable-telemetry"])
            self.agent = agent
            let result = try await agent.request("initialize",[
                "protocolVersion":1, "clientCapabilities":Object(),
                "clientInfo":["name":"StatsDirect","version":Bundle.main.object(forInfoDictionaryKey:"CFBundleShortVersionString") as? String ?? "preview"]
            ]) { try self.check(version) }
            guard result["protocolVersion"] as? Int == 1 else { throw GeminiFailure.connection }
            let (available, current) = try await self.newSession(version)
            try self.check(version)
            guard (try? Data(contentsOf:self.marker)) == oldMarker else { throw GeminiFailure.changed }
            let marker = interactive ? Data(UUID().uuidString.utf8) : oldMarker
            guard let marker, UUID(uuidString:String(decoding:marker,as:UTF8.self)) != nil else { throw GeminiFailure.profile }
            if interactive { try marker.write(to:self.marker,options:.atomic) }
            self.approval = marker
            self.verified = identity
            self.active = AIRecipient.unidentified(provider:AIProvider.gemini.id)
            self.models = available
            self.selected = available.first { $0.id == current } ?? available.first
        }
        verification = task
        changed()
        defer {
            if version == generation { verification = nil; isSigningIn = false }
            changed()
        }
        do {
            try await withTaskCancellationHandler { try await task.value } onCancel: { task.cancel() }
            try check(version)
            failure = nil
        } catch {
            guard version == generation else { throw CancellationError() }
            let problem = (error as? GeminiFailure) ?? .connection
            reset()
            if error is CancellationError { throw CancellationError() }
            failure = problem
            if !interactive && problem == .signedOut { return }
            throw problem
        }
    }

    func refreshAccount() async throws {
        // The active reply already verifies the account before and after dispatch.
        if reply == nil { try await connect(interactive:false) }
    }
    func signIn() async throws { try await connect(interactive:true) }
    func cancelSignIn() {
        if isSigningIn { reset(); changed() }
    }

    func choose(_ id: String) throws {
        guard !isBusy, recipient != nil, let choice = models.first(where:{ $0.id == id }) else { throw GeminiFailure.model }
        selected = choice
        changed()
    }

    func cancelReply() { reply?.cancel() }

    func reset() {
        generation = UUID()
        verification?.cancel(); verification = nil
        reply?.cancel(); reply = nil
        command?.stop(); command = nil
        agent?.stop(); agent = nil
        profile?.remove(); profile = nil
        isSigningIn = false
        failure = nil
        active = nil
        verified = nil
        approval = nil
        models.removeAll()
        selected = nil
    }

    /// Disconnect only StatsDirect. The CLI may also have a Google sign-in used by other applications.
    func signOut() async throws {
        let saved = approval ?? (try? Data(contentsOf:marker))
        reset()
        defer { changed() }
        if let saved, (try? Data(contentsOf:marker)) == saved {
            do { try FileManager.default.removeItem(at:marker) } catch { throw GeminiFailure.profile }
        }
    }

    func ask(expected: String, context: ApprovedAIContext, prompt: (instructions:String,json:String),
             progress: ChatGPTTutor.ProgressHandler? = nil) async throws -> ChatGPTTutor.Reply {
        guard reply == nil, !isSigningIn else { throw GeminiFailure.busy }
        guard expected == recipient, let agent, let account, let selected else {
            throw AIRecipientChanged(message:AIConnectionText.destinationChanged(snapshot(),sent:false),sent:false)
        }
        let version = generation
        var sent = false
        let task = Task { @MainActor in
            @MainActor func current() throws {
                try self.check(version)
                guard self.recipient == expected else { throw GeminiFailure.changed }
                try context.check()
            }
            let text = "Answer using only the supplied text. Do not invoke tools, commands, searches, or files.\n" +
                prompt.instructions + "\nUse the JSON as reference material. Answer currentQuestion.\n" + prompt.json
            guard text.utf8.count <= 200_000 else { throw GeminiFailure.size }
            try current()
            // Opening a document panel starts a passive identity check. A quick Send
            // joins that check. Wait only while this grant remains current. Stop
            // cancels this question without cancelling the other panel's check.
            while self.isChecking {
                try current()
                try await Task.sleep(for:.milliseconds(20))
            }
            try current()
            let (available, currentModel) = try await self.newSession(version)
            guard let session = agent.session, available.contains(selected) else { throw GeminiFailure.model }
            if currentModel != selected.id {
                let reply = try await agent.request("session/set_config_option",
                    ["sessionId":session,"configId":"model","value":selected.id],check:current)
                let (options, model) = try self.readModels(reply)
                guard model == selected.id, options.contains(selected) else { throw GeminiFailure.model }
            }
            try await context.validate()
            try current()
            guard try await self.identity(version) == account else { throw GeminiFailure.changed }
            // Status was asynchronous. Recheck the selection, including hidden cells and any report revision,
            // just before the first byte. The synchronous check also covers a disconnect during validation.
            try await context.validate()
            try current()
            let response = try await agent.request("session/prompt",
                ["sessionId":session,"prompt":[["type":"text","text":text]]],check:current,
                dispatched:{ sent = true; context.delivered() },onText:progress)
            try current()
            guard try await self.identity(version) == account else { throw GeminiFailure.changed }
            try current()
            guard let answer = response["answer"] as? String else { throw GeminiFailure.incomplete }
            return ChatGPTTutor.Reply(text:answer,model:selected.title,responseID:"",promptVersion:"statsdirect-gemini-v1")
        }
        reply = task
        changed()
        defer { if version == generation { reply = nil }; changed() }
        do {
            return try await withTaskCancellationHandler { try await task.value } onCancel: { task.cancel() }
        } catch {
            let reason = error as? GeminiFailure
            let different = generation != version || !permitted() || reason == .changed || reason == .signedOut
            let cancelled = Task.isCancelled || error is CancellationError
            let local = error is AIDataFailure || error is ChatGPTTutor.Failure || reason == .size
            let keep: Bool
            if !different, !sent, local {
                // Validation can fail before the prompt starts, for example after a changed selection.
                keep = true
            } else if !different, sent, cancelled || local || reason == .timeout {
                // Cancellation has already reached the caller's task. Use a separate bounded task to drain.
                keep = await Task { @MainActor in await agent.cancelPrompt() }.value
            } else { keep = false }
            let changedDuringStop = generation != version || !permitted() || (keep && self.recipient != expected)
            if generation == version, !keep || changedDuringStop {
                reset()
                failure = reason ?? (different || changedDuringStop ? .changed : .connection)
            }
            if different || changedDuringStop {
                throw AIRecipientChanged(message:AIConnectionText.destinationChanged(snapshot(),sent:sent),sent:sent)
            }
            if cancelled { throw CancellationError() }
            if error is AIDataFailure || error is ChatGPTTutor.Failure { throw error }
            throw reason ?? GeminiFailure.connection
        }
    }
}
