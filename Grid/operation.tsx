import React,{useState,useEffect,useLayoutEffect,useRef} from 'react';
import {createRoot} from 'react-dom/client';
import {flushSync} from 'react-dom';
import DataEditor,{GridCellKind,CompactSelection,type GridSelection,type DataEditorRef} from '@glideapps/glide-data-grid';
import '@glideapps/glide-data-grid/dist/index.css';
import './operation.css';
import {MethodHelpButton} from './MethodHelpButton';
import {GroupRangeFields} from './GroupRangeFields';
import {groupRangeRoles, groupedRangeInput} from './grouped-ranges.mjs';
import {ResultPreview} from './ResultPreview';
import {InstantAnswers} from './instant-answers.mjs';
import {columnName,MAX_ROWS} from './store.mjs';
import {dateEntry} from './typed-entry.mjs';
import {EntryTable} from './entry-table.mjs';
import {excelValues,shownOnly} from './excel-clipboard.mjs';
import {rowRangeText} from './analysis-visibility.mjs';
import {columnsWanted,worksheetInput,worksheetInputFrom,worksheetRows,refusedWorksheetAnswer,worksheetSliceInput,sortSource,sliceHeadingChoices,sliceHeading,sliceData,sliceRequest,HEADINGS_ONLY} from './operation-data.mjs';
import {selectAdjacentCell, cellMovement, arrowKeyEditor} from './navigation';
declare global { interface Window { statsDirectOperation:any; webkit?:any; } }
const native=(action:string,extra:object={})=>window.webkit?.messageHandlers?.statsDirectOperation?.postMessage({action,...extra});
globalThis.statsDirectAccent=()=>{native('repeatAccent');return undefined;};
const empty:GridSelection={columns:CompactSelection.empty(),rows:CompactSelection.empty()};
// Worksheet columns are read from the live worksheet when a step is submitted (see
// analysis-source.mjs); entered data is already complete.
const pendingColumns=new Map<string,{resolve:(v:any)=>void,reject:(e:Error)=>void}>();let columnToken=0;
const fetchColumns=(request:any)=>new Promise<any>((resolve,reject)=>{const token=String(++columnToken);pendingColumns.set(token,{resolve,reject});native('columns',{token,...request});});
// Arrays have a values() iterator too; only a form's values object needs recursion.
// The data chooser shows why a selection of the column names alone is not read beside its rows, so the form's Run or
// Continue does not show the same text a second time: it points to that explanation instead (`point`), which the
// chooser draws again, to be read out again, and focuses.
const noRows=(point:()=>void):never=>{throw Object.assign(new Error(HEADINGS_ONLY),{shown:true,point});};
const submitError=(e:unknown)=>{const shown=e as {shown?:boolean,point?:()=>void};if(!shown?.shown)return (e as Error).message;shown.point?.();return '';};
const resolveInput=(v:any):Promise<any>=>v?.values&&typeof v.values==='object'&&!Array.isArray(v)&&!Array.isArray(v.values)?Promise.all(Object.entries(v.values).map(async([k,value])=>[k,await resolveInput(value)])).then(entries=>({...v,values:Object.fromEntries(entries)})):v?.lazy?fetchColumns(v.request).then((data:any)=>worksheetInputFrom(v,data)):Promise.resolve(v);
type SliceDraft = {column:number, firstRow:number|string, lastRow:number|string, heading?:string};
function sliceRows(slice:SliceDraft) {
  return {column:slice.column, firstRow:Number(slice.firstRow), lastRow:Number(slice.lastRow)};
}
const validSliceRows=(s:{firstRow:number,lastRow:number})=>Number.isInteger(s.firstRow)&&Number.isInteger(s.lastRow)&&s.firstRow>=1&&s.lastRow>=s.firstRow&&s.lastRow<=MAX_ROWS;
const unequalRows=(counts:number[])=>`The ranges hold different numbers of rows (${counts.join(', ')}).`;
function SliceChooser({source,drafts,choices,prompt,equalLength,onChange,onMove}:{source:any,drafts:SliceDraft[],choices:any[],prompt:any,equalLength:boolean,onChange:(i:number,part:Partial<SliceDraft>)=>void,onMove:(i:number,by:number)=>void}) {
  const mode:string=prompt.mode;
  // What each range will supply, once its rows have been looked up in the worksheet.
  const shown=drafts.map((slice,i)=>{
    const candidate=choices[i], heading=candidate?sliceHeading(candidate,mode,slice.heading,prompt):'sheet';
    return {candidate,heading,data:candidate?sliceData(candidate,heading):undefined};
  });
  const counts=shown.map(s=>s.data?.count);
  const unequal=equalLength&&counts.every(n=>n!==undefined)&&new Set(counts).size>1;
  return <div className="worksheet-slices">
    {drafts.length>1&&<p className="hint">The ranges are used in the order shown. Use the arrows to change the order.</p>}
    {drafts.map((slice,i)=>{
      const {candidate,heading,data}=shown[i], cell=columnName(slice.column);
      const label=candidate?.sheet||source.columns[slice.column]||cell;
      const offered=candidate?sliceHeadingChoices(candidate,mode):['sheet'];
      const headed=!!candidate?.sheet&&candidate.firstRow===1;
      const title=heading==='first'?candidate.first:heading==='nearby'?candidate.nearby.label:label;
      return <fieldset key={i} className="worksheet-slice">
        <legend>{i+1}. {cell}{slice.firstRow}:{cell}{slice.lastRow}</legend>
        <p className="slice-summary">{data?<>{title} · {data.count} {data.count===1?'row':'rows'} of data from worksheet row {data.firstRow}</>:validSliceRows(sliceRows(slice))?'Reading these rows…':'Enter the first and last worksheet rows.'}</p>
        <div className="row-range">
          <label>First worksheet row<input type="number" min="1" max={MAX_ROWS} value={slice.firstRow} onChange={e=>onChange(i,{firstRow:e.target.value})}/></label>
          <label>Last worksheet row<input type="number" min="1" max={MAX_ROWS} value={slice.lastRow} onChange={e=>onChange(i,{lastRow:e.target.value})}/></label>
          {drafts.length>1&&<span className="slice-order">
            <button type="button" disabled={i===0} aria-label={`Move range ${i+1} up`} title="Move up" onClick={()=>onMove(i,-1)}>↑</button>
            <button type="button" disabled={i===drafts.length-1} aria-label={`Move range ${i+1} down`} title="Move down" onClick={()=>onMove(i,1)}>↓</button>
          </span>}
        </div>
        {candidate&&offered.length>1&&<label>Column title <select value={heading} onChange={e=>onChange(i,{heading:e.target.value})}>
          <option value="sheet">{label} · {headed?'heading in row 1':candidate.sheet?'worksheet heading':'no title'}</option>
          {offered.includes('nearby')&&<option value="nearby">{candidate.nearby.label} · title in {cell}{candidate.nearby.row}, above the range</option>}
          {offered.includes('first')&&<option value="first">{candidate.first} · title in {cell}{candidate.firstRow}, the first selected cell</option>}
          {offered.includes('data')&&<option value="data">{label} · count {cell}1 as a value too</option>}
        </select></label>}
      </fieldset>;
    })}
    {unequal&&<p role="status" className="error">{unequalRows(counts as number[])}</p>}
  </div>;
}
// A combined form can have several worksheet inputs. Remember each field's
// sheet independently if the engine returns its answer for correction.
const pickedFieldSources=new WeakMap<object,Map<string,any>>();
function DataInput({p,source:formSource,onChange,initial,onChooseColumns,fieldOnly=false,onSkip}:{p:any,source:any,onChange:(v:any)=>void,initial:any,onChooseColumns:()=>void,fieldOnly?:boolean,onSkip?:()=>void}) {
  const [fieldSource,setFieldSource]=useState<{base:any,source:any}|undefined>(() => {
    const previous=fieldOnly && initial && formSource && pickedFieldSources.get(formSource)?.get(p.name);
    const choice=previous && refusedWorksheetAnswer(previous,initial);
    return choice && !choice.gone ? {base:formSource,source:previous} : undefined;
  });
  const source=fieldSource && fieldSource.base===formSource ? fieldSource.source : formSource;
  // A rejected answer comes back as `initial`. One read from the worksheet is shown again as the same choice of worksheet
  // columns, rows and (for long data) roles, to be corrected there. It is never turned into entered values: those carry no
  // worksheet rows, so Continue would send the refused values past the engine's check of matching rows
  // (refusedWorksheetAnswer). Screen forms and the instant editor (no source) show an answer in the entry table, as before.
  const sheetAnswer=p.screen?null:refusedWorksheetAnswer(source,initial);
  const longInitial=initial?.layout==='long'&&initial.range&&source?.lazy&&sheetAnswer&&!sheetAnswer.gone?initial:undefined;
  const columnsInitial=sheetAnswer&&!sheetAnswer.gone&&!sheetAnswer.slices&&initial?.layout!=='long'?sheetAnswer:undefined;
  const [drafts,setDrafts]=useState<SliceDraft[]>(()=> (initial?.layout!=='long' ? sheetAnswer?.slices : undefined) ?? (p.clearSelection?[]:source?.slices??[]));
  const [described,setDescribed]=useState<{source:any,key:string,columns:any[]}|null>(null);
  const [headingError,setHeadingError]=useState('');
  const draftBounds=drafts.map(sliceRows);
  const boundsKey=JSON.stringify(draftBounds);
  const initialChoices=draftBounds.map(s=>source?.slices?.find((c:any)=>c.column===s.column&&c.firstRow===s.firstRow&&c.lastRow===s.lastRow));
  const sliceChoices=described?.source===source&&described?.key===boundsKey?described.columns:initialChoices;
  useEffect(()=>{
    setHeadingError('');
    if(!drafts.length||!source?.revision||!p.supportsSlices||source.selectionError||
        initialChoices.every(Boolean)||!draftBounds.every(s=>Number.isInteger(s.firstRow)&&Number.isInteger(s.lastRow)&&s.firstRow>=1&&s.lastRow>=s.firstRow&&s.lastRow<=MAX_ROWS))return;
    let active=true;
    const timer=setTimeout(()=>{
      fetchColumns(sliceRequest(source,draftBounds,true))
        .then(result=>{if(active)setDescribed({source,key:boundsKey,columns:result.columns});})
        .catch((e:Error)=>{if(active)setHeadingError(e.message);});
    },150);
    return()=>{active=false;clearTimeout(timer);};
  },[boundsKey,source,p.supportsSlices]);
  const [useSheet,setUseSheet]=useState(!!source && !p.screen && (!initial||!!sheetAnswer)),[selected,setSelected]=useState<number[]>(()=>columnsInitial?columnsInitial.columns:p.clearSelection||source?.selection?.length>p.maxColumns?[]:source?.selection??[]);
  // Long data: one data column with group identifiers (or treatment and block identifiers), as the Windows "groups by identifier" setting.
  // Only a live worksheet can serve it; lesson sources carry their cells and stay in separate columns.
  // Paired modes (treatment and block; group and sub-group for two-dimensional frames) take one identifier and one block column.
  // The analysis of covariance takes a predictor (X) column, outcome (Y) column(s) and group identifier column(s).
  const twoWay=p.groupIdentifiers==='treatmentAndBlock'||p.groupIdentifiers==='groupAndSubgroup',covariance=p.groupIdentifiers==='covariance',canPivot=!!p.groupIdentifiers&&!!source?.lazy,longOnly=p.layout==='long';
  const idLabel=p.identifierLabels?.first??(p.groupIdentifiers==='treatmentAndBlock'?'Treatment (column) identifier':'Group identifier column(s)'),blockLabel=p.identifierLabels?.second??'Block (row) identifier';
  const dataLabel=covariance?'Predictor (X) column':'Data column',outcomesLabel=p.identifierLabels?.outcomes??'Outcome (Y) column(s)';
  const restoredGroups=initial?.layout==='long' ? sheetAnswer?.slices : undefined;
  const selectedRanges=()=>p.clearSelection?[]:(source?.slices??[]).map((r:any)=>({...r,sheetIndex:source.sheet,sheetName:source.sheetName,revision:source.revision}));
  const [groupRanges,setGroupRanges]=useState<any[]>(()=>restoredGroups??selectedRanges());
  const [groupEditor,setGroupEditor]=useState(!!restoredGroups||(!p.clearSelection&&!!source?.slices?.length));
  const pendingPick=useRef<{token:string,index?:number,button:HTMLElement|null,base:any,name:string}>();
  const pickerButton=useRef<HTMLButtonElement>(null);
  const [confirmed,setConfirmed]=useState<{base:any}|null>(null);
  function beginPick(button:HTMLElement){
    const token=crypto.randomUUID();
    pendingPick.current={token,button,base:formSource,name:p.name};
    return token;
  }
  function pickWorksheetSelection(button:HTMLButtonElement,automatic=false){
    if(pendingPick.current)return;
    const token=beginPick(button);
    const label=p.prompt && p.prompt!=='Enter a value' ? p.prompt : p.title || 'Select worksheet data';
    native('pickWorksheetRanges',{token,selectionOnly:true,fieldOnly,automatic,advanceOnPick:!!p.pickOnSheet,allowsAreas:!!p.supportsSlices,minimum:p.minColumns,
      skipLabel:onSkip?p.skip:undefined,steps:[{key:p.name||'data',label,max:p.maxColumns??16384}]});
  }
  function pickGroupRanges(button:HTMLElement,index?:number){
    const roles=groupRangeRoles(p);
    const step=typeof index==='number'?roles.find(r=>r.key===groupRanges[index]?.role):undefined;
    if(typeof index==='number'&&!step)return;
    const token=beginPick(button);
    pendingPick.current!.index=index;
    native('pickWorksheetRanges',{token,steps:step?[{...step,max:1}]:roles});
  }
  useEffect(()=>{
    function picked(event:Event){
      const result=(event as CustomEvent).detail;
      const pick=pendingPick.current;
      if(!pick||result.token!==pick.token)return;
      pendingPick.current=undefined;
      if(result.advance && p.pickOnSheet){
        if(result.skip && onSkip){onSkip();return;}
        setConfirmed({base:pick.base});
        return;
      }
      if (result.source) {
        let fields=pickedFieldSources.get(pick.base);
        if (!fields) { fields=new Map(); pickedFieldSources.set(pick.base,fields); }
        fields.set(pick.name,result.source);
        setFieldSource({base:pick.base,source:result.source});
        setError('');
      }
      if(result.error)setError(result.error);
      if(result.ranges){
        setError('');
        setGroupRanges(current=>pick.index===undefined?result.ranges:current.map((r,i)=>i===pick.index?result.ranges[0]:r));
        setGroupEditor(true);
      }
      const button=pick.button;
      if (button?.isConnected) button.focus();
    }
    window.addEventListener('worksheetRangesPicked',picked);
    // One request per new question. Back to form must not reopen the picker.
    if(p.openPicker && pickerButton.current)pickWorksheetSelection(pickerButton.current,true);
    else if(p.openPicker && p.continuePicker)native('reviewWorksheetPick');
    return ()=>{window.removeEventListener('worksheetRangesPicked',picked);};
  },[]);
  const [byIdentifier,setByIdentifier]=useState(!!restoredGroups||!!longInitial||longOnly||(canPivot&&!!p.groupsByIdentifier&&!columnsInitial));
  const [dataCol,setDataCol]=useState<number|undefined>(()=>longInitial?.range.columns[0]);
  const [idCols,setIdCols]=useState<number[]>(()=>longInitial?longInitial.range.columns.slice(1,1+(longInitial.roles?.identifiers??1)):[]);
  const [blockCol,setBlockCol]=useState<number|undefined>(()=>longInitial?.roles?.block?longInitial.range.columns[1+(longInitial.roles?.identifiers??1)]:undefined);
  const [outcomeCols,setOutcomeCols]=useState<number[]>(()=>longInitial?.roles?.outcomes?longInitial.range.columns.slice(1+(longInitial.roles?.identifiers??1)+(longInitial.roles?.block?1:0)):[]);
  const longLayout=useSheet&&byIdentifier&&canPivot?{mode:p.groupIdentifiers,data:dataCol,identifiers:idCols,block:blockCol,...(covariance?{outcomes:outcomeCols}:{})}:undefined;
  const chosen=longLayout?[dataCol,...idCols,blockCol,...outcomeCols].filter((n):n is number=>Number.isInteger(n)):selected;
  const restoredRows=longInitial?{first:longInitial.range.firstRow,last:longInitial.range.lastRow}:columnsInitial;
  const [rowOverride,setRowOverride]=useState<{first:string,last:string}|null>(restoredRows?{first:String(restoredRows.first),last:String(restoredRows.last)}:null);
  const suggestedRows=worksheetRows(source,chosen,p.length,p.matchedRows);
  // The column names alone: no row is suggested or read until the user selects data or enters the rows (worksheetRows).
  // Run or Continue then points to the explanation (submitError): drawn again, it is read out again, and it takes the focus.
  const noData=!rowOverride&&!!suggestedRows.none;
  const noDataNote=useRef<HTMLParagraphElement>(null),[noDataPointed,setNoDataPointed]=useState(0);
  useEffect(()=>{if(noDataPointed)noDataNote.current?.focus();},[noDataPointed]);
  const first=rowOverride?.first??(noData?'':String(suggestedRows.first)),last=rowOverride?.last??(noData?'':String(suggestedRows.last));
  const previousSource=useRef(source);
  const [appliedSource,setAppliedSource]=useState(source);
  useLayoutEffect(()=>{
    // A rejected answer remounts this form with the same source. Keep its restored row
    // range; reset the selection only when the worksheet actually changes or is refreshed.
    if(previousSource.current===source)return;
    previousSource.current=source;setAppliedSource(source);setGroupRanges(selectedRanges());setGroupEditor(!p.clearSelection&&!!source?.slices?.length);
    const ignoreSelection=p.clearSelection&&!source?.pickedRevision;
    setRowOverride(null);setDrafts(ignoreSelection?[]:source?.slices??[]);setDescribed(null);
    if(source?.selection)setSelected(ignoreSelection||source.selection.length>p.maxColumns?[]:source.selection);
    // Columns the refreshed worksheet no longer has are dropped from the long-data choices.
    const available=(n?:number)=>Number.isInteger(n)&&!!source?.columns?.[n!];
    setDataCol(d=>available(d)?d:undefined);setIdCols(a=>a.filter(available));setBlockCol(b=>available(b)?b:undefined);setOutcomeCols(a=>a.filter(available));},[source]);
  const [table,setTable]=useState(()=>new EntryTable(p,null,sheetAnswer?undefined:initial));
  const [revision,refresh]=useState(0),[showTitles,setShowTitles]=useState(false);
  const [selection,setSelection]=useState(empty),[cell,setCell]=useState(''),[error,setError]=useState(table.error),[pasted,setPasted]=useState('');
  const container=useRef<HTMLDivElement>(null),[width,setWidth]=useState(700);
  const grid=useRef<DataEditorRef>(null);
  useEffect(()=>{
    if(!p.screen||!source||initial)return;
    const next=new EntryTable(p,source,null);setTable(next);setError(next.error);setSelection(empty);
    let current=true;
    if(next.pending) resolveInput(next.pending).then(input=>{
      if(!current)return;
      next.load(input);refresh(n=>n+1);
    }).catch((e:Error)=>{if(current){next.pending=null;next.error=e.message;setError(e.message);refresh(n=>n+1);}});
    return()=>{current=false;};
  },[source]);
  const store=table.store,titles=store.columns,rows=store.rows,loading=!!table.pending;
  const [c,r]=selection.current?.cell??[0,0];
  useEffect(()=>{setCell(store.get(c,r));},[r,c,table,revision]);
  useEffect(()=>{const observer=new ResizeObserver(([e])=>setWidth(Math.floor(e.contentRect.width)));if(container.current)observer.observe(container.current);return()=>observer.disconnect();},[useSheet]);
  // The reader is handed over as the form is drawn (a layout effect), not after it has been painted: a Run or Continue
  // pressed in the instant between the two would otherwise find the owner's placeholder reader and show its message
  // ("Choose the paired measurements.", "Enter or select data.") beside a form that already shows the data.
  const sliceError=source?.selectionError||(drafts.length&&!longLayout&&(!p.supportsSlices||longOnly)?
    'Choose one worksheet range for this input, then refresh the worksheet.':'');
  useLayoutEffect(()=>{
    onChange(()=>{
      if(!useSheet)return table.input();
      if(sliceError)throw new Error(sliceError);
      if(longLayout&&groupEditor)return groupedRangeInput(source,groupRanges,p);
      if(drafts.length){
        if(headingError)throw new Error(headingError);
        if(!draftBounds.every(validSliceRows))throw new Error('Check the first and last worksheet rows for each selected range.');
        if(!source?.revision)throw new Error('Refresh worksheet to use separate worksheet ranges.');
        if(sliceChoices.some(c=>!c))throw new Error('The worksheet is still being read for these rows. Press Continue again.');
        const chosen=draftBounds.map((s,i)=>({...s,heading:sliceHeading(sliceChoices[i],p.mode,drafts[i].heading,p)}));
        // The engine checks the number of rows, as for one rectangle: a range selected past its data ends where the data end
        // (HostParameters.EndsAtData), so its rows cannot be counted here.
        return worksheetSliceInput(source,chosen,p);
      }
      if(longOnly&&!longLayout)return {layout:'columns'};
      if(noData)return noRows(()=>setNoDataPointed(n=>n+1));
      return worksheetInput(source,selected,Number(first),Number(last),longLayout);
    });
  },[useSheet,source,selected,first,last,noData,table,revision,byIdentifier,dataCol,idCols,blockCol,outcomeCols,drafts,described,headingError,sliceError,groupEditor,groupRanges,p]);
  // setSource and the picker reply can arrive in one render. Wait for the new
  // worksheet, then use exactly the same reader and checks as Continue.
  useEffect(()=>{
    if(!confirmed || source===confirmed.base || source!==appliedSource)return;
    const form=pickerButton.current?.form;
    setConfirmed(null);
    if(!source?.pickedRevision || !form || source.selectionError || source.slices?.length ||
       !source.selection?.length || source.selection.length!==selected.length ||
       selected.some((col,i)=>col!==source.selection[i]) || !form.checkValidity() ||
       (source.range && (Math.max(source.firstRow,source.range.first)!==Number(first) || source.range.last!==Number(last)))){
      setError('Check the selected columns and rows before continuing.');
      native('reviewWorksheetPick');
      return;
    }
    form.requestSubmit();
  },[confirmed,source,appliedSource,selected,first,last]);
  const apply=(change:()=>void)=>{try{if(loading)return;change();table.error='';setError('');refresh(n=>n+1);}catch(e){setError((e as Error).message);}};
  // Cells copied in Excel come with their full values. The Paste command of the menu brings them only to a table that has the keyboard.
  const paste=(text:string,known?:any)=>apply(()=>{
    const values=excelValues(text,known?.excel);
    if(values)table.pasteValues(values,c,r);else table.paste(text,c,r);
    setPasted(values?'':shownOnly(text,known));
  });
  const pasteKeys=(text:string,known?:any)=>{if(!container.current?.contains(document.activeElement))return false;paste(text,known);return true;};
  useEffect(()=>{Object.assign(window.statsDirectOperation,{pasteText:paste,pasteKeys});return()=>{delete window.statsDirectOperation.pasteText;delete window.statsDirectOperation.pasteKeys;};});
  function edit(value:string){apply(()=>store.apply([[c,r,value]]));}
  if(longOnly&&!longLayout&&!sliceError)return <div className="data-input"><p>This layout needs a live worksheet with a data column and group identifiers. Entered data and lesson examples use separate columns.</p><button type="button" onClick={onChooseColumns}>Use separate columns</button><button type="button" onClick={()=>{setUseSheet(true);native('refresh');}}>Refresh worksheet</button></div>;
  return <div className="data-input"><p className="hint">{p.mode?.startsWith('Text')?'Select labels or text for this step.':'Select measurements or counts for this step.'}</p>
    <div className="switch"><button type="button" className={useSheet?'chosen':''} disabled={!source} onClick={()=>setUseSheet(true)}>Worksheet columns</button><button type="button" className={!useSheet?'chosen':''} onClick={()=>setUseSheet(false)}>Enter / paste data</button><button type="button" onClick={()=>native('refresh')}>Refresh worksheet</button></div>
    {useSheet&&source?<><p className="source">{source.name}</p>
      {source.lazy&&!p.screen&&!longLayout&&<button ref={pickerButton} type="button" onClick={e=>pickWorksheetSelection(e.currentTarget)}>Select cells in worksheet…</button>}
      {sliceError&&longLayout&&<button type="button" onClick={e=>pickGroupRanges(e.currentTarget)}>Select ranges in worksheet…</button>}
      {canPivot&&!longOnly&&<div className="switch layout-switch"><span>Groups are</span><button type="button" className={!byIdentifier?'chosen':''} onClick={()=>{setByIdentifier(false);native('groupsByIdentifier',{value:false});}}>in separate columns</button><button type="button" className={byIdentifier?'chosen':''} onClick={()=>{setByIdentifier(true);native('groupsByIdentifier',{value:true});}}>{twoWay?'identified by treatment and block columns':'identified by a column of group labels'}</button></div>}
      {sliceError?<><p role="alert" className="error">{sliceError}</p>{longOnly&&<button type="button" onClick={onChooseColumns}>Use separate columns</button>}</>:longLayout&&groupEditor?<GroupRangeFields prompt={p} ranges={groupRanges} change={setGroupRanges} pick={pickGroupRanges}/>:drafts.length?<SliceChooser source={source} drafts={drafts} choices={sliceChoices} prompt={p} equalLength={!!p.equalLength} onChange={(i,part)=>setDrafts(previous=>previous.map((s,j)=>i===j?{...s,...part}:s))} onMove={(i,by)=>setDrafts(previous=>{const j=i+by;if(j<0||j>=previous.length)return previous;const next=[...previous];[next[i],next[j]]=[next[j],next[i]];return next;})}/>:<>
      {longOnly&&!canPivot&&<p className="hint">This layout reads a live worksheet. With entered or lesson data, continue with separate columns and choose that layout when asked again, or open a worksheet and press Refresh worksheet.</p>}
      {longLayout?<>
        <button type="button" onClick={e=>pickGroupRanges(e.currentTarget)}>Select ranges in worksheet…</button>
        <p>{covariance?'Choose the predictor (X) column, the outcome (Y) column(s), one per replicate, and the column(s) whose values label each observation\u2019s group (series).':`Choose the data column, then the ${twoWay?`${idLabel.toLowerCase()} and the ${blockLabel.toLowerCase()} columns`:'column(s) whose values label each observation\u2019s group'}.`} {p.maxColumns<10000?`${p.minColumns}–${p.maxColumns} groups allowed.`:`At least ${p.minColumns} group(s).`}</p>
        <div className="roles">
          <fieldset><legend>{dataLabel}</legend><div className="column-chooser">{source.columns.map((label:string,i:number)=>!!label&&<label key={i}><input type="radio" name="long-data" checked={dataCol===i} onChange={()=>setDataCol(i)}/><span>{columnName(i)} · {label}</span></label>)}</div></fieldset>
          <fieldset><legend>{idLabel}</legend><div className="column-chooser">{source.columns.map((label:string,i:number)=>!!label&&<label key={i}><input type={twoWay?'radio':'checkbox'} name="long-ids" checked={idCols.includes(i)} onChange={e=>setIdCols(a=>twoWay?[i]:e.target.checked?[...a,i]:a.filter(n=>n!==i))}/><span>{columnName(i)} · {label}</span>{!twoWay&&idCols.includes(i)&&<b>{idCols.indexOf(i)+1}</b>}</label>)}</div></fieldset>
          {covariance&&<fieldset><legend>{outcomesLabel}</legend><div className="column-chooser">{source.columns.map((label:string,i:number)=>!!label&&<label key={i}><input type="checkbox" name="long-outcomes" checked={outcomeCols.includes(i)} onChange={e=>setOutcomeCols(a=>e.target.checked?[...a,i]:a.filter(n=>n!==i))}/><span>{columnName(i)} · {label}</span>{outcomeCols.includes(i)&&<b>{outcomeCols.indexOf(i)+1}</b>}</label>)}</div></fieldset>}
          {twoWay&&<fieldset><legend>{blockLabel}</legend><div className="column-chooser">{source.columns.map((label:string,i:number)=>!!label&&<label key={i}><input type="radio" name="long-block" checked={blockCol===i} onChange={()=>setBlockCol(i)}/><span>{columnName(i)} · {label}</span></label>)}</div></fieldset>}
        </div>
        <p className="selection">{covariance?'X':'Data'}: {Number.isInteger(dataCol)?source.columns[dataCol!]:'None'}{covariance&&<> · Y: {outcomeCols.map(i=>source.columns[i]).join(', ')||'None'}</>} · {twoWay?idLabel:'Groups'}: {idCols.map(i=>source.columns[i]).join(', ')||'None'}{twoWay&&<> · {blockLabel}: {Number.isInteger(blockCol)?source.columns[blockCol!]:'None'}</>}</p>
      </>:<>
      <p>{columnsWanted(p.minColumns,p.maxColumns)}</p>
      <div className="column-chooser">{source.columns.map((label:string,i:number)=>!!label&&<label key={i}><input type="checkbox" checked={selected.includes(i)} onChange={e=>setSelected(a=>e.target.checked?[...a,i]:a.filter(n=>n!==i))}/><span>{columnName(i)} · {label}</span>{selected.includes(i)&&<b>{selected.indexOf(i)+1}</b>}</label>)}</div>
      <p className="selection">Selected order: {selected.map(i=>source.columns[i]).join(' → ')||'None'}</p></>}<div className="row-range"><label>First worksheet row<input type="number" min={source.firstRow} value={first} onChange={e=>setRowOverride({first:e.target.value,last})}/></label><label>Last worksheet row<input type="number" max={source.rows} value={last} onChange={e=>setRowOverride({first,last:e.target.value})}/></label></div>{noData?<p key={noDataPointed} ref={noDataNote} tabIndex={-1} role="alert" className="error no-data">{HEADINGS_ONLY}</p>:<p className="hint">{suggestedRows.matched&&!rowOverride?'The row range is that of the earlier selection, which this one is matched to row by row.':'The row range follows the selected cells or columns.'} {source.hiddenSpans?.length?'Hidden rows and columns are excluded. ':''}Missing cells inside this range retain their worksheet positions.</p>}</>}
    </>:<fieldset disabled={loading} aria-busy={loading}>{loading&&<p role="status">Loading selected worksheet data…</p>}<div className="grid-tools"><button type="button" onClick={()=>{window.statsDirectOperation.pasteText=paste;native('paste');}}>Paste data</button>{!p.fixedRows&&<button type="button" disabled={rows===MAX_ROWS} onClick={()=>apply(()=>table.dimensions(Math.min(MAX_ROWS,rows+10),titles.length))}>+ 10 rows</button>}{titles.length<table.maxColumns&&<button type="button" onClick={()=>apply(()=>table.dimensions(rows,titles.length+1))}>+ Column</button>}{titles.length>p.minColumns&&<button type="button" onClick={()=>apply(()=>{table.dimensions(rows,titles.length-1);setSelection(empty);})}>Remove last column</button>}<span>{rows} rows × {titles.length} columns</span></div>
      {p.rowLabels&&<p>Rows: {p.rowLabels.join(' / ')}</p>}<label className="cell-editor">Row {r+1}, column {c+1}<input value={cell} aria-label="Selected data cell" onChange={e=>{setCell(e.target.value);edit(e.target.value);}} onKeyDown={e=>{const movement=cellMovement(e);if(movement){e.preventDefault();e.stopPropagation();selectAdjacentCell([c,r],movement,titles.length,rows,setSelection,grid.current);}}}/></label>
      <div ref={container} className="grid"><div className="grid-frame"><DataEditor ref={grid} provideEditor={arrowKeyEditor} trapFocus width={Math.min(width,40+170*titles.length)} height={Math.min(300,36+34*rows+(40+170*titles.length>width?16:0))} rowMarkerWidth={40} headerHeight={36} rowHeight={34} columns={titles.map(title=>({title,width:170}))} rows={rows} rowMarkers="number" getCellsForSelection={true} getCellContent={([x,y])=>({kind:GridCellKind.Text,data:store.get(x,y),displayData:store.get(x,y),allowOverlay:!loading,readonly:loading})} gridSelection={selection} onGridSelectionChange={setSelection} onCellsEdited={items=>{apply(()=>store.apply(items.filter(({value})=>value.kind===GridCellKind.Text).map(({location:[x,y],value})=>[x,y,value.data])));return true;}} onPaste={(target,values)=>{setPasted('');apply(()=>table.pasteValues(values,target[0],target[1]));return false;}} smoothScrollX smoothScrollY/></div></div>
      <details onToggle={e=>setShowTitles(e.currentTarget.open)}><summary>Column names</summary>{showTitles&&titles.map((title,i)=><label className="field" key={i}>Column {i+1}<input value={title} onChange={e=>apply(()=>{store.columns[i]=e.target.value;})}/></label>)}</details>{pasted&&<p role="status" className="hint">{pasted}</p>}<p className="hint">Paste tab-separated cells without headings or totals. Use * for a missing observation. Blank trailing rows are ignored.</p></fieldset>}

    {p.mode?.includes('Coding')&&<p className="hint">Text columns are treated as categories. The engine will ask about reference categories when dummy coding is needed.</p>}{error&&<p role="alert" className="error">{error}</p>}
  </div>;
}
const tutorInputs=new Map<symbol,()=>any>();
function OptionFields({fields,value,setValue}:{fields:any[],value:any,setValue:(v:any)=>void}) {
  const render=(f:any)=>{
    const disabled=!!f.disabled||(f.enabledWhen&&!f.enabledWhen.values.map(String).includes(String(value[f.enabledWhen.name])));
    const change=(v:any)=>setValue({...value,[f.name]:v});
    return <label className={`field${f.kind==='boolean'?' checkbox-field':''}`} key={f.name}>
      {f.kind==='boolean'?<><input name={f.name} type="checkbox" disabled={disabled} checked={!!value[f.name]} onChange={e=>change(e.target.checked)}/>{f.label}</>:
      <>{f.label}{f.kind==='select'?<select name={f.name} disabled={disabled} value={value[f.name]} onChange={e=>change(e.target.value)}>{f.options.map((o:any)=><option key={o.value} value={o.value}>{o.label}</option>)}</select>:
      f.kind==='colour'?<input name={f.name} type="color" disabled={disabled} value={value[f.name]} onChange={e=>change(e.target.value)}/>:
      <input name={f.name} disabled={disabled} type={f.kind==='text'?'text':'number'} step={f.kind==='integer'?1:'any'} value={value[f.name]??''} min={f.min??undefined} max={f.max??undefined} required={!f.optional&&f.kind!=='text'} onChange={e=>change(e.target.value)}/>}</>}
    </label>;
  };
  const groups=[...new Set(fields.map(f=>f.group).filter(Boolean))];
  return <><div className="fields">{fields.filter(f=>!f.group).map(render)}</div>{groups.map(group=><details key={group}><summary>{group}</summary><div className="fields">{fields.filter(f=>f.group===group).map(render)}</div></details>)}</>;
}
// The engine's reason for asking again (p.error) is about the data it was given: once the data in the
// form change, it no longer applies. Hide it then rather than leave it above corrected data until Run
// (1.1.21 walkthrough: the padding question declined, the range corrected, the old reason still shown).
// Long columns are compared by length and ends only, so a change in the middle alone keeps the reason.
export function dataFingerprint(input:any){return JSON.stringify(input,(_k,v)=>Array.isArray(v)&&v.length>64?[v.length,...v.slice(0,32),...v.slice(-32)]:v);}
// Both forms are keyed by the prompt's token, so each new question starts a new baseline.
function useDataReason(p:any){
  const baseline=useRef<{key?:string,changed:boolean}>({changed:false});
  const [,refresh]=useState(0);
  const seen=(read:()=>any)=>{
    const b=baseline.current;if(!p.error||b.changed)return;
    let key:string;try{key=dataFingerprint(read());}catch{return;}
    if(b.key===undefined)b.key=key;else if(key!==b.key){b.changed=true;refresh(n=>n+1);}
  };
  return {reason:baseline.current.changed?'':p.error,seen};
}
function Prompt({p,source,onSubmit,onCancel,initial,busy,embedded=false,register}:{p:any,source:any,onSubmit:(v:any)=>void,onCancel:()=>void,initial:any,busy:boolean,embedded?:boolean,register?:(reader:(preview?:boolean)=>any)=>void}) {
  const initialValue=()=>initial??(p.kind==='options'?Object.fromEntries(p.options.map((o:any)=>[o.value,o.selected])):['fields','settings'].includes(p.kind)?p.initial??Object.fromEntries(p.fields.map((o:any)=>[o.name,o.defaultValue??''])):p.kind==='selectList'?(p.defaultValue??[]):p.defaultValue??'');
  const [value,setValue]=useState<any>(initialValue),[error,setError]=useState(''); const gridValue=useRef<()=>any>(()=>{throw new Error('Enter or select data.');}); const resolving=useRef(false);const {reason,seen}=useDataReason(p);
  const selectionError=useRef<HTMLParagraphElement>(null);
  useEffect(()=>{
    if(p.pickOnSheet && error)selectionError.current?.scrollIntoView({block:'nearest'});
  },[error,p.pickOnSheet]);
  const optionsPage=p.kind==='settings'||p.name==='graphicsOptions';
  const heading=p.kind==='settings'?'Current defaults':p.prompt==='Enter a value'&&p.kind==='confidence'?'Confidence level':p.prompt==='Enter a value'&&p.kind==='grid'?'Enter the data table':p.prompt||p.title;
  // A set of options with no default opens with none chosen. A run without an answer marks them and stays on the form.
  const [unanswered,setUnanswered]=useState(false),choices=useRef<HTMLDivElement>(null);
  const entered=(preview=false)=>{
    if(p.kind==='option'&&!p.options.some((o:any)=>o.value===value)){
      if(!preview){setUnanswered(true);choices.current?.querySelector('input')?.focus();}
      throw new Error(`Please choose one of the options under “${heading}”.`);
    }
    return p.kind==='grid'?gridValue.current():p.date?dateEntry(value):value;
  };
  useLayoutEffect(()=>{register?.((preview?:boolean)=>entered(preview));},[value,p.kind,register]);
  const tutorKey=useRef(Symbol());
  useEffect(()=>{tutorInputs.set(tutorKey.current,()=>({prompt:p.prompt,name:p.name,kind:p.kind,value:entered(true)}));return()=>{tutorInputs.delete(tutorKey.current);};},[p,value]);
  const Container=embedded?'div':'form';
  if(p.confirmPadding)return <section role="alertdialog" aria-labelledby="padding-title" aria-describedby="padding-warning"
    onKeyDown={e=>{if(e.key==='Escape'&&!busy){e.preventDefault();onSubmit(false);}}}>
    <h2 id="padding-title">{p.title}</h2><p id="padding-warning">{p.prompt}</p>
    <div className="actions">
      <button type="button" onClick={()=>native('selectionHelp')}>Help</button>
      <button type="button" disabled={busy} onClick={()=>onSubmit(false)}>Cancel</button>
      <button type="button" autoFocus className="primary" disabled={busy} onClick={()=>onSubmit(true)}>OK</button>
    </div>
  </section>;
  function submit(e:React.FormEvent){
    e.preventDefault();
    if(resolving.current||busy)return;
    function refused(reason:unknown){
      resolving.current=false;
      setError(submitError(reason));
      if(p.pickOnSheet)native('reviewWorksheetPick');
    }
    try{
      const v=entered();
      setError('');resolving.current=true;
      resolveInput(v).then(resolved=>{resolving.current=false;onSubmit(resolved);}).catch(refused);
    }catch(reason){refused(reason);}
  }
  return <Container className={embedded?'embedded-prompt':optionsPage?'settings-form':p.kind==='grid'?'worksheet-form':undefined} onSubmit={embedded?undefined:submit}><fieldset disabled={busy}><div className="prompt-body">{!(embedded&&p.kind==='boolean')&&<h2>{heading}{unanswered&&' - please choose one'}</h2>}{p.rubric&&<p className="rubric">{p.rubric}</p>}{reason&&<p className="error" role="alert">{reason}</p>}
    {p.kind==='settings'?<><p>These defaults are saved for new analyses. Analyses already open keep their current settings.</p><div className="settings">{p.fields.map((f:any)=><div key={f.name} className="field">{f.kind==='boolean'?<label><input type="checkbox" disabled={f.disabled} checked={!!value[f.name]} onChange={e=>setValue({...value,[f.name]:e.target.checked})}/>{f.prompt}</label>:<label>{f.prompt}<select aria-label={f.prompt} value={value[f.name]} onChange={e=>setValue({...value,[f.name]:e.target.value})}>{f.options.map((o:any)=><option key={o.value} value={o.value}>{o.label}</option>)}</select></label>}{f.note&&<span className="hint">{f.note}</span>}</div>)}</div><p className="hint" hidden={!p.fields.some((f:any)=>f.name==='use-default-ci')}>Turn off “Use a default confidence interval” to choose confidence separately for each analysis. Methods that require an explicit confidence or probability still ask for it.</p></>:
    p.kind==='boolean'&&embedded?<label className="field checkbox-field"><input type="checkbox" checked={value===true} onChange={e=>setValue(e.target.checked)}/>{p.prompt}</label>:p.kind==='boolean'?<div className="yesno"><label><input type="radio" name={`boolean-${p.name}`} checked={value===true} onChange={()=>setValue(true)}/>Yes</label><label><input type="radio" name={`boolean-${p.name}`} checked={value!==true} onChange={()=>setValue(false)}/>No</label></div>:
    p.kind==='options'?<div className="choices">{p.options.map((o:any)=><label key={o.value}><input type="checkbox" checked={!!value[o.value]} onChange={e=>setValue({...value,[o.value]:e.target.checked})}/>{o.label}</label>)}</div>:
    p.kind==='option'?<div className={unanswered?'choices unanswered':'choices'} ref={choices}>{p.options.map((o:any)=><label key={o.value}><input type="radio" name={`choice-${p.name}`} aria-invalid={unanswered||undefined} checked={value===o.value} onChange={()=>{setValue(o.value);setUnanswered(false);setError('');}}/>{o.label}</label>)}</div>:
    p.kind==='selectList'?<div className="choices">{p.allowNone&&!p.multiple&&<label><input type="radio" name={`list-${p.name}`} checked={value.length===0} onChange={()=>setValue([])}/>None</label>}{p.options.map((o:any)=><label key={o.value}><input type={p.multiple?'checkbox':'radio'} name={`list-${p.name}`} checked={value.includes(Number(o.value))} onChange={e=>setValue(p.multiple?(e.target.checked?[...value,Number(o.value)]:value.filter((x:number)=>x!==Number(o.value))):[Number(o.value)])}/>{o.label}</label>)}</div>:
    p.kind==='grid'?<DataInput onChooseColumns={()=>onSubmit({layout:"columns"})} p={p} source={source} initial={initial??p.initial} fieldOnly={embedded} onSkip={p.skip&&!embedded?()=>onSubmit({skip:true}):undefined} onChange={f=>{gridValue.current=f;seen(f);}}/>:
    p.kind==='fields'?<OptionFields fields={p.fields} value={value} setValue={setValue}/>:
    <label className="field">{p.kind==='confidence'?(p.prompt==='Enter a value'?'Confidence level (%)':'Percentage (%)'):'Value'}<input autoFocus={!embedded} aria-label={p.kind==='confidence'?(p.prompt==='Enter a value'?'Confidence level (%)':'Percentage (%)'):'Value'} required={p.kind!=='text'} type={p.kind==='text'?'text':'number'} maxLength={p.kind==='text'&&p.maxLength>0?p.maxLength:undefined} step={p.kind==='integer'?1:'any'} min={p.min??undefined} max={p.max??undefined} value={value} onChange={e=>setValue(e.target.value)}/></label>}
    {error&&<p ref={selectionError} className="error" role="alert">{error}</p>}</div>{!embedded&&<div className="actions"><button className="primary" type="submit">{p.submitLabel??(p.kind==='settings'?'Save defaults':'Continue →')}</button>{optionsPage&&<button type="button" onClick={onCancel}>Cancel</button>}{p.skip&&<button type="button" onClick={()=>onSubmit({skip:true})}>{p.skip}</button>}{optionsPage&&busy&&<span role="status">{p.kind==='settings'?'Saving defaults…':'Saving options…'}</span>}</div>}</fieldset></Container>;
}
// The paired-test data and agreement choice share one Run, as on Windows.
// The engine still validates both answers through its normal input boundary.
function PairedPrompt({p,source,initial,initialAgreement,busy,onSubmit}:{p:any,source:any,initial:any,initialAgreement:boolean,busy:boolean,onSubmit:(input:any,agreement:boolean)=>void}) {
  const [editing,setEditing]=useState(!!initial),[agreement,setAgreement]=useState(initialAgreement),[error,setError]=useState(''),[loading,setLoading]=useState(false),[columnCount,setColumnCount]=useState(0),[rangeCount,setRangeCount]=useState(0);
  const reader=useRef<()=>any>(()=>{throw new Error('Choose the paired measurements.');}),resolving=useRef(false),tutorKey=useRef(Symbol());
  const {reason,seen}=useDataReason(p);
  const selected=source?.selection??[];
  const rows=worksheetRows(source,selected,p.length,p.matchedRows);
  // Never silently reduce a wider selection to two columns. Keep identifier layouts
  // in the normal chooser so their data/group roles remain explicit. The column names
  // alone go to the chooser too, which says why no rows are read (worksheetRows).
  const compact=!editing&&!p.error&&source&&!source.slices&&selected.length>=1&&selected.length<=2&&!rows.none&&
    selected.every((c:number)=>Number.isInteger(c)&&c>=0&&c<source.columns.length)&&!(p.groupIdentifiers&&p.groupsByIdentifier);
  const chooserSource=React.useMemo(()=>source?.selection?.length>2?{...source,selection:[]}:source,[source]);
  const read=()=>compact?worksheetInput(source,selected,rows.first,rows.last):reader.current();
  const count=compact?selected.length:columnCount;
  useEffect(()=>{tutorInputs.set(tutorKey.current,()=>({prompt:p.prompt,name:p.name,kind:p.kind,value:read(),agreement:agreement&&count!==1}));return()=>{tutorInputs.delete(tutorKey.current);};});
  async function submit(e:React.FormEvent) {
    e.preventDefault();if(resolving.current||busy)return;
    resolving.current=true;setLoading(true);setError('');
    try { const input=await resolveInput(read());onSubmit(input,agreement&&(input.layout==='long'||input.columns.length===2)); }
    catch(e){setError(submitError(e));}
    finally {resolving.current=false;setLoading(false);}
  }
  return <form className="paired-inputs" onSubmit={submit}><fieldset disabled={busy||loading}>
    <h2>Paired measurements</h2>
    {reason&&<p className="error" role="alert">{reason}</p>}
    {compact?<><p className="source">{source.name}</p><p className="selection">{selected.map((c:number)=>source.columns[c]).join(' → ')}<br/>Worksheet rows {rowRangeText(source,Number(rows.first),Number(rows.last))}</p><button type="button" onClick={()=>setEditing(true)}>Change data…</button></>:
      <DataInput p={p} source={chooserSource} initial={initial??p.initial} onChooseColumns={()=>onSubmit({layout:'columns'},agreement)} onChange={f=>{reader.current=f;seen(f);try{const input=f();setColumnCount(input.layout?0:input.lazy?(input.request.slices??input.request.columns).length:input.columns.length);setRangeCount(input.lazy&&input.request.slices?input.request.slices.length:0);}catch{setColumnCount(0);setRangeCount(0);}}}/>}
    {!compact&&rangeCount===2&&<p className="hint">The paired t test takes each difference as range 1 minus range 2.</p>}
    <p><label><input type="checkbox" name="paired-agreement" disabled={count===1} checked={agreement&&count!==1} onChange={e=>setAgreement(e.target.checked)}/>Agreement analysis</label></p>
    {count===1&&<p className="hint">One column is treated as differences. Agreement analysis needs the two original measurement columns.</p>}
    {error&&<p className="error" role="alert">{error}</p>}
    <div className="actions"><button className="primary" type="submit">Run</button>{loading&&<span role="status">Reading selected data…</span>}</div>
  </fieldset></form>;
}
function AnalysisForm({p,source,busy,initial,onSubmit,embedded=false,register}:{p:any,source:any,busy:boolean,initial?:any,onSubmit:(v:any)=>void,embedded?:boolean,register?:(reader:()=>any)=>void}) {
  const readers=useRef(new Map<string,(preview?:boolean)=>any>()),values=useRef<any>({...p.values,...initial?.values}),timer=useRef<ReturnType<typeof setTimeout>>(),resolving=useRef(false);
  const [error,setError]=useState('');
  const read=(preview=false)=>{
    const next={...values.current};
    for(const field of p.fields)try{next[field.name]=readers.current.get(field.name)?.(preview)??next[field.name];}catch(e){if(!preview)throw e;}
    return {values:next,preview};
  };
  const latest=useRef({p,busy,onSubmit});latest.current={p,busy,onSubmit};
  useLayoutEffect(()=>{register?.(()=>read());});
  useEffect(()=>()=>clearTimeout(timer.current),[]);
  async function submit(preview=false) {
    clearTimeout(timer.current);if(resolving.current||latest.current.busy)return;
    try {
      resolving.current=true;const input=await resolveInput(read(preview));values.current=input.values;setError('');latest.current.onSubmit(input);
    } catch(e){if(!preview)setError(submitError(e));}
    finally {resolving.current=false;}
  }
  const Container=embedded?'div':'form';
  return <Container className="analysis-form" onSubmit={embedded?undefined:e=>{e.preventDefault();void submit();}} onChange={()=>{
    if(embedded)return;clearTimeout(timer.current);timer.current=setTimeout(()=>void submit(true),300);
  }}>
    {p.error&&<p className="error" role="alert">{p.error}</p>}
    {p.fields.map((f:any)=><Prompt key={f.name} p={f} source={source} initial={values.current[f.name]??p.values?.[f.name]} busy={busy} embedded register={read=>readers.current.set(f.name,read)} onSubmit={()=>{}} onCancel={()=>{}}/>)}
    {error&&<p className="error" role="alert">{error}</p>}
    {!embedded&&<div className="actions"><button className="primary" disabled={busy} type="submit">Run</button></div>}
  </Container>;
}
function InstantEditor({steps,onRun,busy}:{steps:any[],onRun:(steps:any[])=>void,busy:boolean}) {
  const readers=useRef(new Map<number,()=>any>()),[error,setError]=useState(''),resolving=useRef(false);
  return <form className="instant-inputs" onSubmit={e=>{e.preventDefault();if(resolving.current)return;try{const values=steps.map((s,i)=>readers.current.get(i)!());setError('');resolving.current=true;Promise.all(values.map(resolveInput)).then(resolved=>{resolving.current=false;onRun(steps.map((s,i)=>({...s,value:resolved[i]})));}).catch((err:Error)=>{resolving.current=false;setError(err.message);});}catch(e){setError((e as Error).message);}}}>
    <h2>Data and parameters</h2>
    {steps.map((s,i)=>s.p.kind==='form'?<AnalysisForm key={i} p={s.p} initial={s.value} source={null} busy={busy} onSubmit={()=>{}} embedded register={reader=>readers.current.set(i,reader)}/>:<Prompt key={i} p={s.p} initial={s.value} source={null} busy={busy} onSubmit={()=>{}} onCancel={()=>{}} embedded register={reader=>readers.current.set(i,reader)}/>)}
    {error&&<p className="error" role="alert">{error}</p>}
    <div className="actions"><button className="primary" disabled={busy}>Recalculate</button></div>
  </form>;
}
function App(){
  const [config,setConfig]=useState<any>({title:'Analysis'}),[worksheetSource,setSource]=useState<any>(null),[state,setState]=useState<any>({state:'ready'}),[busy,setBusy]=useState(false),[error,setError]=useState('');
  const source=React.useMemo(()=>worksheetSource?.unavailableReason?null:config.id==='SortInPlace'?sortSource(worksheetSource):worksheetSource,[worksheetSource,config.id]);
  const [repeat,setRepeat]=useState(false);
  const autoSelection=useRef(new Set<number>());
  const answers=useRef(new InstantAnswers()),pairedAgreement=useRef(false),pendingAgreement=useRef<boolean|undefined>(undefined);
  const [result,setResult]=useState<any>(null),[steps,setSteps]=useState<any[]>([]);
  // Where output frames go: the definition's placement in a live worksheet, as on Windows, else a new document.
  const [placement,setPlacement]=useState<string|undefined>(undefined),[includeSource,setIncludeSource]=useState(true);
  useEffect(()=>{window.statsDirectOperation={prepareRepeat:()=>{answers.current=new InstantAnswers();autoSelection.current.clear();setResult(null);setBusy(true);},tutorSnapshot:()=>({inputs:Array.from(tutorInputs.values()).map(read=>{try{const input=read();return JSON.stringify(input).length<=50000?input:{error:'Input too large for the tutor; choose a smaller worksheet range.'};}catch(e){return {error:(e as Error).message};}})}),configure:(c:any)=>setConfig(c),setSource:(s:any)=>{
    // Finish replacing the columns and resetting the old selection before the
    // bridge returns. Otherwise the reset can erase the first click after Refresh.
    flushSync(()=>setSource(s));
  },worksheetRangesPicked:(result:any)=>window.dispatchEvent(new CustomEvent('worksheetRangesPicked',{detail:result})),columnData:(r:any)=>{const p=pendingColumns.get(r?.token);if(!p)return;pendingColumns.delete(r.token);if(r.error)p.reject(new Error(r.error));else p.resolve(r);},update:(s:any)=>{setState(previous=>s.state==='running'&&previous.prompt?.kind==='form'?{...s,state:'input',prompt:previous.prompt}:s);setBusy(s.state==='running');setError('');if(s.state==='input'){
      if(s.prompt.kind==='boolean'&&s.prompt.name==='doAgreement'&&pendingAgreement.current!==undefined&&!s.prompt.error){
        const value=pendingAgreement.current;pendingAgreement.current=undefined;answers.current.record(s.prompt,value);
        setState({...s,state:'running',progress:'Calculating…'});setBusy(true);native('answer',{token:s.token,value});return;
      }
      if(s.prompt.error&&s.prompt.kind==='grid'&&s.prompt.name==='data')pendingAgreement.current=undefined;
      const next=answers.current.next(s.prompt);if(next.found){setBusy(true);native('answer',{token:s.token,value:next.value});}}if(['complete','cancelled','failed'].includes(s.state))pendingAgreement.current=undefined;if(s.state==='complete')setSteps(answers.current.finish());},showResult:(r:any)=>{setResult(r);window.scrollTo(0,0);},resultKept:(name:string)=>setResult((r:any)=>r?{...r,kept:name}:r),error:(s:string)=>{setError(s);setBusy(false);}};native('ready');return()=>{delete window.statsDirectOperation;};},[]);
  useEffect(()=>{
    const p=state.prompt,selected=source?.selection??[];
    // An explicit pick has its own confirmation token. Only a selection that
    // was already present at start or refresh belongs to this shortcut.
    if(state.state!=='input'||busy||config.id==='TPaired'||!p?.autoSelect||p.screen||p.initial||p.error||!source||source.slices||source.selectionError||source.pickedRevision||state.continuePicker||
      (p.groupIdentifiers&&p.groupsByIdentifier)||selected.length<p.minColumns||selected.length>p.maxColumns||
      selected.some((c:number)=>!Number.isInteger(c)||c<0||c>=source.columns.length)||autoSelection.current.has(state.token))return;
    // The column names alone hold no data: nothing is read, and the data chooser says why (worksheetRows). A refreshed
    // selection of data runs this again.
    const rows=worksheetRows(source,selected,p.length,p.matchedRows);
    if(rows.none)return;
    autoSelection.current.add(state.token);setBusy(true);
    Promise.resolve().then(()=>resolveInput(worksheetInput(source,selected,rows.first,rows.last))).then(value=>{
      answers.current.record(p,value);native('answer',{token:state.token,value});
    }).catch((e:Error)=>{setError(e.message);setBusy(false);});
  },[state,source,busy,config.id]);
  // Follow the question presented by the engine, irrespective of the analysis
  // or the variable name. Layout choices, padding and write destinations need
  // an explicit decision. A field inside a form never submits the whole form.
  const question=state.prompt;
  const paired=question?.kind==='grid' && config.id==='TPaired' && question.name==='data';
  const pickOnSheet=question?.kind==='grid' && !!source?.lazy && !paired &&
    !question.screen && !question.confirmPadding && !question.groupIdentifiers &&
    !state.writesWorksheet && !config.derivedOutput && !config.instant;
  const openPicker=pickOnSheet && !question.error && !question.initial && !question.rubric &&
    (state.continuePicker || question.clearSelection);
  useEffect(()=>{
    if(state.continuePicker && !openPicker)native('reviewWorksheetPick');
  },[state.token,state.continuePicker,openPicker]);
  const isActive=['input','running'].includes(state.state),isGraphics=config.id==='GraphicsOptions',isSettings=isGraphics||['AnalysisOptions','MetaCalculationOptions','MetaPlotOptions'].includes(config.id);
  const usesSlices = !!source?.slices || !!state.usesSliceInput;
  const canWriteBack = source?.lazy && !config.reportDestination;
  const outputPlacement = config.reportDestination ? 'new' : placement ?? (source?.lazy ? state.placement ?? 'new' : 'new');
  const instructions = isGraphics ? 'These options are saved for new charts. Charts already in a report do not change.'
    : isSettings ? 'Review all defaults below, then save them together.'
    : config.reportDestination ? `Report destination: ${config.reportDestination}`
    : 'Results collect in the active report. Use File → New Report to start another.';
  return <main className={isSettings?'options-page':undefined} data-operation-token={state.token} data-operation-state={state.state}><header><div><div className="eyebrow">ANALYSIS / STATSDIRECT</div><h1>{config.title}</h1><p>{instructions}</p></div><MethodHelpButton onClick={()=>native('help')}/></header>
    {!isSettings&&!config.instant&&state.prompt?.kind==='grid'&&<div className="analysis-repeat">
      <input type="checkbox" id="analysis-repeat" aria-describedby="analysis-repeat-hint" checked={repeat} onChange={e=>{setRepeat(e.target.checked);native('repeat',{enabled:e.target.checked});}}/>
      <div><label htmlFor="analysis-repeat">Start another run after this one</label><div id="analysis-repeat-hint" className="hint">StatsDirect will ask for new data.</div></div>
    </div>}
    {worksheetSource?.unavailableReason&&<p className="error" role="alert">{worksheetSource.unavailableReason}</p>}
    {error&&error!==worksheetSource?.unavailableReason&&<p className="error" role="alert">{error}</p>}
    {state.writesWorksheet&&!config.instant&&source&&isActive&&(config.reportDestination
      ? <p className="source">Output columns open in a new worksheet.</p>
      : <label className="source">Write the results <select name="output-placement" value={outputPlacement} onChange={e=>{setPlacement(e.target.value);native('outputMode',{placement:e.target.value});}}><option value="new">into a new worksheet document</option>{canWriteBack&&<><option value="AfterSelection">after the selected worksheet columns (inserted)</option><option value="BeforeSelection">before the selected worksheet columns (inserted)</option><option value="ReplaceSelection">in place of the selected worksheet columns</option><option value="LastColumn">after the last used worksheet column</option><option value="FirstColumn">as the first worksheet columns (inserted)</option></>}</select></label>)}
    {config.derivedOutput&&source&&!usesSlices&&isActive&&outputPlacement==='new'&&<label className="source"><input type="checkbox" checked={includeSource} onChange={e=>{setIncludeSource(e.target.checked);native('outputMode',{includeSource:e.target.checked});}}/> Keep original worksheet columns alongside the derived columns in a new worksheet. Uncheck for derived columns only.</label>}
    <ResultPreview result={result} busy={busy} onKeep={()=>native('keepResult',{id:result.id})}/>
    {state.state==='complete'&&state.suggestions?.length>0&&<section className="follow-on"><h2>Follow-on analyses</h2><p>These methods continue from the inputs and results of this analysis, as StatsDirect for Windows offers after a result.</p>
      <div className="choices">{state.suggestions.map((s:any)=><button key={s.operation} type="button" onClick={()=>native('followOn',{operation:s.operation,title:s.title,help:s.help??null})}>{s.title}</button>)}</div></section>}
    {config.instant&&state.state==='complete'&&steps.length>0&&<InstantEditor steps={steps} busy={busy} onRun={edited=>{answers.current.restart(edited);autoSelection.current.clear();setResult(null);setBusy(true);native('start');}}/>}
    {state.state==='ready'&&<section><h2>{config.unavailable?'Method help available':error?'Unable to open the form':'Opening input form…'}</h2>{config.unavailable&&<p className="notice">{config.unavailable}</p>}{error&&!config.unavailable&&<button className="primary" disabled={busy} onClick={()=>{setBusy(true);native('start');}}>Try again</button>}</section>}
    {/* A rejected answer is shown again for correction, except for an option prompt, whose re-ask carries the engine's corrected default (the layout choice after a columns-only source). */}
    {state.state==='input'&&(state.prompt.kind==='form'?<AnalysisForm key={state.prompt.name} p={state.prompt} source={source} busy={busy} onSubmit={value=>{if(!value.preview)answers.current.record(state.prompt,value);setBusy(true);native('answer',{token:state.token,value});}}/>:paired?
      <PairedPrompt key={state.token} p={state.prompt} source={source} busy={busy} initial={state.prompt.error?answers.current.previous(state.prompt):undefined} initialAgreement={pairedAgreement.current} onSubmit={(value,agreement)=>{pairedAgreement.current=agreement;pendingAgreement.current=agreement;answers.current.record(state.prompt,value);setBusy(true);native('answer',{token:state.token,value});}}/>:
      <Prompt key={state.token} p={pickOnSheet?{...question,pickOnSheet,openPicker,continuePicker:state.continuePicker}:question} source={source} busy={busy} initial={state.prompt.error&&state.prompt.kind!=='option'?answers.current.previous(state.prompt):undefined} onCancel={()=>{setBusy(true);native('cancel');}} onSubmit={value=>{answers.current.record(state.prompt,value);if((state.prompt.name==='layout2d'||state.prompt.name==='layoutCovariance')&&state.prompt.kind==='option')native('groupsByIdentifier',{value:value==='identifiers'});setBusy(true);native('answer',{token:state.token,value});}}/>)}
    {state.state==='running'&&<section aria-live="polite"><h2>{state.progress||'Calculating…'}</h2><progress value={state.fraction??undefined} max={1}/><p>You can read help and earlier reports while this calculation runs.</p></section>}
    {!isActive&&state.state!=='ready'&&!(config.instant&&state.state==='complete')&&<section><h2>{state.state==='complete'?(isGraphics?'Graphics options saved':isSettings?'Analysis defaults saved':'Analysis complete'):state.state==='cancelled'?(isSettings?'Changes cancelled':'Analysis cancelled'):'Analysis could not finish'}</h2><p className={state.state==='failed'?'error':''}>{state.error|| (state.state==='complete'?(isGraphics?'New charts will use these options, including after restarting StatsDirect.':isSettings?'These settings will be used by new analyses, including after restarting StatsDirect.':'Your results have been added to the active report.'):(isSettings?'Your saved defaults are unchanged.':'No final report was created.'))}</p><button className="primary" disabled={busy} onClick={()=>{answers.current=new InstantAnswers();autoSelection.current.clear();setResult(null);setBusy(true);native('start');}}>{isGraphics?'Edit options':isSettings?'Edit defaults':'Run again'}</button></section>}
    {isActive&&(!isSettings||state.state==='running')&&<div className="cancel"><button onClick={()=>{setBusy(true);native('cancel');}}>{isSettings?'Cancel':'Cancel analysis'}</button><span>{busy?'Waiting for the engine…':'Answers are checked by the StatsDirect engine.'}</span></div>}
    {!isSettings&&!!state.history?.length&&<details className="history"><summary>{state.history.length} completed input steps</summary><ol>{state.history.map((h:any,i:number)=><li key={i}>{h.title||`Input ${i+1}`}</li>)}</ol></details>}
  </main>;
}
createRoot(document.getElementById('root')!).render(<App/>);
