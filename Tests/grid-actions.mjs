// Synthetic driver using only production Grid modules and the workbook driver.
import fs from 'node:fs';
import path from 'node:path';
import readline from 'node:readline';
import {spawn} from 'node:child_process';
import assert from 'node:assert/strict';
import {WorkbookStore} from '../Grid/workbook.mjs';
import {decodeSnapshot,encodeSnapshot} from '../Grid/snapshot.mjs';
import {planWriteBack} from '../Grid/write-back.mjs';
import {worksheetAction,prepareShift} from '../Grid/worksheet-actions.mjs';
import {appearanceAction,readPageSetup,applyPageSetup} from '../Grid/worksheet-appearance.mjs';
import {worksheetView,hiddenPasteAddress} from '../Grid/worksheet-view.mjs';
import {parseDelimited,columnName} from '../Grid/store.mjs';
import {WorksheetClipboard,clipboardCells} from '../Grid/worksheet-clipboard.mjs';
import {displayText} from '../Grid/number-format.mjs';
const [folder,driver,mode,library]=process.argv.slice(2);
const child=spawn(driver,[library],{stdio:['pipe','pipe','inherit']});
const output=readline.createInterface({input:child.stdout})[Symbol.asyncIterator]();
const book=new WorkbookStore();
let id,checks=0;
async function request(action,extra) {
  child.stdin.write(JSON.stringify({action,...extra})+'\n');
  const response=await output.next();
  assert(!response.done,'Workbook driver exited during '+action);
  const reply=JSON.parse(response.value);
  if(reply.error) console.log('Request failed',action);
  assert(!reply.error,reply.error);
  return reply;
}
async function open(name) {
  const manifest=await request('open',{path:path.join(folder,name+'.xlsx'),snapshot:folder});
  for (const sh of manifest.sheets) {
    sh.columnar=decodeSnapshot(fs.readFileSync(sh.snapshot)).sheets[0]?.columns??[];
    delete sh.snapshot;
  }
  id=manifest.id;
  book.load(manifest);
  assert(book.backed && !book.worksheetEdits());
}
const rect=(x=0,y=0,width=1,height=1)=>({current:{cell:[x,y],range:{x,y,width,height}},rows:[],columns:[]});
const data=()=>book.sheets[0].store;
function apply(command,selection=rect(),options={},sheet=0,appearance=false) {
  const result=(appearance?appearanceAction:worksheetAction)(book,sheet,selection,command,options);
  assert(result.changed,command+' did not change the worksheet');
  book.changed();
}
const view=(command,selection,options,sheet)=>apply(command,selection,options,sheet,true);
async function preflight(plan) {
  const reply=await request('validateInserts',{id,...plan});
  assert(reply.ok);
  checks++;
  return reply;
}
async function structural(command,selection=rect(),options={},sheet=0) {
  const {filled}=await preflight(prepareShift(book,sheet,selection,command,options));
  apply(command,selection,{...options,filled},sheet);
}
async function write(title,values,position='FirstColumn',range=null,sheet=0) {
  const target=book.sheets[sheet],store=target.store;
  const plan=planWriteBack(store,[{columns:1,lengths:[values.length],cells:[title,...values].map((v,row)=>({col:0,row,text:String(v),kind:row?'number':'text'}))}],position,range,{backed:book.backed});
  assert.equal(plan.inserts.length,1);
  await applyPlan(target,plan);
}
async function applyPlan(target,plan) {
  const store=target.store;
  const inserts=book.sheets.map(sh=>({name:sh.name,inserts:[...sh.store.inserts,...(sh===target?plan.inserts:[])]})).filter(sh=>sh.inserts.length);
  await preflight({inserts,worksheetEdits:book.worksheetEdits(target,plan.inserts)});
  assert(store.apply(plan.edits,Math.max(store.rows,plan.rows),Math.max(store.columns.length,plan.cols),plan.inserts));
  book.changed();
}
async function save(name, reopen=true) {
  const {sheets}=book.exportColumns();
  const snapshot=path.join(folder,name+'.sdcol');
  fs.writeFileSync(snapshot,encodeSnapshot(sheets));
  const info={snapshot,worksheetEdits:book.worksheetEdits(),inserts:sheets.filter(s=>s.inserts?.length).map(({name,inserts})=>({name,inserts}))};
  const reply=await request('save',{path:path.join(folder,name+'.xlsx'),existing:!reopen,id,...info});
  assert(reply.ok);
  if (!reopen) return;
  await request('close',{id});
  await open(name);
}
function history() {
  const capture=()=>JSON.stringify([book.export(),book.worksheetEdits(),book.exportColumns().sheets.map(s=>s.inserts)]);
  const expected=capture();
  assert(book.undo()>=0);
  assert.notEqual(capture(),expected);
  assert(book.redo()>=0);
  assert.equal(capture(),expected);
}
const frame=count=>({
  columns:count,lengths:Array(count).fill(1),
  cells:Array.from({length:count},(_,col)=>[
    {col,row:0,text:'Out '+(col+1),kind:'text'},
    {col,row:1,text:String((col+1)*100),kind:'number'}
  ]).flat()
});
try {
  await open('seed');
  switch(mode) {
    // Entries as they are typed in the United Kingdom, in the seed and in a new workbook. What the cells show and give the editor has to
    // be the same when a saved file is opened again.
    case 'typed': {
      globalThis.statsDirectRegion={order:'dmy',separator:'/',decimalComma:false,currency:'£'};
      const typed=JSON.parse(fs.readFileSync(path.join(folder,'typed.json'),'utf8'));
      const shown=()=>typed.map(([c,r])=>{
        const store=data(),kind=store.kind(c,r);
        return [store.entry(c,r),kind,displayText(store.get(c,r),kind,store.formats.get(c+','+r)?.numberFormat)];
      });
      const enter=()=>{ assert(data().type(typed));book.changed();history(); };
      enter();
      const before=shown();
      await save('saved');
      assert.deepEqual(shown(),before);
      await request('close',{id});id=undefined;
      book.load({name:'Untitled',formulaCount:0,sheets:[{name:'Sheet 1',columns:8,rows:200,headerRow:false,cells:[]}]});
      enter();
      const fresh=shown();
      await save('new',false);
      await open('new');
      assert.deepEqual(shown(),fresh);
      break;
    }
    case 'ruleHistory': {
      const file = name=>path.join(folder,name+'.xlsx');
      async function checkpoint(name) {
        await save('seed',false);
        fs.copyFileSync(file('seed'),file(name));
      }
      await structural('insertRow',rect(0,4));
      await checkpoint('first');
      assert.equal(book.undo(),0);
      book.changed();
      await checkpoint('undo');
      assert.equal(book.redo(),0);
      book.changed();
      await checkpoint('redo');
      await structural('insertRow',rect(0,6));
      await checkpoint('second');
      assert.equal(book.undo(),0);
      book.changed();
      await checkpoint('undo2');
      assert.equal(book.redo(),0);
      book.changed();
      await checkpoint('saved');
      await request('close',{id});
      await open('saved');
      assert.equal(data().get(0,6),'');
      assert.equal(data().get(0,7),'6');
      break;
    }
    case 'sortReplace': {
      apply('sort',rect(0,0,6,3),{key:0,header:true});
      for (const [col,query,replacement] of [[1,'12','99'],[2,'2026','2025'],[3,'15','34'],[4,'TRUE','FALSE']])
        apply('replace',rect(col,1),{query,replacement});
      data().apply([[5,1,'13']]);
      book.changed();
      history();
      await save('saved');
      assert.deepEqual([1,2,3,4,5].map(col=>data().kind(col,1)),['number','datetime','timespan','boolean','text']);
      break;
    }
    case 'navigate': {
      const go=address=>worksheetAction(book,0,rect(),'goToCell',{address});
      const before=data().undoStack.length;
      assert.deepEqual(go('$B$3').cell,[1,2]);
      assert.throws(()=>go('XFE1'),/outside|address/i);
      assert.equal(data().undoStack.length,before);
      apply('hideRows',rect(0,1));
      assert.throws(()=>go('B2'),/hidden/i);
      const [x,y]=go('b3').cell;
      apply('fillRight',rect(x,y,2));
      history();
      await save('saved');
      assert.equal(data().get(2,2),'16');
      assert.throws(()=>go('B2'),/hidden/i);
      break;
    }
    case 'extra': {
      const plan=planWriteBack(data(),[frame(3)],'ReplaceSelection',{columns:[0,1]},{backed:true});
      assert.deepEqual(plan.inserts,[{col:2,count:1}]);
      await applyPlan(book.sheets[0],plan);
      history();
      await save('saved');
      assert.equal(data().get(3,1),'one');
      break;
    }
    case 'guard': {
      const s=data();
      const ranges=xs=>xs.map(x=>[x.firstColumn,x.firstRow,x.lastColumn,x.lastRow]).sort();
      assert.deepEqual(ranges(s.mergedRegions),[[1,2,2,2],[1,6,1,7]]);
      assert.deepEqual(ranges(s.formulaRegions),[[4,11,5,11]]);
      assert(s.apply([[0,1,'91','number']]));
      // Each second column would cut a merge or an array, even at a
      // physically absent child, or overwrite a single ordinary formula.
      const rejected=[];
      for (const col of [1,2,3,4,5]) {
        const before=JSON.stringify([book.export(),book.worksheetEdits(),s.version]);
        try {
          planWriteBack(s,[frame(2)],'ReplaceSelection',{columns:[0,col]},{backed:true});
        } catch (e) {
          assert.match(e.message,/merg|formula|array/i);
          rejected.push(col);
        }
        assert.equal(JSON.stringify([book.export(),book.worksheetEdits(),s.version]),before);
      }
      assert.deepEqual(rejected,[1,2,3,4,5]);
      // A later frame must not clear the first result's destination either.
      const oversized={columns:1,lengths:[1048577],cells:[]};
      assert.throws(()=>planWriteBack(s,[frame(1),oversized],'ReplaceSelection',{columns:[0]},{backed:true}));
      assert.equal(s.get(0,1),'91');
      assert.equal(book.undo(),0);
      assert.equal(s.get(0,1),'1');
      assert.equal(book.redo(),0);
      assert.equal(s.get(0,1),'91');
      await save('saved');
      break;
    }
    case 'tabs': {
      await structural('insertSheet',rect(),{},1);
      await structural('renameSheet',rect(),{name:"Study's controls"},0);
      const extra=book.sheets[1].store;
      extra.apply([[0,0,'Test','text'],[0,1,'45','number']]);
      view('insertComment',rect(0,1),{text:'new tab'},1);
      await structural('deleteSheet',rect(),{confirmed:true},3);
      apply('lockSheet',rect(),{},1);
      await save('saved');
      assert.deepEqual(book.sheets.map(s=>s.name),["Study's controls",'Sheet 1','Reference']);
      assert(book.sheets[1].store.locked);
      apply('lockSheet',rect(),{},1);
      assert(book.sheets[1].store.apply([[0,1,'46','number']]));
      apply('lockSheet',rect(),{},1);
      await save('second');
      assert(book.sheets[1].store.locked && book.sheets[1].store.get(0,1)==='46');
      break;
    }
    case 'mixed': {
      data().apply([[1,2,'35','number']]);
      view('insertComment',rect(1,2),{text:'changed before shift'});
      view('formatCells',rect(1,2),{format:{italic:true,align:'right',background:'#BADA55',numberFormat:'0.00'}});
      view('autoFitWidth',rect(1),{widths:[{col:1,width:24.25}]});
      await write('Output A',[7,8,9]);
      history();
      await structural('insertRow',rect(0,2));
      history();
      data().apply([[1,2,'100','number'],[2,2,'28','number']]);
      await write('Output B',[21,24,26,27],'AfterSelection',{columns:[1]});
      history();
      assert.equal(data().get(3,3),'35');
      view('hideComment',rect(3,3));view('showComment',rect(3,3));
      view('freezePanes',rect(1,1));
      view('sheetSettings',rect(),{headings:false,gridLines:false});
      apply('hideRows',rect(1,2));
      apply('hideColumns',rect(4));
      await save('saved');
      assert.equal(data().comments.get('3,3').text,'changed before shift');
      assert(data().comments.get('3,3').visible);
      assert.equal(data().comments.get('3,1').text,'existing value');
      assert.equal(data().widths.get(3),24.25);
      assert.equal(data().formats.get('3,3').background,'#BADA55');
      assert.equal(data().get(3,3),'35');
      assert.deepEqual(data().freeze,{col:1,row:1});
      assert(!data().settings.headings && !data().settings.gridLines);
      apply('unhideRows',rect(1,1));
      apply('unhideColumns',rect(3,1));
      view('deleteComment',rect(3,3));history();
      await save('second');
      assert.equal(data().comments.size,1);
      assert.deepEqual(data().hiddenSpans,[]);
      break;
    }
    case 'shift': {
      await structural('insertCells',rect(2,1),{direction:'down'});
      await structural('deleteSpecial',rect(2,2),{direction:'up'});
      await structural('insertCells',rect(1,3),{direction:'right'});
      await structural('deleteSpecial',rect(2,3),{direction:'left'});
      await structural('insertColumn',rect(2,1));
      await structural('deleteColumn',rect(2,1));
      await structural('deleteRow',rect(0,4));
      history();
      await save('saved');
      assert.equal(data().get(2,1),'');
      assert.equal(data().get(2,2),'two');
      assert.equal(data().get(1,3),'');
      assert.equal(data().get(2,3),'three');
      break;
    }
    case 'linkShift': {
      apply('sort',rect(0,0,3,4),{key:1,descending:true,header:true});
      history();
      await structural('insertColumn',rect(0,0));
      await structural('insertRow',rect(0,1));
      history();
      await save('saved');
      assert.deepEqual([...data().hyperlinks.keys()].sort(),['1,3','1,4']);
      break;
    }
    case 'sort': {
      apply('hideRows',rect(1,2));
      const selection=rect(0,0,3,4), options={key:1,descending:true,header:true};
      const before=JSON.stringify([book.export(),book.worksheetEdits(),data().undoStack.length,data().version]);
      assert.throws(()=>apply('sort',selection,options),/^Error: Row 3 is hidden/);
      assert.equal(JSON.stringify([book.export(),book.worksheetEdits(),data().undoStack.length,data().version]),before);
      apply('unhideRows',selection);
      apply('sort',selection,options);
      history();
      apply('replace',rect(2,1,1,3),{query:'three',replacement:'edited',all:true});
      history();
      await save('saved');
      assert.equal(data().get(1,1),'18');assert.equal(data().get(1,2),'16');assert.equal(data().get(1,3),'12');
      assert.equal(data().get(2,1),'edited');
      assert(!data().formats.get('1,1')?.bold);
      assert(data().formats.get('1,3')?.bold);
      assert.equal(data().comments.get('1,3').text,'existing value');
      break;
    }
    case 'sortIds':
    case 'sortManual':
    case 'sortMixed':
    case 'sortForeign':
    case 'sortFormula': {
      // B contains hidden IDs. Except for sortIds, row 4 was manually hidden.
      // In the mixed case the merged run of hidden rows is 3, 4, 5, but
      // only 3 and 5 were filtered out. While the filter is on, all three stay in place.
      const range=rect(0,0,3,8), options={key:0,header:true};
      if (mode==='sortMixed') {
        view('autoFilter',range,{column:2,header:true,mode:'equals',query:'keep'});
        await save('filtered');
        assert.equal(data().autoFilter.column,2);
      }
      const records=()=>Array.from({length:9},(_,row)=>[
        ...[0,1,2,3].map(col=>data().get(col,row)), data().comments.get('1,'+row)?.text,
        !!data().formats.get('1,'+row)?.bold
      ]);
      const before=records();
      assert.throws(()=>apply('sort',range,{key:1,header:true}),/visible/i);
      if (mode==='sortManual') {
        assert.throws(()=>apply('sort',range,{...options,confirmed:true}),/^Error: Row 4 is hidden/);
        assert.deepEqual(records(),before);
        assert.equal(data().undoStack.length,0);
        apply('unhideRows',range);
      }
      const spans=structuredClone(data().hiddenSpans);
      if (mode==='sortFormula') {
        assert.throws(()=>apply('sort',range,options),/formula/i);
        assert.deepEqual(records(),before);
        assert.equal(data().undoStack.length,0);
      } else {
        if (mode==='sortForeign') assert(data().filterRowsBlocked);
        apply('sort',range,options);
        const after=records();
        assert.notDeepEqual(after,before);
        assert.equal(book.undo(),0);
        assert.deepEqual(records(),before);
        assert.deepEqual(data().hiddenSpans,spans);
        assert.equal(book.redo(),0);
        assert.deepEqual(records(),after);
      }
      assert.deepEqual(data().hiddenSpans,spans);
      const sorted=records();
      await save('saved');
      assert.deepEqual(records(),sorted);
      assert.deepEqual(data().hiddenSpans,spans);
      if (mode==='sortMixed') {
        assert.equal(data().autoFilter.query,'keep');
        view('autoFilter',range,{clear:true});
        history();
        await save('second');
        assert.deepEqual(records(),sorted);
        assert.equal(data().autoFilter,null);
      }
      break;
    }
    case 'reset': {
      const paste=(mode)=>{
        const clip=new WorksheetClipboard();
        const text=clip.capture(data(),[1],[0],3);clip.written(3,44);
        assert(clip.paste(data(),{row:i=>i+1,col:i=>i+1},{text,mode,changeCount:44}).changed);
        history();
      };
      paste('formats');
      const req=readPageSetup(book,0);
      const pageSetup={...req.pageSetup,orientation:'landscape',left:1.125,blackAndWhite:true};
      assert(applyPageSetup(book,0,{...req,pageSetup}));history();
      await save('saved');
      assert(!data().formats.get('1,1')?.bold);
      assert.equal(data().comments.get('1,1').text,'existing value');
      assert.deepEqual(readPageSetup(book,0).pageSetup,pageSetup);
      view('formatCells',rect(1,1),{format:{bold:true}});
      paste('all');
      await save('second');
      assert(!data().formats.get('1,1')?.bold);
      assert(!data().comments.has('1,1'));
      assert.equal(data().get(1,1),'1');
      break;
    }
    case 'copyColumns':
    case 'copyRows':
    case 'copyAll':
    case 'copyMixed':
    case 'copyForeign': {
      const foreign=mode==='copyForeign';
      if (foreign) assert(data().filterRowsBlocked);
      else {
        view('autoFilter',rect(0,0,5,8),{column:4,header:true,mode:'equals',query:'keep'});
        await save('filtered');
        assert.equal(data().autoFilter.column,4);
      }
      // The visible rows end at 8. B9 is a manually hidden ID outside the
      // filter. Implicit copies must include it when provenance is known.
      const store=data(), width=store.columns.length, spans=structuredClone(store.hiddenSpans);
      const visible=worksheetView(store).visibleUsedRows();
      assert.equal(visible,8);
      const rows=foreign?[0,1,5,7]:[0,1,3,5,6,7];
      const axis=length=>({length,items:[[0,length]]});
      const n=mode==='copyRows'||mode==='copyAll'?width:5;
      const selection={
        copyColumns:{columns:axis(5),rows:[]},
        copyRows:{columns:[],rows:axis(8)},
        copyAll:rect(0,0,width,visible),
        copyMixed:rect(0,0,5,8),
        copyForeign:{columns:axis(5),rows:[]}
      }[mode];
      if (mode==='copyAll' || mode==='copyColumns') rows.push(8);
      const cells=clipboardCells(store,selection,mode==='copyAll'), cols=Array.from({length:n},(_,i)=>i);
      assert.deepEqual(cells.rows,rows);
      assert.deepEqual(cells.cols,cols);
      assert.equal(cells.hiddenRows,foreign?0:rows.includes(8)?2:1);
      assert.equal(cells.hiddenColumns,1); // populated B, blank C, blank J
      assert.equal(cells.includesHiddenRows,!foreign);
      assert(cells.includesHiddenColumns);
      const clip=new WorksheetClipboard();
      const text=clip.capture(store,cells.rows,cells.cols,1);
      assert.deepEqual(parseDelimited(text),rows.map(r=>cols.map(c=>store.get(c,r))));
      assert.doesNotMatch(text,/skip/);
      clip.written(1,42);
      assert.equal(store.undoStack.length,0);
      // Paste A:E (hidden B:C) starting at G11 (hidden J). A blank gap
      // overwrites a marker. Row 14 stays hidden but receives its record.
      const markers=[[8,11,'old gap','text'],[9,13,'old value','text']];
      if (!foreign) markers.push([7,14,'old record','text']); // overwritten by blank row 7
      assert(store.apply(markers,Math.max(store.rows,17),Math.max(width,6+n)));
      book.changed();
      const target=worksheetView(store), range=rect(6,10).current.range;
      assert.equal(hiddenPasteAddress(target,6,10,text,range),'G11:'+columnName(6+n-1)+(10+rows.length));
      const read=()=>rows.map((_,i)=>cols.map(c=>data().get(c+6,i+10)));
      const before=read(), expected=parseDelimited(text);
      const prior=JSON.stringify([book.export(),book.worksheetEdits()]);
      assert(clip.paste(store,target.pasteAt(6,10,range),{mode:'all',text,changeCount:42}).changed);
      book.changed();
      assert.deepEqual(read(),expected);
      assert.equal(book.undo(),0);
      assert.deepEqual(read(),before);
      assert.equal(JSON.stringify([book.export(),book.worksheetEdits()]),prior);
      assert(!data().comments.has('7,12'));
      assert.equal(book.redo(),0);
      assert.deepEqual(read(),expected);
      assert.deepEqual(data().hiddenSpans,spans);
      await save('saved');
      assert.deepEqual(read(),expected);
      assert.deepEqual(data().hiddenSpans,spans);
      if (foreign) assert(data().filterRowsBlocked);
      else assert.equal(data().autoFilter.query,'keep');
      break;
    }
    // New cells look the same on the page as in the file that is saved, whether the look above them is that of the file or of this session.
    case 'looks': {
      const look=(c,r)=>data().formats.get(c+','+r)||{}, looks=(rows,columns=[0,1,2,3])=>rows.map(r=>columns.map(c=>({...look(c,r)})));
      const [heading,first,second]=looks([0,1,2]);
      assert(heading[0].bold&&first[1].numberFormat==='0.0%'&&!second[1].bold);
      await structural('insertRow',rect(0,2,1,2));
      assert.deepEqual(looks([2,3,4]),[first,first,second]);
      history();
      assert(data().type([[1,2,'5']]));book.changed();
      assert.equal(data().entry(1,2),'5%');                                    // read in the format that the cell took
      view('formatCells',rect(1,4),{format:{bold:true,fontName:'Arial',fontSize:12,background:'#BADA55'}});  // an unsaved look
      const edited=looks([4])[0];
      await structural('insertRow',rect(0,5));
      assert.deepEqual(looks([5]),[edited]);
      await structural('insertCells',rect(1,3,2,1),{direction:'down'});
      assert.deepEqual(looks([3],[1,2]),[first.slice(1,3)]);
      await structural('insertCells',rect(2,1),{direction:'right'});
      const {numberFormat,...plain}=first[1];
      assert(numberFormat);assert.deepEqual(look(2,1),plain);
      await structural('insertRow',rect(0,1));
      assert.deepEqual(looks([1]),[heading]);
      await structural('insertRow',rect(0,0));
      assert.deepEqual(looks([0]),[[{},{},{},{}]]);
      const shown=()=>looks(Array.from({length:12},(_,r)=>r),[0,1,2,3,4]),before=shown();
      await save('first');
      assert.deepEqual(shown(),before);
      // Right under the headings of a table: the number formats of the data, and otherwise the look of the headings.
      {
        const table=book.sheets[1].store,at=(c,r)=>({...(table.formats.get(c+','+r)||{})});
        const headings=[1,2].map(c=>at(c,1)),rows=[1,2].map(c=>at(c,2));
        await structural('insertRow',rect(0,2),{},1);
        const expected=headings.map((h,i)=>{const {numberFormat:_,...rest}=h;return rows[i].numberFormat?{...rest,numberFormat:rows[i].numberFormat}:rest;});
        assert.deepEqual([1,2].map(c=>at(c,2)),expected);
        await save('saved');
        const again=book.sheets[1].store;
        assert.deepEqual([1,2].map(c=>({...(again.formats.get(c+',2')||{})})),expected);
      }
      break;
    }
    // A column inserted in an Excel table has its heading at once, as in Excel. The heading is text that can be typed over.
    case 'headings': {
      const headings=row=>[1,2,3,4,5,6].map(c=>data().get(c,row));
      await structural('insertColumn',rect(2,3,2));
      assert.deepEqual(headings(1),['Group','Column1','Column2','Dose','Double','']);
      history();
      assert(data().type([[2,1,'Week']]));book.changed();
      await structural('insertRow',rect(0,0));
      await structural('insertColumn',rect(3,3));
      const after=headings(2);
      assert.deepEqual(after,['Group','Week','Column3','Column2','Dose','Double']);
      history();
      await save('saved');
      assert.deepEqual(headings(2),after);
      break;
    }
    // A row inserted in an Excel table has the formulas of its calculated columns at once, as in Excel.
    case 'tables': {
      const formulas=()=>[2,3,4,5,6,7].map(r=>data().formula(3,r)||'');
      const before=formulas(),count=book.formulaCells;
      await structural('insertRow',rect(0,4));
      const after=formulas();
      assert.deepEqual(after,['C3*2','C4*2','C5*2','C5*2','C6*2','']);
      assert(data().readOnly(3,4)&&data().formulaUnavailable(3,4)&&!data().readOnly(2,4));
      assert.equal(book.formulaCells,count+1);
      assert(book.undo()>=0);assert.deepEqual(formulas(),before);
      assert(book.redo()>=0);assert.deepEqual(formulas(),after);
      history();
      assert(data().type([[1,4,'C'],[2,4,'25']]));book.changed();
      await structural('insertCells',rect(1,2,3,2),{direction:'down'});
      assert.deepEqual(formulas(),['C3*2','C4*2',...after.slice(0,4)]);
      await structural('insertRow',rect(0,20),{},0);
      await structural('renameSheet',rect(),{name:'Trial data'},0);
      assert.deepEqual(formulas(),['C3*2','C4*2',...after.slice(0,4)]);
      await structural('deleteRow',rect(0,3));
      assert.deepEqual(formulas(),['C3*2',...after.slice(0,5)]);
      await save('saved');
      assert.deepEqual(formulas(),[3,4,5,6,7,8].map(r=>`C${r}*2`));
      break;
    }
    case 'clipboard': {
      apply('fillDown',rect(2,1,1,3));
      apply('clearSelection',rect(2,3));
      const clip=new WorksheetClipboard();
      const text=clip.capture(data(),[1],[1],1);clip.written(1,42);
      assert(clip.paste(data(),{row:i=>i+2,col:i=>i+1},{text,mode:'all',changeCount:42}).changed);
      history();
      await save('saved');
      assert.equal(data().comments.get('1,2').text,'existing value');
      assert(data().formats.get('1,2').bold);
      assert.equal(data().get(1,2),'12');
      assert.equal(data().get(2,2),'one');
      assert.equal(data().get(2,3),'');
      break;
    }
  }
  await request('close',{id});
  console.log('PASS',mode,'preflights',checks);
} finally {
  child.stdin.end();
}
