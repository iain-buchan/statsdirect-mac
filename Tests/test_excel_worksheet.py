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
from openpyxl.styles import Font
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


if __name__ == '__main__':
    unittest.main(verbosity=2)
