// Headless integration checks. Bundle the same worksheet entry as the app, in
// memory only. Render its callbacks with a minimal hook host and the installed
// Glide types and editor providers. No browser, pasteboard or provider calls.
// Mouse routing and layout still need the macOS WebKit grid selection suite.
import {standIn} from './session-stand-in.mjs';
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {fileURLToPath} from 'node:url';
import {build} from 'esbuild';
import * as Glide from '@glideapps/glide-data-grid';

const bundle=await build({
  absWorkingDir:fileURLToPath(new URL('.',import.meta.url)),entryPoints:['main.tsx'],
  bundle:true,write:false,format:'cjs',platform:'node',target:'es2022',loader:{'.css':'empty'},
  plugins:[{name:'worksheet-tests',setup(builder) {
    builder.onResolve({filter:/^(react|react-dom|react-dom\/client|@glideapps\/glide-data-grid|\.\/toolbar)$/},
      ({path})=>({path,external:true}));
  }}]
});
const run=new Function('require','window','document','ResizeObserver','setTimeout','HTMLElement','requestAnimationFrame',
  bundle.outputFiles[0].text);

function worksheet({hiddenRow=true}={}) {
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
    react, 'react-dom':{flushSync:run=>run()}, 'react-dom/client':{createRoot:()=>({render:({type})=>{app=type;}})},
    '@glideapps/glide-data-grid':Glide,'./toolbar':{Toolbar:'Toolbar'}
  };
  const window={addEventListener(){},webkit:{messageHandlers:{statsDirectGrid:{postMessage:m=>messages.push(m)}}}};
  const listeners={};
  const document={getElementById(){},addEventListener(name,fn){listeners[name]=fn;}};
  const dispatchPaste=()=>listeners.paste({target:{matches:()=>false},clipboardData:{types:['text/plain'],getData:()=> 'unexpected'}, preventDefault(){},stopImmediatePropagation(){}});
  run(name=>modules[name],window,document,class {observe(){} disconnect(){}},()=>0,class {},fn=>fn());
  function render() {
    index=0;effects=[];tree=app();
    for(const effect of effects) effect();
  }
  function find(predicate,node=tree) {
    if (!node?.type) return;
    if (predicate(node)) return node.props;
    for (const child of node.children.flat()) {
      if (child == null) continue;
      const match=find(predicate,child);
      if (match) return match;
    }
  }
  // The text of the first element that fits.
  function textOf(predicate,node=tree) {
    if (!node?.type) return;
    if (predicate(node)) return node.children.flat(Infinity).filter(child=>['string','number'].includes(typeof child)).join('');
    for (const child of node.children.flat()) {
      const match=child == null ? undefined : textOf(predicate,child);
      if (match !== undefined) return match;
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
    hiddenSpans:[...hiddenRow?[{first:1,last:1}]:[],{columns:true,first:1,last:1}]}]});
  render();
  const text=()=>api().csvData().split(/\r?\n/).map(row=>row.split(','));
  const command=(action,options,token)=>api().worksheetCommand(action,options,token);
  return {dispatchPaste,api,grid,select,render,find,textOf,edit,messages,text,command,document};
}

test('a secondary click takes the physical column or selected range only for the live picker',async()=>{
  const w=worksheet({hiddenRow:false});
  w.api().selectColumns([[0,1]]);w.render();
  function start(token) {
    w.api().startWorksheetRangePick({token,steps:[{key:'response',label:'Events',max:1}],selectionOnly:true,advanceOnPick:true});
    w.render();
    const picker=w.find(n=>n.props.request?.token===token && n.props.confirm);
    assert.equal(picker.selectionLabel,'');
    picker.confirm.current=()=>picker.finish({source:picker.readSource()});
  }
  const event={preventDefault(){}};
  const replies=()=>w.messages.filter(m=>m.action==='worksheetRangesPicked');
  start('first');
  // The second visible heading is physical C, because column B is hidden.
  const previous=w.grid();
  previous.onHeaderContextMenu(1,event);
  previous.onHeaderContextMenu(1,event);
  assert.equal(replies().length,1);
  assert.deepEqual(replies()[0].source.selection,[2]);
  assert.ok(replies()[0].advance);
  w.render();
  start('next');
  w.select(2,1,1,2);
  w.grid().onCellContextMenu([0,2],event);
  await Promise.resolve();w.render();
  assert.equal(replies().length,1);
  w.grid().onCellContextMenu([1,2],event);
  assert.equal(replies().length,2);
  assert.equal(replies()[1].token,'next');
  assert.deepEqual(replies()[1].source.selection,[2]);
  assert.deepEqual(replies()[1].source.range,{first:2,last:3});
});

test('a repeated secondary click cannot answer two successive analysis questions', () => {
  const w=worksheet({hiddenRow:false}), event={preventDefault(){}};
  const picks=()=>w.messages.filter(m=>m.action==='worksheetRangesPicked').map(m=>m.source.selection);
  function ask(token,continuing) {
    w.api().startWorksheetRangePick({token,steps:[{key:token,label:token,max:1}],selectionOnly:true,
      advanceOnPick:true,continuing,doubleClickMS:10000});
    w.render();
    const picker=w.find(n=>n.props.request?.token===token && n.props.confirm);
    picker.confirm.current=()=>picker.finish({source:picker.readSource()});
  }
  ask('response',false);
  w.grid().onHeaderContextMenu(0,event);
  w.render();
  w.grid().onHeaderContextMenu(0,event);
  ask('exposure',true);
  w.grid().onHeaderContextMenu(0,event);
  assert.deepEqual(picks(),[[0]]);
  w.grid().onHeaderContextMenu(1,event);
  assert.deepEqual(picks(),[[0],[2]]);
  w.render();
  ask('another analysis',false);
  w.grid().onHeaderContextMenu(1,event);
  assert.deepEqual(picks(),[[0],[2],[2]]);
});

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
for (const method of ['analysisSource','columnValues']) {
  test('an entry stays open while '+method+' reads the worksheet beside it',()=>{
    const w=worksheet();
    w.select(2,2);
    const editor=w.edit(1,1);
    editor.type('typed');
    if (method==='analysisSource') w.api().analysisSource(true); else w.api().columnValues({columns:[2],first:2,last:3},true);
    assert.deepEqual(editor.finish,[]);
    assert.equal(w.text()[2][2],'C3');
    w.api().analysisSource();
    assert.equal(editor.finish.length,1);
    assert.equal(w.text()[2][2],'typed');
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
test('A number cell takes what is typed, in the grid and in the line above it, as one Undo step',()=>{
  const w=worksheet();
  w.api().applyWorkbook({name:'Numbers',sheets:[{name:'Data',rows:3,columns:2,headerRow:false,cells:[{row:0,col:0,text:'9',kind:'number'},{row:1,col:0,text:'0.11',kind:'number'}],
    styles:[{row:1,col:0,numberFormat:'0%'}]}]});
  w.render();
  const cell=(x,y)=>w.grid().getCellContent([x,y]);
  assert.deepEqual([[0,0],[0,1],[1,0]].map(([x,y])=>[cell(x,y).kind,cell(x,y).data,cell(x,y).displayData]),
    [[Glide.GridCellKind.Text,'9','9'],[Glide.GridCellKind.Text,'11%','11%'],[Glide.GridCellKind.Text,'','']]);
  const inGrid=(y,text)=>{const editor=w.edit(0,y);editor.type(text);w.api().finishValueEdit();};
  const above=(y,text)=>{w.select(0,y);w.find(n=>n.props.id==='cellValue').onChange({currentTarget:{value:text}});w.api().finishValueEdit();};
  for (const type of [inGrid,above]) for (const [y,text,value,before] of [[0,'NA','NA','9'],[0,'2026-03-09','2026-03-09','9'],[0,'6%','6%','9'],[0,'1,234.5','1234.5','9'],[1,'6%','6%','11%'],[1,'6','6%','11%'],[1,'NA','NA','11%']]) {
    type(y,text);w.render();
    assert.equal(cell(0,y).data,value);
    w.api().undo();w.render();
    assert.equal(cell(0,y).data,before);
  }
});
test('The cell editor and the line above say how a number typed in a percentage cell is read',()=>{
  const w=worksheet();
  w.api().applyWorkbook({name:'Shares',sheets:[{name:'Data',rows:3,columns:2,headerRow:false,cells:[{row:0,col:0,text:'0.11',kind:'number'}],
    styles:[{row:0,col:0,numberFormat:'0%'}]}]});
  w.render();
  const cell=y=>w.grid().getCellContent([0,y]);
  const shows=(text,typed,y=0)=>w.grid().provideEditor(cell(y)).editor({value:{...cell(y),data:text},initialValue:typed,onChange(){},onFinishedEditing(){}}).props.className;
  assert.equal(shows('0.4','0'),'percent-entry');
  for (const text of ['','-','6%','NA']) assert.equal(shows(text,text),undefined);
  assert.equal(shows('11%'),undefined);assert.equal(shows('0.4','0',1),undefined);
  const hint=()=>w.textOf(n=>n.props.id==='cell-hint');
  w.select(0,0);assert.equal(hint(),'Return moves down');
  w.find(n=>n.props.id==='cellValue').onChange({currentTarget:{value:'0.4'}});w.render();
  assert.equal(hint(),'Stored as 0.4%');
  w.api().finishValueEdit();w.render();
  assert.equal(hint(),'Return moves down');assert.equal(cell(0).data,'0.4%');
});
test('Copy preserves manually hidden rows and columns and asks before replacing hidden cells',()=>{
  const w=worksheet();
  w.select(0,0,3,3);
  const text=w.api().copyText();
  assert.equal(text,'A1\tB1\tC1\nA2\tB2\tC2\nA3\tB3\tC3');
  w.api().pasteText(text.replace('B2','Changed'));
  w.render();
  const dialog=w.find(({type})=>type?.name==='HiddenPasteDialog');
  assert.equal(dialog.address,'A1:C3');
  assert.equal(w.text()[1][1],'B2');
  dialog.finish(true);
  assert.equal(w.text()[1][1],'Changed');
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
  assert.deepEqual([data.rangeAll,data.hiddenLeftOut],['A1:C3',"Row 2 and column B are hidden in the worksheet and left out, as in StatsDirect's analyses."]);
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


test('Sort waits while a row of the block is hidden, then keeps hidden IDs with their records',()=>{
  const w=worksheet(), before=w.text(), options={keys:[{key:0,descending:true}],header:true};
  const open=()=>{
    w.select(0,0,3,3);
    assert.equal(w.command('sort').dialog,true);w.render();
    return w.find(({type})=>type?.name==='WorksheetDialog');
  };
  const waiting=open(), note='Row 2 is hidden, so this block cannot be sorted. To show it, cancel, choose Unhide under Row in the Worksheet menu, then sort again.';
  assert.equal(waiting.request.address,'A1:C3');
  assert.deepEqual(waiting.request.sortScope,{blocked:note,blockedBelow:note,hiddenColumns:1,hiddenBeside:[],hiddenRows:true});
  assert.deepEqual(waiting.request.columns.map(c=>c.index),[0,2]);
  assert.equal(waiting.finish({...options,confirmed:true}),note);
  assert.deepEqual(w.text(),before);
  waiting.finish();w.render();
  assert.equal(w.command('unhideRows').ok,true);w.render();
  assert.equal(w.command('inspect').address,'A1:C3','the block stays selected, so that Sort can follow');
  w.messages.length=0;
  const dialog=open();
  assert.deepEqual(dialog.request.sortScope,{blocked:'',blockedBelow:'',hiddenColumns:1,hiddenBeside:[],hiddenRows:false});
  assert.equal(dialog.finish(options),'');w.render();
  const sorted=[['A1','B1','C1'],['A3','B3','C3'],['A2','B2','C2']];
  assert.deepEqual(w.text().slice(0,3).map(row=>row.slice(0,3)),sorted);
  w.api().undo();w.render();assert.deepEqual(w.text(),before);
  w.api().redo();w.render();assert.deepEqual(w.text().slice(0,3).map(row=>row.slice(0,3)),sorted);
  assert.equal(retired(w),0);
});
test('Sort names a hidden column beside the block, which it leaves in place',()=>{
  const w=worksheet({hiddenRow:false});w.select(2,0,1,3);
  assert.equal(w.command('sort').dialog,true);w.render();
  const dialog=w.find(({type})=>type?.name==='WorksheetDialog');
  assert.deepEqual(dialog.request.sortScope.hiddenBeside,['B']);
  assert.equal(dialog.request.sortScope.hiddenColumns,0);
  assert.equal(dialog.finish({keys:[{key:2,descending:true}],header:true}),'');w.render();
  assert.deepEqual(w.text().slice(0,3).map(row=>row.slice(0,3)),[['A1','B1','C1'],['A2','B2','C3'],['A3','B3','C2']]);
});
test('a locked worksheet says so below the grid, and how to unlock it',()=>{
  const note=w=>w.find(n=>n.props.className==='formula-note' && String(n.children[0]).startsWith('This worksheet is locked')) &&
    w.textOf(n=>n.props.className==='formula-note' && String(n.children[0]).startsWith('This worksheet is locked'));
  const w=worksheet();
  assert.equal(note(w),undefined);
  assert.ok(w.command('lockSheet').ok);w.render();
  assert.equal(note(w),'This worksheet is locked, so its cells cannot be changed. To edit it, turn off Lock Sheet in the Worksheet menu.');
  assert.ok(w.command('lockSheet').ok);w.render();
  assert.equal(note(w),undefined);
  const file=book({locked:true,lockProtected:true});
  assert.equal(note(file),'This worksheet is locked, so its cells cannot be changed. It has a password. To edit it, unlock it in Excel.');
});
test('Cut over a manual gap needs explicit approval before the clipboard request and again waits for success',()=>{
 const w=worksheet();w.select(0,0,1,3);
 for(const approved of [false,true]) {
  w.api().editCommand('cut');w.render();
  const d=w.find(({type})=>type?.name==='HiddenPasteDialog');
  assert.equal(d.cut,true);
  assert.ok(!w.messages.some(m=>m.action==='cut'));
  d.finish(approved);w.render();
  assert.equal(w.text()[1][0],'A2');
 }
 const request=w.messages.find(m=>m.action==='cut');
 assert.equal(request.text,'A1\nA2\nA3');
 w.api().completeCut(request.token,true);w.render();
 assert.deepEqual(w.text().slice(0,3).map(row=>row[0]),['','','']);
 w.api().undo();w.render();assert.equal(w.text()[1][0],'A2');
});
test('Two cells tiled over four rows wait for the full hidden destination and undo together',()=>{
 const w=worksheet();w.select(0,0,1,4);
 w.api().pasteText('value 1\nvalue 2');w.render();
 const d=w.find(({type})=>type?.name==='HiddenPasteDialog');
 assert.equal(d.address,'A1:A4');assert.equal(w.text()[1][0],'A2');
 d.finish(true);w.render();assert.deepEqual(w.text().slice(0,4).map(r=>r[0]),['value 1','value 2','value 1','value 2']);
 w.api().undo();w.render();assert.equal(w.text()[1][0],'A2');assert.equal(w.text()[2][0],'A3');
});
const openSort=(hiddenRow=false)=>{
  const w=worksheet({hiddenRow});
  w.select(0,0,1,3);
  assert.equal(w.command('sort').dialog,true);w.render();
  const dialog=w.find(({type})=>type?.name==='WorksheetDialog');
  assert.equal(dialog.request.address,'A1:A3');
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
  w.select(0,0,1,3); assert.equal(w.command('sort').ok,true); w.render();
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
  const {w,dialog}=openSort(true);dialog.finish();w.render();
  w.api().editCommand('paste','new');w.render();
  const pending=w.find(({type})=>type?.name==='HiddenPasteDialog');
  assert.equal(pending.address,'A1:A3');
  pending.finish(false);w.render();assert.equal(w.text()[0][0],'A1');
  w.select(0,0,1,1);
  w.api().editCommand('paste','new');
  assert.equal(w.text()[0][0],'new');
});
test('After a guarded failed command, Sort changes only selected columns',()=>{
  const {w,dialog}=openSort();w.command('inspect');
  assert.equal(dialog.finish({keys:[{key:0,descending:true}],header:false}),'');
  assert.deepEqual(w.text().slice(0,3).map(row=>row.slice(0,3)),[['A3','B1','C1'],['A2','B2','C2'],['A1','B3','C3']]);
});
test('Native menu state disables sheet commands for an open modal and restores them on cancel',()=>{
  for(const hide of [false,true]){
    const w=worksheet();
    const flag=()=>w.messages.findLast(m=>m.action==='worksheetState')?.dialogOpen;
    w.select(0,0,hide?3:1,3);assert.ok(!flag());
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
test('Undo keeps the selected cell beside hidden rows, and lets go of it when the hidden rows change',()=>{
  const w=worksheet(), cell=()=>w.grid().gridSelection.current?.cell;
  w.select(2,2);
  w.api().pasteText('example');w.render();
  assert.equal(w.text()[2][2],'example');
  for (const step of ['undo','redo']) {
    w.api()[step]();w.render();
    assert.deepEqual(cell(),[1,1]);
    assert.equal(w.grid().getCellContent([1,1]).data,step==='undo'?'C3':'example');
  }
  w.select(0,0,1,3);w.command('unhideRows');w.render();w.select(2,2);
  w.api().undo();w.render();
  assert.equal(cell(),undefined);
});

// Pending validation must never race a later worksheet edit.
const wbook=(flags={})=>({name:'A.xlsx',id:'source',sheets:['One','Two','Three'].map((name,i)=>({
  name,columns:5,rows:100,headerRow:true,cells:[{col:0,row:0,text:'ID',kind:'text'},{col:0,row:1,text:name,kind:'text'}],...flags[i]}))});
const fresh=(flags={})=>{const w=worksheet();w.api().applyWorkbook(wbook(flags));w.render();w.select(0,1);return w;};
test('Save switches from tabular data to workbook only while the layout needs it',()=>{
 const w=worksheet();
 w.api().applyWorkbook({name:'Study.csv',sheets:[wbook().sheets[0]]});w.render();w.select(0,1);
 const needsLayout=()=>w.messages.findLast(m=>m.action==='worksheetState')?.requiresWorkbook;
 assert.equal(needsLayout(),false);
 assert.ok(w.command('hideRows').changed);w.render();
 assert.equal(needsLayout(),true);
 const exported=w.api().csvSnapshot();
 assert.equal(exported.canSaveDocument,false);
 assert.match(exported.text,/One/); // plain-text exports explicitly include hidden cells
 w.api().undo();w.render();assert.equal(needsLayout(),false);
 assert.ok(w.command('lockSheet').changed);w.render();
 assert.equal(needsLayout(),true);
 assert.ok(w.command('lockSheet').changed);w.render();assert.equal(needsLayout(),false);
});

const request={placement:'FirstColumn',frames:[{columns:1,lengths:[1],cells:[{col:0,row:0,text:'Output',kind:'text'},{col:0,row:1,text:'result',kind:'text'}]}]};
const tab=(w,name)=>{const btn=w.find(n=>n.props.role==='tab'&&n.children[0]===name);assert.ok(btn);btn.onClick();w.render();};
for(const pending of ['inline','value'])test('input in '+pending+' editor during asynchronous reference check stays on A2 and aborts stale analysis',()=>{
 const w=fresh();
 const prepared=w.api().prepareWriteFrames(request);
 if(pending==='inline'){const e=w.edit(0,1);e.type('typed');}
 else{const inp=w.find(n=>n.type==='input'&&n.props['aria-label']?.includes('ell'));if(!inp)throw new Error('No input');inp.onFocus?.();inp.onChange({currentTarget:{value:'typed'}});}
 let err;
 try{w.api().writeFrames({token:prepared.token});}catch(e){err=e.message;}
 w.render();
 const ok=w.api().finishValueEdit();
 w.render();
 assert.equal(ok,true);
 assert.match(err??'',/changed/);
 assert.equal(w.text()[1][0],'typed');
 assert.equal(w.text()[0][0],'ID');
 assert.equal(w.text()[1][1],'');
});
test('changed sheet, changed selection, lock, hide and edits during structural check invalidate commit',()=>{
 for(const mode of ['switch','selection','locked','hidden','edited','other edit','undo']){
  const w=fresh(),pre=w.command('prepareShift',{command:'deleteRow'});
  assert.ok(pre.ok);
  if(mode==='switch')tab(w,'Two');
  if(mode==='selection')w.select(1,1);
  if(mode==='locked')w.command('lockSheet');
  if(mode==='hidden')w.command('hideRows');
  if(mode==='edited')w.api().setCellText({row:4,col:3,text:'other'});
  if(mode==='other edit'){tab(w,'Two');w.api().setCellText({row:4,col:3,text:'other'});tab(w,'One');w.select(0,1);}
  if(mode==='undo'){w.api().setCellText({row:4,col:3,text:'other'});w.api().undo();}
  w.render();
  const res=w.command('deleteRow',{},pre.token);
  assert.ok(!res.ok,mode);
  assert.equal(w.text()[1][0],mode==='switch'?'Two':'One',mode);
 }
});
test('Ctrl+Z and redo across tabs with a hidden row, pending old token and locked owner',()=>{
 const w=fresh();
 w.api().setCellText({row:2,col:0,text:'sheet one'});w.render();
 tab(w,'Two');w.select(0,1);w.api().setCellText({row:2,col:0,text:'sheet two'});w.render();
 w.command('hideRows');w.render();w.command('lockSheet');w.render();
 tab(w,'Three');w.select(0,1);const p=w.command('prepareShift',{command:'deleteRow'});assert.ok(p.ok);
 w.api().editCommand('undo');w.render();
 assert.equal(w.command('inspect').sheet,'Three');
 tab(w,'Two');w.command('lockSheet');w.render();tab(w,'Three');w.api().editCommand('undo');w.render();
 assert.equal(w.command('inspect').sheet,'Two');assert.equal(w.command('inspect').hiddenRows,false);
 w.api().editCommand('undo');w.render();assert.equal(w.text()[2]?.[0]??'','');
 w.api().editCommand('undo');w.render();assert.equal(w.command('inspect').sheet,'One');
 w.api().editCommand('redo');w.render();assert.equal(w.text()[2][0],'sheet one');
 w.api().editCommand('redo');w.render();assert.equal(w.command('inspect').sheet,'Two');assert.equal(w.text()[2][0],'sheet two');
 w.api().editCommand('redo');w.render();assert.equal(w.command('inspect').hiddenRows,true);
 tab(w,'Three');assert.equal(w.command('deleteRow',{},p.token).ok,false);
});
test('ordinary delayed insert without any edit',()=>{
 const w=fresh();const p=w.api().prepareWriteFrames(request);w.api().writeFrames(p);w.render();
 assert.deepEqual(w.text()[1].slice(0,2),['result','One']);
});

// Toolbar Paste goes to AppKit for the text. Simulate that reply arriving
// after another worksheet command or while either editor contains a draft.
function clipboardRequest(w,command) {
  w.find(n=>n.type==='Toolbar').actions.find(a=>a.id===command).run();
  const sent=w.messages.at(-1);
  assert.equal(sent.action,command);
  assert.ok(sent.token);
  return sent.token;
}
for(const editor of ['inline','value']) for(const action of ['paste','cut'])
  test('a delayed '+action+' reply preserves the newer '+editor+' draft in one undo step',()=>{
    const w=fresh(),token=clipboardRequest(w,action);
    if(editor==='inline')w.edit(0,1).type('preserve');
    else w.find(n=>n.props.id==='cellValue').onChange({currentTarget:{value:'preserve'}});
    if(action==='cut')w.api().completeCut(token,true);
    else w.api().gridContextCommand(token,'paste','new');
    w.render();w.api().finishValueEdit();w.render();
    assert.equal(w.text()[1][0],'preserve');
    w.api().undo();w.render();assert.equal(w.text()[1][0],'One');
  });
for(const mode of ['selection','sheet','lock','revision'])
  test('a toolbar paste is cancelled after a change of '+mode,()=>{
    const w=fresh(),token=clipboardRequest(w,'paste');
    if(mode==='selection')w.select(1,1);
    if(mode==='sheet'){tab(w,'Two');w.select(0,1);}
    if(mode==='lock')w.command('lockSheet');
    if(mode==='revision')w.api().setCellText({col:1,row:1,text:'revised'});
    w.render();w.api().gridContextCommand(token,'paste','unexpected');w.render();
    assert.equal(w.text()[1][0],mode==='sheet'?'Two':'One');
    assert.equal(w.text()[1][1],mode==='revision'?'revised':'');
  });
test('an ordinary toolbar paste and cut each complete once and undo normally',()=>{
  const w=fresh(),token=clipboardRequest(w,'paste');
  w.api().gridContextCommand(token,'paste','new');w.render();
  assert.equal(w.text()[1][0],'new');
  w.api().gridContextCommand(token,'paste','again');w.render();
  assert.equal(w.text()[1][0],'new');
  w.api().undo();w.render();assert.equal(w.text()[1][0],'One');
  const cut=clipboardRequest(w,'cut');
  w.api().completeCut(cut,true);w.render();assert.equal(w.text()[1]?.[0]??'','');
  w.api().undo();w.render();assert.equal(w.text()[1][0],'One');
});
test('a toolbar paste token cannot approve a hidden destination',()=>{
  const w=fresh();w.select(1,1);w.command('hideColumns');w.render();w.select(0,1);
  const token=clipboardRequest(w,'paste');
  w.api().gridContextCommand(token,'paste','A\tB');w.render();
  const dialog=w.find(n=>n.type?.name==='HiddenPasteDialog');
  assert.ok(dialog);assert.equal(w.text()[1][1],'');
  dialog.finish(true);w.render();assert.equal(w.text()[1][1],'B');
});
test('a paste of formulas says that it brought the values, from the menu, the toolbar and a right-click, and after the question about hidden cells',async()=>{
  const sheets=[{name:'Data',rows:100,columns:4,headerRow:true,hiddenSpans:[{columns:true,first:1,last:1}],
    cells:[{row:0,col:0,kind:'number',text:'4'},{row:0,col:2,kind:'number',text:'12',formula:'A1*3'},{row:1,col:2,kind:'number',text:'24',formula:'A1*6'}]}];
  const w=calculatedWorksheet(sheets,{hiddenRow:false}), status=()=>w.textOf(({props})=>props.role==='status');
  const settled=async()=>{await globalThis.statsDirectFormulaSession.queue; w.render();};
  w.api().applyWorkbook({name:'Example',sheets,formulaSession:{engine:'csharp',cells:3,formulas:2,held:0}});
  await settled();w.select(2,0,1,2);w.api().editCommand('copy');
  const copy=w.messages.at(-1), said=/^Pasted the values, not the formulas\./;
  assert.equal(copy.action,'copy');assert.equal(copy.text,'12\n24');assert.deepEqual(copy.textCells,{formulas:true});
  w.select(3,9);w.api().editCommand('paste',copy.text,copy.textCells);await settled();
  assert.equal(w.text()[10][3],'24');assert.match(status(),said);
  const token=clipboardRequest(w,'paste');
  w.api().gridContextCommand(token,'paste',copy.text,copy.textCells);await settled();assert.match(status(),said);
  // Identical foreign text gives no information about the cells on the clipboard.
  w.select(3,14);w.api().editCommand('paste',copy.text);await settled();assert.match(status(),/^Pasted data · Undo/);
  assert.deepEqual([w.text()[14][3],w.text()[15][3]],['12','24']);
  // Column B is hidden: the answer to the question must not lose what is known.
  w.select(0,19);w.api().editCommand('paste','12\t24',{formulas:true});await settled();
  const question=w.find(({type})=>type?.name==='HiddenPasteDialog');
  assert.ok(question);question.finish(true);await settled();assert.equal(w.text()[19][0],'12');assert.match(status(),said);
  // Cells without a formula are pasted as before.
  w.select(0,0);w.api().editCommand('copy');const plain=w.messages.at(-1);assert.equal(plain.textCells,undefined);
  w.select(3,29);w.api().editCommand('paste',plain.text);w.render();assert.match(status(),/^Pasted data · Undo/);
});
test('cells copied in Excel arrive whole from the menu, the toolbar and a right-click, and after the question about hidden cells',()=>{
  // The app hands over what Excel shows and, beside it, the cells that the engine read from Excel's own copy.
  const shown='3.14\t5-Jun\r\n', cells=(column,kind,value,format)=>({column,rows:[0],kinds:[kind],values:[value],formats:[format]});
  const excel={excel:{rows:1,columns:2,hiddenRows:[],hiddenColumns:[],formats:['0.00','d-mmm'],cells:[cells(0,1,3.14159,0),cells(1,3,'2025-06-05 00:00:00',1)]}};
  const row=(w,columns,at)=>w.api().columnValues({columns,first:at,last:at}).columns.map(c=>c.kinds[0]+' '+c.values[0]).join(', ');
  const whole='number 3.14159, datetime 2025-06-05';
  const w=worksheet({hiddenRow:false});
  w.select(2,9);w.api().editCommand('paste',shown,excel);w.render();
  assert.equal(row(w,[2,3],10),whole);
  assert.match(w.textOf(({props})=>props.role==='status'),/^Pasted data · Undo/);
  w.api().undo();w.render();assert.equal(row(w,[2,3],10),'blank , blank ');
  const token=clipboardRequest(w,'paste');
  w.api().gridContextCommand(token,'paste',shown,excel);w.render();
  assert.equal(row(w,[2,3],10),whole);
  // Column B is hidden, so the first two cells need a yes: the answer must not lose the cells.
  w.select(0,19);w.api().editCommand('paste',shown,excel);w.render();
  const question=w.find(({type})=>type?.name==='HiddenPasteDialog');
  assert.ok(question);assert.equal(w.text()[19],undefined);
  question.finish(true);w.render();
  assert.deepEqual(w.text()[19].slice(0,2),['3.14159','2025-06-05']);
  // Without Excel's cells the text is pasted, and the worksheet says what is missing.
  w.select(2,29);w.api().editCommand('paste',shown,{excel:null});w.render();
  assert.match(row(w,[2,3],30),/^number 3.14, datetime /);
  assert.match(w.textOf(({props})=>props.role==='status'),/The full values could not be read from Excel/);
});

// Sharing and visible extent at the actual worksheet bridge.
const cell=(col,row,text,kind='text')=>({col,row,text,kind});
const colData= [cell(0,0,'Group'),cell(1,0,'Score'), cell(2,0,'Private Heading'),
  cell(0,1,'Y'),cell(1,1,'10','number'),cell(2,1,'Private C2'),cell(0,2,'N'),cell(1,2,'Secret B3'),
  cell(0,3,'Y'),cell(1,3,'40','number'),cell(0,4,'Y'),cell(1,4,'Secret B5')];
const base={name:'Practice',columns:6,rows:100,headerRow:true,cells:colData};
const hide=[{columns:true,first:2,last:2},{first:2,last:2},{first:4,last:4}];
const book=(first={},other=[])=>{
 const w=worksheet();
 w.api().applyWorkbook({name:'Study',sheets:[{...base,...first},...other]}); w.render();
 w.messages.length=0;
 return w;
};
const read=(w,cols=[0,1],firstRow=2,lastRow=4,scope={})=>w.api().worksheetAIData({columns:cols,firstRow,lastRow},scope);
const filter=(w,header=true)=>{w.select(0,0,2,5);assert.ok(w.command('autoFilter',{column:0,mode:'equals',query:'Y',header}).ok);w.render();};
const retired=w=>w.messages.filter(m=>m.action==='worksheetVisibilityChanged').length;
const retiredFirst=w=>assert.deepEqual(w.messages.filter(m=>['worksheetVisibilityChanged','changed'].includes(m.action)).map(m=>m.action),['worksheetVisibilityChanged','changed']);
const hiddenText=/Secret B[35]|Private Heading|Private C2/;
test('Copy preserves manual rows and hidden columns. Print, R and visible sheet metadata omit both kinds of hidden rows',()=>{
 const w=book({hiddenSpans:[hide[0],hide[2]]});filter(w);retiredFirst(w);
 w.select(0,0,3,5);
 assert.equal(w.api().copyText(),'Group\tScore\tPrivate Heading\nY\t10\tPrivate C2\nY\t40\t\nY\tSecret B5\t');
 assert.doesNotMatch(w.api().printHTML(),hiddenText);assert.match(w.api().printHTML(),/>4<\/th>/);
 assert.doesNotMatch(JSON.stringify(w.api().tutorInfo()),hiddenText);
 const r=w.command('copyR');assert.ok(r.ok);assert.doesNotMatch(JSON.stringify(r.data),hiddenText);
});
test('Filter clear, Undo, Redo each retire sharing before Changed and retain pre-existing hidden rows',()=>{
 const w=book({hiddenSpans:[hide[0],hide[2]]});filter(w);
 for(const choose of [()=>w.command('autoFilter',{clear:true}),()=>w.api().undo(),()=>w.api().redo()]) {
  w.messages.length=0;choose();w.render();retiredFirst(w);
  w.select(0,0,3,5);assert.match(w.api().copyText(),/Secret B5/);assert.match(w.api().copyText(),/Private C2/);
  assert.doesNotMatch(w.api().printHTML(),/Secret B5|Private/);
 }
});
test('Cells sent with a question refuse hidden gaps, and a read leaves them out and names them',()=>{
 const w=book({hiddenSpans:hide});
 assert.deepEqual(w.api().copilotSelection(),{empty:true,notice:'hidden'});
 w.select(0,1,2,3);
 assert.deepEqual(w.api().copilotSelection(),{blocked:'hidden'});
 assert.deepEqual(w.api().localSummaryData(),{blocked:'hidden'});
 assert.deepEqual(read(w).columns.map(c=>c.values),[['Y','Y'],['10','40']]);
 assert.deepEqual([read(w).worksheetRows,read(w).hiddenLeftOut],['2, 4',"Row 3 is hidden in the worksheet and left out, as in StatsDirect's analyses."]);
 assert.doesNotMatch(JSON.stringify([read(w),w.api().tutorData({columns:[1,2]})]),hiddenText);
 w.select(0,1,2,1);
 assert.deepEqual(read(w,[1],2,2).columns[0].values,['10']);
 assert.deepEqual(read(w,[1],2,2).rowCoverage,{firstDataRow:2,lastDataRow:4,hasEarlierRows:false,hasLaterRows:true});
 assert.doesNotMatch(JSON.stringify(w.api().tutorInfo()),hiddenText);
});
test('An explicitly copied hidden row 1 remains absent from headings, AI data and print',()=>{
 const w=book({hiddenSpans:[{first:0,last:0}]});
 w.select(0,0,3,4);
 assert.deepEqual(read(w).columns.map(c=>c.title),['Column A','Column B']);
 assert.deepEqual([read(w).headerRow,/because row 1 is hidden/.test(read(w).columnTitles)],[false,true]);
 assert.deepEqual(w.api().copilotSelection(),{blocked:'hidden'});
 assert.deepEqual(w.api().tutorInfo().sheets[0].columns.map(c=>c.title),['Column A','Column B','Column C']);
 assert.match(w.api().copyText(),/Group/);
 assert.doesNotMatch(w.api().printHTML()+JSON.stringify(w.grid().columns),/Group|Score|Private Heading/);
});
test('Switching between visible sheets leaves sharing unchanged and no old selection',()=>{
 const w=book({hiddenSpans:hide},[{...base,name:'Second',cells:[cell(0,0,'Other')]}]);w.select(0,0,2,5);
 const tab=w.find(n=>n.props.role==='tab' && n.children[0]==='Second');
 tab.onClick();w.render();
 assert.equal(retired(w),0);assert.equal(w.api().worksheetAISelection().sheetName,'Second');
 assert.throws(()=>w.api().copyText(),/Select/);
 assert.doesNotMatch(w.api().printHTML(),/Score|Secret|Private/);
});
test('An Excel-hidden worksheet cannot be chosen from the visible tab strip',()=>{
 const w=book({},[{...base,name:'Concealed',hidden:true}]);
 const tab=w.find(n=>n.props.role==='tab' && n.children[0]==='Concealed');
 if(tab && !tab.disabled) {tab.onClick();w.render();}
 assert.notEqual(w.api().worksheetAISelection().sheetName,'Concealed');
});
test('Regardless of tab state, hidden sheet AI data is refused',()=>{
 const w=book({},[{...base,name:'Concealed',hidden:true}]);
 assert.throws(()=>w.api().tutorData({sheetIndex:1,columns:[1],firstRow:2,lastRow:4}),/That worksheet is hidden/);
 assert.deepEqual(w.api().tutorInfo().sheets.map(s=>s.name),['Practice']);
});
for(const command of ['insertColumn','insertRow','deleteColumn','deleteRow'])test(command+' with no hidden spans does not report a visibility change',()=>{
 const w=book();w.select(0,1);
 assert.ok(w.command(command).ok);w.render();
 assert.equal(retired(w),0);
});
test('Header false and 100% filter with no actual hidden changes does not revoke consent',()=>{
 const w=book({headerRow:false,cells:[cell(0,0,'Y'),cell(0,1,'Y')]});w.select(0,0,1,2);
 assert.ok(w.command('autoFilter',{column:0,mode:'nonblank',header:false}).ok);w.render();
 assert.equal(retired(w),0);
});
for (const [command,direction] of [['insertCells','down'],['deleteSpecial','up'],['insertCells','right'],['deleteSpecial','left']]) {
  test(command+' '+direction+' cannot bring a hidden value into the approved visible range',()=>{
    const w=book({hiddenSpans:hide}); w.select(1,1);
    const result=w.command(command,{direction});
    assert.equal(result.ok,false);
    assert.match(result.message,/hidden/);
    assert.equal(retired(w),0);
    assert.ok(!w.messages.some(m=>m.action==='changed'));
    assert.equal(read(w,[1],2,2).columns[0].values[0],'10');
    assert.doesNotMatch(w.api().printHTML(), hiddenText);
  });
}

test('Unselected print ignores a distant hidden row instead of treating 500000 blank visible rows as used',()=>{
 const w=book({rows:500001,columns:2,cells:[cell(0,0,'Header'),cell(0,1,'Visible'),cell(1,500000,'Private edge')],hiddenSpans:[{first:500000,last:500000}]});
 const html=w.api().printHTML();
 assert.match(html,/Visible/);assert.doesNotMatch(html,/Private edge/);assert.equal(html.match(/<tr>/g).length,3);
});
test('Whole column Copy refuses an over-limit used range without silently dropping its hidden tail',()=>{
 const w=book({rows:500001,columns:2,cells:[cell(0,0,'Header'),cell(0,1,'Visible'),cell(1,500000,'Private edge')],hiddenSpans:[{first:500000,last:500000}]});
 w.api().selectColumns([[0,1]]);w.render();
 assert.throws(()=>w.api().copyText(),/100,000/);
  w.api().editCommand('copy');
  assert.equal(w.messages.some(m=>m.action==='copy'),false);
});
test('Whole-sheet print ignores a distant hidden column when computing used width and row end',()=>{
 const w=book({rows:20001,columns:500,cells:[cell(0,0,'Header'),cell(0,1,'Visible'),cell(499,20000,'Private edge')],hiddenSpans:[{columns:true,first:499,last:499}]});
 assert.equal(w.api().printHTML().match(/<tr>/g).length,3);
});
test('Explicit copy includes a manual gap while print preserves only selected visible blanks',()=>{
 const w=book({rows:100,columns:2,cells:[cell(0,0,'Header'),cell(0,1,'Visible'),cell(0,5,'Private edge')],hiddenSpans:[{first:5,last:5}]});
 w.select(0,0,1,8);
 assert.equal(w.api().printHTML().match(/<tr>/g).length,8);
 assert.equal(w.api().copyText(),'Header\nVisible\n\n\n\nPrivate edge\n\n\n');
});
test('A newly applied percentage format agrees in print, local Summary and the AI value-unit hint',()=>{
 const w=book({columns:2,cells:[cell(0,0,'Rate'),cell(0,1,'0.25','number'),cell(0,2,'0.5','number')]});
 w.select(0,1,1,2);
 assert.ok(w.command('formatCells',{format:{numberFormat:'0%'}}).ok);w.render();
 assert.match(w.api().printHTML(),/25%/);assert.match(w.api().printHTML(),/50%/);
 assert.equal(w.api().localSummaryData().columns[0].localKind,'percent');
 assert.equal(w.api().tutorData().columns[0].unit,'percent');
});

test('Select All refuses excessive clipboard size without truncating a distant hidden value',()=>{
  const w=book({columns:1,rows:500001,cells:[cell(0,0,'Header'),cell(0,1,'Visible'),cell(0,500000,'Secret')],
    hiddenSpans:[{first:500000,last:500000}]});
  w.api().editCommand('selectAll');w.render();
  assert.throws(()=>w.api().copyText(),/100,000/);
  w.api().editCommand('copy');
  assert.equal(w.messages.some(m=>m.action==='copy'),false);
});
test('No visible worksheet cannot replace a visible book with private data',()=>{
  const w=book();const before=w.text();
  assert.throws(()=>w.api().applyWorkbook({name:'Private', sheets:[{...base,hidden:true}]}),/visible worksheet/);
  w.render();assert.deepEqual(w.text(),before);
  assert.equal(w.api().worksheetAISelection().sheetName,'Practice');
});
test('An unsuitable Excel filter is refused before attempting a snapshot transfer',async t=>{
  const post=t.mock.method(globalThis,'fetch',()=>{throw Error('Unexpected snapshot transfer');});
  const w=book({headerRow:false});filter(w,false);
  w.messages.length=0;
  await assert.rejects(w.api().excelSnapshot(),/header/);
  assert.equal(post.mock.callCount(),0);
});
test('A foreign Excel AutoFilter refuses the dialog before any filtering',()=>{
  const w=book({filterBlocked:true});w.select(0,0,2,4);
  const result=w.command('autoFilter');
  assert.equal(result.ok,false); assert.match(result.message,/Excel/);
});
test('Reopened AutoFilter removal retires prior visibility and keeps earlier hidden rows excluded',()=>{
  const prior=[{columns:false,first:4,last:4}], hiddenSpans=[{columns:false,first:2,last:2},...prior];
  const autoFilter={column:0,header:true,mode:'equals',query:'Y',range:{x:0,y:0,width:2,height:5},previousSpans:prior};
  const w=book({autoFilter,hiddenSpans});
  w.select(0,0,2,5);
  assert.equal(w.command('inspect').filtered,true);
  assert.doesNotMatch(w.api().copyText(),/Secret B3/);assert.match(w.api().copyText(),/Secret B5/);
  assert.ok(w.command('autoFilter',{clear:true}).changed); w.render();
  retiredFirst(w);
  assert.equal(w.command('inspect').filtered,false);
  w.select(0,0,2,5);
  assert.match(w.api().copyText(),/Secret B3/);
  assert.match(w.api().copyText(),/Secret B5/);
  assert.throws(()=>w.api().tutorData({columns:[1],firstRow:5,lastRow:5}),/hidden/);
  w.api().undo();w.render();assert.equal(w.command('inspect').filtered,true);
});

test('Explicit block, selected columns and Select All send the same fields and hidden counts',()=>{
 const w=book({columns:3,cells:[...colData,cell(2,4,'Also hidden')],hiddenSpans:[hide[0],hide[2]]});
 filter(w);
 for(const select of [()=>w.select(0,0,3,5),()=>w.api().selectColumns([[0,3]]),()=>w.api().editCommand('selectAll')]) {
   w.messages.length=0;select();w.render();
   w.api().editCommand('copy');
   const a=w.messages.filter(m=>m.action==='copy').at(-1);
   assert.equal(a.hiddenRows,1);assert.equal(a.hiddenColumns,1);
   assert.equal(a.text,'Group\tScore\tPrivate Heading\nY\t10\tPrivate C2\nY\t40\t\nY\tSecret B5\tAlso hidden');
   assert.equal(a.text,w.api().copyText());
   assert.doesNotMatch(w.api().printHTML(),/Secret B5|Private|Also hidden/);
   assert.doesNotMatch(JSON.stringify(w.api().tutorInfo()),/Secret B5|Private|Also hidden/);
 }
});
test('A hidden column alone requires approval before a Cut, matching the exact clipboard width',()=>{
 const w=worksheet();w.select(0,0,3,1);
 w.api().editCommand('cut');w.render();
 const d=w.find(({type})=>type?.name==='HiddenPasteDialog');
 assert.equal(d.address,'A1:C1');assert.equal(d.cut,true);
 assert.ok(!w.messages.some(m=>m.action==='cut'));
 d.finish(true);w.render();
 const request=w.messages.find(m=>m.action==='cut');
 assert.equal(request.text,'A1\tB1\tC1');
 w.api().completeCut(request.token,true);w.render();
 assert.deepEqual(w.text()[1].slice(0,3),['A2','B2','C2']);
 assert.deepEqual(w.text()[0].slice(0,3),['','','']);
 w.api().undo();w.render();assert.equal(w.text()[0][1],'B1');
});
test('Select All Cut confirms the last actual data row and never clears a filtered record',()=>{
 const w=book({columns:3,hiddenSpans:[hide[0],hide[2]]});filter(w);
 w.api().editCommand('selectAll');w.render();
 w.api().editCommand('cut');w.render();
 const d=w.find(({type})=>type?.name==='HiddenPasteDialog');
 assert.equal(d.address,'A1:C5');d.finish(true);w.render();
 const request=w.messages.find(m=>m.action==='cut');
 assert.match(request.text,/Secret B5/);
 assert.doesNotMatch(request.text,/Secret B3/);
 w.api().completeCut(request.token,true);w.render();
 assert.equal(w.text()[2][1],'Secret B3');
 w.api().undo();w.render();
 assert.equal(w.text()[4][1],'Secret B5');assert.equal(w.text()[1][2],'Private C2');
});
test('Cut keeps hidden cells if the worksheet changes or the clipboard refuses the write',()=>{
 for(const stale of [false,true]) {
  const w=worksheet();w.select(0,0,1,3);
  w.api().editCommand('cut');w.render();
  const d=w.find(({type})=>type?.name==='HiddenPasteDialog');
  if(stale) w.select(2,2);
  d.finish(true);w.render();
  const request=w.messages.find(m=>m.action==='cut');
  if(stale)assert.equal(request,undefined);
  else { assert.ok(request); w.api().completeCut(request.token,false);w.render(); }
  assert.deepEqual(w.text().slice(0,3).map(r=>r[0]),['A1','A2','A3']);
 }
});

for (const header of [false,true]) {
  test('a permanent scrollbar press cannot start a '+(header?'column drag':'new selection'),()=>{
    const w=worksheet();
    w.api().applyWorkbook({name:'Test',sheets:[{name:'Grid',rows:100,columns:20,cells:[]}]});w.render();
    const earlier=[{x:0,y:0,width:1,height:2}];
    w.api().selectCells({x:4,y:2,width:1,height:1,stack:earlier});w.render();
    const canvas=w.find(n=>n.props.className==='canvas');
    const rect={left:0,top:0,right:800,bottom:400,width:800,height:400};
    const scroller={clientLeft:0,clientTop:0,clientWidth:785,clientHeight:385,getBoundingClientRect:()=>rect,closest:s=>s==='.dvn-scroller'?scroller:null};
    canvas.ref.current={getBoundingClientRect:()=>rect,querySelector:()=>scroller};
    w.grid().ref.current={getBounds:(x,y)=>({x:48+178*x,y:y<0?0:36+29*y,width:178,height:y<0?36:29})};
    w.grid().onVisibleRegionChanged({x:0,y:0,width:5,height:10},0,0);w.render();
    w.find(n=>n.props.className==='canvas').onMouseDownCapture({target:scroller,clientX:792,clientY:header?18:100,button:0});
    if (header) w.grid().onItemHovered({buttons:1,location:[3,0]});
    w.render();
    assert.deepEqual(w.grid().gridSelection.columns.toArray(),[]);
    assert.deepEqual(w.grid().gridSelection.current?.rangeStack,earlier);
  });
}


test('Undo followed immediately by Enter retains the new editor until it is finished',()=>{
  const w=fresh();
  w.api().setCellText({col:0,row:1,text:'Changed'});w.render();
  w.api().undo();
  const editor=w.edit(0,1);
  w.render();
  assert.deepEqual(editor.finish,[]);
  editor.type('New value');
  w.api().finishValueEdit();w.render();
  assert.equal(w.text()[1][0],'New value');
  w.api().undo();w.render();
  assert.equal(w.text()[1][0],'One');
});

// Exercise the app's real grid provider and bar callbacks on a synthetic
// worksheet. The input, pointer coordinates and DOM focus are simulated,
// and a stand-in answers for the app's formula engine.
function calculatedWorksheet(sheets,options){
  const engine=standIn(sheets);
  globalThis.webkit={messageHandlers:{statsDirectFormula:{postMessage:async({request})=>request?engine.send(request):null}}};
  try { return worksheet(options); }
  finally { delete globalThis.webkit; }   // the page looks for its engine once, as it starts
}
function formulaPage(){
  const sheets=[
    {name:'Study',rows:100,columns:5,headerRow:false,cells:[{col:0,row:0,kind:'number',text:'11'}],
     styles:[{col:4,row:0,numberFormat:'@'}]},
    {name:"O'Brien (data)",rows:200,columns:7,headerRow:false,locked:true,
     hiddenSpans:[{first:1,last:1},{columns:true,first:1,last:1}],cells:[{col:2,row:2,kind:'number',text:'123'}]},
  ];
  const w=calculatedWorksheet(sheets);
  w.api().applyWorkbook({name:'Point.xlsx',id:'scratch',sheets,formulaSession:{engine:'csharp',cells:2,formulas:0,held:0}});
  w.render();w.select(0,0);w.render();
  const bar=()=>w.find(n=>n.props.id==='cellValue');
  const field={value:'',focus(){w.document.activeElement=field;},setSelectionRange(a,b){field.selectionStart=a;field.selectionEnd=b;}};
  bar().ref.current=field;
  w.find(n=>n.props.className==='canvas').ref.current={clientTop:0,getBoundingClientRect:()=>({left:0,top:0,right:800,bottom:400})};
  w.grid().ref.current={getBounds:(x,y)=>({x:48+120*x,y:36+29*y,width:120,height:29}),scrollTo(){},focus(){w.document.activeElement=null;}};
  const render=()=>{ w.render();field.value=bar().value; };
  function enter(text,caret=text.length){
    field.focus();field.value=text;field.setSelectionRange(caret,caret);
    bar().onChange({currentTarget:field});
    render();
  }
  function key(key){
    let stopped=false;
    bar().onKeyDown({key,nativeEvent:{},currentTarget:field,preventDefault(){stopped=true;},stopPropagation(){}});
    render();
    return stopped;
  }
  const tab=()=>w.find(n=>n.props.role==='tab' && n.children[0]==="O'Brien (data)");
  const main=()=>w.find(n=>n.type==='main');
  function point(x,y,endX=x,endY=y,cancel=false){
    const pointer=(x,y,type)=>({type,button:0,pointerId:1,clientX:49+x*120,clientY:37+y*29,
      target:{closest:s=>s==='.canvas'},currentTarget:{setPointerCapture(){}},preventDefault(){},stopPropagation(){}});
    main().onPointerDownCapture(pointer(x,y,'pointerdown'));render();
    main().onPointerMoveCapture(pointer(endX,endY,'pointermove'));render();
    main().onPointerUpCapture(pointer(endX,endY,cancel?'pointercancel':'pointerup'));render();
  }
  const read=(x=0,y=0)=>w.grid().getCellContent([x,y]).data;
  return {w,field,bar,key,point,enter,render,tab,main,read};
}

test('A typed formula waits for the engine, then shows its result; the cell keeps the formula',async()=>{
  const {w,enter,key,read,render}=formulaPage();
  const settled=async()=>{for(let i=0;i<8;i++)await new Promise(r=>setImmediate(r));render();};
  const shown=(x,y)=>w.grid().getCellContent([x,y]).displayData;
  await settled();
  w.select(1,0);render();
  enter('=A1*3');assert.ok(key('Enter'));
  assert.equal(shown(1,0),'','no result yet');
  await settled();
  assert.equal(shown(1,0),'33');
  assert.equal(read(1,0),'=A1*3');
  w.api().setCellText({col:0,row:0,text:'5'});await settled();
  assert.equal(shown(1,0),'15');
  w.api().undo();w.api().undo();await settled();
  assert.equal(shown(1,0),'');
});
test('Without an engine what looks like a formula is text',()=>{
  const w=worksheet();
  w.api().setCellText({col:0,row:1,text:'=1+1'});w.render();
  assert.equal(w.text()[1][0],'=1+1');
  assert.equal(w.find(n=>n.props.className==='fx'),undefined,'and no button offers a function');
});
test('Without a formula channel, saved results stay unavailable to every reader, including after Undo',()=>{
  const w=worksheet({hiddenRow:false}),api=()=>w.api();
  const cells=[0,1].flatMap(row=>[
    {col:0,row,kind:'number',text:String(5+row)},
    {col:1,row,kind:'number',text:String(901+row),formula:'A'+(row+1)+'*2'},
    {col:2,row,kind:'number',text:String(903+row),formula:'IFERROR(B'+(row+1)+',0)+1'}
  ]);
  function verify(first){
    const msg=/on hold/;
    for (const col of [1,2,0]){
      w.select(col,0,1,2);
      const values=api().columnValues({columns:[col],first:1,last:2});
      const tutor=api().tutorData(), assist=api().worksheetAIData({columns:[col],firstRow:1,lastRow:2});
      const summary=api().localSummaryData(), r=list=>api().worksheetRImport('selected',{headings:false,list});
      if(col){
        assert.deepEqual(values.columns[0].values,['',''],'do not expose the saved numbers');
        assert.equal(api().calculationStatus().status,'blocked');
        assert.match(values.refusal,msg);
        for(const data of [tutor,assist]) assert.match(data.unavailableReason,msg);
        assert.equal(summary.hasStaleFormulas,true);
        for(const data of [values,tutor,assist,summary]) assert.ok(data.columns[0].values.every(v=>v==null||v===''));
        for(const list of [false,true]) assert.throws(()=>r(list),msg);
        assert.equal(w.grid().getCellContent([col,0]).displayData,'Unavailable');
        const count=w.messages.length;
        api().editCommand('copy');
        assert.ok(!w.messages.slice(count).some(m=>m.action==='copy'));
      }else{
        for(const data of [values,tutor,assist,summary,r(false),r(true)])
          assert.deepEqual(data.columns[0].values,[first,'6']);
      }
    }
  }
  for(const date1904 of [false,true]) for(const formulaSession of [undefined,{engine:'csharp',declined:'unavailable'},{engine:'csharp',held:2}]){
    const data={name:'Example.xlsx',id:'scratch',formulaSession,formulaCount:formulaSession?4:undefined,sheets:[{name:'Data',date1904,columns:3,rows:2,headerRow:false,cells}]};
    api().applyWorkbook(data);w.render();verify('5');
    api().setCellText({col:0,row:0,text:'9'});w.render();verify('9');
    api().undo();w.render();verify('5');
    api().redo();w.render();verify('9');
    api().applyWorkbook(data);w.render();verify('5');
  }
  // No count or anchor text: the imported array rectangle alone still protects a saved child.
  api().applyWorkbook({name:'Array',sheets:[{name:'Data',columns:3,rows:2,headerRow:false,
    formulaRegions:[{firstRow:0,lastRow:1,firstColumn:1,lastColumn:1,arrayKind:'dynamic'}],
    cells:cells.filter(c=>c.col<2).map(c=>({...c,formula:undefined}))}]});
  w.render();
  assert.match(api().columnValues({columns:[1],first:2,last:2}).refusal,/on hold/);
  api().applyWorkbook({name:'Data',formulaCount:0,sheets:[{name:'Data',columns:2,rows:2,cells:cells.filter(c=>!c.col)}]});
  w.render();
  assert.equal(api().calculationStatus().status,'idle');
  assert.equal(w.text()[0][0],'5');
});
for(const via of ['grid','bar']) {
  test(via+' keeps refused formulas pending through Return, blur, save and read. Retry is one undoable edit',()=>{
    const {w,bar,key,enter,render,read}=formulaPage();
    const text='=ROUND(AVERAGE(D3:D7),2)+COLUMN(1/0)';
    if(via==='grid') {
      const overlay=w.edit(0,0);
      overlay.type(text);render();
      assert.deepEqual(overlay.finish,[[undefined,[0,0]]]);
    } else enter(text);
    assert.ok(key('Enter'));
    assert.equal(bar()['aria-invalid'],true);
    bar().onBlur();render();
    assert.equal(w.api().finishValueEdit(),false);
    assert.throws(()=>w.api().analysisSource(),/edited worksheet cell/);
    assert.throws(()=>w.api().applyWorkbook({name:'new',sheets:[{name:'Other',rows:100,columns:4}]}),/edited worksheet cell/);
    assert.equal(w.messages.findLast(m=>m.action==='cellValueEditing').pending,true);
    assert.equal(bar().value,text);
    assert.equal(read(),'11');
    assert.equal(w.api().isWorkbookEdited(),false);
    assert.deepEqual(w.grid().gridSelection.current.cell,[0,0]);
    enter(text.replace('1/0','C1'));
    assert.ok(key('Enter'));
    assert.equal(read(),text.replace('1/0','C1'));
    assert.equal(w.messages.findLast(m=>m.action==='cellValueEditing').pending,false);
    w.api().undo();render();assert.equal(read(),'11');
    w.api().redo();render();assert.equal(read(),text.replace('1/0','C1'));
  });
  test(via+' permits pointing with the mouse and closes one missing final parenthesis',()=>{
    const {w,field,point,key,enter,render,read}=formulaPage();
    if(via==='grid'){ w.edit(0,0).type('=AVERAGE(');render(); }
    else enter('=AVERAGE(');
    assert.equal(w.document.activeElement,field);
    point(3,6,3,2);
    assert.equal(field.value,'=AVERAGE(D3:D7');
    assert.equal(field.selectionStart,field.value.length);
    assert.deepEqual(w.grid().gridSelection.current.cell,[0,0]);
    assert.ok(key('Enter'));assert.equal(read(),'=AVERAGE(D3:D7)');
    assert.deepEqual(w.grid().gridSelection.current.cell,[0,1]);
    w.api().undo();render();assert.equal(read(),'11');
  });
  test(via+' inserts a cross-sheet reference from a read-only surface without changing the active sheet',()=>{
    const {w,field,tab,main,key,point,enter,render,read}=formulaPage();
    if(via==='grid'){ w.edit(0,0).type('=SUM(');render(); }
    else enter('=SUM(');
    main().onPointerDownCapture({button:0,target:{closest:s=>s.includes('.sheetbar')}});
    let keptFocus=false;
    tab().onMouseDown({preventDefault(){keptFocus=true;}});
    tab().onClick();render();
    assert.ok(keptFocus);
    assert.ok(tab()['aria-selected']);
    assert.equal(w.grid().rows,199);
    assert.equal(w.grid().getCellContent([1,1]).readonly,true);
    assert.equal(read(1,1),'123');
    assert.equal(field.value,'=SUM(');
    point(1,1,1,4);
    assert.equal(field.value,"=SUM('O''Brien (data)'!C3:C6");
    assert.equal(tab()['aria-selected'],false);
    assert.equal(w.grid().rows,100);
    assert.deepEqual(w.grid().gridSelection.current.cell,[0,0]);
    assert.ok(key('Enter'));assert.equal(read(),"=SUM('O''Brien (data)'!C3:C6)");
    w.api().undo();render();assert.equal(read(),'11');
  });
}
test('Tab inserts the selected name at the caret, once at top level and again inside a formula',()=>{
  for(const [start,completed,rest] of [['=AVER','=AVERAGE(','B3:B6)'],['=ROUND(AVER','=ROUND(AVERAGE(','B3:B6),2)']]){
    const {field,enter,key,read}=formulaPage();
    enter(start);
    assert.ok(key('Tab'));
    assert.equal(field.value,completed);
    assert.equal(field.selectionStart,completed.length);
    enter(completed+rest);
    assert.ok(key('Enter'));
    assert.equal(read(),completed+rest);
  }
});
test('Cancelling a range pick or an invalid draft leaves contents and earlier history unchanged',()=>{
  const {w,field,bar,point,enter,key,read,render}=formulaPage();
  w.api().setCellText({col:0,row:0,text:'22'});render();
  enter('=SUM(C3:C7,B1)',5);
  field.setSelectionRange(5,10);
  point(3,2,3,6,true);
  assert.equal(bar().value,'=SUM(C3:C7,B1)');
  enter('=SUM(');key('Enter');
  assert.equal(bar().value,'=SUM(');
  assert.ok(key('Escape'));assert.equal(read(),'22');assert.equal(bar().value,'22');
  w.api().undo();render();assert.equal(read(),'11');
});
test('Text-formatted cells and apostrophe literals bypass formula repairs',()=>{
  const {w,enter,key,read,render}=formulaPage();
  w.select(4,0);render();
  enter('=SUM(B2');key('Enter');
  assert.equal(read(4,0),"'=SUM(B2");
  w.select(0,0);render();enter("'=SUM(B2");key('Enter');
  assert.equal(read(),"'=SUM(B2");
});
test('An edited worksheet invalidates the address behind the pending formula until Escape',()=>{
  const {w,enter,render,bar,key,read}=formulaPage();
  enter('=AVERAGE(D3:D7');
  w.api().setCellText({col:0,row:0,text:'22'});render();
  assert.equal(w.api().finishValueEdit(),false);render();
  assert.equal(bar().value,'=AVERAGE(D3:D7');
  assert.equal(read(),'22');
  key('Escape');assert.equal(bar().value,'22');
  enter('=AVERAGE(D3:D7');key('Enter');assert.equal(read(),'=AVERAGE(D3:D7)');
  w.api().undo();render();assert.equal(read(),'22');
});
test('As in Excel, what is typed over a formula without a leading = takes its place, and Undo brings the formula back',()=>{
  const {w,enter,render,bar,key,read}=formulaPage();
  enter('=SUM(B2:B5)');key('Enter');
  w.select(0,0);render();
  w.edit(0,0).type('SUM(B2:B5)');render();
  key('Enter');
  assert.equal(read(),'SUM(B2:B5)');
  w.api().undo();render();assert.equal(read(),'=SUM(B2:B5)');
  w.api().undo();render();assert.equal(read(),'11');
});

test('Only the current in-workbook copy can paste formulas from the menu or a context command',async()=>{
  const {w,read,render,enter,key}=formulaPage();
  const settle=async()=>{await globalThis.statsDirectFormulaSession.queue;render();};
  await settle();
  w.select(1,0);render();enter('=A1*3');assert.ok(key('Enter'));await settle();
  w.select(1,0);w.api().editCommand('copy');
  const copy=w.messages.at(-1),count=73;
  assert.equal(copy.action,'copy');assert.equal(copy.text,'33');
  assert.deepEqual(copy.textCells,{formulas:true});
  w.api().clipboardWritten(copy.token,count);
  w.select(2,0);w.api().editCommand('paste','33',{...copy.textCells,changeCount:count});await settle();
  assert.equal(read(2,0),'=B1*3');
  w.select(2,1);const token=clipboardRequest(w,'paste');
  w.api().gridContextCommand(token,'paste','33',{...copy.textCells,changeCount:count});await settle();
  assert.equal(read(2,1),'=B2*3');
  w.select(2,2);w.api().editCommand('paste','33',{...copy.textCells,changeCount:count+1});await settle();
  assert.equal(read(2,2),'33');
  w.select(2,3);w.api().editCommand('paste','=A4*3');await settle();
  assert.equal(w.grid().getCellContent([2,3]).displayData,'=A4*3');
});

test('ordinary paste carries the precise time only for this copy in the same workbook', async()=>{
  const dates=[46000 + 1e-9,46000 + 4e-9], times=[1e-9,4e-9];
  const sheets=[{name:'Study',rows:40,columns:8,headerRow:true,cells:dates.flatMap((number,i)=>[
    {col:0,row:i+1,kind:'datetime',number,text:'2025-12-09 00:00:00'},
    {col:1,row:i+1,kind:'timespan',number:times[i],text:'00:00:00'},
    {col:2,row:i+1,kind:'text',text:'0012'}
  ])}];
  const w=calculatedWorksheet(sheets,{hiddenRow:false});
  const settle=async()=>{await globalThis.statsDirectFormulaSession.queue; w.render();};
  w.api().applyWorkbook({name:'Time.xlsx',sheets});await settle();
  w.select(0,1,3,2);w.api().editCommand('copy');
  const copy=w.messages.at(-1);
  assert.equal(copy.action,'copy');
  assert.deepEqual(copy.textCells,{times:true,columns:3,cells:'001001'});
  w.api().clipboardWritten(copy.token,47);
  const paste=async (count,at=1)=>{
    w.select(3,at,3,4);
    w.api().editCommand('paste',copy.text,{...copy.textCells,changeCount:count});await settle();
  };
  const read=(first=2)=>w.api().columnValues({columns:[3,4,5],first,last:first+3}).columns;
  const expectTimes=()=>{
    const [d,t,id]=read();
    assert.deepEqual(d.serials,[...dates,...dates]);
    assert.deepEqual(t.serials,[...times,...times]);
    assert.deepEqual(id.values,Array(4).fill('0012'));
    assert.deepEqual(id.kinds,Array(4).fill('text'));
  };
  await paste(47);expectTimes();
  w.api().undo();await settle();assert.equal(read()[0].serials,undefined);
  w.api().redo();await settle();expectTimes();
  await paste(48,8);
  assert.deepEqual(read(9)[0].serials,Array(4).fill(46000));
  assert.deepEqual(read(9)[1].serials,Array(4).fill(0));
});
