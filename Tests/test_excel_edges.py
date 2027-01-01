"""Edge cases of the streaming Excel reader and writers, through the native workbook driver.

Run with Python + openpyxl: python3 Tests/test_excel_edges.py <workbook-driver> <node>
"""
import datetime, getpass, hashlib, json, os, random, re, select, string, struct, subprocess, sys, tempfile, time, zipfile
from pathlib import Path
import openpyxl
from openpyxl.utils.datetime import CALENDAR_MAC_1904
from save_volumes import exclusive_move, small_image

ROOT = Path(__file__).resolve().parents[1]
# A time zone away from UTC, with no daylight saving, so that a date-time moved by the Mac's own zone would show.
driver = subprocess.Popen([sys.argv[1], str(ROOT/'FullEngine/publish/StatsDirectEngine.dylib')], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True,
                          env=dict(os.environ, TZ='Asia/Kolkata'))
def request(**payload):
    driver.stdin.write(json.dumps(payload) + '\n'); driver.stdin.flush()
    return json.loads(driver.stdout.readline())
def cells(reply, sheet=0):
    return {(c['col'], c['row']): c for c in reply['sheets'][sheet]['cells']}
def rewrite(source, target, part, transform):
    with zipfile.ZipFile(source) as src, zipfile.ZipFile(target, 'w', zipfile.ZIP_DEFLATED) as dst:
        for item in src.infolist():
            data = src.read(item.filename)
            if item.filename == part: data = transform(data.decode()).encode()
            dst.writestr(item, data)
def grid(path, rows, sheet='Data', epoch=None):
    book = openpyxl.Workbook(); ws = book.active; ws.title = sheet
    if epoch: book.epoch = epoch
    for row in rows: ws.append(row)
    book.save(path); return book
try:
    with tempfile.TemporaryDirectory() as folder:
        folder = Path(folder)
        # 1. A worksheet pretty-printed by another writer (StatsDirect's own ClosedXML patch path indents) and
        #    a dimension element that is not self-closing: the streaming patch keeps every cell.
        plain = folder/'plain.xlsx'; grid(plain, [[11, 12, 13], [21, 22, 23], [31, 32, 33]])
        indented = folder/'indented.xlsx'
        def indent(xml):
            xml = re.sub(r'<dimension ref="([^"]+)"\s*/>', r'<dimension ref="\1"></dimension>', xml)
            xml = xml.replace('<row ', '\n  <row ').replace('<c ', '\n    <c ').replace('</row>', '\n  </row>').replace('</sheetData>', '\n</sheetData>')
            return xml
        rewrite(plain, indented, 'xl/worksheets/sheet1.xml', indent)
        opened = request(action='open', path=str(indented)); assert 'error' not in opened, opened
        assert len(opened['sheets'][0]['cells']) == 9
        saved = folder/'indented-patched.xlsx'
        result = request(action='save', id=opened['id'], path=str(saved), stream=True, sheets=[{'name': 'Data', 'cells': [{'col': 1, 'row': 1, 'text': '77', 'kind': 'number'}, {'col': 3, 'row': 0, 'text': 'new', 'kind': 'text'}]}])
        assert result.get('ok'), result
        ws = openpyxl.load_workbook(saved)['Data']
        assert [[c.value for c in r] for r in ws.iter_rows(min_row=1, max_row=3, max_col=4)] == [[11, 12, 13, 'new'], [21, 77, 23, None], [31, 32, 33, None]]
        assert ws.dimensions == 'A1:D3'
        assert request(action='close', id=opened['id'])['ok']
        # A row with trailing extLst children and cells without r attributes merge correctly too.
        odd = folder/'odd.xlsx'
        def oddify(xml):
            xml = xml.replace('<c r="B2"', '<c').replace('<c r="C2"', '<c')
            return xml.replace('</row>', '<extLst/></row>', 1)
        rewrite(plain, odd, 'xl/worksheets/sheet1.xml', oddify)
        opened = request(action='open', path=str(odd)); assert [opened['sheets'][0]['cells'][i]['text'] for i in range(9)] and len(opened['sheets'][0]['cells']) == 9
        saved = folder/'odd-patched.xlsx'
        result = request(action='save', id=opened['id'], path=str(saved), stream=True, sheets=[{'name': 'Data', 'cells': [{'col': 0, 'row': 3, 'text': '41', 'kind': 'number'}, {'col': 2, 'row': 1, 'text': '', 'kind': 'blank'}]}])
        assert result.get('ok'), result
        ws = openpyxl.load_workbook(saved)['Data']
        assert [[c.value for c in r] for r in ws.iter_rows(min_row=1, max_row=4, max_col=3)] == [[11, 12, 13], [21, 22, None], [31, 32, 33], [41, None, None]]
        assert request(action='close', id=opened['id'])['ok']
        print('PASS: streaming patch keeps every cell of indented, extLst-bearing and implicitly addressed worksheets')
        # 2. The 1904 date system is honoured by both patch paths.
        mac = folder/'mac1904.xlsx'; grid(mac, [['when', 1]], epoch=CALENDAR_MAC_1904)
        opened = request(action='open', path=str(mac))
        for stream in (False, True):
            out = folder/f'mac1904-{stream}.xlsx'
            result = request(action='save', id=opened['id'], path=str(out), stream=stream, sheets=[{'name': 'Data', 'cells': [{'col': 0, 'row': 1, 'text': '2024-02-29 12:34:56', 'kind': 'datetime'}]}])
            assert result.get('ok'), result
            value = openpyxl.load_workbook(out)['Data']['A2'].value
            assert value == datetime.datetime(2024, 2, 29, 12, 34, 56), (stream, value)
            back = request(action='open', path=str(out)); assert cells(back)[(0, 1)]['text'] == '2024-02-29 12:34:56', (stream, back)
            assert request(action='close', id=back['id'])['ok']
        assert request(action='close', id=opened['id'])['ok']
        print('PASS: date edits in a 1904-system workbook keep their calendar date through both patch paths')
        # 3. Chart sheets are not worksheets.
        charted = folder/'charted.xlsx'; book = grid(charted, [[1, 2], [3, 4]]); book.create_chartsheet('Chart1'); book.create_sheet('Second'); book.save(charted)
        opened = request(action='open', path=str(charted))
        assert [s['name'] for s in opened['sheets']] == ['Data', 'Second'], opened['sheets']
        out = folder/'charted-out.xlsx'
        for stream in (False, True):
            result = request(action='save', id=opened['id'], path=str(out), stream=stream, sheets=[{'name': 'Second', 'cells': [{'col': 0, 'row': 0, 'text': 'x', 'kind': 'text'}]}])
            assert result.get('ok'), (stream, result)
            # openpyxl cannot read back an empty chart sheet (even its own), so inspect the package directly.
            assert re.findall(r'<sheet [^>]*name="([^"]+)"', zipfile.ZipFile(out).read('xl/workbook.xml').decode()) == ['Data', 'Chart1', 'Second']
            check = request(action='open', path=str(out)); assert [s['name'] for s in check['sheets']] == ['Data', 'Second'] and cells(check, 1)[(0, 0)]['text'] == 'x', (stream, check)
            assert request(action='close', id=check['id'])['ok']
        assert request(action='close', id=opened['id'])['ok']
        print('PASS: chart sheets are skipped on open and preserved on save')
        # 4. Part names with spaces (percent-encoded relationship targets) and case differences resolve.
        spaced = folder/'spaced.xlsx'
        with zipfile.ZipFile(plain) as src, zipfile.ZipFile(spaced, 'w', zipfile.ZIP_DEFLATED) as dst:
            for item in src.infolist():
                data = src.read(item.filename); name = item.filename
                if name == 'xl/worksheets/sheet1.xml': name = 'xl/worksheets/Sheet 1.xml'
                if name == 'xl/_rels/workbook.xml.rels': data = data.replace(b'worksheets/sheet1.xml', b'worksheets/Sheet%201.xml')
                if name == '[Content_Types].xml': data = data.replace(b'/xl/worksheets/sheet1.xml', b'/xl/worksheets/Sheet%201.xml')
                dst.writestr(name, data)
        opened = request(action='open', path=str(spaced)); assert 'error' not in opened and len(opened['sheets'][0]['cells']) == 9, opened
        result = request(action='save', id=opened['id'], path=str(folder/'spaced-out.xlsx'), stream=True, sheets=[{'name': 'Data', 'cells': [{'col': 0, 'row': 0, 'text': '1', 'kind': 'number'}]}])
        assert result.get('ok'), result
        # openpyxl does not resolve percent-encoded part names, so the engine verifies its own output.
        check = request(action='open', path=str(folder/'spaced-out.xlsx')); assert cells(check)[(0, 0)]['text'] == '1' and len(check['sheets'][0]['cells']) == 9, check
        assert request(action='close', id=check['id'])['ok'] and request(action='close', id=opened['id'])['ok']
        print('PASS: percent-encoded and differently cased part names resolve on open and streaming save')
        # 5. Shared formulas shift whole-column and whole-row ranges for dependants.
        shared = folder/'shared.xlsx'; grid(shared, [[1, 2], [3, 4], [5, 6]])
        def share(xml):
            return xml.replace('</row></sheetData>', '</row><row r="4"><c r="A4"><f t="shared" ref="A4:B4" si="0">SUM(A:A)+SUM($A1:A2)+SUM(1:2)</f><v>0</v></c><c r="B4"><f t="shared" si="0"/><v>0</v></c></row></sheetData>')
        rewrite(shared, folder/'shared2.xlsx', 'xl/worksheets/sheet1.xml', share)
        opened = request(action='open', path=str(folder/'shared2.xlsx'))
        got = cells(opened)
        assert got[(0, 3)]['formula'] == 'SUM(A:A)+SUM($A1:A2)+SUM(1:2)' and got[(1, 3)]['formula'] == 'SUM(B:B)+SUM($A1:B2)+SUM(1:2)', (got[(0, 3)], got[(1, 3)])
        assert opened['formulaCount'] == 2
        assert request(action='close', id=opened['id'])['ok']
        print('PASS: shared-formula dependants shift cell, column and row references')
        # Only addresses move. The dependant lies one row down and one column on.
        pairs = {"'Q1'!A1": "'Q1'!B2", "SUM('Q1:Q4'!A1,'It''s Q1'!$A1)": "SUM('Q1:Q4'!B2,'It''s Q1'!$A2)", 'SUM(Jan:Mar!B2)': 'SUM(Jan:Mar!C3)', 'ÄB12!A1+Größe1+A1': 'ÄB12!B2+Größe1+B2',
                 "Sales[[#This Row],[Q1]]*A1": "Sales[[#This Row],[Q1]]*B2", "SUM(Trial[Dose '[mg'] A1])+A1": "SUM(Trial[Dose '[mg'] A1])+B2", "[1]Sheet1!A1+'[2]Q1'!A1": "[1]Sheet1!B2+'[2]Q1'!B2",
                 'Q1.total+YES2+Q1': 'Q1.total+YES2+R2', 'LOG10(A1)+log10(B2)': 'LOG10(B2)+log10(C3)', 'A5(3)+$A$5(3)': 'B6(3)+$A$5(3)', 'SUM(A:C,$A:C,1:3,$1:3)': 'SUM(B:D,$A:D,2:4,$1:4)',
                 'IF(A1="A1 ""B2""",\'a"b\'!A1,"")': 'IF(B2="A1 ""B2""",\'a"b\'!B2,"")', 'SUM(A:XFD,1048575:1048576)+XFD1+A1048576+A1+SUM(XFC1:$XFD1048576)': 'SUM(B:A,1048576:1)+A2+B1+B2+SUM(XFD2:$XFD1)', '1E5+_xlfn.LET(_xlpm.x1,A1,_xlpm.x1)': '1E5+_xlfn.LET(_xlpm.x1,B2,_xlpm.x1)'}
        def master(i, text): return f'<row r="{2*i+1}"><c r="A{2*i+1}"><f t="shared" ref="A{2*i+1}:B{2*i+2}" si="{i}">{text.replace("&", "&amp;").replace("<", "&lt;")}</f><v>0</v></c></row><row r="{2*i+2}"><c r="B{2*i+2}"><f t="shared" si="{i}"/><v>0</v></c></row>'
        rewrite(shared, folder/'shared3.xlsx', 'xl/worksheets/sheet1.xml', lambda xml: xml[:xml.index('<sheetData>')]+'<sheetData>'+''.join(master(i, text) for i, text in enumerate(pairs))+xml[xml.index('</sheetData>'):])
        opened = request(action='open', path=str(folder/'shared3.xlsx')); got = cells(opened)
        for i, (text, moved) in enumerate(pairs.items()): assert got[(0, 2*i)]['formula'] == text and got[(1, 2*i+1)]['formula'] == moved, (text, got[(1, 2*i+1)]['formula'], moved)
        assert request(action='close', id=opened['id'])['ok']
        print('PASS: names of worksheets, table columns and functions in a shared formula stay as they are for its dependants')
        # 6. Text Excel cannot store verbatim: control characters round-trip through Excel's _xHHHH_ escapes;
        #    duplicate worksheet names in a new workbook are made unique.
        typed = folder/'control.xlsx'
        result = request(action='save', path=str(typed), sheets=[
            {'name': 'Results', 'cells': [{'col': 0, 'row': 0, 'text': 'a\x01b_x0041_', 'kind': 'text'}]},
            {'name': 'results', 'cells': []}, {'name': 'a/b', 'cells': []}, {'name': 'a\\b', 'cells': []}])
        assert result.get('ok'), result
        assert openpyxl.load_workbook(typed).sheetnames == ['Results', 'results (2)', 'ab', 'ab (2)']
        assert openpyxl.load_workbook(typed)['Results']['A1'].value == 'a_x0001_b_x005F_x0041_'
        back = request(action='open', path=str(typed)); assert cells(back)[(0, 0)]['text'] == 'a\x01b_x0041_', back
        assert request(action='close', id=back['id'])['ok']
        encoded = folder/'encoded.xlsx'; grid(encoded, [['line_x000D_break']])
        back = request(action='open', path=str(encoded)); assert cells(back)[(0, 0)]['text'] == 'line\rbreak'
        assert request(action='close', id=back['id'])['ok']
        print('PASS: control characters, literal escapes and duplicate sheet names survive a new-workbook save')
        # Reliability audit A7 (19 Dec 2026): text that looks like an Excel escape reads back as written, alone and beside a real
        # control character, overlapping ones too, in a new workbook and in both patched saves. A6: a long whole number the grid
        # keeps as text keeps its digits; one a double holds exactly stays a number.
        LITERALS = ['case_x0041_1', 'caseA1', 'line_x000D_break', '_x005F_x0041_', '_x0041__x0042_', 'a\x01_x0041_', '_x00e9_',
                    '_x0041\x01', '_x0041\r', 'a\rb', 'a\r\nb', 'a\nb', '\r\n', 'a_x000D_\r']
        LONG = [('9007199254740992', 'number'), ('9007199254740993', 'text'), ('12345678901234567890', 'text'), ('1000000000000000128', 'text'),
                ('1000000000000000100', 'text'), ('+9007199254740992', 'text'), ('1000000000000000000000', 'text')]
        def literal_cells():
            return ([{'col': 0, 'row': r + 1, 'text': t, 'kind': 'text'} for r, t in enumerate(LITERALS)] +
                    [{'col': 1, 'row': r + 1, 'text': t, 'kind': k} for r, (t, k) in enumerate(LONG)])
        def check_literals(path, label):
            back = request(action='open', path=str(path)); got = cells(back)
            for r, t in enumerate(LITERALS): assert got[(0, r + 1)]['text'] == t, (label, t, got[(0, r + 1)])
            for r, (t, k) in enumerate(LONG): assert (got[(1, r + 1)]['text'], got[(1, r + 1)]['kind']) == (t, k), (label, t, got[(1, r + 1)])
            assert request(action='close', id=back['id'])['ok']
        fresh = folder/'literals-new.xlsx'
        result = request(action='save', path=str(fresh), sheets=[{'name': 'Data', 'cells': literal_cells()}]); assert result.get('ok'), result
        assert openpyxl.load_workbook(fresh)['Data']['A2'].value == 'case_x005F_x0041_1'
        check_literals(fresh, 'new workbook')
        base = folder/'literals-base.xlsx'; grid(base, [['x', 'y']])
        for stream in (False, True):
            opened = request(action='open', path=str(base))
            out = folder/f'literals-patched-{stream}.xlsx'
            result = request(action='save', id=opened['id'], path=str(out), stream=stream, sheets=[{'name': 'Data', 'cells': [{'col': 0, 'row': 0, 'text': 'x', 'kind': 'text'}, {'col': 1, 'row': 0, 'text': 'y', 'kind': 'text'}] + literal_cells()}])
            assert result.get('ok'), (stream, result)
            assert request(action='close', id=opened['id'])['ok']
            check_literals(out, f'patched, stream={stream}')
        # Codex's retest: a normal Save of a workbook with a formula streams, and a label it does not edit keeps its carriage
        # return (inline <t>a&#xD;b</t>), distinct from one with a line feed; so does one moved by a column inserted at A.
        crbook = folder/'cr-formula.xlsx'; book = openpyxl.Workbook(); ws = book.active; ws.title = 'Data'
        ws['A1'] = 'placeholder'; ws['A2'] = 'a\nb'; ws['D1'] = '=1+1'; book.save(crbook)
        def inline_cr(xml):
            xml = re.sub(r'<c r="A1"[^>]*>.*?</c>', '<c r="A1" t="inlineStr"><is><t>a&#xD;b</t></is></c>', xml, count=1)
            return re.sub(r'<c r="D1"[^>]*>.*?</c>', '<c r="D1"><f>1+1</f><v>2</v></c>', xml, count=1)
        crsource = folder/'cr-source.xlsx'; rewrite(crbook, crsource, 'xl/worksheets/sheet1.xml', inline_cr)
        back = request(action='open', path=str(crsource)); got = cells(back)
        assert (got[(0, 0)]['text'], got[(0, 1)]['text']) == ('a\rb', 'a\nb'), (got.get((0, 0)), got.get((0, 1)))
        assert request(action='close', id=back['id'])['ok']
        for label, extra, moved in (('normal save', {}, 0), ('column inserted at A', {'inserts': [{'name': 'Data', 'inserts': [{'col': 0, 'count': 1}]}]}, 1)):
            opened = request(action='open', path=str(crsource)); out = folder/f'cr-saved-{moved}.xlsx'
            result = request(action='save', id=opened['id'], path=str(out), sheets=[{'name': 'Data', 'cells': [{'col': 5, 'row': 2, 'text': 'edited', 'kind': 'text'}]}], **extra)
            assert result.get('ok') and result['recalculated'] is False, (label, result)
            assert request(action='close', id=opened['id'])['ok']
            back = request(action='open', path=str(out)); got = cells(back)
            assert (got[(moved, 0)]['text'], got[(moved, 1)]['text'], got[(5, 2)]['text']) == ('a\rb', 'a\nb', 'edited'), (label, got.get((moved, 0)), got.get((moved, 1)))
            assert request(action='close', id=back['id'])['ok']
        print('PASS: reliability audit A7: text that looks like an Excel escape reads back as written in new and both patched saves, alone, beside a control character, before an escaped character and overlapping; carriage returns and CRLF stay distinct from line feeds, also in a label a formula workbook\'s save does not edit and in one a column insert moves; long whole numbers kept as text keep their digits')
        # Reliability audit R5 (19 Dec 2026): a saved workbook keeps the old file's access, as a new workbook and in both patched
        # saves. An explicit and an inherited read denial stay; a file without an access-control list gains no grant its folder
        # passes on; a new workbook gets exactly what a file made in its folder inherits; the group is kept. When the group cannot
        # be kept, or the old file's list denies deleting it, nothing is replaced; a new workbook in a folder that does not allow
        # adding files leaves nothing; no staged copy is left behind in any case.
        def acl(path):
            return [line.split(':', 1)[1].strip() for line in subprocess.check_output(['ls', '-led', str(path)], text=True).splitlines()[1:]]
        def add_acl(path, entry): subprocess.run(['chmod', '+a', entry, str(path)], check=True)
        DENY, INHERITED_DENY = 'user:nobody deny read', 'user:nobody inherited deny read'
        aclbase = folder/'acl-base.xlsx'; grid(aclbase, [['x', 'y'], [1, 2]])
        def saver(kind):
            def save(target):
                edit = [{'name': 'Data', 'cells': [{'col': 0, 'row': 2, 'text': '3', 'kind': 'number'}]}]
                if kind == 'new': return request(action='save', path=str(target), sheets=edit)
                if kind == 'legacy': return request(action='exportXls', path=str(target), sheets=edit)
                opened = request(action='open', path=str(aclbase))
                try:
                    if kind == 'legacy-opened': return request(action='exportXls', id=opened['id'], path=str(target), sheets=edit)
                    return request(action='save', id=opened['id'], path=str(target), stream=(kind == 'streaming'), sheets=edit)
                finally: assert request(action='close', id=opened['id'])['ok']
            return save
        acl_folders = {name: folder/f'acl-{name}' for name in ('shielded', 'granting', 'mixed', 'undeletable', 'closed')}
        for path in acl_folders.values(): path.mkdir()
        add_acl(acl_folders['shielded'], 'user:nobody deny read,file_inherit')
        add_acl(acl_folders['granting'], 'group:everyone allow read,file_inherit')
        for entry in ('user:nobody deny read,file_inherit', 'group:everyone deny delete,file_inherit,directory_inherit', 'user:daemon allow read,directory_inherit',
                      'user:_www deny write,file_inherit,only_inherit', 'user:_www allow read,file_inherit,limit_inherit'):
            add_acl(acl_folders['mixed'], entry)
        (acl_folders['mixed']/'direct').write_bytes(b''); kernel = acl(acl_folders['mixed']/'direct'); assert len(kernel) == 4, kernel
        add_acl(acl_folders['undeletable'], 'group:everyone deny delete,file_inherit')
        add_acl(acl_folders['closed'], 'group:everyone deny delete,file_inherit'); add_acl(acl_folders['closed'], f'user:{getpass.getuser()} deny add_file')
        # The Excel 97-2003 export, of new data or of an opened workbook, keeps them in the same way (Codex, 12:18 UTC).
        KINDS = ('new', 'small', 'streaming', 'legacy', 'legacy-opened')
        def magic(kind): return b'\xd0\xcf\x11\xe0' if kind.startswith('legacy') else b'PK'
        try:
            for kind in KINDS:
                save = saver(kind)
                explicit = folder/f'acl-explicit-{kind}.xlsx'; explicit.write_bytes(b'previous'); os.chmod(explicit, 0o644); add_acl(explicit, DENY)
                inherited = acl_folders['shielded']/f'inherited-{kind}.xlsx'; inherited.write_bytes(b'previous'); os.chmod(inherited, 0o644)
                plain = acl_folders['granting']/f'plain-{kind}.xlsx'; plain.write_bytes(b'previous'); subprocess.run(['chmod', '-N', str(plain)], check=True); os.chmod(plain, 0o600)
                for target, expected, mode in ((explicit, [DENY], 0o644), (inherited, [INHERITED_DENY], 0o644), (plain, [], 0o600)):
                    result = save(target); assert result.get('ok'), (kind, target.name, result)
                    assert target.read_bytes().startswith(magic(kind)) and acl(target) == expected and os.stat(target).st_mode & 0o777 == mode, (kind, target.name, acl(target), oct(os.stat(target).st_mode))
                fresh = acl_folders['mixed']/f'new-{kind}.xlsx'; result = save(fresh)
                assert result.get('ok') and acl(fresh) == kernel, (kind, result, acl(fresh), kernel)
                grouped = folder/f'acl-grouped-{kind}.xlsx'; grouped.write_bytes(b'previous'); os.chmod(grouped, 0o640); os.chown(grouped, -1, 12)
                result = save(grouped); assert result.get('ok') and os.stat(grouped).st_gid == 12 and os.stat(grouped).st_mode & 0o777 == 0o640, (kind, result, os.stat(grouped))
                held = acl_folders['undeletable']/f'held-{kind}.xlsx'; held.write_bytes(b'previous'); before = acl(held)
                result = save(held); assert not result.get('ok') and 'do not allow' in result.get('error', ''), (kind, result)
                assert held.read_bytes() == b'previous' and acl(held) == before, (kind, acl(held))
                result = save(acl_folders['closed']/f'new-{kind}.xlsx')
                assert not result.get('ok') and not list(acl_folders['closed'].iterdir()), (kind, result, list(acl_folders['closed'].iterdir()))
            if 'wheel' not in subprocess.check_output(['id', '-Gn'], text=True).split():
                with tempfile.TemporaryDirectory(prefix='statsdirect-r5-', dir='/private/tmp') as other:
                    wheel = Path(other)   # made in /private/tmp, so files made in it take the group wheel, which this user is not in
                    helds = {kind: wheel/f'held-{kind}.xlsx' for kind in KINDS}
                    for held in helds.values():
                        held.write_bytes(b'previous'); os.chmod(held, 0o640); assert os.stat(held).st_gid == 0
                    os.chown(wheel, -1, os.getgid())   # files made in the folder now take the user's own group
                    for kind, held in helds.items():
                        result = saver(kind)(held); assert not result.get('ok') and 'access settings' in result.get('error', ''), (kind, result)
                        assert held.read_bytes() == b'previous' and os.stat(held).st_gid == 0 and os.stat(held).st_mode & 0o777 == 0o640, (kind, os.stat(held))
                    assert not [q for q in wheel.iterdir() if q.name.startswith('.statsdirect-')]
            # The list the staged workbook has at the moment it is moved into place, recorded by Tests/acl-at-move.c (Codex, 12:08
            # UTC): an entry denying reading and deletion together must already deny reading then; only the deletion waits.
            recorder, moves = folder/'acl-at-move.dylib', folder/'moves.txt'
            subprocess.run(['clang', '-dynamiclib', '-o', str(recorder), str(Path(__file__).resolve().parent/'acl-at-move.c')], check=True)
            recorded = subprocess.Popen([sys.argv[1], str(ROOT/'FullEngine/publish/StatsDirectEngine.dylib')], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True,
                                        env=dict(os.environ, DYLD_INSERT_LIBRARIES=str(recorder), STATSDIRECT_ACL_AT_MOVE=str(moves)))
            def recorded_request(**payload):
                recorded.stdin.write(json.dumps(payload) + '\n'); recorded.stdin.flush()
                return json.loads(recorded.stdout.readline())
            def at_move(kind, target):
                moves.unlink(missing_ok=True)
                edit = [{'name': 'Data', 'cells': [{'col': 0, 'row': 2, 'text': '3', 'kind': 'number'}]}]
                if kind == 'new': result = recorded_request(action='save', path=str(target), sheets=edit)
                elif kind == 'legacy': result = recorded_request(action='exportXls', path=str(target), sheets=edit)
                else:
                    opened = recorded_request(action='open', path=str(aclbase))
                    result = recorded_request(action='save', id=opened['id'], path=str(target), stream=(kind == 'streaming'), sheets=edit)
                    assert recorded_request(action='close', id=opened['id'])['ok']
                assert result.get('ok'), (kind, result)
                blocks = [block.splitlines() for block in moves.read_text().split('--\n') if '/.statsdirect-' in block.split('\n', 1)[0]]
                assert len(blocks) == 1, blocks
                return [' '.join(line.split(':')[i] for i in (2, 4, 5)) for line in blocks[0][1:] if not line.startswith('!#acl')]
            combined = folder/'acl-combined'; combined.mkdir()
            add_acl(combined, 'user:nobody deny read,delete,file_inherit'); add_acl(combined, 'group:everyone deny delete,file_inherit')
            (combined/'direct').write_bytes(b''); combined_kernel = acl(combined/'direct')
            try:
                for kind in ('new', 'small', 'streaming', 'legacy'):
                    replaced = folder/f'acl-combined-{kind}.xlsx'; replaced.write_bytes(b'previous'); os.chmod(replaced, 0o644); add_acl(replaced, 'user:nobody deny read,delete')
                    assert at_move(kind, replaced) == ['nobody deny read'] and acl(replaced) == ['user:nobody deny read,delete'], (kind, acl(replaced))
                    fresh = combined/f'new-{kind}.xlsx'
                    assert at_move(kind, fresh) == ['nobody deny,inherited read'] and acl(fresh) == combined_kernel, (kind, acl(fresh), combined_kernel)
            finally:
                recorded.stdin.close(); recorded.wait()
            print('PASS: reliability audit R5: an entry denying reading and deletion together already denies reading when a new, small-patch or streaming workbook save, or an Excel 97-2003 export, is moved into place, replaced or new; the deletion denial, which would stop the move, follows')
            leftovers = [q for path in (folder, combined, *acl_folders.values()) for q in path.iterdir() if q.name.startswith('.statsdirect-')]
            assert not leftovers, leftovers
        finally:
            subprocess.run(['chmod', '-R', '-N', str(folder)], check=False)   # so that the folder can be removed
        print('PASS: reliability audit R5: new, small-patch and streaming workbook saves, and Excel 97-2003 exports of new data or an opened workbook, keep explicit and inherited read denials, add no grant to a file without a list, give a new workbook what its folder passes on, keep the group, and replace nothing (leaving no staged copy) when the group or a deletion denial cannot be honoured or the folder refuses new files')
        # A USB stick or memory card (exFAT or FAT) may have no exclusive move (none on macOS 27; the hosted runner's FAT has one): a
        # new workbook is still saved there, and an existing one
        # replaced (pull request 77's review: the R5 install refused both there, as the move it used is not supported).
        # Two saves of one new workbook name at once (pull request 77's second review). A second engine, whose save
        # STATSDIRECT_SAVE_PAUSE stops at a point (FullEngine/WorkbookIO.cs, TestPause; the points as in Tests/test_data_files.py),
        # lets the main one save there first; it then goes on, and must be refused and leave the main one's workbook.
        def paused_engine(pause, payload):
            engine = subprocess.Popen([sys.argv[1], str(ROOT/'FullEngine/publish/StatsDirectEngine.dylib')], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                      text=True, env=dict(os.environ, TZ='Asia/Kolkata', STATSDIRECT_SAVE_PAUSE=str(pause)))
            engine.stdin.write(json.dumps(payload) + '\n'); engine.stdin.flush()
            return engine
        def finished(engine):
            reply = json.loads(engine.stdout.readline()); engine.stdin.close(); engine.wait(timeout=60)
            return reply
        def one(value):
            return [{'name': 'Data', 'cells': [{'col': 0, 'row': 0, 'text': value, 'kind': 'number'}]}]
        def wait_at(engine, pause, point, where):
            # The save stopped at the point. The driver lives on after it answers, so an answer, not its exit, shows that the
            # save ended without stopping there; the answer is given in full.
            for _ in range(3000):
                if (pause/point).exists(): return
                if engine.poll() is not None or select.select([engine.stdout], [], [], 0)[0]:
                    answer = engine.stdout.readline(); engine.stdin.close(); engine.wait(timeout=60)
                    raise AssertionError((str(where), point, 'the save ended without stopping there', answer, sorted(p.name for p in pause.iterdir())))
                time.sleep(0.02)
            engine.kill(); raise AssertionError((str(where), point, 'no stop and no answer after a minute', sorted(p.name for p in pause.iterdir())))
        def path_taken(where):
            # A new workbook saved there with every point passed at once: 'placing' is reached either way, 'created' only by an
            # exclusive create (Tests/save_volumes.py).
            pause = Path(tempfile.mkdtemp(dir=folder))
            for point in ('accepted', 'placing', 'created'): (pause/f'{point}.go').touch()
            reply = finished(paused_engine(pause, {'action': 'save', 'path': str(where/'path.xlsx'), 'sheets': one('5')}))
            saved = openpyxl.load_workbook(where/'path.xlsx').active['A1'].value if reply.get('ok') else None
            assert saved is not None and float(saved) == 5, (str(where), reply, saved)
            (where/'path.xlsx').unlink(); marks = {p.name for p in pause.iterdir()}
            assert 'placing' in marks, (str(where), sorted(marks))
            return 'created' in marks
        def races(where, points):
            race = where/'race.xlsx'
            for point in points:
                pause = Path(tempfile.mkdtemp(dir=folder))
                for other in {'accepted', 'placing', 'created'} - {point}: (pause/f'{other}.go').touch()
                first = paused_engine(pause, {'action': 'save', 'path': str(race), 'sheets': one('7')})
                wait_at(first, pause, point, where)
                assert request(action='save', path=str(race), sheets=one('8')).get('ok'), (where, point)
                (pause/f'{point}.go').touch()
                reply = finished(first); kept = openpyxl.load_workbook(race).active['A1'].value
                expected = 'replaced or removed the file while it was being saved' if point == 'created' else 'appeared while it was being saved'
                assert not reply.get('ok') and expected in reply.get('error', '') and float(kept) == 8, (where, point, reply, kept)
                assert not [p.name for p in where.iterdir() if p.name.startswith('.statsdirect-')], (where, point, sorted(p.name for p in where.iterdir()))
                race.unlink()
        (folder/'local-race').mkdir()
        assert exclusive_move(folder/'local-race') and not path_taken(folder/'local-race'), "this Mac's own disk did not move a new workbook into place exclusively"
        races(folder/'local-race', ('accepted', 'placing'))
        # Windows 5.4.8's Save As rule (FullEngine/WorkbookIO.cs, ChosenName): a workbook the user agreed to replace is replaced
        # only while it is the version that was there as its name was chosen, whether the app sends that version, as it does when
        # its save panel closes ("existing" and "chosen": Sources/FileReplacement.swift, ChosenName.engineRequest), or the engine
        # looks as the request starts. The save stops just after that look ('accepted'); meanwhile another program saves new
        # contents, changes only the time, changes a large file's time, or removes the file.
        def chosen_of(path):
            info = path.stat()
            return {'size': info.st_size, 'seconds': info.st_mtime_ns // 1_000_000_000, 'nanoseconds': info.st_mtime_ns % 1_000_000_000,
                    'sha256': hashlib.sha256(path.read_bytes()).hexdigest() if info.st_size <= 8 << 20 else None}
        def chosen_case(case, sent):
            target = folder/'local-race'/f'chosen-{case}-{"sent" if sent else "looked"}.xlsx'
            if case == 'large': target.write_bytes(os.urandom(9 << 20))
            else: assert request(action='save', path=str(target), sheets=one('1')).get('ok'), (case, sent)
            payload = {'action': 'save', 'path': str(target), 'sheets': one('2')}
            if sent: payload.update(existing=True, chosen=chosen_of(target))
            pause = Path(tempfile.mkdtemp(dir=folder))
            for other in ('placing', 'created'): (pause/f'{other}.go').touch()
            engine = paused_engine(pause, payload); wait_at(engine, pause, 'accepted', target)
            later = time.time() + 60
            if case == 'contents': assert request(action='save', path=str(target), sheets=one('3')).get('ok'), (case, sent)
            elif case in ('time', 'large'): os.utime(target, (later, later))
            elif case == 'removed': target.unlink()
            (pause/'accepted.go').touch(); reply = finished(engine)
            value = openpyxl.load_workbook(target).active['A1'].value if target.exists() and case != 'large' else None
            return reply, target, value
        for sent in (True, False):
            reply, target, value = chosen_case('same', sent)
            assert reply.get('ok') and float(value) == 2, ('same', sent, reply, value)
            reply, target, value = chosen_case('contents', sent)
            assert not reply.get('ok') and 'because that file changed while it was being saved. The changed file is kept.' in reply.get('error', '') and float(value) == 3, ('contents', sent, reply, value)
            reply, target, value = chosen_case('time', sent)
            assert reply.get('ok') and float(value) == 2, ('time', sent, reply, value)
            reply, target, value = chosen_case('large', sent)
            assert not reply.get('ok') and 'changed while it was being saved' in reply.get('error', '') and target.stat().st_size == 9 << 20, ('large', sent, reply)
            reply, target, value = chosen_case('removed', sent)
            assert reply.get('ok') and float(value) == 2, ('removed', sent, reply, value)
            for case in ('same', 'contents', 'time', 'large', 'removed'): (folder/'local-race'/f'chosen-{case}-{"sent" if sent else "looked"}.xlsx').unlink(missing_ok=True)
        assert not [p.name for p in (folder/'local-race').iterdir() if p.name.startswith('.statsdirect-')], sorted(p.name for p in (folder/'local-race').iterdir())
        print('PASS: Windows 5.4.8 Save As rule (workbooks): a workbook changed while it is saved over is kept, by its contents or, over 8 MB, its size and time; one whose time alone changed is replaced, and one removed meanwhile is added, whether the app sends the version chosen or the engine looks')
        # Windows 5.4.8 (e96e8ed0): on a shared drive that lets you change files but not who may open them, a workbook save goes on
        # where nothing needs copying, and a workbook with rules of its own is left as it is with the message to use Save As
        # (FullEngine/WorkbookIO.cs, RulesSettled). STATSDIRECT_TEST_FIXED_PERMISSIONS refuses every change of a mode or list, as such
        # a drive would, which this Mac cannot otherwise make.
        def fixed(payload):
            engine = subprocess.Popen([sys.argv[1], str(ROOT/'FullEngine/publish/StatsDirectEngine.dylib')], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                      text=True, env=dict(os.environ, TZ='Asia/Kolkata', STATSDIRECT_TEST_FIXED_PERMISSIONS='1'))
            engine.stdin.write(json.dumps(payload) + '\n'); engine.stdin.flush()
            return finished(engine)
        def first(path): return float(openpyxl.load_workbook(path).active['A1'].value)
        share = folder/'fixed-share'; share.mkdir()
        add_acl(share, 'user:nobody deny read,file_inherit,directory_inherit')
        reply = fixed({'action': 'save', 'path': str(share/'added.xlsx'), 'sheets': one('1')})
        assert reply.get('ok') and first(share/'added.xlsx') == 1 and acl(share/'added.xlsx') == [INHERITED_DENY], (reply, acl(share/'added.xlsx'))
        assert request(action='save', path=str(share/'inherited.xlsx'), sheets=one('1')).get('ok') and acl(share/'inherited.xlsx') == [INHERITED_DENY]
        reply = fixed({'action': 'save', 'path': str(share/'inherited.xlsx'), 'sheets': one('2')})
        assert reply.get('ok') and first(share/'inherited.xlsx') == 2 and acl(share/'inherited.xlsx') == [INHERITED_DENY], (reply, acl(share/'inherited.xlsx'))
        assert request(action='save', path=str(share/'own.xlsx'), sheets=one('1')).get('ok')
        add_acl(share/'own.xlsx', DENY); before = acl(share/'own.xlsx')
        reply = fixed({'action': 'save', 'path': str(share/'own.xlsx'), 'sheets': one('2')})
        assert not reply.get('ok') and "because the drive does not let you give the new version that file's own permissions. The file is unchanged. Use Save As" in reply.get('error', '') \
            and first(share/'own.xlsx') == 1 and acl(share/'own.xlsx') == before, (reply, acl(share/'own.xlsx'))
        assert not [p.name for p in share.iterdir() if p.name.startswith('.statsdirect-')], sorted(p.name for p in share.iterdir())
        print("PASS: Windows 5.4.8 shared drives (workbooks): where the drive does not let you change permissions, a new workbook and one with only its folder's rules are saved with the folder's, and one with rules of its own is left as it is, with the message to use Save As")
        # The same folder lock in the engine (Codex, 19 December 2026; see Tests/test_data_files.py): held here, by the folder itself
        # or by the file on this Mac named for a folder that cannot be locked, a workbook save over a file waits and then leaves it.
        import fcntl
        def once(payload, **extra):
            engine = subprocess.Popen([sys.argv[1], str(ROOT/'FullEngine/publish/StatsDirectEngine.dylib')], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                      text=True, env=dict(os.environ, TZ='Asia/Kolkata', **extra))
            engine.stdin.write(json.dumps(payload) + '\n'); engine.stdin.flush()
            return finished(engine)
        held_in = folder/'held'; held_in.mkdir()
        info = os.stat(held_in)
        lock_file = f'/private/tmp/StatsDirect-folder-{os.geteuid()}-{info.st_dev}-{info.st_ino}.lock'
        for kind in ('folder', 'file'):
            extra = {'STATSDIRECT_TEST_NO_FOLDER_LOCKS': '1'} if kind == 'file' else {}
            target = held_in/f'{kind}.xlsx'
            assert request(action='save', path=str(target), sheets=one('1')).get('ok')
            held = os.open(held_in, os.O_RDONLY) if kind == 'folder' else os.open(lock_file, os.O_RDWR | os.O_CREAT | os.O_NOFOLLOW, 0o600)
            fcntl.flock(held, fcntl.LOCK_EX)
            try:
                started = time.time()
                reply = once({'action': 'save', 'path': str(target), 'sheets': one('2')}, **extra)
                assert not reply.get('ok') and 'Another save in the same folder has not finished, so nothing was replaced.' in reply.get('error', '') \
                    and first(target) == 1 and time.time() - started >= 4.5, (kind, reply)
                reply = once({'action': 'save', 'path': str(held_in/f'{kind}-new.xlsx'), 'sheets': one('3')}, **extra)
                assert reply.get('ok') and first(held_in/f'{kind}-new.xlsx') == 3, (kind, reply)
            finally:
                fcntl.flock(held, fcntl.LOCK_UN); os.close(held)
            reply = once({'action': 'save', 'path': str(target), 'sheets': one('2')}, **extra)
            assert reply.get('ok') and first(target) == 2, (kind, reply)
        if os.path.exists(lock_file): os.unlink(lock_file)
        print("PASS: two workbook saves over one file: the engine holds the same folder lock as the app, or on a drive that cannot lock a folder (SMB) the same file on this Mac, waits for another save and then leaves the workbook as it is; a new name needs no lock")
        words = [{'name': 'Data', 'cells': [{'col': c, 'row': r, 'text': ''.join(random.choices(string.ascii_letters, k=100)), 'kind': 'text'} for r in range(1000) for c in range(5)]}]
        assert request(action='save', path=str(folder/'size-probe.xlsx'), sheets=words).get('ok')
        size = (folder/'size-probe.xlsx').stat().st_size
        paths = {}
        for fs in ('ExFAT', 'MS-DOS'):
            image, mount = folder/f'stick-{fs}.dmg', folder/f'stick-{fs}'
            mount.mkdir()
            subprocess.run(['hdiutil', 'create', '-quiet', '-size', '20m', '-fs', fs, '-volname', 'SDSTICK', '-o', str(image)], check=True)
            subprocess.run(['hdiutil', 'attach', '-quiet', '-nobrowse', '-mountpoint', str(mount), str(image)], check=True)
            try:
                small_image(mount); moves = exclusive_move(mount)
                target = mount/'stick.xlsx'
                for value in ('1', '2'):
                    result = request(action='save', path=str(target), sheets=[{'name': 'Data', 'cells': [{'col': 0, 'row': 0, 'text': value, 'kind': 'number'}]}])
                    assert result.get('ok'), (fs, value, result)
                    saved = openpyxl.load_workbook(target).active['A1'].value
                    assert saved is not None and float(saved) == float(value), (fs, value, saved)
                    assert not [p.name for p in mount.iterdir() if p.name.startswith('.statsdirect-')], (fs, sorted(p.name for p in mount.iterdir()))
                # Which way a new workbook is placed there, as the drive itself says (Tests/save_volumes.py): the save must take it.
                created = path_taken(mount); assert created != moves, (fs, moves, created)
                paths[fs] = 'exclusive create' if created else 'exclusive move'
                races(mount, ('accepted', 'placing', 'created') if created else ('accepted', 'placing'))
                if created:
                    # A write that fails part-way, here because the drive is full, removes the incomplete workbook the save
                    # created ('created' was reached), and the save fails.
                    pause = Path(tempfile.mkdtemp(dir=folder))
                    for point in ('accepted', 'placing', 'created'): (pause/f'{point}.go').touch()
                    small_image(mount); space = os.statvfs(mount); (mount/'filler').write_bytes(bytes(space.f_bavail*space.f_frsize - size - size//2))
                    reply = finished(paused_engine(pause, {'action': 'save', 'path': str(mount/'full.xlsx'), 'sheets': words}))
                    assert not reply.get('ok') and (pause/'created').exists() and not (mount/'full.xlsx').exists(), (fs, reply, sorted(p.name for p in mount.iterdir()))
                    assert not [p.name for p in mount.iterdir() if p.name.startswith('.statsdirect-')], (fs, sorted(p.name for p in mount.iterdir()))
                    (mount/'filler').unlink()
            finally:
                if subprocess.run(['hdiutil', 'detach', '-quiet', str(mount)]).returncode: subprocess.run(['hdiutil', 'detach', '-force', '-quiet', str(mount)])
        # The exclusive create is tested on at least one drive: on macOS 27 both need it; on the hosted runner's macOS, exFAT does.
        assert 'exclusive create' in paths.values(), ('neither drive needed the exclusive create, so it was not tested here', paths)
        print('Drives here: ' + ', '.join(f'{fs} {how}' for fs, how in paths.items()))
        print("PASS: pull request 77 checks: each drive is asked whether it moves a file exclusively (Tests/save_volumes.py), and a new workbook takes that way: this Mac's disk moves it exclusively, and the exclusive create, where a drive needs it, is tested on at least one drive")
        print('PASS: pull request 77 review: a new workbook is saved to an exFAT or FAT drive (a USB stick or memory card), and saved over there; no staging folder is left')
        print('PASS: pull request 77 second review: a workbook name that was free when the save was accepted is only ever added: a workbook saved there meanwhile (after the name was accepted, just before the move, or, on a drive without an exclusive move, while the new file is written) is kept and the later save refused; a save that fails part-way on such a drive removes the incomplete file it created')
        # 7. A workbook whose later sheet part is missing leaves no snapshot files behind.
        broken = folder/'broken.xlsx'; book = grid(broken, [[1]]); book.create_sheet('Second'); book.save(broken)
        with zipfile.ZipFile(broken) as src, zipfile.ZipFile(folder/'broken2.xlsx', 'w') as dst:
            for item in src.infolist():
                if item.filename != 'xl/worksheets/sheet2.xml': dst.writestr(item, src.read(item.filename))
        snaps = folder/'snaps'
        reply = request(action='open', path=str(folder/'broken2.xlsx'), snapshot=str(snaps))
        assert 'error' in reply and 'missing' in reply['error'], reply
        assert not list(snaps.glob('*.sdcol'))
        print('PASS: a failed open leaves no snapshot files')
        # 8. Number formats. Each format holds 14:30, 26 hours and minus 1 hour, and its class decides all three cells: a time
        #    of day (a time and no date) is a timespan below one day, a date-time from one day, and a number when negative; an
        #    elapsed time is always a duration; a date is always a date-time, and a number when negative.
        SIGNATURES = {
            'time': [('14:30:00', 'timespan'), ('1900-01-01 02:00:00', 'datetime'), (None, 'number')],
            'date': [(None, 'number'), ('1900-01-01 02:00:00', 'datetime'), (None, 'number')],
            'elapsed': [('14:30:00', 'timespan'), ('1.02:00:00', 'timespan'), ('-01:00:00', 'timespan')],
            'number': [(None, 'number')] * 3}
        FORMATS = [
            # Built-ins (openpyxl writes these codes as their ids): 18 to 21, 45 and 47 times of day, 46 a duration, 14, 16 and 22 dates.
            ('h:mm AM/PM', 'time'), ('h:mm:ss AM/PM', 'time'), ('h:mm', 'time'), ('h:mm:ss', 'time'),
            ('mm:ss', 'time'), ('[h]:mm:ss', 'elapsed'), ('mmss.0', 'time'),
            ('mm-dd-yy', 'date'), ('d-mmm', 'date'), ('m/d/yy h:mm', 'date'), ('General', 'number'), ('0.00', 'number'),
            # Custom codes: m is minutes after an h or before an s, otherwise the month, and never across a ; (each value takes
            # the section that applies to it: h;mm is a time of day for 14:30 and 26 hours, and a month, so a number, for -1 hour). Quoted text,
            # \ escapes, _ and * padding and [...] blocks are not tokens, except [h], [m] and [s].
            ('hh:mm:ss.000', 'time'), ('mm:ss.0', 'time'), ('m:ss', 'time'), ('h:m', 'time'), ('[$-409]h:mm AM/PM;@', 'time'),
            ('[$-F400]h:mm:ss\\ AM/PM', 'time'), ('AM/PM', 'time'), ('"d"h:mm', 'time'), ('\\dh:mm', 'time'), ('*mh:mm', 'time'), ('_mh:mm', 'time'),
            ('[mm]:ss', 'elapsed'), ('[ss].00', 'elapsed'), ('[Red][h]:mm', 'elapsed'),
            ('yyyy-mm-dd', 'date'), ('yyyy-mm-dd hh:mm:ss', 'date'), ('mmmm yyyy', 'date'), ('mm', 'date'), ('mm/dd', 'date'), ('h;mm', 'time'), ('dddd', 'date'),
            ('0.000', 'number'), ('"h:mm"0.0', 'number'), ('0.0\\h', 'number'), ('[Red]0.00;[Blue]-0.00', 'number'), ('#,##0_);[Red]\\(#,##0\\)', 'number'), ('0.00E+00', 'number'),
            # Amendment 3.9: only a bracket holding one of h, m or s alone, repeated, makes a duration, in any case and after a
            # colour. Colours ([Magenta] and [Red] among them), locales and conditions are not tokens, nor is a bracket of two
            # letters or one in quotes.
            ('[hh]:mm:ss', 'elapsed'), ('[m]:ss', 'elapsed'), ('[s]', 'elapsed'), ('[ss].0', 'elapsed'), ('[H]:mm', 'elapsed'), ('[Blue][h]:mm', 'elapsed'),
            ('[Magenta]yyyy-mm-dd', 'date'), ('[magenta]dd/mm/yyyy', 'date'), ('[Magenta]yyyy-mm-dd hh:mm', 'date'), ('[Red]yyyy-mm-dd hh:mm', 'date'),
            ('[$-409]yyyy-mm-dd', 'date'), ('[Red]hh:mm', 'time'), ('[Magenta]hh:mm', 'time'), ('[Magenta]h:mm:ss', 'time'), ('[hm]:ss', 'time'),
            ('[Magenta]0.00', 'number'), ('[>=100]0;0', 'number'), ('[Red][<0]0.0;[Blue]0.0', 'number'), ('"[h]"0.00', 'number'), ('[Magenta]', 'number')]
        # Built-ins openpyxl has no code for. East Asian: 32 and 33 are times of day in every locale that has them; 27 is a date.
        # Thai: 71 to 74, 77 and 81 are dates, 75, 76, 78 and 80 times of day, 79 ([h]:mm:ss) a duration, and 59 to 70 numbers.
        EAST_ASIAN = [('0.0000', 32, 'time'), ('0.00000', 33, 'time'), ('0.000000', 27, 'date'),
                      ('0.0000000', 71, 'date'), ('0.00000000', 77, 'date'), ('0.000000000', 75, 'time'), ('0.0000000000', 78, 'time'),
                      ('0.00000000000', 80, 'time'), ('0.000000000000', 79, 'elapsed'), ('0.0000000000000', 59, 'number')]
        formats = folder/'formats.xlsx'; book = openpyxl.Workbook(); ws = book.active; ws.title = 'Formats'
        for r, code in enumerate([code for code, _ in FORMATS] + [code for code, _, _ in EAST_ASIAN], 1):
            ws.cell(r, 1, code)
            for c, value in enumerate([14.5 / 24, 26 / 24, -1 / 24], 2): ws.cell(r, c, value).number_format = code
        book.save(formats)
        def builtins(xml):
            for code, number, _ in EAST_ASIAN:
                custom = re.search(r'<numFmt numFmtId="(\d+)" formatCode="%s"\s*/>' % re.escape(code), xml).group(1)
                xml = xml.replace('<xf numFmtId="%s"' % custom, '<xf numFmtId="%d"' % number)
            return xml
        rewrite(formats, folder/'formats-builtins.xlsx', 'xl/styles.xml', builtins)
        opened = request(action='open', path=str(folder/'formats-builtins.xlsx')); got = cells(opened)
        for r, (code, kind) in enumerate(FORMATS + [(code, kind) for code, _, kind in EAST_ASIAN]):
            for c, (text, k) in enumerate(SIGNATURES[kind], 1):
                cell = got[(c, r)]
                assert cell['kind'] == k and text in (None, cell['text']), (code, kind, c, cell)
        assert request(action='close', id=opened['id'])['ok']
        print(f'PASS: {len(FORMATS) + len(EAST_ASIAN)} number formats are read as times of day, durations, dates or numbers by Excel\'s minutes-or-months rule; colour codes, locales and conditions make no duration')
        # 9. Values (RULES 3.9 and 3.2): times of day and durations are rounded to the millisecond; serial 60 is 1900-02-29, also
        #    when a value rounds to it; negative dates and times stay numbers; a value that is not a finite number keeps its text;
        #    a formula whose saved result is empty text is marked savedEmpty, and a formula with no saved result is not.
        VALUES = [  # (value, format, text, kind)
            (14.5 / 24, 'h:mm', '14:30:00', 'timespan'),
            ((14.5 * 3600 + 0.5) / 86400, 'h:mm:ss', '14:30:00.5000000', 'timespan'),
            (26 / 24, '[h]:mm:ss', '1.02:00:00', 'timespan'),
            ((14.5 * 3600 + 0.5) / 86400, '[h]:mm:ss', '14:30:00.5000000', 'timespan'),
            (-1 / 24, '[h]:mm:ss', '-01:00:00', 'timespan'),
            (60, 'yyyy-mm-dd', '1900-02-29 00:00:00', 'datetime'),
            (60.5, 'yyyy-mm-dd hh:mm:ss', '1900-02-29 12:00:00', 'datetime'),
            (59, 'yyyy-mm-dd', '1900-02-28 00:00:00', 'datetime'),
            (61, 'yyyy-mm-dd', '1900-03-01 00:00:00', 'datetime'),
            (60.99999999999, 'yyyy-mm-dd hh:mm:ss', '1900-03-01 00:00:00', 'datetime'),
            (59.99999999999, 'yyyy-mm-dd hh:mm:ss', '1900-02-29 00:00:00', 'datetime'),
            (46347, 'yyyy-mm-dd', '2026-11-21 00:00:00', 'datetime'),
            (-1, 'yyyy-mm-dd', '-1', 'number'),
            (-0.25, 'h:mm', '-0.25', 'number'),
            (-0.25, 'yyyy-mm-dd hh:mm', '-0.25', 'number')]
        NONFINITE = ['NaN', 'INF', '-INF', 'Infinity', '-Infinity', '1e999']   # every other one with a date format
        FORMULA = 'IF(A1>0,"",1)'
        FORMULAS = [  # (cell, text, kind, formula, savedEmpty)
            ('<c r="B{r}" t="str"><f>IF(A1&gt;0,"",1)</f><v></v></c>', '', 'blank', FORMULA, True),
            ('<c r="B{r}" t="str"><f>IF(A1&gt;0,"",1)</f><v/></c>', '', 'blank', FORMULA, True),
            ('<c r="B{r}" t="str"><f>IF(A1&gt;0,"",1)</f></c>', '', 'blank', FORMULA, None),   # no saved result
            ('<c r="B{r}"><f>IF(A1&gt;0,"",1)</f><v/></c>', '', 'blank', FORMULA, None),       # as openpyxl writes every formula
            ('<c r="B{r}" t="str"><f>"x"</f><v>x</v></c>', 'x', 'text', '"x"', None)]
        def make_values(path, nonfinite, formulas=FORMULAS):
            source = folder/'values-source.xlsx'; book = openpyxl.Workbook(); ws = book.active; ws.title = 'Values'
            for r, (value, code, _, _) in enumerate(VALUES, 1): ws.cell(r, 1, value).number_format = code
            for r in range(1, len(formulas) + 1): ws.cell(r, 2, 2000 + r)
            for r in range(1, len(nonfinite) + 1): ws.cell(r, 3, 1000 + r).number_format = 'yyyy-mm-dd' if r % 2 else 'General'
            book.save(source)
            def special(xml):
                for r, text in enumerate(nonfinite, 1): xml = xml.replace('<v>%d</v>' % (1000 + r), '<v>%s</v>' % text)
                for r, (cell, *_) in enumerate(formulas, 1): xml = re.sub(r'<c r="B%d"[^>]*>.*?</c>' % r, lambda m: cell.format(r=r), xml, count=1)
                return xml
            rewrite(source, path, 'xl/worksheets/sheet1.xml', special)
        def check_values(reply, nonfinite=NONFINITE):
            got = cells(reply)
            for r, (_, code, text, kind) in enumerate(VALUES):
                assert (got[(0, r)]['text'], got[(0, r)]['kind']) == (text, kind), (code, got[(0, r)])
            for r, text in enumerate(nonfinite): assert (got[(2, r)]['text'], got[(2, r)]['kind']) == (text, 'text'), got[(2, r)]
            return got
        values = folder/'values.xlsx'; make_values(values, NONFINITE)
        opened = request(action='open', path=str(values)); got = check_values(opened)
        for r, (_, text, kind, formula, saved) in enumerate(FORMULAS):
            cell = got[(1, r)]
            assert (cell['text'], cell['kind'], cell['formula'], cell.get('savedEmpty')) == (text, kind, formula, saved), cell
        assert opened['formulaCount'] == len(FORMULAS)
        # The typed snapshot holds the same cells, its extras group carries the flag, and the grid's store reads it.
        typed = request(action='open', path=str(values), snapshot=str(folder/'snapshots'))
        snapshot = typed['sheets'][0]['snapshot']
        assert struct.unpack_from('<I', Path(snapshot).read_bytes(), 12)[0] == 1   # the header's extras flag
        decoded = json.loads(subprocess.check_output([sys.argv[2], str(ROOT/'Tests/decode-snapshot.mjs'), snapshot], text=True))[0]['cells']
        key = lambda c: (c['col'], c['row'])
        assert sorted(decoded, key=key) == sorted(opened['sheets'][0]['cells'], key=key)
        script = ("import fs from 'node:fs';import {decodeSnapshot} from './Grid/snapshot.mjs';import {WorkbookStore} from './Grid/workbook.mjs';"
                  "const s=decodeSnapshot(fs.readFileSync(process.argv[1])).sheets[0];const b=new WorkbookStore();"
                  "b.load({name:'values.xlsx',sheets:[{name:s.name,rows:20,columns:3,columnar:s.columns}]});const st=b.sheets[0].store;"
                  "process.stdout.write(JSON.stringify(Array.from({length:%d},(_,r)=>[st.formula(1,r),st.loaded(1,r)?.savedEmpty??null])));" % len(FORMULAS))
        grid_cells = json.loads(subprocess.check_output([sys.argv[2], '--input-type=module', '-e', script, snapshot], text=True, cwd=ROOT))
        assert grid_cells == [[formula, saved] for _, _, _, formula, saved in FORMULAS], grid_cells
        assert request(action='close', id=typed['id'])['ok']
        print('PASS: times of day, durations, serial 60, negative and non-finite values and saved empty formula results load as RULES 3.9 needs, in the JSON reply, the snapshot and the grid')
        # 10. Save and reopen through the new-workbook writer, the ClosedXML patch and the streaming patch: every value comes back
        #     with its text and kind, also when moved into cells of the General style (each path then adds a date or duration style).
        #     Text a user may type into a date or duration cell is saved as Excel would hold it: 26:00:00 is 26 hours, not the 26
        #     days TimeSpan.Parse reads; R's UTC date-times keep their clock time whatever the time zone; text that is no date or
        #     duration is saved as text rather than failing the save. ClosedXML cannot load a workbook holding NaN, 1e999 or
        #     -Infinity (nor Infinity in a date cell), so that one is saved by the streaming patch instead of failing.
        TYPED = [  # (text typed into a cell of that kind, text and kind after reopening)
            ('26:00:00', 'timespan', '1.02:00:00', 'timespan'),
            # A duration of more days than 9999-12-31's serial, of either sign, would reopen as a number (RULES 3.9, as agreed with
            # Windows on 21 November 2026), so it is saved as its text.
            ('3000000.00:00:00', 'timespan', '3000000.00:00:00', 'text'),
            ('-3000000.00:00:00', 'timespan', '-3000000.00:00:00', 'text'),
            ('2958465.06:00:00', 'timespan', '2958465.06:00:00', 'text'),
            ('2958465.00:00:00', 'timespan', '2958465.00:00:00', 'timespan'),
            ('-2958465.00:00:00', 'timespan', '-2958465.00:00:00', 'timespan'),
            ('-1.02:00:00.25', 'timespan', '-1.02:00:00.2500000', 'timespan'),
            ('1900-02-29 06:00:00', 'datetime', '1900-02-29 06:00:00', 'datetime'),
            ('1900-02-29', 'datetime', '1900-02-29 00:00:00', 'datetime'),
            ('2026-07-01T14:30:00.123456Z', 'datetime', '2026-07-01 14:30:00.123', 'datetime'),
            ('2026-02-30', 'datetime', '2026-02-30', 'text'),
            ('25:61:00', 'timespan', '25:61:00', 'text'),
            # A date before the first day of the date system (1900-01-01, serial 1; Excel shows serial 0 as 1900-01-00) has no
            # serial Excel shows as a date (it reopens as a number, RULES 3.9), so it is saved as its text, an R Date from 1850 among them.
            ('1899-12-31', 'datetime', '1899-12-31', 'text'),
            ('1900-01-01', 'datetime', '1900-01-01 00:00:00', 'datetime'),
            ('1899-12-30', 'datetime', '1899-12-30', 'text'),
            ('1899-12-30 12:00:00', 'datetime', '1899-12-30 12:00:00', 'text'),
            ('1850-01-01', 'datetime', '1850-01-01', 'text'),
            ('1850-01-01T00:00:00.000000Z', 'datetime', '1850-01-01T00:00:00.000000Z', 'text')]
        typed_cells = [{'col': 8, 'row': r, 'text': text, 'kind': kind} for r, (text, kind, _, _) in enumerate(TYPED)]
        def edits_of(reply):
            value_cells = [c for c in reply['sheets'][0]['cells'] if not c['formula']]
            moved = [dict(c, col=c['col'] + 4) for c in value_cells]
            return moved, [{'name': 'Values', 'cells': value_cells + moved + typed_cells}]
        def check_round_trip(path, label, moved, formulas, nonfinite=NONFINITE):
            back = request(action='open', path=str(path)); got = check_values(back, nonfinite)
            for c in moved: assert (got[(c['col'], c['row'])]['text'], got[(c['col'], c['row'])]['kind']) == (c['text'], c['kind']), (label, c, got[(c['col'], c['row'])])
            for r, (_, _, text, kind) in enumerate(TYPED): assert (got[(8, r)]['text'], got[(8, r)]['kind']) == (text, kind), (label, TYPED[r], got[(8, r)])
            for r, expected in enumerate(formulas):
                cell = got[(1, r)]
                assert (cell['text'], cell['kind'], cell['formula'], cell.get('savedEmpty')) == expected, (label, cell)
            assert request(action='close', id=back['id'])['ok']
        moved, edits = edits_of(opened)
        new = folder/'values-new.xlsx'
        result = request(action='save', path=str(new), sheets=edits)
        assert result.get('ok'), result
        check_round_trip(new, 'new workbook', moved, [])   # a new workbook holds values only
        # The streaming patch drops every saved formula result for Excel to recalculate, also when it stands in for ClosedXML.
        uncached = [('', 'blank', formula, None) for _, _, _, formula, _ in FORMULAS]
        for stream in (True, False):
            out = folder/f'values-patched-{stream}.xlsx'
            result = request(action='save', id=opened['id'], path=str(out), stream=stream, sheets=edits)
            assert result.get('ok') and result['recalculated'] is False and result['uncachedFormulas'] == len(FORMULAS), (stream, result)
            check_round_trip(out, f'streaming patch, stream={stream}', moved, uncached)
        assert request(action='close', id=opened['id'])['ok']
        # Even a workbook ClosedXML can load is saved by streaming when it contains formulas.
        READABLE = ['INF', '-INF']   # ClosedXML 0.105 loads these, which .NET does not read as numbers, in any style
        readable = folder/'values-readable.xlsx'; make_values(readable, READABLE)
        opened = request(action='open', path=str(readable)); check_values(opened, READABLE)
        moved, edits = edits_of(opened)
        out = folder/'values-unsaved-results.xlsx'
        result = request(action='save', id=opened['id'], path=str(out), sheets=edits)
        assert result.get('ok') and result['recalculated'] is False and result['uncachedFormulas'] == len(FORMULAS), result
        check_round_trip(out, 'streaming patch for formulas without saved results', moved, uncached, READABLE)
        assert request(action='close', id=opened['id'])['ok']
        # Saved empty strings are kept in unedited copies and cleared like numeric caches after an edit.
        SAVED = [f for f in FORMULAS if f[4] or f[3] != FORMULA]
        assert len(SAVED) == 3
        verified = folder/'values-verified.xlsx'; make_values(verified, READABLE, SAVED)
        opened = request(action='open', path=str(verified)); check_values(opened, READABLE)
        moved, edits = edits_of(opened)
        out = folder/'values-byte-copy.xlsx'
        result = request(action='save', id=opened['id'], path=str(out), sheets=[{'name':'Values','cells':[]}])
        assert result.get('ok') and result['recalculated'] is False and result['uncachedFormulas'] == 0, result
        assert out.read_bytes() == verified.read_bytes()
        out = folder/'values-edited.xlsx'
        result = request(action='save', id=opened['id'], path=str(out), sheets=edits)
        assert result.get('ok') and result['recalculated'] is False and result['uncachedFormulas'] == len(SAVED), result
        cleared = [('', 'blank', formula, None) for _, _, _, formula, _ in SAVED]
        check_round_trip(out, 'edit after all results were saved', moved, cleared, READABLE)
        assert request(action='close', id=opened['id'])['ok']
        print('PASS: dates (1900-02-29 included), times of day and durations keep their text and kind through new, copied and edited workbooks; typed 26:00:00, R date-times and impossible dates save correctly, and dates before 1900-01-01 and durations beyond 9999-12-31 as text; a workbook ClosedXML cannot load is saved by streaming')
        # 11. The 1904 date system: a time of day is still a time, serial 0 is 1904-01-01, 60 is an ordinary day, a negative date
        #     stays a number, and 1900-02-29 is no date at all. A workbook without saved empty results has no extras group.
        MAC = [(14.5 / 24, 'h:mm', '14:30:00', 'timespan'), (0, 'yyyy-mm-dd', '1904-01-01 00:00:00', 'datetime'),
               (0.5, 'yyyy-mm-dd hh:mm', '1904-01-01 12:00:00', 'datetime'), (60, 'yyyy-mm-dd', '1904-03-01 00:00:00', 'datetime'),
               (-1, 'yyyy-mm-dd', '-1', 'number'), (26 / 24, '[h]:mm:ss', '1.02:00:00', 'timespan')]
        mac = folder/'times1904.xlsx'; book = openpyxl.Workbook(); book.epoch = CALENDAR_MAC_1904; ws = book.active; ws.title = 'Mac'
        for r, (value, code, _, _) in enumerate(MAC, 1): ws.cell(r, 1, value).number_format = code
        book.save(mac)
        opened = request(action='open', path=str(mac), snapshot=str(folder/'snapshots'))
        assert struct.unpack_from('<I', Path(opened['sheets'][0]['snapshot']).read_bytes(), 12)[0] == 0
        decoded = json.loads(subprocess.check_output([sys.argv[2], str(ROOT/'Tests/decode-snapshot.mjs'), opened['sheets'][0]['snapshot']], text=True))[0]['cells']
        assert [(c['text'], c['kind']) for c in sorted(decoded, key=lambda c: c['row'])] == [(text, kind) for _, _, text, kind in MAC], decoded
        mac_cells = [{'col': 0, 'row': r, 'text': text, 'kind': kind} for r, (_, _, text, kind) in enumerate(MAC)]
        mac_typed = [{'col': 1, 'row': 0, 'text': '1900-02-29', 'kind': 'datetime'}, {'col': 1, 'row': 1, 'text': '1904-01-01 06:00:00', 'kind': 'datetime'},
                     {'col': 1, 'row': 2, 'text': '1903-12-31', 'kind': 'datetime'}]
        # A new workbook uses the 1900 system, where 1900-02-29 is Excel's day 60 and 1903-12-31 an ordinary day; in the 1904
        # system 1903-12-31 is before the first day, so it is saved as its text.
        for n, (label, kwargs, leap_day, before) in enumerate([('new workbook', {}, ('1900-02-29 00:00:00', 'datetime'), ('1903-12-31 00:00:00', 'datetime')),
                                                               ('ClosedXML patch', {'id': opened['id']}, ('1900-02-29', 'text'), ('1903-12-31', 'text')),
                                                               ('streaming patch', {'id': opened['id'], 'stream': True}, ('1900-02-29', 'text'), ('1903-12-31', 'text'))]):
            out = folder/f'times1904-{n}.xlsx'
            result = request(action='save', path=str(out), sheets=[{'name': 'Mac', 'cells': mac_cells + [dict(c, col=c['col'] + 2) for c in mac_cells] + mac_typed}], **kwargs)
            assert result.get('ok'), (label, result)
            back = request(action='open', path=str(out)); got = cells(back)
            for c in mac_cells:
                for col in (0, 2): assert (got[(col, c['row'])]['text'], got[(col, c['row'])]['kind']) == (c['text'], c['kind']), (label, col, c, got[(col, c['row'])])
            assert (got[(1, 0)]['text'], got[(1, 0)]['kind']) == leap_day, (label, got[(1, 0)])
            assert (got[(1, 1)]['text'], got[(1, 1)]['kind']) == ('1904-01-01 06:00:00', 'datetime'), (label, got[(1, 1)])
            assert (got[(1, 2)]['text'], got[(1, 2)]['kind']) == before, (label, got[(1, 2)])
            assert request(action='close', id=back['id'])['ok']
        assert request(action='close', id=opened['id'])['ok']
        print('PASS: 1904-system times of day, dates from 1904-01-01 and negative dates load and survive all three save paths; 1900-02-29 is no date there, and 1903-12-31 is saved as text')
        # 12. Amendment 3.9 at the ends of the calendar, in both date systems, with the answers agreed with Windows on 21 November
        #     2026. 9999-12-31 is the last day of either system (serial 2,958,465 in the 1900 system, 2,957,003 in the 1904
        #     system). A duration of more days than that, of either sign, is a number, judged on the value itself. A value in a
        #     time format from 0 up to one day is a time of day, judged on the value itself and only then rounded, so 0.999999999
        #     reads 1.00:00:00 (24:00:00 in R). A date or date-time beyond the last day, or before the first day of its system, is
        #     a number, judged rounded to the millisecond, as its text is. Every rounding is half away from zero. Every value is
        #     then saved, as it is and moved into a cell of the General style, through new, copied and edited workbooks and reopened. A
        #     time of day that rounds to a whole day is saved as 1, which its time format would hold as a date-time (a value of one
        #     day or more in a format with no date), so it takes a duration format and stays 1.00:00:00.
        HALF_MS = 5.787037037037037e-09   # half a millisecond exactly: times 86,400,000 it is 0.5 in IEEE doubles
        sys.path.insert(0, str(ROOT / 'Tests'))
        from excel_writers import write_xlsx
        EDGES = {
            False: [(2958465, 'yyyy-mm-dd', '9999-12-31 00:00:00', 'datetime'), (2958465.5, 'yyyy-mm-dd hh:mm', '9999-12-31 12:00:00', 'datetime'),
                    (2958465.25, 'h:mm', '9999-12-31 06:00:00', 'datetime'), (2958465, '[h]:mm:ss', '2958465.00:00:00', 'timespan'),
                    (2958466, 'yyyy-mm-dd', '2958466', 'number'), (2958466, 'h:mm', '2958466', 'number'), (2958466, '[h]:mm:ss', '2958466', 'number'),
                    (2958465.9999999995, 'yyyy-mm-dd hh:mm:ss', '2958465.9999999995', 'number'),   # rounds to 10000-01-01
                    (2958465.9999999995, '[h]:mm:ss', '2958465.9999999995', 'number'),
                    (2958465.25, '[h]:mm:ss', '2958465.25', 'number'), (-2958465, '[h]:mm:ss', '-2958465.00:00:00', 'timespan'),
                    (-2958465.25, '[h]:mm:ss', '-2958465.25', 'number'),
                    (3000000, '[h]:mm:ss', '3000000', 'number'), (-3000000, '[h]:mm:ss', '-3000000', 'number'),
                    (-1, 'yyyy-mm-dd', '-1', 'number'), (-0.0000001, 'h:mm:ss', '-1e-7', 'number'),
                    (0, 'yyyy-mm-dd', '0', 'number'), (0.5, 'yyyy-mm-dd hh:mm', '0.5', 'number'), (0.25, 'h:mm', '06:00:00', 'timespan'),
                    (1, 'yyyy-mm-dd', '1900-01-01 00:00:00', 'datetime'),
                    (0.9999999999, 'h:mm:ss', '1.00:00:00', 'timespan'),
                    (0.999999999, 'h:mm:ss', '1.00:00:00', 'timespan'),
                    (0.9999999999, 'yyyy-mm-dd hh:mm:ss', '1900-01-01 00:00:00', 'datetime'),
                    (HALF_MS, '[h]:mm:ss', '00:00:00.0010000', 'timespan'), (-HALF_MS, '[h]:mm:ss', '-00:00:00.0010000', 'timespan'),
                    (HALF_MS, 'h:mm:ss', '00:00:00.0010000', 'timespan'), (5 * HALF_MS, '[h]:mm:ss', '00:00:00.0030000', 'timespan')],
            True: [(2957003, 'yyyy-mm-dd', '9999-12-31 00:00:00', 'datetime'), (2957003.75, 'yyyy-mm-dd hh:mm', '9999-12-31 18:00:00', 'datetime'),
                   (2957003, '[h]:mm:ss', '2957003.00:00:00', 'timespan'), (2957004, 'yyyy-mm-dd', '2957004', 'number'),
                   (2957004, 'h:mm', '2957004', 'number'), (2957004, '[h]:mm:ss', '2957004', 'number'), (2958465, 'yyyy-mm-dd', '2958465', 'number'),
                   (2957003.25, '[h]:mm:ss', '2957003.25', 'number'), (-2957003, '[h]:mm:ss', '-2957003.00:00:00', 'timespan'),
                   (-2957004, '[h]:mm:ss', '-2957004', 'number'), (2958465, '[h]:mm:ss', '2958465', 'number'),
                   (3000000, '[h]:mm:ss', '3000000', 'number'), (-1, 'yyyy-mm-dd', '-1', 'number'), (-0.25, 'h:mm', '-0.25', 'number'),
                   (0, 'yyyy-mm-dd', '1904-01-01 00:00:00', 'datetime'), (0.6041666666666666, 'h:mm', '14:30:00', 'timespan'),
                   (0.9999999999, 'h:mm:ss', '1.00:00:00', 'timespan'),
                   (0.999999999, 'h:mm:ss', '1.00:00:00', 'timespan'),
                   (0.9999999999, 'yyyy-mm-dd hh:mm:ss', '1904-01-02 00:00:00', 'datetime'),
                   (HALF_MS, '[h]:mm:ss', '00:00:00.0010000', 'timespan'), (-HALF_MS, '[h]:mm:ss', '-00:00:00.0010000', 'timespan')]}
        for date1904, edges in EDGES.items():
            system = '1904' if date1904 else '1900'
            book = folder/f'edges-{system}.xlsx'
            write_xlsx(book, [('Edges', [(r, 0, value, code) for r, (value, code, _, _) in enumerate(edges)])], date1904=date1904)
            opened = request(action='open', path=str(book), snapshot=str(folder/'snapshots'))
            assert 'error' not in opened, (system, opened)
            decoded = json.loads(subprocess.check_output([sys.argv[2], str(ROOT/'Tests/decode-snapshot.mjs'), opened['sheets'][0]['snapshot']], text=True))[0]['cells']
            got = {c['row']: (c['text'], c['kind']) for c in decoded}
            for r, (value, code, text, kind) in enumerate(edges): assert got[r] == (text, kind), (system, value, code, got[r])
            edits = [{'col': c['col'] + d, 'row': c['row'], 'text': c['text'], 'kind': c['kind']} for c in decoded for d in (0, 2)]
            for label, kwargs in [('new workbook', {}), ('ClosedXML patch', {'id': opened['id']}), ('streaming patch', {'id': opened['id'], 'stream': True})]:
                out = folder/f'edges-{system}-{label.split()[0]}.xlsx'
                result = request(action='save', path=str(out), sheets=[{'name': 'Edges', 'cells': edits}], **kwargs)
                assert result.get('ok'), (system, label, result)
                back = request(action='open', path=str(out)); again = cells(back)
                for e in edits:
                    assert (again[(e['col'], e['row'])]['text'], again[(e['col'], e['row'])]['kind']) == (e['text'], e['kind']), (system, label, e, again[(e['col'], e['row'])])
                assert request(action='close', id=back['id'])['ok']
            assert request(action='close', id=opened['id'])['ok']
        print('PASS: values beyond 9999-12-31 or before the date system are numbers, durations of either sign by their value, and 9999-12-31 is a date, in both date systems; a time of day is judged on its value, then rounded half away from zero; each survives all three save paths')
        # 13. A number format ending in an unclosed [ (another program can write "0.00[") no longer fails the whole workbook: the
        #     bracket runs to the end of the code. The workbook opens, classes each cell and saves through the streaming patch,
        #     which reads the styles again.
        MALFORMED = [('0.00[', '0.25', 'number'), ('[', '0.25', 'number'), ('h:mm[', '06:00:00', 'timespan'),
                     ('yyyy-mm-dd[', '0.25', 'number'), ('[h', '06:00:00', 'timespan'), ('[$-409', '0.25', 'number')]
        book = folder/'malformed.xlsx'
        write_xlsx(book, [('Codes', [(r, 0, 0.25, code) for r, (code, _, _) in enumerate(MALFORMED)])])
        opened = request(action='open', path=str(book)); assert 'error' not in opened, opened
        got = cells(opened)
        for r, (code, text, kind) in enumerate(MALFORMED): assert (got[(0, r)]['text'], got[(0, r)]['kind']) == (text, kind), (code, got[(0, r)])
        out = folder/'malformed-patched.xlsx'
        result = request(action='save', id=opened['id'], path=str(out), stream=True, sheets=[{'name': 'Codes', 'cells': [{'col': 1, 'row': 0, 'text': '7', 'kind': 'number'}]}])
        assert result.get('ok'), result
        back = request(action='open', path=str(out)); assert cells(back)[(1, 0)]['text'] == '7' and len(cells(back)) == len(MALFORMED) + 1, back
        assert request(action='close', id=back['id'])['ok'] and request(action='close', id=opened['id'])['ok']
        print('PASS: number formats ending in an unclosed [ open, class their cells and save')
        # 13b. Only the section of a number format that applies to the value counts (RULES 3.9, amendment 1): with a condition
        #     in the first or second section, the first section whose condition holds, else the first without one; without
        #     conditions, the first for a positive value, the second for a negative one, the third for zero, where they exist.
        SECTIONS = [(46123, '[Magenta]yyyy-mm-dd;[h]:mm', '2026-04-11 00:00:00', 'datetime'),   # Codex's case: [h] is only the negative section
                    (-1.5, '[h]:mm;yyyy-mm-dd', '-1.5', 'number'),                             # a negative value in a date section
                    (1.5, '[h]:mm;yyyy-mm-dd', '1.12:00:00', 'timespan'),
                    (0, 'yyyy-mm-dd;0.00;[h]:mm', '00:00:00', 'timespan'),                     # zero takes the third section
                    (0, '[h]:mm;0.00', '00:00:00', 'timespan'),                                # with no third, zero takes the first
                    (-0.25, 'h:mm', '-0.25', 'number'),                                        # with no second, a negative takes the first
                    (150, '[>=100]yyyy-mm-dd;0.00', '1900-05-29 00:00:00', 'datetime'),        # its condition holds
                    (50, '[>=100]yyyy-mm-dd;0.00', '50', 'number'),                            # it does not: the first section without one
                    (-5, '[<0][h]:mm;yyyy-mm-dd', '-5.00:00:00', 'timespan'),
                    (0.25, '"a;b" h:mm;yyyy-mm-dd', '06:00:00', 'timespan'),                   # a quoted ; does not end a section
                    (0.25, 'h\\;mm;yyyy-mm-dd', '06:00:00', 'timespan'),                     # nor does an escaped one
                    # Amendment 2, as Excel: a section without a condition keeps its role (the first for positive values, the
                    # second for negative ones); the first applies where it can, then the second, then the third; of only two
                    # sections the second applies wherever the first does not; a quoted [>10] is text, not a condition.
                    (5.5, '[>10]yyyy-mm-dd;[h]:mm;0.00', '5.5', 'number'),                      # neither the first nor the second: the third
                    (-3, '[>10]0.00;yyyy-mm-dd;[h]:mm', '-3', 'number'),                       # the second, a date, so a negative date is a number
                    (0.5, '[>10]0.00;[<1]h:mm;yyyy-mm-dd', '12:00:00', 'timespan'),           # the second's condition holds
                    (1.25, '[<1]0.00;[h]:mm', '1.06:00:00', 'timespan'),                       # of two, the second wherever the first does not apply
                    (5.5, '"[>10]"yyyy-mm-dd;[h]:mm;0;@', '1900-01-05 12:00:00', 'datetime'), # a quoted condition is text
                    (0, '0.00;[<5]h:mm;yyyy-mm-dd', '00:00:00', 'timespan'),                   # zero is not positive, so the second's condition decides
                    (0.5, '0.00;[<5]h:mm;yyyy-mm-dd', '0.5', 'number')]                        # a positive value takes the first
        book = folder/'sections.xlsx'
        write_xlsx(book, [('Sections', [(r, 0, value, code) for r, (value, code, _, _) in enumerate(SECTIONS)])])
        opened = request(action='open', path=str(book)); assert 'error' not in opened, opened
        got = cells(opened)
        for r, (value, code, text, kind) in enumerate(SECTIONS): assert (got[(0, r)]['text'], got[(0, r)]['kind']) == (text, kind), (value, code, got[(0, r)])
        assert request(action='close', id=opened['id'])['ok']
        print(f'PASS: {len(SECTIONS)} values class by the section of their number format that applies to them')
        # 14. ISO 8601 cells (t="d"), as SheetJS writes dates with cellDates and openpyxl with iso_dates: the clock time is the
        #     one written, a trailing Z or an offset read as UTC and never moved into this Mac's zone (the driver runs in
        #     Asia/Kolkata), rounded to the millisecond, half away from zero; a time with no date is a time of day (RULES 3.9),
        #     judged before it is rounded, so 23:59:59.9996 is 1.00:00:00 in either date system; other text stays text.
        ISO = [('2026-11-21T10:00:00.000Z', None, '2026-11-21 10:00:00', 'datetime'), ('2026-11-21T10:00:00', None, '2026-11-21 10:00:00', 'datetime'),
               ('2026-11-21T10:00:00+05:30', None, '2026-11-21 04:30:00', 'datetime'), ('2026-11-21', 'yyyy-mm-dd', '2026-11-21 00:00:00', 'datetime'),
               ('2026-07-01T14:30:00.1234567Z', None, '2026-07-01 14:30:00.123', 'datetime'), ('1850-01-01', 'yyyy-mm-dd', '1850-01-01 00:00:00', 'datetime'),
               ('14:30:00', 'hh:mm:ss', '14:30:00', 'timespan'), ('14:30:00.5', 'hh:mm:ss', '14:30:00.5000000', 'timespan'), ('not a date', None, 'not a date', 'text'),
               ('0001-01-01T10:00:00', None, '0001-01-01 10:00:00', 'datetime'), ('0001-01-01', 'yyyy-mm-dd', '0001-01-01 00:00:00', 'datetime'),
               ('23:59:59.9996', 'hh:mm:ss', '1.00:00:00', 'timespan'), ('00:00:00.0005', 'hh:mm:ss', '00:00:00.0010000', 'timespan'),
               ('2026-11-21T10:00:00.0005Z', None, '2026-11-21 10:00:00.001', 'datetime')]
        for date1904 in (False, True):
            book = folder/f'iso-{date1904}.xlsx'
            write_xlsx(book, [('Iso', [(r, 0, ('iso', value), code) for r, (value, code, _, _) in enumerate(ISO)])], date1904=date1904)
            opened = request(action='open', path=str(book)); got = cells(opened)
            for r, (value, _, text, kind) in enumerate(ISO): assert (got[(0, r)]['text'], got[(0, r)]['kind']) == (text, kind), (date1904, value, got[(0, r)])
            assert request(action='close', id=opened['id'])['ok']
        print('PASS: ISO 8601 cells keep the clock time written, whatever the zone, and a time with no date is a time of day')
        # 15. A source that is old, read-only and locked in the Finder. The private copy taken at open and every saved file are
        #     new files holding the workbook's bytes, not file-system copies that carry the date, the permission and the lock:
        #     no save fails or leaves a locked temporary file, and a saved file is dated now and can be written to.
        import shutil, stat, time
        locked = folder/'locked.xlsx'; shutil.copyfile(verified, locked)
        os.utime(locked, (978350400, 978350400)); os.chmod(locked, 0o444); os.chflags(locked, stat.UF_IMMUTABLE)
        try:
            copies = folder/'locked-snapshots'
            opened = request(action='open', path=str(locked), snapshot=str(copies)); assert 'error' not in opened, opened
            private = list(copies.glob('statsdirect-workbook-*.xlsx'))
            assert len(private) == 1 and not private[0].stat().st_flags & stat.UF_IMMUTABLE and private[0].stat().st_mode & 0o200, private
            edit = [{'name': 'Values', 'cells': [{'col': 9, 'row': 30, 'text': '5', 'kind': 'number'}]}]
            unchanged = [{'name': 'Values', 'cells': []}]
            for label, cells, stream in (('unedited', unchanged, False), ('edited', edit, False), ('edited-stream', edit, True)):
                out = folder/f'locked-{label}.xlsx'
                result = request(action='save', id=opened['id'], path=str(out), sheets=cells, stream=stream)
                assert result.get('ok'), (label, result)
                made = out.stat()
                assert not made.st_flags & stat.UF_IMMUTABLE and made.st_mode & 0o200 and made.st_mtime > time.time() - 600, (label, made)
                if label == 'unedited': assert out.read_bytes() == locked.read_bytes()
            assert not list(folder.glob('*.tmp*')), list(folder.glob('*.tmp*'))
            assert request(action='close', id=opened['id'])['ok'] and not list(copies.glob('statsdirect-workbook-*.xlsx'))
        finally:
            os.chflags(locked, 0); os.chmod(locked, 0o644)
        print('PASS: an old, read-only, Finder-locked workbook opens and saves, unedited and edited, as new unlocked files dated now')
        # 16. A workbook only its owner may read stays so: in the private copy, and saved unedited, edited and streamed.
        #     One that others may read stays readable by them.
        for mode in (0o600, 0o640, 0o644):
            source = folder/f'mode-{mode:o}.xlsx'; shutil.copyfile(verified, source); os.chmod(source, mode)
            copies = folder/f'mode-{mode:o}-snapshots'
            opened = request(action='open', path=str(source), snapshot=str(copies)); assert 'error' not in opened, opened
            private = list(copies.glob('statsdirect-workbook-*.xlsx'))
            assert len(private) == 1 and stat.S_IMODE(private[0].stat().st_mode) == mode, (oct(mode), private)
            for label, cells, stream in (('unedited', unchanged, False), ('edited', edit, False), ('edited-stream', edit, True)):
                out = folder/f'mode-{mode:o}-{label}.xlsx'
                result = request(action='save', id=opened['id'], path=str(out), sheets=cells, stream=stream)
                assert result.get('ok') and stat.S_IMODE(out.stat().st_mode) == mode, (oct(mode), label, result, oct(out.stat().st_mode))
            assert request(action='close', id=opened['id'])['ok']
        print('PASS: a workbook keeps who may read and write it through the private copy and every save')
        # 17. Replacing an existing workbook cannot widen its permissions. A formula-free
        #     source exercises the unchanged, ClosedXML and forced streaming save paths.
        for source_mode in (0o644, 0o664):
            source = folder/f'overwrite-source-{source_mode:o}.xlsx'
            shutil.copyfile(plain, source)
            source.chmod(source_mode)
            opened = request(action='open', path=str(source))
            assert 'error' not in opened, opened
            edited_data = [{'name': 'Data', 'cells': [{'col': 0, 'row': 0, 'text': '789', 'kind': 'number'}]}]
            unedited_data = [{'name': 'Data', 'cells': []}]
            for target_mode in (0o600, 0o640):
                for label, save_data, stream in (('unedited', unedited_data, False), ('edited', edited_data, False),
                                                ('streamed', edited_data, True)):
                    out = folder/f'overwrite-{source_mode:o}-{target_mode:o}-{label}.xlsx'
                    out.write_bytes(b'previous destination')
                    out.chmod(target_mode)
                    result = request(action='save', id=opened['id'], path=str(out), sheets=save_data, stream=stream)
                    assert result.get('ok') and zipfile.is_zipfile(out), result
                    saved_mode = stat.S_IMODE(out.stat().st_mode)
                    assert saved_mode == target_mode, (oct(source_mode), oct(target_mode), label, oct(saved_mode))
            assert request(action='close', id=opened['id'])['ok']
        print('PASS: unchanged, edited and streamed saves preserve a more restrictive existing destination mode')
        # Formula-region caches must also stay safe through Save As/reopen, not only the initial import.
        from excel_formula_region_save import check_formula_region_saves
        check_formula_region_saves(request, sys.argv[2], folder)
        # And a formula calling a function ClosedXML lacks must not come back from the default save as its #NAME? or an
        # IFERROR, ISERROR or IFNA fallback built on it.
        from excel_closedxml_functions_save import check_closedxml_function_saves
        check_closedxml_function_saves(request, sys.argv[2], folder)
finally:
    driver.stdin.close(); driver.wait(timeout=15)
