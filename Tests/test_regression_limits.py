"""Regressions at the limits of what their data can tell (Windows 5.4.29), through the Mac's questions, engine and R replay.

The data are those of the Windows checks at v5.4.29: AtTheEdge and ManyObservations of tests/RegressionUnits/InfiniteCoefficients.cs and
tests/RScript/InfiniteReports.cs. Which coefficients the warnings name in some thousands of made-up sets of data is checked there, on the
source that the Mac compiles. Checked here, each against R's own fit of the same data (not only against the replay):

- the two fits that were wrong up to 5.4.28: a logistic regression with observations whose fitted probability is 1 to rounding error, and a
  Poisson regression with a fitted count of 0. The report keeps those observations and says how many they are;
- the four regressions when nobody in a group had the outcome: the report names that coefficient once, gives it no interval, and the
  other coefficient is R's;
- no question about the precision of the estimates (ask refuses a question that has no answer here), and none in the run's record;
- 100,000 rows, as a worksheet's columns reach the engine.
"""
import json
import math
from pathlib import Path
import random
import re
import shutil
import subprocess
import sys
import tempfile

from r_runtime import rscript
from test_menu import ROOT, Session
from test_models_539 import FAILED, PASSED, ScriptWriter, ask, check, equal, select, vector, verify, warnings
from test_shared_engine_update import ReportText

BASE = {'intercept': True, 'weights': False}
DOSE = [1.2, 2.5, 3.1, 0.4, 4.4, 2.2, 5.0, 3.6, 1.9, 4.1, 2.8, 3.3, 0.9, 5.4, 2.0, 4.7, 1.5, 3.9, 2.6, 4.9, 0.7, 3.5, 2.1, 4.3]
VACCINE = [0] * 16 + [1] * 8
ILL = [0, 1, 0, 0, 1, 0, 1, 1, 1, 0, 0, 1, 0, 1, 1, 1] + [0] * 8
ATTACKS = [1, 2, 4, 0, 5, 3, 7, 3, 1, 6, 2, 4, 2, 8, 1, 5] + [0] * 8
DAYS = [9, 7, 8, 14, 3, 10, 2, 5, 6, 9, 11, 4, 15, 1, 8, 3, 12, 6, 13, 9, 7, 16, 5, 10]
FAR = [1.1, 2.3, 3.2, 3.9, 4.4, 5.1, 5.8, 6.3, 7.2, 8.1, 9.4, 10.2]
DIED = [0, 0, 1, 0, 0, 1, 0, 1, 1, 0, 1, 1]
COUNT = [9, 7, 6, 4, 5, 3, 2, 3, 1, 1, 0, 1]


def r(text):
    """The numbers that a few lines of R print, from R itself and not from a recipe."""
    result = subprocess.run([rscript(), '--vanilla', '-e', 'options(digits = 17, warn = -1); ' + text], capture_output=True, text=True, timeout=120)
    assert result.returncode == 0, result.stderr[-1500:]
    return [float(word) for word in result.stdout.split()]


def near(got, expected, tolerance):
    return len(got) == len(expected) and all(abs(g - e) <= tolerance * max(1, abs(e)) for g, e in zip(got, expected))


def rows(state, title):
    """The report's rows that begin with this title."""
    return [row for row in ReportText(state['html']).rows if row[0] == title]


def answers(columns, outcome, *predictors, poisson):
    return {**BASE, **({'has-exposure': 'false'} if poisson else {'grouping': 'individual'}),
            'response': select(columns, outcome), 'predictors': select(columns, *predictors)}


def at_the_edge(session, writer, folder):
    """AtTheEdge: every coefficient has a finite estimate, though some observations are fitted at 0 or 1."""
    for poisson, x, y, wanted in ((False, FAR + [90.5, 95, 120], DIED + [1, 1, 1], '3 of the 15 observations have a fitted probability of 0 or 1, to rounding error.'),
                                  (True, FAR + [200], COUNT + [0], '1 of the 13 observations has a fitted count of 0, to rounding error.')):
        name = 'PoissonRegression' if poisson else 'LogisticRegression'
        columns = [('Outcome', y), ('Far', x)]
        run = ask(session, name, answers(columns, 0, 1, poisson=poisson), keep=True)
        try:
            model = ask(session, name + 'Model', {}, parent=run['id'])
        finally:
            session.close(run['id'])
        expected = r(f'f <- glm({vector(y)} ~ {vector(x)}, family = {"poisson" if poisson else "binomial"}, control = list(epsilon = 1e-12, maxit = 100)); '
                     'cat(coef(f), deviance(f), f$null.deviance - deviance(f), df.residual(f), f$df.null - df.residual(f))')
        values = run['values']
        got = [float(rows(model, title)[0][1]) for title in ('Constant' if poisson else '(intercept)', 'Far')] + [
            values['dev'], values['x2'], values['df_dev' if poisson else 'df'], values['df_x2' if poisson else 'df_lr']]
        check(near(got, expected, 1e-7), f"{name} with observations far out has R's coefficients, deviance, likelihood ratio and degrees of freedom", (got, expected))
        check([w for w in warnings(run) if 'rounding error' in w] == [wanted], f'{name} with observations far out says how many are fitted at the edge', warnings(run))
        verify(writer, folder, name + '-edge', run['record'], equal('coef(fit), deviance(fit)', got[:3], '1e-6'))


def infinite(session, writer, folder):
    """InfiniteReports: nobody in a group had the outcome (or, matched, only controls had the exposure)."""
    columns = [('Ill', ILL), ('Attacks', ATTACKS), ('Days', DAYS), ('Vaccine', VACCINE), ('Dose', DOSE), ('Pair', [i // 2 + 1 for i in range(24)]),
               ('Case', [1 - i % 2 for i in range(24)]), ('Vaccine', [1 if i in (1, 9, 15) else 0 for i in range(24)])]
    two = f'd <- {vector(DOSE)}; v <- {vector(VACCINE)}; '
    cases = [
        ('LogisticRegression', answers(columns, 0, 3, 4, poisson=False), 'for example, nobody in a group has the outcome.',
         two + f'cat(exp(coef(glm({vector(ILL)} ~ v + d, family = binomial, control = list(epsilon = 1e-12, maxit = 100)))[3]))', lambda row: float(row[1])),
        ('PoissonRegression', answers(columns, 1, 3, 4, poisson=True), 'as happens when a group has no events.',
         two + f'cat(coef(glm({vector(ATTACKS)} ~ v + d, family = poisson, control = list(epsilon = 1e-12, maxit = 100)))[3])', lambda row: float(row[1].split(' = ')[1])),
        ('CoxRegression', {'times': select(columns, 2), 'events': select(columns, 0), 'predictors': select(columns, 3, 4), 'strata': {'skip': True},
                           'centre-continuous-covariates': False, 'useTimesAdjustment': False}, 'for example, nobody in a group had the event.',
         two + f'cat(coef(survival::coxph(survival::Surv({vector(DAYS)}, {vector(ILL)}) ~ v + d, ties = "breslow"))[2])', lambda row: float(row[1].split(' = ')[1])),
        ('ConditionalLogisticRegression', {'show-counts': False, 'stratum': select(columns, 5), 'case-control': select(columns, 6), 'predictors': select(columns, 7, 4)},
         'as happens when the cases that differ from their controls always differ in the same direction.',
         f'suppressMessages(library(survival)); cat(coef(clogit({vector(columns[6][1])} ~ {vector(columns[7][1])} + {vector(DOSE)} + strata({vector(columns[5][1])})))[2])', lambda row: float(row[1])),
    ]
    for name, given, example, text, dose in cases:
        run = ask(session, name, given)
        said = [w for w in warnings(run) if 'infinite' in w]
        check(len(said) == 1 and re.sub('^warning: ', '', said[0], flags=re.I).startswith('the coefficient of Vaccine may be infinite, as happens ') and example in said[0]
              and said[0].endswith('should not be relied upon; the other coefficients and the likelihood ratio test stand.') and 'Dose' not in said[0],
              f'{name} names the coefficient that may be infinite, once', said)
        got, expected = dose(rows(run, 'Dose')[0]), r(text)
        check(near([got], expected, 1e-6), f"{name} gives the other coefficient as R does", (got, expected))
        if name != 'CoxRegression':   # the Cox report gives the intervals in a follow-on
            check(any('* to *' in cell for row in rows(run, 'Vaccine') for cell in row), f'{name} gives the coefficient that may be infinite no interval', rows(run, 'Vaccine'))
        check('accuracy' not in json.loads(run['record'])['parameters'], f'{name} records no precision', None)
        estimate = f'log({got!r})' if name == 'LogisticRegression' else repr(got)
        verify(writer, folder, name + '-infinite', run['record'], f"stopifnot(abs(unname(coef(fit)['Dose']) - {estimate}) < 1e-6)\n")


def many_rows(session, writer, folder):
    """ManyObservations, with 100,000 rows as the change log says: a table of the rows squared would be 80 GB."""
    n, draw = 100000, random.Random(7)
    x = [4 * i / n - 2 for i in range(n)]
    columns = [('Y', [1 if draw.random() < 1 / (1 + math.exp(-.5 * v)) else 0 for v in x]), ('Count', [sum(draw.random() < math.exp(.5 * v) / 8 for _ in range(8)) for v in x]), ('X', x)]
    (folder / 'many.csv').write_text('Y,Count,X\n' + '\n'.join(f'{a},{b},{c!r}' for a, b, c in zip(*(values for _, values in columns))) + '\n')
    slopes = r(f'd <- read.csv({json.dumps(str(folder / "many.csv"))}); cat(coef(glm(Y ~ X, family = binomial, data = d, control = list(epsilon = 1e-12)))[2], '
               'coef(glm(Count ~ X, family = poisson, data = d, control = list(epsilon = 1e-12)))[2])')
    for poisson, slope in zip((False, True), slopes):
        name = 'PoissonRegression' if poisson else 'LogisticRegression'
        run = ask(session, name, answers(columns, 1 if poisson else 0, 2, poisson=poisson))
        cell = rows(run, 'X')[0][1]
        got = float(cell.split(' = ')[1]) if poisson else math.log(float(cell))
        check(near([got], [slope], 1e-7), f"{name} of 100,000 rows has R's slope", (got, slope))


if __name__ == '__main__':
    (ROOT / '.build').mkdir(exist_ok=True)
    folder = Path(tempfile.mkdtemp(prefix='regression-limits-', dir=ROOT / '.build'))
    session, writer, stopped = Session(), ScriptWriter(), []
    try:
        for name, group in (('at the edge', at_the_edge), ('coefficients that may be infinite', infinite), ('100,000 rows', many_rows)):
            try:
                group(session, writer, folder)
            except Exception as error:
                stopped.append(name)
                print('FAIL:', name, 'stopped:', ' '.join(f'{type(error).__name__}: {error}'[:3000].split()), flush=True)
    finally:
        writer.close()
        session.finish()
    print(f'REGRESSION LIMITS: {len(PASSED)} checks passed, {len(FAILED) + len(stopped)} failed', flush=True)
    if FAILED or stopped:
        print('Retained test artifacts:', folder, flush=True)
        sys.exit(1)
    shutil.rmtree(folder)
