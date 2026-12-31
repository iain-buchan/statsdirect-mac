// Search and Replace in place, from the page's read of the worksheet through the engine to the page's cells:
//   node Tests/search-in-place.mjs Tests/operation-driver FullEngine/publish/StatsDirectEngine.dylib
// Only the cells that match may change. StatsDirect for Mac up to 1.3.8 emptied every cell of the column outside the rows that were selected.
import assert from 'node:assert/strict';
import {cells, connect, put, rows, selected, workbook} from './page-engine.mjs';

const {run, end} = connect(...process.argv.slice(2));
const SCORE = ['Score', 5, -9, 7, 'n/a', null, -9, 12.3456789, 3, -9, 8], ANSWER = ['Answer', 'yes', 'no', 'Yes', null, 'no', '12', 'maybe', 'no', 'yes', 'no'];
// Column A has scores, B a formula on each of them, C words, among them the text 12.
const worksheet = options => workbook([SCORE, SCORE.map((value, row) => row ? {formula: `N(A${row + 1})*2`, value: (Number(value) || 0) * 2} : 'Double'), ANSWER], options);
async function search(book, areas, type, rule, expression, action, replacement, operation = 'SearchAndReplaceAdvanced') {
  const input = selected(book, areas), {frames} = await run(operation, {'search-type': type, 'search-rule': rule, 'search-expression': expression, action, 'replace-expression': replacement, data: input.data});
  return put(book, frames, input).message;
}
const before = "'Score' 5 -9 7 'n/a' . -9 12.3456789 3 -9 8 .", passed = what => console.log('PASS: ' + what);

let book = worksheet();
assert.equal(cells(book, 0), before);
await search(book, rows([0], 4, 8), 'numeric', 'lt', '0', 'replace-value', '99');
assert.equal(cells(book, 0), "'Score' 5 -9 7 'n/a' . 99 12.3456789 3 -9 8 .");
assert.equal(cells(book, 1, 3), "'Double' =N(A2)*2 =N(A3)*2");
book.sheets[0].store.undo(); assert.equal(cells(book, 0), before);
book = worksheet(); await search(book, rows([2], 3, 6), 'text', 'equal', 'no', 'replace-value', 'low', 'SearchAndReplace');
assert.equal(cells(book, 2), "'Answer' 'yes' 'low' 'Yes' . 'low' '12' 'maybe' 'no' 'yes' 'no' .");
passed('a search in a part of a column leaves the rest of it, in both forms of the command, and is undone in one step');

book = worksheet(); await search(book, rows([0], 2, 11), 'numeric', 'equal', '-9', 'replace-expression', 'X+100');
assert.equal(cells(book, 0), "'Score' 5 91 7 'n/a' . 91 12.3456789 3 91 8 .");
book = worksheet({hiddenSpans: [{columns: false, first: 6, last: 6}]}); await search(book, rows([0], 2, 11), 'numeric', 'lt', '0', 'replace-value', '0');
assert.equal(cells(book, 0), "'Score' 5 0 7 'n/a' . -9 12.3456789 3 0 8 .");
book = worksheet(); await search(book, rows([0], 2, 11), 'numeric', 'gt', '1000', 'replace-value', '0');
assert.equal(cells(book, 0), before);
passed('headings, words among the numbers, hidden rows and cells that do not match stay as they are');

book = worksheet(); await search(book, rows([1], 2, 11), 'numeric', 'match', 'X>12 AND X<20', 'replace-value', '1');
assert.equal(cells(book, 1, 11), "'Double' " + [2, 3, 4, 5, 6, 7, 8, 9, 10, 11].map(r => r === 4 || r === 11 ? '1' : `=N(A${r})*2`).join(' '));
passed('formulas whose results do not match stay formulas');

book = worksheet(); await search(book, rows([0], 2, 11), 'numeric', 'lt', '0', 'delete-cells');
assert.equal(cells(book, 0), "'Score' 5 7 'n/a' . 12.3456789 3 8 . . . .");
book = worksheet(); await search(book, rows([0], 3, 8), 'numeric', 'lt', '0', 'delete-cells');
assert.equal(cells(book, 0), "'Score' 5 7 'n/a' . 12.3456789 . . 3 -9 8 .");
book = worksheet(); await search(book, rows([0, 2], 2, 11), 'text', 'blank', undefined, 'delete-rows');
assert.deepEqual([cells(book, 0), cells(book, 2)], ["'Score' 5 -9 7 -9 12.3456789 3 -9 8 . . .", "'Answer' 'yes' 'no' 'Yes' '12' 'maybe' 'no' 'yes' 'no' . . ."]);
passed('deleted cells close up within the rows that were selected');

book = worksheet(); await search(book, rows([2], 2, 11), 'text', 'equal', 'no', 'replace-value', '2.5');
await search(book, rows([2], 2, 11), 'text', 'blank', undefined, 'replace-value', '"none"');
await search(book, rows([2], 2, 11), 'text', 'equal', 'maybe', 'replace-value', '');
assert.equal(cells(book, 2), "'Answer' 'yes' 2.5 'Yes' 'none' 2.5 '12' . 2.5 'yes' 2.5 .");
passed('words become numbers, blank cells words and words blank cells, and the text 12 stays a text');

book = worksheet(); await search(book, [{column: 0, firstRow: 7, lastRow: 11}, {column: 1, firstRow: 2, lastRow: 4}], 'numeric', 'lt', '0', 'replace-value', '1');
assert.deepEqual([cells(book, 0), cells(book, 1, 5)], ["'Score' 5 -9 7 'n/a' . 1 12.3456789 3 1 8 .", "'Double' =N(A2)*2 1 =N(A4)*2 =N(A5)*2"]);
book = worksheet({headerRow: false}); await search(book, rows([0], 1, 11), 'text', 'equal', 'Score', 'replace-value', 'Points');
assert.equal(cells(book, 0), before.replace('Score', 'Points'));
passed('separate ranges that start in different rows, and a worksheet without headings, are searched where they are');

const refused = async (book, areas, action, message) => {
  const all = () => book.sheets[0].store.cols.map((_, c) => cells(book, c)), was = all();
  await assert.rejects(search(book, areas, 'numeric', 'equal', '-9', action, '0'), error => { assert.equal(error.message, message); return true; });
  assert.deepEqual(all(), was);
};
book = workbook([['Score', 1, -9, 3], ['Amount', null, 10, 20], ['Site', 'a', 'b', 'c']]);
assert.equal(await search(book, rows([0, 1], 2, 4), 'numeric', 'equal', '-9', 'delete-rows'), 'Deleted 1 row and moved up the ones below in the selection');
assert.deepEqual([0, 1, 2].map(c => cells(book, c, 4)), ["'Score' 1 3 .", "'Amount' . 20 .", "'Site' 'a' 'b' 'c'"]);
const uneven = () => workbook([['Score', null, null, -9, 4, 5], ['Amount', 7, -9, 8, 9]]);
book = uneven(); await search(book, rows([0, 1], 2, 6), 'numeric', 'equal', '-9', 'delete-rows');
assert.deepEqual([0, 1].map(c => cells(book, c, 6)), ["'Score' . 4 5 . .", "'Amount' 7 9 . . ."]);
book = uneven(); await search(book, rows([0, 1], 2, 6), 'numeric', 'equal', '-9', 'delete-cells');
assert.deepEqual([0, 1].map(c => cells(book, c, 6)), ["'Score' . . 4 5 .", "'Amount' 7 8 9 . ."]);
const apart = [{column: 0, firstRow: 4, lastRow: 6}, {column: 1, firstRow: 2, lastRow: 5}];
book = uneven(); await search(book, apart, 'numeric', 'equal', '-9', 'delete-cells');
assert.deepEqual([0, 1].map(c => cells(book, c, 6)), ["'Score' . . 4 5 .", "'Amount' 7 8 9 . ."]);
passed('a deleted row goes out of every column that was selected, also where one starts or ends with a blank cell');

await refused(workbook([['A', -9, {formula: 'C2*2', value: 10}, 7], ['B', 1, 2, 3], ['C', 5]]), rows([0, 1], 2, 4), 'delete-rows',
  'Cells with formulas would have to move up, and this command can not move them. Select columns without formulas below the cells to delete, or replace the values with "" instead of deleting them.');
await refused(workbook([['A', 1, -9, 7], ['B', 1, 2, 3]], {mergedRegions: [{firstColumn: 0, lastColumn: 1, firstRow: 2, lastRow: 2}]}), rows([0], 2, 4), 'replace-value',
  'The results would replace part of a merged cell. Choose other cells or unmerge the cells first.');
book = workbook([['Close', 1.0000000001, {formula: '5.3-4.3', value: '1'}, 1, 0.9]]); await search(book, rows([0], 2, 5), 'numeric', 'equal', '1', 'replace-value', '0');
assert.equal(cells(book, 0, 5), "'Close' 1.0000000001 0 0 0.9");
await refused(uneven(), apart, 'delete-rows', 'Rows can only be deleted if the same rows are selected in every column. Select the columns again.');
passed('formulas that would have to move, merged cells and rows that are not selected in every column are refused, and nothing has changed then');
const overlapping = [{column: 0, firstRow: 3, lastRow: 7}, {column: 0, firstRow: 2, lastRow: 5}];
book = workbook([['Header', -9, 2, -9, 4, 5, 6]]);
for (const ranges of [overlapping, [...overlapping].reverse()])
  await refused(book, ranges, 'delete-cells', 'The ranges to delete cells from overlap. Select each cell only once.');
await search(book, [{column: 0, firstRow: 4, lastRow: 7}, {column: 0, firstRow: 2, lastRow: 3}], 'numeric', 'equal', '-9', 'delete-cells');
assert.equal(cells(book, 0, 7), "'Header' 2 . 4 5 6 .");
book.sheets[0].store.undo();
assert.equal(cells(book, 0, 7), "'Header' -9 2 -9 4 5 6");
book = workbook([['Header', -9, {formula: 'SEQUENCE(1,2,-9)', value: -9}], ['Other', 7, -8]]);
const anchor = {firstColumn: 0, lastColumn: 0, firstRow: 2, lastRow: 2, arrayKind: 'dynamic'};
Object.assign(book.sheets[0].store, {formulaRegions: [anchor], calculationAreas: [{...anchor, lastColumn: 1}], calculationSlots: [[1, 2]]});
for (const action of ['replace-value', 'delete-cells', 'delete-rows'])
  await refused(book, rows([0], 2, 3), action, 'Cells of an array formula cannot be changed one by one. Choose other cells.');
assert.equal(book.sheets[0].store.canUndo, false);
passed('independent deletions in one column must not overlap, and a search leaves a spill intact or refuses the entire change');
end();
