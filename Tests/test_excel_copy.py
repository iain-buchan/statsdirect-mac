#!/usr/bin/env python3
"""Cells copied in Excel, read from the workbook on the clipboard (FullEngine/WorkbookClipboard.cs):
python3 Tests/test_excel_copy.py <workbook-driver>"""
import json, subprocess, sys, tempfile, time
from pathlib import Path
sys.dont_write_bytecode = True
from excel_copy import compound, copy, old_copy, workbook

root = Path(__file__).resolve().parent.parent
process = subprocess.Popen([sys.argv[1], str(root / 'FullEngine/publish/StatsDirectEngine.dylib')], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
folder = tempfile.TemporaryDirectory()
def ask(data):
    file = Path(folder.name, 'copy'); file.write_bytes(data)
    process.stdin.write(f'copied cells {file}\n'); process.stdin.flush()
    return process.stdout.readline()
def read(data): return json.loads(ask(data))
KINDS = ['blank', 'number', 'text', 'datetime', 'timespan', 'boolean', 'error']
def cells(answer):
    """{(column, row): (kind, value, number format)}"""
    assert 'error' not in answer, answer
    return {(c['column'], r): (KINDS[k], v, None if f < 0 else answer['formats'][f]) for c in answer['cells'] for r, k, v, f in zip(c['rows'], c['kinds'], c['values'], c['formats'])}
checks = 0
def same(got, wanted, what):
    global checks
    assert got == wanted, f'{what}\n got    {got}\n wanted {wanted}'
    checks += 1

# Every kind of cell, in a range that does not start at A1. What is around the range is the user's own and is not returned.
FORMATS = ['0.00', 'd-mmm', '0.0%', 'h:mm', '[h]:mm:ss', '@', 'm/d/yy h:mm', '0.00;[Red]-0.00']
STRINGS = ['Dose', '1-2', 'SECRET', ' spaces kept ', 'line one\nline two']
SHEET = '''<sheetPr/><sheetData>
<row r="1"><c r="A1" t="s"><v>2</v></c><c r="C1" t="s"><v>2</v></c></row>
<row r="3"><c r="A3" t="s"><v>2</v></c><c r="B3" t="s"><v>0</v></c><c r="C3" s="1"><v>3.1415899999999999</v></c><c r="D3"><v>0.1</v></c><c r="E3" t="s"><v>2</v></c></row>
<row r="4"><c r="B4" t="s" s="6"><v>1</v></c><c r="C4" s="2"><v>46178</v></c><c r="D4" s="3"><v>0.12345</v></c></row>
<row r="5"><c r="B5" t="b"><v>1</v></c><c r="C5" s="4"><v>0.60416666666666663</v></c><c r="D5" s="5"><v>1.0416666666666667</v></c></row>
<row r="6"><c r="B6" t="e"><f>1/0</f><v>#DIV/0!</v></c><c r="C6" s="1"><f>1/3</f><v>0.33333333333333331</v></c><c r="D6" t="str"><f>"a"&amp;"b"</f><v>ab</v></c></row>
<row r="7"><c r="B7" t="s"><v>3</v></c><c r="C7" t="str"><f>""</f><v></v></c><c r="D7" s="7"><v>46178.75</v></c></row>
<row r="8"><c r="B8" t="inlineStr"><is><t>inline</t></is></c><c r="C8" s="8"><v>-1234567890.123456</v></c><c r="D8" t="s"><v>4</v></c></row>
<row r="9"><c r="B9" t="s"><v>2</v></c></row></sheetData>'''
raw = ask(copy([('Data', SHEET)], 'B3:D8', strings=STRINGS, formats=FORMATS))
answer = json.loads(raw)
same((answer['rows'], answer['columns'], answer['hiddenRows'], answer['hiddenColumns']), (6, 3, [], []), 'the size of the range')
same(cells(answer), {
    (0, 0): ('text', 'Dose', None), (1, 0): ('number', 3.14159, '0.00'), (2, 0): ('number', 0.1, None),
    (0, 1): ('text', '1-2', '@'), (1, 1): ('datetime', '2026-06-05 00:00:00', 'd-mmm'), (2, 1): ('number', 0.12345, '0.0%'),
    (0, 2): ('boolean', 'TRUE', None), (1, 2): ('timespan', '14:30:00', 'h:mm'), (2, 2): ('timespan', '1.01:00:00', '[h]:mm:ss'),
    (0, 3): ('error', '#DIV/0!', None), (1, 3): ('number', 1 / 3, '0.00'), (2, 3): ('text', 'ab', None),
    (0, 4): ('text', ' spaces kept ', None), (2, 4): ('datetime', '2026-06-05 18:00:00', 'm/d/yy h:mm'),
    (0, 5): ('text', 'inline', None), (1, 5): ('number', -1234567890.123456, '0.00;[Red]-0.00'), (2, 5): ('text', 'line one\nline two', None)}, 'every kind of cell')
same('SECRET' in raw, False, 'nothing outside the copied range is returned')

# The worksheet in front is the one that was copied, also behind a chart sheet and beside another selected worksheet.
one, two = '<sheetData><row r="1"><c r="A1"><v>1</v></c></row></sheetData>', '<sheetData><row r="1"><c r="A1"><v>2.5</v></c></row></sheetData>'
same(cells(read(copy([('One', one), ('Chart1', None), ('Two & <three>', two)], 'A1', front=2))), {(0, 0): ('number', 2.5, None)}, 'the worksheet in front')
same('error' in read(copy([('One', one), ('Chart1', None)], 'A1', front=1)), True, 'a chart sheet in front')
same(cells(read(copy([('One', one), ('Two', two)], 'A1', front=(1, 1)))), {(0, 0): ('number', 2.5, None)}, 'two windows on one worksheet')
same('error' in read(copy([('One', one), ('Two', two)], 'A1', front=(1, 0))), True, 'two windows on different worksheets')

# Rows and columns that a filter or the user hides, counted from the first copied cell.
hidden = '<sheetPr filterMode="1"/><cols><col min="1" max="1" width="9"/><col min="3" max="3" width="0" hidden="1"/></cols><sheetData>' + ''.join(
    f'<row r="{r}"{" hidden=" + chr(34) + "1" + chr(34) if r in (2, 5, 6, 9) else ""}><c r="B{r}"><v>{r}.5</v></c><c r="C{r}"><v>{r}</v></c><c r="D{r}"><v>-{r}</v></c></row>' for r in range(1, 10)) + '</sheetData>'
answer = read(copy([('Data', hidden)], 'B3:D8'))
same((answer['hiddenRows'], answer['hiddenColumns']), ([[2, 3]], [[1, 1]]), 'hidden rows and columns')
same(len(cells(answer)), 18, 'hidden cells are there')

# A whole column, dates from 1904, and rows that Excel does not write.
sparse = '<sheetData><row r="2"><c r="B2"><v>1</v></c></row><row r="1048576"><c r="B1048576" s="2"><v>1</v></c></row></sheetData>'
answer = read(copy([('Data', sparse)], 'B1:B1048576', formats=FORMATS, date1904=True))
same((answer['rows'], cells(answer)), (1048576, {(0, 1): ('number', 1, None), (0, 1048575): ('datetime', '1904-01-02 00:00:00', 'd-mmm')}), 'a whole column')

# Workbooks of the older kinds, which Excel gives as they are.
OLD = [(0, 0, 'SECRET', None), (2, 0, 'SECRET', None), (2, 1, 'Dose', None), (2, 2, 3.14159, '0.00'), (3, 1, '1-2', '@'), (3, 2, 46178.0, 'd-mmm'), (4, 1, 0.12345, 10),
       (4, 2, 46178.75, 22), (5, 1, ('formula', 1 / 3), None), (5, 2, 0.60416666666666663, 'h:mm'), (5, 3, 'SECRET', None), (6, 1, 'SECRET', None)]
for kind in ['xls', 'xlsb', 'strict']:
    book = [('One', [(2, 1, 1.0, None)]), ('Zw\u00f6lf \u4e8c', OLD)]
    raw = ask(old_copy(kind, book, (2, 5, 1, 2), fronts=(1,), hidden=(3, 6))); answer = json.loads(raw)
    same((answer['rows'], answer['columns'], answer['hiddenRows'], answer['hiddenColumns']), (4, 2, [[1, 1]], []), f'{kind}: the size of the range and its hidden rows')
    same(cells(answer), {(0, 0): ('text', 'Dose', None), (1, 0): ('number', 3.14159, '0.00'), (0, 1): ('text', '1-2', '@'), (1, 1): ('datetime', '2026-06-05 00:00:00', 'd-mmm'),
        (0, 2): ('number', 0.12345, '0.00%'), (1, 2): ('datetime', '2026-06-05 18:00:00', 'm/d/yy h:mm'), (0, 3): ('number', 1 / 3, None), (1, 3): ('timespan', '14:30:00', 'h:mm')}, f'{kind}: every kind of cell')
    same('SECRET' in raw, False, f'{kind}: nothing outside the copied range is returned')
    same(('error' in read(old_copy(kind, book, (2, 5, 1, 2), fronts=(1, 1))), 'error' in read(old_copy(kind, book, (2, 5, 1, 2), fronts=(1, 0)))), (False, True), f'{kind}: two windows')

# Workbooks of every size: in the mini stream, in ordinary sectors, and beyond the 109 allocation sectors that the header can name.
tiny = workbook([('S', one)], 'A1'); assert len(tiny) < 4096
same(cells(read(compound({'Package': tiny}))), {(0, 0): ('number', 1, None)}, 'the mini stream')
large = '<sheetData>' + ''.join(f'<row r="{r}">' + ''.join(f'<c r="{c}{r}"><v>{r}.{ord(c)}</v></c>' for c in 'ABCDEFGHIJ') + '</row>' for r in range(1, 30001)) + '</sheetData>'
data = compound({'Package': workbook([('S', large)], 'B2:C3', compressed=False)}); assert len(data) > 8_000_000
start = time.time(); same(cells(read(data)), {(0, 0): ('number', 2.66, None), (1, 0): ('number', 2.67, None), (0, 1): ('number', 3.66, None), (1, 1): ('number', 3.67, None)}, 'a large workbook'); took = time.time() - start

# What is not such a copy is refused with a reason, and the engine carries on.
good = copy([('Data', one)], 'A1')
for what, data in [('nothing', b''), ('no compound file', b'text' * 300), ('a truncated file', data[:200_000]), ('no workbook inside', compound({'Other': bytes(5000)})),
                   ('no copied range', copy([('Data', one)], '')), ('a range that is none', copy([('Data', one)], 'A0:B1')), ('no zip', compound({'Package': b'PK' + bytes(6000)}))]:
    same(list(read(data)), ['error'], what)
same(cells(read(good)), {(0, 0): ('number', 1, None)}, 'the engine carries on')
process.stdin.close(); process.wait()
print(f'{checks} checks of copied Excel cells passed; a workbook of {len(large) // 1_000_000} MB took {took * 1000:.0f} ms')
