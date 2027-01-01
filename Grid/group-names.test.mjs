// What an analysis that takes a cell as the name of a group is told of numbers whose cells show them otherwise than they are held: which
// cells only hold a text that reads as a number. The engine names the groups (FullEngine/HostParameters.cs Named, Tests/test_group_identifier.py).
import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {analysisMetadata, columnValues, readRevision} from './analysis-source.mjs';
import {worksheetInput, worksheetInputFrom} from './operation-data.mjs';

const make = (codes, options = {}) => {
  const w = new WorkbookStore();
  w.load({name: 'Study.xlsx', sheets: [{name: 'Data', columns: 2, rows: 12, headerRow: true, ...options, cells: [['Code', 'text', 0, 0], ['Score', 'text', 1, 0],
    ...codes.map(([text, kind], i) => [text, kind, 0, i + 1]), ...codes.map((_, i) => [String(i + 1), 'number', 1, i + 1])].map(([text, kind, col, row]) => ({col, row, text, kind}))}]});
  return w;
};
const WORKED_OUT = [['2.9999999999999996', 'number'], ['3', 'number'], ['01', 'text'], ['1', 'number'], ['a', 'text'], [' 2.50 ', 'text']];
test('a column of numbers as they are typed is read as before', () => {
  const {columns} = columnValues(make([['1.5', 'number'], ['01', 'text'], ['123456789012345', 'number'], ['0.00001', 'number']]), 0, {columns: [0, 1], first: 2, last: 5});
  assert.ok(columns.every(c => !('textRows' in c)));
});
test('a column with a worked-out number, or one typed with zeros at its end, tells the texts that read as a number', () => {
  const read = columnValues(make(WORKED_OUT), 0, {columns: [0, 1], first: 2, last: 7}).columns;
  assert.deepEqual(read[0].values, WORKED_OUT.map(([text]) => text), 'every digit goes to the analysis');
  assert.deepEqual([read[0].textRows, 'textRows' in read[1]], [[2, 5], false]);
  assert.deepEqual(columnValues(make([['1.50', 'number'], ['1.5', 'number']]), 0, {columns: [0], first: 2, last: 3}).columns[0].textRows, []);
});
test('they go to the engine with a selection, with separate ranges and with groups by identifier', () => {
  const w = make(WORKED_OUT), source = analysisMetadata(w, 0, {columns: [0, 1], range: null, revision: readRevision(w, w.sheets[0])});
  const send = (...given) => { const pending = worksheetInput(source, ...given); return worksheetInputFrom(pending, columnValues(w, 0, pending.request)); };
  assert.deepEqual(send([0], 2, 7).columns[0].textRows, [2, 5]);
  const grouped = send([], 2, 7, {mode: 'single', data: 1, identifiers: [0]});
  assert.deepEqual([grouped.groupIdentifiers[0].textRows, 'textRows' in grouped.columns[0]], [[2, 5], false]);
  const slices = columnValues(w, 0, {revision: readRevision(w, w.sheets[0]), slices: [{column: 0, firstRow: 4, lastRow: 7, heading: ''}, {column: 0, firstRow: 2, lastRow: 3, heading: ''}]}).columns;
  assert.deepEqual(slices.map(c => c.textRows), [undefined, []], 'each range by itself');
});
test('a filter can distinguish long text identifiers from numbers in the visible rows', () => {
  const code = '2.9999999999999996', id = '0000000000000001.1';
  const w = make([[code, 'text'], [id, 'text'], [code, 'number'], [id, 'text']], {hiddenSpans: [{columns: false, first: 2, last: 2}]});
  const source = analysisMetadata(w, 0, {columns: [0, 1], range: null, revision: readRevision(w, w.sheets[0])});
  const pending = worksheetInput(source, [1, 0], 2, 5);
  const {columns} = worksheetInputFrom(pending, columnValues(w, 0, pending.request));
  assert.deepEqual(columns[0].values, ['1', '3', '4']);
  assert.deepEqual(columns[1].values, [code, code, id]);
  assert.deepEqual(columns[1].textRows, [0, 2]);
  assert.equal('textRows' in columnValues(w, 0, {columns: [0], first: 2, last: 2}).columns[0], false);
});
