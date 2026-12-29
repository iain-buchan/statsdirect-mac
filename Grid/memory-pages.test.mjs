import test from 'node:test';
import assert from 'node:assert/strict';
import {GridStore,CHUNK} from './store.mjs';
import {WorkbookStore} from './workbook.mjs';
import {follow} from './session-stand-in.mjs';

test('50 large replacements with just one changed row retain only one dense history patch',()=>{
  const s=new GridStore(), n=60000;
  const batch={col:0,rows:Uint32Array.from({length:n},(_,r)=>r),nums:new Float64Array(n),texts:new Map()};
  for(let i=1;i<=50;i++){
    batch.nums[0]=i;
    assert.ok(s.applyBatches([batch]));
  }
  const retained=s.undoStack.reduce((size,{patches:[p]})=>size+p.rows.buffer.byteLength+
    p.before.num.buffer.byteLength+p.after.num.buffer.byteLength+
    p.before.kind.buffer.byteLength+p.after.kind.buffer.byteLength,0);
  assert.equal(retained,22*(n+49));
  assert.equal(s.undoBytes,retained);
  for(let i=50;i>0;i--){assert.equal(s.get(0,0),String(i));assert.ok(s.undo());}
  assert.equal(s.get(0,n-1),'');
  for(let i=1;i<=50;i++){assert.ok(s.redo());assert.equal(s.get(0,0),String(i));}
  assert.equal(s.get(0,n-1),'0');
});

test('sparse moved inputs retain their explicit kinds and dense views charge the full buffers',()=>{
  const s=new GridStore(), rows=Uint32Array.from({length:20},(_,r)=>r);
  const batch={col:0,rows,nums:new Float64Array(20),texts:new Map(),kinds:Array(20).fill('number')};
  s.applyBatches([batch]);
  batch.kinds[18]='text';
  s.applyBatches([batch]);
  const sparse=s.undoStack.at(-1);
  assert.equal(sparse.patches[0].before.input.buffer.byteLength,1);
  assert.equal(sparse.patches[0].after.input.buffer.byteLength,1);
  assert.equal(sparse.bytes,24+2);
  assert.equal(s.kind(0,18),'text');
  s.undo();assert.equal(s.kind(0,18),'number');
  s.redo();assert.equal(s.kind(0,18),'text');
  batch.nums.fill(1,0,11);
  s.applyBatches([batch]);
  assert.equal(s.undoStack.at(-1).bytes,24*rows.length);
});

const number=(col,row,n)=>({col,row,kind:'number',text:String(n)});
const area=(width)=>({firstColumn:1,lastColumn:width,firstRow:0,lastRow:0,arrayKind:'dynamic'});
async function worksheet(width,imported=0){
  const w=new WorkbookStore(),cells=[number(0,0,width)];
  for(let c=1;c<=imported;c++)cells.push({...number(c,0,c),formula:c===1?'_xlfn.SEQUENCE(1,A1)':''});
  const sheets=[{name:'Data',rows:5,columns:Math.max(width,imported)+1,cells,headerRow:false,
    arrayMetadata:true,protectedFormulaCells:[],formulaRegions:imported?[area(imported)]:[]}];
  // The session takes the cells the file's array fills for the formula's own.
  const {calc,settled,formulaSession}=follow(w,[{name:'Data',cells:cells.filter(x=>x.col<2)}],fake=>{
    if(imported>1){fake.held.add('1,0');fake.saved.set('1,0',{rows:1,cols:imported});}
  });
  w.enableFormulaAuthoring();
  w.load({name:'Local.xlsx',id:'local',calculation:{},formulaCount:imported?1:0,sheets,formulaSession});
  const s=w.sheets[0].store;
  async function ready(expected='ready'){await settled();assert.equal(calc.state.status,expected,calc.state.message);}
  async function edit(c,text,expected){assert.ok(s.type([[c,0,text]]));w.changed();await ready(expected);}
  async function history(verb){assert.equal(w[verb](),0);w.changed();await ready();}
  if(imported)await ready('review');else await edit(1,'=SEQUENCE(1,A1)');
  async function useLocal(){assert.equal(calc.accept(calc.state.generation),true);await ready();}
  return {s,edit,history,useLocal,pages:()=>s.cols.reduce((n,col)=>n+col.chunks.size,0)};
}

test('wide ordinary spills drop vacated pages through shrink, Undo and Redo',async()=>{
  const width=1024,{s,edit,history,pages}=await worksheet(width);
  assert.equal(s.get(width,0),String(width));
  assert.equal(pages(),width+1);
  await edit(0,'1');
  assert.equal(s.get(width,0),'');
  assert.equal(pages(),2);
  assert.equal(s.readOnly(width,0),false);
  await history('undo');
  assert.equal(s.get(width,0),String(width));
  assert.equal(s.readOnly(width,0),true);
  await history('redo');
  assert.equal(pages(),2);
});

test('a wide array of the file gives its cells and their pages up once the local results are used',async()=>{
  const {s,edit,useLocal,pages}=await worksheet(1,128);
  assert.equal(s.formulaUnavailable(128,0),true,'the file has 128 cells, the array fills one: on hold');
  assert.equal(s.readOnly(128,0),true);
  await useLocal();
  assert.equal(s.get(1,0),'1');
  assert.equal(s.get(128,0),'');
  assert.equal(s.readOnly(128,0),false);
  assert.equal(pages(),2);
  await edit(128,'991');
  await edit(0,'128','issues');
  assert.equal(s.get(128,0),'991');
  assert.equal(s.get(1,0),'#SPILL!');
  assert.equal(s.formulaUnavailable(1,0),true);
  await edit(128,'');
  assert.equal(s.get(128,0),'128');
});

test('retiring saved arrays preserves unrelated blanks, flags, data and pending protections',()=>{
  const s=new GridStore();
  s.formulaAuthoring=true;
  s.formulaRegions=s.savedSpills=[area(6)];
  s.setLoaded([{...number(1,0,1),formula:'_xlfn.SEQUENCE(1,A1)'},number(2,0,2),number(3,0,3),number(4,0,4),number(3,8,42)]);
  s.col(4).setFlags(10,1);
  s.col(6);
  s.retireSavedArrays();
  assert.equal(s.get(3,8),'42');
  assert.equal(s.col(4).flagsAt(10),1);
  for(const c of [2,5,6])assert.equal(s.col(c).chunks.size,0);
  s.calculationSlots=[[2,CHUNK],[2,CHUNK-1],[2,CHUNK+1]];
  for(const [c,r] of s.calculationSlots)s.col(c).write(r,1,12,'');
  s.calculationRegions=[{...area(2),firstRow:CHUNK-1,lastRow:CHUNK+1}];
  // An edit leaves the last results, and their protection, until the session has answered.
  s.clearSpills(true);
  assert.equal(s.get(2,CHUNK),'12');
  assert.equal(s.readOnly(2,CHUNK),true);
  // Before rows or columns move they go.
  s.clearSpills();
  assert.equal(s.col(2).chunks.size,0);
  assert.equal(s.readOnly(2,CHUNK),false);
});
