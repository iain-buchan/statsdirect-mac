// AI Assist's distribution card (Windows 5.3.22): the two selected columns' measurements for its local check, read as an
// analysis of that selection reads them, so that the card counts only what the confirmed analysis accepts. The engine
// summarises them (statsdirect_measurement_check); none of them is sent to the provider.
import {MAX_ROWS, columnName, kindIndex} from './store.mjs';
import {trimSpace} from './worksheet-r.mjs';
import {checkColumnData, columnEnd} from './analysis-source.mjs';
import {selectionFingerprint} from './ai-selection.mjs';
import {awaitedInView, hiddenAxes, unavailableRow} from './analysis-visibility.mjs';
import {worksheetAreas} from './worksheet-selection-policy.mjs';

// Windows frmSpreadsheetGear.MeasurementDiagnostics.cs: MeasurementDistributionDiagnostics.LargeSampleThreshold and the
// texts of CheckSelectedPairedDifferences and CheckSelectedIndependentSamples (those of Windows 5.4.12, which reads two
// columns chosen separately as well).
const LARGE_SAMPLE_THRESHOLD = 100;
const SELECTION = {
  paired: 'Select two visible columns of matched measurements, over the same rows.',
  independent: 'Select the two visible sample columns, over the same rows.'
};
const TOO_LARGE = 'A paired difference is too large to check. Rescale the measurements and try again.';
// Windows SelectedPairedDifferencePlot's refusal of a selection with no complete pair.
const NO_PAIRS = 'Select at least one complete pair to plot.';
const PLOT_BINS = 16;
// Windows 5.4.11 (ScriptAIPane.WorksheetAnalysis.cs SeveralMeasurementColumns and SeveralColumnsFeedback): the Help's two
// comparisons, and the card, are for two sets of measurements. With this many columns of measurements selected, or more,
// the card does not apply, and says so.
export const SEVERAL_MEASUREMENT_COLUMNS = 3;
export const severalColumnsFeedback = (columns, design) => `${columns} columns of measurements are selected. This card compares two `
  + (design === 'paired' ? 'sets of matched measurements' : 'groups') + `: select the two columns to compare. To compare all ${columns}, type your question below.`;
// Windows 5.4.11 (frmSpreadsheetGear.MeasurementDiagnostics.cs ColumnProfile): the card's caution about a column that may
// not hold measurements. The Mac's Data menu has Split Combined Groups under Organizing, as Windows' has.
const SPLIT = ' This card compares two columns of measurements. To make a column for each group, use Split Combined Groups, under Organizing on the Data menu. Or type your question below.';
const MOST_CODES = 4, FEWEST_FOR_CODES = 6, MOST_DISTINCT_KEPT = 7;

const BLANK = kindIndex('blank'), NUMBER = kindIndex('number'), ERROR = kindIndex('error');
// Constant.MISSING (double.MinValue): every analysis takes a cell holding it as missing.
const MISSING = -Number.MAX_VALUE;
// What double.TryParse(NumberStyles.Float, InvariantCulture) accepts once String.Trim has run: an optional sign, ASCII
// digits with an optional point and exponent, then any ASCII white space and NUL characters, which .NET skips.
const FLOAT = /^[+-]?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?(?=[\t\n\v\f\r ]*\0*$)/;

// The value the engine reads from a cell's text in a numeric column (FullEngine/HostParameters.cs ReadFrame, whose modes
// for the card's methods take no missing markers): NaN for a missing cell ("" or "*" once trimmed, or the MISSING value);
// null for text it refuses; otherwise the number. JavaScript's own trim and Number differ (U+0085, U+FEFF, hexadecimal,
// trailing NULs).
export function analysisNumber(text) {
  const t = trimSpace(text);
  if (t === '' || t === '*') return NaN;
  const m = FLOAT.exec(t);
  if (!m) return null;
  const x = Number(m[0]);
  return !Number.isFinite(x) ? null : x === MISSING ? NaN : x;
}

// A cell of a stored chunk, as analysisNumber reads it. A number cell's double reaches the analysis as String(x), which
// .NET reads back exactly, except that -0 is written "0".
function cellValue(column, chunk, i, r) {
  const kind = chunk.kind[i];
  if (kind === BLANK) return NaN;
  const x = kind === NUMBER ? chunk.num[i] : NaN;
  if (!Number.isNaN(x)) return x === MISSING ? NaN : x + 0;
  return analysisNumber(column.text.get(r) ?? '');
}

// One column's numbers as the caution weighs them (Windows ColumnProfile): how many, whether all are whole, whether each
// is one more than the number before it, the first and the last, and the first few different values.
function columnProfile() { return {count: 0, whole: true, inOrder: true, start: 0, last: 0, distinct: new Set()}; }
function profileAdd(profile, value) {
  if (value === null || Number.isNaN(value)) return;
  if (profile.count === 0) profile.start = value; else if (value !== profile.last + 1) profile.inOrder = false;
  profile.last = value;
  profile.count++;
  if (value !== Math.floor(value)) profile.whole = false;
  if (profile.distinct.size < MOST_DISTINCT_KEPT) profile.distinct.add(value);
}
// Not whole numbers, or more different values than a set of codes would have.
const looksMeasured = profile => profile.count > 0 && (!profile.whole || profile.distinct.size >= MOST_DISTINCT_KEPT);
// A whole number as .NET's "0" format writes it: digits without grouping.
const wholeText = value => value.toLocaleString('en-US', {maximumFractionDigits: 0, useGrouping: false});
const listText = items => items.length === 1 ? items[0] : items.slice(0, -1).join(', ') + ' and ' + items[items.length - 1];
function profileCaution(profile, position, other) {
  if (profile.count === 0)
    return other.count >= 3 ? `Column ${position} holds no numbers, so it may hold group labels and not measurements.` + SPLIT : null;
  const distinct = profile.distinct.size;
  // One value alone says nothing of groups.
  if (profile.whole && distinct >= 2 && distinct <= MOST_CODES && profile.count >= FEWEST_FOR_CODES && profile.count >= 3 * distinct && looksMeasured(other))
    return `Column ${position} holds only the values ${listText([...profile.distinct].sort((a, b) => a - b).map(wholeText))}, so it may hold group codes and not measurements.` + SPLIT;
  if (profile.whole && profile.inOrder && profile.count >= FEWEST_FOR_CODES && !(other.whole && other.inOrder))
    return `Column ${position} holds the whole numbers ${wholeText(profile.start)} to ${wholeText(profile.last)} in order, so it may hold row numbers or identifiers and not measurements.`
      + ' This card compares two columns of measurements: select the two columns to compare.';
  return null;
}
// What stands out when one of the card's two columns may not hold measurements, beside one that does: no numbers (group
// labels), a few repeated whole numbers (group codes), or the whole numbers in order (row numbers or identifiers). Null
// when nothing stands out. `first` and `second`: each column's numbers in row order, null or NaN where it has none.
export function layoutCaution(first, second) {
  const a = columnProfile(), b = columnProfile();
  for (const value of first) profileAdd(a, value);
  for (const value of second) profileAdd(b, value);
  return profileCaution(a, 1, b) ?? profileCaution(b, 2, a);
}

// The selection the card reads (Windows 5.4.12 SelectedColumnPair), the left column first: one rectangle exactly two visible columns
// wide; or two single columns chosen separately over the same rows, in whichever order they were chosen, as two
// rectangles one column wide or as two whole columns, which need not be next to each other. Null for anything else: whole
// rows, more areas, areas over different rows, and a whole column with a rectangle. Select All on a two-column sheet is a
// rectangle two columns wide, which a Windows sheet, 16,384 columns wide, never has.
function selectedPair(selection, store, axes) {
  const current = selection?.current, columns = selection?.columns, rows = selection?.rows;
  if (rows?.length) return null;
  if (current?.range) {
    if (columns?.length) return null;
    const areas = worksheetAreas(selection);
    if (areas.length > 2 || areas.some(({x, y, width, height}) => ![x, y, width, height].every(Number.isInteger)
      || x < 0 || y < 0 || height < 1 || x + width > store.columns.length || y >= store.rows)) return null;
    const [one, other] = areas;
    if (!other) {
      // A drag spans physical addresses, including any hidden columns between the two on screen.
      // Never infer a different endpoint or send the widened rectangle to a provider.
      const right = one.x + one.width - 1;
      return axes.columns.count(one.x, right) === 2 ? {left: one.x, right, top: one.y, bottom: one.y + one.height - 1} : null;
    }
    if (one.width !== 1 || other.width !== 1 || one.x === other.x || one.y !== other.y || one.height !== other.height) return null;
    return {left: Math.min(one.x, other.x), right: Math.max(one.x, other.x), top: one.y, bottom: one.y + one.height - 1};
  }
  if (columns?.length !== 2 || columns.last() >= store.columns.length) return null;
  return {left: columns.first(), right: columns.last(), top: 0, bottom: MAX_ROWS - 1, whole: true};
}

// A column's stored chunks that meet rows first to last, by chunk index; rows in no chunk are blank.
function chunksIn(column, first, last) {
  const chunks = new Map();
  if (column) for (const [index, chunk] of column.chunks) {
    const start = index * chunk.kind.length;
    if (start <= last && start + chunk.kind.length > first) chunks.set(index, chunk);
  }
  return chunks;
}
// Where StatsDirect calculates the worksheet, the first cell that an analysis would refuse is named with the reason, as the
// analysis does (analysis-source.mjs, columnValues).
function refuseUnusable(store, columns, first, last, rows) {
  if (store.localCalculation) for (const c of columns) {
    const why = [unavailableRow(store, c, rows, first, last), ...errorRow(chunksIn(store.cols[c], first, last), first, last, rows)]
      .filter(r => r >= 0).sort((a, b) => a - b).map(r => store.whyUnusable(c, r)).find(Boolean);
    if (why) throw new Error(why);
  }
}
function errorRow(chunks, first, last, rows) {
  let least = Infinity;
  for (const [index, {kind}] of chunks) {
    const start = index * kind.length;
    for (let r = Math.max(first, start), end = Math.min(last, start + kind.length - 1); r <= end && r < least; r++) if (kind[r - start] === ERROR && !rows.hidden(r)) least = r;
  }
  return least < Infinity ? [least] : [];
}
function holdsError(chunks, first, last, rows) {
  for (const [index, {kind}] of chunks) {
    const start = index * kind.length;
    for (let r = Math.max(first, start), end = Math.min(last, start + kind.length - 1); r <= end; r++) if (kind[r - start] === ERROR && !rows.hidden(r)) return true;
  }
  return false;
}
// ReadFrame's refusal of a cell that is not a number, naming the cell by its worksheet address (ReadFrame counts rows from
// the first one read) and its trimmed text by at most 40 characters; in row 1 without the header option, a heading may be
// the cause.
function notNumeric(store, c, r) {
  const text = trimSpace(store.get(c, r));
  let end = 0;
  for (let shown = 0; end < text.length && shown < 40; shown++) end += text.codePointAt(end) > 0xffff ? 2 : 1;
  const message = `Cell ${columnName(c)}${r + 1}: ‘${end < text.length ? text.slice(0, end) + '…' : text}’ is not numeric. Correct it or use * for a missing value.`;
  return r === 0 && !store.headerRow ? message + ' If row 1 holds column names, tick “First row has column names”.' : message;
}

// Whether column c holds a number in rows first to last, as the card reads a cell (cellValue): text that is no number,
// a blank and a missing value are none.
function holdsNumber(store, c, first, last, rows) {
  const column = store.cols[c];
  for (const [index, chunk] of chunksIn(column, first, last)) {
    const size = chunk.kind.length, start = index * size;
    for (let r = Math.max(first, start), end = Math.min(last, start + size - 1); r <= end; r++) {
      if (rows.hidden(r)) continue;
      const x = cellValue(column, chunk, r - start, r);
      if (x !== null && !Number.isNaN(x)) return true;
    }
  }
  return false;
}

// Windows 5.4.11 (frmSpreadsheetGear.MeasurementDiagnostics.cs CountSelectedMeasurementColumns and SelectedColumnSpan),
// with the click fingerprint of the same call. `count`: how many of the selected columns hold a number in the selected
// rows that are in use, counted on this computer and sent nowhere; the count stops at `limit`. The rows are those an
// analysis reads, so row 1 is left out when it holds the column names. As on Windows, a column that two areas share is
// looked at in the first of them only. `span`: how many columns the selection spans, which its address alone gives, for
// the assistant, which is told the address in any case; null for whole rows, where the address names no columns.
export function selectedMeasurementColumns(workbook, sheetIndex, selection, limit = 32) {
  const store = workbook.sheets[sheetIndex].store, fingerprint = selectionFingerprint(workbook, sheetIndex, selection);
  const axes=hiddenAxes(store);
  const width = store.columns.length, top = store.headerRow ? 1 : 0, areas = [];
  for (const {x, y, width: w, height} of selection ? worksheetAreas(selection) : [])
    if ([x, y, w, height].every(Number.isInteger)) areas.push({left: x, right: x + w - 1, first: y, last: y + height - 1});
  for (const c of selection?.columns ?? []) areas.push({left: c, right: c, first: 0, last: MAX_ROWS - 1});
  const wholeRows = !!selection?.rows?.length;
  if (wholeRows) areas.push({left: 0, right: width - 1, first: selection.rows.first(), last: selection.rows.last(), rows: selection.rows});
  const seen = new Set();
  let count = 0;
  for (const area of areas) {
    for (let c = Math.max(0, area.left); c <= Math.min(area.right, width - 1); c++) {
      if (seen.has(c)) continue;
      seen.add(c);
      if (axes.columns.hidden(c)) continue;
      const first = Math.max(area.first, top), last = Math.min(area.last, columnEnd(store, c, axes) - 1);
      if (count >= limit || last < first) continue;
      // Whole rows may be scattered: each run of them is read on its own.
      const runs = area.rows ? rowRuns(area.rows, first, last) : [[first, last]];
      if (runs.some(([from, to]) => holdsNumber(store, c, from, to, axes.rows))) count++;
    }
  }
  return {count, span: wholeRows ? null : seen.size, fingerprint};
}
// The runs of selected whole rows that meet rows first to last, as [from, to] pairs. Glide keeps a row selection as
// [start, end) slices (its `items`), which holds a million rows in a few numbers.
function rowRuns(rows, first, last) {
  const items = Array.isArray(rows.items) ? rows.items : [[rows.first(), rows.last() + 1]];
  return items.map(([a, b]) => [Math.max(a, first), Math.min(b - 1, last)]).filter(([from, to]) => from <= to);
}

// The selected columns' values for design 'paired' or 'independent', with the selection's click fingerprint
// (ai-selection.mjs) taken in the same call. Always {sheet, sheetName, design, left, right, headerRow, firstRow, lastRow,
// fingerprint}, the rows 1-based and null when none is read; then either `error`, a text the user sees as it is, or the
// values: paired `pairs` and `differences` (left minus right over the complete pairs in row order, a Float64Array),
// independent `samples`, each column's count with its values while there are at most 100. Since Windows 5.4.11 also
// `several`, what the card says of a selection that is not two columns and holds three or more columns of measurements,
// and `caution`, what it says when one of its two columns may not hold measurements (layoutCaution): a cell that is no
// number counts there as no number, as Windows reads it, so a column of labels is named even though its first cell is
// refused.
export function measurementColumns(workbook, sheetIndex, selection, design) {
  if (design !== 'paired' && design !== 'independent') throw new Error('The measurement design must be paired or independent.');
  const sheet = workbook.sheets[sheetIndex], store = sheet.store, headerRow = !!store.headerRow;
  const axes = hiddenAxes(store);
  const fingerprint = selectionFingerprint(workbook, sheetIndex, selection), pair = selectedPair(selection, store, axes);
  if (!pair || axes.columns.hidden(pair.left) || axes.columns.hidden(pair.right)) {
    const {count} = selectedMeasurementColumns(workbook, sheetIndex, selection);
    return {sheet: sheetIndex, sheetName: sheet.name, design, left: null, right: null, headerRow, firstRow: null, lastRow: null, fingerprint,
      error: SELECTION[design], ...(count >= SEVERAL_MEASUREMENT_COLUMNS ? {several: severalColumnsFeedback(count, design)} : {})};
  }
  const {left, right} = pair;
  // The rows an analysis reads: from row 2 when row 1 holds the column names, to the last row of either column that holds
  // a value or a formula result it refuses (analysis-source.mjs columnEnd); the rows after it are blank in both columns.
  const first = Math.max(pair.top, headerRow ? 1 : 0);
  const last = Math.min(pair.bottom, Math.max(columnEnd(store, left, axes), columnEnd(store, right, axes)) - 1);
  // Every cell of selected cells has to be fit for use, also below the last value: an array formula that may still fill one
  // of them would add to the data. Whole columns end with their last value.
  const checked = pair.whole ? last : pair.bottom;
  const result = {sheet: sheetIndex, sheetName: sheet.name, design, left, right, headerRow,
    firstRow: last >= first ? first + 1 : null, lastRow: last >= first ? last + 1 : null, fingerprint};
  const a = store.cols[left], b = store.cols[right], chunksA = chunksIn(a, first, last), chunksB = chunksIn(b, first, last);
  // Refused in the analysis's order: Excel errors, then formula results it cannot use (checkColumnData), then the first
  // cell that is not a number, the left column first (ReadFrame reads one column after the other).
  try {
    if (awaitedInView(store, [left, right], axes.rows, first, pair.bottom)) throw new Error(store.whyAwaited);
    refuseUnusable(store, [left, right], first, checked, axes.rows);
    checkColumnData({errors: Number(holdsError(chunksA, first, last, axes.rows) || holdsError(chunksB, first, last, axes.rows)),
      uncached: Number(unavailableRow(store, left, axes.rows, first, checked)>=0 || unavailableRow(store, right, axes.rows, first, checked)>=0)});
  } catch (error) { return {...result, error: error.message}; }
  const paired = design === 'paired', differences = paired ? new Float64Array(axes.rows.count(first,last)) : null;
  const samples = [{count: 0, values: []}, {count: 0, values: []}];
  const profiles = [columnProfile(), columnProfile()];
  let pairs = 0, overflow = false, refused = null, leftRefused = false;
  // One pass over both columns, a stored chunk at a time.
  for (const index of [...new Set([...chunksA.keys(), ...chunksB.keys()])].sort((i, j) => i - j)) {
    const ca = chunksA.get(index), cb = chunksB.get(index), size = (ca ?? cb).kind.length, start = index * size;
    for (let r = Math.max(first, start), end = Math.min(last, start + size - 1); r <= end; r++) {
      if (axes.rows.hidden(r)) continue;
      const x = ca ? cellValue(a, ca, r - start, r) : NaN, y = cb ? cellValue(b, cb, r - start, r) : NaN;
      // The caution weighs every row of both columns, whatever the analysis refuses.
      profileAdd(profiles[0], x);
      profileAdd(profiles[1], y);
      if (leftRefused) continue;   // the first refusal in the left column stands
      if (x === null) { refused = [left, r]; leftRefused = true; continue; }
      if (refused) continue;   // a refusal in the right column stands unless one in the left column follows it
      if (y === null) { refused = [right, r]; continue; }
      if (paired) {
        if (Number.isNaN(x) || Number.isNaN(y)) continue;
        // Windows refuses a difference that RunRecord.Missing would drop: infinite after an overflow, or double.MinValue.
        const d = x - y;
        if (!Number.isFinite(d) || d === MISSING) overflow = true; else differences[pairs++] = d;
      } else {
        // Each column on its own; Windows keeps its first 100 values, for Shapiro–Wilk up to the large-sample threshold.
        if (!Number.isNaN(x) && ++samples[0].count <= LARGE_SAMPLE_THRESHOLD) samples[0].values.push(x);
        if (!Number.isNaN(y) && ++samples[1].count <= LARGE_SAMPLE_THRESHOLD) samples[1].values.push(y);
      }
    }
  }
  const caution = profileCaution(profiles[0], 1, profiles[1]) ?? profileCaution(profiles[1], 2, profiles[0]);
  if (caution) result.caution = caution;
  if (refused) return {...result, error: notNumeric(store, ...refused)};
  if (overflow) return {...result, error: TOO_LARGE};
  if (paired) return {...result, pairs, differences: differences.subarray(0, pairs)};
  return {...result, samples: samples.map(({count, values}) => ({count, values: count <= LARGE_SAMPLE_THRESHOLD ? values : []}))};
}

// The paired card's plot (Windows 5.3.43, frmSpreadsheetGear.MeasurementDiagnostics.cs SelectedPairedDifferencePlot): the
// first-minus-second differences of the selection the card reads, read again as measurementColumns reads them, with the
// click fingerprint of the same call. {fingerprint, error}, the text shown on the card, or {fingerprint, plot}: the two
// columns' names, the count of complete pairs, the smallest and largest difference, and the differences themselves in row
// order while there are at most 100; above that, counts in 16 equal-width bins (one bin when every difference is the
// same), so the size of the chart and of its message is bounded. A column is named by row 1 when it holds the column
// names, otherwise by its letter; two columns of one name take their letters as well. Plain values only: this is the
// reply to callAsyncJavaScript, and it goes no further than the card.
export function pairedDifferencePlot(workbook, sheetIndex, selection) {
  const read = measurementColumns(workbook, sheetIndex, selection, 'paired'), {fingerprint} = read;
  if (read.error) return {fingerprint, error: read.error};
  const differences = read.differences, count = read.pairs;
  if (!count) return {fingerprint, error: NO_PAIRS};
  let min = Infinity, max = -Infinity;
  for (let i = 0; i < count; i++) {
    const d = differences[i];
    if (d < min) min = d;
    if (d > max) max = d;
  }
  const store = workbook.sheets[sheetIndex].store;
  const title = c => {
    const name = trimSpace(String(store.columnTitle(c) ?? ''));
    return !name || name === `Column ${columnName(c)}` ? columnName(c) : name;
  };
  let first = title(read.left), second = title(read.right);
  if (first.toUpperCase() === second.toUpperCase()) {
    first += ` (${columnName(read.left)})`;
    second += ` (${columnName(read.right)})`;
  }
  const plot = {first, second, count, min, max};
  if (count <= LARGE_SAMPLE_THRESHOLD) plot.values = Array.from(differences);
  else {
    const bins = new Array(min === max ? 1 : PLOT_BINS).fill(0), span = max - min;
    for (let i = 0; i < count; i++) {
      const d = differences[i];
      // Halving first keeps a span beyond the largest double finite, as the Windows program and the page's layout do.
      const fraction = min === max ? 0 : Number.isFinite(span) ? (d - min) / span : (d * 0.5 - min * 0.5) / (max * 0.5 - min * 0.5);
      bins[Math.min(Math.max(Math.trunc(fraction * bins.length), 0), bins.length - 1)]++;
    }
    plot.bins = bins;
  }
  return {fingerprint, plot};
}

// What reaches Swift through callAsyncJavaScript, plain values only. The paired differences go as a typed snapshot, one
// f64 column in row order, posted with `post` (main.tsx postSnapshot, answering {id, bytes}); the engine reads its file,
// and Swift forgets it once the engine has replied.
export async function measurementTransfer(result, post) {
  const {differences, ...transfer} = result;
  if (!differences?.length) return transfer;
  const n = differences.length, rows = new Uint32Array(n);
  for (let i = 0; i < n; i++) rows[i] = i;
  const {id, bytes} = await post([{name: '', columns: [{col: 0, rows, kinds: new Uint8Array(n).fill(NUMBER), nums: differences, texts: new Map(), formulas: new Map()}]}]);
  return {...transfer, snapshot: {id, bytes}};
}
