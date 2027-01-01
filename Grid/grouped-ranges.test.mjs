import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {analysisMetadata, pickedGroupRanges, columnValues} from './analysis-source.mjs';
import {groupedRangeInput, groupRangeRoles} from './grouped-ranges.mjs';
import {worksheetInputFrom, worksheetSliceInput, refusedWorksheetAnswer} from './operation-data.mjs';

const prompt={groupIdentifiers:'single'};
function worksheet() {
  const book=new WorkbookStore();
  const cells=(col,first,values)=>values.map((v,i)=>({col,row:first-1+i,text:String(v),kind:typeof v==='number'?'number':'text'}));
  book.load({name:'Ranges.xlsx',sheets:[
    {name:'Data',columns:3,rows:30,headerRow:false,cells:[
      ...cells(0,2,[11,19,34,50]),...cells(0,12,['A','A','B','B']),...cells(1,2,['X','Y','X','Y']),
      ...cells(2,12,['Group','A','B','B'])]},
    {name:'Outcome',columns:2,rows:30,headerRow:false,cells:cells(0,5,[2,3,5,8])}
  ]});return book;
}
function range(book,sheet,x,first,last,role,heading) {
  const store=book.sheets[sheet].store;
  const selection={columns:[],range:{x,y:first-1,width:1,height:last-first+1},
    revision:{workbook:book.revision,sheet:store.version,headerRow:!!store.headerRow}};
  return {...pickedGroupRanges(book,sheet,selection)[0],role,heading};
}
function read(book, choices, p=prompt) {
  const source=analysisMetadata(book,0,{columns:[]}), pending=groupedRangeInput(source,choices,p);
  return worksheetInputFrom(pending,columnValues(book,1,pending.request));
}
test('role choices bind independent extents including the same physical column, preserving category text and data order',()=>{
  const book=worksheet(), ids=range(book,0,0,12,15,'id'), values=range(book,0,0,2,5,'data');
  for(const choices of [[ids,values],[values,ids]]){
    const answer=read(book,choices);
    assert.deepEqual(answer.columns[0].values,['11','19','34','50']);
    assert.deepEqual(answer.groupIdentifiers[0].values,['A','A','B','B']);
    assert.deepEqual(answer.slices.map(o=>[o.role,o.sheetName,o.firstRow,o.lastRow]),[['data','Data',2,5],['id','Data',12,15]]);
    assert.deepEqual(refusedWorksheetAnswer(analysisMetadata(book,1,{columns:[]}),answer).slices,answer.slices);
  }
  const reused=read(book,[values,{...values,role:'id'}]);
  assert.deepEqual(reused.groupIdentifiers[0].values,reused.columns[0].values);
  assert.throws(()=>read(book,[ids,{...values,role:''}]),/Choose a role/);
});
test('later plain, separate and grouped reads all check the earlier sheet even after refreshing the current sheet',()=>{
  const book=worksheet();
  const earlierRead=columnValues(book,0,{sheet:0,columns:[0],first:2,last:5}).revision;
  const requests=()=>{
    const data=range(book,1,0,5,8,'data'), id=range(book,0,0,12,15,'id');
    return [{sheet:1,columns:[0],first:5,last:8},
      {sheet:1,sheetName:data.sheetName,revision:data.revision,slices:[data]},
      groupedRangeInput(analysisMetadata(book,1,{columns:[]}),[data,id],prompt).request];
  };
  for (const request of requests()) assert.ok(columnValues(book,1,{...request,earlierRead}).columns.length);
  book.sheets[0].store.apply([[0,2,'999']]);
  for (const request of requests()) {
    assert.ok(columnValues(book,1,request).columns.length);
    assert.throws(()=>columnValues(book,1,{...request,earlierRead}),/changed after an earlier selection/);
  }
});
test('one cell by itself is not a range for a role; two cells are',()=>{
  const book=worksheet();
  assert.throws(()=>range(book,0,0,2,2,'data'),/single cell/);
  assert.deepEqual([range(book,0,0,2,3,'data')].map(r=>[r.firstRow,r.lastRow]),[[2,3]]);
});
test('treatment, block, composite ID and covariance roles are explicit; cross-sheet picks are read from their recorded sheets',()=>{
  const book=worksheet(), id=range(book,0,0,12,15,'id'), value=range(book,0,0,2,5,'data'),
    block=range(book,0,1,2,5,'block'), outcome=range(book,1,0,5,8,'outcome');
  for(const mode of ['treatmentAndBlock','groupAndSubgroup']){
    const p={groupIdentifiers:mode};
    assert.deepEqual(groupRangeRoles(p).map(r=>r.key),['id','block','data']);
    assert.deepEqual(read(book,[value,block,id],p).blockIdentifiers[0].values,['X','Y','X','Y']);
  }
  const p={groupIdentifiers:'covariance'};
  assert.deepEqual(groupRangeRoles(p).map(r=>r.key),['id','outcome','data']);
  const answer=read(book,[value,id,{...block,role:'id'},outcome],p);
  assert.equal(answer.groupIdentifiers.length,2);assert.deepEqual(answer.outcomeColumns[0].values,['2','3','5','8']);
  book.sheets[1].store.apply([[0,4,'999']]);
  assert.throws(()=>read(book,[value,id,outcome],p),/worksheet has changed/);
});
test('an empty leading numeric cell is a heading only when the ID rows prove it; a missing observation at an offset stays missing',()=>{
  const book=worksheet(), id=range(book,0,2,12,15,'id','first');
  const store=book.sheets[0].store;
  store.apply([[1,12,'1'],[1,13,'2'],[1,14,'3']]);
  const fresh=range(book,0,2,12,15,'id','first');
  const answer=read(book,[fresh,range(book,0,1,12,15,'data')]);
  assert.deepEqual(answer.groupIdentifiers[0].values,['A','B','B']);
  assert.equal(answer.slices[0].hasTitle,true);assert.deepEqual(answer.columns[0].values,['1','2','3']);
  const elsewhere=read(book,[fresh,range(book,0,0,1,4,'data')]);
  assert.equal(elsewhere.slices[0].hasTitle,false);assert.deepEqual(elsewhere.columns[0].values,['','11','19','34']);
  assert.throws(()=>read(book,[id,range(book,0,1,12,15,'data')]),/changed/);
});
test('paired numeric ranges with a selected peer title exclude a proven blank header before offering padding',()=>{
  const book=worksheet(), store=book.sheets[0].store;
  store.apply([[1,8,'Before'],[1,9,'11'],[1,10,'19'],[2,9,'10'],[2,10,'20']]);
  const slices=[range(book,0,1,9,11,'data','first'),range(book,0,2,9,11,'data','sheet')];
  const request={sheet:0,sheetName:'Data',revision:slices[0].revision,slices,alignPeerTitles:true};
  const result=columnValues(book,0,request);
  assert.deepEqual(result.columns.map(c=>[c.values,c.origin.hasTitle]),[[['11','19'],true],[['10','20'],true]]);
  request.slices[1]={...request.slices[1],firstRow:8,lastRow:10};
  assert.deepEqual(columnValues(book,0,request).columns[1].values,['','','10']);
});
test('an empty cell above the rows to match is the heading of a column that starts with it',()=>{
  const book=worksheet(), store=book.sheets[0].store;
  store.apply([[1,9,'11'],[1,10,'19'],[1,11,'12']]);
  const prompt={supportsSlices:true,minColumns:1,maxColumns:200,mode:'NumericPreserveRows',length:3,matchedRows:{first:10,last:12}};
  const taken=(first,last,change={})=>{
    const slice=range(book,0,1,first,last,'data','sheet');
    const source={lazy:true,sheet:0,sheetName:'Data',revision:slice.revision};
    const {values,origin}=columnValues(book,0,worksheetSliceInput(source,[slice],{...prompt,...change}).request).columns[0];
    return [values,origin.hasTitle];
  };
  assert.deepEqual(taken(9,12),[['11','19','12'],true]);
  assert.deepEqual(taken(10,12),[['11','19','12'],false]);
  assert.deepEqual(taken(9,14),[['11','19','12','',''],true],'the empty rows below are for the engine to leave out');
  assert.deepEqual(taken(8,11),[['','','11','19'],false],'only the row just above');
  assert.deepEqual(taken(9,12,{matchedRows:{first:9,last:11}}),[['','11','19','12'],false],'a missing first value stays one');
  assert.deepEqual(taken(9,12,{mode:'CategoryReplaceMissing'}),[['','11','19','12'],false]);
});
test('the accepted group record omits an unselected label above an identifier range',()=>{
  const book=worksheet(), store=book.sheets[0].store;
  store.apply([[0,10,'Unselected label']]);
  const ids=range(book,0,0,12,15,'id'), values=range(book,0,0,2,5,'data');
  assert.equal(ids.nearby.label,'Unselected label');
  assert.ok(!JSON.stringify(read(book,[ids,values])).includes('Unselected label'));
  assert.equal(read(book,[{...ids,heading:'nearby'},values]).groupIdentifiers[0].title,'Unselected label');
});
test('grouped reads check both roles for workbook errors and missing formula results, while ignoring the gap',()=>{
  const book=new WorkbookStore();
  book.load({name:'Errors.xlsx',sheets:[{name:'Data',columns:2,rows:16,headerRow:false,cells:[
    {col:0,row:1,text:'11',kind:'number'},{col:0,row:2,text:'12',kind:'number'},
    {col:0,row:5,text:'#REF!',kind:'error'},
    {col:0,row:8,text:'',kind:'blank',formula:'SUM(B4:B6)'},
    {col:0,row:11,text:'A',kind:'text'},{col:0,row:12,text:'B',kind:'text'}
  ]}]});
  const value=range(book,0,0,2,3,'data'), id=range(book,0,0,12,13,'id');
  assert.deepEqual(read(book,[id,value]).columns[0].values,['11','12']);
  for(const role of ['data','id']){
    const other=role==='id'?value:id;
    assert.throws(()=>read(book,[other,range(book,0,0,6,7,role)]),/Excel errors/);
    assert.throws(()=>read(book,[other,range(book,0,0,9,10,role)]),/Recalculate/);
  }
});
