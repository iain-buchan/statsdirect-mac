"""Random worksheets and selections, from the cells to the results: the numbers of an analysis are those of the cells that were selected.

Tests/random-selections.mjs makes each worksheet (numbers, percentages, money, dates and times, from a file or typed or pasted; blank cells; hidden
rows; with or without a heading) and answers the engine's requests as the analysis form does. Two analyses are run on each one and compared with
sums worked out here from what was put in the cells: descriptive statistics of one to three columns, and a regression, whose second selection is a
whole column, the rows that the form proposes, or rows of its own. A regression of selections that do not belong together must be refused.

python3 Tests/test_random_selections.py [<worksheets> [<first seed>]]
"""
import json
import random
import re
import shutil
import subprocess
import sys
from collections import Counter
from fractions import Fraction
from pathlib import Path

numbers = [int(arg) for arg in sys.argv[1:]]
sys.argv = sys.argv[:1]
from test_menu import Session            # noqa: E402  (it reads the arguments)
from test_pr6_replay import PREFS        # noqa: E402

COUNT, FIRST = (numbers + [300, 1][len(numbers):])[:2]
NUMBER = r'-?[\d.]+(?:[eE][-+]?\d+)?'
T_ONE_DF = 12.7062047   # the 97.5th centile of t with one degree of freedom
seen, faults = Counter(), []


class Refused(Exception):
    """The form has nothing to answer with, or refuses the rows itself."""


class Sheet:
    def __init__(self, node):
        self.process = subprocess.Popen([node, str(Path(__file__).with_name('random-selections.mjs'))], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)

    def ask(self, **request):
        self.process.stdin.write(json.dumps(request) + '\n')
        self.process.stdin.flush()
        return json.loads(self.process.stdout.readline())

    def answer(self, **request):
        reply = self.ask(**request)
        if 'value' not in reply:
            raise Refused(reply['refused'])
        return reply

    def close(self):
        self.process.stdin.close()
        self.process.wait()


def run(session, operation, selections):
    """The words of the report, or the refusal. `selections` gives for the name of a request the function that answers it."""
    token, state = session.start(operation, PREFS)
    try:
        while state['state'] == 'input':
            prompt = state['prompt']
            if prompt.get('error'):
                return None, prompt['error']
            if prompt.get('name') in selections:
                value = selections[prompt['name']](prompt)
            elif prompt['kind'] == 'options':
                value = {option['value']: option['selected'] for option in prompt['options']}
            elif prompt['kind'] == 'boolean':
                value = False
            else:
                value = prompt['defaultValue']
            session.request(action='answer', id=token, token=state['token'], value=value)
            state = session.wait(token)
        if state['state'] != 'complete':
            return None, state['error']
        return re.sub(r'\s+', ' ', re.sub(r'<[^>]+>', ' ', state['html'])), None
    finally:
        session.close(token)


def near(found, wanted, scale):
    return abs(found - wanted) <= 1e-7 * max(abs(wanted), scale)


def summary(session, sheet, truth, rows_of, names, given):
    used = {}

    def data(prompt):
        used.update(sheet.answer(prompt=prompt, given=given))
        return used['value']
    text, error = run(session, 'UnivariateSummary', {'data': data})
    rows = rows_of(used['first'], used['last'])
    columns = [(names[c], [Fraction(truth[c][row]) for row in rows if truth[c][row] is not None]) for c in used['columns']]
    columns = [(name, values) for name, values in columns if values]   # the report leaves out a column without a value
    if not columns:
        return 'a summary of no values refused' if error else f'no values, but a report: {text[:100]}'
    if error:
        return f'a summary of {[len(v) for _, v in columns]} values refused: {error}'
    if 'Variables ' + ' '.join(name for name, _ in columns) + ' Valid data ' not in text:
        return f'other columns than {[name for name, _ in columns]}: {text[:120]}'
    line = {}
    for label in ('Valid data', 'Sum', 'Mean', 'Variance'):
        found = re.search(label + ' ((?:(?:' + NUMBER + r'|\*) ){' + str(len(columns)) + '})', text)
        line[label] = [None if item == '*' else float(item) for item in found[1].split()]
    for i, (name, values) in enumerate(columns):
        n, total = len(values), sum(values)
        if line['Valid data'][i] != n or not near(line['Sum'][i], float(total), 1) or not near(line['Mean'][i], float(total / n), 1):
            return f'{name}: {[line[k][i] for k in line]} instead of n {n}, sum {float(total)}'
        if n > 1 and not near(line['Variance'][i], float(sum((v - total / n) ** 2 for v in values) / (n - 1)), 1e-6):
            return f'{name}: variance {line["Variance"][i]}'
    return 'summaries' + (' with hidden rows' if rows_of.hidden else '')


def regression(session, sheet, truth, rows_of, y, x, first, second, chance):
    used = {}

    def outcome(prompt):
        used['y'] = sheet.answer(prompt=prompt, given=first)
        return used['y']['value']

    def predictor(prompt):
        rows = None
        top = used['y']['first'] if chance.random() < .6 else max(second.get('range', {}).get('y', 0) + 1, rows_of.top)
        if chance.random() < .3 and top < rows_of.end:   # the user types the rows in the form
            last = chance.randint(top + 1, rows_of.end)
            rows = {'first': top, 'last': last} if rows_of(top, last) else None
        used['x'] = sheet.answer(prompt=prompt, given=second, rows=rows)
        return used['x']['value']
    try:
        text, error = run(session, 'SimpleLinearRegression', {'y': outcome, 'x': predictor})
    except Refused as refusal:
        # Right only where no row that shows holds a value from the first row of the first selection down.
        empty = 'y' in used and used['y']['first'] > rows_of.end
        return 'no rows for the second selection' if empty else f'the form refuses: {refusal}; {used.get("y") and used["y"]["first"]}, {first}, {second}'
    ys, xs = rows_of(used['y']['first'], used['y']['last']), rows_of(used['x']['first'], used['x']['last'])
    # Selections of the same rows: they begin together, and below the end of the shorter one the longer has no value.
    n = min(len(ys), len(xs))
    longer, column = (ys, y) if len(ys) > len(xs) else (xs, x)
    if ys[:1] != xs[:1] or any(truth[column][row] is not None for row in longer[n:]):
        return 'rows that do not belong together refused' if error else f'a report from rows {ys} and {xs}'
    pairs = [(Fraction(truth[x][row]), Fraction(truth[y][row])) for row in ys[:n] if truth[x][row] is not None and truth[y][row] is not None]
    n = len(pairs)
    mx, my = (sum(pair[i] for pair in pairs) / max(n, 1) for i in (0, 1))
    sxx, syy = sum((a - mx) ** 2 for a, _ in pairs), sum((b - my) ** 2 for _, b in pairs)
    if n < 3 or not sxx or not syy:
        return 'too few pairs'
    if error:
        return f'{n} pairs refused: {error}; rows {ys} and {xs}'
    equation = re.search(rf'Equation: \S+ = ({NUMBER}) \S+ ([+-]) ({NUMBER}) Standard Error of slope = ({NUMBER}) 95% CI for population value of slope = ({NUMBER}) to ({NUMBER}) ', text)
    if not equation:
        return 'a perfect line' if ' = 1 or -1' in text else f'another report: {text[:200]}'
    slope = float(sum((a - mx) * (b - my) for a, b in pairs) / sxx)
    intercept = float(my) - slope * float(mx)
    found = float(equation[3]) * (-1 if equation[2] == '-' else 1)
    freedom = re.search(r't with (\d+) DF', text)
    if freedom:
        same = int(freedom[1]) == n - 2
    else:   # three pairs: the report has no line for t, and the interval is as wide as one degree of freedom makes it
        half = (float(equation[6]) - float(equation[5])) / 2
        same = n == 3 and abs(half - T_ONE_DF * float(equation[4])) <= 1e-4 * half + 1e-9
    if not same or not near(float(equation[1]), slope, 1e-5) or not near(found, intercept, abs(slope * float(mx)) + abs(float(my)) + 1e-5):
        return f'{text[:150]} instead of slope {slope}, intercept {intercept}, {n} pairs; rows {ys} and {xs}'
    return 'regressions' + (' of selections that end together' if len(ys) != len(xs) else '') + (' with hidden rows' if rows_of.hidden else '')


# What a case may come to; anything else is a fault.
RIGHT = {'summaries', 'summaries with hidden rows', 'a summary of no values refused', 'rows that do not belong together refused', 'too few pairs', 'a perfect line',
         'no rows for the second selection',
         *('regressions' + a + b for a in ('', ' of selections that end together') for b in ('', ' with hidden rows'))}


def case(session, sheet, seed):
    made, chance = sheet.ask(build=seed), random.Random(seed * 7919)
    hidden, truth = set(made['hidden']), [column + [None] * 60 for column in made['truth']]

    def rows_of(first, last):
        return [row for row in range(first - 1, last) if row not in hidden]
    rows_of.hidden, rows_of.top = hidden, 2 if made['heading'] else 1
    rows_of.end = max((row + 1 for values in truth for row, cell in enumerate(values) if cell is not None and row not in hidden), default=0)
    names = [f'V{c + 1}' if made['heading'] else 'ABCD'[c] for c in range(4)]

    def select(column, width=1):
        if chance.random() < .4:
            return {'columns': list(range(column, column + width))}
        top = chance.randint(0 if chance.random() < .3 else rows_of.top - 1, 12)
        return {'range': {'x': column, 'y': top, 'width': width, 'height': chance.randint(4, 22)}}
    y, x = chance.sample(range(4), 2)
    for name, result in (('summary', lambda: summary(session, sheet, truth, rows_of, names, select(chance.randint(0, 1), chance.randint(1, 3)))),
                         ('regression', lambda: regression(session, sheet, truth, rows_of, y, x, select(y), select(x), chance))):
        try:
            outcome = result()
        except Refused as refusal:
            outcome = f'the form refuses: {refusal}'
        if outcome in RIGHT:
            seen[outcome] += 1
        else:
            faults.append(f'worksheet {seed}, {name}: {outcome}')


if __name__ == '__main__':
    node = shutil.which('node')
    if not node:
        print('SKIP: Random selections: no node')
        sys.exit(0)
    session, sheet = Session(), Sheet(node)
    try:
        for seed in range(FIRST, FIRST + COUNT):
            case(session, sheet, seed)
    finally:
        session.finish()
        sheet.close()
    missing = sorted(RIGHT - {'a perfect line'} - set(seen)) if COUNT >= 300 else []   # a test that no longer reaches a case is no test of it
    for kind, number in seen.most_common():
        print(f'{number:6} {kind}')
    for fault in faults[:12] + [f'no case of: {kind}' for kind in missing]:
        print('FAIL:', fault[:500])
    print(f'Random selections: {COUNT} worksheets, {len(faults) + len(missing)} failures')
    sys.exit(bool(faults or missing))
