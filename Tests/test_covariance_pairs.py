"""Analysis of covariance with the groups in separate columns pairs each Y with the X of its own row.

The X series are chosen first, one column for each group, then one Y column for each of them. Up to Mac 1.2.11 the missing values
of an X series were removed before its Y was asked for, and the form proposed that many rows, from the first row of the worksheet's
selection. Every Y below a blank X was then paired with the X of another row, as was every Y when the rows of X had been typed into
the form, or when the Y range was one row out. Nothing said so, and the slopes and P values were wrong.

Y is now taken from the rows of its X series, and a row without both values is left out. This test answers each prompt for Y with
the rows that it proposes, as the form does (Grid/operation-data.mjs, worksheetRows), and requires of every run
- the right rows, and the right number of them, in the prompt;
- the slopes found here by least squares from the rows that hold both an X and a Y;
- the report, values and recorded data of those rows alone, chosen by group identifier;
- the figures of all the rows, blanks included, chosen by group identifier, the layout that has always read whole rows.
A Y range from other rows, or with too few or too many, is asked for again, as is a column without a number and a group without a
complete row. The run then ends as one that was right the first time. The words of the refusals are those of the pinned Windows source.
"""
import re
import sys
from pathlib import Path

from test_menu import Session
from test_two_way_repeats import TAIL, result, row_count, text

ROOT = Path(__file__).resolve().parents[1]
PREDICTORS = 'Select predictor (X) series — one column per group'
NO_NUMBERS = 'Error: group {} has no numeric observations.'
NO_PAIRS = 'Error: group {} has no rows with both X and Y observations.'
MISSING = ('', '*')
X1, Y1, X2, Y2 = [1, 2, 3, 4, 5], [2, 3, 5, 7, 10], [2, 3, 4, 5, 6], [3, 6, 8, 11, 12]

checks = failures = 0


def check(condition, label):
    global checks, failures
    checks += 1
    if not condition:
        failures += 1
        print('FAIL:', label)


def sheet(x1=X1, y1=Y1, x2=X2, y2=Y2):
    """A worksheet with titles in row 1: column A the X of group G_a, B its Y, C the X of group G_b, D its Y."""
    return {'G_a': x1, 'Y1': y1, 'G_b': x2, 'Y2': y2}


def selection(data, columns, first, last, name='Data'):
    """Columns (0-based) of a worksheet, as the form sends them (worksheetInputFrom): every cell of the rows, blank or not."""
    titles = [list(data)[c] for c in columns]
    return {'source': f'Pairs.xlsx / {name} · rows {first}–{last}', 'preserveRows': True,
            'range': {'firstRow': first, 'lastRow': last, 'columns': columns},
            'columns': [{'title': t, 'values': [str(v) for v in data[t][first - 2:last - 1]]} for t in titles],
            'worksheet': {'workbook': 'Pairs.xlsx', 'workbookPath': '/tmp/Pairs.xlsx', 'sheet': 0, 'sheetName': name, 'hasTitle': True, 'titles': titles}}


def typed(**columns):
    return {'source': 'Entered data', 'preserveRows': True,
            'columns': [{'title': title, 'values': [str(v) for v in values]} for title, values in columns.items()]}


def run(session, data, rows, earlier=(), predictors=None, outcomes=None):
    """Run it with X from `rows` (first, last) of the worksheet, or from `predictors`, and each Y from the rows its prompt proposes,
    or from `outcomes` by group. `earlier` lists the (group, answer) pairs that are given first; group 0 is the X series. Returns
    the last state and the prompts for data."""
    id, state = session.start('GroupedCovariance')
    earlier, asked = list(earlier), []
    try:
        while state.get('state') == 'input' and len(asked) < 9:
            p = state['prompt']
            if p['kind'] == 'grid':
                asked.append(p)
                group = 0 if p['prompt'] == PREDICTORS else int(re.match(r'Group (\d+): Y outcomes', p['prompt'])[1])
                wrong = next((i for i, (g, _) in enumerate(earlier) if g == group), None)
                if wrong is not None: value = earlier.pop(wrong)[1]
                elif group == 0: value = predictors or selection(data, [0, 2], *rows)
                elif outcomes: value = outcomes[group]
                else:
                    # Without rows to propose, the form starts at the worksheet's first row of data.
                    proposed = p.get('matchedRows') or {'first': 2, 'last': 1 + p['length']}
                    value = selection(data, [2 * group - 1], proposed['first'], proposed['last'])
            elif p['kind'] == 'option': value = 'columns'
            elif p['kind'] == 'boolean': value = False
            elif p['kind'] == 'fields': value = {f['name']: f['defaultValue'] for f in p['fields']}
            else: value = p['defaultValue']
            session.request(action='answer', id=id, token=state['token'], value=value)
            state = session.wait(id)
        return state, asked
    finally:
        session.close(id)


def groups_of(data, rows):
    """The (X, Y) of every chosen row, for each group."""
    return {group: list(zip(data[x][rows[0] - 2:rows[1] - 1], data[y][rows[0] - 2:rows[1] - 1])) for group, x, y in (('a', 'G_a', 'Y1'), ('b', 'G_b', 'Y2'))}


def complete(groups):
    return {group: [(x, y) for x, y in pairs if x not in MISSING and y not in MISSING] for group, pairs in groups.items()}


def by_identifier(session, groups):
    """The same rows, one group below the other, with a column that names the group."""
    x, y, g = zip(*((str(x), str(y), group) for group, pairs in groups.items() for x, y in pairs))
    return session.run('GroupedCovariance', {'layoutCovariance': 'identifiers', 'gcd': {
        'source': 'Entered data', 'preserveRows': True, 'layout': 'long', 'columns': [{'title': 'X', 'values': list(x)}],
        'outcomeColumns': [{'title': 'Y', 'values': list(y)}], 'groupIdentifiers': [{'title': 'G', 'values': list(g)}]}})


def outcome(state):
    """The report, values and record of a finished run. The layouts name the chart's X axis differently: its groups, or the X column."""
    report, values, _, record = result(state)
    return re.sub('>(G_a G_b|X)<', '><', report), values, record


def figures(state):
    """The report without its chart, whose axis also covers an X that has no Y when groups are given by identifier."""
    return text(re.sub(r'<svg.*?</svg>', ' ', state['html'], flags=re.S))


def number(shown):
    """A number of the report, which shows one that could not be calculated as an asterisk."""
    try: return float(shown)
    except ValueError: return float('nan')


def slope(pairs):
    mx, my = (sum(v) / len(pairs) for v in zip(*pairs))
    return sum((x - mx) * (y - my) for x, y in pairs) / sum((x - mx) ** 2 for x, _ in pairs)


def right_pairs(session, label, state, data, rows):
    if state.get('state') != 'complete':
        check(False, f'{label}: the run completes [got {state.get("state")}: {state.get("error") or (state.get("prompt") or {}).get("error")}]')
        return
    groups = groups_of(data, rows)
    line = re.search(r'slope 1 \(G_a\) vs\. slope 2 \(G_b\) = (\S+) vs\. (\S+)', text(state['html']))
    found = [number(value) for value in line.groups()] if line else []
    want = [slope(pairs) for pairs in complete(groups).values()]
    check(len(found) == 2 and all(abs(a - b) < 1e-6 for a, b in zip(found, want)),
          f'{label}: the slopes are those of the rows with both values [expected {want}, got {found}]')
    check(outcome(state) == outcome(by_identifier(session, complete(groups))), f'{label}: the same report, values and record as from the rows with both values, by group identifier')
    check(figures(state) == figures(by_identifier(session, groups)), f'{label}: the same figures as from all the rows, by group identifier')


def pairs(session):
    around = lambda values, above, below: above + values + below   # other numbers in the rows above and below those chosen
    for label, data, rows, expected in (
            ('complete data', sheet(), (2, 6), [(2, 6), (2, 6)]),
            ('X blank in the middle', sheet(x1=[1, 2, '', 4, 5]), (2, 6), [(2, 6), (2, 6)]),
            ('X marked missing in the middle', sheet(x1=[1, 2, '*', 4, 5]), (2, 6), [(2, 6), (2, 6)]),
            ('X blank at the start', sheet(x1=['', 2, 3, 4, 5]), (2, 6), [(2, 6), (2, 6)]),
            ('X blank at the end', sheet(x1=[1, 2, 3, 4, '']), (2, 6), [(2, 5), (2, 6)]),
            ('X and Y blank in the same row', sheet(x1=[1, 2, '', 4, 5], y1=[2, 3, '', 7, 10]), (2, 6), [(2, 6), (2, 6)]),
            ('X and Y blank in different rows', sheet(x1=[1, 2, '', 4, 5], y1=['', 3, 5, 7, 10]), (2, 6), [(2, 6), (2, 6)]),
            ('Y blank in the middle', sheet(y2=[3, 6, '', 11, 12]), (2, 6), [(2, 6), (2, 6)]),
            ('Y blank at the end', sheet(y2=[3, 6, 8, 11, '']), (2, 6), [(2, 6), (2, 6)]),
            ('a shorter second group', sheet(x2=[2, 3, 4, '', ''], y2=[3, 6, 9.5, '', '']), (2, 6), [(2, 6), (2, 4)]),
            ('the second group below the first', sheet(X1 + [''] * 5, Y1 + [''] * 5, [''] * 5 + X2, [''] * 5 + Y2), (2, 11), [(2, 6), (2, 11)]),
            ('rows typed into the form', sheet(around(X1, [90, 91], [6]), around(Y1, [50, 40], [30]), around(X2, [90, 91], [7]), around(Y2, [70, 20], [10])),
             (4, 8), [(4, 8), (4, 8)])):
        state, asked = run(session, data, rows)
        got = [(p['length'], p.get('matchedRows')) for p in asked[1:]]
        check(got == [(last - first + 1, {'first': first, 'last': last}) for first, last in expected],
              f'{label}: each Y is asked for from the rows of its X {expected} [got {got}]')
        right_pairs(session, label, state, data, rows)


def asked_again(session):
    """Refused selections, each with its reason. The run then ends as the one without them."""
    longer = sheet(X1 + [6], Y1 + [11], X2 + [7], Y2 + [15])
    gap = sheet(x1=[1, 2, '', 4, 5])
    other_rows = lambda column, got, needed: f'Error: column {column} provides data from rows {got}. Each selected column must provide data from rows {needed}{TAIL}'
    for label, data, wrong in (
            ('Y one row out', longer, [(1, selection(longer, [1], 3, 7), other_rows('B', '3 to 7', '2 to 6'))]),
            ('Y one row out in the last group, twice', longer, [(2, selection(longer, [3], 3, 7), other_rows('D', '3 to 7', '2 to 6'))] * 2),
            ('Y a row short', longer, [(1, selection(longer, [1], 2, 5), row_count(5, 4))]),
            ('Y a row too many', longer, [(1, selection(longer, [1], 2, 7), row_count(5, 6))]),
            ('only the Y values beside an X, typed', gap, [(1, typed(Y1=[2, 3, 7, 10]), row_count(5, 4))]),
            ('no Y beside an X', gap, [(1, typed(Y1=['*', '*', 5, '*', '*']), NO_PAIRS.format('G_a'))]),
            ('a Y column without a number', gap, [(2, typed(Y2=['', '*', '', '', '']), NO_PAIRS.format('G_b'))]),
            ('an X column without a number', gap, [(0, typed(G_a=[1, 2, '', 4, 5], G_b=['', '', '*', '', '']), NO_NUMBERS.format('G_b'))])):
        straight, _ = run(session, data, (2, 6))
        state, asked = run(session, data, (2, 6), [(group, answer) for group, answer, _ in wrong])
        errors = [(0 if p['prompt'] == PREDICTORS else int(p['prompt'][6])) for p in asked if p.get('error')], [p['error'] for p in asked if p.get('error')]
        expected = [group for group, _, _ in wrong], [message for _, _, message in wrong]
        check(errors == expected, f'{label}: that selection alone is asked for again\n  expected {expected}\n  got      {errors}')
        check(result(state) is not None and result(state) == result(straight),
              f'{label}: the run ends as the one that was right the first time [got {state.get("state")}: {state.get("error")}]')


def other_ranges(session):
    """Ranges that the prompt does not propose but that hold the same rows. Typed data have no worksheet rows, so their number decides.
    Rows are compared by number on any worksheet, as for every analysis. Blank rows below the last X value are no data."""
    data = sheet(x1=[1, 2, '', 4, 5])
    below = sheet([1, 2, '', 4, 5, '', ''], Y1 + ['', ''], X2 + ['', ''], Y2 + ['', ''])
    x, y1, y2 = typed(G_a=data['G_a'], G_b=data['G_b']), typed(Y1=data['Y1']), typed(Y2=data['Y2'])
    of_x = {'first': 2, 'last': 6}
    # Y from every row selected for X, whose last cells are blank: a Y value there has no X beside it and is left out, as in any row.
    ends_early = sheet(x1=[1, 2, 3, 4, ''])
    state, asked = run(session, ends_early, (2, 6), outcomes={1: selection(ends_early, [1], 2, 6), 2: selection(ends_early, [3], 2, 6)})
    check([p.get('error') for p in asked] == [None] * 3 and asked[1]['length'] == 4, f'a Y value beside a blank last X value: no selection is asked for again [got {asked[1:]}]')
    right_pairs(session, 'a Y value beside a blank last X value', state, ends_early, (2, 6))
    for label, source, rows, given, expected in (
            ('X from the worksheet, Y typed', data, (2, 6), dict(outcomes={1: y1, 2: y2}), of_x),
            ('X typed, Y from the worksheet', data, (2, 6), dict(predictors=x), None),
            ('X and Y typed', data, (2, 6), dict(predictors=x, outcomes={1: y1, 2: y2}), None),
            ('Y from the same rows of another worksheet', data, (2, 6),
             dict(outcomes={1: selection(data, [1], 2, 6, 'Outcomes'), 2: selection(data, [3], 2, 6, 'Outcomes')}), of_x),
            ('blank rows below, chosen for X and for Y', below, (2, 8), dict(outcomes={1: selection(below, [1], 2, 8), 2: selection(below, [3], 2, 8)}), of_x),
            ('blank rows below, typed', below, (2, 8), dict(outcomes={1: typed(Y1=below['Y1']), 2: typed(Y2=below['Y2'])}), of_x)):
        state, asked = run(session, source, rows, **given)
        got = [(p['length'], p.get('matchedRows'), p.get('error')) for p in asked[1:]]
        check(got == [(5, expected, None)] * 2, f'{label}: five rows are asked for, once for each group [got {got}]')
        right_pairs(session, label, state, source, rows)


def windows_words():
    """The refusals say what the pinned Windows source says. Neither of its files is compiled for the Mac."""
    for name, words in (('GridSelectionProcessor.cs', 'Formatting.ERRCOLON + "group " + empty.Title + " has no numeric observations."'),
                        ('GridSelectionProcessor.cs', 'Formatting.ERRCOLON + "group " + predictor.Title + " has no rows with both X and Y observations."')):
        source = (ROOT / 'FullEngine/Upstream/StatsDirectUI/UI' / name).read_text(encoding='utf-8-sig')
        check(words in source, f'{name} of the pinned Windows source refuses with {words}')


if __name__ == '__main__':
    session = Session()
    try:
        for part in (pairs, asked_again, other_ranges): part(session)
        windows_words()
    finally:
        session.finish()
    if failures: sys.exit(f'{failures} of {checks} checks failed: the pairs of X and Y in an analysis of covariance')
    print(f'PASS: {checks} checks of the pairs of X and Y in an analysis of covariance: each Y is paired with the X of its own row, a row without '
          'both values is left out, and the results are those of the same rows by group identifier; other rows are refused and asked for again')
