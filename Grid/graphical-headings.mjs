import {columnName, MAX_COLS, MAX_ROWS} from './store.mjs';
import {populatedBounds} from './worksheet-r.mjs';
import {worksheetAreas} from './worksheet-selection-policy.mjs';

// The picker must not sample the first row, detect headings or inspect a used range.
export function graphicalSheets(workbook, active) {
  return workbook.sheets.map(({name, hidden, lettersOnly, store}, index) => ({
    index, name, hidden: !!hidden, active: index === active, lettersOnly: !!lettersOnly,
    rows: store.rows, columns: store.columns.length, revision: workbook.revision, version: store.version
  }));
}

export function columnIndex(value) {
  if (typeof value !== 'string' || !/^[a-zA-Z]{1,3}$/.test(value))
    throw new Error('Enter column letters from A to XFD.');
  let n = 0;
  for (const ch of value.toUpperCase()) n = n * 26 + ch.charCodeAt(0) - 64;
  return n - 1;
}

// Refer to the original column or to the *specific* insertion that created the column.
// Undo removes that insertion. Redo restores it, but a subsequent insertion at the same
// position is a distinct column and must never inherit the old link.
export function columnOrigin(c, inserts) {
  for (let i = inserts.length - 1; i >= 0; i--) {
    const insertion = inserts[i];
    if (c < insertion.col) continue;
    if (c < insertion.col + insertion.count) return {c, insertion};
    c -= insertion.count;
  }
  return {c, insertion:null};
}

// Eligibility alone is safe when reopening an embedded link. Never fetch cell text
// here. Only the explicit heading picker below may read a confirmed heading.
export function headingGuard(sheet, row) {
  const {store, hiddenSpans = [], mergedRegions = []} = sheet;
  const r = row - 1;
  const hiddenRow = row > 0 && hiddenSpans.some(s => !s.columns && s.first <= r && r <= s.last);
  const columns = hiddenSpans.filter(s => s.columns);
  const merges = row ? mergedRegions.filter(m => m.firstRow <= r && r <= m.lastRow) : [];
  return c => {
    const origin = columnOrigin(c, store.inserts);
    const source = origin.insertion ? -1 : origin.c;
    if (sheet.hidden || hiddenRow || columns.some(s => s.first <= source && source <= s.last)) return 'Hidden';
    if (!row) return '';
    if (sheet.lettersOnly) return 'Values only';
    if (merges.some(m => m.firstColumn <= source && source <= m.lastColumn)) return 'Merged';
    if (store.readOnly(c, r)) return 'Formula';
    if (store.kind(c, r) === 'error') return 'Error';
    return '';
  };
}

// Read only the row and columns the user confirmed. No commit, selection change,
// formula evaluation, title inference, fallback to neighbours or workbook export.
export function graphicalHeadings(workbook, index, row, from, to, expected) {
  const sheet = Number.isInteger(index) && workbook.sheets[index];
  if (!sheet || sheet.hidden) throw new Error('Choose a visible worksheet.');
  const {store, name} = sheet;
  const revision = workbook.revision, version = store.version;
  if (expected !== undefined && (expected?.index !== index || expected.name !== name ||
      expected.revision !== revision || expected.version !== version))
    throw new Error('The worksheet has changed. Refresh and confirm the headings again.');
  if (!Number.isInteger(row) || row < 0 || row > Math.min(store.rows, MAX_ROWS))
    throw new Error('Choose a worksheet row, or enter 0 for column letters.');
  if (row && sheet.lettersOnly)
    throw new Error('This workbook contains imported values only. Use row 0 for column letters or type variable names.');
  const first = columnIndex(from), last = columnIndex(to);
  if (first > last || last >= Math.min(store.columns.length, MAX_COLS))
    throw new Error('Choose columns on this worksheet from left to right.');
  if (last - first >= 256) throw new Error('Read up to 256 columns at a time.');
  const entries = headingEntries(sheet, row, Array.from({length: last - first + 1}, (_, i) => first + i));
  return {sheet: name, index, revision, version, entries};
}

// The headings of the given columns in one row: the cells of that row and no others.
function headingEntries(sheet, row, columns) {
  const {store} = sheet;
  const skip = headingGuard(sheet,row);
  const entries = [];
  for (const c of columns) {
    let heading = '', skipped = skip(c);
    if (!skipped && row) {
      const text = store.get(c, row - 1), kind = store.kind(c, row - 1);
      if (text.length > 512) skipped = 'Too long';
      // Match the invariant spelling used when Excel files reopen on either platform.
      // Literal text, including decimal commas and leading zeroes, is never parsed.
      else if (kind === 'number' && text.trim() && Number.isFinite(Number(text))) heading = String(Number(text));
      else if (kind === 'boolean') heading = text.toUpperCase();
      else heading = text;
    }
    entries.push({column: columnName(c), heading, skipped});
  }
  return entries;
}

// Windows 5.4.17 (GraphicalHeadings.ReadSelected): the headings of the columns that are selected in the worksheet, for the
// user who selects columns and then asks for the editor: row 1 of those columns or, when the whole selection lies in one
// row, that row, which is the selected cells themselves. No other cell is read. Null when nothing is selected for this:
// one cell alone, columns outside the used part of the sheet, or a heading row that is hidden. `selection` is the selection
// as its readers take it (dataSelection): without the cell where the cursor stood when areas were added to it.
export function graphicalSelected(workbook, index, selection) {
  const sheet = Number.isInteger(index) && workbook.sheets[index];
  if (!sheet || sheet.hidden || !selection) return null;
  const {store, name} = sheet;
  const rects = worksheetAreas(selection), wholeColumns = selection.columns.toArray(), wholeRows = selection.rows.length;
  if (!rects.length && !wholeColumns.length && !wholeRows) return null;
  if (rects.length === 1 && rects[0].width === 1 && rects[0].height === 1 && !wholeColumns.length && !wholeRows) return null;
  const used = populatedBounds(store);
  if (!used) return null;
  const last = Math.min(used.right, store.columns.length - 1, MAX_COLS - 1), chosen = new Set();
  const take = (from, to) => { for (let c = Math.max(from, used.left); c <= Math.min(to, last); c++) chosen.add(c); };
  for (const {x, width} of rects) take(x, x + width - 1);
  for (const c of wholeColumns) take(c, c);
  if (wholeRows) take(used.left, last);
  const columns = [...chosen].sort((a, b) => a - b);
  if (!columns.length) return null;
  // Every area in the same single row: those cells are the headings. A whole column is never in one row.
  const rows = new Set(rects.map(area => area.height === 1 ? area.y : -1));
  if (wholeRows) rows.add(wholeRows === 1 ? selection.rows.first() : -1);
  if (wholeColumns.length) rows.add(-1);
  const only = rows.size === 1 ? [...rows][0] : -1;
  // An import of values only has no heading cells to read: its columns are listed by their letters.
  const row = sheet.lettersOnly ? 0 : Number.isInteger(only) && only >= 0 ? only + 1 : 1;
  if (row > Math.min(store.rows, MAX_ROWS)) return null;
  const r = row - 1;
  if (row && (sheet.hiddenSpans ?? []).some(s => !s.columns && s.first <= r && r <= s.last)) return null;
  return {sheet: name, index, revision: workbook.revision, version: store.version, row,
    entries: headingEntries(sheet, row, columns.slice(0, 256)), limited: columns.length > 256};
}
