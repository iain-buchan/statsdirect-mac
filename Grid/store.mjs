import {projectedMerges,trackLegacy,retainedLayoutBytes} from './worksheet-shifts.mjs';
import {hiddenAxes, unavailableRow, firstIndex} from './analysis-visibility.mjs';
import {NUMERIC, keepsDigits, pastedNumber, readEntry} from './typed-entry.mjs';
import {numberFormat, percentage} from './number-format.mjs';
import {shownDuration} from './serial.mjs';
// Typed columnar worksheet store.
//
// Each column keeps its populated rows in 4,096-row chunks: a Float64Array of numeric values
// (NaN where the cell holds no canonical number), a Uint8Array of cell kinds and a Uint8Array
// of flags. Text that is not a canonical number lives in a sparse Map per column, formulas in
// another. A numeric cell therefore costs about ten bytes, so a worksheet of Excel's full
// dimensions (1,048,576 rows by 16,384 columns) is bounded only by the data actually in it.
// The public surface used by the grid, the workbook, CSV, R data and the tutor is kept:
// get, apply, paste, undo/redo, paired, columnTitle, csv, usedRows, headerRow, excelRows,
// csvRows, formulasStale, columns and rows. Cell-level metadata is read through kind(),
// formula() and loaded() instead of a per-cell Map.
export const MAX_ROWS = 1048576,
  MAX_COLS = 16384;
const CHUNK_BITS = 12,
  CHUNK = 1 << CHUNK_BITS,
  MASK = CHUNK - 1;
export const KINDS = ['blank', 'number', 'text', 'datetime', 'timespan', 'boolean', 'error'];
const KIND_INDEX = new Map(KINDS.map((k, i) => [k, i]));
const BLANK = 0, NUMBER = 1, TEXT = 2;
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
// The format by which an entry is read in a cell that holds a date or a duration, where the cell's own is not known.
const VALUE_FORMAT = {datetime: 'm/d/yy h:mm', timespan: '[h]:mm:ss'};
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
export function delimitedText(store, rows, cols) {
  const quote = v => /[\t\n\r"]/.test(v) ? '"' + v.replaceAll('"', '""') + '"' : v;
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
  if (original?.kind === 'datetime' && DATETIME.test(text)) return KIND_INDEX.get('datetime');
  if (original?.kind === 'timespan' && TIMESPAN.test(text)) return KIND_INDEX.get('timespan');
  if (original?.kind === 'boolean' && BOOLEAN.test(text)) return KIND_INDEX.get('boolean');
  const trimmed = text.trim();
  return NUMERIC.test(trimmed) && Number.isFinite(Number(trimmed)) && !keepsDigits(trimmed) ? NUMBER : TEXT;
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
    return k === NUMBER && !Number.isNaN(n) ? String(n) : this.text.get(r) ?? '';
  }
  // Write one cell: kind index, numeric value (NaN when text is stored) and text.
  write(r, kind, num, text) {
    const ch = this.chunk(r, true), i = r & MASK, was = ch.kind[i] !== BLANK;
    if (kind === BLANK) {
      ch.kind[i] = BLANK; ch.num[i] = NaN; this.text.delete(r);
      if (was) { this.count--; if (r === this.max) this.maxDirty = true; }
      return;
    }
    ch.kind[i] = kind; ch.num[i] = num;
    if (Number.isNaN(num)) this.text.set(r, text); else this.text.delete(r);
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
        fn(r, k === NUMBER && !Number.isNaN(n) ? String(n) : this.text.get(r) ?? '', k);
      }
    }
  }
}

// Every edit of a page's workbook takes the next number, whichever worksheet it changes, so that Undo and Redo can go through them in
// order (WorkbookStore.undo). An edit undone before the latest edit can no longer be done again.
export const editHistory = {steps: 0, edited: 0};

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
  // Whether any formula in the worksheet passes this test.
  someFormula(test) {
    for (const col of this.cols) for (const text of col.formula.values()) if (test(text)) return true;
    return false;
  }
  // Excel can save only the anchor expression for an array or data table. Keep the dependent rows as spans in the
  // original worksheet rather than allocating cells: column c's rows covered by a result region, as {firstRow, lastRow}
  // spans sorted by row that neither overlap nor touch (shared, so not to be changed). Columns inserted since the file was
  // loaded have none; the others keep their own.
  formulaResultSpans(c) {
    if (!this.formulaRegions.length) return NO_FORMULA_SPANS;
    let index = this.formulaIndex;
    if (index?.regions !== this.formulaRegions) index = this.formulaIndex = regionIndex(this.formulaRegions);
    let spans = index.byColumn.get(c);
    if (spans) return spans;
    let original = c;
    const piece = original < 0 ? -1 : firstIndex(index.cuts.length, i => index.cuts[i] > original) - 1;
    spans = piece >= 0 && piece < index.spans.length ? index.spans[piece] : NO_FORMULA_SPANS;
    index.byColumn.set(c, spans);
    return spans;
  }
  // Whether a cell of column c from row first to row last lies in an array, spill or What-If Data Table result.
  formulaResultIn(c, first, last) {
    const spans = this.formulaResultSpans(c), i = firstIndex(spans.length, k => spans[k].lastRow >= first);
    return i < spans.length && spans[i].firstRow <= last;
  }
  formulaResult(c, r) { return this.formulaResultIn(c, r, r); }
  // A cell Excel calculates, which the grid shows but does not edit: a formula cell, or a cell of an array, spill or
  // What-If Data Table result, whose formula is its anchor's.
  readOnly(c, r) { return !!this.formula(c, r) || this.formulaResult(c, r); }
  // A formula cell whose value cannot be used: the workbook has been edited since it was opened, so
  // results may be out of date, or the file saved no result. A saved result of empty text (the
  // loader's savedEmpty flag) is a blank cell, not a missing result.
  formulaUnavailable(c, r) {
    if (!this.readOnly(c, r)) return false;
    return this.formulasStale || this.get(c, r) === '' && this.cols[c]?.extra.get(r)?.savedEmpty !== true;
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
    return {col: c, row: r, text: col.get(r), kind: KINDS[col.kindAt(r)], formula: col.formula.get(r) ?? '', ...(col.extra.get(r) ?? {})};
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
      col.write(r, kind, kind === NUMBER ? canonical(text) : NaN, text);
      if (cell.formula) col.formula.set(r, cell.formula);
      if (markLoaded) col.setFlags(r, LOADED);
      const {col: _c, row: _r, text: _t, kind: _k, formula: _f, ...extra} = cell;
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
          if (text === '') kind = BLANK; else col.write(r, kind, NaN, text);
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
    for (let c = 0; c < this.columns.length; c++) {
      const r = this.lastUnavailableIn(c, start);
      if (r >= 0) { rows = Math.max(rows, r + 1); columns.push(c); }
    }
    return {rows, columns};
  }
  lastUnavailableIn(c, start = 0) {
    let last = -1;
    for (const r of this.cols[c]?.formula.keys() ?? []) if (r >= start && r > last && this.formulaUnavailable(c, r)) last = r;
    for (const {firstRow, lastRow} of this.formulaResultSpans(c)) {
      const r = this.unavailableResultRow(c, Math.max(firstRow, start, last + 1), Math.min(lastRow, this.rows - 1), true);
      if (r > last) last = r;
    }
    return last;
  }
  // The first cell of these columns, in rows start to end, whose formula result cannot be used, as [c, r], or null
  // (firstUnavailableResult, for the columns and rows named).
  firstUnavailableIn(columns, start = 0, end = Infinity) {
    for (const c of columns) {
      for (const r of this.cols[c]?.formula.keys() ?? []) if (r >= start && r <= end && this.formulaUnavailable(c, r)) return [c, r];
      for (const {firstRow, lastRow} of this.formulaResultSpans(c)) {
        const r = this.unavailableResultRow(c, Math.max(firstRow, start), Math.min(lastRow, end));
        if (r >= 0) return [c, r];
      }
    }
    return null;
  }
  // Copies become ordinary values, so a formula result that may be out of date or was never saved is refused rather than
  // copied as if it were data.
  columnRecords(columns, rowOffset = 0, header = false) {
    const axes = hiddenAxes(this);
    columns = columns.filter(c => !axes.columns.hidden(c));
    let unavailable = null;
    for (const c of columns) {
      const r = unavailableRow(this,c,axes.rows,0,MAX_ROWS-1);
      if (r >= 0) { unavailable = [c,r]; break; }
    }
    if (unavailable) throw new Error(`Cell ${columnName(unavailable[0])}${unavailable[1] + 1} holds a formula result that may be out of date or was never saved. Recalculate and save the workbook in Excel, then reopen it, to copy these columns.`);
    return columns.map(c => {
      const col = this.cols[c], rows = [], kinds = [], nums = [], texts = new Map();
      if (header) { rows.push(0); kinds.push(TEXT); nums.push(NaN); texts.set(0, this.columnTitle(c)); }
      if (col) col.forEach((r, text, k) => {
        if (k === BLANK || axes.rows.hidden(r)) return;
        const i = rows.length; rows.push(r + rowOffset); kinds.push(k);
        const n = k === NUMBER ? col.numAt(r) : NaN;
        nums.push(n); if (Number.isNaN(n)) texts.set(i, text);
      });
      return {col: c, rows, kinds, nums, texts, formulas: new Map()};
    });
  }
  growColumns(cols) {
    while (this.columns.length < cols) this.columns.push('Variable ' + columnName(this.columns.length));
    this.columns.length = cols;
  }
  // edits: [[col, row, text, kind?]]. An explicit kind (as the grid names them: number, text,
  // datetime, timespan, boolean, error) is kept, as when cells move; otherwise the kind is derived
  // from the text. Returns true if anything changed.
  // What is typed in the worksheet, or in the line above it.
  // An entry is the value that it stands for, and the cell takes its number format with it in one Undo step. A column's name is text.
  type(edits) {
    const values = [], formats = [];
    for (const [c, r, text] of edits) {
      if (text === this.entry(c, r)) continue;
      const read = this.read(c, r, text);
      values.push(read ? [c, r, read.text, read.kind] : [c, r, text]);
      if (read?.format) formats.push([c + ',' + r, {...this.formats.get(c + ',' + r), numberFormat: read.format}]);
    }
    const metadata = this.changeEntries('formats', formats, valueFormats);
    return this.apply(values, this.rows, this.columns.length, [], metadata, true);
  }
  read(c, r, text, pasted = false) {
    const kind = this.kind(c, r), known = this.formats.get(c + ',' + r)?.numberFormat;
    // Text in a cell whose format the loader left out may be in Excel's Text format, which keeps every entry as text.
    if (this.headerRow && r === 0 || !known && kind === 'text' && this.stylesOmitted) return;
    return readEntry(text, known ?? VALUE_FORMAT[kind], {date1904: this.date1904, pasted});
  }
  // Changes to the cells' formats or comments, as [key, value] with undefined for none, and how to undo them. Null where nothing changes.
  // Formats that only follow from what was typed are noted, as they are no reason to refuse a CSV file (worksheet-layout.mjs).
  changeEntries(field, changes, note) {
    const map = this[field], edits = [];
    let bytes = 0;
    for (const [key, next] of changes) {
      const previous = map.get(key), before = JSON.stringify(previous), after = JSON.stringify(next);
      if (before === after) continue;
      if (note && (!previous || note.has(previous))) note.add(next);
      bytes += 128 + 2 * ((before?.length ?? 0) + (after?.length ?? 0));
      edits.push([key, previous, next]);
    }
    const replay = side => () => {
      for (const edit of edits) if (edit[side] === undefined) map.delete(edit[0]); else map.set(edit[0], edit[side]);
    };
    return edits.length ? {redo: replay(2), undo: replay(1), bytes} : null;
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
  plainText(c, r) {
    const text = this.get(c, r), kind = this.kind(c, r);
    return kind === 'timespan' ? shownDuration(text) :
      kind === 'datetime' && numberFormat(this.formats.get(c + ',' + r)?.numberFormat).day ? text.replace(MIDNIGHT, '') : text;
  }
  // The number format by which an entry is read. A column's name, such as a year, is not a value of the column.
  entryFormat(c, r) { return this.headerRow && r === 0 ? undefined : this.formats.get(c + ',' + r)?.numberFormat; }
  apply(edits, rows = this.rows, cols = this.columns.length, inserts = [], metadata = null, typed = false) {
    const byColumn = new Map();
    for (const [c, r, value, kind] of edits) {
      let b = byColumn.get(c);
      if (!b) byColumn.set(c, b = {col: c, rows: [], nums: [], texts: new Map(), kinds: []});
      const text = String(value), n = kind && kind !== 'number' ? NaN : canonical(text);
      b.rows.push(r); b.nums.push(n); b.kinds.push(typeof kind === 'string' && KIND_INDEX.has(kind) ? kind : undefined);
      if (Number.isNaN(n)) b.texts.set(b.rows.length - 1, text);
    }
    return this.applyBatches([...byColumn.values()], rows, cols, inserts, metadata, typed);
  }
  applyBatches(batches, rows = this.rows, cols = this.columns.length, inserts = [], metadata = null, typed = false) {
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
    const patches = [];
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
      const moved = b.kinds?.some(Boolean);
      const beforeInput = moved ? new Uint8Array(index.size) : null, afterInput = moved ? new Uint8Array(index.size) : null;
      let k = 0, changed = 0;
      for (const [r, i] of index) {
        let num = b.nums[i], text = Number.isNaN(num) ? b.texts.get(i) ?? '' : String(num);
        const current = col.get(r);
        const flags = col.flagsAt(r), input = flags >>> INPUT_SHIFT;
        const explicit = b.kinds?.[i], format = this.formats.size ? this.entryFormat(c, r) : undefined;
        let original = input ? {kind: KINDS[input - 1]} : flags & LOADED ? this.loaded(origins.get(col), r) : undefined;
        // As in Excel, a number typed over text is a number, and one typed in a cell with Excel's Text format is text. A column's name stays text.
        if (typed && numberFormat(format).kind === 'text') original = {kind: 'text'};
        else if (typed && original?.kind === 'text' && !(this.headerRow && r === 0) && !this.stylesOmitted) original = undefined;
        if (!typed && format && Number.isNaN(num) && text !== current && !explicit && !inserts.length && original?.kind !== 'text') {
          const pasted = pastedNumber(text, format);
          if (pasted !== undefined) text = String(num = pasted);
        }
        const kind = text === '' ? BLANK : explicit ? KIND_INDEX.get(explicit) : deriveKind(text, original);
        const oldKind = col.kindAt(r);
        if ((col.formula.has(r) || results && this.formulaResult(before, r)) && (text !== current || kind !== oldKind)) throw new Error('Formula cells are read-only. Edit their formulas in Excel.');
        if (text === current && kind === oldKind) continue;
        if (text && merged?.some(m=>r>=m.firstRow && r<=m.lastRow && (c!==m.firstColumn || r!==m.firstRow)))
          throw new Error('Only the top left cell of a merged range can hold a value. Unmerge the cells in Excel first.');
        rowsOut[k] = r;
        if (moved) {
          beforeInput[k] = input;
          // Zero means no override. A moved blank (kind 0) must override a former text cell too.
          afterInput[k] = explicit ? kind + 1 : input;
        }
        beforeKind[k] = oldKind; beforeNum[k] = col.numAt(r);
        if (oldKind !== BLANK && Number.isNaN(beforeNum[k])) beforeText.set(k, current);
        afterKind[k] = kind; afterNum[k] = kind === NUMBER ? (Number.isNaN(num) ? canonical(text) : num) : NaN;
        if (kind !== BLANK && Number.isNaN(afterNum[k])) afterText.set(k, text);
        rows = Math.max(rows, r + 1);
        k++; changed++;
      }
      cols = Math.max(cols, c + 1);
      if (changed) {
        patches.push({col: c, rows: rowsOut.subarray(0, k), before: {input: beforeInput, num: beforeNum.subarray(0, k), kind: beforeKind.subarray(0, k), text: beforeText}, after: {input: afterInput, num: afterNum.subarray(0, k), kind: afterKind.subarray(0, k), text: afterText}});
        // subarray retains its full backing buffer until this step expires.
        if (moved) bytes += beforeInput.byteLength + afterInput.byteLength;
        bytes += rowsOut.byteLength + beforeNum.byteLength + beforeKind.byteLength + afterNum.byteLength + afterKind.byteLength;
        for (const t of beforeText.values()) bytes += t.length * 2;
        for (const t of afterText.values()) bytes += t.length * 2;
      }
    }
    if (!patches.length && rows === this.rows && cols === this.columns.length && !inserts.length && !metadata) return false;
    const step = {patches, oldRows: this.rows, newRows: rows, oldCols: this.columns.length, newCols: cols, bytes, inserts: inserts.map(i => ({col: i.col, count: i.count}))};
    return this.commitStep(step, metadata);
  }
  // With `movesCells`, a formula result may change as well as the layout.
  change(redo, undo, bytes = 0, canUndo, movesCells = false) {
    return this.commitStep({patches:[]}, {redo,undo,bytes,canUndo,movesCells});
  }
  commitStep(step, metadata) {
    if (this.locked) throw new Error('This worksheet is locked.');
    step.metadata = metadata;
    step.bytes = (step.bytes ?? 0) + (metadata?.bytes ?? 0);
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
  replay(step, forward) {
    this.replayStep(step, forward);
    if (step.patches.length || step.inserts?.length || step.metadata?.movesCells) this.valueSteps += forward ? 1 : -1;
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
          if (flags & LOADED && !(flags & MODIFIED)) {
            this.originals.set(`${p.col},${r}`, this.loaded(p.col, r));
            col.setFlags(r, LOADED | MODIFIED);
          }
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
  pasting({wasText, cell, keepFormats = false, literal = false} = {}) {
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
      if (known) {
        ({text, kind} = known);
        const {format = 'General'} = known;
        if (!keepFormats && format !== (this.formats.get(col + ',' + row)?.numberFormat ?? 'General')) setFormat(col, row, format);
      } else if (field && wasText?.(x, y)) kind = 'text';
      else if (field && !literal && (Number.isNaN(n) || this.formats.size)) {
        const read = this.read(col, row, field, true);
        if (read) ({text, kind} = read);
        if (read?.format) setFormat(col, row, read.format);
      }
      if (kind) n = kind === 'number' ? canonical(text) : NaN;
      b.rows.push(row); b.nums.push(n); b.kinds.push(kind);
      if (Number.isNaN(n)) b.texts.set(b.rows.length - 1, text);
    };
    const done = () => this.applyBatches([...batches.values()], this.rows, this.columns.length, [], this.changeEntries('formats', formats, valueFormats), !literal);
    return {put, done};
  }
  paired(c1, c2, start = this.headerRow ? 1 : 0, end = this.usedRows()) {
    if (this.headerRow) start = Math.max(1, start);
    if (c1 < 0 || c2 < 0 || c1 >= this.columns.length || c2 >= this.columns.length) throw new Error('Choose columns that exist in this worksheet.');
    if (c1 === c2) throw new Error('Choose two different columns.');
    const axes = hiddenAxes(this);
    if (axes.columns.hidden(c1) || axes.columns.hidden(c2)) throw new Error('A selected column is hidden.');
    const before = [], after = [];
    for (let r = start; r < end; r++) {
      if (axes.rows.hidden(r)) continue;
      try {
        const unavailable = [c1, c2].filter(c => this.formulaUnavailable(c, r));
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
    if (unavailable) throw new Error(`Cell ${columnName(unavailable[0])}${unavailable[1] + 1} holds a formula result that may be out of date or was never saved. Recalculate and save the workbook in Excel, then reopen it, before saving it as CSV or TSV.`);
    return this.csv(delimiter, CSV_FILE_LIMIT);
  }
}
