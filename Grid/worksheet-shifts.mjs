// Physical coordinates are zero based. An inserted address belongs to its
// operation object, so deleting it and inserting another cannot revive a link.
import {MAX_ROWS, MAX_COLS, Column, columnName} from './store.mjs';

const reverse = {insertRows:'deleteRows',deleteRows:'insertRows',insertColumns:'deleteColumns',
  deleteColumns:'insertColumns',up:'down',down:'up',right:'left',left:'right'};
const invert = op=>({...op,kind:reverse[op.kind]});
export const legacyShift = ({col,count})=>({kind:'insertColumns',col,row:0,width:count,height:1});
function dimensions({kind,col,row,width,height}) {
  const vertical=['insertRows','deleteRows','down','up'].includes(kind);
  const whole=kind.startsWith('insert')||kind.startsWith('delete');
  const add=kind.startsWith('insert')||kind==='down'||kind==='right';
  return {vertical,whole,add,at:vertical?row:col,n:vertical?height:width,
    cross:whole?0:vertical?col:row,end:whole?vertical?MAX_COLS:MAX_ROWS:vertical?col+width:row+height};
}
function move(i,d) {
  if (i<d.at) return i;
  if (d.add) return i+d.n >= (d.vertical?MAX_ROWS:MAX_COLS) ? -1 : i+d.n;
  return i<d.at+d.n?-1:i-d.n;
}
function address(c,r,d) {
  const other=d.vertical?c:r;
  if (other<d.cross || other>=d.end) return [c,r];
  const pos=move(d.vertical?r:c,d);
  return pos<0?null:d.vertical?[c,pos]:[pos,r];
}
export function cellOrigin(sheet,c,r) {
  for (let i=sheet.store.shifts.length-1;i>=0;i--) {
    const insertion=sheet.store.shifts[i], old=address(c,r,dimensions(invert(insertion)));
    if (!old) return {sheet,c,r,insertion};
    [c,r]=old;
  }
  return {sheet,c,r,insertion:null};
}
export function resolveOrigin(anchor) {
  const {sheet,insertion}=anchor, changes=sheet.store.shifts;
  const step=insertion?changes.indexOf(insertion):-1;
  if (insertion && step<0) return null;
  let {c,r}=anchor;
  for(let i=step+1;i<changes.length;i++) {
    const next=address(c,r,dimensions(changes[i]));
    if (!next) return null;
    [c,r]=next;
  }
  return {sheet,c,row:r+1};
}

function shiftedSpans(spans,d) {
  if (!d.whole) return spans;
  const out=[], end=(d.vertical?MAX_ROWS:MAX_COLS)-1;
  for(const s of spans) {
    if (!!s.columns===d.vertical || s.last<d.at) { out.push(s);continue; }
    // As in Excel, a hidden run that reaches the last row or column goes on reaching it.
    if (!d.add && s.last===end && s.first<end) {
      if (s.first<d.at || end>=d.at+d.n) out.push({...s,first:s.first<d.at?s.first:Math.max(d.at,s.first-d.n)});
      continue;
    }
    if (s.first<d.at) out.push({...s,last:d.at-1});
    const first=move(Math.max(s.first,d.at+(d.add?0:d.n)),d);
    const last=move(s.last,d);
    if(first>=0 && (last>=first || d.add))out.push({...s,first,last:last<0?end:last});
  }
  return out;
}
function shiftedRegions(regions,d,legacy=false,merge=false) {
  const start=d.vertical?'firstRow':'firstColumn', end=d.vertical?'lastRow':'lastColumn';
  return regions.flatMap(region=>{
    const low=d.vertical?region.firstColumn:region.firstRow,high=d.vertical?region.lastColumn:region.lastRow;
    if(low>=d.end || high<d.cross || region[end]<d.at)return [region];
    if (legacy && merge && region[start]<d.at) {
      if (region[end]+d.n>=MAX_COLS) throw new Error('No room to insert through merged cells.');
      return [{...region,[end]:region[end]+d.n}];
    }
    if (legacy && region[start]<d.at) return [{...region,[end]:d.at-1},{...region,[start]:d.at+d.n,[end]:region[end]+d.n}];
    const inside=low>=d.cross && high<d.end;
    // Cells that are deleted all together take their merge, or their array formula, with them.
    if(!d.add && inside && region[start]>=d.at && region[end]<d.at+d.n) return [];
    // Whole rows and columns stretch and shrink merged cells, as in Excel (WorkbookInsert.cs, AdjustFeatures).
    if(merge && d.whole) {
      const first=region[start]<d.at?region[start]:d.add?region[start]+d.n:Math.max(d.at,region[start]-d.n);
      const last=d.add?region[end]+d.n:region[end]<d.at+d.n?d.at-1:region[end]-d.n;
      if(last>=(d.vertical?MAX_ROWS:MAX_COLS)) throw new Error('No room to insert through merged cells.');
      return first===last && low===high?[]:[{...region,[start]:first,[end]:last}];
    }
    if(!inside || region[start]<d.at || move(region[start],d)<0 || move(region[end],d)<0)
      throw new Error(merge?'This would split merged cells. Unmerge them in Excel first.'
        :'This would split the results of an array formula or data table. Make this change in Excel.');
    return [{...region,[start]:move(region[start],d),[end]:move(region[end],d)}];
  });
}

// Copy contiguous portions of the sparse typed chunks. Only a single output
// column is built at a time. Blank spans allocate no additional chunks.
function copy(source,first,end,delta,target) {
  if (!source || end<=first) return;
  for (const [key,chunk] of source.chunks) {
    const size=chunk.kind.length, base=key*size;
    for(let row=Math.max(first,base), stop=Math.min(base+size,end);row<stop;) {
      const dest=row+delta, offset=dest%size, length=Math.min(stop-row,size-offset), into=target.chunk(dest,true);
      for(const key of ['kind','flags','num']) into[key].set(chunk[key].subarray(row-base,row-base+length),offset);
      for(let i=row-base;i<row-base+length;i++) if(chunk.kind[i]) target.count++;
      row+=length;
    }
  }
  for (const kind of ['text','formula','extra']) for(const [r,value] of source[kind])
    if (r>=first && r<end) target[kind].set(r+delta,value);
  target.maxDirty=true;
}
function columnBytes(col) {
  let total=0;
  for(const ch of col.chunks.values()) total+=ch.kind.byteLength+ch.num.byteLength+ch.flags.byteLength;
  for(const key of ['text','formula','extra']) for(const v of col[key].values()) total+=48+2*(typeof v==='string'?v.length:JSON.stringify(v).length);
  return total;
}
function hasContent(col,start,end) {
  if (!col) return false;
  if(start===0 && end===MAX_ROWS)return !!(col.count||col.extra.size||col.formula.size||col.rMetadata||col.displayWidth);
  if (col.used()>start && col.used()<=end) return true;
  for (const [k,ch] of col.chunks) {
    const base=k*ch.kind.length;
    for(let i=Math.max(0,start-base);i<Math.min(end-base,ch.kind.length);i++) if(ch.kind[i])return true;
  }
  for(const map of [col.extra,col.formula])for(const r of map.keys())if(r>=start&&r<end)return true;
  return false;
}
function movedKey(key,d) {
  const [col,row]=key.split(',').map(Number), next=address(col,row,d);
  return next && next.join(',');
}
function moveMap(map,d,originals=false) {
  const out=new Map();
  for(const [key,value] of map) {
    const next=movedKey(key,d);
    if(next!==null) {
      if(originals) {
        const [col,row]=next.split(',').map(Number);
        out.set(next,{...value,col,row});
      } else out.set(next,value);
    }
  }
  return out;
}
const cellMaps=['formats','comments','initialFormats','initialComments','hyperlinks','initialHyperlinks'];
// A step retains a second map of physical positions while sharing the
// immutable values. Include both the persisted and edited lookup tables.
export function retainedLayoutBytes(store) {
  let bytes=256+64*(store.hiddenSpans.length+store.mergedRegions.length+store.formulaRegions.length);
  for(const key of cellMaps) bytes+=store[key].size*96;
  return bytes+(store.widths.size+store.initialWidths.size)*48;
}
export function projectedMerges(regions,inserts) {
  for (const insert of inserts) regions=shiftedRegions(regions,dimensions(legacyShift(insert)),true,true);
  return regions;
}
// As in Excel, a new column takes the width and the look of the column on its left. The writer does the same to the file
// (InsertColumnStyles and InsertedCellStyles in FullEngine/WorkbookStructures.cs), so only what this session changed on the left is
// saved for the new column. It takes no number format, which would turn 45 typed beside a column of dates into a date.
const MAX_LOOKS=262144;
function inheritLeft(store,attrs,d) {
  const left=d.at-1, first=d.at, end=Math.min(MAX_COLS,d.at+d.n);
  for(const key of ['widths','initialWidths']) {
    const width=store[key].get(left);
    if(width>0)for(let col=first;col<end;col++)attrs[key].set(col,width);
  }
  const looks=new Map(), cells={};
  for(const key of ['formats','initialFormats']) {
    cells[key]=[];
    for(const [cell,format] of store[key]) {
      const [col,row]=cell.split(',').map(Number);
      if(col!==left)continue;
      if(!looks.has(format)) {
        const {numberFormat:_,...look}=format;
        looks.set(format,Object.keys(look).length?look:null);
      }
      if(looks.get(format))cells[key].push([row,looks.get(format)]);
    }
    if(cells[key].length*(end-first)>MAX_LOOKS)return; // Many wide insertions beside a long formatted column: left to the file.
  }
  for(const key in cells)for(const [row,look] of cells[key])for(let col=first;col<end;col++)attrs[key].set(col+','+row,look);
}
function layout(store,d,legacy) {
  // Both worksheet commands and analysis output shift these pending edits.
  // An empty cell may still carry an unsaved clear, comment or format.
  if (d.add) {
    for(const key of store.originals.keys()) if(!movedKey(key,d))
      throw new Error('No room to insert. This would move edited cells past the last row or column.');
    for(const k of cellMaps)for(const key of store[k].keys()) if(!movedKey(key,d))
      throw new Error('No room to insert. This would remove formatting or comments.');
  }
  const attrs={hiddenSpans:shiftedSpans(store.hiddenSpans,d),
    formulaRegions:shiftedRegions(store.formulaRegions,d,legacy),
    mergedRegions:shiftedRegions(store.mergedRegions,d,legacy,true)};
  if(d.whole) {
    const key=d.vertical?'row':'col',limit=d.vertical?MAX_ROWS:MAX_COLS;
    for(const name of ['freeze','initialFreeze']) {
      const split=store[name]?.[key]??0;
      if(split<=d.at)continue;
      const shifted=d.add?split+d.n:Math.max(d.at,split-d.n);
      if(shifted>=limit)throw new Error('Unfreeze the worksheet before inserting that many cells.');
      attrs[name]={...store[name],[key]:shifted};
    }
  }
  for(const k of cellMaps) attrs[k]=moveMap(store[k],d);
  if (!d.add && (attrs.hyperlinks.size!==store.hyperlinks.size || attrs.initialHyperlinks.size!==store.initialHyperlinks.size)) {
    // The writer applies shifts before sort moves. If deletion removes a hyperlink at only one
    // of those two positions, applying it now would discard a different record's target.
    const kept=new Set(attrs.initialHyperlinks.values());
    if (kept.size!==attrs.hyperlinks.size || [...attrs.hyperlinks.values()].some(id=>!kept.has(id)))
      throw new Error('This deletion would separate a sorted hyperlink from its cell. Save and reopen the workbook first.');
  }
  if(d.whole&&!d.vertical) {
    for(const key of ['widths','initialWidths']) {
      attrs[key]=new Map();
      for(const [col,width] of store[key]) {
        const dest=move(col,d);
        if(dest>=0)attrs[key].set(dest,width);
        // Excel can extend one width through XFD. Clipping an unchanged
        // tail is harmless only when it still has the same width.
        else if(d.add && (col-d.n<d.at || store[key].get(col-d.n)!==width || store.initialWidths.get(col)!==width))
          throw new Error('No room to insert. This would remove column widths.');
      }
    }
    if(d.add && d.at)inheritLeft(store,attrs,d);
  }
  return attrs;
}
export function trackLegacy(store,ins,forward) {
  if(forward) {
    const op=legacyShift(ins), next=layout(store,dimensions(op),true);
    const prior=Object.fromEntries(Object.keys(next).map(key=>[key,store[key]]));
    Object.defineProperty(ins,'layout',{value:prior,configurable:true});
    if(!ins.shift)Object.defineProperty(ins,'shift',{value:Object.defineProperty(op,'analysis',{value:true})});
    store.shifts.push(ins.shift);
    Object.assign(store,next);
  } else {
    Object.assign(store,ins.layout);
    store.shifts.pop();
  }
  store.formulaIndex=null;
}
// A partial shift changes the cells but leaves the hidden axis in place.
// Do not pull a previously hidden identifier or observation into view.
export function checkShiftVisibility(store,op) {
  const d=dimensions(op);
  if (!d.whole && store.hiddenSpans.some(s=>!!s.columns!==d.vertical && s.last>=d.at))
    throw new Error(d.vertical
      ? 'This shift crosses hidden rows. Unhide them first or move entire rows.'
      : 'This shift crosses hidden columns. Unhide them first or move entire columns.');
}
function check(store,d) {
  const {vertical,add,at,n,cross,end}=d;
  if (store.autoFilter) throw new Error('Remove AutoFilter before changing the shape of the sheet.');
  if (store.cols.some(col=>col.rMetadata)) throw new Error('Save a copy in Excel format and reopen it before shifting an R table.');
  for(let c=vertical?cross:at;c<Math.min(store.cols.length,vertical?end:MAX_COLS);c++) {
    const col=store.cols[c];
    const overflow=add && (vertical?hasContent(col,MAX_ROWS-n,MAX_ROWS):c>=MAX_COLS-n&&hasContent(col,cross,end));
    if(overflow) throw new Error('No room to insert. This would move data past the last row or column.');
  }
}
function moveColumns(store,d,removed) {
  const {vertical,whole,add,at,n,cross,end}=d;
  if(whole&&!vertical) {
    if(add) {
      while(store.cols.length<at)store.cols.push(new Column());
      store.cols.splice(at,0,...Array.from({length:n},(_,i)=>removed?.get(at+i)??new Column()));
      store.cols.length=Math.min(store.cols.length,MAX_COLS);
    } else store.cols.splice(at,n);
    return;
  }
  const extent=store.cols.length;
  const shift=add?n:-n;
  const last=vertical?Math.min(end,extent):Math.min(MAX_COLS,extent+(add?n:0));
  for(let j=vertical?cross:at;j<last;j++) {
    const c=vertical||!add?j:last-1-(j-at);
    const old=store.cols[c], out=new Column();
    if (old) out.displayWidth=old.displayWidth;
    if(vertical) {
      copy(old,0,at,0,out);
      if(add)copy(removed?.get(c),at,at+n,0,out);
      copy(old,at+(add?0:n),add?MAX_ROWS-n:MAX_ROWS,shift,out);
    } else {
      copy(old,0,cross,0,out);
      copy(add && c<at+n?removed?.get(c):store.cols[c-shift],cross,end,0,out);
      copy(old,end,MAX_ROWS,0,out);
    }
    store.col(c);
    store.cols[c]=out;
  }
}
// filled: the formulas that calculated columns of an Excel table give the new rows, as the engine found them when it checked the
// change: [{col,row,count,formulas}]. Those cells are formula cells at once, as in Excel, without a result until Excel works it out.
export function shiftStep(store,op,filled=[]) {
  const d=dimensions(op);
  checkShiftVisibility(store,op);
  check(store,d);
  const next=layout(store,d,false);
  const prior=Object.fromEntries(Object.keys(next).map(key=>[key,store[key]]));
  const oldExtent=store.cols.length,oldRows=store.rows,oldColumns=store.columns.slice(),oldCSV=store.csvRows;
  const removed=new Map(), removedOriginals=new Map();
  let bytes=oldColumns.length*16+retainedLayoutBytes(store);
  if(!d.add) {
    for(let c=d.vertical?d.cross:d.at;c<Math.min(store.cols.length,d.vertical?d.end:d.at+d.n);c++) {
      let cut;
      if(d.whole && !d.vertical)cut=store.cols[c];
      else {
        cut=new Column();
        const lo=d.vertical?d.at:d.cross,hi=d.vertical?lo+d.n:d.end;
        copy(store.cols[c],lo,hi,0,cut);
      }
      if (cut.chunks.size || cut.formula.size || cut.extra.size || cut.displayWidth) removed.set(c,cut);
      bytes+=columnBytes(cut);
      if(bytes>256*1024*1024)throw new Error('This deletion is too large to undo. Select a smaller range.');
    }
    for(const [key,value] of store.originals)if(!movedKey(key,d))removedOriginals.set(key,value);
    bytes+=removedOriginals.size*96;
  }
  for(const {formulas,count} of filled)bytes+=formulas?.reduce((n,text)=>n+48+2*text.length,0)??count*48;
  function update(forward) {
    const direction=forward?d:dimensions(invert(op));
    moveColumns(store,direction,forward?undefined:removed);
    if(forward)for(const {col,row,count,formulas} of filled) {
      store.col(col);
      for(let i=0;i<count;i++)store.cols[col].formula.set(row+i,formulas?.[i]??'=');
    }
    // The inverse of a partial move left allocates cells to the right.
    // Trim only extra empty columns, preserving sparse columns added by later edits.
    if (!forward) while (store.cols.length>oldExtent && !hasContent(store.cols.at(-1),0,MAX_ROWS)) store.cols.pop();
    store.originals=moveMap(store.originals,direction,true);
    if(!forward)for(const [key,value] of removedOriginals)store.originals.set(key,value);
    Object.assign(store,forward?next:prior);
    store.formulaIndex=null;
    if(forward)store.shifts.push(op);else store.shifts.pop();
    store.rows=forward && d.vertical && d.add?Math.min(MAX_ROWS,oldRows+d.n):oldRows;
    store.csvRows=oldCSV;
    if(forward && d.whole && d.vertical && d.at<oldCSV)store.csvRows=d.add?Math.min(MAX_ROWS,oldCSV+d.n):Math.max(d.at,oldCSV-d.n);
    const count=forward && !d.vertical && d.add?Math.min(MAX_COLS,oldColumns.length+d.n):oldColumns.length;
    store.columns=forward?Array.from({length:count},(_,i)=>columnName(i)):oldColumns.slice();
  }
  return {bytes,redo:()=>update(true),undo:()=>update(false)};
}
