import CryptoKit
import Foundation

/// The example workbook this version distributes (Content/Examples/test.xlsx), as Windows' DistributedExample.cs. A workbook
/// opened from a file with this length and SHA-256 holds the published example data and nothing else, so AI Assist may share
/// it without asking the user to confirm that it holds no person identifiable information. The worksheet AI checks hold both
/// values against the packaged file.
enum DistributedExample {
    static let length = 95_814
    static let sha256 = "8878b9c9f866d350214206e0158207c1c2068ba987505e96d9c960115466d3c8"

    static func matches(_ url: URL) -> Bool {
        guard (try? url.resourceValues(forKeys: [.fileSizeKey]))?.fileSize == length,
              let data = try? Data(contentsOf: url), data.count == length else { return false }
        return SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined() == sha256
    }
}
