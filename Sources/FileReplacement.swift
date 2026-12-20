import CryptoKit
import Foundation

/// Saving a data file in place of another, or as a new one, without widening who can read it (reliability audit R5).
///
/// The bytes are written in a private folder beside the destination: mode 0700, with any access-control list it inherited
/// removed, as a Mac folder can inherit one that grants access whatever its mode. No one else can open the file while it is
/// written, and the move into place is atomic. Before the move the new file is given the access the old one had: the more
/// restrictive of the written mode and the old one, the old file's access-control list (the entries it inherited included,
/// still marked inherited), and its group when that group's mode bits grant anything. A new file is given what a file created
/// in its folder inherits, worked out from the folder's own list. What a save may replace is settled when its name is accepted
/// (ChosenName, as the save panel closes), not once its bytes are produced: a name that was free then is only ever added,
/// exclusively, so a file saved there while the bytes are produced or moved is never replaced (pull request 77's second review),
/// and a file the user agreed to replace is replaced only while it is still the version that was there (Windows 5.4.8).
/// Nothing is created at the destination before the move, except on a drive without an exclusive move, such as the exFAT or FAT
/// drive of a USB stick or memory card, where a new file is created exclusively and written in place (copyToNewFile). When the access cannot be given, or the move is not allowed (a
/// file whose list denies deleting it cannot be replaced), nothing is replaced: the old file keeps its bytes and its access,
/// the staged copy is deleted after the list it was given is removed, and the error says so. The engine's workbook writer
/// applies the same rule (FullEngine/WorkbookIO.cs, InstallWorkbook).
enum FileReplacement {
    /// A new private folder beside `destination`; the caller removes it.
    static func stagingFolder(beside destination: URL, chosen: ChosenName) throws -> URL {
        let folder = destination.deletingLastPathComponent().appendingPathComponent(".statsdirect-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false)
        do {
            // Where the drive does not let you change permissions, the new version can have only what the folder gives it: a file
            // with rules of its own is then not saved over, and nothing is written (Windows 5.4.8, DocumentWrite.Exchange).
            let isPrivate = try makePrivate(folder)
            if !isPrivate { try verifyStaging(folder, destination, chosen) }
        } catch { try? FileManager.default.removeItem(at: folder); throw error }
        return folder
    }

    /// An empty folder only its owner can use: mode 0700, with any access-control list it inherited removed
    /// (FullEngine/WorkbookIO.cs, RemoveStagingAcl). False where the drive does not let you change permissions, as some shared
    /// drives do not: the folder then keeps what its own folder gives it, which is what a file saved there has anyway.
    @discardableResult static func makePrivate(_ folder: URL) throws -> Bool {
        guard setMode(folder.path, 0o700) else {
            if refusedByDrive { return false }
            throw posix()
        }
        guard let acl = acl_init(0) else { throw posix() }
        defer { acl_free(UnsafeMutableRawPointer(acl)) }
        if !setList(folder.path, acl) {
            if errno == ENOTSUP { return true }
            if refusedByDrive { return false }
            throw NSError(domain: NSPOSIXErrorDomain, code: Int(errno), userInfo: [NSLocalizedDescriptionKey: "The folder for saving the file could not be made private."])
        }
        return true
    }

    /// Writes `data` as the file at `destination` in this way; `chosen` is what was at that name as it was accepted.
    static func write(_ data: Data, to destination: URL, chosen: ChosenName) throws {
        let folder = try stagingFolder(beside: destination, chosen: chosen)
        defer { try? FileManager.default.removeItem(at: folder) }
        let staged = folder.appendingPathComponent("file.tmp")
        try data.write(to: staged)
        try install(staged, at: destination, chosen: chosen)
    }

    /// Moves `staged`, a file in a folder from stagingFolder(beside:), to `destination`, giving it the access described above.
    /// `chosen` is what was at that name as it was accepted: a file found there now is replaced only while it is the version the
    /// user agreed to replace, and never when the name was free.
    static func install(_ staged: URL, at destination: URL, chosen: ChosenName) throws {
        // Two saves that both accepted the same old file could otherwise both pass the check below and both be put in place, so
        // that one is lost (Codex, 19 December 2026). The folder's lock, which FolderLock and the engine's InstallWorkbook take
        // too, is held across the check, the move and the final access list; a report saved over its own file already holds it.
        // A free name needs none: the new file is added exclusively. Another save in the folder is waited for, as
        // FolderLock.holdingNow waits.
        var lock: Int32 = -1
        defer { if lock >= 0 { Darwin.close(lock) } }
        if chosen.taken && !chosen.ownFile {
            lock = folderLock(destination.deletingLastPathComponent())
            guard lock >= 0 else { throw lockUnavailable() }
            let deadline = Date().addingTimeInterval(5)
            while flock(lock, LOCK_EX | LOCK_NB) != 0 {
                guard errno == EWOULDBLOCK || errno == EINTR else { throw lockUnavailable() }
                guard Date() < deadline else { throw lockBusy() }
                usleep(20_000)
            }
        }
        var written = stat(), old = stat()
        guard stat(staged.path, &written) == 0 else { throw posix() }
        var mode = written.st_mode & 0o777
        let replacing: Bool
        if stat(destination.path, &old) == 0 {
            guard chosen.taken else { throw appeared(destination) }
            replacing = true; mode &= old.st_mode & 0o777
        } else if errno == ENOENT { replacing = false }
        else { throw posix() }
        let acl = try requiredList(at: destination, replacing: replacing)
        defer { if let acl { acl_free(UnsafeMutableRawPointer(acl)) } }
        // Denying deletion would stop the file being moved, and denying changes to the list would stop the list being completed:
        // those two rights are left out of every deny entry until the file is in place. Everything else every entry denies or
        // grants, reading and writing included, is on the file before it is moved, also when one entry denies reading and
        // deletion together, so the file never stands at the destination with less protection than it should have.
        let early = try acl.flatMap { try entries(of: $0, for: destination, where: { !onlyBlocksMove($0) }, adjust: withoutMoveRights) }
        defer { if let early { acl_free(UnsafeMutableRawPointer(early)) } }
        // On a shared drive that lets you change files but not who may open them, the new version cannot be given the file's mode
        // or list. The save goes on where nothing needs copying, as on Windows 5.4.8 (DocumentWrite.Exchange): a new file takes what
        // its folder gives it, and a file with no rules of its own is replaced by one with its folder's. A file that has rules of
        // its own is not saved over: the message says why, and to use Save As.
        var copyList = true
        do {
            if replacing && old.st_gid != written.st_gid && chown(staged.path, uid_t.max, old.st_gid) != 0 && mode & 0o070 != 0 { throw refusal(destination) }
            if written.st_mode & 0o777 != mode && !setMode(staged.path, mode) {
                guard refusedByDrive else { throw posix() }
                if replacing { throw rulesLost(destination) }
            }
            if let early, !setList(staged.path, early) {
                guard refusedByDrive else { throw refusal(destination) }
                guard (!replacing || settled(acl)), try matchesList(staged, acl, destination) else { throw rulesLost(destination, replacing) }
                copyList = false
            } else if early == nil {
                // A file without a list must not acquire grants inherited by the staging folder.
                if try !matchesList(staged, nil, destination) {
                    guard let acl, try matchesList(staged, acl, destination) else { throw rulesLost(destination, replacing) }
                    copyList = false
                }
            }
            if replacing {
                // Only while it is still the version the user agreed to replace (Windows 5.4.8): otherwise the changed file is kept.
                try chosen.confirm(destination)
                guard rename(staged.path, destination.path) == 0 else { throw notAllowed(destination) }
            } else {
                testPause("placing")
                if renamex_np(staged.path, destination.path, UInt32(RENAME_EXCL)) != 0 {
                    if errno == EEXIST { throw appeared(destination) }
                    guard errno == ENOTSUP || errno == EINVAL else { throw notAllowed(destination) }
                    try copyToNewFile(staged, destination, mode: mode, early: copyList ? early : nil, acl: copyList ? acl : nil)
                    return
                }
            }
        } catch {
            // The staged copy is StatsDirect's own: any list it was given is removed so that it and its folder can be deleted.
            if let empty = emptyList() { acl_set_file(staged.path, ACL_TYPE_EXTENDED, empty); acl_free(UnsafeMutableRawPointer(empty)) }
            throw error
        }
        if copyList, let acl, !setList(destination.path, acl) {
            // Only a new file, which StatsDirect has just made, can be taken back.
            if !replacing { unlink(destination.path); throw refusal(destination) }
            throw NSError(domain: "StatsDirect.FileReplacement", code: 2, userInfo: [NSLocalizedDescriptionKey:
                "\(destination.lastPathComponent) was saved, but not every entry of its access settings could be restored. Check its access settings in the Finder's Get Info window."])
        }
    }

    /// Writes `staged` as the new file `destination` on a drive without an exclusive move, such as the exFAT or FAT drive of a USB
    /// stick or memory card, where checking that the name is free and then moving could replace a file saved there in between
    /// (pull request 77's second review). Creating the file is the exclusive step, so no other file is ever replaced. It is created
    /// readable and writable by its owner only, and given the new file's list (`early`, worked out from the folder's own list, not
    /// left to the drive) before its bytes are written through the descriptor that created it; it is visible, though incomplete,
    /// while they are written. Its mode and complete list follow. If any step fails, or another program replaces or removes the
    /// file meanwhile, the save fails, and the file is removed only while it is still the one StatsDirect created.
    /// FullEngine/WorkbookIO.cs, CopyToNewFile, does the same for workbooks.
    private static func copyToNewFile(_ staged: URL, _ destination: URL, mode: mode_t, early: acl_t?, acl: acl_t?) throws {
        // The staged copy is StatsDirect's own: its list is removed and its mode reset so that it can be read.
        if let empty = emptyList() { acl_set_file(staged.path, ACL_TYPE_EXTENDED, empty); acl_free(UnsafeMutableRawPointer(empty)) }
        guard setMode(staged.path, 0o600) || refusedByDrive else { throw posix() }
        let source = Darwin.open(staged.path, O_RDONLY | O_CLOEXEC)
        guard source >= 0 else { throw posix() }
        defer { Darwin.close(source) }
        let target = Darwin.open(destination.path, O_WRONLY | O_CREAT | O_EXCL | O_CLOEXEC, 0o600)
        guard target >= 0 else { throw errno == EEXIST ? appeared(destination) : notAllowed(destination) }
        do {
            testPause("created")
            // Where the drive does not let you change permissions, the new file has what its folder gives it (install).
            var copyList = true
            if let early, !setList(target, early) {
                guard refusedByDrive else { throw refusal(destination) }
                copyList = false
            }
            let size = 1 << 20, buffer = UnsafeMutableRawPointer.allocate(byteCount: size, alignment: 16)
            defer { buffer.deallocate() }
            while true {
                let count = Darwin.read(source, buffer, size)
                if count == 0 { break }
                if count < 0 { if errno == EINTR { continue }; throw posix() }
                var done = 0
                while done < count {
                    let wrote = Darwin.write(target, buffer + done, count - done)
                    if wrote < 0 { if errno == EINTR { continue }; throw writeFailed(destination) }
                    done += wrote
                }
            }
            guard fsync(target) == 0 else { throw writeFailed(destination) }
            guard names(destination, target) else { throw replacedMeanwhile(destination) }
            // On such a drive the file stays readable and writable by its owner only.
            guard setMode(target, mode) || refusedByDrive else { throw posix() }
            if copyList, let acl, !setList(target, acl) { throw refusal(destination) }
        } catch {
            if names(destination, target) { unlink(destination.path) }
            Darwin.close(target)
            throw error
        }
        guard Darwin.close(target) == 0 else { throw writeFailed(destination) }
    }

    /// Whether `destination` still names the open file `descriptor`: the same device and file number, both read now, as an exFAT
    /// or FAT drive numbers a file anew once its first bytes are written.
    private static func names(_ destination: URL, _ descriptor: Int32) -> Bool {
        var open = stat(), now = stat()
        return fstat(descriptor, &open) == 0 && lstat(destination.path, &now) == 0 && now.st_dev == open.st_dev && now.st_ino == open.st_ino
    }

    /// Tests only (Tests/test_data_files.py): when STATSDIRECT_SAVE_PAUSE names a folder, a save makes the file `point` there and
    /// waits, for up to a minute, for `point`.go, so that a second save can run at that moment. FullEngine/WorkbookIO.cs,
    /// TestPause, does the same.
    fileprivate static func testPause(_ point: String) {
        guard let folder = ProcessInfo.processInfo.environment["STATSDIRECT_SAVE_PAUSE"], !folder.isEmpty else { return }
        let marker = (folder as NSString).appendingPathComponent(point)
        FileManager.default.createFile(atPath: marker, contents: nil)
        var waited = 0
        while !FileManager.default.fileExists(atPath: marker + ".go") && waited < 3000 { usleep(20_000); waited += 1 }
    }

    /// Deleting the file and changing its list: the rights a deny entry must not take away until the file is in place.
    private static let moveRights = acl_permset_mask_t(ACL_DELETE.rawValue | ACL_WRITE_SECURITY.rawValue)
    private static func denies(_ entry: acl_entry_t) -> Bool {
        var tag = acl_tag_t(rawValue: 0)
        return acl_get_tag_type(entry, &tag) == 0 && tag == ACL_EXTENDED_DENY
    }
    /// A deny entry that denies nothing but the move rights, so is left out until the file is in place.
    private static func onlyBlocksMove(_ entry: acl_entry_t) -> Bool {
        var mask: acl_permset_mask_t = 0
        return denies(entry) && acl_get_permset_mask_np(entry, &mask) == 0 && mask & ~moveRights == 0
    }
    /// A deny entry's copy without the move rights; any other entry unchanged.
    private static func withoutMoveRights(_ entry: acl_entry_t) -> Bool {
        var mask: acl_permset_mask_t = 0
        guard denies(entry) else { return true }
        return acl_get_permset_mask_np(entry, &mask) == 0 && acl_set_permset_mask_np(entry, mask & ~moveRights) == 0
    }
    /// Tests only (Tests/test_data_files.py and Tests/test_excel_edges.py): when STATSDIRECT_TEST_FIXED_PERMISSIONS is 1, every change
    /// of a mode or an access list is refused, as on a shared drive that lets you change files but not who may open them, which
    /// cannot be made on this Mac without a server. FullEngine/WorkbookIO.cs, FixedPermissions, does the same.
    private static let fixedPermissions = ProcessInfo.processInfo.environment["STATSDIRECT_TEST_FIXED_PERMISSIONS"] == "1"
    private static func setMode(_ path: String, _ mode: mode_t) -> Bool {
        if fixedPermissions { errno = EPERM; return false }
        return chmod(path, mode) == 0
    }
    private static func setMode(_ descriptor: Int32, _ mode: mode_t) -> Bool {
        if fixedPermissions { errno = EPERM; return false }
        return fchmod(descriptor, mode) == 0
    }
    private static func setList(_ path: String, _ list: acl_t) -> Bool {
        if fixedPermissions { errno = EPERM; return false }
        return acl_set_file(path, ACL_TYPE_EXTENDED, list) == 0
    }
    private static func setList(_ descriptor: Int32, _ list: acl_t) -> Bool {
        if fixedPermissions { errno = EPERM; return false }
        return acl_set_fd_np(descriptor, list, ACL_TYPE_EXTENDED) == 0
    }
    /// Whether the change just refused was refused by the drive, as by a shared drive that lets you change files but not who may
    /// open them.
    private static var refusedByDrive: Bool { errno == EPERM || errno == EACCES }
    /// Whether a file's list needs no copying to a new version made in its folder (Windows 5.4.8, DocumentWrite.RulesSettled): the
    /// drive keeps none, or the file has none of its own, only the entries its folder gives it.
    private static func settled(_ list: acl_t?) -> Bool {
        guard let list else { return true }
        var flags: acl_flagset_t?
        guard acl_get_flagset_np(UnsafeMutableRawPointer(list), &flags) == 0, acl_get_flag_np(flags, ACL_FLAG_NO_INHERIT) != 1 else { return false }
        var which = ACL_FIRST_ENTRY.rawValue, entry: acl_entry_t?
        while acl_get_entry(list, which, &entry) == 0, let current = entry {
            which = ACL_NEXT_ENTRY.rawValue
            if !flag(current, ACL_ENTRY_INHERITED) { return false }
        }
        return true
    }
    private static func requiredList(at destination: URL, replacing: Bool) throws -> acl_t? {
        let acl: acl_t?
        if replacing {
            acl = acl_get_file(destination.path, ACL_TYPE_EXTENDED)
            if acl == nil && errno != ENOENT && errno != ENOTSUP { throw refusal(destination) }
        } else {
            acl = try entries(of: destination.deletingLastPathComponent(), for: destination, where: { flag($0, ACL_ENTRY_FILE_INHERIT) }) { entry in
                var flags: acl_flagset_t?
                guard acl_get_flagset_np(UnsafeMutableRawPointer(entry), &flags) == 0 else { return false }
                for flag in [ACL_ENTRY_FILE_INHERIT, ACL_ENTRY_DIRECTORY_INHERIT, ACL_ENTRY_LIMIT_INHERIT, ACL_ENTRY_ONLY_INHERIT] { acl_delete_flag_np(flags, flag) }
                acl_add_flag_np(flags, ACL_ENTRY_INHERITED)
                return acl_set_flagset_np(UnsafeMutableRawPointer(entry), flags) == 0
            }
        }
        return acl
    }

    // File inheritance need not pass through an intermediate directory, and a moved file may still carry
    // its previous folder's inherited entries. Compare the complete ordered permissions, including flags.
    private static func matchesList(_ file: URL, _ expected: acl_t?, _ destination: URL) throws -> Bool {
        guard let found = acl_get_file(file.path, ACL_TYPE_EXTENDED) else {
            guard errno == ENOENT || errno == ENOTSUP else { throw refusal(destination) }
            return expected == nil
        }
        defer { acl_free(UnsafeMutableRawPointer(found)) }
        guard let expected else { return false }
        func encoded(_ list: acl_t) throws -> Data {
            let size = acl_size(list)
            guard size > 0 else { throw refusal(destination) }
            var data = Data(count: size)
            let copied = data.withUnsafeMutableBytes { acl_copy_ext($0.baseAddress, list, size) }
            guard copied == size else { throw refusal(destination) }
            return data
        }
        return try encoded(found) == encoded(expected)
    }

    // A server may refuse permission changes. Check what an empty file actually receives before any
    // report or worksheet bytes are staged, including when a restricted file would fail at install.
    private static func verifyStaging(_ folder: URL, _ destination: URL, _ chosen: ChosenName) throws {
        var old = stat()
        let replacing = stat(destination.path, &old) == 0
        if replacing { guard chosen.taken else { throw appeared(destination) } }
        else if errno != ENOENT { throw posix() }
        let list = try requiredList(at: destination, replacing: replacing)
        defer { if let list { acl_free(UnsafeMutableRawPointer(list)) } }
        guard !replacing || settled(list) else { throw rulesLost(destination) }
        let probe = folder.appendingPathComponent("permissions.tmp")
        let fd = Darwin.open(probe.path, O_WRONLY | O_CREAT | O_EXCL | O_CLOEXEC, 0o666)
        guard fd >= 0 else { throw posix() }
        defer { Darwin.close(fd); unlink(probe.path) }
        var created = stat()
        guard fstat(fd, &created) == 0 else { throw posix() }
        if replacing {
            guard created.st_mode & ~old.st_mode & 0o777 == 0,
                  created.st_mode & 0o070 == 0 || created.st_gid == old.st_gid else { throw rulesLost(destination) }
        }
        guard try matchesList(probe, list, destination) else { throw rulesLost(destination, replacing) }
    }
    private static func flag(_ entry: acl_entry_t, _ flag: acl_flag_t) -> Bool {
        var flags: acl_flagset_t?
        return acl_get_flagset_np(UnsafeMutableRawPointer(entry), &flags) == 0 && acl_get_flag_np(flags, flag) == 1
    }
    private static func emptyList() -> acl_t? { acl_init(0) }
    /// The entries of a folder's list that pass `keep`, each adjusted, as the list a new file in it inherits (nil when none).
    private static func entries(of folder: URL, for destination: URL, where keep: (acl_entry_t) -> Bool, adjust: (acl_entry_t) -> Bool) throws -> acl_t? {
        guard let parent = acl_get_file(folder.path, ACL_TYPE_EXTENDED) else {
            if errno == ENOENT || errno == ENOTSUP { return nil }
            throw refusal(destination)
        }
        defer { acl_free(UnsafeMutableRawPointer(parent)) }
        return try entries(of: parent, for: destination, where: keep, adjust: adjust)
    }
    /// The entries of `list` that pass `keep`, each copy adjusted by `adjust` (false when it could not be), as a new list (nil when none).
    private static func entries(of list: acl_t, for destination: URL, where keep: (acl_entry_t) -> Bool, adjust: (acl_entry_t) -> Bool) throws -> acl_t? {
        guard var result = acl_init(0) else { throw posix() }
        var count = 0, which = ACL_FIRST_ENTRY.rawValue, entry: acl_entry_t?
        do {
            while acl_get_entry(list, which, &entry) == 0, let source = entry {
                which = ACL_NEXT_ENTRY.rawValue
                guard keep(source) else { continue }
                var copy: acl_entry_t?, grown: acl_t? = result
                guard acl_create_entry(&grown, &copy) == 0, let grown, let copy, acl_copy_entry(copy, source) == 0 else { throw refusal(destination) }
                result = grown
                guard adjust(copy) else { throw refusal(destination) }
                count += 1
            }
        } catch { acl_free(UnsafeMutableRawPointer(result)); throw error }
        if count == 0 { acl_free(UnsafeMutableRawPointer(result)); return nil }
        return result
    }

    private static func posix() -> NSError { NSError(domain: NSPOSIXErrorDomain, code: Int(errno)) }
    private static func notAllowed(_ destination: URL) -> NSError {
        NSError(domain: NSPOSIXErrorDomain, code: Int(errno), userInfo: [NSLocalizedDescriptionKey:
            "StatsDirect could not save \(destination.lastPathComponent): the access settings of the file or its folder do not allow it to be replaced or added. Any existing file is unchanged. Save it under a new name or in another folder."])
    }
    // The two refusals in Windows' words (StatsDirectUI/UI/DocumentWrite.cs, ChosenName).
    fileprivate static func appeared(_ destination: URL) -> NSError {
        NSError(domain: NSPOSIXErrorDomain, code: Int(EEXIST), userInfo: [NSLocalizedDescriptionKey:
            "StatsDirect has not saved \(destination.lastPathComponent), because a file with that name appeared while it was being saved. That file is unchanged. Save again to replace it, or use another name."])
    }
    fileprivate static func changed(_ destination: URL) -> NSError {
        NSError(domain: "StatsDirect.FileReplacement", code: 4, userInfo: [NSLocalizedDescriptionKey:
            "StatsDirect has not saved \(destination.lastPathComponent), because that file changed while it was being saved. The changed file is kept. Save again to replace it, or use another name."])
    }
    fileprivate static func replacedMeanwhile(_ destination: URL) -> NSError {
        NSError(domain: "StatsDirect.FileReplacement", code: 3, userInfo: [NSLocalizedDescriptionKey:
            "StatsDirect could not save \(destination.lastPathComponent): another program replaced or removed the file while it was being saved, and what is there now was left unchanged. Save again, or save under a new name."])
    }
    private static func writeFailed(_ destination: URL) -> NSError {
        let code = errno, reason = String(cString: strerror(code))
        return NSError(domain: NSPOSIXErrorDomain, code: Int(code), userInfo: [NSLocalizedDescriptionKey:
            "StatsDirect could not save \(destination.lastPathComponent): \(reason.prefix(1).lowercased() + reason.dropFirst())."])
    }
    /// Windows' words (StatsDirectUI/UI/DocumentWrite.cs, DocumentNotReplaceableException.RulesLost), for a Mac's drive. Windows
    /// never refuses a new file there; the Mac can, when its staging folder would not pass the folder's permissions on.
    private static func rulesLost(_ destination: URL, _ replacing: Bool = true) -> NSError {
        NSError(domain: "StatsDirect.FileReplacement", code: 5, userInfo: [NSLocalizedDescriptionKey: replacing
            ? "StatsDirect cannot save over \(destination.lastPathComponent), because the drive does not let you give the new version that file's own permissions. The file is unchanged. Use Save As to save under another name or in another folder."
            : "StatsDirect cannot save \(destination.lastPathComponent) here, because the drive does not let it give a new file this folder's permissions. Nothing was saved. Use Save As to save in another folder."])
    }
    private static func lockBusy() -> NSError {
        NSError(domain: "StatsDirect.FileReplacement", code: 6, userInfo: [NSLocalizedDescriptionKey:
            "Another save in the same folder has not finished, so nothing was replaced. Try again in a moment."])
    }
    private static func lockUnavailable() -> NSError {
        NSError(domain: "StatsDirect.FileReplacement", code: 7, userInfo: [NSLocalizedDescriptionKey:
            "StatsDirect could not lock the folder it saves in, so nothing there was replaced."])
    }
    /// What a save locks its folder with: the folder itself where the drive can lock a folder, as this Mac's disks can. An SMB
    /// share cannot (smbfs answers EISDIR for any folder: SMBClient, smbfs_vnop_advlock), so there a file on this Mac named for
    /// the folder is locked instead, which every copy of StatsDirect here takes in the same way: the reach of Windows' lock, which
    /// is per computer (DocumentWrite.cs, Local\StatsDirect-Save-). The engine's LockSaveFolder names the same file. Returns a
    /// descriptor to lock, not yet locked, or -1. STATSDIRECT_TEST_NO_FOLDER_LOCKS (tests) makes every folder one that cannot be locked.
    static func folderLock(_ folder: URL) -> Int32 {
        if ProcessInfo.processInfo.environment["STATSDIRECT_TEST_NO_FOLDER_LOCKS"] != "1" {
            let descriptor = open(folder.path, O_SEARCH | O_CLOEXEC)
            guard descriptor >= 0 else { return -1 }
            if flock(descriptor, LOCK_SH | LOCK_NB) == 0 { flock(descriptor, LOCK_UN); return descriptor }
            if errno == EWOULDBLOCK || errno == EINTR { return descriptor }
            close(descriptor)
        }
        var info = stat()
        guard stat(folder.path, &info) == 0 else { return -1 }
        // A second launch can have a different TMPDIR. Use one local name per user and folder,
        // and only lock a private regular file owned by this user, never a link or device.
        let user = geteuid()
        let path = "/private/tmp/StatsDirect-folder-\(user)-\(info.st_dev)-\(info.st_ino).lock"
        let fd = open(path, O_RDWR | O_CREAT | O_CLOEXEC | O_NOFOLLOW | O_NONBLOCK, 0o600)
        guard fd >= 0 else { return -1 }
        var lock = stat()
        guard fstat(fd, &lock) == 0, lock.st_uid == user, lock.st_nlink == 1,
              lock.st_mode & S_IFMT == S_IFREG, lock.st_mode & 0o077 == 0 else { close(fd); return -1 }
        return fd
    }
    private static func refusal(_ destination: URL) -> NSError {
        NSError(domain: "StatsDirect.FileReplacement", code: 1, userInfo: [NSLocalizedDescriptionKey:
            "StatsDirect could not keep the access settings of \(destination.lastPathComponent), so the file was not saved. Save it under a new name, or ask the folder's owner about its access settings."])
    }
}

/// What was at a name as it was chosen for a save: nothing, or the version of a file that the user agreed to replace in the save
/// panel (Windows 5.4.8: StatsDirectUI/UI/DocumentWrite.cs, ChosenName). The save puts its own file there only while that is still
/// so. A name that was free is only ever added (pull request 77's second review); a file that has changed since is kept, the save
/// is refused and the document stays unsaved; a file deleted meanwhile leaves a free name. It is looked at as the save panel
/// closes, before the bytes are produced, and checked again just before the file is replaced.
///
/// A version is the file's contents, as a sync client can keep a file's time and size, so a file whose time alone has changed is
/// still replaced. Its size and modification time stand in for the contents for a file over 8 MB, as reading it twice could hold
/// up a save to a slow share; for one that is only in iCloud, as reading it would download it, or fail offline; and for one that
/// cannot be read. FullEngine/WorkbookIO.cs, ChosenName, does the same for workbooks, from what the app sends (`engineRequest`).
struct ChosenName: Sendable {
    struct Stamp: Equatable, Sendable {
        let size: Int64, seconds: Int64, nanoseconds: Int64
        init(_ info: stat) {
            size = Int64(info.st_size); seconds = Int64(info.st_mtimespec.tv_sec); nanoseconds = Int64(info.st_mtimespec.tv_nsec)
        }
    }
    static let readInFull: Int64 = 8 << 20
    /// SF_DATALESS: the file's contents are only in the cloud.
    private static let dataless: UInt32 = 0x4000_0000
    /// What was there: nil when the name was free.
    let stamp: Stamp?
    /// The SHA-256 of its contents; nil when they were not read.
    let digest: Data?
    /// A document's own file, which the document's own check has just looked at (a report's Save): any version is replaced.
    let ownFile: Bool

    /// Looks at `destination` now, as its name is chosen.
    init(_ destination: URL) {
        var info = stat()
        if stat(destination.path, &info) == 0 {
            let found = Stamp(info)
            let readable = found.size <= Self.readInFull && info.st_flags & Self.dataless == 0
            stamp = found
            digest = readable ? Self.contents(of: destination) : nil
        } else {
            stamp = nil; digest = nil
        }
        ownFile = false
        FileReplacement.testPause("accepted")
    }
    private init(stamp: Stamp?, digest: Data?, ownFile: Bool) {
        self.stamp = stamp; self.digest = digest; self.ownFile = ownFile
    }
    /// A name that was free.
    static let free = ChosenName(stamp: nil, digest: nil, ownFile: false)
    /// A document's own file, as the document's own check allows it to be replaced.
    static let own = ChosenName(stamp: nil, digest: nil, ownFile: true)

    /// Whether a file was there to be replaced.
    var taken: Bool { ownFile || stamp != nil }

    /// What was there, for the engine's workbook writer ("chosen"); nil when the name was free or for a document's own file.
    var engineRequest: [String: Any]? {
        guard let stamp else { return nil }
        var request: [String: Any] = ["size": stamp.size, "seconds": stamp.seconds, "nanoseconds": stamp.nanoseconds]
        if let digest { request["sha256"] = digest.map { String(format: "%02x", $0) }.joined() } else { request["sha256"] = NSNull() }
        return request
    }

    /// Just before the file at `destination` is replaced: throws unless it is still the version chosen.
    func confirm(_ destination: URL) throws {
        if ownFile { return }
        var info = stat()
        guard stat(destination.path, &info) == 0 else { throw FileReplacement.replacedMeanwhile(destination) }
        guard let stamp else { throw FileReplacement.appeared(destination) }
        let unchanged: Bool
        if let digest { unchanged = Self.contents(of: destination) == digest } else { unchanged = Stamp(info) == stamp }
        guard unchanged else { throw FileReplacement.changed(destination) }
    }

    /// The SHA-256 of a file's contents, or nil when it cannot be read.
    static func contents(of file: URL) -> Data? {
        guard let handle = try? FileHandle(forReadingFrom: file) else { return nil }
        defer { try? handle.close() }
        var hasher = SHA256()
        do {
            while let chunk = try handle.read(upToCount: 1 << 20), !chunk.isEmpty { hasher.update(data: chunk) }
        } catch { return nil }
        return Data(hasher.finalize())
    }
}
