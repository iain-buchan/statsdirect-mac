import Foundation
import Darwin

/// Where R works and where StatsDirect keeps its own files for an R session. Iain's ruling of 19 December 2026: R session
/// information is temporary, cleared like any other temporary file when the StatsDirect session closes, unless the user
/// saves it or folds it into a notebook. R's working directory is the user's home folder, as in R.app and RStudio, so a
/// file the user writes from R without naming a folder is theirs and stays there. What StatsDirect itself writes for a
/// session (chart files, the script each run reads, data exchanged with R) goes in a private folder of its own in the
/// user's temporary folder, and so does R's own temporary folder (TMPDIR), which a stopped R cannot remove itself. That
/// folder is removed when its console or script window closes and when StatsDirect quits; after a crash, at the next
/// start or quit, once the StatsDirect that made it has gone. Windows keeps one working folder, My StatsDirect/R, and
/// removes its own session files in the same way.
enum RSessionFolders {
    /// A console's or script window's own files.
    nonisolated static let sessionPrefix = "StatsDirect-RSession-"
    /// Data exchanged with R to open or save an R data file (RDataFileIO).
    nonisolated static let dataPrefix = "StatsDirect-R-data-"
    /// The StatsDirect that made the folder. Hidden, so a script window never lists it among the files a run wrote.
    nonisolated static let recordName = ".statsdirect-owner.json"
    /// How old a folder without a record must be before it goes: one from an earlier version, or one whose StatsDirect
    /// stopped between making it and recording itself. An exchange with R stops after ten minutes.
    nonisolated static let unrecordedAge: TimeInterval = 3600

    /// R's working directory: the user's home folder. STATSDIRECT_R_WORKING_FOLDER moves it, for tests.
    nonisolated static var workingDirectory: URL {
        if let value = getenv("STATSDIRECT_R_WORKING_FOLDER") {
            let path = String(cString: value)
            if !path.isEmpty { return URL(fileURLWithPath: (path as NSString).expandingTildeInPath, isDirectory: true) }
        }
        return FileManager.default.homeDirectoryForCurrentUser
    }

    /// Makes a private folder named `prefix` and a new UUID in `temporary`, with this StatsDirect recorded as its owner.
    nonisolated static func make(_ prefix: String, in temporary: URL = FileManager.default.temporaryDirectory) throws -> URL {
        let folder = temporary.appendingPathComponent(prefix + UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        let record = RConsolePrivateFolderRecord(host: .current, worker: nil)
        try JSONEncoder().encode(record).write(to: folder.appendingPathComponent(recordName), options: .atomic)
        return folder
    }

    /// Removes the folders named `prefix` and a UUID in `temporary` that a StatsDirect has left: each owned by this user
    /// and recorded as made by a StatsDirect that is no longer running, or by `this` StatsDirect, which is quitting. A
    /// folder without a record goes only when it is also an hour old. Links are never followed. Returns the folders removed.
    @discardableResult nonisolated static func removeLeftovers(
        _ prefix: String, in temporary: URL = FileManager.default.temporaryDirectory, this: RProcessIdentity? = nil,
        owner: uid_t = getuid(), now: Date = Date(), isRunning: (RProcessIdentity) -> Bool = { $0.isRunning }) -> [URL] {
        let fm = FileManager.default
        guard let names = try? fm.contentsOfDirectory(atPath: temporary.path) else { return [] }
        var removed: [URL] = []
        for name in names.sorted() where name.hasPrefix(prefix) {
            let id = String(name.dropFirst(prefix.count))
            guard UUID(uuidString: id)?.uuidString == id else { continue }
            let folder = temporary.appendingPathComponent(name, isDirectory: true)
            var info = stat()
            guard lstat(folder.path, &info) == 0, info.st_mode & S_IFMT == S_IFDIR, info.st_uid == owner else { continue }
            if let host = record(in: folder)?.host {
                if host != this, isRunning(host) { continue }
            } else {
                let modified = Date(timeIntervalSince1970: TimeInterval(info.st_mtimespec.tv_sec))
                guard now.timeIntervalSince(modified) > unrecordedAge else { continue }
            }
            if (try? fm.removeItem(at: folder)) != nil { removed.append(folder) }
        }
        return removed
    }

    nonisolated private static func record(in folder: URL) -> RConsolePrivateFolderRecord? {
        let file = folder.appendingPathComponent(recordName)
        var info = stat()
        guard lstat(file.path, &info) == 0, info.st_mode & S_IFMT == S_IFREG, info.st_size < 4096,
              let data = FileManager.default.contents(atPath: file.path) else { return nil }
        return try? JSONDecoder().decode(RConsolePrivateFolderRecord.self, from: data)
    }

    /// Before version 1.2.3, each console and script window had a folder of its own in an R Sessions folder in Application
    /// Support (Session-<UUID> for a console, <UUID> for a script window), and every one stayed, with its charts. This
    /// removes from those folders only the files StatsDirect itself wrote there (the console's chart files, the script
    /// window's chart PDFs and run scripts, and Finder's .DS_Store), then each folder left empty. A folder holding anything
    /// else keeps it: those are files the user wrote from R. Nothing happens while another StatsDirect or any R console
    /// runs (`othersRunning`), since an earlier version uses its folders while it runs. Returns what was removed.
    @discardableResult nonisolated static func removeLegacySessionFiles(
        in roots: [URL], owner: uid_t = getuid(), othersRunning: () -> Bool) -> [URL] {
        let fm = FileManager.default
        func isFolder(_ url: URL) -> Bool {
            var info = stat()
            return lstat(url.path, &info) == 0 && info.st_mode & S_IFMT == S_IFDIR && info.st_uid == owner
        }
        var folders: [(URL, console: Bool)] = [], seen = Set<String>()
        for root in roots.map(\.standardizedFileURL) where seen.insert(root.path).inserted && isFolder(root) {
            for name in ((try? fm.contentsOfDirectory(atPath: root.path)) ?? []).sorted() {
                let console = name.hasPrefix("Session-")
                let id = console ? String(name.dropFirst("Session-".count)) : name
                guard UUID(uuidString: id)?.uuidString == id else { continue }
                folders.append((root.appendingPathComponent(name, isDirectory: true), console))
            }
        }
        guard !folders.isEmpty, !othersRunning() else { return [] }
        var removed: [URL] = []
        for (folder, console) in folders where isFolder(folder) {
            for name in ((try? fm.contentsOfDirectory(atPath: folder.path)) ?? []).sorted() where isLegacySessionFile(name, console: console) {
                let file = folder.appendingPathComponent(name)
                var info = stat()
                guard lstat(file.path, &info) == 0, info.st_mode & S_IFMT == S_IFREG, info.st_uid == owner else { continue }
                if unlink(file.path) == 0 { removed.append(file) }
            }
            // rmdir removes only an empty folder.
            if rmdir(folder.path) == 0 { removed.append(folder) }
        }
        return removed
    }

    /// The names StatsDirect gave the files it wrote in an earlier version's session folder.
    nonisolated static func isLegacySessionFile(_ name: String, console: Bool) -> Bool {
        if name == ".DS_Store" { return true }
        let patterns = console
            ? [#"^console-plot-[0-9]{6,}\.svg$"#, #"^\.console-device-[0-9]{6,}\.pdf$"#]
            : [#"^plots-[0-9]{4,}-[0-9]{3,}(-[0-9]{3,})?\.pdf$"#,
               #"^run-[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}\.R$"#]
        return patterns.contains { name.range(of: $0, options: .regularExpression) != nil }
    }
}
