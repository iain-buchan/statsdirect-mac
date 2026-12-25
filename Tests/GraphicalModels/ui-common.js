const by=id=>document.getElementById(id), dag=statsDirectDAG, data=()=>JSON.parse(dag.encode());
const passed=[],check=(condition,name)=>{if(!condition)throw Error(name+' | '+by('notice').textContent);passed.push(name);};
async function until(fn,text) {
 const t=performance.now();
 while(!fn()) { if(performance.now()-t>7000) throw Error('Waiting for '+text+' | '+by('notice').textContent); await new Promise(r=>setTimeout(r,25)); }
}
const click=id=>by(id).click();
const change=(id,value)=>{by(id).value=String(value);by(id).dispatchEvent(new Event('change',{bubbles:true}));};
function chooseDiagram(index){
 const selector=by('diagrams'),option=selector.options[index];
 if(selector.disabled||!option?.value||option.disabled)throw Error('Unavailable diagram '+index);
 change('diagrams',option.value);
}
const assertText=(id,text)=>by(id).textContent.includes(text);
// The app says where the column of a link is (Windows 5.4.19): `same` when it is in the open workbook that the link names.
const found=id=>dag.place(id)==='same', linked=()=>data().nodes.filter(n=>n.link), allFound=()=>linked().length>0&&linked().every(n=>found(n.id));
async function confirm(value) {
 await until(()=>by('dialog').open,'confirmation sheet');
 const btn=[...by('actions').children].find(n=>n.value===value);
 if(!btn)throw Error('No dialog action '+value);
 const closed=new Promise(resolve=>by('dialog').addEventListener('close',resolve,{once:true}));
 btn.click();
 await closed;
}
async function selectBook(name) {
 await until(()=>!by('refresh').disabled,'previous refresh');
 click('refresh');
 await until(()=>!by('refresh').disabled&&!by('read').disabled&&by('book').selectedOptions[0]?.textContent.includes(name)&&by('sheet').selectedOptions[0]?.textContent==='Study','Workbook '+name);
}
async function read(to='E',row=1) {
 // An edit in the worksheet starts a refresh, and Read headings waits for it.
 await until(()=>!by('refresh').disabled&&!by('read').disabled,'the refresh before a read');
 by('row').value=row;by('from').value='A';by('to').value=to;
 by('row').dispatchEvent(new Event('input'));
 click('read');await confirm('yes');
 await until(()=>by('headings').querySelectorAll('button').length>0,'headings');
}
const ids=d=>d.nodes.map(n=>n.id), clickBox=id=>[...by('checks').querySelectorAll('input')].find(n=>n.value===id).click();
const focus=(id)=>{click('variable');change('selected',id);};
const key=(id,name)=>document.querySelector('[data-node="'+id+'"]').dispatchEvent(new KeyboardEvent('keydown',{key:name,bubbles:true,cancelable:true}));
