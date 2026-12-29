"""Regression checks for the isolated workbooks. No GUI, network or shared data.

python3 test_array_metadata.py ./workbook-driver ./Engine/StatsDirectEngine.dylib
"""
from pathlib import Path
import json
import subprocess
import sys
import tempfile
import unittest
from xml.etree import ElementTree as ET
from zipfile import ZipFile, ZIP_DEFLATED
import openpyxl
from openpyxl.workbook.defined_name import DefinedName
from openpyxl.worksheet.table import Table
from openpyxl.utils.datetime import CALENDAR_MAC_1904


# The second metadata type is XLDAPR. Its first future block is not dynamic.
# cm=1 selects an unrelated record, cm=2 a dynamic array and cm=3 a fixed array.
def array_metadata():
    def block(flag):
        return ('<bk><extLst><ext uri="{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}">'
                f'<xda:dynamicArrayProperties fDynamic="{flag}" fCollapsed="0"/>'
                '</ext></extLst></bk>')
    return ('<metadata xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" '
            'xmlns:xda="http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray">'
            '<metadataTypes count="2"><metadataType name="OTHER" cellMeta="1"/>'
            '<metadataType name="XLDAPR" cellMeta="1"/></metadataTypes>'
            f'<futureMetadata name="XLDAPR" count="2">{block("0")}{block("true")}</futureMetadata>'
            '<cellMetadata count="3"><bk><rc t="1" v="1"/></bk>'
            '<bk><rc t="2" v="1"/></bk><bk><rc t="2" v="0"/></bk></cellMetadata></metadata>')


class NativeCalculations(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.bridge = subprocess.Popen(sys.argv[1:3], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)

    @classmethod
    def tearDownClass(cls):
        cls.bridge.stdin.close()
        if cls.bridge.wait() != 0:
            raise RuntimeError('Native bridge failed')

    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.file = self.root/'source.xlsx'
        self.book = openpyxl.Workbook()
        self.data = self.book.active
        self.data.title = 'Data'
        self.data.append(['ID', 'Score'])
        self.data.append([1,10])
        self.data.append([2,20])
        self.data.append([3,30])

    def request(self, **kw):
        self.bridge.stdin.write(json.dumps(kw)+'\n')
        self.bridge.stdin.flush()
        reply = json.loads(self.bridge.stdout.readline())
        self.assertNotIn('error',reply)
        if kw['action']=='open':
            self.addCleanup(self.request,action='close',id=reply['id'])
        return reply

    def opened(self):
        self.book.save(self.file)
        return self.read_both(self.file)

    def read_both(self, path):
        data = self.request(action='open', path=str(path))
        snap = self.request(action='open', path=str(path), snapshot=str(self.root))
        self.assertEqual(data['calculation'],snap['calculation'])
        self.assertTrue(all(Path(tab['snapshot']).exists() and tab['cells']==[] for tab in snap['sheets']))
        self.assertEqual(len(data['sheets']),len(snap['sheets']))
        for sheet, sparse in zip(data['sheets'], snap['sheets']):
            self.assertIs(sheet.get('arrayMetadata'), True)
            self.assertIs(sparse.get('arrayMetadata'), True)
            self.assertEqual(sheet.get('formulaRegions'), sparse.get('formulaRegions'))
        return data

    def with_arrays(self, specs, metadata=None, targets=(('custom-meta.xml', 'Internal'),)):
        """Write just the formula attributes and metadata that openpyxl would discard."""
        for address in specs:
            self.data[address]='=_xlfn.SEQUENCE(A2)'
        self.book.save(self.file)
        source = self.root/'arrays.xlsx'
        with ZipFile(self.file) as original, ZipFile(source, 'w', ZIP_DEFLATED) as out:
            for name in original.namelist():
                contents=original.read(name)
                if name=='xl/worksheets/sheet1.xml':
                    root=ET.fromstring(contents)
                    for address, (cm, kind, extent) in specs.items():
                        cell=root.find(f'.//{{*}}c[@r="{address}"]')
                        if cm is not None:
                            cell.set('cm', str(cm))
                        formula=cell.find('{*}f')
                        if kind:
                            formula.set('t', kind)
                        if extent:
                            formula.set('ref', extent)
                    contents=ET.tostring(root)
                elif name=='xl/_rels/workbook.xml.rels':
                    root=ET.fromstring(contents)
                    for n,(target,mode) in enumerate(targets):
                        ET.SubElement(root, root[0].tag, Id='meta'+str(n), Target=target, TargetMode=mode,
                            Type='http://schemas.openxmlformats.org/officeDocument/2006/relationships/sheetMetadata')
                    contents=ET.tostring(root)
                elif name=='[Content_Types].xml':
                    root=ET.fromstring(contents)
                    ET.SubElement(root, root.find('{*}Override').tag, PartName='/xl/custom-meta.xml',
                        ContentType='application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml')
                    contents=ET.tostring(root)
                out.writestr(name,contents)
            if metadata is not None:
                out.writestr('xl/custom-meta.xml', metadata)
        return self.read_both(source)

    def test_plain_and_cell_metadata_alone_stay_scalar(self):
        self.data['C2']='=_xlfn.SEQUENCE(A2)'
        self.assertNotIn('formulaRegions',self.opened()['sheets'][0])
        book=self.with_arrays({'C2': (2, None, None)}, array_metadata())
        self.assertNotIn('formulaRegions',book['sheets'][0])
        self.assertEqual(1,book['formulaCount'])

    def test_only_dynamic_extents_reset_after_input_edit(self):
        self.book.create_sheet('Plain')['A1']='=1+1'
        self.data.merge_cells('B10:C10')
        book=self.with_arrays({'C2':(None,'array','C2'), 'D2':(2,'array','D2:D5'),
            'E2':(3,'array','E2:E4'), 'F2':(2,'array','F2'), 'G2':(None,'dataTable','G2:G3')},
            array_metadata())
        expected=[dict(firstColumn=c,lastColumn=c,firstRow=1,lastRow=last,arrayKind=kind)
                  for c,last,kind in [(2,1,'fixed'),(3,4,'dynamic'),(4,3,'fixed'),(5,1,'dynamic'),(6,2,'dataTable')]]
        self.assertEqual(expected,book['sheets'][0]['formulaRegions'])
        self.assertNotIn('arrayKind',book['sheets'][0]['mergedRegions'][0])
        self.assertNotIn('formulaRegions',book['sheets'][1])
        dest=self.root/'edited.xlsx'
        self.request(action='save',id=book['id'],path=str(dest),sheets=[
            {'name':'Data','cells':[dict(col=0,row=1,text='4',kind='number')]}])
        # A fresh calculation determines the spill extent. Fixed CSE and
        # data-table ranges retain their exact saved boundaries.
        expected[1]=dict(expected[1],lastRow=1)
        self.assertEqual(expected,self.read_both(dest)['sheets'][0]['formulaRegions'])

    def test_unsupported_records_are_never_promoted(self):
        specs={c+'2':(cm,'array',c+'2:'+c+'6') for c,cm in zip('CDEFGH',(0,1,4,'bad',-1,'4294967296'))}
        specs.update({'I2':(2,'array',None), 'J2':(2,'array','not-a-range'), 'K2':(4,None,None),
                      'L2':(2,'array','L3:L4'), 'M2':(2,'array','M2')})
        regions=self.with_arrays(specs, array_metadata())['sheets'][0]['formulaRegions']
        # A misaligned ref protects both the actual anchor and the stated result range.
        expected=[(c,1,5,'unknown') for c in range(2,8)]
        expected.extend((c,1,1,'unknown') for c in range(8,12))
        expected.extend([(11,2,3,'unknown'),(12,1,1,'dynamic')])
        self.assertCountEqual(expected,[(r['firstColumn'],r['firstRow'],r['lastRow'],r['arrayKind']) for r in regions])

    def test_ambiguous_or_missing_metadata_is_unknown(self):
        meta=array_metadata()
        specs={'C2':(2,'array','C2:C4')}
        for before,after in [('name="XLDAPR"','name="UNRELATED"'), ('t="2" v="1"', 't="2" v="2"'),
                             ('fDynamic="true"', ''), ('fDynamic="true"', 'fDynamic="2"'),
                             ('2017/dynamicarray','2017/other'), ('bdbb8cdc','abcd1234'),
                             ('count="3"','count="4"'), ('t="2" v="1"','t="3" v="1"'),
                             ('<rc t="2" v="1"/>','<rc t="2" v="1"/><rc t="2" v="0"/>'),
                             ('</metadata>','')]:
            with self.subTest(before=before,after=after):
                s=self.with_arrays(specs,meta.replace(before,after))['sheets'][0]
                self.assertEqual('unknown',s['formulaRegions'][0]['arrayKind'])
        for targets in [(),(('custom-meta.xml','External'),),(('custom-meta.xml','Internal'),)*2,
                        (('https://example.invalid/xl/custom-meta.xml','Internal'),)]:
            with self.subTest(targets=targets):
                s=self.with_arrays(specs,meta,targets)['sheets'][0]
                self.assertEqual('unknown',s['formulaRegions'][0]['arrayKind'])
        self.assertEqual('unknown',self.with_arrays(specs)['sheets'][0]['formulaRegions'][0]['arrayKind'])

    def test_metadata_reader_bound(self):
        specs={'C2':(2,'array','C2:C4')}
        meta=array_metadata()
        for size,kind in [(4*1024*1024,'dynamic'),(4*1024*1024+1,'unknown')]:
            with self.subTest(size=size):
                s=self.with_arrays(specs,meta.ljust(size))['sheets'][0]
                self.assertEqual(kind,s['formulaRegions'][0]['arrayKind'])

    def test_mode_and_clear(self):
        for mode in ('auto','manual','autoNoTable'):
            self.book.calculation.calcMode = mode
            for has_formula in (True, False):
                with self.subTest(mode=mode,formula=has_formula):
                    self.data['C2'] = '=B2*2' if has_formula else '0012'
                    data = self.opened()
                    self.assertEqual(mode,data['calculation']['mode'])
                    out = self.root/(mode+str(has_formula)+'.xlsx')
                    edited = self.request(action='save',id=data['id'],path=str(out),sheets=[{
                        'name':'Data','cells':[dict(col=1,row=1,text='15',kind='number')]}])
                    self.assertTrue(edited['ok'])
                    self.assertEqual(mode,self.request(action='open',path=str(out))['calculation']['mode'])
                    readback = openpyxl.load_workbook(out)
                    self.assertEqual(mode,readback.calculation.calcMode)
                    self.assertEqual(15,readback['Data']['B2'].value)
                    self.assertEqual(self.data['C2'].value,readback['Data']['C2'].value)
                    if has_formula:
                        self.assertTrue(readback.calculation.fullCalcOnLoad and readback.calculation.forceFullCalc)
                        self.assertIsNone(openpyxl.load_workbook(out,data_only=True)['Data']['C2'].value)

    def test_table_names_and_date_system(self):
        self.book.epoch = CALENDAR_MAC_1904
        self.data.add_table(Table(displayName='StudyTable',ref='A1:B4'))
        self.book.defined_names.add(DefinedName('Rate',attr_text='0.2'))
        self.data.defined_names.add(DefinedName('Rate',attr_text="'Data'!$B$2"))
        self.data['D6']='=Rate+SUM(StudyTable[Score])'
        doc=self.opened()
        self.assertTrue(doc['sheets'][0]['date1904'])
        # Dates from 1904 are not calculated here, so the page is told no names to type.
        self.assertEqual(list(doc['formulaSession']),['engine','declined'])
        self.assertEqual(doc['calculation']['tables'],[dict(name='StudyTable',sheet='Data',range='A1:B4',
            columns=[dict(name='ID'),dict(name='Score')],headerRow=True,totalsRow=False)])
        self.assertFalse(doc['calculation']['incomplete'])

    def test_unsupported_name_cannot_fall_through(self):
        # A worksheet's own name hides the workbook's, whatever it refers to: 0.5 never stands in for it.
        self.book.defined_names.add(DefinedName('Amount',attr_text='0.5'))
        self.data['C2']='=Amount'
        for name,shown in (("'Data'!$B$2",10),('Missing!$B$2',None),('Data!B2',None),("'[1]Other'!$A$1",None),('#REF!',None)):
            with self.subTest(name=name):
                self.data.defined_names.add(DefinedName('Amount',attr_text=name))
                doc=self.opened()
                self.assertFalse(doc['calculation']['incomplete'])
                self.assertEqual([(n['name'],n['sheet']) for n in doc['formulaSession']['names']],[('Amount','Data')])
                self.bridge.stdin.write('formula '+doc['id']+' {"action":"all"}\n')
                self.bridge.stdin.flush()
                cell=json.loads(self.bridge.stdout.readline())['cells'][0]
                self.assertEqual(cell.get('n'),shown,cell)
                self.assertEqual('e' in cell,shown is None,cell)

    def test_filter_versus_sort(self):
        self.data.row_dimensions[2].hidden=True
        self.data['D1']='=SUBTOTAL(9,B2:B4)'
        self.data.auto_filter.ref='A1:B4'
        self.data.auto_filter.add_sort_condition('B2:B4')
        self.assertEqual([],self.opened()['calculation']['activeFilters'])
        self.data.auto_filter.add_filter_column(1,['20','30'])
        self.assertEqual(['Data'],self.opened()['calculation']['activeFilters'])
        self.data.sheet_properties.filterMode=True
        self.assertEqual(['Data'],self.opened()['calculation']['activeFilters'])


if __name__=='__main__':
    unittest.main(argv=sys.argv[:1],verbosity=2)
