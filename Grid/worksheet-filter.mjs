import {hiddenAxes} from './analysis-visibility.mjs';
import {MAX_COLS, MAX_ROWS} from './store.mjs';

// StatsDirect can filter locally without a heading. Excel would silently
// turn the first selected row into a heading and exclude it from the test.
export function filterSaveProblem(store) {
  const filter=store.autoFilter;
  if (!filter) return '';
  const {mode,query,header,range}=filter;
  if (header!==true || store.hiddenSpans.some(s=>!s.columns && s.first<=range.y && range.y<=s.last))
    return 'Excel needs a visible header row at the start of the filter.';
  if (/[\x00-\x1f\x7f-\x9f]/.test(query))
    return 'For Excel, remove control characters from the filter value.';
  // In an Excel criterion, ~ * and ? are each escaped with ~. A contains
  // criterion also needs one wildcard at each end of the literal.
  if (query.replace(/[~*?]/g,'~~').length + (mode==='contains' ? 2 : 0) > 255)
    return 'Excel filter criteria are limited to 255 characters, including wildcard escapes.';
  return '';
}
export function requireSavableFilters(workbook) {
  for (const {name,store} of workbook.sheets) {
    const problem=filterSaveProblem(store);
    if (problem) throw new Error(problem+' Remove the filter on “'+name+'” before saving, or reapply it with these changes.');
  }
}
export function requireFilterAccess(store,rowsOnly=false) {
  if (rowsOnly && store.filterRowsBlocked)
    throw new Error('This worksheet has an Excel filter. Change its hidden rows in Excel.');
  if (!rowsOnly && store.filterBlocked)
    throw new Error('This worksheet contains an Excel filter or table. Change the filter in Excel.');
}

// The block of data around a cell, as Excel takes it when one cell is selected: the smallest rectangle bordered on every side by empty
// cells or by the edge of the worksheet. Hidden cells count.
export function dataBlock(store,[c,r]) {
  const filled=(a,b,first,last)=>{
    for(let x=Math.max(0,a);x<=Math.min(b,store.columns.length-1);x++)
      for(let y=Math.max(0,first);y<=Math.min(last,store.rows-1);y++) if(store.kind(x,y)!=='blank')return true;
    return false;
  };
  let left=c,right=c,top=r,bottom=r;
  for(let grown=true;grown;) {
    grown=false;
    while(filled(left-1,right+1,bottom+1,bottom+1)){bottom++;grown=true;}
    while(filled(left-1,right+1,top-1,top-1)){top--;grown=true;}
    if(filled(left-1,left-1,top-1,bottom+1)){left--;grown=true;}
    if(filled(right+1,right+1,top-1,bottom+1)){right++;grown=true;}
  }
  return {x:left,y:top,width:right-left+1,height:bottom-top+1};
}
export function oneCell(selection) {
  const s=selection.current;
  return !!s && !selection.columns.length && !selection.rows.length && !s.rangeStack?.length && s.range.width===1 && s.range.height===1;
}

// The workbook reader only returns autoFilter for a verified StatsDirect
// filter. Do not restore it if the span data and its stated scope disagree.
// In particular, missing manual exclusions never mean "unhide everything".
function consistent(store,filter) {
  const {range,column,header,mode,query,previousSpans:prior}=filter;
  if (!range || header!==true || typeof query!=='string' || !Array.isArray(prior)) return false;
  const {x,y,width,height}=range;
  if (![x,y,width,height,column].every(Number.isSafeInteger) || x<0 || y<0 || height<2 || width<1 ||
      x+width>MAX_COLS || y+height>MAX_ROWS || column<x || column>=x+width ||
      !(query ? ['equals','contains'] : ['blank','nonblank']).includes(mode)) return false;
  const now=hiddenAxes(store);
  if (now.columns.hidden(column) || filterSaveProblem({autoFilter:filter,hiddenSpans:store.hiddenSpans})) return false;
  for (const span of prior) {
    if (!span || (span.columns!==undefined && typeof span.columns!=='boolean') ||
        !Number.isSafeInteger(span.first) || !Number.isSafeInteger(span.last) || span.first<0 || span.last<span.first ||
        span.last>=(span.columns?MAX_COLS:MAX_ROWS) || (span.columns?now.columns:now.rows).count(span.first,span.last)) return false;
  }
  // Every original exclusion still applies. Only the selected rows below
  // the heading may have gained new exclusions.
  const before=hiddenAxes({hiddenSpans:prior});
  return before.rows.count(y+1,y+height-1)>0 && before.columns.count(0,MAX_COLS-1)===now.columns.count(0,MAX_COLS-1) &&
    before.rows.count(0,y)===now.rows.count(0,y) &&
    before.rows.count(y+height,MAX_ROWS-1)===now.rows.count(y+height,MAX_ROWS-1);
}
export function loadFilter(store,sheet) {
  const invalid=sheet.autoFilter!=null && (sheet.filterBlocked || !consistent(store,sheet.autoFilter));
  store.filterBlocked=invalid || !!sheet.filterBlocked;
  store.filterRowsBlocked=invalid || (store.filterBlocked && sheet.filterRowsBlocked!==false);
  store.autoFilter=store.filterBlocked ? null : sheet.autoFilter ?? null;
  store.initialFilter=store.autoFilter;
  // The reader sizes a sheet by values, not by blank cells in a filter.
  // Keep a verified range reachable even after its final column was cleared.
  if (store.autoFilter) {
    const {x,y,width,height}=store.autoFilter.range;
    if (x+width>store.columns.length) store.growColumns(x+width);
    store.rows=Math.max(store.rows,y+height);
  }
}
