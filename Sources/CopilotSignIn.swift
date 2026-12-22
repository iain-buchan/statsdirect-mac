import Foundation
import CryptoKit
import Security
import Darwin

/// Only the public-client authorisation code returns to localhost. Tokens come
/// directly from the tenant's HTTPS token endpoint. No web view sees either.
enum CopilotFailure: Error, LocalizedError, Equatable {
    case connection, interrupted, timeout, unavailable, expired, denied, quota, busy, invalidReply, invalidAccount, signIn, storage, size, selection, changed
    var errorDescription: String? {
        switch self {
        case .connection: return "Could not reach Microsoft Copilot. Check your connection and try again."
        case .interrupted: return "The connection to Microsoft Copilot was lost before the reply was complete. Try again."
        case .timeout: return "Microsoft Copilot took too long to respond. Try again later."
        case .unavailable: return "Microsoft Copilot could not complete this request. Try again later."
        case .expired: return "Sign in to Microsoft Copilot again in AI Options."
        case .denied: return "Microsoft Copilot denied access. Ask your administrator to check the spending limit and Work IQ access for this account."
        case .quota: return "Microsoft Copilot reports that the Work IQ quota is exhausted. Ask your administrator to check the spending limit and when the quota resets."
        case .busy: return "Microsoft Copilot is busy. Try again later."
        case .invalidReply: return "Microsoft Copilot did not return a usable reply."
        case .invalidAccount: return "The sign-in does not match the configured Microsoft organisation or account. Sign in again."
        case .signIn: return "Microsoft sign-in did not finish. Choose Sign in to try again."
        case .storage: return "StatsDirect could not access the Microsoft sign-in in your Mac keychain. Check Keychain Access and try again."
        case .size: return "The question and its context are too long for Microsoft Copilot."
        case .selection: return "For Microsoft Copilot, select one visible rectangle of data, up to 32 columns and 4,000 cells. Exclude hidden or filtered data."
        case .changed: return "The selection, document or permission changed. Check what you want to share and send again."
        }
    }
}

struct CopilotSignIn {
    static let scope = "openid profile offline_access api://workiq.svc.cloud.microsoft/WorkIQAgent.Ask"
    let registration: CopilotRegistration
    let verifier: String
    let state: String
    let nonce: String
    let redirect: String
    var url: URL {
        var parts = URLComponents(string: "https://login.microsoftonline.com/\(registration.tenant)/oauth2/v2.0/authorize")!
        let challenge = Self.base64url(Data(SHA256.hash(data: Data(verifier.utf8))))
        parts.queryItems = ["client_id": registration.client, "response_type": "code", "redirect_uri": redirect,
                            "response_mode": "query", "scope": Self.scope, "state": state, "nonce": nonce,
                            "code_challenge_method": "S256", "code_challenge": challenge,
                            "prompt": "select_account"].sorted { $0.key < $1.key }.map(URLQueryItem.init)
        return parts.url!
    }
    init(registration: CopilotRegistration, port: UInt16) throws {
        func random() throws -> String {
            var bytes = [UInt8](repeating: 0, count: 32)
            guard SecRandomCopyBytes(kSecRandomDefault, bytes.count, &bytes) == errSecSuccess else { throw CopilotFailure.signIn }
            return Self.base64url(Data(bytes))
        }
        self.registration = registration
        verifier = try random()
        state = try random()
        nonce = try random()
        redirect = "http://localhost:\(port)"
    }
    static func base64url(_ data: Data) -> String {
        data.base64EncodedString().replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
    }
    /// Ignore unrelated local requests, including favicons and requests for an older sign-in.
    func callback(_ request: String) -> Result<String,CopilotFailure>? {
        let lines = request.components(separatedBy: "\r\n")
        let parts = (lines.first ?? "").split(separator: " ")
        let hosts = lines.filter { $0.lowercased().hasPrefix("host:") }
        guard parts.count == 3, parts[0] == "GET", parts[1].hasPrefix("/?"), hosts.count == 1,
              hosts[0].dropFirst(5).trimmingCharacters(in: .whitespaces).lowercased() == redirect.dropFirst(7),
              let query = URLComponents(string: String(parts[1]))?.queryItems else { return nil }
        let states = query.filter { $0.name == "state" }
        guard states.count == 1, states[0].value == state else { return nil }
        let codes = query.filter { $0.name == "code" }
        guard !query.contains(where: { $0.name == "error" }), codes.count == 1,
              let code = codes[0].value, !code.isEmpty else { return .failure(.signIn) }
        return .success(code)
    }
}

/// An ephemeral IPv4 loopback listener for the registration's http://localhost
/// redirect. Accept no other interface. A stale browser cannot complete a new attempt.
final class CopilotLoopback {
    let flow: CopilotSignIn
    private let source: DispatchSourceRead
    private let queue = DispatchQueue(label: "StatsDirect.Copilot.login")
    init(_ registration: CopilotRegistration) throws {
        let fd = socket(AF_INET, SOCK_STREAM, 0)
        guard fd >= 0 else { throw CopilotFailure.signIn }
        do {
            var address = sockaddr_in()
            address.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
            address.sin_family = sa_family_t(AF_INET)
            address.sin_addr.s_addr = INADDR_LOOPBACK.bigEndian
            var size = socklen_t(address.sin_len)
            let ready = withUnsafeMutablePointer(to: &address) { p in
                p.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                    Darwin.bind(fd, $0, size) == 0 && listen(fd, 4) == 0 && getsockname(fd, $0, &size) == 0
                }
            }
            guard ready, fcntl(fd, F_SETFD, FD_CLOEXEC) == 0, fcntl(fd, F_SETFL, O_NONBLOCK) == 0 else { throw CopilotFailure.signIn }
            flow = try CopilotSignIn(registration: registration, port: UInt16(bigEndian: address.sin_port))
            source = DispatchSource.makeReadSource(fileDescriptor: fd, queue: queue)
            source.setCancelHandler { close(fd) }
            source.resume()
        } catch { close(fd); throw error }
    }
    deinit { source.cancel() }
    func stop() { source.cancel() }
    func start(_ received: @escaping @MainActor (Result<String,CopilotFailure>) -> Void) {
        source.setEventHandler { [weak self] in
            guard let self, !self.source.isCancelled else { return }
            let client = accept(Int32(self.source.handle), nil, nil)
            guard client >= 0 else { return }
            defer { close(client) }
            _ = fcntl(client, F_SETFD, FD_CLOEXEC)
            _ = fcntl(client, F_SETFL, 0)
            _ = fcntl(client, F_SETNOSIGPIPE, 1)
            var timeout = timeval(tv_sec: 2, tv_usec: 0)
            guard setsockopt(client, SOL_SOCKET, SO_RCVTIMEO, &timeout, socklen_t(MemoryLayout<timeval>.size)) == 0 else { return }
            var bytes = [UInt8](repeating: 0, count: 4096), request = Data()
            let deadline = ProcessInfo.processInfo.systemUptime + 5
            while request.count < 32768 && !self.source.isCancelled && ProcessInfo.processInfo.systemUptime < deadline {
                let n = recv(client, &bytes, bytes.count, 0)
                guard n > 0 else { return }
                request.append(contentsOf: bytes.prefix(n))
                if request.range(of: Data("\r\n\r\n".utf8)) != nil { break }
            }
            guard request.range(of: Data("\r\n\r\n".utf8)) != nil else { return }
            let answer = self.flow.callback(String(decoding: request, as: UTF8.self))
            let status = answer == nil ? "400 Bad Request" : "200 OK"
            let message = "HTTP/1.1 \(status)\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nContent-Type: text/plain; charset=utf-8\r\nConnection: close\r\n\r\nReturn to StatsDirect to check your sign-in. You can close this tab."
            _ = message.withCString { Darwin.send(client, $0, message.utf8.count, 0) }
            guard let answer, !self.source.isCancelled else { return }
            self.stop()
            DispatchQueue.main.async { received(answer) }
        }
    }
}

/// Store just the refresh grant and its expected user. Keep access tokens in
/// memory and re-establish the identity before using a saved sign-in.
struct CopilotGrant: Codable, Equatable {
    let user: String
    let refresh: String
    private(set) var revision = UUID()
}
@MainActor protocol CopilotCredentials {
    func load(_ registration: CopilotRegistration) throws -> CopilotGrant?
    func store(_ grant: CopilotGrant?, for registration: CopilotRegistration, replacing expected: UUID?) throws
}
@MainActor struct CopilotKeychain: CopilotCredentials {
    private func item(_ registration: CopilotRegistration) -> ProviderKeychainItem {
        .init(service:"Copilot",account:registration.key)
    }
    func load(_ registration: CopilotRegistration) throws -> CopilotGrant? {
        do {
            guard let data = try item(registration).read() else { return nil }
            let grant = try JSONDecoder().decode(CopilotGrant.self,from:data)
            guard !grant.refresh.isEmpty, !grant.user.isEmpty else { throw CopilotFailure.storage }
            return grant
        } catch { throw CopilotFailure.storage }
    }
    func store(_ grant: CopilotGrant?, for registration: CopilotRegistration, replacing expected: UUID?) throws {
        do { try item(registration).write(try grant.map { try JSONEncoder().encode($0) }, revision:grant?.revision, replacing:expected) }
        catch KeychainFailure.changed { throw CopilotFailure.changed }
        catch { throw CopilotFailure.storage }
    }
}
