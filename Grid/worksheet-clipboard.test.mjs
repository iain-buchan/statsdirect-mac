import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {worksheetView,visibleCells} from './worksheet-view.mjs';
import {delimitedText,MAX_ROWS} from './store.mjs';
import {WorksheetClipboard,clipboardCells,pasteBlock} from './worksheet-clipboard.mjs';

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

const block=(width,height)=>({rows:[],columns:[],current:{range:{x:0,y:0,width,height}}});
const visibleOnly={hiddenRows:0,hiddenColumns:0,includesHiddenRows:false,includesHiddenColumns:false};
test('Copy and Cut include hidden columns and manual rows, omitting only filter rows from TSV and typed cells',()=>{
  const {store,clipboard,w}=example([{first:1,last:4},{first:6,last:7},{first:1,last:1,columns:true}]);
  store.autoFilter={previousSpans:[{first:2,last:3},{first:7,last:7},{first:1,last:1,columns:true}]};
  store.setLoaded(Array.from({length:9},(_,row)=>[
    {col:0,row,text:'0'+row,kind:'text'},{col:2,row,text:String(row+20),kind:'number'}
  ]).flat());
  store.setLoaded([{col:1,row:2,kind:'text',text:'hidden subject'}]);
  store.comments.set('1,2',{text:'manual',visible:false});
  store.formats.set('1,2',{italic:true});
  const selection=block(3,9), cells=clipboardCells(store,selection);
  assert.deepEqual(cells,{rows:[0,2,3,5,7,8],cols:[0,1,2],hiddenRows:3,hiddenColumns:1,includesHiddenRows:true,includesHiddenColumns:true});
  const {rows,cols}=cells,get=store.get.bind(store);
  store.get=(x,y)=>{assert.ok(cols.includes(x)&&rows.includes(y),'must not read any excluded data');return get(x,y);};
  const text=clipboard.capture(store,rows,cols,'mixed');
  assert.equal(text,'00\t12\t20\n02\thidden subject\t22\n03\t\t23\n05\t\t25\n07\t\t27\n08\t\t28');
  assert.equal(delimitedText(store,rows,cols),text);
  store.get=get;
  clipboard.written('mixed',8);
  const area={x:3,y:10,width:3,height:6};
  assert.ok(clipboard.paste(store,worksheetView(store).pasteAt(3,10,area),{mode:'all',text,changeCount:8}).changed);
  assert.equal(get(3,11),'02');
  assert.equal(get(4,11),'hidden subject');
  assert.equal(get(5,11),'22');
  assert.equal(store.kind(3,11),'text');
  assert.equal(store.kind(5,11),'number');
  assert.equal(store.comments.get('4,11').text,'manual');
  assert.equal(store.formats.get('4,11').italic,true);
  assert.equal(get(3,15),'08');
  assert.equal(get(3,16),'');
  assert.equal(w.undo(),0);
  assert.equal(store.comments.has('4,11'),false);
  assert.ok(pasteBlock(store,3,10,text,area));
  assert.deepEqual([3,4,5,6].map(c=>get(c,11)),['02','hidden subject','22','']);
  assert.equal(w.undo(),0);
  assert.deepEqual(visibleCells(worksheetView(store),selection,9,'clear'),{rows:[0,5,8],cols:[0,2]});
});
test('Foreign and unverifiable filters keep every hidden row out of Copy',()=>{
  const {store}=example([{first:1,last:1}]);
  const selection=block(1,3), hidden={rows:[0,2],cols:[0],...visibleOnly};
  assert.deepEqual(clipboardCells(store,selection),{...visibleOnly,rows:[0,1,2],cols:[0],includesHiddenRows:true});
  assert.deepEqual(clipboardCells(store,{rows:[],columns:{length:1,items:[[0,1]]}}),{...visibleOnly,cols:[0],rows:[0,1],includesHiddenRows:true});
  store.filterRowsBlocked=true;
  assert.deepEqual(clipboardCells(store,selection),hidden);
  store.autoFilter={previousSpans:[{first:1,last:1}]};
  assert.deepEqual(clipboardCells(store,selection),hidden);
  store.filterRowsBlocked=false;
  store.autoFilter={};
  assert.deepEqual(clipboardCells(store,selection),hidden);
  store.autoFilter={previousSpans:[]};
  assert.deepEqual(clipboardCells(store,selection),hidden);
});
test('Cut projection clears the exact captured cells and retains filtered values and unrelated cells on Undo/Redo',()=>{
  const {store,w,clipboard}=example([{first:2,last:3},{first:1,last:1,columns:true}]);
  store.autoFilter={previousSpans:[{first:2,last:2},{first:1,last:1,columns:true}]};
  store.setLoaded([1,2,3,4].flatMap(row=>[0,1,2,3].map(col=>({row,col,text:col+'-'+row,kind:'text'}))));
  const s=block(3,4);s.current.range.y=1;
  const {rows,cols,includesHiddenRows,includesHiddenColumns}=clipboardCells(store,s);
  assert.ok(includesHiddenRows && includesHiddenColumns);
  assert.equal(clipboard.capture(store,rows,cols,'cut'),'0-1\t1-1\t2-1\n0-2\t1-2\t2-2\n0-4\t1-4\t2-4');
  assert.ok(store.apply(rows.flatMap(r=>cols.map(c=>[c,r,'']))));
  const check=()=>{for(const r of [1,2,3,4]) for(const c of [0,1,2,3]) assert.equal(store.get(c,r),r===3||c===3?c+'-'+r:'');};
  check();assert.equal(w.undo(),0);
  assert.equal(store.get(1,2),'1-2');
  assert.equal(w.redo(),0);check();
});
test('A manual gap counts toward Copy’s cell bound, a million filtered rows stay compact',()=>{
  const {store}=example([{first:1,last:MAX_ROWS-2}]);
  store.rows=MAX_ROWS;
  const selection=block(1,MAX_ROWS);
  assert.throws(()=>clipboardCells(store,selection),/100,000/);
  store.autoFilter={previousSpans:[]};
  assert.deepEqual(clipboardCells(store,selection),{rows:[0,MAX_ROWS-1],cols:[0],...visibleOnly});
});
test('An exact block repeats over physical destinations, including filtered and manually hidden rows, with a single Undo',()=>{
  const {store,w}=example([{first:4,last:5}]);
  store.autoFilter={previousSpans:[{first:4,last:4}]};
  store.setLoaded([{col:2,row:6,text:'keep',kind:'text'},{col:4,row:4,text:'untouched',kind:'text'}]);
  const target={x:2,y:2,width:2,height:4};
  assert.ok(pasteBlock(store,2,2,'"a\tb"\r\n2\r\n',target));
  for (const c of [2,3]) assert.deepEqual([2,3,4,5].map(r=>store.get(c,r)),['a\tb','2','a\tb','2']);
  assert.equal(store.get(2,6),'keep');
  assert.equal(store.get(4,4),'untouched');
  assert.equal(w.undo(),0);
  assert.equal(w.undo(),-1);
  assert.equal(store.get(2,4),'');
  assert.equal(w.redo(),0);
  assert.equal(store.get(2,4),'a\tb');
});
test('Only exact multiples of rectangular fields repeat. Ragged rows and offset or smaller selections paste once',()=>{
  const {store}=example();
  const target={x:2,y:2,width:4,height:4};
  for (const [text,area] of [['a\tb\nc',target],['a\nb',{...target,height:3}],['a\nb',{...target,x:0}],['a\nb',{...target,height:1}],['a\nb',undefined]]) {
    assert.ok(pasteBlock(store,2,2,text,area));
    assert.equal(store.get(2,2),'a');
    assert.equal(store.get(2,4),'');
    assert.equal(store.get(3,3),'');
    assert.equal(store.get(4,2),'');
    assert.ok(store.undo());
  }
  assert.equal(pasteBlock(store,2,2,'',target),false);
});
for (const mode of ['all','values','formats','formulas','plain']) test('Repeated Paste Special '+mode+' uses the full physical block and preserves the requested metadata only',()=>{
  const {store,w,clipboard,text}=example([{first:2,last:2},{first:5,last:5,columns:true}]);
  const target={x:3,y:1,width:4,height:2}, dest=worksheetView(store).pasteAt(3,1,target);
  assert.ok(clipboard.paste(store,dest,{mode:mode==='plain'?'all':mode,text,changeCount:mode==='plain'?8:7}).changed);
  for(const y of [1,2]) for(const x of [3,5]) {
    assert.equal(store.get(x,y),mode==='formats'?(x===3&&y===1?'keep':''):'001');
    assert.equal(store.get(x+1,y),mode==='formats'?'':['values','plain'].includes(mode)?'12':'=D1*3');
    assert.equal(store.formats.get(x+','+y)?.bold,['all','formats'].includes(mode)?true:undefined);
    assert.equal(store.comments.get(x+','+y)?.text,mode==='all'?'local':x===3&&y===1?'old':undefined);
  }
  assert.equal(store.get(7,2),'');
  assert.equal(store.get(5,3),'');
  assert.equal(w.undo(),0);
  assert.equal(w.undo(),-1);
  assert.equal(store.get(3,1),'keep');
  assert.equal(store.get(5,2),'');
  assert.equal(store.comments.get('3,1').text,'old');
});
test('Repetition refuses oversized text, metadata and cell counts before applying any edits',()=>{
  const {store,clipboard,text,w}=example();
  const target={x:3,y:1,width:2,height:50000};
  assert.throws(()=>pasteBlock(store,3,1,'x'.repeat(1024),target),/large/);
  assert.throws(()=>pasteBlock(store,3,1,'x',{...target,height:50001}),/100,000/);
  store.comments.set('0,0',{text:'x'.repeat(2048),visible:false});
  clipboard.capture(store,[0],[0,1],'again');
  clipboard.written('again',8);
  assert.throws(()=>clipboard.paste(store,worksheetView(store).pasteAt(3,1,target),{mode:'all',text,changeCount:8}),/large/);
  assert.equal(w.undo(),-1);
  assert.equal(store.get(3,1),'keep');
});
test('A protected formula in the last repetition rejects all edits, including comments and styles',()=>{
  const {store,clipboard,text,w}=example([{first:4,last:4}]);
  const target={x:3,y:1,width:2,height:4};
  store.setLoaded([{col:3,row:4,text:'7',kind:'number',formula:'3+4'}]);
  assert.throws(()=>pasteBlock(store,3,1,'a\nb',target),/read-only/);
  assert.throws(()=>clipboard.paste(store,worksheetView(store).pasteAt(3,1,target),{mode:'all',text,changeCount:7}),/read-only/);
  assert.equal(store.get(3,1),'keep');
  assert.equal(store.comments.get('3,1').text,'old');
  assert.deepEqual(store.formats.get('3,1'),{italic:true});
  assert.equal(store.get(3,4),'7');
  assert.equal(w.undo(),-1);
});
test('Copy preserves an explicit trailing blank and repeated paste clears only the intended cells',()=>{
  const {store,clipboard}=example();
  store.setLoaded([2,3,4,5,6].map(row=>({col:3,row,text:'old',kind:'text'})));
  const text=clipboard.capture(store,[0,1],[0],'blank');
  clipboard.written('blank',9);
  assert.equal(text,'001\n\n');
  const target={x:3,y:2,width:1,height:4};
  for (const plain of [true,false]) {
    if (plain) pasteBlock(store,3,2,text,target);
    else clipboard.paste(store,worksheetView(store).pasteAt(3,2,target),{mode:'all',text,changeCount:9});
    assert.deepEqual([2,3,4,5,6].map(r=>store.get(3,r)),['001','','001','','old']);
    assert.ok(store.undo());
    assert.deepEqual([2,3,4,5,6].map(r=>store.get(3,r)),Array(5).fill('old'));
  }
});
