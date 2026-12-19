import Foundation

// File decoding and atomic UTF-8 output; CSV records are parsed by the grid.
enum CSVFileIO {
    static let maximumBytes = 50 * 1024 * 1024
    static func read(_ url: URL) throws -> String {
        if let size = try url.resourceValues(forKeys: [.fileSizeKey]).fileSize, size > maximumBytes {
            throw error("CSV files can be up to 50 MB in this prototype.")
        }
        let data = try Data(contentsOf: url)
        guard data.count <= maximumBytes else { throw error("CSV files can be up to 50 MB in this prototype.") }
        let text: String?
        if data.starts(with: [0xFF, 0xFE]) { text = String(data: data.dropFirst(2), encoding: .utf16LittleEndian) }
        else if data.starts(with: [0xFE, 0xFF]) { text = String(data: data.dropFirst(2), encoding: .utf16BigEndian) }
        else { text = String(data: data, encoding: .utf8) ?? String(data: data, encoding: .windowsCP1252) }
        guard let text, !text.contains("\0") else { throw error("This file is not a supported text CSV. Use UTF-8, UTF-16 with a byte-order mark, or Windows-1252.") }
        return text
    }
    static func write(_ text: String, to url: URL, replacing: Bool) throws {
        // Excel uses the BOM to recognise UTF-8 names and non-English labels.
        let data = Data([0xEF, 0xBB, 0xBF]) + Data(text.utf8)
        // A file StatsDirect could not open again is not written: every row of a CSV file holds a field for every column, so
        // a wide, sparse worksheet can grow far beyond its own size. The document stays unsaved.
        guard data.count <= maximumBytes else {
            throw error("Saved as CSV or TSV, this worksheet would be larger than 50 MB, the most StatsDirect can open again. Save it as an Excel workbook instead.")
        }
        // Written privately and moved into place with the old file's access, as the other data files are (FileReplacement,
        // reliability audit R5): an atomic write would stage the text in the destination folder, open to what that folder
        // grants, and leave the old file's access-control list behind.
        try FileReplacement.write(data, to: url, replacing: replacing)
    }
    private static func error(_ message: String) -> NSError {
        NSError(domain: "StatsDirect.CSV", code: 1, userInfo: [NSLocalizedDescriptionKey: message])
    }
}
