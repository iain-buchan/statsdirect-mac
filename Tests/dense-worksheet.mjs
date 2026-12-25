// Called by test_excel_dense_worksheet.py. Separate processes free the original
// dense snapshot before the workbook driver reads the changed workbook.
import fs from 'node:fs';
import assert from 'node:assert/strict';
import {WorkbookStore} from '../Grid/workbook.mjs';
import {decodeSnapshot, encodeSnapshot} from '../Grid/snapshot.mjs';
import {worksheetAction} from '../Grid/worksheet-actions.mjs';
import {MAX_ROWS} from '../Grid/store.mjs';

const opened = JSON.parse(fs.readFileSync(0,'utf8'));
const sheet = opened.sheets[0], file = sheet.snapshot;
const n = Number(process.argv[2]), halfway = Math.floor(n/2);
sheet.columnar = decodeSnapshot(fs.readFileSync(file)).sheets[0].columns;
if (process.argv.includes('verify')) {
  assert.deepEqual(sheet.columnar.map(c => c.col), Array.from({length:16}, (_,i) => i));
  for (const {col, rows, nums} of sheet.columnar) {
    assert.equal(rows.length,n-1);
    for (let i = 0; i < n-1; i++) {
      const expected = 100 * (i < halfway ? i+1 : i+2) + col;
      if (rows[i] !== i || nums[i] !== expected)
        throw new Error('Incorrect value or position in column '+col+' at row '+i+' (got '+rows[i]+', '+nums[i]+')');
    }
  }
  console.log('Verified all',16 * (n-1),'retained values and positions');
} else {
  const book = new WorkbookStore();
  book.load(opened);
  const store = book.sheets[0].store;
  const selection = {current:{cell:[1,halfway],range:{x:1,y:halfway,width:1,height:1}},rows:[],columns:[]};
  const last = String(100*n+15);
  assert.equal(store.get(15,n-1),last);
  if (n === MAX_ROWS) {
    assert.throws(() => worksheetAction(book,0,selection,'insertRow'),/room|last/);
    assert.equal(book.undo(),-1);
  }
  assert(worksheetAction(book,0,selection,'deleteRow').changed);
  assert.equal(store.get(15,n-2),last);
  assert.equal(book.undo(),0);
  assert.equal(store.get(15,n-1),last);
  assert.equal(book.redo(),0);
  assert.equal(store.get(15,n-2),last);
  const snapshot = file+'.edits';
  const {sheets} = book.exportColumns();
  assert.equal(sheets[0].columns.length,0,'A row shift should need no per-cell patches');
  fs.writeFileSync(snapshot,encodeSnapshot(sheets));
  console.log(JSON.stringify({snapshot,worksheetEdits:book.worksheetEdits(),inserts:[]}));
}
