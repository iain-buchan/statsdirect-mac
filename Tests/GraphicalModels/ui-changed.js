await until(()=>dag.place('practice')==='changed'&&found('prior'),'the changed heading is not found');
check(data().nodes[2].link.heading==='Practice'&&by('relink').hidden,'A link whose heading is gone keeps what it says, and the others are found');
check(document.querySelector('[data-node="practice"]').textContent.includes('C not found · ')&&
 assertText('notice','1 linked column was not found. See Workbook links.')&&!by('bookLinks').hidden&&
 assertText('review','The linked column of Practice – Windows (Study!C1) was not found.'),'The variable and the line below the diagram say that its column is not found');
focus('practice');
check(assertText('linkInfo','Not found · Coaching study.xlsx / Study / C1 · Practice')&&by('linkInfo').classList.contains('warn'),'The variable’s own panel says it too, with the way on');
check(dag.reportItem().variables[2].missing===true&&dag.reportItem().notes.includes('Linked columns not found in the worksheet: Practice – Windows.'),'A report is told which column is not found');
await read('E');change('column','B');click('link');
await until(()=>assertText('notice','This column is already linked to Coaching. Unlink it there first.'),'the refusal of a used column');
check(!by('dialog').open&&dag.place('practice')==='changed'&&found('coaching'),'A column belongs to one variable: a second link is refused with the name of the first');
change('column','C');click('link');await confirm('');
check(dag.place('practice')==='changed','Cancelling a proposed relink preserves the original');
click('link');await confirm('yes');await until(()=>found('practice'),'manual relink');
check(data().nodes[2].label==='Practice – Windows'&&data().nodes[2].link.heading==='Changed practice','Manual relink updates source and keeps edited display label');
check(!document.querySelector('[data-node="practice"]').textContent.includes('not found')&&assertText('notice','Every linked column is found.')&&by('bookLinks').hidden,'The mark goes, and the line below the diagram says so');
