// Loads a workbook description from the native R reader (sheets name snapshot files), applies
// the grid model, and writes the R tables as a snapshot plus manifest for the native writer.
// node data-file-model.mjs csv <decoded.txt> <grid.csv>
// node data-file-model.mjs r|r-edit|r-invalid|r-nul <book.json> <tables.sdcol> <tables.json>
// node data-file-model.mjs r-guard <book.json> <result.json>: an edit to each named table, and whether it could then be saved
import fs from 'node:fs';
import {WorkbookStore} from '../Grid/workbook.mjs';
import {rDataTables} from '../Grid/r-data.mjs';
import {csvWorkbook} from '../Grid/csv.mjs';
import {decodeSnapshot, encodeSnapshot} from '../Grid/snapshot.mjs';
const [mode,input,output,manifest]=process.argv.slice(2);
const book=new WorkbookStore();
if(mode==='csv') {
  book.load(csvWorkbook(fs.readFileSync(input,'utf8'),'round-trip.csv'));
  fs.writeFileSync(output,book.sheets[0].store.csv());
} else {
  const data=JSON.parse(fs.readFileSync(input,'utf8'));
  for (const sheet of data.sheets) if (typeof sheet.snapshot==='string') { sheet.columnar=decodeSnapshot(fs.readFileSync(sheet.snapshot)).sheets[0].columns; delete sheet.snapshot; }
  book.load(data);
  // Edits go to `edits`, a table with automatic row names: one with explicit row names, members of a factor's NA level or
  // look-alike timestamps is saved back only while unchanged, as on Windows (r-guard).
  const named=name=>book.sheets.find(sheet=>sheet.name===name).store;
  if(mode==='r-edit') {
    named('edits').apply([[0,1,'22'],[1,1,'new group']]);book.changed();
  }
  if(mode==='r-invalid') named('edits').apply([[0,1,'not a number']]);
  if(mode==='r-nul') named('edits').apply([[2,1,'\u0000zzz']]);
  if(mode==='r-guard') {
    const result={};
    for (const name of ['patients','levels_na','stamps','edits']) {
      const index=book.sheets.findIndex(sheet=>sheet.name===name);
      result[name+' unchanged']=rDataTables(book,index).tables[0].rows;
      named(name).apply([[0,1,'1']]);
      try { result[name]=rDataTables(book,index).tables[0].rows; } catch (error) { result[name]=error.message; }
    }
    fs.writeFileSync(output,JSON.stringify(result));
    process.exit(0);
  }
  const {tables,sheets}=rDataTables(book);
  fs.writeFileSync(output,encodeSnapshot(sheets));
  fs.writeFileSync(manifest,JSON.stringify(tables));
}
