import { rDataTables } from './r-data.mjs';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { encodeSnapshot, decodeSnapshot } from './snapshot.mjs';
import { GridStore, MAX_ROWS, MAX_COLS } from './store.mjs';
import { WorkbookStore } from './workbook.mjs';
import { analysisMetadata, columnValues, emptyPickedColumn, snapshotColumns } from './analysis-source.mjs';
import { worksheetInput, worksheetInputFrom, worksheetRows, screenSelection, worksheetSliceInput, suggestedSliceHeading, sliceHeadingChoices, sliceHeading, sliceData, refusedWorksheetAnswer } from './operation-data.mjs';

const column = (col, rows, kinds, nums, texts = [], formulas = []) => ({col, rows, kinds, nums, texts: new Map(texts), formulas: new Map(formulas)});

test('a worksheet answer needs enough columns with visible data within the chosen rows', () => {
  const book = new WorkbookStore();
  book.load({sheets:[{name:'Values',rows:MAX_ROWS,columns:8,headerRow:true,hiddenSpans:[{first:2,last:3}],cells:[
    {col:1,row:0,text:'Heading',kind:'text'}, {col:2,row:1,text:'0',kind:'number'},
    {col:3,row:2,text:'8',kind:'number'}, {col:4,row:1,text:'',formula:'1+2'},
    {col:5,row:1,text:'',formula:'""',savedEmpty:true}, {col:6,row:MAX_ROWS-1,text:'7',kind:'number'},
    {col:7,row:5,text:'ABC',kind:'text'}, {col:7,row:MAX_ROWS-1,text:'DEF',kind:'text'}
  ]}]});
  const store = book.sheets[0].store;
  const blank = (columns,range,minimum) => emptyPickedColumn(store,analysisMetadata(book,0,{columns,range},true),minimum);
  assert.equal(blank([0]),0);
  assert.equal(blank([1]),1);
  assert.equal(blank([2,3]),undefined);
  assert.equal(blank([2,3],undefined,2),3);
  assert.equal(blank([1,2,6],undefined,2),undefined);
  assert.equal(blank([2,6,7]),undefined);
  // A missing formula result must reach the formula checks. A saved empty string is blank.
  assert.equal(blank([4]),undefined);
  assert.equal(columnValues(book,0,{columns:[4],first:2,last:2}).uncached,1);
  assert.equal(blank([5]),5);
  assert.equal(blank([],{x:6,y:1,width:2,height:MAX_ROWS-2},2),6);
  assert.equal(blank([],{x:7,y:1,width:1,height:4}),7);
  assert.equal(blank([],{x:7,y:1,width:1,height:5}),undefined);
  assert.equal(blank([],{x:7,y:6,width:1,height:2}),7);
});

test('the range picker binds a rectangle to its worksheet revision and reads its values only at submission', () => {
  const book = new WorkbookStore();
  book.load({name:'Picker fixture',sheets:[{name:'Values',rows:10,columns:3,headerRow:false,
    cells:[{col:1,row:2,text:'before',kind:'text'},{col:1,row:3,text:'after',kind:'text'}]}]});
  const store = book.sheets[0].store;
  const revision = {workbook:book.revision,sheet:store.version,headerRow:false};
  const selection = {columns:[],range:{x:1,y:2,width:1,height:2},revision};
  const source = analysisMetadata(book,0,selection,true);
  assert.equal(source.screen,undefined);
  assert.deepEqual(source.selection,[1]);
  const {request} = worksheetInput(source,source.selection,3,4);
  assert.deepEqual(request.revision,revision);
  assert.deepEqual(columnValues(book,0,request).columns[0].values,['before','after']);
  store.apply([[1,2,'updated']]);
  assert.throws(() => columnValues(book,0,request),/changed/i);
  const updated = {...request,revision:{workbook:book.revision,sheet:store.version,headerRow:store.headerRow}};
  assert.equal(columnValues(book,0,updated).columns[0].values[0],'updated');
  store.headerRow = true;
  assert.throws(() => columnValues(book,0,updated),/changed/i);
});

test('one cell by itself is where the cursor stands: an analysis takes neither its column nor its row from it', () => {
  const book = new WorkbookStore();
  book.load({name: 'Cursor', sheets: [{name: 'Values', rows: 20, columns: 3, headerRow: true, cells: [
    {col: 0, row: 0, text: 'x', kind: 'text'}, {col: 1, row: 0, text: 'y', kind: 'text'},
    ...[1, 2, 3, 4].map(n => ({col: 0, row: n, text: String(n), kind: 'number'})), ...[5, 6].map((n, i) => ({col: 1, row: i + 1, text: String(n), kind: 'number'}))]}]});
  const at = (x, y, width = 1, height = 1) => ({x, y, width, height}), taken = selection => analysisMetadata(book, 0, {columns: [], ...selection});
  for (const cell of [at(0, 2), at(1, 0), at(2, 9)]) for (const picker of [false, true]) {
    const source = analysisMetadata(book, 0, {columns: [], range: cell}, picker);
    assert.deepEqual([source.selection, source.range, source.screen, source.slices, source.cursorOnly], [[], undefined, undefined, undefined, true]);
    // Columns ticked in the form have all their rows, wherever the cursor is.
    assert.deepEqual([worksheetRows(source, [1]), worksheetRows(source, [1, 0])], [{first: 2, last: 3}, {first: 2, last: 5}]);
  }
  // Two cells, a whole column and separate cells are chosen.
  assert.deepEqual([taken({range: at(0, 2, 1, 2)}).range, taken({range: at(0, 2, 2, 1)}).selection], [{first: 3, last: 4}, [0, 1]]);
  assert.deepEqual([taken({columns: [1]}).selection, taken({columns: [1], range: undefined}).cursorOnly], [[1], undefined]);
  assert.equal(taken({areas: [at(0, 2), at(1, 1)], range: at(1, 1)}).slices.length, 2);
});

test('snapshot round trip keeps every kind, text and formula, and tolerates odd buffer offsets', () => {
  const sheets = [{name: 'Données ✓', columns: [
    column(0, [0, 1, 5, MAX_ROWS - 1], [2, 1, 3, 6], [NaN, 1.5, NaN, NaN], [[0, 'id'], [2, '2024-02-29 12:34:56'], [3, '#DIV/0!']]),
    column(MAX_COLS - 1, [2, 3], [0, 5], [NaN, NaN], [[1, 'TRUE']], [[0, 'SUM(A1:A2)']]),
    column(7, [], [], [])
  ]}, {name: '', columns: []}];
  const bytes = encodeSnapshot(sheets);
  assert.equal(bytes.length % 4, 0);
  for (const offset of [0, 1, 3]) {
    const padded = new Uint8Array(bytes.length + offset); padded.set(bytes, offset);
    const decoded = decodeSnapshot(new Uint8Array(padded.buffer, offset, bytes.length));
    assert.equal(decoded.sheets.length, 2);
    assert.equal(decoded.sheets[0].name, 'Données ✓');
    const [a, b, c] = decoded.sheets[0].columns;
    assert.deepEqual([a.col, Array.from(a.rows), Array.from(a.kinds)], [0, [0, 1, 5, MAX_ROWS - 1], [2, 1, 3, 6]]);
    assert.equal(a.nums[1], 1.5);
    assert.deepEqual([...a.texts], [[0, 'id'], [2, '2024-02-29 12:34:56'], [3, '#DIV/0!']]);
    assert.deepEqual([b.col, [...b.formulas], [...b.texts]], [MAX_COLS - 1, [[0, 'SUM(A1:A2)']], [[1, 'TRUE']]]);
    assert.equal(c.rows.length, 0);
    assert.equal(decoded.sheets[1].columns.length, 0);
  }
  // A byte-order mark at the start of a cell's text is part of the text.
  const bom = decodeSnapshot(encodeSnapshot([{name: '\uFEFFx', columns: [column(0, [0], [2], [NaN], [[0, '\uFEFFid']])]}])).sheets[0];
  assert.deepEqual([bom.name, bom.columns[0].texts.get(0)], ['\uFEFFx', '\uFEFFid']);
  assert.throws(() => decodeSnapshot(bytes.subarray(0, 40)), /truncated|format/);
  assert.throws(() => decodeSnapshot(new Uint8Array(16)), /format/);
});

test('a store loads typed columns and exports the same cells it would list as JSON', () => {
  const book = new WorkbookStore();
  const columns = [
    column(0, [0, 1, 2, 3], [2, 1, 1, 0], [NaN, 12, 15, NaN], [[0, 'Before']], [[3, 'SUM(A2:A3)']]),
    column(2, [1], [2], [NaN], [[0, '0012']])
  ];
  book.load({id: 'x', name: 'typed.xlsx', formulaCount: 1, sheets: [{name: 'S', rows: 4, columns: 3, columnar: columns}]});
  const store = book.sheets[0].store;
  assert.equal(store.headerRow, true);
  assert.deepEqual([store.get(0, 1), store.kind(0, 1), store.get(2, 1), store.kind(2, 1), store.get(0, 3), store.formula(0, 3)], ['12', 'number', '0012', 'text', '', 'SUM(A2:A3)']);
  assert.equal(store.count(), 4);
  assert.deepEqual(store.loaded(0, 3), {col: 0, row: 3, text: '', kind: 'blank', formula: 'SUM(A2:A3)'});
  assert.deepEqual(book.export().sheets[0].cells, []);
  store.apply([[0, 1, '13'], [2, 1, ''], [1, 0, 'After']]);
  const json = book.export().sheets[0].cells, typed = book.exportColumns().sheets[0];
  assert.deepEqual(json, [{col: 0, row: 1, text: '13', kind: 'number'}, {col: 2, row: 1, text: '', kind: 'blank'}, {col: 1, row: 0, text: 'After', kind: 'text'}]);
  const back = decodeSnapshot(encodeSnapshot([typed])).sheets[0].columns;
  assert.deepEqual(back.map(c => [c.col, Array.from(c.rows), Array.from(c.kinds), Array.from(c.nums).map(n => Number.isNaN(n) ? null : n), [...c.texts]]),
    [[0, [1], [1], [13], []], [1, [0], [2], [null], [[0, 'After']]], [2, [1], [0], [null], []]]);
  assert.throws(() => store.setLoadedColumns([column(0, [MAX_ROWS], [1], [1])]), /outside/);
});

test('analysis forms receive metadata and read columns on demand', () => {
  const book = new WorkbookStore();
  book.load({id: 'x', name: 'book.xlsx', formulaCount: 1, sheets: [{name: 'S', rows: 5, columns: 3, cells: [
    {col: 0, row: 0, text: 'Before', kind: 'text'}, {col: 1, row: 0, text: 'After', kind: 'text'},
    {col: 0, row: 1, text: '12', kind: 'number'}, {col: 1, row: 1, text: '8', kind: 'number'},
    {col: 0, row: 2, text: '15', kind: 'number'}, {col: 1, row: 2, text: '9', kind: 'number'},
    {col: 1, row: 4, text: '', kind: 'blank', formula: 'SUM(B2:B3)'}
  ]}]});
  const meta = analysisMetadata(book, 0, {columns: [1, 0]});
  assert.equal(meta.lazy, true);
  assert.deepEqual([meta.workbook, meta.sheet, meta.sheetName, meta.hasTitle], ['book.xlsx', 0, 'S', true]);
  // The rows reach B5, a formula without a saved result, which a whole column B takes in and refuses by name.
  assert.deepEqual([meta.firstRow, meta.rows, meta.columnEnds, meta.width, meta.selection], [2, 5, [3, 5, 0], 2, [1, 0]]);
  assert.equal(JSON.stringify(meta).includes('"12"'), false);
  assert.deepEqual(worksheetRows(meta, [0, 1]), {first: 2, last: 5});
  const whole = worksheetInput(meta, [1], 2, 5);
  assert.throws(() => worksheetInputFrom(whole, columnValues(book, 0, whole.request)), /^Error: Recalculate and save this workbook in Excel/);
  const pending = worksheetInput(meta, [1, 0], 2, 3);
  assert.deepEqual(pending.request, {sheet: 0, sheetName: 'S', columns: [1, 0], first: 2, last: 3});
  const data = columnValues(book, 0, pending.request);
  assert.deepEqual(data.columns, [{title: 'After', values: ['8', '9'], kinds: ['number', 'number']}, {title: 'Before', values: ['12', '15'], kinds: ['number', 'number']}]);
  // The answer points at where its columns came from, for the run record kept with the result.
  assert.deepEqual(worksheetInputFrom(pending, data).worksheet, {workbook: 'book.xlsx', sheet: 0, sheetName: 'S', hasTitle: true, titles: ['After', 'Before']});
  assert.deepEqual(columnValues(book, 0, {columns: [1], first: 2, last: 5}).columns[0].kinds, ['number', 'number', 'blank', 'blank']);
  assert.deepEqual(worksheetInputFrom(pending, data).columns[1].values, ['12', '15']);
  assert.equal(worksheetInputFrom(pending, data).range.lastRow, 3);
  assert.throws(() => worksheetInputFrom(pending, columnValues(book, 0, {columns: [1], first: 2, last: 5})), /Recalculate/);
  assert.throws(() => columnValues(book, 0, {columns: [3], first: 2, last: 3}), /no longer available/);
  // A request names the sheet its metadata came from, whichever sheet the grid shows now.
  assert.deepEqual(worksheetInput(meta, [0], 2, 3).request, {sheet: 0, sheetName: 'S', columns: [0], first: 2, last: 3});
  book.sheets.push({name: 'T', hidden: false, store: new GridStore()});
  assert.equal(columnValues(book, 1, {sheet: 0, sheetName: 'S', columns: [0], first: 2, last: 3}).columns[0].values[0], '12');
  assert.throws(() => columnValues(book, 1, {sheet: 0, sheetName: 'Renamed', columns: [0], first: 2, last: 3}), /no longer available/);
  assert.throws(() => snapshotColumns(book, 0, {sheet: 5, columns: [0]}), /no longer available/);
  book.sheets.pop();
  assert.throws(() => columnValues(book, 0, {columns: [0], first: 0, last: 3}), /valid first and last/);
  // A highlighted rectangle travels with the metadata for screen forms.
  const screen = analysisMetadata(book, 0, {columns: [], range: {x: 0, y: 1, width: 2, height: 2}});
  assert.deepEqual(screen.screen, [['12', '8'], ['15', '9']]);
  assert.deepEqual(screenSelection(screen, {screen: true, minColumns: 2, maxColumns: 9}), [['12', '8'], ['15', '9']]);
  book.sheets[0].store.setLoaded([{col: 0, row: 1, text: '#VALUE!', kind: 'error'}]);
  assert.match(analysisMetadata(book, 0, {columns: [], range: {x: 0, y: 1, width: 2, height: 2}}).screenError, /Excel errors/);
  const flawed = columnValues(book, 0, {columns: [0], first: 2, last: 3});
  assert.deepEqual([flawed.errors, flawed.columns[0].kinds], [1, ['error', 'number']]);
  // Derived worksheets copy the source columns through a snapshot, titles first when there is no header row. Column B holds
  // B5, a formula without a saved result, which the copy refuses rather than turning into an empty cell (audit A2).
  assert.throws(() => snapshotColumns(book, 0, {columns: [0, 1], rowOffset: 1, header: true}), /^Error: Cell B5 holds a formula result that may be out of date or was never saved\./);
  const records = snapshotColumns(book, 0, {columns: [0], rowOffset: 1, header: true});
  assert.deepEqual(records.map(c => [c.col, Array.from(c.rows), [...c.texts]]), [[0, [0, 1, 2, 3], [[0, 'Before'], [1, 'Before'], [2, '#VALUE!']]]]);
  assert.equal(records[0].nums[3], 15);
});

test('loader extras travel with a snapshot and R tables are built from typed columns', async () => {
  const { rDataTables } = await import('./r-data.mjs');
  const withExtras = [{name: 'E', columns: [column(0, [0, 1, 2], [2, 0, 3], [NaN, NaN, NaN], [[0, 'x'], [2, '2024-01-02']], [], )]}];
  withExtras[0].columns[0].extras = new Map([[1, '{"rMissing":true}'], [2, '{"rRaw":"19724"}']]);
  const plain = encodeSnapshot([{name: 'P', columns: [column(0, [0], [1], [1])]}]);
  assert.equal(new DataView(plain.buffer).getUint32(12, true), 0);
  const bytes = encodeSnapshot(withExtras);
  assert.equal(new DataView(bytes.buffer).getUint32(12, true), 1);
  const back = decodeSnapshot(bytes).sheets[0].columns[0];
  assert.deepEqual([...back.extras], [[1, '{"rMissing":true}'], [2, '{"rRaw":"19724"}']]);
  assert.deepEqual([...decodeSnapshot(plain).sheets[0].columns[0].extras], []);
  // Extras become the loaded cell's metadata, even for a blank (NA) cell.
  const book = new WorkbookStore();
  book.load({name: 'r.rds', formulaCount: 0, sheets: [{name: 'frame', rows: 4, columns: 2, headerRow: true, csvRows: 4, rColumns: [{type: 'character', levels: [], ordered: false, tzone: ''}, {type: 'Date', levels: [], ordered: false, tzone: ''}],
    rObjectName: 'frame', rObjectType: 'data.frame', rRowNames: ['a', 'b', 'c'],
    columnar: [
      {...column(0, [0, 1, 2, 3], [2, 2, 0, 2], [NaN, NaN, NaN, NaN], [[0, 'label'], [1, 'row 1'], [3, '']]), extras: new Map([[2, '{"rMissing":true}']])},
      {...column(1, [0, 1, 2, 3], [2, 3, 3, 3], [NaN, NaN, NaN, NaN], [[0, 'when'], [1, '2020-01-01'], [2, '2020-01-02'], [3, '2020-01-03']]), extras: new Map([[2, '{"rRaw":"18263.5"}']])}
    ]}]});
  const store = book.sheets[0].store;
  assert.deepEqual(store.loaded(0, 2), {col: 0, row: 2, text: '', kind: 'blank', formula: '', rMissing: true});
  assert.equal(store.loaded(1, 2).rRaw, '18263.5');
  const {tables, sheets} = rDataTables(book);
  assert.deepEqual(tables, [{name: 'frame', shape: 'data.frame', rowNames: ['a', 'b', 'c'], rowNamesType: 'character', rows: 3, columns: [
    {name: 'label', type: 'character', levels: [], naLevel: 0, ordered: false, tzone: ''}, {name: 'when', type: 'Date', levels: [], naLevel: 0, ordered: false, tzone: ''}]}]);
  const [label, when] = sheets[0].columns;
  assert.deepEqual([Array.from(label.rows), Array.from(label.kinds), [...label.texts], [...label.extras]], [[0, 1, 2], [2, 0, 0], [[0, 'row 1']], [[1, '{"rMissing":true}']]]);
  assert.deepEqual([Array.from(when.kinds), [...when.extras]], [[3, 3, 3], [[1, '{"rRaw":"18263.5"}']]]);
  // An edited cell loses its R markers; numbers travel as doubles without text. A table with explicit row names is saved back
  // only unchanged (reliability audit R3, as on Windows), so this one is given automatic row names first.
  assert.throws(() => { store.apply([[0, 1, 'x']]); try { rDataTables(book); } finally { store.undo(); } }, /explicit row names/);
  book.sheets[0].rRowNames = [];
  store.apply([[1, 2, '2021-06-30'], [0, 2, '7']]);
  const edited = rDataTables(book).sheets[0].columns;
  assert.deepEqual([[...edited[1].extras], edited[0].kinds[1], edited[0].nums[1], [...edited[0].texts]], [[], 1, 7, [[0, 'row 1']]]);
  assert.equal(rDataTables(book).tables[0].columns[0].type, 'character');
  assert.ok(decodeSnapshot(encodeSnapshot(rDataTables(book).sheets)).sheets[0].columns[1].nums.length === 3);
});


test('R factor metadata moves with columns and follows undo', () => {
  const book=new WorkbookStore();
  book.load({name:'factors',sheets:[{name:'D',rows:2,columns:1,headerRow:true,rColumns:[{type:'factor',levels:['a','b'],ordered:true}],cells:[{col:0,row:0,text:'group',kind:'text'},{col:0,row:1,text:'a',kind:'text'}]}]});
  const s=book.sheets[0].store;
  s.apply([[0,0,'result','text'],[0,1,'12','number']],100,2,[{col:0,count:1}]);
  const out=rDataTables(book).tables[0].columns;
  assert.equal(out[0].type,'double'); assert.equal(out[1].type,'factor'); assert.deepEqual(out[1].levels,['a','b']);
  s.undo(); assert.equal(rDataTables(book).tables[0].columns[0].type,'factor');
});

test('ordered worksheet slices keep duplicate columns, exact bounds and separate headings', () => {
  const book = new WorkbookStore();
  book.load({name: 'Slices.xlsx', sheets: [{name:'Ranges', rows:20, columns:2, cells:[
    {col:0,row:0,text:'Sheet heading',kind:'text'},
    {col:0,row:1,text:'Before',kind:'text'},
    {col:0,row:2,text:'1',kind:'number'}, {col:0,row:3,text:'2',kind:'number'},
    {col:0,row:5,text:'#REF!',kind:'error'},
    {col:0,row:9,text:'After',kind:'text'},
    {col:0,row:10,text:'*',kind:'text'},
    {col:0,row:11,text:'4',kind:'number'}, {col:0,row:12,text:'6',kind:'number'}
  ]}]});
  const store = book.sheets[0].store;
  const revision = {workbook:book.revision, sheet:store.version, headerRow:store.headerRow};
  const source = analysisMetadata(book, 0, {areas:[{x:0,y:11,width:1,height:2},{x:0,y:1,width:1,height:3}], revision});
  const slices = source.slices.map(s => ({...s, heading:suggestedSliceHeading(s,'NumericPreserveRows')}));
  assert.deepEqual(slices.map(s=>[s.column,s.firstRow,s.lastRow,s.heading]), [[0,12,13,'nearby'],[0,2,4,'first']]);
  assert.deepEqual(slices[0].nearby, {label:'After',row:10});
  const pending = worksheetSliceInput(source,slices,{supportsSlices:true,minColumns:1,maxColumns:2});
  const data = columnValues(book,0,pending.request);
  const frame = worksheetInputFrom(pending,data);
  assert.deepEqual(frame.columns,[{title:'After',values:['4','6']},{title:'Before',values:['1','2']}]);
  assert.deepEqual(frame.slices.map(s=>[s.column,s.firstRow,s.lastRow,s.hasTitle]),[[0,12,13,false],[0,2,4,true]]);
  assert.deepEqual(refusedWorksheetAnswer(source,frame), {slices:frame.slices});
  assert.throws(()=>worksheetSliceInput(source,slices,{supportsSlices:false,minColumns:1,maxColumns:2}),/one worksheet range/);
  assert.throws(()=>screenSelection(source,{screen:true}),/one rectangular/);
  const gapIncluded = columnValues(book,0,{...pending.request,slices:[{...pending.request.slices[0],firstRow:6,heading:'sheet'}]});
  assert.equal(gapIncluded.errors,1);
  store.paste(0,11,'5');
  assert.throws(()=>columnValues(book,0,pending.request),/worksheet has changed/);
});

test('the heading suggestions retain dates and unique categories as observations', () => {
  const book = new WorkbookStore();
  book.load({name:'Types.xlsx', sheets:[{name:'Types', rows:8, columns:2, cells:[
    {col:0,row:1,text:'Jan 2024',kind:'text'},
    {col:0,row:2,text:'2026-01-05',kind:'text'}, {col:0,row:3,text:'1',kind:'number'},
    {col:1,row:2,text:'a',kind:'text'}, {col:1,row:3,text:'b',kind:'text'}
  ]}]});
  const source = analysisMetadata(book,0,{areas:[{x:0,y:2,width:1,height:2},{x:1,y:2,width:1,height:2}]});
  assert.equal(source.slices[0].first,undefined);
  assert.equal(source.slices[0].nearby,undefined);
  assert.equal(source.slices[1].first,'a');
  assert.equal(suggestedSliceHeading(source.slices[1],'CategoryReplaceMissing'),'sheet');
});

test('labels that begin with their heading are recognised from the rows they go with, as on Windows', () => {
  // A table that starts at row 5 of the worksheet: headings in row 5, five studies in rows 6 to 10.
  const label = (firstRow, lastRow, first = 'Study') => ({firstRow, lastRow, first});
  const exact = {length:5, matchedRows:{first:6,last:10}}, beyond = {length:95, matchedRows:{first:6,last:100}};
  const heading = (slice, match, mode = 'Text') => sliceHeading(slice, mode, undefined, match);
  assert.equal(heading(label(5,10),exact),'first', 'one row more than the numbers');
  assert.equal(heading(label(6,10,'Smith 2001'),exact),'sheet', 'as many rows as the numbers');
  assert.equal(heading(label(5,10),beyond),'first', 'numbers selected past their data: the range starts in the row above them');
  assert.equal(heading(label(6,10,'Smith 2001'),beyond),'sheet');
  assert.equal(heading(label(4,10),beyond),'sheet', 'two rows above the numbers is left to the user');
  assert.equal(heading(label(5,9),exact),'sheet', 'as many rows as the numbers, one row higher: the engine refuses them by their rows');
  assert.equal(heading(label(5,10),{length:5}),'first', 'the rows of the numbers may be unknown');
  assert.equal(heading(label(5,10),{}),'sheet', 'labels that match nothing');
  assert.equal(heading({firstRow:5,lastRow:10},exact),'sheet', 'a first cell that cannot be a heading, such as a date');
  assert.equal(heading({...label(1,6),sheet:'Study'},exact),'sheet', 'the worksheet heading in row 1 is taken out as before');
  assert.equal(heading(label(5,10),exact,'CategoryReplaceMissing'),'first');
  assert.equal(sliceHeading(label(5,10),'Text','sheet',exact),'sheet', 'the user can say that it is a label');
});

test('a range offers only the title choices that differ, and says how many rows of data each leaves', () => {
  const book = new WorkbookStore();
  book.load({name:'Titles.xlsx', sheets:[{name:'Titles', rows:14, columns:2, cells:[
    {col:0,row:0,text:'Before',kind:'text'}, {col:1,row:0,text:'Group',kind:'text'},
    {col:0,row:1,text:'1',kind:'number'}, {col:0,row:2,text:'2',kind:'number'}, {col:0,row:3,text:'3',kind:'number'},
    {col:1,row:1,text:'a',kind:'text'}, {col:1,row:2,text:'b',kind:'text'},
    {col:0,row:9,text:'After',kind:'text'},
    {col:0,row:10,text:'4',kind:'number'}, {col:0,row:11,text:'6',kind:'number'}
  ]}]});
  book.sheets[0].store.headerRow = true;
  const source = analysisMetadata(book,0,{areas:[
    {x:0,y:0,width:1,height:4}, {x:0,y:9,width:1,height:3}, {x:0,y:10,width:1,height:2}, {x:1,y:0,width:1,height:3},
    {x:0,y:1,width:1,height:3}]});
  const [headed, titled, below, category, under] = source.slices;
  // A1:A4 on a headed sheet: the heading is the title and the only choice where numbers are read.
  assert.deepEqual(sliceHeadingChoices(headed,'NumericPreserveRows'), ['sheet']);
  assert.deepEqual(sliceData(headed,'sheet'), {count:3, firstRow:2});
  // B1:B3 read as categories: the heading may also be counted as a value.
  assert.deepEqual(sliceHeadingChoices(category,'CategoryReplaceMissing'), ['sheet','data']);
  assert.deepEqual(sliceData(category,'data'), {count:3, firstRow:1});
  // A10:A12 starts with its own title; A11:A12 has it just above.
  assert.deepEqual(sliceHeadingChoices(titled,'NumericPreserveRows'), ['sheet','first']);
  assert.deepEqual(sliceData(titled,'first'), {count:2, firstRow:11});
  assert.deepEqual(sliceData(titled,'sheet'), {count:3, firstRow:10});
  assert.deepEqual(sliceHeadingChoices(below,'NumericPreserveRows'), ['sheet','nearby']);
  assert.deepEqual(sliceData(below,'nearby'), {count:2, firstRow:11});
  // A2:A4 on a headed sheet: the title just above is the worksheet heading itself, so it is one choice, not two.
  assert.deepEqual(sliceHeadingChoices(under,'NumericPreserveRows'), ['sheet']);
  assert.equal(sliceHeading(under,'NumericPreserveRows',undefined), 'sheet');
  assert.deepEqual(sliceData(under,'sheet'), {count:3, firstRow:2});
  // A choice made before the rows were changed is kept only while the new rows still offer it.
  assert.equal(sliceHeading(titled,'NumericPreserveRows','sheet'), 'sheet');
  assert.equal(sliceHeading(below,'NumericPreserveRows','first'), 'nearby');
  assert.equal(sliceHeading(headed,'NumericPreserveRows','data'), 'sheet');
  assert.equal(sliceHeading(titled,'NumericPreserveRows',undefined), suggestedSliceHeading(titled,'NumericPreserveRows'));
});
