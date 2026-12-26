"""Synthetic copies of cells as Excel for Mac puts them on the clipboard (com.microsoft.Embed-Source): an OLE compound file whose stream
Package is a workbook that names the copied range in oleSize. A workbook of an older kind stays of that kind (`old_copy`)."""
import io, struct, sys, zipfile
from xml.sax.saxutils import escape
from excel_writers import _biff8, _brt, _record, write_xlsb, write_xlsx

FREE, END, FAT, DIFAT = 0xFFFFFFFF, 0xFFFFFFFE, 0xFFFFFFFD, 0xFFFFFFFC

def compound(streams):
    """An OLE compound file (version 3, sectors of 512 bytes) with these streams in its root. Short ones go to the mini stream."""
    sectors, table = [], []
    def add(data):
        if not data: return END
        first, count = len(sectors), (len(data) + 511) // 512
        sectors.extend(data[i * 512:(i + 1) * 512].ljust(512, b'\0') for i in range(count))
        table.extend([*range(first + 1, first + count), END])
        return first
    mini, mini_table, entries = b'', [], []
    for name, data in sorted(streams.items(), key=lambda s: (len(s[0]), s[0].upper())):
        if len(data) < 4096:
            start, count = len(mini) // 64, (len(data) + 63) // 64
            mini += data.ljust(count * 64, b'\0'); mini_table += [*range(start + 1, start + count), END]
        else: start = add(data)
        entries.append((name, 2, start, len(data)))
    entries.insert(0, ('Root Entry', 5, add(mini), len(mini)))
    folder = b''
    for i, (name, kind, start, size) in enumerate(entries):
        text = name.encode('utf-16-le') + b'\0\0'
        right = i + 1 if 0 < i < len(entries) - 1 else FREE
        folder += text.ljust(64, b'\0') + struct.pack('<HBBIII', len(text), kind, 1, FREE, right, 1 if i == 0 and len(entries) > 1 else FREE) + bytes(36) + struct.pack('<IQ', start, size)
    while len(folder) % 512: folder += bytes(68) + struct.pack('<III', FREE, FREE, FREE) + bytes(48)
    first_entry = add(folder)
    first_mini = add(b''.join(struct.pack('<I', s) for s in mini_table).ljust((len(mini_table) + 127) // 128 * 512, b'\xff'))
    used, fats, difats = len(sectors), 0, 0
    while fats * 128 < used + fats + difats:
        fats += 1; difats = max(0, (fats - 109 + 126) // 127)
    places = list(range(used, used + fats)); table += [FAT] * fats + [DIFAT] * difats
    listed = b''.join(struct.pack('<I', s) for s in table).ljust(fats * 512, b'\xff')
    rest, chain = places[109:], b''
    for i in range(difats):
        part = rest[i * 127:(i + 1) * 127]
        chain += struct.pack('<127I', *part, *[FREE] * (127 - len(part))) + struct.pack('<I', used + fats + i + 1 if i + 1 < difats else END)
    head = bytes.fromhex('d0cf11e0a1b11ae1') + bytes(16) + struct.pack('<HHHHH', 0x3E, 3, 0xFFFE, 9, 6) + bytes(10) + struct.pack('<IIIIIIII', fats, first_entry, 0, 4096,
        first_mini, (len(mini_table) + 127) // 128, used + fats if difats else END, difats)
    head += struct.pack('<109I', *places[:109], *[FREE] * (109 - len(places[:109])))
    return head + b''.join(sectors) + listed + chain

MAIN, RELS = 'http://schemas.openxmlformats.org/spreadsheetml/2006/main', 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
def workbook(sheets, copied, front=0, strings=(), formats=(), date1904=False, compressed=True):
    """A workbook as Excel writes it. sheets: (name, the XML inside worksheet), or (name, None) for a chart sheet; a cell with s="n" has the
    n-th of the number formats, counted from 1. front: the sheet in front, or one for every window."""
    views = ''.join(f'<workbookView activeTab="{f}"/>' for f in (front if isinstance(front, tuple) else (front,)))
    out = io.BytesIO()
    with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED if compressed else zipfile.ZIP_STORED) as z:
        kinds = ['worksheet' if xml is not None else 'chartsheet' for _, xml in sheets]
        size = f'<oleSize ref="{copied}"/>' if copied else ''
        z.writestr('xl/workbook.xml', f'<workbook xmlns="{MAIN}" xmlns:r="{RELS}"><workbookPr{" date1904=" + chr(34) + "1" + chr(34) if date1904 else ""}/><bookViews>{views}</bookViews><sheets>'
            + ''.join(f'<sheet name="{escape(name)}" sheetId="{i + 1}" r:id="rId{i + 1}"/>' for i, (name, _) in enumerate(sheets)) + f'</sheets><calcPr calcId="191029"/>{size}</workbook>')
        extra = [('styles', 'styles.xml'), ('sharedStrings', 'sharedStrings.xml')]
        z.writestr('xl/_rels/workbook.xml.rels', '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
            + ''.join(f'<Relationship Id="rId{i + 1}" Type="{RELS}/{kind}" Target="{kind}s/sheet{i + 1}.xml"/>' for i, kind in enumerate(kinds))
            + ''.join(f'<Relationship Id="rId{len(sheets) + i + 1}" Type="{RELS}/{kind}" Target="{file}"/>' for i, (kind, file) in enumerate(extra)) + '</Relationships>')
        z.writestr('xl/styles.xml', f'<styleSheet xmlns="{MAIN}"><numFmts>' + ''.join(f'<numFmt numFmtId="{164 + i}" formatCode="{escape(f, {chr(34): "&quot;"})}"/>' for i, f in enumerate(formats))
            + '</numFmts><fonts><font><sz val="12"/><name val="Aptos Narrow"/></font></fonts><fills><fill><patternFill patternType="none"/></fill></fills><cellXfs><xf numFmtId="0" fontId="0" fillId="0"/>'
            + ''.join(f'<xf numFmtId="{164 + i}" fontId="0" fillId="0" applyNumberFormat="1"/>' for i in range(len(formats))) + '</cellXfs></styleSheet>')
        z.writestr('xl/sharedStrings.xml', f'<sst xmlns="{MAIN}">' + ''.join(f'<si><t xml:space="preserve">{escape(s)}</t></si>' for s in strings) + '</sst>')
        for i, (_, xml) in enumerate(sheets):
            z.writestr(f'xl/{kinds[i]}s/sheet{i + 1}.xml', f'<{kinds[i]} xmlns="{MAIN}" xmlns:r="{RELS}">{xml or ""}</{kinds[i]}>')
    return out.getvalue()

def copy(*args, **options):
    return compound({'Package': workbook(*args, **options), '\x01CompObj': bytes(100), '\x01Ole': bytes(20)})

def old_copy(kind, sheets, copied, fronts=(0,), hidden=()):
    """A copy from a workbook of an older kind: xls, xlsb or strict. sheets: as in excel_writers. copied: the first and the last row and the
    first and the last column, counted from 0. hidden: rows that are hidden on every sheet."""
    first_row, last_row, first_col, last_col = copied
    if kind == 'xls':
        more = b''.join(_record(0x3D, struct.pack('<9H', 0, 0, 20000, 10000, 0x38, f, 0, 1, 600)) for f in fronts) + _record(0xDE, struct.pack('<HHHBB', 0x6400, *copied))
        rows = b''.join(_record(0x0208, struct.pack('<8H', r, 0, 1, 300, 0, 0, 0x0120, 15)) for r in hidden)
        return compound({'Workbook': _biff8(sheets, False, more, rows), '\x01CompObj': bytes(100)})
    written = io.BytesIO(); (write_xlsb if kind == 'xlsb' else write_xlsx)(written, sheets, **({'kind': 'strict'} if kind == 'strict' else {}))
    changes = []
    if kind == 'xlsb':
        views = b''.join(_brt(0x9E, struct.pack('<7IB', 0, 0, 20000, 10000, 600, 0, f, 0x78)) for f in fronts)
        changes += [('xl/workbook.bin', _brt(0x8F), _brt(0x87) + views + _brt(0x88) + _brt(0x8F)), ('xl/workbook.bin', _brt(0x90), _brt(0x90) + _brt(0x225, struct.pack('<4I', *copied)))]
        changes += [('xl/worksheets/', _brt(0x00, struct.pack('<IIHHBI', r, 0, 300, 0, 0, 0)), _brt(0x00, struct.pack('<IIHHBI', r, 0, 300, 0x1000, 0, 0))) for r in hidden]
    else:
        name = lambda row, col: 'ABCDEFGHIJ'[col] + str(row + 1)
        changes += [('xl/workbook.xml', b'<sheets>', b'<bookViews>' + b''.join(b'<workbookView activeTab="%d"/>' % f for f in fronts) + b'</bookViews><sheets>'),
                    ('xl/workbook.xml', b'</sheets>', f'</sheets><oleSize ref="{name(first_row, first_col)}:{name(last_row, last_col)}"/>'.encode())]
        changes += [('xl/worksheets/', b'<row r="%d">' % (r + 1), b'<row r="%d" hidden="1">' % (r + 1)) for r in hidden]
    package, made = io.BytesIO(), set()
    with zipfile.ZipFile(written) as old, zipfile.ZipFile(package, 'w', zipfile.ZIP_DEFLATED) as new:
        for part in old.namelist():
            data = old.read(part)
            for change in changes:
                where, before, after = change
                if part.startswith(where) and before in data: assert data.count(before) == 1, change; data = data.replace(before, after); made.add(change)
            new.writestr(part, data)
    assert made == set(changes)
    return compound({'Package': package.getvalue(), '\x01CompObj': bytes(100)})

# python3 Tests/excel_copy.py <file>: the copy of B2:C3 that Tests/worksheet-commands-driver.swift pastes. Excel shows 3.14, 5-Jun, 0.333333333 and 12.3%.
if __name__ == '__main__':
    open(sys.argv[1], 'wb').write(copy([('Notes', '<sheetData/>'), ('Trial', '<sheetData><row r="1"><c r="A1"><v>99</v></c></row>'
        '<row r="2"><c r="B2" s="1"><v>3.1415899999999999</v></c><c r="C2" s="2"><v>45813</v></c></row>'
        '<row r="3"><c r="B3"><f>1/3</f><v>0.33333333333333331</v></c><c r="C3" s="3"><v>0.12345</v></c></row></sheetData>')],
        'B2:C3', front=1, formats=['0.00', 'd-mmm', '0.0%']))
