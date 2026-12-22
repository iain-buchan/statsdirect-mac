import { test } from 'node:test';
import assert from 'node:assert/strict';
import { WorkbookStore } from './workbook.mjs';
import { decodeSnapshot, encodeSnapshot } from './snapshot.mjs';
import { kindIndex } from './store.mjs';
import * as grid from './tutor-data.mjs';

const cell = (col, row, value, more={}) => ({
  col, row, text:String(value), kind:typeof value === 'number' ? 'number' : value === '' ? 'blank' : 'text', ...more,
});
const base = [cell(0,0,'Response'),cell(0,1,2),cell(0,2,4)];
function book(extra=[], overrides={}) {
  const workbook = new WorkbookStore();
  workbook.load({id:'fixture', name:'Private workbook', sheets:[
    {name:'Private sheet',columns:33,rows:40002,headerRow:true,cells:[...base,...extra],...overrides},
  ]});
  return workbook;
}
const block = (x,y,width,height) => ({range:{x,y,width,height}});
const pick = (w,s={}) => grid.copilotSelection(w,0,s);
const read = (w,s={}) => grid.worksheetAIData(w,0,s,pick(w,s),{selectedOnly:true});
const local = (w,s={}) => grid.localSummaryData(w,0,s);

test('whole A:B and A1:B3 agree despite a distant value in C', () => {
  const w=book([cell(1,2,5),cell(2,2000,17)]), selection={columns:[0,1]};
  assert.deepEqual(pick(w,selection),pick(w,block(0,0,2,3)));
  assert.deepEqual(read(w,selection).columns.map(c=>c.values),[['2','4'],[null,'5']]);
  w.sheets[0].store.apply([[1,2000,'17']]);
  assert.deepEqual(pick(w,selection),{blocked:'cells'});
});

test('whole row 2 uses only columns in that row and never falls back to the sheet', () => {
  const w=book([cell(1,1,5),cell(2,0,'Header only'),cell(32,10,89)]), selection={rows:[1]};
  assert.deepEqual(pick(w,selection),pick(w,block(0,1,2,1)));
  assert.deepEqual(read(w,selection).columns.map(c=>c.values),[['2'],['5']]);
  assert.deepEqual(pick(w,{rows:[3]}),{blocked:'rectangle'});
  // A deliverable blank column keeps its permissible full-sheet row bounds (Windows 5.4.13).
  assert.deepEqual(pick(w,{columns:[4]}),{columns:[4],firstRow:1,lastRow:11,sheetIndex:0});
  assert.deepEqual(read(w,{columns:[4]}).columns.map(c=>[c.index,c.values]),[[4,[null]]]);
  w.sheets[0].store.apply([[32,1,'89']]);
  assert.deepEqual(pick(w,selection),{blocked:'rectangle'});
});

test('whole row keeps intervening blank columns, and hidden spans apply to the resulting rectangle', () => {
  const w=book([cell(2,1,8),cell(32,10,89)]), selection={rows:[1]};
  w.sheets[0].hiddenSpans=[{columns:true,first:32,last:32},{columns:false,first:10,last:10}];
  assert.deepEqual(read(w,selection).columns.map(c=>[c.index,c.values]),[[0,['2']],[1,[null]],[2,['8']]]);
  w.sheets[0].hiddenSpans.push({columns:true,first:1,last:1});
  assert.deepEqual(pick(w,selection),{blocked:'hidden'});
});

test('formula cache and result spans inside a selection count even without a saved value', () => {
  for (const w of [
    book([cell(32,1,'',{formula:'A2*2'}),cell(0,40000,'',{formula:'A2*2'})]),
    book([], {formulaRegions:[{firstColumn:32,lastColumn:32,firstRow:1,lastRow:5},
      {firstColumn:0,lastColumn:0,firstRow:40000,lastRow:40000}]}),
  ]) {
    assert.deepEqual(pick(w,{columns:[0]}),{blocked:'cells'});
    assert.deepEqual(pick(w,{rows:[1]}),{blocked:'rectangle'});
    assert.deepEqual(pick(w),{empty:true,notice:'large'});
  }
});

test('sparse whole worksheet preserves physical column indexes, empty cells and policy for separate areas', () => {
  const w=book([cell(16383,2,5)],{columns:16384,rows:3});
  const expected={columns:[0,16383], firstRow:1,lastRow:3,sheetIndex:0,whole:true};
  for (const selection of [{},block(0,1,1,1),{multipleAreas:true},{columns:[0,16383]}]) {
    assert.deepEqual(pick(w,selection),expected);
  }
  assert.deepEqual(grid.copilotSelection(w,0,{multipleAreas:true},'A2:A3,XFD3'),{...expected,highlighted:'A2:A3,XFD3'});
  const snapshot=read(w);
  assert.deepEqual(snapshot.columns.map(c=>[c.index,c.title,c.values]),[[0,'Response',['2','4']],[16383,'Column XFD',[null,'5']]]);
  assert.equal(snapshot.range,'A, XFD · rows 2–3');
  assert.deepEqual(pick(w,block(0,1,16384,2)),{blocked:'rectangle'});
  assert.deepEqual(pick(w,{rows:[2]}),{blocked:'rectangle'});
  w.sheets[0].store.apply([[16383,0,'Patient ID']]);
  assert.throws(()=>read(w),/cannot be shared/);
});

test('sparse whole worksheet refuses a populated hidden column or filtered data, but ignores hidden empty columns', () => {
  const w=book([cell(16383,2,5)],{columns:16384,rows:3}), sheet=w.sheets[0];
  for (const span of [{columns:true,first:16383,last:16383},{columns:false,first:2,last:2},{columns:false,first:0,last:0}]) {
    sheet.hiddenSpans=[span];
    assert.deepEqual(pick(w),{empty:true,notice:'hidden'});
  }
  sheet.hiddenSpans=[{columns:true,first:1,last:16382}];
  assert.equal(pick(w).whole,true);
  sheet.hidden=true;
  assert.deepEqual(pick(w),{empty:true});
});

test('compact whole worksheet still counts every retained row and column, including gaps', () => {
  const w=book([cell(16383,1999,5)],{columns:16384});
  assert.equal(pick(w).lastRow,2000);
  assert.equal(read(w).columns[1].values.at(-1),'5');
  w.sheets[0].store.apply([[16383,2000,'8']]);
  assert.deepEqual(pick(w),{empty:true,notice:'large'});
  const wide=book(Array.from({length:31},(_,i)=>cell(i+1,1,i)));
  assert.equal(pick(wide).columns.length,32);
  wide.sheets[0].store.apply([[32,1,'88']]);
  assert.deepEqual(pick(wide),{empty:true,notice:'large'});
});

test('formatting-only last cell and a 201-character heading do not block or truncate the data', () => {
  const title='X'.repeat(201);
  const w=book([], {cells:[cell(0,0,title),cell(0,1,2),cell(0,2,4),cell(0,40000,'',{style:2,percent:true})]});
  assert.equal(pick(w).lastRow,3);
  assert.equal(pick(w,{columns:[0]}).lastRow,3);
  assert.equal(read(w).columns[0].title,title);
});

test('the local summary decides no block or a refusal before asking for data', () => {
  const w=book(), sheet=w.sheets[0];
  sheet.store=new Proxy(sheet.store,{get(store,key) {
    assert.ok(['rows','columns','headerRow','inserts'].includes(key),'unexpected data access: '+String(key));
    return store[key];
  }});
  for (const selection of [{},block(0,1,1,1),{multipleAreas:true},{columns:[0,2]},{rows:[1,3]}])
    assert.deepEqual(local(w,selection),{empty:true});
  assert.deepEqual(local(w,block(0,1,1,4001)),{blocked:'cells'});
  sheet.hiddenSpans=[{columns:false,first:1,last:1}];
  assert.deepEqual(local(w,block(0,1,1,2)),{blocked:'hidden'});
});

test('the local read excludes other columns, rows, workbook metadata, coverage and titles', () => {
  const w=book([cell(0,10,2),cell(1,2,'Private')]), store=w.sheets[0].store;
  const get=store.get.bind(store);
  store.get=(c,r)=>{ assert.equal(c,0); assert.ok(r===1||r===2||r===3); return get(c,r); };
  for (const fn of ['usedColumns','usedRows','unavailableExtent','columnUsedRows','columnTitle','lastUnavailableIn','loaded'])
    store[fn]=()=>assert.fail('unexpected '+fn);
  const result=local(w,block(0,0,1,4));
  assert.deepEqual(result.columns,[{index:0,values:['2','4',null],localKind:'number'}]);
  assert.deepEqual([result.firstRow,result.lastRow,result.rowCount,result.headingsOmitted],[2,4,3,true]);
  for (const key of ['workbook','sheet','rowCoverage','rCode','range']) assert.equal(key in result,false);
});

test('local percentages and dates come from typed snapshot metadata, a read names a percentage column by its unit alone, and saved values do not change', () => {
  const columnar=decodeSnapshot(encodeSnapshot([{name:'X',columns:[
    {col:0,rows:[1,2],kinds:[1,1],nums:[0.25,0.5],extras:[[0,'{"percent":true}'],[1,'{"percent":true}']]},
    {col:1,rows:[1,2],kinds:[kindIndex('datetime'),kindIndex('datetime')],nums:[NaN,NaN],
     texts:[[0,'2024-01-02 00:00:00'],[1,'2024-01-04 00:00:00.125']]},
  ]}])).sheets[0].columns;
  const w=book([],{columnar,cells:[]}), selection=block(0,1,2,2);
  const original=w.export();
  const result=local(w,selection);
  assert.deepEqual(result.columns,[{index:0,localKind:'percent',values:['0.25','0.5']},
    {index:1,localKind:'datetime',values:['2024-01-02 00:00:00','2024-01-04 00:00:00.125']}]);
  assert.deepEqual(read(w,selection).columns,[{index:0,title:'Column A',values:['0.25','0.5'],unit:'percent'},
    {index:1,title:'Column B',rText:true,values:['2024-01-02 00:00:00','2024-01-04 00:00:00.125']}]);
  assert.deepEqual(w.export(),original);
  w.sheets[0].store.apply([[0,1,'0.3']]);
  assert.deepEqual(local(w,selection).columns[0],{index:0,localKind:'percent',values:['0.3','0.5']});
  assert.deepEqual(w.export().sheets[0].cells,[{col:0,row:1,text:'0.3',kind:'number'}]);
  w.sheets[0].store.undo();
  assert.deepEqual(local(w,selection),result);
  assert.deepEqual(w.export(),original);
});

test('fractions, typed ISO text, mixed units, errors and stale formulas are distinct locally', () => {
  const w=book([cell(1,1,'2024-01-02'),cell(1,2,'2024-01-04'),cell(2,1,0.25),cell(2,2,0.5),
    cell(3,1,0.25,{percent:true}),cell(3,2,0.5),cell(4,1,'2024-01-02 00:00:00',{kind:'datetime'}),cell(4,2,2),
    cell(5,1,'#DIV/0!',{kind:'error'}),cell(6,1,'',{formula:'A2+1'})]);
  const result=local(w,block(1,1,6,2));
  assert.equal(result.columns[0].rText,true);
  assert.deepEqual(result.columns.slice(1,4).map(c=>c.localKind),['number','mixed','mixed']);
  assert.equal(result.hasErrors,true);
  assert.equal(result.hasStaleFormulas,true);
});

test('a read gives a column the percentage unit only where every number in it has a percentage format', () => {
  const w=book([cell(1,1,0.25,{percent:true}),cell(1,2,0.5,{percent:true}),cell(2,1,0.25,{percent:true}),cell(2,2,0.5),
    cell(3,1,0.25,{percent:true}),cell(3,2,'n/a'),cell(4,1,'25%'),cell(4,2,'50%')]);
  const columns=read(w,block(0,1,5,2)).columns;
  assert.deepEqual(columns.map(c=>c.unit),[undefined,'percent',undefined,'percent',undefined]);
  // Text beside the percentages does not take the unit away (Windows observes numbers only); the format string never goes.
  assert.deepEqual(columns[3],{index:3,title:'Column D',values:['0.25','n/a'],rText:true,unit:'percent'});
  for (const column of columns) for (const key of Object.keys(column)) assert.ok(['index','title','values','rText','unit'].includes(key),key);
});

test('local whole rows and columns keep only their own bounds, including on a small worksheet', () => {
  const w=book([cell(1,1,5),cell(2,1499,17)]), store=w.sheets[0].store;
  assert.equal(pick(w,{columns:[0,1]}).lastRow,1500);
  assert.deepEqual(pick(w,{rows:[1]}).columns,[0,1,2]);
  for (const fn of ['usedColumns','usedRows','unavailableExtent','columnTitle','loaded'])
    store[fn]=()=>assert.fail('unexpected '+fn);
  const get=store.get.bind(store);
  store.get=(c,r)=>{ assert.ok(c===0||c===1); assert.ok(r===1||r===2); return get(c,r); };
  store.cols[2].used=()=>assert.fail('unselected data consulted');
  const columns=local(w,{columns:[0,1]});
  assert.equal(columns.lastRow,3);
  assert.deepEqual(columns.columns.map(c=>[c.index,c.values]),[[0,['2','4']],[1,['5',null]]]);
  assert.deepEqual(local(w,{columns:[4]}),{blocked:'rectangle'});
  for (const c of [0,1]) store.cols[c].used=()=>assert.fail('a local row consulted whole columns');
  assert.deepEqual(local(w,{rows:[1]}).columns.map(c=>[c.index,c.values]),[[0,['2']],[1,['5']]]);
  assert.deepEqual(local(w,{rows:[7]}),{blocked:'rectangle'});
});
