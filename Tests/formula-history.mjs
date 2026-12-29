// formula-history.mjs DRIVER [ENGINE] : what Undo, Redo, the recovery of a worksheet and a save make of formulas and of the values that
// take their places. The page's own model (Grid) with the app's formula engine, reader and writer (formula-page.mjs).
import assert from 'node:assert/strict';
import test from 'node:test';
import {page, excelWithResults, loose} from './formula-page.mjs';

const reopened = async p => { const again = page((await p.save()).opened); await again.settled(); return again; };
const numbers = cells => page(loose('Untitled', [{name: 'Sheet 1', cells}]));
const shown = (p, ...cells) => cells.map(x => p.get(x));

test('a value that takes the place of an array of one cell is the value of the cell, in the file too', async () => {
  for (const first of ['B1', 'D1']) {
    const p = page();
    for (const [cell, text] of [['B1', '=SEQUENCE(1)'], ['D1', '=SEQUENCE(2)']].sort(x => x[0] === first ? -1 : 1)) await p.type(cell, text);
    await p.type('C1', '=B1+1'); await p.type('B1', '35');
    assert.deepEqual(shown(p, 'B1', 'C1', 'D1', 'D2'), ['35', '36', '1', '2']);
    await p.type('B1', '36');
    assert.deepEqual(shown(await reopened(p), 'B1', 'C1', 'D1', 'D2'), ['36', '37', '1', '2'], first + ' first');
  }
});

test('a number of the file that a formula replaced for a while is saved as it was changed last', async () => {
  const p = page(await excelWithResults([{name: 'Data', cells: {A1: 2, C1: ['A1+1', 3]}}]));
  await p.settled();
  await p.type('A1', '=2*3'); await p.type('A1', '5'); await p.undo(); await p.undo();
  assert.deepEqual(shown(p, 'A1', 'C1'), ['2', '3']);
  await p.type('A1', '6');
  assert.deepEqual(shown(p, 'A1', 'C1'), ['6', '7']);
  assert.deepEqual(shown(await reopened(p), 'A1', 'C1'), ['6', '7']);
});

test('Undo of a formula brings back the value that had taken the place of an earlier formula', async () => {
  for (const p of [numbers({A1: 2}), page(await excelWithResults([{name: 'Data', cells: {A1: 2, B1: ['A1*3', 6], C1: ['B1+1', 7]}}]))]) {
    await p.settled();
    if (!p.formula('B1')) { await p.type('B1', '=A1*3'); await p.type('C1', '=B1+1'); }
    await p.type('B1', '35'); await p.type('B1', '=1+1'); await p.undo();
    assert.deepEqual(shown(p, 'B1', 'C1'), ['35', '36']);
    assert.deepEqual(shown(await reopened(p), 'B1', 'C1'), ['35', '36']);
    await p.redo();
    assert.deepEqual(shown(p, 'B1', 'C1'), ['2', '3']);
  }
});

test('a value equal to the result that it replaces, or nothing, outlasts recovery and quick Undo and Redo', async () => {
  for (const [text, b1, c1] of [['4', '4', '5'], ['', '', '1'], ['5', '5', '6']]) {
    const start = async () => { const p = numbers({A1: 2}); await p.type('C1', '=B1+1'); await p.type('B1', '=A1*2'); return p; };
    const replace = p => p.act(() => text ? p.w.sheets[0].store.paste(1, 0, text) : p.w.sheets[0].store.clear([[1, 0, '']])), p = await start();
    await replace(p);
    await p.type('D1', '77');
    const recovered = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 2}}]), undefined, p.steps);
    await recovered.settled();
    assert.deepEqual(shown(recovered, 'B1', 'C1', 'D1'), [b1, c1, '77'], 'recovered: ' + text);
    const q = await start();
    await replace(q);
    for (const go of ['undo', 'undo', 'redo', 'redo']) { assert.notEqual(q.w[go](), -1); q.changed(); }
    await q.settled();
    assert.deepEqual(shown(q, 'B1', 'C1'), [b1, c1], 'Undo and Redo without a pause: ' + text);
    assert.deepEqual(shown(await reopened(q), 'B1', 'C1'), [b1, c1]);
  }
});

test('a value in the way of an array comes back with Undo, and the array shows as far as it reaches', async () => {
  const p = numbers({A1: 1, B3: 9});
  await p.type('B1', '=SEQUENCE(4)');
  assert.deepEqual(shown(p, 'B1', 'B3'), ['#SPILL!', '9']);
  await p.act(() => p.w.sheets[0].store.clear([[1, 2, '']]));
  assert.deepEqual(shown(p, 'B1', 'B2', 'B3', 'B4'), ['1', '2', '3', '4']);
  await p.undo();
  assert.deepEqual(shown(p, 'B1', 'B2', 'B3', 'B4'), ['#SPILL!', '', '9', '']);
  assert.deepEqual(shown(await reopened(p), 'B1', 'B3'), ['#SPILL!', '9']);
  await p.redo(); await p.undo(); await p.redo();
  assert.deepEqual(shown(p, 'B1', 'B2', 'B3', 'B4'), ['1', '2', '3', '4']);
  // The array reaches beyond the columns that the worksheet had when the first of the undone steps was made.
  const store = p.w.sheets[0].store;
  await p.type('A1', '2'); await p.type('D2', '=SEQUENCE(1,A1*4)'); await p.undo(); await p.undo(); await p.redo(); await p.redo();
  assert.equal(p.get('K2'), '8');
  assert.equal(store.columns.length, 11);
  await p.type('A3', '1'); await p.undo();
  assert.equal(store.columns.length, 11);
});

// Random edits of a small worksheet, each followed by Undo, Redo or more edits, with and without waiting for the engine between them.
// Whatever is done, three things hold: the worksheet shows what a new one with the same values and formulas shows, Undo and Redo bring
// back exactly what it showed at that step, and so do the recovery of the worksheet and the saved file when it is opened again.
const WALKS = Number(process.env.WALKS ?? 24), STEPS = Number(process.env.STEPS ?? 60), FIRST = Number(process.env.WALK ?? 1);
const random = seed => () => { seed = seed + 0x6D2B79F5 | 0; let t = Math.imul(seed ^ seed >>> 15, 1 | seed); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };
// The same values and formulas in a worksheet that has no history, worked out by a session of its own.
async function anew(p) {
  const sheets = p.w.sheets.map(({name, store}) => {
    const cells = [], formulaRegions = [];
    store.forEachCell((col, row, text, kind) => {
      const formula = store.formulaNow(col, row);
      if (formula) {
        cells.push({col, row, text: '', kind: 'blank', formula});
        if (store.dynamicAnchor(col, row)) formulaRegions.push({arrayKind: 'dynamic', firstColumn: col, lastColumn: col, firstRow: row, lastRow: row});
      } else if (!store.formulaResult(col, row) && text !== '') cells.push({col, row, text, kind});
    });
    return {name, rows: store.rows, columns: store.columns.length, headerRow: false, cells, formulaRegions};
  });
  const fresh = page({name: 'Anew', formulaCount: 0, sheets});
  if (sheets.some(s => s.cells.some(x => x.formula))) { fresh.link.begin(); fresh.calc.begin(); fresh.link.changed(); }
  await fresh.settled();
  return fresh;
}
const letters = 'ABCDE';
async function walk(seed, {structure = true, held = false} = {}) {
  const next = random(seed), pick = list => list[Math.floor(next() * list.length)], up = n => Math.floor(next() * n);
  const cell = () => pick(letters) + (1 + up(6)), number = () => String(up(9));
  const range = () => { const a = cell(), b = cell(); return a + ':' + b; };
  const formula = () => pick([() => `=${cell()}*3`, () => `=${cell()}+1`, () => `=SUM(${range()})`, () => `=SEQUENCE(${1 + up(3)})`, () => `=SEQUENCE(${cell()})`, () => `=${range()}*2`,
    () => '=1+1', () => `=IF(RAND()>=0,${cell()},0)`, () => `=SUMIFS(${pick(letters)}1:${pick(letters)}6,A1:A6,">1")`, () => `=COUNT(${range()})&"n"`])();
  const kind = held ? 'held' : pick(['new', 'file']);
  let data;
  if (kind === 'new') data = () => loose('Untitled', [{name: 'Sheet 1', cells: {A1: 2, A2: 3, A3: 1, B1: 'text'}}]);
  else {
    const wrong = held ? 900 : 0;
    const opened = await excelWithResults([{name: 'Data', cells: {A1: 2, A2: 3, A3: 1, A4: 4, B1: ['A1*3', 6 + wrong], B2: ['SUM(A1:A3)', 6], C1: ['B1+1', 7 + wrong], C4: ['_xlfn.SEQUENCE(A2)', 1, 'C4:C6'], C5: 2, C6: 3, D2: ['A4*2', 8 + wrong]}}]);
    let first = opened;
    data = () => { const it = first; first = null; return it ?? Promise.reject(Error('a file is opened once')); };
  }
  const p = page(await data());
  await p.settled();
  const trail = [];
  const states = [p.state()];
  let position = 0;
  // Where arrays compete for the same cells, which of them has room turns on what was there first, as in Excel, and so may a ring through
  // the cells that an array fills: then only what was entered is compared.
  const entered = state => Object.fromEntries(Object.entries(state).filter(([, text]) => !text.startsWith('(array)')).map(([id, text]) => [id, text.startsWith('=') ? text.replace(/ [^ ]* \S+$/, '') : text]));
  const check = (what, actual, expected) => {
    if (typeof expected === 'object' && [actual, expected].some(x => Object.values(x).some(text => /#SPILL!|#CIRCULAR!/.test(text)))) { actual = entered(actual); expected = entered(expected); }
    const lines = state => typeof state === 'object' ? Object.entries(state).map(x => x.join(' ')) : [String(state)], [has, wanted] = [lines(actual), lines(expected)];
    const extra = has.filter(x => !wanted.includes(x)), missing = wanted.filter(x => !has.includes(x));
    if (extra.length || missing.length) throw Error(`walk ${seed} (${kind}), ${what}\n${[...extra.map(x => '+ ' + x), ...missing.map(x => '- ' + x)].join('\n')}\nwith\n  ${wanted.filter(x => has.includes(x)).join('\n  ')}\nafter\n  ${trail.join('\n  ')}`);
  };
  for (let i = 0; i < STEPS; i++) {
    const hurry = next() < 0.25 ? 1 + up(4) : 0;
    for (let k = 0; k <= hurry; k++) {
      const store = p.w.sheets[0].store, at = cell(), [c, r] = [letters.indexOf(at[0]), at.slice(1) - 1];
      const what = pick(['number', 'number', 'same', 'formula', 'formula', 'formula', 'clear', 'paste', 'undo', 'undo', 'undo', 'redo', 'redo', ...structure ? ['insertRow', 'deleteRow', 'insertColumn', 'deleteColumn'] : []]);
      let made, note = what + ' ' + at;
      try {
        if (what === 'undo' || what === 'redo') {
          made = p.w[what]() >= 0;
          if (made) position += what === 'undo' ? -1 : 1;
          note = what;
        } else {
          const text = what === 'same' ? store.get(c, r) || '0' : what === 'formula' ? formula() : number();
          if (what === 'number' || what === 'same' || what === 'formula') { note = `${at}: ${text}`; made = store.type([[c, r, text]]); }
          else if (what === 'clear') made = store.clear([[c, r, ''], [c, r + 1, '']]);
          else if (what === 'paste') { const block = `${number()}\t${number()}\n${number()}\t${number()}`; note = `paste ${at} ${JSON.stringify(block)}`; made = store.paste(c, r, block); }
          else { made = p.command(what, c, r).changed; }
          if (made) { position++; states.length = position; }
        }
      } catch (e) {
        if (/Cannot|undefined|not a function/.test(e.message)) throw Object.assign(e, {message: `walk ${seed}, ${note}, after:\n  ${trail.join('\n  ')}\n${e.message}`});
        continue;     // refused, with its reason
      }
      if (!made) continue;
      trail.push(note + (k < hurry ? ' (at once)' : ''));
      p.changed();
    }
    await p.settled();
    const now = p.state();
    if (p.calc.problem) throw Error(`walk ${seed}: ${p.calc.problem}\n  ${trail.join('\n  ')}`);
    if (states[position]) check('step ' + position, now, states[position]); else states[position] = now;
    if (i % 6 === 5) {
      const plain = state => Object.fromEntries(Object.entries(state).map(([id, text]) => [id.replace(/^.*!/, ''), held ? text.replace(/ \S+$/, '') : text]));
      if (!held) check('anew', plain((await anew(p)).state()), plain(now));
      const saved = page((await p.save()).opened);
      await saved.settled();
      check('saved and opened again', plain(saved.state()), plain(now));
      if (held) for (const [id, text] of Object.entries(now)) if (text.endsWith(' held')) check('held in the file: ' + id, / held$/.test(saved.state()[id]), true);
    }
    if (kind === 'new' && p.steps?.length && i % 6 === 2) {
      let recovered;
      try { recovered = page(await data(), undefined, p.steps); }
      catch (e) { e.message += ` walk ${seed}, after:\n  ${trail.join('\n  ')}\n  ${p.steps.slice(-4).join('\n  ')}`; throw e; }
      await recovered.settled();
      check('recovered', recovered.state(), now);
    }
  }
}
test('a result that the user has to settle is on hold again in the file, also when its formula is written again', async () => {
  const sequence = {A1: 4, C1: ['_xlfn.SEQUENCE(A1)', 901, 'C1:C4'], C2: 2, C3: 3, C4: 4};
  for (const approved of [true, false]) {
    // An array whose result was used without the values of the file gives up two cells, and one of them takes a number.
    const p = page(await excelWithResults([{name: 'Data', cells: sequence}]));
    await p.settled();
    assert.equal(p.state()['Data!C1'], '=SEQUENCE(A1)# 901 held');
    if (!approved) { await assert.rejects(p.type('C3', '53'), /Edit C1 to change this array/); continue; }
    assert.equal(p.calc.accept(p.calc.state.generation), true);
    await p.settled();
    await p.type('A1', '2'); await p.type('C3', '53');
    assert.deepEqual(shown(p, 'C1', 'C2', 'C3', 'C4'), ['1', '2', '53', '']);
    const again = await reopened(p);
    assert.equal(again.state()['Data!C1'], '=SEQUENCE(A1)# 1 held');
    assert.equal((await reopened(again)).state()['Data!C1'], '=SEQUENCE(A1)# 1 held');
  }
  // The same formula typed over one on hold is the same question. Another formula is not.
  for (const [text, last] of [['=A1*3', '=A1*3 6 held'], ['=A1*4', '=A1*4 8 ok']]) {
    const p = page(await excelWithResults([{name: 'Data', cells: {A1: 2, B1: ['A1*3', 901]}}]));
    await p.settled();
    await p.type('B1', '65'); await p.type('B1', text);
    assert.equal(p.state()['Data!B1'], last);
    assert.equal((await reopened(p)).state()['Data!B1'], last);
  }
  // An array that holds an error as Excel does leaves no question, however often it is saved. One that differs does.
  const inverse = {A1: 4, C1: ['1/(_xlfn.SEQUENCE(A1)-2)', -1, 'C1:C4'], C2: '#DIV/0!', C3: 1, C4: 0.5};
  for (const [change, state] of [[{}, 'ok'], [{C3: 77}, 'held'], [{C2: 7}, 'held'], [{C3: '#DIV/0!'}, 'held']]) {
    const p = page(await excelWithResults([{name: 'Data', cells: {...inverse, ...change}}]));
    await p.settled();
    assert.equal(p.state()['Data!C1'], '=1/(SEQUENCE(A1)-2)# -1 ' + state, JSON.stringify(change));
    await p.type('A3', '1');
    const again = await reopened(p);
    assert.equal(again.state()['Data!C1'], '=1/(SEQUENCE(A1)-2)# -1 ' + state, JSON.stringify(change) + ', saved');
    assert.equal((await reopened(again)).state()['Data!C1'], '=1/(SEQUENCE(A1)-2)# -1 ' + state, JSON.stringify(change) + ', saved again');
  }
});

test('random edits, Undo and Redo: the worksheet, its recovery and its file always agree', async () => {
  for (let seed = FIRST; seed < FIRST + WALKS; seed++) await walk(seed, {structure: false});
});
