import {loadLayout,layoutEdit} from './worksheet-layout.mjs';
import { loadGraphicalModels } from './graphical-book.mjs';
import { GridStore, columnName, kindIndex, editHistory } from './store.mjs';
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
  const wanted = name.toUpperCase(), rest = formula.replace(/"[^"]*"/g, ' ').toUpperCase();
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
    this.revision++;
    this.usedSheetRemoved = false;
    // The engine includes functions inside Excel defined names, which the page never receives.
    this.readsVisibility = workbook.formulaInputs?.hiddenRows;
    this.readsTabs = workbook.formulaInputs?.tabs;
    this.readsFormat = workbook.formulaInputs?.format;
    this.readsNewSheets = undefined;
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
      sheet.rColumns?.forEach((metadata,c) => { store.col(c).rMetadata = metadata; });
      return {
        rColumns: sheet.rColumns, rRowNames: sheet.rRowNames, rRowNamesType: sheet.rRowNamesType, rObjectName: sheet.rObjectName, rObjectType: sheet.rObjectType,
        rNaLevelMembers: sheet.rNaLevelMembers, rAmbiguousDates: sheet.rAmbiguousDates,
        // An R table that is saved back only while unchanged (r-data.mjs) is fingerprinted as opened.
        rFingerprint: rTableGuarded(sheet) ? rTableFingerprint(store) : undefined,
        name: sheet.name,
        hidden: sheet.hidden,
        sourceName: workbook.id && !workbook.dataCopy ? sheet.name : null,
        initialSpans: store.hiddenSpans,
        initialLock: store.locked,
        get hiddenSpans() { return store.hiddenSpans; },
        set hiddenSpans(value) { store.hiddenSpans = value; },
        get mergedRegions() { return store.mergedRegions; },
        date1904: !!sheet.date1904,
        lettersOnly: !!workbook.dataCopy,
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
    return Math.max(0, sheets.findIndex(s => !s.hidden));
  }
  // The workbook has been saved to Excel under this name. The metadata that the forms and the Tutor read has the name of its file, and a
  // notice that asks for the save has had its day.
  saved(name) {
    this.name = String(name);
    this.importNotice = this.savedNotice;
  }
  // How many formula cells the workbook has now; formulaCount is what the file held.
  get formulaCells() {
    return this.formulaCount && this.sheets.reduce((total,{store})=>store.cols.reduce((n,col)=>n+col.formula.size,total),0);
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
  changed() {
    this.revision++;
    this.edited = true;
    const changed = this.resultsChanged();
    for (const sheet of this.sheets) sheet.store.formulasStale = changed;
  }
  // Excel calculated the formula results in the file, and StatsDirect calculates none. They hold while each cell keeps its value and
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
  // Visits the cells a save must write, as (sheetIndex, col, row, text, kind). For a workbook
  // backed by a file: loaded cells edited since loading (including those now blank), then
  // cells never in the file. Otherwise every populated cell, with a new worksheet's column
  // titles as row 0 and its data shifted down one row.
  // With allValues (the Excel 97-2003 data copy, which keeps values alone), a formula, array, spill or data-table result
  // that may be out of date or was never saved is refused, as the R data export refuses it, rather than written as a
  // constant.
  exportCells(visit, allValues = false) {
    if (allValues && this.sheets.some(({store}) => store.firstUnavailableResult())) throw new Error('Recalculate formula results in Excel before exporting an Excel 97–2003 data copy.');
    this.sheets.forEach(({store}, sheetIndex) => {
      if (!this.imported) store.columns.forEach((text, col) => visit(sheetIndex, col, 0, text, 'text'));
      const push = (col, row, text) => visit(sheetIndex, col, this.imported ? row : row + 1, text, store.kind(col, row));
      if (this.imported && this.backed && !allValues) {
        for (const [key, original] of store.originals) {
          const [col, row] = key.split(',').map(Number), text = store.get(col, row);
          if (text !== original.text || store.kind(col, row) !== original.kind) push(col, row, text);
        }
        store.forEachCell((col, row, text) => {
          if (text !== '' && !store.loaded(col, row)) push(col, row, text);
        });
      } else store.forEachCell((col, row, text) => {
        if (text !== '') push(col, row, text);
      });
    });
  }
  export() {
    const sheets = this.sheets.map(({name}) => ({name, cells: []}));
    this.exportCells((s, col, row, text, kind) => sheets[s].cells.push({col, row, text, kind}));
    return {sheets};
  }
  // The same cells as typed column records per sheet, for snapshot.mjs encodeSnapshot.
  exportColumns(allValues = false) {
    const sheets = this.sheets.map(({name, store}) => ({name, store, columns: new Map()}));
    this.exportCells((s, col, row, text, kind) => {
      const sheet = sheets[s];
      let b = sheet.columns.get(col);
      if (!b) sheet.columns.set(col, b = {col, rows: [], kinds: [], nums: [], texts: new Map(), formulas: new Map()});
      const i = b.rows.length, k = kindIndex(kind);
      b.rows.push(row); b.kinds.push(text === '' ? 0 : k);
      const n = kind === 'number' ? Number(text) : NaN;
      b.nums.push(n); if (text !== '' && Number.isNaN(n)) b.texts.set(i, text);
    }, allValues);
    return {sheets: sheets.map(({name, store, columns}) => ({name, columns: [...columns.values()].sort((a, b) => a.col - b.col), inserts: store.inserts.map(i => ({col: i.col, count: i.count}))}))};
  }
}
