import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {graphicalBook, graphicalSnapshot, storeGraphicalModel, canSaveTabularDocument} from './graphical-book.mjs';
import {copilotSelection, tutorInfo, tutorData, worksheetAIData} from './tutor-data.mjs';
import {example} from '../Content/GraphicalModels/model.mjs';

const filename = 'Coaching study.xlsx';
const headings = ['Prior score','Coaching','Practice','Exam score','Survey reply'];
const ids = example().nodes.map(n => n.id);
function linked() {
  const d = example();
  d.nodes.forEach((n,i) => n.link = {workbook:filename, sheet:'Study', row:1, column:'ABCDE'[i], heading:headings[i]});
  return d;
}
function raw(extra = {}, sheet = {}) {
  const cells = headings.map((text,col) => ({row:0,col,text,kind:'text'}));
  cells.push({row:1,col:0,text:'123',kind:'number'});
  return {name:filename, sheets:[{name:'Study',rows:10,columns:5,headerRow:true,cells,...sheet}], ...extra};
}
function open(extra, sheet) {
  const book = new WorkbookStore();
  book.load(raw(extra,sheet));
  return book;
}
function save(book, options = {}) {
  return storeGraphicalModel(book, {id:'',diagram:linked(),workbookName:book.name,confirmed:ids,retain:[], ...options});
}
function fixture() {
  const w = open();
  save(w);
  return graphicalSnapshot(w);
}
const current = book => graphicalBook(book).models[0];
const node = (book,i) => current(book).diagram.nodes[i];
const noRead = () => assert.fail('Unapproved cell read');

test('ordinary books, model changes and reopening leave grid, exports and AI inputs independent', () => {
  const w = open();
  assert.equal(graphicalBook(w), null);
  assert.deepEqual(graphicalSnapshot(w), {});
  const options = {columns:[0],firstRow:2,lastRow:2};
  const capture = () => JSON.stringify([w.export(),w.exportColumns(),copilotSelection(w,0),tutorInfo(w,0),
    tutorData(w,0,{},options),worksheetAIData(w,0,{},options),w.revision,w.edited,w.sheets[0].store.version]);
  const before = capture(), d = linked();
  d.title = 'SECRET_DIAGRAM';
  const result = save(w,{diagram:d});
  assert.deepEqual(result.models[0].confirmed,ids);
  assert.equal(capture(),before);
  assert.doesNotMatch(JSON.stringify(w), /SECRET_DIAGRAM|_SDGM_/);
  d.title = 'changed'; result.models[0].diagram.title = 'changed';
  assert.equal(current(w).diagram.title,'SECRET_DIAGRAM');
  w.load(raw());
  assert.equal(graphicalBook(w),null);
});

test('portable saved envelope, renamed copy and model replacement keep IDs and links', () => {
  const snap = fixture(), {graphicalModels:m,graphicalAnchors:refs} = snap;
  const [entry] = m.models;
  assert.deepEqual(Object.keys(m).sort(),['active','format','models','version']);
  assert.equal(m.format,'StatsDirect-Workbook-DAG');
  assert.equal(m.version,1);
  assert.equal(m.active,entry.id);
  assert.match(entry.id,/^[0-9a-f]{32}$/);
  assert.ok(!('confirmed' in entry));
  assert.deepEqual(entry.diagram,linked());
  assert.equal(Object.keys(refs).length,5);
  ids.forEach((key,i) => {
    assert.match(entry.anchors[key],/^_SDGM_[0-9a-f]{32}$/);
    assert.deepEqual(refs[entry.anchors[key]],{sheet:'Study',row:1,column:'ABCDE'[i]});
  });
  const w = open({...snap,name:'Another.xlsx'}), d = current(w).diagram;
  assert.equal(d.nodes[0].link.workbook,'Another.xlsx');
  d.nodes[0].label = 'Reviewed';
  const b = save(w,{id:entry.id,diagram:d,confirmed:[],retain:ids});
  assert.equal(b.active,entry.id);
  assert.deepEqual(b.models[0].anchors,entry.anchors);
  assert.deepEqual(current(open({...graphicalSnapshot(w),name:'Another.xlsx'})).diagram,d);
});

test('trusted defined names shift independently of saved names and do not read new contents', () => {
  const snap = fixture(), [entry] = snap.graphicalModels.models;
  snap.graphicalAnchors[entry.anchors.coaching] = {sheet:'Revised',row:2,column:'A'};
  const w = open(snap,{name:'Revised'});
  w.sheets[0].store.get = noRead;
  assert.deepEqual(current(w).confirmed,['coaching']);
  assert.deepEqual(node(w,1).link,{workbook:filename,sheet:'Revised',row:2,column:'A',heading:'Coaching'});
  assert.equal(node(w,1).label,'Coaching');
  const resaved = graphicalSnapshot(w);
  assert.deepEqual(Object.keys(resaved.graphicalAnchors),[entry.anchors.coaching]);
  assert.deepEqual(resaved.graphicalModels.models[0].anchors,entry.anchors);
});

test('missing, broken and ambiguous references remain unresolved, external links stay external', () => {
  const snap = fixture(), [entry] = snap.graphicalModels.models;
  const a = snap.graphicalAnchors;
  delete a[entry.anchors.prior];
  a[entry.anchors.coaching].column = 'XFE';
  a[entry.anchors.practice].row = 0;
  a[entry.anchors.exam].sheet = 'Gone';
  delete entry.anchors.survey;
  entry.diagram.nodes[4].link.workbook = 'External.xlsx';
  const w = open(snap);
  assert.deepEqual(current(w).confirmed,[]);
  save(w,{id:entry.id,diagram:current(w).diagram,confirmed:[],retain:ids.slice(0,4)});
  assert.deepEqual(graphicalSnapshot(w),{graphicalModels:snap.graphicalModels,graphicalAnchors:{}});
  assert.equal(node(w,4).link.workbook,'External.xlsx');
  assert.deepEqual(current(w).diagram.nodes.map(n => n.link.workbook.startsWith('Missing column · ')),[true,true,true,true,false]);
  const again = current(w).diagram;
  again.nodes[0].link.workbook = w.name;   // the user links this variable again
  const updated = save(w,{id:entry.id,diagram:again,confirmed:['prior'],retain:ids.slice(1,4)});
  assert.deepEqual(updated.models[0].confirmed,['prior']);
  assert.equal(updated.models[0].anchors.prior,entry.anchors.prior);
  const ambiguous = new WorkbookStore(), source = raw(fixture());
  source.sheets.push({...source.sheets[0]});
  ambiguous.load(source);
  assert.deepEqual(current(ambiguous).confirmed,[]);
});

test('the link of a deleted column does not keep the place that the next column has now', () => {
  const snap = fixture(), [entry] = snap.graphicalModels.models, a = snap.graphicalAnchors;
  delete a[entry.anchors.practice];
  a[entry.anchors.exam].column = 'C'; a[entry.anchors.survey].column = 'D';
  const w = open({...snap, name:'Renamed.xlsx'}), before = graphicalSnapshot(w);
  assert.deepEqual(current(w).diagram.nodes.map(n => [n.link.workbook, n.link.column, n.link.heading]), [
    ['Renamed.xlsx','A','Prior score'], ['Renamed.xlsx','B','Coaching'], ['Missing column · Renamed.xlsx','C','Practice'],
    ['Renamed.xlsx','C','Exam score'], ['Renamed.xlsx','D','Survey reply']]);
  assert.deepEqual(graphicalSnapshot(w), before);
  assert.doesNotMatch(JSON.stringify(before), /Missing column/, 'the workbook keeps the diagram as it was saved');
});

test('unsafe addresses stay unconfirmed and cannot be explicitly accepted, even when text matches', () => {
  const cell = {row:0,col:0,text:'Prior score',kind:'text'};
  for (const sheet of [
    {hidden:true}, {hiddenSpans:[{columns:true,first:0,last:0}]},
    {hiddenSpans:[{columns:false,first:0,last:0}]},
    {mergedRegions:[{firstRow:0,lastRow:0,firstColumn:0,lastColumn:1}]},
    {cells:[{...cell,formula:'="Prior score"'}]}, {cells:[{...cell,kind:'error'}]}
  ]) {
    const w = open(fixture(),sheet);
    w.sheets[0].store.get = noRead;
    assert.ok(!current(w).confirmed.includes('prior'),JSON.stringify(sheet));
    const before = graphicalSnapshot(w);
    assert.throws(() => save(w,{id:current(w).id,confirmed:['prior']}), /visible worksheet|heading changed/);
    assert.deepEqual(graphicalSnapshot(w),before);
  }
});

test('letter-only addresses use a row 1 anchor and never inspect a row 1 cell', () => {
  const w = open(), d = linked();
  d.nodes.forEach(n => Object.assign(n.link,{row:0,heading:''}));
  for (const op of ['get','kind','readOnly','formula']) w.sheets[0].store[op] = noRead;
  save(w,{diagram:d});
  const snap = graphicalSnapshot(w);
  assert.ok(Object.values(snap.graphicalAnchors).every(a => a.row === 1));
  const reloaded = open(snap);
  assert.deepEqual(current(reloaded).confirmed,ids);
  assert.deepEqual(current(reloaded).diagram,d);
});

test('stale headings and mismatched workbook refuse all graph changes, confirmed renewal reads only its own cells', () => {
  const w = open(fixture()), before = graphicalSnapshot(w), entry = current(w);
  const {store} = w.sheets[0];
  store.apply([[1,0,'Changed']]);
  const calls = [], get = store.get.bind(store);
  store.get = (c,r) => { calls.push([c,r]); return get(c,r); };
  const renew = () => save(w,{id:entry.id,diagram:entry.diagram,confirmed:['prior','coaching'],retain:ids.slice(2)});
  assert.throws(renew,/heading changed/);
  assert.deepEqual(calls,[[0,0],[1,0]]);
  assert.deepEqual(graphicalSnapshot(w),before);
  entry.diagram.nodes[0].link.workbook = 'Other.xlsx';
  assert.throws(renew,/heading changed/);
  assert.equal(calls.length,2);
  entry.diagram.nodes[0].link.workbook = filename;
  entry.diagram.nodes[1].link.heading = 'Changed';
  renew();
  assert.equal(node(w,1).link.heading,'Changed');
  assert.equal(node(w,1).label,'Coaching');
  assert.deepEqual(current(w).anchors,entry.anchors);
});

test('column insertion, Undo, Redo and fresh insertion preserve distinct anchor identities', () => {
  const w = open(fixture()), {store} = w.sheets[0];
  const insert = () => store.apply([[1,0,'Inserted']],store.rows,6,[{col:1,count:1}]);
  insert();
  assert.equal(node(w,1).link.column,'C');
  const d = current(w).diagram;
  Object.assign(d.nodes[0].link,{column:'B',heading:'Inserted'});
  save(w,{id:current(w).id,diagram:d});
  const {prior,coaching} = current(w).anchors;
  const positions = () => [prior,coaching].map(id => graphicalSnapshot(w).graphicalAnchors[id]?.column);
  assert.deepEqual(positions(),['B','C']);
  store.undo();
  assert.deepEqual(positions(),[undefined,'B']);
  assert.deepEqual(current(w).confirmed,ids.slice(1));
  store.redo();
  assert.deepEqual(positions(),['B','C']);
  store.undo();
  insert();
  assert.deepEqual(positions(),[undefined,'C']);
  assert.deepEqual(current(open(graphicalSnapshot(w))).confirmed,ids.slice(1));
});

test('multiple models, active model and independent links survive reopen at the 32 model limit', () => {
  const w = open(fixture()), first = current(w);
  for (let i=1; i<32; i++) save(w);
  const full = graphicalSnapshot(w);
  assert.equal(Object.keys(full.graphicalAnchors).length,160);
  assert.equal(full.graphicalModels.active,full.graphicalModels.models[31].id);
  assert.throws(() => save(w),/32 graphical models/);
  assert.deepEqual(graphicalSnapshot(w),full);
  first.diagram.nodes[0].link = null;
  save(w,{id:first.id,diagram:first.diagram,confirmed:[],retain:ids.slice(1)});
  const updated = graphicalSnapshot(w);
  assert.equal(Object.keys(updated.graphicalAnchors).length,159);
  assert.equal(updated.graphicalModels.active,first.id);
  assert.deepEqual(graphicalSnapshot(open(updated)),updated);
});

test('invalid embedded records block overwrites without blocking access to worksheets', () => {
  for (const corrupt of [
    s => s.graphicalModelsWarning = 'Unreadable part', s => s.graphicalModels.version = 2,
    s => s.graphicalModels.format = 'other', s => s.graphicalModels.active = 'unknown',
    s => s.graphicalModels.models[0].id = 'wrong', s => s.graphicalModels.models.push(s.graphicalModels.models[0]),
    s => s.graphicalModels.models[0].diagram.edges.push(['exam','coaching']),
    s => s.graphicalModels.models[0].anchors.exam = s.graphicalModels.models[0].anchors.prior,
    s => s.graphicalModels.models[0].anchors.other = '_SDGM_'+'a'.repeat(32),
    s => s.graphicalModels.models[0].anchors.exam = '_SDGM_Invalid',
    s => s.graphicalModels.extra = 'x'.repeat(4*1024*1024)
  ]) {
    const snap = fixture();
    corrupt(snap);
    const w = open(snap);
    assert.match(w.graphicalModelsWarning,/unreadable/);
    assert.equal(w.sheets[0].store.get(0,0),'Prior score');
    assert.throws(() => graphicalBook(w),/unreadable/);
    assert.throws(() => graphicalSnapshot(w),/unreadable/);
    assert.throws(() => save(w),/unreadable/);
    w.load(raw());
    assert.deepEqual(graphicalSnapshot(w),{});
  }
});

test('a blank XFD link shifted beyond Excel limits remains unresolved until Undo', () => {
  const snap = fixture(), {prior} = snap.graphicalModels.models[0].anchors;
  snap.graphicalAnchors[prior].column = 'XFD';
  const w = open(snap,{columns:16384}), {store} = w.sheets[0];
  store.get = noRead;
  assert.equal(node(w,0).link.column,'XFD');
  store.apply([],store.rows,16384,[{col:0,count:1}]);
  assert.ok(!current(w).confirmed.includes('prior'));
  assert.equal(graphicalSnapshot(w).graphicalAnchors[prior],undefined);
  store.undo();
  assert.ok(current(w).confirmed.includes('prior'));
  assert.equal(node(w,0).link.column,'XFD');
});

test('array formula dependents remain unresolved and renewal cannot read cached results', () => {
  const w = open(fixture(),{formulaRegions:[{firstRow:0,lastRow:1,firstColumn:1,lastColumn:3}]});
  w.sheets[0].store.get = noRead;
  assert.deepEqual(current(w).confirmed,['prior','survey']);
  assert.throws(() => save(w,{id:current(w).id,confirmed:['practice']}),/heading changed/);
});

test('a deleted node drops its name, another model using the same worksheet cell is unaffected', () => {
  const w = open(fixture()), first = current(w);
  const {models:[,second]} = save(w);
  first.diagram.nodes.pop();
  first.diagram.edges = first.diagram.edges.filter(([,to])=>to!=='survey');
  save(w,{id:first.id,diagram:first.diagram,confirmed:[],retain:ids.slice(0,4)});
  const saved = graphicalSnapshot(w);
  assert.deepEqual(graphicalBook(open(saved)).models[1],second);
  assert.equal(saved.graphicalAnchors[first.anchors.survey],undefined);
  assert.deepEqual(saved.graphicalAnchors[second.anchors.survey],{sheet:'Study',row:1,column:'E'});
});

test('tabular export cannot mark unsaved, imported or unreadable workbook diagrams saved', () => {
  const eligible = w => ['csv','rds','rdata'].map(type => canSaveTabularDocument(w,type));
  const none = [false,false,false], all = [true,true,true];
  const w = open(), store = w.sheets[0].store;
  assert.deepEqual(eligible(w),all);
  const csv = store.csvFile(',');
  save(w);
  assert.deepEqual(eligible(w),none);
  assert.equal(store.csvFile(','),csv);
  assert.deepEqual(eligible(open(graphicalSnapshot(w))),none);
  assert.deepEqual(eligible(open({graphicalModelsWarning:'Invalid attachment'})),none);
  assert.deepEqual(eligible(open({graphicalModels:{format:'Unknown'}})),none);
  w.load(raw());
  assert.deepEqual(eligible(w),all);
});

test('tabular export preserves the previous rules for ordinary workbooks and R data', () => {
  const eligible = w => ['csv','rds','rdata'].map(type => canSaveTabularDocument(w,type));
  assert.deepEqual(eligible(open({id:'file'})),[false,false,false]);
  assert.deepEqual(eligible(open({formulaCount:1})),[false,false,false]);
  assert.deepEqual(eligible(open({}, {rColumns:[]})),[false,true,true]);
  assert.deepEqual(eligible(open({sheets:[...raw().sheets,...raw({}, {name:'Other'}).sheets]})),[false,false,true]);
});
import {worksheetAction} from './worksheet-actions.mjs';
test('graph anchors follow individual shifted cells, survive undo, and never drift to a replacement column',()=>{
  const w=open();save(w);
  const act=(command,x=1,y=0,options={})=>worksheetAction(w,0,{current:{cell:[x,y],range:{x,y,width:1,height:1}},rows:[],columns:[]},command,options);
  const at=i=>[node(w,i).link.column,node(w,i).link.row];
  act('deleteColumn');
  assert.ok(!current(w).confirmed.includes(ids[1]));
  assert.deepEqual(at(2),['B',1]);
  act('insertColumn');
  assert.ok(!current(w).confirmed.includes(ids[1]));
  assert.deepEqual(at(2),['C',1]);
  w.undo();w.undo();
  assert.deepEqual(at(1),['B',1]);assert.deepEqual(current(w).confirmed,ids);
  act('insertCells',1,0,{direction:'down'});
  assert.deepEqual(at(1),['B',2]);assert.deepEqual(at(2),['C',1]);
  act('insertRow');
  assert.deepEqual(at(1),['B',3]);assert.deepEqual(at(2),['C',2]);
  act('renameSheet',0,0,{name:"O'Brien"});
  assert.equal(node(w,2).link.sheet,"O'Brien");
  const saved=graphicalSnapshot(w);
  assert.equal(Object.keys(saved.graphicalAnchors).length,5);
  w.undo();w.undo();w.undo();
  assert.deepEqual(at(1),['B',1]);
  w.redo();w.redo();w.redo();
  assert.deepEqual(graphicalSnapshot(w),saved);
});
