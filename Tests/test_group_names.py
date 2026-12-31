"""Numbers as the names of groups, categories and labels.

An analysis names a group by what its cell shows, as StatsDirect for Windows does. A worksheet shows 1.5 where 1.50 was typed, and 3 where
a formula gave 2.9999999999999996: each is one group with the cells that hold 1.5 and 3. The page sends every digit of a cell in `values`
and, for a column with such a number, the places of the texts that only read as a number in `textRows` (Grid/analysis-source.mjs,
columnValues). A text such as 01 stays another group than the number 1. An analysis of numbers reads every digit.
"""
import json
import re

from test_menu import Session
from test_padded_record_reread import CHANGE_NOTE, Engine
from test_pr6_replay import PREFS


def column(title, cells, marked=True):
    """The cells of a worksheet column as the page sends them: a number as its text, and a text in a list by itself, ['01']."""
    values = [c[0] if isinstance(c, list) else c for c in cells]
    words = [i for i, c in enumerate(cells) if isinstance(c, list) and re.fullmatch(r'[+-]?(\d+(\.\d*)?|\.\d+)(e[+-]?\d+)?', c[0])]
    return {'title': title, 'values': values, **({'textRows': words} if marked else {})}


def kinds(cells):
    return ['text' if isinstance(c, list) else 'number' for c in cells]


def answer(*columns, **more):
    return {'source': 'Codes.xlsx / Data', 'preserveRows': True, 'columns': list(columns),
            'range': {'firstRow': 2, 'lastRow': len(columns[0]['values']) + 1, 'columns': list(range(len(columns)))},
            'worksheet': {'workbook': 'Codes.xlsx', 'workbookPath': '/tmp/Codes.xlsx', 'sheet': 0, 'sheetName': 'Data', 'hasTitle': True,
                          'titles': [c['title'] for c in columns]}, **more}


def table(result):
    """The rows of the first table of a report that begin with a name and a whole number, in their order."""
    text = [' '.join(re.sub(r'<[^>]*>', ' ', row).split()) for row in re.findall(r'<tr.*?</tr>', result['html'], re.S)]
    return [tuple(m.groups()) for m in (re.match(r'(\S+) (\d+)\b', row) for row in text) if m]


def passed(what, right, seen=None):
    assert right, (what, seen)
    print('PASS: ' + what)


# What cells hold, and the name that each gives to its group: the text of the cell in Excel, in a column with room for it.
NAMES = [('2.9999999999999996', '3'), ('3', '3'), ('0.30000000000000004', '0.3'), ('0.30', '0.3'), ('1.50', '1.5'), ('1.5', '1.5'), ('-1.2000000000000002', '-1.2'),
         ('0.09999999999999432', '0.1'), ('0.3333333333333333', '0.333333333'), ('0.33333333333333337', '0.333333333'), ('66.66666666666667', '66.66666667'),
         ('1234.5678901234567', '1234.56789'), ('123456789012345', '123456789012345'), ('12345678901234568', '12345678901234568'), ('0.000012', '0.000012'),
         ('123.456789012345', '123.456789012345'), ('2.00', '2'), ('1e-7', '1e-7'), (['01'], '01'), (['1.50'], '1.50'), ('1', '1'), (['low'], 'low')]


def names(session):
    cells = [c for c, _ in NAMES]
    seen = [n for n, _ in table(session.run('Frequency', {'data': answer(column('Code', cells))}, PREFS))]
    wanted = list(dict.fromkeys(name for _, name in NAMES))
    passed('a number names its group as its cell shows it, and a text by itself', [n for n in seen if n in wanted] and set(wanted) <= set(seen), (sorted(set(wanted) - set(seen)), seen))
    raw = [n for n, _ in table(session.run('Frequency', {'data': answer(column('Code', cells, marked=False))}, PREFS))]
    passed('a column that the page did not mark keeps the texts of its cells', '2.9999999999999996' in raw and '1.50' in raw and '3' in raw, raw)


def grouped(session):
    # Two groups of codes, of which one was worked out by a formula: 0.1*3/0.1 beside 3.
    codes, values = ['1', '2.9999999999999996', '1', '3', '1.0', '3.0', '1', '3'], ['5', '9', '4', '8', '6', '7', '5.5', '9.5']
    long = lambda ids: {**answer({'title': 'Score', 'values': values}), 'layout': 'long', 'groupIdentifiers': [ids]}
    one = session.run('MannWhitney', {'data': long(column('Arm', codes))}, PREFS)
    plain = session.run('MannWhitney', {'data': long({'title': 'Arm', 'values': ['1', '3'] * 4})}, PREFS)
    text = lambda result: re.sub(r'<[^>]*>', ' ', result['html'])
    passed('groups by identifier are those of the shown codes', text(one) == text(plain) and 'Score_Arm_3' in one['html'], text(one)[:400])
    both = session.run('Crosstabs', {'c1': answer(column('Arm', codes)), 'c2': answer(column('Site', ['0.30', '0.3', '0.30000000000000004', '0.3', '0.4', '0.4', '0.4', '0.4']))}, PREFS)
    passed('a cross tabulation has one row or column for each shown code', '2.9999999999999996' not in both['html'] and '0.30000000000000004' not in both['html'], text(both)[:400])


def digits(session):
    result = session.run('UnivariateSummary', {'data': answer(column('Reading', ['1.2000000000000002', '1.50', '0.3333333333333333', '2.25', '3.125']))}, PREFS)
    record = result['record'] if isinstance(result['record'], str) else json.dumps(result['record'])
    passed('an analysis of numbers reads every digit', '0.3333333333333333' in record, record[:600])
    moved = session.run('ExpandFrequencies', {'mode': 'categories-counts', 'categories': answer(column('Reading', ['0.3333333333333333', '2'])), 'counts': answer(column('Count', ['2', '1']))}, PREFS)
    cells = [c['text'] for c in moved['frames'][0]['cells'] if c['row'] > 0]
    passed('observations that are only put somewhere else keep every digit', cells[:3] == ['0.3333333333333333', '0.3333333333333333', '2'], cells[:6])


def again(session, engine):
    """The R script of a saved result reads the worksheet again, and finds the groups of older records, which had the texts of the cells."""
    cells = (['2.9999999999999996', '3', '1.50', '1.5', ['01'], '1'] * 900)[:5200]
    supplied = [{'name': 'data', 'columns': [{'title': 'Code', 'values': [c[0] if isinstance(c, list) else c for c in cells], 'kinds': kinds(cells)}]}]
    for what, marked, found, other in [('a new record', True, '"01"', '2.9999999999999996'), ('a record from before 1.4.0', False, '2.9999999999999996', None)]:
        record = session.run('Frequency', {'data': answer(column('Code', cells, marked))}, PREFS)['record']
        record = json.loads(record) if isinstance(record, str) else record
        script = engine.script(record, 'Groups', supplied)
        passed(f'the groups of {what} are found again', CHANGE_NOTE not in script['text'] and not script['relocate'] and found in script['text'] and (other is None or other not in script['text']), script['text'][:900])


def moved_groups(session, engine):
    """Inserting a column cannot change which readings Continue in R takes for a saved grouping."""
    values = ['2.9999999999999996', '3', '1.50', '1.5', '1'] * 1050
    old_place = dict(title='Other', values=['42'] * len(values), kinds=kinds(values))
    moved = dict(title='Code', column=2, values=values, kinds=kinds(values))
    for marked in [False, True]:
        result = session.run('Frequency', {'data': answer(column('Code', values, marked))}, PREFS)
        record = json.loads(result['record']) if isinstance(result['record'], str) else result['record']
        same = engine.script(record, 'Code', [dict(name='data', columns=[moved])])
        def code(script):
            return [line for line in script['text'].splitlines() if not line.startswith('#')]
        expected = [line.replace('   # Code, column 1, rows', '   # Code, column 2, rows') for line in code(same)]
        assert any('   # Code, column 2, rows' in line for line in expected)
        for scoped in [True, False]:
            def reread(candidate):
                search = dict(sheet='Data', firstRow=1, lastRow=len(values)+1, hasTitle=True, columns=[candidate])
                frame = dict(name='data', columns=[old_place])
                frame['candidateSets' if scoped else 'candidates'] = [search] if scoped else [candidate]
                return engine.script(record, 'Code', [frame])
            found = reread(moved)
            passed(f'inserted column preserves the original group vector (current={marked}, scoped={scoped})',
                   not found['dataUnavailable'] and 'has moved' in found['text'] and CHANGE_NOTE not in found['text']
                   and code(found) == expected, found['text'][:450])
            for other in [dict(moved, title='Wrong'), dict(moved, values=['4'] + values[1:])]:
                refused = reread(other)
                assert CHANGE_NOTE in refused['text'] and 'has moved' not in refused['text']


if __name__ == '__main__':
    session, engine = Session(), Engine()
    try:
        names(session); grouped(session); digits(session); again(session, engine); moved_groups(session, engine)
    finally:
        engine.close()
        session.finish()
