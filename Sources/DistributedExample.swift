import CryptoKit
import Foundation

/// Check the file reached through the bundled example action against the known example data for this version.
/// An ordinary file open does not use this check to grant sharing.
enum DistributedExample {
    static let length = 127_345
    static let sha256 = "3d2fae318d683b56eab0c31547000541a02334568de3c8a006e41481363736be"

    static func verifiedContents(_ url: URL) -> Data? {
        guard (try? url.resourceValues(forKeys: [.fileSizeKey]))?.fileSize == length,
              let data = try? Data(contentsOf: url), data.count == length,
              SHA256.hash(data: data).map({ String(format: "%02x", $0) }).joined() == sha256
        else { return nil }
        return data
    }
}
