await until(()=>dag.place('practice')==='changed'&&found('prior'),'the changed heading is not found');
check(data().nodes[2].link.heading==='Practice'&&by('relink').hidden,'A link whose heading is gone keeps what it says, and the others are found');
check(document.querySelector('[data-node="practice"]').textContent.includes('C not found · ')&&
 assertText('notice','Not found in the workbook: C · Practice – Windows. Link the variable to the right column.'),'The variable and the line below the diagram say that its column is not found');
focus('practice');
check(assertText('linkInfo','Not found · Coaching study.xlsx / Study / C1 · Practice')&&by('linkInfo').classList.contains('warn'),'The variable’s own panel says it too, with the way on');
check(dag.reportItem().variables[2].missing===true&&dag.reportItem().notes.includes('Columns not found in the workbook: Practice – Windows.'),'A report is told which column is not found');
await read('E');change('column','C');click('link');await confirm('');
check(dag.place('practice')==='changed','Cancelling a proposed relink preserves the original');
click('link');await confirm('yes');await until(()=>found('practice'),'manual relink');
check(data().nodes[2].label==='Practice – Windows'&&data().nodes[2].link.heading==='Changed practice','Manual relink updates source and keeps edited display label');
check(!document.querySelector('[data-node="practice"]').textContent.includes('not found')&&assertText('notice','Every linked column is found.'),'The mark goes, and the line below the diagram says so');
