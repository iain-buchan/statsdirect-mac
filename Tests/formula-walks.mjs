// formula-walks.mjs DRIVER [ENGINE] : random edits of workbooks with formulas, with what the walks of formula-history.mjs leave out: worksheets
// that read one another and are renamed, added, deleted and locked, sorting, filling, Paste Special, Replace, the filter, hidden rows and columns,
// number formats, comments, cleared blocks, texts, dates and times.
// After each step the worksheets show what they showed at that point before. Now and then they are compared with a new workbook of the same
// contents, with the workbook as a recovery makes it, and with the saved file. WALK: the first seed, WALKS: how many, STEPS: the steps of
// each, SHORTEN=1: a walk that fails is reported by the fewest steps that fail.
import assert from 'node:assert/strict';
import test from 'node:test';
import {page, loose, excelWithResults, block, differences, inEither, winnersBeside} from './formula-page.mjs';
import {columnName, KINDS as KIND_NAMES} from '../Grid/store.mjs';
import {worksheetAction} from '../Grid/worksheet-actions.mjs';
import {WorksheetClipboard} from '../Grid/worksheet-clipboard.mjs';
import {worksheetView} from '../Grid/worksheet-view.mjs';

const {WALK = 1, WALKS = 48, STEPS = 60, SHORTEN} = process.env, HURRY = 0.25, LETTERS = 'ABCDE';
const LINES = ['insertRow', 'deleteRow', 'insertColumn', 'deleteColumn'], ENTRIES = ['value', 'same', 'formula'];
// Steps that the recovery can take: any other one ends its record of the worksheet.
const RECORDED = [...ENTRIES, ...ENTRIES, 'clear', 'delete', 'paste', 'undo', 'undo', 'redo', 'sort', 'replace', 'fillDown', 'fillRight', 'clearSelection', 'pasteValues'];
const NAMES = ['Data', 'Other', 'TRUE', "O'Neil", 'Q1', 'Rate 2', 'LOG10', '5a', 'Übung'];
const KINDS = [...ENTRIES, 'clear', 'delete', 'paste', 'undo', 'redo', ...LINES, 'sort', 'replace', 'fillDown', 'fillRight', 'clearSelection', 'hideRows', 'unhideRows', 'hideColumns', 'unhideColumns', 'autoFilter', 'clearFilter',
  'formatCells', 'pasteAll', 'pasteValues', 'pasteFormats', 'insertComment', 'deleteComment', 'lockSheet', 'renameSheet', 'insertSheet', 'deleteSheet'];
const FILE = [{name: 'Data', cells: {A1: 2, A2: 3, A3: 1, A4: 4, B1: ['A1*3', 6], B2: ['SUM(A1:A3)', 6], C1: ['Other!B1+1', 3], C4: ['_xlfn.SEQUENCE(A2)', 1, 'C4:C6'], C5: 2, C6: 3, D2: ['A4*2', 8]}},
  {name: 'Other', cells: {A1: 5, A2: 1, B1: ['Data!A1', 2], B3: ['SUM(Data!A1:A4)', 10], D1: 'text'}}];
// Dates and times with more digits than their texts show, results of formulas among them.
const TIMES = [{name: 'Data', cells: {A1: [undefined, 45000.123456789, undefined, 'yyyy-mm-dd h:mm'], A2: [undefined, 1 / 7, undefined, 'h:mm'], A3: [undefined, 10 / 7, undefined, '[h]:mm'], A4: 44999.987654321, B1: ['A1+A2', 45000.123456789 + 1 / 7, undefined, 'yyyy-mm-dd'],
  B2: ['A2*3', 3 / 7, undefined, 'h:mm'], B3: ['A3-A2', 9 / 7], C2: [undefined, 1 / 3, undefined, 'h:mm'], C3: [undefined, 1 / 3], D1: 'text'}}, {name: 'Other', cells: {A1: [undefined, 1 / 9, undefined, 'h:mm:ss'], B1: ['Data!A1', 45000.123456789, undefined, 'h:mm']}}];
const NEW = () => loose('Untitled', [{name: 'Data', cells: {A1: 2, A2: 3, A3: 1, B1: 'text'}}, {name: 'Other', cells: {A1: 5, A2: 1}}]);

const random = seed => () => { seed = seed + 0x6D2B79F5 | 0; let t = Math.imul(seed ^ seed >>> 15, 1 | seed); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };
function planned(seed) {
  const next = random(seed), up = n => Math.floor(next() * n), pick = list => list[up(list.length)];
  const kind = pick(['new', 'file', 'times']), times = kind === 'times';
  const cell = () => pick(LETTERS) + (1 + up(6)), range = () => cell() + ':' + cell(), number = () => times && next() < 0.5 ? String(pick([45000, 1, 0]) + (1 + up(8)) / 9) : String(up(9));
  const value = () => next() < 0.8 ? number() : pick(['abc', '5 Jan 2026', '14:30', '26:15:00', '12%', 'TRUE', '-3.5', '1e3', "'007", '45000.123456789', '0.0123456789']);
  // {0}, {1} and {2} stand for the name that a worksheet has when the formula is typed.
  const there = () => next() < 0.45 ? `{${up(3)}}!` : '';
  const formulas = [() => `=${there()}${cell()}*3`, () => `=${there()}${cell()}+1`, () => `=SUM(${there()}${range()})`, () => `=SEQUENCE(${1 + up(3)})`, () => `=SEQUENCE(${there()}${cell()})`, () => `=${there()}${range()}*2`, () => '=1+1',
    () => `=IF(RAND()>=0,${cell()},0)`, () => `=SUMIFS(${there()}${pick(LETTERS)}1:${pick(LETTERS)}6,A1:A6,">1")`, () => `=COUNT(${there()}${range()})&"n"`, () => `=SUBTOTAL(${pick([9, 109])},${there()}${range()})`, () => `=AGGREGATE(9,5,${there()}${range()})`,
    () => `=IFS(${cell()}>2,${cell()},TRUE,0)`, () => `=COUNTA(${there()}${range()})`, () => `=SORT(${there()}${range()})`, () => `=LOG10(${there()}${cell()}+1)`];
  const often = ['value', 'value', 'formula', 'formula', 'formula', 'undo', 'undo', 'undo', 'redo', 'sort', 'renameSheet', ...times ? ['formatCells', 'formatCells', 'pasteAll', 'pasteValues', 'pasteFormats', 'sort', 'fillDown', 'fillRight', 'insertRow'] : []], recorded = next() < 0.3, steps = [];
  // Two arrays that want the same cells, entered in either order, and formulas that read one of those cells. Every other time one of the two goes
  // or gets another size then, and that is taken back, made again and taken back.
  const contest = () => {
    const sheet = up(3), c = up(3), r = 1 + up(3), [first, second] = pick([['4,1', '1,4'], ['2,2', '2,2']]), size = [5, 5], both = `{${sheet}}!${LETTERS[c + 1]}${r + 1}`;
    const arrays = [[LETTERS[c + 1] + r, first], [LETTERS[c] + (r + 1), second]].map(([at, shape]) => ({what: 'formula', sheet, at, size, text: `=SEQUENCE(${shape},${number()})`}));
    const readers = [`=${both}+1`, `=IFERROR(${both},9)&"n"`].map(text => ({what: 'formula', sheet: up(3), at: cell(), size, text}));
    const one = pick(arrays), gone = next() < 0.5 ? {what: 'delete', sheet, at: one.at, size} : {...one, text: `=SEQUENCE(${1 + up(2)})`}, back = ['undo', 'redo', 'undo'].map(what => ({what, sheet, at: one.at, size}));
    return [{what: 'clearSelection', sheet, at: LETTERS[c] + r, size}, ...next() < 0.5 ? arrays : arrays.reverse(), ...readers, ...next() < 0.5 ? [gone, ...back.slice(0, pick([1, 1, 3]))] : []].map(step => ({...step, wait: next() < 0.6}));
  };
  for (let i = 0; i < STEPS; i++) {
    if (next() < 0.03) steps.push(...contest());
    const hurry = next() < HURRY ? 1 + up(4) : 0;
    for (let k = 0; k <= hurry; k++) {
      const what = pick(recorded ? RECORDED : [...KINDS.slice(0, -1), ...often, ...next() < 0.3 ? ['deleteSheet'] : []]);
      const text = what === 'formula' ? pick(formulas)() : what === 'value' ? value() : what === 'paste' ? `${value()}\t${value()}\n${value()}\t${value()}` : undefined;
      steps.push({what, sheet: up(3), at: cell(), text, size: [1 + up(3), 1 + up(4)], key: up(3), down: next() < 0.5, name: pick(NAMES), from: number(), to: value(), mode: pick(['equals', 'contains', 'blank', 'nonblank']), onto: cell(), numberFormat: pick(['0.00', '0%', 'General', 'yyyy-mm-dd', 'd-mmm-yy h:mm', 'h:mm', '[h]:mm', '[>=4]yyyy-mm-dd;0.00', '0.0;[h]:mm;h:mm']), wait: k === hurry});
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
      } else if (!store.formulaResult(col, row) && text !== '') cells.push({col, row, text, kind, number: store.serialAt(col, row), ...extra ? {extra} : {}});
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
// written), a cell read as a range (A1:A1), a range typed from its last corner to its first (B4:A1 is A1:B4 once it has been moved), and the 1e3
// that was typed and the 1000 of the file.
const inOrder = (a, b) => a.length - b.length || (a < b ? -1 : a > b ? 1 : 0);
function spelled(text) {
  if (text.startsWith('=')) return text.replaceAll('_xlws.', '')
    .replace(/\b([A-Z]+)(\d+):([A-Z]+)(\d+)\b/g, (_, c, r, d, s) => { const [x, y] = [c, d].sort(inOrder), [m, n] = [r, s].sort(inOrder); return `${x}${m}:${y}${n}`; })
    .replace(/\b([A-Z]+\d+):\1\b/g, '$1')
    .replace(/(?:'(?:[^']|'')+'|[^\s'"()+\-*/^&=<>,;{}!%:]+)!#REF!/g, '#REF!').replace(/#REF!\$?[A-Z]*\$?\d*(:\$?[A-Z]*\$?\d*)?/g, '#REF!');
  const [kind, ...rest] = text.split(' '), value = rest.join(' ').trim();
  return kind === 'number' ? 'number ' + Number(value) : text;
}
// The cells as p.state() gives them, with the number beneath a date or a time in place of its text, which is to the millisecond only.
function exactly(p) {
  const state = p.state();
  for (const {name, store} of p.w.sheets) store.forEachCell((c, r, text) => {
    const id = name + '!' + columnName(c) + (r + 1), number = store.serialAt(c, r);
    if (!Number.isNaN(number) && !store.calcPreview?.has(c + ',' + r) && state[id]) state[id] = state[id].replace(text, `${store.kind(c, r)}:${number}`);
  });
  return state;
}
// A number is a date, a time or a number as the format of its cell says, for values and results alike and at once, not only when the workbook
// is opened again.
function formatted(p) {
  for (const {name, store} of p.w.sheets) store.forEachCell((c, r, text, kind) => {
    const format = store.numberFormatAt(c, r), number = store.numberAt(c, r), read = format !== undefined && !Number.isNaN(number) && store.readNumber(number, format);
    if (read && KIND_NAMES[read.kind] !== kind) throw Error(`a cell that is not what its format says\n${name}!${columnName(c)}${r + 1} ${kind} ${text} (${number}) in ${format}`);
  });
}
// Every cell, its result and whether it is for use. Which of two arrays has the cells that both want depends on the order of the edits, as in
// Excel, and so does a ring that runs through such cells: there, and there alone, the two may differ as `differences` says. A step taken back or
// made again, a recovery and a save keep the order: with `winners` the same arrays have the cells.
const now = p => { formatted(p); return {state: exactly(p), open: p.orderly(), anchor: p.anchor(), doubtful: p.doubtful(), contests: p.contests()}; };
function same(what, actual, expected, winners = true) {
  const [have, had] = [winnersBeside(actual, expected), winnersBeside(expected, actual)];
  if (winners && String(have) !== String(had)) throw Error(`${what}: other arrays have the cells\n+ ${have}\n- ${had}`);
  const differ = differences(actual.state, expected.state, spelled, inEither(actual, expected), undefined, [actual.doubtful, expected.doubtful]);
  if (differ.length) throw Error(what + '\n' + differ.slice(0, 40).join('\n'));
}

// As the formula engine and the file writer write a name: in apostrophes where it could be read as something else.
const named = name => /^[A-Z]\w*$/i.test(name) && !/^([A-Z]{1,3}\d+|R\d*(C\d*)?|C\d*|TRUE|FALSE)$/i.test(name) ? name : "'" + name.replaceAll("'", "''") + "'";
async function walked({kind, steps}, made) {
  const opened = () => kind === 'new' ? NEW() : excelWithResults(kind === 'times' ? TIMES : FILE), p = page(await opened()), w = p.w;
  await p.settled();
  const states = [now(p)], clipboard = new WorksheetClipboard();
  let position = 0, settled = 0;
  for (const {what, sheet, at, text, size, key, down, name, from, to, mode, onto, numberFormat, wait} of steps) {
    const i = sheet % w.sheets.length, {store} = w.sheets[i], c = LETTERS.indexOf(at[0]), r = at.slice(1) - 1;
    const run = (options, area = block(c, r, ...size), command = what) => worksheetAction(w, i, area, command, options).changed;
    // Copied from the block at `at` to the cell `onto`, as Paste Special does it.
    const paste = mode => {
      const [columns, rows] = [c, r].map((first, i) => Array.from({length: size[i]}, (_, n) => first + n)), copied = clipboard.capture(store, rows, columns, 'copy');
      clipboard.written('copy', 1);
      return clipboard.paste(store, worksheetView(store).pasteAt(LETTERS.indexOf(onto[0]), onto.slice(1) - 1), {mode, text: copied, changeCount: 1}).changed;
    };
    // A filter over a hidden heading cannot be saved.
    if (what === 'autoFilter' && store.hiddenSpans?.some(x => !x.columns)) continue;
    // Locking is no step of Undo. A locked worksheet is unlocked before its next edit.
    if (what === 'lockSheet' || store.locked && what !== 'undo' && what !== 'redo') { run({}, block(c, r), 'lockSheet'); made.add('lockSheet'); p.changed(); }
    let changed = false;
    try {
      changed = what === 'undo' || what === 'redo' ? w[what]() >= 0 : what === 'lockSheet' ? false :
        what === 'autoFilter' ? run({column: key, mode, query: from, header: true}, block(0, 0, 3, 6)) : what === 'clearFilter' ? run({clear: true}, block(c, r), 'autoFilter') :
        what === 'deleteComment' ? run({}, block(...([...store.comments.keys()][0] ?? c + ',' + r).split(',').map(Number))) :
        what === 'clear' ? store.clear([[c, r, ''], [c, r + 1, '']]) : what === 'delete' ? store.type([[c, r, '']]) : what === 'paste' ? store.paste(c, r, text) : /^paste./.test(what) ? paste(what.slice(5).toLowerCase()) :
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
      if (!w.sheets.some(s => s.store.hiddenSpans?.length)) same('a new workbook with the same contents', now(await anew(p)), here, false);
      const saved = page((await p.save()).opened);
      await saved.settled();
      const after = now(saved);
      same('saved and opened again', after, here);
      // A step that is refused is taken as it comes: what is refused, and why, has to be the same as well, but in a ring that has come to rest otherwise.
      const ring = String(after.contests) === String(here.contests) ? () => false : inEither(after, here), refused = q => q.refusals().filter(x => !ring(x.split(': ')[0]));
      assert.deepEqual(refused(saved), refused(p), 'saved and opened again: what cannot be edited');
    }
    if (p.steps?.length && settled % 3 === 2) {
      const recovered = page(await opened(), undefined, p.steps);
      await recovered.settled();
      if (recovered.calc.problem) throw Error('recovered: ' + recovered.calc.problem);
      same('recovered', now(recovered), here);
      assert.deepEqual(recovered.refusals(), p.refusals(), 'recovered: what cannot be edited');
    }
    settled++;
  }
}

test('random edits of worksheets that read one another', async () => {
  const made = new Set(), fails = async (walk, kinds = new Set()) => { try { await walked(walk, kinds); return null; } catch (e) { return e; } }, faults = [];
  // 919012 and 930052: a ring that comes to rest in two ways, in one of them without an array that has the cells, or that wants them.
  for (const seed of [...process.env.WALK ? [] : [919012, 930052], ...Array.from({length: Number(WALKS)}, (_, i) => Number(WALK) + i)]) {
    if (faults.length === 3) break;
    const plan = planned(seed), alike = e => e.message.split('\n')[0];
    let fault = await fails(plan, made);
    if (!fault) continue;
    if (SHORTEN) for (let size = plan.steps.length >> 1; size >= 1; size = size > 1 ? size >> 1 : 0) for (let i = 0; i < plan.steps.length;) {
      const steps = plan.steps.toSpliced(i, size), again = steps.length ? await fails({kind: plan.kind, steps}) : null;
      if (again && alike(again) === alike(fault)) { plan.steps = steps; fault = again; } else i += size;
    }
    faults.push(`WALK=${seed} (${plan.kind}): ${/^[a-z]/.test(fault.message) ? fault.message : fault.stack}\nafter\n` + plan.steps.map(({what, sheet, at, text, size, key, down, name, from, to, mode, onto, numberFormat, wait}) => '  ' +
      [what, sheet, at, text && JSON.stringify(text), {sort: key + (down ? ' down' : ' up'), renameSheet: name, replace: `${size} ${from}→${to}`, autoFilter: `${key} ${mode} ${from}`, formatCells: `${size} ${numberFormat}`, pasteAll: `${size} to ${onto}`, pasteValues: `${size} to ${onto}`, pasteFormats: `${size} to ${onto}`}[what] ?? (/fill|Selection|Rows|Columns/.test(what) ? size : ''), wait ? '' : '(at once)'].filter(x => x !== '' && x !== undefined).join(' ')).join('\n'));
  }
  assert.equal(faults.join('\n\n'), '');
  if (WALKS >= 24) assert.deepEqual(KINDS.filter(kind => !made.has(kind)), [], 'steps that no walk made');
});
