import test from 'node:test';
import assert from 'node:assert/strict';
import {GridStore, MAX_COLS} from './store.mjs';
import {planWriteBack} from './write-back.mjs';
import {WorkbookStore} from './workbook.mjs';
import {analysisMetadata, columnValues} from './analysis-source.mjs';
import {worksheetSliceInput, worksheetInputFrom, sortSource} from './operation-data.mjs';

function sheet(header = true) {
  const s = new GridStore();
  s.excelRows = true; s.headerRow = header;
  const cells = [];
  const cols = [['dose', '1', '2', '4'], ['weight', '5', '6', '7'], ['note', 'a', '', 'c']];
  cols.forEach((values, col) => values.forEach((text, row) => { if (!header && row === 0) return; if (text !== '') cells.push({col, row: header ? row : row - 1, text, kind: row ? (col === 2 ? 'text' : 'number') : 'text'}); }));
  s.setLoaded(cells); s.growColumns(3);
  return s;
}
const frame = (title, values, extra = {}) => ({name: 'Out', columns: 1, rows: values.length + 1, headerRow: true, lengths: [values.length], missingIndicator: '*', keepSelection: false,
  cells: [{col: 0, row: 0, text: title}, ...values.map((v, i) => ({col: 0, row: i + 1, text: v})).filter(c => c.text !== null)], ...extra});
const text = (s, c, r) => s.get(c, r);
const apply = (s, plan) => s.apply(plan.edits, Math.max(s.rows, plan.rows), Math.max(s.columns.length, plan.cols), plan.inserts);

test('after the last used column: title in the title row, values aligned to the analysis rows, missing as *', () => {
  const s = sheet();
  const plan = planWriteBack(s, [frame('log', ['0', null, '1.386'])], 'LastColumn', {firstRow: 2, lastRow: 4, columns: [0]});
  assert.deepEqual(plan.written, [{x: 3, y: 0, width: 1, height: 4}]);
  assert.match(plan.message, /after the last used column/);
  apply(s, plan);
  assert.equal(text(s, 3, 0), 'log'); assert.equal(text(s, 3, 1), '0'); assert.equal(text(s, 3, 2), '*'); assert.equal(text(s, 3, 3), '1.386');
  assert.equal(s.columnTitle(3), 'log');
  s.undo(); assert.equal(text(s, 3, 0), ''); assert.equal(s.usedColumns().length, 3);
});
test('after the selected columns inserts and moves the columns to the right along, in one undo step', () => {
  const s = sheet();
  const plan = planWriteBack(s, [frame('log', ['0', '0.693', '1.386'])], 'AfterSelection', {firstRow: 2, lastRow: 4, columns: [0]});
  assert.deepEqual(plan.written, [{x: 1, y: 0, width: 1, height: 4}]);
  apply(s, plan);
  assert.deepEqual([0, 1, 2, 3].map(c => text(s, c, 0)), ['dose', 'log', 'weight', 'note']);
  assert.deepEqual([0, 1, 2, 3].map(c => text(s, c, 2)), ['2', '0.693', '6', '']);
  assert.equal(text(s, 3, 3), 'c');
  s.undo(); assert.deepEqual([0, 1, 2, 3].map(c => text(s, c, 0)), ['dose', 'weight', 'note', '']);
});
test('before the selected columns and as the first columns insert; in place of the selection clears first', () => {
  let s = sheet();
  apply(s, planWriteBack(s, [frame('log', ['0', '0.693', '1.386'])], 'BeforeSelection', {firstRow: 2, lastRow: 4, columns: [1, 2]}));
  assert.deepEqual([0, 1, 2, 3].map(c => text(s, c, 0)), ['dose', 'log', 'weight', 'note']);
  s = sheet();
  apply(s, planWriteBack(s, [frame('log', ['0', '0.693', '1.386'])], 'FirstColumn', {firstRow: 2, lastRow: 4, columns: [1]}));
  assert.deepEqual([0, 1, 2, 3].map(c => text(s, c, 0)), ['log', 'dose', 'weight', 'note']);
  s = sheet();
  const plan = planWriteBack(s, [frame('log', ['0', '0.693'])], 'ReplaceSelection', {firstRow: 2, lastRow: 3, columns: [1]});
  apply(s, plan);
  assert.deepEqual([0, 1, 2].map(c => text(s, c, 0)), ['dose', 'log', 'note']);
  assert.deepEqual([1, 2, 3].map(r => text(s, 1, r)), ['0', '0.693', '']);   // the whole column was cleared, not only the analysis rows
});
test('two frames: the second goes after the first, as Windows keeps the written selection', () => {
  const s = sheet();
  const plan = planWriteBack(s, [frame('a', ['1', '2', '3']), frame('b', ['4', '5', '6'])], 'AfterSelection', {firstRow: 2, lastRow: 4, columns: [0]});
  assert.deepEqual(plan.written.map(w => w.x), [1, 2]);
  apply(s, plan);
  assert.deepEqual([0, 1, 2, 3, 4].map(c => text(s, c, 0)), ['dose', 'a', 'b', 'weight', 'note']);
});
test('a sheet without a title row takes values only, from the first row; unequal lengths stay jagged', () => {
  const s = sheet(false);
  const plan = planWriteBack(s, [{...frame('x', ['1', '2']), columns: 2, lengths: [2, 1], cells: [{col: 0, row: 0, text: 'x'}, {col: 1, row: 0, text: 'y'}, {col: 0, row: 1, text: '1'}, {col: 0, row: 2, text: '2'}, {col: 1, row: 1, text: '9'}]}], 'AfterSelection', null);
  assert.match(plan.message, /no columns were selected/);
  apply(s, plan);
  assert.deepEqual([0, 1, 2].map(r => text(s, 3, r)), ['1', '2', '']);
  assert.deepEqual([0, 1].map(r => text(s, 4, r)), ['9', '']);
});
test('moving formulas and large workbooks is allowed; replacement of formulas and overflowing insertions are refused', () => {
  const f = sheet(); f.cols[2].formula.set(1, 'A2*2');
  assert.doesNotThrow(() => planWriteBack(f, [frame('a', ['1'])], 'BeforeSelection', {firstRow: 2, lastRow: 2, columns: [0]}));
  assert.throws(() => planWriteBack(f, [frame('a', ['1'])], 'ReplaceSelection', {firstRow: 2, lastRow: 2, columns: [2]}), /formulas/);
  assert.doesNotThrow(() => planWriteBack(sheet(), [frame('a', ['1'])], 'AfterSelection', {firstRow: 2, lastRow: 2, columns: [0]}, {cells: 1000001}));
  assert.doesNotThrow(() => planWriteBack(sheet(), [frame('a', ['1'])], 'LastColumn', {firstRow: 2, lastRow: 2, columns: [0]}, {cells: 1000001}));
  // Formula cells to the left of the insertion stay put; the Excel save re-references them.
  const left = sheet(); left.cols[0].formula.set(1, 'B2*2');
  assert.doesNotThrow(() => planWriteBack(left, [frame('a', ['1'])], 'AfterSelection', {firstRow: 2, lastRow: 2, columns: [0]}));
  assert.throws(() => planWriteBack(sheet(), [frame('a', ['1'])], 'Sideways', null), /Unknown write position/);
  const full = sheet(); full.setLoaded([{col: MAX_COLS - 1, row: 1, text: '1', kind: 'number'}]);
  assert.throws(() => planWriteBack(full, [frame('a', ['1'])], 'LastColumn', null), /No room/);
});
test('moved and written cells keep their kinds, whatever was loaded where they land', () => {
  const s = sheet();   // dose and weight numbers, note text
  s.setLoaded([{col: 2, row: 1, text: '2024-01-01', kind: 'datetime'}, {col: 1, row: 2, text: '007', kind: 'text'}]);
  apply(s, planWriteBack(s, [frame('log', ['0', '0.693', '1.386'])], 'FirstColumn', {firstRow: 2, lastRow: 4, columns: [0]}));
  assert.deepEqual([1, 2, 3].map(c => s.kind(c, 1)), ['number', 'number', 'datetime']);   // dose, weight, note moved right with their kinds
  assert.equal(s.kind(2, 2), 'text'); assert.equal(text(s, 2, 2), '007');
  assert.equal(s.kind(0, 1), 'number'); assert.equal(text(s, 0, 3), '1.386');
  const t = sheet();   // numbers written over loaded text stay numbers
  apply(t, planWriteBack(t, [{...frame('log', ['0', '0.693']), cells: [{col: 0, row: 0, text: 'log', kind: 'text'}, {col: 0, row: 1, text: '0', kind: 'number'}, {col: 0, row: 2, text: '0.693', kind: 'number'}]}], 'ReplaceSelection', {firstRow: 2, lastRow: 3, columns: [2]}));
  assert.deepEqual([1, 2].map(r => t.kind(2, r)), ['number', 'number']);
});
test('later frames follow their own step, never the chosen placement, so a replace does not overwrite the frame before', () => {
  const s = sheet();
  const plan = planWriteBack(s, [{...frame('fits', ['1', '2', '3']), placement: 'AfterSelection'}, {...frame('se', ['4', '5', '6']), placement: 'AfterSelection'}], 'ReplaceSelection', {firstRow: 2, lastRow: 4, columns: [0]});
  assert.deepEqual(plan.written.map(w => w.x), [0, 1]);
  apply(s, plan);
  assert.deepEqual([0, 1, 2, 3].map(c => text(s, c, 0)), ['fits', 'se', 'weight', 'note']);
});
test('a column holding only formulas counts as used; the first column needs no selection; empty output and no range do not fail', () => {
  const f = sheet(); f.cols[3] ??= f.col(3); f.cols[3].formula.set(1, 'A2*2');
  assert.equal(planWriteBack(f, [frame('a', ['1'])], 'LastColumn', null).written[0].x, 4);
  const s = sheet();
  const plan = planWriteBack(s, [frame('a', ['9'])], 'FirstColumn', null);
  assert.equal(plan.written[0].x, 0); assert.doesNotMatch(plan.message, /no columns were selected/);
  const none = planWriteBack(sheet(), [{name: 'Out', columns: 2, rows: 1, lengths: [0, 0], cells: [{col: 0, row: 0, text: 'a'}, {col: 1, row: 0, text: 'b'}]}], 'LastColumn', null);
  assert.equal(none.written.length, 1); assert.equal(none.edits.length, 2);
  const blank = planWriteBack(sheet(), [{name: 'Out', columns: 0, rows: 1, cells: []}], 'LastColumn', null);
  assert.equal(blank.edits.length, 0); assert.match(blank.message, /No columns were written/);
});
test('values align to analysis rows that start lower down; an untitled frame starts in the title row as on Windows', () => {
  const s = sheet();
  apply(s, planWriteBack(s, [frame('log', ['7', '8'])], 'LastColumn', {firstRow: 3, lastRow: 4, columns: [0]}));
  assert.deepEqual([0, 1, 2, 3].map(r => text(s, 3, r)), ['log', '', '7', '8']);
  const u = sheet();
  apply(u, planWriteBack(u, [{name: 'Out', columns: 1, rows: 3, lengths: [2], cells: [{col: 0, row: 1, text: 'p'}, {col: 0, row: 2, text: 'q'}]}], 'LastColumn', null));
  assert.deepEqual([0, 1, 2].map(r => text(u, 3, r)), ['p', 'q', '']);
});
test('values that belong to the rows of a selection go beside them, also when it goes on below the data', () => {
  const written = (values, extra, range) => { const s = sheet(); apply(s, planWriteBack(s, [frame('log', values, extra)], 'LastColumn', range)); return [0, 1, 2, 3, 4, 5].map(r => text(s, 3, r)); };
  const range = {firstRow: 3, lastRow: 9, columns: [0]};
  assert.deepEqual(written(['7', '8'], {byRows: true}, range), ['log', '', '7', '8', '', '']);
  assert.deepEqual(written(['7', '8'], {}, range), ['log', '7', '8', '', '', '']);   // a list of its own
  assert.deepEqual(written(['7', '8'], {byRows: true}, {...range, firstRow: 1}), ['log', '7', '8', '', '', '']);   // selected with the heading row
  assert.deepEqual(written(['6', '7', '8'], {byRows: true}, {...range, lastRow: 4}), ['log', '6', '7', '8', '', '']);   // more values than rows
});
test('an insertion is recorded for the Excel save and leaves with undo', () => {
  const s = sheet();
  const plan = planWriteBack(s, [frame('log', ['0', '0.693', '1.386'])], 'AfterSelection', {firstRow: 2, lastRow: 4, columns: [0]});
  assert.deepEqual(plan.inserts, [{col: 1, count: 1}]);
  assert.equal(s.apply(plan.edits, Math.max(s.rows, plan.rows), Math.max(s.columns.length, plan.cols), plan.inserts), true);
  assert.deepEqual(s.inserts, [{col: 1, count: 1}]);
  const again = planWriteBack(s, [frame('sq', ['1', '4', '16'])], 'LastColumn', {firstRow: 2, lastRow: 4, columns: [0]});
  assert.deepEqual(again.inserts, []);   // nothing moves for a write after the last column
  s.undo(); assert.deepEqual(s.inserts, []); s.redo(); assert.deepEqual(s.inserts, [{col: 1, count: 1}]);
});

test('structural moves preserve formula metadata, widths and loaded origins without copying values', () => {
  const s = sheet(); s.cols[2].formula.set(1, 'A2*2'); s.cols[2].displayWidth = 245;
  s.apply([[1,1,'9']]); // an edit made before insertion must move with its source
  const originalColumn = s.cols[2], p = planWriteBack(s,[frame('new',['10'])],'FirstColumn',null);
  assert.equal(p.edits.length,2); // title + result, no move/clear for any original cell
  apply(s,p);
  assert.equal(s.cols[3],originalColumn); assert.equal(s.formula(3,1),'A2*2'); assert.equal(s.cols[3].displayWidth,245);
  assert.equal(s.loaded(2,1).text,'5'); assert.equal(s.get(2,1),'9');
  s.undo(); assert.equal(s.cols[2],originalColumn); assert.equal(s.loaded(1,1).text,'5');
  s.redo(); assert.equal(s.cols[3],originalColumn); s.undo(); s.undo(); assert.equal(s.get(1,1),'5');
});
test('planning and an invalid edit after an insertion leave data and history untouched', () => {
  const s=sheet(); s.cols[1].formula.set(1,'A2*2');
  const before=JSON.stringify({csv:s.csv(),origins:[...s.originals],cols:s.cols.length,version:s.version});
  assert.throws(()=>s.apply([[2,1,'99']],100,4,[{col:0,count:1}]),/Formula cells/);
  assert.equal(JSON.stringify({csv:s.csv(),origins:[...s.originals],cols:s.cols.length,version:s.version}),before);
  assert.equal(s.canUndo,false);
});
test('file-backed insertions also move blank formatted columns beyond the last value', () => {
  const s=sheet(); const p=planWriteBack(s,[frame('new',['1'])],'AfterSelection',{columns:[2]},{backed:true});
  assert.deepEqual(p.inserts,[{col:3,count:1}]);
});
test('one million rows move by column identity with a small undo record', () => {
  const s=new GridStore();
  const rows=Uint32Array.from({length:1000001},(_,i)=>i),nums=new Float64Array(rows.length).fill(2);
  s.setLoadedBatches([{col:1,rows,nums,texts:new Map()}],()=> 'number');
  const before=s.cols[1];
  apply(s,planWriteBack(s,[frame('new',['7'])],'FirstColumn',null));
  assert.equal(s.cols[2],before); assert.equal(s.get(2,1000000),'2'); assert.ok(s.undoBytes<1024);
  s.undo(); assert.equal(s.cols[1],before); assert.equal(s.get(1,1000000),'2');
});


test('replacement at Excel width does not require room for an insertion', () => {
  const s=sheet(); s.setLoaded([{col:MAX_COLS-1,row:1,text:'2',kind:'number'}]);
  apply(s,planWriteBack(s,[frame('new',['7'])],'ReplaceSelection',{columns:[0]}));
  assert.equal(s.get(0,1),'7'); assert.equal(s.get(MAX_COLS-1,1),'2'); assert.deepEqual(s.inserts,[]);
});
test('the chosen placement comes before the selection the steps keep: every frame of a residuals operation keeps the selection, the first goes where the user chose and the others follow it', () => {
  // As Windows 5.3.0 fixed it (the sheet picked for an operation's output comes before the selection its steps keep):
  // MultipleLinearRegressionResiduals and LOESS write every frame with keep-selection="true".
  const frames = () => [frame('yfit', ['1', '2', '3'], {keepSelection: true, placement: 'AfterSelection'}), frame('studentised', ['4', '5', '6'], {keepSelection: true, placement: 'AfterSelection'}), frame('jackknife', ['7', '8', '9'], {keepSelection: true, placement: 'AfterSelection'})];
  const s = sheet();
  const plan = planWriteBack(s, frames(), 'LastColumn', {firstRow: 2, lastRow: 4, columns: [0]});
  assert.deepEqual(plan.written.map(w => w.x), [3, 4, 5]);
  apply(s, plan);
  assert.deepEqual([0, 1, 2, 3, 4, 5].map(c => text(s, c, 0)), ['dose', 'weight', 'note', 'yfit', 'studentised', 'jackknife']);
  const b = sheet();
  const before = planWriteBack(b, frames(), 'BeforeSelection', {firstRow: 2, lastRow: 4, columns: [1]});
  assert.deepEqual(before.written.map(w => w.x), [1, 2, 3]);
  apply(b, before);
  assert.deepEqual([0, 1, 2, 3, 4, 5].map(c => text(b, c, 0)), ['dose', 'yfit', 'studentised', 'jackknife', 'weight', 'note']);   // the selected column moved along, once
});

test('top-aligned results are inserted after the last of the selected areas in either selection order', () => {
  const areas = [
    {firstRow: 6, lastRow: 7, columns: [1, 2]},
    {firstRow: 10, lastRow: 11, columns: [4]}
  ];
  const cells = [
    {col: 1, row: 5, text: '10', kind: 'number'}, {col: 1, row: 6, text: '20', kind: 'number'},
    {col: 2, row: 5, text: '11', kind: 'number'}, {col: 2, row: 6, text: '21', kind: 'number'},
    {col: 3, row: 7, text: 'gap', kind: 'text'},
    {col: 4, row: 9, text: '12', kind: 'number'}, {col: 4, row: 10, text: '22', kind: 'number'},
    {col: 5, row: 0, text: 'right sentinel', kind: 'text'}
  ];
  for (const order of [[areas[0], areas[1]], [areas[1], areas[0]]]) {
    const insertAt = 5;
    const s = sheet(false);
    s.setLoaded(cells);
    s.cols[5].displayWidth = 215;
    const originalColumns = s.cols.slice(), before = s.csv();
    const plan = planWriteBack(s, [frame('Result', ['33', '63'])], 'AfterSelection',
      {columns: order.flatMap(area => area.columns)}, {startAtTop: true});
    assert.deepEqual(plan.inserts, [{col: insertAt, count: 1}]);
    assert.deepEqual(plan.written, [{x: insertAt, y: 0, width: 1, height: 3}]);
    assert.equal(apply(s, plan), true);
    assert.equal(s.headerRow, false);
    assert.deepEqual([0, 1, 2, 5, 9].map(row => s.get(insertAt, row)), ['Result', '33', '63', '', '']);
    assert.deepEqual(plan.input, order.flatMap(area => area.columns));   // the columns analysed have not moved
    assert.equal(s.kind(insertAt, 0), 'text');
    assert.equal(s.kind(insertAt, 1), 'number');
    const movedColumn = i => i < insertAt ? i : i + 1;
    originalColumns.forEach((column, i) => assert.equal(s.cols[movedColumn(i)], column));
    for (const cell of cells) {
      assert.equal(s.get(movedColumn(cell.col), cell.row), cell.text);
      assert.equal(s.kind(movedColumn(cell.col), cell.row), cell.kind);
    }
    assert.equal(s.cols[6].displayWidth, 215);
    assert.deepEqual(s.inserts, plan.inserts);
    s.undo();
    assert.equal(s.csv(), before);
    assert.deepEqual(s.inserts, []);
    assert.equal(s.canUndo, false);
    assert.equal(s.headerRow, false);
  }
});

// Windows tests/WorksheetOutput/PlacementCases.cs, with the 5.4.20 contiguous replacement correction: where results go when several areas are selected. `at` is the column of
// each result and `moved` where a column of the sheet is afterwards, null where a result has taken its place.
test('results go beside all of the areas selected, or in the place of each column that was selected and never over another', () => {
  const cases = [
    ['after A and D, two results', [0, 3], 'AfterSelection', [4, 5], c => c < 4 ? c : c + 2],
    ['after D and A, two results', [3, 0], 'AfterSelection', [4, 5], c => c < 4 ? c : c + 2],
    ['before D and B, one result', [3, 1], 'BeforeSelection', [1], c => c < 1 ? c : c + 1],
    ['in place of A and D, two results', [0, 3], 'ReplaceSelection', [0, 3], c => c === 0 || c === 3 ? null : c],
    ['in place of D and A, two results in that order', [3, 0], 'ReplaceSelection', [3, 0], c => c === 0 || c === 3 ? null : c],
    ['in place of A and D, one result', [0, 3], 'ReplaceSelection', [0], c => c === 0 ? null : c],
    ['in place of A and D, three results', [0, 3], 'ReplaceSelection', [0, 3, 4], c => c === 0 || c === 3 ? null : c < 4 ? c : c + 1],
    ['in place of the one block A:B, three results', [0, 1], 'ReplaceSelection', [0, 1, 2], c => c < 2 ? null : c + 1],
    ['after the one block A:B, two results', [0, 1], 'AfterSelection', [2, 3], c => c < 2 ? c : c + 2],
    ['as the first columns, two results', [0, 3], 'FirstColumn', [0, 1], c => c + 2],
    ['after the last used column, two results', [0, 3], 'LastColumn', [6, 7], c => c],
  ];
  const results = n => ({name: 'Out', columns: n, rows: 4, lengths: Array(n).fill(3), missingIndicator: '*',
    cells: Array.from({length: n}, (_, v) => ['Result ' + (v + 1), 100 * (v + 1), 100 * (v + 1) + 1, 100 * (v + 1) + 2].map((text, row) => ({col: v, row, text: String(text)}))).flat()});
  for (const backed of [false, true]) for (const [label, columns, placement, at, moved] of cases) {
    const s = new GridStore(); s.excelRows = true; s.headerRow = true;
    const cells = Array.from({length: 6}, (_, col) => ['H' + col, ...Array.from({length: 12}, (_, r) => String(10 * col + r))].map((text, row) => ({col, row, text, kind: row ? 'number' : 'text'}))).flat();
    s.setLoaded(cells);
    const before = s.csv(), plan = planWriteBack(s, [results(at.length)], placement, {columns}, {startAtTop: true, backed});
    assert.equal(apply(s, plan), true, label);
    at.forEach((c, v) => assert.deepEqual([0, 1, 2, 3, 4].map(r => s.get(c, r)), ['Result ' + (v + 1), String(100 * (v + 1)), String(100 * (v + 1) + 1), String(100 * (v + 1) + 2), ''], label));
    for (const {col, row, text} of cells) if (moved(col) !== null) assert.equal(s.get(moved(col), row), text, `${label}: column ${col}, row ${row + 1}`);
    // What was written is selected, block by block; the columns analysed are known by where they now are.
    assert.deepEqual(plan.shown.flatMap(b => Array.from({length: b.width}, (_, i) => b.x + i)), at, label);
    if (placement !== 'ReplaceSelection') assert.deepEqual(plan.input, columns.map(moved), label);
    s.undo(); assert.equal(s.csv(), before, label); assert.deepEqual(s.inserts, [], label);
  }
});
test('columns selected apart: a formula in one of them refuses the replacement, one between them does not, and later frames follow the last', () => {
  const make = () => { const s = sheet(); s.setLoaded([...[0, 1, 2, 3].flatMap(col => [0, 1, 2].map(row => ({col, row, text: String(col * 10 + row), kind: 'number'})))]); return s; };
  const between = make(); between.cols[1].formula.set(1, 'A2*2');
  const plan = planWriteBack(between, [frame('a', ['7']), {...frame('b', ['8']), placement: 'AfterSelection'}], 'ReplaceSelection', {columns: [0, 2]});
  assert.deepEqual(plan.written.map(w => w.x), [0, 1]);   // one result: column A's place is taken, and the next frame follows it
  assert.equal(apply(between, plan), true); assert.equal(between.formula(2, 1), 'A2*2');
  const within = make(); within.cols[2].formula.set(1, 'A2*2');
  assert.throws(() => planWriteBack(within, [{...frame('a', ['7']), columns: 2, lengths: [1, 1]}], 'ReplaceSelection', {columns: [0, 2]}), /formulas/);
});
test('an answer from separate ranges says which columns its results go beside: each once, in the order selected', () => {
  const book = new WorkbookStore();
  book.load({name: 'Places.xlsx', sheets: [{name: 'Data', rows: 20, columns: 5, cells: Array.from({length: 5}, (_, col) => Array.from({length: 13}, (_, row) => ({col, row, text: row ? String(col + row) : 'H' + col, kind: row ? 'number' : 'text'}))).flat()}]});
  const store = book.sheets[0].store, revision = {workbook: book.revision, sheet: store.version, headerRow: store.headerRow};
  const read = areas => {
    const source = analysisMetadata(book, 0, {areas, revision});
    const pending = worksheetSliceInput(source, source.slices.map(s => ({...s, heading: 'sheet'})), {supportsSlices: true, minColumns: 1, maxColumns: 9});
    return worksheetInputFrom(pending, columnValues(book, 0, pending.request)).worksheetWriteTarget;
  };
  assert.deepEqual(read([{x: 3, y: 2, width: 2, height: 4}, {x: 0, y: 1, width: 1, height: 4}, {x: 3, y: 8, width: 1, height: 4}]), {sheet: 0, sheetName: 'Data', columns: [3, 4, 0], revision});
});
test('Sort takes one block, also when it was selected as neighbours, and names areas that are apart', () => {
  const book = new WorkbookStore();
  book.load({name: 'Sort.xlsx', sheets: [{name: 'Data', rows: 20, columns: 5, cells: [{col: 0, row: 0, text: 'H', kind: 'text'}, {col: 4, row: 12, text: '1', kind: 'number'}]}]});
  const store = book.sheets[0].store, revision = {workbook: book.revision, sheet: store.version, headerRow: store.headerRow};
  const area = (x, y, width, height) => ({x, y, width, height}), source = (...areas) => sortSource(analysisMetadata(book, 0, {areas, revision}));
  for (const areas of [[area(1, 1, 1, 9), area(0, 1, 1, 9)], [area(0, 1, 1, 9), area(1, 1, 1, 9)], [area(0, 1, 2, 9), area(1, 1, 1, 9)]]) {
    const one = source(...areas);
    assert.deepEqual([one.selection, one.range, one.slices, one.selectionError], [[0, 1], {first: 2, last: 10}, undefined, undefined]);
  }
  const words = 'Sort works on one block of cells, and you selected separate areas: ';
  assert.equal(source(area(0, 0, 1, 10), area(3, 2, 1, 10)).selectionError, words + 'A1:A10, D3:D12. Select one block, then press Refresh worksheet.');
  assert.equal(source(area(0, 1, 1, 9), area(1, 2, 1, 9)).selectionError, words + 'A2:A10, B3:B11. Select one block, then press Refresh worksheet.');   // neighbours on other rows
  assert.equal(source(area(0, 1, 1, 9), area(2, 1, 1, 9), area(4, 4, 1, 1)).selectionError, words + 'A2:A10, C2:C10, E5. Select one block, then press Refresh worksheet.');
  const single = analysisMetadata(book, 0, {columns: [], range: area(0, 1, 2, 9), revision});
  assert.equal(sortSource(single), single); assert.equal(sortSource(null), null);
});

test('top-aligned output still refuses insertion beyond the rightmost Excel column without an edit', () => {
  const s = sheet(false);
  s.setLoaded([{col: MAX_COLS - 1, row: 8, text: '7', kind: 'number'}]);
  const before = s.version;
  assert.throws(() => planWriteBack(s, [frame('Result', ['9'])], 'AfterSelection',
    {columns: [MAX_COLS - 1]}, {startAtTop: true}), /No room to write output data/);
  assert.equal(s.version, before);
  assert.equal(s.get(MAX_COLS - 1, 8), '7');
  assert.deepEqual(s.inserts, []);
  assert.equal(s.canUndo, false);
});

test('ordinary selected-range output still aligns values to input rows and honours the worksheet title setting', () => {
  for (const header of [true, false]) {
    const s = sheet(header);
    const plan = planWriteBack(s, [frame('Result', ['33', '63'])], 'AfterSelection',
      {firstRow: 6, lastRow: 7, columns: [0]});
    apply(s, plan);
    assert.deepEqual([0, 1, 5, 6].map(row => s.get(1, row)), [header ? 'Result' : '', '', '33', '63']);
    assert.equal(s.headerRow, header);
  }
});

const replacement = n => ({columns:n, lengths:Array(n).fill(1),
  cells:Array.from({length:n}, (_,col)=>[{col,row:0,text:'New '+col},{col,row:1,text:'10'}]).flat()});

for (const kind of ['mergedRegions','formulaRegions']) {
  test('replacement refuses before changing any selected column, including unsaved ' + kind + ' cells', () => {
    for (const firstColumn of [1,2]) {
      const s = sheet(), original=s.csv();
      // Formula/spill and merged tails have no saved value in C. B:C straddles the selection, C:D starts in it.
      s[kind] = [{firstRow:50,lastRow:55,firstColumn,lastColumn:firstColumn+1}];
      s.apply([[0,1,'42']]);
      const before=s.csv(), version=s.version;
      assert.throws(()=>planWriteBack(s,[replacement(3)],'ReplaceSelection',{columns:[0,2]}), /merged|formula/i);
      assert.equal(s.csv(),before);
      assert.equal(s.version,version);
      assert.deepEqual(s.inserts,[]);
      assert.ok(s.undo()); assert.equal(s.csv(),original);
      assert.ok(s.redo()); assert.equal(s.csv(),before);
    }
  });

  test('excess results after a contiguous replacement move a whole adjacent ' + kind + ' region intact', () => {
    const s=sheet(), original=s.csv();
    const before={firstRow:5,lastRow:9,firstColumn:2,lastColumn:3};
    s[kind]=[before];
    const plan=planWriteBack(s,[replacement(4)],'ReplaceSelection',{columns:[0,1]});
    assert.deepEqual(plan.inserts,[{col:2,count:2}]);
    assert.ok(apply(s,plan));
    assert.equal(s.get(4,0),'note'); assert.equal(s.get(4,3),'c');
    assert.deepEqual(s[kind],[{...before,firstColumn:4,lastColumn:5}]);
    assert.ok(s.undo()); assert.equal(s.csv(),original); assert.deepEqual(s[kind],[before]);
  });
}

test('rejected excess output and a refused chained replacement do not consume an older undo step', () => {
  const s = sheet(), original=s.csv();
  s.apply([[0,1,'42']]);
  const before=s.csv();
  s.col(MAX_COLS-1).displayWidth=80;
  assert.throws(()=>planWriteBack(s,[replacement(3)],'ReplaceSelection',{columns:[0,1]}), /room/);
  s.col(MAX_COLS-1).displayWidth=0;
  s.mergedRegions=[{firstRow:0,lastRow:2,firstColumn:1,lastColumn:2}];
  assert.throws(()=>planWriteBack(s,[replacement(2),replacement(1)],'ReplaceSelection',{columns:[0,1]}), /merged/);
  assert.equal(s.csv(),before);
  assert.ok(s.undo()); assert.equal(s.csv(),original);
});

test('replacement with an extra result rolls back all writes on failure, including during Undo and Redo', () => {
  const s = sheet(), initial=s.csv();
  s.apply([[0,1,'42']]);
  const plan=planWriteBack(s,[replacement(3)],'ReplaceSelection',{columns:[0,1]});
  const snapshot=()=>[s.csv(),s.version,s.columns.slice(),s.inserts,Array.from(s.originals.entries()).sort(),s.canUndo,s.canRedo];
  function refuseOnce(action) {
    const before=snapshot(), target=s.cols[1], write=target.write;
    target.write=function(...args) {
      write.apply(this,args);
      throw new Error('simulated refusal during second column');
    };
    try { assert.throws(action,/simulated refusal/); }
    finally { delete target.write; }
    assert.deepEqual(snapshot(),before);
  }
  refuseOnce(()=>apply(s,plan));
  assert.ok(apply(s,plan));
  assert.equal(s.get(3,0),'note');
  refuseOnce(()=>s.undo());
  assert.ok(s.undo());
  refuseOnce(()=>s.redo());
  assert.ok(s.redo());
  assert.ok(s.undo()); assert.ok(s.undo());
  assert.equal(s.csv(),initial);
});

test('replacement includes an array tail beyond the last populated worksheet column', () => {
  const s=sheet();
  s.formulaRegions=[{firstColumn:2,lastColumn:6,firstRow:20,lastRow:21}];
  assert.throws(()=>planWriteBack(s,[replacement(2)],'ReplaceSelection',{columns:[0,6]}),/formula/i);
  assert.deepEqual(s.inserts,[]);
});

test('planned result columns cannot cut a live spill whose recorded anchor was one cell',()=>{
  const s=sheet(), output=frame('Ranks',['1','2','3']);
  const at=c=>({columns:[c],firstRow:2,lastRow:4});
  s.formulaRegions=[{arrayKind:'dynamic',firstRow:2,lastRow:2,firstColumn:3,lastColumn:3}];
  s.calculationAreas=[{...s.formulaRegions[0],lastRow:50001,lastColumn:4}];
  s.growColumns(6);
  for(const [where,c] of [['AfterSelection',3],['BeforeSelection',4],['ReplaceSelection',4]]){
    assert.throws(()=>planWriteBack(s,[output],where,at(c),{backed:true}),/array|read-only/);
  }
  for(const [where,c] of [['BeforeSelection',3],['AfterSelection',4]]) {
    assert.doesNotThrow(()=>planWriteBack(s,[output],where,at(c),{backed:true}));
  }
  assert.equal(s.get(0,1),'1');
  assert.equal(s.shifts.length,0);
});

test('a shorter label selection with missing output at the end still lines up with the observations', () => {
  const s = sheet(), result = frame('score', ['4', '7', null, null], {byRows: true});
  const range = {firstRow: 3, lastRow: 4, columns: [0]};
  apply(s, planWriteBack(s, [result], 'LastColumn', range));
  assert.deepEqual([0, 1, 2, 3, 4, 5].map(r => text(s, 3, r)), ['score', '', '4', '7', '*', '*']);
  const own = sheet();
  apply(own, planWriteBack(own, [{...result, byRows: false}], 'LastColumn', range));
  assert.deepEqual([1, 2, 3, 4].map(r => text(own, 3, r)), ['4', '7', '*', '*']);
  assert.doesNotThrow(() => planWriteBack(sheet(), [frame('score', [null, null], {byRows: true})], 'LastColumn', null));
});

test('a longer category key stays with its counts, independently of the row of the first code', () => {
  const codes = frame('code', ['2', '3']);
  const result = {...codes, categoryKey: true, columns: 3, lengths: [2, 3, 3], cells: [
    ...codes.cells, ...frame('key', ['low', 'medium', 'high']).cells.map(c => ({...c, col: 1})),
    ...frame('count', ['0', '1', '1']).cells.map(c => ({...c, col: 2}))]};
  const range = {firstRow: 8, lastRow: 9, columns: [0]};
  const s = sheet(false), plan = planWriteBack(s, [result], 'LastColumn', range);
  assert.deepEqual(plan.written, [{x: 3, y: 0, width: 3, height: 9}]);
  apply(s, plan);
  assert.deepEqual([0, 1, 7, 8].map(r => text(s, 3, r)), ['', '', '2', '3']);
  assert.deepEqual([0, 1, 2].map(r => text(s, 4, r)), ['low', 'medium', 'high']);
  assert.deepEqual([0, 1, 2].map(r => text(s, 5, r)), ['0', '1', '1']);
  for (const [frame, options] of [[{...result, categoryKey: false}, {}], [result, {startAtTop: true}]]) {
    const own = sheet();
    apply(own, planWriteBack(own, [frame], 'LastColumn', range, options));
    assert.deepEqual([1, 2, 7, 8].map(r => text(own, 3, r)), ['2', '3', '', '']);
  }
});
