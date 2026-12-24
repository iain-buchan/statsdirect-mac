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
- does the same for Y outcomes with a missing value, which used to end the run too, and for grouped ranges.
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


def worksheet(columns, rows=3):
    """Columns (0-based) of the example's worksheet from row 2, as the form sends them (Grid/operation-data.mjs,
    worksheetInputFrom): every cell of the range, blank below the data, under the titles in row 1."""
    titles = [TITLES[c] for c in columns]
    cells = [[SUBJECTS[r][c] if r < len(SUBJECTS) else '' for r in range(rows)] for c in columns]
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
    got = strings(code('if (repeatFrame.MinRows != rows || repeatFrame.VariableCount != cols)', 'MessageBoxButtons.OK'))
    check(got == [TREATMENTS], f'FillFrameParameter2D refuses a repeat as here [got {got}]; {advice}')
    got = re.findall(r'frame\.Name \+?= ([^;]+);', code('case DataAcquisitionMode2D.BlockThenGroup:', 'default:'))
    check(got == ['string.Empty', '" ("', 'repeatFrame.Variables[c].Title', '", " + repeatFrame.Variables[c].Title', '")"'],
          f'FillFrameParameter2D names the repeats by their column titles, in parentheses [got {got}]; {advice}')
    nested = code('case DataAcquisitionMode2D.GroupThenBlock:', 'case DataAcquisitionMode2D.BlockThenGroup:')
    check(nested and '.Name' not in nested, f'FillFrameParameter2D gives nested groups no name; {advice}')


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
        check(limits == [(2, 100), (3, 3), (3, 3)], f'{how}: a later repeat asks for the first one\'s number of treatments [got {limits}]')

        def again(target, wrong, label): asked_again(session, operation, right, target, wrong, f'{how}, {label}')
        again(REPEATS[1], [(choose([3, 4]), TREATMENTS)], 'a treatment too few in the second repeat')
        again(REPEATS[1], [(choose([3, 4, 5, 6]), TREATMENTS)], 'a treatment too many in the second repeat')
        again(REPEATS[2], [(choose([6, 7]), TREATMENTS), (choose([5, 6, 7, 8]), TREATMENTS)], 'the wrong treatments twice in the last repeat')
        again(REPEATS[1], [(choose([3, 4, 5], rows=4), row_count(3, 4))], 'a row too many')
        again(REPEATS[1], [(choose([3, 4, 5], rows=2), row_count(3, 2))], 'a row too few')
        # Windows counts the rows first, so a repeat with both wrong is told of its rows, then of its treatments.
        again(REPEATS[1], [(choose([3, 4], rows=4), row_count(3, 4)), (choose([3, 4]), TREATMENTS)], 'rows and treatments both wrong')
    # Columns of different lengths, which the form's own answers never have (each is a full rectangle). The first repeat fixes the
    # rows of the later ones, so only its own refusal is about equal columns.
    uneven = {'source': 'Entered data', 'columns': [{'title': t, 'values': v} for t, v in (('a', ['1', '2', '3']), ('b', ['4', '5']), ('c', ['6', '7', '8']))]}
    again(REPEATS[1], [(uneven, row_count(3, 2, 3))], 'columns of different lengths')
    again(REPEATS[0], [(uneven, UNEQUAL)], 'columns of different lengths in the first repeat')


def covariance(session):
    """Windows drops the missing Y values and counts the rest (GetCellEqual with the number of X values)."""
    predictors = 'Select predictor (X) series — one column per group'
    first, second = 'Group 1: Y outcomes for Low', 'Group 2: Y outcomes for High'
    right = {predictors: series(Low=[1, 2, 3, 4, 5], High=[2, 3, 4, 5, 6]), first: series(Y1=[2, 3, 5, 7, 10]), second: series(Y2=[3, 6, 8, 11, 12])}
    def again(target, wrong, label): asked_again(session, 'GroupedCovariance', right, target, wrong, 'covariance, ' + label)
    again(first, [(series(Y1=[2, 3, '*', 7, 10]), row_count(5, 4))], 'a missing Y value')
    again(second, [(series(Y2=['', 6, 8, 11, 12]), row_count(5, 4)), (series(Y2=[3, 6, 8]), row_count(5, 3))], 'a missing Y value and a short range in the last group')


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
        for part in (repeats, covariance, grouped_ranges): part(session)
    finally:
        session.finish()
    if failures: sys.exit(f'{failures} of {checks} checks failed: selections that do not fit an earlier one')
    print(f'PASS: {checks} checks of selections that do not fit an earlier one: later repeats (treatments and rows), Y outcomes and grouped '
          'ranges are asked for again in the pinned Windows source\'s words and the run ends as if right first time; the help page\'s two-way '
          'example gives the page\'s report, with its Variables line')
