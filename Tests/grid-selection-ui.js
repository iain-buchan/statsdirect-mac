// Run in actual WKWebView against the bundled grid; exercise real mouse handlers,
// then inspect the selections passed to analyses and copied to the clipboard.
const passed=[];
const focusEvents=[];
const gestureEvents=[];
for(const type of ['focus','blur'])window.addEventListener(type,event=>focusEvents.push({type,time:performance.now(),trusted:event.isTrusted}));
const check=(ok,label)=>{if(!ok)throw Error(label+'; selection='+JSON.stringify(statsDirectGrid.analysisSource().selection)+'; focused='+document.hasFocus()+'; focus events='+JSON.stringify(focusEvents)+'; completed='+passed.length+'; gesture events='+JSON.stringify(gestureEvents.slice(-20)));passed.push('PASS: '+label);};
// React effects and Glide's resize/visible-region callbacks must run before
// the next mouse event. A timer alone does not guarantee a rendered frame.
const settle=async()=>{await new Promise(resolve=>setTimeout(resolve,65));let timer;try{await Promise.race([new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve))),new Promise((_,reject)=>{timer=setTimeout(()=>reject(new Error('Worksheet did not render between grid gestures')),3000);})]);}finally{clearTimeout(timer);}};
const fixture=(columns=8)=>({name:'Column drag fixture',sheets:[{name:'Data',rows:100,columns,headerRow:false,cells:Array.from({length:8},(_,col)=>({col,row:0,text:String(col+1),kind:'number'}))}]});
const bounds=()=>document.querySelector('canvas').getBoundingClientRect();
const scroller=()=>document.querySelector('.dvn-scroller');
const point=(col,row=-1)=>{const b=bounds();return [b.left+48+col*178+89-scroller().scrollLeft,b.top+(row<0?18:36+row*29+14)];};
function mouse(type,p,buttons=0,mods={}){
 const target=document.elementFromPoint(...p)??window;
 gestureEvents.push({type,x:p[0],y:p[1],buttons,target:target.tagName||'window',focused:document.hasFocus()});
 target.dispatchEvent(new MouseEvent(type,{bubbles:true,cancelable:true,clientX:p[0],clientY:p[1],button:0,buttons,...mods}));
}
const selected=()=>statsDirectGrid.analysisSource().selection;
const exact=(values,label)=>check(JSON.stringify(selected())===JSON.stringify(values),label);
async function click(col,mods={}){const p=point(col);mouse('mousemove',p);mouse('mousedown',p,1,mods);await settle();mouse('mouseup',p,0,mods);await settle();}
async function drag(from,to,row=-1){const a=point(from,row),b=point(to,row);mouse('mousemove',a);mouse('mousedown',a,1);await settle();for(let i=1;i<=8;i++){mouse('mousemove',[a[0]+(b[0]-a[0])*i/8,a[1]],1);await settle();}mouse('mouseup',b);await settle();}
statsDirectGrid.applyWorkbook(fixture());await settle();
if(!document.hasFocus()||statsDirectGrid.analysisSource().name!=='Column drag fixture / Data'||statsDirectGrid.analysisSource().columns.length!==8)throw Error('Worksheet focus or fixture metadata was not ready before its first gesture');
await drag(0,3);exact([0,1,2,3],'drag right selects adjacent whole columns');
check(statsDirectGrid.analysisSource().range===undefined,'header dragging is a whole-column selection, not a rectangle');
check(statsDirectGrid.copyText()==='1\t2\t3\t4','Copy uses every selected column in worksheet order');
await drag(3,1);exact([1,2,3],'drag left selects the same inclusive span');
await click(1);await drag(1,2);exact([1,2],'dragging starts on an already-selected heading');
await click(0);await click(3,{shiftKey:true});exact([0,1,2,3],'Shift-click still extends the heading selection');
await click(0);await click(2,{metaKey:true});exact([0,2],'Command-click still selects separate columns');
await click(2,{metaKey:true});exact([0],'Command-click still removes an individual column');
await drag(0,2,1);
check(statsDirectGrid.analysisSource().range?.first===2 && statsDirectGrid.analysisSource().range?.last===2,'dragging cells still selects a cell rectangle');
// Release outside the grid, then hover without a button: never leave selection stuck.
const a=point(0),b=point(2);mouse('mousedown',a,1);await settle();mouse('mousemove',b,1);await settle();
window.dispatchEvent(new MouseEvent('mouseup',{bubbles:true,buttons:0,clientX:-10,clientY:-10}));
mouse('mousemove',point(3));await settle();exact([0,1,2],'releasing outside the grid ends the drag');
mouse('mousedown',point(0),1);await settle();mouse('mousemove',point(1),1);await settle();window.dispatchEvent(new Event('blur'));
mouse('mousemove',point(3),1);await settle();exact([0,1],'losing window focus ends the drag');mouse('mouseup',point(3));
// Glide owns the edge hit area and cancels whole-column dragging when resizing.
await click(0);
// Separate the resize gesture from the previous click: Glide treats a second
// header mouse-up within 500 ms as a double-click that auto-fits the column.
await new Promise(resolve=>setTimeout(resolve,550));
const edge=[bounds().left+48+178-2,bounds().top+18];
mouse('mousemove',edge);mouse('mousedown',edge,1);await settle();mouse('mousemove',[edge[0]+100,edge[1]],1);await settle();mouse('mouseup',[edge[0]+100,edge[1]]);await settle();
exact([0],'resizing a column does not extend the selection');
// The widened A header now contains the point that previously hit B.
await click(1);exact([0],'dragging the header edge really resizes the column');
// One more column is a press away, right of the last heading: a file opens with its own columns only.
const narrow=(more={})=>({name:'Three columns',sheets:[{name:'Data',rows:100,columns:3,headerRow:false,cells:fixture().sheets[0].cells.slice(0,3),...more}]});
statsDirectGrid.applyWorkbook(narrow());await settle();
const plus=()=>document.querySelector('.add-column'),footer=()=>document.querySelector('footer').textContent;
const inCanvas=()=>document.querySelector('.canvas').contains(document.activeElement);
const at=plus().getBoundingClientRect(),middle=[at.left+at.width/2,at.top+at.height/2];
check(Math.abs(at.left-(bounds().left+48+3*178))<=2 && at.height===36 && document.elementFromPoint(...middle)===plus(),'the button for one more column stands right of the last heading');
plus().click();await settle();await settle();
check(footer().includes('4 columns') && statsDirectGrid.aiWorksheetState().label==='D1' && inCanvas(),'it adds one column and selects its first cell, ready for typing');
const beside=[plus().getBoundingClientRect().right+20,bounds().top+36+2*29+14];
if(beside[0]<bounds().right-20){mouse('mousemove',beside);mouse('mousedown',beside,1);await settle();mouse('mouseup',beside);await settle();
 check(!statsDirectGrid.aiWorksheetState().label.includes('D1'),'a click beside the last column still clears the selection');}
document.querySelector('[data-command=undo]').click();await settle();
check(footer().includes('3 columns'),'Undo removes the added column');
statsDirectGrid.applyWorkbook(narrow({locked:true}));await settle();
check(!plus(),'a locked worksheet offers no further column');
// Reload restores widths; use a wide sheet to exercise native edge autoscrolling.
statsDirectGrid.applyWorkbook(fixture(40));await settle();scroller().scrollLeft=0;await settle();
mouse('mousemove',point(1));mouse('mousedown',point(1),1);await settle();
const right=[bounds().right+8,bounds().top+18];mouse('mousemove',right,1);
await new Promise(resolve=>setTimeout(resolve,700));mouse('mouseup',right);await settle();
check(scroller().scrollLeft>0 && selected()[0]===1 && selected().at(-1)>4,'dragging past the right edge scrolls and extends the selection');
// Hit testing must account for a sheet already scrolled horizontally.
scroller().scrollLeft=10*178;await settle();await drag(10,12);exact([10,11,12],'header drag uses actual column indexes after horizontal scrolling');
// Reload/switch worksheets must cancel an in-progress drag.
mouse('mousedown',point(10),1);await settle();statsDirectGrid.applyWorkbook(fixture());await settle();
scroller().scrollLeft=0;await settle();mouse('mousemove',point(3),1);await settle();
check((selected()??[]).length===0,'loading another worksheet cancels an old drag');mouse('mouseup',point(3));
// Excel-sized sparse sheets use compact column selections, never whole-row cell lists.
statsDirectGrid.applyWorkbook({...fixture(16384),sheets:[{...fixture(16384).sheets[0],rows:1048576}]});await settle();
scroller().scrollLeft=0;await settle();await drag(0,2);exact([0,1,2],'whole-column drag works at Excel row and column limits');
check(statsDirectGrid.copyText()==='1\t2\t3','whole-column Copy reads used rows only on an Excel-sized sheet');

// Opt in only in this standalone host. Test Glide's mouse handlers rather than injecting a rangeStack.
statsDirectGrid.applyWorkbook({name:'Area fixture',sheets:[{name:'Data',rows:100,columns:8,headerRow:false,cells:[
  {col:0,row:1,text:'11',kind:'number'}, {col:0,row:3,text:'13',kind:'number'},
  {col:1,row:5,text:'21',kind:'number'}, {col:1,row:7,text:'23',kind:'number'},
  {col:0,row:4,text:'999',kind:'number'}
]}]});
await settle();scroller().scrollLeft=0;scroller().scrollTop=0;await settle();
async function dragCells(col,from,to,mods={}){
  const a=point(col,from),b=point(col,to);
  mouse('mousemove',a,0,mods);mouse('mousedown',a,1,mods);await settle();
  for(let i=1;i<=3;i++){mouse('mousemove',[a[0],a[1]+(b[1]-a[1])*i/3],1,mods);await settle();}
  mouse('mouseup',b,0,mods);await settle();
}
const areaA={x:0,y:1,width:1,height:3},areaB={x:1,y:5,width:1,height:3};
const rawAreas=()=>{
  const {ranges,range}=statsDirectGrid.worksheetAISelection();
  return [...ranges,...(range?[range]:[])].map(({x,y,width,height})=>({x,y,width,height}));
};
const areasEqual=(a,b)=>JSON.stringify(rawAreas())===JSON.stringify([a,b]);
await dragCells(0,1,3);await dragCells(1,5,7,{metaKey:true});
check(areasEqual(areaA,areaB),'Command-drag adds B6:B8 after A2:A4 using the real grid handlers');
check(statsDirectGrid.aiWorksheetState().label==='A2:A4,B6:B8','the selection label shows both areas in gesture order');
await dragCells(1,7,5);await dragCells(0,3,1,{metaKey:true});
check(areasEqual(areaB,areaA),'reverse gestures retain selection order independently of drag direction');
const slices=()=>statsDirectGrid.analysisSource().slices?.map(({column,firstRow,lastRow})=>[column,firstRow,lastRow]);
check(JSON.stringify(slices())==='[[1,6,8],[0,2,4]]','ordered areas reach the analysis bridge as distinct column slices');

function throwsLike(read,pattern){
  try{read();return false;}catch(error){return pattern.test(error.message);}
}
const before=statsDirectGrid.csvData();
check(throwsLike(()=>statsDirectGrid.copyText(),/Select one worksheet area to copy/),'clipboard Copy refuses a compound selection');
check(throwsLike(()=>statsDirectGrid.printHTML(),/Select one worksheet area to print/),'Print refuses before rendering a partial selection');
// Areas on different rows are never read as one: the assistant is told which they are, to read each (Windows 5.4.15).
check(throwsLike(()=>statsDirectGrid.tutorData(),/^The selection has separate areas on different rows: .*A2:A4.*\. Read each area in its own read, with its columns, firstRow and lastRow\.$/),
  'Tutor refuses an implicit read of areas on different rows and names them');
check(statsDirectGrid.tutorInfo().sheets[0].multipleAreas===true,'Tutor retains sheet metadata without a partial selected range');
check(statsDirectGrid.tutorData({sheetIndex:0,columns:[1],firstRow:6,lastRow:8}).columns[0].values.join(',')==='21,,23',
  'an explicitly bounded Tutor read is still available');
check(statsDirectGrid.worksheetRImport().selectedReason==='shape'&&statsDirectGrid.worksheetRImport('entire',{headings:false}).columnCount===2,
  'R and R+ refuse compound selected data and keep the entire worksheet option');
statsDirectGrid.pasteText('777');await settle();
check(statsDirectGrid.csvData()===before&&document.querySelector('footer [role=status]').textContent.includes('Select one worksheet area to paste'),
  'Paste reports the compound selection and leaves every cell unchanged');
statsDirectGrid.editCommand('cut','');await settle();
check(statsDirectGrid.csvData()===before&&document.querySelector('footer [role=status]').textContent.includes('Select one worksheet area to cut'),
  'Cut refuses before copying or clearing');
document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key:'Delete',bubbles:true,cancelable:true}));
await settle();
check(statsDirectGrid.csvData()===before&&document.querySelector('footer [role=status]').textContent.includes('Select one worksheet area to clear cells'),
  'Delete refuses before clearing either selected area');

await dragCells(0,1,3);await dragCells(0,3,4,{metaKey:true});
check(JSON.stringify(slices())==='[[0,2,4],[0,4,5]]','an overlapping second area in the same column is a distinct slice');
await dragCells(0,1,3);await dragCells(1,5,7,{metaKey:true});
document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowDown',code:'ArrowDown',shiftKey:true,bubbles:true,cancelable:true}));
await settle();
check(JSON.stringify(slices())==='[[0,2,4],[1,6,9]]','Shift-arrow extends the active rectangle and retains the preceding range');
const end=point(1,9);
mouse('mousemove',end);mouse('mousedown',end,1,{shiftKey:true});await settle();mouse('mouseup',end,0,{shiftKey:true});await settle();
check(JSON.stringify(slices())==='[[0,2,4],[1,6,10]]','Shift-click extends the active rectangle without dropping the preceding range');
await dragCells(1,5,8);
check(!slices()&&statsDirectGrid.analysisSource().selection.join(',')==='1'&&statsDirectGrid.analysisSource().range?.last===9,
  'a plain drag from the active cell discards preceding ranges');

await click(0);await dragCells(1,5,7,{metaKey:true});
const mixed=statsDirectGrid.worksheetAISelection();
check(mixed.columns.length===1&&mixed.columns[0]===0&&mixed.range?.x===1&&mixed.range?.y===5,
  'a Command-drag beside a whole column retains both kinds, for an explicit incompatibility response');
check(!!statsDirectGrid.analysisSource().selectionError&&!statsDirectGrid.analysisSource().selection.length,
  'analysis refuses a mixed worksheet selection without choosing one kind for the user');
check(throwsLike(()=>statsDirectGrid.copyText(),/Select one worksheet area to copy/),'mixed worksheet axes cannot silently take precedence in Copy');

// Leave a rendered two-area selection and hit coordinates for AppKit to deliver
// a trusted Shift-click to this test app after the JavaScript helper returns.
await dragCells(0,1,3);await dragCells(1,5,7,{metaKey:true});
check(areasEqual(areaA,areaB),'two areas are ready before the native Shift-click');
window.trustedShiftClick = false;
document.addEventListener('mousedown', event => {
  if (event.isTrusted && event.shiftKey) window.trustedShiftClick = true;
}, {once:true,capture:true});
return {checks: passed.join('\n'), point: point(1,9)};
