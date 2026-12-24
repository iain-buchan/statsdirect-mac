import React,{useLayoutEffect,useRef} from 'react';

export function HiddenPasteDialog({address,cut,finish}:{address:string;cut?:boolean;finish:(approved:boolean)=>void}) {
  const dialog=useRef<HTMLDialogElement>(null);
  useLayoutEffect(()=>{
    const element=dialog.current!;
    element.showModal();
    element.querySelector('button')?.focus();
    return ()=>element.close();
  },[]);
  return <dialog ref={dialog} className="worksheet-dialog" aria-labelledby="hidden-paste-title" aria-describedby="hidden-paste-impact"
    onCancel={event=>{event.preventDefault();finish(false);}}>
    <h2 id="hidden-paste-title">{cut?'Cut cells from hidden rows?':'Paste into hidden cells?'}</h2>
    {cut ? <p id="hidden-paste-impact">Cutting {address} will copy and clear cells in rows hidden by hand. Filtered rows and hidden columns will stay unchanged.</p>
      : <p id="hidden-paste-impact">The destination {address} includes hidden rows or columns. Pasting will replace cells in those positions too.</p>}
    <div className="dialog-actions">
      <button type="button" onClick={()=>finish(false)}>Cancel</button>
      <button type="button" onClick={()=>finish(true)}>{cut?'Cut':'Paste'}</button>
    </div>
  </dialog>;
}
