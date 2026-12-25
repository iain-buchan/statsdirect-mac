"""Round-trip worksheet edits through the workbook driver. All documents are synthetic.

python3 Tests/test_excel_worksheet.py <workbook-driver>
"""
import json
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import unittest
from xml.etree import ElementTree as ET
from zipfile import ZipFile, ZIP_DEFLATED

import openpyxl
from openpyxl.comments import Comment
from openpyxl.styles import Font, Alignment, PatternFill, Protection
from openpyxl.workbook.defined_name import DefinedName
from openpyxl.worksheet.datavalidation import DataValidation
from openpyxl.worksheet.table import Table

ROOT = Path(__file__).resolve().parents[1]
NS = '{http://schemas.openxmlformats.org/spreadsheetml/2006/main}'
DRIVER = sys.argv.pop(1)


def span(start, end, columns=False):
    return dict(columns=columns, first=start, last=end)


def number(col, row, value):
    return dict(col=col, row=row, text=str(value), kind='number')


def tab(name='Study', **edits):
    return dict(name=name, sourceName=name, **edits)


def shift(kind, col=0, row=0, width=1, height=1):
    return dict(kind=kind, col=col, row=row, width=width, height=height)


REL = '{http://schemas.openxmlformats.org/officeDocument/2006/relationships}'
PACKAGE = '{http://schemas.openxmlformats.org/package/2006/relationships}'


def parts(path):
    with ZipFile(path) as z:
        return {name: z.read(name) for name in z.namelist()}


def repack(path, changed):
    contents = parts(path)
    contents.update(changed)
    with ZipFile(path, 'w', ZIP_DEFLATED) as z:
        for name, data in contents.items():
            z.writestr(name, data)


def owner_folder(rels):
    folder, name = rels.rsplit('_rels/', 1)
    return folder + name[:-len('.rels')]


def inconsistencies(path):
    """What Excel would offer to repair: lost parts, untyped parts, unknown ids and empty lists."""
    from posixpath import normpath
    contents, found = parts(path), []
    types = ET.fromstring(contents['[Content_Types].xml'])
    ending = '{http://schemas.openxmlformats.org/package/2006/content-types}'
    named = [e.get('PartName').lstrip('/') for e in types.iter(ending + 'Override')]
    known = {e.get('Extension').lower() for e in types.iter(ending + 'Default')}
    found += ['type of missing part ' + n for n in named if n not in contents]
    found += ['untyped ' + n for n in contents if n not in named and n.rsplit('.', 1)[-1].lower() not in known and n != '[Content_Types].xml']
    for name in contents:
        if not name.endswith('.rels'):
            continue
        owner, ids = owner_folder(name), set()
        for link in ET.fromstring(contents[name]).iter(PACKAGE + 'Relationship'):
            ids.add(link.get('Id'))
            target = link.get('Target')
            if link.get('TargetMode') != 'External':
                place = target.lstrip('/') if target.startswith('/') else normpath(owner.rsplit('/', 1)[0] + '/' + target if '/' in owner else target)
                if place not in contents:
                    found.append(f'{owner} links to missing {place}')
        if owner in contents and owner.endswith('.xml'):
            used = {e.get(REL + 'id') for e in ET.fromstring(contents[owner]).iter()} - {None}
            found += [f'{owner} uses unknown {i}' for i in used - ids]
    for name, data in contents.items():
        if not name.startswith('xl/worksheets/sheet'):
            continue
        for e in ET.fromstring(data).iter():
            kind = e.tag.split('}')[1]
            if kind in ('mergeCells', 'dataValidations', 'hyperlinks', 'conditionalFormatting', 'ignoredErrors', 'protectedRanges', 'tableParts', 'extLst') and len(e) == 0:
                found.append(f'{name} has an empty {kind}')
            if e.get('count') and kind != 'pageSetup' and int(e.get('count')) != len(e):
                found.append(f"{name}: {kind} counts {e.get('count')} of {len(e)}")
    return found


class WorksheetTests(unittest.TestCase):
    def setUp(self):
        self.scratch = tempfile.TemporaryDirectory()
        self.addCleanup(self.scratch.cleanup)
        self.path = Path(self.scratch.name)
        self.out = self.path / "saved.xlsx"
        self.source = self.path / "study.xlsx"
        self.driver = subprocess.Popen([DRIVER, str(ROOT/'FullEngine/publish/StatsDirectEngine.dylib')],
                                       stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
        self.addCleanup(self.driver.communicate)
        self.book = openpyxl.Workbook()
        self.study = self.book.active
        self.study.title = 'Study'
        self.study.append(['ID', 'Value'])
        self.study.append([1, 12])
        self.study.append([2, 16])

    def request(self, action, **payload):
        self.driver.stdin.write(json.dumps(dict(action=action, **payload)) + '\n')
        self.driver.stdin.flush()
        return json.loads(self.driver.stdout.readline())

    def open(self, path, **options):
        reply = self.request('open', path=str(path), **options)
        self.assertNotIn('error', reply)
        self.addCleanup(self.request, 'close', id=reply['id'])
        return reply

    def save(self, book, edits, cells=None, *, fail=None, **more):
        sheets = [dict(name=e['name'], cells=(cells or {}).get(e['name'], [])) for e in edits]
        if fail:
            self.out.write_bytes(b'untouched')
        reply = self.request('save', id=book.get('id'), path=str(self.out), sheets=sheets,
                             worksheetEdits=edits, **more)
        if fail:
            self.assertIn(fail, reply.get('error', ''))
            self.assertEqual(self.out.read_bytes(), b'untouched')
        else:
            self.assertTrue(reply.get('ok'), reply)
            self.assertEqual(inconsistencies(self.out), [])
            return self.open(self.out)

    def results(self, saved):
        """Gives formula cells the results that Excel would have saved: {part: {cell: value}}."""
        changed = {}
        for part, values in saved.items():
            sheet = ET.fromstring(parts(self.source)[part])
            for cell in sheet.iter(NS + 'c'):
                if cell.get('r') in values:
                    for old in cell.findall(NS + 'v'):
                        cell.remove(old)
                    ET.SubElement(cell, NS + 'v').text = str(values[cell.get('r')])
            changed[part] = ET.tostring(sheet)
        repack(self.source, changed)

    def saved_result(self, name, address):
        found = openpyxl.load_workbook(self.out, data_only=True)[name][address].value
        return found

    def rich(self):
        ws = self.study
        ws.add_table(Table(displayName='Visits', ref='A1:B3'))
        ws.merge_cells('D5:E5')
        ws['D5'] = 'Preserve this'
        ws['D5'].comment = Comment('Keep me', 'Synthetic')
        ws['D5'].font = Font(bold=True)
        ws['C2'] = '=SUM(B2:B3)'
        rule = DataValidation(type='whole', operator='greaterThan', formula1='0')
        rule.add('B2:B3')
        ws.add_data_validation(rule)

    def test_hide_and_unhide(self):
        self.rich()
        ws = self.study
        ws.row_dimensions[2].height = 22
        ws.row_dimensions[3].hidden = True
        ws.column_dimensions.group('A', 'D', hidden=True)
        ws.column_dimensions['A'].width = 24
        self.book.save(self.source)
        opened = self.open(self.source, snapshot=str(self.path/'snapshots'))
        spans = [span(1, 1, True), span(3, 3, True), span(8, 9, True), span(1, 2), span(5, 6)]
        saved = self.save(opened, [tab(hiddenSpans=spans)], {'Study': [number(1, 1, 13)]})
        self.assertEqual(saved['sheets'][0]['hiddenSpans'], spans)
        result = openpyxl.load_workbook(self.out).active
        self.assertEqual(result['B2'].value, 13)
        self.assertTrue(result.row_dimensions[2].hidden)
        self.assertEqual(result.row_dimensions[2].height, 22)
        self.assertTrue(result.row_dimensions[7].hidden)
        for letter in 'ABCD':
            self.assertEqual(result.column_dimensions[letter].width, 24)
            self.assertEqual(result.column_dimensions[letter].hidden, letter in 'BD')
        self.assertEqual(result['C2'].value, '=SUM(B2:B3)')
        self.assertEqual(result.tables['Visits'].ref, 'A1:B3')
        self.assertTrue(result['D5'].font.bold)
        self.assertEqual(result['D5'].comment.text, 'Keep me')
        self.assertIn('D5:E5', result.merged_cells)
        self.assertEqual(str(result.data_validations.dataValidation[0].sqref), 'B2:B3')
        unhidden = self.save(saved, [tab(hiddenSpans=[])])
        self.assertNotIn('hiddenSpans', unhidden['sheets'][0])
        self.assertEqual(openpyxl.load_workbook(self.out).active.row_dimensions[2].height, 22)

    def test_hidden_by_default(self):
        self.study.sheet_format.zeroHeight = True
        self.study.row_dimensions[2].height = 0
        self.study.column_dimensions['B'].width = 13
        self.book.save(self.source)
        # openpyxl doesn't write zero-width columns or zero-height rows.
        with ZipFile(self.source) as src, ZipFile(self.out, 'w', ZIP_DEFLATED) as out:
            for part in src.namelist():
                data = src.read(part)
                if part == 'xl/worksheets/sheet1.xml':
                    root = ET.fromstring(data)
                    root.find('.//' + NS + 'col').set('width', '0')
                    root.find('.//' + NS + 'row[@r="2"]').set('ht', '0')
                    data = ET.tostring(root)
                out.writestr(part, data)
        opened = self.open(self.out)
        self.assertEqual(opened['sheets'][0]['hiddenSpans'], [span(1, 1, True), span(1, 1), span(3, 1048575)])
        spans = [span(4, 1048574)]
        shown = self.save(opened, [tab(hiddenSpans=spans)])
        self.assertEqual(shown['sheets'][0]['hiddenSpans'], spans)
        with ZipFile(self.out) as archive:
            xml = archive.read('xl/worksheets/sheet1.xml')
            self.assertLess(len(xml), 4096)
        all_visible = self.save(shown, [tab(hiddenSpans=[])])
        self.assertNotIn('hiddenSpans', all_visible['sheets'][0])

    def test_new_empty_sheet(self):
        spans = [span(16383, 16383, True), span(1048575, 1048575)]
        saved = self.save({}, [dict(name='Empty', sourceName=None, hiddenSpans=spans)])
        self.assertEqual(saved['sheets'][0]['hiddenSpans'], spans)

    def test_invalid_span(self):
        self.book.save(self.source)
        opened = self.open(self.source)
        for bad in (span(0, 1048576), span(1, 0), span(-1, 0), span(0, 16384, True)):
            with self.subTest(bad=bad):
                self.save(opened, [tab(hiddenSpans=[bad])], fail='visibility')

    def test_protected_sheet(self):
        self.study.protection.set_password('test')
        self.book.save(self.source)
        opened = self.open(self.source)
        self.assertTrue(opened['sheets'][0]['locked'])
        self.assertTrue(opened['sheets'][0]['lockProtected'])
        self.save(opened, [tab(hiddenSpans=[span(2, 2)])], fail='protected')
        self.save(opened, [tab(locked=False)], fail='protected')
        self.save(opened, [tab()], {'Study': [number(1, 1, 15)]}, fail='protected')


    def test_merge_child_write_refusal(self):
        self.study.merge_cells('B3:C4')
        self.book.save(self.source)
        opened = self.open(self.source)
        for stream in (False, True):
            for c, r in [(2, 2), (1, 3), (2, 3)]:
                with self.subTest(stream=stream, col=c, row=r):
                    self.out.write_bytes(b'unchanged')
                    edits = [dict(name='Study', cells=[number(0, 1, 91), number(c, r, 42)])]
                    saved = self.request('save', id=opened['id'], path=str(self.out), stream=stream, sheets=edits)
                    self.assertIn('merged', saved.get('error', ''))
                    self.assertEqual(self.out.read_bytes(), b'unchanged')
        self.save(opened, [tab()], {'Study': [number(1, 2, 91)]})
        wb = openpyxl.load_workbook(self.out)
        self.assertEqual(wb.active['B3'].value, 91)
        self.assertIn('B3:C4', wb.active.merged_cells)

    def test_locked_rename(self):
        self.study.protection.set_password('test')
        self.book.save(self.source)
        opened = self.open(self.source)
        changes = [dict(sourceName='Study', name='New name')]
        self.assertIn('protected', self.request('validateInserts', id=opened['id'], worksheetEdits=changes).get('error', ''))
        self.save(opened, changes, fail='protected')

    def test_edit_tabs(self):
        from openpyxl.workbook.defined_name import DefinedName
        self.rich()
        other = self.book.create_sheet('Other')
        self.book.active = 1
        other['A3'] = '=Study!$A$1+B1'
        self.book.defined_names.add(DefinedName('Training', attr_text='Study!$B$2:$B$3'))
        other.print_area = 'A1:B3'
        self.book.create_sheet('Discard')['A1'] = 55
        self.book.save(self.source)
        opened = self.open(self.source)
        edits = [dict(sourceName='Study', name="O'Neil"), dict(sourceName=None, name='Fresh'), tab('Other')]
        self.assertTrue(self.request('validateInserts', id=opened['id'], worksheetEdits=edits).get('ok'))
        self.save(opened, edits, {'Fresh': [number(1, 1, 42)], "O'Neil": [number(0, 2, 7)]})
        result = openpyxl.load_workbook(self.out)
        self.assertEqual(result.sheetnames, ["O'Neil", 'Fresh', 'Other'])
        self.assertEqual(result.active.title, 'Other')
        self.assertEqual(result['Fresh']['B2'].value, 42)
        self.assertEqual(result["O'Neil"]['A3'].value, 7)
        self.assertEqual(result["O'Neil"]['D5'].comment.text, 'Keep me')
        self.assertEqual(result["O'Neil"].tables['Visits'].ref, 'A1:B3')
        self.assertEqual(result['Other']['A3'].value, "='O''Neil'!$A$1+B1")
        self.assertEqual(result.defined_names['Training'].attr_text, "'O''Neil'!$B$2:$B$3")
        self.assertIn('$A$1:$B$3', result['Other'].print_area)

    def test_unsafe_tabs(self):
        self.book.create_sheet('Other')['A1'] = '=Study!A1'
        self.book.save(self.source)
        opened = self.open(self.source)
        for edits, failure in (([tab(), dict(name='study', sourceName='Other')], 'name'),
                               ([tab(), dict(name='bad/name', sourceName='Other')], 'name'),
                               ([tab(), dict(name='Other', sourceName='Missing')], 'source'),
                               ([tab(), dict(name='Other', sourceName='Study')], 'source')):
            with self.subTest(edits=edits):
                self.assertIn(failure, self.request('validateInserts', id=opened['id'], worksheetEdits=edits).get('error',''))
                self.save(opened, edits, fail=failure)

    def test_lock_toggle(self):
        self.book.save(self.source)
        locked = self.save(self.open(self.source), [tab(locked=True)])
        self.assertTrue(locked['sheets'][0]['locked'])
        self.assertTrue(openpyxl.load_workbook(self.out).active.protection.sheet)
        self.save(locked, [tab()], {'Study': [number(0, 1, 87)]}, fail='protected')
        relocked = self.save(locked, [tab(locked=True)], {'Study': [number(0, 1, 99)]})
        self.assertTrue(relocked['sheets'][0]['locked'])
        self.assertEqual(openpyxl.load_workbook(self.out).active['A2'].value, 99)
        unlocked = self.save(locked, [tab(locked=False)], {'Study': [number(0, 1, 87)]})
        self.assertFalse(unlocked['sheets'][0].get('locked'))
        self.assertEqual(openpyxl.load_workbook(self.out).active['A2'].value, 87)

    def test_structure_protection(self):
        self.book.security.lockStructure = True
        self.book.save(self.source)
        opened = self.open(self.source)
        self.assertTrue(opened.get('structureProtected'))
        self.save(opened, [dict(name='New', sourceName=None), tab()], fail='protected')
        self.save(opened, [dict(name='Changed', sourceName='Study')], fail='protected')
        self.save(opened, [tab(hiddenSpans=[span(1, 1)])])
        self.assertTrue(openpyxl.load_workbook(self.out).security.lockStructure)


    def shifted(self, opened, steps, *, fail=None, more=None):
        settings = [tab(shifts=steps)] + [tab(s['name']) for s in opened['sheets'][1:]]
        pre = self.request('validateInserts', id=opened['id'], worksheetEdits=settings)
        if fail:
            self.assertIn(fail, pre.get('error', ''))
        else:
            self.assertTrue(pre.get('ok'), pre)
        return self.save(opened, settings, fail=fail, **(more or {}))

    def test_insert_rows(self):
        self.rich()
        self.study.row_dimensions[2].height = 22
        self.study.row_dimensions[3].hidden = True
        self.study.freeze_panes = 'B3'
        self.book.create_sheet('Summary')['B3'] = '=Study!$B$2+Study!$B$3'
        self.book.save(self.source)
        self.shifted(self.open(self.source), [shift('insertRows', row=0, height=2)])
        result = openpyxl.load_workbook(self.out)
        ws = result.active
        self.assertEqual(ws['A3'].value, 'ID')
        self.assertEqual(ws['C4'].value, '=SUM(B4:B5)')
        self.assertEqual(result['Summary']['B3'].value, '=Study!$B$4+Study!$B$5')
        self.assertEqual(ws.row_dimensions[4].height, 22)
        self.assertTrue(ws.row_dimensions[5].hidden)
        self.assertEqual(ws.freeze_panes, 'B5')
        self.assertEqual(ws.tables['Visits'].ref, 'A3:B5')
        self.assertEqual(ws['D7'].comment.text, 'Keep me')
        self.assertIn('D7:E7', ws.merged_cells)
        self.assertEqual(str(ws.data_validations.dataValidation[0].sqref), 'B4:B5')

    def test_delete_rows_and_columns(self):
        self.study.insert_rows(1)
        self.study.insert_cols(1)
        self.study['A1'] = 'discard'
        self.study['D3'] = '=SUM(C3:C4)'
        self.study['C4'].comment = Comment('Keep me', 'Synthetic')
        self.study.column_dimensions['C'].width = 28
        self.study.row_dimensions[4].height = 21
        self.study.merge_cells('B8:C8')
        self.study.add_table(Table(displayName='Visits', ref='B2:C4'))
        self.book.save(self.source)
        self.shifted(self.open(self.source), [shift('deleteRows'), shift('deleteColumns')])
        ws = openpyxl.load_workbook(self.out).active
        self.assertEqual(ws['A1'].value, 'ID')
        self.assertEqual(ws['C2'].value, '=SUM(B2:B3)')
        self.assertEqual(ws['B3'].comment.text, 'Keep me')
        self.assertEqual(ws.tables['Visits'].ref, 'A1:B3')
        self.assertEqual(ws.row_dimensions[3].height, 21)
        self.assertEqual(ws.column_dimensions['B'].width, 28)
        self.assertIn('A7:B7', ws.merged_cells)

    def test_cell_shifts(self):
        self.study['D1'] = '=B3'
        self.study['B3'].font = Font(bold=True)
        self.study['B15'] = 33
        self.book.save(self.source)
        opened = self.open(self.source)
        for kind, pos, last in (('down', 'B5', 'B17'), ('up', 'B2', 'B14'),
                                ('left', 'A3', 'B15'), ('right', 'D3', 'B15')):
            with self.subTest(kind=kind):
                args = (1, 1, 1, 2 if kind == 'down' else 1) if kind in ('down','up') else (0, 2, 2 if kind == 'right' else 1, 1)
                self.shifted(opened, [shift(kind, *args)])
                ws = openpyxl.load_workbook(self.out).active
                self.assertEqual(ws[pos].value, 16)
                self.assertTrue(ws[pos].font.bold)
                self.assertEqual(ws['D1'].value, '=' + pos)
                self.assertEqual(ws[last].value, 33)
                self.assertEqual(ws['A2'].value, 1)
                if kind in ('down', 'up'):
                    self.assertEqual(ws['A3'].value, 2)
                else:
                    self.assertEqual(ws['B2'].value, 12)

    def test_ordered_shifts_and_rename(self):
        self.study['C4'] = '=B3'
        self.book.save(self.source)
        opened = self.open(self.source)
        edits = [dict(name='Result', sourceName='Study', shifts=[shift('insertColumns', col=1),
                 shift('insertRows', row=1), shift('down', 2, 2), shift('right', 2, 4)])]
        # The older inserts payload can coexist but must not shift the same column twice.
        self.save(opened, edits, {'Result': [number(2, 2, 45)]}, inserts=[dict(name='Result', inserts=[dict(col=1, count=1)])])
        ws = openpyxl.load_workbook(self.out).active
        self.assertEqual(ws.title, 'Result')
        self.assertEqual(ws['C3'].value, 45)
        self.assertEqual(ws['C4'].value, 12)
        self.assertEqual(ws['D5'].value, 16)
        self.assertEqual(ws['E5'].value, '=D5')

    def test_unsafe_shifts(self):
        self.rich()
        self.study['D5'].comment = None  # isolate the merge/overflow refusals
        self.study['A1048576'] = 8
        self.study['XFD5'] = 7
        self.book.save(self.source)
        opened = self.open(self.source)
        for operation, refusal in ((shift('insertRows', row=5), 'last row'),
                                   (shift('right', row=4), 'last column'),
                                   (shift('deleteColumns', col=1), 'table'),
                                   (shift('up', 1, 1), 'table'),
                                   (shift('left', 4, 4), 'merged'),
                                   (shift('insertRows', row=1, height=0), 'Invalid'),
                                   (shift('unknown'), 'Invalid')):
            with self.subTest(operation=operation):
                self.shifted(opened, [operation], fail=refusal)

    def test_deleted_formula_target(self):
        from openpyxl.workbook.defined_name import DefinedName
        summary = self.book.create_sheet('Summary')
        summary['A1'] = '=Study!B3+1'
        summary['A2'] = '=SUM(Study!B2:B3)'
        summary['A3'] = '=SUM(Study!$B$2:$B$3,Study!A1)'
        self.study['D2'] = '=B2+B3'
        self.book.defined_names.add(DefinedName('Last', attr_text='Study!$B$3'))
        self.book.save(self.source)
        opened = self.open(self.source)
        for step in (shift('deleteRows', row=2), shift('up', 1, 2), shift('deleteColumns', col=1)):
            with self.subTest(kind=step['kind']):
                self.shifted(opened, [step])
                result = openpyxl.load_workbook(self.out)
                whole = step['kind'] == 'deleteColumns'
                self.assertEqual(result['Summary']['A1'].value, '=#REF!+1')
                self.assertIn(result['Summary']['A2'].value, ('=SUM(#REF!)',) if whole else ('=SUM(Study!B2:B2)', '=SUM(Study!B2)'))
                self.assertIn(result['Summary']['A3'].value, ('=SUM(#REF!,Study!A1)',) if whole else ('=SUM(Study!$B$2:$B$2,Study!A1)', '=SUM(Study!$B$2,Study!A1)'))
                self.assertEqual(result['Study']['C2' if whole else 'D2'].value, '=#REF!+#REF!' if whole else '=B2+#REF!')
                self.assertEqual(result.defined_names['Last'].attr_text, '#REF!')

    def test_delete_cells_with_formulas(self):
        for row in (2, 3):
            self.study[f'C{row}'] = f'=B{row}*2'
        self.study['A4'] = 3
        self.study['B4'] = 20
        self.study['C4'] = '=B4*2'
        self.book.save(self.source)
        # Excel shares one expression between the cells of a column. Its first cell holds the text.
        sheet = ET.fromstring(parts(self.source)['xl/worksheets/sheet1.xml'])
        for cell in sheet.iter(NS + 'c'):
            f = cell.find(NS + 'f')
            if f is not None:
                f.set('t', 'shared')
                f.set('si', '0')
                if cell.get('r') == 'C2':
                    f.set('ref', 'C2:C4')
                else:
                    f.text = None
        repack(self.source, {'xl/worksheets/sheet1.xml': ET.tostring(sheet)})
        opened = self.open(self.source)
        for step, expected in ((shift('deleteRows', row=1), {'C2': '=B2*2', 'C3': '=B3*2'}),
                               (shift('up', 2, 1), {'C2': '=B3*2', 'C3': '=B4*2', 'C4': None}),
                               (shift('left', 1, 2), {'B3': '=#REF!*2', 'C2': '=B2*2', 'C3': None}),
                               (shift('deleteColumns', col=2), {'C2': None, 'B3': 16})):
            with self.subTest(kind=step['kind']):
                self.shifted(opened, [step])
                ws = openpyxl.load_workbook(self.out)['Study']
                self.assertEqual({k: ws[k].value for k in expected}, expected)

    def test_array_formula_goes_only_whole(self):
        from openpyxl.worksheet.formula import ArrayFormula
        self.study['A4'], self.study['B4'], self.study['A5'] = 3, 20, 'end'
        self.study['D2'] = ArrayFormula('D2:D3', '=B2:B3*2')
        self.book.save(self.source)
        opened = self.open(self.source)
        for step in (shift('deleteRows', row=1), shift('deleteRows', row=2), shift('up', 3, 1), shift('insertRows', row=2)):
            with self.subTest(step=step):
                self.shifted(opened, [step], fail='array formula')
        self.shifted(opened, [shift('deleteRows', row=1, height=2)])
        ws = openpyxl.load_workbook(self.out).active
        self.assertEqual([ws['A2'].value, ws['A3'].value, ws['D2'].value], [3, 'end', None])
        self.shifted(opened, [shift('deleteColumns', col=3)])

    def test_rule_uses_first_surviving_cell(self):
        from openpyxl.formatting.rule import FormulaRule
        self.book.create_sheet('Control')['A2'] = 17
        for region, formula, cut, expected, applied in (
                ('D2:D9', '$A2>0', shift('deleteRows', row=1), '$A2>0', 'D2:D8'),
                ('D2:D9', 'A3>0', shift('deleteRows', row=1, height=2), 'A3>0', 'D2:D7'),
                ('B3:E3', 'B$2>0', shift('deleteColumns', col=1), 'B$2>0', 'B3:D3'),
                ('D2:D9', 'D2>C2', shift('up', col=3, row=1), 'D2>C3', 'D2:D8'),
                ('B3:E3', 'B3>B2', shift('left', col=1, row=2), 'B3>C2', 'B3:D3'),
                ('D2:D9', 'Control!A2>$A$1', shift('deleteRows', row=1), 'Control!A3>$A$1', 'D2:D8'),
                ('D2:D9', 'A$2>0', shift('deleteRows', row=1), '#REF!>0', 'D2:D8'),
                ('D2:D9', '$A$2>0', shift('deleteRows', row=1), '#REF!>0', 'D2:D8'),
                ('D2:D9', '$A2>0', shift('deleteRows', row=2), '$A2>0', 'D2:D8'),
                ('D2:D9', '$A2>0', shift('insertRows', row=0), '$A3>0', 'D3:D10')):
            with self.subTest(formula=formula, cut=cut):
                rule = DataValidation(type='custom', formula1=formula)
                rule.add(region)
                self.study.add_data_validation(rule)
                self.study.conditional_formatting.add(region, FormulaRule(formula=[formula]))
                self.book.save(self.source)
                self.study.data_validations.dataValidation.clear()
                del self.study.conditional_formatting[region]
                self.shifted(self.open(self.source), [cut])
                ws = openpyxl.load_workbook(self.out)['Study']
                dv, = ws.data_validations.dataValidation
                cf, = ws.conditional_formatting
                self.assertEqual((str(dv.sqref), dv.formula1, str(cf.sqref), cf.rules[0].formula),
                                 (applied, expected, applied, [expected]))

    def test_rule_first_range_removed(self):
        rule = DataValidation(type='whole', operator='between', formula1='$B2', formula2='Control!B2')
        rule.add('D2:D3')
        rule.add('D5:D9')
        self.study.add_data_validation(rule)
        self.book.create_sheet('Control')['B5'] = 17
        self.book.save(self.source)
        self.shifted(self.open(self.source), [shift('deleteRows', row=1, height=2)])
        dv, = openpyxl.load_workbook(self.out)['Study'].data_validations.dataValidation
        self.assertEqual((str(dv.sqref), dv.formula1, dv.formula2), ('D3:D7', '$B3', 'Control!B5'))

    def ordered_rules(self, areas, formula):
        from openpyxl.formatting.rule import FormulaRule
        book = openpyxl.Workbook()
        sheet = book.active
        sheet.title = 'Study'
        sheet['A1'] = 1
        if 'Control' in formula: book.create_sheet('Control')['B5'] = 5
        sheet.add_data_validation(DataValidation(type='custom', formula1=formula, sqref=areas))
        sheet.conditional_formatting.add(areas, FormulaRule(formula=[formula]))
        book.save(self.source)
        # openpyxl sorts the ranges. Excel can keep the original order on a validation.
        part = 'xl/worksheets/sheet1.xml'
        xml = ET.fromstring(parts(self.source)[part])
        for tag in ('conditionalFormatting', 'dataValidation'):
            next(xml.iter(NS + tag)).set('sqref', areas)
        repack(self.source, {part: ET.tostring(xml)})
        return self.open(self.source)

    def test_rule_bounding_corner(self):
        # Excel evaluates D5>0 from B2, even if B2 is outside both areas.
        for areas, after in [('D5:D8 B2:B4', 'D4:D7 B2:B3'), ('B2:B4 D5:D8', 'B2:B3 D4:D7'),
                             ('D2:D4 B5:B8', 'D2:D3 B4:B7'), ('B5:B8 D2:D4', 'B4:B7 D2:D3')]:
            with self.subTest(areas=areas):
                self.shifted(self.ordered_rules(areas, 'D5>0'), [shift('deleteRows', row=1)])
                xml = ET.fromstring(parts(self.out)['xl/worksheets/sheet1.xml'])
                for tag in ('conditionalFormatting', 'dataValidation'):
                    node = next(xml.iter(NS + tag))
                    self.assertEqual((node.get('sqref'), ''.join(node.itertext()).strip()), (after, 'D5>0'))

    def check_rule_pieces(self, expected):
        xml = ET.fromstring(parts(self.out)['xl/worksheets/sheet1.xml'])
        for tag in ('conditionalFormatting', 'dataValidation'):
            self.assertCountEqual([(e.get('sqref'), ''.join(e.itertext()).strip()) for e in xml.iter(NS+tag)], expected)
        self.assertEqual(int(xml.find(NS+'dataValidations').get('count')), len(expected))
        self.assertEqual(len({int(e.get('priority')) for e in xml.iter(NS+'cfRule')}), len(expected))

    def test_insert_delete_rule_pieces(self):
        # Expression formatting and custom validation saved by desktop Excel.
        # Relative references to the left use the formula at each strip's start.
        for area, formula, step, expected in [
                ('B3:B8','B3>B2',shift('deleteRows',row=2), [('B3','B3>#REF!'),('B4:B7','B4>B3')]),
                ('B3:B8','B3>B2',shift('deleteRows',row=4), [('B3:B4 B6:B7','B3>B2'),('B5','B5>#REF!')]),
                ('B3:B8','B3>B2',shift('insertRows',row=4), [('B3:B5 B7:B9','B3>B2'),('B6','B6>B4')]),
                ('B3:B8','B3>B2',shift('insertRows',row=2,height=6), [('B9','B9>B2'),('B10:B14','B10>B9')]),
                ('B3:B8','B3>A2',shift('deleteRows',row=4), [('B3:B4','B3>A2'),('B5:B7','B5>#REF!')]),
                ('B3:B8','B3>A2',shift('insertRows',row=4), [('B3:B5','B3>A2'),('B6:B9','B6>A4')]),
                ('B3:B8','B3>$A2',shift('insertRows',row=4), [('B3:B5 B7:B9','B3>$A2'),('B6','B6>$A4')]),
                ('C3:H3','C3>B3',shift('deleteColumns',col=4), [('C3:D3','C3>B3'),('E3:G3','E3>#REF!')]),
                ('C3:H3','C3>B3',shift('insertColumns',col=4), [('C3:E3','C3>B3'),('F3:I3','F3>D3')]),
                ('D2:D100001','D2>C1',shift('deleteRows',row=4), [('D2:D4','D2>C1'),('D5:D100000','D5>#REF!')]),
                ('D2:D100001','D2>C1',shift('insertRows',row=4), [('D2:D5','D2>C1'),('D6:D100002','D6>C4')]),
                ('D2:D100001','D2>D1',shift('deleteRows',row=4), [('D2:D4 D6:D100000','D2>D1'),('D5','D5>#REF!')]),
                ('K3:N8','K3>J2',shift('insertRows',row=4), [('K3:N5','K3>J2'),('K6:N9','K6>J4')]),
                ('F3:F8','F3>F4',shift('insertRows',row=4), [('F3 F6:F9','F3>F4'),('F4:F5','F4>F6')]),
                ('O3:O8','O3>Q2',shift('deleteRows',row=4), [('O3:O4 O6:O7','O3>Q2'),('O5','O5>#REF!')]),
                ('G3:G8','G3>AVERAGE(G2:G4)',shift('deleteRows',row=4,height=2),
                 [('G3 G6','G3>AVERAGE(G2:G4)'),('G4','G4>AVERAGE(G3:G4)'),('G5','G5>AVERAGE(G5:G6)')]),
                ('Q3:Q8','Q3>SUM(Q1:Q2)',shift('deleteRows',row=4,height=2),
                 [('Q3:Q4','Q3>SUM(Q1:Q2)'),('Q5','Q5>SUM(#REF!)'),('Q6','Q6>SUM(Q5:Q5)')]),
                ('D5:D8 B2:B4','D5>0',shift('deleteRows',row=4), [('D5:D7','F8>0'),('B2','#REF!>0'),('B3:B4','D5>0')]),
                ('A5:A90000','H1>0',shift('deleteRows',row=60), [('A5:A60 A65:A89999','H1>0'),('A61:A63','H58>0'),('A64','#REF!>0')])]:
            with self.subTest(area=area, formula=formula, step=step):
                book = self.ordered_rules(area,formula)
                original = self.source.read_bytes()
                self.shifted(book,[step])
                self.check_rule_pieces(expected)
                self.assertEqual(self.source.read_bytes(), original)

    def test_large_deletion_near_range_formula(self):
        # A large cut can leave only one or two distinct patterns. No rule
        # boundaries are needed for positions that are themselves removed.
        for area, formula, row, expected in [
                ('B3:B8','SUM(B2:B3)>0',100000,[('B3:B8','SUM(B2:B3)>0')]),
                ('B3:B8','SUM(B2:B3)>0',5,[('B3:B4','SUM(B2:B3)>0')]),
                ('B3:B200008','SUM(B2:B3)>0',5,[('B3:B4 B6:B100008','SUM(B2:B3)>0'),('B5','SUM(B5:B5)>0')]),
                ('B200003:B200008','SUM(B200002:B200003)>0',100000,[('B100003:B100008','SUM(B100002:B100003)>0')])]:
            with self.subTest(area=area, row=row):
                book = self.ordered_rules(area,formula)
                self.shifted(book,[shift('deleteRows',row=row-1,height=100000)])
                self.check_rule_pieces(expected)

    def test_rules_divide_as_excel(self):
        # Rules of a few cells around an edit, with the pieces that Excel for Mac 16.118.1 saved for each.
        for area, formula, step, expected in [
                ('D8:D9','D8>D6',shift('deleteRows',row=6), [('D7:D8','D7>D6')]),
                ('D9:D11','D9>D6',shift('deleteRows',row=6,height=2), [('D7:D9','D7>D6')]),
                ('D8:D9','D8>D6+D10',shift('deleteRows',row=6), [('D7','D7>D6+D9'),('D8','D8>#REF!+D10')]),
                ('D8:D9','D8>D6+$A8',shift('deleteRows',row=6), [('D7','D7>D6+$A7'),('D8','D8>#REF!+$A8')]),
                ('D8:D9','D8>D6+$A$20',shift('deleteRows',row=6), [('D7:D8','D7>D6+$A$19')]),
                ('D6:D9','D6>D4',shift('deleteRows',row=6), [('D6','D6>D4'),('D7','D7>D6'),('D8','D8>#REF!')]),
                ('D8:D11','D8>SUM(D5:D6)',shift('deleteRows',row=6,height=2),
                 [('D7','D7>SUM(D6:D6)'),('D8','D8>SUM(#REF!)'),('D9','D9>SUM(D7:D7)')]),
                ('D3:D6','D3>SUM(D4:D5)',shift('deleteRows',row=6,height=2),
                 [('D3:D4','D3>SUM(D4:D5)'),('D5','D5>SUM(D6:D6)'),('D6','D6>SUM(#REF!)')]),
                ('D9:D12','D9>SUM(D$1:D6)',shift('deleteRows',row=6,height=2),
                 [('D7','D7>SUM(D$1:D6)'),('D8','D8>SUM(D$1:D6)'),('D9:D10','D9>SUM(D$1:D6)')]),
                ('D9:D12','D9>SUM(D6:D$20)',shift('deleteRows',row=6,height=2),
                 [('D7:D9','D7>SUM(D6:D$18)'),('D10','D10>SUM(D7:D$18)')]),
                ('D6:D9','D6>SUM(D$1:D4)',shift('insertRows',row=6,height=2),
                 [('D6:D8 D11','D6>SUM(D$1:D4)'),('D9:D10','D9>SUM(D$1:D5)')]),
                ('I3:I8','I3>SUM($A2:H2)',shift('insertRows',row=4), [('I3:I5','I3>SUM($A2:H2)'),('I6:I9','I6>SUM($A4:H4)')]),
                ('D4:D6 D8:D10','D4>D1',shift('deleteRows',row=6), [('D4:D6','D4>D1'),('D7:D9','D7>D5')]),
                ('D9:D11 E13:E15','D9>D6',shift('deleteRows',row=6,height=2), [('D7:D9','D7>D6'),('E11:E13','E11>E8')]),
                ('C4:F4','C4>E4',shift('deleteColumns',col=6,width=2), [('C4:D4','C4>E4'),('E4:F4','E4>#REF!')]),
                ('D4:G4','D4>SUM(E4:F4)',shift('insertColumns',col=6),
                 [('D4 H4','D4>SUM(E4:F4)'),('E4','E4>SUM(F4:H4)'),('F4:G4','F4>SUM(H4:I4)')]),
                ('C4:F4','C4>SUM($A4:E4)',shift('deleteColumns',col=6,width=2), [('C4:D4','C4>SUM($A4:E4)'),('E4:F4','E4>SUM($A4:F4)')]),
                ('C78:H78','C78>XFA78',shift('insertColumns',col=2), [('D78:I78','D78>XFB78')]),
                ('H4:J4','H4>G4',shift('deleteColumns',col=6), [('G4:I4','G4>#REF!')])]:
            with self.subTest(area=area, formula=formula, step=step):
                self.shifted(self.ordered_rules(area,formula),[step])
                self.check_rule_pieces(expected)

    def test_rules_at_the_end_of_the_sheet(self):
        out, back = shift('deleteRows',row=4), shift('insertRows',row=4,height=2)
        left, right = shift('deleteColumns',col=4), shift('insertColumns',col=4,width=2)
        for area, formula, steps, expected in [
                # As Excel for Mac 16.118.1: a rule that reaches the last row or column goes on reaching it.
                ('A1:A1048576','A1>50',[out], [('A1:A1048576','A1>50')]),
                ('A1:A1048576','A1>50',[out,back], [('A1:A1048576','A1>50')]),
                ('B2:B1048576','B2>B1',[out], [('B2:B4 B6:B1048576','B2>B1'),('B5','B5>#REF!')]),
                ('B2:B1048576','B2>B1',[out,back], [('B2:B6 B8:B1048576','B2>B1'),('B7','B7>#REF!')]),
                ('F1:G1048576','F1>$A$1048576',[out], [('F1:G1048576','F1>$A$1048575')]),
                ('F1:G1048576','F1>$A$1048576',[out,back], [('F1:G1048576','F1>#REF!')]),
                ('F1:F1048576','F1<>F2',[out],
                 [('F1:F3 F5:F1048574','F1<>F2'),('F4','F4<>#REF!'),('F1048575:F1048576','F1048575<>F1')]),
                ('B8:XFD8','B8>A8',[left], [('B8:D8 XFC8:XFD8','B8>A8'),('E8:XFB8','E8>#REF!')]),
                ('B8:XFD8','B8>A8',[left,right], [('B8:F8','B8>A8'),('G8:XFD8','G8>#REF!')]),
                ('A30:XFD30','A30<>XFD30',[shift('insertColumns',col=4)],
                 [('A30','A30<>#REF!'),('B30:E30','B30<>A30'),('F30:XFD30','F30<>D30')]),
                # A running total read from far below: no work, and no refusal, for the rows between.
                ('A1000000:A1000010','A1000000>SUM(A$1:A5)',[shift('deleteRows',row=10)],
                 [('A999999:A1000004','A999999>SUM(A$1:A5)'),('A1000005:A1000009','A1000005>SUM(A$1:A10)')]),
                # Differs from the row above, on a whole column. Excel loses this rule above the edit. StatsDirect keeps it.
                ('A1:A1048576','A1<>A1048576',[shift('insertRows',row=4)], [('A1:A5 A7:A1048576','A1<>A1048576'),('A6','A6<>A4')]),
                ('A1:A1048576','A1<>A1048576',[out], [('A1:A4 A6:A1048576','A1<>A1048576'),('A5','A5<>#REF!')]),
                ('A1:A1048576','A1<>A1048576',[shift('insertRows',row=0,height=3)], [('A1:A1048576','A1<>A1048576')]),
                ('A1:A1048576','A1<>A1048576',[shift('insertRows',row=0),shift('insertRows',row=4)],
                 [('A1:A5 A7:A1048576','A1<>A1048576'),('A6','A6<>A4')])]:
            with self.subTest(area=area, formula=formula, steps=steps):
                self.shifted(self.ordered_rules(area,formula),steps)
                self.check_rule_pieces(expected)
        # Cells moved beside such a rule leave it alone. Cells moved within it are refused, because the rule reads the last row.
        book = self.ordered_rules('A1:A1048576','A1<>A1048576')
        self.shifted(book,[shift('down',row=4,col=2)])
        self.check_rule_pieces([('A1:A1048576','A1<>A1048576')])
        self.shifted(book,[shift('down',row=4,col=0)],fail='last row')

    def test_other_kinds_of_rule_divide_as_excel(self):
        # Two bounds, text, a list and a data bar beside each other, as Excel for Mac 16.118.1 saved them.
        from openpyxl.formatting.rule import CellIsRule, DataBarRule, Rule
        text = Rule(type='containsText',operator='containsText',text='5',formula=['NOT(ISERROR(SEARCH("5",G3)))'],
                    dxf=openpyxl.styles.differential.DifferentialStyle(fill=PatternFill('solid',bgColor='CFE2F3')))
        self.study.conditional_formatting.add('C3:C8',CellIsRule(operator='between',formula=['C2','C4'],stopIfTrue=True))
        self.study.conditional_formatting.add('G3:G8',text)
        self.study.conditional_formatting.add('J3:J8',DataBarRule(start_type='min',end_type='max',color='638EC6'))
        whole = DataValidation(type='whole',operator='between',formula1='E2',formula2='E4',promptTitle='Whole',prompt='Between the cells beside',sqref='E3:E8')
        self.study.add_data_validation(whole)
        self.study.add_data_validation(DataValidation(type='list',formula1='$A3:$C3',sqref='H3:H8'))
        self.book.save(self.source)
        key, x14 = 'xl/worksheets/sheet1.xml', '{http://schemas.microsoft.com/office/spreadsheetml/2009/9/main}'
        xm, bar = '{http://schemas.microsoft.com/office/excel/2006/main}', '{A1B2C3D4-0000-4000-8000-000000000001}'
        plain = self.source.read_bytes()
        def look():
            xml = ET.fromstring(parts(self.out)[key])
            rules = [(c.get('sqref'),[f.text for f in c.iter(NS+'formula')],r.get('type')) for c in xml.iter(NS+'conditionalFormatting') for r in c.iter(NS+'cfRule')]
            checks = [(v.get('sqref'),[f.text for f in v if f.text]) for v in xml.iter(NS+'dataValidation')]
            return xml, rules, checks
        for extended in (False,True):
            if extended:
                # Excel saves a data bar twice. The second part has the order numbers of the newer kinds of rule.
                self.source.write_bytes(plain)
                xml = ET.fromstring(parts(self.source)[key])
                block = next(c for c in xml.iter(NS+'conditionalFormatting') if c.get('sqref') == 'J3:J8')
                ET.SubElement(ET.SubElement(ET.SubElement(block.find(NS+'cfRule'),NS+'extLst'),NS+'ext',uri='{B025F937-C7B1-47D3-B67F-A62EFF666E3E}'),x14+'id').text = bar
                group = ET.SubElement(ET.SubElement(ET.SubElement(xml,NS+'extLst'),NS+'ext',uri='{78C0D931-6437-407d-A8EE-F0AAD7539E65}'),x14+'conditionalFormattings')
                item = ET.SubElement(group,x14+'conditionalFormatting')
                data = ET.SubElement(ET.SubElement(item,x14+'cfRule',type='dataBar',id=bar),x14+'dataBar')
                for kind in ('autoMin','autoMax'): ET.SubElement(data,x14+'cfvo',type=kind)
                ET.SubElement(item,xm+'sqref').text = 'J3:J8'
                repack(self.source,{key:ET.tostring(xml)})
            opened = self.open(self.source)
            for step, last, bounds in [
                    (shift('insertRows',row=4),9,[('3 7:9','2','4'),('4:5','3','6'),('6','4','7')]),
                    (shift('deleteRows',row=4),7,[('3 6:7','2','4'),('4','3',None),('5',None,'6')])]:
                with self.subTest(extended=extended,step=step):
                    self.shifted(opened,[step])
                    xml, rules, checks = look()
                    def pieces(col):
                        at = lambda n: '#REF!' if n is None else col+n
                        return [(' '.join(':'.join(col+n for n in part.split(':')) for part in area.split()),[at(a),at(b)]) for area,a,b in bounds]
                    self.assertCountEqual(rules,[(a,f,'cellIs') for a,f in pieces('C')]+
                                          [(f'G3:G{last}',['NOT(ISERROR(SEARCH("5",G3)))'],'containsText'),(f'J3:J{last}',[],'dataBar')])
                    self.assertCountEqual(checks,pieces('E')+[(f'H3:H{last}',['$A3:$C3'])])
                    order = {}
                    for c in xml.iter(NS+'conditionalFormatting'):
                        for r in c.iter(NS+'cfRule'): order.setdefault(r.get('type'),set()).add(int(r.get('priority')))
                    # The pieces keep the place of the rule, before the others.
                    self.assertLess(max(order['cellIs']),min(order['containsText']))
                    self.assertLess(max(order['containsText']),min(order['dataBar']))
                    self.assertTrue(all(r.get('stopIfTrue') == '1' for r in xml.iter(NS+'cfRule') if r.get('type') == 'cellIs'))
                    self.assertEqual(sum(v.get('prompt') == 'Between the cells beside' for v in xml.iter(NS+'dataValidation')),3)
                    self.assertEqual([e.text for e in xml.iter(xm+'sqref')],[f'J3:J{last}'] if extended else [])

    def test_column_settings_at_the_end_of_the_sheet(self):
        # Workbooks often hide every column after the last one in use. Excel keeps them all hidden after these edits.
        hidden = self.study.column_dimensions['E']
        hidden.min, hidden.max, hidden.hidden = 5, 16384, True
        wide = self.study.column_dimensions['C']
        wide.min, wide.max, wide.width = 3, 4, 30
        self.book.save(self.source)
        opened = self.open(self.source)
        out, back = shift('deleteColumns',col=1), shift('insertColumns',col=0,width=2)
        for steps, start, first in [([out],4,2),([back],7,5),([out,back],6,4),([back,out],6,4),([shift('deleteColumns',col=7,width=3)],5,3),
                                    ([shift('insertColumns',col=16383),out],4,2)]:
            with self.subTest(steps=steps):
                self.shifted(opened,steps)
                cols = ET.fromstring(parts(self.out)['xl/worksheets/sheet1.xml']).find(NS+'cols')
                self.assertEqual([(int(c.get('min')),int(c.get('max'))) for c in cols if c.get('hidden') in ('1','true')],[(start,16384)])
                self.assertEqual([(int(c.get('min')),int(c.get('max'))) for c in cols if float(c.get('width',0)) == 30],[(first,start-1)])

    def test_ranges_at_the_end_of_the_sheet(self):
        # The same formulas and names after the same edits in Excel for Mac 16.118.1.
        ranges = ['A2:A1048576','A:A','$A$3:$B$1048576','A1048570:A1048576','2:1048576','B4:XFD4','$B$4:$XFD$4','4:4','B2:XFD1048576']
        summary = self.book.create_sheet('Summary')
        for row, area in enumerate(ranges,1): summary.cell(row,1,f'=COUNT(Study!{area})')
        self.book.defined_names['Down'] = DefinedName('Down',attr_text='Study!$A$2:$A$1048576')
        self.book.defined_names['Across'] = DefinedName('Across',attr_text='Study!$B$4:$XFD$4')
        self.book.save(self.source)
        opened = self.open(self.source)
        out, left = shift('deleteRows',row=4), shift('deleteColumns',col=4)
        for steps, moved in [([out],'A1048569:A1048576'), ([out,shift('insertRows',row=4,height=2)],'A1048571:A1048576'),
                             ([left],None), ([left,shift('insertColumns',col=4,width=2)],None)]:
            with self.subTest(steps=steps):
                self.shifted(opened,steps)
                book = openpyxl.load_workbook(self.out)
                self.assertEqual([book['Summary'].cell(r,1).value for r in range(1,len(ranges)+1)],
                                 [f'=COUNT(Study!{moved if moved and a.startswith("A1048570") else a})' for a in ranges])
                self.assertEqual([book.defined_names[n].attr_text for n in ('Down','Across')],['Study!$A$2:$A$1048576','Study!$B$4:$XFD$4'])

    def test_second_edit_after_rule_split(self):
        steps = [shift('insertRows', row=4),shift('insertRows', row=6)]
        result = [('B3:B5','B3>A2'),('B6:B7','B6>A4'),('B8:B10','B8>A5')]
        book = self.ordered_rules('B3:B8','B3>A2')
        self.shifted(book,steps)
        self.check_rule_pieces(result)
        opened = self.shifted(book,steps[:1])
        self.shifted(opened,steps[1:])
        self.check_rule_pieces(result)

    def test_cross_sheet_rule_pieces(self):
        for formula, step, expected in [
                ('Control!A3>0',shift('insertRows',row=4),[('B3:B8','Control!A3>0')]),
                ('Control!B3>0',shift('insertRows',row=4),[('B3:B4','Control!B3>0'),('B5:B8','Control!B6>0')]),
                ('Control!B3>0',shift('deleteRows',row=4),[('B3:B4','Control!B3>0'),('B5','Control!#REF!>0'),('B6:B8','Control!B5>0')]),
                # Each strip has the formula of its first cell, as Excel for Mac 16.118.1 saves this rule.
                ('SUM(Control!B3:B5)>0',shift('deleteRows',row=4,height=2),
                 [('B3:B4','SUM(Control!B3:B4)>0'),('B5:B6','SUM(Control!B5:B5)>0'),('B7:B8','SUM(Control!B5:B7)>0')])]:
            with self.subTest(formula=formula, step=step):
                book = self.ordered_rules('B3:B8',formula)
                edits = [tab(),tab('Control',shifts=[step])]
                self.assertTrue(self.request('validateInserts',id=book['id'],worksheetEdits=edits).get('ok'))
                self.save(book,edits)
                self.check_rule_pieces(expected)

    def test_excel_extended_rules_after_resave(self):
        # Excel for Mac stores expressions that read another sheet in x14.
        # Retain the inline colour and distinct IDs on the next structural edit.
        x14 = '{http://schemas.microsoft.com/office/spreadsheetml/2009/9/main}'
        xm = '{http://schemas.microsoft.com/office/excel/2006/main}'
        uid = '{http://schemas.microsoft.com/office/spreadsheetml/2014/revision}uid'
        self.book.create_sheet('Control')['B3'] = 10
        self.book.save(self.source)
        key = 'xl/worksheets/sheet1.xml'
        xml = ET.fromstring(parts(self.source)[key])
        exts = ET.SubElement(xml,NS+'extLst')
        def group(uri,name):
            ext = ET.SubElement(exts,NS+'ext',uri=uri)
            return ET.SubElement(ext,x14+name)
        formats = group('{78C0D931-6437-407d-A8EE-F0AAD7539E65}','conditionalFormattings')
        cf = ET.SubElement(formats,x14+'conditionalFormatting')
        clause = ET.SubElement(cf,x14+'cfRule',type='expression',priority='1',stopIfTrue='1',
                               id='{00000000-000E-0000-0300-000001000000}')
        ET.SubElement(clause,xm+'f').text = 'Control!B3>0'
        fill = ET.SubElement(ET.SubElement(clause,x14+'dxf'),NS+'fill')
        pattern = ET.SubElement(fill,NS+'patternFill',patternType='solid')
        ET.SubElement(pattern,NS+'fgColor',rgb='FF00CC77')
        ET.SubElement(cf,xm+'sqref').text = 'B3:B8'
        validations = group('{CCE6A557-97BC-4b89-ADB6-D9C93CAAB3DF}','dataValidations')
        validations.set('count','1')
        dv = ET.SubElement(validations,x14+'dataValidation',type='custom',error='Outside range',showErrorMessage='1')
        dv.set(uid,'{00000000-0002-0000-0300-000000000000}')
        ET.SubElement(ET.SubElement(dv,x14+'formula1'),xm+'f').text = 'Control!B3>0'
        ET.SubElement(dv,xm+'sqref').text = 'B3:B8'
        repack(self.source,{key:ET.tostring(xml)})
        opened = self.open(self.source)
        for kind, expected in [
                ('insertRows',[('B3:B4','Control!B3>0'),('B5:B8','Control!B6>0')]),
                ('deleteRows',[('B3:B4','Control!B3>0'),('B5','Control!#REF!>0'),('B6:B8','Control!B5>0')])]:
            with self.subTest(kind=kind):
                edits = [tab(),tab('Control',shifts=[shift(kind,row=4)])]
                self.assertTrue(self.request('validateInserts',id=opened['id'],worksheetEdits=edits).get('ok'))
                self.save(opened,edits)
                saved = ET.fromstring(parts(self.out)[key])
                self.assertEqual(int(saved.find('.//'+x14+'dataValidations').get('count')),len(expected))
                for tag in ('conditionalFormatting','dataValidation'):
                    rules = saved.findall('.//'+x14+tag)
                    self.assertCountEqual([(e.findtext(xm+'sqref'),e.findtext('.//'+xm+'f')) for e in rules],expected)
                    if tag=='conditionalFormatting':
                        clauses = [e.find(x14+'cfRule') for e in rules]
                        self.assertEqual(len({c.attrib['id'] for c in clauses}),len(expected))
                        self.assertEqual([int(c.get('priority')) for c in clauses],list(range(1,len(expected)+1)))
                        for c in clauses:
                            self.assertEqual(c.get('stopIfTrue'),'1')
                            self.assertEqual(c.find('.//'+NS+'fgColor').get('rgb'),'FF00CC77')
                    else:
                        self.assertEqual(len({e.attrib[uid] for e in rules}),len(expected))
                        self.assertTrue(all(e.get('error')=='Outside range' for e in rules))
        self.shifted(opened,[shift('deleteRows',row=2,height=6)])
        self.assertIsNone(ET.fromstring(parts(self.out)[key]).find(NS+'extLst'))

    def test_rule_after_deleting_table_and_inserting_column(self):
        from openpyxl.formatting.rule import FormulaRule
        table = self.book.create_sheet('Control')
        for value in ['Score',2,4]: table.append([value])
        table.add_table(Table(displayName='Scores',ref='A1:A3'))
        formula = 'COUNT(Scores[Score])>0'
        self.study.add_data_validation(DataValidation(type='custom',formula1=formula,sqref='B3:B8'))
        self.study.conditional_formatting.add('B3:B8',FormulaRule(formula=[formula]))
        self.book.save(self.source)
        self.save(self.open(self.source),[tab(shifts=[shift('insertColumns',col=0)])])
        self.check_rule_pieces([('C3:C8','COUNT(#REF!)>0')])

    def test_partial_shift_requires_separate_rules(self):
        for areas, formula, cut in [
                ('E1:H1', 'A8>0', shift('up', row=7, col=1)),
                ('A5:A90000', 'H1>0', shift('left', row=500, col=7)),
                ('A5:A90000', 'Study!H1>0', shift('left', row=500, col=7))]:
            with self.subTest(areas=areas, formula=formula, cut=cut):
                book = self.ordered_rules(areas, formula)
                original = self.source.read_bytes()
                self.shifted(book, [cut], fail='in Excel')
                self.assertEqual(self.source.read_bytes(), original)
                self.shifted(book, [shift('deleteRows', row=120000)])

    def test_partial_shift_outside_large_rule(self):
        book = self.ordered_rules('A5:A90000', 'H1>0')
        self.shifted(book, [shift('left', row=500, col=11)])
        xml = ET.fromstring(parts(self.out)['xl/worksheets/sheet1.xml'])
        for tag in ('conditionalFormatting', 'dataValidation'):
            node = next(xml.iter(NS + tag))
            self.assertEqual((node.get('sqref'), ''.join(node.itertext()).strip()), ('A5:A90000', 'H1>0'))

    def test_rule_that_reads_another_sheet(self):
        # Preserve partial shift refusals. For whole rows Excel treats a relative reference to the left separately.
        def saved(areas, formula, step, fail=None):
            opened = self.ordered_rules(areas, formula)
            settings = [tab(), tab('Control', shifts=[step])]
            pre = self.request('validateInserts', id=opened['id'], worksheetEdits=settings)
            self.assertIn(fail, pre.get('error', '')) if fail else self.assertTrue(pre.get('ok'), pre)
            self.save(opened, settings, fail=fail)
            if fail: return None
            xml = ET.fromstring(parts(self.out)['xl/worksheets/sheet1.xml'])
            found = {(node.get('sqref'), ''.join(node.itertext()).strip()) for tag in ('conditionalFormatting', 'dataValidation') for node in xml.iter(NS + tag)}
            self.assertEqual(len(found), 1, found)
            return found.pop()
        for step in (shift('down', row=6, col=1), shift('left', row=6, col=0)):
            with self.subTest(step=step): saved('D3:D7', 'Control!B5>0', step, fail='separate validation or conditional formatting rules')
        self.assertEqual(saved('D3:F3', 'Control!B5>0', shift('insertColumns', col=2)), ('D3:F3','Control!B5>0'))
        for step in (shift('insertRows', row=6), shift('deleteRows', row=6), shift('deleteRows', row=4)):
            with self.subTest(step=step):
                self.assertEqual(saved('D3:D7', 'Control!B5>0', step), ('D3:D7','Control!#REF!>0' if step['row']==4 else 'Control!B5>0'))
        for formula, step, after in [('Control!B5>0', shift('insertRows', row=1), 'Control!B6>0'), ('Control!B5>0', shift('insertRows', row=9), 'Control!B5>0'),
                                     ('Control!B5>0', shift('insertColumns', col=0), 'Control!C5>0'), ('Control!B5>0', shift('down', row=6, col=4), 'Control!B5>0'),
                                     ('Control!$B$5>0', shift('insertRows', row=4), 'Control!$B$6>0'), ('Control!$B$5>0', shift('deleteRows', row=4), 'Control!#REF!>0')]:
            with self.subTest(formula=formula, step=step): self.assertEqual(saved('D3:D7', formula, step), ('D3:D7', after))

    def test_rule_insert_at_edge(self):
        # Whole rows and columns inherit rules from above or the left,
        # including when inserted immediately beyond sqref.
        for area, formula, steps, expected, result in [
                ('B3:B8', 'B3>B2', [shift('insertRows', row=8)], 'B3:B9', 'B3>B2'),
                ('B3:B8', 'B3>B2', [shift('insertRows', row=9)], 'B3:B8', 'B3>B2'),
                ('B3:B8', 'B3>B2', [shift('insertRows', row=1)], 'B4:B9', 'B4>B3'),
                ('B3:B8', 'B3>0', [shift('insertRows', row=2)], 'B4:B9', 'B4>0'),
                ('B3:B8', 'B3>0', [shift('insertRows', row=8, height=3)], 'B3:B11', 'B3>0'),
                ('B3:B8 E4:F6', 'B3>0', [shift('insertRows', row=8)], 'B3:B9 E4:F6', 'B3>0'),
                ('B3:B8', 'B3>0', [shift('insertRows', row=8), shift('deleteRows', row=8)], 'B3:B8', 'B3>0'),
                ('D3', 'D3>D2', [shift('insertRows', row=3, height=3)], 'D3:D6', 'D3>D2'),
                ('C3:H3', 'C3>B3', [shift('insertColumns', col=8, width=3)], 'C3:K3', 'C3>B3'),
                ('C3:H3', 'C3>B3', [shift('insertColumns', col=9)], 'C3:H3', 'C3>B3'),
                ('C5', 'C5>0', [shift('insertColumns', col=3)], 'C5:D5', 'C5>0'),
                ('C3:H3', 'C3>0', [shift('insertColumns', col=2, width=3)], 'F3:K3', 'F3>0'),
                ('C3:H3', 'C3>0', [shift('insertColumns', col=1), shift('insertColumns', col=9),
                                    shift('insertColumns', col=9), shift('insertColumns', col=11)], 'D3:L3', 'D3>0'),
                ('C3:H3', 'C3>0', [shift('right', col=8, row=2)], 'C3:H3', 'C3>0'),
                ('B3:B8', 'B3>0', [shift('down', col=1, row=8)], 'B3:B8', 'B3>0')]:
            with self.subTest(area=area, steps=steps):
                self.shifted(self.ordered_rules(area, formula), steps)
                xml = ET.fromstring(parts(self.out)['xl/worksheets/sheet1.xml'])
                for tag in ('conditionalFormatting', 'dataValidation'):
                    node, = xml.iter(NS + tag)
                    self.assertEqual((node.get('sqref'), ''.join(node.itertext()).strip()), (expected, result))

    def test_adjacent_rules_after_insert(self):
        # Excel's result for B3:B8 testing B3>A2, after deleting row 5.
        # Re-inserting row 5 must not leave a hole or copy the error from below.
        from openpyxl.formatting.rule import FormulaRule
        for area, formula in [('B3:B4','B3>A2'), ('B5:B7','B5>#REF!')]:
            self.study.add_data_validation(DataValidation(type='custom', formula1=formula, sqref=area))
            self.study.conditional_formatting.add(area, FormulaRule(formula=[formula]))
        self.study['C1'] = '=SUM(B3:B4)'
        self.study.merge_cells('D3:E4')
        self.book.save(self.source)
        self.shifted(self.open(self.source), [shift('insertRows', row=4)])
        xml = ET.fromstring(parts(self.out)['xl/worksheets/sheet1.xml'])
        for tag in ('conditionalFormatting', 'dataValidation'):
            self.assertEqual([(e.get('sqref'), ''.join(e.itertext()).strip()) for e in xml.iter(NS+tag)],
                             [('B3:B5','B3>A2'), ('B6:B8','B6>#REF!')])
        result = openpyxl.load_workbook(self.out).active
        self.assertEqual(result['C1'].value, '=SUM(B3:B4)')
        self.assertEqual(str(result.merged_cells), 'D3:E4')

    def test_extended_rule_origin(self):
        xm = '{http://schemas.microsoft.com/office/excel/2006/main}'
        x14 = '{http://schemas.microsoft.com/office/spreadsheetml/2009/9/main}'
        part = 'xl/worksheets/sheet1.xml'
        self.book.save(self.source)
        sheet = ET.fromstring(parts(self.source)[part])
        ext = ET.SubElement(ET.SubElement(sheet, NS+'extLst'), NS+'ext', uri='{CCE6A557-97BC-4b89-ADB6-D9C93CAAB3DF}')
        rules = ET.SubElement(ext, x14+'dataValidations', count='1')
        dv = ET.SubElement(rules, x14+'dataValidation', type='custom')
        ET.SubElement(ET.SubElement(dv, x14+'formula1'), xm+'f').text = '$B2>0'
        ET.SubElement(dv, xm+'sqref').text = 'D2:D9'
        repack(self.source, {part: ET.tostring(sheet)})
        self.shifted(self.open(self.source), [shift('deleteRows', row=1)])
        rule = ET.fromstring(parts(self.out)[part]).find('.//'+x14+'dataValidation')
        self.assertEqual((rule.find(xm+'sqref').text, rule.find('.//'+xm+'f').text), ('D2:D8', '$B2>0'))

        self.shifted(self.open(self.source), [shift('insertRows', row=9)])
        rule = ET.fromstring(parts(self.out)[part]).find('.//'+x14+'dataValidation')
        self.assertEqual((rule.find(xm+'sqref').text, rule.find('.//'+xm+'f').text), ('D2:D10', '$B2>0'))

    def test_features_go_with_their_cells(self):
        from openpyxl.formatting.rule import CellIsRule
        ws = self.study
        for row in range(4, 9):
            ws.append([row, row * 3])
        ws.merge_cells('D2:E4')
        ws.merge_cells('D6:E6')
        ws['A3'].comment = Comment('Goes', 'Synthetic')
        ws['A6'].comment = Comment('Stays', 'Synthetic')
        for ranges in ('B3:B3', 'B3:B6'):
            rule = DataValidation(type='whole', operator='greaterThan', formula1='0')
            rule.add(ranges)
            ws.add_data_validation(rule)
            ws.conditional_formatting.add(ranges, CellIsRule(operator='greaterThan', formula=['5'], fill=PatternFill('solid', bgColor='FFFF00')))
        ws['A3'].hyperlink = 'https://www.example.org/'
        ws['A7'].hyperlink = 'https://www.example.org/seven'
        ws.print_area = 'A1:B8'
        ws.print_title_rows = '3:3'
        ws.freeze_panes = 'A2'
        self.book.save(self.source)
        opened = self.open(self.source)
        reply = self.shifted(opened, [shift('deleteRows', row=2)])
        self.assertEqual([(c['row'], c['text']) for c in reply['sheets'][0]['comments']], [(4, 'Stays')])
        result = openpyxl.load_workbook(self.out).active
        self.assertEqual(sorted(str(r) for r in result.merged_cells.ranges), ['D2:E3', 'D5:E5'])
        self.assertEqual([str(d.sqref) for d in result.data_validations.dataValidation], ['B3:B5'])
        self.assertEqual([str(c.sqref) for c in result.conditional_formatting], ['B3:B5'])
        self.assertEqual({c.coordinate: c.hyperlink.target for row in result.iter_rows() for c in row if c.hyperlink}, {'A6': 'https://www.example.org/seven'})
        self.assertIn('$A$1:$B$7', result.print_area)
        self.assertFalse(result.print_title_rows)
        # Everything of the kind goes, and with it each list that would be left empty.
        self.shifted(opened, [shift('deleteRows', row=1, height=6)])
        self.assertEqual(list(openpyxl.load_workbook(self.out).active.merged_cells.ranges), [])
        # Deleting the frozen heading leaves nothing frozen.
        reply = self.shifted(opened, [shift('deleteRows')])
        self.assertIsNone(openpyxl.load_workbook(self.out).active.freeze_panes)
        self.assertIsNone(reply['sheets'][0].get('freeze'))

    def test_deleting_one_frozen_axis_keeps_the_other(self):
        self.study.freeze_panes = 'B2'
        self.book.save(self.source)
        opened = self.open(self.source)
        self.shifted(opened, [shift('deleteRows')])
        self.assertEqual(openpyxl.load_workbook(self.out).active.freeze_panes, 'B1')
        self.shifted(opened, [shift('deleteColumns')])
        self.assertEqual(openpyxl.load_workbook(self.out).active.freeze_panes, 'A2')

    def test_delete_sheet_with_everything_on_it(self):
        from openpyxl.chart import BarChart, Reference
        from openpyxl.workbook.defined_name import DefinedName
        self.rich()
        other = self.book.create_sheet('Other')
        other['A1'] = '=SUM(Study!B2:B3)'
        other['A2'] = '=SUM(Visits[Value])+ROWS(Visits)'
        other['A3'] = '=B1*2'
        other['A4'].comment = Comment('Of the other sheet', 'Synthetic')
        other['B1'] = 4
        for ws in (self.study, other):
            chart = BarChart()
            chart.add_data(Reference(self.study, min_col=2, min_row=1, max_row=3), titles_from_data=True)
            ws.add_chart(chart, 'G2')
        self.book.defined_names.add(DefinedName('Values', attr_text='Study!$B$2:$B$3'))
        self.study.print_area = 'A1:B3'
        self.book.save(self.source)
        # Excel leaves the state of the printer with a sheet that has been printed.
        contents = parts(self.source)
        rels = ET.fromstring(contents['xl/worksheets/_rels/sheet1.xml.rels'])
        ET.SubElement(rels, PACKAGE + 'Relationship', Id='rIdPrinter', Target='../printerSettings/printerSettings1.bin',
                      Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/printerSettings')
        types = contents['[Content_Types].xml'].replace(b'</Types>', b'<Default Extension="bin" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.printerSettings"/></Types>')
        repack(self.source, {'xl/worksheets/_rels/sheet1.xml.rels': ET.tostring(rels), '[Content_Types].xml': types,
                             'xl/printerSettings/printerSettings1.bin': b'printer'})
        self.save(self.open(self.source), [tab('Other')])
        left = parts(self.out)
        self.assertNotIn('xl/printerSettings/printerSettings1.bin', left)
        self.assertFalse([n for n in left if 'table' in n.lower()])
        self.assertEqual(len([n for n in left if n.startswith('xl/charts/chart')]), 1)
        result = openpyxl.load_workbook(self.out)
        self.assertEqual(result.sheetnames, ['Other'])
        self.assertEqual([result['Other'][a].value for a in ('A1', 'A2', 'A3')], ['=SUM(#REF!)', '=SUM(#REF!)+ROWS(#REF!)', '=B1*2'])
        self.assertEqual(result['Other']['A4'].comment.text, 'Of the other sheet')
        self.assertEqual(result.defined_names['Values'].attr_text, '#REF!')

    def test_delete_end_of_a_run_of_sheets(self):
        for name in ('Second', 'Third'):
            self.book.create_sheet(name)['A1'] = 5
        self.book.create_sheet('Total')['A1'] = '=SUM(Study:Third!B2)'
        self.book['Total']['A2'] = '=SUM(Study:Second!B2)'
        self.book.save(self.source)
        opened = self.open(self.source)
        self.save(opened, [tab('Second'), tab('Third'), tab('Total')])
        total = openpyxl.load_workbook(self.out)['Total']
        self.assertEqual([total['A1'].value, total['A2'].value], ['=SUM(Second:Third!B2)', '=SUM(Second!B2)'])
        self.save(opened, [tab('Third'), tab('Total')])
        total = openpyxl.load_workbook(self.out)['Total']
        self.assertEqual([total['A1'].value, total['A2'].value], ['=SUM(Third!B2)', '=SUM(#REF!)'])

    def test_saved_results_hold_until_a_value_or_place_changes(self):
        self.study['C2'], self.study['C3'] = '=B2-A2', '=B3-A3'
        other = self.book.create_sheet('Other')
        other['A1'] = '=SUM(Study!B2:B3)'
        self.book.create_sheet('Unused')['A1'] = 1
        self.book.save(self.source)
        self.results({'xl/worksheets/sheet1.xml': {'C2': 11, 'C3': 14}, 'xl/worksheets/sheet2.xml': {'A1': 28}})
        opened = self.open(self.source)
        new = dict(name='New', sourceName=None)
        kept = ([tab(hiddenSpans=[span(1, 1), span(1, 1, True)]), tab('Other'), tab('Unused')],
                [dict(name="Baseline's", sourceName='Study'), tab('Other'), tab('Unused')],
                [new, tab(), tab('Other'), tab('Unused')], [tab(), tab('Other')])
        for edits in kept:
            for values in ({}, {'New': [number(0, 0, 77)]}) if new in edits else ({},):
                with self.subTest(edits=edits, values=values):
                    self.save(opened, edits, values)
                    self.assertEqual(self.saved_result(edits[-1]['name'] if edits[-1]['name'] == 'Other' else 'Other', 'A1'), 28)
                    self.assertEqual(self.saved_result(next(e['name'] for e in edits if e['sourceName'] == 'Study'), 'C3'), 14)
        edits = [dict(name="Baseline's", sourceName='Study'), tab('Other'), tab('Unused')]
        self.save(opened, edits)
        self.assertEqual(openpyxl.load_workbook(self.out)['Other']['A1'].value, "=SUM('Baseline''s'!B2:B3)")
        # An edited value, moved cells and a used sheet that goes leave no result that may be out of date.
        sheets = [tab(), tab('Other'), tab('Unused')]
        for edits, values in ((sheets, {'Study': [number(1, 1, 13)]}), ([tab(shifts=[shift('insertRows', row=5)]), *sheets[1:]], {}),
                              ([tab('Other'), tab('Unused')], {})):
            with self.subTest(edits=edits):
                self.save(opened, edits, values)
                self.assertIsNone(self.saved_result('Other', 'A1'))

    def test_formula_dependencies_on_tabs_and_layout(self):
        # Separate workbooks so a different volatile function cannot mask a missing check.
        from openpyxl.workbook.defined_name import DefinedName
        self.book.create_sheet('Other')
        rename = [dict(name='Revised', sourceName='Study'), tab('Other')]
        width = [tab(widths=[dict(col=0, width=25)]), tab('Other')]
        hidden = [tab(hiddenSpans=[span(1, 1)]), tab('Other')]
        for formula, value, dependency, edits in [
                ('_xlfn.SHEET()', 2, 'tabs', [dict(name='New', sourceName=None), tab(), tab('Other')]),
                ('_xlfn.SHEETS()', 2, 'tabs', [tab('Other')]),
                ('INDIRECT("Study!B2")', 12, 'tabs', rename),
                ('INDEX(CELL("width",Study!A1),1)', 8, 'format', width),
                ('SUM(Amt)', 28, 'hiddenRows', hidden)]:
            with self.subTest(formula=formula):
                if formula == 'SUM(Amt)':
                    self.book.defined_names.add(DefinedName('Amt', attr_text='SUBTOTAL(109,Study!$B$2:$B$3)'))
                self.book['Other']['B2'] = '=' + formula
                self.book.save(self.source)
                self.results({'xl/worksheets/sheet2.xml': {'B2': value}})
                opened = self.open(self.source)
                self.save(opened, edits)
                self.assertIsNone(self.saved_result('Other', 'B2'))
                self.assertTrue(opened['formulaInputs'][dependency])
                self.save(opened, [tab(freeze=dict(col=1, row=1)), tab('Other')])
                self.assertEqual(self.saved_result('Other', 'B2'), value)

    def test_hidden_rows_change_only_subtotals(self):
        self.study['C2'], self.study['C3'] = '=B2-A2', '=SUBTOTAL(109,B2:B3)'
        self.book.save(self.source)
        self.results({'xl/worksheets/sheet1.xml': {'C2': 11, 'C3': 28}})
        opened = self.open(self.source)
        self.save(opened, [tab(hiddenSpans=[span(0, 0, True)])])
        self.assertEqual(self.saved_result('Study', 'C3'), 28)
        self.save(opened, [tab(hiddenSpans=[span(2, 2)])])
        self.assertIsNone(self.saved_result('Study', 'C3'))

    def header_picture(self):
        """The drawing Excel keeps for a picture in the page header, beside that of the comments."""
        contents = parts(self.source)
        sheet, rels = 'xl/worksheets/sheet1.xml', 'xl/worksheets/_rels/sheet1.xml.rels'
        links = ET.fromstring(contents.get(rels) or b'<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"/>')
        links.insert(0, ET.Element(PACKAGE + 'Relationship', Id='rIdHeader', Target='/xl/drawings/vmlDrawingHF.vml',
                                   Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/vmlDrawing'))
        picture = (b'<xml xmlns:v="urn:schemas-microsoft-com:vml" xmlns:o="urn:schemas-microsoft-com:office:office" xmlns:x="urn:schemas-microsoft-com:office:excel">'
                   b'<v:shape id="CH" type="#_x0000_t75" style="position:absolute;width:20pt;height:20pt"/></xml>')
        text = contents[sheet].decode()
        element = f'<legacyDrawingHF xmlns:r="{REL[1:-1]}" r:id="rIdHeader"/>'
        text = text.replace('<tableParts', element + '<tableParts') if '<tableParts' in text else text.replace('</worksheet>', element + '</worksheet>')
        types = contents['[Content_Types].xml']
        if b'Extension="vml"' not in types:
            types = types.replace(b'</Types>', b'<Default Extension="vml" ContentType="application/vnd.openxmlformats-officedocument.vmlDrawing"/></Types>')
        repack(self.source, {sheet: text.encode(), rels: ET.tostring(links), 'xl/drawings/vmlDrawingHF.vml': picture, '[Content_Types].xml': types})
        return picture

    def test_comment_beside_a_header_picture(self):
        for existing in (False, True):
            with self.subTest(existing=existing):
                if existing:
                    self.study['A2'].comment = Comment('Already here', 'Synthetic')
                self.book.save(self.source)
                picture = self.header_picture()
                opened = self.open(self.source)
                self.assertEqual([c['text'] for c in opened['sheets'][0].get('comments') or []], ['Already here'] if existing else [])
                reply = self.save(opened, [tab(comments=[dict(col=1, row=2, text='Check this', visible=True)])])
                self.assertEqual([(c['text'], c['visible']) for c in reply['sheets'][0]['comments']], [('Already here', False)] * existing + [('Check this', True)])
                self.assertEqual(parts(self.out)['xl/drawings/vmlDrawingHF.vml'], picture)
                kinds = [e.tag.split('}')[1] for e in ET.fromstring(parts(self.out)['xl/worksheets/sheet1.xml'])]
                self.assertEqual(kinds[-2:], ['legacyDrawing', 'legacyDrawingHF'])

    def test_sparse_shift_limit(self):
        self.study['B1048576'] = 88
        self.study['A4'] = 1
        self.book.save(self.source)
        self.shifted(self.open(self.source), [shift('down', 0, 3, 1, 1048572)])
        result = openpyxl.load_workbook(self.out).active
        self.assertEqual(result['A1048576'].value, 1)
        self.assertEqual(result['B1048576'].value, 88)
        self.assertIsNone(result['A4'].value)


    def test_empty_formula_target_overflow(self):
        self.book.create_sheet('Summary')['A1'] = '=Study!A1048576+Study!XFD1'
        self.book.save(self.source)
        opened = self.open(self.source)
        for op, reason in (('insertRows', 'last row'), ('insertColumns', 'last column'),
                           ('down', 'last row'), ('right', 'last column')):
            with self.subTest(op=op):
                self.shifted(opened, [shift(op)], fail=reason)

    def test_freeze_and_view(self):
        self.rich()
        self.study.freeze_panes = 'B2'
        self.study.column_dimensions.group('A', 'C', hidden=True)
        self.study.column_dimensions['A'].width = 23
        self.book.save(self.source)
        opened = self.open(self.source)
        self.assertEqual(opened['sheets'][0]['freeze'], dict(col=1, row=1))
        settings = dict(fontName='Arial', fontSize=14, gridLines=False, headings=False)
        freeze = dict(col=2, row=3)
        saved = self.save(opened, [tab(freeze=freeze, settings=settings, widths=[dict(col=1, width=37)])])
        self.assertEqual(saved['sheets'][0]['freeze'], freeze)
        self.assertEqual(saved['sheets'][0]['settings'], settings)
        self.assertIn(dict(col=1, width=37), saved['sheets'][0]['widths'])
        ws = openpyxl.load_workbook(self.out).active
        self.assertEqual(ws.freeze_panes, 'C4')
        self.assertFalse(ws.sheet_view.showGridLines)
        self.assertFalse(ws.sheet_view.showRowColHeaders)
        self.assertEqual(ws.column_dimensions['A'].width, 23)
        self.assertEqual(ws.column_dimensions['B'].width, 37)
        self.assertTrue(ws.column_dimensions['B'].hidden)
        self.assertEqual(ws.column_dimensions['C'].width, 23)
        self.assertEqual(ws['A1'].font.name, 'Arial')
        self.assertEqual(ws['A1'].font.sz, 14)
        self.assertEqual(ws['C2'].value, '=SUM(B2:B3)')
        self.save(saved, [tab(freeze=dict(col=0, row=0))])
        self.assertIsNone(openpyxl.load_workbook(self.out).active.freeze_panes)

    def test_workbook_without_styles(self):
        # The format allows a workbook without a part for its formats, and simple programs write one. All of its cells are in the General format,
        # whatever format they name. Windows 5.4.22 opens it with plain formats; a save with changes needs the part here.
        self.study['A3'].number_format = self.study['B3'].number_format = '0.000'
        self.book.save(self.source)
        contents = parts(self.source)
        edit = lambda name, pattern: re.subn(pattern, b'', contents[name])
        types, a = edit('[Content_Types].xml', rb'<Override [^>]*styles\.xml[^>]*/>')
        links, b = edit('xl/_rels/workbook.xml.rels', rb'<Relationship [^>]*/relationships/styles"[^>]*/>')
        self.assertEqual((a, b), (1, 1))
        with ZipFile(self.source, 'w', ZIP_DEFLATED) as z:
            for name, data in contents.items():
                if name != 'xl/styles.xml':
                    z.writestr(name, {'[Content_Types].xml': types, 'xl/_rels/workbook.xml.rels': links}.get(name, data))
        self.assertIn(b' s="1"', contents['xl/worksheets/sheet1.xml'])
        before = self.source.read_bytes()
        opened = self.open(self.source)
        values = [('Value', 'text'), ('12', 'number'), ('16', 'number')]
        self.assertEqual([(c['text'], c['kind']) for c in opened['sheets'][0]['cells'] if c['col'] == 1], values)

        def check(book, styles):
            cells = {(c['col'], c['row']): (c['text'], c['kind']) for c in book['sheets'][0]['cells']}
            self.assertEqual([cells[1, r] for r in range(3)], values)
            self.assertEqual([cells.get((c, 1)) for c in (2, 3, 4)], [('2026-12-25 00:00:00', 'datetime'), ('1.01:30:00', 'timespan'), ('0.06', 'number')])
            ws = openpyxl.load_workbook(self.out).active
            self.assertTrue(ws['C2'].is_date and not ws['B3'].is_date)
            self.assertEqual((ws['B3'].number_format, ws['A1'].font.name, ws['A1'].font.sz), ('General', 'Calibri', 11))
            self.assertEqual((ws['E2'].number_format, ws['A1'].font.b), ('0%', True) if styles else ('General', False))
        typed = [dict(col=2, row=1, text='2026-12-25', kind='datetime'), dict(col=3, row=1, text='1.01:30:00', kind='timespan'), dict(col=4, row=1, text='0.06', kind='number')]
        for stream in (False, True):
            reply = self.request('save', id=opened['id'], path=str(self.out), sheets=[dict(name='Study', cells=typed)], stream=stream)
            self.assertTrue(reply.get('ok'), reply)
            self.assertEqual(inconsistencies(self.out), [])
            check(self.open(self.out), False)
        saved = self.save(opened, [tab(styles=[dict(col=4, row=1, numberFormat='0%'), dict(col=0, row=0, bold=True)])], {'Study': typed})
        check(saved, True)
        self.assertEqual({(v['col'], v['row']): v.get('numberFormat') for v in saved['sheets'][0]['styles']}[4, 1], '0%')
        # Nothing is added to a workbook that is saved as it is, and the file that was opened stays as it was.
        reply = self.request('save', id=opened['id'], path=str(self.out), sheets=[dict(name='Study', cells=[])])
        self.assertTrue(reply.get('ok'), reply)
        self.assertNotIn('xl/styles.xml', parts(self.out))
        self.assertEqual(self.source.read_bytes(), before)

    def test_styles(self):
        self.rich()
        self.study['B2'].font = Font(name='Courier', italic=True)
        self.study['B2'].number_format = '0.000'
        self.study.row_dimensions[2].hidden = True
        self.book.save(self.source)
        opened = self.open(self.source)
        lookup = lambda book: {(v['col'], v['row']): v for v in book['sheets'][0]['styles']}
        self.assertTrue(lookup(opened)[1, 1]['italic'])
        self.assertEqual(lookup(opened)[1, 1]['numberFormat'], '0.000')
        styles = [dict(col=1,row=1,bold=True,underline=True,alignment='right',fillColor='#EEFFDD',fontColor='#1144FF'),
                  dict(col=5,row=8,fontName='Arial',fontSize=15,numberFormat='0.00%'),
                  dict(col=6,row=8,fontName='Arial',fontSize=15,numberFormat='0.00%')]
        saved = self.save(opened, [tab(styles=styles)])
        self.assertEqual(lookup(saved)[5, 8]['numberFormat'], '0.00%')
        ws = openpyxl.load_workbook(self.out).active
        self.assertTrue(ws.row_dimensions[2].hidden)
        self.assertTrue(ws['B2'].font.bold and ws['B2'].font.italic)
        self.assertEqual(ws['B2'].font.name, 'Courier')
        self.assertEqual(ws['B2'].font.color.rgb, 'FF1144FF')
        self.assertEqual(ws['B2'].font.underline, 'single')
        self.assertEqual(ws['B2'].alignment.horizontal, 'right')
        self.assertEqual(ws['B2'].fill.fgColor.rgb, 'FFEEFFDD')
        self.assertEqual(ws['B2'].number_format, '0.000')
        self.assertEqual(ws['B2'].value, 12)
        self.assertIsNone(ws['F9'].value)
        self.assertEqual(ws['F9'].font.sz, 15)
        self.assertEqual(ws['F9'].font.name, 'Arial')
        self.assertEqual(ws['F9'].style_id, ws['G9'].style_id)
        self.assertEqual(ws['D5'].comment.text, 'Keep me')
        self.save(saved, [tab(styles=[dict(col=1,row=1,bold=False,underline=False,fillColor='')])])
        ws = openpyxl.load_workbook(self.out).active
        self.assertFalse(ws['B2'].font.bold)
        self.assertFalse(ws['B2'].font.underline)
        self.assertTrue(ws['B2'].font.italic)
        self.assertIsNone(ws['B2'].fill.patternType)

    def test_style_display_budget_preserves_tail(self):
        # One more visible format than the Grid display limit. Moving a column
        # must preserve the style even on the cell the Grid never received.
        for r in range(1, 32770):
            self.study.cell(r, 3, r).number_format = '0.00'
        self.book.save(self.source)
        opened = self.open(self.source, snapshot=str(self.path / 'snapshots'))
        self.assertTrue(opened['sheets'][0]['stylesOmitted'])
        self.assertEqual(len(opened['sheets'][0]['styles']), 32768)
        styles = [dict(col=3, row=0, italic=True)]
        self.save(opened, [tab(shifts=[shift('insertColumns', col=1)], styles=styles)])
        result = openpyxl.load_workbook(self.out)
        self.assertTrue(result.active['D1'].font.italic)
        self.assertEqual(result.active['D32769'].number_format, '0.00')
        self.assertEqual(result.active['D32769'].value, 32769)

    def test_paste_plain_or_sparse_format(self):
        for addr in ('B2', 'B3'):
            cell = self.study[addr]
            cell.font = Font(name='Courier', bold=True, size=15, color='FF112233')
            cell.fill = PatternFill('solid', fgColor='FF0000FF')
            cell.alignment = Alignment(horizontal='right', wrap_text=True)
            cell.protection = Protection(locked=False)
            cell.number_format = '0.00%'
        self.book.save(self.source)
        styles = [dict(col=1, row=1, reset=True), dict(col=1, row=2, reset=True, italic=True)]
        self.save(self.open(self.source), [tab(styles=styles)])
        ws = openpyxl.load_workbook(self.out).active
        for addr in ('B2', 'B3'):
            cell = ws[addr]
            self.assertFalse(cell.font.bold)
            self.assertEqual(cell.font.name, ws['A1'].font.name)
            self.assertEqual(cell.font.sz, ws['A1'].font.sz)
            self.assertEqual(bool(cell.font.italic), addr == 'B3')
            self.assertEqual(cell.number_format, 'General')
            self.assertIsNone(cell.alignment.horizontal)
            self.assertTrue(cell.alignment.wrap_text)
            self.assertFalse(cell.protection.locked)
            self.assertIsNone(cell.fill.patternType)
            self.assertEqual(cell.value, self.study[addr].value)

    def test_changed_table_heading_fails_atomically(self):
        self.study.add_table(Table(displayName='Visits', ref='A1:B3'))
        self.book.create_sheet('Control')['B2'] = '=SUM(Visits[Value])'
        self.book.save(self.source)
        original = self.source.read_bytes()
        opened = self.open(self.source)
        for cuts, c, r, value, kind, cell in (([], 1, 0, 'Updated', 'text', 'B1'),
                                              ([], 1, 0, '', 'blank', 'B1'),
                                              ([], 1, 0, '42', 'number', 'B1'),
                                              ([shift('insertRows')], 1, 1, 'ID', 'text', 'B2'),
                                              ([shift('insertColumns', col=1)], 2, 0, 'New', 'text', 'C1')):
            with self.subTest(cuts=cuts, value=value):
                edits = [tab(shifts=cuts), tab('Control')]
                self.save(opened, edits, {'Study': [dict(col=c, row=r, text=value, kind=kind)]},
                          fail='Study!' + cell + ' is an Excel table heading')
                self.assertEqual(self.source.read_bytes(), original)
        self.save(opened, [tab(), tab('Control')], {'Study': [
            dict(col=1, row=0, kind='text', text='Value'), number(1, 1, 42), number(2, 0, 7)]})
        result = openpyxl.load_workbook(self.out)
        self.assertEqual(result['Study'].tables['Visits'].column_names, ['ID', 'Value'])
        self.assertEqual((result['Study']['B2'].value, result['Study']['C1'].value), (42, 7))
        self.assertEqual(result['Control']['B2'].value, '=SUM(Visits[Value])')

    def test_changed_table_heading_fails_in_a_plain_save(self):
        # The page sends no worksheetEdits when only values changed. A small workbook without formulas could then be patched through
        # ClosedXML, which does not look at its tables: a sheet with a table must not go that way.
        self.study.add_table(Table(displayName='Visits', ref='A1:B3'))
        self.book.save(self.source)
        opened = self.open(self.source)
        def plain(*cells):
            self.out.write_bytes(b'untouched')
            return self.request('save', id=opened['id'], path=str(self.out), sheets=[dict(name='Study', cells=list(cells))])
        for value, kind in (('Updated', 'text'), ('', 'blank'), ('42', 'number')):
            with self.subTest(value=value):
                reply = plain(dict(col=1, row=0, text=value, kind=kind))
                self.assertIn('Study!B1 is an Excel table heading', reply.get('error', ''))
                self.assertEqual(self.out.read_bytes(), b'untouched')
        reply = plain(dict(col=1, row=0, text='Value', kind='text'), number(1, 1, 42))
        self.assertTrue(reply.get('ok'), reply)
        self.assertEqual(inconsistencies(self.out), [])
        self.assertEqual(openpyxl.load_workbook(self.out)['Study']['B2'].value, 42)

    def test_table_without_heading_allows_first_row(self):
        from openpyxl.worksheet.table import TableColumn
        self.study.add_table(Table(displayName='Visits', ref='A2:B3', headerRowCount=0,
                                   tableColumns=[TableColumn(id=1, name='ID'), TableColumn(id=2, name='Value')]))
        self.book.save(self.source)
        self.save(self.open(self.source), [tab()], {'Study': [number(1, 1, 55)]})
        self.assertEqual(openpyxl.load_workbook(self.out)['Study']['B2'].value, 55)

    def test_mixed_table_header_follows_shift(self):
        self.study.add_table(Table(displayName='Visits', ref='A1:B3'))
        self.book.save(self.source)
        settings = [dict(name='Data', sourceName='Study', shifts=[
            shift('insertColumns', col=1), shift('insertRows', row=0),
            shift('insertColumns', col=0)])]
        cells = {'Data': [dict(col=2, row=1, text='Trial score', kind='text'),
                          dict(col=1, row=0, text='Leave me alone', kind='text')]}
        self.save(self.open(self.source), settings, cells)
        ws = openpyxl.load_workbook(self.out).active
        self.assertEqual(ws.tables['Visits'].ref, 'B2:D4')
        self.assertEqual(ws['B1'].value, 'Leave me alone')
        self.assertEqual(ws['C2'].value, 'Trial score')
        self.assertEqual(ws.tables['Visits'].column_names, ['ID', 'Trial score', 'Value'])

    def test_partial_shift_with_notes(self):
        self.study['A2'].comment = Comment('Fixed', 'Synthetic')
        self.study['B3'].comment = Comment('Attached', 'Synthetic')
        self.book.save(self.source)
        settings = [tab(shifts=[shift('down', 1, 1), shift('right', 1, 3)])]
        result = self.save(self.open(self.source), settings)
        ws = openpyxl.load_workbook(self.out).active
        self.assertEqual(ws['A2'].comment.text, 'Fixed')
        self.assertEqual(ws['C4'].value, 16)
        self.assertEqual(ws['C4'].comment.text, 'Attached')
        self.assertEqual({(c['row'], c['col']) for c in result['sheets'][0]['comments']}, {(1, 0), (3, 2)})
        with ZipFile(self.out) as z:
            vml = ET.fromstring(z.read(next(name for name in z.namelist() if name.endswith('.vml'))))
            ns = '{urn:schemas-microsoft-com:office:excel}'
            self.assertEqual({(int(c.find(ns+'Row').text), int(c.find(ns+'Column').text))
                for c in vml.iter(ns+'ClientData')}, {(1,0), (3,2)})

    def test_a_saved_value_keeps_its_kind_in_any_cell_format(self):
        # Only the number format of a cell says whether its stored number is a number, a date or a duration.
        from datetime import datetime
        codes = ['dd/mm/yyyy', 'hh:mm', '[h]:mm:ss', '0%', '#,##0.00;[Red]-#,##0.00', 'General', 'yyyy-mm-dd']
        fill, ws = PatternFill('solid', fgColor='FFFFEE00'), self.study
        for col, code in enumerate(codes, 1):
            for row in range(2, 7):
                cell = ws.cell(row, col, datetime(2026, 3, row) if col == 1 else row / 100)
                cell.number_format, cell.fill, cell.font = code, fill, Font(bold=True)
        ws['I1'] = 'No format'
        self.book.save(self.source)
        values = [('45', 'number'), ('-45.5', 'number'), ('2026-05-01 00:00:00', 'datetime'), ('1.07:30:00', 'timespan'), ('Not done', 'text')]
        cells = [dict(col=col, row=row, text=text, kind=kind) for col in (*range(7), 8) for row, (text, kind) in enumerate(values, 1)]
        for options in ({}, dict(stream=True), dict(worksheetEdits=[tab()])):
            with self.subTest(**options):
                opened = self.open(self.source)
                self.out.unlink(missing_ok=True)
                reply = self.request('save', id=opened['id'], path=str(self.out), sheets=[dict(name='Study', cells=cells)], **options)
                self.assertTrue(reply.get('ok'), reply)
                self.assertEqual(inconsistencies(self.out), [])
                reopened = {(c['col'], c['row']): (c['text'], c['kind']) for c in self.open(self.out)['sheets'][0]['cells']}
                for c in cells:
                    # The worksheet shows 45 in this one format as its date, as Excel does.
                    wanted = ('1900-02-14 00:00:00', 'datetime') if (c['col'], c['row']) == (6, 1) else (c['text'], c['kind'])
                    self.assertEqual(reopened.get((c['col'], c['row'])), wanted, c)
                saved = openpyxl.load_workbook(self.out).active
                for row in saved['A2:G6']:
                    for cell in row: self.assertTrue(cell.font.bold and cell.fill.fgColor.rgb == 'FFFFEE00', cell.coordinate)
                formats = [[cell.number_format for cell in row] for row in saved['A2:G6']]
                short, long = 'm/d/yy h:mm', '[h]:mm:ss'
                self.assertEqual(formats, [['General', 'General', 'General', *codes[3:]], ['General', 'General', 'General', *codes[3:6], 'General'],
                    [codes[0], codes[1], short, short, short, short, codes[6]], [long, long, codes[2], long, long, long, long], codes])
                styles = ET.fromstring(parts(self.out)['xl/styles.xml']).find(NS + 'cellXfs')
                self.assertEqual(int(styles.get('count')), len(styles))

    def test_a_new_column_takes_the_look_and_width_on_its_left(self):
        from datetime import datetime
        fill, ws = PatternFill('solid', fgColor='FFFFEE00'), self.study
        for row in (2, 3):
            for col, value, code in ((1, datetime(2026, 3, row), 'dd/mm/yyyy'), (2, row / 10, '0%'), (3, row, 'General')):
                cell = ws.cell(row, col, value)
                cell.number_format = code
                if col < 3: cell.fill = fill
        ws.column_dimensions['A'].width, ws.column_dimensions['B'].width, ws.column_dimensions['B'].hidden = 24, 31, True
        self.book.save(self.source)
        def saved(*steps, at):
            cells = [dict(col=at, row=1, text='45', kind='number'), dict(col=at, row=2, text='-0.5', kind='number')]
            book = self.save(self.open(self.source), [tab(shifts=list(steps))], {'Study': cells})
            kinds = {(c['col'], c['row']): (c['text'], c['kind']) for c in book['sheets'][0]['cells']}
            self.assertEqual([kinds[at, 1], kinds[at, 2]], [('45', 'number'), ('-0.5', 'number')])
            sheet = ET.fromstring(parts(self.out)['xl/worksheets/sheet1.xml'])
            columns = {n: (float(c.get('width', 0)), c.get('hidden') in ('1', 'true')) for c in sheet.iter(NS + 'col')
                       for n in range(int(c.get('min')), int(c.get('max')) + 1)}
            cell = openpyxl.load_workbook(self.out).active.cell(2, at + 1)
            return cell.number_format, cell.fill.fgColor.rgb if cell.fill.fill_type else None, columns
        insert = lambda col: shift('insertColumns', col=col)
        self.assertEqual(saved(insert(1), at=1), ('General', 'FFFFEE00', {1: (24, False), 2: (24, False), 3: (31, True)}))
        # A new column is in view, also after a hidden one, and nothing is on the left of the first.
        self.assertEqual(saved(insert(2), at=2), ('General', 'FFFFEE00', {1: (24, False), 2: (31, True), 3: (31, False)}))
        self.assertEqual(saved(insert(0), at=0), ('General', None, {2: (24, False), 3: (31, True)}))
        self.assertEqual(saved(shift('insertColumns', col=1, width=2), insert(3), at=3),
                         ('General', 'FFFFEE00', {**{n: (24, False) for n in (1, 2, 3, 4)}, 5: (31, True)}))

    def test_comments(self):
        self.rich()
        self.book.create_sheet('Other')
        self.book.save(self.source)
        opened = self.open(self.source)
        existing = opened['sheets'][0]['comments'][0]
        self.assertEqual((existing['col'], existing['row'], existing['text']), (3, 4, 'Keep me'))
        edits = [tab(comments=[dict(existing, text='Replacement', visible=True)]),
                 tab('Other', comments=[dict(col=2,row=1,text='A&B <reply>\nSecond line',visible=True)])]
        saved = self.save(opened, edits)
        self.assertTrue(saved['sheets'][0]['comments'][0]['visible'])
        self.assertTrue(saved['sheets'][1]['comments'][0]['visible'])
        result = openpyxl.load_workbook(self.out)
        self.assertEqual(result['Study']['D5'].comment.text, 'Replacement')
        self.assertEqual(result['Study']['D5'].comment.author, 'Synthetic')
        self.assertEqual(result['Other']['C2'].comment.text, 'A&B <reply>\nSecond line')
        hidden = self.save(saved, [tab(comments=[dict(existing,text='')]),
                                    tab('Other', comments=[dict(col=2,row=1,text='note',visible=False)])])
        self.assertFalse(hidden['sheets'][1]['comments'][0]['visible'])
        result = openpyxl.load_workbook(self.out)
        self.assertIsNone(result['Study']['D5'].comment)
        self.assertEqual(result['Other']['C2'].comment.text, 'note')

    def test_page_setup_preserves_headers_and_print_options(self):
        self.rich()
        ws = self.study
        ws.page_setup.orientation = 'landscape'
        ws.page_setup.paperSize = ws.PAPERSIZE_A4
        ws.page_setup.scale = 90
        ws.page_setup.blackAndWhite = True
        ws.page_margins.left, ws.page_margins.right = 1.2, 1.5
        ws.page_margins.header, ws.page_margins.footer = 0.35, 0.4
        ws.oddHeader.left.text = 'Test heading'
        self.book.save(self.source)
        opened = self.open(self.source)
        before = opened['sheets'][0]['pageSetup']
        self.assertEqual(before['orientation'], 'landscape')
        self.assertEqual((before['left'], before['right']), (1.2, 1.5))
        self.assertTrue(before['blackAndWhite'])
        change = dict(orientation='portrait', top=0.4, bottom=0.5, blackAndWhite=False)
        saved = self.save(opened, [tab(pageSetup=change)])
        self.assertEqual(saved['sheets'][0]['pageSetup'], dict(before, **change))
        ws = openpyxl.load_workbook(self.out).active
        self.assertEqual((ws.page_margins.top, ws.page_margins.bottom), (0.4, 0.5))
        self.assertEqual((ws.page_margins.header, ws.page_margins.footer), (0.35, 0.4))
        self.assertEqual(ws.page_setup.orientation, 'portrait')
        self.assertFalse(ws.page_setup.blackAndWhite)
        self.assertEqual(str(ws.page_setup.paperSize), ws.PAPERSIZE_A4)
        self.assertEqual(ws.page_setup.scale, 90)
        self.assertEqual(ws.oddHeader.left.text, 'Test heading')
        self.assertIn('D5:E5', ws.merged_cells)

    def test_page_setup_new_sheet_and_validation(self):
        self.book.save(self.source)
        change = dict(orientation='landscape', blackAndWhite=True, top=1.1)
        opened = self.open(self.source)
        settings = [tab(), dict(name='Results', sourceName=None, pageSetup=change,
                               locked=True, comments=[dict(col=0,row=0,text='new')])]
        saved = self.save(opened, settings)
        page = saved['sheets'][1]['pageSetup']
        self.assertEqual(page, dict(change, bottom=0.75, left=0.5, right=0.5))
        ws = openpyxl.load_workbook(self.out)['Results']
        self.assertTrue(ws.protection.sheet)
        self.assertTrue(ws.page_setup.blackAndWhite)
        self.assertEqual(ws.page_margins.left, 0.5)
        self.assertEqual(ws.page_margins.top, 1.1)
        self.assertEqual(ws['A1'].comment.text, 'new')
        with ZipFile(self.out) as z:
            tags = [child.tag.removeprefix(NS) for child in ET.fromstring(z.read('xl/worksheets/sheet2.xml'))]
            order = ['sheetProtection', 'pageMargins', 'pageSetup', 'legacyDrawing']
            self.assertEqual([tag for tag in tags if tag in order], order)
        for bad in (dict(left=-0.1), dict(bottom=101), dict(orientation='diagonal')):
            with self.subTest(bad=bad):
                self.save(opened, [tab(pageSetup=bad)], fail='Invalid')

    def test_invalid_layout(self):
        self.book.save(self.source)
        opened = self.open(self.source)
        for edit in (tab(widths=[dict(col=3,width=256)]), tab(freeze=dict(col=16384,row=1)),
                     tab(comments=[dict(col=0,row=1048576,text='no')]),
                     tab(styles=[dict(col=2,row=3,fontColor='no')])):
            with self.subTest(edit=edit):
                self.save(opened, [edit], fail='Invalid')

    def test_filter_reopen_clear_and_shift(self):
        for i, value in enumerate([12, 16, 0, 16, 12], 2):
            self.study.cell(i, 2, value)
        self.study.row_dimensions[4].hidden = self.study.row_dimensions[12].hidden = True
        self.study.column_dimensions['F'].hidden = True
        self.study.print_area = 'A1:B6'
        self.book.save(self.source)
        def filter_names():
            """Excel keeps the range of a filter in a hidden name of its worksheet."""
            names = ET.fromstring(parts(self.out)['xl/workbook.xml']).iter(NS + 'definedName')
            return [(n.get('localSheetId'), n.get('hidden'), n.text) for n in names if n.get('name') == '_xlnm._FilterDatabase']
        book = self.open(self.source, snapshot=str(self.path/'snapshots'))
        previous = [span(5, 5, True), span(3, 3), span(11, 11)]
        current = [span(5, 5, True), span(2, 4), span(11, 11)]
        criterion = dict(column=1, mode='equals', query='12', header=True, previousSpans=previous,
                         range=dict(x=1, y=0, width=1, height=6))
        edit = tab(filterChanged=True, autoFilter=criterion, hiddenSpans=current)
        saved = self.save(book, [edit])
        sheet = saved['sheets'][0]
        self.assertEqual(sheet['hiddenSpans'], current)
        self.assertEqual(sheet['autoFilter'], criterion)
        self.assertEqual(filter_names(), [('0', '1', "'Study'!$B$1:$B$6")])
        parsed = openpyxl.load_workbook(self.out).active
        self.assertTrue(parsed.sheet_properties.filterMode)
        self.assertEqual(parsed.auto_filter.ref, 'B1:B6')
        self.assertEqual(parsed.auto_filter.filterColumn[0].colId, 0)
        self.assertEqual(parsed.auto_filter.filterColumn[0].customFilters.customFilter[0].val, '12')
        # A normal cell edit must retain both the Excel filter and the manual row provenance.
        again = self.save(saved, [tab()], {'Study':[number(0, 2, 51)]})
        self.assertEqual(again['sheets'][0]['autoFilter'], criterion)
        self.assertEqual(len(filter_names()), 1)
        clear = tab(filterChanged=True, autoFilter=None, hiddenSpans=previous)
        shown = self.save(again, [clear])
        self.assertEqual(shown['sheets'][0]['hiddenSpans'], previous)
        self.assertNotIn('autoFilter', shown['sheets'][0])
        self.assertIsNone(openpyxl.load_workbook(self.out).active.auto_filter.ref)
        self.assertEqual(filter_names(), [])
        self.assertIn('$A$1:$B$6', openpyxl.load_workbook(self.out).active.print_area)
        # The name follows a renamed worksheet that a new one precedes.
        self.save(book, [dict(name='New', sourceName=None), dict(edit, name="Baseline's")])
        self.assertEqual(filter_names(), [('1', '1', "'Baseline''s'!$B$1:$B$6")])
        # The backing file still carries the original filter when the user clears
        # the filter and inserts a row inside that former range before saving.
        clear.update(shifts=[shift('insertRows', row=1)],
                     hiddenSpans=[span(5, 5, True), span(4, 4), span(12, 12)])
        self.assertTrue(self.request('validateInserts', id=again['id'], worksheetEdits=[clear]).get('ok'))
        moved = self.save(again, [clear])
        self.assertEqual(moved['sheets'][0]['hiddenSpans'], clear['hiddenSpans'])
        self.assertEqual(openpyxl.load_workbook(self.out).active['A4'].value, 51)

    def test_filter_validation_and_match_all(self):
        self.book.save(self.source)
        book = self.open(self.source)
        criterion = dict(column=1, mode='nonblank', query='', header=True, previousSpans=[],
                         range=dict(x=0, y=0, width=2, height=3))
        def edit(f, spans=None):
            return tab(filterChanged=True, autoFilter=f, hiddenSpans=spans or [])
        saved = self.save(book, [edit(criterion)])
        self.assertEqual(saved['sheets'][0]['autoFilter'], criterion)
        self.assertNotIn('hiddenSpans', saved['sheets'][0])
        for changes, problem in [
            (dict(header=False), 'header'), (dict(column=2), 'range'),
            (dict(mode='unsupported'), 'criterion'), (dict(mode='equals', query=''), 'criterion'),
            (dict(mode='contains', query='*' * 127), 'Shorten'),
            (dict(range=dict(x=0, y=0, width=2, height=1)), 'range'),
            (dict(range=dict(x=0, y=1048575, width=2, height=2)), 'range'),
            (dict(previousSpans=[span(2, 2)]), 'manually hidden')]:
            with self.subTest(change=changes):
                self.save(book, [edit({**criterion, **changes})], fail=problem)
        self.save(book, [edit(criterion, [span(0, 0)])], fail='visible header')
        self.save(book, [edit(criterion, [span(5, 5)])], fail='outside')

    def test_foreign_filter_or_table_never_replaced(self):
        def verify(active):
            self.book.save(self.source)
            book = self.open(self.source)
            self.assertTrue(book['sheets'][0]['filterBlocked'])
            self.assertEqual(book['sheets'][0]['filterRowsBlocked'], active)
            self.save(book, [tab(filterChanged=True, autoFilter=None, hiddenSpans=[])], fail='Excel filter')
            saved = self.save(book, [tab()], {'Study': [number(0, 2, 99)]})
            self.assertTrue(saved['sheets'][0]['filterBlocked'])
            parsed = openpyxl.load_workbook(self.out).active
            self.assertEqual(parsed['A3'].value, 99)
            return parsed
        self.study.auto_filter.ref = 'A1:B3'
        self.study.auto_filter.add_filter_column(1, ['12'])
        self.assertEqual(verify(True).auto_filter.filterColumn[0].filters.filter, ['12'])
        self.study.auto_filter.ref = None
        self.study.add_table(Table(displayName='Visits', ref='A1:B3'))
        self.assertEqual(verify(False).tables['Visits'].ref, 'A1:B3')

    def test_filter_with_changed_external_state_is_not_ours(self):
        self.book.save(self.source)
        criterion = dict(column=1, mode='equals', query='12', header=True, previousSpans=[],
                         range=dict(x=0, y=0, width=2, height=3))
        self.save(self.open(self.source), [tab(filterChanged=True, autoFilter=criterion, hiddenSpans=[span(2, 2)])])
        for before, after in [(b'val="12"', b'val="16"'), (b'r="3" hidden="1"', b'r="3"'),
                              (b'StatsDirect AutoFilter 1', b'Unknown marker')]:
            changed = self.path/'external.xlsx'
            with ZipFile(self.out) as src, ZipFile(changed, 'w', ZIP_DEFLATED) as dst:
                for part in src.namelist():
                    data = src.read(part)
                    if part == 'xl/worksheets/sheet1.xml':
                        self.assertIn(before, data)
                        data = data.replace(before, after)
                    dst.writestr(part, data)
            sheet = self.open(changed)['sheets'][0]
            self.assertNotIn('autoFilter', sheet)
            self.assertTrue(sheet['filterBlocked'])
            self.assertTrue(sheet['filterRowsBlocked'])


if __name__ == '__main__':
    unittest.main(verbosity=2)
