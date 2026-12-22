import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {graphicalHeadings, graphicalSheets} from './graphical-headings.mjs';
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
