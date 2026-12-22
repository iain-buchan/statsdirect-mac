import Foundation
import CryptoKit

/// Google's servers for the checks of the Antigravity CLI set-up. Every answer comes from this process: nothing reaches the network,
/// and an address with no answer here cannot be connected to.
final class AntigravityStandIn: URLProtocol, @unchecked Sendable {
    struct Answer {
        var status = 200
        var body = Data()
        /// A length other than the body's: a download that ends early, or one that claims to be beyond any size.
        var declared: Int64? = nil
        /// Where the request is sent on to.
        var location: String? = nil
        /// Half the body comes, and then nothing more.
        var stalls = false
        /// A wait between twenty pieces, so that a check can act while the download is under way.
        var pause: TimeInterval = 0
    }
    static let list = "https://antigravity-cli-auto-updater-974169037036.us-central1.run.app/manifests/darwin_arm64.json"
    static let payload = "https://storage.googleapis.com/antigravity-public/antigravity-cli/9.9.9-1/darwin-arm/cli_mac_arm64.tar.gz"
    private static let lock = NSLock()
    private static var answers: [String: Answer] = [:]
    private static var asked: [String] = []
    static func serve(_ table: [String: Answer]) { lock.lock(); answers = table; asked = []; lock.unlock() }
    static var requests: [String] { lock.lock(); defer { lock.unlock() }; return asked }
    static let configuration: @Sendable () -> URLSessionConfiguration = {
        let settings = AntigravityInstallation.plain()
        settings.protocolClasses = [AntigravityStandIn.self]
        return settings
    }

    /// Google's release list for a download, as Google's own list is written.
    static func release(_ archive: Data, url: String = AntigravityStandIn.payload, sha512: String? = nil) -> Answer {
        let sum = sha512 ?? SHA512.hash(data: archive).map { String(format: "%02x", $0) }.joined()
        let text = "{\"version\":\"9.9.9\",\"url\":\"" + url + "\",\"sha512\":\"" + sum + "\"}"
        return Answer(body: Data(text.utf8))
    }

    /// A download as Google packs the Mac's program: a .tar.gz whose member `antigravity` is the program. `link` packs a symbolic
    /// link under that name instead, and another `member` packs an archive without the program.
    static func archive(_ program: Data, in folder: URL, member: String = "antigravity", link: String? = nil) throws -> Data {
        let work = folder.appendingPathComponent("pack-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: work, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: work) }
        let file = work.appendingPathComponent(member), packed = work.appendingPathComponent("packed.tar.gz")
        if let link { try FileManager.default.createSymbolicLink(atPath: file.path, withDestinationPath: link) }
        else { try program.write(to: file) }
        let tar = Process()
        tar.executableURL = URL(fileURLWithPath: "/usr/bin/tar")
        tar.arguments = ["-czf", packed.path, "-C", work.path, member]
        tar.standardOutput = FileHandle.nullDevice
        tar.standardError = FileHandle.nullDevice
        try tar.run()
        tar.waitUntilExit()
        guard tar.terminationStatus == 0 else { throw CocoaError(.fileWriteUnknown) }
        return try Data(contentsOf: packed)
    }

    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    private let state = NSLock()
    private var stopped = false
    private var isStopped: Bool { state.lock(); defer { state.unlock() }; return stopped }
    override func stopLoading() { state.lock(); stopped = true; state.unlock() }
    override func startLoading() {
        guard let url = request.url else { return }
        Self.lock.lock()
        Self.asked.append(url.absoluteString)
        let found = Self.answers[url.absoluteString]
        Self.lock.unlock()
        guard let answer = found else { client?.urlProtocol(self, didFailWithError: URLError(.cannotConnectToHost)); return }
        if let location = answer.location, let target = URL(string: location) {
            let headers = ["Location": location, "Content-Length": "0"]
            let response = HTTPURLResponse(url: url, statusCode: 302, httpVersion: "HTTP/1.1", headerFields: headers)!
            client?.urlProtocol(self, wasRedirectedTo: URLRequest(url: target), redirectResponse: response)
            // A request that is not sent on ends with this answer, as it does with Google's own servers. One that is sent on has
            // been stopped long before, and says nothing more.
            let loop = CFRunLoopGetCurrent()
            DispatchQueue.global().asyncAfter(deadline: .now() + 1) {
                CFRunLoopPerformBlock(loop, CFRunLoopMode.defaultMode.rawValue) {
                    guard !self.isStopped else { return }
                    self.client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
                    self.client?.urlProtocolDidFinishLoading(self)
                }
                CFRunLoopWakeUp(loop)
            }
            return
        }
        let length = answer.declared ?? Int64(answer.body.count)
        let headers = ["Content-Length": String(length), "Content-Type": "application/octet-stream"]
        let response = HTTPURLResponse(url: url, statusCode: answer.status, httpVersion: "HTTP/1.1", headerFields: headers)!
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        let body = answer.body
        if answer.stalls { client?.urlProtocol(self, didLoad: body.prefix(body.count / 2)); return }
        guard answer.pause > 0 else {
            client?.urlProtocol(self, didLoad: body)
            client?.urlProtocolDidFinishLoading(self)
            return
        }
        let loop = CFRunLoopGetCurrent(), piece = max(1, body.count / 20), pause = answer.pause
        DispatchQueue.global().async {
            var sent = 0
            while !self.isStopped {
                let from = sent, to = min(body.count, sent + piece), last = to == body.count
                sent = to
                CFRunLoopPerformBlock(loop, CFRunLoopMode.defaultMode.rawValue) {
                    guard !self.isStopped else { return }
                    self.client?.urlProtocol(self, didLoad: body.subdata(in: from..<to))
                    if last { self.client?.urlProtocolDidFinishLoading(self) }
                }
                CFRunLoopWakeUp(loop)
                if last { return }
                Thread.sleep(forTimeInterval: pause)
            }
        }
    }
}
