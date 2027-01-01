import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorksheetJournal} from './worksheet-recovery.mjs';
import {worksheetAction} from './worksheet-actions.mjs';
import {WorkbookStore} from './workbook.mjs';
import {follow} from './session-stand-in.mjs';
import {columnValues} from './analysis-source.mjs';
import {worksheetRImport} from './worksheet-r.mjs';
import {tutorData,worksheetAIData} from './tutor-data.mjs';

const cell = (col,row,text,kind='number',formula='') => ({col,row,text:String(text),kind,formula});
const input = (formulas=false) => ({
  name:'Trial.xlsx',id:'test',formulaCount: formulas ? 2 : 0,
  sheets:[
    {name:'Data',columns:8,rows:100,headerRow:true,protectedFormulaCells:[],cells:[cell(0,0,'A','text'),cell(0,1,5),...(formulas?[cell(1,1,901,'number','A2*2')]:[])]},
    {name:'More',columns:8,rows:100,headerRow:false,protectedFormulaCells:[],cells:formulas?[cell(0,1,902,'number','Data!B2+1')]:[]}
  ]
});

function harness({steps,token='trial',w=new WorkbookStore(),source=input(),authoring=false}={}) {
  const journal = new WorksheetJournal();
  w.load(source);
  if (authoring) w.enableFormulaAuthoring();
  const last = journal.begin(w,token,steps);
  const log = steps?.slice() ?? [];
  function change(action) {
    action();
    w.changed();
    const event = journal.record(w);
    assert.equal(event.recoverySequence,log.length+1);
    assert.equal(event.recoveryToken,token);
    assert.equal(typeof event.recoveryStep,'string');
    log.push(event.recoveryStep);
  }
  return {w,journal,log,last,change,first:w.sheets[0].store,second:w.sheets[1].store};
}
function equivalence(a,b) {
  for (const [s,original] of [a.first,a.second].entries()) {
    const replayed=b.w.sheets[s].store;
    assert.deepEqual(replayed.rows, original.rows);
    assert.deepEqual(replayed.columns,original.columns);
    assert.deepEqual(replayed.formats,original.formats);
    assert.deepEqual(replayed.originals,original.originals);
    assert.deepEqual(replayed.valueSteps,original.valueSteps);
    assert.deepEqual(replayed.authoredFormulas,original.authoredFormulas);
    assert.deepEqual(replayed.undoStack.length,original.undoStack.length);
    assert.deepEqual(replayed.redoStack.length,original.redoStack.length);
    for(let c=0;c<original.columns.length;c++)for(let r=0;r<original.rows;r++){
      assert.equal(replayed.get(c,r),original.get(c,r));
      assert.equal(replayed.kind(c,r),original.kind(c,r));
      assert.equal(replayed.formula(c,r),original.formula(c,r));
      assert.equal(replayed.cols[c]?.flagsAt(r),original.cols[c]?.flagsAt(r));
    }
  }
}

test('Cell edits, typed paste, dates, percentages, text and clear replay with identical input flags',()=>{
  const a=harness();
  a.change(()=>a.first.type([[0,1,'23']]));
  a.change(()=>a.first.type([[0,2,'25%'],[1,4,'2026-12-26'],[2,8,'0.00001']]));
  a.change(()=>a.first.paste(0,9,'0.25\t32.1%\n2\t5'));
  a.change(()=>a.first.apply([[3,1,'000123','text'],[3,2,'TRUE','boolean'],[3,3,'#REF!','error'],[4,3,'𝄞','text']]));
  a.change(()=>a.first.apply([[0,1,'']]));
  a.change(()=>a.second.type([[1,103,'5000']]));
  const b=harness({steps:a.log,token:'replacement'});
  assert.equal(b.last,1);
  assert.equal(b.w.edited,true);
  equivalence(a,b);
  b.change(()=>b.second.paste(1,103,'22500'));
  assert.equal(b.journal.count,7);
  equivalence(b,harness({steps:b.log}));
});

test('History replay preserves cross-sheet Undo/Redo, abandoned Redo and dimension growth',()=>{
  const a=harness();
  a.change(()=>a.first.type([[0,1,'15']]));
  a.change(()=>a.second.apply([[2,2,'a']]));
  a.change(()=>a.first.apply([],110,10));
  a.change(()=>assert.equal(a.w.undo(),0));
  a.change(()=>assert.equal(a.w.undo(),1));
  a.change(()=>assert.equal(a.w.redo(),1));
  a.change(()=>a.second.apply([[2,2,'b']]));
  a.change(()=>a.second.apply([[2,2,'c']]));
  a.change(()=>assert.equal(a.w.undo(),1));
  const b=harness({steps:a.log});
  equivalence(a,b);
  assert.equal(b.w.redo(),1);
  assert.equal(b.second.get(2,2),'c');
  assert.equal(b.w.redo(),-1);
  for (let i=0;i<4;i++) assert.equal(b.w.undo(), i<3 ? 1 : 0);
  assert.equal(b.first.get(0,1),'5');
  assert.equal(b.second.get(2,2),'');
  assert.equal(b.w.undo(),-1);
});

test('No initial token means no recovery scan or extra patch in other hosts',()=>{
  const a=harness({token:null});
  a.first.type([[0,1,'42']]);a.w.changed();
  assert.equal(a.first.recoveryEnabled,undefined);
  assert.equal(a.first.recoveryAction,undefined);
  assert.deepEqual(a.journal.record(a.w),{});
});

for (const [name,op] of Object.entries({
  'sheet rename':a=>{a.w.sheets[0].name='Changed';},
  'new worksheet':a=>a.w.sheets.push(a.w.sheets[0]),
  'worksheet reorder':a=>a.w.sheets.reverse(),
  'column insertion':a=>a.first.apply([],100,9,[{col:2,count:1}]),
  'hidden or structural metadata':a=>a.first.change(()=>{},()=>{}),
  'two edits between notifications':a=>{a.first.type([[0,1,'8']]);a.first.type([[0,1,'9']]);},
  'two changed sheets':a=>{a.first.type([[0,1,'8']]);a.second.type([[0,1,'8']]);},
  'missing revision':a=>{a.first.type([[0,1,'8']]);a.w.changed();},
  'large transaction':a=>a.first.apply(Array.from({length:10001},(_,r)=>[0,r,'2'])),
  'large text':a=>a.first.apply([[0,1,'A'.repeat(525000)]]),
  'missing change':()=>{}
})) test('Retire entire journal after '+name,()=>{
  const a=harness();a.change(()=>a.first.apply([[1,2,'3']]));
  op(a);a.w.changed();
  assert.deepEqual(a.journal.record(a.w),{});
  assert.equal(a.first.recoveryEnabled,false);
  a.first.apply([[0,10,'10']]);a.w.changed();
  assert.deepEqual(a.journal.record(a.w),{});
});

test('Bounded memory and history after 512 successful commits',()=>{
  const a=harness();
  for(let i=0;i<512;i++)a.change(()=>a.first.apply([[0,1,i+10]]));
  const b=harness({steps:a.log});
  equivalence(a,b);
  b.first.apply([[0,1,10000]]);b.w.changed();
  assert.deepEqual(b.journal.record(b.w),{});
  assert.throws(()=>harness({steps:[...a.log,a.log[0]]}));
});

test('Reject bad histories, missing target, formula overwrite, invalid positions, changed input or altered step',()=>{
  const a=harness();
  a.change(()=>a.first.apply([[0,1,20]]));
  for(const steps of [[],['[0,"undo",1,"Data"]'],['[0,"redo",1,"Data"]'],['[2,"edit",1,"Data"]'],['invalid'],[a.log[0],a.log[0]],
                     ['[0,"edit",1,"Data",100,8,[[1,[[1,1,20,null]]]],[]]'],['[0,"edit",1,"Data",100,8,[[0,[[1,1,5,null]]]],[]]'],
                     ['[0,"edit",1,"Data",100,8,[[0,[[3,10,20,null]]]],[]]'],['[0,"edit",1,"Data",100,8,[[0,[[-1,1,20,null]]]],[]]']])
    assert.throws(()=>harness({steps,source:input(true)}));
});

test('Journal detects omitted, repeated, out-of-order or old-format edits and renamed sheets',()=>{
  const a=harness();
  a.change(()=>a.first.type([[0,2,'1']]));
  a.change(()=>a.second.type([[0,2,'2']]));
  a.change(()=>a.first.type([[0,3,'3']]));
  const [p,q,r]=a.log;
  for(const steps of [false,0,'',[p,r],[q,r],[p,q,q],[p,r,q],['[0,"edit",100,8,[[0,[[2,1,1,null]]]],[]]']])
    assert.throws(()=>harness({steps}));
  const source=input();source.sheets[1].name='Renamed';
  assert.throws(()=>harness({steps:a.log,source}));
});

const authored = (steps,source=input(),w) => harness({steps,source,authoring:true,w});

test('Literal text starting with an equals sign remains literal when formula entry is enabled',()=>{
  const a=authored();
  a.change(()=>a.first.apply([[1,1,'=2+2','text'],[2,1,'=A2','text']]));
  const b=authored(a.log);
  equivalence(a,b);
  assert.equal(b.first.formula(1,1),'');
  assert.equal(b.first.get(1,1),'=2+2');
  assert.equal(b.first.kind(1,1),'text');
});

test('New formulas replay over a blank and a literal, preserving cross-sheet undo and redo',()=>{
  const a=authored();
  a.change(()=>a.first.type([[1,1,'=A2*2']]));
  a.change(()=>a.second.type([[1,1,'=Data!B2+1']]));
  a.change(()=>a.first.type([[0,1,'=2+7']]));
  a.change(()=>assert.equal(a.w.undo(),0));
  a.change(()=>assert.equal(a.w.undo(),1));
  const b=authored(a.log);
  assert.equal(b.last,1);
  equivalence(a,b);
  assert.equal(b.first.formula(1,1),'A2*2');
  assert.equal(b.first.get(0,1),'5');
  assert.equal(b.second.formula(1,1),'');
  b.change(()=>assert.equal(b.w.redo(),1));
  b.change(()=>assert.equal(b.w.redo(),0));
  assert.equal(b.first.authoredFormulas.get('0,1'),'2+7');
  assert.equal(b.second.authoredFormulas.get('1,1'),'Data!B2+1');
  equivalence(b,authored(b.log));
  b.change(()=>assert.equal(b.w.undo(),0));
  b.change(()=>b.first.type([[0,1,'8']]));
  const c=authored(b.log);
  equivalence(b,c);
  assert.equal(c.w.redo(),-1);
  assert.equal(c.first.get(0,1),'8');
});

test('Go To extends the grid before a formula without introducing an extra history step',()=>{
  const a=authored();
  const move=worksheetAction(a.w,0,{},'goToCell',{address:'L130'});
  assert.equal(move.grown,true);
  a.change(()=>a.first.type([[...move.cell,'=A2*2']]));
  const b=authored(a.log);
  assert.equal(b.first.rows,130);
  assert.equal(b.first.columns.length,12);
  assert.equal(b.first.formula(11,129),'A2*2');
  assert.equal(b.first.undoStack.length,1);
  b.change(()=>assert.equal(b.w.undo(),0));
  assert.equal(b.first.formula(11,129),'');
  b.change(()=>assert.equal(b.w.redo(),0));
  equivalence(b,authored(b.log));
  const record=JSON.parse(a.log[0]);
  for (const [field,invalid] of [[5,12],[6,130],[9,129],[9,1048577],[9,130.5],[10,11],[10,16385],[10,'12']]){
    const item=record.slice(); item[field]=invalid;
    assert.throws(()=>authored([JSON.stringify(item)]));
  }
});

test('Retire journal rather than recovering part of a mixed or inconsistent formula step',()=>{
  for(const bad of ['mixed','formula mismatch']){
    const a=authored();
    a.first.type([[1,1,'=A2*2']]);
    const {step}=a.first.recoveryAction;
    if (bad==='mixed') step.patches=[...step.patches,{col:3,rows:[2]}];
    else step.authoredFormula={...step.authoredFormula,formula:'A2*3'};
    a.w.changed();
    assert.deepEqual(a.journal.record(a.w),{});
    assert.equal(a.first.recoveryEnabled,false);
    assert.equal(a.first.formula(1,1),'A2*2');
  }
});

test('Editing imported and authored formulas preserves each expression without recording cached results',()=>{
  const a=authored(undefined,input(true));
  a.change(()=>a.first.type([[1,1,'=A2*3']]));
  a.change(()=>a.first.type([[1,1,'=A2*4']]));
  assert.doesNotMatch(a.log.join(''),/901|902/);
  const b=authored(a.log,input(true));
  assert.equal(b.first.formula(1,1),'A2*4');
  b.change(()=>assert.equal(b.w.undo(),0));
  assert.equal(b.first.formula(1,1),'A2*3');
  b.change(()=>assert.equal(b.w.undo(),0));
  assert.equal(b.first.formula(1,1),'A2*2');
  assert.equal(b.first.authoredFormulas.size,0);
  const c=authored(b.log,input(true));
  equivalence(b,c);
  c.change(()=>assert.equal(c.w.redo(),0));
  c.change(()=>assert.equal(c.w.redo(),0));
  assert.equal(c.first.authoredFormulas.get('1,1'),'A2*4');
  equivalence(c,authored(c.log,input(true)));
});

test('Reject altered target, disabled authoring, stale body, malformed and multi-cell formula entries',()=>{
  const a=authored(undefined,input(true));
  a.change(()=>a.first.type([[1,1,'=A2*3']]));
  const record=JSON.parse(a.log[0]);
  assert.throws(()=>harness({steps:a.log,source:input(true)}));
  assert.throws(()=>authored(a.log));
  const changed=input(true);
  changed.sheets[0].cells.at(-1).formula='A2*9';
  assert.throws(()=>authored(a.log,changed));
  const locked=input(true);locked.sheets[0].locked=true;
  assert.throws(()=>authored(a.log,locked));
  const protectedCell=input(true);protectedCell.sheets[0].protectedFormulaCells=[[1,1]];
  assert.throws(()=>authored(a.log,protectedCell));
  const missingChecks=input(true);delete missingChecks.sheets[0].protectedFormulaCells;
  assert.throws(()=>authored(a.log,missingChecks));
  for(const [field,invalid] of [[4,'bad'],[5,-1],[6,1.25],[7,null],[8,null],[8,'=A2'],[8,' '],
      [8,'A2*2'],[8,'SUM('],[8,'A2:A3'],[8,'[Other.xlsx]Sheet1!A2'],[9,99],[10,7],[11,[2,2,'A2']]]){
    const item=record.slice();
    item[field]=invalid;
    assert.throws(()=>authored([JSON.stringify(item)],input(true)));
  }
});

// The recovered workbook with a session of its own, opened with the file as it was: the steps made again go to it.
function calculating(source,prepare){
  const w=new WorkbookStore(),{calc,fake,settled,formulaSession}=follow(w,source.sheets,prepare);
  return {w,calc,fake,settled,source:{...source,calculation:{},formulaSession}};
}

test('Recovered formula on a formerly blank cell stays unavailable until the session has answered',async()=>{
  const a=authored();
  a.change(()=>a.first.type([[1,1,'=A2*2']]));
  a.change(()=>a.first.type([[1,1,'=A2*3']]));
  const {w,calc,settled,source}=calculating(input());
  const b=authored(a.log,source,w);
  const range={columns:[1],first:2,last:2};
  function pending(){
    assert.equal(calc.state.status,'pending');
    assert.equal(b.first.formulaUnavailable(1,1),true);
    assert.equal(columnValues(w,0,range).uncached,1);
    assert.throws(()=>worksheetRImport(w,0,{range:{x:1,y:1,width:1,height:1}},'selected'));
    for(const read of [tutorData,worksheetAIData]){
      const answer=read(w,0,{},{columns:[1],firstRow:2,lastRow:2});
      assert.equal(answer.hasStaleFormulas,true);
      assert.deepEqual(answer.columns[0].values,[null]);
    }
  }
  const settle=async()=>{await settled();assert.equal(calc.state.status,'ready');};
  pending();
  // Another edit before the session has answered for the recovered steps.
  b.change(()=>b.first.type([[0,1,'9']]));
  pending();await settle();
  assert.deepEqual(columnValues(w,0,range).columns[0].values,['27']);
  assert.deepEqual(worksheetRImport(w,0,{range:{x:1,y:1,width:1,height:1}},'selected').columns[0].values,['27']);
  b.change(()=>assert.equal(w.undo(),0));
  pending();await settle();
  assert.equal(b.first.get(1,1),'15');
  b.change(()=>assert.equal(w.undo(),0));
  pending();await settle();
  assert.equal(b.first.get(1,1),'10');
  b.change(()=>assert.equal(w.redo(),0));
  pending();await settle();
  assert.equal(b.first.get(1,1),'15');
  assert.equal(authored(b.log).first.formula(1,1),'A2*3');
});

// Both saved results of input(true), 901 and 902, differ from the results worked out here.
const bothHeld=fake=>{fake.held.add('1,1');fake.held.add('1:0,1');};

test('Recovery of an imported formula keeps the review, recalculates dependants and exports only the replacement expression',async()=>{
  const a=authored(undefined,input(true));
  a.change(()=>a.first.type([[1,1,'=A2*5']]));
  const {w,calc,settled,source}=calculating(input(true),bothHeld);
  const b=authored(a.log,source,w);
  assert.equal(b.first.formulaUnavailable(1,1),true);
  assert.equal(b.second.formulaUnavailable(0,1),true);
  await settled();
  // The new formula is the user's own. The one that reads it still differs from the file.
  assert.equal(b.first.get(1,1),'25');
  assert.equal(b.first.formulaUnavailable(1,1),false);
  assert.equal(b.second.formulaUnavailable(0,1),true);
  assert.equal(calc.state.status,'review');
  assert.equal(calc.accept(calc.state.generation),true);
  await settled();
  assert.equal(b.second.get(0,1),'26');
  assert.deepEqual(w.export().sheets[0].cells,[{col:1,row:1,text:'',kind:'blank',formula:'=A2*5'}]);
  b.change(()=>assert.equal(w.undo(),0));
  assert.equal(b.first.formulaUnavailable(1,1),true);
  await settled();
  assert.deepEqual(w.export().sheets[0].cells,[]);
  assert.equal(b.second.get(0,1),'11');
  b.change(()=>assert.equal(w.redo(),0));
  await settled();
  assert.equal(b.first.get(1,1),'25');
  assert.equal(b.second.get(0,1),'26');
  assert.doesNotMatch(b.log.join(''),/901|902/);
});

test('Undo of an edit to a formula on hold brings the hold back with it',async()=>{
  const {w,calc,settled,source}=calculating(input(true),fake=>fake.held.add('1,1'));
  const b=authored(undefined,source,w);
  await settled();
  assert.equal(calc.state.status,'review');
  b.change(()=>b.first.type([[1,1,'=A2*5']]));
  await settled();
  assert.equal(calc.state.status,'ready');
  assert.equal(b.first.formulaUnavailable(1,1),false);
  b.change(()=>assert.equal(w.undo(),0));
  await settled();
  assert.equal(calc.state.status,'review');
  assert.equal(b.first.formulaUnavailable(1,1),true);
  assert.deepEqual(calc.holdsForSave()[0].results,[[1,1]]);
});

test('Analysis, R and tutor are held back until the recovered values have been worked out and reviewed',async()=>{
  const a=harness({source:input(true)});
  a.change(()=>a.first.apply([[0,1,20]]));
  const {w,calc,settled,source}=calculating(input(true),bothHeld);
  const b=harness({steps:a.log,w,source});
  const read=()=>columnValues(b.w,0,{columns:[1],first:2,last:2}).columns[0].values;
  const guard=()=>{
    assert.match(read()[0],/^(#SHEET!)?$/,'nothing that could pass for a value');
    assert.equal(columnValues(w,0,{columns:[1],first:2,last:2}).uncached,1);
    assert.throws(()=>worksheetRImport(w,0,{},'entire'));
    const tutor=tutorData(w,0,{},{columns:[1],firstRow:2,lastRow:2});
    assert.match(tutor.columns[0].values[0]??'',/^(#SHEET!)?$/);
    return tutor.hasStaleFormulas;
  };
  assert.equal(guard(),true);
  await settled();
  guard();
  assert.equal(calc.state.status,'review');
  assert.equal(calc.accept(calc.state.generation),true);
  assert.equal(guard(),true);
  await settled();
  assert.deepEqual(read(),['40']);
  assert.equal(b.second.get(0,1),'41');
});

test('formulas deleted, pasted and typed over replay with their Undo and Redo, those of the file and those typed here',()=>{
  for (const formulas of [true,false]) {
    const source=()=>input(formulas),a=authored(undefined,source());
    a.change(()=>a.first.type([[2,1,'=A2*3']]));
    a.change(()=>a.first.type([[3,1,'=SEQUENCE(2)']]));
    a.change(()=>a.first.clear([[2,1,''],[4,4,''],[0,1,'']]));   // one formula among other cells
    if (formulas) a.change(()=>a.first.paste(1,1,'7\n8'));       // over the file's own formula
    a.change(()=>a.first.apply([[3,1,'9']],a.first.rows,a.first.columns.length,[],null,true));   // over an array formula
    assert.equal(a.first.get(3,1),'9');
    assert.equal(a.first.formula(3,1)||'','');
    assert.doesNotMatch(a.log.join(''),/901|902/);
    const b=authored(a.log,source());
    equivalence(a,b);
    for(let i=0;i<3;i++)for(const x of [a,b])x.change(()=>assert.equal(x.w.undo(),0));
    equivalence(a,b);
    const c=authored(b.log,source());   // the last one made here: an edit in another workbook ends the Redo of the others
    equivalence(b,c);
    for(let i=0;i<3;i++)c.change(()=>assert.equal(c.w.redo(),0));
    equivalence(c,authored(c.log,source()));
    assert.equal(c.first.get(3,1),'9');
    assert.equal(c.first.formula(3,1)||'','');
  }
});

test('array, explicit scalar, replacement and removal replay the authoring contract, not child outputs',()=>{
  const a=harness({authoring:true});
  const edit=text=>a.change(()=>a.first.type([[1,1,text]]));
  edit('=SEQUENCE(A2,2)');
  edit('=@MUNIT(2)');
  edit('=MUNIT(2)');
  a.change(()=>a.second.type([[0,0,'=Data!B2#']]));
  edit('');
  a.change(()=>assert.equal(a.w.undo(),0));
  const b=harness({authoring:true,steps:a.log});
  assert.deepEqual(a.w.export(),b.w.export());
  assert.equal(b.first.editorText(1,1),'=MUNIT(2)');
  assert.equal(b.second.editorText(0,0),'=Data!B2#');
  assert.ok(b.first.dynamicAnchor(1,1));
  assert.equal(b.w.redo(),0);
  assert.equal(b.first.editorText(1,1),'');
  assert.equal(b.w.undo(),0);assert.equal(b.w.undo(),1);
  assert.equal(b.w.undo(),0);
  assert.equal(b.first.editorText(1,1),'=@MUNIT(2)');
  assert.equal(b.first.dynamicAnchor(1,1),undefined);
  assert.equal(b.w.undo(),0);
  assert.equal(b.first.editorText(1,1),'=SEQUENCE(A2,2)');
});

test('recovery before the first calculation discards the saved children of an edited anchor',()=>{
  const source=input();
  source.sheets[0].arrayMetadata=true;
  source.sheets[0].formulaRegions=[{arrayKind:'dynamic',firstColumn:1,firstRow:1,lastColumn:1,lastRow:3}];
  source.sheets[0].cells.push(cell(1,1,1,'number','_xlfn.SEQUENCE(A2)'),cell(1,2,2),cell(1,3,3));
  source.formulaCount=1;
  const record=JSON.stringify([0,'edit',1,'Data','formula',1,1,'_xlfn.SEQUENCE(A2)','~D~SEQUENCE(1)',100,8]);
  const recovered=harness({authoring:true,steps:[record],source});
  assert.equal(recovered.first.editorText(1,1),'=SEQUENCE(1)');
  for(const r of [2,3]){
    assert.equal(recovered.first.get(1,r),'');
    assert.equal(recovered.first.kind(1,r),'blank');
  }
  assert.equal(recovered.w.export().sheets[0].cells.length,1);
});

test('recovery rechecks a formula fill, its old contents and its undo history',()=>{
  const a=harness({authoring:true});
  a.change(()=>a.first.type([[1,1,'=A2*2']]));
  a.change(()=>a.first.type([[1,2,'=42']]));
  const selection={current:{cell:[1,1],range:{x:1,y:1,width:1,height:4},rangeStack:[]},columns:[],rows:[]};
  a.change(()=>worksheetAction(a.w,0,selection,'fillDown'));
  const again=()=>equivalence(a,harness({steps:a.log,authoring:true}));
  assert.equal(a.first.formula(1,4),'A5*2');
  again();
  a.change(()=>assert.equal(a.w.undo(),0));assert.equal(a.first.formula(1,2),'42');
  a.change(()=>assert.equal(a.w.redo(),0));assert.equal(a.first.formula(1,2),'A3*2');again();
  const broken=a.log.slice(0,3), last=JSON.parse(broken[2]);
  last.at(-1)[0][2]='bad()';
  broken[2]=JSON.stringify(last);
  assert.throws(()=>harness({steps:broken,authoring:true}));
});
