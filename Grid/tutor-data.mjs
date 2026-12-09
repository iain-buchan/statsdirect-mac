import {identifierHeading,identifierWarning} from './tutor-privacy.mjs';
import {columnName} from './store.mjs';
import {cellKind} from './workbook.mjs';
import {worksheetSelection} from './operation-data.mjs';
import {populatedBounds} from './worksheet-r.mjs';

function extent(store) {
  return {lastRow:Math.max(store.headerRow?1:0,store.usedRows()),columns:store.usedColumns()};
}
function selectionFor(store,selection={}) {
  if (selection.multipleAreas) return {multipleAreas:true};
  const cols=selection.columns??[],rows=selection.rows??[],range=selection.range;
  const selected=worksheetSelection(cols,range);
  if(rows.length){const ordered=[...rows].sort((a,b)=>a-b);if(ordered.at(-1)-ordered[0]+1!==ordered.length)return {...selected,noncontiguousRows:true};selected.range={first:ordered[0]+1,last:ordered.at(-1)+1};}
  return selected;
}
export function tutorInfo(workbook,sheetIndex,selection={}) {
  return {workbook:workbook.name,activeSheet:sheetIndex,sheets:workbook.sheets.map((sheet,index)=>{
    const bounds=extent(sheet.store),selected=index===sheetIndex?selectionFor(sheet.store,selection):{};
    return {index,name:sheet.name,hidden:!!sheet.hidden,firstDataRow:sheet.store.headerRow?2:1,lastDataRow:bounds.lastRow,columnCount:bounds.columns.length,columns:bounds.columns.slice(0,128).map(c=>({index:c,letter:columnName(c),title:identifierHeading(sheet.store.columnTitle(c))?'[Withheld: possible identifier]':sheet.store.columnTitle(c),withheld:identifierHeading(sheet.store.columnTitle(c))})),columnsTruncated:bounds.columns.length>128,...selected};
  })};
}
// A successful, bounded read need not cover all observations. Determine that separately,
// from sparse metadata of the authorised columns only. Never enlarge a provider request.
export function worksheetAIData(workbook, sheetIndex, selection = {}, options = {}) {
  const data = tutorData(workbook, sheetIndex, selection, options);
  const store = workbook.sheets[data.sheetIndex].store;
  const columns = data.columns.map(column => column.index);
  const start = data.headerRow ? 1 : 0;
  const bounds = populatedBounds(store, columns, start);
  const first = bounds ? bounds.first + 1 : null, last = bounds ? bounds.last + 1 : null;
  const selected = data.sheetIndex === sheetIndex ? selectionFor(store, selection) : {};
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
export function tutorData(workbook,sheetIndex,selection={},options={}) {
  const index=options.sheetIndex??sheetIndex;
  if(!Number.isInteger(index)||index<0||index>=workbook.sheets.length)throw Error('Choose an open worksheet.');
  const sheet=workbook.sheets[index],store=sheet.store;
  if(sheet.hidden)throw Error('Show this worksheet in StatsDirect before using it with the tutor.');
  const bounds=extent(store),selected=index===sheetIndex?selectionFor(store,selection):{};
  if (selected.multipleAreas && !(Array.isArray(options.columns) && Number.isInteger(options.firstRow) && Number.isInteger(options.lastRow)))
    throw Error('Select one worksheet area, or specify columns and their first and last worksheet rows.');
  if(selected.noncontiguousRows&&options.firstRow===undefined)throw Error('Select one continuous row range, or specify its first and last worksheet rows.');
  const columns=options.columns??(selected.selection?.length?selected.selection:bounds.columns);
  if(!Array.isArray(columns)||!columns.length||columns.length>32||new Set(columns).size!==columns.length||columns.some(c=>!Number.isInteger(c)||c<0||c>=store.columns.length))throw Error('Choose 1–32 distinct column indexes from the worksheet metadata.');
  if(columns.some(c=>identifierHeading(store.columnTitle(c))))throw Error(identifierWarning);
  const firstDataRow=store.headerRow?2:1;
  const requestedFirst=options.firstRow??selected.range?.first??firstDataRow;
  // A mixed heading-and-data request returns row 1 as titles and starts values below it.
  // If the request ends at row 1, the data range is still rejected below.
  const headingsOmitted=store.headerRow&&requestedFirst===1;
  const firstRow=headingsOmitted?firstDataRow:requestedFirst;
  let lastRow=options.lastRow??selected.range?.last;
  if(lastRow===undefined){lastRow=firstRow-1;for(const c of columns)lastRow=Math.max(lastRow,store.columnUsedRows(c));}
  // Rows at the end of the request that are blank in every requested column are left out and reported, as on Windows
  // (WorksheetContext.LearningRead, 5.3.24): a request that runs past the data otherwise brings rows of blanks, and each
  // becomes NA in the R code written from the read. The 4,000 cell limit applies to the cells returned.
  const requestedLast=lastRow;
  if(Number.isInteger(firstRow)&&Number.isInteger(lastRow)&&firstRow>=1&&lastRow<=1048576&&lastRow>=firstRow){
    lastRow=Math.max(firstRow,Math.min(lastRow,bounds.lastRow));
    while(lastRow>firstRow&&columns.every(c=>store.get(c,lastRow-1)===''))lastRow--;
  }
  if(!Number.isInteger(firstRow)||!Number.isInteger(lastRow)||firstRow<firstDataRow||lastRow<firstRow||lastRow>store.rows)throw Error('Choose a nonempty data range using worksheet row numbers (excluding column headings).');
  const rowCount=lastRow-firstRow+1;
  if(rowCount*columns.length>4000)throw Error('This range is too large for the tutor. Select or request at most 4,000 cells. It has not been sampled or truncated.');
  let characters=0,hasErrors=false,hasStaleFormulas=false;
  const data=columns.map(c=>({index:c,title:store.columnTitle(c),values:Array.from({length:rowCount},(_,i)=>{
    const r=firstRow+i-1,text=store.get(c,r);
    characters+=text.length;if(cellKind(store,c,r)==='error')hasErrors=true;
    if(store.formulaUnavailable(c,r))hasStaleFormulas=true;
    return text===''?null:text;
  })}));
  if(characters>50000)throw Error('The selected text is too large for the tutor. Choose a smaller range.');
  const columnLabel=columns.map(c=>columnName(c)).join(', ');
  return {workbook:workbook.name,sheet:sheet.name,sheetIndex:index,headerRow:!!store.headerRow,firstRow,lastRow,rowCount,columns:data,range:`${columnLabel} · rows ${firstRow}–${lastRow}`,complete:true,hasErrors,hasStaleFormulas,
    ...(headingsOmitted?{headingsOmitted:'Row 1 is configured as column headings. The headings are returned as column titles, not as data values.'}:{}),
    ...(requestedLast>lastRow?{blankRowsOmitted:`Rows ${lastRow+1} to ${requestedLast} are blank in every requested column and were left out.`}:{})};
}
