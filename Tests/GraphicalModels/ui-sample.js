const native=Object.getPrototypeOf(window.webkit.messageHandlers.graphicalModels), saved=native.postMessage;
let resume;
try {
 native.postMessage=function(req) {
  const result=saved.call(this,req);
  if(req.action==='sample')return result.then(id=>new Promise(resolve=>{resume=()=>resolve(id);}));
  return result;
 };
 click('example');await confirm('sample');await confirm('discard');
 await until(()=>resume,'delay example workbook');
 change('title','New edit while loading');
 const retained=dag.encode();
 resume();
 await until(()=>assertText('notice','edits have been kept'),'preserve concurrent edit');
 check(dag.encode()===retained,'A late example cannot replace an edit made while its workbook loads');
 click('undo');
 check(data().title==='Coaching – progrès','Previous graph history remains available after the interrupted example');
} finally {native.postMessage=saved;}
click('example');await confirm('sample');await confirm('discard');
await until(()=>data().title==='Coaching study'&&data().nodes.every(n=>dag.reviewed(n.id)),'linked sample');
check(data().nodes.length===5&&data().nodes[2].link.heading==='Practice'&&data().nodes[0].link.sheet==='Study','Linked sample uses its own clean workbook even with another open file of the same name');
const current=by('book').value;
const other=[...by('book').options].find(o=>o.value!==current);
check(!!other,'Multiple same-name workbooks available to the modeless editor');
change('book',other.value);
await until(()=>!by('refresh').disabled&&by('book').value===other.value,'select other workbook');
check(data().nodes.every(n=>!dag.reviewed(n.id))&&!by('headings').querySelector('button'),'Workbook switch invalidates all confirmations and removes stale headings');
change('book',current);
await until(()=>!by('refresh').disabled&&by('book').value===current,'switch back to example');
check(data().nodes.every(n=>!dag.reviewed(n.id)),'Switching back to the exact document still requires confirmation');
await read('E');click('review');await confirm('yes');
await until(()=>data().nodes.every(n=>dag.reviewed(n.id)),'review sample again');
click('total');click('fit');await new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r)));
