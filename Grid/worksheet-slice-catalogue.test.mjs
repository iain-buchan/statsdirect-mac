import {test} from 'node:test';
import assert from 'node:assert/strict';
import {analysisMetadata, columnValues} from './analysis-source.mjs';
import {EntryTable} from './entry-table.mjs';
import {screenSelection, sliceHeading, worksheetInput, worksheetInputFrom, worksheetRows, worksheetSliceInput} from './operation-data.mjs';
import {WorkbookStore} from './workbook.mjs';

function worksheet() {
  const book = new WorkbookStore();
  book.load({name: 'Catalogue.xlsx', sheets: [{name: 'Data', rows: 18, columns: 5, headerRow: true, cells: [
    ...['Visit dates', 'Reference', 'Follow-up', 'Group A', 'Group B']
      .map((text, col) => ({col, row: 0, text, kind: 'text'})),
    {col: 0, row: 1, text: '2026-01-05', kind: 'datetime'},
    {col: 0, row: 3, text: '2026-01-07', kind: 'text'},
    {col: 0, row: 8, text: '2026-02-12', kind: 'text'},
    {col: 0, row: 9, text: '2026-02-13', kind: 'datetime'},
    {col: 1, row: 1, text: '0012', kind: 'text'},
    {col: 1, row: 3, text: 'Reference value', kind: 'text'},
    {col: 2, row: 12, text: 'Follow-up value', kind: 'text'},
    {col: 2, row: 13, text: '*', kind: 'text'},
    {col: 3, row: 1, text: '7', kind: 'number'},
    {col: 3, row: 2, text: '*', kind: 'text'},
    {col: 3, row: 4, text: '11', kind: 'number'},
    {col: 4, row: 5, text: 'Second cohort', kind: 'text'},
    {col: 4, row: 6, text: '12', kind: 'number'},
    {col: 4, row: 7, text: '15', kind: 'number'}
  ]}]});
  return book;
}

function selection(book, areas, mode) {
  const store = book.sheets[0].store;
  const revision = {workbook: book.revision, sheet: store.version, headerRow: store.headerRow};
  const source = analysisMetadata(book, 0, {areas, revision});
  const slices = source.slices.map(slice => ({...slice, heading: sliceHeading(slice, mode)}));
  return {source, slices};
}

function readSlices(book, {source, slices}, prompt) {
  const pending = worksheetSliceInput(source, slices, prompt);
  return worksheetInputFrom(pending, columnValues(book, 0, pending.request));
}

test('Date and Time Intervals refuses two slices and reads all selected dates on a single-range retry', () => {
  const book = worksheet(), mode = 'DateReplaceMissing';
  const range = {x: 0, y: 1, width: 1, height: 3};
  const {source, slices} = selection(book, [range, {x: 0, y: 8, width: 1, height: 2}], mode);
  assert.deepEqual(slices.map(slice => [slice.first, slice.heading]), [[undefined, 'sheet'], [undefined, 'sheet']]);
  assert.throws(() => worksheetSliceInput(source, slices, {supportsSlices: true, minColumns: 1, maxColumns: 1}),
    {message: 'Choose one worksheet column.'});

  const single = analysisMetadata(book, 0, {range});
  const {first, last} = worksheetRows(single, single.selection);
  const pending = worksheetInput(single, single.selection, first, last);
  const frame = worksheetInputFrom(pending, columnValues(book, 0, pending.request));
  assert.deepEqual(frame.range, {columns: [0], firstRow: 2, lastRow: 4});
  assert.deepEqual(frame.columns, [{title: 'Visit dates', values: ['2026-01-05', '', '2026-01-07'], serials: [46027, null, null]}]);
});

test('a text input keeps the first observation, blanks, and worksheet order per slice', () => {
  const book = worksheet();
  const picked = selection(book, [{x: 2, y: 12, width: 1, height: 2}, {x: 1, y: 1, width: 1, height: 3}], 'Text');
  const answer = readSlices(book, picked, {supportsSlices: true, minColumns: 1, maxColumns: 256});
  assert.deepEqual(answer.columns, [
    {title: 'Follow-up', values: ['Follow-up value', '*']},
    {title: 'Reference', values: ['0012', '', 'Reference value']}
  ]);
  assert.deepEqual(answer.slices, [
    {column: 2, firstRow: 13, lastRow: 14, hasTitle: false, heading: 'sheet'},
    {column: 1, firstRow: 2, lastRow: 4, hasTitle: false, heading: 'sheet'}
  ]);
});

test('a skip-missing input supplies independent ranges and their missing markers to the engine', () => {
  const book = worksheet();
  const picked = selection(book, [{x: 4, y: 5, width: 1, height: 3}, {x: 3, y: 1, width: 1, height: 4}], 'NumericSkipMissing');
  const answer = readSlices(book, picked, {supportsSlices: true, minColumns: 2, maxColumns: 2});
  assert.deepEqual(answer.columns, [
    {title: 'Second cohort', values: ['12', '15']},
    {title: 'Group A', values: ['7', '*', '', '11']}
  ]);
  assert.deepEqual(answer.slices, [
    {column: 4, firstRow: 6, lastRow: 8, hasTitle: true, heading: 'first'},
    {column: 3, firstRow: 2, lastRow: 5, hasTitle: false, heading: 'sheet'}
  ]);
});

test('fixed and special entry tables require one rectangle before copying data', () => {
  const book = worksheet();
  const {source} = selection(book, [{x: 3, y: 1, width: 1, height: 2}, {x: 4, y: 6, width: 1, height: 2}], 'NumericReplaceMissing');
  const fixed = {screen: true, minColumns: 2, maxColumns: 2, rows: 2, fixedRows: true};
  assert.throws(() => screenSelection(source, fixed), {message: 'Select one rectangular worksheet range to fill this table.'});

  const special = {screen: true, minColumns: 2, maxColumns: 2, rows: 12, labels: ['Successes', 'Failures']};
  const table = new EntryTable(special, source);
  assert.equal(table.pending, null);
  assert.equal(table.store.count(), 0);
  assert.throws(() => table.input(), {message: 'Select one rectangular worksheet range to fill this table.'});
  table.paste('7\t12\n11\t15');
  assert.deepEqual(table.input().columns, [
    {title: 'Successes', values: ['7', '11']},
    {title: 'Failures', values: ['12', '15']}
  ]);
});

test('a column without a title goes by its letter in an analysis, as on Windows, and a heading that reads like one is kept', () => {
  const cells = [[0, 0, 'Column B'], [0, 1, '1'], [0, 2, '2'], [1, 1, '3'], [1, 2, '4']].map(([col, row, text]) => ({col, row, text, kind: row ? 'number' : 'text'}));
  const read = headerRow => {
    const w = new WorkbookStore();
    w.load({name: 'untitled.xlsx', sheets: [{name: 'Data', rows: 3, columns: 2, headerRow, cells}]});
    const source = analysisMetadata(w, 0, {columns: [0, 1]});
    return [source.columns.slice(0, 2), columnValues(w, 0, {columns: [0, 1], first: 2, last: 3}).columns.map(c => c.title)];
  };
  assert.deepEqual(read(true), [['Column B', 'B'], ['Column B', 'B']]);
  assert.deepEqual(read(false), [['A', 'B'], ['A', 'B']]);
});
