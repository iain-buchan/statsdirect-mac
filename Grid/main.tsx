import {filterSaveProblem, requireSavableFilters, requireFilterAccess, dataBlock, oneCell} from './worksheet-filter.mjs';
import {worksheetPrintHTML} from './printing.mjs';
import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { flushSync } from 'react-dom';
import { createRoot } from 'react-dom/client';
import { DataEditorCore as DataEditor, ImageWindowLoaderImpl, sprites, CompactSelection, GridCellKind, type GridCell, type GridSelection, type Item, type DataEditorRef } from '@glideapps/glide-data-grid';
import '@glideapps/glide-data-grid/dist/index.css';
import './style.css';
import {WorksheetRangePicker, type RangePickRequest} from './WorksheetRangePicker';
import {Toolbar} from './toolbar';
import {worksheetCommands} from './worksheet-commands.mjs';
import {worksheetRImport} from './worksheet-r.mjs';
import {hiddenAxes} from './analysis-visibility.mjs';
import {graphicalBook, graphicalSnapshot, canSaveTabularDocument} from './graphical-book.mjs';
import {graphicalSheets, graphicalHeadings, graphicalPlaces, graphicalSelected} from './graphical-headings.mjs';
import {answered, propensityColumns, propensitySheet, selectedColumns} from './propensity-sheet.mjs';
import type {WorksheetCommand} from './WorksheetAnalysis';
import {findCell} from './find.mjs';
import { columnName, delimitedText, MAX_ROWS, MAX_COLS } from './store.mjs';
import { displayText } from './number-format.mjs';
import { percentTyped, readingNote } from './typed-entry.mjs';
import { rDataTables } from './r-data.mjs';
import { csvWorkbook } from './csv.mjs';
import { tutorInfo, tutorData, worksheetAIData, copilotSelection, localSummaryData } from './tutor-data.mjs';
import { aiWorksheetState, selectionAddress, selectionFingerprint, headingCells, worksheetAISelection } from './ai-selection.mjs';
import { measurementColumns, measurementTransfer, pairedDifferencePlot, selectedMeasurementColumns } from './measurement-columns.mjs';
import { decodeSnapshot, encodeSnapshot } from './snapshot.mjs';
import {analysisMetadata, pickedGroupRanges, columnValues, snapshotColumns, requestedSheet, requireWorksheetRevision, requireReadSheet, readRevision} from './analysis-source.mjs';
import {planWriteBack} from './write-back.mjs';
import { WorkbookStore, cellKind } from './workbook.mjs';
import { HiddenPasteDialog } from './HiddenPasteDialog';
import { worksheetView, visibleCells, hiddenPasteAddress } from './worksheet-view.mjs';
import { FrozenRows } from './FrozenRows';
import { freezeLayout } from './worksheet-freeze.mjs';
import { worksheetRenderers } from './worksheet-markers';
import { WorksheetClipboard, clipboardCells, pasteBlock, pastedNote } from './worksheet-clipboard.mjs';
import { WorksheetDialog, needsWorksheetDialog, type DialogRequest } from './WorksheetDialog';
import { hiddenBeside, sortBlock, sortBlocked } from './worksheet-edits.mjs';
import { applyPageSetup, readPageSetup, cellAppearance, columnLabel, columnPixels, fittedWidths, fontFamily,
  visibleActiveCell, visibleColumnIndexes, widthInCharacters } from './worksheet-appearance.mjs';
import { worksheetAction, prepareShift } from './worksheet-actions.mjs';
import { selectAdjacentCell, cellMovement, makeArrowKeyEditor } from './navigation';
import { useColumnDragSelection } from './column-selection';
import { activeAreaAlone, analysisWorksheetSelection, dataSelection, hasMultipleWorksheetAreas, noteSelection, requireOneWorksheetArea, singleWorksheetSelection, worksheetAreas } from './worksheet-selection-policy.mjs';
declare global {
  interface Window {
    webkit?: any;
    statsDirectGrid: any;
  }
}
const workbook = new WorkbookStore();
const worksheetClipboard = new WorksheetClipboard();
let prepared: any = null;
function prepareWriteFrames(request: any, sheetIndex: number) {
  const sliceTarget = request?.sliceTarget;
  const sheet = requestedSheet(workbook, sheetIndex, sliceTarget ?? request), target = sheet.store;
  let range = request?.range;
  if (sliceTarget) {
    requireWorksheetRevision(workbook, target, sliceTarget.revision);
    const {columns} = sliceTarget;
    if (!Array.isArray(columns) || !columns.length || !columns.every((c: any) => Number.isInteger(c) && c >= 0 && c < target.columns.length))
      throw new Error('Refresh worksheet to choose the output location.');
    range = {columns};
  } else if (request?.revision) {
    // One range: the sheet must be the one the analysis read, its cells unchanged, or the results would sit beside (or
    // replace) values they were not computed from.
    try { requireReadSheet(workbook, sheet, request.revision); }
    catch { throw new Error('the worksheet changed after the analysis read it'); }
  }
  const plan = planWriteBack(target, request?.frames, request?.placement, range,
    {backed: workbook.backed, startAtTop: !!sliceTarget});
  const token = crypto.randomUUID();
  prepared = {token, sheet, plan, revision:workbook.revision, versions:workbook.sheets.map(s => [s.store, s.store.version])};
  const inserts = workbook.sheets.map(sh => ({name:sh.name, inserts:[...sh.store.inserts,...(sh === sheet ? plan.inserts : [])]})).filter(sh => sh.inserts.length);
  return {token, inserts, worksheetEdits:workbook.worksheetEdits(sheet,plan.inserts), validate: !!workbook.backed && plan.inserts.length > 0};
}
// Stores a typed snapshot of worksheet columns with the application (POST sdsnapshot://blob)
// and returns {id, bytes}; the engine or another grid reads it back by id.
async function postSnapshot(sheets: any[]) {
  const bytes = encodeSnapshot(sheets);
  const response = await fetch('sdsnapshot://blob', {method: 'POST', body: bytes});
  if (!response.ok) throw new Error('The worksheet snapshot could not be stored.');
  return await response.json();
}
function native(action: string, extra: object = {}) {
  const bridge = window.webkit?.messageHandlers?.statsDirectGrid;
  if (bridge) bridge.postMessage({
    action,
    ...extra
  });
}
globalThis.statsDirectAccent = () => { native('repeatAccent'); return undefined; };
const empty: GridSelection = {
  columns: CompactSelection.empty(),
  rows: CompactSelection.empty()
};
type WorksheetEditCommand = 'cut' | 'copy' | 'paste' | 'clear' | 'selectAll';
type WorksheetContextEvent = {
  bounds: {x: number; y: number};
  localEventX: number;
  localEventY: number;
  preventDefault: () => void;
};
function editingText(element: EventTarget | null) {
  return element instanceof HTMLElement && (element.matches('input,textarea,select') || element.isContentEditable);
}
// WebKit sends a primary click as well as contextmenu for a Mac Control-click.
// Let contextmenu through, but keep Glide from entering its cell editor when the menu closes.
function stopControlClick(event: React.MouseEvent) {
  if (event.button !== 0 || !event.ctrlKey || editingText(event.target)) return false;
  event.stopPropagation();
  return true;
}
function hasSelection(s: GridSelection) { return !!s.current || s.columns.length > 0 || s.rows.length > 0; }
function App() {
  const [sheetIndex, setSheetIndex] = useState(0);
  const store = workbook.sheets[sheetIndex].store;
  const view = useMemo(() => worksheetView(store), [store, store.rows, store.columns.length, store.hiddenSpans]);
  const renderers = useMemo(() => worksheetRenderers(view.rows), [view]);
  const imageWindowLoader = useMemo(() => new ImageWindowLoaderImpl(), []);
  const [dialog,setDialog] = useState<DialogRequest | null>(null);
  const [pendingPaste,setPendingPaste] = useState<{address:string;token:string;text:string;textCells?:any;cut?:boolean} | null>(null);
  // A modal makes the page behind it inert, but native Edit commands and
  // delayed paste callbacks enter through the bridge, outside DOM dispatch.
  const modalOpen=!!(dialog || pendingPaste);
  const modalWasOpen=useRef(false);
  const resize = useRef<{store:typeof store, version:number, widths:Map<number,number>}>();
  const [rangePick,setRangePick]=useState<RangePickRequest|null>(null);
  const [revision, refresh] = useState(0),
    [selection, setSelection] = useState<GridSelection>(empty),
    [message, setMessage] = useState('Ready'),
    [value, setValue] = useState('');
  const grid = useRef<DataEditorRef>(null),
    selectionRef = useRef(selection),
    selectedAll = useRef<GridSelection | null>(null),
    extending = useRef<{event: Event; selection: GridSelection}>();
  const pickOrigin = useRef<{token:string, sheet:number, store:typeof store, version:number, selection:GridSelection}>();
  useEffect(()=>{
    if (modalWasOpen.current && !modalOpen) grid.current?.focus();
    modalWasOpen.current=modalOpen;
  },[modalOpen]);
  // Each selection is noted with the one before it, so that its readers can leave out the cell where the cursor stood
  // when areas were added to it (Windows 5.4.17; worksheet-selection-policy.mjs). Editing commands take the whole selection.
  const lastNoted = useRef<GridSelection>(empty);
  const note = (next: GridSelection): GridSelection => {
    if (next !== lastNoted.current) { noteSelection(lastNoted.current, next); lastNoted.current = next; }
    return next;
  };
  selectionRef.current = note(selection);
  // Keep the physical selection for host requests and commands. Only the controls
  // that talk to Glide (including scrollTo/getBounds) use compact indices.
  const shown = useMemo(() => view.toGrid(selection) as GridSelection, [view, selection]);
  const readSelection = (): GridSelection => dataSelection(note(selectionRef.current));
  const selectionForAnalysis = () => analysisWorksheetSelection(readSelection(),
    {workbook:workbook.revision, sheet:store.version, headerRow:!!store.headerRow});
  const endRangePick = (token:string, restore:boolean) => {
    const origin=pickOrigin.current;
    if (!origin || origin.token !== token) return;
    pickOrigin.current=undefined;
    if (restore && workbook.sheets[origin.sheet]?.store === origin.store && origin.store.version === origin.version) {
      setSheetIndex(origin.sheet);
      selectionRef.current=note(origin.selection);
      setSelection(origin.selection);
    }
    setRangePick(null);
  };
  // Glide computes the new active rectangle but drops earlier areas on Shift.
  // Retain them through the native event, including Glide's window-level handler.
  const beginAreaExtension = (event: Event) => {
    const selection = selectionRef.current;
    if (!selection.current || !hasMultipleWorksheetAreas(selection)) return;
    const extension = {event, selection};
    extending.current = extension;
    setTimeout(() => { if (extending.current === extension) extending.current = undefined; }, 0);
  };
  const selectFromGrid = (displayed: GridSelection) => {
    const next: GridSelection = view.toWorksheet(displayed);
    const extension = extending.current;
    const previous = extension && extension.event.eventPhase !== Event.NONE ? extension.selection : undefined;
    const prior = previous?.current;
    const active = next.current;
    if (previous && prior && active && active.cell[0] === prior.cell[0] && active.cell[1] === prior.cell[1]) {
      setSelection({columns: previous.columns, rows: previous.rows,
        current: {...active, rangeStack: prior.rangeStack}});
    } else setSelection(next);
  };
  const pendingCut = useRef<any>(null);
  const pendingContext = useRef<{
    token: string; selection: GridSelection; store: typeof store; version: number; revision: number;
    shift?: {command:string; options:any};
  } | null>(null);
  const captureContext = (s:GridSelection) => {
    const token = crypto.randomUUID();
    pendingContext.current = {token, selection:s, store, version:store.version, revision:workbook.revision};
    return token;
  };
  const verifyContext = (token:string) => {
    const context = pendingContext.current;
    if (context?.token !== token || context.selection !== selectionRef.current || context.store !== store ||
        context.version !== store.version || context.revision !== workbook.revision || workbook.sheets[sheetIndex]?.store !== store)
      throw new Error('The worksheet or selection changed. Open the menu again on the cells you want.');
    return context;
  };
  const valueEdit = useRef<{store: typeof store; cell: Item; version: number; original: string; text: string}>();
  const inlineEdit = useRef<() => void>();
  const inlinePending = useRef(false);
  const inlineOrigin = useRef<{store:typeof store, version:number, cell?:Item}>();
  const worksheetEditor = useMemo(() => makeArrowKeyEditor((finish,pending=false) => {
    if (inlineEdit.current !== finish) {
      inlineOrigin.current = finish ? {store, version:store.version, cell:selectionRef.current.current?.cell} : undefined;
    }
    inlineEdit.current = finish;
    if (inlinePending.current === pending) return;
    inlinePending.current = pending;
    native('cellValueEditing', {pending: pending || !!valueEdit.current});
  }), [store]);
  const [findOpen,setFindOpen]=useState(false), [findText,setFindText]=useState('');
  const [replaceOpen,setReplaceOpen]=useState(false), [replacement,setReplacement]=useState('');
  const [commandCatalogue, setCommandCatalogue] = useState<WorksheetCommand[]>([]);
  const findInput=useRef<HTMLInputElement>(null), lastFind=useRef('');
  // Focus after React mounts the field; WebKit can suspend animation frames
  // while switching documents or returning from a native save sheet.
  useEffect(()=>{if(findOpen){findInput.current?.focus();findInput.current?.select();}},[findOpen]);
  const showFind=()=>{if(modalOpen || !finishValueEdit())return;setFindOpen(true);findInput.current?.focus();findInput.current?.select();};
  const closeFind=()=>{setFindOpen(false);setReplaceOpen(false);grid.current?.focus();};
  const findNext=(backwards=false)=>{
    if(modalOpen)return;
    const found=findCell(store,findText,lastFind.current===findText?selectionRef.current.current?.cell:null,backwards);
    lastFind.current=findText;
    if(!found){setMessage(findText?'No matching cells in this worksheet':'Enter text to find');return;}
    const [c,r]=found;
    setSelection({...empty,current:{cell:[c,r],range:{x:c,y:r,width:1,height:1},rangeStack:[]}});
    grid.current?.scrollTo(view.columns.rank(c),view.rows.rank(r));setMessage(`Found in ${columnName(c)}${r+1}`);
  };
  const [containerSize, setSize] = useState({
    width: 800,
    height: 400
  });
  const container = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const observer = new ResizeObserver(entries => {
      const {
        width,
        height
      } = entries[0].contentRect;
      setSize({
        width: Math.floor(width),
        height: Math.floor(height)
      });
    });
    if (container.current) observer.observe(container.current);
    return () => observer.disconnect();
  }, []);
  // Hiding data retires anything the user previously authorised the tutor
  // to see, even if an Undo restores the old spans before the next render.
  type Span = {columns?:boolean, first:number, last:number};
  const knownSpans = useRef(new WeakMap<object,Span[]>());
  for (const {store:s} of workbook.sheets) if (!knownSpans.current.has(s)) knownSpans.current.set(s,s.hiddenSpans);
  const changed = useCallback(() => {
    let visibilityChanged = false;
    for (const {store:s} of workbook.sheets) {
      const old=knownSpans.current.get(s), now=s.hiddenSpans;
      if (old && old!==now && (old.length!==now.length || old.some((span,i)=>
          span.first!==now[i].first || span.last!==now[i].last || !!span.columns!==!!now[i].columns)))
        visibilityChanged=true;
      knownSpans.current.set(s,s.hiddenSpans);
    }
    if (visibilityChanged) native('worksheetVisibilityChanged');
    workbook.changed();
    refresh(n => n + 1);
    native('changed');
  }, []);
  // Undo and Redo go through the edits of the whole workbook. As in Excel, a worksheet that changes behind the one shown comes to the front.
  const stepThroughEdits = (redo: boolean) => {
    const spans = store.hiddenSpans;
    const at = redo ? workbook.redo() : workbook.undo();
    if (at < 0) return;
    // Inserting before the current worksheet can swap two stores at the same index.
    if (at !== sheetIndex || workbook.sheets[at]?.store !== store || view.columns.size !== store.columns.length ||
        view.rows.size !== store.rows || store.hiddenSpans !== spans) {
      setSheetIndex(at);
      selectionRef.current = note(empty);
      setSelection(empty);
    }
    // The line under the worksheet described the change that is now undone.
    setMessage(`${redo ? 'Redone' : 'Undone'} in worksheet ${workbook.sheets[at].name}`);
    changed();
  };
  // Keep the field bound to the cell in which typing began. Leaving the field,
  // saving and analysing each commit the whole edit as a single Undo step.
  const finishValueEdit = useCallback((commit = true) => {
    if (commit) inlineEdit.current?.();
    const edit = valueEdit.current;
    if (!edit) return true;
    valueEdit.current = undefined;
    try {
      if (commit && (edit.store.version !== edit.version || !workbook.sheets.some(sheet => sheet.store === edit.store)))
        throw new Error('The worksheet changed while you were typing. Check the cell and enter the value again.');
      if (commit && edit.text !== edit.original && edit.store.type([[...edit.cell, edit.text]])) {
        changed();
        const note = readingNote(edit.text, edit.store.kind(...edit.cell), edit.store.entry(...edit.cell));
        if (note) setMessage(note);
      }
      if (!commit) setValue(edit.original);
      return true;
    } catch (error) {
      setMessage((error as Error).message);
      setValue(edit.store.entry(...edit.cell));
      return false;
    } finally {
      native('cellValueEditing', {pending: inlinePending.current});
    }
  }, [changed]);
  const commitForRead = () => {
    if (!finishValueEdit()) throw new Error('Check the edited worksheet cell before continuing.');
  };
  useEffect(() => {
    const blur = () => { finishValueEdit(); };
    window.addEventListener('blur', blur);
    return () => window.removeEventListener('blur', blur);
  }, [finishValueEdit]);
  const attempt = (fn: () => void) => {
    try {
      fn();
    } catch (error) {
      setMessage((error as Error).message);
    }
  };
  const getCell = useCallback(([x, y]: Item): GridCell => {
    if (x < 0 || y < 0 || x >= view.columns.count || y >= view.rows.count) return {kind: GridCellKind.Loading, allowOverlay: false};
    const c = view.columns.at(x), r = view.rows.at(y);
    const raw = store.get(c, r);
    const kind = cellKind(store, c, r);
    const format = store.formats.get(c + ',' + r);
    const displayData = displayText(raw,kind,format?.numberFormat,workbook.sheets[sheetIndex].date1904);
    const appearance = cellAppearance(format,store.settings);
    // A formula cell, or a cell of an array, spill or data-table result: Excel calculates it, and the store refuses edits to it.
    const locked = store.locked || store.readOnly(c, r);
    // Numbers are edited as text too: Glide's number editor drops what cannot be part of a number, so NA typed over 9 was saved as 0.
    return {
      kind: GridCellKind.Text,
      data: store.entry(c, r),
      numberFormat: store.entryFormat(c, r),   // the cell's editor shows the % of a percentage (navigation.tsx)
      displayData, ...appearance,
      allowOverlay: !locked,
      readonly: locked
    };
  }, [store, view, revision, sheetIndex]);
  const range = () => {
    const s = selectionRef.current;
    if (s.current) return s.current.range;
    return {
      x: s.columns.first() ?? 0,
      y: s.rows.first() ?? 0,
      width: s.columns.length || 1,
      height: Math.max(1, view.visibleUsedRows())
    };
  };
  const editSelection = (action:'copy'|'clear') => {
    const s = selectionRef.current;
    requireOneWorksheetArea(s, action === 'copy' ? 'copy' : 'clear cells');
    if (!hasSelection(s)) throw new Error('Select the cells to ' + action + '.');
    return s;
  };
  const copiedCells = () => {
    const s = editSelection('copy');
    return clipboardCells(store,s,s===selectedAll.current);
  };
  const copy = () => {
    const {rows,cols} = copiedCells();
    return delimitedText(store, rows, cols);
  };
  // The app gives the cells that were text with a copy of its own, from this workbook or another (copiedTextCells).
  const paste = (text: string, confirmedToken?:string, textCells:any=worksheetClipboard.textCells(text)) => {
    if (modalOpen && (!confirmedToken || pendingPaste?.token!==confirmedToken)) return;
    attempt(() => {
      if (store.locked) throw new Error('This worksheet is locked.');
      const s = selectionRef.current;
      if (confirmedToken) {
        verifyContext(confirmedToken);
        pendingContext.current=null;
      }
      requireOneWorksheetArea(s, 'paste');
      if (!hasSelection(s) && store.count())
        throw new Error('Select the cell where the paste should start.');
      const area = range();
      if (!view.columns.count || !view.rows.count) throw new Error('Unhide the rows and columns before pasting.');
      const destination = s===selectedAll.current ? undefined : s.current?.range;
      const address=!confirmedToken && hiddenPasteAddress(view,area.x,area.y,text,destination);
      if (address) {
        setPendingPaste({address,token:captureContext(s),text,textCells});
        return;
      }
      if (pasteBlock(store,area.x,area.y,text,destination,textCells)) {
        changed();
        const note=pastedNote(store,area.x,area.y,text);
        setMessage(note ? 'Pasted data. '+note : 'Pasted data · Undo restores the previous cells');
      }
    });
  };
  const worksheetEdit = (command: WorksheetEditCommand, clipboard?: string, textCells?: any) => attempt(() => {
    if (store.locked && command !== 'copy' && command !== 'selectAll') throw new Error('This worksheet is locked.');
    switch (command) {
      case 'cut': cut(); break;
      case 'copy': {
        const token = crypto.randomUUID();
        const {rows,cols,hiddenRows,hiddenColumns}=copiedCells();
        const text = worksheetClipboard.capture(store,rows,cols,token);
        native('copy', {text,token,hiddenRows,hiddenColumns,textCells:worksheetClipboard.textCells(text)});
        break;
      }
      case 'clear': clear(); break;
      case 'selectAll': {
        if (!view.rows.count || !view.columns.count) { setMessage('There are no visible cells to select.'); break; }
        const all: GridSelection = {...empty, current: {cell: [view.columns.at(0), view.rows.at(0)],
          range: {x: 0, y: 0, width: store.columns.length, height: Math.max(view.rows.at(0) + 1, view.visibleUsedRows())}, rangeStack: []}};
        selectedAll.current = all;
        setSelection(all);
        break;
      }
      case 'paste':
        requireOneWorksheetArea(selectionRef.current, 'paste');
        if (clipboard === undefined) native('paste', {token:captureContext(selectionRef.current)});
        else paste(clipboard, undefined, textCells);
        break;
    }
  });
  // The menus only need eligibility, flags and coordinates. Comment text and
  // dialog defaults are returned locally only on an explicit inspect request.
  // Avoid building a layout manifest on every cursor movement. The save
  // snapshot checks again before allowing a tabular copy to mark us clean.
  const requiresWorkbook = useMemo(() => !canSaveTabularDocument(workbook,'rdata'), [revision,store]);
  const worksheetState = (s:GridSelection) => {
    const active = visibleActiveCell(store,s);
    const comment = active && store.comments.get(active.join(','));
    const hasRows = !!s.rows.length, hasColumns = !!s.columns.length;
    return {
      sheet:workbook.sheets[sheetIndex].name, sheetCount:workbook.sheets.length, requiresWorkbook, dialogOpen:modalOpen,
      visibleSheetCount:workbook.sheets.filter(sh=>!sh.hidden).length,
      multiCell:!!(hasRows||hasColumns||s.current?.rangeStack?.length||(s.current?.range.width??0)>1||(s.current?.range.height??0)>1),
      hasSelection:hasSelection(s), hasRows, hasColumns, locked:!!store.locked, lockProtected:!!store.lockProtected,
      structureProtected:!!workbook.structureProtected, hiddenRows:view.rows.hasHidden, hiddenColumns:view.columns.hasHidden,
      editable:!hasMultipleWorksheetAreas(s), frozen:!!(store.freeze.row || store.freeze.col),
      filtered:!!store.autoFilter, filterBlocked:!!store.filterBlocked, filterRowsBlocked:!!store.filterRowsBlocked,
      hasComment:!!comment, commentVisible:!!comment?.visible,
      ...(active ? {cell:{col:active[0],row:active[1]}} : {}),
    };
  };
  const postedState = useRef('');
  useEffect(() => {
    const state = worksheetState(selection), key = JSON.stringify(state);
    if (postedState.current !== key) {
      postedState.current = key;
      native('worksheetState', state);
    }
  }, [selection, sheetIndex, revision, modalOpen]);
  const worksheetCommand = (command:string, options:any = {}, token?:string) => {
    if (modalOpen && (!dialog || dialog.token!==token || dialog.command!==command))
      return {ok:false,message:'Finish the open worksheet dialog first.'};
    try {
      commitForRead();
      const context = token ? verifyContext(token) : null;
      let selected = selectionRef.current;
      if (command === 'inspect') {
        const active = visibleActiveCell(store,selected), key = active?.join(',');
        const bounds = {columns:store.columns.length, rows:store.rows};
        return {
          ok:true, token:token ?? captureContext(selected), ...worksheetState(selected), sheetIndex,
          ...worksheetAction(workbook, sheetIndex, selected, command, options),
          address:selectionAddress(selected,bounds).label, range:range(),
          format:key ? store.formats.get(key) ?? {} : {}, comment:key ? store.comments.get(key)?.text ?? '' : '',
          headerRow:!!store.headerRow, ...bounds
        };
      }
      if (command==='describe') {
        if (!hasSelection(selected)) throw new Error('Select the column to describe.');
        const active = visibleActiveCell(store,selected);
        if (!worksheetState(selected).multiCell && active) {
          const next = {...empty, columns:CompactSelection.empty().add(active[0])};
          selectionRef.current = note(next);
          setSelection(next);
        }
        pendingContext.current = null;
        return {ok:true};
      }
      if (command==='copyR') {
        if (!worksheetState(selected).multiCell) throw new Error('Select the cells to export to R.');
        const s = {columns:selected.columns.toArray(), rows:selected.rows.toArray(),
          range:selected.current?.range, ranges:selected.current?.rangeStack ?? [], all:selected === selectedAll.current};
        const plan = worksheetRImport(workbook, sheetIndex, s);
        if (!plan.selected) throw new Error({empty:'The selected cells hold no data.',hidden:'The data in the selection are hidden.',
          shape:'Select one rectangle, or whole columns or rows.'}[plan.selectedReason as string] ?? 'Select the cells to export to R.');
        const data = worksheetRImport(workbook,sheetIndex,s,'selected',{headings:plan.selected.suggestHeadings,list:false});
        pendingContext.current = null;
        return {ok:true,data};
      }
      if (command==='replace' && !Object.keys(options).length) {
        setReplaceOpen(true); showFind();
        return {ok:true,dialog:true};
      }
      if (needsWorksheetDialog(command,options)) {
        if (store.locked) throw new Error('This worksheet is locked.');
        if (dialog) throw new Error('Finish the open worksheet dialog first.');
        const active = visibleActiveCell(store,selected), key = active?.join(',');
        const forComment = command === 'insertComment' || command === 'editComment';
        if (forComment && (!active || !view.toGrid(selected).current)) throw new Error('Select a visible cell for the comment.');
        const filter = command === 'autoFilter';
        if (filter) requireFilterAccess(store);
        const needColumn = command==='sort' || (filter && !store.autoFilter);
        const block = command==='sort' ? sortBlock(store,selected) : undefined;
        if (!block && needColumn) requireOneWorksheetArea(selected,'filter rows');
        // From one cell, a filter takes the block of data around it. Show which cells those are.
        const around = filter && needColumn && active && oneCell(selected);
        if (around) {
          const range = dataBlock(store,active);
          if (range.height < 2) throw new Error('Select a cell in the data to filter, or the rows to filter.');
          selected = {...empty,current:{cell:active,range,rangeStack:[]}};
          selectionRef.current = note(selected);
          setSelection(selected);
          if (token) token = captureContext(selected);
        }
        const indexes = needColumn ? visibleColumnIndexes(selected,view) : [];
        if (needColumn && !indexes.length) throw new Error('Select a rectangular range of cells.');
        if (command === 'formatCells' && !hasSelection(selected)) throw new Error('Select the cells to format.');
        if (filter && store.autoFilter) options = {clear:true};
        else {
          const ticket = token ?? captureContext(selected);
          const firstRow=view.rows.at(view.rows.rank(range().y));
          setDialog({
            sortScope:block?{
              blocked:sortBlocked(store,selected), blockedBelow:sortBlocked(store,selected,true),
              hiddenColumns:block.width-(view.columns.rank(block.x+block.width)-view.columns.rank(block.x)),
              hiddenBeside:hiddenBeside(store,block),
              hiddenRows:view.rows.rank(block.y+block.height)-view.rows.rank(block.y)<block.height
            }:undefined,
            command:command as DialogRequest['command'], token:ticket, hidden:view.hidden,
            sheet:workbook.sheets[sheetIndex].name,
            address:forComment && active ? columnName(active[0]) + (active[1]+1) :
              selectionAddress(selected,{columns:store.columns.length,rows:store.rows}).label,
            settings:store.settings, format:key ? store.formats.get(key) ?? {} : {},
            comment:key ? store.comments.get(key)?.text ?? '' : '',
            columns:indexes.map(index=>{
              const letter=columnName(index);
              if (command!=='sort') return {index,label:columnLabel(store,view,index)};
              const value=block && firstRow!==block.y ? '' : store.get(index,firstRow);
              return {index,label:value?letter+' · '+value:letter};
            }),
            column:active && indexes.includes(active[0]) ? active[0] : indexes[0],
            headerRow:around || !!store.headerRow && firstRow===0
          });
          return {ok:true,dialog:true};
        }
      }
      if (command === 'prepareShift') {
        const shift = {command:options.command, options:options.options ?? {}};
        const validate = prepareShift(workbook, sheetIndex, selected, shift.command, shift.options);
        const ticket = token ?? captureContext(selected);
        pendingContext.current!.shift = shift;
        return {ok:true, token:ticket, ...validate};
      }
      // Consume the checked selection and exactly the shift sent for validation.
      if (context?.shift) {
        if (command !== context.shift.command) throw new Error('Choose the worksheet command again.');
        options = {...context.shift.options, filled:options.filled};
      } else if (workbook.backed && ['insertRow','insertColumn','insertCells','deleteRow','deleteColumn','deleteSpecial','insertSheet','renameSheet','deleteSheet'].includes(command)) {
        throw new Error('Check this worksheet change before applying it.');
      }
      if (command === 'autoFitWidth' && !options.widths) {
        const ctx = document.createElement('canvas').getContext('2d');
        if (!ctx) throw new Error('The column widths could not be measured.');
        options = {widths:fittedWidths(store,selected,view,ctx,workbook.sheets[sheetIndex].date1904)};
      }
      let target = selected;
      if ((command === 'unhideRows' && !view.rows.count) || (command === 'unhideColumns' && !view.columns.count)) {
        target = {...empty,current:{cell:[0,0],range:{x:0,y:0,width:store.columns.length,height:store.rows},rangeStack:[]}};
      }
      let result:any;
      if (command === 'pasteSpecial') {
        requireOneWorksheetArea(target, 'paste');
        if (!hasSelection(target) && store.count()) throw new Error('Select the cell where the paste should start.');
        if (!view.columns.count || !view.rows.count) throw new Error('Unhide the rows and columns before pasting.');
        const area = range();
        const destination = target===selectedAll.current ? undefined : target.current?.range;
        if (options.confirmed!==true && hiddenPasteAddress(view,area.x,area.y,options.text,destination))
          throw new Error('Confirm the copy destination before replacing hidden cells.');
        result = worksheetClipboard.paste(store,view.pasteAt(area.x,area.y,destination),options);
      } else result = worksheetAction(workbook, sheetIndex, target, command, options);
      pendingContext.current = null;
      if (result.changed) changed(); else if (result.grown) refresh(n => n + 1);
      const at = result.sheetIndex ?? sheetIndex;
      if (at !== sheetIndex) setSheetIndex(at);
      const nextStore = workbook.sheets[at].store;
      let next = result.selection ?? (nextStore !== store ? empty : undefined);
      if (result.cell) {
        const [x,y] = result.cell;
        next = {...empty,current:{cell:[x,y],range:{x,y,width:1,height:1},rangeStack:[]}};
        const nextView = worksheetView(nextStore);
        requestAnimationFrame(() => {
          if (next !== selectionRef.current) return;
          grid.current?.scrollTo(nextView.columns.rank(x), nextView.rows.rank(y));
          grid.current?.focus();
        });
      }
      if (next) {
        selectionRef.current = note(next);
        // If focus reaches Glide while its selection is still empty, it picks
        // the first visible cell. A frame alone does not guarantee a commit.
        if (result.cell) flushSync(() => setSelection(next));
        else setSelection(next);
      }
      setMessage(result.message ?? (result.changed ? 'Worksheet updated' : 'Ready'));
      const {selection:_, ...reply} = result;
      return {ok:true, ...reply};
    } catch (error) {
      const message = (error as Error).message;
      setMessage(message);
      return {ok:false, message};
    }
  };
  const showContextMenu = (column: number, row: number, event: WorksheetContextEvent) => {
    event.preventDefault();
    if (column < -1 || column >= store.columns.length || row < -1 || row >= store.rows || (column === -1 && row === -1)) return;
    const current = selectionRef.current;
    const inside = current.rows.hasIndex(row) || current.columns.hasIndex(column) || worksheetAreas(current).some(area =>
      column >= area.x && column < area.x + area.width && row >= area.y && row < area.y + area.height);
    const next: GridSelection = inside ? current : row === -1
      ? {...empty, columns: CompactSelection.fromSingleSelection(column)}
      : column === -1 ? {...empty, rows: CompactSelection.fromSingleSelection(row)}
        : {...empty, current: {cell: [column, row], range: {x: column, y: row, width: 1, height: 1}, rangeStack: []}};
    // Glide can replace the selection after its callback, using a selection
    // from the previous render. Settle the menu's selection after Glide runs.
    queueMicrotask(() => {
      selectionRef.current = note(next);
      setSelection(next);
      const token = captureContext(next), editable = !hasMultipleWorksheetAreas(next);
      if (!editable) setMessage('Select one worksheet area to use Cut, Copy, Paste or Clear Contents.');
      const area = next.current?.range;
      const readOnlyCell = editable && area?.width === 1 && area.height === 1 && store.readOnly(area.x, area.y);
      native('gridContextMenu', {token, ...worksheetState(next), readOnlyCell: !!readOnlyCell || store.locked, x: event.bounds.x + event.localEventX, y: event.bounds.y + event.localEventY});
    });
  };
  useEffect(() => {
    window.statsDirectGrid = {
      setWorksheetCommands: (commands: unknown) => setCommandCatalogue(worksheetCommands(commands)),
      showWorksheetCommands: (methods?: string[]) => window.dispatchEvent(new CustomEvent('statsdirect-open-worksheet-commands', {detail: methods})),
      // The R import prompt's preview (no arguments), then the chosen data ({headings, list} in options).
      // Edit ▸ Select All, until the selection next changes, is the entire worksheet (rule 2.6).
      worksheetRImport: (scope?: 'entire'|'selected', options?: {headings?: boolean, list?: boolean}) => {
        commitForRead();
        const selection = readSelection();
        return worksheetRImport(workbook, sheetIndex, {columns:selection.columns.toArray(), rows:selection.rows.toArray(),
          range:selection.current?.range, ranges:selection.current?.rangeStack ?? [], all:selectionRef.current === selectedAll.current}, scope, options);
      },
      finishValueEdit, worksheetCommand,
      editCommand: (command: string, clipboard?: string, textCells?: any) => {
        if (editingText(document.activeElement)) return false;
        if (modalOpen) return true;
        attempt(() => {
          switch (command) {
            case 'undo': stepThroughEdits(false); break;
            case 'redo': stepThroughEdits(true); break;
            case 'copy': case 'cut': case 'paste': case 'clear': case 'selectAll': worksheetEdit(command, clipboard, textCells); break;
          }
        });
        return true;
      },
      gridContextCommand: (token: string, command: WorksheetEditCommand, clipboard?: string, textCells?: any) => {
        if (modalOpen) return;
        // A draft may have started while AppKit was reading the clipboard.
        // Keep that edit and let the resulting revision retire the old request.
        try { verifyContext(token); commitForRead(); verifyContext(token); }
        catch (error) {setMessage((error as Error).message); return;}
        pendingContext.current = null;
        if (command === 'paste' && clipboard === undefined) return;
        worksheetEdit(command, clipboard, textCells);
      },
      showFind,
      findAgain: (backwards: boolean) => { if (findText) findNext(backwards); else showFind(); },
      clipboardWritten: (token:string, changeCount:number) => worksheetClipboard.written(token,changeCount),
      completeCut: (token:string, success:boolean) => {
        const pending=pendingCut.current;
        if(!pending||pending.token!==token)return;
        pendingCut.current=null;
        if(modalOpen){setMessage('The worksheet dialog is open. The original cells have been kept.');return;}
        if(!success){setMessage('The clipboard could not be written; cells have been kept.');return;}
        const stale=()=>pending.store!==store || pending.version!==store.version || pending.revision!==workbook.revision;
        if(stale() || !finishValueEdit() || stale()){setMessage('Selection copied; the worksheet changed, so no cells were cleared.');return;}
        attempt(()=>{if(store.apply(pending.edits))changed();setMessage('Selection cut to clipboard · Undo restores the cells');});
      },
      isWorkbookEdited: () => workbook.edited,
      graphicalBook: (name: string) => graphicalBook(workbook, name),
      // The headings of the selected columns, for Graphical models (Windows 5.4.17). Nothing is read while a cell is being edited.
      graphicalSelected: () => valueEdit.current || inlinePending.current ? null : graphicalSelected(workbook, sheetIndex, readSelection()),
      // Where the columns of a diagram's links are. Nothing while a cell is being typed: the page asks again when that is done.
      graphicalPlaces: (links: {sheet: string, row: number, column: string, heading: string}[]) => valueEdit.current || inlinePending.current ? null : graphicalPlaces(workbook, links),
      graphicalSheets: () => graphicalSheets(workbook, sheetIndex),
      graphicalHeadings: (sheet: number, row: number, from: string, to: string, expected?: object) => {
        if (valueEdit.current || inlinePending.current) throw new Error('Finish editing the worksheet before reading headings.');
        return graphicalHeadings(workbook, sheet, row, from, to, expected);
      },
      // Propensity Scores and Regression (Windows 5.4.18): the worksheet in view, one snapshot of a worksheet for its tab, the
      // columns that the selection names, and the columns of a recorded run for its script in R (propensity-sheet.mjs).
      propensitySource: () => answered(() => { commitForRead(); return {sheet: workbook.sheets[sheetIndex].name}; }),
      propensitySheet: (request: any) => answered(() => { commitForRead(); return propensitySheet(workbook, request); }),
      propensitySelection: (request: any) => answered(() => { commitForRead(); return {letters: selectedColumns(workbook, sheetIndex, readSelection(), request)}; }),
      propensityColumns: (request: any) => answered(() => { commitForRead(); return propensityColumns(workbook, request); }),
      matchesWorksheetNames: (names: string[]) =>
        names.length === workbook.sheets.length && names.every((name, index) => workbook.sheets[index].name === name),
      // The cells that go with a question to Claude, Copilot or Gemini: the selected block, or the whole worksheet in view,
      // which then carries the address of what is highlighted when that is more than the lone cell.
      copilotSelection: () => {
        const store = workbook.sheets[sheetIndex].store;
        const shown = selectionAddress(readSelection(), {columns: store.columns.length, rows: store.rows});
        return copilotSelection(workbook, sheetIndex, singleWorksheetSelection(readSelection()), shown.singleCell ? '' : shown.label);
      },
      localSummaryData: () => localSummaryData(workbook, sheetIndex, singleWorksheetSelection(readSelection())),
      // Every worksheet by its place and name, hidden ones too, for the app itself. tutorInfo is what an assistant is told.
      worksheets: () => workbook.sheets.map((sheet, index) => ({index, name: sheet.name})),
      // Whether a worksheet, or a row of these ranges of it (one-based), is hidden, by hand or by a filter.
      hidesRows: (name: string, ranges: [number, number][]) => {
        const sheet = workbook.sheets.find(sheet => sheet.name === name), rows = hiddenAxes(sheet).rows;
        return !sheet || !!sheet.hidden || ranges.some(([first, last]) => rows.intersects(first - 1, last - 1));
      },
      tutorInfo: () => tutorInfo(workbook, sheetIndex, singleWorksheetSelection(readSelection())),
      tutorData: (options: any = {}) => tutorData(workbook, sheetIndex, singleWorksheetSelection(readSelection()), options),
      worksheetAIData: (options: any = {}, scope = {}) => worksheetAIData(workbook, sheetIndex, singleWorksheetSelection(readSelection()), options, scope),
      // The selection a method offer is made for, with the click fingerprint of the same moment (ai-selection.mjs).
      worksheetAISelection: () => worksheetAISelection(workbook, sheetIndex, readSelection()),
      // AI Assist's local view of the sheet: the selection as an A1 address and whether the workbook holds anything.
      aiWorksheetState: () => aiWorksheetState(workbook, sheetIndex, readSelection()),
      aiSelectionFingerprint: () => selectionFingerprint(workbook, sheetIndex, readSelection()),
      aiHeadingCells: (sheet: number, columns: number[]) => headingCells(workbook, sheet, columns),
      // The distribution card's read of the two selected columns ('paired' or 'independent'), with the click fingerprint of
      // the same moment; the paired differences travel as a typed snapshot (measurement-columns.mjs). Returns a Promise.
      aiMeasurementColumns: (design: string) => measurementTransfer(measurementColumns(workbook, sheetIndex, readSelection(), design), postSnapshot),
      // Windows 5.4.11: how many selected columns hold measurements and how many columns the selection spans, with the click
      // fingerprint of the same moment. The card and the Help's two comparisons are for two sets of measurements.
      aiSelectedMeasurementColumns: () => selectedMeasurementColumns(workbook, sheetIndex, readSelection()),
      // The paired card's plot: the differences of the selection it reads, or their bin counts above 100 pairs.
      aiPairedDifferencePlot: () => pairedDifferencePlot(workbook, sheetIndex, readSelection()),
      startWorksheetRangePick: (request:RangePickRequest) => {
        commitForRead();
        pickOrigin.current={token:request.token, sheet:sheetIndex, store, version:store.version, selection:selectionRef.current};
        setRangePick(request);grid.current?.focus();return true;
      },
      endWorksheetRangePick: (token:string) => endRangePick(token,true),
      analysisSource: () => { commitForRead(); return analysisMetadata(workbook, sheetIndex, selectionForAnalysis()); },
      columnValues: (request: any) => { commitForRead(); return columnValues(workbook, sheetIndex, request); },
      snapshotColumns: (request: any) => postSnapshot([{name: workbook.sheets[Number.isInteger(request?.sheet) ? request.sheet : sheetIndex]?.name ?? '', columns: snapshotColumns(workbook, sheetIndex, request)}]),
      // The snapshot carries the cells; columns inserted before existing ones since the file was loaded travel beside it.
      excelSnapshot: async (allValues = false, outputName?: string) => {
        commitForRead();
        let sheets;
        // A data copy's refusal (stale or missing formula results) is shown here too: the XLS export reports only that the grid could not be read.
        try {
          if (!allValues) requireSavableFilters(workbook);
          sheets = workbook.exportColumns(allValues).sheets;
        } catch (error) { setMessage((error as Error).message); throw error; }
        const models = allValues ? {} : graphicalSnapshot(workbook, outputName);
        const worksheetEdits = !allValues && workbook.worksheetEdits();
        const stored = await postSnapshot(sheets);
        return {...stored, ...models, ...(worksheetEdits ? {worksheetEdits} : {}), inserts: sheets.filter((sh: any) => sh.inserts?.length).map((sh: any) => ({name: sh.name, inserts: sh.inserts}))};
      },
      // Output frames of an analysis written into a worksheet as the Windows grid writes them (write-back.mjs):
      // one undo step, the written columns selected when the sheet is the one shown.
      prepareWriteFrames: (request: any) => {
        commitForRead();
        return prepareWriteFrames(request, sheetIndex);
      },
      cancelWriteFrames: (token: string) => { if (prepared?.token === token) prepared = null; },
      writeFrames: (request: any) => {
        // The native insertion check is asynchronous. A new edit must
        // invalidate the old plan before any cells are moved or replaced.
        commitForRead();
        if (!request.token) {
          const info = prepareWriteFrames(request,sheetIndex);
          if (info.validate) { prepared = null; throw new Error('This workbook needs an insertion check before writing results.'); }
          request = info;
        }
        const pending = prepared; prepared = null;
        if (!pending || pending.revision !== workbook.revision || request.token !== pending.token || pending.versions.length !== workbook.sheets.length || pending.versions.some(([s,v]:any,i:number) => workbook.sheets[i].store !== s || s.version !== v)) throw new Error('The worksheet changed while checking the insertion. Run the analysis again.');
        const {sheet,plan} = pending, target = sheet.store;
        const applied = plan.edits.length > 0 && target.apply(plan.edits, Math.max(target.rows, plan.rows), Math.max(target.columns.length, plan.cols), plan.inserts);
        if (applied) changed();
        const shown = target === store;
        const block = plan.shown.at(-1);
        if (shown && applied && block) setSelection({...empty, current: {cell: [block.x, block.y], range: block, rangeStack: plan.shown.slice(0, -1)}});
        const where = sheet.name ? ` in worksheet ${sheet.name}` : '';
        setMessage(plan.message + where + (applied ? ' · Undo restores the previous cells' : ''));
        // The revision after the write: a follow-on of this analysis writes beside these results only while it holds.
        return {message: plan.message + where, written: plan.written, input: plan.input, revision: readRevision(workbook, sheet)};
      },
      clearSelection: () => { selectionRef.current = note(empty); setSelection(empty); },
      readPageSetup: () => { commitForRead(); return readPageSetup(workbook,sheetIndex); },
      applyPageSetup: (request:any) => {
        commitForRead();
        if (applyPageSetup(workbook,sheetIndex,request)) changed();
        return true;
      },
      printHTML: () => {
        commitForRead();
        const selected = selectionRef.current;
        requireOneWorksheetArea(selected, 'print');
        return worksheetPrintHTML(store, {columns:selected.columns, rows:selected.rows, range:selected.current?.range}, workbook.name + " · " + workbook.sheets[sheetIndex].name, workbook.sheets[sheetIndex].date1904);
      },
      csvData: () => store.csv(),
      csvSnapshot: (delimiter = ',') => {
        commitForRead();
        return {text: store.csvFile(delimiter), canSaveDocument: canSaveTabularDocument(workbook, 'csv')};
      },
      // R tables: the manifest travels as JSON, the cells as a typed snapshot stored with the application.
      rDataSnapshot: async (currentOnly: boolean) => {
        commitForRead();
        const {tables, sheets} = rDataTables(workbook, currentOnly ? sheetIndex : undefined);
        const canSaveDocument = canSaveTabularDocument(workbook, currentOnly ? 'rds' : 'rdata');
        const stored = await postSnapshot(sheets);
        return {id: stored.id, tables, canSaveDocument};
      },
      excelData: () => workbook.export(),
      // Sheets may name a snapshot file (sdsnapshot:// URL) holding their cells in typed
      // columnar form; it is fetched into typed arrays, never through JSON.
      loadWorkbook: async (data: any) => {
        for (const sheet of data.sheets) {
          if (typeof sheet.snapshot !== 'string') continue;
          const response = await fetch(sheet.snapshot);
          if (!response.ok) throw new Error(`The worksheet data could not be read (${response.status}).`);
          sheet.columnar = decodeSnapshot(await response.arrayBuffer()).sheets[0]?.columns ?? [];
          delete sheet.snapshot;
        }
        window.statsDirectGrid.applyWorkbook(data);
        return {sheets: data.sheets.length, cells: workbook.sheets.reduce((n: number, s: any) => n + s.store.count(), 0)};
      },
      applyWorkbook: (data: any) => {
        if (data.sheets?.length && !data.sheets.some((sheet:any)=>!sheet.hidden))
          throw new Error('This workbook contains no visible worksheets. Show a worksheet in Excel, save, then reopen it.');
        commitForRead();
        const wasHidden = workbook.sheets.some(sh => sh.hiddenSpans?.length);
        setSheetIndex(workbook.load(data));
        if (wasHidden || workbook.sheets.some(sh => sh.hiddenSpans?.length)) native('worksheetVisibilityChanged');
        worksheetClipboard.clear();
        setDialog(null);
        resize.current = undefined;
        pendingContext.current = null;
        setPendingPaste(null);
        setSelection(empty);
        setMessage(workbook.graphicalModelsWarning || `Opened ${data.name} · ${data.sheets.length} worksheet${data.sheets.length === 1 ? '' : 's'}${data.warnings?.length ? '. Not imported: ' + data.warnings.join('; ') : ''}`);
        refresh(n => n + 1);
      },
      loadCSV: (text: string, name: string) => {
        const data = csvWorkbook(text, name);
        window.statsDirectGrid.applyWorkbook(data);
        setMessage(`Opened ${name} · ${data.sheets[0].rows} rows × ${data.sheets[0].columns} columns`);
        return {rows: data.sheets[0].rows, columns: data.sheets[0].columns};
      },
      pasteText: (text:string) => paste(text),
      copyText: copy,
      undo: () => stepThroughEdits(false),
      redo: () => stepThroughEdits(true),
      // The workbook's name after Save As, so the metadata the forms and the tutor read agrees with the Document that owns the file.
      renameWorkbook: (name: string) => { workbook.name = String(name); refresh(n => n + 1); },
      // A test hook: one cell's text through the store's paste path (one undo step); row 0 is the header row when the sheet has one.
      setCellText: ({col, row, text}: {col: number, row: number, text: string}) => { attempt(() => { if (store.paste(col, row, String(text))) changed(); }); },
      // A test hook: `stack` holds preceding areas, as Glide does during a Command-drag of the current rectangle.
      selectCells: ({x, y, width, height, stack = []}: {x: number, y: number, width: number, height: number, stack?: any[]}) => {
        const next: GridSelection = {columns: CompactSelection.empty(), rows: CompactSelection.empty(), current: {cell: [x, y], range: {x, y, width, height}, rangeStack: stack}};
        selectionRef.current = note(next);
        setSelection(next);
      },
      // A test hook: selects whole rows given as 0-based [start, end) slices, as Command-clicks on row markers do.
      selectRows: (slices: [number, number][]) => {
        const next: GridSelection = {columns: CompactSelection.empty(), rows: slices.reduce((rows, slice) => rows.add(slice), CompactSelection.empty())};
        selectionRef.current = note(next);
        setSelection(next);
      },
      // A test hook: selects whole columns given as 0-based [start, end) slices, as clicks on column headings do. With `keep`,
      // the cells that are selected stay, as they do when a column heading is Command-clicked.
      selectColumns: (slices: [number, number][], keep = false) => {
        const columns = slices.reduce((columns, slice) => columns.add(slice), CompactSelection.empty());
        const next: GridSelection = {columns, rows: CompactSelection.empty(), current: keep ? selectionRef.current.current : undefined};
        selectionRef.current = note(next);
        setSelection(next);
      },
      setStatus: setMessage
    };
  });
  useEffect(() => {
    native('ready');
  }, []);
  // AI Assist follows the selection, whether the workbook is empty and the "First row has column names" setting. Drags
  // change the selection on every pointer move, so the state is posted once it settles, and only when it differs from the
  // last one posted. Edits, loads, sheet switches and the setting all change the revision or the sheet, so they are
  // covered too. Nothing here reaches the provider.
  const postedAIState = useRef('');
  useEffect(() => {
    const timer = setTimeout(() => {
      const state = aiWorksheetState(workbook, sheetIndex, readSelection()), key = JSON.stringify(state);
      if (key === postedAIState.current) return;
      postedAIState.current = key;
      native('aiWorksheet', state);
    }, 150);
    return () => clearTimeout(timer);
  }, [selection, sheetIndex, revision]);
  useEffect(() => {
    const handler = (event: ClipboardEvent) => {
      if (modalOpen) return;
      const target = event.target as HTMLElement | null;
      if (target?.matches?.('input,textarea,select') || target?.isContentEditable) return;
      const data = event.clipboardData;
      if (!data) return;
      event.preventDefault();
      event.stopImmediatePropagation();
      if (data.types.includes('text/plain')) paste(data.getData('text/plain'));
      else setMessage('The clipboard does not contain text to paste.');
    };
    const guardCopyOrCut = (event: ClipboardEvent) => {
      if (modalOpen) return;
      if (!container.current?.contains(document.activeElement)) return;
      const target = event.target as HTMLElement | null;
      if (target?.matches?.('input,textarea,select') || target?.isContentEditable) return;
      event.preventDefault();
      event.stopImmediatePropagation();
      // One path for the keyboard, toolbar and menus, including the cell
      // limit. Glide's default copy expands whole columns to every sheet row.
      worksheetEdit(event.type === 'cut' ? 'cut' : 'copy');
    };
    document.addEventListener('paste', handler, true);
    document.addEventListener('copy', guardCopyOrCut, true);
    document.addEventListener('cut', guardCopyOrCut, true);
    return () => {
      document.removeEventListener('paste', handler, true);
      document.removeEventListener('copy', guardCopyOrCut, true);
      document.removeEventListener('cut', guardCopyOrCut, true);
    };
  });
  // A saved selection or a write-back can begin in a gap. Neither the value
  // field nor its formula hint may display the hidden value.
  const activeCell = shown.current?.cell;
  const current: Item | undefined = activeCell && [view.columns.at(activeCell[0]), view.rows.at(activeCell[1])];
  const comment = current ? store.comments.get(current.join(',')) : undefined;
  useEffect(() => {
    const edit = valueEdit.current;
    if (edit && edit.store === store && edit.cell[0] === current?.[0] && edit.cell[1] === current?.[1]) return;
    // Enter can open a fresh in-cell editor before the render for Undo.
    // Keep that editor even if the old edit and the new one both use A1.
    const origin=inlineOrigin.current;
    if (!origin || origin.store!==store || origin.version!==store.version ||
        origin.cell?.[0]!==current?.[0] || origin.cell?.[1]!==current?.[1]) finishValueEdit();
    setValue(current ? store.entry(current[0], current[1]) : '');
  }, [current?.[0], current?.[1], revision, store, finishValueEdit]);
  const clearEdits = () => {
    const {rows,cols}=visibleCells(view,editSelection('clear'),store.usedRows(),'clear');
    return rows.flatMap(r=>cols.map(c=>[c,r,'']));
  };
  const clear=()=>{if(store.apply(clearEdits()))changed();};
  const cut=(confirmedToken?:string)=>{
    if (confirmedToken) { verifyContext(confirmedToken);commitForRead();verifyContext(confirmedToken); }
    const selection=selectionRef.current;
    if(!selection.current&&!selection.columns.length&&!selection.rows.length)return;
    requireOneWorksheetArea(selection, 'cut');
    const {rows,cols,includesHiddenRows,includesHiddenColumns}=clipboardCells(store,selection,selection===selectedAll.current);
    if ((includesHiddenRows || includesHiddenColumns) && !confirmedToken) {
      // Select All can extend further on the clipboard than in analysis. Describe the physical cells to be cut.
      const first=columnName(cols[0])+(rows[0]+1);
      const last=columnName(cols[cols.length-1])+(rows[rows.length-1]+1);
      const address=first===last ? first : first+':'+last;
      setPendingPaste({cut:true,address,token:captureContext(selection),text:''});
      return;
    }
    const token=crypto.randomUUID(),text=worksheetClipboard.capture(store,rows,cols,token);
    const edits=rows.flatMap(r=>cols.map(c=>[c,r,'']));
    pendingCut.current={token,edits,store,version:store.version,revision:workbook.revision};
    native('cut',{text,token,textCells:worksheetClipboard.textCells(text)});
  };
  const selected=hasSelection(shown);
  const cellAddress = current ? columnName(current[0]) + (current[1] + 1) : 'Cell';
  const formula = current && store.formula(...current);
  const formulaDescription = formula ? 'Formula: ' + formula : current && store.formulaResult(...current)
    ? 'Result of an Excel array, spill or data table formula' : '';
  const cellHint = formulaDescription
    ? (store.formulasStale ? 'Recalculate and save in Excel, then reopen in StatsDirect. ' : '') + formulaDescription
    : !current ? '' : valueEdit.current && percentTyped(value, store.entryFormat(...current))
    ? 'Stored as ' + value.trim() + '%' : 'Return moves down';
  // The paste event already carries its data. Glide's fallback reads the
  // system clipboard again, which can open a second macOS permission prompt.
  const clipboardKeys = {copy:false, cut:false, paste:false};
  const columns = useMemo(() => Array.from({length:view.columns.count}, (_, x) => {
    const c = view.columns.at(x);
    const preview = resize.current?.store === store ? resize.current.widths.get(c) : undefined;
    return {id:String(c), title:columnLabel(store,view,c), width:preview ?? columnPixels(store.widths.get(c))};
  }), [store,view,revision]);
  const filterWarning=filterSaveProblem(store);
  const {settings} = store;
  const headerHeight = settings.headings ? 36 : 0;
  const markerWidth = settings.headings ? (store.rows > 99999 ? 66 : 48) : 0;
  const rowHeight = Math.max(29,settings.fontSize + 10);
  const {cols:freezeColumns,rows:freezeRows,clamped} =
    freezeLayout(view,store.freeze,columns,containerSize,markerWidth,headerHeight,rowHeight);
  const columnDrag = useColumnDragSelection(grid,view.columns.count,selectFromGrid,view,freezeColumns);
  const lastViewport = useRef({x:0,tx:0,scrolled:false});
  const [,updateFrozenRows] = useState(0);
  const viewport=lastViewport.current;
  // A keyboard move or a Find result can move the cursor under the strip.
  // Leave existing scroll alone when the user simply scrolls past a selection.
  useEffect(()=>{
    if (!freezeRows || !activeCell || activeCell[1]<freezeRows) return;
    const [x,y]=activeCell;
    const bounds=grid.current?.getBounds(x,y), box=container.current?.getBoundingClientRect();
    if (bounds && box && bounds.y<box.top+headerHeight+freezeRows*rowHeight)
      grid.current?.scrollTo(x,y-freezeRows,'vertical');
  },[selection,freezeRows,headerHeight,rowHeight]);
  // One drag may resize several selected columns. Preview during the drag,
  // then commit all widths as one edit when Glide finishes its callbacks.
  const finishResize = () => {
    const pending = resize.current;
    if (!pending) return;
    resize.current = undefined;
    if (pending.store !== store || pending.version !== store.version || !pending.widths.size) {
      refresh(n=>n+1);
      return;
    }
    const widths = Array.from(pending.widths,([col,px])=>({col,width:widthInCharacters(px)}));
    worksheetCommand('autoFitWidth',{widths});
    refresh(n=>n+1);
  };
  const formulaCells = workbook.formulaCells;
  return <main onPointerDownCapture={event => { if (!(event.target as HTMLElement).closest('#portal, #cellValue')) finishValueEdit(); }}>
  <Toolbar actions={[
    {id:'save',label:'Save worksheet (⌘S)',icon:'save',priority:0,run:()=>native('saveDocument')},
    {id:'undo',label:'Undo (⌘Z)',icon:'undo',priority:10,group:true,disabled:workbook.undoSheet()<0,run:()=>attempt(()=>stepThroughEdits(false))},
    {id:'redo',label:'Redo (⇧⌘Z)',icon:'redo',priority:10,disabled:workbook.redoSheet()<0,run:()=>attempt(()=>stepThroughEdits(true))},
    {id:'cut',label:'Cut (⌘X)',icon:'cut',priority:10,group:true,disabled:!selected || store.locked,run:()=>worksheetEdit('cut')},
    {id:'copy',label:'Copy (⌘C)',icon:'copy',priority:10,disabled:!selected,run:()=>worksheetEdit('copy')},
    {id:'paste',label:'Paste (⌘V)',icon:'paste',priority:10,disabled:store.locked,run:()=>worksheetEdit('paste')},
    {id:'find',label:'Find (⌘F)',icon:'find',priority:20,group:true,run:showFind},
    {id:'clear',label:'Clear selected cells',icon:'clear',priority:40,group:true,disabled:!selected || store.locked,run:()=>attempt(clear)},
    {id:'analyse',label:'Analyse worksheet (⇧⌘A)',text:'Analyse',icon:'analyse',priority:5,group:true},
    {id:'worksheetR',label:'Open in StatsDirect R',icon:'r',priority:25,run:()=>native('worksheetR',{external:false})},
    {id:'worksheetRPlus',label:'Open in R or RStudio',icon:'rPlus',priority:25,run:()=>native('worksheetR',{external:true})},
    {id:'worksheetLearn',label:'Learning',text:'Learn',icon:'learn',priority:35,group:true,run:()=>native('worksheetLearn')},
    {id:'worksheetAI',label:'AI Assist',text:'Assist',icon:'ai',priority:35,run:()=>native('worksheetAI')},
    {id:'worksheetHelp',label:'Worksheet help',text:'Help',icon:'help',priority:25,group:true,run:()=>native('worksheetHelp')}
  ]} moreActions={[
    {id:'addRows',label:'Add 100 rows',icon:'addRows',priority:60,disabled:store.locked || store.rows>=MAX_ROWS,run:()=>attempt(()=>{if(store.apply([],Math.min(MAX_ROWS,store.rows+100)))changed();})},
    {id:'addColumn',label:'Add column',icon:'addColumn',priority:60,disabled:store.locked || store.columns.length>=MAX_COLS,run:()=>attempt(()=>{if(store.apply([],store.rows,store.columns.length+1))changed();})}
  ]} commands={commandCatalogue} runAnalysis={(id, fromAssistant)=>native(fromAssistant ? 'worksheetAIMethod' : 'worksheetCommand',{id})}
    searchHelp={query=>native('worksheetSearchHelp',{query})}/>
  {dialog && <WorksheetDialog key={dialog.token} request={dialog} finish={options=>{
    if (options) {
      const response = worksheetCommand(dialog.command,options,dialog.token);
      if (!response.ok) return response.message;
    }
    pendingContext.current = null;
    setDialog(null);
    return '';
  }}/>}
  {pendingPaste && <HiddenPasteDialog address={pendingPaste.address} cut={pendingPaste.cut} finish={approved=>{
    if (approved && pendingPaste.cut) attempt(()=>cut(pendingPaste.token));
    else if (approved) paste(pendingPaste.text,pendingPaste.token,pendingPaste.textCells);
    if (pendingContext.current?.token===pendingPaste.token) pendingContext.current=null;
    setPendingPaste(null);
  }}/>}
  {rangePick&&<WorksheetRangePicker key={rangePick.token} request={rangePick}
    selectionLabel={selectionAddress(dataSelection(selection),{columns:store.columns.length,rows:store.rows}).label}
    read={()=>pickedGroupRanges(workbook,sheetIndex,selectionForAnalysis())}
    readSource={()=>analysisMetadata(workbook,sheetIndex,selectionForAnalysis(),true)}
    readColumns={columns=>{commitForRead();return selectedColumns(workbook,sheetIndex,readSelection(),columns);}}
    advance={()=>{selectionRef.current=note(empty);setSelection(empty);grid.current?.focus();}}
    finish={result=>{endRangePick(rangePick.token,!result);native('worksheetRangesPicked',{token:rangePick.token,...result});}}/>}
  {findOpen && <div className="worksheet-search" role="search" aria-label="Find in worksheet"
    onKeyDown={event=>{if(event.key==='Escape'){event.preventDefault();closeFind();}}}>
    <div className="grid-find">
      <label htmlFor="grid-find-text">Find</label><input ref={findInput} id="grid-find-text" value={findText}
        onChange={e=>setFindText(e.target.value)} onKeyDown={e=>{if(e.key==='Enter' && !e.nativeEvent.isComposing){e.preventDefault();findNext(e.shiftKey);}}}/>
      <button onClick={()=>findNext(true)}>Previous</button><button onClick={()=>findNext()}>Next</button>
      <button disabled={store.locked} aria-expanded={replaceOpen} aria-controls="grid-replace" onClick={()=>setReplaceOpen(!replaceOpen)}>Replace…</button>
      <button aria-label="Close Find" onClick={closeFind}>Close</button>
    </div>
    {replaceOpen && <div id="grid-replace" className="grid-find">
      <label htmlFor="grid-replace-text">Replace with</label><input id="grid-replace-text" value={replacement} onChange={e=>setReplacement(e.target.value)}/>
      <button disabled={store.locked || !findText} onClick={()=>worksheetCommand('replace',{query:findText,replacement,all:false})}>Replace</button>
      <button disabled={store.locked || !findText} onClick={()=>worksheetCommand('replace',{query:findText,replacement,all:true})}>Replace All Visible Cells</button>
    </div>}
  </div>}
  {workbook.sheets.length > 1 && <div className="sheetbar" role="tablist" aria-label="Worksheets">{workbook.sheets.map((sheet: any, i: number) => sheet.hidden ? null : <button key={sheet.name} role="tab" aria-selected={i === sheetIndex} onClick={() => {
        if (!finishValueEdit()) return;
        setSheetIndex(i);
        setSelection(empty);
        setMessage(sheet.name);
      }}>{sheet.name}</button>)}</div>}
  {/* Glide's accessibility table indexes visible rows consecutively and omits row markers.
      Announce the physical worksheet address when those positions differ. */}
  <div className="formula"><label htmlFor="cellValue" aria-live={view.hidden?'polite':undefined}
    aria-atomic="true">{cellAddress}</label><input id="cellValue" aria-label={current ? 'Value of cell ' + cellAddress : 'Selected cell value'} aria-describedby="cell-hint" placeholder="Select a cell, then edit its value here or double-click the cell" disabled={!current || store.locked || store.readOnly(current[0], current[1])} value={value} onChange={e => {
        if (!current) return;
        const text = e.currentTarget.value;
        setValue(text);
        if (!valueEdit.current) {
          const original = store.entry(...current);
          if (text === original) return;
          valueEdit.current = {store, cell: current, version: store.version, original, text};
          native('cellValueEditing', {pending: true});
        } else {
          valueEdit.current.text = text;
          if (text === valueEdit.current.original) finishValueEdit(false);
        }
      }} onBlur={() => finishValueEdit()} onKeyDown={e => {
        if (e.nativeEvent.isComposing) return;
        if (e.key === 'Escape') {
          e.preventDefault(); e.stopPropagation(); finishValueEdit(false); grid.current?.focus(); return;
        }
        const movement = cellMovement(e);
        if (movement && current) {
          e.preventDefault();
          e.stopPropagation();
          attempt(() => {
            if (finishValueEdit() && activeCell) selectAdjacentCell(activeCell, movement, view.columns.count, view.rows.count, selectFromGrid, grid.current);
          });
        }
      }} /><span id="cell-hint" title={cellHint}>{cellHint}</span></div>
  <div className="canvas" ref={container} onKeyDownCapture={event => {
    if (editingText(event.target) || event.nativeEvent.isComposing || event.metaKey || event.altKey || event.ctrlKey ||
        !(event.key === 'ContextMenu' || event.key === 'F10' && event.shiftKey)) return;
    const s = selectionRef.current;
    if (!hasSelection(s)) return;
    const [column,row] = s.current?.cell ?? [s.columns.first() ?? -1, s.rows.first() ?? -1];
    const visibleRow = Math.max(0,view.rows.rank(row));
    const bounds = grid.current?.getBounds(Math.max(0,view.columns.rank(column)),visibleRow);
    if (!bounds) return;
    const viewport = container.current!.getBoundingClientRect();
    const x = Math.max(viewport.left + 1, Math.min(bounds.x + 8, viewport.right - 1));
    // For a frozen cell, Glide's own row may have scrolled off-screen.
    const top = row>=0 && visibleRow<freezeRows && lastViewport.current.scrolled
      ? viewport.top + container.current!.clientTop + headerHeight + visibleRow*rowHeight : bounds.y;
    const y = Math.max(viewport.top + 1, Math.min(top + 8, viewport.bottom - 1));
    event.preventDefault();event.stopPropagation();
    showContextMenu(column,row,{bounds:{x,y}, localEventX:0,localEventY:0,preventDefault:()=>{}});
  }} onMouseDownCapture={event => {
    const target=event.target as HTMLElement;
    if (target.closest('.frozen-rows')) return;
    // The last cell and its header can extend behind the scrollbars. Leave
    // both tracks to WebKit even when other ranges are already selected.
    const scroller=target.closest<HTMLElement>('.dvn-scroller');
    if (scroller) {
      const rect=scroller.getBoundingClientRect();
      const x=event.clientX-rect.left-scroller.clientLeft, y=event.clientY-rect.top-scroller.clientTop;
      if (x<0 || x>=scroller.clientWidth || y<0 || y>=scroller.clientHeight) return;
    }
    columnDrag.onMouseDownCapture(event);
    if (stopControlClick(event)) return;
    if (event.button !== 0 || event.metaKey || event.ctrlKey || event.altKey) return;
    if (event.shiftKey) { beginAreaExtension(event.nativeEvent); return; }
    // A plain press on the active cell drops the other areas first: see activeAreaAlone.
    const current = activeAreaAlone(selectionRef.current);
    const bounds = current && grid.current?.getBounds(view.columns.rank(current.cell[0]), view.rows.rank(current.cell[1]));
    if (!bounds || event.clientX < bounds.x || event.clientX >= bounds.x + bounds.width ||
        event.clientY < bounds.y || event.clientY >= bounds.y + bounds.height) return;
    const next: GridSelection = {...empty, current};
    selectionRef.current = note(next);
    setSelection(next);
  }} onMouseUpCapture={stopControlClick} onClickCapture={stopControlClick} onContextMenu={event => {
    if (!editingText(event.target)) event.preventDefault();
  }}>{view.rows.count && view.columns.count ? <DataEditor ref={grid} provideEditor={worksheetEditor}
    renderers={renderers} imageWindowLoader={imageWindowLoader} headerIcons={sprites}
    onCellContextMenu={([column,row],event) => showContextMenu(view.columns.at(column),view.rows.at(row),event)}
    onHeaderContextMenu={(column,event) => showContextMenu(view.columns.at(column),-1,event)}
    onKeyDown={event => {
      if (event.shiftKey && !event.altKey && event.key.startsWith('Arrow') && event.rawEvent) beginAreaExtension(event.rawEvent.nativeEvent);
    }}
    rangeSelect="multi-rect"
    rangeSelectionBlending="mixed"
    columnSelectionBlending="mixed"
    rowSelectionBlending="mixed"
    keybindings={clipboardKeys}
    trapFocus width={containerSize.width} height={containerSize.height}
    columns={columns} rows={view.rows.count} getCellContent={getCell} getCellsForSelection={true}
    rowMarkers={settings.headings?'both':'none'} rowMarkerWidth={markerWidth}
    headerHeight={headerHeight} rowHeight={rowHeight} freezeColumns={freezeColumns}
    minColumnWidth={24} maxColumnWidth={1790}
    smoothScrollX smoothScrollY gridSelection={shown} onGridSelectionChange={selectFromGrid}
    onItemHovered={columnDrag.onItemHovered} onVisibleRegionChanged={(region,tx=0,ty=0)=>{
      columnDrag.onVisibleRegionChanged(region);
      const scrolled=region.y>0 || ty<0;
      const prev=lastViewport.current;
      if (prev.scrolled!==scrolled || prev.x!==region.x || prev.tx!==tx) {
        lastViewport.current={x:region.x,tx,scrolled};
        if (freezeRows) updateFrozenRows(n=>n+1);
      }
    }}
    onColumnResizeStart={store.locked ? undefined : () => {
      columnDrag.onColumnResizeStart();
      resize.current = {store,version:store.version,widths:new Map()};
    }}
    onColumnResize={store.locked ? undefined : (_col, width, index) => {
      const col = view.columns.at(index);
      if (col < 0 || col >= store.columns.length) return;
      if (!resize.current) { // Double-click on the right edge of a header.
        worksheetCommand('autoFitWidth',{widths:[{col,width:widthInCharacters(width)}]});
      } else {
        resize.current.widths.set(col,width);
        refresh(n=>n+1);
      }
    }}
    onColumnResizeEnd={store.locked ? undefined : finishResize}
    drawCell={(args,draw) => {
      draw();
      if (!store.comments.size && !store.formats.size) return;
      const {ctx,rect,cell} = args, key = view.columns.at(args.col) + ',' + view.rows.at(args.row);
      const style = store.formats.get(key);
      if (style?.underline && 'displayData' in cell && typeof cell.displayData === 'string') {
        const length = Math.min(ctx.measureText(cell.displayData).width,rect.width-16);
        const start = cell.contentAlign==='right' ? rect.width-length-8 :
          cell.contentAlign==='center' ? (rect.width-length)/2 : 8;
        ctx.save();
        ctx.fillStyle = args.theme.textDark;
        ctx.fillRect(rect.x+start,rect.y+Math.min(rect.height-2,(rect.height+(style.fontSize||settings.fontSize))/2+1),length,1);
        ctx.restore();
      }
      if (store.comments.has(key)) {
        const x = rect.x+rect.width, y = rect.y;
        ctx.save();
        ctx.fillStyle = '#b84424';
        ctx.beginPath(); ctx.moveTo(x-8,y); ctx.lineTo(x,y); ctx.lineTo(x,y+8); ctx.fill();
        ctx.restore();
      }
    }}
    onCellsEdited={items => {
        attempt(() => {
          requireOneWorksheetArea(selectionRef.current, 'edit selected cells');
          const edits = items.map(({location: [c, r], value}): [number, number, string] =>
            [view.columns.at(c), view.rows.at(r), 'data' in value ? String(value.data ?? '') : '']);
          const applied = store.type(edits);
          if (applied) changed();
          const [[c, r, text]] = edits;
          setMessage(edits.length === 1 && readingNote(text, store.kind(c, r), store.entry(c, r)) || 'Cell edits applied');
        });
        return true;
      }} onDelete={() => {
        attempt(clear);
        return false;
      }} onRowAppended={store.locked || view.rows.at(view.rows.count) >= MAX_ROWS ? undefined : () => {
        attempt(() => { if (store.apply([], view.rows.at(view.rows.count) + 1)) changed(); });
      }} trailingRowOptions={{
        hint: 'Add a row',
        sticky: true,
        tint: true
      }} theme={{
        accentColor: '#23695f',
        accentLight: '#e8f2ef',
        bgHeader: '#edf1f3',
        bgHeaderHasFocus: '#dbeae5',
        textDark: '#1b2c35',
        fontFamily: fontFamily(settings.fontName),
        baseFontStyle: settings.fontSize+'px',
        ...(!settings.gridLines ? {borderColor:'transparent',horizontalBorderColor:'transparent'} : {}),
        headerFontStyle: '600 12px'
      }} /> : <p className="empty-grid" role="status">This worksheet has no visible cells. Unhide its rows or columns to work with the data.</p>}
    {freezeRows>0 && view.columns.count>0 && viewport.scrolled &&
      <FrozenRows rows={freezeRows} cols={freezeColumns} columns={columns} width={containerSize.width}
        markerWidth={markerWidth} headerHeight={headerHeight} rowHeight={rowHeight} viewport={viewport}
        physical={view.physical} content={getCell} store={store} selection={shown}
        select={next=>{
          // As for Go To, focus must see the selected cell, not the previous render.
          flushSync(() => selectFromGrid(next));
          grid.current?.focus();
        }}
        menu={(c,r,event)=>showContextMenu(c,r,{bounds:{x:event.clientX,y:event.clientY},
          localEventX:0,localEventY:0,preventDefault:()=>event.preventDefault()})}/>}
  </div>
  {comment?.visible && <aside className="worksheet-comment" aria-label={'Comment on '+cellAddress}>
    <strong>{cellAddress}</strong><span>{comment.text}</span>
    <button disabled={store.locked} onClick={()=>worksheetCommand('editComment')}>Edit Comment</button>
    <button disabled={store.locked} onClick={()=>worksheetCommand('hideComment')}>Hide Comment</button>
  </aside>}
  <div className="worksheet-options">
    {clamped && <span>Enlarge the worksheet window to show all frozen panes.</span>}
    {store.autoFilter && <div className="worksheet-filter">
      Filtered on {columnName(store.autoFilter.column)}. {filterWarning
        ? 'Remove this filter before saving to Excel. '+filterWarning
        : 'After edits, remove and reapply the filter to update the rows.'}
      <button disabled={store.locked} onClick={()=>worksheetCommand('autoFilter',{clear:true})}>Remove Filter</button>
    </div>}<label><input type="checkbox" checked={store.headerRow} onChange={e => {
          store.headerRow = e.target.checked;
          refresh(n => n + 1);
        }} />First row has column names</label></div>
  <footer><span role="status">{message}</span><span>{store.rows.toLocaleString()} rows × {store.columns.length} columns · {store.count().toLocaleString()} filled cells</span></footer>
  {formulaCells > 0 && <p className="formula-note">{formulaCells===1?'1 formula cell shows its result from the last Excel save and is':formulaCells.toLocaleString()+' formula cells show results from the last Excel save and are'} read-only. Formulas are retained on export and recalculate in Excel. {workbook.edited ? "After editing, reopen the recalculated file before analysing formula cells." : ""}</p>}
  {workbook.importNotice && <p className="formula-note">{workbook.importNotice}</p>}
  {store.locked && <p className="formula-note">This worksheet is locked, so its cells cannot be changed. {store.lockProtected
    ? 'It has a password. To edit it, unlock it in Excel.' : 'To edit it, turn off Lock Sheet in the Worksheet menu.'}</p>}
  {view.hidden && <p className="formula-note">Analyses omit hidden cells. Copy includes hidden columns and rows hidden by hand. {store.filterRowsBlocked?'Rows hidden by an Excel filter stay out of Copy and Sort.':'Copy skips filtered rows.'}</p>}

 </main>;
}
createRoot(document.getElementById('root')!).render(<App />);
