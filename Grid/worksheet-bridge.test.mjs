// Headless integration checks. Bundle the same worksheet entry as the app, in
// memory only. Render its callbacks with a minimal hook host and the installed
// Glide types and editor providers. No browser, pasteboard or provider calls.
// Mouse routing and layout still need the macOS WebKit grid selection suite.
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {fileURLToPath} from 'node:url';
import {build} from 'esbuild';
import * as Glide from '@glideapps/glide-data-grid';

const bundle=await build({
  absWorkingDir:fileURLToPath(new URL('.',import.meta.url)),entryPoints:['main.tsx'],
  bundle:true,write:false,format:'cjs',platform:'node',target:'es2022',loader:{'.css':'empty'},
  plugins:[{name:'worksheet-tests',setup(builder) {
    builder.onResolve({filter:/^(react|react-dom\/client|@glideapps\/glide-data-grid|\.\/toolbar)$/},
      ({path})=>({path,external:true}));
  }}]
});
const run=new Function('require','window','document','ResizeObserver','setTimeout','HTMLElement','requestAnimationFrame',
  bundle.outputFiles[0].text);

function worksheet() {
  const slots=[], messages=[];
  let index, effects, app, tree;
  function state(value) {
    const i=index++;
    if (!(i in slots)) slots[i]=value;
    return [slots[i],next=>{ slots[i]=typeof next==='function'?next(slots[i]):next; }];
  }
  const effect=fn=>effects.push(fn);
  const react={
    createElement:(type,props,...children)=>({type,props:props??{},children}),
    useState:state,useRef:initial=>state({current:initial})[0],useEffect:effect,useLayoutEffect:effect,
    useMemo:fn=>fn(),useCallback:fn=>fn
  };
  const modules={
    react, 'react-dom/client':{createRoot:()=>({render:({type})=>{app=type;}})},
    '@glideapps/glide-data-grid':Glide,'./toolbar':{Toolbar:'Toolbar'}
  };
  const window={addEventListener(){},webkit:{messageHandlers:{statsDirectGrid:{postMessage:m=>messages.push(m)}}}};
  const document={getElementById(){},addEventListener(){}};
  run(name=>modules[name],window,document,class {},()=>0,class {},fn=>fn());
  function render() {
    index=0;effects=[];tree=app();
    for(const effect of effects) effect();
  }
  function find(predicate,node=tree) {
    if (!node?.type) return;
    if (predicate(node)) return node.props;
    for (const child of node.children.flat()) {
      const match=find(predicate,child);
      if (match) return match;
    }
  }
  const api=()=>window.statsDirectGrid;
  const grid=()=>find(({type})=>type===Glide.DataEditorCore);
  function select(x,y,width=1,height=1) {
    api().selectCells({x,y,width,height});
    render();
  }
  // Simulate double-click (no initial keystroke). The real navigation wrapper
  // installed by main.tsx registers its finish callback at mount.
  function edit(x,y) {
    const d=grid(), cell=d.getCellContent([x,y]), finish=[];
    const editor=d.provideEditor(cell).editor;
    const start=effects.length;
    const node=editor({value:cell,onChange:()=>{},onFinishedEditing:(value,movement)=>{
      finish.push([value,movement]);
      if (value) d.onCellsEdited([{location:[x,y],value}]);
    }});
    for (const effect of effects.slice(start)) effect();
    return {finish,type:text=>node.children[0].props.onChange({...cell,data:text})};
  }
  render();
  api().applyWorkbook({name:'Example',sheets:[{name:'Data',rows:100,columns:4,headerRow:true,
    cells:[0,1,2].flatMap(row=>[0,1,2].map(col=>({row,col,kind:'text',text:'ABC'[col]+(row+1)}))),
    hiddenSpans:[{first:1,last:1},{columns:true,first:1,last:1}]}]});
  render();
  const text=()=>api().csvData().split(/\r?\n/).map(row=>row.split(','));
  const command=(action,options,token)=>api().worksheetCommand(action,options,token);
  return {api,grid,select,render,find,edit,messages,text,command};
}

for (const method of ['analysisSource','startWorksheetRangePick']) {
  test('an unchanged editor closes before '+method+' without a dirty edit',()=>{
    const w=worksheet();
    w.select(2,2);
    const editor=w.edit(1,1);
    assert.ok(!w.messages.some(m=>m.action==='cellValueEditing' && m.pending));
    w.api()[method]({token:'histogram'});
    assert.deepEqual(editor.finish,[[undefined,[0,0]]]);
    assert.equal(w.api().isWorkbookEdited(),false);
    assert.equal(w.text()[2][2],'C3');
  });
}
test('a typed editor commits once to the physical coordinate before range picking',()=>{
  const w=worksheet();
  w.select(2,2);
  const editor=w.edit(1,1);
  editor.type('typed');
  w.api().startWorksheetRangePick({token:'histogram'});
  w.api().finishValueEdit();
  assert.equal(editor.finish.length,1);
  assert.equal(w.text()[2][2],'typed');
  assert.equal(w.text()[1][1],'B2');
  w.api().undo();
  assert.equal(w.text()[2][2],'C3');
});
test('copy omits hidden cells, physical paste prompts before crossing them',()=>{
  const w=worksheet();
  w.select(0,0,3,3);
  const text=w.api().copyText();
  assert.equal(text,'A1\tC1\nA3\tC3');
  w.api().pasteText(text);
  w.render();
  const dialog=w.find(({type})=>type?.name==='HiddenPasteDialog');
  assert.equal(dialog.address,'A1:B2');
  assert.equal(w.text()[1][1],'B2');
  dialog.finish(true);
  assert.equal(w.text()[1][1],'C3');
  w.api().undo();
  assert.equal(w.text()[1][1],'B2');
});
test('stale and cancelled hidden-destination approval do not apply the paste',()=>{
  for (const stale of [false,true]) {
    const w=worksheet();
    w.select(0,0);
    w.api().pasteText('new\tnew');
    w.render();
    const dialog=w.find(({type})=>type?.name==='HiddenPasteDialog');
    if (stale) w.select(2,2);
    dialog.finish(stale);
    assert.equal(w.api().isWorkbookEdited(),false);
  }
});
test('hide and undo both notify the host before announcing changed data',()=>{
  const w=worksheet();
  w.select(2,2);
  const start=w.messages.length;
  assert.ok(w.command('hideRows').changed);
  w.api().undo();
  assert.deepEqual(w.messages.slice(start).map(m=>m.action),
    ['worksheetVisibilityChanged','changed','worksheetVisibilityChanged','changed']);
});
