// Drawing is deliberately independent of adjustment. All coordinates are diagram units.
const ns = 'http://www.w3.org/2000/svg';
function svg(type, attrs = {}, text) {
  const element = document.createElementNS(ns, type);
  for (const [key,value] of Object.entries(attrs)) element.setAttribute(key, value);
  if (text !== undefined) element.textContent = text;
  return element;
}
export function bounds(nodes) {
  if (!nodes.length) return {left:0, top:0, width:720, height:440};
  const x = nodes.map(n => n.x), y = nodes.map(n => n.y);
  const left = Math.min(...x)-99, top = Math.min(...y)-70;
  return {left, top, width:Math.max(...x)-left+99, height:Math.max(...y)-top+54};
}

export function arrange(model) {
  const levels = new Map(model.nodes.map(n => [n.id, 0]));
  for (let i = 0; i < model.nodes.length; i++) {
    let changed = false;
    for (const [a,b] of model.edges) if (levels.get(a) >= levels.get(b)) {
      levels.set(b, levels.get(a)+1);
      changed = true;
    }
    if (!changed) break;
  }
  const columns = new Map(), fixed = model.nodes.filter(n => n.pin);
  const isolated = new Set(model.nodes.map(n => n.id));
  for (const [a,b] of model.edges) { isolated.delete(a); isolated.delete(b); }
  const max = Math.max(0,...levels.values());
  let extra = 0;
  for (const n of model.nodes) if (!n.pin) {
    const x = isolated.has(n.id) ? max + (model.edges.length ? 1 : 0) + extra++ % Math.ceil(Math.sqrt(isolated.size)) : levels.get(n.id);
    if (!columns.has(x)) columns.set(x, []);
    columns.get(x).push(n);
  }
  const rows = Math.max(1,...[...columns.values()].map(c => c.length));
  for (const [column, stack] of columns) stack.forEach((n,i) => {
    n.x = 110 + column*218;
    n.y = 84 + (i + (rows-stack.length)/2)*120;
    while (fixed.some(other => Math.abs(other.x-n.x) < 180 && Math.abs(other.y-n.y) < 95)) n.y += 120;
    fixed.push(n);
  });
}

const short = (s,k) => Array.from(s).length > k ? Array.from(s).slice(0,k-1).join('')+'…' : s;
function endpoint(from,to,margin) {
  const dx=to.x-from.x, dy=to.y-from.y;
  const f = 1/Math.max(Math.abs(dx)/(77+margin),Math.abs(dy)/(33+margin),1);
  return [from.x+dx*f,from.y+dy*f];
}
// If a direct arrow would pass through another variable, give it a bend.
function arrow(a,b,nodes) {
  const dx=b.x-a.x, dy=b.y-a.y, length=Math.hypot(dx,dy);
  if (!length) return '';
  const blocked = nodes.some(p => {
    if (p === a || p === b) return false;
    const t=((p.x-a.x)*dx+(p.y-a.y)*dy)/(length*length);
    return t>0 && t<1 && Math.abs(a.x+t*dx-p.x)<78 && Math.abs(a.y+t*dy-p.y)<35;
  });
  if (!blocked) return 'M'+endpoint(a,b,1)+' L'+endpoint(b,a,4);
  const mid={x:(a.x+b.x)/2 - dy/length*100, y:(a.y+b.y)/2 + dx/length*100};
  return 'M'+endpoint(a,mid,1)+' Q'+mid.x+','+mid.y+' '+endpoint(b,mid,4);
}

export function diagram(model, {selected='', pending='', missing=()=>false, picture=false, dark=false}={}) {
  const root=svg('g',{'font-family':'-apple-system, Helvetica, Arial, sans-serif'});
  const ink=dark ? '#ebf3f7' : '#213746', muted=dark ? '#bbccd5' : '#536b7d';
  const edge=dark ? '#99b0c0' : '#657f92', teal=dark ? '#6edace' : '#006b66', blue=dark ? '#95c2ff' : '#255ca5';
  const defs=svg('defs');
  const marker=svg('marker',{id:'tip',markerWidth:9,markerHeight:9,refX:7,refY:4,orient:'auto',markerUnits:'userSpaceOnUse',viewBox:'0 0 8 8'});
  marker.append(svg('path',{d:'M0 0 8 4 0 8 2 4Z',fill:edge})); defs.append(marker); root.append(defs);
  const byID = new Map(model.nodes.map(n=>[n.id,n]));
  if (model.groups) {
    const groups=new Map();
    for (const n of model.nodes) if (n.group) {
      if (!groups.has(n.group)) groups.set(n.group,[]);
      groups.get(n.group).push(n);
    }
    for (const [name,nodes] of groups) {
      const b=bounds(nodes);
      root.append(svg('rect',{x:b.left+5,y:b.top+4,width:b.width-10,height:b.height-8,rx:16,stroke:muted,
        'stroke-opacity':.62,'stroke-dasharray':'5 4',fill:blue,'fill-opacity':.045}));
      root.append(svg('text',{x:b.left+20,y:b.top+25,fill:muted,'font-size':12,'font-weight':600},short(name,20)));
    }
  }
  model.edges.forEach(([a,b],index)=>{
    const d=arrow(byID.get(a), byID.get(b),model.nodes);
    root.append(svg('path',{d,fill:'none',stroke:edge,'stroke-width':1.85,'marker-end':'url(#tip)'}));
    if (!picture) {
      const hit = svg('path',{d,fill:'none',stroke:'transparent','stroke-width':15,'data-edge':index,cursor:'pointer'});
      hit.append(svg('title',{},byID.get(a).label+' → '+byID.get(b).label+' · Select arrow'));
      root.append(hit);
    }
  });
  for (const n of model.nodes) {
    const exposure = n.id===model.exposure, outcome=n.id===model.outcome, adjusted=model.adjust.includes(n.id);
    const role=n.hidden?'Unmeasured':exposure?'Exposure':outcome?'Outcome':adjusted?'Adjust for':'Measured';
    const tone=exposure ? teal : outcome ? blue : adjusted ? (dark?'#dfb1ff':'#7849a1') : muted;
    const fill=exposure ? (dark?'#153b38':'#e2f6f1') : outcome ? (dark?'#1e3453':'#e6efff') :
      adjusted ? (dark?'#3f2f48':'#f3eafa') : dark ? '#253038' : '#ffffff';
    const g=svg('g',{transform:'translate('+n.x+','+n.y+')'});
    const check = !picture && n.link && missing(n);
    const source = n.link ? n.link.column+(check?' not found':'')+' · ' : '';
    const accessible = source+n.label+', '+role+(n.group?', '+n.group:'');
    if (!picture) {
      g.setAttribute('class','node');g.setAttribute('data-node',n.id);
      g.setAttribute('role','button');g.setAttribute('tabindex','0');g.setAttribute('aria-label',accessible);
      g.setAttribute('aria-pressed',String(selected===n.id));
    }
    g.append(svg('title',{},accessible));
    if (selected===n.id || pending===n.id) g.append(svg('rect',{x:-81,y:-37,width:162,height:74,rx:15,fill:'none',
      stroke:pending===n.id?teal:blue,'stroke-width':2,'stroke-opacity':.78}));
    const rect = svg('rect',{class:'box',x:-77,y:-33,width:154,height:66,rx:11,fill,stroke:tone,
      'stroke-width':exposure||outcome?1.8:1.1});
    if (n.hidden) rect.setAttribute('stroke-dasharray','5 4');
    g.append(rect);
    const label=short(n.label,20);
    const name = svg('text',{'text-anchor':'middle',x:0,y:0,'font-size':15,'font-weight':600,fill:ink},label);
    if (label.length>16) {name.setAttribute('textLength',133);name.setAttribute('lengthAdjust','spacingAndGlyphs');}
    const sub = source+role+(n.time===null?'':' · t'+n.time);
    const under = svg('text',{'text-anchor':'middle',x:0,y:19,'font-size':11.5,'font-weight':500,fill:check?(dark?'#f0b35a':'#975409'):tone},short(sub,check?32:23));
    if (check && sub.length>23) {under.setAttribute('textLength',142);under.setAttribute('lengthAdjust','spacingAndGlyphs');}
    g.append(name, under);
    if (check) g.append(svg('circle',{cx:68,cy:-24,r:5,fill:'#da8310'}));
    if (n.pin) g.append(svg('path',{d:'M-68 -27 h8 l-1 6 2 3 h-10 l2-3z M-64 -18v5',fill:tone,stroke:tone}));
    root.append(g);
  }
  return root;
}

// The picture for a report: the drawing alone, sized, with its corner at 0 0, as a report's pictures are.
export function reportSVG(model) {
  const b=bounds(model.nodes), w=Math.ceil(b.width), h=Math.ceil(b.height);
  const root=svg('svg',{width:w,height:h,viewBox:'0 0 '+w+' '+h});
  const content=svg('g',{transform:'translate('+(-b.left)+' '+(-b.top)+')'});
  content.append(diagram(model,{picture:true}));
  root.append(svg('title',{},model.title),svg('rect',{x:0,y:0,width:w,height:h,fill:'#fff'}),content);
  return new XMLSerializer().serializeToString(root);
}

export function exportSVG(model) {
  const b=bounds(model.nodes);
  const root=svg('svg',{width:b.width,height:b.height,viewBox:[b.left,b.top,b.width,b.height].join(' ')});
  root.append(svg('title',{},model.title),svg('rect',{x:b.left,y:b.top,width:b.width,height:b.height,fill:'#fff'}),
              diagram(model,{picture:true}));
  return new XMLSerializer().serializeToString(root);
}
