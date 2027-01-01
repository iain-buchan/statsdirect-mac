import React,{useEffect,useRef,useState} from 'react';
import {rangeAddress} from './grouped-ranges.mjs';
import {headingsOnly} from './operation-data.mjs';

export type RangePickStep={key:string,label:string,max:number};
// `columns` asks for the letters of the columns alone, on the worksheet it names (Propensity Scores and Regression).
export type ColumnPick={sheet:string,book:string,multiple:boolean};
export type RangePickRequest={token:string,steps:RangePickStep[],selectionOnly?:boolean,minimum?:number,allowsAreas?:boolean,columns?:ColumnPick,advanceOnPick?:boolean,skipLabel?:string,continuing?:boolean,doubleClickMS?:number};
export type RangePickResult={ranges:any[]}|{source:any}|{letters:string[]}|{skip:true};

export function WorksheetRangePicker({request,selectionLabel,read,readSource,readColumns,advance,finish,confirm}:{
  request:RangePickRequest, selectionLabel:string, read:()=>any[], readSource:()=>any, readColumns:(columns:ColumnPick)=>string[],
  advance:()=>void, finish:(result?:RangePickResult)=>void, confirm:React.MutableRefObject<(()=>void)|null>
}) {
  const [step,setStep]=useState(0),[accepted,setAccepted]=useState<any[]>([]);
  const banner=useRef<HTMLElement>(null);
  // Focusing an empty grid would select A1 and move away from the last column.
  React.useLayoutEffect(()=>{
    if(request.advanceOnPick)banner.current?.focus({preventScroll:true});
  },[request.token]);
  // A message belongs to the selection it was raised for and goes when the selection changes. It is dropped
  // while rendering, not by an effect: an effect runs after the label is drawn and could clear a message
  // raised in between.
  const [raised,setRaised]=useState<{label:string,text:string}|null>(null);
  if(raised&&raised.label!==selectionLabel)setRaised(null);
  const error=raised&&raised.label===selectionLabel?raised.text:'';
  const role=request.steps[step];
  function accept() {
    try {
      if (request.columns) { finish({letters: readColumns(request.columns)}); return; }
      if (request.selectionOnly) {
        const source = readSource();
        if (source.selectionError) throw new Error(source.selectionError);
        if (source.slices?.length && !request.allowsAreas) throw new Error('Select one worksheet area for this input.');
        if (headingsOnly(source)) throw new Error('This selection contains only column names. Select the data rows.');
        if (source.cursorOnly) throw new Error('This selection is a single cell. Select the data rows.');
        const count = source.slices?.length ?? source.selection.length;
        const min = request.minimum ?? 1;
        if (count < min || count > role.max) throw new Error(min === role.max
          ? 'Select ' + min + (min === 1 ? ' column.' : ' columns.') : 'Select ' + min + ' to ' + role.max + ' columns.');
        finish({source});
        return;
      }
      const ranges=read();
      if(ranges.length>role.max)throw new Error(role.max===1?'Select one column for this input.':'Select up to '+role.max+' columns for this input.');
      const combined=[...accepted,...ranges.map(r=>({...r,role:role.key}))];
      if(step+1===request.steps.length){finish({ranges:combined});return;}
      setAccepted(combined);setStep(step+1);setRaised(null);advance();
    }catch(e){setRaised({label:selectionLabel,text:(e as Error).message});}
  }
  // The key listener is attached once and reads the latest render through this ref, so a key pressed just
  // after the selection changes acts on the selection that is shown, never on the one before it.
  const latest=useRef({accept,selectionLabel,finish});
  latest.current={accept,selectionLabel,finish};
  // Secondary click, Return and the button all validate the same physical selection.
  React.useLayoutEffect(()=>{
    confirm.current=()=>latest.current.accept();
    return ()=>{confirm.current=null;};
  },[confirm]);
  useEffect(() => {
    const shortcut = (event: KeyboardEvent) => {
      if (event.isComposing || event.metaKey || event.ctrlKey || event.altKey || event.shiftKey) return;
      const target = event.target as HTMLElement | null;
      if (target?.closest('input, textarea, select, [contenteditable="true"], [role="dialog"], #portal')) return;
      if (event.key === 'Escape') {
        event.preventDefault(); event.stopPropagation(); latest.current.finish();
      } else if (event.key === 'Enter' && latest.current.selectionLabel && !target?.closest('button, a')) {
        event.preventDefault(); event.stopPropagation(); latest.current.accept();
      }
    };
    document.addEventListener('keydown', shortcut, true);
    return () => document.removeEventListener('keydown', shortcut, true);
  }, []);
  return <section ref={banner} tabIndex={-1} className="range-picker" aria-label="Select analysis ranges">
    <div aria-live="polite"><strong>{request.selectionOnly || request.columns ? role.label : 'Select '+role.label}</strong><span>{selectionLabel||'Select cells or column headings'}</span>
      <small>Right-click a column heading or inside a selected range, or press Return to use the selection.</small>
    </div>
    <button type="button" onClick={accept} disabled={!selectionLabel}>{request.advanceOnPick?'Use selection and continue':'Use selection'}</button>
    {request.advanceOnPick && request.skipLabel && <button type="button" onClick={()=>finish({skip:true})}>{request.skipLabel}</button>}
    <button type="button" onClick={()=>finish()}>{request.advanceOnPick?'Back to form':'Cancel'}</button>
    {accepted.length>0&&<small>{request.steps.slice(0,step).map(s=>{
      const ranges=accepted.filter(r=>r.role===s.key);
      const shown=ranges.slice(0,2).map(rangeAddress).join(', ');
      return s.label+' · '+shown+(ranges.length>2?' (+'+(ranges.length-2)+')':'');
    }).join('  /  ')}</small>}
    {error&&<span role="alert">{error}</span>}
  </section>;
}
