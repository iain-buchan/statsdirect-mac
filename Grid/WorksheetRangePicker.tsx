import React,{useState} from 'react';

export type RangePickStep={key:string,label:string,max:number};
export type RangePickRequest={token:string,steps:RangePickStep[]};

export function WorksheetRangePicker({request,selectionLabel,read,advance,finish}:{
  request:RangePickRequest, selectionLabel:string, read:()=>any[], advance:()=>void, finish:(ranges?:any[])=>void
}) {
  const [step,setStep]=useState(0),[accepted,setAccepted]=useState<any[]>([]),[error,setError]=useState('');
  const role=request.steps[step];
  function accept() {
    try {
      const ranges=read();
      if(ranges.length>role.max)throw new Error(role.max===1?'Select one column for this input.':'Select up to '+role.max+' columns for this input.');
      const combined=[...accepted,...ranges.map(r=>({...r,role:role.key}))];
      if(step+1===request.steps.length){finish(combined);return;}
      setAccepted(combined);setStep(step+1);setError('');advance();
    }catch(e){setError((e as Error).message);}
  }
  return <section className="range-picker" aria-label="Select analysis ranges">
    <div aria-live="polite"><strong>{'Select '+role.label}</strong><span>{selectionLabel||'Select cells or column headings'}</span></div>
    <button type="button" onClick={accept} disabled={!selectionLabel}>Use selection</button>
    <button type="button" onClick={()=>finish()}>Cancel</button>
    {error&&<span role="alert">{error}</span>}
  </section>;
}
