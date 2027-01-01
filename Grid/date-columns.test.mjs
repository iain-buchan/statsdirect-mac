import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {analysisMetadata, columnValues, readRevision} from './analysis-source.mjs';
import {worksheetInput, worksheetInputFrom, worksheetRows, screenInput, sliceRequest} from './operation-data.mjs';
import {tutorData} from './tutor-data.mjs';
import {EntryTable} from './entry-table.mjs';

// A worksheet read from Excel, whose dates have their midnight, with two more dates typed below them.
const make = (options = {}) => {
  const w = new WorkbookStore();
  w.load({name: 'Study.xlsx', sheets: [{name: 'Data', columns: 3, rows: 12, headerRow: true, ...options, cells: [
    ['Visit', 'text', 0, 0], ['Clock', 'text', 1, 0], ['Score', 'text', 2, 0],
    ['2020-06-05 00:00:00', 'datetime', 0, 1], ['2020-06-08 00:00:00', 'datetime', 0, 2], ['2020-06-05 10:30:00', 'datetime', 0, 3],
    ['10:30:00', 'timespan', 1, 1], ['1.01:30:00', 'timespan', 1, 2], ['not known', 'text', 1, 3],
    ['7', 'number', 2, 1], ['8', 'number', 2, 2], ['9', 'number', 2, 3]
  ].map(([text, kind, col, row]) => ({col, row, text, kind}))}]});
  const store = w.sheets[0].store, before = globalThis.statsDirectRegion;
  globalThis.statsDirectRegion = {order: 'dmy', separator: '/', decimalComma: false, currency: '£'};
  store.type([[0, 4, '5/6/2020'], [0, 5, '43990'], [1, 4, '25:30'], [2, 4, '6%'], [2, 5, '5']]);
  globalThis.statsDirectRegion = before;
  w.changed();
  return {w, store};
};
test('a column of dates carries the number of each date, and one label for a day however it came', () => {
  const {w} = make(), {columns: [visit, clock, score]} = columnValues(w, 0, {columns: [0, 1, 2], first: 2, last: 7});
  assert.deepEqual(visit.values, ['2020-06-05', '2020-06-08', '2020-06-05 10:30:00', '2020-06-05', '43990', '']);
  assert.deepEqual(visit.serials, [43987, 43990, 43987.4375, 43987, null, null]);
  assert.deepEqual(clock.values, ['10:30:00', '25:30:00', 'not known', '25:30:00', '', '']);
  assert.deepEqual(clock.serials, [0.4375, 1.0625, null, 1.0625, null, null]);
  assert.equal('serials' in score, false);
  assert.deepEqual(score.values, ['7', '8', '9', '0.06', '5', '']);
  assert.deepEqual(columnValues(make({date1904: true}).w, 0, {columns: [0], first: 2, last: 3}).columns[0].serials, [43987 - 1462, 43990 - 1462]);
});
test('the numbers go to the engine with a whole range, with separate ranges and with groups by identifier', () => {
  const {w} = make(), source = analysisMetadata(w, 0, {columns: [0, 2], range: null, revision: readRevision(w, w.sheets[0])});
  const {first, last} = worksheetRows(source, [0, 2]), pending = worksheetInput(source, [0, 2], first, last);
  const whole = worksheetInputFrom(pending, columnValues(w, 0, pending.request)).columns;
  assert.deepEqual(whole[0].serials, [43987, 43990, 43987.4375, 43987, null]);
  assert.deepEqual(Object.keys(whole[1]), ['title', 'values']);
  const request = sliceRequest({...source, revision: readRevision(w, w.sheets[0])}, [{column: 0, firstRow: 1, lastRow: 3, heading: 'sheet'}, {column: 2, firstRow: 2, lastRow: 3, heading: 'sheet'}]);
  const slices = worksheetInputFrom({request, source: 'Study.xlsx / Data', workbook: 'Study.xlsx'}, columnValues(w, 0, request)).columns;
  assert.deepEqual(slices, [{title: 'Visit', values: ['2020-06-05', '2020-06-08'], serials: [43987, 43990]}, {title: 'Score', values: ['7', '8']}]);
  const range = (role, column, firstRow) => ({role, column, firstRow, lastRow: 4, heading: 'sheet', sheetIndex: 0, sheetName: 'Data', revision: readRevision(w, w.sheets[0])});
  const groupRanges = [range('data', 0, 2), range('id', 2, 2)];
  const grouped = worksheetInputFrom({request: {groupRanges}, layout: {identifiers: 1}, source: 'Study.xlsx', workbook: 'Study.xlsx'}, columnValues(w, 0, {groupRanges}));
  assert.deepEqual(grouped.columns[0].serials, [43987, 43990, 43987.4375]);
  assert.equal('serials' in grouped.groupIdentifiers[0], false);
});
test('a table of numbers is filled with the numbers of the dates', () => {
  const {w} = make(), source = analysisMetadata(w, 0, {columns: [], range: {x: 0, y: 1, width: 2, height: 2}});
  assert.deepEqual(screenInput(source, {screen: true, minColumns: 1, maxColumns: 3}).columns.map(c => c.values), [['43987', '43990'], ['0.4375', '1.0625']]);
});
test('an AI read has the same labels as the analysis', () => {
  const {w} = make(), read = tutorData(w, 0, {}, {columns: [0, 1], firstRow: 2, lastRow: 5});
  assert.deepEqual(read.columns.map(c => c.values), [['2020-06-05', '2020-06-08', '2020-06-05 10:30:00', '2020-06-05'], ['10:30:00', '25:30:00', 'not known', '25:30:00']]);
  assert.ok(read.columns.every(c => !('serials' in c)));
});
test('Date and Time Intervals gets what the worksheet shows in its table, and knows a workbook that counts from 1904', () => {
  const input = options => {
    const {w} = make(options), source = analysisMetadata(w, 0, {columns: [0], range: null, revision: readRevision(w, w.sheets[0])});
    const pending = worksheetInput(source, [0], ...(({first, last}) => [first, last])(worksheetRows(source, [0])));
    return worksheetInputFrom(pending, columnValues(w, 0, pending.request));
  };
  const table = (mode, data) => { const entry = new EntryTable({kind: 'grid', mode, maxColumns: 1}, null); entry.load(data); return entry.input().columns[0].values; };
  const usual = input(), old = input({date1904: true});
  assert.equal('date1904' in usual.columns[0], false);
  assert.equal(old.columns[0].date1904, true);
  assert.deepEqual(table('DateReplaceMissing', usual), ['2020-06-05', '2020-06-08', '2020-06-05 10:30:00', '2020-06-05', '43990']);
  assert.deepEqual(table('DateReplaceMissing', old).slice(3), ['2020-06-05', String(43990 + 1462)]);
  assert.deepEqual(table('NumericReplaceMissing', usual).slice(0, 2), ['43987', '43990']);
  assert.deepEqual(table('NumericReplaceMissing', old).slice(0, 2), [String(43987 - 1462), String(43990 - 1462)]);
  // Labels keep the dates, also when a form asks again after its worksheet was closed.
  for (const mode of ['Text', 'TextNoTitles', 'CategoryReplaceMissing', 'CategoryCombineAllColumns', 'GroupIdentifiers'])
    assert.deepEqual(table(mode, old), ['2020-06-05', '2020-06-08', '2020-06-05 10:30:00', '2020-06-05', '43990'], mode);
  const {w} = make({date1904: true}), revision = readRevision(w, w.sheets[0]);
  const request = sliceRequest({...analysisMetadata(w, 0, {columns: [0], range: null, revision}), revision}, [{column: 0, firstRow: 2, lastRow: 6, heading: 'sheet'}]);
  assert.equal(worksheetInputFrom({request, source: 'Study.xlsx', workbook: 'Study.xlsx'}, columnValues(w, 0, request)).columns[0].date1904, true);
});
test('numeric analyses keep distinct times even when their labels coincide to the millisecond', () => {
  const when = [46000 + 1e-9, 46000 + 4e-9], duration = [1e-9, 4e-9];
  for (const date1904 of [false, true]) {
    const w = new WorkbookStore(), days = when.map(n => date1904 ? n - 1462 : n);
    const cells = [{col: 0, row: 0, kind: 'text', text: 'Visit'}, {col: 1, row: 0, kind: 'text', text: 'Clock'}];
    for (let i = 0; i < days.length; i++) {
      cells.push({col: 0, row: i + 1, kind: 'datetime', text: '2025-12-09 00:00:00', number: days[i]});
      cells.push({col: 1, row: i + 1, kind: 'timespan', text: '00:00:00', number: duration[i]});
    }
    w.load({name: 'Study.xlsx', sheets: [{name: 'Data', columns: 2, rows: 3, headerRow: true, date1904, cells}]});
    const read = columnValues(w, 0, {columns: [0, 1], first: 2, last: 3});
    assert.deepEqual(read.columns.map(c => c.serials), [days, duration]);
    for (const c of read.columns) assert.equal(c.values[0], c.values[1]);
    const source = analysisMetadata(w, 0, {columns: [], range: {x: 0, y: 1, width: 2, height: 2}});
    assert.deepEqual(screenInput(source, {screen: true, minColumns: 1, maxColumns: 3}).columns.map(c => c.values.map(Number)), [days, duration]);
    const tutor = tutorData(w, 0, {}, {columns: [0,1], firstRow: 2, lastRow: 3});
    assert.deepEqual(tutor.columns.map(c => c.values), read.columns.map(c => c.values));
    assert.ok(tutor.columns.every(c => !('serials' in c)));
  }
});
