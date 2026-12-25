import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {worksheetAction} from './worksheet-actions.mjs';
import {WorksheetClipboard} from './worksheet-clipboard.mjs';
import {worksheetView} from './worksheet-view.mjs';

const rect=(x,y,width=1,height=1)=>({current:{cell:[x,y],range:{x,y,width,height}},rows:[],columns:[]});
function setup(kind, text, other='text', old='Void') {
  const book=new WorkbookStore();
  book.load({id:'source',name:'Test',sheets:[{name:'Data',columns:3,rows:100,headerRow:false,cells:[
    {row:0,col:0,text:'2',kind:'number'},{row:0,col:1,text:old,kind:other},
    {row:1,col:0,text:'1',kind:'number'},{row:1,col:1,text,kind}
  ]}]});
  const store=book.sheets[0].store;
  const run=(selection,command,options={})=>{
    assert.equal(worksheetAction(book,0,selection,command,options).changed,true);
    book.changed();
  };
  const sort=()=>run(rect(0,0,2,2),'sort',{key:0,header:false});
  const exported=(col,row)=>book.export().sheets[0].cells.find(c=>c.col===col && c.row===row);
  return {book,store,run,sort,exported};
}

// A secondary column can contain e.g. a text missing marker and a real date. Sorting by the
// first moves the date onto that marker's address. Later edits use the moved cell's type.
for(const [kind,text,to] of [['number','12','99'],['datetime','2026-01-05','2025-01-05'],
                            ['timespan','12:15:00','12:34:00'],['boolean','TRUE','FALSE'],['text','0012','13']]) {
  for(const how of ['replace','replaceAll','edit','paste'])test(how+' preserves the '+kind+' type after sorting mixed cells',()=>{
    const {book,store,run,sort,exported}=kind==='text'?setup(kind,text,'number','9'):setup(kind,text);
    const original=store.loaded(1,0);
    sort();
    assert.equal(store.kind(1,0),kind);
    if(how==='edit')store.apply([[1,0,to]]);
    else if(how==='paste')store.paste(1,0,to);
    else run(rect(1,0),'replace',{query:text,replacement:to,all:how==='replaceAll'});
    const now=how==='paste' && kind==='text' ? 'number' : kind;   // 13 pasted over text is a number, as on Windows
    assert.deepEqual(exported(1,0),{col:1,row:0,text:to,kind:now});
    assert.equal(store.kind(1,0),now);
    assert.deepEqual(store.loaded(1,0),original);
    assert.equal(book.undo(),0);
    assert.equal(store.get(1,0),text);
    assert.equal(book.undo(),0);
    assert.deepEqual(book.export().sheets[0].cells,[]);
    assert.equal(book.redo(),0);
    assert.equal(book.redo(),0);
    assert.deepEqual(exported(1,0),{col:1,row:0,text:to,kind:now});
    assert.equal(book.undo(),0);
    assert.equal(book.undo(),0);
    store.apply([[1,0,'17']]);
    assert.equal(store.kind(1,0),original.kind);
  });
}

for(const how of ['sort','fill','clipboard'])test(how+' preserves input kind through row shift and Undo',()=>{
  const {book,store,run,sort}=setup('number','12');
  if(how==='sort')sort();
  if(how==='fill')run(rect(1,0,1,2),'fillDown');
  if(how==='clipboard') {
    const cb=new WorksheetClipboard(), text=cb.capture(store,[1],[1],'copied');
    cb.written('copied',1);
    assert.ok(cb.paste(store,worksheetView(store).pasteAt(1,0),{mode:'values',text,changeCount:1}).changed);
  }
  const row=how==='fill'?1:0, kind=how==='fill'?'text':'number';
  run(rect(0,0),'insertRow');
  store.apply([[1,row+1,'29']]);
  assert.equal(store.kind(1,row+1),kind);
  assert.equal(book.undo(),0);
  assert.equal(book.undo(),0);
  store.apply([[1,row,'30']]);
  assert.equal(store.kind(1,row),kind);
});

test('typed numeric moves do not coerce a replacement identifier or arbitrary text to a number',()=>{
  const {store,sort}=setup('number','12');
  sort();
  for(const text of ['001','1000000000000000128','not measured']) {
    store.apply([[1,0,text]]);
    assert.equal(store.kind(1,0),'text');
    assert.equal(store.get(1,0),text);
  }
});

test('an unsorted text cell does not change its input rule after two edits',()=>{
  const {store}=setup('number','12');
  store.apply([[1,0,'41'],[1,1,'not measured']]);
  store.apply([[1,0,'42'],[1,1,'45']]);
  assert.equal(store.kind(1,0),'text');
  assert.equal(store.kind(1,1),'number');
});

for(const how of ['sort','fill','clipboard','clear'])test(how+' distinguishes a moved blank from clearing a text value',()=>{
  const {book,store,run,sort}=how==='fill'?setup('text','Void','blank',''):setup('blank','');
  const row=how==='fill'?1:0;
  if(how==='sort')sort();
  if(how==='fill')run(rect(1,0,1,2),'fillDown');
  if(how==='clear')run(rect(1,row),'clearSelection');
  if(how==='clipboard') {
    const cb=new WorksheetClipboard(), text=cb.capture(store,[1],[1],'copied');
    cb.written('copied',1);
    assert.ok(cb.paste(store,worksheetView(store).pasteAt(1,0),{mode:'values',text,changeCount:1}).changed);
  }
  assert.equal(store.kind(1,row),'blank');
  store.apply([[1,row,'12']]);
  assert.equal(store.kind(1,row),how==='clear'?'text':'number');
  assert.equal(book.undo(),0);
  assert.equal(book.undo(),0);
  assert.equal(store.kind(1,row),'text');
  assert.equal(book.redo(),0);
  store.apply([[1,row,'13']]);
  assert.equal(store.kind(1,row),how==='clear'?'text':'number');
});
