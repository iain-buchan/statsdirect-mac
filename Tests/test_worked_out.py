"""Readings that a formula worked out, when a saved result is continued.

An analysis takes the rounding of the worksheet's arithmetic out of its readings: 5.3-4.1 is stored as 1.2000000000000002 and is analysed
as 1.2. A record above 5,000 values points to the worksheet and hashes the values as they were analysed. The R script and the notebook read
the worksheet again: they find those values from the same cells, also in a column that has moved, and still say when a cell has changed.
A record from before the engine of 5.4.35 hashes the stored values, and has those.
"""
import copy
import json
import math

from test_menu import Session
from test_padded_record_reread import CHANGE_NOTE, Engine, notebook_code, quiet, record_hash, supplied, vectors
from test_pr6_replay import PREFS, acquisition, sheet


def check(what, right, seen=None):
    assert right, (what, seen)
    print('PASS: ' + what)


BEFORE = [round(5.1 + (7 * k % 400) / 10, 10) for k in range(3000)]
AFTER = [b - 4.1 - (k % 5) / 10 for k, b in enumerate(BEFORE)]     # as a formula leaves them
MEANT = [round(a, 1) for a in AFTER]
COLUMNS = [('Before', BEFORE), ('After', AFTER)]


def readings(script):
    """The second column in a script, whose numbers of more than 15 figures are written in hexadecimal."""
    return [float.fromhex(item) if '0x' in item else float(item) for item in vectors(script['text'])['After']]


def pointers(record):
    return acquisition(record)['columns']


def main(session, engine):
    assert sum(a != m for a, m in zip(AFTER, MEANT)) > 1000 and max(abs(a - m) for a, m in zip(AFTER, MEANT)) < 1e-13
    run = session.run('TPaired', {'data': sheet(*zip(*[(title, [repr(v) for v in values]) for title, values in COLUMNS])), 'gamma': 95, 'doAgreement': False}, PREFS)
    record = run['record'] if isinstance(run['record'], dict) else json.loads(run['record'])
    check('the record of 6,000 readings points to the worksheet and hashes the readings as they were analysed',
          'values' not in pointers(record)[1] and pointers(record)[1]['hash'] == record_hash(MEANT) != record_hash(AFTER), pointers(record)[1])

    script = engine.script(record, 'Paired', [supplied('data', COLUMNS)])
    check('the script finds them in the same cells', quiet(script) and readings(script) == MEANT, script['text'][:900])
    script = engine.script(record, 'Paired', [supplied('data', [COLUMNS[0], ('After', MEANT)])])
    check('and in cells where they were typed since', quiet(script) and readings(script) == MEANT, script['text'][:900])

    earlier = copy.deepcopy(record)
    pointers(earlier)[1]['hash'] = record_hash(AFTER)
    script = engine.script(earlier, 'Paired', [supplied('data', COLUMNS)])
    check('a record from before has the values of the cells', quiet(script) and readings(script) == AFTER, script['text'][:900])

    edited = list(AFTER)
    edited[17] += .1
    script = engine.script(record, 'Paired', [supplied('data', [COLUMNS[0], ('After', edited)])])
    asked = script['relocate']
    check('a reading that has changed by a tenth is looked for elsewhere', [(a['column'], a['place']) for a in asked] == [(1, 2)] and CHANGE_NOTE in script['text'], asked)

    # The readings have moved two columns along: the host sends the columns beside the recorded place, at its rows.
    given = supplied('data', [COLUMNS[0], ('Site', [k % 7 for k in range(3000)])])
    place = {'sheet': asked[0]['sheet'], 'firstRow': asked[0]['firstRow'], 'lastRow': asked[0]['lastRow'], 'hasTitle': asked[0]['hasTitle']}
    found = supplied('data', [('Site', [k % 7 for k in range(3000)]), ('Other', [k % 3 for k in range(3000)]), ('After', AFTER)])['columns']
    given.update(index=0, candidateSets=[dict(place, columns=[dict(c, column=i + 2) for i, c in enumerate(found)])])
    script = engine.script(record, 'Paired', [given])
    check('readings that moved along the sheet are found by the values that were analysed',
          quiet(script) and readings(script) == MEANT and 'column 4' in script['text'], script['text'][:900])

    code = notebook_code(engine.notebook(record, 'Paired', acquisition(record), supplied('data', COLUMNS)))
    check('the notebook has them too', CHANGE_NOTE not in code and '1.2000000000000002' not in code and '1.2' in code, code[:900])

    # The root of 2 reached in two ways, 2/SQRT(2) and SQRT(2), is one number to the analysis of a pair: the second column has it as the
    # first. It is read so where the two stand as they were selected, and where a column has come between them.
    root = 2 / math.sqrt(2)
    before, after = [root] + [3.0] * 2500, [math.sqrt(2), 5.3 - 4.1] + [4.0] * 2499
    assert before[0] != after[0]
    pair = [('Before', before), ('After', after)]
    run = session.run('TPaired', {'data': sheet(*zip(*[(title, [repr(v) for v in values]) for title, values in pair])), 'gamma': 95, 'doAgreement': False}, PREFS)
    record = run['record'] if isinstance(run['record'], dict) else json.loads(run['record'])
    script = engine.script(record, 'Paired', [supplied('data', pair)])
    check('a number that the two columns of a pair reach in different ways is read as it was analysed', quiet(script) and readings(script)[:2] == [root, 1.2], script['text'][:900])
    nines = ('Nines', [9.0] * 2501)
    asked = engine.script(record, 'Paired', [supplied('data', [pair[0], nines])])['relocate']
    given, found = supplied('data', [pair[0], nines]), supplied('data', [nines, pair[1]])['columns']
    place = {name: asked[0][name] for name in ('sheet', 'firstRow', 'lastRow', 'hasTitle')}
    given.update(index=0, candidateSets=[dict(place, columns=[dict(c, column=i + 2) for i, c in enumerate(found)])])
    script = engine.script(record, 'Paired', [given])
    check('also when a column has come between the two', quiet(script) and readings(script)[:2] == [root, 1.2] and 'column 3' in script['text'], script['text'][:900])


if __name__ == '__main__':
    session, engine = Session(), Engine()
    try:
        main(session, engine)
    finally:
        engine.close()
        session.finish()
