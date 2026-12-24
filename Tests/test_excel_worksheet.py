"""Round-trip worksheet edits through the workbook driver. All documents are synthetic.

python3 Tests/test_excel_worksheet.py <workbook-driver>
"""
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from xml.etree import ElementTree as ET
from zipfile import ZipFile, ZIP_DEFLATED

import openpyxl
from openpyxl.comments import Comment
from openpyxl.styles import Font, Alignment, PatternFill, Protection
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
            return self.open(self.out)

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
        for edits, failure in (([tab('Other')], 'refers to'),
                               ([tab(), dict(name='study', sourceName='Other')], 'name'),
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
        self.book.create_sheet('Summary')['A1'] = '=Study!B3'
        self.book.save(self.source)
        opened = self.open(self.source)
        self.shifted(opened, [shift('deleteRows', row=2)], fail='reference')
        self.shifted(opened, [shift('deleteColumns', col=1)], fail='reference')
        self.shifted(opened, [shift('up', 1, 2)], fail='reference')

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
        self.book.save(self.source)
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
        parsed = openpyxl.load_workbook(self.out).active
        self.assertTrue(parsed.sheet_properties.filterMode)
        self.assertEqual(parsed.auto_filter.ref, 'B1:B6')
        self.assertEqual(parsed.auto_filter.filterColumn[0].colId, 0)
        self.assertEqual(parsed.auto_filter.filterColumn[0].customFilters.customFilter[0].val, '12')
        # A normal cell edit must retain both the Excel filter and the manual row provenance.
        again = self.save(saved, [tab()], {'Study':[number(0, 2, 51)]})
        self.assertEqual(again['sheets'][0]['autoFilter'], criterion)
        clear = tab(filterChanged=True, autoFilter=None, hiddenSpans=previous)
        shown = self.save(again, [clear])
        self.assertEqual(shown['sheets'][0]['hiddenSpans'], previous)
        self.assertNotIn('autoFilter', shown['sheets'][0])
        self.assertIsNone(openpyxl.load_workbook(self.out).active.auto_filter.ref)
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
