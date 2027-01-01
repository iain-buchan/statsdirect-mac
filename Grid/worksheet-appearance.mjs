import {requireFilterAccess, dataBlock, oneCell} from './worksheet-filter.mjs';
import {columnName} from './store.mjs';
import {columnEnd} from './analysis-source.mjs';
import {hiddenAxes} from './analysis-visibility.mjs';
import {visibleCells, worksheetView} from './worksheet-view.mjs';
import {displayText, generalText, shownAsGeneral} from './number-format.mjs';
import {requireOneWorksheetArea, worksheetAreas} from './worksheet-selection-policy.mjs';

export const systemFont = '-apple-system, BlinkMacSystemFont, sans-serif';
export const formats = ['General','0','0.00','0%','0.00%','#,##0.00','0.00E+00','yyyy-mm-dd','@'];
export function fontFamily(name) {
  return name ? '"' + name.replace(/[\\"\r\n]/g,'') + '", ' + systemFont : systemFont;
}
export function fontStyle(format,settings) {
  return (format?.italic?'italic ':'') + (format?.bold?'bold ':'') + (format?.fontSize || settings.fontSize) + 'px';
}
export function cellAppearance(format,settings) {
  if (!format) return {};
  return {
    ...(['left','center','right'].includes(format.align) ? {contentAlign:format.align} : {}),
    themeOverride:{
      fontFamily:fontFamily(format.fontName || settings.fontName), baseFontStyle:fontStyle(format,settings),
      ...(format.color ? {textDark:format.color} : {}),
      ...(format.background ? {bgCell:format.background} : {})
    }
  };
}
export function columnLabel(store,view,c) {
  return store.headerRow && view.rows.at(0) === 0 ? columnName(c) + ' · ' + store.columnTitle(c) : columnName(c);
}
export function visibleColumnIndexes(selection,view) {
  const index = new Set();
  function add(a,b) {
    const run = view.columns.displayRange(a,b);
    if (run) for (let i=run[0];i<run[1];i++) index.add(view.columns.at(i));
  }
  if (selection.rows.length) add(0,view.columns.size);
  for (const c of selection.columns) add(c,c+1);
  for (const {x,width} of worksheetAreas(selection)) add(x,x+width);
  return [...index].sort((a,b) => a-b);
}

// Excel stores the width of a column in characters: how many digits of the workbook's font fit in it. A digit of the worksheet's own font
// is 8 pixels wide here (7 in Excel's), so that a number has room where it has room in Excel. Glide resizes in CSS pixels.
const DIGIT = 8;
export const columnPixels = width => width ? Math.max(24,Math.round(width * DIGIT + 5)) : 178;
export const widthInCharacters = px => Math.min(255,Math.max(1,Math.round((px-5) / DIGIT * 256) / 256));
// The room at each side of the cells of a column: that of the headings in a wide one, less in a narrow one, which needs it for figures.
export const cellSide = pixels => Math.min(8,Math.max(4,Math.round((pixels-130) / 6)));
// The text of a number as its cell shows it. A number that is cut off looks like another number: as in Excel, one without a format of its
// own is rounded to what the column has room for, and # fills the cell where the number cannot be shown. `measure` gives the width of a text
// in the font of the cell, of `size` pixels, and is told the room there is; `mark` stands before a result for viewing only.
export function shownNumber(number,text,format,pixels,size,measure,mark='') {
  const room = pixels - cellSide(pixels) - 2, fits = shown => measure(shown,room) <= room;
  text = mark + text;
  if (text.length * size <= room || fits(text)) return text;                    // no figure is as wide as its font is high
  if (shownAsGeneral(format)) for (let characters = text.length - mark.length - 1; characters > 0; characters--) {
    const shorter = generalText(number,characters);
    if (shorter === undefined) break;
    if (fits(mark + shorter)) return mark + shorter;
  }
  return '#'.repeat(Math.max(1,Math.floor(room / measure('#'))));
}
// The width of a text of figures in a font, from the widths of its characters, which are measured once. Points and commas stand closer
// in a whole text, so one that is hardly too wide for its room is measured as it is.
const rulers = new Map();
let canvas;
export function textWidth(text,font,room=0) {
  let widths = rulers.get(font), width = 0;
  if (!widths) { if (rulers.size > 100) rulers.clear(); rulers.set(font, widths = new Map()); }
  for (const character of text) {
    let one = widths.get(character);
    if (one === undefined) {
      canvas ??= document.createElement('canvas').getContext?.('2d');
      if (!canvas) return 0;                                                     // nothing is drawn either
      canvas.font = font;
      widths.set(character, one = canvas.measureText(character).width);
    }
    width += one;
  }
  if (width <= room || width > room * 1.06) return width;
  canvas.font = font;
  return canvas.measureText(text).width;
}

export function fittedWidths(store,selection,view,ctx) {
  const columns = visibleColumnIndexes(selection,view);
  if (!columns.length) throw new Error('Select the columns to fit.');
  const areas = worksheetAreas(selection);
  return columns.map(col => {
    // The letter is part of the Glide header. Include it even when no cell has a value.
    ctx.font = '600 12px ' + fontFamily(store.settings.fontName);
    let widest = ctx.measureText(columnLabel(store,view,col)).width;
    const all = selection.columns.hasIndex(col);
    const slices = areas.filter(area => col >= area.x && col < area.x + area.width);
    store.cols[col]?.forEach((row,text) => {
      if (widest >= 1770 || !text || view.rows.rank(row) === view.rows.rank(row+1)) return;
      if (!all && !selection.rows.hasIndex(row) && !slices.some(s => row >= s.y && row < s.y + s.height)) return;
      const format = store.formats.get(col+','+row);
      ctx.font = fontStyle(format,store.settings) + ' ' + fontFamily(format?.fontName || store.settings.fontName);
      const label = displayText(text,store.kind(col,row),store.numberFormatOf(format,col,row));
      for (const line of label.split(/\r?\n/)) widest = Math.max(widest,ctx.measureText(line).width);
    });
    return {col,width:widthInCharacters(Math.max(48,Math.ceil(widest)+22))};
  });
}

// Keep metadata in the same chronological undo history as cell edits. Apply
// only changed entries so a sparse selection need not clone the entire sheet.
function changeEntries(store,field,changes) {
  const step=store.changeEntries(field,changes);
  return {changed:!!step && store.change(step.redo,step.undo,step.bytes)};
}

const validFont = s => typeof s==='string' && s.length<=63 && !/[\x00-\x1F\x7F-\x9F]/.test(s);
const validSize = x => Number.isFinite(x) && x>=8 && x<=72;
const validColor = s => typeof s==='string' && (!s || /^#[0-9a-f]{6}$/i.test(s));
const flag = x => typeof x==='boolean';
const validators = {
  fontName:validFont,fontSize:validSize,bold:flag,italic:flag,underline:flag,
  numberFormat:x=>typeof x==='string' && !!x && x.length<=255 && !/[\x00-\x1F\x7F-\x9F]/.test(x),align:x=>['left','center','right','general'].includes(x),
  color:validColor,background:validColor
};
function formatCells(store,selection,format) {
  requireOneWorksheetArea(selection,'format the cells');
  if (!selection.current && !selection.columns.length && !selection.rows.length) throw new Error('Select the cells to format.');
  if (!format || typeof format!=='object' || !Object.keys(format).length ||
      Object.keys(format).some(k=>!Object.hasOwn(validators,k) || !validators[k](format[k])))
    throw new Error('Choose a valid cell format.');
  const {cols,rows}=visibleCells(worksheetView(store),selection,store.usedRows(),'format');
  const {numberFormat,...look}=format;
  function* updates() {
    for (const col of cols) for (const row of rows) {
      const key=col+','+row;
      // The name of a column, such as a year, is not a value of the column: it does not become a date with the values below it.
      const named=numberFormat!==undefined && store.headerRow && row===0 && store.readsOtherwise(col,row,numberFormat);
      yield [key,{...store.formats.get(key), ...(named ? look : format)}];
    }
  }
  return {changed:store.changeFormats(store.changeEntries('formats',updates()))};
}
function changeSettings(store,sheets,delta) {
  const changes=sheets.filter(s=>Object.keys(delta).some(k=>s.settings[k]!==delta[k]))
    .map(s=>({s,previous:s.settings,next:{...s.settings,...delta}}));
  if (!changes.length) return {changed:false};
  const permitted=()=>sheets.every(s=>!s.locked);
  if (!permitted()) throw new Error('A worksheet is locked. Unlock it before changing the workbook font.');
  function replay(side) { for (const change of changes) change.s.settings=change[side]; }
  return {changed:store.change(()=>replay('next'),()=>replay('previous'),changes.length*512,permitted)};
}
export function visibleActiveCell(store,selection) {
  const cell=selection.current?.cell;
  if (!cell) return undefined;
  const [col,row]=cell, axes=hiddenAxes(store);
  if (!Number.isInteger(col) || col<0 || col>=store.columns.length || axes.columns.hidden(col)
    || !Number.isInteger(row) || row<0 || row>=store.rows || axes.rows.hidden(row)) return undefined;
  return cell;
}
function commentAction(store,selection,command,text) {
  const key=visibleActiveCell(store,selection)?.join(',');
  if (!key) throw new Error('Select a visible cell for the comment.');
  const comment=store.comments.get(key);
  if (command==='insertComment' ? !!comment : !comment) throw new Error(comment?'The cell already has a comment.':'Select a cell with a comment.');
  let next;
  if (command==='insertComment' || command==='editComment') {
    if (typeof text!=='string'|| !text.trim() || text.length>32767 || /[\x00-\x08\x0B\x0C\x0E-\x1F]/.test(text))
      throw new Error('Enter a comment of up to 32,767 characters.');
    next={text,visible:true};
  } else if (command!=='deleteComment') next={...comment,visible:command==='showComment'};
  return changeEntries(store,'comments',[[key,next]]);
}

// A filter is a reversible view of the visible data in this block. Do not
// inspect or expose rows that were already hidden when the filter was made.
function filterRows(store,selection,options) {
  requireFilterAccess(store);
  const prior=store.hiddenSpans, active=store.autoFilter ?? null;
  function update(spans,filter) { store.hiddenSpans=spans; store.autoFilter=filter; }
  function replace(spans,filter) {
    return store.change(()=>update(spans,filter),()=>update(prior,active),
      64*(prior.length+spans.length)+2*(filter?.query?.length??0)+256);
  }
  if (options.clear) return {changed:!!active && replace(active.previousSpans,null)};
  if (active) throw new Error('Remove the existing filter before filtering again.');
  requireOneWorksheetArea(selection,'filter rows');
  const {column,mode,header=false}=options;
  const query=mode==='blank' || mode==='nonblank' ? '' : options.query;
  const axes=hiddenAxes(store);
  let range=oneCell(selection) ? dataBlock(store,selection.current.cell) : selection.current?.range;
  const bounds=selection.columns.length ? selection.columns : selection.rows;
  if (bounds.length) {
    const start=bounds.first?.()??bounds[0], end=bounds.last?.()??bounds.at(-1);
    if (end-start+1===bounds.length) {
      if (selection.columns.length) {
        let height=0;
        for (const [a,b] of axes.columns.visible(start,end))
          for (let col=a;col<=b;col++) height=Math.max(height,columnEnd(store,col,axes));
        range={x:start,width:bounds.length,y:0,height};
      } else range={x:0,width:store.columns.length,y:start,height:bounds.length};
    }
  }
  if (!range || !Number.isInteger(column) || column<range.x || column>=range.x+range.width ||
      column<0 || column>=store.columns.length || axes.columns.hidden(column))
    throw new Error('Choose a visible column in a single rectangular selection.');
  if (!['equals','contains','blank','nonblank'].includes(mode) || typeof query!=='string' ||
      (['equals','contains'].includes(mode) && !query) || query.length>32767 || !flag(header))
    throw new Error('Choose the filter and enter the value to look for.');
  const first=axes.rows.next(range.y)+(header?1:0), last=range.y+range.height-1;
  if (range.y<0 || last>=store.rows || !axes.rows.count(first,last)) throw new Error('Select at least one visible data row to filter.');
  // Of cells that were selected themselves, those alone matter; of whole columns and of a block that was looked for, how far they reach.
  if (store.arraysAwaited([column], first, selection.columns.length || oneCell(selection) ? undefined : last)) throw new Error(store.whyAwaited);
  const search=query.toLowerCase(), hidden=[];
  let matches=0;
  for (const [a,b] of axes.rows.visible(first,last)) for (let row=a;row<=b;row++) {
    if (store.formulaUnavailable(column,row)) throw new Error(store.whyUnusable(column,row) || 'Recalculate and save the workbook in Excel before filtering formula results.');
    const value=store.get(column,row), texts=()=>[...store.searchTexts(column,row,query),...(mode==='equals'?[store.plainText(column,row)]:[])];
    const keep=mode==='blank'?value==='':mode==='nonblank'?value!=='':
      texts().some(mode==='equals' ? text=>text.toLowerCase()===search : text=>text.toLowerCase().includes(search));
    if (keep) matches++;
    else if (hidden.at(-1)?.last===row-1) hidden.at(-1).last=row;
    else hidden.push({columns:false,first:row,last:row});
  }
  const spans=[];
  for (const s of [...prior,...hidden].sort((a,b)=>Number(!!a.columns)-Number(!!b.columns)||a.first-b.first)) {
    const prev=spans.at(-1);
    if (prev && prev.columns===!!s.columns && prev.last+1>=s.first) prev.last=Math.max(prev.last,s.last);
    else spans.push({...s,columns:!!s.columns});
  }
  const rows=hiddenAxes({hiddenSpans:spans}).rows;
  if (!rows.count(0,store.rows-1)) throw new Error('Leave at least one row visible.');
  // A filter matching every visible row leaves the sharing scope intact.
  const changed=replace(hidden.length ? spans : prior,{column,mode,query,header,range,previousSpans:prior});
  const row=rows.next(range.y);
  return {changed,cell:[column,row<store.rows?row:rows.previous(store.rows-1)],
    message:matches===1?'1 row matches the filter':matches+' rows match the filter'};
}

export function appearanceAction(workbook,sheetIndex,selection,command,options={}) {
  const store=workbook.sheets[sheetIndex].store;
  if (store.locked) throw new Error('This worksheet is locked.');
  switch (command) {
    case 'freezePanes': {
      const before=store.freeze;
      const cell=before.col || before.row ? [0,0] : visibleActiveCell(store,selection);
      if (!cell || (!before.col && !before.row && !cell[0] && !cell[1]))
        throw new Error('Select a cell below the rows or to the right of the columns to freeze.');
      const after={col:cell[0],row:cell[1]};
      return {changed:store.change(()=>{store.freeze=after;},()=>{store.freeze=before;},128)};
    }
    case 'autoFitWidth': {
      const axes=hiddenAxes(store);
      if (!Array.isArray(options.widths) || !options.widths.length || options.widths.some(({col,width})=>
        !Number.isInteger(col) || col<0 || col>=store.columns.length || axes.columns.hidden(col) ||
        !Number.isFinite(width) || width<1 || width>255)) throw new Error('Choose valid widths for visible columns.');
      return changeEntries(store,'widths',new Map(options.widths.map(({col,width})=>[col,width])));
    }
    case 'formatCells': return formatCells(store,selection,options.format);
    case 'defaultFont': {
      const {fontName,fontSize}=options;
      if (!validFont(fontName) || !validSize(fontSize)) throw new Error('Choose a font and a size from 8 to 72.');
      return changeSettings(store,workbook.sheets.map(sheet=>sheet.store),{fontName,fontSize});
    }
    case 'sheetSettings': {
      const {gridLines,headings}=options;
      if (!flag(gridLines)||!flag(headings)) throw new Error('Choose valid worksheet display settings.');
      return changeSettings(store,[store],{gridLines,headings});
    }
    case 'insertComment': case 'editComment': case 'showComment': case 'hideComment': case 'deleteComment':
      return commentAction(store,selection,command,options.text);
    case 'autoFilter': return filterRows(store,selection,options);
    default: throw new Error('This command is not available for the current selection.');
  }
}

// The worksheet owns these values, in inches as in Excel. The print dialog's
// printer, paper and job options stay on the Mac.
const defaultPage = {orientation:'portrait',top:.75,bottom:.75,left:.5,right:.5,blackAndWhite:false};
function pageSettings(value) {
  const valid = value && (value.orientation==='portrait'||value.orientation==='landscape') &&
    typeof value.blackAndWhite==='boolean' &&
    ['top','bottom','left','right'].every(k=>Number.isFinite(value[k]) && value[k]>=0 && value[k]<=100);
  if (!valid) throw new Error('Check the worksheet page settings and margins.');
  return Object.fromEntries(Object.keys(defaultPage).map(k=>[k,value[k]]));
}
export function readPageSetup(workbook,sheetIndex) {
  const {name:sheetName,store}=workbook.sheets[sheetIndex];
  return {sheetIndex,sheetName,version:store.version,revision:workbook.revision,locked:!!store.locked,
    pageSetup:pageSettings({...defaultPage,...store.pageSetup})};
}
export function applyPageSetup(workbook,sheetIndex,request) {
  const sheet=workbook.sheets[sheetIndex];
  if (!sheet || request?.sheetIndex!==sheetIndex || request.sheetName!==sheet.name ||
      request.version!==sheet.store.version || request.revision!==workbook.revision)
    throw new Error('The worksheet changed. Open Page Setup again.');
  const store=sheet.store;
  if (store.locked) throw new Error('This worksheet is locked.');
  const before=store.pageSetup, edited=store.pageSetupEdited, after=pageSettings(request.pageSetup);
  const settings={...defaultPage,...before};
  if (Object.keys(defaultPage).every(k=>settings[k]===after[k])) return false;
  return store.change(()=>{store.pageSetup=after;store.pageSetupEdited=true;},
    ()=>{store.pageSetup=before;store.pageSetupEdited=edited;},512);
}
