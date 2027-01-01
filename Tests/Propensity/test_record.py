"""The record of a propensity analysis and its script in R, through the engine and without a window (Windows 5.4.18,
tests/Propensity/WriterChecks.cs): awkward values in the worksheet, rows left out, a changed column, plans that are refused, and
the script run in R for the weights, the pairs and the estimates.

python3 Tests/Propensity/test_record.py <engine-driver> [engine]"""
import copy
import csv
import json
import os
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'Tests'))
from r_runtime import rscript

FIXTURES = ROOT / 'FullEngine/Upstream/tests/Propensity/fixtures'
engine = subprocess.Popen([sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else str(ROOT / 'FullEngine/publish/StatsDirectEngine.dylib'),
                           'statsdirect_r_script'], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)
R = rscript()
count = 0


def ask(**request):
    engine.stdin.write(json.dumps(request) + '\n')
    engine.stdin.flush()
    reply = json.loads(engine.stdout.readline())
    assert 'error' not in reply, reply
    return reply


def check(ok, label, detail=''):
    global count
    assert ok, label + ' ' + str(detail)
    count += 1


people = [[cell if c == 4 else float(cell) for c, cell in enumerate(row[1:], 1)] for row in
          list(csv.reader((FIXTURES / 'lalonde.csv').open(encoding='utf-8')))[1:]]
assert len(people) == 614 and len(people[0]) == 9
EXCLUDED = 'EXCLUDED_OBSERVATION'
ROWS = [row for row in range(2, 618) if row not in (2, 43)]


def columns(cell, include):
    """The worksheet: a heading and 616 rows, with a different gap in each input column. Those two rows are not in the analysis."""
    given = []
    for j in range(1, 10 if include else 9):
        values = [cell(j, person) for person in people]
        values.insert(0, None if j == 1 else EXCLUDED)
        values.insert(41, None if j == 2 else EXCLUDED)
        given.append({'letter': 'ABCDEFGHI'[j - 1], 'name': 'Column %d' % j, 'values': values})
    return given


def record(settings, sheet):
    reply = ask(propensity={'spec': json.dumps(settings), 'path': 'Teaching', 'sheet': json.dumps({'sheet': 'Regression', 'columns': sheet})})
    return json.loads(reply['record']) if 'record' in reply else reply['refused']


def script(kept, sheet, title='Title'):
    frames = [{'name': 'study', 'columns': [{'heading': c['name'], 'values': c['values']} for c in sheet]}] if sheet is not None else []
    return ask(record=json.dumps(kept), title=title, frames=frames)


def run(text):
    done = subprocess.run([R, '--vanilla', '-'], input=text, capture_output=True, text=True, timeout=300)
    return done.returncode, done.stdout, done.stderr[-1500:]


# The scripts are written one after another and run in R side by side.
waiting = []
# Text from a worksheet is data and never code, whatever it holds.
quoted = 'Chris\n" ; stop(\'bad code\') ; #'
for include, binary in ((True, False), (False, False), (True, True)):
    kind = ('binary outcome' if binary else 'continuous outcome') if include else 'design only'

    def awkward(j, person):
        if j == 1: return 0.00000001 if person[0] == 1 else 0.000001
        if j == 4: return {'black': quoted, 'white': 'NA'}.get(person[3], '  hispan  ')
        if j == 5: return 1e20 if person[4] == 1 else -1e-7
        if j == 9 and binary: return 'Event' if person[8] > 0 else 'No event'
        return person[j - 1]
    sheet = columns(awkward, include)
    names = ['Age (training)', 'Education', quoted, 'Married', 'No diploma', '1974', '1975']
    levels = {2: [quoted, 'NA', 'hispan'], 3: ['-1e-7', '100000000000000000000'], 4: ['0', '1']}
    settings = {'exposure': 'A', 'treated': '1e-8', 'control': '0.000001', 'outcome': 'I', 'binary': binary, 'event': 'Event' if binary else '',
                'id': 'J', 'vars': [{'letter': 'BCDEFGH'[i], 'name': name, 'kind': 'factor' if i in levels else 'linear', 'levels': levels.get(i)}
                                    for i, name in enumerate(names)],
                'target': 'ATT', 'interaction': None, 'includeEffect': include, 'rows': ROWS}
    kept = record(settings, sheet)
    assert isinstance(kept, dict), kept
    held = json.dumps(kept)
    check(kept['operation'] == 'PropensityMatchedAnalysis' and [i['mode'] for i in kept['inputs']] == ['PropensityRows'] and EXCLUDED not in held
          and '1e+20' not in held.lower() and ('"I"' in held) and len(kept['inputs'][0]['columns']) == len(sheet),
          kind + ': the record keeps the design and the rows, and no value of the worksheet')
    # A record names no code of its own: whatever its recipe field says, only the installed recipe is used.
    kept['recipe'] = "stop('bad code')"
    check(ask(recipes=[kept]) == {'recipes': [True]}, kind + ': the installed recipe is found for the record')
    written = script(kept, sheet, "Title\nstop('bad code')")
    check(written['hasRecipe'] and not written['dataUnavailable'], kind + ': a script is written', written['detail'])
    check(EXCLUDED not in written['text'], kind + ': rows outside the analysis are left out of the script')
    check(('\n  outcome = c(' in written['text']) == include, kind + ': the outcome is in the script only when the result was released')
    check(script(kept, None)['dataUnavailable'], kind + ': without the worksheet there is no script with data')
    changed = copy.deepcopy(sheet); changed[0]['values'][23] = 'different'
    check(script(kept, changed)['dataUnavailable'], kind + ': a column whose values differ from the record is refused')
    renamed = copy.deepcopy(sheet); renamed[1]['name'] = 'Another heading'
    check(script(kept, renamed)['dataUnavailable'], kind + ': a column under another heading is refused')
    waiting.append((kind + ': the script runs in R and gives the weights and the estimate of the guide', written['text'] +
        "\nstopifnot(nrow(d)==614, sum(d$treated)==185, d$row[1]==3, d$row[42]==45, d$row[614]==617, abs(diagnostics[2,2]-99.8154)<.0001)\n" +
        ('stopifnot(abs(difference - 1214.07122329) < 1e-6, abs(se - 798.15462783)<1e-6)\n' if include and not binary else '') +
        ("stopifnot(!exists('effect'), !('outcome' %in% names(d)))\n" if not include else '') +
        ('stopifnot(abs(difference)<1, is.finite(se), se>0)\n' if binary else ''), ['99.8154'], []))


def reference(order, caliper):
    """MatchIt's pairs with linear terms, as recorded in Windows' fixture: indexes into the 614 people, treated then control."""
    lines = (FIXTURES / 'matching-reference.txt').read_text(encoding='utf-8').splitlines()
    at = lines.index('case\tlinear,%s,%s' % (order, '0.2' if caliper else '0'))
    found = {}
    for line in lines[at + 1:]:
        if line.startswith('case\t'): break
        name, _, rest = line.partition('\t')
        if name in ('treated', 'control'): found[name] = [int(i) for i in rest.split(',')]
    assert len(found['treated']) == len(found['control'])
    return [list(pair) for pair in zip(found['treated'], found['control'])]


MATCHED = '''
stopifnot(identical(fittedPairs,selected),nrow(d)==614, nrow(matched_pairs)==length(tr),
          length(tr) == if(is.null(matching$caliper)) 185 else length(reportedMatch$treated),
          d$row[1]==3, d$row[42]==45, d$row[614]==617,
          all(matched_pairs$treated_row==d$row[tr]),all(matched_pairs$control_row==d$row[co]))
if(includeEffect) {
  ref <- t.test(y[tr], y[co], paired=TRUE)
  stopifnot(max(abs(as.numeric(effect[3:6])-c(ref$estimate,ref$stderr,ref$conf.int)))<1e-8)
} else stopifnot(!exists("effect"), !("outcome" %in% names(d)))
'''
for order, caliper in (('largest', None), ('largest', .2), ('data', None), ('data', .2)):
    pairs = reference(order, caliper)
    for include, binary in ((False, False), (True, False), (True, True)):
        kind = '%s, %s, %s' % (order, 'caliper 0.2' if caliper else 'no caliper', ('binary outcome' if binary else 'continuous outcome') if include else 'design only')
        sheet = columns(lambda j, person: ('Event' if person[8] > 0 else 'No event') if j == 9 and binary else person[j - 1], include)
        names = ['Age (training)', 'Education', 'Race\nstop(1L)#', 'Married', 'No diploma', '1974', '1975']
        levels = {2: ['black', 'hispan', 'white'], 3: ['0', '1'], 4: ['0', '1']}
        settings = {'exposure': 'A', 'treated': '1', 'control': '0', 'outcome': 'I', 'binary': binary, 'event': 'Event' if binary else '', 'id': 'J',
                    'vars': [{'letter': 'BCDEFGH'[i], 'name': name, 'kind': 'factor' if i in levels else 'linear', 'levels': levels.get(i)} for i, name in enumerate(names)],
                    'target': 'ATT', 'interaction': None, 'includeEffect': include, 'rows': ROWS, 'matching': {'order': order, 'caliper': caliper, 'pairs': pairs}}
        kept = record(settings, sheet)
        assert isinstance(kept, dict), kept
        written = script(kept, sheet)
        check(written['hasRecipe'] and not written['dataUnavailable'], kind + ': a script is written', written['detail'])
        check(EXCLUDED not in written['text'] and ('\n  outcome = c(' in written['text']) == include,
              kind + ': rows outside the analysis are left out, and the outcome too unless the result was released')
        line = 'matching <- list(order = "%s", caliper = %s)' % (order, '0.2' if caliper else 'NULL')
        check(line in written['text'], kind + ': the order and the caliper can be edited in the script')
        # The script matches afresh in R, and must arrive at the pairs of the report, which are MatchIt's.
        waiting.append((kind + ': the script runs in R, matches the same %d pairs and gives the paired result' % len(pairs),
                        written['text'] + '\n' + MATCHED, ['Matched pairs'] + (['Paired '] if include else []), [] if include else ['Paired ']))
        # A plan that could not have come from the page is refused, when it is recorded and when a report's record is read.
        bad = [{'target': 'ATO'}] + [{'matching': dict(settings['matching'], **change)} for change in (
            {'order': 'pwn()'}, {'caliper': -1.0}, {'pairs': [pairs[0], pairs[0]]}, {'pairs': [pairs[1], pairs[0]]},
            {'pairs': [[0, 1], [1, 2]]}, {'pairs': [[0, 900], [2, 3]]})]
        for change in bad:
            check(isinstance(record(dict(settings, **change), sheet), str), kind + ': a plan is refused when it is recorded', change if 'target' in change else change['matching']['order'])
        wrong = [{'matching': dict(settings['matching'], pairs=[[0, 1], [2, 3]])}]   # two people of one group: known once the data are read
        for change in bad + wrong:
            tampered = copy.deepcopy(kept); tampered['parameters'].update(change)
            check(script(tampered, sheet)['dataUnavailable'], kind + ': a record with that plan gives no script with data')
        single = dict(settings, matching=dict(settings['matching'], pairs=[pairs[0]]))
        check(isinstance(record(single, sheet), str) == include, kind + ': one pair is a design and not enough for a result')
        if (order, caliper, include, binary) == ('largest', None, True, False):
            edited = written['text'].replace(line, 'matching <- list(order = "data", caliper = 0.2)')
            assert edited != written['text']
            waiting.append(('an edited order and caliper give the match for those choices in R', edited +
                            '\nstopifnot(identical(fittedPairs,selected), length(tr)<185)\n', [], []))
# Numbers that a formula worked out reach the page, the record and the script without the rounding of the worksheet's arithmetic: 3*0.1, which is
# stored as 0.30000000000000004, is the group and the level that 0.3 is. A worksheet without such numbers is left as it was read.
typed = columns(lambda j, person: {1: .3 if person[0] == 1 else .1, 5: .7 if person[4] == 1 else .6}.get(j, person[j - 1]), True)
check(ask(propensitySheet=json.dumps({'type': 'sheet', 'sheet': 'Regression', 'book': 'Teaching', 'columns': typed}))['text'] is None,
      'a worksheet of typed values goes to the page as it was read')
worked = copy.deepcopy(typed)
for j, number, parts in ((0, .3, (3 * .1, .3)), (4, .7, (7 * .1, .7)), (4, .6, (.9 - .3, .6))):
    places = [k for k, value in enumerate(typed[j]['values']) if value == number]
    for k, place in enumerate(places): worked[j]['values'][place] = parts[k % 2]
assert len({v for v in worked[0]['values'] if isinstance(v, float)}) == 3 and len({v for v in worked[4]['values'] if isinstance(v, float)}) == 4
seen = json.loads(ask(propensitySheet=json.dumps({'type': 'sheet', 'sheet': 'Regression', 'book': 'Tëaching', 'columns': worked}))['text'])
check(seen == {'type': 'sheet', 'sheet': 'Regression', 'book': 'Tëaching', 'columns': typed}, 'numbers that a formula worked out reach the page as they are meant', seen['columns'][0]['values'][:12])
settings = {'exposure': 'A', 'treated': '0.3', 'control': '0.1', 'outcome': 'I', 'binary': False, 'event': '', 'id': 'J',
            'vars': [{'letter': 'BCDEFGH'[i], 'name': 'Column %d' % (i + 2), 'kind': 'factor' if i in (2, 3) else 'linear', 'levels': {2: ['black', 'hispan', 'white'], 3: ['0.6', '0.7']}.get(i)}
                     for i in range(7)], 'target': 'ATT', 'interaction': None, 'includeEffect': True, 'rows': ROWS}
kept = record(settings, seen['columns'])
assert isinstance(kept, dict), kept
written, plain = script(kept, worked), script(kept, typed)
check(written['hasRecipe'] and not written['dataUnavailable'] and 'has changed' not in written['text'], 'the script finds them again in the cells of the worksheet', written['detail'])
stamped = lambda text: [line for line in text.split('\n') if not line.startswith('#')]
check(stamped(written['text']) == stamped(plain['text']) and '0.30000000000000004' not in written['text'], 'and is that of the same values typed')
ages = copy.deepcopy(typed)
ages[1]['values'] = [value * .1 * 10 if isinstance(value, float) else value for value in ages[1]['values']]
assert sum(a != b for a, b in zip(ages[1]['values'], typed[1]['values'])) > 50
before = script(record(settings, ages), ages)
check(not before['dataUnavailable'] and 'has changed' not in before['text'] and stamped(before['text']) != stamped(plain['text']), 'a record from before has the values of the cells')
different = copy.deepcopy(worked); different[0]['values'][30] = .5
check(script(kept, different)['dataUnavailable'], 'a value that has changed is refused as before')
waiting.append(('worked-out numbers: the script runs in R and gives the estimate of the guide', written['text'] +
                '\nstopifnot(nrow(d)==614, sum(d$treated)==185, abs(difference - 1214.07122329) < 1e-6, abs(se - 798.15462783)<1e-6)\n', ['99.8154'], []))
engine.stdin.close(); engine.wait(timeout=30)
with ThreadPoolExecutor(max_workers=min(4, os.cpu_count() or 2)) as pool:
    for (label, _, wanted, unwanted), (code, out, err) in zip(waiting, pool.map(lambda one: run(one[1]), waiting)):
        check(code == 0 and all(text in out for text in wanted) and not any(text in out for text in unwanted), label, err or out[-800:])
        print('PASS: ' + label)
print('PASS: %d checks of the propensity record and its script in R' % count)
