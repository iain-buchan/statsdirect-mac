"""Read Excel formats through the real native bridge; independently check exported data.

python3 Tests/test_excel_compatibility.py <workbook-driver> <node>
"""
import datetime
import hashlib
import json
import re
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from zipfile import ZipFile, ZIP_DEFLATED
import openpyxl
from openpyxl.worksheet.table import Table
from openpyxl.worksheet.datavalidation import DataValidation
from openpyxl.workbook.defined_name import DefinedName

ROOT = Path(__file__).resolve().parents[1]
FIXTURES = ROOT / 'Tests/Fixtures/Excel'
driver = subprocess.Popen([sys.argv[1], str(ROOT / 'FullEngine/publish/StatsDirectEngine.dylib')],
                          stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)

def request(**payload):
    driver.stdin.write(json.dumps(payload) + '\n'); driver.stdin.flush()
    return json.loads(driver.stdout.readline())

def opened(path, **kwargs):
    reply = request(action='open', path=str(path), **kwargs)
    assert 'error' not in reply, (str(path), reply)
    return reply

def close(reply):
    assert request(action='close', id=reply['id'])['ok']

def values(reply, sheet=0):
    return {(c['col'], c['row']): (c['text'], c['kind']) for c in reply['sheets'][sheet]['cells']}

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def independent_values(path):
    result = {}
    for row in openpyxl.load_workbook(path, data_only=True).active:
        for c in row:
            if c.value is not None: result[(c.column - 1, c.row - 1)] = c.value
    return result

def exported(reply):
    # Exercise the grid model: data copies have an ID for lifetime/save protection,
    # but must export ALL cells, not just changes as a preserving XLSX edit does.
    script = "import fs from 'node:fs';import {WorkbookStore} from './Grid/workbook.mjs';const b=new WorkbookStore();b.load(JSON.parse(fs.readFileSync(0,'utf8')));process.stdout.write(JSON.stringify(b.export()));"
    return json.loads(subprocess.check_output([sys.argv[2], '--input-type=module', '-e', script],
        input=json.dumps(reply), text=True, cwd=ROOT))

def variant(source, target, content_type=None, transform=None):
    with ZipFile(source) as src, ZipFile(target, 'w', ZIP_DEFLATED) as dst:
        for item in src.infolist():
            data = src.read(item.filename)
            if item.filename == '[Content_Types].xml' and content_type:
                data = data.replace(b'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml', content_type.encode())
            if transform: data = transform(item.filename, data)
            dst.writestr(item, data)

try:
    with tempfile.TemporaryDirectory() as folder:
        folder = Path(folder)
        privacy = openpyxl.Workbook()
        sheet = privacy.active
        sheet.append(["Sample", "Reading", "Hidden"])
        for i in range(1,6): sheet.append([i, i * 3, i * 7])
        sheet.column_dimensions["C"].hidden = True
        sheet.row_dimensions[3].hidden = sheet.row_dimensions[4].hidden = True
        sheet.auto_filter.ref = "A1:C6"
        sheet.auto_filter.add_filter_column(0, ["1", "4", "5"])
        source = folder / "hidden.xlsx"
        privacy.save(source)
        for params in ({}, {"snapshot":str(folder / "hidden-snapshots")}):
            reply = opened(source, **params)
            spans = reply["sheets"][0]["hiddenSpans"]
            assert spans == [{"columns":True, "first":2, "last":2}, {"columns":False, "first":2, "last":3}], spans
            close(reply)
        print("PASS: hidden columns and filtered rows carried in ordinary and snapshot workbook reads")
        # Rows hidden by default (every row below the data hidden, say): Excel then writes out only the rows that are shown, so a
        # row that the file does not write is hidden. A default height of nothing says the same, and hides a row written without one.
        plain = openpyxl.Workbook(); sheet = plain.active
        for i in range(1, 7): sheet.append([i])
        plain.save(folder / 'shown.xlsx')
        def by_default(form):
            def change(name, data):
                if name != 'xl/worksheets/sheet1.xml': return data
                text = re.sub(r'<row r="[25]".*?</row>', '', re.sub(r'<sheetFormatPr[^>]*/>', '<sheetFormatPr ' + form + '/>', data.decode(), count=1))
                return text.replace('<row r="4"', '<row r="4" ht="15" customHeight="1"').encode()
            return change
        rest = {"columns":False, "first":6, "last":1048575}
        for form, hidden in (('defaultRowHeight="15" zeroHeight="1"', [(1, 1), (4, 4)]), ('defaultRowHeight="0"', [(0, 2), (4, 5)])):
            target = folder / 'by-default.xlsx'
            variant(folder / 'shown.xlsx', target, transform=by_default(form))
            reply = opened(target)
            spans = reply["sheets"][0]["hiddenSpans"]
            wanted = [{"columns":False, "first":first, "last":last} for first, last in hidden]
            if wanted[-1]["last"] + 1 == rest["first"]: wanted[-1]["last"] = rest["last"]
            else: wanted.append(rest)
            assert spans == wanted, (form, spans, wanted)
            close(reply)
        print("PASS: rows hidden by default are hidden, below the data too, and the rows written out are not")
        expected = independent_values(FIXTURES / '10x10.xlsx')
        for name in ['10x10.xls', '10x10.xlsb', 'strict/10x10.xlsx']:
            source = FIXTURES / name; before = digest(source)
            reply = opened(source)
            assert reply['dataCopy'] and reply['sheets'][0]['rows'] == 10 and reply['sheets'][0]['columns'] == 10
            actual = {k: float(v) if kind == 'number' else v for k, (v, kind) in values(reply).items()}
            assert actual == expected, (name, actual)
            out = folder / (source.stem + '-' + source.suffix[1:] + '-data.xlsx')
            saved = request(action='save', id=reply['id'], path=str(out), **exported(reply))
            assert saved.get('ok'), saved
            assert independent_values(out) == expected
            assert digest(source) == before
            close(reply)
        print('PASS: XLS, XLSB and Strict XLSX import every cell at its original address, export through the grid, and match an independent reader')

        legacy = opened(FIXTURES / 'EncodingFormulaDate1520.xls')
        binary = opened(FIXTURES / 'EncodingFormulaDate1520.xlsb')
        assert len(legacy['sheets']) == len(binary['sheets']) == 3
        # Upstream's XLSB fixture has a deliberately different B6 date.
        assert values(legacy)[(1, 5)] == ('2010-09-09 00:00:00', 'datetime')
        assert values(binary)[(1, 5)] == ('2019-11-01 00:00:00', 'datetime')
        assert {k:v for k,v in values(legacy).items() if k != (1,5)} == {k:v for k,v in values(binary).items() if k != (1,5)}
        assert values(legacy)[(1, 1)] == ('2009-05-01 00:00:00', 'datetime')
        # Its times are times of day (RULES 3.9), as the same cells in its .xlsx are, not date-times on 1899-12-31.
        assert values(legacy)[(4, 2)] == ('11:00:00', 'timespan') and values(legacy)[(5, 3)] == ('11:01:02', 'timespan')
        current = opened(FIXTURES / 'EncodingFormulaDate1520.xlsx')
        assert {k: v for k, v in values(current).items() if v[1] == 'timespan'} == {k: v for k, v in values(legacy).items() if v[1] == 'timespan'}
        close(current)
        for reply in [legacy, binary]: close(reply)
        for fmt in [2, 3, 4, 5]:
            reply = opened(FIXTURES / f'as3xls_BIFF{fmt}.xls')
            cells = values(reply)
            assert cells[(0, 0)] == ('1', 'number') and cells[(1, 0)] == ('Hi', 'text')
            assert cells[(2, 1)] == ('2007-02-22 00:00:00', 'datetime')
            close(reply)
        for ext in ['xls', 'xlsb']:
            reply = opened(FIXTURES / f'Issue329_Error.{ext}')
            assert [v for v in values(reply).values()] == [('#DIV/0!', 'error'), ('#N/A', 'error'), ('#VALUE!', 'error')]
            close(reply)
        print('PASS: older BIFF2–5, cached results, dates, times, text and Excel errors retain their types; empty worksheets remain accessible')

        source = FIXTURES / 'AllColumnsNotReadInHiddenTable.xls'
        reply = opened(source, snapshot=str(folder / 'out-of-order'))
        assert reply['sheets'][1]['rows'] == 51
        decoded = json.loads(subprocess.check_output([sys.argv[2], str(ROOT / 'Tests/decode-snapshot.mjs'), reply['sheets'][1]['snapshot']], text=True))
        row = sorted((c for c in decoded[0]['cells'] if c['row'] == 1), key=lambda c:c['col'])
        assert row[0]['text'] == '21/09/2015'
        assert [float(c['text']) for c in row[1:]] == [1187.5282349881188,650.8582749049624,1361.7209439645526,321.74647548613916,369.48879457369037]
        assert len(list((folder / 'out-of-order').glob('*.sdcol'))) == len(reply['sheets'])
        close(reply)
        reply = opened(FIXTURES / 'Issue14_InvalidOADate.xlsx')
        assert values(reply)[(0, 0)] == ('1000000000000', 'number')
        close(reply)
        print('PASS: out-of-order legacy rows are reconstructed without dropped columns or partial snapshots; out-of-range date-formatted numbers remain readable')

        for name in ['Issue242_StdRc4PwdPassword.xls', 'Issue242_XorPwdPassword.xls',
                     'agile_AES256_SHA512_CBC_pwd_password.xlsx', 'standard_AES128_SHA1_ECB_pwd_password.xlsx',
                     'agile_AES128_SHA1_CBC_pwd_password.xlsb']:
            source = folder / name; shutil.copy2(FIXTURES / name, source); before = digest(source)
            snapshots = folder / 'password-snapshots'
            for password in [None, 'wrong-password']:
                failed = request(action='open', path=str(source), snapshot=str(snapshots), password=password)
                assert failed.get('code') == 'workbookPassword', failed
                assert not list(snapshots.glob('*'))
            reply = opened(source, password='password', snapshot=str(snapshots))
            assert reply['dataCopy'] and reply['sheets'][0]['cells'] == []
            snap = Path(reply['sheets'][0]['snapshot'])
            decoded = json.loads(subprocess.check_output([sys.argv[2], str(ROOT / 'Tests/decode-snapshot.mjs'), str(snap)], text=True))
            assert decoded[0]['cells'][0]['text'] == 'Password: password'
            assert not list(snapshots.glob('statsdirect-workbook-*'))  # no decrypted source retained
            if source.suffix == '.xlsx':
                saved = request(action='save', id=reply['id'], path=str(source), sheets=decoded)
                assert 'new name' in saved.get('error', ''), saved
            out = folder / (source.name + '-data.xlsx')
            assert request(action='save', id=reply['id'], path=str(out), snapshot=str(snap)).get('ok')
            assert openpyxl.load_workbook(out).active['A1'].value == 'Password: password'
            assert digest(source) == before
            close(reply); snap.unlink()
        print('PASS: encrypted XLS/XLSX/XLSB prompt, reject wrong passwords, read with the correct password, export values, and leave originals unchanged')

        # The features that prevent safe column insertion must NEVER prevent reading.
        rich = folder / 'complex.xlsx'
        book = openpyxl.Workbook(); ws = book.active; ws.title = 'Data'
        for row in [['dose', 'response', 'cached'], [1, 12.5, '=A2+B2'], [2, 17.5, '=A3+B3']]: ws.append(row)
        ws.add_table(Table(displayName='Measures', ref='A1:C3'))
        ws.merge_cells('E1:F1'); ws['E1'] = 'Merged heading'
        ws.add_data_validation(DataValidation(type='whole', formula1=0, formula2=100))
        ws.data_validations.dataValidation[0].add('A2:A3')
        ws.protection.sheet = True
        book.defined_names.add(DefinedName('Dose', attr_text="'Data'!$A$2:$A$3"))
        hidden = book.create_sheet('Hidden data'); hidden.sheet_state = 'veryHidden'; hidden['D7'] = '00123'
        types = book.create_sheet('Types'); types.append([True, datetime.datetime(2024, 2, 29, 12, 30), 'München', '00123'])
        book.save(rich)
        cached = folder / 'cached.xlsx'
        def cache_formulas(part, data):
            if part == 'xl/worksheets/sheet1.xml':
                for row, value in [(2, '13.5'), (3, '19.5')]:
                    formula = f'<f>A{row}+B{row}</f>'.encode()
                    data = re.sub(re.escape(formula) + rb'<v(?:\s*/>|></v>)', formula + f'<v>{value}</v>'.encode(), data)
            return data
        variant(rich, cached, transform=cache_formulas)
        variants = [('xlsx', None), ('xlsm', 'application/vnd.ms-excel.sheet.macroEnabled.main+xml'),
                    ('xltx', 'application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml'),
                    ('xltm', 'application/vnd.ms-excel.template.macroEnabled.main+xml')]
        for ext, content_type in variants:
            source = folder / f'complex.{ext}'; variant(cached, source, content_type)
            before = digest(source); reply = opened(source)
            assert [s['name'] for s in reply['sheets']] == ['Data', 'Hidden data', 'Types']
            assert reply['sheets'][1]['hidden'] and values(reply, 1)[(3, 6)] == ('00123', 'text'), (ext, reply['sheets'][1])
            assert values(reply)[(2, 1)] == ('13.5', 'number'), (ext, values(reply)[(2, 1)])
            assert values(reply, 2)[(0, 0)] == ('TRUE', 'boolean')
            assert values(reply, 2)[(1, 0)] == ('2024-02-29 12:30:00', 'datetime')
            assert values(reply, 2)[(2, 0)] == ('München', 'text')
            assert bool(reply.get('dataCopy')) == (ext != 'xlsx')
            typed = opened(source, snapshot=str(folder / 'typed'))
            for plain, sheet in zip(reply['sheets'], typed['sheets']):
                decoded = json.loads(subprocess.check_output([sys.argv[2], str(ROOT / 'Tests/decode-snapshot.mjs'), sheet['snapshot']], text=True))
                assert decoded[0]['cells'] == plain['cells']
                Path(sheet['snapshot']).unlink()
            close(typed); close(reply); assert digest(source) == before
        template = folder / 'legacy.xlt'; shutil.copy2(FIXTURES / '10x10.xls', template)
        reply = opened(template); assert reply['cellCount'] == len(expected); close(reply)
        print('PASS: macro-enabled and template workbooks, protected sheets, tables, merged cells, validation, named ranges and hidden sheets all open; typed snapshots match cell data')

        # Exceed the former million-cell editing threshold while reading, and reach
        # Excel's last row and column. Only populated cells consume snapshot storage.
        large = folder / 'full-height.xlsm'
        with ZipFile(FIXTURES / '10x10.xlsx') as src, ZipFile(large, 'w', ZIP_DEFLATED) as dst:
            for item in src.infolist():
                if item.filename != 'xl/worksheets/sheet1.xml': dst.writestr(item, src.read(item.filename))
            with dst.open('xl/worksheets/sheet1.xml', 'w') as sheet:
                sheet.write(b'<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>')
                for row in range(1, 1048577):
                    tail = '<c r="XFD1048576"><v>42</v></c>' if row == 1048576 else ''
                    sheet.write(f'<row r="{row}"><c r="A{row}"><v>{row}</v></c>{tail}</row>'.encode())
                sheet.write(b'</sheetData></worksheet>')
        big = opened(large, snapshot=str(folder / 'large-snapshots'))
        assert big['cellCount'] == 1048577
        assert (big['sheets'][0]['rows'], big['sheets'][0]['columns']) == (1048576, 16384)
        decoded = json.loads(subprocess.check_output([sys.argv[2], '--input-type=module', '-e',
            "import fs from 'node:fs';import {decodeSnapshot} from './Grid/snapshot.mjs';const b=fs.readFileSync(process.argv[1]);const s=decodeSnapshot(b.buffer.slice(b.byteOffset,b.byteOffset+b.byteLength)).sheets[0];console.log(JSON.stringify(s.columns.map(c=>({col:c.col,count:c.rows.length,first:c.nums[0],last:c.nums[c.nums.length-1],lastRow:c.rows[c.rows.length-1]}))));",
            big['sheets'][0]['snapshot']], text=True, cwd=ROOT))
        assert decoded == [{'col':0,'count':1048576,'first':1,'last':1048576,'lastRow':1048575},
                           {'col':16383,'count':1,'first':42,'last':42,'lastRow':1048575}], decoded
        close(big)
        print('PASS: 1,048,577 populated cells import without the editing limit, reaching row 1,048,576 and column XFD with correct snapshot values')

        # Format detection uses the file, not a possibly misleading extension.
        renamed = folder / 'old-workbook.xlsx'; shutil.copy2(FIXTURES / '10x10.xls', renamed)
        reply = opened(renamed); assert reply['dataCopy'] and reply['cellCount'] == len(expected); close(reply)
        macro_renamed = folder / 'macro-renamed.xlsx'; shutil.copy2(folder / 'complex.xlsm', macro_renamed)
        reply = opened(macro_renamed); assert reply['dataCopy']; close(reply)
        # A malformed later worksheet must clean up the first sheet's snapshot.
        broken = folder / 'broken.xlsm'
        variant(folder / 'complex.xlsm', broken, transform=lambda part, data: b'<broken' if part == 'xl/worksheets/sheet2.xml' else data)
        snaps = folder / 'failed'
        assert 'error' in request(action='open', path=str(broken), snapshot=str(snaps))
        assert not list(snaps.glob('*'))
        for ext in ['xls', 'xlsb', 'xlsm', 'xlsx']:
            bad = folder / ('corrupt.' + ext); bad.write_text('not an Excel workbook')
            failed = request(action='open', path=str(bad), snapshot=str(snaps))
            assert 'error' in failed and failed.get('code') != 'workbookPassword'
        print('PASS: mislabeled files are detected; corrupt files fail without partial worksheets, leftover snapshots or spurious password prompts')

        # Dates, times and durations (RULES 3.9) load alike whatever the file format, in both date systems. The same cells are
        # written as .xlsx (the preserving reader), .xlsm, .xltx and .xltm (the same reader, as data copies), .xls and .xlsb
        # (ExcelDataReader, each date or time then classed from the file's own number, read again from the file), and Strict
        # OOXML (ExcelDataReader alone). Each cell is (value, format, expected in the 1900 system, expected in the 1904 system).
        sys.path.insert(0, str(ROOT / 'Tests'))
        from excel_writers import write_xlsx, write_xls, write_xlsb
        D, T = (lambda text: (text, 'datetime')), (lambda text: (text, 'timespan'))
        N, X = (lambda text: (text, 'number')), (lambda text: (text, 'text'))
        both = lambda expected: (expected, expected)
        NAN, INF = float('nan'), float('inf')
        LEGACY = [
            (46347, 'yyyy-mm-dd', D('2026-11-21 00:00:00'), D('2030-11-22 00:00:00')),
            (46347.5, 'yyyy-mm-dd hh:mm', D('2026-11-21 12:00:00'), D('2030-11-22 12:00:00')),
            (14.5 / 24, 'h:mm', *both(T('14:30:00'))), (0.5, 20, *both(T('12:00:00'))),                     # times of day
            (0.0010474537037037037, 47, *both(T('00:01:30.5000000'))), (0.0010416666666666667, 45, *both(T('00:01:30'))),
            (26 / 24, 46, *both(T('1.02:00:00'))), ((14.5 * 3600 + 0.5) / 86400, '[h]:mm:ss', *both(T('14:30:00.5000000'))),   # durations
            (-1 / 24, '[h]:mm:ss', *both(T('-01:00:00'))),
            (60, 'yyyy-mm-dd', D('1900-02-29 00:00:00'), D('1904-03-01 00:00:00')),                    # serial 60
            (60.5, 22, D('1900-02-29 12:00:00'), D('1904-03-01 12:00:00')),
            (59, 'yyyy-mm-dd', D('1900-02-28 00:00:00'), D('1904-02-29 00:00:00')), (61, 14, D('1900-03-01 00:00:00'), D('1904-03-02 00:00:00')),
            (-1, 'yyyy-mm-dd', *both(N('-1'))), (-0.25, 'h:mm', *both(N('-0.25'))),                        # before the date system
            (-0.123456789, 'yyyy-mm-dd hh:mm', *both(N('-0.123456789'))),
            (2958465, 'yyyy-mm-dd', D('9999-12-31 00:00:00'), N('2958465')), (2958466, 'yyyy-mm-dd', *both(N('2958466'))),   # beyond 9999-12-31
            (3000000, '[h]:mm:ss', *both(N('3000000'))), (2957003, 'yyyy-mm-dd', D('9995-12-30 00:00:00'), D('9999-12-31 00:00:00')),
            (2957004, 'yyyy-mm-dd', D('9995-12-31 00:00:00'), N('2957004')), (2957004, '[h]:mm:ss', T('2957004.00:00:00'), N('2957004')),
            # As agreed with Windows on 21 November 2026: a duration of more days than the last day's serial, of either sign, is a
            # number, judged on its value; a time of day is judged on its value, then rounded half away from zero; a date after.
            (2958465.25, '[h]:mm:ss', *both(N('2958465.25'))), (-3000000, '[h]:mm:ss', *both(N('-3000000'))),
            (-2958465, '[h]:mm:ss', T('-2958465.00:00:00'), N('-2958465')),
            (0.9999999999, 'h:mm:ss', *both(T('1.00:00:00'))), (0.9999999999, 'yyyy-mm-dd hh:mm:ss', D('1900-01-01 00:00:00'), D('1904-01-02 00:00:00')),
            (5.787037037037037e-09, '[h]:mm:ss', *both(T('00:00:00.0010000'))), (-5.787037037037037e-09, '[h]:mm:ss', *both(T('-00:00:00.0010000'))),
            (46347, '[Magenta]yyyy-mm-dd', D('2026-11-21 00:00:00'), D('2030-11-22 00:00:00')),          # colours make no duration
            (46348, '[magenta]dd/mm/yyyy', D('2026-11-22 00:00:00'), D('2030-11-23 00:00:00')),
            (46347.25, '[Red]yyyy-mm-dd hh:mm', D('2026-11-21 06:00:00'), D('2030-11-22 06:00:00')),
            (0.25, '[Red]hh:mm', *both(T('06:00:00'))), (0.5, '[Magenta]hh:mm', *both(T('12:00:00'))),
            (1.25, '[Red][h]:mm', *both(T('1.06:00:00'))), (0.5, '[mm]:ss', *both(T('12:00:00'))), (0.1, '[Blue][h]:mm', *both(T('02:24:00'))),
            (3.14159265358979, '[Magenta]0.00', *both(N('3.14159265358979'))),
            (1.5, None, *both(N('1.5'))), (0.1, '0.00', *both(N('0.1'))), (123456789012, None, *both(N('123456789012'))),
            (5e-324, None, *both(N('5e-324'))), (-0.0, None, *both(N('0'))),
            (NAN, None, *both(X('NaN'))), (INF, None, *both(X('Infinity'))), (-INF, 'yyyy-mm-dd', *both(X('-Infinity'))),   # not finite
            (46347, 27, D('2026-11-21 00:00:00'), D('2030-11-22 00:00:00')), (0.5, 32, *both(T('12:00:00'))),  # East Asian and Thai built-ins
            (46347, 71, D('2026-11-21 00:00:00'), D('2030-11-22 00:00:00')), (0.5, 75, *both(T('12:00:00'))),
            (1.25, 79, *both(T('1.06:00:00'))), (0.5, 80, *both(T('12:00:00'))), (1.5, 59, *both(N('1.5'))),
            (('formula', 60.5), 'yyyy-mm-dd hh:mm', D('1900-02-29 12:00:00'), D('1904-03-01 12:00:00')),   # saved formula results
            (('formula', 0.75), 'h:mm', *both(T('18:00:00'))), (('formula', -2), 'yyyy-mm-dd', *both(N('-2')))]
        # Strict OOXML gives no numbers to read again, so ExcelDataReader's own values stand there: its day 60 reads as day 59,
        # it keeps a negative date or time only to the millisecond and a [Magenta] number only to the 100 ns tick, and it has
        # already rounded 0.9999999999 in h:mm:ss to a whole day, which is then a date-time.
        STRICT = {(False, (60, 'yyyy-mm-dd')): D('1900-02-28 00:00:00'), (False, (60.5, 22)): D('1900-02-28 12:00:00'),
                  (False, (0.9999999999, 'h:mm:ss')): D('1900-01-01 00:00:00'), (True, (0.9999999999, 'h:mm:ss')): D('1904-01-02 00:00:00'),
                  (False, (('formula', 60.5), 'yyyy-mm-dd hh:mm')): D('1900-02-28 12:00:00'),
                  (False, (-0.123456789, 'yyyy-mm-dd hh:mm')): N('-0.12345679398148147'), (True, (-0.123456789, 'yyyy-mm-dd hh:mm')): N('-0.12345679398140419'),
                  (False, (3.14159265358979, '[Magenta]0.00')): N('3.1415926535891203'), (True, (3.14159265358979, '[Magenta]0.00')): N('3.1415926535891203')}
        sheet = [(0, 0, 'Value', None)] + [(r, 0, value, code) for r, (value, code, _, _) in enumerate(LEGACY, 1)]
        for date1904 in (False, True):
            system = '1904' if date1904 else '1900'
            books = {kind: folder / f'dates-{system}.{kind}' for kind in ('xlsx', 'xlsm', 'xltx', 'xltm', 'xls', 'xlsb')}
            books['strict'] = folder / f'dates-{system}-strict.xlsx'
            for kind, path in books.items():
                if kind == 'xls': write_xls(path, [('Data', sheet)], date1904)
                elif kind == 'xlsb': write_xlsb(path, [('Data', sheet)], date1904)
                else: write_xlsx(path, [('Data', sheet)], date1904, kind)
                reply = opened(path, snapshot=str(folder / 'date-snapshots'))
                assert reply['sheets'][0].get('date1904') is (True if date1904 else None), (system, kind, reply['sheets'][0].get('date1904'))
                assert bool(reply.get('dataCopy')) == (kind != 'xlsx') and reply['formulaCount'] == (3 if kind == 'xlsx' else 0), (system, kind, reply)
                decoded = json.loads(subprocess.check_output([sys.argv[2], str(ROOT / 'Tests/decode-snapshot.mjs'), reply['sheets'][0]['snapshot']], text=True))[0]['cells']
                assert all(c['formula'] == '' for c in decoded) or kind == 'xlsx', (system, kind)
                got = {c['row']: (c['text'], c['kind']) for c in decoded if c['row'] > 0}
                for r, cell in enumerate(LEGACY, 1):
                    want = cell[3 if date1904 else 2]
                    if kind == 'strict': want = STRICT.get((date1904, cell[:2]), want)
                    assert got.get(r) == want, (system, kind, r, cell[:2], got.get(r), want)
                Path(reply['sheets'][0]['snapshot']).unlink(); close(reply)
        print(f'PASS: {len(LEGACY)} dates, times, durations and numbers load alike from .xlsx, .xlsm, .xltx, .xltm, .xls and .xlsb in both date systems, the last five as data copies (Strict OOXML differs only where ExcelDataReader rounds)')

        # Exported to .xls and opened again, dates, times and durations keep their text and kind: 1900-02-29 is Excel's day 60,
        # a time of day and a duration come back to the millisecond, and a date before 1900-01-01, the 1900 system's first day,
        # and a duration of more days than 9999-12-31's serial, of either sign, which would reopen as a number, are saved as their text.
        EXPORTED = [('1900-02-29', 'datetime', D('1900-02-29 00:00:00')), ('1900-02-29 06:00:00', 'datetime', D('1900-02-29 06:00:00')),
                    ('2026-11-21 10:00:00', 'datetime', D('2026-11-21 10:00:00')), ('1899-12-31', 'datetime', X('1899-12-31')), ('1900-01-01', 'datetime', D('1900-01-01 00:00:00')),
                    ('1899-12-30', 'datetime', X('1899-12-30')), ('1850-01-01', 'datetime', X('1850-01-01')),
                    ('14:30:00', 'timespan', T('14:30:00')), ('14:30:00.5000000', 'timespan', T('14:30:00.5000000')),
                    ('1.02:00:00', 'timespan', T('1.02:00:00')), ('-01:00:00', 'timespan', T('-01:00:00')),
                    ('-3000000.00:00:00', 'timespan', X('-3000000.00:00:00')), ('2958465.06:00:00', 'timespan', X('2958465.06:00:00')),
                    ('-2958465.00:00:00', 'timespan', T('-2958465.00:00:00'))]
        xls = folder / 'exported.xls'
        result = request(action='exportXls', path=str(xls), sheets=[{'name': 'Data', 'cells': [{'col': 0, 'row': r, 'text': text, 'kind': kind} for r, (text, kind, _) in enumerate(EXPORTED)]}])
        assert result.get('ok'), result
        reply = opened(xls); got = values(reply)
        for r, (text, kind, want) in enumerate(EXPORTED): assert got[(0, r)] == want, (text, kind, got[(0, r)], want)
        close(reply)
        print('PASS: dates (1900-02-29 included), times of day and durations exported to .xls reopen as they were; dates before 1900-01-01 and durations beyond 9999-12-31 as text')
finally:
    driver.stdin.close(); driver.wait(timeout=15)
