import test from 'node:test';
import assert from 'node:assert/strict';
import {worksheetView, visibleCells, hiddenPasteAddress, filteredRowSpans, clipboardCells} from './worksheet-view.mjs';
import {worksheetPrintHTML} from './printing.mjs';
import {GridStore, MAX_ROWS, MAX_COLS} from './store.mjs';

// CompactSelection stores its runs as [start,end) and merges adjacent selections.
class Runs {
  constructor(...items) { this.items = items; }
  get length() { return this.items.reduce((n,[a,b])=>n+b-a,0); }
  static empty() { return new Runs(); }
  add(pair) { return new Runs(...this.items, pair); }
}
const view = (hiddenSpans, columns=10, rows=MAX_ROWS, used=0) => {
  const store = new GridStore();
  store.hiddenSpans=hiddenSpans;
  store.columns.length=columns;
  store.rows=rows;
  if (used) store.setLoaded([{col:0,row:used-1,text:'last',kind:'text'}]);
  return worksheetView(store);
};
const rect = (x,y,width,height) => ({x,y,width,height});
const normal = {rows:new Runs(), columns:new Runs()};
const hidden = [{first:3,last:5},{first:1,last:2,columns:true},{first:2,last:4},{first:1,last:1}];

test('mapping over hidden spans preserves sheet numbers, including the final row',()=>{
  const v = view(hidden);
  assert.equal(v.rows.count,MAX_ROWS-5);
  assert.equal(v.columns.count,8);
  assert.deepEqual(v.physical([1,1]),[3,6]);
  assert.deepEqual(v.physical([7,v.rows.count-1]),[9,MAX_ROWS-1]);
  assert.deepEqual(v.display([3,6]),[1,1]);
  assert.deepEqual(v.physical([-1,-1]),[-1,-1]);
});
test('physical and display coordinates round trip through every visibility pattern on a ten-row sheet',()=>{
  for(let mask=0; mask<1024; mask++) {
    const intervals=[], expected=[];
    for(let i=0; i<10; i++) if(mask>>i & 1) intervals.push({first:i,last:i}); else expected.push(i);
    const axis = view(intervals.reverse(),1,10).rows;
    assert.equal(axis.count,expected.length);
    for (let i=0; i<=10; i++) assert.equal(axis.rank(i),expected.filter(r=>r<i).length);
    for (let j=0; j<expected.length; j++) assert.equal(axis.at(j),expected[j]);
  }
});
test('overlapping areas preserve order, anchor and independent extents in both directions',()=>{
  const v = view(hidden);
  const input={...normal,current:{cell:[1,2],range:rect(0,0,2,3),rangeStack:[rect(2,3,1,1),rect(0,1,2,1)]}};
  const physical = v.toWorksheet(input);
  assert.deepEqual(physical.current, {cell:[3,7],range:rect(0,0,4,8),rangeStack:[rect(4,8,1,1),rect(0,6,4,1)]});
  assert.deepEqual(v.toGrid(physical), input);
});
test('a clipped range starts on the first visible cell and a fully hidden range has no editor',()=>{
  const v=view(hidden);
  const selection=(width,height)=>({...normal,current:{cell:[1,1],range:rect(1,1,width,height),rangeStack:[]}});
  assert.equal(v.toGrid(selection(2,5)).current,undefined);
  assert.deepEqual(v.toGrid(selection(4,8)).current,{cell:[1,1],range:rect(1,1,2,3),rangeStack:[]});
  assert.equal(view([{first:0,last:MAX_COLS-1,columns:true}],MAX_COLS).columns.count,0);
});
test('whole-column and whole-row selections retain sparse runs, including a million-row block',()=>{
  const v=view(hidden);
  const visual={columns:new Runs([0,2],[5,7]),rows:new Runs([0,v.rows.count])};
  const physical=v.toWorksheet(visual);
  assert.deepEqual(physical,{columns:new Runs([0,4],[7,9]),rows:new Runs([0,MAX_ROWS])});
  assert.deepEqual(v.toGrid(physical),visual);
});
test('implicit axis selections exclude hidden cells and count only visible cells against the limit',()=>{
  const v=view(hidden,10,MAX_ROWS,7);
  assert.deepEqual(visibleCells(v,{...normal,columns:new Runs([0,4],[7,8])},7,'copy'),{cols:[0,3,7],rows:[0,6]});
  assert.deepEqual(visibleCells(v,{...normal,rows:new Runs([0,7])},7,'clear'),{cols:[0,3,4,5,6,7,8,9],rows:[0,6]});
  assert.throws(()=>visibleCells(v,{...normal,columns:new Runs([1,3])},7,'copy'),/visible/);
  assert.throws(()=>visibleCells(v,{...normal,rows:new Runs([0,MAX_ROWS])},7,'clear'),/100,000/);
  const two=view([{first:1,last:MAX_ROWS-2}],10,MAX_ROWS,MAX_ROWS);
  assert.deepEqual(visibleCells(two,{...normal,columns:new Runs([2,3])},MAX_ROWS,'copy'),{cols:[2],rows:[0,MAX_ROWS-1]});
});
test('paste uses consecutive physical destinations and names any hidden targets',()=>{
  const v = view([...hidden,{first:8,last:100},{first:5,last:7,columns:true}],5,8);
  const dest=v.pasteAt(0,0);
  assert.deepEqual([0,1,2,3].map(dest.col),[0,1,2,3]);
  assert.deepEqual([0,1,2,3].map(dest.row),[0,1,2,3]);
  assert.equal(hiddenPasteAddress(v,0,0,'a\tb\nc\td'),'A1:B2');
  assert.equal(hiddenPasteAddress(v,0,0,'"abc\ttab"'),undefined);
  assert.equal(hiddenPasteAddress(v,3,6,'a\tb\nc'),undefined);
  assert.equal(hiddenPasteAddress(v,3,6,'a\tb\nc\nd'),'D7:E9');
  assert.equal(hiddenPasteAddress(v,3,6,'a\tb\t'),'D7:F7');
});
test('printing skips hidden cells, preserves addresses and never reads a hidden heading',()=>{
  const store = new GridStore();
  store.hiddenSpans=hidden;
  store.rows=MAX_ROWS;
  store.setLoaded([0,1,2,3].flatMap(col=>[0,2,6].map(row=>({col,row,text:'shown',kind:'text'}))));
  const get=store.get.bind(store);
  store.get=(x,y)=>[0,3].includes(x)&&[0,6].includes(y)?get(x,y):'hidden';
  for (const scope of [{},{range:rect(0,0,4,7)},{columns:[0,2,3],rows:[0,2,6]},{rows:new Runs([0,7])}]) {
    const html=worksheetPrintHTML(store,scope);
    assert.doesNotMatch(html,/hidden/);
    assert.equal((html.match(/shown/g)||[]).length,4);
    assert.match(html,/<th>7<\/th>/);
    assert.match(html,/<th>D<\/th>/);
  }
  assert.throws(()=>worksheetPrintHTML(store,{rows:new Runs([1,6])}),/visible/);
});

import {WorkbookStore} from './workbook.mjs';
import {canSaveTabularDocument} from './graphical-book.mjs';
test('a tabular export cannot mark a sheet with hidden data saved',()=>{
  const w = new WorkbookStore();
  w.load({name:'Study', sheets:[{name:'Data',columns:2,rows:3,hiddenSpans:[{first:0,last:0}],cells:[]} ]});
  for (const type of ['csv','rds','rdata']) assert.equal(canSaveTabularDocument(w,type),false);
});
test('an edited worksheet layout cannot be marked clean by a tabular export',()=>{
  const w=new WorkbookStore();
  for (const type of ['csv','rds','rdata']) assert.equal(canSaveTabularDocument(w,type),true);
  w.sheets[0].store.locked=true;
  for (const type of ['csv','rds','rdata']) assert.equal(canSaveTabularDocument(w,type),false);
});

test('filtered row spans subtract manually hidden rows from an AutoFilter union', ()=>{
  const manual=[{first:2,last:3},{first:7,last:7},{columns:true,first:1,last:1}];
  const hiddenSpans=[{first:1,last:4},{first:6,last:7},manual[2]];
  assert.deepEqual(filteredRowSpans({hiddenSpans,autoFilter:{previousSpans:manual}}),[
    {first:1,last:1},{first:4,last:4},{first:6,last:6}
  ]);
  assert.deepEqual(filteredRowSpans({hiddenSpans}),[]);
  assert.deepEqual(filteredRowSpans({hiddenSpans,filterRowsBlocked:true}),hiddenSpans.slice(0,2));
  assert.deepEqual(filteredRowSpans({hiddenSpans,autoFilter:{}}),hiddenSpans.slice(0,2));
});

test('a hidden destination reached only by the repeated portion is included in confirmation',()=>{
  const v=view([{first:3,last:3},{first:4,last:4,columns:true}]);
  assert.equal(hiddenPasteAddress(v,0,0,'a\nb',rect(0,0,1,4)),'A1:A4');
  assert.equal(hiddenPasteAddress(v,0,0,'a\tb',rect(0,0,6,1)),'A1:F1');
  assert.equal(hiddenPasteAddress(v,0,0,'a\nb',rect(0,0,1,5)),undefined);
  assert.equal(hiddenPasteAddress(v,0,0,'a\tb\nc',rect(0,0,6,4)),undefined);
  assert.equal(hiddenPasteAddress(v,0,0,'a\nb',rect(0,0,1,2)),undefined);
});

const selected=(width,height)=>({...normal,current:{range:rect(0,0,width,height)}});
const columnBlock=(first,end)=>({...normal,columns:new Runs([first,end])});
const copySource=(hiddenSpans,cells)=>{
  const store=new GridStore();
  store.columns.length=4;
  store.hiddenSpans=hiddenSpans;
  store.setLoaded(cells.map(([col,row,text,formula])=>({col,row,text,kind:'text',formula})));
  return store;
};
test('Rectangle, column headings, row headings and Select All agree on manual values including the last row',()=>{
  const store=copySource([{first:1,last:3},{first:1,last:2,columns:true}],[
    [0,0,'Header'],[0,1,'hand'],[2,1,'twice'],[2,3,'end']
  ]);
  const expected={cols:[0,1,2,3],rows:[0,1,2,3],hiddenRows:2,hiddenColumns:1,includesHiddenRows:true,includesHiddenColumns:true};
  assert.deepEqual(clipboardCells(store,selected(4,4)),expected);
  assert.deepEqual(clipboardCells(store,columnBlock(0,4)),expected);
  assert.deepEqual(clipboardCells(store,{...normal,rows:new Runs([0,4])}),expected);
  assert.equal(worksheetView(store).visibleUsedRows(),1);
  assert.deepEqual(clipboardCells(store,selected(4,1),true),expected);
  assert.deepEqual(clipboardCells(store,columnBlock(0,1)),{...expected,cols:[0],hiddenRows:1,hiddenColumns:0,includesHiddenColumns:false});
  assert.deepEqual(clipboardCells(store,selected(1,1)),{cols:[0],rows:[0],hiddenRows:0,hiddenColumns:0,includesHiddenRows:false,includesHiddenColumns:false});
  assert.deepEqual(clipboardCells(store,selected(4,6)).rows,[0,1,2,3,4,5]);
});
test('Hidden counts include formulas with no result or saved blank and ignore formatting, notes and filtered values',()=>{
  const store=copySource([{first:1,last:4},{first:1,last:2,columns:true}],[
    [0,0,'visible'],[1,1,'filtered'],[2,3,'','A1+1'],[2,4,'','IF(FALSE,1,"")']
  ]);
  store.cols[2].extra.set(4,{savedEmpty:true});
  store.autoFilter={previousSpans:[{first:2,last:4},{first:1,last:2,columns:true}]};
  store.comments.set('1,2',{text:'note'});store.formats.set('1,2',{bold:true});
  assert.deepEqual(clipboardCells(store,selected(4,1),true),{
    rows:[0,2,3,4],cols:[0,1,2,3],hiddenRows:2,hiddenColumns:1,includesHiddenRows:true,includesHiddenColumns:true
  });
  assert.deepEqual(clipboardCells(store,selected(2,3)),{
    rows:[0,2],cols:[0,1],hiddenRows:0,hiddenColumns:0,includesHiddenRows:true,includesHiddenColumns:true
  });
});
test('Whole column and Select All refuse a distant manual value without reading a dense block, omitting filtered tails only',()=>{
  const store=copySource([{first:500000,last:500000}],[[0,0,'header'],[0,1,'visible'],[1,500000,'far']]);
  const get=store.get.bind(store);
  let reads=0;
  store.get=(c,r)=>{reads++;assert.ok(r<2,'must omit the filtered tail');return get(c,r);};
  const implicit=()=>clipboardCells(store,columnBlock(0,1));
  const all=()=>clipboardCells(store,selected(4,2),true);
  for(const run of [implicit,all]) assert.throws(run,/100,000.*hidden/i);
  assert.equal(reads,0);
  store.autoFilter={previousSpans:[]};
  for(const run of [implicit,all]) assert.deepEqual(run().rows,[0,1]);
  store.autoFilter=null;store.filterRowsBlocked=true;
  for(const run of [implicit,all]) assert.deepEqual(run().rows,[0,1]);
});
test('A block with no visible cell cannot be copied from a stale selection',()=>{
  const store=copySource([{first:1,last:1},{columns:true,first:1,last:1}],[[1,1,'private']]);
  for(const range of [rect(0,1,3,1),rect(1,0,1,3)]) assert.throws(()=>clipboardCells(store,{...normal,current:{range}}),/visible/);
});

test('Copy refuses over 50 MiB before materialising a large manually hidden block',()=>{
  const store=copySource([{first:1,last:3000}],[[0,0,'header'],[0,3000,'tail']]);
  const text='x'.repeat(32767);
  let reads=0;
  store.get=()=>{reads++;return text;};
  assert.throws(()=>clipboardCells(store,columnBlock(0,1)),/50 MiB/);
  assert.equal(reads,1600);  // All 3,000 line separators are counted up front.
  // 1,599 full rows plus newlines and one quoted field reach exactly 50 MiB.
  let last='x'.repeat(32765)+'\t';
  store.get=(_,r)=>r===1599?last:text;
  assert.equal(clipboardCells(store,selected(1,1600)).rows.length,1600);
  for(last of ['x'+last,'x'.repeat(32765)+'"','x'.repeat(32765)+'😀'])
    assert.throws(()=>clipboardCells(store,selected(1,1600)),/50 MiB/);
});

test('printing rechecks visible formula results after an edit, respects the print area and recovers on Undo',()=>{
  const w=new WorkbookStore();
  w.load({name:'Study',id:'saved',sheets:[{name:'Scores',rows:3,columns:2,headerRow:false,cells:[
    {col:0,row:0,kind:'number',text:'2'},{col:0,row:1,kind:'number',text:'3'},
    {col:1,row:1,kind:'number',text:'5',formula:'A1+A2'}]}]});
  const store=w.sheets[0].store;
  assert.match(worksheetPrintHTML(store),/<td>5<\/td>/);
  store.apply([[0,0,'20']]);w.changed();
  assert.throws(()=>worksheetPrintHTML(store),/B2.*[Rr]ecalculate/);
  assert.throws(()=>worksheetPrintHTML(store,{range:rect(1,1,1,1)}),/B2.*[Rr]ecalculate/);
  assert.match(worksheetPrintHTML(store,{columns:[0]}),/<td>20<\/td>/);
  store.hiddenSpans=[{first:1,last:1}];
  assert.doesNotMatch(worksheetPrintHTML(store),/<td>5<\/td>/);
  store.hiddenSpans=[];w.undo();w.changed();
  assert.match(worksheetPrintHTML(store),/<td>5<\/td>/);
});
