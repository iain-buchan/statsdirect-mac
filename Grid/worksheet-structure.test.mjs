import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {worksheetAction,prepareShift} from './worksheet-actions.mjs';
import {MAX_ROWS,MAX_COLS} from './store.mjs';
const rect=(x=1,y=1,width=1,height=1)=>({current:{cell:[x,y],range:{x,y,width,height}},rows:[],columns:[]});
const cells=[['A','B','C'],['11','12','13'],['21','22','23'],['31','32','33']].flatMap((row,r)=>row.map((text,col)=>({col,row:r,text,kind:r?'number':'text'})));
function make(extra={}) {
  const w=new WorkbookStore();
  w.load({name:'Book',id:'source',sheets:['Study','Other'].map(name=>({name,cells,rows:100,columns:4,headerRow:true,...extra}))});
  return w;
}
const action=(w,name,opts={},sel=rect(),i=0)=>worksheetAction(w,i,sel,name,opts);
const matrix=s=>Array.from({length:5},(_,r)=>Array.from({length:5},(_,c)=>s.get(c,r)));
for (const [name,direction,kind,expected] of [
 ['insertRow',null,'insertRows',['','','','12']],
 ['deleteRow',null,'deleteRows',['21','22','23','32']],
 ['insertColumn',null,'insertColumns',['11','','12','']],
 ['deleteColumn',null,'deleteColumns',['11','13','','23']],
 ['insertCells','down','down',['11','','13','12']],
 ['insertCells','right','right',['11','','12','22']],
 ['deleteSpecial','up','up',['11','22','13','32']],
 ['deleteSpecial','left','left',['11','13','','22']]
]) test(name+' '+kind+' moves loaded cells, patches, metadata and survives Undo and Redo',()=>{
  const w=make(), s=w.sheets[0].store;
  s.apply([[2,3,'123']]); s.comments.set('2,3',{text:'note',visible:false});
  const before=matrix(s),opts={direction};
  const proposed=prepareShift(w,0,rect(),name,opts);
  assert.deepEqual(matrix(s),before);
  assert.equal(proposed.worksheetEdits[0].shifts[0].kind,kind);
  assert.ok(action(w,name,opts).changed);
  assert.deepEqual([s.get(0,1),s.get(1,1),s.get(2,1),s.get(1,2)],expected);
  const after=matrix(s);
  assert.equal(w.export().sheets[0].cells.length,1);
  assert.equal(w.undo(),0);
  assert.deepEqual(matrix(s),before);
  assert.equal(s.comments.get('2,3').text,'note');
  assert.equal(w.redo(),0); assert.deepEqual(matrix(s),after);
});
test('a new tab is inserted before the current one and can be undone across sheets',()=>{
  const w=make(),s=w.sheets[0];
  const added=action(w,'insertSheet');
  assert.equal(added.sheetIndex,0);assert.equal(w.sheets[1],s);
  assert.equal(w.worksheetEdits()[0].sourceName,null);
  assert.equal(w.undo(),0);assert.equal(w.sheets[0],s);
  assert.equal(w.redo(),0);assert.equal(w.sheets[1],s);
});
test('rename preserves identity, validates Excel name, cannot change protected structure',()=>{
  const w=make(), s=w.sheets[0];
  for(const name of ['other','Bad/Name','',"'A",'x'.repeat(32)])assert.throws(()=>action(w,'renameSheet',{name}));
  action(w,'renameSheet',{name:"Study's first visit"});
  assert.equal(w.sheets[0],s);assert.equal(w.worksheetEdits()[0].sourceName,'Study');
  assert.equal(w.undo(),0);assert.equal(s.name,'Study');
  assert.equal(w.redo(),0);assert.equal(s.name,"Study's first visit");
  w.structureProtected=true;
  for(const cmd of ['insertSheet','deleteSheet','renameSheet'])assert.throws(()=>action(w,cmd,{confirmed:true,name:'Y'}));
});
test('Delete sheet requires consent, clears history and protects final visible tab',()=>{
  const w=make();w.sheets[1].store.apply([[3,0,'note']]);
  assert.throws(()=>action(w,'deleteSheet'));
  action(w,'deleteSheet',{confirmed:true});
  assert.equal(w.sheets[0].name,'Other');assert.equal(w.undo(),-1);
  assert.throws(()=>action(w,'deleteSheet',{confirmed:true}));
});
test('lock applies to programmatic writes and Undo and cannot defeat a password',()=>{
  const w=make(),s=w.sheets[0].store;
  s.apply([[3,0,'note']]);action(w,'lockSheet');assert.equal(w.undo(),-1);
  assert.throws(()=>s.paste(0,0,'text'),/locked/);assert.throws(()=>action(w,'insertColumn'),/locked/);
  assert.equal(s.paired(0,1).before.length,3);
  action(w,'lockSheet');assert.equal(w.undo(),0);
  assert.throws(()=>action(make({locked:true,lockProtected:true}),'lockSheet'));
});
test('visibility follows row/column insert and delete, restored on Undo',()=>{
  const w=make({hiddenSpans:[{first:2,last:2,columns:false}]});
  action(w,'insertRow'); assert.equal(w.sheets[0].hiddenSpans[0].first,3);
  action(w,'deleteRow');assert.equal(w.sheets[0].hiddenSpans[0].first,2);
  w.undo();assert.equal(w.sheets[0].hiddenSpans[0].first,3);
});
test('refuse entire height and width, off-sheet moves, splitting merged or array cells, unchanged history',()=>{
  const w=make({cells:[...cells,{col:0,row:MAX_ROWS-1,text:'last',kind:'text'},{col:MAX_COLS-1,row:4,text:'end',kind:'text'}]});
  assert.throws(()=>action(w,'insertRow',{},rect(0,0,1,MAX_ROWS)),/height/);
  assert.throws(()=>action(w,'insertColumn',{},rect(0,0,MAX_COLS,1)),/width/);
  assert.throws(()=>action(w,'insertRow'),/room|last/); assert.throws(()=>action(w,'insertColumn'),/room|last/);
  for(const key of ['mergedRegions','formulaRegions'])assert.throws(()=>action(make({[key]:[{firstRow:0,lastRow:1,firstColumn:1,lastColumn:2}]}),'insertRow'));
  assert.equal(w.undo(),-1);
});
for(const [cmd,expected] of [['fillDown','11'],['fillRight','21'],['clearSelection','']])test(cmd+' one step across a physical block including a hidden row',()=>{
  const w=make({hiddenSpans:[{first:3,last:3}]}),s=w.sheets[0].store;
  const prior=matrix(s);
  assert.equal(action(w,'inspect',{},rect(0,1,2,3)).physicalGaps,true);
  assert.throws(()=>action(w,cmd,{},rect(0,1,2,3)),/hidden/);
  action(w,cmd,{confirmed:true},rect(0,1,2,3));
  assert.equal(s.get(cmd==='fillDown'?0:1,2),expected);
  assert.equal(s.get(1,3),cmd==='fillDown'?'12':cmd==='fillRight'?'31':''); assert.equal(w.undo(),0);
  assert.deepEqual(matrix(s),prior);assert.equal(w.redo(),0);
});
test('Go To uses Excel letters, refuses gaps and invalid references and never edits the workbook',()=>{
  const w=make({hiddenSpans:[{first:2,last:2,columns:false}]});
  const go=address=>action(w,'goToCell',{address});
  assert.deepEqual(go(' $c$4 ').cell,[2,3]);
  for (const invalid of ['A0','A3','1','B5:B9','XFE1','A1048577','C9x','C01','A999999'])assert.throws(()=>go(invalid));
  action(w,'lockSheet');assert.deepEqual(go('A1').cell,[0,0]);
  assert.equal(w.sheets[0].store.undoStack.length,0);
});
test('whole and partial shifts share one timeline with analysis output and 50-step Undo',()=>{
  const w=make(),s=w.sheets[0].store;
  for(let i=0;i<26;i++) {
    s.apply([[1,0,'output']],100,s.columns.length+1,[{col:1,count:1}]);
    action(w,'insertRow');
  }
  assert.equal(s.shifts.length,52);assert.equal(s.inserts.length,26);
  for(let i=0;i<50;i++) assert.equal(w.undo(),0);
  assert.equal(w.undo(),-1);assert.equal(s.shifts.length,2);assert.equal(s.inserts.length,1);
  for(let i=0;i<50;i++) assert.equal(w.redo(),0);
  assert.equal(s.get(27,27),'12');
});
test('inserting a tab and locking it prevents deletion by Undo',()=>{
  const w=make(); action(w,'insertSheet'); action(w,'lockSheet');
  assert.equal(w.undo(),-1);assert.equal(w.sheets.length,3);
  action(w,'lockSheet');assert.equal(w.undo(),0);
});
test('a merged block and array remain intact on fill and clear rejection',()=>{
  for(const key of ['mergedRegions','formulaRegions'])for(const command of ['fillDown','fillRight','clearSelection']){
    const w=make({[key]:[{firstRow:1,lastRow:2,firstColumn:0,lastColumn:1}]});
    assert.throws(()=>action(w,command,{},rect(0,1,2,3)));
    assert.equal(w.undo(),-1);
  }
});
test('no partial paste, sparse merge edits or missing Undo when a later cell is protected',()=>{
  const w=make({mergedRegions:[{firstColumn:1,lastColumn:2,firstRow:5,lastRow:9}]}), s=w.sheets[0].store;
  s.apply([[3,1,'original']]);
  const before=matrix(s), count=s.undoStack.length;
  for(const [col,row] of [[2,5],[1,6],[2,9]]) {
    assert.throws(()=>s.apply([[3,1,'changed'],[col,row,'would be lost']]), /merged/);
    assert.deepEqual(matrix(s),before);
    assert.equal(s.undoStack.length,count);
  }
  assert.ok(s.apply([[1,5,'top left']]));
  assert.equal(w.undo(),0);
  assert.equal(w.undo(),0);
  assert.equal(s.get(3,1),'');
});
test('inverse partial shifts never allocate ghost columns on repeated redo or lose provenance',()=>{
  const w=make(),s=w.sheets[0].store;
  const start=s.cols.length;
  action(w,'deleteSpecial',{direction:'left'});
  for(let i=0;i<30;i++){
    w.undo();assert.equal(s.cols.length,start);assert.equal(s.get(1,1),'12');
    w.redo();assert.equal(s.get(1,1),'13');
  }
  w.undo();
  assert.equal(w.export().sheets[0].cells.length,0);
});
test('edited content near Excel edges retains its pending clear across rejected shifts',()=>{
  const w=make(), s=w.sheets[0].store;
  s.setLoaded([{col:0,row:MAX_ROWS-1,text:'tail',kind:'text'}]);
  s.apply([[0,MAX_ROWS-1,'']]);
  assert.throws(()=>action(w,'insertRow'),/last row/);
  assert.equal(w.undo(),0);assert.equal(s.get(0,MAX_ROWS-1),'tail');
});
test('a full-height 16-column fill is refused before changing the first cell',()=>{
  const w=make({columns:16}),s=w.sheets[0].store;
  s.rows=MAX_ROWS;
  const before=matrix(s);
  assert.throws(()=>action(w,'fillDown',{},rect(0,0,16,MAX_ROWS)),/smaller/);
  assert.deepEqual(matrix(s),before);assert.equal(w.undo(),-1);
});
test('a late failed result write rolls back previous columns, insertions, layout and history',()=>{
  const w=make(),s=w.sheets[0].store;
  s.apply([[1,1,'previous']]);
  const before=matrix(s), count=s.undoStack.length, version=s.version;
  const old=s.cols[2].write;
  let once=true;
  s.cols[2].write=function(...args) {
    old.apply(this,args);
    if(once){once=false;throw new Error('synthetic late refusal');}
  };
  assert.throws(()=>s.apply([[0,1,'100'],[2,1,'200'],[3,1,'300']],100,5,[{col:2,count:1}]),/late refusal/);
  assert.deepEqual(matrix(s),before);assert.equal(s.shifts.length,0);assert.equal(s.columns.length,4);
  assert.equal(s.undoStack.length,count);assert.equal(s.version,version);
  assert.equal(w.export().sheets[0].cells.length,1);
  assert.equal(w.undo(),0);assert.equal(s.get(1,1),'12');
});
test('whole axis shifts keep the loaded and edited freeze positions in step with Excel',()=>{
  const w=make({freeze:{col:1,row:2}}),s=w.sheets[0].store;
  action(w,'insertRow',{},rect(0,0,1,2));
  assert.deepEqual(s.freeze,{col:1,row:4});assert.deepEqual(s.freeze,s.initialFreeze);
  action(w,'deleteColumn',{},rect(0,0));assert.deepEqual(s.freeze,{col:0,row:4});
  w.undo();w.undo();assert.deepEqual(s.freeze,{col:1,row:2});
  s.apply([[0,5,'result']],100,5,[{col:0,count:1}]);
  assert.deepEqual(s.freeze,{col:2,row:2});w.undo();assert.deepEqual(s.freeze,{col:1,row:2});
});
test('analysis insertion on an expanded merge refuses subordinate writes at the new address',()=>{
  const w=make({mergedRegions:[{firstRow:5,lastRow:6,firstColumn:1,lastColumn:2}]}), s=w.sheets[0].store;
  assert.throws(()=>s.apply([[2,5,'lost']],100,5,[{col:2,count:1}]),/merged/);
  assert.equal(w.undo(),-1);
  s.apply([[2,7,'permitted']],100,5,[{col:2,count:1}]);
  assert.deepEqual(s.mergedRegions,[{firstRow:5,lastRow:6,firstColumn:1,lastColumn:3}]);
  w.undo();assert.equal(s.mergedRegions[0].lastColumn,2);
});
test('an early edit after a shift cannot truncate a distant value on CSV export or acquisition',()=>{
  const w=make({cells:[{row:9,col:0,text:'tail',kind:'text'}]}),s=w.sheets[0].store;
  action(w,'insertRow',{},rect(0,3));
  s.apply([[0,1,'early']]); // without an intervening usedRows() call
  assert.equal(s.columnUsedRows(0),11);
  assert.equal(s.usedRows(),11);
  assert.ok(s.csv().includes('tail'));
  w.undo();w.undo();s.apply([[0,1,'again']]);
  assert.equal(s.usedRows(),10);assert.ok(s.csv().includes('tail'));
});

for (const [direction,columns] of [['down',false],['up',false],['left',true],['right',true]]) {
  test(direction+' cannot shift hidden values into a visible cell, including after selection review',()=>{
    const w=make({hiddenSpans:[{first:2,last:2,columns}]}), s=w.sheets[0].store;
    const command=['down','right'].includes(direction)?'insertCells':'deleteSpecial';
    const sel=rect(1,1), initial=matrix(s);
    assert.throws(()=>prepareShift(w,0,sel,command,{direction}), /hidden/);
    assert.throws(()=>action(w,command,{direction},sel),/hidden/);
    assert.deepEqual(initial,matrix(s));assert.equal(w.undo(),-1);
    assert.ok(action(w,command,{direction},rect(columns?3:1,columns?1:3)).changed);
    assert.equal(w.undo(),0);assert.deepEqual(initial,matrix(s));
  });
}
for(const [cmd,columns] of [['fillDown',false],['fillRight',true]]) {
  test(cmd+' cannot expose a hidden first cell even when overwriting a gap is confirmed',()=>{
    const w=make({hiddenSpans:[{first:0,last:0,columns}]}),s=w.sheets[0].store, before=matrix(s);
    const sel=columns?{columns:[],rows:[1]}:{columns:[1],rows:[]};
    assert.throws(()=>action(w,cmd,{confirmed:true},sel),/hidden/);
    assert.deepEqual(matrix(s),before);
    assert.equal(w.undo(),-1);
  });
}
