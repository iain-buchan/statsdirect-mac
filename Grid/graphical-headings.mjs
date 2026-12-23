import {columnName, MAX_COLS, MAX_ROWS} from './store.mjs';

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
  const skip = headingGuard(sheet,row);
  const entries = [];
  for (let c = first; c <= last; c++) {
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
  return {sheet: name, index, revision, version, entries};
}
