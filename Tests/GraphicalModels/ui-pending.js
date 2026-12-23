focus('prior');const old=dag.encode(), label=by('label');
label.focus();label.value='Pending prior';label.dispatchEvent(new Event('input'));
dag.command('catalog');
check(by('read').disabled&&by('refresh').disabled,'Overlapping refresh and heading reads are blocked immediately');
await until(()=>!by('refresh').disabled,'update workbook catalog');
check(label.value==='Pending prior','Uncommitted display name survives an asynchronous catalog refresh');
label.blur();if(data().nodes[0].label!=='Pending prior')change('label','Pending prior');
check(data().nodes[0].label==='Pending prior','Pending display name commits normally');
click('undo');check(dag.encode()===old,'Undo restores the original label after refresh');
const channel=window.webkit.messageHandlers.graphicalModels, proto=Object.getPrototypeOf(channel);
const savedPost=proto.postMessage;
let hold,released=false;
try{
 proto.postMessage=function(req) {
   const response=savedPost.call(this,req);
   if(req.action==='headings')return response.then(actual=>new Promise(resolve=>{hold=()=>{resolve(actual);released=true;};}));
   return response;
 };
 by('row').value=1;by('row').dispatchEvent(new Event('input'));click('read');await confirm('yes');
 await until(()=>hold,'delaying the confirmed heading reply');
 by('row').value=2;by('row').dispatchEvent(new Event('input'));hold();
 await new Promise(r=>requestAnimationFrame(()=>requestAnimationFrame(r)));
 check(released&&!by('headings').querySelector('button')&&by('remaining').disabled,'A late reply never displays headings under a different row');
}finally{proto.postMessage=savedPost;}
click('total');
