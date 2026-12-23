if(route==='refresh-race'){
 // The tab coming to the front asks for the workbook list again. On a hosted run of 23 December 2026 that refresh replaced
 // the read that was about to show a workbook's diagram, and the diagram never appeared. Here both start in one turn.
 const french=()=>data().title==='Coaching – progrès', settled=()=>!by('refresh').disabled&&!by('diagrams').disabled;
 const idOf=name=>[...by('book').options].find(o=>o.textContent.includes(name))?.value;
 await until(()=>french()&&settled()&&by('diagrams').options.length===1,'the second workbook’s diagram');
 const first=idOf('trial.xlsx'),second=idOf('mac-origin.xlsx');
 check(first&&second&&first!==second,'both workbooks are listed beside the diagram');
 const opened=dag.openWorkbook(first);dag.command('catalog');await opened;
 await until(()=>!french()&&settled()&&by('diagrams').options.length===2&&data().nodes.length>=5,
   'the first workbook’s diagram after a list refresh raced its opening');
 check(true,'a workbook list refresh that starts while a diagram is opening does not leave the old diagram in place');
 await dag.openWorkbook(second);
 await until(()=>french()&&settled()&&by('diagrams').options.length===1,'the second workbook’s diagram again');
 return passed;
}
if(route==='switch-to-new'){
 await until(()=>data().title==='Coaching – progrès'&&by('diagrams').options.length===1&&data().nodes[0].link.workbook==='mac-origin.xlsx','new workbook appears in existing editor');
 check(data().nodes.slice(0,5).every(n=>dag.reviewed(n.id)),'automatically changes to the second workbook');
 focus('practice');change('label','Work in progress');
 check(data().nodes[2].label==='Work in progress','edit belongs to second workbook');
 return passed;
}
if(route==='keep-unsaved'||route==='after-other-save'){
 const expected=route==='keep-unsaved'?'windows-origin.xlsx':'different-workbook.xlsx';
 await until(()=>!by('refresh').disabled&&by('book').selectedOptions[0]?.textContent.includes(expected),'changed workbook catalog');
 check(data().nodes[2].label==='Work in progress'&&data().nodes[2].link.workbook==='mac-origin.xlsx','another workbook cannot overwrite or adopt edits');
 check(data().nodes.every(n=>!dag.reviewed(n.id)),'reviewed links stay scoped to their own workbook');
 return passed;
}
if(route==='create') {
 await until(()=>!by('refresh').disabled,'empty worksheet list');
 click('example');await confirm('sample');
 await until(()=>data().nodes.length===5&&data().nodes.every(n=>dag.reviewed(n.id)),'linked example');
 check(!by('saveBook').disabled&&!by('report').disabled,'supports a new example');
 await dag.keep();
 await until(()=>by('diagrams').options.length===1&&by('diagrams').value&&dag.stored(),'embedded model');
 check(data().nodes.every(n=>dag.reviewed(n.id)),'all five example columns are attached');
} else {
 await until(()=>!by('refresh').disabled&&by('diagrams').value&&data().nodes.length>=5,'automatic diagram restoration');
 const name=route.replace(/^saved-/,'');
 const d=data(),links=d.nodes.filter(n=>n.link);
 const ok=links.filter(n=>dag.reviewed(n.id));
 const expected=route==='saved-repair'?4:({repair:3,broken:3,unsafe:0,external:2,'excel-deleted':4})[name]??5;
 check(links.length===5&&ok.length===expected,'automatically restores '+expected+' named links');
 check(ok.every(n=>n.link.workbook===(route==='repair'?'Coaching study.xlsx':route+'.xlsx')),'confirmed links refer to the newly opened workbook');
 check(by('diagrams').value.length===32&&dag.stored(),'editor is bound to the saved model');
 if(['windows-origin','windows-return','mac-origin'].includes(name)){
   check(ok.every((n,i)=>n.link.sheet==='Study'&&n.link.row===1&&n.link.column==='ABCDE'[i]),'ordered Study links A1 to E1');
   check(d.adjust.length===1&&d.adjust[0]===d.nodes[0].id&&assertText('verdict','sufficient'),'the single Prior score adjustment still suffices');
   check(d.nodes[2].link.heading==='Practice','retains the C1 heading');
   if(name==='windows-origin') {
     const saved=route.startsWith('saved-'), c=d.nodes[2];
     check(c.id==='C'&&c.label===(saved?'Practice – Mac workbook':'Practice – Mac')&&c.x===(saved?12:6)&&c.y===(saved?0:-6),'preserves the saved label and position');
     if(!saved){
       focus('C');change('label','Practice – Mac workbook');key('C','ArrowRight');key('C','ArrowDown');
       c.label='Practice – Mac workbook';c.x+=6;c.y+=6;
       check(dag.encode() && JSON.stringify(data())===JSON.stringify(d)&&links.every(n=>dag.reviewed(n.id)),'editing only label and coordinates preserves graph and links');
     }
   }else{
     check(d.nodes.find(n=>n.id==='motivation').hidden&&d.nodes[0].label==='Résultat initial'&&d.title==='Coaching – progrès','unmeasured Motivation, accents and title retained');
     check(d.nodes[2].label===(name==='windows-return'?'Practice – Windows workbook':'Practice'),'expected practice label');
     focus('practice');change('label','Temporary');click('undo');
     check(JSON.stringify(data())===JSON.stringify(d)&&links.every(n=>dag.reviewed(n.id)),'edit and Undo keep all named links');
     click('total');
   }
 }
}
if(route!=='create'){
 const name=route.replace(/^saved-/,''), d=data(), practice=d.nodes[2];
 const sheet={'excel-cell':'Study','excel-mac':'Study amended','excel-win':'Study revised',
   'excel-heading':'Study revised','excel-deleted':'Study amended'}[name];
 if(sheet){
   const letters=name==='excel-cell'?'ABCDE':'ABDEF';
   const headings=['Prior score','Coaching','Practice','Exam score','Survey reply'];
   const selector=by('diagrams'),saved=route.startsWith('saved-');
   const deleted=name==='excel-deleted';
   const originalLabel=name==='excel-heading'?'Practice after Excel':'Practice – Mac workbook';
   const editedLabel=name==='excel-heading'?'Practice refined':'Practice after Excel';
   const verify=(index,edited)=>{
     const model=data(),second=index===1;
     const title=second?'Coaching – progrès':'Coaching and exam scores';
     const keys=second?['prior','coaching','practice','exam','survey','motivation']:['A','B','C','D','E'];
     const labels=second?['Résultat initial','Coaching','Practice','Exam score','Survey reply','Motivation']:
       ['Prior score – baseline','Coaching',edited?editedLabel:originalLabel,'Exam score','Survey reply'];
     check(selector.options.length===2&&selector.selectedIndex===index&&model.title===title,title+' selected from two diagrams');
     check(model.nodes.length===keys.length&&model.nodes.every((n,i)=>n.id===keys[i]&&n.label===labels[i]),title+' preserves variable IDs and display labels');
     if(second){
       const motivation=model.nodes[5];
       check(motivation.hidden&&motivation.link===null&&model.edges.some(([a,b])=>a==='motivation'&&b==='prior'),title+' retains unmeasured Motivation and its arrow');
     }
     for(const [i,heading] of headings.entries()){
       const n=model.nodes[i],link=n.link;
       if(deleted&&i===2){
         check(!n.hidden&&link?.heading==='Practice'&&!dag.reviewed(n.id)&&assertText('notice','Review unconfirmed links'),
           title+' keeps the deleted Practice link unresolved despite a replacement D1 with identical text');
         continue;
       }
       check(!n.hidden&&dag.reviewed(n.id)&&link?.workbook===route+'.xlsx'&&link.sheet===sheet&&
         link.column===letters[i]&&link.row===1&&link.heading===heading,title+' attaches '+n.id+' to '+sheet+'!'+letters[i]+'1 ('+heading+')');
     }
     check(model.exposure===keys[1]&&model.outcome===keys[3]&&model.adjust.length===1&&model.adjust[0]===keys[0]&&
       !by('proposal').hidden&&assertText('verdict','adjustment is sufficient'),title+' retains the sufficient Prior score adjustment for Coaching to Exam score');
   };
   verify(0,saved);
   const first=dag.encode();
   chooseDiagram(1);
   await until(()=>data().title==='Coaching – progrès','second Excel diagram');
   verify(1,false);
   chooseDiagram(0);
   await until(()=>dag.encode()===first,'original Excel diagram');
   verify(0,saved);
   if(deleted){
     await read('F');
     check(by('headings').querySelector('[data-column="D"] span')?.textContent==='Practice'&&by('review').hidden&&!dag.reviewed('C'),
       'even an explicit read of the identical D1 heading does not restore the deleted link');
   }
   if(!saved){
     focus('C');change('label',editedLabel);click('total');
     practice.label=editedLabel;
     check(JSON.stringify(data())===JSON.stringify(d)&&d.nodes.every(n=>dag.reviewed(n.id)===!(deleted&&n.id==='C')),
       'editing C changes only its display label before ordinary workbook Save');
   }
 }
 if(name==='moved')check(d.nodes.slice(0,5).every((n,i)=>n.link.sheet==="Study's follow-up"&&n.link.column==='BCDEF'[i]&&n.link.row===4),'name targets override stale positions after moving the range and renaming the sheet');
 if(name==='letters')check(practice.link.row===0&&practice.link.column==='C'&&practice.link.heading==='','row zero stays letters only');
 if(name==='renamed')check(practice.label==='Practice'&&practice.link.heading==='Practice'&&dag.reviewed('practice'),'a changed cell never replaces the label or the heading snapshot');
 if(['broken','external','unsafe'].includes(name)){
   check(!dag.reviewed('practice')&&assertText('notice','Review unconfirmed links'),'no fallback to an old coordinate');
   await read();
   check(by('review').hidden&&!dag.reviewed('practice'),'a matching heading does not revive a missing or unsafe anchor');
 }
 if(name==='multiple') {
   check(by('diagrams').options.length===2,'both models available');
   if(route===name){
     check(d.title==='Second model'&&practice.label==='Second practice'&&!d.adjust.length,'second model is active');
     chooseDiagram(0);
     await until(()=>data().title==='Coaching – progrès','first diagram');
     check(data().adjust[0]==='prior'&&dag.reviewed('practice'),'other diagram has its own links and adjustment');
     focus('practice');change('label','Time practising');
     await dag.keep();
     await until(()=>!by('saveBook').disabled&&assertText('notice','Diagram kept'),'updated first model');
   } else {
     check(d.title==='Coaching – progrès'&&practice.label==='Time practising'&&d.adjust[0]==='prior','active diagram and edit survive the save');
     chooseDiagram(1);
     await until(()=>data().title==='Second model','second diagram');
     check(data().nodes[2].label==='Second practice'&&!data().adjust.length&&dag.reviewed('practice'),'the other model is intact');
   }
 }
 if(name==='create'){
   check(d.title==='Coaching study'&&d.nodes.length===5&&d.nodes[2].link.heading==='Practice','new example survives restart');
   const selector=by('diagrams'),id=selector.value,before=dag.encode();
   click('new');
   await until(()=>!data().nodes.length,'new detached diagram');
   check(!selector.disabled&&!selector.value&&selector.selectedOptions[0]?.disabled&&selector.options.length===2,
     'a detached diagram leaves the sole stored diagram selectable');
   chooseDiagram([...selector.options].findIndex(o=>o.value===id));
   await until(()=>dag.encode()===before,'sole stored diagram by selection');
   check(selector.value===id&&data().nodes.every(n=>dag.reviewed(n.id))&&!by('dialog').open,
     'choosing the sole stored diagram restores it and its links without a prompt');
   click('new');
   await until(()=>!selector.value,'start another detached diagram');
   change('title','New unsaved title');
   const bridge=Object.getPrototypeOf(window.webkit.messageHandlers.graphicalModels),send=bridge.postMessage;
   let saves=0;
   try {
     bridge.postMessage=function(request){
       if(request.action==='save'){saves++;return Promise.resolve(false);}
       return send.call(this,request);
     };
     chooseDiagram(1);
     await until(()=>by('dialog').open,'detached edit prompt');
     check(assertText('actions','Save JSON…')&&!assertText('actions','Update in workbook'),
       'a new diagram with only a title edit is never attached to a stored diagram');
     await confirm('save');
     await until(()=>saves===1&&!by('dialog').open,'simulated cancelled JSON panel');
     await new Promise(resolve=>setTimeout(resolve,0));
     check(!selector.value&&data().title==='New unsaved title'&&!by('undo').disabled,
       'cancelling the JSON save leaves the detached draft selected and editable');
   }finally{bridge.postMessage=send;}
   click('undo');chooseDiagram(1);
   await until(()=>dag.encode()===before,'open after undoing detached edit');
   check(!by('dialog').open&&selector.value===id,'the detached edit cannot change the saved diagram');
 }
}
if(route==='trial'){
 const selector=by('diagrams');
 const good=()=>data().nodes.filter(n=>n.link).length===5&&data().nodes.filter(n=>n.link)
   .every((n,i)=>dag.reviewed(n.id)&&n.link.column==='ABCDE'[i]&&n.link.sheet==='Study'&&n.link.row===1&&n.link.workbook==='trial.xlsx');
 check(selector.options.length===2&&data().title==='Coaching and exam scores'&&data().adjust[0]==='A'&&good(),'Windows active model with five attachments');
 const first=dag.encode();
 chooseDiagram(1);
 await until(()=>data().title==='Coaching – progrès','second study model');
 check(data().nodes.length===6&&data().nodes.find(n=>n.id==='motivation')?.hidden&&data().adjust[0]==='prior'&&good(),'second model retains its five links and unmeasured Motivation');
 check(assertText('verdict','sufficient'),'the adjustment in the second model is sufficient');
 chooseDiagram(0);
 await until(()=>dag.encode()===first,'switch back');
 check(good()&&assertText('verdict','sufficient'),'switch back preserves all five links and the original sufficient adjustment');
}

if(route==='repair'){
 const before=dag.encode();
 await read();
 focus('exam');change('column','D');click('link');await confirm('yes');
 await until(()=>dag.reviewed('exam'),'repaired D1');
 check(before===dag.encode()&&!dag.reviewed('practice'),'explicitly repairing one missing name leaves the graph and other missing link alone');
 await selectBook('Coaching study.xlsx');
 check(dag.reviewed('exam')&&!dag.reviewed('practice'),'refresh retains that pending confirmation');
 const source=by('book').value, diagram=by('diagrams').value;
 // Simulate activation of another document of the same name. Let the real
 // bridge supply everything about the original workbook and its library.
 const host=Object.getPrototypeOf(window.webkit.messageHandlers.graphicalModels),post=host.postMessage;
 const other='other-workbook';
 try {
   host.postMessage=function(request){
     const response=post.call(this,request);
     return request.action==='catalog'?response.then(list=>[
       ...list.map(b=>({...b,active:false})),{...list.find(b=>b.id===source),active:true,id:other}
     ]):response;
   };
   await dag.openWorkbook(other);
   check(by('book').value===source&&by('diagrams').value===diagram&&dag.reviewed('exam'),
     'another workbook opening cannot silently discard a pending link repair');
   change('book',other);
   await confirm('');
   check(by('book').value===source&&dag.reviewed('exam')&&before===dag.encode(),
     'cancelling an explicit workbook switch leaves the pending repair with its own workbook');
 }finally{ host.postMessage=post; }
 await selectBook('Coaching study.xlsx');
 check(dag.reviewed('exam')&&!dag.reviewed('practice'),'return to the original workbook preserves only the authorised repair');
}
if(route==='saved-repair'){
 check(dag.reviewed('exam')&&!dag.reviewed('practice'),'ordinary workbook save writes even a same-coordinate repair without an Update button press');
}
