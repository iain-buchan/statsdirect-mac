import {capitals,formulaTranslator} from './formula-entry.mjs';
import {requireFilterAccess} from './worksheet-filter.mjs';
import {sortAction, replaceAction} from './worksheet-edits.mjs';
import {appearanceAction} from './worksheet-appearance.mjs';
import {MAX_ROWS, MAX_COLS, columnName,editHistory} from './store.mjs';
import {WorkbookStore} from './workbook.mjs';
import {shiftStep,checkShiftVisibility,checkSpillShift} from './worksheet-shifts.mjs';
import {layoutEdit} from './worksheet-layout.mjs';
import {hiddenAxes} from './analysis-visibility.mjs';
import {copiedFormat} from './worksheet-clipboard.mjs';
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
  const before=hiddenAxes(store), [c,r]=selection.current?.cell ?? [0,0];
  const changed=store.change(()=>{store.hiddenSpans=next;},()=>{store.hiddenSpans=previous;},64*(next.length+previous.length));
  // As in Excel, what was selected stays selected when rows or columns come into view, so that Sort can follow Unhide. A cursor in
  // cells that are hidden goes to the nearest cell in view.
  if (!hide && !(selection.current && (before.columns.hidden(c) || before.rows.hidden(r)))) return {changed};
  const axes=hiddenAxes(store);
  function nearest(axis,i,limit) { const a=axis.next(i);return a<limit?a:axis.previous(limit-1); }
  return {changed, cell:[nearest(axes.columns,c,store.columns.length),nearest(axes.rows,r,store.rows)]};
}
const tabs=['insertSheet','deleteSheet','renameSheet'];
const shifts=['insertRow','insertColumn','insertCells','deleteRow','deleteColumn','deleteSpecial'];
function shape(selection,command,options) {
  const ranges=areas(selection);
  if (ranges.length!==1) throw new Error('Select one rectangular range.');
  const [{x:col,y:row,width,height}]=ranges;
  if(![col,row,width,height].every(Number.isSafeInteger)||col<0||row<0||width<1||height<1||
      col+width>MAX_COLS||row+height>MAX_ROWS) throw new Error('Choose a valid worksheet range.');
  const direction=options.direction;
  const kind={insertRow:'insertRows',insertColumn:'insertColumns',deleteRow:'deleteRows',deleteColumn:'deleteColumns',
    insertCells:{row:'insertRows',column:'insertColumns',down:'down',right:'right'}[direction],
    deleteSpecial:{row:'deleteRows',column:'deleteColumns',up:'up',left:'left'}[direction]}[command];
  if(typeof kind!=='string')throw new Error('Choose a shift direction.');
  if (height===MAX_ROWS && (kind==='insertRows'||kind==='down'))
    throw new Error("You cannot insert an entire worksheet's height of blank rows. Please select fewer rows.");
  if (width===MAX_COLS && (kind==='insertColumns'||kind==='right'))
    throw new Error("You cannot insert an entire worksheet's width of blank columns. Please select fewer columns.");
  return {kind,col,row,width,height};
}
// Excel takes some names for one, such as m² and m2 on the Mac and æ and ae on Windows, and changes the formulas of a workbook that has both. The same rule as in
// FullEngine/WorkbookTabs.cs, CheckTabNames.
export function foldedName(name) {
  return Array.from(name.replaceAll('㋊','㋉').normalize('NFKD').replace(/\p{Default_Ignorable_Code_Point}/gu,'').replaceAll('ẞ','ß'),
    ch=>/[\u3041-\u3096\u309D\u309E]/.test(ch) ? String.fromCharCode(ch.charCodeAt(0)+0x60) : /[ı\u0345]/.test(ch) ? ch : signOnWindows(ch) ?? ch.toUpperCase().toLowerCase()).join('')
    .replaceAll('æ','ae').replaceAll('œ','oe').replaceAll('þ','th');
}
// What Windows takes for one besides (SignOnWindows there): digits in circles, the last forms of Hebrew letters, long arrows, and all signs that are newer than its
// table, such as ⚽ and ⚾, ➕ and ➖, ₽ and ₿.
const newerSign=/[\u058F\u20B6-\u20B8\u20BB-\u20C0\u23F4-\u23FF\u26BD-\u26BF\u2700\u2795-\u2797\u27B0\u27BF\u2B4D-\u2B4F\u2B5A-\u2B73\u2B76-\u2B95\u2B97-\u2BFF]/;
function signOnWindows(ch) {
  const c=ch.codePointAt(0), first=[0x2776,0x2780,0x278A].find(x=>c>=x&&c<x+9);
  if(first)return String(c-first+1);
  if('ךםןףץ'.includes(ch))return String.fromCharCode(c+1);
  if(newerSign.test(ch))return '\uFFFF';
  return {0x24FF:'0',0x2793:'10',0x5F0:'\u05D5\u05D5',0x5F1:'\u05D5\u05D9',0x5F2:'\u05D9\u05D9',0x27F1:'\u27F0',0x27F9:'\u27F8',0x27FA:'\u27F8',0x27FD:'\u27F8'}[c];
}
function tabChange(workbook,index,command,options) {
  if(workbook.structureProtected)throw new Error('The workbook structure is protected. Unlock it in Excel first.');
  const sheet=workbook.sheets[index];
  if(sheet.store.locked)throw new Error('This worksheet is locked.');
  if(sheet.store.autoFilter)throw new Error('Remove AutoFilter before changing worksheets.');
  const sheets=workbook.sheets.slice();
  if(command==='deleteSheet') {
    if(options.confirmed!==true)throw new Error('Confirm deletion of the current worksheet.');
    if(sheets.filter(s=>!s.hidden).length<2)throw new Error('Keep at least one visible worksheet.');
    sheets.splice(index,1);
    return {sheets};
  }
  const same=(a,b)=>capitals(a.normalize('NFC'))===capitals(b.normalize('NFC'));
  const oneName=(a,b)=>foldedName(a)===foldedName(b);
  const exists=name=>sheets.find(s=>(same(name,s.name)||oneName(name,s.name))&&(command==='insertSheet'||s!==sheet));
  if(command==='insertSheet') {
    let i=1;
    while (exists('Sheet '+i))i++;
    const added=new WorkbookStore().sheets[0];
    added.name='Sheet '+i;
    sheets.splice(index,0,added);
    return {sheets,added};
  }
  const name=options.name, other=typeof name==='string'&&exists(name);
  if(typeof name!=='string'||!name.trim()||name.length>31||/[\[\]:*?\/\\\x00-\x1F]|^'|'$/.test(name)||other&&same(name,other.name))
    throw new Error('Use a unique worksheet name of 1 to 31 characters without brackets, colons, asterisks, question marks or slashes.');
  if(other)throw new Error(`Use another name: Excel may take ${name} and ${other.name} for the same worksheet name.`);
  return {sheets,name};
}
function editTabs(workbook,index,command,options) {
  const sheet=workbook.sheets[index],store=sheet.store;
  const {sheets,added,name}=tabChange(workbook,index,command,options);
  if(command==='deleteSheet') {
    workbook.beforeRewording();
    // An old composite step may point to the removed sheet. It is unsafe to
    // replay any part of it or to allow Undo to resurrect a deleted sheet.
    for(const item of workbook.sheets) {
      item.store.undoStack=[];item.store.redoStack=[];item.store.undoBytes=0;
    }
    workbook.sheets=sheets;
    workbook.sheetRemoved(sheet.sourceName??sheet.name,sheets);
    workbook.reworded(null);
    // The formula session is told that this worksheet is gone for good, not taken out by an Undo.
    workbook.session?.sheetDeleted(store);
    editHistory.edited=++editHistory.steps;
    const next=sheets.findIndex((s,i)=>i>=index&&!s.hidden);
    return {changed:true,sheetIndex:next<0?sheets.findLastIndex(s=>!s.hidden):next};
  }
  if(added) {
    const old=workbook.sheets;
    return {changed:store.change(()=>{workbook.sheets=sheets;},()=>{workbook.sheets=old;},sheets.length*16,()=>!added.store.locked),sheetIndex:index};
  }
  const previous=sheet.name,renamed=sheet.renamed;
  return {changed:name!==previous && store.change(()=>{sheet.name=name;sheet.renamed=true;},
    ()=>{sheet.name=previous;sheet.renamed=renamed;},128,undefined,false,undefined,true)};
}
export function prepareShift(workbook,index,selection,command,options={}) {
  const sheet=workbook.sheets[index];
  if(!sheet||sheet.hidden||sheet.store.locked)throw new Error('Choose an unlocked worksheet.');
  const change=tabs.includes(command)?tabChange(workbook,index,command,options):null;
  const sheets=change?.sheets??workbook.sheets;
  const worksheetEdits=sheets.map(s=>layoutEdit(s));
  if(change?.name)worksheetEdits[index].name=change.name;
  if(!change) {
    const op=shape(selection,command,options);
    checkShiftVisibility(sheet.store,op);
    checkSpillShift(sheet.store,op);
    if(sheet.sourceName)worksheetEdits[index].shifts=[...sheet.store.shifts,op];
  }
  const inserts=sheets.map((s,i)=>({name:worksheetEdits[i].name,
    inserts:s.sourceName?s.store.inserts.map(({col,count})=>({col,count})):[]})).filter(s=>s.inserts.length);
  return {worksheetEdits,inserts};
}
function physicalGaps(store,selection) {
  const axes=hiddenAxes(store);
  return areas(selection).some(({x,y,width,height})=>
    axes.columns.intersects(x,x+width-1)||axes.rows.intersects(y,y+height-1));
}
function clearCells(store,selection,options) {
  const blocks=areas(selection), batches=[];
  if (options.confirmed!==true && physicalGaps(store,selection))
    throw new Error('The selected block includes hidden cells. Confirm before editing them.');
  if (!blocks.length)throw new Error('Select one range.');
  let edits=0;
  for(const {x,y,width,height} of blocks) for(let c=x;c<Math.min(x+width,store.columns.length);c++) {
    // Clear has no source cell. Keep the current typing rule, just as for Delete.
    const batch={col:c,rows:[],nums:[],texts:new Map()};
    store.cols[c]?.forEach((r,text)=>{
      if(r<y || r>=y+height || text==='' && !store.formula(c,r))return;
      if(++edits>4_000_000)throw new Error('Edit a smaller range at a time.');
      batch.texts.set(batch.rows.length,'');
      batch.rows.push(r);batch.nums.push(NaN);
    });
    if(batch.rows.length)batches.push(batch);
  }
  // As with the Delete key, a merged cell can be cleared, and so can a formula that can be changed here (GridStore.applyBatches).
  return {changed:store.applyBatches(batches,store.rows,store.columns.length,[],null,false,true)};
}
// Copies the first selected row down, or the first column to the right: each value with its format, but not its comment. With one row
// or column selected, the cells above or to the left of it are copied into it, as in Excel and StatsDirect for Windows.
function fill(store,selection,down,options) {
  const blocks=areas(selection);
  if (options.confirmed!==true && physicalGaps(store,selection))
    throw new Error('The selected block includes hidden cells. Confirm before editing them.');
  if (blocks.length!==1)throw new Error('Select one range.');
  let [{x,y,width,height}]=blocks;
  const right=Math.min(x+width,store.columns.length),bottom=Math.min(y+height,store.rows), axes=hiddenAxes(store);
  if (down?bottom-y===1:right-x===1) {
    if (down?y===0:x===0) return {changed:false,message:down?'There is no row above to fill from.':'There is no column to the left to fill from.'};
    if (down) y--; else x--;
  }
  if (down?axes.rows.hidden(y):axes.columns.hidden(x))
    throw new Error('The fill source is hidden. Select a visible starting cell.');
  // A spill may extend away from the fill (for example, filling SEQUENCE down
  // the next column by copying its anchor to the right). Never write into a child.
  for (const m of store.mergedRegions)
    if(m.firstRow<bottom && m.lastRow>=y && m.firstColumn<right && m.lastColumn>=x)
      throw new Error('This would change merged cells or formula results. Make the change in Excel.');
  if ((right-x)*(bottom-y)>4_000_000)throw new Error('Fill a smaller range at a time.');
  const batches=[], formats=[], copies=new Map(), sources=new Map();
  const sheets=store.formulaSheetNames?.();
  let bytes=0, formulaBytes=0;
  for(let c=down?x:x+1;c<right;c++) {
    const batch={col:c,rows:[],nums:[],texts:new Map(),kinds:[]};
    for(let r=down?y+1:y;r<bottom;r++) {
      const from=down?[c,y]:[x,r], key=c+','+r;
      if(store.readOnly(c,r) && !store.replaceable(c,r))throw new Error(store.protectedFormula(c,r));
      if(store.readOnly(...from)) {
        const index=down ? c : r;
        let source=sources.get(index);
        if(!source) {
          store.checkCopySource(...from);
          if (store.localCalculation && store.formulasStale) throw Error('Wait for recalculation before filling formulas.');
          const body=store.editableExpression(...from);
          if(body===null)throw new Error(store.protectedFormula(...from));
          source={move:formulaTranslator(body,sheets,store.formulaNames),dynamic:!!store.dynamicAnchor(...from)};
          sources.set(index,source);
        }
        if(copies.size>=100000)throw new Error('Fill a smaller range of formulas at a time.');
        const body=source.move(r-from[1],c-from[0]);
        formulaBytes+=2*body.length;
        if(formulaBytes>256*1024*1024)throw new Error('Fill a smaller range at a time.');
        copies.set(key,{body,dynamic:source.dynamic});
        batch.kinds.push('blank');batch.nums.push(NaN);
      } else {
        if(store.formulaUnavailable(...from))throw Error(store.whyUnusable(...from) || 'A formula may fill the source cell.');
        batch.texts.set(batch.rows.length,store.get(...from));
        batch.kinds.push(store.kind(...from));batch.nums.push(store.serialAt(...from));
      }
      batch.rows.push(r);
      if (store.stylesOmitted) continue;
      const previous=store.formats.get(key), value=copiedFormat(store,key,store.formats.get(from.join(',')));
      if (previous===value) continue;
      formats.push([key,previous,value]);
      bytes+=128+2*JSON.stringify([previous,value]).length;
      if (bytes>256*1024*1024)throw new Error('Fill a smaller range at a time.');
    }
    batches.push(batch);
  }
  const replay=side=>{
    for (const f of formats) if (f[side]===undefined) store.formats.delete(f[0]); else store.formats.set(f[0],f[side]);
  };
  return {changed:store.applyBatches(batches,store.rows,store.columns.length,[],
    formats.length?{redo:()=>replay(2),undo:()=>replay(1),bytes,formats}:undefined,false,true,copies),
    ...(store.stylesOmitted?{message:copies.size ? 'Filled cells without formats. Some cell formats of this worksheet are unavailable.' : 'Filled values only. Some cell formats of this worksheet are unavailable.'}:{})};
}

export function worksheetAction(workbook,sheetIndex,selection,command,options={}) {
  const sheet=workbook.sheets[sheetIndex], store=sheet?.store;
  if (!store || sheet.hidden) throw new Error('Select a visible worksheet.');
  if(command==='inspect')return {physicalGaps:physicalGaps(store,selection),pageSetup:{...store.pageSetup},settings:{...store.settings},freeze:store.freeze};
  if(command==='goToCell') {
    const match=/^\x24?([A-Z]{1,3})\x24?([1-9]\d{0,6})$/.exec(String(options.address??'').trim().toUpperCase());
    if (!match) throw new Error('Enter a cell address such as B12.');
    let col=-1;
    for(const ch of match[1])col=(col+1)*26+ch.charCodeAt(0)-65;
    const row=Number(match[2])-1, axes=hiddenAxes(store);
    if (row>=MAX_ROWS || col>=MAX_COLS)throw new Error('That cell is outside this worksheet.');
    if(axes.rows.intersects(row,row)||axes.columns.intersects(col,col))throw new Error('That cell is hidden. Unhide it first.');
    // As in Excel, any cell of the worksheet can be reached. Showing more empty cells is not an edit.
    const grown=row>=store.rows || col>=store.columns.length;
    store.rows=Math.max(store.rows,row+1);
    store.growColumns(Math.max(store.columns.length,col+1));
    return {cell:[col,row],grown,message:columnName(col)+(row+1)};
  }
  if(command==='lockSheet') {
    if(store.lockProtected)throw new Error('Unlock this protected sheet in Excel.');
    if(store.locked && workbook.sheets[sheetIndex].initialLock)store.wasUnlocked=true;
    store.locked=!store.locked;
    store.version++;
    return {changed:true};
  }
  if(tabs.includes(command)){
    const result=editTabs(workbook,sheetIndex,command,options);
    if(workbook.authoringEnabled)workbook.enableFormulaAuthoring();
    return result;
  }
  if(shifts.includes(command)) {
    if(store.locked)throw new Error('This worksheet is locked.');
    // The formula session cannot be told of a formula that names a table, and the ones typed here would lose their results with it.
    if(workbook.hasAuthoredFormulas && options.filled?.some(f=>!f.below && !f.heading))
      throw new Error('Save the workbook and open it again before inserting rows in an Excel table that has formulas.');
    const op=shape(selection,command,options),step=shiftStep(store,op,options.filled?.filter(f=>f.sheet===sheetIndex));
    return {changed:store.change(step.redo,step.undo,step.bytes,undefined,true,step.shift)};
  }
  if (store.locked) throw new Error('This worksheet is locked.');
  switch(command) {
    case 'sort': return sortAction(store,selection,options);
    case 'replace': return replaceAction(store,selection,options);
    case 'hideRows': case 'unhideRows': case 'hideColumns': case 'unhideColumns':
      if (command.endsWith('Rows')) requireFilterAccess(store,true);
      if (store.autoFilter) throw new Error('Remove AutoFilter before hiding or unhiding.');
      return visibility(store,selection,command.endsWith('Columns'),command.startsWith('hide'));
    case 'fillDown': case 'fillRight': return fill(store,selection,command==='fillDown',options);
    case 'clearSelection': return clearCells(store,selection,options);
    default: return appearanceAction(workbook,sheetIndex,selection,command,options);
  }
}
