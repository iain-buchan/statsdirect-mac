import {test} from 'node:test';
import assert from 'node:assert/strict';
import {editableDynamic, editableFormula, formulaTranslator, namesOf, parseNewEntry, sameCopiedFormula} from './formula-entry.mjs';

const sheets=['S1','Data',"O'Brien A1",'A1','Équipe','_xlfn.Data'];
const known=namesOf([{name:'Rate',sheet:'Data',one:true},{name:'A1_label',one:true},{name:'Bump',call:true}]);
const names=(name,on)=>known(name,on ?? 'S1');
const translate=body=>formulaTranslator(body,sheets,names);
const entry=body=>parseNewEntry('='+body,sheets,names);

test('each copy starts from the original formula, with separate row and column locks at both ends',()=>{
  const body='SUM( B2 , $B2 , B$2 , $B$2 , $B3:C$8 , D$7:$C6 )', copy=translate(body);
  assert.equal(copy(0,0),body);
  assert.equal(copy(3,1),'SUM( C5 , $B5 , C$2 , $B$2 , $B6:D$8 , E$7:$C9 )');
  assert.equal(copy(-1,-1),'SUM( A1 , $B1 , A$2 , $B$2 , $B2:B$8 , C$7:$C5 )');
  assert.equal(copy(0,0),body);
  assert.equal(translate('SUM(A$1:A1)')(19999,0),'SUM(A$1:A20000)');
  assert.equal(translate('SUMIFS(B$1:B$20000,D$1:D$20000,">="&D1,C$1:C$20000,"<5")')(10000,0),
    'SUMIFS(B$1:B$20000,D$1:D$20000,">="&D10001,C$1:C$20000,"<5")');
});

test('whole rows and columns, with and without a sheet name, move only on their own axis',()=>{
  const copy=translate('SUM(1:$8,$2:5,C:$E,$F:H,S1!$9:10,Data!I:$K)');
  assert.equal(copy(3,1),'SUM(4:$8,$2:8,D:$E,$F:I,S1!$9:13,Data!J:$K)');
  assert.equal(copy(3,0),'SUM(4:$8,$2:8,C:$E,$F:H,S1!$9:13,Data!I:$K)');
  assert.equal(copy(0,-2),'SUM(1:$8,$2:5,A:$E,$F:F,S1!$9:10,Data!G:$K)');
  assert.equal(translate('SUM($1:$1048576,$A:$XFD,$XFD$1048576)')(-1,1),'SUM($1:$1048576,$A:$XFD,$XFD$1048576)');
  assert.equal(translate('SUM($01:002,$A03:Z$09)')(1,1),'SUM($01:3,$A4:AA$09)');
});

test('a cell-like sheet name, quoted apostrophe, workbook name and function keep their spelling',()=>{
  const copy=translate("SUM('O''Brien A1'!$B2:C$4,A1!B2,'A1'!$C2,équipe!D2,_xlfn.Data!Z3,Data!Rate,Bump(A1_label),LOG10(A1))");
  const translated="SUM('O''Brien A1'!$B4:D$4,A1!C4,'A1'!$C4,équipe!E4,_xlfn.Data!AA5,Data!Rate,Bump(A1_label),LOG10(B3))";
  assert.equal(copy(2,1),translated);
  assert.equal(entry(translated).body,translated);
  assert.equal(translate('LET(f,LAMBDA(item,item+$D3),f(B2))')(1,2),'LET(f,LAMBDA(item,item+$D4),f(D3))');
});

test('quoted cells, arrays, error values and powers of ten are data',()=>{
  const body='SUM({"A1","B2";1E10,2},1e-10,INDIRECT("B2"),IFERROR(#REF!,A1)) & "A1 ""B2"" 😃" & Z99';
  assert.equal(translate(body)(1,1),'SUM({"A1","B2";1E10,2},1e-10,INDIRECT("B2"),IFERROR(#REF!,B2)) & "A1 ""B2"" 😃" & AA100');
  assert.equal(translate('HYPERLINK("#A1",A1)')(1,1),'HYPERLINK("#A1",B2)');
  assert.equal(translate('IFERROR(#N/A,42)')(1,1),'IFERROR(#N/A,42)');
});

test('translate the editable form, keeping @ and # and checking the new array shape on entry',()=>{
  assert.equal(translate(editableFormula('A1:A6+1'))(2,1),'@B3:B8+1');
  assert.equal(translate(editableDynamic('_xlfn.ANCHORARRAY(A1)'))(0,1),'B1#');
  assert.equal(translate('IFERROR(@B2#+SUM(S1!C3#),0)')(1,1),'IFERROR(@C3#+SUM(S1!D4#),0)');
  const source='XLOOKUP(A1,A1:$A$2,B1:$B$2)';
  assert.equal(entry(source).dynamic,false);
  assert.deepEqual(entry(translate(source)(0,1)),{body:'XLOOKUP(B1,B1:$A$2,C1:$B$2)',dynamic:true});
  // Moving a whole column to the name chosen for LET makes the destination ambiguous.
  assert.throws(()=>entry(translate('LET(b,1,SUM(A:A))')(0,1)),/may be columns or your names/);
});

test('failed shifts are refused before any truncated reference can be returned',()=>{
  assert.equal(translate('Z9+ZZ99+XFC1048575')(1,1),'AA10+AAA100+XFD1048576');
  assert.equal(translate('AA10+AAA100+XFD1048576')(-1,-1),'Z9+ZZ99+XFC1048575');
  assert.equal(translate('A1')(1048575,16383),'XFD1048576');
  assert.equal(translate('XFD1048576')(-1048575,-16383),'A1');
  for(const [text,row,col] of [
    ['A1',-1,0],['B2:A$1',0,-1],['SUM($A$2:$C1)',-1,0],['SUM(A:A)',0,-1],['SUM(1:$5)',-1,0],
    ['S1!XFD1#',0,1],['SUM(B1:XFD$7)',0,1],['SUM(S1!$A:XFD)',0,1],['SUM(Data!3:1048576)',1,0],
    ['S1!$XFD1048576',1,0],['IF(TRUE,1,A1)',-1,0]
  ]) {
    const copy=translate(text);
    assert.throws(()=>copy(row,col),/outside A1 to XFD1048576/,text);
    assert.equal(copy(0,0),text);
  }
  for(const offset of [Infinity,NaN,1.5,'2',undefined]) assert.throws(()=>translate('A1')(0,offset),/destination cell/);
  assert.throws(()=>translate('Z9'+' '.repeat(8187)+'+1')(1,1),/8,192/);
});

test('refuse unsupported source expressions, missing sheets and deleted worksheet remnants',()=>{
  for(const text of [null,undefined,2,'','=A1','A0','XFE1','A1048577','Table1[Height]','[Book1]S1!A1','Unknown!A1',
    'NoSuch(A1)','_xlfn.ANCHORARRAY(A1)','SUM(A1:)','IRR(OFFSET(A1:A3,{0,1},0))'])
    assert.throws(()=>translate(text),Error,String(text));
  for(const text of ["'[Book1.xlsx]Data'!A1","'S1:S3'!A1"]) assert.throws(()=>formulaTranslator(text),/this workbook/);
  for(const text of ['#REF!A1','SUM(#REF!$B3:B4,A1)','SUM(#REF!$5:6)']) assert.throws(()=>translate(text),/deleted worksheet/);
});

test('only the letters and order of the actual coordinates may differ in an unchanged copy',()=>{
  const same=(a,b)=>sameCopiedFormula(a,b,sheets,names);
  assert.ok(same('@aA1:bB2+SUM(b2#)', '@AA1:Bb2+SUM(B2#)'));
  assert.ok(same('@b002:b$003+1','@B2:B$3+1'));
  assert.ok(same('SUM(003:$05,ZZ101:ZZ100)','SUM(3:$5,zz100:zz101)'));
  assert.ok(same('SUM($a5:B$3,AA:$z,5:$2)', 'SUM($A$3:b5,$Z:aa,$2:5)'));
  assert.ok(same("SUM('O''Brien A1'!$b1:C$3)", "SUM('O''Brien A1'!c1:$B$3)"));
  for(const [a,b] of [
    ['@a1:b2','@b1:a3'], ['@a1:$b2','@$a1:b2'], ['A1#','A1%'],
    ['A1_label+a1','a1_label+A1'], ['Data!Rate+a1','Data!rate+A1'],
    ["'O''Brien A1'!a1","'O''Brien a1'!A1"], ['LET(a,b1,a)','LET(A,B1,A)'],
    ['a1&"a1"','A1&"A1"'], ['a1&"x""A1"','A1&"x""a1"'], ['Table1[a1]','Table1[A1]'],
    ['a1+1',' A1+1'], ['a1+1','A1+1 '], ['b002+1','B2 + 1'], ['a002+101','A2+1001'],
  ]) assert.equal(same(a,b),false,a);
});

test('the name lookup is done once for a fill',()=>{
  let count=0;
  const copy=formulaTranslator('Bump(A$1:A1)',sheets,(name,on)=>{ count++; return names(name,on); });
  for(let r=0;r<20000;r++) assert.equal(copy(r,0),'Bump(A$1:A'+(r+1)+')');
  assert.equal(count,1);
});
