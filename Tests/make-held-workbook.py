"""Writes Tests/Fixtures/Excel/held-array.xlsx: pairs in columns B and C, and in A5 an array formula of three rows whose saved results
fill A5:A7 alone, while E2 makes it three columns wide. StatsDirect's own results therefore differ from the saved ones and are on
hold until the user takes them; three more pairs then stand in B5:C7 (Tests/learning-workspace-driver.swift).

    python3 Tests/make-held-workbook.py [path]
"""
import sys, zipfile
from pathlib import Path
out = Path(sys.argv[1] if len(sys.argv) > 1 else Path(__file__).resolve().parent / 'Fixtures/Excel/held-array.xlsx')
HEAD = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\n'
MAIN = 'http://schemas.openxmlformats.org/spreadsheetml/2006/main'
OFFICE = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
PACKAGE = 'http://schemas.openxmlformats.org/package/2006/'
TYPE = 'application/vnd.openxmlformats-officedocument.spreadsheetml.'
ARRAY = '<f t="array" ref="A5:A7">_xlfn.SEQUENCE(3,E2)</f><v>1</v>'
rows = [{'A': 'Visit', 'B': 'Before', 'C': 'After', 'E': 'Width'}, {'B': 20, 'C': 10, 'E': 3}, {'B': 40, 'C': 15}, {'B': 60, 'C': 30}, {'A': None}, {'A': 2}, {'A': 3}]

def cell(ref, value):
    if value is None: return '<c r="%s" cm="1">%s</c>' % (ref, ARRAY)
    if isinstance(value, str): return '<c r="%s" t="inlineStr"><is><t>%s</t></is></c>' % (ref, value)
    return '<c r="%s"><v>%d</v></c>' % (ref, value)

def part(name, kind): return '<Override PartName="/xl/%s.xml" ContentType="%s%s+xml"/>' % (name, TYPE, kind)

def relation(number, kind, target): return '<Relationship Id="rId%d" Type="%s/%s" Target="%s"/>' % (number, OFFICE, kind, target)

parts = {
    '[Content_Types].xml': '<Types xmlns="%scontent-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
        '<Default Extension="xml" ContentType="application/xml"/>%s</Types>' % (PACKAGE, part('workbook', 'sheet.main') + part('worksheets/sheet1', 'worksheet') + part('metadata', 'sheetMetadata')),
    '_rels/.rels': '<Relationships xmlns="%srelationships">%s</Relationships>' % (PACKAGE, relation(1, 'officeDocument', 'xl/workbook.xml')),
    'xl/workbook.xml': '<workbook xmlns="%s" xmlns:r="%s"><sheets><sheet name="Pairs" sheetId="1" r:id="rId1"/></sheets><calcPr calcId="191029"/></workbook>' % (MAIN, OFFICE),
    'xl/_rels/workbook.xml.rels': '<Relationships xmlns="%srelationships">%s</Relationships>' % (PACKAGE, relation(1, 'worksheet', 'worksheets/sheet1.xml') + relation(2, 'sheetMetadata', 'metadata.xml')),
    'xl/metadata.xml': '<metadata xmlns="%s" xmlns:xda="http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray"><metadataTypes count="1"><metadataType name="XLDAPR" minSupportedVersion="120000" '
        'copy="1" pasteAll="1" pasteValues="1" merge="1" splitFirst="1" rowColShift="1" clearFormats="1" clearComments="1" assign="1" coerce="1" cellMeta="1"/></metadataTypes>'
        '<futureMetadata name="XLDAPR" count="1"><bk><extLst><ext uri="{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}"><xda:dynamicArrayProperties fDynamic="1" fCollapsed="0"/></ext></extLst></bk></futureMetadata>'
        '<cellMetadata count="1"><bk><rc t="1" v="0"/></bk></cellMetadata></metadata>' % MAIN,
    'xl/worksheets/sheet1.xml': '<worksheet xmlns="%s"><sheetData>%s</sheetData></worksheet>' % (MAIN, ''.join(
        '<row r="%d">%s</row>' % (n, ''.join(cell(column + str(n), value) for column, value in row.items())) for n, row in enumerate(rows, 1))),
}
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as file:
    for name, text in parts.items():
        info = zipfile.ZipInfo(name, date_time=(2026, 12, 30, 0, 0, 0)); info.compress_type = zipfile.ZIP_DEFLATED
        file.writestr(info, HEAD + text)
print('wrote', out, out.stat().st_size, 'bytes')
