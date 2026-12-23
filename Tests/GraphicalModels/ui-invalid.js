const before=dag.encode();
for (const [kind,change] of Object.entries({
  loop:g=>g.edges.push(['exam','coaching']),orphan:g=>g.edges.push(['unknown','exam']),
  duplicate:g=>g.nodes.push(g.nodes[0]),version:g=>g.version=2,coordinates:g=>g.nodes[0].x=50001,
  group:g=>g.nodes[0].group='Z'.repeat(41),time:g=>g.nodes[0].time=-1,unmeasured:g=>g.nodes[1].hidden=true
})) {
 const copy=data();change(copy);let refused=false;try{dag.openText(JSON.stringify(copy));}catch{refused=true;}
 check(refused&&dag.encode()===before,'Invalid import leaves the edit intact · '+kind);
}
const refusal=text=>{try{dag.openText(text);return '';}catch(error){return error.message;}};
const invalid=refusal('{')==='Invalid diagram file.'&&refusal('hospital,operations\nAshby,160')==='Invalid diagram file.';
check(invalid&&dag.encode()===before,'Malformed JSON cannot clear the diagram, and a file that is not JSON is called an invalid diagram file');
