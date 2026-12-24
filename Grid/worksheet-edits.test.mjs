import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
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
// Sort a block containing the subject ID, with only an unrelated column outside it hidden.
const visibleSubject=opts=>setup({hiddenSpans:[{first:2,last:2},{first:4,last:4,columns:true}],...opts});

for (const [label,selection] of [['cells',rect()],['column headers',{columns:[0,1,2,3],rows:[]}],
    ['row headers',{columns:[],rows:[0,1,2,3,4,5,6,7]}]]) {
  for (const filtered of [false,true]) test('Sort refuses hidden subject IDs in '+label+', filtered='+filtered,()=>{
    const {book,store,sort}=setup({comments:[{col:1,row:1,text:'Subject H1',visible:false}]});
    if (filtered) worksheetAction(book,0,rect(),'autoFilter',{mode:'equals',column:2,query:'AA',header:true});
    const initial=book.export(), revision=store.version, previousFilter=store.autoFilter;
    assert.throws(()=>sort({},selection),filtered?/hidden column.*AutoFilter/i:/hidden column/i);
    assert.deepEqual(book.export(),initial);
    assert.equal(store.version,revision);
    assert.equal(store.autoFilter,previousFilter);
    assert.equal(book.undo(),filtered?0:-1);
    if (filtered) assert.equal(store.autoFilter,null);
  });
}
test('A blocked whole-column sort does not read the hidden column or its extent',()=>{
  const {store,sort}=setup();
  for (const method of ['get','kind','columnUsedRows','formulaResultSpans']) {
    store[method]=()=>assert.fail('Unexpected call to '+method);
  }
  assert.throws(()=>sort({},{columns:[0,1,2,3],rows:[]}),/hidden column/i);
});
test('After unhiding, sort moves the subject IDs too and Undo restores the original worksheet',()=>{
  const {book,sort,column}=setup(), initial=book.export();
  worksheetAction(book,0,rect(),'unhideColumns');
  assert.equal(sort().changed,true);
  assert.deepEqual(column(1),['Hidden','H3','hidden','H6','H7','H1','H4','H5']);
  assert.equal(book.undo(),0);
  assert.equal(book.undo(),0);
  assert.deepEqual(book.export(),initial);
});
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
  assert.throws(()=>sort({key:4},rect(0,0,5)),/hidden column/i);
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
for(const what of ['formula','merged','locked']) test('Replace All refuses '+what+' targets before any change',()=>{
  const region={firstColumn:2,lastColumn:3,firstRow:6,lastRow:6};
  const {store,replace,book}=setup({mergedRegions:what==='merged'?[region]:[]});
  if (what==='formula') store.cols[2].formula.set(7,'3+4');
  if (what==='locked') store.locked=true;
  const initial=book.export();
  assert.throws(()=>replace({all:true}),/formula|merged|locked/i);
  assert.deepEqual(book.export(),initial);assert.equal(book.undo(),-1);
});
test('A sparse full-height, 16-column rectangle sorts and undoes without a second sheet of data',()=>{
  const last=1048575, height=last+1;
  const cells=[];
  for (let col=0;col<16;col++) {
    cells.push({col,row:0,text:String(50+col),kind:'number'});
    cells.push({col,row:last,text:String(10+col),kind:'number'});
    cells.push({col,row:1,text:'hidden '+col,kind:'text'});
  }
  const {store,sort,book}=setup({cells,columns:16,rows:height,hiddenSpans:[{first:1,last:1}]});
  assert.ok(sort({header:false},rect(0,0,16,height)).changed);
  assert.equal(store.get(15,0),'25');assert.equal(store.get(15,1),'hidden 15');
  assert.equal(store.get(15,2),'65');assert.equal(store.get(15,last),'');
  assert.ok(store.undoBytes<65536);
  assert.equal(book.undo(),0);assert.equal(store.get(15,last),'25');
  assert.equal(book.redo(),0);assert.equal(store.get(15,0),'25');
});
