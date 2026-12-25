import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import * as layout from './worksheet-appearance.mjs';

const original={orientation:'portrait',top:.75,bottom:.75,left:.5,right:.5,blackAndWhite:false};
const custom={orientation:'landscape',top:.82,bottom:1.07,left:.55,right:.72,blackAndWhite:true};
function workbook(pageSetup) {
  const w=new WorkbookStore();
  w.load({name:'Synthetic.xlsx',sheets:[
    {name:'Study',rows:1048576,columns:16,pageSetup,
      cells:[{col:0,row:0,kind:'number',text:'7',formula:'3+4'}],
      mergedRegions:[{firstRow:1,lastRow:1,firstColumn:2,lastColumn:3}]},
    {name:'Next',rows:100,columns:2,locked:true}
  ]});
  return w;
}
const update=(w,index,setup)=>layout.applyPageSetup(w,index,{...layout.readPageSetup(w,index),pageSetup:setup});

test('defaults match the existing print layout, opening or cancelling saves no changes',()=>{
  const w=workbook(), s=w.sheets[0].store;
  const settings=layout.readPageSetup(w,0);
  assert.deepEqual(settings.pageSetup,original);
  settings.pageSetup.top=9;
  assert.deepEqual(layout.readPageSetup(w,0).pageSetup,original);
  assert.equal(update(w,0,original),false);
  assert.ok(!s.canUndo);
  assert.equal(w.worksheetEdits()?.[0]?.pageSetup,undefined);
});
test('worksheet page settings are independent, reversible and leave cells and merged regions intact',()=>{
  const w=workbook(original), s=w.sheets[0].store;
  const merged=structuredClone(s.mergedRegions);
  assert.equal(update(w,0,custom),true);
  assert.deepEqual(w.worksheetEdits()[0].pageSetup,custom);
  assert.equal(w.worksheetEdits()[1].pageSetup,undefined);
  assert.equal(w.undo(),0);
  assert.equal(w.worksheetEdits()?.[0]?.pageSetup,undefined);
  assert.deepEqual(layout.readPageSetup(w,0).pageSetup,original);
  assert.equal(w.redo(),0);
  assert.deepEqual(layout.readPageSetup(w,0).pageSetup,custom);
  assert.deepEqual(layout.readPageSetup(w,1).pageSetup,original);
  assert.equal(s.formula(0,0),'3+4');
  assert.deepEqual(s.mergedRegions,merged);
});
test('opening a saved layout keeps all margins and No change avoids writing even after another edit',()=>{
  const w=workbook(custom);
  assert.deepEqual(layout.readPageSetup(w,0).pageSetup,custom);
  w.sheets[0].store.apply([[1,8,'Value']]);
  assert.equal(update(w,0,{...custom}),false);
  assert.equal(w.worksheetEdits()?.[0]?.pageSetup,undefined);
});
test('Page Setup refuses a switched sheet, stale edit or locked worksheet',()=>{
  const w=workbook();
  const pending={...layout.readPageSetup(w,0),pageSetup:custom};
  assert.throws(()=>layout.applyPageSetup(w,1,pending),/changed/);
  w.sheets[0].store.apply([[1,8,'Change']]);
  assert.throws(()=>layout.applyPageSetup(w,0,pending),/changed/);
  assert.throws(()=>update(w,1,custom),/locked/);
  assert.equal(w.worksheetEdits()?.[0]?.pageSetup,undefined);
});
test('invalid options do not change the document or its Undo stack',()=>{
  const w=workbook(original), s=w.sheets[0].store;
  for(const invalid of [{top:-1},{bottom:NaN},{left:'1'},{right:null},{orientation:'other'},{blackAndWhite:1}])
    assert.throws(()=>update(w,0,{...custom,...invalid}),/page settings/);
  assert.ok(!s.canUndo);
  assert.deepEqual(layout.readPageSetup(w,0).pageSetup,original);
});
