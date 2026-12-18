import Foundation
import Security

/// Dispatch one request to a fixed endpoint. Validate the response without surfacing tokens,
/// prompts, tenant details, service error bodies or browser query strings.
@MainActor protocol AIProviderHTTP {
    func send(_ request: URLRequest, dispatched: () -> Void) async throws -> (Int, Data)
    /// Dispatch one request whose answer comes as server-sent events. Each part of a 200 event stream goes to `piece`, in
    /// order and as it arrives; `piece` answers true when it needs no more. Nil comes back when the stream ended, or was
    /// ended that way. Any other reply comes back whole with its status, as `send` gives it.
    func stream(_ request: URLRequest, dispatched: () -> Void, piece: @MainActor (Data) throws -> Bool) async throws -> (Int, Data)?
}

/// One streamed reply on its way from URLSession's queue to the main actor. What arrives while the reader is busy is
/// joined, so each read takes everything that has come: one update for each read of the network, as on Windows.
private final class StreamedReply: @unchecked Sendable {
    struct News { var status: Int?; var events = false; var bytes = Data(); var end: Result<Void,Error>? }
    /// The most that any reader of a stream allows (CopilotReplyStream). Each reader counts its own stream against its own
    /// limit; this only bounds what waits here for a reader. The time allowed ends a reply sooner.
    static let most = 1_073_741_824
    private let lock = NSLock()
    private let url: URL
    private var news = News()
    private var total = 0
    private var reader: CheckedContinuation<Void,Never>?
    init(_ url: URL) { self.url = url }
    private func change(_ body: (inout News) -> Void) {
        lock.lock()
        if news.end == nil { body(&news) }
        let waiting = reader
        reader = nil
        lock.unlock()
        waiting?.resume()
    }
    func begin(_ response: URLResponse) {
        change { news in
            guard let http = response as? HTTPURLResponse, http.url == self.url else { news.end = .failure(CopilotFailure.connection); return }
            news.status = http.statusCode
            // The media type itself, whatever parameters follow it.
            let type = (http.value(forHTTPHeaderField:"Content-Type") ?? "").split(separator:";",omittingEmptySubsequences:false).first ?? ""
            news.events = http.statusCode == 200 && type.trimmingCharacters(in:.whitespaces).lowercased() == "text/event-stream"
        }
    }
    func add(_ data: Data) {
        change { news in
            self.total += data.count
            if self.total > Self.most { news.end = .failure(CopilotFailure.invalidReply) } else { news.bytes.append(data) }
        }
    }
    func end(_ error: Error?) {
        change { news in
            switch (error as? URLError)?.code {
            case .cancelled?: news.end = .failure(CancellationError())
            case .timedOut?: news.end = .failure(CopilotFailure.timeout)
            case nil where error == nil && news.status != nil: news.end = .success(())
            // A connection lost after the reply began is not one that could not be made.
            default: news.end = .failure(error != nil && news.status != nil ? CopilotFailure.interrupted : CopilotFailure.connection)
            }
        }
    }
    /// Waits for something new, then hands over all of it.
    func next() async -> News {
        await withCheckedContinuation { (continuation: CheckedContinuation<Void,Never>) in
            let ready = lock.withLock {
                let ready = !news.bytes.isEmpty || news.end != nil
                if !ready { reader = continuation }
                return ready
            }
            if ready { continuation.resume() }
        }
        return lock.withLock {
            let taken = news
            news.bytes = Data()
            return taken
        }
    }
}

private final class ProviderSessionDelegate: NSObject, URLSessionDataDelegate {
    private let lock = NSLock()
    private var streams = [Int: StreamedReply]()
    func add(_ stream: StreamedReply, for task: URLSessionTask) {
        lock.lock(); streams[task.taskIdentifier] = stream; lock.unlock()
    }
    private func stream(_ task: URLSessionTask, ended: Bool = false) -> StreamedReply? {
        lock.lock()
        defer { lock.unlock() }
        return ended ? streams.removeValue(forKey:task.taskIdentifier) : streams[task.taskIdentifier]
    }
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }
    // The three below are called only for a request made by `stream`: one made with a completion handler never reaches them.
    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive response: URLResponse,
                    completionHandler: @escaping (URLSession.ResponseDisposition) -> Void) {
        stream(dataTask)?.begin(response)
        completionHandler(.allow)
    }
    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive data: Data) {
        stream(dataTask)?.add(data)
    }
    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        stream(task, ended:true)?.end(error)
    }
}

@MainActor final class AIProviderNetwork: AIProviderHTTP {
    private let session: URLSession
    private let delegate = ProviderSessionDelegate()
    private let permittedHosts: Set<String>
    /// The longest one request may take in all, in seconds.
    static func longestWait(_ provider: AIProvider) -> TimeInterval { provider == .claude ? ClaudeClient.answerWait : 180 }
    /// `local`: for the app's own checks, URL protocols that answer inside the process in place of the network.
    init(provider: AIProvider, local: [AnyClass] = []) {
        switch provider {
        case .copilot: permittedHosts = ["login.microsoftonline.com", "workiq.svc.cloud.microsoft"]
        case .claude: permittedHosts = ["api.anthropic.com"]
        default: permittedHosts = []
        }
        let config = URLSessionConfiguration.ephemeral
        config.httpShouldSetCookies = false
        config.httpCookieStorage = nil
        config.urlCredentialStorage = nil
        config.urlCache = nil
        config.timeoutIntervalForResource = Self.longestWait(provider)
        if !local.isEmpty { config.protocolClasses = local }
        session = URLSession(configuration: config, delegate: delegate, delegateQueue: nil)
    }
    deinit { session.invalidateAndCancel() }
    private func permitted(_ request: URLRequest) throws -> URL {
        guard let url = request.url, url.scheme == "https", url.port == nil,
              permittedHosts.contains(url.host ?? "") else { throw CopilotFailure.connection }
        return url
    }
    func send(_ request: URLRequest, dispatched: () -> Void) async throws -> (Int, Data) {
        try Task.checkCancellation()
        let url = try permitted(request)
        // Resume and record the hand-off on this same actor, with no suspension
        // between the caller's last consent/identity check and dispatch.
        let transfer = Transfer()
        return try await withTaskCancellationHandler {
            try Task.checkCancellation()
            return try await withCheckedThrowingContinuation { continuation in
                let task = session.dataTask(with:request) { data, response, error in
                    if (error as? URLError)?.code == .cancelled { continuation.resume(throwing:CancellationError()); return }
                    if (error as? URLError)?.code == .timedOut { continuation.resume(throwing:CopilotFailure.timeout); return }
                    guard error == nil, let data, let http = response as? HTTPURLResponse, http.url == url else {
                        continuation.resume(throwing:CopilotFailure.connection); return
                    }
                    guard data.count <= 4_000_000 else { continuation.resume(throwing:CopilotFailure.invalidReply); return }
                    continuation.resume(returning:(http.statusCode, data))
                }
                transfer.task = task
                task.resume()
                dispatched()
            }
        } onCancel: { Task { @MainActor in transfer.task?.cancel() } }
    }
    @MainActor private final class Transfer { var task: URLSessionDataTask? }
    func stream(_ request: URLRequest, dispatched: () -> Void, piece: @MainActor (Data) throws -> Bool) async throws -> (Int, Data)? {
        try Task.checkCancellation()
        let url = try permitted(request)
        let reply = StreamedReply(url)
        let task = session.dataTask(with:request)
        delegate.add(reply,for:task)
        // As in `send`: resumed and recorded on this actor, with no suspension after the caller's last check.
        task.resume()
        dispatched()
        // Whatever ends the reading ends the request: the reply's end, Stop, a failure, or a reader that has all it needs.
        defer { task.cancel() }
        return try await withTaskCancellationHandler {
            var whole = Data()
            while true {
                let news = await reply.next()
                // Nothing that came after Stop reaches the reader.
                try Task.checkCancellation()
                if news.events {
                    if !news.bytes.isEmpty, try piece(news.bytes) { return nil }
                } else {
                    whole.append(news.bytes)
                    // An answer that is not a stream is judged by its status. Its body only refines that, so one that is
                    // too large or was cut short counts as none, as on Windows (ClaudeClient.cs, FailureBodyAsync).
                    if let status = news.status {
                        if whole.count > 1_048_576 { return (status, Data()) }
                        if case .failure(let failure)? = news.end, (failure as? CopilotFailure) == .interrupted { return (status, Data()) }
                    }
                }
                guard let end = news.end else { continue }
                try end.get()
                guard let status = news.status else { throw CopilotFailure.connection }
                return news.events ? nil : (status, whole)
            }
        } onCancel: { task.cancel() }
    }
}

/// A single non-synchronising entry scoped to this app and provider.
enum KeychainFailure: Error { case unavailable, changed }
@MainActor struct ProviderKeychainItem {
    let service: String
    let account: String
    private func query() -> [String: Any] {
        [kSecClass as String: kSecClassGenericPassword,
         kSecAttrService as String: (Bundle.main.bundleIdentifier ?? "StatsDirect") + "." + service,
         kSecAttrAccount as String: account,
         kSecAttrSynchronizable as String: false]
    }
    func read() throws -> Data? {
        var request = query()
        request[kSecReturnData as String] = true
        var item: CFTypeRef?
        let status = SecItemCopyMatching(request as CFDictionary, &item)
        if status == errSecItemNotFound { return nil }
        guard status == errSecSuccess, let data = item as? Data else { throw KeychainFailure.unavailable }
        return data
    }
    /// Match a non-secret, random revision in the Keychain operation itself.
    /// Checking separately before an unconditional update/delete has a race
    /// with another copy of StatsDirect. A first save must be insert-only.
    func write(_ data: Data?, revision: UUID?, replacing expected: UUID?) throws {
        let stamp = kSecAttrGeneric as String
        var key = query()
        if let expected { key[stamp] = Data(expected.uuidString.utf8) }
        let status: OSStatus
        if let data, let revision {
            let content = [kSecValueData as String:data, stamp:Data(revision.uuidString.utf8)] as [String:Any]
            if expected == nil {
                var item = key.merging(content) { _, value in value }
                item[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
                status = SecItemAdd(item as CFDictionary,nil)
            } else {
                status = SecItemUpdate(key as CFDictionary,content as CFDictionary)
            }
        } else {
            guard data == nil, revision == nil else { throw KeychainFailure.unavailable }
            guard expected != nil else { return }
            status = SecItemDelete(key as CFDictionary)
        }
        if status == errSecItemNotFound || status == errSecDuplicateItem { throw KeychainFailure.changed }
        guard status == errSecSuccess else { throw KeychainFailure.unavailable }
    }
}
