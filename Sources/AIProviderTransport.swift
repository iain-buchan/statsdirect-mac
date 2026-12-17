import Foundation
import Security

/// Dispatch one request to a fixed endpoint. Validate the response without surfacing tokens,
/// prompts, tenant details, service error bodies or browser query strings.
@MainActor protocol AIProviderHTTP {
    func send(_ request: URLRequest, dispatched: () -> Void) async throws -> (Int, Data)
}

private final class NoProviderRedirects: NSObject, URLSessionTaskDelegate {
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

@MainActor final class AIProviderNetwork: AIProviderHTTP {
    private let session: URLSession
    private let permittedHosts: Set<String>
    /// The longest one request may take in all, in seconds.
    static func longestWait(_ provider: AIProvider) -> TimeInterval { provider == .claude ? ClaudeClient.answerWait : 180 }
    init(provider: AIProvider) {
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
        session = URLSession(configuration: config, delegate: NoProviderRedirects(), delegateQueue: nil)
    }
    deinit { session.invalidateAndCancel() }
    func send(_ request: URLRequest, dispatched: () -> Void) async throws -> (Int, Data) {
        try Task.checkCancellation()
        guard let url = request.url, url.scheme == "https", url.port == nil,
              permittedHosts.contains(url.host ?? "") else { throw CopilotFailure.connection }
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
