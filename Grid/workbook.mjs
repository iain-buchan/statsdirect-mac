import {loadLayout,layoutEdit} from './worksheet-layout.mjs';
import { loadGraphicalModels } from './graphical-book.mjs';
import { capitals, namesOf, savedFormula } from './formula-entry.mjs';
import { GridStore, columnName, kindIndex, editHistory } from './store.mjs';
import { hasArrays } from './formula-session.mjs';
import { rangeNow } from './worksheet-shifts.mjs';
import { rTableFingerprint, rTableGuarded } from './r-data.mjs';
// The kind rules live in the store now; this wrapper keeps the old call sites working.
export function cellKind(store, c, r) {
  return store.kind(c, r);
}
// Text that the date selections read as a date (FullEngine HostParameters.ParseDate).
const DATE_TEXT = /^(\d{4})-(\d{2})-(\d{2})(?:[ T](\d{2}):(\d{2}):(\d{2})(?:\.\d{1,7})?)?$/;
export function isDateText(text) {
  const match = DATE_TEXT.exec(text);
  if (!match) return false;
  const [y, mo, d, h = 0, mi = 0, s = 0] = match.slice(1).map(v => Number(v ?? 0));
  const date = new Date(0);
  date.setUTCFullYear(y, mo - 1, d);
  return date.getUTCMonth() === mo - 1 && date.getUTCDate() === d && h <= 23 && mi <= 59 && s <= 59;
}
// A date typed as text above another such date is the first date, not the column's name, as in
// Windows 5.3.38: ten dates opened without a name used to be read as nine, named by the first.
function dateAboveAnother(store, c) {
  if (!isDateText(store.get(c, 0))) return false;
  for (let r = 1, rows = store.rows; r < rows; r++)
    if (store.kind(c, r) === 'text' && isDateText(store.get(c, r))) return true;
  return false;
}
// Whether rows that Excel hides, or filters out, hold anything. Analyses omit these rows.
export const showsHiddenRows = sheet => (sheet.hiddenSpans ?? []).some(span => !span.columns && span.first < sheet.store.usedRows());

// Hidden positions as loaded and now, one axis at a time.
function hiddenAxisDiffers(now, loaded, columns = false) {
  if (now === loaded) return false;
  const axis = spans => (spans ?? []).filter(s => !!s.columns === columns), a = axis(now), b = axis(loaded);
  return a.length !== b.length || a.some((s, i) => s.first !== b[i].first || s.last !== b[i].last);
}
// Whether a formula may take a value from this worksheet: it names the sheet or a run of sheets, or it has INDIRECT or a defined name,
// whose cells are not known here.
function mayReadSheet(formula, name) {
  const wanted = capitals(name), rest = capitals(formula.replace(/"[^"]*"/g, ' '));
  let named = false;
  const outside = rest.replace(/'((?:[^']|'')+)'!|([^\s'"()+\-*\/^&=<>,;{}!%]+)!/g, (_, quoted, plain) => {
    const sheet = quoted?.replace(/''/g, "'") ?? plain;
    if (sheet === wanted || sheet.includes(':')) named = true;
    return ' ';
  });
  // A short defined name or table like Amt or Tbl is not a column unless used as a whole-column reference.
  const tokens = outside.replaceAll('$','').replace(/\b[A-Z]{1,3}\s*:\s*[A-Z]{1,3}\b/g,' ');
  return named || (tokens.match(/[A-Z_\\\u0080-\uFFFF][\w.\\\u0080-\uFFFF]*(?:\s*\()?/g) ?? []).some(word => word.endsWith('(')
    ? /^INDIRECT\b/.test(word) : !/^(?:[A-Z]{1,3}\d+|TRUE|FALSE)$/.test(word));
}
// Whether a formula could take a value from a worksheet added later: by INDIRECT, or by a run of worksheets it may stand in.
function mayReadNewSheet(formula) {
  const rest = formula.replace(/"[^"]*"/g, ' ');
  return /\bINDIRECT\s*\(/i.test(rest) || /'[^']*:(?:[^']|'')*'!|[^\s'"()+\-*\/^&=<>,;{}!%:]+:[^\s'"()+\-*\/^&=<>,;{}!%:]+!/.test(rest);
}

export class WorkbookStore {
  constructor(example) {
    this.revision = 0;
    this.acceptances = 0;
    this.name = 'PEFR data';
    this.sheets = [{
      name: 'PEFR',
      hidden: false,
      store: new GridStore(example)
    }];
    this.imported = false;
    this.formulaCount = 0;
    this.edited = false;
    if (!example) this.load({name: 'Untitled', formulaCount: 0, sheets: [{name: 'Sheet 1', columns: 8, rows: 100, headerRow: false, cells: []}]});
  }
  // A sheet carries either `cells` ({col,row,text,kind,formula,...}) or per-column `batches`
  // ({col, rows, nums, texts}) with a `kindOf(text)` function, as produced by the CSV loader.
  load(workbook) {
    this.copyScope={};
    this.revision++;
    this.usedSheetRemoved = false;
    // The engine includes functions inside Excel defined names, which the page never receives.
    this.formulaTables=workbook.calculation?.tables??[];
    this.formulaNames=namesOf(workbook.formulaSession?.names);
    this.readsVisibility = workbook.formulaInputs?.hiddenRows;
    this.readsTabs = workbook.formulaInputs?.tabs;
    this.readsFormat = workbook.formulaInputs?.format;
    this.readsNewSheets = undefined;
    // Sheet getters outlive loading. Capture only the flags they need so the
    // decoded workbook and its typed snapshot can be collected immediately.
    const {id,dataCopy}=workbook;
    const sheets = workbook.sheets.map(sheet => {
      const store = new GridStore();
      store.columns = Array.from({
        length: Math.max(1, sheet.columns)
      }, (_, c) => columnName(c));
      store.rows = Math.max(100, sheet.rows);
      store.excelRows = true;
      store.date1904 = !!sheet.date1904;
      store.csvRows = sheet.csvRows ?? 0;
      store.hiddenSpans = sheet.hiddenSpans ?? [];
      store.locked = !!sheet.locked;
      store.lockProtected = !!sheet.lockProtected;
      store.formulaRegions = sheet.formulaRegions ?? [];
      store.savedSpills=store.formulaRegions.filter(a=>a.arrayKind==='dynamic' &&
        (a.firstRow!==a.lastRow || a.firstColumn!==a.lastColumn));
      store.arrayMetadata = sheet.arrayMetadata === true;
      if(Array.isArray(sheet.protectedFormulaCells))
        store.protectedFormulaCells=new Set(sheet.protectedFormulaCells.map(x=>x.join(',')));
      loadLayout(store,sheet);
      // A sheet carries typed `columnar` records (decoded from a snapshot file), per-column
      // `batches` from the CSV loader, per-cell `cells`, or a combination.
      if (sheet.columnar) store.setLoadedColumns(sheet.columnar);
      if (sheet.batches) store.setLoadedBatches(sheet.batches, sheet.kindOf ?? (() => 'text'));
      if (sheet.cells?.length || !(sheet.columnar || sheet.batches)) store.setLoaded(sheet.cells ?? []);
      let headerRow = sheet.headerRow;
      if (headerRow === undefined) {
        let any = false, all = true;
        for (let c = 0; c < store.columns.length; c++) {
          if (store.get(c, 0) === '') continue;
          any = true;
          if (store.kind(c, 0) !== 'text' || store.formula(c, 0) || dateAboveAnother(store, c)) all = false;
        }
        headerRow = any && all;
      }
      store.headerRow = headerRow;
      // Until its arrays have been worked out here, the ranges that the file gives them say which of two that want the same cells has them.
      if (store.savedSpills.length && hasArrays(store))
        store.contestedRanges = store.savedSpills.map(a => ({firstColumn: a.firstColumn, firstRow: a.firstRow, lastColumn: a.lastColumn, lastRow: a.lastRow, formula: store.formula(a.firstColumn, a.firstRow)}));
      sheet.rColumns?.forEach((metadata,c) => { store.col(c).rMetadata = metadata; });
      return {
        rColumns: sheet.rColumns, rRowNames: sheet.rRowNames, rRowNamesType: sheet.rRowNamesType, rObjectName: sheet.rObjectName, rObjectType: sheet.rObjectType,
        rNaLevelMembers: sheet.rNaLevelMembers, rAmbiguousDates: sheet.rAmbiguousDates,
        // An R table that is saved back only while unchanged (r-data.mjs) is fingerprinted as opened.
        rFingerprint: rTableGuarded(sheet) ? rTableFingerprint(store) : undefined,
        name: sheet.name,
        hidden: sheet.hidden,
        sourceName: id && !dataCopy ? sheet.name : null,
        initialSpans: store.hiddenSpans,
        initialLock: store.locked,
        get hiddenSpans() { return store.hiddenSpans; },
        set hiddenSpans(value) { store.hiddenSpans = value; },
        get mergedRegions() { return store.mergedRegions; },
        date1904: !!sheet.date1904,
        lettersOnly: !!dataCopy,
        store
      };
    });
    if (!sheets.length) throw new Error('The workbook contains no worksheets.');
    this.sheets = sheets;
    this.sourceSheets = sheets.slice();
    this.structureProtected = !!workbook.structureProtected;
    this.name = workbook.name;
    this.graphicalModelsWarning = loadGraphicalModels(this, workbook);
    this.imported = true;
    this.backed = !!workbook.id && !workbook.dataCopy;
    this.importNotice = workbook.importNotice ?? '';
    this.savedNotice = workbook.savedNotice ?? this.importNotice;
    this.formulaCount = workbook.formulaCount;
    this.edited = false;
    if(this.authoringEnabled)this.enableFormulaAuthoring();
    // The app says whether its formula engine opened a session for this workbook (formula-session.mjs).
    this.session?.opened(workbook.formulaSession, workbook.calculation);
    this.calculator?.load(workbook.calculation);
    return Math.max(0, sheets.findIndex(s => !s.hidden));
  }
  get hasAuthoredFormulas(){return this.sheets.some(s=>s.store.authoredFormulas.size>0);}
  // Formulas can be typed in every worksheet that the page can edit: a new one, one of an Excel workbook, and one from a text or an R file.
  enableFormulaAuthoring(){
    this.authoringEnabled=true;
    for(const sheet of this.sheets){
      const store=sheet.store;
      store.formulaAuthoring=this.imported;
      store.formulaWorkbook=this.copyScope;
      store.formulaSheetNames=()=>this.sheets.map(s=>s.name);
      // The names are those of the file, which knows a worksheet by the name it had there.
      store.formulaNames=(name,on)=>this.formulaNames?.(name,
        (on===undefined ? sheet : this.sheets.find(s=>capitals(s.name)===capitals(on)))?.sourceName ?? '');
      store.beforeFormula=(body,c,r)=>this.beforeFormula(sheet,c,r);
      store.formulaHold=()=>this.calculator?.state?.status==='blocked' ? this.calculator.state.message : '';
      store.beforeRewording=op=>this.beforeRewording(op);
      store.formulaTexts=()=>this.formulaTexts();
      store.reworded=texts=>this.reworded(texts);
    }
  }
  // Whether the formula session can be opened with the worksheets as they stand (FormulaSession.begin). It can while the page has every
  // formula as the user typed it: in a workbook that came without formulas and has no session yet, or whose session could not follow a
  // change. A workbook that came with formulas or defined names has its session from the file that they are in. No other knows which of
  // the file's results are on hold, also of a formula that something has taken the place of and that Undo brings back.
  get canBegin(){
    const {session,calculator}=this;
    if(!session?.open || !calculator || calculator.off===null && !calculator.problem && !session.outrun || this.textsAwaited)return false;
    if(this.backed && (session.declined!==null || this.formulaNames || this.formulaCount) || this.sheets.some(s=>s.date1904))return false;
    return this.sheets.every(({store})=>store.cols.every((col,c)=>{
      for(const r of col.formula.keys())if(!store.authoredFormulas.has(c+','+r))return false;
      return true;
    }));
  }
  // Whether a formula can be entered in this cell; an error says why it cannot.
  beforeFormula(sheet,c,r){
    if(!this.sheets.includes(sheet))throw Error('Choose a cell in the current workbook.');
    const {calculator,session}=this;
    // Results on hold for their differences are no reason to refuse a formula: such a hold lies on those formulas alone.
    if(calculator && !this.canBegin){
      if(calculator.problem)throw Error('Formula results are on hold. Save the workbook and open it again before entering a formula.');
      if(calculator.off!==null)throw Error('The formulas of this workbook are not calculated here, so none can be entered. '+
        (this.sheets.some(s=>s.date1904) ? 'It counts its dates from 1904, which StatsDirect does not calculate yet.' : calculator.off));
    }
    for(const table of this.formulaTables??[]){
      if(table.sheet!==sheet.sourceName)continue;
      const bounds=/^([A-Z]+)([1-9]\d*):([A-Z]+)([1-9]\d*)$/i.exec(table.range);
      const column=letters=>Array.from(letters.toUpperCase()).reduce((n,ch)=>n*26+ch.charCodeAt(0)-64,0)-1;
      if(!bounds || rangeNow(sheet.store,{firstColumn:column(bounds[1]),firstRow:bounds[2]-1,lastColumn:column(bounds[3]),lastRow:bounds[4]-1})
          .some(a=>a.firstColumn<=c && c<=a.lastColumn && a.firstRow<=r && r<=a.lastRow))
        throw Error('Choose a cell outside the Excel table.');
    }
  }
  // Rows, columns or cells are about to move (`op`), or a worksheet to go or to take another name. Formulas typed here are kept as they
  // read, and only the formula session can say how they read afterwards: a change that it cannot follow is refused.
  beforeRewording(op){
    if(!this.hasAuthoredFormulas)return;
    const {calculator}=this;
    if(!calculator || calculator.off!==null || calculator.problem)
      throw Error('Formula results are on hold. Save the workbook and open it again before changing rows, columns or worksheets.');
    if(op && !/^(?:insert|delete)/.test(op.kind))
      throw Error('Insert or delete the entire row or column. Once a formula has been typed here, single cells cannot be shifted until the workbook is saved and opened again.');
  }
  // How the formulas typed here read before such a change, for its Undo.
  formulaTexts(){
    const typed=new Map();
    let bytes=0;
    for(const {store} of this.sheets)if(store.authoredFormulas.size){
      typed.set(store,{formulas:new Map(store.authoredFormulas),stale:new Set(store.staleTexts)});
      for(const wire of store.authoredFormulas.values())bytes+=160+2*wire.length;
    }
    return {typed,bytes};
  }
  // Such a change has been made (`texts` null) or taken back (what formulaTexts gave before it). Until the formula session has said how
  // the formulas read now (EngineCalculation.answered), the text of one of the file's is not known, and one typed here is still the old one.
  reworded(texts){
    if(this.copyScope) this.copyScope.layout=(this.copyScope.layout??0)+1;
    for(const {store} of this.sheets){
      if(this.calculator){store.calcRewrites=new Map();store.formulaTextsUnknown=true;}
      store.formulaValidation.clear();
      if(!texts)store.staleTexts=new Set([...store.authoredFormulas].flatMap(([key,wire])=>wire==='~C~'?[]:[key]));
    }
    for(const [store,{formulas,stale}] of texts?.typed??[]){store.retype(new Map(formulas));store.staleTexts=new Set(stale);}
  }
  get textsAwaited(){return this.sheets.some(({store})=>store.staleTexts.size>0);}
  // Once every formula typed here reads as the worksheets stand, as a save needs it, or once it is clear that it will not. The save also
  // names the ranges that the arrays fill and the formulas on hold, so it waits for the results of the last change, but for them alone no
  // longer than `patience` (ms): without them it says of a formula what holds in any case (EngineCalculation.holdsForSave).
  async formulasSettled(patience=10000){
    const until=Date.now()+patience, awaited=()=>this.textsAwaited || this.calculator?.state?.status==='pending';
    for(let queue;awaited() && this.session?.active && queue!==this.session.queue;){
      queue=this.session.queue;
      if(this.textsAwaited){await queue;continue;}
      let timer;
      const late=await Promise.race([queue.then(()=>false),new Promise(done=>{timer=setTimeout(done,Math.max(0,until-Date.now()),true);})]);
      clearTimeout(timer);
      if(late)return;
    }
  }
  // The workbook has been saved to Excel under this name. The metadata that the forms and the Tutor read has the name of its file, and a
  // notice that asks for the save has had its day.
  saved(name) {
    this.name = String(name);
    this.importNotice = this.savedNotice;
  }
  // How many formula cells the workbook has now; formulaCount is what the file held.
  get formulaCells() {
    return (this.formulaCount || this.hasAuthoredFormulas) ? this.sheets.reduce((total,{store})=>store.cols.reduce((n,col)=>n+col.formula.size,total),0) : 0;
  }
  // Undo and Redo act on the whole workbook, as on Windows: the latest edit first, whichever worksheet holds it. Each returns the place
  // of the worksheet that changed, or -1 when there is nothing to undo or to redo.
  worksheetEdits(target,proposed=[],valuesOnly=false) {
    let any=this.sheets.length !== this.sourceSheets?.length;
    const edits=this.sheets.map((sheet,index)=>{
      const edit=layoutEdit(sheet,sheet===target?proposed:[],valuesOnly);
      if (this.sourceSheets?.[index] !== sheet || sheet.sourceName && sheet.sourceName!==sheet.name ||
          Object.keys(edit).length>2 || sheet.renamed) any=true;
      return edit;
    });
    return any?edits:undefined;
  }
  undoSheet() {
    let sheet = -1, latest = 0;
    this.sheets.forEach(({store}, i) => { const step = store.undoStack.at(-1); if (step && step.order > latest) { latest = step.order; sheet = i; } });
    // The history budget is per sheet. Do not skip an expired change on a
    // different tab, such as an edit to the sheet this step would remove.
    return this.sheets.some(({store}) => store.expiredOrder > latest) ? -1 : sheet;
  }
  redoSheet() {
    let sheet = -1, earliest = Infinity;
    this.sheets.forEach(({store}, i) => {
      const step = store.redoStack.at(-1);
      if (step && step.undone > editHistory.edited && step.order < earliest) { earliest = step.order; sheet = i; }
    });
    return sheet;
  }
  undo() {
    const current=this.sheets[this.undoSheet()];
    return current?.store.undo() ? this.sheets.indexOf(current) : -1;
  }
  redo() { const sheet = this.redoSheet(); return sheet >= 0 && this.sheets[sheet].store.redo() ? sheet : -1; }
  // What a read goes by to know that it still stands. Every edit raises it, and so does taking the results that were on hold
  // (EngineCalculation.accept): that is no edit, and yet cells hold other values then, and arrays reach further.
  get contentRevision() { return this.revision + this.acceptances; }
  changed() {
    this.revision++;
    this.edited = true;
    // The first formula that is typed in a workbook without a formula session opens one, and so does an Undo that goes back past the
    // beginning of the session.
    if ((this.hasAuthoredFormulas || this.session?.outrun) && this.canBegin) { this.session.begin(); this.calculator.begin(); }
    this.session?.changed();
    // The calculator marks every formula stale at once, on Undo too, until the session has answered.
    if (this.calculator) this.calculator.calculate();
    else {
      const changed = this.resultsChanged();
      for (const sheet of this.sheets) sheet.store.formulasStale = changed;
    }
  }
  // Where the formulas are not calculated here, the file results hold while each cell keeps its value and
  // its place, except where a formula can itself read the sheet structure, formatting or visibility.
  // Compare against the loaded state so Undo restores the use of the saved results.
  // WorkbookIO.cs, Save, keeps the saved results by the same rule.
  resultsChanged() {
    if (this.usedSheetRemoved) return true;
    const changed = this.sheets.filter(({store}) => store.valueSteps > 0);
    if (changed.some(sheet => !this.sourceSheets || this.sourceSheets.includes(sheet))) return true;
    this.readsNewSheets ??= this.sheets.some(({store}) => store.someFormula(mayReadNewSheet));
    if (changed.length && this.readsNewSheets) return true;
    if (this.sourceSheets && (this.sourceSheets.length !== this.sheets.length ||
        this.sheets.some((s,i)=>s!==this.sourceSheets[i] || s.sourceName && s.name!==s.sourceName))) {
      this.readsTabs ??= this.sheets.some(({store}) => store.someFormula(text =>
        /\b(?:INDIRECT|SHEETS?|CELL|FORMULATEXT)\s*\(/i.test(text)));
      if (this.readsTabs) return true;
    }
    this.readsFormat ??= this.sheets.some(({store}) => store.someFormula(text => /\bCELL\s*\(/i.test(text)));
    if (this.readsFormat && this.sheets.some(s => {
      const edit=layoutEdit(s);
      return edit.styles || edit.widths || edit.settings?.fontName || edit.settings?.fontSize ||
        edit.hiddenSpans && hiddenAxisDiffers(edit.hiddenSpans,s.initialSpans,true);
    })) return true;
    if (!this.sheets.some(({store, initialSpans}) => hiddenAxisDiffers(store.hiddenSpans, initialSpans))) return false;
    this.readsVisibility ??= this.sheets.some(({store}) => store.someFormula(text => /\b(?:SUBTOTAL|AGGREGATE)\s*\(/i.test(text)));
    return this.readsVisibility;
  }
  // Called as a worksheet is deleted, which Undo cannot bring back.
  sheetRemoved(name, sheets) {
    if (sheets.some(({store}) => store.someFormula(text => mayReadSheet(text, name)))) this.usedSheetRemoved = true;
  }
  // Visits the cells a save must write, as (sheetIndex, col, row, text, kind, formula, the number beneath a date or a time). For a workbook
  // backed by a file: loaded cells edited since loading (including those now blank), then
  // cells never in the file. Otherwise every populated cell, with a new worksheet's column
  // titles as row 0 and its data shifted down one row.
  // With allValues (the Excel 97-2003 data copy, which keeps values alone), a formula, array, spill or data-table result
  // that may be out of date or was never saved is refused, as the R data export refuses it, rather than written as a
  // constant.
  exportCells(visit, allValues = false) {
    if (!allValues && this.textsAwaited) throw new Error('The formulas typed here could not follow the last change of rows, columns or worksheets. Undo that change, then save.');
    for (const {name, store} of allValues ? this.sheets : []) {
      const cell = store.firstUnavailableResult();
      if (!cell) continue;
      const why = store.whyUnusable(...cell);
      throw new Error(why ? `${name}: ${why}` : 'Recalculate formula results in Excel before exporting an Excel 97–2003 data copy.');
    }
    this.sheets.forEach(({store}, sheetIndex) => {
      if (!this.imported) store.columns.forEach((text, col) => visit(sheetIndex, col, 0, text, 'text'));
      const authored=allValues ? null : store.authoredFormulas;
      // A new workbook counts its days from 1900. The dates of one that counts from 1904 go to it by their text.
      const own=!store.date1904 || this.imported && this.backed && !allValues;
      // A shrink can free a position in the ORIGINAL file rectangle. Let
      // the preserving writer verify its old owner in this same transaction.
      const repeat=new Map();
      const released=(col,row)=>{
        if(allValues || !store.formulaAuthoring || !store.savedSpills?.length)return;
        for(const a of store.savedSpills){
          const x=a.firstColumn,y=a.firstRow,key=x+','+y;
          if(col<x||row<y||col>a.lastColumn||row>a.lastRow||col===x&&row===y||
              authored.has(key)||repeat.has(key))continue;
          // While the calculation has stopped nobody knows how the formula reads now. It stays as the file has it (~K~) and gives up its range.
          const body=store.typedExpression(x,y), kept=!body && !!store.formulaHold?.() && !!store.formula(x,y);
          if(!body && !kept || !store.dynamicAnchor(x,y))throw Error('Save and reopen the workbook before using this former array cell.');
          repeat.set(key,[x,y,body]);
        }
      };
      const push = (col,row,text) => {
        released(col,row);
        if (!authored?.size || !authored.has(col+','+row))
          visit(sheetIndex,col,this.imported ? row : row+1,text,store.kind(col,row),undefined,own || store.kind(col,row)!=='datetime' ? store.serialAt(col,row) : NaN);
      };
      if (this.imported && this.backed && !allValues) {
        for (const [key, original] of store.originals) {
          const [col, row] = key.split(',').map(Number), text = store.get(col, row);
          // Undo of clear + literal can restore a file-backed formula
          // after a blank original was recorded for the literal edit.
          if(store.formulaAuthoring && store.formula(col,row))continue;
          if(store.formulaAuthoring && store.formulaResult(col,row)){
            // The user cleared a blocker. Save the deletion, never a projected number.
            if(!authored?.has(key))visit(sheetIndex,col,row,'','blank');
          }else if (text !== original.text || store.kind(col, row) !== original.kind || store.otherNumber(original, col, row)) push(col, row, text);
        }
        store.forEachCell((col, row, text) => {
          if (text !== '' && !store.loaded(col, row) && !store.readOnly(col,row)) push(col, row, text);
        });
      } else store.forEachCell((col, row, text) => {
        // A new file has no backing package. Save the authored anchor
        // once, never its transient projection as blocking literal data.
        if (text !== '' && (allValues || !store.formulaAuthoring || !store.formulaResult(col,row)))
          push(col, row, text);
      });
      if(authored)for(const [key,body] of authored){
        const [col,row]=key.split(',').map(Number);
        released(col,row);
        if(store.formula(col,row)!==body.replace(/^~[CD]~/,''))throw Error('An edited formula moved. Undo the layout change before saving.');
        if(body==='~C~' && !store.formulaResult(col,row))visit(sheetIndex,col,row,store.get(col,row),store.kind(col,row),'='+body,store.serialAt(col,row));
        else visit(sheetIndex,col,row,'','blank','='+(/^~[CD]~/.test(body) ? body : savedFormula(body,store.formulaSheetNames?.(),store.formulaNames)));
      }
      for(const [x,y,body] of repeat.values())visit(sheetIndex,x,y,'','blank',body ? '=~D~'+body : '=~K~');
    });
  }
  export() {
    const sheets = this.sheets.map(({name}) => ({name, cells: []}));
    this.exportCells((s, col, row, text, kind, formula) => sheets[s].cells.push({col, row, text, kind,...(formula?{formula}:{})}));
    return {sheets};
  }
  // The values of every worksheet, for a formula session that is opened with them (FormulaSession.begin).
  exportValues() { return this.sheets.map(({name, store}) => ({name, columns: store.valueColumns()})); }
  // The same cells as typed column records per sheet, for snapshot.mjs encodeSnapshot.
  exportColumns(allValues = false) {
    const sheets = this.sheets.map(({name, store}) => ({name, store, columns: new Map()}));
    this.exportCells((s, col, row, text, kind, formula, number = NaN) => {
      const sheet = sheets[s];
      let b = sheet.columns.get(col);
      if (!b) sheet.columns.set(col, b = {col, rows: [], kinds: [], nums: [], texts: new Map(), formulas: new Map()});
      const i = b.rows.length, k = kindIndex(kind);
      if(formula)b.formulas.set(i,formula);
      b.rows.push(row); b.kinds.push(text === '' ? 0 : k);
      const n = kind === 'number' ? Number(text) : number;
      b.nums.push(n); if (text !== '' && (kind !== 'number' || Number.isNaN(n))) b.texts.set(i, text);
    }, allValues);
    return {sheets: sheets.map(({name, store, columns}) => ({name, columns: [...columns.values()].sort((a, b) => a.col - b.col), inserts: store.inserts.map(i => ({col: i.col, count: i.count}))}))};
  }
}
