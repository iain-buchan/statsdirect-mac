const before=data();focus('C');change('label','Practice – Mac');key('C','ArrowRight');key('C','ArrowUp');
const expected=before;expected.nodes[2].label='Practice – Mac';expected.nodes[2].x+=6;expected.nodes[2].y-=6;
check(JSON.stringify(data())===JSON.stringify(expected)&&data().nodes.every(n=>dag.reviewed(n.id)),'Mac edits only the unpinned variable name and coordinates, preserving original link and graph');
