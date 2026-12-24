"""Real XLSX → typed snapshots → production Grid actions → workbook driver → independent XLSX read.

Run python3 Tests/test_excel_grid_actions.py <workbook-driver> <node> with openpyxl 3.1.
Every workbook is created in a temporary directory. There is no UI or live data.
"""
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

import openpyxl
from openpyxl.comments import Comment
from openpyxl.styles import Font
from openpyxl.workbook.defined_name import DefinedName
from openpyxl.worksheet.formula import ArrayFormula

ROOT = Path(__file__).resolve().parents[1]
DRIVER, NODE = sys.argv[1:3]
del sys.argv[1:3]


class GridWorkbook(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.directory = Path(self.tmp.name)
        book = openpyxl.Workbook()
        s = book.active
        s.title = 'Study'
        for row in [['ID','Value','Category','Derived'],[1,12,'one','=B2+B3'],[2,16,'two'],[3,18,'three']]:
            s.append(row)
        s['B2'].comment = Comment('existing value','Synthetic')
        s['B2'].font = Font(name='Arial',bold=True)
        book.create_sheet('Reference')['A1']="='Study'!$B$3"
        book.create_sheet('Unused')['B2']='remove this tab'
        book.defined_names.add(DefinedName('CheckValue', attr_text="'Study'!$B$3"))
        book.save(self.directory/'seed.xlsx')

    def flow(self, mode):
        subprocess.run([NODE, ROOT/'Tests/grid-actions.mjs', self.directory, DRIVER, mode,
                        ROOT/'FullEngine/publish/StatsDirectEngine.dylib'], check=True)
        return openpyxl.load_workbook(self.directory/'saved.xlsx')

    def test_tabs(self):
        b = self.flow('tabs')
        self.assertEqual(b.sheetnames,["Study's controls",'Sheet 1','Reference'])
        self.assertEqual(b['Reference']['A1'].value,"='Study''s controls'!$B$3")
        self.assertEqual(b.defined_names['CheckValue'].attr_text,"'Study''s controls'!$B$3")
        self.assertEqual(b['Sheet 1']['A2'].comment.text,'new tab')
        self.assertEqual(b['Sheet 1']['A2'].value,45)
        b = openpyxl.load_workbook(self.directory/'second.xlsx')
        self.assertEqual(b['Sheet 1']['A2'].value,46)
        self.assertTrue(b['Sheet 1'].protection.sheet)

    def test_mixed(self):
        b = self.flow('mixed')
        for x in (b,openpyxl.load_workbook(self.directory/'second.xlsx')):
            s = x['Study']
            self.assertEqual(list(s.values),[('Output A','ID','Output B','Value','Category','Derived'),
                (7,1,21,12,'one','=D2+D4'), (None,100,24,28,None,None),
                (8,2,26,35,'two',None), (9,3,27,18,'three',None)])
            self.assertIn(x['Reference']['A1'].value,("='Study'!$D$4","=Study!$D$4"))
            self.assertIn(x.defined_names['CheckValue'].attr_text,("'Study'!$D$4","Study!$D$4"))
            self.assertEqual(s['D2'].comment.text,'existing value')
            self.assertTrue(s['D2'].font.bold)
            self.assertTrue(s['D4'].font.italic)
            self.assertEqual(s['D4'].number_format,'0.00')
            self.assertEqual(s['D4'].alignment.horizontal,'right')
            self.assertEqual(s['D4'].fill.fgColor.rgb,'FFBADA55')
            self.assertEqual(s.freeze_panes,'B2')
            self.assertFalse(s.sheet_view.showGridLines)
            self.assertFalse(s.sheet_view.showRowColHeaders)
            self.assertEqual(s.column_dimensions['D'].width,24.25)
            self.assertEqual(s.column_dimensions['E'].hidden,x is b)
            self.assertEqual(s.row_dimensions[3].hidden,x is b)
            self.assertEqual(s['D4'].comment.text if s['D4'].comment else None,'changed before shift' if x is b else None)

    def test_shift(self):
        b = self.flow('shift')
        self.assertEqual(list(b['Study'].values),[('ID','Value','Category','Derived'),(1,12,None,'=B2+B3'),(2,16,'two',None),(3,None,'three',None)])

    def test_reset_paste_and_page_setup(self):
        self.flow('reset')
        for i, title in enumerate(['saved','second']):
            s = openpyxl.load_workbook(self.directory/(title+'.xlsx'))['Study']
            self.assertFalse(s['B2'].font.bold)
            self.assertEqual(s['B2'].value, 12 if not i else 1)
            self.assertEqual(bool(s['B2'].comment),not i)
            self.assertTrue(s.page_setup.blackAndWhite)
            self.assertEqual(s.page_setup.orientation,'landscape')
            self.assertEqual(s.page_margins.left,1.125)

    def test_go_to_fill_right(self):
        book = self.flow('navigate')
        sheet = book['Study']
        self.assertEqual(sheet['C3'].value, 16)
        self.assertEqual(sheet['C2'].value, 'one')
        self.assertEqual(sheet['C4'].value, 'three')
        self.assertEqual(sheet['D2'].value, '=B2+B3')

    def test_extra_output_preserves_adjacent_column(self):
        book = self.flow('extra')
        self.assertEqual(list(book['Study'].values), [
            ('Out 1', 'Out 2', 'Out 3', 'Category', 'Derived'),
            (100, 200, 300, 'one', '=B2+B3'),
            (None, None, None, 'two', None),
            (None, None, None, 'three', None)])

    def test_protected_outputs(self):
        source = self.directory / 'seed.xlsx'
        book = openpyxl.load_workbook(source)
        s = book['Study']
        s.merge_cells('B3:C3')
        s['B7'] = 'Vertical merge'
        s.merge_cells('B7:B8')
        s['E12'] = ArrayFormula(ref='E12:F12', text='=A2:B2*2')
        book.save(source)
        result = self.flow('guard')['Study']
        self.assertEqual(result['A2'].value, 91)
        self.assertEqual(result['B3'].value, 16)
        self.assertIn('B3:C3', result.merged_cells)
        self.assertIn('B7:B8', result.merged_cells)
        self.assertEqual(result['E12'].value.ref, 'E12:F12')
        self.assertEqual(result['E12'].value.text, '=A2:B2*2')

    def test_sort(self):
        b = self.flow('sort')
        s = b['Study']
        self.assertEqual(list(s.values),[('ID','Value','Category','Derived'),(3,18,'edited','=B2+B3'),(2,16,'two',None),(1,12,'one',None)])
        self.assertTrue(s.row_dimensions[3].hidden)
        self.assertFalse(s['B2'].font.bold)
        self.assertTrue(s['B4'].font.bold)
        self.assertIsNone(s['B2'].comment)
        self.assertEqual(s['B4'].comment.text,'existing value')

    def test_clipboard(self):
        b = self.flow('clipboard')
        s = b['Study']
        self.assertEqual(s['B3'].value,12)
        self.assertEqual(s['C3'].value,'one')
        self.assertIsNone(s['C4'].value)
        self.assertTrue(s['B3'].font.bold)
        self.assertEqual(s['B3'].comment.text,'existing value')


if __name__ == '__main__':
    unittest.main(verbosity=2)
