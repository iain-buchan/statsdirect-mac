// An edit can take several trips to the host. After a load, the same page and
// the same coordinates may belong to an entirely different workbook.
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {follow, standIn} from './session-stand-in.mjs';
import {hostFormulaSession} from './formula-session.mjs';

function sheets(n) {
  const cell = (col, row, value, formula = '') => ({col, row, text:String(value), kind:'number', formula});
  return [{name:'Data', headerRow:false, columns:8, rows:40, arrayMetadata:true, protectedFormulaCells:[],
    cells:[cell(0, 0, 2), cell(1, 1, n), cell(2, 0, n * 2, 'B2*2')]}];
}

for (const waitFor of ['counts', 'all', 'holds', 'release', 'lines', 'edit', 'formulas']) {
  for (const failure of [false, true]) test('load another workbook before ' + waitFor + (failure ? ' fails' : ' returns'), async () => {
    const w = new WorkbookStore(), first = sheets(5), second = sheets(25);
    const {session, calc, fake, formulaSession, settled} = follow(w, first, fake => {
      if (waitFor === 'release') fake.held.add('2,0');
    });
    w.enableFormulaAuthoring();
    const reached = Promise.withResolvers(), finish = Promise.withResolvers();
    session.send = async text => {
      const q = JSON.parse(text);
      const result = q.action === 'lines'
        ? {reply:JSON.stringify({arrays:[], cells:[], calculated:0, ms:{apply:0,calculate:0,write:0}}),hostMs:0}
        : await fake.send(text);
      if (q.action === waitFor) {
        reached.resolve();
        await finish.promise;
        if (failure) throw new Error('First page failed');
      }
      return result;
    };
    w.load({name:'First.xlsx',id:'first',sheets:first,calculation:{},formulaSession,formulaCount:1});
    if (['lines','edit','formulas','release'].includes(waitFor)) {
      await settled();
      if (waitFor === 'release') assert.ok(calc.accept(calc.state.generation));
      else {
        const store = w.sheets[0].store;
        const col = waitFor === 'formulas' ? 4 : 1;
        store.apply([[col,0,'Result'], [col,1,'4.5']], 40, 9, [{col,count:1}]);
        w.changed();
      }
    }
    const sent = await Promise.race([reached.promise.then(() => true), session.queue.then(() => false)]);
    assert.equal(sent, true, 'Missing request ' + waitFor);
    const before = session.queue, other = standIn(second);
    session.send = other.send;
    w.load({name:'Second.xlsx',id:'second',sheets:second,calculation:{},formulaSession:{...formulaSession,held:0},formulaCount:1});
    await settled();
    const store = w.sheets[0].store, state = session.told, revision = session.answered;
    const calls = other.requests.length;
    finish.resolve();
    await before;
    assert.equal(other.requests.length, calls);
    assert.equal(session.stopped, null);
    assert.equal(session.told, state);
    assert.equal(session.answered, revision);
    assert.ok(store.type([[0,0,'7']]));
    w.changed();
    await settled();
    assert.equal(calc.state.status, 'ready');
    assert.equal(store.cols[1].numAt(1), 25);
    assert.equal(store.cols[2].numAt(0), 50);
    assert.equal(store.formulaUnavailable(2,0), false);
  });
}

test('a late snapshot cannot start a native session for the replacement workbook', async t => {
  const sent = [], done = Promise.withResolvers(), saved = globalThis.webkit;
  t.after(() => { if (saved === undefined) delete globalThis.webkit; else globalThis.webkit = saved; });
  globalThis.webkit = {messageHandlers:{statsDirectFormula:{postMessage:async body => sent.push(body)}}};
  const w = new WorkbookStore(), session = hostFormulaSession(w, () => done.promise);
  t.after(() => delete globalThis.statsDirectFormulaSession);
  const old = session.open([]);
  session.opened(null);
  done.resolve({id:'first'});
  await old;
  assert.deepEqual(sent, []);
});
