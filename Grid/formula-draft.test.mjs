import test from 'node:test';
import assert from 'node:assert/strict';
import {functionSlot, insertFunction, referenceSlot, qualifiedReference, closeFormula} from './formula-draft.mjs';
import {parseNewEntry, formulaSuggestions} from './formula-entry.mjs';

test('only an omitted final parenthesis on a valid complete expression is supplied',()=>{
  const sheets=['Study','Other (sheet)',"O'Brien"];
  for(const input of ['=AVERAGE(D3:D7','=SUM(1,2 ', '=ROUND(AVERAGE(B3:B6),2',
    '=SUM(\'Other (sheet)\'!A1', "=SUM('O''Brien'!B2", '=IF(A1<2,"(""))","("', '=SUM((3+1)',
    '=@AVERAGE(B1:B2','=SUM(B2#','=SEQUENCE(2,3','=SUM((A1)']) {
    assert.throws(()=>parseNewEntry(input,sheets));
    assert.equal(closeFormula(input,sheets),input+')',input);
    assert.doesNotThrow(()=>parseNewEntry(input+')',sheets));
  }
  for(const input of ['=SUM(', '=ROW(', '=AVERAGE(B2:B6)', '=ROUND(AVERAGE(B3:B6', '=ROUND(1',
    '1+SUM(A1',"'=SUM(B2",'=SUM(A1:*', '=SUM(Unknown!A1', '=SUM(1,', '=IF(A1,"x', '=1+)',
    '=IF(A1,"x",', '=DOLLAR(1,', '=SUM()', '=BAD(1', '=AREAS(A1+1',
    '=WEBSERVICE("x"', '=SUM('+'1'.repeat(8192)]) {
    assert.equal(closeFormula(input,sheets),input,input);
  }
});

test('completion at the caret works with nesting and preserves existing arguments',()=>{
  const complete=(text, caret=text.length)=>{
    const slot=functionSlot(text,caret);
    return slot && insertFunction(slot,slot.choices[0]);
  };
  assert.deepEqual(complete('=AVER'),{text:'=AVERAGE(',caret:9});
  assert.deepEqual(complete('=ROUND(aver'),{text:'=ROUND(AVERAGE(',caret:15});
  assert.deepEqual(complete('=ROUND(aver,2)',11),{text:'=ROUND(AVERAGE(,2)',caret:15});
  assert.deepEqual(complete('=ROUND(aver(B2:B8),1)',11),{text:'=ROUND(AVERAGE(B2:B8),1)',caret:15});
  assert.deepEqual(complete('=2+PI'),{text:'=2+PI()',caret:7});
  assert.deepEqual(complete('=@aver'),{text:'=@AVERAGE(',caret:10});
  for(const t of ['=A1','=5e2','="(AVER',"='(AVER",'=SUM("a""(AVER',"='a''(AVER",'(AVER','=A1:SUM'])assert.equal(complete(t),undefined);
  for(const name of formulaSuggestions){
    const text='=IF(A1,'+name;
    const slot=functionSlot(text,text.length);
    assert.equal(slot.choices[0],name);
    assert.equal(insertFunction(slot,name).text,text+(/^(TRUE|FALSE|NA|TODAY|NOW|PI|RAND)$/.test(name)?'()':'('));
  }
});

test('point insertion avoids strings and worksheet names, quotes sheet names, and preserves selection suffixes',()=>{
  const slot=t=>referenceSlot(t,t.length,t.length);
  for (const t of ['=','=SUM(','=SUM(1, ', '=IF(A1<>', '=IF("O\'Brien"=','=A2+','=INDIRECT("a""b")&'])assert.equal(slot(t).prefix,t);
  for (const t of ['=SUM(A1','=1','="x,', "='O''Brien(", '=SUM("abc""+', '=SUM(1)', 'SUM('])assert.equal(slot(t),undefined);
  assert.deepEqual(referenceSlot('=SUM(AB1,C1)',5,8),{prefix:'=SUM(',suffix:',C1)'});
  assert.equal(qualifiedReference('A2:C4'),'A2:C4');
  for(const name of ["O'Brien", 'Year (2)', '2. Quoted', 'αβ', 'AA3']) {
    const text='=SUM('+qualifiedReference('A2:C4',name)+')';
    assert.equal(parseNewEntry(text,[name]).body,text.slice(1));
  }
});
