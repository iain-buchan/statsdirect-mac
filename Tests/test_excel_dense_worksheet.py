"""Opt-in dense XLSX round trip through the workbook driver and production Grid.

python3 Tests/test_excel_dense_worksheet.py <workbook-driver> <node> [--rows 4096]

With no --rows, generate 1,048,576 × 16 numeric cells. Check overflow,
delete a middle row, undo, redo, save by the normal typed-column route, then
reopen and verify every retained value and address. All files are disposable.
"""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile
import time
from zipfile import ZipFile, ZIP_DEFLATED

import openpyxl

ROOT = Path(__file__).resolve().parents[1]
MAX_ROWS = 1_048_576


def make_book(folder, rows):
    # Keep only one row of the source in memory. Each value encodes its
    # one-based worksheet row and zero-based column independently.
    seed = folder / 'template.xlsx'
    book = openpyxl.Workbook()
    book.active.title = 'Study'
    book.save(seed)
    source = folder / 'source.xlsx'
    sheet = 'xl/worksheets/sheet1.xml'
    with ZipFile(seed) as template, ZipFile(source, 'w', compression=ZIP_DEFLATED, compresslevel=1) as out:
        for name in template.namelist():
            if name != sheet:
                out.writestr(name, template.read(name))
        with out.open(sheet, 'w') as stream:
            stream.write(b'<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>')
            cells = ''.join('<c r="' + c + '{0}"><v>{0}%02d</v></c>' % i for i, c in enumerate('ABCDEFGHIJKLMNOP'))
            row = '<row r="{0}">' + cells + '</row>'
            for i in range(1, rows + 1):
                stream.write(row.format(i).encode('ascii'))
            stream.write(b'</sheetData></worksheet>')
    return source


def run():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('driver')
    parser.add_argument('node')
    parser.add_argument('--rows', type=int, default=MAX_ROWS)
    args = parser.parse_args()
    if not 4 <= args.rows <= MAX_ROWS:
        parser.error('--rows must be between 4 and 1048576')
    started = time.monotonic()

    def log(*items):
        print('%.2f s' % (time.monotonic() - started), *items, flush=True)

    with tempfile.TemporaryDirectory() as tmp:
        folder = Path(tmp)
        source = make_book(folder, args.rows)
        log('Generated', args.rows, 'rows of 16 numbers')
        command = [args.driver, str(ROOT / 'FullEngine/publish/StatsDirectEngine.dylib')]
        grid = [args.node, str(ROOT / 'Tests/dense-worksheet.mjs'), str(args.rows)]
        with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True) as proc:
            def request(action, **inputs):
                proc.stdin.write(json.dumps(dict(action=action, **inputs)) + '\n')
                proc.stdin.flush()
                result = json.loads(proc.stdout.readline())
                assert 'error' not in result, result
                return result

            opened = request('open', path=str(source), snapshot=tmp)
            assert opened['sheets'][0]['count'] == 16 * args.rows
            log('Loaded', opened['sheets'][0]['count'], 'values in the snapshot')
            payload = json.loads(subprocess.check_output(grid, input=json.dumps(opened), text=True))
            log('Grid prepared row change and typed export')
            assert request('validateInserts', id=opened['id'], worksheetEdits=payload['worksheetEdits'])['ok']
            log('Validated the shift against the actual workbook')
            target = folder / 'result.xlsx'
            assert request('save', path=str(target), id=opened['id'], **payload)['ok']
            log('Saved', target.stat().st_size, 'bytes')
            result = request('open', path=str(target), snapshot=tmp)
            assert result['sheets'][0]['count'] == 16 * (args.rows - 1)
            log('Reopened', result['sheets'][0]['count'], 'values')
            subprocess.run(grid + ['verify'], input=json.dumps(result), text=True, check=True)
            proc.stdin.close()
        log('PASS')


if __name__ == '__main__':
    run()
