import { test } from 'node:test';
import assert from 'node:assert/strict';
import { WorkbookStore } from './workbook.mjs';
import { tutorData, worksheetAIData } from './tutor-data.mjs';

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
