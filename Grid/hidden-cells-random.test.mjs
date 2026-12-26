// Random workbooks with hidden rows, columns and worksheets, in which every hidden cell, heading and name says so: whatever the page makes for an
// assistant, for R or for an analysis must not hold one of them, and a read must hold exactly the cells that show, in order, with their rows named.
import test from 'node:test';
import assert from 'node:assert/strict';
import {CompactSelection} from '@glideapps/glide-data-grid';
import {headingCells, worksheetAISelection} from './ai-selection.mjs';
import {analysisMetadata, columnValues} from './analysis-source.mjs';
import {measurementColumns, pairedDifferencePlot, selectedMeasurementColumns} from './measurement-columns.mjs';
import {copilotSelection, localSummaryData, tutorData, tutorInfo, worksheetAIData} from './tutor-data.mjs';
import {WorkbookStore} from './workbook.mjs';
import {worksheetRImport} from './worksheet-r.mjs';

const HIDDEN = /SECRET|7777/;   // the text and the numbers of hidden cells
const WORKBOOKS = Number(process.env.STATSDIRECT_RANDOM_WORKBOOKS ?? 3000);

let state = 1;
const random = () => {   // mulberry32: the same workbooks on every computer
  state = state + 0x6D2B79F5 | 0;
  let t = Math.imul(state ^ state >>> 15, 1 | state);
  t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t;
  return ((t ^ t >>> 14) >>> 0) / 4294967296;
};
const whole = (from, to) => from + Math.floor(random() * (to - from + 1));
const chance = p => random() < p;
const pieces = list => list.reduce((selection, index) => selection.add(index), CompactSelection.empty());

function worksheet(index) {
  const rows = whole(3, 24), columns = whole(2, 7), headerRow = chance(.75), hidden = index > 0 && chance(.4);
  const spans = [], hiddenRows = new Set(), hiddenColumns = new Set(), cells = [], texts = new Map();
  for (let n = whole(0, 3); n--;) {
    const ofColumns = chance(.4), set = ofColumns ? hiddenColumns : hiddenRows, limit = ofColumns ? columns : rows;
    const first = whole(!ofColumns && headerRow && chance(.85) ? 1 : 0, limit - 1), last = Math.min(limit - 1, first + whole(0, 2));
    if ([...set].some(i => i >= first - 1 && i <= last + 1)) continue;   // spans that touch are one span
    for (let i = first; i <= last; i++) set.add(i);
    spans.push({columns: ofColumns, first, last});
  }
  spans.sort((a, b) => a.columns - b.columns || a.first - b.first);
  for (let col = 0; col < columns; col++) {
    const numeric = chance(.6);
    for (let row = 0; row < rows; row++) {
      if (chance(.1)) continue;
      const secret = hidden || hiddenRows.has(row) || hiddenColumns.has(col), number = numeric && !(headerRow && row === 0), place = String(row).padStart(2, '0');
      const text = number ? (secret ? `7777${col}${place}.5` : `${col + 1}${place}`) : `${secret ? 'SECRET ' : 'text '}${col}_${row}`;
      cells.push({col, row, text, kind: number ? 'number' : 'text'});
      texts.set(col + ',' + row, text);
    }
  }
  return {name: (hidden ? 'SECRET sheet ' : 'Sheet ') + index, rows, columns, headerRow, hidden, cells, hiddenSpans: spans, hiddenRows, hiddenColumns, texts};
}

// What is wrong with the values of a read, or undefined.
function readFault(sheets, read) {
  const sheet = sheets[read.sheetIndex], rows = [];
  for (let row = read.firstRow - 1; row < read.lastRow; row++) if (!sheet.hiddenRows.has(row)) rows.push(row);
  if (read.rowCount !== rows.length) return `${read.rowCount} rows instead of ${rows.length}`;
  for (const {index, values} of read.columns) {
    if (sheet.hiddenColumns.has(index)) return `hidden column ${index}`;
    const wanted = rows.map(row => sheet.texts.get(index + ',' + row) ?? null);
    if (JSON.stringify(values) !== JSON.stringify(wanted)) return `column ${index}: ${values} instead of ${wanted}`;
  }
  if (!read.worksheetRows) return rows.some((row, i) => row !== rows[0] + i) ? 'rows left out and not named' : undefined;
  const named = read.worksheetRows.split(', ').flatMap(run => {
    const [first, last = first] = run.split('-').map(Number);
    return Array.from({length: last - first + 1}, (_, i) => first - 1 + i);
  });
  return String(named) === String(rows) ? undefined : `rows named ${read.worksheetRows} instead of ${rows}`;
}
// A block that is sent as it is holds no hidden row or column.
function blockFault(sheets, block) {
  if (!block.columns) return undefined;
  const sheet = sheets[block.sheetIndex], rows = Array.from({length: block.lastRow - block.firstRow + 1}, (_, i) => block.firstRow - 1 + i);
  return block.columns.some(c => sheet.hiddenColumns.has(c)) || rows.some(r => sheet.hiddenRows.has(r)) ? 'a hidden row or column in a block' : undefined;
}

test('nothing hidden is given to an assistant, to R or to an analysis', () => {
  const made = {}, refused = {};
  for (let seed = 1; seed <= WORKBOOKS; seed++) {
    state = seed;
    const sheets = Array.from({length: whole(1, 3)}, (_, i) => worksheet(i)), sheet = sheets[0], w = new WorkbookStore();
    w.load({name: 'Book.xlsx', sheets: sheets.map(({name, rows, columns, headerRow, hidden, cells, hiddenSpans}) => ({name, rows, columns, headerRow, hidden, cells, hiddenSpans}))});
    const area = () => {
      const x = whole(0, sheet.columns - 1), y = whole(0, sheet.rows - 1);
      return {x, y, width: whole(1, sheet.columns - x), height: whole(1, sheet.rows - y)};
    };
    const range = area(), areas = [area(), area()], shape = whole(0, 4);
    const columns = [...new Set(Array.from({length: whole(1, 3)}, () => whole(0, sheet.columns - 1)))], rows = Array.from({length: whole(1, Math.min(6, sheet.rows))}, (_, i) => i);
    // The selection as the page hands it on, and the same one as the grid holds it: a block, columns, rows, two areas or none.
    const selection = [{range}, {columns}, {rows}, {multipleAreas: true, areas}, {}][shape];
    const current = shape === 0 ? {cell: [range.x, range.y], range, rangeStack: []} : shape === 3 ? {cell: [areas[1].x, areas[1].y], range: areas[1], rangeStack: [areas[0]]} : undefined;
    const held = {columns: pieces(shape === 1 ? columns : []), rows: pieces(shape === 2 ? rows : []), ...(current ? {current} : {})};
    const options = {...(chance(.3) ? {sheetIndex: whole(0, sheets.length - 1)} : {}), ...(chance(.5) ? {columns} : {}),
      ...(chance(.5) ? {firstRow: whole(1, sheet.rows)} : {}), ...(chance(.5) ? {lastRow: whole(1, sheet.rows + 3)} : {})};
    const scope = {...(chance(.3) ? {allRows: true} : {}), ...(chance(.2) ? {selectedOnly: true} : {}), ...(chance(.2) ? {requestedCount: whole(1, 30)} : {})};
    const design = chance(.5) ? 'paired' : 'independent', extent = chance(.5) ? 'entire' : 'selected', first = whole(sheet.headerRow ? 2 : 1, 4), last = whole(4, sheet.rows);
    const see = (what, make, fault = () => undefined) => {
      let text, why;
      try {
        const value = make();
        text = JSON.stringify(value) ?? '';
        why = value && fault(value);
        made[what] = (made[what] ?? 0) + 1;
      } catch (error) {
        if (error instanceof TypeError) throw error;
        text = error.message;   // a refusal must not say what is hidden either
        refused[what] = (refused[what] ?? 0) + 1;
      }
      const where = `workbook ${seed}, ${what}: selection ${JSON.stringify(selection)}, options ${JSON.stringify(options)}`;
      assert.ok(!HIDDEN.test(text), `${where} gives ${text.slice(Math.max(0, text.search(HIDDEN) - 60)).slice(0, 160)}`);
      assert.equal(why, undefined, where);
    };
    see('overview', () => tutorInfo(w, 0, selection));
    see('read', () => tutorData(w, 0, selection, options), read => readFault(sheets, read));
    see('read in a question', () => worksheetAIData(w, 0, selection, options, scope), read => read.selectionError ? undefined : readFault(sheets, read));
    see('block with a question', () => copilotSelection(w, 0, selection), block => blockFault(sheets, block));
    see('local summary', () => localSummaryData(w, 0, selection));
    see('offer of a method', () => worksheetAISelection(w, 0, held));
    see('headings', () => headingCells(w, 0, columns));
    see('measurements', () => measurementColumns(w, 0, held, design));
    see('count of measurements', () => selectedMeasurementColumns(w, 0, held));
    see('plot of differences', () => pairedDifferencePlot(w, 0, held));
    see('data for R', () => worksheetRImport(w, 0, selection, extent, {headings: chance(.5), list: chance(.3)}));
    see('analysis', () => columnValues(w, 0, {sheet: 0, columns, first, last}));
    // The form itself says that hidden columns are left out; it does not offer them.
    see('form', () => analysisMetadata(w, 0, {columns: selection.columns ?? [], range: selection.range ?? null}).selection.filter(c => sheet.hiddenColumns.has(c)).map(c => `SECRET ${c}`));
  }
  // Every one of them has been made many times, so that a test that only collects refusals does not pass.
  for (const what of ['overview', 'read', 'read in a question', 'block with a question', 'local summary', 'offer of a method', 'headings', 'measurements',
                      'count of measurements', 'plot of differences', 'data for R', 'analysis', 'form']) assert.ok(made[what] > WORKBOOKS / 3, `${what}: ${made[what]} made, ${refused[what]} refused`);
});
