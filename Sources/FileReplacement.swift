import Foundation

/// Saving a data file in place of another, or as a new one, without widening who can read it (reliability audit R5).
///
/// The bytes are written in a private folder beside the destination: mode 0700, with any access-control list it inherited
/// removed, as a Mac folder can inherit one that grants access whatever its mode. No one else can open the file while it is
/// written, and the move into place is atomic. Before the move the new file is given the access the old one had: the more
/// restrictive of the written mode and the old one, the old file's access-control list (the entries it inherited included,
/// still marked inherited), and its group when that group's mode bits grant anything. A new file is given what a file created
/// in its folder inherits, worked out from the folder's own list, and the move never replaces a file that appeared meanwhile
/// (on a drive without an exclusive move, such as the exFAT or FAT drive of a USB stick or memory card, the name is checked to be
/// free just before an ordinary move).
/// Nothing is created at the destination before the move. When the access cannot be given, or the move is not allowed (a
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

    /// Writes `data` as the file at `destination` in this way.
    static func write(_ data: Data, to destination: URL) throws {
        let folder = try stagingFolder(beside: destination)
        defer { try? FileManager.default.removeItem(at: folder) }
        let staged = folder.appendingPathComponent("file.tmp")
        try data.write(to: staged)
        try install(staged, at: destination)
    }

    /// Moves `staged`, a file in a folder from stagingFolder(beside:), to `destination`, giving it the access described above.
    static func install(_ staged: URL, at destination: URL) throws {
        var written = stat(), old = stat()
        guard stat(staged.path, &written) == 0 else { throw posix() }
        var mode = written.st_mode & 0o777
        let replacing: Bool
        if stat(destination.path, &old) == 0 { replacing = true; mode &= old.st_mode & 0o777 }
        else if errno == ENOENT { replacing = false }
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
            guard (replacing ? rename(staged.path, destination.path) : moveToFreeName(staged, destination)) == 0 else { throw notAllowed(destination) }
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

    /// Moves `staged` to `destination` only while no file has that name. A drive without an exclusive move, such as the exFAT or FAT
    /// drive of a USB stick or memory card, reports that it is not supported (pull request 77's review): there the name is checked
    /// to be free just before an ordinary move. FullEngine/WorkbookIO.cs, MoveToFreeName, does the same for workbooks.
    private static func moveToFreeName(_ staged: URL, _ destination: URL) -> Int32 {
        let moved = renamex_np(staged.path, destination.path, UInt32(RENAME_EXCL))
        guard moved != 0, errno == ENOTSUP || errno == EINVAL else { return moved }
        var existing = stat()
        guard lstat(destination.path, &existing) != 0, errno == ENOENT else { errno = EEXIST; return -1 }
        return rename(staged.path, destination.path)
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
    private static func refusal(_ destination: URL) -> NSError {
        NSError(domain: "StatsDirect.FileReplacement", code: 1, userInfo: [NSLocalizedDescriptionKey:
            "StatsDirect could not keep the access settings of \(destination.lastPathComponent), so the file was not saved. Save it under a new name, or ask the folder's owner about its access settings."])
    }
}
