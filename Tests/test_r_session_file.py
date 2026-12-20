"""StatsDirect R session files (.sdrsession, format version 1, shared with Windows 5.4.10) through the real engine: the
statsdirect_r_script entry's "rSession" requests (FullEngine/RSessionFile.cs).

Windows is the master of the format, and its reader's rules and words are the ones checked here. First the test files both
platforms share (tests/InteractiveRWindows/SessionFiles in the engine repository, listed in fixtures.json): the two that
open read as Windows' own checks read them, and each one a reader must refuse (sixteen at Windows 5.4.10) is refused for
its reason with nothing written. Then a session written by the engine is read back with every part as it was given; the answer's SHA-256
is the file's own; an existing file is never written over. Then the rules of reading, with files made here by Python's
zipfile so that the engine never checks its own work.

The shared files come with the pinned engine once it holds the R session feature (v5.4.10); before that they are read from
STATSDIRECT_SESSION_FIXTURES when it names a folder, and their absence is said, never passed over in silence."""
import sys, json, os, hashlib, shutil, struct, subprocess, tempfile, zipfile
from pathlib import Path
ROOT = Path(__file__).resolve().parents[1]
ENGINE_DRIVER = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / 'Tests/engine-driver'
LIBRARY = Path(os.environ.get('STATSDIRECT_TEST_ENGINE', str(ROOT / 'FullEngine/publish/StatsDirectEngine.dylib')))
NEWER = 'This R session was saved by a newer StatsDirect.'
NOT_A_SESSION = 'This file is not a StatsDirect R session.'
DAMAGED = 'This R session file is damaged and was not opened.'
def not_opened(why): return 'This R session file was not opened: ' + why + '.'
UNSAFE = not_opened('it holds an entry whose name is not one a session uses')
UPSTREAM = ROOT / 'FullEngine/Upstream'
FIXTURES = Path(os.environ.get('STATSDIRECT_SESSION_FIXTURES', str(UPSTREAM / 'tests/InteractiveRWindows/SessionFiles')))
passed = 0

def check(ok, message):
    global passed
    if not ok: raise SystemExit('FAIL: ' + message)
    passed += 1

engine = subprocess.Popen([str(ENGINE_DRIVER.resolve()), str(LIBRARY.resolve()), 'statsdirect_r_script'], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
def ask(request):
    engine.stdin.write(json.dumps({'rSession': request}) + '\n'); engine.stdin.flush()
    return json.loads(engine.stdout.readline())

work = Path(tempfile.mkdtemp(prefix='statsdirect-r-session-test-'))
try:
    # --- The test files both platforms share (Windows' own checks: tests/InteractiveRWindows/SessionFiles.cs)
    if (FIXTURES / 'fixtures.json').exists():
        words = {'newer-version': NEWER, 'not-a-session': NOT_A_SESSION, 'unsafe-name': 'name is not one a session uses', 'encrypted': 'encrypted entry',
                 'link': 'holds a link', 'same-name': 'two entries with the same name', 'entry-missing': 'is missing', 'too-large': 'longer than a session holds',
                 'chart-kind': 'chart of a kind a session never holds'}
        listed = json.loads((FIXTURES / 'fixtures.json').read_text(encoding='utf-8'))['files']
        count = 0
        for number, item in enumerate(listed):
            if item['result'] == 'opens': continue
            folder = work / ('shared-%d' % number)
            answer = ask({'read': {'file': str(FIXTURES / item['file']), 'folder': str(folder)}})
            if words[item['reason']] not in answer.get('error', '') or (folder.exists() and any(folder.iterdir())):
                raise SystemExit('FAIL: %s was not refused as %s with nothing written: %s' % (item['file'], item['reason'], json.dumps(answer)[:300]))
            count += 1
        opening = sorted(item['file'] for item in listed if item['result'] == 'opens')
        check(count >= 15 and count + 2 == len(listed) and opening == ['valid-no-variables-no-data.sdrsession', 'valid.sdrsession']
              and all((FIXTURES / item['file']).exists() for item in listed),
              'each of the %d shared test files a session reader must refuse is refused in its own words, with nothing written' % count)
        print('R session file: %d shared test files read (%d refused)' % (len(listed), count))
        folder = work / 'shared-valid'
        valid = ask({'read': {'file': str(FIXTURES / 'valid.sdrsession'), 'folder': str(folder)}})
        check('error' not in valid, 'the shared valid session opens: ' + json.dumps(valid)[:300])
        check(valid['title'] == 'valid' and valid['rVersion'] == '4.6.2' and valid['platform'] == 'windows' and valid['savedUtc'] == '2026-12-20T12:00:00Z'
              and valid['packages'] == ['splines', 'stats', 'graphics', 'grDevices', 'utils', 'datasets', 'methods', 'base']
              and valid['sha256'] == hashlib.sha256((FIXTURES / 'valid.sdrsession').read_bytes()).hexdigest(),
              'the shared valid session reads with its title, time, R version and package names, a name no package can have left out')
        check(valid['script'].startswith('# StatsDirect worksheet data: script.worksheet-data.csv\n')
              and 'file("script.worksheet-data.csv", encoding = "native.enc")' in valid['script'] and 'café' in valid['script'],
              'its Script names its worksheet data by the bare name of the entry')
        entries = valid['entries']
        check(','.join(e['type'] for e in entries) == 'input,input,output,input,output,notice,input,chart' and entries[2]['text'] == 'SESSION_X= 42 \n'
              and entries[4]['stream'] == 'stderr' and 'café warning' in entries[4]['text'] and entries[7].get('run') == 4,
              'its Console record reads as four commands, their output, a notice and a chart, and an entry of an unknown kind is left out')
        chart = Path(entries[7]['file'])
        check(chart.parent == folder and chart.name == 'chart-0001.svg' and '<circle' in chart.read_text(encoding='utf-8')
              and Path(valid['workspace']) == folder / 'workspace.RData' and (folder / 'workspace.RData').stat().st_size > 50
              and Path(valid['data']).read_text(encoding='utf-8') == 'dose,response\n1,2.5\n2,3.5\n3,5.25\n' and len(list(folder.iterdir())) == 3,
              'its chart, R variables and worksheet data are written under names the reader chooses, and an unknown entry is not written at all')
        folder = work / 'shared-plain'
        without = ask({'read': {'file': str(FIXTURES / 'valid-no-variables-no-data.sdrsession'), 'folder': str(folder)}})
        check('error' not in without and without['workspace'] is None and without['data'] is None and len(list(folder.iterdir())) == 1,
              'a session saved without variables or worksheet data reads with neither')
    elif (UPSTREAM / 'StatsDirectUI/R/Interactive/R-SESSION-FILE.md').exists():
        raise SystemExit('FAIL: the pinned engine has R sessions but not the shared test files at ' + str(FIXTURES))
    else:
        print('R session file: the pinned engine is older than the shared test files (Windows 5.4.10), so they were not read here')

    # --- A session written by the engine and read back
    svg = b'<svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"><rect width="10" height="10"/></svg>'
    png = b'\x89PNG\r\n\x1a\n' + os.urandom(64)
    variables = os.urandom(70_000)
    csv = 'x,y\n1,2\n'.encode()
    (work / 'chart.svg').write_bytes(svg); (work / 'chart.png').write_bytes(png); (work / 'vars.RData').write_bytes(variables); (work / 'data.csv').write_bytes(csv)
    session = {'format': 'statsdirect-r-session', 'version': 1, 'savedUtc': '2026-12-20T12:00:00Z', 'app': {'platform': 'mac', 'version': '1.3.0'},
               'title': 'R Console 1', 'r': {'version': '4.6.1', 'packages': ['survival', 'bad name!', 'data.table', 'survival', '9lives']},
               'script': 'script.R', 'console': 'console.json', 'workspace': 'workspace.RData', 'data': 'script.worksheet-data.csv', 'later': {'member': 1}}
    console = {'entries': [
        {'type': 'notice', 'text': 'A notice'},
        {'type': 'input', 'prompt': '> ', 'text': 'x <- 1\r\nx', 'run': 1},
        {'type': 'output', 'stream': 'stdout', 'text': '[1] 1\r\n', 'run': 1, 'extra': True},
        {'type': 'output', 'stream': 'stderr', 'text': 'Warning message', 'run': 1},
        {'type': 'chart', 'entry': 'charts/0001.svg', 'mime': 'image/svg+xml', 'label': 'R chart', 'run': 2},
        {'type': 'chart', 'entry': 'charts/0002.png', 'mime': 'image/png'},
        {'type': 'something new', 'text': 'ignored'},
        {'type': 'input', 'prompt': 'Your name? ', 'text': 'Ann'}]}
    script = '# StatsDirect worksheet data: script.worksheet-data.csv\r\nworksheet_data <- utils::read.csv(file("script.worksheet-data.csv", encoding = "native.enc"))\r\n'
    entries = [{'name': 'session.json', 'text': json.dumps(session)}, {'name': 'script.R', 'text': script},
               {'name': 'console.json', 'text': json.dumps(console)}, {'name': 'charts/0001.svg', 'file': str(work / 'chart.svg')}, {'name': 'charts/0002.png', 'file': str(work / 'chart.png')},
               {'name': 'workspace.RData', 'file': str(work / 'vars.RData')}, {'name': 'script.worksheet-data.csv', 'file': str(work / 'data.csv')}]
    target = work / 'first.sdrsession'
    written = ask({'write': {'destination': str(target), 'entries': entries}})
    check(written.get('sha256') == hashlib.sha256(target.read_bytes()).hexdigest() and written.get('bytes') == target.stat().st_size,
          'a written session answers the SHA-256 and length of its file: ' + json.dumps(written)[:200])
    with zipfile.ZipFile(target) as z:
        check(sorted(z.namelist()) == sorted(e['name'] for e in entries) and z.read('workspace.RData') == variables
              and z.read('script.R') == script.encode() and not z.read('script.R').startswith(b'\xef\xbb\xbf'),
              'the archive holds exactly the entries given, UTF-8 text without a byte order mark')
    again = ask({'write': {'destination': str(target), 'entries': entries}})
    check('error' in again and hashlib.sha256(target.read_bytes()).hexdigest() == written['sha256'], 'an existing file is never written over or removed')
    for bad in ['/abs.R', 'a/../b', 'a\\b', 'C:/x', 'folder/', 'x.', 'x ', 'a//b']:
        refused = ask({'write': {'destination': str(work / 'refused.sdrsession'), 'entries': [{'name': bad, 'text': 'x'}]}})
        check('error' in refused and not (work / 'refused.sdrsession').exists(), 'the writer refuses the entry name %r and leaves no file' % bad)
    twice = ask({'write': {'destination': str(work / 'twice.sdrsession'), 'entries': [{'name': 'a.txt', 'text': '1'}, {'name': 'A.TXT', 'text': '2'}]}})
    check('error' in twice and not (work / 'twice.sdrsession').exists(), 'the writer refuses two entries whose names differ only in case')

    folder = work / 'opened'
    read = ask({'read': {'file': str(target), 'folder': str(folder)}})
    check('error' not in read, 'the written session is read: ' + json.dumps(read)[:300])
    check(read['sha256'] == written['sha256'] and read['title'] == 'R Console 1' and read['savedUtc'] == '2026-12-20T12:00:00Z'
          and read['platform'] == 'mac' and read['appVersion'] == '1.3.0' and read['rVersion'] == '4.6.1',
          'the session describes itself as written, and its hash is the file\'s')
    check(read['packages'] == ['survival', 'data.table'], 'package names are kept in order, once each, and only when they could be a package\'s: %r' % read['packages'])
    check(read['script'] == script.replace('\r\n', '\n'), 'the Script comes back with LF line ends')
    kinds = [e['type'] for e in read['entries']]
    check(kinds == ['notice', 'input', 'output', 'output', 'chart', 'chart', 'input'] and 'skippedCharts' not in read,
          'console entries keep their order, and an entry of an unknown kind is left out: %r' % kinds)
    check(read['entries'][1] == {'type': 'input', 'prompt': '> ', 'text': 'x <- 1\nx', 'run': 1} and read['entries'][2] == {'type': 'output', 'stream': 'stdout', 'text': '[1] 1\n', 'run': 1}
          and read['entries'][3]['stream'] == 'stderr' and read['entries'][6] == {'type': 'input', 'prompt': 'Your name? ', 'text': 'Ann'},
          'an entry keeps its text, prompt, stream and run, with LF line ends and without unknown members')
    chart = read['entries'][4]
    check(Path(chart['file']).read_bytes() == svg and Path(chart['file']).parent == folder and chart['mime'] == 'image/svg+xml' and chart['run'] == 2,
          'a chart is copied into the host\'s folder under the reader\'s own name')
    picture = read['entries'][5]
    check(Path(picture['file']).read_bytes() == png and Path(picture['file']).name == 'chart-0002.png' and picture['mime'] == 'image/png' and picture['label'] == '',
          'a PNG chart is copied out as a PNG, and a chart without a label has an empty one')
    check(Path(read['workspace']).read_bytes() == variables and Path(read['data']).read_bytes() == csv,
          'the variables and the data file are copied out byte for byte')
    check(all(Path(p).parent == folder for p in [read['workspace'], read['data']])
          and sorted(p.name for p in folder.iterdir()) == ['chart-0001.svg', 'chart-0002.png', 'script.worksheet-data.csv', 'workspace.RData'],
          'nothing is written outside the folder, and no file there takes its name from the archive: %r' % sorted(p.name for p in folder.iterdir()))

    # --- Files made here
    def make(name, files, session_json=None, patch=None):
        path = work / name
        with zipfile.ZipFile(path, 'w', zipfile.ZIP_DEFLATED) as z:
            if session_json is not False:
                z.writestr('session.json', json.dumps(session_json if session_json is not None else minimal))
            for item in files:
                if isinstance(item, zipfile.ZipInfo): z.writestr(item, b'x')
                else: z.writestr(item[0], item[1])
        if patch: path.write_bytes(patch(path.read_bytes()))
        return path
    def opened(path):
        target = work / ('folder-' + path.stem)
        answer = ask({'read': {'file': str(path), 'folder': str(target)}})
        return answer
    minimal = {'format': 'statsdirect-r-session', 'version': 1, 'script': 'script.R', 'console': 'console.json', 'workspace': None, 'data': None}
    EMPTY = ('console.json', json.dumps({'entries': []}))
    SCRIPT = ('script.R', 'x <- 1\n')
    plain = opened(make('plain.sdrsession', [SCRIPT, EMPTY, ('charts/', b''), ('notes/readme.txt', 'ignored')]))
    check(plain.get('script') == 'x <- 1\n' and plain['entries'] == [] and plain['workspace'] is None and plain['data'] is None and plain['packages'] == []
          and plain['rVersion'] == '' and not any((work / 'folder-plain').iterdir()),
          'a session with a Script and an empty Console opens; a folder\'s own entry and an unknown entry are ignored: ' + json.dumps(plain)[:200])
    (work / 'text.sdrsession').write_text('not a zip archive')
    check(opened(work / 'text.sdrsession').get('error') == NOT_A_SESSION, 'a file that is not an archive is not a session')
    check(opened(make('nosession.sdrsession', [SCRIPT, EMPTY], session_json=False)).get('error') == NOT_A_SESSION, 'an archive without session.json is not a session')
    check(opened(make('other.sdrsession', [SCRIPT, EMPTY], session_json=dict(minimal, format='something-else'))).get('error') == NOT_A_SESSION, 'another format is not a session')
    for index, version in enumerate([None, '1', 1.5, 0, -1]):
        described = dict(minimal, version=version)
        if version is None: del described['version']
        check(opened(make('version%d.sdrsession' % index, [SCRIPT, EMPTY], session_json=described)).get('error') == NOT_A_SESSION,
              'a version that is missing, not a whole number or below 1 is not a session: %r' % version)
    check(opened(make('newer.sdrsession', [SCRIPT, EMPTY], session_json=dict(minimal, version=2))).get('error') == NEWER, 'a version above 1 is refused in the words Windows uses')
    check(opened(make('array.sdrsession', [SCRIPT, EMPTY], session_json=[1])).get('error') == NOT_A_SESSION, 'a session.json that is not an object is not a session')
    check(opened(make('broken.sdrsession', [SCRIPT, EMPTY, ('session.json', '{')], session_json=False)).get('error') == DAMAGED, 'a session.json that is not JSON is a damaged file')
    for name, word in (('script', 'script'), ('console', 'console')):
        described = dict(minimal); del described[name]
        check(opened(make('no%s.sdrsession' % name, [SCRIPT, EMPTY], session_json=described)).get('error') == not_opened('it does not say where its %s is' % word),
              'a session that does not name its %s is refused' % name)
    check(opened(make('noscript.sdrsession', [EMPTY])).get('error') == not_opened('its script is missing'), 'a session whose Script is missing is refused')
    check(opened(make('noconsole.sdrsession', [SCRIPT])).get('error') == not_opened('its console is missing'), 'a session whose Console record is missing is refused')
    check(opened(make('novars.sdrsession', [SCRIPT, EMPTY], session_json=dict(minimal, workspace='workspace.RData'))).get('error') == not_opened('its workspace is missing'),
          'a session whose named variables are missing is refused')
    check(opened(make('nodata.sdrsession', [SCRIPT, EMPTY], session_json=dict(minimal, data='script.worksheet-data.csv'))).get('error') == not_opened('its data is missing'),
          'a session whose named worksheet data are missing is refused')
    check(opened(make('folder.sdrsession', [EMPTY, ('scripts/', b'')], session_json=dict(minimal, script='scripts/'))).get('error') == not_opened('its script is missing'),
          'a folder cannot stand for the Script')
    check(opened(make('outside.sdrsession', [SCRIPT, EMPTY], session_json=dict(minimal, script='../script.R'))).get('error') == not_opened('its script is missing'),
          'session.json cannot name an entry outside the file')
    names = ['/absolute.txt', 'a/../b.txt', '../up.txt', './here.txt', 'back\\slash.txt', 'C:/drive.txt', 'colon:name.txt', 'control\x07.txt',
             'dot./x.txt', 'space /x.txt', 'ends.', 'ends ', 'a//b.txt', 'n' * 241]
    for index, bad in enumerate(names):
        answer = opened(make('name%d.sdrsession' % index, [SCRIPT, EMPTY, (bad, 'y')]))
        check(answer.get('error') == UNSAFE and not (work / ('folder-name%d' % index)).exists(), 'an entry named %r refuses the file, with nothing written: %r' % (bad[:30], answer.get('error')))
    check('error' not in opened(make('long.sdrsession', [SCRIPT, EMPTY, ('n' * 240, 'y')])), 'a name of 240 characters is allowed')
    SAME = not_opened('it holds two entries with the same name')
    import warnings
    with warnings.catch_warnings():
        warnings.simplefilter('ignore')
        check(opened(make('same.sdrsession', [SCRIPT, EMPTY, ('script.R', 'y')])).get('error') == SAME, 'two entries of one name refuse the file')
    check(opened(make('case.sdrsession', [SCRIPT, EMPTY, ('SCRIPT.r', 'y')])).get('error') == SAME, 'two entries whose names differ only in case refuse the file')
    check(opened(make('folders.sdrsession', [SCRIPT, EMPTY, ('charts/', b''), ('Charts/', b'')])).get('error') == SAME, 'two folders whose names differ only in case refuse the file')
    def encrypt(data):
        # the general-purpose flag's bit 0, in the local header and in the central directory, of the entry named secret.txt
        out = bytearray(data)
        for signature, flag_offset, name_offset in ((b'PK\x03\x04', 6, 30), (b'PK\x01\x02', 8, 46)):
            start = 0
            while True:
                at = out.find(signature, start)
                if at < 0: break
                if out[at + name_offset:at + name_offset + 10] == b'secret.txt': out[at + flag_offset] |= 1
                start = at + 4
        return bytes(out)
    check(opened(make('encrypted.sdrsession', [SCRIPT, EMPTY, ('secret.txt', 'y')], patch=encrypt)).get('error') == not_opened('it holds an encrypted entry'), 'an encrypted entry refuses the file')
    link = zipfile.ZipInfo('pointer'); link.create_system = 3; link.external_attr = 0o120777 << 16
    check(opened(make('link.sdrsession', [SCRIPT, EMPTY, link])).get('error') == not_opened('it holds a link'), 'a link refuses the file')
    big = dict(minimal, padding='x' * (1 << 20))
    check(opened(make('bigsession.sdrsession', [SCRIPT, EMPTY], session_json=big)).get('error') == not_opened('session.json is larger than a session holds'), 'session.json over 1 MiB, as read, is too large')
    check(opened(make('bigscript.sdrsession', [('script.R', '#' * ((8 << 20) + 1)), EMPTY])).get('error') == not_opened('script.R is larger than a session holds'), 'a Script over 8 MiB is too large')
    def console(value): return ('console.json', json.dumps(value))
    NOT_A_RECORD = not_opened('its Console record is not one a session holds')
    for index, shape in enumerate([[], {'entries': {}}, {}, 'text']):
        check(opened(make('shape%d.sdrsession' % index, [SCRIPT, console(shape)])).get('error') == NOT_A_RECORD, 'a Console record of another shape refuses the file: %r' % (shape,))
    check(opened(make('consolejson.sdrsession', [SCRIPT, ('console.json', '{"entries": [')])).get('error') == DAMAGED, 'a Console record that is not JSON is a damaged file')
    many = {'entries': [{'type': 'notice', 'text': 'n'}] * 501}
    check(opened(make('many.sdrsession', [SCRIPT, console(many)])).get('error') == not_opened('its Console record is longer than a session holds'), 'more than 500 console entries refuse the file')
    exactly = {'entries': [{'type': 'notice', 'text': 'n'}] * 500}
    check(len(opened(make('exactly.sdrsession', [SCRIPT, console(exactly)])).get('entries', [])) == 500, '500 console entries are allowed')
    mixed = {'entries': [7, {'type': 'new kind'}, {'type': 'input'}, {'type': 'output', 'stream': 'other', 'text': 'o', 'run': 'x'}, {'type': 'notice', 'text': 'n', 'run': 2 ** 40}]}
    check(opened(make('mixed.sdrsession', [SCRIPT, console(mixed)])).get('entries') == [{'type': 'input', 'text': '', 'prompt': '> '},
          {'type': 'output', 'text': 'o', 'stream': 'stdout'}, {'type': 'notice', 'text': 'n', 'run': 2 ** 40}],
          'what is not an entry or is of an unknown kind is left out; a missing prompt, text or stream takes its plain value; a run is a whole number')
    def chart(**members): return console({'entries': [dict({'type': 'chart'}, **members)]})
    KIND = not_opened('it holds a chart of a kind a session never holds')
    check(opened(make('tiff.sdrsession', [SCRIPT, chart(entry='charts/0001.tiff', mime='image/tiff'), ('charts/0001.tiff', b'II')])).get('error') == KIND, 'a chart of another kind refuses the file')
    check(opened(make('noentry.sdrsession', [SCRIPT, chart(mime='image/svg+xml')])).get('error') == KIND, 'a chart that names no entry refuses the file')
    MISSING = not_opened('one of its charts is missing')
    check(opened(make('nochart.sdrsession', [SCRIPT, chart(entry='charts/0001.svg', mime='image/svg+xml')])).get('error') == MISSING, 'a chart whose entry is missing refuses the file')
    check(opened(make('climb.sdrsession', [SCRIPT, chart(entry='../outside.svg', mime='image/svg+xml')])).get('error') == MISSING, 'a console entry cannot name a chart outside the file')
    check(opened(make('chartfolder.sdrsession', [SCRIPT, chart(entry='charts/', mime='image/svg+xml'), ('charts/', b'')])).get('error') == MISSING, 'a folder cannot stand for a chart')
    answer = opened(make('bigchart.sdrsession', [SCRIPT, chart(entry='charts/0001.svg', mime='image/svg+xml', label='big'), ('charts/0001.svg', b' ' * ((20 << 20) + 1))]))
    check(answer.get('error') == not_opened('charts/0001.svg is larger than a session holds') and not list((work / 'folder-bigchart').glob('chart-*')),
          'a chart over 20 MiB, as read, is too large, and its partial copy is removed')
    bom = opened(make('bom.sdrsession', [('script.R', b'\xef\xbb\xbfx <- 2\r\n'), EMPTY]))
    check(bom.get('script') == 'x <- 2\n', 'a byte order mark and CRLF in a Script from elsewhere are accepted')
    check(opened(make('notutf8.sdrsession', [('script.R', b'\xff\xfe\x00x'), EMPTY])).get('error') == 'This R session file was not opened: its Script is not text.', 'a Script that is not UTF-8 is refused')
    packed = dict(minimal, r={'version': 4.6, 'packages': ['stats', 7, 'bad name', 'stats', 'stats\n', 'a' * 101, 'A.b1'] + ['p%d' % n for n in range(600)]})
    names = opened(make('packages.sdrsession', [SCRIPT, EMPTY], session_json=packed))
    check(names.get('packages', [])[:2] == ['stats', 'A.b1'] and len(names['packages']) == 500 and names['rVersion'] == '',
          'package names are whole names a package can have, once each and at most 500; an R version that is not text is unknown')
    # --- What the writer refuses to write
    full = ask({'write': {'destination': str(work / 'full.sdrsession'), 'entries': [{'name': 'console.json', 'text': ' ' * ((24 << 20) + 1)}]}})
    check(full.get('error') == "The Console's output is too large to save in an R session. Clear the Console's output, then save the session again."
          and not (work / 'full.sdrsession').exists(), 'a Console record over 24 MiB is not written, in the words Windows uses, and no file is left')
    (work / 'big.svg').write_bytes(b' ' * ((20 << 20) + 1))
    heavy = ask({'write': {'destination': str(work / 'heavy.sdrsession'), 'entries': [{'name': 'charts/0001.svg', 'file': str(work / 'big.svg')}]}})
    check(heavy.get('error') == 'The session was not saved: charts/0001.svg is larger than an R session file holds.' and not (work / 'heavy.sdrsession').exists(),
          'a chart over 20 MiB is not written, and no file is left')
finally:
    engine.stdin.close(); engine.wait(timeout=30)
    shutil.rmtree(work, ignore_errors=True)
print('R session file: %d checks passed' % passed)
