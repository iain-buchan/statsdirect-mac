"""Native workbook-driver regressions. Use only disposable synthetic XLSX.

python3 -B mac/Tests/test_spill_authoring.py ./workbook-driver ./Engine/StatsDirectEngine.dylib
"""
import unittest
from xml.etree import ElementTree as ET
from zipfile import ZipFile

from openpyxl import Workbook
from openpyxl.worksheet.formula import ArrayFormula
from openpyxl.worksheet.table import Table

import test_formula_authoring as io
from test_formula_authoring import NS, entry, snapshot, patch_xml
from test_array_metadata import array_metadata

SHEET = "xl/worksheets/sheet1.xml"
RELS = "xl/_rels/workbook.xml.rels"
CONTENT = "[Content_Types].xml"
META = "xl/metadata.xml"
METANS = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/sheetMetadata"
CONTENTTYPE = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheetMetadata+xml"


def spill(col, body='SEQUENCE(2,3)', row=0):
    return entry(col, row, '=~D~' + body)


def clear(col, number=None, row=0):
    return entry(col, row, '=~C~', 'blank' if number is None else 'number', '' if number is None else str(number))


def cells(path, sheet=SHEET):
    with ZipFile(path) as source:
        return {cell.get('r'):cell for cell in ET.fromstring(source.read(sheet)).iter(NS+'c')}


def links(parts, path=META):
    rels = ET.fromstring(parts[RELS])
    ET.SubElement(rels,rels[0].tag,Id='rIdOtherMetadata',Type=METANS,Target=path[3:])
    parts[RELS] = ET.tostring(rels)
    types = ET.fromstring(parts[CONTENT])
    ET.SubElement(types,types.find('{*}Override').tag, PartName='/'+path, ContentType=CONTENTTYPE)
    parts[CONTENT] = ET.tostring(types)


class SpillWorkbook(unittest.TestCase):
    # Same native JSON and snapshot routes as test_formula_authoring.py.
    setUpClass = classmethod(io.WorkbookFormulaTest.setUpClass.__func__)
    tearDownClass = classmethod(io.WorkbookFormulaTest.tearDownClass.__func__)
    setUp = io.WorkbookFormulaTest.setUp
    request = io.WorkbookFormulaTest.request
    read = io.WorkbookFormulaTest.read
    save = io.WorkbookFormulaTest.save
    rejected = io.WorkbookFormulaTest.rejected

    def fixture(self, *, flagged=False, broken=None):
        book = Workbook()
        s = book.active
        s.title = 'Study'
        s['A1'] = 3
        s['B1'] = ArrayFormula('B1:B3' if not flagged else 'B1', '=_xlfn.SEQUENCE(A1)')
        s['B2'], s['B3'] = 907, 'old child'
        s['B3'].number_format = '0.00'
        s['B4'] = 'keep'
        s['C1'] = ArrayFormula('C1:C2', '=A1:A2')
        s['C2'] = 909
        s['D1'] = '=A1+1'
        s['E1'] = ArrayFormula('E1:E2', '=_xlfn.SEQUENCE(A1)')
        s['E2'] = 910
        s['F1'] = ArrayFormula('F1:F2', '=_xlfn.SEQUENCE(A1)')
        s['F2'] = 911
        s['G1'] = '=TRANSPOSE(B1:B3)'
        s['H1'] = '=1+2'
        s['I1'] = ArrayFormula('I1:I3','=1+2')
        s['J1'] = ArrayFormula('J1','=WEBSERVICE("denied")')
        s.merge_cells('C5:D6')
        s['E9'],s['E10'] = 'Site', 'Private'
        s.add_table(Table(displayName='Sites',ref='E9:E10'))
        book.create_sheet('More')['A1'] = '=Study!B1'
        book.save(self.inputs)
        def patch(parts):
            links(parts, 'xl/unusual.xml')
            doc=ET.fromstring(parts[SHEET])
            by={c.get('r'):c for c in doc.iter(NS+'c')}
            for name, index in [('B1',2),('E1',3),('F1',1),('H1',2),('I1',2),('J1',2)]:
                by[name].set('cm',str(index))
            by['I1'].find(NS+'f').set('ref','I2:I3')  # misaligned
            by['B1'].find(NS+'f').attrib.update(aca='1',ca='1')
            meta=ET.fromstring(array_metadata())
            if flagged:
                by['B1'].attrib.update(t='e',vm='1')
                by['B1'].find(NS+'v').text='#VALUE!'
                t=meta.find(NS+'metadataTypes')
                t.set('count','3')
                ET.SubElement(t,NS+'metadataType',name='XLRICHVALUE')
                f=ET.Element(NS+'futureMetadata',name='XLRICHVALUE',count='1')
                ext=ET.SubElement(ET.SubElement(ET.SubElement(f,NS+'bk'),NS+'extLst'),NS+'ext',
                                  uri='{3e2802c4-a4d2-4d8b-9148-e3be6c30e623}')
                ET.SubElement(ext,'{http://schemas.microsoft.com/office/spreadsheetml/2017/richdata}rvb',i='0')
                meta.insert(2,f)
                bk=ET.SubElement(ET.SubElement(meta,NS+'valueMetadata',count='1'),NS+'bk')
                ET.SubElement(bk,NS+'rc',t='3',v='0')
            else:
                by['B1'].find(NS+'v').text='906'
            by['D1'].find(NS+'v').text='908'
            if broken: broken(by,meta,parts)
            parts[SHEET]=ET.tostring(doc)
            parts['xl/unusual.xml']=ET.tostring(meta)
        patch_xml(self.inputs,patch)
        return self.read(self.inputs)['id']

    def test_array_error_is_not_approval_on_resave(self):
        source=self.fixture(flagged=True)
        for _ in range(2):
            self.save(id=source,cells=[entry(0,0,'','number','1')])
            reopened=self.read(self.saved)
            self.assertEqual(reopened['sheets'][0]['priorArrayErrors'],[[1,0]])
            self.assertIsNone(cells(self.saved)['B1'].find(NS+'v'))
            source=reopened['id']
        # A spreadsheet writer may replace the invalidated formula cache.
        # The local calculation still has to verify any such new value.
        def fresh(parts):
            target=parts[SHEET]
            self.assertEqual(target.count(b'<!--StatsDirect:recheck-array-v1-->'),1)
            doc=ET.fromstring(target,parser=ET.XMLParser(target=ET.TreeBuilder(insert_comments=True)))
            anchor=next(c for c in doc.iter(NS+'c') if c.get('r')=='B1')
            ET.SubElement(anchor,NS+'v').text='1'
            parts[SHEET]=ET.tostring(doc)
        patch_xml(self.saved,fresh)
        self.assertNotIn('priorArrayErrors',self.read(self.saved)['sheets'][0])

    def test_with_the_holds_of_the_page_an_array_is_marked_where_the_page_says_so(self):
        def errors(by,meta,parts):
            by['B2'].set('t','e')
            by['B2'].find(NS+'v').text='#DIV/0!'
        source=self.fixture(broken=errors)
        # The engine agrees with the error in B2: nothing is left to settle.
        self.save([entry(0,0,'','number','2')],id=source,holds=[dict(name='Study',errors=[],results=[])])
        sheet=self.read(self.saved)['sheets'][0]
        self.assertNotIn('priorArrayErrors',sheet)
        self.assertNotIn('priorDifferences',sheet)
        # The array has given up B3, which takes a number, so its formula is written again (Grid/workbook.mjs, exportCells).
        source=self.read(self.inputs)['id']
        self.save([entry(0,0,'','number','2'),spill(1,'SEQUENCE(A1)'),entry(1,2,'','number','53')],id=source,
                  holds=[dict(name='Study',errors=[],results=[[1,0]])])
        self.assertEqual(self.read(self.saved)['sheets'][0]['priorDifferences'],[[1,0]])

    def test_child_and_scalar_errors_follow_only_the_original_owners(self):
        def errors(by,meta,parts):
            # B1 has a numeric cache, but its child B2 is erroneous. C1:C2
            # is fixed CSE, D1 scalar, and G1 a separate healthy spill.
            for key in ('B2','C1','C2','D1'):
                by[key].set('t','e')
                by[key].find(NS+'v').text='#DIV/0!'
            by['G1'].set('cm','2')
            by['G1'].find(NS+'f').attrib.update(t='array',ref='G1')
            by['G1'].find(NS+'f').text='_xlfn.SEQUENCE(A1,2)'
            by['G1'].find(NS+'v').text='1'
        source=self.fixture(broken=errors)
        self.save([entry(0,0,'','number','2')],id=source)
        reopened=self.read(self.saved)
        self.assertEqual(reopened['sheets'][0]['priorArrayErrors'],[[1,0]])
        self.assertEqual(reopened['sheets'][0]['priorFormulaErrors'],[[3,0]])
        self.assertIsNone(cells(self.saved)['B2'].find(NS+'v'))
        # A replacement never inherits the old formula's error.
        for replacement in (clear(1),spill(1,'SEQUENCE(2)')):
            self.save([replacement,entry(3,0,'=1+2')],id=reopened['id'])
            changed=self.read(self.saved)['sheets'][0]
            self.assertNotIn('priorArrayErrors',changed)
            self.assertNotIn('priorFormulaErrors',changed)
        self.save([entry(0,0,'','number','4')],id=reopened['id'])
        def new_child(parts):
            # Existing B1/D1 markers survive alongside a newly failed child
            # in the same row as its owner. No cache remains for B2.
            doc=ET.fromstring(parts[SHEET],parser=ET.XMLParser(target=ET.TreeBuilder(insert_comments=True)))
            by={c.get('r'):c for c in doc.iter(NS+'c')}
            by['G1'].find(NS+'f').set('ref','G1:H1')
            ET.SubElement(by['G1'],NS+'v').text='1'
            by['H1'].clear()
            by['H1'].attrib.update(r='H1',t='e')
            ET.SubElement(by['H1'],NS+'v').text='#N/A'
            parts[SHEET]=ET.tostring(doc)
        patch_xml(self.saved,new_child)
        source=self.read(self.saved)['id']
        for value in ('5','6'):
            self.save([entry(0,0,'','number',value)],id=source)
            current=self.read(self.saved)
            self.assertEqual(current['sheets'][0]['priorArrayErrors'],[[1,0],[6,0]])
            self.assertEqual(current['sheets'][0]['priorFormulaErrors'],[[3,0]])
            with ZipFile(self.saved) as z:
                self.assertEqual(z.read(SHEET).count(b'<!--StatsDirect:recheck-array-v1-->'),3)
            source=current['id']
        def fresh(parts):
            doc=ET.fromstring(parts[SHEET],parser=ET.XMLParser(target=ET.TreeBuilder(insert_comments=True)))
            scalar=next(c for c in doc.iter(NS+'c') if c.get('r')=='D1')
            ET.SubElement(scalar,NS+'v').text='7'
            parts[SHEET]=ET.tostring(doc)
        patch_xml(self.saved,fresh)
        current=self.read(self.saved)
        self.assertNotIn('priorFormulaErrors',current['sheets'][0])
        self.save([entry(0,0,'','number','8')],id=current['id'])
        self.assertNotIn('priorFormulaErrors',self.read(self.saved)['sheets'][0])

    def test_new_multi_sheet_and_reopen(self):
        self.save(sheets=[
            dict(name='Study',cells=[spill(0),spill(4,'SORT(UNIQUE(A1#))'),entry(7,0,'=TRANSPOSE(A1:A3)')]),
            dict(name="Other Name",cells=[spill(0,"FILTER(Study!A1#,Study!A1#>1)"),spill(4,'MINVERSE(A1:B2)')])])
        first=self.read(self.saved)
        self.assertEqual(first['formulaCount'],5)
        for i,sheet in enumerate(first['sheets']):
            self.assertEqual(sheet['protectedFormulaCells'],[])
            self.assertEqual([r['arrayKind'] for r in sheet['formulaRegions']],['dynamic']*2)
            xml=cells(self.saved,'xl/worksheets/sheet%d.xml'%(i+1))
            for ref in ['A1','E1']:
                self.assertEqual(xml[ref].get('cm'),'1')
                self.assertEqual(xml[ref].find(NS+'f').attrib,{'t':'array','ref':ref})
                self.assertIsNone(xml[ref].find(NS+'v'))
        self.assertEqual(cells(self.saved)['E1'].find(NS+'f').text,'_xlfn._xlws.SORT(_xlfn.UNIQUE(_xlfn.ANCHORARRAY(A1)))')
        self.assertEqual(cells(self.saved,'xl/worksheets/sheet2.xml')['A1'].find(NS+'f').text,
                         '_xlfn._xlws.FILTER(_xlfn.ANCHORARRAY(Study!A1),_xlfn.ANCHORARRAY(Study!A1)>1)')
        self.assertEqual(cells(self.saved)['H1'].find(NS+'f').attrib,{})
        with ZipFile(self.saved) as z:
            self.assertEqual(z.namelist().count(META),1)
            self.assertEqual(z.read(RELS).decode().count(METANS),1)
            self.assertIn(CONTENTTYPE,z.read(CONTENT).decode())
        self.save(id=first['id'],sheets=[dict(name='Study',cells=[clear(4)]),
                                        dict(name="Other Name",cells=[spill(0,"Study!A1#*2")])])
        self.assertEqual(self.read(self.saved)['formulaCount'],4)

    def test_snapshot_and_reusable_metadata(self):
        source=self.fixture()
        self.save(id=source, **snapshot(self.raw,[(0,'=~D~MUNIT(3)')],rows=[5]))
        self.assertEqual(cells(self.saved)['A6'].get('cm'),'2')
        with ZipFile(self.inputs) as before, ZipFile(self.saved) as after:
            self.assertEqual(before.read('xl/unusual.xml'),after.read('xl/unusual.xml'))
            self.assertNotIn(META,after.namelist())
        current=self.read(self.saved)
        self.save(id=current['id'],**snapshot(self.raw,[(0,'=~C~')],rows=[5],numbers=[42.5],kinds=[1]))
        a=cells(self.saved)['A6']
        self.assertIsNone(a.find(NS+'f'))
        self.assertNotIn('cm', a.attrib)
        self.assertEqual(a.find(NS+'v').text,'42.5')

    def test_mac_recalculation_markers_in_spill_results(self):
        # Mac Excel can put a bare recalculation request on a cached child.
        # There are no additional formulas and the whole original spill is protected.
        def markers(by,meta,parts):
            for key,t,v in [('B2','n','2'),('B3','e','#N/A')]:
                cell=by[key]
                cell[:]=[]
                cell.set('t',t)
                ET.SubElement(cell,NS+'f',ca='1')
                ET.SubElement(cell,NS+'v').text=v
            by['D1'].find(NS+'f').set('ca','1')  # a real scalar
        source=self.fixture(broken=markers)
        sheet=self.read(self.inputs)['sheets'][0]
        for r in (1,2):
            self.assertNotIn([1,r],sheet['protectedFormulaCells'])
            self.rejected([entry(1,r,'','number','100')],id=source)
        self.save([],id=source)
        self.assertEqual(self.inputs.read_bytes(),self.saved.read_bytes())
        self.save([entry(0,0,'','number','1')],id=source)
        xml=cells(self.saved)
        self.assertEqual(xml['B1'].find(NS+'f').get('ref'),'B1')
        self.assertEqual(xml['D1'].find(NS+'f').text,'A1+1')
        self.assertEqual(xml['D1'].find(NS+'f').get('ca'),'1')
        self.assertEqual(xml['B3'].get('s'),cells(self.inputs)['B3'].get('s'))
        for key in ('B2','B3'):
            for el in ('f','v','is'):
                self.assertIsNone(xml[key].find(NS+el))
        self.assertEqual(self.read(self.saved)['sheets'][0]['priorArrayErrors'],[[1,0]])
        self.save([clear(1),entry(1,1,'','number','99')],id=source)
        xml=cells(self.saved)
        self.assertEqual(xml['B2'].find(NS+'v').text,'99')
        self.assertIsNone(xml['B3'].find(NS+'f'))
        self.assertNotIn('priorArrayErrors',self.read(self.saved)['sheets'][0])

    def test_ambiguous_child_formulas_are_not_recalculation_markers(self):
        for why in ('expression','metadata','duplicate','other flag','no cache','empty number','empty owner','no aca','wrong namespace','overlap'):
            with self.subTest(why=why):
                def change(by,meta,parts):
                    c=by['B2']
                    f=ET.Element(NS+'f',ca='1')
                    c.insert(0,f)
                    if why=='expression': f.text='A1*3'
                    if why=='metadata': c.set('cm','2')
                    if why=='duplicate': c.insert(1,ET.Element(NS+'f',ca='1'))
                    if why=='other flag': f.set('si','1')
                    if why=='no cache': c.remove(c.find(NS+'v'))
                    if why=='empty number': c.find(NS+'v').text=None
                    if why=='empty owner': by['B1'].find(NS+'f').text=' '
                    if why=='no aca': del by['B1'].find(NS+'f').attrib['aca']
                    if why=='wrong namespace': f.tag='{urn:other}f'
                    if why=='overlap': by['C1'].find(NS+'f').set('ref','B2:C3')
                source=self.fixture(broken=change)
                sheet=self.read(self.inputs)['sheets'][0]
                self.assertTrue(any(c.get('formula') for c in sheet['cells'] if c['col']==1 and c['row']==1))
                self.rejected([entry(0,0,'','number','2')],id=source)
                self.rejected([clear(1)],id=source)

    def test_input_change_invalidates_dynamic_cache_and_preserves_fixed_and_scalars(self):
        source=self.fixture()
        self.save([],id=source)
        self.assertEqual(self.saved.read_bytes(), self.inputs.read_bytes())
        self.save([entry(0,0,'','number','1')],id=source)
        source_cells,edited=cells(self.inputs),cells(self.saved)
        self.assertEqual(edited['B1'].find(NS+'f').get('ref'),'B1')
        self.assertEqual(edited['B1'].get('cm'),'2')
        for ref in ('B1','B2','B3','D1'):
            self.assertIsNone(edited[ref].find(NS+'v'))
            self.assertIsNone(edited[ref].find(NS+'is'))
            self.assertNotIn('t',edited[ref].attrib)
        self.assertEqual(edited['B3'].get('s'),source_cells['B3'].get('s'))
        self.assertEqual(edited['B4'].find('.//'+NS+'t').text,'keep')
        for ref in ('C1','E1','F1','G1','H1','I1'):
            self.assertEqual(edited[ref].find(NS+'f').attrib,source_cells[ref].find(NS+'f').attrib)
        reopened=self.read(self.saved)['sheets'][0]
        self.assertNotIn([1,0],reopened['protectedFormulaCells'])
        for c in [2,4,5,7,8]:
            self.assertIn([c,0],reopened['protectedFormulaCells'])

    def test_owners_replaced_and_released(self):
        source=self.fixture()
        for expr in [clear(1),clear(1,41),entry(1,0,'=~C~','text','=SUM(2,3)'),entry(1,0,'=2+2'),spill(1,'MUNIT(2)')]:
            with self.subTest(expr=expr):
                self.save([expr,entry(1,1,'','number','101'),entry(1,2,'=11')],id=source)
                c=cells(self.saved)
                self.assertEqual(c['B2'].find(NS+'v').text,'101')
                self.assertEqual(c['B3'].find(NS+'f').text,'11')
                self.assertEqual(c['B1'].get('cm'), '2' if expr['formula'].startswith('=~D~') else None)
                if expr['formula']=='=~C~':
                    self.assertIsNone(c['B1'].find(NS+'f'))
                    self.assertEqual(''.join(c['B1'].itertext()), expr['text'])
        self.save([clear(0),clear(3),clear(12,3)],id=source)
        self.assertIsNone(cells(self.saved)['D1'].find(NS+'f'))
        self.assertEqual(cells(self.saved)['M1'].find(NS+'v').text,'3')

    def test_owner_kept_as_the_file_has_it_while_its_range_is_released(self):
        source=self.fixture()
        keep=lambda col,row=0,*value: entry(col,row,'=~K~',*value)
        self.save([keep(1),entry(1,2,'','number','101')],id=source)
        before,after=cells(self.inputs),cells(self.saved)
        self.assertEqual(after['B1'].find(NS+'f').text,before['B1'].find(NS+'f').text)
        self.assertEqual((after['B1'].find(NS+'f').get('ref'),after['B1'].get('cm')),('B1',before['B1'].get('cm')))
        self.assertIsNone(after['B1'].find(NS+'v'))
        self.assertIsNone(after['B2'].find(NS+'v'))
        self.assertEqual(after['B3'].find(NS+'v').text,'101')
        # Only an array of the file that spills has a range to give up, and it brings no value.
        for change in [keep(0),keep(4),keep(1,1),keep(12),keep(1,0,'number','1'),keep(1,0,'text','x')]:
            self.rejected([change,entry(1,2,'','number','101')],id=source)
        self.rejected([keep(1),keep(1)],id=source)
        self.rejected([keep(0)])

    def test_protected_children_unknown_metadata_and_unsafe(self):
        source=self.fixture()
        for col,row in [(1,1),(1,2),(2,0),(2,1),(4,0),(4,1),(5,0),(5,1),(7,0),(8,0),(8,1),(8,2),(2,4),(3,5),(4,9)]:
            with self.subTest(col=col,row=row):
                for change in [clear(col,row=row),spill(col,row=row),entry(col,row)]:
                    self.rejected([change],id=source)
        for expression in ('=~D~WEBSERVICE("invalid")','=~D~[Other]Study!A1','=~C~BAD'):
            self.rejected([entry(0,0,expression)], id=source)
        self.rejected([entry(1,0,'','number','1')],id=source)
        self.rejected([entry(1,0,'=~D~SEQUENCE(3)','number','999')],id=source)
        self.rejected([entry(1,0,'=~C~','number','NaN')],id=source)
        self.rejected([clear(1),clear(1)],id=source)

    def test_spill_size_and_shape_boundaries(self):
        # Check each independently. The native writer receives only anchors,
        # not the 250,000 projected values or an authoritative recalculation.
        for body in ('SEQUENCE(4097)', 'SEQUENCE(5000)', 'SEQUENCE(50000,2)',
                     'SEQUENCE(250000)', 'SEQUENCE(1,16384)', 'SEQUENCE(500,500)',
                     'SUM(SEQUENCE(125000),SEQUENCE(125000))',
                     'A1:A500+B1:SG1', 'TRANSPOSE(A1:A16384)',
                     'MOD(INDEX(A1#,0,1),A2)', 'ROWS(INDEX(A1#,0,1))',
                     'INDEX(A1:B50000,0,2)', 'INDEX(A1:B50000,1,0)', 'INDEX(A1:B50000,0,0)',
                     'LINEST(A1:A125000,B1:B125000)', 'LOGEST(A1:A80000,B1:C80000)',
                     'GROWTH(A1:A50000,B1:B50000,C1:C50000)', 'TREND(A1:A50000,B1:B50000,C1:C50000)',
                     'MUNIT(64)', 'MINVERSE(A1:BL64)', 'MMULT(A1:BL64,A1:BL64)'):
            with self.subTest(body=body):
                result=self.save([spill(0,body)])
                self.assertFalse(result['recalculated'])
                self.assertEqual(result['uncachedFormulas'],1)
                xml=cells(self.saved)
                self.assertEqual(list(xml),['A1'])
                self.assertEqual(xml['A1'].find(NS+'f').get('ref'),'A1')
                self.assertIsNone(xml['A1'].find(NS+'v'))
                first=self.read(self.saved)
                self.assertEqual(first['sheets'][0]['formulaRegions'][0]['arrayKind'],'dynamic')
                # Re-entry exercises the parser on Excel's saved spelling.
                self.save([spill(0,'SEQUENCE(4097)')],id=first['id'])
                self.assertEqual(cells(self.saved)['A1'].find(NS+'f').text,'_xlfn.SEQUENCE(4097)')

    def test_very_large_spills_are_saved_as_formulas(self):
        # How far a result may reach is the engine's to say when it works the formula out. The file takes the formula alone.
        for body in ('SEQUENCE(250001)', 'SEQUENCE(1,16385)', 'A:A*2', 'TRANSPOSE(A1:A16385)', 'INDEX(A1#,0,-1)', 'MMULT(A1:A65,B1:C2)'):
            with self.subTest(body=body):
                self.assertEqual(self.save([spill(1,body)])['uncachedFormulas'],1)
                self.assertEqual(list(cells(self.saved)),['B1'])

    def test_large_spill_chain_saves_formulas_without_materialising_results(self):
        source=[dict(name='Series',cells=[
            entry(0,0,'','number','50000'),entry(0,1,'','number','5'),
            spill(3,'SEQUENCE(A1,2,1,1)',row=2),
            spill(7,'FILTER(D3#,MOD(INDEX(D3#,0,1),A2)=1,"empty")',row=2)]),
            dict(name='Summary',cells=[spill(0,'SORT(Series!H3#,1,-1)',row=2)])]
        self.save(sheets=source)
        first=self.read(self.saved)
        self.assertEqual(first['formulaCount'],3)
        firstxml=cells(self.saved)
        self.assertEqual(set(firstxml),{'A1','A2','D3','H3'})
        self.assertEqual(firstxml['H3'].find(NS+'f').text,
            '_xlfn._xlws.FILTER(_xlfn.ANCHORARRAY(D3),MOD(INDEX(_xlfn.ANCHORARRAY(D3),0,1),A2)=1,"empty")')
        self.assertEqual(cells(self.saved,'xl/worksheets/sheet2.xml')['A3'].find(NS+'f').text,
            '_xlfn._xlws.SORT(_xlfn.ANCHORARRAY(Series!H3),1,-1)')
        source[0]['cells'][0]['text']='1'
        self.save(sheets=source,id=first['id'])
        self.assertEqual(self.read(self.saved)['formulaCount'],3)
        self.assertEqual(cells(self.saved)['A1'].find(NS+'v').text,'1')

    def test_large_saved_footprint_is_protected_and_retired_on_edit(self):
        # Build a long sparse area with a cached child on either side of the
        # old 4,096 limit, an uncached interior and a distant final child.
        for height in (4097,50000,250000,250001):
            with self.subTest(height=height):
                self.save([entry(0,0,'','number',str(height)),spill(1,'SEQUENCE(A1)'),
                           entry(3,0,'=IFERROR(B4097,88)')])
                self.inputs.write_bytes(self.saved.read_bytes())
                def patch(parts):
                    root=ET.fromstring(parts[SHEET])
                    rows=root.find(NS+'sheetData')
                    for c in rows.iter(NS+'c'):
                        if c.get('r')=='B1':
                            c.find(NS+'f').set('ref',f'B1:B{height}')
                        if c.get('r') in ('B1','D1'):
                            ET.SubElement(c,NS+'v').text='-917'
                    for n in sorted({4096,4097,height}):
                        row=ET.SubElement(rows,NS+'row',r=str(n))
                        ET.SubElement(ET.SubElement(row,NS+'c',r=f'B{n}'),NS+'v').text='-918'
                    parts[SHEET]=ET.tostring(root)
                patch_xml(self.inputs,patch)
                first=self.read(self.inputs)
                region=first['sheets'][0]['formulaRegions'][0]
                self.assertEqual(region['lastRow'],height-1)
                self.assertEqual(region['arrayKind'],'dynamic')
                self.save([],id=first['id'])
                self.assertEqual(self.saved.read_bytes(),self.inputs.read_bytes())
                for row in (2200,height-1):
                    self.rejected([entry(1,row,'','number','9')],id=first['id'])
                for edit in (entry(0,0,'','number','2'),entry(2,0,'','number','7')):
                    self.save([edit],id=first['id'])
                    xml=cells(self.saved)
                    self.assertEqual(xml['B1'].find(NS+'f').get('ref'),'B1')
                    self.assertEqual(xml['B1'].find(NS+'f').text,'_xlfn.SEQUENCE(A1)')
                    for address,cell in xml.items():
                        if address[0] in ('B','D'):
                            self.assertIsNone(cell.find(NS+'v'),address)
                    self.assertEqual(self.read(self.saved)['sheets'][0]['formulaRegions'][0]['lastRow'],0)

    def test_spill_error_rich_metadata_cache(self):
        source=self.fixture(flagged=True)
        for edit in (entry(0,0,'','number','1'),spill(1),clear(1)):
            self.save([edit],id=source)
            c=cells(self.saved)
            self.assertNotIn('vm',c['B1'].attrib)
            self.assertEqual(c['B2'].find(NS+'v').text,'907') # real blocker
            self.assertIsNone(c['B1'].find(NS+'v'))
        source=self.fixture(flagged=True,broken=lambda by,meta,p: by['B1'].set('vm','2'))
        self.rejected([clear(1)],id=source)

    def test_first_spill_with_existing_metadata_and_calc_chain(self):
        book=Workbook()
        book.active.title='Study'
        book.active['C1']='=2+2'
        book.save(self.inputs)
        def patch(parts):
            links(parts)
            parts[META]=(f'<metadata xmlns="{NS[1:-1]}"><metadataTypes count="1"><metadataType name="OTHER" cellMeta="1"/>'
                    '</metadataTypes><cellMetadata count="1"><bk><rc t="1" v="0"/></bk></cellMetadata>'
                    '<valueMetadata count="0"/></metadata>').encode()
            rels=ET.fromstring(parts[RELS])
            ET.SubElement(rels,rels[0].tag,Id='old',Type=METANS.replace('sheetMetadata','calcChain'),Target='calcChain.xml')
            parts[RELS]=ET.tostring(rels)
            parts['xl/calcChain.xml']=f'<calcChain xmlns="{NS[1:-1]}"/>'.encode()
        patch_xml(self.inputs,patch)
        self.save([spill(3)],id=self.read(self.inputs)['id'])
        self.assertEqual(cells(self.saved)['D1'].get('cm'),'2')
        self.assertEqual(self.read(self.saved)['sheets'][0]['formulaRegions'][0]['arrayKind'],'dynamic')
        with ZipFile(self.saved) as z:
            self.assertNotIn('xl/calcChain.xml',z.namelist())
            self.assertNotIn(b'calcChain',z.read(RELS))
            meta=ET.fromstring(z.read(META))
            self.assertEqual(meta.find(NS+'metadataTypes')[0].get('name'),'OTHER')
            self.assertEqual(meta.find(NS+'cellMetadata')[0][0].get('t'),'1')
            self.assertEqual(meta[-1].tag,NS+'valueMetadata')

    def test_first_spill_in_plain_book_and_dangling_cm(self):
        book=Workbook()
        book.active.title='Study'
        book.active['C1']=ArrayFormula('C1:C2','=A1:A2')
        book.save(self.inputs)
        self.save([spill(0)],id=self.read(self.inputs)['id'])
        self.assertEqual([r['arrayKind'] for r in self.read(self.saved)['sheets'][0]['formulaRegions']],['dynamic','fixed'])
        def patch(parts):
            tree=ET.fromstring(parts[SHEET])
            tree.find('.//'+NS+'c').set('cm','1')
            parts[SHEET]=ET.tostring(tree)
        patch_xml(self.inputs,patch)
        self.rejected([spill(0)],id=self.read(self.inputs)['id'])

    def test_overlapping_ownership_and_ambiguous_edits_are_atomic(self):
        def second_formula(by,meta,parts):
            ET.SubElement(by['B2'],NS+'f').text='1+1'
        for mutate in [
            lambda by,meta,p: by['B1'].find(NS+'f').set('ref','B1:C3'),
            second_formula,
            lambda by,meta,p: by['B2'].set('cm','1'),
            lambda by,meta,p: by['B1'].find(NS+'f').set('si','3'),
            lambda by,meta,p: by['B1'].find(NS+'f').set('ref','B2:B3'),
            lambda by,meta,p: by['B1'].find(NS+'f').set('ref','missing'),
            lambda by,meta,p: by['B1'].set('cm','unknown'),
            lambda by,meta,p: meta.find(NS+'cellMetadata').set('count','6'),
        ]:
            source=self.fixture(broken=mutate)
            self.rejected([clear(1),entry(1,1)],id=source)
            self.rejected([spill(1)],id=source)

    def test_clear_before_first_save_accepts_literals_and_blank(self):
        result=self.save([clear(1),clear(2,41),entry(3,0,'=~C~','text','=A1')])
        self.assertEqual(result['uncachedFormulas'],0)
        plain=cells(self.saved)
        self.assertNotIn('B1',plain)
        self.assertEqual(plain['C1'].find(NS+'v').text,'41')
        self.assertEqual(plain['D1'].find('.//'+NS+'t').text,'=A1')
        self.assertEqual(self.read(self.saved)['formulaCount'],0)


if __name__=='__main__':
    unittest.main(verbosity=2)
