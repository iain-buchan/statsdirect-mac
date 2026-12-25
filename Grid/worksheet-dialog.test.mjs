// Exercise the real dialog and frozen-row callbacks and markup in memory.
// The small hook host records focus requests. It cannot verify VoiceOver or layout.
// The separate macOS worksheet commands driver covers mounted controls.
import {fileURLToPath} from 'node:url';
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {build} from 'esbuild';
import * as glide from '@glideapps/glide-data-grid';
import {freezeLayout,frozenPositions} from './worksheet-freeze.mjs';
import {worksheetView} from './worksheet-view.mjs';
const directory=fileURLToPath(new URL('.',import.meta.url));
const bundle=await build({
  stdin:{contents:"export * from './WorksheetDialog';export * from './FrozenRows';export * from './HiddenPasteDialog';",resolveDir:directory},
  bundle:true,format:'cjs',platform:'node',write:false,external:['react','@glideapps/glide-data-grid'],
});
const load=new Function('require','module','FormData',bundle.outputFiles[0].text);
function ui(name, props) {
  const state=[], effects=[], out=[], focus=[];
  let i=0, tree;
  const fake={
    Fragment:'fragment',
    createElement:(type,props,...children)=>({type,props:props??{},children}),
    useState(value){const slot=i++;if(!(slot in state)) state[slot]=value;
      return [state[slot], next=>state[slot]=typeof next==='function'?next(state[slot]):next];},
    useRef(current){return fake.useState({current})[0];},
    useLayoutEffect(fn,deps){const old=fake.useRef(undefined);
      if (!old.current || deps.some((x,index)=>old.current[index]!==x))effects.push(fn);
      old.current=deps;}
  };
  const module={};
  load(name=>name==='react'?fake:glide,module,class {get(){return null;}has(){return false;}});
  const all=(type,node=tree)=>node?.type?[...(node.type===type?[node]:[]),...node.children.flat(Infinity).flatMap(c=>all(type,c))]:[];
  const mount=()=>{
    i=0;
    tree=module.exports[name]({...props,finish:o=>{out.push(o);return '';}});
    if (tree.props.ref) tree.props.ref.current={
      showModal(){focus.push('modal');},close(){},
      querySelector(selector){return {focus:()=>focus.push(selector)};}
    };
    for(const effect of effects.splice(0)) effect();
  };
  mount();
  return {all,out,focus,mount,root:()=>tree};
}
const request={token:'t',address:'A1:G75',hidden:true,sheet:'Initial',
  settings:{fontName:'Times New Roman',fontSize:13,gridLines:true,headings:true},format:{},comment:'Example',
  columns:[{index:0,label:'A • Alpha'},{index:2,label:'C • Two'},{index:6,label:'G • Long label'.repeat(9)}],headerRow:true};
const modal=command=>ui('WorksheetDialog',{request:{...request,command}});
for (const action of ['sort','autoFilter','sheetSettings','defaultFont','formatCells','insertComment','editComment']) {
  test(action+' is labelled, cancellable by Escape and has a non-submit Cancel plus a submit action',()=>{
    const form=modal(action);
    assert.ok(form.root().props['aria-labelledby'] && form.root().props['aria-labelledby']===form.all('h2')[0].props.id);
    const [cancel,submit]=form.all('button').slice(-2);
    assert.equal(cancel.props.type,'button');assert.equal(submit.props.type,'submit');
    assert.equal(cancel.children[0],'Cancel');
    if (action==='sort') assert.equal(submit.children[0],'Sort');
    assert.equal(form.focus[0],'modal');
    let prevented=false;
    form.root().props.onCancel({preventDefault(){prevented=true;}});
    assert.ok(prevented);assert.deepEqual(form.out,[undefined]);
  });
}
test('Sort includes selection and destructive scope in the dialog description',()=>{
  const form=modal('sort');
  const ids=(form.root().props['aria-describedby']||'').split(' ');
  for (const p of form.all('p')) assert.ok(p.props.id && ids.includes(p.props.id));
});
test('Add, swap, remove and submit Sort keys preserve physical nonadjacent columns',()=>{
  const form=modal('sort');
  const button=t=>form.all('button').find(b=>b.children[0]===t);
  const change=(n,v)=>{form.all('select')[n].props.onChange({currentTarget:{value:v}});form.mount();};
  button('Add sort key').props.onClick();form.mount();
  button('Add sort key').props.onClick();form.mount();
  assert.equal(button('Add sort key'),undefined);
  assert.equal(form.all('select').length,6);
  change(0,'6');change(1,'descending');
  assert.deepEqual(form.all('select').map(s=>s.props.value),[6,'descending',2,'ascending',0,'ascending']);
  form.all('button').find(b=>b.props['aria-label']==='Remove sort key 2').props.onClick();form.mount();
  form.all('form')[0].props.onSubmit({preventDefault(){}});
  assert.deepEqual(form.out,[{keys:[{key:6,descending:true},{key:0,descending:false}],header:true}]);
});
test('Sort keys have independently named groups and focus follows new and deleted keys',()=>{
  const form=modal('sort');
  form.all('button').find(b=>b.children[0]==='Add sort key').props.onClick();form.mount();
  const groups=form.all('div').filter(d=>d.props.className==='sort-key');
  assert.equal(groups.length,2);
  groups.forEach((g,i)=>{assert.equal(g.props.role,'group');assert.equal(g.props['aria-label'],'Sort key '+(i+1));});
  assert.ok(form.focus.at(-1).includes('2'));
  form.all('button').find(b=>b.props['aria-label']==='Remove sort key 2').props.onClick();form.mount();
  assert.ok(form.focus.at(-1).includes('1'));
});
test('Hidden destination opens with Cancel and Escape declines',()=>{
  const form=ui('HiddenPasteDialog',{address:'A1:C3'});
  assert.equal(form.focus[1],'button');assert.equal(form.all('button')[0].children[0],'Cancel');
  form.root().props.onCancel({preventDefault(){}});
  assert.deepEqual(form.out,[false]);
});
test('Hidden-destination warning is linked to its accessible description',()=>{
  const form=ui('HiddenPasteDialog',{address:'A1:C3'});
  const paragraph=form.all('p')[0];
  assert.ok(paragraph.props.id && paragraph.props.id===form.root().props['aria-describedby']);
});
const view=worksheetView({rows:1048576,columns:Array(16384),hiddenSpans:[{first:1,last:2},{columns:true,first:1,last:1}]});
const columns=Array.from({length:30},(_,x)=>({width:x%3===0?80:120}));
const widths=[220,240,270,320,375,420,570,860];
const heights=[180,215,260,310,420,620];
test('384 viewport/font/header cases preserve the physical split and scrolling room',()=>{
  let count=0;
  for (const width of widths)for(const height of heights)for(const rowHeight of [29,37,56,82])for(const marker of [0,66]){
    count++;
    const header=marker?36:0;
    const split={col:199,row:4567};
    const {rows,cols,clamped}=freezeLayout(view,split,columns,{height,width},marker,header,rowHeight);
    const occupied=columns.slice(0,cols).reduce((n,col)=>n+col.width,marker);
    assert.ok(rows>=0 && cols>=0 && occupied<=width-96 && clamped);
    assert.ok(!rows || header+(rows+2)*rowHeight<=height);
    assert.deepEqual(split,{col:199,row:4567});
    const cells=frozenPositions(columns,cols,{x:cols+3,tx:-35},width,marker);
    cells.forEach(([x,left,w])=>assert.ok(x>=0 && left<width && w===columns[x].width));
  }
  assert.equal(count,384);
});
function frozen(content=()=>({displayData:'Example'})) {
  const selected=[];
  const props={rows:3,cols:1,columns,width:320,markerWidth:48,headerHeight:36,rowHeight:29,
    viewport:{x:1,tx:-15},physical:view.physical,content,
    store:{settings:{fontName:'Arial',fontSize:13},comments:new Map(),formats:new Map()},
    selection:{rows:glide.CompactSelection.empty(),columns:glide.CompactSelection.empty()},
    select:next=>selected.push(next),menu:()=>{}};
  const el=ui('FrozenRows',props);return {...el,selected};
}
test('Visible freeze targets carry the correct physical row and heading despite hidden gaps',()=>{
  const f=frozen();
  const b=f.all('button').find(n=>n.props['aria-label']==='C4 Example');
  assert.ok(b);b.props.onMouseDown({button:0,preventDefault(){}});
  assert.deepEqual(f.selected[0].current.cell,[1,1]);
  assert.deepEqual(view.toWorksheet(f.selected[0]).current.cell,[2,3]);
});
test('A frozen cell keeps the side on which the worksheet draws it',()=>{
  const align=cell=>frozen(()=>cell).all('button').find(n=>n.props['aria-label']==='C4 45').props.style.textAlign;
  assert.equal(align({kind:glide.GridCellKind.Number,displayData:'45'}),'left');
  assert.equal(align({kind:glide.GridCellKind.Text,displayData:'45'}),'left');
  assert.equal(align({kind:glide.GridCellKind.Number,displayData:'45',contentAlign:'right'}),'right');
});
test('An assistive click without mousedown can choose a frozen cell',()=>{
  const f=frozen(), b=f.all('button').find(n=>n.props['aria-label']==='C4 Example');
  b.props.onClick?.({button:0,detail:0,preventDefault(){}});
  assert.equal(f.selected.length,1);assert.deepEqual(f.selected[0].current.cell,[1,1]);
  assert.equal(f.root().props.role,'group');
});
test('Mouse activation selects exactly once',()=>{
  const f=frozen(), b=f.all('button').find(n=>n.props['aria-label']==='C4 Example');
  const e={button:0,detail:1,preventDefault(){}};
  b.props.onMouseDown(e);b.props.onClick?.(e);
  assert.equal(f.selected.length,1);
});
test('Sort explains each kind of hiding, and waits while a row that would take part is hidden',()=>{
  const two='Rows 1 and 3 are hidden, so this block cannot be sorted.', one='Row 3 is hidden, so this block cannot be sorted.';
  const f=ui('WorksheetDialog',{request:{...request,command:'sort',sortScope:{blocked:two,blockedBelow:one,hiddenColumns:2,hiddenBeside:['F'],hiddenRows:true}}});
  const note=()=>f.all('p').find(el=>el.props.id==='worksheet-explanation').children.flat().join('');
  const set=(name,checked)=>{f.all('input').find(el=>el.props.name===name).props.onChange({currentTarget:{checked}});f.mount();};
  const blocked=()=>f.all('button').at(-1).props.disabled;
  const submit=()=>f.all('form')[0].props.onSubmit({preventDefault(){}});
  assert.equal(note(),one);
  assert.equal(blocked(),true);submit();assert.deepEqual(f.out,[]);
  set('header',false);assert.equal(note(),two);assert.equal(blocked(),true);submit();assert.deepEqual(f.out,[]);
  assert.equal(f.all('input').length,1);

  const ready=ui('WorksheetDialog',{request:{...request,command:'sort',sortScope:{blocked:'Row 1 is hidden.',blockedBelow:'',hiddenColumns:2,hiddenBeside:[],hiddenRows:true}}});
  assert.equal(ready.all('p').find(el=>el.props.id==='worksheet-explanation').children.flat().join(''),'Sort the selected cells in place. '+
    'Columns outside this block stay in their current order. Hidden columns in this block move with their rows. Hidden rows stay in place.');
  assert.equal(ready.all('button').at(-1).props.disabled,false);
  ready.all('form')[0].props.onSubmit({preventDefault(){}});
  assert.deepEqual(ready.out,[{header:true,keys:[{key:0,descending:false}]}]);
});
test('Sort names the hidden columns it leaves behind, the first three when there are many',()=>{
  const note=hiddenBeside=>ui('WorksheetDialog',{request:{...request,command:'sort',sortScope:{blocked:'',blockedBelow:'',hiddenColumns:0,hiddenBeside,hiddenRows:false}}})
    .all('p').find(el=>el.props.id==='worksheet-explanation').children.flat().join('');
  const stays='Columns outside this block stay in their current order.';
  assert.ok(note([]).trim().endsWith(stays));
  assert.ok(note(['A']).includes(stays));
  assert.match(note(['A']),/ Column A is hidden and outside this block, so its values will not move with the rows\. To include it, cancel, unhide it, and select it with the others\./);
  assert.match(note(['A','G']),/ Columns A and G are hidden and outside this block, so their values will not move with the rows\. To include them, cancel, unhide them, and select them with the others\./);
  assert.match(note(['A','G','H']),/ Columns A, G and H are hidden /);
  assert.match(note(['A','G','H','I','AA']),/ Columns A, G, H and 2 more are hidden /);
});
test('Cut across a manual gap describes the extra rows and focuses Cancel first',()=>{
  const f=ui('HiddenPasteDialog',{address:'A1:A3',cut:true});
  assert.equal(f.focus[1],'button');
  assert.match(f.all('p')[0].children.join(''),/A1:A3.*hidden/);
  assert.deepEqual(f.all('button').map(el=>el.children[0]),['Cancel','Cut']);
});
