import {formulaTranslator} from './formula-entry.mjs';
import {excelCells, shownOnly} from './excel-clipboard.mjs';
import {valueFormats, MAX_COLS, MAX_ROWS, delimitedText, parseDelimited, scanDelimited, CSV_FILE_LIMIT, utf8Length} from './store.mjs';
import {NUMERIC, readEntry, readingNote} from './typed-entry.mjs';
import {pasteFootprint} from './worksheet-view.mjs';
export {clipboardCells} from './worksheet-view.mjs';

// What the app knows of copied cells beyond their text: which of them were text and whether any held a formula, for a copy made in StatsDirect
// (copiedTextCells), or the cells as Excel holds them, for one made in Excel. The options of a paste, with what the worksheet says where Excel's cells cannot be used.
export function knownCells(text,known) {
  if (!known) return {};
  if (!('excel' in known)) return {...(known.cells && {wasText:(c,r)=>known.cells[r*known.columns+c]==='1'}),...(known.formulas && {formulas:true})};
  const cell=excelCells(text,known.excel);
  return cell ? {cell} : {note:shownOnly(text,known)};
}
// The store normally streams a plain paste. An explicit target that exactly
// tiles the source is bounded by pasteFootprint and applied in one Undo step.
export function pasteBlock(store,x,y,text,range,copied) {
  const {cols,rows,repeats}=range && (range.width>1 || range.height>1) ? pasteFootprint(x,y,text,range) : {repeats:1};
  if (repeats===1) return store.paste(x,y,text,'\t',undefined,copied);
  const source=parseDelimited(text), cells=store.pasting(copied);
  for (let r=0; r<rows; r++) {
    const row=source[r%source.length];
    for (let c=0; c<cols; c++) cells.put(x+c,y+r,row[c%row.length],c%row.length,r%source.length);
  }
  return cells.done();
}
// Which of the copied cells are text, if a paste would read any of them as a value, such as 1-2 as a date, and whether any holds a formula.
// The clipboard has text only, so the app keeps this and gives it back when it pastes the same copy, in this workbook or another.
export function copiedTextCells(store,rows,columns) {
  let cells='', matters=false, formulas=false, times=false;
  for (const r of rows) for (const c of columns) {
    const kind=store.kind(c,r), isText=kind==='text';
    times ||= kind==='datetime' || kind==='timespan';
    cells+=isText?'1':'0';
    formulas||=!!store.formula(c,r);
    if (isText && !matters) { const text=store.get(c,r); matters=NUMERIC.test(text.trim()) || !!readEntry(text); }
  }
  return matters || formulas || times ? {...(matters && {columns:columns.length,cells}),...(formulas && {formulas}),...(times && {times})} : undefined;
}
// An ordinary paste puts in what the copied cells show. Where that leaves formulas out, the worksheet says so, with the way to fill a column.
export function pastedMessage(store,x,y,text,copied={}) {
  const note=pastedNote(store,x,y,text,copied);
  if (copied.formulas) return 'Pasted the values, not the formulas.'+(store.formulaAuthoring ? ' For a whole column, type one formula for all its rows, such as =LN(A2:A101).' : '')+(note && ' '+note);
  return note ? 'Pasted data. '+note : 'Pasted data · Undo restores the previous cells';
}
// Short entries such as 1-2 or 1:40 may be labels, so after a paste that made dates or times of them the worksheet says so.
export function pastedNote(store,x,y,text,{cell,note:lost=''}={}) {
  if (cell) return '';
  let count=0, first;
  if (/\d\s*[-/:.]\s*\d/.test(text)) scanDelimited(text,'\t',(c,r,field)=>{
    const note=field.length<40 && readingNote(field,store.kind(x+c,y+r),store.entry(x+c,y+r));
    if (note) { count++; first??=[field.trim(),store.kind(x+c,y+r)==='datetime'?'date':'time',store.entry(x+c,y+r)]; }
  });
  if (!count) return lost;
  const became=count===1 ? `${first[0]} became the ${first[1]} ${first[2]}` : `${count.toLocaleString()} short entries became dates or times, for example ${first[0]} the ${first[1]} ${first[2]}`;
  return `${lost && lost+' '}${became}. To keep labels as text, choose Undo, give the cells the Text format in Format Cells…, and paste again.`;
}

// A full style copy may replace a formatted cell in the original Excel file.
// Explicitly reset the modeled attributes in that case, preserving unrelated
// metadata (e.g. borders and protection) in the workbook writer.
export function copiedFormat(store,key,source) {
  const original=store.initialFormats?.get(key);
  if (original===source) return source;
  if (original) return {...source,reset:true};
  if (!source?.reset) return source;
  const {reset,...format}=source;
  return Object.keys(format).length?format:undefined;
}

// Only plain text crosses the app clipboard, and the app keeps which of its cells
// were text and whether any held a formula. Rich cell data is local to the originating workbook until the macOS
// general pasteboard changes.
export class WorksheetClipboard {
  #snapshot;
  capture(store, rows, columns, token, cutting=false) {
    const text = delimitedText(store, rows, columns);
    const scope=store.formulaWorkbook;
    const cells = rows.map(r => columns.map(c => {
      const key = c + ',' + r, formula=store.formula(c,r);
      if (!formula && store.blankInDoubt(c,r)) throw Error(store.whyUnusable(c,r) || 'A formula may fill the copied cell.');
      return {
        c,r,expression:formula && store.typedExpression(c,r),dynamic:!!formula && !!store.dynamicAnchor(c,r),
        text: store.get(c,r), kind: store.kind(c,r), number: store.serialAt(c,r), formula,
        unavailable: store.formulaUnavailable(c,r) && (store.whyUnusable(c,r) || 'Recalculate and save the workbook in Excel before copying formula results as values.'),
        format: store.formats.get(key), comment: store.comments.get(key)
      };
    }));
    // Project a copied array once. A child without its anchor is still a value.
    // Never put a cached child on top of the formula that must produce it.
    if (scope && store.calculationAreas?.length) {
      const col=new Map(columns.map((c,i)=>[c,i])), row=new Map(rows.map((r,i)=>[r,i]));
      for (const area of store.calculationAreas) {
        const x=col.get(area.firstColumn), y=row.get(area.firstRow);
        if (!cells[y]?.[x]?.dynamic) continue;
        for(let j=y;j<rows.length && rows[j]<=area.lastRow;j++)
          for(let i=x;i<columns.length && columns[i]<=area.lastColumn;i++)
            if(j!==y || i!==x) cells[j][i].child=true;
      }
    }
    const gaps=axis=>axis.some((n,i)=>n!==axis[0]+i);
    this.#snapshot = {token, text, cells, scope, date1904:store.date1904, names:store.formulaNames, compacted:gaps(rows) || gaps(columns), layout:scope?.layout, cutting, stylesOmitted:!!store.stylesOmitted, textCells:copiedTextCells(store,rows,columns)};
    return text;
  }
  // For the text that was copied last in this workbook.
  textCells(text) { return this.#snapshot?.text === text ? this.#snapshot.textCells : undefined; }
  written(token, changeCount) {
    if (this.#snapshot?.token === token && Number.isInteger(changeCount)) this.#snapshot.changeCount = changeCount;
  }
  clear() { this.#snapshot = undefined; }
  // A matching string is insufficient. Only AppKit knows that the system still
  // holds this very copy, and only its own workbook has the expressions.
  #sameCopy(store,text,changeCount) {
    const s=this.#snapshot;
    return !!(s?.scope && s.scope===store.formulaWorkbook && text===s.text &&
      Number.isInteger(changeCount) && s.changeCount===changeCount);
  }
  canPasteFormulas(store,text,changeCount) {
    const s=this.#snapshot;
    return !!(s?.textCells?.formulas && store.formulaAuthoring && !s.cutting && this.#sameCopy(store,text,changeCount));
  }
  ordinaryCells(store,text,known) {
    const copied=knownCells(text,known), s=this.#snapshot;
    // A date or duration can carry more precision than the text on the pasteboard.
    // Keep that precision locally, only if the destination reads the same kind.
    if (known?.times && !copied.cell && this.#sameCopy(store,text,known.changeCount) && s.date1904===store.date1904) {
      copied.timeAt=(x,y,kind)=>{
        const cell=s.cells[y]?.[x];
        if (cell?.kind===kind && !cell.unavailable && !cell.formula) return cell.number;
      };
    }
    return copied;
  }
  paste(store, destination, {mode,text,changeCount,textCells}) {
    if (store.locked) throw new Error('This worksheet is locked.');
    if (!['all','values','formulas','formats'].includes(mode)) throw new Error('Choose what to paste.');
    if (typeof text !== 'string') throw new Error('The clipboard does not contain text to paste.');
    const snapshot = this.#snapshot;
    if (!snapshot || !Number.isInteger(changeCount) || snapshot.changeCount !== changeCount || text !== snapshot.text) {
      if (mode === 'formats') throw new Error('Copy cells in this workbook first. Plain text has no cell formats.');
      const x = destination.col(0), y = destination.row(0), copied = knownCells(text,textCells);
      const changed = pasteBlock(store,x,y,text,destination.range,{...copied,keepFormats:mode==='values'}), note = changed && pastedNote(store,x,y,text,copied);
      const message = mode === 'values' ? 'Pasted values' : copied.cell ? 'Pasted values and number formats from Excel. Its formulas are not copied.' :
        'Pasted plain text' + (copied.formulas ? '. The formulas are not copied.' : /(?:^|[\t\r\n])"?=/.test(text) ? '. A pasted formula stays text: type it to calculate.' : '');
      return {changed,message:note ? `${mode === 'values' ? 'Pasted values.' : message} ${note}` : message};
    }
    if ((mode==='formats' || mode==='all') && (snapshot.stylesOmitted || store.stylesOmitted))
      throw new Error('Some Excel cell formats are unavailable. Paste values or copy the formats in Excel.');
    const source=snapshot.cells, copies=new Map();
    const translate=(mode==='all' || mode==='formulas') && this.canPasteFormulas(store,text,changeCount);
    if (translate && snapshot.compacted)
      throw Error('Copy a continuous range of formulas. Show filtered rows first or choose Paste Special and Values.');
    if (translate && snapshot.layout!==snapshot.scope.layout)
      throw Error('The worksheet layout changed. Copy the cells again before pasting formulas.');
    // Named references keep their identity. Never substitute an identically spelled
    // local name on another worksheet without an explicit choice by the author.
    const names=(name,on)=>{
      const known=store.formulaNames?.(name,on);
      if (on===undefined && snapshot.names?.(name)!==known)
        throw Error('The name '+name+' refers to something different on this worksheet. Qualify it with the sheet name before copying.');
      return known;
    };
    const translators=new Map();
    const sheets=translate && store.formulaSheetNames?.();
    const {cols,rows,repeats}=pasteFootprint(destination.col(0),destination.row(0),text,destination.range);
    if ((repeats>1 || translate) && mode!=='values') {
      // Formula text and local notes can dwarf the plain clipboard text.
      let total=utf8Length(text);
      for (const row of source) for (const cell of row) {
        if (mode!=='formats' && cell.formula) total+=utf8Length(cell.formula);
        if ((mode==='all' || mode==='formats') && cell.format) total+=utf8Length(JSON.stringify(cell.format));
        if (mode==='all' && cell.comment) total+=utf8Length(JSON.stringify(cell.comment));
      }
      if (total*repeats>CSV_FILE_LIMIT) throw new Error('The repeated paste is too large. Select a smaller range.');
    }
    const edits = [], dates = [], deltas = {formats:[],comments:[]};
    let height = store.rows, width = store.columns.length, bytes = 0, formulas = false;
    function replace(map, key, value) {
      const old = store[map].get(key);
      if (old === value) return;
      deltas[map].push([key,old,value]);
      bytes += 96 + 2 * JSON.stringify([old,value]).length;
    }
    for (let y=0; y<rows; y++) for (let x=0; x<cols; x++) {
      const row=source[y%source.length], cell=row[x%row.length];
      const c = destination.col(x), r = destination.row(y);
      if (r < 0 || r >= MAX_ROWS || c < 0 || c >= MAX_COLS) throw new Error('This exceeds the Excel worksheet dimensions.');
      const key = c + ',' + r;
      width = Math.max(width,c+1);
      height = Math.max(height,r+1);
      if (mode !== 'formats') {
        if (translate && (cell.formula || cell.child)) {
          if (store.readOnly(c,r) && !store.replaceable(c,r)) throw Error(store.protectedFormula(c,r));
          if (cell.formula) {
            if (!cell.expression) throw Error('This formula cannot be copied here. Choose Paste Special and Values to copy the result.');
            let move=translators.get(cell);
            if (!move) {
              move=formulaTranslator(cell.expression,sheets,names);
              translators.set(cell,move);
            }
            const body=move(r-cell.r,c-cell.c);
            copies.set(key,{body,dynamic:cell.dynamic});
          }
          if (mode==='formulas') {
            const style=store.implicitTimeStyle(c,r);
            if (style) dates.push([key,style]);
          }
          edits.push([c,r,'','blank']);
        } else if (cell.formula && !snapshot.cutting && mode !== 'values') {
          formulas = true;
          const literal = cell.formula.startsWith('=') ? cell.formula : '=' + cell.formula;
          edits.push([c,r,literal,'text']);
        } else {
          if (cell.unavailable) throw new Error(cell.unavailable);
          edits.push([c,r,cell.text,cell.kind,cell.number]);
        }
      }
      if (mode === 'all' || mode === 'formats') replace('formats',key,copiedFormat(store,key,cell.format));
      if (mode === 'all') replace('comments',key,cell.comment);
    }
    function restore(side) {
      for (const name in deltas) for (const delta of deltas[name]) {
        const value = delta[side], map = store[name];
        if (value === undefined) map.delete(delta[0]);
        else map.set(delta[0],value);
      }
    }
    const metadata = dates.length ? store.changeEntries('formats', dates, valueFormats) :
      deltas.formats.length || deltas.comments.length ? {bytes, undo:()=>restore(1), redo:()=>restore(2), formats:deltas.formats} : undefined;
    // Formats alone say anew what the numbers beneath them are.
    const changed = mode === 'formats' && metadata ? store.changeFormats(metadata, height, width) : store.apply(edits, height, width, [], metadata, false, true, copies);
    const message = changed && copies.size ? 'Pasted formulas with adjusted references · Undo restores the previous cells' : formulas ? 'Pasted formulas as text. Type a formula to calculate it.' :
      changed ? 'Pasted selection · Undo restores the previous cells' : 'No cells changed';
    return {changed, message};
  }
}
