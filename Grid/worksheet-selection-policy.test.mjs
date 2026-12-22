import {test} from 'node:test';
import assert from 'node:assert/strict';
import {activeAreaAlone, analysisWorksheetSelection, hasMultipleWorksheetAreas, requireOneWorksheetArea, singleWorksheetSelection} from './worksheet-selection-policy.mjs';

const compact = (...indexes) => ({length: indexes.length, toArray: () => indexes});
const empty = {columns: compact(), rows: compact()};
const cellSelection = (range, rangeStack = []) => ({...empty, current: {range, rangeStack}});
const one = {x: 0, y: 0, width: 1, height: 10};
const two = {x: 1, y: 11, width: 1, height: 10};
const overlap = {x: 0, y: 2, width: 1, height: 5};
const revision = {workbook: 2, sheet: 3, headerRow: false};

test('analysis keeps prior rectangles in gesture order, then the active rectangle, even with overlaps', () => {
  assert.deepEqual(analysisWorksheetSelection(cellSelection(two, [one, overlap]), revision), {
    columns: [], range: two, areas: [one, overlap, two], revision,
  });
  assert.deepEqual(analysisWorksheetSelection(cellSelection(one, [two]), revision).areas, [two, one]);
  assert.deepEqual(analysisWorksheetSelection(cellSelection(one), revision), {columns: [], range: one, revision});
  assert.deepEqual(analysisWorksheetSelection({...empty, columns: compact(0, 2)}, revision), {
    columns: [0, 2], range: undefined, revision,
  });
});

test('mixed axes are explicit and analysis does not materialise a million row indexes', () => {
  const rows = {length: 1048576, toArray: () => assert.fail('must not materialise row indexes')};
  const multi = {...cellSelection(two, [one]), columns: compact(3), rows};
  assert.deepEqual(analysisWorksheetSelection(multi, revision), {
    columns: [3], range: two, areas: [one, two], rowCount: 1048576, selectionConflict: true, revision,
  });
  assert.deepEqual(analysisWorksheetSelection({...empty, rows}, revision), {
    columns: [], range: undefined, rowCount: 1048576, revision,
  });
  assert.deepEqual(singleWorksheetSelection(multi), {multipleAreas: true, areas: [one, two, {wholeColumns: true, x: 3, width: 1}, {wholeRows: true, count: 1048576}]});
});

test('a compound selection lists its areas for the AI read: rectangles in the order selected, then whole columns in runs, then whole rows', () => {
  assert.deepEqual(singleWorksheetSelection(cellSelection(one, [two, overlap])).areas, [two, overlap, one]);
  const rows = {length: 3, toArray: () => assert.fail('must not materialise row indexes'), first: () => 4, last: () => 6};
  assert.deepEqual(singleWorksheetSelection({...cellSelection(two), columns: compact(0, 1, 5), rows}).areas,
    [two, {wholeColumns: true, x: 0, width: 2}, {wholeColumns: true, x: 5, width: 1}, {wholeRows: true, count: 3, y: 4, height: 3}]);
  assert.deepEqual(singleWorksheetSelection({...cellSelection(two), rows: {...rows, last: () => 9}}).areas, [two, {wholeRows: true, count: 3}]);
});

test('single-area operations still accept legacy selections and refuse all compound shapes', () => {
  for (const selected of [empty, cellSelection(one), {...empty, columns: compact(0, 2)}, {...empty, rows: compact(2, 4)}]) {
    assert.equal(hasMultipleWorksheetAreas(selected), false);
    assert.doesNotThrow(() => requireOneWorksheetArea(selected, 'copy'));
  }
  for (const selected of [
    cellSelection(two, [one]), {...cellSelection(two), columns: compact(0)},
    {...cellSelection(two), rows: compact(0)}, {columns: compact(0), rows: compact(0)},
  ]) {
    assert.equal(hasMultipleWorksheetAreas(selected), true);
    assert.throws(() => requireOneWorksheetArea(selected, 'copy'), /Select one worksheet area to copy/);
    assert.equal(singleWorksheetSelection(selected).multipleAreas, true);
    assert.equal(singleWorksheetSelection(selected).columns, undefined);
  }
});

test('a plain press on the active cell starts again from the active range, dropping the other areas', () => {
  // No area, or one: nothing to drop.
  assert.equal(activeAreaAlone(empty), null);
  assert.equal(activeAreaAlone(cellSelection(one)), null);
  // Two ranges: the active range on its own.
  assert.deepEqual(activeAreaAlone(cellSelection(two, [one])), {range: two, rangeStack: []});
  // A range with a ticked column: the range on its own.
  assert.deepEqual(activeAreaAlone({...cellSelection(one), columns: compact(3)}), {range: one, rangeStack: []});
  // Ticked columns and rows without a range are left to the grid.
  assert.equal(activeAreaAlone({columns: compact(1), rows: compact(2)}), null);
});
