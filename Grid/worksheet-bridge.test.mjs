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
  const listeners={};
  const document={getElementById(){},addEventListener(name,fn){listeners[name]=fn;}};
  const dispatchPaste=()=>listeners.paste({target:{matches:()=>false},clipboardData:{types:['text/plain'],getData:()=> 'unexpected'}, preventDefault(){},stopImmediatePropagation(){}});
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
  return {dispatchPaste,api,grid,select,render,find,edit,messages,text,command};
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
test('Describe uses the current column for a cursor and retains an explicit block',()=>{
  const w=worksheet();
  w.select(2,2);
  assert.ok(w.command('describe').ok);
  w.render();
  assert.equal(w.api().aiWorksheetState().label,'C:C');
  w.select(0,0,3,3);
  assert.ok(w.command('describe').ok);
  w.render();
  assert.equal(w.api().aiWorksheetState().label,'A1:C3');
});
test('Copy R needs a selection and sends only visible rows and columns to the local host',()=>{
  const w=worksheet();
  w.select(2,2);
  assert.equal(w.command('copyR').ok,false);
  w.select(0,0,3,3);
  const {ok,data}=w.command('copyR');
  assert.ok(ok);
  assert.deepEqual(data.names,['A1','C1']);
  assert.deepEqual(data.columns.map(c=>c.values),[['A3'],['C3']]);
  assert.equal(data.rangeAll,'A1,C1,A3,C3');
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


const openSort=()=>{
  const w=worksheet();
  w.select(0,0,3,3);
  assert.equal(w.command('sort').dialog,true);w.render();
  const dialog=w.find(({type})=>type?.name==='WorksheetDialog');
  assert.equal(dialog.request.address,'A1:C3');
  return {w,dialog};
};

for(const command of ['paste','clear','cut','copy','selectAll']) test('Sheet Edit menu ' + command + ' is suspended with Sort open and a button focused',()=>{
  const {w,dialog}=openSort(), before=w.api().copyText();
  w.api().editCommand(command,'unexpected');
  w.render();
  assert.equal(w.api().copyText(),before);
  assert.equal(w.api().isWorkbookEdited(),false);
  assert.ok(!w.messages.some(m=>m.action==='copy'||m.action==='cut'));
  assert.equal(dialog.finish(), '');
});
test('No indirect clipboard write via document paste on a modal button',()=>{
  const {w}=openSort();
  w.dispatchPaste();
  assert.equal(w.text()[0][0],'A1');
});
test('Hidden-destination Cancel cannot be bypassed via a second Edit Paste',()=>{
  const w=worksheet();
  w.select(0,0);
  w.api().pasteText('A\tB');
  w.render();
  const dialog=w.find(({type})=>type?.name==='HiddenPasteDialog');
  assert.ok(dialog);
  w.api().editCommand('paste','unexpected');
  dialog.finish(false);
  assert.equal(w.text()[0][0],'A1');
});
test('A late plain paste cannot land behind Sort',()=>{
  const {w}=openSort();
  w.api().pasteText('unexpected');
  assert.equal(w.text()[0][0],'A1');
});
test('Inspection while Sort is open leaves the original submit token intact',()=>{
  const {w,dialog}=openSort();
  const inspected=w.command('inspect');
  assert.equal(dialog.finish({keys:[{key:0,descending:true}],header:false}),'');
  assert.equal(inspected.ok,false);
});
test('Freeze is suspended behind Sort',()=>{
  const w=worksheet();w.select(2,2,2,2);assert.equal(w.command("sort").dialog,true);w.render();
  assert.equal(w.command('freezePanes').ok,false);
  assert.equal(w.api().isWorkbookEdited(),false);
});
test('Edit Undo cannot remove the previous edit while Sort is open',()=>{
  const w=worksheet(); w.select(0,0); w.api().pasteText('A1a'); w.render();
  w.select(0,0,3,3); assert.equal(w.command('sort').ok,true); w.render();
  w.api().editCommand('undo');
  assert.equal(w.text()[0][0],'A1a');
});
test('Keyboard Cancel restores grid focus after modal unmount',()=>{
  const {w,dialog}=openSort();
  const log=[];
  let inert=true;
  w.grid().ref.current={focus:()=>{if (!inert) log.push('focus');}};
  dialog.finish();
  inert=false;w.render();
  assert.deepEqual(log,['focus']);
});
test('Shift F10 context on a hidden-gap cell uses the physical selection',async()=>{
  const w=worksheet(); w.select(2,2);
  const commands=w.find(n=>n.props.className==='canvas');
  const log=[];
  commands.ref.current={getBoundingClientRect(){return {top:10,left:3,bottom:140,right:222};}};
  w.grid().ref.current={getBounds(x,y){log.push([x,y]);return {x:196,y:73};}};
  commands.onKeyDownCapture({nativeEvent:{},key:'F10',shiftKey:true,preventDefault(){},stopPropagation(){}});
  await Promise.resolve();
  assert.deepEqual(log,[[1,1]]);
  const context=w.messages.find(m=>m.action==='gridContextMenu');
  assert.deepEqual(context.cell,{col:2,row:2});
  assert.deepEqual([context.x,context.y],[204,81]);
});
test('After cancelling a modal, Edit Paste anywhere outside the gaps still works',()=>{
  const {w,dialog}=openSort();dialog.finish();w.render();
  w.api().editCommand('paste','new');
  assert.equal(w.text()[0][0],'new');
});
test('After a guarded failed command, Sort submit changes only selected visible cells',()=>{
  const {w,dialog}=openSort();w.command('inspect');
  assert.equal(dialog.finish({keys:[{key:0,descending:true}],header:false}),'');
  assert.deepEqual(w.text().slice(0,3).map(row=>row.slice(0,3)),[['A3','B1','C3'],['A2','B2','C2'],['A1','B3','C1']]);
});
test('Native menu state disables sheet commands for an open modal and restores them on cancel',()=>{
  for(const hide of [false,true]){
    const w=worksheet();
    const flag=()=>w.messages.findLast(m=>m.action==='worksheetState')?.dialogOpen;
    w.select(0,0,3,3);assert.ok(!flag());
    if (hide) w.api().pasteText('1\t2');
    else w.command('sort');
    w.render();
    const dialog=w.find(({type})=>type?.name===(hide?'HiddenPasteDialog':'WorksheetDialog'));
    assert.equal(flag(),true);
    dialog.finish();w.render();assert.equal(flag(),false);
  }
});
test('After a gap the formula label can announce a physical address',()=>{
  const w=worksheet(); w.select(2,2);
  const label=w.find(({props})=>props.htmlFor==='cellValue');
  assert.equal(label['aria-live'],'polite');
  assert.equal(w.find(({props})=>props.id==='cellValue')['aria-label'],'Value of cell C3');
});
test('Shift F10 anchors on a scrolled frozen row instead of the header',async()=>{
  const w=worksheet();
  w.select(0,3);
  assert.equal(w.command('freezePanes').changed,true);w.render();
  w.grid().onVisibleRegionChanged({x:0,y:55,width:4,height:8},0,0);w.render();
  w.select(2,2);
  const commands=w.find(n=>n.props.className==='canvas');
  commands.ref.current={clientTop:1,getBoundingClientRect(){return {top:10,left:3,bottom:180,right:222};}};
  w.grid().ref.current={getBounds(x,y){return {x:135,y:-1295};}};
  commands.onKeyDownCapture({nativeEvent:{},key:'F10',shiftKey:true,preventDefault(){},stopPropagation(){}});
  await Promise.resolve();
  const context=w.messages.find(m=>m.action==='gridContextMenu');
  assert.deepEqual(context.cell,{col:2,row:2});
  assert.equal(context.y,10+1+w.grid().headerHeight+w.grid().rowHeight+8);
});

for (const stage of ['Undo','Redo']) test(stage+' changing worksheets at the same index clears the old cell selection',()=>{
  const w=worksheet();
  w.api().applyWorkbook({name:'Same dimensions',sheets:[{name:'Study',columns:8,rows:100,cells:[]}]});
  w.render();
  assert.equal(w.command('insertSheet').changed,true);
  w.render();
  if (stage==='Redo') {w.api().undo();w.render();}
  w.select(2,2);
  assert.deepEqual(w.grid().gridSelection.current.cell,[2,2]);
  if (stage==='Undo') w.api().undo(); else w.api().redo();
  w.render();
  assert.equal(w.command('inspect').sheet,stage==='Undo'?'Study':'Sheet 1');
  assert.equal(w.grid().gridSelection.current,undefined);
  assert.equal(w.command('inspect').hasSelection,false);
});
test('Undo within a single unhidden sheet retains the selected cell',()=>{
  const w=worksheet();
  w.api().applyWorkbook({name:'One sheet',sheets:[{name:'Study',columns:8,rows:100,cells:[]}]});
  w.render();w.select(2,2);
  w.api().pasteText('example');w.render();
  w.api().undo();w.render();
  assert.deepEqual(w.grid().gridSelection.current.cell,[2,2]);
});
