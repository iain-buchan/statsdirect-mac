import CryptoKit
import Foundation

/// Check the file reached through the bundled example action against the known example data for this version.
/// An ordinary file open does not use this check to grant sharing.
enum DistributedExample {
    static let length = 128_408
    static let sha256 = "52f475252e5ebcdc37c9f56c9d97609d853afbc967e69c6ef0a269d80669c258"

    static func verifiedContents(_ url: URL) -> Data? {
        guard (try? url.resourceValues(forKeys: [.fileSizeKey]))?.fileSize == length,
              let data = try? Data(contentsOf: url), data.count == length,
              SHA256.hash(data: data).map({ String(format: "%02x", $0) }).joined() == sha256
        else { return nil }
        return data
    }
}
