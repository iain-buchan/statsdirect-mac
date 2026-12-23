import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {tutorData,tutorInfo,worksheetAIData,copilotSelection} from './tutor-data.mjs';
const a=[312,242,340,388,296,254,391,402,290],b=[300,201,232,312,220,256,328,330,231];
function book(){const w=new WorkbookStore();w.load({name:'test.xlsx',sheets:[{name:'PEFR',rows:1000,columns:32,headerRow:true,cells:[...["Before","After","Other"].map((text,col)=>({col,row:0,text,kind:'text'})),...[a,b,[99]].flatMap((values,col)=>values.map((v,row)=>({col,row:row+1,text:String(v),kind:'number'})))]},{name:'Hidden',hidden:true,rows:1,columns:1,cells:[]}]});return w;}
test('selected PEFR columns contain exactly nine paired rows, no padded sheet area',()=>{const d=tutorData(book(),0,{columns:[0,1]});assert.equal(d.rowCount,9);assert.equal(d.firstRow,2);assert.equal(d.lastRow,10);assert.deepEqual(d.columns.map(c=>c.values),[a,b].map(v=>v.map(String)));assert.equal(d.complete,true);});
test('AI distinguishes a five-row discovery read from nine PEFR pairs without sharing the extra cells', () => {
  const w = book();
  w.sheets[0].store.apply([[2, 298, 'Private unrelated value']]);
  const short = {columns:[0,1], firstRow:1, lastRow:6};
  const preview = worksheetAIData(w, 0, {}, short);
  assert.deepEqual(preview.rowCoverage, {firstDataRow:2, lastDataRow:10, hasEarlierRows:false, hasLaterRows:true});
  assert.equal(preview.selectedRows,false);
  assert.equal(preview.rowCount, 5);
  assert.deepEqual(preview.columns[0].values, a.slice(0,5).map(String));
  assert.doesNotMatch(JSON.stringify(preview), /Private unrelated value|391/);
  for (const read of [worksheetAIData(w,0,{}, {columns:[0,1]}),
                       worksheetAIData(w,0,{columns:[0,1]}),
                       worksheetAIData(w,0,{}, {...short,lastRow:299})]) {
    assert.equal(read.rowCount, 9);
    assert.deepEqual(read.rowCoverage, {firstDataRow:2, lastDataRow:10, hasEarlierRows:false, hasLaterRows:false});
  }
  assert.ok(!('rowCoverage' in tutorData(w,0,{},short)), 'other tutor clients keep their existing contract');
});
test('AI recognises the selected rows only for the exact selection, including header, sheet and columns', () => {
  const w = book(), rectangle = {range:{x:0,y:0,width:2,height:6}};
  const selected = worksheetAIData(w,0,rectangle);
  assert.deepEqual(selected.rowCoverage, {firstDataRow:2, lastDataRow:10, hasEarlierRows:false, hasLaterRows:true});
  assert.equal(selected.selectedRows,true);
  assert.equal(worksheetAIData(w,0,rectangle,{firstRow:2,lastRow:6}).selectedRows, true);
  assert.equal(worksheetAIData(w,0,rectangle,{lastRow:5}).selectedRows, false);
  assert.match(worksheetAIData(w,0,rectangle,{columns:[2]}).selectionError, /selected cells/);
  assert.equal(worksheetAIData(w,0,{columns:[0,1]},{lastRow:6}).selectedRows, false);
  assert.equal(worksheetAIData(w,0,{rows:[1,2,3,4,5]},{columns:[0,1]}).selectedRows, true);
  assert.match(worksheetAIData(w,1,rectangle,{sheetIndex:0, columns:[0,1], firstRow:2,lastRow:6}).selectionError, /selection/);
  assert.equal(worksheetAIData(w,0,{multipleAreas:true},{columns:[0,1], firstRow:2,lastRow:6}).selectedRows, false);
});
test('a five-pair selection stays bounded on every AI read, including the first and a wider retry', () => {
  const w = book(), rect = {range:{x:0,y:1,width:2,height:5}};
  const read = (args, scope) => worksheetAIData(w,0,rect,args,scope);
  const wide = {columns:[0,1],firstRow:2,lastRow:10};
  const blocked = result => {
    assert.deepEqual(Object.keys(result), ['selectionError']);
    assert.match(result.selectionError,/rows 2 to 6.*documentId/);
  };
  blocked(read(wide));
  const five = read({});
  assert.equal(five.selectedRows, true);
  assert.equal(five.rowCoverage.hasLaterRows, true);
  assert.deepEqual(five.columns.map(c => c.values), [a,b].map(v=>v.slice(0,5).map(String)));
  blocked(read(wide));
  blocked(read({firstRow:7,lastRow:10,columns:[1]}));
  blocked(read({lastRow:7,columns:[1,0],allRows:true}));
  blocked(read({columns:[0,2]}, {selectedOnly:true}));
  blocked(read({columns:[0,2]}));
  blocked(read({...wide,columns:[0,2]}, {allRows:true}));
  const header = read({firstRow:1,lastRow:6,columns:[0,1]});
  assert.equal(header.selectedRows,true);
  assert.deepEqual(header.columns,five.columns);
  assert.equal(read({firstRow:3,lastRow:4,columns:[1]}).rowCount,2);
  assert.equal(read(wide,{allRows:true}).rowCount,9);
  assert.equal(tutorData(w,0,rect,wide).rowCount,9, 'other assistants keep their own range policy');
});
test('an approved source can override a different selection only for its exact ordered range', () => {
  const w = book(), rect = {range:{x:0,y:3,width:2,height:3}};
  const report = {sheet:'PEFR',first:2,last:10,columns:[0,1]};
  const read = (args,scope={report}) => worksheetAIData(w,0,rect,{columns:[0,1],firstRow:2,lastRow:10,...args},scope);
  assert.equal(read({firstRow:1}).rowCount,9);
  assert.equal(read({}).rowCount,9);
  for (const result of [read({},{report,selectedOnly:true}), read({},{report:{...report,sheet:'Other'}}),
                         read({columns:[1,0]}), read({lastRow:9}),read({firstRow:3}),read({lastRow:11})]) {
    assert.match(result.selectionError,/rows 4 to 6/);
  }
});
test('row selections, data in row one, heading-only ranges and gaps never add observations', () => {
  const w=book(), s=w.sheets[0].store;
  s.apply([[0,3,''],[1,3,'']]);
  const scoped = (sel,opts) => worksheetAIData(w,0,sel,opts,{selectedOnly:true});
  const rows = {rows:[1,2,3,4,5]};
  assert.deepEqual(scoped(rows,{columns:[0]}).columns[0].values,['312','242',null,'388','296']);
  assert.match(scoped(rows,{columns:[0],lastRow:10}).selectionError,/rows 2 to 6/);
  // Areas on different rows bound no read (Windows 5.4.15): a read with its own columns and rows goes, one without is refused
  // with the areas named, and nobody is told to select one range.
  for (const apart of [{rows:[1,2,5]}, {multipleAreas:true}, {multipleAreas:true,areas:[{x:0,y:1,width:1,height:2},{x:0,y:5,width:1,height:1}]}]) {
    const read = scoped(apart,{columns:[0],firstRow:2,lastRow:6});
    assert.equal(read.selectionError, undefined);
    assert.deepEqual(read.columns[0].values,['312','242',null,'388','296']);
  }
  assert.throws(() => scoped({rows:[1,2,5]},{columns:[0]}), {message:'The selection has separate areas on different rows: 2:3, 6:6. Read each area in its own read, with its columns, firstRow and lastRow.'});
  assert.match(scoped({range:{x:0,y:0,width:2,height:1}},{lastRow:10}).selectionError,/only headings/);
  const mid = {range:{x:0,y:2,width:2,height:4}};
  assert.match(scoped(mid,{firstRow:1}).selectionError,/rows 3 to 6/);
  s.headerRow=false;
  assert.match(scoped(rows,{columns:[0],firstRow:1}).selectionError,/rows 2 to 6/);
  assert.equal(scoped({range:{x:0,y:14,width:1,height:1}},{columns:[0,1],firstRow:2,lastRow:10}).rowCount,9);
});
test('AI checks both ends against populated rows, preserves holes and never widens a bounded read', () => {
  const w = book(), s = w.sheets[0].store;
  s.apply([[0,1,''],[1,1,''],[0,5,''],[1,5,'']]);
  const data = worksheetAIData(w,0,{}, {columns:[1,0], firstRow:3,lastRow:10});
  assert.deepEqual(data.rowCoverage, {firstDataRow:3,lastDataRow:10,hasEarlierRows:false,hasLaterRows:false});
  assert.equal(data.columns[0].values[3],null);
  assert.equal(worksheetAIData(w,0,{}, {columns:[0,1],firstRow:4}).rowCoverage.hasEarlierRows,true);
  assert.deepEqual(worksheetAIData(w,0,{}, {columns:[0,1],firstRow:4,lastRow:6}).rowCoverage,
    {firstDataRow:3,lastDataRow:10,hasEarlierRows:true,hasLaterRows:true});
  assert.deepEqual(worksheetAIData(w,0,{}, {columns:[3],firstRow:2,lastRow:5}).rowCoverage,
    {firstDataRow:null,lastDataRow:null,hasEarlierRows:false,hasLaterRows:false});
  s.headerRow=false;
  assert.equal(worksheetAIData(w,0,{}, {columns:[0],firstRow:2}).rowCoverage.firstDataRow,1);
  s.rows=1048576;
  s.apply([[0,1048575,'42']]);
  assert.equal(worksheetAIData(w,0,{}, {columns:[0],lastRow:6}).rowCoverage.lastDataRow,1048576);
  assert.throws(()=>worksheetAIData(w,0,{}, {columns:[0]}), /not been sampled/);
  s.headerRow=true;
  s.apply([[0,0,'Patient ID']]);
  assert.throws(()=>worksheetAIData(w,0,{}, {columns:[0],lastRow:6}), /cannot be shared/);
  assert.throws(()=>worksheetAIData(w,0,{}, {sheetIndex:1,columns:[0]}), /Show this worksheet/);
});
test('worksheet reads spanning configured headings return titles and only the nine paired values', () => {
  const w = book();
  const selected = {columns: [0, 1]};
  const defaultRead = tutorData(w, 0, selected);
  assert.equal(defaultRead.headingsOmitted, undefined);
  const expectedTitles = ['Before', 'After'];
  const expectedValues = [a, b].map(values => values.map(String));

  for (const read of [
    () => tutorData(w, 0, selected, {sheetIndex: 0, columns: [0, 1], firstRow: 1, lastRow: 11}),
    () => tutorData(w, 0, {range: {x: 0, y: 0, width: 2, height: 11}}),
  ]) {
    const data = read();
    assert.deepEqual([data.firstRow, data.lastRow, data.rowCount], [2, 10, 9]);
    assert.deepEqual(data.columns.map(column => column.title), expectedTitles);
    assert.deepEqual(data.columns.map(column => column.values), expectedValues);
    assert.equal(data.headingsOmitted, 'Row 1 is configured as column headings. The headings are returned as column titles, not as data values.');
    assert.equal(data.blankRowsOmitted, 'Rows 11 to 11 are blank in every requested column and were left out.');
  }

  assert.deepEqual(tutorData(w, 0, selected, {firstRow: 1}).columns.map(column => column.values), expectedValues);
});

test('heading-only selections are refused but row 1 is literal with headings off', () => {
  const w = book();
  const selected = {columns: [0, 1]};
  assert.throws(() => tutorData(w, 0, selected, {firstRow: 1, lastRow: 1}), /nonempty data range/);
  assert.throws(() => tutorData(w, 0, {range: {x: 0, y: 0, width: 2, height: 1}}), /nonempty data range/);

  w.sheets[0].store.headerRow = false;
  const data = tutorData(w, 0, selected, {firstRow: 1, lastRow: 11});
  assert.deepEqual([data.firstRow, data.lastRow, data.rowCount], [1, 10, 10]);
  assert.deepEqual(data.columns.map(column => column.values[0]), ['Before', 'After']);
  assert.equal(data.headingsOmitted, undefined);
});

test('the dataset says whether row 1 holds the titles, for the run record of a tutor-run analysis',()=>{const w=book();assert.equal(tutorData(w,0,{columns:[0,1]}).headerRow,true);w.sheets[0].store.headerRow=false;assert.equal(tutorData(w,0,{columns:[0,1]},{firstRow:2,lastRow:10}).headerRow,false);});
test('multiple areas never become an implicit tutor read; bounded requests and metadata remain available', () => {
  const w = book(), selected = {multipleAreas: true};
  const info = tutorInfo(w, 0, selected);
  assert.deepEqual(info.sheets.map(sheet => sheet.name), ['PEFR', 'Hidden']);
  assert.equal(info.sheets[0].multipleAreas, true);
  assert.equal(info.sheets[0].range, undefined);
  assert.equal(info.sheets[0].selection, undefined);
  assert.equal(info.sheets[1].multipleAreas, undefined);
  for (const options of [{}, {columns:[1]}, {firstRow:2,lastRow:3}, {columns:[1],firstRow:2}, {columns:null,firstRow:2,lastRow:3}])
    assert.throws(() => tutorData(w, 0, selected, options), {message:'The selection has separate areas on different rows. Read each area in its own read, with its columns, firstRow and lastRow.'});
  const explicit = {sheetIndex:0,columns:[1],firstRow:2,lastRow:3};
  assert.deepEqual(tutorData(w, 0, selected, explicit).columns[0].values, ['300','201']);
  assert.throws(() => tutorData(w, 0, selected, {...explicit,sheetIndex:1}), /Show this worksheet/);
  w.sheets[0].store.apply([[1,0,'Patient ID']]);
  assert.throws(() => tutorData(w, 0, selected, explicit), /cannot be shared/);
});
// Windows 5.4.15 (tests/Learning/WorksheetAnalysis.cs): several separate areas are read as they are selected, and the assistant
// is never told to have one rectangle selected.
test('columns selected apart are read as selected, without the columns between; areas on different rows are named, one read each', () => {
  const w = book(), rect = (x, y, width, height) => ({x, y, width, height});
  const areas = (...list) => ({multipleAreas:true, areas:list});
  const apart = tutorData(w, 0, areas(rect(0,0,1,4), rect(2,0,1,4)));
  assert.deepEqual(apart.columns.map(column => column.index), [0,2]);
  assert.deepEqual([apart.firstRow, apart.lastRow, apart.columns[1].title], [2, 4, 'Other']);
  assert.deepEqual(apart.columns.map(column => column.values), [['312','242','340'],['99',null,null]]);
  assert.deepEqual(tutorData(w, 0, areas(rect(2,0,1,4), rect(0,0,1,4))).columns.map(column => column.index), [2,0]);
  assert.deepEqual(tutorData(w, 0, areas(rect(1,1,2,3), rect(0,1,2,3))).columns.map(column => column.index), [1,2,0]);
  const info = tutorInfo(w, 0, areas(rect(0,1,1,5), rect(2,1,1,5))).sheets[0];
  assert.deepEqual([info.selection, info.range, info.multipleAreas], [[0,2], {first:2,last:6}, undefined]);
  // The user's own question about the selection is held to those columns and rows.
  const scoped = (options) => worksheetAIData(w, 0, areas(rect(0,1,1,5), rect(2,1,1,5)), options, {selectedOnly:true});
  assert.deepEqual(scoped({}).columns.map(column => column.index), [0,2]);
  assert.match(scoped({columns:[1]}).selectionError, /Use only the selected cells/);
  assert.match(scoped({lastRow:9}).selectionError, /rows 2 to 6/);
  const told = [areas(rect(0,0,2,2), rect(0,3,2,1)), areas(rect(0,0,1,4), {wholeColumns:true,x:2,width:1}), areas(rect(0,0,1,1), {wholeRows:true,count:2,y:4,height:2})]
    .map(selection => { try { tutorData(w, 0, selection); return ''; } catch (error) { return error.message; } });
  assert.deepEqual(told, ['A1:B2, A4:B4', 'A1:A4, C:C', 'A1, 5:6'].map(names =>
    `The selection has separate areas on different rows: ${names}. Read each area in its own read, with its columns, firstRow and lastRow.`));
  assert.ok(told.every(message => !/rectang|select one|continuous/i.test(message)));
  const many = areas(...Array.from({length:10}, (_, i) => rect(0, 2*i, 1, 1)));
  assert.throws(() => tutorData(w, 0, many), /: A1, A3, A5, A7, A9, A11, A13, A15, and 2 more\. Read each area/);
  const named = tutorData(w, 0, areas(rect(0,0,2,2), rect(0,3,2,1)), {columns:[0,1], firstRow:4, lastRow:4});
  assert.deepEqual([named.columns.map(column => column.index), named.firstRow, named.rowCount], [[0,1], 4, 1]);
});
test('rectangular selection and column order are exact; internal blanks never shift a pair',()=>{const w=book();w.sheets[0].store.apply([[0,3,'']]);const d=tutorData(w,0,{columns:[1,0]},{firstRow:3,lastRow:5});assert.deepEqual(d.columns.map(c=>c.values),[['201','232','312'],['242',null,'388']]);assert.equal(d.rowCount,3);const rectangle=tutorData(w,0,{range:{x:0,y:1,width:2,height:2}});assert.deepEqual(rectangle.columns.map(c=>c.values),[['312','242'],['300','201']]);});
test('metadata has headings and selection but no cell values',()=>{const info=tutorInfo(book(),0,{columns:[0,1]});assert.equal(info.sheets[0].columns[0].title,'Before');assert.deepEqual(info.sheets[0].selection,[0,1]);assert.equal(JSON.stringify(info).includes('312'),false);});
test('hidden sheets, malformed arguments and oversized reads are rejected, never sampled',()=>{const w=book();for(const options of [{sheetIndex:1},{columns:'0'},{columns:[0,0]},{columns:[32]},{columns:[0,1,2],firstRow:0},{columns:[0,1],firstRow:'1',lastRow:11},{columns:[0,1],firstRow:1,lastRow:11.5},{columns:[0,1,2],firstRow:1,lastRow:1048577},{columns:[0,1],firstRow:5,lastRow:4}])assert.throws(()=>tutorData(w,0,{},options));const s=w.sheets[0].store;s.rows=10000;s.apply(Array.from({length:2990},(_,i)=>[0,10+i,String(i)]));assert.throws(()=>tutorData(w,0,{}, {columns:[0,1],lastRow:3000}),/not been sampled/);assert.throws(()=>tutorData(w,0,{rows:[1,3]}),/separate areas on different rows: 2:2, 4:4\. Read each area in its own read/);});
test('rows at the end of a request that are blank in every requested column are left out and named (Windows 5.3.24)',()=>{const w=book();
  const past=tutorData(w,0,{},{columns:[0,1],firstRow:2,lastRow:10000});assert.deepEqual([past.firstRow,past.lastRow,past.rowCount],[2,10,9]);assert.deepEqual(past.columns.map(c=>c.values),[a,b].map(v=>v.map(String)));
  assert.equal(past.blankRowsOmitted,'Rows 11 to 10000 are blank in every requested column and were left out.');
  // The limit of 4,000 cells applies to the cells returned: 9,999 requested rows of two columns hold 18 cells.
  const short=tutorData(w,0,{},{columns:[2],firstRow:2,lastRow:10});assert.deepEqual([short.lastRow,short.rowCount,short.columns[0].values],[2,1,['99']]);assert.equal(short.blankRowsOmitted,'Rows 3 to 10 are blank in every requested column and were left out.');
  // A blank row inside the data stays; so does a row that is blank in one requested column only; nothing is named when nothing is left out.
  w.sheets[0].store.apply([[0,9,''],[0,5,''],[1,5,'']]);const kept=tutorData(w,0,{},{columns:[0,1],firstRow:2,lastRow:12});assert.deepEqual([kept.lastRow,kept.columns[0].values.at(-1),kept.columns[1].values.at(-1),kept.columns[0].values[4]],[10,null,'231',null]);
  assert.equal(kept.blankRowsOmitted,'Rows 11 to 12 are blank in every requested column and were left out.');assert.equal('blankRowsOmitted' in tutorData(w,0,{columns:[0,1]}),false);assert.equal('blankRowsOmitted' in tutorData(w,0,{},{columns:[0,1],firstRow:2,lastRow:10}),false);
  // A request whose rows are all blank keeps its first row, as Windows does, and a rectangle dragged below the data is trimmed.
  const empty=tutorData(w,0,{},{columns:[2],firstRow:5,lastRow:400});assert.deepEqual([empty.firstRow,empty.lastRow,empty.columns[0].values],[5,5,[null]]);assert.equal(empty.blankRowsOmitted,'Rows 6 to 400 are blank in every requested column and were left out.');
  const dragged=tutorData(book(),0,{range:{x:0,y:1,width:2,height:500}});assert.deepEqual([dragged.firstRow,dragged.lastRow],[2,10]);assert.equal(dragged.blankRowsOmitted,'Rows 11 to 501 are blank in every requested column and were left out.');});
test('formula caches and Excel errors are exposed for native engine validation',()=>{const w=book(),s=w.sheets[0].store;s.setLoaded([{col:0,row:1,text:s.get(0,1),kind:'number',formula:'SUM(A3:A4)'}]);s.formulasStale=true;assert.equal(tutorData(w,0,{columns:[0,1]}).hasStaleFormulas,true);s.formulasStale=false;s.setLoaded([{col:0,row:1,text:'',kind:'blank',formula:'SUM(A3:A4)'}]);assert.equal(tutorData(w,0,{columns:[0,1]}).hasStaleFormulas,true);s.setLoaded([{col:1,row:1,text:'#DIV/0!',kind:'error'}]);assert.equal(tutorData(w,0,{columns:[0,1]}).hasErrors,true);});

test('identifier headings are withheld and their values cannot be read, including beyond the metadata preview',()=>{
 const w=book(),s=w.sheets[0].store;
 for(const heading of ['Name','date_of_birth','PatientID','NHS number','Post code','Hospital no.','free-text notes']){
  s.apply([[2,0,heading],[2,1,'SYNTHETIC-IDENTIFIER']]);
  const info=tutorInfo(w,0,{});
  assert.equal(info.sheets[0].columns[2].withheld,true);
  assert.equal(info.sheets[0].columns[2].title,'[Withheld: possible identifier]');
  for(const selection of [{},{columns:[2]}])assert.throws(()=>tutorData(w,0,selection,{firstRow:2,lastRow:2}),/cannot be shared/);
  assert.throws(()=>tutorData(w,0,{}, {columns:[0,2],firstRow:2,lastRow:2}),/cannot be shared/);
  assert.throws(()=>tutorData(w,0,{}, {columns:[0,2],firstRow:1,lastRow:3}),/cannot be shared/);
  assert.equal(tutorData(w,0,{}, {columns:[0,1]}).rowCount,9);
 }
 s.growColumns(140);s.apply([[139,0,'DOB'],[139,1,'SYNTHETIC-IDENTIFIER']]);
 assert.throws(()=>tutorData(w,0,{}, {columns:[139],firstRow:2,lastRow:2}),/cannot be shared/);
});

test('With no block selected the whole worksheet in view goes to Claude, Copilot and Gemini',()=>{
  const w=book();
  // One cell, nothing, several areas, separate columns and separate rows are not a block (Windows 5.4.12).
  // The third column holds only its heading, Other: everything on the worksheet goes, not a choice of columns.
  const whole={columns:[0,1,2],firstRow:1,lastRow:10,sheetIndex:0,whole:true};
  for(const choice of [{},{range:{x:1,y:2,width:1,height:1}},{multipleAreas:true},{columns:[0,2]},{rows:[1,3]}])
    assert.deepEqual(copilotSelection(w,0,choice),whole);
  // What is highlighted travels with the whole worksheet when it is more than the lone cell.
  assert.deepEqual(copilotSelection(w,0,{multipleAreas:true},'A2:A6,C2:C6'),{...whole,highlighted:'A2:A6,C2:C6'});
  const read=worksheetAIData(w,0,{},whole,{selectedOnly:true});
  assert.deepEqual(read.columns.slice(0,2).map(c=>c.values),[a,b].map(v=>v.map(String)));
  // A block is sent as it is, or refused with the reason.
  for(const choice of [{range:{x:0,y:0,width:2,height:1}},
    {range:{x:0,y:0,width:33,height:2}},{range:{x:-1,y:0,width:3,height:2}}])
    assert.deepEqual(copilotSelection(w,0,choice),{blocked:'rectangle'});
  assert.deepEqual(copilotSelection(w,0,{range:{x:0,y:0,width:32,height:126}}),{blocked:'cells'});
  // Columns chosen by their headings run from row 1 to the last used row, in sheet order, as on Windows.
  const columns=copilotSelection(w,0,{columns:[1,0]});
  assert.deepEqual(columns,{columns:[0,1],firstRow:1,lastRow:10,sheetIndex:0});
  assert.deepEqual(worksheetAIData(w,0,{columns:[1,0]},columns,{selectedOnly:true}).columns.map(c=>c.values),[a,b].map(v=>v.map(String)));
  // Whole rows are their used columns: Other holds nothing in rows 3 and 4 and still goes with them.
  assert.deepEqual(copilotSelection(w,0,{rows:[2,1,3]}),{columns:[0,1,2],firstRow:2,lastRow:4,sheetIndex:0});
  assert.deepEqual(copilotSelection(w,0,{rows:[2,3]}),{columns:[0,1,2],firstRow:3,lastRow:4,sheetIndex:0});
  const range={x:0,y:1,width:2,height:5};
  assert.deepEqual(copilotSelection(w,1,{range}),{blocked:'rectangle'});
  const options=copilotSelection(w,0,{range});
  assert.deepEqual(options,{columns:[0,1],firstRow:2,lastRow:6,sheetIndex:0});
  const data=worksheetAIData(w,0,{range},options,{selectedOnly:true});
  assert.equal(data.rowCount,5);
  assert.deepEqual(data.columns.map(c=>c.values),[a,b].map(v=>v.slice(0,5).map(String)));
});
test('A worksheet that cannot be sent whole sends no cells and says why',()=>{
  const w=book(),sheet=w.sheets[0],store=sheet.store;
  sheet.hiddenSpans=[{columns:false,first:3,last:4}];
  assert.deepEqual(copilotSelection(w,0,{}),{empty:true,notice:'hidden'});
  sheet.hiddenSpans=[{columns:true,first:1,last:1}];
  assert.deepEqual(copilotSelection(w,0,{multipleAreas:true},'A1,B3'),{empty:true,notice:'hidden'});
  // A hidden column that holds nothing, and hidden rows below the data, do not stop it.
  sheet.hiddenSpans=[{columns:true,first:5,last:5},{columns:false,first:40,last:50}];
  assert.equal(copilotSelection(w,0,{}).whole,true);
  sheet.hiddenSpans=[{columns:false,first:0,last:0}];
  assert.deepEqual(copilotSelection(w,0,{}),{empty:true,notice:'hidden'});
  sheet.hiddenSpans=[];
  // More than 4,000 cells or more than 32 columns that hold anything.
  const tall=book(),t=tall.sheets[0].store;
  t.apply([[0,2500,'1']]);
  assert.deepEqual(copilotSelection(tall,0,{}),{empty:true,notice:'large'});
  assert.equal(copilotSelection(tall,0,{range:{x:0,y:1,width:2,height:5}}).firstRow,2);
});
test('Copilot refuses hidden columns, filtered rows and hidden headers before any values travel',()=>{
  const w=book(),sheet=w.sheets[0];
  const take=(x,y,width,height)=>copilotSelection(w,0,{range:{x,y,width,height}});
  sheet.hiddenSpans=[{columns:true,first:2,last:2},{columns:false,first:2,last:3}];
  assert.deepEqual(take(0,1,2,5),{blocked:'hidden'});
  assert.deepEqual(copilotSelection(w,0,{columns:[0,1]}),{blocked:'hidden'});
  assert.deepEqual(take(1,4,2,2),{blocked:'hidden'});
  assert.equal(take(0,4,2,2).firstRow,5);
  assert.equal(take(0,1,2,1).lastRow,2);
  sheet.hiddenSpans.push({columns:false,first:0,last:0});
  assert.deepEqual(take(0,4,2,2),{blocked:'hidden'});
});

test('Whole columns and rows that cells elsewhere would refuse are bounded by what they hold (Windows 5.4.13)',()=>{
  const sheetOf=(columns,cells)=>{const w=new WorkbookStore();w.load({name:'far.xlsx',sheets:[{name:'S',rows:5000,columns,headerRow:true,cells}]});return w;};
  const cell=(col,row,text,kind='number')=>({col,row,text,kind});
  const small=[cell(0,0,'Before','text'),cell(1,0,'After','text'),cell(0,1,'1'),cell(1,1,'2'),cell(0,2,'3'),cell(1,2,'4')];
  // A:B with a value in C2001: the two columns end at row 3. Before, the block ran to row 2001 and was refused as too large.
  let w=sheetOf(40,[...small,cell(2,2000,'9')]);
  assert.deepEqual(copilotSelection(w,0,{columns:[0,1]}),{columns:[0,1],firstRow:1,lastRow:3,sheetIndex:0});
  assert.deepEqual(copilotSelection(w,0,{range:{x:0,y:0,width:2,height:3}}),{columns:[0,1],firstRow:1,lastRow:3,sheetIndex:0});
  // The block that can be sent as it is stays as it was: with the value in C1500, A:B still runs to row 1500.
  w=sheetOf(40,[...small,cell(2,1499,'9')]);
  assert.deepEqual(copilotSelection(w,0,{columns:[0,1]}),{columns:[0,1],firstRow:1,lastRow:1500,sheetIndex:0});
  // Row 2 with a value in AG11: the row is its columns A and B. Before, it spanned 33 columns and was refused.
  w=sheetOf(40,[...small,cell(32,10,'9')]);
  assert.deepEqual(copilotSelection(w,0,{rows:[1]}),{columns:[0,1],firstRow:2,lastRow:2,sheetIndex:0});
  // Rows bounded by what they hold start at their first held column: D6 and F7 on a worksheet used out to AN.
  w=sheetOf(40,[...small,cell(3,5,'7'),cell(5,6,'8'),cell(39,20,'9')]);
  assert.deepEqual(copilotSelection(w,0,{rows:[5,6]}),{columns:[3,4,5],firstRow:6,lastRow:7,sheetIndex:0});
  // Rows that can be sent with the worksheet's used columns keep them, as before.
  w=sheetOf(40,[...small,cell(3,5,'7'),cell(5,6,'8')]);
  assert.deepEqual(copilotSelection(w,0,{rows:[5,6]}),{columns:[0,1,2,3,4,5],firstRow:6,lastRow:7,sheetIndex:0});
  // A cell far away inside the selection still counts, and the limits refuse the block.
  w=sheetOf(40,[...small,cell(32,1,'9')]);
  assert.deepEqual(copilotSelection(w,0,{rows:[1]}),{blocked:'rectangle'});
  w=sheetOf(40,[...small,cell(1,4500,'9')]);
  assert.deepEqual(copilotSelection(w,0,{columns:[0,1]}),{blocked:'cells'});
  // Rows that hold nothing, on a worksheet too wide to send, are still refused.
  w=sheetOf(40,[...small,cell(32,10,'9')]);
  assert.deepEqual(copilotSelection(w,0,{rows:[20,21]}),{blocked:'rectangle'});
  // A hidden row inside the bounded columns is refused, never left out; hidden rows below what they hold are not in the block.
  w=sheetOf(40,[...small,cell(2,2000,'9')]);
  w.sheets[0].hiddenSpans=[{columns:false,first:2,last:2}];
  assert.deepEqual(copilotSelection(w,0,{columns:[0,1]}),{blocked:'hidden'});
  w.sheets[0].hiddenSpans=[{columns:false,first:10,last:12}];
  assert.equal(copilotSelection(w,0,{columns:[0,1]}).lastRow,3);
  // A formula with no saved result at the end of a bounded column is inside the block (reliability audit A3).
  w=sheetOf(40,[...small,{col:0,row:3,text:'',kind:'blank',formula:'A2+A3'},cell(2,2000,'9')]);
  assert.equal(copilotSelection(w,0,{columns:[0,1]}).lastRow,4);
});
test('The whole worksheet counts the columns that hold anything, however far apart (Windows 5.4.13)',()=>{
  const w=new WorkbookStore();
  w.load({name:'apart.xlsx',sheets:[{name:'S',rows:100,columns:16384,headerRow:false,cells:[
    ...[0,1,2].map(row=>({col:0,row,text:String(row+1),kind:'number'})),{col:16383,row:2,text:'9',kind:'number'}]}]});
  // A1:A3 and XFD3: two columns of three rows. Before, the rectangle around them (49,152 positions) sent no cells.
  const whole=copilotSelection(w,0,{});
  assert.deepEqual(whole,{columns:[0,16383],firstRow:1,lastRow:3,sheetIndex:0,whole:true});
  const read=worksheetAIData(w,0,{},whole,{selectedOnly:true});
  assert.deepEqual(read.columns.map(c=>c.values),[['1','2','3'],[null,null,'9']]);
  // Thirty-three columns that hold something are still too many.
  const many=new WorkbookStore();
  many.load({name:'many.xlsx',sheets:[{name:'S',rows:100,columns:40,headerRow:false,cells:Array.from({length:33},(_,col)=>({col,row:0,text:'1',kind:'number'}))}]});
  assert.deepEqual(copilotSelection(many,0,{}),{empty:true,notice:'large'});
});
