import { test } from 'node:test';
import assert from 'node:assert/strict';
import { WorkbookStore, showsHiddenRows } from './workbook.mjs';
const fixture = () => ({
  id: 'workbook-fixture',
  name: 'sample.xlsx',
  formulaCount: 1,
  sheets: [{
    name: 'Observations',
    rows: 4,
    columns: 3,
    cells: [{
      col: 0,
      row: 0,
      text: 'Before',
      kind: 'text',
      formula: ''
    }, {
      col: 1,
      row: 0,
      text: 'After',
      kind: 'text',
      formula: ''
    }, {
      col: 0,
      row: 1,
      text: '12',
      kind: 'number',
      formula: ''
    }, {
      col: 1,
      row: 1,
      text: '8',
      kind: 'number',
      formula: ''
    }, {
      col: 0,
      row: 2,
      text: '15',
      kind: 'number',
      formula: ''
    }, {
      col: 1,
      row: 2,
      text: '9',
      kind: 'number',
      formula: ''
    }, {
      col: 2,
      row: 1,
      text: '0012',
      kind: 'text',
      formula: ''
    }, {
      col: 2,
      row: 2,
      text: '27',
      kind: 'number',
      formula: 'SUM(A2:A3)'
    }]
  }, {
    name: 'Other',
    hidden: true,
    rows: 1,
    columns: 1,
    cells: [{
      col: 0,
      row: 0,
      text: 'TRUE',
      kind: 'boolean',
      formula: ''
    }]
  }]
});
test('all sheets are retained and Excel row-one headers are not observations', () => {
  const book = new WorkbookStore();
  book.load(fixture());
  const store = book.sheets[0].store;
  assert.equal(book.sheets.length, 2);
  assert.equal(book.sheets[1].hidden, true);
  assert.deepEqual(store.paired(0, 1).before, [12, 15]);
  assert.deepEqual(store.paired(0, 1, 0, 3).labels, ['Before', 'After']);
  assert.equal(store.csv().split('\r\n')[0], 'Before,After,');
  assert.deepEqual(book.export().sheets.map(s => s.cells), [[], []]);
});
test('undo and redo go through the edits of the whole workbook, the latest first, whichever worksheet holds them', () => {
  const book = new WorkbookStore();
  book.load(fixture());
  const [first, second] = book.sheets.map(sheet => sheet.store), before = [first.get(0, 1), second.get(0, 1)];
  assert.deepEqual([book.undoSheet(), book.undo(), book.redo()], [-1, -1, -1]);
  first.apply([[0, 1, '101']]); second.apply([[0, 1, '201']]); first.apply([[0, 1, '102']]);
  assert.deepEqual([book.undoSheet(), book.undo(), first.get(0, 1)], [0, 0, '101']);
  assert.deepEqual([book.undo(), second.get(0, 1), first.get(0, 1)], [1, before[1], '101']);
  assert.deepEqual([book.undo(), first.get(0, 1), book.undo()], [0, before[0], -1]);
  assert.deepEqual([book.redo(), first.get(0, 1)], [0, '101']);
  assert.deepEqual([book.redo(), second.get(0, 1)], [1, '201']);
  assert.deepEqual([book.redo(), first.get(0, 1), book.redo()], [0, '102', -1]);
  // An edit on any worksheet ends what could be done again, also after that edit is itself undone.
  assert.equal(book.undo(), 0);
  second.apply([[1, 1, '7']]);
  assert.equal(book.redo(), -1);
  assert.equal(book.undo(), 1);
  assert.deepEqual([book.redo(), second.get(1, 1), first.get(0, 1), book.redo()], [1, '7', '101', -1]);
});
test('export contains only edits, preserves text identifiers, and undo removes the patch', () => {
  const book = new WorkbookStore();
  book.load(fixture());
  const store = book.sheets[0].store;
  store.apply([[0, 1, '13'], [2, 1, '0013'], [1, 2, '']]);
  const edits = book.export().sheets[0].cells;
  assert.equal(edits.find(c => c.col === 0).kind, 'number');
  assert.equal(edits.find(c => c.col === 2).kind, 'text');
  assert.equal(edits.find(c => c.col === 1).kind, 'blank');
  store.undo();
  assert.deepEqual(book.export().sheets[0].cells, []);
});
test('formula edits are atomic and analysis refuses stale or missing cached results', () => {
  const book = new WorkbookStore();
  book.load(fixture());
  const store = book.sheets[0].store;
  assert.throws(() => store.apply([[0, 1, '99'], [2, 2, '0']]), /read-only/);
  assert.equal(store.get(0, 1), '12');
  assert.equal(store.apply([[1, 1, '99']]), true);
  book.changed();
  assert.throws(() => store.paired(0, 2), /out of date/);
  store.formulasStale = false;
  const uncached = fixture();
  uncached.sheets[0].cells.find(c => c.formula).text = '';
  const stale = new WorkbookStore();
  stale.load(uncached);
  assert.throws(() => stale.sheets[0].store.paired(0, 2), /no saved result/);
});
test('a new worksheet exports headers and numbers to actual Excel coordinates', () => {
  const book = new WorkbookStore({
    before: [12, 15],
    after: [8, 9]
  });
  const cells = book.export().sheets[0].cells;
  assert.deepEqual(cells.find(c => c.col === 0 && c.row === 0), {
    col: 0,
    row: 0,
    text: 'PEFR Before',
    kind: 'text'
  });
  assert.deepEqual(cells.find(c => c.col === 0 && c.row === 1), {
    col: 0,
    row: 1,
    text: '12',
    kind: 'number'
  });
});

test('generated analysis tables without a backing Excel file export all cells',()=>{
  const data=fixture(); delete data.id; data.formulaCount=0;
  const workbook=new WorkbookStore();workbook.load(data);
  const exported=workbook.export();
  assert.equal(exported.sheets[0].cells.length,data.sheets[0].cells.length);
  assert.equal(exported.sheets[0].cells.find(c=>c.col===0&&c.row===1).text,'12');
});

test('blank worksheets have no example data or implicit export header', () => {
  const book = new WorkbookStore();
  const store = book.sheets[0].store;
  assert.equal(book.name, 'Untitled');
  assert.equal(book.sheets[0].name, 'Sheet 1');
  assert.equal(store.count(), 0);
  assert.equal(store.headerRow, false);
  store.apply([[0, 0, '12'], [1, 0, '8']]);
  assert.deepEqual(book.export().sheets[0].cells, [
    {col: 0, row: 0, text: '12', kind: 'number'},
    {col: 1, row: 0, text: '8', kind: 'number'}
  ]);
  assert.equal(store.csv().split('\r\n')[0], '12,8,,,,,,');
});

test('insertions export only new/edited values at their final coordinates, including kind-only edits', () => {
  const w=new WorkbookStore();
  w.load({id:'source',name:'Book',sheets:[{name:'Data',columns:3,rows:3,cells:[{col:1,row:1,text:'12',kind:'number'},{col:2,row:1,text:'24',kind:'number',formula:'B2*2'}]}]});
  const s=w.sheets[0].store;
  s.apply([[1,1,'12','text']]);
  s.apply([[1,1,'9','number']],100,4,[{col:1,count:1}]);
  assert.deepEqual(w.export().sheets[0].cells.sort((a,b)=>a.col-b.col),[{col:1,row:1,text:'9',kind:'number'},{col:2,row:1,text:'12',kind:'text'}]);
  assert.deepEqual(w.exportColumns().sheets[0].inserts,[{col:1,count:1}]);
  s.undo(); assert.deepEqual(w.export().sheets[0].cells,[{col:1,row:1,text:'12',kind:'text'}]);
  s.undo(); assert.deepEqual(w.export().sheets[0].cells,[]);
});

test('Rows hidden or filtered out in Excel are announced when they hold data', () => {
  const load = hiddenSpans => { const w = new WorkbookStore(); w.load({name: 'filtered.xlsx', sheets: [{name: 'Data', rows: 9, columns: 2, headerRow: true, hiddenSpans,
    cells: [{col: 0, row: 0, text: 'Weight', kind: 'text'}, {col: 0, row: 1, text: '61', kind: 'number'}, {col: 0, row: 4, text: '70', kind: 'number'}]}]}); return showsHiddenRows(w.sheets[0]); };
  assert.equal(load(undefined), false);
  assert.equal(load([{columns: true, first: 0, last: 0}]), false);   // a hidden column
  assert.equal(load([{columns: false, first: 5, last: 8}]), false);  // rows below the data
  assert.equal(load([{columns: false, first: 2, last: 3}]), true);   // an analysis of the column reads these
  assert.equal(load([{columns: true, first: 1, last: 1}, {columns: false, first: 4, last: 8}]), true);
});

test('a notice that asks for the save goes with the save', () => {
  const book = new WorkbookStore();
  book.load({ ...fixture(), importNotice: 'Formulas are corrected. Save the workbook. Enter C2 again.', savedNotice: 'Enter C2 again.' });
  assert.equal(book.importNotice, 'Formulas are corrected. Save the workbook. Enter C2 again.');
  book.saved('other.xlsx');
  assert.deepEqual([book.name, book.importNotice], ['other.xlsx', 'Enter C2 again.']);
  book.load({ ...fixture(), importNotice: 'Imported values.' });
  book.saved('values.xlsx');
  assert.equal(book.importNotice, 'Imported values.');
  book.load(fixture());
  assert.equal(book.importNotice, '');
});
