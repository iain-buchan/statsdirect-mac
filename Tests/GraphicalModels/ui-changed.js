await read('E');click('review');await confirm('yes');
await until(()=>dag.reviewed('prior'),'unaffected match');
check(!dag.reviewed('practice')&&data().nodes[2].link.heading==='Practice','Renamed C1 is excluded from confirmation and original link remains');
focus('practice');change('column','C');click('link');await confirm('');
check(!dag.reviewed('practice'),'Cancelling a proposed relink preserves the original');
click('link');await confirm('yes');await until(()=>dag.reviewed('practice'),'manual relink');
check(data().nodes[2].label==='Practice – Windows'&&data().nodes[2].link.heading==='Changed practice','Manual relink updates source and keeps edited display label');
