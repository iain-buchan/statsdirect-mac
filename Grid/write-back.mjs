import {MAX_ROWS, MAX_COLS} from './store.mjs';
import {hiddenAxes, matchesVisibleRows, physicalRows} from './analysis-visibility.mjs';
// Plan against column identities. Inserting a column moves its data and metadata together;
// only analysis output and explicit replacements become cell edits.
export const PLACEMENTS = ['FirstColumn', 'BeforeSelection', 'ReplaceSelection', 'AfterSelection', 'LastColumn'];
const LABELS = {FirstColumn: 'as the first columns', BeforeSelection: 'before the selected columns', ReplaceSelection: 'in place of the selected columns', AfterSelection: 'after the selected columns', LastColumn: 'after the last used column'};
const BLANK = {text: '', kind: 'blank'};
// Plans the edits for `frames` (engine output frames: {columns, cells:[{col,row,text,kind}], lengths, missingIndicator, placement})
// in `store` at `placement`, relative to the analysis input `range` ({firstRow, lastRow, columns}).
// Returns {edits:[[col,row,text,kind]], rows, cols, written:[{x,y,width,height}], shown, message}; the caller applies the edits as
// one undo step and selects `shown`, the blocks of the first frame written. `input` is where the columns of `range` are afterwards.
export function planWriteBack(store, frames, placement, range, options = {}) {
  if (!Array.isArray(frames) || !frames.length) throw new Error('There is no data to write.');
  if (!PLACEMENTS.includes(placement)) throw new Error('Unknown write position.');
  const edits = [], written = [], inserts = [];
  const header = !!store.headerRow || !!options.startAtTop;
  let rows = store.rows, cols = store.columns.length;
  // The selected columns of the analysis input, each once and in the order in which the analysis took them, as the Windows grid
  // uses its current selection (SelectedAreas.Columns). Columns may have been selected apart.
  let selection = Array.isArray(range?.columns) ? [...new Set(range.columns.filter(c => Number.isInteger(c) && c >= 0 && c < MAX_COLS))] : [];
  const axes=hiddenAxes(store), hidden=axes.rows;
  if (selection.some(c=>axes.columns.hidden(c))) throw new Error('A selected column is hidden. Choose visible columns and run the analysis again.');
  const hasRange=Number.isInteger(range?.firstRow) && Number.isInteger(range?.lastRow);
  if (hasRange && (range.firstRow<1 || range.lastRow>MAX_ROWS || range.lastRow<range.firstRow))
    throw new Error('Choose a valid worksheet range.');
  const inputRows=hasRange ? hidden.count(range.firstRow-1,range.lastRow-1) : 0;
  if (hasRange ? !matchesVisibleRows(hidden,range.firstRow,range.lastRow,range.visibleRows) : range?.visibleRows!==undefined)
    throw new Error('The visible worksheet rows have changed. Run the analysis again.');
  let position = placement, fellBack = false, shown = 0, input = selection;
  if (!selection.length && (position === 'BeforeSelection' || position === 'AfterSelection' || position === 'ReplaceSelection')) { position = 'LastColumn'; fellBack = true; }
  const virtual = store.cols.map((source,c) => ({source, hidden:axes.columns.hidden(c), edits: new Map()}));
  const column = c => { while (virtual.length <= c) virtual.push({source: null, hidden:axes.columns.hidden(virtual.length), edits: new Map()}); return virtual[c]; };
  // Merged areas and array, spill or data-table results can extend beyond the last
  // populated column. Mark each covered column once, even where wide spans overlap.
  // Inserting a result then moves this flag together with the column it describes.
  const mark = (regions, flag) => {
    if (!regions?.length) return;
    const changes = new Int32Array(MAX_COLS + 1);
    for (const region of regions) {
      changes[region.firstColumn]++;
      changes[region.lastColumn + 1]--;
    }
    for (let c = 0, depth = 0; c < MAX_COLS; c++) if ((depth += changes[c]) > 0) column(c)[flag] = true;
  };
  mark(store.mergedRegions, 'merged');
  const results = store.calculationRegions ?? store.formulaRegions;
  mark(results, 'results');
  // Insertion immediately before a covered column cuts through its owner
  // only when the same rectangle also contains the preceding column.
  // Track the cut alongside the destination through all planned frames.
  // The native insertion preflight already checks regions recorded in the
  // package. Also check the live footprint, which only the grid knows.
  mark(store.calculationRegions?.filter(a => a.firstColumn < a.lastColumn).map(a => ({
    firstColumn: a.firstColumn + 1, lastColumn: a.lastColumn
  })), 'insideResult');
  const movedCol = c => column(c).edits;
  const at = (c, r) => column(c).edits.get(r) ?? {text: column(c).source?.get(r) ?? ''};
  const rowsOf = c => {
    const rows = new Set(); column(c).source?.forEach(r => rows.add(r));
    for (const r of column(c).edits.keys()) rows.add(r);
    return [...rows].filter(r => !hidden.hidden(r) && at(c, r).text !== '').sort((a,b) => a-b);
  };
  const usedEnd = () => {
    let end = 0;
    virtual.forEach((col,c) => { if (col.merged || col.results || col.source?.count || col.source?.formula.size || col.source?.extra.size || col.source?.rMetadata || col.source?.displayWidth || [...col.edits.values()].some(v => v.text !== '')) end = c+1; });
    return end;
  };
  frames.forEach((frame, index) => {
    const count = Number(frame.columns) || 0;
    if (count <= 0) return;   // an empty frame writes nothing, as on Windows
    const lengths = Array.isArray(frame.lengths) ? frame.lengths : Array.from({length: count}, () => Math.max(0, (Number(frame.rows) || 1) - 1));
    const missing = typeof frame.missingIndicator === 'string' ? frame.missingIndicator : '*';
    const cell = new Map(); for (const c of frame.cells ?? []) cell.set(`${c.col},${c.row}`, {text: String(c.text ?? ''), kind: typeof c.kind === 'string' ? c.kind : undefined});   // no kind: the store derives it from the text
    const titled = Array.from({length: count}, (_, v) => cell.has(`${v},0`)).some(Boolean);
    // Windows selects a written frame and chains the next one after it, unless that frame's own
    // step replaces the selection (never the position the user chose for the first frame).
    const here = index === 0 ? position : frame.placement === 'ReplaceSelection' ? 'ReplaceSelection' : 'AfterSelection';
    // The results from the first new column on, and the results that take the place of columns selected apart.
    let first, shift = false, replaced = [];
    switch (here) {
      case 'FirstColumn': first = 0; shift = true; break;
      case 'BeforeSelection': first = Math.min(...selection); shift = true; break;
      case 'AfterSelection': first = Math.max(...selection) + 1; shift = true; break;
      case 'ReplaceSelection':
        // Replace only selected columns, in selection order. Insert extras after the
        // entire selection, even when it is one continuous block (Windows 5.4.20).
        replaced = selection.slice(0, count);
        first = Math.max(...selection) + 1; shift = count > replaced.length;
        break;
      default: first = usedEnd();
    }
    const end = usedEnd(), added = count - replaced.length;
    const hiddenDestination=Array.from({length:added},(_,i)=>first+i).some(c=>column(c).hidden);
    if (hiddenDestination) shift=true;
    else if (shift && first >= end && !options.backed) shift = false;   // nothing to the right to move
    if ((shift ? Math.max(end + added, first + added) : Math.max(end, first + added)) > MAX_COLS) throw new Error('No room to write output data on the sheet.');
    const columns = [...replaced, ...Array.from({length: added}, (_, i) => first + i)];
    if (here === 'ReplaceSelection') {
      // Refuse before even planning a clear. Checking all selected result columns
      // also guards the insertion boundary after the last one when there are extras.
      for (const c of replaced) {
        const target = column(c);
        if (target.merged) throw new Error('The selected columns contain merged cells. Write the results elsewhere.');
        if (target.results) throw new Error('Formula cells are read-only. Edit their formulas in Excel.');
        if ([...target.source?.formula.keys() ?? []].some(r=>!hidden.hidden(r))) throw new Error('The selected columns hold formulas. Write the results elsewhere.');
      }
      for (const c of replaced) for (const r of rowsOf(c)) movedCol(c).set(r, BLANK);
    }
    if (shift) {
      if (added && column(first).insideResult)
        throw new Error('Inserting the results here would split a formula array. Write the results in a new worksheet.');
      inserts.push({col: first, count: added});
      column(first);
      virtual.splice(first, 0, ...Array.from({length: added}, () => ({source: null, edits: new Map()})));
      cols = Math.min(MAX_COLS, Math.max(cols + added, end + added));
      for (const previous of written) if (previous.x >= first) previous.x += added;
      input = input.map(c => c >= first ? c + added : c);
    }
    // Values go beside the analysis rows when the output has one value per input row, otherwise from
    // the first data row. A frame without titles (a rotated block) starts in the title row, as on Windows.
    const length = Math.max(0, ...lengths);
    const top = !titled ? 0 : !options.startAtTop && inputRows > 0 && inputRows === length && range.firstRow >= (header ? 2 : 1)
      ? range.firstRow - 1 : header ? 1 : 0;
    const bottom=hidden.end(top,length);
    if (bottom>=MAX_ROWS) throw new Error('This exceeds the Excel worksheet dimensions.');
    const targets=physicalRows(hidden,top+1,bottom+1);
    const showTitle=header && titled && !hidden.hidden(0);
    for (let v = 0; v < count; v++) {
      const c = columns[v], title = cell.get(`${v},0`);
      if (showTitle && title) { movedCol(c).set(0, {text: title.text, kind: 'text'}); }
      for (let r = 0; r < (lengths[v] ?? 0); r++) {
        const got = cell.get(`${v},${r + 1}`), text = got ? got.text : missing, kind = got ? got.kind : 'text';   // the missing indicator is text
        movedCol(c).set(targets ? targets[r]-1 : top + r, {text, kind});
      }
    }
    const y = showTitle ? 0 : hidden.next(top);
    rows = Math.max(rows, bottom + 1); cols = Math.max(cols, ...columns.map(c => c + 1));
    // Each run of neighbouring columns is one block.
    columns.forEach((c, v) => {
      if (v && c === columns[v - 1] + 1) written.at(-1).width++;
      else written.push({x: c, y, width: 1, height: Math.max(1, bottom + 1 - y)});
    });
    shown ||= written.length;
    selection = columns;
  });
  const total = written.reduce((n, w) => n + w.width, 0);
  const message = total === 0 ? 'No columns were written: the analysis produced no data' : `Wrote ${total} column${total === 1 ? '' : 's'} ${fellBack ? LABELS.LastColumn + ' (no columns were selected)' : LABELS[placement]}`;
  virtual.forEach((col,c) => { for (const [r, cell] of col.edits) edits.push([c,r,cell.text,cell.kind]); });
  return {edits, rows, cols, written, shown: written.slice(0, shown), input, inserts, message};
}
