"""The same cells in both of Excel's date systems and three of its formats, for the rows of a propensity record read from a
workbook that is open and from its file: python3 Tests/Propensity/date-fixtures.py <folder>"""
from pathlib import Path
import sys
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from excel_writers import write_xls, write_xlsb, write_xlsx

VALUES = [(45000.0, 'yyyy-mm-dd'), (45000.5, 'yyyy-mm-dd hh:mm'), (45000.123456, 'dd/mm/yyyy hh:mm:ss'), (59.0, 'yyyy-mm-dd'),
          (60.0, 'yyyy-mm-dd'), (61.0, 'yyyy-mm-dd'), (0.25, 'h:mm'), (1.5, '[h]:mm:ss'), (-0.125, '[h]:mm:ss'), (2.75, 'mm:ss.0'),
          (12.5, None), (-3.0, None), (1e20, None), ('treated', None), (' 007 ', None), None, ('NA', None),
          (45000.1234560002, 'dd/mm/yyyy hh:mm:ss'), (0.2500000002, '[h]:mm:ss')]
cells = [(0, 0, 'Value', None), (0, 1, 'Row', None)]
for row, value in enumerate(VALUES, 1):
    if value: cells.append((row, 0, *value))
    cells.append((row, 1, float(row), None))
for name, write in (('xlsx', write_xlsx), ('xls', write_xls), ('xlsb', write_xlsb)):
    for system in (1900, 1904):
        write(Path(sys.argv[1], f'dates-{system}.{name}'), [('Data', cells)], system == 1904)
