"""How a save places a new file on a drive (pull request 77's second review), asked of the drive itself.

A new file is moved into place with renamex_np(RENAME_EXCL), which only ever adds a file. A drive that reports it cannot move
that way (ENOTSUP or EINVAL) has the new file created with O_EXCL and written in place instead (Sources/FileReplacement.swift,
copyToNewFile; FullEngine/WorkbookIO.cs, CopyToNewFile). Which way an exFAT or FAT drive goes depends on the macOS version:
macOS 27 cannot move exclusively on either, while the hosted runner's macOS can on FAT. So the tests ask each drive."""
import ctypes, errno, os
from pathlib import Path

_libc = ctypes.CDLL('/usr/lib/libSystem.B.dylib', use_errno=True)
_libc.renamex_np.argtypes = (ctypes.c_char_p, ctypes.c_char_p, ctypes.c_uint)
_libc.renamex_np.restype = ctypes.c_int
RENAME_EXCL = 0x00000004   # <stdio.h>

def _move(source, target):
    ctypes.set_errno(0)
    result = _libc.renamex_np(os.fsencode(source), os.fsencode(target), RENAME_EXCL)
    return result, ctypes.get_errno()

def exclusive_move(folder):
    """True if the drive holding `folder` moves a file to a free name and refuses (EEXIST) to move one onto a taken name; False
    if it reports that it cannot move exclusively (ENOTSUP or EINVAL). Anything else, above all a move that replaced a file,
    fails the test."""
    folder = Path(folder); a, b, c = folder/'probe-a', folder/'probe-b', folder/'probe-c'
    try:
        a.write_bytes(b'a'); b.write_bytes(b'b')
        taken, taken_error = _move(a, b)
        assert taken != 0 and a.read_bytes() == b'a' and b.read_bytes() == b'b', (str(folder), 'an exclusive move replaced a file')
        free, free_error = _move(a, c)
        if free == 0:
            assert taken_error == errno.EEXIST and c.read_bytes() == b'a' and not a.exists(), (str(folder), os.strerror(taken_error))
            return True
        assert free_error in (errno.ENOTSUP, errno.EINVAL) and taken_error in (errno.ENOTSUP, errno.EINVAL, errno.EEXIST), \
            (str(folder), os.strerror(free_error), os.strerror(taken_error))
        return False
    finally:
        for p in (a, b, c): p.unlink(missing_ok=True)

def small_image(mount, limit=32 * 1024 * 1024):
    """`mount` is a separate volume of at most `limit` bytes (the small disk image just attached there), so that filling it
    cannot fill this Mac's own disk."""
    mount = Path(mount); space = os.statvfs(mount); total = space.f_blocks * space.f_frsize
    assert os.path.ismount(mount) and os.stat(mount).st_dev != os.stat(mount.parent).st_dev and 0 < total <= limit, \
        (str(mount), os.path.ismount(mount), total)
