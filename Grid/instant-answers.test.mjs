import {test} from 'node:test';
import assert from 'node:assert/strict';
import {InstantAnswers} from './instant-answers.mjs';
test('recalculation uses edited values but pauses for new questions and engine validation',()=>{
 const a=new InstantAnswers();
 const p={name:'scrap',kind:'grid'},choice={name:'study_type',kind:'option'};
 a.record(p,{columns:[{values:['12','8']},{values:['3','17']}]});a.record(choice,'casecontrol');
 const previous=a.finish();
 const edited=structuredClone(previous);edited[0].value.columns[0].values[0]='13';edited[1].value='neither';
 a.restart(edited);
 assert.equal(a.next(p).value.columns[0].values[0],'13');
 assert.equal(a.next(choice).value,'neither');
 assert.deepEqual(a.next({name:'doFisher',kind:'boolean'}),{found:false});
 assert.deepEqual(a.next({...p,error:'Invalid table'}),{found:false});
 a.record({...p,error:'Invalid table'},{columns:[{values:['14','8']},{values:['3','17']}]});
 const final=a.finish();assert.equal(final.length,2);assert.equal(final[0].p.error,null);
 assert.equal(previous[0].value.columns[0].values[0],'12');
});
test('declining a nested warning retains the original data answer for correction',()=>{
 const a=new InstantAnswers(),data={name:'data',kind:'grid'};
 const input={layout:'long',range:{firstRow:2,lastRow:6,columns:[0,1]},roles:{identifiers:1},columns:[{values:['2','3','4','5','6']}],groupIdentifiers:[{values:['A','A','A','A','B']}]};
 a.record(data,input);
 a.record({kind:'boolean',prompt:'Warning: unequal length columns'},false);
 assert.deepEqual(a.previous({...data,error:'The groups have different numbers of observations.'}),input);
 assert.equal(a.previous({kind:'boolean'}),false);
 a.restart(a.finish());
 assert.equal(a.previous(data),undefined);
 assert.deepEqual(a.next(data).value,input);
 assert.deepEqual(a.previous({...data,error:'Rejected during replay'}),input);
});
test('padding consent must be requested on each run, including an instant replay of an older answer',()=>{
 const a=new InstantAnswers(), data={kind:'grid',name:'data'}, warning={kind:'boolean',confirmPadding:true};
 a.record(data,{slices:[1,2]});a.record(warning,true);
 const steps=a.finish();assert.equal(steps.length,1);
 a.restart([...steps,{p:warning,value:true}]);
 assert.equal(a.next(data).found,true);assert.equal(a.next(warning).found,false);
});
