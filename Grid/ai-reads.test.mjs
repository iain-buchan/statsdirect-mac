import { test } from 'node:test';
import assert from 'node:assert/strict';
import { WorkbookStore } from './workbook.mjs';
import { tutorData, worksheetAIData, tutorInfo, copilotSelection } from './tutor-data.mjs';
import { headingCells } from './ai-selection.mjs';

// Reliability audit of 19 December 2026, A3 and A4: what the AI readers (tutor, Claude, Copilot and ChatGPT reads) take
// from the worksheet. The local R binding built from a read is tested in R by Tests/conversation-r-driver.swift.

const book = cells => {
  const workbook = new WorkbookStore();
  workbook.load({id: 'x', name: 'ai.xlsx', formulaCount: cells.filter(c => c.formula).length, sheets: [{name: 'S', rows: 5, columns: 2, cells}]});
  return workbook;
};
const heading = [{col: 0, row: 0, text: 'Score', kind: 'text'}, {col: 1, row: 0, text: 'Other', kind: 'text'}];
const selectA2toA4 = {columns: [], range: {x: 0, y: 1, width: 1, height: 3}};

test('A3: a trailing formula with no saved result is refused, not left out as a blank row', () => {
  // Codex's case: A2 = 10, A3 = 20, A4 = B4*2 with no saved result, B4 = 15. A2:A4 selected.
  const cells = [...heading, {col: 0, row: 1, text: '10', kind: 'number'}, {col: 0, row: 2, text: '20', kind: 'number'},
    {col: 1, row: 3, text: '15', kind: 'number'}];
  const missing = book([...cells, {col: 0, row: 3, text: '', kind: 'blank', formula: 'B4*2'}]);
  const read = tutorData(missing, 0, selectA2toA4);
  assert.equal(read.hasStaleFormulas, true);
  assert.equal(worksheetAIData(missing, 0, selectA2toA4).hasStaleFormulas, true);
  // So too when the request names the rows itself.
  assert.equal(tutorData(missing, 0, {}, {columns: [0], firstRow: 2, lastRow: 4}).hasStaleFormulas, true);

  // A saved empty text result is a blank cell: left out at the end, as a genuinely blank cell is, and not refused.
  const savedEmpty = book([...cells, {col: 0, row: 3, text: '', kind: 'blank', formula: 'IF(B4>9,"",B4)', savedEmpty: true}]);
  const blankResult = tutorData(savedEmpty, 0, selectA2toA4);
  assert.deepEqual([blankResult.hasStaleFormulas, blankResult.lastRow, blankResult.columns[0].values], [false, 3, ['10', '20']]);
  assert.match(blankResult.blankRowsOmitted, /^Rows 4 to 4 are blank/);
  const blank = tutorData(book(cells), 0, selectA2toA4);
  assert.deepEqual([blank.hasStaleFormulas, blank.lastRow, blank.columns[0].values], [false, 3, ['10', '20']]);

  // A saved result is used as it is.
  const saved = tutorData(book([...cells, {col: 0, row: 3, text: '30', kind: 'number', formula: 'B4*2'}]), 0, selectA2toA4);
  assert.deepEqual([saved.hasStaleFormulas, saved.lastRow, saved.columns[0].values], [false, 4, ['10', '20', '30']]);
});

test('A4: text that looks like numbers is marked for the local R binding; number columns are not', () => {
  // Codex's case: 01, 1, 001 and A as text in A2:A5, numbers 1 to 4 beside them.
  const cells = [...heading, ...['01', '1', '001', 'A'].map((text, i) => ({col: 0, row: i + 1, text, kind: 'text'})),
    ...[1, 2, 3, 4].map((n, i) => ({col: 1, row: i + 1, text: String(n), kind: 'number'}))];
  const read = tutorData(book(cells), 0, {}, {columns: [0, 1], firstRow: 2, lastRow: 5});
  assert.deepEqual(read.columns.map(c => [c.values, c.rText]), [[['01', '1', '001', 'A'], true], [['1', '2', '3', '4'], undefined]]);
  // All-numeric-looking text is text too.
  const digits = book([...heading, ...['01', '1', '001'].map((text, i) => ({col: 0, row: i + 1, text, kind: 'text'}))]);
  assert.equal(tutorData(digits, 0, {}, {columns: [0], firstRow: 2, lastRow: 4}).columns[0].rText, true);
  // Blank cells do not make a number column text.
  const gaps = book([...heading, {col: 1, row: 1, text: '7', kind: 'number'}, {col: 1, row: 3, text: '9', kind: 'number'}]);
  assert.deepEqual(tutorData(gaps, 0, {}, {columns: [1], firstRow: 2, lastRow: 4}).columns[0], {index: 1, title: 'Other', values: ['7', null, '9']});
});

test('A3 retest: reads with no last row reach a missing result below the data; edited results are refused; controls pass', () => {
  // Codex's retest of 19129e9a: heading Response, A2 = 10, A3 = 20, A4 = B4*2, B4 = 15.
  const head = [{col: 0, row: 0, text: 'Response', kind: 'text'}, {col: 0, row: 1, text: '10', kind: 'number'},
    {col: 0, row: 2, text: '20', kind: 'number'}, {col: 1, row: 3, text: '15', kind: 'number'}];
  const missing = book([...head, {col: 0, row: 3, text: '', kind: 'blank', formula: 'B4*2'}]);
  const wholeColumn = {columns: [0]};
  for (const [read, what] of [[tutorData(missing, 0, {}, {columns: [0], firstRow: 2}), 'columns [0] from row 2, no last row'],
    [tutorData(missing, 0, wholeColumn), 'column A selected by its heading'],
    [worksheetAIData(missing, 0, wholeColumn), 'Worksheet AI Assist, column A selected'],
    [tutorData(missing, 0, selectA2toA4), 'A2:A4 selected']]) {
    assert.deepEqual([read.hasStaleFormulas, read.unavailableCell], [true, 'A4'], what);
  }
  // A missing result in a result range below the data counts as well (a shared formula's rows with nothing saved).
  const spanBook = new WorkbookStore();
  spanBook.load({id: 's', name: 'span.xlsx', formulaCount: 1, sheets: [{name: 'S', rows: 8, columns: 2, cells: head,
    formulaRegions: [{firstColumn: 0, lastColumn: 0, firstRow: 4, lastRow: 6}]}]});
  assert.equal(spanBook.sheets[0].store.formulaResultSpans(0).length, 1);
  const spanRead = tutorData(spanBook, 0, {}, {columns: [0], firstRow: 2});
  assert.deepEqual([spanRead.hasStaleFormulas, spanRead.unavailableCell], [true, 'A5'], 'an empty result range below the data');

  // Case 1: A4's saved 30, then B4 edited to 50: every formula result is out of date.
  const cached = book([...head, {col: 0, row: 3, text: '30', kind: 'number', formula: 'B4*2'}]);
  const fresh = tutorData(cached, 0, {}, {columns: [0], firstRow: 2});
  assert.deepEqual([fresh.hasStaleFormulas, fresh.unavailableCell, fresh.columns[0].values], [false, undefined, ['10', '20', '30']]);
  if (cached.sheets[0].store.apply([[1, 3, '50']])) cached.changed();
  for (const read of [tutorData(cached, 0, selectA2toA4), tutorData(cached, 0, {}, {columns: [0], firstRow: 2}), tutorData(cached, 0, wholeColumn)])
    assert.deepEqual([read.hasStaleFormulas, read.unavailableCell], [true, 'A4']);

  // Controls: a deliberately shorter explicit range, a saved empty text result and a blank cell are read as before.
  const shorter = tutorData(missing, 0, {}, {columns: [0], firstRow: 2, lastRow: 3});
  assert.deepEqual([shorter.hasStaleFormulas, shorter.columns[0].values], [false, ['10', '20']]);
  const savedEmpty = book([...head, {col: 0, row: 3, text: '', kind: 'blank', formula: 'IF(B4>9,"",B4)', savedEmpty: true}]);
  for (const read of [tutorData(savedEmpty, 0, {}, {columns: [0], firstRow: 2}), tutorData(savedEmpty, 0, wholeColumn)])
    assert.deepEqual([read.hasStaleFormulas, read.unavailableCell, read.lastRow, read.columns[0].values], [false, undefined, 3, ['10', '20']]);
  const blank = tutorData(book(head), 0, wholeColumn);
  assert.deepEqual([blank.hasStaleFormulas, blank.columns[0].values], [false, ['10', '20']]);
});

test('A3 headings: an unavailable heading cannot clear its column for sharing', () => {
  // Codex's case: headings on; A1 = B1 with the saved result OldHeading; B1 then changed to NewHeading; A2:A4 hold 10, 20, 30.
  const values = [{col: 0, row: 1, text: '10', kind: 'number'}, {col: 0, row: 2, text: '20', kind: 'number'}, {col: 0, row: 3, text: '30', kind: 'number'}];
  // "First row has column names" on, as the person sets it.
  const withHeading = (a1, b1 = 'OldHeading') => {
    const cells = [a1, {col: 1, row: 0, text: b1, kind: 'text'}, ...values], workbook = new WorkbookStore();
    workbook.load({id: 'h', name: 'ai.xlsx', formulaCount: cells.filter(c => c.formula).length, sheets: [{name: 'S', rows: 5, columns: 2, headerRow: true, cells}]});
    return workbook;
  };
  const stale = withHeading({col: 0, row: 0, text: 'OldHeading', kind: 'text', formula: 'B1'}), store = stale.sheets[0].store;
  assert.equal(store.headerRow, true);
  if (store.apply([[1, 0, 'NewHeading']])) stale.changed();
  assert.equal(store.formulaUnavailable(0, 0), true);
  for (const read of [tutorData, worksheetAIData]) {
    assert.throws(() => read(stale, 0, selectA2toA4), /heading formula in A1 has no verified result/);
    assert.throws(() => read(stale, 0, {}, {columns: [0], firstRow: 1, lastRow: 4}), /heading formula in A1 has no verified result/);
  }
  const info = tutorInfo(stale, 0, selectA2toA4).sheets[0];
  assert.deepEqual(info.columns.map(c => c.title), ['[Withheld: heading formula unavailable]', 'NewHeading']);
  assert.deepEqual(info.columns.map(c => c.withheld), [true, false]);
  assert.ok(!JSON.stringify(info).includes('OldHeading'));
  // The heading receipt lists only headings that travelled: B1's, not A1's.
  assert.deepEqual(headingCells(stale, 0, [0, 1]), [1]);
  // A formerly identifying heading stays protected while its replacement cannot be verified.
  const named = withHeading({col: 0, row: 0, text: 'Patient name', kind: 'text', formula: 'B1'}, 'Patient name');
  if (named.sheets[0].store.apply([[1, 0, 'Score']])) named.changed();
  assert.throws(() => tutorData(named, 0, selectA2toA4), /heading formula in A1 has no verified result/);
  const verified = withHeading({col: 0, row: 0, text: 'Patient name', kind: 'text', formula: 'B1'}, 'Patient name');
  assert.throws(() => tutorData(verified, 0, selectA2toA4), /may identify a person/);
  assert.equal(tutorInfo(named, 0, {}).sheets[0].columns[0].withheld, true);

  // Controls: a valid saved heading result, a saved empty result, no heading, and an out-of-date formula in another column.
  const valid = withHeading({col: 0, row: 0, text: 'OldHeading', kind: 'text', formula: 'B1'});
  assert.deepEqual([tutorData(valid, 0, selectA2toA4).columns[0].title, headingCells(valid, 0, [0])], ['OldHeading', [0]]);
  const savedEmpty = withHeading({col: 0, row: 0, text: '', kind: 'blank', formula: 'B1', savedEmpty: true}, '');
  assert.equal(savedEmpty.sheets[0].store.formulaUnavailable(0, 0), false);
  assert.equal(tutorData(savedEmpty, 0, selectA2toA4).columns[0].title, 'Column A');
  const untitled = withHeading({col: 0, row: 0, text: '', kind: 'blank'}, 'Other');
  assert.equal(tutorData(untitled, 0, selectA2toA4).columns[0].title, 'Column A');
  const unrelated = withHeading({col: 0, row: 0, text: 'Score', kind: 'text'}, 'Other');
  unrelated.load({id: 'y', name: 'ai.xlsx', formulaCount: 1, sheets: [{name: 'S', rows: 6, columns: 3, headerRow: true, cells: [{col: 0, row: 0, text: 'Score', kind: 'text'}, ...values,
    {col: 2, row: 0, text: 'Total', kind: 'text'}, {col: 2, row: 5, text: '60', kind: 'number', formula: 'SUM(A2:A4)'}]}]});
  if (unrelated.sheets[0].store.apply([[0, 4, '40']])) unrelated.changed();
  const outside = tutorData(unrelated, 0, selectA2toA4);
  assert.deepEqual([outside.hasStaleFormulas, outside.columns[0].title, outside.columns[0].values], [false, 'Score', ['10', '20', '30']]);
  // With headings off, row 1 is data: an out-of-date result there is refused as a value, not used as a title.
  const off = withHeading({col: 0, row: 0, text: 'OldHeading', kind: 'text', formula: 'B1'});
  off.sheets[0].store.headerRow = false;
  if (off.sheets[0].store.apply([[1, 0, 'NewHeading']])) off.changed();
  const asData = tutorData(off, 0, {}, {columns: [0], firstRow: 1, lastRow: 4});
  assert.deepEqual([asData.hasStaleFormulas, asData.unavailableCell, asData.columns[0].title], [true, 'A1', 'Column A']);
});

test('A3 headings: a whole-column snapshot reaches a missing result at the end of the column', () => {
  // Codex's case: A1 Value, A2 = 10, A3 = 20, A4 = A2+A3 with no saved result, nothing else in row 4 or later.
  const workbook = book([{col: 0, row: 0, text: 'Value', kind: 'text'}, {col: 0, row: 1, text: '10', kind: 'number'},
    {col: 0, row: 2, text: '20', kind: 'number'}, {col: 0, row: 3, text: '', kind: 'blank', formula: 'A2+A3'}]);
  const area = copilotSelection(workbook, 0, {columns: [0]});
  assert.deepEqual([area.firstRow, area.lastRow], [1, 4]);
  const read = tutorData(workbook, 0, {}, {columns: area.columns, firstRow: area.firstRow, lastRow: area.lastRow});
  assert.deepEqual([read.hasStaleFormulas, read.unavailableCell], [true, 'A4']);
  assert.equal(tutorInfo(workbook, 0, {}).sheets[0].lastDataRow, 4);
  // A column holding only a missing result is listed, so a read of every column reaches it too.
  const only = book([{col: 0, row: 0, text: 'Value', kind: 'text'}, {col: 0, row: 1, text: '10', kind: 'number'}, {col: 1, row: 2, text: '', kind: 'blank', formula: 'A2*2'}]);
  assert.deepEqual(tutorInfo(only, 0, {}).sheets[0].columns.map(c => c.index), [0, 1]);
  assert.equal(tutorData(only, 0, {}).hasStaleFormulas, true);
  // An explicit A2:A3 stays allowed; the 4,000-cell guard counts the rows the whole column reaches.
  const explicit = tutorData(workbook, 0, {}, {columns: [0], firstRow: 2, lastRow: 3});
  assert.deepEqual([explicit.hasStaleFormulas, explicit.columns[0].values], [false, ['10', '20']]);
  const tall = new WorkbookStore();
  tall.load({id: 't', name: 't.xlsx', formulaCount: 1, sheets: [{name: 'S', rows: 5000, columns: 1, cells: [{col: 0, row: 0, text: 'Value', kind: 'text'},
    {col: 0, row: 1, text: '1', kind: 'number'}, {col: 0, row: 4500, text: '', kind: 'blank', formula: 'A2*2'}]}]});
  assert.deepEqual(copilotSelection(tall, 0, {columns: [0]}), {blocked: 'cells'});
});
