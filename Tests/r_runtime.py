"""Shared discovery for optional R comparison tests, independent of installation layout."""
import os,shutil,stat
from pathlib import Path

# Reliability audit T1: the tests' R folder and package library are in the build area (Scripts/test-r-folders.sh), never StatsDirect's
# own folder in this account's Application Support.
ROOT = Path(__file__).resolve().parents[1]
ACCOUNT_R_FOLDER = Path('~/Library/Application Support/StatsDirect Viewer').expanduser()
def _identity(path):
    try:
        info = os.stat(path)
    except OSError:
        return None
    return (info.st_dev, info.st_ino) if stat.S_ISDIR(info.st_mode) else None
def _reaches_account(path):
    """Whether the path leads into StatsDirect's own R folder or its R Library: compared by identity where they exist (another
    spelling on a disk that ignores case, or a link, is the same folder) and by name in any case."""
    protected = [ACCOUNT_R_FOLDER, ACCOUNT_R_FOLDER / 'R Library']
    ids = {i for i in map(_identity, protected) if i}
    names = [str(p.resolve()).casefold() + os.sep for p in protected]
    resolved = Path(path).resolve()
    ancestor = resolved
    while not ancestor.is_dir() and ancestor != ancestor.parent:
        ancestor = ancestor.parent
    return any((str(resolved).casefold() + os.sep).startswith(n) for n in names) or any(_identity(a) in ids for a in [ancestor, *ancestor.parents])
def outside_account_r_folder(path):
    """The path, unless it leads into StatsDirect's own R folder or its R Library, which a test never uses."""
    if _reaches_account(path):
        raise SystemExit("A test may not use StatsDirect's own R folder (%s). Set STATSDIRECT_R_FOLDER to a folder of its own." % path)
    return Path(path)
def own_r_library(path):
    """A package library the tests may use: outside StatsDirect's own R folder, with no link anywhere inside it (a package cached by
    an earlier run, say) that leads there. Links are looked at, not followed."""
    library = outside_account_r_folder(path)
    for folder, folders, files in os.walk(library):
        for name in folders + files:
            entry = Path(folder) / name
            if entry.is_symlink() and _reaches_account(entry):
                raise SystemExit("The tests' R library holds %s, a link into StatsDirect's own R folder. Remove it, or set STATSDIRECT_R_FOLDER to a folder of its own." % entry)
    return library
def test_r_folder():
    """The tests' R folder: STATSDIRECT_R_FOLDER, or the one in the build area."""
    return outside_account_r_folder(os.environ.get('STATSDIRECT_R_FOLDER') or ROOT / '.build' / 'R data folder')
def test_r_library():
    """The tests' package library, an explicit cache kept in their R folder."""
    library = outside_account_r_folder(test_r_folder() / 'R Library')
    library.mkdir(parents=True, exist_ok=True)
    return own_r_library(library)

def rscript():
    candidates=[os.environ.get('RSCRIPT'),shutil.which('Rscript'),'/Library/Frameworks/R.framework/Resources/bin/Rscript','/opt/homebrew/bin/Rscript','/usr/local/bin/Rscript']
    for candidate in candidates:
        if candidate and Path(candidate).is_file() and os.access(candidate,os.X_OK): return candidate
    raise SystemExit('R comparison tests need Rscript. Install R, add it to PATH, or set RSCRIPT. Building the application does not require R.')
