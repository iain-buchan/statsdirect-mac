import {MAX_ROWS, columnName, firstIndex, kindIndex} from './store.mjs';

import {everyColumn} from './array-rooms.mjs';
import {doubtInView, hiddenAxes} from './analysis-visibility.mjs';
import {hiddenSubject} from './hidden-names.mjs';

// Worksheet data for R, by the rules shared with StatsDirect for Windows ("Worksheet data sent to
// R" in the statisticalhelp repository; rule numbers below refer to it). The prompt's preview reads
// only bounds and the first row. The import reads the confirmed cells and returns each column's R
// type with its values as text: exact R numeric literals, TRUE/FALSE, day counts for Date, or the
// raw strings of a character column, which the host quotes. null is a missing value in a data frame;
// a list of vectors leaves its missing values out.

const RECALCULATE = 'Recalculate and save this workbook in Excel, then reopen it before using formula cells in R.';
const TOO_LARGE = 'The selected data exceed the 8 MiB editable R script limit. Select a smaller range, or export the worksheet as RDS from File → Export.';
const DAY = 86400000;

// Rule 3.1: white space is Unicode White_Space, which .NET's String.Trim removes (not U+200B or U+FEFF).
const SPACE = '[\\t-\\r \\u0085\\u00a0\\u1680\\u2000-\\u200a\\u2028\\u2029\\u202f\\u205f\\u3000]';
const EDGE_SPACE = new RegExp(`^${SPACE}+|${SPACE}+$`, 'g');
export const trimSpace = text => text.replace(EDGE_SPACE, '');

// Rule 3.4 (C9): trimmed text that counts as a number: ASCII digits, a finite value and no
// leading zero. Returns the number, or NaN.
const DECIMAL = /^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?$/, LEADING_ZERO = /^[+-]?0[0-9]/;
export function numberValue(text) {
  if (!DECIMAL.test(text) || LEADING_ZERO.test(text)) return NaN;
  const x = Number(text);
  return Number.isFinite(x) ? x : NaN;
}

// Rules 3.2, 3.3 and 3.5. The markers are missing in any column when written exactly so; the
// words in any other case, and the Inf words, only beside an anchor (A1). Case is ASCII only.
const MARKERS = new Set(['*', '* (missing)', '.', 'NA', 'N/A', 'NaN', 'NULL', 'MISSING']);
const MISSING_WORD = /^(?:na|n\/a|nan|null|missing)$/i, INFINITY_WORD = /^(-?)inf(?:inity)?$/i, BOOLEAN_WORD = /^(?:true|false)$/i;
const LETTER = /\p{L}/u;

// Rule 3.8 (I4): the R literal that reads back as exactly this double. The shortest decimal when it
// has no exponent, at most four digits after the point and at most 15 digits; otherwise R's
// hexadecimal form, with subnormals as 0x0.<fraction>p-1022 (R reads C's %a form of them as 0).
export function rNumber(x) {
  if (x === Infinity) return 'Inf';
  if (x === -Infinity) return '-Inf';
  const text = String(x);   // -0 gives "0"
  if (!text.includes('e')) {
    const point = text.indexOf('.'), decimals = point < 0 ? 0 : text.length - point - 1;
    if (decimals <= 4 && text.replace(/[-.]/g, '').replace(/^0+/, '').length <= 15) return text;
  }
  const view = new DataView(new ArrayBuffer(8));
  view.setFloat64(0, x);
  const high = view.getUint32(0), exponent = (high >>> 20) & 0x7ff, sign = high >>> 31 ? '-' : '';
  const fraction = (high & 0xfffff).toString(16).padStart(5, '0') + view.getUint32(4).toString(16).padStart(8, '0');
  return exponent ? `${sign}0x1.${fraction}p${exponent >= 1023 ? '+' : ''}${exponent - 1023}` : `${sign}0x0.${fraction}p-1022`;
}

// Rule 3.9: dates and times, rounded to the millisecond, half away from zero (agreed with Windows on 21 November
// 2026): the fraction's digits are the magnitude, rounded up from the half, and a duration's sign stays its own, so
// 00:00:00.0005 is 00:00:00.001 and -00:00:00.0005 is -00:00:00.001. A datetime cell's text is
// YYYY-MM-DD[ T]HH:MM[:SS[.f…]], with a final Z (UTC) from R data files; a timespan cell's is
// .NET's "c" text, [-][d.]hh:mm:ss[.fffffff]. The loader has judged each value's kind before rounding a time of day,
// so a timespan of 1.00:00:00 from a time format is the time of day 24:00:00.
const DATE_TIME = /^([0-9]{4})-([0-9]{2})-([0-9]{2})(?:[ T]([0-9]{2}):([0-9]{2})(?::([0-9]{2})(?:\.([0-9]+))?)?Z?)?$/;
const DURATION = /^(-?)(?:([0-9]+)\.)?([0-9]{2}):([0-9]{2}):([0-9]{2})(?:\.([0-9]+))?$/;
const milliseconds = (digits = '') => Number(digits.padEnd(3, '0').slice(0, 3)) + (digits[3] >= '5' ? 1 : 0);
const two = n => String(n).padStart(2, '0');
// Milliseconds since 1970-01-01, carried into the seconds, minutes and date, or NaN for a time or
// date the calendar does not have.
function dateTimeValue(text) {
  const match = DATE_TIME.exec(text);
  if (!match) return NaN;
  const [y, mo, d, h, mi, s] = match.slice(1, 7).map(v => Number(v ?? 0));
  if (h > 23 || mi > 59 || s > 59) return NaN;
  const date = new Date(0);
  date.setUTCFullYear(y, mo - 1, d);
  if (date.getUTCMonth() !== mo - 1 || date.getUTCDate() !== d) return NaN;
  return date.getTime() + ((h * 60 + mi) * 60 + s) * 1000 + milliseconds(match[7]);
}
function dayText(days) {
  const date = new Date(days * DAY);
  return String(date.getUTCFullYear()).padStart(4, '0') + '-' + two(date.getUTCMonth() + 1) + '-' + two(date.getUTCDate());
}
// HH:MM:SS, the hours not wrapped, and a point with one to three digits only for a fraction.
function clockText(ms) {
  const fraction = ms % 1000;
  return two(Math.floor(ms / 3600000)) + ':' + two(Math.floor(ms / 60000) % 60) + ':' + two(Math.floor(ms / 1000) % 60)
    + (fraction ? '.' + String(fraction).padStart(3, '0').replace(/0+$/, '') : '');
}
// A time of day or duration as [-]HH:MM:SS[.f], or null when the text is not a duration.
function durationText(text) {
  const match = DURATION.exec(text);
  if (!match) return null;
  const [d, h, mi, s] = match.slice(2, 6).map(v => Number(v ?? 0));
  const ms = (((d * 24 + h) * 60 + mi) * 60 + s) * 1000 + milliseconds(match[6]);
  if (mi > 59 || s > 59 || !Number.isSafeInteger(ms)) return null;
  return (match[1] && ms ? '-' : '') + clockText(ms);
}

// Rule 3.10: text arrives exactly as in the cell, except that a lone surrogate becomes U+FFFD.
const LONE_SURROGATE = /[\ud800-\udbff](?![\udc00-\udfff])|(?<![\ud800-\udbff])[\udc00-\udfff]/g;
const wellFormed = text => text.replace(LONE_SURROGATE, '\ufffd');

// What a copied cell holds. The first four are always missing: blank (also empty or white-space
// text, and a formula whose saved result is empty text), a marker written exactly so, a
// spreadsheet error (C4), and the nonexistent 1900-02-29. A typed cell whose text does not read as
// its type counts as text.
const Cell = {blank: 0, marker: 1, error: 2, serial60: 3, word: 4, infinite: 5, number: 6, numberText: 7,
  boolean: 8, booleanText: 9, date: 10, dateTime: 11, time: 12, text: 13};
const CLASSES = 14;
// The class of one cell. Its value goes in value[i]: the number, ±Infinity, 1 or 0 for a Boolean,
// the day count of a date, or the milliseconds since 1970 of a date-time.
function classify(text, kind, value, i) {
  if (kind === 'error') return Cell.error;
  if (text === '') return Cell.blank;
  const t = trimSpace(text);
  if (kind === 'number') {
    const x = numberValue(t);
    if (!Number.isNaN(x)) { value[i] = x; return Cell.number; }
  } else if (kind === 'boolean') {
    if (BOOLEAN_WORD.test(t)) { value[i] = /^t/i.test(t) ? 1 : 0; return Cell.boolean; }
  } else if (kind === 'datetime' && DATE_TIME.test(t)) {
    if (t.startsWith('1900-02-29')) return Cell.serial60;
    const time = dateTimeValue(t);
    if (!Number.isNaN(time)) {
      if (time % DAY) { value[i] = time; return Cell.dateTime; }
      value[i] = time / DAY; return Cell.date;
    }
  } else if (kind === 'timespan' && durationText(t) !== null) return Cell.time;
  if (t === '') return Cell.blank;
  if (MARKERS.has(t)) return Cell.marker;
  if (MISSING_WORD.test(t)) return Cell.word;
  const x = numberValue(t);
  if (!Number.isNaN(x)) { value[i] = x; return Cell.numberText; }
  const infinite = INFINITY_WORD.exec(t);
  if (infinite) { value[i] = infinite[1] ? -Infinity : Infinity; return Cell.infinite; }
  if (BOOLEAN_WORD.test(t)) { value[i] = /^t/i.test(t) ? 1 : 0; return Cell.booleanText; }
  return Cell.text;
}

// Rule 3.6, judged on the non-missing cells. The any-case words are missing, and the Inf words
// numbers, only beside at least one number, Boolean, date or date-time with every other cell of that
// kind (A1; a column of dates and date-times is character, and its words become NA in valueText).
function columnType(n) {
  const numbers = n[Cell.number] + n[Cell.numberText], booleans = n[Cell.boolean] + n[Cell.booleanText], dates = n[Cell.date];
  if (n[Cell.dateTime] + n[Cell.time] + n[Cell.text] === 0) {
    if (numbers && !booleans && !dates) return 'double';
    if (!numbers && !n[Cell.infinite]) {
      if (booleans && !dates) return 'logical';
      if (dates && !booleans) return 'Date';
      if (!booleans && !dates && !n[Cell.word]) return 'logical';   // every cell missing
    }
  }
  return 'character';
}
// A date-time column: every non-missing cell a date or date-time, at least one with a time. Its
// midnights keep 00:00:00, because as.POSIXct() drops the time from every value if one lacks it.
// Date-times anchor the any-case words as dates do (agreed with Windows, 21 November 2026), so a
// word there is missing; beside a time of day or a duration it stays text.
const dateTimeColumn = n => n[Cell.dateTime] > 0 && n[Cell.number] + n[Cell.numberText] + n[Cell.boolean] + n[Cell.booleanText]
  + n[Cell.time] + n[Cell.text] + n[Cell.infinite] === 0;

// Rule 3.7: a value in a character column, and a heading's name (4.5). A text cell keeps its exact text.
function cellText(cls, x, text, dateTimes) {
  switch (cls) {
    case Cell.number: return String(x === 0 ? 0 : x);   // -0 as 0
    case Cell.boolean: return x ? 'TRUE' : 'FALSE';
    case Cell.date: return dayText(x) + (dateTimes ? ' 00:00:00' : '');
    case Cell.dateTime: { const days = Math.floor(x / DAY); return dayText(days) + ' ' + clockText(x - days * DAY); }
    case Cell.time: return durationText(trimSpace(text));
    default: return wellFormed(text);
  }
}
function valueText(type, cls, x, text, dateTimes) {
  switch (type) {
    case 'double': return cls === Cell.number || cls === Cell.numberText ? rNumber(x) : cls === Cell.infinite ? (x > 0 ? 'Inf' : '-Inf') : null;
    case 'logical': return cls === Cell.boolean || cls === Cell.booleanText ? (x ? 'TRUE' : 'FALSE') : null;
    case 'Date': return cls === Cell.date ? rNumber(x) : null;
    default: return cls > Cell.serial60 && !(dateTimes && cls === Cell.word) ? cellText(cls, x, text, dateTimes) : null;
  }
}

// Rule 4.1: the first row is suggested as headings when the data has at least two rows and every
// non-blank first-row cell is text with a letter, not numeric text, a Boolean or an exact marker.
// Blank and white-space cells are passed over; a formula counts by its value; one heading is needed.
function suggestHeadings(store, plan) {
  if (rowCount(plan) < 2) return false;
  const r = rowAt(plan, 0), value = new Float64Array(1);
  let any = false;
  for (const c of plan.columns) {
    const text = store.get(c, r), cls = classify(text, store.kind(c, r), value, 0);
    if (cls === Cell.blank) continue;
    if (![Cell.text, Cell.word, Cell.infinite].includes(cls) || !LETTER.test(text)) return false;
    any = true;
  }
  return any;
}

// The first and the last row of column c, from row `from` to row `to`, whose cell an array formula wants and cannot fill
// (GridStore.doubtfulRow), or null. Such a cell counts as data wherever whole columns, whole rows or the worksheet are read:
// the reading is refused, and never ends above it or beside it as if the data did.
function wantedBounds(store, c, from, to, axes) {
  const first = store.doubtfulRow(c, from, to, false, true);
  if (first < 0) return null;
  const last = store.doubtfulRow(c, first, to, true, true);
  if (!axes?.rows.intersects(first, last)) return {first, last};
  let top = -1, bottom = -1;
  for (const [a, b] of axes.rows.visible(first, last)) {
    const r = store.doubtfulRow(c, a, b, false, true);
    if (r < 0) continue;
    if (top < 0) top = r;
    bottom = store.doubtfulRow(c, r, b, true, true);
  }
  return top < 0 ? null : {first: top, last: bottom};
}
// Plan bounds from the sparse column store. Formatting-only cells may allocate chunks, but only
// values and formulas (rule 2.1: white-space text too) define the data, with the cells that array formulas want and cannot fill.
function columnBounds(store, c, start, axes, wants = true) {
  if (axes?.columns.hidden(c)) return null;
  const held = heldBounds(store, c, start, axes), wanted = wants ? wantedBounds(store, c, start, MAX_ROWS - 1, axes) : null;
  return held && wanted ? {first: Math.min(held.first, wanted.first), last: Math.max(held.last, wanted.last)} : held ?? wanted;
}
function heldBounds(store, c, start, axes) {
  if (axes?.rows.any) {
    const rows=axes.rows, column=store.cols[c];
    let first=Infinity, last=-1;
    // Only need the ends of each stored chunk. Skip a run of hidden rows at once.
    for (const [index,{kind}] of column?.chunks ?? []) {
      const base=index*kind.length, low=Math.max(start,base), high=base+kind.length-1;
      for(let r=rows.next(low); r<=high && r<first; r=rows.next(r+1))
        if(kind[r-base]) { first=r; break; }
      for(let r=rows.previous(high); r>=low && r>last; r=rows.previous(r-1))
        if(kind[r-base]) { last=r; break; }
    }
    for (const r of column?.formula.keys() ?? []) if (r>=start && !rows.hidden(r)) {
      first=Math.min(first,r); last=Math.max(last,r);
    }
    for (const span of store.filledSpans(c)) {
      const top=rows.next(Math.max(start,span.firstRow));
      if (top>span.lastRow) continue;
      first=Math.min(first,top); last=Math.max(last,rows.previous(span.lastRow));
    }
    return Number.isFinite(first) ? {first,last} : null;
  }
  const column = store.cols[c];
  let first = Infinity, last = (column?.used() ?? 0) - 1;
  if (column?.count) {
    outer: for (const chunk of [...column.chunks.keys()].sort((a, b) => a - b)) {
      const kinds = column.chunks.get(chunk).kind;
      for (let i = Math.max(0, start - chunk * kinds.length); i < kinds.length; i++) {
        if (kinds[i] !== 0) { first = chunk * kinds.length + i; break outer; }
      }
    }
  }
  if (column) for (const row of column.formula.keys()) if (row >= start) { first = Math.min(first, row); last = Math.max(last, row); }
  const spans = store.filledSpans(c);   // sorted by row
  const next = firstIndex(spans.length, i => spans[i].lastRow >= start);
  if (next < spans.length) { first = Math.min(first, Math.max(start, spans[next].firstRow)); last = Math.max(last, spans.at(-1).lastRow); }
  return Number.isFinite(first) ? {first, last} : null;
}
// AI Assist uses the same sparse bounds as worksheet export, starting below any heading. wants: with the cells that array
// formulas want and cannot fill.
export function populatedBounds(store, columns = null, start = 0, axes, wants = true) {
  let first = Infinity, last = -1, left = Infinity, right = -1;
  const visit = c => {
    const bounds = columnBounds(store, c, start, axes, wants);
    if (!bounds) return;
    first = Math.min(first, bounds.first); last = Math.max(last, bounds.last);
    left = Math.min(left, c); right = Math.max(right, c);
  };
  if (columns) columns.forEach(visit);
  else for (const c of wants ? everyColumn(store, axes ?? hiddenAxes(), true) : store.columns.keys()) visit(c);
  return Number.isFinite(first) ? {first, last, left, right} : null;
}
// Every row from first to last of a column that holds a value, then every formula row in that span (which can repeat a
// row holding a value), unless formulas is false. Only the column's stored chunks are read, never its blank rows.
function forEachFilledRow(column, first, last, visit, formulas = true) {
  for (const [index, {kind}] of column.chunks) {
    const base = index * kind.length;
    for (let r = Math.max(first, base), end = Math.min(last, base + kind.length - 1); r <= end; r++) if (kind[r - base] !== 0) visit(r);
  }
  if (formulas) for (const r of column.formula.keys()) if (r >= first && r <= last) visit(r);
}
export function hasData(store, c, first, last) {
  const spans = store.filledSpans(c), i = firstIndex(spans.length, k => spans[k].lastRow >= first);
  if (i < spans.length && spans[i].firstRow <= last) return true;
  const column = store.cols[c];
  if (!column) return false;
  for (const r of column.formula.keys()) if (r >= first && r <= last) return true;
  for (const [index, {kind}] of column.chunks) {
    const base = index * kind.length;
    for (let r = Math.max(first, base), end = Math.min(last, base + kind.length - 1); r <= end; r++) if (kind[r - base] !== 0) return true;
  }
  return false;
}

const span = (from, to) => Array.from({length: to - from + 1}, (_, i) => from + i);
// Runs of consecutive indices in a sorted list, as [first, last] pairs.
function runs(sorted) {
  const out = [];
  for (const i of sorted) {
    if (out.length && out.at(-1)[1] === i - 1) out.at(-1)[1] = i;
    else out.push([i, i]);
  }
  return out;
}
// Whether indices inside the grid name every index below n.
function covers(list, n) {
  if (list.length < n) return false;
  const seen = new Uint8Array(n);
  let count = 0;
  for (const i of list) if (!seen[i]) { seen[i] = 1; count++; }
  return count === n;
}

// The selection as main.tsx hands it over: the columns and rows of Glide's CompactSelections (toArray(), which has
// merged the pieces of a Command-click or Shift-click selection), the current rectangle, the rectangles a Command-click
// stacked before it, and Edit ▸ Select All's marker. Glide can leave a selection reaching beyond the grid: its cursor
// on the trailing "Add a row" row, or a row or column selected before Undo made the grid smaller. Such a selection is
// clipped to the grid, the same way for the preview and the import, so that the prompt still opens and the import
// sends what the preview showed; what is left may be nothing, "empty". Only what Glide never gives is refused:
// positions that are not whole numbers from 0, an empty rectangle, or a column named twice.
const MALFORMED = 'Select cells inside the worksheet.';
const position = i => Number.isInteger(i) && i >= 0, extent = n => Number.isInteger(n) && n > 0;
function clipped(store, selection) {
  const columns = selection.columns ?? [], rows = selection.rows ?? [], range = selection.range;
  const parts = (columns.length > 0) + (rows.length > 0) + !!range;
  if (!parts) return 'none';
  if (parts > 1 || selection.ranges?.length) return 'shape';
  if (range) {
    const {x, y, width, height} = range;
    if (!position(x) || !position(y) || !extent(width) || !extent(height)) throw new Error(MALFORMED);
    const right = Math.min(x + width, store.columns.length), bottom = Math.min(y + height, store.rows);
    return x < right && y < bottom ? {range: {x, y, width: right - x, height: bottom - y}} : 'empty';
  }
  if (columns.length) {
    if (!columns.every(position) || new Set(columns).size !== columns.length) throw new Error(MALFORMED);
    const inside = columns.filter(c => c < store.columns.length);
    return inside.length ? {columns: inside} : 'empty';
  }
  if (!rows.every(position)) throw new Error(MALFORMED);
  const inside = rows.filter(r => r < store.rows);
  return inside.length ? {rows: inside} : 'empty';
}

// A plan is the columns sent, their rows (first to last, or a sorted list for whole rows) and the
// areas the range text names. A selection that cannot be sent is a reason instead: "none" (no
// selection), "empty" (no non-blank cell), "hidden" (no cell that shows holds anything) or "shape"
// (a multiple selection other than several whole columns or several whole rows).
//
// The cells sent are those that show (rule 2.1 as changed on 25 December 2026, Windows 5.4.22): StatsDirect's analyses leave out the rows
// and columns that are hidden, by hand or by a filter, so R would otherwise check them with other data. `chosen` holds the cells as they
// were selected, which the prompt and the script's comment name. Where the data set the bounds, blank rows and columns that only a hidden
// cell had brought in are not sent.
const rowCount = plan => plan.rows ? plan.rows.length : plan.last - plan.first + 1;
const rowAt = (plan, i) => plan.rows ? plan.rows[i] : plan.first + i;
// Physical row positions are needed only where the range has gaps. Keep the two
// axes independent: a sparse selection can have millions of intersections.
function visiblePlan(axes, columns, first, last, chosen={columns,first,last}) {
  const plan={columns:columns.filter(c=>!axes.columns.hidden(c)),first,last,chosen};
  if (axes.rows.intersects(first,last)) {
    const rows=new Uint32Array(axes.rows.count(first,last));
    let i=0;
    for(const [a,b] of axes.rows.visible(first,last)) for(let r=a; r<=b; r++) rows[i++]=r;
    plan.rows=rows;
  }
  return plan;
}
// The hidden rows and columns among the cells chosen, as runs.
function hiddenRuns(plan, axes) {
  const {columns, first, last, rows} = plan.chosen;
  return {rows: rows ? runs(rows.filter(r => axes.rows.hidden(r))) : axes.rows.gaps(first, last), columns: runs(columns.filter(c => axes.columns.hidden(c)))};
}
const runLength = list => list.reduce((n, [first, last]) => n + last - first + 1, 0);
function entirePlan(store, axes) {
  const bounds = populatedBounds(store,null,0,axes);
  if (!bounds) return null;
  const all = axes.rows.any || axes.columns.any ? populatedBounds(store) : bounds;
  // A hidden anchor may still fill visible cells before the first stored value. Keep those
  // cells in the plan so the ordinary check can name the first one before sending data to R.
  let {left, first} = bounds;
  for (let c = 0; c <= bounds.right && (c < left || first > 0); c++) {
    if (axes.columns.hidden(c)) continue;
    const r = doubtInView(store, c, axes.rows, 0, c < left ? bounds.last : first - 1);
    if (r >= 0) {
      left = Math.min(left, c);
      first = Math.min(first, r);
    }
  }
  return {...visiblePlan(axes, span(left, bounds.right), first, bounds.last,
    {columns: span(Math.min(left, all.left), all.right), first: Math.min(first, all.first), last: all.last}), entire: true};
}
function selectedPlan(store, selection, axes) {
  const chosen = clipped(store, selection);
  if (typeof chosen === 'string') return chosen;
  if (selection.all === true || selectsAll(store, chosen)) return entirePlan(store, axes) ?? (populatedBounds(store) ? 'hidden' : 'empty');
  if (chosen.columns) return columnsPlan(store, chosen.columns, axes);
  if (chosen.rows) return rowsPlan(store, chosen.rows, axes);
  return rectanglePlan(store, chosen.range, axes);
}
// Rule 2.6: select all is the same as Entire worksheet. That is Edit ▸ Select All (`all`, set by main.tsx while that
// selection lasts), Glide's own Command-A (a rectangle over the whole grid) and the corner (every grid row). So are
// whole columns that together are every grid column, and whole rows that together are every grid row (amendment 1),
// however they were selected: one drag, Shift-click, or Command-click pieces such as A:M with N:XFD. Judged on the
// clipped selection, so an index beyond the grid neither counts nor stops it.
function selectsAll(store, {columns, rows, range}) {
  if (range) return range.x === 0 && range.y === 0 && range.width === store.columns.length && range.height === store.rows;
  return rows ? covers(rows, store.rows) : covers(columns, store.columns.length);
}
// Whether the cells count as data (columnBounds): they hold some, or an array formula wants one of them and cannot fill it.
export const countsAsData = (store, c, first, last) => hasData(store, c, first, last) || store.doubtfulRow(c, first, last, false, true) >= 0;
// Rule 2.2: a rectangle keeps its explicit bounds, if it holds any data.
function rectanglePlan(store, {x, y, width, height}, axes) {
  const columns = span(x, x + width - 1), last = y + height - 1;
  if (!columns.some(c => !axes.columns.hidden(c) && (axes.rows.any ? columnBounds(store,c,y,axes)?.first<=last : countsAsData(store,c,y,last))))
    return columns.some(c => countsAsData(store,c,y,last)) ? 'hidden' : 'empty';
  return visiblePlan(axes,columns,y,last);
}
// Rules 2.3 and C7: whole columns, in sheet order, from the first to the last non-blank row of those
// columns. A selected column with no data stays, as a column of NA. An empty cell above the data that an array formula
// may still fill is taken in: the data may begin there, and the import is refused for it, as an analysis is.
function columnsPlan(store, selected, axes) {
  const columns = [...selected].sort((a, b) => a - b), bounds = populatedBounds(store, columns,0,axes);
  const all = bounds && !axes.rows.any && !axes.columns.any ? bounds : populatedBounds(store, columns);
  if (!bounds) return all ? 'hidden' : 'empty';
  const first = columns.reduce((top, c) => {
    const r = axes.columns.hidden(c) ? -1 : doubtInView(store, c, axes.rows, 0, top - 1);
    return r < 0 ? top : r;
  }, bounds.first);
  return visiblePlan(axes,columns,first,bounds.last,{columns,first:Math.min(first,all.first),last:all.last});
}
// The first and last of the selected rows (in order, at least one) that arrays fill in column c (GridStore.filledSpans), or null.
// The spans that meet the rows' range are searched for rows, or the rows for spans, whichever are fewer, each by binary
// search, so that neither a long span nor many short ones costs more than O(log n) for each row or span looked at.
function coveredRows(store, c, rows) {
  const spans = store.filledSpans(c);
  if (!spans.length) return null;
  const low = rows[0], high = rows.at(-1);
  const from = firstIndex(spans.length, i => spans[i].lastRow >= low), to = firstIndex(spans.length, i => spans[i].firstRow > high);
  if (from >= to) return null;
  if (to - from > rows.length) {
    const inside = r => spans[firstIndex(spans.length, i => spans[i].lastRow >= r)]?.firstRow <= r, top = rows.findIndex(inside);
    return top < 0 ? null : [rows[top], rows[rows.findLastIndex(inside)]];
  }
  let top = -1, bottom = -1;
  for (let i = from; i < to && top < 0; i++) {   // the first span that holds a selected row gives the first
    const k = firstIndex(rows.length, j => rows[j] >= spans[i].firstRow);
    if (k < rows.length && rows[k] <= spans[i].lastRow) top = rows[k];
  }
  for (let i = to - 1; i >= from && bottom < 0; i--) {   // and the last such span the last
    const k = firstIndex(rows.length, j => rows[j] > spans[i].lastRow) - 1;
    if (k >= 0 && rows[k] >= spans[i].firstRow) bottom = rows[k];
  }
  return top < 0 ? null : [top, bottom];
}
// The first and last of the selected rows (in order, at least one) whose cell in column c an array formula wants and cannot
// fill (wantedBounds), or null. known false: or whose empty cell it may still fill.
function wantedRows(store, c, rows, known = true) {
  const at = r => firstIndex(rows.length, i => rows[i] >= r);
  let first = rows[0], last = rows.at(-1);
  while ((first = store.doubtfulRow(c, first, last, false, known)) >= 0 && rows[at(first)] !== first) first = rows[at(first)];
  if (first < 0) return null;
  while ((last = store.doubtfulRow(c, first, last, true, known)) > first && rows[at(last)] !== last) last = rows[at(last) - 1];
  return [first, last];
}
// C6: whole rows, from the first to the last selected row holding a non-blank cell (blank selected
// rows between them stay), across from the first to the last non-blank column of those rows. An empty cell of the
// selected rows that an array formula may still fill is taken in, unless it is to the right of all they hold: the
// import is refused for it.
function rowsPlan(store, selected, axes) {
  const marked = new Uint8Array(store.rows);
  // The rows of the selection that `takes` accepts, from the first to the last that hold data, with those data's columns; or null.
  const holding = (takes, column, seen) => {
    marked.fill(0);
    let low = Infinity, high = -1;
    for (const r of selected) if (takes(r)) { marked[r] = 1; low = Math.min(low, r); high = Math.max(high, r); }
    let first = Infinity, last = -1, left = Infinity, right = -1;
    const visit = (c, r) => {
      first = Math.min(first, r); last = Math.max(last, r);
      left = Math.min(left, c); right = Math.max(right, c);
    };
    if (high < 0) return null;
    store.cols.forEach((cells, c) => column(c) && forEachFilledRow(cells, low, high, r => { if (marked[r]) visit(c, r); }));
    if ((store.calculationRegions ?? store.formulaRegions).length || store.calculationRooms) {
      const chosen = [];   // the selected rows, in order
      for (let r = low; r <= high; r++) if (marked[r]) chosen.push(r);
      for (const c of everyColumn(store, seen, true)) {
        if (!column(c)) continue;
        for (const ends of [coveredRows(store, c, chosen), wantedRows(store, c, chosen)]) if (ends) { visit(c, ends[0]); visit(c, ends[1]); }
      }
      for (let c = 0; c <= right; c++) { const ends = column(c) && wantedRows(store, c, chosen, false); if (ends) { visit(c, ends[0]); visit(c, ends[1]); } }
    }
    if (last < 0) return null;
    const rows = [];
    for (let r = first; r <= last; r++) if (marked[r]) rows.push(r);
    return {columns: span(left, right), rows};
  };
  const every = () => true, all = holding(every, every, hiddenAxes());
  if (!all) return 'empty';
  const shown = axes.rows.any || axes.columns.any ? holding(r => !axes.rows.hidden(r), c => !axes.columns.hidden(c), axes) : all;
  return shown ? {columns: shown.columns.filter(c => !axes.columns.hidden(c)), rows: shown.rows, chosen: all} : 'hidden';
}

// Rule 1.4: A1 notation, areas in sheet order. The prompt lists at most three, then ",…".
function rangeText(plan, limit = Infinity, maximumBytes = Infinity) {
  const columns=runs(plan.columns), n=rowCount(plan);
  let text='', areas=0;
  for (let i=0; i<n;) {
    const first=rowAt(plan,i);
    if (plan.rows) {
      while(i+1<n && plan.rows[i+1]===plan.rows[i]+1) i++;
    } else i=n-1;
    const last=rowAt(plan,i++);
    for (const [left,right] of columns) {
      if (areas++===limit) return text+',…';
      const from=columnName(left)+(first+1), to=columnName(right)+(last+1);
      text+=(text ? ',' : '')+(from===to ? from : from+':'+to);
      if (text.length>maximumBytes) throw new Error(TOO_LARGE);
    }
  }
  return text;
}
// The cells chosen, how many rows and columns of them are sent, and how many hidden ones are left out.
function summary(store, plan, axes) {
  const hidden = hiddenRuns(plan, axes), rows = runLength(hidden.rows), columns = runLength(hidden.columns);
  return {range: rangeText(plan.chosen, 3), rowCount: rowCount(plan), columnCount: plan.columns.length, suggestHeadings: suggestHeadings(store, plan),
    ...(rows ? {hiddenRows: rows} : {}), ...(columns ? {hiddenColumns: columns} : {})};
}

// For whole rows, a mark for each row from the plan's first to its last that is selected; null for the other plans,
// whose rows run from first to last.
function selectedRows(plan) {
  if (!plan.rows) return null;
  const first = plan.rows[0], marked = new Uint8Array(plan.rows.at(-1) - first + 1);
  for (const r of plan.rows) marked[r - first] = 1;
  return marked;
}

// Rule 3.10: the refusal names the first cell holding a null character in sheet order, rows then columns. The copying
// loop runs column by column, so it calls this only once it has met one. Only the stored cells are read, never the blank
// rows around them: a list may span the whole sheet.
function firstNull(store, plan) {
  const first = rowAt(plan, 0), last = rowAt(plan, rowCount(plan) - 1), selected = selectedRows(plan);
  let row = Infinity, col = -1;
  for (const c of plan.columns) {   // in sheet order, so of two in one row the first column found is kept
    const column = store.cols[c];
    if (column) forEachFilledRow(column, first, last, r => {
      if (r < row && (!selected || selected[r - first]) && store.get(c, r).includes('\0')) { row = r; col = c; }
    }, false);
  }
  return col < 0 ? '' : columnName(col) + (row + 1);
}

// The number cells among a plan's data rows (those after the first `start`), counted from the store's chunks.
const NUMBER = kindIndex('number');
function numberCells(store, plan, start) {
  const first = rowAt(plan, start), last = rowAt(plan, rowCount(plan) - 1), top = rowAt(plan, 0), selected = selectedRows(plan);
  let count = 0;
  for (const c of plan.columns) {
    for (const [index, {kind}] of store.cols[c]?.chunks ?? []) {
      const base = index * kind.length;
      for (let r = Math.max(first, base), end = Math.min(last, base + kind.length - 1); r <= end; r++) {
        if (kind[r - base] === NUMBER && (!selected || selected[r - top])) count++;
      }
    }
  }
  return count;
}
// Whether no script could hold the plan's data rows, checked before they are read. A data frame writes every cell, so it
// needs at least 3 bytes for each ("NA, "). A list writes only its non-missing values (rule 5.3), however large its area,
// so only the cells sure to be one count: a number cell is never missing, and needs at least 3 bytes ("1, "). Any other
// cell may be a missing value (a marker, an error, white space), which costs a list nothing; the values it does hold are
// counted as they are written.
function tooLarge(store, plan, start, list, maximumBytes) {
  if (list) return numberCells(store, plan, start) * 3 > maximumBytes;
  return plan.columns.length * (rowCount(plan) - start) * 3 > maximumBytes;
}

// The first row of a formula result span that a list must read in column c: a cell the span covers whose saved result
// cannot be used (rule 7), within the plan's rows, or -1. While the workbook is unedited, a covered cell holding a value is
// read anyway, so the search ends at the first that holds none (a saved empty text is no reason to refuse); once it is
// edited, every covered cell is out of date, so it ends at the first.
// With whole rows selected, only those rows are looked at, however many others the span covers between them.
function firstUnavailable(store, c, span, plan) {
  const from = Math.max(span.firstRow, rowAt(plan, 0)), to = Math.min(span.lastRow, rowAt(plan, rowCount(plan) - 1));
  if (!plan.rows) return store.unavailableResultRow(c, from, to);
  for (let i = firstIndex(plan.rows.length, k => plan.rows[k] >= from); i < plan.rows.length && plan.rows[i] <= to; i++)
    if (store.formulaUnavailable(c, plan.rows[i])) return plan.rows[i];
  return -1;
}
// The rows of column c that a list reads, in sheet order: those holding a value or a formula, the first formula result
// cell it cannot use, and the first empty cell that an array formula may still fill, in any row of the plan: a list is
// refused where the data frame is. Every other row of the plan is blank, so missing, and a list leaves it out (rule 5.3):
// it reads only stored values, formulas and the selected rows in result spans, however large its area.
function listRows(store, plan, c, selected) {
  const top = rowAt(plan, 0), bottom = rowAt(plan, rowCount(plan) - 1), column = store.cols[c], found = [];
  if (column) forEachFilledRow(column, top, bottom, r => { if (!selected || selected[r - top]) found.push(r); });
  const spans = store.filledSpans(c);   // sorted by row: only those that meet the plan's rows are read
  for (let i = firstIndex(spans.length, k => spans[k].lastRow >= top); i < spans.length && spans[i].firstRow <= bottom; i++) {
    const r = firstUnavailable(store, c, spans[i], plan);
    if (r >= 0) found.push(r);
  }
  for (let r = top; (r = store.doubtfulRow(c, r, bottom)) >= 0;) {
    if (!selected || selected[r - top]) { found.push(r); break; }
    r = plan.rows[firstIndex(plan.rows.length, i => plan.rows[i] > r)];   // there is one: the plan ends with a selected row
  }
  const sorted = Int32Array.from(found).sort();   // numeric order; a formula row may also hold a value
  let n = 0;
  for (let i = 0; i < sorted.length; i++) if (i === 0 || sorted[i] !== sorted[i - 1]) sorted[n++] = sorted[i];
  return sorted.subarray(0, n);
}

function checkAwaited(store, selection, axes) {
  if (!store.awaitingArrayRanges) return;
  const {range, columns = everyColumn(store, axes), rows = []} = clipped(store, selection);
  const seen = (range ? span(range.x, range.x + range.width - 1) : columns).filter(c => !axes.columns.hidden(c));
  const [first, last] = range ? [range.y, range.y + range.height - 1] : rows.length ? [rows.reduce((a, b) => Math.min(a, b)), rows.reduce((a, b) => Math.max(a, b))] : [0, MAX_ROWS - 1];
  for (const c of seen) {
    if (!store.arraysAwaited([c], first, last)) continue;
    const r = doubtInView(store, c, axes.rows, first, last);
    if (r >= 0) throw new Error(store.whyInDoubt(c, r));
  }
}
// Without a scope: the prompt's preview, {sheet, entire, selected, selectedReason}. With "entire"
// or "selected": the data, {sheet, range, rangeAll, rowCount, columnCount, names, columns, dates}.
// options.headings takes the names from the first row (rule 4); rowCount still counts that row.
// options.list says the host writes a list of vectors, which leaves missing values out (rule 5.3), rather than a data
// frame. A data frame's columns hold one value for each data row, null where it is missing; a list's hold only the
// non-missing values, in sheet order, read from the cells that may hold one, so that a sparse list costs only its data.
// The types are the same either way. The size check here only refuses what no script could hold (tooLarge, and each
// value's own length); the host makes the exact check on the script it writes.
export function worksheetRImport(workbook, sheetIndex, selection = {}, scope, options = {}, maximumBytes = 8 * 1024 * 1024) {
  const sheet = workbook.sheets[sheetIndex], store = sheet?.store;
  if (!store) throw new Error('Choose an open worksheet.');
  const axes=hiddenAxes(store);
  if (scope === undefined) {
    const entire = entirePlan(store, axes), selected = selectedPlan(store, selection, axes), reason = typeof selected === 'string' ? selected : null;
    return {sheet: sheet.name, entire: entire && summary(store, entire, axes), selected: reason ? null : summary(store, selected, axes), selectedReason: reason};
  }
  if (!['entire', 'selected'].includes(scope)) throw new Error('Choose the entire worksheet or selected cells.');
  const plan = scope === 'entire' ? entirePlan(store, axes) : selectedPlan(store, selection, axes);
  // Select All has the same scope as Entire even where its rectangle ends at the last visible data.
  // Results still awaited may introduce new rows or columns beyond that rectangle.
  checkAwaited(store, scope === 'entire' || plan?.entire ? {} : selection, axes);
  if (!plan || typeof plan === 'string') throw new Error(scope === 'entire' ? 'The worksheet contains no data.' : 'Select worksheet cells, columns or rows to import.');
  const rows = rowCount(plan), headings = options?.headings === true && rows > 1, list = options?.list === true;
  if (tooLarge(store, plan, headings ? 1 : 0, list, maximumBytes)) throw new Error(TOO_LARGE);
  const rangeAll=rangeText(plan.chosen,Infinity,maximumBytes), hidden=hiddenRuns(plan,axes), left=hiddenSubject(hidden.rows,hidden.columns);
  const top = rowAt(plan, 0), selected = list ? selectedRows(plan) : null, names = [], columns = [];
  let bytes = 0, dates = false;
  for (const c of plan.columns) {
    // The rows read: every row of the plan for a data frame, and for a list only those that may hold a value.
    const order = list ? listRows(store, plan, c, selected) : null, count = order ? order.length : rows;
    const at = order ? k => order[k] : k => rowAt(plan, k);
    // The heading row is the first row read, when it is read: always for a data frame, and for a list unless it is blank.
    const start = headings && count > 0 && at(0) === top ? 1 : 0;
    const kinds = new Uint8Array(count), numbers = new Float64Array(count), counts = new Uint32Array(CLASSES);
    for (let k = 0; k < count; k++) {
      const r = at(k), text = store.get(c, r), kind = store.kind(c, r);
      if (store.formulaUnavailable(c, r)) throw new Error(store.whyUnusable(c, r) || RECALCULATE);
      if (text.includes('\0')) throw new Error(`Cell ${firstNull(store, plan)} contains a null character, which R cannot hold. Remove it, then open the R import again.`);
      kinds[k] = classify(text, kind, numbers, k);
      if (k < start) continue;
      counts[kinds[k]]++;
      if (kind === 'datetime' || kind === 'timespan') dates = true;   // A2
    }
    const type = columnType(counts), dateTimes = type === 'character' && dateTimeColumn(counts), values = list ? [] : new Array(count - start);
    for (let k = start; k < count; k++) {
      const value = valueText(type, kinds[k], numbers[k], store.get(c, at(k)), dateTimes);
      if (list) { if (value !== null) values.push(value); }
      else values[k - start] = value;
      if (value !== null && (bytes += value.length + 2) > maximumBytes) throw new Error(TOO_LARGE);
    }
    const name = start && ![Cell.blank, Cell.error, Cell.serial60].includes(kinds[0])
      ? cellText(kinds[0], numbers[0], store.get(c, top), false) : columnName(c);
    if ((bytes += name.length + 2) > maximumBytes) throw new Error(TOO_LARGE);
    names.push(name);
    columns.push({type, values});
  }
  return {sheet: sheet.name, range: rangeText(plan.chosen, 3), rangeAll, rowCount: rows, columnCount: plan.columns.length, names, columns, dates,
    ...(left ? {hiddenLeftOut: `${left} hidden in the worksheet and left out, as in StatsDirect's analyses.`} : {})};
}
