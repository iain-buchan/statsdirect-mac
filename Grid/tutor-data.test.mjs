import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {tutorData,tutorInfo} from './tutor-data.mjs';
const a=[312,242,340,388,296,254,391,402,290],b=[300,201,232,312,220,256,328,330,231];
function book(){const w=new WorkbookStore();w.load({name:'test.xlsx',sheets:[{name:'PEFR',rows:1000,columns:32,headerRow:true,cells:[...["Before","After","Other"].map((text,col)=>({col,row:0,text,kind:'text'})),...[a,b,[99]].flatMap((values,col)=>values.map((v,row)=>({col,row:row+1,text:String(v),kind:'number'})))]},{name:'Hidden',hidden:true,rows:1,columns:1,cells:[]}]});return w;}
test('selected PEFR columns contain exactly nine paired rows, no padded sheet area',()=>{const d=tutorData(book(),0,{columns:[0,1]});assert.equal(d.rowCount,9);assert.equal(d.firstRow,2);assert.equal(d.lastRow,10);assert.deepEqual(d.columns.map(c=>c.values),[a,b].map(v=>v.map(String)));assert.equal(d.complete,true);});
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
    assert.throws(() => tutorData(w, 0, selected, options), /specify columns and their first and last worksheet rows/);
  const explicit = {sheetIndex:0,columns:[1],firstRow:2,lastRow:3};
  assert.deepEqual(tutorData(w, 0, selected, explicit).columns[0].values, ['300','201']);
  assert.throws(() => tutorData(w, 0, selected, {...explicit,sheetIndex:1}), /Show this worksheet/);
  w.sheets[0].store.apply([[1,0,'Patient ID']]);
  assert.throws(() => tutorData(w, 0, selected, explicit), /cannot be shared/);
});
test('rectangular selection and column order are exact; internal blanks never shift a pair',()=>{const w=book();w.sheets[0].store.apply([[0,3,'']]);const d=tutorData(w,0,{columns:[1,0]},{firstRow:3,lastRow:5});assert.deepEqual(d.columns.map(c=>c.values),[['201','232','312'],['242',null,'388']]);assert.equal(d.rowCount,3);const rectangle=tutorData(w,0,{range:{x:0,y:1,width:2,height:2}});assert.deepEqual(rectangle.columns.map(c=>c.values),[['312','242'],['300','201']]);});
test('metadata has headings and selection but no cell values',()=>{const info=tutorInfo(book(),0,{columns:[0,1]});assert.equal(info.sheets[0].columns[0].title,'Before');assert.deepEqual(info.sheets[0].selection,[0,1]);assert.equal(JSON.stringify(info).includes('312'),false);});
test('hidden sheets, malformed arguments and oversized reads are rejected, never sampled',()=>{const w=book();for(const options of [{sheetIndex:1},{columns:'0'},{columns:[0,0]},{columns:[32]},{columns:[0,1,2],firstRow:0},{columns:[0,1],firstRow:'1',lastRow:11},{columns:[0,1],firstRow:1,lastRow:11.5},{columns:[0,1,2],firstRow:1,lastRow:1048577},{columns:[0,1],firstRow:5,lastRow:4}])assert.throws(()=>tutorData(w,0,{},options));const s=w.sheets[0].store;s.rows=10000;s.apply(Array.from({length:2990},(_,i)=>[0,10+i,String(i)]));assert.throws(()=>tutorData(w,0,{}, {columns:[0,1],lastRow:3000}),/not been sampled/);assert.throws(()=>tutorData(w,0,{rows:[1,3]}),/continuous/);});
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
