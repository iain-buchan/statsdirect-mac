// Two stored diagrams in trial.xlsx. Each choice dispatches a single change.
const selector=by('diagrams'),panel=by('dialog');
const titles=['Coaching and exam scores','Coaching – progrès'];
const workbook=route==='saved-switch'?'saved-switch.xlsx':'trial.xlsx';
const original='Practice – Mac workbook',updated='Practice revised';
const ready=()=>!selector.disabled&&!by('refresh').disabled&&selector.options.length===2;
const shows=index=>ready()&&selector.selectedIndex===index&&by('title').value===titles[index]&&
 data().title===titles[index]&&!panel.open;
const links=()=>data().nodes.filter(n=>n.link).length===5&&data().nodes.slice(0,5).every((n,i)=>
 dag.reviewed(n.id)&&n.link.workbook===workbook&&n.link.sheet==='Study'&&n.link.row===1&&n.link.column==='ABCDE'[i]);
function verify(index,label,description){
 const d=data(),node=d.nodes[2];
 check(shows(index)&&links()&&node.id===(index?'practice':'C')&&node.link.heading==='Practice'&&
   node.label===label&&document.querySelector('[data-node="'+node.id+'"]')?.getAttribute('aria-label').includes(label)&&
   d.adjust.length===1&&d.adjust[0]===(index?'prior':'A')&&assertText('verdict','adjustment is sufficient'),description);
}
async function clean(index,label,description){
 chooseDiagram(index);
 await until(()=>shows(index)||panel.open,description);
 verify(index,label,description);
}
async function prompt(index){
 chooseDiagram(index);
 await until(()=>panel.open,'unsaved diagram prompt');
 const choices=Object.fromEntries([...by('actions').children].map(b=>[b.value,b.textContent]));
 check(choices['']==='Cancel'&&choices.discard==='Discard'&&choices.save==='Update in workbook',
   'unsaved diagram offers Cancel, Discard and Update in workbook');
}
await until(()=>ready()&&data().nodes.length>=5,'two stored diagrams');
if(route==='switch'){
 check(!by('loadModel')&&![...document.querySelectorAll('button')].some(b=>b.textContent.trim()==='Open diagram'),
   'the diagram selector needs no Open diagram button');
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
     if(['save','storeModel'].includes(request.action)){writes++;return Promise.resolve(false);}
     return send.call(this,request);
   };
   dag.command('catalog');
   await until(()=>!by('refresh').disabled&&selector.disabled,'workbook becomes unavailable');
   await confirm('save');
   await until(()=>assertText('notice','workbook or diagram changed'),'stale update stopped');
   check(writes===0&&dag.encode()===draft&&!by('undo').disabled,'a changed workbook cannot redirect the update or clear the edit');
 }finally{bridge.postMessage=send;}
 dag.command('catalog');
 await until(()=>shows(0),'restore original workbook');
 verify(0,'Unsaved practice','the original workbook refreshes without losing the draft or links');
 await prompt(1);
 await confirm('discard');
 await until(()=>shows(1),'Discard opens the second diagram');
 check(dag.encode()===second&&links()&&by('undo').disabled&&by('redo').disabled,
   'Discard switches to the requested diagram without carrying over edits or undo history');
 await clean(0,original,'Discard leaves the first stored label untouched');
 check(dag.encode()===first,'Discard does not change the stored diagram');
 // Keep snapshots in this test page for exact comparisons across the native
 // refused-write and accepted-write phases, without modifying the library.
 window.switchExpected={first,second};
}else if(route==='switch-failed'){
 focus('C');change('label',updated);
 const draft=dag.encode();
 await prompt(1);
 await confirm('save');
 await until(()=>by('notice').classList.contains('warn')&&shows(0),'busy workbook refuses the update');
 verify(0,updated,'a refused Update leaves the edited diagram selected');
 check(dag.encode()===draft&&!by('undo').disabled&&by('label').value===updated,
   'a refused Update retains the working copy and Undo');
}else if(route==='switch-update'){
 await prompt(1);
 const bridge=Object.getPrototypeOf(window.webkit.messageHandlers.graphicalModels);
 const send=bridge.postMessage;
 let finish;
 try {
   bridge.postMessage=function(request){
     const result=send.call(this,request);
     return request.action==='storeModel'?result.then(reply=>new Promise(resolve=>{finish=()=>resolve(reply);})):result;
   };
   await confirm('save');
   await until(()=>finish,'hold native Update reply');
   by('label').focus();
   check(document.activeElement!==by('label')&&selector.disabled&&selector.selectedIndex===0,
     'typing cannot reach a variable while the outgoing diagram is being updated');
   dag.command('undo');
   change('diagrams',selector.options[1].value);
   check(selector.selectedIndex===0&&data().nodes[2].label===updated&&!panel.open,'a repeated selection and Undo cannot race the update');
 }finally{bridge.postMessage=send;finish?.();}
 await until(()=>shows(1),'Update saves the original then opens the selection');
 check(!document.body.inert,'the editor is available again after switching');
 verify(1,'Practice','Update in workbook opens the requested second diagram');
 check(dag.encode()===window.switchExpected.second,'Update leaves the target diagram byte-for-byte intact');
}else if(route==='switch-dirty'){
 await clean(0,updated,'a dirty workbook allows switching away from a clean diagram');
 const expected=JSON.parse(window.switchExpected.first);
 expected.nodes[2].label=updated;
 check(JSON.stringify(data())===JSON.stringify(expected),'only the first diagram’s edited label changed');
 await clean(1,'Practice','returning to the second diagram in a dirty workbook needs no prompt');
 check(dag.encode()===window.switchExpected.second,'the second diagram is unchanged before workbook Save');
 delete window.switchExpected;
}else if(route==='saved-switch'){
 verify(1,'Practice','reopening restores the second diagram as active with all five links');
 check(data().nodes.find(n=>n.id==='motivation')?.hidden,'the second diagram retains unmeasured Motivation');
 await clean(0,updated,'reopening preserves the first diagram’s update and its links');
 await clean(1,'Practice','both diagrams remain selectable after saving and reopening');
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
