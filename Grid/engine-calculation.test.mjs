// What the page does with the formula session's answers (engine-calculation.mjs): where each result goes and with which
// mark, what an analysis may take, what a save carries, and that nothing is shown on trust. The session here is a small
// stand-in (session-stand-in.mjs) whose answers a test can bend, to play a session that does not hold what the page
// holds. What the real engine answers for whole workbooks is checked with the engine (FormulaEngine/README.md).
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {follow} from './session-stand-in.mjs';
import {applyAll, applyChanged, applyFormulaTexts} from './engine-calculation.mjs';
import {checkColumnData, columnValues} from './analysis-source.mjs';

// Numbers as the session sends them in a block: base64 of eight bytes each, the least significant first.
const numberBytes = values => {
  const bytes = Buffer.alloc(values.length * 8);
  values.forEach((v, i) => bytes.writeDoubleLE(v, i * 8));
  return bytes.toString('base64');
};
const cell = (col, row, text, formula = '', kind = 'number') => ({col, row, text: String(text), formula, kind});
const sheetOf = (cells, more = {}) => ({name: 'Data', cells, headerRow: false, columns: 8, rows: 40, arrayMetadata: true, protectedFormulaCells: [], ...more});

// A workbook in the page with no session: for what applyAll and applyChanged do with a reply.
function workbook(cells, more) {
  const w = new WorkbookStore();
  w.enableFormulaAuthoring();
  w.load({name: 'Engine.xlsx', id: 'engine', calculation: {}, formulaCount: cells.filter(x => x.formula).length, sheets: [sheetOf(cells, more)]});
  return w;
}
// What the grid, Copy and the analyses go by for one cell.
const shown = (store, c, r) => {
  const id = c + ',' + r, out = {kind: store.kind(c, r), text: store.get(c, r)};
  if (out.kind === 'number') out.number = store.cols[c].numAt(r);
  if (store.calcErrors.has(id)) out.error = store.calcErrors.get(id);
  if (store.calcPreview.has(id)) out.preview = store.calcPreview.get(id);
  if (store.calcWarnings.has(id)) out.why = store.calcWarnings.get(id);
  return out;
};
// Whether an analysis is given the cell.
const analysed = (w, c, r) => {
  try { checkColumnData(columnValues(w, 0, {columns: [c], first: r + 1, last: r + 1})); return true; } catch { return false; }
};

test('each result goes into its cell with the mark of its standing', () => {
  const formulas = ['A1*2', 'A1*3', 'A1*4', 'A1*5', 'A1*6', 'A1*7', 'A1/0', 'NOTKNOWN(A1)', 'A1&""'];
  const w = workbook([cell(0, 0, 5), ...formulas.map((f, r) => cell(1, r, 0, f))]), {store} = w.sheets[0];
  const tally = applyAll(w.sheets, {formulas: 9, count: 9, cells: [
    {s: 0, r: 0, c: 1, n: 10},
    {s: 0, r: 1, c: 1, t: 'fifteen'},
    {s: 0, r: 2, c: 1, b: true},
    {s: 0, r: 3, c: 1, n: 25, preview: true, saved: true},
    {s: 0, r: 4, c: 1, t: 'thirty', preview: true},
    {s: 0, r: 5, c: 1, n: 35, preview: true, held: true},
    {s: 0, r: 6, c: 1, e: '#DIV/0!'},
    {s: 0, r: 7, c: 1, e: '#UNSUPPORTED!', preview: true},
    {s: 0, r: 8, c: 1, t: ''},
  ]});
  assert.deepEqual(tally, {results: 9, formulas: 9, previews: 3, held: 1, errors: 2});
  assert.deepEqual(shown(store, 1, 0), {kind: 'number', text: '10', number: 10});
  assert.deepEqual(shown(store, 1, 1), {kind: 'text', text: 'fifteen'});
  assert.deepEqual(shown(store, 1, 2), {kind: 'boolean', text: 'TRUE'});
  // For viewing only: the value is kept beside the cell, with the reason, and the cell holds nothing to take.
  assert.deepEqual(shown(store, 1, 3), {kind: 'error', text: '#SHEET!', error: '#SHEET!', preview: 25, why: 'saved'});
  assert.deepEqual(shown(store, 1, 4), {kind: 'error', text: '#SHEET!', error: '#SHEET!', preview: 'thirty', why: 'unchecked'});
  assert.deepEqual(shown(store, 1, 5), {kind: 'error', text: '#SHEET!', error: '#SHEET!', preview: 35, why: 'held'});
  // An error is shown as what it is, and a formula that is not calculated here says so.
  assert.deepEqual(shown(store, 1, 6), {kind: 'error', text: '#DIV/0!', error: '#DIV/0!'});
  assert.deepEqual(shown(store, 1, 7), {kind: 'error', text: '#UNSUPPORTED!', error: '#UNSUPPORTED!'});
  assert.deepEqual(shown(store, 1, 8), {kind: 'blank', text: ''});
  // An analysis is given the results the engine vouches for, and no other.
  assert.deepEqual([0, 1, 2, 3, 4, 5, 6, 7].map(r => store.formulaUnavailable(1, r)), [false, false, false, true, true, true, true, true]);
  assert.equal(analysed(w, 1, 0), true);
  for (const r of [3, 4, 5, 6, 7]) assert.equal(analysed(w, 1, r), false, 'row ' + (r + 1));
  // Every result is the formula's: none takes typing.
  for (let r = 0; r < 9; r++) assert.equal(store.readOnly(1, r), true);
  assert.equal(store.localCalculation, true);
});

test('results that come in blocks are the same results', () => {
  const w = workbook([cell(0, 0, 1), ...[0, 1, 2, 3, 4, 5].map(r => cell(1, r, 0, 'A1*' + (r + 2)))]), {store} = w.sheets[0];
  const tally = applyAll(w.sheets, {formulas: 6, count: 6, cells: [], blocks: [
    {s: 0, c: 1, r: 0, n: 4, d: numberBytes([2, 3, 0, 5]), x: [2, {e: '#N/A'}], preview: [3, 3], saved: [3, 3]},
    {s: 0, c: 1, r: 4, n: 2, v: ['six', true], held: [0, 0], preview: [0, 0]},
  ]});
  assert.deepEqual(tally, {results: 6, formulas: 6, previews: 2, held: 1, errors: 1});
  assert.deepEqual(shown(store, 1, 0), {kind: 'number', text: '2', number: 2});
  assert.deepEqual(shown(store, 1, 1), {kind: 'number', text: '3', number: 3});
  assert.deepEqual(shown(store, 1, 2), {kind: 'error', text: '#N/A', error: '#N/A'});
  assert.deepEqual(shown(store, 1, 3), {kind: 'error', text: '#SHEET!', error: '#SHEET!', preview: 5, why: 'saved'});
  assert.deepEqual(shown(store, 1, 4), {kind: 'error', text: '#SHEET!', error: '#SHEET!', preview: 'six', why: 'held'});
  assert.deepEqual(shown(store, 1, 5), {kind: 'boolean', text: 'TRUE'});
});

test('a reply that does not fit the page is refused whole', () => {
  const plain = () => workbook([cell(0, 0, 1), cell(0, 1, 2), cell(1, 0, 2, 'A1*2'), cell(1, 1, 4, 'A2*2')]);
  const b1 = {s: 0, r: 0, c: 1, n: 2}, b2 = {s: 0, r: 1, c: 1, n: 4};
  assert.deepEqual(applyAll(plain().sheets, {formulas: 2, count: 2, cells: [b1, b2]}), {results: 2, formulas: 2, previews: 0, held: 0, errors: 0});
  const refused = (reply, why, w = plain()) => assert.throws(() => applyAll(w.sheets, reply), why);
  refused({cells: [b1, b2, {s: 0, r: 0, c: 0, n: 1}]}, /a result for Data!A1, which holds no formula in the page/);
  refused({formulas: 2, cells: [b1]}, /results for 1 of the page's 2 formulas/);
  refused({formulas: 3, cells: [b1, b2]}, /the page holds 2 formulas and the session 3/);
  refused({formulas: 2, count: 5, cells: [b1, b2]}, /fewer or more results than the session counted/);
  refused({cells: [b1, {s: 0, r: 1, c: 1, e: 5}]}, /a result that is not a value/);
  refused({cells: [b1, {s: 0, r: 1, c: 1, n: {}}]}, /a result that is not a value/);
  refused({cells: [b1, {s: 0, r: 1, c: 1, t: 7, preview: true}]}, /a result that is not a value/);
  refused({cells: [b1, {s: 0, r: -1, c: 1, n: 4}]}, /a cell that is not on a worksheet/);
  refused({cells: [b1, {s: 3, r: 1, c: 1, n: 4}]}, /a cell that is not on a worksheet/);
  refused({cells: [], blocks: [{s: 0, c: 1, r: 0, n: 3, v: [2, 4]}]}, /a block of results does not hold what it says/);
  refused({cells: [], blocks: [{s: 0, c: 1, r: 0, n: 2, d: numberBytes([2, 4]), x: [5, 'x']}]}, /names a cell that is not in it/);
  // Array formulas: D1 fills downwards.
  const array = (...more) => workbook([cell(0, 0, 1), cell(3, 0, 1, 'SEQUENCE(3)'), ...more]);
  const d = (r, n, spill = r > 0) => ({s: 0, r, c: 3, n, ...(spill ? {spill: true} : {})});
  assert.equal(applyAll(array().sheets, {formulas: 1, count: 3, arrays: [[0, 3, 0, 1, 3]], cells: [d(0, 1), d(1, 2), d(2, 3)]}).results, 3);
  refused({arrays: [[0, 3, 0, 1, 3]], cells: [d(0, 1), d(1, 2)]}, /the cells of the array at Data!D1 did not all have a result/, array());
  refused({arrays: [[0, 3, 0, 1, 3]], cells: [d(0, 1), d(1, 2), d(2, 3)]}, /an array fills Data!D3, which is not empty in the page/, array(cell(3, 2, 9)));
  refused({arrays: [[0, 3, 0, 1, 3]], cells: [d(0, 1), d(1, 2), d(2, 3, false)]}, /an array fills Data!D3, which holds a formula in the page/, array(cell(3, 2, 9, 'A1*9')));
  refused({arrays: [[0, 3, 0, 1, 3], [0, 3, 2, 1, 2]], cells: []}, /two array formulas fill the same cell/, array());
  refused({arrays: [[0, 3, 0, 1, 1]], cells: [d(0, 1)]}, /a range that is not on a worksheet/, array());
  refused({arrays: [[2, 3, 0, 1, 3]], cells: [d(0, 1)]}, /a range that is not on a worksheet/, array());
  refused({arrays: [[0, 3, 0, 1, 1048577]], cells: [d(0, 1)]}, /a range that is not on a worksheet/, array());
});

test('the cells an array fills are the formula\'s own, and are free again when it fills them no longer', () => {
  const w = workbook([cell(0, 0, 1), cell(3, 0, 1, 'SEQUENCE(A1+2)')]), {store} = w.sheets[0];
  const d = (r, n) => ({s: 0, r, c: 3, n, ...(r ? {spill: true} : {})});
  applyAll(w.sheets, {formulas: 1, count: 3, arrays: [[0, 3, 0, 1, 3]], cells: [d(0, 1), d(1, 2), d(2, 3)]});
  assert.deepEqual([0, 1, 2, 3].map(r => store.get(3, r)), ['1', '2', '3', '']);
  assert.deepEqual([0, 1, 2, 3].map(r => store.readOnly(3, r)), [true, true, true, false]);
  assert.deepEqual([...store.calculationSlots], [[3, 1], [3, 2]]);
  assert.equal(analysed(w, 3, 2), true);
  // The array is smaller now: the cell it filled is empty, and takes typing.
  applyAll(w.sheets, {formulas: 1, count: 2, arrays: [[0, 3, 0, 1, 2]], cells: [d(0, 1), d(1, 2)]});
  assert.deepEqual([0, 1, 2].map(r => store.get(3, r)), ['1', '2', '']);
  assert.deepEqual([0, 1, 2].map(r => store.readOnly(3, r)), [true, true, false]);
  // It has no room: the formula's cell says so, and nothing else is filled.
  applyAll(w.sheets, {formulas: 1, count: 1, cells: [{s: 0, r: 0, c: 3, e: '#SPILL!'}]});
  assert.deepEqual([0, 1, 2].map(r => store.get(3, r)), ['#SPILL!', '', '']);
  assert.deepEqual([0, 1, 2].map(r => store.readOnly(3, r)), [true, false, false]);
  assert.equal(store.calculationSlots, null);
  // An array that reaches below the worksheet's last row makes the worksheet longer.
  const long = Array.from({length: 150}, (_, i) => i + 1);
  applyAll(w.sheets, {formulas: 1, count: 150, arrays: [[0, 3, 0, 1, 150]], cells: [], blocks: [{s: 0, c: 3, r: 0, n: 150, d: numberBytes(long)}]});
  assert.equal(store.rows >= 150, true);
  assert.equal(store.cols[3].numAt(149), 150);
});

test('the range a file gives an array formula is never left with a value nobody vouches for', () => {
  // A dynamic array saved as D1:D3 (1, 2, 3) and an array of the older kind saved as F1:F2.
  const book = () => workbook([cell(0, 0, 1), cell(3, 0, 1, 'SEQUENCE(A1+2)'), cell(3, 1, 2), cell(3, 2, 3), cell(5, 0, 7, 'A1:A2*7'), cell(5, 1, 14)], {formulaRegions: [
    {firstColumn: 3, firstRow: 0, lastColumn: 3, lastRow: 2, arrayKind: 'dynamic'}, {firstColumn: 5, firstRow: 0, lastColumn: 5, lastRow: 1, arrayKind: 'fixed'}]});
  const d = (r, n) => ({s: 0, r, c: 3, n, ...(r ? {spill: true} : {})}), f = (r, n) => ({s: 0, r, c: 5, n, ...(r ? {spill: true} : {})});
  // The engine fills both ranges as the file has them.
  let w = book(), store = w.sheets[0].store;
  applyAll(w.sheets, {formulas: 2, count: 5, arrays: [[0, 3, 0, 1, 3], [0, 5, 0, 1, 2]], cells: [d(0, 1), d(1, 2), d(2, 3), f(0, 7), f(1, 14)]});
  assert.deepEqual([0, 1, 2].map(r => store.get(3, r)), ['1', '2', '3']);
  // The dynamic array is two rows now: the third cell of the file's range holds nothing, not the file's 3.
  w = book(); store = w.sheets[0].store;
  applyAll(w.sheets, {formulas: 2, count: 4, arrays: [[0, 3, 0, 1, 2], [0, 5, 0, 1, 2]], cells: [d(0, 1), d(1, 2), f(0, 7), f(1, 14)]});
  assert.deepEqual([0, 1, 2].map(r => store.get(3, r)), ['1', '2', '']);
  // It is one value now, worked out here: the rest of the file's range is empty.
  w = book(); store = w.sheets[0].store;
  applyAll(w.sheets, {formulas: 2, count: 3, arrays: [[0, 5, 0, 1, 2]], cells: [d(0, 1), f(0, 7), f(1, 14)]});
  assert.deepEqual([0, 1, 2].map(r => store.get(3, r)), ['1', '', '']);
  // It is not calculated here, and the session names no range for it: the file's 2 and 3 would pass for plain numbers.
  assert.throws(() => applyAll(book().sheets, {formulas: 2, count: 3, arrays: [[0, 5, 0, 1, 2]], cells: [{s: 0, r: 0, c: 3, e: '#UNSUPPORTED!'}, f(0, 7), f(1, 14)]}),
    /the session holds no range for the array formula at Data!D1/);
  // An array of the older kind fills the range the file names, and no other.
  assert.throws(() => applyAll(book().sheets, {formulas: 2, count: 6, arrays: [[0, 3, 0, 1, 3], [0, 5, 0, 1, 3]], cells: [d(0, 1), d(1, 2), d(2, 3), f(0, 7), f(1, 14), f(2, 21)]}),
    /the array formula at Data!F1 does not fill the range the file names/);
  assert.throws(() => applyAll(book().sheets, {formulas: 2, count: 4, arrays: [[0, 3, 0, 1, 3]], cells: [d(0, 1), d(1, 2), d(2, 3), f(0, 7)]}),
    /the session holds no range for the array formula at Data!F1/);
});

test('the number format of a cell alone says whether its result is a date or a time, with the exact number beneath', () => {
  const w = workbook([cell(0, 0, 45000), cell(1, 0, '2023-03-15', 'A1', 'datetime'), cell(1, 1, '12:00:00', 'A1/90000', 'timespan'), cell(1, 2, 3, 'A1-44997')]), {store} = w.sheets[0];
  const reply = (date, time, n) => ({formulas: 3, count: 3, cells: [{s: 0, r: 0, c: 1, ...date}, {s: 0, r: 1, c: 1, ...time}, {s: 0, r: 2, c: 1, n}]});
  store.formats.set('1,0', {numberFormat: 'yyyy-mm-dd'}).set('1,1', {numberFormat: 'h:mm'});
  applyAll(w.sheets, reply({n: 45001}, {n: 1 / 7}, 4));
  assert.deepEqual(shown(store, 1, 0), {kind: 'datetime', text: '2023-03-16 00:00:00'});
  assert.deepEqual(shown(store, 1, 1), {kind: 'timespan', text: '03:25:42.8570000'});
  assert.deepEqual([0, 1, 2].map(r => [store.numberAt(1, r), store.serialAt(1, r)]), [[45001, 45001], [1 / 7, 1 / 7], [4, NaN]]);
  assert.deepEqual(shown(store, 1, 2), {kind: 'number', text: '4', number: 4});
  // An error in between does not make the cell forget what it shows.
  applyAll(w.sheets, reply({e: '#VALUE!'}, {n: 0.5, preview: true}, 5));
  assert.equal(store.get(1, 0), '#VALUE!');
  applyAll(w.sheets, reply({n: 45002.5}, {n: 0.75}, 6));
  assert.deepEqual(shown(store, 1, 0), {kind: 'datetime', text: '2023-03-17 12:00:00'});
  assert.deepEqual(shown(store, 1, 1), {kind: 'timespan', text: '18:00:00'});
  // A number that no date stands for stays a number.
  applyAll(w.sheets, reply({n: -3}, {n: 0.75}, 6));
  assert.deepEqual(shown(store, 1, 0), {kind: 'number', text: '-3', number: -3});
  // Without its format the cell shows the number, whatever it showed before.
  store.formats.clear();
  applyAll(w.sheets, reply({n: 45002.5}, {n: 0.75}, 6));
  assert.deepEqual([0, 1].map(r => shown(store, 1, r)), [{kind: 'number', text: '45002.5', number: 45002.5}, {kind: 'number', text: '0.75', number: 0.75}]);
});

test('the results an edit changed are written, and the typed cell must be what the session holds', () => {
  const w = workbook([cell(0, 0, 1), cell(0, 1, 2), cell(1, 0, 2, 'A1*2'), cell(1, 1, 4, 'A2*2')]), {store} = w.sheets[0];
  applyAll(w.sheets, {formulas: 2, count: 2, cells: [{s: 0, r: 0, c: 1, n: 2}, {s: 0, r: 1, c: 1, n: 4}]});
  store.type([[0, 0, '8']]);
  // The reply lists the typed cell as well, with what the session holds in it.
  assert.deepEqual(applyChanged(w.sheets, {formulas: 2, cells: [{s: 0, r: 0, c: 0, n: 8}, {s: 0, r: 0, c: 1, n: 16}]}),
    {results: 1, formulas: 0, previews: 0, held: 0, errors: 0, inputs: 1});
  assert.equal(store.cols[1].numAt(0), 16);
  assert.equal(store.cols[1].numAt(1), 4);
  assert.throws(() => applyChanged(w.sheets, {formulas: 2, cells: [{s: 0, r: 0, c: 0, n: 9}, {s: 0, r: 0, c: 1, n: 18}]}), /the session holds 9 in Data!A1, which is not what the page holds/);
  assert.throws(() => applyChanged(w.sheets, {formulas: 2, cells: [{s: 0, r: 0, c: 0, n: 8, preview: true}]}), /which is not what the page holds/);
  assert.throws(() => applyChanged(w.sheets, {formulas: 3, cells: [{s: 0, r: 0, c: 1, n: 16}]}), /the page holds 2 formulas and the session 3/);
  assert.throws(() => applyChanged(w.sheets, {cells: [{s: 0, r: 0, c: 1, n: 16}]}), /the page holds 2 formulas and the session undefined/);
  // A cell that was emptied is listed with nothing in it.
  store.type([[0, 1, '']]);
  assert.equal(applyChanged(w.sheets, {formulas: 2, cells: [{s: 0, r: 1, c: 0}, {s: 0, r: 1, c: 1, n: 0}]}).inputs, 1);
  assert.equal(store.cols[1].numAt(1), 0);
});

test('the formula bar shows a formula as it reads now, where that is not as the file had it', () => {
  const w = workbook([cell(0, 0, 1), cell(1, 0, 2, 'A1*2'), cell(1, 1, 3, 'SUM(A1:A1)')]), {store} = w.sheets[0];
  applyFormulaTexts(w.sheets, {formulas: [[0, 1, 0, '=A1*2'], [0, 1, 1, '=SUM(A1:A3)'], [0, 6, 6, '=A1'], [4, 0, 0, '=A1']], count: 4});
  assert.deepEqual([...store.calcRewrites], [['1,1', 'SUM(A1:A3)']]);
  store.formulaTextsUnknown = true;
  applyFormulaTexts(w.sheets, {formulas: [[0, 1, 0, '=a1 * 2'.replace(/ /g, '')], [0, 1, 1, '=SUM(A1:A1)']], count: 2});
  assert.deepEqual([...store.calcRewrites], []);
  assert.equal(store.formulaTextsUnknown, false);
});

// Column A holds five weights; B1 their sum, B2 twice the first, B3 the second plus one.
const weights = [70.5, 71, 82, 90.25, 64.2];
const basic = () => [...weights.map((v, r) => cell(0, r, v)), cell(1, 0, 377.95, 'SUM(A1:A5)'), cell(1, 1, 141, 'A1*2'), cell(1, 2, 72, 'A2+1')];

// `info` takes the place of what the app says of its session.
function open({cells = basic(), info, prepare, calculation = {}} = {}) {
  const w = new WorkbookStore(), sheets = [sheetOf(cells)], {session, calc, fake, log, told, formulaSession, settled} = follow(w, sheets, prepare);
  w.enableFormulaAuthoring();
  w.load({name: 'Engine.xlsx', id: 'engine', sheets, calculation, formulaCount: formulaSession.formulas, formulaSession: info === undefined ? formulaSession : info});
  const store = w.sheets[0].store;
  const typed = (c, r, text) => { const ok = store.type([[c, r, text]]); if (ok) w.changed(); return ok; };
  const type = async (c, r, text) => { const ok = typed(c, r, text); await settled(); return ok; };
  const asked = () => fake.requests.splice(0).map(q => q.action);
  return {w, calc, store, session, fake, log, told, settled, typed, type, asked};
}

test('on opening the session\'s results are shown, and the page works nothing out', async () => {
  const {calc, store, settled, asked, log, told} = open();
  // Until the session has answered, the file's results are on screen and held back.
  assert.deepEqual([calc.state.status, calc.state.message], ['pending', 'Calculating…']);
  assert.equal(store.formulaUnavailable(1, 0), true);
  await settled();
  assert.deepEqual(asked(), ['counts', 'all', 'holds']);
  assert.deepEqual([calc.state.status, calc.state.message], ['ready', 'Calculated']);
  assert.deepEqual([0, 1, 2].map(r => store.cols[1].numAt(r)), [377.95, 141, 72]);
  assert.equal(store.formulaUnavailable(1, 0), false);
  assert.deepEqual(told, ['ready']);
  const entry = log.find(e => e.event === 'shown');
  assert.deepEqual([entry.whole, entry.results], [true, 3]);
  assert.deepEqual(calc.holdsForSave(), [{name: 'Data', errors: [], results: []}]);
});

test('a typed number brings the results it changed, and no others are fetched', async () => {
  const {calc, store, settled, type, typed, asked, log} = open();
  await settled(); asked();
  assert.equal(typed(0, 0, '80'), true);
  // The answer is on its way: what was shown stays on screen, and nothing of it may be used.
  assert.deepEqual([calc.state.status, calc.state.message, calc.showsLast], ['pending', 'Calculated', true]);
  assert.equal(store.formulaUnavailable(1, 1), true);
  assert.equal(store.cols[1].numAt(1), 141);
  await settled();
  assert.deepEqual(asked(), ['edit']);
  assert.deepEqual([0, 1, 2].map(r => store.cols[1].numAt(r)), [387.45, 160, 72]);
  assert.equal(store.formulaUnavailable(1, 1), false);
  assert.deepEqual([calc.state.status, calc.showsLast], ['ready', false]);
  assert.equal(log.filter(e => e.event === 'shown').at(-1).whole, false);
  // Undo is a change like any other.
  await type(0, 1, '1');
  assert.equal(store.cols[1].numAt(2), 2);
  assert.deepEqual(asked(), ['edit']);
});

test('a typed formula is worked out by the session, and an array formula fills its cells', async () => {
  const {calc, store, settled, type, asked} = open();
  await settled(); asked();
  assert.equal(await type(3, 0, '=A1*2'), true);
  assert.equal(store.cols[3].numAt(0), 141);
  assert.deepEqual(asked(), ['edit']);
  // The array changes which cells are the formula's: everything is fetched, and the cells take no typing.
  assert.equal(await type(4, 0, '=SEQUENCE(3)'), true);
  assert.deepEqual(asked(), ['edit', 'all']);
  assert.deepEqual([0, 1, 2, 3].map(r => store.get(4, r)), ['1', '2', '3', '']);
  assert.deepEqual([1, 2, 3].map(r => store.readOnly(4, r)), [true, true, false]);
  assert.throws(() => store.type([[4, 1, '9']]));
  // A smaller array gives its last cell back.
  assert.equal(await type(4, 0, '=SEQUENCE(2)'), true);
  assert.deepEqual([0, 1, 2].map(r => store.get(4, r)), ['1', '2', '']);
  assert.equal(await type(4, 2, '7'), true);
  // With a number in its way the array has no room, and the number stays.
  assert.equal(await type(4, 0, '=SEQUENCE(3)'), true);
  assert.deepEqual([0, 1, 2].map(r => store.get(4, r)), ['#SPILL!', '', '7']);
  assert.equal(calc.state.status, 'issues');
  assert.match(calc.state.message, /^1 cell shows an error or a formula that is not calculated here\.$/);
  // A formula the engine does not calculate says so, and is counted with the errors. (The stand-in has no COS.)
  assert.equal(await type(5, 0, '=COS(A1)'), true);
  assert.equal(store.get(5, 0), '#UNSUPPORTED!');
  assert.match(calc.state.message, /^2 cells show an error/);
});

test('the line under the grid counts the results for viewing only, and says when Excel calculates by hand', async () => {
  const marked = open({prepare: fake => { fake.marks.set('1,1', {preview: true, saved: true}); fake.marks.set('1,2', {preview: true}); }});
  await marked.settled();
  assert.deepEqual([marked.calc.state.status, marked.calc.state.message], ['ready', '2 results are marked ≈: for viewing only, not for analysis (select one to see why).']);
  assert.deepEqual([shown(marked.store, 1, 1).why, shown(marked.store, 1, 2).why], ['saved', 'unchecked']);
  const manual = open({calculation: {mode: 'manual'}});
  await manual.settled();
  assert.equal(manual.calc.state.message, 'Calculated · Excel manual mode retained');
  const none = open({cells: weights.map((v, r) => cell(0, r, v))});
  await none.settled();
  assert.deepEqual(none.calc.state, {status: 'idle', generation: 1});
});

test('an absent or declined session never vouches for saved answers, even after Undo', async () => {
  for (const info of [null, {engine: 'csharp', declined: 'This workbook counts its dates from 1904.'}]) {
    const {w, calc, store, settled, type, asked} = open({info,
      cells: [cell(0, 0, 5), cell(0, 1, 6), cell(1, 0, 901, 'A1*2'), cell(1, 1, 902, 'A2*2')]});
    function check() {
      assert.equal(calc.state.status, 'blocked');
      assert.match(calc.state.message, /on hold.*not calculated here/);
      if (info) assert.match(calc.state.message, /1904/);
      assert.equal(calc.holdsForSave(), undefined);
      assert.deepEqual(asked(), []);
      for (const r of [0, 1]) {
        assert.equal(store.cols[1].numAt(r), 901 + r);
        assert.equal(store.formulaUnavailable(1, r), true);
        assert.equal(analysed(w, 1, r), false);
        assert.equal(analysed(w, 0, r), true);
      }
    }
    await settled(); check();
    assert.throws(() => store.type([[3, 0, '=A1*2']]), /The formulas of this workbook are not calculated here, so none can be entered\./);
    await type(0, 0, '9'); check();
    for (const step of ['undo', 'redo', 'undo']) {
      assert.equal(w[step](), 0);
      w.changed(); await settled(); check();
    }
  }
});

test('results on hold are listed for review, a save carries them, and releasing them is for this session only', async () => {
  const {calc, store, settled, type, asked, told} = open({
    prepare: fake => fake.held.add('1,1'),
    info: {engine: 'csharp', cells: 8, formulas: 3, held: 1, differ: [[0, 1, 1, 150, 141]]},
  });
  await settled();
  assert.deepEqual(asked(), ['counts', 'all', 'holds']);
  assert.deepEqual([calc.state.status, calc.state.message], ['review', '1 saved result differs from the result worked out here and is on hold.']);
  assert.deepEqual(calc.review, {differences: [{cell: 'Data!B2', previous: '150', local: '141', held: false}]});
  assert.deepEqual(shown(store, 1, 1), {kind: 'error', text: '#SHEET!', error: '#SHEET!', preview: 141, why: 'held'});
  assert.deepEqual(calc.holdsForSave(), [{name: 'Data', errors: [], results: [[1, 1]]}]);
  // Other results are worked out meanwhile, and a formula may be entered: the hold lies on the one result.
  await type(0, 1, '1');
  assert.equal(store.cols[1].numAt(2), 2);
  assert.equal(calc.state.status, 'review');
  assert.equal(await type(3, 0, '=A2+1'), true);
  assert.equal(store.cols[3].numAt(0), 2);
  asked();
  // "Use StatsDirect's results".
  assert.equal(calc.accept(calc.state.generation + 1), false);
  assert.equal(calc.accept(calc.state.generation), true);
  assert.equal(calc.state.status, 'pending');
  await settled();
  assert.deepEqual(asked(), ['release', 'all', 'holds']);
  assert.deepEqual([calc.state.status, calc.state.message], ['ready', 'Calculated']);
  assert.equal(calc.review, null);
  assert.deepEqual(shown(store, 1, 1), {kind: 'number', text: '141', number: 141});
  // The file still says "on hold" after a save: the choice was for this session.
  assert.deepEqual(calc.holdsForSave(), [{name: 'Data', errors: [], results: [[1, 1]]}]);
  assert.equal(calc.accept(calc.state.generation), false);
  assert.equal(told.at(-1), 'ready');
});

test('a result that came on hold from an earlier save is listed without a value of the file\'s', async () => {
  const {calc, settled} = open({prepare: fake => { fake.held.add('1,1'); fake.held.add('1,2'); }, info: {engine: 'csharp', cells: 8, formulas: 3, held: 2, differ: []}});
  await settled();
  assert.deepEqual([calc.state.status, calc.state.message], ['review', '2 results were on hold when this workbook was saved, and are still on hold.']);
  assert.deepEqual(calc.review.differences, [
    {cell: 'Data!B2', previous: null, carried: true, held: false, local: '141'}, {cell: 'Data!B3', previous: null, carried: true, held: false, local: '72'}]);
});

test('when the session can no longer follow, every result goes on hold until the workbook is opened again', async () => {
  const {calc, store, settled, type, asked, fake, told} = open();
  await settled(); asked();
  fake.refuse = 'edit';
  await type(0, 0, '80');
  assert.equal(calc.state.status, 'blocked');
  assert.equal(calc.state.message, 'Formula results are on hold. The formula engine stopped (the session refused an edit: the stand-in refuses). Save the workbook and open it again to calculate.');
  assert.equal(told.at(-1), 'blocked');
  // Nothing may be used, and nothing more is asked of the session.
  for (const r of [0, 1, 2]) assert.equal(store.formulaUnavailable(1, r), true);
  fake.refuse = null;
  await type(0, 0, '81');
  assert.deepEqual(asked(), ['edit']);
  assert.equal(calc.state.status, 'blocked');
  assert.throws(() => store.type([[3, 0, '=A1*2']]), /Formula results are on hold\. Save the workbook and open it again before entering a formula\./);
  assert.equal(calc.accept(calc.state.generation), false);
  // No result was on hold when the session stopped: a save has none to carry.
  assert.deepEqual(calc.holdsForSave(), [{name: 'Data', errors: [], results: []}]);
  // The session can no longer say how a formula reads. While rows or columns stand moved the formula bar says that
  // the text is not shown, and shows the file's text again when the move has been taken back.
  assert.equal(store.formulaTextsUnknown, false);
  store.calcRewrites.set('1,0', 'SUM(A1:A4)');
  store.shifts.push({});
  calc.calculate();
  assert.equal(store.formulaTextsUnknown, true);
  assert.equal(store.calcRewrites.size, 0);
  store.shifts.pop();
  calc.calculate();
  assert.equal(store.formulaTextsUnknown, false);
});

test('a hold is never lost by a save: where the holds stand is not known, every formula is marked', async () => {
  const {calc, settled, typed, asked, fake} = open({prepare: fake => fake.held.add('1,1'), info: {engine: 'csharp', cells: 8, formulas: 3, held: 1}});
  // Before the session has listed its holds.
  assert.deepEqual(calc.holdsForSave(), [{name: 'Data', errors: [], results: [[1, 0], [1, 1], [1, 2]]}]);
  await settled(); asked();
  assert.deepEqual(calc.holdsForSave(), [{name: 'Data', errors: [], results: [[1, 1]]}]);
  // While an answer is on its way.
  typed(0, 0, '80');
  assert.deepEqual(calc.holdsForSave(), [{name: 'Data', errors: [], results: [[1, 0], [1, 1], [1, 2]]}]);
  await settled();
  assert.deepEqual(calc.holdsForSave(), [{name: 'Data', errors: [], results: [[1, 1]]}]);
  // After the session stopped.
  fake.refuse = 'edit';
  typed(0, 0, '81');
  await settled();
  assert.equal(calc.state.status, 'blocked');
  assert.deepEqual(calc.holdsForSave(), [{name: 'Data', errors: [], results: [[1, 0], [1, 1], [1, 2]]}]);
});

test('where the session and the page do not hold the same workbook, nothing is shown on trust', async () => {
  // At opening: the session lists one result too few.
  const short = open({prepare: fake => { fake.bend = (request, reply) => request.action === 'all' ? {...reply, cells: reply.cells.slice(1), count: reply.count - 1} : reply; }});
  await short.settled();
  assert.equal(short.calc.state.status, 'blocked');
  assert.equal(short.calc.state.message, 'Formula results are on hold. The formula engine and the worksheet do not hold the same workbook ' +
    '(the session gave results for 2 of the page\'s 3 formulas). Save the workbook and open it again to calculate.');
  for (const r of [0, 1, 2]) assert.equal(short.store.formulaUnavailable(1, r), true);
  // After an edit: the session holds another number in the typed cell than the page does.
  const other = open();
  await other.settled();
  other.fake.bend = (request, reply) => request.action === 'edit' ? {...reply, cells: reply.cells.map(x => x.c === 0 ? {...x, n: 81} : x)} : reply;
  await other.type(0, 0, '80');
  assert.equal(other.calc.state.status, 'blocked');
  assert.match(other.calc.state.message, /do not hold the same workbook \(the session holds 81 in Data!A1, which is not what the page holds\)/);
  // After an edit: the session counts another number of formulas.
  const counts = open();
  await counts.settled();
  counts.fake.bend = (request, reply) => request.action === 'edit' ? {...reply, formulas: 4} : reply;
  await counts.type(0, 0, '80');
  assert.match(counts.calc.state.message, /the page holds 3 formulas and the session 4/);
  // A session that an earlier page has edited is not this page's.
  const edited = open({prepare: fake => { fake.changes = 2; }});
  await edited.settled();
  assert.equal(edited.calc.state.status, 'blocked');
  assert.match(edited.calc.state.message, /This worksheet was loaded again after the workbook had been edited\./);
  // A session that gives no answer.
  const silent = open({prepare: fake => { fake.refuse = 'all'; }});
  await silent.settled();
  assert.match(silent.calc.state.message, /do not hold the same workbook \(the stand-in refuses\)/);
});

test('an answer that comes too late is left out, and the next one brings everything', async () => {
  const {calc, store, settled, typed, asked, fake, log} = open();
  await settled(); asked();
  // Two changes, the second made before the first has been answered.
  let release;
  fake.wait = new Promise(resolve => { release = resolve; });
  typed(0, 0, '80');
  typed(0, 1, '1');
  fake.wait = null; release();
  await settled();
  assert.deepEqual(asked(), ['edit', 'edit', 'all']);
  assert.deepEqual([0, 1, 2].map(r => store.cols[1].numAt(r)), [317.45, 160, 2]);
  assert.equal(calc.state.status, 'ready');
  const shows = log.filter(e => e.event === 'shown');
  assert.deepEqual([shows.length, shows.at(-1).whole], [2, true]);
});
