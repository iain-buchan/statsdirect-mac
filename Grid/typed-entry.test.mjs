import test from 'node:test';
import assert from 'node:assert/strict';
import {dateEntry, readEntry, percentTyped, readingNote} from './typed-entry.mjs';
import {displayText, numberFormat, resultText} from './number-format.mjs';
import {dateSerial, durationDays} from './serial.mjs';
import {WorkbookStore} from './workbook.mjs';
import {canSaveTabularDocument} from './graphical-book.mjs';
import {EntryTable} from './entry-table.mjs';

const uk={order:'dmy',separator:'/',decimalComma:false,currency:'£'}, us={order:'mdy',separator:'/',decimalComma:false,currency:'$'},
  german={order:'dmy',separator:'.',decimalComma:true,currency:'€',months:['januar','februar','märz','april','mai','juni','juli','august','september','oktober','november','dezember']};
const today=new Date(2026,11,25);
const pounds='"£"#,##0_);[Red]\\("£"#,##0\\)', pence='"£"#,##0.00_);[Red]\\("£"#,##0.00\\)';
// What an entry typed in an empty cell becomes: its number as Excel stores it, its number format and what the cell shows. A date or a
// time is compared by its serial number. A string instead of a number is text, true or false a logical value.
function check(region, list, cell) {
  for (const [entry, value, format, shown] of list) {
    const read=readEntry(entry,cell,{region,today}), label=JSON.stringify(entry);
    if (typeof value==='string') { assert.equal(read?.kind ?? 'text','text',label); assert.equal(read?.text ?? entry,value,label); continue; }
    if (typeof value==='boolean') { assert.deepEqual(read,{text:String(value).toUpperCase(),kind:'boolean'},label); continue; }
    if (!read) { assert.equal(Number(entry),value,label); assert.equal(format,undefined,label); continue; }
    const number=read.kind==='datetime' ? dateSerial(read.text) : read.kind==='timespan' ? durationDays(read.text) : Number(read.text);
    assert.ok(Math.abs(number-value)<1e-9,label+' is '+number); assert.equal(read.format,format,label);
    if (read.number!==undefined) assert.equal(read.number,value,label);
    if (shown!==undefined) assert.equal(displayText(read.text,read.kind,read.format ?? cell),shown,label);
  }
}
// Typed by hand in Microsoft Excel for Mac 16.118 in the UK, and in StatsDirect for Windows 5.4.23. The Mac's own rules are in the next test.
test('What is typed in an empty cell in the UK is the value that Excel stores, with its number format',()=>check(uk,[
  ['6%',0.06,'0%','6%'],['6 %',0.06,'0%','6%'],['6.5%',0.065,'0.00%','6.50%'],['6.55%',0.0655,'0.00%','6.55%'],['6.555%',0.06555,'0.00%','6.56%'],
  ['-6%',-0.06,'0%','-6%'],['(6%)',-0.06,'0%','-6%'],['%6',0.06,'0%','6%'],['1,234%',12.34,'0%','1234%'],
  ['£5',5,pounds,'£5'],['£5.5',5.5,pence,'£5.50'],['£5.50',5.5,pence,'£5.50'],['£1,234',1234,pounds,'£1,234'],['£1,234.50',1234.5,pence,'£1,234.50'],
  ['-£5',-5,pounds,'(£5)'],['£-5',-5,pounds,'(£5)'],['(£5)',-5,pounds,'(£5)'],['$5','$5'],['$5.50','$5.50'],
  ['(5)',-5,undefined,'-5'],['(5.5)',-5.5,undefined,'-5.5'],['(1,234)',-1234,'#,##0','-1,234'],['5-','5-'],['+5',5],
  ['1,234',1234,'#,##0','1,234'],['1,234.5',1234.5,'#,##0.00','1,234.50'],['1,234.56',1234.56,'#,##0.00','1,234.56'],['1,234,567',1234567,'#,##0','1,234,567'],
  ['12,34','12,34'],['1234.50',1234.5],['.5',0.5],['5.',5],['1 234','1 234'],['1e3',1000,'0.00E+00','1.00E+03'],['1E3',1000,'0.00E+00','1.00E+03'],
  ['1.5e-3',0.0015,'0.00E+00','1.50E-03'],['2E5',200000,'0.00E+00','2.00E+05'],['1e400','1e400'],['20200605',20200605],
  ['0 1/2',0.5,'# ?/?','1/2'],['1 1/2',1.5,'# ?/?','1 1/2'],['1 3/4',1.75,'# ?/?','1 3/4'],['2 13/25',2.52,'# ??/??','2 13/25'],['10/100','10/100'],['13/25','13/25'],
  ['5/6/2020',43987,'mm-dd-yy','2020-06-05'],['5/6/20',43987,'mm-dd-yy'],['05/06/2020',43987,'mm-dd-yy'],['5-6-2020',43987,'mm-dd-yy'],['5.6.2020','5.6.2020'],
  ['31/12/2020',44196,'mm-dd-yy'],['12/31/2020','12/31/2020'],['2020-06-05',43987,'mm-dd-yy','2020-06-05'],['2020/06/05',43987,'mm-dd-yy'],['2020-6-5',43987,'mm-dd-yy'],
  ['5 June 2020',43987,'d-mmm-yy','2020-06-05'],['5 Jun 2020',43987,'d-mmm-yy'],['5-Jun-20',43987,'d-mmm-yy'],['5 Jun',46178,'d-mmm'],['Jun 5',38504,'mmm-yy','2005-06-01'],
  ['June 2020',43983,'mmm-yy'],['Jun-20',43983,'mmm-yy','2020-06-01'],['1/2',46054,'d-mmm'],['5/6',46178,'d-mmm','2026-06-05'],['1-2',46054,'d-mmm','2026-02-01'],['2-1',46024,'d-mmm'],
  ['29/2/2021','29/2/2021'],['1/1/1899','1/1/1899'],['1/1/1900',1,'mm-dd-yy','1900-01-01'],['1/1/29',47119,'mm-dd-yy'],['1/1/50',18264,'mm-dd-yy'],
  ['10:30',0.4375,'h:mm','10:30:00'],['10:30:15',0.43767361111111114,'h:mm:ss','10:30:15'],['10:30:15.5',0.43767939814814816,'mm:ss.0','10:30:15.5'],
  ['10:30 am',0.4375,'h:mm AM/PM'],['10:30 PM',0.9375,'h:mm AM/PM','22:30:00'],['10 pm',0.91666666666666663,'h:mm AM/PM','22:00:00'],['24:00',1,'[h]:mm:ss','24:00:00'],
  ['25:30',1.0625,'[h]:mm:ss','25:30:00'],['1:2',0.043055555555555555,'h:mm','01:02:00'],['00:05',0.003472222222222222,'h:mm','00:05:00'],
  ['5/6/2020 10:30',43987.4375,'m/d/yy h:mm','2020-06-05 10:30:00'],['2020-06-05 10:30:00',43987.4375,'m/d/yy h:mm'],['2020-06-05T10:30','2020-06-05T10:30'],
  ['TRUE',true],['true',true],['FALSE',false],['T','T'],['3-4 years','3-4 years'],["'5",'5'],
]));
// The entries of tests/WorksheetOutput/YearlessDateChecks.cs, whose expected values for the UK are those of Excel. Only 5.6 differs, which is
// a number on the Mac also where dates are written with points.
test('A day and a month without a year are read as the region writes them, as on Windows 5.4.24',()=>{
  const day=(year,month,date,time=0)=>Date.UTC(year,month-1,date)/864e5+25569+time;
  check(uk,[
    ['5/6',day(2026,6,5),'d-mmm'],['05/06',day(2026,6,5),'d-mmm'],['5-6',day(2026,6,5),'d-mmm'],['5 / 6',day(2026,6,5),'d-mmm'],['5/6/',day(2026,6,5),'d-mmm'],['13/5',day(2026,5,13),'d-mmm'],
    ['31-12',day(2026,12,31),'d-mmm'],['12/12',day(2026,12,12),'d-mmm'],['29/2','29/2'],['5/6 10:30',day(2026,6,5,0.4375),'m/d/yy h:mm'],['10:30 5/6',day(2026,6,5,0.4375),'m/d/yy h:mm'],
    ['9:05 PM 13/5',day(2026,5,13,21.0833333333/24),'m/d/yy h:mm'],['13/5 9:05 PM',day(2026,5,13,21.0833333333/24),'m/d/yy h:mm'],['10:30 5/6/2020',43987.4375,'m/d/yy h:mm'],
    // No such day: a month and a year.
    ['5/13',day(2013,5,1),'mmm-yy','2013-05-01'],['5-29',day(2029,5,1),'mmm-yy'],['5/30',day(1930,5,1),'mmm-yy'],['2/29',day(2029,2,1),'mmm-yy'],['5/13 10:30',day(2013,5,1,0.4375),'m/d/yy h:mm'],
    ['5/2020',day(2020,5,1),'mmm-yy'],['12-1999',day(1999,12,1),'mmm-yy'],
    ...['31/2','13/13','32/1','0/5','5/0','5/00','-5/6','10:30 5/6 11:30','10:30 5','25:00 5/6','12-3456','13/2020','5/6-','5.6.','5//6'].map(text=>[text,text]),['5.6',5.6],['1 1/2',1.5,'# ?/?'],["'5/6",'5/6'],
  ]);
  // The format of the cell decides what an entry is: text, a fraction, or a date in the cell's own format.
  check(uk,[['5/6','5/6'],['13/5','13/5']],'@');check(uk,[['5/6',5/6],['13/5',2.6]],'0.00');check(uk,[['5/6',5/6]],'# ?/?');check(uk,[['5/6',5/600]],'0%');
  check(uk,[['5/6',day(2026,6,5)],['5/13',day(2013,5,1)]],'dd/mm/yyyy');check(uk,[['13/5',day(2026,5,13)]],'yyyy-mm-dd');check(uk,[['5/6',day(2026,6,5),'d-mmm']],'h:mm');
  check(german,[['5.6.',day(2026,6,5),'d-mmm'],['5. 6.',day(2026,6,5),'d-mmm'],['13.5.',day(2026,5,13),'d-mmm'],['5.13.',day(2013,5,1),'mmm-yy'],['5.6. 10:30',day(2026,6,5,0.4375),'m/d/yy h:mm'],['5/6',day(2026,6,5),'d-mmm'],['5.6',5.6],['5.2020',5.202]]);
  check(us,[['5/6',day(2026,5,6),'d-mmm'],['13/5','13/5'],['5/13',day(2026,5,13),'d-mmm'],['5/6 10:30',day(2026,5,6,0.4375),'m/d/yy h:mm'],['5/2020',day(2020,5,1),'mmm-yy'],['5/32','5/32']]);
  check({order:'ymd',separator:'-',decimalComma:true,currency:'kr'},[['5/6',day(2026,5,6),'d-mmm'],['13/5','13/5']]);
});
test('Where Excel would change a name or lose digits, or knows no calendar date, the Mac keeps to its own rules',()=>{
  check(uk,[
    // Names and identifiers stay as they are typed. Excel makes dates of the first three, 12 of 0012 and 5 of --5, a slip for -5.
    ['SEPT2','SEPT2'],['MARCH1','MARCH1'],['DEC1','DEC1'],['OCT4','OCT4'],['0012','0012'],['9007199254740993','9007199254740993'],['--5','--5'],['R1','R1'],
    // Help: two-figure years to 29 are in this century. Excel here reads 1/1/30 as 2030.
    ['1/1/30',10959,'mm-dd-yy','1930-01-01'],['1/1/49',17899,'mm-dd-yy'],['Mar-94',34394,'mmm-yy','1994-03-01'],
    // As on Windows, whose reading needs no guess. Excel in the UK leaves it as text.
    ['June 5, 2020',43987,'d-mmm-yy'],
    // Euros where the euro is not the region's money, with the sign on the side where it was typed.
    ['€5',5,'"€"#,##0_);[Red]\\("€"#,##0\\)','€5'],['5€',5,'#,##0\\ "€";[Red]\\-#,##0\\ "€"','5 €'],['5.50 €',5.5,'#,##0.00\\ "€";[Red]\\-#,##0.00\\ "€"','5.50 €'],['-5 €',-5,'#,##0\\ "€";[Red]\\-#,##0\\ "€"','-5 €'],
    // Excel's error values would have to be corrected in Excel, so they are text like any other word.
    ['#N/A','#N/A'],['#DIV/0!','#DIV/0!'],['=A1','=A1'],
  ]);
  const krona={order:'ymd',separator:'-',decimalComma:true,currency:'kr'};
  check(krona,[['5 kr',5,'#,##0\\ "kr";[Red]\\-#,##0\\ "kr"','5 kr'],['5kr','5kr'],['kr5','kr5'],['20-06-05',43987,'mm-dd-yy'],['6-5',46178,'d-mmm']]);
});
test('Dates and money are read as the region writes them',()=>{
  check(us,[['£5','£5'],['$5',5,'"$"#,##0_);[Red]\\("$"#,##0\\)','$5'],['$5.50',5.5,'"$"#,##0.00_);[Red]\\("$"#,##0.00\\)'],
    ['5/6/2020',43957,'mm-dd-yy','2020-05-06'],['5-6-2020',43957,'mm-dd-yy'],['31/12/2020','31/12/2020'],['12/31/2020',44196,'mm-dd-yy'],['2020-06-05',43987,'mm-dd-yy'],
    ['5/6',46148,'d-mmm','2026-05-06'],['13/5','13/5'],['Jun 5',46178,'d-mmm'],['Jun-20',46193,'d-mmm'],['5 Jun',46178,'d-mmm'],['5/6/2020 10:30',43957.4375,'m/d/yy h:mm']]);
  check(german,[['6,5%',0.065,'0.00%'],['1,234%',0.01234,'0.00%'],['€5',5,'"€"#,##0_);[Red]\\("€"#,##0\\)'],['5 €',5,'#,##0\\ "€";[Red]\\-#,##0\\ "€"','5 €'],['£5','£5'],
    ['1.234,56',1234.56,'#,##0.00'],['1.234.567',1234567,'#,##0'],['1,234',1.234],['(1,234)',-1.234],['12,34',12.34],['0,5',0.5],['1.234',1.234],['1,2,3','1,2,3'],['1.23,5','1.23,5'],['3,','3,'],
    ['5.6.2020',43987,'mm-dd-yy','2020-06-05'],['5/6/2020',43987,'mm-dd-yy'],['31.12.2020',44196,'mm-dd-yy'],['5. März 2020',43895,'d-mmm-yy'],['5 June 2020',43987,'d-mmm-yy'],
    ['5.6',5.6],['10:30:15,5',0.43767939814814816,'mm:ss.0']]);
});
test('A cell that has a number format keeps it where Excel does',()=>{
  const date='mm-dd-yy', time='h:mm', scientific='0.00E+00', currency='"£"#,##0.00';
  check(uk,[['5/6/2020',43987,undefined,'43987.00'],['10:30',0.4375,undefined,'0.44'],['6%',0.06,undefined,'0.06'],['1/2',0.5,undefined,'0.50'],['£5',5,undefined,'5.00'],['1e3',1000,undefined,'1000.00']],'0.00');
  check(uk,[['5/6/2020',43987,undefined,'43,987'],['1,234.5',1234.5,undefined,'1,235']],'#,##0');
  check(uk,[['43',43,'General','43'],['(5)',-5,'General','-5'],['5/6/21',44352,undefined,'2021-06-05'],['6%',0.06,'0%'],['£5',5,pounds],['10:30',0.4375,time],['1e3',1000,scientific],['1,234',1234,'#,##0'],['TRUE',true],['NA','NA']],date);
  check(uk,[['43',43,'General','43'],['11:15',0.46875,undefined],['5/6/2020',43987,date]],time);
  // Of a format with several sections, the one that shows the number counts.
  check(uk,[['43',43,undefined],['45000',45000,'General','45000'],['5/6/2020',43987,undefined,'2020-06-05']],'[>=40000]yyyy-mm-dd;0.000000000');
  check(uk,[['43',43,undefined],['-43',-43,'General','-43']],'0.00;[h]:mm;0');
  check(uk,[['43',43,undefined,'1900-02-12'],['45000.25',45000.25,undefined,'2023-03-15'],['-5',-5,'General','-5'],['5/6/2020',43987,undefined,'2020-06-05']],'yyyy-mm-dd');
  check(uk,[['7',7],['£7',7,undefined,'£7.00'],['1,234',1234,undefined,'£1,234.00'],['6%',0.06,'0%'],['5/6/2020',43987,date]],currency);
  check(uk,[['5',5],['5/6/2020',43987,date],['6%',0.06,'0%']],scientific);
  check(uk,[['6',0.06,undefined,'6%'],['0.4',0.004],['6%',0.06],['6.5',0.065],['1e3',10],['(5)',-0.05],['1 1/2',0.015],['£5',5,pounds],['5/6/2020',43987,date],['007','007'],['1e400','1e400']],'0%');
  check(uk,[['1/2',0.5,undefined,'1/2'],['3/4',0.75,undefined,'3/4'],['5/6/2020',43987,date]],'# ?/?');
  check(uk,['6%','£5','5/6/2020','(5)','TRUE','1,234','SEPT2','5'].map(text=>[text,text]),'@');
  assert.equal(readEntry("'5",'@',{region:uk}).text,'5');
  assert.deepEqual(['6','£5','6%','x','5/6/2020'].map(text=>percentTyped(text,'0%',uk)),[true,false,false,false,false]);
  assert.equal(percentTyped('6','0.00',uk),false);
});
test('A result for viewing only is shown as its cell would show it',()=>{
  for (const [value,format,shown] of [[46385,'dd/mm/yyyy','2026-12-29'],[46385,'yyyy-mm-dd','2026-12-29'],[46385.75,'dd/mm/yyyy hh:mm','2026-12-29 18:00:00'],[46385,undefined,'46385'],[0.75,'h:mm','18:00:00'],
    [1.25,'[h]:mm','30:00:00'],[-1,'dd/mm/yyyy','-1'],[0.256,'0.0%','25.6%'],[true,'dd/mm/yyyy','TRUE'],['text','h:mm','text']]) assert.equal(resultText(value,format),shown,format+' '+value);
});
test('A number is shown in its format as Excel shows it, and as it is stored where the format is not understood',()=>{
  for (const [number,format,shown,kind] of [
    [0.06555,'0.00%','6.56%','percent'],[0.065,'0.0%','6.5%','percent'],[1234.5,'#,##0','1,235','number'],[-1234.5,'#,##0.00;[Red]-#,##0.00','-1,234.50','number'],
    [-5,'"£"#,##0;[Red]\\-"£"#,##0','-£5','currency'],[5,'[$€-2]\\ #,##0;[Red]\\-[$€-2]\\ #,##0','€ 5','currency'],[-5,'#,##0\\ [$€-1];[Red]\\-#,##0\\ [$€-1]','-5 €','currency'],
    [5,'_-"£"* #,##0.00_-;\\-"£"* #,##0.00_-;_-"£"* "-"??_-;_-@_-','£5.00','currency'],[0,'_-"£"* #,##0.00_-;\\-"£"* #,##0.00_-;_-"£"* "-"??_-;_-@_-','£-','currency'],
    [999900,'0.00E+00','1.00E+06','scientific'],[0.0015,'0.00E+00','1.50E-03','scientific'],[0,'0.00E+00','0.00E+00','scientific'],[1/3,'# ?/?','1/3','fraction'],[-1.5,'# ?/?','-1 1/2','fraction'],
    [2,'# ?/?','2','fraction'],[5,'0.00" kg"','5.00 kg','number'],[0.5,'#.00','.50','number'],[5,'00000','00005','number'],[-0.001,'0.00','-0.00','number'],
    // Excel tells a negative number by its colour alone, which the worksheet does not draw; without a colour the format hides the sign in Excel too.
    [-5.4321,'0.00;[Red]0.00','-5.43','number'],[5.4321,'0.00;[Red]0.00','5.43','number'],[-1234.5,'"£"#,##0.00;[Red]"£"#,##0.00','-£1,234.50','currency'],
    [-0.065,'0.0%;[Red]0.0%','-6.5%','percent'],[-5,'0.0_ ;[Red]0.0\\ ','-5.0','number'],[-5,'0" up";[Red]0" down"','5 down','number'],[-5,'0.00;0.00','5.00','number'],
    // Not understood in full: a condition, thousands left out, two groups of digits, General in a section, a date or a time for a plain number.
    [5,'[>0]0.0;0','5','number'],[1500000,'0.0,,"M"','1500000','number'],[123456789,'000-00-0000','123456789','number'],[5,'General;[Red]-General','5','number'],
    [5,'dd/mm/yyyy','5','date'],[5,'[$-809]dd mmmm yyyy','5','date'],[0.5,'h:mm','0.5','time'],[1.5,'[h]:mm','1.5','time'],[5,'@','5','text'],
  ]) { assert.equal(displayText(String(number),'number',format),shown,format); assert.equal(numberFormat(format).kind,kind,format); }
  assert.equal(displayText('2020-06-05 00:00:00','datetime','dd/mm/yyyy'),'2020-06-05');assert.equal(displayText('2020-06-05 00:00:00','datetime','dd/mm/yyyy hh:mm'),'2020-06-05 00:00:00');
  assert.equal(displayText('2020-06-05 00:00:00','datetime'),'2020-06-05 00:00:00');assert.equal(displayText('-1.05:00:00','timespan'),'-29:00:00');
});

const book=(options={})=>{
  const w=new WorkbookStore();
  w.load({name:'Study',sheets:[{name:'Data',columns:4,rows:20,headerRow:false,cells:[],...options}]});
  return {book:w,store:w.sheets[0].store};
};
const cell=(store,c,r)=>[store.get(c,r),store.kind(c,r),store.formats.get(c+','+r)?.numberFormat];
const inUK=run=>()=>{ const before=globalThis.statsDirectRegion; globalThis.statsDirectRegion=uk; try { run(); } finally { globalThis.statsDirectRegion=before; } };
test('A typed value and its format are one step to undo, and what the cell shows for editing changes nothing',inUK(()=>{
  const {book:w,store}=book({cells:[{col:0,row:0,text:'9',kind:'number'}],styles:[{col:0,row:0,bold:true}]});
  assert.equal(store.type([[0,0,'5/6/2020'],[1,0,'6%'],[2,0,'plain'],[3,0,'25:30']]),true);
  assert.deepEqual([0,1,2,3].map(c=>cell(store,c,0)),[['2020-06-05','datetime','mm-dd-yy'],['0.06','number','0%'],['plain','text',undefined],['1.01:30:00','timespan','[h]:mm:ss']]);
  assert.equal(store.formats.get('0,0').bold,true);
  assert.deepEqual([0,1,2,3].map(c=>store.entry(c,0)),['2020-06-05','6%','plain','25:30:00']);
  assert.equal(store.type([0,1,2,3].map(c=>[c,0,store.entry(c,0)])),false);
  store.undo();
  assert.deepEqual([0,1,2,3].map(c=>cell(store,c,0)),[['9','number',undefined],['','blank',undefined],['','blank',undefined],['','blank',undefined]]);
  assert.deepEqual([...store.formats],[['0,0',{bold:true}]]);
  store.redo();
  assert.deepEqual(cell(store,3,0),['1.01:30:00','timespan','[h]:mm:ss']);assert.deepEqual(cell(store,0,0),['2020-06-05','datetime','mm-dd-yy']);
  // The same value in another format is a change too, and typing over a date gives a number again.
  store.apply([[1,3,'0.06']]);assert.equal(store.type([[1,3,'6%']]),true);assert.deepEqual(cell(store,1,3),['0.06','number','0%']);
  store.undo();assert.deepEqual(cell(store,1,3),['0.06','number',undefined]);
  store.type([[0,0,'12.50']]);assert.deepEqual(cell(store,0,0),['12.50','number','General']);store.undo();assert.deepEqual(cell(store,0,0),['2020-06-05','datetime','mm-dd-yy']);
  store.type([[0,0,'abc']]);assert.deepEqual(cell(store,0,0),['abc','text','mm-dd-yy']);
  assert.deepEqual(w.export().sheets[0].cells.map(c=>[c.col,c.row,c.kind]),[[1,0,'number'],[1,3,'number'],[2,0,'text'],[3,0,'timespan'],[0,0,'text']].sort((a,b)=>a[0]-b[0]||a[1]-b[1]));
}));
test('A column name is never read, nor an entry over text whose format the loader left out',inUK(()=>{
  const {store}=book({headerRow:true,cells:[{col:0,row:0,text:'Visit',kind:'text'}]});
  store.type([[0,0,'1-2'],[1,0,'2020-06-05'],[2,0,'6%'],[0,1,'1-2']]);
  assert.deepEqual([0,1,2].map(c=>cell(store,c,0)),[['1-2','text',undefined],['2020-06-05','text',undefined],['6%','text',undefined]]);
  assert.deepEqual(cell(store,0,1).slice(1),['datetime','d-mmm']);
  const many=book({cells:[{col:0,row:1,text:'some',kind:'text'}],stylesOmitted:true}).store;
  many.type([[0,1,'6%'],[1,1,'6%']]);
  assert.deepEqual(cell(many,0,1),['6%','text',undefined]);assert.deepEqual(cell(many,1,1),['0.06','number','0%']);
}));
test('Text that is pasted is read as if it had been typed, in one step to undo',inUK(()=>{
  const year=String(new Date().getFullYear()), june=[year+'-06-05','datetime','d-mmm'], may=[year+'-05-13','datetime','d-mmm'];
  const start={cells:[{col:1,row:1,text:'old',kind:'text'},{col:1,row:5,text:'7',kind:'number'}],styles:[{col:2,row:2,numberFormat:'@'},{col:2,row:3,numberFormat:'0.00'},{col:1,row:5,numberFormat:'dd/mm/yyyy',bold:true}]};
  const {book:w,store}=book(start), at=(c,rows)=>rows.map(r=>cell(store,c,r));
  assert.equal(store.paste(1,1,'When\tKind\r\n5/6\t5/6\r\n13/5\t5/6\r\n5/13\t1,234\r\n5/6/2020\t31/2\r\n5-6 10:30\tx 5/6\r\n'),true);
  assert.deepEqual(at(1,[1,2,3,4,5,6]),[['When','text',undefined],june,may,['2013-05-01','datetime','mmm-yy'],['2020-06-05','datetime','dd/mm/yyyy'],[year+'-06-05 10:30:00','datetime','m/d/yy h:mm']]);
  assert.deepEqual(at(2,[1,2,3,4,5,6]).map(x=>[Number(x[0]) ? Number(x[0]).toFixed(6) : x[0],...x.slice(1)]),
    [['Kind','text',undefined],['5/6','text','@'],['0.833333','number','0.00'],['1234.000000','number','#,##0'],['31/2','text',undefined],['x 5/6','text',undefined]]);
  assert.deepEqual(store.formats.get('1,5'),{numberFormat:'dd/mm/yyyy',bold:true});
  assert.equal(w.undo(),0);
  assert.deepEqual(at(1,[1,2,5,6]),[['old','text',undefined],['','blank',undefined],['7','number','dd/mm/yyyy'],['','blank',undefined]]);
  assert.deepEqual(at(2,[1,2,3,4]),[['','blank',undefined],['','blank','@'],['','blank','0.00'],['','blank',undefined]]);assert.equal(store.formats.size,3);
  assert.equal(w.redo(),0);assert.deepEqual(cell(store,1,2),june);
  assert.equal(store.csvFile().split('\r\n')[2],','+year+'-06-05,5/6,');assert.equal(canSaveTabularDocument(w,'csv'),true);
  // Percentages: only the editor adds a sign. A number over text or over a date is that number, and a name in row 1 stays a name.
  const other=book({cells:[{col:0,row:0,text:'0012',kind:'text'},{col:1,row:0,text:'2020-06-05 00:00:00',kind:'datetime'}],styles:[{col:1,row:0,numberFormat:'dd/mm/yyyy'},{col:2,row:0,numberFormat:'0%'},{col:2,row:1,numberFormat:'0%'},{col:2,row:2,numberFormat:'0%'}]}).store;
  other.paste(0,0,'13\t13\t6\n0012\t5/6/2020 10:30\t6%\n(5)\tTRUE\t1/2');
  assert.deepEqual([0,1,2].map(c=>cell(other,c,0)),[['13','number',undefined],['13','number','General'],['6','number','0%']]);
  assert.deepEqual([0,1,2].map(c=>cell(other,c,1)),[['0012','text',undefined],['2020-06-05 10:30:00','datetime','m/d/yy h:mm'],['0.06','number','0%']]);
  assert.deepEqual([0,1,2].map(c=>cell(other,c,2)),[['-5','number',undefined],['TRUE','boolean',undefined],['0.5','number','0%']]);
  const named=book({headerRow:true}).store;named.paste(0,0,'1-2\t5/6/2020\n1-2\t5/6/2020');
  assert.deepEqual([[0,0],[1,0],[0,1],[1,1]].map(([c,r])=>named.kind(c,r)),['text','text','datetime','datetime']);
  // In the United States, and in a workbook that counts its days from 1904, whose calendar begins later.
  globalThis.statsDirectRegion=us;
  const american=book().store;american.paste(0,0,'5/6\n13/5');assert.deepEqual([0,1].map(r=>cell(american,0,r)),[[year+'-05-06','datetime','d-mmm'],['13/5','text',undefined]]);
  const old=new WorkbookStore();old.load({name:'Old',date1904:true,sheets:[{name:'Data',columns:2,rows:5,headerRow:false,date1904:true,cells:[]}]});
  old.sheets[0].store.paste(0,0,'5/6/2020\n5/6/1903');assert.deepEqual([0,1].map(r=>old.sheets[0].store.kind(0,r)),['datetime','text']);
}));
test('A long paste of dates is quick, and the table of a form keeps every text as it is',inUK(()=>{
  const {store}=book({rows:100000}), lines=[], before=performance.now();
  for(let i=0;i<100000;i++)lines.push(`${i%28+1}/${i%12+1}\t${i%28+1}/${i%12+1}/2020 ${i%24}:${String(i%60).padStart(2,'0')}\tgroup ${i%7}`);
  store.paste(0,0,lines.join('\n'));
  assert.ok(performance.now()-before<6000,'100,000 rows took '+Math.round(performance.now()-before)+' ms');
  assert.deepEqual([cell(store,0,99999).slice(1),cell(store,1,99999),cell(store,2,99999)],[['datetime','d-mmm'],['2020-04-12 15:39:00','datetime','m/d/yy h:mm'],['group 4','text',undefined]]);
  store.undo();assert.equal(store.count(),0);assert.equal(store.formats.size,0);
  const table=new EntryTable({minColumns:3});table.paste('5/6/2020\t6%\t1,234');
  assert.deepEqual([0,1,2].map(c=>[table.store.get(c,0),table.store.kind(c,0)]),[['5/6/2020','text'],['6%','text'],['1,234','text']]);
}));
test('A typed date or percentage is saved in a CSV file as its value, and is no reason to refuse one',inUK(()=>{
  const {book:w,store}=book({cells:[{col:0,row:0,text:'2020-06-05 00:00:00',kind:'datetime'},{col:0,row:1,text:'2020-06-05 10:30:00',kind:'datetime'},{col:1,row:0,text:'1.01:30:00',kind:'timespan'}],
    styles:[{col:0,row:0,numberFormat:'dd/mm/yyyy'},{col:0,row:1,numberFormat:'dd/mm/yyyy'}]});
  store.type([[0,2,'7/6/2020'],[1,2,'6%'],[2,2,'£5'],[3,2,'5/6/2020 10:30']]);w.changed();
  assert.equal(store.csvFile(),'2020-06-05,25:30:00,,\r\n2020-06-05 10:30:00,,,\r\n2020-06-07,0.06,5,2020-06-05 10:30:00\r\n');
  assert.equal(canSaveTabularDocument(w,'csv'),true);
  store.formats.set('2,2',{...store.formats.get('2,2'),bold:true});
  assert.equal(canSaveTabularDocument(w,'csv'),false);
}));
test('The worksheet says when a label became a date or a time',()=>{
  assert.equal(readingNote('1-2','datetime','2026-02-01'),"1-2 became the date 2026-02-01. To keep it as text, type an apostrophe first: '1-2");
  assert.equal(readingNote(' 1:40 ','timespan','01:40:00'),"1:40 became the time 01:40:00. To keep it as text, type an apostrophe first: '1:40");
  for(const [text,kind] of [['5/6/2020','datetime'],['5 Jun','datetime'],['1-2','text'],['10:30:15','timespan'],['12','number']])assert.equal(readingNote(text,kind,'x'),undefined);
});
test('The date, time or both of a form is read as in the worksheet, and anything else goes on as it was typed',()=>{
  const read=(text,region=uk)=>dateEntry(text,{region,today});
  for (const [entry,expected] of [['1/4/96','1996-04-01'],['1/3/70 10:00:00','1970-03-01 10:00:00'],['31/12/2025 10:00','2025-12-31 10:00:00'],['10:00','10:00:00'],['9:30 PM','21:30:00'],
    [' 1 March 2024 ','2024-03-01'],['3/3/29','2029-03-03'],['3/3/30','1930-03-03'],['3/3/49','1949-03-03'],['5/6','2026-06-05'],['2024-03-01','2024-03-01'],['2024-03-01 10:00','2024-03-01 10:00:00'],['10:00:00','10:00:00'],
    ['31/2/2024','31/2/2024'],['soon','soon'],['25:00','25:00'],['2024','2024'],['6%','6%'],['1/3/1850','1/3/1850'],['','']]) assert.equal(read(entry),expected,entry);
  assert.equal(read('5/6/2020',us),'2020-05-06');
  assert.equal(read('5.6.2020',german),'2020-06-05');
  assert.equal(read('1. März 2024',german),'2024-03-01');
});
