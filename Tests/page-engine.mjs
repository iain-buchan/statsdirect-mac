// What the page and the engine do together, for tests: the page's own code reads a worksheet, the operation runs in the engine, and the
// page's own code writes the results into the worksheet.
import {spawn} from 'node:child_process';
import {createInterface} from 'node:readline';
import {columnValues, readRevision} from '../Grid/analysis-source.mjs';
import {worksheetInputFrom, worksheetSliceInput} from '../Grid/operation-data.mjs';
import {GridStore} from '../Grid/store.mjs';
import {planWriteBack} from '../Grid/write-back.mjs';

export function connect(driver, library) {
  const engine = spawn(driver, [library], {stdio: ['pipe', 'pipe', 'inherit']}), answers = createInterface({input: engine.stdout})[Symbol.asyncIterator]();
  async function request(body) { engine.stdin.write(JSON.stringify(body) + '\n'); return JSON.parse((await answers.next()).value); }
  // The answers are given by the names of the questions, those of a form by the names of its fields; other questions take what they propose.
  // `after`: the finished analysis that this one goes on from.
  async function run(operation, given = {}, after) {
    const id = crypto.randomUUID();
    await request({action: 'start', id, operation, ...(after ? {parent: after.id} : {})});
    for (;;) {
      const state = await request({action: 'poll', id}), prompt = state.prompt;
      if (state.state === 'complete') return {...state, id};
      if (state.state === 'running') { await new Promise(done => setTimeout(done, 3)); continue; }
      if (state.state !== 'input' || prompt.error) throw new Error(state.error ?? prompt.error);
      const value = prompt.name in given ? given[prompt.name] : prompt.fields ? Object.fromEntries(prompt.fields.map(f => [f.name, given[f.name] ?? f.defaultValue])) :
        prompt.kind === 'options' ? Object.fromEntries(prompt.options.map(o => [o.value, given[o.value] ?? o.selected])) :
        prompt.options && !('defaultValue' in prompt) ? prompt.options[0].value : prompt.defaultValue ?? (prompt.skip ? {skip: true} : undefined);
      if (value === undefined) throw new Error('No answer to ' + prompt.name);
      await request({action: 'answer', id, token: state.token, value});
    }
  }
  return {run, end: () => engine.stdin.end()};
}
// A workbook of one worksheet with these columns: a number, a text, null for a blank cell, or {formula, value}.
export function workbook(columns, {headerRow = true, hiddenSpans = [], mergedRegions = []} = {}) {
  const store = new GridStore();
  Object.assign(store, {excelRows: true, headerRow, hiddenSpans, formulaAuthoring: true, protectedFormulaCells: new Set()});
  store.setLoaded(columns.flatMap((column, col) => column.map((given, row) => {
    const {formula, value = given} = given?.formula ? given : {};
    return {col, row, text: value === null ? '' : String(value), kind: value === null ? 'blank' : typeof value === 'number' ? 'number' : 'text', ...(formula ? {formula} : {})};
  })).filter(cell => cell.kind !== 'blank' || cell.formula));
  store.growColumns(columns.length);
  store.mergedRegions = mergedRegions;
  return {name: 'Book', contentRevision: 0, sheets: [{name: 'Sheet1', store}]};
}
// The first `last` cells of a column: texts in quotation marks, "." for a blank cell, formulas with "="; `cells` has them in one line.
export function column(book, c, last = 12) {
  const {store} = book.sheets[0];
  return Array.from({length: last}, (_, r) => store.formula(c, r) ? '=' + store.formula(c, r) : {blank: '.', text: `'${store.get(c, r)}'`}[store.kind(c, r)] ?? store.get(c, r));
}
export const cells = (book, c, last) => column(book, c, last).join(' ');
// The answer to a question for data. `areas`: one rectangle {columns, first, last} (rows from 1), or a list of separate ranges [{column, firstRow, lastRow}].
// `reads`: how the question reads its columns, for ranges that the form lines up (operation-data.mjs worksheetSliceInput), and `matchedRows`
// the rows {first, last} of the selection that they go with.
export function selected(book, areas, mode, reads, matchedRows) {
  const sheet = book.sheets[0], {store} = sheet, separate = Array.isArray(areas);
  const slices = separate && areas.map(a => ({...a, heading: 'sheet'})), revision = readRevision(book, sheet), prompt = {supportsSlices: true, minColumns: 1, maxColumns: 200, mode: reads, matchedRows};
  const wanted = {sheet: 0, sheetName: 'Sheet1', ...(mode ? {mode} : {}), ...(separate ? worksheetSliceInput({lazy: true, sheet: 0, sheetName: 'Sheet1', revision}, slices, prompt).request : areas)};
  const pending = {request: wanted, source: 'Book / Sheet1', workbook: 'Book', hasTitle: store.headerRow && areas.first === 2, ...(store.hiddenSpans.length ? {hiddenSpans: store.hiddenSpans} : {})};
  const {worksheetWriteTarget: target, ...data} = worksheetInputFrom(pending, columnValues(book, 0, wanted));
  return {data, target};
}
// Writes the results into the worksheet, where the operation proposes or at `placement`.
export function put(book, frames, {data, target}, placement = frames[0].placement) {
  const {store} = book.sheets[0], plan = planWriteBack(store, frames, placement, target ? {columns: target.columns} : data.range, {startAtTop: !!target});
  if (plan.edits.length) store.apply(plan.edits, Math.max(store.rows, plan.rows), Math.max(store.columns.length, plan.cols), plan.inserts, null, false, plan.taking);
  return plan;
}
export const rows = (columns, first, last) => ({columns, first, last});
