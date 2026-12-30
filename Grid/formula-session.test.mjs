// What the worksheet page tells its formula session (formula-session.mjs). Inside the app the session is the C# engine;
// here it is a small stand-in that keeps the cells it is told of and works its few formulas out from them. After each
// change the stand-in must hold what the page holds, and the page must show what the stand-in works out: so a change
// the page failed to send, or sent wrongly, shows as a difference between the two.
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {worksheetAction} from './worksheet-actions.mjs';
import {EngineCalculation} from './engine-calculation.mjs';
import {FormulaSession, compareValues, spelling, resultCount, pageResult, howRead, base64Bytes, blockNumbers} from './formula-session.mjs';

// Numbers as the session sends them in a block: base64 of eight bytes each, the least significant first.
const numberBytes=values=>{
  const bytes=Buffer.alloc(values.length*8);
  values.forEach((v,i)=>bytes.writeDoubleLE(v,i*8));
  return bytes.toString('base64');
};

const selection={current:{cell:[0,0],range:{x:0,y:0,width:1,height:1}},columns:[],rows:[]};

const cell=(col,row,text,formula='',kind='number')=>({col,row,text:String(text),formula,kind});
const weights=[70.5,71,82,90.25,64.2];
// Column A holds five weights; B1 their sum, B2 twice the first, B3 the second plus one.
function sheets() {
  const cells=weights.map((v,r)=>cell(0,r,v));
  cells.push(cell(1,0,377.95,'SUM(A1:A5)'),cell(1,1,141,'A1*2'),cell(1,2,72,'A2+1'));
  return [{name:'Data',cells,headerRow:false,columns:8,rows:40,arrayMetadata:true,protectedFormulaCells:[]}];
}

// The stand-in session: what it was sent, and its answers. `changes` and `fail` let a test make it misbehave.
// It keeps its cells by the number the page gives each worksheet, so that they hold while worksheets come and go;
// `order` is the worksheets in the workbook, as the page last listed them.
function session(sheetList) {
  const content=new Map(), requests=[];
  let order=sheetList.map((_,i)=>i);
  const key=(s,c,r)=>order[s]+','+c+','+r;
  const kinds={blank:0,number:1,text:2,datetime:3,timespan:4,boolean:5,error:6};
  sheetList.forEach((sheet,s)=>{for(const x of sheet.cells)
    content.set(key(s,x.col,x.row),x.formula?{formula:x.formula}:{kind:kinds[x.kind],number:Number(x.text),text:x.text});});
  const address=text=>{const m=/^([A-Z])(\d+)$/.exec(text);return [m[1].charCodeAt(0)-65,+m[2]-1];};
  const number=(s,c,r)=>{const x=content.get(key(s,c,r));return x && !x.formula && x.kind===1 ? x.number : x && x.formula ? value(s,x.formula) : 0;};
  function value(s,formula) {
    let m;
    if(formula.includes('#REF!'))return {e:'#REF!'};
    if((m=/^SUM\(([A-Z]\d+):([A-Z]\d+)\)$/.exec(formula))){
      const [c,r1]=address(m[1]),[,r2]=address(m[2]);
      let sum=0;
      for(let r=r1;r<=r2;r++){const x=content.get(key(s,c,r));if(x && !x.formula && x.kind===1)sum+=x.number;}
      return sum;
    }
    if((m=/^([A-Z]\d+)([*+])(\d+)$/.exec(formula))){
      const x=content.get(key(s,...address(m[1])));
      if(x && !x.formula && x.kind!==1 && x.kind!==0)return {e:'#VALUE!'};
      const n=number(s,...address(m[1]));
      return typeof n==='object' ? n : m[2]==='*' ? n*+m[3] : n+ +m[3];
    }
    return {e:'#UNSUPPORTED!'};
  }
  const formulaCells=()=>[...content].filter(([k,x])=>x.formula && order.includes(+k.split(',')[0])).map(([k,x])=>{
    const [id,c,r]=k.split(',').map(Number), s=order.indexOf(id), v=value(s,x.formula);
    return typeof v==='object' ? {s,r,c,...v} : {s,r,c,n:v};
  });
  // Whole rows or columns of one worksheet put in or taken out: the cells move, and the references of its formulas
  // follow as Excel has them (a range that loses rows shrinks; a cell that is taken out leaves #REF!).
  function reworded(formula,rows,put,at,count) {
    const moved=(letter,number,end)=>{       // end: 0 a cell alone, 1 the first corner of a range, 2 its last
      let c=letter.charCodeAt(0)-65,r=+number-1,p=rows?r:c;
      if(put){if(p>=at)p+=count;}
      else if(p>=at+count)p-=count;
      else if(p>=at){if(end===0)return null;p=end===1?at:at-1;}
      return rows?[c,p]:[p,r];
    };
    const name=([c,r])=>String.fromCharCode(65+c)+(r+1);
    return formula.replace(/([A-Z])(\d+):([A-Z])(\d+)|([A-Z])(\d+)/g,(all,a,b,c,d,e,f)=>{
      if(e){const cell=moved(e,f,0);return cell?name(cell):'#REF!';}
      const first=moved(a,b,1),last=moved(c,d,2);
      return (rows?first[1]>last[1]:first[0]>last[0]) ? '#REF!' : name(first)+':'+name(last);
    });
  }
  // What it returns lets the change be taken back exactly: the cells that went, and each formula that now reads
  // differently, by where it stands afterwards.
  function moveLines(id,rows,put,at,count) {
    const next=new Map(), attic=new Map(), texts=new Map();
    for(const [k,x] of content){
      let [s,c,r]=k.split(',').map(Number);
      if(s===id){
        let p=rows?r:c;
        if(put){if(p>=at)p+=count;}
        else if(p>=at+count)p-=count;
        else if(p>=at){attic.set(k,x);continue;}
        if(rows)r=p;else c=p;
      }
      const now=s+','+c+','+r;
      if(x.formula && s===id){
        const formula=reworded(x.formula,rows,put,at,count);
        if(formula!==x.formula)texts.set(now,{before:x.formula,after:formula});
        next.set(now,{formula});
      } else next.set(now,x);
    }
    content.clear();
    for(const [k,x] of next)content.set(k,x);
    return {attic,texts};
  }
  // A change taken back: lines that were put in go with whatever they hold now, lines that were taken out return with
  // what they held, and a formula that the change reworded reads as before (one entered since is reworded afresh).
  function takeBack(id,rows,put,at,count,{attic,texts}) {
    const next=new Map();
    for(const [k,x] of content){
      let [s,c,r]=k.split(',').map(Number);
      if(s===id){
        let p=rows?r:c;
        if(!put){if(p>=at)p+=count;}
        else if(p>=at+count)p-=count;
        else if(p>=at)continue;
        if(rows)r=p;else c=p;
      }
      const was=texts.get(k);
      next.set(s+','+c+','+r,x.formula && s===id ? {formula:was?.after===x.formula?was.before:reworded(x.formula,rows,!put,at,count)} : x);
    }
    for(const [k,x] of attic)next.set(k,x);
    content.clear();
    for(const [k,x] of next)content.set(k,x);
  }
  // Each worksheet has its own changes to rows and columns, taken back and made again in their order, and the page
  // names the one it means; a change that is not the next one is refused, as the engine refuses it.
  const done=new Map(), undone=new Map();
  function lines({sheet,of,put,at,count,how}) {
    const id=order[sheet], record=JSON.stringify({of,put,at,count}), next='The change the page names is not the one this session has next.';
    if(id===undefined)return 'There is no such sheet.';
    if(!done.has(id)){done.set(id,[]);undone.set(id,[]);}
    const standing=done.get(id), takenBack=undone.get(id);
    if(how==='new' || how==='redo'){
      if(how==='redo' && takenBack.at(-1)?.record!==record)return next;
      if(how==='redo')takenBack.pop(); else takenBack.length=0;
      standing.push({record,...moveLines(id,of==='rows',put,at,count)});
    } else if(how==='undo'){
      if(standing.at(-1)?.record!==record)return next;
      takeBack(id,of==='rows',put,at,count,standing.pop());
      takenBack.push({record});
    } else return 'unknown';
    return null;
  }
  // The same results as the session gives them when they stand one below another in a column: one block, with the
  // numbers as bytes where at least half of the cells are numbers, and a list of values otherwise.
  const inBlocks=cells=>{
    const blocks=[];
    for(const cell of [...cells].sort((a,b)=>a.s-b.s||a.c-b.c||a.r-b.r)){
      let block=blocks.at(-1);
      if(!block || block.s!==cell.s || block.c!==cell.c || block.r+block.v.length!==cell.r)blocks.push(block={s:cell.s,c:cell.c,r:cell.r,v:[]});
      const at=block.v.length;
      block.v.push('n' in cell?cell.n:'t' in cell?cell.t:'b' in cell?cell.b:'e' in cell?{e:cell.e}:null);
      for(const mark of ['preview','held','spill'])if(cell[mark]){
        const list=block[mark]??=[];
        if(list.length && list.at(-1)===at-1)list[list.length-1]=at; else list.push(at,at);
      }
    }
    return blocks.map(({v,...block})=>{
      const others=v.flatMap((x,i)=>typeof x==='number'?[]:[i,x]);
      if(others.length>v.length)return {...block,n:v.length,v};
      return {...block,n:v.length,d:numberBytes(v.map(x=>typeof x==='number'?x:0)),...(others.length?{x:others}:{})};
    });
  };
  const state={content,requests,changes:0,fail:null,extra:{},blocks:false,formulaCells,names:new Map(sheetList.map((sheet,i)=>[i,sheet.name])),get order(){return order;}};
  const recalculated=()=>{
    const cells=formulaCells();
    return {ok:true,calculated:cells.length,formulas:cells.length,...(state.blocks ? {cells:[],blocks:inBlocks(cells)} : {cells}),ms:{apply:0,calculate:0,write:0}};
  };
  state.send=async text=>{
    const request=JSON.parse(text);
    requests.push(request);
    if(state.fail)return {reply:JSON.stringify({error:state.fail}),hostMs:0};
    let reply;
    if(request.action==='counts')reply={changes:state.changes};
    else if(request.action==='edit'){
      if(request.cells.length)state.changes++;
      for(const [s,c,r,kind,num,text,formula] of request.cells){
        if(formula)content.set(key(s,c,r),{formula});
        else if(kind===0)content.delete(key(s,c,r));
        else content.set(key(s,c,r),{kind,number:num??Number(text),text});
      }
      reply=recalculated();
    } else if(request.action==='lines'){
      const why=lines(request);
      if(why)reply={error:why};
      else {state.changes++;reply=recalculated();}
    } else if(request.action==='sheets'){
      for(const [id,name] of request.list)state.names.set(id,name);
      for(const id of request.gone??[])for(const k of [...content.keys()])if(k.startsWith(id+','))content.delete(k);
      order=request.list.map(([id])=>id);
      state.changes++;
      reply=recalculated();
    } else if(request.action==='formulas'){
      const formulas=[...content].filter(([k,x])=>x.formula && order.includes(+k.split(',')[0])).map(([k,x])=>{
        const [id,c,r]=k.split(',').map(Number);
        return [order.indexOf(id),c,r,state.texts?.[c+','+r]??x.formula];
      });
      reply={formulas:formulas.slice(0,request.limit??50000),count:formulas.length};
    } else if(request.action==='holds')reply={held:[],released:[]};
    else if(request.action==='release'){
      state.changes++;
      reply={ok:true};
    } else if(request.action==='all'){
      const cells=formulaCells().map(x=>({...x,...state.extra[x.c+','+x.r]}));
      reply={...(state.blocks ? {cells:[],blocks:inBlocks(cells)} : {cells}),count:cells.length,formulas:cells.length,ms:0};
    } else reply={error:'unknown'};
    return {reply:JSON.stringify(reply),hostMs:0};
  };
  return state;
}

// `info` takes the place of what the app says of its session; null is a workbook for which there is none.
function open({info,prepare}={}) {
  const list=sheets(), w=new WorkbookStore(), fake=session(list), log=[];
  const link=w.session=new FormulaSession(w,fake.send,entry=>log.push(entry));
  const calc=w.calculator=new EngineCalculation(w,()=>{},link);
  w.enableFormulaAuthoring();
  prepare?.(fake);
  w.load({name:'Session.xlsx',id:'session',sheets:list,calculation:{},formulaCount:3,
    formulaSession:info===undefined?{engine:'csharp',cells:8,formulas:3,held:0,differ:[]}:info});
  const store=w.sheets[0].store;
  const settled=async()=>{for(let i=0;i<8;i++){await link.queue;await new Promise(r=>setImmediate(r));}};
  const type=async(c,r,text)=>{const ok=store.type([[c,r,text]]);if(ok)w.changed();await settled();return ok;};
  const edits=()=>fake.requests.filter(q=>q.action==='edit');
  const x={w,calc,store,link,fake,log,settled,type,edits,alike:()=>alike(x)};
  return x;
}
// The page and the stand-in hold the same cells and the same formulas, worksheet by worksheet, and every formula shows
// the result the stand-in works out. The number of formulas is the answer, so that a test can say how many it means.
function alike({w,fake,calc,link}) {
  assert.equal(link.stopped,null);
  assert.equal(calc.problem,null);
  assert.deepEqual(fake.order.map(id=>fake.names.get(id)),w.sheets.map(({name})=>name),'the same worksheets in the same order');
  const inPage={}, told={};
  w.sheets.forEach(({store},s)=>store.cols.forEach((col,c)=>{
    for(let r=0;r<store.rows;r++){
      const at=s+':'+c+','+r, formula=store.formula(c,r);
      if(formula)inPage[at]='='+spelling(store.calcRewrites?.get(c+','+r)??formula);
      else if(col.kindAt(r))inPage[at]=col.kindAt(r)===1 ? col.numAt(r) : col.kindAt(r)+' '+store.get(c,r);
    }
  }));
  for(const [k,x] of fake.content){
    const [id,c,r]=k.split(',').map(Number), s=fake.order.indexOf(id);
    if(s>=0)told[s+':'+c+','+r]=x.formula ? '='+spelling(x.formula) : x.kind===1 ? x.number : x.kind+' '+x.text;
  }
  assert.deepEqual(told,inPage,'the session holds what the page holds');
  const results=fake.formulaCells();
  for(const {s,r,c,n,e} of results){
    const shown=pageResult(w.sheets[s].store,c,r);
    if(e==='#UNSUPPORTED!')assert.deepEqual(shown,{state:'none',token:e});
    else assert.deepEqual(shown,{state:'ok',value:e?{error:e}:n});
  }
  return results.length;
}

test('without a session nothing is asked', async()=>{
  const {link,fake,type,log}=open({info:null});
  await type(0,0,'80');
  assert.equal(link.active,false);
  assert.deepEqual(fake.requests,[]);
  assert.deepEqual(log,[]);
});

test('a workbook the engine declined is noted, and nothing is asked', async()=>{
  const {link,fake,type,log}=open({info:{engine:'csharp',declined:'This workbook counts its dates from 1904.'}});
  await type(0,0,'80');
  assert.equal(link.active,false);
  assert.deepEqual(fake.requests,[]);
  assert.deepEqual(log,[{event:'declined',reason:'This workbook counts its dates from 1904.'}]);
});

test('on opening, every result is fetched and shown', async()=>{
  const {settled,alike,fake,log}=open();
  await settled();
  assert.equal(log[0].event,'opened');
  assert.deepEqual(fake.requests.map(q=>q.action),['counts','all','holds']);
  assert.equal(alike(),3);
});

test('a typed number is sent as the cell now stands, and its results come with the answer', async()=>{
  const {settled,type,alike,edits,fake,log}=open();
  await settled();
  const before=fake.requests.length;
  assert.equal(await type(0,0,'80'),true);
  assert.deepEqual(edits().at(-1).cells,[[0,0,0,1,80]]);
  assert.deepEqual(fake.requests.slice(before).map(q=>q.action),['edit'],'one request, and nothing is fetched beside it');
  assert.equal(alike(),3);
  const last=log.at(-1);
  assert.deepEqual([last.event,last.whole,last.sent,last.answered],['shown',false,1,3]);
  assert.equal(typeof last.roundTripMs,'number');
});

test('text, an emptied cell, undo and redo are each sent', async()=>{
  const {w,settled,type,alike,edits,store}=open();
  await settled();
  await type(0,1,'abc');
  assert.deepEqual(edits().at(-1).cells,[[0,0,1,2,null,'abc']]);
  assert.equal(alike(),3);
  w.undo(); w.changed(); await settled();
  assert.deepEqual(edits().at(-1).cells,[[0,0,1,1,71]]);
  assert.equal(alike(),3);
  w.redo(); w.changed(); await settled();
  assert.deepEqual(edits().at(-1).cells,[[0,0,1,2,null,'abc']]);
  w.undo(); w.changed(); await settled();
  store.apply([[0,4,'']]); w.changed(); await settled();
  assert.deepEqual(edits().at(-1).cells,[[0,0,4,0]]);
  assert.equal(alike(),3);
});

test('a typed formula, its correction and its undo are sent as formulas', async()=>{
  const {w,settled,type,alike,edits}=open();
  await settled();
  assert.equal(await type(3,0,'=A3*2'),true);
  assert.deepEqual(edits().at(-1).cells,[[0,3,0,0,null,null,'A3*2','o']]);
  assert.equal(alike(),4);
  assert.equal(await type(3,0,'=A3+5'),true);
  assert.deepEqual(edits().at(-1).cells,[[0,3,0,0,null,null,'A3+5','o']]);
  assert.equal(alike(),4);
  w.undo(); w.changed(); await settled();
  assert.deepEqual(edits().at(-1).cells,[[0,3,0,0,null,null,'A3*2','o']]);
  assert.equal(alike(),4);
  w.undo(); w.changed(); await settled();
  assert.deepEqual(edits().at(-1).cells,[[0,3,0,0]]);
  assert.equal(alike(),3);
});

test('a formula is sent with the way it is read: ordinary, dynamic, and again after undo and redo', async()=>{
  const {w,store,settled,type,edits,alike}=open();
  await settled();
  // A formula that gives an array is a dynamic array formula from the moment it is typed.
  assert.equal(await type(3,0,'=A1:A3*2'),true);
  assert.deepEqual(edits().at(-1).cells,[[0,3,0,0,null,null,'A1:A3*2','d']]);
  assert.deepEqual(howRead(store,3,0),['d']);
  // With @ before the range the formula takes the one cell of it that stands in its own row, as in Excel, and gives one
  // value: it is an ordinary formula.
  assert.equal(await type(4,1,'=@A1:A3*2'),true);
  assert.deepEqual(edits().at(-1).cells,[[0,4,1,0,null,null,'@A1:A3*2','o']]);
  assert.equal(await type(4,1,'=@A3*2'),true);
  assert.deepEqual(edits().at(-1).cells,[[0,4,1,0,null,null,'@A3*2','o']]);
  assert.equal(alike(),5);
  // A plain value over the dynamic formula, then Undo: the formula comes back as the dynamic one it was.
  assert.equal(await type(3,0,''),true);
  assert.deepEqual(edits().at(-1).cells.find(x=>x[1]===3 && x[2]===0),[0,3,0,0]);
  w.undo(); w.changed(); await settled();
  assert.deepEqual(edits().at(-1).cells.find(x=>x[1]===3 && x[2]===0),[0,3,0,0,null,null,'A1:A3*2','d']);
  w.undo(); w.changed(); await settled();
  w.redo(); w.changed(); await settled();
  assert.deepEqual(edits().at(-1).cells.find(x=>x[1]===4 && x[2]===1),[0,4,1,0,null,null,'@A3*2','o']);
  // A formula the file gave as an ordinary one stays one when it is corrected and when that is undone.
  assert.deepEqual(howRead(store,1,1),['o']);
  assert.equal(await type(1,1,'=A1*3'),true);
  assert.deepEqual(edits().at(-1).cells,[[0,1,1,0,null,null,'A1*3','o']]);
  w.undo(); w.changed(); await settled();
  assert.deepEqual(edits().at(-1).cells,[[0,1,1,0,null,null,'A1*2','o']]);
  assert.equal(alike(),5);
});

test('how a formula is read follows the formula regions', ()=>{
  const store={formulaRegions:[
    {firstColumn:3,lastColumn:3,firstRow:0,lastRow:2,arrayKind:'fixed'},
    {firstColumn:5,lastColumn:6,firstRow:1,lastRow:1,arrayKind:'dynamic'},
    {firstColumn:7,lastColumn:8,firstRow:0,lastRow:3,arrayKind:'dataTable'},
    {firstColumn:9,lastColumn:9,firstRow:0,lastRow:0,arrayKind:'unknown'},
    {firstColumn:9,lastColumn:9,firstRow:1,lastRow:1},
    {firstColumn:10,lastColumn:10,firstRow:0,lastRow:1,arrayKind:'fixed'},
    {firstColumn:10,lastColumn:10,firstRow:0,lastRow:4,arrayKind:'dynamic'},
    {firstColumn:11,lastColumn:10,firstRow:0,lastRow:0,arrayKind:'fixed'},
    {firstColumn:12,lastColumn:12,firstRow:4,lastRow:4,arrayKind:'fixed'},
  ]};
  assert.deepEqual(howRead(store,3,0),['f',3,1]);
  assert.deepEqual(howRead(store,3,1),['o'],'a cell inside a range is not at its head');
  assert.deepEqual(howRead(store,5,1),['d']);
  assert.deepEqual(howRead(store,7,0),['n',4,2],'a data table, with the range the file gives it');
  assert.deepEqual(howRead(store,9,0),['n',1,1],'a range the reader could not place');
  assert.deepEqual(howRead(store,9,1),['n',1,1],'a range of no stated kind');
  assert.deepEqual(howRead(store,10,0),['n'],'two ranges with one head');
  assert.deepEqual(howRead(store,11,0),['n'],'a range that ends before it begins');
  assert.deepEqual(howRead(store,12,4),['f',1,1],'an old array formula of one cell');
  assert.deepEqual(howRead(store,0,0),['o']);
  assert.deepEqual(howRead({formulaRegions:[]},0,0),['o']);
  assert.deepEqual(howRead({},0,0),['o']);
  store.formulaRegions.push({firstColumn:13,lastColumn:13,firstRow:5,lastRow:7,arrayKind:'dynamic'});
  assert.deepEqual(howRead(store,13,5),['d'],'a list that has grown in place is read again');
  store.formulaRegions=store.formulaRegions.filter(a=>a.firstColumn!==3);
  assert.deepEqual(howRead(store,3,0),['o'],'a list the store has replaced is read again');
});

test('several cells pasted at once go in one request', async()=>{
  const {w,store,settled,alike,edits}=open();
  await settled();
  store.paste(0,0,'1\n2\n3'); w.changed(); await settled();
  assert.deepEqual(edits().at(-1).cells,[[0,0,0,1,1],[0,0,1,1,2],[0,0,2,1,3]]);
  assert.equal(alike(),3);
});

const rowsFrom=(y,height)=>({current:{cell:[0,y],range:{x:0,y,width:1,height}},columns:[],rows:[]});
const columnsFrom=(x,width)=>({current:{cell:[x,0],range:{x,y:0,width,height:1}},columns:[],rows:[]});
const movesSent=fake=>fake.requests.filter(q=>q.action==='lines');
const act=async(x,command,chosen=selection,options={})=>{
  assert.ok(worksheetAction(x.w,0,chosen,command,options).changed,command);
  x.w.changed(); await x.settled();
};
const back=async x=>{assert.ok(x.w.undo()>=0,'there is a step to take back');x.w.changed();await x.settled();};
const again=async x=>{assert.ok(x.w.redo()>=0,'there is a step to make again');x.w.changed();await x.settled();};

test('a row put in is told to the session, and the page shows the formulas as they read then', async()=>{
  const x=open(), {link,settled,type,fake,alike,edits,store}=x;
  await settled();
  await act(x,'insertRow');
  assert.equal(link.active,true,link.stopped??'');
  // Rows moved: the session forgets which rows are hidden, and is told with the move (none here, and no filter).
  assert.deepEqual(movesSent(fake),[{action:'lines',sheet:0,of:'rows',put:true,at:0,count:1,how:'new',hidden:[[0,false]]}]);
  // After a move every result is fetched, and the texts of the formulas with them.
  assert.deepEqual(fake.requests.slice(-3).map(q=>q.action),['lines','all','formulas']);
  assert.equal(alike(),3);
  assert.equal(fake.content.get('0,1,1').formula,'SUM(A2:A6)','the stand-in moved its cells as the page did');
  assert.equal(store.calcRewrites.get('1,1'),'SUM(A2:A6)','the page keeps the text the file had, and shows this one');
  assert.equal(store.formula(1,1),'SUM(A1:A5)');
  // A number typed after the move is sent where it stands now: A2, which was A1.
  assert.ok(await type(0,1,'80'));
  assert.deepEqual(edits().at(-1).cells,[[0,0,1,1,80]]);
  assert.equal(fake.requests.at(-1).action,'edit','the texts are fetched after a move, not after every edit');
  assert.equal(alike(),3);
});

test('rows taken back and made again are named as they were made', async()=>{
  const x=open(), {link,settled,type,fake,alike,store}=x;
  await settled();
  await act(x,'insertRow',rowsFrom(1,2));
  const made={action:'lines',sheet:0,of:'rows',put:true,at:1,count:2,hidden:[[0,false]]};
  assert.ok(await type(0,1,'5'));
  assert.equal(alike(),3);
  await back(x);
  assert.equal(movesSent(fake).length,1,'taking the number back moves nothing');
  await back(x);
  assert.deepEqual(movesSent(fake).at(-1),{...made,how:'undo'});
  assert.equal(store.formula(1,0),'SUM(A1:A5)');
  assert.equal(alike(),3);
  assert.equal(fake.content.get('0,1,0').formula,'SUM(A1:A5)');
  await again(x);
  assert.deepEqual(movesSent(fake).at(-1),{...made,how:'redo'});
  assert.equal(alike(),3);
  assert.equal(fake.content.get('0,1,0').formula,'SUM(A1:A7)','the sum has grown by the two rows');
  assert.equal(link.active,true,link.stopped??'');
});

test('rows and columns taken out are told to the session, and come back with Undo', async()=>{
  const x=open(), {link,settled,fake,alike,store}=x;
  await settled();
  // Rows 4 and 5: the sum loses two of its cells.
  await act(x,'deleteRow',rowsFrom(3,2));
  assert.deepEqual(movesSent(fake).at(-1),{action:'lines',sheet:0,of:'rows',put:false,at:3,count:2,how:'new',hidden:[[0,false]]});
  assert.equal(alike(),3);
  assert.equal(fake.content.get('0,1,0').formula,'SUM(A1:A3)');
  // A column put in before the first, then column B (the weights now) taken out: every formula has lost its cells.
  await act(x,'insertColumn',columnsFrom(0,1));
  assert.deepEqual(movesSent(fake).at(-1),{action:'lines',sheet:0,of:'columns',put:true,at:0,count:1,how:'new'});
  assert.equal(alike(),3);
  await act(x,'deleteColumn',columnsFrom(1,1));
  assert.deepEqual(movesSent(fake).at(-1),{action:'lines',sheet:0,of:'columns',put:false,at:1,count:1,how:'new'});
  assert.equal(alike(),3);
  assert.deepEqual([0,1,2].map(r=>pageResult(store,1,r)),Array(3).fill({state:'ok',value:{error:'#REF!'}}),'#REF! three times');
  // All three taken back, in the opposite order.
  await back(x); await back(x); await back(x);
  assert.deepEqual(movesSent(fake).slice(-3).map(q=>[q.of,q.put,q.at,q.count,q.how]),
    [['columns',false,1,1,'undo'],['columns',true,0,1,'undo'],['rows',false,3,2,'undo']]);
  assert.equal(alike(),3);
  assert.equal(fake.content.get('0,1,0').formula,'SUM(A1:A5)');
  assert.equal(fake.content.get('0,0,4').number,64.2,'the rows came back with what they held');
  assert.equal(link.active,true,link.stopped??'');
});

test('several steps told at once: the cells are named where they stand at the end', async()=>{
  const x=open(), {w,link,settled,fake,store,edits,alike}=x;
  await settled();
  // A number typed, then two rows put in above it, then two more numbers: the page says "changed" once.
  assert.ok(store.type([[0,1,'80']]));
  assert.ok(worksheetAction(w,0,rowsFrom(0,2),'insertRow',{}).changed);
  assert.ok(store.type([[3,0,'9']]));
  assert.ok(store.type([[0,7,'5']]));
  w.changed(); await settled();
  assert.equal(link.active,true,link.stopped??'');
  assert.deepEqual(fake.requests.slice(-4).map(q=>q.action),['lines','edit','all','formulas']);
  assert.deepEqual(edits().at(-1).cells,[[0,0,3,1,80],[0,3,0,1,9],[0,0,7,1,5]],'A2 is A4 now; D1 and A8 were typed after the move');
  assert.equal(alike(),3);
  // The last three taken back at once: the rows go with what was typed into them, and the cell that was emptied
  // below them is named where it stands then, two rows up.
  const before=edits().length;
  assert.ok(w.undo()>=0); assert.ok(w.undo()>=0); assert.ok(w.undo()>=0); w.changed(); await settled();
  assert.deepEqual(fake.requests.slice(-3).map(q=>q.action),['lines','edit','all'],'the formulas read as the file had them again');
  assert.deepEqual(movesSent(fake).at(-1).how,'undo');
  assert.equal(edits().length,before+1);
  assert.deepEqual(edits().at(-1).cells,[[0,0,5,0]],'A8 is A6 again, and empty; D1 went with its row');
  assert.equal(alike(),3);
  assert.equal(fake.content.get('0,0,1').number,80,'the number typed first is still there, in A2 again');
  assert.equal(link.active,true,link.stopped??'');
});

test('two lots of columns put in by one step are taken back in the opposite order', async()=>{
  const x=open(), {w,link,settled,fake,store,alike}=x;
  await settled();
  assert.ok(store.apply([[1,0,'First'],[4,0,'Second']],store.rows,store.columns.length+2,[{col:1,count:1},{col:4,count:1}]));
  w.changed(); await settled();
  assert.equal(link.active,true,link.stopped??'');
  assert.deepEqual(movesSent(fake).map(q=>[q.of,q.put,q.at,q.count,q.how]),[['columns',true,1,1,'new'],['columns',true,4,1,'new']]);
  assert.equal(alike(),3);
  await back(x);
  assert.equal(link.active,true,link.stopped??'');
  assert.deepEqual(movesSent(fake).slice(-2).map(q=>[q.at,q.how]),[[4,'undo'],[1,'undo']]);
  assert.equal(alike(),3);
  assert.equal(fake.content.get('0,1,0').formula,'SUM(A1:A5)','the formulas are back in column B');
});

test('steps made again right after loading, before the session has answered at all', async()=>{
  // As when the app was cut short and the steps since the last save are made again.
  const x=open(), {w,link,settled,fake,alike}=x;
  assert.ok(worksheetAction(w,0,selection,'insertRow',{}).changed);
  w.changed(); await settled();
  assert.equal(link.active,true,link.stopped??'');
  assert.equal(movesSent(fake).length,1);
  assert.equal(alike(),3);
});

test('a worksheet added and rows moved before the workbook says so end the session', async()=>{
  const x=open(), {w,link,settled}=x;
  await settled();
  assert.ok(worksheetAction(w,0,selection,'insertSheet',{}).changed);
  assert.ok(worksheetAction(w,1,rowsFrom(0,1),'insertRow',{}).changed);
  w.changed(); await settled();
  assert.equal(link.active,false);
  assert.match(link.stopped,/worksheets and rows or columns changed together/);
});

test('cells changed on a worksheet that then leaves, before the workbook says so, end the session', async()=>{
  const x=open(), {w,link,settled}=x;
  await settled();
  await act(x,'insertSheet');
  assert.equal(link.active,true,link.stopped??'');
  // A number typed on the added worksheet and taken back, and then the adding taken back, all before the workbook says so.
  assert.ok(w.sheets[0].store.type([[0,0,'5']]));
  assert.ok(w.undo()>=0); assert.ok(w.undo()>=0);
  assert.equal(w.sheets.length,1);
  w.changed(); await settled();
  assert.equal(link.active,false);
  assert.match(link.stopped,/cells of a worksheet that is not in the workbook/);
});

test('a cell above rows that are put in, or left of columns, is named where it was', async()=>{
  const x=open(), {w,link,settled,store,edits,alike}=x;
  await settled();
  // A number typed in D1, then two rows put in below it, before the workbook says so.
  assert.ok(store.type([[3,0,'7']]));
  assert.ok(worksheetAction(w,0,rowsFrom(2,2),'insertRow',{}).changed);
  w.changed(); await settled();
  assert.equal(link.active,true,link.stopped??'');
  assert.deepEqual(edits().at(-1).cells,[[0,3,0,1,7]]);
  assert.equal(alike(),3);
  // A number typed in A9, then a column put in to its right; and a number in H2, then a row taken out below it.
  assert.ok(store.type([[0,8,'3']]));
  assert.ok(worksheetAction(w,0,columnsFrom(2,1),'insertColumn',{}).changed);
  w.changed(); await settled();
  assert.deepEqual(edits().at(-1).cells,[[0,0,8,1,3]]);
  assert.ok(store.type([[7,1,'4']]));
  assert.ok(worksheetAction(w,0,rowsFrom(12,1),'deleteRow',{}).changed);
  w.changed(); await settled();
  assert.equal(link.active,true,link.stopped??'');
  assert.deepEqual(edits().at(-1).cells,[[0,7,1,1,4]]);
  assert.equal(alike(),3);
});

test('a cell changed and then taken out with its row, before the session heard of either, ends the session', async()=>{
  const x=open(), {w,link,settled,store}=x;
  await settled();
  assert.ok(store.type([[0,1,'80']]));
  assert.ok(worksheetAction(w,0,rowsFrom(1,1),'deleteRow',{}).changed);
  w.changed(); await settled();
  assert.equal(link.active,false);
  assert.match(link.stopped,/taken out with their rows or columns before the session heard/);
});

test('columns that an analysis puts in for its results are told as columns, and then what it wrote', async()=>{
  const x=open(), {w,link,settled,fake,store,edits,alike}=x;
  await settled();
  assert.ok(store.apply([[1,0,'Result'],[1,1,'4.5']],store.rows,store.columns.length+1,[{col:1,count:1}]));
  w.changed(); await settled();
  assert.equal(link.active,true,link.stopped??'');
  assert.deepEqual(movesSent(fake),[{action:'lines',sheet:0,of:'columns',put:true,at:1,count:1,how:'new'}]);
  assert.deepEqual(edits().at(-1).cells,[[0,1,0,2,null,'Result'],[0,1,1,1,4.5]]);
  assert.equal(alike(),3);
  assert.equal(fake.content.get('0,2,0').formula,'SUM(A1:A5)');
  // Taken back: what it wrote goes with the column.
  const before=edits().length;
  await back(x);
  assert.deepEqual(movesSent(fake).at(-1),{action:'lines',sheet:0,of:'columns',put:true,at:1,count:1,how:'undo'});
  assert.equal(edits().length,before,'no cell is sent for a column that is gone');
  assert.equal(alike(),3);
  await again(x);
  assert.deepEqual(movesSent(fake).at(-1).how,'redo');
  assert.deepEqual(edits().at(-1).cells,[[0,1,0,2,null,'Result'],[0,1,1,1,4.5]]);
  assert.equal(alike(),3);
});

test('after a move the page shows the text the session gives for a formula', async()=>{
  const x=open(), {settled,fake,store}=x;
  await settled();
  fake.texts={'1,1':'SUM(A1:A6)'};
  await act(x,'insertRow');
  assert.equal(store.calcRewrites.get('1,1'),'SUM(A1:A6)');
  assert.equal(store.calcRewrites.get('1,2'),'A2*2');
});

test('cells moved within their rows or columns end the session for that workbook, and it says why', async()=>{
  const x=open(), {w,link,settled,type,fake,log}=x;
  await settled();
  await act(x,'insertCells',rowsFrom(0,1),{direction:'down'});
  assert.equal(link.active,false);
  assert.match(link.stopped,/moved within their rows or columns/);
  assert.equal(log.at(-1).event,'stopped');
  const sent=fake.requests.length;
  await type(0,0,'80');
  assert.equal(fake.requests.length,sent,'nothing more is sent');
});

// An Excel table gives the rows put into it their formulas (the host says which: `filled`), and names itself in them.
test('a formula that a table gives its new rows ends the session', async()=>{
  const x=open(), {link,settled,fake,store}=x;
  await settled();
  await act(x,'insertRow',selection,{filled:[{sheet:0,col:2,row:0,count:1,formulas:['A2+1']}]});
  assert.equal(store.cols[2].formula.get(0),'A2+1','the step filled the cell');
  assert.equal(link.active,false);
  assert.match(link.stopped,/how it reads now is not known/);
  assert.deepEqual(fake.requests.map(q=>q.action).filter(a=>a==='lines' || a==='edit'),[],'nothing of the step was sent');
});

test('a heading that a step fills in is sent with the rows it came with', async()=>{
  const x=open(), {link,settled,fake,edits,alike}=x;
  await settled();
  await act(x,'insertRow',selection,{filled:[{sheet:0,col:3,row:0,count:1,heading:'Column1'}]});
  assert.equal(link.active,true,link.stopped??'');
  assert.deepEqual(fake.requests.map(q=>q.action).filter(a=>a==='lines' || a==='edit'),['lines','edit']);
  assert.deepEqual(edits().at(-1).cells,[[0,3,0,2,null,'Column1']]);
  assert.equal(alike(),3);
});

test('a session that refuses a change to rows ends the session', async()=>{
  const x=open(), {link,settled,fake}=x;
  await settled();
  await act(x,'insertRow');
  // The session has lost the change that the page is about to take back.
  fake.requests.length=0;
  x.fake.send=(send=>async text=>{
    const request=JSON.parse(text);
    return request.action==='lines' ? {reply:JSON.stringify({error:'The change to rows or columns that the page names is not the one this engine has next.'}),hostMs:0} : send(text);
  })(fake.send);
  x.link.send=x.fake.send;
  await back(x);
  assert.equal(link.active,false);
  assert.match(link.stopped,/refused rows or columns: The change to rows or columns that the page names/);
});

test('a session that an earlier page changed is not used', async()=>{
  const {link,settled,type,fake}=open({prepare:fake=>{fake.changes=2;}});
  await settled();
  assert.equal(link.active,false);
  assert.match(link.stopped,/changed before this page was loaded/);
  await type(0,0,'80');
  assert.deepEqual(fake.requests.map(q=>q.action),['counts']);
});

test('a session that refuses an edit ends the session', async()=>{
  const {link,settled,type,fake}=open();
  await settled();
  fake.fail='There is no formula session for this workbook.';
  await type(0,0,'80');
  assert.equal(link.active,false);
  assert.match(link.stopped,/refused an edit: There is no formula session/);
});

// What the session was told of hidden rows: for each request that told any, its action and what it told.
const hiddenSent=fake=>fake.requests.filter(q=>q.hidden).map(q=>[q.action,...q.hidden]);

test('hidden rows are told to the session when they change, with the edit or with the rows that moved', async()=>{
  const x=open(), {link,settled,type,fake,edits}=x;
  await settled();
  assert.deepEqual(hiddenSent(fake),[],'the session was opened with what the file hides: nothing is told at opening');
  assert.ok(await type(0,0,'80'));
  assert.deepEqual(hiddenSent(fake),[],'nor with an edit that leaves the rows as they are');
  // Rows 2 and 3 hidden: told with an edit that names no cell, and the session answers with what it worked out again.
  const before=fake.requests.length;
  await act(x,'hideRows',rowsFrom(1,2));
  assert.deepEqual(fake.requests.slice(before)[0],{action:'edit',cells:[],hidden:[[0,false,1,2]]});
  // A column hidden changes no row: the session is told nothing.
  await act(x,'hideColumns',columnsFrom(3,1));
  assert.deepEqual(hiddenSent(fake),[['edit',[0,false,1,2]]]);
  // A number typed in the same step as nothing else: no hidden rows go with it.
  assert.ok(await type(0,4,'60'));
  assert.equal(edits().at(-1).hidden,undefined);
  // A row put in above: the hidden rows are told again with the move, where they stand now.
  await act(x,'insertRow',rowsFrom(0,1));
  assert.deepEqual(movesSent(fake).at(-1),{action:'lines',sheet:0,of:'rows',put:true,at:0,count:1,how:'new',hidden:[[0,false,2,3]]});
  // Columns put in move no row: nothing is told with them.
  await act(x,'insertColumn',columnsFrom(0,1));
  assert.equal(movesSent(fake).at(-1).hidden,undefined);
  await back(x);
  assert.equal(movesSent(fake).at(-1).hidden,undefined);
  // The row taken back: told with the Undo, as they stood before.
  await back(x);
  assert.deepEqual(movesSent(fake).at(-1),{action:'lines',sheet:0,of:'rows',put:true,at:0,count:1,how:'undo',hidden:[[0,false,1,2]]});
  // The number, the hidden column and the hidden rows taken back: only the last is told, with an edit of its own.
  await back(x); await back(x);
  const told=hiddenSent(fake).length;
  await back(x);
  assert.deepEqual(hiddenSent(fake).slice(told),[['edit',[0,false]]]);
  assert.equal(link.active,true,link.stopped??'');
});

test('a filter is told to the session with the rows it hides, and its removal too', async()=>{
  const x=open(), {w,link,settled,fake,store}=x;
  await settled();
  // A1:A5 with A1 as the heading, keeping the rows that hold 71: rows 3 to 5 are hidden, and a filter is at work.
  await act(x,'autoFilter',{current:{cell:[0,0],range:{x:0,y:0,width:1,height:5}},columns:[],rows:[]},{column:0,mode:'equals',query:'71',header:true});
  assert.ok(store.autoFilter,'the page holds the filter');
  assert.deepEqual(hiddenSent(fake),[['edit',[0,true,2,4]]]);
  await act(x,'autoFilter',selection,{clear:true});
  assert.deepEqual(hiddenSent(fake).at(-1),['edit',[0,false]]);
  await back(x);
  assert.deepEqual(hiddenSent(fake).at(-1),['edit',[0,true,2,4]]);
  assert.equal(link.active,true,link.stopped??'');
  // A filter the file had that the page does not handle: at work for as long as the page leaves it as it was.
  link.filteredInFile=new Set(['Data']);
  assert.equal(link.filtered(w.sheets[0]),true,'the page holds a filter');
  await back(x);
  assert.equal(store.autoFilter,null);
  assert.equal(link.filtered(w.sheets[0]),true,'no filter of the page, and the file had one that stands as it was');
  assert.deepEqual(hiddenSent(fake).at(-1),['edit',[0,true]]);
  link.filteredInFile=new Set(['Another']);
  assert.equal(link.filtered(w.sheets[0]),false,'the file had one on another worksheet only');
});

test('a new worksheet is taken to hide nothing, and is told only when it does', async()=>{
  const x=open(), {w,link,settled,fake}=x;
  await settled();
  await act(x,'insertSheet');
  assert.deepEqual(hiddenSent(fake),[],'the session takes a new worksheet to hide no row');
  // Rows hidden on the new worksheet, which is the first now: told under its place in the workbook.
  assert.ok(worksheetAction(w,0,rowsFrom(4,3),'hideRows').changed); w.changed(); await settled();
  assert.deepEqual(hiddenSent(fake),[['edit',[0,false,4,6]]]);
  // Rows put in on the worksheet the workbook was opened with: only that worksheet is told again.
  assert.ok(worksheetAction(w,1,rowsFrom(0,1),'insertRow').changed); w.changed(); await settled();
  assert.deepEqual(movesSent(fake).at(-1),{action:'lines',sheet:1,of:'rows',put:true,at:0,count:1,how:'new',hidden:[[1,false]]});
  assert.equal(link.active,true,link.stopped??'');
});

test('worksheets renamed, added, taken back, made again and deleted are told to the session', async()=>{
  const x=open(), {w,link,settled,fake,alike}=x;
  await settled();
  const lists=()=>fake.requests.filter(q=>q.action==='sheets').map(({list,gone})=>({list,gone}));
  // A rename: the list as it is, with the new name. The worksheet keeps the number it was opened with.
  await act(x,'renameSheet',selection,{name:'Weights'});
  assert.equal(link.active,true,link.stopped??'');
  assert.deepEqual(lists().at(-1),{list:[[0,'Weights']],gone:[]});
  assert.equal(alike(),3);
  // A worksheet added before the current one gets the next number.
  await act(x,'insertSheet');
  assert.deepEqual(lists().at(-1),{list:[[1,'Sheet 1'],[0,'Weights']],gone:[]});
  assert.deepEqual(fake.order,[1,0]);
  assert.equal(alike(),3,'the formulas are on the second worksheet now');
  // A number typed on the worksheet that was first is sent under its place now.
  assert.ok(w.sheets[1].store.type([[0,0,'80']])); w.changed(); await settled();
  assert.deepEqual(fake.requests.filter(q=>q.action==='edit').at(-1).cells,[[1,0,0,1,80]]);
  assert.equal(alike(),3);
  // Taken back twice: the number, then the adding. The added worksheet is missing from the list, and not gone.
  await back(x); await back(x);
  assert.deepEqual(lists().at(-1),{list:[[0,'Weights']],gone:[]});
  // Made again: its number returns.
  await again(x);
  assert.deepEqual(lists().at(-1),{list:[[1,'Sheet 1'],[0,'Weights']],gone:[]});
  assert.equal(alike(),3);
  // Deleted: gone for good.
  assert.ok(worksheetAction(w,0,selection,'deleteSheet',{confirmed:true}).changed);
  w.changed(); await settled();
  assert.deepEqual(lists().at(-1),{list:[[0,'Weights']],gone:[1]});
  assert.equal(link.active,true,link.stopped??'');
  assert.equal(lists().length,5);
  // The next worksheet that is added gets a number of its own.
  await act(x,'insertSheet');
  assert.deepEqual(lists().at(-1),{list:[[2,'Sheet 1'],[0,'Weights']],gone:[]});
});

test('a formula text is spelt alike before it is compared', ()=>{
  assert.equal(spelling('=sum( a1:a5 )'),'SUM( A1:A5 )');
  assert.equal(spelling("='My Data'!b$3:$E2+'It''s'!A1"),"'My Data'!B2:$E$3+'It''s'!A1");
  assert.equal(spelling('Data!$13:2+c:A'),"'Data'!2:$13+A:C");
  assert.equal(spelling('=IF(A1="a1:b2 \'x\'!",z9:a1,"")'),'IF(A1="a1:b2 \'x\'!",A1:Z9,"")');
  assert.equal(spelling('=#REF!A5+Sheet1!#REF!'),"#REF!A5+'Sheet1'!#REF!");
  // As a file has the newer functions and the whole of an array, and as the page writes them.
  assert.equal(spelling("_xlfn._xlws.SORT(_xlfn.ANCHORARRAY('Renamed in trial'!G2),2,-1)"),spelling("SORT('Renamed in trial'!G2#,2,-1)"));
  assert.equal(spelling('(B2-AVERAGE($B$2:$B$15))/_xlfn.STDEV.S($B$2:$B$15)'),'(B2-AVERAGE($B$2:$B$15))/STDEV.S($B$2:$B$15)');
  assert.equal(spelling('SUM(_xlfn.ANCHORARRAY(D5))+"_xlfn.x"'),'SUM(D5#)+"_xlfn.x"');
  assert.notEqual(spelling('SUM(D5#)'),spelling('SUM(D5)'));
  // The name of a worksheet is no function: another name is another worksheet, or its new name.
  for(const [one,other] of [["'_xlfn.Data'!A1+3",'Data!A1+3'],['_xlfn.Data!A1','Data!A1'],["'_xlpm.Data'!A1",'Data!A1'],["'_xlfn._xlws.Data'!A1",'Data!A1'],["'Maß'!A1",'MASS!A1'],["'\u00b5'!A1","'\u03bc'!A1"],['DATA!A1','Data!A1'],
    ["'-Data'!A1",'-Data!A1'],["'1+Data'!A1",'1+Data!A1'],["'A1:Data'!A1",'A1:Data!A1'],["'Data''!A1'!B1","'Data'!A1'!B1"],
    ["'B2:A1'!C1","'A1:B2'!C1"],["'a\"b'!A1+'c\"d'!A1","'a\"b'!A1+'c\"D'!A1"]]) assert.notEqual(spelling(one),spelling(other),one);
  assert.equal(spelling("_xlfn.STDEV.S('_xlfn.Data'!b2:a1)"),"STDEV.S('_xlfn.Data'!A1:B2)");
  for(const [one,other] of [["'Data'!A1",'Data!a1'],["'TRUE'!A1:B2",'TRUE!B2:A1'],["'Année'!Total",'Année!total']]) assert.equal(spelling(one),spelling(other),one);
  assert.equal(spelling("_xlfn.LET(_xlpm.x,'a\"b'!a1,_xlpm.x*2)"),spelling("let(x,'a\"b'!A1,x*2)"));
});

test('loading another workbook starts afresh', async()=>{
  const {w,link,settled,type,fake}=open();
  await settled();
  await type(0,0,'80');
  w.load({name:'Plain.xlsx',sheets:[{name:'Sheet 1',cells:[cell(0,0,1)],headerRow:false,columns:4,rows:10}],calculation:{},formulaCount:0});
  await settled();
  assert.equal(link.active,false);
  assert.equal(link.stopped,null);
  const sent=fake.requests.length;
  w.sheets[0].store.type([[0,0,'5']]); w.changed(); await settled();
  assert.equal(fake.requests.length,sent);
});

test('values are compared as Excel shows them', ()=>{
  assert.equal(compareValues(0.1+0.2,0.3),'same');                  // equal at fifteen figures
  assert.equal(compareValues(1,1+3e-13),'close');
  assert.equal(compareValues(1,1.001),'differ');
  assert.equal(compareValues(null,''),'same');
  assert.equal(compareValues('a','a'),'same');
  assert.equal(compareValues('a','A'),'differ');
  assert.equal(compareValues(true,true),'same');
  assert.equal(compareValues(true,1),'differ');
  assert.equal(compareValues({error:'#N/A'},{error:'#N/A'}),'same');
  assert.equal(compareValues({error:'#N/A'},{error:'#DIV/0!'}),'differ');
  assert.equal(compareValues(46000.5,46000.5+0.4/86400000),'close');  // dates and times are compared by their numbers, not by their texts
  assert.equal(compareValues(46000.5,46000.5+1/86400),'differ');      // a second
});

test('what the page shows for a result is read with its standing', ()=>{
  const store={serialAt:(c,r)=>r===6?46027.123456789:NaN,calcErrors:new Map([['0,1','#SHEET!'],['0,2','#UNSUPPORTED!'],['0,5','#DIV/0!']]),calcPreview:new Map([['0,1',12.5]]),
    cols:[{kindAt:r=>r===0?1:r===5?6:r===6||r===8?3:r===7?5:2,numAt:()=>4.25,text:new Map(),get:r=>r===5?'#DIV/0!':r===6?'2026-01-05 02:57:46.667':r===7?'TRUE':r===8?'1850-06-01':'x'}]};
  assert.deepEqual(pageResult(store,0,0),{state:'ok',value:4.25});
  assert.deepEqual(pageResult(store,0,1),{state:'preview',value:12.5});
  assert.deepEqual(pageResult(store,0,2),{state:'none',token:'#UNSUPPORTED!'});
  assert.deepEqual(pageResult(store,0,5),{state:'ok',value:{error:'#DIV/0!'}});
  assert.deepEqual(pageResult(store,0,6),{state:'ok',value:46027.123456789});
  assert.deepEqual(pageResult(store,0,8),{state:'ok',value:'1850-06-01'});         // a date that Excel cannot hold is its text
  assert.deepEqual(pageResult(store,0,7),{state:'ok',value:true});
  assert.deepEqual(pageResult(store,3,0),{state:'ok',value:null});
});

test('the results of an answer are counted, one by one and in blocks',()=>{
  assert.equal(resultCount({cells:[{},{}],blocks:[{n:3},{n:1}]}),6);
  assert.equal(resultCount({cells:[{}]}),1);
  assert.equal(resultCount({}),0);
});

test('the numbers of a block are read from their bytes exactly, with and without the JavaScript engine\'s own decoder',()=>{
  const values=[0,-0,1,-1,0.1,0.1+0.2,1/3,-1/3,Math.PI,5e-324,2.2250738585072014e-308,1.7976931348623157e308,123456789012345678,1e15,-999999999999999,70.5];
  for(let count=0;count<=values.length;count++){
    // Every count from none to sixteen: each amount of padding at the end of the base64 is met.
    const text=numberBytes(values.slice(0,count));
    for(const decode of [undefined,base64Bytes]){
      const got=blockNumbers(text,decode);
      assert.equal(got.length,count);
      for(let i=0;i<count;i++)assert.ok(Object.is(got[i],values[i]),`${values[i]} read as ${got[i]}`);
    }
  }
  // Bytes that do not begin where a number may begin in memory are read all the same.
  const odd=new Uint8Array(17); odd.set(Buffer.from(numberBytes([70.5,-0]),'base64'),1);
  const shifted=blockNumbers('',()=>odd.subarray(1));
  assert.ok(Object.is(shifted[0],70.5) && Object.is(shifted[1],-0) && shifted.length===2);
  // The decoder for older Safari against Node's, on bytes of every length and value.
  for(let n=0;n<70;n++){
    const bytes=Buffer.from(Array.from({length:n},(_, i)=>(i*37+n*11)%256));
    assert.deepEqual([...base64Bytes(bytes.toString('base64'))],[...bytes]);
  }
  assert.deepEqual([...base64Bytes(Buffer.from([251,255,254,62,63]).toString('base64'))],[251,255,254,62,63]);
  // What is not base64 is refused: a wrong length, a character that does not belong, padding in the middle, bits left over.
  for(const bad of ['A','AAA','AAAAA','AA=A','A===','====','AAA\u00e9','AAA\u0141','AA A','AA-_','AB==','AAB=','=AAA','AAAA=AAA'])
    assert.throws(()=>base64Bytes(bad),undefined,bad);
  assert.throws(()=>blockNumbers('AAAA'));
});

test('a session that answers with lists of values is followed like one that answers cell by cell', async()=>{
  const {settled,type,alike,edits,fake,store,link}=open({prepare:fake=>{fake.blocks=true;}});
  await settled();
  assert.equal(alike(),3);
  assert.equal(await type(0,0,'80'),true);
  assert.deepEqual(edits().at(-1).cells,[[0,0,0,1,80]]);
  assert.equal(alike(),3);
  assert.deepEqual(pageResult(store,1,1),{state:'ok',value:160});
  assert.equal(link.stopped,null);
});
