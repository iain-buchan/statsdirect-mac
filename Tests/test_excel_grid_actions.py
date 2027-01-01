"""Real XLSX → typed snapshots → production Grid actions → workbook driver → independent XLSX read.

Run python3 Tests/test_excel_grid_actions.py <workbook-driver> <node> with openpyxl 3.1.
Every workbook is created in a temporary directory. There is no UI or live data.
"""
from pathlib import Path
import datetime, subprocess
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


# A date typed without its year is of the current one, as in Excel: 1/2 is 1 February.
FEBRUARY_1 = (datetime.date.today().replace(month=2, day=1) - datetime.date(1899, 12, 30)).days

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

    # What Microsoft Excel for Mac 16.118 stores for each entry in the United Kingdom, and its number format, typed by hand.
    ENTRIES = [
        ('6%',0.06,'0%'), ('6.555%',0.06555,'0.00%'), ('(6%)',-0.06,'0%'), ('£5',5,'"£"#,##0_);[Red]\\("£"#,##0\\)'),
        ('£1,234.50',1234.5,'"£"#,##0.00_);[Red]\\("£"#,##0.00\\)'), ('(£5)',-5,'"£"#,##0_);[Red]\\("£"#,##0\\)'), ('$5','$5','General'),
        ('(5)',-5,'General'), ('1,234',1234,'#,##0'), ('1,234.5',1234.5,'#,##0.00'), ('1e3',1000,'0.00E+00'), ('12,34','12,34','General'),
        ('0 1/2',0.5,'# ?/?'), ('2 13/25',2.52,'# ??/??'), ('10/100','10/100','General'), ('1/2',FEBRUARY_1,'d-mmm'), ('5/6/2020',43987,'mm-dd-yy'),
        ('31/12/2020',44196,'mm-dd-yy'), ('12/31/2020','12/31/2020','General'), ('2020-06-05',43987,'mm-dd-yy'), ('5 June 2020',43987,'d-mmm-yy'),
        ('June 2020',43983,'mmm-yy'), ('29/2/2021','29/2/2021','General'), ('1/1/1900',1,'mm-dd-yy'), ('29/2/1900',60,'mm-dd-yy'), ('10:30',0.4375,'h:mm'),
        ('10:30:15',0.43767361111111114,'h:mm:ss'), ('10:30:15.5',0.43767939814814816,'mmss.0'), ('10:30 PM',0.9375,'h:mm AM/PM'),
        ('9:55:33 PM',0.9135763888888889,'h:mm:ss AM/PM'), ('24:00',1,'[h]:mm:ss'), ('25:30',1.0625,'[h]:mm:ss'), ('5/6/2020 10:30',43987.4375,'m/d/yy h:mm'),
        ('TRUE',True,'General'), ('NA','NA','General'), ("'5",'5',None), ('SEPT2','SEPT2','General'), ('0012','0012',None),
    ]

    def stored(self, name):
        # The numbers as they are in the file. openpyxl makes dates of them, and knows no 29 February 1900.
        import re, xml.etree.ElementTree as ET, zipfile
        s = '{http://schemas.openxmlformats.org/spreadsheetml/2006/main}'
        with zipfile.ZipFile(self.directory/name) as z:
            sheet = ET.fromstring(z.read('xl/worksheets/sheet1.xml')); styles = ET.fromstring(z.read('xl/styles.xml'))
            strings = [''.join(t.text or '' for t in i.iter(s+'t')) for i in ET.fromstring(z.read('xl/sharedStrings.xml'))] if 'xl/sharedStrings.xml' in z.namelist() else []
        codes = {int(f.get('numFmtId')): f.get('formatCode') for f in styles.iter(s+'numFmt')}
        ids = [int(x.get('numFmtId', 0)) for x in styles.find(s+'cellXfs')]
        cells = {}
        for c in sheet.iter(s+'c'):
            kind, value = c.get('t'), c.findtext(s+'v')
            text = ''.join(t.text or '' for t in c.iter(s+'t')) if kind == 'inlineStr' else strings[int(value)] if kind == 's' else value
            number = ids[int(c.get('s', 0))]
            cells[c.get('r')] = (value == '1' if kind == 'b' else text if kind in ('s','inlineStr','str') else float(value) if value else None,
                                 codes.get(number) or openpyxl.styles.numbers.BUILTIN_FORMATS.get(number), number)
        return cells

    def test_typed_entries(self):
        import json
        doc = openpyxl.Workbook(); s = doc.active; s.title = 'Study'
        kept = [('0.00','5/6/2020',43987,'0.00'), ('0.00','6%',0.06,'0.00'), ('0%','£5',5,'"£"#,##0_);[Red]\\("£"#,##0\\)'), ('0%','6',0.06,'0%'), ('"£"#,##0.00','5',5,'"£"#,##0.00'),
                ('dd/mm/yyyy','7/6/2020',43989,'dd/mm/yyyy'), ('dd/mm/yyyy','45',45,'General'), ('@','5/6/2020','5/6/2020','@'), ('h:mm','11:15',0.46875,'h:mm')]
        for row, (code, *_) in enumerate(kept, 1): s.cell(row,3).number_format = code; s.cell(row,3).font = Font(name='Arial',bold=True)
        s['E3'] = 'end'                      # a word in row 1 would make it a row of column names
        doc.save(self.directory/'seed.xlsx')
        typed = [[0,r,entry] for r, (entry, *_) in enumerate(self.ENTRIES)] + [[2,r,entry] for r, (_,entry,*_) in enumerate(kept)]
        (self.directory/'typed.json').write_text(json.dumps(typed))
        self.flow('typed')
        for name in ('saved.xlsx','new.xlsx'):
            cells = self.stored(name)
            for row, (entry, value, code) in enumerate(self.ENTRIES, 1):
                with self.subTest(file=name, entry=entry):
                    found, format, number = cells[f'A{row}']
                    self.assertEqual(type(found) if isinstance(value,(str,bool)) else float, type(value) if isinstance(value,(str,bool)) else float)
                    if isinstance(value,(str,bool)): self.assertEqual(found, value)
                    else: self.assertAlmostEqual(found, value, 12)
                    if code: self.assertEqual(format, code)
                    # Excel's own short date and time follow the region of the reader, so they have to be named by their numbers.
                    if code and code[0] != '"': self.assertLess(number, 164)
        cells = self.stored('saved.xlsx')
        for row, (before, entry, value, code) in enumerate(kept, 1):
            with self.subTest(cell=before, entry=entry):
                found, format, _ = cells[f'C{row}']
                self.assertEqual(found, value) if isinstance(value,str) else self.assertAlmostEqual(found, value, 12)
                self.assertEqual(format, code)
        self.assertTrue(openpyxl.load_workbook(self.directory/'saved.xlsx')['Study']['C2'].font.bold)

    def test_rule_history(self):
        from openpyxl.formatting.rule import FormulaRule
        from openpyxl.worksheet.datavalidation import DataValidation
        doc = openpyxl.Workbook()
        sheet = doc.active
        for row in range(1,13): sheet.append([row, row+20, row+40])
        for area, formula in [('B3:B8','B3>A2'), ('C2:C11','C2>0')]:
            sheet.add_data_validation(DataValidation(type='custom',sqref=area,formula1=formula))
            sheet.conditional_formatting.add(area,FormulaRule(formula=[formula]))
        doc.save(self.directory/'seed.xlsx')
        self.flow('ruleHistory')
        original = [('B3:B8','B3>A2'),('C2:C11','C2>0')]
        first = [('B3:B5','B3>A2'),('B6:B9','B6>A4'),('C2:C12','C2>0')]
        second = [('B3:B5','B3>A2'),('B6:B7','B6>A4'),('B8:B10','B8>A5'),('C2:C13','C2>0')]
        for name, expected in [('first',first), ('undo',original), ('redo',first), ('second',second), ('undo2',first), ('saved',second)]:
            with self.subTest(checkpoint=name):
                current = openpyxl.load_workbook(self.directory/(name+'.xlsx')).active
                self.assertCountEqual([(str(d.sqref),d.formula1) for d in current.data_validations.dataValidation],expected)
                self.assertCountEqual([(str(c.sqref),r.formula[0]) for c in current.conditional_formatting for r in c.rules],expected)
                self.assertEqual([c.value for c in current['A'] if c.value is not None],list(range(1,13)))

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

    def test_look_of_new_cells(self):
        from openpyxl.styles import Font, PatternFill
        from openpyxl.worksheet.table import Table
        book = openpyxl.Workbook()
        s, t = book.active, book.create_sheet('Table')
        s.title = 'Study'
        for r in range(1, 7):
            for c in range(1, 4):
                cell = s.cell(r, c, r * 10 + c)
                if r < 3:
                    cell.number_format = {1: 'General', 2: '0.0%' if r == 2 else '@', 3: 'dd/mm/yyyy'}[c]
                    cell.font = Font(bold=r == 1, italic=r == 2)
                    if c < 3: cell.fill = PatternFill('solid', fgColor='FFFFEE00' if r == 1 else 'FF00EE00')
        for r, row in enumerate([('Seen', 'Rate'), (46000, 0.5), (46001, 0.25)], 2):
            for c, value in enumerate(row, 2):
                cell = t.cell(r, c, value)
                if r == 2: cell.fill = PatternFill('solid', fgColor='FFFFEE00')
                cell.number_format = '@' if r == 2 else 'dd/mm/yyyy' if c == 2 else '0%'
        t.add_table(Table(displayName='Visits', ref='B2:C4'))
        book.save(self.directory/'seed.xlsx')
        result = self.flow('looks')
        self.assertEqual([c.value for c in result['Table']['C'][1:5]], ['Rate', None, 0.5, 0.25])
        self.assertEqual(result['Table'].tables['Visits'].ref, 'B2:C5')
        self.assertEqual([(c.number_format, c.fill.fgColor.rgb) for c in result['Table']['B3:C3'][0]], [('dd/mm/yyyy', 'FFFFEE00'), ('0%', 'FFFFEE00')])

    def table_book(self):
        from openpyxl.worksheet.table import Table, TableColumn, TableFormula
        book = openpyxl.Workbook()
        s = book.active
        s.title = 'Study'
        for r, row in enumerate([('Group', 'Dose', 'Double'), ('A', 10), ('B', 20), ('A', 30), ('B', 40)], 2):
            for c, value in enumerate(row, 2):
                s.cell(r, c, value)
            if r > 2:
                s.cell(r, 4, f'=C{r}*2')
        fields = [TableColumn(id=i, name=n) for i, n in enumerate(('Group', 'Dose', 'Double'), 1)]
        fields[2].calculatedColumnFormula = TableFormula(attr_text='C3*2')
        s.add_table(Table(displayName='Trial', ref='B2:D6', tableColumns=fields))
        s['G1'] = '=SUM(Trial[Dose])'
        book.save(self.directory/'seed.xlsx')

    def test_new_columns_in_a_table(self):
        self.table_book()
        s, names = self.flow('headings')['Study'], ['Group', 'Week', 'Column3', 'Column2', 'Dose', 'Double']
        self.assertEqual((s.tables['Trial'].ref, [c.name for c in s.tables['Trial'].tableColumns]), ('B3:G7', names))
        self.assertEqual([c.value for c in s[3]][1:7], names)

    def test_rows_in_a_table(self):
        self.table_book()
        s = self.flow('tables')['Trial data']
        self.assertEqual(s.tables['Trial'].ref, 'B2:D8')
        self.assertEqual([[c.value for c in row] for row in s['B2:D8']], [['Group', 'Dose', 'Double'], [None, None, '=C3*2'], ['A', 10, '=C4*2'],
                         ['B', 20, '=C5*2'], ['C', 25, '=C6*2'], ['A', 30, '=C7*2'], ['B', 40, '=C8*2']])
        self.assertEqual(s['G1'].value, '=SUM(Trial[Dose])')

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

    def test_sort_replace_preserves_types(self):
        from datetime import datetime, timedelta
        book = openpyxl.Workbook()
        s = book.active
        s.append(['Key', 'Value', 'Day', 'Duration', 'Flag', 'Subject'])
        s.append([2, 'Void', 'Void', 'Void', 'Void', 9])
        s.append([1, 12, datetime(2026, 1, 5), timedelta(hours=30, minutes=15), True, '0012'])
        book.save(self.directory/'seed.xlsx')
        saved = self.flow('sortReplace').active
        self.assertEqual(list(saved.values)[1:],
                         [(1, 99, datetime(2025, 1, 5), timedelta(hours=30, minutes=34), False, '13'),
                          (2, 'Void', 'Void', 'Void', 'Void', 9)])
        self.assertEqual([c.data_type for c in saved[2]], ['n', 'n', 'd', 'd', 'b', 's'])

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
        self.assertFalse(s.row_dimensions[3].hidden)
        self.assertFalse(s['B2'].font.bold)
        self.assertTrue(s['B4'].font.bold)
        self.assertIsNone(s['B2'].comment)
        self.assertEqual(s['B4'].comment.text,'existing value')

    def sort_seed(self, *, manual=True, foreign=False, formula=False):
        b = openpyxl.Workbook()
        s = b.active
        s.title = 'Study'
        s.append(['Score', 'ID', 'Group', 'Outside'])
        for row, score in enumerate([8, 9, 10, 2, 3, 3, 0, -99], 2):
            s.append([score, 'ID-'+str(row), 'skip' if row in (3, 5) else 'keep', row])
        for row in range(1, 10):
            s.cell(row, 2).hyperlink = f'https://example.invalid/id-{row}'
            s.cell(row, 2).hyperlink.tooltip = f'Details {row}'
        s['D2'].hyperlink = 'https://example.invalid/outside'
        s.column_dimensions['B'].hidden = True
        if manual:
            s.row_dimensions[4].hidden = True
        s['B4'].comment = Comment('Fourth row', 'Synthetic')
        s['B4'].font = Font(bold=True)
        s['B3'].comment = Comment('Second record', 'Synthetic')
        if formula:
            s['B4'] = '=A4+100'
        if foreign:
            s.auto_filter.ref = 'A1:C8'
            s.auto_filter.add_filter_column(2, ['keep'])
            s.sheet_properties.filterMode = True
            s.row_dimensions[3].hidden = s.row_dimensions[5].hidden = True
        b.save(self.directory/'seed.xlsx')
        return list(s.values)

    def check_sorted(self, sheet, seed, order, hidden):
        # Compare every selected field, not just the key. Column D and the
        # sentinel below the range stay put. The two scores of 3 stay stable.
        expected = [seed[0]] + [seed[source-1][:3] + (row,) for row, source in enumerate(order, 2)] + [seed[-1]]
        self.assertEqual(list(sheet.values), expected)
        self.assertTrue(sheet.column_dimensions['B'].hidden)
        self.assertEqual([i for i in range(1, 10) if sheet.row_dimensions[i].hidden], hidden)
        self.assertEqual(sheet['B1'].hyperlink.target,'https://example.invalid/id-1')
        self.assertEqual(sheet['B9'].hyperlink.target,'https://example.invalid/id-9')
        self.assertEqual(sheet['D2'].hyperlink.target,'https://example.invalid/outside')
        for row, source in enumerate(order, 2):
            cell = sheet.cell(row, 2)
            self.assertEqual(cell.hyperlink.target, f'https://example.invalid/id-{source}')
            self.assertEqual(cell.hyperlink.tooltip, f'Details {source}')
            self.assertEqual(cell.font.bold, source == 4)
            self.assertEqual(cell.comment.text if cell.comment else None,
                             {3:'Second record', 4:'Fourth row'}.get(source))

    def test_sort_hyperlinks_then_shift(self):
        from openpyxl.worksheet.hyperlink import Hyperlink
        seed = openpyxl.load_workbook(self.directory/'seed.xlsx')
        s = seed['Study']
        s['A2'].hyperlink = 'https://example.invalid/first'
        s['A3'].hyperlink = Hyperlink(ref='A3', location='Reference!B4', tooltip='second')
        seed.save(self.directory/'seed.xlsx')
        result = self.flow('linkShift')['Study']
        self.assertEqual([result[f'B{r}'].value for r in (3,4,5)], [3,2,1])
        self.assertIsNone(result['B3'].hyperlink)
        self.assertEqual(result['B4'].hyperlink.location, 'Reference!B4')
        self.assertEqual(result['B4'].hyperlink.tooltip, 'second')
        self.assertEqual(result['B5'].hyperlink.target, 'https://example.invalid/first')

    def test_sort_hidden_ids_without_hidden_rows(self):
        seed = self.sort_seed(manual=False)
        self.check_sorted(self.flow('sortIds')['Study'], seed, [8, 5, 6, 7, 2, 3, 4], [])

    def test_sort_waits_until_a_row_hidden_by_hand_is_shown(self):
        seed = self.sort_seed()
        self.check_sorted(self.flow('sortManual')['Study'], seed, [8, 5, 6, 7, 2, 3, 4], [])

    def test_sort_mixed_hidden_and_filter_rows(self):
        seed = self.sort_seed()
        sheet = self.flow('sortMixed')['Study']
        order = [8, 3, 4, 5, 6, 7, 2]
        self.check_sorted(sheet, seed, order, [3, 4, 5])
        self.assertEqual(sheet.auto_filter.ref, 'A1:C8')
        self.assertEqual(sheet.auto_filter.filterColumn[0].colId, 2)
        self.assertEqual(sheet.auto_filter.filterColumn[0].customFilters.customFilter[0].val, 'keep')
        cleared = openpyxl.load_workbook(self.directory/'second.xlsx')['Study']
        self.check_sorted(cleared, seed, order, [4])
        self.assertIsNone(cleared.auto_filter.ref)

    def test_sort_preserves_externally_filtered_rows(self):
        seed = self.sort_seed(foreign=True)
        sheet = self.flow('sortForeign')['Study']
        # Excel does not distinguish manual row 4, so all three stay fixed.
        self.check_sorted(sheet, seed, [8, 3, 4, 5, 6, 7, 2], [3, 4, 5])
        self.assertEqual(sheet.auto_filter.filterColumn[0].filters.filter, ['keep'])

    def test_sort_refuses_formula_in_hidden_cell(self):
        seed = self.sort_seed(manual=False, formula=True)
        self.check_sorted(self.flow('sortFormula')['Study'], seed, [2, 3, 4, 5, 6, 7, 8], [])

    def check_clipboard_rows(self, mode):
        foreign = mode == 'copyForeign'
        b = openpyxl.Workbook()
        s = b.active
        s.title = 'Study'
        s.append(['Score', 'ID', None, 'Value', 'Group'])
        for row in range(2, 9):
            s.append([] if row == 7 else
                     [11*row, 'ID-'+str(row), None, row/4, 'skip' if row in (3, 5) else 'keep'])
        s['B9'] = 'Last hidden ID'
        s['B4'] = 'ID\t4'
        s['B4'].comment = Comment('Manual row', 'Synthetic')
        s['B4'].font = Font(bold=True)
        for col in 'BCJ':
            s.column_dimensions[col].hidden = True
        for row in (4, 7, 9, 14):
            s.row_dimensions[row].hidden = True
        if foreign:
            s.auto_filter.ref = 'A1:E8'
            s.auto_filter.add_filter_column(4, ['keep'])
            s.sheet_properties.filterMode = True
            s.row_dimensions[3].hidden = s.row_dimensions[5].hidden = True
        b.save(self.directory/'seed.xlsx')
        source = list(s.values)
        saved = self.flow(mode)['Study']
        # An external filter cannot distinguish hidden row 4 from rows 3 and 5.
        order = [1, 2, 6, 8] if foreign else [1, 2, 4, 6, 7, 8]
        if mode in ('copyAll','copyColumns'):
            order.append(9)
        expected = [(row, 1, values) for row, values in enumerate(source, 1)]
        expected.extend((row, 7, source[original-1]) for row, original in enumerate(order, 11))
        values = {(r, c+i):value for r, c, record in expected for i, value in enumerate(record) if value is not None}
        self.assertEqual({(c.row, c.column):c.value for row in saved for c in row if c.value is not None}, values)
        self.assertEqual([i for i in range(1, 18) if saved.row_dimensions[i].hidden], [3,4,5,7,9,14])
        self.assertEqual([c for c in 'ABCDEFGHIJK' if saved.column_dimensions[c].hidden], list('BCJ'))
        self.assertEqual(saved.auto_filter.ref, 'A1:E8')
        self.assertEqual(saved.auto_filter.filterColumn[0].colId, 4)
        self.assertEqual([c.coordinate for row in saved for c in row if c.comment],
                         ['B4'] if foreign else ['B4','H13'])
        self.assertEqual(saved['H13'].font.bold, not foreign)
        if foreign:
            self.assertEqual(saved.auto_filter.filterColumn[0].filters.filter, ['keep'])
        else:
            self.assertEqual(saved.auto_filter.filterColumn[0].customFilters.customFilter[0].val, 'keep')
            self.assertEqual(saved['H13'].comment.text, 'Manual row')

    def test_clipboard_whole_columns(self):
        self.check_clipboard_rows('copyColumns')

    def test_clipboard_whole_rows(self):
        self.check_clipboard_rows('copyRows')

    def test_clipboard_select_all(self):
        self.check_clipboard_rows('copyAll')

    def test_clipboard_explicit_rectangle(self):
        self.check_clipboard_rows('copyMixed')

    def test_clipboard_foreign_filter(self):
        self.check_clipboard_rows('copyForeign')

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
