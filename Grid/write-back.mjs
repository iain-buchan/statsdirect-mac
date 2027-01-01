import {MAX_ROWS, MAX_COLS} from './store.mjs';
import {hiddenAxes, matchesVisibleRows, physicalRows} from './analysis-visibility.mjs';
// Plan against column identities. Inserting a column moves its data and metadata together;
// only analysis output and explicit replacements become cell edits.
export const PLACEMENTS = ['FirstColumn', 'BeforeSelection', 'ReplaceSelection', 'AfterSelection', 'LastColumn'];
const LABELS = {FirstColumn: 'as the first columns', BeforeSelection: 'before the selected columns', ReplaceSelection: 'in place of the selected columns', AfterSelection: 'after the selected columns', LastColumn: 'after the last used column'};
const BLANK = {text: '', kind: 'blank'};
// The result of a search of worksheet cells goes back where it was read, as on Windows (frmSpreadsheetGear.cs ReplaceSearchedCells). Only the
// cells that matched change or, where those are deleted, the ones below them in what was searched, which move up. The rest of the columns,
// headings, hidden rows and the other formulas stay. A formula that matched, or whose cell takes a value from below, goes.
function planSearched(store, frame, selection, hidden) {
  const {deletes, deletesRows, columns} = frame.searched, edits = [], taking = new Set(), values = new Map();
  // Each column would lose the cells of rows that were not selected in it.
  if (deletesRows && columns.some(({firstRow, lastRow}) => firstRow !== columns[0].firstRow || lastRow !== columns[0].lastRow))
    throw new Error('Rows can only be deleted if the same rows are selected in every column. Select the columns again.');
  // Moving the survivors up twice over the same cells can lose or duplicate them, depending on selection order.
  if (deletes && !deletesRows) {
    const moving = columns.filter(c => c.matched.length).sort((a, b) => a.column - b.column || a.firstRow - b.firstRow);
    if (moving.some((c, i) => i && c.column === moving[i-1].column && c.firstRow <= moving[i-1].lastRow))
      throw new Error('The ranges to delete cells from overlap. Select each cell only once.');
  }
  for (const c of frame.cells ?? []) if (c.row > 0) values.set(c.col + ',' + (c.row - 1), c);
  const missing = typeof frame.missingIndicator === 'string' ? frame.missingIndicator : '*';
  const merged = (c, r) => store.mergedRegions?.some(m => c >= m.firstColumn && c <= m.lastColumn && r >= m.firstRow && r <= m.lastRow);
  // Replacing a dynamic anchor also clears its spill, even outside the selection. Only an array of one can be replaced here.
  const spills = new Set((store.calculationRegions ?? store.formulaRegions).filter(a => a.lastRow > a.firstRow || a.lastColumn > a.firstColumn)
    .map(a => a.firstColumn + ',' + a.firstRow));
  const change = (c, r, text, kind, number) => {
    if (hidden.hidden(r)) throw new Error('The visible worksheet rows have changed. Run the analysis again.');
    if (merged(c, r)) throw new Error('The results would replace part of a merged cell. Choose other cells or unmerge the cells first.');
    if (store.formulaResult(c, r) && (!store.dynamicAnchor(c, r) || spills.has(c + ',' + r)))
      throw new Error('Cells of an array formula cannot be changed one by one. Choose other cells.');
    if (store.formula(c, r)) taking.add(c + ',' + r);
    edits.push(text === '' ? [c, r, '', 'blank'] : [c, r, text, kind, number]);
  };
  const read = columns.map(({column: c, firstRow, rows, count}) => {
    if (!selection.includes(c)) throw new Error('The searched columns are not the selected ones. Run the analysis again.');
    return Array.from({length: count}, (_, i) => rows ? rows[i] : firstRow + i);
  });
  // Without the rows that `leaves` names, the cells of a column move up over the places of `rows`.
  const close = (c, rows, leaves) => {
    let next = 0;
    rows.forEach((r, i) => {
      if (leaves(r)) return;
      if (next !== i) {
        // A formula that moves can refer to cells that move with it or to others that stay: its number alone would replace it.
        if (store.formula(c, r)) throw new Error('Cells with formulas would have to move up, and this command can not move them. ' +
          'Select columns without formulas below the cells to delete, or replace the values with "" instead of deleting them.');
        change(c, rows[next], store.get(c, r), store.kind(c, r), store.serialAt(c, r));
      }
      next++;
    });
    for (; next < rows.length; next++) change(c, rows[next], '', 'blank');
  };
  const found = columns.map(({matched}, v) => new Set(matched.map(i => read[v][i])));
  let matches = found.reduce((sum, rows) => sum + rows.size, 0);
  if (deletesRows && matches) {
    // Each worksheet row with a match goes out of every column, down to the last row that was read in any of them.
    const gone = new Set(found.flatMap(rows => [...rows])), rows = [];
    const last = read.reduce((end, own) => Math.max(end, own.at(-1) ?? -1), -1);
    for (let r = read.reduce((first, own) => Math.min(first, own[0] ?? Infinity), Infinity); r <= last; r++) if (!hidden.hidden(r)) rows.push(r);
    for (const c of new Set(columns.map(({column}) => column))) close(c, rows, r => gone.has(r));
    matches = gone.size;
  } else columns.forEach(({column: c, matched}, v) => {
    if (deletes) return close(c, read[v], r => found[v].has(r));
    for (const i of matched) {
      const value = values.get(v + ',' + i), text = value ? String(value.text ?? '') : missing;
      change(c, read[v][i], ...store.valueFor(c, read[v][i], text, value ? value.kind : 'text'));
    }
  });
  const cells = matches.toLocaleString('en') + (deletesRows ? ' row' : ' cell') + (matches === 1 ? '' : 's');
  return {edits, taking, rows: store.rows, cols: store.columns.length, written: [], shown: [], input: selection, inserts: [],
    message: !matches ? 'No cells matched' : deletes ? 'Deleted ' + cells + ' and moved up the ones below in the selection' : 'Changed ' + cells};
}
// Plans the edits for `frames` (engine output frames: {columns, cells:[{col,row,text,kind}], lengths, missingIndicator, placement})
// in `store` at `placement`, relative to the analysis input `range` ({firstRow, lastRow, columns}).
// Returns {edits:[[col,row,text,kind]], rows, cols, written:[{x,y,width,height}], shown, message}; the caller applies the edits as
// one undo step and selects `shown`, the blocks of the first frame written. `input` is where the columns of `range` are afterwards.
// `taking` names the cells whose formulas may go, "column,row" each: those of a search, in place of what was searched.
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
  if (placement === 'ReplaceSelection' && selection.length && frames.length === 1 && frames[0].searched) return planSearched(store, frames[0], selection, hidden);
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
    // `byRows`: one value for each row that the engine took, which are fewer when the selection goes on below the data.
    const length = Math.max(0, ...lengths);
    // A last selection of labels can be shorter than the input. Padding after its last row is all missing.
    const beside = titled && !options.startAtTop && inputRows > 0 && range.firstRow >= (header ? 2 : 1);
    const fits = length === inputRows || frame.byRows === true && (length < inputRows || !(frame.cells ?? []).some(c => c.row > inputRows));
    const top = !titled ? 0 : beside && fits && length > 0 ? range.firstRow - 1 : header ? 1 : 0;
    // A longer category key and its counts stay together at the top. Only the codes belong beside the selected observations.
    const codeTop = beside && frame.categoryKey === true && lengths[0] <= inputRows ? range.firstRow - 1 : top;
    const endRow = hidden.end(top, length), codeEnd = codeTop === top ? endRow : hidden.end(codeTop, lengths[0]);
    const bottom = Math.max(endRow, codeEnd);
    if (bottom>=MAX_ROWS) throw new Error('This exceeds the Excel worksheet dimensions.');
    const targets = physicalRows(hidden, top + 1, endRow + 1);
    const codeTargets = codeTop === top ? targets : physicalRows(hidden, codeTop + 1, codeEnd + 1);
    const showTitle=header && titled && !hidden.hidden(0);
    for (let v = 0; v < count; v++) {
      const c = columns[v], title = cell.get(`${v},0`);
      const positions = v === 0 ? codeTargets : targets, start = v === 0 ? codeTop : top;
      if (showTitle && title) { movedCol(c).set(0, {text: title.text, kind: 'text'}); }
      for (let r = 0; r < (lengths[v] ?? 0); r++) {
        const got = cell.get(`${v},${r + 1}`), text = got ? got.text : missing, kind = got ? got.kind : 'text';   // the missing indicator is text
        movedCol(c).set(positions ? positions[r]-1 : start + r, {text, kind});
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
