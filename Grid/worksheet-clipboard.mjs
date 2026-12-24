import {MAX_COLS, MAX_ROWS, delimitedText, parseDelimited, CSV_FILE_LIMIT, utf8Length} from './store.mjs';
import {pasteFootprint} from './worksheet-view.mjs';
export {clipboardCells} from './worksheet-view.mjs';

// The store normally streams a plain paste. An explicit target that exactly
// tiles the source is bounded by pasteFootprint and applied in one Undo step.
export function pasteBlock(store,x,y,text,range) {
  if (!range || (range.width===1 && range.height===1)) return store.paste(x,y,text);
  const {cols,rows,repeats}=pasteFootprint(x,y,text,range);
  if (repeats===1) return store.paste(x,y,text);
  const source=parseDelimited(text), edits=[];
  for (let r=0; r<rows; r++) {
    const row=source[r%source.length];
    for (let c=0; c<cols; c++) edits.push([x+c,y+r,row[c%row.length]]);
  }
  return store.apply(edits);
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

// Only plain text crosses the app clipboard. Rich cell data is local to the
// originating workbook until the macOS general pasteboard changes.
export class WorksheetClipboard {
  #snapshot;
  capture(store, rows, columns, token) {
    const text = delimitedText(store, rows, columns);
    const cells = rows.map(r => columns.map(c => {
      const key = c + ',' + r;
      return {
        text: store.get(c,r), kind: store.kind(c,r), formula: store.formula(c,r),
        unavailable: store.formulaUnavailable(c,r),
        format: store.formats.get(key), comment: store.comments.get(key)
      };
    }));
    this.#snapshot = {token, text, cells, stylesOmitted:!!store.stylesOmitted};
    return text;
  }
  written(token, changeCount) {
    if (this.#snapshot?.token === token && Number.isInteger(changeCount)) this.#snapshot.changeCount = changeCount;
  }
  clear() { this.#snapshot = undefined; }
  paste(store, destination, {mode,text,changeCount}) {
    if (store.locked) throw new Error('This worksheet is locked.');
    if (!['all','values','formulas','formats'].includes(mode)) throw new Error('Choose what to paste.');
    if (typeof text !== 'string') throw new Error('The clipboard does not contain text to paste.');
    const snapshot = this.#snapshot;
    if (!snapshot || !Number.isInteger(changeCount) || snapshot.changeCount !== changeCount || text !== snapshot.text) {
      if (mode === 'formats') throw new Error('Copy cells in this workbook first. Plain text has no cell formats.');
      const changed = pasteBlock(store,destination.col(0),destination.row(0),text,destination.range);
      const message = mode === 'values' ? 'Pasted values' : 'Pasted plain text. StatsDirect keeps formula text without calculating it.';
      return {changed,message};
    }
    if ((mode==='formats' || mode==='all') && (snapshot.stylesOmitted || store.stylesOmitted))
      throw new Error('Some Excel cell formats are unavailable. Paste values or copy the formats in Excel.');
    const source=snapshot.cells;
    const {cols,rows,repeats}=pasteFootprint(destination.col(0),destination.row(0),text,destination.range);
    if (repeats>1 && mode!=='values') {
      // Formula text and local notes can dwarf the plain clipboard text.
      let total=utf8Length(text);
      for (const row of source) for (const cell of row) {
        if (mode!=='formats' && cell.formula) total+=utf8Length(cell.formula);
        if ((mode==='all' || mode==='formats') && cell.format) total+=utf8Length(JSON.stringify(cell.format));
        if (mode==='all' && cell.comment) total+=utf8Length(JSON.stringify(cell.comment));
      }
      if (total*repeats>CSV_FILE_LIMIT) throw new Error('The repeated paste is too large. Select a smaller range.');
    }
    const edits = [], deltas = [];
    let height = store.rows, width = store.columns.length, bytes = 0, formulas = false;
    function replace(map, key, value) {
      const old = store[map].get(key);
      if (old === value) return;
      deltas.push({map,key,old,value});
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
        if (cell.formula && mode !== 'values') {
          formulas = true;
          const literal = cell.formula.startsWith('=') ? cell.formula : '=' + cell.formula;
          edits.push([c,r,literal,'text']);
        } else {
          if (cell.unavailable) throw new Error('Recalculate and save the workbook in Excel before copying formula results as values.');
          edits.push([c,r,cell.text,cell.kind]);
        }
      }
      if (mode === 'all' || mode === 'formats') replace('formats',key,copiedFormat(store,key,cell.format));
      if (mode === 'all') replace('comments',key,cell.comment);
    }
    function restore(side) {
      for (const delta of deltas) {
        const value = delta[side], map = store[delta.map];
        if (value === undefined) map.delete(delta.key);
        else map.set(delta.key,value);
      }
    }
    const metadata = deltas.length ? {bytes, undo:()=>restore('old'), redo:()=>restore('value')} : undefined;
    const changed = store.apply(edits, height, width, [], metadata);
    const message = formulas ? 'Pasted formulas as text. StatsDirect does not calculate worksheet formulas.' :
      changed ? 'Pasted selection · Undo restores the previous cells' : 'No cells changed';
    return {changed, message};
  }
}
