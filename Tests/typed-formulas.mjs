// typed-formulas.mjs DRIVER [ENGINE] : formulas typed in every kind of worksheet without saving it first. The page's own model
// (Grid) with the app's formula engine, reader and writer, through the workbook driver: a new workbook, one from a text file, a
// values-only copy of an older file, and Excel workbooks; before and after rows, columns and worksheets change, with Undo and Redo;
// then saved, and what the file holds is read back.
import {spawn} from 'node:child_process';
import {mkdtempSync, rmSync, writeFileSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import assert from 'node:assert/strict';
import test, {after} from 'node:test';
import {WorkbookStore} from '../Grid/workbook.mjs';
import {FormulaSession} from '../Grid/formula-session.mjs';
import {EngineCalculation} from '../Grid/engine-calculation.mjs';
import {checkColumnData, columnValues} from '../Grid/analysis-source.mjs';
import {worksheetPrintHTML} from '../Grid/printing.mjs';
import {csvWorkbook} from '../Grid/csv.mjs';
import {canSaveTabularDocument} from '../Grid/graphical-book.mjs';
import {encodeSnapshot} from '../Grid/snapshot.mjs';
import {worksheetAction} from '../Grid/worksheet-actions.mjs';
import {planWriteBack} from '../Grid/write-back.mjs';

const [driverPath, engine = 'StatsDirect.app/Contents/Frameworks/StatsDirectEngine.dylib'] = process.argv.slice(2);
const work = mkdtempSync(join(tmpdir(), 'typed-formulas-'));
const driver = spawn(driverPath, [engine], {stdio: ['pipe', 'pipe', 'inherit']});
const waiting = [];
let buffered = '', files = 0;
driver.stdout.setEncoding('utf8');
driver.stdout.on('data', chunk => {
  buffered += chunk;
  for (let at; (at = buffered.indexOf('\n')) >= 0;) { waiting.shift()?.(buffered.slice(0, at)); buffered = buffered.slice(at + 1); }
});
const line = text => new Promise(resolve => { waiting.push(resolve); driver.stdin.write(text + '\n'); });
const host = async request => {
  const reply = JSON.parse(await line(JSON.stringify(request)));
  if (reply.error) throw Error(reply.error);
  return reply;
};
after(() => { driver.stdin.end(); rmSync(work, {recursive: true, force: true}); });

const none = {length: 0, toArray: () => []};
const block = (x, y, width = 1, height = 1) => ({current: {cell: [x, y], range: {x, y, width, height}, rangeStack: []}, columns: none, rows: none});
const at = row => block(0, row);

// The page as main.tsx sets it up, and the app's side of its channel (FormulaHost.swift) and of a save (ExcelHost.swift).
// The settings go with a workbook as Sources/WorksheetRegion.swift gives them: text in a cell is read by them.
const months = 'january february march april may june july august september october november december jan feb mar apr may jun jul aug sep oct nov dec'.split(' ');
const UK = {order: 'dmy', monthFirst: false, separator: '/', decimalSeparator: '.', groupingSeparator: ',', currency: '£', currencyBehind: false, months};
const US = {...UK, order: 'mdy', monthFirst: true, currency: '$'}, Germany = {...UK, separator: '.', decimalSeparator: ',', groupingSeparator: '.', currency: '€', currencyBehind: true};
function page(data, region = UK) {
  const w = new WorkbookStore(), log = [];
  let session = null;
  const link = w.session = new FormulaSession(w, async text => {
    if (self.broken || !(session ?? data?.id)) throw Error('The formula session is not available.');
    return {reply: await line('formula ' + (session ?? data.id) + ' ' + text), hostMs: 0};
  }, entry => log.push(entry));
  link.open = async values => {
    const snapshot = join(work, ++files + '.scol'), id = 'session-' + files;
    writeFileSync(snapshot, encodeSnapshot(values));
    if (session) await line(JSON.stringify({action: 'close', id: session}));
    session = id;
    return (await host({action: 'session', id, snapshot, region})).formulaSession;
  };
  w.enableFormulaAuthoring();
  const calc = w.calculator = new EngineCalculation(w, () => {}, link);
  calc.load({});
  if (data) w.load(data);
  const settled = async () => { for (let i = 0; i < 6; i++) { await link.queue; await new Promise(r => setImmediate(r)); } };
  const act = async change => { const made = change(); w.changed(); await settled(); return made; };
  const cell = (address, sheet = 0) => {
    const [, letters, row] = /^([A-Z]+)(\d+)$/.exec(address);
    return [w.sheets[sheet].store, [...letters].reduce((n, x) => n * 26 + x.charCodeAt(0) - 64, 0) - 1, row - 1];
  };
  const self = {
    w, link, calc, log, settled, act,
    type: (address, text, sheet) => act(() => { const [store, c, r] = cell(address, sheet); return store.type([[c, r, text]]); }),
    get: (address, sheet) => { const [store, c, r] = cell(address, sheet); return store.formulasStale && store.readOnly(c, r) ? '(waiting)' : store.get(c, r); },
    formula: (address, sheet) => { const [store, c, r] = cell(address, sheet); return store.formulaNow(c, r); },
    run: (command, x, y, width, height, options = {}, sheet = 0) => act(() => worksheetAction(w, sheet, block(x, y, width, height), command, options)),
    undo: () => act(() => assert.notEqual(w.undo(), -1, 'nothing to undo')),
    redo: () => act(() => assert.notEqual(w.redo(), -1, 'nothing to redo')),
    values: (column, first, last, sheet = 0) => columnValues(w, sheet, {columns: [column], first, last}),
    // Saved as excelSnapshot sends it (main.tsx), and opened again.
    async save(name = ++files + '.xlsx') {
      await w.formulasSettled();
      const path = join(work, name), snapshot = join(work, ++files + '.scol'), {sheets} = w.exportColumns(), worksheetEdits = w.worksheetEdits(), holds = calc.holdsForSave();
      writeFileSync(snapshot, encodeSnapshot(sheets));
      const saved = await host({action: 'save', path, snapshot, ...(data?.id && !data.dataCopy ? {id: data.id} : {}), ...(worksheetEdits ? {worksheetEdits} : {}), ...(holds ? {holds} : {}),
        inserts: sheets.filter(s => s.inserts?.length).map(({name, inserts}) => ({name, inserts}))});
      return {...saved, path, opened: await host({action: 'open', path, region})};
    },
  };
  return self;
}
// A workbook of these worksheets, {name, cells: {A1: value}}, as a text file or an R file gives it; `=` begins a formula.
const cellsOf = cells => Object.entries(cells).map(([address, value]) => {
  const [, letters, row] = /^([A-Z]+)(\d+)$/.exec(address), formula = typeof value === 'string' && value.startsWith('=') ? value : undefined;
  return {col: [...letters].reduce((n, x) => n * 26 + x.charCodeAt(0) - 64, 0) - 1, row: row - 1, text: formula ? '' : String(value), kind: formula ? 'blank' : typeof value === 'number' ? 'number' : 'text', ...(formula ? {formula} : {})};
});
const loose = (name, sheets, more = {}) => ({name, formulaCount: 0, sheets: sheets.map(s => ({name: s.name, rows: 20, columns: 8, headerRow: false, ...s.more, cells: cellsOf(s.cells)})), ...more});
// An Excel workbook with these worksheets, opened.
async function excel(sheets) {
  const path = join(work, ++files + '.xlsx');
  await host({action: 'save', path, sheets: sheets.map(({name, cells}) => ({name, cells: cellsOf(cells)}))});
  return page(await host({action: 'open', path, region: UK}));
}
// What a file holds, as the reader gives it: the formulas by their cells.
const fileFormulas = opened => Object.fromEntries(opened.sheets.flatMap((s, i) => s.cells.filter(x => x.formula).map(x => [(i ? s.name + '!' : '') + String.fromCharCode(65 + x.col) + (x.row + 1), x.formula])));

test('a new workbook: a formula is worked out as it is typed, follows its cells, serves an analysis and is saved', async () => {
  const p = page();
  await p.type('A1', '2'); await p.type('B1', '3');
  assert.equal(p.link.active, false, 'no session before the first formula');
  await p.type('C1', '=A1+B1');
  assert.equal(p.get('C1'), '5', JSON.stringify(p.calc.state));
  assert.equal(p.calc.state.status, 'ready');
  await p.type('A1', '10');
  assert.equal(p.get('C1'), '13');
  await p.type('C2', '=C1*2');
  assert.deepEqual(p.values(2, 1, 2).columns[0].values, ['13', '26'], 'an analysis takes the results');
  assert.equal(p.values(2, 1, 2).uncached, 0);
  const {opened, uncachedFormulas} = await p.save();
  assert.deepEqual(fileFormulas(opened), {C1: 'A1+B1', C2: 'C1*2'});
  assert.equal(uncachedFormulas, 2);
  await p.undo(); await p.undo();
  assert.equal(p.get('C1'), '5');
  await p.undo();
  assert.equal(p.formula('C1'), '');
  await p.redo();
  assert.equal(p.get('C1'), '5');
});

test('a typed formula goes with Delete, a value typed or pasted over it and a cut, and comes back with Undo', async () => {
  const p = page();
  await p.type('A1', '2'); await p.type('C1', '=A1*2'); await p.type('D1', '=C1+1');
  assert.equal(p.get('D1'), '5');
  const ways = {
    'Delete': [() => p.act(() => p.w.sheets[0].store.clear([[2, 0, '']])), '', '1'],
    'Clear Selection': [() => p.run('clearSelection', 2, 0), '', '1'],
    'a number typed over it': [() => p.type('C1', '7'), '7', '8'],
    'the number that it showed': [() => p.type('C1', '4'), '4', '5'],
    'a text typed over it': [() => p.type('C1', 'none'), 'none', '#VALUE!'],
    'a paste': [() => p.act(() => p.w.sheets[0].store.paste(2, 0, '9')), '9', '10'],
  };
  for (const [what, [act, shown, below]] of Object.entries(ways)) {
    await act();
    assert.deepEqual([p.get('C1'), p.formula('C1'), p.get('D1')], [shown, '', below], what);
    await p.undo();
    assert.deepEqual([p.get('C1'), p.formula('C1'), p.get('D1')], ['4', 'A1*2', '5'], what + ', undone');
    await p.redo();
    assert.deepEqual([p.get('C1'), p.formula('C1'), p.get('D1')], [shown, '', below], what + ', made again');
    await p.undo();
  }
  // The array that fills cells goes as a whole; a cell that it fills cannot be changed alone.
  await p.type('F1', '=SEQUENCE(3)*A1');
  assert.deepEqual(['F1', 'F2', 'F3'].map(x => p.get(x)), ['2', '4', '6']);
  await assert.rejects(p.type('F2', '1'), /Edit F1 to change this array/);
  await p.act(() => p.w.sheets[0].store.clear([[5, 0, ''], [5, 1, ''], [5, 2, '']]));
  assert.deepEqual(['F1', 'F2', 'F3'].map(x => p.get(x)), ['', '', '']);
  await p.undo();
  assert.deepEqual(['F1', 'F2', 'F3'].map(x => p.get(x)), ['2', '4', '6']);
  await p.type('F1', '5');
  assert.deepEqual(['F1', 'F2', 'F3'].map(x => p.get(x)), ['5', '', '']);
  const {opened} = await p.save();
  assert.deepEqual(fileFormulas(opened), {C1: 'A1*2', D1: 'C1+1'});
  assert.equal(opened.sheets[0].cells.find(x => x.col === 5 && x.row === 0).text, '5');
});

test("a workbook's own formulas can be cleared and typed over, also many at once, and what the file then holds is what the page shows", async () => {
  const p = await excel([{name: 'Data', cells: {A1: 1, A2: 2, A3: 3, B1: '=A1*10', B2: '=A2*10', B3: '=A3*10', C1: '=SUM(B1:B3)', D1: '=C1&"."'}}]);
  await p.settled();
  const store = p.w.sheets[0].store, whole = ['B1 =A1*10 10', 'B2 =A2*10 20', 'B3 =A3*10 30', 'C1 =SUM(B1:B3) 60', 'D1 =C1&"." 60.'].map(x => 'Data!' + x);
  assert.deepEqual(reading(p), whole);
  await p.act(() => store.clear([[1, 0, ''], [1, 1, ''], [2, 5, '']]));
  await p.type('B2', '7');
  assert.deepEqual(reading(p), ['Data!B3 =A3*10 30', 'Data!C1 =SUM(B1:B3) 37', 'Data!D1 =C1&"." 37.']);
  await p.run('insertRow', 0, 0);
  const now = ['Data!B4 =A4*10 30', 'Data!C2 =SUM(B2:B4) 37', 'Data!D2 =C2&"." 37.'];
  assert.deepEqual(reading(p), now);
  let again = page((await p.save()).opened);
  await again.settled();
  assert.deepEqual(reading(again), now);
  assert.deepEqual(['B2', 'B3', 'B4'].map(x => again.get(x)), ['', '7', '30']);
  for (let i = 0; i < 3; i++) await p.undo();
  assert.deepEqual(reading(p), whole, 'all back');
  again = page((await p.save()).opened);
  await again.settled();
  assert.deepEqual(reading(again), whole);
  // A fill and a paste over formulas; results of an analysis are not written over them.
  await p.run('fillDown', 0, 1, 2, 1).catch(e => assert.match(e.message, /Fill copies values, not formulas/));
  await p.act(() => store.paste(1, 0, '5\n6'));
  assert.deepEqual(['B1', 'B2', 'C1'].map(x => p.get(x)), ['5', '6', '41']);
  assert.throws(() => store.apply([[1, 2, '9']]), {message: 'Cell B3 holds a formula. Clear the cell first.'});
});

test('what cannot be used in an analysis is refused by its cell, with the reason', async () => {
  const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 1, A2: 0}}]));
  const refused = async (text, reason) => {
    await p.type('C1', text);
    assert.throws(() => checkColumnData(p.values(2, 1, 1)), {message: reason}, text);
  };
  await refused('=TODAY()', 'Cell C1 is for viewing only (≈). Its formula, or a cell that it reads, uses a function whose results StatsDirect does not use in analyses.');
  assert.match(worksheetPrintHTML(p.w.sheets[0].store), /<td>≈ \d{5}<\/td>/, 'it can be printed, with its mark');
  assert.throws(() => p.w.sheets[0].store.csvFile(), /^Error: Cell C1 is for viewing only/);
  await refused('=A1/A2', 'Cell C1 shows the error #DIV/0!. Correct its formula or the cells that it reads.');
  await refused('=C1+1', 'Cell C1 holds a formula that reads its own result. Correct the formula.');
  await p.type('C2', '1');
  await refused('=SEQUENCE(2)', 'Cell C1 holds an array formula that has no room for its results. Clear the cells in its way.');
  await p.type('C1', '=A1*3');
  assert.doesNotThrow(() => checkColumnData(p.values(2, 1, 1)));
});

// Every formula of a page as it reads now, with its result: 'Sheet 1!C1 =SUM(A1:A3) 6'.
const reading = p => p.w.sheets.flatMap(({name, store}) => store.cols.flatMap((col, c) => [...col?.formula.keys() ?? []].map(r =>
  `${name}!${String.fromCharCode(65 + c)}${r + 1} =${store.formulaNow(c, r)?.replaceAll('_xlfn.', '')} ${store.get(c, r)}`))).sort();

test('rows, columns and worksheets change after a formula was typed: it follows, and Undo and Redo bring back each reading', async () => {
  const cells = {A1: 1, A2: 2, A3: 3};
  for (const [kind, p, more] of [['a new workbook', page(loose('Untitled', [{name: 'Sheet 1', cells}, {name: 'Other', cells: {A1: 10}}])), {}],
    ['an Excel workbook', await excel([{name: 'Sheet 1', cells: {...cells, G1: '=A3*100'}}, {name: 'Other', cells: {A1: 10}}]), {file: true}]]) {
    await p.type('C1', '=SUM(A1:A3)'); await p.type('D1', '=Other!A1+C1'); await p.type('E2', '=SEQUENCE(2)*A2');
    const steps = [
      ['a row above', () => p.run('insertRow', 0, 0), ['C2 =SUM(A2:A4) 6', 'D2 =Other!A1+C2 16', 'E3 =SEQUENCE(2)*A3 2'], 'G2 =A4*100 300'],
      ['a row inside the range', () => p.run('insertRow', 0, 2), ['C2 =SUM(A2:A5) 6', 'D2 =Other!A1+C2 16', 'E4 =SEQUENCE(2)*A4 2'], 'G2 =A5*100 300'],
      ['a column before', () => p.run('insertColumn', 0, 0), ['D2 =SUM(B2:B5) 6', 'E2 =Other!A1+D2 16', 'F4 =SEQUENCE(2)*B4 2'], 'H2 =B5*100 300'],
      ['a row deleted', () => p.run('deleteRow', 0, 2), ['D2 =SUM(B2:B4) 6', 'E2 =Other!A1+D2 16', 'F3 =SEQUENCE(2)*B3 2'], 'H2 =B4*100 300'],
      ['a formula typed after these', () => p.type('G1', '=COUNT(B1:B9)+Other!A1'), ['D2 =SUM(B2:B4) 6', 'E2 =Other!A1+D2 16', 'F3 =SEQUENCE(2)*B3 2', 'G1 =COUNT(B1:B9)+Other!A1 13'], 'H2 =B4*100 300'],
      ['a worksheet renamed', () => p.run('renameSheet', 0, 0, 1, 1, {name: 'Two words'}, 1),
        ['D2 =SUM(B2:B4) 6', "E2 ='Two words'!A1+D2 16", 'F3 =SEQUENCE(2)*B3 2', "G1 =COUNT(B1:B9)+'Two words'!A1 13"], 'H2 =B4*100 300'],
      ['a formula edited after these', () => p.type('D2', '=SUM(B2:B4)*2'),
        ['D2 =SUM(B2:B4)*2 12', "E2 ='Two words'!A1+D2 22", 'F3 =SEQUENCE(2)*B3 2', "G1 =COUNT(B1:B9)+'Two words'!A1 13"], 'H2 =B4*100 300'],
      ['a worksheet inserted', () => p.run('insertSheet', 0, 0),
        ['D2 =SUM(B2:B4)*2 12', "E2 ='Two words'!A1+D2 22", 'F3 =SEQUENCE(2)*B3 2', "G1 =COUNT(B1:B9)+'Two words'!A1 13"], 'H2 =B4*100 300'],
    ];
    const states = [reading(p)];
    for (const [what, act, formulas, file] of steps) {
      await act();
      states.push([...formulas, ...more.file ? [file] : []].map(x => 'Sheet 1!' + x).sort());
      assert.deepEqual(reading(p), states.at(-1), kind + ', ' + what);
    }
    // Back and forth one by one, and then all at once without waiting for an answer.
    const count = steps.length;
    for (let i = count; i-- > 0;) { await p.undo(); assert.deepEqual(reading(p), states[i], `${kind}, back to ${i}`); }
    for (let i = 1; i <= count; i++) { await p.redo(); assert.deepEqual(reading(p), states[i], `${kind}, again to ${i}`); }
    for (let i = count; i-- > 0;) { p.w.undo(); p.w.changed(); }
    await p.settled(); assert.deepEqual(reading(p), states[0], kind + ', all back at once');
    for (let i = 0; i < count; i++) { p.w.redo(); p.w.changed(); }
    await p.settled(); assert.deepEqual(reading(p), states[count], kind + ', all again at once');
    for (const deleted of [false, true]) {
      if (deleted) await p.run('deleteSheet', 0, 0, 1, 1, {confirmed: true}, 2);
      const now = reading(p);
      if (deleted) assert.ok(now.includes('Sheet 1!E2 =#REF!A1+D2 #REF!'), 'what named the deleted worksheet: ' + now);
      const again = page((await p.save()).opened);
      await again.settled();
      assert.deepEqual(reading(again), now, kind + ', saved and opened again');
      assert.equal(again.calc.state.held, undefined);
    }
  }
});

test('rows and columns go through the cells that an array fills, with the row of its formula too, and back', async () => {
  const cells = {A1: 1, A2: 2, A3: 3, A4: 4, B1: 10, B2: 20, B3: 30, B4: 40, H12: 'end'};
  for (const [kind, p] of [['a new workbook', page(loose('Untitled', [{name: 'Sheet 1', cells}]))], ['an Excel workbook', await excel([{name: 'Sheet 1', cells}])]]) {
    await p.type('C1', '=A1:A4+B1:B4'); await p.type('D1', '=SUM(C1:C4)'); await p.type('E8', '=SEQUENCE(2,3)');
    const shown = () => [...reading(p), ['C1', 'C2', 'C3', 'C4', 'C5', 'C6'].map(x => p.get(x)).join(' ').trim()], states = [shown()];
    assert.deepEqual(states[0], ['Sheet 1!C1 =A1:A4+B1:B4 11', 'Sheet 1!D1 =SUM(C1:C4) 110', 'Sheet 1!E8 =SEQUENCE(2,3) 1', '11 22 33 44'], kind);
    const steps = [
      ['a row in the middle', () => p.run('insertRow', 0, 2), ['C1 =A1:A5+B1:B5 11', 'D1 =SUM(C1:C5) 110', 'E9 =SEQUENCE(2,3) 1'], '11 22 0 33 44'],
      ['a value in that row', () => p.type('A3', '100'), ['C1 =A1:A5+B1:B5 11', 'D1 =SUM(C1:C5) 210', 'E9 =SEQUENCE(2,3) 1'], '11 22 100 33 44'],
      ['two rows deleted', () => p.run('deleteRow', 0, 3, 1, 2), ['C1 =A1:A3+B1:B3 11', 'D1 =SUM(C1:C3) 133', 'E7 =SEQUENCE(2,3) 1'], '11 22 100'],
      ['a column through the second array', () => p.run('insertColumn', 5, 0), ['C1 =A1:A3+B1:B3 11', 'D1 =SUM(C1:C3) 133', 'E7 =SEQUENCE(2,3) 1'], '11 22 100'],
      ['the row of the first formula deleted', () => p.run('deleteRow', 0, 0), ['E6 =SEQUENCE(2,3) 1'], ''],
    ];
    for (const [what, act, formulas, column] of steps) {
      await act();
      assert.equal(p.calc.state.status, 'ready', `${kind}, ${what}: ${p.calc.state.message}`);
      assert.deepEqual(shown(), [...formulas.map(x => 'Sheet 1!' + x), column], kind + ', ' + what);
      assert.deepEqual(['F', 'G', 'H'].map(x => p.get(x + formulas.at(-1).slice(1, 2))), ['2', '3', ''], `${kind}, ${what}: the second array`);
      states.push(shown());
    }
    for (let i = steps.length; i-- > 0;) { await p.undo(); assert.deepEqual(shown(), states[i], `${kind}, back to ${i}`); }
    for (let i = 1; i <= steps.length; i++) { await p.redo(); assert.deepEqual(shown(), states[i], `${kind}, again to ${i}`); }
    for (let i = steps.length; i-- > 3;) await p.undo();
    const again = page((await p.save()).opened);
    await again.settled();
    assert.deepEqual(reading(again), reading(p), kind + ', saved and opened again');
  }
});

test('an analysis writes its results into columns of their own beside typed formulas: these follow, and so does the file', async () => {
  for (const p of [page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 1, A2: 2, A3: 3}}])), await excel([{name: 'Sheet 1', cells: {A1: 1, A2: 2, A3: 3, F1: '=A1*5'}}])]) {
    await p.type('B1', '=A1:A3*2'); await p.type('D1', '=SUM(B1:B3)');
    const store = p.w.sheets[0].store, before = reading(p);
    const frames = [{columns: 1, cells: ['fitted', '1.5', '2.5', '3.5'].map((text, row) => ({col: 0, row, text, kind: row ? 'number' : 'text'})), lengths: [3], missingIndicator: '', placement: 'AfterSelection'}];
    const plan = planWriteBack(store, frames, 'AfterSelection', {firstRow: 1, lastRow: 3, columns: [0]}, {backed: p.w.backed});
    assert.deepEqual(plan.inserts, [{col: 1, count: 1}]);
    await p.act(() => store.apply(plan.edits, Math.max(store.rows, plan.rows), Math.max(store.columns.length, plan.cols), plan.inserts));
    const now = [...before.some(x => x.includes('F1')) ? ['G1 =A1*5 5'] : [], 'C1 =A1:A3*2 2', 'E1 =SUM(C1:C3) 12'].map(x => 'Sheet 1!' + x).sort();
    assert.deepEqual(reading(p), now);
    assert.deepEqual(['B1', 'B2', 'B3', 'C3'].map(x => p.get(x)), ['1.5', '2.5', '3.5', '6']);
    const again = page((await p.save()).opened);
    await again.settled();
    assert.deepEqual(reading(again), now);
    assert.deepEqual(['A3', 'B3', 'C3'].map(x => again.get(x)), ['3', '3.5', '6']);
    await p.undo();
    assert.deepEqual(reading(p), before);
  }
});

test('a text file, typed dates, hidden rows and a values-only copy: formulas read what the worksheet shows', async () => {
  const p = page(csvWorkbook('group,score,visit\na,4,\nb,6,\na,,\n', 'visits.csv'));
  await p.act(() => p.w.sheets[0].store.apply([], 100, 9));
  await p.type('C2', '2026-12-01'); await p.type('C3', '2026-12-08');
  await p.type('E1', '=AVERAGE(B2:B4)'); await p.type('E2', '=COUNTIF(A2:A4,"a")'); await p.type('E3', '=C3-C2'); await p.type('E4', '=C2+1');
  await p.type('F1', '=SUBTOTAL(109,B2:B4)'); await p.type('G2', '=B2:B4*2');
  const now = ['E1 =AVERAGE(B2:B4) 5', 'E2 =COUNTIF(A2:A4,"a") 2', 'E3 =C3-C2 7', 'E4 =C2+1 46358', 'F1 =SUBTOTAL(109,B2:B4) 10', 'G2 =B2:B4*2 8'].map(x => 'visits!' + x);
  assert.deepEqual(reading(p), now);
  assert.deepEqual(['G2', 'G3', 'G4'].map(x => p.get(x)), ['8', '12', '0'], 'the array fills its cells');
  assert.equal(canSaveTabularDocument(p.w, 'csv'), false, 'a text file cannot hold the formulas');
  await p.run('hideRows', 0, 2);
  assert.equal(p.get('F1'), '4', 'without the hidden row');
  await p.undo();
  assert.deepEqual(reading(p), now);
  const again = page((await p.save()).opened);
  await again.settled();
  assert.deepEqual(reading(again), now.map(x => x.replace('visits!', again.w.sheets[0].name + '!')));
  // A text file's dates are text. A formula reads them as Excel does in the region, and what is no number there is an error of its
  // own cell. A date without its year is another day next year: such a formula is not calculated.
  const study = region => page(csvWorkbook('born,seen,crp\n1979-12-25,2026-02-04,<0.1\n29/02/1960,2026-02-04 10:30,12\n1 Jan 1980,"Dec 29, 2026",3 mg\n25.12.1979,5/6,"1,234"\n', 'study.csv'), region);
  for (const [region, born, seen, crp] of [[UK, ['29214', '21975', '29221', '#VALUE!'], ['46057', '46057.4375', '#VALUE!'], '1234'],
    [US, ['29214', '#VALUE!', '29221', '#VALUE!'], ['46057', '46057.4375', '46385'], '1234'], [Germany, ['29214', '21975', '29221', '29214'], ['46057', '46057.4375', '#VALUE!'], '1.234']]) {
    const s = study(region);
    await s.act(() => s.w.sheets[0].store.apply([], 100, 9));
    await s.type('D2', '=A2:A5*1'); await s.type('E2', '=B2:B4+0'); await s.type('F2', '=C2:C5*1'); await s.type('G2', '=B5+0'); await s.type('H2', '=COUNTIF(A2:A5,"25/12/1979")');
    assert.deepEqual(['D2', 'D3', 'D4', 'D5'].map(x => s.get(x)), born, region.order + region.currency);
    assert.deepEqual(['E2', 'E3', 'E4'].map(x => s.get(x)), seen, region.order + region.currency);
    assert.deepEqual(['F2', 'F3', 'F4', 'F5', 'G2'].map(x => s.get(x)), ['#VALUE!', '12', '#VALUE!', crp, '#UNSUPPORTED!'], region.order + region.currency);
    assert.equal(s.get('H2'), region === UK ? '1' : region === US ? '0' : '2');
    assert.match(s.w.sheets[0].store.whyUnusable(6, 1), /^Cell G2 holds a formula that StatsDirect does not calculate\. It may read a date without its year/);
    assert.deepEqual(s.values(3, 2, 2).columns[0].values, ['29214'], 'an analysis takes the result');
  }
  // An older Excel file is opened as a copy of its values.
  const copy = page({...loose('Old.xls', [{name: 'Data', cells: {A1: 1, A2: 2}}]), dataCopy: true, id: 'old'});
  await copy.type('B1', '=SUM(A1:A2)');
  assert.equal(copy.get('B1'), '3');
});

test('refused, and nothing is lost: part of a row, results on hold, a formula that cannot be entered', async () => {
  const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 1, A2: 2, A3: 3, B3: 5}}]));
  await p.run('insertCells', 1, 0, 1, 1, {direction: 'down'}); // before a formula is typed, single cells can be shifted
  await p.type('C1', '=SUM(B1:B9)');
  const before = [reading(p), p.w.revision];
  await assert.rejects(p.run('insertCells', 0, 0, 1, 1, {direction: 'down'}), /single cells cannot be shifted until the workbook is saved and opened again/);
  await assert.rejects(p.type('D1', '=SUM('), /./);
  await assert.rejects(p.type('D1', '=NOSUCH(A1)'), /./);
  assert.deepEqual([reading(p), p.w.revision], before);
  const again = page((await p.save()).opened);
  await again.settled();
  await again.run('insertCells', 1, 0, 1, 1, {direction: 'down'});
  assert.match(again.calc.state.message, /^Formula results are on hold\. /);
  assert.equal((await again.save()).opened.sheets[0].cells.find(x => x.formula).formula, 'SUM(B2:B10)', 'the file still follows the move');
});

test('saved at once after a change, and an engine that stops while the formulas are being read again', async () => {
  const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 1, A2: 2}}]));
  await p.type('C1', '=SUM(A1:A2)');
  worksheetAction(p.w, 0, at(1), 'insertRow', {}); p.w.changed();
  assert.deepEqual(fileFormulas((await p.save()).opened), {C1: 'SUM(A1:A3)'}, 'a save waits for the formulas');
  p.broken = true;
  await p.act(() => worksheetAction(p.w, 0, at(0), 'insertRow', {}));
  assert.match(p.calc.state.message, /^Formula results are on hold\. /);
  await assert.rejects(p.save(), {message: 'The formulas typed here could not follow the last change of rows, columns or worksheets. Undo that change, then save.'});
  p.broken = false;
  await p.undo();
  assert.deepEqual(reading(p), ['Sheet 1!C1 =SUM(A1:A3) 3'], 'a new session after the Undo');
  assert.deepEqual(fileFormulas((await p.save()).opened), {C1: 'SUM(A1:A3)'});
});
