import {test} from 'node:test';
import assert from 'node:assert/strict';
import {worksheetInput,worksheetRows,worksheetSelection,refusedWorksheetAnswer,headingsOnly,HEADINGS_ONLY,columnsWanted} from './operation-data.mjs';
const source={name:'Book / Sheet',firstRow:2,rows:4,columns:['A','B'],cells:[{col:0,row:1,text:'12'},{col:0,row:3,text:'14'},{col:1,row:1,text:'20'},{col:1,row:2,text:'21'}]};
test('worksheet selection preserves requested column order, row alignment and missing tail',()=>{
 const value=worksheetInput(source,[1,0],2,4);
 assert.deepEqual(value.columns.map(c=>c.title),['B','A']);
 assert.deepEqual(value.columns[0].values,['20','21','']);
 assert.equal(value.preserveRows,true);
 assert.deepEqual(value.columns[1].values,['12','','14']);
});
test('automatic range follows selected columns instead of unrelated worksheet data',()=>{
 const data={...source,rows:1000,cells:[...source.cells,{col:9,row:999,text:'unrelated'}]};
 assert.deepEqual(worksheetRows(data,[0,1]),{first:2,last:4});
 assert.deepEqual(worksheetRows(data,[1]),{first:2,last:3});
 const range=worksheetRows(data,[0,1]);
 assert.equal(worksheetInput(data,[0,1],range.first,range.last).columns[0].values.length,3);
 // A subsequent matched variable keeps the earlier acquisition's length.
 assert.deepEqual(worksheetRows(data,[1],3),{first:2,last:4});
});
test('cell rectangles preserve their exact row and column selection',()=>{
 const selected=worksheetSelection([],{x:1,y:4,width:2,height:5});
 assert.deepEqual(selected,{selection:[1,2],range:{first:5,last:9}});
 assert.deepEqual(worksheetRows({...source,rows:100,...selected},[1,2]),{first:5,last:9});
 assert.deepEqual(worksheetSelection([],{x:1,y:4,width:1,height:1}),{selection:[1],range:{first:5,last:5}});
 assert.deepEqual(worksheetSelection([1,0],{x:1,y:4,width:2,height:5}),{selection:[1,0]});
});
test('a selection matched to an earlier one is offered that selection\'s rows',()=>{
 // Times were read from rows 3 to 42 (40 values). The deaths and the group identifiers must come from the same rows.
 const sheet={...source,rows:100}, matched={first:3,last:42};
 // Whole columns, or nothing selected: the earlier selection's rows, not 40 rows from the first data row (2 to 41).
 assert.deepEqual(worksheetRows({...sheet,selection:[2]},[2],40,matched),{first:3,last:42,matched:true});
 assert.deepEqual(worksheetRows(sheet,[2],40,matched),{first:3,last:42,matched:true});
 // The cursor resting in a cell, or a rectangle of another size, is not a choice of 40 rows either.
 assert.deepEqual(worksheetRows({...sheet,...worksheetSelection([],{x:2,y:6,width:1,height:1})},[2],40,matched),{first:3,last:42,matched:true});
 assert.deepEqual(worksheetRows({...sheet,...worksheetSelection([],{x:2,y:1,width:1,height:12})},[2],40,matched),{first:3,last:42,matched:true});
 // A rectangle of exactly 40 data rows is the user's own choice and is kept, right or wrong: the engine refuses a misplaced one.
 assert.deepEqual(worksheetRows({...sheet,...worksheetSelection([],{x:2,y:1,width:1,height:40})},[2],40,matched),{first:2,last:41});
 assert.deepEqual(worksheetRows({...sheet,...worksheetSelection([],{x:2,y:0,width:1,height:41})},[2],40,matched),{first:2,last:41});
 assert.deepEqual(worksheetRows({...sheet,...worksheetSelection([],{x:2,y:2,width:1,height:40})},[2],40,matched),{first:3,last:42});
 // Times were dragged past the last row in use: the deaths come from the same rows down to there, and the engine ends the times with them.
 assert.deepEqual(worksheetRows({...sheet,rows:25,selection:[2]},[2],40,matched),{first:3,last:25,matched:true});
 assert.deepEqual(worksheetRows({...sheet,rows:25,...worksheetSelection([],{x:2,y:2,width:1,height:23})},[2],40,matched),{first:3,last:25,matched:true});
 // Rows this worksheet does not have, a count that is not the one asked for, or rows the host does not know: as before.
 assert.deepEqual(worksheetRows({...sheet,rows:2,selection:[2]},[2],40,matched),{first:2,last:41});
 assert.deepEqual(worksheetRows({...sheet,selection:[2]},[2],40,{first:1,last:40}),{first:2,last:41});
 assert.deepEqual(worksheetRows({...sheet,selection:[2]},[2],40,{first:3,last:41}),{first:2,last:41});
 assert.deepEqual(worksheetRows({...sheet,selection:[2]},[2],40,undefined),{first:2,last:41});
 assert.deepEqual(worksheetRows({...sheet,selection:[2]},[2],40,{first:'3',last:'42'}),{first:2,last:41});
 // The column names alone still read nothing, and a selection with no length asked for is not touched.
 assert.deepEqual(worksheetRows({...sheet,...worksheetSelection([],{x:2,y:0,width:1,height:1})},[2],40,matched),{first:2,last:1,none:true});
 assert.deepEqual(worksheetRows({...sheet,selection:[0]},[0],undefined,matched),{first:2,last:4});
 // The rows proposed are read as they stand.
 assert.equal(worksheetInput({...sheet,selection:[2]},[1],3,42).source,source.name+' · rows 3–42');
});
test('a rectangle of the column names alone reads no row, and one that takes in data rows reads exactly those rows',()=>{
 // Headings in A1:B1 with "First row has column names", and 12 and 7 in A2:B2: A1:B1 holds no data.
 const titled={...source,rows:100,cells:[{col:0,row:0,text:'Before'},{col:1,row:0,text:'After'},{col:0,row:1,text:'12'},{col:1,row:1,text:'7'}]};
 const headings={...titled,...worksheetSelection([],{x:0,y:0,width:2,height:1})};
 assert.equal(headingsOnly(headings),true);
 assert.deepEqual(worksheetRows(headings,[0,1]),{first:2,last:1,none:true});
 // Not even a later step that must match an earlier one's length reads row 2.
 assert.deepEqual(worksheetRows(headings,[1],3),{first:2,last:1,none:true});
 // The rows it gives are refused, so a caller that missed `none` still reads nothing.
 assert.throws(()=>worksheetInput(headings,[0,1],2,1),/valid first and last/);
 // A1:B2 and A1:B3 take in rows 2 and 2–3.
 for (const [height,last,values] of [[2,2,[['12'],['7']]],[3,3,[['12',''],['7','']]]]) {
  const rectangle={...titled,...worksheetSelection([],{x:0,y:0,width:2,height})};
  assert.equal(headingsOnly(rectangle),false);
  assert.deepEqual(worksheetRows(rectangle,[0,1]),{first:2,last});
  assert.deepEqual(worksheetInput(rectangle,[0,1],2,last).columns.map(c=>c.values),values);
 }
 // Without the setting row 1 is data; whole columns and a rectangle below row 1 are as before.
 assert.deepEqual(worksheetRows({...headings,firstRow:1},[0,1]),{first:1,last:1});
 assert.equal(headingsOnly({...titled,selection:[0,1]}),false);
 assert.deepEqual(worksheetRows({...titled,...worksheetSelection([],{x:0,y:1,width:2,height:1})},[0,1]),{first:2,last:2});
 assert.match(HEADINGS_ONLY,/^The selection holds only the column names in row 1, so it contains no data\. Select the data below them/);
});
test('internal blank rows and explicit missing final observations survive selection',()=>{
 const data={...source,rows:99,cells:[{col:0,row:1,text:'12'},{col:0,row:3,text:'*'},{col:1,row:1,text:'20'}]};
 assert.deepEqual(worksheetRows(data,[0,1]),{first:2,last:4});
 assert.deepEqual(worksheetInput(data,[0,1],2,4).columns.map(c=>c.values),[['12','','*'],['20','','']]);
});
test('formula safety checks apply only to selected cells',()=>{
 const data={...source,formulasStale:true,cells:[...source.cells,{col:1,row:3,text:'23',formula:'SUM(B2:B3)'}]};
 assert.throws(()=>worksheetInput(data,[1],2,4),/Recalculate/);
 assert.doesNotThrow(()=>worksheetInput(data,[0],2,4));
 assert.throws(()=>worksheetInput({...data,formulasStale:false,cells:[{col:0,row:1,text:'#VALUE!',kind:'error'}]},[0],2,4),/Excel errors/);
});
test('entered tables trim blank tail without dropping explicit missing observations',()=>{
 const table=new EntryTable({minColumns:2});table.paste('1\t2\n*\t3\n\t');
 assert.deepEqual(table.input().columns[0].values,['1','*']);
 const fixed=new EntryTable({minColumns:2,rows:2,fixedRows:true});fixed.paste('1\t2');
 assert.equal(fixed.input().columns[0].values.length,2);
});
test('paste expands without truncating and rejects fixed-table overflow',()=>{
 const table=new EntryTable({minColumns:1,rows:1});table.paste('1\t2\r\n3\t4\r\n');
 assert.deepEqual(table.input().columns.map(c=>c.values),[['1','3'],['2','4']]);
 assert.throws(()=>new EntryTable({minColumns:2,maxColumns:2,rows:2,fixedRows:true}).paste('1\n2\n3'),/larger/);
 assert.throws(()=>worksheetInput(source,[0,0],2,4),/once/);
 assert.throws(()=>worksheetInput(source,[0],0,4),/valid/);
});

const screen={screen:true,rows:2,fixedRows:true,minColumns:2,maxColumns:2,labels:['Present','Absent']};
const block={name:'Book / Counts',firstRow:1,rows:30,columns:['A','B','C','D'],selection:[2,3],range:{first:5,last:6},cells:[{col:0,row:0,text:'999'},{col:2,row:4,text:'12'},{col:3,row:4,text:'3'},{col:2,row:5,text:'0'},{col:3,row:5,text:'17'}]};
import {screenSelection} from './operation-data.mjs';
import {EntryTable} from './entry-table.mjs';
test('screen table fills exactly the highlighted rectangle in worksheet orientation',()=>{
 assert.deepEqual(screenSelection(block,screen),[['12','3'],['0','17']]);
 assert.deepEqual(new EntryTable(screen,block).store.columns,['Present','Absent']);
 assert.deepEqual(screenSelection({...block,cells:block.cells.slice(0,-1)},screen),[['12','3'],['0','']]);
 assert.equal(screenSelection({...block,range:undefined},screen),null);
 assert.equal(screenSelection(block,{...screen,screen:false}),null);
});
test('screen selection never crops an oversized block or bypasses formula safety',()=>{
 assert.throws(()=>screenSelection({...block,range:{first:5,last:7}},screen),/not been copied/);
 assert.throws(()=>screenSelection({...block,selection:[1,2,3]},screen),/not been copied/);
 assert.match(new EntryTable(screen,{...block,selection:[1]}).error,/not been copied/);
 assert.throws(()=>screenSelection({...block,formulasStale:true,cells:[...block.cells,{col:2,row:4,text:'12',formula:'SUM(A1:B1)'}]},screen),/Recalculate/);
 assert.throws(()=>screenSelection({...block,cells:[{col:2,row:4,text:'#VALUE!',kind:'error'}]},screen),/Excel errors/);
});
test('edited/rejected answers take precedence over the original worksheet snapshot',()=>{
 const initial={columns:[{title:'Present',values:['9','7']},{title:'Absent',values:['4','20']}]};
 assert.deepEqual(new EntryTable(screen,block,initial).input().columns,initial.columns);
});

import {worksheetInputFrom} from './operation-data.mjs';
test('a worksheet answer carries its provenance: workbook, sheet, whether row 1 holds the titles, and the titles read', () => {
  const lazy = {lazy: true, workbook: 'book.xlsx', sheet: 1, sheetName: 'S', hasTitle: true, name: 'book / S', firstRow: 2, rows: 4, columns: ['A', 'B'], columnEnds: [4, 3]};
  const pending = worksheetInput(lazy, [1, 0], 2, 4);
  assert.deepEqual([pending.workbook, pending.hasTitle], ['book.xlsx', true]);
  const input = worksheetInputFrom(pending, {columns: [{title: 'B', values: ['20', '21', '']}, {title: 'A', values: ['12', '', '14']}]});
  assert.deepEqual(input.worksheet, {workbook: 'book.xlsx', sheet: 1, sheetName: 'S', hasTitle: true, titles: ['B', 'A']});
  assert.deepEqual(input.range, {firstRow: 2, lastRow: 4, columns: [1, 0]});
  assert.deepEqual(input.columns.map(c => c.values), [['20', '21', ''], ['12', '', '14']]);
  assert.equal(input.worksheet.cells, undefined);
  // Without a header row the titles are not in the sheet, and the answer says so.
  const untitled = worksheetInput({...lazy, hasTitle: false, firstRow: 1}, [0], 1, 4);
  assert.equal(worksheetInputFrom(untitled, {columns: [{title: 'Column A', values: ['1', '2', '3', '4']}]}).worksheet.hasTitle, false);
  // A lesson snapshot read here has no worksheet to point at.
  assert.equal(worksheetInput(source, [1, 0], 2, 4).worksheet, undefined);
});
test('long data: the form sends the data column, the identifiers and the block, and the application receives them by role', () => {
  const source = {lazy: true, workbook: 'book.xlsx', sheet: 0, sheetName: 'S', hasTitle: true, name: 'book / S', firstRow: 2, rows: 13, columns: ['score', 'treatment', 'block', 'other'], columnEnds: [13, 13, 13, 0]};
  const pending = worksheetInput(source, [], 2, 13, {mode: 'treatmentAndBlock', data: 0, identifiers: [1], block: 2});
  assert.deepEqual(pending.request.columns, [0, 1, 2]);
  assert.deepEqual(pending.layout, {mode: 'treatmentAndBlock', identifiers: 1, block: true});
  const data = {columns: [{title: 'score', values: ['1', '2']}, {title: 'treatment', values: ['a', 'b']}, {title: 'block', values: ['x', 'x']}]};
  const input = worksheetInputFrom(pending, data);
  assert.equal(input.layout, 'long');
  assert.deepEqual(input.columns, [{title: 'score', values: ['1', '2']}]);
  assert.deepEqual(input.groupIdentifiers, [{title: 'treatment', values: ['a', 'b']}]);
  assert.deepEqual(input.blockIdentifiers, [{title: 'block', values: ['x', 'x']}]);
  assert.match(input.source, /groups by identifier/);
  assert.deepEqual(input.roles, {mode: 'treatmentAndBlock', identifiers: 1, block: true});
  // The application keeps the pivoted groups as the columns, so the raw cells of every column read travel with the provenance.
  assert.deepEqual(input.worksheet, {workbook: 'book.xlsx', sheet: 0, sheetName: 'S', hasTitle: true, titles: ['score', 'treatment', 'block'], cells: [['1', '2'], ['a', 'b'], ['x', 'x']]});
  const single = worksheetInput(source, [], 2, 13, {mode: 'single', data: 0, identifiers: [1, 2]});
  assert.deepEqual(single.request.columns, [0, 1, 2]);
  assert.equal(worksheetInputFrom(single, data).blockIdentifiers, undefined);
  assert.equal(worksheetInputFrom(single, data).worksheet.cells.length, 3);
  assert.throws(() => worksheetInput(source, [], 2, 13, {mode: 'single', data: undefined, identifiers: [1]}), /data column/);
  assert.throws(() => worksheetInput(source, [], 2, 13, {mode: 'single', data: 0, identifiers: []}), /group identifier/);
  assert.throws(() => worksheetInput(source, [], 2, 13, {mode: 'single', data: 1, identifiers: [1]}), /different columns/);
  assert.throws(() => worksheetInput(source, [], 2, 13, {mode: 'treatmentAndBlock', data: 0, identifiers: [1, 2]}), /one treatment/);
  assert.throws(() => worksheetInput(source, [], 2, 13, {mode: 'treatmentAndBlock', data: 0, identifiers: [1]}), /block/);
  // Two-dimensional frames take a group and a sub-group identifier.
  const nested = worksheetInput(source, [], 2, 13, {mode: 'groupAndSubgroup', data: 0, identifiers: [1], block: 2});
  assert.deepEqual(nested.layout, {mode: 'groupAndSubgroup', identifiers: 1, block: true});
  assert.throws(() => worksheetInput(source, [], 2, 13, {mode: 'groupAndSubgroup', data: 0, identifiers: [1]}), /sub-group/);
  // A lesson source that carries cells cannot pivot: identifiers need the live worksheet.
  assert.throws(() => worksheetInput({...source, lazy: false, cells: []}, [], 2, 13, {mode: 'single', data: 0, identifiers: [1]}), /open worksheet/);
});
test('long data for the analysis of covariance: the predictor, the outcomes and the identifiers travel by role', () => {
  const source = {lazy: true, sheet: 0, sheetName: 'S', name: 'book / S', firstRow: 2, rows: 13, columns: ['x', 'y1', 'y2', 'group', 'other'], columnEnds: [13, 13, 13, 13, 0]};
  const pending = worksheetInput(source, [], 2, 13, {mode: 'covariance', data: 0, identifiers: [3], outcomes: [1, 2]});
  assert.deepEqual(pending.request.columns, [0, 3, 1, 2]);
  assert.deepEqual(pending.layout, {mode: 'covariance', identifiers: 1, block: false, outcomes: 2});
  const data = {columns: [{title: 'x', values: ['1', '2']}, {title: 'group', values: ['a', 'b']}, {title: 'y1', values: ['3', '4']}, {title: 'y2', values: ['5', '6']}]};
  const input = worksheetInputFrom(pending, data);
  assert.equal(input.layout, 'long');
  assert.deepEqual(input.columns, [{title: 'x', values: ['1', '2']}]);
  assert.deepEqual(input.groupIdentifiers, [{title: 'group', values: ['a', 'b']}]);
  assert.deepEqual(input.outcomeColumns, [{title: 'y1', values: ['3', '4']}, {title: 'y2', values: ['5', '6']}]);
  assert.equal(input.blockIdentifiers, undefined);
  assert.deepEqual(input.roles, {mode: 'covariance', identifiers: 1, block: false, outcomes: 2});
  assert.deepEqual([input.worksheet.titles, input.worksheet.cells], [['x', 'group', 'y1', 'y2'], [['1', '2'], ['a', 'b'], ['3', '4'], ['5', '6']]]);
  assert.throws(() => worksheetInput(source, [], 2, 13, {mode: 'covariance', data: 0, identifiers: [3], outcomes: []}), /outcome \(Y\)/);
  assert.throws(() => worksheetInput(source, [], 2, 13, {mode: 'covariance', data: 0, identifiers: [3], outcomes: [0]}), /different columns/);
  assert.throws(() => worksheetInput(source, [], 2, 13, {mode: 'covariance', data: undefined, identifiers: [3], outcomes: [1]}), /predictor \(X\)/);
  assert.throws(() => worksheetInput(source, [], 2, 13, {mode: 'covariance', data: 0, identifiers: Array.from({length: 11}, (_, i) => i + 1), outcomes: [1]}), /up to 10/);
});
// The signed 1.1.19 candidate showed a refused worksheet answer as entered values: Continue then sent predictors from rows 3
// to 17 beside an outcome from rows 2 to 16, and the regression ran, because entered values have no worksheet rows to check.
test('a refused worksheet answer is restored as its worksheet columns and rows, never as entered values',()=>{
  const live={name:'test.xlsx / Regression',workbook:'test.xlsx',sheet:1,sheetName:'Regression',hasTitle:true,firstRow:2,rows:18,columns:['y','x1','x2'],lazy:true};
  const pending=worksheetInput(live,[1,2],3,17);
  const answer=worksheetInputFrom(pending,{columns:[{title:'x1',values:['88.5','88.2']},{title:'x2',values:['259426','258054']}],errors:0,uncached:0});
  assert.deepEqual(refusedWorksheetAnswer(live,answer),{columns:[1,2],first:3,last:17});
  // The chooser asks the worksheet again for what is restored: the same request, so the same rows reach the engine's check.
  assert.deepEqual(worksheetInput(live,[1,2],3,17).request,pending.request);
  // A lesson's snapshot (its cells travel with it) names only its source.
  const snapshot=worksheetInput(source,[1,0],2,4);
  assert.deepEqual(refusedWorksheetAnswer(source,snapshot),{columns:[1,0],first:2,last:4});
  // Long data keeps its range too; the roles are restored by the chooser.
  const long=worksheetInputFrom(worksheetInput(live,[],2,18,{mode:'single',data:0,identifiers:[1]}),{columns:[{title:'y',values:['1']},{title:'x1',values:['a']}],errors:0,uncached:0});
  assert.deepEqual(refusedWorksheetAnswer(live,long),{columns:[0,1],first:2,last:18});
  // Entered or prepared data have no range: the entry table shows them, as before. So does any answer without a source.
  assert.equal(refusedWorksheetAnswer(live,{source:'Entered data',preserveRows:true,columns:[{title:'x1',values:['1']}]}),null);
  assert.equal(refusedWorksheetAnswer(live,undefined),null);
  assert.equal(refusedWorksheetAnswer(null,answer),null);
  // Another sheet or workbook, or a column the worksheet no longer has: start again, with nothing carried over as values.
  assert.deepEqual(refusedWorksheetAnswer({...live,sheet:0,sheetName:'Data'},answer),{gone:true});
  assert.deepEqual(refusedWorksheetAnswer({...live,workbook:'other.xlsx'},answer),{gone:true});
  assert.deepEqual(refusedWorksheetAnswer({...live,columns:['y','x1']},answer),{gone:true});
  assert.deepEqual(refusedWorksheetAnswer({...source,name:'Other / Sheet'},snapshot),{gone:true});
});
test('the form says how many columns to choose',()=>{
  const inOrder='Choose columns in the order required by the question. ';
  assert.equal(columnsWanted(1,1),'Choose one column.');
  assert.equal(columnsWanted(2,2),inOrder+'2 columns are needed.');
  assert.equal(columnsWanted(2,200),inOrder+'2–200 columns allowed.');
  assert.equal(columnsWanted(1,10000),inOrder+'At least one column.');
  assert.equal(columnsWanted(2,10000),inOrder+'At least 2 columns.');
});
