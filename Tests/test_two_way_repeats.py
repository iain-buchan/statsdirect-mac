"""A selection that does not fit an earlier one is asked for again, in Windows's words: a later repeat of a two-way analysis of
variance with repeated observations, the Y outcomes of an analysis of covariance and ranges chosen for groups by identifier.

Windows is the master. It makes these selections in StatsDirectUI/UI/GridSelectionProcessor.cs, which is not compiled here:
FullEngine/HostComplexData.cs and HostParameters.cs do that work on the Mac, with its words copied. This test
- compares those words, and the way the repeats are named in the report, with the pinned Windows source;
- runs the help page's example, whose report is the page's, with its Variables line. Up to Mac 1.2.11 that line gave the source
  of each repeat, such as "Repeats.xlsx / Data · rows 2–6; Repeats.xlsx / Data · rows 2–6";
- gives a later repeat the wrong treatments, the wrong rows or both, once and twice, from a worksheet and typed. That repeat
  alone is asked for again, and the run ends as one that was right the first time: the same report, values, history and record.
  Up to Mac 1.2.11 the wrong treatments ended the run ("Internal error: Every repeat must have the same treatments.");
- pairs the X and Y columns of an analysis of covariance by row, blanks and all, so that they give the figures of the same rows
  chosen by group identifier (each column was once closed up over its blanks first), and asks again for a Y range that does not fit.
"""
import html
import json
import re
import sys

from test_menu import ROOT, Session

WINDOWS = ROOT / 'FullEngine/Upstream/StatsDirectUI'
PAGE = ROOT / 'Content/Help/analysis_of_variance/two_way_replicate.htm'

TREATMENTS = ('You must have the same number of subjects and treatments for each repeat, mark missing data with an asterisk '
              'if they are at the end of a column')
TAIL = '.\r\n\r\nSelect matching row ranges, checking their first and last rows and any blank or hidden rows.'
UNEQUAL = 'All columns must have equal length. Use * for missing observations.'   # the Mac's own: no earlier selection fixes the rows


def row_count(required, fewest, most=None):
    provided = f'{fewest} rows' if most is None else f'{fewest} to {most} rows per column'
    return f'Error: each selected column must provide {required} data rows. This selection provides {provided}{TAIL}'


# The help page's example: clotting times of three subjects (rows) under three treatments, repeated three times.
TITLES = [f'T{treatment} (rep {repeat})' for repeat in (1, 2, 3) for treatment in (1, 2, 3)]
SUBJECTS = [['9.8', '9.9', '11.3', '10.1', '9.5', '10.7', '9.8', '10.0', '10.7'],
            ['9.2', '9.1', '10.3', '8.6', '9.1', '10.7', '9.2', '9.4', '10.2'],
            ['8.4', '8.6', '9.8', '7.9', '8.0', '10.1', '8.0', '8.0', '10.1']]
REPEATS = [f'Repeat {repeat}: subjects in rows, treatments in columns' for repeat in (1, 2, 3)]

checks = failures = 0


def check(condition, label):
    global checks, failures
    checks += 1
    if not condition:
        failures += 1
        print('FAIL:', label)


def text(markup):
    return ' '.join(html.unescape(re.sub(r'<[^>]+>', ' ', markup)).split())


def worksheet(columns, rows=3, below=''):
    """Columns (0-based) of the example's worksheet from row 2, as the form sends them (Grid/operation-data.mjs,
    worksheetInputFrom): every cell of the range, blank or `below` under the data, and the titles in row 1."""
    titles = [TITLES[c] for c in columns]
    cells = [[SUBJECTS[r][c] if r < len(SUBJECTS) else below for r in range(rows)] for c in columns]
    return {'source': f'Test workbook / ANOVA · rows 2–{rows + 1}', 'preserveRows': True,
            'range': {'firstRow': 2, 'lastRow': rows + 1, 'columns': list(columns)},
            'columns': [{'title': title, 'values': values} for title, values in zip(titles, cells)],
            'worksheet': {'workbook': 'Test workbook', 'workbookPath': '/tmp/Test workbook.xlsx', 'sheet': 0, 'sheetName': 'ANOVA',
                          'hasTitle': True, 'titles': titles}}


def typed(columns, rows=3):
    """The same columns typed into the form's table, which sends them as deep as its last filled row (Grid/entry-table.mjs)."""
    return {'source': 'Entered data', 'preserveRows': True,
            'columns': [{'title': TITLES[c], 'values': [SUBJECTS[r][c] if r < len(SUBJECTS) else '9.9' for r in range(rows)]} for c in columns]}


def series(**columns):
    return {'source': 'Entered data', 'preserveRows': True,
            'columns': [{'title': title, 'values': [str(v) for v in values]} for title, values in columns.items()]}


def drive(session, operation, answers):
    """Run an analysis, giving each prompt named in `answers` the next of its answers and every other prompt its default. Returns
    the last state, and the named prompts in the order they were asked."""
    id, state = session.start(operation)
    given, asked = {}, []
    try:
        for _ in range(60):
            if state.get('state') != 'input': break
            p = state['prompt']
            key = p.get('name') if p.get('name') in answers else p.get('prompt')
            if key in answers:
                asked.append(p)
                if given.get(key, 0) == len(answers[key]): break   # asked again when nothing is left to say
                value = answers[key][given.get(key, 0)]
                given[key] = given.get(key, 0) + 1
            elif p['kind'] == 'fields': value = {f['name']: f['defaultValue'] for f in p['fields']}
            elif p['kind'] == 'boolean': value = False
            else: value = p['defaultValue']
            session.request(action='answer', id=id, token=state['token'], value=value)
            state = session.wait(id)
        return state, asked
    finally:
        session.close(id)


def result(state):
    """What a finished run leaves: its report, values, history and record (without the time of the run); None if it did not finish."""
    if state.get('state') != 'complete': return None
    record = json.loads(state['record'])
    del record['run']
    return state['html'], state['values'], state['history'], record


def asked_again(session, operation, right, target, wrong, label):
    """`right` answers every prompt; `wrong` lists the (answer, refusal) pairs that `target` is given first."""
    straight, _ = drive(session, operation, {key: [value] for key, value in right.items()})
    check(straight.get('state') == 'complete', f'{label}: the run with nothing wrong completes [got {straight.get("state")}: {straight.get("error")}]')
    answers = {key: [value] for key, value in right.items()}
    answers[target] = [answer for answer, _ in wrong] + answers[target]
    state, asked = drive(session, operation, answers)
    expected = [(key, message) for key in right for message in [None] + [m for _, m in wrong if key == target]]
    got = [(p.get('name') if p.get('name') in right else p.get('prompt'), p.get('error')) for p in asked]
    check(got == expected, f'{label}: {target!r} alone is asked for again, with Windows\'s words\n  expected {expected}\n  got      {got}')
    check(state.get('state') == 'complete' and result(state) == result(straight),
          f'{label}: the run ends as the one that was right the first time [got {state.get("state")}: {state.get("error")}]')


def windows_source():
    """The words above are the pinned source's, and it names the frame that the report's Variables line prints as the Mac does."""
    source = (WINDOWS / 'UI/GridSelectionProcessor.cs').read_text(encoding='utf-8-sig')
    def code(start, end):
        at = source.find(start)
        return source[at:source.find(end, at)] if at >= 0 else ''
    strings = lambda part: [json.loads(s) for s in re.findall(r'"(?:[^"\\]|\\.)*"', part)]
    advice = 'the words or the code changed on Windows: bring FullEngine/HostComplexData.cs and HostParameters.cs level, then this test'
    error = re.search(r'const string ERRCOLON = ("[^"]*");', (WINDOWS / 'Utilities/Formatting.cs').read_text(encoding='utf-8-sig'))
    words = strings(code('string providedRows = allEqualLength', 'MessageBoxButtons.OK'))
    if error and len(words) == 6:
        rows, to, per_column, must, provides, tail = words
        begin = json.loads(error[1]) + must + '3' + provides
        got = begin + '4' + rows + tail, begin + '2' + to + '3' + per_column + tail
    else: got = words
    check(got == (row_count(3, 4), row_count(3, 2, 3)), f'GetCellEqual refuses a number of rows as here [got {got}]; {advice}')
    got = strings(code('string unusableGroup = ', 'MessageBoxButtons.OK'))
    check(''.join(got) == NO_PAIRS[len('Error: '):] % '' and got[0] == 'group ', f'Gidxyr refuses a group without a complete pair as here [got {got}]; {advice}')
    got = strings(code('if (repeatFrame.MinRows != rows || repeatFrame.VariableCount != cols)', 'MessageBoxButtons.OK'))
    check(got == [TREATMENTS], f'ReadRepeats refuses a repeat as here [got {got}]; {advice}')
    whole = code('private DataFrame2D ReadRepeats(', 'private DataFrame ReadRepeatedObservations(')
    got = re.findall(r'frame\.Name \+?= ([^;]+);', whole)
    check(got == ['" (" + string.Join(", ", repeatFrame.Variables.Select(variable => variable.Title)) + ")"'] and 'Name = string.Empty' in whole,
          f'ReadRepeats names the repeats by their column titles, in parentheses [got {got}]; {advice}')
    nested = code('case DataAcquisitionMode2D.GroupThenBlock:', 'case DataAcquisitionMode2D.BlockThenGroup:')
    check(nested and '.Name' not in nested, f'FillFrameParameter2D gives nested groups no name; {advice}')
    check('AskForCells(0, DataAcquisitionMode.NumericReplaceMissing, 1, 90,' in nested, f'FillFrameParameter2D reads 1 to 90 sub-groups, whose blank ends it cuts; {advice}')
    read = code('private DataFrame ReadRepeatedObservations(', '}')
    check('DataAcquisitionMode.NumericPreserveRows, GroupIdentifierMode.GroupIdentifier, 2, 200,' in read, f'ReadRepeatedObservations reads 2 to 200 treatments and keeps their rows; {advice}')


def repeats(session):
    operation = 'ReplicateTwoWay'
    page = re.search(r'Two way randomized block analysis of variance with repeated observations Variables: .*? P = 0\.0771', text(PAGE.read_text(encoding='utf-8')))
    check(page and '(T1 (rep 1), T2 (rep 1), T3 (rep 1)) (T1 (rep 2), T2 (rep 2), T3 (rep 2)) (T1 (rep 3), T2 (rep 3), T3 (rep 3))' in page[0],
          'the help page prints the example\'s report, with each repeat\'s titles in parentheses')
    for how, choose in (('worksheet', worksheet), ('typed', typed)):
        right = {'Number of repeats': {'n': 3}, REPEATS[0]: choose([0, 1, 2]), REPEATS[1]: choose([3, 4, 5]), REPEATS[2]: choose([6, 7, 8])}
        state, asked = drive(session, operation, {key: [value] for key, value in right.items()})
        report = text(state.get('html') or '')
        check(page and report == page[0], f'{how}: the report is the help page\'s\n  page   {page and page[0]}\n  report {report}')
        limits = [(p.get('minColumns'), p.get('maxColumns')) for p in asked if p['kind'] == 'grid']
        check(limits == [(2, 200), (3, 3), (3, 3)], f'{how}: a later repeat asks for the first one\'s number of treatments [got {limits}]')
        check([bool(p.get('clearSelection')) for p in asked if p['kind'] == 'grid'] == [False, True, True], f'{how}: as on Windows, a later repeat starts with no column chosen')

        def again(target, wrong, label): asked_again(session, operation, right, target, wrong, f'{how}, {label}')
        again(REPEATS[1], [(choose([3, 4]), TREATMENTS)], 'a treatment too few in the second repeat')
        again(REPEATS[1], [(choose([3, 4, 5, 6]), TREATMENTS)], 'a treatment too many in the second repeat')
        again(REPEATS[2], [(choose([6, 7]), TREATMENTS), (choose([5, 6, 7, 8]), TREATMENTS)], 'the wrong treatments twice in the last repeat')
        longer = (lambda columns, rows: worksheet(columns, rows, below='*')) if choose is worksheet else choose
        again(REPEATS[1], [(longer([3, 4, 5], rows=4), row_count(3, 4))], 'a row too many')
        again(REPEATS[1], [(choose([3, 4, 5], rows=2), row_count(3, 2))], 'a row too few')
        # Windows counts the rows first, so a repeat with both wrong is told of its rows, then of its treatments.
        again(REPEATS[1], [(longer([3, 4], rows=4), row_count(3, 4)), (choose([3, 4]), TREATMENTS)], 'rows and treatments both wrong')
        # A repeat without a number is asked for again (Windows 5.4.22). The analysis went on without it, and the report named it.
        nothing = choose([3, 4, 5])
        for column in nothing['columns']: column['values'] = ['*'] * 3
        for target in REPEATS[:2]: again(target, [(nothing, 'You must select numerical data for this function')], f'no data in {target[:8]}')
        if choose is worksheet:
            for column in nothing['columns']: column['values'] = [''] * 3
            again(REPEATS[2], [(nothing, 'You must select numerical data for this function')], 'empty cells for the last repeat')
    # The repeats need not end at the same row where the cells below are empty, whichever goes further (Windows 5.4.22, EndTogetherChecks).
    def chosen(*rows): return {'Number of repeats': [{'n': 3}], **{REPEATS[i]: [worksheet([3 * i, 3 * i + 1, 3 * i + 2], n)] for i, n in enumerate(rows)}}
    exact = result(drive(session, operation, chosen(3, 3, 3))[0])
    for rows in ((3, 5, 3), (5, 3, 3), (3, 3, 6), (6, 5, 3), (4, 6, 3), (6, 4, 3)):
        state, asked = drive(session, operation, chosen(*rows))
        got = result(state)
        check(got and exact and not any(p.get('error') for p in asked) and (got[0], got[1], got[3]) == (exact[0], exact[1], exact[3]),
              f'repeats of {rows} rows, empty after the third, give the results, report and record of three rows [got {state.get("state")}: {state.get("error")}, {[p.get("error") for p in asked]}]')
    # Columns of different lengths, which the form's own answers never have (each is a full rectangle). The first repeat fixes the
    # rows of the later ones, so only its own refusal is about equal columns.
    uneven = {'source': 'Entered data', 'columns': [{'title': t, 'values': v} for t, v in (('a', ['1', '2', '3']), ('b', ['4', '5']), ('c', ['6', '7', '8']))]}
    again(REPEATS[1], [(uneven, row_count(3, 2, 3))], 'columns of different lengths')
    again(REPEATS[0], [(uneven, UNEQUAL)], 'columns of different lengths in the first repeat')


GROUPS = [f'Group {group}: one column per subgroup' for group in (1, 2)]


def nested_groups(session):
    """Each group of a nested analysis is a selection of its own, whose columns end where their data do, as on Windows. The rows below
    them once stayed in the record and the R script, and a blank column among the others stopped the run."""
    def group(rows, **columns): return sheet(**{title: values + [''] * (rows - len(values)) for title, values in columns.items()})
    first, second = dict(A1=[1, 2, 3], A2=[2, 3, 5]), dict(B1=[4, 5, 7], B2=[6, 7, 9, 8])
    def ran(a, b):
        state, asked = drive(session, 'TwoWayNested', {GROUPS[0]: [a], GROUPS[1]: [b]})
        return result(state), asked, state
    right, asked, _ = ran(group(3, **first), group(4, **second))
    check(right is not None and [(p.get('minColumns'), p.get('maxColumns')) for p in asked] == [(1, 90), (1, 90)], f'nested groups take 1 to 90 sub-groups [got {[(p.get("minColumns"), p.get("maxColumns")) for p in asked]}]')
    def kept(run): return run and (run[0], run[1], [i.get('value') for i in run[3]['inputs']])
    frames = kept(right) and kept(right)[2][0]['frames']
    check(frames and [len(c['values']) for f in frames for c in f] == [3, 3, 3, 4], f'each sub-group is recorded to its own last value [got {frames}]')
    for how, a, b in (('40 rows past the data', group(44, **first), group(44, **second)),
                      ('with a blank column among the sub-groups', group(44, **first, A3=[]), group(44, **second))):
        got, _, state = ran(a, b)
        check(kept(got) == kept(right), f'nested groups selected {how} give the results, report and record of the data alone [got {state.get("state")}: {state.get("error")}]')
    single, _, state = ran(group(3, A1=[1, 2, 3]), group(4, **second))
    check(single is not None, f'a group can have a single sub-group [got {state.get("state")}: {state.get("error")}]')
    asked_again(session, 'TwoWayNested', {GROUPS[0]: group(3, **first), GROUPS[1]: group(4, **second)}, GROUPS[1],
                [(group(4, B1=[], B2=[]), 'Enter at least one observation.')], 'nested groups, a group without data')


PREDICTORS = 'Select predictor (X) series — one column per group'
NO_PAIRS = 'Error: group %s has no rows with both X and Y observations.'
NO_NUMBERS = 'Error: group %s has no numeric observations.'


def sheet(first=2, **columns):
    """Columns of one worksheet from row `first`, as the form sends them: every cell of the range, blank or not."""
    rows = max(len(values) for values in columns.values())
    cells = {title: [str(v) for v in values] + [''] * (rows - len(values)) for title, values in columns.items()}
    return {'source': f'Bone.xlsx / Data · rows {first}–{first + rows - 1}', 'preserveRows': True,
            'range': {'firstRow': first, 'lastRow': first + rows - 1, 'columns': list(range(len(cells)))},
            'columns': [{'title': title, 'values': values} for title, values in cells.items()],
            'worksheet': {'workbook': 'Bone.xlsx', 'workbookPath': '/tmp/Bone.xlsx', 'sheet': 0, 'sheetName': 'Data', 'hasTitle': first == 2,
                          'titles': list(cells)}}


def covariance(session):
    """X and Y in separate columns are paired by row: they give the figures of the same rows chosen by group identifier."""
    outcomes = ('Group 1: Y outcomes for Low', 'Group 2: Y outcomes for High')
    def by_column(x1, y1, x2, y2, make=sheet):
        return {PREDICTORS: [make(Low=x1, High=x2)], outcomes[0]: [make(Y1=y1)], outcomes[1]: [make(Y2=y2)]}
    def by_identifier(x1, y1, x2, y2):
        pairs = [(x, y, group) for group, xs, ys in (('Low', x1, y1), ('High', x2, y2)) for x, y in zip(xs, ys)]
        frame = series(X=[p[0] for p in pairs]); frame.update(layout='long', groupIdentifiers=series(G=[p[2] for p in pairs])['columns'],
                                                              outcomeColumns=series(Y=[p[1] for p in pairs])['columns'])
        return {'layoutCovariance': ['identifiers'], 'gcd': [frame]}
    def figures(state):
        if state.get('state') != 'complete': return None
        return re.findall(r'-?\d+(?:\.\d+)?(?:E[-+]\d+)?', re.sub(r'\b(?:Low|High|G_Low|G_High|Y1|Y2|rows? \d+(?:–\d+)?)\b', ' ', text(state['html']).split('Source of Variation', 1)[-1]))
    x2, y2 = [2, 3, 4, 5, 6, 7], [3, 6, 8, 11, 12, 15]
    cases = {'complete columns': ([1, 2, 3, 4, 5, 6], [2, 3, 5, 7, 10, 12]),
             'a blank X value': ([1, 2, '', 4, 5, 6], [2, 3, 5, 7, 10, 12]),
             'a blank Y value': ([1, 2, 3, 4, 5, 6], [2, 3, '', 7, 10, 12]),
             'blanks in different rows of X and Y': ([1, 2, '', 4, 5, 6], [2, 3, 5, 7, '', 12]),
             'missing values marked *': ([1, 2, '*', 4, 5, 6], [2, 3, 5, 7, '*', 12]),
             'a blank last Y value': ([1, 2, 3, 4, 5, 6], [2, 3, 5, 7, 10, '']),
             'a blank first X value': (['', 2, 3, 4, 5, 6], [2, 3, 5, 7, 10, 12])}
    seen = set()
    for label, (x1, y1) in cases.items():
        expected = figures(drive(session, 'GroupedCovariance', by_identifier(x1, y1, x2, y2))[0])
        check(expected and len(expected) > 10, f'covariance by group identifier, {label}: the run finishes')
        seen.add(tuple(expected or ()))
        for name, make in (('worksheet', sheet), ('typed', series)):
            state, asked = drive(session, 'GroupedCovariance', by_column(x1, y1, x2, y2, make))
            check(figures(state) == expected, f'covariance, {name} columns, {label}: the figures are those of the same rows by group identifier: {figures(state)} {expected}')
            check([p.get('error') for p in asked] == [None] * 3, f'covariance, {name} columns, {label}: no selection is asked for again')
            check([bool(p.get('clearSelection')) for p in asked] == [False, True, True], f'covariance, {name} columns, {label}: each Y selection starts with no column chosen')
    # A blank X and a blank Y in the same row leave the same rows, and * is a blank.
    check(len(seen) == 5, f'the cases that leave different rows give different figures: {len(seen)}')
    # The rows offered for Y are those of its X column to the last value, wherever they stand, and a longer range may end in blank cells.
    x1, y1 = cases['a blank X value']
    state, asked = drive(session, 'GroupedCovariance', {PREDICTORS: [sheet(5, Low=x1 + [''] * 4, High=x2 + [8, 9, 10, 11])], outcomes[0]: [sheet(5, Y1=y1 + [''] * 3)], outcomes[1]: [sheet(5, Y2=y2 + [16, 18, 20, 22])]})
    check(state.get('state') == 'complete' and [(p['length'], p.get('matchedRows')) for p in asked[1:]] == [(6, {'first': 5, 'last': 10}), (10, {'first': 5, 'last': 14})],
          f'covariance: the rows offered for Y are the rows of X: {[(p["length"], p.get("matchedRows")) for p in asked[1:]]}')
    right = {key: value[0] for key, value in by_column(x1, y1, x2, y2).items()}
    def again(target, wrong, label): asked_again(session, 'GroupedCovariance', right, target, wrong, 'covariance, ' + label)
    again(outcomes[0], [(sheet(Y1=y1[:5]), row_count(6, 5)), (sheet(Y1=y1 + [13]), row_count(6, 7))], 'a row of Y too few, then one too many')
    again(outcomes[1], [(sheet(Y2=['', '*', '', '', '', '']), NO_PAIRS % 'High')], 'a Y column without a number')
    again(outcomes[0], [(sheet(Y1=['', '', 5, '', '', '']), NO_PAIRS % 'Low')], 'Y values only where X is blank')
    # As many rows, but one row down: every value would stand beside the wrong X value.
    again(outcomes[0], [(sheet(3, Y1=y1), 'Error: column A provides data from rows 3 to 8. Each selected column must provide data from rows 2 to 7.\r\n\r\n'
                                          'Select matching row ranges, checking their first and last rows and any blank or hidden rows.')], 'Y values one row down')
    # Cancel at a Y selection ends the analysis; it does not go on with the groups read so far.
    for replicates in (False, True):
        id, state = session.start('GroupedCovariance')
        given = {'layoutCovariance': 'columns', PREDICTORS: series(A=[1, 2, 3], B=[2, 3, 4], C=[1, 3, 5]), 'Use Y replicates': replicates,
                 'Group 1: Y outcomes for A': series(Y=[2, 3, 5]), 'Group 1: one column of Y replicates for each X value': series(a=[2, 3], b=[3, 4], c=[5, 6])}
        for _ in range(6):
            p = state['prompt']; key = p.get('name') if p.get('name') in given else p.get('prompt')
            if key not in given: break
            session.request(action='answer', id=id, token=state['token'], value=given[key]); state = session.wait(id)
        at = state['prompt']['prompt']; session.request(action='cancel', id=id); state = session.wait(id)
        check(at.startswith('Group 2:') and state.get('state') == 'cancelled' and not state.get('html'), f'covariance: Cancel at "{at}" ends the analysis: {state.get("state")}')
    again(PREDICTORS, [(sheet(Low=['', '*', '', '', '', ''], High=x2), NO_NUMBERS % 'Low')], 'an X column without a number')


def grouped_ranges(session):
    """Data and outcomes chosen apart from their group identifiers must have as many rows; the columns of one role are one selection."""
    def ranges(data, identifiers, outcomes=()):
        columns = [('data', data), ('id', identifiers), *(('outcome', y) for y in outcomes)]
        slices = [{'role': role, 'column': i, 'sheetIndex': 0, 'sheetName': 'Data', 'firstRow': 1, 'lastRow': len(values), 'hasTitle': False}
                  for i, (role, values) in enumerate(columns)]
        named = [{'title': f'{role} {i}', 'values': [str(v) for v in values]} for i, (role, values) in enumerate(columns)]
        return {'source': 'Fixture.xlsx / Data · groups by identifier', 'preserveRows': True, 'layout': 'long', 'slices': slices,
                'columns': named[:1], 'groupIdentifiers': named[1:2], **({'outcomeColumns': named[2:]} if outcomes else {}),
                'worksheet': {'workbook': 'Fixture.xlsx', 'sheet': 0, 'sheetName': 'Data'}}
    groups, values = list('aaabbb'), [1, 2, 4, 3, 5, 6]
    asked_again(session, 'TUnpaired', {'data': ranges(values, groups)}, 'data', [(ranges(values[:5], groups), row_count(6, 5))], 'grouped ranges, a row too few')
    x, y, z = [1, 2, 3, 1, 2, 3], [2, 3, 5, 3, 6, 8], [3, 4, 6, 4, 7, 9]
    asked_again(session, 'GroupedCovariance', {'layoutCovariance': 'identifiers', 'gcd': ranges(x, groups, [y, z])}, 'gcd',
                [(ranges(x, groups, [y, z[:5]]), row_count(6, 5, 6)), (ranges(x[:4], groups, [y, z]), row_count(6, 4))], 'grouped ranges, uneven outcomes, then a short predictor')


if __name__ == '__main__':
    windows_source()
    session = Session()
    try:
        for part in (repeats, nested_groups, covariance, grouped_ranges): part(session)
    finally:
        session.finish()
    if failures: sys.exit(f'{failures} of {checks} checks failed: selections that do not fit an earlier one')
    print(f'PASS: {checks} checks of selections that do not fit an earlier one: later repeats (treatments and rows), Y outcomes and grouped '
          'ranges are asked for again in the pinned Windows source\'s words and the run ends as if right first time; the help page\'s two-way '
          'example gives the page\'s report, with its Variables line; nested groups end where their data do')
