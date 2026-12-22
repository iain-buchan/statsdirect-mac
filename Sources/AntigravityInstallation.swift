import Cocoa
import CryptoKit

/// What the set-up of Google's Antigravity CLI says: Windows' sentences (5.4.13, AntigravityInstallation.cs and frmInstallTutor.cs),
/// with "Mac" where Windows names Windows, the Mac's size of download, and two sentences for steps that only the Mac has.
enum AntigravitySetupText {
    static let unreachable = "Google's release list for the Antigravity CLI could not be read. Check your internet connection or your organisation's download policy, then retry."
    static let unexpected = "Google's release list for the Antigravity CLI is not as StatsDirect expects. Install the Antigravity CLI from Google's Get started page instead (see Help)."
    static let notDownloaded = "The Antigravity CLI could not be downloaded. Check your internet connection or your organisation's download policy, then retry."
    static let stalled = "The download stopped. Check your internet connection, then retry."
    static let wrongChecksum = "The download does not match Google's checksum, so StatsDirect has not installed it. Please retry."
    static let notSigned = "The downloaded program is not signed by Google, so StatsDirect has not installed it."
    static let tooLong = "The download took too long. Check your connection and retry."
    /// The Mac's own: Google's program for the Mac comes packed.
    static let notUnpacked = "The download could not be unpacked, so StatsDirect has not installed it. Please retry."
    /// The Mac's own: the program goes into a folder of the user's home folder.
    static let notPlaced = "The Antigravity CLI could not be put in its place in your home folder. Check the available disk space and the folder's permissions, then retry."
    static let reading = "Reading Google's release list…"
    static let downloading = "Downloading the Antigravity CLI from Google"
    static let verifying = "Verifying download…"
    static let checkingSignature = "Checking Google's signature…"
    static let installing = "Installing the Antigravity CLI…"
    static let ready = "Antigravity CLI ready"
    static let title = "Set up Google Gemini"
    static let heading = "Preparing Google Gemini"
    static let intro = "Setting up Google Gemini for first use. This downloads Google's Antigravity CLI, about 110 MB, from Google and installs it for your Mac account. Your work stays open. Sign-in follows setup."
    static let preparing = "Preparing the Antigravity CLI…"
    static let failed = "Google Gemini setup could not finish: "
    static let cancelling = "Cancelling setup…"
    /// StatsDirect's own folder for the set-up, beside the ChatGPT component's.
    static var folder: URL {
        FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent(Bundle.main.bundleIdentifier ?? "com.statsdirect.viewer.prototype").appendingPathComponent("AntigravitySetup")
    }
}

struct AntigravitySetupFailure: LocalizedError, Equatable {
    let message: String
    init(_ message: String) { self.message = message }
    var errorDescription: String? { message }
}

/// A step of the set-up and, while the program comes, how far the download is.
struct AntigravitySetupProgress: Sendable, Equatable {
    let step: String
    var received: Int64? = nil
    var total: Int64? = nil
}

/// Gets Google's Antigravity CLI for this Mac user account when Continue with Google finds none, as the ChatGPT component is got at
/// its first sign-in, and as Windows does from 5.4.13 (Iain, 22 December 2026: "The automatic install is essential in the next
/// release"). It does what Google's own installer for the Mac does (https://antigravity.google/cli/install.sh, as read on that day):
/// it reads Google's release list for this kind of processor, downloads the one file that the list names, compares its SHA-512 with
/// the list's, takes the program `antigravity` out of it and puts it where Google's installer puts it, as `agy`. Beyond Google's
/// installer, the program is put there only if Google signed it, by the rule that the connection applies before it starts the
/// program (Google's program for the Mac of 22 December 2026 is signed "Developer ID Application: Google LLC" and passes). Unlike Google's installer it does not then run the program's own
/// "install" step, which prepares the user's terminal: StatsDirect starts the program itself, in a private folder, and changes
/// nothing else on the computer. A program that is already there is never replaced: Google's CLI updates itself.
final class AntigravityInstallation: @unchecked Sendable {
    /// Where Google's installer reads the release list.
    static let releaseHost = "antigravity-cli-auto-updater-974169037036.us-central1.run.app"
    /// The most that the release list and the download may hold. The Mac download of version 1.6.2 has about 113 MB.
    static let largestList = 64 * 1024
    static let largestProgram: Int64 = 1 << 30

    /// StatsDirect's own folder for the download while it is checked. Nothing of the download remains there.
    let root: URL
    /// Where the program belongs: the place that Google's installer uses, where StatsDirect looks for it.
    let program: URL
    /// Google's name for this kind of Mac. StatsDirect itself runs only on Apple silicon.
    let platform: String
    /// How long a download may bring nothing before it counts as stopped, and how long the whole set-up may take.
    let idle: TimeInterval
    let limit: TimeInterval
    private let signer: @Sendable (URL) -> Bool
    /// The checks answer in Google's place. StatsDirect itself asks Google, and follows a new address only by its own rule.
    private let configuration: @Sendable () -> URLSessionConfiguration

    init(root: URL, program: URL, platform: String = "darwin_arm64", idle: TimeInterval = 60, limit: TimeInterval = 3600,
         signer: @escaping @Sendable (URL) -> Bool = { GeminiConfiguration.signedByGoogle($0) },
         configuration: @escaping @Sendable () -> URLSessionConfiguration = { AntigravityInstallation.plain() }) {
        self.root = root
        self.program = program
        self.platform = platform
        self.idle = idle
        self.limit = limit
        self.signer = signer
        self.configuration = configuration
    }

    /// No cookie, saved password or cache goes with a request, and none is kept.
    static func plain() -> URLSessionConfiguration {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.httpCookieStorage = nil
        configuration.urlCredentialStorage = nil
        configuration.urlCache = nil
        configuration.httpShouldSetCookies = false
        return configuration
    }

    /// What the connection itself looks for before it starts the program.
    var isInstalled: Bool { FileManager.default.isExecutableFile(atPath: program.path) }

    var releaseList: URL? {
        guard ["darwin_arm64", "darwin_amd64"].contains(platform) else { return nil }
        return URL(string: "https://" + Self.releaseHost + "/manifests/" + platform + ".json")
    }

    /// Google's own places, over HTTPS. The release list of 22 December 2026 names storage.googleapis.com. The others are that
    /// storage by its other address, Google's download servers and those that they pass a download on to. The place is a first
    /// check only, since anyone can keep files in Google's storage: the checksum and Google's signature decide.
    static func googlesAddress(_ url: URL?) -> Bool {
        guard let url, url.scheme?.lowercased() == "https", url.user == nil, url.password == nil,
              let host = url.host?.lowercased(), !host.isEmpty else { return false }
        guard url.port == nil || url.port == 443 else { return false }
        if [releaseHost, "storage.googleapis.com", "dl.google.com", "antigravity.google"].contains(host) { return true }
        return [".storage.googleapis.com", ".antigravity.google", ".gvt1.com"].contains { host.hasSuffix($0) }
    }

    /// Installs the program unless it is there. Throws AntigravitySetupFailure with a sentence for the user, or CancellationError.
    func install(progress: @escaping @Sendable (AntigravitySetupProgress) -> Void) async throws {
        if isInstalled { return }
        let limit = limit
        try await withThrowingTaskGroup(of: Void.self) { group in
            group.addTask { try await self.run(progress) }
            group.addTask {
                try await Task.sleep(nanoseconds: UInt64(limit * 1_000_000_000))
                throw AntigravitySetupFailure(AntigravitySetupText.tooLong)
            }
            defer { group.cancelAll() }
            try await group.next()
        }
    }

    private func run(_ progress: @escaping @Sendable (AntigravitySetupProgress) -> Void) async throws {
        guard let list = releaseList else { throw AntigravitySetupFailure(AntigravitySetupText.unexpected) }
        let manager = FileManager.default
        do { try manager.createDirectory(at: root, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700]) }
        catch { throw AntigravitySetupFailure(AntigravitySetupText.notPlaced) }
        progress(.init(step: AntigravitySetupText.reading))
        // A file lock also keeps two StatsDirect windows or processes from installing at once.
        let lock = try await acquireLock()
        defer { flock(lock, LOCK_UN); close(lock) }
        if isInstalled { return }
        // Under the lock nothing else is installing here: what an interrupted installation left behind goes.
        let left = (try? manager.contentsOfDirectory(at: root, includingPropertiesForKeys: nil)) ?? []
        for item in left where item.lastPathComponent.hasPrefix(".install-") { try? manager.removeItem(at: item) }
        let stage = root.appendingPathComponent(".install-" + UUID().uuidString)
        do { try manager.createDirectory(at: stage, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700]) }
        catch { throw AntigravitySetupFailure(AntigravitySetupText.notPlaced) }
        defer { try? manager.removeItem(at: stage) }

        let settings = configuration()
        settings.timeoutIntervalForRequest = idle
        settings.timeoutIntervalForResource = limit + 120
        let release = try await readRelease(settings, list)
        let payload = stage.appendingPathComponent("payload")
        try await download(settings, release.address, to: payload, progress: progress)
        try Task.checkCancellation()
        progress(.init(step: AntigravitySetupText.verifying))
        guard try Self.sha512(payload).caseInsensitiveCompare(release.sha512) == .orderedSame else {
            throw AntigravitySetupFailure(AntigravitySetupText.wrongChecksum)
        }
        // Google's installer decides by the name in the list: a packed program for the Mac, with the one member "antigravity".
        var staged = payload
        if release.address.path.contains(".tar.gz") {
            let unpacked = stage.appendingPathComponent("unpacked")
            try manager.createDirectory(at: unpacked, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
            let arguments = ["-xzf", payload.path, "--no-same-owner", "--no-same-permissions", "-C", unpacked.path, "antigravity"]
            guard try await Self.run("/usr/bin/tar", arguments) == 0 else { throw AntigravitySetupFailure(AntigravitySetupText.notUnpacked) }
            staged = unpacked.appendingPathComponent("antigravity")
        }
        // Only an ordinary file is a program: never a link to something else.
        let kind = try? manager.attributesOfItem(atPath: staged.path)[.type] as? FileAttributeType
        guard kind == .typeRegular else { throw AntigravitySetupFailure(AntigravitySetupText.notUnpacked) }
        try Task.checkCancellation()
        progress(.init(step: AntigravitySetupText.checkingSignature))
        // The signature covers some hundreds of megabytes.
        let signer = signer, candidate = staged
        let signed = await Task.detached { signer(candidate) }.value
        guard signed else { throw AntigravitySetupFailure(AntigravitySetupText.notSigned) }
        try Task.checkCancellation()
        progress(.init(step: AntigravitySetupText.installing))
        try place(staged)
        progress(.init(step: AntigravitySetupText.ready))
    }

    /// Never over a program that came meanwhile: Google's installer leaves an existing one alone too.
    private func place(_ staged: URL) throws {
        let manager = FileManager.default, folder = program.deletingLastPathComponent()
        let failure = AntigravitySetupFailure(AntigravitySetupText.notPlaced)
        do { try manager.createDirectory(at: folder, withIntermediateDirectories: true) } catch { throw failure }
        guard chmod(staged.path, 0o755) == 0 else { throw failure }
        if renamex_np(staged.path, program.path, UInt32(RENAME_EXCL)) != 0 {
            let reason = errno
            // A home folder on another volume, or on one that cannot rename without replacing (FAT, exFAT, some network disks):
            // there the program's file is made only if its name is free, and filled. Any other reason leaves what is there.
            guard reason == EXDEV || reason == ENOTSUP || reason == EINVAL else {
                if reason == EEXIST, isInstalled { return }
                throw failure
            }
            try copyExclusively(staged, failure)
        }
        guard isInstalled else { throw failure }
    }

    /// The program's file is made only if its name is free, filled, and only then may be run. A file that could not be finished
    /// is StatsDirect's own, just made, and is removed.
    private func copyExclusively(_ staged: URL, _ failure: AntigravitySetupFailure) throws {
        let made = open(program.path, O_WRONLY | O_CREAT | O_EXCL | O_NOFOLLOW, 0o600)
        guard made >= 0 else {
            if errno == EEXIST, isInstalled { return }
            throw failure
        }
        let output = FileHandle(fileDescriptor: made, closeOnDealloc: false)
        var held = true
        do {
            let input = try FileHandle(forReadingFrom: staged)
            defer { try? input.close() }
            while let block = try input.read(upToCount: 4 * 1024 * 1024), !block.isEmpty {
                try Task.checkCancellation()
                try output.write(contentsOf: block)
            }
            // A volume without permissions takes no mode, and every file on it can be run.
            let runnable = fchmod(made, 0o755) == 0
            held = false
            try output.close()
            guard runnable || isInstalled else { throw failure }
        } catch {
            if held { close(made) }
            unlink(program.path)
            throw error is CancellationError ? error : failure
        }
    }

    private struct Release { let address: URL; let sha512: String }

    private func readRelease(_ settings: URLSessionConfiguration, _ list: URL) async throws -> Release {
        let unreachable = AntigravitySetupFailure(AntigravitySetupText.unreachable)
        let unexpected = AntigravitySetupFailure(AntigravitySetupText.unexpected)
        // The list itself is never followed to another address.
        let fetch = AntigravityFetch(follow: false, largest: Int64(Self.largestList), file: nil, progress: nil)
        do { try await fetch.run(list, settings) } catch {
            if Task.isCancelled { throw CancellationError() }
            throw fetch.beyond ? unexpected : unreachable
        }
        guard fetch.status == 200 else { throw unreachable }
        guard let release = try? JSONSerialization.jsonObject(with: fetch.data) as? [String: Any],
              let text = release["url"] as? String, let address = URL(string: text), Self.googlesAddress(address),
              let sha512 = release["sha512"] as? String, sha512.count == 128, sha512.allSatisfy(\.isHexDigit) else { throw unexpected }
        return Release(address: address, sha512: sha512)
    }

    private func download(_ settings: URLSessionConfiguration, _ address: URL, to file: URL,
                          progress: @escaping @Sendable (AntigravitySetupProgress) -> Void) async throws {
        let step = AntigravitySetupText.downloading
        let unexpected = AntigravitySetupFailure(AntigravitySetupText.unexpected)
        let notDownloaded = AntigravitySetupFailure(AntigravitySetupText.notDownloaded)
        guard FileManager.default.createFile(atPath: file.path, contents: nil, attributes: [.posixPermissions: 0o600]),
              let handle = FileHandle(forWritingAtPath: file.path) else { throw AntigravitySetupFailure(AntigravitySetupText.notPlaced) }
        defer { try? handle.close() }
        let fetch = AntigravityFetch(follow: true, largest: Self.largestProgram, file: handle) { received, total in
            progress(.init(step: step, received: received, total: total))
        }
        progress(.init(step: step))
        do { try await fetch.run(address, settings) } catch {
            if Task.isCancelled { throw CancellationError() }
            if fetch.beyond || fetch.notGoogles { throw unexpected }
            if fetch.unwritten { throw AntigravitySetupFailure(AntigravitySetupText.notPlaced) }
            throw (error as? URLError)?.code == .timedOut ? AntigravitySetupFailure(AntigravitySetupText.stalled) : notDownloaded
        }
        // A download that was sent on to an address that is not Google's ends with the answer that sent it on.
        if fetch.notGoogles { throw unexpected }
        guard fetch.status == 200 else { throw notDownloaded }
        guard fetch.expected != 0, fetch.received > 0 else { throw unexpected }
        guard fetch.expected < 0 || fetch.expected == fetch.received else { throw notDownloaded }
        progress(.init(step: step, received: fetch.received, total: fetch.received))
    }

    static func sha512(_ file: URL) throws -> String {
        let handle = try FileHandle(forReadingFrom: file)
        defer { try? handle.close() }
        var hash = SHA512()
        while let block = try handle.read(upToCount: 1024 * 1024), !block.isEmpty {
            try Task.checkCancellation()
            hash.update(data: block)
        }
        return hash.finalize().map { String(format: "%02x", $0) }.joined()
    }

    /// Waits its turn: another window or copy of StatsDirect may be installing. Cancel ends the wait.
    private func acquireLock() async throws -> Int32 {
        let lock = open(root.appendingPathComponent("install.lock").path, O_CREAT | O_RDWR | O_NOFOLLOW, 0o600)
        guard lock >= 0 else { throw AntigravitySetupFailure(AntigravitySetupText.notPlaced) }
        while flock(lock, LOCK_EX | LOCK_NB) != 0 {
            do { try await Task.sleep(nanoseconds: 200_000_000) } catch { close(lock); throw error }
        }
        return lock
    }

    /// Apple's own unpacker, with nothing of StatsDirect's environment. Two minutes at most; Cancel ends it.
    private static func run(_ executable: String, _ arguments: [String]) async throws -> Int32 {
        try Task.checkCancellation()
        let process = Process()
        process.executableURL = URL(fileURLWithPath: executable)
        process.arguments = arguments
        process.environment = ["PATH": "/usr/bin:/bin:/usr/sbin:/sbin", "LANG": "C", "LC_ALL": "C"]
        process.standardInput = FileHandle.nullDevice
        process.standardOutput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { (done: CheckedContinuation<Int32, Error>) in
                process.terminationHandler = { ended in done.resume(returning: ended.terminationStatus) }
                do { try process.run() } catch { process.terminationHandler = nil; done.resume(throwing: error); return }
                DispatchQueue.global().asyncAfter(deadline: .now() + 120) { if process.isRunning { process.terminate() } }
            }
        } onCancel: { if process.isRunning { process.terminate() } }
    }
}

/// One request to Google, and what comes of it: the release list in memory, the download in a file. Never more is kept than
/// `largest`, a request is sent on only to another of Google's own addresses and five times at most (the list never), and each
/// piece of a download is reported as it comes.
final class AntigravityFetch: NSObject, URLSessionDataDelegate, @unchecked Sendable {
    private let follow: Bool
    private let largest: Int64
    private let file: FileHandle?
    private let progress: (@Sendable (Int64, Int64?) -> Void)?
    private var hops = 0
    private var told = Date.distantPast
    private var ended: CheckedContinuation<Void, Error>?
    /// The answer's status, its stated length (below zero when it states none) and how much of it has come.
    private(set) var status = 0
    private(set) var expected: Int64 = -1
    private(set) var received: Int64 = 0
    private(set) var data = Data()
    /// The request was sent on to an address that is not Google's; more came, or was to come, than `largest`; the file could not be written.
    private(set) var notGoogles = false
    private(set) var beyond = false
    private(set) var unwritten = false

    init(follow: Bool, largest: Int64, file: FileHandle?, progress: (@Sendable (Int64, Int64?) -> Void)?) {
        self.follow = follow
        self.largest = largest
        self.file = file
        self.progress = progress
    }

    /// Returns when the answer has ended, and throws what ended it early. The caller reads the outcome from the properties.
    func run(_ address: URL, _ settings: URLSessionConfiguration) async throws {
        let session = URLSession(configuration: settings, delegate: self, delegateQueue: nil)
        defer { session.invalidateAndCancel() }
        let task = session.dataTask(with: URLRequest(url: address))
        try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Error>) in
                ended = continuation
                task.resume()
            }
        } onCancel: { task.cancel() }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        hops += 1
        let allowed = follow && hops <= 5 && AntigravityInstallation.googlesAddress(request.url)
        if follow, hops <= 5, !allowed { notGoogles = true }
        completionHandler(allowed ? request : nil)
    }
    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive response: URLResponse,
                    completionHandler: @escaping (URLSession.ResponseDisposition) -> Void) {
        status = (response as? HTTPURLResponse)?.statusCode ?? 0
        expected = response.expectedContentLength
        if status == 200, expected > largest { beyond = true; completionHandler(.cancel); return }
        completionHandler(.allow)
    }
    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive piece: Data) {
        // Only what Google hands over is kept: the text of any other answer is not.
        guard status == 200, !beyond, !unwritten else { return }
        received += Int64(piece.count)
        if received > largest || (expected >= 0 && received > expected) { beyond = true; dataTask.cancel(); return }
        if let file {
            do { try file.write(contentsOf: piece) } catch { unwritten = true; dataTask.cancel(); return }
        } else { data.append(piece) }
        guard let progress, Date().timeIntervalSince(told) >= 0.1 else { return }
        told = Date()
        progress(received, expected > 0 ? expected : nil)
    }
    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        let continuation = ended
        ended = nil
        if let error { continuation?.resume(throwing: error) } else { continuation?.resume() }
    }
}

/// Keeps what the set-up reports in its order, whichever thread reports it.
private final class AntigravityOrder: @unchecked Sendable {
    private let lock = NSLock()
    private var last = 0
    func next() -> Int { lock.lock(); defer { lock.unlock() }; last += 1; return last }
}

/// The set-up window of Google's Antigravity CLI: the window of the ChatGPT component, with Windows' words (frmInstallTutor.ForGemini).
/// It opens at the user's Continue with Google, only when the program has to be got. Whoever asks meanwhile shares the one window.
@MainActor final class AntigravitySetupWindow: NSObject, NSWindowDelegate {
    private var installation: AntigravityInstallation?
    private var permitted: () -> Bool = { true }
    private(set) var panel: NSPanel?
    private var task: Task<Void, Never>?
    private var callbacks: [CheckedContinuation<Bool, Never>] = []
    private var generation = UUID()
    private var shown = 0
    let intro = NSTextField(wrappingLabelWithString: AntigravitySetupText.intro)
    let status = NSTextField(wrappingLabelWithString: "")
    let progress = NSProgressIndicator()
    let retry = NSButton(title: "Retry", target: nil, action: nil)
    let cancel = NSButton(title: "Cancel", target: nil, action: nil)

    /// True once the program is there. `permitted` is false when Google Gemini may no longer be used: the set-up then stops.
    func ensure(_ installation: AntigravityInstallation, permitted: @escaping () -> Bool) async -> Bool {
        if installation.isInstalled { return true }
        guard permitted() else { return false }
        return await withCheckedContinuation { continuation in
            callbacks.append(continuation)
            if let panel { panel.makeKeyAndOrderFront(nil); return }
            self.installation = installation
            self.permitted = permitted
            let size = NSRect(x: 0, y: 0, width: 470, height: 250)
            let window = NSPanel(contentRect: size, styleMask: [.titled, .closable], backing: .buffered, defer: false)
            window.title = AntigravitySetupText.title
            window.delegate = self
            window.isReleasedWhenClosed = false
            let stack = NSStackView()
            stack.orientation = .vertical
            stack.alignment = .leading
            stack.spacing = 14
            stack.translatesAutoresizingMaskIntoConstraints = false
            let content = window.contentView!
            content.addSubview(stack)
            let title = NSTextField(labelWithString: AntigravitySetupText.heading)
            title.font = .boldSystemFont(ofSize: 16)
            progress.style = .bar
            progress.minValue = 0
            progress.maxValue = 1
            progress.widthAnchor.constraint(equalToConstant: 430).isActive = true
            intro.preferredMaxLayoutWidth = 430
            status.preferredMaxLayoutWidth = 430
            retry.target = self
            retry.action = #selector(attempt)
            cancel.target = self
            cancel.action = #selector(cancelSetup)
            cancel.keyEquivalent = "\u{1b}"
            for (view, name) in [(status, "gemini-setup-status"), (retry, "gemini-setup-retry"), (cancel, "gemini-setup-cancel")] {
                view.setAccessibilityIdentifier(name)
            }
            let buttons = NSStackView(views: [retry, cancel])
            buttons.spacing = 8
            for view in [title, intro, progress, status, buttons] { stack.addArrangedSubview(view) }
            NSLayoutConstraint.activate([
                stack.leadingAnchor.constraint(equalTo: content.leadingAnchor, constant: 20),
                stack.trailingAnchor.constraint(equalTo: content.trailingAnchor, constant: -20),
                stack.topAnchor.constraint(equalTo: content.topAnchor, constant: 20),
                stack.bottomAnchor.constraint(lessThanOrEqualTo: content.bottomAnchor, constant: -20),
            ])
            panel = window
            window.center()
            window.makeKeyAndOrderFront(nil)
            attempt()
        }
    }

    @objc private func attempt() {
        guard task == nil, let installation else { return }
        guard permitted() else { finish(false); return }
        let token = generation, order = AntigravityOrder()
        shown = 0
        retry.isHidden = true
        cancel.title = "Cancel"
        progress.isHidden = false
        progress.isIndeterminate = true
        progress.startAnimation(nil)
        status.stringValue = AntigravitySetupText.preparing
        task = Task { [weak self] in
            do {
                try await installation.install { update in
                    let number = order.next()
                    Task { @MainActor in
                        guard let self, self.generation == token, self.task != nil, number > self.shown else { return }
                        self.shown = number
                        self.show(update)
                    }
                }
                guard let self, self.generation == token else { return }
                guard !Task.isCancelled, self.permitted() else { self.finish(false); return }
                self.task = nil
                self.finish(true)
            } catch {
                guard let self, self.generation == token else { return }
                guard !Task.isCancelled, !(error is CancellationError) else { self.finish(false); return }
                self.task = nil
                self.progress.stopAnimation(nil)
                self.progress.isHidden = true
                self.retry.isHidden = false
                self.cancel.title = "Not Now"
                self.status.stringValue = AntigravitySetupText.failed + error.localizedDescription
            }
        }
    }

    /// Windows' line: the step, and while the program comes how much of it has come.
    private func show(_ update: AntigravitySetupProgress) {
        if let total = update.total, total > 0, let received = update.received {
            progress.isIndeterminate = false
            progress.doubleValue = min(1, Double(received) / Double(total))
            let come = String(format: "%.1f of %.1f MB", Double(received) / 1_000_000, Double(total) / 1_000_000)
            status.stringValue = update.step + ": " + come
        } else {
            progress.isIndeterminate = true
            progress.startAnimation(nil)
            status.stringValue = update.step
        }
    }

    @objc private func cancelSetup() {
        guard let task else { finish(false); return }
        cancel.isEnabled = false
        retry.isEnabled = false
        status.stringValue = AntigravitySetupText.cancelling
        task.cancel() // The window stays until the download has stopped and nothing of it is left.
    }
    func windowShouldClose(_ sender: NSWindow) -> Bool { cancelSetup(); return false }
    /// Google Gemini is no longer the provider, or StatsDirect is closing.
    func shutdown() { if panel != nil || !callbacks.isEmpty { finish(false) } }
    private func finish(_ success: Bool) {
        generation = UUID()
        task?.cancel()
        task = nil
        panel?.orderOut(nil)
        panel = nil
        installation = nil
        progress.stopAnimation(nil)
        cancel.title = "Cancel"
        cancel.isEnabled = true
        retry.isEnabled = true
        let pending = callbacks
        callbacks.removeAll()
        pending.forEach { $0.resume(returning: success) }
    }
}
