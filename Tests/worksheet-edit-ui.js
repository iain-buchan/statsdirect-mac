// Run in the actual worksheet WebView, after the selection gesture tests.
const grid = () => window.statsDirectGrid;
const field = document.getElementById('cellValue');
const label = () => document.querySelector('label[for=cellValue]').textContent;
const status = () => document.querySelector('footer [role=status]').textContent;
const checks = [];
async function expect(message, predicate) {
  const end = performance.now() + 4000;
  while (!predicate()) {
    if (performance.now() >= end) throw new Error(message + ' (' + label() + ', ' + status() + ')');
    await new Promise(resolve => setTimeout(resolve, 25));
  }
  checks.push(message);
}
function input(el, text) {
  el.focus();
  Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set.call(el, text);
  el.dispatchEvent(new InputEvent('input', {bubbles:true, inputType:'insertText', data:text}));
}
function key(el, value, options={}) {
  el.dispatchEvent(new KeyboardEvent('keydown', {key:value, bubbles:true, cancelable:true, ...options}));
}
function choose(x, y) { grid().selectCells({x,y,width:1,height:1}); }
const cells = (values) => values.flatMap((row,y) => row.map((text,x) => ({col:x,row:y,text,kind:'text'})));
grid().applyWorkbook({name:'Worksheet editing fixture', sheets:[
  {name:'First',headerRow:false,rows:100,columns:4,cells:cells([['needle one','other'],['needle two']])},
  {name:'Second',headerRow:false,rows:100,columns:4,cells:cells([['keep me']])}
]});
const sheet = name => [...document.querySelectorAll('.sheetbar button')].find(b => b.textContent === name);
const rows = () => grid().csvData().trimEnd().split(/\r?\n/).map(row => row.split(','));
const cell = (x,y) => rows()[y]?.[x] ?? '';
await expect('fixture opens with no selection', () => sheet('First')?.getAttribute('aria-selected') === 'true' && field.disabled);
let error = '';
try { grid().copyText(); } catch (e) { error = e.message; }
await expect('Copy with no selection refuses instead of copying column A', () => error === 'Select the cells to copy.');
grid().editCommand('clear');
await expect('Clear with no selection leaves both columns intact', () => status().includes('Select the cells to clear') && cell(0,1)==='needle two' && cell(1,0)==='other');
grid().pasteText('unexpected');
await expect('Paste with no destination protects populated A1', () => status().includes('where the paste should start') && cell(0,0)==='needle one');
choose(0,0);
await expect('cell-value field names the selected cell visually and for assistive technology', () => label()==='A1' && field.getAttribute('aria-label')==='Value of cell A1' && field.value==='needle one');
const clippedImage = new DataTransfer();
clippedImage.setData('text/html','<img alt="Chart">');
const clipboardReader = navigator.clipboard && Object.getOwnPropertyDescriptor(navigator.clipboard, 'read');
let systemReads = 0;
try {
  if (navigator.clipboard) Object.defineProperty(navigator.clipboard,'read',{configurable:true,value:async()=>{systemReads++;return [];}});
  const canvas=document.querySelector('canvas');
  canvas.focus();
  const paste = data => canvas.dispatchEvent(new ClipboardEvent('paste',{bubbles:true,cancelable:true,clipboardData:data}));
  paste(clippedImage);
  await expect('pasting non-text explains the clipboard type and leaves the destination intact', () => status().includes('does not contain text') && cell(0,0)==='needle one');
  const clipboardText = new DataTransfer();
  clipboardText.setData('text/plain','press\treturn\nsecond\trow');
  paste(clipboardText);
  await expect('a worksheet paste uses the supplied cells once without asking to read the system clipboard again', () =>
    cell(0,0)==='press' && cell(1,0)==='return' && cell(0,1)==='second' && cell(1,1)==='row' && systemReads===0);
  grid().undo();
  await expect('one Undo restores all cells from the keyboard paste', () => cell(0,0)==='needle one' && cell(1,0)==='other' && cell(0,1)==='needle two' && cell(1,1)==='');
} finally {
  if (clipboardReader) Object.defineProperty(navigator.clipboard,'read',clipboardReader);
  else if (navigator.clipboard) delete navigator.clipboard.read;
}
input(field, 'n'); input(field, 'new value');
field.blur();
await expect('leaving the value field commits the complete edit', () => cell(0,0)==='new value');
grid().undo();
await expect('one Undo restores the entire previous value', () => cell(0,0)==='needle one');
grid().redo();
await expect('Redo restores the edit', () => cell(0,0)==='new value' && field.value==='new value');
input(field, 'discard me'); key(field,'Escape');
await expect('Escape restores the field without changing its cell', () => cell(0,0)==='new value' && field.value==='new value');
input(field, 'accented café'); key(field,'Escape',{isComposing:true});
await expect('an IME Escape leaves the composition in progress', () => document.activeElement === field && field.value==='accented café');
key(field,'Enter');
await expect('Return commits the original cell and selects the one below', () => label()==='A2' && cell(0,0)==='accented café' && field.value==='needle two');
input(field, 'edited on first'); sheet('Second').click();
await expect('changing sheet preserves the edit on its original sheet only', () => sheet('Second').getAttribute('aria-selected')==='true' && cell(0,0)==='keep me');
sheet('First').click();
await expect('returning to the first sheet shows the saved cell', () => sheet('First').getAttribute('aria-selected')==='true' && cell(0,1)==='edited on first');
choose(1,0);
await expect('B1 is active for export', () => label()==='B1' && field.value==='other');
input(field,'exported draft');
const csv = grid().csvSnapshot().text;
await expect('export includes the active value without requiring Return', () => csv.includes('exported draft'));
input(field,'for analysis');
grid().analysisSource();
await expect('an analysis read sees the current edit', () => grid().columnValues({columns:[1],first:1,last:1}).columns[0].values[0]==='for analysis');
field.blur();
grid().showFind();
await expect('Find opens a labelled search field', () => document.activeElement?.id==='grid-find-text');
const search=document.getElementById('grid-find-text');
const beforeSearch=grid();
input(search,'ed');
await expect('search term reaches the native Find commands', () => search.value==='ed' && grid()!==beforeSearch);
grid().findAgain(false);
await expect('Find Next selects the first matching cell', () => label()==='A1' && status()==='Found in A1');
grid().findAgain(false);
await expect('Find Next advances to the second match', () => label()==='A2' && status()==='Found in A2');
grid().findAgain(true);
await expect('Find Previous returns to the earlier match', () => label()==='A1' && status()==='Found in A1');
document.querySelector('[aria-label="Close Find"]').click();
grid().applyWorkbook({name:'Blank',sheets:[{name:'Blank',headerRow:false,rows:50,columns:3,cells:[]}]});
await expect('a fresh blank worksheet has no selected cell', () => field.disabled && !cell(0,0));
grid().pasteText('alpha\tbeta\ngamma\tdelta');
await expect('a blank worksheet accepts a two-by-two paste beginning at A1', () => cell(0,0)==='alpha' && cell(1,1)==='delta');
grid().undo();
await expect('one Undo clears all four pasted cells', () => !cell(0,0) && !cell(1,1));
choose(0,0);
await expect('the editing target is A1', () => label()==='A1');
const canvas=document.querySelector('.canvas canvas');
let opened=0;
async function inlineEditor() {
  opened++;
  canvas.focus(); key(canvas,'Enter',{code:'Enter',keyCode:13,which:13});
  await expect(opened===1 ? 'the worksheet opens the in-cell editor' : 'Enter immediately after Undo leaves the new editor open', () => !!document.querySelector('#portal textarea'));
  return document.querySelector('#portal textarea');
}
function inlineText(editor, text) {
  editor.focus();
  Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set.call(editor,text);
  editor.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'insertText',data:text}));
}
let inline = await inlineEditor();
inlineText(inline,'inline café');
const inlineCSV=grid().csvSnapshot().text;
await expect('Save from an open in-cell editor captures its draft in the correct cell', () => inlineCSV.includes('inline café') && cell(0,0)==='inline café' && !document.querySelector('#portal textarea'));
grid().undo();
await expect('one Undo restores the value before in-cell typing', () => !cell(0,0));
inline = await inlineEditor();
inlineText(inline,'cancel inline'); key(inline,'Escape');
await expect('Escape in an in-cell editor discards the draft', () => !document.querySelector('#portal textarea') && !cell(0,0));
grid().applyWorkbook({name:'Cached formula',formulaCount:1,sheets:[{name:'Data',headerRow:false,rows:10,columns:2,cells:[
  {col:0,row:0,kind:'number',text:'2',formula:'B1+1'}, {col:1,row:0,kind:'number',text:'1'}
]}]});
await expect('the formula fixture opens', () => grid().analysisSource().name==='Cached formula / Data');
choose(0,0);
const hint=()=>document.getElementById(field.getAttribute('aria-describedby'));
const heldHint='Formula results are on hold. The formulas of this workbook are not calculated here. The formula engine is unavailable. Formula: B1+1';
const heldFormula=()=>field.disabled && hint()?.title===heldHint && hint().textContent===heldHint;
await expect('without a calculation channel the read-only cell explains the hold and shows the formula',heldFormula);
grid().setCellText({col:1,row:0,text:'4'});
await expect('editing a precedent leaves the unavailable formula on hold',()=>cell(1,0)==='4' && heldFormula());
grid().undo();
await expect('Undo cannot verify the original cache without a calculation channel',()=>cell(1,0)==='1' && heldFormula());
// Focus entering a blank selection used to leave the status showing the
// requested cell but point both the editor and the next write at A1.
grid().applyWorkbook({name:'Go To',sheets:['First','Visits'].map(name=>({
  name,rows:100,columns:6,headerRow:false,cells:cells([['Visit'],['keep','target']])
}))});
await expect('Go To workbook opens',()=>!!sheet('Visits'));
const frame=()=>new Promise(resolve=>requestAnimationFrame(resolve));
for (const name of ['Visits','First']) {
  const tab=sheet(name);
  tab.focus(); tab.click();
  await expect('new tab has no current cell',()=>tab.getAttribute('aria-selected')==='true' && field.disabled);
  await frame();
  const {token}=grid().worksheetCommand('inspect');
  // Exercise both normal timing and the case where WebKit delivers the
  // focus frame before the selection render can run.
  const raf=window.requestAnimationFrame, pending=[];
  if (name==='First') window.requestAnimationFrame=callback=>pending.push(callback);
  let go;
  try { go=grid().worksheetCommand('goToCell',{address:'$B$2'},token); }
  finally { window.requestAnimationFrame=raf; }
  for (const callback of pending) callback(performance.now());
  if (!go.ok) throw Error(go.message);
  await frame(); await frame(); await frame();
  await expect('first Go To on '+name+' selects B2 in both the grid and the editor',()=>
    status()==='B2' && label()==='B2' && field.value===cell(1,1) && grid().worksheetCommand('inspect').address==='B2');
}
input(field,'edited B2'); key(field,'Enter');
await expect('the edit following Go To reaches only B2',()=>cell(1,1)==='edited B2' && cell(0,0)==='Visit');
// Focus outside the grid, as when a worksheet command finishes.
choose(1,1);
await expect('ready to freeze the first row',()=>label()==='B2');
if (!grid().worksheetCommand('freezePanes').ok) throw Error('Could not freeze B2');
await frame(); await frame();
grid().clearSelection();
sheet('First').focus();
await expect('no selected cell before clicking a frozen row',()=>field.disabled);
document.querySelector('.dvn-scroller').scrollTop=400;
const frozen=()=>document.querySelector('.frozen-rows button[aria-label^="C1 "]');
await expect('C1 is visible on the frozen row',()=>!!frozen());
frozen().dispatchEvent(new MouseEvent('mousedown',{bubbles:true,cancelable:true,button:0,buttons:1}));
await frame(); await frame();
await expect('frozen click from an empty selection keeps C1',()=>label()==='C1' && grid().worksheetCommand('inspect').address==='C1');
return checks.map(message => 'PASS: '+message).join('\n');
