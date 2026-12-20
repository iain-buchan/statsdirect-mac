import Foundation
import Darwin
import CoreFoundation

/// The prototype's R worker has its own process and private control channel.
/// Neither user stdin nor printed R output is interpreted as control traffic.
@MainActor final class RConsoleSession {
    private static var pendingShutdowns = Set<UUID>()
    private static var shutdownWaiters: [CheckedContinuation<Void, Never>] = []
    private static var shutdownCallbacks: [@MainActor () -> Void] = []
    static var hasPendingShutdowns: Bool { !pendingShutdowns.isEmpty }

    /// App termination must keep its run loop alive until retired workers have
    /// finished. Closing a tab and Restart remain immediate and nonblocking.
    static func waitForPendingShutdowns() async {
        guard hasPendingShutdowns else { return }
        await withCheckedContinuation { shutdownWaiters.append($0) }
    }
    /// NSApplication.terminateLater runs a nested modal event loop. A new Swift
    /// main-actor Task can be starved there, so Quit uses a run-loop callback.
    static func whenShutdownComplete(_ completion: @escaping @MainActor () -> Void) {
        guard hasPendingShutdowns else { completion(); return }
        shutdownCallbacks.append(completion)
    }
    private static func beginShutdown() -> UUID {
        let id = UUID(); pendingShutdowns.insert(id); return id
    }
    private static func finishShutdown(_ id: UUID) {
        guard pendingShutdowns.remove(id) != nil, pendingShutdowns.isEmpty else { return }
        let waiters = shutdownWaiters; shutdownWaiters = []
        waiters.forEach { $0.resume() }
        let callbacks = shutdownCallbacks; shutdownCallbacks = []
        callbacks.forEach { $0() }
    }
    nonisolated private static func deliverShutdownCompletion(_ id: UUID) {
        let main = CFRunLoopGetMain()
        let modes = [CFRunLoopMode.defaultMode.rawValue, CFRunLoopMode.commonModes.rawValue,
                     "NSModalPanelRunLoopMode" as CFString] as CFArray
        CFRunLoopPerformBlock(main, modes) {
            MainActor.assumeIsolated { Self.finishShutdown(id) }
        }
        CFRunLoopWakeUp(main)
    }

    var onEvent: (([String: Any]) -> Void)?
    private(set) var sessionId = ""
    private(set) var generation = 0
    private(set) var state = "stopped"
    private(set) var prompt = "> "
    /// R's working directory: the user's home folder, where a file written from R without a folder stays (RSessionFolders).
    let workingDirectory: URL
    /// This console's own files, its charts: a private folder that goes when the console closes (RSessionFolders).
    private(set) var sessionFolder: URL?
    /// The chart files of the R started last, in a folder of their own in sessionFolder: each R numbers its charts from
    /// one, so an R that Restart is retiring can never write over its successor's.
    private(set) var plotsFolder: URL?
    private(set) var inputRequestId: String?
    private(set) var commandId: String?
    var isRunning: Bool { startup != nil || process?.isRunning == true }
    /// Seconds the launched worker has to report that R is ready; tests shorten it.
    static var readyDeadline: TimeInterval = 25
    var isBusy: Bool { ["starting", "busy", "input", "interrupting"].contains(state) }

    private let worker: URL
    private let bootstrap: URL
    private let rExecutable: () -> String?
    private let privateLibrary: URL?
    /// Where the worker's private folder is made: the user's temporary folder, where removeLeftoverPrivateFolders looks.
    private let temporaryRoot: URL
    private var process: Process?
    private var startup: Task<Void, Never>?
    private var homeProbe: RConsoleHomeProbe?
    private var timer: DispatchSourceTimer?
    private var channel: RConsoleFIFOChannel?
    private var eventReader: FileHandle?
    private var ipcDirectory: URL?
    private var rawReaders: [RConsolePipeReader] = []
    private var eventBuffer = Data()
    private var rawBuffers: [String: Data] = [:]
    private var workerSequence = -1
    private var viewSequence = -1
    private var lifecycle = UUID()
    private var interruptRequested = false
    private var inputMaximumBytes = 4094
    private var inputAddToHistory = false
    private var interruptSignal: Int32 = SIGINT
    private var closing = false
    private let maximumEventBytes = 8 * 1024 * 1024

    init(worker: URL, bootstrap: URL, workingDirectory: URL = RSessionFolders.workingDirectory,
         privateLibrary: URL? = nil,
         rExecutable: @escaping () -> String? = { RRuntime.executable() },
         temporaryRoot: URL = FileManager.default.temporaryDirectory) {
        self.worker = worker
        self.bootstrap = bootstrap
        self.workingDirectory = workingDirectory
        self.rExecutable = rExecutable
        self.privateLibrary = privateLibrary
        self.temporaryRoot = temporaryRoot
    }

    /// Give the renderer a retryable session while external R/setup is pending.
    func prepareForSetup() {
        shutdown(announce: false)
        generation += 1; sessionId = UUID().uuidString; lifecycle = UUID()
        workerSequence = -1; viewSequence = -1; eventBuffer.removeAll(); rawBuffers.removeAll()
        commandId = nil; inputRequestId = nil; interruptRequested = false; closing = false
        state = "starting"; prompt = "> "
        emit(["type": "session"])
        emit(["type": "state", "state": state, "prompt": prompt])
    }
    func setupFailed(_ message: String) {
        emit(["type": "notice", "text": message])
        state = "stopped"
        emit(["type": "state", "state": state, "prompt": prompt])
    }

    func start() {
        guard !isRunning else { return }
        generation += 1; sessionId = UUID().uuidString; lifecycle = UUID()
        workerSequence = -1; viewSequence = -1; eventBuffer.removeAll(); rawBuffers.removeAll()
        commandId = nil; inputRequestId = nil; interruptRequested = false; closing = false
        inputMaximumBytes = 4094; inputAddToHistory = false
        interruptSignal = SIGINT
        state = "starting"; prompt = "> "
        emit(["type": "session"])
        emit(["type": "state", "state": state, "prompt": prompt])
        guard FileManager.default.isExecutableFile(atPath: worker.path),
              FileManager.default.isReadableFile(atPath: bootstrap.path) else {
            fail("The interactive R helper is missing. Reinstall StatsDirect before starting R."); return
        }
        guard let executable = rExecutable() else {
            fail("R is not installed. Use Install R to set it up before starting this console."); return
        }
        let token = lifecycle
        let probe = RConsoleHomeProbe()
        homeProbe = probe
        startup = Task { [weak self] in
            let result = await Task.detached(priority: .userInitiated) {
                Self.resolveRHome(executable, probe: probe)
            }.value
            guard let self, self.lifecycle == token, !Task.isCancelled else { return }
            self.startup = nil
            self.homeProbe = nil
            switch result {
            case .success(let home):
                do { try self.launch(rHome: home, token: token) }
                catch { self.fail("R could not start: " + error.localizedDescription) }
            case .failure(let error): self.fail(error.message)
            }
        }
    }

    @discardableResult func submit(source: String, origin: String = "console", preparePackages: Bool = false) -> Bool {
        guard ["ready", "continuation"].contains(state), !interruptRequested,
              process?.isRunning == true, let channel else {
            emit(["type": "notice", "text": "Wait for R's input prompt before submitting another command."]); publishCurrentState(); return false
        }
        guard !source.utf8.contains(0) else {
            emit(["type": "notice", "text": "R input cannot contain a NUL character."]); publishCurrentState(); return false
        }
        let id = state == "continuation" ? (commandId ?? UUID().uuidString) : UUID().uuidString
        let payload = id + "\n" + source
        guard payload.utf8.count <= RConsoleFIFOChannel.maximumPayload else {
            emit(["type": "notice", "text": "This console submission exceeds the prototype's 8 MiB input limit."]); publishCurrentState(); return false
        }
        commandId = id; inputRequestId = nil; state = "busy"
        emit(["type": "inputEcho", "text": source, "prompt": prompt, "origin": origin, "commandId": id])
        emit(["type": "state", "state": state, "commandId": id])
        let token = lifecycle
        // Only native AI actions select P. Ordinary console input always uses E.
        channel.send(operation: preparePackages ? 80 : 69, payload: payload) { [weak self] error in
            guard let self, self.lifecycle == token, let error else { return }
            self.fail("R input could not be delivered: " + error)
        }
        return true
    }

    /// Runs StatsDirect's own code at R's prompt (saving or loading a session's variables) and returns the ID of its
    /// command, or nil when R is not idle at its prompt. Its echo carries the origin "service", which the console pane
    /// keeps out of the Console, the Script and the command history.
    func service(_ source: String) -> String? {
        guard state == "ready", !interruptRequested, process?.isRunning == true else { return nil }
        return submit(source: source, origin: "service") ? commandId : nil
    }

    @discardableResult func reply(requestId: String, text: String) -> Bool {
        guard state == "input", !interruptRequested, requestId == inputRequestId,
              process?.isRunning == true, let channel else { publishCurrentState(); return false }
        let payload = requestId + "\n" + text
        guard !text.utf8.contains(0), !text.contains("\n"), !text.contains("\r"), text.utf8.count <= inputMaximumBytes,
              payload.utf8.count <= RConsoleFIFOChannel.maximumPayload else {
            emit(["type": "notice", "text": "R needs a single-line answer of at most \(inputMaximumBytes) UTF-8 bytes, without NUL characters. Please shorten the answer and try again."])
            publishCurrentState(); return false
        }
        inputRequestId = nil; state = "busy"
        emit(["type": "inputEcho", "text": text, "prompt": prompt, "origin": "input", "requestId": requestId])
        emit(["type": "state", "state": state])
        let token = lifecycle
        channel.send(operation: 73, payload: payload) { [weak self] error in
            guard let self, self.lifecycle == token, let error else { return }
            self.fail("The answer could not be delivered to R: " + error)
        }
        return true
    }

    func interrupt() {
        guard let process, process.isRunning, ["busy", "input", "continuation"].contains(state) else { return }
        inputRequestId = nil; interruptRequested = true; state = "busy"
        emit(["type": "state", "state": state, "interrupting": true])
        emit(["type": "notice", "text": "Interrupt requested. R will return to its prompt after the current operation unwinds."])
        // No blank line or EOF is sent: either could answer a question and run
        // code that should have been interrupted. This PID belongs to our worker.
        if process.processIdentifier > 0 { _ = Darwin.kill(process.processIdentifier, interruptSignal) }
    }

    func restart() {
        shutdown(announce: false)
        start()
    }

    func shutdown() { shutdown(announce: true) }

    /// The console is closing: R stops, and this console's own files go once it has.
    func close() { shutdown(announce: true, close: true) }

    private func launch(rHome: String, token: UUID) throws {
        let fm = FileManager.default
        // One folder for the console's own files serves every R it starts, so a chart stays available after Restart.
        if sessionFolder.map({ !fm.fileExists(atPath: $0.path) }) ?? true {
            sessionFolder = try RSessionFolders.make(RSessionFolders.sessionPrefix, in: temporaryRoot)
        }
        guard let own = sessionFolder else { throw CocoaError(.fileNoSuchFile) }
        let plots = own.appendingPathComponent("R-" + sessionId, isDirectory: true)
        try fm.createDirectory(at: plots, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        plotsFolder = plots
        let ipc = temporaryRoot.appendingPathComponent(Self.privateFolderPrefix + UUID().uuidString, isDirectory: true)
        try fm.createDirectory(at: ipc, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        ipcDirectory = ipc
        // A crash can leave this folder, whose event log holds each command's full text, data included. Naming this
        // StatsDirect now, before anything is in it, and its worker once started, lets a later start remove the folder
        // once both have gone, and keeps another StatsDirect's clean-up away while either runs (removeLeftoverPrivateFolders).
        let processes = ipc.appendingPathComponent(Self.processRecordName)
        var users = RConsolePrivateFolderRecord(host: .current, worker: nil)
        try? JSONEncoder().encode(users).write(to: processes, options: .atomic)
        // R owns everything under this private temporary root. Retire it only
        // after its worker exits. R works in the user's home folder, which is
        // never swept: a file written there from R is the user's.
        let rTemporary = ipc.appendingPathComponent("Rtmp", isDirectory: true)
        try fm.createDirectory(at: rTemporary, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        let fifo = ipc.appendingPathComponent("input"), events = ipc.appendingPathComponent("events.ndjson")
        guard Darwin.mkfifo(fifo.path, 0o600) == 0 else { throw posixError("Could not create the private R input channel") }
        guard fm.createFile(atPath: events.path, contents: Data(), attributes: [.posixPermissions: 0o600]) else {
            throw CocoaError(.fileWriteUnknown)
        }
        channel = try RConsoleFIFOChannel(fifo)
        eventReader = try FileHandle(forReadingFrom: events)
        let task = Process(), stdout = Pipe(), stderr = Pipe()
        task.executableURL = worker
        task.arguments = ["--r-home", rHome, "--input", fifo.path, "--events", events.path,
                          "--workdir", workingDirectory.path, "--plots", plots.path, "--bootstrap", bootstrap.path, "--session", sessionId]
        task.currentDirectoryURL = workingDirectory
        task.standardInput = FileHandle.nullDevice
        task.standardOutput = stdout; task.standardError = stderr
        var environment = ProcessInfo.processInfo.environment
        environment["R_HOME"] = rHome
        environment["LC_CTYPE"] = "en_US.UTF-8"
        environment["TMPDIR"] = rTemporary.path
        if let privateLibrary { environment["STATSDIRECT_CONSOLE_R_LIBRARY"] = privateLibrary.path }
        task.environment = environment
        task.terminationHandler = { [weak self] child in
            DispatchQueue.main.async { [weak self] in
                guard let self, self.lifecycle == token else { return }
                self.workerExited(child, token: token)
            }
        }
        process = task
        rawReaders = [
            RConsolePipeReader(stdout.fileHandleForReading) { [weak self] bytes in
                DispatchQueue.main.async { [weak self] in
                    guard let self, self.lifecycle == token else { return }
                    self.consumeRaw(bytes, stream: "stdout")
                }
            },
            RConsolePipeReader(stderr.fileHandleForReading) { [weak self] bytes in
                DispatchQueue.main.async { [weak self] in
                    guard let self, self.lifecycle == token else { return }
                    self.consumeRaw(bytes, stream: "stderr")
                }
            }
        ]
        try task.run()
        users.worker = RProcessIdentity.of(task.processIdentifier)
        try? JSONEncoder().encode(users).write(to: processes, options: .atomic)
        try? stdout.fileHandleForWriting.close(); try? stderr.fileHandleForWriting.close()
        let source = DispatchSource.makeTimerSource(queue: .main)
        source.schedule(deadline: .now(), repeating: .milliseconds(30), leeway: .milliseconds(5))
        source.setEventHandler { [weak self] in
            MainActor.assumeIsolated {
                guard let self, self.lifecycle == token else { return }
                self.readEvents()
            }
        }
        timer = source; source.resume()
        // The launched worker has a deadline for its first ready event, as Windows gives R 25 seconds (RConsoleSession.cs).
        // It belongs to this launch: a restart or close retires it, and a failure goes through the ordinary shutdown
        // (reliability audit R7).
        DispatchQueue.main.asyncAfter(deadline: .now() + Self.readyDeadline) { [weak self] in
            MainActor.assumeIsolated {
                guard let self, self.lifecycle == token, self.state == "starting", !self.closing else { return }
                self.fail("The interactive console could not start (R did not become ready within \(Int(Self.readyDeadline)) seconds). Restart R tries it again.")
            }
        }
    }

    @discardableResult private func readEvents() -> Bool {
        guard let reader = eventReader, !closing else { return false }
        do {
            let bytes = try reader.read(upToCount: 256 * 1024) ?? Data()
            eventBuffer.append(bytes)
            while let newline = eventBuffer.firstIndex(of: 10) {
                let line = eventBuffer.subdata(in: 0..<newline)
                eventBuffer.removeSubrange(0...newline)
                if line.isEmpty { continue }
                guard line.count <= maximumEventBytes,
                      let event = try JSONSerialization.jsonObject(with: line) as? [String: Any] else {
                    fail("R returned a malformed console event."); return false
                }
                consumeWorker(event)
                if closing || eventReader == nil { return false }
            }
            if eventBuffer.count > maximumEventBytes { fail("An R console event exceeds the prototype's size limit.") }
            return !bytes.isEmpty
        } catch { fail("The private R event channel could not be read: " + error.localizedDescription); return false }
    }

    private func consumeWorker(_ event: [String: Any]) {
        guard event["protocolVersion"] as? Int == 1, event["sessionId"] as? String == sessionId,
              let sequence = event["seq"] as? Int, sequence > workerSequence,
              let type = event["type"] as? String else {
            // Events from a retired generation or duplicate sequence are stale,
            // not fresh input, output or permission to act in this session.
            return
        }
        workerSequence = sequence
        var forwarded = event
        forwarded["backendSeq"] = sequence
        switch type {
        case "state":
            guard let next = event["state"] as? String,
                  ["ready", "busy", "continuation", "input", "stopped"].contains(next) else {
                fail("R returned an unrecognised console state."); return
            }
            if interruptRequested && next != "ready" && next != "stopped" {
                // An input event already in flight cannot undo a Stop request.
                return
            }
            state = next
            if let value = event["prompt"] as? String { prompt = value }
            if let value = event["commandId"] as? String { commandId = value }
            if next == "ready" || next == "stopped" {
                inputRequestId = nil; commandId = nil; interruptRequested = false
            }
        case "inputRequested":
            guard !interruptRequested, let id = event["requestId"] as? String, !id.isEmpty else { return }
            inputRequestId = id; state = "input"
            inputMaximumBytes = min(max(event["maxAnswerBytes"] as? Int ?? 4094, 0), RConsoleFIFOChannel.maximumPayload)
            inputAddToHistory = event["addToHistory"] as? Bool ?? false
            if let value = event["prompt"] as? String { prompt = value }
        case "commandAccepted":
            if let value = event["commandId"] as? String { commandId = value }
        case "commandFinished":
            inputRequestId = nil
            // Completion does not itself advertise ready. Wait for R's state
            // event after the evaluator has unwound and restored its top level.
        case "inputRejected":
            forwarded["type"] = "notice"
            forwarded["text"] = event["reason"] as? String ?? "R did not accept that answer. Please try again."
        case "plot":
            guard let path = event["path"] as? String, let directory = plotsFolder else { return }
            let file = URL(fileURLWithPath: path).resolvingSymlinksInPath().standardizedFileURL
            let root = directory.resolvingSymlinksInPath().standardizedFileURL.path + "/"
            let extensionName = file.pathExtension.lowercased()
            guard file.path.hasPrefix(root), ["pdf", "svg"].contains(extensionName) else {
                emit(["type": "notice", "text": "A plot outside this console's output folder was not opened."]); return
            }
            forwarded["path"] = file.path
            forwarded["mime"] = extensionName == "svg" ? "image/svg+xml" : "application/pdf"
        case "output":
            guard event["text"] is String, ["stdout", "stderr"].contains(event["stream"] as? String ?? "stdout") else { return }
        case "started", "capabilities":
            let capabilities = event["capabilities"] as? [String: Any] ?? event
            if let value = capabilities["interruptSignal"] as? String {
                if value == "SIGUSR1" { interruptSignal = SIGUSR1 }
                else if value == "SIGINT" { interruptSignal = SIGINT }
            }
        case "notice", "exited": break
        default: return
        }
        emit(forwarded)
    }

    private func consumeRaw(_ bytes: Data, stream: String) {
        guard !bytes.isEmpty else { return }
        var data = rawBuffers[stream] ?? Data(); data.append(bytes)
        let count = Self.completeUTF8Prefix(data)
        if count > 0 {
            let text = String(decoding: data.prefix(count), as: UTF8.self)
            emit(["type": "output", "stream": stream, "text": text])
            data.removeFirst(count)
        }
        rawBuffers[stream] = data
    }

    private func workerExited(_ child: Process, token: UUID) {
        guard process === child, lifecycle == token else { return }
        rawReaders.forEach { $0.finish() }
        // Give pending pipe chunks a main-queue turn before the final event.
        DispatchQueue.main.asyncAfter(deadline: .now() + .milliseconds(40)) { [weak self] in
            guard let self, self.lifecycle == token, self.process === child else { return }
            self.finishExitedWorker(child, token: token)
        }
    }

    private func finishExitedWorker(_ child: Process, token: UUID) {
        guard lifecycle == token, process === child else { return }
        // Drain bounded chunks over main-queue turns rather than dropping a
        // final burst or freezing the UI while the child is already stopped.
        if readEvents() {
            DispatchQueue.main.async { [weak self] in self?.finishExitedWorker(child, token: token) }
            return
        }
        guard lifecycle == token, process === child else { return }
        for (stream, bytes) in rawBuffers where !bytes.isEmpty {
            emit(["type": "output", "stream": stream, "text": String(decoding: bytes, as: UTF8.self)])
        }
        rawBuffers.removeAll()
        releaseIO()
        process = nil; state = "stopped"; commandId = nil; inputRequestId = nil
        emit(["type": "state", "state": "stopped"])
        emit(["type": "exited", "status": child.terminationStatus, "expected": closing])
    }

    private func shutdown(announce: Bool, close: Bool = false) {
        let child = process
        lifecycle = UUID(); startup?.cancel(); startup = nil
        if let probe = homeProbe {
            let retirement = Self.beginShutdown()
            probe.cancel { Self.deliverShutdownCompletion(retirement) }
            homeProbe = nil
        }
        inputRequestId = nil; commandId = nil; interruptRequested = false; closing = true
        // Keep the retired worker's input channel alive long enough to deliver
        // Q. Closing it in releaseIO would skip R's device/finalizer cleanup.
        let retiredChannel = channel, retiredIPC = ipcDirectory, retiredReaders = rawReaders
        let retiredSession = close ? sessionFolder : nil
        channel = nil; ipcDirectory = nil
        if close { sessionFolder = nil; plotsFolder = nil }
        // Native package exit finalizers can still write directly to stdout or
        // stderr. Drain those pipes until exit instead of causing SIGPIPE.
        rawReaders = []
        releaseIO(); process = nil; state = "stopped"
        if let child, child.isRunning {
            child.terminationHandler = nil
            let retirement = Self.beginShutdown()
            retiredChannel?.send(operation: 81, payload: "") { _ in }
            // Waiting and escalation are off the main thread. The old process,
            // channel and directory are captured independently of a restarted
            // session, so an old callback cannot touch its replacement.
            DispatchQueue.global(qos: .utility).async {
                let graceDeadline = DispatchTime.now().uptimeNanoseconds + 700_000_000
                while child.isRunning && DispatchTime.now().uptimeNanoseconds < graceDeadline { usleep(10_000) }
                if child.isRunning {
                    retiredChannel?.close()
                    child.terminate()
                    let terminateDeadline = DispatchTime.now().uptimeNanoseconds + 700_000_000
                    while child.isRunning && DispatchTime.now().uptimeNanoseconds < terminateDeadline { usleep(10_000) }
                    let pid = child.processIdentifier
                    if child.isRunning, pid > 0 { _ = Darwin.kill(pid, SIGKILL) }
                }
                child.waitUntilExit()
                retiredChannel?.close()
                retiredReaders.forEach { $0.finish() }
                if let retiredIPC { try? FileManager.default.removeItem(at: retiredIPC) }
                if let retiredSession { try? FileManager.default.removeItem(at: retiredSession) }
                Self.deliverShutdownCompletion(retirement)
            }
        } else {
            retiredChannel?.close()
            retiredReaders.forEach { $0.finish() }
            if let retiredIPC { try? FileManager.default.removeItem(at: retiredIPC) }
            if let retiredSession { try? FileManager.default.removeItem(at: retiredSession) }
        }
        if announce { emit(["type": "state", "state": "stopped"]) }
    }

    private func releaseIO() {
        timer?.setEventHandler {}; timer?.cancel(); timer = nil
        channel?.close(); channel = nil
        try? eventReader?.close(); eventReader = nil
        rawReaders.forEach { $0.finish() }; rawReaders.removeAll()
        eventBuffer.removeAll()
        if let directory = ipcDirectory { try? FileManager.default.removeItem(at: directory) }
        ipcDirectory = nil
    }

    private func fail(_ message: String) {
        emit(["type": "notice", "text": message])
        shutdown(announce: true)
    }

    private func emit(_ values: [String: Any]) {
        var event = values
        viewSequence += 1
        event["protocolVersion"] = 1; event["sessionId"] = sessionId
        event["generation"] = generation; event["seq"] = viewSequence
        onEvent?(event)
    }

    /// A rejected browser submission has already put the renderer into its
    /// submitting state. Restore the native prompt, including the original
    /// readline request, so rejection never strands the user or answers R.
    private func publishCurrentState() {
        var event: [String: Any] = ["type": "state", "state": state, "prompt": prompt]
        if let commandId { event["commandId"] = commandId }
        if interruptRequested { event["interrupting"] = true }
        emit(event)
        if state == "input", !interruptRequested, let inputRequestId {
            var request: [String: Any] = ["type": "inputRequested", "requestId": inputRequestId, "prompt": prompt,
                                          "addToHistory": inputAddToHistory, "maxAnswerBytes": inputMaximumBytes]
            if let commandId { request["commandId"] = commandId }
            emit(request)
        }
    }

    private func posixError(_ text: String) -> NSError {
        NSError(domain: "StatsDirect.RConsole", code: Int(errno), userInfo: [NSLocalizedDescriptionKey: text + ": " + String(cString: strerror(errno))])
    }

    private struct HomeFailure: Error, Sendable { let message: String }
    nonisolated private static func resolveRHome(_ executable: String, probe: RConsoleHomeProbe) -> Result<String, HomeFailure> {
        let task = Process(), pipe = Pipe()
        task.executableURL = URL(fileURLWithPath: executable)
        task.arguments = ["--vanilla", "-e", "cat(R.home(), as.character(getRversion()), sep = '\\n')"]
        task.standardInput = FileHandle.nullDevice; task.standardOutput = pipe; task.standardError = FileHandle.nullDevice
        do {
            guard try probe.start(task) else { return .failure(HomeFailure(message: "R startup was cancelled.")) }
            // R's first start after login or an update can take longer than 8 seconds (8.5 s on an Apple silicon Mac on
            // 19 December 2026), and a probe cut short reads as an R without a usable home. A hung R still ends here.
            let timeout = DispatchWorkItem { probe.cancel() }
            DispatchQueue.global().asyncAfter(deadline: .now() + 30, execute: timeout)
            let bytes = pipe.fileHandleForReading.readDataToEndOfFile()
            task.waitUntilExit(); timeout.cancel()
            let (home, version) = parseHomeProbe(String(decoding: bytes, as: UTF8.self))
            guard task.terminationStatus == 0, !home.isEmpty,
                  FileManager.default.fileExists(atPath: URL(fileURLWithPath: home).appendingPathComponent("lib/libR.dylib").path) else {
                return .failure(HomeFailure(message: "The installed R runtime did not provide a usable R home directory."))
            }
            // The console needs R at its stated minimum; the script pane runs any R, so the message names the version.
            if let problem = RRuntime.consoleVersionProblem(version) { return .failure(HomeFailure(message: problem)) }
            return .success(home)
        } catch { return .failure(HomeFailure(message: "The installed R runtime could not be started: " + error.localizedDescription)) }
    }

    /// The probe prints R's home and then its version, one per line.
    nonisolated static func parseHomeProbe(_ output: String) -> (home: String, version: String) {
        let lines = output.split(separator: "\n", omittingEmptySubsequences: false).map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter { !$0.isEmpty }
        return (lines.first ?? "", lines.count > 1 ? lines[1] : "")
    }

    /// Leave a split final UTF-8 scalar for the next pipe chunk. Invalid bytes
    /// elsewhere are displayed as replacement characters, never parsed as code.
    nonisolated private static func completeUTF8Prefix(_ data: Data) -> Int {
        guard !data.isEmpty else { return 0 }
        let bytes = [UInt8](data.suffix(4))
        var lead = bytes.count - 1
        while lead > 0 && bytes[lead] & 0xC0 == 0x80 { lead -= 1 }
        let first = bytes[lead]
        let expected = first & 0xE0 == 0xC0 ? 2 : first & 0xF0 == 0xE0 ? 3 : first & 0xF8 == 0xF0 ? 4 : 1
        let available = bytes.count - lead
        return expected > available ? data.count - available : data.count
    }
}

extension RConsoleSession {
    nonisolated static let privateFolderPrefix = "StatsDirect-RConsole-"
    /// The private folder's record of the processes that use it (RConsolePrivateFolderRecord).
    nonisolated static let processRecordName = "processes.json"
    /// How old a private folder without a record must be before it can go: far longer than the moment between creating
    /// a folder and recording it, in an older version of StatsDirect that may be running.
    nonisolated static let unrecordedFolderAge: TimeInterval = 600

    /// A session's private folder in the user's temporary folder ($TMPDIR) is removed when its worker ends and when
    /// StatsDirect quits (shutdown and releaseIO), but a crash leaves it, with the event log of every command and its
    /// data. At start and at quit, this removes such folders from earlier runs once nothing uses them: only folders named
    /// StatsDirect-RConsole-<UUID>, owned by this user, and judged by the processes recorded in each. A folder stays
    /// while the StatsDirect that made it runs (this one, or another) or while its worker does. One whose StatsDirect
    /// ended before recording a worker goes once no console worker of this user runs at all, and one without a record
    /// (from an older version) only when it is also ten minutes old. Returns the folders removed.
    @discardableResult nonisolated static func removeLeftoverPrivateFolders(
        in temporary: URL = FileManager.default.temporaryDirectory, owner: uid_t = getuid(), now: Date = Date(),
        isRunning: (RProcessIdentity) -> Bool = { $0.isRunning },
        anyWorkerRunning: () -> Bool = { RProcessIdentity.anyRunning(named: "RConsoleWorker") }) -> [URL] {
        let fm = FileManager.default
        guard let names = try? fm.contentsOfDirectory(atPath: temporary.path) else { return [] }
        var removed: [URL] = [], workerRunning: Bool?
        func noWorkerRunning() -> Bool {
            if workerRunning == nil { workerRunning = anyWorkerRunning() }
            return workerRunning == false
        }
        for name in names.sorted() where name.hasPrefix(privateFolderPrefix) {
            let id = String(name.dropFirst(privateFolderPrefix.count))
            guard UUID(uuidString: id)?.uuidString == id else { continue }
            let folder = temporary.appendingPathComponent(name, isDirectory: true)
            var info = stat()
            guard lstat(folder.path, &info) == 0, info.st_mode & S_IFMT == S_IFDIR, info.st_uid == owner else { continue }
            let record = processRecord(in: folder)
            if let host = record?.host, isRunning(host) { continue }
            if let worker = record?.worker {
                if isRunning(worker) { continue }
            } else if record?.host != nil {
                // Its StatsDirect ended before recording a worker, which may still have started.
                guard noWorkerRunning() else { continue }
            } else {
                let modified = Date(timeIntervalSince1970: TimeInterval(info.st_mtimespec.tv_sec))
                guard now.timeIntervalSince(modified) > unrecordedFolderAge, noWorkerRunning() else { continue }
            }
            if (try? fm.removeItem(at: folder)) != nil { removed.append(folder) }
        }
        return removed
    }

    nonisolated private static func processRecord(in folder: URL) -> RConsolePrivateFolderRecord? {
        let file = folder.appendingPathComponent(processRecordName)
        var info = stat()
        guard lstat(file.path, &info) == 0, info.st_mode & S_IFMT == S_IFREG, info.st_size < 4096,
              let data = FileManager.default.contents(atPath: file.path) else { return nil }
        return try? JSONDecoder().decode(RConsolePrivateFolderRecord.self, from: data)
    }
}

/// The processes that use a console session's private folder: the StatsDirect that made it, and its worker once that
/// has started (rule 6.2 of the worksheet R rules).
struct RConsolePrivateFolderRecord: Codable, Equatable, Sendable {
    var host: RProcessIdentity?
    var worker: RProcessIdentity?
}

/// A process as the system knows it: its id and the moment it started, so that a reused process id is never taken for
/// it. Files a process used are removed only once that process has gone (rule 6.2 of the worksheet R rules).
struct RProcessIdentity: Codable, Equatable, Sendable {
    let pid: Int32
    /// Microseconds since 1970, as the kernel records the start.
    let started: UInt64

    /// nil when there is no such process of this user (it has exited, or the id now belongs to another user).
    static func of(_ pid: pid_t) -> RProcessIdentity? {
        guard pid > 0 else { return nil }
        var info = proc_bsdinfo()
        let size = Int32(MemoryLayout<proc_bsdinfo>.stride)
        guard proc_pidinfo(pid, PROC_PIDTBSDINFO, 0, &info, size) == size else { return nil }
        return RProcessIdentity(pid: pid, started: UInt64(info.pbi_start_tvsec) * 1_000_000 + UInt64(info.pbi_start_tvusec))
    }
    static var current: RProcessIdentity? { of(getpid()) }
    var isRunning: Bool { Self.of(pid) == self }

    /// Whether a process of this user runs an executable with this file name; true when that cannot be told.
    static func anyRunning(named name: String, except: pid_t? = nil) -> Bool {
        let uid = UInt32(getuid()), stride = MemoryLayout<pid_t>.stride
        let needed = proc_listpids(UInt32(PROC_UID_ONLY), uid, nil, 0)
        guard needed > 0 else { return true }
        var pids = [pid_t](repeating: 0, count: Int(needed) / stride + 64)
        let listed = proc_listpids(UInt32(PROC_UID_ONLY), uid, &pids, Int32(pids.count * stride))
        guard listed > 0 else { return true }
        var path = [UInt8](repeating: 0, count: 4 * Int(MAXPATHLEN))
        for pid in pids.prefix(Int(listed) / stride) where pid > 0 && pid != except {
            let length = proc_pidpath(pid, &path, UInt32(path.count))
            guard length > 0 else { continue }
            if (String(decoding: path.prefix(Int(length)), as: UTF8.self) as NSString).lastPathComponent == name { return true }
        }
        return false
    }
}

/// The FIFO descriptor is nonblocking: an unresponsive R worker cannot block
/// the app's main thread or prevent shutdown. Writes remain frame-atomic in order.
private final class RConsoleHomeProbe: @unchecked Sendable {
    private let lock = NSLock()
    private var cancelled = false
    private var child: Process?
    private var cancellationFinished = false
    private var cancellationCompletions: [@Sendable () -> Void] = []
    func start(_ process: Process) throws -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard !cancelled else { return false }
        try process.run()
        child = process
        return true
    }
    func cancel(completion: (@Sendable () -> Void)? = nil) {
        lock.lock()
        if cancellationFinished { lock.unlock(); completion?(); return }
        if let completion { cancellationCompletions.append(completion) }
        if cancelled { lock.unlock(); return }
        cancelled = true; let process = child; lock.unlock()
        guard let process else { finishCancellation(); return }
        DispatchQueue.global(qos: .utility).async { [self] in
            if process.isRunning {
                process.terminate()
                let deadline = DispatchTime.now().uptimeNanoseconds + 700_000_000
                while process.isRunning && DispatchTime.now().uptimeNanoseconds < deadline { usleep(10_000) }
                let pid = process.processIdentifier
                if process.isRunning, pid > 0 { _ = Darwin.kill(pid, SIGKILL) }
            }
            process.waitUntilExit()
            finishCancellation()
        }
    }
    private func finishCancellation() {
        lock.lock(); cancellationFinished = true
        let completions = cancellationCompletions; cancellationCompletions = []; lock.unlock()
        completions.forEach { $0() }
    }
}

private final class RConsoleFIFOChannel: @unchecked Sendable {
    static let maximumPayload = 8 * 1024 * 1024
    private let queue = DispatchQueue(label: "com.statsdirect.r-console-input")
    private let lock = NSLock()
    private var descriptor: Int32

    init(_ url: URL) throws {
        descriptor = Darwin.open(url.path, O_RDWR | O_NONBLOCK | O_CLOEXEC)
        if descriptor < 0 { throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO) }
    }
    func send(operation: UInt8, payload: String, completion: @escaping @MainActor @Sendable (String?) -> Void) {
        let bytes = Data(payload.utf8)
        guard bytes.count <= Self.maximumPayload else {
            DispatchQueue.main.async { completion("Input frame exceeds 8 MiB.") }; return
        }
        var size = UInt32(bytes.count).bigEndian
        var frame = Data([operation]); withUnsafeBytes(of: &size) { frame.append(contentsOf: $0) }; frame.append(bytes)
        let packet = frame
        queue.async { [self] in
            var offset = 0; var failure: String?
            while offset < packet.count {
                lock.lock(); let fd = descriptor
                if fd < 0 { lock.unlock(); failure = "The input channel closed."; break }
                let sent = packet.withUnsafeBytes { buffer in Darwin.write(fd, buffer.baseAddress!.advanced(by: offset), packet.count - offset) }
                let error = errno; lock.unlock()
                if sent > 0 { offset += sent; continue }
                if sent < 0 && (error == EAGAIN || error == EWOULDBLOCK || error == EINTR) {
                    var item = pollfd(fd: fd, events: Int16(POLLOUT), revents: 0)
                    _ = Darwin.poll(&item, 1, 50); continue
                }
                failure = String(cString: strerror(error)); break
            }
            DispatchQueue.main.async { completion(failure) }
        }
    }
    func close() {
        lock.lock(); let fd = descriptor; descriptor = -1; lock.unlock()
        if fd >= 0 { _ = Darwin.close(fd) }
    }
    deinit { close() }
}

private final class RConsolePipeReader: @unchecked Sendable {
    private let queue = DispatchQueue(label: "com.statsdirect.r-console-output")
    private let handle: FileHandle
    private let source: DispatchSourceRead
    private let receive: @Sendable (Data) -> Void
    private var finished = false
    init(_ handle: FileHandle, receive: @escaping @Sendable (Data) -> Void) {
        self.handle = handle; self.receive = receive
        let fd = handle.fileDescriptor
        _ = fcntl(fd, F_SETFL, fcntl(fd, F_GETFL) | O_NONBLOCK)
        source = DispatchSource.makeReadSource(fileDescriptor: fd, queue: queue)
        source.setEventHandler { [weak self] in self?.drain() }
        source.setCancelHandler { try? handle.close() }
        source.resume()
    }
    private func drain() {
        guard !finished else { return }
        var bytes = [UInt8](repeating: 0, count: 16 * 1024)
        while true {
            let length = Darwin.read(handle.fileDescriptor, &bytes, bytes.count)
            if length > 0 { receive(Data(bytes.prefix(length))); continue }
            if length == 0 { finished = true; source.cancel(); return }
            if errno == EINTR { continue }
            if errno != EAGAIN && errno != EWOULDBLOCK { finished = true; source.cancel() }
            return
        }
    }
    func finish() {
        queue.async { [self] in
            guard !finished else { return }
            drain(); finished = true; source.cancel()
        }
    }
}
