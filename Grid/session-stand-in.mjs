// For the tests of the worksheet page: a small stand-in for the app's formula session (FormulaEngine/StatsDirect.Formulas).
// It keeps the cells it is told of and works its few formulas out from them: SUM of part of a column, a cell times or
// plus a number, SEQUENCE down a column or along a row, a text in quotation marks. Anything else is not calculated.
// What the real engine answers is tested with the engine.
import {FormulaSession} from './formula-session.mjs';
import {EngineCalculation} from './engine-calculation.mjs';

const kinds = {blank: 0, number: 1, text: 2, datetime: 3, timespan: 4, boolean: 5, error: 6};
// A cell's key: "column,row", with the worksheet's number and a colon before it unless it is the first.
const key = (s, c, r) => (s ? s + ':' : '') + c + ',' + r;
const place = k => { const [at, s] = k.split(':').reverse(); return [Number(s ?? 0), ...at.split(',').map(Number)]; };

// `marks`: the standing of a result, by its cell's key. `held` and `released`: the formulas on hold and those taken off
// hold; a formula on hold that something else replaces is on hold again when it is back. `saved`: what the file saved
// for a formula on hold ({rows, cols} for an array), shown while it is on hold. `bend(request, reply)`: a reply
// changed on its way. `refuse`: an action it answers with an error. `wait`: a promise it waits for first.
export function standIn(sheets) {
  const content = new Map(), questions = new Map(), requests = [];
  sheets.forEach(({cells}, s) => {
    for (const x of cells) content.set(key(s, x.col, x.row), x.formula ? {formula: x.formula} : {kind: kinds[x.kind], number: Number(x.text), text: x.text});
  });
  const state = {requests, marks: new Map(), held: new Set(), released: new Set(), saved: new Map(), changes: 0, bend: null, refuse: null, wait: null};
  // A cell a formula on worksheet s names: B2, or Data!B2 on another worksheet.
  const named = (s, text) => {
    const m = /^(?:(\w+)!)?([A-Z])(\d+)$/.exec(text);
    return [m[1] ? sheets.findIndex(x => x.name === m[1]) : s, m[2].charCodeAt(0) - 65, +m[3] - 1];
  };
  const number = (s, c, r) => {
    const x = content.get(key(s, c, r));
    return !x ? 0 : x.formula ? value(s, x.formula) : x.kind === 1 ? x.number : x.kind ? {e: '#VALUE!'} : 0;
  };
  function value(s, formula) {
    let m;
    if ((m = /^SUM\(([A-Z]\d+):([A-Z]\d+)\)$/.exec(formula))) {
      const [, c, r1] = named(s, m[1]), [, , r2] = named(s, m[2]);
      let sum = 0;
      for (let r = r1; r <= r2; r++) { const x = content.get(key(s, c, r)); if (x && !x.formula && x.kind === 1) sum += x.number; }
      return sum;
    }
    if ((m = /^((?:\w+!)?[A-Z]\d+)([*+])(\d+)$/.exec(formula))) {
      const n = number(...named(s, m[1]));
      return typeof n === 'object' ? n : m[2] === '*' ? n * +m[3] : n + +m[3];
    }
    if ((m = /^SEQUENCE\((1,)?(?:(\d+)|([A-Z]\d+))\)$/.exec(formula.replace(/^_xlfn\./, '')))) {
      const count = m[2] ? +m[2] : number(...named(s, m[3]));
      return m[1] ? {rows: 1, cols: count} : {rows: count, cols: 1};
    }
    if ((m = /^"(.*)"$/.exec(formula))) return m[1];
    return formula === '1/0' ? {e: '#DIV/0!'} : {e: '#UNSUPPORTED!'};
  }
  // Every result, and the ranges that arrays fill.
  function picture() {
    const results = [], arrays = [];
    for (const [k, x] of content) {
      if (!x.formula) continue;
      const [s, c, r] = place(k);
      let v = state.held.has(k) && state.saved.has(k) ? state.saved.get(k) : value(s, x.formula);
      if (v?.rows) {
        const cells = Array.from({length: v.rows * v.cols}, (_, i) => v.cols > 1 ? [c + i, r] : [c, r + i]);
        if (cells.slice(1).every(([x, y]) => { const there = content.get(key(s, x, y)); return !there?.formula && !there?.kind; })) {
          if (cells.length > 1) arrays.push([s, c, r, v.cols, v.rows]);
          // The cells that an array on hold fills are for viewing only.
          cells.forEach(([x, y], i) => results.push({s, r: y, c: x, n: i + 1, ...(i ? {spill: true, ...(state.held.has(k) ? {preview: true} : {})} : {})}));
          continue;
        }
        v = {e: '#SPILL!'};
      }
      results.push(typeof v === 'object' ? {s, r, c, ...v} : typeof v === 'number' ? {s, r, c, n: v} : {s, r, c, t: v});
    }
    for (const x of results) Object.assign(x, state.held.has(key(x.s, x.c, x.r)) ? {preview: true, held: true, ...state.saved.has(key(x.s, x.c, x.r)) && {saved: true}} : state.marks.get(key(x.s, x.c, x.r)));
    return {results, arrays, formulas: [...content.values()].filter(x => x.formula).length};
  }
  const places = set => [...set].map(place);
  // One cell of an edit, as the page sends it: the reply lists a typed value as the session holds it.
  function put([s, c, r, kind, n, t, formula]) {
    const k = key(s, c, r), was = content.get(k)?.formula;
    for (const set of [state.held, state.released]) if (set.delete(k)) questions.set(k, {formula: was, set});
    if (formula) {
      content.set(k, {formula});
      if (questions.get(k)?.formula === formula) questions.get(k).set.add(k);
      return [];
    }
    if (kind) content.set(k, {kind, number: n, text: t}); else content.delete(k);
    return [kind === 1 ? {s, r, c, n} : kind ? {s, r, c, t} : {s, r, c}];
  }
  state.send = async text => {
    const request = JSON.parse(text);
    requests.push(request);
    if (state.wait) await state.wait;
    let reply;
    if (state.refuse === request.action) reply = {error: 'the stand-in refuses'};
    else if (request.action === 'counts') reply = {changes: state.changes};
    else if (request.action === 'all') { const p = picture(); reply = {cells: p.results, arrays: p.arrays, formulas: p.formulas, count: p.results.length, ms: 0}; }
    else if (request.action === 'holds') reply = {held: places(state.held), released: places(state.released)};
    else if (request.action === 'release') { for (const k of state.held) state.released.add(k); state.held.clear(); reply = {ok: true}; }
    else if (request.action === 'formulas') {
      const list = [...content].filter(([, x]) => x.formula).map(([k, x]) => [...place(k), '=' + x.formula]);
      reply = {formulas: list, count: list.length};
    } else if (request.action === 'edit') {
      const before = new Map(picture().results.map(x => [key(x.s, x.c, x.r), JSON.stringify(x)])), inputs = request.cells.flatMap(put);
      state.changes++;
      const after = picture(), changed = after.results.filter(x => before.get(key(x.s, x.c, x.r)) !== JSON.stringify(x));
      reply = {ok: true, calculated: changed.length, cells: [...inputs, ...changed], arrays: after.arrays, formulas: after.formulas, ms: {apply: 0, calculate: 0, write: 0}};
    } else reply = {error: 'unknown'};
    if (state.bend) reply = state.bend(request, reply) ?? reply;
    return {reply: JSON.stringify(reply), hostMs: 0};
  };
  return state;
}

// The page as main.tsx sets it up, with a stand-in for the session of the workbook that `w` is about to load. What the
// app says of the session goes into that workbook as `formulaSession`.
export function follow(w, sheets, prepare) {
  const fake = standIn(sheets), log = [], told = [];
  const session = w.session = new FormulaSession(w, fake.send, entry => log.push(entry));
  const calc = w.calculator = new EngineCalculation(w, () => told.push(calc.state.status), session);
  prepare?.(fake);
  const cells = sheets.flatMap(x => x.cells);
  const formulaSession = {engine: 'csharp', cells: cells.length, formulas: cells.filter(x => x.formula).length, held: fake.held.size};
  const settled = async () => { for (let i = 0; i < 8; i++) { await session.queue; await new Promise(r => setImmediate(r)); } };
  return {session, calc, fake, log, told, formulaSession, settled};
}
