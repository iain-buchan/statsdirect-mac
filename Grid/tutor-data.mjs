import {identifierHeading,identifierWarning} from './tutor-privacy.mjs';
import {MAX_ROWS,columnName} from './store.mjs';
import {cellKind} from './workbook.mjs';
import {worksheetSelection} from './operation-data.mjs';
import {countsAsData,populatedBounds} from './worksheet-r.mjs';
import {doubtInView,hiddenAxes,unavailableRow} from './analysis-visibility.mjs';
import {arrayRooms,everyColumn} from './array-rooms.mjs';
import {hiddenRowNames,hiddenSubject} from './hidden-names.mjs';
import {columnEnd} from './analysis-source.mjs';
import {indexRuns} from './worksheet-selection-policy.mjs';
import {shownAsPercentage} from './number-format.mjs';

// A formula result that may be out of date or was never saved reads as empty text, so the used range alone can end above such
// a cell or leave out its column. The extent reaches it, so that a whole column and the overview's last data row include the
// cell, which a read then refuses rather than passes over (reliability audit A3).
function extent(store) {
  const unavailable=store.unavailableExtent(store.headerRow?1:0),used=store.usedColumns();
  const columns=unavailable.columns.length?[...new Set([...used,...unavailable.columns])].sort((a,b)=>a-b):used;
  return {lastRow:Math.max(store.headerRow?1:0,store.usedRows(),unavailable.rows),columns};
}
// The first visible row of column c, from row `from` to row `to`, that an array formula may still fill whose results are on their way or have
// been stopped (GridStore.arraysAwaited), or -1. Nothing says how far whole columns, whole rows or the worksheet reach then: with this
// cell among them, a read of all their data is refused, with the reason, and never ends above it as if the data did.
function awaitedRow(store,c,from,axes,to=MAX_ROWS-1) {
  from=Math.max(from,store.headerRow?1:0);
  return from<=to && store.arraysAwaited([c],from,to) ? doubtInView(store,c,axes.rows,from,to) : -1;
}
// An area as a worksheet address, for the assistant: A1:B2, A1, A:C or 2:5.
function areaName(area) {
  if (area.wholeColumns) return `${columnName(area.x)}:${columnName(area.x+area.width-1)}`;
  if (area.wholeRows) return Number.isInteger(area.y) ? `${area.y+1}:${area.y+area.height}` : `${area.count} whole rows`;
  const first = `${columnName(area.x)}${area.y+1}`;
  return area.width === 1 && area.height === 1 ? first : `${first}:${columnName(area.x+area.width-1)}${area.y+area.height}`;
}
// What the assistant is told when the selected areas cannot go in one read: which they are, to read each one. It is never
// told to have the user select one rectangle: a real ChatGPT passed that on to the user (the rule of 22 December 2026,
// Windows 5.4.15, WorksheetContext.LearningRead; the same words).
function separateAreas(names = []) {
  const listed = names.length ? ': ' + names.slice(0,8).join(', ') + (names.length > 8 ? `, and ${names.length-8} more` : '') : '';
  return `The selection has separate areas on different rows${listed}. Read each area in its own read, with its columns, firstRow and lastRow.`;
}
function selectionFor(store,selection={}) {
  if (selection.multipleAreas) {
    // Several separate areas on the same rows (two columns picked with Command, say) are read as they are selected: their
    // columns in the order selected, and nothing that lies between them (Windows 5.4.15).
    const areas = selection.areas ?? [], top = areas[0];
    const together = areas.length > 1 && areas.every(area => !area.wholeColumns && !area.wholeRows && area.y === top.y && area.height === top.height);
    if (together) {
      const columns = [...new Set(areas.flatMap(area => Array.from({length:area.width},(_,i)=>area.x+i)))];
      return {selection:columns, range:{first:top.y+1,last:top.y+top.height}};
    }
    return {multipleAreas:true, areaNames:areas.map(areaName)};
  }
  const cols=selection.columns??[],rows=selection.rows??[],range=selection.range;
  const selected=worksheetSelection(cols,range);
  if(rows.length){const ordered=[...rows].sort((a,b)=>a-b);if(ordered.at(-1)-ordered[0]+1!==ordered.length)return {...selected,noncontiguousRows:true,areaNames:indexRuns(ordered).map(([first,last])=>`${first+1}:${last+1}`)};selected.range={first:ordered[0]+1,last:ordered.at(-1)+1};}
  return selected;
}
// What Send gives an assistant that cannot read a workbook for itself (Claude, Microsoft Copilot, Google Gemini), as on
// Windows from 5.4.12 (frmSpreadsheetGear.SnapshotRead). A selected block, one area of more than one cell, is sent as it is,
// and refused with the reason when it cannot be sent. With no block selected (one cell, several separate areas or nothing)
// the worksheet in view is sent whole: every column that holds anything, from the first row that holds anything to the
// last. A worksheet that cannot be sent whole sends no cells, as a lone cell always did, and `notice` says why. Headings
// are not looked up until every check has passed.
export function copilotSelection(workbook, index, selection = {}, highlighted = '') {
  const sheet = workbook.sheets[index], cols = [...selection.columns ?? []].sort((a,b) => a-b);
  // Whole rows can number a million: only their ends and their count are read.
  const rows = selection.rows ?? [];
  let top = Infinity, bottom = -1;
  for (const row of rows) { if (row < top) top = row; if (row > bottom) bottom = row; }
  // The reason chooses the sentence the person sees (AIDataFailure).
  if (!sheet || sheet.hidden) return selection.multipleAreas || (!cols.length && !rows.length && !multiCell(selection.range))
    ? {empty:true} : {blocked:'rectangle'};
  const adjacent = list => list.every((v,i) => v === list[0]+i);
  // Whole columns run to the last used row and whole rows are their used columns, as on Windows. That block is kept
  // when it can be sent. When cells elsewhere on the worksheet would refuse it (A:B for a value in C2001, row 2 for a
  // value in AG11), the block is bounded by what it holds itself, as on Windows from 5.4.13
  // (frmSpreadsheetGear.CheckSnapshotBlock): whole columns end at the last row that holds anything in them, and whole
  // rows run from the first to the last column that holds anything in them. A cell far away inside the selection still
  // counts, and the limits below then refuse the block. Hidden rows and columns inside it are refused there too: the
  // bounds are read from every cell, hidden or not, so nothing hidden is left out unseen. A formula whose result is
  // missing counts as held (reliability audit A3). The block is bounded so also where array formulas may still fill
  // cells: every cell of it is checked, and one below the data of these columns is no reason to refuse them.
  let r = null;
  if (!selection.multipleAreas) {
    const inDoubt = arrayRooms(sheet.store).length > 0;
    if (cols.length && !rows.length && adjacent(cols)) {
      r = {x:cols[0],y:0,width:cols.length,height:extent(sheet.store).lastRow};
      if (r.width * r.height > 4000 || inDoubt) r.height = (populatedBounds(sheet.store, cols)?.last ?? 0) + 1;
    } else if (rows.length && !cols.length && bottom-top+1 === rows.length) {
      const used = extent(sheet.store).columns;
      if (used.length) {
        r = {x:used[0],y:top,width:used.at(-1)-used[0]+1,height:rows.length};
        const held = (r.width > 32 || r.width * r.height > 4000 || inDoubt) && r.height <= 4000 ? heldColumns(sheet.store, top, bottom) : null;
        if (held) r = {x:held.left,y:top,width:held.right-held.left+1,height:rows.length};
      }
    } else if (!cols.length && !rows.length && multiCell(selection.range)) r = selection.range;
  }
  if (!r) return wholeWorksheet(sheet, index, highlighted);
  return r !== selection.range && awaitedCell(sheet, index, cols.length ? cols : everyColumn(sheet.store, hiddenAxes(sheet)), r.y, cols.length ? undefined : bottom)
    || rows.length && (cellBefore(sheet, index, r) || cellBeyond(sheet, index, r)) || checkedBlock(sheet, index, r);
}
// Whole rows: the first empty cell of theirs to the left of the block that an array formula may still fill, or null. The data may begin there,
// so this cell is the block, and reading it says why nothing can be sent.
function cellBefore(sheet, index, {x, y, height}) {
  const axes = hiddenAxes(sheet);
  for (let c = 0; c < x; c++) {
    const r = axes.columns.hidden(c) ? -1 : doubtInView(sheet.store, c, axes.rows, y, y+height-1);
    if (r >= 0) return {columns:[c], firstRow:r+1, lastRow:r+1, sheetIndex:index};
  }
  return null;
}
// The same beyond the last column of the worksheet, where nothing stands but what an array formula has no room for.
function cellBeyond(sheet, index, {x, y, width, height}) {
  const axes = hiddenAxes(sheet), {store} = sheet;
  for (const c of x + width > store.columns.length ? everyColumn(store, axes, true).slice(store.columns.length) : []) {
    const r = doubtInView(store, c, axes.rows, y, y+height-1);
    if (r >= 0) return {columns:[c], firstRow:r+1, lastRow:r+1, sheetIndex:index};
  }
  return null;
}
// Whole columns, whole rows or the worksheet, whose extent is awaited (awaitedRow): one such cell is the block. Reading it says why
// nothing can be sent.
function awaitedCell(sheet, index, columns, first, last) {
  const axes = hiddenAxes(sheet);
  for (const c of columns) {
    const r = axes.columns.hidden(c) ? -1 : awaitedRow(sheet.store, c, first, axes, last);
    if (r >= 0) return {columns:[c], firstRow:r+1, lastRow:r+1, sheetIndex:index};
  }
  return null;
}
function checkedBlock(sheet, index, r) {
  const {x,y,width,height} = r;
  if (![x,y,width,height].every(Number.isSafeInteger) || x < 0 || y < 0 || width < 1 || height < 1 ||
      width > 32 || x+width > sheet.store.columns.length || y+height > sheet.store.rows ||
      (sheet.store.headerRow && y+height === 1)) return {blocked:'rectangle'};
  if (width * height > 4000) return {blocked:'cells'};
  for (const span of sheet.hiddenSpans ?? []) {
    if (span.columns) {
      if (sheet.store.inserts?.length || (span.first < x+width && span.last >= x)) return {blocked:'hidden'};
    } else if (span.first === 0 || (span.first < y+height && span.last >= y)) return {blocked:'hidden'};
  }
  return {columns:Array.from({length:width},(_,i)=>x+i), firstRow:y+1, lastRow:y+height, sheetIndex:index};
}
function multiCell(range) { return !!range && (range.width > 1 || range.height > 1); }
// The first and last columns that hold anything in rows top to bottom, or null.
function heldColumns(store, top, bottom) {
  let left = -1, right = -1;
  for (const c of everyColumn(store, hiddenAxes(store), true)) {
    const bounds = populatedBounds(store, [c], top);
    if (!bounds || bounds.first > bottom) continue;
    if (left < 0) left = c;
    right = c;
  }
  return left < 0 ? null : {left, right};
}
// A local summary never asks for worksheet-wide bounds. Even for a whole row or column,
// only the selected cells can set its extent. Other selections have no local data.
function localBlock(sheet, index, selection) {
  if (selection.multipleAreas) return null;
  const cols = [...selection.columns ?? []].sort((a,b) => a-b), rows = selection.rows ?? [];
  if (!cols.length && !rows.length && !multiCell(selection.range)) return null;
  if (!sheet || sheet.hidden) return {blocked:'rectangle'};
  const store = sheet.store;
  let r = selection.range;
  if (cols.length && !rows.length) {
    if (!cols.every((c,i) => c === cols[0]+i)) return null;
    if (cols.length > 32 || !Number.isSafeInteger(cols[0]) || cols[0] < 0 || cols.at(-1) >= store.columns.length)
      return {blocked:'rectangle'};
    // Whole columns start at row 1. Only the selected columns can set their last row. Include missing formula results.
    const height = (populatedBounds(store, cols)?.last ?? -1) + 1;
    r = {x:cols[0],y:0,width:cols.length,height};
  } else if (rows.length && !cols.length) {
    let top = Infinity, bottom = -1;
    for (const row of rows) { if (row < top) top = row; if (row > bottom) bottom = row; }
    if (bottom-top+1 !== rows.length) return null;
    if (top < 0 || bottom >= store.rows) return {blocked:'rectangle'};
    if (rows.length > 4000) return {blocked:'cells'};
    // Keep the rectangle between the outermost populated columns in these rows, including any blank columns inside.
    const holding = everyColumn(store, hiddenAxes(store), true).filter(c => countsAsData(store,c,top,bottom));
    const left = holding[0] ?? 0, right = holding.at(-1) ?? -1;
    r = {x:left,y:top,width:right-left+1,height:rows.length};
  } else if (cols.length || rows.length) return null;
  return rows.length && (cellBefore(sheet, index, r) || cellBeyond(sheet, index, r)) || checkedBlock(sheet, index, r);
}
// Only a real percentage format gives a fraction percentage units, and of one with several sections the one that shows
// this number, also after a calculation has changed it. The reader's own mark counts where the format is not known.
function percentage(store, column, row) {
  const format = store.numberFormatAt(column,row);
  if (format) return shownAsPercentage(Number(store.get(column,row)), format);
  return store.cols[column]?.extra.get(row)?.percent === true;
}

// Local Copilot summaries have no need for a whole-sheet fallback, worksheet names, headings, coverage, or R bindings.
export function localSummaryData(workbook, index, selection = {}) {
  const sheet = workbook.sheets[index], area = localBlock(sheet, index, selection);
  if (!area) return {empty:true};
  if (area.blocked) return area;
  const store = sheet.store, headings = store.headerRow && area.firstRow === 1;
  const firstRow = headings ? 2 : area.firstRow, lastRow = area.lastRow, rowCount = lastRow-firstRow+1;
  // Whole columns may reach further once the results that are awaited are in, and whole rows into more columns.
  let hasErrors = false, hasStaleFormulas = store.arraysAwaited(selection.rows?.length ? everyColumn(store, hiddenAxes(store)) : area.columns,
    firstRow-1, selection.columns?.length ? undefined : lastRow-1);
  const columns = area.columns.map(c => {
    let unit, text = false;
    const values = Array.from({length:rowCount}, (_,i) => {
      const row = firstRow-1+i, kind = cellKind(store,c,row);
      if (store.formulaUnavailable(c,row)) hasStaleFormulas = true;
      if (kind === 'blank') return null;
      if (kind === 'error') hasErrors = true;
      if (kind !== 'number' && kind !== 'datetime') { text = true; return null; }
      const current = kind === 'number' && percentage(store,c,row) ? 'percent' : kind;
      unit = unit && unit !== current ? 'mixed' : current;
      return store.get(c,row);
    });
    return {index:c,values,localKind:unit ?? 'number',...(text ? {rText:true} : {})};
  });
  return {firstRow,lastRow,rowCount,columns,headerRow:!!store.headerRow,complete:true,hasErrors,hasStaleFormulas,
    ...(headings ? {headingsOmitted:true} : {})};
}

// The worksheet in view, whole. `whole` marks the read; `notice` is 'large' or 'hidden' when no cells can go.
function wholeWorksheet(sheet, index, highlighted) {
  const store = sheet.store, columns = [], axes = hiddenAxes(sheet), awaited = awaitedCell(sheet, index, everyColumn(store, axes), 0);
  let first = Infinity, last = -1;
  if (awaited) return awaited;
  for (const c of everyColumn(store, axes, true)) {
    const bounds = populatedBounds(store, [c]);
    if (!bounds) continue;
    columns.push(c); first = Math.min(first, bounds.first); last = Math.max(last, bounds.last);
  }
  // Nothing on the worksheet, or only the column names in row 1: no cells go and nothing is said.
  if (!columns.length || (store.headerRow && last === 0)) return {empty:true};
  // More columns or more cells than can be sent. The columns counted are those that hold anything, so a little data in
  // two columns far apart is sent (Windows from 5.4.13); the rectangle around them is not what is measured.
  if (columns.length > 32 || (last-first+1) * columns.length > 4000) return {empty:true, notice:'large'};
  for (const span of sheet.hiddenSpans ?? []) {
    if (span.columns) {
      if (store.inserts?.length || columns.some(c => c >= span.first && c <= span.last)) return {empty:true, notice:'hidden'};
    } else if (span.first === 0 || (span.first <= last && span.last >= first)) return {empty:true, notice:'hidden'};
  }
  return {columns, firstRow:first+1, lastRow:last+1, sheetIndex:index, whole:true, ...(highlighted ? {highlighted} : {})};
}

// A hidden heading still decides whether the column can be shared. An unavailable formula can make
// columnTitle fall back to a letter, which says nothing about whether the heading identifies a person.
function withheldHeading(store,c) {
  if (store.headerRow && store.excelRows && store.formulaUnavailable(c,0)) return 'formula';
  return identifierHeading(store.columnTitle(c,hiddenAxes())) ? 'identifier' : null;
}

// Never repeat a hidden or disputed title in the explanation.
function headingWarning(store,c) {
  const column = columnName(c);
  const prefix = `Column ${column} cannot be shared because the heading formula in ${column}1 `;
  if (store.localCalculation && store.formulasStale && !store.formulaHold?.())
    return prefix + 'is still being calculated. Wait for the calculation to finish.';
  if (!store.formulasStale && store.calcWarnings?.get(c+',0') === 'held')
    return prefix + 'is on hold. Choose Review results to compare the saved and calculated results.';
  return prefix + 'has no verified result. Check the heading before sharing this column.';
}
function visibleExtent(store,axes) {
  let {columns,lastRow}=axes.rows.any||axes.columns.any?{columns:[],lastRow:store.headerRow?1:0}:extent(store);
  if (axes.rows.any||axes.columns.any) for(let c=0;c<store.columns.length;c++){
    const end=columnEnd(store,c,axes);
    if(end>0){ columns.push(c); lastRow=Math.max(lastRow,end); }
  }
  // As far down as a column's first cell that is awaited, so that a read of all its rows meets it.
  if (store.awaitingArrayRanges) for (const c of columns) lastRow=Math.max(lastRow,awaitedRow(store,c,columnEnd(store,c,axes),axes)+1);
  return {columns,lastRow};
}
// What an assistant is told of the open workbook. Hidden worksheets are not listed, and `hidden` names the rows and columns of a
// worksheet that a read leaves out (Windows 5.4.22, WorksheetContext.LearningInfo): a real ChatGPT counted a hidden row as data. Only
// positions are given, never a hidden value.
export function tutorInfo(workbook,sheetIndex,selection={}) {
  const sheets=workbook.sheets.map((sheet,index)=>({sheet,index})).filter(({sheet})=>!sheet.hidden);
  return {workbook:workbook.name,activeSheet:sheetIndex,sheets:sheets.map(({sheet,index})=>{
    const store=sheet.store,axes=hiddenAxes(sheet),used=extent(store),bounds=visibleExtent(store,axes);
    const selected=index===sheetIndex?selectionFor(store,selection):{};
    if (selected.selection) selected.selection=selected.selection.filter(c=>!axes.columns.hidden(c));
    const names=hiddenSubject(axes.rows.gaps(0,used.lastRow-1),indexRuns(used.columns.filter(c=>axes.columns.hidden(c))));
    const columns=bounds.columns.slice(0,128).map(c=>{
      const reason=withheldHeading(store,c);
      const title=reason==='formula'?'[Withheld: heading formula unavailable]':
        reason==='identifier'?'[Withheld: possible identifier]':store.columnTitle(c);
      return {index:c,letter:columnName(c),title,withheld:!!reason};
    });
    return {index,name:sheet.name,...(names?{hidden:names+" hidden. Reads leave out hidden rows and columns, as StatsDirect's analyses do."}:{}),firstDataRow:store.headerRow?2:1,lastDataRow:bounds.lastRow,columnCount:bounds.columns.length,columns,columnsTruncated:bounds.columns.length>128,...selected};
  })};
}
// The host supplies the scope from the user's question, separately from the model's
// arguments. Check the requested coordinates *before* collecting any values, including
// on a second read. A literal request for a preview is never widened to the selection.
function selectionProblem(workbook, sheetIndex, selected, options, scope) {
  // Areas on different rows bound no read, as on Windows (SelectionBounds): a read without its own columns and rows is then
  // refused with the areas named (tutorData), and the assistant reads each one.
  if (selected.multipleAreas || selected.noncontiguousRows) return null;
  const range = selected.range;
  if (!range || (range.first === range.last && selected.selection.length === 1)) return null;
  const sheet = workbook.sheets[sheetIndex];
  const first = Math.max(range.first, sheet.store.headerRow ? 2 : 1);
  const index = options.sheetIndex ?? sheetIndex;
  const columns = options.columns ?? selected.selection;
  const top = options.firstRow ?? range.first, bottom = options.lastRow ?? range.last;
  const dataTop = top === 1 && workbook.sheets[index]?.store?.headerRow ? 2 : top;
  const report = scope.report;
  // The one independently authorised source is the exact ordered input of the
  // report being reproduced. Its existence never overrides a selection request.
  if (!scope.selectedOnly && report && workbook.sheets[index]?.name === report.sheet &&
      options.firstRow != null && dataTop === report.first && options.lastRow === report.last &&
      Array.isArray(options.columns) && columns.length === report.columns.length &&
      columns.every((c, i) => c === report.columns[i])) return null;
  const matchesCount = scope.requestedCount > range.last - first + 1 && bottom - dataTop + 1 === scope.requestedCount;
  const allowMoreRows = !scope.selectedOnly && (scope.allRows || matchesCount);
  if (!allowMoreRows && first > range.last) return 'The selection contains only headings. Ask the user to select data rows.';
  const insideColumns = !selected.selection.length ||
    (Array.isArray(columns) && columns.length <= 32 && columns.every(c => selected.selection.includes(c)));
  if (index !== sheetIndex || !insideColumns || (!allowMoreRows && (dataTop < first || bottom > range.last))) {
    return `The selection covers rows ${first} to ${range.last}. Use only the selected cells. Pass just documentId to read the selection, or request a smaller range inside it. Do not include other rows from rowCoverage.`;
  }
  return null;
}

// A successful, bounded read need not cover all observations. Determine that separately,
// from sparse metadata of the authorised columns only. Never enlarge a provider request.
export function worksheetAIData(workbook, sheetIndex, selection = {}, options = {}, scope = {}) {
  const current = selectionFor(workbook.sheets[sheetIndex].store, selection);
  const problem = selectionProblem(workbook, sheetIndex, current, options, scope);
  if (problem) return {selectionError:problem};
  const data = tutorData(workbook, sheetIndex, selection, options);
  const store = workbook.sheets[data.sheetIndex].store;
  const columns = data.columns.map(column => column.index);
  const start = store.headerRow ? 1 : 0;
  const axes = hiddenAxes(store), bounds = populatedBounds(store, columns, start, axes), first = bounds ? bounds.first + 1 : null;
  const last = bounds ? Math.max(bounds.last, ...columns.map(c => awaitedRow(store, c, bounds.last + 1, axes))) + 1 : null;
  const selected = data.sheetIndex === sheetIndex ? current : {};
  // An explicit provider request for five rows is not a five-row user selection. Compare
  // the requested end before omission of trailing blank rows, and normalise a header.
  const selectedRows = !!selected.range && !selected.noncontiguousRows &&
    (!selected.selection.length || columns.every(c => selected.selection.includes(c))) &&
    data.firstRow === Math.max(start + 1, selected.range.first) &&
    (options.lastRow ?? selected.range.last) === selected.range.last;
  const rowCoverage = {firstDataRow:first, lastDataRow:last,
    hasEarlierRows:first !== null && first < data.firstRow,
    hasLaterRows:last !== null && last > data.lastRow};
  // selectedRows is local evidence for Open in R, not a field in the provider result.
  return {...data, rowCoverage, selectedRows};
}
const HIDDEN_HEADINGS='These titles are column positions, not the worksheet\'s headings, which were not supplied because row 1 is hidden. If the question asks about one column by a name that is not a title here, do not guess which it is: name the columns supplied, ask which one is meant, and say that showing row 1 supplies the headings.';
export function tutorData(workbook,sheetIndex,selection={},options={}) {
  const index=options.sheetIndex??sheetIndex;
  if(!Number.isInteger(index)||index<0||index>=workbook.sheets.length)throw Error('Choose an open worksheet.');
  const sheet=workbook.sheets[index],store=sheet.store;
  // Hidden and filtered rows and columns are not read, as in StatsDirect's analyses and as on Windows (5.4.22). The result names what
  // was left out, so that no answer takes the rest for everything.
  if(sheet.hidden)throw Error('That worksheet is hidden. Ask the user to show it if its data are needed.');
  const bounds=extent(store),selected=index===sheetIndex?selectionFor(store,selection):{};
  if (selected.multipleAreas && !(Array.isArray(options.columns) && Number.isInteger(options.firstRow) && Number.isInteger(options.lastRow)))
    throw Error(separateAreas(selected.areaNames));
  if(selected.noncontiguousRows&&options.firstRow===undefined)throw Error(separateAreas(selected.areaNames));
  const asked=options.columns??(selected.selection?.length?selected.selection:bounds.columns),chooseColumns='Choose 1–32 distinct column indexes from the worksheet metadata.';
  // A column beyond the last is one only where an array formula may bring it (everyColumn): the read then says what stands against it.
  const axes=hiddenAxes(sheet),there=new Set(everyColumn(store,axes,!store.awaitingArrayRanges));
  if(!Array.isArray(asked)||!asked.length||new Set(asked).size!==asked.length||asked.some(c=>!there.has(c)))throw Error(chooseColumns);
  const columns=asked.filter(c=>!axes.columns.hidden(c)),hiddenColumns=indexRuns(asked.filter(c=>axes.columns.hidden(c)).sort((a,b)=>a-b));
  const notRead=(names,what)=>Error(`${names} hidden, and hidden ${what} are not read. Ask the user to show the data if they are needed.`);
  if(!columns.length)throw notRead(hiddenSubject([],hiddenColumns),'columns');
  if(columns.length>32)throw Error(chooseColumns);
  for (const c of columns) {
    const reason=withheldHeading(store,c);
    if (reason) throw Error(reason==='formula' ? headingWarning(store,c) : identifierWarning);
  }
  const firstDataRow=store.headerRow?2:1;
  const requestedFirst=options.firstRow??selected.range?.first??firstDataRow;
  // A mixed heading-and-data request returns row 1 as titles and starts values below it.
  // If the request ends at row 1, the data range is still rejected below.
  const headingsOmitted=store.headerRow&&requestedFirst===1;
  const firstRow=headingsOmitted?firstDataRow:requestedFirst;
  let lastRow=options.lastRow??selected.range?.last;
  if(lastRow===undefined){
    lastRow=firstRow-1;for(const c of columns)lastRow=Math.max(lastRow,store.columnUsedRows(c));
    // A formula result that may be out of date or was never saved reads as empty text, so a column's used rows can end above
    // it: with no last row given or selected (a whole column, or the data's own rows), the range reaches the last such cell,
    // which is then refused rather than passed over (reliability audit A3).
    if(Number.isInteger(firstRow))for(const c of columns)lastRow=Math.max(lastRow,store.lastUnavailableIn(c,firstRow-1)+1);
  }
  // Rows at the end of the request that are blank in every requested column are left out and reported, as on Windows
  // (WorksheetContext.LearningRead, 5.3.24): a request that runs past the data otherwise brings rows of blanks, and each
  // becomes NA in the R code written from the read. The 4,000 cell limit applies to the cells returned.
  const requestedLast=lastRow;
  let unavailable=null;
  if(Number.isInteger(firstRow)&&Number.isInteger(lastRow)&&firstRow>=1&&lastRow<=1048576&&lastRow>=firstRow){
    // A formula result that may be out of date or was never saved reads as empty text: every requested cell, and every row
    // of a result range it covers, is checked before blank rows at the end are left out, and such a cell is not a blank
    // row. A saved empty text result, like a cell with nothing in it, is a blank. The first such cell is named
    // (unavailableCell) for the refusal every AI read gives (ScriptAIContext.refuseUnavailable). So is an empty cell that an array
    // formula may still fill, in any of the rows given or selected. With no last row, the columns end with their last value, and
    // while results are on their way nothing says where that is.
    const given=options.lastRow??selected.range?.last,bottom=(given??MAX_ROWS)-1,end=Math.min(requestedLast,store.rows)-1;
    const dataEnd=given===undefined?Math.max(...columns.map(c=>columnEnd(store,c,axes)))-1:end;
    for(const c of columns){
      const awaited=store.arraysAwaited([c],firstRow-1,bottom)?doubtInView(store,c,axes.rows,firstRow-1,bottom):-1;
      const r=awaited>=0?awaited:unavailableRow(store,c,axes.rows,firstRow-1,end,false,dataEnd);
      if(r>=0){unavailable=[c,r];break;}
    }
    // Whole rows and the worksheet are read without the columns that hold nothing. One before the last is no such column where an array
    // formula may still fill it, and while results are on their way none is.
    if(asked===bounds.columns)for(const c of there){
      if(unavailable)break;
      if(asked.includes(c)||axes.columns.hidden(c))continue;
      const awaited=store.arraysAwaited([c],firstRow-1,bottom);
      const r=awaited||c<asked.at(-1)?doubtInView(store,c,axes.rows,firstRow-1,awaited?bottom:Math.min(end,dataEnd)):-1;
      if(r>=0)unavailable=[c,r];
    }
    // Below the last value in view there may be a cell that an array of the file has given up and another may fill: no row of these columns.
    lastRow=Math.max(firstRow,Math.min(lastRow,bounds.lastRow,given===undefined?dataEnd+1:MAX_ROWS));
    while(lastRow>firstRow&&(axes.rows.hidden(lastRow-1)||columns.every(c=>store.get(c,lastRow-1)===''&&!(store.readOnly(c,lastRow-1)&&store.formulaUnavailable(c,lastRow-1)))))lastRow=Math.max(firstRow,Math.min(lastRow-1,axes.rows.previous(lastRow-1)+1));
  }
  if(!Number.isInteger(firstRow)||!Number.isInteger(lastRow)||firstRow<firstDataRow||lastRow<firstRow||(lastRow>store.rows&&!unavailable))throw Error('Choose a nonempty data range using worksheet row numbers (excluding column headings).');
  const hiddenRows=axes.rows.gaps(firstRow-1,lastRow-1),rowCount=axes.rows.count(firstRow-1,lastRow-1);
  if(!rowCount)throw notRead(hiddenSubject(hiddenRows,[]),'rows');
  if(rowCount*columns.length>4000)throw Error('This range is too large for the tutor. Select or request at most 4,000 cells. It has not been sampled or truncated.');
  let characters=0,hasErrors=false;
  // rText marks a column holding any cell that is not a number (text such as 01, 1 and 001, categories, dates, logicals).
  // It is for the local R binding only (ConversationRScript.dataset), which makes such a column character, as the
  // worksheet's own route to R does, and is removed before a read goes to an AI provider.
  // unit says that every number in the column's read cells has a percentage format, so that 0.25 stands for 25%
  // (Windows 5.4.13, WorksheetValueFormat: a unit only where all the numbers agree; the format itself never goes).
  // ConversationRScript.removeLocalFields decides which providers have it.
  const runs=[...axes.rows.visible(firstRow-1,lastRow-1)],rows=runs.flatMap(([first,last])=>Array.from({length:last-first+1},(_,i)=>first+i));
  const data=columns.map(c=>{let text=false,numbers=0,percentages=0;const values=rows.map(r=>{
    const value=store.label(c,r),kind=cellKind(store,c,r);
    characters+=value.length;if(kind==='error')hasErrors=true;
    if(!unavailable&&store.formulaUnavailable(c,r))unavailable=[c,r];
    if(value!==''&&kind!=='number')text=true;
    if(kind==='number'){numbers++;if(percentage(store,c,r))percentages++;}
    return value===''?null:value;
  });return {index:c,title:store.columnTitle(c),values,...(text?{rText:true}:{}),...(numbers&&percentages===numbers?{unit:'percent'}:{})};});
  if(characters>50000)throw Error('The selected text is too large for the tutor. Choose a smaller range.');
  const columnLabel=columns.map(c=>columnName(c)).join(', '),without=hiddenRows.length?hiddenRowNames(hiddenRows):'';
  const usedLast=Math.min(requestedLast,bounds.lastRow),names=hiddenSubject(axes.rows.gaps(requestedFirst-1,usedLast-1),hiddenColumns);
  const headingsHidden=store.headerRow&&axes.rows.hidden(0);
  return {workbook:workbook.name,sheet:sheet.name,sheetIndex:index,headerRow:!!store.headerRow&&!headingsHidden,firstRow,lastRow,rowCount,columns:data,range:`${columnLabel} · rows ${firstRow}–${lastRow}${without?` (without hidden ${without})`:''}`,complete:true,hasErrors,hasStaleFormulas:!!unavailable,
    ...(unavailable?{unavailableCell:columnName(unavailable[0])+(unavailable[1]+1),
      ...(store.whyUnusable(...unavailable)?{unavailableReason:store.whyUnusable(...unavailable)}:{})}:{}),
    ...(names?{hiddenLeftOut:`${names} hidden in the worksheet and left out, as in StatsDirect's analyses.`}:{}),
    // The rows of the values, in order, when they do not run on from firstRow. The names of the hidden ones are for the receipt on this Mac.
    ...(without?{worksheetRows:runs.slice(0,100).map(([first,last])=>first===last?String(first+1):`${first+1}-${last+1}`).join(', ')+(runs.length>100?', and more: read fewer rows to have their numbers':''),hiddenRowNames:without}:{}),
    ...(headingsHidden?{columnTitles:HIDDEN_HEADINGS}:{}),
    ...(headingsOmitted&&!headingsHidden?{headingsOmitted:'Row 1 is configured as column headings. The headings are returned as column titles, not as data values.'}:{}),
    ...(requestedLast>lastRow?{blankRowsOmitted:`Rows ${lastRow+1} to ${requestedLast} are blank ${axes.rows.intersects(lastRow,usedLast-1)?'or hidden ':''}in every requested column and were left out.`}:{})};
}
