import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {rDataTables} from './r-data.mjs';
import {canSaveTabularDocument} from './graphical-book.mjs';
import {encodeSnapshot, decodeSnapshot} from './snapshot.mjs';
import {worksheetAction} from './worksheet-actions.mjs';

const visible = (name='A') => ({name,columns:1,rows:4,headerRow:true,cells:[{row:0,col:0,kind:'text',text:'Heading'},{row:1,col:0,kind:'number',text:'3'}]});
const book = (...sheets) => {
 const w=new WorkbookStore();
 w.load({name:'Study.RData',sheets});
 return w;
};
const hidden = () => ({...visible('SECRET_TAB'),hidden:true,rObjectName:'SECRET_PROFILE',rRowNames:['SECRET_PERSON'],rColumns:[{type:'integer'}]});
const checkSnapshot = (a) => decodeSnapshot(encodeSnapshot(a.sheets)).sheets;
test('all-table mode excludes hidden object names, column payloads and row names while retaining visible sheet order',()=>{
 const w=book(visible('One'),hidden(),visible('Two'));
 const a=rDataTables(w);
 assert.deepEqual([a.tables.map(t=>t.name),checkSnapshot(a).map(t=>t.name)],[['One','Two'],['One','Two']]);
 assert.doesNotMatch(JSON.stringify(a.tables),/SECRET/);
});
test('hidden tab is ignored before R integrity validation or cell reads',()=>{
 const w=book(hidden(),visible());
 w.sheets[0].store.get=()=>assert.fail('hidden sheet read');
 assert.equal(rDataTables(w).tables.length,1);
});
test('current-sheet request uses physical index and refuses a hidden tab',()=>{
 const w=book(visible('One'),hidden(),visible('Two'));
 assert.equal(rDataTables(w,2).tables[0].name,'Two');
 assert.throws(()=>rDataTables(w,1),/visible worksheet/i);
});
test('stale current-sheet request refuses cleanly',()=>{
 const w=book(visible());
 for(const index of [2,-1,null,0.5,'0'])assert.throws(()=>rDataTables(w,index),/visible worksheet/i);
});
test('no visible tab refuses before trying to write',()=>{
 assert.throws(()=>rDataTables(book(hidden())),/visible worksheet/i);
});
test('omitted tab cannot be silently saved back as a complete RData document',()=>{
 assert.equal(canSaveTabularDocument(book(visible(),hidden()),'rdata'),false);
 assert.equal(canSaveTabularDocument(book(visible(),visible('Two')),'rdata'),true);
});
const gap=(first,last=first,columns=false)=>({first,last,columns});
const typed=(extra={})=>({
  name:'Study',columns:4,rows:6,csvRows:6,headerRow:true,rNaLevelMembers:true,
  rObjectName:'population',rObjectType:'data.frame',
  rColumns:[{type:'integer'},{type:'factor',levels:['SECRET_LEVEL'],ordered:false},
    {type:'factor',levels:['mild','severe','unused'],naLevel:2,ordered:true},
    {type:'POSIXct',tzone:'Europe/London'}],
  hiddenSpans:[gap(1,1,true),gap(2),gap(4)],cells:[
    ...['ID','SECRET_COLUMN','Severity','Stamp'].map((text,col)=>({col,row:0,text,kind:'text'})),
    ...[1,2,3,4,5].flatMap(row=>[
      {col:0,row,text:String(10+row),kind:'number'},
      {col:1,row,text:'SECRET_LEVEL',kind:'text'},
      {col:2,row,text:['','mild','severe','','severe',''][row],kind:[3,5].includes(row)?'blank':'text',...(row===3?{rNaLevel:true}:row===5?{rMissing:true}:{})},
      {col:3,row,text:'2024-01-0'+row+' 00:00:00',kind:'datetime',rRaw:String(100000+row)+'.01'}
    ])],
  ...extra
});
function verify(data,out=[0,1,2],naMember=true){
 const [id,factor,stamp]=out;
 const t=data.tables[0], r=checkSnapshot(data)[0].columns;
 assert.doesNotMatch(JSON.stringify(t),/SECRET/i);
 assert.equal(t.name,'population');
 assert.equal(t.rows,3);
 assert.deepEqual(out.map(i=>t.columns[i].type),['integer','factor','POSIXct']);
 assert.deepEqual(out.map(i=>r[i].col),out);
 assert.deepEqual(t.columns[factor].levels,['mild','severe','unused']);
 assert.equal(t.columns[factor].naLevel,2);
 assert.equal(t.columns[factor].ordered,true);
 assert.equal(t.columns[stamp].tzone,'Europe/London');
 assert.deepEqual([...r[factor].extras],naMember?[[1,'{"rNaLevel":true}'],[2,'{"rMissing":true}']]:[[2,'{"rMissing":true}']]);
 assert.deepEqual([...r[stamp].extras.values()].map(v=>JSON.parse(v).rRaw),['100001.01','100003.01','100005.01']);
 assert.deepEqual([...r[id].rows],[0,1,2]);
 assert.deepEqual([...r[id].rows].map((_,i)=>r[id].texts.get(i)??String(r[id].nums[i])),['11','13','15']);
}
test('filtered R records keep aligned row names, missing markers, type and metadata',()=>{
 const w=book(typed({rRowNames:['101','SECRET_ROW','103','SECRET_ROW_2','105'],rRowNamesType:'integer',rNaLevelMembers:true}));
 const data=rDataTables(w);
 verify(data);
 assert.deepEqual(data.tables[0].rowNames,['101','103','105']);
 assert.equal(data.tables[0].rowNamesType,'integer');
 assert.equal(canSaveTabularDocument(w,'rdata'),false);
 const s=w.sheets[0].store;
 s.apply([[0,1,'74']]);
 assert.throws(()=>rDataTables(w),/explicit row names/i);
 s.undo();
 verify(rDataTables(w));
});
test('hidden header falls back to physical Excel letters without revealing titles',()=>{
 const sheet=typed();
 sheet.hiddenSpans.push(gap(0));
 const data=rDataTables(book(sheet));
 verify(data);
 assert.deepEqual(data.tables[0].columns.map(c=>c.name),['Column A','Column C','Column D']);
});
test('inserted result columns shift hidden physical columns, metadata and original markers on Undo and Redo',()=>{
 const sheet=typed({rNaLevelMembers:false});
 // This table contains a defined but unused NA level. An actual NA-level
 // member would make the edited table ineligible for R export.
 sheet.cells=sheet.cells.map(x=>x.rNaLevel?{col:x.col,row:x.row,text:'mild',kind:'text'}:x);
 const w=book(sheet),s=w.sheets[0].store;
 const insert=()=>s.apply([[0,0,'Result'],[0,1,'21'],[0,3,'23'],[0,5,'25']],s.rows,5,[{col:0,count:1}]);
 verify(rDataTables(w),[0,1,2],false);
 insert();
 const after=rDataTables(w);
 verify(after,[1,2,3],false);
 assert.deepEqual(after.tables[0].columns.map(c=>c.name),['Result','ID','Severity','Stamp']);
 assert.equal(after.tables[0].columns[0].type,'double');
 s.undo();
 verify(rDataTables(w),[0,1,2],false);
 s.redo();
 verify(rDataTables(w),[1,2,3],false);
});
test('manual shift of an imported R table is refused',()=>{
 const w=book(typed());
 const selection={current:{cell:[0,0],rangeStack:[],range:{x:0,y:0,width:1,height:2}},rows:[],columns:[]};
 assert.throws(()=>worksheetAction(w,0,selection,'insertColumn'),/R table/i);
});
test('all hidden columns refuse, all hidden rows contain no row names or values',()=>{
 const rows=book(typed({hiddenSpans:[gap(1,5),gap(1,1,true)],rRowNames:['a','b','c','d','e']}));
 const data=rDataTables(rows,0);
 assert.equal(data.tables[0].rows,0);
 assert.deepEqual(data.tables[0].rowNames,[]);
 for(const c of checkSnapshot(data)[0].columns)assert.equal(c.rows.length,0);
 assert.throws(()=>rDataTables(book(typed({hiddenSpans:[gap(0,3,true)]}))),/at least one column/i);
});
test('an inserted result cannot bypass the R table identity guard for NA-level members',()=>{
 const w=book(typed()), s=w.sheets[0].store;
 s.apply([[0,0,'Result'],[0,1,'7']],s.rows,5,[{col:0,count:1}]);
 assert.throws(()=>rDataTables(w),/NA level/);
 s.undo();
 verify(rDataTables(w));
});
test('visibility alone does not edit R cells or drop declared factor levels, even those no longer observed',()=>{
 const w=book(typed()),s=w.sheets[0].store;
 const initial=s.hiddenSpans;
 const before=rDataTables(w);
 s.hiddenSpans=[];
 const full=rDataTables(w);
 s.hiddenSpans=initial;
 const after=rDataTables(w);
 assert.deepEqual(before,after);
 assert.equal(full.tables[0].rows,5);
 assert.equal(full.tables[0].columns.length,4);
 assert.deepEqual(full.tables[0].columns[2],after.tables[0].columns[1]);
 assert.equal(after.sheets[0].columns[1].texts.has(1),false);
});
