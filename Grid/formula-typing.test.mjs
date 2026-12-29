// Formulas typed into the worksheet: what is refused changes nothing, and where a formula may not be typed at all.
import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';

function book({calculation={},...options}={}){
  const w=new WorkbookStore();
  w.enableFormulaAuthoring();
  const cells=[{col:0,row:1,kind:'number',text:'3'},
    {col:1,row:1,kind:'number',text:'6',formula:'A2*2'}];
  const sheet={name:'Sheet one',cells,columns:8,rows:100,headerRow:true,protectedFormulaCells:[],...options};
  w.load({id:'local',name:'Local.xlsx',formulaCount:1,sheets:[sheet],calculation});
  return {w,s:w.sheets[0].store};
}

test('a formula that is refused changes no cell and no history',()=>{
  const {w,s}=book();
  const f=(c,r,v)=>s.type([[c,r,v]]);
  assert.equal(s.editorText(1,1),'=A2*2');
  assert.ok(f(2,1,"='Sheet one'!$A$2"));
  const state=w.export();
  for(const v of ['=NotHere!A2','=IF(TRUE,2,NotHere!A2)','=9007199254740993-9007199254740992',
    '=SUM(A2:', '=COLUMN(1/0)', '=ISFORMULA(1/0)', '=ROW(1/0)', '=COUNTBLANK(1/0)', '=AREAS(A1+1)']){
    assert.throws(()=>f(0,1,v),v);
    assert.equal(s.get(0,1),'3');
    assert.deepEqual(w.export(),state);
  }
  assert.equal(w.undo(),0);
  assert.equal(s.formula(2,1)??'','');
  assert.equal(w.redo(),0);
  assert.deepEqual(w.export(),state);
  for(const row of [0,1,2]){
    assert.ok(f(3,row,"'=A2"));
    assert.equal(s.get(3,row),'=A2');
    assert.equal(s.editorText(3,row),"'=A2");
    assert.equal(s.kind(3,row),'text');
    assert.ok(!s.formula(3,row));
  }
});

test('no formula goes into a table or a merged cell, and the first cell outside takes one',()=>{
  const {w,s}=book({calculation:{tables:[{sheet:'Sheet one',range:'A1:B4'}]},
    mergedRegions:[{firstColumn:3,lastColumn:4,firstRow:0,lastRow:1}]});
  for(const [x,y] of [[0,0],[1,1],[0,3],[1,3],[3,0],[4,1]]){
    assert.throws(()=>s.type([[x,y,'=12']]),/merged|table/);
  }
  assert.equal(w.undo(),-1);
  for(const [x,y] of [[2,0],[0,4],[3,2],[5,1]])assert.ok(s.type([[x,y,'=12']]));
  assert.equal(w.export().sheets[0].cells.length,4);
});

test('a protected formula, or one on a protected worksheet, is not typed over',()=>{
  for(const {w,s} of [book({protectedFormulaCells:[[1,1]]}),book({locked:true})]){
    assert.throws(()=>s.type([[1,1,'=A2+6']]));
    assert.equal(s.formula(1,1),'A2*2');
    assert.equal(w.undo(),-1);
  }
});
