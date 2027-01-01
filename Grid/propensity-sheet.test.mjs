import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {answered, propensitySheet, selectedColumns, propensityColumns} from './propensity-sheet.mjs';
import {dateSerial, durationDays} from './serial.mjs';
import {dataSelection, noteSelection} from './worksheet-selection-policy.mjs';
import {CompactSelection} from '@glideapps/glide-data-grid';

const cell = (col, row, text, kind = 'text', more = {}) => ({col, row, text, kind, ...more});
// The worksheet of Windows' TabChecks: a group, a score, an age with an asterisk, a column without a heading and a flag.
function cells() {
  const list = [cell(0, 0, 'Group'), cell(1, 0, ' Score '), cell(2, 0, 'Age'), cell(4, 0, 'Smoker')];
  for (let r = 1; r <= 12; r++) list.push(cell(0, r, r % 2 ? 'control' : 'treated'), cell(1, r, String(10.5 + r), 'number'),
    cell(2, r, r === 3 ? '*' : String(30 + r), r === 3 ? 'text' : 'number'), cell(3, r, 'no heading'), cell(4, r, r % 3 ? 'false' : 'TRUE', 'boolean'));
  return list;
}
function book(sheet = {}, workbook = {}) {
  const result = new WorkbookStore();
  result.load({name: 'Study.xlsx', sheets: [{name: 'Data', rows: 13, columns: 5, headerRow: true, cells: cells(), ...sheet},
    {name: 'Second', rows: 2, columns: 1, headerRow: true, cells: [cell(0, 0, 'Visit'), cell(0, 1, '1', 'number')]},
    {name: 'Private', rows: 2, columns: 1, headerRow: true, hidden: true, cells: [cell(0, 0, 'PRIVATE')]}], ...workbook});
  return result;
}
const at = {sheet: 'Data', book: 'Study.xlsx'};
const read = (w, request = {}) => { const given = propensitySheet(w, {...at, ...request}); return given.text ? JSON.parse(given.text) : given; };
const refusal = action => { try { action(); return null; } catch (error) { return error.message; } };
const pick = (range, stack = []) => ({columns: CompactSelection.empty(), rows: CompactSelection.empty(),
  current: {cell: [range.x, range.y], range: {width: 1, height: 1, ...range}, rangeStack: stack.map(area => ({width: 1, height: 1, ...area}))}});
const whole = (columns, rows = []) => ({columns: columns.reduce((all, c) => all.add(c), CompactSelection.empty()),
  rows: rows.reduce((all, r) => all.add(r), CompactSelection.empty())});

test('the visible columns with a heading in row 1 are given, every row in its place', () => {
  const sheet = read(book());
  assert.deepEqual([sheet.type, sheet.sheet, sheet.book], ['sheet', 'Data', 'Study.xlsx']);
  assert.deepEqual(sheet.columns.map(c => c.letter + ' ' + c.name), ['A Group', 'B Score', 'C Age', 'E Smoker']);
  const [group, score, age, smoker] = sheet.columns.map(c => c.values);
  assert.equal(group.length, 12);
  assert.deepEqual([group[0], score[11], age[2], smoker[2], smoker[0]], ['control', 22.5, '*', 'TRUE', 'FALSE']);
});
test('row 1 holds the headings whatever the worksheet option says, and a blank cell stays in its row', () => {
  const w = book({headerRow: false, rows: 4, columns: 2, cells: [cell(0, 0, '2019', 'number'), cell(1, 0, 'Dose'), cell(1, 1, '5', 'number'), cell(0, 3, 'x')]});
  assert.deepEqual(read(w).columns, [{letter: 'A', name: '2019', values: [null, null, 'x']}, {letter: 'B', name: 'Dose', values: [5, null, null]}]);
});
test('the host is given a refusal to show, and any other failure as one', () => {
  assert.deepEqual(answered(() => propensitySheet(book(), {...at, sheet: 'Private'})), {refused: 'The source worksheet must be visible.'});
  assert.throws(() => answered(() => propensitySheet(null, at)), TypeError);
});
test('dates and durations are the serial numbers of the file, in its own date system', () => {
  assert.equal(dateSerial('2024-02-29'), 45351);
  assert.equal(dateSerial('2024-02-29 18:00:00'), 45351.75);
  assert.equal(dateSerial('2024-02-29T06:30:00.250'), 45351 + (6.5 * 3600 + 0.25) / 86400);
  assert.equal(dateSerial('1900-03-01'), 61);
  assert.equal(dateSerial('1900-02-29'), 60);
  assert.equal(dateSerial('1900-02-28'), 59);
  assert.equal(dateSerial('1900-01-01'), 1);
  assert.equal(dateSerial('1904-01-01', true), 0);
  assert.equal(dateSerial('1900-01-03 12:30:00'), 84.5 / 24);
  assert.equal(durationDays('3.12:30:00'), 84.5 / 24);
  assert.equal(durationDays('3.42:30:00'), null);
  assert.equal(dateSerial('2024-02-29', true), 45351 - 1462);
  for (const text of ['1899-12-31', '1850-06-01', '2023-02-29', '2024-13-01', '2024-01-01 24:00', 'soon']) assert.equal(dateSerial(text), null, text);
  assert.equal(durationDays('14:30:00'), 14.5 / 24);
  assert.equal(durationDays('-1.06:00:00'), -1.25);
  assert.equal(durationDays('26:00:00'), 26 / 24);
  const dated = [cell(0, 0, 'Seen'), cell(0, 1, '2024-02-29', 'datetime'), cell(0, 2, '1850-06-01', 'datetime'), cell(0, 3, '06:00:00', 'timespan')];
  assert.deepEqual(read(book({cells: dated})).columns[0].values, [45351, '1850-06-01', 0.25]);
  assert.deepEqual(read(book({cells: dated, date1904: true})).columns[0].values, [43889, '1850-06-01', 0.25]);
});
test('what is refused, each with what to do', () => {
  const range = (count, more) => book({cells: [...cells(), ...more], rows: count});
  assert.equal(refusal(() => read(book({cells: [...cells().filter(c => c.col !== 1 || c.row !== 2), cell(1, 2, '#DIV/0!', 'error')]}))), 'Check the value in B3 before starting the analysis.');
  assert.equal(refusal(() => read(book({hiddenSpans: [{columns: false, first: 5, last: 7}]}))),
    'Row 6 is hidden. Clear filters and unhide rows or copy the intended cohort to a separate worksheet.');
  assert.equal(refusal(() => read(range(50002, [cell(0, 50001, 'control')]))), 'Choose a worksheet with up to 50,000 data rows. No rows were sampled.');
  const wide = extra => range(50001, [cell(0, 50000, 'control'), ...extra.map(c => cell(c, 0, 'Extra ' + c))]);
  assert.equal(read(wide([5, 6, 7, 8, 9, 10])).columns.length, 10);
  assert.equal(refusal(() => read(wide([5, 6, 7, 8, 9, 10, 11]))),
    'Choose a smaller worksheet with up to 500,000 data cells under visible headings. No rows were sampled.');
  assert.equal(refusal(() => read(book({cells: [...cells(), cell(0, 13, 'x'.repeat(2_000_001))]}))), 'Choose a worksheet with less text. No values were truncated.');
  assert.equal(refusal(() => read(book(), {sheet: 'Private'})), 'The source worksheet must be visible.');
  assert.equal(refusal(() => read(book(), {sheet: 'Gone'})), 'The source worksheet is no longer in this workbook. Close this analysis and choose the new worksheet.');
  for (const none of [[], [cell(0, 0, 'Group')], [cell(0, 1, '4', 'number')]]) assert.match(refusal(() => read(book({cells: none}))),
    /^Use column headings in row 1 with one observation per row below\. For a worked example, open Help → Example workbook and choose Regression\.$/);
});
test('a hidden row below the data, a hidden column and the rows of a hidden column are left out without a word', () => {
  const w = book({hiddenSpans: [{columns: false, first: 13, last: 1048575}, {columns: true, first: 1, last: 1}],
    cells: [...cells().filter(c => c.col !== 1 || c.row !== 2), cell(1, 2, '#N/A', 'error')]});
  assert.deepEqual(read(w).columns.map(c => c.letter), ['A', 'C', 'E']);
  // The file's column B moves along when a column is put in before it, and the new column is not hidden.
  w.sheets[0].store.apply([[0, 0, 'New']], 13, 6, [{col: 0, count: 1}]);
  assert.deepEqual(read(w).columns.map(c => c.letter + ' ' + c.name), ['A New', 'B Group', 'D Age', 'F Smoker']);
});
test('a formula is read from its saved result, and refused once the result is missing or may be out of date', () => {
  const formula = (text, more = {}) => book({cells: [...cells().filter(c => c.col !== 1 || c.row !== 2), cell(1, 2, text, text ? 'number' : 'blank', {formula: 'A1+1', ...more})]});
  const words = 'Recalculate and save this workbook in Excel, then reopen it before analysing formula cells.';
  assert.equal(read(formula('7')).columns[1].values[1], 7);
  assert.equal(read(formula('', {savedEmpty: true})).columns[1].values[1], null);
  assert.equal(refusal(() => read(formula(''))), words);
  const w = formula('7');
  w.sheets[1].store.paste(0, 1, '2');
  w.changed();
  assert.equal(refusal(() => read(w)), words);
  // One in the row below the last value is not mistaken for the end of the data.
  assert.equal(refusal(() => read(book({cells: [...cells(), cell(1, 13, '', 'blank', {formula: 'B13+1'})]}))), words);
});
test('the same worksheet is not read again, and an edit anywhere in the workbook asks for a new comparison', () => {
  const w = book(), first = propensitySheet(w, at);
  assert.deepEqual(propensitySheet(w, {...at, known: first.stamp}), {stamp: first.stamp});
  w.sheets[1].store.paste(0, 1, '2'); w.changed();
  const second = propensitySheet(w, {...at, known: first.stamp});
  assert.notEqual(second.stamp, first.stamp);
  assert.equal(second.text, first.text);
  w.sheets[0].store.paste(0, 1, 'treated'); w.changed();
  assert.notEqual(propensitySheet(w, {...at, known: second.stamp}).text, first.text);
  assert.notEqual(propensitySheet(w, {...at, book: 'Renamed.xlsx'}).text, first.text);
});
test('the selection names columns: cells, headings, several areas, and never the cell the cursor left', () => {
  const w = book(), named = (selection, more = {}, index = 0) => selectedColumns(w, index, selection, {...at, ...more});
  assert.deepEqual(named(pick({x: 1, y: 4, width: 2, height: 3})), ['B', 'C']);
  assert.deepEqual(named(whole([4, 0])), ['A', 'E']);
  assert.deepEqual(named(pick({x: 4, y: 1}, [{x: 1, y: 1}])), ['B', 'E']);
  const cursor = pick({x: 0, y: 0}), added = pick({x: 1, y: 2, width: 2, height: 2}, [{x: 0, y: 0}]);
  noteSelection(whole([]), cursor); noteSelection(cursor, added);
  assert.deepEqual(named(dataSelection(added)), ['B', 'C']);
  const again = pick({x: 4, y: 1}, [{x: 1, y: 2, width: 2, height: 2}]);
  assert.deepEqual(named(dataSelection(again)), ['B', 'C', 'E']);
  assert.equal(refusal(() => named(whole([]))), 'Select a heading or cells in the worksheet columns you want to use.');
  assert.equal(refusal(() => named(pick({x: 3, y: 2}))), 'Select a visible worksheet column with a heading in row 1.');
  assert.equal(refusal(() => named(pick({x: 2, y: 0, width: 3, height: 1}))),
    'Column D is hidden or has no heading in row 1. No columns were added. Select only visible columns with headings.');
  assert.match(refusal(() => named(whole([], [4]))), /^Column D is hidden or has no heading in row 1\./);
  assert.equal(refusal(() => named(pick({x: 0, y: 2}), {}, 1)), 'Select columns on Data in Study.xlsx, then return to this tab.');
  assert.deepEqual(named(pick({x: 2, y: 2}), {multiple: false}), ['C']);
  assert.equal(refusal(() => named(whole([0, 1]), {multiple: false})), 'Select just one visible column with a heading in row 1.');
});
test('the columns of a record come back whole, and not while any of it is hidden', () => {
  const w = book({hiddenSpans: [{columns: false, first: 9, last: 9}, {columns: true, first: 2, last: 2}]});
  const {columns} = propensityColumns(w, {sheet: 'Data', columns: [2, 4, 9], end: 9});
  assert.deepEqual(columns.map(c => [c.heading, c.values.length, c.values[0]]), [['Score', 8, 11.5], ['', 8, 'no heading'], ['', 8, null]]);
  assert.match(refusal(() => propensityColumns(w, {sheet: 'Data', columns: [1], end: 10})), /^Row 10 is hidden\./);
  assert.equal(refusal(() => propensityColumns(w, {sheet: 'Data', columns: [3], end: 9})), 'Column C is hidden.');
  for (const end of [1, 50002, 2.5]) assert.ok(refusal(() => propensityColumns(w, {sheet: 'Data', columns: [1], end})));
});
test('numeric propensity data keep the exact number underneath a date or time', () => {
  const date = 46000 + 2 ** -24, time = 2 ** -24;
  const data = [cell(0, 0, 'Visit'), cell(0, 1, '2025-12-09 00:00:00.005', 'datetime', {number: date}),
    cell(0, 2, '00:00:00.0050000', 'timespan', {number: time})];
  assert.deepEqual(read(book({cells: data})).columns[0].values, [date, time]);
});
