"""Focused 5.3.5 regressions through the Mac operation host, with base-R oracles.

Fixtures mirror the verified upstream PairwiseDifferencesChecks,
MixedSelectionChecks and LogisticStackingChecks at 3de5558. The alignment
records follow 5.3.6 (506cb4bf), whose run record leaves out a selection's tail
rows blank in every frame (RunRecord.KeptRows). They exercise actual worksheet
answers and follow-on operations rather than calling builtins directly.

The selection_end checks are for worksheet selections that run past the data
(Edit > Select All, a rectangle dragged past them, a last row typed below them):
the columns end where Windows ends them (CellArrayProcessor.ProcessCellArray),
and only the modes that keep rows for alignment keep the blank ones.
"""
from html.parser import HTMLParser
import hashlib
import json
import math
import os
from pathlib import Path
import re
import subprocess
import tempfile

from r_runtime import rscript
from test_menu import ROOT, Session, columns


PREFERENCES = {'decp': '12', 'pdecp': '7', 'use-default-ci': True, 'default-ci': '95'}
NUMBER = r'[-+]?(?:\d+(?:\.\d*)?|\.\d+)(?:[Ee][-+]?\d+)?'


def worksheet(title, values):
    """The ordinary Mac worksheet bridge retains the selected physical rows."""
    answer = columns(values)
    answer['columns'][0]['title'] = title
    answer['preserveRows'] = True
    return answer


def recorded_worksheet(titles, values):
    """Deliberately omit preserveRows: the operation's acquisition mode must align."""
    assert titles and len(titles) == len(values) and len({len(v) for v in values}) == 1
    return {
        'source': 'Shared-engine-update.xlsx / Data',
        'columns': [{'title': title, 'values': list(column)} for title, column in zip(titles, values)],
        'range': {'firstRow': 2, 'lastRow': len(values[0]) + 1, 'columns': list(range(len(titles)))},
        'worksheet': {'workbook': 'Shared-engine-update.xlsx',
                      'workbookPath': '/tmp/Shared-engine-update.xlsx',
                      'sheet': 0, 'sheetName': 'Data', 'hasTitle': True, 'titles': titles},
    }


def value_hash(values):
    return hashlib.sha256('\n'.join('' if v is None else str(v) for v in values).encode()).hexdigest()[:16]


def r_vector(text, name):
    match = re.search(r'^' + re.escape(name) + r' <- c\(', text, re.M)
    assert match, (name, text)
    # Read complete quoted tokens before interpreting commas or parentheses;
    # both are legitimate characters in worksheet labels.
    token = re.compile(r'\s*("(?:\\.|[^"\\])*"|NA|' + NUMBER + r')\s*([,)])')
    position, values = match.end(), []
    while True:
        item = token.match(text, position)
        assert item, (name, text[position:position + 120])
        value = item[1]
        values.append(None if value == 'NA' else json.loads(value) if value.startswith('"') else float(value))
        if item[2] == ')':
            return values
        position = item.end()


def compare(actual, expected, label, tolerance=2e-8):
    assert len(actual) == len(expected), (label, actual, expected)
    for got, want in zip(actual, expected):
        assert math.isfinite(got) and math.isclose(got, want, rel_tol=tolerance,
                                                   abs_tol=tolerance * 1e-4), (label, got, want)


def output_columns(result, expected_lengths):
    """Reconstruct by coordinates: omitted missing cells must not compact rows."""
    assert len(result['frames']) == 1, result['frames']
    frame = result['frames'][0]
    assert frame['lengths'] == expected_lengths, frame
    assert frame['columns'] == len(expected_lengths), frame
    assert frame['rows'] == max(expected_lengths) + 1 and frame['headerRow'], frame
    cells = {}
    for cell in frame['cells']:
        position = (cell['col'], cell['row'])
        assert position not in cells, ('duplicate output coordinate', cell)
        assert 0 <= cell['col'] < len(expected_lengths), cell
        assert 0 <= cell['row'] <= expected_lengths[cell['col']], cell
        cells[position] = cell
    return [[float(cells[(col, row)]['text']) if (col, row) in cells else None
             for row in range(1, length + 1)]
            for col, length in enumerate(expected_lengths)]


class ReportText(HTMLParser):
    def __init__(self, source):
        super().__init__()
        self.parts = []
        self.rows = []
        self.row = None
        self.cell = None
        self.feed(source)
        self.text = ' '.join(' '.join(self.parts).split())

    def handle_starttag(self, tag, attrs):
        if tag == 'tr':
            self.row = []
        elif tag in ('td', 'th'):
            self.cell = []

    def handle_data(self, value):
        self.parts.append(value)
        if self.cell is not None:
            self.cell.append(value)

    def handle_endtag(self, tag):
        if tag in ('td', 'th') and self.cell is not None:
            assert self.row is not None
            self.row.append(' '.join(' '.join(self.cell).split()))
            self.cell = None
        elif tag == 'tr' and self.row is not None:
            self.rows.append(self.row)
            self.row = None


def r_references():
    # Complete cases must be removed BEFORE stacking equal covariate patterns.
    # Individual-row glm has the same coefficients but a different deviance.
    code = '''
options(digits=17)
emit <- function(name, values) cat(name, sprintf("%.17g", values), "\\n")
emit("differences_2x3", as.vector(t(outer(c(1,3), c(10,20,30), "-"))))
emit("differences_3x2", as.vector(t(outer(c(1,2,3), c(10,30), "-"))))
emit("differences_edges", as.vector(t(outer(c(1,3), c(10,30,40), "-"))))
y <- c(1,3,5)
walsh <- outer(y,y,"+")/2
emit("walsh", unlist(lapply(seq_along(y), function(i) walsh[i,i:length(y)])))
x <- c(1,1,1,1,2); y <- c(10,20,30,40,50)
pairs <- combn(seq_along(x),2)
eligible <- pairs[,x[pairs[1,]] != x[pairs[2,]],drop=FALSE]
emit("tied_slopes", (y[eligible[2,]]-y[eligible[1,]])/(x[eligible[2,]]-x[eligible[1,]]))
group <- factor(c("A","B",NA,"B","A"), levels=c("A","B"))
fit <- lm(c(1,2,20,2,1) ~ group)
emit("categorical", c(nobs(fit), unname(coef(fit))))
base <- data.frame(x=0:4, response=c(5,8,11,14,16), total=rep(20,5), prior=1)
incomplete <- data.frame(x=0, response=3, total=NA_real_, prior=1)
for (name in c("base", "before", "after")) {
  raw <- switch(name, base=base, before=rbind(incomplete,base), after=rbind(base,incomplete))
  complete <- raw[complete.cases(raw),,drop=FALSE]
  stacked <- aggregate(cbind(response,total) ~ x+prior, data=complete, FUN=sum)
  fit <- glm(cbind(response,total-response) ~ x, data=stacked,
             family=binomial(), weights=prior, control=glm.control(epsilon=1e-12,maxit=200))
  emit(paste0("logistic_",name), c(unname(coef(fit)), unname(sqrt(diag(vcov(fit)))),
                                 deviance(fit), df.residual(fit), nobs(fit)))
}
fit <- chisq.test(c(67,83,29,8), p=c(.44,.45,.08,.03))
emit("goodness_of_fit", c(fit$statistic, fit$parameter, fit$p.value))
# The help's aspirin trials: treated and their deaths, controls and their deaths.
n1 <- c(615,758,832,317,810,2267,8587); a <- c(49,44,102,32,85,246,1570)
n2 <- c(624,771,850,309,406,2257,8600); b <- c(67,64,126,38,52,219,1720)
total <- n1+n2; deaths <- a+b
emit("relative_risk", sum(a*n2/total)/sum(b*n1/total))
emit("risk_difference", sum((a*n2-b*n1)/total)/sum(n1*n2/total))
observed_less_expected <- sum(a-n1*deaths/total)
variance <- sum(n1*n2*deaths*(total-deaths)/(total^2*(total-1)))
emit("peto", c(exp(observed_less_expected/variance), observed_less_expected/sqrt(variance)))
fit <- mantelhaen.test(array(rbind(a,b,n1-a,n2-b), dim=c(2,2,7)), correct=TRUE)
emit("mantel", c(fit$estimate, fit$statistic, fit$p.value))
groups <- list(c(5,7,6,9,8), c(8,11,10), c(12,9,14,13))
fit <- anova(lm(unlist(groups) ~ factor(rep(1:3, lengths(groups)))))
emit("one_way", c(fit$"F value"[1], fit$Df))
'''
    output = subprocess.check_output([rscript(), '--vanilla', '-e', code], text=True)
    references = {}
    for line in output.splitlines():
        name, *values = line.split()
        assert name not in references, output
        references[name] = list(map(float, values))
    assert set(references) == {'differences_2x3', 'differences_3x2', 'differences_edges',
                               'walsh', 'tied_slopes', 'categorical', 'logistic_base',
                               'logistic_before', 'logistic_after', 'goodness_of_fit', 'relative_risk',
                               'risk_difference', 'peto', 'mantel', 'one_way'}, output
    return references


def pairwise_checks(session, reference):
    cases = [
        ('2x3', [1, None, 3], [10, 20, 30]),
        ('3x2', [1, 2, 3, None], [None, 10, None, 30]),
        ('edges', [None, 1, 3, None], [10, None, 30, 40]),
    ]
    for label, x, y in cases:
        result = session.run('PairDifferences', {'x': worksheet('X', x),
                                                'y': worksheet('Y', y)}, PREFERENCES)
        expected = reference['differences_' + label]
        compare(output_columns(result, [6])[0], expected, label)
    print('PASS: Cartesian differences retain all six X-major combinations with unequal observed counts and edge/interior missing values', flush=True)

    means = session.run('PairMeans', {'y': worksheet('Y', [None, 1, 3, 5, None])}, PREFERENCES)
    compare(output_columns(means, [6])[0], reference['walsh'], 'Walsh means')
    # 1448*1449/2 = 1,049,076, just beyond the real Mac worksheet limit.
    # The method must reject before constructing a million-cell output frame.
    ident, state = session.start('PairMeans', PREFERENCES)
    try:
        assert state['state'] == 'input' and state['prompt']['name'] == 'y', state
        response = session.request(action='answer', id=ident, token=state['token'],
                                   value=worksheet('Y', [1] * 1448))
        assert not response.get('error'), response
        state = session.wait(ident)
        assert state['state'] == 'failed' and state['error'] == 'Pairwise: Too many data.', state
        assert not state['frames'], state['frames']
    finally:
        session.close(ident)
    print('PASS: Walsh means agree with R and exceeding the worksheet row limit returns a clear error without an output frame', flush=True)

    # 65,536 squared is 2**32: the Cartesian product must be checked in a
    # wide integer before narrowing it or allocating/enumerating output rows.
    ident, state = session.start('PairDifferences', PREFERENCES)
    try:
        for name in ('y', 'x'):
            assert state['state'] == 'input' and state['prompt']['name'] == name, state
            response = session.request(action='answer', id=ident, token=state['token'],
                                       value=worksheet(name.upper(), [1] * 65536))
            assert not response.get('error'), response
            state = session.wait(ident)
        assert state['state'] == 'failed' and state['error'] == 'Pairwise: Too many data.', state
        assert not state['frames'], state['frames']
    finally:
        session.close(ident)
    print('PASS: a 2**32 Cartesian product is rejected before integer narrowing or output allocation', flush=True)

    slopes = session.run('PairSlopes', {'x': worksheet('X', [1, 1, 1, 1, 2]),
                                        'y': worksheet('Y', [10, 20, 30, 40, 50]),
                                        'calculate-slope': False}, PREFERENCES)
    compare(output_columns(slopes, [4])[0], reference['tied_slopes'], 'tied-X slopes')
    empty = session.run('PairSlopes', {'x': worksheet('X', [1] * 5),
                                       'y': worksheet('Y', [10, 20, 30, 40, 50]),
                                       'calculate-slope': False}, PREFERENCES)
    assert output_columns(empty, [0]) == [[]]
    print('PASS: tied X values produce exactly four eligible slopes and constant X produces zero rows, without phantom zeros', flush=True)


def categorical_checks(session, reference):
    groups = worksheet('group', ['A', 'B', None, 'B', 'A'])
    choose_a = {'Choose the reference category for group': '0'}
    dummies = session.run('DummyVariables', {'data': groups, **choose_a}, PREFERENCES)
    assert output_columns(dummies, [5]) == [[0.0, 1.0, None, 1.0, 0.0]], dummies['frames']

    model = session.run('MultipleLinearRegression', {
        'outcome': recorded_worksheet(['Y'], [[1, 2, 20, 2, 1]]),
        'predictors': recorded_worksheet(['group'], [['A', 'B', None, 'B', 'A']]),
        'calculateIntercept': True, 'useWeights': False, **choose_a,
    }, PREFERENCES, keep=True)
    try:
        record = json.loads(model['record'])
        predictors = next(item for item in record['inputs'] if item['name'] == 'predictors')
        assert predictors['kind'] == 'entered' and 'mode' not in predictors, predictors
        assert [column['values'] for column in predictors['columns']] == [[0, 1, None, 1, 0]], predictors
        text = ReportText(model['html']).text
        coefficients = [(int(index), float(value)) for index, value in
                        re.findall(r'\bb(\d+)\s*=\s*(' + NUMBER + ')', text)]
        assert [index for index, _ in coefficients] == [0, 1], text
        anova = session.run('MultipleLinearRegressionAnova', {}, PREFERENCES, parent=model['id'])
        actual = [anova['values']['tot_df'] + 1] + [value for _, value in coefficients]
        compare(actual, reference['categorical'], 'missing categorical complete-case model')
        assert actual == [4, 1, 1], actual
        assert anova['values']['res_df'] == 2, anova['values']
    finally:
        session.close(model['id'])
    print('PASS: categorical dummy retains its missing row and the actual regression uses four cases with intercept/slope 1, matching R', flush=True)


def mixed_predictor_case(session, label, x, y, normalized, expected_dummies,
                         expected_coefficients, coding_prompt, reread=False):
    source = recorded_worksheet(['X'], [x])
    model = session.run('MultipleLinearRegression', {
        'outcome': recorded_worksheet(['Y'], [y]), 'predictors': source,
        'calculateIntercept': True, 'useWeights': False,
        'Choose the reference category for X': '0' if expected_dummies is not None else '-2',
    }, PREFERENCES, keep=True)
    try:
        asked = any(h['title'] == 'Reference category for X' for h in model['history'])
        assert asked == coding_prompt, (label, 'coding prompt', asked, coding_prompt, model['history'])
        record = json.loads(model['record'])
        predictors = next(item for item in record['inputs'] if item['name'] == 'predictors')
        if expected_dummies is not None:
            assert predictors['kind'] == 'entered' and 'mode' not in predictors, (label, predictors)
            assert [c['values'] for c in predictors['columns']] == expected_dummies, (label, predictors)
        else:
            assert predictors['kind'] == 'frame' and predictors['mode'] == 'NumericPreserveRows', (label, predictors)
            assert predictors['columns'][0]['hash'] == value_hash(normalized), (label, predictors)
        coefficients = [(int(index), float(value)) for index, value in re.findall(
            r'\bb(\d+)\s*=\s*(' + NUMBER + ')', ReportText(model['html']).text)]
        assert [index for index, _ in coefficients] == list(range(len(expected_coefficients))), (label, coefficients)
        compare([value for _, value in coefficients], expected_coefficients, label)
        anova = session.run('MultipleLinearRegressionAnova', {}, PREFERENCES, parent=model['id'])
        assert anova['values']['tot_df'] + 1 == sum(v is not None for v in normalized), (label, anova['values'])
        if reread:
            # Force the actual unheld pointer reader, with the SAME worksheet
            # marker text that mode 109 accepted before persisting mode 108.
            record.pop('data', None)
            frames = [{'name': 'outcome', 'columns': [{'title': 'Y', 'values': y}]},
                      {'name': 'predictors', 'columns': source['columns']}]
            output = subprocess.check_output([
                str(ROOT / 'Tests/engine-driver'),
                os.environ.get('STATSDIRECT_TEST_ENGINE', str(ROOT / 'FullEngine/publish/StatsDirectEngine.dylib')),
                'statsdirect_r_script'], input=json.dumps({'record': record, 'frames': frames}) + '\n', text=True)
            script = json.loads(output)
            assert script.get('hasRecipe') and not script.get('dataUnavailable'), (label, script)
            assert script['asked'] == ['outcome', 'predictors'] and not script['relocate'], (label, script)
            assert 'has changed in the workbook' not in script['text'], (label, script)
            # The data block keeps the marked rows missing in place; since 5.3.7 the recipe then keeps complete cases
            # jointly (complete.cases(outcome, predictors, weights)), so R fits the six aligned pairs.
            assert re.search(r'^predictors <- list\("X" = c\(1, 2, 3, NA, 1, 2, 3, NA\)\)$', script['text'], re.M), (label, script['text'])
            verify = '\nstopifnot(identical(as.numeric(predictors[[1]]), c(1,2,3,1,2,3)), identical(as.numeric(outcome), c(2,4,6,2,4,6)))\n'
            result = subprocess.run([rscript(), '--vanilla', '-e', script['text'] + verify],
                                    text=True, capture_output=True, timeout=30)
            assert result.returncode == 0, (label, result.stdout, result.stderr)
    finally:
        session.close(model['id'])


def mixed_predictor_checks(session):
    markers = [None, '.', ' MISSING ', ' nA ', ' N/a ', 'nAn', ' nUlL ', ' * (MiSsInG) ', ' * ', ' ']
    label = 'label * (missing) note'
    repeated = [1, 2, 3, None, 1, 2, 3, None]
    cases = [
        ('mixed text missing markers',
         ['A', 'B'] + markers + ['B', 'A'], [1, 2] + [20] * len(markers) + [2, 1],
         ['A', 'B'] + [None] * len(markers) + ['B', 'A'],
         [[0, 1] + [None] * len(markers) + [1, 0]], [1, 1], True, False),
        ('legitimate missing-label substring',
         ['A', 'B', label, 'A', 'B', label], [1, 2, 3, 1, 2, 3],
         ['A', 'B', label, 'A', 'B', label],
         [[0, 1, 0, 0, 1, 0], [0, 0, 1, 0, 0, 1]], [1, 1, 2], True, False),
        ('repeated numeric categories with missing rows',
         repeated, [2, 4, 6, 100, 2, 4, 6, 200], repeated,
         [[0, 1, 0, None, 0, 1, 0, None], [0, 0, 1, None, 0, 0, 1, None]], [2, 2, 4], True, False),
        ('distinct numeric values use observed-count threshold',
         [None, 1, 2, 3, None], [10, 2, 4, 6, 20], [None, 1, 2, 3, None],
         None, [0, 2], False, False),
        ('continuous marked numeric predictor mode-108 pointer reread',
         [1, 2, 3, ' NA ', 1, 2, 3, ' nUlL '], [2, 4, 6, 100, 2, 4, 6, 200], repeated,
         None, [0, 2], True, True),
    ]
    failures = []
    for case in cases:
        try:
            mixed_predictor_case(session, *case)
            print('PASS:', case[0], flush=True)
        except AssertionError as error:
            failures.append((case[0], str(error)))
            print('FAIL:', case[0], str(error), flush=True)
    assert not failures, failures


def alignment_record_checks(session):
    # The original regression lost a leading blank independently in one column,
    # then padded at the tail: it silently changed the mean from -52 to -50.
    x = [None] + list(range(2, 101)) + [None]
    y = [2 * i + i % 3 for i in range(1, 101)] + [None]
    # Since 5.3.6 (RunRecord.KeptRows) the record keeps the selected rows up to the last one holding a value in any column: the
    # 101st row, blank in both columns, is not data and is left out of the pointers, their hashes and the held values, while the
    # leading blank of x stays; a reread brings back exactly the recorded rows.
    kept_x, kept_y = x[:100], y[:100]
    source = recorded_worksheet(['Before', 'After'], [x, y])
    paired = session.run('TPaired', {'data': source, 'doAgreement': False}, PREFERENCES)
    assert paired['values']['n'] == 99 and paired['values']['df'] == 98, paired['values']
    compare([paired['values']['mean']], [-52], 'paired row alignment without payload flag')
    record = json.loads(paired['record'])
    acquired = next(item for item in record['inputs'] if item['name'] == 'data')
    assert acquired['kind'] == 'frame' and acquired['mode'] == 'NumericPreserveRows', acquired
    assert [c['hash'] for c in acquired['columns']] == [value_hash(kept_x), value_hash(kept_y)], acquired
    assert [c['rows'] for c in acquired['columns']] == [[1, 101], [1, 101]], acquired
    assert [record['data']['data'][title] for title in ('Before', 'After')] == [kept_x, kept_y], record['data']

    # Clear only the optional small-data cache to take the real pointer-only
    # path, exactly as a large saved run does, without a large statistical fit.
    record.pop('data', None)
    writer = subprocess.Popen([str(ROOT / 'Tests/engine-driver'),
                               os.environ.get('STATSDIRECT_TEST_ENGINE', str(ROOT / 'FullEngine/publish/StatsDirectEngine.dylib')),
                               'statsdirect_r_script'], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)

    def write(current_record, frames):
        writer.stdin.write(json.dumps({'record': current_record, 'frames': frames}) + '\n')
        writer.stdin.flush()
        result = json.loads(writer.stdout.readline())
        assert result.get('hasRecipe') and not result.get('dataUnavailable'), result
        assert not result.get('relocate') and 'has changed in the workbook' not in result['text'], result
        return result

    try:
        for mode in ('NumericPreserveRows', '108'):
            acquired['mode'] = mode
            script = write(record, [{'name': 'data', 'columns': [{'title': c['title'], 'values': c['values'][:100]} for c in source['columns']]}])
            assert script['asked'] == ['data'], script
            assert r_vector(script['text'], 'before') == kept_x, script['text']
            assert r_vector(script['text'], 'after') == kept_y, script['text']
        print('PASS: paired inputs align without preserveRows; numeric origins persist as mode 108 and named/numeric pointer rereads retain the 100 recorded rows and the leading blank, the wholly blank 101st row left out of the record (5.3.6)', flush=True)

        # Ten matched pairs, five case-only exposures and one control-only:
        # finite conditional logistic estimate log(5), plus a wholly blank tail.
        stratum = [i for i in range(1, 11) for _ in (0, 1)] + [None]
        # A legitimate label containing the displayed missing marker is still
        # a real stratum; only the actual blank tail is missing.
        stratum[:2] = ['stratum * (missing) note'] * 2
        case = [1, 0] * 10 + [None]
        exposure = [1, 0, 1, 0, 1, 1, 0, 1, 1, 0, 0, 0, 1, 0, 1, 1, 0, 0, 1, 0] + [None]
        answers = {'stratum': recorded_worksheet(['Pair'], [stratum]),
                   'case-control': recorded_worksheet(['Case'], [case]),
                   'predictors': recorded_worksheet(['Exposure'], [exposure]),
                   'show-counts': False}
        conditional = session.run('ConditionalLogisticRegression', answers, PREFERENCES)
        estimates = [row for row in ReportText(conditional['html']).rows
                     if len(row) == 5 and row[0] == 'Exposure']
        assert len(estimates) == 1, conditional['html']
        compare([float(estimates[0][1])], [math.log(5)], 'matched-pair estimate with blank tail')
        conditional_record = json.loads(conditional['record'])
        strata = next(item for item in conditional_record['inputs'] if item['name'] == 'stratum')
        assert strata['kind'] == 'frame' and strata['mode'] == 'CategoryCombineAllColumns', strata
        # the wholly blank 21st row is not data: left out of every frame's pointers and hashes alike (5.3.6), the same 20 rows for all three
        assert strata['columns'][0]['rows'] == [1, 21], strata
        assert strata['columns'][0]['hash'] == value_hash(stratum[:20]), strata
        numeric = next(item for item in conditional_record['inputs'] if item['name'] == 'predictors')
        assert numeric['kind'] == 'frame' and numeric['mode'] == 'NumericPreserveRows', numeric
        assert numeric['columns'][0]['rows'] == [1, 21] and numeric['columns'][0]['hash'] == value_hash(exposure[:20]), numeric
        conditional_record.pop('data', None)
        frames = [{'name': name, 'columns': [{'title': c['title'], 'values': c['values'][:20]} for c in answers[name]['columns']]}
                  for name in ('stratum', 'case-control', 'predictors')]
        script = write(conditional_record, frames)
        assert script['asked'] == ['stratum', 'case-control', 'predictors'], script
        assert r_vector(script['text'], 'stratum') == [str(v) for v in stratum[:20]], script['text']
        assert r_vector(script['text'], 'case') == case[:20], script['text']
        assert re.search(r'"Exposure" = c\([^)]*\)', script['text']) and not re.search(r'"Exposure" = c\([^)]*, NA\)', script['text']), script['text']
        print('PASS: aligned conditional-logistic stratum records mode 5; its wholly blank 21st row is left out of the record (5.3.6) and the hash-checked R-pointer reread brings the 20 recorded rows', flush=True)
    finally:
        writer.stdin.close()
        writer.wait()


def logistic_checks(session, reference):
    baseline = None
    for label in ('base', 'before', 'after'):
        x, response, total = list(range(5)), [5, 8, 11, 14, 16], [20] * 5
        if label == 'before':
            x, response, total = [0] + x, [3] + response, [None] + total
        elif label == 'after':
            x, response, total = x + [0], response + [3], total + [None]
        fit = session.run('LogisticRegression', {
            'grouping': 'grouped',
            'intercept': True, 'weights': False, 'total': worksheet('Total', total),
            'response': worksheet('Response', response), 'predictors': worksheet('X', x),
            # Duplicating X=0 makes an integer predictor look categorical;
            # this fixture, like upstream's direct numeric fit, uses it continuously.
            'Choose the reference category for X': '-2',
        }, PREFERENCES, keep=True)
        try:
            model = session.run('LogisticRegressionModel', {}, PREFERENCES, parent=fit['id'])
            rows = ReportText(model['html']).rows
            coefficients = []
            for row in rows:
                if len(row) == 5 and re.fullmatch(NUMBER, row[1]) and re.fullmatch(NUMBER, row[2]):
                    coefficients.append((float(row[1]), float(row[2])))
            assert len(coefficients) == 2, rows
            values = model['values']
            patterns = values['idf'] + values['rank']
            actual = [item[0] for item in coefficients] + [item[1] for item in coefficients]
            actual += [fit['values']['dev'], fit['values']['df'], patterns]
            compare(actual, reference['logistic_' + label], 'grouped logistic ' + label)
            assert fit['values']['df'] == 3 and patterns == 5, actual
            text = ReportText(fit['html']).text
            warning = 'observations dropped due to missing data'
            if label == 'base':
                assert warning not in text, text
                baseline = actual
            else:
                assert '1 ' + warning in text, text
                compare(actual, baseline, 'missing TOTAL does not poison valid equal-pattern row')
        finally:
            session.close(fit['id'])
    print('PASS: grouped logistic omits a missing TOTAL before stacking, in either order, retaining five patterns and matching complete-case R coefficients, SEs and deviance', flush=True)


# A sheet used to row 299 because another of its columns is that long: Edit > Select All takes in rows 2 to 299 of every column.
LAST_USED = 299
ROW_ADVICE = '.\r\n\r\nSelect matching row ranges, checking their first and last rows and any blank or hidden rows.'


def to_row(last, titles, values):
    """The form's answer for whole columns selected from row 2 to row `last`, with blank cells below their data."""
    answer = recorded_worksheet(titles, [list(column) + [''] * (last - 1 - len(column)) for column in values])
    answer['preserveRows'] = True
    return answer


def row_count(required, fewest, most=None):
    provided = f'{fewest} rows' if most is None else f'{fewest} to {most} rows per column'
    return f'Error: each selected column must provide {required} data rows. This selection provides {provided}{ROW_ADVICE}'


def follow(session, operation, answers):
    """Session.run, also giving the number of rows each worksheet prompt asks for. It stops at a refused answer, whose words
    are then the state's prompt error."""
    ident, state = session.start(operation, PREFERENCES)
    lengths = {}
    try:
        while state['state'] == 'input' and not state['prompt'].get('error'):
            prompt = state['prompt']
            name = prompt.get('name')
            if prompt['kind'] == 'grid':
                lengths[name] = prompt.get('length')
            if name in answers:
                value = answers[name]
            elif prompt['kind'] == 'grid':
                value = {'skip': True}
            elif prompt['kind'] == 'options':
                value = {option['value']: option['selected'] for option in prompt['options']}
            elif prompt['kind'] in ('fields', 'settings'):
                value = {field['name']: field['defaultValue'] for field in prompt['fields']}
            elif prompt.get('confirmPadding'):
                value = answers['pad']
            else:
                value = prompt.get('defaultValue')
                if value is None:
                    value = prompt['options'][0]['value'] if prompt['kind'] == 'option' else False
            session.request(action='answer', id=ident, token=state['token'], value=value)
            state = session.wait(ident)
        return state, lengths
    finally:
        session.close(ident)


def completed(session, operation, answers):
    state, lengths = follow(session, operation, answers)
    assert state['state'] == 'complete', (operation, state.get('error'), (state.get('prompt') or {}).get('error'))
    return state, lengths


def refused(session, operation, answers, name, words):
    state, _ = follow(session, operation, answers)
    assert state['state'] == 'input' and state['prompt'].get('name') == name, (operation, state)
    assert state['prompt']['error'] == words, (operation, state['prompt']['error'], words)


def acquired(result, name):
    """An input's columns as the record points to them, and the values it holds."""
    record = json.loads(result['record'])
    pointer = next(item for item in record['inputs'] if item['name'] == name)
    assert pointer['kind'] == 'frame', pointer
    return pointer, list(record['data'][name].values())


def ends_at_data(result, name, last, values):
    """`last`: the last of the rows that the record gives. As on Windows it is the last one selected, or for a selection that goes with an earlier
    one the last of those (CellArrayProcessor.EndTogether, since 5.4.22)."""
    pointer, held = acquired(result, name)
    assert [c['rows'] for c in pointer['columns']] == [[1, last]] * len(values), pointer
    assert [c['hash'] for c in pointer['columns']] == [value_hash(v) for v in values], (pointer, values)
    assert held == values, (held, values)


class Writer:
    """The statsdirect_r_script entry: a record, and for one without its values the worksheet cells it points to."""
    def __init__(self):
        self.process = subprocess.Popen([
            str(ROOT / 'Tests/engine-driver'),
            os.environ.get('STATSDIRECT_TEST_ENGINE', str(ROOT / 'FullEngine/publish/StatsDirectEngine.dylib')),
            'statsdirect_r_script'], stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True)

    def write(self, record, frames=()):
        self.process.stdin.write(json.dumps({'record': record, 'frames': list(frames)}) + '\n')
        self.process.stdin.flush()
        script = json.loads(self.process.stdout.readline())
        assert script.get('hasRecipe') and not script.get('dataUnavailable'), script
        return script

    def close(self):
        self.process.stdin.close()
        self.process.wait()


def run_script(text, check=''):
    """What a script prints in R. It runs from a file, since a recipe is longer than Rscript -e takes."""
    (ROOT / '.build').mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='selection-end-', dir=ROOT / '.build') as folder:
        path = Path(folder) / 'script.R'
        path.write_text(text + check)
        result = subprocess.run([rscript(), '--vanilla', '--encoding=UTF-8', str(path)], cwd=folder, text=True, capture_output=True, timeout=60)
    assert result.returncode == 0, (result.stdout[-1500:], result.stderr[-1500:])
    return result.stdout


BLOOD_GROUPS = {'observed': ('Observed', [67, 83, 29, 8]), 'expected': ('Expected', [.44, .45, .08, .03]),
                'names': ('Group', ['O', 'A', 'B', 'AB'])}
TRIALS = {'sn': ('Treated', [615, 758, 832, 317, 810, 2267, 8587]), 'sr': ('Treated deaths', [49, 44, 102, 32, 85, 246, 1570]),
          'xn': ('Controls', [624, 771, 850, 309, 406, 2257, 8600]), 'xr': ('Control deaths', [67, 64, 126, 38, 52, 219, 1720]),
          'strata': ('Trial', ['MRC-1', 'CDP', 'MRC-2', 'GASP', 'PARIS', 'AMIS', 'ISIS-2'])}


def selection_end_checks(session, reference):
    """Whole columns selected past their data: the later prompts ask for the rows of data, the record and the script hold the data
    alone, and the figures are R's."""
    writer = Writer()
    try:
        select = lambda columns, last: {name: to_row(last, [title], [values]) for name, (title, values) in columns.items()}
        for route, last in (('Edit > Select All', LAST_USED), ('a rectangle dragged past the data', 20), ('a last row typed below the data', 60)):
            result, lengths = completed(session, 'ChiSquareGoodnessOfFit', select(BLOOD_GROUPS, last))
            assert lengths == {'observed': None, 'expected': 4, 'names': 4}, (route, lengths)
            for name, (_, values) in BLOOD_GROUPS.items():
                ends_at_data(result, name, last if name == 'observed' else 5, [values])
            compare([result['values'][key] for key in ('chi2', 'df', 'p')], reference['goodness_of_fit'], route)
            text = writer.write(json.loads(result['record']))['text']
            assert 'NA' not in text.split('\nif (!is.null(names))')[0] and '""' not in text, text
            assert [r_vector(text, name) for name in BLOOD_GROUPS] == [values for _, values in BLOOD_GROUPS.values()], text
            printed = run_script(text)
            assert 'Chi-square = %.6f  df = 3' % reference['goodness_of_fit'][0] in printed, printed
            print(f'PASS: chi-square goodness of fit on {route}: 4 rows asked for, recorded and written to a script that runs in R, with R\'s chi-square and P', flush=True)
        # The names can be skipped. R's chisq.test stops on a missing count, so the padded ones stopped it until the recipe left them out.
        result, _ = completed(session, 'ChiSquareGoodnessOfFit', select({k: BLOOD_GROUPS[k] for k in ('observed', 'expected')}, LAST_USED))
        assert 'Chi-square = %.6f' % reference['goodness_of_fit'][0] in run_script(writer.write(json.loads(result['record']))['text'])

        for operation, outputs, name in (('RelativeRiskMeta', ('rr',), 'relative_risk'), ('RiskDifference', ('rmh',), 'risk_difference'),
                                         ('PetoMeta', ('por', 'z'), 'peto'), ('Mantel', ('odds', 'chi_mantel', 'chi_p'), 'mantel')):
            result, lengths = completed(session, operation, select(TRIALS, LAST_USED))
            assert lengths == {'sn': None, 'sr': 7, 'xn': 7, 'xr': 7, 'strata': 7}, (operation, lengths)
            for prompt, (_, values) in TRIALS.items():
                ends_at_data(result, prompt, LAST_USED if prompt == 'sn' else 8, [values])
            compare([result['values'][key] for key in outputs], reference[name], operation)
            exact, _ = completed(session, operation, select(TRIALS, 8))
            assert result['values'] == exact['values'], (operation, result['values'], exact['values'])
            script, short = (writer.write(json.loads(r['record']))['text'] for r in (result, exact))
            places = lambda text: re.sub(r'(rows 1 to )\d+|(StatsDirect, ).*', r'\1\2', text)
            assert places(script) == places(short), (operation, 'the script differs from that of the data alone', script[:1500])
            printed = run_script(script)
            assert '%.6f' % abs(result['values'][outputs[0]]) in printed and 'rows not used' not in printed, (operation, printed)
            print(f'PASS: {operation} on Edit > Select All: 7 trials asked for, recorded and scripted, with the pooled estimate R gives and the figures of the 7 rows alone', flush=True)

        bars = [[3, 5, 2], [4, 1, 6]]
        result, lengths = completed(session, 'BarPlot', {'values': to_row(LAST_USED, ['North', 'South'], bars), 'labels': to_row(LAST_USED, ['Year'], [['a', 'b', 'c']])})
        assert lengths == {'values': None, 'labels': 3}, lengths
        ends_at_data(result, 'values', 4, bars)   # a table that keeps its rows beside the labels: its record ends with the data
        ends_at_data(result, 'labels', 4, [['a', 'b', 'c']])
        run_script('pdf(NULL)\n' + writer.write(json.loads(result['record']))['text'], '\nstopifnot(identical(dim(bar_values), c(2L, 3L)), !anyNA(bar_values))\n')
        print('PASS: a bar plot of Edit > Select All has 3 bars a series and 3 labels, in the record and in R', flush=True)

        # The record of a large selection holds no values, so the cells it points to are read again. Its hash covers the data alone, as
        # Windows's does; StatsDirect for Mac up to 1.2.11 hashed the blank rows too, and such a record still gets the values it held.
        observed = BLOOD_GROUPS['observed'][1]
        answers = select(BLOOD_GROUPS, LAST_USED)
        result, _ = completed(session, 'ChiSquareGoodnessOfFit', answers)
        record = json.loads(result['record'])
        del record['data']

        def cells_of(record):
            """The cells of the rows that the record names, as the app reads them."""
            last = {item['name']: item['columns'][0]['rows'][1] for item in record['inputs'] if item['name'] in BLOOD_GROUPS}
            return [{'name': name, 'columns': [dict(column, values=column['values'][:last[name] - 1]) for column in answers[name]['columns']]} for name in BLOOD_GROUPS]
        cells = cells_of(record)
        script = writer.write(record, cells)
        assert script['asked'] == list(BLOOD_GROUPS) and not script['relocate'] and 'has changed in the workbook' not in script['text'], script
        assert [r_vector(script['text'], name) for name in BLOOD_GROUPS] == [values for _, values in BLOOD_GROUPS.values()], script['text']
        older = json.loads(json.dumps(record))
        for item in older['inputs']:
            if item['name'] in BLOOD_GROUPS:
                item['columns'][0].update(rows=[1, LAST_USED], hash=value_hash(BLOOD_GROUPS[item['name']][1] + [None] * 294))
        script = writer.write(older, cells_of(older))
        assert not script['relocate'] and 'has changed in the workbook' not in script['text'], script
        assert r_vector(script['text'], 'observed') == observed + [None] * 294, script['text']
        assert r_vector(script['text'], 'names') == BLOOD_GROUPS['names'][1] + [''] * 294, script['text']   # blank labels were empty text, not missing
        # A value entered since the run, below the data but in the rows selected, is a change on Windows and here.
        cells[0]['columns'][0]['values'] = observed + [''] * 90 + [12] + [''] * 203
        script = writer.write(record, cells)
        assert script['text'].count('has changed in the workbook') == 1 and script['relocate'], script
        print('PASS: a reread of the selected rows gives the data under the hash of the data, the blank rows too under the hash an earlier Mac version recorded, and notes a value entered below the data since the run', flush=True)
    finally:
        writer.close()


def selection_end_rules(session, reference):
    """Where each column ends, and what happens when columns that must match do not."""
    groups = [[5, 7, 6, 9, 8], [8, 11, 10], [12, 9, 14, 13]]
    titles = ['One', 'Two', 'Three']
    figures = lambda result: [result['values'][key] for key in ('f', 'b_df', 'w_df')]
    result, _ = completed(session, 'OneWay', {'data': to_row(LAST_USED, titles, groups)})
    ends_at_data(result, 'data', LAST_USED, groups)
    compare(figures(result), reference['one_way'], 'one-way analysis of variance of unequal groups')
    # Separate areas of the sheet, each run past its own data.
    slices = [{'column': i, 'firstRow': 1, 'lastRow': last, 'hasTitle': True} for i, last in enumerate((9, 40, 5))]
    result, _ = completed(session, 'OneWay', {'data': {
        'source': 'Shared-engine-update.xlsx / Data', 'preserveRows': True, 'slices': slices, 'worksheet': to_row(9, titles, groups)['worksheet'],
        'columns': [{'title': t, 'values': g + [''] * (s['lastRow'] - 1 - len(g))} for t, g, s in zip(titles, groups, slices)]}})
    pointer, held = acquired(result, 'data')
    assert held == groups and [c['rows'] for c in pointer['columns']] == [[1, 9], [1, 40], [1, 5]], (pointer, held)
    compare(figures(result), reference['one_way'], 'one-way analysis of variance of separate ranges')
    print('PASS: each group ends at its own last value, in a rectangle and in separate ranges, with the F that R gives', flush=True)

    # * is an entry, so a missing last observation keeps its row; blank cells above the last value stay too.
    values = [3, None, 8, None]
    summary = lambda cells, last: completed(session, 'UnivariateSummary', {'data': to_row(last, ['X'], [cells])})[0]
    marked = summary([3, '', 8, '*'], LAST_USED)
    ends_at_data(marked, 'data', LAST_USED, [values])
    missing = lambda result: next(row for row in ReportText(result['html']).rows if 'Missing' in ' '.join(row))
    assert missing(marked) == missing(summary([3, '', 8, '*'], 5)) and '2' in ' '.join(missing(marked)), missing(marked)
    # The report counted the blank rows selected as missing observations, and a transformation wrote them back to the worksheet.
    whole = summary([3, 5, 2, 8, 6], LAST_USED)
    assert missing(whole) == missing(summary([3, 5, 2, 8, 6], 6)) and '0' in ' '.join(missing(whole)), missing(whole)
    ranks, _ = completed(session, 'Rank', {'data': to_row(LAST_USED, ['X'], [[3, 5, 2, 8, 6]])})
    assert output_columns(ranks, [5]) == [[2, 3, 1, 5, 4]], ranks['frames']
    print('PASS: a last value marked * keeps its row, blank rows below the data are not missing observations in a report, and a column written back has the rows of its data', flush=True)

    # A selection matched to an earlier one must have its number of data rows, whatever ranges were selected.
    observed, expected, names = (to_row(LAST_USED, [title], [values]) for title, values in BLOOD_GROUPS.values())
    goodness = lambda **answers: {'observed': observed, 'expected': expected, 'names': names, **answers}
    refused(session, 'ChiSquareGoodnessOfFit', goodness(expected=to_row(LAST_USED, ['Expected'], [[.44, .45, .11]])), 'expected', row_count(4, 3))
    refused(session, 'ChiSquareGoodnessOfFit', goodness(names=to_row(4, ['Group'], [['O', 'A', 'B']])), 'names', row_count(4, 3))
    refused(session, 'ChiSquareGoodnessOfFit', goodness(names=to_row(LAST_USED, ['Group'], [['O', 'A', 'B', 'AB', 'Rare']])), 'names', row_count(4, 5))
    # A name that is blank in the last row is an empty one, as in any other row (Windows 5.4.35).
    for last in (5, LAST_USED):
        result, _ = completed(session, 'ChiSquareGoodnessOfFit', goodness(names=to_row(last, ['Group'], [['O', 'A', 'B', '']])))
        ends_at_data(result, 'names', 5, [['O', 'A', 'B', '']])
        compare([result['values'][key] for key in ('chi2', 'df', 'p')], reference['goodness_of_fit'], 'a blank last name')
    # A table that keeps its rows beside other selections has a blank cell where a column ends before the others (Windows 5.4.35).
    result, lengths = completed(session, 'BarPlot', {'values': to_row(LAST_USED, ['North', 'South'], [[3, 5, 2], [4, 1]]), 'labels': to_row(LAST_USED, ['Year'], [['a', 'b', 'c']])})
    ends_at_data(result, 'values', 4, [[3, 5, 2], [4, 1, None]])
    assert lengths == {'values': None, 'labels': 3}, lengths
    # Other columns that must be equally long, selected as separate areas of unlike length, can be padded if the user agrees. The
    # record then holds the padded values themselves, as Windows's does, since no cells of the worksheet have them.
    raters = [['yes', 'no', 'yes', 'no', 'yes'], ['yes', 'no', 'no', 'no']]
    uneven = {'responses': {
        'source': 'Shared-engine-update.xlsx / Data', 'preserveRows': True, 'worksheet': to_row(6, ['First', 'Second'], raters)['worksheet'],
        'slices': [{'column': i, 'firstRow': 1, 'lastRow': len(r) + 1, 'hasTitle': True} for i, r in enumerate(raters)],
        'columns': [{'title': title, 'values': r} for title, r in zip(('First', 'Second'), raters)]}}
    result, _ = completed(session, 'Kappa', {**uneven, 'pad': True})
    padded = next(item for item in json.loads(result['record'])['inputs'] if item['name'] == 'responses')
    assert padded['kind'] == 'entered' and [len(c['values']) for c in padded['columns']] == [5, 5] and padded['columns'][1]['values'][-1] in (None, '*'), padded
    refused(session, 'Kappa', {**uneven, 'pad': False}, 'responses',
            'The groups have different numbers of observations. Choose groups of equal size, or accept padding with missing data.')
    print("PASS: a matched selection is refused in Windows's words by its rows of data, and unequal columns of one selection are padded to the longest only on agreement", flush=True)

    # Correlations, sample sizes and other numbers aligned row by row keep every row selected (NumericPreserveRows). Labels that end at their
    # data match numbers selected to theirs. Numbers selected past the end of the selected labels end there too, since Windows 5.4.22, where their
    # cells below are empty (Tests/test_selections_end_together.py). Where the labels are selected as far as the numbers, or * stands below, the labels
    # fit when they reach the last number and start with the first (Windows 5.4.19): the rows after them have an empty label, and the results are
    # those of the data alone.
    r, n, studies = [.51, .42, .4, .36], [60, 90, 130, 45], ['A', 'B', 'C', 'D']
    correlations = lambda numbers, labels: {'r': to_row(numbers, ['r'], [r]), 'n': to_row(numbers, ['n'], [n]),
                                            **({'studies': to_row(labels, ['Study'], [studies])} if labels else {})}
    exact, _ = completed(session, 'MetaCorrelation', correlations(5, 5))
    past, lengths = completed(session, 'MetaCorrelation', correlations(5, LAST_USED))
    assert lengths == {'r': None, 'n': 4, 'studies': 4} and past['values'] == exact['values'], (lengths, past['values'])
    for labels in (5, LAST_USED):
        beyond, lengths = completed(session, 'MetaCorrelation', correlations(LAST_USED, labels))
        kept = {item['name']: item for item in json.loads(beyond['record'])['inputs'] if item['name'] in lengths}
        assert beyond['values'] == exact['values'] and lengths == {'r': None, 'n': 298, 'studies': 298}, (labels, lengths, beyond['values'])
        assert [kept[name]['columns'][0]['rows'] for name in ('r', 'n')] == [[1, labels]] * 2, kept
        assert kept['studies']['kind'] == 'frame' and kept['studies']['columns'][0]['rows'] == [1, labels], kept
        assert acquired(beyond, 'studies')[1] == [studies + [''] * (labels - 5)], beyond['record']
    marked = {name: to_row(7, [name], [[*values, '', '*']]) for name, values in (('r', r), ('n', n))}
    for labels in (5, 7):
        beyond, lengths = completed(session, 'MetaCorrelation', marked | {'studies': to_row(labels, ['Study'], [studies])})
        kept = next(item for item in json.loads(beyond['record'])['inputs'] if item['name'] == 'studies')
        assert beyond['values'] == exact['values'] and lengths == {'r': None, 'n': 6, 'studies': 6}, (labels, lengths, beyond['values'])
        # Two rows more than were selected for the labels: they are kept with the record, as entered.
        assert (kept['kind'] == 'entered' and kept['columns'][0]['values'] if labels == 5 else acquired(beyond, 'studies')[1][0]) == [*studies, '', ''], kept
    # Labels that stop short of the last number, or start one row below the first, do not fit.
    short = correlations(LAST_USED, None) | {'studies': to_row(4, ['Study'], [studies[:3]])}
    refused(session, 'MetaCorrelation', short, 'studies', row_count(298, 3))
    lower = to_row(6, ['Study'], [['Heading', *studies]])
    lower['range']['firstRow'] = 3; lower['columns'][0]['values'] = lower['columns'][0]['values'][1:]; lower['worksheet']['hasTitle'] = False
    refused(session, 'MetaCorrelation', correlations(LAST_USED, None) | {'studies': lower}, 'studies',
            'Error: column A provides data from rows 3 to 6. Each selected column must provide data from rows 2 to 5.\r\n\r\n'
            'Select matching row ranges, checking their first and last rows and any blank or hidden rows.')
    unnamed, lengths = completed(session, 'MetaCorrelation', correlations(LAST_USED, None))
    pointer, held = acquired(unnamed, 'r')
    assert lengths['n'] == 298 and pointer['mode'] == 'NumericPreserveRows' and pointer['columns'][0]['rows'] == [1, 5] and held == [r], (lengths, pointer)
    totals, events = to_row(LAST_USED, ['Total'], [[100, 120, 90]]), to_row(LAST_USED, ['Events'], [[12, 20, 15]])
    named = lambda numbers: completed(session, 'ProportionMeta', {'sn': to_row(numbers, ['Total'], [[100, 120, 90]]), 'sr': to_row(numbers, ['Events'], [[12, 20, 15]]),
                                                                'strata': to_row(LAST_USED, ['Study'], [['A', 'B', 'C']])})[0]
    assert named(LAST_USED)['values'] == named(4)['values'], named(LAST_USED)['values']
    # Their scripts have as many names as numbers: rows selected below the data, a last study without a name, and two without numbers as yet.
    writer = Writer()
    for names in (studies, studies[:3], [*studies, 'E', 'F']):
        for last in (len(names) + 1, 12) if len(names) > 3 else (5, 12):
            study = {'studies': to_row(last, ['Study'], [names])}
            for operation, answers in (('MetaCorrelation', {'r': to_row(last, ['r'], [r]), 'n': to_row(last, ['n'], [n]), **study}),
                                       ('ProportionMeta', {'sn': to_row(last, ['Total'], [[100, 120, 90, 80]]), 'sr': to_row(last, ['Events'], [[12, 20, 15, 9]]), 'strata': study['studies']})):
                run_script('pdf(NULL)\n' + writer.write(json.loads(completed(session, operation, answers)[0]['record']))['text'])
    writer.close()
    print('PASS: numbers kept row by row still ask for every row selected, and labels fit them when they reach the last number, as on Windows', flush=True)

    # A column without data is left out among others with some. Too few others are asked for again.
    result, _ = completed(session, 'OneWay', {'data': to_row(LAST_USED, ['One', 'Blank', 'Two', 'Three'], [groups[0], [], *groups[1:]])})
    pointer, held = acquired(result, 'data')
    assert [c['title'] for c in pointer['columns']] == titles and [c['column'] for c in pointer['columns']] == [1, 3, 4] and held == groups, (pointer, held)
    compare(figures(result), reference['one_way'], 'one-way analysis of variance beside a blank column')
    refused(session, 'OneWay', {'data': to_row(LAST_USED, ['One', 'Blank'], [groups[0], []])}, 'data',
            'Error: you must select 2 columns or more that have data, but only one of the 2 that you selected has data.')
    windows = (ROOT / 'FullEngine/Upstream/StatsDirectUI/UI/frmSpreadsheetGear.cs').read_text(encoding='utf-8-sig')
    for words in ('ERRCOLON + "you must select " + minimumColumns + " columns" + (minimumColumns == maximumColumns ? "" : " or more") + " that have data, but "',
                  '(withData == 1 ? "only one" : "only " + withData) + " of the " + cellSelection.TotalColumns + " that you selected has data."'):
        assert words in windows, words
    # Where missing values are left out altogether, Windows refuses a column without a number. The Mac gave a rank sum of -1.8E+308.
    for blank in ([], ['*'] * 4):
        for sample in (to_row(LAST_USED, ['One', 'Blank'], [groups[0], blank]), columns(groups[0], blank or [''])):
            refused(session, 'MannWhitney', {'data': sample}, 'data', 'You must select numerical data for this function')
    print('PASS: a wholly blank column is left out among others, too few others are refused, and a sample without a number is refused as on Windows', flush=True)


if __name__ == '__main__':
    reference = r_references()
    session = Session()
    try:
        pairwise_checks(session, reference)
        categorical_checks(session, reference)
        mixed_predictor_checks(session)
        alignment_record_checks(session)
        logistic_checks(session, reference)
        selection_end_checks(session, reference)
        selection_end_rules(session, reference)
    finally:
        session.finish()
