// The worksheet page's side of its formula session. Every formula of the worksheet page is worked out by the app's C#
// formula engine (FormulaEngine/StatsDirect.Formulas); the page works out none.
//
// The workbook reader opens a session of the engine with the cells it read (FullEngine/WorkbookFormulaSession.cs), and
// says so in the workbook it hands to the page. A workbook that did not come from an .xlsx file gets its session with
// the first formula that is typed in it (begin). This module sends the session every cell the user changes, as it
// stands after the change, and receives the results the engine worked out again: one by one, or as one list of values
// for the results that stand one below another in a column (a filled column, the cells an array formula fills). It also
// tells the session of whole rows and columns put in or taken out and of worksheets renamed, added and removed, each
// with its Undo and Redo, and which rows of each worksheet are hidden and whether a filter is at work there, which
// SUBTOTAL and AGGREGATE turn on. Each answer goes to engine-calculation.mjs, which puts the results into the worksheet.
//
// Of two array formulas that want the same cells the first to be worked out has them, as in Excel, and nothing in the
// formulas says which that was. So the page remembers, for every state of the workbook that Undo and Redo can come back
// to, which cells each array filled, and an Undo or a Redo tells the session ("holders"): the one that had the cells has
// them again. Any other change leaves them where they are, and a recovery goes through the same changes one by one.
//
// What the session is not told, it cannot follow, and the module then stops for that workbook and says why: cells moved
// within their rows or columns, and a formula put back whose text is not known as it reads now (GridStore.formulaNow).

const ROWS = 1048576, COLS = 16384;
// Of more arrays than these only those are remembered whose cells another one wants.
const MOST_ARRAYS = 2000;
// Whether a worksheet has so many dynamic array formulas. It takes two for the same cells to be wanted twice.
export function hasArrays(store, count = 2) {
  let n = 0;
  return store.formulaRegions.some(a => a.arrayKind === 'dynamic' && ++n >= count);
}
// The ranges that a list of the store's gives, as the session remembers them.
const rangesOf = (sheets, list) => sheets.flatMap(({store}) => (list(store) ?? []).map(({firstColumn, firstRow, lastColumn, lastRow}) =>
  ({store, column: firstColumn, row: firstRow, columns: lastColumn - firstColumn + 1, rows: lastRow - firstRow + 1, wanted: true})));
// Whole rows or columns moved by the page (worksheet-shifts.mjs), as the session's "lines" request names them: which
// of the two, and whether they were put in. Cells moved within their rows or columns have no entry here.
const LINES = {insertRows: ['rows', true], deleteRows: ['rows', false], insertColumns: ['columns', true], deleteColumns: ['columns', false]};
const EXCEL_ERRORS = new Set(['#NULL!', '#DIV/0!', '#VALUE!', '#REF!', '#NAME?', '#NUM!', '#N/A', '#SPILL!', '#CALC!', '#GETTING_DATA']);
const columnLetters = c => { let name = ''; for (let n = c + 1; n > 0; n = Math.floor((n - 1) / 26)) name = String.fromCharCode(65 + (n - 1) % 26) + name; return name; };

// How a formula is read, as the session is told of it: ['o'] an ordinary formula, ['d'] a dynamic array formula,
// ['f', rows, columns] an old array formula (Ctrl+Shift+Enter) and the range it fills, ['n'] or ['n', rows, columns]
// one that is not read here (a data table, or a range the reader could not place) and the range the file gives it. The same text is a different formula to Excel by the way it
// was entered, so the session takes no formula without this. The store's formula regions say it: the workbook
// reader's (WorkbookIO, arrayKind), kept up by the store as the user enters formulas. The formula at the head of a
// region is of the region's kind, and every other formula is an ordinary one, as in the session's own reading of the
// file (FullEngine/WorkbookFormulaSession.cs).
const regionHeads = new WeakMap();
export function howRead(store, c, r) {
  const regions = store.formulaRegions;
  if (!regions?.length) return ['o'];
  // The store replaces the list whenever it changes; one that has grown in place is read again all the same.
  let index = regionHeads.get(regions);
  if (!index || index.count !== regions.length) {
    const heads = new Map();
    // Two regions with one head: the file is not as it should be, and neither is believed.
    for (const a of regions) { const head = a.firstColumn * ROWS + a.firstRow; heads.set(head, heads.has(head) ? null : a); }
    regionHeads.set(regions, index = {count: regions.length, heads});
  }
  const a = index.heads.get(c * ROWS + r);
  if (a === undefined) return ['o'];
  const rows = a ? a.lastRow - a.firstRow + 1 : 0, cols = a ? a.lastColumn - a.firstColumn + 1 : 0;
  if (!(rows >= 1 && cols >= 1)) return ['n'];
  // A formula that is not read keeps the range the file gives it (a data table's): the session is told the range.
  return a.arrayKind === 'dynamic' ? ['d'] : a.arrayKind === 'fixed' ? ['f', rows, cols] : ['n', rows, cols];
}

// A cell as the session is told of it: [sheet, column, row, kind, number, text, formula, how it is read...]. A formula
// goes without a value, and a value with the kind the worksheet holds (0 empty, 1 number, 2 text, 3 date, 4 time,
// 5 true/false, 6 error). A date or a time goes with its text and with the number that Excel stores for it.
function content(sheet, store, c, r) {
  const col = store.cols[c];
  if (!col) return [sheet, c, r, 0];
  if (col.formula.get(r)) return [sheet, c, r, 0, null, null, store.formulaNow(c, r), ...howRead(store, c, r)];
  const kind = col.kindAt(r);
  if (kind === 0) return [sheet, c, r, 0];
  if (kind === 1) {
    const n = col.numAt(r);
    return Number.isFinite(n) ? [sheet, c, r, 1, n] : [sheet, c, r, 1, null, col.text.get(r) ?? ''];
  }
  const serial = store.serialAt(c, r);
  return [sheet, c, r, kind, Number.isNaN(serial) ? null : serial, col.get(r)];
}

// What the page shows in a cell, and where it stands: 'ok' (may enter an analysis), 'preview' (marked ≈), or 'none'
// (not calculated here; `token` says how the page shows it).
export function pageResult(store, c, r) {
  const id = c + ',' + r, error = store.calcErrors?.get?.(id);
  if (error === '#SHEET!') return {state: 'preview', value: store.calcPreview?.get?.(id) ?? null};
  if (typeof error === 'string' && !EXCEL_ERRORS.has(error)) return {state: 'none', token: error};
  const col = store.cols[c];
  if (!col) return {state: 'ok', value: null};
  switch (col.kindAt(r)) {
    case 0: return {state: 'ok', value: null};
    case 1: { const n = col.numAt(r); return {state: 'ok', value: Number.isNaN(n) ? Number(col.text.get(r)) : n}; }
    case 2: return {state: 'ok', value: col.get(r)};
    // A date that Excel cannot hold as a number is its text.
    case 3: case 4: { const n = store.serialAt(c, r); return {state: 'ok', value: Number.isNaN(n) ? col.get(r) : n}; }
    case 5: return {state: 'ok', value: /^true$/i.test(col.get(r))};
    default: {
      const text = col.get(r);
      return EXCEL_ERRORS.has(text) ? {state: 'ok', value: {error: text}} : {state: 'none', token: text};
    }
  }
}

// 'same' (equal, or equal at Excel's fifteen figures), 'close' (within one part in a million million), or 'differ'.
export function compareValues(engine, page) {
  if (typeof engine === 'number' && typeof page === 'number') {
    if (engine === page || engine.toPrecision(15) === page.toPrecision(15)) return 'same';
    return Math.abs(engine - page) <= 1e-12 * Math.max(Math.abs(engine), Math.abs(page)) ? 'close' : 'differ';
  }
  const empty = v => v === null || v === undefined || v === '';
  if (empty(engine) && empty(page)) return 'same';
  if (engine && page && typeof engine === 'object' && typeof page === 'object') return engine.error === page.error ? 'same' : 'differ';
  return engine === page ? 'same' : 'differ';
}

// Base64 to bytes, for a JavaScript engine that has no Uint8Array.fromBase64 (Safari before 18.2). Padding at the end
// only, and nothing but the sixty-four characters: anything else is refused, never guessed at.
const BASE64 = new Int8Array(128).fill(-1);
for (let i = 0; i < 64; i++) BASE64['ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/'.charCodeAt(i)] = i;
export function base64Bytes(text) {
  const n = text.length;
  if (n % 4) throw new Error('base64 of a length that is not a multiple of four');
  if (!n) return new Uint8Array(0);
  const pad = text.charCodeAt(n - 1) !== 61 ? 0 : text.charCodeAt(n - 2) !== 61 ? 1 : 2;
  const bytes = new Uint8Array(n / 4 * 3 - pad), whole = pad ? n - 4 : n;
  let o = 0, seen = 0, bad = 0;
  for (let i = 0; i < whole; i += 4) {
    const p = text.charCodeAt(i), q = text.charCodeAt(i + 1), u = text.charCodeAt(i + 2), w = text.charCodeAt(i + 3);
    const a = BASE64[p & 127], b = BASE64[q & 127], c = BASE64[u & 127], d = BASE64[w & 127];
    seen |= p | q | u | w; bad |= a | b | c | d;
    bytes[o++] = a << 2 | b >> 4; bytes[o++] = (b & 15) << 4 | c >> 2; bytes[o++] = (c & 3) << 6 | d;
  }
  if (pad) {
    const p = text.charCodeAt(whole), q = text.charCodeAt(whole + 1), u = pad === 1 ? text.charCodeAt(whole + 2) : 65;
    const a = BASE64[p & 127], b = BASE64[q & 127], c = BASE64[u & 127];
    seen |= p | q | u; bad |= a | b | c;
    // The bits that padding leaves over are zero in what an encoder writes.
    if (pad === 2 ? b & 15 : c & 3) bad = -1;
    bytes[o++] = a << 2 | b >> 4;
    if (pad === 1) bytes[o++] = (b & 15) << 4 | c >> 2;
  }
  if (bad < 0 || seen > 127) throw new Error('base64 with a character that does not belong');
  return bytes;
}

const LITTLE_ENDIAN = new Uint8Array(new Float64Array([1]).buffer)[7] === 63;
// The numbers of a block (`d`): base64 of eight bytes for each, the least significant first. `decode` is for the tests.
export function blockNumbers(text, decode = typeof Uint8Array.fromBase64 === 'function' ? t => Uint8Array.fromBase64(t) : base64Bytes) {
  const bytes = decode(text);
  if (bytes.length % 8) throw new Error('the bytes of a block are not whole numbers');
  if (LITTLE_ENDIAN && bytes.byteOffset % 8 === 0) return new Float64Array(bytes.buffer, bytes.byteOffset, bytes.length / 8);
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.length), numbers = new Float64Array(bytes.length / 8);
  for (let i = 0; i < numbers.length; i++) numbers[i] = view.getFloat64(i * 8, true);
  return numbers;
}

// How many results a reply of the session lists: one by one in `cells`, and together in `blocks`.
export const resultCount = reply => (reply.cells?.length ?? 0) + (reply.blocks ?? []).reduce((n, block) => n + block.n, 0);

// A formula's text without what may be spelt differently and Excel reads alike: the sign it begins with,
// capitals, whether a worksheet's name is in quotation marks (here every one is, so that it stays apart from the signs
// beside it: '-Data'!A1 is a cell of the worksheet -Data, -Data!A1 the negative of one of Data), which two corners of a
// range are named, and the marks a file puts before the names of newer functions and of parameters (_xlfn. and the like),
// with the whole of an array written as the file has it, ANCHORARRAY(D5), or as it is typed, D5#. Text in double quotation
// marks and the name of a worksheet are left as they are: of two texts that differ only there, one can name another
// worksheet.
export function spelling(text) {
  const number = letters => [...letters].reduce((n, x) => n * 26 + x.charCodeAt(0) - 64, 0);
  const cells = (_, d1, c1, d2, r1, d3, c2, d4, r2) => {
    const [left, right] = number(c1) <= number(c2) ? [d1 + c1, d3 + c2] : [d3 + c2, d1 + c1];
    const [top, bottom] = +r1 <= +r2 ? [d2 + r1, d4 + r2] : [d4 + r2, d2 + r1];
    return left + top + ':' + right + bottom;
  };
  const rows = (_, d1, r1, d2, r2) => +r1 <= +r2 ? d1 + r1 + ':' + d2 + r2 : d2 + r2 + ':' + d1 + r1;
  const columns = (_, d1, c1, d2, c2) => number(c1) <= number(c2) ? d1 + c1 + ':' + d2 + c2 : d2 + c2 + ':' + d1 + c1;
  const sheets = [], keep = name => '\u0001' + (sheets.push("'" + name + "'") - 1) + '\u0001!';
  return String(text).replace(/^=/, '')
    .replace(/"(?:[^"]|"")*"|'((?:[^']|'')+)'!|(?<![\p{L}\p{Nd}_.\\?#])([\p{L}_\\][\p{L}\p{Nd}_.\\?]*)!/gu,
      (all, quoted, plain) => quoted || plain ? keep(quoted ?? plain) : all)
    .split(/("(?:[^"]|"")*")/).map((part, i) => i % 2 ? part : part
    .toUpperCase()
    .replace(/_XLFN\.(?:_XLWS\.)?(?=[\p{L}\p{Nd}_.]+\()|_XLPM\./gu, '')
    .replace(/(?<![A-Z0-9_.])ANCHORARRAY\(([^()]+)\)/g, '$1#')
    .replace(/(?<![A-Z0-9_.$])(\$?)([A-Z]{1,3})(\$?)(\d+):(\$?)([A-Z]{1,3})(\$?)(\d+)(?![A-Z0-9_.(])/g, cells)
    .replace(/(?<![A-Z0-9_.$:])(\$?)(\d+):(\$?)(\d+)(?![A-Z0-9_.(:])/g, rows)
    .replace(/(?<![A-Z0-9_.$:])(\$?)([A-Z]{1,3}):(\$?)([A-Z]{1,3})(?![A-Z0-9_.(:$])/g, columns)).join('')
    .replace(/\u0001(\d+)\u0001/g, (_, i) => sheets[i]);
}

// Where the cells of a list stand once whole rows or columns were put in or taken out, and whether any went with them.
function movedCells(cells, {of, at, count}, put) {
  const out = new Set(), rows = of === 'rows';
  let lost = false;
  for (const id of cells) {
    const c = Math.floor(id / ROWS), r = id % ROWS;
    let p = rows ? r : c;
    if (put) p += p >= at ? count : 0;
    else if (p >= at + count) p -= count;
    else if (p >= at) { lost = true; continue; }
    if (p >= (rows ? ROWS : COLS)) { lost = true; continue; }
    out.add(rows ? c * ROWS + p : p * ROWS + r);
  }
  return {cells: out, lost};
}

export class FormulaSession {
  // send(requestText) resolves to {reply: text, hostMs}; record(entry) keeps one line of the log of what was asked and
  // how long it took, which the app writes to a file only when it is started with one named (FormulaHost.swift).
  constructor(workbook, send, record = () => {}, now = () => performance.now()) {
    this.workbook = workbook; this.send = send; this.record = record; this.now = now;
    this.log = [];
    // The page's calculator (engine-calculation.mjs): it is given each answer of the session (answered) and told when
    // the session can no longer follow (stopped).
    this.decider = null;
    // The state of the workbook that the history of Undo stands at, with the ranges its arrays fill (`arrays`, null while
    // nobody has said), and whether an Undo or a Redo has just come back to it.
    this.state = {arrays: null}; this.returned = false;
    this.reset();
  }
  reset() {
    for (const entry of this.entries?.values() ?? []) if (entry.store.onReplay === entry.hook) delete entry.store.onReplay;
    // info: what the host said of the session. stopped, declined: why there is none that follows the page.
    this.info = null; this.stopped = null; this.declined = null;
    // What the session is told of each worksheet the page has had since the workbook was loaded, by its store: the
    // number the worksheet keeps, and the name the session knows it by. `sheets`: those the session holds now, in
    // its order. `deleted`: stores of worksheets deleted since the session was last told.
    this.entries = new Map(); this.nextKey = 0; this.sheets = null; this.deleted = new Set(); this.filteredInFile = new Set();
    // What has happened since the session was last told: cells touched, by worksheet, and whole rows or columns moved.
    this.pending = new Map(); this.moves = [];
    // The steps that moved rows or columns and that this session was told of, and whether an Undo has gone back past the
    // beginning of the session: it has no such change to take back, and a new one begins with the worksheets as they are.
    this.known = new WeakSet(); this.outrun = false;
    this.queue = Promise.resolve(); this.timings = new Map();
    this.answered = -1;
    // The state that the session was last told of, with the stores of the worksheets it held then, and the last ranges
    // that were remembered: states that differ in nothing share one list.
    this.told = null; this.latest = null;
    // What was still to be sent to an earlier session is not for this one.
    this.run = (this.run ?? 0) + 1;
  }
  entry(sheet) {
    let entry = this.entries.get(sheet.store);
    if (!entry) {
      // `told`: what the session knows of the worksheet's hidden rows (hiddenOf). It takes a new worksheet to hide
      // no row and to have no filter; the worksheets a workbook is opened with are told from the file (opened).
      entry = {store: sheet.store, key: this.nextKey++, name: sheet.name, told: [false]};
      entry.hook = (step, forward) => this.step(entry, step, forward);
      sheet.store.onReplay = entry.hook;
      this.entries.set(sheet.store, entry);
    }
    return entry;
  }
  get active() { return !!this.info && !this.stopped; }
  note(entry) {
    this.log.push(entry);
    if (this.log.length > 2000) this.log.shift();
    try { this.record(entry); } catch { /* the log is no reason to stop */ }
  }
  stop(reason) {
    if (!this.active) return;
    this.stopped = reason;
    this.note({event: 'stopped', reason, revision: this.workbook.revision});
    this.decider?.stopped(reason);
  }

  // Whether a filter is at work on a worksheet: a filter the page holds, or one the file had that the page does not
  // handle and has left as it was.
  filtered(sheet) {
    const {store} = sheet;
    return !!(store.autoFilter || this.filteredInFile.has(sheet.sourceName ?? sheet.name) && store.initialFilter === store.autoFilter);
  }

  // What the session is told of a worksheet's hidden rows: whether a filter is at work on it, then the first and the
  // last row of each run of hidden rows, counted from zero.
  hiddenOf(sheet) {
    const told = [this.filtered(sheet)];
    for (const span of sheet.store.hiddenSpans ?? []) if (!span.columns) told.push(span.first, span.last);
    return told;
  }

  // The page has loaded a workbook; `info` is what the host said of its session (data.formulaSession), if anything,
  // and `calculation` what the reader said of the workbook's calculation (data.calculation).
  opened(info, calculation) {
    this.reset();
    this.state = {arrays: null}; this.returned = false;
    if (!info || info.engine !== 'csharp') return;
    if (info.declined) { this.declined = String(info.declined); this.note({event: 'declined', reason: info.declined}); return; }
    this.info = info;
    // The session numbers the worksheets it was opened with from zero, in their order.
    this.sheets = this.workbook.sheets.map(s => this.entry(s));
    // The worksheets on which the file has a filter at work, by their names in the file. The session was opened with
    // the hidden rows and the filters of the file (FullEngine/WorkbookFormulaSession.cs), which the stores hold as
    // they were read: from here on it is told what changes.
    this.filteredInFile = new Set(calculation?.activeFilters ?? []);
    this.workbook.sheets.forEach((sheet, i) => {
      const entry = this.sheets[i];
      entry.spans = entry.store.hiddenSpans; entry.filter = entry.store.autoFilter; entry.told = this.hiddenOf(sheet);
    });
    this.told = {state: this.state, stores: this.sheets.map(e => e.store)};
    const revision = this.workbook.revision, {run} = this;
    this.note({event: 'opened', revision, ...info});
    // The session must hold the workbook as it was read. One that an earlier page has edited (the app gives a page
    // that had to be loaded again the same workbook) holds changes this page knows nothing of: it is left alone.
    this.queue = this.queue.then(async () => {
      if (run !== this.run) return;
      try {
        const {reply} = await this.ask({action: 'counts'});
        if (run !== this.run) return;
        if (reply.error) return this.stop('the session is not there: ' + reply.error);
        if (reply.changes !== 0) return this.stop('the session was changed before this page was loaded');
        // An edit (also one in a recovery) can already have overtaken the opening. Its results must not be shown,
        // but the first Undo still needs the ranges the engine found. The queue still has the opening as this.told.
        this.remember(reply);
      } catch (e) {
        if (run === this.run) this.stop('the session did not answer: ' + (e?.message ?? e));
        return;
      }
      if (this.answered < revision) this.answered = revision;
      await this.decider?.answered(revision, null);
    });
  }

  // A formula has been typed in a workbook that has no session: a new one, one from a text or an R file, a values-only
  // copy of another format, or one whose session could not follow a change (WorkbookStore.canBegin). The app opens a
  // session with the values of the worksheets as they stand, and the formulas typed here follow as any edit does
  // (changed). `open` is given the values and resolves to what the app says of the new session, as the reader would.
  begin() {
    const w = this.workbook, filtered = this.filteredInFile, revision = w.revision, run = this.run + 1;
    this.reset();
    this.filteredInFile = filtered;
    this.info = {engine: 'csharp', formulas: 0, held: 0};
    this.sheets = w.sheets.map(s => this.entry(s));
    // It knows nothing of the session before it, if there was one: the arrays keep the cells that they had there.
    this.state.arrays ??= rangesOf(w.sheets, store => store.contestedStill());
    this.returned = true;
    for (const entry of this.sheets) {
      const cells = new Set();
      entry.store.cols.forEach((col, c) => { for (const r of col.formula.keys()) cells.add(c * ROWS + r); });
      if (cells.size) this.pending.set(entry, cells);
    }
    const values = w.exportValues();
    this.queue = this.queue.then(async () => {
      if (run !== this.run || !this.active) return;
      let info;
      try { info = await this.open(values); }
      catch (e) { info = {declined: String(e?.message ?? e)}; }
      if (run !== this.run) return;
      if (info?.engine !== 'csharp' || info.declined !== undefined) return this.stop('no session could be opened: ' + (info?.declined || 'the formula engine is not available'));
      this.info = info;
      this.note({event: 'opened', revision, ...info});
    });
  }

  // One step of a worksheet's history has been applied, forwards or backwards (GridStore.replay). The cells it
  // touched are kept by where they stand afterwards, and whole rows or columns that it moved are kept in their order.
  step(entry, step, forward) {
    // The states before and after the step. A step made before there was a session has none yet. The ranges of a state that is
    // come back to may still be on their way: they are looked for when the session is told (exchange).
    this.returned = !!step.states;
    step.states ??= forward ? [this.state, {arrays: null}] : [{arrays: null}, this.state];
    this.state = step.states[forward ? 1 : 0];
    // A save names the ranges of these arrays also while no results are in (GridStore.contestedStill).
    if (this.returned && this.state.arrays) for (const {store} of this.workbook.sheets)
      store.contestedRanges = this.state.arrays.filter(a => a.store === store && a.wanted).map(({column, row, columns, rows}) =>
        ({firstColumn: column, firstRow: row, lastColumn: column + columns - 1, lastRow: row + rows - 1, formula: store.formula(column, row)}));
    if (!this.active) return;
    const shift = step.metadata?.shift, lines = [];
    if (step.metadata?.movesCells) {
      const [of, put] = LINES[shift?.op?.kind] ?? [];
      if (!of) return this.stop('cells were moved within their rows or columns, which the session does not follow yet');
      if (step.patches?.length || step.inserts?.length) return this.stop('one step moved rows or columns and changed cells as well');
      lines.push({of, put, at: of === 'rows' ? shift.op.row : shift.op.col, count: of === 'rows' ? shift.op.height : shift.op.width});
    }
    // Columns that an analysis put in for its results (GridStore.shiftColumns): first they, then what it wrote.
    for (const ins of step.inserts ?? []) lines.push({of: 'columns', put: true, at: ins.col, count: ins.count});
    let cells = this.pending.get(entry) ?? new Set();
    const touch = () => {
      if (step.looks) return;                            // other formats give no cell another number (GridStore.changeFormats)
      for (const {col, rows} of step.patches ?? []) for (let i = 0; i < rows.length; i++) cells.add(col * ROWS + rows[i]);
      if (step.authoredFormula) cells.add(step.authoredFormula.col * ROWS + step.authoredFormula.row);
      for (const [c, r] of step.taken ?? []) cells.add(c * ROWS + r);
    };
    // Backwards the order is the other one: the cells are put back as they were, and then the lines go.
    if (!forward) touch();
    for (const line of forward ? lines : lines.reverse()) {
      const put = forward ? line.put : !line.put, moved = movedCells(cells, line, put);
      // What a change takes out, the session keeps for the change's Undo as the session knows it.
      if (moved.lost && forward && !put) return this.stop('cells were changed and then taken out with their rows or columns before the session heard of the change');
      cells = moved.cells;
      this.moves.push({entry, ...line, how: !forward ? 'undo' : this.known.has(step) ? 'redo' : 'new'});
    }
    if (lines.length && !this.known.has(step)) { if (forward) this.known.add(step); else this.outrun = true; }
    if (forward) {
      touch();
      for (const [c, r] of shift?.fills ?? []) cells.add(c * ROWS + r);
    }
    if (cells.size) this.pending.set(entry, cells); else this.pending.delete(entry);
  }

  // A worksheet has been deleted, which no Undo brings back (worksheet-actions.mjs). One that merely leaves the
  // workbook had been added, and its adding has been taken back.
  sheetDeleted(store) {
    if (this.active) this.deleted.add(store);
  }

  // The workbook has changed (WorkbookStore.changed): tell the session what happened, in an order it can follow. The
  // worksheets first, then rows and columns, then the cells, which are named by where they stand at the end.
  changed() {
    if (!this.active) return;
    const w = this.workbook, list = w.sheets.map(s => this.entry(s));
    let sheets = null;
    if (list.length !== this.sheets.length || list.some((e, i) => e !== this.sheets[i] || e.name !== w.sheets[i].name)) {
      if (this.moves.length) return this.stop('worksheets and rows or columns changed together, which the session does not follow');
      const gone = this.sheets.filter(e => !list.includes(e) && this.deleted.has(e.store));
      for (const e of gone) {
        this.pending.delete(e); this.entries.delete(e.store);
        if (e.store.onReplay === e.hook) delete e.store.onReplay;
      }
      list.forEach((e, i) => { e.name = w.sheets[i].name; });
      sheets = {action: 'sheets', list: list.map(e => [e.key, e.name]), gone: gone.map(e => e.key)};
      this.sheets = list;
    }
    this.deleted.clear();
    const cells = [];
    for (const [entry, touched] of this.pending) {
      const index = list.indexOf(entry);
      if (index < 0) return this.stop('cells of a worksheet that is not in the workbook were changed');
      for (const id of touched) cells.push(content(index, entry.store, Math.floor(id / ROWS), id % ROWS));
    }
    this.pending.clear();
    const lines = this.moves.map(({entry, ...line}) => ({action: 'lines', sheet: list.indexOf(entry), ...line}));
    this.moves = [];
    if (lines.some(line => line.sheet < 0)) return this.stop('rows or columns of a worksheet that is not in the workbook were moved');
    // Which rows are hidden and where a filter is at work: told for a worksheet where either has changed, for a new
    // worksheet, and again after rows were put in or taken out, when the session forgets what it was told. It goes
    // with the last such move of the worksheet's rows, so that nothing is worked out in between, or else with the edit.
    const hidden = [];
    list.forEach((entry, index) => {
      const {store} = entry;
      let move = null;
      for (const line of lines) if (line.sheet === index && line.of === 'rows') move = line;
      if (!move && entry.spans === store.hiddenSpans && entry.filter === store.autoFilter) return;
      entry.spans = store.hiddenSpans; entry.filter = store.autoFilter;
      // The store makes its list anew for changes that leave the rows as they were (a column hidden, columns moved).
      const was = entry.told, told = entry.told = this.hiddenOf(w.sheets[index]);
      if (!move && was && was.length === told.length && was.every((x, i) => x === told[i])) return;
      (move ? move.hidden ??= [] : hidden).push([index, ...told]);
    });
    if (cells.some(cell => cell[6] === null))
      return this.stop('a formula was entered or put back after rows, columns or worksheets had changed, and how it reads now is not known');
    const revision = w.revision, at = this.now(), {run, state} = this, stores = list.map(e => e.store);
    const returned = this.returned && stores.some(store => hasArrays(store));
    this.returned = false;
    this.queue = this.queue.then(() => run === this.run ? this.exchange({sheets, lines, cells, hidden, state, stores, returned}, revision, at) : undefined);
  }

  // Which cells every array fills in the state of the workbook that the session was last told of, as its reply lists them
  // ("arrays"): for an Undo or a Redo that comes back to that state.
  remember({arrays = []}) {
    const {state, stores} = this.told, {latest} = this;
    const list = arrays.length > MOST_ARRAYS ? arrays.filter(a => a.length > 5) : arrays, text = JSON.stringify(list);
    state.arrays = latest?.text === text && latest.stores.length === stores.length && latest.stores.every((store, i) => store === stores[i]) ? latest.arrays :
      list.map(a => ({store: stores[a[0]], column: a[1], row: a[2], columns: a[3], rows: a[4], wanted: a.length > 5}));
    this.latest = {text, stores, arrays: state.arrays};
  }

  async ask(request) {
    const text = JSON.stringify(request), sentAt = this.now();
    const answer = await this.send(text);
    const receivedAt = this.now(), reply = JSON.parse(answer.reply);
    return {reply, bytes: answer.reply.length, hostMs: answer.hostMs, roundTripMs: receivedAt - sentAt, parseMs: this.now() - receivedAt, sentAt};
  }

  async exchange({sheets, lines, cells, hidden = [], state, stores, returned}, revision, at) {
    if (!this.active) return;
    // One page can be loaded again while the host is applying part of a change.
    // Finish a change overtaken by another edit, never one from a different session.
    const {run} = this;
    const requests = [];
    if (sheets) requests.push([sheets, 'the worksheets']);
    for (const line of lines) requests.push([line, 'rows or columns']);
    // Every earlier answer is in by now, so a state that Undo or Redo has come back to has its ranges.
    const holders = returned ? (state.arrays ?? []).map(({store, column, row, columns, rows}) => [stores.indexOf(store), column, row, columns, rows]).filter(([s]) => s >= 0) : [];
    // With nothing else to say, an empty list of cells still asks what was worked out.
    if (cells.length || hidden.length || holders.length || !requests.length)
      requests.push([{action: 'edit', cells, ...(hidden.length ? {hidden} : {}), ...(holders.length ? {holders} : {})}, 'an edit']);
    const moves = requests.filter(([request]) => request.action !== 'edit').length;
    const timing = {sent: cells.length, calculated: 0, results: 0, bytes: 0, engineMs: 0, writeMs: 0, hostMs: 0, roundTripMs: 0, parseMs: 0, queuedMs: 0,
      ...(moves ? {moves} : {})};
    let last;
    for (const [request, what] of requests) {
      let answer;
      try { answer = await this.ask(request); }
      catch (e) {
        if (run === this.run) this.stop('the session did not answer: ' + (e?.message ?? e));
        return;
      }
      if (run !== this.run || !this.active) return;
      const {reply} = answer;
      if (reply.error) return this.stop(`the session refused ${what}: ${reply.error}`);
      if (!last) timing.queuedMs = answer.sentAt - at;
      timing.calculated += reply.calculated; timing.results += resultCount(reply); timing.bytes += answer.bytes;
      timing.engineMs += reply.ms.apply + reply.ms.calculate; timing.writeMs += reply.ms.write;
      timing.hostMs += answer.hostMs; timing.roundTripMs += answer.roundTripMs; timing.parseMs += answer.parseMs;
      last = reply;
    }
    this.timings.set(revision, timing);
    if (this.timings.size > 64) this.timings.delete(this.timings.keys().next().value);
    this.told = {state, stores};
    this.remember(last);
    this.answered = revision;
    // One answer at a time: the next change is not sent until the calculator has taken this one in, or left it out.
    // After a move a result may stand in another cell than the one a reply names: everything is fetched then.
    return this.decider?.answered(revision, moves ? null : last, moves > 0);
  }
}

// The session for a page inside the app, or null where there is no app to ask (the page alone, in a test). `snapshot`
// stores typed column records with the app and resolves to {id} (main.tsx, postSnapshot).
export function hostFormulaSession(workbook, snapshot) {
  const channel = globalThis.webkit?.messageHandlers?.statsDirectFormula;
  if (!channel) return null;
  const session = new FormulaSession(workbook, request => channel.postMessage({request}),
    entry => { channel.postMessage({log: JSON.stringify(entry)}).catch(() => {}); });
  session.open = async values => {
    const {run} = session, stored = await snapshot(values);
    // The host replaces its current session when it receives an open message.
    if (run === session.run) return channel.postMessage({open: stored.id});
  };
  globalThis.statsDirectFormulaSession = session;
  return session;
}
