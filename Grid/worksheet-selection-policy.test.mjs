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

// Windows 5.4.17, tests/DataSelection/CursorCellChecks.cs: the same cases, with the selections made as the grid makes them.
{
  const {dataSelection, noteSelection, worksheetAreas} = await import('./worksheet-selection-policy.mjs');
  const cell = (x, y) => ({x, y, width: 1, height: 1});
  const column = (x, height = 13) => ({x, y: 0, width: 1, height});
  // Each step is one selection the grid takes: [rectangles in the order made, whole columns, whole rows].
  const steps = (...list) => {
    let prior = {...empty};
    for (const [rects, columns = [], rows = []] of list) {
      const next = {columns: compact(...columns), rows: compact(...rows),
        ...(rects.length ? {current: {cell: [rects.at(-1).x, rects.at(-1).y], range: rects.at(-1), rangeStack: rects.slice(0, -1)}} : {})};
      noteSelection(prior, next);
      prior = next;
    }
    return prior;
  };
  const shown = selection => JSON.stringify([worksheetAreas(selection), selection.columns.toArray(), selection.rows.toArray()]);
  const reads = (selection, rects, columns = [], rows = []) =>
    assert.equal(shown(dataSelection(selection)), JSON.stringify([rects, columns, rows]));

  test('areas added to the cell where the cursor stood are read without that cell', () => {
    // The user's report: two columns added with Command to the cursor's cell.
    reads(steps([[cell(1, 0)]], [[cell(1, 0)], [2]], [[cell(1, 0)], [2, 3]]), [], [2, 3]);
    reads(steps([[cell(2, 0)]], [[cell(2, 0), column(2)]], [[cell(2, 0), column(2), column(3)]]), [column(2), column(3)]);
    reads(steps([[cell(1, 6)]], [[cell(1, 6), column(0)]]), [column(0)]);
    reads(steps([[cell(1, 0)]], [[cell(1, 0)], [], [4]]), [], [], [4]);
    // While the added rectangle is still one cell, in the middle of a drag, nothing is left out.
    reads(steps([[cell(1, 0)]], [[cell(1, 0), cell(2, 0)]]), [cell(1, 0), cell(2, 0)]);
  });
  test('selections that do not begin with the cursor cell are read as they are', () => {
    reads(steps([[cell(1, 0)]]), [cell(1, 0)]);
    reads(steps([[column(1)]], [[column(1), column(3)]]), [column(1), column(3)]);
    reads(steps([[cell(1, 0)]], [[cell(1, 0), cell(3, 0)]], [[cell(1, 0), cell(3, 0), cell(5, 0)]]), [cell(1, 0), cell(3, 0), cell(5, 0)]);
    // A single cell added after a range, or after a column heading, was clicked with Command held, and stays.
    reads(steps([[column(2)]], [[column(2), cell(1, 0)]]), [column(2), cell(1, 0)]);
    reads(steps([[], [2]], [[cell(1, 0)], [2]]), [cell(1, 0)], [2]);
    // The cursor's cell clicked again with Command held is chosen, and stays once.
    reads(steps([[cell(1, 0)]], [[cell(1, 0), cell(1, 0)]], [[cell(1, 0), cell(1, 0), column(2)]]), [cell(1, 0), column(2)]);
    // A first area of two cells is a range, and stays.
    reads(steps([[{x: 0, y: 0, width: 2, height: 1}]], [[{x: 0, y: 0, width: 2, height: 1}], [2]]), [{x: 0, y: 0, width: 2, height: 1}], [2]);
    // A selection made in one step, as a test hook or a restored selection makes it, has no cursor cell to leave out.
    reads(steps([[cell(1, 0), column(2)]]), [cell(1, 0), column(2)]);
  });
  test('the cursor cell is forgotten once the selection starts again, and a selection keeps its own reading', () => {
    reads(steps([[cell(1, 0)]], [[], [2]], [[cell(1, 0)], [2]]), [cell(1, 0)], [2]);
    const led = steps([[cell(1, 0)]], [[cell(1, 0)], [2]]);
    assert.equal(dataSelection(led), dataSelection(led));
    assert.equal(dataSelection(led).current, undefined);
    // The same selection taken again later, after others, is read as it was (a range pick that is cancelled).
    noteSelection({...empty}, led);
    reads(led, [], [2]);
    const whole = steps([[column(1)]]);
    assert.equal(dataSelection(whole), whole);
  });
}
