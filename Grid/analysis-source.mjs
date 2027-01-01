// What an analysis form learns about a worksheet, and how it reads columns from it.
//
// A form used to receive every cell of the sheet as JSON. It now receives metadata (column
// titles, the extent of each column, the selection) and asks for the chosen columns when the
// user submits a step, so a sheet of Excel's full size costs the form nothing until then.
import { MAX_COLS, MAX_ROWS, columnName } from './store.mjs';
import { hiddenAxes, physicalRows, unavailableRow } from './analysis-visibility.mjs';
import { worksheetSelection } from './operation-data.mjs';

// Inline small tables for instant forms. Larger selections are read by the entry form
// through the same column bridge as worksheet inputs, without a cell-count limit.
const INLINE_SCREEN_CELLS = 65536;

// Last 1-based row of a column that holds a value, or a formula or an array, spill or data-table result whose value
// cannot be used (0 for an empty column), so that a whole column takes in such a trailing cell, as the R import does,
// and the analysis refuses it rather than leaving it out. So is a cell that an array formula wants and has no room to fill.
// A trailing result saved as empty text is a blank cell, which a whole column does not reach for.
export function columnEnd(store, c, axes = hiddenAxes(store)) {
  if (axes.columns.hidden(c)) return 0;
  let end = store.columnUsedRows(c);
  if (axes.rows.any) {
    if (end && axes.rows.hidden(end - 1)) {
      end = 0;
      const chunks = store.cols[c].chunks;
      outer: for (const index of [...chunks.keys()].sort((a,b)=>b-a)) {
        const {kind} = chunks.get(index), base = index * kind.length;
        for (let r = axes.rows.previous(base + kind.length - 1); r >= base; r = axes.rows.previous(r - 1))
          if (kind[r-base]) { end = r + 1; break outer; }
      }
    }
    return Math.max(end, unavailableRow(store,c,axes.rows,end,MAX_ROWS-1,true,end-1) + 1);
  }
  const col = store.cols[c];
  if (col) for (const r of col.formula.keys()) if (r + 1 > end && store.formulaUnavailable(c, r)) end = r + 1;
  // Rows from end on hold no value, so only the last of them that cannot be used matters.
  const spans = store.filledSpans(c);   // sorted by row
  for (let i = spans.length - 1; i >= 0 && spans[i].lastRow + 1 > end; i--) {
    const r = store.unavailableResultRow(c, Math.max(end, spans[i].firstRow), spans[i].lastRow, true);
    if (r >= 0) { end = r + 1; break; }
  }
  return Math.max(end, store.doubtfulRow(c, end, MAX_ROWS-1, true, true) + 1);
}

// A column without a title goes by its letter in an analysis and in its report, as on Windows (IGetCells.GetColumnTitle).
function analysisTitle(store, c, axes) {
  if (axes.columns.hidden(c)) return '';
  if (store.headerRow && axes.rows.hidden(0)) return columnName(c);
  return store.excelRows && !(store.headerRow && store.get(c, 0)) ? columnName(c) : store.columnTitle(c,axes);
}

// One cell by itself is where the cursor stands, not data: Windows asks for the data then (IGrid.HasSelection, GetSelection), also
// after it has asked once.
const oneCell = range => range?.width === 1 && range.height === 1;

export function analysisMetadata(workbook, sheetIndex, selection, forRangePicker = false) {
  const sheet = workbook.sheets[sheetIndex], store = sheet.store;
  const axes = hiddenAxes(store), shown = c => !axes.columns.hidden(c);
  const firstRow = store.headerRow ? 2 : 1;
  const {areas, rowCount, selectionConflict, revision} = selection;
  const incompatible = selectionConflict || (rowCount && !selection.range && !selection.columns?.length);
  const slices = !incompatible && areas?.length > 1 ? worksheetSlices(areas, store.columns.length).filter(s => shown(s.column)) : undefined;
  // Nothing is taken from one cell by itself, neither its column nor its one row.
  const cursorOnly = !incompatible && !slices && !rowCount && !selection.columns?.length && oneCell(selection.range);
  const chosen = incompatible || slices || cursorOnly ? {selection: []} : worksheetSelection(selection.columns ?? [], selection.range);
  const requested = chosen.selection.length || slices;
  chosen.selection = chosen.selection.filter(shown);
  const none = requested && !(slices?.length || chosen.selection.length);
  const columnEnds = store.columns.map((_, c) => columnEnd(store, c, axes));
  // Where StatsDirect calculates, a column that holds formulas, and any column beside array formulas, may end elsewhere without an edit to it: with
  // the results that are on their way, with those that the user takes from hold, and whenever something changes that the formulas read. The read
  // that goes down to these ends looks at them again (columnValues).
  const arrays = store.localCalculation && [...store.formulaRegions, ...store.calculationRegions ?? []].some(a => a.arrayKind === 'dynamic');
  const calculated = columnEnds.flatMap((_, c) => shown(c) && store.localCalculation && (arrays || store.cols[c]?.formula.size) ? [c] : []);
  const used = store.usedColumns().filter(c=>shown(c) && columnEnds[c]>0);
  // The workbook and sheet names, the sheet index and whether row 1 holds the titles travel with
  // every worksheet answer (operation-data.mjs worksheetInputFrom), so the run record kept with a
  // result can point at the columns it read.
  const source = {
    name: workbook.name + ' / ' + sheet.name,
    workbook: workbook.name,
    sheet: sheetIndex,
    sheetName: sheet.name,
    hasTitle: !!store.headerRow && !axes.rows.hidden(0),
    ...(store.hiddenSpans?.length ? {hiddenSpans:store.hiddenSpans, visibilityRevision:revision??readRevision(workbook,sheet)} : {}),
    columns: store.columns.map((_, c) => analysisTitle(store, c, axes)),
    firstRow,
    // A whole column may end with a formula cell that holds no value, which the analysis then refuses by name.
    rows: Math.max(firstRow, columnEnds.reduce((a, b) => Math.max(a, b), 0), chosen.range?.last ?? 0),
    formulasStale: store.formulasStale,
    columnEnds,
    ...(calculated.length ? {calculated} : {}),
    ...(forRangePicker ? {pickedRevision: revision} : {}),
    ...(cursorOnly ? {cursorOnly} : {}),
    width: used.length ? used[used.length - 1] + 1 : 0,
    ...(incompatible ? {selectionError: 'Select worksheet cells or columns for this analysis. Use one kind of selection.'} : {}),
    ...(none ? {selectionError: 'Select visible worksheet columns for this analysis.'} : {}),
    ...(slices?.length ? {
      slices: slices.map(slice => describeSlice(store, slice, axes)), revision, areas: areas.map(areaName)
    } : {}),
    lazy: true,
    ...chosen
  };
  // Only small highlighted rectangles travel with the metadata of every analysis form.
  if (!forRangePicker && chosen.range && chosen.selection.length) {
    const rows = axes.rows.count(chosen.range.first - 1, chosen.range.last - 1);
    if (rows * chosen.selection.length > INLINE_SCREEN_CELLS) source.screenDeferred = true;
    else {
      try {
        const data = columnValues(workbook, sheetIndex, {columns: chosen.selection, first: chosen.range.first, last: chosen.range.last});
        checkColumnData(data);
        source.screen = Array.from({length: rows}, (_, r) => data.columns.map(c => c.serials?.[r] ?? c.values[r]));
      } catch (e) { source.screenError = e.message; }
    }
  }
  return source;
}

// Stop a blank answer in the worksheet before moving on to another variable.
// The ends already include held results. For a shorter rectangle, inspect only
// populated chunks and leave the ordinary formula checks to the column reader.
export function emptyPickedColumn(store, source, minimum = 1) {
  if (source.selectionError || source.cursorOnly || source.slices || source.range?.last < source.firstRow) return;
  const first = Math.max(source.firstRow, source.range?.first ?? 1) - 1;
  const last = (source.range?.last ?? MAX_ROWS) - 1;
  if (store.arraysAwaited(source.selection,first,last)) throw new Error(store.whyAwaited);
  const {rows} = hiddenAxes(store);
  function empty(c) {
    const end = source.columnEnds[c] - 1;
    if (end < first) return true;
    if (end <= last) return false;
    for (const [index, {kind}] of store.cols[c]?.chunks ?? []) {
      const base = index * kind.length;
      if (base > last || base + kind.length <= first) continue;
      for (const [a,b] of rows.visible(Math.max(first,base),Math.min(last,base+kind.length-1)))
        if (kind.subarray(a-base,b-base+1).some(Boolean)) return false;
    }
    return unavailableRow(store,c,rows,first,last) < 0;
  }
  // The analysis can leave out blank columns when enough others have data.
  // Pass the original selection through so the engine retains its row checks.
  let blank, filled = 0;
  for (const c of source.selection) {
    if (empty(c)) blank ??= c;
    else if (++filled >= minimum) return;
  }
  return blank;
}

// One rectangle can contribute several variables. Repeat columns and overlaps have
// independent identities by position in this ordered list.
// An area of cells as a worksheet address: A1, or A1:B12.
export function areaName({x, y, width, height}) {
  const first = columnName(x) + (y + 1);
  return width === 1 && height === 1 ? first : `${first}:${columnName(x + width - 1)}${y + height}`;
}
export function worksheetSlices(areas, width) {
  const slices = [];
  for (const {x, y, width: columns, height: rows} of areas) {
    if (![x, y, columns, rows].every(Number.isInteger) || x < 0 || y < 0 || columns < 1 || rows < 1 ||
        x + columns > width || y + rows > MAX_ROWS || slices.length + columns > MAX_COLS)
      throw new Error('Choose valid worksheet ranges.');
    for (let column = x; column < x + columns; column++)
      slices.push({column, firstRow: y + 1, lastRow: y + rows});
  }
  return slices;
}

const missingTitle = /^(?:\*|\.|NA|N\/A|NaN|MISSING|NULL)$/i;
const numericText = /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:e[+-]?\d+)?$/i;
const dateText = /^(?:\d{1,4}[-/.]\d{1,2}(?:[-/.]\d{1,4})?(?:[ T].*)?|(?=.*\d)(?=.*\b(?:Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|Jun(?:e)?|Jul(?:y)?|Aug(?:ust)?|Sep(?:tember)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?)\b)[\w\s,./-]+)$/i;

function titleText(store, column, row) {
  if (row < 0 || store.kind(column, row) !== 'text' || store.formula(column, row) || store.formulaUnavailable(column, row)) return;
  const text = store.get(column, row).trim();
  if (text && !missingTitle.test(text) && !numericText.test(text) && !dateText.test(text)) return text;
}

function describeSlice(store, {column, firstRow, lastRow}, axes) {
  if (axes.columns.hidden(column)) throw new Error('Select a visible worksheet column.');
  const start = firstRow - 1, rows = axes.rows;
  const visibleCount = rows.count(start,lastRow-1);
  const first = visibleCount > 1 && !rows.hidden(start) ? titleText(store, column, start) : undefined;
  let nearby;
  for (let row = start - 1; row >= Math.max(0, start - 2); row--) {
    if (rows.hidden(row)) continue;
    const label = titleText(store, column, row);
    if (label) { nearby = {label, row: row + 1}; break; }
  }
  const sheet = store.headerRow && !rows.hidden(0) ? store.get(column, 0).trim() : '';
  const next = first && store.get(column, rows.next(start + 1)).trim();
  const visible = visibleCount === lastRow-firstRow+1 ? {} :
    {visibleCount, firstVisible:rows.next(start)+1, afterHeading:rows.next(start+1)+1};
  return {column, firstRow, lastRow, first, nearby, sheet, numericBelow: !!next && numericText.test(next), ...visible};
}

// Called on Use selection. Only the addresses and candidate headings leave the worksheet.
// The values are read together on Run, with the original worksheet and revision checked for every range.
export function pickedGroupRanges(workbook, sheetIndex, selection) {
  const sheet = workbook.sheets[sheetIndex], store = sheet.store;
  if (selection.selectionConflict || selection.rowCount) throw new Error('Select cells or column headings for this input.');
  const areas = selection.areas ?? (selection.range ? [selection.range] : []);
  if (areas.length === 1 && !selection.columns?.length && oneCell(areas[0])) throw new Error('This selection is a single cell. Select the data rows.');
  const axes=hiddenAxes(store);
  const ranges = (areas.length ? worksheetSlices(areas, store.columns.length) :
    selection.columns.map(column=>({column, firstRow:1, lastRow:columnEnd(store,column,axes)})))
    .filter(s=>!axes.columns.hidden(s.column));
  if (!areas.length && ranges.some(s=>store.arraysAwaited([s.column],s.lastRow))) throw new Error(store.whyAwaited);
  if (!ranges.length || ranges.some(r=>r.lastRow < r.firstRow)) throw new Error('Select a range containing data.');
  return ranges.map(r=>({...describeSlice(store,r,axes), sheetIndex, sheetName:sheet.name, revision:selection.revision}));
}

function readGroupedRanges(workbook, request) {
  const ranges = request.groupRanges;
  if (!Array.isArray(ranges) || !ranges.length || ranges.length > MAX_COLS) throw new Error('Choose the worksheet ranges for this analysis.');
  let errors=0, uncached=0, refusal='';
  const columns = ranges.map(r=>{
    if (!Number.isInteger(r.sheetIndex) || typeof r.sheetName !== 'string') throw new Error('Choose a valid worksheet for each range.');
    const result = readSlices(workbook,r.sheetIndex,{sheet:r.sheetIndex,sheetName:r.sheetName,revision:r.revision,slices:[r]});
    errors+=result.errors; uncached+=result.uncached; refusal||=result.refusal??'';
    const column=result.columns[0], store=workbook.sheets[r.sheetIndex].store;
    const choices=describeSlice(store,r,hiddenAxes(store));
    // A rejected choice can be restored without recording unused labels from outside the range.
    const origin={...column.origin, role:r.role, heading:r.heading, sheetIndex:r.sheetIndex,
      sheetName:r.sheetName, revision:r.revision, first:choices.first, numericBelow:choices.numericBelow};
    if (choices.visibleCount !== undefined)
      Object.assign(origin,{visibleCount:choices.visibleCount,firstVisible:choices.firstVisible,afterHeading:choices.afterHeading});
    if (r.heading==='sheet'||r.firstRow===1) origin.sheet=choices.sheet;
    if (r.heading==='nearby') origin.nearby=choices.nearby;
    return {...column,origin};
  });
  const ids=columns.filter(c=>c.origin.role==='id');
  if (ids.length===1) {
    for (const c of columns) {
      if (c.origin.role==='data'||c.origin.role==='outcome') alignBlankTitle(c,ids[0]);
    }
  }
  return {columns,errors,uncached,...(refusal ? {refusal} : {})};
}

// A leading missing measurement is a title only when the reference proves its physical row.
function alignBlankTitle(column, reference) {
  const r=column.origin, ref=reference.origin;
  if (!r.hasTitle && (!r.visibleRows || r.visibleRows[0]===r.firstRow) && r.sheetIndex===ref.sheetIndex && r.firstRow===ref.firstRow+(ref.hasTitle?1:0)-1 &&
      r.lastRow===ref.lastRow && column.values.length===reference.values.length+1 &&
      (column.values[0]===''||column.values[0]==null||column.values[0]==='*')) {
    column.values=column.values.slice(1);
    if (column.serials) column.serials=column.serials.slice(1);
    if (column.textRows) column.textRows=column.textRows.filter(row=>row).map(row=>row-1);
    if (r.visibleRows) r.visibleRows=r.visibleRows.slice(1);
    r.hasTitle=true;
  }
}

export function requireWorksheetRevision(workbook, store, revision) {
  if (!revision || revision.workbook !== workbook.contentRevision || revision.sheet !== store.version || revision.headerRow !== !!store.headerRow)
    throw new Error('The worksheet has changed. Refresh worksheet before continuing.');
}

function readSlices(workbook, sheetIndex, request) {
  const store = requestedSheet(workbook, sheetIndex, request).store;
  const {revision, slices} = request;
  requireWorksheetRevision(workbook, store, revision);
  if (!slices.length || slices.length > MAX_COLS)
    throw new Error('Choose at least one worksheet range.');
  let errors = 0, uncached = 0, refusal = '';
  const axes=hiddenAxes(store);
  const columns = slices.map(slice => {
    const {column, firstRow, lastRow, heading} = slice;
    if (![column, firstRow, lastRow].every(Number.isInteger) || column < 0 || column >= store.columns.length ||
        firstRow < 1 || lastRow < firstRow || lastRow > MAX_ROWS)
      throw new Error('Enter valid first and last rows for each worksheet range.');
    const choices = describeSlice(store, slice, axes);
    if (request.headingsOnly) return choices;
    const selectedSheetHeading = firstRow === 1 && heading === 'sheet' && !!choices.sheet;
    const hasTitle = selectedSheetHeading || heading === 'first';
    if (hasTitle && (firstRow === lastRow || (heading === 'first' && !choices.first)))
      throw new Error('Choose a text heading followed by data, or keep the first cell as data.');
    if (heading === 'nearby' && !choices.nearby) throw new Error('The nearby worksheet heading is no longer available.');
    const data = columnValues(workbook, sheetIndex, {...request, slices: undefined, columns: [column], first: firstRow + (hasTitle ? 1 : 0), last: lastRow}, axes);
    errors += data.errors;
    uncached += data.uncached;
    refusal ||= data.refusal ?? '';
    const title = heading === 'first' ? choices.first : heading === 'nearby' ? choices.nearby.label : analysisTitle(store, column, axes);
    const {values, serials, textRows, date1904} = data.columns[0];
    return {title, values, ...(serials ? {serials} : {}), ...(textRows ? {textRows} : {}), ...(date1904 ? {date1904} : {}), origin: {column, firstRow, lastRow, hasTitle, ...(data.visibleRows ? {visibleRows:data.visibleRows} : {})}};
  });
  if (request.alignPeerTitles && !request.headingsOnly) {
    const span = c => c.origin.firstRow+':'+c.origin.lastRow;
    const references = new Map(columns.filter(c=>c.origin.hasTitle).map(c=>[span(c),c]));
    for (const c of columns) {
      const reference = references.get(span(c)) ?? (c.origin.firstRow === request.matchedFirstRow - 1
        ? {origin: {...c.origin, firstRow: request.matchedFirstRow, hasTitle: false}, values: c.values.slice(1)} : undefined);
      if (reference) alignBlankTitle(c,reference);
    }
  }
  return {columns, errors, uncached, ...(refusal ? {refusal} : {})};
}

// Errors a form reports for a column read, in the words the forms have always used. Where StatsDirect calculates the worksheet,
// `refusal` names the first cell that cannot be used and says why (GridStore.whyUnusable).
export function checkColumnData(data) {
  if (data.refusal) throw new Error(data.refusal);
  if (data.errors > 0) throw new Error('The selection contains Excel errors. Correct them in Excel and reopen the workbook.');
  if (data.uncached > 0) throw new Error('Recalculate and save this workbook in Excel, then reopen it before analysing formula cells.');
}

// The chosen columns over 1-based rows first..last as text, each cell's kind beside it (blank,
// number, text, datetime, timespan, boolean or error, as the store derives it), with counts of
// Excel error cells and of formula cells whose saved result is missing or out of date.
// A column with dates or times also has `serials`: the number each of them holds, as Excel stores it, and null for the other
// cells. An analysis of numbers reads that number, as on Windows, and an analysis of groups the text (store.mjs label).
// A column with a number that may be shown otherwise than its text, 1.50 or 1.2000000000000002, has `textRows`: the places of the texts in it
// that read as a number, such as 01. An analysis of groups takes every other number as its cell shows it (HostParameters.cs, Named).
// `date1904` is there where the workbook counts its days from 1904: Date and Time Intervals needs it for the numbers.
// A request made from metadata names its sheet; the values come from that sheet, whichever
// sheet the grid is showing now, and a sheet that is gone or renamed is refused.
export function requestedSheet(workbook, sheetIndex, request) {
  const index = Number.isInteger(request?.sheet) ? request.sheet : sheetIndex;
  const sheet = workbook.sheets[index];
  if (!sheet || (typeof request?.sheetName === 'string' && sheet.name !== request.sheetName)) throw new Error('That worksheet is no longer available. Refresh the worksheet.');
  return sheet;
}
export function columnValues(workbook, sheetIndex, request, axes) {
  const earlier = request?.earlierRead;
  if (earlier) {
    try { requireReadSheet(workbook, workbook.sheets[earlier.sheetIndex], earlier); }
    catch { throw new Error('The worksheet changed after an earlier selection. Cancel and restart the analysis to use the updated data.'); }
  }
  if (request?.groupRanges) return readGroupedRanges(workbook,request);
  if (Array.isArray(request?.slices)) return readSlices(workbook, sheetIndex, request);
  const sheet = requestedSheet(workbook, sheetIndex, request), store = sheet.store;
  if (request.revision) requireWorksheetRevision(workbook, store, request.revision);
  const columns = request?.columns, first = request?.first, last = request?.last;
  // blankBeyond: a column beyond the sheet's width is read as blank cells rather than refused (the reader looking for a column that
  // moved along the sheet reads a band either side of its recorded place, which may run past the sheet)
  const width = store.columns.length, blankBeyond = !!request?.blankBeyond;
  if (!Array.isArray(columns) || !columns.length || !columns.every(c => Number.isInteger(c) && c >= 0 && (blankBeyond || c < width))) throw new Error('That column is no longer available. Refresh the worksheet.');
  if (new Set(columns).size !== columns.length) throw new Error('Choose each column once.');
  if (!Number.isInteger(first) || !Number.isInteger(last) || first < 1 || last < first || last > MAX_ROWS) throw new Error('Enter a valid first and last worksheet row.');
  axes ??= hiddenAxes(store);
  if (!blankBeyond && columns.some(c=>axes.columns.hidden(c))) throw new Error('A chosen column is hidden. Refresh worksheet and choose visible columns.');
  const visibleRows=physicalRows(axes.rows,first,last), count=visibleRows?.length ?? last-first+1;
  if (!count) throw new Error('Select at least one visible data row.');
  let errors = 0, uncached = 0, refusal = '';
  const out = columns.map(c => {
    const values = new Array(count), kinds = new Array(count);
    let serials, named = false, words = [];
    if (c >= width || axes.columns.hidden(c)) { values.fill(''); kinds.fill('blank'); return {title: '', values, kinds}; }
    for (let i = 0; i < count; i++) {
      const r = visibleRows ? visibleRows[i]-1 : first-1+i;
      const text = store.get(c, r), kind = store.kind(c, r);
      values[i] = text; kinds[i] = kind;
      const unavailable = store.formulaUnavailable(c, r);
      if (kind === 'datetime' || kind === 'timespan') {
        // The label may only show milliseconds. Use the value retained for saving
        // and calculation so a pair of distinct readings cannot become a tie here.
        const serial = unavailable ? NaN : store.serialAt(c, r);
        if (Number.isFinite(serial)) (serials ??= new Array(count).fill(null))[i] = serial;
        values[i] = store.label(c, r);
      } else if (kind === 'number') named ||= text.length > 16 || Number.isNaN(store.cols[c].numAt(r));
      else if (kind === 'text' && numericText.test(text.trim())) words.push(i);
      if (kind === 'error') errors++;
      if (unavailable) uncached++;
      if ((unavailable || kind === 'error') && !refusal) refusal = store.whyUnusable(c, r);
    }
    return {title: analysisTitle(store, c, axes), values, kinds, ...(serials ? {serials} : {}), ...(named ? {textRows: words} : {}), ...(store.date1904 ? {date1904: true} : {})};
  });
  for (const [c, end] of request.ends ?? []) {
    const awaited = store.arraysAwaited([c], end);
    if (!awaited && columnEnd(store, c, axes) === end) continue;
    uncached ||= 1;
    refusal ||= awaited ? store.whyAwaited : 'The worksheet has changed since its data were looked up. Press Refresh worksheet, then try again.';
  }
  // The revision and sheet the cells were read at go with them: write-back and the copy of the original columns check them,
  // so an edit made while the form was open is neither overwritten nor paired with results computed from the old value.
  return {name: workbook.name + ' / ' + sheet.name, columns: out, errors, uncached, ...(refusal ? {refusal} : {}), first, last, ...(visibleRows ? {visibleRows} : {}), revision: readRevision(workbook, sheet)};
}
// The revision of a read and the sheet it read, which a later write or copy relying on the read must find unchanged.
export function readRevision(workbook, sheet) {
  return {workbook: workbook.contentRevision, sheet: sheet.store.version, headerRow: !!sheet.store.headerRow,
    sheetIndex: workbook.sheets.indexOf(sheet), sheetName: sheet.name};
}
// A write or copy relying on a read must reach the very sheet read, whichever sheet the form's source shows now (Start
// another run refreshes it while a run is under way, and two unedited sheets have the same version), and find it unchanged.
export function requireReadSheet(workbook, sheet, revision) {
  const changed = () => new Error('The worksheet changed after the analysis read it.');
  if (!Number.isInteger(revision?.sheetIndex) || workbook.sheets[revision.sheetIndex] !== sheet || sheet.name !== revision.sheetName) throw changed();
  try { requireWorksheetRevision(workbook, sheet.store, revision); } catch { throw changed(); }
}

// Typed column records of the given columns for a snapshot (derived worksheets copy the
// source columns beside the engine's output).
export function snapshotColumns(workbook, sheetIndex, request) {
  const sheet = requestedSheet(workbook, sheetIndex, request), store = sheet.store;
  if (request?.revision) requireReadSheet(workbook, sheet, request.revision);
  const columns = request?.columns, rowOffset = request?.rowOffset ?? 0, header = !!request?.header;
  if (!Array.isArray(columns) || !columns.every(c => Number.isInteger(c) && c >= 0 && c < store.columns.length)) throw new Error('That column is no longer available.');
  const axes=hiddenAxes(store);
  if (!Number.isInteger(rowOffset) || rowOffset < 0 || rowOffset > MAX_ROWS ||
      (rowOffset && store.usedRows()+rowOffset>MAX_ROWS && columns.some(c=>columnEnd(store,c,axes)+rowOffset>MAX_ROWS)))
    throw new Error('The derived worksheet would exceed the Excel worksheet dimensions.');
  return store.columnRecords(columns, rowOffset, header);
}
