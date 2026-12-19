import { test } from 'node:test';
import assert from 'node:assert/strict';
import { WorkbookStore } from './workbook.mjs';
import { CSV_FILE_LIMIT, utf8Length } from './store.mjs';
import { analysisMetadata, columnValues, snapshotColumns } from './analysis-source.mjs';
import { worksheetInput, worksheetInputFrom } from './operation-data.mjs';

// Reliability audit of 19 December 2026 (A1, A2, A9): values read for an analysis, or copied out of the workbook as plain
// values, must be the values the worksheet holds now, in the sheet read. The write-back side of A1 (Grid/main.tsx
// prepareWriteFrames) is driven natively by Tests/analysis-workflow-driver.swift ("single-changed" and the two-sheet test).

const weights = (values, more = []) => [{col: 0, row: 0, text: 'Weight', kind: 'text'},
  ...values.map((v, i) => ({col: 0, row: i + 1, text: String(v), kind: 'number'})), ...more];
const book = (...sheets) => {
  const workbook = new WorkbookStore();
  workbook.load({id: 'x', name: 'stale.xlsx', formulaCount: sheets.flatMap(s => s.cells).filter(c => c.formula).length,
    sheets: sheets.map(({name, cells}) => ({name, rows: 4, columns: 2, cells}))});
  return workbook;
};
const edit = (workbook, col, row, text, sheet = 0) => { if (workbook.sheets[sheet].store.apply([[col, row, text]])) workbook.changed(); };
const read = (workbook, sheet = 0) => {
  const meta = analysisMetadata(workbook, sheet, {columns: [0]}), pending = worksheetInput(meta, [0], 2, 4);
  return {pending, input: worksheetInputFrom(pending, columnValues(workbook, sheet, pending.request))};
};

test('A1: a one-range read carries the revision and sheet it was read at; the original columns are not copied after an edit', () => {
  const workbook = book({name: 'S', cells: weights([2, 5, 3])}), store = workbook.sheets[0].store;
  const {pending, input} = read(workbook);
  assert.deepEqual(input.columns[0].values, ['2', '5', '3']);
  assert.deepEqual(input.worksheetRevision, {workbook: workbook.revision, sheet: store.version, headerRow: true, sheetIndex: 0, sheetName: 'S'});
  // Unchanged since the read: the original column is copied beside the results.
  const copy = {columns: [0], rowOffset: 0, header: false, revision: input.worksheetRevision};
  assert.equal(snapshotColumns(workbook, 0, copy).length, 1);
  // A3 changed to 20 after the read: results computed from 5 must not be paired with 20.
  edit(workbook, 0, 2, '20');
  assert.throws(() => snapshotColumns(workbook, 0, copy), /^Error: The worksheet changed after the analysis read it\.$/);
  // A new read carries the new revision, and its copy goes ahead with the edited value.
  const again = worksheetInputFrom(pending, columnValues(workbook, 0, pending.request));
  assert.deepEqual(again.columns[0].values, ['2', '20', '3']);
  assert.equal(snapshotColumns(workbook, 0, {...copy, revision: again.worksheetRevision})[0].nums[2], 20);
  // A copy that names no revision (lesson data, a source without a read) is not refused.
  assert.equal(snapshotColumns(workbook, 0, {columns: [0]}).length, 1);
});

test('A1: the copy reaches only the sheet the analysis read, even when another sheet has the same version', () => {
  // Codex's retest: First and Second are both unedited (version 0) in one workbook revision. A read of First must not let
  // its results be paired with Second when Start another run has refreshed the form to Second.
  const workbook = book({name: 'First', cells: weights([2, 5, 3])}, {name: 'Second', cells: weights([9, 8, 7])});
  assert.equal(workbook.sheets[0].store.version, workbook.sheets[1].store.version);
  const {input} = read(workbook, 0);
  assert.deepEqual([input.worksheetRevision.sheetIndex, input.worksheetRevision.sheetName], [0, 'First']);
  const revision = input.worksheetRevision;
  assert.throws(() => snapshotColumns(workbook, 1, {sheet: 1, sheetName: 'Second', columns: [0], revision}), /^Error: The worksheet changed after the analysis read it\.$/);
  assert.throws(() => snapshotColumns(workbook, 1, {columns: [0], revision}), /changed after the analysis read it/);
  // The sheet read, named as the read named it, still copies: its values, not Second's.
  assert.deepEqual(Array.from(snapshotColumns(workbook, 1, {sheet: 0, sheetName: 'First', columns: [0], revision})[0].nums).slice(1), [2, 5, 3]);
  // A revision naming no sheet cannot show which sheet was read, and is refused.
  const {sheetIndex, sheetName, ...unnamed} = revision;
  assert.throws(() => snapshotColumns(workbook, 0, {sheet: 0, sheetName: 'First', columns: [0], revision: unnamed}), /changed after the analysis read it/);
  // A renamed sheet is no longer the sheet read.
  workbook.sheets[0].name = 'Renamed';
  assert.throws(() => snapshotColumns(workbook, 0, {sheet: 0, columns: [0], revision}), /changed after the analysis read it/);
});

test('A2: a CSV or TSV file and copied columns refuse formula results that may be out of date or were never saved', () => {
  const doubled = [1, 2, 3].map(row => ({col: 1, row, text: String(2 * [0, 2, 5, 3][row]), kind: 'number', formula: `A${row + 1}*2`}));
  const workbook = book({name: 'S', cells: weights([2, 5, 3], [{col: 1, row: 0, text: 'B', kind: 'text'}, ...doubled])}), store = workbook.sheets[0].store;
  // Saved results, unedited: the file keeps them and the columns copy.
  assert.equal(store.csvFile(), 'Weight,B\r\n2,4\r\n5,10\r\n3,6\r\n');
  assert.equal(store.csvFile('\t'), 'Weight\tB\r\n2\t4\r\n5\t10\r\n3\t6\r\n');
  assert.equal(snapshotColumns(workbook, 0, {columns: [0, 1]}).length, 2);
  // A3 changed to 20: B's saved results (B3 still 10) may be out of date, so neither CSV nor TSV nor a copy takes them.
  edit(workbook, 0, 2, '20');
  assert.throws(() => store.csvFile(), /^Error: Cell B2 holds a formula result that may be out of date or was never saved\. Recalculate and save the workbook in Excel, then reopen it, before saving it as CSV or TSV\.$/);
  assert.throws(() => store.csvFile('\t'), /before saving it as CSV or TSV/);
  assert.throws(() => snapshotColumns(workbook, 0, {columns: [0, 1]}), /^Error: Cell B2 holds a formula result/);
  // Column A alone holds no formula and still copies, with the edit.
  assert.equal(snapshotColumns(workbook, 0, {columns: [0]})[0].nums[2], 20);

  // A formula with no saved result (B4) is refused even before any edit; a saved empty text result is a blank cell.
  const missing = book({name: 'S', cells: weights([2, 5, 3], [{col: 1, row: 1, text: '4', kind: 'number', formula: 'A2*2'}, {col: 1, row: 3, text: '', kind: 'blank', formula: 'A4*2'}])});
  assert.throws(() => missing.sheets[0].store.csvFile(), /^Error: Cell B4 holds a formula result/);
  assert.throws(() => snapshotColumns(missing, 0, {columns: [1]}), /^Error: Cell B4 holds a formula result/);
  const blank = book({name: 'S', cells: weights([2, 5, 3], [{col: 1, row: 1, text: '4', kind: 'number', formula: 'A2*2'}, {col: 1, row: 3, text: '', kind: 'blank', formula: 'IF(A4>9,1,"")', savedEmpty: true}])});
  assert.equal(blank.sheets[0].store.formulaUnavailable(1, 3), false);
  assert.equal(blank.sheets[0].store.csvFile(), 'Weight,\r\n2,4\r\n5,\r\n3,\r\n');
});

test('A9: a CSV or TSV file StatsDirect could not open again is refused before the grid builds it', () => {
  // A1 and XFD1048576: at least 17,180,917,763 bytes of separators and line endings, refused without visiting the cells.
  const sparse = new WorkbookStore();
  sparse.load({id: 'x', name: 'sparse.xlsx', sheets: [{name: 'S', rows: 1048576, columns: 16384,
    cells: [{col: 0, row: 0, text: 'a', kind: 'text'}, {col: 16383, row: 1048575, text: 'z', kind: 'text'}]}]});
  const store = sparse.sheets[0].store;
  let reads = 0; const get = store.get.bind(store); store.get = (c, r) => { reads++; return get(c, r); };
  assert.throws(() => store.csvFile(), /^Error: Saved as CSV or TSV, this worksheet would be larger than 50 MB, the most StatsDirect can open again\. Save it as an Excel workbook instead\.$/);
  assert.equal(reads, 0);

  // Long text: refused as the rows are written, at the first byte over the limit; at the limit exactly, written. Each row is
  // one 32,000-character field and a line ending, after the title row "x" (the byte-order mark makes 3 more bytes).
  const rows = n => {
    const workbook = new WorkbookStore(), text = 'é'.repeat(16000);  // 32,000 bytes in UTF-8
    workbook.load({id: 'x', name: 'long.xlsx', sheets: [{name: 'S', rows: n + 1, columns: 1,
      cells: [{col: 0, row: 0, text: 'x', kind: 'text'}, ...Array.from({length: n}, (_, i) => ({col: 0, row: i + 1, text, kind: 'text'}))]}]});
    return workbook.sheets[0].store;
  };
  const size = n => 3 + 3 + n * 32002;
  const fits = Math.floor((CSV_FILE_LIMIT - 6) / 32002);
  assert.ok(size(fits) <= CSV_FILE_LIMIT && size(fits + 1) > CSV_FILE_LIMIT);
  const text = rows(fits).csvFile();
  assert.equal(3 + Buffer.byteLength(text, 'utf8'), size(fits));
  assert.throws(() => rows(fits + 1).csvFile(), /larger than 50 MB/);
  // The plain text the test drivers read has no limit.
  assert.equal(rows(fits + 1).csv().length, 3 + (fits + 1) * 16002);
  assert.deepEqual(['a', 'é', '€', '😀', 'a,é'].map(utf8Length), [1, 2, 3, 4, 4]);
});
