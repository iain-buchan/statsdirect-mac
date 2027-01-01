// reference-dates.mjs LIST.txt : the day numbers of dates, times and durations as the worksheet holds them in text,
// worked out by the worksheet page's own code (Grid/serial.mjs). The C# engine's reading must give the same numbers to
// the last bit; the test "dates and times as the worksheet holds them" reads the list.
//   GRID=/path/to/Grid node FormulaEngine/Tests/reference-dates.mjs FormulaEngine/Tests/reference-dates.txt
// Each line: the text, then its day number in a workbook that counts from 1900, in one that counts from 1904, and as a
// duration; "null" where the page says the text is not one.
import {writeFileSync} from 'node:fs';
const G=process.env.GRID;
if(!G)throw Error('GRID is not set');
const {dateSerial,durationDays}=await import(G+'/serial.mjs');
const texts=[
  '1899-12-30','1899-12-31','1900-01-01','1900-01-02','1900-02-28','1900-02-29','1900-03-01','1900-03-02','1900-12-31','1903-12-31',
  '1904-01-01','1904-01-02','1904-02-29','1999-12-31','2000-02-29','2023-02-29','2024-02-29','2026-12-27','9999-12-31','1898-06-01','0001-01-01',
  '2026-13-01','2026-00-10','2026-01-00','2026-01-32','2026-04-31','2026-1-05','2026-01-5','26-01-05','2026/01/05','2026-01-05 ',' 2026-01-05','',
  '2026-01-05 00:00','2026-01-05 10:30','2026-01-05T10:30','2026-01-05 10:30:15','2026-01-05 10:30:15.2','2026-01-05 10:30:15.25',
  '2026-01-05 10:30:15.1234567','2026-01-05 10:30:15.12345678','2026-01-05 10:30:15.0000001','2026-01-05 10:30:15.9999999','2026-01-05 10:30:15.',
  '2026-01-05 23:59:59.999','2026-01-05 24:00','2026-01-05 10:60','2026-01-05 10:30:60','2026-01-05 1:30','2026-01-05 10:3','2026-01-05 10:30:1',
  '2026-01-05Z','2026-01-05 10:30Z','2026-01-05 10:30:15Z','2026-01-05 10:30:15.5Z','2026-01-05ZZ','2026-01-05 10','2026-01-05 10:','2026-01-05x10:30',
  '1900-02-29 12:00','1900-02-28 23:59:59','1900-03-01 00:00:00.001','1900-01-01 00:00','1899-12-31 23:59:59','1904-01-01 12:00:00','1904-01-02 06:00',
  '\u0662\u0660\u0662\u0666-\u0660\u0661-\u0660\u0665','2026-01-05\n','abc','12345','2026-01-05 10:30:15,5',
  '00:00:00','0:00:00','10:30:00','10:30:15.5','25:30:00','1.01:30:00','2.00:00:00','-00:00:01','-1.12:00:00','100:59:59.9999999','999999:00:00',
  '12:60:00','12:00:60','12:5:00','12:00:5','5:00','12:00:00.','12:00:00.12345678','12:00:00.1234567','1.2.3:00:00','.5:00:00','1.:00:00','--1:00:00',
  '+1:00:00','1:00:00 ','23:59:59.999','0.00:00:00.0000001','1234567.23:59:59','00:00:00.5','-00:00:00.0005','12:00','12','','1.5','12:00:00Z',
];
let seed=20261227;
const random=()=>{seed=(Math.imul(seed,1103515245)+12345)>>>0;return seed/4294967296;};
const two=n=>String(n).padStart(2,'0');
for(let i=0;i<400;i++){
  const year=i%7===0 ? 1899+Math.floor(random()*8) : 1899+Math.floor(random()*8101);
  let text=String(year).padStart(4,'0')+'-'+two(1+Math.floor(random()*12))+'-'+two(1+Math.floor(random()*31));
  const form=Math.floor(random()*5);
  if(form>=1)text+=(random()<0.8?' ':'T')+two(Math.floor(random()*24))+':'+two(Math.floor(random()*60));
  if(form>=2)text+=':'+two(Math.floor(random()*60));
  if(form>=3)text+='.'+String(Math.floor(random()*1e7)).padStart(7,'0').slice(0,1+Math.floor(random()*7));
  texts.push(text);
}
for(let i=0;i<300;i++){
  let text=random()<0.15?'-':'';
  if(random()<0.3)text+=Math.floor(random()*40000)+'.';
  text+=(random()<0.5?two(Math.floor(random()*24)):String(Math.floor(random()*5000)))+':'+two(Math.floor(random()*60))+':'+two(Math.floor(random()*60));
  if(random()<0.5)text+='.'+String(Math.floor(random()*1e7)).padStart(7,'0').slice(0,1+Math.floor(random()*7));
  texts.push(text);
}
const show=x=>x===null?'null':String(x);
const lines=texts.map(t=>[JSON.stringify(t),show(dateSerial(t,false)),show(dateSerial(t,true)),show(durationDays(t))].join('\t'));
writeFileSync(process.argv[2],lines.join('\n')+'\n');
console.log(lines.length+' texts');
