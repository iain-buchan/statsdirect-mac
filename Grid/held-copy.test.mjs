// A formula on hold can give an ordinary error after an edit and a save. The error
// stays visible, but a shifted copy could give a usable number before review.
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {applyAll, applyChanged} from './engine-calculation.mjs';
import {WorksheetClipboard} from './worksheet-clipboard.mjs';
import {worksheetAction} from './worksheet-actions.mjs';

const none = {length: 0, toArray: () => []};
const selection = (width, height) => ({current: {cell: [2, 0], range: {x: 2, y: 0, width, height}, rangeStack: []}, columns: none, rows: none});

function open() {
  const w = new WorkbookStore();
  w.enableFormulaAuthoring();
  const cells = [{col: 2, row: 0, text: '#VALUE!', kind: 'error', formula: 'ROUND(B1,0)'}];
  w.load({name: 'Check.xlsx', id: 'check', calculation: {}, formulaCount: 1, sheets: [
    {name: 'Data', cells, headerRow: false, columns: 8, rows: 40, arrayMetadata: true, protectedFormulaCells: []},
  ]});
  return w;
}

for (const reason of ['held', 'saved']) test('Copy and Fill respect a ' + reason + ' formula even when it shows an error', () => {
  const w = open(), {store} = w.sheets[0];
  const error = {s: 0, c: 2, r: 0, e: '#VALUE!'};
  const marked = {s: 0, c: 2, r: 0, n: 1, v: [{e: '#VALUE!'}], preview: [0, 0], [reason]: [0, 0]};
  applyAll(w.sheets, {formulas: 1, count: 1, cells: [], blocks: [marked]});
  const copy = () => new WorksheetClipboard().capture(store, [0], [2], 'copy');
  const fill = () => worksheetAction(w, 0, selection(1, 2), 'fillDown');
  const refused = () => {
    assert.equal(store.get(2, 0), '#VALUE!');
    assert.equal(store.calcPreview.has('2,0'), false);
    assert.equal(store.formulaUnavailable(2, 0), true);
    const message = reason === 'held' ? /Cell C1 is on hold/ : /Cell C1 shows the error #VALUE! saved/;
    assert.throws(copy, message);
    assert.throws(fill, message);
    assert.throws(() => worksheetAction(w, 0, selection(2, 1), 'fillRight'), message);
    assert.equal(store.formula(2, 1), '');
    assert.equal(store.formula(3, 0), '');
  };
  refused();
  applyChanged(w.sheets, {formulas: 1, cells: [error]});
  assert.doesNotThrow(copy);
  applyChanged(w.sheets, {formulas: 1, cells: [{...error, preview: true, [reason]: true}]});
  refused();
  // An ordinary error remains ineligible for analysis but may be copied as a formula.
  applyChanged(w.sheets, {formulas: 1, cells: [error]});
  assert.equal(store.formulaUnavailable(2, 0), true);
  fill();
  assert.equal(store.formula(2, 1), 'ROUND(B2,0)');
});
