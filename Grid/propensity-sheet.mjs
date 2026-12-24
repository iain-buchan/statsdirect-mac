// The worksheet of a Propensity Scores and Regression tab (Windows 5.4.18, StatsDirectUI/Propensity/PropensitySheet.cs).
// The tab takes one local snapshot of one worksheet, so every column index maps to the same worksheet row: row 1 holds the
// headings, whatever "First row has column names" says, and nothing is compacted, sampled or filtered on the way. A cell comes
// back as Windows' worksheet gives it: a number for a number, a date or a duration (its serial number), text, TRUE or FALSE as
// text, or null for a blank cell. The record of a run and its script in R depend on the same values on both platforms.
import {columnName} from './store.mjs';
import {columnOrigin} from './graphical-headings.mjs';
import {worksheetAreas} from './worksheet-selection-policy.mjs';

const ROWS = 50_000, CELLS = 500_000, TEXT = 2_000_000, DAY = 86_400_000;
const REMOVED = 'The source worksheet is no longer in this workbook. Close this analysis and choose the new worksheet.';
const HEADINGS = 'Use column headings in row 1 with one observation per row below. For a worked example, open Help → Example workbook and choose Regression.';
// The Mac's grid does not calculate formulas: a result that was never saved, or may be out of date, is refused in the words
// that every other analysis uses for it (Windows refuses a formula in a workbook with manual calculation).
const UNCALCULATED = 'Recalculate and save this workbook in Excel, then reopen it before analysing formula cells.';

const DATE = /^(\d{4})-(\d\d)-(\d\d)(?:[ T](\d\d):(\d\d)(?::(\d\d)(?:\.(\d{1,7})\d*)?)?)?Z?$/;
const DURATION = /^(-)?(?:(\d+)\.)?(\d+):([0-5]\d):([0-5]\d)(?:\.(\d{1,7}))?$/;
// Milliseconds from the digits after the decimal point of the seconds.
const fraction = digits => digits ? Number(digits.padEnd(7, '0')) / 10_000 : 0;

// The serial number of the grid's date text, the inverse of what the workbook loader did (WorkbookIO.cs, TryDateSerial): days
// from the first day of the workbook's date system, with Excel's own 29 February 1900. Null for a date before that first day,
// which Excel cannot hold as a date and the grid saves as text.
export function dateSerial(text, date1904 = false) {
  const m = DATE.exec(text);
  if (!m) return null;
  const [year, month, day, hour, minute, second] = m.slice(1, 7).map(part => Number(part ?? 0));
  const leapDay = !date1904 && year === 1900 && month === 2 && day === 29;
  const midnight = leapDay ? Date.UTC(1900, 2, 1) : Date.UTC(year, month - 1, day), read = new Date(midnight);
  if (year < 1899 || hour > 23 || minute > 59 || second > 59) return null;
  if (!leapDay && (read.getUTCFullYear() !== year || read.getUTCMonth() !== month - 1 || read.getUTCDate() !== day)) return null;
  const clock = ((hour * 60 + minute) * 60 + second) * 1000 + Math.trunc(fraction(m[7]));
  let serial = (midnight - Date.UTC(1899, 11, 30) + clock) / DAY;
  serial -= date1904 ? 1462 : leapDay || serial < 61 ? 1 : 0;
  return serial >= (date1904 ? 0 : 1) ? serial : null;
}
// The days of a duration or a time of day, [-][d.]hh:mm:ss[.fffffff].
export function durationDays(text) {
  const m = DURATION.exec(text);
  if (!m) return null;
  const [days, hours, minutes, seconds] = m.slice(2, 6).map(part => Number(part ?? 0));
  const value = (days * DAY + ((hours * 60 + minutes) * 60 + seconds) * 1000 + fraction(m[6])) / DAY;
  return m[1] ? -value : value;
}

function sourceSheet(workbook, name) {
  const sheet = workbook.sheets.find(sheet => sheet.name === name);
  if (!sheet) throw new Error(REMOVED);
  if (sheet.hidden) throw new Error('The source worksheet must be visible.');
  return sheet;
}
// The file's hidden rows and columns are kept in its own places (hiddenSpans); a column inserted here is never hidden.
function requireVisibleRows(sheet, last) {
  const hidden = (sheet.hiddenSpans ?? []).filter(span => !span.columns && span.first < last);
  if (hidden.length) throw new Error('Row ' + (Math.min(...hidden.map(span => span.first)) + 1) +
    ' is hidden. Clear filters and unhide rows or copy the intended cohort to a separate worksheet.');
}
function hiddenColumns(sheet) {
  const spans = (sheet.hiddenSpans ?? []).filter(span => span.columns);
  return c => {
    const {c: source, insertion} = columnOrigin(c, sheet.store.inserts);
    return !insertion && spans.some(span => span.first <= source && source <= span.last);
  };
}
function cell(sheet, c, r) {
  const {store} = sheet, kind = store.kind(c, r);
  if (store.formulaUnavailable(c, r)) throw new Error(UNCALCULATED);
  if (kind === 'blank') return null;
  const text = store.get(c, r);
  if (kind === 'boolean') return text.toUpperCase();
  const value = kind === 'number' ? Number(text) : kind === 'datetime' ? dateSerial(text, sheet.date1904)
    : kind === 'timespan' ? durationDays(text) : null;
  if (kind === 'error' || kind === 'number' && !Number.isFinite(value))
    throw new Error('Check the value in ' + columnName(c) + (r + 1) + ' before starting the analysis.');
  return value === 0 ? 0 : value ?? text;
}
const heading = (sheet, c) => String(cell(sheet, c, 0) ?? '').trim();

// What the host asked for, or {refused}: the reason, in the words that the user reads. Any other failure is thrown to the host.
export function answered(read) {
  try { return read(); }
  catch (error) {
    if (error?.constructor === Error) return {refused: error.message};
    throw error;
  }
}

// The whole of a worksheet: every visible column with a heading in row 1, and every row below it. `known` is the stamp of the
// snapshot the host already holds: while it is the same nothing has changed, and no cell is read. The snapshot travels as text,
// so that its numbers reach the page and the record of the run exactly as they are here.
export function propensitySheet(workbook, {sheet: name, book, known}) {
  const sheet = sourceSheet(workbook, name), {store} = sheet;
  const stamp = [workbook.revision, store.version, book].join(' ');
  if (known === stamp) return {stamp};
  // A formula whose result was never saved reads as a blank cell: the last row is not taken to be above it.
  const rows = Math.max(store.usedRows(), store.unavailableExtent().rows, 1) - 1;
  if (rows > ROWS) throw new Error('Choose a worksheet with up to 50,000 data rows. No rows were sampled.');
  requireVisibleRows(sheet, rows + 1);
  const columns = [], hidden = hiddenColumns(sheet);
  let length = 0;
  const counted = value => {
    if (typeof value === 'string' && (length += value.length) > TEXT)
      throw new Error('Choose a worksheet with less text. No values were truncated.');
    return value;
  };
  for (let c = 0; c < store.columns.length; c++) {
    if (hidden(c)) continue;
    const title = counted(heading(sheet, c));
    if (!title) continue;
    if (rows * (columns.length + 1) > CELLS)
      throw new Error('Choose a smaller worksheet with up to 500,000 data cells under visible headings. No rows were sampled.');
    columns.push({letter: columnName(c), name: title, values: Array.from({length: rows}, (_, r) => counted(cell(sheet, c, r + 1)))});
  }
  if (!columns.length || !rows) throw new Error(HEADINGS);
  return {stamp, text: JSON.stringify({type: 'sheet', sheet: name, book, columns})};
}

// The letters of the columns that the selection names, from the left. Only an explicit request reads the selection. A partial
// range chooses columns, never observations, and the whole of it is refused when a column has no heading to be known by, so
// that no covariate is silently dropped. `selection` is the selection as its readers take it (dataSelection): the cell where
// the cursor stood before columns were added with Command held is not a choice of its column.
export function selectedColumns(workbook, index, selection, {sheet: name, book, multiple = true}) {
  const sheet = sourceSheet(workbook, name);
  if (workbook.sheets[index] !== sheet) throw new Error('Select columns on ' + name + ' in ' + book + ', then return to this tab.');
  const chosen = new Set(selection.columns.toArray());
  for (const {x, width} of worksheetAreas(selection)) for (let c = x; c < x + width; c++) chosen.add(c);
  if (selection.rows.length) sheet.store.columns.forEach((_, c) => chosen.add(c));
  if (!chosen.size) throw new Error('Select a heading or cells in the worksheet columns you want to use.');
  const hidden = hiddenColumns(sheet), columns = [...chosen].sort((a, b) => a - b);
  const known = columns.filter(c => !hidden(c) && heading(sheet, c));
  if (!known.length) throw new Error('Select a visible worksheet column with a heading in row 1.');
  if (known.length !== columns.length) throw new Error('Column ' + columnName(columns.find(c => !known.includes(c))) +
    ' is hidden or has no heading in row 1. No columns were added. Select only visible columns with headings.');
  if (!multiple && known.length !== 1) throw new Error('Select just one visible column with a heading in row 1.');
  return known.map(columnName);
}

// The columns that the record of a run points to, as the worksheet holds them now, for its script in R: the heading and every
// value from row 2 to row `end`, for 1-based column numbers. Nothing is given while a row or a column of it is hidden.
export function propensityColumns(workbook, {sheet: name, columns, end}) {
  const sheet = sourceSheet(workbook, name), hidden = hiddenColumns(sheet);
  if (!Number.isInteger(end) || end < 2 || end > ROWS + 1 || (end - 1) * columns.length > CELLS)
    throw new Error('the record does not describe a worksheet of this analysis');
  requireVisibleRows(sheet, end);
  return {columns: columns.map(column => {
    const c = column - 1;
    if (hidden(c)) throw new Error('Column ' + columnName(c) + ' is hidden.');
    return {heading: heading(sheet, c), values: Array.from({length: end - 1}, (_, r) => cell(sheet, c, r + 1))};
  })};
}
