// Two stored diagrams in trial.xlsx. Each choice dispatches a single change. The workbook's diagrams are shown, and never
// written (Windows 5.4.17): an unsaved edit is asked about once, with Cancel and Discard.
const selector=by('diagrams'),panel=by('dialog');
const titles=['Coaching and exam scores','Coaching – progrès'];
const workbook='trial.xlsx';
const original='Practice – Mac workbook';
const ready=()=>!selector.disabled&&!by('refresh').disabled&&selector.options.length===2;
const shows=index=>ready()&&selector.selectedIndex===index&&by('title').value===titles[index]&&
 data().title===titles[index]&&!panel.open&&links();
const links=()=>data().nodes.filter(n=>n.link).length===5&&data().nodes.slice(0,5).every((n,i)=>
 found(n.id)&&n.link.workbook===workbook&&n.link.sheet==='Study'&&n.link.row===1&&n.link.column==='ABCDE'[i]);
function verify(index,label,description){
 const d=data(),node=d.nodes[2];
 const parts={ready:ready(),chosen:selector.selectedIndex===index,title:by('title').value===titles[index]&&d.title===titles[index],'no question':!panel.open,
   links:links(),node:node.id===(index?'practice':'C')&&node.link.heading==='Practice'&&node.label===label,
   drawn:!!document.querySelector('[data-node="'+node.id+'"]')?.getAttribute('aria-label').includes(label),
   adjusted:d.adjust.length===1&&d.adjust[0]===(index?'prior':'A')&&assertText('verdict','adjustment is sufficient')};
 const wrong=Object.keys(parts).filter(k=>!parts[k]);
 check(!wrong.length,description+(wrong.length?' (not yet or not right: '+wrong.join(', ')+'; links '+d.nodes.map(n=>n.link?dag.place(n.id):'none').join(' ')+')':''));
}
async function clean(index,label,description){
 chooseDiagram(index);
 await until(()=>shows(index)||panel.open,description);
 verify(index,label,description);
}
async function prompt(index){
 chooseDiagram(index);
 await until(()=>panel.open,'unsaved diagram prompt');
 const choices=[...by('actions').children].map(b=>b.value+'='+b.textContent).join('|');
 check(by('question').textContent==='Discard unsaved changes?'&&assertText('detail','Save the diagram first if you want to keep your edits.')&&
   choices==='=Cancel|yes=Discard','an unsaved diagram asks Discard unsaved changes?, with Cancel and Discard and no Update in workbook');
}
// The links are looked up in the workbook after the diagram has opened: a moment later on a slow machine.
await until(()=>ready()&&data().nodes.length>=5&&links(),'two stored diagrams');
if(route==='switch'){
 check(!by('loadModel')&&!by('saveBook')&&!by('modelNote').hidden&&by('subtitle').textContent==='From the workbook · trial.xlsx',
   'the diagram selector needs no button of its own, and there is no Save in workbook');
 verify(0,original,'the saved first diagram opens automatically');
 const first=dag.encode();
 await clean(1,'Practice','selecting the second diagram opens it immediately');
 const second=dag.encode();
 await clean(0,original,'selecting the first diagram opens it immediately');
 await clean(1,'Practice','a repeated clean switch needs no prompt');
 await clean(0,original,'a repeated return keeps both models intact');
 // A re-selection is not a switch, even with a pending edit.
 focus('C');change('label','Unsaved practice');
 const draft=dag.encode();
 chooseDiagram(0);
 await new Promise(resolve=>setTimeout(resolve,0));
 check(shows(0)&&dag.encode()===draft&&!by('undo').disabled,'reselecting the edited diagram neither prompts nor replaces it');
 await prompt(1);
 dag.command('catalog');
 await until(()=>ready(),'refresh during Cancel');
 check(panel.open&&selector.selectedIndex===0&&dag.encode()===draft,'refresh during the prompt keeps the original selection and draft');
 await confirm('');
 await until(()=>shows(0),'Cancel restores the original selection');
 verify(0,'Unsaved practice','Cancel restores the selector and keeps the original diagram and edit on screen');
 check(dag.encode()===draft&&by('selected').value==='C'&&by('label').value==='Unsaved practice'&&!by('variableBody').hidden,
   'Cancel preserves the complete diagram and the variable inspector');
 click('undo');
 check(dag.encode()===first&&by('undo').disabled&&!by('redo').disabled,'Undo after Cancel restores the exact stored diagram');
 click('redo');
 check(dag.encode()===draft,'Redo after Cancel restores the edit');
 // A workbook can close or change while this modeless window is asking.
 const bridge=Object.getPrototypeOf(window.webkit.messageHandlers.graphicalModels);
 const send=bridge.postMessage;
 let writes=0;
 await prompt(1);
 try {
   bridge.postMessage=function(request){
     if(request.action==='catalog')return Promise.resolve([]);
     if(['save','storeModel','saveWorkbook'].includes(request.action)){writes++;return Promise.resolve(false);}
     return send.call(this,request);
   };
   dag.command('catalog');
   await until(()=>!by('refresh').disabled&&selector.disabled,'workbook becomes unavailable');
   await confirm('yes');
   await until(()=>assertText('notice','workbook or diagram changed'),'stale choice stopped');
   check(writes===0&&dag.encode()===draft&&!by('undo').disabled,'a workbook that changed during the question cannot take the choice or clear the edit');
 }finally{bridge.postMessage=send;}
 dag.command('catalog');
 await until(()=>shows(0),'restore original workbook');
 verify(0,'Unsaved practice','the original workbook refreshes without losing the draft or links');
 check(by('subtitle').textContent==='Unsaved changes · trial.xlsx','the edit is unsaved, and the diagram is still the workbook’s');
 await prompt(1);
 await confirm('yes');
 await until(()=>shows(1),'Discard opens the second diagram');
 check(dag.encode()===second&&links()&&by('undo').disabled&&by('redo').disabled,
   'Discard switches to the requested diagram without carrying over edits or undo history');
 await clean(0,original,'Discard leaves the first stored label untouched');
 check(dag.encode()===first,'Discard does not change the stored diagram');
 check(by('subtitle').textContent==='From the workbook · trial.xlsx'&&writes===0,'nothing was written, to a file or to the workbook');
}else if(route==='switch-keyboard'){
 verify(0,original,'first diagram ready for native keyboard selection');
 selector.addEventListener('change',event=>{if(event.isTrusted)selector.dataset.nativeChange='yes';},{once:true});
 selector.focus();
 check(document.activeElement===selector&&selector.options[1].textContent.startsWith('2.'),'the focused selector has a numbered second choice');
}else if(route==='switch-escape'){
 await until(()=>shows(1)&&selector.dataset.nativeChange==='yes','trusted selection from AppKit key 2');
 verify(1,'Practice','typing 2 in the selector opens the second diagram');
 focus('practice');change('label','Escape draft');
 await prompt(0);
 panel.addEventListener('cancel',event=>{if(event.isTrusted)panel.dataset.nativeCancel='yes';},{once:true});
}else if(route==='switch-restored'){
 await until(()=>shows(1)&&panel.dataset.nativeCancel==='yes','trusted Escape cancels the switch');
 verify(1,'Escape draft','Escape restores the second selection and retains the edit');
 click('undo');
 verify(1,'Practice','Undo remains available after Escape');
 await clean(0,original,'Undo back to the stored state removes the prompt');
}
