// Pure, local calculations for a single exposure and a single outcome.
// The constructive back-door criterion and the reduction to minimal separators
// are from van der Zander, Liśkiewicz and Textor, https://arxiv.org/abs/1803.00116.
// Neither an R installation nor third-party graph code is required.
export const limits = Object.freeze({nodes:80, edges:400, text:512, coordinate:50000,
                                     title:100, label:160, group:40, time:999, sets:128, paths:24});

export function blank() {
  return {format:'StatsDirect-DAG', version:1, title:'Untitled', nodes:[], edges:[],
          exposure:'', outcome:'', adjust:[], groups:true};
}

export function example() {
  const node = (id, label, x, y) => ({id, label, x, y, group:'', time:null, pin:false, hidden:false, link:null});
  return {...blank(), title:'Coaching study', exposure:'coaching', outcome:'exam',
    nodes:[node('prior','Prior score',360,68), node('coaching','Coaching',110,218),
           node('practice','Practice',360,218), node('exam','Exam score',610,218),
           node('survey','Survey reply',360,368)],
    edges:[['prior','coaching'], ['prior','exam'], ['coaching','practice'], ['practice','exam'],
           ['coaching','survey'], ['exam','survey']]};
}

function check(ok, message) {
  if (!ok) throw new Error(message);
}

function text(value, field, allowEmpty = false, max = limits.text) {
  check(typeof value === 'string' && value.length <= max && (allowEmpty || value.trim().length > 0)
        && !/[\u0000-\u0008\u000b\u000c\u000e-\u001f\ud800-\udfff\ufffe\uffff]/u.test(value), 'Invalid ' + field + '.');
  return value;
}

function linkData(link) {
  if (link === null) return null;
  check(link && typeof link === 'object', 'The worksheet link is missing or invalid.');
  const workbook = text(link.workbook,'workbook name');
  check(!/[\\/]|^[A-Za-z]:|^file:/i.test(workbook), 'Use the workbook name without its folder path.');
  const sheet = text(link.sheet,'worksheet name');
  check(Number.isInteger(link.row) && link.row >= 0 && link.row <= 1048576, 'Invalid heading row.');
  check(link.row !== 0 || link.heading === '', 'A letters-only link cannot include a cell heading.');
  const column = link.column;
  check(typeof column === 'string' && /^[A-Z]{1,3}$/.test(column)
        && (column.length < 3 || column <= 'XFD'), 'Invalid worksheet column.');
  return {workbook, sheet, row:link.row, column, heading:text(link.heading,'column heading',true)};
}

// Copy only the fields of the interchange format. Transient UI details and
// any other fields in the file cannot become part of an exported diagram.
export function validate(model) {
  check(model?.format === 'StatsDirect-DAG' && model.version === 1, 'Expected a StatsDirect-DAG version 1 diagram.');
  const title = text(model.title,'diagram name',true,limits.title);
  check(Array.isArray(model.nodes) && model.nodes.length <= limits.nodes, 'A diagram can have up to 80 variables.');
  check(Array.isArray(model.edges) && model.edges.length <= limits.edges, 'A diagram can have up to 400 arrows.');
  check(typeof model.groups === 'boolean', 'Invalid group display setting.');
  const byID = new Map();
  const nodes = model.nodes.map(source => {
    const id = source?.id;
    check(typeof id === 'string' && /^[A-Za-z0-9_-]{1,50}$/.test(id), 'Invalid variable ID.');
    check(!byID.has(id), 'Two variables have the same ID.');
    const {x,y,time,pin,hidden} = source;
    check([x,y].every(v => Number.isFinite(v) && Math.abs(v) <= limits.coordinate), 'Invalid variable position.');
    check(time === null || (Number.isInteger(time) && time >= 0 && time <= limits.time), 'Invalid time order.');
    check(typeof pin === 'boolean' && typeof hidden === 'boolean', 'Invalid variable settings.');
    check(!hidden || source.link === null, 'An unmeasured variable cannot have a worksheet link.');
    const node = {id, label:text(source.label,'variable name',false,limits.label), x, y,
                  group:text(source.group,'group',true,limits.group), time, pin, hidden, link:linkData(source.link)};
    byID.set(id,node);
    return node;
  });
  const arrows = new Set();
  const edges = model.edges.map(edge => {
    check(Array.isArray(edge) && edge.length === 2 && edge.every(id => byID.has(id)), 'An arrow has a missing endpoint.');
    const key = JSON.stringify(edge);
    check(!arrows.has(key), 'An arrow is repeated.');
    arrows.add(key);
    return [...edge];
  });
  const loop = cycle({nodes,edges});
  if (loop.length) throw new Error('The arrows form a loop through ' + loop.map(id => byID.get(id).label).join(' → ') + '.');
  const {exposure,outcome,adjust,groups} = model;
  const measured = id => byID.has(id) && !byID.get(id).hidden;
  check([exposure,outcome].every(id => id === '' || measured(id)) && (!exposure || exposure !== outcome),
        'Choose different measured variables for the cause and effect.');
  check(Array.isArray(adjust) && adjust.length <= nodes.length && new Set(adjust).size === adjust.length &&
        adjust.every(id => measured(id) && id !== exposure && id !== outcome), 'Invalid proposed adjustment set.');
  return {format:model.format, version:1, title, nodes, edges, exposure, outcome, adjust:[...adjust], groups};
}

// A closed directed walk. Visit every component, including isolated loops.
export function cycle(model) {
  const children = new Map(model.nodes.map(n => [n.id,[]]));
  for (const [a,b] of model.edges) children.get(a)?.push(b);
  const path = [], done = new Set();
  function visit(v) {
    if (done.has(v)) return null;
    const start = path.indexOf(v);
    if (start >= 0) return [...path.slice(start),v];
    path.push(v);
    for (const child of children.get(v) ?? []) {
      const found = visit(child);
      if (found) return found;
    }
    path.pop();
    done.add(v);
    return null;
  }
  for (const v of children.keys()) {
    const found = visit(v);
    if (found) return found;
  }
  return [];
}

function reach(graph, seeds) {
  const seen = new Set(seeds);
  for (const v of seen) for (const w of graph[v]) seen.add(w);
  return seen;
}

function prepare(model) {
  const {nodes,edges,exposure,outcome} = model;
  const numbers = new Map(nodes.map((n,i) => [n.id,i]));
  const x = numbers.get(exposure), y = numbers.get(outcome);
  const parents = nodes.map(() => []), children = nodes.map(() => []);
  for (const [a,b] of edges) {
    const i = numbers.get(a), j = numbers.get(b);
    children[i].push(j);
    parents[j].push(i);
  }
  const name = v => {
    const label = nodes[v].label ?? nodes[v].id;
    return nodes.some((n,i) => i !== v && n.label === label) ? label + ' (' + (v+1) + ')' : label;
  };
  const ids = vs => Array.from(vs, v => nodes[v].id);
  const loop = cycle(model);
  if (loop.length) return {status:'cycle',message:'Remove the loop through ' + loop.map(id => name(numbers.get(id))).join(' → ') + '.'};
  // A missing time on an intermediate node cannot hide a reversal.
  const timeWarnings = [];
  for (const [i,n] of nodes.entries()) if (n.time != null) {
    for (const j of reach(children,[i])) if (nodes[j].time != null && n.time > nodes[j].time) {
      timeWarnings.push(name(i) + ' occurs later than ' + name(j) + ' but leads to it.');
      break;
    }
  }
  if (timeWarnings.length) return {status:'time',timeWarnings,message:timeWarnings[0] + ' Check the time order before assessing adjustment.'};
  if (x === undefined || y === undefined || x === y || nodes[x].hidden || nodes[y].hidden)
    return {status:'incomplete',message:'Choose a measured cause and a different measured effect.'};

  // Keep the exposure's arrows to variables outside the causal paths. For
  // example, a descendant on a side branch can be a valid covariate.
  const ancestorsY = reach(parents,[y]);
  const causal = [...reach(children,[x])].filter(v => v !== x && ancestorsY.has(v));
  const forbidden = reach(children,causal);
  const mediators = causal.filter(v => v !== y);
  const back = parents.map((ps,i) => ancestorsY.has(i) ? ps.filter(p => p !== x) : ps);
  return {status:'ready', nodes,numbers,x,y,parents,children,back,forbidden,mediators,name,ids};
}

// Moralise only after taking ancestors. For a proposed (possibly nonminimal)
// set include its ancestors too. Conditioning on a collider's descendant can
// open paths outside the original ancestor graph of the two endpoints.
function moral(g, proposed = []) {
  const ancestors = reach(g.back,[g.x,g.y,...proposed]);
  const adjacent = g.nodes.map(() => new Set());
  function join(a,b) { adjacent[a].add(b); adjacent[b].add(a); }
  for (const v of ancestors) {
    const ps = g.back[v];
    for (let i=0; i<ps.length; ++i) {
      join(ps[i],v);
      for (let j=0; j<i; ++j) join(ps[i],ps[j]);
    }
  }
  return {adjacent:adjacent.map(row => [...row]), ancestors};
}

// Return a shortest remaining path, or the entire accessible component
// and its blocked boundary when separated.
function walk(adjacent,start,goal,blocked) {
  const prev = new Int16Array(adjacent.length).fill(-1);
  const queue = [start], boundary = new Set();
  prev[start] = start;
  for (const v of queue) for (const w of adjacent[v]) {
    if (prev[w] !== -1) continue;
    if (blocked.has(w)) { boundary.add(w); continue; }
    prev[w] = v;
    if (w === goal) {
      const path = [];
      for (let i=v; i!==start; i=prev[i]) path.push(i);
      return {path:path.reverse()};
    }
    queue.push(w);
  }
  return {boundary};
}

function proposedSet(g,ids) {
  const z = new Set(), invalid = message => ({valid:false,proposedMessage:message,z});
  if (!Array.isArray(ids) || new Set(ids).size !== ids.length) return invalid('Choose each measured variable only once.');
  for (const id of ids) {
    const i = g.numbers.get(id);
    if (i === undefined || i === g.x || i === g.y || g.nodes[i].hidden)
      return invalid('Only measured variables other than the cause and effect can be used for adjustment.');
    z.add(i);
  }
  for (const v of z) if (g.forbidden.has(v)) {
    if (g.mediators.includes(v)) return invalid(g.name(v) + ' is a mediator. Adjusting for it blocks part of the total effect.');
    return invalid(g.name(v) + ' is downstream of the effect or a mediator. Leave it out when estimating the total effect.');
  }
  if (walk(moral(g,z).adjacent,g.x,g.y,z).path)
    return invalid('A noncausal path remains open with this choice of adjustment.');
  return {valid:true,proposedMessage:z.size ? 'The proposed adjustment is sufficient under this model.' :
          'No adjustment is needed under this model.',z};
}

export function isAdjustmentSet(model, ids) {
  const g = prepare(model);
  return g.status === 'ready' && proposedSet(g,ids).valid;
}

// Minimal separators are confined to ancestors of the endpoints in the
// proper back-door graph. This fixes the moral graph for the whole search.
// Unmeasured nodes stay in the graph, but can never be a separator choice.
function minimalSets(g) {
  const {x,y} = g;
  const {ancestors,adjacent} = moral(g);
  const available = new Set([...ancestors].filter(v => v !== x && v !== y && !g.nodes[v].hidden && !g.forbidden.has(v)));
  const start = walk(adjacent,x,y,available);
  if (start.path) return {sets:[],truncated:false};
  // First block only the boundary reached from x, then only the boundary
  // reached from y. Each remaining vertex touches both components. This
  // proves minimality and supplies one exact answer even on a huge search.
  const seed = walk(adjacent,y,x,start.boundary).boundary;
  if (!seed.size) return {sets:[[]],truncated:false};
  const sorted = set => [...set].sort((a,b) => a-b);
  const sets = [sorted(seed)];
  const blocked = new Set();
  let budget = 4096, truncated = false;
  function visit() {
    if (--budget < 0) { truncated = true; return; }
    const {path,boundary} = walk(adjacent,x,y,blocked);
    if (path) {
      // Every separator must hit this open path. Partition the search by
      // its first hit so each possible answer is generated at most once.
      const candidates = path.filter(v => available.has(v));
      for (const v of candidates) {
        if (truncated) break;
        available.delete(v);
        blocked.add(v);
        visit();
        blocked.delete(v);
      }
      for (const v of candidates) available.add(v);
      return;
    }
    if (blocked.size === seed.size && [...blocked].every(v => seed.has(v))) return;
    // A blocked vertex must be necessary. On restoring it alone there
    // must be a path from one endpoint, through it, to the other.
    if (boundary.size !== blocked.size || walk(adjacent,y,x,blocked).boundary.size !== blocked.size) return;
    if (sets.length >= limits.sets) truncated = true;
    else sets.push(sorted(blocked));
  }
  visit();
  sets.sort((a,b) => a.length - b.length);
  return {sets:sets.map(g.ids),truncated};
}

function describe(g,path,z,opened) {
  const colliders = [], adjusted = [], barriers = [], arrows = [];
  let causal = true;
  for (let i=1; i<path.length; ++i) {
    const v = path[i], forward = g.parents[v].includes(path[i-1]);
    arrows.push(forward ? ' → ' : ' ← ');
    if (!forward) causal = false;
    if (v === g.y) break;
    if (forward && g.parents[v].includes(path[i+1])) {
      colliders.push(v);
      if (!opened.has(v)) barriers.push(v);
    } else if (z.has(v)) adjusted.push(v);
  }
  const open = !adjusted.length && !barriers.length;
  let description;
  if (causal) {
    if (adjusted.length) description = 'Adjusting for ' + g.name(adjusted[0]) + ' blocks this part of the total effect.';
    else if (path.length === 2) description = 'This arrow represents a direct effect.';
    else description = (path.length === 3 ? 'The mediator is ' : 'The mediators are ') + path.slice(1,-1).map(g.name).join(' and ') + '.';
  } else if (barriers.length) {
    description = 'The arrows meet at ' + g.name(barriers[0]) + '. This collider blocks the path unless it or a descendant is adjusted for.';
  } else if (adjusted.length) description = 'Adjusting for ' + g.name(adjusted[0]) + ' blocks this path.';
  else if (colliders.length) {
    const collider = colliders[0];
    description = (z.has(collider) ? 'Adjusting for the collider ' + g.name(collider)
      : 'Adjusting for a descendant of the collider ' + g.name(collider)) + ' opens this path.';
  } else description = 'This open path can bias an estimate of the total effect.';
  return {ids:g.ids(path), colliders:g.ids(colliders), kind:causal ? 'causal' : 'noncausal', open, description,
          route:path.map((v,i) => (i ? arrows[i-1] : '') + g.name(v)).join('')};
}

// Reserve space for an open noncausal path even when a dense graph has
// thousands of shorter directed paths. How a path enters a node determines
// whether its next step creates a collider. Search both entry directions.
function openPath(g,z,opened,towardY) {
  const {x,y,children,parents} = g;
  const queue = [{ids:[x],incoming:false}], seen = new Set();
  for (const {ids,incoming} of queue) {
    const v = ids.at(-1);
    for (const forward of [true,false]) {
      const collider = incoming && !forward;
      if (collider ? !opened.has(v) : z.has(v)) continue;
      for (const w of forward ? children[v] : parents[v]) {
        if (w === x || (v === x && forward && towardY.has(w))) continue;
        if (w === y) return [...ids,y];
        const state = w*2 + Number(forward);
        if (seen.has(state)) continue;
        seen.add(state);
        queue.push({ids:[...ids,w], incoming:forward});
      }
    }
  }
  return null;
}

// Explanations use the original graph. Their separate display cap never
// decides validity, sufficiency, the absence of a set or which nodes to omit.
function explain(g,z) {
  const {x,y,children,parents} = g;
  const adjacent = children.map((cs,i) => [...cs,...parents[i]]);
  const distance = Array(adjacent.length).fill(Infinity);
  const queue = [y];
  distance[y] = 0;
  for (const v of queue) for (const w of adjacent[v]) {
    if (Number.isFinite(distance[w])) continue;
    distance[w] = distance[v]+1;
    queue.push(w);
  }
  if (distance[x] === Infinity) return {paths:[],pathsTruncated:false};
  for (const row of adjacent) row.sort((a,b) => distance[a]-distance[b]);
  const opened = reach(parents,z);
  const paths = [], current = [x];
  let budget = 2048, pathsTruncated = false;

  // Show a directed path first if there is one, even for dense diagrams.
  const towardY = reach(parents,[y]);
  const directed = [x];
  while (directed.at(-1) !== y && towardY.has(x)) {
    directed.push(children[directed.at(-1)].find(v => towardY.has(v)));
  }
  if (directed.length > 1) paths.push(describe(g,directed,z,opened));
  const witness = openPath(g,z,opened,towardY);
  if (witness) paths.push(describe(g,witness,z,opened));
  function visit(v) {
    if (--budget < 0) { pathsTruncated = true; return; }
    if (v === y) {
      if ([directed,witness].some(p => p?.length === current.length && current.every((v,i) => v === p[i]))) return;
      if (paths.length >= limits.paths) pathsTruncated = true;
      else paths.push(describe(g,current,z,opened));
      return;
    }
    for (const next of adjacent[v]) {
      if (pathsTruncated) break;
      if (current.includes(next)) continue;
      current.push(next);
      visit(next);
      current.pop();
    }
  }
  visit(x);
  return {paths,pathsTruncated};
}

export function analyse(model) {
  const g = prepare(model);
  if (g.status !== 'ready') return {sets:[],truncated:false,valid:false,proposedMessage:'',forbidden:[],
    mediators:[],paths:[],pathsTruncated:false,timeWarnings:[],...g};
  const {valid,proposedMessage,z} = proposedSet(g,model.adjust ?? []);
  const {sets,truncated} = minimalSets(g);
  let message;
  if (truncated) message = 'Only some minimal sets are shown. The proposed adjustment is checked separately.';
  else if (!sets.length) message = 'No set of measured variables suffices for adjustment under this model.';
  else if (!sets[0].length) message = 'No adjustment is needed under this model.';
  else if (sets.length === 1) message = 'One minimal sufficient adjustment set.';
  else message = sets.length + ' alternative minimal sets. Choose one set.';
  return {status:'ready', message, sets, truncated, valid, proposedMessage,
          forbidden:g.ids([...g.forbidden].filter(v => v !== g.y)), mediators:g.ids(g.mediators), timeWarnings:[],
          ...explain(g,z)};
}
