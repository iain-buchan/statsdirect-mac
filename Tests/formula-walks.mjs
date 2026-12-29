// formula-walks.mjs DRIVER [ENGINE] : random edits of workbooks with formulas, with what the walks of formula-history.mjs leave out: worksheets
// that read one another and are renamed, added, deleted and locked, sorting, filling, Replace, the filter, hidden rows and columns, number formats,
// comments, cleared blocks, texts, dates and times.
// After each step the worksheets show what they showed at that point before. Now and then they are compared with a new workbook of the same
// contents, with the workbook as a recovery makes it, and with the saved file. WALK: the first seed, WALKS: how many, STEPS: the steps of
// each, SHORTEN=1: a walk that fails is reported by the fewest steps that fail.
import assert from 'node:assert/strict';
import test from 'node:test';
import {page, loose, excelWithResults, block, differences} from './formula-page.mjs';
import {dateSerial, durationDays} from '../Grid/serial.mjs';
import {worksheetAction} from '../Grid/worksheet-actions.mjs';

const {WALK = 1, WALKS = 48, STEPS = 60, SHORTEN} = process.env, HURRY = 0.25, LETTERS = 'ABCDE';
const LINES = ['insertRow', 'deleteRow', 'insertColumn', 'deleteColumn'], ENTRIES = ['value', 'same', 'formula'];
const NAMES = ['Data', 'Other', 'TRUE', "O'Neil", 'Q1', 'Rate 2', 'LOG10', '5a', 'Übung'];
const KINDS = [...ENTRIES, 'clear', 'delete', 'paste', 'undo', 'redo', ...LINES, 'sort', 'replace', 'fillDown', 'fillRight', 'clearSelection', 'hideRows', 'unhideRows', 'hideColumns', 'unhideColumns', 'autoFilter', 'clearFilter',
  'formatCells', 'insertComment', 'deleteComment', 'lockSheet', 'renameSheet', 'insertSheet', 'deleteSheet'];
const FILE = [{name: 'Data', cells: {A1: 2, A2: 3, A3: 1, A4: 4, B1: ['A1*3', 6], B2: ['SUM(A1:A3)', 6], C1: ['Other!B1+1', 3], C4: ['_xlfn.SEQUENCE(A2)', 1, 'C4:C6'], C5: 2, C6: 3, D2: ['A4*2', 8]}},
  {name: 'Other', cells: {A1: 5, A2: 1, B1: ['Data!A1', 2], B3: ['SUM(Data!A1:A4)', 10], D1: 'text'}}];
const NEW = () => loose('Untitled', [{name: 'Data', cells: {A1: 2, A2: 3, A3: 1, B1: 'text'}}, {name: 'Other', cells: {A1: 5, A2: 1}}]);

const random = seed => () => { seed = seed + 0x6D2B79F5 | 0; let t = Math.imul(seed ^ seed >>> 15, 1 | seed); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };
function planned(seed) {
  const next = random(seed), up = n => Math.floor(next() * n), pick = list => list[up(list.length)];
  const cell = () => pick(LETTERS) + (1 + up(6)), range = () => cell() + ':' + cell(), number = () => String(up(9));
  const value = () => next() < 0.8 ? number() : pick(['abc', '5 Jan 2026', '14:30', '26:15:00', '12%', 'TRUE', '-3.5', '1e3', "'007"]);
  // {0}, {1} and {2} stand for the name that a worksheet has when the formula is typed.
  const there = () => next() < 0.45 ? `{${up(3)}}!` : '';
  const formulas = [() => `=${there()}${cell()}*3`, () => `=${there()}${cell()}+1`, () => `=SUM(${there()}${range()})`, () => `=SEQUENCE(${1 + up(3)})`, () => `=SEQUENCE(${there()}${cell()})`, () => `=${there()}${range()}*2`, () => '=1+1',
    () => `=IF(RAND()>=0,${cell()},0)`, () => `=SUMIFS(${there()}${pick(LETTERS)}1:${pick(LETTERS)}6,A1:A6,">1")`, () => `=COUNT(${there()}${range()})&"n"`, () => `=SUBTOTAL(${pick([9, 109])},${there()}${range()})`, () => `=AGGREGATE(9,5,${there()}${range()})`,
    () => `=IFS(${cell()}>2,${cell()},TRUE,0)`, () => `=COUNTA(${there()}${range()})`, () => `=SORT(${there()}${range()})`, () => `=LOG10(${there()}${cell()}+1)`];
  const often = ['value', 'value', 'formula', 'formula', 'formula', 'undo', 'undo', 'undo', 'redo', 'sort', 'renameSheet'], kind = pick(['new', 'file']), steps = [];
  // Two arrays that want the same cells, entered in either order, and formulas that read one of those cells.
  const contest = () => {
    const sheet = up(3), c = up(3), r = 1 + up(3), [first, second] = pick([['4,1', '1,4'], ['2,2', '2,2']]), size = [5, 5], both = `{${sheet}}!${LETTERS[c + 1]}${r + 1}`;
    const arrays = [[LETTERS[c + 1] + r, first], [LETTERS[c] + (r + 1), second]].map(([at, shape]) => ({what: 'formula', sheet, at, size, text: `=SEQUENCE(${shape},${number()})`}));
    const readers = [`=${both}+1`, `=IFERROR(${both},9)&"n"`].map(text => ({what: 'formula', sheet: up(3), at: cell(), size, text}));
    return [{what: 'clearSelection', sheet, at: LETTERS[c] + r, size}, ...next() < 0.5 ? arrays : arrays.reverse(), ...readers].map(step => ({...step, wait: next() < 0.6}));
  };
  for (let i = 0; i < STEPS; i++) {
    if (next() < 0.03) steps.push(...contest());
    const hurry = next() < HURRY ? 1 + up(4) : 0;
    for (let k = 0; k <= hurry; k++) {
      const what = pick([...KINDS.slice(0, -1), ...often, ...next() < 0.3 ? ['deleteSheet'] : []]);
      const text = what === 'formula' ? pick(formulas)() : what === 'value' ? value() : what === 'paste' ? `${value()}\t${value()}\n${value()}\t${value()}` : undefined;
      steps.push({what, sheet: up(3), at: cell(), text, size: [1 + up(3), 1 + up(4)], key: up(3), down: next() < 0.5, name: pick(NAMES), from: number(), to: value(), mode: pick(['equals', 'contains', 'blank', 'nonblank']), numberFormat: pick(['0.00', '0%', '#,##0']), wait: k === hurry});
    }
  }
  return {kind, steps};
}

// A new workbook with the same contents: every formula as it reads now, entered at once.
async function anew(p) {
  const sheets = p.w.sheets.map(({name, store}) => {
    const cells = [], formulaRegions = [];
    store.forEachCell((col, row, text, kind) => {
      const formula = store.formulaNow(col, row), extra = store.cols[col].extra.get(row);
      if (formula) {
        cells.push({col, row, text: '', kind: 'blank', formula});
        if (store.dynamicAnchor(col, row)) formulaRegions.push({arrayKind: 'dynamic', firstColumn: col, lastColumn: col, firstRow: row, lastRow: row});
      } else if (!store.formulaResult(col, row) && text !== '') cells.push({col, row, text, kind, ...extra ? {extra} : {}});
    });
    return {name, rows: store.rows, columns: store.columns.length, headerRow: false, cells, formulaRegions};
  });
  const fresh = page({name: 'Anew', formulaCount: 0, sheets});
  p.w.sheets.forEach(({store}, i) => { fresh.w.sheets[i].store.formats = new Map(store.formats); });
  if (sheets.some(s => s.cells.some(x => x.formula))) { fresh.link.begin(); fresh.calc.begin(); fresh.link.changed(); }
  await fresh.settled();
  return fresh;
}

// What is one thing in two spellings: a place on a worksheet that is gone (#REF!A1 or Name!#REF! in the page, #REF! once the file has been
// written), a cell read as a range (A1:A1), a range typed from its last corner to its first (B4:A1 is A1:B4 once it has been moved), the 1e3
// that was typed and the 1000 of the file, and 26:15:00 in a cell of h:mm, a day and 2:15.
const inOrder = (a, b) => a.length - b.length || (a < b ? -1 : a > b ? 1 : 0);
function spelled(text) {
  if (text.startsWith('=')) return text.replaceAll('_xlws.', '')
    .replace(/\b([A-Z]+)(\d+):([A-Z]+)(\d+)\b/g, (_, c, r, d, s) => { const [x, y] = [c, d].sort(inOrder), [m, n] = [r, s].sort(inOrder); return `${x}${m}:${y}${n}`; })
    .replace(/\b([A-Z]+\d+):\1\b/g, '$1')
    .replace(/(?:'(?:[^']|'')+'|[^\s'"()+\-*/^&=<>,;{}!%:]+)!#REF!/g, '#REF!').replace(/#REF!\$?[A-Z]*\$?\d*(:\$?[A-Z]*\$?\d*)?/g, '#REF!');
  const [kind, ...rest] = text.split(' '), value = rest.join(' ').trim();
  return kind === 'number' ? 'number ' + Number(value) : kind === 'datetime' ? 'time ' + dateSerial(value) : kind === 'timespan' ? 'time ' + durationDays(value) : text;
}
// Every cell, its result and whether it is for use. Which of two arrays has the cells that both want depends on the order of the edits, as in
// Excel, and so does a ring that runs through such cells: there, and there alone, the two may differ as `differences` says.
const now = p => ({state: p.state(), open: p.orderly(), doubtful: p.doubtful()});
function same(what, actual, expected) {
  const differ = differences(actual.state, expected.state, spelled, id => actual.open(id) || expected.open(id), undefined, [actual.doubtful, expected.doubtful]);
  if (differ.length) throw Error(what + '\n' + differ.slice(0, 40).join('\n'));
}

// As the formula engine and the file writer write a name: in apostrophes where it could be read as something else.
const named = name => /^[A-Z]\w*$/i.test(name) && !/^([A-Z]{1,3}\d+|R\d*(C\d*)?|C\d*|TRUE|FALSE)$/i.test(name) ? name : "'" + name.replaceAll("'", "''") + "'";
async function walked({kind, steps}, made) {
  const opened = () => kind === 'new' ? NEW() : excelWithResults(FILE), p = page(await opened()), w = p.w;
  await p.settled();
  const states = [now(p)];
  let position = 0, settled = 0;
  for (const {what, sheet, at, text, size, key, down, name, from, to, mode, numberFormat, wait} of steps) {
    const i = sheet % w.sheets.length, {store} = w.sheets[i], c = LETTERS.indexOf(at[0]), r = at.slice(1) - 1;
    const run = (options, area = block(c, r, ...size), command = what) => worksheetAction(w, i, area, command, options).changed;
    // A filter over a hidden heading cannot be saved. A date of the page stays a date under another format, until the file is opened again.
    if (what === 'autoFilter' && store.hiddenSpans?.some(x => !x.columns)) continue;
    if (what === 'formatCells' && Array.from({length: size[0] * size[1]}, (_, n) => store.kind(c + n % size[0], r + Math.trunc(n / size[0]))).some(x => /date|time/.test(x))) continue;
    // Locking is no step of Undo. A locked worksheet is unlocked before its next edit.
    if (what === 'lockSheet' || store.locked && what !== 'undo' && what !== 'redo') { run({}, block(c, r), 'lockSheet'); made.add('lockSheet'); p.changed(); }
    let changed = false;
    try {
      changed = what === 'undo' || what === 'redo' ? w[what]() >= 0 : what === 'lockSheet' ? false :
        what === 'autoFilter' ? run({column: key, mode, query: from, header: true}, block(0, 0, 3, 6)) : what === 'clearFilter' ? run({clear: true}, block(c, r), 'autoFilter') :
        what === 'deleteComment' ? run({}, block(...([...store.comments.keys()][0] ?? c + ',' + r).split(',').map(Number))) :
        what === 'clear' ? store.clear([[c, r, ''], [c, r + 1, '']]) : what === 'delete' ? store.type([[c, r, '']]) : what === 'paste' ? store.paste(c, r, text) :
        ENTRIES.includes(what) ? store.type([[c, r, text?.replace(/\{(\d)\}/g, (_, n) => named(w.sheets[n % w.sheets.length].name)) ?? (store.get(c, r) || '0')]]) :
        LINES.includes(what) ? run({}, block(c, r)) : what === 'sort' ? run({keys: [{key, descending: down}], header: false}, block(0, 0, 3, 6)) :
        run(what === 'replace' ? {query: from, replacement: to, all: true} : what === 'renameSheet' ? {name} : what === 'formatCells' ? {format: {numberFormat}} : what === 'insertComment' ? {text: 'A note'} : {confirmed: true});
    } catch (e) {
      // The worksheet refuses a step in a sentence of its own. Anything else is a fault.
      if (!/^Error: [A-Z“‘]/.test(String(e)) || /Cannot|undefined/.test(e.message)) throw e;
    }
    if (changed) {
      if (what === 'undo') position--; else if (what === 'redo') position++;
      else if (what === 'deleteSheet') states.length = position = 0;
      else states.length = ++position;
      made.add(what);
      p.changed();
    }
    if (!wait) continue;
    await p.settled();
    if (p.calc.problem) throw Error(p.calc.problem);
    const here = now(p);
    if (states[position]) same('a step taken back or made again', here, states[position]); else states[position] = here;
    if (settled % 6 === 5) {
      // SUBTOTAL leaves out hidden rows, which the new workbook does not have.
      if (!w.sheets.some(s => s.store.hiddenSpans?.length)) same('a new workbook with the same contents', now(await anew(p)), here);
      const saved = page((await p.save()).opened);
      await saved.settled();
      same('saved and opened again', now(saved), here);
      assert.deepEqual(saved.winners(), p.winners(), 'saved and opened again: the arrays that have the cells');
      // A step that is refused is taken as it comes: what is refused, and why, has to be the same as well.
      assert.deepEqual(saved.refusals(), p.refusals(), 'saved and opened again: what cannot be edited');
    }
    if (p.steps?.length && settled % 6 === 2) {
      const recovered = page(await opened(), undefined, p.steps);
      await recovered.settled();
      if (recovered.calc.problem) throw Error('recovered: ' + recovered.calc.problem);
      same('recovered', now(recovered), here);
      if (recovered.winners().join() === p.winners().join()) assert.deepEqual(recovered.refusals(), p.refusals(), 'recovered: what cannot be edited');
    }
    settled++;
  }
}

test('random edits of worksheets that read one another', async () => {
  const made = new Set(), fails = async (walk, kinds = new Set()) => { try { await walked(walk, kinds); return null; } catch (e) { return e; } }, faults = [];
  for (let seed = Number(WALK); seed < Number(WALK) + Number(WALKS) && faults.length < 3; seed++) {
    const plan = planned(seed), alike = e => e.message.split('\n')[0];
    let fault = await fails(plan, made);
    if (!fault) continue;
    if (SHORTEN) for (let size = plan.steps.length >> 1; size >= 1; size = size > 1 ? size >> 1 : 0) for (let i = 0; i < plan.steps.length;) {
      const steps = plan.steps.toSpliced(i, size), again = steps.length ? await fails({kind: plan.kind, steps}) : null;
      if (again && alike(again) === alike(fault)) { plan.steps = steps; fault = again; } else i += size;
    }
    faults.push(`WALK=${seed} (${plan.kind}): ${/^[a-z]/.test(fault.message) ? fault.message : fault.stack}\nafter\n` + plan.steps.map(({what, sheet, at, text, size, key, down, name, from, to, mode, numberFormat, wait}) => '  ' +
      [what, sheet, at, text && JSON.stringify(text), {sort: key + (down ? ' down' : ' up'), renameSheet: name, replace: `${size} ${from}→${to}`, autoFilter: `${key} ${mode} ${from}`, formatCells: `${size} ${numberFormat}`}[what] ?? (/fill|Selection|Rows|Columns/.test(what) ? size : ''), wait ? '' : '(at once)'].filter(x => x !== '' && x !== undefined).join(' ')).join('\n'));
  }
  assert.equal(faults.join('\n\n'), '');
  if (WALKS >= 24) assert.deepEqual(KINDS.filter(kind => !made.has(kind)), [], 'steps that no walk made');
});
