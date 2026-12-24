import CryptoKit
import Foundation

/// Check the file reached through the bundled example action against the known example data for this version.
/// An ordinary file open does not use this check to grant sharing.
enum DistributedExample {
    static let length = 127_363
    static let sha256 = "503008affdda776a2831c5b7f02f7dbef8d7cf60b0bf725dd3da5190d1d75757"

    static func verifiedContents(_ url: URL) -> Data? {
        guard (try? url.resourceValues(forKeys: [.fileSizeKey]))?.fileSize == length,
              let data = try? Data(contentsOf: url), data.count == length,
              SHA256.hash(data: data).map({ String(format: "%02x", $0) }).joined() == sha256
        else { return nil }
        return data
    }
}
