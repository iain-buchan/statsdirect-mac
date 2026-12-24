import {GridStore, MAX_ROWS, MAX_COLS, columnName} from './store.mjs';
import {hiddenAxes} from './analysis-visibility.mjs';
import {worksheetAreas} from './worksheet-selection-policy.mjs';

// Physical ranges used by editing commands, including a single cursor. Unlike an
// analysis, a selection on both sides of a gap also selects the hidden interval.
function runs(set) {
  if (!set?.length) return [];
  if (typeof set.first === 'function' && set.last()-set.first()+1 === set.length) return [[set.first(),set.last()]];
  const result=[];
  for (const item of set.toArray?.() ?? set) {
    if (result.at(-1)?.[1] === item-1) result.at(-1)[1] = item;
    else result.push([item,item]);
  }
  return result;
}
function areas(selection) {
  return [...worksheetAreas(selection),
    ...runs(selection.rows).map(([a,b])=>({x:0,y:a,width:MAX_COLS,height:b-a+1})),
    ...runs(selection.columns).map(([a,b])=>({x:a,y:0,width:b-a+1,height:MAX_ROWS}))];
}
function union(spans) {
  const result=[];
  for (const {columns,first,last} of spans.sort((a,b)=>Number(!!a.columns)-Number(!!b.columns)||a.first-b.first)) {
    const prev=result.at(-1);
    if (prev && prev.columns===!!columns && first<=prev.last+1) prev.last=Math.max(prev.last,last);
    else result.push({columns:!!columns,first,last});
  }
  return result;
}
function visibility(store, selection, columns, hide) {
  const size=columns?store.columns.length:store.rows;
  const spans=union([...store.hiddenSpans]);
  const selected=union(areas(selection).map(({x,y,width,height}) =>
    ({columns,first:columns?x:y,last:columns?x+width-1:y+height-1})));
  if (!selected.length) throw new Error('Select the rows or columns first.');
  const previous=store.hiddenSpans;
  let next;
  if (hide) {
    next=union([...spans,...selected]);
    if (next.some(s=>s.columns===columns && s.first===0 && s.last>=size-1))
      throw new Error('Leave at least one row and one column visible.');
  } else {
    // A boundary row or column can be selected only on its visible side.
    if (selected.length===1 && selected[0].first===selected[0].last) {
      const chosen=selected[0];
      for (const s of spans) if (s.columns===columns) {
        if (s.last===chosen.first-1) chosen.first=s.first;
        if (s.first===chosen.last+1) chosen.last=s.last;
      }
    }
    next=spans.flatMap(s=>{
      if (s.columns!==columns) return [s];
      const out=[];
      let start=s.first;
      for(const cut of selected) {
        if(cut.last<start)continue;
        if(cut.first>s.last)break;
        if(start<cut.first)out.push({...s,first:start,last:cut.first-1});
        start=cut.last+1;
      }
      if(start<=s.last)out.push({...s,first:start});
      return out;
    });
  }
  if (JSON.stringify(spans)===JSON.stringify(next)) return {changed:false,message:'Select the cells on either side of the hidden rows or columns.'};
  const changed=store.change(()=>{store.hiddenSpans=next;},()=>{store.hiddenSpans=previous;},64*(next.length+previous.length));
  const axes=hiddenAxes(store), [c,r]=selection.current?.cell ?? [0,0];
  function nearest(axis,i,limit) { const a=axis.next(i);return a<limit?a:axis.previous(limit-1); }
  return {changed, cell:[nearest(axes.columns,c,store.columns.length),nearest(axes.rows,r,store.rows)]};
}
export function prepareShift() {throw new Error('This worksheet cannot be shifted.');}
export function worksheetAction(workbook,sheetIndex,selection,command,options={}) {
  const sheet=workbook.sheets[sheetIndex], store=sheet?.store;
  if (!store || sheet.hidden) throw new Error('Select a visible worksheet.');
  if(command==='inspect')return {settings:{...store.settings},freeze:store.freeze};
  if (store.locked) throw new Error('This worksheet is locked.');
  switch(command) {
    case 'hideRows': case 'unhideRows': case 'hideColumns': case 'unhideColumns':
      return visibility(store,selection,command.endsWith('Columns'),command.startsWith('hide'));
    default: throw new Error('This command is not available for the current selection.');
  }
}
