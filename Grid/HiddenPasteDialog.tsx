import React,{useLayoutEffect,useRef} from 'react';

export function HiddenPasteDialog({address,finish}:{address:string;finish:(approved:boolean)=>void}) {
  const dialog=useRef<HTMLDialogElement>(null);
  useLayoutEffect(()=>{
    const element=dialog.current!;
    element.showModal();
    element.querySelector('button')?.focus();
    return ()=>element.close();
  },[]);
  return <dialog ref={dialog} className="worksheet-dialog" aria-labelledby="hidden-paste-title" aria-describedby="hidden-paste-impact"
    onCancel={event=>{event.preventDefault();finish(false);}}>
    <h2 id="hidden-paste-title">Paste into hidden cells?</h2>
    <p id="hidden-paste-impact">The destination {address} includes hidden rows or columns. Pasting will replace cells in those positions too.</p>
    <div className="dialog-actions">
      <button type="button" onClick={()=>finish(false)}>Cancel</button>
      <button type="button" onClick={()=>finish(true)}>Paste</button>
    </div>
  </dialog>;
}
