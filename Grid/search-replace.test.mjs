// Search and Replace in place of what was searched (write-back.mjs planSearched), with the cases of Windows' own test
// (tests/Learning/SearchReplace.cs): only the cells that match change, or those below them move up. Every other cell stays as it was.
import test from 'node:test';
import assert from 'node:assert/strict';
import {GridStore} from './store.mjs';
import {planWriteBack} from './write-back.mjs';
import {columnValues} from './analysis-source.mjs';

const SCORE = ['Score', '5', '-9', '7', 'n/a', '', '-9', '12.3456789', '3', '-9', '8'], ANSWER = ['Answer', 'yes', 'no', 'Yes', '', 'no', '12', 'maybe', 'no', 'yes', 'no'];
function sheet(columns = [SCORE, ANSWER], {header = true, formats = {}} = {}) {
  const s = new GridStore();
  s.excelRows = true; s.headerRow = header; s.formulaAuthoring = true; s.protectedFormulaCells = new Set();
  s.setLoaded(columns.flatMap((values, col) => values.map((value, row) => {
    const {text = value, kind, formula} = typeof value === 'object' ? value : {};
    return {col, row, text, kind: kind ?? (/^-?[\d.]+$/.test(text) && !(col === 1 && text === '12') ? 'number' : 'text'), ...(formula ? {formula} : {})};
  }).filter(c => c.text !== '' || c.formula)));
  s.growColumns(columns.length);
  for (const [key, numberFormat] of Object.entries(formats)) s.formats.set(key, {numberFormat});
  return s;
}
const column = (s, c, last = 12) => Array.from({length: last}, (_, r) => s.formula(c, r) ? '=' + s.formula(c, r) : s.get(c, r));
// What the engine hands to the page (HostParameters.cs Searched and FrameOutput) for the columns `areas` ({column, firstRow, lastRow}, rows from 1).
function search(s, areas, matches, replace, {deletes = false, deletesRows = false} = {}) {
  const read = areas.map(({column: c, firstRow, lastRow}) => {
    const rows = []; for (let r = firstRow - 1; r < lastRow; r++) if (!s.hiddenSpans?.some(h => !h.columns && r >= h.first && r <= h.last)) rows.push(r);
    return {c, rows, values: rows.map(r => ({text: s.get(c, r), kind: s.kind(c, r)}))};
  });
  const cells = [], searched = {deletes, deletesRows, columns: read.map(({c, rows, values}, v) => {
    const matched = values.flatMap((value, i) => matches(value) ? [i] : []);
    values.forEach((value, i) => { const now = matched.includes(i) && replace ? replace(value) : value; if (now) cells.push({col: v, row: i + 1, ...now}); });
    return {column: c, firstRow: rows[0], lastRow: rows.at(-1), rows: rows.length === rows.at(-1) - rows[0] + 1 ? null : rows, count: values.length, matched};
  })};
  const {firstRow, lastRow} = areas[0], one = areas.every(a => a.firstRow === firstRow && a.lastRow === lastRow);
  const range = {columns: areas.map(a => a.column), ...(one ? {firstRow, lastRow, ...(searched.columns[0].rows ? {visibleRows: searched.columns[0].rows.map(r => r + 1)} : {})} : {})};
  return planWriteBack(s, [{columns: areas.length, rows: Math.max(...read.map(r => r.rows.length)) + 1, cells, lengths: read.map(r => r.rows.length), missingIndicator: '*', placement: 'ReplaceSelection', searched}], 'ReplaceSelection', range);
}
const write = (s, plan) => plan.edits.length > 0 && s.apply(plan.edits, Math.max(s.rows, plan.rows), Math.max(s.columns.length, plan.cols), plan.inserts, null, false, plan.taking);
const below = limit => ({text, kind}) => kind === 'number' && Number(text) < limit, is = wanted => ({text}) => text === wanted;
const number = text => () => ({text, kind: 'number'}), words = text => () => ({text, kind: 'text'});
const area = (c, firstRow, lastRow) => [{column: c, firstRow, lastRow}];

test('a part of a column is searched: only the cells that match change, and Undo and Redo take them back and make them again', () => {
  const s = sheet(), before = column(s, 0), answers = column(s, 1);
  const plan = search(s, area(0, 4, 8), below(0), number('99'));
  assert.equal(plan.message, 'Changed 1 cell');
  assert.equal(write(s, plan), true);
  assert.deepEqual(column(s, 0), ['Score', '5', '-9', '7', 'n/a', '', '99', '12.3456789', '3', '-9', '8', '']);
  assert.deepEqual(column(s, 1), answers);
  s.undo(); assert.deepEqual(column(s, 0), before);
  s.redo(); assert.equal(s.get(0, 6), '99');
});
test('a whole column keeps its heading, its text and its blank cells', () => {
  const s = sheet();
  write(s, search(s, area(0, 2, 11), is('-9'), number('91')));
  assert.deepEqual(column(s, 0), ['Score', '5', '91', '7', 'n/a', '', '91', '12.3456789', '3', '91', '8', '']);
});
test('a hidden row is not searched and stays', () => {
  const s = sheet(); s.hiddenSpans = [{columns: false, first: 6, last: 6}];
  write(s, search(s, area(0, 2, 11), below(0), number('0')));
  assert.deepEqual(column(s, 0), ['Score', '5', '0', '7', 'n/a', '', '-9', '12.3456789', '3', '0', '8', '']);
  // Shown since it was read: nothing is written by places that no longer hold.
  const later = sheet(); later.hiddenSpans = [{columns: false, first: 6, last: 6}];
  const range = {columns: [0], firstRow: 2, lastRow: 11, visibleRows: [2, 3, 4, 5, 6, 8, 9, 10, 11]}; later.hiddenSpans = [];
  assert.throws(() => planWriteBack(later, [{columns: 1, cells: [], lengths: [9], searched: {deletes: false, columns: [{column: 0, firstRow: 1, rows: range.visibleRows.map(r => r - 1), count: 9, matched: [1]}]}}], 'ReplaceSelection', range), /visible worksheet rows have changed/);
});
test('cells that are deleted: those below them in what was searched move up, and the rest of the column stays', () => {
  let s = sheet();
  const plan = search(s, area(0, 2, 11), below(0), null, {deletes: true});
  assert.equal(plan.message, 'Deleted 3 cells and moved up the ones below in the selection');
  write(s, plan);
  assert.deepEqual(column(s, 0), ['Score', '5', '7', 'n/a', '', '12.3456789', '3', '8', '', '', '', '']);
  s = sheet();
  write(s, search(s, area(0, 3, 8), below(0), null, {deletes: true}));
  assert.deepEqual(column(s, 0), ['Score', '5', '7', 'n/a', '', '12.3456789', '', '', '3', '-9', '8', '']);
  assert.deepEqual([4, 5].map(r => s.kind(0, r)), ['blank', 'number']);
});
test('two deletions in one column cannot move its cells over one another', () => {
  const s = sheet([['Header', '-9', '2', '-9', '4', '5', '6']]), before = column(s, 0);
  const overlapping = [...area(0, 3, 7), ...area(0, 2, 5)];
  for (const ranges of [overlapping, [...overlapping].reverse()]) {
    assert.throws(() => search(s, ranges, is('-9'), null, {deletes: true}), /overlap/);
    assert.deepEqual(column(s, 0), before);
    assert.equal(s.canUndo, false);
    assert.deepEqual(search(s, ranges, is('absent'), null, {deletes: true}).edits, []);
  }
  write(s, search(s, [...area(0, 4, 7), ...area(0, 2, 3)], is('-9'), null, {deletes: true}));
  assert.deepEqual(column(s, 0, 7), ['Header', '2', '', '4', '5', '6', '']);
  s.undo(); assert.deepEqual(column(s, 0), before);
  s.redo(); assert.deepEqual(column(s, 0, 7), ['Header', '2', '', '4', '5', '6', '']);
});
test('a search cannot clear or flatten an array, even if only its anchor was selected', () => {
  const s = sheet([['Score', '-9', {text: '1', kind: 'number', formula: 'SEQUENCE(3)'}, '2', '3', '4']]);
  const anchor = {firstColumn: 0, lastColumn: 0, firstRow: 2, lastRow: 2, arrayKind: 'dynamic'};
  s.formulaRegions = [anchor];
  s.calculationAreas = [{...anchor, lastRow: 4}];
  s.calculationSlots = [[0, 3], [0, 4]];
  const before = column(s, 0);
  for (const match of [is('1'), is('2')]) {
    assert.throws(() => search(s, area(0, 2, 6), match, number('77')), /array formula/);
    for (const deletesRows of [true, false])
      assert.throws(() => search(s, area(0, 2, 6), match, null, {deletes: true, deletesRows}), /array formula/);
  }
  assert.throws(() => search(s, area(0, 2, 3), below(2), number('77')), /array formula/);
  assert.deepEqual(column(s, 0), before);
  assert.equal(s.canUndo, false);
  // A search that leaves the spill in place can still change another cell.
  write(s, search(s, area(0, 2, 6), is('4'), number('12')));
  assert.deepEqual(column(s, 0, 6), ['Score', '-9', '=SEQUENCE(3)', '2', '3', '12']);
  s.undo(); assert.deepEqual(column(s, 0), before);
  const one = sheet([['Score', {text: '1', kind: 'number', formula: 'SEQUENCE(1)'}]]);
  one.formulaRegions = [{...anchor, firstRow: 1, lastRow: 1}];
  write(one, search(one, area(0, 2, 2), is('1'), number('12')));
  assert.equal(column(one, 0)[1], '12');
  one.undo(); assert.equal(column(one, 0)[1], '=SEQUENCE(1)');
});
test('rows that are deleted go out of every column that was searched, whichever of them matches', () => {
  let s = sheet([['Score', '1', '-9', '3'], ['Amount', '', '10', '20'], ['Site', 'a', 'b', 'c']]);
  const both = (last, ...firsts) => firsts.map((firstRow, column) => ({column, firstRow, lastRow: last}));
  let plan = search(s, both(4, 2, 2), is('-9'), null, {deletes: true, deletesRows: true});
  assert.equal(plan.message, 'Deleted 1 row and moved up the ones below in the selection');
  write(s, plan);
  assert.deepEqual([0, 1, 2].map(c => column(s, c, 5)), [['Score', '1', '3', '', ''], ['Amount', '', '20', '', ''], ['Site', 'a', 'b', 'c', '']]);
  const values = [['Score', '', '', '-9', '4', '5'], ['Amount', '7', '-9', '8', '9']];
  s = sheet(values);
  plan = search(s, both(6, 2, 2), is('-9'), null, {deletes: true, deletesRows: true});
  assert.equal(plan.message, 'Deleted 2 rows and moved up the ones below in the selection');
  write(s, plan);
  assert.deepEqual([0, 1].map(c => column(s, c, 6)), [['Score', '', '4', '5', '', ''], ['Amount', '7', '9', '', '', '']]);
  s.undo(); assert.deepEqual([0, 1].map(c => column(s, c, 6)), [values[0], [...values[1], '']]);
  // In columns that were selected in different rows, only cells can be deleted.
  const apart = [{column: 0, firstRow: 4, lastRow: 5}, {column: 1, firstRow: 2, lastRow: 6}];
  assert.throws(() => search(s, apart, is('-9'), null, {deletes: true, deletesRows: true}), /^Error: Rows can only be deleted if the same rows are selected in every column\. Select the columns again\.$/);
  write(s, search(s, apart, is('-9'), null, {deletes: true}));
  assert.deepEqual([0, 1].map(c => column(s, c, 6)), [['Score', '', '', '4', '', '5'], ['Amount', '7', '8', '9', '', '']]);
  s.undo();
  // A hidden row stays where it is.
  s.hiddenSpans = [{columns: false, first: 4, last: 4}];
  write(s, search(s, both(6, 2, 2), is('-9'), null, {deletes: true, deletesRows: true}));
  assert.deepEqual([0, 1].map(c => column(s, c, 6)), [['Score', '', '5', '', '4', ''], ['Amount', '7', '', '', '9', '']]);
  s = sheet(values); plan = search(s, both(6, 2, 2), is('none'), null, {deletes: true, deletesRows: true});
  assert.equal(plan.message, 'No cells matched'); assert.deepEqual(plan.edits, []);
});
test('a formula that would have to move refuses the whole step, and one that keeps its place does not', () => {
  const s = sheet([['A', '-9', {text: '10', kind: 'number', formula: 'C2*2'}, '7'], ['B', '1', '2', '3'], ['C', '5']]), before = [0, 1].map(c => column(s, c, 5));
  const moves = /^Error: Cells with formulas would have to move up, and this command can not move them\. Select columns without formulas below the cells to delete, or replace the values with "" instead of deleting them\.$/;
  assert.throws(() => search(s, area(0, 2, 4), is('-9'), null, {deletes: true}), moves);
  assert.throws(() => search(s, [...area(0, 2, 4), ...area(1, 2, 4)], is('-9'), null, {deletes: true, deletesRows: true}), moves);
  assert.deepEqual([0, 1].map(c => column(s, c, 5)), before);
  write(s, search(s, area(0, 2, 4), is('7'), null, {deletes: true}));
  assert.deepEqual(column(s, 0, 5), ['A', '-9', '=C2*2', '', '']);
});
test('a cell of a merged area is not changed', () => {
  const s = sheet(); s.mergedRegions = [{firstColumn: 0, lastColumn: 0, firstRow: 2, lastRow: 3}];
  assert.throws(() => search(s, area(0, 2, 11), is('-9'), number('2')), /^Error: The results would replace part of a merged cell\. Choose other cells or unmerge the cells first\.$/);
  assert.equal(search(s, area(0, 2, 11), is('8'), number('2')).edits.length, 1);
});
test('words take the place of words, a number that of a word, and nothing empties the cell', () => {
  const s = sheet();
  write(s, search(s, area(1, 2, 11), is('no'), number('2.5')));
  assert.deepEqual(column(s, 1), ['Answer', 'yes', '2.5', 'Yes', '', '2.5', '12', 'maybe', '2.5', 'yes', '2.5', '']);
  assert.equal(s.kind(1, 2), 'number'); assert.equal(s.kind(1, 6), 'text');
  write(s, search(s, area(1, 2, 11), is(''), words('none')));
  write(s, search(s, area(1, 2, 11), is('maybe'), words('')));
  assert.deepEqual(column(s, 1), ['Answer', 'yes', '2.5', 'Yes', 'none', '2.5', '12', '', '2.5', 'yes', '2.5', '']);
});
test('nothing found changes nothing and says so', () => {
  const s = sheet(), plan = search(s, area(0, 2, 11), below(-1000), number('0'));
  assert.equal(plan.message, 'No cells matched'); assert.deepEqual(plan.edits, []); assert.deepEqual(plan.shown, []);
});
test('ranges that start in different rows: each match is changed in its own row', () => {
  const s = sheet();
  write(s, search(s, [{column: 0, firstRow: 7, lastRow: 11}, {column: 1, firstRow: 2, lastRow: 4}], ({text}) => text === '-9' || text === 'no', words('found')));
  assert.deepEqual(column(s, 0), ['Score', '5', '-9', '7', 'n/a', '', 'found', '12.3456789', '3', 'found', '8', '']);
  assert.deepEqual(column(s, 1), ['Answer', 'yes', 'found', 'Yes', '', 'no', '12', 'maybe', 'no', 'yes', 'no', '']);
});
test('formulas that do not match stay formulas, and one that matches gives its place to the value', () => {
  const s = sheet([['A', '1', '2', '30'], ['Double', ...['2', '4', '60'].map((text, i) => ({text, kind: 'number', formula: `N(A${i + 2})*2`}))]]);
  const plan = search(s, area(1, 2, 4), ({text}) => Number(text) > 10, number('1'));
  assert.deepEqual([...plan.taking], ['1,3']);
  write(s, plan);
  assert.deepEqual(column(s, 1, 4), ['Double', '=N(A2)*2', '=N(A3)*2', '1']);
  s.undo(); assert.deepEqual(column(s, 1, 4), ['Double', '=N(A2)*2', '=N(A3)*2', '=N(A4)*2']);
});
test('a formula that cannot be changed here refuses the whole step', () => {
  const s = sheet([['A', '1', '-2', '-3'], ['B', '2', '-4', {text: '-6', kind: 'number', formula: 'A4*2'}]]); s.formulaAuthoring = false;
  const before = [column(s, 0, 4), column(s, 1, 4)];
  assert.throws(() => write(s, search(s, [{column: 0, firstRow: 2, lastRow: 4}, {column: 1, firstRow: 2, lastRow: 4}], below(0), number('0'))), /read-only/);
  assert.deepEqual([column(s, 0, 4), column(s, 1, 4)], before); assert.equal(s.canUndo, false);
});
test('a number in the place of a date is the date that the cell shows, as in Excel', () => {
  const s = sheet([['Seen', {text: '2026-03-01 00:00:00', kind: 'datetime'}, {text: '2026-03-02 00:00:00', kind: 'datetime'}]], {formats: {'0,1': 'dd/mm/yyyy', '0,2': 'dd/mm/yyyy'}});
  const day = columnValues({name: 'Book', contentRevision: 0, sheets: [{name: 'Sheet1', store: s}]}, 0, {columns: [0], first: 2, last: 3}).columns[0].serials;
  assert.deepEqual(day, [46082, 46083]);
  write(s, search(s, area(0, 3, 3), () => true, number(String(day[1] + 1))));
  assert.deepEqual([s.get(0, 1), s.get(0, 2), s.kind(0, 2)], ['2026-03-01 00:00:00', '2026-03-03 00:00:00', 'datetime']);
  assert.equal(s.formats.get('0,2').numberFormat, 'dd/mm/yyyy');
});
test('another place for the results takes whole columns, as before', () => {
  const s = sheet(), plan = search(s, area(0, 2, 11), below(0), number('99'));
  const frame = {columns: 1, rows: 3, cells: [{col: 0, row: 0, text: 'Score', kind: 'text'}, {col: 0, row: 1, text: '99', kind: 'number'}], lengths: [1], searched: {deletes: false, columns: []}};
  assert.ok(plan.edits.length);
  assert.deepEqual(planWriteBack(s, [frame], 'LastColumn', {firstRow: 2, lastRow: 2, columns: [0]}).written, [{x: 2, y: 0, width: 1, height: 2}]);
});
