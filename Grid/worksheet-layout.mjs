import {loadFilter} from './worksheet-filter.mjs';
import {legacyShift} from './worksheet-shifts.mjs';
import {valueFormats} from './store.mjs';

const nativeKeys={color:'fontColor',background:'fillColor',align:'alignment'};
const viewKeys=Object.fromEntries(Object.entries(nativeKeys).map(([a,b])=>[b,a]));
const renamed=(object,keys)=>Object.fromEntries(Object.entries(object).filter(([,v])=>v!=null).map(([k,v])=>[keys[k]??k,v]));
function loadMap(entries) {
  return new Map((entries??[]).map(({row,col,...attrs})=>[col+','+row,renamed(attrs,viewKeys)]));
}
export function loadLayout(store,sheet) {
  loadFilter(store,sheet);
  store.pageSetup=sheet.pageSetup; store.pageSetupEdited=false;
  store.mergedRegions=sheet.mergedRegions??[];
  store.initialFormats=loadMap(sheet.styles);
  store.stylesOmitted=!!sheet.stylesOmitted;
  store.formats=new Map(store.initialFormats);
  // By column, the first row, last row and code of each run of cells of the file: see numberFormatAt.
  store.fileFormats=new Map();
  const {codes=[],cells=[]}=sheet.numberFormats??{};
  for(let i=0;i<cells.length;i+=4) {
    const runs=store.fileFormats.get(cells[i])??[];
    if(!runs.length)store.fileFormats.set(cells[i],runs);
    runs.push({first:cells[i+1],last:cells[i+2],code:codes[cells[i+3]]});
  }
  for(const runs of store.fileFormats.values())runs.sort((a,b)=>a.first-b.first);
  store.initialComments=loadMap(sheet.comments);
  store.comments=new Map(store.initialComments);
  // Hyperlinks stay in the original workbook. Track only their positions and opaque identities.
  const links=sheet.hyperlinkCells??[];
  store.initialHyperlinks=new Map(links.map(({firstColumn,firstRow},i)=>[firstColumn+','+firstRow,i]));
  store.hyperlinks=new Map(store.initialHyperlinks);
  store.hyperlinkSortBlocked=!!sheet.hyperlinkSortBlocked || links.length!==store.hyperlinks.size;
  store.initialWidths=new Map((sheet.widths??[]).map(({col,width})=>[col,width]));
  store.widths=new Map(store.initialWidths);
  if(sheet.freeze)store.freeze={col:sheet.freeze.col??0,row:sheet.freeze.row??0};
  store.initialFreeze={...store.freeze};
  if(sheet.settings)Object.assign(store.settings,renamed(sheet.settings,{}));
  store.initialSettings={...store.settings};
}
function differences(current,before) {
  return Object.fromEntries(Object.entries(current).filter(([k,v])=>v!==before[k]));
}
function changedCells(current,before,comments,omitted) {
  const changes=[];
  for(const [key,fields] of current) {
    if (fields===before.get(key) || omitted?.has(fields))continue;
    const diff=fields.reset===true?fields:differences(fields,before.get(key)??{});
    if(!Object.keys(diff).length)continue;
    const [col,row]=key.split(',').map(Number);
    changes.push({col,row,...(comments?fields:renamed(diff,nativeKeys))});
  }
  if (comments)for(const key of before.keys())if(!current.has(key)) {
    const [col,row]=key.split(',').map(Number);
    changes.push({col,row,text:'',visible:false});
  }
  return changes;
}
// With `valuesOnly`, for a text or R data file, without the number formats that cells took with a typed value.
export function layoutEdit(sheet,proposed=[],valuesOnly=false) {
  const {store,name,sourceName=null}=sheet;
  const edit={name,sourceName};
  if ((store.initialFilter??null)!==(store.autoFilter??null)) {
    edit.filterChanged=true;
    edit.autoFilter=store.autoFilter;
    edit.hiddenSpans=store.hiddenSpans;
  } else if (store.hiddenSpans!==sheet.initialSpans && (store.hiddenSpans.length||sheet.initialSpans?.length))
    edit.hiddenSpans=store.hiddenSpans;
  if (!!sheet.initialLock!==store.locked || store.wasUnlocked) edit.locked=store.locked;
  // Every shift has to be replayed once, in order, on the immutable source.
  // A new worksheet already travels in full at its final coordinates.
  if(sourceName && store.shifts.length!==store.inserts.length)
    edit.shifts=[...store.shifts,...proposed.map(legacyShift)];
  if (store.pageSetupEdited)edit.pageSetup=store.pageSetup;
  if (store.initialFreeze && (store.freeze.col!==store.initialFreeze.col||store.freeze.row!==store.initialFreeze.row))
    edit.freeze=store.freeze;
  const settings=differences(store.settings,store.initialSettings??store.settings);
  if (Object.keys(settings).length)edit.settings=settings;
  const widths=[...store.widths].filter(([col,width])=>store.initialWidths.get(col)!==width).map(([col,width])=>({col,width}));
  if(widths.length)edit.widths=widths;
  const styles=changedCells(store.formats,store.initialFormats,false,valuesOnly ? valueFormats : undefined);
  const comments=changedCells(store.comments,store.initialComments,true);
  if(styles.length)edit.styles=styles;
  if(comments.length)edit.comments=comments;
  if(store.hyperlinks.size) {
    const origins=new Map();
    for(const [key,id] of store.initialHyperlinks) origins.set(id,key);
    const moves=[];
    for(const [key,id] of store.hyperlinks) {
      const origin=origins.get(id);
      if(origin===key)continue;
      const [fromCol,fromRow]=origin.split(',').map(Number), [toCol,toRow]=key.split(',').map(Number);
      moves.push({fromCol,fromRow,toCol,toRow});
    }
    if(moves.length)edit.hyperlinkMoves=moves;
  }
  return edit;
}
