// A workbook was opened just before, and the editor takes it in a moment later on a slow machine. If that happens while "Discard
// unsaved changes?" is open, the editor stops and says so, as it should: the first click waits until the workbook is listed.
await until(()=>!by('refresh').disabled&&!by('read').disabled&&by('book').selectedOptions[0]?.textContent.includes('Coaching study'),'the workbook that was opened just before');
const native=Object.getPrototypeOf(window.webkit.messageHandlers.graphicalModels), saved=native.postMessage;
let resume;
try {
 native.postMessage=function(req) {
  const result=saved.call(this,req);
  if(req.action==='sample')return result.then(id=>new Promise(resolve=>{resume=()=>resolve(id);}));
  return result;
 };
 click('example');await confirm('sample');await confirm('yes');
 await until(()=>resume,'delay example workbook');
 change('title','New edit while loading');
 const retained=dag.encode();
 resume();
 await until(()=>assertText('notice','edits have been kept'),'preserve concurrent edit');
 check(dag.encode()===retained,'A late example cannot replace an edit made while its workbook loads');
 click('undo');
 check(data().title==='Coaching – progrès','Previous graph history remains available after the interrupted example');
} finally {native.postMessage=saved;}
click('example');await confirm('sample');await confirm('yes');
await until(()=>data().title==='Coaching study'&&allFound(),'linked sample');
check(data().nodes.length===5&&data().nodes[2].link.heading==='Practice'&&data().nodes[0].link.sheet==='Study','Linked sample uses its own clean workbook even with another open file of the same name');
const current=by('book').value;
const other=[...by('book').options].find(o=>o.value!==current);
check(!!other,'Multiple same-name workbooks available to the modeless editor');
change('book',other.value);
await until(()=>!by('refresh').disabled&&by('book').value===other.value,'select other workbook');
check(allFound()&&!by('headings').querySelector('button'),'Choosing another workbook removes the headings of the last one, and the links are still found in theirs');
change('book',current);
await until(()=>!by('refresh').disabled&&by('book').value===current,'switch back to example');
check(allFound(),'and after switching back');
await read('E');
click('total');click('fit');await new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r)));
