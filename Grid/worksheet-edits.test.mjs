import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import * as edits from './worksheet-edits.mjs';
import {worksheetAction} from './worksheet-actions.mjs';

const rect=(x=0,y=0,width=4,height=8)=>({current:{cell:[x,y],range:{x,y,width,height},rangeStack:[]},rows:[],columns:[]});
const base=[
  ['Key','Hidden','Name','Order','Unrelated'],
  [10,'H1','AA',1,91],
  [13,'hidden','secret',1,92],
  [2,'H3','bb',2,93],
  [10,'H4','zz',3,94],
  [null,'H5','empty',4,95],
  [2,'H6','aa',4,96],
  [2,'H7','AA',5,97]
];
function setup(opts={},data=base) {
  const book=new WorkbookStore();
  const cells=data.flatMap((values,row)=>values.flatMap((v,col)=>v===null?[]:[{row,col,text:String(v),kind:typeof v==='number'?'number':'text'}]));
  book.load({name:'Book',backed:true,sheets:[{name:'Data',rows:100,columns:5,headerRow:true,cells,
      hiddenSpans:[{first:2,last:2},{first:1,last:1,columns:true}],...opts}]});
  const store=book.sheets[0].store;
  const apply=(kind,options,selection)=>worksheetAction(book,0,selection,kind,options);
  const sort=(opts={},sel=rect())=>apply('sort',{key:0,descending:false,header:true,...opts},sel);
  const replace=(opts={},sel=rect(2,1,1,1))=>apply('replace',{query:'a',replacement:'X',...opts},sel);
  const column=c=>Array.from({length:data.length},(_,i)=>store.get(c,i));
  return {book,store,sort,replace,column};
}
// As on Windows, Sort waits until a row hidden by hand is shown. While a filter is at work every hidden row stays where it is.
// Subject IDs are hidden, but remain part of the block.
const data=[
  ['Key','Subject','Name','Arm','Outside'],
  [30,'N30','thirty','yes',1],
  [50,'N50','fifty','yes',2],
  [15,'N15','fifteen','no',3],
  [10,'N10','ten','yes',4],
  [20,'N20','twenty','yes',5]
];
const idColumn={first:1,last:1,columns:true}, manual={first:2,last:2};
const block=()=>rect(0,0,4,data.length);
const filter=book=>worksheetAction(book,0,block(),'autoFilter',{column:3,mode:'equals',query:'yes',header:true});
for (const [label,selection] of [['cells',block()],['column headers',{columns:[0,1,2,3],rows:[]}],
    ['row headers',{columns:[],rows:[0,1,2,3,4,5]}]]) {
  test('Sort names a row hidden by hand in '+label+', and sorts once it is shown',()=>{
    const {book,store,sort,column}=setup({},data);
    const initial=book.export(), revision=store.version;
    for (const options of [{},{confirmed:true},{header:false}]) {
      assert.throws(()=>sort(options,selection),{message:'Row 3 is hidden, so this block cannot be sorted. '+
        'To show it, cancel, choose Unhide under Row in the Worksheet menu, then sort again.'});
      assert.deepEqual(book.export(),initial);
      assert.equal(store.version,revision);
      assert.equal(store.visibilityRevision??0,0);
    }
    worksheetAction(book,0,selection,'unhideRows');
    assert.equal(sort({},selection).changed,true);
    assert.deepEqual(column(1),['Subject','N10','N15','N20','N30','N50']);
  });
  for (const filtered of [false,true]) test('Sort moves hidden IDs with their rows in '+label+', filtered='+filtered,()=>{
    const {book,store,sort,column}=setup({hiddenSpans:[idColumn],comments:[{col:1,row:2,text:'Subject N50',visible:false}],
      styles:[{col:1,row:2,bold:true}]},data);
    if (filtered) filter(book);
    const initial=book.export(), previousFilter=store.autoFilter, spans=store.hiddenSpans;
    if (filtered) {
      assert.deepEqual(previousFilter.previousSpans,[idColumn]);
      assert.deepEqual(spans.find(s=>!s.columns),{first:3,last:3,columns:false});
    }
    assert.equal(sort({},selection).changed,true);
    const order=filtered?[0,4,5,3,1,2]:[0,4,3,5,1,2];
    for(let c=0;c<5;c++){
      const expected=c===4&&!selection.rows.length?data:order.map(i=>data[i]);
      assert.deepEqual(column(c),expected.map(row=>String(row[c])));
    }
    assert.equal(store.hiddenSpans,spans);
    assert.equal(store.autoFilter,previousFilter);
    assert.equal(store.comments.get('1,5')?.text,'Subject N50');
    assert.equal(store.formats.get('1,5')?.bold,true);
    const sorted=book.export();
    assert.equal(sort({},selection).changed,false);
    assert.equal(book.undo(),0);
    assert.deepEqual(book.export(),initial);
    assert.equal(store.autoFilter,previousFilter);
    assert.equal(book.redo(),0);
    assert.deepEqual(book.export(),sorted);
    // The rows in view are the same ones, so an answer that was allowed to read them may go on reading them.
    assert.equal(store.visibilityRevision??0,0);
    if (filtered) {
      worksheetAction(book,0,block(),'autoFilter',{clear:true});
      assert.deepEqual(store.hiddenSpans,[idColumn]);
      assert.equal(column(1)[3],'N15');
    }
  });
}
test('With a filter at work a row hidden by hand stays in place too, as on Windows',()=>{
  const {book,store,sort,column}=setup({},data);
  filter(book);
  assert.deepEqual(store.autoFilter.previousSpans,[manual,idColumn]);
  assert.equal(edits.sortBlocked(store,block(),true),'');
  assert.equal(sort({},block()).changed,true);
  assert.deepEqual(column(1),['Subject','N10','N50','N15','N20','N30']);
  assert.equal(store.visibilityRevision??0,0);
});
test('Only hidden columns beside the block with something in its rows are named before a sort',()=>{
  const at=(x,y,width,height)=>({x,y,width,height});
  const {store}=setup({hiddenSpans:[idColumn,{first:4,last:4,columns:true}]});
  assert.deepEqual(edits.hiddenBeside(store,at(2,1,2,7)),['B','E']);
  assert.deepEqual(edits.hiddenBeside(store,at(0,1,4,7)),['E']);
  assert.deepEqual(edits.hiddenBeside(store,at(0,1,5,7)),[]);
  assert.deepEqual(edits.hiddenBeside(store,at(2,20,2,7)),[]);
  assert.deepEqual(edits.hiddenBeside(setup({hiddenSpans:[]}).store,at(2,1,2,7)),[]);
});
test('A hidden ID column moves with its row and cannot be the sort key',()=>{
  const {sort,column,store,book}=setup({hiddenSpans:[idColumn]},data);
  assert.throws(()=>sort({key:1},block()),/visible/i);
  assert.equal(sort({},block()).changed,true);
  assert.deepEqual(column(1),['Subject','N10','N15','N20','N30','N50']);
  assert.equal(store.visibilityRevision??0,0);
  assert.equal(book.undo(),0);
  assert.deepEqual(column(1),data.map(r=>r[1]));
  assert.equal(store.visibilityRevision??0,0);
});
test('Sort names the first three runs of hidden rows, leaves out a hidden heading row, and reads no cell for it',()=>{
  const {store,sort}=setup({hiddenSpans:[{first:0,last:2},idColumn]},data);
  for(const method of ['get','kind','formulaResultSpans'])store[method]=()=>assert.fail('Unexpected '+method);
  assert.match(edits.sortBlocked(store,block()),/^Rows 1 to 3 are hidden, so this block cannot be sorted\. To show them, cancel, /);
  assert.match(edits.sortBlocked(store,block(),true),/^Rows 2 to 3 are hidden,/);
  assert.equal(edits.sortBlocked(store,rect(0,3,4,3),true),'');
  assert.throws(()=>sort({},block()),/^Error: Rows 2 to 3 are hidden,/);
  assert.deepEqual(edits.sortBlock(store,rect(0,1,4,2)),{x:0,y:1,width:4,height:2});   // both hidden: the dialog names them
  store.hiddenSpans=[0].map(first=>({first,last:first}));
  assert.equal(edits.sortBlocked(store,block(),true),'');
  store.hiddenSpans=[{first:1,last:1},{first:3,last:3}];
  assert.match(edits.sortBlocked(store,block()),/^Rows 2 and 4 are hidden,/);
  store.hiddenSpans=[{first:1,last:1},{first:3,last:4},{first:6,last:6},{first:8,last:20},{first:30,last:30}];
  assert.match(edits.sortBlocked(store,rect(0,0,4,90)),/^Rows 2, 4 to 5, 7 and 14 more are hidden,/);
});
for (const restored of [false,true]) test('A filtered row stays where it is, restored='+restored,()=>{
  const options={hiddenSpans:[idColumn]};
  const source=setup(options,data);
  filter(source.book);
  const {store,sort,column}=restored?setup({hiddenSpans:source.store.hiddenSpans,autoFilter:source.store.autoFilter},data):source;
  assert.ok(store.autoFilter);
  assert.equal(edits.sortBlocked(store,block(),true),'');
  assert.equal(sort({},block()).changed,true);
  assert.deepEqual(column(1),['Subject','N10','N20','N15','N30','N50']);
  assert.equal(store.visibilityRevision??0,0);
});
test('Rows that a filter made in Excel hides all stay where they are',()=>{
  const {store,column,sort}=setup({hiddenSpans:[{first:2,last:3},idColumn],filterBlocked:true},data);
  assert.equal(store.filterRowsBlocked,true);
  assert.equal(sort({},block()).changed,true);
  assert.equal(edits.sortBlocked(store,block(),true),'');
  assert.deepEqual(column(1),['Subject','N10','N50','N15','N20','N30']);
  assert.equal(store.visibilityRevision??0,0);
});
for(const what of ['formula','merged','array']) test('Sort refuses '+what+' cells in a hidden ID column atomically',()=>{
  const region={firstColumn:1,lastColumn:1,firstRow:2,lastRow:3};
  const {store,sort,book}=setup({hiddenSpans:[idColumn],mergedRegions:what==='merged'?[region]:[],formulaRegions:what==='array'?[region]:[]},data);
  if(what==='formula')store.cols[1].formula.set(2,'3+4');
  const initial=book.export();
  assert.throws(()=>sort({},block()),/formula|merged/i);
  assert.deepEqual(book.export(),initial);
  assert.equal(store.visibilityRevision??0,0);
  assert.equal(book.undo(),-1);
});
// Existing stability and value-semantics tests use an externally filtered row.
const visibleSubject=opts=>setup({filterBlocked:true,hiddenSpans:[{first:2,last:2},{first:4,last:4,columns:true}],...opts});

for (const descending of [false,true]) test('Sort is stable with blanks last, hidden gaps and untouched cells, descending='+descending,()=>{
  const {book,store,sort,column}=visibleSubject(), initial=book.export();
  assert.ok(sort({descending}).changed);
  assert.deepEqual(column(3),descending?['Order','1','1','3','2','4','5','4']:['Order','2','1','4','5','1','3','4']);
  assert.deepEqual(column(2),descending?['Name','AA','secret','zz','bb','aa','AA','empty']:['Name','bb','secret','aa','AA','AA','zz','empty']);
  assert.deepEqual(column(1),descending?['Hidden','H1','hidden','H4','H3','H6','H7','H5']:['Hidden','H3','hidden','H6','H7','H1','H4','H5']);
  assert.deepEqual(column(4),base.map(r=>String(r[4])));
  assert.equal(store.kind(0,7),'blank');
  assert.equal(store.kind(0,5),'number');
  assert.equal(book.undo(),0);assert.deepEqual(book.export(),initial);
  assert.equal(book.undo(),-1);assert.equal(book.redo(),0);
  assert.equal(sort({descending}).changed,false);
});
test('Sort accepts a sequence of distinct visible keys with independent directions',()=>{
  const {sort,column,book}=visibleSubject();
  sort({keys:[{key:0,descending:false},{key:2,descending:true},{key:3,descending:true}]});
  assert.deepEqual(column(3),['Order','2','1','5','4','3','1','4']);
  book.undo();
  assert.throws(()=>sort({keys:[{key:0},{key:0}]}),/once|distinct|duplicate/i);
  assert.throws(()=>sort({key:4},rect(0,0,5)),/visible/i);
  assert.throws(()=>sort({key:4}),/selection|selected/i);
  assert.equal(book.undo(),-1);
});
test('Sort moves imported styles and comments, including explicit reset, with the data',()=>{
  const {sort,book,store}=visibleSubject({styles:[{col:2,row:1,bold:true}],comments:[{col:2,row:1,text:'keep note',visible:false}]});
  assert.ok(sort().changed);
  assert.equal(store.comments.get('2,5')?.text,'keep note');assert.equal(store.comments.has('2,1'),false);
  assert.equal(store.formats.get('2,5')?.bold,true);
  const edit=book.worksheetEdits()[0];
  assert.ok(edit.styles.some(entry=>entry.row===1 && entry.col===2 && entry.reset===true));
  assert.ok(edit.styles.some(entry=>entry.row===5 && entry.bold===true));
  book.undo();assert.equal(store.formats.get('2,1').bold,true);
  assert.equal(store.comments.get('2,1').text,'keep note');
});
test('Nonadjacent selections refuse to sort without a partial mutation',()=>{
  const {sort,book}=visibleSubject(), sel=rect();
  sel.current.rangeStack=[{x:0,y:10,width:1,height:4}];
  assert.throws(()=>sort({},sel),/one block/i);
  assert.throws(()=>sort({},{columns:[0,2],rows:[]}),/one block/i);
  assert.equal(book.undo(),-1);
});
for(const what of ['formula','merged','array','locked']) test('Sort refuses '+what+' targets atomically',()=>{
  const region={firstColumn:2,lastColumn:3,firstRow:3,lastRow:4};
  const {store,sort,book}=visibleSubject({mergedRegions:what==='merged'?[region]:[],formulaRegions:what==='array'?[region]:[]});
  if (what==='formula') store.cols[2].formula.set(3,'3+4');
  if (what==='locked') store.locked=true;
  const initial=book.export();
  assert.throws(()=>sort(),/formula|merged|locked/i);
  assert.deepEqual(book.export(),initial);assert.equal(book.undo(),-1);
});
test('Skipped formula and hidden values never enter the sort keys or change',()=>{
  const {store,sort,column}=visibleSubject();
  store.cols[2].formula.set(2,'3+4');
  store.cols[0].formula.set(0,'3+5');
  store.cols[4].formula.set(3,'3+6');
  const get=store.get.bind(store);
  store.get=(c,r)=>{assert.ok(c!==4 && r!==2 && r!==0);return get(c,r);};
  sort();store.get=get;
  assert.equal(column(2)[2],'secret');
});
test('Partial range sort keeps numeric-looking text as text and rows outside in place',()=>{
  const {store,sort,column}=setup({hiddenSpans:[]},[[7,'ignored'],[2,'001'],[1,'002'],[13,'keep']]);
  sort({header:false},rect(0,1,2,2));
  assert.deepEqual(column(1),['ignored','002','001','keep']);
  assert.equal(store.kind(1,1),'text');
});
test('Replace changes only a matching current cell and preserves literal dollar text and Unicode',()=>{
  const {book,replace,column,store}=setup({},[['Hdr','Hdr2','Name'],[2,'b','Å.å.'],[3,'c','Å.']]);
  assert.ok(replace({query:'å.',replacement:'$&'}).changed);
  assert.deepEqual(column(2),['Name','$&$&','Å.']);assert.equal(store.kind(2,1),'text');
  book.undo();assert.equal(column(2)[1],'Å.å.');
});
test('Replace All visits only visible worksheet cells, including outside the cursor, and can undo in one step',()=>{
  const {book,replace,column}=setup();
  assert.ok(replace({all:true,query:'a',replacement:''}).changed);
  assert.deepEqual(column(2),['Nme','','secret','bb','zz','empty','','']);
  assert.equal(book.undo(),0);assert.equal(book.undo(),-1);
  const out=replace({all:true,query:'hidden'});
  assert.equal(out.changed,false);assert.equal(column(1)[2],'hidden');
  assert.equal(replace({all:true,query:'H3'}).changed,false);
});
test('Replace never silently edits the next cell or a hidden selection',()=>{
  const {replace,book}=setup();
  assert.equal(replace({query:'zz'}).changed,false);
  assert.throws(()=>replace({query:'secret'},rect(2,2,1,1)),/visible/i);
  assert.throws(()=>replace({query:''}),/find|search/i);
  assert.equal(book.undo(),-1);
});
test('Replace All leaves each formula result as it is, says how many, and changes the rest',()=>{
  const {store,replace,book,column}=setup({formulaRegions:[{firstColumn:2,lastColumn:2,firstRow:6,lastRow:6}]});
  store.cols[2].formula.set(7,'3+4');
  const one=replace({query:'empty',replacement:'none',all:true});
  assert.equal(one.message,'Replaced text in one cell.');
  const result=replace({all:true});
  assert.deepEqual(column(2),['NXme','XX','secret','bb','zz','none','aa','AA']);
  assert.equal(result.message,'Replaced text in 3 visible cells. 2 matching formula results were left as they are.');
  assert.equal(book.undo(),0);assert.equal(book.undo(),0);
  assert.throws(()=>replace({query:'AA'},rect(2,7,1,1)),/result of a formula/);
});
test('Replace changes the text of a merged cell, and nothing in a locked worksheet',()=>{
  const {store,replace,book,column}=setup({mergedRegions:[{firstColumn:2,lastColumn:3,firstRow:6,lastRow:7}]},base.map((row,r)=>r===7?row.map((v,c)=>c===2||c===3?null:v):r===6?row.map((v,c)=>c===3?null:v):row));
  assert.ok(replace({all:true}).changed);
  assert.equal(column(2)[6],'XX');
  book.undo();store.locked=true;
  assert.throws(()=>replace({all:true}),/locked/i);
});
// Low to high as Excel and StatsDirect for Windows 5.4.21 sort: all that Excel stores as a number by value, text by the language and
// then by case, FALSE and TRUE, errors, and blank cells last in both directions.
test('Sort puts numbers, dates and times in one order by value, and keeps ties in place',()=>{
  const items=[['10','text'],['','blank'],['TRUE','boolean'],['#N/A','error'],['2024-03-01 00:00:00','datetime'],['30:15:00','timespan'],['1.05:00:00','timespan'],
    ['Abd','text'],['ABC','text'],['abc','text'],['2','number'],['FALSE','boolean'],['#DIV/0!','error'],['0.5','number'],['09:30:00','timespan'],['1899','text'],
    ['2023-12-31 12:00:00','datetime'],['45000','number'],['-1','number'],['abc','text']];
  const cells=items.flatMap(([text,kind],row)=>text?[{col:0,row,text,kind},{col:1,row,text:String(row),kind:'number'}]:[{col:1,row,text:String(row),kind:'number'}]);
  const order=descending=>{
    const {sort,store}=setup({cells,rows:100,columns:2,hiddenSpans:[]},items);
    sort({key:0,descending,header:false},rect(0,0,2,items.length));
    return items.map((_,r)=>[store.get(0,r),Number(store.get(1,r))]);
  };
  const texts=['-1','09:30:00','0.5','1.05:00:00','2','45000','2023-12-31 12:00:00','2024-03-01 00:00:00'];
  const up=order(false), down=order(true);
  assert.deepEqual(up.filter(([,i])=>i!==5).map(([t])=>t),[...texts,'10','1899','abc','abc','ABC','Abd','FALSE','TRUE','#N/A','#DIV/0!','']);
  assert.deepEqual(down.filter(([,i])=>i!==5).map(([t])=>t),['#N/A','#DIV/0!','TRUE','FALSE','Abd','ABC','abc','abc','1899','10',...texts.toReversed(),'']);
  for (const list of [up,down]) assert.ok(list.findIndex(([,i])=>i===9)<list.findIndex(([,i])=>i===19),'equal keys keep their order');
});
test('A sparse full-height, 16-column rectangle sorts and undoes without a second sheet of data',()=>{
  const last=1048575, height=last+1;
  const cells=[];
  for (let col=0;col<16;col++) {
    cells.push({col,row:0,text:String(50+col),kind:'number'});
    cells.push({col,row:last,text:String(10+col),kind:'number'});
    cells.push({col,row:1,text:'hidden '+col,kind:'text'});
  }
  const {store,sort,book}=setup({cells,columns:16,rows:height,filterBlocked:true,hiddenSpans:[{first:1,last:1},{columns:true,first:12,last:12}]});
  assert.ok(sort({header:false},rect(0,0,16,height)).changed);
  assert.equal(store.get(15,0),'25');assert.equal(store.get(15,1),'hidden 15');
  assert.equal(store.get(15,2),'65');assert.equal(store.get(15,last),'');
  assert.ok(store.undoBytes<65536);
  assert.equal(book.undo(),0);assert.equal(store.get(15,last),'25');
  assert.equal(book.redo(),0);assert.equal(store.get(15,0),'25');
});
test('A sort that would exceed Undo limits through hidden data leaves every cell intact',()=>{
  // Reuse just two strings to exercise the byte limit without a large allocation.
  const cells=[], rows=4200, values=['a'.repeat(32767),'b'.repeat(32767)];
  for(let row=0;row<rows;row++){
    cells.push({row,col:0,kind:'number',text:String(rows-row)});
    cells.push({row,col:1,kind:'text',text:values[row%2]});
  }
  const {store,sort,book}=setup({rows,columns:2,headerRow:false,cells,hiddenSpans:[idColumn]});
  const version=store.version;
  assert.throws(()=>sort({header:false},{columns:[0,1],rows:[]}),/too large to undo/i);
  assert.equal(store.version,version);
  assert.equal(store.visibilityRevision??0,0);
  assert.equal(book.undo(),-1);
  for(let r=0;r<rows;r++) {
    assert.equal(store.get(0,r),String(rows-r));
    assert.equal(store.get(1,r),values[r%2]);
  }
});
