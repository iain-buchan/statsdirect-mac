// A date or a time is a number in Excel, and the number format of its cell alone says how it reads. The worksheet shows its text, to the
// millisecond, and keeps the number beneath with every digit: through every edit, Undo, a recovery and a save.
import test from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {kindIndex} from './store.mjs';
import {timeText} from './number-format.mjs';
import {worksheetAction} from './worksheet-actions.mjs';
import {worksheetView} from './worksheet-view.mjs';
import {WorksheetClipboard, knownCells} from './worksheet-clipboard.mjs';
import {WorksheetJournal} from './worksheet-recovery.mjs';
import {encodeSnapshot, decodeSnapshot} from './snapshot.mjs';
import {columnValues, snapshotColumns} from './analysis-source.mjs';

const MOMENT=45000.123456789, PART=1/7, SPAN=10/7;
const block=(x,y,width=1,height=1)=>({current:{cell:[x,y],range:{x,y,width,height},rangeStack:[]},columns:[],rows:[]});
// A cell as the workbook reader gives it.
const cell=(col,row,number,kind='number',date1904=false)=>({col,row,text:kind==='number'?String(number):timeText(number,kind,date1904),kind,...(kind==='number'?{}:{number})});
const FORMATS=[[0,0,'yyyy-mm-dd h:mm'],[0,1,'h:mm'],[0,2,'[h]:mm']].map(([col,row,numberFormat])=>({col,row,numberFormat}));
function opened(sheet={}, book={}, steps) {
  const w=new WorkbookStore();
  w.load({id:'times',name:'Times.xlsx',sheets:[{name:'Data',rows:100,columns:4,headerRow:false,styles:FORMATS,
    cells:[cell(0,0,MOMENT,'datetime'),cell(0,1,PART,'timespan'),cell(0,2,SPAN,'timespan'),cell(1,0,3),cell(1,1,1),cell(1,2,2)],...sheet}],...book});
  const journal=new WorksheetJournal(), {store}=w.sheets[0], log=[];
  journal.begin(w,'trial',steps);
  const change=make=>{const made=make(); w.changed(); log.push(journal.record(w).recoveryStep); return made;};
  return {w,store,log,change,run:(command,area,options={})=>change(()=>worksheetAction(w,0,area,command,options)),
    at:(c,...rows)=>rows.map(r=>store.numberAt(c,r)), read:(c,...rows)=>rows.map(r=>store.kind(c,r)+' '+store.get(c,r))};
}
// What a save sends, as the writer reads it.
const saved=w=>{const {sheets}=decodeSnapshot(encodeSnapshot(w.exportColumns().sheets));
  return Object.fromEntries(sheets[0].columns.flatMap(c=>Array.from(c.rows,(row,i)=>[c.col+','+row,[c.kinds[i],c.nums[i],c.texts.get(i)]])));};

test('the number beneath a date or a time goes with its cell, whatever moves or copies it',()=>{
  const copy=(p,mode,from,to)=>p.change(()=>{const clipboard=new WorksheetClipboard(), text=clipboard.capture(p.store,[from[1]],[from[0]],'copy');
    clipboard.written('copy',1); return clipboard.paste(p.store,worksheetView(p.store).pasteAt(...to),{mode,text,changeCount:1});});
  const ways={
    sorted:[p=>p.run('sort',block(0,0,2,3),{keys:[{key:1}],header:false}),[0,0,PART],[0,1,SPAN],[0,2,MOMENT]],
    'filled down':[p=>p.run('fillDown',block(0,0,1,3)),[0,1,MOMENT],[0,2,MOMENT]],
    'filled to the right':[p=>p.run('fillRight',block(0,1,3,1)),[1,1,PART],[2,1,PART]],
    'pasted with all of it':[p=>copy(p,'all',[0,0],[2,4]),[2,4,MOMENT]],
    'pasted as a value':[p=>copy(p,'values',[0,2],[2,4]),[2,4,SPAN]],
    'on another row':[p=>p.run('insertRow',block(0,0)),[0,1,MOMENT],[0,2,PART],[0,3,SPAN]],
    'on another row, back again':[p=>{p.run('insertRow',block(0,1));p.run('deleteRow',block(0,1));},[0,0,MOMENT],[0,1,PART],[0,2,SPAN]],
    'its neighbour replaced':[p=>p.run('replace',block(0,0,1,3),{query:'2023-03-15',replacement:'2023-03-16',all:true}),[0,1,PART],[0,2,SPAN]]
  };
  for (const [name,[make,...expected]] of Object.entries(ways)) {
    const p=opened(), numbers=()=>expected.map(([c,r])=>p.store.numberAt(c,r)), before=numbers();
    make(p);
    assert.deepEqual(numbers(),expected.map(x=>x[2]),name);
    assert.deepEqual(expected.map(([c,r])=>/^(datetime|timespan)$/.test(p.store.kind(c,r))),expected.map(()=>true),name);
    const steps=p.log.length;
    for (let i=0;i<steps;i++) p.change(()=>p.w.undo());
    assert.deepEqual(numbers(),before,name+', taken back');
    for (let i=0;i<steps;i++) p.change(()=>p.w.redo());
    assert.deepEqual(numbers(),expected.map(x=>x[2]),name+', made again');
    // Cells that a save writes afresh carry their number too.
    const file=saved(p.w);
    for (const [c,r,number] of expected) if (file[c+','+r]) assert.equal(file[c+','+r][1],number,name+', in the file');
    // A recovery makes the same steps again from what was recorded of them.
    if (!p.log.every(step=>typeof step==='string')) continue;
    const again=opened({},{},p.log);
    assert.deepEqual(expected.map(([c,r])=>again.store.numberAt(c,r)),numbers(),name+', recovered');
  }
});
test('a date replaced by another one with the same text is another value: the save writes it',()=>{
  const p=opened(), other=MOMENT+1e-10;
  assert.deepEqual(saved(p.w),{});
  assert.equal(p.change(()=>p.store.apply([[0,0,p.store.get(0,0),'datetime',other]])),true);
  assert.equal(p.store.get(0,0),timeText(MOMENT,'datetime'));
  assert.deepEqual(saved(p.w),{'0,0':[kindIndex('datetime'),other,p.store.get(0,0)]});
  p.change(()=>p.w.undo());
  assert.deepEqual([p.at(0,0),saved(p.w)],[[MOMENT],{}]);
  assert.equal(p.store.apply([[0,0,p.store.get(0,0),'datetime',MOMENT]]),false,'the same number is no change');
});
test('another number format makes a date of a number and a number of a date at once, and Undo and Redo do so too',()=>{
  const p=opened(), dates=p.read(0,0,1,2), format=(numberFormat,x,width=1)=>p.run('formatCells',block(x,0,width,3),{format:{numberFormat}});
  assert.equal(p.store.changeFormats(null),false);
  format('General',0);
  assert.deepEqual(p.read(0,0,1,2),['number '+MOMENT,'number '+PART,'number '+SPAN]);
  format('0.00',0);
  assert.deepEqual(p.at(0,0,1,2),[MOMENT,PART,SPAN]);
  format('dd/mm/yyyy hh:mm',0,2);
  // Excel has no date for a number below 1: it stays the number that it is. A whole number is a date in this format too.
  assert.deepEqual(p.read(0,0,1,2),[dates[0],'number '+PART,'datetime '+timeText(SPAN,'datetime')]);
  assert.deepEqual(p.read(1,0,1,2),['datetime 1900-01-03 00:00:00','datetime 1900-01-01 00:00:00','datetime 1900-01-02 00:00:00']);
  format('[h]:mm',0,2);
  assert.deepEqual([...p.at(0,0,1,2),...p.at(1,0,1,2)],[MOMENT,PART,SPAN,3,1,2]);
  assert.deepEqual(p.read(1,0,1,2),['timespan 3.00:00:00','timespan 1.00:00:00','timespan 2.00:00:00']);
  // Only the formats differ from the file, so a save writes these and no value.
  assert.deepEqual(Object.keys(saved(p.w)),['0,0','1,0','1,1','1,2']);
  for (let i=0;i<4;i++) p.change(()=>p.w.undo());
  assert.deepEqual([p.read(0,0,1,2),p.read(1,0,1,2)],[dates,['number 3','number 1','number 2']]);
  for (let i=0;i<4;i++) p.change(()=>p.w.redo());
  assert.deepEqual(p.read(1,0,1,2),['timespan 3.00:00:00','timespan 1.00:00:00','timespan 2.00:00:00']);
});
test('formats pasted over dates and numbers count at once too, and a pasted number shows as its own cell did',()=>{
  const p=opened(), dates=p.read(0,0,1,2);
  const copy=(mode,from,to)=>p.change(()=>{const clipboard=new WorksheetClipboard(), text=clipboard.capture(p.store,[from[1]],[from[0]],'copy');
    clipboard.written('copy',1); return clipboard.paste(p.store,worksheetView(p.store).pasteAt(...to),{mode,text,changeCount:1});});
  copy('formats',[1,0],[0,0]); copy('formats',[0,2],[1,1]);
  assert.deepEqual([...p.read(0,0),...p.read(1,1)],['number '+MOMENT,'timespan 1.00:00:00']);
  copy('all',[1,1],[0,1]); copy('values',[0,2],[1,0]);
  assert.deepEqual([...p.read(0,1),...p.read(1,0)],['timespan 1.00:00:00','timespan '+timeText(SPAN,'timespan')]);
  assert.deepEqual([p.at(0,0,1),p.at(1,0,1)],[[MOMENT,1],[SPAN,1]]);
  for (let i=0;i<4;i++) p.change(()=>p.w.undo());
  assert.deepEqual([p.read(0,0,1,2),p.read(1,0,1,2)],[dates,['number 3','number 1','number 2']]);
  for (let i=0;i<4;i++) p.change(()=>p.w.redo());
  assert.deepEqual([p.at(0,0,1),p.at(1,0,1),p.read(0,1)],[[MOMENT,1],[SPAN,1],['timespan 1.00:00:00']]);
});
test('a time too short for its text is a time like any other, with its number beneath, as the file reader has it',()=>{
  const p=opened({cells:[cell(0,1,1e-9),cell(0,2,-1e-9)],styles:[]});
  p.run('formatCells',block(0,1),{format:{numberFormat:'h:mm'}}); p.run('formatCells',block(0,2),{format:{numberFormat:'[h]:mm'}});
  assert.deepEqual([p.read(0,1,2),p.at(0,1,2)],[['timespan 00:00:00','timespan 00:00:00'],[1e-9,-1e-9]]);
});
test('the name of a column stays what it is when its column takes a date format, and texts stay texts',()=>{
  const p=opened({headerRow:true,styles:[],cells:[cell(0,0,2020),cell(0,1,43831.5),{col:0,row:2,text:'n/a',kind:'text'},{col:0,row:3,text:'007',kind:'text'}]});
  p.run('formatCells',block(0,0,1,4),{format:{numberFormat:'yyyy-mm-dd',bold:true}});
  assert.deepEqual(p.read(0,0,1,2,3),['number 2020','datetime 2020-01-01 12:00:00','text n/a','text 007']);
  assert.deepEqual([0,1].map(r=>p.store.formats.get('0,'+r)),[{bold:true},{numberFormat:'yyyy-mm-dd',bold:true}]);
});
test('a value put in a cell stays what it was given as: the cell takes a format of its own where it had one for something else',()=>{
  const p=opened(), looks=()=>[0,1,2].map(r=>p.store.formats.get('0,'+r)?.numberFormat), first=looks();
  p.change(()=>p.store.apply([[0,0,'7','number'],[0,1,'2.5'],[0,2,timeText(MOMENT,'datetime'),'datetime',MOMENT]]));
  assert.deepEqual([p.read(0,0,1,2),looks()],[['number 7','number 2.5','datetime '+timeText(MOMENT,'datetime')],['General','General','m/d/yy h:mm']]);
  p.change(()=>p.w.undo());
  assert.deepEqual([p.at(0,0,1,2),looks()],[[MOMENT,PART,SPAN],first]);
  p.change(()=>p.w.redo());
  assert.deepEqual([p.at(0,0,1,2),looks()],[[7,2.5,MOMENT],['General','General','m/d/yy h:mm']]);
  const again=opened({},{},p.log);
  assert.deepEqual([again.at(0,0,1,2),[0,1,2].map(r=>again.store.formats.get('0,'+r)?.numberFormat)],[[7,2.5,MOMENT],['General','General','m/d/yy h:mm']]);
  // A cell of hours and minutes holds a day and its time as it is: 1900-01-03 12:30 is what the file would give.
  p.change(()=>p.store.apply([[0,1,timeText(MOMENT,'datetime'),'datetime',MOMENT]]));
  p.change(()=>p.w.undo()); p.change(()=>p.w.undo());
  p.change(()=>p.store.apply([[0,1,timeText(MOMENT,'datetime'),'datetime',MOMENT]]));
  assert.deepEqual([p.read(0,1),looks()[1]],[['datetime '+timeText(MOMENT,'datetime')],'h:mm']);
});
test('a sort that brings a cell the time it has already, without its format, gives it one of its own',()=>{
  const p=opened({cells:[cell(0,0,2),cell(0,1,1),cell(1,0,PART,'timespan'),cell(1,1,PART,'timespan')],styles:[{col:1,row:0,numberFormat:'h:mm'}]});
  const time='timespan '+timeText(PART,'timespan'), looks=()=>[0,1].map(r=>p.store.numberFormatAt(1,r));
  p.run('sort',block(0,0,2,2),{keys:[{key:0}],header:false});
  assert.deepEqual([p.at(0,0,1),p.read(1,0,1),p.at(1,0,1),looks()],[[1,2],[time,time],[PART,PART],['[h]:mm:ss','h:mm']]);
  p.change(()=>p.w.undo());
  assert.deepEqual([p.at(0,0,1),p.read(1,0,1),looks()],[[2,1],[time,time],['h:mm',undefined]]);
});

test('cells copied in Excel bring the numbers of their dates and times',()=>{
  const p=opened(), text=[timeText(MOMENT,'datetime'),timeText(PART,'timespan'),'5'];
  const copied=knownCells('15/03/2023\t03:25\t5',{excel:{rows:1,columns:3,hiddenRows:[],hiddenColumns:[],formats:['dd/mm/yyyy','hh:mm'],
    cells:[{column:0,rows:[0],kinds:[3],values:[text[0]],formats:[0],numbers:[MOMENT]},{column:1,rows:[0],kinds:[4],values:[text[1]],formats:[1],numbers:[PART]},{column:2,rows:[0],kinds:[1],values:[5],formats:[-1]}]}});
  assert.ok(copied.cell,'the cells of the copy are known');
  p.change(()=>p.store.paste(1,5,'15/03/2023\t03:25\t5','\t',undefined,copied));
  assert.deepEqual([1,2,3].map(c=>p.store.numberAt(c,5)),[MOMENT,PART,5]);
  assert.deepEqual([1,2,3].map(c=>p.store.kind(c,5)),['datetime','timespan','number']);
});
test('a workbook that counts from 1904 keeps its own numbers and rebases dates for a derived worksheet',()=>{
  const cells=[cell(0,0,MOMENT,'datetime',true),cell(0,1,PART,'timespan',true)], [day,time]=cells.map(c=>c.text);
  const p=opened({date1904:true,cells});
  p.change(()=>p.store.apply([[0,0,'1','number']])); p.change(()=>p.w.undo());
  assert.deepEqual(p.at(0,0,1),[MOMENT,PART]);
  p.run('fillDown',block(0,0,1,2));
  assert.deepEqual(saved(p.w),{'0,1':[kindIndex('datetime'),MOMENT,day]});
  // One that was opened from an older format is saved as a new workbook.
  const old=opened({date1904:true,cells},{id:undefined}), file=saved(old.w);
  assert.deepEqual([file['0,0'],file['0,1']],[[kindIndex('datetime'),NaN,day],[kindIndex('timespan'),PART,time]]);
  const {nums}=old.store.columnRecords([0])[0];
  assert.deepEqual(nums,[MOMENT+1462,PART]);
});
test('the source columns in a derived worksheet retain precise dates, signed durations and time-only values',()=>{
  const days=[46000+1e-9,46000+4e-9,1462,1462.5], times=[1e-9,-1e-9,PART,-SPAN];
  for(const date1904 of [false,true]) {
    const original=days.map(n=>date1904?n-1462:n);
    const cells=[...original.map((n,r)=>cell(0,r,n,'datetime',date1904)), ...times.map((n,r)=>cell(1,r,n,'timespan',date1904)),
      cell(2,0,-3), {col:2,row:1,text:'2020-06-05 12:00:00',kind:'datetime'}, {col:2,row:2,text:'1850-01-01',kind:'datetime'}];
    const p=opened({date1904,styles:[],cells});
    assert.equal(p.store.get(0,0),p.store.get(0,1));
    const columns=snapshotColumns(p.w,0,{columns:[0,1,2],rowOffset:1,header:true});
    const columnar=decodeSnapshot(encodeSnapshot([{name:'Derived',columns}])).sheets[0].columns;
    const q=opened({headerRow:true,styles:[],cells:[],columnar},{id:undefined});
    assert.deepEqual(p.at(0,0,1,2,3),original);
    assert.deepEqual(q.read(0,1,2,3,4),p.read(0,0,1,2,3));
    const read=columnValues(q.w,0,{columns:[0,1],first:2,last:5});
    assert.deepEqual(read.columns.map(c=>c.serials),[days,times]);
    assert.deepEqual(q.at(2,1,2,3),[-3,43987.5,NaN]);
    const file=saved(q.w);
    for(let i=0;i<days.length;i++) {
      assert.equal(file['0,'+(i+1)][1],days[i]);
      assert.equal(file['1,'+(i+1)][1],times[i]);
    }
  }
});
test('a held or pending formula date cannot enter a derived worksheet as a number',()=>{
  const p=opened({date1904:true,cells:[{...cell(0,0,MOMENT,'datetime',true),formula:'45000+0.123456789'}]});
  const copy=()=>snapshotColumns(p.w,0,{columns:[0]});
  p.store.localCalculation=true;
  p.store.formulasStale=true;
  assert.throws(copy,/A1/);
  p.store.formulasStale=false;
  p.store.calcErrors=new Map([['0,0','held']]);
  p.store.calcWarnings=new Map([['0,0','held']]);
  assert.throws(copy,/A1.*on hold/);
  assert.equal(p.store.readOnly(0,0),true);
});
test('new rows show dates and times as the row above them, also where the page knows the formats of the file by their runs alone',()=>{
  const numberFormats={codes:['h:mm','yyyy-mm-dd'],cells:[0,0,9,0, 0,10,19,1]};
  const p=opened({styles:[],stylesOmitted:true,numberFormats,cells:[cell(0,0,PART,'timespan')]}), format=(...rows)=>rows.map(r=>p.store.numberFormatAt(0,r));
  p.run('insertRow',block(0,3)); p.run('insertRow',block(0,4)); p.run('insertRow',block(0,12));
  assert.deepEqual(format(2,3,4,5,11,12,13,21,22,23),['h:mm','h:mm','h:mm','h:mm','h:mm','h:mm','yyyy-mm-dd','yyyy-mm-dd','yyyy-mm-dd',undefined]);
  p.run('insertRow',block(0,0));
  assert.deepEqual(format(0,1),[undefined,'h:mm'],'no row above');
  p.run('insertColumn',block(0,0));
  assert.deepEqual([p.store.numberFormatAt(0,1),p.store.numberFormatAt(1,1)],[undefined,'h:mm'],'the column beside gives no number format');
});
