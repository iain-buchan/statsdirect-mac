import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {findCell} from './find.mjs';
import {graphicalHeadings} from './graphical-headings.mjs';

const rect = (x,y,width=1,height=1)=>({current:{cell:[x,y],range:{x,y,width,height}},rows:[],columns:[]});
const make = (extra={})=>{
  const w = new WorkbookStore();
  w.load({name:'Study',id:'file',sheets:[{name:'Data',rows:100,columns:5,headerRow:true,cells:
    [['A','B','C'],['1','4','7'],['2','5','8'],['3','6','9']].flatMap((row,r)=>row.map((text,col)=>({col,row:r,text,kind:r?'number':'text'}))),...extra}]});
  return w;
};
async function act(w,s,name,opts={},index=0) {
  const {worksheetAction}=await import('./worksheet-actions.mjs');
  return worksheetAction(w,index,s,name,opts);
}
for(const axis of ['Rows','Columns']) for(const verb of ['hide','unhide']) test(verb+axis+' one reversible edit, physical addresses and save intent',async()=>{
  const columns=axis==='Columns', span={columns,first:1,last:1}, hiding=verb==='hide';
  const w=make({hiddenSpans:hiding?[]:[span]}), store=w.sheets[0].store;
  const sel=hiding?rect(1,1):columns?rect(0,0,3):rect(0,0,1,3);
  assert.ok((await act(w,sel,verb+axis)).changed);
  assert.deepEqual(store.hiddenSpans,hiding?[span]:[]);
  assert.deepEqual(w.worksheetEdits()[0].hiddenSpans,store.hiddenSpans);
  assert.equal(w.undo(),0);
  assert.deepEqual(store.hiddenSpans,hiding?[]:[span]);
  assert.equal(w.redo(),0);
  assert.equal(store.hiddenSpans.length,+hiding);
  assert.equal(store.get(1,1),'4');
});
for(const [axis,cells,lines] of [['Rows',rect(0,1,2,3),{columns:[],rows:[1,2,3]}],['Columns',rect(1,0,3,2),{columns:[1,2,3],rows:[]}]])
  test('Unhide '+axis+' leaves the selection as it is, unless its cursor stood in hidden cells',async()=>{
    const middle=()=>make({hiddenSpans:[{columns:axis==='Columns',first:2,last:2}]});
    for(const selection of [cells,lines]) {
      const w=middle();
      assert.deepEqual(await act(w,selection,'unhide'+axis),{changed:true});
      assert.deepEqual(w.sheets[0].store.hiddenSpans,[]);
    }
    assert.deepEqual((await act(middle(),rect(2,2),'unhide'+axis)).cell,[2,2]);
    assert.deepEqual((await act(make(),cells,'hide'+axis)).cell,axis==='Rows'?[0,4]:[4,0]);
  });
test('paired analysis and Find omit filtered records and hidden columns',()=>{
  const w=make({hiddenSpans:[{first:2,last:2},{columns:true,first:2,last:2}]}), s=w.sheets[0].store;
  assert.deepEqual(s.paired(0,1).before,[1,3]);
  assert.throws(()=>s.paired(0,2),/hidden/i);
  assert.equal(findCell(s,'5'),null);
  assert.equal(findCell(s,'9'),null);
  assert.equal(s.columnTitle(2),'Column C');
});
test('paste maps visible offsets without overwriting hidden cells or overflowing',()=>{
  const w=make({hiddenSpans:[{first:2,last:2},{first:1,last:1,columns:true}]}), s=w.sheets[0].store;
  s.paste(0,1,'a\tb\nc\td','\t',{col:i=>i*2,row:i=>1+i*2});
  assert.deepEqual([s.get(0,1),s.get(1,1),s.get(0,2),s.get(2,3)],['a','4','2','d']);
  assert.throws(()=>s.paste(0,1,'a\nb','\t',{col:i=>i,row:i=>i?1048576:1}));
  assert.equal(w.undo(),0);
  assert.equal(s.get(2,3),'9');
});
test('a header cannot become visible on insertion or undo and visibility stays physical',()=>{
  const w=make({hiddenSpans:[{columns:true,first:1,last:1}]}),s=w.sheets[0].store;
  s.apply([],100,6,[{col:1,count:1}]);
  assert.equal(s.hiddenSpans[0].first,2);
  assert.equal(graphicalHeadings(w,0,1,'C','C').entries[0]?.skipped,'Hidden');
  w.undo(); assert.equal(s.hiddenSpans[0].first,1);
  w.redo(); assert.equal(s.hiddenSpans[0].first,2);
});
