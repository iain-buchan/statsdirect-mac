"""The signed Windows paired-selection walkthrough and Windows DataSelection's row-alignment oracle."""
import csv
import json
import math
import os
from pathlib import Path
import subprocess
import tempfile

from r_runtime import rscript
from test_menu import ROOT, Session


def source(sheet):
    return {'source': 'Fixture / ' + sheet, 'worksheet': {'workbook': 'Fixture.xlsx', 'sheet': 0, 'sheetName': sheet},
            'preserveRows': True}


def column(title, values):
    return {'title': title, 'values': [str(x) if x is not None else '' for x in values]}


def extent(col, row, count, role=None, sheet_idx=0, sheet='Data', title=False):
    return {'column': col, 'firstRow': row, 'lastRow': row + count - 1 + int(title), 'hasTitle': title,
            **({'role': role, 'sheetIndex': sheet_idx, 'sheetName': sheet} if role else {})}


def grouped(values, ids, roles):
    return {**source('Data'), 'layout': 'long', 'columns': [column('Value', values)],
            'groupIdentifiers': [column('Group', ids)], 'slices': roles}


def check_replay(record, assertion):
    driver = ROOT / 'Tests/engine-driver'
    library = os.environ.get('STATSDIRECT_TEST_ENGINE', str(ROOT / 'FullEngine/publish/StatsDirectEngine.dylib'))
    data = subprocess.run([str(driver), library, 'statsdirect_r_script'], text=True, capture_output=True, check=True,
                          input=json.dumps({'record': record, 'frames': []}) + '\n')
    script = json.loads(data.stdout)
    assert script['hasRecipe'] and not script.get('dataUnavailable'), script.keys()
    # The writer's unmodified R replay has only the recorded data. No workbook or UI is open here.
    with tempfile.TemporaryDirectory() as scratch:
        path = Path(scratch)/'replay.R'
        path.write_text(script['text'] + '\nstopifnot(' + assertion + ')\n')
        subprocess.run([rscript(), '--vanilla', str(path)], cwd=scratch, check=True, capture_output=True, text=True)


session = Session()
try:
    benchmark = ROOT / 'FullEngine/Upstream/tests/DataSelection/benchmarks/row-alignment.tsv'
    with benchmark.open() as file:
        gold = list(csv.DictReader(file, delimiter='\t'))
    # Same two selections and values as RowAlignedSelectionChecks: different starting rows
    # and sheets, bound by position. Check every recorded Windows/R reference statistic.
    for scenario, missing in [('complete', []), ('leading', [0]), ('trailing', [199]), ('interior', [89,90])]:
        values = [None if i-1 in missing else 100 + ((17*i)%41)/5 + (1.25 if i>90 else 0) for i in range(1,201)]
        ids = ['A']*90 + ['B']*110
        selection = grouped(values, ids, [extent(1,6,200,'data',1,'Other sheet'),extent(0,1,200,'id')])
        state = session.run('TUnpaired', {'data': selection})
        expected = {r['key']:float(r['value']) for r in gold if r['case']==scenario}
        assert expected
        for key, target in expected.items():
            actual = float(state['values'][key])
            assert math.isclose(actual,target,rel_tol=1e-10,abs_tol=1e-13), (scenario,key,actual,target)
        check_replay(json.loads(state['record']),
                     f"length(high)=={expected['n0']},length(low)=={expected['n1']},abs(equal$statistic-({expected['t']}))<1e-10")
        print(f'PASS: offset group IDs, {scenario}: all {len(expected)} pinned Windows/R statistics and generated R replay')

    first = [12.1,9.4,15.8,7.3,11.6,14.2,8.9,13.5,10.7,16.4]
    second = [10.3,9.9,12.4,8.1,9.2,13.6,7.5,11.8,10.1]
    warning = 'Warning: unequal length columns. If you select OK then the jagged ends of columns will be padded with missing data.'
    for reverse in [False, True]:
        pairs = list(zip([column('A',first),column('B',second)],[extent(0,1,10),extent(1,12,9)]))
        if reverse: pairs.reverse()
        selection = {**source('NoTitles'),'columns':[c for c,_ in pairs],'slices':[r for _,r in pairs]}
        state = session.run('TPaired', {'data':selection, warning:True})
        record = json.loads(state['record'])
        data = next(i for i in record['inputs'] if i.get('name')=='data')
        assert data['kind']=='entered' and [c['values'] for c in data['columns']] == (
            [second+[None],first] if reverse else [first,second+[None]])
        expected = sum(a-b for a,b in zip(first,second))/len(second)*(-1 if reverse else 1)
        check_replay(record, f"length(d)==9,abs(mean(d)-({expected!r}))<1e-10")
        print(f'PASS: ordered unequal pairs, reverse={reverse}: Windows held record, one trailing NA, real R n=9 and mean={expected:.6f}')
finally:
    session.finish()
