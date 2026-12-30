"""Offline XLSX authoring regressions. Run with the workbook driver and private dylib."""
from pathlib import Path
import json
import math
import struct
import subprocess
import sys
import tempfile
import unittest
from xml.etree import ElementTree as ET
from zipfile import ZipFile

from openpyxl import Workbook, load_workbook
from openpyxl.worksheet.table import Table
from openpyxl.worksheet.formula import ArrayFormula

NS = '{http://schemas.openxmlformats.org/spreadsheetml/2006/main}'
FORMULA = 'OFFSET(FILTERXML("<a><v>ok</v></a>","/a/v"),0,0)'
DRIVER, LIB = sys.argv[1:3]
del sys.argv[1:3]


def entry(col=0, row=0, formula='=2+2', kind='blank', text=''):
    return dict(col=col, row=row, text=text, kind=kind, formula=formula)


def snapshot(path, formulas, *, rows=(0,), numbers=(math.nan,), kinds=(0,), texts=()):
    """An independently encoded SCOL column with arbitrary ordinals."""
    data = bytearray()
    def uint(*n):
        data.extend(struct.pack('<' + 'I'*len(n), *n))
    def pad(n=4):
        data.extend(bytes(-len(data) % n))
    uint(0x4C4F4353, 1, 1, 0, 5)
    data.extend(b'Study')
    pad()
    uint(1, 0, len(rows), len(texts), len(formulas), *rows)
    data.extend(bytes(kinds))
    pad(8)
    data.extend(struct.pack('<' + 'd'*len(numbers), *numbers))
    for group in [texts, formulas]:
        for i, text in group:
            token = text.encode()
            uint(i, len(token))
            data.extend(token)
        pad()
    path.write_bytes(data)
    return dict(snapshot=str(path))


def patch_xml(file, editor):
    target = file.with_suffix('.temporary')
    with ZipFile(file) as z, ZipFile(target, 'w') as out:
        parts = {name: z.read(name) for name in z.namelist()}
        editor(parts)
        for name, data in parts.items():
            out.writestr(name, data)
    target.replace(file)


class WorkbookFormulaTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.driver = subprocess.Popen([DRIVER, str(Path(LIB).resolve())], stdin=subprocess.PIPE,
                                      stdout=subprocess.PIPE, text=True)

    @classmethod
    def tearDownClass(cls):
        cls.driver.stdin.close()
        cls.driver.wait(timeout=15)
        cls.driver.stdout.close()

    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.inputs = self.root/'input.xlsx'
        self.saved = self.root/'saved.xlsx'
        self.raw = self.root/'cells.sdcol'

    def request(self, action, **kw):
        self.driver.stdin.write(json.dumps(dict(action=action, **kw)) + '\n')
        self.driver.stdin.flush()
        return json.loads(self.driver.stdout.readline())

    def read(self, file, **options):
        response = self.request('open', path=str(file), **options)
        self.assertNotIn('error', response)
        self.addCleanup(self.request, 'close', id=response['id'])
        return response

    def save(self, cells=None, **kw):
        if cells is not None:
            kw['sheets'] = [dict(name='Study', cells=cells)]
        response = self.request('save', path=str(self.saved), **kw)
        self.assertTrue(response.get('ok'), response)
        return response

    def rejected(self, cells=None, **kw):
        if cells is not None:
            kw['sheets'] = [dict(name='Study', cells=cells)]
        self.saved.write_bytes(b'existing destination')
        result = self.request('save', path=str(self.saved), **kw)
        self.assertIn('error', result, (kw, result))
        self.assertEqual(self.saved.read_bytes(), b'existing destination')
        self.assertFalse(list(self.root.glob('.statsdirect-save-*')))

    def test_foreign_spelling_and_shared_sheet_references(self):
        wb = Workbook()
        s = wb.active
        s.title = 'Study'
        wb.create_sheet('Source A')['A1'] = 7
        examples = {
            'A1': ("'Source A' \n! A1 + 2", "'Source A'! A1 + 2"),
            'A2': ("SUM( $1 \n: $2, A \t: B )", "SUM( $1:$2, A:B )"),
            'A3': ('SUM( D1 : E2,\n 3 + 4 )', 'SUM( D1 : E2,\n 3 + 4 )'),
            'A4': ('SEQUENCE(4,1,31)', '_xlfn.SEQUENCE(4,1,31)'),
            'A5': ('SORT(FILTER(E1:E3,E1:E3>0))', '_xlfn._xlws.SORT(_xlfn._xlws.FILTER(E1:E3,E1:E3>0))'),
            'A6': ('"x \t!\u00a0A : B ""SORT("" " & "!"', '"x \t!\u00a0A : B ""SORT("" " & "!"'),
            'A7': ('_xlfn.STDEV.S(1,2)\u00a0+\tstdev.s(3,4)', '_xlfn.STDEV.S(1,2) + _xlfn.stdev.s(3,4)'),
            'A8': ('SUM(Trial[First \t! A : B])', 'SUM(Trial[First \t! A : B])'),
            'A10': ("SUM('Source A'!  1  :00000001)", "SUM('Source A'!  1:1)"),
            'A11': ("SUM('Source A'!$00000002 : 3)", "SUM('Source A'!$2:3)"),
            'A12': ("IFERROR(@ 'Source A' ! A1 : A3, 7)", "IFERROR(_xlfn.SINGLE('Source A'! A1 : A3), 7)"),
            'A13': ('_xlfn._xlfn.SEQUENCE(1)', '_xlfn.SEQUENCE(1)'),
            'A14': ('IFERROR(#REF!$A1:$B$2,4)', 'IFERROR(#REF!,4)'),
            'A15': ('IFERROR(#REF!B2,4)&"#REF!$B$1"', 'IFERROR(#REF!,4)&"#REF!$B$1"'),
            'A9': ('IFERROR(#REF!,4)', 'IFERROR(#REF!,4)'),
            # Excel removes a LET whose function alone has its mark. All the marks are added, or none where a name is not certain.
            'A16': ('LET(n,3,n*2)', '_xlfn.LET(_xlpm.n,3,_xlpm.n*2)'),
            'A17': ('_xlfn.LET( Both,3, both2 , both+1,IF({1,2},Both*BOTH2,"both, 1")) ', '_xlfn.LET( _xlpm.Both,3, _xlpm.both2 , _xlpm.both+1,IF({1,2},_xlpm.Both*_xlpm.BOTH2,"both, 1")) '),
            'A18': ('_xlfn.LET(_xlpm.n,3,n*2)', '_xlfn.LET(_xlpm.n,3,_xlpm.n*2)'),
            'A19': ('SUM(MAP(E1:E3,LAMBDA(x,x*2)))', 'SUM(_xlfn.MAP(E1:E3,_xlfn.LAMBDA(_xlpm.x,_xlpm.x*2)))'),
            'A20': ("LET(sum,m,add,LAMBDA(a,b,a+b),SUM(sum,add (m!A1,Sum))+LET(m,2,m))", "_xlfn.LET(_xlpm.sum,m,_xlpm.add,_xlfn.LAMBDA(_xlpm.a,_xlpm.b,_xlpm.a+_xlpm.b),SUM(_xlpm.sum,_xlpm.add (m!A1,_xlpm.Sum))+_xlfn.LET(_xlpm.m,2,_xlpm.m))"),
            'A21': ('LET(a,E1,b,E3,SUM(a:b))', 'LET(a,E1,b,E3,SUM(a:b))'),
            'A22': ('LET(x1,2,x1+SEQUENCE(1))', 'LET(x1,2,x1+_xlfn.SEQUENCE(1))'),
            'A23': ('LAMBDA(x,[y],x)(1)', 'LAMBDA(x,[y],x)(1)'),
            # A function handed over by its name has a mark of its own, and a name of the workbook has none.
            'A24': ('SUM(BYROW(A1:B2, sum ))+REDUCE(0,E1:E3,Twice)+LET(f,MAX,f(1,2))', 'SUM(_xlfn.BYROW(A1:B2, _xleta.sum ))+_xlfn.REDUCE(0,E1:E3,Twice)+_xlfn.LET(_xlpm.f,_xleta.MAX,_xlpm.f(1,2))'),
            'A25': ('SUM(MAP(E1:E3,Median))+Median+SUM(MAP(E1:E3,ABS))', 'SUM(_xlfn.MAP(E1:E3,Median))+Median+SUM(_xlfn.MAP(E1:E3,_xleta.ABS))'),
            # TRUE and FALSE are values there, and what stands first in BYROW is no function.
            'A27': ('_xlfn.LET(_xlpm.flag,TRUE,IF(_xlpm.flag,1,2))', '_xlfn.LET(_xlpm.flag,TRUE,IF(_xlpm.flag,1,2))'),
            'A28': ('LET(yes,true,no, FALSE ,f,Max,IF(yes,f(1,2),no))', '_xlfn.LET(_xlpm.yes,true,_xlpm.no, FALSE ,_xlpm.f,_xleta.Max,IF(_xlpm.yes,_xlpm.f(1,2),_xlpm.no))'),
            'A29': ('SUM(BYROW(MODE,SUM))', 'SUM(_xlfn.BYROW(MODE,_xleta.SUM))'),
            # The one kind of worksheet's name that Excel does not read without its apostrophes.
            'A26': ("TRUE!A1+SUM(false !$A$1:B2)+Q1!A1+TRUE", "'TRUE'!A1+SUM('false'!$A$1:B2)+Q1!A1+TRUE"),
        }
        for address, (before, _) in examples.items():
            s[address] = '=' + before
        for address in ('B1','C1','B2','C2'):
            s[address] = '=1'
        wb.save(self.inputs)
        def share(parts):
            key = 'xl/worksheets/sheet1.xml'
            xml = ET.fromstring(parts[key])
            for at in ('B1','C1','B2','C2'):
                f = xml.find(f'.//{NS}c[@r="{at}"]/{NS}f')
                f.attrib.update(t='shared', si='11')
                f.text = None
                if at == 'B1':
                    f.set('ref', 'B1:C2')
                    f.text = "SUM('Source A' !A1,'Source A'!$B1,'Source A'!A$2)"
            parts[key] = ET.tostring(xml)
            b = ET.fromstring(parts['xl/workbook.xml'])
            names = b.find(NS+'definedNames')
            if names is None:
                names = ET.SubElement(b, NS+'definedNames')
            ET.SubElement(names, NS+'definedName', name='Observations').text = "SUM('Source A' \t!$A : $C)"
            ET.SubElement(names, NS+'definedName', name='Twice').text = 'LAMBDA(x,x*2)'
            ET.SubElement(names, NS+'definedName', name='MEDIAN').text = '3'
            parts['xl/workbook.xml'] = ET.tostring(b)
        patch_xml(self.inputs, share)
        source = self.read(self.inputs)
        for action in ['unchanged', 'other sheet', 'same sheet']:
            with self.subTest(action=action):
                sheets = [dict(name=name, cells=[]) for name in ['Study','Source A']]
                if action != 'unchanged':
                    sheets[int(action == 'other sheet')]['cells'].append(dict(col=6, row=7, kind='number', number=14))
                self.save(id=source['id'], sheets=sheets)
                with ZipFile(self.saved) as z:
                    part = z.read('xl/worksheets/sheet1.xml')
                    self.assertNotRegex(part, rb'<(\w+:)?f\s[^>]*xmlns')
                    sheet = ET.fromstring(part)
                    for at, (_, expected) in examples.items():
                        self.assertEqual(sheet.find(f'.//{NS}c[@r="{at}"]/{NS}f').text, expected, at)
                    for row in (1,2):
                        for col, shifted in [('B','A'), ('C','B')]:
                            f = sheet.find(f'.//{NS}c[@r="{col}{row}"]/{NS}f')
                            self.assertTrue(set(f.attrib).isdisjoint({'si','t','ref'}))
                            self.assertEqual(f.text, f"SUM('Source A'!{shifted}{row},'Source A'!$B{row},'Source A'!{shifted}$2)")
                    book = ET.fromstring(z.read('xl/workbook.xml'))
                    self.assertEqual(book.find(f'.//{NS}definedName[@name="Observations"]').text, "SUM('Source A'!$A:$C)")
                    self.assertEqual(book.find(f'.//{NS}definedName[@name="Twice"]').text, '_xlfn.LAMBDA(_xlpm.x,_xlpm.x*2)')

    def test_shared_ranges_of_worksheets_and_a_table_called_as_a_function(self):
        """Q1:Q3!A1 begins at the cell Q1, also where there is a worksheet Q1, as in Excel, and 'Q1:Q3'!A1 are three worksheets. A name of a table is no function."""
        wb = Workbook()
        s = wb.active
        s.title = 'Main'
        for k, name in enumerate(['Q1', 'Q2', 'Q3']):
            t = wb.create_sheet(name)
            t['A1'], t['A2'], t['A3'] = 'x', 10 * (k + 1), 5
        wb['Q1'].add_table(Table(displayName='MEDIAN', ref='A1:A3'))
        shared = {'D': ('SUM(Q1:Q3!A1)', 'SUM(Q1:Q3!A1)', 'SUM(Q2:Q3!A2)'), 'E': ('SUM(A1:Main!B2)', 'SUM(A1:Main!B2)', 'SUM(A2:Main!B3)'),
                  'F': ("SUM('Q1:Q3'!A1,Jan:Q3!A1,Q1)", "SUM('Q1:Q3'!A1,Jan:Q3!A1,Q1)", "SUM('Q1:Q3'!A2,Jan:Q3!A2,Q2)")}
        for col in shared:
            s[col + '1'] = s[col + '2'] = '=1'
        s['H1'], s['H2'] = '=SUM(BYROW(MEDIAN,SUM))', '=LET(all,Median,SUM(all))'
        wb.save(self.inputs)
        def share(parts):
            key = 'xl/worksheets/sheet1.xml'
            xml = ET.fromstring(parts[key])
            for i, (col, (first, _, _)) in enumerate(shared.items()):
                for row in (1, 2):
                    f = xml.find(f'.//{NS}c[@r="{col}{row}"]/{NS}f')
                    f.attrib.update(t='shared', si=str(i))
                    f.text = None
                    if row == 1:
                        f.set('ref', f'{col}1:{col}2')
                        f.text = first
            parts[key] = ET.tostring(xml)
        patch_xml(self.inputs, share)
        source = self.read(self.inputs)
        shown = {(c['row'], c['col']): c['formula'] for c in source['sheets'][0]['cells']}
        for col, texts in shared.items():
            for row, text in enumerate(texts[1:]):
                self.assertEqual(shown[row, ord(col) - 65], text)
        sheets = [dict(name=name, cells=[]) for name in ['Main', 'Q1', 'Q2', 'Q3']]
        sheets[0]['cells'].append(dict(col=6, row=7, kind='number', number=14))
        self.save(id=source['id'], sheets=sheets)
        with ZipFile(self.saved) as z:
            sheet = ET.fromstring(z.read('xl/worksheets/sheet1.xml'))
        saved = {f'{col}{row + 1}': text for col, texts in shared.items() for row, text in enumerate(texts[1:])}
        saved.update(H1='SUM(_xlfn.BYROW(MEDIAN,_xleta.SUM))', H2='_xlfn.LET(_xlpm.all,Median,SUM(_xlpm.all))')
        for at, text in saved.items():
            self.assertEqual(sheet.find(f'.//{NS}c[@r="{at}"]/{NS}f').text, text, at)

    def test_new_json(self):
        expr = ['SUM(A1:A2)', 'IFERROR(1/0,0)', 'A2&"<☃>&""test"""', "'O''Brien'!$A$1",
                'ISFORMULA(A2)', 'IF(TRUE,F.DIST.RT(1,2,3),CHISQ.DIST.RT(2,3))',
                'STDEV.S(A1:A2)', 'FILTERXML("<a><v>ok</v></a>","/a/v")', 'RATE(36,35,-250)', 'SUM($A$1:A2)+A1*2',
                'COUNTBLANK(A1:B2)', 'AREAS(B2:C3)', 'COLUMN()', 'ROW(A2)', 'ROW(A1:A2)', 'COLUMN(A1:B1)',
                'INDEX(A1:A2,MATCH(2,A1:A2,0))', '"_xlfn.ISFORMULA(A2)"']
        cells = [entry(1, i, '='+s) for i, s in enumerate(expr)]
        cells.extend([entry(0, 0, '', 'number', '1'), entry(0, 1, '', 'number', '2'),
                      entry(0, 2, '', 'text', '=SUM(1,2)')])
        result = self.save(sheets=[dict(name='Study', cells=cells), dict(name="O'Brien", cells=[])])
        self.assertEqual(result['uncachedFormulas'], len(expr))
        self.assertFalse(result['recalculated'])
        loaded = self.read(self.saved)
        self.assertEqual(loaded['formulaCount'], len(expr))
        self.assertEqual(loaded['sheets'][0]['protectedFormulaCells'], [])
        stored = load_workbook(self.saved)
        self.assertEqual(stored.active['A3'].data_type, 's')
        self.assertEqual(stored.active['A3'].value, '=SUM(1,2)')
        self.assertTrue(stored.calculation.fullCalcOnLoad)
        for index, body in enumerate(expr, 1):
            if not body.startswith('"'):
                for future in ['ISFORMULA', 'FILTERXML', 'F.DIST.RT', 'CHISQ.DIST.RT', 'STDEV.S']:
                    body = body.replace(future+'(', '_xlfn.'+future+'(')
            self.assertEqual(stored.active.cell(index, 2).value, '='+body)
        with ZipFile(self.saved) as z:
            sheet = ET.fromstring(z.read('xl/worksheets/sheet1.xml'))
            for cell in sheet.iter(NS+'c'):
                if cell.find(NS+'f') is not None:
                    self.assertIsNone(cell.find(NS+'v'))
                    self.assertNotIn('t', cell.attrib)
        for c in loaded['sheets'][0]['cells']:
            if c['formula']:
                self.assertEqual((c['kind'], c['text']), ('blank',''))

    def test_existing_scol_replaces_scalar_only(self):
        wb = Workbook()
        ws = wb.active
        ws.title = 'Study'
        ws['A1'] = '=B1+3'
        ws['A1'].number_format = '0.000'
        ws['A2'] = 'old literal'
        ws['B1'] = 1
        ws['B2'] = '=A1+2'
        wb.create_sheet('Other')['B1'] = '=Study!A1*2'
        wb.calculation.calcMode = 'manual'
        wb.save(self.inputs)
        def add_cache(parts):
            for k in ['xl/worksheets/sheet1.xml', 'xl/worksheets/sheet2.xml']:
                parts[k] = parts[k].replace(b'<v></v>', b'<v>4321</v>')
            rels = 'xl/_rels/workbook.xml.rels'
            parts[rels] = parts[rels].replace(b'</Relationships>', b'<Relationship Id="cc" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/calcChain" Target="calcChain.xml"/></Relationships>')
            parts['xl/calcChain.xml'] = b'<calcChain xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><c r="A1" i="1"/></calcChain>'
            parts['[Content_Types].xml'] = parts['[Content_Types].xml'].replace(b'</Types>', b'<Override PartName="/xl/calcChain.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.calcChain+xml"/></Types>')
        patch_xml(self.inputs, add_cache)
        before = self.inputs.read_bytes()
        data = self.read(self.inputs, snapshot=str(self.root/'opened'))
        self.assertEqual(data['sheets'][0]['protectedFormulaCells'], [])
        expressions = ['=B1*4', '=SUM(B1:B2)', '=Other!B1', '=ISFORMULA(B1)']
        saved = self.save(id=data['id'], **snapshot(self.raw, list(enumerate(expressions)),
            rows=(0, 1, 2, 100), numbers=[math.nan]*4, kinds=[0]*4))
        self.assertEqual(saved['uncachedFormulas'], 6)
        self.assertEqual(before, self.inputs.read_bytes())
        result = load_workbook(self.saved)
        self.assertEqual([result.active['A'+str(i)].value for i in [1,2,3,101]],
                         expressions[:3] + ['=_xlfn.ISFORMULA(B1)'])
        self.assertEqual(result.active['A1'].number_format, '0.000')
        self.assertEqual(result.active['B2'].value, '=A1+2')
        self.assertEqual(result['Other']['B1'].value, '=Study!A1*2')
        self.assertEqual(result.calculation.calcMode, 'manual')
        self.assertTrue(result.calculation.forceFullCalc)
        with ZipFile(self.saved) as z:
            self.assertNotIn('xl/calcChain.xml', z.namelist())
            for k in ['[Content_Types].xml','xl/_rels/workbook.xml.rels']:
                self.assertNotIn(b'calcChain', z.read(k))
            for k in ['xl/worksheets/sheet1.xml','xl/worksheets/sheet2.xml']:
                self.assertNotIn(b'4321', z.read(k))
        reopened = self.read(self.saved)
        self.assertEqual(reopened['formulaCount'], 6)
        self.save([entry(0,100,'=ROW()')], id=reopened['id'])
        self.assertEqual(load_workbook(self.saved).active['A101'].value, '=ROW()')

    def test_existing_literal_first_formula_and_scol_new(self):
        wb = Workbook()
        wb.active.title = 'Study'
        wb.active['A1'] = 7
        wb.save(self.inputs)
        loaded = self.read(self.inputs)
        result = self.save([entry()], id=loaded['id'])
        self.assertEqual(result['uncachedFormulas'], 1)
        self.assertEqual(load_workbook(self.saved).active['A1'].value, '=2+2')
        self.save(**snapshot(self.raw, [(0,'=A2+4')]))
        self.assertEqual(load_workbook(self.saved).active['A1'].value, '=A2+4')

    def test_protections(self):
        wb = Workbook()
        w = wb.active
        w.title = 'Study'
        w['A1'] = '=1+2'
        w['A2'] = '=INDIRECT(B1)'
        w['A3'] = '=1+2'
        w['A4'] = '=1+2'
        w['B1'] = ArrayFormula('B1:C3', '=A1:A3')
        w['D1'] = '=1+2'
        w['D2'] = '=1+2'
        w['D3'] = '=1+2'
        w.merge_cells('F1:G2')
        w['A10'], w['A11'] = 'Index', 12
        w.add_table(Table(displayName='MyTable', ref='A10:A11'))
        wb.save(self.inputs)
        def special(parts):
            key = 'xl/worksheets/sheet1.xml'
            xml = ET.fromstring(parts[key])
            def cell(address): return xml.find('.//'+NS+'c[@r="'+address+'"]')
            cell('A3').find(NS+'f').attrib.update(t='shared', si='0', ref='A3:A4')
            f = cell('A4').find(NS+'f')
            f.attrib.update(t='shared',si='0')
            f.text = None
            cell('D1').set('vm','1')
            cell('D2').set('cm','1')
            # The ordinary scalar ca flag is harmless. Additional array flags
            # still put the formula on the protected path.
            cell('D3').find(NS+'f').attrib.update(ca='1', aca='1')
            parts[key] = ET.tostring(xml)
        patch_xml(self.inputs, special)
        loaded = self.read(self.inputs)
        self.assertEqual(sorted(loaded['sheets'][0]['protectedFormulaCells']),
                         [[0,2],[0,3],[1,0],[3,0],[3,1],[3,2]])
        for col,row in [(0,2),(0,3),(1,0),(2,2),(3,0),(3,1),(3,2),(5,0),(6,1),(0,9),(0,10)]:
            with self.subTest(col=col,row=row):
                self.rejected([entry(col,row)],id=loaded['id'])
        for cell in [entry(0,0,'','number','0'), entry(0,0,''), entry(0,0,'','text','=A2')]:
            self.rejected([cell],id=loaded['id'])
        wb.active.protection.sheet = True
        wb.active.protection.set_password('test')
        wb.save(self.inputs)
        self.rejected([entry()],id=self.read(self.inputs)['id'])

    def test_malformed(self):
        malformed = ['AREAS(A1+1)','COLUMN(1/0)','COUNTBLANK(1/0)','ISFORMULA(1/0)','ROW(1/0)']
        for expr in malformed:
            for bad in [expr, 'IF(FALSE,'+expr+',1)', 'SUM('+expr+')','IFERROR(1+('+expr+'),0)']:
                with self.subTest(expr=bad):
                    self.rejected([entry(formula='='+bad)])
        # (All that may be typed, and what may not: FormulaEngine/Tests/entry-cases.txt and entry-refused.txt.)
        for bad in ['SUM()', 'A0', 'XFE1', 'A1048577',
                    'HYPERLINK("url")','WEBSERVICE("url")','RUN(2)','CALL(1)',
                    FORMULA, 'NoSuchSheet!A1', 'Study! A1', "'[a.xlsx]Study'!A1",
                    'TableX[A]', 'DDE(1,2,3)', 'NOW(1)', '1\t+2', 'A1\u200e', '1*', '1E999', '1E-309', '1E308', '0E309', '2.2250738585072014e-308',
                    'RATE(1,2)','1234567890123456','0.1234567890123456E+2','{- 1}',
                    'A1'+'+A1'*2100, '('*66+'1'+')'*65, '"'+'x'*256+'"', ' '*8191+'1', '_xlfn.ISFORMULA(A1)']:
            with self.subTest(expr=bad[:60]):
                self.rejected([entry(formula='='+bad)])

    def test_precision_and_incomplete_metadata(self):
        self.save([entry(formula='=0.12345678901234500E-2'),entry(0,1,'=12345678901234500000')])
        self.assertEqual(load_workbook(self.saved).active['A2'].value, '=12345678901234500000')
        wb = Workbook()
        wb.active.title = 'Study'
        wb.calculation.iterate = True
        wb.save(self.inputs)
        source = self.read(self.inputs)
        self.assertTrue(source['calculation']['incomplete'])
        self.rejected([entry()], id=source['id'])

    def test_invalid_transport(self):
        for bad in [entry(formula='ROW()'), entry(formula='='), entry(kind='number',text='1'),
                    entry(kind='text'), entry(kind='blank',text='1')]:
            self.rejected([bad])
        self.rejected([entry(), entry(formula='=3+4')])
        original = snapshot(self.raw, [(0,'=12')])
        self.raw.write_bytes(self.raw.read_bytes().replace(b'=12', b'=1\xff'))
        self.rejected(**original)
        original = snapshot(self.raw, [(0,'=1+2')])
        self.raw.write_bytes(self.raw.read_bytes()[:-2])
        self.rejected(**original)
        for tokens, options in [([(1,'=1')], {}), ([(0,'=1'),(0,'=2')], {}),
                ([(0,'=1')],dict(kinds=[1],numbers=[2.0])), ([(0,'=1')],dict(numbers=[2.0])),
                ([(0,'=1')],dict(texts=[(0,'old cache')])), ([(0,'SUM(A1)')],{})]:
            self.rejected(**snapshot(self.raw,tokens,**options))


if __name__ == '__main__':
    unittest.main(verbosity=2)
