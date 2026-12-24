await selectBook('Coaching study.xlsx');
await until(()=>linked().length===5&&allFound(),'five links found');
check(by('relink').hidden&&!by('notice').classList.contains('warn')&&!by('dialog').open,input+' five links are found in the open workbook, and nothing is asked');
await read('E');
check([...by('headings').querySelectorAll('small')].map(s=>s.textContent).join('')==='✓✓✓✓✓'&&allFound(),input+' the headings that are linked are marked in the list');
check(linked().find(n=>n.link.column==='C').link.heading==='Practice'&&assertText('verdict','sufficient'),input+' keeps original Practice heading and sufficient adjustment');
if(input==='windows-return')check(data().nodes[2].label==='Practice – Windows'&&data().nodes[0].pin&&data().nodes.at(-1).hidden,'Windows-edited label, pin and unmeasured node survive');
if(input==='windows-return'){
 const exact=dag.encode();focus('practice');change('label','Second Mac edit');
 check(data().nodes[2].label==='Second Mac edit'&&found('practice'),'Returned diagram remains editable, with its links as they were');
 click('undo');
 check(dag.encode()===exact&&allFound(),'Undo retains all five links and exact Windows return');
}
click('total');click('fit');
