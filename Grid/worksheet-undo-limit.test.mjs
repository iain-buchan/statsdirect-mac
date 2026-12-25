import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {worksheetAction} from './worksheet-actions.mjs';
import {planWriteBack} from './write-back.mjs';
import {MAX_COLS} from './store.mjs';

const last=MAX_COLS-1;
function action(book,command,col=0,options={}) {
  return worksheetAction(book,0,{current:{cell:[col,0],range:{x:col,y:0,width:1,height:1}},rows:[],columns:[]},command,options);
}

test('Undo cannot cross an expired edit and remove the new worksheet that contains it',()=>{
  const book=new WorkbookStore();
  action(book,'insertSheet');
  const [added,original]=book.sheets;
  for(let i=1;i<=51;i++)added.store.apply([[0,0,'value '+i]]);
  for(let i=0;i<50;i++)assert.equal(book.undo(),0);
  assert.equal(added.store.get(0,0),'value 1');
  assert.equal(book.undoSheet(),-1);
  assert.equal(book.undo(),-1);
  assert.equal(book.redo(),0);assert.equal(added.store.get(0,0),'value 2');
  assert.equal(book.undo(),0);
  original.store.apply([[0,0,'another edit']]);
  assert.equal(book.redo(),-1);
  assert.equal(book.sheets[0],added);
  assert.equal(book.export().sheets[0].cells[0].text,'value 1');
  assert.equal(book.undo(),1);assert.equal(book.undo(),-1);
  assert.equal(book.redo(),1);
  action(book,'deleteSheet',0,{confirmed:true});
  assert.equal(book.undo(),-1);
  action(book,'insertSheet');
  assert.equal(book.undo(),0);assert.equal(book.redo(),0);
});

test('the byte limit also stops workbook Undo at the newest expired edit',()=>{
  const book=new WorkbookStore();
  action(book,'insertSheet');
  const store=book.sheets[0].store;
  store.apply([[0,0,'retained']]);
  // Charge the entire budget without allocating a large payload.
  store.change(()=>{},()=>{},256*1024*1024);
  assert.equal(book.undo(),0);
  assert.equal(book.undo(),-1);
  assert.equal(book.sheets.length,2);
  assert.equal(store.get(0,0),'retained');
});

test('exactly 50 edits on an inserted sheet can all be undone before the insertion',()=>{
  const book=new WorkbookStore();
  action(book,'insertSheet');
  const {store}=book.sheets[0];
  for(let i=0;i<50;i++)store.apply([[0,0,String(i)]]);
  for(let i=0;i<51;i++)assert.equal(book.undo(),0);
  assert.equal(book.sheets.length,1);
  for(let i=0;i<51;i++)assert.equal(book.redo(),0);
  assert.equal(book.sheets[0].store.get(0,0),'49');
});

function open({cells=[],widths=[]}={}) {
  const book=new WorkbookStore();
  book.load({id:'source',name:'Synthetic',sheets:[{name:'Data',columns:MAX_COLS,rows:100,widths,
    cells:[{col:0,row:0,text:'1',kind:'number'},...cells]}]});
  return book;
}
function output(store) {
  const frame={columns:1,lengths:[1],cells:[{col:0,row:1,text:'2',kind:'number'}]};
  const plan=planWriteBack(store,[frame],'FirstColumn',{}, {backed:true});
  return store.apply(plan.edits,plan.rows,plan.cols,plan.inserts);
}
function state(book) {
  const {store}=book.sheets[0];
  return {edits:book.worksheetEdits(),export:book.export(),first:store.get(0,0),last:store.get(last,0),
    columns:store.columns.length,version:store.version,shifts:store.shifts.length,
    history:[store.undoStack.length,store.redoStack.length,store.undoBytes]};
}
for(const kind of ['comment','format','width','pending clear'])test('analysis insertion preserves the '+kind+' at XFD',()=>{
  const book=open(kind==='pending clear'?{cells:[{col:last,row:0,text:'original',kind:'text'}]}:{});
  const {store}=book.sheets[0];
  if(kind==='comment')action(book,'insertComment',last,{text:'keep'});
  if(kind==='format')action(book,'formatCells',last,{format:{italic:true}});
  if(kind==='width')action(book,'autoFitWidth',last,{widths:[{col:last,width:70}]});
  if(kind==='pending clear')store.apply([[last,0,'']]);
  const before=state(book);
  assert.throws(()=>output(store),/No room/);
  assert.deepEqual(state(book),before);
  assert.equal(book.undo(),0);
  if(kind==='pending clear')assert.equal(store.get(last,0),'original');
});

test('a second refused analysis insertion rolls back the first and keeps the prior Undo step',()=>{
  const book=open(),{store}=book.sheets[0];
  action(book,'autoFitWidth',last-1,{widths:[{col:last-1,width:70}]});
  const before=state(book);
  assert.throws(()=>store.apply([[0,0,'result']],100,MAX_COLS,[{col:0,count:1},{col:1,count:1}]),/width/);
  assert.deepEqual(state(book),before);
  assert.equal(store.widths.get(last-1),70);
  assert.equal(book.undo(),0);assert.equal(store.widths.size,0);
  assert.ok(output(store));assert.equal(store.get(0,0),'2');
  assert.equal(store.get(1,0),'1');
  assert.equal(book.undo(),0);assert.equal(store.get(0,0),'1');
});

test('direct column insertion preserves pending and distinct imported widths at XFD',()=>{
  for(const loaded of [false,true]) {
    const widths=[{col:last,width:70}],book=open({widths:loaded?widths:[]});
    if(!loaded)action(book,'autoFitWidth',last,{widths});
    const before=state(book);
    assert.throws(()=>action(book,'insertColumn'),/width/);
    assert.deepEqual(state(book),before);
    assert.equal(book.sheets[0].store.widths.get(last),70);
  }
});

test('a uniform imported width spanning the last columns survives analysis insertion',()=>{
  const widths=[{col:last-1,width:24},{col:last,width:24}],book=open({widths}),{store}=book.sheets[0];
  assert.ok(output(store));assert.equal(store.widths.get(last),24);
  assert.equal(book.undo(),0);assert.equal(store.widths.get(last-1),24);
  assert.equal(store.widths.get(last),24);
});

test('structural changes charge retained layout maps to the same Undo budget as data',()=>{
  const widths=Array.from({length:1024},(_,col)=>({col,width:10}));
  const book=open({widths}),s=book.sheets[0].store;
  output(s);
  assert.ok(s.undoBytes>=widths.length*32,'an analysis insertion retained the original widths');
  const used=s.undoBytes;
  action(book,'insertColumn');
  assert.ok(s.undoBytes-used>=widths.length*32+MAX_COLS*16,'a manual insert also retained the old column labels');
  assert.equal(book.undo(),0);
  assert.equal(book.undo(),0);
  assert.equal(s.widths.size,widths.length);
  assert.equal(s.widths.get(0),10);
});
