import {columnName, MAX_ROWS} from './store.mjs';
import {hiddenAxes} from './analysis-visibility.mjs';
import {hasMultipleWorksheetAreas, indexRuns, worksheetAreas} from './worksheet-selection-policy.mjs';
import {visibleActiveCell} from './worksheet-appearance.mjs';
import {copiedFormat} from './worksheet-clipboard.mjs';
import {findCell} from './find.mjs';
import {firstFigures, manyFigures} from './number-format.mjs';
import {hasData} from './worksheet-r.mjs';

// Limit temporary storage while planning an undoable edit. A large, sparse
// selection need not allocate an entry for every coordinate in the block.
function editsFor(store) {
  const batches=new Map(), moves={formats:[],comments:[],hyperlinks:[]};
  let count=0, bytes=0;
  function check(cost) {
    bytes+=cost;
    if (++count>MAX_ROWS || bytes>256*1024*1024)
      throw new Error('This change is too large to undo. Select a smaller block of cells.');
  }
  // number: the one beneath a date or a time.
  function write(c,r,text,kind,number=NaN) {
    check(128+text.length*2);
    if (!batches.has(c)) batches.set(c,{col:c,rows:[],nums:[],texts:new Map(),kinds:[]});
    const b=batches.get(c);
    b.texts.set(b.rows.length,text);
    b.rows.push(r);b.nums.push(number);b.kinds.push(kind);
  }
  function move(field,key,value) {
    const previous=store[field].get(key);
    if (previous===value) return;
    check(128+2*JSON.stringify([previous,value]).length);
    moves[field].push([key,previous,value]);
  }
  function replay(side) {
    for (const field in moves) for (const m of moves[field]) {
      if (m[side]===undefined) store[field].delete(m[0]);
      else store[field].set(m[0],m[side]);
    }
  }
  function apply() {
    const metadata=Object.values(moves).some(list=>list.length)?{redo:()=>replay(2),undo:()=>replay(1),bytes,formats:moves.formats}:undefined;
    return store.applyBatches([...batches.values()],store.rows,store.columns.length,[],metadata);
  }
  return {write,move,apply};
}

// Physical addresses, including the gap between two explicitly selected areas.
// Keep million-row selections compact by using Glide's half-open intervals.
function sortSelectionAddress(selection) {
  const areas=worksheetAreas(selection).map(({x,y,width,height})=>{
    const first=columnName(x)+(y+1);
    return width===1 && height===1 ? first : first+':'+columnName(x+width-1)+(y+height);
  });
  for (const [set,format] of [[selection.columns,columnName],[selection.rows,r=>r+1]]) {
    if (!set.length) continue;
    const runs=set.items ? set.items.map(([a,b])=>[a,b-1]) : indexRuns(set);
    for (const [a,b] of runs) areas.push(format(a)+':'+format(b));
  }
  return areas.join(', ');
}
function singleRange(store,selection) {
  const refuse=()=>{
    const addresses=sortSelectionAddress(selection);
    throw new Error('Sort works on one block of cells'+(addresses.includes(', ')?', and you selected separate areas: '+addresses:'')+
      '. Nothing was sorted. Select one block, then choose Sort again.');
  };
  if (hasMultipleWorksheetAreas(selection)) refuse();
  const count=selection.columns.length?selection.columns:selection.rows;
  if (!count.length) {
    const a=selection.current?.range;
    if (!a || ![a.x,a.y,a.height,a.width].every(Number.isInteger) || a.x<0 || a.y<0 ||
        a.width<=0 || a.height<=0 || a.x+a.width>store.columns.length || a.y+a.height>store.rows) refuse();
    return a;
  }
  const first=count.first?.()??count[0], last=count.last?.()??count.at(-1);
  if (first<0 || last-first+1!==count.length) refuse();
  if (selection.columns.length) {
    if (last>=store.columns.length) refuse();
    let height=0;
    for (let c=first;c<=last;c++) height=Math.max(height,store.columnUsedRows(c));
    return {x:first,y:0,width:count.length,height};
  }
  if (last>=store.rows) refuse();
  return {x:0,y:first,width:store.columns.length,height:count.length};
}
// While a filter is at work, a sort leaves every hidden row where it is and orders the rows in view around them, as Excel does.
// Without a filter nothing on the screen says that a row would be passed over, so Sort names the row and waits until it is shown.
// Both as in StatsDirect for Windows.
function sortPlan(store,selection,header) {
  const range=singleRange(store,selection), {columns,rows}=hiddenAxes(store);
  const first=range.y+(header?1:0), last=range.y+range.height-1;
  const blocked=store.autoFilter || store.filterRowsBlocked ? '' : hiddenRowsNote(rows,first,last);
  return {range,columns,rows,first,last,size:rows.count(first,last),blocked};
}
function hiddenRowsNote(rows,first,last) {
  const named=[];
  let more=0, at=first;
  const gap=(a,b)=>{
    if (a>b) return;
    if (named.length<3) named.push(a===b?String(a+1):(a+1)+' to '+(b+1)); else more+=b-a+1;
  };
  for (const [a,b] of rows.visible(first,last)) { gap(at,a-1); at=b+1; }
  gap(at,last);
  if (!named.length) return '';
  if (more) named.push(more.toLocaleString()+' more');
  const one=named.length===1 && !named[0].includes(' ');
  return (one?'Row ':'Rows ')+(named.length>1?named.slice(0,-1).join(', ')+' and ':'')+named.at(-1)+(one?' is':' are')+
    ' hidden, so this block cannot be sorted. To show '+(one?'it':'them')+
    ', cancel, choose Unhide under Row in the Worksheet menu, then sort again.';
}
// Why the block cannot be sorted yet, or ''.
export function sortBlocked(store,selection,header=false) {
  return sortPlan(store,selection,header).blocked;
}
export function sortBlock(store,selection) {
  const {range,size,blocked}=sortPlan(store,selection,false);
  if (size<2 && !blocked) throw new Error('Select at least two data rows that are not filtered out.');
  return range;
}
// The hidden columns beside a sort block with something in the block's rows, by letter. Sort moves only the selected cells, as
// on Windows, so a hidden column of IDs next to them stays behind, and nothing in the grid shows it. The Sort question names it.
export function hiddenBeside(store,{x,y,width,height}) {
  const {columns}=hiddenAxes(store), beside=[];
  if (columns.any) for (let c=0;c<store.columns.length;c++) {
    if ((c<x || c>=x+width) && columns.hidden(c) && hasData(store,c,y,y+height-1)) beside.push(columnName(c));
  }
  return beside;
}

// The order of Excel and of StatsDirect for Windows, low to high: every cell that Excel stores as a number by its value (numbers,
// dates and times, and durations together), text, FALSE and TRUE, errors, which count as equal, and blank cells last in either
// direction. Text goes by the language of this Mac, and by case only where nothing else differs (abc, ABC, Abd).
const collation=new Intl.Collator(undefined,{usage:'sort'});
const NUMBERS=0, TEXT=1, BOOLEANS=2, ERRORS=3, BLANKS=4;
function sortKey(store,{key,descending},rows) {
  const column=store.cols[key], group=new Uint8Array(rows.length), value=new Float64Array(rows.length);
  for (let i=0;i<rows.length;i++) {
    const kind=store.kind(key,rows[i]);
    if (kind==='blank') { group[i]=BLANKS; continue; }
    if (kind==='error') { group[i]=ERRORS; continue; }
    const text=column.get(rows[i]);
    if (kind==='boolean') { group[i]=BOOLEANS; value[i]=text.toUpperCase()==='TRUE'?1:0; continue; }
    const number=store.numberAt(key,rows[i]);
    if (!Number.isFinite(number)) group[i]=TEXT; else value[i]=number;
  }
  return {group,value,column,descending};
}
function compare(keys,rows,a,b) {
  for (const {group,value,column,descending} of keys) {
    if (group[a]===BLANKS || group[b]===BLANKS) {
      if (group[a]!==group[b]) return group[a]===BLANKS?1:-1;
      continue;
    }
    const result=group[a]-group[b] ||
      (group[a]===TEXT ? collation.compare(column.get(rows[a]),column.get(rows[b])) : value[a]-value[b]);
    if (result) return descending?-result:result;
  }
  return a-b; // Equal keys stay in worksheet order.
}

export function sortAction(store,selection,options) {
  if (store.locked) throw new Error('This worksheet is locked.');
  if (store.hyperlinkSortBlocked) throw new Error('This worksheet has hyperlinks that cannot be moved one cell at a time. Sort it in Excel.');
  if (store.stylesOmitted) throw new Error('Some cell formats are unavailable. Sort this worksheet in Excel.');
  const {range,columns,rows,first,last,size,blocked}=sortPlan(store,selection,options.header);
  const x=range.x, right=x+range.width-1;
  const keys=options.keys??[{key:options.key,descending:options.descending}];
  if (!Array.isArray(keys) || !keys.length || keys.some(({key,descending})=>!Number.isInteger(key) ||
      key<x || key>right || columns.hidden(key) || (descending!=null && typeof descending!=='boolean')))
    throw new Error('Choose a visible sort column in the selected block.');
  if (new Set(keys.map(({key})=>key)).size!==keys.length) throw new Error('Use each sort column only once.');
  if (blocked) throw new Error(blocked);
  if (size<2) throw new Error('Select at least two data rows that are not filtered out.');
  for (const region of store.mergedRegions??[]) {
    if (region.firstColumn<=right && region.lastColumn>=x &&
        rows.count(Math.max(first,region.firstRow),Math.min(last,region.lastRow)))
      throw new Error('The selected block contains merged cells. Sort these cells in Excel.');
  }
  const participating=new Set();
  // The key must be visible, but hidden columns (including case IDs) move
  // with every other cell, style and comment inside the selected block.
  for (let c=x;c<=right;c++) {
    const column=store.cols[c];
    if (column?.count) participating.add(c);
    for (const r of column?.formula.keys()??[]) if (r>=first && r<=last && !rows.hidden(r))
      throw new Error('The selected block contains formulas. Sort these cells in Excel.');
    for (const span of store.formulaResultSpans(c))
      if (rows.count(Math.max(first,span.firstRow),Math.min(last,span.lastRow)))
        throw new Error('The selected block contains formula results. Sort these cells in Excel.');
  }
  const styled=new Set();
  for (const items of [store.formats,store.comments,store.hyperlinks]) for (const key of items.keys()) {
    const [c,r]=key.split(',').map(Number);
    if (c>=x && c<=right && r>=first && r<=last && !rows.hidden(r)) {
      styled.add(c); participating.add(c);
    }
  }
  // Sort indices, never worksheet rows or an array of copies of the data.
  const targets=new Uint32Array(size);
  let i=0;
  for (const [a,b] of rows.visible(first,last)) for (let r=a;r<=b;r++) targets[i++]=r;
  const prepared=keys.map(k=>sortKey(store,k,targets));
  const sources=Uint32Array.from(targets.keys()).sort((a,b)=>compare(prepared,targets,a,b)).map(i=>targets[i]);
  if (sources.every((r,i)=>r===targets[i])) return {changed:false,message:'The selected cells are already in order.'};
  const plan=editsFor(store);
  for (const c of participating) {
    const hasStyle=styled.has(c);
    for (let i=0;i<size;i++) {
      const r=targets[i], from=sources[i];
      if (r===from) continue;
      const kind=store.kind(c,from), text=store.get(c,from), number=store.serialAt(c,from), key=c+','+r, source=c+','+from;
      // The same value in another format is written too: a time that comes without a format keeps one of its own (GridStore.applyBatches).
      const format=hasStyle?copiedFormat(store,key,store.formats.get(source)):undefined, other=hasStyle && kind!=='blank' && format!==store.formats.get(key);
      if (other || kind!==store.kind(c,r) || text!==store.get(c,r) || !Object.is(number,store.serialAt(c,r))) plan.write(c,r,text,kind,number);
      if (hasStyle) {
        plan.move('formats',key,format);
        plan.move('comments',key,store.comments.get(source));
        if (store.hyperlinks.size) plan.move('hyperlinks',key,store.hyperlinks.get(source));
      }
    }
  }
  return {changed:plan.apply(),message:'Sorted '+size.toLocaleString()+' rows in place.'};
}

// The Find bar matches literal text, without regard to case. Keep replacements
// literal too, including dollar signs and any apparent regexp syntax.
export function replaceAction(store,selection,{query,replacement='',all=false}) {
  if (store.locked) throw new Error('This worksheet is locked.');
  if (!query || typeof query!=='string' || typeof replacement!=='string' || typeof all!=='boolean')
    throw new Error('Enter text to find.');
  if (query.length>32767 || replacement.length>32767) throw new Error('Cell text can have up to 32,767 characters.');
  const pattern=new RegExp(query.replace(/[.*+?^${}()|[\]\\]/g,'\\$&'),'giu');
  const axes=hiddenAxes(store), plan=editsFor(store);
  let total=0, formulas=0;
  function visit(c,r,text) {
    if (store.kind(c,r)==='number' && !manyFigures(query)) text=firstFigures(text);                                                 // as Find sees it
    let length=text.length;
    const next=text.replace(pattern,match=>{
      length+=replacement.length-match.length;
      if (length>32767) throw new Error('The replacement would make '+columnName(c)+(r+1)+' longer than 32,767 characters.');
      return replacement;
    });
    if (next===text) return;
    // As on Windows, a formula's result is never replaced. One such cell must not stop the others.
    if (store.readOnly(c,r)) {
      if (!all) throw new Error(store.formulaAuthoring ? 'This cell shows the result of a formula. Edit the formula to change it.' : 'This cell shows the result of a formula. Edit the formula in Excel.');
      formulas++;
      return;
    }
    plan.write(c,r,next,store.kind(c,r)==='text'?'text':undefined);
    total++;
  }
  if (all) {
    for (let c=0;c<store.cols.length;c++) if (!axes.columns.hidden(c))
      store.cols[c].forEach((r,text)=>{if (!axes.rows.hidden(r)) visit(c,r,text);});
  } else {
    const cell=visibleActiveCell(store,selection);
    if (!cell) throw new Error('Find or select a visible cell to replace.');
    visit(...cell,store.get(...cell));
    if (!total) {
      const next=findCell(store,query,cell);
      if (next) return {changed:false,cell:next,message:'Check the matching cell, then choose Replace.'};
    }
  }
  const kept=formulas===0?'':formulas===1?' One matching formula result was left as it is.':
    ' '+formulas.toLocaleString()+' matching formula results were left as they are.';
  return {changed:total>0 && plan.apply(),message:(total===0?'No matching cells changed.':
    total===1?'Replaced text in one cell.':'Replaced text in '+total.toLocaleString()+' visible cells.')+kept};
}
