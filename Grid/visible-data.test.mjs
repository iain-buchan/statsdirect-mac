import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {analysisMetadata, columnValues, pickedGroupRanges, snapshotColumns, readRevision} from './analysis-source.mjs';
import {worksheetRows, worksheetInput, worksheetInputFrom, worksheetSliceInput, sliceData, screenSelection, sortSource} from './operation-data.mjs';
import {groupedRangeInput} from './grouped-ranges.mjs';
import {planWriteBack} from './write-back.mjs';
import {worksheetRImport} from './worksheet-r.mjs';
import {rDataTables} from './r-data.mjs';
import {measurementColumns, selectedMeasurementColumns, pairedDifferencePlot} from './measurement-columns.mjs';
import {copilotSelection, tutorInfo, tutorData, worksheetAIData} from './tutor-data.mjs';
import {headingCells} from './ai-selection.mjs';
import {hiddenRowNames, hiddenColumnNames, hiddenSubject} from './hidden-names.mjs';
import {rowRangeText} from './analysis-visibility.mjs';
import {propensitySheet, selectedColumns} from './propensity-sheet.mjs';

const hidden = (first, last = first, columns = false) => ({first, last, columns});
const omit = [hidden(2), hidden(1, 1, true), hidden(6, 12)];
const rows = [
  ['Mass','Private heading','Dose','Arm'],
  [10, 99, 3, 'A'],
  [777, 'Private', 999, 'Private'],
  [20, 99, 4, 'B'],
  ['', 99, 5, 'A'],
  [30, 99, 6, 'B'],
  [888, 99, 111, 'Private']
];
function book({data = rows, hiddenSpans = omit, extra = [], ...sheet} = {}) {
  const w = new WorkbookStore();
  const cells = data.flatMap((line,row) => line.map((v,col) => ({col, row, text:String(v), kind:typeof v === 'number' ? 'number' : 'text'})).filter(cell=>cell.text!==''));
  w.load({name:'Synthetic.xlsx', sheets:[{name:'Study', rows:100, columns:data[0].length, headerRow:true, cells:[...cells, ...extra], hiddenSpans, ...sheet}]});
  return w;
}
const read = (w, selection, layout) => {
  const source = analysisMetadata(w, 0, selection), cols = source.selection;
  const {first,last} = worksheetRows(source, cols), pending = worksheetInput(source, cols, first, last, layout);
  return worksheetInputFrom(pending, columnValues(w,0,pending.request));
};
const range = (x,y,width,height) => ({x,y,width,height});
const ref = () => book({data:rows.filter((_,i)=>![2,6].includes(i)).map(r=>[r[0], r[2], r[3]]), hiddenSpans:[]});
const rect = (x,y,width,height) => ({columns:[], rows:[], current:{range:range(x,y,width,height),rangeStack:[]}});
test('a rectangular analysis matches a visible-only workbook, with original column and physical data row numbers',()=>{
  const w=book(), a=read(w,{range:range(0,1,3,5)}), b=read(ref(),{range:range(0,1,2,4)});
  assert.deepEqual(a.columns,b.columns);
  assert.deepEqual(a.range,{firstRow:2,lastRow:6,columns:[0,2],visibleRows:[2,4,5,6]});
  assert.deepEqual(a.worksheet.titles,['Mass','Dose']);
  assert.equal(a.columns[0].values.filter(v=>v==='').length,1);
});
test('visible extents exclude a hidden tail, array results, stale formulas and errors; a visible error still refuses',()=>{
  const w=book({extra:[{col:0,row:2,text:'#REF!',kind:'error'}, {col:0,row:7,text:'',kind:'blank',formula:'A1'}],
    formulaRegions:[{firstColumn:0,lastColumn:0,firstRow:8,lastRow:12}]});
  assert.deepEqual(analysisMetadata(w,0,{columns:[0,1,2]}).columnEnds,[6,0,6,6]);
  assert.deepEqual(read(w,{columns:[0,1,2]}).columns,read(ref(),{columns:[0,1]}).columns);
  w.sheets[0].store.apply([[0,5,'#N/A','error']]);
  assert.throws(()=>read(w,{columns:[0,2]}),/Excel errors/);
});
test('a hidden heading contributes neither its title nor the next observation as a title',()=>{
  const w=book({hiddenSpans:[...omit,hidden(0)]});
  const a=read(w,{columns:[0,2]});
  assert.equal(a.worksheet.hasTitle,false);
  assert.deepEqual(a.columns.map(c=>c.title),['A','C']);
  assert.deepEqual(a.columns[0].values,['10','20','','30']);
  assert.deepEqual(headingCells(w,0,[0,2]),[]);
  assert.throws(()=>selectedColumns(w,0,{columns:{toArray:()=>[0]},rows:[]},{sheet:'Study',book:w.name}),/hidden/i);
});
test('a hidden column is unavailable to an explicit read and blank in the relocation band',()=>{
  const w=book(), query={columns:[0,1,2], first:2,last:6};
  assert.throws(()=>columnValues(w,0,query),/hidden|visible/);
  const relocated=columnValues(w,0,{...query,blankBeyond:true});
  assert.deepEqual(relocated.columns[1].values,Array(4).fill(''));
  assert.deepEqual(relocated.visibleRows,[2,4,5,6]);
  assert.throws(()=>columnValues(w,0,{columns:[0],first:3,last:3}),/visible/);
  const source=analysisMetadata(w,0,{columns:[1]});
  assert.throws(()=>worksheetInput(source,[1],2,5),/hidden|visible/);
});
test('matched inputs count visible rows and keep an explicitly chosen range of the right length',()=>{
  const source=analysisMetadata(book(),0,{columns:[0]});
  assert.deepEqual(worksheetRows(source,[0],4),{first:2,last:6});
  assert.deepEqual(worksheetRows(source,[0],3,{first:2,last:5}),{first:2,last:5,matched:true});
  assert.deepEqual(worksheetRows({...source,range:{first:2,last:5}},[0],3,{first:4,last:6}),{first:2,last:5});
});
test('an instant screen accepts the exact visible cells and counts only those rows',()=>{
  const w=book(), source=analysisMetadata(w,0,{range:range(0,1,3,3)});
  assert.deepEqual(screenSelection(source,{screen:true,rows:2,fixedRows:true,minColumns:2,maxColumns:2}),[['10','3'],['20','4']]);
  assert.throws(()=>screenSelection(source,{screen:true,rows:3,fixedRows:true,minColumns:2,maxColumns:2}),/not been copied/);
  assert.ok(!JSON.stringify(source).includes('Private'));
});
test('group identifiers, headings, and slices use the visible rows of their own ranges',()=>{
  const w=book(), revision=readRevision(w,w.sheets[0]);
  const source=analysisMetadata(w,0,{columns:[],areas:[range(0,0,2,6),range(2,0,1,6)],revision});
  assert.deepEqual(source.slices.map(s=>sliceData(s,'sheet')), [{firstRow:2,count:4},{firstRow:2,count:4}]);
  const slices=source.slices.map(s=>({...s,heading:'sheet'}));
  const pending=worksheetSliceInput(source,slices,{supportsSlices:true,minColumns:2,maxColumns:2});
  const wide=worksheetInputFrom(pending,columnValues(w,0,pending.request));
  assert.deepEqual(wide.slices.map(s=>s.visibleRows),[[2,4,5,6],[2,4,5,6]]);
  const get=(x,role)=>({...pickedGroupRanges(w,0,{columns:[],range:range(x,0,1,6),revision})[0],role});
  const p=groupedRangeInput(source,[get(0,'data'),get(3,'id')],{groupIdentifiers:'single'});
  const answer=worksheetInputFrom(p,columnValues(w,0,p.request));
  assert.deepEqual(answer.columns[0].values,['10','20','','30']);
  assert.deepEqual(answer.groupIdentifiers[0].values,['A','B','A','B']);
  assert.deepEqual(answer.slices.map(s=>s.visibleRows),[[2,4,5,6],[2,4,5,6]]);
  assert.deepEqual(sortSource(source).selection,[0,2]);
});
test('two nearby hidden text cells cannot be offered as headings',()=>{
  const w=book({data:[['Value'],['Private'],['Private'],[3],[4]],hiddenSpans:[hidden(1,2)]});
  const [slice]=pickedGroupRanges(w,0,{columns:[],range:range(0,3,1,2),revision:readRevision(w,w.sheets[0])});
  assert.ok(!JSON.stringify(slice).includes('Private'));
});
test('the local measurement card counts, checks and plots only visible measurements',()=>{
  const w=book({extra:[{col:0,row:2,text:'#REF!',kind:'error'}]}), selection=rect(0,1,3,6);
  assert.equal(selectedMeasurementColumns(w,0,selection).count,2);
  const picked={...rect(2,1,1,6)};
  picked.current.rangeStack=[range(0,1,1,6)];
  const result=measurementColumns(w,0,picked,'paired');
  assert.deepEqual([result.pairs,Array.from(result.differences ?? [])],[3,[7,16,24]]);
  assert.deepEqual(pairedDifferencePlot(w,0,picked).plot.values,[7,16,24]);
  assert.deepEqual(measurementColumns(w,0,picked,'independent').samples.map(s=>s.count),[3,4]);
  assert.match(measurementColumns(w,0,rect(0,1,2,2),'paired').error,/two visible/);
});
test('the Learning and AI tools leave hidden cells out and name them, and refuse a read of hidden cells alone',()=>{
  const w=book(), left=' hidden in the worksheet and left out, as in StatsDirect\'s analyses.';
  const all=tutorData(w,0,{},{columns:[0,1,2],firstRow:2,lastRow:12});
  assert.deepEqual(all.columns.map(c=>[c.index,c.title,c.values]),[[0,'Mass',['10','20',null,'30']],[2,'Dose',['3','4','5','6']]]);
  assert.deepEqual([all.firstRow,all.lastRow,all.rowCount,all.worksheetRows],[2,6,4,'2, 4-6']);
  assert.equal(all.hiddenLeftOut,'Rows 3 and 7 and column B are'+left);
  assert.equal(all.blankRowsOmitted,'Rows 7 to 12 are blank or hidden in every requested column and were left out.');
  assert.equal(all.range,'A, C · rows 2–6 (without hidden row 3)');
  // Rows that show only have no note of hidden ones, and a hidden first row still has its number.
  const shown=tutorData(w,0,{},{columns:[0],firstRow:4,lastRow:6});
  assert.deepEqual([shown.columns[0].values,'hiddenLeftOut' in shown,'worksheetRows' in shown],[['20',null,'30'],false,false]);
  assert.deepEqual([tutorData(w,0,{},{columns:[0],firstRow:3,lastRow:4})].map(d=>[d.firstRow,d.worksheetRows,d.columns[0].values]),[[3,'4',['20']]]);
  const report={sheet:'Study',columns:[1],first:2,last:2};
  for(const [args,message] of [[{columns:[1],firstRow:2,lastRow:2},'Column B is hidden, and hidden columns are not read.'],
      [{columns:[0],firstRow:3,lastRow:3},'Row 3 is hidden, and hidden rows are not read.']]){
    assert.throws(()=>tutorData(w,0,{},args),{message:message+' Ask the user to show the data if they are needed.'});
    assert.throws(()=>worksheetAIData(w,0,{},args,{report}),/hidden/);
  }
  assert.deepEqual(copilotSelection(w,0,{range:range(0,1,3,5)}),{blocked:'hidden'});
  // An error or a missing formula result in a hidden cell is not part of the read.
  const faults=book({extra:[{col:0,row:2,text:'#REF!',kind:'error'},{col:0,row:7,text:'',kind:'blank',formula:'A1'}]});
  const read=tutorData(faults,0,{},{columns:[0]});
  assert.deepEqual([read.hasErrors,read.hasStaleFormulas,read.columns[0].values],[false,false,['10','20',null,'30']]);
});
// Windows' own example (tests/Learning/HiddenCellChecks.cs).
test('the rows that a filter shows count towards the limit of a read, not those between them',()=>{
  const cells=[{col:0,row:0,text:'Many',kind:'text'}], spans=[];
  for(let r=1;r<=9000;r++){cells.push({col:0,row:r,text:String(r%30),kind:'number'});
    if(r%30!==7){if(spans.length&&spans.at(-1).last===r-1)spans.at(-1).last=r;else spans.push(hidden(r));}}
  const w=new WorkbookStore();w.load({name:'Many.xlsx',sheets:[{name:'Many',rows:10000,columns:3,headerRow:true,cells,hiddenSpans:spans}]});
  const data=worksheetAIData(w,0,{},{columns:[0],firstRow:2,lastRow:9001});
  assert.deepEqual([data.rowCount,data.firstRow,data.lastRow,data.columns[0].values.every(v=>v==='7')],[300,2,8978,true]);
  assert.deepEqual(data.rowCoverage,{firstDataRow:8,lastDataRow:8978,hasEarlierRows:false,hasLaterRows:false});
  assert.match(data.worksheetRows,/^8, 38, 68, .*, and more: read fewer rows to have their numbers$/);
  assert.match(data.hiddenLeftOut,/^Rows 2 to 7, 9 to 37, 39 to 67, 69 to 97, 99 to 127 and 8,[0-9]{3} more are hidden in the worksheet/);
  assert.throws(()=>worksheetAIData(book({rows:9002,hiddenSpans:[],extra:[{col:0,row:9001,text:'1',kind:'number'}]}),0,{},{columns:[0],firstRow:2}),/not been sampled/);
});
test('a read that the user chose keeps that mark when hidden cells are left out of it',()=>{
  const w=book(), chosen={range:range(0,1,3,5)};
  const data=worksheetAIData(w,0,chosen,{});
  assert.deepEqual([data.columns.map(c=>c.index),data.selectedRows],[[0,2],true]);
  const under=book({hiddenSpans:[hidden(0)]});
  assert.equal(worksheetAIData(under,0,{range:range(0,1,2,5)},{}).selectedRows,true);
  assert.equal(worksheetAIData(under,0,{range:range(0,1,2,5)},{lastRow:4}).selectedRows,false);
});
test('AI metadata, coverage and heading receipts reveal no hidden headings, and name what a read leaves out',()=>{
  const w=book();
  const info=tutorInfo(w,0,{columns:[0,1,2]}).sheets[0];
  assert.deepEqual(info.columns.map(c=>c.index),[0,2,3]);
  assert.deepEqual(info.selection,[0,2]);
  assert.equal(info.lastDataRow,6);
  assert.equal(info.hidden,"Rows 3 and 7 and column B are hidden. Reads leave out hidden rows and columns, as StatsDirect's analyses do.");
  assert.ok(!('hidden' in tutorInfo(ref(),0).sheets[0]));
  assert.deepEqual(headingCells(w,0,[0,1,2]),[0,2]);
  const data=worksheetAIData(w,0,{},{columns:[0],firstRow:4,lastRow:6});
  assert.deepEqual(data.rowCoverage,{firstDataRow:2,lastDataRow:6,hasEarlierRows:true,hasLaterRows:false});
  const hiddenHeader=book({hiddenSpans:[hidden(0)]}), under=tutorData(hiddenHeader,0,{},{columns:[0,2],firstRow:1,lastRow:3});
  assert.ok(!/Mass|Dose|Private heading/.test(JSON.stringify([tutorInfo(hiddenHeader,0),under])));
  assert.deepEqual([under.columns.map(c=>c.title),under.headerRow,under.firstRow,under.hiddenLeftOut.slice(0,16),'headingsOmitted' in under],
    [['Column A','Column C'],false,2,'Row 1 is hidden ',false]);
  assert.match(under.columnTitles,/not supplied because row 1 is hidden/);
  // A heading that may name a person withholds its column when its row is hidden too.
  hiddenHeader.sheets[0].store.apply([[0,0,'Patient ID']]);
  assert.equal(tutorInfo(hiddenHeader,0).sheets[0].columns[0].withheld,true);
  assert.throws(()=>tutorData(hiddenHeader,0,{},{columns:[0],firstRow:2,lastRow:3}),/cannot be shared/);
});
test('hidden rows and columns are named as on Windows',()=>{
  assert.equal(hiddenRowNames([[3,3]]),'row 4');
  assert.equal(hiddenRowNames([[3,7],[11,11]]),'rows 4 to 8 and 12');
  assert.equal(hiddenRowNames([[3,4]]),'rows 4 and 5');
  assert.equal(hiddenRowNames([[1,1],[3,3],[5,5],[7,7],[9,9],[11,1050]]),'rows 2, 4, 6, 8, 10 and 1,040 more');
  assert.equal(hiddenColumnNames([[2,5],[7,7]]),'columns C to F and H');
  assert.deepEqual([hiddenSubject([],[]),hiddenSubject([[13,13]],[]),hiddenSubject([[1,8]],[[2,2]])],['','Row 14 is','Rows 2 to 9 and column C are']);
});
test('R preview, aligned data frame and list retain only visible cells, name the cells chosen and say what is left out',()=>{
  const w=book({extra:[{col:0,row:7,text:'',kind:'blank',formula:'A1'}]}), selection={range:range(0,0,3,6)};
  const preview=worksheetRImport(w,0,selection);
  assert.deepEqual(preview.selected,{range:'A1:C6',rowCount:5,columnCount:2,suggestHeadings:true,hiddenRows:1,hiddenColumns:1});
  for(const list of [false,true]){
    const data=worksheetRImport(w,0,selection,'selected',{headings:true,list});
    assert.deepEqual(data.names,['Mass','Dose']);
    assert.deepEqual(data.columns.map(c=>c.values),[list?['10','20','30']:['10','20',null,'30'],['3','4','5','6']]);
    assert.deepEqual([data.rangeAll,data.hiddenLeftOut],['A1:C6',"Row 3 and column B are hidden in the worksheet and left out, as in StatsDirect's analyses."]);
    const whole=worksheetRImport(w,0,{},'entire',{headings:true,list});
    assert.deepEqual(whole.columns,worksheetRImport(ref(),0,{},'entire',{headings:true,list}).columns);
    const selected=worksheetRImport(w,0,{rows:[0,1,2,3,4,5,6]},'selected',{headings:true,list});
    assert.deepEqual(selected.columns,whole.columns);
  }
});
test('R data export omits hidden columns, hidden rows and their formula errors without changing the source',()=>{
  const w=book({extra:[{col:0,row:7,text:'',kind:'blank',formula:'A1'}]});
  const data=rDataTables(w,0), other=rDataTables(ref(),0);
  assert.deepEqual(data,other);
  assert.equal(w.sheets[0].store.get(0,6),'888');
});
test('a derived sheet preserves the physical rows without copying hidden cells or hidden errors',()=>{
  const w=book({extra:[{col:0,row:7,text:'',kind:'blank',formula:'A1'}]});
  const cols=snapshotColumns(w,0,{columns:[0,1,2],revision:readRevision(w,w.sheets[0])});
  assert.deepEqual(cols.map(c=>[c.col,Array.from(c.rows)]),[[0,[0,1,3,5]],[2,[0,1,3,4,5]]]);
});
const frame={columns:1,rows:5,lengths:[4],cells:['Output','1','2','3','4'].map((text,row)=>({col:0,row,text}))};
const target={columns:[0],firstRow:2,lastRow:6,visibleRows:[2,4,5,6]};
test('write-back skips hidden rows, preserves hidden cells on Replace, and restores all with Undo and Redo',()=>{
  for(const placement of ['AfterSelection','ReplaceSelection']){
    const w=book(), s=w.sheets[0].store, plan=planWriteBack(s,[frame],placement,target,{backed:true});
    s.apply(plan.edits,plan.rows,plan.cols,plan.inserts);
    const c=placement==='ReplaceSelection'?0:1;
    assert.deepEqual([0,1,3,4,5].map(r=>s.get(c,r)),['Output','1','2','3','4']);
    assert.equal(s.get(c,2),c===0?'777':'');
    assert.equal(s.get(c,6),c===0?'888':'');
    assert.equal(s.get(c===0?1:2,0),'Private heading');
    assert.ok(s.undo());
    assert.equal(s.get(0,3),'20');
    assert.equal(s.get(1,0),'Private heading');
    assert.ok(s.redo());
    assert.equal(s.get(c,3),'2');
  }
});
test('a changed visible row map or a hidden destination cannot silently redirect an output',()=>{
  const s=book().sheets[0].store;
  for (const visibleRows of [[2,3,4,6],[2,4,4,6],[],[2,4,5,7]])
    assert.throws(()=>planWriteBack(s,[frame],'ReplaceSelection',{...target,visibleRows}),/changed|visible/);
  assert.throws(()=>planWriteBack(s,[frame],'ReplaceSelection',{...target,columns:[1]}),/hidden|visible/);
});
test('a hidden error in the last possible row does not prevent a visible copy with added headings',()=>{
  const w=book({rows:1048576, columns:16, headerRow:false, data:[[1],[2],[3]],
    hiddenSpans:[hidden(1048575)], extra:[{col:15,row:1048575,text:'#REF!',kind:'error'}]});
  const source=analysisMetadata(w,0,{columns:[0]});
  assert.deepEqual([source.rows, source.width],[3,1]);
  assert.deepEqual(snapshotColumns(w,0,{columns:[0],rowOffset:1,header:true})[0].rows,[0,1,2,3]);
  assert.deepEqual(worksheetRImport(w,0,{}).entire,{range:'A1:P1048576',rowCount:3,columnCount:1,suggestHeadings:false,hiddenRows:1});
});
// Windows' own example (tests/WorksheetRExamples, CheckHiddenCells).
test('data for R leave out hidden rows and columns whichever way the cells are chosen, as on Windows',()=>{
  const at=(col,row,text,kind='text')=>({col,row,text:String(text),kind}), cells=['id','when','SECRET','score','note'].map((t,c)=>at(c,0,t));
  for(let r=1;r<=5;r++)cells.push(at(0,r,r,'number'),at(1,r,`2026-01-0${r+4}`,'datetime'),at(2,r,'SECRET '+r),at(3,r,r===3?999:r*10,'number'),at(4,r,r===3?'outlier':'abcde'[r-1]));
  const make=(hiddenSpans,extra=[])=>{const w=new WorkbookStore();w.load({name:'Trial.xlsx',sheets:[{name:'Trial',rows:100,columns:12,headerRow:true,cells:[...cells,...extra],hiddenSpans}]});return w;};
  const spans=[{first:3,last:3},{columns:true,first:2,last:2}], w=make(spans);
  const told=(w,selection,scope='selected')=>{const p=worksheetRImport(w,0,selection)[scope];return p&&`${p.range} ${p.rowCount}x${p.columnCount} without ${p.hiddenRows??0}, ${p.hiddenColumns??0}${p.suggestHeadings?', headings':''}`;};
  const block=(x,y,width,height)=>({range:range(x,y,width,height)}), whole=(first,last)=>Array.from({length:last-first+1},(_,i)=>first+i);
  const all='A1:E6 5x4 without 1, 1, headings';
  for(const [selection,scope] of [[block(0,0,5,6),'selected'],[{},'entire'],[{columns:whole(0,4)},'selected'],[{rows:whole(0,5)},'selected'],[{all:true,columns:[0]},'selected']]){
    assert.equal(told(w,selection,scope),all);
    for(const list of [false,true]){
      const data=worksheetRImport(w,0,selection,scope,{headings:true,list});
      assert.deepEqual([data.rangeAll,data.names,data.columns.map(c=>c.values)],['A1:E6',['id','when','score','note'],[['1','2','4','5'],['20458','20459','20461','20462'],['10','20','40','50'],['a','b','d','e']]]);
      assert.equal(data.hiddenLeftOut,"Row 4 and column C are hidden in the worksheet and left out, as in StatsDirect's analyses.");
      assert.doesNotMatch(JSON.stringify(data),/SECRET|999|outlier/);
    }
  }
  assert.equal(told(w,block(0,0,5,8)),'A1:E8 7x4 without 1, 1, headings');   // the blank rows that were selected stay
  assert.equal(told(w,{columns:[2,3]}),'C1:D6 5x1 without 1, 1, headings');
  assert.equal(told(w,{rows:[2,3,4]}),'A3:E5 2x4 without 1, 1');
  for(const selection of [block(2,0,1,6),{columns:[2]},{rows:[3]}])
    assert.deepEqual([worksheetRImport(w,0,selection).selected,worksheetRImport(w,0,selection).selectedReason],[null,'hidden']);
  assert.equal(worksheetRImport(w,0,block(7,0,1,6)).selectedReason,'empty');
  // Blank rows and columns that only a hidden cell brings into the bounds are not sent, and a hidden first row gives no headings.
  const further=make([...spans,{first:19,last:19}],[at(7,19,1,'number')]);
  assert.equal(told(further,{},'entire'),'A1:H20 5x4 without 2, 1, headings');
  assert.equal(told(further,{columns:whole(0,7)}),'A1:H20 5x7 without 2, 1, headings');
  assert.equal(told(make([...spans,{first:0,last:0}]),block(0,0,5,6)),'A1:E6 4x4 without 2, 1');
  const every=make([{first:0,last:5}]);
  assert.deepEqual([worksheetRImport(every,0,{all:true,columns:[0]}).entire,worksheetRImport(every,0,{all:true,columns:[0]}).selectedReason],[null,'hidden']);
});
test('compact reads require their exact visible rows even when a different map has the same length',()=>{
  const w=book(), source=analysisMetadata(w,0,{columns:[0,2]});
  const pending=worksheetInput(source,source.selection,2,6);
  const data=columnValues(w,0,pending.request);
  for(const visibleRows of [undefined, [2,3,4,6], [2,4,5,5], [], [1,4,5,6]])
    assert.throws(()=>worksheetInputFrom(pending,{...data,visibleRows}),/visible/);
  w.sheets[0].store.change(()=>{w.sheets[0].hiddenSpans=[];},()=>{w.sheets[0].hiddenSpans=omit;});
  assert.throws(()=>columnValues(w,0,pending.request),/changed/);
});
test('the propensity guide refuses a filtered cohort and skips hidden columns after output insertion and undo',()=>{
  const filtered=book(), input={sheet:'Study',book:filtered.name};
  assert.throws(()=>propensitySheet(filtered,input),/Row 3 is hidden/);
  const w=book({hiddenSpans:[hidden(1,1,true)]}), s=w.sheets[0].store;
  const read=()=>JSON.parse(propensitySheet(w,input).text).columns.map(c=>c.letter+' '+c.name);
  assert.deepEqual(read(),['A Mass','C Dose','D Arm']);
  const plan=planWriteBack(s,[frame],'AfterSelection',{columns:[0],firstRow:2,lastRow:5},{backed:true});
  s.apply(plan.edits,plan.rows,plan.cols,plan.inserts);
  assert.deepEqual(read(),['A Mass','B Output','D Dose','E Arm']);
  assert.ok(!JSON.stringify(tutorInfo(w,0)).includes('Private'));
  assert.throws(()=>tutorData(w,0,{}, {columns:[2],firstRow:4,lastRow:6}),/hidden/);
  assert.ok(s.undo());
  assert.deepEqual(read(),['A Mass','C Dose','D Arm']);
  assert.ok(s.redo());
  assert.deepEqual(read(),['A Mass','B Output','D Dose','E Arm']);
});
test('a one-range write covering only hidden rows or missing the physical map cannot fall back to the top',()=>{
  const s=book().sheets[0].store;
  for(const range of [{columns:[0],firstRow:3,lastRow:3},{columns:[0],firstRow:2,lastRow:6}])
    assert.throws(()=>planWriteBack(s,[frame],'AfterSelection',range),/visible|hidden/);
  assert.equal(s.get(0,2),'777');
});
test('a form says how many hidden rows its range leaves out',()=>{
  assert.equal(rowRangeText({},2,31),'2–31');
  assert.equal(rowRangeText({hiddenSpans:[{first:4,last:4}]},2,31),'2–31, without 1 hidden row');
  assert.equal(rowRangeText({hiddenSpans:[{first:0,last:2},{first:2,last:5,columns:true},{first:10,last:1100}]},2,1500),'2–1500, without 1,093 hidden rows');
  assert.equal(rowRangeText({hiddenSpans:[{first:40,last:60}]},2,31),'2–31');
});
test('a drag across two visible columns around hidden identifiers works locally without relaxing provider rules',()=>{
  const w=book(), s=w.sheets[0].store, picked=rect(0,1,3,5);
  const get=s.get.bind(s);
  s.get=(c,r)=>{assert.notEqual(c,1,'hidden identifier');assert.notEqual(r,2,'hidden observation');return get(c,r);};
  assert.equal(selectedMeasurementColumns(w,0,picked).count,2);
  const paired=measurementColumns(w,0,picked,'paired');
  assert.deepEqual([paired.left,paired.right,paired.pairs],[0,2,3]);
  assert.deepEqual(pairedDifferencePlot(w,0,picked).plot.values,[7,16,24]);
  assert.deepEqual(measurementColumns(w,0,picked,'independent').samples.map(sample=>sample.count),[3,4]);
  assert.deepEqual(copilotSelection(w,0,{range:picked.current.range}),{blocked:'hidden'});
  // A third visible column, or an endpoint which itself is hidden, is still not a two-column selection.
  for (const width of [2,4]) assert.match(measurementColumns(w,0,rect(0,1,width,5),'paired').error,/two visible/);
});
