// Results with a value for each record: what the regressions save (fitted values, residuals, limits) and the commands that work out a new column. Each value
// stands in the row of its record, in whatever order the records are, whichever of them are left out for a missing value or hidden, and wherever the
// selection starts and ends (Windows 5.4.35, tests/DecimalReadings/SavedFits.cs).
//   node Tests/saved-fits.mjs Tests/operation-driver FullEngine/publish/StatsDirectEngine.dylib
import assert from 'node:assert/strict';
import {column, connect, put, rows, selected, workbook} from './page-engine.mjs';

const engine = connect(...process.argv.slice(2, 4)), wrong = [];
// y, x, z, responders, total, 0 or 1, events and time of twelve records, in the order of x
const records = [[3.1, 1, .5, 1, 20, 0, 4, 10.5], [2.7, 2, 1.5, 2, 18, 0, 6, 12], [4.9, 3, .2, 3, 21, 1, 5, 9.5], [5.2, 4, 2.2, 3, 17, 0, 9, 14], [4.4, 5, 1.1, 5, 19, 0, 8, 11],
  [7.3, 6, .9, 6, 22, 1, 12, 13.5], [6.8, 7, 3, 5, 16, 0, 10, 10], [9.1, 8, 2.4, 9, 20, 1, 15, 12.5], [8.2, 9, 1.8, 10, 21, 0, 13, 9], [10.6, 10, .4, 12, 19, 1, 19, 11.5],
  [9.9, 11, 2.9, 11, 18, 1, 16, 10], [12.3, 12, 1.3, 15, 20, 1, 24, 13]];
const residuals = {saveFittedY: true, saveStudentised: true, saveJackknife: true};
// the analysis with the columns for its questions, and what follows it
const analyses = [
  ['Simple linear regression', 'SimpleLinearRegression', {y: [0], x: [1]}, {}, ['SimpleLinearRegressionCI']],
  ['Multiple linear regression', 'MultipleLinearRegression', {outcome: [0], predictors: [1, 2]}, {}, ['MultipleLinearRegressionResiduals', residuals]],
  ['Polynomial regression', 'PolynomialRegression', {y: [0], x: [1]}, {degree: '2'}, ['PolynomialRegressionConfidence']],
  ['Polynomial regression, another degree', 'PolynomialRegression', {y: [0], x: [1]}, {degree: '2'}, ['PolynomialRegressionChangeDegree', {degree: '3'}], ['PolynomialRegressionConfidence']],
  ['Logistic regression, groups', 'LogisticRegression', {total: [4], response: [3], predictors: [2]}, {grouping: 'grouped'}, ['LogisticRegressionFitToWorksheet']],
  ['Logistic regression, individuals', 'LogisticRegression', {response: [5], predictors: [2]}, {grouping: 'individual'}, ['LogisticRegressionFitToWorksheet', {row_type: 'individual'}]],
  ['Poisson regression', 'PoissonRegression', {response: [6], exposure: [7], predictors: [1, 2]}, {'has-exposure': 'true'}, ['PoissonRegressionFitToWorksheet']],
  ['Cox regression', 'CoxRegression', {times: [7], events: [5], predictors: [2]}, {}, ['CoxResiduals', {save: true}]],
  ['Rank', 'Rank', {data: [0]}, {}], ['Standardize', 'Standardize', {data: [0]}, {}], ['Z scores', 'TransformZSD', {data: [0]}, {}], ['Normal scores', 'Normal', {data: [0]}, {}],
  ['Empirical distribution', 'TransformECDF', {data: [0]}, {}], ['Log', 'TransformLog', {data: [0]}, {}], ['Logit', 'TransformLogit', {data: [0]}, {discrete: 'discrete'}],
  ['Ladder of powers', 'LadderPowers', {data: [0]}, {}], ['Convert units', 'ConvertUnits', {data: [0]}, {}], ['Categorise', 'GroupCategorise', {data: [0]}, {}],
  ['Apply function', 'ApplyFunction', {data: [0, 1]}, {expression: 'X1*X2', new_column_name: 'product'}],
];
const heads = ['y', 'x', 'z', 'responders', 'total', 'event', 'events', 'time'], random = seed => () => (seed = seed * 1103515245 + 12345 & 0x7fffffff) / 0x7fffffff;
// The columns that are saved: their titles and what stands in each row of the worksheet. `first`: the first row selected; `past`: the empty rows selected below;
// `hidden`: the places of hidden records in the data.
async function saved([, operation, questions, settings, ...further], data, first, past, hidden = []) {
  const above = Array.from({length: first - 2}, () => 777), hiddenSpans = hidden.map(i => ({columns: false, first: first - 1 + i, last: first - 1 + i}));
  const book = workbook(heads.map((head, c) => [head, ...above, ...data.map(row => row[c])]), {hiddenSpans}), last = first + data.length - 1 + past;
  const answers = {...settings};
  let latest;
  for (const [question, columns] of Object.entries(questions)) answers[question] = (latest = selected(book, rows(columns, first, last))).data;
  let run = await engine.run(operation, answers);
  for (const [name, given] of further) run = await engine.run(name, given, run);
  const {store} = book.sheets[0], before = new Set(heads);
  put(book, run.frames, latest);
  return Array.from({length: store.columns.length}, (_, c) => c).filter(c => store.get(c, 0) && !before.has(store.get(c, 0)))
    .map(c => {
      const at = row => store.kind(c, row - 1) === 'number' ? Number(store.get(c, row - 1)) : NaN;
      return {title: store.get(c, 0), at, rows: Array.from({length: last + 30}, (_, r) => r + 1).filter(row => row > 1 && Number.isFinite(at(row)))};
    });
}
for (const analysis of analyses) {
  const right = await saved(analysis, records, 2, 0), faults = [];
  if (!right.some(column => column.rows.length >= records.length - 1)) faults.push(`complete records: ${right.map(c => c.title + ' ' + c.rows.length).join(', ')}`);
  const next = random(7);
  for (const [what, first, past, hides] of [['from the first row', 2, 0], ['past the data', 2, 5], ['from a lower row', 6, 0], ['from a lower row and past the data', 6, 5],
    ['with hidden records', 2, 0, 2], ['with hidden records from a lower row and past the data', 6, 5, 2]]) for (let set = 0; set < 3; set++) {
    // the records in another order, with others between them that lack one of their values: of a single column, the value
    const single = Object.values(analysis[2]).flat().length === 1;
    const mixed = records.map((row, record) => ({row, record}));
    for (let i = 0; i < 3; i++) { const lacks = Math.floor(next() * 2); mixed.push({row: records[Math.floor(next() * 12)].map((v, c) => c % 2 === lacks || single ? null : v), record: -1}); }
    for (let i = 0; i < (hides ?? 0); i++) mixed.splice(3 + 5 * i, 0, {row: records[Math.floor(next() * 12)], record: -1, hidden: true});
    if (set) for (const m of mixed) m.key = next();
    if (set) mixed.sort((a, b) => a.key - b.key);
    const got = await saved(analysis, mixed.map(m => m.row), first, past, mixed.flatMap((m, i) => m.hidden ? [i] : [])).catch(error => error);
    if (got instanceof Error) { faults.push(`${what}: ${got.message}`); break; }
    const misplaced = right.flatMap((column, c) => mixed.flatMap(({record}, i) => {
      const value = got[c]?.at(first + i), wanted = record < 0 ? NaN : column.at(2 + record);
      return got[c]?.title === column.title && (Number.isNaN(wanted) ? Number.isNaN(value) : Math.abs(value - wanted) <= 1e-7 * (1 + Math.abs(wanted))) ? [] : [`${column.title} in row ${first + i}: ${value} for ${wanted}`];
    }));
    const beyond = got.flatMap(column => column.rows.filter(row => row < first || row >= first + mixed.length).map(row => `${column.title} has a value in row ${row}`));
    if (misplaced.length || beyond.length) { faults.push(`${what}: ${misplaced.length} misplaced, ${[...misplaced, ...beyond].slice(0, 2).join('; ')}`); break; }
  }
  console.log(faults.length ? `WRONG ${analysis[0]}: ${faults.join(' | ')}` : `PASS: ${analysis[0]}: ${right.length} columns, each value in the row of its record`);
  if (faults.length) wrong.push(analysis[0]);
}
// Categorise can return a longer key and counts alongside the per-record codes. Neither table may displace the other.
for (const hidden of [false, true]) for (const last of [8, 10, 14]) for (const key of [false, true]) {
  const book = workbook([['Age', 71, 70, 69, 68, 21, 52, 84]], {hiddenSpans: hidden ? [{columns: false, first: 6, last: 6}] : []});
  const source = column(book, 0), input = selected(book, rows([0], 6, last));
  const {frames} = await engine.run('GroupCategorise', {data: input.data, groups: 'ages-6', key});
  put(book, frames, input);
  const {store} = book.sheets[0];
  const check = () => {
    assert.deepEqual(column(book, 0), source);
    assert.deepEqual(column(book, 1, 9).slice(1), ['.', '.', '.', '.', '4', hidden ? '.' : '5', '7', '.']);
    if (key) {
      const labels = ["'< 1'", "'>= 1; < 5'", "'>= 5; < 15'", "'>= 15; < 35'", "'>= 35; < 65'", "'>= 65; < 75'", "'>= 75'"];
      const counts = ['0', '0', '0', '1', hidden ? '0' : '1', '0', '1'];
      if (hidden) { labels.splice(5, 0, '.'); counts.splice(5, 0, '.'); }
      assert.deepEqual(column(book, 2, labels.length + 2), ["'category'", ...labels, '.']);
      assert.deepEqual(column(book, 3, counts.length + 2), ["'count'", ...counts, '.']);
    }
  };
  check();
  store.undo();
  assert.deepEqual(column(book, 0), source);
  assert.deepEqual(column(book, 1), Array(12).fill('.'));
  store.redo();
  check();
}
console.log('PASS: Categorise with and without the longer key and counts, hidden rows and undo/redo');
engine.end();
if (wrong.length) process.exitCode = 1;
