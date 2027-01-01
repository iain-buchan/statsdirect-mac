import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {unavailableRow, hiddenAxes} from './analysis-visibility.mjs';
import {meeting} from './array-rooms.mjs';

// While Excel is to work the results out, the cells that the dynamic arrays could fill are found from what the worksheet holds. Here they
// are compared, on random worksheets, with the rule applied cell by cell: from the formula to the right while its row is empty, and in
// each of these columns down to the next cell in use, never further than in the column before.
const COLUMNS = 9, ROWS = 30;
function worksheet(random) {
  const at = n => Math.floor(random() * n), cells = new Map(), regions = [], filled = [];
  for (let i = at(25); i > 0; i--) { const c = at(COLUMNS), r = at(ROWS); cells.set(c + ',' + r, {col: c, row: r, text: String(i), kind: 'number'}); }
  for (let i = 1 + at(4); i > 0; i--) {
    const c = at(COLUMNS), r = at(ROWS), dynamic = random() < 0.8;
    if (filled.some(a => c >= a.firstColumn && c <= a.lastColumn && r >= a.firstRow && r <= a.lastRow)) continue;
    const area = {firstColumn: c, lastColumn: Math.min(COLUMNS - 1, c + at(3)), firstRow: r, lastRow: Math.min(ROWS - 1, r + at(5)), arrayKind: dynamic ? 'dynamic' : 'legacy'};
    if (filled.some(a => area.firstColumn <= a.lastColumn && a.firstColumn <= area.lastColumn && area.firstRow <= a.lastRow && a.firstRow <= area.lastRow)) continue;
    for (let x = c; x <= area.lastColumn; x++) for (let y = r; y <= area.lastRow; y++)
      if (random() < 0.8) cells.set(x + ',' + y, {col: x, row: y, text: '1', kind: 'number'}); else cells.delete(x + ',' + y);
    cells.set(c + ',' + r, {col: c, row: r, text: '1', kind: 'number', formula: 'SEQUENCE(2)'});
    regions.push(area); filled.push(area);
  }
  const w = new WorkbookStore();
  w.load({name: 'Arrays.xlsx', id: 'x', formulaCount: regions.length, sheets: [{name: 'Data', columns: COLUMNS, rows: ROWS, headerRow: false, cells: [...cells.values()], formulaRegions: regions}]});
  const {store} = w.sheets[0], dynamic = regions.filter(a => a.arrayKind === 'dynamic');
  const inUse = (c, r) => dynamic.some(a => c === a.firstColumn && r === a.firstRow) || cells.has(c + ',' + r) && !dynamic.some(a => c >= a.firstColumn && c <= a.lastColumn && r >= a.firstRow && r <= a.lastRow);
  const blank = (c, r) => !cells.has(c + ',' + r) && !regions.some(a => c >= a.firstColumn && c <= a.lastColumn && r >= a.firstRow && r <= a.lastRow), doubtful = new Set();
  for (const {firstColumn, firstRow} of dynamic) {
    let limit = 2 * ROWS;
    for (let c = firstColumn; c < COLUMNS && (c === firstColumn || !inUse(c, firstRow)); c++) {
      let r = firstRow + 1;
      while (r <= limit && !inUse(c, r)) r++;
      limit = Math.min(limit, r - 1);
      for (let y = firstRow; y <= limit; y++) if (blank(c, y)) doubtful.add(c + ',' + y);
    }
  }
  return {store, doubtful, dynamic, blank};
}

test('the cells that arrays could fill while results are awaited are those that the rule gives cell by cell', () => {
  let seed = 20261229, met = 0;
  const random = () => (seed = seed * 48271 % 2147483647) / 2147483647, at = n => Math.floor(random() * n);
  for (let round = 0; round < 3000; round++) {
    const {store, doubtful} = worksheet(random);
    for (let c = 0; c < COLUMNS; c++) for (let r = 0; r < ROWS; r++) assert.equal(store.blankInDoubt(c, r), false, 'nothing is awaited yet');
    store.formulasStale = true;
    for (let c = 0; c < COLUMNS; c++) for (let r = 0; r < 2 * ROWS; r++) assert.equal(store.blankInDoubt(c, r), doubtful.has(c + ',' + r), `round ${round}, column ${c}, row ${r}`);
    const c = at(COLUMNS), from = at(ROWS), to = from + at(ROWS), rows = Array.from({length: to - from + 1}, (_, i) => from + i).filter(r => doubtful.has(c + ',' + r));
    assert.deepEqual([store.doubtfulRow(c, from, to), store.doubtfulRow(c, from, to, true), store.doubtfulRow(c, from, to, false, true)], [rows[0] ?? -1, rows.at(-1) ?? -1, -1], `round ${round}`);
    met += rows.length;
  }
  assert.ok(met > 10000);
});

test('while StatsDirect calculates, and once it has stopped, every blank to the right of a dynamic array formula and below it is in doubt', () => {
  let seed = 20261230, met = 0;
  const random = () => (seed = seed * 48271 % 2147483647) / 2147483647, at = n => Math.floor(random() * n);
  for (let round = 0; round < 1000; round++) {
    const {store, dynamic, blank} = worksheet(random), doubtful = (c, r) => blank(c, r) && dynamic.some(a => a.firstColumn <= c && a.firstRow <= r);
    store.localCalculation = store.formulasStale = true;
    for (let c = 0; c < COLUMNS; c++) for (let r = 0; r < 2 * ROWS; r++) assert.equal(store.blankInDoubt(c, r), doubtful(c, r), `round ${round}, column ${c}, row ${r}`);
    const c = at(COLUMNS), from = at(ROWS), to = from + at(ROWS), rows = Array.from({length: to - from + 1}, (_, i) => from + i).filter(r => doubtful(c, r));
    assert.deepEqual([store.doubtfulRow(c, from, to), store.doubtfulRow(c, from, to, true), store.doubtfulRow(c, from, to, false, true)], [rows[0] ?? -1, rows.at(-1) ?? -1, -1], `round ${round}`);
    met += rows.length;
  }
  assert.ok(met > 5000);
});

test('the reason names the array nearest above the cell, and none where many rooms are told by their columns', () => {
  const w = new WorkbookStore(), formula = (row, text) => ({col: 0, row, text: '1', kind: 'number', formula: text}), room = (firstColumn, lastColumn, firstRow, lastRow, column, known = true) => ({firstColumn, lastColumn, firstRow, lastRow, column, known});
  w.load({name: 'Rooms.xlsx', id: 'x', formulaCount: 2, sheets: [{name: 'Data', columns: 5, rows: 20, headerRow: false, cells: [formula(1, 'SEQUENCE(9,2)'), formula(4, 'SEQUENCE(3,3)')]}]});
  const {store} = w.sheets[0], one = cell => cell + ' is empty, but one of the array formulas that have no room for their results may fill it. Clear the cells in their way.';
  store.localCalculation = true;
  store.calculationRooms = [room(1, 1, 1, 9, 0), room(1, 2, 4, 6, 0), room(3, 3, 0, 9, -1), room(4, 4, 0, 9, -1, false)];
  const only = (cell, array) => `Cell ${cell} is empty, but the array formula in ${array} may fill it.`;
  assert.deepEqual([[1, 2], [1, 5], [1, 8], [2, 5], [3, 2], [4, 2], [2, 2]].map(([c, r]) => store.blankInDoubt(c, r) ? store.whyInDoubt(c, r) : 'a blank'),
    [only('B3', 'A2'), only('B6', 'A5'), only('B9', 'A2'), only('C6', 'A5'), one('Cell D3'), 'Cell E3 is empty, but an array formula may fill it.', 'a blank']);
});

test('rooms named with the results: of a known size beyond the data too, others among the data alone, and hidden rows left out', () => {
  const w = new WorkbookStore();
  w.load({name: 'Rooms.xlsx', id: 'x', formulaCount: 1, sheets: [{name: 'Data', columns: 4, rows: 20, headerRow: false, cells: [{col: 0, row: 4, text: '5', kind: 'number'}, {col: 1, row: 4, text: '5', kind: 'number'}], formulaRegions: []}]});
  const {store} = w.sheets[0];
  store.localCalculation = true;
  store.calculationRooms = [{firstColumn: 0, lastColumn: 0, firstRow: 1, lastRow: 9, column: 0, known: true}, {firstColumn: 1, lastColumn: 16383, firstRow: 1, lastRow: 1048575, column: 1, known: false}];
  const rows = (first, last) => [0, 1, 2, 3].map(c => unavailableRow(store, c, hiddenAxes(store).rows, 0, 1048575, last, store.columnUsedRows(c) - 1));
  assert.deepEqual([rows(), rows(0, true)], [[1, 1, -1, -1], [9, 3, -1, -1]]);
  store.hiddenSpans = [{columns: false, first: 1, last: 2}, {columns: false, first: 7, last: 9}];
  assert.deepEqual([rows(), rows(0, true)], [[3, 3, -1, -1], [6, 3, -1, -1]]);
  store.hiddenSpans = [{columns: false, first: 1, last: 9}];
  assert.deepEqual(rows(), [-1, -1, -1, -1]);
});

test('the ranges that share a cell with another one are found, and a save names none of them', () => {
  let seed = 7; const at = n => (seed = Math.imul(seed, 48271) >>> 0) % n;
  for (let i = 0, met = 0; i < 400 || met < 200; i++) {
    const ranges = Array.from({length: 2 + at(6)}, () => { const firstColumn = at(8), firstRow = at(12); return {firstColumn, firstRow, lastColumn: firstColumn + at(3), lastRow: firstRow + at(5)}; });
    const share = (a, b) => a !== b && a.firstColumn <= b.lastColumn && b.firstColumn <= a.lastColumn && a.firstRow <= b.lastRow && b.firstRow <= a.lastRow;
    const wanted = ranges.filter(a => ranges.some(b => share(a, b)));
    assert.deepEqual(ranges.filter(a => meeting(ranges).has(a)), wanted, JSON.stringify(ranges));
    met += wanted.length > 0;
  }
  const w = new WorkbookStore(), dynamic = (c, r) => ({arrayKind: 'dynamic', firstColumn: c, lastColumn: c, firstRow: r, lastRow: r});
  w.load({name: 'Ranges.xlsx', id: 'x', formulaCount: 3, sheets: [{name: 'Data', columns: 8, rows: 20, headerRow: false, formulaRegions: [dynamic(0, 1), dynamic(1, 0), dynamic(4, 0)],
    cells: [[0, 1, 'A9'], [1, 0, 'A8'], [4, 0, 'A7']].map(([col, row, formula]) => ({col, row, text: '', kind: 'blank', formula}))}]});
  const {store} = w.sheets[0], area = (firstColumn, firstRow, lastColumn, lastRow, formula) => ({firstColumn, firstRow, lastColumn, lastRow, formula});
  const across = area(0, 1, 3, 1, 'A9'), down = area(1, 0, 1, 3, 'A8'), apart = area(4, 0, 4, 2, 'A7');
  store.contestedRanges = [across, apart]; assert.deepEqual(store.contestedStill(), [across, apart]);
  store.contestedRanges = [across, down, apart]; assert.deepEqual(store.contestedStill(), [apart]);   // Excel does not open a file with both
});
