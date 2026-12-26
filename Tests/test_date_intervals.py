"""Date and Time Intervals: the reference typed in the form, the dates and times of the worksheet, and the intervals between them.

The cases are those of Windows 5.4.24 (tests/WorksheetOutput/DateIntervalChecks.cs). The form sends a typed date as 1996-04-01, whatever the
region of the Mac (Grid/typed-entry.mjs, dateEntry); its page tests hold the entries that depend on the region.
"""
import calendar
import datetime
import random

from test_menu import Session
from test_pr6_replay import PREFS

EPOCH = datetime.datetime(1899, 12, 30)


def day(*date):
    return (datetime.datetime(*date) - EPOCH).total_seconds() / 86400


def shown(number, date1904=False):
    """What the worksheet shows for a number in a date or time format, as the page sends it."""
    if number is None or number < 0:
        return '' if number is None else str(number)
    if number < 1 and not date1904:
        clock = datetime.timedelta(seconds=round(number * 86400))
        return f'{clock.seconds // 3600:02}:{clock.seconds // 60 % 60:02}:{clock.seconds % 60:02}'
    moment = EPOCH + datetime.timedelta(days=number + (1462 if date1904 else 1 if number < 60 else 0))
    return moment.strftime('%Y-%m-%d %H:%M:%S').removesuffix(' 00:00:00')


def cells(*numbers, date1904=False):
    """A column of dates and times: the text of each cell and its number."""
    return {'columns': [{'title': 'When', 'values': [shown(n, date1904) for n in numbers], 'serials': list(numbers), **({'date1904': True} if date1904 else {})}]}


def texts(*values, date1904=False):
    """A column of text and plain numbers."""
    return {'columns': [{'title': 'When', 'values': list(values), **({'date1904': True} if date1904 else {})}]}


def intervals(session, data, typed, unit):
    """The title of the new column and its values, * for a missing one."""
    frame = session.run('Dates', {'data': {'source': 'Test', 'preserveRows': True, **data}, 'indate': typed, 'interval': unit}, PREFS)['frames'][0]
    found = {c['row']: c['text'] for c in frame['cells'] if c['col'] == 0}
    rows = len(data['columns'][0]['values'])
    return found[0], ' '.join(found.get(r + 1, '*') for r in range(rows))


def refused(session, data, typed, unit='d'):
    """The message where the form asks again or the analysis stops."""
    token, state = session.start('Dates', PREFS)
    answers = {'data': {'source': 'Test', 'preserveRows': True, **data}, 'indate': typed, 'interval': unit}
    while state['state'] == 'input' and not state['prompt'].get('error'):
        session.request(action='answer', id=token, token=state['token'], value=answers[state['prompt']['name']])
        state = session.wait(token)
    session.close(token)
    return state['prompt']['error'] if state['state'] == 'input' else state.get('error') if state['state'] == 'failed' else 'not refused'


def complete_months(earlier, later):
    """The anniversaries of the earlier date, month by month, up to the later one. One that a month does not have falls on the
    first day of the next month."""
    months = 0
    while True:
        year, month = divmod(earlier.year * 12 + earlier.month + months, 12)
        lacking = earlier.day > calendar.monthrange(year, month + 1)[1]
        first = datetime.datetime(year, month + 1, 1)
        anniversary = (first + datetime.timedelta(days=32)).replace(day=1) if lacking else earlier.replace(year=year, month=month + 1)
        if anniversary > later:
            return months
        months += 1


def check(label, found, expected):
    assert found == expected, f'{label}: {found!r}, expected {expected!r}'
    print(f'PASS: {label}: {found}', flush=True)


def main():
    s = Session()
    gives = lambda label, typed, unit, data, expected: check(label, intervals(s, data, typed, unit)[1], expected)

    # The example of Help, and what the form suggests.
    token, state = s.start('Dates', PREFS)
    s.request(action='answer', id=token, token=state['token'], value={'source': 'Test', **cells(day(1997, 3, 1))})
    prompt = s.wait(token)['prompt']
    s.close(token)
    check('the box starts with today', prompt['defaultValue'], datetime.date.today().isoformat())
    assert '10:00:00' in prompt['rubric'] and prompt['date'] is True, prompt
    events = cells(*(day(*d) for d in [(1997, 3, 1), (1997, 5, 2), (1996, 12, 12), (1996, 11, 1), (1997, 1, 3), (1997, 5, 5), (1997, 8, 7), (1996, 10, 8)]))
    gives('days from a date', '1996-04-01', 'd', events, '334 396 255 214 277 399 493 190')
    times = cells(0.5 + 55 / 1440, 9.5 / 24, None, 0.0)
    gives('times from a time', '10:00:00', 'n', times, '175 -30 * -600')
    gives('times typed as text from a time', '10:00', 'h', texts('12:55', '9:30 PM', '*'), '2 11 *')
    gives('a date with a time', '1970-03-01 10:00:00', 'h', cells(day(1970, 3, 1) + 0.5, day(1970, 2, 28)), '2 -34')
    today = (datetime.datetime.combine(datetime.date.today(), datetime.time()) - EPOCH).days
    gives('dates from a time are from that time today', '10:00', 'h', cells(today + 0.5, float(today)), '2 -10')
    check('times from a date are refused', refused(s, times, '1970-03-01', 'h'),
          'Date and Time Intervals: The selected cells hold times without dates. For "Time or date from", type a time alone, for example 10:00.')
    gives('a time among dates has no interval from a date', '1970-02-28', 'd', cells(day(1970, 3, 1), 0.5), '1 *')
    title = intervals(s, times, '10:00', 'n')[0]
    assert title.startswith('When~Minutes from ') and '1899' not in title and '10' in title, title
    print('PASS: the title names a time without a day:', title)

    # Complete units: over the turn of the year no day has passed, and no month or year either. It was 1 until Mac 1.3.0.
    turn = cells(day(2026, 1, 1) + 9 / 24)
    for unit, expected in [('yyyy', '0'), ('m', '0'), ('w', '0'), ('d', '0'), ('h', '23'), ('s', '82800')]:
        gives('over the turn of the year, ' + unit, '2025-12-31 10:00:00', unit, turn, expected)
    birthdays = cells(day(2026, 6, 14), day(2026, 6, 15), day(2026, 6, 15) + 0.5, day(2008, 6, 16), day(2008, 6, 15), day(2008, 6, 14), None)
    gives('years from a date, before and after', '2017-06-15', 'yyyy', birthdays, '8 9 9 -8 -9 -9 *')
    gives('months from a date, before and after', '2017-06-15', 'm', birthdays, '107 108 108 -107 -108 -108 *')
    gives('years from a date with a time', '2017-06-15 10:00:00', 'yyyy', birthdays, '8 8 9 -8 -9 -9 *')
    # The end of a month: the function DATEDIF of Excel gives the same.
    ends = cells(day(2024, 2, 28), day(2024, 2, 29), day(2024, 3, 1), day(2024, 3, 30), day(2024, 3, 31), day(2025, 1, 30), day(2025, 1, 31))
    gives('months from the last day of January', '2024-01-31', 'm', ends, '0 0 1 1 2 11 12')
    leap = cells(day(2025, 2, 28), day(2025, 3, 1), day(2028, 2, 28), day(2028, 2, 29), day(2023, 3, 1), day(2023, 2, 28))
    gives('years from 29 February', '2024-02-29', 'yyyy', leap, '0 1 3 4 0 -1')
    # Against a count of the anniversaries one by one.
    chance, compared = random.Random(5424), 0
    for typed in ['2024-01-31 10:00:00', '2024-02-29', '2023-11-30 23:59:59', '2020-01-01', '1999-12-31 00:00:01']:
        reference = datetime.datetime.fromisoformat(typed)
        days = []
        for i in range(200):
            moment = datetime.datetime(1995, 1, 1) + datetime.timedelta(days=chance.randrange(14600))
            if i % 3 == 0:
                moment = moment.replace(day=calendar.monthrange(moment.year, moment.month)[1])
            days.append(moment + datetime.timedelta(seconds=chance.randrange(86400) if i % 2 else 0))
        data = {'columns': [{'title': 'When', 'values': [d.isoformat(' ') for d in days], 'serials': [(d - EPOCH).total_seconds() / 86400 for d in days]}]}
        months = [complete_months(reference, d) if d >= reference else -complete_months(d, reference) for d in days]
        for unit, expected in [('m', months), ('yyyy', [int(m / 12) for m in months])]:
            found = intervals(s, data, typed, unit)[1]
            assert found == ' '.join(map(str, expected)), f'{typed} {unit}: {found} instead of {expected}'
            compared += len(days)
    print(f'PASS: complete months and years equal a count of the anniversaries for {compared} intervals')

    # Years of two figures: 30 to 99 are in the 1900s, in a cell of text and in the box, in either order of day and month.
    for typed in ['3/3/29', '3/3/30', '3/3/45', '3/3/49', '3/3/50']:
        year = ('20' if typed.endswith('29') else '19') + typed[-2:]
        gives(typed + ' as text and in the box', typed, 'd', texts(typed, year + '-03-03'), '0 0')

    # Entries that are neither a date nor a time.
    for typed in ['31/2/2024', 'soon', '25:00', '2024']:
        found = refused(s, events, typed)
        assert found.startswith(f'‘{typed}’ is neither a date nor a time.'), found
        print('PASS: the box asks again after', typed)
    assert refused(s, events, '').startswith('Enter a date such as'), refused(s, events, '')
    found = refused(s, texts('2024-03-01', 'not known'), '2024-03-01')
    check('a cell that is no date is named', found, 'When, row 2: ‘not known’ is neither a date nor a time. Correct it or use * for a missing value.')

    # January 1900, where the worksheet, as Excel does, counts one day more than there was; and a number that is no day at all.
    gives('days from 15 January 1900', '1900-01-15', 'd', cells(15.0, 59.0, 61.0), '0 44 45')
    gives('numbers in cells without a date format', '1900-01-15', 'd', texts('15', '59', '61', '5000000', '-900000', '15'), '0 44 45 * * 0')

    # A workbook that counts from 1904, as those of old Excel for Mac do.
    old = cells(43890.0, 43890.75, date1904=True)
    assert old['columns'][0]['values'] == ['2024-03-01', '2024-03-01 18:00:00'], old
    gives('days from a date in a workbook of 1904', '2024-03-01', 'd', old, '0 0')
    gives('hours from a date and time in it', '2024-03-01 10:00:00', 'h', old, '-10 8')
    gives('a time alone in it', '10:00', 'h', cells(0.5, date1904=True), '2')
    gives('and a plain number', '2024-03-01', 'd', texts('43890', date1904=True), '0')
    s.finish()


if __name__ == '__main__':
    main()
    print('Date and Time Intervals: all checks passed')
