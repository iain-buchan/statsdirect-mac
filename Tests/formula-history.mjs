// formula-history.mjs DRIVER [ENGINE] : what Undo, Redo, the recovery of a worksheet and a save make of formulas and of the values that
// take their places. The page's own model (Grid) with the app's formula engine, reader and writer (formula-page.mjs).
import assert from 'node:assert/strict';
import test from 'node:test';
import {page, excelWithResults, loose, differences, inEither, winnersBeside} from './formula-page.mjs';
import {spelling} from '../Grid/formula-session.mjs';
import {columnName} from '../Grid/store.mjs';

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

test('Undo of a value typed over a formula, and of the deletion before it, gives the formula all that it read', async () => {
  const cells = {A1: 1, A2: 2, A3: 3, A4: 4}, file = {...cells, D1: ['SUM(A2:A4)', 9], E1: ['D1+1', 10], F1: ['A2*10', 20]};
  for (const [kind, p] of [['a new workbook', numbers(cells)], ['an Excel workbook', page(await excelWithResults([{name: 'Data', cells: file}]))]]) {
    await p.settled();
    if (!p.formula('D1')) for (const [cell, text] of [['D1', '=SUM(A2:A4)'], ['E1', '=D1+1'], ['F1', '=A2*10']]) await p.type(cell, text);
    const before = p.state();
    for (const [command, x, y] of [['deleteRow', 0, 1], ['deleteColumn', 0, 0], ['insertRow', 0, 2]]) {
      await p.run(command, x, y);
      const column = command === 'deleteColumn' ? 'CE' : 'DF';
      await p.type(column[0] + '1', '77'); await p.type(column[1] + '1', '=1+1');
      for (let i = 0; i < 3; i++) await p.undo();
      assert.deepEqual(p.state(), before, kind + ', ' + command);
      for (let i = 0; i < 3; i++) await p.redo();
      for (let i = 0; i < 3; i++) await p.undo();
      assert.deepEqual(p.state(), before, kind + ', ' + command + ', and once more');
    }
    assert.deepEqual((await reopened(p)).state(), before, kind);
  }
});

test('a result on hold is on hold again when Undo brings its formula back, whatever held the cell meanwhile', async () => {
  const p = page(await excelWithResults([{name: 'Data', cells: {A1: 2, A2: 3, B1: ['A1*3', 901], B2: ['A2*5', 902]}}]));
  await p.settled();
  const before = p.state();
  assert.deepEqual(['B1', 'B2'].map(x => before['Data!' + x]), ['=A1*3 901 held', '=A2*5 902 held']);
  await p.type('B1', '65'); await p.run('deleteRow', 0, 0); await p.type('B1', '66');
  for (let i = 0; i < 3; i++) await p.undo();
  assert.deepEqual(p.state(), {...before, 'Data!B1': '=A1*3 6 held', 'Data!B2': '=A2*5 15 held'});
  await p.type('C1', '1');
  const again = await reopened(p);
  assert.deepEqual(['B1', 'B2'].map(x => again.state()['Data!' + x]), ['=A1*3 6 held', '=A2*5 15 held']);
  // The engine stops while the only formula of the file is replaced: no new session is opened that would not know of the hold.
  const q = page(await excelWithResults([{name: 'Data', cells: {A1: 2, B1: ['A1*3', 901]}}]));
  await q.settled();
  await q.type('B1', '65');
  q.broken = true; await q.type('A1', '3'); q.broken = false;
  await q.undo(); await q.undo();
  assert.notEqual(q.state()['Data!B1'], '=A1*3 6 ok');
  assert.match((await reopened(q)).state()['Data!B1'], / held$/);
});

test('rows put in again take the formulas typed here along as they read now', async () => {
  const p = numbers({A1: 2, A4: 4, A5: 5});
  await p.type('B2', '=A4*2'); await p.type('B1', '=A1+1');
  // Two changes before the engine has said how the formulas read after the first.
  for (const row of [2, 8]) { p.command(row === 2 ? 'insertRow' : 'deleteRow', 0, row); p.changed(); }
  await p.settled();
  assert.deepEqual([p.formula('B2'), p.get('B2')], ['A5*2', '8']);
  await p.type('C1', '=B1'); await p.undo();
  for (const go of ['undo', 'redo', 'undo', 'undo', 'redo', 'redo']) await p[go]();
  assert.deepEqual([p.calc.problem, p.formula('B2'), p.get('B2'), p.formula('B1'), p.formula('C1')], [null, 'A5*2', '8', 'A1+1', '']);
  assert.deepEqual([(await reopened(p)).formula('B2'), (await reopened(p)).get('B2')], ['A5*2', '8']);
});

test('Undo goes back past the first formula typed here, to rows and columns put in before it, and formulas can be typed on', async () => {
  const p = numbers({A1: 2, A2: 3});
  await p.run('insertColumn', 0, 0); await p.run('deleteRow', 1, 1);
  await p.type('C1', '=B1*3');
  assert.equal(p.get('C1'), '6');
  for (let i = 0; i < 3; i++) await p.undo();
  assert.deepEqual([p.calc.problem, ...shown(p, 'A1', 'A2', 'B1')], [null, '2', '3', '']);
  for (let i = 0; i < 3; i++) await p.redo();
  assert.deepEqual([p.calc.problem, p.get('C1')], [null, '6']);
  for (let i = 0; i < 3; i++) await p.undo();
  await p.type('B1', '=A1+A2');
  assert.deepEqual([p.calc.problem, p.get('B1')], [null, '5']);
});

test('a locked worksheet is saved with a value in a cell that an array has given up', async () => {
  const p = page(await excelWithResults([{name: 'Data', cells: {A1: 4, C1: ['_xlfn.SEQUENCE(A1)', 1, 'C1:C4'], C2: 2, C3: 3, C4: 4}}]));
  await p.settled();
  await p.type('A1', '2'); await p.type('C3', '53');
  await p.run('lockSheet', 0, 0, 1, 1);
  const again = await reopened(p);
  assert.deepEqual([...shown(again, 'C1', 'C2', 'C3', 'C4'), again.w.sheets[0].store.locked], ['1', '2', '53', '', true]);
});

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

test('a formula with another worksheet or another sign is another formula, whatever the quotation marks round the names', async () => {
  // Of each: the other worksheet, the formula that reads it and one that reads Data, and what they give of 44, 88 and what is changed to 45 and 90.
  for (const [name, one, other, was, now] of [['-Data', "'-Data'!A1", '-Data!A1', ['88', '90'], ['-44', '-45']], ['1+Data', "'1+Data'!A1", '1+Data!A1', ['88', '90'], ['45', '46']]]) for (const [first, second, before, after] of [[one, other, was, now], [other, one, now, was]]) {
    const p = page(await excelWithResults([{name: 'Home', cells: {B1: [first, 999], C1: ['B1*2', 1998]}}, {name: 'Data', cells: {A1: 44}}, {name, cells: {A1: 88}}]));
    const reads = (values, what) => assert.deepEqual([shown(p, 'B1', 'C1'), holds(p, 'held')], [[values, String(2 * values)], {}], first + ' to ' + second + ', ' + what);
    await p.settled();
    assert.deepEqual(holds(p, 'held'), {B1: 'on hold'}, first);
    assert.ok(p.calc.accept(p.calc.state.generation)); await p.settled(); reads(before[0], 'released');
    await p.type('B1', '=' + second); reads(after[0], 'typed over it');
    await p.type('A1', '45', 1); await p.type('A1', '90', 2); reads(after[1], 'other numbers');
    for (let i = 0; i < 3; i++) await p.undo();
    reads(before[0], 'taken back');
    for (let i = 0; i < 3; i++) await p.redo();
    reads(after[1], 'done again');
    const again = await reopened(p);
    assert.deepEqual([...shown(again, 'B1', 'C1'), holds(again, 'held')], [after[1], String(2 * after[1]), {}], first + ' to ' + second + ', opened again');
    // The formula that was there, with or without quotation marks where both are right, is still the one released.
    if (first === other) { for (let i = 0; i < 3; i++) await p.undo(); await p.type('B1', '=' + second); await p.type('B1', '=' + first.replace('Data', "'data'")); reads(before[0], 'the first one typed again'); }
  }
});

test('the array of a file can be edited once it is released, also when an earlier change of rows or columns is taken back', async () => {
  const cells = {A1: 2, A2: 3, B1: ['A1*3', 906], C4: ['_xlfn.SEQUENCE(A2)', 901, 'C4:C6'], C5: 902, C6: 903, A8: ['_xlfn.SEQUENCE(1,A2)', 901, 'A8:C8'], B8: 902, C8: 903};
  for (const [[command, x, y], ...steps] of [[['insertRow', 0, 0], 'release', 'undo'], [['insertRow', 0, 0], 'undo', 'release', 'redo'], [['insertColumn', 0, 0], 'release', 'undo'],
    [['deleteRow', 0, 7], 'release', 'undo'], [['deleteRow', 0, 7], 'undo', 'release', 'redo', 'undo']]) {
    const p = page(await excelWithResults([{name: 'Data', cells}])), {store} = p.w.sheets[0];
    await p.settled();
    await p.act(() => p.command(command, x, y));
    for (const step of steps) if (step === 'release') { assert.ok(p.calc.accept(p.calc.state.generation)); await p.settled(); } else await p[step]();
    for (const [c, r] of store.formulaRegions.map(a => [a.firstColumn, a.firstRow])) {
      const below = store.formulaNow(c, r).includes('(1,') ? [c + 1, r] : [c, r + 1], what = [command, x, y, ...steps, columnName(c) + (r + 1)].join(' ');
      assert.equal(store.get(...below), '2', what);
      await p.act(() => store.type([[c, r, '=SEQUENCE(1)']]));
      await p.act(() => store.type([[...below, '77']]));
      assert.deepEqual([store.get(c, r), store.get(...below)], ['1', '77'], what);
    }
    const again = await reopened(p);
    assert.deepEqual(again.w.sheets[0].store.formulaRegions.map(a => again.w.sheets[0].store.get(a.firstColumn, a.firstRow)), store.formulaRegions.map(() => '1'));
  }
});

test('a value typed where an array of the file no longer reaches is there after recovery, whether or not the array was on hold', async () => {
  for (const wrong of [0, 900]) {
    const book = () => excelWithResults([{name: 'Data', cells: {A2: 3, C4: ['_xlfn.SEQUENCE(A2)', 1 + wrong, 'C4:C6'], C5: 2 + wrong, C6: 3 + wrong}}]);
    const p = page(await book()), release = async p => { if (wrong) { assert.ok(p.calc.accept(p.calc.state.generation)); await p.settled(); } };
    await p.settled(); await release(p);
    await p.type('A2', '1'); await p.type('C5', '77');
    const recovered = page(await book(), undefined, p.steps);
    await recovered.settled();
    assert.equal(recovered.calc.problem, null);
    // (A release is for as long as the workbook is open.)
    for (const book of [recovered, await reopened(recovered)]) {
      assert.deepEqual([holds(book, 'held'), ...shown(book, 'C5', 'C6')], [wrong ? {C4: 'on hold'} : {}, '77', '']);
      await release(book);
      assert.deepEqual(shown(book, 'C4', 'C5', 'C6'), ['1', '77', '']);
    }
    await recovered.type('A2', '2'); await recovered.type('C5', '');
    assert.deepEqual(shown(recovered, 'C4', 'C5', 'C6'), ['1', '2', '']);
  }
});

// Random edits of a small worksheet, each followed by Undo, Redo or more edits, with and without waiting for the engine between them.
// Whatever is done, three things hold: the worksheet shows what a new one with the same values and formulas shows, Undo and Redo bring
// back exactly what it showed at that step, and so do the recovery of the worksheet and the saved file when it is opened again.
// WALKS and STEPS make it longer, WALK is the first, HURRY the share of steps taken without a pause; SHORTEN=1 looks for the shortest
// part of a walk that fails.
const WALKS = Number(process.env.WALKS ?? 24), STEPS = Number(process.env.STEPS ?? 60), FIRST = Number(process.env.WALK ?? 1);
const random = seed => () => { seed = seed + 0x6D2B79F5 | 0; let t = Math.imul(seed ^ seed >>> 15, 1 | seed); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };
const HURRY = Number(process.env.HURRY ?? 0.25), letters = 'ABCDE', LINES = ['insertRow', 'deleteRow', 'insertColumn', 'deleteColumn'];
// The steps of a walk: what is done, where, with what, and whether the engine's answer is waited for.
function planned(seed, {structure = true, held = false} = {}) {
  const next = random(seed), up = n => Math.floor(next() * n), pick = list => list[up(list.length)];
  const cell = () => pick(letters) + (1 + up(6)), number = () => String(up(9)), range = () => cell() + ':' + cell();
  const formula = () => pick([() => `=${cell()}*3`, () => `=${cell()}+1`, () => `=SUM(${range()})`, () => `=SEQUENCE(${1 + up(3)})`, () => `=SEQUENCE(${cell()})`, () => `=${range()}*2`,
    () => '=1+1', () => `=IF(RAND()>=0,${cell()},0)`, () => `=SUMIFS(${pick(letters)}1:${pick(letters)}6,A1:A6,">1")`, () => `=COUNT(${range()})&"n"`])();
  const kind = held ? 'held' : pick(['new', 'file']), steps = [];
  for (let i = 0; i < STEPS; i++) {
    const hurry = next() < HURRY ? 1 + up(4) : 0;
    for (let k = 0; k <= hurry; k++) {
      const what = pick(['number', 'number', 'same', 'formula', 'formula', 'formula', 'clear', 'delete', 'paste', 'undo', 'undo', 'undo', 'redo', 'redo', ...structure ? LINES : [], ...held && next() < 0.1 ? ['release'] : []]);
      const text = what === 'formula' ? formula() : what === 'number' ? number() : what === 'paste' ? `${number()}\t${number()}\n${number()}\t${number()}` : undefined;
      steps.push({what, at: cell(), text, wait: k === hurry});
    }
  }
  return {kind, steps};
}
const FILE = wrong => [{name: 'Data', cells: {A1: 2, A2: 3, A3: 1, A4: 4, B1: ['A1*3', 6 + wrong], B2: ['SUM(A1:A3)', 6], C1: ['B1+1', 7 + wrong], C4: ['_xlfn.SEQUENCE(A2)', 1 + wrong, 'C4:C6'], C5: 2, C6: 3, D2: ['A4*2', 8 + wrong]}}];
const NEW = () => loose('Untitled', [{name: 'Sheet 1', cells: {A1: 2, A2: 3, A3: 1, B1: 'text'}}]);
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
// Every cell, its result and whether it is for use. Where two arrays want the same cells, which of them has room turns on what was there first, as in
// Excel, and so may a ring through the cells that an array fills: there, and there alone, the two may differ as `differences` says.
function same(what, actual, expected, open, kept, compared = text => text, doubtful = []) {
  const differ = differences(actual, expected, text => compared(text).replace(/^=\S+/, spelling), open, kept, doubtful);
  if (differ.length) throw Error(`${what}\n${differ.join('\n')}\nwith\n  ${Object.entries(expected).filter(([id, text]) => actual[id] === text).map(x => x.join(' ')).join('\n  ')}`);
}
// A workbook that came with results on hold: at opening they show the file's results, and after an Undo those worked out here. What is compared
// is what was entered, every result for use, which cells have none, and which results are on hold.
const withheld = text => text.replace(/^(=.*|\(array\)) .*? (stale|saved|held|unchecked|error)$/, '$1 withheld -');
const entered = state => Object.fromEntries(Object.entries(state).filter(([, text]) => !text.startsWith('(array)')).map(([id, text]) => [id, text.replace(/^(=.*) .*? \S+$/, '$1')]));
const holds = (p, ...which) => Object.fromEntries(which.flatMap(x => p.calc.holds[x]).map(([s, c, r]) => [columnName(c) + (r + 1), 'on hold']));
async function walked({kind, steps}) {
  const opened = () => kind === 'new' ? NEW() : excelWithResults(FILE(kind === 'held' ? 900 : 0)), p = page(await opened());
  await p.settled();
  const look = p => ({cells: p.state(), open: p.orderly(), anchor: p.anchor(), doubtful: p.doubtful(), kept: kind === 'held' ? p.orderly({held: true}) : () => false, held: kind === 'held' ? holds(p, 'held') : {}}), states = [look(p)];
  const alike = (what, a, b) => { same(what, a.cells, b.cells, inEither(a, b), id => a.kept(id) || b.kept(id), kind === 'held' ? withheld : undefined, [a.doubtful, b.doubtful]); same(what + ', on hold', a.held, b.held); };
  let position = 0, settled = 0, released = false;
  for (const {what, at, text, wait} of steps) {
    const store = p.w.sheets[0].store, [c, r] = [letters.indexOf(at[0]), at.slice(1) - 1];
    let made = false;
    if (what === 'release') {
      await p.settled();
      if (p.calc.accept(p.calc.state.generation)) { await p.settled(); states.length = 0; released = true; }
    } else try {
      if (what === 'undo' || what === 'redo') { made = p.w[what]() >= 0; if (made) position += what === 'undo' ? -1 : 1; }
      else {
        made = what === 'clear' ? store.clear([[c, r, ''], [c, r + 1, '']]) : what === 'delete' ? store.type([[c, r, '']]) : what === 'paste' ? store.paste(c, r, text) :
          LINES.includes(what) ? p.command(what, c, r).changed : store.type([[c, r, text ?? (store.get(c, r) || '0')]]);
        if (made) states.length = ++position;
      }
    } catch (e) {
      if (!/^Error: [A-Z]/.test(String(e)) || /Cannot|undefined/.test(e.message)) throw e;     // any other is a refusal with its reason
    }
    if (made) p.changed();
    if (!wait) continue;
    await p.settled();
    if (p.calc.problem) throw Error(p.calc.problem);
    // A range of one cell is written as that cell in the file.
    const now = look(p), plain = p => { const x = look(p); return {...x, held: {}, cells: Object.fromEntries(Object.entries(x.cells).map(([id, text]) => [id, text.replace(/\b([A-Z]+\d+):\1\b/g, '$1')]))}; };
    if (released) same('on hold again', now.held, {});
    if (states[position]) alike('step ' + position, now, states[position]); else states[position] = now;
    if (settled % 6 === 5) {
      if (kind !== 'held') alike('anew', plain(await anew(p)), plain(p));
      const saved = page((await p.save()).opened);
      await saved.settled();
      // Results that were released are on hold again when the file is opened, and only what was entered is the same.
      if (released) same('saved and opened again', entered(plain(saved).cells), entered(plain(p).cells)); else alike('saved and opened again', plain(saved), plain(p));
      if (kind === 'held') same('on hold in the file', holds(saved, 'held'), holds(p, 'held', 'released'));
      else {
        const [a, b] = [saved, p].map(q => ({contests: q.contests(), state: q.state()}));
        assert.deepEqual(winnersBeside(a, b), winnersBeside(b, a), 'saved and opened again: the arrays that have the cells');
      }
    }
    // Recovery starts from the file, so what was on hold in it is on hold again.
    if (p.steps?.length && settled % 6 === 2) {
      const recovered = page(await opened(), undefined, p.steps);
      await recovered.settled();
      if (recovered.calc.problem) throw Error('recovered: ' + recovered.calc.problem);
      if (released) same('recovered', entered(look(recovered).cells), entered(now.cells)); else alike('recovered', {...look(recovered), held: {}}, {...now, held: {}});
    }
    if (p.w.sheets.some(({store}) => store.engineRetired && store.formulaRegions.some(a => a.lastColumn > a.firstColumn || a.lastRow > a.firstRow))) throw Error('an array has the range of the file again');
    settled++;
  }
}
const fails = async walk => { try { await walked(walk); return null; } catch (e) { return e; } };
async function walk(seed, options) {
  const plan = planned(seed, options);
  let failure = await fails(plan);
  if (!failure) return;
  if (process.env.SHORTEN) for (let size = plan.steps.length >> 1; size >= 1; size = size > 1 ? size >> 1 : 0) for (let i = 0; i < plan.steps.length;) {
    const steps = plan.steps.toSpliced(i, size), again = steps.length ? await fails({kind: plan.kind, steps}) : null;
    if (again) { plan.steps = steps; failure = again; } else i += size;
  }
  failure.message = `walk ${seed} (${plan.kind}), ${failure.message}\nafter\n  ${plan.steps.map(({what, at, text, wait}) => `${what} ${at} ${text === undefined ? '' : JSON.stringify(text)}${wait ? '' : ' (at once)'}`).join('\n  ')}`;
  throw failure;
}
test('random edits, Undo and Redo: the worksheet, its recovery and its file always agree', async () => {
  for (let seed = FIRST; seed < FIRST + WALKS; seed++) await walk(seed);
});
test('random edits of a workbook that came with results on hold: each stays with its formula, in the file too', async () => {
  await walk(87023, {held: true});     // a ring that comes to rest in two ways
  for (let seed = FIRST; seed < FIRST + WALKS; seed++) await walk(seed, {held: true});
});
