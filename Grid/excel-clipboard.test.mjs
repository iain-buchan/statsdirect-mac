import test from 'node:test';
import assert from 'node:assert/strict';
import {ContingencyTable} from './contingency.mjs';
import {EntryTable} from './entry-table.mjs';
import {excelCells,excelValues} from './excel-clipboard.mjs';
import {KINDS} from './store.mjs';
import {WorkbookStore} from './workbook.mjs';
import {worksheetView} from './worksheet-view.mjs';
import {WorksheetClipboard,knownCells,pasteBlock,pastedNote} from './worksheet-clipboard.mjs';

// The answer of the engine for rows of cells, each [value, kind, number format], or undefined for a blank one.
function copied(rows,{hiddenRows=[],hiddenColumns=[],height=rows.length}={}) {
  const width=Math.max(...rows.map(row=>row.length)), formats=[], cells=[];
  for (let c=0;c<width;c++) {
    const column={column:c,rows:[],kinds:[],values:[],formats:[]};
    rows.forEach((row,r)=>{
      if (!row[c]) return;
      const [value,kind=typeof value,format]=row[c];
      if (format && !formats.includes(format)) formats.push(format);
      column.rows.push(r);column.kinds.push(KINDS.indexOf(kind==='string'?'text':kind));column.values.push(value);column.formats.push(formats.indexOf(format));
    });
    if (column.rows.length) cells.push(column);
  }
  return {rows:height,columns:width,hiddenRows,hiddenColumns,formats,cells};
}
function sheet(cells=[],{headerRow=false,rows=30,columns=8}={}) {
  const w=new WorkbookStore();w.load({name:'Study',sheets:[{name:'Data',rows,columns,headerRow,cells}]});return w.sheets[0].store;
}
const at=(store,c,r)=>[store.get(c,r),store.kind(c,r),store.formats.get(c+','+r)?.numberFormat];
const paste=(store,c,r,text,copy,range)=>{const known=knownCells(text,{excel:copy});return {changed:pasteBlock(store,c,r,text,range,known),note:pastedNote(store,c,r,text,known)};};

test('Cells copied in Excel keep all their digits, their dates and their number formats',()=>{
  const cells=copied([[['Dose'],['Seen'],['Rate'],['Start'],['Total'],['Code']],
    [[3.14159,'number','0.00'],['2025-06-05 00:00:00','datetime','d-mmm'],[0.12345,'number','0.0%'],['14:30:00','timespan','h:mm'],[1234567.891,'number','#,##0'],['1-2','text','@']],
    [[1/3],['2024-02-29 18:45:00','datetime','m/d/yy h:mm'],[2.5,'number','0.0%'],['1.02:00:00','timespan','[h]:mm:ss'],[-0.004,'number','0.00;(0.00)'],['0012','text']]]);
  const text='Dose\tSeen\tRate\tStart\tTotal\tCode\r\n3.14\t5-Jun\t12.3%\t14:30\t1,234,568\t1-2\r\n0.333333333\t2/29/24 18:45\t250.0%\t26:00:00\t(0.00)\t0012\r\n';
  const store=sheet(), {changed,note}=paste(store,1,2,text,cells);
  assert.ok(changed);assert.equal(note,'');
  assert.deepEqual([1,2,3,4,5,6].map(c=>at(store,c,3)),[['3.14159','number','0.00'],['2025-06-05 00:00:00','datetime','d-mmm'],['0.12345','number','0.0%'],['14:30:00','timespan','h:mm'],
    ['1234567.891','number','#,##0'],['1-2','text','@']]);
  assert.deepEqual([1,2,3,4,5,6].map(c=>at(store,c,4)),[['0.3333333333333333','number',undefined],['2024-02-29 18:45:00','datetime','m/d/yy h:mm'],['2.5','number','0.0%'],
    ['1.02:00:00','timespan','[h]:mm:ss'],['-0.004','number','0.00;(0.00)'],['0012','text',undefined]]);
  assert.equal(store.get(1,2),'Dose');
  // One step undoes the values and the formats.
  assert.ok(store.undo());assert.deepEqual(at(store,1,3),['','blank',undefined]);assert.equal(store.formats.size,0);
  assert.ok(store.redo());assert.deepEqual(at(store,1,3),['3.14159','number','0.00']);
});
test('A pasted cell takes the number format of Excel, also General, and keeps the other formatting of the worksheet',()=>{
  const store=sheet([{col:0,row:0,text:'5',kind:'number'},{col:0,row:1,text:'old',kind:'text'}]);
  store.formats.set('0,0',{numberFormat:'d-mmm',bold:true});store.formats.set('0,1',{numberFormat:'@'});
  paste(store,0,0,'42\r\n0.7',copied([[[42]],[[0.66,'number','0.0']]]));
  assert.deepEqual(at(store,0,0),['42','number','General']);assert.equal(store.formats.get('0,0').bold,true);assert.deepEqual(at(store,0,1),['0.66','number','0.0']);
  store.undo();assert.deepEqual(at(store,0,1),['old','text','@']);
  // Paste Special: only the values, or the values with their number formats.
  const known={excel:copied([[['2025-06-05 00:00:00','datetime','d-mmm']]])}, special=(mode,row)=>new WorksheetClipboard().paste(store,worksheetView(store).pasteAt(2,row),{mode,text:'5-Jun',changeCount:1,textCells:known});
  assert.equal(special('values',0).message,'Pasted values');assert.deepEqual(at(store,2,0),['2025-06-05 00:00:00','datetime',undefined]);
  assert.match(special('all',1).message,/^Pasted values and number formats from Excel\./);assert.deepEqual(at(store,2,1),['2025-06-05 00:00:00','datetime','d-mmm']);
  assert.throws(()=>special('formats',2),/Copy cells in this workbook first/);
});
test('The names of columns are what Excel shows, and a paste repeats over a selection of whole multiples',()=>{
  const cells=copied([[['2020-01-01 00:00:00','datetime','mmm-yy'],[0.5,'number','0%']],[[1.23456,'number','0.0'],[2]]]), text='Jan-20\t50%\r\n1.2\t2';
  const store=sheet([],{headerRow:true});paste(store,0,0,text,cells);
  assert.deepEqual([store.get(0,0),store.get(1,0),store.get(0,1)],['Jan-20','50%','1.23456']);assert.equal(store.kind(0,0),'text');
  const other=sheet();assert.ok(paste(other,0,0,text,cells,{x:0,y:0,width:2,height:6}).changed);
  assert.deepEqual([0,2,4].map(r=>other.get(0,r)),Array(3).fill('2020-01-01 00:00:00'));assert.deepEqual(at(other,0,5),['1.23456','number','0.0']);
});
test('Hidden rows are not in the text, and cells that it leaves out for no reason count against it',()=>{
  const rows=[1,2,3,4,5,6].map(n=>[['Row '+n],[n+0.123,'number','0.0']]), options={hiddenRows:[[1,2],[5,5]]};
  const filtered=sheet();assert.equal(paste(filtered,0,0,'Row 1\t1.1\nRow 4\t4.1\nRow 5\t5.1',copied(rows,options)).note,'');
  assert.deepEqual([0,1,2].map(r=>filtered.get(1,r)),['1.123','4.123','5.123']);
  const all=sheet();paste(all,0,0,[1,2,3,4,5,6].map(n=>`Row ${n}\t${n}.1`).join('\n'),copied(rows,options));
  assert.deepEqual([0,1,5].map(r=>all.get(1,r)),['1.123','2.123','6.123']);
  const columns=sheet();paste(columns,0,0,'1.1\n2.1',copied(rows.slice(0,2),{hiddenColumns:[[0,0]]}));assert.equal(columns.get(0,1),'2.123');
  // The text of a whole column ends at its last cell.
  const whole=sheet();paste(whole,0,0,'1.1\r\n\r\n3.1\r\n',copied([[[1.12,'number','0.0']],[],[[3.12,'number','0.0']]],{height:1048576}));
  assert.deepEqual([0,1,2].map(r=>whole.get(0,r)),['1.12','','3.12']);
});
test('The text is pasted where Excel\'s cells are not certainly the cells of the text, and the worksheet says so',()=>{
  const cells=copied([[['A'],[1.234,'number','0.0']],[['B'],[2.345,'number','0.0']]]);
  assert.ok(excelCells('A\t1.2\nB\t2.3',cells));
  for (const [text,why] of [['A\t1.2\nB\t2.4','another number'],['A\t1.2\nC\t2.3','another label'],['A\t1.2','a row missing'],['A\t1.2\nB\t2.3\nC\t3','a row too many'],['A\nB','a column missing'],
    ['A\t1.2\nB\t','a number gone'],['A\t1.2\n\t2.3','a label gone'],['A\tB\n1.2\t2.3','turned round']]) assert.equal(excelCells(text,cells),undefined,why);
  assert.equal(excelCells('',cells),undefined);
  const store=sheet(), {changed,note}=paste(store,0,0,'A\t1.2\nC\t2.3',cells);
  assert.ok(changed);assert.deepEqual(at(store,1,0),['1.2','number',undefined]);assert.match(note,/^The full values could not be read from Excel, so numbers have only the digits that Excel shows\.$/);
  // Once the workbook is closed, Excel leaves only what it showed. Labels alone lose nothing.
  const closed=text=>knownCells(text,{excel:null,closed:true}).note;
  assert.equal(closed('A\t1.2'),'Numbers have only the digits that Excel showed. For the full values, keep the workbook open in Excel until you have pasted.');assert.equal(closed('A\tB'),'');
  // Excel did not give its cells at all; labels alone lose nothing; and short labels that were read as dates are named as before.
  assert.match(paste(store,3,0,'7.5',null).note,/^The full values/);assert.equal(paste(store,3,1,'Group',null).note,'');
  assert.match(paste(store,3,2,'1-2',null).note,/^The full values .* shows\. 1-2 became the date .* To keep labels as text/);
});
test('What Excel can show for a cell is accepted in any format, region and language',()=>{
  const fits=(shown,value,kind,format)=>!!excelCells(shown+'\tend',copied([[[value,kind,format],['end']]]));
  for (const cell of [['3',3.14159],['3.1416',3.14159],['1.23E+05',123456,'number','0.00E+00'],['1.23457E+12',1234567890123],['-1',-0.6,'number','0'],['1.234,50',1234.5,'number','#,##0.00'],['3,14',3.14159,'number','0.00'],
    ['1 234,5',1234.5,'number','#,##0.0'],['1.234',1234,'number','#,##0'],["1'234.5",1234.5,'number','#,##0.0'],['.5',0.5,'number','.0'],['5.00',-5,'number','0.00;[Red]0.00'],['(1,234.50)',-1234.5,'number','#,##0.00_);(#,##0.00)'],['£3.10',3.1,'number','[$£-809]#,##0.00'],['1.2',1234,'number','0.0,'],['5 mg',5,'number','0" mg"'],
    ['3 1/7',3.14159,'number','# ?/?'],['#####',123456789],['',0],['',7,'number',';;;'],['25%',0.254,'number','0%'],['WAHR','TRUE','boolean'],['#NV','#N/A','error'],['5. Juni','2025-06-05 00:00:00','datetime','d. mmmm'],
    ['n = 5','5','text','"n = "@'],['say "yes"','say yes'],['"one\ntwo"','one\r\ntwo'],['x',' x ']]) assert.ok(fits(...cell),JSON.stringify(cell));
  for (const cell of [['4',3.14159],['3.15',3.14159,'number','0.00'],['2.4',2.345,'number','0.0'],['1.235',1234,'number','#,##0'],['1.24E+05',123456,'number','0.00E+00'],['26%',0.254,'number','0%'],['Group A',5],['',5],['other','label'],['5','#N/A','error'],['',"label"]])
    assert.ok(!fits(...cell),JSON.stringify(cell));
});
test('The tables of the forms take the full values, with dates and times as the worksheet writes them',()=>{
  const cells=copied([[[1234.5678,'number','#,##0'],['2025-06-05 00:00:00','datetime','d-mmm'],['Yes']],[[0.254,'number','0%'],['1.02:00:00','timespan','[h]:mm'],undefined]]), text='1,235\t5-Jun\tYes\r\n25%\t26:00\t\r\n';
  assert.deepEqual(excelValues(text,cells),[['1234.5678','2025-06-05','Yes'],['0.254','26:00:00','']]);assert.equal(excelValues(text,null),undefined);assert.equal(excelValues('other',cells),undefined);
  const table=new EntryTable({labels:['a','b','c'],rows:4});table.pasteValues(excelValues(text,cells),0,1);
  assert.deepEqual([0,1].map(c=>[1,2].map(r=>table.store.get(c,r))),[['1234.5678','0.254'],['2025-06-05','26:00:00']]);
  const counts=new ContingencyTable();counts.pasteValues(0,0,excelValues('1,204\t37\n1,310\t52',copied([[[1204,'number','#,##0'],[37]],[[1310,'number','#,##0'],[52]]])));
  assert.deepEqual(counts.state.counts.slice(0,2).map(row=>row.slice(0,2)),[['1204','37'],['1310','52']]);
});
test('A copy of many cells is pasted without delay',()=>{
  const n=200_000, rows=Array.from({length:n},(_,r)=>r), column=(c,f)=>({column:c,rows,kinds:rows.map(()=>1),values:rows.map(f),formats:rows.map(()=>0)});
  const values=[r=>r+0.12345,r=>r/7], cells={rows:n,columns:2,hiddenRows:[],hiddenColumns:[],formats:['0.00'],cells:values.map((f,c)=>column(c,f))};
  const text=rows.map(r=>values.map(f=>f(r).toFixed(2)).join('\t')).join('\r\n'), store=sheet([],{rows:n}), start=performance.now();
  assert.equal(paste(store,0,0,text,cells).note,'');const took=performance.now()-start;
  assert.equal(store.get(1,n-1),String((n-1)/7));assert.ok(took<5000,`${took} ms`);console.log(`400,000 cells in ${Math.round(took)} ms`);
});
