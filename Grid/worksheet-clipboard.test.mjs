import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {worksheetView} from './worksheet-view.mjs';
import {WorksheetClipboard} from './worksheet-clipboard.mjs';

function example(hiddenSpans=[]) {
  const w = new WorkbookStore();
  w.load({name:'Study', sheets:[{name:'Data',rows:100,columns:8,hiddenSpans,cells:[
    {col:0,row:0,text:'001',kind:'text'},
    {col:1,row:0,text:'12',kind:'number',formula:'D1*3'},
    {col:3,row:0,text:'4',kind:'number'},
    {col:3,row:1,text:'keep',kind:'text'}
  ]}]});
  const store = w.sheets[0].store;
  store.formats.set('0,0',{bold:true});
  store.comments.set('0,0',{text:'local',visible:true});
  store.formats.set('3,1',{italic:true});
  store.comments.set('3,1',{text:'old',visible:false});
  const clipboard = new WorksheetClipboard(), paste=(mode,opts={},c=3,r=1)=>
    clipboard.paste(store,worksheetView(store).pasteAt(c,r),{mode,text,changeCount:7,...opts});
  const text = clipboard.capture(store,[0],[0,1],'received');
  clipboard.written('received',7);
  return {store,w,clipboard,paste,text};
}

test('Paste Special All copies values, styles, local notes and formula text in one atomic edit',()=>{
  const {paste,store,w}=example();
  assert.match(paste('all').message,/as text/);
  assert.equal(store.get(3,1),'001');
  assert.equal(store.kind(3,1),'text');
  assert.equal(store.get(4,1),'=D1*3');
  assert.equal(store.formula(4,1),'');
  assert.deepEqual(store.formats.get('3,1'),{bold:true});
  assert.equal(store.comments.get('3,1').text,'local');
  assert.equal(w.undo(),0);
  assert.equal(store.get(3,1),'keep');
  assert.equal(store.get(4,1),'');
  assert.deepEqual(store.formats.get('3,1'),{italic:true});
  assert.equal(store.comments.get('3,1').text,'old');
  assert.equal(w.undo(),-1);
  assert.equal(w.redo(),0);
  assert.equal(store.get(4,1),'=D1*3');
  assert.equal(store.comments.get('3,1').text,'local');
});
test('Paste Special Formats leaves comments, values and formula cells alone',()=>{
  const {paste,store}=example();
  assert.ok(paste('formats').changed);
  assert.deepEqual(store.formats.get('3,1'),{bold:true});
  assert.equal(store.get(3,1),'keep');
  assert.equal(store.comments.get('3,1').text,'old');
  assert.equal(store.get(4,1),'');
  assert.equal(store.undo(),true);
  assert.deepEqual(store.formats.get('3,1'),{italic:true});
});
for(const mode of ['values','formulas']) test('Paste Special '+mode+' preserves the destination format and comment',()=>{
  const {paste,store}=example();
  assert.ok(paste(mode).changed);
  assert.equal(store.get(4,1),mode==='values'?'12':'=D1*3');
  assert.equal(store.kind(4,1),mode==='values'?'number':'text');
  assert.deepEqual(store.formats.get('3,1'),{italic:true});
  assert.equal(store.comments.get('3,1').text,'old');
});
test('Paste Special cannot reuse rich data after a clipboard or document change, even for identical text',()=>{
  const {paste,clipboard,store}=example();
  assert.throws(()=>paste('formats',{changeCount:8}),/Copy/);
  assert.throws(()=>paste('formats',{text:'new'}),/Copy/);
  assert.throws(()=>paste('formats',{changeCount:undefined}),/Copy/);
  clipboard.clear();
  assert.throws(()=>paste('formats'),/Copy/);
  assert.ok(paste('all').changed);
  assert.equal(store.get(4,1),'12');
  assert.equal(store.comments.get('3,1').text,'old');
});
test('Paste Special refuses stale formula results, locked destinations, formula overwrites and overflow atomically',()=>{
  const {paste,store,clipboard,text}=example();
  store.formulasStale=true;
  clipboard.capture(store,[0],[0,1],'again');
  clipboard.written('again',7);
  assert.throws(()=>paste('values',{text}),/Recalculate/);
  assert.throws(()=>paste('all',{},0,0),/read-only/);
  assert.throws(()=>paste('all',{},16383,0),/dimensions/);
  store.locked=true;
  assert.throws(()=>paste('formats'),/locked/);
  assert.equal(store.undo(),false);
  assert.equal(store.get(3,1),'keep');
  assert.deepEqual(store.formats.get('3,1'),{italic:true});
});
test('After confirmation Paste Special uses consecutive physical columns',()=>{
  const {paste,store}=example([{columns:true, first:4,last:4}]);
  assert.ok(paste('values').changed);
  assert.equal(store.get(4,1),'12');
  assert.equal(store.get(5,1),'');
  store.undo();
  assert.equal(store.get(4,1),'');
});
test('Every omitted style field is reset on a plain-to-formatted paste, preserving all other worksheet content',()=>{
  const book=new WorkbookStore();
  book.load({name:'Study',id:'mock',sheets:[{name:'Data',rows:20,columns:3,headerRow:false,
    cells:[{col:0,row:0,text:'plain',kind:'text'},{col:1,row:0,text:'formatted',kind:'text'}],
    styles:[{col:1,row:0,numberFormat:'0.00',fontColor:'#006644',italic:true}]}]});
  const store=book.sheets[0].store, clipboard=new WorksheetClipboard();
  const text=clipboard.capture(store,[0],[0],'micro');
  clipboard.written('micro',1);
  clipboard.paste(store,worksheetView(store).pasteAt(1,0),{mode:'formats',text,changeCount:1});
  assert.deepEqual(book.worksheetEdits()[0].styles,[{col:1,row:0,reset:true}]);
  assert.equal(store.get(1,0),'formatted');
  book.undo();assert.equal(book.worksheetEdits(),undefined);
  book.redo();assert.equal(book.worksheetEdits()[0].styles[0].reset,true);
});
test('Paste Special Formats can extend a worksheet with a single undoable step',()=>{
  const {store,paste}=example();
  assert.equal(store.columns.length,8);assert.equal(store.rows,100);
  assert.equal(paste('formats',{},7,100).changed,true);
  assert.equal(store.rows,101);assert.equal(store.columns.length,9);
  assert.equal(store.formats.get('7,100').bold,true);
  assert.ok(store.undo());assert.equal(store.rows,100);assert.equal(store.columns.length,8);
  assert.ok(store.redo());assert.equal(store.rows,101);assert.equal(store.columns.length,9);
});
