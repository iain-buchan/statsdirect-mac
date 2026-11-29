import CryptoKit
import Foundation

/// Check the file reached through the bundled example action against the known example data for this version.
/// An ordinary file open does not use this check to grant sharing.
enum DistributedExample {
    static let length = 95_814
    static let sha256 = "8878b9c9f866d350214206e0158207c1c2068ba987505e96d9c960115466d3c8"

    static func verifiedContents(_ url: URL) -> Data? {
        guard (try? url.resourceValues(forKeys: [.fileSizeKey]))?.fileSize == length,
              let data = try? Data(contentsOf: url), data.count == length,
              SHA256.hash(data: data).map({ String(format: "%02x", $0) }).joined() == sha256
        else { return nil }
        return data
    }
}
