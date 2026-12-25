import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {graphicalHeadings, graphicalPlaces, graphicalSheets, graphicalSelected} from './graphical-headings.mjs';
import {dataSelection, noteSelection} from './worksheet-selection-policy.mjs';
import {MAX_ROWS, MAX_COLS, columnName} from './store.mjs';

function book(sheet = {}, dataCopy = false) {
  const result = new WorkbookStore();
  result.load({name:'Coaching study.xlsx', dataCopy, sheets:[
    {name:'Study', rows:100, columns:5, headerRow:true, cells:[], ...sheet},
    {name:'Private', rows:3, columns:1, headerRow:true, hidden:true, cells:[cell(0,0,'PRIVATE_SENTINEL')]}
  ]});
  return result;
}
function cell(col,row,text,kind = 'text',formula = '') { return {col,row,text,kind,formula}; }
const result = (column,heading = '',skipped = '') => ({column,heading,skipped});
const read = (w,row,from,to,expected) => graphicalHeadings(w,0,row,from,to,expected).entries;

// Catch even a read that the caller then drops from its reply. No used-range or title autodetection is allowed.
function guard(store, allowed = []) {
  for (const name of ['columnTitle','usedColumns','usedRows','forEachCell','count','col','apply','paste','csv']) {
    store[name] = () => assert.fail('Unexpected grid call ' + name);
  }
  const calls = [];
  for (const name of ['get','kind','formula','readOnly','formulaResult']) {
    const method = store[name];
    store[name] = function(c,r) {
      const address = columnName(c) + (r+1);
      assert.ok(allowed.includes(address), name + ' must not inspect ' + address);
      if (name === 'get') calls.push(address);
      return method.call(this,c,r);
    };
  }
  return calls;
}

test('graphical model picker and row 0 touch no cell, even on a worksheet with content', () => {
  const w = book({cells:[cell(0,0,'Heading'),cell(1,0,'UNAPPROVED')], hiddenSpans:[{columns:true,first:1,last:1}]});
  w.sheets.forEach(s => guard(s.store));
  const sheets = graphicalSheets(w,0);
  assert.deepEqual(sheets[0],{index:0, name:'Study', active:true, hidden:false, lettersOnly:false, rows:100, columns:5,
    revision:w.revision, version:w.sheets[0].store.version});
  assert.equal(sheets[1].hidden,true);
  assert.equal(sheets[1].active,false);
  assert.deepEqual(read(w,0,'a','C',sheets[0]),[result('A'),result('B','','Hidden'),result('C')]);
  assert.throws(() => graphicalHeadings(w,1,0,'A','A'), /visible worksheet/);
  assert.throws(() => graphicalHeadings(w,1,1,'A','A'), /visible worksheet/);
});

test('explicit row and letters only, preserving exact spelling, blanks and equal titles on separate columns', () => {
  const w = book({cells:[cell(1,0,'UNAPPROVED'),cell(0,6,'LEFT'),cell(1,6,' Study '),
    cell(3,6,' Study '),cell(4,6,'RIGHT'),cell(1,7,'OBSERVATION')]});
  const {store} = w.sheets[0], before = graphicalSheets(w,0);
  const calls = guard(store, ['B7','C7','D7']);
  assert.deepEqual(read(w,7,'b','d',before[0]),[result('B',' Study '),result('C'),result('D',' Study ')]);
  assert.deepEqual(calls,['B7','C7','D7']);
  assert.deepEqual(graphicalSheets(w,0),before);
  assert.equal(w.edited,false);
  assert.equal(store.undoStack.length,0);
});

test('hidden or filtered row, hidden column, merged anchor and covered cells are skipped without looking at them', () => {
  const w = book({cells:[cell(0,0,'ASTER'),cell(1,0,'HIDDEN'),cell(2,0,'MERGED'),cell(4,0,'ELM'),cell(0,1,'FILTERED')],
    hiddenSpans:[{columns:false,first:1,last:2},{columns:true,first:1,last:1}],
    mergedRegions:[{firstColumn:2,lastColumn:3,firstRow:0,lastRow:1}]});
  const calls = guard(w.sheets[0].store,['A1','E1']);
  assert.deepEqual(read(w,1,'A','E'),[result('A','ASTER'),result('B','','Hidden'),result('C','','Merged'),
    result('D','','Merged'),result('E','ELM')]);
  assert.deepEqual(read(w,2,'A','E'),Array.from('ABCDE',x=>result(x,'','Hidden')));
  assert.deepEqual(calls,['A1','E1']);
});

test('even cached formula results, array dependents, unsaved formulas and errors never read their text', () => {
  const w = book({cells:[cell(0,0,'42','number','6*7'),cell(1,0,'DONT_READ'),cell(2,0,'','blank','A1'),
    cell(3,0,'#N/A','error'),cell(4,0,'literal')],
    formulaRegions:[{firstColumn:0,lastColumn:1,firstRow:0,lastRow:0}]});
  const store = w.sheets[0].store;
  const calls = guard(store,['A1','B1','C1','D1','E1']);
  const want = [result('A','','Formula'),result('B','','Formula'),result('C','','Formula'),
    result('D','','Error'),result('E','literal')];
  assert.deepEqual(read(w,1,'A','E'),want);
  w.changed();
  assert.deepEqual(read(w,1,'A','E'),want);
  assert.deepEqual(calls,['E1','E1']);
});

test('heading limit counts UTF-16 units and never truncates a label', () => {
  const exactly = 'x'.repeat(510)+'🦉', over = exactly+'a';
  const w = book({cells:[cell(0,0,exactly),cell(1,0,over),cell(2,0,'A'.repeat(513))]});
  assert.deepEqual(read(w,1,'A','C'),[result('A',exactly),result('B','','Too long'),result('C','','Too long')]);
});

test('invalid or too-wide ranges never read data, boundaries include XFD and 256 columns', () => {
  const w = book({columns:MAX_COLS,rows:MAX_ROWS,cells:[cell(MAX_COLS-1,MAX_ROWS-1,'Last')]});
  const calls = guard(w.sheets[0].store,['XFD1048576']);
  for (const [row,left,right] of [[-1,'A','B'],[1.5,'A','B'],['1','A','B'],[null,'A','B'],[MAX_ROWS+1,'A','A'],
    [1,'A','IW'],[1,'Z','Y'],[1,'XFD','XFE'],[1,'A1','B1'],[1,'','B'],[1,null,'B'],[1,'A','B:D'],[1,'A','D ']]) {
    assert.throws(() => read(w,row,left,right));
  }
  for (const index of [-1,0.25,'0',null,2])
    assert.throws(() => graphicalHeadings(w,index,1,'A','A'));
  assert.equal(read(w,0,'A','IV').length,256);
  assert.deepEqual(read(w,MAX_ROWS,'XFD','XFD'),[result('XFD','Last')]);
  assert.deepEqual(calls,['XFD1048576']);
  assert.throws(() => read(book(),1,'A','F'));
});

test('worksheet change, workbook reload, switching requested sheets or editing metadata invalidates earlier confirmation', () => {
  const w = book({cells:[cell(0,0,'Old')]});
  const original = graphicalSheets(w,0)[0];
  const store = w.sheets[0].store;
  store.apply([[0,0,'New']]);
  const current = graphicalSheets(w,0)[0];
  assert.deepEqual(read(w,1,'A','A',current),[result('A','New')]);
  guard(store);
  for (const changed of [original,{...current,name:'Other'},{...current,index:1},null])
    assert.throws(() => read(w,1,'A','A',changed), /Refresh/);
  w.changed();
  assert.throws(() => read(w,1,'A','A',current), /Refresh/);
  w.load({sheets:[{name:'Study',cells:[cell(0,0,'Other workbook')],columns:5,rows:100,headerRow:true}]});
  guard(w.sheets[0].store);
  assert.throws(() => read(w,1,'A','A',original), /Refresh/);
});

test('column insertion, Undo and Redo keep merged and hidden protection on the original cells', () => {
  const w = book({cells:[cell(0,0,'First'),cell(1,0,'HIDDEN'),cell(2,0,'MERGED')],
    hiddenSpans:[{columns:true,first:1,last:1}],
    mergedRegions:[{firstColumn:2,lastColumn:3,firstRow:0,lastRow:0}]});
  const store = w.sheets[0].store;
  const check = columns => assert.deepEqual(read(w,1,columns[0],columns.at(-1)),
    Array.from(columns,(x,i) => result(x,'',i===0?'Hidden':'Merged')));
  check('BCD');
  assert.equal(store.apply([[0,0,'New']],store.rows,6,[{col:0,count:1}]),true);
  check('CDE');
  assert.equal(store.undo(),true);
  check('BCD');
  assert.equal(store.redo(),true);
  check('CDE');
});

test('values-only compatibility workbooks without formula provenance allow letters only, no inspection', () => {
  const w = book({cells:[cell(0,0,'FORMULA_CACHE_AFTER_IMPORT')]},true);
  guard(w.sheets[0].store);
  assert.equal(graphicalSheets(w,0)[0].lettersOnly,true);
  assert.throws(() => read(w,1,'A','B'), /row 0/);
  assert.deepEqual(read(w,0,'A','B'),[result('A'),result('B')]);
});

test('edited numeric and Boolean headings match Excel re-open while text stays literal', () => {
  const w = book({cells:[cell(0,0,'TRUE','boolean'),cell(1,0,'2','number'),cell(2,0,'1.5000'),cell(3,0,'10','number'),cell(4,0,'12,375')]});
  w.sheets[0].store.apply([[0,0,'false'],[1,0,'1.5000'],[3,0,'10E-05']]);
  assert.deepEqual(read(w,1,'A','E').map(e=>e.heading), ['FALSE','1.5','1.5000','0.0001','12,375']);
});

// Windows 5.4.17 (tests/GraphicalModels: the selected columns' headings, GraphicalHeadings.ReadSelected).
const none = {length: 0, toArray: () => [], first: () => undefined};
const whole = (...indexes) => ({length: indexes.length, toArray: () => indexes, first: () => indexes[0]});
const area = (x, y, width = 1, height = 1) => ({x, y, width, height});
const picked = (areas = [], columns = [], rows = []) => ({
  current: areas.length ? {cell: [areas.at(-1).x, areas.at(-1).y], range: areas.at(-1), rangeStack: areas.slice(0, -1)} : undefined,
  columns: columns.length ? whole(...columns) : none, rows: rows.length ? whole(...rows) : none});
const study = extra => book({cells: [cell(0,0,'Prior score'), cell(1,0,'Coaching'), cell(2,0,'Practice'), cell(3,0,'Exam score'),
  cell(4,0,'Survey reply'), cell(0,1,'41'), cell(1,1,'1'), cell(2,1,'6'), cell(3,1,'57'), cell(4,1,'OBSERVATION'),
  cell(1,3,'Second'), cell(2,3,'Third')], ...extra});
const listed = found => found.entries.map(e => e.column + ':' + (e.skipped || e.heading)).join(' ');

test('the selected columns are listed by row 1, in sheet order, whatever the order or kind of the areas', () => {
  const w = study();
  const found = graphicalSelected(w, 0, picked([], [3, 1]));
  assert.deepEqual([found.sheet, found.index, found.row, found.limited, found.revision, found.version],
    ['Study', 0, 1, false, w.revision, w.sheets[0].store.version]);
  assert.equal(listed(found), 'B:Coaching D:Exam score');
  // Rectangles of several rows, a rectangle and a whole column together, and columns chosen twice.
  assert.equal(listed(graphicalSelected(w, 0, picked([area(2, 1, 2, 30)]))), 'C:Practice D:Exam score');
  assert.equal(listed(graphicalSelected(w, 0, picked([area(0, 5, 2, 3), area(1, 9, 1, 2)], [4]))), 'A:Prior score B:Coaching E:Survey reply');
  assert.equal(w.edited, false);
});

test('a selection within one row lists those cells, and whole rows list the used columns', () => {
  const w = study();
  const row = graphicalSelected(w, 0, picked([area(1, 3, 2, 1)]));
  assert.equal(row.row, 4);
  assert.equal(listed(row), 'B:Second C:Third');
  // Two areas in the same row are one row; two rows are not, and row 1 is read.
  assert.equal(graphicalSelected(w, 0, picked([area(1, 3), area(2, 3)])).row, 4);
  assert.equal(graphicalSelected(w, 0, picked([area(1, 3), area(2, 4)])).row, 1);
  const whole4 = graphicalSelected(w, 0, picked([], [], [3]));
  assert.equal(whole4.row, 4);
  assert.equal(listed(whole4), 'A: B:Second C:Third D: E:');
  assert.equal(listed(graphicalSelected(w, 0, picked([], [], [1, 2]))), 'A:Prior score B:Coaching C:Practice D:Exam score E:Survey reply');
  // A whole column is never one row.
  assert.equal(graphicalSelected(w, 0, picked([area(1, 3)], [2])).row, 1);
});

test('nothing is listed for one cell, an empty selection, an empty sheet, columns outside the used part or a hidden heading row', () => {
  const w = study();
  assert.equal(graphicalSelected(w, 0, picked([area(1, 0)])), null);
  assert.equal(graphicalSelected(w, 0, picked()), null);
  assert.equal(graphicalSelected(w, 0, null), null);
  assert.equal(graphicalSelected(w, 1, picked([], [0])), null);
  assert.equal(graphicalSelected(w, 7, picked([], [0])), null);
  assert.equal(graphicalSelected(book(), 0, picked([], [0, 1])), null);
  const wide = book({columns: 12, cells: [cell(1,0,'Only')]});
  assert.equal(graphicalSelected(wide, 0, picked([], [6, 7])), null);
  assert.equal(listed(graphicalSelected(wide, 0, picked([area(0, 2, 9, 4)]))), 'B:Only');
  const hidden = study({hiddenSpans: [{columns: false, first: 0, last: 0}]});
  assert.equal(graphicalSelected(hidden, 0, picked([], [1, 2])), null);
  assert.equal(listed(graphicalSelected(hidden, 0, picked([area(1, 3, 2, 1)]))), 'B:Second C:Third');
});

test('the listed headings follow the rules of a confirmed read, and only the first 256 columns are listed', () => {
  const w = study({hiddenSpans: [{columns: true, first: 1, last: 1}]});
  assert.equal(listed(graphicalSelected(w, 0, picked([], [0, 1, 2]))), 'A:Prior score B:Hidden C:Practice');
  const copy = book({cells: [cell(0,0,'Shown'), cell(1,0,'As text')]}, true);
  const letters = graphicalSelected(copy, 0, picked([], [0, 1]));
  assert.equal(copy.sheets[0].lettersOnly ?? graphicalSheets(copy, 0)[0].lettersOnly, true);
  assert.equal(letters.row, 0);
  assert.equal(listed(letters), 'A: B:');
  const many = book({columns: 300, cells: Array.from({length: 300}, (_, c) => cell(c, 0, 'H' + c))});
  const first = graphicalSelected(many, 0, picked([area(0, 0, 300, 5)]));
  assert.equal(first.entries.length, 256);
  assert.equal(first.limited, true);
  assert.equal(first.entries.at(-1).heading, 'H255');
  assert.equal(graphicalSelected(many, 0, picked([area(0, 0, 256, 5)])).limited, false);
});

test('the cell where the cursor stood when columns were added is not a column of the list', () => {
  const w = study();
  const cursor = picked([area(4, 6)]), added = {...picked([area(4, 6)], [1, 2])};
  noteSelection({columns: none, rows: none}, cursor);
  noteSelection(cursor, added);
  assert.equal(listed(graphicalSelected(w, 0, dataSelection(added))), 'B:Coaching C:Practice');
  // The same areas with no cursor cell among them: a cell chosen after a column stays.
  const chosen = picked([area(4, 6)], [1, 2]);
  noteSelection(picked([], [1, 2]), chosen);
  assert.equal(listed(graphicalSelected(w, 0, dataSelection(chosen))), 'B:Coaching C:Practice E:Survey reply');
});

// Windows 5.4.19: where the columns of a diagram's links are now.
const places = (w, ...links) => graphicalPlaces(w, links.map(([column, heading, sheet = 'Study', row = 1]) => ({sheet, row, column, heading})))
  .map(p => p && p.sheet + '!' + p.column);
const titled = (...titles) => ({cells: titles.map((t, c) => Array.isArray(t) ? cell(c, 0, ...t) : cell(c, 0, t)), columns: Math.max(5, titles.length)});

test('a link keeps its column while the heading is there, and follows it to the one other column that has it', () => {
  const w = book(titled('Prior', 'Coaching', 'Practice', 'Exam', 'Survey'));
  assert.deepEqual(places(w, ['A', 'Prior'], ['C', 'Practice']), ['Study!A', 'Study!C']);
  assert.deepEqual(places(w, ['B', 'Practice'], ['E', 'Exam']), ['Study!C', 'Study!D'], 'moved columns are found by their headings');
  assert.deepEqual(places(w, ['A', 'prior'], ['A', 'Age'], ['Z', 'Practice']), [null, null, 'Study!C'], 'a heading is its exact text; a column outside the sheet is looked for');
  assert.deepEqual(places(w, ['C', 'Practice', 'STUDY']), ['Study!C'], 'a worksheet is known by its name without regard to capitals');
});
test('a heading that stands twice is told only for the link in its own place, and two links never share a column', () => {
  const w = book(titled('Score', 'Age', 'Score', 'Dose'));
  assert.deepEqual(places(w, ['A', 'Score'], ['C', 'Score']), ['Study!A', 'Study!C']);
  assert.deepEqual(places(w, ['B', 'Score']), [null], 'twice elsewhere');
  assert.deepEqual(places(w, ['D', 'Dose'], ['A', 'Dose']), ['Study!D', null], 'the link in its own place keeps it');
  assert.deepEqual(places(w, ['A', 'Age'], ['C', 'Age']), [null, null], 'neither of two links that want one column gets it');
});
test('when its worksheet is gone, a heading is looked for in the same row of the visible worksheets', () => {
  const w = new WorkbookStore();
  w.load({name:'b.xlsx', sheets:[{name:'One', rows:9, columns:2, headerRow:true, cells:[cell(1,0,'Dose')]}, {name:'Two', rows:9, columns:2, headerRow:true, cells:[cell(0,0,'Age'),cell(0,2,'Dose')]},
    {name:'Hidden', rows:9, columns:2, headerRow:true, hidden:true, cells:[cell(0,0,'Secret'),cell(1,0,'Age')]}]});
  assert.deepEqual(places(w, ['A', 'Dose', 'Old'], ['A', 'Age', 'Old']), ['One!B', 'Two!A']);
  assert.deepEqual(places(w, ['A', 'Secret', 'Old'], ['A', 'Dose', 'Old', 3], ['B', 'Dose', 'Old', 2]), [null, 'Two!A', null], 'not in a hidden worksheet, and only in the same row');
  assert.deepEqual(places(w, ['A', 'Secret', 'Hidden'], ['A', 'Age', 'Hidden']), ['Hidden!A', 'Hidden!B'], 'a worksheet that a link names is searched when it is hidden too');
});
test('numbers, composed letters, blanks and letters alone are compared as they are kept', () => {
  const w = book(titled(['1.50', 'number'], 'Cafe\u0301', '', ['true', 'boolean'], ['2', 'number', 'A1']));
  assert.deepEqual(places(w, ['A', '1.5'], ['B', 'Caf\u00e9'], ['C', ''], ['D', 'TRUE']), ['Study!A', 'Study!B', 'Study!C', 'Study!D']);
  assert.deepEqual(places(w, ['A', '']), [null], 'a blank heading is looked for nowhere else');
  assert.deepEqual(places(w, ['E', '', 'Study', 0], ['E', '', 'Gone', 0]), ['Study!E', null], 'letters alone need only the worksheet');
});
test('a heading is not found in a hidden column or under a merged cell', () => {
  const w = book({...titled('Age', 'Dose', 'Dose', 'Sex', 'Sex'), hiddenSpans:[{columns:true, first:1, last:1}], mergedRegions:[{firstRow:0, lastRow:0, firstColumn:3, lastColumn:3}]});
  assert.deepEqual(places(w, ['A', 'Dose'], ['A', 'Sex']), ['Study!C', 'Study!E']);
  assert.deepEqual(places(w, ['B', 'Dose']), ['Study!B'], 'a link to a column that was hidden keeps its place');
});
test('a column that is found says when another one of the row has its heading', () => {
  const twins = (w, ...links) => graphicalPlaces(w, links.map(([column, heading, row = 1]) => ({sheet: 'Study', row, column, heading}))).map(p => p && p.column + (p.twin ? ' twin' : ''));
  const w = book(titled('Age', 'Dose', 'Dose', 'Sex', ''));
  assert.deepEqual(twins(w, ['A', 'Age'], ['B', 'Dose'], ['D', 'Sex']), ['A', 'B twin', 'D']);
  assert.deepEqual(twins(w, ['E', ''], ['B', '', 0]), ['E', 'B'], 'a blank heading and letters alone have no twin');
  const hidden = book({...titled('Age', 'Dose', 'Dose', 'Sex', ''), hiddenSpans: [{columns: true, first: 1, last: 1}]});
  assert.deepEqual(twins(hidden, ['C', 'Dose']), ['C'], 'a hidden column is not read');
});
