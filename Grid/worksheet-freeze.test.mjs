import test from 'node:test';
import assert from 'node:assert/strict';
import {worksheetView} from './worksheet-view.mjs';
import * as pane from './worksheet-freeze.mjs';

const sheet={rows:1048576,columns:Array(16384),hiddenSpans:[{first:1,last:2},{columns:true,first:1,last:1}]};
const view=worksheetView(sheet);
const columns=[100,80,150,50,120,96,88,200,100].map(width=>({width}));
const box={width:480,height:260};
const layout=(split,size=box,width=48)=>pane.freezeLayout(view,split,columns,size,width,36,29);

test('Freeze excludes hidden physical positions on both axes',()=>{
  assert.deepEqual(layout({col:3,row:4}),{cols:2,rows:2,clamped:false});
});
test('Freeze leaves adjacent scrollable cells visible at large splits and small viewport sizes',()=>{
  const split=layout({col:16382,row:1048575});
  assert.equal(split.clamped,true);
  assert.ok(split.rows>0 && split.rows<7 && split.cols>0 && split.cols<5);
  assert.deepEqual(layout({col:1,row:1},{width:120,height:117}),{cols:0,rows:0,clamped:true});
});
test('Unscrolled row overlays align with actual displayed cell bounds, including markers',()=>{
  assert.deepEqual(pane.frozenPositions(columns,2,{x:2,tx:0},box.width,48),[
    [0,48,100],[1,148,80],[2,228,150],[3,378,50],[4,428,120]]);
});
test('Horizontal scrolling never makes a cell behind a frozen column selectable above it',()=>{
  assert.deepEqual(pane.frozenPositions(columns,2,{x:4,tx:-17},box.width,48),[
    [0,48,100],[1,148,80],[4,211,120],[5,331,96],[6,427,88]]);
  assert.deepEqual(pane.frozenPositions(columns,0,{x:6,tx:-4},200,0),[[6,-4,88],[7,84,200]]);
});
test('Fit overshoot, out-of-date scroll and heading changes stay bounded after hiding',()=>{
  assert.deepEqual(pane.frozenPositions(columns,1,{x:0,tx:-99},194,0),[[0,0,100],[1,100,80],[2,180,150]]);
  assert.deepEqual(pane.frozenPositions(columns,1,{x:15,tx:-9},194,0),[[0,0,100]]);
});
