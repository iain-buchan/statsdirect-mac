"""Row-matched columns must come from the rows of the selection they are matched to (Windows 5.3.35: 6d5d97ee, a7dbfbfb,
69d0f55c and 03af52b6; Windows 5.3.36: ca83bf01).

A port of Windows's PredictorRowCounts, PredictorRows and PairedColumnRows checks (tests/DataSelection/MixedSelectionChecks.cs) to
the Mac operation host. An analysis reads some selections row by row beside an earlier one: its template names the selection whose
length they must have (x for y, weights, exposure, events or deaths for times, totals, strata, groups, case-control indicators,
the counts of each study of a meta-analysis, the labels of plotted values). A range one row out can pass a count with every
value beside the wrong row. So each such column must provide as many data rows as that selection has and, where the worksheet rows
of both are known, data from the same rows, compared by number on any sheet or workbook; where either is unknown (typed data, among
others) the count alone decides. Otherwise the prompt is asked again with Windows's words:
- the predictors that may be coded, in multiple linear, logistic, Poisson, Cox and conditional logistic regression
  (HostParameters.CheckPredictorRows, ahead of ReadFrame): for each column in the order chosen, the count
  (Formatting.PredictorRowCountMessage), then the rows (Formatting.PredictorRowsMessage), before any reference-category question;
- every other matched selection (in HostParameters.Parse, after reading): the count (HostParameters.RowCountMessage, the words of
  Windows's GridSelectionProcessor.GetCellEqual), then the rows (Formatting.SelectedRowsMessage). In 5.3.35 these were the other row-matched columns of those five regressions; since 5.3.36
  they are every selection that a template matches to an earlier one: 148 selections of 69 analyses, with no list of analyses.

The Mac differs from Windows where its worksheet does:
- One answer has one row range for every column chosen, so a second predictor cannot be a row out from the first; a range one row
  out names the first column chosen.
- The column names are the worksheet's header row, never read from a selected range. As in the run record, a range starting
  directly under the header row counts it in as the column's heading, so the message names row 1 as the heading there, as Windows
  does for a selection that includes its heading row. Windows's case of a first value read as a heading in a range a row too long
  is, on the Mac, a range a row lower.
- Where rows are hidden (since Mac 1.3.0) the answer lists the visible rows that its values came from.
- Typed predictors have no worksheet column to name, so their count is refused as any other selection's (HostParameters.RowCountMessage),
  also before any coding question.
The fixture is Windows's (A = Group, text; B = Dose; C = Outcome), under titles in row 1, with D = totals and E = a 0/1 indicator.
"""
import hashlib
import json
import re
import sys

from test_menu import ROOT, Session

TAIL = '\r\n\r\nSelect matching row ranges, checking their first and last rows and any blank or hidden rows.'

# Worksheet rows 1 to 8 of each fixture column (Windows's PredictorRows fixture, with D and E for the other row-matched columns).
FIXTURE = {
    0: ['Group', 'A', 'B', 'A', 'B', 'C', 'A', 'B'],
    1: ['Dose', '1.5', '2.5', '3.5', '4.5', '5.5', '6.5', '7.5'],
    2: ['Outcome', '3', '7', '12', '5', '8', '14'],
    3: ['Total', '10', '12', '14', '11', '13', '15'],
    4: ['Case', '1', '0', '1', '0', '1', '0'],
}
checks = failures = 0


def check(condition, label):
    global checks, failures
    checks += 1
    if not condition:
        failures += 1
        print('FAIL:', label)


def span(first, last):
    return f'row {first}' if first == last else f'rows {first} to {last}'


def rows_message(column, first, last, required_first=2, required_last=7, kind='predictor column', heading=None):
    read = f' (row {heading} was read as its heading)' if heading else ''
    return (f'Error: column {column} provides data from {span(first, last)}{read}. '
            f'Each {kind} must provide data from {span(required_first, required_last)}.' + TAIL)


def selected_message(column, first, last, required_first=2, required_last=7, heading=None):
    return rows_message(column, first, last, required_first, required_last, 'selected column', heading)


def count_message(column, actual, required):
    rows = lambda n: f'{n} data row' if n == 1 else f'{n} data rows'
    return f'Error: column {column} provides {rows(actual)}. Each predictor column must provide {rows(required)}.' + TAIL


def selected_count_message(fewest, most=None, required=6):
    provided = f'{fewest} rows' if most is None else f'{fewest} to {most} rows per column'
    return f'Error: each selected column must provide {required} data rows. This selection provides {provided}.' + TAIL


def worksheet(columns, first, last, has_title=True, sheet='Data', workbook='Fixture.xlsx'):
    """The form's answer for worksheet columns (0-based) over 1-based rows first..last, as operation-data.mjs worksheetInputFrom
    sends it: every cell of the range, blank beyond the end of a column, under the header row's title."""
    def cells(column):
        return [FIXTURE[column][r - 1] if r - 1 < len(FIXTURE[column]) else '' for r in range(first, last + 1)]
    titles = [FIXTURE[c][0] if has_title else f'Column {c + 1}' for c in columns]
    return {'source': f'{workbook} / {sheet} · rows {first}–{last}', 'preserveRows': True,
            'columns': [{'title': title, 'values': cells(c)} for title, c in zip(titles, columns)],
            'range': {'firstRow': first, 'lastRow': last, 'columns': list(columns)},
            'worksheet': {'workbook': workbook, 'workbookPath': '/tmp/' + workbook, 'sheet': 0, 'sheetName': sheet,
                          'hasTitle': has_title, 'titles': titles}}


def typed(*columns):
    return {'source': 'Entered data', 'preserveRows': True,
            'columns': [{'title': title, 'values': list(values)} for title, values in columns]}


def worksheet_slices(*parts):
    """One area for each column: (column, first row, last row, whether its first cell is its heading) and, where rows are hidden, which."""
    slices, columns = [], []
    for column, first, last, title, *hidden in parts:
        cells = FIXTURE[column] + [''] * last
        rows = [r for r in range(first + int(title), last + 1) if not hidden or r not in hidden[0]]
        slices.append({'column': column, 'firstRow': first, 'lastRow': last, 'hasTitle': title, **({'visibleRows': rows} if hidden else {})})
        columns.append({'title': cells[first - 1] if title else cells[0], 'values': [cells[r - 1] for r in rows]})
    return {'source': 'Fixture.xlsx / Data · 2 areas', 'preserveRows': True, 'slices': slices, 'columns': columns,
            'worksheet': {'workbook': 'Fixture.xlsx', 'workbookPath': '/tmp/Fixture.xlsx', 'sheet': 0, 'sheetName': 'Data'}}


OUTCOME = worksheet([2], 2, 7)
INDICATOR = worksheet([4], 2, 7)
DOSE = worksheet([1], 2, 7)


def other_workbook(column):
    """Column's values in rows 11 to 16 of another workbook, without a header row there."""
    answer = worksheet([column], 11, 16, workbook='other.xlsx', sheet='Sheet1')
    answer['columns'][0]['values'] = FIXTURE[column][1:7]
    return answer


def answer_until(session, operation, answers, target, label):
    """Start the analysis, answer its prompts from `answers` by name (the rest by default) and give answers[target] for `target`;
    return the state that follows."""
    id, state = session.start(operation)
    try:
        for _ in range(60):
            if state.get('state') != 'input':
                raise AssertionError(f'{label}: {operation} ended before {target}: {state.get("state")} {state.get("error")}')
            p = state['prompt']
            name = p.get('name')
            if name in answers: value = answers[name]
            elif p['kind'] == 'option': value = p.get('defaultValue') or p['options'][0]['value']
            elif p['kind'] == 'boolean': value = False
            elif p['kind'] == 'confidence': value = p['defaultValue']
            elif p.get('defaultValue') is not None: value = p['defaultValue']
            elif p.get('skip'): value = {'skip': True}
            else: raise AssertionError(f'{label}: unanswered {p}')
            if p.get('error'):
                raise AssertionError(f'{label}: {name} refused before {target}: {p["error"]!r}')
            session.request(action='answer', id=id, token=state['token'], value=value)
            state = session.wait(id)
            if name == target:
                return state
        raise AssertionError(f'{label}: no {target} prompt')
    finally:
        session.close(id)


def refused(session, operation, answers, target, expected, label):
    after = answer_until(session, operation, answers, target, label)
    p = after.get('prompt') or {}
    got = p.get('error')
    check(after.get('state') == 'input' and p.get('name') == target and got == expected,
          f'{label} is refused with {expected!r} [got {after.get("state")}, {p.get("name") or p.get("title")}: {got!r}]')
    check(p.get('title') != 'Reference category', f'{label} is refused before any reference-category question')


def accepted(session, operation, answers, target, label, coded=None):
    """Accepted: the analysis goes on to another prompt, with no error, or completes. Being asked again, failing (any exception
    other than ArgumentException) or being cancelled is not acceptance."""
    after = answer_until(session, operation, answers, target, label)
    p = after.get('prompt') or {}
    went_on = after.get('state') == 'input' and p.get('name') != target and not p.get('error')
    check(went_on or after.get('state') == 'complete',
          f'{label} is accepted [got {after.get("state")}, {p.get("name") or p.get("title")}: {p.get("error") or after.get("error")!r}]')
    if coded:
        check(p.get('title') == 'Reference category' and p.get('prompt') == f'Choose the reference category for {coded}',
              f'{label} goes on to the reference category for {coded} [got {p.get("title")}: {p.get("prompt")}]')


def predictors():
    """PredictorRowCounts and PredictorRows, in multiple linear regression."""
    session, op = Session(), 'MultipleLinearRegression'
    def refuse(outcome, answer, expected, label): refused(session, op, {'outcome': outcome, 'predictors': answer}, 'predictors', expected, label)
    def accept(outcome, answer, label, coded=None): accepted(session, op, {'outcome': outcome, 'predictors': answer}, 'predictors', label, coded)
    # A range one row out, refused before the question about Group's reference category.
    refuse(worksheet([2], 2, 7, has_title=False), worksheet([0], 1, 6, has_title=False), rows_message('A', 1, 6),
           'the column names read as data in a range a row short (no header row)')
    refuse(OUTCOME, worksheet([0], 3, 8), rows_message('A', 3, 8), 'a text column a row lower')
    refuse(OUTCOME, worksheet([1], 3, 8), rows_message('B', 3, 8), 'numbers a row lower')
    refuse(OUTCOME, worksheet([1, 0], 3, 8), rows_message('B', 3, 8), 'two columns a row lower name the first chosen')
    # A range directly under the header row counts it in as its heading, as Windows names a heading read from row 1.
    refuse(worksheet([1], 3, 8), worksheet([0], 2, 7), rows_message('A', 2, 7, 3, 8, heading=1),
           'a column under the header row, a row higher than its outcome')
    # The count comes first, with Windows's words, also before any coding question.
    refuse(OUTCOME, worksheet([0, 1], 2, 6), count_message('A', 5, 6), 'a range a row short')
    refuse(OUTCOME, worksheet([1], 2, 8), count_message('B', 7, 6), 'a range a row long')
    # Windows's case: a stray one-cell area as a predictor (singular words).
    refuse(OUTCOME, worksheet([1], 8, 8), count_message('B', 1, 6), 'a one-cell predictor area')
    refuse(worksheet([2], 2, 2), worksheet([1], 3, 3), rows_message('B', 3, 3, 2, 2), 'a one-row predictor a row lower than its outcome')
    # The outcome's rows.
    accept(OUTCOME, worksheet([0, 1], 2, 7), 'predictors in the outcome\'s rows under the header row', coded='Group')
    accept(worksheet([2], 2, 7, has_title=False), worksheet([0, 1], 2, 7, has_title=False),
           'predictors in the outcome\'s rows without a header row', coded='Column 1')
    # Rows are compared by number, on any sheet or workbook.
    accept(worksheet([2], 2, 7, sheet='OtherSheet'), DOSE, 'a predictor in the rows of an outcome on another sheet')
    refuse(other_workbook(2), DOSE, rows_message('B', 2, 7, 11, 16, heading=1),
           'a predictor in other rows than an outcome in another workbook')
    # Where the rows of the outcome or of the predictors are unknown, the count alone decides.
    accept(typed(('Outcome', FIXTURE[2][1:])), worksheet([1], 3, 8), 'a predictor matched to a typed outcome')
    accept(OUTCOME, typed(('Group', FIXTURE[0][1:7]), ('Dose', FIXTURE[1][1:7])), 'typed predictors matched to a worksheet outcome',
           coded='Group')
    refuse(OUTCOME, typed(('Group', FIXTURE[0][1:6]), ('Dose', FIXTURE[1][1:6])),
           'Error: each selected column must provide 6 data rows. This selection provides 5 rows.' + TAIL, 'typed predictors a row short')
    # An answer without columns keeps its words.
    after = answer_until(session, op, {'outcome': OUTCOME, 'predictors': {**DOSE, 'columns': []}}, 'predictors', 'no columns')
    check((after.get('prompt') or {}).get('error') == 'Choose worksheet columns or enter data in the table.',
          f'an answer without columns keeps its message [got {(after.get("prompt") or {}).get("error")!r}]')
    # An aligned analysis runs to the end.
    session.run(op, {'outcome': OUTCOME, 'predictors': DOSE})
    check(True, 'an aligned numeric predictor completes the analysis')
    # The predictors of the other four, against the selection each is matched to.
    for op4, earlier in [
            ('LogisticRegression', {'total': worksheet([3], 2, 7), 'response': INDICATOR}),
            ('PoissonRegression', {'response': OUTCOME}),
            ('CoxRegression', {'times': OUTCOME, 'events': INDICATOR}),
            # The matched sets (CategoryCombineAllColumns), here Group in rows 2 to 7.
            ('ConditionalLogisticRegression', {'stratum': worksheet([0], 2, 7), 'case-control': INDICATOR})]:
        refused(session, op4, {**earlier, 'predictors': worksheet([1], 3, 8)}, 'predictors', rows_message('B', 3, 8), f'{op4}: numbers a row lower')
        refused(session, op4, {**earlier, 'predictors': worksheet([0, 1], 2, 8)}, 'predictors', count_message('A', 7, 6), f'{op4}: a range a row long')
        accepted(session, op4, {**earlier, 'predictors': DOSE}, 'predictors', f'{op4}: a predictor in the rows it is matched to')
    session.finish()


def paired_columns():
    """PairedColumnRows: the other row-matched columns of the five, after their count, with the selected column's words."""
    session = Session()
    lower = lambda column: worksheet([column], 3, 8)
    cases = [
        # operation, answers before the column, the column, a range a row lower, the same rows
        ('MultipleLinearRegression', {'useWeights': True, 'outcome': OUTCOME}, 'weights', 1),
        ('LogisticRegression', {'total': worksheet([3], 2, 7)}, 'response', 4),
        ('LogisticRegression', {'weights': True, 'total': worksheet([3], 2, 7), 'response': INDICATOR}, 'weight', 1),
        ('PoissonRegression', {'has-exposure': 'true', 'response': OUTCOME}, 'exposure', 3),
        ('PoissonRegression', {'weights': True, 'response': OUTCOME}, 'weight', 1),
        ('CoxRegression', {'times': OUTCOME}, 'events', 4),
        # Strata are combined categories (CategoryCombineAllColumns), here Group.
        ('CoxRegression', {'times': OUTCOME, 'events': INDICATOR, 'predictors': DOSE}, 'strata', 0),
        # The case-control indicator against the matched sets, Group in rows 2 to 7.
        ('ConditionalLogisticRegression', {'stratum': worksheet([0], 2, 7)}, 'case-control', 4),
    ]
    letters = 'ABCDE'
    for op, earlier, name, column in cases:
        refused(session, op, {**earlier, name: lower(column)}, name, selected_message(letters[column], 3, 8), f'{op} {name}: a row lower')
        accepted(session, op, {**earlier, name: worksheet([column], 2, 7)}, name, f'{op} {name}: the rows it is matched to')
    mlr = {'useWeights': True, 'outcome': OUTCOME}
    # The count comes first, in Windows's words for these columns. Weights keep the rows selected, blank ones too.
    refused(session, 'MultipleLinearRegression', {**mlr, 'weights': worksheet([1], 2, 8)}, 'weights',
            selected_count_message(7), 'weights a row long')
    refused(session, 'MultipleLinearRegression', {**mlr, 'weights': worksheet([1], 2, 12)}, 'weights',
            selected_count_message(11), 'weights selected past their data')
    # A heading counted in, and rows compared by number in another workbook.
    refused(session, 'MultipleLinearRegression', {'useWeights': True, 'outcome': other_workbook(2), 'weights': DOSE}, 'weights',
            selected_message('B', 2, 7, 11, 16, heading=1), 'weights in other rows than an outcome in another workbook')
    refused(session, 'MultipleLinearRegression', {'useWeights': True, 'outcome': worksheet([2], 2, 2), 'weights': worksheet([1], 3, 3)},
            'weights', selected_message('B', 3, 3, 2, 2), 'one-row weights a row lower than their outcome')
    accepted(session, 'MultipleLinearRegression', {'useWeights': True, 'outcome': worksheet([2], 2, 7, sheet='OtherSheet'), 'weights': DOSE},
             'weights', 'weights in the rows of an outcome on another sheet')
    # Where either is unknown, the count alone decides.
    accepted(session, 'MultipleLinearRegression', {'useWeights': True, 'outcome': typed(('Outcome', FIXTURE[2][1:])), 'weights': lower(1)},
             'weights', 'weights matched to a typed outcome')
    accepted(session, 'MultipleLinearRegression', {**mlr, 'weights': typed(('Dose', FIXTURE[1][1:7]))}, 'weights',
             'typed weights matched to a worksheet outcome')
    session.finish()


# By the templates of Windows 5.4.25: 148 selections of 69 analyses must have the length of an earlier selection (144 of 67 until
# 5.4.16, whose funnel plot after a logistic regression matches its unit column to the regression's response; three more in the
# funnel plot of the Graphics menu, whose events, totals and outcomes are matched to its unit column).
MATCHED_SELECTIONS, MATCHED_ANALYSES = 149, 70
CODED_PREDICTORS = ['ConditionalLogisticRegression predictors', 'CoxRegression predictors', 'LogisticRegression predictors',
                    'MultipleLinearRegression predictors', 'PoissonRegression predictors']


def matched_templates():
    """Windows's count of the pinned templates (PairedColumnRows): the rule has no list of analyses, so every frame with
    same-length-as is matched, other than the five coded predictors, which are checked as they are read."""
    import xml.etree.ElementTree as ET
    ns = '{http://www.statsdirect.com/schemas/Operation.xsd}'
    matched, coded = [], []
    for file in sorted((ROOT / 'FullEngine/Upstream/StatsDirectUI/Assets/Operations').glob('*.xml')):
        for frame in ET.parse(file).getroot().iter(ns + 'frame'):
            if frame.find(ns + 'same-length-as') is None:
                continue
            name = f'{file.stem} {frame.findtext(ns + "name")}'
            is_coded = frame.findtext(ns + 'mode') == 'NumericCodingTextToDummies' and frame.findtext(ns + 'preserve-row-alignment') == 'true'
            (coded if is_coded else matched).append(name)
    analyses = len({name.split(' ')[0] for name in matched})
    check(len(matched) == MATCHED_SELECTIONS and analyses == MATCHED_ANALYSES,
          f'the pinned templates match {MATCHED_SELECTIONS} selections of {MATCHED_ANALYSES} analyses to an earlier selection '
          f'[{len(matched)} of {analyses}]')
    check(sorted(coded) == CODED_PREDICTORS, f'the predictors of the five regressions are the only coded matched selections [{coded}]')
    for expected in ('MultipleLinearRegression weights', 'LogisticRegression weight', 'PoissonRegression exposure', 'CoxRegression events',
                     'CoxRegression strata', 'ConditionalLogisticRegression case-control', 'SimpleLinearRegression x', 'PolynomialRegression x',
                     'Crossover group1placebo', 'MetaCorrelation n', 'TimeSeriesSummary subjectIds', 'KaplanMeier deaths', 'KaplanMeier groups',
                     'LogRank deaths', 'ScatterPlot Xnew', 'PetoMeta xr', 'Mantel strata', 'Probit responders', 'Crosstabs c2', 'BarPlot labels',
                     'LogisticRegressionFunnelPlot unit', 'PoissonRegressionFunnelPlot unit', 'FunnelPlot events', 'FunnelPlot total', 'FunnelPlot outcome'):
        check(expected in matched, f'{expected} is matched to an earlier selection')
    host = (ROOT / 'FullEngine/HostParameters.cs').read_text()
    check('RowMatchedOperations' not in host, 'HostParameters.cs keeps no list of row-matched analyses')
    check('f.SameLengthAsParameter is not { Count: > 0 } || f.SelectionMode == DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows'
          in host, 'HostParameters.CheckSelectedRows goes by same-length-as, leaving out only the coded predictors')


def matched_selections():
    """Windows 5.3.36: the selections beyond the five regressions, by each kind of reader. The numeric reader that does not keep
    rows aligned (NumericReplaceMissing: deaths for times, the counts of a meta-analysis) is placed by its first data row, which on
    the Mac is the first row of the answer's range; the text and category readers by their range."""
    session = Session()
    lower = lambda column: worksheet([column], 3, 8)
    cases = [
        # operation, answers before the selection, the selection, its column
        ('SimpleLinearRegression', {'y': OUTCOME}, 'x', 1),                                  # row-aligned numeric
        # Numeric, not row-aligned. Such a column ends at its last value, so one with a blank cell in the lower range (Case, to
        # row 7) fails the count first; Dose has a value in row 8.
        ('KaplanMeier', {'times': OUTCOME}, 'deaths', 1),
        ('KaplanMeier', {'times': OUTCOME, 'deaths': INDICATOR}, 'groups', 0),               # categories
        ('ScatterPlot', {'Ynew': OUTCOME}, 'Xnew', 1),                                       # numeric, not row-aligned
        ('BarPlot', {'values': OUTCOME}, 'labels', 0),                                       # text
        # Categories matched to categories, which end at their last value too.
        ('Crosstabs', {'c1': worksheet([0], 2, 7)}, 'c2', 1),
    ]
    letters = 'ABCDE'
    for op, earlier, name, column in cases:
        refused(session, op, {**earlier, name: lower(column)}, name, selected_message(letters[column], 3, 8), f'{op} {name}: a row lower')
        accepted(session, op, {**earlier, name: worksheet([column], 2, 7)}, name, f'{op} {name}: the rows it is matched to')
    # The count still comes first, and rows are compared by number in another workbook, the header row named as the heading.
    refused(session, 'KaplanMeier', {'times': OUTCOME, 'deaths': worksheet([1], 2, 8)}, 'deaths', selected_count_message(7), 'deaths a row long')
    refused(session, 'KaplanMeier', {'times': OUTCOME, 'deaths': lower(4)}, 'deaths', selected_count_message(5),
            'deaths a row lower that end a row early')
    accepted(session, 'KaplanMeier', {'times': OUTCOME, 'deaths': worksheet([4], 2, 40)}, 'deaths', 'deaths selected past their data')
    accepted(session, 'KaplanMeier', {'times': worksheet([2], 2, 40), 'deaths': INDICATOR}, 'deaths', 'deaths matched to times selected past their data')
    refused(session, 'KaplanMeier', {'times': worksheet([2], 2, 40), 'deaths': worksheet([1], 3, 8)}, 'deaths', selected_message('B', 3, 8),
            'deaths a row lower than times selected past their data')
    refused(session, 'KaplanMeier', {'times': other_workbook(2), 'deaths': INDICATOR}, 'deaths',
            selected_message('E', 2, 7, 11, 16, heading=1), 'deaths in other rows than times in another workbook')
    accepted(session, 'KaplanMeier', {'times': worksheet([2], 2, 7, sheet='OtherSheet'), 'deaths': INDICATOR}, 'deaths',
             'deaths in the rows of times on another sheet')
    # Where either is unknown, the count alone decides.
    accepted(session, 'KaplanMeier', {'times': typed(('Outcome', FIXTURE[2][1:])), 'deaths': lower(1)}, 'deaths', 'deaths matched to typed times')
    accepted(session, 'KaplanMeier', {'times': OUTCOME, 'deaths': typed(('Case', FIXTURE[4][1:]))}, 'deaths', 'typed deaths matched to worksheet times')
    accepted(session, 'SimpleLinearRegression', {'y': typed(('Outcome', FIXTURE[2][1:])), 'x': lower(1)}, 'x', 'x matched to a typed y')
    session.finish()


def read_as_heading():
    """Windows 5.4.25: names selected without their heading lose their first row to it, and the numbers beside them then have a row
    more. The refusal says which row was read as the heading (Formatting.HeadingRowHint). On the Mac that is a range whose first cell
    was taken as its heading. Where rows below a heading are hidden, the messages name the heading's row, not the hidden one."""
    session = Session()
    hint = ('\r\n\r\nRow 2 was read as the heading of the column that this selection is matched to. If that row holds data, cancel, and '
            'select each column together with its heading.')
    units, over = worksheet_slices((0, 2, 7, True)), selected_count_message(6, required=5)
    for events, label in [(INDICATOR, 'a range of columns'), (worksheet_slices((4, 2, 7, False)), 'an area')]:
        refused(session, 'FunnelPlot', {'unit': units, 'events': events}, 'events', over + hint, f'events from the row read as the heading of the units, {label}')
    refused(session, 'FunnelPlot', {'grouping': 'individual', 'unit': units, 'outcome': INDICATOR}, 'outcome', over + hint,
            'outcomes from the row read as the heading of the units')
    accepted(session, 'FunnelPlot', {'unit': units, 'events': worksheet([4], 3, 7)}, 'events', 'events beside the units that follow the heading')
    accepted(session, 'FunnelPlot', {'unit': worksheet([0], 2, 7), 'events': INDICATOR}, 'events', 'units and events under the header row')
    # Nothing is said about a heading where the rows are too few or too many for another reason, or are not known.
    refused(session, 'FunnelPlot', {'unit': units, 'events': worksheet([4], 3, 6)}, 'events', selected_count_message(4, required=5), 'events a row short')
    refused(session, 'FunnelPlot', {'unit': worksheet([0], 2, 7), 'events': worksheet([1], 2, 8)}, 'events', selected_count_message(7), 'events a row long')
    refused(session, 'FunnelPlot', {'unit': units, 'events': typed(('Case', FIXTURE[4][1:]))}, 'events', over, 'typed events a row long')
    # Row 3 hidden, between a heading in row 2 and the data.
    hidden = {3}
    refused(session, 'FunnelPlot', {'unit': worksheet_slices((0, 2, 8, True, hidden)), 'events': worksheet_slices((1, 2, 8, False, hidden))}, 'events',
            over + hint, 'events from the row of a heading with a hidden row below it')
    refused(session, 'KaplanMeier', {'times': worksheet_slices((2, 2, 7, False, hidden)), 'deaths': worksheet_slices((4, 2, 7, False, hidden)),
                                     'groups': worksheet_slices((0, 2, 8, True, hidden))}, 'groups',
            selected_message('A', 4, 8, 2, 7, heading=2), 'groups whose heading has a hidden row below it')
    session.finish()


def member(text, name):
    """The C# member `static string name(...)`, from its name to the end of its body or expression, whitespace collapsed."""
    start = text.find('static string ' + name + '(')
    if start < 0:
        return None
    i, depth = text.index('(', start), 0
    while True:
        depth += {'(': 1, ')': -1}.get(text[i], 0)
        i += 1
        if depth == 0:
            break
    rest = text[i:].lstrip()
    if rest.startswith('=>'):
        end = i + text[i:].index(';') + 1
    else:
        j, depth = text.index('{', i), 0
        while True:
            depth += {'{': 1, '}': -1}.get(text[j], 0)
            j += 1
            if depth == 0:
                break
        end = j
    return re.sub(r'\s+', ' ', text[start:end].replace('Formatting.', ''))


def shared_words():
    """Windows's messages come from the pinned Formatting.cs (5.3.35), which HostParameters.cs calls and does not copy."""
    host = (ROOT / 'FullEngine/HostParameters.cs').read_text()
    pinned = (ROOT / 'FullEngine/Upstream/StatsDirectUI/Utilities/Formatting.cs').read_text()
    for name in ('PredictorRowCountMessage', 'PredictorRowsMessage', 'SelectedRowsMessage', 'MatchedRowsMessage', 'HeadingRowHint'):
        check(member(pinned, name) is not None, f'the pinned Formatting.cs has {name}')
        check(member(host, name) is None, f'HostParameters.cs keeps no copy of {name}')
    for name in ('PredictorRowCountMessage', 'PredictorRowsMessage', 'SelectedRowsMessage', 'HeadingRowHint'):
        check(f'Formatting.{name}(' in host, f'HostParameters.cs calls Formatting.{name}')
    # The count of any other matched selection is refused in GridSelectionProcessor.GetCellEqual, which is not compiled here, so
    # HostParameters.RowCountMessage does copy its words.
    windows = (ROOT / 'FullEngine/Upstream/StatsDirectUI/UI/GridSelectionProcessor.cs').read_text(encoding='utf-8-sig')
    start = windows.index('string providedRows = allEqualLength')
    words = [json.loads(s) for s in re.findall(r'"(?:[^"\\]|\\.)*"', windows[start:windows.index('MessageBoxButtons.OK', start)])]
    check(len(words) == 6, f'GetCellEqual builds its refusal from six pieces of text [got {words}]')
    rows, to, per_column, must, provides, tail = (words + [''] * 6)[:6]
    check('Error: ' + must + '6' + provides + '5' + rows + tail == selected_count_message(5)
          and 'Error: ' + must + '6' + provides + '4' + to + '5' + per_column + tail == selected_count_message(4, 5),
          'the row count of a matched selection is refused in the pinned words of GetCellEqual')


def asked(session, operation, answers, target, label):
    """Start the analysis, answer its prompts from `answers` by name (the rest by default) and return the prompt for `target` as it
    is first asked, unanswered."""
    id, state = session.start(operation)
    try:
        for _ in range(60):
            if state.get('state') != 'input':
                raise AssertionError(f'{label}: {operation} ended before {target}: {state.get("state")} {state.get("error")}')
            p = state['prompt']
            name = p.get('name')
            if name == target:
                return p
            if p.get('error'):
                raise AssertionError(f'{label}: {name} refused before {target}: {p["error"]!r}')
            if name in answers: value = answers[name]
            elif p['kind'] == 'option': value = p.get('defaultValue') or p['options'][0]['value']
            elif p['kind'] == 'boolean': value = False
            elif p['kind'] == 'confidence': value = p['defaultValue']
            elif p.get('defaultValue') is not None: value = p['defaultValue']
            elif p.get('skip'): value = {'skip': True}
            else: raise AssertionError(f'{label}: unanswered {p}')
            session.request(action='answer', id=id, token=state['token'], value=value)
            state = session.wait(id)
        raise AssertionError(f'{label}: no {target} prompt')
    finally:
        session.close(id)


def proposed_rows():
    """The Mac form proposes rows for a selection (Windows proposes none: each range is selected on its worksheet). For one matched
    to an earlier selection the prompt carries that selection's worksheet rows, numbered from 1, as `matchedRows`, with the count
    as `length`, and the form proposes those (Grid/operation-data.mjs worksheetRows): no others are accepted. Until Mac 1.1.20 the
    form proposed as many rows from the first data row, so rows 2 to 41 for deaths matched to times in rows 3 to 42."""
    session = Session()
    def offer(op, earlier, name, rows, label):
        p = asked(session, op, earlier, name, label)
        expected = None if rows is None else {'first': rows[0], 'last': rows[1]}
        check(p.get('matchedRows') == expected and p.get('length') == 6,
              f'{label}: the {name} prompt of {op} offers {expected} for 6 rows [got {p.get("matchedRows")} for {p.get("length")}]')
    lower = worksheet([1], 3, 8)
    offer('KaplanMeier', {'times': lower}, 'deaths', (3, 8), 'times a row lower than the first data row')
    offer('KaplanMeier', {'times': OUTCOME}, 'deaths', (2, 7), 'times under the header row')
    offer('KaplanMeier', {'times': worksheet([2], 2, 40)}, 'deaths', (2, 7), 'times selected past their data')
    offer('KaplanMeier', {'times': OUTCOME, 'deaths': INDICATOR}, 'groups', (2, 7), 'groups after times and deaths')
    offer('SimpleLinearRegression', {'y': lower}, 'x', (3, 8), 'y a row lower (row-aligned numbers)')
    offer('MultipleLinearRegression', {'outcome': lower}, 'predictors', (3, 8), 'the predictors that may be coded')
    offer('MultipleLinearRegression', {'useWeights': True, 'outcome': lower}, 'weights', (3, 8), 'weights')
    offer('BarPlot', {'values': lower}, 'labels', (3, 8), 'labels of plotted values')
    offer('Crosstabs', {'c1': worksheet([0], 3, 8)}, 'c2', (3, 8), 'categories matched to categories')
    # Rows are compared by number, so those of another sheet or workbook are offered as they are.
    offer('KaplanMeier', {'times': other_workbook(2)}, 'deaths', (11, 16), 'times in another workbook')
    offer('KaplanMeier', {'times': worksheet([2], 2, 7, has_title=False)}, 'deaths', (2, 7), 'times without a header row')
    # Rows that are not known are not offered: the count alone decides, and the form proposes as before.
    offer('KaplanMeier', {'times': typed(('Outcome', FIXTURE[2][1:]))}, 'deaths', None, 'typed times')
    offer('SimpleLinearRegression', {'y': typed(('Outcome', FIXTURE[2][1:]))}, 'x', None, 'a typed y')
    # A selection matched to nothing carries neither.
    first = asked(session, 'KaplanMeier', {}, 'times', 'the first selection')
    check('matchedRows' not in first, f'the first selection of an analysis is offered no rows [got {first.get("matchedRows")}]')
    # The rows offered are accepted, and the old proposal for them is not.
    refused(session, 'SimpleLinearRegression', {'y': lower, 'x': worksheet([3], 2, 7)}, 'x', selected_message('D', 2, 7, 3, 8, heading=1),
            'x in the rows the form proposed until 1.1.20')
    accepted(session, 'BarPlot', {'values': lower, 'labels': worksheet([0], 3, 8)}, 'labels', 'labels in the rows offered')
    session.finish()


def sliced_selections():
    session = Session()
    mlr = 'MultipleLinearRegression'
    base = {'outcome': OUTCOME}
    first = (0, 1, 7, True)
    shifted = worksheet_slices(first, (1, 3, 8, False))
    refused(session, mlr, {**base, 'predictors': shifted}, 'predictors', rows_message('B', 3, 8),
            'an in-range text predictor cannot open coding before validation finds the shifted second slice')
    short = worksheet_slices(first, (1, 2, 6, False))
    refused(session, mlr, {**base, 'predictors': short}, 'predictors', count_message('B', 5, 6),
            'predictor count is checked for each slice before coding, after subtracting its own heading')
    aligned = worksheet_slices(first, (1, 2, 7, False))
    accepted(session, mlr, {**base, 'predictors': aligned}, 'predictors',
             'mixed headed and unheaded predictors contribute the same actual data rows', coded='Group')

    weighted = 'WeightedUnivariateSummary'
    earlier = {'data': worksheet_slices((1, 2, 5, False), (2, 1, 7, True), (1, 3, 8, False))}
    prompt = asked(session, weighted, earlier, 'weights', 'a previous frame with three different slices')
    check(prompt.get('supportsSlices') is True and prompt.get('length') == 6 and prompt.get('matchedRows') == {'first': 2, 'last': 7},
          f'a matched prompt uses the first complete source column of its earlier frame [got {prompt}]')
    refused(session, weighted, {**earlier, 'weights': worksheet_slices((1, 3, 8, False))}, 'weights',
            selected_message('B', 3, 8), 'a later weight slice is checked against the same earlier reference')
    accepted(session, weighted, {**earlier, 'weights': worksheet_slices((1, 2, 7, False))}, 'weights',
             'a later weight slice in the reference data rows proceeds')

    unpaired = 'TUnpaired'
    answer = worksheet_slices((1, 1, 4, True), (1, 5, 8, False))
    unsupported = 'Choose a single worksheet area for this input.'
    refused(session, unpaired, {'data': {**answer, 'layout': 'long'}}, 'data',
            'Choose a worksheet range for each group identifier and data role.', 'grouped spans must identify their roles')
    refused(session, unpaired, {'data': {**answer, 'range': {'firstRow': 1, 'lastRow': 8, 'columns': [1]}}}, 'data',
            'Choose one worksheet slice for each selected column.', 'ambiguous legacy range plus slices')
    bad_title_count = {**answer, 'slices': [{**answer['slices'][0], 'hasTitle': False}, answer['slices'][1]]}
    refused(session, unpaired, {'data': bad_title_count}, 'data',
            'The values must match the selected worksheet rows after any heading is removed.', 'inconsistent heading and value count')
    refused(session, 'Chi2by2', {'scrap': answer}, 'scrap', unsupported, 'a fixed table cannot consume discontiguous spans')

    # Reuse the same physical column in separate areas. Each slice owns its order, heading, rows, count and hash.
    result = session.run(unpaired, {'data': answer})
    acquired = next(value for value in result['history'] if value['name'] == 'data')['value']
    record = json.loads(result['record'])
    pointer = next(value for value in record['inputs'] if value.get('name') == 'data')
    columns = pointer['columns']
    check(acquired['slices'] == answer['slices'], 'completion history retains every ordered selected slice')
    check([(c['title'], c['column'], c['rows'], c['hasTitle']) for c in columns] ==
          [('Dose', 2, [1, 4], True), ('Dose', 2, [5, 8], False)],
          f'each pointer gives the physical column and raw extent independently [got {columns}]')
    expected_hashes = [hashlib.sha256('\n'.join(c['values']).encode()).hexdigest()[:16] for c in answer['columns']]
    check([c['hash'] for c in columns] == expected_hashes and all(c['contiguousSource'] for c in columns),
          'each hash uses precisely that slice’s data rows, excluding only its own heading')
    check(record['data']['data'] == {'Dose': [1.5, 2.5, 3.5], 'Dose_2': [4.5, 5.5, 6.5, 7.5]},
          'eligible independent slices retain unequal lengths and duplicate titles keep their distinct data')

    compact = worksheet_slices((1, 1, 5, True), (1, 6, 8, False))
    compact['columns'][0]['values'][1] = '*'
    result = session.run('MannWhitney', {'data': compact})
    record = json.loads(result['record'])
    pointer = next(value for value in record['inputs'] if value.get('name') == 'data')
    check(pointer['mode'] == 'NumericSkipMissing' and pointer['columns'][0]['rows'] == [1, 5] and
          pointer['columns'][0]['contiguousSource'] is False and record['data']['data']['Dose'] == [1.5, 3.5, 4.5],
          'a compacted sample keeps its reproducible read bounds without claiming positional row evidence')

    category = asked(session, 'Frequency', {}, 'data', 'each categorical column is acquired separately')
    check(category.get('supportsSlices') is True, 'one-category-per-column input supports slices')
    # The column that identifies a matched set, a stratum, a subject or a unit is one column, so it can be an area too: a table can
    # stand anywhere on a worksheet, its headings above it.
    for operation, name, earlier in [('ConditionalLogisticRegression', 'stratum', {}), ('CoxRegression', 'strata', {'times': OUTCOME, 'events': INDICATOR, 'predictors': DOSE}),
                                     ('FunnelPlot', 'unit', {})]:
        prompt = asked(session, operation, earlier, name, f'{operation} {name}')
        check(prompt.get('supportsSlices') is True and prompt.get('maxColumns') == 1, f'{operation} {name} can be an area of the worksheet [got {prompt}]')
    units = worksheet_slices((0, 3, 7, True))
    result = session.run('FunnelPlot', {'unit': units, 'events': worksheet_slices((4, 4, 7, False)), 'total': worksheet_slices((3, 4, 7, False))})
    unit = next(value for value in json.loads(result['record'])['inputs'] if value.get('name') == 'unit')
    check([(c['title'], c['column'], c['rows'], c['hasTitle'], c['hash']) for c in unit['columns']] ==
          [('B', 1, [3, 7], True, hashlib.sha256('\n'.join(units['columns'][0]['values']).encode()).hexdigest()[:16])] and 'Units (B) = 3' in result['html'],
          f'the units of a table lower on the worksheet are read below their own heading, and recorded there [got {unit}]')
    refused(session, 'ConditionalLogisticRegression', {'stratum': worksheet_slices((0, 2, 4, False), (0, 5, 7, False))}, 'stratum',
            'Choose 1 to 1 columns.', 'matched-set identifiers in two areas')
    session.finish()


def main():
    predictors()
    paired_columns()
    matched_templates()
    matched_selections()
    read_as_heading()
    proposed_rows()
    sliced_selections()
    shared_words()
    print(f'ROW-MATCHED COLUMNS: {checks} checks, {failures} failures')
    sys.exit(1 if failures else 0)


if __name__ == '__main__':
    main()
