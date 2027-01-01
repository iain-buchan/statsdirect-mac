import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {MAX_ROWS} from './store.mjs';
import {readEntry, pastedNumber} from './typed-entry.mjs';
import {displayText} from './number-format.mjs';
import {worksheetView} from './worksheet-view.mjs';
import {appearanceAction, fittedWidths, columnPixels} from './worksheet-appearance.mjs';

const rect = (x=0,y=0,width=1,height=1) => ({current:{cell:[x,y],range:{x,y,width,height},rangeStack:[]},columns:[],rows:[]});
const make=(opts={})=>{
  const book=new WorkbookStore();
  book.load({name:'Study',sheets:[
    {name:'Data',rows:MAX_ROWS,columns:4,headerRow:true,hiddenSpans:[{first:1,last:1},{columns:true,first:1,last:1}],
      cells:[{row:0,col:0,text:'Count',kind:'text'}, {row:1,col:0,text:'hidden data do not set width',kind:'text'},
        {row:2,col:0,text:'A',kind:'text'},{row:3,col:0,text:'abc',kind:'text'},
        {row:5,col:0,text:'B',kind:'text'},{row:7,col:0,text:'Z',kind:'text'}],...opts},
    {name:'Other',rows:10,columns:2,cells:[]}]});
  const store=book.sheets[0].store;
  return {book,store};
};
const action=async(book,name,options={},selection=rect())=>{
  return appearanceAction(book,0,selection,name,options);
};

test('Freeze uses the active physical coordinate, toggles off, and has undo and redo',async()=>{
  const {book,store}=make();
  assert.equal((await action(book,'freezePanes',{},rect(2,3))).changed,true);
  assert.deepEqual(store.freeze,{col:2,row:3});
  await action(book,'freezePanes');
  assert.deepEqual(store.freeze,{col:0,row:0});
  book.undo(); assert.deepEqual(store.freeze,{col:2,row:3});
  book.redo(); assert.deepEqual(store.freeze,{col:0,row:0});
});
test('A number pasted in the way its cell shows numbers is that number, and the same text elsewhere stays text',()=>{
  const {book,store}=make({hiddenSpans:[],headerRow:false,cells:[{row:9,col:0,text:'none',kind:'text'}]});
  const codes=['0%','0.00%','#,##0.00'];
  codes.forEach((numberFormat,c)=>{for(let r=0;r<12;r++)store.formats.set(c+','+r,{numberFormat});});
  const typed=(c,text,r=0)=>{store.apply([[c,r,text]]);return [store.get(c,r),store.kind(c,r)];};
  for(const [text,number] of [['6%','0.06'],['29%','0.29'],['5.1 %','0.051'],['-7.25%','-0.0725'],['.5%','0.005'],['+100%','1'],[' 12% ','0.12']]) {
    assert.deepEqual(typed(0,text),[number,'number']);assert.deepEqual(typed(1,text),[number,'number']);
    assert.deepEqual(typed(3,text),[text,'text']);assert.deepEqual(typed(2,text),[text,'text']);
  }
  for(const [text,number] of [['1,234.5','1234.5'],['-12,345,678','-12345678'],['1,300','1300']]) {
    assert.deepEqual(typed(2,text),[number,'number']);assert.deepEqual(typed(0,text),[text,'text']);assert.deepEqual(typed(3,text),[text,'text']);
  }
  for(const text of ['1,23','12,34,567','9,007,199,254,740,993','1.234,5'])assert.deepEqual(typed(2,text),[text,'text']);
  for(const text of ['%','6%%','six%','1e3%'])assert.deepEqual(typed(0,text),[text,'text']);
  assert.deepEqual(typed(0,'0.4'),['0.4','number']);
  assert.deepEqual(typed(0,'6%',9),['6%','text']);                          // the file has text in this cell
  store.paste(0,3,'1%\t2%\t3,000\t4%\n5%\t6%\t7,000.25\t8');
  assert.deepEqual([3,4].map(r=>[0,1,2,3].map(c=>store.get(c,r))),[['0.01','0.02','3000','0.04'],['0.05','0.06','7000.25','8']]);
  book.changed();
  assert.deepEqual(book.export().sheets[0].cells.filter(c=>c.row===4).map(c=>c.kind),['number','number','number','number']);
  store.undo();assert.equal(store.get(0,4),'');store.redo();assert.equal(store.get(0,4),'0.05');
});
test('Words and names are stored as typed, over a number as in an empty cell, and a number typed with separators is that number',()=>{
  const {store}=make({hiddenSpans:[],headerRow:false,cells:[{row:0,col:0,text:'9',kind:'number'},{row:9,col:0,text:'none',kind:'text'}]});
  const typed=(text,r)=>{assert.equal(store.type([[0,r,text]]),true);const now=[store.get(0,r),store.kind(0,r)];store.undo();return now;};
  for(const r of [0,1]) {
    for(const text of ['NA','x','5 mg','1,23','0,123','3,5','1.234,5','9,007,199,254,740,993','6%%','£','5/6/7/','1e3x'])
      assert.deepEqual(typed(text,r),[text,'text']);
    for(const [text,value,kind] of [['6%','0.06','number'],['2026-03-09','2026-03-09','datetime'],['(5)','-5','number'],['10:30','10:30:00','timespan'],['yes','yes','text'],['true','TRUE','boolean']])
      assert.deepEqual(typed(text,r),[value,kind]);
    for(const [text,number] of [['1,234.5','1234.5'],['-12,345,678','-12345678'],[' 1,300 ','1300'],['+1,234.','1234'],['7','7'],['12.50','12.50'],['-','-']])
      assert.deepEqual(typed(text,r),[number,number==='-'?'text':'number']);
  }
  assert.deepEqual(typed('1,234',9),['1234','number']);assert.deepEqual(typed('5',9),['5','number']);   // over text from the file
  store.formats.set('0,9',{numberFormat:'@'});
  assert.deepEqual(typed('1,234',9),['1,234','text']);assert.deepEqual(typed('5',9),['5','text']);      // where Excel keeps text
  assert.deepEqual([typed('5',0),typed('5',1)],[['5','number'],['5','number']]);
  for(const r of [0,1])store.formats.set('0,'+r,{numberFormat:'@'});
  assert.deepEqual([typed('5',0),typed('5',1)],[['5','text'],['5','text']]);
  store.formats.clear();
  const named=make({hiddenSpans:[],headerRow:true,cells:[{row:0,col:0,text:'Share',kind:'text'},{row:1,col:0,text:'none',kind:'text'}]}).store;
  for(const r of [0,1])named.formats.set('0,'+r,{numberFormat:'0%'});
  named.type([[0,0,'2026'],[0,1,'6']]);
  assert.deepEqual([0,1].map(r=>[named.get(0,r),named.kind(0,r),named.entry(0,r)]),[['2026','text','2026'],['0.06','number','6%']]);
  assert.equal(store.get(0,0),'9');assert.equal(store.get(0,1),'');
  store.paste(0,1,'1,234');assert.deepEqual([store.get(0,1),store.kind(0,1)],['1234','number']);   // pasted text is read in the same way
});
test('A plain number typed where the worksheet shows percentages is that percentage, and an entry left as it is changes nothing',()=>{
  const {store}=make({hiddenSpans:[],headerRow:false,cells:[{row:9,col:0,text:'none',kind:'text'}]});
  for(const c of [0,1])for(let r=0;r<12;r++)store.formats.set(c+','+r,{numberFormat:c?'0.00%':'0%'});
  const typed=(c,text,r=0)=>{store.type([[c,r,text]]);return [store.get(c,r),store.kind(c,r)];};
  for(const [text,number] of [['6','0.06'],['6.5','0.065'],['-6','-0.06'],['1,200','12'],['1e2','1'],[' 12 ','0.12'],['6%','0.06'],['1e3%','10'],['0','0'],['150%','1.5'],['0.4','0.004'],['.4','0.004'],['0.99','0.0099'],['-0.4','-0.004'],['1','0.01'],['100','1'],['0.5%','0.005']]) {
    assert.deepEqual(typed(0,text),[number,'number'],text);assert.deepEqual(typed(1,text),[number,'number'],text);
  }
  for(const text of ['007','9007199254740993','1e400','NA'])assert.equal(typed(0,text)[1],'text',text);
  assert.deepEqual(typed(3,'6'),['6','number']);assert.deepEqual(typed(0,'6',9),['0.06','number']);
  store.paste(0,8,'6\t0.4');assert.deepEqual([store.get(0,8),store.get(1,8)],['6','0.4']);
  for(const [value,shown] of [['0.06','6%'],['0.07','7%'],['1.5','150%'],['0.0654321','6.54321%'],['0.3333333333333333','33.3333333333333%'],['0','0%'],['-0.25','-25%'],['1e+307','1e+307']]) {
    store.apply([[1,5,value]]);
    assert.equal(store.entry(1,5),shown);
    assert.equal(store.type([[1,5,store.entry(1,5)]]),false);assert.equal(store.get(1,5),value);
  }
  store.apply([[1,5,'6']]);assert.equal(store.entry(1,5),'600%');
  assert.equal(store.type([[1,5,'6']]),true);assert.equal(store.get(1,5),'0.06');
  store.undo();assert.equal(store.get(1,5),'6');
  store.apply([[3,5,'0.06']]);assert.equal(store.entry(3,5),'0.06');
  store.apply([[1,6,'some']]);assert.equal(store.entry(1,6),'some');assert.equal(store.entry(1,7),'');
});
test('Where the region writes a decimal comma, a typed comma is the decimal sign',()=>{
  const region={order:'dmy',separator:'.',decimalComma:true,currency:'€'}, typed=(text,format)=>Number(readEntry(text,format,{region})?.text ?? NaN);
  for(const [text,number] of [['3,5',3.5],['-0,25',-0.25],['1,234',1.234],['1.234,5',1234.5],['12.345.678,9',12345678.9],['1,234.5',1234.5],['1,234,567',1234567]])
    assert.equal(typed(text),number);
  assert.equal(typed('6,5 %','0%'),0.065);
  for(const text of ['3,','a,b','1,2,3','1.23,5','NA'])assert.equal(readEntry(text,undefined,{region}),undefined);
  assert.equal(pastedNumber('1,234','#,##0.00',region),1.234);assert.equal(pastedNumber('6,5%','0%',region),0.065);
  for(const [text,format] of [['3,5','General'],['3,5','0.00'],['6,5%',undefined],['5','0%'],['5/6/2020','0%']])assert.equal(pastedNumber(text,format,region),undefined);
});
test('Auto-fit Width measures only selected visible values and commits all widths together',async()=>{
  const {book,store}=make(), measured=[];
  const measure={measureText:text=>{measured.push(text);return {width:text.length*8};}};
  const sel=rect(0,0,3,6);
  sel.rows.hasIndex=sel.columns.hasIndex=()=>false;
  const widths=fittedWidths(store,sel,worksheetView(store),measure,false);
  assert.deepEqual(widths.map(w=>w.col),[0,2]);
  assert.ok(measured.includes('abc')&&!measured.includes('Z')&&!measured.some(t=>t.includes('hidden')));
  await action(book,'autoFitWidth',{widths},sel);
  assert.equal(store.widths.size,2);
  assert.equal(columnPixels(store.widths.get(0)),94);
  book.undo(); assert.equal(store.widths.size,0);
  book.redo(); assert.equal(store.widths.size,2);
});
test('Format Cells skips both hidden axes, merges sparse changes and refuses oversize edits',async()=>{
  const {book,store}=make();
  store.formats.set('2,2',{bold:true});
  await action(book,'formatCells',{format:{italic:true,numberFormat:'0.00'}},rect(0,0,3,3));
  assert.equal(store.formats.size,4);
  assert.deepEqual(store.formats.get('2,2'),{bold:true,italic:true,numberFormat:'0.00'});
  assert.ok(!store.formats.has('1,2')&&!store.formats.has('2,1'));
  await assert.rejects(action(book,'formatCells',{format:{bold:false}},rect(0,0,3,MAX_ROWS)),/large|limit|at most/i);
  book.undo(); assert.deepEqual([...store.formats],[['2,2',{bold:true}]]);
  book.redo(); assert.equal(store.formats.size,4);
});
test('Default Font follows the workbook and Sheet Settings apply only to the active worksheet',async()=>{
  const {book,store}=make(), other=book.sheets[1].store;
  await action(book,'defaultFont',{fontName:'Georgia',fontSize:14});
  assert.equal(other.settings.fontName,'Georgia');
  await action(book,'sheetSettings',{gridLines:false,headings:false});
  assert.equal(store.settings.headings,false);
  assert.equal(other.settings.headings,true);
  book.undo(); assert.equal(store.settings.gridLines,true);
  book.undo(); assert.equal(other.settings.fontName,'');
  book.redo(); assert.equal(other.settings.fontSize,14);
  other.locked=true;
  await assert.rejects(action(book,'defaultFont',{fontName:'Georgia',fontSize:16}),/locked/);
});
test('Comment visibility, editing and deletion are independently undoable, without touching the cell',async()=>{
  const {book,store}=make();
  await action(book,'insertComment',{text:'first'});
  assert.deepEqual(store.comments.get('0,0'),{text:'first',visible:true});
  await action(book,'hideComment'); assert.equal(store.comments.get('0,0').visible,false);
  await action(book,'showComment'); assert.equal(store.comments.get('0,0').visible,true);
  await action(book,'editComment',{text:'revised'});
  await action(book,'deleteComment'); assert.equal(store.comments.size,0);
  book.undo();assert.equal(store.comments.get('0,0').text,'revised');
  book.undo();assert.equal(store.comments.get('0,0').text,'first');
  book.redo();assert.equal(store.comments.get('0,0').text,'revised');
  assert.equal(store.get(0,0),'Count');
  await assert.rejects(action(book,'insertComment',{text:'hidden'},rect(1,1)),/visible/);
});
for (const [mode,query,hidden] of [['equals','a',[1,3,4,5]],['contains','A',[1,4,5]],['blank','',[1,2,3,5]],['nonblank','',[1,4]]]) {
  test('AutoFilter '+mode+' preserves existing hidden rows, skipped values, header and rows outside the selection',async()=>{
    const {book,store}=make(), input=store.hiddenSpans;
    const selection=rect(0,0,1,6);
    const read=store.get.bind(store);
    store.get=(c,r)=>{assert.notEqual(r,1,'must skip hidden records');return read(c,r);};
    await action(book,'autoFilter',{mode,query,column:0,header:true},selection);
    const v=worksheetView(store);
    assert.deepEqual(Array.from({length:8},(_,i)=>i).filter(r=>v.rows.rank(r)===v.rows.rank(r+1)),hidden);
    assert.equal(v.columns.at(1),2);
    assert.equal(store.autoFilter.previousSpans,input);
    await action(book,'autoFilter',{clear:true});
    assert.equal(store.hiddenSpans,input);
    book.undo();assert.equal(store.autoFilter.column,0);
    book.redo();assert.equal(store.autoFilter,null);
  });
}
test('AutoFilter refuses a stale cached formula or a column outside the selection without hiding any rows',async()=>{
  const {book,store}=make({cells:[{row:3,col:0,text:'4',kind:'number',formula:'2+2'}]});
  store.formulasStale=true;
  const opts={mode:'equals',column:0,query:'4',header:true};
  await assert.rejects(action(book,'autoFilter',opts,rect(0,0,1,5)),/Excel/);
  await assert.rejects(action(book,'autoFilter',{...opts,column:2},rect(0,0,1,5)),/visible|selection/);
  assert.equal(book.undo(),-1);
});
test('The format changes presentation alone, respecting both Excel calendars and literal numeric-looking text',async()=>{
  assert.equal(displayText('0.25','number','0.00%'),'25.00%');
  assert.equal(displayText('1234.5','number','#,##0.00'),'1,234.50');
  assert.equal(displayText('0.125','number','0.00E+00'),'1.25E-01');
  assert.equal(displayText('001','text','0.00'),'001');
  // A number in a date format is a date: what the worksheet shows is then its text, and the number stays beneath.
  for (const [date1904,...days] of [[false,'1900-02-29','1900-03-01','1900-03-01','-5','001'],[true,'1904-03-01','1904-03-02','1904-03-02','-5','001']]) {
    const {book,store}=make({date1904,headerRow:false,hiddenSpans:[],cells:[...['60','61','61.123456789','-5'].map((text,row)=>({row,col:0,text,kind:'number'})),{row:4,col:0,text:'001',kind:'text'}]});
    const state=()=>[0,1,2,3,4].map(r=>[store.kind(0,r),store.get(0,r),store.numberAt(0,r)]), before=state();
    await action(book,'formatCells',{format:{numberFormat:'yyyy-mm-dd'}},rect(0,0,1,5));
    assert.deepEqual([0,1,2,3,4].map(r=>displayText(store.get(0,r),store.kind(0,r),'yyyy-mm-dd')),days);
    assert.deepEqual([0,1,2,3,4].map(r=>store.kind(0,r)),['datetime','datetime','datetime','number','text']);
    assert.deepEqual([0,1,2,3].map(r=>store.numberAt(0,r)),[60,61,61.123456789,-5]);
    const dates=state();
    book.undo();assert.deepEqual(state(),before);
    book.redo();assert.deepEqual(state(),dates);
    await action(book,'formatCells',{format:{numberFormat:'0.00'}},rect(0,0,1,5));
    assert.deepEqual(state(),before);
  }
});
test('Printing uses the visible percent format, keeps the raw numeric value and omits hidden data',async()=>{
  const {worksheetPrintHTML}=await import('./printing.mjs');
  const {book,store}=make({cells:[{col:0,row:2,text:'0.25',kind:'number'},{col:0,row:1,text:'secret',kind:'text'}]});
  await action(book,'formatCells',{format:{numberFormat:'0.00%'}},rect(0,2));
  const html=worksheetPrintHTML(store);
  assert.match(html,/25\.00%/);
  assert.doesNotMatch(html,/secret/);
  assert.equal(store.get(0,2),'0.25');
});
test('Default Font rejects names Excel cannot save and preserves all workbook settings',async()=>{
  const {book,store}=make();
  await assert.rejects(action(book,'defaultFont',{fontName:'W'.repeat(64),fontSize:12}),/font/i);
  await assert.rejects(action(book,'defaultFont',{fontName:'Bad\x7fname',fontSize:12}),/font/i);
  assert.equal(store.settings.fontName,'');
  assert.equal(book.undo(),-1);
});
test('Whole-row AutoFilter keeps rows outside the selected interval, restores old hidden rows after edits and supports redo',async()=>{
  const {book,store}=make();
  const prior=store.hiddenSpans;
  await action(book,'autoFilter',{column:0,mode:'equals',query:'a',header:false},{rows:[2,3,4],columns:[]});
  assert.equal(worksheetView(store).rows.at(2),5);
  store.apply([[0,2,'changed']]);
  await action(book,'autoFilter',{clear:true});
  assert.equal(store.hiddenSpans,prior);
  book.undo();assert.equal(worksheetView(store).rows.at(2),5);
  book.undo();assert.equal(store.get(0,2),'A');
  book.undo();assert.equal(store.hiddenSpans,prior);
  book.redo();assert.equal(worksheetView(store).rows.at(2),5);
  book.redo();book.redo();
  assert.equal(store.get(0,2),'changed');assert.equal(store.hiddenSpans,prior);
});
test('Default Font respects a subsequent lock on another sheet for both Undo and Redo',async()=>{
  const {book,store}=make(), other=book.sheets[1].store;
  await action(book,'defaultFont',{fontName:'Georgia',fontSize:16});
  other.locked=true;
  assert.equal(book.undo(),-1);assert.equal(store.settings.fontName,'Georgia');
  other.locked=false;
  assert.equal(book.undo(),0);assert.equal(store.settings.fontName,'');
  other.locked=true;
  assert.equal(book.redo(),-1);assert.equal(other.settings.fontName,'');
  other.locked=false;
  assert.equal(book.redo(),0);assert.equal(other.settings.fontName,'Georgia');
});
test('Percentage units follow Format Cells and Undo, including mixed formats and imported styles',async()=>{
  const {localSummaryData,tutorData}=await import('./tutor-data.mjs');
  const {book}=make({hiddenSpans:[],cells:[
    {col:0,row:0,text:'Rate',kind:'text'},
    {col:0,row:1,text:'0.25',kind:'number',percent:true},
    {col:0,row:2,text:'0.5',kind:'number',percent:true}
  ],styles:[{col:0,row:1,numberFormat:'0%'},{col:0,row:2,numberFormat:'[>0]0.000%;0'}]});
  const selection={range:rect(0,1,1,2).current.range};
  function check(kind) {
    const result=tutorData(book,0,selection).columns[0];
    assert.equal(localSummaryData(book,0,selection).columns[0].localKind,kind);
    assert.equal(result.unit,kind==='percent'?'percent':undefined);
    assert.deepEqual(result.values,['0.25','0.5']);
  }
  check('percent');
  await action(book,'formatCells',{format:{bold:true}},rect(0,2)); check('percent');
  await action(book,'formatCells',{format:{numberFormat:'General'}},rect(0,1)); check('mixed');
  await action(book,'formatCells',{format:{numberFormat:'0.00'}},rect(0,2)); check('number');
  book.undo(); check('mixed'); book.undo(); check('percent'); book.redo(); check('mixed');
  await action(book,'formatCells',{format:{numberFormat:'0.00%'}},rect(0,1,1,2)); check('percent');
});
test('Paste Special Formats removes a previous percentage hint on full style reset',async()=>{
  const {localSummaryData,tutorData}=await import('./tutor-data.mjs');
  const {WorksheetClipboard}=await import('./worksheet-clipboard.mjs');
  const {book,store}=make({hiddenSpans:[],cells:[
    {col:0,row:1,text:'0.25',kind:'number',percent:true},{col:0,row:2,text:'0.5',kind:'number',percent:true},
    {col:1,row:1,text:'12',kind:'number'},{col:1,row:2,text:'13',kind:'number'}
  ],styles:[1,2].map(row=>({col:0,row,numberFormat:'0%'}))});
  const selection={range:rect(0,1,1,2).current.range}, clipboard=new WorksheetClipboard();
  const text=clipboard.capture(store,[1,2],[1],'token');
  clipboard.written('token',1);
  clipboard.paste(store,worksheetView(store).pasteAt(0,1),{mode:'formats',text,changeCount:1});
  assert.equal(localSummaryData(book,0,selection).columns[0].localKind,'number');
  assert.equal(tutorData(book,0,selection).columns[0].unit,undefined);
  assert.equal(store.get(0,1),'0.25');
  book.undo();
  assert.equal(tutorData(book,0,selection).columns[0].unit,'percent');
});
test('Whole-column AutoFilter ends at visible data and refuses an unavailable trailing formula',async()=>{
  const opts={column:0,mode:'nonblank',header:true}, selection={columns:[0],rows:[]};
  const {book,store}=make({hiddenSpans:[{first:500000,last:500000}],cells:[
    {col:0,row:0,text:'Rate',kind:'text'},{col:0,row:1,text:'2',kind:'number'},
    {col:0,row:500000,text:'private',kind:'text'}
  ]});
  const prior=store.hiddenSpans;
  await action(book,'autoFilter',opts,selection);
  assert.equal(store.autoFilter.range.height,2);
  assert.equal(store.hiddenSpans,prior);
  await action(book,'autoFilter',{clear:true});
  store.setLoaded([{col:0,row:4,text:'',kind:'number',formula:'1+2'}]);
  await assert.rejects(action(book,'autoFilter',opts,selection),/Excel/);
  assert.equal(store.hiddenSpans,prior);
});
