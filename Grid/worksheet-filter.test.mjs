import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {worksheetAction} from './worksheet-actions.mjs';
import {worksheetView} from './worksheet-view.mjs';
import {worksheetPrintHTML} from './printing.mjs';
import {requireSavableFilters, dataBlock, oneCell} from './worksheet-filter.mjs';
const row=(first,last=first)=>({columns:false,first,last});
const col={columns:true,first:2,last:2};
const prior=[row(3),col], merged=[row(2,4),col];
const selected={current:{cell:[0,0],range:{x:0,y:0,width:2,height:6},rangeStack:[]},rows:[],columns:[]};
const opts={column:0,header:true,mode:'equals',query:'Y'};
const saved={...opts,range:selected.current.range,previousSpans:prior};
const restored={hiddenSpans:merged,autoFilter:saved};
function setup(overrides={}) {
  const book=new WorkbookStore();
  book.load({id:'test',name:'Example',sheets:[{
    name:'Study',rows:7,columns:3,hiddenSpans:prior,headerRow:true,
    cells:['Group','Y','N','Manual','N','Y','outside'].map((text,row)=>({col:0,row,text,kind:'text'})),
    ...overrides
  }]});
  const store=book.sheets[0].store;
  const apply=(options=opts,command='autoFilter')=>worksheetAction(book,0,selected,command,options);
  return {book,store,apply,clear:()=>apply({clear:true}),edits:()=>book.worksheetEdits()?.[0]};
}
test('A new filter carries original hidden rows separately, including when joined to new exclusions',()=>{
  const {book,store,apply,clear,edits}=setup();
  apply();
  assert.deepEqual(edits(),{name:'Study',sourceName:'Study',filterChanged:true,autoFilter:saved,hiddenSpans:merged});
  assert.equal(worksheetView(store).rows.at(2),5);
  assert.doesNotThrow(()=>requireSavableFilters(book));
  clear();
  assert.equal(edits(),undefined);
  assert.equal(worksheetView(store).rows.at(3),4);
});
test('Opening and removing an owned filter restores exactly the earlier manual exclusions, with Undo and Redo',()=>{
  const {book,store,edits,clear}=setup(restored);
  assert.equal(edits(),undefined);
  assert.deepEqual(store.autoFilter,saved);
  clear();
  assert.deepEqual(edits(),{name:'Study',sourceName:'Study',filterChanged:true,autoFilter:null,hiddenSpans:prior});
  assert.doesNotMatch(worksheetPrintHTML(store),/Manual/);
  assert.match(worksheetPrintHTML(store),/<td>N<\/td>/);
  book.undo();assert.equal(edits(),undefined);assert.deepEqual(store.hiddenSpans,merged);
  book.redo();assert.equal(edits().autoFilter,null);assert.deepEqual(store.hiddenSpans,prior);
});
test('An all-match filter writes its criteria, with no visibility change, and clears cleanly',()=>{
  const {book,store,apply,edits,clear}=setup();
  apply({...opts,mode:'nonblank',query:''});
  assert.equal(store.hiddenSpans,prior);
  assert.equal(edits().filterChanged,true);
  assert.equal(edits().autoFilter.mode,'nonblank');
  assert.equal(edits().hiddenSpans,prior);
  assert.doesNotThrow(()=>requireSavableFilters(book));
  clear();assert.equal(edits(),undefined);
});
test('Filter restoration does not activate foreign or malformed filters or trust mismatched visibility',()=>{
  for(const bad of [
    {filterBlocked:true}, {filterBlocked:true,autoFilter:saved},
    {autoFilter:{...saved,previousSpans:undefined}},
    {autoFilter:{...saved,previousSpans:[row(0),col]}},
    {autoFilter:{...saved,previousSpans:[row(3)]}},
    {autoFilter:{...saved,previousSpans:[row(-1),col]}},
    {autoFilter:{...saved,range:{...saved.range,height:3}}},
    {autoFilter:{...saved,column:2}}, {autoFilter:{...saved,header:false}},
    {autoFilter:{...saved,mode:'arbitrary'}},{autoFilter:{...saved,query:'*'.repeat(128)}}
  ]){
    const {store,apply,clear,edits}=setup({hiddenSpans:merged,...bad});
    assert.equal(store.autoFilter,null);
    assert.throws(()=>apply(),/Excel/);assert.throws(clear,/Excel/);
    assert.throws(()=>apply({},'unhideRows'),/Excel/);assert.throws(()=>apply({},'hideRows'),/Excel/);
    assert.deepEqual(store.hiddenSpans,merged);
    assert.equal(edits(),undefined);
  }
});
for (const [label,options,expected] of [
  ['no header',{header:false},/header/],['control characters',{query:'a\tb'},/control/],
  ['literal wildcards',{query:'?'.repeat(128)},/255/],
  ['contains wrappers',{mode:'contains',query:'a'.repeat(254)},/255/]
]) test('Local filtering with '+label+' remains available but Excel save requires correction',()=>{
  const {book,store,apply,clear}=setup();
  apply({...opts,...options}); assert.ok(store.autoFilter);
  assert.throws(()=>requireSavableFilters(book),expected);
  clear(); assert.doesNotThrow(()=>requireSavableFilters(book));
});
test('Escaped wildcards count toward the Excel limit without refusing a valid exact fit',()=>{
  const {book,apply}=setup();
  apply({...opts,mode:'contains',query:'~'.repeat(126)+'a'});
  assert.doesNotThrow(()=>requireSavableFilters(book));
});
test('Hidden physical first row cannot silently be used as a saved header',()=>{
  const {book,apply,clear}=setup({hiddenSpans:[row(0),...prior]});
  apply(); assert.throws(()=>requireSavableFilters(book),/visible header/); clear();
  assert.doesNotThrow(()=>requireSavableFilters(book));
});
test('An Excel table with only inactive buttons leaves deliberate hide and unhide available',()=>{
  const {apply,store}=setup({filterBlocked:true,filterRowsBlocked:false});
  assert.throws(()=>apply(),/Excel/);
  apply({},'unhideRows'); assert.deepEqual(store.hiddenSpans,[col]);
  apply({},'hideRows'); assert.ok(store.hiddenSpans.some(s=>!s.columns));
});
test('An irrelevant query on a blank filter is never persisted',()=>{
  const {apply,edits}=setup();
  apply({...opts,mode:'blank',query:'prior text'});
  assert.equal(edits().autoFilter.query,'');
  assert.doesNotMatch(JSON.stringify(edits()),/prior text/);
});
test('A verified filter beyond the last populated cell retains its range and can be removed',()=>{
  const excluded=[row(201,205)];
  const autoFilter={range:{x:3,y:200,width:1,height:6},header:true,column:3,mode:'nonblank',query:'',previousSpans:[]};
  const {store,clear}=setup({hiddenSpans:excluded,autoFilter});
  assert.equal(store.filterBlocked,false);
  assert.equal(store.autoFilter,autoFilter);
  assert.equal(store.columns.length,4);
  assert.equal(store.rows,206);
  assert.deepEqual(store.hiddenSpans,excluded);
  clear(); assert.deepEqual(store.hiddenSpans,[]);
});
test('one selected cell filters the block of data around it, with its first row as headings',()=>{
  const at=(rows,x,y)=>rows.flatMap((row,r)=>row.flatMap((text,c)=>text===''?[]:[{col:x+c,row:y+r,text,kind:/^\d/.test(text)?'number':'text'}]));
  const book=new WorkbookStore();
  book.load({name:'Book',id:'x',sheets:[{name:'Data',rows:100,columns:9,headerRow:false,hiddenSpans:[{first:6,last:6}],cells:[
    ...at([['Trial of two diets']],0,0),...at([['ID','Group','','Dose'],['1','A','','5'],['2','B','x','6'],['3','A','','7'],['4','','','8']],1,2),...at([['Note']],7,3)]}]});
  const store=book.sheets[0].store, one=(x,y)=>({current:{cell:[x,y],range:{x,y,width:1,height:1},rangeStack:[]},rows:[],columns:[]});
  for (const cell of [[1,2],[2,4],[4,5],[3,3],[4,6]]) assert.deepEqual(dataBlock(store,cell),{x:1,y:2,width:4,height:5});
  assert.deepEqual(dataBlock(store,[7,3]),{x:7,y:3,width:1,height:1});
  assert.deepEqual(dataBlock(store,[8,50]),{x:8,y:50,width:1,height:1});
  const result=worksheetAction(book,0,one(2,4),'autoFilter',{column:2,mode:'equals',query:'a',header:true});
  assert.equal(result.message,'2 rows match the filter');
  assert.deepEqual(store.autoFilter.range,{x:1,y:2,width:4,height:5});
  assert.deepEqual(store.hiddenSpans.map(({first,last})=>[first,last]),[[4,4],[6,6]]);
  book.undo();
  assert.throws(()=>worksheetAction(book,0,one(8,50),'autoFilter',{column:8,mode:'nonblank',header:true}),/visible data row/);
  assert.equal(oneCell({...one(1,1),columns:[2]}),false);
});
