// The worksheet page's own model (Grid) with the app's formula engine, reader and writer, through the workbook driver, for the tests
// that take formulas from typing to the saved file (typed-formulas.mjs, formula-history.mjs): DRIVER [ENGINE] are the first arguments of
// the program.
import {spawn} from 'node:child_process';
import {mkdtempSync, rmSync, writeFileSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {createInterface} from 'node:readline';
import {fileURLToPath} from 'node:url';
import assert from 'node:assert/strict';
import {after} from 'node:test';
import {WorkbookStore} from '../Grid/workbook.mjs';
import {columnName} from '../Grid/store.mjs';
import {FormulaSession} from '../Grid/formula-session.mjs';
import {EngineCalculation} from '../Grid/engine-calculation.mjs';
import {columnValues} from '../Grid/analysis-source.mjs';
import {encodeSnapshot} from '../Grid/snapshot.mjs';
import {worksheetAction} from '../Grid/worksheet-actions.mjs';
import {WorksheetJournal} from '../Grid/worksheet-recovery.mjs';

const [driverPath, engine = 'StatsDirect.app/Contents/Frameworks/StatsDirectEngine.dylib'] = process.argv.slice(2);
const work = mkdtempSync(join(tmpdir(), 'typed-formulas-'));
const driver = spawn(driverPath, [engine], {stdio: ['pipe', 'pipe', 'inherit']});
const waiting = [];
let buffered = '', files = 0;
driver.stdout.setEncoding('utf8');
driver.stdout.on('data', chunk => {
  buffered += chunk;
  for (let at; (at = buffered.indexOf('\n')) >= 0;) { waiting.shift()?.(buffered.slice(0, at)); buffered = buffered.slice(at + 1); }
});
const line = text => new Promise(resolve => { waiting.push(resolve); driver.stdin.write(text + '\n'); });
export const host = async request => {
  const reply = JSON.parse(await line(JSON.stringify(request)));
  if (reply.error) throw Error(reply.error);
  return reply;
};
after(() => { driver.stdin.end(); reader?.stdin.end(); rmSync(work, {recursive: true, force: true}); });

// Read the saved XML before the app has any opportunity to repair or reinterpret it.
// Reuse one independent ZIP/XML reader across the suite, also for concurrent saves.
let reader, answers;
async function checkSaved(path) {
  if (!reader) {
    const script = fileURLToPath(new URL('./check_saved_formulas.py', import.meta.url));
    reader = spawn('python3', ['-u', script], {stdio: ['pipe', 'pipe', 'inherit']});
    answers = createInterface({input: reader.stdout})[Symbol.asyncIterator]();
  }
  reader.stdin.write(JSON.stringify(path) + '\n');
  const reply = await answers.next();
  assert.ok(!reply.done, 'The independent saved formula checker stopped.');
  const issue = JSON.parse(reply.value);
  if (issue !== null) assert.fail(path + ': ' + issue);
}

const none = {length: 0, toArray: () => []};
export const block = (x, y, width = 1, height = 1) => ({current: {cell: [x, y], range: {x, y, width, height}, rangeStack: []}, columns: none, rows: none});
export const at = row => block(0, row);

// The page as main.tsx sets it up, and the app's side of its channel (FormulaHost.swift) and of a save (ExcelHost.swift).
// The settings go with a workbook as Sources/WorksheetRegion.swift gives them: text in a cell is read by them.
const months = 'january february march april may june july august september october november december jan feb mar apr may jun jul aug sep oct nov dec'.split(' ');
export const UK = {order: 'dmy', monthFirst: false, separator: '/', decimalSeparator: '.', groupingSeparator: ',', currency: '£', currencyBehind: false, months};
export const US = {...UK, order: 'mdy', monthFirst: true, currency: '$'}, Germany = {...UK, separator: '.', decimalSeparator: ',', groupingSeparator: '.', currency: '€', currencyBehind: true};
const columnNumber = letters => [...letters].reduce((n, x) => n * 26 + x.charCodeAt(0) - 64, 0);
export function page(data, region = UK, steps) {
  const self = {};
  const w = new WorkbookStore(), log = [];
  let session = null;
  const link = w.session = new FormulaSession(w, async text => {
    if (self.broken || !(session ?? data?.id)) throw Error('The formula session is not available.');
    return {reply: await line('formula ' + (session ?? data.id) + ' ' + text), hostMs: 0};
  }, entry => log.push(entry));
  link.open = async values => {
    const snapshot = join(work, ++files + '.scol'), id = 'session-' + files;
    writeFileSync(snapshot, encodeSnapshot(values));
    if (session) await line(JSON.stringify({action: 'close', id: session}));
    session = id;
    return (await host({action: 'session', id, snapshot, region})).formulaSession;
  };
  w.enableFormulaAuthoring();
  const calc = w.calculator = new EngineCalculation(w, () => {}, link);
  calc.load({});
  if (data) w.load(data);
  // What the app keeps for the recovery of the worksheet: the steps so far, or null once a step could not be recorded.
  const journal = new WorksheetJournal();
  self.steps = steps?.slice() ?? [];
  journal.begin(w, 'token', steps);
  const settled = async () => { for (let i = 0; i < 6; i++) { await link.queue; await new Promise(r => setImmediate(r)); } };
  const changed = () => { w.changed(); const {recoveryStep} = journal.record(w); self.steps = self.steps && recoveryStep ? [...self.steps, recoveryStep] : null; };
  const act = async change => { const made = change(); changed(); await settled(); return made; };
  const cell = (address, sheet = 0) => {
    const [, letters, row] = /^([A-Z]+)(\d+)$/.exec(address);
    return [w.sheets[sheet].store, [...letters].reduce((n, x) => n * 26 + x.charCodeAt(0) - 64, 0) - 1, row - 1];
  };
  return Object.assign(self, {
    w, link, calc, log, settled, act, changed,
    type: (address, text, sheet) => act(() => { const [store, c, r] = cell(address, sheet); return store.type([[c, r, text]]); }),
    get: (address, sheet) => { const [store, c, r] = cell(address, sheet); return store.formulasStale && store.readOnly(c, r) ? '(waiting)' : store.get(c, r); },
    formula: (address, sheet) => { const [store, c, r] = cell(address, sheet); return store.formulaNow(c, r); },
    command: (command, x, y, width, height, options = {}, sheet = 0) => worksheetAction(w, sheet, block(x, y, width, height), command, options),
    run: (command, x, y, width, height, options = {}, sheet = 0) => act(() => worksheetAction(w, sheet, block(x, y, width, height), command, options)),
    undo: () => act(() => assert.notEqual(w.undo(), -1, 'nothing to undo')),
    redo: () => act(() => assert.notEqual(w.redo(), -1, 'nothing to redo')),
    values: (column, first, last, sheet = 0) => columnValues(w, sheet, {columns: [column], first, last}),
    // Saved as excelSnapshot sends it (main.tsx), and opened again.
    async save(name = ++files + '.xlsx') {
      await w.formulasSettled();
      const path = join(work, name), snapshot = join(work, ++files + '.scol'), {sheets} = w.exportColumns(), worksheetEdits = w.worksheetEdits(), holds = calc.holdsForSave(), severalRates = calc.severalRates();
      writeFileSync(snapshot, encodeSnapshot(sheets));
      const saved = await host({action: 'save', path, snapshot, ...(data?.id && !data.dataCopy ? {id: data.id} : {}), ...(worksheetEdits ? {worksheetEdits} : {}), ...(holds ? {holds} : {}), ...(severalRates ? {severalRates} : {}),
        inserts: sheets.filter(s => s.inserts?.length).map(({name, inserts}) => ({name, inserts}))});
      await checkSaved(path);
      return {...saved, path, opened: await host({action: 'open', path, region})};
    },
    // Every cell that holds something, by its address: what it shows, the formula as it reads, and whether an analysis can take it.
    state: () => Object.fromEntries(w.sheets.flatMap(({name, store}) => {
      const cells = [];
      for (let c = 0; c < store.columns.length; c++) for (let r = 0, rows = store.columnUsedRows(c); r < Math.max(rows, ...store.cols[c]?.formula.keys() ?? []) + 1; r++) {
        const id = c + ',' + r, reads = store.formulaNow(c, r), filled = !reads && store.formulaResult(c, r);
        if (reads === '' && !filled && store.kind(c, r) === 'blank') continue;
        const shown = store.calcPreview?.has(id) ? store.calcPreview.get(id) : store.get(c, r);
        cells.push([name + '!' + columnName(c) + (r + 1), [reads === '' ? filled ? '(array)' : store.kind(c, r) : '=' + reads?.replaceAll('_xlfn.', '') + (store.dynamicAnchor(c, r) ? '#' : ''),
          String(shown), reads === '' && !filled ? '' : store.formulasStale ? 'stale' : store.calcWarnings?.get(id) ?? (store.formulaUnavailable(c, r) ? 'error' : 'ok')].join(' ')]);
      }
      return cells;
    })),
    // The formulas that have cells which another array wants too. A save keeps this.
    winners: () => w.sheets.flatMap(({name, store}) => (store.calculationAreas ?? []).filter(a => a.rival && !a.rival.possible)
      .map(a => `${name}!${columnName(a.firstColumn)}${a.firstRow + 1}`)).sort(),
    // The same, each with the formula that wants its cells.
    contests: () => w.sheets.flatMap(({name, store}) => (store.calculationAreas ?? []).filter(a => a.rival && !a.rival.possible)
      .map(a => [[a.firstColumn, a.firstRow], [a.rival.column, a.rival.row]].map(([c, r]) => `${name}!${columnName(c)}${r + 1}`))).sort(),
    // The formulas, and results of formulas, that an edit may not change, each with what is said of it.
    refusals: () => w.sheets.flatMap(({name, store}) => {
      const cells = [];
      for (let c = 0; c < store.columns.length; c++) for (let r = 0, rows = Math.max(store.columnUsedRows(c), ...store.cols[c]?.formula.keys() ?? []) + 1; r < rows; r++)
        if (!store.locked && store.readOnly(c, r) && !store.replaceable(c, r)) cells.push(`${name}!${columnName(c)}${r + 1}: ${store.protectedFormula(c, r)}`);
      return cells;
    }),
    // The empty cells that an array may still fill, by their addresses in `state`: no analysis takes one for a missing value.
    doubtful: () => new Set(w.sheets.flatMap(({name, store}) => {
      const cells = [];
      for (let c = 0; c < Math.max(12, store.columns.length + 2); c++) for (let r = 0; r < Math.max(24, store.columnUsedRows(c) + 2); r++)
        if (store.kind(c, r) === 'blank' && !store.formula(c, r) && !store.formulaResult(c, r) && store.blankInDoubt(c, r)) cells.push(name + '!' + columnName(c) + (r + 1));
      return cells;
    })),
    // The cell of the array formula that fills a cell, by their addresses in `state`, as things stand now; the cell itself where none does.
    anchor: () => {
      const areas = new Map(w.sheets.map(({name, store}) => [name, (store.calculationAreas ?? []).map(a => ({...a}))]));
      return id => {
        const [, name, letters, row] = /^(.*)!([A-Z]+)(\d+)$/.exec(id), c = columnNumber(letters) - 1, r = row - 1;
        const a = areas.get(name)?.find(a => a.firstColumn <= c && c <= a.lastColumn && a.firstRow <= r && r <= a.lastRow);
        return a ? `${name}!${columnName(a.firstColumn)}${a.firstRow + 1}` : id;
      };
    },
    // Whether a cell, by its address in `state`, may turn on the order in which things were entered: cells that two arrays want, blanks that an
    // array without room may fill, a formula that reads itself, and whatever reads one of those. What an array of unknown size could reach turns on
    // nothing but what is entered, whatever others fill there; but where results are on hold, which a save leaves out, such an array may fill other
    // cells when the workbook is opened again. Followed from the formulas as they read here, apart from the engine. {held: true}: only the cells that an array on hold and another one both want, those that an array without room
    // wants whose size comes from a result on hold, and what reads them.
    orderly({held = false} = {}) {
      const span = a => [a.firstColumn, a.firstRow, a.lastColumn, a.lastRow], onHold = (s, column, row) => calc.holds.held.some(h => h[0] === s && h[1] === column && h[2] === row);
      const meets = (list, [left, top, right, bottom]) => list?.some(a => a[0] <= right && a[2] >= left && a[1] <= bottom && a[3] >= top);
      const open = w.sheets.map(({store}, s) => {
        const contested = (store.calculationAreas ?? []).filter(a => a.rival && !a.rival.possible && (!held || onHold(s, a.firstColumn, a.firstRow) || onHold(s, a.rival.column, a.rival.row))).map(span);
        return [...contested, ...(store.calculationRooms ?? []).filter(a => held ? a.known && meets(contested, span(a)) : a.known || calc.holds?.held.length > 0).map(span)];
      });
      // Whatever reads a cell of these areas, directly or through others, is added to them.
      const follow = areas => {
        const met = new Set();
        for (let more = true; more;) {
          more = false;
          for (const f of formulas) if (!met.has(f) && f.reads.some(([s, ...area]) => meets(areas[s], area))) { met.add(f); more = true; areas[f.s].push(f.area); }
        }
        return areas;
      };
      const place = name => w.sheets.findIndex(s => s.name.toUpperCase() === name.toUpperCase()), formulas = [];
      w.sheets.forEach(({store}, s) => store.cols.forEach((column, c) => { for (const r of column?.formula.keys() ?? []) {
        const text = store.formulaNow(c, r), a = store.calculationAreas?.find(a => a.firstColumn === c && a.firstRow === r), reads = [];
        if (!text) continue;
        if (!held && /^#(SPILL|CIRCULAR)!$/.test(store.calcPreview?.get(c + ',' + r) ?? store.get(c, r))) open[s].push([c, r, c, r]);
        const plain = text.replace(/"[^"]*"/g, '""'), sheet = name => name ? place(name.replace(/^'|'$/g, '').replaceAll("''", "'")) : s, sorted = list => list.map(Number).sort((a, b) => a - b);
        for (const [, name, x1, y1, x2 = x1, y2 = y1] of plain.matchAll(/(?:('(?:[^']|'')+'|[^\s'"()+\-*/^&=<>,;{}!%:]+)!)?(?<![\w.])\$?([A-Z]{1,3})\$?(\d+)(?::\$?([A-Z]{1,3})\$?(\d+))?(?![\w.(!])/g)) {
          const [left, right] = sorted([x1, x2].map(columnNumber)), [top, bottom] = sorted([y1, y2]);
          reads.push([sheet(name), left - 1, top - 1, right - 1, bottom - 1]);
        }
        for (const [, name, x1, x2, y1, y2] of plain.matchAll(/(?:('(?:[^']|'')+'|[^\s'"()+\-*/^&=<>,;{}!%:]+)!)?(?<![\w.$])(?:\$?([A-Z]{1,3}):\$?([A-Z]{1,3})|\$?(\d+):\$?(\d+))(?![\w.(!])/g)) {
          const [left, right] = x1 ? sorted([x1, x2].map(columnNumber)) : [1, 1 / 0], [top, bottom] = x1 ? [1, 1 / 0] : sorted([y1, y2]);
          reads.push([sheet(name), left - 1, top - 1, right - 1, bottom - 1]);
        }
        if (/\b(INDIRECT|OFFSET)\(/.test(plain)) w.sheets.forEach((_, n) => reads.push([n, 0, 0, 1 / 0, 1 / 0]));   // any cell
        formulas.push({s, area: a ? [a.firstColumn, a.firstRow, a.lastColumn, a.lastRow] : [c, r, c, r], reads});
      } }));
      if (held) {
        const behind = follow(w.sheets.map((_, s) => formulas.filter(f => f.s === s && onHold(s, f.area[0], f.area[1])).map(f => f.area)));
        w.sheets.forEach(({store}, s) => open[s].push(...(store.calculationRooms ?? []).filter(a => a.known && meets(behind[s], [a.column, a.firstRow, a.column, a.firstRow])).map(span)));
      }
      follow(open);
      return id => { const [, name, letters, row] = /^(.*)!([A-Z]+)(\d+)$/.exec(id), c = columnNumber(letters) - 1; return !!meets(open[place(name)], [c, row - 1, c, row - 1]); };
    },
  });
}
// `open` for the two of them, {open: orderly(), anchor: anchor()} each. A ring may come to rest in one of them only, and its array then fills cells
// there that are empty in the other.
export const inEither = (a, b) => id => a.open(id) || b.open(id) || a.open(b.anchor(id)) || b.open(a.anchor(id));
// The winners in `a`, {contests: contests(), state: state()}, but for contests of an array that reads its own results in `b` (#CIRCULAR!): there it has
// no cells and wants none, and no file can say so. Opened again, the first to be worked out has them. Nothing in such a ring is for use, either way.
export const winnersBeside = (a, b) => a.contests.filter(pair => !pair.some(id => / #CIRCULAR! /.test(b.state[id] ?? ''))).map(([id]) => id);
// Where two states of a workbook differ, line by line. What was entered is the same in both, and so is every result and whether it is for use.
// Only for a cell that may turn on the order of the entries (`open`) one of the two may hold the result back, and those held back in both may differ:
// a result that is for use in one of them is the result in the other, or a ring or an array without room stands there. An array on hold keeps the range
// that the file gave it until the workbook is saved: in the cells that it and another array want (`kept`), either of the two may hold back what is for use in the other.
// A cell that an array fills in one of them may be empty in the other only where it is refused there (`doubtful`, of each of the two).
export function differences(actual, expected, spelled = text => text, open = () => false, kept = () => false, doubtful = []) {
  const parts = text => /^(=.*|\(array\)) (.*?) (\S+)$/.exec(text ?? '') ?? [], entered = text => parts(text)[1]?.replace('(array)', '') ?? text ?? '', lines = [];
  const alike = (a, b, kept) => {
    const [, x, shown, standing] = parts(a), [, y, other, stands] = parts(b);
    if (!x && !y || spelled(entered(a)) !== spelled(entered(b))) return false;
    return standing !== 'ok' && stands !== 'ok' || shown === other || standing !== stands && (kept || /^#(SPILL|CIRCULAR)!$/.test(standing === 'ok' ? other : shown));
  };
  for (const id of new Set([...Object.keys(actual), ...Object.keys(expected)])) {
    const a = actual[id], b = expected[id];
    if (a !== undefined && b !== undefined && spelled(a) === spelled(b) || (open(id) || kept(id)) && alike(a, b, kept(id))) continue;
    if (open(id) && (a === undefined ? b : b === undefined ? a : '').startsWith('(array)') && doubtful[a === undefined ? 0 : 1]?.has(id)) continue;
    if (a !== undefined) lines.push(`+ ${id} ${a}`);
    if (b !== undefined) lines.push(`- ${id} ${b}`);
  }
  return lines;
}
// A workbook of these worksheets, {name, cells: {A1: value}}, as a text file or an R file gives it; `=` begins a formula.
export const cellsOf = cells => Object.entries(cells).map(([address, value]) => {
  const [, letters, row] = /^([A-Z]+)(\d+)$/.exec(address), formula = typeof value === 'string' && value.startsWith('=') ? value : undefined;
  return {col: [...letters].reduce((n, x) => n * 26 + x.charCodeAt(0) - 64, 0) - 1, row: row - 1, text: formula ? '' : String(value), kind: formula ? 'blank' : typeof value === 'number' ? 'number' : 'text', ...(formula ? {formula} : {})};
});
export const loose = (name, sheets, more = {}) => ({name, formulaCount: 0, sheets: sheets.map(s => ({name: s.name, rows: 20, columns: 8, headerRow: false, ...s.more, cells: cellsOf(s.cells)})), ...more});
// An Excel workbook with these worksheets, opened.
export async function excel(sheets) {
  const path = join(work, ++files + '.xlsx');
  await host({action: 'save', path, sheets: sheets.map(({name, cells}) => ({name, cells: cellsOf(cells)}))});
  return page(await host({action: 'open', path, region: UK}));
}
// What a file holds, as the reader gives it: the formulas by their cells.
export const fileFormulas = opened => Object.fromEntries(opened.sheets.flatMap((s, i) => s.cells.filter(x => x.formula).map(x => [(i ? s.name + '!' : '') + String.fromCharCode(65 + x.col) + (x.row + 1), x.formula])));

// An Excel workbook with what Excel saved for its formulas, right or wrong, as Excel itself writes it: {A1: 2, B1: ['A1*3', 901],
// C1: ['SEQUENCE(A1)', 901, 'C1:C4'], C2: 2}. The third part is the range of a dynamic array formula. A fourth one is the cell's number
// format: a code, or the number of one of Excel's own. Beside `cells`, `columns` and `rows` give whole columns and rows a format:
// {columns: {B: 'yyyy-mm-dd'}, rows: {4: '0%'}}. {shared: {'D1:E2': 'A1*2'}} is a formula that the cells share, which the file holds
// once, as it reads in the first of them; without results. `names` are the workbook's own: {rate: 'Data!$A$1'}.
export async function excelWithResults(sheets, names = {}, {date1904 = false} = {}) {
  const escape = text => String(text).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
  const main = 'http://schemas.openxmlformats.org/spreadsheetml/2006/main', office = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships',
    types = 'application/vnd.openxmlformats-officedocument.spreadsheetml.', head = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>\n';
  const value = v => typeof v === 'number' ? ['', `<v>${v}</v>`] : v === undefined ? ['', ''] : /^#/.test(v) ? [' t="e"', `<v>${escape(v)}</v>`] : [' t="str"', `<v>${escape(v)}</v>`];
  const formats = new Map([[0, 0]]), styled = format => { if (!formats.has(format)) formats.set(format, formats.size); return ` s="${formats.get(format)}"`; };
  const part = ({cells, columns = {}, rows: whole = {}, shared = {}}) => {
    const rows = new Map(Object.keys(whole).map(row => [+row, []]));
    Object.entries(shared).forEach(([range, formula], si) => {
      const [, left, top, right, bottom] = /^([A-Z]+)(\d+):([A-Z]+)(\d+)$/.exec(range);
      for (let row = +top; row <= +bottom; row++) for (let c = columnNumber(left); c <= columnNumber(right); c++) {
        if (!rows.has(row)) rows.set(row, []);
        const letters = columnName(c - 1), first = letters + row === left + top;
        rows.get(row).push([letters.padStart(3), `<c r="${letters}${row}"><f t="shared"${first ? ` ref="${range}"` : ''} si="${si}">${first ? escape(formula) : ''}</f></c>`]);
      }
    });
    for (const [address, content] of Object.entries(cells)) {
      const [, letters, row] = /^([A-Z]+)(\d+)$/.exec(address), [formula, saved, range, format] = Array.isArray(content) ? content : [undefined, content];
      const [kind, result] = value(saved), f = formula === undefined ? '' : `<f${range ? ` t="array" ref="${range}"` : ''}>${escape(formula)}</f>`;
      if (!rows.has(+row)) rows.set(+row, []);
      rows.get(+row).push([letters.padStart(3), `<c r="${address}"${format ? styled(format) : ''}${kind}${range ? ' cm="1"' : ''}>${f}${result}</c>`]);
    }
    const cols = Object.entries(columns).map(([letters, format]) => {
      const at = columnNumber(letters);
      return `<col min="${at}" max="${at}" width="10" style="${/\d+/.exec(styled(format))[0]}"/>`;
    }).join('');
    return head + `<worksheet xmlns="${main}">${cols && `<cols>${cols}</cols>`}<sheetData>` + [...rows].sort((a, b) => a[0] - b[0]).map(([row, list]) =>
      `<row r="${row}"${whole[row] ? styled(whole[row]) + ' customFormat="1"' : ''}>${list.sort((a, b) => a[0] < b[0] ? -1 : 1).map(x => x[1]).join('')}</row>`).join('') + '</sheetData></worksheet>';
  };
  const parts = {
    '[Content_Types].xml': head + `<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="${types}sheet.main+xml"/>` +
      sheets.map((_, i) => `<Override PartName="/xl/worksheets/sheet${i + 1}.xml" ContentType="${types}worksheet+xml"/>`).join('') + `<Override PartName="/xl/metadata.xml" ContentType="${types}sheetMetadata+xml"/></Types>`,
    '_rels/.rels': head + `<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="${office}/officeDocument" Target="xl/workbook.xml"/></Relationships>`,
    'xl/workbook.xml': head + `<workbook xmlns="${main}" xmlns:r="${office}">` + (date1904 ? '<workbookPr date1904="1"/>' : '') +
      '<sheets>' + sheets.map(({name}, i) => `<sheet name="${escape(name)}" sheetId="${i + 1}" r:id="rId${i + 1}"/>`).join('') + '</sheets>' +
      (Object.keys(names).length ? '<definedNames>' + Object.entries(names).map(([name, text]) => `<definedName name="${escape(name)}">${escape(text)}</definedName>`).join('') + '</definedNames>' : '') + '</workbook>',
    'xl/_rels/workbook.xml.rels': head + '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">' + sheets.map((_, i) => `<Relationship Id="rId${i + 1}" Type="${office}/worksheet" Target="worksheets/sheet${i + 1}.xml"/>`).join('') +
      `<Relationship Id="rId${sheets.length + 1}" Type="${office}/sheetMetadata" Target="metadata.xml"/></Relationships>`,
    'xl/metadata.xml': head + `<metadata xmlns="${main}" xmlns:xda="http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray"><metadataTypes count="1"><metadataType name="XLDAPR" minSupportedVersion="120000" copy="1" pasteAll="1" pasteValues="1" merge="1" splitFirst="1" rowColShift="1" clearFormats="1" clearComments="1" assign="1" coerce="1" cellMeta="1"/></metadataTypes><futureMetadata name="XLDAPR" count="1"><bk><extLst><ext uri="{bdbb8cdc-fa1e-496e-a857-3c3f30c029c3}"><xda:dynamicArrayProperties fDynamic="1" fCollapsed="0"/></ext></extLst></bk></futureMetadata><cellMetadata count="1"><bk><rc t="1" v="0"/></bk></cellMetadata></metadata>`,
    ...Object.fromEntries(sheets.map((sheet, i) => [`xl/worksheets/sheet${i + 1}.xml`, part(sheet)])),
  };
  if (formats.size > 1) {
    const id = (format, i) => typeof format === 'number' ? format : 164 + i, codes = [...formats.keys()];
    parts['xl/styles.xml'] = head + `<styleSheet xmlns="${main}"><numFmts>` + codes.map((code, i) => typeof code === 'number' ? '' : `<numFmt numFmtId="${id(code, i)}" formatCode="${escape(code)}"/>`).join('') +
      '</numFmts><fonts count="1"><font><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills>' +
      '<borders count="1"><border/></borders><cellStyleXfs count="1"><xf numFmtId="0"/></cellStyleXfs><cellXfs>' + codes.map((code, i) => `<xf numFmtId="${id(code, i)}" xfId="0" applyNumberFormat="1"/>`).join('') + '</cellXfs></styleSheet>';
    parts['[Content_Types].xml'] = parts['[Content_Types].xml'].replace('</Types>', `<Override PartName="/xl/styles.xml" ContentType="${types}styles+xml"/></Types>`);
    parts['xl/_rels/workbook.xml.rels'] = parts['xl/_rels/workbook.xml.rels'].replace('</Relationships>', `<Relationship Id="rId${sheets.length + 2}" Type="${office}/styles" Target="styles.xml"/></Relationships>`);
  }
  const path = join(work, ++files + '.xlsx');
  writeFileSync(path, zip(parts));
  return host({action: 'open', path, region: UK});
}
// A ZIP file of these texts, not compressed.
function zip(parts) {
  const crc = bytes => { let c = -1; for (const b of bytes) { c ^= b; for (let k = 0; k < 8; k++) c = c & 1 ? c >>> 1 ^ 0xEDB88320 : c >>> 1; } return (c ^ -1) >>> 0; };
  const local = [], central = [];
  let offset = 0;
  for (const [name, text] of Object.entries(parts)) {
    const file = Buffer.from(name), bytes = Buffer.from(text), common = Buffer.alloc(26);
    common.writeUInt16LE(20, 0); common.writeUInt16LE(0x21, 8); common.writeUInt32LE(crc(bytes), 10);
    common.writeUInt32LE(bytes.length, 14); common.writeUInt32LE(bytes.length, 18); common.writeUInt16LE(file.length, 22);
    const entry = Buffer.alloc(16); entry.writeUInt32LE(offset, 12);
    local.push(Buffer.from('PK\x03\x04', 'latin1'), common, file, bytes);
    central.push(Buffer.from('PK\x01\x02\x14\x00', 'latin1'), common, entry.subarray(2), file);
    offset += 30 + file.length + bytes.length;
  }
  const list = Buffer.concat(central), end = Buffer.alloc(18), count = Object.keys(parts).length;
  end.writeUInt16LE(count, 4); end.writeUInt16LE(count, 6); end.writeUInt32LE(list.length, 8); end.writeUInt32LE(offset, 12);
  return Buffer.concat([...local, list, Buffer.from('PK\x05\x06', 'latin1'), end]);
}
