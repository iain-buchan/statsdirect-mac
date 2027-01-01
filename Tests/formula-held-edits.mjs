// Exercise the worksheet and the native formula session together. The saved range has only two
// cells. It is the current extent, which can change on an input edit or on insertion, that matters.
import assert from 'node:assert/strict';
import test from 'node:test';
import {page, excelWithResults, block} from './formula-page.mjs';
import {checkColumnData} from '../Grid/analysis-source.mjs';
import {WorksheetClipboard} from '../Grid/worksheet-clipboard.mjs';
import {prepareShift} from '../Grid/worksheet-actions.mjs';

async function reopened(p) {
  const q = page((await p.save()).opened);
  await q.settled();
  return q;
}
async function held(across = false) {
  const spill = across ? {E1: ['_xlfn.TRANSPOSE(_xlfn.UNIQUE(A1:A3))', 901, 'E1:F1'], F1: 902}
    : {E1: ['_xlfn.UNIQUE(A1:A3)', 901, 'E1:E2'], E2: 902};
  const p = page(await excelWithResults([{name: 'Data', cells: {A1: 1, A2: 2, A3: 2, A4: 9, K9: 1, ...spill}}]));
  await p.settled();
  await p.type('K5', '1');
  const q = await reopened(p);
  assert.equal(q.calc.state.status, 'review');
  return q;
}
async function release(p) {
  assert.ok(p.calc.accept(p.calc.state.generation));
  await p.settled();
  assert.equal(p.calc.state.status, 'ready');
}
function unchanged(p, edit, reason) {
  const {store} = p.w.sheets[0];
  const before = () => [p.state(), store.version, store.shifts.length, store.undoStack.length, store.redoStack.length, p.calc.state.generation];
  const snapshot = before();
  assert.throws(edit, reason);
  assert.deepEqual(before(), snapshot);
}

for (const across of [false, true]) test('a growing array on hold cannot be split by a ' + (across ? 'column' : 'row') + ' edit', async () => {
  const p = await held(across), [x, y] = across ? [6, 0] : [0, 2], axis = across ? 'Column' : 'Row';
  await p.type('A3', '3');
  assert.match(p.state()[across ? 'Data!G1' : 'Data!E3'], /^\(array\)/);
  for (const command of ['delete' + axis, 'insert' + axis]) {
    unchanged(p, () => prepareShift(p.w, 0, block(x, y), command), /split.*array formula.*E1/);
    unchanged(p, () => p.command(command, x, y), /split.*array formula.*E1/);
  }
  await p.undo();
  assert.equal(p.get('A3'), '2');
  await p.redo();
  assert.equal(p.calc.state.status, 'review');
  assert.equal((await reopened(p)).calc.state.status, 'review');
  await release(p);
  await p.run('delete' + axis, x, y);
  assert.equal(p.calc.state.status, 'ready');
  assert.equal(p.get(across ? 'G1' : 'A3'), across ? '3' : '9');
  await p.undo();
  assert.equal(p.get(across ? 'G1' : 'E3'), '3');
});

test('a change requested before recalculation cannot rely on the old extent', async () => {
  const p = await held();
  const pending = p.type('A3', '3');
  unchanged(p, () => p.command('deleteRow', 0, 2), /calculat/i);
  await pending;
  unchanged(p, () => p.command('deleteRow', 0, 2), /split.*array formula/);
  await p.run('insertRow', 0, 0);
  unchanged(p, () => p.command('deleteRow', 0, 3), /split.*array formula.*E2/);
  await p.run('deleteRow', 0, 1, 1, 3);
  assert.equal(p.calc.state.status, 'idle');
  assert.equal(p.get('A2'), '9');
});

test('Undo of an insertion that grew a held array waits for review and can then be retried', async () => {
  const p = await held();
  await p.run('insertRow', 0, 2);
  assert.match(p.state()['Data!E3'], /^\(array\)/);
  unchanged(p, () => p.w.undo(), /split.*array formula.*E1/);
  await release(p);
  await p.undo();
  assert.equal(p.get('A3'), '2');
  await p.redo();
  assert.equal(p.calc.state.status, 'ready');
});

test('a held formula remains protected when an edit and reopen leave an error on display', async () => {
  const fixture = {A1:3,A2:4,B1:['A1*2',6],B2:['A2*2',8],C1:['ROUND(B1,0)',901], E1:['IFERROR(C1,777)',901]};
  const clip = (p,c,cut=false) => new WorksheetClipboard().capture(p.w.sheets[0].store,[0],[c],cut?'cut':'copy',cut);
  const checkHeld = p => {
    const store = p.w.sheets[0].store;
    assert.equal(p.calc.state.status,'review');
    assert.equal(p.get('C1'),'#VALUE!');
    assert.equal(p.get('B1'),'#VALUE!');
    assert.equal(store.formulaUnavailable(2,0),true);
    assert.throws(()=>checkColumnData(p.values(2,1,1)));
    assert.throws(()=>checkColumnData(p.values(4,1,1)));
    assert.throws(()=>clip(p,2),/Cell C1 is on hold/);
    assert.throws(()=>clip(p,2,true),/Cell C1 is on hold/);
    assert.throws(()=>clip(p,4),/Copy other cells/);
    assert.doesNotThrow(()=>clip(p,1));
    assert.throws(()=>p.command('fillDown',2,0,1,2),/Cell C1 is on hold/);
    assert.throws(()=>p.command('fillRight',2,0,2,1),/Cell C1 is on hold/);
    assert.equal(p.formula('C2'),'');
    assert.equal(p.formula('D1'),'');
  };
  let p=page(await excelWithResults([{name:'Data',cells:fixture}]));
  await p.settled();
  assert.throws(()=>clip(p,2),/Cell C1 is on hold/);
  await p.type('A1','x');
  assert.throws(()=>clip(p,2),/Cell C1 is on hold/);
  p=await reopened(p);
  checkHeld(p);
  p=await reopened(p);
  checkHeld(p);
  await p.type('A1','3');
  assert.throws(()=>clip(p,2),/Cell C1 is on hold/);
  await p.undo();
  checkHeld(p);
  await p.act(()=>p.calc.accept(p.calc.state.generation));
  assert.equal(p.get('C1'),'#VALUE!');
  assert.doesNotThrow(()=>clip(p,2));
  await p.run('fillDown',2,0,1,2);
  assert.equal(p.formula('C2'),'ROUND(B2,0)');
  assert.equal(p.get('C2'),'8');
  assert.deepEqual(p.values(2,2,2).columns[0].values,['8']);
  await p.undo();
  assert.equal(p.formula('C2'),'');
  await p.redo();
  assert.equal(p.get('C2'),'8');
  p=await reopened(p);
  assert.deepEqual(p.values(2,2,2).columns[0].values,['8']);
});
