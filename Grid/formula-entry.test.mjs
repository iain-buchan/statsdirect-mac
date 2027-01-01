import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {fileURLToPath} from 'node:url';
import {build} from 'esbuild';
import * as source from './formula-entry.mjs';
import table from './formula-functions.json' with {type:'json'};

// What may be typed is decided twice: here on the page, and by the engine's own reader when the workbook is saved
// (FormulaEngine/Tests/EntryTests.cs). Both go through the same lists of formulas.
const lines=name=>readFileSync(new URL('../FormulaEngine/Tests/'+name,import.meta.url),'utf8').split('\n').slice(0,-1).map(line=>line.split('\t'));
const cases=lines('entry-cases.txt'), refused=lines('entry-refused.txt');
const sheets=cases.filter(([kind])=>kind==='sheet').map(([,name])=>name);
const namesIn=list=>JSON.parse(list.find(([kind])=>kind==='known')[1]);

// The page is built for the web view of macOS 14.
const packed=await build({entryPoints:[fileURLToPath(new URL('./formula-entry.mjs',import.meta.url))],
  target:'safari17', platform:'browser', format:'esm', bundle:true, minify:true, write:false});
const bundle=await import('data:text/javascript;base64,'+Buffer.from(packed.outputFiles[0].contents).toString('base64'));

for(const [kind,page] of Object.entries({source,bundle})) test(kind+': what may be typed, and how a file\'s formula is shown',()=>{
  const known=page.namesOf(namesIn(cases)), names=(name,sheet)=>known(name,sheet ?? 'S1');
  const count={o:0,d:0,no:0,shown:0};
  for(const [decision,text,other] of cases) {
    if(!Object.hasOwn(count,decision)) continue;
    count[decision]++;
    if(decision==='no') assert.throws(()=>page.parseNewEntry('='+text,sheets,names),Error,text);
    else if(decision==='shown') {
      assert.equal(page.editableFormula(text,sheets,names) ?? '',other,text);
      // Entered as it is shown it is the same formula again, unless Excel stores it as one that may fill cells.
      if(other) {
        const {body,dynamic}=page.parseNewEntry('='+other,sheets,names);
        assert.equal(body,other);
        if(!dynamic) assert.equal(page.savedFormula(body,sheets,names),page.visibleFormula(text),text);
      }
    } else {
      assert.deepEqual(page.parseNewEntry('='+text,sheets,names),{body:text,dynamic:decision==='d'},text);
      if(decision==='d') assert.equal(bare(page.editableDynamic(other,sheets,names)),bare(held(text)));
      // A worksheet's name that could be read as something else comes back in quotation marks.
      if(!text.includes('@')) assert.equal(bare(page.visibleFormula(other)),bare(held(text)));
    }
  }
  assert.ok(Object.values(count).every(n=>n>25),JSON.stringify(count));
});

const bare=formula=>formula.replace(/'([\p{L}_][\p{L}\p{Nd}_.]*)'!/gu,'$1!');
// Of a reference to a deleted worksheet a file holds #REF! alone, without the cells.
const held=formula=>formula.replace(/#REF!(?:#REF!|[$\w]+(?::[$\w]+)?)/g,'#REF!');
for(const [kind,page] of Object.entries({source,bundle})) test(kind+': a worksheet named like a mark of Excel\'s keeps its name',()=>{
  const sheets=['S1','_xlfn.Data','_xlpm.x'];
  for(const text of ['_xlfn.Data!A1+3','SUM(_XLFN.data!A1#)',"STDEV.S('_xlfn.Data'!A1:A3,_xlpm.x!A1)"]) assert.equal(page.parseNewEntry('='+text,sheets).body,text);
  for(const text of ['_xlfn.STDEV.S(A1:A3)','LET(_xlpm.x,1,_xlpm.x)','_xlfn.Other!A1']) assert.throws(()=>page.parseNewEntry('='+text,sheets),Error,text);
  assert.equal(page.visibleFormula("_xlfn.STDEV.S(_xlfn.Data!A1:A3,'_xlfn.Data'!A1,_xlfn.ANCHORARRAY(_xlpm.x!A1))"),"STDEV.S(_xlfn.Data!A1:A3,'_xlfn.Data'!A1,_xlpm.x!A1#)");
  // The file gets quotation marks round it, which count.
  const long=length=>'=_xlfn.Data!A1+'+' '.repeat(length-16)+'1';
  assert.ok(page.parseNewEntry(long(8190),sheets));assert.throws(()=>page.parseNewEntry(long(8191),sheets),/function names fit in 8,192 characters/);
  // So does any other name that could be read as something else, and no other.
  for(const [name,round] of [['TRUE',2],['false',2],['Q1',2],['R1C1',2],['Data.1',2],['Année',2],['Data',0],['ABCD1',0]]) {
    const at=length=>'='+name+'!A1+'+' '.repeat(length-name.length-6)+'1', known=['S1',name];
    assert.equal(at(8192-round).length,8192-round);
    assert.ok(page.parseNewEntry(at(8192-round),known),name);assert.throws(()=>page.parseNewEntry(at(8193-round),known),/8,192 characters/,name);
  }
});

// Every formula of which Excel's answers are recorded is taken here, but for the few in entry-refused.txt (x), and none
// that Excel refuses is (r). An older one is taken again as it is shown. (Tests/formula-entries.mjs asks for Excel's form and signs.)
test('the formulas with Excel\'s answers are taken, older ones as they are shown, and those it refuses are not',()=>{
  const known=source.namesOf(namesIn(refused)), names=(name,sheet)=>known(name,sheet ?? 'S1');
  const left=new Set(refused.filter(([kind])=>kind==='x').map(([,text])=>text));
  const here=['S1','V1','E1','T2'], seen=new Set(), decide=text=>{ try { return source.parseNewEntry('='+text,here,names); } catch { return null; } };
  let shown=0;
  const wrong=[];
  for(const file of ['excel-lists','excel-edges','excel-nested','excel-everyday','excel-subtotal'])
    for(const [row,recorded,first] of lines(file+'.txt')) {
      if(!/^(?:\d+|-)$/.test(row) || first===undefined) continue;
      const text=source.visibleFormula(recorded);
      if(seen.has(text)) continue;
      seen.add(text);
      const entry=decide(text);
      if(left.has(text)===!!entry || entry && entry.body!==text) wrong.push(text);
      const older=source.editableFormula(text,here,names);
      if(older===null) continue;
      shown++;
      const again=decide(older);
      if(!again || again.body!==older || !again.dynamic && !text.includes('@') && source.savedFormula(older,here,names)!==text) wrong.push(older);
    }
  assert.deepEqual(wrong.slice(0,10),[]);
  assert.ok(seen.size>75000 && shown>60000,[seen.size,shown].join());
  for(const [kind,text] of refused) if(kind==='r') assert.equal(decide(text),null,text);
});

// (Excel for Windows, 30 December 2026.) It leaves an @ out of the file where it shows one by itself.
for(const [kind,page] of Object.entries({source,bundle})) test(kind+': an @ before a choice by a list stays in the file, also where LET gives the choice',()=>{
  const choice='IF({TRUE,FALSE},A1:A6,B1:B6)', saved=text=>{
    const {body,dynamic}=page.parseNewEntry('='+text,['S1']);
    assert.ok(!dynamic,text);
    return page.savedFormula(body,['S1']);
  };
  for(const text of ['@'+choice,'@CHOOSE({1,2},A1:A6,B1:B6)',`@LET(x,1,${choice})`,`@LET(x,${choice},x)`,`ABS(@LET(x,1,${choice}))`,`@LET(x,1,${choice})&"x"`,
    `@LET(x,1,LET(y,2,${choice}))`,`COUNTIF(A1:A6,@LET(x,1,${choice}))`]) {
    assert.equal(saved(text),text);
    // What Excel shows for such a LET without the @ was not asked: a file's formula of that kind is not for editing.
    if(text.includes('LET')) assert.equal(page.editableFormula(text.replace('@',''),['S1']),null,text);
  }
  for(const text of ['@LET(x,1,A1:A6)','@LET(x,1,IF(TRUE,A1:A6,B1:B6))','@LET(x,1,IF({TRUE,FALSE},A1,B1))',`@LAMBDA(x,${choice})(1)`,`@LET(x,1,IF(TRUE,${choice}))`,`@IFS(TRUE,${choice})`])
    assert.equal(saved(text),text.slice(1));
});

test('a refusal says what to do',()=>{
  const known=source.namesOf(namesIn(cases)), names=(name,sheet)=>known(name,sheet ?? 'S1');
  for(const [text,reason] of [
    ['A1','Begin a formula with ='], ['=','Enter a formula'], ['=A1\n+1','line breaks'], ['=1 2','operator or a comma'], ['=SUM(A1','close the parentheses'],
    ['=(A1','Close the parentheses'], ['=Nope!A1','worksheet name'], ['=A1048577','XFD1048576'], ['=NOSUCH(1)','does not calculate NOSUCH'],
    ['=nosuch+1','no name nosuch'], ['=Weights(1)','Weights is not a function'], ['=ROUND(1)','ROUND needs 2 arguments'], ['=IF(1)','IF needs 2 to 3 arguments'],
    ['=COUNTIF({1,2},1)','COUNTIF needs cells or a range as its first argument'], ['=SUMIFS(A1:A2,B1:B2)','SUMIFS needs 3 to 255'], ['=SUMIFS(A1:A2,B1:B2,1,C1:C2)','criterion'],
    ['=IFS(A1,1,B1)','a value'], ['=SORTBY(A1:A5,B1:B5,1,C1:C5)','an order'], ['=AGGREGATE(9,6,A1,B1,3)','fifth'], ['=1234567890123456','15 significant'], ['=1E309','number range'], ['={1,2;3}','same number of values'], ['={A1}','between { and }'],
    ['="'+'x'.repeat(256)+'"','255 characters'], ['=A1'+' '.repeat(8190),'8,192'], ['=HYPERLINK("https://example.org")','#A1'], ['=CELL("filename",A1)','cell property'],
    ['=LET(x2,1,x2)','cannot look like a cell'], ['=LET(x,1,x,2,x)','twice'], ['=_xlfn.STDEV.S(A1:A5)','without _xl'], ['=5(1)','operator'], ['=(5)(1)','can be called'],
    ['='+'ABS('.repeat(66)+'1'+')'.repeat(66),'64 levels'], ['='+Array(2100).fill('A1').join('+'),'Split the formula'], ['=😀','quotation marks'],
  ]) assert.throws(()=>source.parseNewEntry(text,sheets,names),error=>error.constructor===Error && error.message.includes(reason),text.slice(0,60)+' | '+reason);
  for(const text of [null,undefined,{},[],1]) assert.throws(()=>source.parseNewEntry(text),Error);
});

// Excel for Mac 16.118 closes on =IRR(OFFSET(A1:A3,{0,1},0)) as an array formula, and on =SUM(IRR(…)) as an ordinary one (30 December 2026).
test('IRR takes one range of payments: several, made by OFFSET or INDIRECT, are refused, and one is not',()=>{
  const names=name=>({Payments:{}, Several:{ranges:true}, Rate:{call:true}, Moved:{call:true, ratesOf:true}, Both:{rates:true}})[name];
  const offset='OFFSET(A1:A3,{0,1},0)';
  for(const several of [offset, 'OFFSET(A1,{0,1},0)', 'OFFSET(A1,0,0,A1:A3,1)', 'OFFSET(A1:A3,ROW(A1:A2)-1,0)', 'OFFSET(A1:A3,-{0,1},0)', 'OFFSET(A1:A3,@{0,1},0)', '@OFFSET(A1:A3,{0,1},0)', 'LET(k,{0,1},OFFSET(A1:A3,@k,0))', 'OFFSET(A1:A3,INT({0,1}),0)', 'OFFSET(A1:A3,SEQUENCE(2),0)', 'OFFSET(A1:A3,(B1:B3),0)',
    'OFFSET(A1:A3,TRANSPOSE(B1:B3),0)', 'OFFSET(A1:A3,B1#,0)', 'OFFSET(A1:A3,IFERROR({0,1},0),0)', 'INDIRECT({"A1:A3","B1:B3"})', 'INDIRECT("A"&ROW(1:3))', `IF(TRUE,${offset})`, `CHOOSE(1,${offset})`, `CHOOSE(2,A1:A3,${offset})`, `OFFSET(${offset},0,0)`,
    `LET(x,${offset},x)`, 'LET(k,{0,1},OFFSET(A1:A3,k,0))', 'Several', 'IF(TRUE,Several)', 'OFFSET(Several,0,0)', 'LET(x,Several,x)'])
    for(const formula of [`IRR(${several})`, `IRR(${several},0.1)`, `IRR({-100,230,-132},${several})`, `SUM(IRR(${several}))`, `IF(A1>0,IRR(${several}),0)`, `LET(r,IRR(${several}),r)`, `LET(p,${several},IRR(p))`, `LAMBDA(p,IRR(p))(${several})`,
      `LET(f,LAMBDA(p,IRR(p)),f(${several}))`, `LET(f,LAMBDA(p,IRR(p)),f(A1:A3)+f(${several}))`])
      assert.throws(()=>source.parseNewEntry('='+formula,['Data'],names),/^Error: IRR takes one range of payments, not several\. Give each range an IRR of its own\.$/,formula);
  for(const formula of ['LAMBDA(k,IRR(OFFSET(A1:A3,k,0)))({0,1})', 'LET(f,LAMBDA(k,IRR(OFFSET(A1:A3,k,0))),f({0,1}))', 'LET(k,{0,1},IRR(OFFSET(A1:A3,k,0)))', 'Both', 'SUM(Both)+1',
    'Moved({0,1})', 'Moved(A1:A2)', 'LET(f,Moved,f({0,1}))', 'LAMBDA(k,Moved(k))({0,1})', 'LAMBDA(k,LAMBDA(j,IRR(OFFSET(A1:A3,k+j,0)))(1))({0,1})', 'BYROW(A1:B2,Moved)', 'BYROW({1,2},Moved)', 'BYCOL(A1:B2,LET(f,Moved,f))',
    'BYROW(A1:B2,LAMBDA(r,IRR(OFFSET(A1:A3,r,0))))', 'REDUCE({0,1},A1:A2,LAMBDA(a,v,IRR(OFFSET(A1:A3,a,0))))', 'SCAN(A1:A2,A1:A2,Moved)'])
    assert.throws(()=>source.parseNewEntry('='+formula,['Data'],names),/IRR takes one range of payments/,formula);
  for(const one of ['A1:A9', 'OFFSET(A1,0,0,B1)', 'OFFSET(A1,0,0,COUNT(A:A),1)', 'OFFSET(A1,0,0,MATCH(9E9,A:A))', 'OFFSET(A1,0,0,INDEX(B:B,C1))', 'OFFSET(A1,0,0,IFERROR(INDEX(B:B,C1),12))', 'OFFSET(A1,0,0,VLOOKUP(3,B1:C9,2,0))', 'OFFSET(A1,0,0,ROWS(A1:A9))',
    'OFFSET(A1,MAX(ROW(A1:A3)),0,5)', 'OFFSET(A1,0,0,SUMPRODUCT(--(A1:A9>3)))', 'OFFSET(A1,0,0,XMATCH(9,A1:A9))', 'OFFSET(A1:A3,SUM({0,1}),0)', 'OFFSET(A1:A3,@B1:B3,0)', '@OFFSET(A1,1,0,@A1:A3,1)', 'LET(k,B1:B3,OFFSET(A1:A3,@k,0))', 'INDIRECT("A1:A"&B1)', 'INDIRECT("A1:A"&COUNT(A:A))', 'Payments', 'OFFSET(Payments,1,0)',
    'IF(B1=1,A1:A5,C1:C5)', 'CHOOSE(B1,A1:A5,C1:C5)', 'INDEX(A1:C9,0,B1)', 'LET(n,COUNT(A:A),OFFSET(A1,0,0,n))'])
    for(const formula of [`IRR(${one})`, `SUM(IRR(${one}))`, `LET(p,${one},IRR(p))`, `LAMBDA(p,IRR(p))(${one})`, `NPV(IRR(${one}),${offset})`]) source.parseNewEntry('='+formula,['Data'],names);
  for(const formula of ['Moved(1)', 'Moved(SUM({0,1}))', 'Moved(B1)+Moved(B2)', 'LAMBDA(k,Moved(k))(1)', 'MAP({0,1},Moved)', 'MAP({0,1},LAMBDA(k,Moved(k)))', 'BYROW(A1:A2,Moved)', 'BYCOL(A1:B1,Moved)', 'BYROW(A1:B2,LAMBDA(r,Moved(SUM(r))))',
    'REDUCE(0,{0,1},LAMBDA(a,v,a+IRR(OFFSET(A1:A3,v,0))))', 'SCAN(0,{0,1},LAMBDA(a,v,a+Moved(v)))', 'MAP(B1:B3,LAMBDA(n,IRR(OFFSET(A1,0,0,n))))', 'BYROW(A1:C3,LAMBDA(r,IRR(r)))', 'LET(f,LAMBDA(k,IRR(OFFSET(A1:A3,k,0))),f(0)+f(1))', 'LET(k,{0,1},SUM(k)+IRR(A1:A3))', `SUMPRODUCT(SUBTOTAL(9,${offset}))`]) source.parseNewEntry('='+formula,['Data'],names);
  // One that a file brought is shown for editing, so that it can be changed.
  assert.equal(source.editableFormula(`IRR(${offset})`),'IRR(OFFSET(A1:A3,@{0,1},0))'); assert.equal(source.editableDynamic(`IRR(${offset})`),`IRR(${offset})`);
});

test('the lengths a formula may have, with the marks a file puts into it',()=>{
  const taken=text=>{ try { source.parseNewEntry(text,['S1']); return true; } catch { return false; } };
  assert.ok(taken('=A1'+' '.repeat(8189)));
  assert.ok(taken('=STDEV.S(A1:A5'+' '.repeat(8191-6-14)+')') && !taken('=STDEV.S(A1:A5'+' '.repeat(8191-5-14)+')'));
  assert.ok(taken('='+'ABS('.repeat(64)+'1'+')'.repeat(64)));
  assert.ok(taken('=SUM('+Array(255).fill('A1').join(',')+')') && !taken('=SUM('+Array(256).fill('A1').join(',')+')'));
  assert.ok(taken('='+Array(1990).fill('A1').join('+')));
  assert.ok(taken('="'+'x'.repeat(255)+'"') && taken('="😀"&"µ"'));
});

test('a formula that is a chain of thousands of operators is shown for editing',()=>{
  // (From some 1,500 on the page could not follow it, and the editor failed.)
  for(const body of ['1+'.repeat(3990)+'A1','1&'.repeat(3990)+'A1','1='.repeat(3990)+'1','A1'+'%'.repeat(8000),'1%-'.repeat(2600)+'(1+A1)','ABS('+'A1/'.repeat(1900)+'1)'])
    assert.equal(source.editableFormula(body,['Sheet1']),body);
  assert.equal(source.editableFormula('A1:A3+'.repeat(900)+'1',['Sheet1']),'@A1:A3+'.repeat(900)+'1');
  // One that goes deeper than that is not, and nothing fails.
  const calls='LAMBDA(1)'+'()'.repeat(3900), shown=source.editableFormula(calls,['Sheet1']);
  assert.ok(shown===null || shown===calls);
});
test('worksheets are found whatever their capitals, and only those of the workbook; without a list any is taken',()=>{
  for(const text of ["sTuDy!A1+'RAW Data'!B5","'o''BRIEN'!A1","équipe!$XFD$1",'A1&"Missing!A1"'])
    assert.equal(source.parseNewEntry('='+text,['Study','Raw data',"O'Brien",'Équipe']).body,text);
  // (.NET compares letter by letter, so ß is not SS.)
  assert.throws(()=>source.parseNewEntry('=SS!A1',['ß']),/worksheet name/);
  assert.equal(source.parseNewEntry('=Any!A1').body,'Any!A1');
});

test('suggestions and help go by the same table as the check',()=>{
  assert.deepEqual([...source.formulaFunctions],Object.keys(table));
  assert.deepEqual(Object.keys(table),Object.keys(table).toSorted());
  assert.equal(new Set(source.formulaSuggestions).size,source.formulaFunctions.length+2);
  for(const name of source.formulaSuggestions) assert.ok(source.formulaHelp('='+name.toLowerCase()+'(').startsWith(name+' · '),name);
  for(const name of ['WEBSERVICE','RTD','INFO','ECMA.CEILING']) assert.equal(source.formulaHelp('='+name+'('),'');
  assert.match(source.formulaHelp('=MINVERSE('),/spills/);
  assert.match(source.formulaHelp('=@ROUND('),/^ROUND · 2 arguments/);
  assert.match(source.formulaHelp('=TODAY('),/an analysis cannot use it/);
});
