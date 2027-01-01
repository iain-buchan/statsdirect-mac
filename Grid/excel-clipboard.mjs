// Cells copied in Excel. The text of the copy has only what Excel shows, 3.14 for 3.14159 and 5-Jun for a date with its year, so the app
// gives the page Excel's own cells beside it (FullEngine/WorkbookClipboard.cs). They are used where they are certainly the cells of the
// text, which leaves out hidden rows and columns. Where they are not, the text is pasted, as from any other program.
import {firstIndex} from './analysis-visibility.mjs';
import {numberFormat} from './number-format.mjs';
import {shownDuration} from './serial.mjs';
import {KINDS, scanDelimited} from './store.mjs';

// The copied cell at column x and row y of the text, as {text, kind, format, number} in the worksheet's own terms, and undefined for a blank
// one. The number is that of a date or a time.
// Undefined instead of this function where the cells and the text do not agree.
export function excelCells(text, copy) {
  if (!copy) return;
  const columns = new Map(copy.cells.map(column => [column.column, column]));
  const cellAt = (c, r) => {
    const column = columns.get(c);
    if (!column) return;
    const i = firstIndex(column.rows.length, i => column.rows[i] >= r);
    if (column.rows[i] === r) return {text: String(column.values[i]), kind: KINDS[column.kinds[i]], format: copy.formats[column.formats[i]], number: column.numbers?.[i] ?? NaN};
  };
  const shape = scanDelimited(text, '\t', () => {});
  if (!shape.rows) return;
  for (const rows of places(copy.rows, copy.hiddenRows, shape.rows)) for (const cols of places(copy.columns, copy.hiddenColumns, shape.cols)) {
    const cell = (x, y) => cellAt(cols.at(x), rows.at(y));
    let agrees = !copy.cells.some(({column, rows: filled}) => filled.length && cols.left(column) || filled.findLast(row => rows.left(row)) !== undefined);
    if (agrees) scanDelimited(text, '\t', (x, y, field) => { agrees &&= shows(field, cell(x, y)); });
    if (agrees) return cell;
  }
}
// Where the rows or columns of the text can lie in the copied range: one after another, or without the hidden ones. `left` is true for one
// that the text would then have left out for no reason, unless it is blank: Excel ends the text of a whole column at its last cell.
function* places(count, hidden, wanted) {
  if (wanted <= count) yield {at: i => i, left: i => i >= wanted};
  if (!hidden.length) return;
  const isHidden = i => hidden.some(([first, last]) => i >= first && i <= last), shown = [];
  for (let i = 0; i < count && shown.length < wanted; i++) if (!isHidden(i)) shown.push(i);
  if (shown.length === wanted) yield {at: i => shown[i], left: i => i > shown[wanted - 1] && !isHidden(i)};
}

const written = text => text.replace(/\r\n?/g, '\n').replaceAll('"', '').trim(), HASHES = /^#+$/;
// Whether Excel can show the cell as this text. Only what is certain counts against it, since a custom format can show anything.
function shows(field, cell) {
  if (field === cell?.text) return true;
  const shown = written(field), code = cell?.format ?? '';
  if (!cell) return !shown;
  if (!shown) return cell.text === '0' || code.includes(';') || !written(cell.text);
  if (HASHES.test(shown)) return true;                                          // wider than its column
  if (cell.kind === 'text') return shown === written(cell.text) || code !== '@' && /[;@]/.test(code);
  if (cell.kind === 'error') return shown[0] === '#';                           // errors and TRUE are in the language of Excel
  if (cell.kind !== 'number') return true;
  const format = numberFormat(code);
  if (format.kind !== 'general' && !format.parts) return true;
  const readings = ['.', ','].map(separator => rounds(shown, Math.abs(Number(cell.text)), separator)).filter(result => result !== undefined);
  return readings.length ? readings.includes(true) : /\d/.test(shown);
}
// Whether the number, rounded at the last digit that is shown, is what is shown with this sign before its decimals. Undefined where that is
// no such number. Its own sign is not looked at, since a format can leave that out.
function rounds(shown, value, separator) {
  const [, digits = '', power = 0] = /^[^\d.,]*([\d.,'’\s]*\d[.,]?)(?:E([+-]?\d+))?\D*$/i.exec(shown) ?? [], [whole, decimals = '', more] = digits.split(separator);
  if (!digits || more !== undefined || /\D/.test(decimals)) return;
  const unit = 10 ** (Number(power) - decimals.length - (shown.includes('%') ? 2 : 0));
  return Math.abs(Number(whole.replace(/\D/g, '') + decimals) * unit - value) <= 0.5000001 * unit + 1e-14 * value;
}

// What is said of a paste from Excel for which its cells could not be used, or were gone because the workbook was closed. Labels lose nothing.
export const shownOnly = (text, known) => known?.excel === undefined || !/\d/.test(text) ? '' : known.closed ?
  'Numbers have only the digits that Excel showed. For the full values, keep the workbook open in Excel until you have pasted.' :
  'The full values could not be read from Excel, so numbers have only the digits that Excel shows.';
// The cells for the table of a form, as rows of text: numbers in full, and dates and times as the worksheet writes them.
export function excelValues(text, copy) {
  const cell = excelCells(text, copy);
  if (!cell) return;
  const rows = [];
  scanDelimited(text, '\t', (x, y) => {
    const {text = '', kind} = cell(x, y) ?? {};
    (rows[y] ??= []).push(kind === 'datetime' ? text.replace(/ 00:00:00$/, '') : kind === 'timespan' ? shownDuration(text) : text);
  });
  return rows;
}
