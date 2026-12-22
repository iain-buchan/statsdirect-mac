await selectBook('Coaching study.xlsx');
const linked=data().nodes.filter(n=>n.link);
check(linked.length===5&&linked.every(n=>!dag.reviewed(n.id)),input+' five links need review before use');
await read('E');
check(!by('review').hidden&&linked.every(n=>!dag.reviewed(n.id)),input+' reading matching headings alone does not relink');
click('review');await confirm('yes');
await until(()=>linked.every(n=>dag.reviewed(n.id)),'five confirmed links');
check(data().nodes.find(n=>n.link?.column==='C').link.heading==='Practice'&&assertText('verdict','sufficient'),input+' keeps original Practice heading and sufficient adjustment');
if(input==='windows-return')check(data().nodes[2].label==='Practice – Windows'&&data().nodes[0].pin&&data().nodes.at(-1).hidden,'Windows-edited label, pin and unmeasured node survive');
if(input==='windows-return'){
 const exact=dag.encode();focus('practice');change('label','Second Mac edit');
 check(data().nodes[2].label==='Second Mac edit'&&dag.reviewed('practice'),'Returned diagram remains editable without breaking review');
 click('undo');
 check(dag.encode()===exact&&linked.every(n=>dag.reviewed(n.id)),'Undo retains all five reviewed links and exact Windows return');
}
click('total');click('fit');
