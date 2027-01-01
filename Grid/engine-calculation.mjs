// The results of the worksheet page's formulas. Nothing is calculated in the page: every result comes from the app's
// formula session (FormulaEngine/StatsDirect.Formulas, through FullEngine/WorkbookFormulaSession.cs), which
// formula-session.mjs tells of
// each change the user makes. This module takes the session's results into the worksheet stores, with the marks the
// grid, Copy, Save and the analyses already go by:
//   a result the engine vouches for is the cell's value, and may be used;
//   a result for viewing only is marked ≈ and held back from every use (calcPreview, calcErrors '#SHEET!'), with the
//     reason in calcWarnings: 'saved' (the file's own result, which nothing here has confirmed), 'held' (on hold: it
//     differed from the file, or was on hold when the workbook was saved) or 'unchecked' (worked out here by a
//     function that is not on the checked list, from such a result, or by an array formula that fills cells which
//     another one wants as well);
//   an error shows as the error, and a formula that is not calculated here as #UNSUPPORTED!;
//   the cells an array formula fills are the formula's own: they take no typing and are not saved as values.
// The page and the session must hold the same workbook, and nothing is shown on trust: each answer is checked against
// what the page holds (how many formulas there are, that every formula has its result, that every result lies in a
// formula's cell or in the range of an array, that every cell of such a range has its result). Where they differ, where
// the session can no longer follow the page, or where it gives no answer, every result goes on hold with the reason,
// until the workbook is saved and opened again. Where a workbook has no session (the engine declines workbooks that
// count their dates from 1904, and those whose references need Excel), nothing can verify the file's saved results.
// The same hold applies even before the first edit and after Undo.
import {kindIndex, columnName} from './store.mjs';
import {hiddenAxes} from './analysis-visibility.mjs';
import {blockNumbers, spelling, pageResult, compareValues} from './formula-session.mjs';

const ROWS = 1048576, COLS = 16384;
const BLANK = 0, NUMBER = kindIndex('number'), TEXT = kindIndex('text'), BOOLEAN = kindIndex('boolean'), ERROR = kindIndex('error');
const NOT_CALCULATED = '#UNSUPPORTED!';
// The marks of results. calcRewrites (formulas as they read after rows or columns moved) is kept apart: applyFormulaTexts.
const MARKS = ['calcErrors', 'calcPreview', 'calcWarnings'];
// After rows, columns or worksheets changed, the formulas are shown as they read now, for up to this many of them.
// Beyond it the formula bar shows each formula as the file had it (a known gap: FormulaEngine/README.md).
const FORMULA_TEXTS_UP_TO = 250000;
// The most results on hold that the review lists, beside the differences the session kept from opening.
const HOLDS_LISTED = 200;

const cellName = (sheet, c, r) => sheet.name + '!' + columnName(c) + (r + 1);
const formulaCount = sheets => sheets.reduce((total, {store}) => store.cols.reduce((n, col) => n + col.formula.size, total), 0);

// One result into its cell. `value`: a number, a text, true or false, {e: an error's text}, or null for none.
function put(store, col, c, r, value, preview, saved, held, tally) {
  tally.results++;
  const error = value !== null && typeof value === 'object' ? value.e : undefined;
  if (error === undefined && !preview && !held) {
    if (store.calcErrors.size) { const id = c + ',' + r; store.calcErrors.delete(id); store.calcPreview.delete(id); store.calcWarnings.delete(id); }
    if (typeof value === 'number') {
      // The format of its cell alone says whether a number is a date or a time, as when the workbook is opened again.
      const format = store.formats.size || store.fileFormats?.size ? store.numberFormatAt(c, r) : undefined;
      const read = format === undefined || format === 'General' ? null : store.readNumber(value, format);
      if (read) col.write(r, read.kind, value, read.text); else col.write(r, NUMBER, value, '');
    }
    else if (typeof value === 'string') col.write(r, value ? TEXT : BLANK, NaN, value);
    else if (typeof value === 'boolean') col.write(r, BOOLEAN, NaN, value ? 'TRUE' : 'FALSE');
    else if (value === null || value === undefined) col.write(r, BLANK, NaN, '');
    else throw new Error('a result that is not a value');
    return;
  }
  const id = c + ',' + r;
  if (held) tally.held++;
  if (error !== undefined) {
    if (typeof error !== 'string' || !error.startsWith('#')) throw new Error('a result that is not a value');
    // An error is shown as what it is: Excel's own, or the engine's word for a ring or for a formula it does not calculate.
    // A hold carried through Save and reopen still applies to the formula when it now gives an error.
    // Keep that restriction independently of the value shown, also for an unverified saved error.
    store.calcPreview.delete(id);
    if (held || saved) store.calcWarnings.set(id, held ? 'held' : 'saved');
    else store.calcWarnings.delete(id);
    store.calcErrors.set(id, error);
    col.write(r, ERROR, NaN, error);
    tally.errors++;
    return;
  }
  if (value !== null && value !== undefined && !['number', 'string', 'boolean'].includes(typeof value)) throw new Error('a result that is not a value');
  // For viewing only: the value is kept beside the cell, which itself holds nothing an analysis could take.
  store.calcPreview.set(id, value ?? '');
  store.calcWarnings.set(id, held ? 'held' : saved ? 'saved' : 'unchecked');
  store.calcErrors.set(id, '#SHEET!');
  col.write(r, ERROR, NaN, '#SHEET!');
  tally.previews++;
}

// Whether a place in a block carries a mark, asked for places in rising order: `stretches` holds the first and the last
// place of each stretch of marked cells, in order.
const marked = stretches => {
  if (!stretches?.length) return () => false;
  let k = 0;
  return i => { while (k < stretches.length && stretches[k + 1] < i) k += 2; return k < stretches.length && stretches[k] <= i; };
};

// Every result of a reply of the session, one by one: `cells` and `blocks` as ReaderJson writes them in the engine
// (WriteCell, WriteBlock). A reply that does not hold what it says is an error: nothing is shown on a guess.
function eachResult(sheets, reply, one) {
  const place = (s, c, r) => {
    if (!Number.isInteger(s) || !sheets[s] || !Number.isInteger(c) || c < 0 || c >= COLS || !Number.isInteger(r) || r < 0 || r >= ROWS)
      throw new Error('a result for a cell that is not on a worksheet');
  };
  // A cell says what kind of value it gives by the name it gives it under, and the value must be of that kind.
  const valueOf = cell => {
    const [name, kind] = 'n' in cell ? ['n', 'number'] : 't' in cell ? ['t', 'string'] : 'b' in cell ? ['b', 'boolean'] : 'e' in cell ? ['e', 'string'] : [];
    if (!name) return null;
    if (typeof cell[name] !== kind) throw new Error('a result that is not a value');
    return name === 'e' ? {e: cell.e} : cell[name];
  };
  for (const cell of reply.cells ?? []) {
    place(cell.s, cell.c, cell.r);
    one(cell.s, cell.c, cell.r, valueOf(cell), cell.preview === true, cell.saved === true, cell.held === true);
  }
  for (const block of reply.blocks ?? []) {
    const {s, c, r, n} = block, preview = marked(block.preview), saved = marked(block.saved), held = marked(block.held);
    const numbers = block.d === undefined ? null : blockNumbers(block.d), values = numbers ?? block.v, others = numbers ? block.x ?? [] : [];
    if (!Number.isInteger(n) || n < 1 || !values || values.length !== n || others.length % 2) throw new Error('a block of results does not hold what it says');
    place(s, c, r); place(s, c, r + n - 1);
    let next = 0;
    for (let i = 0; i < n; i++) {
      let value = values[i];
      if (next < others.length && others[next] === i) { value = others[next + 1]; next += 2; }
      one(s, c, r + i, value, preview(i), saved(i), held(i));
    }
    if (next !== others.length) throw new Error('a block of results names a cell that is not in it');
  }
}

// The ranges that array formulas fill, as a reply names them ([sheet, column, row, columns, rows]), by worksheet. Where another array
// formula wants some of the same cells, and has no room, its column and row follow; and after them a 1 where it only could want some,
// because how large its array is is not known here.
function arrayAreas(sheets, reply) {
  const areas = sheets.map(() => []);
  for (const a of reply.arrays ?? []) {
    const [s, c, r, cols, rows, column, row, possible] = a, contested = a.length > 5;
    if (![5, 7, 8].includes(a.length) || a.length === 8 && possible !== 1 || !a.every(Number.isInteger) || !sheets[s] || c < 0 || r < 0 || cols < 1 || rows < 1 || c + cols > COLS || r + rows > ROWS || cols * rows < 2 ||
        contested && !(column >= 0 && column < COLS && row >= 0 && row < ROWS))
      throw new Error('an array formula with a range that is not on a worksheet');
    areas[s].push({firstColumn: c, firstRow: r, lastColumn: c + cols - 1, lastRow: r + rows - 1, got: 0, ...contested && {rival: {column, row, possible: possible === 1}}});
  }
  return areas;
}
// The same ranges as one text: two replies that give the same text leave every array where it was.
const arraysText = reply => JSON.stringify(reply.arrays ?? []);

// The ranges whose empty cells an array formula may still fill, as a reply names them ([sheet, column, row, columns, rows, column of the
// formula or -1, size known]), into the stores (array-rooms.mjs), and the first IRR of several ranges ([sheet, column, row]).
function takeRooms(sheets, reply) {
  const rooms = sheets.map(() => []);
  for (const a of reply.rooms ?? []) {
    const [s, c, r, cols, rows, column, known] = a;
    if (a.length !== 7 || !a.every(Number.isInteger) || !sheets[s] || c < 0 || r < 0 || cols < 1 || rows < 1 || c + cols > COLS || r + rows > ROWS || column < -1 || column > c)
      throw new Error('an array formula with a range that is not on a worksheet');
    rooms[s].push({firstColumn: c, firstRow: r, lastColumn: c + cols - 1, lastRow: r + rows - 1, column, known: known === 1});
  }
  const [rated, ...at] = reply.rates ?? [];
  sheets.forEach(({store}, s) => {
    store.calculationRooms = rooms[s].length ? rooms[s] : null;
    store.severalRates = s === rated ? at : null;
    // An array on hold can extend a selected column or row when the user accepts the calculation,
    // even if its anchor is visible in another column or row outside the selection.
    // Keep the uncertain ranges of those formulas for readers that infer the extent of the data.
    // The session may combine several ranges in a column, or give -1 for more than one source.
    store.reviewRooms = null;
    if (!store.calculationRooms || !store.calcErrors?.size) return;
    // The hold can be on an input of the array, and an error saved by Excel has no preview warning.
    const axes = hiddenAxes(store), held = new Set();
    for (const {firstColumn: c, firstRow: r, arrayKind} of store.formulaRegions)
      if (arrayKind === 'dynamic' && store.calcErrors.has(c + ',' + r))
        held.add(c);
    if (held.size) {
      const review = rooms[s].filter(a => !a.known && (a.column === -1 || held.has(a.column)));
      if (review.length) store.reviewRooms = {rooms: review, axes};
    }
  });
}

// Finds the range a cell lies in. Ranges of one worksheet never share a cell; two that do are an error.
function areaFinder(areas) {
  const byColumn = new Map();
  for (const a of areas) for (let c = a.firstColumn; c <= a.lastColumn; c++) {
    let spans = byColumn.get(c);
    if (!spans) byColumn.set(c, spans = []);
    spans.push(a);
  }
  for (const spans of byColumn.values()) {
    spans.sort((a, b) => a.firstRow - b.firstRow);
    for (let i = 1; i < spans.length; i++) if (spans[i].firstRow <= spans[i - 1].lastRow) throw new Error('two array formulas fill the same cell');
  }
  return (c, r) => {
    const spans = byColumn.get(c);
    if (!spans) return undefined;
    let lo = 0, hi = spans.length - 1;
    while (lo < hi) { const mid = (lo + hi + 1) >> 1; if (spans[mid].firstRow <= r) lo = mid; else hi = mid - 1; }
    const a = spans[lo];
    return a.firstRow <= r && r <= a.lastRow ? a : undefined;
  };
}

// The cells that arrays fill, other than the cells that hold their formulas: what GridStore.clearSpills empties before
// rows or columns move, and worksheet-shifts.mjs leaves out of what an Undo puts back. They are results, never input.
function filledCells(areas) {
  let count = 0;
  for (const a of areas) count += (a.lastColumn - a.firstColumn + 1) * (a.lastRow - a.firstRow + 1) - 1;
  return {
    length: count,
    *[Symbol.iterator]() {
      for (const a of areas) for (let c = a.firstColumn; c <= a.lastColumn; c++)
        for (let r = a.firstRow + (c === a.firstColumn ? 1 : 0); r <= a.lastRow; r++) yield [c, r];
    },
  };
}

// Every result of the workbook, as the session lists them ("all"), into the stores. What the engine filled before
// and fills no longer is emptied first; the ranges that arrays fill are set as the stores know them (read-only, and
// never saved as values). `moved`: rows or columns have moved since the results were last taken in.
// Throws where the reply and the page do not hold the same workbook; the stores are then partly written, and the
// caller puts every result on hold. Returns how many results there are, and how many of each standing.
export function applyAll(sheets, reply, moved = false) {
  const areas = arrayAreas(sheets, reply), tally = {results: 0, formulas: 0, previews: 0, held: 0, errors: 0};
  const finders = [], headed = [], emptied = [], contested = areas.some(list => list.some(a => a.rival));
  sheets.forEach((sheet, s) => {
    const {store} = sheet, list = areas[s];
    // The store drops this list itself, with the cells emptied, before rows or columns move (GridStore.clearSpills):
    // the places in it are always places as the worksheet stands.
    const pages = emptied[s] = store.emptySlots(store.calculationSlots ?? []);
    for (const key of MARKS) store[key] = new Map();
    store.calcRewrites ??= new Map();
    finders[s] = areaFinder(list);
    const heads = headed[s] = new Map(list.map(a => [a.firstColumn * ROWS + a.firstRow, a]));
    const kinds = new Map(store.formulaRegions.map(f => [f.firstColumn * ROWS + f.firstRow, f.arrayKind]));
    for (const a of list) a.arrayKind = kinds.get(a.firstColumn * ROWS + a.firstRow);
    // The ranges the file gives its array formulas. Their cells hold what the file saved, and the page takes no
    // typing in them. What the engine fills of them is written below; what it fills no longer is empty, which is right
    // only for a dynamic array (checked below, when the results are in).
    for (const f of store.formulaRegions) {
      if (!(f.lastRow >= f.firstRow && f.lastColumn >= f.firstColumn) || (f.lastRow === f.firstRow && f.lastColumn === f.firstColumn)) continue;
      const a = heads.get(f.firstColumn * ROWS + f.firstRow);
      if (a && f.arrayKind !== 'dynamic' && (a.lastColumn !== f.lastColumn || a.lastRow !== f.lastRow))
        throw new Error('the array formula at ' + cellName(sheet, f.firstColumn, f.firstRow) + ' does not fill the range the file names');
      const left = [];
      for (let c = f.firstColumn; c <= f.lastColumn; c++) for (let r = f.firstRow; r <= f.lastRow; r++)
        if ((c !== f.firstColumn || r !== f.firstRow) && !(a && c <= a.lastColumn && r <= a.lastRow)) left.push([c, r]);
      store.emptySlots(left, pages);
      if (a) a.file = f;
    }
    for (const a of list) {
      const f = a.file;
      for (let c = a.firstColumn; c <= a.lastColumn; c++) {
        const col = store.col(c), formulas = col.formula.size > 0;
        for (let r = a.firstRow + (c === a.firstColumn ? 1 : 0); r <= a.lastRow; r++) {
          // An array fills empty cells only. A cell of the range the file gave this formula still holds the file's value.
          if (formulas && col.formula.has(r)) throw new Error('an array fills ' + cellName(sheet, c, r) + ', which holds a formula in the page');
          if (!(f && c <= f.lastColumn && r <= f.lastRow) && col.kindAt(r) !== BLANK)
            throw new Error('an array fills ' + cellName(sheet, c, r) + ', which is not empty in the page');
        }
      }
    }
    store.calculationSlots = list.length ? filledCells(list) : null;
    store.calculationAreas = list.length ? list : null;
    store.arraysContested = contested;
    store.contestedRanges = contested ? list.filter(a => a.rival && !a.rival.possible && a.arrayKind === 'dynamic').map(({firstColumn, firstRow, lastColumn, lastRow}) =>
      ({firstColumn, firstRow, lastColumn, lastRow, formula: store.formula(firstColumn, firstRow)})) : null;
    store.fileArraysAwaited = null;
    store.showAreas();
    store.formulaIndex = null;
    store.localCalculation = true;
  });
  eachResult(sheets, reply, (s, c, r, value, preview, saved, held) => {
    const store = sheets[s].store, col = store.col(c);
    if (col.formula.has(r)) {
      tally.formulas++;
      // Neither worked out nor confirmed here: what stands in the cell is the file's (retireSettledArrays).
      if (store.savedSpills?.length && (saved || value?.e === NOT_CALCULATED)) (store.fileArraysAwaited ??= new Set()).add(c + ',' + r);
    }
    else {
      const a = finders[s](c, r);
      if (!a) throw new Error('a result for ' + cellName(sheets[s], c, r) + ', which holds no formula in the page');
      a.got++;
    }
    put(store, col, c, r, value, preview, saved, held, tally);
  });
  if (reply.count !== undefined && reply.count !== tally.results) throw new Error('fewer or more results than the session counted');
  const inPage = formulaCount(sheets);
  if (reply.formulas !== undefined && reply.formulas !== inPage) throw new Error('the page holds ' + inPage + ' formulas and the session ' + reply.formulas);
  if (tally.formulas !== inPage) throw new Error('the session gave results for ' + tally.formulas + ' of the page\'s ' + inPage + ' formulas');
  sheets.forEach((sheet, s) => {
    const {store} = sheet;
    // Only now, so that a page whose cells the results fill again is not given back and made anew.
    store.dropEmptyPages(emptied[s]);
    for (const a of areas[s]) if (a.got !== (a.lastColumn - a.firstColumn + 1) * (a.lastRow - a.firstRow + 1) - 1)
      throw new Error('the cells of the array at ' + cellName(sheet, a.firstColumn, a.firstRow) + ' did not all have a result');
    // A range of the file's that the engine fills nothing of: its cells were emptied above. That is right where a
    // dynamic array has been worked out and is one value or an error now. Anything else is a range the two do not
    // agree about, and its cells must not pass for empty ones.
    for (const f of store.formulaRegions) {
      if (!(f.lastRow >= f.firstRow && f.lastColumn >= f.firstColumn) || (f.lastRow === f.firstRow && f.lastColumn === f.firstColumn)) continue;
      if (headed[s].has(f.firstColumn * ROWS + f.firstRow)) continue;
      if (f.arrayKind !== 'dynamic' || store.calcErrors.get(f.firstColumn + ',' + f.firstRow) === NOT_CALCULATED)
        throw new Error('the session holds no range for the array formula at ' + cellName(sheet, f.firstColumn, f.firstRow));
    }
  });
  takeRooms(sheets, reply);
  return tally;
}

// The results an edit changed, as the session's reply to it lists them, into the stores. Only where every array
// formula fills the range it filled before (arraysText); otherwise everything is fetched and applied anew.
// The reply lists the cells the edit itself wrote as well, with what the session holds in them. Those are the page's
// own cells: nothing is written, and each must hold in the page what it holds in the session, or the results were
// worked out from something the worksheet does not show.
export function applyChanged(sheets, reply) {
  const tally = {results: 0, formulas: 0, previews: 0, held: 0, errors: 0, inputs: 0};
  const inPage = formulaCount(sheets);
  if (reply.formulas !== inPage) throw new Error('the page holds ' + inPage + ' formulas and the session ' + reply.formulas);
  eachResult(sheets, reply, (s, c, r, value, preview, saved, held) => {
    const store = sheets[s].store, col = store.cols[c];
    if (col?.formula.has(r) || store.formulaResult(c, r)) return put(store, store.col(c), c, r, value, preview, saved, held, tally);
    const error = value !== null && typeof value === 'object' ? value.e : undefined, page = pageResult(store, c, r);
    if (preview || held || page.state !== 'ok' || compareValues(error === undefined ? value : {error}, page.value) === 'differ')
      throw new Error('the session holds ' + shownValue(value) + ' in ' + cellName(sheets[s], c, r) + ', which is not what the page holds');
    tally.inputs++;
  });
  takeRooms(sheets, reply);
  return tally;
}

// The dynamic arrays of a worksheet that came with the file give their cells up to the engine once it has worked them out
// (GridStore.retireSavedArrays): the formula can then be edited, and the cells an array does not fill can be typed into.
// All of a worksheet's or none: with one array of which only the file's results are known the file's ranges stay as they are.
// A result for viewing only is worked out, and so are an error and one on hold of which the file has no value: a workbook saved
// here holds the ranges of its arrays without their results. True when any worksheet changed, and the results must be written again.
function retireSettledArrays(sheets) {
  let any = false;
  for (const {store} of sheets) {
    if (!store.formulaAuthoring || !store.savedSpills?.length || store.engineRetired) continue;
    if (store.savedSpills.some(f => store.fileArraysAwaited?.has(f.firstColumn + ',' + f.firstRow))) continue;
    store.engineRetired = true;
    try { store.retireSavedArrays(); any = true; } catch { /* a file that is not as it should be keeps its ranges */ }
  }
  return any;
}

// The formulas as they read now, once rows, columns or worksheets have changed. `reply`: the session's "formulas". The page
// keeps each formula of the file's as the file had it, and where it reads differently now, this goes beside it
// (calcRewrites, for the formula bar). A formula typed here is kept as it reads, so the new text takes the place of the old.
export function applyFormulaTexts(sheets, reply) {
  const typed = new Map();
  for (const {store} of sheets) { store.calcRewrites = new Map(); store.formulaTextsUnknown = false; }
  for (const [s, c, r, text] of reply.formulas ?? []) {
    const store = sheets[s]?.store, page = store?.cols[c]?.formula.get(r), key = c + ',' + r;
    if (typeof text !== 'string' || page === undefined || page === null || page === '=') continue;
    const wire = store.authoredFormulas?.get(key);
    if (wire) store.staleTexts.delete(key);
    if (spelling(text) === spelling(page)) continue;
    const body = text.replace(/^=/, '');
    if (!wire) { store.calcRewrites.set(key, body); continue; }
    if (!typed.has(store)) typed.set(store, new Map(store.authoredFormulas));
    typed.get(store).set(key, (wire.startsWith('~D~') ? '~D~' : '') + body);
  }
  for (const [store, formulas] of typed) store.retype(formulas);
}
// The formulas typed here, as the session's "formulas" request names cells.
const typedCells = sheets => sheets.flatMap(({store}, s) => [...store.authoredFormulas ?? []]
  .filter(([, wire]) => wire !== '~C~').map(([key]) => [s, ...key.split(',').map(Number), 0]));

const textsMoved = w => !!w.usedSheetRemoved || w.sheets.some(s => s.store.shifts?.length || s.renamed || (s.sourceName && s.name !== s.sourceName));

// The formulas as they read now cannot be had (too many to fetch, results on hold, no session). The page keeps each
// formula as the file had it, so once rows, columns or worksheets have changed the formula bar says that the text
// is not shown (store.formulaTextsUnknown), never a text from before the change.
function textsNotFetched(w) {
  const unknown = textsMoved(w);
  for (const {store} of w.sheets) { store.calcRewrites = new Map(); store.formulaTextsUnknown = unknown; }
}
const shownValue = v => v === null || v === undefined ? '' : typeof v === 'object' ? String(v.e) : typeof v === 'boolean' ? (v ? 'TRUE' : 'FALSE') : String(v);
const plural = (n, one, many) => n === 1 ? one : n.toLocaleString() + many;
const REOPEN = ' Save the workbook and open it again to calculate.';

// What the user is told when every result goes on hold, for the reasons formula-session.mjs and this module give.
function plainReason(reason) {
  const text = String(reason ?? '');
  if (text.startsWith('cells were moved within')) return 'Cells were moved within their rows or columns, which the formula engine does not follow yet.' + REOPEN;
  if (text.startsWith('a formula was entered or put back')) return 'A formula was put back after rows, columns or worksheets had changed, and how it reads now is not known.' + REOPEN;
  if (text.startsWith('no session could be opened')) return 'The formula engine could not start (' + text.slice(text.indexOf(':') + 2) + ').';
  if (text.startsWith('one step moved') || text.startsWith('worksheets and rows') || text.startsWith('cells were changed and then taken out') ||
      text.startsWith('cells of a worksheet') || text.startsWith('rows or columns of a worksheet'))
    return 'The worksheet changed in a way the formula engine does not follow yet.' + REOPEN;
  if (text.startsWith('the session was changed before')) return 'This worksheet was loaded again after the workbook had been edited.' + REOPEN;
  if (text.startsWith('the results could not be shown')) return 'The formula engine and the worksheet do not hold the same workbook (' + text.slice(text.indexOf(':') + 2) + ').' + REOPEN;
  return 'The formula engine stopped (' + text + ').' + REOPEN;
}

// The page's calculator: what the page asks about its formula results (main.tsx, workbook.mjs, CalculationReview.tsx).
export class EngineCalculation {
  constructor(w, notify, session) {
    this.w = w; this.notify = notify; this.session = session;
    this.document = 0; this.metadata = {}; this.state = {status: 'idle'};
    this.reset();
    session.decider = this;
  }
  // The results last shown stay on screen while the session works out the next ones (milliseconds, as a rule). They
  // are held back from every use meanwhile (store.formulasStale).
  get showsLast() { return this.shown && this.state.status === 'pending'; }
  reset() {
    // off: the workbook has no session, and why (a text, perhaps empty). problem: why every result is on hold.
    this.off = null; this.problem = null; this.shown = false;
    // behind: the stores do not hold the session's results for the state before the latest change (nothing applied
    // yet, or an answer that came too late was left out), so the next answer cannot be applied as a change.
    this.behind = true; this.moved = false; this.arrays = null; this.review = null; this.opening = null; this.last = null;
    // holds: the formulas on hold and those released, as the session last listed them. hadHolds: the workbook came
    // with results on hold. A hold arises at opening only, but a formula on hold can leave with its row or column and
    // come back with an Undo: once there were any, the session is asked after every answer.
    this.holds = null; this.hadHolds = false;
  }

  // A workbook has been loaded, and the session has just been told of it (WorkbookStore.load).
  load(metadata) {
    this.metadata = metadata ?? {};
    this.document++;
    this.reset();
    const {w, session} = this;
    if (!session.info) {
      this.off = session.declined ?? '';
      if (w.formulaCount || w.sheets.some(({store}) => store.formulaRegions.length || store.cols.some(col => col.formula.size)))
        return this.hold('The formulas of this workbook are not calculated here.' + (this.off ? ' ' + this.off : ''));
      this.state = {status: 'idle', generation: this.document};
      return;
    }
    this.opening = w.revision;
    this.wait();
  }
  // The session is being opened for a workbook that had none (FormulaSession.begin). Its first answer brings every result.
  begin() {
    this.document++;
    this.reset();
    for (const {store} of this.w.sheets) { store.calcRewrites = new Map(); store.formulaTextsUnknown = false; }
  }
  wait() {
    for (const {store} of this.w.sheets) { store.localCalculation = true; store.formulasStale = true; }
    // The line under the grid keeps what it said: an answer comes in milliseconds, and the line would only flicker.
    this.state = {status: 'pending', generation: this.document, message: this.shown && this.state.message ? this.state.message : 'Calculating…'};
  }
  hold(reason = this.problem) {
    for (const {store} of this.w.sheets) {
      store.localCalculation = true; store.formulasStale = true;
      // Without authoring there is no callback to tell readers that waiting will not help.
      if (this.off !== null) store.formulaHold ??= () => this.state.message;
    }
    textsNotFetched(this.w);
    this.state = {status: 'blocked', generation: this.document, message: 'Formula results are on hold. ' + reason};
  }

  // The workbook has changed (WorkbookStore.changed, after the session has been told).
  calculate() {
    const {w} = this;
    if (this.off !== null) {
      // Restoring an input cannot verify cached answers that were already unverified on opening.
      const changed = this.state.status === 'blocked' || w.resultsChanged();
      for (const sheet of w.sheets) sheet.store.formulasStale = changed;
      textsNotFetched(w);
      return;
    }
    if (this.problem) return this.hold();
    // The answer to the change just sent is on its way (answered).
    this.wait();
  }

  // The session can no longer follow the page (FormulaSession.stop).
  stopped(reason) {
    if (this.off !== null || this.problem) return;
    this.problem = plainReason(reason);
    this.hold();
    this.notify();
  }

  // The session has answered for the workbook as it stood at `revision` (FormulaSession, one answer at a time):
  // `changed` is its reply to an edit of cells, listing the results that changed, or null when everything must be
  // fetched (opening, rows, columns or worksheets changed, holds released). `moved`: rows or columns moved.
  async answered(revision, changed, moved = false) {
    const {w, session} = this, document = this.document, run = session.run;
    const sameSession = () => document === this.document && session === this.session && run === session.run;
    if (moved) this.moved = true;
    const current = () => sameSession() && this.off === null && !this.problem && revision === w.revision && session.answered === revision;
    if (!current()) { this.behind = true; return; }
    const started = session.now();
    let whole = false, fetchMs = 0, results;
    try {
      // Where the page has emptied the cells of arrays (GridStore.clearSpills), a list of changes does not fill them again.
      const filled = w.sheets.reduce((n, {store}) => n + (store.calculationAreas?.length ?? 0), 0);
      if (changed && !this.behind && !this.moved && arraysText(changed) === this.arrays && filled === (changed.arrays?.length ?? 0)) results = applyChanged(w.sheets, changed).results;
      else {
        whole = true;
        this.behind = true;
        const answer = await session.ask({action: 'all'});
        if (!sameSession()) return;
        if (answer.reply.error) throw new Error(answer.reply.error);
        session.remember(answer.reply);
        fetchMs = answer.roundTripMs + answer.parseMs;
        if (!current()) return;
        results = applyAll(w.sheets, answer.reply, this.moved).results;
        if (retireSettledArrays(w.sheets)) applyAll(w.sheets, answer.reply);
        this.arrays = arraysText(answer.reply);
        if (this.moved) {
          // Rows, columns or worksheets changed: the formulas read differently now, or (everything taken back) as
          // the file had them again. The formulas typed here are asked for in any case.
          const every = textsMoved(w) && w.formulaCells <= FORMULA_TEXTS_UP_TO, typed = every ? null : typedCells(w.sheets);
          if (every || typed.length) {
            const texts = await session.ask(every ? {action: 'formulas', limit: FORMULA_TEXTS_UP_TO} : {action: 'formulas', limit: typed.length, cells: typed});
            if (!sameSession()) return;
            if (texts.reply.error) throw new Error(texts.reply.error);
            fetchMs += texts.roundTripMs + texts.parseMs;
            if (!current()) return;
            applyFormulaTexts(w.sheets, texts.reply);
          }
          if (!every) textsNotFetched(w);
          if (w.textsAwaited) throw new Error('the session did not say how every formula typed here reads now');
        }
        this.moved = false;
        this.behind = false;
      }
      // Where the formulas on hold stand now, for the review and for a save.
      if (this.holds === null || this.hadHolds) {
        const answer = await session.ask({action: 'holds'});
        if (!sameSession()) return;
        if (answer.reply.error) throw new Error(answer.reply.error);
        if (!current()) { this.behind = true; return; }
        const {held, released} = answer.reply;
        if (!Array.isArray(held) || !Array.isArray(released)) throw new Error('the session did not list its holds');
        this.holds = {held, released};
        if (held.length || released.length) this.hadHolds = true;
      }
    } catch (e) {
      // The stores may hold part of an answer: nothing of it is used (stopped puts every result on hold).
      if (!sameSession()) return;
      return session.stop('the results could not be shown: ' + (e?.message ?? e));
    }
    this.last = {revision, whole, results, fetchMs, applyMs: session.now() - started - fetchMs};
    // `results`: what was written into the page; `answered`: the results the session's answer to the step listed.
    const timing = session.timings.get(revision) ?? {};
    session.note({event: 'shown', ...timing, ...this.last, ...('results' in timing ? {answered: timing.results} : {})});
    this.publish();
  }

  publish() {
    const {w} = this;
    this.shown = true;
    let previews = 0, marks = 0;
    for (const {store} of w.sheets) {
      store.formulasStale = false;
      if (!this.holds.held.length) store.reviewRooms = null;
      previews += store.calcPreview?.size ?? 0; marks += store.calcErrors?.size ?? 0;
    }
    const errors = marks - previews, held = this.holds.held.length, generation = this.document;
    const notes = [];
    if (previews) notes.push(plural(previews, '1 result is', ' results are') + ' marked ≈: for viewing only, not for analysis (select one to see why)');
    if (errors) notes.push(plural(errors, '1 cell shows', ' cells show') + ' an error or a formula that is not calculated here');
    if (held) {
      this.review ??= this.reviewList();
      const carried = this.review.differences.every(d => d.carried);
      this.state = {status: 'review', generation, errors, message: (carried
        ? plural(held, '1 result was', ' results were') + ' on hold when this workbook was saved, and ' + (held === 1 ? 'is' : 'are') + ' still on hold.'
        : plural(held, '1 saved result differs', ' saved results differ') + ' from the result worked out here and ' + (held === 1 ? 'is' : 'are') + ' on hold.') +
        (errors ? ' ' + notes[notes.length - 1] + '.' : '')};
    } else {
      this.review = null; this.opening = null;
      const manual = this.metadata.mode === 'manual' ? ' · Excel manual mode retained' : '';
      this.state = !w.formulaCells && !marks ? {status: 'idle', generation}
        : {status: errors ? 'issues' : 'ready', generation, errors, message: notes.length ? notes.join(' · ') + '.' : 'Calculated' + manual};
    }
    this.notify();
  }

  // What the review shows: the differences the session kept from opening, each with the file's value and the value
  // worked out here, and the results that came on hold without a value of the file's. Made once, at opening, when
  // the places the session kept still name the cells.
  reviewList() {
    const {w, session} = this;
    const differences = [], listed = new Set();
    for (const [s, c, r, saved, local, x = c, y = r] of session.info?.differ ?? []) {
      if (!w.sheets[s]) continue;
      listed.add(s + ':' + c + ',' + r);
      // The hold belongs to the formula, but the pair of values can be from a child.
      const cell = cellName(w.sheets[s], x, y) + (c === x && r === y ? '' : ' (array at ' + columnName(c) + (r + 1) + ')');
      const sameText = typeof saved !== typeof local && shownValue(saved) === shownValue(local);
      const display = value => sameText && typeof value === 'string' ? JSON.stringify(value) : shownValue(value);
      differences.push({cell, previous: display(saved), local: display(local), held: false});
    }
    let carried = 0;
    for (const [s, c, r] of this.holds.held) {
      if (carried >= HOLDS_LISTED) break;
      if (!w.sheets[s] || listed.has(s + ':' + c + ',' + r)) continue;
      const store = w.sheets[s].store, id = c + ',' + r;
      differences.push({cell: cellName(w.sheets[s], c, r), previous: null, carried: true, held: false,
        local: shownValue(store.calcPreview?.has(id) ? store.calcPreview.get(id) : store.cols[c]?.get(r))});
      carried++;
    }
    return {differences};
  }

  // "Use StatsDirect's results": every result comes off hold and is worked out here. The choice is for the session; a save
  // still carries the holds (holdsForSave).
  accept(generation) {
    if (this.state.status !== 'review' || generation !== this.state.generation || this.off !== null || this.problem) return false;
    const {w, session} = this, document = this.document, run = session.run;
    const sameSession = () => document === this.document && session === this.session && run === session.run;
    // What was read before no longer stands (WorkbookStore.contentRevision).
    w.acceptances++;
    this.wait();
    this.notify();
    session.queue = session.queue.then(async () => {
      if (!sameSession() || this.problem) return;
      try {
        const answer = await session.ask({action: 'release'});
        if (!sameSession()) return;
        if (answer.reply.error) throw new Error(answer.reply.error);
        session.remember(answer.reply);
      } catch (e) {
        if (sameSession()) session.stop('the results on hold could not be released: ' + (e?.message ?? e));
        return;
      }
      // Everything is fetched: the results that were on hold, and all that read one. A change made meanwhile is on
      // its way to the session, and its answer brings the results.
      this.behind = true;
      await this.answered(w.revision, null);
    });
    return true;
  }

  // The first cell whose IRR takes several ranges as the cells stand now, as Data!E1. Excel for Mac may close when it opens a workbook with one, and the app says so
  // after a save (Sources/ExcelHost.swift). Those that take several whatever the cells hold are found in the file too (FullEngine/WorkbookTabs.cs, SeveralRates).
  severalRates() {
    const sheet = this.off === null ? this.w.sheets.find(s => s.store.severalRates) : undefined;
    return sheet && cellName(sheet, ...sheet.store.severalRates);
  }

  // What a save must carry so that a hold outlasts it (main.tsx, excelSnapshot): per worksheet, the formulas on hold
  // and those the user released for this session, where they stand now. The host marks them in the file, and they
  // come back on hold when the workbook is opened again. Where they stand is known from the session's last answer;
  // when that is not the workbook as it is now and there were any, every formula is marked: a save never loses a hold.
  // Beside them go the ranges that the dynamic arrays fill, once the results are in. The file names each array's range, and of two that
  // want the same cells the one whose range holds them has them when the file is opened again, here and in Excel (measured in Excel for
  // Windows 16.0.20625, 29 December 2026). A range that is not known to stand is not named: the array has its own cell there alone. But of
  // two that want the same cells the one that had them last is named also without results, so that a save never hands them to the other.
  holdsForSave() {
    if (this.off !== null) return undefined;
    const {w, session} = this, stand = !this.problem && !this.behind && !w.sheets.some(({store}) => store.formulasStale);
    const lists = w.sheets.map(({name, store}) => {
      const arrays = (stand ? (store.calculationAreas ?? []).filter(a => a.arrayKind === 'dynamic') : store.contestedStill())
        .map(a => [a.firstColumn, a.firstRow, a.lastColumn - a.firstColumn + 1, a.lastRow - a.firstRow + 1]);
      return {name, errors: [], results: [], ...arrays.length && {arrays}};
    });
    const known = this.holds, none = known ? !this.hadHolds : session.info?.held === 0;
    if (none) return lists;
    if (!known || this.problem || this.behind || this.state.status === 'pending') {
      w.sheets.forEach(({store}, s) => store.cols.forEach((col, c) => { for (const r of col.formula.keys()) lists[s].results.push([c, r]); }));
      return lists;
    }
    for (const [s, c, r] of known.held) lists[s]?.results.push([c, r]);
    for (const [s, c, r] of known.released) lists[s]?.results.push([c, r]);
    return lists;
  }
}
