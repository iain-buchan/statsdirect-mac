import {parseNewEntry,editableDynamic,editableFormula,sameCopiedFormula} from './formula-entry.mjs';
import {checkSpillShift,projectedMerges,trackLegacy,retainedLayoutBytes,cellOrigin,formatOrigin} from './worksheet-shifts.mjs';
import {hiddenAxes, unavailableRow, firstIndex} from './analysis-visibility.mjs';
import {arrayRooms, everyColumn, meeting, roomAt, roomSpans} from './array-rooms.mjs';
import {NUMERIC, keepsDigits, pastedNumber, readEntry} from './typed-entry.mjs';
import {displayText, firstFigures, manyFigures, numberFormat, percentage, shownAsTime, timeKind, timeText} from './number-format.mjs';
import {dateSerial, durationDays, shownDuration} from './serial.mjs';
// Typed columnar worksheet store.
//
// Each column keeps its populated rows in 4,096-row chunks: a Float64Array of numeric values
// (NaN where the cell holds no canonical number), a Uint8Array of cell kinds and a Uint8Array
// of flags. Text that is not a canonical number lives in a sparse Map per column, formulas in
// another. A date or a time has a text and also a number, the one that Excel stores for it, where a
// file or a formula gave that. A numeric cell therefore costs about ten bytes, so a worksheet of Excel's full
// dimensions (1,048,576 rows by 16,384 columns) is bounded only by the data actually in it.
// The public surface used by the grid, the workbook, CSV, R data and the tutor is kept:
// get, apply, paste, undo/redo, paired, columnTitle, csv, usedRows, headerRow, excelRows,
// csvRows, formulasStale, columns and rows. Cell-level metadata is read through kind(),
// formula() and loaded() instead of a per-cell Map.
export const MAX_ROWS = 1048576,
  MAX_COLS = 16384;
export const CHUNK_BITS = 12,
  CHUNK = 1 << CHUNK_BITS,
  MASK = CHUNK - 1;
export const KINDS = ['blank', 'number', 'text', 'datetime', 'timespan', 'boolean', 'error'];
const KIND_INDEX = new Map(KINDS.map((k, i) => [k, i]));
const BLANK = 0, NUMBER = 1, TEXT = 2, DATE = 3, TIME = 4, ERROR = 6;
const isTime = kind => kind === DATE || kind === TIME;
export function kindIndex(name) { return KIND_INDEX.get(name) ?? TEXT; }
const LOADED = 1, MODIFIED = 2;
// Sort, Fill and a typed paste can move e.g. a date onto the address of a text cell.
// The original is still needed for Excel's change list. Keep the moved kind separately
// in the high bits of the cell flags, which already travel with row and column shifts.
const INPUT_SHIFT = 2;
// The snapshot extra the loader writes for a formula whose saved result is empty text, exactly as WorkbookIO.cs writes it.
const SAVED_EMPTY_TEXT = '{"savedEmpty":true}', SAVED_EMPTY = Object.freeze({savedEmpty: true});
// The largest CSV or TSV file StatsDirect opens (Sources/CSVFileIO.swift maximumBytes), counted with its byte-order mark.
export const CSV_FILE_LIMIT = 50 * 1024 * 1024;
// Bytes of a string in UTF-8: a surrogate pair is four bytes, two for each half.
const NON_ASCII = /[^\x00-\x7f]/;
export function utf8Length(text) {
  if (!NON_ASCII.test(text)) return text.length;
  let bytes = text.length;
  for (let i = 0; i < text.length; i++) {
    const code = text.charCodeAt(i);
    if (code >= 0x800 && (code < 0xD800 || code > 0xDFFF)) bytes += 2; else if (code >= 0x80) bytes += 1;
  }
  return bytes;
}
const NO_FORMULA_SPANS = [];
const UNDO_STEPS = 50,
  UNDO_BYTES = 256 * 1024 * 1024;
const DATETIME = /^\d{4}-\d{2}-\d{2}(?:[ T]\d{2}:\d{2}(?::\d{2}(?:\.\d+)?)?)?$/,
  TIMESPAN = /^-?(?:\d+\.)?\d{2}:\d{2}:\d{2}(?:\.\d+)?$/,
  BOOLEAN = /^(true|false)$/i,
  MIDNIGHT = /[ T]00:00:00$/;
// The format by which an entry is read in a cell that holds a date or a duration, where the cell's own is not known, and that a cell takes
// where its own would make something else of such a value.
const VALUE_FORMAT = {datetime: 'm/d/yy h:mm', timespan: '[h]:mm:ss'};
const valueFormat = (kind, text) => kind === NUMBER ? 'General' : kind === DATE && !text.replace(MIDNIGHT, '').includes(':') ? 'mm-dd-yy' : VALUE_FORMAT[KINDS[kind]];
// The formats that cells took with a typed value, and no other formatting (type).
export const valueFormats = new WeakSet();

export function columnName(index) {
  let s = '';
  for (let n = index + 1; n > 0; n = Math.floor((n - 1) / 26)) s = String.fromCharCode(65 + (n - 1) % 26) + s;
  return s;
}
// Spreadsheet-style delimited text (as pasted from Excel): quoted fields with doubled quotes,
// \r\n or \n or \r record ends. Returns rows of strings; scanDelimited below is the streaming form.
export function parseDelimited(text, delimiter = '\t') {
  const rows = [];
  let row = [];
  scanDelimited(text, delimiter, (c, r, field) => {
    while (rows.length <= r) { rows.push(row = []); }
    row = rows[r];
    while (row.length < c) row.push('');
    row[c] = field;
  });
  return rows;
}
// Walk delimited text once without materialising rows. emit(col, row, field) is called for
// every field, including empty ones, in document order. Returns the row and column counts.
export function scanDelimited(text, delimiter, emit) {
  let c = 0, r = 0, start = 0, cols = 0, field = null, quoted = false, any = false;
  const n = text.length;
  const finish = (value) => { emit(c, r, value); c++; if (c > cols) cols = c; any = true; };
  for (let i = 0; i < n; i++) {
    const ch = text[i];
    if (quoted) {
      if (ch === '"') {
        if (text[i + 1] === '"') { field += '"'; i++; }
        else quoted = false;
      } else field += ch;
      continue;
    }
    if (ch === '"') {
      // A quote opens a quoted field only at the field's start: within a field it is part of the text, so a label such as
      // Group "A" is kept whole rather than shortened to A (reliability audit A8).
      if (field === null ? i === start : field === '') { quoted = true; field = field ?? ''; }
      else if (field !== null) field += ch;
    } else if (ch === delimiter) {
      finish(field ?? text.slice(start, i)); field = null; start = i + 1;
    } else if (ch === '\n' || ch === '\r') {
      finish(field ?? text.slice(start, i)); field = null;
      if (ch === '\r' && text[i + 1] === '\n') i++;
      start = i + 1; r++; c = 0;
    } else if (field !== null) field += ch;
  }
  if (quoted) throw new Error('The pasted text has an unclosed quote.');
  const tail = field ?? text.slice(start);
  if (tail !== '' || c > 0) { finish(tail); r++; }
  else if (!any) r = 0;
  return {rows: r, cols};
}
// The text Copy puts on the clipboard: tab-separated fields, quoted where a field holds a tab, line break or quote, one line per
// row. A last row with nothing in it is ended explicitly, so a paste of the text covers every copied row and clears the cells
// under the empty one rather than leaving their old values (reliability audit A8).
// A result that is still on its way, or withheld because the calculation has stopped, is refused: it would be copied as an empty cell.
export function delimitedText(store, rows, cols) {
  const quote = v => /[\t\n\r"]/.test(v) ? '"' + v.replaceAll('"', '""') + '"' : v;
  if (store.localCalculation && store.formulasStale)
    for (const r of rows) for (const c of cols) if (store.formulaUnavailable(c, r)) throw new Error(store.whyUnusable(c, r));
  const lines = rows.map(r => cols.map(c => quote(store.plainText(c, r))).join('\t'));
  const text = lines.join('\n');
  return lines.length && lines[lines.length - 1] === '' ? text + '\n' : text;
}
export {firstIndex} from './analysis-visibility.mjs';
// Formula result regions (the loader's {firstRow, lastRow, firstColumn, lastColumn}, inclusive and zero-based, in the file's
// columns), indexed so that a cell is looked up in O(log n): the file's columns are cut wherever a region starts or ends, so
// that the same regions cover every column of a piece, and each piece keeps their rows as spans sorted by row, with
// overlapping or adjacent ones merged. A region adds itself to each piece it covers, so wide regions that share their
// columns, such as one array formula across each row, cost one piece.
function regionIndex(regions) {
  const cuts = [...new Set(regions.flatMap(r => [r.firstColumn, r.lastColumn + 1]))].sort((a, b) => a - b);
  const pieces = Array.from({length: Math.max(0, cuts.length - 1)}, () => []);
  for (const region of regions) {
    const end = firstIndex(cuts.length, i => cuts[i] > region.lastColumn);   // the cut after its last column
    for (let p = firstIndex(cuts.length, i => cuts[i] >= region.firstColumn); p < end; p++) pieces[p].push(region);
  }
  const spans = pieces.map(list => {
    const merged = [];
    for (const {firstRow, lastRow} of list.sort((a, b) => a.firstRow - b.firstRow)) {
      const last = merged.at(-1);
      if (last && firstRow <= last.lastRow + 1) { if (lastRow > last.lastRow) last.lastRow = lastRow; }
      else merged.push({firstRow, lastRow});
    }
    return merged;
  });
  return {regions, cuts, spans, byColumn: new Map()};
}
// Said of a cell or a worksheet whose results are on their way.
const CALCULATING = what => what + ' is still being calculated. Try again in a moment.';
// Excel may have another one there, and would then choose otherwise (FormulaEngine/StatsDirect.Formulas/Weighing.cs).
const DIGIT = 'or makes a choice by the last digit of a calculated number: use ROUND on that number.';
export function numeric(raw) {
  if (raw.trim() === '') return null;
  if (!NUMERIC.test(raw.trim())) throw new Error(`“${raw.slice(0, 30)}” is not a number.`);
  const n = Number(raw);
  if (!Number.isFinite(n)) throw new Error('Numbers must be finite.');
  return n;
}
// A number is stored as a double only when its text is the shortest round-trip form, so that
// get() returns exactly what was entered or imported ("1.50" and "0012" stay text).
function canonical(text) {
  if (text.length > 24 || !NUMERIC.test(text)) return NaN;
  const n = Number(text);
  return Number.isFinite(n) && String(n) === text ? n : NaN;
}
export function deriveKind(text, original) {
  if (original && original.text === text) return KIND_INDEX.get(original.kind) ?? TEXT;
  if (text === '') return BLANK;
  if (original?.kind === 'text') return TEXT;
  // Replace can make 1026-01-05 or 2026-13-05 of a date. That is a text, as it is when it is typed.
  if (original?.kind === 'datetime' && DATETIME.test(text) && dateSerial(text) !== null) return KIND_INDEX.get('datetime');
  if (original?.kind === 'timespan' && TIMESPAN.test(text) && durationDays(text) !== null) return KIND_INDEX.get('timespan');
  if (original?.kind === 'boolean' && BOOLEAN.test(text)) return KIND_INDEX.get('boolean');
  const trimmed = text.trim();
  return NUMERIC.test(trimmed) && Number.isFinite(Number(trimmed)) && !keepsDigits(trimmed) ? NUMBER : TEXT;
}
// The number that this text of a number, a date or a time stands for, and NaN for a cell of another kind or a date that Excel cannot hold.
function numberOf(kind, text, date1904) {
  return kind === NUMBER ? Number(text) : (kind === DATE ? dateSerial(text, date1904) : kind === TIME ? durationDays(text) : null) ?? NaN;
}
// Several changes of a worksheet's formats or comments as one, of which the later ones may change again what an earlier one did.
function together(...steps) {
  steps = steps.filter(Boolean);
  if (steps.length < 2) return steps[0] ?? null;
  return {bytes: steps.reduce((n, step) => n + step.bytes, 0), redo: () => { for (const step of steps) step.redo(); },
    undo: () => { for (const step of [...steps].reverse()) step.undo(); }, formats: steps.flatMap(step => step.formats ?? []),
    ...(steps.every(step => step.valueEdits) && {valueEdits: steps.flatMap(step => step.valueEdits)})};
}
// An array that shrinks can empty hundreds of thousands of cells: no call for each of them.
function emptyPage(ch) {
  for(let i=0;i<CHUNK;i++)if(ch.kind[i] || ch.flags[i])return false;
  return true;
}
export class Column {
  constructor() {
    this.chunks = new Map();
    this.text = new Map();
    this.formula = new Map();
    this.extra = new Map();
    this.count = 0;
    this.max = -1;
    this.maxDirty = false;
  }
  // Snapshot-only path for a contiguous block of typed numbers, optionally
  // with a title. Validate the complete block before touching the column.
  // A sheet edit must still take the ordinary history and flag path.
  loadNumbers(b) {
    const {rows,kinds,nums,texts,formulas,extras}=b, n=rows.length;
    if (n<256 || this.chunks.size || extras?.size || b.col>=MAX_COLS ||
        !(nums instanceof Float64Array) || nums.length!==n) return false;
    const first=kinds[0]===TEXT && texts.get(0) ? 1 : 0;
    if (texts.size!==first || rows[0]+n>MAX_ROWS) return false;
    for (let i=0;i<n;i++)
      if (rows[i]!==rows[0]+i || i>=first && (kinds[i]!==NUMBER || !Number.isFinite(nums[i]))) return false;
    if (first) {
      this.write(rows[0],TEXT,NaN,texts.get(0));
      this.setFlags(rows[0],LOADED);
    }
    for (let i=first;i<n;) {
      const r=rows[i], start=r&MASK, end=Math.min(n,i+CHUNK-start), ch=this.chunk(r,true);
      ch.num.set(nums.subarray(i,end),start);
      ch.kind.fill(NUMBER,start,start+end-i);
      ch.flags.fill(LOADED,start,start+end-i);
      i=end;
    }
    if (formulas) for (const [i,f] of formulas) if (i<n && f) this.formula.set(rows[i],f);
    this.count=n;
    this.max=rows[n-1];
    return true;
  }
  chunk(r, create) {
    const index = r >> CHUNK_BITS;
    let ch = this.chunks.get(index);
    if (!ch && create) {
      ch = {num: new Float64Array(CHUNK), kind: new Uint8Array(CHUNK), flags: new Uint8Array(CHUNK)};
      ch.num.fill(NaN);
      this.chunks.set(index, ch);
    }
    return ch;
  }
  kindAt(r) {
    const ch = this.chunks.get(r >> CHUNK_BITS);
    return ch ? ch.kind[r & MASK] : BLANK;
  }
  flagsAt(r) {
    const ch = this.chunks.get(r >> CHUNK_BITS);
    return ch ? ch.flags[r & MASK] : 0;
  }
  numAt(r) {
    const ch = this.chunks.get(r >> CHUNK_BITS);
    return ch ? ch.num[r & MASK] : NaN;
  }
  get(r) {
    const ch = this.chunks.get(r >> CHUNK_BITS);
    if (!ch) return '';
    const i = r & MASK, k = ch.kind[i];
    if (k === BLANK) return '';
    const n = ch.num[i];
    return k === NUMBER && !Number.isNaN(n) ? String(n) : this.text.get(r) ?? (k===ERROR?'#SHEET!':'');
  }
  // Write one cell: kind index, numeric value (NaN when text is stored) and text. A date and a time have a text, and a number where it is known.
  write(r, kind, num, text) {
    const ch = this.chunk(r, true), i = r & MASK, was = ch.kind[i] !== BLANK;
    if (kind === BLANK) {
      ch.kind[i] = BLANK; ch.num[i] = NaN; this.text.delete(r);
      if (was) { this.count--; if (r === this.max) this.maxDirty = true; }
      return;
    }
    ch.kind[i] = kind; ch.num[i] = num;
    if (kind === NUMBER && !Number.isNaN(num)) this.text.delete(r); else this.text.set(r, text);
    if (!was) this.count++;
    if (!this.maxDirty && r > this.max) this.max = r;
  }
  setFlags(r, flags) { this.chunk(r, true).flags[r & MASK] = flags; }
  used() {
    if (this.maxDirty) {
      this.max = -1;
      for (const index of [...this.chunks.keys()].sort((a, b) => b - a)) {
        const kind = this.chunks.get(index).kind;
        for (let i = CHUNK - 1; i >= 0; i--) if (kind[i] !== BLANK) { this.max = (index << CHUNK_BITS) + i; break; }
        if (this.max >= 0) break;
      }
      this.maxDirty = false;
    }
    return this.max + 1;
  }
  forEach(fn) {
    for (const index of [...this.chunks.keys()].sort((a, b) => a - b)) {
      const ch = this.chunks.get(index), base = index << CHUNK_BITS;
      for (let i = 0; i < CHUNK; i++) {
        const k = ch.kind[i];
        if (k === BLANK) { if (this.formula.has(base + i)) fn(base + i, '', BLANK); continue; }
        const n = ch.num[i], r = base + i;
        fn(r, k === NUMBER && !Number.isNaN(n) ? String(n) : this.text.get(r) ?? (k===ERROR?'#SHEET!':''), k);
      }
    }
  }
}

// Every edit of a page's workbook takes the next number, whichever worksheet it changes, so that Undo and Redo can go through them in
// order (WorkbookStore.undo). An edit undone before the latest edit can no longer be done again.
export const editHistory = {steps: 0, edited: 0};

// Whether formulas read differently after a step: rows, columns or cells move, or a worksheet comes, goes or takes another name.
const rewords = step => !!(step.inserts?.length || step.metadata?.rewords);

export class GridStore {
  constructor(example) {
    this.columns = example ? ['PEFR Before', 'PEFR After', 'Variable C', 'Variable D', 'Variable E', 'Notes'] : Array.from({length: 6}, (_, c) => columnName(c));
    this.rows = 100;
    this.cols = [];
    this.undoStack = [];
    this.redoStack = [];
    this.undoBytes = 0;
    this.expiredOrder = 0;
    this.originals = new Map();
    this.version = 0;
    // Columns inserted before existing ones since the file was loaded ({col, count}, in order, in the
    // coordinates of the moment), for the Excel save path to move the file's cells, styles and formulas.
    this.shifts = [];
    this.hiddenSpans = [];
    this.locked = this.lockProtected = false;
    this.initialFilter = this.autoFilter = null;
    this.filterRowsBlocked = this.filterBlocked = false;
    this.mergedRegions = [];
    this.initialFormats = new Map();
    this.initialComments = new Map();
    this.initialHyperlinks = new Map();
    this.hyperlinks = new Map();
    this.initialWidths = new Map();
    this.widths = new Map();
    this.formats = new Map();
    this.comments = new Map();
    this.freeze = {col:0,row:0};
    this.settings = {fontName:'', fontSize:13, gridLines:true, headings:true};
    this.headerRow = false;
    this.date1904 = false;
    this.excelRows = false;
    this.csvRows = 0;
    this.formulasStale = false;
    this.formulaAuthoring = false;
    this.authoredFormulas = new Map();
    // The formulas typed here whose text is from before the last change of rows, columns or worksheets (WorkbookStore.reworded).
    this.staleTexts = new Set();
    this.formulaValidation = new Map();
    // The steps in force that changed a value or moved a cell, on which formula results depend (WorkbookStore.resultsChanged).
    this.valueSteps = 0;
    // The loader's array, spill and What-If Data Table result regions; formulaResultSpans indexes them when first asked.
    this.formulaRegions = [];
    this.formulaIndex = null;
    if (example) {
      this.setLoaded(example.before.map((v, r) => ({col: 0, row: r, text: String(v), kind: 'number'})).concat(example.after.map((v, r) => ({col: 1, row: r, text: String(v), kind: 'number'}))), false);
    }
  }
  col(c) {
    while (this.cols.length <= c) this.cols.push(new Column());
    return this.cols[c];
  }
  get(c, r) {
    if (this.localCalculation && this.formulasStale && this.readOnly(c,r)) return '';
    const col = this.cols[c];
    return col ? col.get(r) : '';
  }
  kind(c, r) {
    const col = this.cols[c];
    return KINDS[col ? col.kindAt(r) : BLANK];
  }
  formula(c, r) {
    const col = this.cols[c];
    return col ? col.formula.get(r) ?? '' : '';
  }
  // The number of a cell that holds a number, a date or a time, as Excel stores it, and NaN for any other cell. Of a date or a time it is the
  // number that a file or a formula gave, and otherwise that of the text.
  numberAt(c, r) {
    const col = this.cols[c], kind = col ? col.kindAt(r) : BLANK, number = kind === BLANK ? NaN : col.numAt(r);
    return Number.isNaN(number) ? numberOf(kind, kind === BLANK ? '' : col.get(r), this.date1904) : number;
  }
  // The number beneath a date or a time, which goes with the cell where it is copied, moved or saved, and NaN for any other cell.
  serialAt(c, r) { return isTime(this.cols[c]?.kindAt(r)) ? this.numberAt(c, r) : NaN; }
  // Whether a date or a time has another number beneath it than this cell of the file had, which its text, to the millisecond, does not show.
  otherNumber({text, kind, number = NaN}, c, r) {
    const before = Number.isNaN(number) ? numberOf(KIND_INDEX.get(kind), text, this.date1904) : number;
    return isTime(KIND_INDEX.get(kind)) && !Object.is(before, this.serialAt(c, r));
  }
  // Whether the number of a cell would be something else in this format: a date instead of a number, say.
  readsOtherwise(c, r, format) {
    const kind = this.cols[c]?.kindAt(r) ?? BLANK, number = kind === NUMBER || isTime(kind) ? this.numberAt(c, r) : NaN;
    return !Number.isNaN(number) && this.readNumber(number, format).kind !== kind;
  }
  // What a number is in a cell of this format: a number, or a date or a time with its text, as it will be when the workbook is opened again.
  readNumber(number, format) {
    const kind = timeKind(number, format), text = kind ? timeText(number, kind, this.date1904) : null;
    return text === null ? {kind: NUMBER, text: ''} : {kind: KIND_INDEX.get(kind), text};
  }
  // What an analysis writes in the place of this cell's value, as [text, kind, number]: a number where the cell held a date or a time is one,
  // if the cell's format shows it so, as in Excel.
  valueFor(c, r, text, kind) {
    const was = this.cols[c]?.kindAt(r);
    if (kind === 'number' && isTime(was)) {
      const number = Number(text), read = this.readNumber(number, this.numberFormatAt(c, r) ?? valueFormat(was, this.get(c, r)));
      if (read.text) return [read.text, KINDS[read.kind], number];
    }
    return [text, kind];
  }
  // The formula of a cell as it reads now. One typed here is kept as it reads, and one of the file's as the file has it: how that reads
  // after rows, columns or worksheets changed comes from the formula session (calcRewrites). Null where it is not known: the session has
  // not said it yet, or cannot, or the file has no text for it ('=', in a new row of a table).
  formulaNow(c, r) {
    const text = this.formula(c, r), key = c + ',' + r;
    if (!text) return '';
    if (this.authoredFormulas.has(key)) return this.staleTexts.has(key) ? null : text;
    return this.calcRewrites?.get(key) ?? (this.formulaTextsUnknown || text === '=' ? null : text);
  }
  // Whether the formula session is still to say how a formula reads now: the formula can be changed once the worksheet has been calculated.
  textAwaited(c, r) {
    return !!this.localCalculation && this.formulasStale && this.formulaNow(c, r) === null && !this.formulaHold?.();
  }
  // The formulas typed here, each with the text given for it: how it reads after a change, or as it did before one that is undone.
  retype(formulas) {
    this.authoredFormulas = formulas;
    for (const [key, wire] of formulas) {
      const [c, r] = key.split(',').map(Number), body = wire.replace(/^~[CD]~/, '');
      if (body) this.col(c).formula.set(r, body);
    }
    this.formulaValidation.clear();
  }
  // Whether any formula in the worksheet passes this test.
  someFormula(test) {
    for (const col of this.cols) for (const text of col.formula.values()) if (test(text)) return true;
    return false;
  }
  // Excel can save only the anchor expression for an array or data table. Keep the dependent rows as spans in the
  // original worksheet rather than allocating cells: column c's rows covered by a result region, as {firstRow, lastRow}
  // spans sorted by row that neither overlap nor touch (shared, so not to be changed). Columns inserted since the file was
  // loaded have none; the others keep their own.
  formulaResultSpans(c) { return this.regionSpans('formulaIndex', this.calculationRegions ?? this.formulaRegions, c); }
  regionSpans(kept, regions, c) {
    if (!regions.length) return NO_FORMULA_SPANS;
    let index = this[kept];
    if (index?.regions !== regions) index = this[kept] = regionIndex(regions);
    let spans = index.byColumn.get(c);
    if (spans) return spans;
    let original = c;
    const piece = original < 0 ? -1 : firstIndex(index.cuts.length, i => index.cuts[i] > original) - 1;
    spans = piece >= 0 && piece < index.spans.length ? index.spans[piece] : NO_FORMULA_SPANS;
    index.byColumn.set(c, spans);
    return spans;
  }
  // The array formulas of the worksheet with the ranges the file gives them, and what the formula session fills of them now
  // (calculationAreas, engine-calculation.mjs). Null where it fills none. Made of the two as they stand: a formula that goes takes its range along.
  get calculationRegions() {
    const {formulaRegions: formulas, calculationAreas: areas} = this, count = formulas.length;
    if (!areas) return null;
    if (this.joinedRegions?.formulas !== formulas || this.joinedRegions.count !== count || this.joinedRegions.areas !== areas)
      this.joinedRegions = {formulas, count, areas, all: [...formulas, ...areas]};
    return this.joinedRegions.all;
  }
  // Whether a cell of column c from row first to row last lies in an array, spill or What-If Data Table result.
  formulaResultIn(c, first, last) {
    const spans = this.formulaResultSpans(c), i = firstIndex(spans.length, k => spans[k].lastRow >= first);
    return i < spans.length && spans[i].firstRow <= last;
  }
  formulaResult(c, r) { return this.formulaResultIn(c, r, r); }
  // The rows of column c that hold results of arrays, as spans: those that the formula session fills now that it has worked the arrays out,
  // or the ranges that the file names, while nothing newer is known.
  filledSpans(c) {
    return this.localCalculation && !this.formulasStale ? this.regionSpans('filledIndex', this.calculationAreas ?? NO_FORMULA_SPANS, c) : this.formulaResultSpans(c);
  }
  // A cell that is the array's by the range that the file names, and of which the formula session fills nothing: the array is one value
  // here, an error, or a smaller one. It is empty, and a blank like any other (blankInDoubt).
  leftEmpty(c, r) {
    if (!this.localCalculation || this.formulasStale || this.kind(c, r) !== 'blank' || this.formula(c, r) || !this.formulaResult(c, r)) return false;
    const spans = this.filledSpans(c), i = firstIndex(spans.length, k => spans[k].lastRow >= r);
    return !(i < spans.length && spans[i].firstRow <= r);
  }
  // A cell Excel calculates, which the grid shows but does not edit: a formula cell, or a cell of an array, spill or
  // What-If Data Table result, whose formula is its anchor's.
  readOnly(c, r) { return !!this.formula(c, r) || this.formulaResult(c, r); }
  // Whether the cell is empty and yet no blank to rely on: an array formula may still fill it (array-rooms.mjs).
  blankInDoubt(c, r) { return this.doubtfulRow(c, r, r) === r; }
  // The first of rows `from` to `to` of column c whose cell is such a one (the last, with `last`), or -1. known: only where the array
  // wants this very cell and has no room for its results.
  doubtfulRow(c, from, to, last = false, known = false, rooms = arrayRooms(this)) {
    if (!rooms.length || from > to) return -1;
    const spans = roomSpans(rooms, c, known), column = this.cols[c], step = last ? -1 : 1;
    const blank = r => (column ? column.kindAt(r) : BLANK) === BLANK && (!this.readOnly(c, r) || this.leftEmpty(c, r));
    let i = firstIndex(spans.length, k => spans[k].lastRow >= from);
    if (last) { const first = i; i = firstIndex(spans.length, k => spans[k].firstRow > to) - 1; if (i < first) return -1; }
    for (let span; (span = spans[i]) && span.firstRow <= to && span.lastRow >= from; i += step)
      for (let a = Math.max(from, span.firstRow), b = Math.min(to, span.lastRow), r = last ? b : a; a <= r && r <= b; r += step) if (blank(r)) return r;
    return -1;
  }
  // Whether array formulas may fill empty cells of these columns, from one row to another, whose results are on their way or have been
  // stopped: what an analysis would read there, and how far down the columns reach, is not known.
  get awaitingArrayRanges() { return !!this.localCalculation && (this.formulasStale || !!this.reviewRooms); }
  arraysAwaited(columns, first = 0, last = MAX_ROWS - 1) {
    if (!this.awaitingArrayRanges) return false;
    if (this.formulasStale) return columns.some(c => this.doubtfulRow(c, first, last) >= 0);
    // During review, only the possible extension into visible blank cells is in question.
    const {rooms, axes} = this.reviewRooms;
    for (const c of columns) {
      if (axes.columns.hidden(c)) continue;
      let r = this.doubtfulRow(c, first, last, false, false, rooms);
      while (r >= 0 && axes.rows.hidden(r)) r = this.doubtfulRow(c, axes.rows.next(r), last, false, false, rooms);
      if (r >= 0) return true;
    }
    return false;
  }
  // What a reader of whole columns, rows or worksheets then says.
  get whyAwaited() {
    if (!this.formulasStale && this.reviewRooms) return 'An array on hold may fill more cells. Choose Review results before reading the data.';
    return this.formulaHold?.() || CALCULATING('The worksheet');
  }
  // A formula cell whose value cannot be used: the workbook has been edited since it was opened, so
  // results may be out of date, or the file saved no result. A saved result of empty text (the
  // loader's savedEmpty flag) is a blank cell, not a missing result. An empty cell that an array formula
  // may still fill is no blank cell either.
  formulaUnavailable(c, r) {
    if (!this.readOnly(c, r) || this.leftEmpty(c, r)) return this.blankInDoubt(c, r);
    if (this.localCalculation) return this.formulasStale || this.calcErrors?.has(c+','+r) === true;
    return this.formulasStale || this.get(c, r) === '' && this.cols[c]?.extra.get(r)?.savedEmpty !== true;
  }
  // Where StatsDirect calculates the worksheet: why the value of this cell cannot be used, and what can be done about it. '' where it
  // can be used, and where Excel does the calculating: the caller then says what it always said.
  whyUnusable(c, r) {
    if (!this.localCalculation) return '';
    const cell = 'Cell ' + columnName(c) + (r + 1), key = c + ',' + r, error = this.kind(c, r) === 'error' ? this.get(c, r) : '';
    if (!this.readOnly(c, r) || this.leftEmpty(c, r))
      return error ? `${cell} holds the error ${error}. Correct it, or clear the cell if its value is missing.` : this.blankInDoubt(c, r) ? this.whyInDoubt(c, r) : '';
    if (this.formulasStale) return this.formulaHold?.() || CALCULATING(cell);
    if (!this.calcErrors?.has(key)) return '';
    const contest = this.arrayContest(c, r), reason = {
      held: 'is on hold, because its result here differs from the one saved in the file. Choose Review results to compare them.',
      saved: this.calcPreview?.has(key) ? 'shows the result saved in the file, which StatsDirect cannot check. It is for viewing only (≈).' :
        `shows the error ${error} saved in the file, which StatsDirect cannot check.`,
      unchecked: contest ? 'is for viewing only (≈). ' + contest : this.arraysContested ?
        'is for viewing only (≈). It reads cells that two array formulas may want, or its formula, or a cell that it reads, uses a function whose results StatsDirect does not use in analyses, needs more figures than a cell holds, ' + DIGIT :
        'is for viewing only (≈). Its formula, or a cell that it reads, uses a function whose results StatsDirect does not use in analyses, needs more figures than a cell holds, ' + DIGIT,
    }[this.calcWarnings?.get(key)] ?? {
      '#UNSUPPORTED!': 'holds a formula that StatsDirect does not calculate. It may read a date without its year, such as 5/6, which means another day each year, or need more figures than a cell holds. ' +
        'Write the year, leave the cell out, or type its value over the formula.',
      '#CIRCULAR!': 'holds a formula that reads its own result. Correct the formula.',
      '#SPILL!': 'holds an array formula that has no room for its results. ' + (contest || 'Clear the cells in its way.'),
    }[error] ?? `shows the error ${error}. Correct its formula or the cells that it reads.`;
    return cell + ' ' + reason;
  }
  // Two array formulas that want the same cells: said of the cells that one of them fills and of the formula of the other; or, where
  // it is not known how large the array of the other is, of the cells alone that it could want. '' for any other cell.
  arrayContest(c, r) {
    const a = this.arraysContested && this.calculationAreas?.find(({rival, ...a}) => rival && (rival.column === c && rival.row === r && !rival.possible ||
      c >= a.firstColumn && c <= a.lastColumn && r >= a.firstRow && r <= a.lastRow));
    if (!a) return '';
    const {rival} = a, one = columnName(a.firstColumn) + (a.firstRow + 1), other = columnName(rival.column) + (rival.row + 1);
    return rival.possible ? `It is not known here how large the result of the array formula in ${other} is: it may need some of the cells that the one in ${one} fills. Move or clear one of them.` :
      `The array formulas in ${one} and ${other} want some of the same cells, and which of the two fills them depends on the order in which they were entered. Move or clear one of them.`;
  }
  // Of two arrays that want the same cells, those that had them when the results were last in, when an Undo or a Redo came back to them, or in
  // the file (contestedRanges: engine-calculation.mjs, formula-session.mjs, workbook.mjs), where they stand now: with the same formula, and with
  // nothing entered in their way since. Excel does not open a file in which two of them have a cell in common: neither is one of these then.
  contestedStill() {
    const still = (this.contestedRanges ?? []).filter(({firstColumn, firstRow, lastColumn, lastRow, formula}) => {
      if (!this.dynamicAnchor(firstColumn, firstRow) || this.formula(firstColumn, firstRow) !== formula) return false;
      for (let c = firstColumn; c <= lastColumn; c++) for (let r = firstRow; r <= lastRow; r++)
        if ((c !== firstColumn || r !== firstRow) && (this.kind(c, r) !== 'blank' || this.formula(c, r)) && !this.formulaResult(c, r)) return false;
      return true;
    }), met = meeting(still);
    return still.filter(a => !met.has(a));
  }
  whyInDoubt(c, r) {
    const cell = 'Cell ' + columnName(c) + (r + 1);
    if (this.formulasStale) return this.formulaHold?.() || CALCULATING(cell);
    const room = roomAt(arrayRooms(this), c, r);
    // Many rooms told by columns alone: no one formula can be named.
    if (room.column < 0) return cell + (room.known ? ' is empty, but one of the array formulas that have no room for their results may fill it. Clear the cells in their way.' :
      ' is empty, but an array formula may fill it.');
    let row = room.known ? room.firstRow : r;
    while (row > room.firstRow && !this.formula(room.column, row)) row--;
    if (!this.formula(room.column, row)) return `${cell} is empty, but an array formula may fill it.`;
    const formula = columnName(room.column) + (row + 1);
    if (this.get(room.column, row) === '#SPILL!') return `${cell} is empty only because the array formula in ${formula} has no room for its results. ${this.arrayContest(room.column, row) || 'Clear the cells in its way.'}`;
    return `${cell} is empty, but the array formula in ${formula} may fill it. ${this.whyUnusable(room.column, row)}`.trim();
  }
  // The first formula or formula result cell whose value cannot be used, as [c, r], or null. Only stored cells are read: a
  // result region's rows that the store holds no chunk for have no saved result.
  firstUnavailableResult(start = 0) {
    for (let c = 0; c < this.cols.length; c++) for (const r of this.cols[c].formula.keys()) if (r >= start && this.formulaUnavailable(c, r)) return [c, r];
    for (let c = 0; c < this.columns.length; c++) {
      for (const {firstRow, lastRow} of this.formulaResultSpans(c)) {
        const r = this.unavailableResultRow(c, Math.max(firstRow, start), lastRow);
        if (r >= 0) return [c, r];
      }
    }
    return null;
  }
  // Of rows `from` to `to` of column c, all within one formula result span, the first whose value cannot be used (the
  // last, with `last`), or -1. The cells are read a stored chunk at a time, so a span of a million rows costs
  // milliseconds; rows the store holds no chunk for have no saved result.
  unavailableResultRow(c, from, to, last = false) {
    if (from > to) return -1;
    if (this.formulasStale) return last ? to : from;
    if (this.localCalculation) {
      // A cell that the array leaves empty here is one of them where the array's size is in doubt (leftEmpty).
      let found = this.doubtfulRow(c, from, to, last);
      if (this.calcErrors?.size) for (let r=last?to:from; r>=from && r<=to && r!==found; r+=last?-1:1)
        if (this.calcErrors.has(c+','+r)) { found = r; break; }
      return found;
    }
    const column = this.cols[c], unusable = (ch, r) => ch.kind[r & MASK] === BLANK && column.extra.get(r)?.savedEmpty !== true;
    if (last) {
      for (let r = to; r >= from;) {
        const ch = column?.chunks.get(r >> CHUNK_BITS), start = Math.max(from, r & ~MASK);
        if (!ch) return r;
        for (; r >= start; r--) if (unusable(ch, r)) return r;
      }
    } else {
      for (let r = from; r <= to;) {
        const ch = column?.chunks.get(r >> CHUNK_BITS), end = Math.min(to, r | MASK);
        if (!ch) return r;
        for (; r <= end; r++) if (unusable(ch, r)) return r;
      }
    }
    return -1;
  }
  // The cell as loaded from a file (undefined for cells that were never loaded). For a cell
  // edited since loading, the values it had when loaded.
  loaded(c, r) {
    const col = this.cols[c];
    if (!col || !(col.flagsAt(r) & LOADED)) return undefined;
    const stashed = this.originals.get(`${c},${r}`);
    if (stashed) return stashed;
    const kind = col.kindAt(r), number = col.numAt(r);
    return {col: c, row: r, text: col.get(r), kind: KINDS[kind], formula: col.formula.get(r) ?? '', ...(isTime(kind) && !Number.isNaN(number) ? {number} : {}), ...(col.extra.get(r) ?? {})};
  }
  // The value that a cell has from the file is kept before the first change to it: a save writes what differs from it (WorkbookStore.exportCells).
  keepLoaded(c, r) {
    const col = this.cols[c], flags = col.flagsAt(r);
    if (!(flags & LOADED) || flags & MODIFIED) return;
    this.originals.set(`${c},${r}`, this.loaded(c, r));
    col.setFlags(r, flags | MODIFIED);
  }
  count() {
    let n = 0;
    for (const col of this.cols) n += col.count;
    return n;
  }
  usedRows() {
    let end = 0;
    for (const col of this.cols) end = Math.max(end, col.used());
    return end;
  }
  columnUsedRows(c) {
    const col = this.cols[c];
    return col ? col.used() : 0;
  }
  usedColumns() {
    const used = [];
    this.cols.forEach((col, c) => { if (col.count > 0) used.push(c); });
    return used;
  }
  get canUndo() { return !this.locked && this.undoStack.length > 0; }
  get canRedo() { return !this.locked && this.redoStack.length > 0; }
  // Every populated cell, plus formula cells without a cached result, in column order.
  forEachCell(fn) {
    this.cols.forEach((col, c) => col.forEach((r, text, k) => fn(c, r, text, KINDS[k], col.formula.get(r) ?? '')));
  }
  // Bulk load from a file: cells as {col,row,text,kind,formula,...extra}. No undo step.
  setLoaded(cells, markLoaded = true) {
    for (const cell of cells) {
      const c = cell.col, r = cell.row;
      if (c < 0 || r < 0 || c >= MAX_COLS || r >= MAX_ROWS) throw new Error('Cell is outside the worksheet.');
      const col = this.col(c), text = cell.text ?? '';
      const kind = text === '' ? BLANK : KIND_INDEX.get(cell.kind) ?? TEXT;
      col.write(r, kind, kind === NUMBER ? canonical(text) : isTime(kind) ? cell.number ?? NaN : NaN, text);
      if (cell.formula) col.formula.set(r, cell.formula);
      if (markLoaded) col.setFlags(r, LOADED);
      const {col: _c, row: _r, text: _t, kind: _k, formula: _f, number: _n, ...extra} = cell;
      if (Object.keys(extra).length) col.extra.set(r, extra);
      if (c + 1 > this.columns.length) this.growColumns(c + 1);
      if (r + 1 > this.rows) this.rows = r + 1;
    }
  }
  // Bulk load from per-column batches ({col, rows, nums, texts}) as produced by scanning text.
  setLoadedBatches(batches, kindOf) {
    for (const b of batches) {
      const col = this.col(b.col);
      for (let i = 0; i < b.rows.length; i++) {
        const r = b.rows[i], num = b.nums[i], text = Number.isNaN(num) ? b.texts.get(i) ?? '' : String(num);
        if (text === '') continue;
        const kind = KIND_INDEX.get(kindOf(text)) ?? TEXT;
        col.write(r, kind, kind === NUMBER ? (Number.isNaN(num) ? canonical(text) : num) : NaN, text);
        col.setFlags(r, LOADED);
      }
      if (b.col + 1 > this.columns.length) this.growColumns(b.col + 1);
    }
  }
  // Bulk load typed column records as decoded from a snapshot file (see snapshot.mjs):
  // {col, rows, kinds, nums, texts: Map<ordinal, text>, formulas: Map<ordinal, text>, extras: Map<ordinal, JSON text>}.
  // The loader's commonest extra, a formula's saved empty-text result, is matched by its text and shares one frozen
  // object, rather than being parsed into a new object for each cell (a column of them can fill the sheet).
  setLoadedColumns(columns) {
    let maxRow = -1, maxCol = -1;
    for (const b of columns) {
      const col = this.col(b.col), n = b.rows.length;
      if (col.loadNumbers(b)) {
        maxRow=Math.max(maxRow,col.max);
        maxCol=Math.max(maxCol,b.col);
        continue;
      }
      for (let i = 0; i < n; i++) {
        const r = b.rows[i];
        if (r >= MAX_ROWS || b.col >= MAX_COLS) throw new Error('Cell is outside the worksheet.');
        let kind = b.kinds[i];
        if (kind === NUMBER) {
          const num = b.nums[i];
          if (Number.isFinite(num)) col.write(r, NUMBER, num, '');
          else { const text = b.texts.get(i) ?? ''; if (text === '') kind = BLANK; else col.write(r, NUMBER, canonical(text), text); }
        } else if (kind !== BLANK) {
          const text = b.texts.get(i) ?? '';
          if (text === '') kind = BLANK; else col.write(r, kind, isTime(kind) ? b.nums[i] : NaN, text);
        }
        const formula = b.formulas?.get(i), extra = b.extras?.get(i);
        if (formula) col.formula.set(r, formula);
        if (extra) {
          if (extra === SAVED_EMPTY_TEXT) col.extra.set(r, SAVED_EMPTY);
          else { try { col.extra.set(r, JSON.parse(extra)); } catch { /* malformed loader metadata is ignored */ } }
        } else if (!formula && kind === BLANK) continue;
        col.setFlags(r, LOADED);
        if (r > maxRow) maxRow = r;
      }
      if (b.col > maxCol) maxCol = b.col;
    }
    if (maxCol + 1 > this.columns.length) this.growColumns(maxCol + 1);
    if (maxRow + 1 > this.rows) this.rows = maxRow + 1;
  }
  // Typed column records for the given columns, as snapshot.mjs encodes them. Rows are shifted
  // by `rowOffset`; with `header`, the column titles become row 0. Formulas are not carried.
  // The last row of column c, from row start, whose formula result cannot be used, or -1: the AI reads' range when no last
  // row is given reaches it, as such a cell reads as empty text and the column's used rows can end above it.
  // The rows (a count) down to the last formula or formula result cell, from row `start`, whose value cannot be used, and the
  // columns holding one: such a cell reads as empty text, so the used range alone can stop above it (reliability audit A3).
  unavailableExtent(start = 0) {
    let rows = 0; const columns = [];
    for (const c of everyColumn(this, hiddenAxes(this), true)) {
      const r = this.lastUnavailableIn(c, start);
      if (r >= 0) { rows = Math.max(rows, r + 1); columns.push(c); }
    }
    return {rows, columns};
  }
  lastUnavailableIn(c, start = 0) {
    let last = -1;
    for (const r of this.cols[c]?.formula.keys() ?? []) if (r >= start && r > last && this.formulaUnavailable(c, r)) last = r;
    for (const {firstRow, lastRow} of this.filledSpans(c)) {
      const r = this.unavailableResultRow(c, Math.max(firstRow, start, last + 1), Math.min(lastRow, this.rows - 1), true);
      if (r > last) last = r;
    }
    return Math.max(last, this.doubtfulRow(c, Math.max(start, last + 1), this.rows - 1, true, true));
  }
  // Copies become ordinary values, so a formula result that may be out of date or was never saved is refused rather than
  // copied as if it were data.
  columnRecords(columns, rowOffset = 0, header = false) {
    const axes = hiddenAxes(this);
    columns = columns.filter(c => !axes.columns.hidden(c));
    let unavailable = null;
    for (const c of columns) {
      if (this.arraysAwaited([c])) throw new Error(this.whyAwaited);
      const r = unavailableRow(this,c,axes.rows,0,MAX_ROWS-1,false,this.columnUsedRows(c)-1);
      if (r >= 0) { unavailable = [c,r]; break; }
    }
    if (unavailable) throw new Error(this.whyUnusable(...unavailable) ||
      `Cell ${columnName(unavailable[0])}${unavailable[1] + 1} holds a formula result that may be out of date or was never saved. Recalculate and save the workbook in Excel, then reopen it, to copy these columns.`);
    return columns.map(c => {
      const col = this.cols[c], rows = [], kinds = [], nums = [], texts = new Map();
      if (header) { rows.push(0); kinds.push(TEXT); nums.push(NaN); texts.set(0, this.columnTitle(c)); }
      if (col) col.forEach((r, text, k) => {
        if (k === BLANK || axes.rows.hidden(r)) return;
        const i = rows.length; rows.push(r + rowOffset); kinds.push(k);
        // Derived worksheets count dates from 1900. Shift the stored 1904 serial
        // directly, as the text may have rounded away a fraction of a millisecond.
        // Leave dates with only text for the new sheet to read in its own epoch.
        let n;
        if (k === DATE && this.date1904) {
          const day = col.numAt(r);
          n = Number.isFinite(day) && day >= 0 ? day + 1462 : NaN;
        } else n = k === NUMBER ? col.numAt(r) : this.serialAt(c, r);
        nums.push(n); if (k !== NUMBER || Number.isNaN(n)) texts.set(i, text);
      });
      return {col: c, rows, kinds, nums, texts, formulas: new Map()};
    });
  }
  // The values of the worksheet as typed column records (snapshot.mjs), for a formula session that is opened with them
  // (FormulaSession.begin): no formula, and nothing that one has given.
  valueColumns() {
    return this.cols.flatMap((col, c) => {
      const rows = new Uint32Array(col.count), kinds = new Uint8Array(col.count), nums = new Float64Array(col.count), texts = new Map();
      let n = 0;
      col.forEach((r, text, k) => {
        if (k === BLANK || this.readOnly(c, r)) return;
        rows[n] = r; kinds[n] = k; nums[n] = k === NUMBER ? col.numAt(r) : this.serialAt(c, r);
        if (k !== NUMBER || Number.isNaN(nums[n])) texts.set(n, text);
        n++;
      });
      return n ? [{col: c, rows: rows.subarray(0, n), kinds: kinds.subarray(0, n), nums: nums.subarray(0, n), texts, formulas: new Map()}] : [];
    });
  }
  growColumns(cols) {
    while (this.columns.length < cols) this.columns.push('Variable ' + columnName(this.columns.length));
    this.columns.length = cols;
  }
  // edits: [[col, row, text, kind?, number?]]. An explicit kind (as the grid names them: number, text,
  // datetime, timespan, boolean, error) is kept, as when cells move; otherwise the kind is derived
  // from the text. The number is the one beneath a date or a time. Returns true if anything changed.
  // What is typed in the worksheet, or in the line above it.
  // An entry is the value that it stands for, and the cell takes its number format with it in one Undo step. A column's name is text.
  // readOnly still protects computed results from every value-writing channel. Only the two local editors can commit an
  // expression via type(). The saved results of the file's dynamic arrays are given up here, never an expression or a
  // value outside the array's own range: the formula session fills the cells afresh.
  retireSavedArrays(){
    const drop=this.savedSpills;
    if(!drop?.length || !this.formulaAuthoring)return;
    const slots=[],columns=new Map();
    for(const {firstColumn:x,firstRow:y,lastColumn:right,lastRow:bottom} of drop){
      if(!this.formula(x,y)||right<x||bottom<y)throw Error('Unverified saved array.');
      for(let c=x;c<=right;c++){
        if(!columns.has(c))columns.set(c,[]);
        columns.get(c).push([y,bottom]);
        const col=this.cols[c];
        if(col)for(let r=c===x?y+1:y;r<=bottom;r++){
          if(col.formula.has(r) && col.formula.get(r)!=='=')throw Error('Unexpected formula in a saved array.');
          if(col.kindAt(r)!==BLANK || col.flagsAt(r) || col.formula.has(r) || col.extra.has(r))slots.push([c,r]);
        }
      }
    }
    for(const spans of columns.values())
      if(spans.sort((a,b)=>a[0]-b[0]).some(([first],i)=>i && first<=spans[i-1][1]))throw Error('Unverified saved array.');
    for(const [c,r] of slots) {
      const col=this.cols[c];
      if(col.flagsAt(r))col.setFlags(r,0);
      col.formula.delete(r);col.extra.delete(r);
    }
    this.clearOrdinarySpillSlots(slots);
    this.formulaRegions=this.formulaRegions.map(a=>a.arrayKind==='dynamic'?
      {...a,lastColumn:a.firstColumn,lastRow:a.firstRow}:a);
    this.formulaIndex=null;
  }
  dynamicAnchor(c,r) {
    if(!this.formulaRegions.length)return;
    if(this.dynamicIndex?.regions!==this.formulaRegions)
      this.dynamicIndex={regions:this.formulaRegions,byPosition:new Map(this.formulaRegions
        .filter(a=>a.arrayKind==='dynamic').map(a=>[a.firstColumn+','+a.firstRow,a]))};
    return this.dynamicIndex.byPosition.get(c+','+r);
  }
  editableExpression(c,r) { return this.locked ? null : this.typedExpression(c,r); }
  // The formula as it could be typed, or null where it could not. A save asks for it on a locked worksheet too.
  typedExpression(c,r) {
    if (!this.formulaAuthoring) return null;
    const dynamic=this.dynamicAnchor(c,r);
    if (this.formulaResult(c,r) && !dynamic) return null;
    const source=this.formulaNow(c,r);
    if (!source) return null;
    const key=c+','+r;
    if (this.authoredFormulas.has(key)) return source;
    // protectedFormulaCells names cells of the file, by where they stand in it.
    const origin=this.shifts.length ? cellOrigin({store:this},c,r) : {c,r};
    if (origin.insertion || !this.protectedFormulaCells || this.protectedFormulaCells.has(origin.c+','+origin.r)) return null;
    const tag=(dynamic?'D':'S')+source;
    const hit=this.formulaValidation.get(tag);
    if (hit!==undefined) return hit;
    const body=(dynamic?editableDynamic:editableFormula)(source,this.formulaSheetNames?.(),this.formulaNames);
    // Only memoise the currently visible working set.
    if(this.formulaValidation.size>=512)this.formulaValidation.clear();
    this.formulaValidation.set(tag,body);
    return body;
  }
  editorText(c,r) {
    const body=this.editableExpression(c,r);
    if(body!==null)return '='+body;
    const text=this.entry(c,r);
    return this.formulaAuthoring && !this.readOnly(c,r) && this.kind(c,r)==='text' && /^[=']/.test(text) ? "'"+text : text;
  }
  typeFormula(c,r,text) {
    const key=c+','+r;
    if (!this.formulaAuthoring || this.locked || !Number.isInteger(c) || !Number.isInteger(r) ||
        c<0 || c>=this.columns.length || r<0 || r>=this.rows || c>=MAX_COLS || r>=MAX_ROWS)
      throw Error('Select a writable worksheet cell.');
    const reads=this.formulaNow(c,r);
    if (this.textAwaited(c,r)) throw Error('Wait until the worksheet has been calculated, then change this formula.');
    if (reads===null && !/^=?\s*$/.test(text))
      throw Error('Rows, columns or worksheets have changed since this formula was read. Save the workbook and open it again to edit the formula.');
    if (reads!==null && this.readOnly(c,r) && this.editableExpression(c,r)===null)
      throw Error(this.protectedFormula(c,r));
    if (this.mergedRegions.some(m=>c>=m.firstColumn && c<=m.lastColumn && r>=m.firstRow && r<=m.lastRow))
      throw Error('Choose a cell outside a merged range.');
    const was=this.dynamicAnchor(c,r), stays=this.whyArrayStays(c,r);
    if(stays)throw Error(stays);
    const previous=this.formula(c,r)||null;
    // Entered as it is shown, a formula stays as it is, also where Excel would store it in the other form now, or a new one would be refused.
    if (previous && text===this.editorText(c,r)) return false;
    const {body:formula,dynamic}=was && text==='' ? {body:'',dynamic:false} : parseNewEntry(text,this.formulaSheetNames?.(),this.formulaNames);
    if (previous && formula===this.editableExpression(c,r))return false;
    const wire=dynamic?'~D~'+formula:formula||'~C~';
    this.beforeFormula?.(formula,c,r);
    const col=this.col(c), before=this.authoredFormulas.get(key), stale=this.staleTexts.has(key);
    const kind=col.kindAt(r), num=col.numAt(r), value=col.get(r);
    // Over a date or a time whose cell does not say what it shows, as in a CSV file, the result goes on being one: the cell takes a format for it.
    const look=formula && isTime(kind) && this.numberFormatAt(c,r)===undefined ?
      this.changeEntries('formats',[[key,{...this.formats.get(key),numberFormat:valueFormat(kind,value)}]],valueFormats) : null;
    const replay=(source,authored,project,back)=>{
      const col=this.col(c); // rows that moved meanwhile, and moved back, have left another object in its place
      if(was || dynamic) {
        this.formulaRegions=this.formulaRegions.filter(a=>a.firstColumn!==c || a.firstRow!==r);
        if(project)this.formulaRegions.push({firstColumn:c,lastColumn:c,firstRow:r,lastRow:r,arrayKind:'dynamic'});
        this.formulaIndex=null;
      }
      this.keepLoaded(c,r);
      // Undo brings back what the cell held: a value, also one that had taken the place of an earlier formula (~C~), or a formula, whose
      // result is worked out anew.
      const empty=!back || source;
      col.write(r,empty?BLANK:kind,empty?NaN:num,empty?'':value);
      if(source)col.formula.set(r,source);else col.formula.delete(r);
      if(authored)this.authoredFormulas.set(key,authored);else this.authoredFormulas.delete(key);
      this.formulasStale=true;
      // The marks of the result that is gone go with it, on Undo too.
      for(const field of ['calcErrors','calcPreview','calcWarnings','calcRewrites'])this[field]?.delete(key);
      this.staleTexts.delete(key);
      if(back && stale)this.staleTexts.add(key);
      // A formula of the file's comes back as it read when it was replaced, which is not always how the file has it.
      if(back && source && !authored && reads && (reads!==source || this.formulaTextsUnknown))(this.calcRewrites??=new Map()).set(key,reads);
    };
    // The cells that an array fills are nobody's once its formula goes, by this step or by its Undo.
    const step={patches:[],authoredFormula:{col:c,row:r,formula:wire,previous},frees:!!was!==dynamic && (was?'redo':'undo')};
    return this.commitStep(step,{redo:()=>{replay(formula,wire,dynamic);look?.redo();},undo:()=>{look?.undo();replay(previous,before,!!was,true);},
        bytes:384+2*(value.length+formula.length+(previous?.length??0))+(look?.bytes??0)});
  }
  // Why a formula, or a result of one, cannot be changed: it can be in Excel alone, or not yet, or another cell has the formula of its array.
  protectedFormula(c,r) {
    const stays=this.formulaAuthoring && this.whyArrayStays(c,r);
    if(stays)return stays;
    const owner=this.formulaAuthoring && this.calculationRegions?.find(a=>a.arrayKind==='dynamic' && c>=a.firstColumn && c<=a.lastColumn &&
      r>=a.firstRow && r<=a.lastRow && (c!==a.firstColumn || r!==a.firstRow));
    if(owner && (this.textAwaited(owner.firstColumn,owner.firstRow) || this.editableExpression(owner.firstColumn,owner.firstRow)!==null))
      return 'Spill result. Edit '+columnName(owner.firstColumn)+(owner.firstRow+1)+' to change this array.';
    return this.formulaAuthoring && c>=0 ? 'Cell '+columnName(c)+(r+1)+' belongs to a formula that StatsDirect cannot change. Change it in Excel.' :
      'Formula cells are read-only. Edit their formulas in Excel.';
  }
  // The arrays that came with the file keep the file's ranges until all of the worksheet have been worked out here (retireSettledArrays,
  // engine-calculation.mjs). Why the formula of one of them cannot be changed before that; '' for any other cell.
  whyArrayStays(c,r) {
    const was=this.dynamicAnchor(c,r);
    if(!was || was.lastColumn===c && was.lastRow===r)return '';
    if(!this.localCalculation || this.formulasStale)
      return this.formulaHold?.() || 'Wait until the worksheet has been calculated, then change this formula.';
    const {firstColumn:x,firstRow:y}=this.savedSpills?.find(f=>this.fileArraysAwaited?.has(f.firstColumn+','+f.firstRow)) ?? was;
    const held=this.calcWarnings?.get(x+','+y)==='held';
    return 'The array formulas of this worksheet cannot be changed '+(held ? 'yet. ' : 'here. ')+this.whyUnusable(x,y)+(held ? '' : ' Change them in Excel.');
  }
  // Whether an edit may put a value in the place of a formula, or nothing. Of an array it is the cell with the formula that counts.
  replaceable(c,r) {
    const array=this.dynamicAnchor(c,r);
    return this.editableExpression(c,r)!==null && (!array || array.lastColumn===c && array.lastRow===r);
  }
  // The formulas of these cells go with the step that writes to the cells, and come back with its Undo.
  formulasTaken(cells) {
    const taken=cells.map(([c,r])=>{
      const key=c+','+r, source=this.formula(c,r);
      return {c,r,key,source,reads:this.formulaNow(c,r),authored:this.authoredFormulas.get(key),dynamic:!!this.dynamicAnchor(c,r)};
    });
    const arrays=taken.some(x=>x.dynamic), keys=new Set(taken.map(x=>x.key));
    const each=what=>()=>{
      if(arrays){
        this.formulaRegions=this.formulaRegions.filter(a=>!keys.has(a.firstColumn+','+a.firstRow));
        this.formulaIndex=null;
      }
      for(const x of taken){
        for(const field of ['calcErrors','calcPreview','calcWarnings','calcRewrites'])this[field]?.delete(x.key);
        what(x,this.col(x.c));
      }
      this.formulasStale=true;
    };
    return {bytes:taken.reduce((n,x)=>n+320+2*x.source.length,0),
      redo:each((x,col)=>{
        col.formula.delete(x.r);
        this.authoredFormulas.set(x.key,'~C~');
        this.staleTexts.delete(x.key);
      }),
      undo:each((x,col)=>{
        col.formula.set(x.r,x.source);
        if(x.authored)this.authoredFormulas.set(x.key,x.authored);else this.authoredFormulas.delete(x.key);
        if(x.dynamic)this.formulaRegions.push({firstColumn:x.c,lastColumn:x.c,firstRow:x.r,lastRow:x.r,arrayKind:'dynamic'});
        if(!x.authored && x.reads && (x.reads!==x.source || this.formulaTextsUnknown))(this.calcRewrites??=new Map()).set(x.key,x.reads);
      })};
  }
  type(edits) {
    if(this.formulaAuthoring){
      if(edits.length===1 && edits[0][2]==='' && this.dynamicAnchor(edits[0][0],edits[0][1]))
        return this.typeFormula(...edits[0]);
      const formulas=edits.filter(([c,r,text])=>text.startsWith('=') &&
        (this.formula(c,r) || numberFormat(this.entryFormat(c,r)).kind!=='text'));
      if(formulas.length){
        if(edits.length!==1)throw Error('Enter one formula at a time.');
        return this.typeFormula(...formulas[0]);
      }
    }
    const values = [], formats = [];
    for (const [c, r, text] of edits) {
      if (text === this.editorText(c, r)) continue;
      if(this.formulaAuthoring && text.startsWith("'") && /^[=']/.test(text.slice(1))){
        values.push([c,r,text.slice(1),'text']);
        continue;
      }
      const read = this.read(c, r, text);
      values.push(read ? [c, r, read.text, read.kind, read.number] : [c, r, text]);
      if (read?.format) formats.push([c + ',' + r, {...this.formats.get(c + ',' + r), numberFormat: read.format}]);
    }
    const metadata = this.changeEntries('formats', formats, valueFormats);
    return this.apply(values, this.rows, this.columns.length, [], metadata, true);
  }
  read(c, r, text, pasted = false) {
    const kind = this.kind(c, r), known = this.formats.get(c + ',' + r)?.numberFormat;
    // Text in a cell whose format the loader left out may be in Excel's Text format, which keeps every entry as text.
    if (this.headerRow && r === 0 || !known && kind === 'text' && this.stylesOmitted) return;
    const file = known ? undefined : this.numberFormatAt(c, r), time = ['date', 'time'].includes(numberFormat(file).kind);
    return readEntry(text, known ?? (time ? file : VALUE_FORMAT[kind]), {date1904: this.date1904, pasted});
  }
  // Changes to the cells' formats or comments, as [key, value] with undefined for none, and how to undo them. Null where nothing changes.
  // Formats that only follow from what was typed are noted, as they are no reason to refuse a CSV file (worksheet-layout.mjs).
  changeEntries(field, changes, note) {
    const map = this[field];
    return this.entriesStep(field, (function* () { for (const [key, next] of changes) yield [key, map.get(key), next]; })(), note);
  }
  // The same for changes with what each cell had before, [key, previous, next].
  entriesStep(field, changes, note) {
    const map = this[field], edits = [];
    let bytes = 0;
    for (const edit of changes) {
      const [, previous, next] = edit, before = JSON.stringify(previous), after = JSON.stringify(next);
      if (before === after) continue;
      if (note && (!previous || note.has(previous))) note.add(next);
      bytes += 128 + 2 * ((before?.length ?? 0) + (after?.length ?? 0));
      edits.push(edit);
    }
    const replay = side => () => {
      for (const edit of edits) if (edit[side] === undefined) this[field].delete(edit[0]); else this[field].set(edit[0], edit[side]);
    };
    if (!edits.length) return null;
    const metadata = {redo: replay(2), undo: replay(1), bytes};
    if (field === 'formats') metadata.formats = edits;
    if (this.recoveryEnabled && note === valueFormats && field === 'formats') metadata.valueEdits = edits;
    return metadata;
  }
  // Gives cells other formats, as changeEntries says them. Where the number format changes, what the cell holds is read again from the number
  // beneath it, as it will be when the workbook is opened again: a date in the General format is its serial number. No number changes, so
  // there is nothing to calculate, and no result goes out of date.
  changeFormats(metadata, rows = this.rows, cols = this.columns.length) {
    if (!metadata) return false;
    const columns = new Map(), turns = [];
    for (const edit of metadata.formats ?? []) {
      const [key, previous, next] = edit, [c, r] = key.split(',').map(Number), format = this.numberFormatOf(next, c, r);
      if (format === this.numberFormatOf(previous, c, r)) continue;
      turns.push([c, r]);
      const kind = this.cols[c]?.kindAt(r) ?? BLANK, number = kind === NUMBER || isTime(kind) ? this.numberAt(c, r) : NaN;
      if (Number.isNaN(number) || this.readOnly(c, r)) continue;
      const reads = this.readNumber(number, format ?? 'General');
      if (reads.kind === kind) continue;
      if (!columns.has(c)) columns.set(c, []);
      columns.get(c).push([r, reads.kind, number, reads.text]);
    }
    let bytes = 0;
    const patches = [...columns].map(([c, cells]) => {
      const col = this.cols[c], rows = Uint32Array.from(cells, cell => cell[0]), side = () => ({num: new Float64Array(rows.length), kind: new Uint8Array(rows.length), text: new Map()});
      const patch = {col: c, rows, before: side(), after: side()};
      cells.forEach(([r, kind, number, text], i) => {
        for (const [at, k, n, t] of [[patch.before, col.kindAt(r), col.numAt(r), col.get(r)], [patch.after, kind, number, text]]) {
          at.kind[i] = k; at.num[i] = n;
          if (k !== NUMBER || Number.isNaN(n)) { at.text.set(i, t); bytes += 2 * t.length; }
        }
      });
      bytes += 22 * rows.length;
      return patch;
    });
    return this.commitStep({patches, looks: true, oldRows: this.rows, newRows: rows, oldCols: this.columns.length, newCols: cols, bytes, inserts: []},
      this.withResultFormats(metadata, turns));
  }
  // The results of formulas are no part of the step: each is read as its cell shows it at the time.
  withResultFormats(metadata, turns) {
    if (!turns.length) return metadata;
    const results = () => {
      for (const [c, r] of turns) {
        const col = this.cols[c], kind = col?.kindAt(r) ?? BLANK;
        if (kind !== NUMBER && !isTime(kind) || !this.readOnly(c, r)) continue;
        const number = this.numberAt(c, r), reads = this.readNumber(number, this.numberFormatAt(c, r));
        if (reads.kind !== kind && !Number.isNaN(number)) col.write(r, reads.kind, number, reads.text);
      }
    };
    return {...metadata, bytes: (metadata.bytes ?? 0) + 16 * turns.length,
      redo: () => { metadata.redo(); results(); }, undo: () => { metadata.undo(); results(); }};
  }
  // The text of a cell as a label in an analysis: a date without its midnight, so that 2020-06-05 is one group whether it was typed or
  // read from a file, and a duration in hours.
  label(c, r) {
    const text = this.get(c, r), kind = this.kind(c, r);
    return kind === 'datetime' ? text.replace(MIDNIGHT, '') : kind === 'timespan' ? shownDuration(text) : text;
  }
  // What the editors show of a cell: its label, and a number where the worksheet shows percentages as that percentage, with all its digits.
  entry(c, r) {
    const hundredfold = Number(this.get(c, r)) * 100;
    return this.kind(c, r) === 'number' && percentage(this.entryFormat(c, r)) && Number.isFinite(hundredfold) ? Number(hundredfold.toPrecision(15)) + '%' : this.label(c, r);
  }
  // The text of a cell in another program or a text file: a date without a time where the worksheet shows none, and a duration in hours.
  // (Until results are in, the marks ≈ stand where the cells were before the last change.)
  // A date imported from text can have its format only in the cell's type.
  // A pasted formula or spill replaces that type, so keep the format separately.
  implicitTimeStyle(c,r) {
    const kind=this.cols[c]?.kindAt(r);
    if (isTime(kind) && this.numberFormatAt(c,r)===undefined)
      return {...this.formats.get(c+','+r),numberFormat:valueFormat(kind,this.get(c,r))};
  }
  heldOrSaved(c,r) {
    const reason=this.calcWarnings?.get(c+','+r);
    return reason==='held' || reason==='saved';
  }
  checkCopySource(c,r) {
    if (this.localCalculation && !this.formulasStale && (this.calcPreview?.has(c+','+r) || this.heldOrSaved(c,r)))
      throw new Error(this.whyUnusable(c,r)+' Copy other cells.');
  }
  plainText(c, r) {
    this.checkCopySource(c,r);
    const text = this.get(c, r), kind = this.kind(c, r);
    return kind === 'timespan' ? shownDuration(text) :
      kind === 'datetime' && numberFormat(this.formats.get(c + ',' + r)?.numberFormat).day ? text.replace(MIDNIGHT, '') : text;
  }
  // The texts by which a search for `query` finds a cell: what it holds, and what the worksheet shows where the column is wide enough. The
  // figures of a number after its first 15, which Excel does not have and the worksheet does not show, count only in a search for so many.
  searchTexts(c, r, query) {
    const text = this.get(c, r), kind = this.kind(c, r);
    return kind === 'text' ? [text] : [kind === 'number' && !manyFigures(query) ? firstFigures(text) : text, displayText(text, kind, this.numberFormatAt(c, r))];
  }
  // The number format of a cell as far as it says what a number in it is. The look of a cell comes without one past the reader's limit for
  // formatted cells and in Excel's own East Asian formats: the reader then gives a code for the cells of dates, times and percentages, by
  // where they stand in the file (WorkbookAppearance.cs, FormatRuns).
  numberFormatAt(c,r) { return this.numberFormatOf(this.formats.get(c+','+r),c,r); }
  // The same for a cell with this look. Undefined where nothing says it: a CSV file has no formats, and an Excel file tells of no cell in the General format.
  numberFormatOf(own,c,r) {
    if (own?.numberFormat || own?.reset) return own.numberFormat ?? 'General';
    if (!this.fileFormats?.size && !this.shifts.length) return undefined;
    const origin=this.shifts.length ? formatOrigin(this,c,r) : {c,r}, runs=origin?.format ? undefined : this.fileFormats?.get(origin?.c);
    if (!runs) return origin?.format;
    let low=0, high=runs.length;
    while (low<high) { const middle=(low+high)>>1; if (runs[middle].last<origin.r) low=middle+1; else high=middle; }
    return runs[low]?.first<=origin.r ? runs[low].code : undefined;
  }
  // The number format by which an entry is read. A column's name, such as a year, is not a value of the column.
  entryFormat(c, r) { return this.headerRow && r === 0 ? undefined : this.formats.get(c + ',' + r)?.numberFormat; }
  // Empties these cells, formulas included.
  clear(edits) { return this.apply(edits, this.rows, this.columns.length, [], null, false, true); }
  apply(edits, rows = this.rows, cols = this.columns.length, inserts = [], metadata = null, typed = false, taking = typed, copies) {
    const byColumn = new Map();
    for (const [c, r, value, kind, number = NaN] of edits) {
      let b = byColumn.get(c);
      if (!b) byColumn.set(c, b = {col: c, rows: [], nums: [], texts: new Map(), kinds: []});
      const text = String(value), n = kind && kind !== 'number' ? number : canonical(text);
      b.rows.push(r); b.nums.push(n); b.kinds.push(typeof kind === 'string' && KIND_INDEX.has(kind) ? kind : undefined);
      if (Number.isNaN(n) || kind && kind !== 'number') b.texts.set(b.rows.length - 1, text);
    }
    return this.applyBatches([...byColumn.values()], rows, cols, inserts, metadata, typed, taking, copies);
  }
  // taking: whether the edit may take the place of formulas: what the user types, pastes or clears may, what an analysis writes may not.
  // The recovery of a worksheet names the cells (worksheet-recovery.mjs).
  // A value stays what it was given as: where the cell's number format would make a date of a number, or something else of a date or a time,
  // the cell takes a format of the value's own in the same step, as the workbook writer would give it (WorkbookCellStyles.cs).
  applyBatches(batches, rows = this.rows, cols = this.columns.length, inserts = [], metadata = null, typed = false, taking = typed, copies) {
    if (this.locked) throw new Error('This worksheet is locked.');
    if (rows > MAX_ROWS || cols > MAX_COLS) throw new Error('This exceeds the Excel worksheet dimensions.');
    if (inserts.length && this.autoFilter) throw new Error('Remove AutoFilter before inserting results.');
    const preview = this.cols.slice(), origins = new Map(this.cols.map((col,c) => [col,c]));
    for (const ins of inserts) {
      if (!Number.isInteger(ins.col) || !Number.isInteger(ins.count) || ins.col < 0 || ins.count < 1 || ins.col + ins.count > MAX_COLS) throw new Error('Invalid column insertion.');
      if (preview.some((col,c) => c >= MAX_COLS-ins.count && c >= ins.col && (col.count || col.formula.size || col.extra.size || col.rMetadata || col.displayWidth))) throw new Error('No room to insert columns.');
      while (preview.length < ins.col) preview.push(new Column());
      preview.splice(ins.col,0,...Array.from({length:ins.count},() => new Column()));
      preview.length = Math.min(preview.length, MAX_COLS);
    }
    const merges=projectedMerges(this.mergedRegions,inserts);
    const styled = metadata?.formats && new Map(metadata.formats.map(([key,, next]) => [key, next])), followed = [];
    // Copies carry an expression separately from their blank placeholder. They must pass
    // the same checks as a typed formula, before this step can change even one value.
    const patches = [], taken = new Map(), written = [], kept = new Set(), turns = [];
    let copyBytes = 0;
    const sheets = copies?.size ? this.formulaSheetNames?.() : undefined;
    if (copies?.size && (!this.formulaAuthoring || inserts.length || !taking))
      throw Error('Choose a worksheet where formulas can be entered.');
    if (taking && this.formulaAuthoring && !inserts.length) for (const {col: c, rows: edited} of batches) for (const r of edited) {
      if (!this.cols[c]?.formula.has(r) || taking !== true && !taking.has(c + ',' + r) || !this.replaceable(c, r)) continue;
      const key = c + ',' + r;
      // As in typeFormula, keep the original formula if it already reads this way.
      // Re-entering its displayed @ or # can lose a hold on the file's spelling.
      if (copies?.has(key) && sameCopiedFormula(copies.get(key).body, this.editableExpression(c, r), sheets, this.formulaNames)) {
        kept.add(key);
        if (styled?.has(key)) turns.push([c, r]);
        continue;
      }
      if (taken.size >= 100000 && !taken.has(key)) throw new Error('Edit a smaller range at a time.');
      taken.set(key, [c, r]);
    }
    // The cells that an array fills are nobody's once its formula goes: what they show is no part of the step.
    const freed = taken.size ? this.calculationRegions?.filter(a => a.arrayKind === 'dynamic' && taken.has(a.firstColumn + ',' + a.firstRow) &&
      (a.lastColumn > a.firstColumn || a.lastRow > a.firstRow)) ?? [] : [];
    let bytes = inserts.length ? inserts.length*retainedLayoutBytes(this) : 0;
    for (const b of batches) {
      const c = b.col;
      if (c < 0 || c >= MAX_COLS) throw new Error('Cell is outside the worksheet.');
      const col = preview[c] ?? new Column(), n = b.rows.length;
      // The column before this step's insertions (-1 for one they add), whose array, spill and data-table results are
      // read-only as formula cells are: Excel's save keeps them for the anchor's formula, and refuses an edit to one.
      let before = c;
      for (let i = inserts.length - 1; i >= 0 && before >= 0; i--) {
        const {col: at, count} = inserts[i];
        if (before >= at + count) before -= count; else if (before >= at) before = -1;
      }
      const results = before >= 0 && this.formulaResultSpans(before).length > 0;
      const merged = merges.length ? merges.filter(m=>m.firstColumn<=c && c<=m.lastColumn) : null;
      // Last write to a cell wins; collect the distinct rows in order of first appearance.
      const index = new Map();
      for (let i = 0; i < n; i++) {
        const r = b.rows[i];
        if (r < 0 || r >= MAX_ROWS) throw new Error('Cell is outside the worksheet.');
        index.set(r, i);
      }
      const rowsOut = new Uint32Array(index.size), beforeNum = new Float64Array(index.size), beforeKind = new Uint8Array(index.size), beforeText = new Map(),
        afterNum = new Float64Array(index.size), afterKind = new Uint8Array(index.size), afterText = new Map();
      const moved = b.recoveryInputs ? b.recoveryInputs.some(x => x !== null) : b.kinds?.some(Boolean);
      const beforeInput = moved ? new Uint8Array(index.size) : null, afterInput = moved ? new Uint8Array(index.size) : null;
      let k = 0, changed = 0;
      for (const [r, i] of index) {
        let num = b.nums[i], text = b.texts.get(i) ?? (Number.isNaN(num) ? '' : String(num));
        const goes = taken.has(c + ',' + r), free = !goes && freed.some(a => c >= a.firstColumn && c <= a.lastColumn && r >= a.firstRow && r <= a.lastRow);
        const copy = copies?.get(c + ',' + r);
        if (copy) {
          const key = c + ',' + r, same = kept.has(key);
          if (text || !Number.isInteger(c) || !Number.isInteger(r) || free || (!goes && !same && this.readOnly(c,r)))
            throw Error(this.protectedFormula(c,r));
          if (this.textAwaited(c,r) || this.formulaNow(c,r)===null)
            throw Error('Wait for recalculation before copying formulas.');
          if (merged?.some(m=>r>=m.firstRow && r<=m.lastRow))
            throw Error('Choose a cell outside a merged range.');
          const {body, dynamic} = parseNewEntry('='+copy.body,sheets,this.formulaNames);
          if (!body || body!==copy.body || typeof copy.dynamic!=='boolean')
            throw Error('Copy a formula that can be entered here.');
          this.beforeFormula?.(body,c,r);
          if (same) continue;
          // Keep an array an array. Also allow a translated range to grow from one cell to several.
          const array = dynamic || copy.dynamic;
          written.push({c,r,key,body,array,previous:this.authoredFormulas.get(key)});
          copyBytes += 320 + 4*body.length;
          if (written.length>100000 || copyBytes>UNDO_BYTES) throw Error('Copy a smaller range of formulas at a time.');
        }
        const current = free ? '' : col.get(r);
        const flags = col.flagsAt(r), input = flags >>> INPUT_SHIFT;
        const explicit = b.kinds?.[i], format = this.formats.size ? this.entryFormat(c, r) : undefined;
        let original = input ? {kind: KINDS[input - 1]} : flags & LOADED ? this.loaded(origins.get(col), r) : undefined;
        // What a formula of the file gave says nothing of the kind of a value that takes its place.
        if (original?.formula) original = undefined;
        // As in Excel, a number typed over text is a number, and one typed in a cell with Excel's Text format is text. A column's name stays text.
        if (typed && numberFormat(format).kind === 'text') original = {kind: 'text'};
        else if (typed && original?.kind === 'text' && !(this.headerRow && r === 0) && !this.stylesOmitted) original = undefined;
        if (!typed && format && Number.isNaN(num) && text !== current && !explicit && !inserts.length && original?.kind !== 'text') {
          const pasted = pastedNumber(text, format);
          if (pasted !== undefined) text = String(num = pasted);
        }
        const kind = text === '' ? BLANK : explicit ? KIND_INDEX.get(explicit) : deriveKind(text, original);
        const oldKind = free ? BLANK : col.kindAt(r);
        num = kind === NUMBER ? (Number.isNaN(num) ? canonical(text) : num) : isTime(kind) ? num : NaN;
        if ((kind === NUMBER || isTime(kind)) && (styled || this.formats.size || this.fileFormats?.size)) {
          const key = c + ',' + r, look = styled?.has(key) ? styled.get(key) : before < 0 ? undefined : this.formats.get(before + ',' + r);
          const shown = before < 0 ? look?.numberFormat : this.numberFormatOf(look, before, r), number = Number.isNaN(num) ? numberOf(kind, text, this.date1904) : num;
          if (shown !== undefined && (kind === NUMBER ? shownAsTime(number, shown) : !Number.isNaN(number) && this.readNumber(number, shown).kind !== kind))
            followed.push([key, look, {...look, numberFormat: valueFormat(kind, text)}]);
        }
        if (!goes && !free && (col.formula.has(r) || results && this.formulaResult(before, r)) && (text !== current || kind !== oldKind)) {
          if (this.formulaAuthoring) {
            if (this.textAwaited(before,r))
              throw new Error('Wait until the worksheet has been calculated, then change this formula.');
            if (this.editableExpression(before,r)!==null && !this.whyArrayStays(before,r))
              throw new Error('Cell '+columnName(before)+(r+1)+' holds a formula. Clear the cell first.');
          }
          throw new Error(this.protectedFormula(before, r));
        }
        // What takes the place of a formula is part of the step also where it is what the formula gave: Redo and the recovery of the
        // worksheet write it into a cell that may show no result yet.
        if (!copy && !goes && text === current && kind === oldKind && (!isTime(kind) || Number.isNaN(num) || num === this.numberAt(before, r))) continue;
        if (text && merged?.some(m=>r>=m.firstRow && r<=m.lastRow && (c!==m.firstColumn || r!==m.firstRow)))
          throw new Error('Only the top left cell of a merged range can hold a value. Unmerge the cells in Excel first.');
        rowsOut[k] = r;
        if (moved) {
          beforeInput[k] = input;
          // Zero means no override. A moved blank (kind 0) must override a former text cell too.
          afterInput[k] = b.recoveryInputs?.[i] ?? (explicit ? kind + 1 : input);
        }
        beforeKind[k] = oldKind; beforeNum[k] = free ? NaN : col.numAt(r);
        if (oldKind !== BLANK && (oldKind !== NUMBER || Number.isNaN(beforeNum[k]))) beforeText.set(k, current);
        afterKind[k] = kind; afterNum[k] = num;
        if (kind !== BLANK && (kind !== NUMBER || Number.isNaN(num))) afterText.set(k, text);
        rows = Math.max(rows, r + 1);
        k++; changed++;
      }
      cols = Math.max(cols, c + 1);
      if (changed) {
        // A large paste can change only one cell. Copy sparse patches so Undo
        // doesn't pin the whole paste. For dense edits keep the original buffers
        // and charge their actual allocation, including unused capacity.
        const retain = a => !a || k === index.size ? a :
          k * 2 < index.size ? a.slice(0, k) : a.subarray(0, k);
        const patch = {col: c, rows: retain(rowsOut),
          before: {input: retain(beforeInput), num: retain(beforeNum), kind: retain(beforeKind), text: beforeText},
          after: {input: retain(afterInput), num: retain(afterNum), kind: retain(afterKind), text: afterText}};
        patches.push(patch);
        bytes += patch.rows.buffer.byteLength;
        for (const side of [patch.before,patch.after])
          bytes += side.num.buffer.byteLength + side.kind.buffer.byteLength + (side.input?.buffer.byteLength ?? 0);
        for (const t of beforeText.values()) bytes += t.length * 2;
        for (const t of afterText.values()) bytes += t.length * 2;
      }
    }
    if (written.length + kept.size !== (copies?.size ?? 0)) throw Error('Check the range of formulas to copy.');
    if (turns.length) metadata = this.withResultFormats(metadata, turns);
    if (followed.length) metadata = together(metadata, this.entriesStep('formats', followed, valueFormats));
    if (!patches.length && rows === this.rows && cols === this.columns.length && !inserts.length && !metadata && !taken.size) return false;
    const step = {patches, oldRows: this.rows, newRows: rows, oldCols: this.columns.length, newCols: cols, bytes, inserts: inserts.map(i => ({col: i.col, count: i.count}))};
    if (taken.size) {
      const formulas = this.formulasTaken([...taken.values()]), others = metadata;
      step.taken = [...taken.values()];
      step.frees = freed.length > 0;
      metadata = {...others, valueEdits: others ? others.valueEdits : [], bytes: formulas.bytes + (others?.bytes ?? 0),
        redo: () => { others?.redo(); formulas.redo(); }, undo: () => { formulas.undo(); others?.undo(); }};
    }
    if (written.length) {
      // Even cells that were already empty have a patch. The session therefore hears
      // of the entire block on edit, Undo and Redo, including formerly empty anchors.
      step.copies = written;
      const arrays = new Set(written.filter(x=>x.array).map(x=>x.key));
      if (arrays.size) step.frees = true;
      const install = forward => {
        if (arrays.size) {
          this.formulaRegions = this.formulaRegions.filter(a=>!arrays.has(a.firstColumn+','+a.firstRow));
          this.formulaIndex = null;
        }
        for (const {c,r,key,body,array,previous} of written) {
          const formulas = this.col(c).formula;
          for (const field of ['calcErrors','calcPreview','calcWarnings','calcRewrites']) this[field]?.delete(key);
          this.staleTexts.delete(key);
          if (forward) {
            formulas.set(r,body);
            this.authoredFormulas.set(key,array ? '~D~'+body : body);
            if (array) this.formulaRegions.push({firstColumn:c,lastColumn:c,firstRow:r,lastRow:r,arrayKind:'dynamic'});
          } else {
            formulas.delete(r);
            if (previous) this.authoredFormulas.set(key,previous);
            else this.authoredFormulas.delete(key);
          }
        }
        this.formulasStale = true;
      };
      metadata = together(metadata,{bytes:copyBytes,valueEdits:[],redo:()=>install(true),undo:()=>install(false)});
    }
    return this.commitStep(step, metadata);
  }
  // With `movesCells`, a formula result may change as well as the layout. `shift` says what moved, for the formula
  // session (worksheet-shifts.mjs, formula-session.mjs). `rewords`: formulas may read differently afterwards, though no cell moves.
  change(redo, undo, bytes = 0, canUndo, movesCells = false, shift, rewords = movesCells) {
    return this.commitStep({patches:[]}, {redo,undo,bytes,canUndo,movesCells,shift,rewords});
  }
  commitStep(step, metadata) {
    if (this.locked) throw new Error('This worksheet is locked.');
    step.metadata = metadata;
    step.bytes = (step.bytes ?? 0) + (metadata?.bytes ?? 0);
    if (rewords(step)) {
      this.beforeRewording?.(metadata?.shift?.op);
      step.bytes += this.formulaTexts?.()?.bytes ?? 0;
    }
    if (step.bytes > UNDO_BYTES) throw new Error('This edit is too large to undo. Select a smaller range.');
    this.replay(step, true);
    // undoBytes counts the steps held for undo and redo. A new edit discards the redo steps, which then no longer count before the
    // budget is applied, so abandoned steps cannot push out ones that can still be undone (reliability audit A10).
    for (const s of this.redoStack) this.undoBytes -= s.bytes;
    this.redoStack = [];
    step.order = editHistory.edited = ++editHistory.steps;
    this.undoStack.push(step);
    this.undoBytes += step.bytes;
    while (this.undoStack.length > UNDO_STEPS || this.undoBytes > UNDO_BYTES && this.undoStack.length > 1) {
      const expired = this.undoStack.shift();
      this.undoBytes -= expired.bytes;
      this.expiredOrder = expired.order;
    }
    return true;
  }
  // The compact legacy writer protocol is a projection of the change list.
  // This never records another copy of the edit or its retained Undo data.
  get inserts() {
    return this.shifts.filter(s=>s.analysis).map(s=>({col:s.col,count:s.width}));
  }
  shiftColumns(ins, forward) {
    trackLegacy(this,ins,forward);
    if (forward) {
      while (this.cols.length < ins.col) this.cols.push(new Column());
      this.cols.splice(ins.col,0,...Array.from({length:ins.count},() => new Column()));
      this.columns.splice(ins.col,0,...Array.from({length:ins.count},(_,c) => columnName(ins.col+c)));
      this.cols.length = Math.min(MAX_COLS, this.cols.length);
    } else { this.cols.splice(ins.col, ins.count); this.columns.splice(ins.col,ins.count); }
    const moved = new Map();
    for (const [key,cell] of this.originals) {
      let [c,r] = key.split(',').map(Number);
      if (forward && c >= ins.col) c += ins.count;
      else if (!forward && c >= ins.col + ins.count) c -= ins.count;
      else if (!forward && c >= ins.col) continue;
      moved.set(`${c},${r}`, {...cell, col:c});
    }
    this.originals = moved;
  }
  // Empties cells that an array filled, and notes in `pages` which pages they lie on.
  emptySlots(slots, pages = new Set()) {
    const stride = MAX_ROWS / CHUNK;
    for (const [c,r] of slots) {
      const col = this.cols[c];
      if (!col?.chunk(r,false)) continue;
      col.write(r,BLANK,NaN,'');
      pages.add(c * stride + (r >> CHUNK_BITS));
    }
    return pages;
  }
  // Gives back those of the pages on which nothing is left. Several arrays can share a page, as can blank cells that
  // carry edit or load flags.
  dropEmptyPages(pages) {
    const stride = MAX_ROWS / CHUNK;
    for (const page of pages) {
      const chunks = this.cols[Math.floor(page / stride)].chunks, index = page % stride, ch = chunks.get(index);
      if (ch && emptyPage(ch)) chunks.delete(index);
    }
  }
  clearOrdinarySpillSlots(slots) {
    if (slots.length) this.dropEmptyPages(this.emptySlots(slots));
  }
  clearSpills(keepBounds=false) {
    if (!this.calculationAreas) return;
    // The cells an array fills keep their last results until the formula session's next answer replaces them
    // (engine-calculation.mjs); they are stale meanwhile, and read-only as before. Before rows or columns move they
    // are emptied like any other, and the session's answer fills them where they belong.
    if (keepBounds) return;
    this.clearOrdinarySpillSlots(this.calculationSlots);
    this.calculationAreas=this.calculationSlots=this.formulaIndex=null;
  }
  // Whether a step writes into cells that an array fills now: Undo of a deletion brings back the value that was in the array's way. The
  // cells are the array's until then, and are emptied before the step's own values come.
  writesIntoArray(step) {
    const areas = this.calculationAreas;
    return !!areas && step.patches.some(({col, rows}) => rows.some(r => this.formulaResult(col, r) &&
      areas.some(a => col >= a.firstColumn && col <= a.lastColumn && r >= a.firstRow && r <= a.lastRow)));
  }
  replay(step, forward) {
    // Check before clearing any spill cells, also on Undo and Redo. An earlier insertion can itself have grown the array.
    if (step.metadata?.shift) checkSpillShift(this, step.metadata.shift.op, forward);
    const rewording = rewords(step);
    // How the formulas of the workbook read before the change, for its Undo (WorkbookStore.reworded).
    if (rewording && forward) step.texts = this.formulaTexts?.();
    const frees = step.frees === true || step.frees === (forward ? 'redo' : 'undo');
    const clear = step.inserts?.length || step.metadata?.movesCells || frees || this.writesIntoArray(step);
    // In a formula fill the store can roll back every patch if a write fails.
    // Retire old spill children only after that succeeds. A patch can itself
    // restore a blocker on Undo, so that cell must keep its restored value.
    const retire = clear && step.copies && this.calculationSlots;
    if (clear && !retire) this.clearSpills();
    this.replayStep(step, forward);
    if (retire) {
      if (retire.length) {
        const touched=new Map(step.patches.map(p=>[p.col,new Set(p.rows)]));
        const obsolete=function* () {
          for (const [c,r] of retire) if (!touched.get(c)?.has(r)) yield [c,r];
        };
        this.dropEmptyPages(this.emptySlots(obsolete()));
      }
      this.calculationAreas=this.calculationSlots=this.formulaIndex=null;
    }
    if (rewording) this.reworded?.(forward ? null : step.texts);
    // The formula session is told which cells the step touched (formula-session.mjs).
    this.onReplay?.(step, forward);
    if (this.recoveryEnabled) {
      this.recoveryAction = {step,version:this.version,verb:!forward ? 'undo' : step.order ? 'redo' : 'edit'};
    }
    if (this.localCalculation) this.formulasStale=true;
    if (step.authoredFormula || step.taken || step.patches.length && !step.looks || step.inserts?.length || step.metadata?.movesCells) this.valueSteps += forward ? 1 : -1;
  }
  replayStep(step, forward) {
    const changes=step.inserts??[], applied=[], oldExtent=this.cols.length;
    const applyLayout=step.metadata && step.oldRows!==undefined;
    if (step.metadata && !applyLayout) {
      if(forward)step.metadata.redo();else step.metadata.undo();
      this.version++;
      return;
    }
    let metadataApplied=false,inserted=0;
    try {
      if (!forward && applyLayout) { metadataApplied=true; step.metadata.undo(); }
      if (forward) for (const ins of changes) { this.shiftColumns(ins,true); inserted++; }
      for (const p of step.patches) {
        const col = this.col(p.col), side = forward ? p.after : p.before;
        // Retain only flags, not a second copy of the values. The patch already
        // contains the inverse values, including their exact source types.
        const part={p,col,flags:new Uint8Array(p.rows.length),written:0};
        applied.push(part);
        for (let i = 0; i < p.rows.length; i++) {
          const r = p.rows[i], flags = col.flagsAt(r);
          part.flags[i]=flags;
          part.written=i+1;
          this.keepLoaded(p.col, r);
          if (side.input) col.setFlags(r, (col.flagsAt(r) & (LOADED | MODIFIED)) | (side.input[i] << INPUT_SHIFT));
          col.write(r, side.kind[i], side.num[i], side.text.get(i) ?? '');
        }
      }
      if (forward && applyLayout) { metadataApplied=true; step.metadata.redo(); }
    } catch (error) {
      if (metadataApplied && forward) step.metadata.undo();
      for (const {p,col,flags,written} of applied.reverse()) {
        const side=forward?p.before:p.after;
        for(let i=written-1;i>=0;i--) {
          const r=p.rows[i];
          Column.prototype.write.call(col,r,side.kind[i],side.num[i],side.text.get(i)??'');
          if(flags[i]&LOADED && !(flags[i]&MODIFIED))this.originals.delete(`${p.col},${r}`);
          col.setFlags(r,flags[i]);
        }
      }
      if (metadataApplied && !forward) step.metadata.redo();
      while(inserted>0)this.shiftColumns(changes[--inserted],false);
      if(this.cols.length>oldExtent)this.cols.length=oldExtent;
      throw error;
    }
    if (!forward) for (const ins of [...changes].reverse()) this.shiftColumns(ins,false);
    this.version++;
    if (step.oldRows !== undefined) {
      this.rows = forward ? step.newRows : step.oldRows;
      this.growColumns(forward ? step.newCols : step.oldCols);
      this.showAreas();
    }
  }
  // The worksheet reaches as far as the arrays fill it, also after an Undo that takes its size back.
  showAreas() {
    for (const {lastColumn, lastRow} of this.calculationAreas ?? []) {
      if (lastColumn >= this.columns.length) this.growColumns(lastColumn + 1);
      if (lastRow >= this.rows) this.rows = lastRow + 1;
    }
  }
  undo() {
    if (this.locked) return false;
    if (this.undoStack.at(-1)?.metadata?.canUndo?.()===false) return false;
    const s = this.undoStack.at(-1);
    if (!s) return false;
    this.replay(s, false);
    this.undoStack.pop();
    s.undone = ++editHistory.steps;
    this.redoStack.push(s);
    return true;
  }
  redo() {
    if (this.locked) return false;
    const s = this.redoStack.at(-1);
    if (!s || s.metadata?.canUndo?.()===false) return false;
    this.replay(s, true);
    this.redoStack.pop();
    this.undoStack.push(s);
    return true;
  }
  // Paste delimited text at (c, r) without materialising it as rows of strings.
  paste(c, r, text, delimiter = '\t', destination, options) {
    const cells = this.pasting(options);
    const shape = scanDelimited(text, delimiter, (x, y, field) => cells.put(destination ? destination.col(x) : c + x, destination ? destination.row(y) : r + y, field, x, y));
    if (r + shape.rows > MAX_ROWS || c + shape.cols > MAX_COLS) throw new Error('This exceeds the Excel worksheet dimensions.');
    return cells.done();
  }
  // Collects the fields of a paste, field (x, y) of the text for one cell or several, and applies them as one Undo step. As on Windows,
  // pasted text is read as if it had been typed, so that a date is a date. A cell that was text where StatsDirect copied it stays text
  // (`wasText`), and the table of a form keeps every field as it is (`literal`). A cell copied in Excel (`cell`, excel-clipboard.mjs) is the
  // value that Excel holds and takes its number format, also General, unless only values are pasted (`keepFormats`). A column's name is
  // what Excel shows.
  pasting({wasText, cell, timeAt, keepFormats = false, literal = false} = {}) {
    const batches = new Map(), formats = [], plain = new Map();
    const setFormat = (col, row, numberFormat) => {
      const key = col + ',' + row, before = this.formats.get(key);
      if (!before && !plain.has(numberFormat)) plain.set(numberFormat, {numberFormat});
      formats.push([key, before ? {...before, numberFormat} : plain.get(numberFormat)]);
    };
    const put = (col, row, field, x, y) => {
      if (!Number.isInteger(col) || !Number.isInteger(row) || col < 0 || row < 0 || col >= MAX_COLS || row >= MAX_ROWS) throw new Error('This exceeds the Excel worksheet dimensions.');
      let b = batches.get(col), n = canonical(field), text = field, kind;
      if (!b) batches.set(col, b = {col, rows: [], nums: [], texts: new Map(), kinds: []});
      const known = this.headerRow && row === 0 ? undefined : cell?.(x, y);
      let number = NaN;
      if (known) {
        ({text, kind, number = NaN} = known);
        // A date's number is one of the workbook that it was copied from, which may count its days from another year.
        if (kind === 'datetime' && this.date1904) number = NaN;
        const {format = 'General'} = known;
        if (!keepFormats && format !== (this.formats.get(col + ',' + row)?.numberFormat ?? 'General')) setFormat(col, row, format);
      } else if (field && wasText?.(x, y)) kind = 'text';
      else if (field && !literal && (Number.isNaN(n) || this.formats.size || this.fileFormats?.size)) {
        const read = this.read(col, row, field, true);
        if (read) ({text, kind, number = NaN} = read);
        if (timeAt && (kind === 'datetime' || kind === 'timespan')) {
          const serial = timeAt(x, y, kind);
          if (Number.isFinite(serial)) number = serial;
        }
        if (read?.format) setFormat(col, row, read.format);
      }
      if (kind) n = kind === 'number' ? canonical(text) : number;
      b.rows.push(row); b.nums.push(n); b.kinds.push(kind);
      if (Number.isNaN(n) || kind && kind !== 'number') b.texts.set(b.rows.length - 1, text);
    };
    const done = () => this.applyBatches([...batches.values()], this.rows, this.columns.length, [], this.changeEntries('formats', formats, valueFormats), !literal, true);
    return {put, done};
  }
  paired(c1, c2, start = this.headerRow ? 1 : 0, end = this.usedRows()) {
    if (this.headerRow) start = Math.max(1, start);
    if (c1 < 0 || c2 < 0 || c1 >= this.columns.length || c2 >= this.columns.length) throw new Error('Choose columns that exist in this worksheet.');
    if (this.arraysAwaited([c1, c2], start)) throw new Error(this.whyAwaited);
    if (c1 === c2) throw new Error('Choose two different columns.');
    const axes = hiddenAxes(this);
    if (axes.columns.hidden(c1) || axes.columns.hidden(c2)) throw new Error('A selected column is hidden.');
    const before = [], after = [];
    for (let r = start; r < end; r++) {
      if (axes.rows.hidden(r)) continue;
      try {
        const unavailable = [c1, c2].filter(c => this.formulaUnavailable(c, r));
        const why = unavailable.length && this.whyUnusable(unavailable[0], r);
        if (why) throw new Error(why);
        if (unavailable.some(c => this.get(c, r) === '' && this.cols[c].extra.get(r)?.savedEmpty !== true)) throw new Error('A formula has no saved result. Recalculate and save this workbook in Excel before analysing it.');
        if (unavailable.length) throw new Error('This selection contains formula results that may be out of date. Save, recalculate in Excel, and reopen the workbook before analysing these cells.');
        before.push(numeric(this.get(c1, r)));
        after.push(numeric(this.get(c2, r)));
      } catch (e) {
        throw new Error(`Row ${r + 1}: ${e.message} Correct the cell or leave it blank for missing data.`);
      }
    }
    if (before.filter((v, i) => v !== null && after[i] !== null).length < 2) throw new Error('At least two complete numeric pairs are needed.');
    return {
      before,
      after,
      labels: [this.columnTitle(c1), this.columnTitle(c2)],
      range: `${columnName(c1)}${start + 1} and ${columnName(c2)}${start + 1}, ${before.length} rows`
    };
  }
  columnTitle(c, axes = hiddenAxes(this)) {
    if (axes.columns.hidden(c) || (this.excelRows && axes.rows.hidden(0))) return `Column ${columnName(c)}`;
    return this.excelRows ? this.headerRow ? this.get(c, 0) || `Column ${columnName(c)}` : `Column ${columnName(c)}` : this.columns[c];
  }
  // The worksheet as CSV or TSV text. With a limit (bytes of the file in UTF-8, with its byte-order mark), a worksheet whose
  // file would be larger is refused before it is built, from the least it could be (a separator between each pair of columns
  // and a line ending on every row), and then as the rows are written.
  csv(delimiter = ',', limit = Infinity) {
    if (![',', '\t'].includes(delimiter)) throw new Error('Unsupported field separator.');
    const quote = s => s.includes(delimiter) || /["\r\n]/.test(s) ? '"' + s.replaceAll('"', '""') + '"' : s;
    const end = Math.max(this.csvRows, this.usedRows()), width = this.columns.length, separators = Math.max(width - 1, 0);
    const tooLarge = () => new Error('Saved as CSV or TSV, this worksheet would be larger than 50 MB, the most StatsDirect can open again. Save it as an Excel workbook instead.');
    // The byte-order mark, then every line's separators and line ending; each line's text is added as it is written.
    let bytes = 3 + ((this.excelRows ? 0 : 1) + end) * (separators + 2);
    if (bytes > limit) throw tooLarge();
    const rows = this.excelRows ? [] : [this.columns.map(quote).join(delimiter)];
    if (rows.length && limit !== Infinity && (bytes += utf8Length(rows[0]) - separators) > limit) throw tooLarge();
    for (let r = 0; r < end; r++) {
      const fields = new Array(width);
      for (let c = 0; c < width; c++) fields[c] = quote(this.plainText(c, r));
      const line = fields.join(delimiter);
      if (limit !== Infinity && (bytes += utf8Length(line) - separators) > limit) throw tooLarge();
      rows.push(line);
    }
    return rows.length ? rows.join('\r\n') + '\r\n' : '';
  }
  // The text of a CSV or TSV file of this worksheet. A file holds values only, so a formula result that may be out of date
  // or was never saved is refused rather than written as data, and a file StatsDirect could not open again is refused before
  // it is built (the application checks the exact size again before writing).
  csvFile(delimiter = ',') {
    const unavailable = this.firstUnavailableResult();
    if (unavailable) throw new Error(this.whyUnusable(...unavailable) ||
      `Cell ${columnName(unavailable[0])}${unavailable[1] + 1} holds a formula result that may be out of date or was never saved. Recalculate and save the workbook in Excel, then reopen it, before saving it as CSV or TSV.`);
    return this.csv(delimiter, CSV_FILE_LIMIT);
  }
}
