"""Selections that are matched by row need not end at the same row where the cells below are empty: one of them can be a whole column, or can
have been dragged past its last value (Windows 5.4.22, tests/DataSelection/EndTogetherChecks.cs, whose cases these are).

Each case answers the requests of one analysis in turn, as the form sends a worksheet selection, and reads from the record of the run which rows
were used. A selection that ends earlier ends all those before it that belong to the same rows, not only the last of them.
"""
import json
import sys

from test_menu import Session
from test_pr6_replay import PREFS

checks = failures = 0


def check(what, found, wanted):
    global checks, failures
    checks += 1
    if found != wanted:
        failures += 1
        print(f'FAIL: {what}: {found}; wanted {wanted}')


def column(heading, values, changes={}):
    """The cells of a worksheet column of twelve rows: its heading in row 0, then so many values."""
    cells = [heading] + [float((row * 7 + ord(heading[0])) % 11 + row) if row <= values else None for row in range(1, 12)]
    for row, value in changes.items():
        cells[row] = value
    return cells


def worksheet(columns, hidden, ranges):
    """A selection of cells, one range (column, first row, number of rows) for each column, all counted from 0. Row 0 holds the headings. The form
    sends one range for columns that were selected together (Grid/operation-data.mjs, worksheetInputFrom), and otherwise a slice for each."""
    slices, read = [], []
    for number, first, count in ranges:
        rows = [row for row in range(first, first + count) if row not in hidden]
        titled = first == 0
        data = rows[1:] if titled else rows
        cells = columns[number]
        slices.append({'column': number, 'firstRow': first + 1, 'lastRow': first + count, 'hasTitle': titled,
                       **({'visibleRows': [row + 1 for row in data]} if any(first <= row < first + count for row in hidden) else {})})
        read.append({'title': cells[0] or f'Column {number + 1}', 'values': ['' if cells[row] is None else str(cells[row]) for row in data]})
    block = {'workbook': 'Test.xlsx', 'sheet': 0, 'sheetName': 'Data'}
    answer = {'source': 'Test / Data', 'preserveRows': True, 'columns': read}
    if len({(first, count) for _, first, count in ranges}) > 1:
        return {**answer, 'slices': slices, 'worksheet': block}
    one = slices[0]
    return {**answer, 'worksheet': {**block, 'hasTitle': True, 'titles': [item['title'] for item in read]},
            'range': {'firstRow': max(2, one['firstRow']), 'lastRow': one['lastRow'], 'columns': [item['column'] for item in slices],
                      **({'visibleRows': one['visibleRows']} if 'visibleRows' in one else {})}}


def offer(session, columns, hidden, operation, requests):
    """The rows of each column that the analysis used, counted from 0, or where a selection was refused."""
    answers = {name: worksheet(columns, hidden, ranges) for name, ranges in requests}
    token, state = session.start(operation, PREFS)
    try:
        for _ in range(60):
            if state['state'] != 'input':
                break
            prompt = state['prompt']
            name = prompt.get('name')
            if name in answers:
                if prompt.get('error'):
                    return f'refused at {name}'
                value = answers[name]
            elif prompt.get('skip'):
                value = {'skip': True}
            elif prompt['kind'] == 'fields':
                value = {field['name']: field['defaultValue'] for field in prompt['fields']}
            else:
                value = prompt.get('defaultValue', False)
            session.request(action='answer', id=token, token=state['token'], value=value)
            state = session.wait(token)
        if state['state'] != 'complete':
            return f"{state['state']}: {state.get('error')}"
        inputs = {item['name']: item for item in json.loads(state['record'])['inputs'] if item.get('name')}
        found = []
        for name, ranges in requests:
            for item in inputs[name]['columns']:
                first, last = item['rows']
                rows = [row for row in range(first - 1, last) if row not in hidden and row > 0]
                found.append(spans(rows))
        return ', '.join(found)
    finally:
        session.close(token)


def spans(rows):
    parts, start = [], 0
    for i, row in enumerate(rows):
        if i + 1 == len(rows) or rows[i + 1] != row + 1:
            parts.append(str(row) if i == start else f'{rows[start]}-{row}')
            start = i + 1
    return '+'.join(parts)


def at(number, first, count):
    return [(number, first, count)]


def run(session):
    def case(what, wanted, columns, operation, names, *ranges, hidden=()):
        check(what, offer(session, columns, hidden, operation, list(zip(names, ranges))), wanted)

    plain = [column('Outcome', 6), column('Predictor', 6), column('Other', 6), column('Long', 11)]
    line, pair, six = 'SimpleLinearRegression', ('y', 'x'), '1-6, 1-6'
    # Two selections of numbers; row 0 has the headings, the values are in rows 1 to 6
    case('both exact', six, plain, line, pair, at(0, 0, 7), at(1, 0, 7))
    case('the second goes further, with headings', six, plain, line, pair, at(0, 0, 7), at(1, 0, 11))
    case('the first goes further, with headings', six, plain, line, pair, at(0, 0, 11), at(1, 0, 7))
    case('the second goes further, without headings', six, plain, line, pair, at(0, 1, 6), at(1, 1, 10))
    case('the first goes further, without headings', six, plain, line, pair, at(0, 1, 10), at(1, 1, 6))
    case('the second goes further, a heading in the first alone', six, plain, line, pair, at(0, 0, 7), at(1, 1, 10))
    case('the second goes further, a heading in the second alone', six, plain, line, pair, at(0, 1, 6), at(1, 0, 11))
    case('the first goes further, a heading in the first alone', six, plain, line, pair, at(0, 0, 11), at(1, 1, 6))
    case('the first goes further, a heading in the second alone', six, plain, line, pair, at(0, 1, 10), at(1, 0, 7))
    # The record of a run leaves out empty cells at the end of every column, so both of these give the rows with values (Windows reads rows 1-8)
    case('both go further, the second furthest', six, plain, line, pair, at(0, 0, 9), at(1, 0, 11))
    case('both go further, the first furthest', six, plain, line, pair, at(0, 0, 11), at(1, 0, 9))
    # The heading is an empty cell
    unnamed = [plain[0], column('Predictor', 6, {0: None})]
    case('the second goes further, under an empty heading', six, unnamed, line, pair, at(0, 0, 7), at(1, 0, 11))
    case('the first goes further, the second has an empty heading', six, unnamed, line, pair, at(0, 0, 11), at(1, 0, 7))
    # A blank among the data keeps its row
    case('the first goes further and its last value is missing', six, [column('Outcome', 6, {6: None}), plain[1]], line, pair, at(0, 0, 11), at(1, 0, 7))
    case('the second goes further and its last value is missing', six, [plain[0], column('Predictor', 6, {6: None, 2: None})], line, pair, at(0, 0, 7), at(1, 0, 11))
    # What stands below is not empty
    for what, value in (('a value', 3.0), ('a typed missing marker', '*'), ('a word', 'total')):
        if value != 'total':   # the Mac refuses a word among numbers by name, also in the first selection
            case(f'the first goes further, over {what}', 'refused at x', [column('Outcome', 6, {9: value}), plain[1]], line, pair, at(0, 0, 11), at(1, 0, 7))
        case(f'the second goes further, over {what}', 'refused at x', [plain[0], column('Predictor', 6, {9: value})], line, pair, at(0, 0, 7), at(1, 0, 11))
    # Another start is refused as before, whichever goes further
    case('the second starts lower and goes further', 'refused at x', plain, line, pair, at(0, 0, 7), at(1, 3, 8))
    case('the second starts lower and ends higher', 'refused at x', plain, line, pair, at(0, 0, 11), at(1, 3, 4))
    # Hidden rows are left out of both
    case('the first goes further, with a hidden row', '1-2+4-6, 1-2+4-6', plain, line, pair, at(0, 0, 11), at(1, 0, 7), hidden=(3,))
    case('the second goes further, with a hidden row', '1-2+4-6, 1-2+4-6', plain, line, pair, at(0, 0, 7), at(1, 0, 11), hidden=(3,))

    # Predictors, one or several, that can be coded
    model, fit = 'MultipleLinearRegression', ('outcome', 'predictors')
    case('a predictor goes further than the outcome', six, plain, model, fit, at(0, 0, 7), at(1, 0, 11))
    case('the outcome goes further than the predictor', six, plain, model, fit, at(0, 0, 11), at(1, 0, 7))
    case('the outcome goes further than two predictors', '1-6, 1-6, 1-6', plain, model, fit, at(0, 0, 11), [(1, 0, 7), (2, 0, 7)])
    case('one of two predictors goes further', '1-6, 1-6, 1-6', plain, model, fit, at(0, 0, 7), [(1, 0, 7), (2, 0, 11)])
    case('the outcome and one of two predictors go further', '1-6, 1-6, 1-6', plain, model, fit, at(0, 0, 11), [(1, 0, 7), (2, 0, 9)])
    case('without headings a predictor goes further', six, plain, model, fit, at(0, 1, 6), at(1, 1, 10))
    case('a predictor goes further, over more values', 'refused at predictors', plain, model, fit, at(0, 0, 7), at(3, 0, 11))
    case('the outcome has more values than the predictor', 'refused at predictors', plain, model, fit, at(3, 0, 12), at(1, 0, 7))

    # Three selections in turn: the one that is matched last can end both of those before it
    times = [column('Time', 6), column('Event', 6, {row: float(row % 2) for row in range(1, 7)}), column('Age', 6)]
    events = [times[0], [1.0 if row == 8 else cell for row, cell in enumerate(times[1])], times[2]]
    cox, three, every = 'CoxRegression', ('times', 'events', 'predictors'), '1-6, 1-6, 1-6'
    case('times and events go further than the predictor', every, times, cox, three, at(0, 0, 11), at(1, 0, 11), at(2, 0, 7))
    case('times go further than events and the predictor', every, times, cox, three, at(0, 0, 11), at(1, 0, 7), at(2, 0, 7))
    case('times and the predictor go further than events', every, times, cox, three, at(0, 0, 11), at(1, 0, 7), at(2, 0, 9))
    case('each ends earlier than the one before', every, times, cox, three, at(0, 0, 11), at(1, 0, 9), at(2, 0, 7))
    case('an event below the last age', 'refused at predictors', events, cox, three, at(0, 0, 11), at(1, 0, 11), at(2, 0, 7))

    # Categories and labels beside numbers
    matched = [column('Set', 6, {row: f'set {(row + 1) // 2}' for row in range(1, 7)}), column('Case', 6, {row: float(row % 2) for row in range(1, 7)}), column('Exposure', 6)]
    conditional = ('stratum', 'case-control', 'predictors')
    case('the sets go further than the cases', every, matched, 'ConditionalLogisticRegression', conditional, at(0, 0, 11), at(1, 0, 7), at(2, 0, 7))
    case('the cases go further than the sets', every, matched, 'ConditionalLogisticRegression', conditional, at(0, 0, 7), at(1, 0, 11), at(2, 0, 7))
    case('the predictor goes further than the sets', every, matched, 'ConditionalLogisticRegression', conditional, at(0, 0, 7), at(1, 0, 7), at(2, 0, 11))


if __name__ == '__main__':
    session = Session()
    try:
        run(session)
    finally:
        session.finish()
    print(f'Selections of the same rows end together: {checks} checks, {failures} failures')
    sys.exit(failures > 0)
