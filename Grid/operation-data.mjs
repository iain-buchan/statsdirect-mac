import {MAX_ROWS, MAX_COLS} from './store.mjs';
import {hiddenAxes, matchesVisibleRows, physicalRows} from './analysis-visibility.mjs';
// Snapshot is sparse; only the chosen columns are materialised for the calculation.
export function worksheetSelection(columns, range) {
  if (columns.length) return {selection:columns};
  if (!range) return {selection:[]};
  return {selection:Array.from({length:range.width},(_,i)=>range.x+i),range:{first:range.y+1,last:range.y+range.height}};
}
// A rectangle wholly in row 1 while row 1 holds the column names ("First row has column names") contains no data. An analysis
// reads inside the selection only, so it reads no row for it, none of the unselected rows below it, and the data chooser says
// so beside its rows (operation.tsx DataInput) until the user selects data or enters the rows.
export const HEADINGS_ONLY='The selection holds only the column names in row 1, so it contains no data. Select the data below them in the worksheet, then press Refresh worksheet.';
export function headingsOnly(source){return !!source?.range&&source.range.last<(source.firstRow??1);}
// A selection matched row by row to an earlier one must come from that selection's rows (HostParameters.CheckSelectedRows and
// CheckPredictorRows refuse any others), so `matched`, the earlier selection's rows as the host gives them ({first,last},
// numbered from 1), is what is proposed when this worksheet has those rows. A rectangle the user selected with exactly the
// rows asked for is their own choice of rows and is kept as it is: if it is misplaced the answer is refused, naming the rows.
export function worksheetRows(source, selected, requiredLength, matched) {
  const first=Math.max(source?.firstRow??1,source?.range?.first??1);
  // No rows, whatever length the prompt asks for: `last` before `first`, which worksheetInput refuses, so nothing is read.
  if (headingsOnly(source)) return {first,last:first-1,none:true};
  const axes=hiddenAxes(source);
  if (requiredLength) {
    const ownLast=source?.range && Math.min(source.rows??source.range.last,source.range.last);
    if (ownLast && axes.rows.count(first-1,ownLast-1)===requiredLength) return {first,last:ownLast};
    // The first selection may reach below the last row in use, where every column is empty. This one stops there, and the engine ends the two together.
    const end=Math.min(matched?.last,source?.rows??Infinity);
    if (Number.isInteger(matched?.first) && Number.isInteger(matched?.last) && axes.rows.count(matched.first-1,matched.last-1)===requiredLength
        && matched.first>=(source?.firstRow??1) && matched.first<=end) return {first:matched.first,last:end,matched:true};
    return {first,last:axes.rows.end(first-1,requiredLength)+1};
  }
  if (source?.range) return {first,last:Math.max(first,Math.min(source.rows,source.range.last))};
  if (source?.columnEnds) return {first,last:selected.reduce((end,c)=>Math.max(end,source.columnEnds[c]??0),first)};
  const columns=new Set(selected);
  const last=(source?.cells??[]).filter(c=>columns.has(c.col) && !axes.columns.hidden(c.col) && !axes.rows.hidden(c.row) && c.row>=first-1 && (String(c.text??'').trim()!=='' || c.formula))
    .reduce((end,c)=>Math.max(end,c.row+1),first);
  return {first,last};
}
// A snapshot with `cells` is read here. A lazy source (metadata of a live worksheet) yields a
// request that the form sends to the worksheet; worksheetInputFrom builds the input from the
// values that come back, with the worksheet's provenance (workbook, sheet index and name, whether
// row 1 holds the titles) so the run record kept with the result points at the columns read.
// `layout`, when given, describes long data: {mode:'single'|'treatmentAndBlock'|'groupAndSubgroup'|'covariance', data, identifiers:[...], block, outcomes:[...]}
// (worksheet column indices). The columns travel as data, identifiers, then block, and the
// application pivots them into one variable per group (HostParameters.PivotLongFrame).
export function worksheetInput(source, selected, first, last, layout) {
  if (layout) {
    // Paired modes take one identifier column and one block (or sub-group) column.
    // The analysis of covariance takes a predictor (X) column, outcome (Y) column(s) and group identifier column(s).
    const paired=layout.mode==='treatmentAndBlock'||layout.mode==='groupAndSubgroup', nested=layout.mode==='groupAndSubgroup', covariance=layout.mode==='covariance';
    if (!Number.isInteger(layout.data)) throw new Error(covariance?'Choose the predictor (X) column.':'Choose the data column.');
    if (!layout.identifiers?.length) throw new Error(nested?'Choose the group identifier column.':paired?'Choose the treatment (column) identifier column.':'Choose at least one group identifier column.');
    if (paired && layout.identifiers.length!==1) throw new Error(nested?'Choose one group identifier column.':'Choose one treatment identifier column.');
    if (covariance && layout.identifiers.length>10) throw new Error('Choose up to 10 group identifier columns.');
    if (!paired && !covariance && layout.identifiers.length>20) throw new Error('Choose up to 20 group identifier columns.');
    if (paired && !Number.isInteger(layout.block)) throw new Error(nested?'Choose the sub-group identifier column.':'Choose the block (row) identifier column.');
    if (covariance && !layout.outcomes?.length) throw new Error('Choose at least one outcome (Y) column.');
    if (covariance && layout.outcomes.length>200) throw new Error('Choose up to 200 outcome (Y) columns.');
    selected=[layout.data, ...layout.identifiers, ...(Number.isInteger(layout.block)?[layout.block]:[]), ...(covariance?layout.outcomes:[])];
  }
  if (!source || !selected.length) throw new Error('Choose at least one column.');
  if (new Set(selected).size !== selected.length) throw new Error(layout?.mode==='covariance'?'Choose different columns for the predictor, the outcomes and the identifiers.':layout?'Choose different columns for the data and the identifiers.':'Choose each column once.');
  if (!Number.isInteger(first) || !Number.isInteger(last) || first < source.firstRow || last < first || last > source.rows) throw new Error('Enter a valid first and last worksheet row.');
  const axes=hiddenAxes(source);
  if (selected.some(c=>axes.columns.hidden(c)) || !axes.rows.count(first-1,last-1))
    throw new Error('Select visible worksheet columns and rows.');
  const revision=source.pickedRevision??source.visibilityRevision;
  selected.forEach(col=>{ if (!source.columns[col]) throw new Error('That column is no longer available. Refresh the worksheet.'); });
  // Where the form was told that these columns end, for those that a calculation can make longer or shorter: a read that goes down to the end
  // checks it (analysis-source.mjs, columnValues). Cells that were selected by themselves, with their headings or without, and rows chosen by their
  // numbers, end where they do.
  const picked=source.range && Math.max(source.firstRow,source.range.first)===first && source.range.last===last;
  const whole=!picked && last===selected.reduce((end,c)=>Math.max(end,source.columnEnds?.[c]??0),first);
  const ends=whole?source.calculated?.filter(c=>selected.includes(c)).map(c=>[c,source.columnEnds[c]]):undefined;
  if (source.lazy) return {lazy:true, ...(axes.rows.any ? {hiddenSpans:source.hiddenSpans} : {}), request:{sheet:source.sheet, sheetName:source.sheetName, columns:selected, first, last, ...(revision ? {revision} : {}), ...(ends?.length ? {ends} : {})}, workbook:source.workbook, hasTitle:!!source.hasTitle, source:source.name+` · rows ${first}–${last}`, titles:selected.map(col=>source.columns[col]), layout:layout?{mode:layout.mode, identifiers:layout.identifiers.length, block:Number.isInteger(layout.block), ...(layout.mode==='covariance'?{outcomes:layout.outcomes.length}:{})}:undefined};
  if (layout) throw new Error('Groups by identifier need an open worksheet.');
  const visibleRows=physicalRows(axes.rows,first,last);
  const indices = new Set(selected), cells = source.cells.filter(c=>indices.has(c.col) && !axes.rows.hidden(c.row) && c.row >= first-1 && c.row < last);
  const refusal=cells.find(c=>c.refusal)?.refusal;
  if (refusal) throw new Error(refusal);
  if (cells.some(c=>c.kind==='error')) throw new Error('The selection contains Excel errors. Correct them in Excel and reopen the workbook.');
  // As store.formulaUnavailable, for cells copied from a worksheet: a saved empty-text result is blank.
  if (cells.some(c=>c.formula && (source.formulasStale || !c.text && c.savedEmpty!==true))) throw new Error('Recalculate and save this workbook in Excel, then reopen it before analysing formula cells.');
  return {source:source.name+` · rows ${first}–${last}`, range:{firstRow:first,lastRow:last,columns:selected,...(visibleRows ? {visibleRows} : {})}, preserveRows:true, columns:selected.map(col=>{
    if (!source.columns[col]) throw new Error('That column is no longer available. Refresh the worksheet.');
    const values = Array(visibleRows?.length??last-first+1).fill('');
    cells.filter(c=>c.col===col).forEach(c=>values[axes.rows.rank(c.row)-axes.rows.rank(first-1)]=c.text);
    return {title:source.columns[col],values};
  })};
}
// `match` is the prompt of labels or categories that go with numbers already chosen: how many rows those have, and which. A range
// with one row more, or one that starts in the row above them, begins with its heading (Windows CellArrayProcessor: rowLengthHint + 1
// and StartsAboveData). Labels may be fewer than the rows selected for the numbers, so their count alone does not show it.
// What the form says above the columns to tick. A maximum of 10,000 or more stands for no limit.
export function columnsWanted(min, max) {
  if (min === 1 && max === 1) return 'Choose one column.';
  const allowed = max >= 10000 ? `At least ${min === 1 ? 'one column' : `${min} columns`}.` : min === max ? `${min} columns are needed.` : `${min}–${max} columns allowed.`;
  return 'Choose columns in the order required by the question. ' + allowed;
}
export function suggestedSliceHeading(slice, mode, match) {
  if (slice.firstRow === 1 && slice.sheet) return 'sheet';
  const numeric = typeof mode === 'string' && mode.startsWith('Numeric');
  if (numeric && slice.first && slice.numericBelow) return 'first';
  if (numeric && slice.nearby) return 'nearby';
  if (!numeric && slice.first && match) {
    const rows = slice.visibleCount ?? slice.lastRow - slice.firstRow + 1;
    if (rows === match.length + 1 || rows !== match.length && slice.firstRow === match.matchedRows?.first - 1) return 'first';
  }
  return 'sheet';
}

// The title choices that differ for this range. On a range that starts at the worksheet heading in row 1, `sheet`
// takes that heading out of the data, so `first` would only repeat it; counting the heading as a value (`data`) can
// only fail where numbers are read. A title found in row 1 just above the range is that same worksheet heading, so it
// is not offered twice.
export function sliceHeadingChoices(slice, mode) {
  const numeric = typeof mode === 'string' && mode.startsWith('Numeric');
  const headed = slice.firstRow === 1 && !!slice.sheet;
  const choices = ['sheet'];
  if (slice.nearby && !(slice.sheet && slice.nearby.row === 1)) choices.push('nearby');
  if (slice.first && !headed) choices.push('first');
  if (headed && !numeric) choices.push('data');
  return choices;
}

// A title chosen before the rows were changed is kept while it still applies to the new rows.
export function sliceHeading(slice, mode, chosen, match) {
  const choices = sliceHeadingChoices(slice, mode);
  if (chosen && choices.includes(chosen)) return chosen;
  const suggested = suggestedSliceHeading(slice, mode, match);
  return choices.includes(suggested) ? suggested : 'sheet';
}

// The rows of data a range supplies once any title cell is taken out, and the worksheet row they start at.
export function sliceData(slice, heading) {
  const titled = heading === 'first' || heading === 'sheet' && slice.firstRow === 1 && !!slice.sheet;
  if (slice.visibleCount !== undefined)
    return {count:slice.visibleCount-(titled?1:0), firstRow:titled?slice.afterHeading:slice.firstVisible};
  if (slice.visibleRows?.length && titled===slice.hasTitle)
    return {count:slice.visibleRows.length, firstRow:slice.visibleRows[0]};
  return {count: slice.lastRow - slice.firstRow + 1 - (titled ? 1 : 0), firstRow: slice.firstRow + (titled ? 1 : 0)};
}

export function sliceRequest(source, slices, headingsOnly = false) {
  if (!source?.lazy || !source.revision) throw new Error('Refresh worksheet to use separate worksheet ranges.');
  return {
    sheet: source.sheet, sheetName: source.sheetName, revision: source.revision, headingsOnly,
    slices: slices.map(({column, firstRow, lastRow, heading}) => ({column, firstRow, lastRow, heading}))
  };
}

export function worksheetSliceInput(source, slices, prompt) {
  if (!prompt.supportsSlices) throw new Error('Choose one worksheet range for this input, then refresh the worksheet.');
  if (slices.length < prompt.minColumns || slices.length > prompt.maxColumns) {
    if (prompt.maxColumns === 1) throw new Error('Choose one worksheet column.');
    const count = prompt.minColumns === prompt.maxColumns ? String(prompt.minColumns) : prompt.minColumns + '–' + prompt.maxColumns;
    throw new Error('Choose ' + count + ' worksheet columns.');
  }
  if (!slices.every(({firstRow, lastRow, heading}) => Number.isInteger(firstRow) && Number.isInteger(lastRow) &&
      firstRow > 0 && lastRow >= firstRow && lastRow <= MAX_ROWS && heading))
    throw new Error('Enter valid first and last rows for each worksheet range.');
  const request = sliceRequest(source, slices);
  // An empty heading beside the headings of others, or above the rows to match, is a heading too, whatever the lengths of the columns
  // (Windows 5.4.35, NormalizePeerSelectedHeaders and NormalizeSelectedGroupHeaders).
  if (['NumericPreserveRows','NumericCodingTextToDummiesPreserveRows'].includes(prompt.mode))
    Object.assign(request, {alignPeerTitles: true}, prompt.matchedRows ? {matchedFirstRow: prompt.matchedRows.first} : {});
  return {lazy: true, request, workbook: source.workbook, source: source.name};
}

// A refused answer comes back to the data chooser to be corrected. One that was read from a worksheet carries the range it
// was read from, and is shown again as that choice of worksheet columns and rows, never as its values in the entry table:
// entered values have no worksheet rows, so a second Continue would send the refused values past the check that row-matched
// columns come from the rows of the selection they are matched to (HostParameters.CheckPredictorRows and CheckSelectedRows),
// which can go only by count for entered data. Returns:
// - null for an answer that was not read from a worksheet (entered or prepared data: the entry table shows it, as before);
// - {columns, first, last} for one read from the worksheet this source describes, whose columns it still has;
// - {gone:true} for one read from another worksheet, or whose columns have gone: the chooser starts again from the current
//   selection, with an empty entry table.
// A worksheet answer names its workbook and sheet (worksheetInputFrom); a lesson's snapshot names only its source.
export function refusedWorksheetAnswer(source, initial) {
  const range=initial?.range, slices=initial?.slices;
  if (!source || !(Array.isArray(range?.columns) || Array.isArray(slices))) return null;
  const from=initial.worksheet;
  const sameSheet=from ? from.workbook===source.workbook && from.sheet===source.sheet && from.sheetName===source.sheetName
    : typeof initial.source==='string' && initial.source.startsWith(source.name+' · rows ');
  if (Array.isArray(slices)) {
    const grouped = initial.layout === 'long';
    const available = slices.length && slices.every(s => grouped ? Number.isInteger(s.sheetIndex) : !!source.columns?.[s.column]);
    return (grouped ? from?.workbook === source.workbook : sameSheet) && available ? {slices: slices.map(s => ({...s}))} : {gone: true};
  }
  const held=range.columns.length>0 && range.columns.every(c=>Number.isInteger(c) && c>=0 && !!source.columns?.[c]);
  if (!sameSheet || !held || !Number.isInteger(range.firstRow) || !Number.isInteger(range.lastRow)) return {gone:true};
  return {columns:[...range.columns], first:range.firstRow, last:range.lastRow};
}
// Sort works on one block of cells. Areas side by side on the same rows are one; areas that are apart are refused by name
// (Windows 5.4.19, SelectedAreas.Block).
export function sortSource(source) {
  if (!source?.slices || source.selectionError) return source;
  const {firstRow, lastRow} = source.slices[0], columns = [...new Set(source.slices.map(s => s.column))].sort((a, b) => a - b);
  if (hiddenAxes(source).columns.count(columns[0],columns.at(-1)) === columns.length && source.slices.every(s => s.firstRow === firstRow && s.lastRow === lastRow)) {
    const {slices, areas, ...rest} = source;
    return {...rest, selection: columns, range: {first: firstRow, last: lastRow}};
  }
  return {...source, selectionError: `Sort works on one block of cells, and you selected separate areas: ${source.areas.join(', ')}. Select one block, then press Refresh worksheet.`};
}
// Screen forms take an explicitly highlighted rectangle, never a cropped larger selection.
export function screenInput(source, prompt) {
  if (!prompt.screen) return null;
  if (source?.selectionError) throw new Error(source.selectionError);
  if (source?.slices) throw new Error('Select one rectangular worksheet range to fill this table.');
  if (!source?.range || !source.selection?.length) return null;
  const {first,last}=source.range, columns=source.selection;
  const rows=hiddenAxes(source).rows.count(first-1,last-1);
  if (columns.length<prompt.minColumns || columns.length>prompt.maxColumns ||
      (prompt.fixedRows && rows!==prompt.rows))
    throw new Error(`Select ${prompt.fixedRows?prompt.rows+' rows and ':''}${prompt.minColumns===prompt.maxColumns?prompt.minColumns:prompt.minColumns+'–'+prompt.maxColumns} columns in the worksheet to fill this table. The selection has not been copied.`);
  if (rows>MAX_ROWS || columns.length>MAX_COLS) throw new Error('This exceeds the Excel worksheet dimensions.');
  if (source.lazy) {
    if (source.screenError) throw new Error(source.screenError);
    if (source.screenDeferred) return worksheetInput(source,columns,first,last);
    if (!source.screen) throw new Error('The highlighted worksheet range is not available. Refresh the worksheet.');
    return {columns:columns.map((c,i)=>({title:source.columns[c],values:source.screen.map(row=>String(row[i]??''))}))};
  }
  return worksheetInput(source,columns,first,last);
}
// The dedicated contingency form uses small, synchronous tables.
export function screenSelection(source, prompt) {
  const input=screenInput(source,prompt);
  if (!input) return null;
  if (input.lazy) throw new Error('The selected rectangle is too large for this contingency table.');
  return Array.from({length:input.columns[0].values.length},(_,r)=>input.columns.map(c=>String(c.values[r]??'')));
}
// The worksheet revision a read reported, for the application, which takes it out of the answer before the engine sees it.
const revisionOf = data => data?.revision ? {worksheetRevision: data.revision} : {};
// Only compact reads carry a row vector. Validate it against each column before
// retaining it on the range for the run record, replay and write-back.
function validRows({firstRow,lastRow,hasTitle,visibleRows}, count) {
  const start=firstRow+(hasTitle?1:0);
  if (visibleRows===undefined) return lastRow-start+1===count;
  return Array.isArray(visibleRows) && count>0 && visibleRows.length===count &&
    visibleRows.every((r,i)=>Number.isInteger(r) && r>=start && r<=lastRow && (!i || r>visibleRows[i-1]));
}
// A column as the engine reads it: its text, the numbers of its dates and times and which numbers are only texts, where it has any (analysis-source.mjs columnValues).
const readColumn = ({title, values, serials, textRows, date1904}) =>
  ({title, values: values.map(v => v ?? ''), ...(serials ? {serials} : {}), ...(textRows ? {textRows} : {}), ...(date1904 ? {date1904} : {})});
// Builds the input from the values a lazy request returned ({columns:[{title,values}], errors, uncached}).
export function worksheetInputFrom(pending, data) {
  if (!data || !Array.isArray(data.columns)) throw new Error('The worksheet did not return the selected columns. Refresh the worksheet.');
  if (data.refusal) throw new Error(data.refusal);
  if (data.errors > 0) throw new Error('The selection contains Excel errors. Correct them in Excel and reopen the workbook.');
  if (data.uncached > 0) throw new Error('Recalculate and save this workbook in Excel, then reopen it before analysing formula cells.');
  const {sheet, sheetName, columns, first, last, slices} = pending.request;
  if (pending.request.groupRanges) {
    const ranges = pending.request.groupRanges;
    if (data.columns.length !== ranges.length) throw new Error('The worksheet did not return every selected range.');
    const read = data.columns.map((c,i)=>{
      const r=ranges[i], o=c.origin;
      if (!o || ['role','column','firstRow','lastRow','sheetIndex','sheetName','heading'].some(k=>o[k]!==r[k]) ||
          typeof o.hasTitle!=='boolean' || !validRows(o,c.values.length))
        throw new Error('The worksheet returned a different group range. Select the ranges again.');
      return readColumn(c);
    });
    const ids=read.slice(1,1+pending.layout.identifiers);
    const block=pending.layout.block ? read.slice(1+ids.length,2+ids.length) : [];
    const outcomes=read.slice(1+ids.length+block.length);
    return {source:pending.source+' · groups by identifier', layout:'long', roles:pending.layout, preserveRows:true,
      slices:data.columns.map(c=>c.origin), columns:[read[0]], groupIdentifiers:ids,
      ...(block.length?{blockIdentifiers:block}:{}), ...(outcomes.length?{outcomeColumns:outcomes}:{}),
      worksheet:{workbook:pending.workbook,sheet:pending.sheet,sheetName:pending.sheetName,titles:read.map(c=>c.title),cells:read.map(c=>c.values)}};
  }
  if (slices) {
    if (data.columns.length !== slices.length) throw new Error('The worksheet did not return every selected range.');
    const frame = data.columns.map(readColumn);
    const origins = data.columns.map(({origin}, i) => {
      const {column, firstRow, lastRow, heading} = slices[i];
      if (!origin || origin.column !== column || origin.firstRow !== firstRow || origin.lastRow !== lastRow ||
          typeof origin.hasTitle !== 'boolean' || !validRows(origin,frame[i].values.length))
        throw new Error('The worksheet returned a different range. Refresh worksheet before continuing.');
      return {...origin, heading};
    });
    // Where results are written beside these ranges: all of their columns, each once, in the order in which they were selected.
    // The application takes this out of the answer before the engine sees it.
    return {source: pending.source, slices: origins, preserveRows: true, columns: frame,
      worksheet: {workbook: pending.workbook, sheet, sheetName, titles: frame.map(c => c.title)},
      worksheetWriteTarget: {sheet, sheetName, columns: [...new Set(slices.map(s => s.column))], revision: pending.request.revision}};
  }
  const read = data.columns.map(readColumn);
  const range={firstRow:first,lastRow:last,columns};
  if (pending.hiddenSpans && !matchesVisibleRows(hiddenAxes(pending).rows,first,last,data.visibleRows))
    throw new Error('The worksheet returned different visible rows. Refresh worksheet before continuing.');
  if (data.visibleRows!==undefined) {
    range.visibleRows=data.visibleRows;
    if (read.length!==columns.length || !read.every(c=>validRows(range,c.values.length)))
      throw new Error('The worksheet returned different visible rows. Refresh worksheet before continuing.');
  }
  // Where the columns came from, for the run record: the engine ignores it and keeps it in the history.
  const worksheet = {workbook:pending.workbook, sheet, sheetName, hasTitle:!!pending.hasTitle, titles:read.map(c=>c.title)};
  if (pending.layout) {
    const ids = read.slice(1, 1+pending.layout.identifiers), block = pending.layout.block ? read.slice(1+pending.layout.identifiers, 2+pending.layout.identifiers) : [];
    const outcomes = pending.layout.outcomes ? read.slice(1+pending.layout.identifiers+block.length) : [];
    // The application replaces `columns` with the pivoted groups, so the raw cells of every column read
    // (data, identifiers, block, outcomes, in that order) travel with the provenance.
    return {source:pending.source+' · groups by identifier', range, preserveRows:true, layout:'long', roles:pending.layout, columns:[read[0]], groupIdentifiers:ids, ...(block.length?{blockIdentifiers:block}:{}), ...(outcomes.length?{outcomeColumns:outcomes}:{}), worksheet:{...worksheet, cells:read.map(c=>c.values)}, ...revisionOf(data)};
  }
  return {source:pending.source, range, preserveRows:true, columns:read, worksheet, ...revisionOf(data)};
}
