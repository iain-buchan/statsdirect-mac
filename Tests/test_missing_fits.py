"""Fits and residuals of the records that a regression left out.

A record without a response, a prior weight or a predictor has no fit, so each of its figures is *. Until 5.4.19 the table of single records
after logistic regression gave a record without a response or weight the fit of another record with the same predictors (Windows 5.4.19
corrected it). A missing figure to which the report's template gives no format came out as the number that stands for it,
-1.7976931348623157E+308 (FullEngine/HostParameters.cs, Report). The same holds for a standardised Pearson residual that does not exist after
Poisson regression."""
import re
from test_menu import Session, columns

s = Session()
passed, failed = 0, []


def check(ok, what, detail=None):
    global passed
    if ok:
        passed += 1; print('PASS', what, flush=True)
    else:
        failed.append(what); print('FAIL', what, repr(detail)[:900], flush=True)


def ask(operation, answers, parent=None):
    """The run with these answers; a question that they do not name has its default."""
    ident, state = s.start(operation, parent=parent)
    while state.get('state') == 'input':
        prompt = state['prompt']
        assert not prompt.get('error'), (operation, prompt['error'])
        name, kind = prompt.get('name'), prompt['kind']
        value = (answers[name] if name in answers else {'skip': True} if prompt.get('skip') else {o['value']: o['selected'] for o in prompt['options']} if kind == 'options'
                 else False if kind == 'boolean' else prompt['defaultValue'] if prompt.get('defaultValue') is not None else prompt['options'][0]['value'])
        s.request(action='answer', id=ident, token=state['token'], value=value); state = s.wait(ident)
    assert state.get('state') == 'complete', (operation, state.get('error'))
    return ident, state


def tables(html):
    """The rows of each table of a report: its headings, then its figures as they are shown."""
    cells = lambda row: [re.sub('<[^>]+>', '', c).strip() for c in re.findall(r'<t[dh][^>]*>(.*?)</t[dh]>', row, re.S)]
    return [[cells(row) for row in re.findall(r'<tr[^>]*>(.*?)</tr>', table, re.S)] for table in re.findall(r'<table[^>]*>(.*?)</table>', html, re.S)]


def number(text):
    try: return float(text)
    except ValueError: return None


outcome = [1, 0, 1, 0, 1, 0, 1, 1, 0, 0, 1, 1]
dose = [1.5, 1.5, 2.5, 2.5, 3.5, 3.5, 4.5, 4.5, 1.5, 2.5, 3.5, 4.5]
weight = [1] * 12
blank = lambda values, *rows: ['' if i in rows else v for i, v in enumerate(values)]
for label, answers, left_out in [
        ('a response', {'response': columns(blank(outcome, 10))}, [10]),
        ('a predictor', {'predictors': columns(blank(dose, 3))}, [3]),
        ('a prior weight, and another a response', {'response': columns(blank(outcome, 10)), 'weights': True, 'weight': columns(blank(weight, 11))}, [10, 11])]:
    parent, _ = ask('LogisticRegression', {'grouping': 'individual', 'response': columns(outcome), 'predictors': columns(dose), 'intercept': True, 'weights': False, **answers})
    child, single = ask('LogisticRegressionFitToReport', {'row_type': 'individual'}, parent)
    s.close(child)
    child, grouped = ask('LogisticRegressionFitToReport', {'row_type': 'covariatePatterns'}, parent)
    s.close(child)
    child, saved = ask('LogisticRegressionFitToWorksheet', {'row_type': 'individual'}, parent)
    s.close(child); s.close(parent)
    records = [t[1:] for t in tables(single['html']) if t and t[0][0] == 'Index']
    figures = [[value for table in records for value in table[i][2 if table is records[0] else 1:]] for i in range(12)]
    check(len(records) == 3 and all(len(t) == 12 for t in records) and all(len(row) == 9 for row in figures), f'a record without {label}: every record has a row in the three tables', single['html'][:600])
    check(all(figures[i] == ['*'] * 9 for i in left_out), f'a record without {label}: each of its figures is *', [figures[i] for i in left_out])
    kept = [i for i in range(12) if i not in left_out]
    check(all(number(v) is not None and abs(number(v)) < 1e6 for i in kept for v in figures[i]) and 'E+308' not in single['html'] + grouped['html'],
          f'a record without {label}: the others have figures, and no report has the number that stands for a missing one', figures)
    # The groups have the same fits: a record's probability is that of the group with its predictor.
    values, fits = [t[1:] for t in tables(grouped['html']) if t and t[0][0] == 'Index'][:2]
    probability = {number(v[1]): number(f[3]) for v, f in zip(values, fits)}
    check(all(abs(number(figures[i][0]) - probability[float(dose[i])]) < 1e-6 for i in kept), f'a record without {label}: the fits of the others are those of their groups', (figures, probability))
    # In the worksheet a cell without a figure takes the frame's sign for a missing one.
    frame = saved['frames'][0]
    rows = {c['row'] - 1 for c in frame['cells'] if c['row'] > 0}
    check(rows == set(kept) and frame['missingIndicator'] == '*' and set(frame['lengths']) == {12} and 'E+308' not in str(frame['cells']),
          f'a record without {label}: the worksheet has figures for the others and * for it', (rows, frame['missingIndicator'], frame['lengths']))

# One record alone at its predictor's level: the model fits it exactly (leverage 1), so its standardised residual does not exist.
parent, _ = ask('PoissonRegression', {'response': columns([2, 3, 6, 7, 8, 9, 10, 12, 15, 4]), 'predictors': columns([0] * 9 + [1]), 'intercept': True})
child, fits = ask('PoissonRegressionFitToReport', {}, parent)
s.close(child); s.close(parent)
pearson = next(t for t in tables(fits['html']) if 'Std Pearson Residual' in t[0])
check(pearson[-1][0] == '10' and pearson[-1][2:] == ['1', '*'] and all(number(row[3]) is not None for row in pearson[1:-1]) and 'E+308' not in fits['html'],
      'Poisson regression: a standardised Pearson residual that does not exist is *', pearson)

# A number outside its limits is refused in words that name the limits which the operation sets, and no other.
ident, state = s.start('MiscFalseResult')
for name, given, wanted in [('pt', 2, 'Enter a value from 0 to 1.'), ('pt', .9, None), ('pf', .1, None), ('pd', 0, 'Enter a value of 1 or more.')]:
    assert state['prompt']['name'] == name, state['prompt']
    s.request(action='answer', id=ident, token=state['token'], value=given); state = s.wait(ident)
    if wanted: check(state['prompt'].get('error') == wanted, f'a number outside its limits: {wanted}', state['prompt'].get('error'))
s.close(ident)
s.finish()
print(f'FITS OF RECORDS LEFT OUT: {passed} checks passed, {len(failed)} failed')
assert not failed, failed
