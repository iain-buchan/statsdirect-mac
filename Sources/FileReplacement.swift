import Foundation

/// Saving a data file in place of another, or as a new one, without widening who can read it (reliability audit R5).
///
/// The bytes are written in a private folder beside the destination: mode 0700, with any access-control list it inherited
/// removed, as a Mac folder can inherit one that grants access whatever its mode. No one else can open the file while it is
/// written, and the move into place is atomic. Before the move the new file is given the access the old one had: the more
/// restrictive of the written mode and the old one, the old file's access-control list (the entries it inherited included,
/// still marked inherited), and its group when that group's mode bits grant anything. A new file is given what a file created
/// in its folder inherits, worked out from the folder's own list. Whether a save may replace a file is settled when its name is
/// accepted (isTaken, as the save panel closes), not once its bytes are produced: a name that was free then is only ever added,
/// exclusively, so a file saved there while the bytes are produced or moved is never replaced (pull request 77's second review).
/// Nothing is created at the destination before the move, except on a drive without an exclusive move, such as the exFAT or FAT
/// drive of a USB stick or memory card, where a new file is created exclusively and written in place (copyToNewFile). When the access cannot be given, or the move is not allowed (a
/// file whose list denies deleting it cannot be replaced), nothing is replaced: the old file keeps its bytes and its access,
/// the staged copy is deleted after the list it was given is removed, and the error says so. The engine's workbook writer
/// applies the same rule (FullEngine/WorkbookIO.cs, InstallWorkbook).
enum FileReplacement {
    /// A new private folder beside `destination`; the caller removes it.
    static func stagingFolder(beside destination: URL) throws -> URL {
        let folder = destination.deletingLastPathComponent().appendingPathComponent(".statsdirect-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false)
        do { try makePrivate(folder) } catch { try? FileManager.default.removeItem(at: folder); throw error }
        return folder
    }

    /// An empty folder only its owner can use: mode 0700, with any access-control list it inherited removed
    /// (FullEngine/WorkbookIO.cs, RemoveStagingAcl).
    static func makePrivate(_ folder: URL) throws {
        guard chmod(folder.path, 0o700) == 0 else { throw posix() }
        guard let acl = acl_init(0) else { throw posix() }
        defer { acl_free(UnsafeMutableRawPointer(acl)) }
        if acl_set_file(folder.path, ACL_TYPE_EXTENDED, acl) != 0 && errno != ENOTSUP {
            throw NSError(domain: NSPOSIXErrorDomain, code: Int(errno), userInfo: [NSLocalizedDescriptionKey: "The folder for saving the file could not be made private."])
        }
    }

    /// Whether a file has the name `destination` as that name is accepted: asked as the save panel closes, before the bytes are
    /// produced, and passed on as `replacing`. Only a name the user accepted as a replacement is ever replaced.
    static func isTaken(_ destination: URL) -> Bool {
        var existing = stat()
        let taken = lstat(destination.path, &existing) == 0
        testPause("accepted")
        return taken
    }

    /// Writes `data` as the file at `destination` in this way; `replacing` is isTaken(destination) as the name was accepted.
    static func write(_ data: Data, to destination: URL, replacing: Bool) throws {
        let folder = try stagingFolder(beside: destination)
        defer { try? FileManager.default.removeItem(at: folder) }
        let staged = folder.appendingPathComponent("file.tmp")
        try data.write(to: staged)
        try install(staged, at: destination, replacing: replacing)
    }

    /// Moves `staged`, a file in a folder from stagingFolder(beside:), to `destination`, giving it the access described above.
    /// `accepted` is isTaken(destination) as the name was accepted: when it is false, a file found there now is never replaced.
    static func install(_ staged: URL, at destination: URL, replacing accepted: Bool) throws {
        var written = stat(), old = stat()
        guard stat(staged.path, &written) == 0 else { throw posix() }
        var mode = written.st_mode & 0o777
        let replacing: Bool
        if stat(destination.path, &old) == 0 {
            guard accepted else { throw appeared(destination) }
            replacing = true; mode &= old.st_mode & 0o777
        } else if errno == ENOENT { replacing = false }
        else { throw posix() }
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
        defer { if let acl { acl_free(UnsafeMutableRawPointer(acl)) } }
        // Denying deletion would stop the file being moved, and denying changes to the list would stop the list being completed:
        // those two rights are left out of every deny entry until the file is in place. Everything else every entry denies or
        // grants, reading and writing included, is on the file before it is moved, also when one entry denies reading and
        // deletion together, so the file never stands at the destination with less protection than it should have.
        let early = try acl.flatMap { try entries(of: $0, for: destination, where: { !onlyBlocksMove($0) }, adjust: withoutMoveRights) }
        defer { if let early { acl_free(UnsafeMutableRawPointer(early)) } }
        do {
            if replacing && old.st_gid != written.st_gid && chown(staged.path, uid_t.max, old.st_gid) != 0 && mode & 0o070 != 0 { throw refusal(destination) }
            guard chmod(staged.path, mode) == 0 else { throw posix() }
            if let early, acl_set_file(staged.path, ACL_TYPE_EXTENDED, early) != 0 { throw refusal(destination) }
            if replacing {
                guard rename(staged.path, destination.path) == 0 else { throw notAllowed(destination) }
            } else {
                testPause("placing")
                if renamex_np(staged.path, destination.path, UInt32(RENAME_EXCL)) != 0 {
                    if errno == EEXIST { throw appeared(destination) }
                    guard errno == ENOTSUP || errno == EINVAL else { throw notAllowed(destination) }
                    try copyToNewFile(staged, destination, mode: mode, early: early, acl: acl)
                    return
                }
            }
        } catch {
            // The staged copy is StatsDirect's own: any list it was given is removed so that it and its folder can be deleted.
            if let empty = emptyList() { acl_set_file(staged.path, ACL_TYPE_EXTENDED, empty); acl_free(UnsafeMutableRawPointer(empty)) }
            throw error
        }
        if let acl, acl_set_file(destination.path, ACL_TYPE_EXTENDED, acl) != 0 {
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
        guard chmod(staged.path, 0o600) == 0 else { throw posix() }
        let source = Darwin.open(staged.path, O_RDONLY | O_CLOEXEC)
        guard source >= 0 else { throw posix() }
        defer { Darwin.close(source) }
        let target = Darwin.open(destination.path, O_WRONLY | O_CREAT | O_EXCL | O_CLOEXEC, 0o600)
        guard target >= 0 else { throw errno == EEXIST ? appeared(destination) : notAllowed(destination) }
        do {
            testPause("created")
            if let early, acl_set_fd_np(target, early, ACL_TYPE_EXTENDED) != 0 { throw refusal(destination) }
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
            guard fchmod(target, mode) == 0 else { throw posix() }
            if let acl, acl_set_fd_np(target, acl, ACL_TYPE_EXTENDED) != 0 { throw refusal(destination) }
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
    private static func testPause(_ point: String) {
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
    private static func appeared(_ destination: URL) -> NSError {
        NSError(domain: NSPOSIXErrorDomain, code: Int(EEXIST), userInfo: [NSLocalizedDescriptionKey:
            "StatsDirect did not save \(destination.lastPathComponent): a file with that name appeared while it was being saved, and that file was left unchanged. Save again to replace it, or save under a new name."])
    }
    private static func replacedMeanwhile(_ destination: URL) -> NSError {
        NSError(domain: "StatsDirect.FileReplacement", code: 3, userInfo: [NSLocalizedDescriptionKey:
            "StatsDirect could not save \(destination.lastPathComponent): another program replaced or removed the file while it was being saved, and what is there now was left unchanged. Save again, or save under a new name."])
    }
    private static func writeFailed(_ destination: URL) -> NSError {
        let code = errno, reason = String(cString: strerror(code))
        return NSError(domain: NSPOSIXErrorDomain, code: Int(code), userInfo: [NSLocalizedDescriptionKey:
            "StatsDirect could not save \(destination.lastPathComponent): \(reason.prefix(1).lowercased() + reason.dropFirst())."])
    }
    private static func refusal(_ destination: URL) -> NSError {
        NSError(domain: "StatsDirect.FileReplacement", code: 1, userInfo: [NSLocalizedDescriptionKey:
            "StatsDirect could not keep the access settings of \(destination.lastPathComponent), so the file was not saved. Save it under a new name, or ask the folder's owner about its access settings."])
    }
}
