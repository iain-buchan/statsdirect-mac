// formula-readers.mjs DRIVER [ENGINE] : every reader of a worksheet selection beside the others and the cells themselves (worksheet-readers.mjs),
// over random worksheets with array formulas that are on hold, for viewing only, without room, in one another's way or right. In each state of the
// calculation all of them give the same data for a selection, or all refuse it. What is given for selected cells while results are on hold is what
// the same cells show once those results are taken, also where it is for viewing only from then on; an array that is found to have no room then leaves
// its cells empty. A form that looked the worksheet up before is refused then, or gives what a new look gives. WALK: the first seed, WALKS: how many
// worksheets. A fault names the seed.
import assert from 'node:assert/strict';
import test from 'node:test';
import {page, excelWithResults, loose} from './formula-page.mjs';
import {disagreement, onScreen, readings, texts} from './worksheet-readers.mjs';
import {columnName} from '../Grid/store.mjs';
import {hiddenAxes} from '../Grid/analysis-visibility.mjs';
import {analysisMetadata, checkColumnData, columnValues, pickedGroupRanges, readRevision} from '../Grid/analysis-source.mjs';
import {worksheetInput, worksheetRows} from '../Grid/operation-data.mjs';
import {selectionFingerprint} from '../Grid/ai-selection.mjs';
import {worksheetRImport} from '../Grid/worksheet-r.mjs';
import {worksheetPrintHTML} from '../Grid/printing.mjs';
import {rDataTables} from '../Grid/r-data.mjs';
import {propensitySheet} from '../Grid/propensity-sheet.mjs';
import {tutorData, tutorInfo, worksheetAIData} from '../Grid/tutor-data.mjs';

const {WALK = 1, WALKS = 240} = process.env, HEIGHT = 12;
const random = seed => () => { seed = seed + 0x6D2B79F5 | 0; let t = Math.imul(seed ^ seed >>> 15, 1 | seed); t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t; return ((t ^ t >>> 14) >>> 0) / 4294967296; };
const at = (c, r) => columnName(c) + (r + 1), span = (from, to) => Array.from({length: Math.max(0, to - from + 1)}, (_, i) => from + i);
const dice = next => { const up = n => Math.floor(next() * n); return {up, pick: list => list[up(list.length)], often: share => next() < share}; };

// One to three array formulas with their results as the file has them, right or wrong, numbers around them, and a few formulas of one cell.
// H1 and H2 hold the sizes of some of the arrays, or H2 and H3 below headings, of which one may be missing.
function worksheet(next) {
  const {up, pick, often} = dice(next), headings = often(0.3), top = +headings, high = 'H' + (top + 1), wide = 'H' + (top + 2);
  const sizes = {[high]: 1 + up(4), [wide]: 1 + up(3)}, cells = {...sizes}, taken = new Set();
  if (headings) for (const c of span(0, 6)) { taken.add(at(c, 0)); if (often(0.95)) cells[at(c, 0)] = 'Item ' + columnName(c); }
  for (let k = 1 + up(3); k-- > 0;) {
    const c = up(5), r = top + up(8), rows = 1 + up(4), columns = 1 + up(3), size = pick([`${rows},${columns}`, `${rows},${columns}`, `${high},${columns}`, `${rows},${wide}`, `${high},${wide}`]);
    const [down, across] = size.split(',').map(x => sizes[x] ?? +x), [n, m] = often(0.4) ? [down, across] : [1 + up(4), 1 + up(3)];
    const area = span(r, r + n - 1).flatMap(y => span(c, c + m - 1).map(x => at(x, y)));
    if (c + m > 7 || area.some(id => taken.has(id))) continue;
    const start = 1 + up(9), right = often(0.8), viewing = often(0.2) ? '*CODE("A")/65' : '';
    for (const y of span(0, n - 1)) for (const x of span(0, m - 1)) { taken.add(at(c + x, r + y)); cells[at(c + x, r + y)] = start + y * across + x + (right ? 0 : 5); }
    cells[at(c, r)] = [`_xlfn.SEQUENCE(${size},${start})${viewing}`, cells[at(c, r)], `${at(c, r)}:${at(c + m - 1, r + n - 1)}`];
  }
  for (let c = 0; c < 7; c++) for (let r = 0, share = pick([0.15, 0.5, 0.9]), end = up(HEIGHT) + 1; r < end; r++) if (!taken.has(at(c, r)) && often(share)) {
    const value = 1 + up(99), read = at(up(7), up(HEIGHT));
    cells[at(c, r)] = often(0.06) ? [`N(${read})*0+${value}`, often(0.5) ? value : value + 1] : value;
  }
  return {headings, sheets: [{name: 'Data', cells}]};
}
function selection(next) {
  const {up, often} = dice(next), x = up(7), y = up(HEIGHT);
  if (often(0.6)) return {range: {x, y, width: 1 + up(Math.min(3, 7 - x)), height: 1 + up(HEIGHT)}};
  if (often(0.6)) return {columns: [...new Set([x, ...often(0.6) ? [often(0.6) ? x + 1 : up(7)] : []])].sort((a, b) => a - b)};
  return often(0.8) ? {rows: span(y, y + up(3))} : {all: true};
}

// Small worksheets, each of which some readers once took otherwise than the rest. `view` makes an array one for viewing only once its results are
// taken. After the cells: what is done, the selection, and the data that every reader gives, or null where all refuse it.
// Where an unselected array on hold could extend the selection, the final item gives the data after review.
const view = '*CODE("A")/65', sequence = size => `_xlfn.SEQUENCE(${size})`, held = p => p.calc.accept(p.calc.state.generation), hide = (command, ...where) => p => p.run(command, ...where);
const stop = p => p.run('insertCells', 9, 25, 1, 1, {direction: 'down'});
const smaller = {H2: 1, D3: [sequence('2,H2,6') + view, 6, 'D3:D4'], D4: 7, D5: [sequence('2,H2,4') + view, 4, 'D5:F8'], E2: 42};
const across = {H1: 3, A8: [sequence('1,H1,1'), 1, 'A8:C8'], B8: 2, C8: 3, C3: 84}, below = {H2: 2, E4: [sequence('4,2,4'), 9, 'E4:E7'], F3: 22};
const corner = {C1: [sequence('H1,2,3'), 3, 'C1:E2'], F8: 59};
const SMALL = [
  ['a column that an array filled in the file and leaves empty here', smaller, [held], {columns: [4]}, [['42']]],
  ['the same with a row hidden', smaller, [hide('hideRows', 0, 7, 1, 1), held], {columns: [4]}, [['42']]],
  ['a column beside two such arrays', {H1: 2, H2: 2, E7: [sequence('H1,H2,9') + view, 9, 'E7:G10'], E4: [sequence('H1,H2,8') + view, 8, 'E4:F5'], F4: 9, E5: 10, F5: 11, G3: 61}, [held], {columns: [6]}, [['61']]],
  ['two columns of which one is empty now', {H2: 1, E5: [sequence('H1,1,6'), 6, 'E5:G6'], E3: [sequence('2,H2,3') + view, 3, 'E3:E4'], E4: 4}, [held], {columns: [6, 7]}, [[''], ['1']]],
  ['whole rows beside an array that is smaller now', {H2: 3, H3: 3, B8: [sequence('H2,2,8'), 8, 'B8:D9'], D3: [sequence('H2,H3,3') + view, 3, 'D3:F5'], E3: 4, F3: 5, D4: 6, E4: 7, F4: 8, D5: 9, E5: 10, F5: 11}, [held], {rows: [7, 8]}, [['8', '10'], ['9', '11']]],
  ['a column whose top an array may fill', {E10: 6, D1: [sequence('H1,1,2') + view, 7, 'D1:F1']}, [held], {columns: [4]}, null],
  ['a column that ends above the array beside it', {D6: [sequence('3,H3,4'), 4, 'D6:D8'], E3: 13}, [], {columns: [4]}, null, [['13']]],
  ['a column that ends above the hidden rows', {B4: [sequence('H1,1,6'), 11, 'B4:B7'], C8: 7, C3: 68}, [hide('hideRows', 0, 6, 1, 2)], {columns: [2]}, null, [['68']]],
  ['a column that ends above a cell that its array has given up', {H3: 2, E2: [sequence('1,H3,8'), 8, 'E2:G4'], F2: 9, G2: 10, E3: 10, F3: 11, G3: 12, E4: 12, F4: 13, G4: 14, A4: [sequence('3,2,1') + view, 1, 'A4:B6'], B4: 2, A5: 3, B5: 4, A6: 5, B6: 6, E7: 8},
    [hide('hideRows', 0, 5, 1, 2), held], {columns: [4]}, [['8']]],
  ['two columns that end above a hidden row', {A3: [sequence('1,3,6'), 11, 'A3:A6'], B7: 65, C2: 3}, [hide('hideRows', 0, 6, 1, 1)], {columns: [1, 2]}, null, [['', '7'], ['3', '8']]],
  ['a column while the calculation has stopped', across, [stop], {columns: [2]}, null],
  ['two columns while it has stopped', {H1: 4, D1: [sequence('4,3,5'), 5, 'D1:D1'], A1: 30, B7: 80}, [stop], {columns: [3, 4]}, null],
  ['whole rows to the right of an array', corner, [], {rows: [6, 7]}, null],
  ['whole rows beside an array', {D4: [sequence('2,1,7'), 7, 'D4:D4'], C12: 29}, [], {rows: [11, 12]}, null, [['29']]],
  ['whole rows with an empty column before the last', {B1: [sequence('H1,1,7') + view, 7, 'B1:B3'], D5: 56}, [hide('hideColumns', 1, 0, 1, 1)], {rows: [4]}, null],
  ['selected cells below the last value', below, [], {range: {x: 5, y: 2, width: 2, height: 5}}, null],
  ['the same cells without those below it', below, [], {range: {x: 5, y: 2, width: 2, height: 1}}, [['22'], ['']]],
  ['selected cells that an array without room wants', {B5: [sequence('3,3,8'), 8, 'B5:B5'], B6: 6, E9: 85}, [held], {range: {x: 2, y: 5, width: 3, height: 12}}, null],
  ['selected cells with hidden rows among them', {C3: [sequence('3,2,8'), 8, 'C3:E5'], F2: 32}, [hide('hideRows', 0, 2, 1, 3), stop], {range: {x: 4, y: 0, width: 2, height: 5}}, [[''], ['32']]],
  ['selected cells with their heading', {E1: 'Item E', C6: [sequence('2,2,3'), 3, 'C6:D7'], E3: 28}, [stop], {range: {x: 4, y: 0, width: 1, height: 3}}, [['28']]],
];
test('small worksheets on which readers once disagreed', async () => {
  for (const [what, cells, steps, choice, expected, accepted] of SMALL) {
    const p = page(await excelWithResults([{name: 'Data', cells}]));
    p.w.sheets[0].store.headerRow = !!cells.E1; await p.settled();
    for (const step of steps) { await step(p); await p.settled(); }
    const found = readings(p, choice);
    assert.equal(disagreement(found, choice), '', what);
    assert.deepEqual(typeof found.cells === 'string' ? null : found.cells, expected, what + ': ' + found.cells);
    assert.ok(Object.keys(found).length > 3, what);
    if (accepted) {
      assert.equal(p.calc.state.status, 'review', what);
      assert.ok(held(p));
      await p.settled();
      const after = readings(p, choice);
      assert.equal(disagreement(after, choice), '', what);
      assert.deepEqual(after.cells, accepted, what);
    }
  }
});

// An unselected, visible array can change the end of an entire measurement column. The cached cells
// stop at row 4. The local array would give the pair another three or four observations.
test('whole columns wait for review of a neighbouring array, explicit rows above it remain usable', async () => {
  const columns = [1, 2], whole = {columns}, start = [['3', '4', '5'], ['6', '8', '10']];
  const fixed = {range: {x: 1, y: 1, width: 2, height: 3}}, extended = {range: {...fixed.range, height: 7}};
  const groups = p => pickedGroupRanges(p.w, 0, {columns, revision: readRevision(p.w, p.w.sheets[0])});
  function check(p, choice, expected) {
    const found = readings(p, choice);
    assert.equal(disagreement(found, choice), '');
    for (const route of ['analysis', 'two samples', 'plot', 'R data frame', 'R list', 'summary', 'Tutor', 'AI Assist'])
      assert.equal(typeof found[route], expected ? 'object' : 'string', route);
    if (expected) assert.deepEqual(found.cells, expected);
  }
  for (const [anchor, added] of [
    [[sequence('4,3,1,1'), 901, 'A5:A5'], [['2','5','8','11'], ['3','6','9','12']]],
    [[sequence('F5,F5,F5,1'), 1, 'A5:A5'], [['4','7','10'], ['5','8','11']]],
  ]) {
    const cells = {B1:'Before', C1:'After', B2:3, B3:4, B4:5, C2:6, C3:8, C4:10, A5:anchor, F5:3, G1:'Other', G2:13, G3:9};
    const initial = page(await excelWithResults([{name: 'Data', cells}]));
    await initial.settled();
    for (const p of [initial, page((await initial.save()).opened)]) {
      await p.settled();
      p.w.sheets[0].store.headerRow = true;
      assert.equal(p.calc.state.status, 'review');
      check(p, whole); check(p, extended); check(p, fixed, start);
      assert.throws(() => groups(p), /on hold/);
      // F5 is a literal between the array and column G.
      assert.deepEqual(readings(p, {columns: [6]}).analysis, [['13', '9']]);
      const source = analysisMetadata(p.w, 0, whole), {first,last} = worksheetRows(source, source.selection);
      const {request} = worksheetInput(source, source.selection, first, last);
      const old = () => checkColumnData(columnValues(p.w, 0, request));
      assert.throws(old);
      assert.ok(held(p));
      check(p, whole); check(p, fixed, start);
      await p.settled();
      check(p, whole, start.map((col,i) => col.concat(added[i])));
      assert.deepEqual(groups(p).map(g => g.lastRow), columns.map(() => 4 + added[0].length));
      assert.throws(old);
    }
  }
});

test('every reader of a selection gives the same data or refuses it, in every state of the calculation', {timeout: 300000}, async () => {
  const seen = {}, count = name => { seen[name] = (seen[name] ?? 0) + 1; };
  for (const seed of span(+WALK, +WALK + +WALKS - 1)) {
    const next = random(seed), {up, pick, often} = dice(next), {headings, sheets} = worksheet(next), choices = Array.from({length: 8}, () => selection(next));
    const p = page(await excelWithResults(sheets)), {w} = p, {store} = w.sheets[0], done = [];
    store.headerRow = headings;
    await p.settled();
    if (headings) done.push('headings');
    if (often(0.3)) { const r = up(HEIGHT); await p.run('hideRows', 0, r, 1, 1 + up(3)); done.push('rows hidden from ' + (r + 1)); }
    if (often(0.15)) { const c = up(7); await p.run('hideColumns', c, 0, 1, 1); done.push('column hidden: ' + columnName(c)); }
    const fault = (choice, text) => assert.fail(`seed ${seed}, ${done.join(', ') || 'opened'}, ${JSON.stringify(choice)}: ${text}\n${JSON.stringify(sheets[0].cells)}`);
    const all = state => choices.map(choice => {
      const found = readings(p, choice), wrong = disagreement(found, choice);
      if (wrong) fault(choice, `the cells: ${JSON.stringify(found.cells) ?? 'nothing'}; ${wrong}`);
      count(state + (typeof found.cells === 'string' ? ', refused' : ', given'));
      return found;
    });
    for (const step of pick([['take', 'edit', 'stop'], ['edit', 'take', 'stop'], ['stop', 'edit'], ['take', 'stop']])) {
      const before = all(p.calc.state.status);
      if (step === 'take') {
        if (p.calc.state.status !== 'review') continue;
        // What forms and offers looked up while the results were on hold.
        const looked = choices.map(({range, columns}) => {
          if (!range && !columns) return;
          const source = analysisMetadata(w, 0, {range, columns}), {first, last} = worksheetRows(source, source.selection), requests = [];
          // Where there is nothing to read in view, there is no request.
          for (const request of [() => worksheetInput(source, source.selection, first, last).request, () => ({groupRanges: pickedGroupRanges(w, 0, {range, columns: columns ?? [], revision: readRevision(w, w.sheets[0])})})])
            try { requests.push(request()); } catch { /* none */ }
          return requests;
        }), marks = choices.map(choice => selectionFingerprint(w, 0, onScreen(choice)));
        const {columns, rows} = hiddenAxes(store), text = (c, r) => String(store.calcPreview?.get(c + ',' + r) ?? store.get(c, r) ?? '');
        const given = choices.map(({range}, i) => range && Array.isArray(before[i].cells) ? span(range.x, range.x + range.width - 1).flatMap(c =>
          span(range.y, range.y + range.height - 1).flatMap(r => columns.hidden(c) || rows.hidden(r) ? [] : [[c, r, text(c, r)]])) : []);
        assert.ok(p.calc.accept(p.calc.state.generation));
        for (const [i, choice] of choices.entries()) if (selectionFingerprint(w, 0, onScreen(choice)) === marks[i]) fault(choice, 'an offer made while the results were on hold still counts');
        await p.settled();
        done.push('results taken');
        const after = all('taken');
        choices.forEach((choice, i) => {
          const holds = JSON.stringify(after[i].cells);
          for (const [c, r, was] of given[i]) if (text(c, r) !== was && text(c, r) !== '')
            fault(choice, `${at(c, r)} was given as "${was}" while results were on hold, and shows "${text(c, r)}"`);
          for (const request of looked[i] ?? []) {
            let data;
            try { data = columnValues(w, 0, request); checkColumnData(data); } catch { count('old request, refused'); continue; }
            const old = texts(data.columns.map(c => c.values));
            if (old && JSON.stringify(old) !== holds) fault(choice, `a request from before gives ${JSON.stringify(old)}, and the cells hold ${holds}`);
            count('old request, given');
          }
        });
      } else if (step === 'edit') {
        // Beside the data, or among them: a number, a cell cleared, or an array formula typed.
        const c = up(7), r = headings + up(HEIGHT), among = often(0.6) && !store.readOnly(c, r) && !store.whyArrayStays(c, r), kind = up(p.calc.state.status === 'blocked' ? 2 : 3);
        if (among && kind === 2) store.typeFormula(c, r, `=SEQUENCE(${pick([headings ? 'H2' : 'H1', 1 + up(4)])},${1 + up(2)},${1 + up(9)})${often(0.2) ? '*CODE("A")/65' : ''}`);
        else store.type([among ? [c, r, kind ? String(1 + up(99)) : ''] : [9, 20, String(1 + up(99))]]);
        p.changed();
        done.push(among ? ['cleared ' + at(c, r), 'a number typed in ' + at(c, r), 'typed in ' + at(c, r) + ': ' + store.formula(c, r)][kind] : 'a change awaits its results');
        all('awaited');
        await p.settled();
      } else {
        if (done.some(what => what.startsWith('typed'))) { p.broken = true; store.type([[9, 20, '1']]); p.changed(); await p.settled(); }
        else await p.run('insertCells', 9, 25, 1, 1, {direction: 'down'});
        done.push('the calculation stopped');
        all('stopped');
      }
    }
  }
  for (const state of ['ready, given', 'ready, refused', 'review, given', 'review, refused', 'awaited, given', 'awaited, refused', 'taken, given', 'taken, refused', 'blocked, refused', 'stopped, given', 'stopped, refused', 'old request, refused', 'old request, given'])
    if (+WALKS >= 60) assert.ok(seen[state], `no worksheet came to this: ${state} (${JSON.stringify(seen)})`);
});

test('R checks visible cells above and to the left of the data even when the array starts out of sight', async () => {
  for (const hideColumn of [true, false]) {
    const cells = hideColumn
      ? {A1: ['_xlfn.SEQUENCE(3,3)', 1, 'A1:A3'], A2: 2, A3: 3, B4: 20, C4: 1, B5: 25, C5: 2}
      : {A1: ['_xlfn.SEQUENCE(3,3)', 1, 'A1:C1'], B1: 2, C1: 3, D2: 20, E2: 1, D3: 25, E3: 2};
    const p = page(await excelWithResults([{name: 'Data', cells}]));
    await p.settled();
    await p.run(hideColumn ? 'hideColumns' : 'hideRows', 0, 0, 1, 1);
    const q = page((await p.save()).opened);
    await q.settled();
    for (const sheet of [p, q]) {
      const s = sheet.w.sheets[0].store;
      s.headerRow = false;
      const grid = {range: {x: 0, y: 0, width: s.columns.length, height: s.rows}};
      const read = (selection, list) => worksheetRImport(sheet.w, 0, selection ?? {}, selection ? 'selected' : 'entire', {list, headings: false});
      for (const selection of [null, grid, {...grid, all: true}]) for (const list of [false, true])
        assert.throws(() => read(selection, list), hideColumn ? /\bB1\b/ : /\bA2\b/);
      assert.equal(sheet.calc.accept(sheet.calc.state.generation), true);
      await sheet.settled();
      const result = read(null, false);
      assert.deepEqual(result.columns.map(c => c.values.map(Number)), hideColumn
        ? [[2, 5, 8, 20, 25], [3, 6, 9, 1, 2]] : [[4, 7], [5, 8], [6, 9], [20, 25], [1, 2]]);
    }
  }
});

// The formula stands in a hidden column or row at the edge, and brings columns or rows that the worksheet does not have until it has been worked out.
// Before that, once the calculation has stopped, and where it finds no room, every reader of whole rows, of whole columns that it may lengthen and of
// the worksheet refuses to read. Without that they gave what stood there as if it were all, and only the readers of cells in view knew better.
test('what a formula out of sight may still bring beyond the edge of the worksheet is refused, not left out', async () => {
  const values = {A1: 1, B1: 2, C1: 3, A2: 4, B2: 5, C2: 7, A90: 6}, wholes = {all: {all: true}, rows: {rows: [0, 1]}, columns: {columns: [0]}};
  const others = {print: p => worksheetPrintHTML(p.w.sheets[0].store), 'R data': p => rDataTables(p.w, 0), Propensity: p => propensitySheet(p.w, {sheet: 'Data', book: 'Book'})};
  const refused = (p, what, selections, readers) => {
    for (const name of selections) {
      const found = Object.entries(readings(p, wholes[name])).filter(([, answer]) => typeof answer !== 'string');
      assert.deepEqual(found, [], `${what}: ${name}`);
    }
    for (const name of readers) assert.throws(() => others[name](p), /still being calculated|results are on hold|no room for its results/, `${what}: ${name}`);
  };
  for (const [what, width, line, address, formula, wall, selections] of [
    ['a column, the last', 4, ['hideColumns', 3, 0, 1, 1], 'D1', '={1,2;3,4}*C1', 'D2', ['all', 'rows']],
    ['a column before empty ones', 8, ['hideColumns', 3, 0, 1, 1], 'D1', '={1,2;3,4}*C1', 'D2', ['all', 'rows']],
    ['a row, the last', 4, ['hideRows', 0, 99, 1, 1], 'A100', '=B1:B2*2', null, ['all', 'columns']],
  ]) {
    const begin = async more => {
      const p = page(loose('Book', [{name: 'Data', cells: {...values, ...more}, more: {columns: width}}]));
      p.w.sheets[0].store.headerRow = false; await p.settled(); await p.run(...line); await p.settled();
      return p;
    };
    // Typed now: its results are on their way, and then every reader has them.
    const p = await begin({}), {store} = p.w.sheets[0], [columns, rows] = [store.columns.length, store.rows], [c, r] = address === 'D1' ? [3, 0] : [0, 99];
    store.typeFormula(c, r, formula); p.changed();
    refused(p, what + ', awaited', selections, address === 'D1' ? ['print', 'R data', 'Propensity'] : ['print', 'R data']);
    await p.settled();
    assert.ok(width === 8 || store.columns.length > columns || store.rows > rows, what);
    for (const name of selections) assert.equal(disagreement(readings(p, wholes[name]), wholes[name]), '', `${what}: ${name}`);
    assert.equal(JSON.stringify(readings(p, wholes[selections[0]]).cells).includes(address === 'D1' ? '"6"' : '"10"'), true, what + ': the results');
    // No room: the array wants cells that the worksheet does not have.
    if (!wall) continue;
    const q = await begin({[wall]: 77});
    q.w.sheets[0].store.typeFormula(c, r, formula); q.changed(); await q.settled();
    assert.equal(q.get(address), '#SPILL!', what);
    refused(q, what + ', no room', selections, ['R data', 'Propensity']);
  }
  // From a file, which gives the array one column of its two, and the calculation has stopped.
  const p = page(await excelWithResults([{name: 'Data', cells: {...values, D1: [sequence('2,2'), 1, 'D1:D2'], D2: 3}}]));
  p.w.sheets[0].store.headerRow = false; await p.settled();
  assert.equal(p.w.sheets[0].store.columns.length, 4);
  await p.run('hideColumns', 3, 0, 1, 1); await p.settled(); await stop(p); await p.settled();
  refused(p, 'stopped', ['all', 'rows'], ['print', 'R data', 'Propensity']);
});

test('a formula heading has to be verified before its column may be shared, including when row 1 is hidden', async () => {
  for (const hidden of [false, true]) for (const [saved, local] of [
    ['Patient ID', 'Patient ID'], ['Patient ID', 'Result'], ['Result', 'Patient ID'], ['Result', 'Result']
  ]) {
    const cells = {A1: ['"' + local + '"', saved], A2: 7002, A3: 7003, A4: 7004, A5: 7005, B1: 'Score', B2: 10, B3: 12, D2: 1};
    const p = page(await excelWithResults([{name: 'Data', cells}]));
    const {store} = p.w.sheets[0];
    store.headerRow = true;
    await p.settled();
    if (hidden) await p.run('hideRows', 0, 0, 1, 1);
    const check = (withheld, reason = null) => {
      const info = tutorInfo(p.w, 0).sheets[0].columns[0];
      assert.equal(info.withheld, withheld);
      assert.equal(info.title, reason ? '[Withheld: heading formula unavailable]' :
        withheld ? '[Withheld: possible identifier]' : hidden ? 'Column A' : 'Result');
      for (const read of [tutorData, worksheetAIData]) {
        const data = () => read(p.w, 0, {}, {columns: [0], firstRow: 2, lastRow: 5});
        if (withheld) {
          const refuses = error => {
            assert.match(error.message, reason || /may identify a person/);
            assert.doesNotMatch(error.message, /Patient ID|7002/);
            if (reason) assert.doesNotMatch(error.message, /identify a person/);
            return true;
          };
          assert.throws(data, refuses);
          assert.throws(() => read(p.w, 0, {columns: [0, 1]}), refuses);
        } else assert.deepEqual(data().columns[0].values, ['7002', '7003', '7004', '7005']);
        assert.deepEqual(read(p.w, 0, {columns: [1]}).columns[0].values, ['10', '12']);
      }
    };
    const pending = /heading formula in A1 is still being calculated/;
    const stopped = /heading formula in A1 has no verified result/;
    check(saved !== local || local === 'Patient ID', saved !== local ? /heading formula in A1 is on hold.*Review results/ : null);
    if (saved !== local) {
      assert.ok(p.calc.accept(p.calc.state.generation));
      check(true, pending);
      await p.settled(); check(local === 'Patient ID');
    }
    p.broken = true;
    store.type([[3, 1, '9']]); p.changed();
    assert.equal(p.calc.state.status, 'pending'); check(true, pending);
    await p.settled();
    assert.equal(p.calc.state.status, 'blocked'); check(true, stopped);
    await p.undo(); check(true, stopped);
  }
});

test('a 1904 workbook has no calculation session, so no read takes its saved answers even after Undo or reopen', async () => {
  const cells = {A1: 5, A2: 6, B1: ['A1*2', 901], B2: ['A2*2', 902], C1: ['IFERROR(B1,0)+1', 903], C2: ['IFERROR(B2,0)+1', 904]};
  const p = page(await excelWithResults([{name: 'Data', cells}], {}, {date1904: true}));
  const verify = async (q, value) => {
    await q.settled();
    const {store} = q.w.sheets[0];
    assert.equal(store.date1904, true);
    assert.match(q.calc.state.message, /on hold.*1904/);
    for (const route of ['R data frame', 'R list', 'AI Assist', 'Tutor', 'summary', 'analysis']) {
      for (const c of [1, 2]) assert.match(readings(q, {columns: [c]})[route], /on hold|stale/, route);
      assert.deepEqual(readings(q, {columns: [0]})[route], [[value, '6']], route);
    }
    assert.throws(() => rDataTables(q.w, 0), /on hold/);
    assert.throws(() => worksheetPrintHTML(store), /on hold/);
    assert.throws(() => propensitySheet(q.w, {sheet: 'Data', book: 'Book'}), /on hold/);
  };
  await verify(p, '5');
  await p.type('A1', '9'); await verify(p, '9');
  await p.undo(); await verify(p, '5');
  await p.redo(); await verify(p, '9');
  await p.undo(); await verify(page((await p.save()).opened), '5');
  // With a session, accepting the recalculation makes the actual answers usable.
  const q = page(await excelWithResults([{name: 'Data', cells}]));
  await q.settled();
  assert.ok(q.calc.accept(q.calc.state.generation));
  await q.settled();
  assert.deepEqual(readings(q, {columns: [1, 2]}).analysis, [['10', '12'], ['11', '13']]);
});

test('R Select All includes what a hidden last column or row may bring after a shift or a review', async () => {
  const sheet = {A1: 1, B1: 2, C1: 1, A2: 4, B2: 5, C2: 7, A90: 6};
  for (const across of [true, false]) {
    const extra = across ? {D1: [sequence('2,C1'), 1, 'D1:D2'], D2: 2} : {A100: [sequence('C1,1'), 1, 'A100:A100']};
    const open = async (count, replacement = extra) => {
      const p = page(await excelWithResults([{name: 'Data', cells: {...sheet, ...replacement, C1: count}}]));
      await p.settled();
      if (across) await p.run('hideColumns', 3, 0, 1, 1);
      else await p.run('hideRows', 0, 99, 1, 1);
      return p;
    };
    const check = (p, expected) => {
      const {store} = p.w.sheets[0], width = store.columns.length, height = store.rows;
      const selections = [null, {all: true, range: {x: 0, y: 0, width, height: 90}},
        {range: {x: 0, y: 0, width, height}}, {columns: span(0, width - 1)}, {rows: span(0, height - 1)}];
      for (const selection of selections) for (const list of [false, true]) {
        const read = () => worksheetRImport(p.w, 0, selection ?? {}, selection ? 'selected' : 'entire', {headings: false, list});
        if (!expected) assert.throws(read, /on hold|being calculated|viewing only|array formula in D1 may fill it/);
        else {
          const result = read();
          assert.deepEqual([result.columnCount, result.rowCount], expected);
          if (expected[0] === 4) assert.deepEqual(result.columns[3].values.slice(0, 2), ['2', '4']);
          if (expected[1] === 100) assert.equal(result.columns[0].values.at(-1), '2');
        }
      }
      // A bounded selection above and to the left of the disputed cells is unaffected.
      const selected = {range: {x: 0, y: 0, width: 2, height: 2}};
      assert.deepEqual(readings(p, selected)['R data frame'], [['1', '4'], ['2', '5']]);
    };
    const p = await open(1);
    check(p, [3, 90]);
    await p.run('insertCells', across ? 2 : 1, 25, 1, 1, {direction: across ? 'down' : 'right'});
    await p.type('C1', '2');
    assert.equal(p.calc.state.status, 'blocked');
    check(p);
    await p.undo(); check(p);
    await p.redo(); check(p);
    const grown = across ? [4, 90] : [3, 100], q = page((await p.save()).opened);
    await q.settled(); check(q, grown);
    const reviews = [extra];
    if (across) reviews.push(
      {D1: [sequence('2,C1'), '#REF!', 'D1:D1']},
      {D6: ['1+1', 1], D1: [sequence('2,D6'), 1, 'D1:D2'], D2: 2},
      {D6: ['1+1', '#REF!'], D1: [sequence('2,D6'), '#REF!', 'D1:D1']});
    for (const replacement of reviews) {
      const r = await open(2, replacement);
      assert.equal(r.calc.state.status, 'review');
      check(r);
      assert.ok(r.calc.accept(r.calc.state.generation));
      check(r);
      await r.settled(); check(r, grown);
    }
  }
});
