"""What the Mac takes from Windows for Propensity Scores and Regression is Windows' own text, from the engine revision that is pinned:
the guide's page, byte for byte, and the part of the record's code that is not about reading a worksheet."""
import hashlib
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
WINDOWS = ROOT / 'FullEngine/Upstream/StatsDirectUI'

page = [name for name in ('index.html', 'style.css', 'engine.js', 'app.js')]
pinned = [path for path in WINDOWS.rglob('app.js') if path.parent.name == 'Propensity']
assert len(pinned) == 1, pinned
for name in page:
    ours, theirs = (ROOT / 'Content/Propensity' / name).read_bytes(), (pinned[0].parent / name).read_bytes()
    assert ours == theirs, name + ' differs from the pinned Windows page'
assert sorted(p.name for p in (ROOT / 'Content/Propensity').iterdir()) == sorted(page)
print('PASS: the page of the guide is the pinned Windows page, byte for byte (' +
      ', '.join(name + ' ' + hashlib.sha256((ROOT / 'Content/Propensity' / name).read_bytes()).hexdigest()[:12] for name in page) + ')')

ours = (ROOT / 'FullEngine/PropensityRecord.cs').read_text(encoding='utf-8-sig')
theirs = (WINDOWS / 'Propensity/PropensityRecord.cs').read_text(encoding='utf-8-sig').replace('\r\n', '\n')
shared = re.search(r"    // Windows' text starts\n(.*?)    // Windows' text ends\n", ours, re.S)
assert shared and len(shared.group(1)) > 4000, 'the marks around the shared text are missing'
assert shared.group(1) in theirs, 'the shared part of PropensityRecord.cs differs from the pinned Windows source'
for name in ('Create', 'Read'):
    assert re.search(r'internal static \S+ ' + name + r'\(', theirs) and re.search(r'internal static \S+ ' + name + r'\(', ours), name
print("PASS: the design's rules and the record's names are Windows' text from the pinned source")
