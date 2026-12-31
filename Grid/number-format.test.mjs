// The text of a number in a cell of the General format, against what Excel for Windows 16.0.20625 and Excel for Mac 16.118.1 show in columns of
// 5, 8, 12 and 20 characters (the same in both) and in the default column of Excel for Mac, which has room for 10.
import test from 'node:test';
import assert from 'node:assert/strict';
import {displayText, generalText, shownAsGeneral} from './number-format.mjs';
import {appearanceAction, cellSide, columnPixels, shownNumber, widthInCharacters} from './worksheet-appearance.mjs';
import {worksheetView} from './worksheet-view.mjs';
import {replaceAction} from './worksheet-edits.mjs';
import {WorkbookStore} from './workbook.mjs';
import {findCell} from './find.mjs';

const VALUES = {'0.1+0.2': 0.1 + 0.2, '1/3': 1 / 3, '2/3': 2 / 3, '100/3': 100 / 3, '1000000/3': 1000000 / 3, '-1/3': -1 / 3, '0.0001/3': 0.0001 / 3, '0.00001/3': 0.00001 / 3, '4.35*100': 4.35 * 100};
const WIDTHS = [5, 8, 10, 12, 20], SHOWN = [
  ['1.2000000000000002','1.2','1.2','1.2','1.2','1.2'],
  ['0.1+0.2','0.3','0.3','0.3','0.3','0.3'],
  ['1/3','0.333','0.333333','0.33333333','0.333333333','0.333333333'],
  ['2/3','0.667','0.666667','0.66666667','0.666666667','0.666666667'],
  ['100/3','33.33','33.33333','33.3333333','33.33333333','33.33333333'],
  ['1000000/3','3E+05','333333.3','333333.333','333333.3333','333333.3333'],
  ['-1/3','-0.33','-0.33333','-0.3333333','-0.333333333','-0.333333333'],
  ['12345.678912345','12346','12345.68','12345.6789','12345.67891','12345.67891'],
  ['123456789.12345','1E+08','1.23E+08','123456789','123456789.1','123456789.1'],
  ['1234567890.5','1E+09','1.23E+09','1234567891','1234567891','1234567891'],
  ['12345678901','1E+10','1.23E+10','1.2346E+10','12345678901','12345678901'],
  ['123456789012','1E+11','1.23E+11','1.2346E+11','1.23457E+11','1.23457E+11'],
  ['-12345678901','#####','-1.2E+10','-1.235E+10','-12345678901','-12345678901'],
  ['0.0001/3','3E-05','3.33E-05','3.3333E-05','3.33333E-05','3.33333E-05'],
  ['0.00001/3','3E-06','3.33E-06','3.3333E-06','3.33333E-06','3.33333E-06'],
  ['1E-9','1E-09','1E-09','1E-09','0.000000001','0.000000001'],
  ['1.5E-10','2E-10','1.5E-10','1.5E-10','1.5E-10','1.5E-10'],
  ['1E+20','1E+20','1E+20','1E+20','1E+20','1E+20'],
  ['1.23456789E+15','1E+15','1.23E+15','1.2346E+15','1.23457E+15','1.23457E+15'],
  ['99999999999.5','1E+11','1E+11','1E+11','1E+11','1E+11'],
  ['0.99999999999','1','1','1','1','1'],
  ['4.35*100','435','435','435','435','435'],
];
test('a number in the General format is shown as in Excel, whatever the width of its column', () => {
  for (const [typed, ...texts] of SHOWN) texts.forEach((text, i) =>
    assert.equal(generalText(VALUES[typed] ?? Number(typed), WIDTHS[i]) ?? '#'.repeat(WIDTHS[i]), text, typed + ' in ' + WIDTHS[i] + ' characters'));
  assert.deepEqual([0, -0, 1, -1, 0.5].map(x => generalText(x, 1)), ['0', '0', '1', undefined, '1']);
});
test('a worksheet shows numbers so, and keeps every digit of them', () => {
  // 5.3-4.1, 0.3/0.1 and 1.1*3 as a worksheet holds them
  assert.deepEqual(['1.2000000000000002', '2.9999999999999996', '3.3000000000000003', '1.50', '1e3', '12345678901234567'].map(text => displayText(text, 'number')), ['1.2', '3', '3.3', '1.5', '1000', '1.23457E+16']);
  assert.deepEqual([['0.05', 'text'], ['1.2000000000000002', 'text'], ['', 'number'], ['TRUE', 'boolean']].map(([text, kind]) => displayText(text, kind)), ['0.05', '1.2000000000000002', '', 'TRUE']);
  // A format of its own decides; one that is not understood here, or that is for text, shows the number as General does.
  assert.deepEqual(['0.00', '0.0000000000', '[>1]0.0;0', '@', 'General'].map(format => displayText('1.2000000000000002', 'number', format)), ['1.20', '1.2000000000', '1.2', '1.2', '1.2']);
  assert.deepEqual([undefined, 'General', '@', '0', '0.0%'].map(shownAsGeneral), [true, true, true, false, false]);
});
test('a number is never cut off by its column: it is rounded to fit, and # stands where it cannot be shown', () => {
  const measure = text => 8 * text.length, shown = (number, width, format, mark) => shownNumber(number, displayText(String(number), 'number', format), format, columnPixels(width), 13, measure, mark);
  assert.deepEqual([undefined, 12, 10, 8, 6, 4].map(width => shown(1 / 3, width)), ['0.333333333', '0.333333333', '0.3333333', '0.33333', '0.333', '0.3']);
  assert.deepEqual([shown(123456, 8), shown(12345678, 8), shown(123456, 4)], ['123456', '1.2E+07', '###']);
  assert.deepEqual([shown(1234.5, 8, '#,##0.00'), shown(12.345, 8, '#,##0.00')], ['#######', '12.35']);                     // decimals that a format asks for are not left out
  assert.deepEqual([shown(2 / 3, 8, undefined, '≈ '), shown(-123456789, 5, undefined, '≈ ')], ['≈ 0.667', '####']);
});
test('what has room in a column of Excel has room here: a digit of the worksheet font is 8 pixels wide, one of Excel 7', () => {
  // Widths of the digits, the point and the comma in the system font of 13 pixels, and the width that Excel saves for a column it fitted to a number.
  const wide = {0: 8.11, 1: 5.95, 2: 7.77, 3: 8.07, 4: 8.29, 5: 7.96, 6: 8.2, 7: 7.33, 8: 8.23, 9: 8.2, '.': 3.78, ',': 3.78, '-': 6.06, '%': 11.95};
  const measure = text => [...text].reduce((sum, c) => sum + (wide[c] ?? 8.11), 0), fitted = text => [...text].reduce((sum, c) => sum + (/\d/.test(c) ? 1 : c === '%' ? 1.5 : 0.5), 0) + 5 / 7;
  for (const [number, format, text] of [[1234.5, '#,##0.00', '1,234.50'], [88888.88, '#,##0.00', '88,888.88'], [1e6, '#,##0.00', '1,000,000.00'], [123456789012, '0', '123456789012'], [888888888888, '0', '888888888888'],
    [-0.5, '0.00', '-0.50'], [12.5, '0.00%', '1250.00%'], [8, '0', '8'], [888888888888888, '#,##0', '888,888,888,888,888']])
    assert.equal(shownNumber(number, displayText(String(number), 'number', format), format, columnPixels(fitted(text)), 13, measure), text);
  assert.deepEqual([24, 90, 150, 160, 178, 900].map(cellSide), [4, 4, 4, 5, 8, 8]);
  for (const width of [3, 8.43, 9.140625, 20, 64.5]) assert.equal(widthInCharacters(columnPixels(width)), Math.round((columnPixels(width) - 5) / 8 * 256) / 256);
});
test('a cell is found, filtered and replaced by what it shows as well as by its text', async () => {
  const COLUMNS = [['Dose', '1.2000000000000002', '2.9999999999999996', '0.065', '3', 'x3', '1/3'], ['Seen', '2026-12-31', '0.3333333333333333', '1234.5', '12', '7', '1767182400123456']];
  const formats = [{col: 0, row: 3, numberFormat: '0.0%'}, {col: 1, row: 3, numberFormat: '#,##0.00'}], book = new WorkbookStore();
  book.load({name: 'A', sheets: [{name: 'A', columns: 2, rows: 7, headerRow: true, styles: formats, cells: COLUMNS.flatMap((texts, col) => texts.map((text, row) =>
    ({col, row, text, ...(/^\d+-/.test(text) ? {kind: 'datetime', number: 46387} : {kind: row && Number.isFinite(Number(text)) ? 'number' : 'text'})})))}]});
  const {store} = book.sheets[0], one = {current: {cell: [0, 0], range: {x: 0, y: 0, width: 1, height: 1}, rangeStack: []}, columns: [], rows: []};
  const found = query => {
    const cells = [];
    for (let cell = findCell(store, query); cell && !cells.includes(String(cell)); cell = findCell(store, query, cell)) cells.push(String(cell));
    return cells.sort().join(' ');
  };
  assert.deepEqual(['1.2', '6.5%', '0.065', '1,234.50', '0.333333333', '1.2000000000000002', '2026-12-31', '123456', '1767182400123456'].map(found), ['0,1', '0,3', '0,3', '1,3', '1,2', '0,1', '1,1', '1,6', '1,6']);
  assert.equal(found('3'), '0,2 0,4 0,5 0,6 1,1 1,2 1,3 1,6');
  assert.equal(found('9'), '');                                                                                             // 2.9999999999999996 is 3
  for (const [mode, query, column, rows] of [['equals', '1.2', 0, [1]], ['equals', '3', 0, [2, 4]], ['contains', '3', 0, [2, 4, 5, 6]], ['equals', '6.5%', 0, [3]], ['equals', '1,234.50', 1, [3]], ['equals', '0.3333333333333333', 1, [2]], ['contains', '6666', 0, []], ['contains', '0', 0, [3]]]) {
    await appearanceAction(book, 0, one, 'autoFilter', {mode, query, column, header: true});
    const {rows: shown} = worksheetView(store);
    assert.deepEqual([1, 2, 3, 4, 5, 6].filter(r => shown.rank(r) !== shown.rank(r + 1)), rows, `${mode} ${query}`);
    await appearanceAction(book, 0, one, 'autoFilter', {clear: true});
  }
  assert.equal(replaceAction(store, one, {query: '3', replacement: '4', all: true}).message, 'Replaced text in 8 visible cells.');
  assert.deepEqual([1, 2, 4, 5, 6].map(r => store.get(0, r)), ['1.2000000000000002', '4', '4', 'x4', '1/4']);                // no more figures than Excel has of a number
});
