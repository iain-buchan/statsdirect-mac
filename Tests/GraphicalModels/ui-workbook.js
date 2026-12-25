// Every link has been looked for: in the open workbook of its name, or in the one in front.
const settledLinks=()=>linked().length>0&&linked().every(n=>dag.place(n.id));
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
 await until(allFound,'the second workbook’s columns');
 check(linked().length===5,'automatically changes to the second workbook');
 focus('practice');change('label','Work in progress');
 check(data().nodes[2].label==='Work in progress','edit belongs to second workbook');
 return passed;
}
if(route==='keep-unsaved'||route==='after-other-save'){
 const expected=route==='keep-unsaved'?'windows-origin.xlsx':'different-workbook.xlsx';
 await until(()=>!by('refresh').disabled&&by('book').selectedOptions[0]?.textContent.includes(expected),'changed workbook catalog');
 check(data().nodes[2].label==='Work in progress'&&data().nodes[2].link.workbook==='mac-origin.xlsx','another workbook cannot overwrite or adopt edits');
 await until(allFound,'the columns behind the workbook in front');
 check(linked().every(n=>n.link.workbook==='mac-origin.xlsx')&&by('relink').hidden,'the links are found in their own workbook, behind the one in front');
 return passed;
}
{
 await until(()=>!by('refresh').disabled&&by('diagrams').value&&data().nodes.length>=5,'automatic diagram restoration');
 const name=route.replace(/^saved-/,'');
 const d=data(),links=d.nodes.filter(n=>n.link);
 await until(settledLinks,'where the columns are');
 const ok=links.filter(n=>found(n.id));
 // By the hidden names in the workbook, which follow a column through a new heading.
 const expected=({repair:3,broken:3,unsafe:0,external:2,'excel-deleted':4})[name]??5;
 check(links.length===5&&ok.length===expected,'automatically finds '+expected+' of the five columns');
 check(ok.every(n=>n.link.workbook===(route==='repair'?'Coaching study.xlsx':route+'.xlsx')),'the columns are found in the newly opened workbook');
 check(by('diagrams').value.length===32&&dag.stored(),'editor is bound to the saved model');
 // Windows 5.4.17: the workbook's diagrams are shown, and never written.
 const book=route==='repair'?'Coaching study.xlsx':route+'.xlsx';
 check(!by('saveBook')&&!by('modelList').hidden&&!by('modelNote').hidden&&assertText('modelNote','Changes are not written to the workbook: Save diagram keeps one as a file.'),
   'the diagrams in the workbook are listed with the note that changes are not written to it, and there is no Save in workbook');
 check(by('subtitle').textContent==='From the workbook · '+book&&dag.kept().workbook===book&&!dag.kept().file&&!dag.kept().changed,
   'the diagram is from the workbook, with no file of its own and nothing unsaved');
 if(['windows-origin','windows-return','mac-origin'].includes(name)){
   check(ok.every((n,i)=>n.link.sheet==='Study'&&n.link.row===1&&n.link.column==='ABCDE'[i]),'ordered Study links A1 to E1');
   check(d.adjust.length===1&&d.adjust[0]===d.nodes[0].id&&assertText('verdict','sufficient'),'the single Prior score adjustment still suffices');
   check(d.nodes[2].link.heading==='Practice','retains the C1 heading');
   if(name==='windows-origin') {
     const saved=route.startsWith('saved-'), c=d.nodes[2];
     check(c.id==='C'&&c.label==='Practice – Mac'&&c.x===6&&c.y===-6,
       saved?'the workbook’s own save kept the stored label and position: the edit made in the editor was not written':'preserves the saved label and position');
     if(!saved){
       focus('C');change('label','Practice – Mac workbook');key('C','ArrowRight');key('C','ArrowDown');
       c.label='Practice – Mac workbook';c.x+=6;c.y+=6;
       check(dag.encode() && JSON.stringify(data())===JSON.stringify(d)&&links.every(n=>found(n.id)),'editing only label and coordinates preserves graph and links');
       check(by('subtitle').textContent==='Unsaved changes · windows-origin.xlsx'&&dag.kept().changed,'the edit is unsaved, and the diagram is still the workbook’s');
     }
   }else{
     check(d.nodes.find(n=>n.id==='motivation').hidden&&d.nodes[0].label==='Résultat initial'&&d.title==='Coaching – progrès','unmeasured Motivation, accents and title retained');
     check(d.nodes[2].label===(name==='windows-return'?'Practice – Windows workbook':'Practice'),'expected practice label');
     focus('practice');change('label','Temporary');click('undo');
     check(JSON.stringify(data())===JSON.stringify(d)&&links.every(n=>found(n.id)),'edit and Undo keep all links');
     click('total');
   }
 }
}
{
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
         check(!n.hidden&&link?.heading==='Practice'&&link.column==='C'&&link.workbook==='Missing column · '+route+'.xlsx'&&dag.place(n.id)==='changed'&&
           by('relink').hidden&&assertText('review','The linked column of '+labels[i]+' (')&&!assertText('review','Missing column'),
           title+' does not take the replacement D1 for the deleted Practice column by itself: its variable is named as not found');
         continue;
       }
       check(!n.hidden&&found(n.id)&&link?.workbook===route+'.xlsx'&&link.sheet===sheet&&
         link.column===letters[i]&&link.row===1&&link.heading===heading,title+' attaches '+n.id+' to '+sheet+'!'+letters[i]+'1 ('+heading+')');
     }
     check(model.exposure===keys[1]&&model.outcome===keys[3]&&model.adjust.length===1&&model.adjust[0]===keys[0]&&
       !by('proposal').hidden&&assertText('verdict','adjustment is sufficient'),title+' retains the sufficient Prior score adjustment for Coaching to Exam score');
   };
   verify(0,false);
   const first=dag.encode();
   chooseDiagram(1);
   await until(()=>data().title==='Coaching – progrès'&&settledLinks(),'second Excel diagram');
   verify(1,false);
   chooseDiagram(0);
   await until(()=>dag.encode()===first&&settledLinks(),'original Excel diagram');
   verify(0,false);
   if(deleted){
     await read('F');
     check(by('headings').querySelector('[data-column="D"] span')?.textContent==='Practice'&&dag.place('C')==='changed',
       'reading the headings links nothing by itself');
     const before=dag.encode();
     focus('C');change('column','D');click('link');await confirm('yes');
     await until(()=>allFound()&&by('bookLinks').hidden,'the explicit repair of the deleted column');
     check(data().nodes.find(n=>n.id==='C').link.column==='D','the user links the variable to the replacement column');
     click('undo');
     await until(()=>dag.place('C')==='changed','Undo of the repair');
     check(dag.encode()===before,'Undo takes the repair back');
   }
   if(!saved){
     focus('C');change('label',editedLabel);click('total');
     practice.label=editedLabel;
     check(JSON.stringify(data())===JSON.stringify(d)&&d.nodes.every(n=>found(n.id)===!(deleted&&n.id==='C')),
       'editing C changes only its display label, in the editor: the workbook keeps the stored diagram');
   }
 }
 if(name==='moved')check(d.nodes.slice(0,5).every((n,i)=>n.link.sheet==="Study's follow-up"&&n.link.column==='BCDEF'[i]&&n.link.row===4),'name targets override stale positions after moving the range and renaming the sheet');
 if(name==='letters')check(practice.link.row===0&&practice.link.column==='C'&&practice.link.heading==='','row zero stays letters only');
 if(name==='renamed')check(practice.label==='Practice'&&practice.link.heading==='Practice'&&found('practice')&&by('bookLinks').hidden,
   'a changed cell never replaces the label or the heading snapshot, and the link stays with its column');
 if(['broken','external','unsafe'].includes(name)){
   const links=d.nodes.filter(n=>n.link),gone=links.filter(n=>!found(n.id));
   const unfound=()=>gone.every(n=>dag.place(n.id)==='changed')&&by('relink').hidden&&!by('bookLinks').hidden&&
     assertText('review',gone.length===1?'The linked column of ':'These linked columns were not found: ');
   check(unfound()&&practice.link.workbook==='Missing column · '+route+'.xlsx','a link whose name in the workbook is missing or unsafe is not made again by itself: its variable is named as not found');
   await read();
   check(unfound(),'reading the headings links nothing by itself');
   const before=dag.encode();
   for(const n of gone){
     focus(n.id);change('column','ABCDE'[links.findIndex(l=>l.id===n.id)]);click('link');await confirm('yes');
     await until(()=>found(n.id),'the link of '+n.id);
   }
   check(allFound()&&by('bookLinks').hidden&&linked().every((n,i)=>n.link.workbook===route+'.xlsx'&&n.link.column==='ABCDE'[i])&&data().adjust[0]===d.adjust[0],
     'the user links each of these variables to its column again');
   for(const n of gone)click('undo');
   await until(()=>dag.place('practice')==='changed','Undo of the links');
   check(dag.encode()===before,'Undo takes the links back');
 }
 if(name==='multiple') {
   check(by('diagrams').options.length===2,'both models available');
   if(route===name){
     check(d.title==='Second model'&&practice.label==='Second practice'&&!d.adjust.length,'second model is active');
     chooseDiagram(0);
     await until(()=>data().title==='Coaching – progrès'&&settledLinks(),'first diagram');
     check(data().adjust[0]==='prior'&&found('practice'),'other diagram has its own links and adjustment');
     focus('practice');change('label','Time practising');
     check(by('subtitle').textContent==='Unsaved changes · multiple.xlsx'&&by('diagrams').selectedIndex===0,'an edit to one of the workbook’s diagrams is unsaved, and is not written to the workbook');
   } else {
     check(d.title==='Second model'&&practice.label==='Second practice'&&!d.adjust.length,'the workbook’s own save keeps the active diagram as it was');
     chooseDiagram(0);
     await until(()=>data().title==='Coaching – progrès'&&settledLinks(),'first diagram');
     check(data().nodes[2].label!=='Time practising'&&data().adjust[0]==='prior'&&found('practice'),'the diagram that was edited in the editor is as the workbook stored it');
   }
 }
}
if(route==='trial'){
 const selector=by('diagrams');
 const good=()=>data().nodes.filter(n=>n.link).length===5&&data().nodes.filter(n=>n.link)
   .every((n,i)=>found(n.id)&&n.link.column==='ABCDE'[i]&&n.link.sheet==='Study'&&n.link.row===1&&n.link.workbook==='trial.xlsx');
 check(selector.options.length===2&&data().title==='Coaching and exam scores'&&data().adjust[0]==='A'&&good(),'Windows active model with five attachments');
 const first=dag.encode();
 chooseDiagram(1);
 await until(()=>data().title==='Coaching – progrès'&&settledLinks(),'second study model');
 check(data().nodes.length===6&&data().nodes.find(n=>n.id==='motivation')?.hidden&&data().adjust[0]==='prior'&&good(),'second model retains its five links and unmeasured Motivation');
 check(assertText('verdict','sufficient'),'the adjustment in the second model is sufficient');
 chooseDiagram(0);
 await until(()=>dag.encode()===first&&settledLinks(),'switch back');
 check(good()&&assertText('verdict','sufficient'),'switch back preserves all five links and the original sufficient adjustment');
 // Only a diagram that came from a workbook, or a new one that nothing was done to, gives way to a workbook's diagram.
 dag.openText(first);
 check(by('subtitle').textContent==='Not saved as a file'&&!dag.stored()&&!dag.kept().changed,'the same diagram opened as text is no workbook’s and no file’s');
 await dag.openWorkbook(by('book').value);
 check(dag.encode()===first&&by('subtitle').textContent==='Not saved as a file'&&assertText('notice','The diagram on screen has been kept.'),
   'a diagram that is not from a workbook stays on screen when a workbook that holds diagrams comes forward');
 chooseDiagram(1);
 await until(()=>dag.encode()===first&&dag.stored()&&good(),'the workbook’s diagram by choice');
 check(by('subtitle').textContent==='From the workbook · trial.xlsx','choosing it under Diagrams in this workbook opens the workbook’s diagram');
}
