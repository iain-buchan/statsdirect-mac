import test from 'node:test';
import assert from 'node:assert/strict';
import {analyse, blank, cycle, example, isAdjustmentSet, limits, validate} from '../../Content/GraphicalModels/model.mjs';

const node = (id, hidden = false) => ({id, label:id, hidden, group:'', time:null, pin:false, x:1, y:1, link:null});
const graph = (edges, latent = []) => ({
  ...blank(), exposure:'X', outcome:'Y', edges,
  nodes:[...new Set(['X','Y',...edges.flat()])].map(id => node(id,latent.includes(id))),
});
const coachingLink = () => ({workbook:'Coaching study', sheet:'Study', row:1, column:'B', heading:'Coaching'});
const sorted = sets => sets.map(set => [...set].sort().join(',')).sort();

test('empty diagram is valid and has no inference until both roles are assigned', () => {
  assert.deepEqual(validate(blank()),blank());
  for (const m of [blank(), {...example(), exposure:''}, {...example(), outcome:''}]) {
    assert.equal(analyse(m).status,'incomplete');
    assert.equal(isAdjustmentSet(m,[]),false);
  }
});

test('Coaching study identifies the only minimal set and explains three different paths', () => {
  const study = example(), original = structuredClone(study);
  const r = analyse(study);
  assert.deepEqual(r.sets,[['prior']]);
  assert.equal(r.valid,false);
  assert.deepEqual(r.mediators,['practice']);
  assert.deepEqual(r.forbidden,['practice','survey']);
  assert.equal(r.paths.length,3);
  const direct = r.paths.find(p => p.kind === 'causal');
  assert.equal(direct.route,'Coaching → Practice → Exam score');
  assert.equal(direct.open,true);
  assert.match(direct.description,/mediator/);
  const confounding = r.paths.find(p => p.ids.includes('prior'));
  assert.equal(confounding.route,'Coaching ← Prior score → Exam score');
  assert.equal(confounding.open,true);
  const response = r.paths.find(p => p.ids.includes('survey'));
  assert.equal(response.route,'Coaching → Survey reply ← Exam score');
  assert.equal(response.open,false);
  assert.deepEqual(response.colliders,['survey']);
  assert.match(response.description,/collider/);
  assert.equal(analyse({...study, adjust:['prior']}).valid,true);
  assert.equal(analyse({...study, adjust:['prior']}).paths.find(p => p.ids.includes('prior')).open,false);
  assert.deepEqual(study,original);
});

test('proposed adjustment is assessed separately from enumeration', () => {
  const study = example();
  for (const id of ['practice','survey']) {
    for (const adjust of [[id],['prior',id]]) {
      const r = analyse({...study,adjust});
      assert.deepEqual(r.sets,[['prior']]);
      assert.equal(r.valid,false);
      assert.equal(isAdjustmentSet(study,adjust),false);
      assert.match(r.proposedMessage, /mediator/);
      const path = r.paths.find(p => p.ids.includes(id));
      assert.equal(path.open,id === 'survey');
      assert.match(path.description,id === 'survey' ? /collider/ : /blocks/);
    }
  }
});

test('no measured set, an empty sufficient set and a latent variable with an alternative are distinct', () => {
  const study = example();
  study.nodes[0].hidden = true;
  let answer = analyse(validate(study));
  assert.deepEqual(answer.sets,[]);
  assert.equal(answer.truncated,false);
  assert.equal(answer.valid,false);
  assert.equal(isAdjustmentSet(study,['prior']),false);
  study.edges = study.edges.filter(([a,b]) => !(a === 'prior' && b === 'coaching'));
  answer = analyse(study);
  assert.deepEqual(answer.sets,[[]]);
  assert.equal(answer.truncated,false);
  assert.equal(answer.valid,true);
  const latent = graph([['L','X'],['L','Z'],['Z','Y']],['L']);
  assert.deepEqual(analyse(latent).sets,[['Z']]);
  assert.equal(isAdjustmentSet(latent,['L']),false);
  assert.equal(isAdjustmentSet(latent,['Z']),true);
});

test('all minimal sets include longer alternatives, and nonminimal proposals can be sufficient', () => {
  const m = graph([['U','X'],['U','V'],['U','W'],['V','Y'],['W','Y'],['X','Y']]);
  assert.deepEqual(sorted(analyse(m).sets), ['U','V,W']);
  assert.equal(isAdjustmentSet(m,['U','V']),true);
  assert.equal(isAdjustmentSet(m,['V']),false);
  assert.equal(isAdjustmentSet(m,['U','U']),false);
  assert.equal(isAdjustmentSet(m,['X','U']),false);
  assert.equal(isAdjustmentSet(m,['Y','U']),false);
  assert.equal(isAdjustmentSet(m,['other','U']),false);
});

test('conditioning on a descendant of an off-path collider opens the path', () => {
  const m = graph([['A','X'],['A','C'],['B','C'],['B','Y'],['C','D'],['D','E']]);
  assert.deepEqual(analyse(m).sets,[[]]);
  for (const v of ['C','D','E']) {
    const r = analyse({...m,adjust:[v]});
    assert.equal(r.valid,false);
    assert.equal(r.paths[0].open,true);
    assert.equal(r.paths[0].route,'X ← A → C ← B → Y');
    assert.match(r.paths[0].description,v === 'C' ? /collider C/ : /descendant of the collider C/);
    assert.equal(isAdjustmentSet(m,[v,'A']),true);
    assert.equal(isAdjustmentSet(m,[v,'B']),true);
  }
});

test('a mediator descendant is forbidden, but a side branch of the exposure alone is permissible', () => {
  const m = graph([['X','M'],['M','Y'],['M','D'],['D','V'],['X','P'],['Y','R']]);
  assert.deepEqual([...analyse(m).forbidden].sort(),['D','M','R','V']);
  for (const v of ['D','M','R','V']) assert.equal(isAdjustmentSet(m,[v]),false);
  assert.equal(isAdjustmentSet(m,['P']),true);
});

test('arrows from the effect to the cause cannot be blocked by measured covariates', () => {
  const m = graph([['Y','X'],['Y','U']]);
  assert.deepEqual(analyse(m).sets,[]);
  assert.equal(isAdjustmentSet(m,['U']),false);
  assert.equal(analyse(m).paths[0].route,'X ← Y');
  assert.deepEqual(analyse(graph([])).sets,[[]]);
});

test('cycles include the exact return route, even for disconnected components and self loops', () => {
  const study = example();
  study.edges.push(['exam','coaching']);
  assert.deepEqual(cycle(study),['coaching','practice','exam','coaching']);
  assert.throws(() => validate(study), /Coaching → Practice → Exam score → Coaching/);
  for (const route of [['A','B','C','A'], ['A','B','A'], ['A','A']]) {
    const m = graph([['X','Y'],...route.slice(1).map((v,i) => [route[i],v])]);
    assert.deepEqual(cycle(m),route);
    assert.equal(analyse(m).status,'cycle');
    assert.deepEqual(analyse(m).sets,[]);
    assert.equal(isAdjustmentSet(m,[]),false);
    assert.throws(() => validate(m), /loop/);
  }
});

test('time-order conflicts suspend inference across untimed intermediates', () => {
  const m = graph([['X','M'],['M','Y']]);
  m.nodes[0].time = 2;
  m.nodes[1].time = 0;
  const r = analyse(validate(m));
  assert.equal(r.status,'time');
  assert.deepEqual(r.sets,[]);
  assert.equal(r.timeWarnings.length,1);
  assert.match(r.message,/X occurs later than Y/);
  assert.equal(isAdjustmentSet(m,[]),false);
  m.nodes[1].time = 2;
  assert.equal(analyse(m).status,'ready');
});

test('renaming, duplicate titles, links, presentation groups, time and pin do not change graph identity', () => {
  const m = example();
  m.groups = false;
  for (const [i,n] of m.nodes.entries()) {
    n.label = '↳ Σημείο';
    n.x = -0.5;
    n.y = i*1.25;
    n.time = i;
    n.pin = true;
    n.group = 'Group A';
    n.link = {...coachingLink(), column:String.fromCharCode(65+i), heading:i ? 'Duplicate' : ''};
  }
  m.adjust = ['prior'];
  const replay = validate(JSON.parse(JSON.stringify(m)));
  assert.deepEqual(replay,m);
  assert.deepEqual(analyse(replay).sets,[['prior']]);
  assert.equal(analyse(replay).valid,true);
  assert.match(analyse(replay).paths[0].route,/\(2\).*\(3\).*\(4\)/);
  replay.nodes[1].link.column = 'Z';
  assert.equal(m.nodes[1].link.column,'B');
});

test('the interchange schema strips extraneous data and rejects invalid worksheet links', () => {
  const m = example();
  m.sourcePath = '/private/book.xlsx';
  m.nodes[1].observations = ['unapproved'];
  m.nodes[1].link = {...coachingLink(), raw:'sentinel', column:'XFD', row:1048576, heading:'🌿'.repeat(256)};
  assert.doesNotMatch(JSON.stringify(validate(m)),/private|unapproved|sentinel/);
  for (const bad of [{workbook:'/private/file.xlsx'},{workbook:'C:\\data\\file.xlsx'},{workbook:'file:abc'},
                     {workbook:'C:/file.xlsx'},{sheet:''},{row:-1},{row:2.5},{row:1048577},{column:'XFE'},
                     {column:'A1'},{column:'aaaa'},{heading:'🌿'.repeat(257)}]) {
    m.nodes[1].link = {...coachingLink(),...bad};
    assert.throws(() => validate(m));
  }
  m.nodes[1].link = {...coachingLink(),row:0,column:'A',heading:''};
  assert.deepEqual(validate(m).nodes[1].link,m.nodes[1].link);
});

test('version 1 enforces Windows display, position, identity and time limits', () => {
  const m = blank();
  m.title = '😀'.repeat(50);
  const original = {...node('aB_-0'.repeat(10)), x:-50000, y:50000, label:'量'.repeat(160), group:'A'.repeat(40), time:999};
  m.nodes = [original,node('0')];
  m.nodes[1].time = 0;
  assert.deepEqual(validate(m),m);
  for (const title of ['a'.repeat(101), m.title+'z']) assert.throws(() => validate({...m,title}), /diagram name/);
  for (const bad of [
    {id:''}, {id:'a'.repeat(51)}, {id:'a 2'}, {id:'a/b'}, {id:'ünicode'}, {id:'x.y'}, {id:5},
    {label:original.label+'z'}, {label:'   '}, {group:original.group+'1'}, {time:-1}, {time:1000}, {time:0.5},
    {x:-50000.1}, {y:50000.1}, {x:Infinity}, {y:'100'}, {hidden:true,link:coachingLink()}
  ]) assert.throws(() => validate({...m, nodes:[{...original,...bad}]}));
});

test('malformed input cannot mutate the source or define ambiguous roles', () => {
  for (const change of [
    m => { m.format = 'DAG'; }, m => { m.version = '1'; }, m => { m.title = 0; },
    m => { m.nodes[1].id = m.nodes[0].id; }, m => { m.nodes[0].label = ' '; },
    m => { m.nodes[1].time = '1'; }, m => { m.nodes[1].x = NaN; }, m => { m.nodes[1].y = 1e30; },
    m => { m.nodes[1].pin = 1; }, m => { m.groups = [1]; }, m => { m.edges.push(m.edges[1]); },
    m => { m.edges.push(['X','Y']); }, m => { m.edges.push(['prior']); },
    m => { m.exposure = 'other'; }, m => { m.outcome = m.exposure; },
    m => { m.nodes[1].hidden = true; }, m => { m.adjust = ['prior','prior']; },
    m => { m.adjust = [m.outcome]; }, m => { m.adjust = ['prior']; m.nodes[0].hidden = true; },
    m => { m.nodes[0].group = '\u0000'; }, m => { m.nodes[0].label = '\ud800'; }
  ]) {
    const m = example();
    change(m);
    const original = structuredClone(m);
    assert.throws(() => validate(m));
    assert.deepEqual(m,original);
  }
});

function independentForks(count) {
  const edges = [];
  for (let i=0; i<count; i++) edges.push(['A'+i,'X'], ['A'+i,'B'+i], ['B'+i,'Y']);
  return graph(edges);
}

test('bounded alternatives are unique and sufficient, and an omitted proposal is still tested exactly', () => {
  for (const n of [5,7,8,39]) {
    const m = independentForks(n);
    const r = analyse(validate(m));
    assert.equal(r.sets.length,Math.min(2 ** n,limits.sets));
    assert.equal(r.truncated,2 ** n > limits.sets);
    assert.equal(new Set(sorted(r.sets)).size,r.sets.length);
    for (const set of r.sets) {
      assert.equal(set.length,n);
      for (let j=0;j<n;j++) assert.notEqual(set.includes('A'+j),set.includes('B'+j));
    }
    if (n === 8) {
      const returned = new Set(sorted(r.sets));
      for (let mask=0;mask<256;mask++) {
        m.adjust = Array.from({length:n},(_,i) => (mask & (1 << i) ? 'A' : 'B') + i);
        if (!returned.has(sorted([m.adjust])[0])) break;
      }
      assert(!returned.has(sorted([m.adjust])[0]));
      assert.equal(analyse(m).valid,true);
      m.adjust.pop();
      assert.equal(analyse(m).valid,false);
    }
  }
});

test('dense graph reserves an open confounding explanation independently of the path display limit', () => {
  const chain = ['X',...Array.from({length:30},(_,i) => 'M'+i),'Y'];
  const edges = [['A','X'],['A','Y']];
  for (let i=0;i<chain.length-1;i++) edges.push([chain[i],chain[i+1]]);
  outer: for (let i=0;i<chain.length;i++) for (let j=i+2;j<chain.length;j++) {
    if (edges.length === limits.edges) break outer;
    edges.push([chain[i],chain[j]]);
  }
  const m = graph(edges);
  const r = analyse(validate(m));
  assert.equal(r.pathsTruncated,true);
  assert.equal(r.truncated,false);
  assert.deepEqual(r.sets,[['A']]);
  assert.equal(r.valid,false);
  assert.equal(isAdjustmentSet(m,['A']),true);
  assert(r.paths.some(p => p.open && p.route === 'X ← A → Y'));
  assert.equal(new Set(r.paths.map(p => p.route)).size,r.paths.length);
  m.edges.push(['M28','Y']);
  assert.throws(() => validate(m),/400/);
  const full = independentForks(39);
  assert.equal(validate(full).nodes.length,80);
  full.nodes.push(node('extra'));
  assert.throws(() => validate(full),/80/);
});

test('row zero never carries an observation or title', () => {
  const m=example();
  m.nodes[0].link={workbook:'Book.xlsx',sheet:'Study',row:0,column:'A',heading:'Wrong'};
  assert.throws(()=>validate(m), /letters-only/);
  m.nodes[0].link.heading='';
  assert.equal(validate(m).nodes[0].link.heading,'');
});
