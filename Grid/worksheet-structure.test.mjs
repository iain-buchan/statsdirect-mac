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
test('rows and columns hidden to the end of the sheet stay hidden, as in Excel',()=>{
  const last={rows:MAX_ROWS-1,columns:MAX_COLS-1};
  const w=make({hiddenSpans:[{columns:true,first:4,last:last.columns},{columns:false,first:9,last:last.rows}]});
  const s=w.sheets[0], spans=()=>s.hiddenSpans.map(x=>[!!x.columns,x.first,x.last]);
  action(w,'deleteColumn');assert.deepEqual(spans(),[[true,3,last.columns],[false,9,last.rows]]);
  action(w,'deleteRow');assert.deepEqual(spans(),[[true,3,last.columns],[false,8,last.rows]]);
  action(w,'insertColumn');action(w,'insertRow');assert.deepEqual(spans(),[[true,4,last.columns],[false,9,last.rows]]);
  for(let i=0;i<4;i++)w.undo();
  assert.deepEqual(spans(),[[true,4,last.columns],[false,9,last.rows]]);
  // Hidden columns at both sides of the deletion, and a deletion of all of them.
  action(w,'deleteColumn',{},rect(3,1,3,1));assert.deepEqual(spans()[0],[true,3,last.columns]);w.undo();
  action(w,'deleteColumn',{},rect(4,1,MAX_COLS-4,1));assert.deepEqual(spans(),[[false,9,last.rows]]);
});
test('a new column takes the width and look on its left, as the saved file does, but not the number format',()=>{
  const id={columns:true,first:1,last:1}, look={bold:true,background:'#ffee00'};
  const w=make({widths:[{col:0,width:24},{col:1,width:31}],hiddenSpans:[id],styles:[
    {col:0,row:1,bold:true,fillColor:'#ffee00',numberFormat:'dd/mm/yyyy'},{col:0,row:2,numberFormat:'dd/mm/yyyy'},{col:1,row:1,italic:true}]});
  const s=w.sheets[0].store;
  const state=()=>structuredClone([s.widths,s.initialWidths,s.formats,s.initialFormats,s.hiddenSpans]), before=state();
  const same=()=>{const [edit]=w.worksheetEdits();assert.equal(edit.widths,undefined);assert.equal(edit.styles,undefined);};
  action(w,'insertColumn',{},rect(1,0));
  assert.deepEqual([0,1,2,3].map(c=>s.widths.get(c)),[24,24,31,undefined]);
  assert.deepEqual([s.formats.get('1,1'),s.formats.has('1,2'),s.formats.get('2,1')],[look,false,{italic:true}]);
  same();   // The writer of the file gives the new column the same, so nothing is sent for it.
  const after=state();
  w.undo();assert.deepEqual(state(),before);w.redo();assert.deepEqual(state(),after);w.undo();
  // After a hidden column: its look and width, but in view. Before the first column: nothing.
  action(w,'insertColumn',{},rect(2,0));
  assert.deepEqual([s.widths.get(2),s.formats.get('2,1')],[31,{italic:true}]);assert.deepEqual(s.hiddenSpans,[id]);same();
  w.undo();action(w,'insertColumn',{},rect(0,0));
  assert.deepEqual([s.widths.get(0),s.formats.has('0,1'),s.widths.get(1)],[undefined,false,24]);same();w.undo();
  // What this session changed on the left goes with the new column in the file too.
  s.widths.set(0,40);
  action(w,'formatCells',{format:{color:'#aa0000',numberFormat:'0%'}},rect(0,1));
  action(w,'insertColumn',{},rect(1,0,2));
  const [edit]=w.worksheetEdits();
  assert.deepEqual(edit.widths,[0,1,2].map(col=>({col,width:40})));
  assert.deepEqual(edit.styles,[{col:0,row:1,fontColor:'#aa0000',numberFormat:'0%'},{col:1,row:1,fontColor:'#aa0000'},{col:2,row:1,fontColor:'#aa0000'}]);
  // Columns that an analysis puts beside its data are inserted in the same way.
  const other=make({widths:[{col:0,width:24}],styles:[{col:0,row:1,bold:true,numberFormat:'0%'}]}),o=other.sheets[0].store;
  o.apply([[1,1,'0.5']],100,5,[{col:1,count:1}]);
  assert.deepEqual([o.widths.get(1),o.formats.get('1,1')],[24,{bold:true}]);
  other.undo();assert.deepEqual([o.widths.get(1),o.formats.has('1,1')],[undefined,false]);
});
test('the number of formula cells follows deletions, other worksheets and Undo',()=>{
  const w=new WorkbookStore(), formulas=[{col:3,row:1,text:'25',kind:'number',formula:'=B2+C2'},{col:3,row:2,text:'45',kind:'number',formula:'=B3+C3'}];
  w.load({name:'Book',id:'source',formulaCount:3,sheets:[['Study',formulas],['Other',formulas.slice(1)]].map(([name,more])=>
    ({name,cells:[...cells,...more],rows:100,columns:4,headerRow:true}))});
  assert.equal(w.formulaCells,3);
  action(w,'deleteRow',{},rect(0,1));assert.equal(w.formulaCells,2);
  action(w,'deleteColumn',{},rect(3,0),1);assert.equal(w.formulaCells,1);
  w.undo();w.undo();assert.equal(w.formulaCells,3);
  assert.equal(w.formulaCount,3);
  assert.equal(make().formulaCells>0,false);
});
test('refuse entire height and width, off-sheet moves, splitting merged or array cells, unchanged history',()=>{
  const w=make({cells:[...cells,{col:0,row:MAX_ROWS-1,text:'last',kind:'text'},{col:MAX_COLS-1,row:4,text:'end',kind:'text'}]});
  assert.throws(()=>action(w,'insertRow',{},rect(0,0,1,MAX_ROWS)),/height/);
  assert.throws(()=>action(w,'insertColumn',{},rect(0,0,MAX_COLS,1)),/width/);
  assert.throws(()=>action(w,'insertRow'),/room|last/); assert.throws(()=>action(w,'insertColumn'),/room|last/);
  const block=[{firstRow:0,lastRow:1,firstColumn:1,lastColumn:2}];
  assert.throws(()=>action(make({formulaRegions:block}),'insertRow'),/array formula/);
  assert.throws(()=>action(make({formulaRegions:block}),'deleteRow'),/array formula/);
  for(const direction of ['down','right'])assert.throws(()=>action(make({mergedRegions:block}),'insertCells',{direction}),/merged/);
  for(const direction of ['up','left'])assert.throws(()=>action(make({mergedRegions:block}),'deleteSpecial',{direction}),/merged/);
  assert.equal(w.undo(),-1);
});
test('whole rows and columns stretch and shrink merged cells, and Undo restores them',()=>{
  const block={firstRow:1,lastRow:2,firstColumn:1,lastColumn:3};
  for(const [command,selection,expected] of [
    ['insertRow',rect(0,2),[{...block,lastRow:3}]], ['insertRow',rect(0,1),[{...block,firstRow:2,lastRow:3}]],
    ['insertRow',rect(0,3),[block]], ['insertColumn',rect(2,0,2,1),[{...block,lastColumn:5}]],
    ['deleteRow',rect(0,1),[{...block,lastRow:1}]], ['deleteRow',rect(0,0,1,2),[{...block,firstRow:0,lastRow:0}]],
    ['deleteRow',rect(0,1,1,2),[]], ['deleteColumn',rect(0,0,2,1),[{...block,firstColumn:0,lastColumn:1}]],
    ['deleteColumn',rect(1,0,3,1),[]]]) {
    const w=make({mergedRegions:[block]}),s=w.sheets[0].store;
    action(w,command,{},selection);
    assert.deepEqual(s.mergedRegions,expected,command);
    w.undo();assert.deepEqual(s.mergedRegions,[block]);
  }
  const single=make({mergedRegions:[{firstRow:1,lastRow:2,firstColumn:1,lastColumn:1}]});
  action(single,'deleteRow',{},rect(0,1));
  assert.deepEqual(single.sheets[0].store.mergedRegions,[],'one cell is no longer merged');
});
test('rows, columns and cells with formulas can be deleted, and Undo brings the formulas back',()=>{
  const with_=()=>make({cells:[...cells,{col:3,row:1,text:'25',kind:'number',formula:'=B2+C2'},{col:3,row:2,text:'45',kind:'number',formula:'=B3+C3'}]});
  for(const [command,options,selection] of [['deleteRow',{},rect(0,1)],['deleteColumn',{},rect(3,0)],
    ['deleteSpecial',{direction:'up'},rect(3,1)],['deleteSpecial',{direction:'left'},rect(3,1)]]) {
    const w=with_(),s=w.sheets[0].store;
    action(w,command,options,selection);
    assert.notEqual(s.formula(3,1),'=B2+C2',command);
    w.undo();
    assert.equal(s.formula(3,1),'=B2+C2');assert.equal(s.get(3,1),'25');assert.equal(s.formula(3,2),'=B3+C3');
  }
  const array={firstRow:1,lastRow:2,firstColumn:3,lastColumn:3};
  const w=make({formulaRegions:[array]}),s=w.sheets[0].store;
  assert.throws(()=>action(w,'deleteRow',{},rect(0,2)),/array formula/);
  action(w,'deleteRow',{},rect(0,1,1,2));
  assert.deepEqual(s.formulaRegions,[],'an array formula goes with all its cells');
  w.undo();assert.deepEqual(s.formulaRegions,[array]);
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
  for (const invalid of ['A0','A3','1','B5:B9','XFE1','A1048577','C9x','C01','A9999999'])assert.throws(()=>go(invalid));
  const s=w.sheets[0].store, used=s.usedRows();
  assert.equal(go('d100').grown,false);
  const far=go('$H$500');
  assert.deepEqual([far.cell,far.grown,far.changed,s.rows,s.columns.length,s.usedRows()],[[7,499],true,undefined,500,8,used]);
  assert.deepEqual(go('XFD1048576').cell,[MAX_COLS-1,MAX_ROWS-1]);
  assert.equal(w.export().sheets[0].cells.length,0);assert.equal(w.worksheetEdits(),undefined);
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
test('a merged block and array remain intact when a fill is refused, and only a merged block can be cleared',()=>{
  for(const key of ['mergedRegions','formulaRegions'])for(const command of ['fillDown','fillRight','clearSelection']){
    if(key==='mergedRegions' && command==='clearSelection')continue;
    const w=make({[key]:[{firstRow:1,lastRow:2,firstColumn:0,lastColumn:1}]});
    assert.throws(()=>action(w,command,{},rect(0,1,2,3)),/merged|read-only/);
    assert.equal(w.undo(),-1);
  }
  const title={firstRow:0,lastRow:0,firstColumn:0,lastColumn:2};
  const w=make({cells:[{col:0,row:0,text:'Title',kind:'text'}],mergedRegions:[title]}),s=w.sheets[0].store;
  assert.ok(action(w,'clearSelection',{},rect(0,0,3,1)).changed);
  assert.equal(s.get(0,0),'');assert.deepEqual(s.mergedRegions,[title]);
  assert.equal(w.undo(),0);assert.equal(s.get(0,0),'Title');
});
test('Fill copies each value with its format, not its comment, and undoes both together',()=>{
  const w=make({styles:[{col:1,row:1,bold:true,numberFormat:'0.00'},{col:2,row:2,italic:true}],comments:[{col:1,row:1,text:'note',visible:false}]}),s=w.sheets[0].store;
  const before=[matrix(s),new Map(s.formats)];
  assert.ok(action(w,'fillDown',{},rect(1,1,2,3)).changed);
  assert.deepEqual([1,2,3].map(r=>[s.get(1,r),s.get(2,r)]),[['12','13'],['12','13'],['12','13']]);
  for(const r of [2,3])assert.deepEqual([s.formats.get('1,'+r),s.comments.has('1,'+r)],[{bold:true,numberFormat:'0.00'},false]);
  assert.deepEqual(s.formats.get('2,2'),{reset:true});
  const edit=w.worksheetEdits()[0];
  assert.deepEqual(edit.styles.map(e=>[e.col,e.row,e.bold,e.reset]),[[2,2,undefined,true],[1,2,true,undefined],[1,3,true,undefined]]);
  assert.equal(w.undo(),0);assert.deepEqual([matrix(s),new Map(s.formats)],before);
  assert.equal(w.redo(),0);assert.equal(s.get(1,3),'12');
  const omitted=make({stylesOmitted:true,styles:[{col:1,row:1,bold:true}]});
  const result=action(omitted,'fillDown',{},rect(1,1,1,2));
  assert.match(result.message,/values only/);assert.equal(omitted.sheets[0].store.formats.has('1,2'),false);
});
test('with one row or column selected, Fill copies from the row above or the column to the left',()=>{
  const w=make(),s=w.sheets[0].store;
  assert.ok(action(w,'fillDown',{},rect(0,3,3,1)).changed);
  assert.deepEqual([0,1,2].map(c=>s.get(c,3)),['21','22','23']);
  assert.ok(action(w,'fillRight',{},rect(2,1,1,2)).changed);
  assert.deepEqual([s.get(2,1),s.get(2,2)],['12','22']);
  for(const [name,sel] of [['fillDown',rect(0,0,3,1)],['fillRight',rect(0,1,1,3)]]) {
    const result=action(w,name,{},sel);
    assert.equal(result.changed,false);assert.match(result.message,/Nothing|no row above|no column to the left/);
  }
  const hidden=make({hiddenSpans:[{first:2,last:2}]});
  assert.throws(()=>action(hidden,'fillDown',{},rect(0,3,3,1)),/source is hidden/);
});
test('formula results hold until a value or the place of a cell changes, and return with Undo',()=>{
  const formula=(text,extra={})=>({col:2,row:3,text:'33',kind:'number',formula:text,...extra});
  const book=(text,extra)=>make({cells:[...cells.filter(c=>c.col!==2||c.row!==3),formula(text)],...extra});
  const run=(w,...args)=>{if(action(w,...args).changed)w.changed();return w.sheets.at(-1).store.formulaUnavailable(2,3);};
  for(const [name,opts,sel] of [['hideRows',{}],['hideColumns',{}],['freezePanes',{}],['formatCells',{format:{bold:true}}],['insertComment',{text:'Check'}],
      ['sheetSettings',{gridLines:false,headings:true}],['defaultFont',{fontName:'Arial',fontSize:12}],['autoFitWidth',{widths:[{col:1,width:20}]}],
      ['renameSheet',{name:'Trial'}],['insertSheet',{}],['lockSheet',{}],['autoFilter',{column:0,mode:'equals',query:'21',header:true},rect(0,0,3,4)]])
    assert.equal(run(book('A4+B4'),name,opts,sel),false,name);
  for(const [name,opts,sel] of [['insertRow',{}],['deleteColumn',{}],['insertCells',{direction:'down'}],['clearSelection',{}],['fillDown',{},rect(0,1,2,2)],
      ['replace',{query:'11',replacement:'7',all:true}],['sort',{key:0,descending:true},rect(0,1,2,3)]]) {
    const w=book('A4+B4');
    assert.equal(run(w,name,opts,sel),true,name);
    assert.equal(w.undo(),0);w.changed();
    assert.equal(w.sheets[0].store.formulaUnavailable(2,3),false,name+' undone');
    assert.equal(w.redo(),0);w.changed();
    assert.equal(w.sheets[1].store.formulaUnavailable(2,3),true,name+' redone');
  }
  // Only these functions leave hidden rows out.
  for(const text of ['SUBTOTAL(109,C2:C3)','1+aggregate (9,5,C2:C3)']) {
    const w=book(text);
    assert.equal(run(w,'hideColumns',{}),false);
    assert.equal(run(w,'hideRows',{}),true);
    w.undo();w.changed();assert.equal(w.sheets[0].store.formulaUnavailable(2,3),false);
  }
  assert.equal(run(book('SUBTOTALS+1'),'hideRows',{}),false);
});
test('deleting a worksheet leaves formula results usable unless a formula may read it',()=>{
  const book=text=>make({cells:[...cells,{col:3,row:1,text:'5',kind:'number',formula:text}]});
  for(const [text,read] of [['A2+B2',false],['Other!A2',false],['SUM(\'Other\'!$A$2:$B$4)*1E3',false],['"Study!A1"&A2',false],['IF(A2>1,TRUE,NA())',false],['[1]Study!A1',false],
      ['Study!A2',true],['SUM(study!A2:A4)',true],["'Study'!A2",true],['SUM(Study:Other!A2)',true],['INDIRECT("Study!A2")',true],['Rate*A2',true],['SUM(Table1[Dose])',true]]) {
    const w=book(text);
    if(action(w,'deleteSheet',{confirmed:true}).changed)w.changed();
    assert.equal(w.sheets[0].name,'Other');
    assert.equal(w.sheets[0].store.formulaUnavailable(3,1),read,text);
  }
  const renamed=book('Study!A2');
  action(renamed,'renameSheet',{name:'Trial'});action(renamed,'deleteSheet',{confirmed:true});renamed.changed();
  assert.equal(renamed.sheets[0].store.formulaUnavailable(3,1),true);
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

import {columnValues, checkColumnData} from './analysis-source.mjs';
import {worksheetRImport} from './worksheet-r.mjs';
import {tutorData} from './tutor-data.mjs';
for (const [text,command,opts] of [
  ['_xlfn.SHEET()','insertSheet',{}],
  ['_xlfn.SHEETS()','deleteSheet',{confirmed:true}],
  ['INDIRECT("Study!A2")','renameSheet',{name:'Later'}],
  ['SUM(Amt)','deleteSheet',{confirmed:true}],
  ['SUM(Tbl[ID])','deleteSheet',{confirmed:true}],
  ['CELL("width",Study!A2)','autoFitWidth',{widths:[{col:0,width:35}]}],
  ['CELL("format",Study!B2)','formatCells',{format:{numberFormat:'0.00'}}],
  ['CELL("filename",Study!B2)','renameSheet',{name:'Later'}]
]) test('recheck '+text+' after '+command+' before analysis, Export to R and AI',()=>{
  const w=make({cells:[...cells,{col:3,row:1,text:'5',kind:'number',formula:text}]});
  const other=w.sheets[1];
  const read=()=>checkColumnData(columnValues(w,w.sheets.indexOf(other),{columns:[3],first:2,last:2}));
  read();
  assert.ok(action(w,command,opts).changed);w.changed();
  assert.throws(read,/Recalculate/);
  const i=w.sheets.indexOf(other);
  assert.throws(()=>worksheetRImport(w,i,{},'entire'),/recalculate/i);
  assert.equal(tutorData(w,i,{}, {columns:[3],firstRow:2,lastRow:2}).hasStaleFormulas,true);
  if (command!=='deleteSheet') {
    assert.notEqual(w.undo(),-1);w.changed();read();
    assert.notEqual(w.redo(),-1);w.changed();assert.throws(read,/Recalculate/);
  }
});
test('a subtotal in a defined name follows row visibility and Undo, even when the formula contains only the name',()=>{
  const w = new WorkbookStore();
  w.load({name:'Study',id:'source',formulaInputs:{hiddenRows:true,tabs:false,format:false},
    sheets:[{name:'Data',rows:100,columns:4,headerRow:true,cells:[...cells,{col:3,row:2,text:'42',kind:'number',formula:'SUM(Amt)'}]}]});
  assert.ok(action(w,'hideRows').changed); w.changed();
  assert.equal(w.sheets[0].store.formulaUnavailable(3,2),true);
  assert.equal(w.undo(),0); w.changed();
  assert.equal(w.sheets[0].store.formulaUnavailable(3,2),false);
});
