"""Dates and times of a worksheet as an analysis reads them.

Excel stores a date as its day number and a time as a part of a day. An analysis of numbers reads those numbers, as StatsDirect for
Windows does. An analysis of labels reads what the worksheet shows. The page sends both: the text of each cell in `values`, and the number
of each date or time in `serials` (Grid/analysis-source.mjs, columnValues).

A record of more than 5,000 values holds no data, only where they are. Its R script reads the worksheet again, and says so if a column no
longer has the hash that was recorded.
"""
import hashlib
import json
import re

from test_menu import Session
from test_padded_record_reread import CHANGE_NOTE, Engine
from test_pr6_replay import PREFS, acquisition


def day(n):
    """The worksheet's text for a day number of 1901 or later."""
    import datetime
    return (datetime.date(1899, 12, 30) + datetime.timedelta(days=n)).isoformat()


def answer(*columns, **more):
    """The selected worksheet columns as the form sends them: (title, texts) or (title, texts, serials)."""
    rows = max(len(c[1]) for c in columns)
    titles = [c[0] for c in columns]
    return {'source': 'Dates.xlsx / Data', 'preserveRows': True,
            'columns': [{'title': c[0], 'values': list(c[1]), **({'serials': list(c[2])} if len(c) > 2 else {})} for c in columns],
            'range': {'firstRow': 2, 'lastRow': rows + 1, 'columns': list(range(len(columns)))},
            'worksheet': {'workbook': 'Dates.xlsx', 'workbookPath': '/tmp/Dates.xlsx', 'sheet': 0, 'sheetName': 'Data', 'hasTitle': True, 'titles': titles}, **more}


def dates(title, numbers):
    return title, ['' if n is None else day(n) for n in numbers], numbers


def text(title, numbers):
    return title, ['' if n is None else str(n) for n in numbers]


def plain(html):
    return ' '.join(re.sub(r'<[^>]*>', ' ', html).split())


def refused(session, operation, data):
    token, state = session.start(operation, PREFS)
    session.request(action='answer', id=token, token=state['token'], value=data)
    state = session.wait(token)
    session.close(token)
    assert state['state'] == 'input' and state['prompt'].get('error'), state
    return state['prompt']['error']


def check(label, condition, detail=''):
    assert condition, label + ': ' + str(detail)[:900]
    print('PASS: ' + label, flush=True)


def numbers(session):
    visits = [43987, 43990, 43994, 44003, 44010, 44031, 44045, 44046]
    same = lambda operation, *given: plain(session.run(operation, {'data': answer(*given)}, PREFS)['html'])
    check('a column of dates is summarised as its day numbers', same('UnivariateSummary', dates('Visit', visits)) == same('UnivariateSummary', text('Visit', visits)))
    clock = [0.4375, 0.5, 0.52083333333333337, 0.61458333333333337, 1.0625, 0.25]
    shown = ['10:30:00', '12:00:00', '12:30:00', '14:45:00', '25:30:00', '06:00:00']
    check('a column of times is summarised as parts of a day', same('UnivariateSummary', ('Clock', shown, clock)) == same('UnivariateSummary', text('Clock', clock)))
    gap = [43990, 43991, 43999, 44004, 44013, 44040, 44046, 44050]
    paired = lambda first, second: plain(session.run('TPaired', {'data': answer(first, second)}, PREFS)['html'])
    check('two columns of dates are compared in days', paired(dates('First', visits), dates('Second', gap)) == paired(text('First', visits), text('Second', gap)))
    mixed = visits[:4] + [None, 44046]
    given = ('Mixed', [day(n) for n in visits[:3]] + ['44003', '', '44046'], visits[:3] + [None] * 3)
    check('numbers, dates and blank cells can stand in one column', same('UnivariateSummary', given) == same('UnivariateSummary', text('Mixed', mixed)))
    error = refused(session, 'UnivariateSummary', answer(('Visit', [day(43987), 'not known', day(43994)], [43987, None, 43994])))
    check('a word beside dates is still refused by its row', 'row 2' in error and 'not known' in error and 'is not numeric' in error, error)
    error = refused(session, 'UnivariateSummary', answer(('Visit', ['2020-06-05', '2020-06-08'])))
    check('text that looks like a date is still text', 'is not numeric' in error, error)


def event_times(session):
    """Converting elapsed milliseconds to serial days must preserve the order of observations."""
    ordered = [1, 2, 3, 4, 5, 6]
    # The first two sequences used to tie rows 3 and 4. In the third, row 5 moved to first place.
    for label, ms, expected in [
        ('1 ms apart', range(1419, 1425), ordered),
        ('300 ms apart', [31544 + 300 * i for i in range(6)], ordered),
        ('37.98 ms in fifth place', [1, 11, 21, 31, 37.98, 51], ordered),
        ('a genuine tie', [1419, 1420, 1421, 1421, 1423, 1424], [1, 2, 3.5, 3.5, 5, 6]),
    ]:
        times = dates('Time', [46000 + t / 86_400_000 for t in ms])
        ranked = session.run('Rank', {'data': answer(times), 'tie-correction': '3'}, PREFS)
        cells = {c['row']: float(c['text']) for c in ranked['frames'][0]['cells'] if c['col'] == 0 and c['row'] > 0}
        check('ranks of event times, ' + label, cells == dict(enumerate(expected, 1)), cells)
        data = answer(text('Milliseconds', ms), times)
        rho = session.run('Spearman', {'data': data}, PREFS)['values']['rho']
        check('Spearman correlation of elapsed time with date, ' + label, abs(rho - 1) < 1e-14, rho)

    # Four earlier and four later observations. Two of 70 assignments separate the groups completely.
    # A genuine tie across the boundary doubles that count, as either tied observation can come first.
    for tied, u, p in [(False, 0, 2 / 70), (True, 0.5, 4 / 70)]:
        ms = [31244 + 300 * i for i in range(8)]
        if tied:
            ms[4] = ms[3]
        serials = [46000.375 + t / 86_400_000 for t in ms]
        for label, column, values in [('milliseconds', text, ms), ('serial days', text, serials), ('dates', dates, serials)]:
            data = answer(column('Earlier', values[:4]), column('Later', values[4:]))
            result = session.run('MannWhitney', {'data': data}, PREFS)['values']
            tie = 'with a tie' if tied else 'without ties'
            check(f'Mann–Whitney U and exact P in {label} {tie}',
                  result['u'] == u and abs(result['p_2'] - p) < 1e-14, (result['u'], result['p_2']))


def predictors(session):
    visits = [43987, 43990, 43994, 44003, 44010, 44031, 44045, 44046, 44052, 44060]
    age = [34, 51, 47, 60, 29, 44, 38, 55, 62, 41]
    outcome = [5.1, 6.9, 6.0, 8.2, 5.0, 7.1, 6.6, 8.0, 8.9, 7.2]
    run = lambda first: plain(session.run('MultipleLinearRegression', {
        'outcome': answer(text('Outcome', outcome)), 'predictors': answer(first, text('Age', age)), 'calculateIntercept': True}, PREFS)['html'])
    check('dates are a numeric predictor, not one group for each day', run(dates('Visit', visits)) == run(text('Visit', visits)))


def labels(session):
    visits = [day(n) for n in [43987, 43990, 43987, 43994, 43990, 43987]]
    result = plain(session.run('Frequency', {'data': answer(('Visit', visits, [43987, 43990, 43987, 43994, 43990, 43987]))}, PREFS)['html'])
    check('labels are the dates that the worksheet shows', all(d in result for d in ('2020-06-05', '2020-06-08', '2020-06-12')) and '43987' not in result, result)


def replay(session, engine):
    numbers = [43000 + k * 7 % 900 for k in range(5200)]
    record = json.loads(json.dumps(session.run('UnivariateSummary', {'data': answer(dates('Visit', numbers))}, PREFS)['record']))
    record = json.loads(record) if isinstance(record, str) else record
    pointer = acquisition(record)
    check('the record of dates hashes their day numbers', hashlib.sha256('\n'.join(map(str, numbers)).encode()).hexdigest()[:16] in json.dumps(pointer), pointer)
    supplied = lambda texts, kind, serials=None: [{'name': 'data', 'columns': [
        {'title': 'Visit', 'values': texts, 'kinds': [kind] * len(texts), **({'serials': serials} if serials else {})}]}]
    script = engine.script(record, 'Dates', supplied([day(n) for n in numbers], 'datetime', numbers))
    check('the R script reads the same day numbers from the worksheet', CHANGE_NOTE not in script['text'] and not script['relocate'] and '43007' in script['text'], script['text'][:600])
    moved = engine.script(record, 'Dates', supplied([day(n + 1) for n in numbers], 'datetime', [n + 1 for n in numbers]))
    check('a changed date is noted in the R script', CHANGE_NOTE in moved['text'] or moved['relocate'])

    # A group that StatsDirect for Mac 1.3.0 read as 2020-06-05 00:00:00 is 2020-06-05 now, and a time of 1.01:30:00 is 25:30:00.
    for kind, older, now in [('datetime', [day(43987 + k % 5) + ' 00:00:00' for k in range(5200)], [day(43987 + k % 5) for k in range(5200)]),
                             ('timespan', [f'1.0{1 + k % 4}:30:00' for k in range(5200)], [f'{25 + k % 4}:30:00' for k in range(5200)])]:
        record = session.run('Frequency', {'data': answer(('Visit', older))}, PREFS)['record']
        record = json.loads(record) if isinstance(record, str) else record
        script = engine.script(record, 'Groups', supplied(now, kind))
        check(f'the groups of an earlier record are found again ({kind})', CHANGE_NOTE not in script['text'] and not script['relocate'] and older[0] in script['text'], script['text'][:600])
        fresh = session.run('Frequency', {'data': answer(('Visit', now))}, PREFS)['record']
        fresh = json.loads(fresh) if isinstance(fresh, str) else fresh
        script = engine.script(fresh, 'Groups', supplied(now, kind))
        check(f'and so are those of a new record ({kind})', CHANGE_NOTE not in script['text'] and older[0] not in script['text'] and now[0] in script['text'])


if __name__ == '__main__':
    session, engine = Session(), Engine()
    try:
        numbers(session); event_times(session); predictors(session); labels(session); replay(session, engine)
    finally:
        engine.close()
        session.finish()
