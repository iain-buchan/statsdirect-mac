import CryptoKit
import Foundation

/// Check the file reached through the bundled example action against the known example data for this version.
/// An ordinary file open does not use this check to grant sharing.
enum DistributedExample {
    static let length = 127_589
    static let sha256 = "8ebf87269772018a63d90011bcb24802a496b2e527eb160c0e91fffe758db792"

    static func verifiedContents(_ url: URL) -> Data? {
        guard (try? url.resourceValues(forKeys: [.fileSizeKey]))?.fileSize == length,
              let data = try? Data(contentsOf: url), data.count == length,
              SHA256.hash(data: data).map({ String(format: "%02x", $0) }).joined() == sha256
        else { return nil }
        return data
    }
}
