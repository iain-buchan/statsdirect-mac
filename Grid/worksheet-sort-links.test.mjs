import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {worksheetAction} from './worksheet-actions.mjs';
const cell=(firstRow,firstColumn=1)=>({firstRow,lastRow:firstRow,firstColumn,lastColumn:firstColumn});
function fixture(opts={}) {
  const book=new WorkbookStore();
  book.load({name:'Study',id:'source',sheets:[{name:'Study',rows:20,columns:4,
    cells:[3,1,2].flatMap((v,row)=>[{col:0,row,text:String(v),kind:'number'},{col:1,row,text:'Label',kind:'text'}]),
    hyperlinkCells:[cell(0),cell(2)],...opts}]});
  const {store}=book.sheets[0];
  const run=(command,y=0,width=1,height=1,options={})=>worksheetAction(book,0,{current:{cell:[0,y],range:{x:0,y,width,height}},columns:[],rows:[]},command,options);
  const sort=descending=>run('sort',0,2,3,{key:0,header:false,descending});
  return {book,store,run,sort,moves:()=>book.worksheetEdits()?.[0]?.hyperlinkMoves};
}

test('Links follow their records even when their visible labels are the same',()=>{
  const {book,store,sort,moves}=fixture();
  assert.ok(sort(false).changed);
  const forward=moves();
  assert.deepEqual(forward.map(({fromRow,toRow})=>[fromRow,toRow]).sort(),[[0,2],[2,1]]);
  assert.equal(store.hyperlinks.has('1,0'),false);
  assert.equal(store.hyperlinks.get('1,2'),0);
  assert.equal(book.undo(),0);
  assert.equal(moves(),undefined);
  assert.equal(book.redo(),0);
  assert.deepEqual(moves().map(({fromRow,toRow})=>[fromRow,toRow]).sort(),[[0,2],[2,1]]);
  assert.ok(sort(true).changed);
  assert.deepEqual(moves(),[{fromCol:1,fromRow:2,toCol:1,toRow:1}]);
});

test('Deleting only a sorted anchor or only its original refuses without damage',()=>{
  for(const row of [0,1,2]) {
    const {book,store,run,sort,moves}=fixture();
    sort(false);
    const changed=book.export(),links=moves();
    assert.throws(()=>run('deleteRow',row),/hyperlink/);
    assert.deepEqual(book.export(),changed);
    assert.deepEqual(moves(),links);
    assert.equal(store.undoStack.length,1);
    assert.equal(book.undo(),0);
    assert.equal(moves(),undefined);
  }
});

test('Deleting all the sorted hyperlinks together and Undo retain the right identities',()=>{
  const {book,store,run,sort,moves}=fixture();
  sort(false);
  const links=moves();
  assert.ok(run('deleteRow',0,1,3).changed);
  assert.equal(moves(),undefined);
  assert.equal(store.hyperlinks.size,0);
  assert.equal(book.undo(),0);
  assert.deepEqual(moves(),links);
});

for (const opt of [{hyperlinkSortBlocked:true},{hyperlinkCells:[cell(0),cell(0)]}])
  test('Unrepresentable or duplicate links prevent an unsafe sort',()=>{
    const {store,sort}=fixture(opt);
    assert.throws(()=>sort(false),/hyperlink/);
    assert.equal(store.undoStack.length,0);
  });
