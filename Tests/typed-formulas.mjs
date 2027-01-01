// typed-formulas.mjs DRIVER [ENGINE] : formulas typed in every kind of worksheet without saving it first. The page's own model
// (Grid) with the app's formula engine, reader and writer, through the workbook driver: a new workbook, one from a text file, a
// values-only copy of an older file, and Excel workbooks; before and after rows, columns and worksheets change, with Undo and Redo;
// then saved, and what the file holds is read back.
import assert from 'node:assert/strict';
import {readdirSync, readFileSync} from 'node:fs';
import {basename, dirname, join} from 'node:path';
import test from 'node:test';
import {analysisMetadata, checkColumnData, columnValues, pickedGroupRanges, requireReadSheet} from '../Grid/analysis-source.mjs';
import {worksheetInput, worksheetInputFrom} from '../Grid/operation-data.mjs';
import {pairedDifferencePlot} from '../Grid/measurement-columns.mjs';
import {selectionFingerprint} from '../Grid/ai-selection.mjs';
import {propensitySheet} from '../Grid/propensity-sheet.mjs';
import {worksheetRImport} from '../Grid/worksheet-r.mjs';
import {copilotSelection, localSummaryData, tutorData, worksheetAIData} from '../Grid/tutor-data.mjs';
import {appearanceAction} from '../Grid/worksheet-appearance.mjs';
import {worksheetPrintHTML} from '../Grid/printing.mjs';
import {csvWorkbook} from '../Grid/csv.mjs';
import {shownAsPercentage} from '../Grid/number-format.mjs';
import {columnName} from '../Grid/store.mjs';
import {canSaveTabularDocument} from '../Grid/graphical-book.mjs';
import {worksheetAction} from '../Grid/worksheet-actions.mjs';
import {WorksheetClipboard, pasteBlock} from '../Grid/worksheet-clipboard.mjs';
import {worksheetView} from '../Grid/worksheet-view.mjs';
import {planWriteBack} from '../Grid/write-back.mjs';
import {page, excel, excelWithResults, loose, fileFormulas, at, block, UK, US, Germany} from './formula-page.mjs';
import {disagreement, onScreen, readings} from './worksheet-readers.mjs';

test('a new workbook: a formula is worked out as it is typed, follows its cells, serves an analysis and is saved', async () => {
  const p = page();
  await p.type('A1', '2'); await p.type('B1', '3');
  assert.equal(p.link.active, false, 'no session before the first formula');
  await p.type('C1', '=A1+B1');
  assert.equal(p.get('C1'), '5', JSON.stringify(p.calc.state));
  assert.equal(p.calc.state.status, 'ready');
  await p.type('A1', '10');
  assert.equal(p.get('C1'), '13');
  await p.type('C2', '=C1*2');
  assert.deepEqual(p.values(2, 1, 2).columns[0].values, ['13', '26'], 'an analysis takes the results');
  assert.equal(p.values(2, 1, 2).uncached, 0);
  const {opened, uncachedFormulas} = await p.save();
  assert.deepEqual(fileFormulas(opened), {C1: 'A1+B1', C2: 'C1*2'});
  assert.equal(uncachedFormulas, 2);
  await p.undo(); await p.undo();
  assert.equal(p.get('C1'), '5');
  await p.undo();
  assert.equal(p.formula('C1'), '');
  await p.redo();
  assert.equal(p.get('C1'), '5');
});

test('a typed formula goes with Delete, a value typed or pasted over it and a cut, and comes back with Undo', async () => {
  const p = page();
  await p.type('A1', '2'); await p.type('C1', '=A1*2'); await p.type('D1', '=C1+1');
  assert.equal(p.get('D1'), '5');
  const ways = {
    'Delete': [() => p.act(() => p.w.sheets[0].store.clear([[2, 0, '']])), '', '1'],
    'Clear Selection': [() => p.run('clearSelection', 2, 0), '', '1'],
    'a number typed over it': [() => p.type('C1', '7'), '7', '8'],
    'the number that it showed': [() => p.type('C1', '4'), '4', '5'],
    'a text typed over it': [() => p.type('C1', 'none'), 'none', '#VALUE!'],
    'a paste': [() => p.act(() => p.w.sheets[0].store.paste(2, 0, '9')), '9', '10'],
  };
  for (const [what, [act, shown, below]] of Object.entries(ways)) {
    await act();
    assert.deepEqual([p.get('C1'), p.formula('C1'), p.get('D1')], [shown, '', below], what);
    await p.undo();
    assert.deepEqual([p.get('C1'), p.formula('C1'), p.get('D1')], ['4', 'A1*2', '5'], what + ', undone');
    await p.redo();
    assert.deepEqual([p.get('C1'), p.formula('C1'), p.get('D1')], [shown, '', below], what + ', made again');
    await p.undo();
  }
  // The array that fills cells goes as a whole; a cell that it fills cannot be changed alone.
  await p.type('F1', '=SEQUENCE(3)*A1');
  assert.deepEqual(['F1', 'F2', 'F3'].map(x => p.get(x)), ['2', '4', '6']);
  await assert.rejects(p.type('F2', '1'), /Edit F1 to change this array/);
  await p.act(() => p.w.sheets[0].store.clear([[5, 0, ''], [5, 1, ''], [5, 2, '']]));
  assert.deepEqual(['F1', 'F2', 'F3'].map(x => p.get(x)), ['', '', '']);
  await p.undo();
  assert.deepEqual(['F1', 'F2', 'F3'].map(x => p.get(x)), ['2', '4', '6']);
  await p.type('F1', '5');
  assert.deepEqual(['F1', 'F2', 'F3'].map(x => p.get(x)), ['5', '', '']);
  const {opened} = await p.save();
  assert.deepEqual(fileFormulas(opened), {C1: 'A1*2', D1: 'C1+1'});
  assert.equal(opened.sheets[0].cells.find(x => x.col === 5 && x.row === 0).text, '5');
});

test("a workbook's own formulas can be cleared and typed over, also many at once, and what the file then holds is what the page shows", async () => {
  const p = await excel([{name: 'Data', cells: {A1: 1, A2: 2, A3: 3, B1: '=A1*10', B2: '=A2*10', B3: '=A3*10', C1: '=SUM(B1:B3)', D1: '=C1&"."'}}]);
  await p.settled();
  const store = p.w.sheets[0].store, whole = ['B1 =A1*10 10', 'B2 =A2*10 20', 'B3 =A3*10 30', 'C1 =SUM(B1:B3) 60', 'D1 =C1&"." 60.'].map(x => 'Data!' + x);
  assert.deepEqual(reading(p), whole);
  await p.act(() => store.clear([[1, 0, ''], [1, 1, ''], [2, 5, '']]));
  await p.type('B2', '7');
  assert.deepEqual(reading(p), ['Data!B3 =A3*10 30', 'Data!C1 =SUM(B1:B3) 37', 'Data!D1 =C1&"." 37.']);
  await p.run('insertRow', 0, 0);
  const now = ['Data!B4 =A4*10 30', 'Data!C2 =SUM(B2:B4) 37', 'Data!D2 =C2&"." 37.'];
  assert.deepEqual(reading(p), now);
  let again = page((await p.save()).opened);
  await again.settled();
  assert.deepEqual(reading(again), now);
  assert.deepEqual(['B2', 'B3', 'B4'].map(x => again.get(x)), ['', '7', '30']);
  for (let i = 0; i < 3; i++) await p.undo();
  assert.deepEqual(reading(p), whole, 'all back');
  again = page((await p.save()).opened);
  await again.settled();
  assert.deepEqual(reading(again), whole);
  // A fill and a paste over formulas; results of an analysis are not written over them.
  await p.type('B2', '=A2*100');
  await p.run('fillDown', 0, 1, 2, 1);
  assert.deepEqual([p.get('A2'), p.formula('B2'), p.get('B2'), p.get('C1')], ['1', 'A2*10', '10', '50'], 'one selected row takes the row above');
  await p.undo();
  assert.deepEqual([p.get('A2'), p.formula('B2'), p.get('B2'), p.get('C1')], ['2', 'A2*100', '200', '240'], 'one Undo restores both cells');
  await p.act(() => store.paste(1, 0, '5\n6'));
  assert.deepEqual(['B1', 'B2', 'C1'].map(x => p.get(x)), ['5', '6', '41']);
  assert.throws(() => store.apply([[1, 2, '9']]), {message: 'Cell B3 holds a formula. Clear the cell first.'});
});

test('what cannot be used in an analysis is refused by its cell, with the reason', async () => {
  const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 1, A2: 0}}]));
  const refused = async (text, reason) => {
    await p.type('C1', text);
    assert.throws(() => checkColumnData(p.values(2, 1, 1)), {message: reason}, text);
  };
  await refused('=TODAY()', 'Cell C1 is for viewing only (≈). Its formula, or a cell that it reads, uses a function whose results StatsDirect does not use in analyses, ' +
    'needs more figures than a cell holds, or makes a choice by the last digit of a calculated number: use ROUND on that number.');
  assert.match(worksheetPrintHTML(p.w.sheets[0].store), /<td>≈ \d{5}<\/td>/, 'it can be printed, with its mark');
  assert.throws(() => p.w.sheets[0].store.csvFile(), /^Error: Cell C1 is for viewing only/);
  await refused('=A1/A2', 'Cell C1 shows the error #DIV/0!. Correct its formula or the cells that it reads.');
  await refused('=C1+1', 'Cell C1 holds a formula that reads its own result. Correct the formula.');
  await p.type('C2', '1');
  await refused('=SEQUENCE(2)', 'Cell C1 holds an array formula that has no room for its results. Clear the cells in its way.');
  await p.type('C1', '=A1*3');
  assert.doesNotThrow(() => checkColumnData(p.values(2, 1, 1)));
});

// What every reader of a worksheet makes of columns B and C, rows 2 to 8 (or of all of a column): its data, or why it refuses them.
const SPILL = 'has no room for its results. Clear the cells in its way.', PENDING = 'The worksheet is still being calculated. Try again in a moment.';
const readers = {
  analysis: p => { const data = columnValues(p.w, 0, {columns: [1, 2], first: 2, last: 8}); checkColumnData(data); return data.columns[0].values.join(' '); },
  plot: p => { const {error, plot} = pairedDifferencePlot(p.w, 0, block(1, 1, 2, 7)); if (error) throw Error(error); return String(plot.count); },
  'R data frame': p => worksheetRImport(p.w, 0, {range: {x: 1, y: 1, width: 2, height: 7}}, 'selected').columns[0].values.map(x => x ?? '').join(' '),
  'R list': p => worksheetRImport(p.w, 0, {range: {x: 1, y: 1, width: 2, height: 7}}, 'selected', {list: true}).columns[0].values.join(' '),
  AI: p => { const data = tutorData(p.w, 0, {}, {columns: [1, 2], firstRow: 2, lastRow: 8}); if (data.unavailableCell) throw Error(data.unavailableReason); return data.columns[0].values.map(x => x ?? '').join(' '); },
  filter: p => { const {message} = appearanceAction(p.w, 0, block(1, 1, 1, 7), 'autoFilter', {column: 1, mode: 'blank'}); p.w.undo(); return message; },
};
const read = (p, ...names) => Object.fromEntries((names.length ? names : Object.keys(readers)).map(name => { try { return [name, readers[name](p)]; } catch (e) { return [name, e.message]; } }));
// The same once results are in: the filter was a change.
const settledRead = async p => { const seen = read(p); await p.act(() => {}); return seen; };
const all = text => Object.fromEntries(Object.keys(readers).map(name => [name, text]));

test('empty cells that an array formula may still fill are no missing values, for any reader', async () => {
  const start = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 1, B6: 11, B7: 13, B8: 14, C2: 1, C3: 2, C4: 3, C5: 4, C6: 5, C7: 6, C8: 7}}]));
  await start.type('B1', '=SEQUENCE(A1)'); await start.type('D1', '=B2+1');
  const again = page((await start.save()).opened);
  await again.settled();
  for (const p of [start, again]) {
    const change = text => { p.w.sheets[0].store.type([[0, 0, text]]); p.changed(); };
    const blanks = await settledRead(p);
    assert.deepEqual([blanks.analysis, blanks.plot, blanks['R list']], ['    11 13 14', '3', '11 13 14'], 'an array of one cell leaves the others empty');
    change('5');
    const waiting = read(p);
    for (const [name, answer] of Object.entries(waiting)) assert.match(answer, /still being calculated\. Try again in a moment\.$/, name + ' while the array is worked out');
    assert.equal(columnValues(p.w, 0, {columns: [2], first: 2, last: 8}).uncached, 0, 'a column that the array cannot reach is read meanwhile');
    await p.settled();
    const filled = await settledRead(p);
    assert.deepEqual([filled.analysis, filled.plot, filled.filter], ['2 3 4 5 11 13 14', '7', '0 rows match the filter']);
    change('7'); await p.settled();
    assert.deepEqual(p.get('B1'), '#SPILL!');
    assert.deepEqual(await settledRead(p), all('Cell B2 is empty only because the array formula in B1 ' + SPILL), 'without room');
    assert.doesNotThrow(() => checkColumnData(p.values(2, 2, 8)));
    assert.doesNotThrow(() => checkColumnData(p.values(1, 6, 8)));
    const blocked = page((await p.save()).opened);
    await blocked.settled();
    assert.deepEqual(read(blocked, 'analysis', 'plot'), {analysis: 'Cell B2 is empty only because the array formula in B1 ' + SPILL, plot: 'Cell B2 is empty only because the array formula in B1 ' + SPILL}, 'opened without room');
    await p.undo(); await p.undo();
    assert.deepEqual(await settledRead(p), blanks, 'and after Undo');
  }
});

test('a form that looked a column up while an array was worked out does not take the column for shorter or longer than it is', async () => {
  const MOVED = 'The worksheet has changed since its data were looked up. Press Refresh worksheet, then try again.';
  for (const [first, then, answer] of [[2, 4, MOVED], [4, 2, MOVED], [3, 3, ['1', '2', '3']]]) {
    const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: first, A2: 5, C1: 1, C2: 2}}]));
    await p.type('B1', '=SEQUENCE(A1)');
    p.w.sheets[0].store.type([[0, 0, String(then)]]); p.changed();
    const source = analysisMetadata(p.w, 0, {columns: [1]}), read = column => {
      const data = columnValues(p.w, 0, worksheetInput(source, [column], 1, source.columnEnds[column]).request);
      try { checkColumnData(data); return data.columns[0].values; } catch (e) { return e.message; }
    };
    assert.throws(() => pickedGroupRanges(p.w, 0, {columns: [1]}), {message: PENDING});
    for (const column of [1, 2]) assert.match(read(column), /still being calculated\. Try again in a moment\.$/, 'an array may want the cells below either of them');
    assert.deepEqual(read(0), [String(then), '5'], 'a column before the array');
    await p.settled();
    assert.deepEqual([read(1), read(2)], [answer, ['1', '2']]);
    // A look at the settled worksheet serves, until the array is made longer or shorter by what it reads, though nobody changed its column. Rows
    // chosen by their numbers end where they do.
    const now = analysisMetadata(p.w, 0, {columns: [1]}), from = (first, last) => {
      const data = columnValues(p.w, 0, worksheetInput(now, [1], first, last).request);
      try { checkColumnData(data); return data.columns[0].values.join(' '); } catch (e) { return e.message; }
    };
    assert.equal(now.columnEnds[1], then);
    const numbers = Array.from({length: then}, (_, i) => i + 1);
    assert.equal(from(1, then), numbers.join(' '));
    await p.type('A1', '6');
    assert.deepEqual([from(1, then), from(1, then - 1)], [MOVED, numbers.slice(0, -1).join(' ')]);
  }
});

test('beside an array on hold: empty cells among the data are not taken for missing values, and columns end where their data do', async () => {
  const p = page(await excelWithResults([{name: 'Data', cells: {A1: 4, B1: ['_xlfn.SEQUENCE(A1)', 901, 'B1:B2'], B7: 7, D1: 1, D4: 4, F1: 1, F2: 2, H5: ['_xlfn.SEQUENCE(1,A1)', 901, 'H5:H5'], I1: 1, I2: 2}}]));
  await p.settled();
  const {store} = p.w.sheets[0], held = 'is on hold, because its result here differs from the one saved in the file. Choose Review results to compare them.';
  assert.equal(p.values(1, 3, 7).refusal, `Cell B3 is empty, but the array formula in B1 may fill it. Cell B1 ${held}`);
  assert.equal(p.values(8, 1, 6).refusal, `Cell I5 is empty, but the array formula in H5 may fill it. Cell H5 ${held}`);
  assert.deepEqual(analysisMetadata(p.w, 0, {columns: []}).columnEnds.slice(0, 9), [1, 7, 0, 4, 0, 2, 0, 5, 2]);
  assert.throws(() => store.columnRecords([8]), /An array on hold may fill more cells/);
  assert.deepEqual(p.values(8, 1, 2).columns[0].values, ['1', '2'], 'the two cells alone can still be read');
  assert.deepEqual([p.values(3, 1, 4).uncached, p.values(5, 1, 6).uncached], [0, 0]);
  p.calc.accept(p.calc.state.generation); await p.settled();
  assert.deepEqual(store.columnRecords([8]).map(x => [...x.nums]), [[1, 2, 2]]);
  assert.deepEqual([p.values(1, 1, 7).columns[0].values, p.values(8, 1, 6).columns[0].values], [['1', '2', '3', '4', '', '', '7'], ['1', '2', '', '', '2', '']]);
});

// Six pairs selected beside an array on hold were read as three, and what had been looked up while it was on hold went on with the three once its
// results were taken (third review of 1.4.0, finding 1).
test('no reader leaves out selected cells that an array on hold may fill, and what was looked up before its results were taken counts no longer', async () => {
  const PAIRS = {range: {x: 1, y: 0, width: 2, height: 6}}, MAY = /^Cell B4 is empty, but the array formula in A4 may fill it\. Cell A4 is on hold/;
  const AWAITED = /still being calculated\. Try again in a moment\.$/, STOPPED = /^Formula results are on hold\. Cells were moved within their rows or columns/;
  const wide = {held: {A4: 1, C1: 10, C2: 15, C3: 30, E1: 3}, taken: [['20', '40', '60', '2', '5', '8'], ['10', '15', '30', '3', '6', '9']], differences: ['10', '25', '30', '-1', '-1', '-1']};
  const narrow = {held: {A4: 1, C1: 10, C2: 15, C3: 30, C4: 7, C5: 5, C6: 3, E1: 2}, taken: [['20', '40', '60', '2', '4', '6'], ['10', '15', '30', '7', '5', '3']], differences: ['10', '25', '30', '-5', '-1', '3']};
  for (const [what, {held, taken, differences}] of [['an array of three columns', wide], ['one of two columns beside a longer column', narrow]]) {
    const opened = async data => { const p = page(data); await p.settled(); assert.equal(p.calc.state.status, 'review', what); return p; };
    const first = await opened(await excelWithResults([{name: 'Data', cells: {...held, A4: ['_xlfn.SEQUENCE(3,E1)', 1, 'A4:A6'], A5: 2, A6: 3, B1: 20, B2: 40, B3: 60, D7: 4}}, {name: 'Other', cells: {A1: 'x', A2: 1}}]));
    for (const p of [first, await opened((await first.save()).opened)]) {
      const {w} = p, [{store}] = w.sheets;
      const refused = (reason, state) => {
        const found = readings(p, PAIRS);
        assert.ok(Object.keys(found).length > 11, JSON.stringify(Object.keys(found)));
        for (const [name, answer] of Object.entries(found)) {
          const pair = name === 'two samples' || name === 'plot';
          const warning = pair && reason === MAY ? /^An array on hold may fill more cells\. Choose Review results before reading the data\.$/ : reason;
          assert.match(String(answer), name === 'summary' ? /^stale$/ : warning, `${what}, ${state}, ${name}`);
        }
        for (const choice of [{columns: [1]}, {columns: [1, 2]}, {columns: [2, 3]}, {rows: [0, 1, 2]}, {rows: [3, 4, 5]}, {rows: [0, 1, 2, 3, 4, 5]}, {all: true}]) assert.equal(disagreement(readings(p, choice), choice), '', `${what}, ${state}, ${JSON.stringify(choice)}`);
      };
      refused(MAY, 'on hold');
      store.type([[3, 6, '5']]); p.changed();
      refused(AWAITED, 'while a change awaits its results');
      await p.settled();
      refused(MAY, 'after a change to another cell');
      // The form uses the last known value, but a whole column cannot be read until its end is certain.
      const source = analysisMetadata(w, 0, {columns: [1]});
      assert.deepEqual(source.columnEnds.slice(0, 5), [6, 3, what.includes('longer') ? 6 : 3, 7, 1]);
      const form = worksheetInput(source, [1], 1, 3).request, rows = worksheetInput(source, [1], 1, 2).request;
      const groups = {groupRanges: pickedGroupRanges(w, 0, {range: {x: 1, y: 0, width: 1, height: 3}, columns: [], revision: columnValues(w, 0, rows).revision})};
      const read = columnValues(w, 0, form), offer = selectionFingerprint(w, 0, onScreen(PAIRS)), other = propensitySheet(w, {sheet: 'Other', book: 'Book.xlsx'});
      assert.throws(() => checkColumnData(read), /An array on hold may fill more cells/, what);
      for (const request of [rows, groups]) assert.doesNotThrow(() => checkColumnData(columnValues(w, 0, request)), what);
      assert.doesNotThrow(() => requireReadSheet(w, w.sheets[0], read.revision));
      assert.equal(propensitySheet(w, {sheet: 'Other', book: 'Book.xlsx', known: other.stamp}).text, undefined);
      const stopped = page((await p.save()).opened);
      await stopped.settled();
      await stopped.run('insertCells', 5, 0, 1, 1, {direction: 'down'});
      for (const [name, answer] of Object.entries(readings(stopped, PAIRS))) assert.match(String(answer), name === 'summary' ? /^stale$/ : STOPPED, `${what}, stopped, ${name}`);

      const {revision, edited} = w;
      assert.ok(p.calc.accept(p.calc.state.generation)); await p.settled();
      assert.deepEqual([w.revision, w.edited], [revision, edited], 'taking results is no edit, and there is nothing to save');
      const found = readings(p, PAIRS);
      assert.deepEqual([found.cells, found.plot], [taken, [differences]], what);
      for (const choice of [PAIRS, {columns: [1]}, {columns: [1, 2]}, {columns: [2, 3]}, {rows: [0, 1, 2]}, {rows: [3, 4, 5]}, {all: true}]) assert.equal(disagreement(readings(p, choice), choice), '', `${what}, taken, ${JSON.stringify(choice)}`);
      assert.throws(() => checkColumnData(columnValues(w, 0, form)), {message: 'The worksheet has changed since its data were looked up. Press Refresh worksheet, then try again.'}, what);
      assert.throws(() => columnValues(w, 0, groups), {message: 'The worksheet has changed. Refresh worksheet before continuing.'}, what);
      assert.throws(() => requireReadSheet(w, w.sheets[0], read.revision), {message: 'The worksheet changed after the analysis read it.'}, what);
      assert.deepEqual(columnValues(w, 0, rows).columns[0].values, ['20', '40'], 'rows chosen by their numbers end where they do');
      assert.notEqual(selectionFingerprint(w, 0, onScreen(PAIRS)), offer, what);
      assert.equal(propensitySheet(w, {sheet: 'Other', book: 'Book.xlsx', known: other.stamp}).text, other.text, 'the Propensity tab looks again, and finds its worksheet as it was');
    }
  }
});

// What a visible formula shows may hang on cells that nobody sees, and IFERROR or INDEX does not say that they have changed (a case named in the
// third review of 1.4.0).
test('a cell that changes behind a visible IFERROR or INDEX, in a hidden column or on another worksheet: what was read before is refused, and other cells go on', async () => {
  const [PAIRS, OTHER] = [{range: {x: 0, y: 0, width: 2, height: 4}}, {range: {x: 3, y: 0, width: 2, height: 4}}], [AWAITED, HELD] = [/still being calculated\. Try again in a moment\.$/, /^Cell B1 is on hold, because its result/];
  const other = [['1', '2', '4', '8'], ['3', '5', '9', '1']], CHANGED = {message: 'The worksheet changed after the analysis read it.'};
  // The four readings of column B: with the file's own results, after H1 is 0, after A2 of the other worksheet is 5, and after both changes are taken back.
  const states = [['2', '7', '9', '6'], ['5', '7', '9', '6'], ['5', '7', '15', '10'], ['5', '7', '9', '6'], ['2', '7', '9', '6']];
  for (const wrong of [false, true]) {
    const p = page(await excelWithResults([
      {name: 'Data', cells: {A1: 10, A2: 20, A3: 30, A4: 40, B1: ['IFERROR(F1/G1,5)', wrong ? 902 : 2], B2: ['INDEX(F1:F3,2)', 7], B3: ['IFERROR(Behind!A1,5)', 9], B4: ['INDEX(Behind!A1:A2,2)*2', 6],
        D1: 1, D2: 2, D3: 4, D4: 8, E1: 3, E2: 5, E3: 9, E4: 1, F1: 4, F2: 7, F3: 8, G1: ['H1*2', wrong ? 99 : 2], H1: 1}},
      {name: 'Behind', cells: {A1: ['A2*3', 9], A2: 3}}]));
    await p.settled();
    const {w} = p, [{store}] = w.sheets;
    for (const x of [5, 6, 7]) await p.run('hideColumns', x, 0, 1, 1);
    const reading = (choice, expected, what) => {
      const found = readings(p, choice);
      assert.ok(Object.keys(found).length > 11, what);
      if (Array.isArray(expected)) assert.deepEqual([found.cells, disagreement(found, choice)], [expected, ''], what);
      else for (const [name, answer] of Object.entries(found)) assert.match(String(answer), name === 'summary' ? /^stale$/ : expected, `${what}, ${name}`);
    };
    const now = b => [['10', '20', '30', '40'], b];
    // Data read by a graph, an import into R or an analysis that is on its way: the worksheet and its revision, and the offer of AI Assist.
    const looked = () => [columnValues(w, 0, worksheetInput(analysisMetadata(w, 0, OTHER), [3, 4], 1, 4).request).revision, selectionFingerprint(w, 0, onScreen(OTHER))];
    const stands = ([revision, offer], what) => {
      assert.throws(() => requireReadSheet(w, w.sheets[0], revision), CHANGED, what);
      assert.notEqual(selectionFingerprint(w, 0, onScreen(OTHER)), offer, what);
      assert.doesNotThrow(() => requireReadSheet(w, w.sheets[0], looked()[0]), what);
    };
    let before = looked();
    if (wrong) {
      reading(PAIRS, HELD, 'on hold'); reading(OTHER, other, 'other cells beside results on hold');
      assert.ok(p.calc.accept(p.calc.state.generation)); await p.settled();
      stands(before, 'results taken');
    }
    reading(PAIRS, now(states[0]), 'at the start');
    const steps = [() => store.type([[7, 0, '0']]), () => w.sheets[1].store.type([[0, 1, '5']]), () => w.undo(), () => w.undo()];
    for (const [i, step] of steps.entries()) {
      before = looked();
      step(); p.changed();
      stands(before, `step ${i + 1}`);
      reading(PAIRS, AWAITED, `step ${i + 1}, before its results are in`); reading(OTHER, other, `step ${i + 1}, other cells`);
      await p.settled();
      reading(PAIRS, now(states[i + 1]), `after step ${i + 1}`); reading(OTHER, other, `after step ${i + 1}, other cells`);
    }
  }
});

// Formulas of the same cells share what has been worked out of them. One that needs more figures than another must not find less, whichever comes
// first: with numbers that cancel out, lie far apart in size, or stand on a line (another case named there).
test('formulas of the same cells give the same results, for use or not, in whatever order they were typed, after an edit and its Undo, and opened again', async () => {
  const lists = [
    [[0.1, 0.2, -0.3, 0, 0, 0], [1, 2, 3, 4, 5, 7]], [[1e16, 1, -1e16, 1e-20, 0.5, 3], [3, 1, 4, 1, 5, 9]], [[1e8, 1e8 + 1, 1e8 + 2, 1e8 + 4, 1e8 + 5, 1e8 + 7], [1, 2, 3, 5, 6, 8]],
    [[1e-200, 3e-200, 7e-200, 2e-200, 5e-200, 4e-200], [1e200, 3e200, 7e200, 2e200, 5e200, 4e200]], [[0.1, 0.2, 0.3, 0.4, 0.5, 0.6], [0.3, 0.5, 0.7, 0.9, 1.1, 1.3]],
    [[2, 2, 2, 2, 2, 2], [1, 1, 1, 1, 1, 1.0000000001]],
  ];
  const [X, Y] = ['A1:A6', 'B1:B6'], formulas = ['SUM(x)', 'SUMPRODUCT(x)', 'AVERAGE(x)', 'SUBTOTAL(9,x)', 'SUBTOTAL(1,x)', 'VAR.S(x)', 'STDEV.P(x)', 'DEVSQ(x)', 'AVEDEV(x)', 'SKEW(x)', 'KURT(x)', 'MEDIAN(x)', 'SUMSQ(x)',
    'SUMIF(x,">0")', 'AVERAGEIF(x,"<>0")', 'CORREL(x,y)', 'SLOPE(y,x)', 'INTERCEPT(y,x)', 'STEYX(y,x)', 'COVARIANCE.S(x,y)', 'RSQ(y,x)', 'SUMPRODUCT(x,y)', 'SUMXMY2(x,y)', 'INDEX(LINEST(y,x),1)', 'T.TEST(x,y,2,1)',
    'VAR.S(y)', 'SUM(y)', 'AVERAGE(x,y)'].map(f => '=' + f.replace(/\bx\b/g, X).replace(/\by\b/g, Y));
  for (const [k, [x, y]] of lists.entries()) {
    const start = () => page(loose('Untitled', [{name: 'Data', cells: Object.fromEntries([...x.map((v, i) => ['A' + (i + 1), v]), ...y.map((v, i) => ['B' + (i + 1), v])])}]));
    const cell = i => 'D' + (i + 1), answers = p => Object.fromEntries(Object.entries(p.state()).filter(([at]) => at.startsWith('Data!D')).map(([at, text]) => [at.slice(5), text.replaceAll('_xlfn.', '')]));
    const all = formulas.map((_, i) => i), other = [...all].sort((a, b) => a * 11 % 29 - b * 11 % 29), pages = [];
    for (const order of [all, [...all].reverse(), other]) {
      const p = start(); pages.push(p);
      for (const i of order) await p.type(cell(i), formulas[i]);
    }
    const once = start(); pages.push(once);
    for (const [i, f] of formulas.entries()) { once.w.sheets[0].store.type([[3, i, f]]); once.changed(); }
    await once.settled();
    const expected = answers(pages[0]), same = (p, what) => assert.deepEqual(answers(p), expected, `list ${k + 1}, ${what}`);
    assert.equal(Object.keys(expected).length, formulas.length);
    for (const [i, what] of ['', 'typed the other way round', 'typed in another order', 'typed without waiting for the results between them'].entries()) same(pages[i], what);
    for (const [i, p] of pages.entries()) {
      for (const [at, value] of [['A2', '12.5'], ['B5', '-1E+17']]) { await p.type(at, value); assert.notDeepEqual(answers(p), expected); }
      await p.undo(); await p.undo();
      same(p, `after two edits and their Undo, ${i + 1}`);
    }
    for (const [i, p] of [pages[1], once].entries()) {
      const again = page((await p.save()).opened);
      await again.settled();
      same(again, `opened again, ${i + 1}`);
    }
  }
});

// What each reader of a selection, {range} or whole {columns} or {rows}, makes of it: its data, column by column, or why it refuses them.
const values = columns => columns.map(c => c.values.map(x => x ?? '').join(' ')).join(' | ');
function selected(p, {range, columns = [], rows = []}) {
  const picked = {range, columns, rows}, answers = {};
  const ask = (name, work) => { try { answers[name] = work(); } catch (e) { answers[name] = e.message; } };
  for (const list of [false, true]) ask(list ? 'R list' : 'R data frame', () => { const r = worksheetRImport(p.w, 0, picked, 'selected', {list}); return r.range + ' ' + values(r.columns); });
  ask('AI', () => {
    const {columns, firstRow, lastRow} = copilotSelection(p.w, 0, picked), data = worksheetAIData(p.w, 0, picked, {columns, firstRow, lastRow, sheetIndex: 0});
    if (data.unavailableCell) throw Error(data.unavailableReason);
    return values(data.columns);
  });
  ask('summary', () => { const data = localSummaryData(p.w, 0, picked); return data.hasStaleFormulas ? 'stale' : data.columns ? values(data.columns) : 'none'; });
  if (!rows.length) ask('analysis', () => {
    const x = columns.length ? columns : [range.x], source = analysisMetadata(p.w, 0, range ? {range} : {columns}), first = range ? range.y + 1 : 1;
    const data = columnValues(p.w, 0, worksheetInput(source, x, first, range ? range.y + range.height : Math.max(...x.map(c => source.columnEnds[c]))).request);
    checkColumnData(data);
    return values(data.columns);
  });
  return answers;
}
const cells = (x, y, width, height) => ({range: {x, y, width, height}});
// All of them refuse, for this reason. (There is no summary for more than 4,000 rows or for columns apart.)
function refusedBy(answers, reason, what) {
  const {summary, ...others} = answers;
  assert.match(summary, /^(stale|none)$/, what + ', the summary');
  for (const [name, answer] of Object.entries(others)) (typeof reason === 'string' ? assert.equal : assert.match)(answer, reason, `${what}, ${name}`);
}
const noRoom = (cell, formula) => `Cell ${cell} is empty only because the array formula in ${formula} ${SPILL}`;

test('blanks beside an array without room stay refused while a change awaits its results, and when the calculation has stopped', async () => {
  const start = await excel([{name: 'Data', cells: {A5: 1, B7: 30, B8: 50, B9: 60, C5: 9, C6: 8, C7: 7, C8: 6, C9: 5, D1: 1}}]);
  await start.type('A4', '=SEQUENCE(3,2)');
  const opened = async () => { const p = page((await start.save()).opened); await p.settled(); return p; };
  const HOLD = /^Formula results are on hold\. Cells were moved within their rows or columns/, AWAITED = /is still being calculated\. Try again in a moment\.$/;
  // B5:B9 with C5:C9, and all of B, each of them one row further down after `rows` rows were put above the array.
  const check = (p, reason, what, rows = 0) => {
    for (const area of [cells(1, 4 + rows, 1, 5), cells(1, 4 + rows, 2, 5), {columns: [1]}, {rows: [4 + rows]}]) refusedBy(selected(p, area), reason, `${what}, ${JSON.stringify(area)}`);
    const plot = pairedDifferencePlot(p.w, 0, block(1, 4 + rows, 2, 5));
    (typeof reason === 'string' ? assert.equal : assert.match)(plot.error, reason, what + ', the plot');
    // The column beside them has no blanks, and serves every reader; its cells above the formula are blanks like any other.
    const beside = selected(p, cells(2, 4 + rows, 1, 5));
    assert.deepEqual([beside.analysis, beside.AI, beside['R data frame']], ['9 8 7 6 5', '9 8 7 6 5', `C${5 + rows}:C${9 + rows} 9 8 7 6 5`], what + ', C5:C9');
    assert.equal(p.values(1, 1, 3 + rows).refusal ?? '', '', what + ', the blanks above the formula');
  };
  const p = await opened();
  assert.equal(p.get('A4'), '#SPILL!');
  check(p, /^Cell (B4|B5|A6) is empty only because the array formula in A4 has no room for its results\. Clear the cells in its way\.$/, 'settled');
  assert.equal(selected(p, cells(1, 4, 1, 5)).analysis, noRoom('B5', 'A4'));
  p.w.sheets[0].store.type([[3, 0, '2']]); p.changed();
  check(p, AWAITED, 'an unrelated cell was changed');
  await p.settled();
  await p.run('insertCells', 3, 0, 1, 1, {direction: 'down'});
  assert.deepEqual([p.calc.state.status, p.get('D2')], ['blocked', '2']);
  check(p, HOLD, 'the calculation has stopped');
  await p.run('insertRow', 0, 0, 1, 2);
  check(p, HOLD, 'and two rows were put above', 2);
  await p.type('D9', '1');
  check(p, HOLD, 'and a cell was changed', 2);
  const again = page((await p.save()).opened);
  await again.settled();
  assert.equal(again.get('A6'), '#SPILL!');
  assert.equal(selected(again, cells(1, 6, 1, 5)).analysis, noRoom('B7', 'A6'), 'saved and opened again, it calculates');
  // The formula itself was moved with its column, and the array wants other cells.
  const moved = await opened();
  await moved.run('insertCells', 0, 0, 1, 1, {direction: 'down'});
  refusedBy(selected(moved, cells(1, 4, 1, 2)), HOLD, 'the formula was moved down');
  // One that has room may be larger once it is worked out again, and reach what is below and beside it.
  await start.type('A5', ''); await start.type('E1', '3'); await start.type('A4', '=SEQUENCE(E1,2)');
  const room = page((await start.save()).opened);
  await room.settled();
  assert.deepEqual([room.get('B6'), room.values(0, 7, 8).refusal ?? ''], ['6', ''], 'the array has room, and A7 is a blank like any other');
  await room.run('insertCells', 3, 0, 1, 1, {direction: 'down'});
  await room.type('E1', '4');
  refusedBy(selected(room, cells(0, 6, 1, 2)), HOLD, 'the array may be larger now');
});

test('whole columns and rows end where the cells that an array wants do, for every reader', async () => {
  const start = await excel([{name: 'Data', cells: {A5: 1, B1: 20, B2: 40, B3: 60, D6: 120, F9: 1}}]);
  await start.type('A4', '=SEQUENCE(3,2)');
  const again = page((await start.save()).opened);
  await again.settled();
  for (const p of [start, again]) {
    refusedBy(selected(p, {columns: [1]}), noRoom('B4', 'A4'), 'all of B');
    // An assistant is given all of the worksheet in place of columns or rows apart.
    const apart = /^Cell ((B4|A6) is empty only because the array formula in A4|A4 holds an array formula that) has no room for its results\. Clear the cells in its way\.$/;
    refusedBy(selected(p, {columns: [1, 3]}), apart, 'all of B and D');
    refusedBy(selected(p, {rows: [0, 5]}), apart, 'rows 1 and 6');
    refusedBy(selected(p, cells(1, 0, 1, 6)), noRoom('B4', 'A4'), 'B1:B6');
    refusedBy(selected(p, {rows: [5]}), noRoom('A6', 'A4'), 'row 6');
    refusedBy(selected(p, cells(0, 5, 2, 1)), noRoom('A6', 'A4'), 'A6:B6, which hold nothing');
    assert.deepEqual(analysisMetadata(p.w, 0, {columns: [1]}).columnEnds.slice(0, 6), [6, 6, 0, 6, 0, 9]);
    // What the array does not want is read as before.
    assert.deepEqual(selected(p, {columns: [3]}), {'R data frame': 'D6 120', 'R list': 'D6 120', AI: '     120', summary: '     120', analysis: '     120'});
    assert.deepEqual([selected(p, {columns: [5]})['R list'], selected(p, {rows: [0]})['R list'], selected(p, {rows: [8]})['R list']], ['F9 1', 'B1 20', 'F9 1']);
    assert.equal(selected(p, {columns: [2]})['R list'], selected(p, {columns: [7]})['R list'], 'an empty column between them is empty');
    // Hidden rows are not read, whatever wants their cells.
    await p.run('hideRows', 0, 3, 1, 3);
    assert.deepEqual([selected(p, {columns: [1]})['R list'], selected(p, {columns: [1]}).analysis], ['B1:B6 20 40 60', '20 40 60']);
    await p.undo();
    await p.type('A5', '');
    assert.deepEqual(selected(p, {columns: [1]}), {'R data frame': 'B1:B6 20 40 60 2 4 6', 'R list': 'B1:B6 20 40 60 2 4 6', AI: '20 40 60 2 4 6', summary: '20 40 60 2 4 6', analysis: '20 40 60 2 4 6'}, 'with room');
    assert.equal(selected(p, {rows: [5]})['R data frame'], 'A6:D6 5 | 6 |  | 120');
  }
});

test('a cell that an array of the file had filled is typed over and saved also when the calculation has stopped', async () => {
  const FILE = [{name: 'Data', cells: {A1: 3, C4: ['_xlfn.SEQUENCE(A1)', 1, 'C4:C6'], C5: 2, C6: 3, E1: 1, E2: 7}}];
  for (const [what, before, moved, row] of [
    // The array keeps its place, and moves with its cells.
    ['cells moved beside the array', () => {}, [4, 0, 1, 1], 4],
    ['cells moved above the array', () => {}, [2, 0, 1, 1], 5],
    // The array had given the cell up already.
    ['a smaller array', p => p.type('A1', '2'), [4, 0, 1, 1], 4]]) {
    const p = page(await excelWithResults(FILE)), {store} = p.w.sheets[0], cell = 'C' + (row + 2);
    await p.settled();
    await before(p);
    if (what === 'a smaller array') await p.type(cell, '50');
    p.run('insertCells', ...moved, {direction: 'down'});
    p.changed();
    assert.equal(p.calc.state.status, 'blocked', what);
    if (what !== 'a smaller array') await p.type(cell, '50');
    assert.equal(store.get(2, row + 1), '50', what);
    const saved = page((await p.save()).opened);
    await saved.settled();
    assert.equal(saved.formula('C' + row), '_xlfn.SEQUENCE(A1)', what);
    assert.equal(saved.get(cell), '50', what);
    assert.equal(saved.get('E' + (moved[0] === 4 ? 3 : 2)), '7', what);
    if (what === 'a smaller array') { assert.deepEqual([saved.get('C4'), saved.get('C5')], ['1', '2'], what); continue; }
    assert.equal(saved.get('C' + row), '#SPILL!', what);
    await saved.type(cell, '');
    assert.deepEqual([row, row + 1, row + 2].map(r => saved.get('C' + r)), ['1', '2', '3'], what);
  }
});

test('any number of arrays without room: each column ends where the last of them does, and those beside them are read', async () => {
  for (const count of [1999, 2000, 2001]) {
    const sheet = {B1: 20, B2: 40, B3: 60, C1: 10, C2: 15, C3: 30};
    for (let k = 0; k < count; k++) { sheet['A' + (4 + 2 * k)] = ['_xlfn.SEQUENCE(2,2)', undefined, 'A' + (4 + 2 * k)]; sheet['A' + (5 + 2 * k)] = 1; }
    const p = page(await excelWithResults([{name: 'Data', cells: sheet}])), {store} = p.w.sheets[0];
    await p.settled();
    assert.equal([...store.calcErrors.keys()].length, count);
    const reason = count > 2000 ? 'Cell B4 is empty, but one of the array formulas that have no room for their results may fill it. Clear the cells in their way.' : noRoom('B4', 'A4');
    assert.deepEqual(analysisMetadata(p.w, 0, {columns: [1]}).columnEnds, [2 * count + 3, 2 * count + 3, 3], `${count} arrays`);
    for (const area of [{columns: [1]}, cells(1, 0, 1, 6), cells(1, 0, 2, 8)]) refusedBy(selected(p, area), reason, `${count} arrays, ${JSON.stringify(area)}`);
    assert.equal(pairedDifferencePlot(p.w, 0, block(1, 0, 2, 8)).error, reason, `${count} arrays, the plot`);
    assert.equal(p.values(1, 2 * count + 3, 2 * count + 3).uncached, 1, `${count} arrays, the last cell that is wanted`);
    assert.deepEqual(selected(p, {columns: [2]}), {'R data frame': 'C1:C3 10 15 30', 'R list': 'C1:C3 10 15 30', AI: '10 15 30', summary: '10 15 30', analysis: '10 15 30'}, `${count} arrays, the column beside them`);
    assert.deepEqual([p.values(1, 1, 3).uncached, p.values(2, 1, 9).uncached, p.values(1, 2 * count + 4, 2 * count + 9).uncached], [0, 0, 0], `${count} arrays, above, beside and below`);
  }
});

// Every formula of a page as it reads now, with its result: 'Sheet 1!C1 =SUM(A1:A3) 6'.
const reading = p => p.w.sheets.flatMap(({name, store}) => store.cols.flatMap((col, c) => [...col?.formula.keys() ?? []].map(r =>
  `${name}!${String.fromCharCode(65 + c)}${r + 1} =${store.formulaNow(c, r)?.replaceAll('_xlfn.', '')} ${store.get(c, r)}`))).sort();

// Excel keeps these as formulas that may fill cells, though they give one value: entered in the older way it would show =@IFS(…).
test('IFS, SWITCH and INDEX with XMATCH go into the file as Excel keeps them, and otherwise are formulas as any other', async () => {
  const p = page(await excelWithResults([{name: 'Data', cells: {A1: 1, A2: 2, A3: 3, A4: 4, C1: 5, D2: ['_xlfn.IFS(A1>0,1,TRUE,2)', 1], D4: ['LEN(_xlfn.IFS(A1>0,"a",TRUE,"bc"))', 1]}}])), {store} = p.w.sheets[0];
  await p.type('C3', '=IFS(A3>1,"high",TRUE,"low")');
  await p.type('B2', '=SWITCH(A2,2,20,0)'); await p.type('B4', '=INDEX(A1:A4,XMATCH(4,A1:A4))*10'); await p.type('D1', '=SUM(IFS(A1>0,1,TRUE,2),B2)');
  assert.deepEqual(['C3', 'B2', 'B4', 'D1'].map(cell => p.get(cell)), ['high', '20', '40', '21']);
  assert.equal(store.calculationRooms ?? null, null, 'none of them can fill another cell');
  assert.deepEqual(p.values(1, 1, 4).columns[0].values, ['', '20', '', '40'], 'an analysis takes the results, and the empty cells for missing values');
  // One that was entered in the older way is shown with @, as Excel shows it. It stays as it was, also when it is changed.
  assert.deepEqual([store.editableExpression(3, 1), store.editableExpression(3, 3)], ['@IFS(A1>0,1,TRUE,2)', 'LEN(@IFS(A1>0,"a",TRUE,"bc"))']);
  assert.equal(await p.type('D4', '=LEN(@IFS(A1>0,"a",TRUE,"bc"))'), false, 'entered as it is shown, nothing has changed');
  await p.type('D2', '=@IFS(A1>0,3,TRUE,2)');
  const file = (await p.save()).opened;
  assert.deepEqual(fileFormulas(file), {C3: '_xlfn.IFS(A3>1,"high",TRUE,"low")', B2: '_xlfn.SWITCH(A2,2,20,0)', B4: 'INDEX(A1:A4,_xlfn.XMATCH(4,A1:A4))*10', D1: 'SUM(_xlfn.IFS(A1>0,1,TRUE,2),B2)',
    D2: '_xlfn.IFS(A1>0,3,TRUE,2)', D4: 'LEN(_xlfn.IFS(A1>0,"a",TRUE,"bc"))'});
  assert.deepEqual(file.sheets[0].formulaRegions.map(a => [a.arrayKind, a.firstColumn, a.firstRow, a.lastColumn, a.lastRow]).sort(), [['dynamic', 1, 1, 1, 1], ['dynamic', 1, 3, 1, 3], ['dynamic', 2, 2, 2, 2]]);
  // A value is filled over one as over any other formula, and Undo brings it back.
  worksheetAction(p.w, 0, block(2, 0, 1, 4), 'fillDown');
  await p.settled();
  assert.deepEqual([p.get('C3'), p.formula('C3')], ['5', '']);
  await p.undo();
  assert.equal(p.get('C3'), 'high');
  await p.run('fillDown', 2, 2, 1, 2);
  assert.deepEqual([store.editableExpression(2, 3), p.get('C4')], ['IFS(A4>1,"high",TRUE,"low")', 'high']);
  assert.ok(store.dynamicAnchor(2, 3), 'the filled IFS keeps its single-cell array declaration');
  await p.type('A4', '1');
  assert.deepEqual([p.get('C3'), p.get('C4')], ['high', 'low']);
  const again = await reopenedOnce(p);
  assert.ok(again.w.sheets[0].store.dynamicAnchor(2, 3));
  assert.equal(again.get('C4'), 'low');
});

test('formula Fill Down and Right move the two ends of a range, leaving fixed coordinates, worksheet names and quoted text alone', async () => {
  const p = page(loose('Untitled', [
    {name: 'Data', cells: {A1: 1, B1: 10, C1: 100, A2: 2, B2: 20, C2: 200, A3: 3, B3: 30, C3: 300}},
    {name: "Run's A1", cells: {A2: 11, A3: 13, B2: 17, B3: 19}},
  ]));
  const formulas = {
    D2: `SUM($A2:B2)+B$1+$A$1+'Run''s A1'!A2+LEN("A2")`,
    D3: `SUM($A3:B3)+B$1+$A$1+'Run''s A1'!A3+LEN("A2")`,
    E2: `SUM($A2:C2)+C$1+$A$1+'Run''s A1'!B2+LEN("A2")`,
    E3: `SUM($A3:C3)+C$1+$A$1+'Run''s A1'!B3+LEN("A2")`,
    F1: 'SUM(D2:E3)',
  };
  await p.type('D2', '=' + formulas.D2); await p.type('F1', '=' + formulas.F1);
  const before = p.state();
  await p.run('fillDown', 3, 1, 1, 2);
  assert.deepEqual([p.formula('D3'), p.get('F1')], [formulas.D3, '105']);
  const down = p.state();
  await p.run('fillRight', 3, 1, 2, 2);
  const check = q => {
    for (const [cell, formula] of Object.entries(formulas)) assert.equal(q.formula(cell), formula, cell);
    const choice = {range: {x: 3, y: 1, width: 2, height: 2}}, seen = readings(q, choice);
    assert.deepEqual(seen.analysis, [['46', '59'], ['342', '455']]);
    assert.equal(disagreement(seen, choice), '');
    assert.equal(q.get('F1'), '902');
  };
  check(p);
  await p.undo(); assert.deepEqual(p.state(), down);
  await p.undo(); assert.deepEqual(p.state(), before);
  await p.redo(); assert.deepEqual(p.state(), down);
  await p.redo(); check(p);
  const {opened} = await p.save();
  assert.deepEqual(fileFormulas(opened), formulas);
  const q = page(opened); await q.settled(); check(q);
  await q.type('B3', '29', 1);
  assert.deepEqual([q.get('D3'), q.get('E3'), q.get('F1')], ['59', '465', '912']);
});

test('formula Fill Right copies an array anchor and a scalar reference to its spill, without copying the children', async () => {
  const p = page(loose('Study', [{name: 'Data', cells: {A1: 2, A2: 10, B1: 3, B2: 20, C2: 777}}]));
  await p.type('D1', '=SEQUENCE(A1,1,A2)'); await p.type('D5', '=SUM(D1#)'); await p.type('F5', '=IFERROR(D5+E5,-1)');
  const before = p.state();
  await assert.rejects(p.run('fillRight', 2, 1, 2, 1), /array|spill|formula result/i, 'D2 belongs to D1');
  assert.deepEqual(p.state(), before);
  await p.run('fillRight', 3, 0, 2, 1);
  assert.deepEqual(['E1', 'E2', 'E3'].map(cell => p.get(cell)), ['20', '21', '22']);
  await p.undo(); assert.deepEqual(p.state(), before);
  await p.redo();
  await p.run('fillRight', 4, 4, 1, 1);
  const check = q => {
    const {store} = q.w.sheets[0];
    assert.deepEqual([store.editableExpression(4, 0), store.editableExpression(4, 4)], ['SEQUENCE(B1,1,B2)', 'SUM(E1#)']);
    assert.ok(store.dynamicAnchor(4, 0)); assert.ok(!store.dynamicAnchor(4, 4));
    assert.deepEqual([q.get('D5'), q.get('E5'), q.get('F5')], ['21', '63', '84']);
    assert.deepEqual(q.values(4, 1, 3).columns[0].values, ['20', '21', '22']);
  };
  check(p);
  const {opened} = await p.save();
  assert.deepEqual(fileFormulas(opened), {D1: '_xlfn.SEQUENCE(A1,1,A2)', E1: '_xlfn.SEQUENCE(B1,1,B2)',
    D5: 'SUM(_xlfn.ANCHORARRAY(D1))', E5: 'SUM(_xlfn.ANCHORARRAY(E1))', F5: 'IFERROR(D5+E5,-1)'});
  assert.deepEqual(opened.sheets[0].formulaRegions.map(a => [a.firstColumn, a.lastRow, a.arrayKind]).sort(), [[3, 1, 'dynamic'], [4, 2, 'dynamic']]);
  const q = page(opened); await q.settled(); check(q);
  await q.type('B1', '2');
  assert.deepEqual([q.get('E3'), q.get('E5'), q.get('F5')], ['', '41', '62']);
  await q.undo(); check(q);
});

test('a cell a blocked spill might fill is never used to clear an observation', async () => {
  const p = page(loose('Study', [{name:'Data', cells:{A2:7, B3:999}}]));
  await p.type('A1','=SEQUENCE(3)');
  assert.throws(()=>p.command('fillRight',0,2,2,1),/A1|A3|array/);
  assert.throws(()=>new WorksheetClipboard().capture(p.w.sheets[0].store,[2],[0],'copy'),/A1|A3|array/);
  assert.equal(p.get('B3'),'999');
  await p.undo();
  assert.equal(p.formula('A1'),'');
});

test('copying across a filtered gap cannot associate the next record with a hidden observation', async () => {
  const p = page(loose('Study', [{name:'Data', cells:{A1:10,A2:31337,A3:30,C1:1,C2:2,C3:3}}]));
  await p.type('B1','=$A1');
  await p.run('fillDown',1,0,1,3);
  const {store} = p.w.sheets[0], clip = new WorksheetClipboard();
  const text = clip.capture(store,[0,2],[1,2],'copy');
  clip.written('copy',1);
  const paste = mode=>clip.paste(store,worksheetView(store).pasteAt(3,0),{mode,text,changeCount:1});
  for (const mode of ['all','formulas']) assert.throws(()=>paste(mode),/continuous/);
  assert.equal(p.get('D2'),'');
  await p.act(()=>paste('values'));
  assert.deepEqual([p.get('D2'),p.formula('D2'),p.get('E2')],['30','','3']);
});

test('a failed fill leaves other arrays and the source spill in place', async () => {
  const p = page(loose('Study', [{name:'Data',cells:{D1:900,E1:999}}]));
  await p.type('A1','=SEQUENCE(3)'); await p.type('C1','=SEQUENCE(3)');
  const {store}=p.w.sheets[0], col=store.col(4), before=p.state();
  col.write=()=>{ throw Error('interrupted write'); };
  try { assert.throws(()=>p.command('fillRight',2,0,3,1),/interrupted write/); }
  finally { delete col.write; }
  assert.deepEqual(p.state(),before);
  for (const c of [0,2]) for (const r of [1,2]) assert.ok(store.readOnly(c,r));
  await p.run('fillRight',2,0,3,1);
  assert.equal(p.get('E3'),'3');
  await p.undo(); assert.deepEqual(p.state(),before);
});

test('Fill cannot turn a formula awaiting review into a usable copy of the local result', async () => {
  const p = page(await excelWithResults([{name:'Data', cells:{A1:5,B1:['$A$1*2',901],B2:30,C2:4}}]));
  await p.settled();
  const store=p.w.sheets[0].store;
  assert.equal(p.calc.state.status,'review');
  assert.throws(()=>p.command('fillDown',1,0,1,2),/saved|hold|viewing only|review/i);
  assert.throws(()=>new WorksheetClipboard().capture(store,[0],[1],'copy'),/saved|hold|viewing only|review/i);
  assert.equal(p.get('B2'),'30');
  await p.act(()=>p.calc.accept(p.calc.state.generation));
  await p.run('fillDown',1,0,1,2); assert.equal(p.get('B2'),'10');
  await p.undo(); assert.equal(p.get('B2'),'30');
  await p.type('C1','=1/0'); await p.run('fillDown',2,0,1,2);
  assert.equal(p.formula('C2'),'1/0');
});

test('a Cut carries the result for Paste Special and never inserts literal formula text', async () => {
  const p=page(loose('Study',[{name:'Data',cells:{A2:17}}]));
  await p.type('A1','=40+2');
  const store=p.w.sheets[0].store,clip=new WorksheetClipboard();
  const text=clip.capture(store,[0],[0],'cut',true); clip.written('cut',31);
  await p.type('A1','');
  for (const mode of ['all','formulas','values']) {
    await p.act(()=>clip.paste(store,worksheetView(store).pasteAt(0,1),{mode,text,changeCount:31}));
    assert.deepEqual([p.formula('A2'),p.get('A2'),store.kind(0,1)],['','42','number']);
    await p.undo(); assert.equal(p.get('A2'),'17');
  }
});

test('a paste of array formulas preserves dates at the anchor and at each child through recovery', async () => {
  const cells=[1,2,3].map(row=>({col:1,row,kind:'datetime',text:'2021-08-11'}));
  const data={name:'Dates',formulaCount:0,sheets:[{name:'Data',rows:20,columns:5,headerRow:false,cells}]};
  const p=page(data);
  await p.type('A1','=SEQUENCE(3,1,45000)');
  const {store}=p.w.sheets[0],clip=new WorksheetClipboard(),text=clip.capture(store,[0,1,2],[0],'copy');
  clip.written('copy',17);
  await p.act(()=>clip.paste(store,worksheetView(store).pasteAt(1,1),{mode:'formulas',text,changeCount:17}));
  const dates=q=>[2,3,4].map(row=>q.get('B'+row));
  const wanted=[15,16,17].map(d=>'2023-03-'+d+' 00:00:00');
  assert.deepEqual(dates(p),wanted);
  const restored=page(data,UK,p.steps); await restored.settled();
  assert.deepEqual(dates(restored),wanted);
  await p.undo(); assert.deepEqual(dates(p),Array(3).fill('2021-08-11'));
  await p.redo(); assert.deepEqual(dates(p),wanted);
});

test('Copy into a column of dates with no explicit number format follows typed formula entry', async () => {
  const value={col:1,row:1,kind:'datetime',text:'2021-08-11'};
  const data={name:'Dates',formulaCount:0,sheets:[{name:'Data',rows:20,columns:5,headerRow:false,cells:[value]}]};
  const p=page(data);
  await p.type('A1','=45000');
  const {store}=p.w.sheets[0],clip=new WorksheetClipboard();
  const text=clip.capture(store,[0],[0],'copy');
  clip.written('copy',17);
  await p.act(()=>clip.paste(store,worksheetView(store).pasteAt(1,1),{mode:'formulas',text,changeCount:17}));
  assert.deepEqual([p.get('B2'),store.kind(1,1)],['2023-03-15 00:00:00','datetime']);
  const restored=page(data,UK,p.steps);
  await restored.settled();
  assert.equal(restored.get('B2'),'2023-03-15 00:00:00');
  await p.undo(); assert.equal(p.get('B2'),'2021-08-11');
});

test('formula Copy takes an array and its spill reference together, leaving room for the new result', async () => {
  const p = page(loose('Study', [{name: 'Data', cells: {A1: 3, B1: 2, D2: 777, D3: 888}}]));
  await p.type('C1', '=SEQUENCE(A1,1,10)'); await p.type('C5', '=SUM(C1#)');
  const {store} = p.w.sheets[0], clip = new WorksheetClipboard(), before = p.state();
  const text = clip.capture(store, [0, 1, 2, 3, 4], [2], 'copy'); clip.written('copy', 1);
  await p.act(() => clip.paste(store, worksheetView(store).pasteAt(3, 0), {mode: 'formulas', text, changeCount: 1}));
  const check = q => assert.deepEqual(['D1', 'D2', 'D3', 'D5'].map(cell => q.get(cell)), ['10', '11', '', '21']);
  check(p);
  await p.undo(); assert.deepEqual(p.state(), before); await p.redo(); check(p);
  const q = await reopenedOnce(p); check(q);
  await q.type('B1', '4');
  assert.deepEqual([q.get('D4'), q.get('D5'), q.get('C5')], ['13', '46', '33']);
});

test('formula Copy moves each reference from its own cell, while Paste Values and foreign text stay literal', async () => {
  const p = page(loose('Study', [{name: 'Data', cells: {B1: 7, C1: 11, A2: 4, A4: 20, A5: 30, E4: -1, F4: -2}}]));
  await p.type('D2', '=$A2+B$1'); await p.type('E2', '=D2*2');
  const {store} = p.w.sheets[0], clip = new WorksheetClipboard();
  const text = clip.capture(store, [1], [3, 4], 'copy');
  clip.written('copy', 17);
  const paste = (row, mode, options = {}, range) => p.act(() =>
    clip.paste(store, worksheetView(store).pasteAt(4, row, range), {mode, text, changeCount: 17, ...options}));
  const before = p.state();
  await paste(3, 'formulas', {}, {x: 4, y: 3, width: 2, height: 2});
  const check = q => {
    assert.deepEqual(['E4', 'F4', 'E5', 'F5'].map(cell => q.formula(cell)), ['$A4+C$1', 'E4*2', '$A5+C$1', 'E5*2']);
    assert.deepEqual(['E4', 'F4', 'E5', 'F5'].map(cell => q.get(cell)), ['31', '62', '41', '82']);
  };
  check(p);
  await p.undo(); assert.deepEqual(p.state(), before, 'one Undo for the whole paste');
  await p.redo(); check(p);
  await paste(5, 'values');
  await paste(6, 'formulas', {changeCount: 18});
  await paste(7, 'formulas', {changeCount: 19, text: '=A2*100'});
  const q = await reopenedOnce(p); check(q);
  await q.type('A2', '100'); await q.type('A4', '50');
  assert.deepEqual([q.get('E2'), q.get('E4'), q.get('F4')], ['214', '61', '122']);
  for (const row of [6, 7]) assert.deepEqual(['E', 'F'].map(c => [q.get(c + row), q.formula(c + row)]), [['11', ''], ['22', '']]);
  assert.deepEqual([q.get('E8'), q.formula('E8'), q.w.sheets[0].store.kind(4, 7)], ['=A2*100', '', 'text']);
});

test('formula Copy rejects the entire block if the last reference would move above row 1', async () => {
  const p = page(loose('Study', [{name: 'Data', cells: {A1: 11, B1: 12, C1: 5}}]));
  await p.type('D2', '=$C$1+1'); await p.type('E2', '=$C1+2');
  const {store} = p.w.sheets[0], clip = new WorksheetClipboard(), before = p.state();
  const text = clip.capture(store, [1], [3, 4], 'copy');
  clip.written('copy', 1);
  assert.throws(() => clip.paste(store, worksheetView(store).pasteAt(0, 0), {mode: 'formulas', text, changeCount: 1}),
    /outside|reference|#REF!|worksheet dimensions/i);
  assert.deepEqual(p.state(), before);
  await p.undo(); assert.equal(p.formula('E2'), '', 'the rejected paste added no Undo step');
});

test('Copy and Fill leave an unchanged formula on hold, including implicit intersections and spill references', async () => {
  for (const [source, target, spill, dynamic] of [
    ['A1:A2+1', 'A2:A3+1'],
    ['a001:a002+1', 'a2:a3+1'],
    ['A1+1', 'A2+1'],
    ['SUM(_xlfn.ANCHORARRAY(A1))+1', 'SUM(_xlfn.ANCHORARRAY(A2))+1', true],
    ['_xlfn.SEQUENCE(1,1,A1+1)', '_xlfn.SEQUENCE(1,1,A2+1)', false, true],
  ]) {
    const input = (row, n) => spill ? ['_xlfn.SEQUENCE(1,1,' + n + ')', n, 'A' + row + ':A' + row] : n;
    const p = page(await excelWithResults([{name: 'Data', cells: {
      A1: input(1, 3), A2: input(2, 8), A3: input(3, 1),
      B1: [source, 4, dynamic ? 'B1:B1' : undefined], B2: [target, 901, dynamic ? 'B2:B2' : undefined],
      C1: 3, C2: ['IFERROR(N(B2),-711)', 901],
    }}]));
    await p.settled();
    const {store} = p.w.sheets[0], clip = new WorksheetClipboard();
    const held = q => {
      assert.equal(q.calc.state.status, 'review', target);
      assert.equal(q.formula('B2'), target);
      assert.equal(!!q.w.sheets[0].store.dynamicAnchor(1, 1), !!dynamic);
      assert.deepEqual(q.calc.holds.held, [[0, 1, 1]]);
      const seen = readings(q, {range: {x: 2, y: 0, width: 1, height: 2}});
      for (const reader of ['analysis', 'R data frame', 'R list', 'Tutor', 'AI Assist', 'summary'])
        assert.match(seen[reader], /viewing only|hold|saved|stale|unchecked/i, reader);
    };
    held(p);
    assert.equal(await p.type('B2', store.editorText(1, 1)), false); held(p);
    const text = clip.capture(store, [0], [1], 'copy');
    clip.written('copy', 17);
    const paste = () => clip.paste(store, worksheetView(store).pasteAt(1, 1), {mode: 'formulas', text, changeCount: 17});
    const result = paste();
    if (result.changed) { p.changed(); await p.settled(); }
    held(p); assert.deepEqual(result, {changed: false, message: 'No cells changed'});
    await p.run('fillDown', 1, 0, 1, 3);
    assert.equal(p.get('B3'), '2'); held(p);
    await p.undo(); assert.equal(p.formula('B3'), ''); held(p);
    await p.redo(); assert.equal(p.get('B3'), '2'); held(p);
    const q = await reopenedOnce(p); held(q);
    await q.act(() => q.calc.accept(q.calc.state.generation));
    assert.deepEqual(q.values(2, 1, 2).columns[0].values, ['3', '9']);
    await p.type('B1', '=A1+100'); await p.run('fillDown', 1, 0, 1, 2);
    assert.deepEqual([p.calc.state.status, p.get('C2')], ['ready', '108']);
    await p.undo(); held(p);
  }
});

test('Copy and Fill Right retain a review when only the spelling of the references changes', async () => {
  for (const [source, target] of [
    ['a1:b1+1', 'b1:c1+1'],
    ['A1:b1+1', 'b1:C1+1'],
    ['A1:$C1+1', '$C1:B1+1'],
    ['a1+1', 'b1+1'],
  ]) {
    const p = page(await excelWithResults([{name: 'Data', cells: {
      A1: 3, B1: 8, C1: 1, A4: [source, 4], B4: [target, 901], B5: 3, B6: ['IFERROR(N(B4),-711)', 901],
    }}]));
    await p.settled();
    const {store} = p.w.sheets[0], clip = new WorksheetClipboard(), text = clip.capture(store, [3], [0], 'copy');
    clip.written('copy', 17);
    const held = q => {
      assert.equal(q.calc.state.status, 'review', target);
      assert.deepEqual(q.calc.holds.held, [[0, 1, 3]]);
      assert.equal(q.formula('B4'), target);
      const seen = readings(q, {range: {x: 1, y: 4, width: 1, height: 2}});
      for (const reader of ['analysis', 'R data frame', 'R list', 'Tutor', 'AI Assist', 'summary'])
        assert.match(seen[reader], /viewing only|hold|saved|stale|unchecked/i, reader);
    };
    held(p);
    for (const col of [0, 1]) {
      const result = clip.paste(store, worksheetView(store).pasteAt(col, 3), {mode: 'formulas', text, changeCount: 17});
      if (result.changed) { p.changed(); await p.settled(); }
      held(p); assert.equal(result.changed, false);
    }
    await p.run('fillRight', 0, 3, 3, 1);
    assert.equal(p.get('C4'), '2'); held(p);
    await p.undo(); assert.equal(p.formula('C4'), ''); held(p);
    await p.redo(); held(p);
    const q = await reopenedOnce(p); held(q);
    await q.act(() => q.calc.accept(q.calc.state.generation));
    assert.equal(q.get('B6'), '9');
  }
});

test('a change of case inside a quoted value is a real replacement on Fill Right', async () => {
  const p = page(await excelWithResults([{name: 'Data', cells: {
    A1: 3, B1: 8, A4: ['a1+EXACT("a1","a1")', 4], B4: ['B1+EXACT("A1","a1")', 8],
  }}]));
  await p.settled();
  assert.equal(p.get('B4'), '8');
  await p.run('fillRight', 0, 3, 2, 1);
  assert.equal(p.get('B4'), '9');
  await p.undo(); assert.equal(p.get('B4'), '8');
  await p.redo(); assert.equal((await reopenedOnce(p)).get('B4'), '9');
});

test('Copy and Fill leave an existing array in place while its number format changes', async () => {
  const p = page(loose('Study', [{name: 'Data', cells: {}}]));
  await p.run('formatCells', 1, 0, 1, 1, {format: {numberFormat: 'yyyy-mm-dd'}});
  for (const cell of ['B1', 'B2']) await p.type(cell, '=SEQUENCE(1,1,45000)');
  const {store} = p.w.sheets[0], clip = new WorksheetClipboard(), text = clip.capture(store, [0], [1], 'copy');
  clip.written('copy', 17);
  for (const change of [() => p.command('fillDown', 1, 0, 1, 2),
    () => clip.paste(store, worksheetView(store).pasteAt(1, 1), {mode: 'all', text, changeCount: 17})]) {
    assert.ok((await p.act(change)).changed);
    assert.equal(p.get('B2'), '2023-03-15 00:00:00');
    await p.undo(); assert.equal(p.get('B2'), '45000');
    await p.redo(); assert.equal(p.get('B2'), '2023-03-15 00:00:00');
    const q = await reopenedOnce(p);
    assert.ok(q.w.sheets[0].store.dynamicAnchor(1, 1));
    assert.equal(q.get('B2'), '2023-03-15 00:00:00');
    await p.undo();
  }
});

test('formula Fill Down keeps a saved disagreement out of a new formula and its readers even after saving', async () => {
  const p = page(await excelWithResults([
    {name: 'Data', cells: {A1: 2, A2: 3, B1: ['A1*2', 4], B2: ['A2*2', 901], C1: ['IFERROR(B1+1,0)', 5]}},
    {name: 'Other', cells: {A1: ['IFERROR(N(Data!C2),-711)', 0], A2: 13}},
  ]));
  await p.settled();
  const [d] = p.calc.reviewList().differences;
  assert.deepEqual([d.cell, d.previous, d.local], ['Data!B2', '901', '6']);
  const read = (q, first) => {
    const values = readings(q, {range: {x: 0, y: 0, width: 1, height: 2}}, 1);
    for (const reader of ['analysis', 'R data frame', 'R list', 'Tutor', 'AI Assist', 'summary'])
      if (first === null) assert.match(values[reader], /viewing only|hold|saved|stale|unchecked/i, reader);
      else assert.deepEqual(values[reader], [[first, '13']], reader);
  };
  const held = q => {
    assert.equal(q.calc.state.status, 'review');
    assert.equal(q.formula('C2'), 'IFERROR(B2+1,0)');
    assert.equal(q.values(2, 2, 2).uncached, 1);
    read(q, null);
  };
  read(p, '0');
  await p.run('fillDown', 2, 0, 1, 2); held(p);
  await p.undo(); read(p, '0');
  await p.redo(); held(p);
  const q = await reopenedOnce(p); held(q);
  await q.act(() => q.calc.accept(q.calc.state.generation)); read(q, '7');
  await q.type('A2', '9'); read(q, '19');
});

test('rows, columns and worksheets change after a formula was typed: it follows, and Undo and Redo bring back each reading', async () => {
  const cells = {A1: 1, A2: 2, A3: 3};
  for (const [kind, p, more] of [['a new workbook', page(loose('Untitled', [{name: 'Sheet 1', cells}, {name: 'Other', cells: {A1: 10}}])), {}],
    ['an Excel workbook', await excel([{name: 'Sheet 1', cells: {...cells, G1: '=A3*100'}}, {name: 'Other', cells: {A1: 10}}]), {file: true}]]) {
    await p.type('C1', '=SUM(A1:A3)'); await p.type('D1', '=Other!A1+C1'); await p.type('E2', '=SEQUENCE(2)*A2');
    const steps = [
      ['a row above', () => p.run('insertRow', 0, 0), ['C2 =SUM(A2:A4) 6', 'D2 =Other!A1+C2 16', 'E3 =SEQUENCE(2)*A3 2'], 'G2 =A4*100 300'],
      ['a row inside the range', () => p.run('insertRow', 0, 2), ['C2 =SUM(A2:A5) 6', 'D2 =Other!A1+C2 16', 'E4 =SEQUENCE(2)*A4 2'], 'G2 =A5*100 300'],
      ['a column before', () => p.run('insertColumn', 0, 0), ['D2 =SUM(B2:B5) 6', 'E2 =Other!A1+D2 16', 'F4 =SEQUENCE(2)*B4 2'], 'H2 =B5*100 300'],
      ['a row deleted', () => p.run('deleteRow', 0, 2), ['D2 =SUM(B2:B4) 6', 'E2 =Other!A1+D2 16', 'F3 =SEQUENCE(2)*B3 2'], 'H2 =B4*100 300'],
      ['a formula typed after these', () => p.type('G1', '=COUNT(B1:B9)+Other!A1'), ['D2 =SUM(B2:B4) 6', 'E2 =Other!A1+D2 16', 'F3 =SEQUENCE(2)*B3 2', 'G1 =COUNT(B1:B9)+Other!A1 13'], 'H2 =B4*100 300'],
      ['a worksheet renamed', () => p.run('renameSheet', 0, 0, 1, 1, {name: 'Two words'}, 1),
        ['D2 =SUM(B2:B4) 6', "E2 ='Two words'!A1+D2 16", 'F3 =SEQUENCE(2)*B3 2', "G1 =COUNT(B1:B9)+'Two words'!A1 13"], 'H2 =B4*100 300'],
      ['a formula edited after these', () => p.type('D2', '=SUM(B2:B4)*2'),
        ['D2 =SUM(B2:B4)*2 12', "E2 ='Two words'!A1+D2 22", 'F3 =SEQUENCE(2)*B3 2', "G1 =COUNT(B1:B9)+'Two words'!A1 13"], 'H2 =B4*100 300'],
      ['a worksheet inserted', () => p.run('insertSheet', 0, 0),
        ['D2 =SUM(B2:B4)*2 12', "E2 ='Two words'!A1+D2 22", 'F3 =SEQUENCE(2)*B3 2', "G1 =COUNT(B1:B9)+'Two words'!A1 13"], 'H2 =B4*100 300'],
    ];
    const states = [reading(p)];
    for (const [what, act, formulas, file] of steps) {
      await act();
      states.push([...formulas, ...more.file ? [file] : []].map(x => 'Sheet 1!' + x).sort());
      assert.deepEqual(reading(p), states.at(-1), kind + ', ' + what);
    }
    // Back and forth one by one, and then all at once without waiting for an answer.
    const count = steps.length;
    for (let i = count; i-- > 0;) { await p.undo(); assert.deepEqual(reading(p), states[i], `${kind}, back to ${i}`); }
    for (let i = 1; i <= count; i++) { await p.redo(); assert.deepEqual(reading(p), states[i], `${kind}, again to ${i}`); }
    for (let i = count; i-- > 0;) { p.w.undo(); p.w.changed(); }
    await p.settled(); assert.deepEqual(reading(p), states[0], kind + ', all back at once');
    for (let i = 0; i < count; i++) { p.w.redo(); p.w.changed(); }
    await p.settled(); assert.deepEqual(reading(p), states[count], kind + ', all again at once');
    for (const deleted of [false, true]) {
      if (deleted) await p.run('deleteSheet', 0, 0, 1, 1, {confirmed: true}, 2);
      const now = reading(p);
      if (deleted) assert.ok(now.includes('Sheet 1!E2 =#REF!A1+D2 #REF!'), 'what named the deleted worksheet: ' + now);
      const again = page((await p.save()).opened);
      await again.settled();
      // Excel reads #REF! in a file only without the cells of the worksheet that is gone.
      assert.deepEqual(reading(again), now.map(x => x.replaceAll('#REF!A1', '#REF!')), kind + ', saved and opened again');
      assert.equal(again.calc.state.held, undefined);
    }
  }
});

test('rows and columns go through the cells that an array fills, with the row of its formula too, and back', async () => {
  const cells = {A1: 1, A2: 2, A3: 3, A4: 4, B1: 10, B2: 20, B3: 30, B4: 40, H12: 'end'};
  for (const [kind, p] of [['a new workbook', page(loose('Untitled', [{name: 'Sheet 1', cells}]))], ['an Excel workbook', await excel([{name: 'Sheet 1', cells}])]]) {
    await p.type('C1', '=A1:A4+B1:B4'); await p.type('D1', '=SUM(C1:C4)'); await p.type('E8', '=SEQUENCE(2,3)');
    const shown = () => [...reading(p), ['C1', 'C2', 'C3', 'C4', 'C5', 'C6'].map(x => p.get(x)).join(' ').trim()], states = [shown()];
    assert.deepEqual(states[0], ['Sheet 1!C1 =A1:A4+B1:B4 11', 'Sheet 1!D1 =SUM(C1:C4) 110', 'Sheet 1!E8 =SEQUENCE(2,3) 1', '11 22 33 44'], kind);
    const steps = [
      ['a row in the middle', () => p.run('insertRow', 0, 2), ['C1 =A1:A5+B1:B5 11', 'D1 =SUM(C1:C5) 110', 'E9 =SEQUENCE(2,3) 1'], '11 22 0 33 44'],
      ['a value in that row', () => p.type('A3', '100'), ['C1 =A1:A5+B1:B5 11', 'D1 =SUM(C1:C5) 210', 'E9 =SEQUENCE(2,3) 1'], '11 22 100 33 44'],
      ['two rows deleted', () => p.run('deleteRow', 0, 3, 1, 2), ['C1 =A1:A3+B1:B3 11', 'D1 =SUM(C1:C3) 133', 'E7 =SEQUENCE(2,3) 1'], '11 22 100'],
      ['a column through the second array', () => p.run('insertColumn', 5, 0), ['C1 =A1:A3+B1:B3 11', 'D1 =SUM(C1:C3) 133', 'E7 =SEQUENCE(2,3) 1'], '11 22 100'],
      ['the row of the first formula deleted', () => p.run('deleteRow', 0, 0), ['E6 =SEQUENCE(2,3) 1'], ''],
    ];
    for (const [what, act, formulas, column] of steps) {
      await act();
      assert.equal(p.calc.state.status, 'ready', `${kind}, ${what}: ${p.calc.state.message}`);
      assert.deepEqual(shown(), [...formulas.map(x => 'Sheet 1!' + x), column], kind + ', ' + what);
      assert.deepEqual(['F', 'G', 'H'].map(x => p.get(x + formulas.at(-1).slice(1, 2))), ['2', '3', ''], `${kind}, ${what}: the second array`);
      states.push(shown());
    }
    for (let i = steps.length; i-- > 0;) { await p.undo(); assert.deepEqual(shown(), states[i], `${kind}, back to ${i}`); }
    for (let i = 1; i <= steps.length; i++) { await p.redo(); assert.deepEqual(shown(), states[i], `${kind}, again to ${i}`); }
    for (let i = steps.length; i-- > 3;) await p.undo();
    const again = page((await p.save()).opened);
    await again.settled();
    assert.deepEqual(reading(again), reading(p), kind + ', saved and opened again');
  }
});

test('an analysis writes its results into columns of their own beside typed formulas: these follow, and so does the file', async () => {
  for (const p of [page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 1, A2: 2, A3: 3}}])), await excel([{name: 'Sheet 1', cells: {A1: 1, A2: 2, A3: 3, F1: '=A1*5'}}])]) {
    await p.type('B1', '=A1:A3*2'); await p.type('D1', '=SUM(B1:B3)');
    const store = p.w.sheets[0].store, before = reading(p);
    const frames = [{columns: 1, cells: ['fitted', '1.5', '2.5', '3.5'].map((text, row) => ({col: 0, row, text, kind: row ? 'number' : 'text'})), lengths: [3], missingIndicator: '', placement: 'AfterSelection'}];
    const plan = planWriteBack(store, frames, 'AfterSelection', {firstRow: 1, lastRow: 3, columns: [0]}, {backed: p.w.backed});
    assert.deepEqual(plan.inserts, [{col: 1, count: 1}]);
    await p.act(() => store.apply(plan.edits, Math.max(store.rows, plan.rows), Math.max(store.columns.length, plan.cols), plan.inserts));
    const now = [...before.some(x => x.includes('F1')) ? ['G1 =A1*5 5'] : [], 'C1 =A1:A3*2 2', 'E1 =SUM(C1:C3) 12'].map(x => 'Sheet 1!' + x).sort();
    assert.deepEqual(reading(p), now);
    assert.deepEqual(['B1', 'B2', 'B3', 'C3'].map(x => p.get(x)), ['1.5', '2.5', '3.5', '6']);
    const again = page((await p.save()).opened);
    await again.settled();
    assert.deepEqual(reading(again), now);
    assert.deepEqual(['A3', 'B3', 'C3'].map(x => again.get(x)), ['3', '3.5', '6']);
    await p.undo();
    assert.deepEqual(reading(p), before);
  }
});

test('a text file, typed dates, hidden rows and a values-only copy: formulas read what the worksheet shows', async () => {
  const p = page(csvWorkbook('group,score,visit\na,4,\nb,6,\na,,\n', 'visits.csv'));
  await p.act(() => p.w.sheets[0].store.apply([], 100, 9));
  await p.type('C2', '2026-12-01'); await p.type('C3', '2026-12-08');
  await p.type('E1', '=AVERAGE(B2:B4)'); await p.type('E2', '=COUNTIF(A2:A4,"a")'); await p.type('E3', '=C3-C2'); await p.type('E4', '=C2+1');
  await p.type('F1', '=SUBTOTAL(109,B2:B4)'); await p.type('G2', '=B2:B4*2');
  const now = ['E1 =AVERAGE(B2:B4) 5', 'E2 =COUNTIF(A2:A4,"a") 2', 'E3 =C3-C2 7', 'E4 =C2+1 46358', 'F1 =SUBTOTAL(109,B2:B4) 10', 'G2 =B2:B4*2 8'].map(x => 'visits!' + x);
  assert.deepEqual(reading(p), now);
  assert.deepEqual(['G2', 'G3', 'G4'].map(x => p.get(x)), ['8', '12', '0'], 'the array fills its cells');
  assert.equal(canSaveTabularDocument(p.w, 'csv'), false, 'a text file cannot hold the formulas');
  await p.run('hideRows', 0, 2);
  assert.equal(p.get('F1'), '4', 'without the hidden row');
  await p.undo();
  assert.deepEqual(reading(p), now);
  const again = page((await p.save()).opened);
  await again.settled();
  assert.deepEqual(reading(again), now.map(x => x.replace('visits!', again.w.sheets[0].name + '!')));
  // A text file's dates are text. A formula reads them as Excel does in the region, and what is no number there is an error of its
  // own cell. A date without its year is another day next year: such a formula is not calculated.
  const study = region => page(csvWorkbook('born,seen,crp\n1979-12-25,2026-02-04,<0.1\n29/02/1960,2026-02-04 10:30,12\n1 Jan 1980,"Dec 29, 2026",3 mg\n25.12.1979,5/6,"1,234"\n', 'study.csv'), region);
  for (const [region, born, seen, crp] of [[UK, ['29214', '21975', '29221', '#VALUE!'], ['46057', '46057.4375', '#VALUE!'], '1234'],
    [US, ['29214', '#VALUE!', '29221', '#VALUE!'], ['46057', '46057.4375', '46385'], '1234'], [Germany, ['29214', '21975', '29221', '29214'], ['46057', '46057.4375', '#VALUE!'], '1.234']]) {
    const s = study(region);
    await s.act(() => s.w.sheets[0].store.apply([], 100, 9));
    await s.type('D2', '=A2:A5*1'); await s.type('E2', '=B2:B4+0'); await s.type('F2', '=C2:C5*1'); await s.type('G2', '=B5+0'); await s.type('H2', '=COUNTIF(A2:A5,"25/12/1979")');
    assert.deepEqual(['D2', 'D3', 'D4', 'D5'].map(x => s.get(x)), born, region.order + region.currency);
    assert.deepEqual(['E2', 'E3', 'E4'].map(x => s.get(x)), seen, region.order + region.currency);
    assert.deepEqual(['F2', 'F3', 'F4', 'F5', 'G2'].map(x => s.get(x)), ['#VALUE!', '12', '#VALUE!', crp, '#UNSUPPORTED!'], region.order + region.currency);
    assert.equal(s.get('H2'), region === UK ? '1' : region === US ? '0' : '2');
    assert.match(s.w.sheets[0].store.whyUnusable(6, 1), /^Cell G2 holds a formula that StatsDirect does not calculate\. It may read a date without its year/);
    assert.deepEqual(s.values(3, 2, 2).columns[0].values, ['29214'], 'an analysis takes the result');
  }
  // An older Excel file is opened as a copy of its values.
  const copy = page({...loose('Old.xls', [{name: 'Data', cells: {A1: 1, A2: 2}}]), dataCopy: true, id: 'old'});
  await copy.type('B1', '=SUM(A1:A2)');
  assert.equal(copy.get('B1'), '3');
});

test('refused, and nothing is lost: part of a row, results on hold, a formula that cannot be entered', async () => {
  const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 1, A2: 2, A3: 3, B3: 5}}]));
  await p.run('insertCells', 1, 0, 1, 1, {direction: 'down'}); // before a formula is typed, single cells can be shifted
  await p.type('C1', '=SUM(B1:B9)');
  const before = [reading(p), p.w.revision];
  await assert.rejects(p.run('insertCells', 0, 0, 1, 1, {direction: 'down'}), /single cells cannot be shifted until the workbook is saved and opened again/);
  await assert.rejects(p.type('D1', '=SUM('), /./);
  await assert.rejects(p.type('D1', '=NOSUCH(A1)'), /./);
  assert.deepEqual([reading(p), p.w.revision], before);
  const again = page((await p.save()).opened);
  await again.settled();
  await again.run('insertCells', 1, 0, 1, 1, {direction: 'down'});
  assert.match(again.calc.state.message, /^Formula results are on hold\. /);
  assert.equal((await again.save()).opened.sheets[0].cells.find(x => x.formula).formula, 'SUM(B2:B10)', 'the file still follows the move');
});

test('cells are copied with their results or not at all, while these are worked out and once the calculation has stopped', async () => {
  const copied = (p, cols, rows = [0]) => { try { return new WorksheetClipboard().capture(p.w.sheets[0].store, rows, cols, 'token'); } catch (e) { return e.message; } };
  const waits = cell => `Cell ${cell} is still being calculated. Try again in a moment.`;
  const opened = page(await excelWithResults([{name: 'Data', cells: {A1: 2, A2: 3, B1: ['A1*3', 6], C1: ['A2*3', 9]}}]));
  assert.deepEqual([copied(opened, [0, 1, 2]), copied(opened, [0], [0, 1])], [waits('B1'), '2\n3'], 'just opened');
  const typed = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 2, A2: 3}}]));
  await typed.type('B1', '=A1*3'); await typed.type('C1', '=A2*3');
  for (const p of [opened, typed]) {
    await p.settled();
    assert.equal(copied(p, [0, 1, 2]), '2\t6\t9');
    p.w.sheets[0].store.type([[0, 0, '5']]); p.changed();
    assert.deepEqual([copied(p, [0, 1, 2]), copied(p, [2]), copied(p, [0], [0, 1])], [waits('B1'), waits('C1'), '5\n3']);
    await p.settled();
    assert.equal(copied(p, [0, 1, 2]), '5\t15\t9');
  }
  await opened.run('insertCells', 0, 1, 1, 1, {direction: 'down'});
  assert.match(opened.calc.state.message, /^Formula results are on hold\. /);
  assert.deepEqual([copied(opened, [0, 1, 2]), copied(opened, [0])], [opened.calc.state.message, '5']);
  // An empty cell that an array may still fill.
  await typed.type('D1', '=SEQUENCE(A1-3)');
  typed.w.sheets[0].store.type([[0, 0, '7']]); typed.changed();
  assert.deepEqual([copied(typed, [3], [2, 3]), copied(typed, [0], [2, 3])], [waits('D3'), '\n\n']);
  await typed.settled();
  assert.equal(copied(typed, [3], [2, 3]), '3\n4');
  // A result for viewing only is never copied. After an insertion its mark stands in the old place until results are in: the cell there can be copied.
  await typed.type('C1', '=TODAY()');
  assert.equal(copied(typed, [2]), typed.w.sheets[0].store.whyUnusable(2, 0) + ' Copy other cells.');
  worksheetAction(typed.w, 0, block(1, 0), 'insertColumn'); typed.changed();
  typed.w.sheets[0].store.type([[1, 0, '1'], [2, 1, '8']]); typed.changed();
  worksheetAction(typed.w, 0, block(1, 0), 'insertColumn'); typed.changed();
  assert.deepEqual([copied(typed, [2]), copied(typed, [4])], ['1', waits('E1')]);
});

test('a worksheet is printed with the results of its last formulas or not at all', async () => {
  const waits = what => what + ' is still being calculated. Try again in a moment.';
  const print = (p, selection) => { try { return [...worksheetPrintHTML(p.w.sheets[0].store, selection).matchAll(/<td>(.*?)<\/td>/g)].map(m => m[1]).join(' '); } catch (e) { return e.message; } };
  const now = (p, ...cells) => { p.w.sheets[0].store.type(cells); p.changed(); };
  for (const hidden of [false, true]) {
    const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 2, A2: 3, A3: 4}}]));
    if (hidden) await p.run('hideRows', 0, 1, 1, 1);
    // Below the data, and then to the right of them.
    now(p, [0, 3, '=SUM(A1:A3)']);
    assert.deepEqual([print(p), print(p, {columns: [0]}), print(p, {range: {x: 0, y: 0, width: 1, height: 1}})], [waits('Cell A4'), waits('Cell A4'), '2']);
    await p.settled();
    assert.equal(print(p), hidden ? '2 4 9' : '2 3 4 9');
    now(p, [1, 0, '=A1*3']);
    assert.equal(print(p), waits('Cell B1'));
    await p.settled();
    assert.equal(print(p), hidden ? '2 6 4  9 ' : '2 6 3  4  9 ');
    // An array that may reach further than the data do now.
    await p.type('B1', '=SEQUENCE(A1)');
    now(p, [0, 0, '6']);
    assert.equal(print(p), waits('The worksheet'));
    await p.settled();
    assert.equal(print(p, {columns: [1]}), hidden ? '1 3 4 5 6' : '1 2 3 4 5 6');
  }
});

test('a cell that an array fills names the cell to edit, whatever is typed there', async () => {
  const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 1}}]));
  await p.type('B2', '=SEQUENCE(3,2)');
  const before = [reading(p), p.w.revision];
  for (const text of ['=1+1', '7', '']) await assert.rejects(p.type('C3', text), {message: 'Spill result. Edit B2 to change this array.'}, text);
  assert.deepEqual([reading(p), p.w.revision], before);
});

test('Replace can make a text of a date or a time, and the formulas go on', async () => {
  const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {C1: 1}}])), {store} = p.w.sheets[0];
  for (const [cell, text] of [['A1', '5 Jan 2026'], ['A2', '14:30'], ['B1', '=A1+1'], ['B2', '=A2*24'], ['B3', '=C1+1']]) await p.type(cell, text);
  const shown = () => [store.kind(0, 0), store.kind(0, 1), ...['B1', 'B2', 'B3'].map(cell => p.get(cell))];
  const steps = [['2026', '2025', ['datetime', 'timespan', '45663', '14.5', '2']], ['2025', '1025', ['text', 'timespan', '#VALUE!', '14.5', '2']],
    [':30', ':99', ['text', 'text', '#VALUE!', '15.65', '2']], ['1025', '2024', ['text', 'text', '45297', '15.65', '2']]];     // Excel reads 14:99:00 as 15:39
  for (const [query, replacement, after] of steps) {
    await p.run('replace', 0, 0, 1, 1, {query, replacement, all: true});
    assert.deepEqual([shown(), p.calc.problem ?? ''], [after, ''], replacement);
  }
  for (const [, , before] of steps.slice(0, -1).reverse()) { await p.undo(); assert.deepEqual(shown(), before); }
});

test('a new worksheet can take the name of one that is gone, also when none of the file is left', async () => {
  const p = page(await excelWithResults([{name: 'Data', cells: {A1: 1, B1: ['A1+1', 2]}}, {name: '~1', cells: {A1: 5, B1: ['Data!A1+1', 2]}}]));
  await p.settled();
  const change = (kind, sheet, options) => p.run(kind, 0, 0, 1, 1, options, sheet);
  await change('renameSheet', 0, {name: '~2'}); await change('renameSheet', 1, {name: 'Data'}); await change('insertSheet', 1, {});
  await p.type('A4', '=1+1'); await p.save();
  await change('deleteSheet', 0, {confirmed: true}); await change('deleteSheet', p.w.sheets.findIndex(s => s.name === 'Data'), {confirmed: true});
  await change('renameSheet', 0, {name: 'data'});
  await p.type('A1', '4'); await p.type('B1', '=data!A1*2');
  const again = page((await p.save()).opened); await again.settled();
  assert.deepEqual(again.w.sheets.map(s => s.name), ['data']);
  assert.deepEqual([again.formula('B1'), again.get('B1')], ['data!A1*2', '8']);
});

test('a result reads as the format of its cell says, the same when the workbook is opened again', async () => {
  const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 0.5}}])), {store} = p.w.sheets[0];
  const formats = ['dd/mm/yyyy', 'd mmm yyyy hh:mm', 'h:mm', '[h]:mm:ss', '0.00', ''], values = ['0.5', '0', '1', '1.25', '30', '61.75', '46385', '-0.25', '-3', '2958466', '0.25'];
  await p.settled();
  formats.forEach((numberFormat, i) => numberFormat && store.formats.set('1,' + i, {numberFormat}));
  for (let i = 0; i < formats.length; i++) await p.type('B' + (i + 1), '=A1*2');
  const shown = s => formats.map((_, i) => s.kind(1, i) + ' ' + s.get(1, i));
  for (const value of values) {
    await p.type('A1', value);
    const again = page((await p.save()).opened); await again.settled();
    assert.deepEqual(shown(store), shown(again.w.sheets[0].store), value);
    if (value === '30') assert.deepEqual(shown(store), ['datetime 1900-02-29 00:00:00', 'datetime 1900-02-29 00:00:00', 'datetime 1900-02-29 00:00:00', 'timespan 60.00:00:00', 'number 60', 'number 60']);
    if (value === '0.25') assert.deepEqual(shown(store), ['number 0.5', 'number 0.5', 'timespan 12:00:00', 'timespan 12:00:00', 'number 0.5', 'number 0.5']);
  }
  // A format that the cell is given later counts from the next result on.
  await p.run('formatCells', 1, 4, 1, 1, {format: {numberFormat: 'yyyy-mm-dd'}}); await p.type('A1', '23013.5');
  assert.deepEqual([store.kind(1, 4), store.get(1, 4)], ['datetime', '2026-01-05 00:00:00']);
});

// A number as the R import writes it: 62, or 0x1.f000p+5 where a decimal would not be exact.
const rValue = text => { const m = /^0x([\da-f])\.?([\da-f]*)p([+-]\d+)$/i.exec(text); return m ? parseInt(m[1] + m[2], 16) * 2 ** (Number(m[3]) - 4 * m[2].length) : Number(text); };
test('a format taken off a date, or given to a number, counts at once: R and the analyses get what they get from the opened file', async () => {
  const typed = async () => {
    const p = page(loose('Untitled', [{name: 'Data', cells: {A1: 45001, A2: 45002, A3: 45003, A4: 45004}}]));
    await p.settled(); await p.run('formatCells', 1, 0, 1, 4, {format: {numberFormat: 'yyyy-mm-dd'}});
    for (let row = 1; row <= 4; row++) await p.type('B' + row, '=A' + row);
    return p;
  };
  const imported = async () => {
    const cells = Object.fromEntries([1, 2, 3, 4].flatMap(row => [['A' + row, 45000 + row], ['B' + row, ['A' + row, 45000 + row, undefined, 'yyyy-mm-dd']]]));
    const p = page(await excelWithResults([{name: 'Data', cells}])); p.w.sheets[0].store.headerRow = false; await p.settled();
    return p;
  };
  const days = {type: 'Date', values: [19432, 19433, 19434, 19435]}, numbers = [60, 61, 62, 62.000000001];
  const inR = p => { const [{type, values}] = worksheetRImport(p.w, 0, {range: {x: 1, y: 0, width: 1, height: 4}}, 'selected').columns; return {type, values: values.map(rValue)}; };
  const again = async p => { const q = page((await p.save()).opened); q.w.sheets[0].store.headerRow = false; await q.settled(); return q; };
  // The same for R, for an analysis and for the file that is opened again.
  const same = async (p, expected, what) => {
    const q = await again(p);
    for (const [x, state] of [[p, ' as it stands'], [q, ' opened again']]) {
      assert.deepEqual(inR(x), expected, what + state);
      if (expected.type === 'double') assert.deepEqual(x.values(1, 1, 4).columns[0].values.map(Number), expected.values, what + state);
    }
    assert.deepEqual(p.values(1, 1, 4).columns, q.values(1, 1, 4).columns, what);
    assert.deepEqual([p.calc.holds.held, q.calc.holds.held], [[], []], what);
  };
  for (const make of [typed, imported]) for (const numberFormat of ['General', '0.00']) {
    const p = await make(), what = make.name + ', ' + numberFormat;
    await same(p, days, what + ', as dates');
    await p.run('formatCells', 1, 0, 1, 4, {format: {numberFormat}});
    await same(p, {type: 'double', values: [45001, 45002, 45003, 45004]}, what + ', without the date format');
    for (const [i, number] of numbers.entries()) await p.type('A' + (i + 1), String(number));
    await same(p, {type: 'double', values: numbers}, what + ', with other numbers');
    for (let i = 0; i < 4; i++) await p.undo();
    await same(p, {type: 'double', values: [45001, 45002, 45003, 45004]}, what + ', numbers taken back');
    await p.undo(); await same(p, days, what + ', format taken back');
    await p.redo(); await same(p, {type: 'double', values: [45001, 45002, 45003, 45004]}, what + ', format made again');
    for (let i = 0; i < 4; i++) await p.redo();
    await same(p, {type: 'double', values: numbers}, what + ', all made again');
    // The numbers themselves, given the format of a date and relieved of it.
    await p.run('formatCells', 0, 0, 1, 4, {format: {numberFormat: 'yyyy-mm-dd h:mm'}});
    const q = await again(p), shown = x => [0, 1, 2, 3].map(r => x.w.sheets[0].store.kind(0, r) + ' ' + x.w.sheets[0].store.get(0, r));
    assert.deepEqual(shown(p), shown(q), what);
    assert.deepEqual(shown(p).slice(1), ['datetime 1900-03-01 00:00:00', 'datetime 1900-03-02 00:00:00', 'datetime 1900-03-02 00:00:00'], what);
    await same(p, {type: 'double', values: numbers}, what + ', beside dates');
    await p.run('formatCells', 0, 0, 1, 4, {format: {numberFormat}});
    assert.deepEqual([1, 2, 3, 4].map(row => Number(p.get('A' + row))), numbers, what);
  }
});

test('results of dates and times that Excel saved are its own, to the last digit', async () => {
  // Two clock times of a clinic's worksheet and the time between them: a day has more digits than a text to the millisecond gives back.
  const cells = {}, rows = 60, minutes = (row, first, step, span) => first + (row * step) % span;
  for (let row = 1; row <= rows; row++) {
    const day = 45000 + row, start = day + minutes(row, 480, 37, 300) / 1440, end = day + (minutes(row, 480, 37, 300) + minutes(row, 30, 53, 400)) / 1440;
    Object.assign(cells, {['A' + row]: [undefined, start, undefined, 'dd/mm/yyyy hh:mm'], ['B' + row]: [undefined, end, undefined, 'dd/mm/yyyy hh:mm'], ['C' + row]: [`B${row}-A${row}`, end - start, undefined, 'h:mm'], ['D' + row]: [`C${row}*1440`, (end - start) * 1440]});
  }
  const p = page(await excelWithResults([{name: 'Data', cells}])); await p.settled();
  assert.deepEqual([p.calc.holds.held, p.calc.state.status], [[], 'ready']);
  const store = p.w.sheets[0].store;
  for (let row = 1; row <= rows; row++) assert.equal(store.numberAt(2, row - 1), cells['C' + row][1], 'C' + row);
  const q = page((await p.save()).opened); await q.settled();
  assert.deepEqual([q.calc.holds.held, q.state()], [[], p.state()]);
});

test('more than a day put in a cell of hours and minutes stays that time, to the last digit', async () => {
  let p = page(loose('Untitled', [{name: 'Sheet 1', cells: {C1: 1}}]));
  await p.type('A1', '14:30'); await p.type('B1', '=A1*1');
  const change = (query, replacement) => p.run('replace', 0, 0, 1, 1, {query, replacement, all: true}), again = async () => { p = page((await p.save()).opened); await p.settled(); };
  await change('14:30', '84:30');
  assert.equal(p.get('B1'), String(84.5 / 24));
  await again();
  assert.deepEqual([p.get('A1'), p.get('B1')], ['3.12:30:00', String(84.5 / 24)]);
  await change('12:30', '12:31'); await again();
  assert.deepEqual([p.get('A1'), p.get('B1')], ['3.12:31:00', String((84 * 60 + 31) / 1440)]);
  // Excel shows 12:30 for the same number in a cell of hours and minutes, which is a time on 3 January 1900.
  p = page(await excelWithResults([{name: 'Data', cells: {A1: [undefined, 84.5 / 24, undefined, 'h:mm'], B1: ['A1*1', 84.5 / 24]}}])); await p.settled();
  assert.deepEqual([p.get('A1'), p.get('B1')], ['1900-01-03 12:30:00', String(84.5 / 24)]);
});

test('saved at once after a change, and an engine that stops while the formulas are being read again', async () => {
  const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 1, A2: 2}}]));
  await p.type('C1', '=SUM(A1:A2)');
  worksheetAction(p.w, 0, at(1), 'insertRow', {}); p.w.changed();
  assert.deepEqual(fileFormulas((await p.save()).opened), {C1: 'SUM(A1:A3)'}, 'a save waits for the formulas');
  p.broken = true;
  await p.act(() => worksheetAction(p.w, 0, at(0), 'insertRow', {}));
  assert.match(p.calc.state.message, /^Formula results are on hold\. /);
  await assert.rejects(p.save(), {message: 'The formulas typed here could not follow the last change of rows, columns or worksheets. Undo that change, then save.'});
  p.broken = false;
  await p.undo();
  assert.deepEqual(reading(p), ['Sheet 1!C1 =SUM(A1:A3) 3'], 'a new session after the Undo');
  assert.deepEqual(fileFormulas((await p.save()).opened), {C1: 'SUM(A1:A3)'});
});

test('a number that a formula gives is read as the same number of the file, whatever the sections of its format', async () => {
  for (const format of ['[>=40000]yyyy-mm-dd;0.000000000', '0.000000000;[Red]yyyy-mm-dd']) {
    const numbers = [60, 61, 62, 62.000000001], cells = Object.fromEntries(numbers.flatMap((v, i) => [['A' + (i + 1), [undefined, v, undefined, format]], ['B' + (i + 1), ['A' + (i + 1), v, undefined, format]]]));
    const p = page(await excelWithResults([{name: 'Data', cells}]));
    await p.settled();
    for (const q of [p, page((await p.save()).opened)]) {
      await q.settled();
      assert.deepEqual([0, 1].map(c => q.values(c, 1, 4).columns[0]).map(x => [x.values, x.serials]), Array(2).fill([numbers.map(String), undefined]), format);
      const read = worksheetRImport(q.w, 0, {range: {x: 0, y: 0, width: 2, height: 4}}, 'selected');
      assert.deepEqual([read.dates, read.columns[1].values, read.columns[0].values.map(rValue)], [false, read.columns[0].values, numbers], format);
    }
  }
  // Every one of Excel's own formats, and codes of one to four sections with and without conditions, more cells than those whose look the
  // reader hands on. Beside a number of the file stands a formula that gives it, and then another number of the file.
  let seed = 1;
  const pick = list => list[(seed = seed * 48271 % 2147483647) % list.length];
  const parts = ['0.00', '0%', 'yyyy-mm-dd', 'dd/mm/yyyy', 'h:mm', '[h]:mm:ss', 'mm:ss', '[ss].000', 'm/d/yy h:mm', 'General', '@', '"days" 0', '[Red]0.00', '[Red]yyyy-mm-dd', '"y"0', '\\d0', '_d0', '*s0', 'mmm', 'mm', 'h:mm AM/PM',
    'AM/PM', 'A/P', 'hh mm m', 'mm mm ss', '0.00E+00', '# ?/?', '[$-409]d mmm yyyy', '[$£-809]0.00', '', '[Magenta]0', '[Blue][mm]', '0.0"%"', '0\\%', '[hm]0', 'mAM/PM', 'h"x"mm', 'mm[Red]ss', 'mm*-ss'];
  const conditions = ['', '', '', '[<0]', '[>=100]', '[=0]', '[<>5]', '[>=40000]', '[<1]', '[ > 1.5 ]', '[<=1E3]', '[<-1]', '[>.5]', '[<1.][>2]', '[>=]', '[=>3]', '[>1e999]'];
  const formats = ['yyyy-mm-dd;@', '0.00_);[Red](0.00)', '0%;0.00;yyyy', '0.00[', '"open', '0\\', '[h', '[h;0', '0.00;', ';', ';;;', ...Array.from({length: 81}, (_, i) => i + 1)];
  const numbers = [60, 62, 62.5, 0, -1, 0.5, 0.25, 1, 1.5, 5, 99.5, 100, 1000, 40000, 39999.999, 45000.25, 2958465.5, 2958466, -0.5, -45000, 1e10, 1e300, 12345678901234567], n = numbers.length, cells = {A1: 1};
  while (formats.length * n * 3 < 42000) formats.push(Array.from({length: pick([1, 2, 3, 4])}, () => pick(conditions) + pick(parts)).join(';'));
  formats.forEach((format, i) => numbers.forEach((v, j) => {
    const [own, formula, other] = [1, 2, 3].map(k => columnName(3 * j + k) + (i + 2));
    cells[own] = [undefined, v, undefined, format]; cells[formula] = [`IF($A$1=1,${own},${other})`, v, undefined, format]; cells[other] = [undefined, numbers[(j + 1 + i % (n - 1)) % n], undefined, format];
  }));
  const p = page(await excelWithResults([{name: 'Data', cells}])), {store} = p.w.sheets[0];
  assert.equal(store.stylesOmitted, true);
  const alike = (s, beside, when, down = 0) => formats.forEach((format, i) => {
    const row = i + 1 + down, read = c => [s.kind(c, row), s.get(c, row)];
    for (let c = 2; c < 3 * n; c += 3) {
      const file = c + beside;
      assert.deepEqual(read(c), read(file), when + ' ' + format + ' ' + columnName(c) + (row + 1));
      if (s.kind(c, row) === 'number') assert.equal(shownAsPercentage(Number(s.get(c, row)), s.numberFormatAt(c, row)), s.cols[file].extra.get(row)?.percent === true, when + ' % ' + format);
    }
  });
  await p.settled(); alike(store, -1, 'opened');
  await p.type('A1', '2'); await p.settled(); alike(store, 1, 'changed');
  await p.run('insertRow', 0, 0, 1, 1); await p.settled(); alike(store, 1, 'moved', 1);
  await p.type('A2', '1'); await p.settled(); alike(store, -1, 'moved and changed', 1);
  await p.undo(); await p.undo(); await p.settled();
  const again = page((await p.save()).opened); await again.settled(); alike(again.w.sheets[0].store, 1, 'opened again');
});

// What Excel for Windows 16.0.20625 shows for a formula that cells share and that passes the last column or row (measured 29 December 2026):
// it goes on from the first, each corner of a range by itself. Both the reader and the writer have to read it so.
const reopenedOnce = async p => { const q = page((await p.save()).opened); await q.settled(); return q; };
// The ranges that a file names for its dynamic array formulas.
const arrayRanges = opened => opened.sheets[0].formulaRegions.filter(r => r.arrayKind === 'dynamic')
  .map(r => columnName(r.firstColumn) + (r.firstRow + 1) + ':' + columnName(r.lastColumn) + (r.lastRow + 1)).sort();
const WANTED = 'want some of the same cells, and which of the two fills them depends on the order in which they were entered. Move or clear one of them.';
const MAY_NEED = (unknown, filling) => `It is not known here how large the result of the array formula in ${unknown} is: it may need some of the cells that the one in ${filling} fills. Move or clear one of them.`;

test('two arrays that want the same cells: the file says which one has them, and no analysis takes either', async () => {
  // The array that has the cells, the one that has no room, a cell that both want, what each of them gives it, and the ranges in the file.
  const down = {B1: '=SEQUENCE(4,1,31)'}, across = {A2: '=SEQUENCE(1,4,51)'}, low = {B4: '=SEQUENCE(2,2,41)'}, left = {A5: '=SEQUENCE(2,2,81)'};
  for (const [first, second, shared, value, other, ranges] of [[down, across, 'B2', 32, 52, ['A2:A2', 'B1:B4']], [across, down, 'B2', 52, 32, ['A2:D2', 'B1:B1']],
    [low, left, 'B5', 43, 82, ['A5:A5', 'B4:C5']], [left, low, 'B5', 82, 43, ['A5:B6', 'B4:B4']]]) {
    const p = page(), [winner] = Object.keys(first), [loser] = Object.keys(second), what = `${winner} before ${loser}`;
    for (const [address, formula] of Object.entries({...first, ...second, G1: `=${shared}+1`, G2: `=IFERROR(${shared},999)`, G3: '=1+1', F1: '5', F2: '6'})) await p.type(address, formula);
    const check = (q, when) => {
      const {store} = q.w.sheets[0], state = q.state(), shown = Object.fromEntries(Object.entries(state).map(([x, text]) => [x.replace(/^.*!/, ''), text])), why = (c, r) => store.whyUnusable(c, r);
      assert.deepEqual([shown[winner], shown[loser], shown[shared], shown.G1, shown.G2, shown.G3].map(x => x.replace(/^=\S+ /, '')),
        [`${/,(\d+)\)$/.exec(first[winner])[1]} unchecked`, '#SPILL! error', `(array) ${value} unchecked`, `${value + 1} unchecked`, `${value} unchecked`, '2 ok'], `${what}, ${when}`);
      const [w, l, s] = [winner, loser, shared].map(x => [x.charCodeAt(0) - 65, x.slice(1) - 1]), names = `The array formulas in ${winner} and ${loser} ${WANTED}`;
      assert.equal(why(...w), `Cell ${winner} is for viewing only (≈). ${names}`); assert.equal(why(...s), `Cell ${shared} is for viewing only (≈). ${names}`);
      assert.equal(why(...l), `Cell ${loser} holds an array formula that has no room for its results. ${names}`);
      assert.match(why(6, 0), /^Cell G1 is for viewing only \(≈\)\. It reads cells that two array formulas may want, or /);
      const read = q.values(6, 1, 3);
      assert.deepEqual([read.uncached, read.columns[0].values[2]], [2, '2'], `${what}, ${when}: the results that read a cell of the two are refused, the others are not`);
      assert.throws(() => worksheetRImport(q.w, 0, {range: {x: 6, y: 0, width: 1, height: 3}}, 'selected'), /Cell G1 is for viewing only/);
      assert.equal(q.values(5, 1, 2).uncached, 0);
      return state;
    };
    const before = check(p, 'typed'), saved = await p.save();
    assert.deepEqual(arrayRanges(saved.opened), ranges, what);
    const q = page(saved.opened); await q.settled();
    assert.deepEqual(check(q, 'opened again'), before);
    // An edit elsewhere, and once more: nothing about the two has changed. Then one of them goes, and what is left is for use.
    await q.type('F1', '7'); const again = await q.save(); assert.deepEqual(arrayRanges(again.opened), ranges, what + ', saved again');
    const r = page(again.opened); await r.settled(); check(r, 'opened after a second save');
    for (const [x, gone, left] of [[q, loser, value], [r, winner, other]]) {
      await x.type(gone, ''); await x.settled();
      assert.deepEqual([x.get(shared), x.get('G1'), x.get('G2')], [left, left + 1, left].map(String), `${what}: ${gone} cleared`);
      assert.equal(x.values(6, 1, 3).uncached, 0);
      await x.undo(); await x.settled();
      assert.equal(x.values(6, 1, 3).uncached, 2, `${what}: ${gone} is back`);
    }
  }
});

test('of two arrays that want the same cells the one that has them keeps them through a save made at once, or once the calculation has stopped', async () => {
  const formulas = {B1: '=SEQUENCE(4,1,31)', A2: '=SEQUENCE(1,4,51)'}, stop = q => q.run('insertCells', 7, 5, 1, 1, {direction: 'down'}), rows = async q => { await stop(q); await q.run('insertRow', 0, 0, 1, 2); };
  for (const [first, second] of [['B1', 'A2'], ['A2', 'B1']]) {
    const p = await excel([{name: 'Data', cells: {F1: 5, H9: 1}}]), down = first === 'B1', here = down ? ['A2:A2', 'B1:B4'] : ['A2:D2', 'B1:B1'], lower = down ? ['A4:A4', 'B3:B6'] : ['A4:D4', 'B3:B3'];
    for (const address of [first, second]) await p.type(address, formulas[address]);
    assert.deepEqual(p.winners(), ['Data!' + first]);
    for (const [what, change, ranges, winner = first, more = () => {}] of [
      ['saved at once', q => { q.w.sheets[0].store.type([[5, 0, '7']]); q.changed(); assert.equal(q.calc.state.status, 'pending'); }, here],
      ['saved at once after two rows were put above', q => { worksheetAction(q.w, 0, block(0, 0, 1, 2), 'insertRow', {}); q.changed(); assert.equal(q.calc.state.status, 'pending'); }, lower, down ? 'B3' : 'A4'],
      ['stopped', stop, here],
      ['stopped, and a cell changed', async q => { await stop(q); await q.type('F1', '7'); }, here],
      ['stopped, and two rows put above', rows, lower, down ? 'B3' : 'A4'],
      ['stopped, two rows put above and taken back', async q => { await rows(q); await q.undo(); }, here],
      ['stopped, and a column put before the first', async q => { await stop(q); await q.run('insertColumn', 0, 0, 1, 1); }, down ? ['B2:B2', 'C1:C4'] : ['B2:E2', 'C1:C1'], down ? 'C1' : 'B2'],
      // A value in the cells that the first one had: it stays, and which of the two has the others is open again.
      ['stopped, and a value in the way', async q => { await rows(q); await q.type(down ? 'B5' : 'C4', '9'); }, ['A4:A4', 'B3:B3'], down ? 'A4' : 'B3', r => assert.equal(r.get(down ? 'B5' : 'C4'), '9')],
    ]) {
      const q = page((await p.save()).opened); await q.settled();
      await change(q);
      const saved = await q.save(), told = `${first} before ${second}, ${what}`;
      assert.deepEqual(arrayRanges(saved.opened), ranges, told);
      const r = page(saved.opened); await r.settled();
      if (more.length) more(r); else assert.deepEqual(r.winners(), ['Data!' + winner], told);
    }
  }
});

// The states of a workbook on the way through these changes, and the same again by Undo and Redo, in the saved file, and where the worksheet is
// recovered from its steps: every cell, what may be used of it, and which arrays have cells that another one wants.
async function thereAndBack(data, changes, what) {
  // A file that has been opened gives B1# as it is written there.
  const shown = q => Object.fromEntries(Object.entries(q.state()).map(([id, text]) => [id, text.replace(/ANCHORARRAY\(([^()]*)\)/g, '$1#')]));
  const p = page(data()), seen = q => ({winners: q.winners(), state: shown(q)}), states = [];
  await p.settled(); states.push(seen(p));
  for (const change of changes) { await change(p); states.push(seen(p)); }
  const check = async (q, i, when) => { await q.settled(); assert.equal(q.calc.problem, null); assert.deepEqual(seen(q), states[i], `${what}: ${when}, after ${i} changes`); };
  // The recoveries come last: what they change ends the Redo of the other workbooks of this page.
  const last = changes.length, recoveries = [], copies = async (i, when) => {
    await check(p, i, when);
    await check(await reopenedOnce(p), i, when + ', saved and opened');
    if (p.steps) recoveries.push([p.steps, i, when + ', recovered']);   // rows and worksheets that move are not recorded: there the app has no recovery
  };
  for (let i = last - 1; i >= 0; i--) { await p.undo(); await copies(i, 'Undo'); }
  for (let i = 1; i <= last; i++) { await p.redo(); await copies(i, 'Redo'); }
  // Two steps at once, without waiting for the results between them.
  if (last > 1) { p.w.undo(); p.changed(); p.w.undo(); p.changed(); await check(p, last - 2, 'two steps back at once'); p.w.redo(); p.changed(); p.w.undo(); p.changed(); p.w.redo(); p.changed(); await check(p, last - 1, 'there and back at once'); }
  for (const [steps, i, when] of recoveries) {
    const recovered = page(data(), undefined, steps);
    await check(recovered, i, when);
    if (i > 0) { await recovered.undo(); await check(recovered, i - 1, when + ', Undo'); await recovered.redo(); await check(recovered, i, when + ', Redo'); }
  }
  return {states, recovered: recoveries.length};
}

test('Undo, Redo, a save and a recovery give the cells that two arrays want to the one that had them, and neither to an analysis', async () => {
  const formulas = {B1: '=SEQUENCE(4,1,31)', A2: '=SEQUENCE(1,4,51)'}, data = () => loose('Untitled', [{name: 'Data', cells: {G7: 1, H9: 1}}, {name: 'Other', cells: {C5: 1}}]);
  for (const [first, second] of [['B1', 'A2'], ['A2', 'B1']]) {
    const typed = [[first, formulas[first]], [second, formulas[second]], ['G1', '=B2+1'], ['G2', `=SUM(${first}#)`], ['A1', '=IFERROR(Data!B2,99)', 1]].map(x => q => q.type(...x)), down = first === 'B1';
    for (const [what, ...changes] of [
      ['the first one cleared', q => q.type(first, '')], ['the other cleared', q => q.type(second, '')], ['both cleared', q => q.type(first, ''), q => q.type(second, '')],
      ['a value in its place', q => q.type(first, '7')], ['another formula in its place', q => q.type(first, '=1+1')], ['a smaller array in its place', q => q.type(first, '=SEQUENCE(1)')],
      ['a value in the way of the other', q => q.type(down ? 'D2' : 'B4', '9')], ['an edit elsewhere', q => q.type('G7', '5')],
      ['entered again', q => q.type(first, ''), q => q.type(first, formulas[first])], ['two rows above', q => q.run('insertRow', 0, 0, 1, 2)], ['the row of the other deleted', q => q.run('deleteRow', 0, 1, 1, 1)],
      ['the worksheet renamed', q => q.run('renameSheet', 0, 0, 1, 1, {name: 'Rows 2'}), q => q.type(first === 'B1' ? 'B1' : 'A2', '')],
    ]) {
      const {states, recovered} = await thereAndBack(data, [...typed, ...changes], `${first} before ${second}, ${what}`), at = states[typed.length];
      assert.deepEqual([at.winners, ...['Data!G1', 'Data!G2', 'Other!A1'].map(x => at.state[x].replace(/^=\S+ /, ''))], [['Data!' + first], ...down ? ['33 unchecked', '130 unchecked', '32 unchecked'] : ['53 unchecked', '210 unchecked', '52 unchecked']], what);
      assert.equal(recovered, /row|worksheet/.test(what) ? 0 : 2 * (typed.length + changes.length), what);
    }
  }
});

test('an array that grew into the cells of another one, was blocked, saved, undone and recovered', async () => {
  // The next case that Codex's third review of 1.4.0 names, with an old child and an IFERROR of another worksheet that read the array.
  const data = () => loose('Untitled', [{name: 'Data', cells: {A1: 1, H9: 1}}, {name: 'Other', cells: {C5: 1}}]);
  const typed = [['B1', '=SEQUENCE(A1,1,31)'], ['A2', '=SEQUENCE(1,4,51)'], ['G1', '=B2+1'], ['G2', '=SUM(B1#)'], ['A1', '=IFERROR(Data!B2,99)', 1], ['A2', '=IFERROR(SUM(Data!B1#),99)', 1]].map(x => q => q.type(...x));
  const {states} = await thereAndBack(data, [...typed, q => q.type('A1', '4'), q => q.type('A2', ''), q => q.type('A2', '=SEQUENCE(1,4,51)'), q => q.type('A1', '1'), q => q.type('B4', '9'), q => q.type('A1', '4')], 'one that grows');
  const shown = states.map(({winners, state}) => [winners.join(), ...['Data!B1', 'Data!A2', 'Data!G1', 'Data!G2', 'Other!A1', 'Other!A2'].map(x => state[x]?.replace(/^=\S+ /, '') ?? '')].join(' | '));
  assert.deepEqual(shown.slice(typed.length), [
    // A1 = 1: one cell, and A2 has its four. A1 = 4: B1 wants a cell of A2 and does not get it.
    ' | 31 ok | 51 ok | 53 ok | 31 ok | 52 ok | 31 ok', 'Data!A2 | #SPILL! error | 51 unchecked | 53 unchecked | #SPILL! error | 52 unchecked | 99 unchecked',
    // A2 cleared: B1 has them. A2 again: now it is the other that has no room.
    ' | 31 ok |  | 33 ok | 130 ok | 32 ok | 130 ok', 'Data!B1 | 31 unchecked | #SPILL! error | 33 unchecked | 130 unchecked | 32 unchecked | 130 unchecked',
    ' | 31 ok | 51 ok | 53 ok | 31 ok | 52 ok | 31 ok', ' | 31 ok | 51 ok | 53 ok | 31 ok | 52 ok | 31 ok', ' | #SPILL! error | 51 ok | 53 ok | #SPILL! error | 52 ok | 99 unchecked',
  ]);
});

test('the cells of two arrays stay with the one that has them where a file does not say, once results are taken from hold, and in a new session', async () => {
  const winner = async (p, wanted, what) => {
    assert.equal(p.calc.problem, null, what); assert.deepEqual(p.winners(), ['Data!' + wanted], what);
    const before = p.state(), other = what + ', the other one has them';
    await p.type(wanted, ''); assert.notDeepEqual(p.state(), before, other); assert.deepEqual(p.winners(), [], other);
    await p.undo(); assert.deepEqual([p.winners(), p.state()], [['Data!' + wanted], before], what + ', Undo');
  };
  // As other programs write them: each with its own cell only, and no result.
  const formulas = {B1: '_xlfn.SEQUENCE(4,1,31)', A2: '_xlfn.SEQUENCE(1,4,51)'}, own = at => [formulas[at], undefined, `${at}:${at}`];
  const p = page(await excelWithResults([{name: 'Data', cells: {A2: own('A2'), B1: own('B1'), G1: ['B2+1', undefined], H9: 1}}]));
  await p.settled(); await winner(p, 'A2', 'their own cells only');
  // B1 is on hold with the four cells of the file. It is one number now, and both A2 and D1 want D2 once B3 is empty.
  for (const first of ['A2', 'D1']) {
    const wide = first === 'A2' ? ['_xlfn.SEQUENCE(1,4,51)', '#SPILL!', 'A2:A2'] : ['IF(G1="",_xlfn.SEQUENCE(1,4,51),0)', 0, 'A2:A2'];
    const cells = {A9: 1, B1: ['_xlfn.SEQUENCE(A9,1,31)', 31, 'B1:B4'], B2: 32, B3: 33, B4: 34, A2: wide, D1: ['IF(B3="",_xlfn.SEQUENCE(4),0)', 0, 'D1:D1'], G1: ['IF(ISNUMBER(D2),"",0)', 0], H9: 1};
    const opened = async () => { const q = page(await excelWithResults([{name: 'Data', cells}])); await q.settled(); assert.equal(q.calc.state.status, 'review'); q.calc.accept(q.calc.state.generation); return q; };
    const q = await opened(); await q.settled(); await winner(q, first, 'taken from hold');
    // The same where the edit comes before the results are there.
    const hurried = await opened(); await hurried.type(first, ''); await hurried.undo();
    assert.deepEqual([hurried.winners(), hurried.state()], [q.winners(), q.state()], 'taken from hold, and an edit at once');
  }
  // A session that failed, and the one that begins with the next formula: it is told all formulas at once.
  for (const order of [['B1', 'A2'], ['A2', 'B1']]) {
    const r = page(loose('Untitled', [{name: 'Data', cells: {G7: 1, H9: 1}}]));
    for (const at of order) await r.type(at, '=' + formulas[at].slice(6));
    await r.type('G1', '=B2+1');
    r.broken = true; await r.type('H9', '3'); assert.equal(r.calc.state.status, 'blocked');
    r.broken = false; await r.type('F8', '=1+1'); assert.equal(r.get('F8'), '2');
    await winner(r, order[0], 'a new session, ' + order);
    await r.undo(); await r.undo(); await winner(r, order[0], 'a new session, two steps back, ' + order);
  }
});

test('an array that another keeps out without a word has its cells again by Undo', async () => {
  // D3 is one value while B5 fills the cells beside it, and fills D5 as soon as something stands in the way of B5: neither is seen to want
  // the cells of the other, and yet B5 would not come back by itself.
  const p = page(loose('Untitled', [{name: 'Data', cells: {A1: 5, H5: 'x'}}]));
  await p.type('B5', '=SEQUENCE(1,A1)'); await p.type('D3', '=IFERROR(B5,SEQUENCE(5))');
  const before = p.state(); assert.deepEqual(['B5', 'D3', 'D4', 'D5', 'E5'].map(at => p.get(at)), ['1', '1', '', '3', '4']);
  await p.type('A1', '7'); const blocked = p.state(); assert.deepEqual([p.get('B5'), blocked['Data!D5'], blocked['Data!E5']], ['#SPILL!', '(array) 3 unchecked', undefined]);
  await p.undo(); assert.deepEqual(p.state(), before);
  await p.redo(); assert.deepEqual(p.state(), blocked);
  const recovered = page(loose('Untitled', [{name: 'Data', cells: {A1: 5, H5: 'x'}}]), undefined, p.steps);
  await recovered.settled(); assert.deepEqual(recovered.state(), blocked);
  await recovered.undo(); assert.deepEqual(recovered.state(), before);
});

test('the first Undo, even before the opening reply or during recovery, restores the saved array owner and its holds', async () => {
  // H5 keeps B5 out. Once D3 has D5, it keeps it when B5 needs only five cells. Without that history, G1 would give a usable 4.
  const p = page(loose('Untitled', [{name: 'Data', cells: {A1: 7, G2: 7, H5: 'x'}}, {name: 'Other', cells: {A2: 9}}]));
  await p.type('B5', '=SEQUENCE(1,A1)'); await p.type('D3', '=IFERROR(B5,SEQUENCE(5,1,21))');
  await p.type('G1', '=D5+1'); await p.type('A1', '=IFERROR(Data!G1,654)', 1); await p.type('A1', '5');
  const opened = async () => (await p.save()).opened;
  const check = async (q, where) => {
    await q.settled();
    const shown = q.state();
    assert.deepEqual(q.winners(), ['Data!D3'], where);
    assert.deepEqual([q.get('B5'), shown['Data!D5'], shown['Data!G1'], shown['Other!A1']],
      ['#SPILL!', '(array) 23 unchecked', '=D5+1 24 unchecked', '=IFERROR(Data!G1,654) 24 unchecked'], where);
    assert.deepEqual([q.values(3, 5, 5).uncached, q.values(6, 1, 2).uncached, q.values(0, 1, 1, 1).uncached], [1, 1, 1], where);
    assert.throws(() => worksheetRImport(q.w, 0, {range: {x: 6, y: 0, width: 1, height: 2}}, 'selected'), /Cell G1 is for viewing only/, where);
  };
  const q = page(await opened()); await check(q, 'opened');
  await q.type('A1', '1'); assert.equal(q.get('G1'), '1'); assert.equal(q.values(6, 1, 2).uncached, 0);
  const edit = q.steps;
  await q.undo(); await check(q, 'settled Undo');
  const recovered = page(await opened(), undefined, q.steps);
  await check(recovered, 'recovered edit and Undo');
  await recovered.type('G2', '8'); await check(await reopenedOnce(recovered), 'recovered, edited and reopened');
  const changed = page(await opened(), undefined, edit);
  await changed.settled(); await changed.undo(); await check(changed, 'Undo after recovery');
  const early = page(await opened());
  early.w.sheets[0].store.type([[0, 0, '1']]); early.changed();
  assert.equal(early.calc.state.status, 'pending'); assert.equal(early.values(6, 1, 2).uncached, 1);
  await early.settled(); await early.undo(); await check(early, 'edit before the first reply');
});

test('Undo restores a contested array on a later worksheet even after two thousand other contests', async () => {
  const cells = {};
  for (let row = 1; row < 6001; row += 3) {
    cells['B' + row] = ['_xlfn.SEQUENCE(2,1,10)', undefined, 'B' + row + ':B' + (row + 1)];
    cells['A' + (row + 1)] = ['_xlfn.SEQUENCE(1,2,4)', undefined, 'A' + (row + 1)];
  }
  const p = page(await excelWithResults([{name: 'First', cells}, {name: 'Data', cells: {A1: 5,
    B5: ['_xlfn.SEQUENCE(1,A1)', undefined, 'B5'], D3: ['IFERROR(B5,_xlfn.SEQUENCE(5,1,21))', undefined, 'D3:D7'], G1: ['D5+1']}}]));
  await p.settled();
  const before = p.winners();
  assert.equal(before.length, 2001); assert.ok(before.includes('Data!D3'));
  await p.type('A1', '1', 1); assert.equal(p.get('G1', 1), '1');
  await p.undo();
  assert.equal(p.values(6, 1, 1, 1).uncached, 1);
  assert.deepEqual(p.winners(), before);
});

test('who has the cells of two arrays stays in the file also when the calculation stops before its first answer, in a recovery as well', async () => {
  const formulas = {B1: '=SEQUENCE(4,1,31)', A2: '=SEQUENCE(1,4,51)'};
  for (const [first, second] of [['B1', 'A2'], ['A2', 'B1']]) {
    const p = page(loose('Untitled', [{name: 'Data', cells: {G7: 1, H9: 1}}])), ranges = first === 'B1' ? ['A2:A2', 'B1:B4'] : ['A2:D2', 'B1:B1'];
    for (const address of [first, second]) await p.type(address, formulas[address]);
    const original = async () => (await p.save()).opened, edited = page(await original());
    await edited.settled(); await edited.type('G7', '5');
    for (const [what, steps, change] of [['opened', undefined, async () => {}], ['opened, one cell changed', undefined, q => q.type('G7', '5')], ['recovered', edited.steps, async () => {}], ['recovered, another cell changed', edited.steps, q => q.type('G8', '6')],
      ['a row put above', undefined, q => q.run('insertRow', 0, 0, 1, 1)]]) {
      const q = page(await original(), undefined, steps), told = `${first} before ${second}, ${what}`;
      q.broken = true;
      await q.settled(); await change(q);
      assert.equal(q.calc.state.status, 'blocked', told);
      const saved = await q.save(), moved = what === 'a row put above';
      assert.deepEqual(arrayRanges(saved.opened), moved ? ranges.map(x => x.replace(/\d+/g, row => +row + 1)) : ranges, told);
      const r = page(saved.opened); await r.settled();
      assert.deepEqual(r.winners(), ['Data!' + (moved ? first.replace(/\d+/, row => +row + 1) : first)], told);
      assert.match(r.values(1, moved ? 3 : 2, moved ? 3 : 2).refusal, /want some of the same cells/, told);
    }
    // Cleared, so that the other one has the cells, and taken back when the calculation has stopped.
    await p.type(first, ''); assert.equal(p.get('B2'), first === 'B1' ? '52' : '32');
    p.broken = true; await p.undo();
    const saved = await p.save(); assert.deepEqual(arrayRanges(saved.opened), ranges, first + ', Undo when the calculation has stopped');
    const r = page(saved.opened); await r.settled(); assert.deepEqual(r.winners(), ['Data!' + first]);
  }
});

test('a save waits for the results on their way, but not for ever', async () => {
  const p = await excel([{name: 'Data', cells: {F1: 5, H9: 1}}]);
  await p.type('B1', '=SEQUENCE(4,1,31)'); await p.type('A2', '=SEQUENCE(1,4,51)'); await p.type('G1', '=F1*2');
  const {send} = p.link; let answer; const held = new Promise(done => { answer = done; });
  p.link.send = async text => { await held; return send(text); };
  p.w.sheets[0].store.type([[5, 0, '7']]); p.changed();
  await p.w.formulasSettled(30);
  assert.deepEqual([p.calc.state.status, p.calc.holdsForSave()], ['pending', [{name: 'Data', errors: [], results: [], arrays: [[1, 0, 1, 4]]}]], 'without its results it still names the array that has the cells');
  const settled = p.w.formulasSettled(); answer(); await settled;
  assert.deepEqual([p.calc.state.status, p.get('G1')], ['issues', '14']);
  // With nothing on its way there is nothing to wait for.
  p.link.send = () => new Promise(() => {});
  await p.w.formulasSettled();
});

test('an array keeps its cells against another one through a file of Excel, and one that is blocked anyway takes nothing from it', async () => {
  // As Excel saves the two: the ranges say who has the cells.
  const p = page(await excelWithResults([{name: 'Data', cells: {A2: ['SEQUENCE(1,4,51)', '#SPILL!', 'A2'], B1: ['SEQUENCE(4,1,31)', 31, 'B1:B4'], B2: 32, B3: 33, B4: 34, G1: ['B2+1', 33], G2: ['IFERROR(B2,999)', 32], H8: 1}}]));
  const shows = (q, when) => assert.deepEqual([q.w.sheets[0].store.calcPreview.get('1,1'), q.get('A2'), q.w.sheets[0].store.calcPreview.get('6,0'), q.values(6, 1, 2).uncached], [32, '#SPILL!', 33, 2], when);
  await p.settled(); shows(p, 'opened');
  await p.type('H8', '2'); await p.settled();
  const saved = await p.save(), q = page(saved.opened); await q.settled(); shows(q, 'saved after an edit elsewhere');
  assert.deepEqual(arrayRanges(saved.opened), ['A2:A2', 'B1:B4']);
  // A value typed in the way of the one without room: it could not have had the cells, so the other is for use, before and after a save.
  await q.type('D2', '9'); await q.settled();
  const free = (x, when) => assert.deepEqual([x.get('B2'), x.get('A2'), x.values(6, 1, 2).columns[0].values, x.values(1, 1, 4).columns[0].values], ['32', '#SPILL!', ['33', '32'], ['31', '32', '33', '34']], when);
  free(q, 'D2 is taken');
  const r = page((await q.save()).opened); await r.settled(); free(r, 'opened again');
  assert.equal(r.w.sheets[0].store.whyUnusable(2, 1), 'Cell C2 is empty only because the array formula in A2 has no room for its results. Clear the cells in its way.');
  await r.type('D2', ''); await r.settled(); shows(r, 'D2 is empty again');
});

test('an array on hold leaves no blank to rely on where the file had results of its own, also when they are no longer saved', async () => {
  // The file has three results, or one; StatsDirect works out an error, one, two or three. A row put in above has the cells written anew, without results.
  for (const [size, had] of [[undefined, 3], [1, 3], [2, 3], [3, 1], [3, 2]]) for (const beside of [false, true]) {
    const cells = {...size && {A9: size}, D2: ['_xlfn.SEQUENCE(A9)', 901, `D2:D${1 + had}`], ...had > 1 && {D3: 902}, ...had > 2 && {D4: 903}, D8: 7, F1: 5,
      // Beside it one that StatsDirect does not calculate: then the file keeps its hold of all the ranges in the worksheet.
      ...beside && {B1: ['CUBESET("a",{"b";"c"})', 1, 'B1:B2'], B2: 2}};
    const p = page(await excelWithResults([{name: 'Data', cells}])), what = `${size ?? 'an error'} for ${had}${beside ? ', beside another array' : ''}`;
    await p.settled();
    await p.run('insertRow', 0, 0, 1, 1); await p.settled();
    const refuses = (q, when) => {
      for (let row = 3; row <= 6; row++) assert.equal(q.values(3, row, row).uncached, 1, `${what}, ${when}: D${row}`);
      // The whole range first flags the possible extension beyond the stored result. D4 alone remains unavailable too.
      const read = height => worksheetRImport(q.w, 0, {range: {x: 3, y: 3, width: 1, height}}, 'selected');
      const next = 3 + (when === 'opened' ? had : size ?? 1);
      assert.throws(() => read(6), new RegExp(`Cell D${next} is empty, but the array formula in D3 may fill it`), `${what}, ${when}`);
      assert.throws(() => read(1), /Cell D4 /, `${what}, ${when}`);
      assert.equal(q.values(3, 9, 9).uncached, 0); assert.equal(q.values(0, 3, 6).uncached, 0, 'the first column is as it was');
    };
    refuses(p, 'opened');
    const q = page((await p.save()).opened); await q.settled(); refuses(q, 'saved');
    await q.type('F2', '6'); await q.settled(); refuses(q, 'an edit elsewhere');
    const r = page((await q.save()).opened); await r.settled(); refuses(r, 'saved again');
  }
});

test('an array of unknown size reaches past what another one fills, before the workbook is saved as well as after', async () => {
  // How many values B6 gives is for viewing only: it could have C6, and what lies behind it, had it been entered before C4. D4 keeps C4 itself out of column E.
  const p = page(await excelWithResults([{name: 'Data', cells: {C4: ['_xlfn.SEQUENCE(3)', 1, 'C4:C6'], C5: 2, C6: 4, D4: 8,
    B6: ['_xlfn.SEQUENCE(1,CODE("A")-64)', 1, 'B6'], E5: 5, E7: 7, H9: 1}}]));
  const inDoubt = (q, held, when) => {
    assert.equal(q.calc.holds.held.length, held, when);
    refusedBy(selected(q, cells(4, 4, 1, 3)), /^Cell E6 is empty, but the array formula in B6 may fill it\. Cell B6 .*for viewing only/, when);
  };
  await p.settled(); inDoubt(p, 1, 'opened');
  await p.type('H9', '2'); await p.settled(); inDoubt(p, 1, 'an edit elsewhere');
  const q = await reopenedOnce(p); inDoubt(q, 1, 'saved and opened');
  for (const x of [p, q]) {
    x.calc.accept(x.calc.state.generation); await x.settled();
    inDoubt(x, 0, 'the hold is released');
    assert.equal(x.w.sheets[0].store.whyUnusable(2, 5), 'Cell C6 is for viewing only (≈). ' + MAY_NEED('B6', 'C4'));
    await x.type('B6', ''); await x.settled();
    assert.equal(x.get('C6'), '3');
    assert.equal(selected(x, cells(4, 4, 1, 3)).analysis, '5  7', 'B6 is cleared');
  }
});

test('beside an array for viewing only whose size its ranges alone decide, blanks are blanks and other arrays count', async () => {
  const p = page(loose('Untitled', [{name: 'Data', cells: {A1: 1, A2: 2, A3: 3, A4: 4, A5: 5, D1: 7, D5: 9}}]));
  for (const [address, formula] of [['C2', '=TEXT(A1:A5,"0.0")'], ['A8', '=SEQUENCE(1,4)'], ['G1', '=COUNTBLANK(D1:D5)']]) await p.type(address, formula);
  const check = (q, usable, when) => {
    const {store} = q.w.sheets[0];
    assert.match(store.whyUnusable(2, 2), usable ? /^Cell C3 is for viewing only/ : /./, when);
    assert.equal(q.values(3, 1, 5).uncached, usable ? 0 : 3, when + ': column D'); assert.equal(q.values(2, 8, 8).uncached, usable ? 0 : 1, when + ': C8');
    assert.equal(store.whyUnusable(6, 0) === '', usable, when + ': G1');
    if (usable) assert.equal(q.get('G1'), '3', when);
  };
  check(p, true, 'typed');
  const q = page((await p.save()).opened); await q.settled(); check(q, true, 'opened again');
  // Not calculated, nothing says how large it is.
  await q.type('A3', '=SUM(SEQUENCE(1000000,30))'); await q.settled(); assert.equal(q.get('A3'), '#UNSUPPORTED!'); check(q, false, 'it is not calculated');
  await q.undo(); await q.settled(); check(q, true, 'taken back');
});

test('an array that one of unknown size could reach is for viewing only, whichever was entered first, and says why', async () => {
  // B2 fills two cells here, but how many it would fill in Excel is for viewing only: with three it would want B4, which A4 fills.
  const formulas = {B2: '=SEQUENCE(2)+BESSELJ(1,1)*0', A4: '=SEQUENCE(1,3,51)', G1: '=SUM(A4:C4)', G2: '=B4', G3: '=1+1'};
  for (const order of [['B2', 'A4', 'G1', 'G2', 'G3'], ['G1', 'G2', 'G3', 'A4', 'B2']]) {
    const p = page(loose('Untitled', [{name: 'Data', cells: {H9: 1}}]));
    for (const address of order) await p.type(address, formulas[address]);
    const check = (q, when) => {
      const {store} = q.w.sheets[0], why = (c, r) => store.whyUnusable(c, r);
      for (const [c, r, cell] of [[0, 3, 'A4'], [1, 3, 'B4'], [2, 3, 'C4']]) assert.equal(why(c, r), `Cell ${cell} is for viewing only (≈). ${MAY_NEED('B2', 'A4')}`, when);
      for (const [c, r, cell] of [[1, 1, 'B2'], [6, 0, 'G1'], [6, 1, 'G2']]) assert.ok(why(c, r).startsWith(`Cell ${cell} is for viewing only (≈). It reads cells that two array formulas may want, or `), when + ': ' + why(c, r));
      assert.equal(why(6, 2), '', when); assert.equal(q.values(0, 4, 4).uncached, 1, when); assert.equal(q.values(6, 1, 3).uncached, 2, when);
      assert.throws(() => worksheetRImport(q.w, 0, {range: {x: 0, y: 3, width: 3, height: 1}}, 'selected'), /Cell A4 is for viewing only/);
      // Which of the two has the cells is not in question here, and a save has nothing to keep about it.
      assert.deepEqual(q.winners(), [], when);
      return q.state();
    };
    const before = check(p, 'typed'), saved = await p.save();
    assert.deepEqual(arrayRanges(saved.opened), ['A4:C4', 'B2:B3']);
    const q = page(saved.opened); await q.settled(); assert.deepEqual(check(q, 'opened again'), before);
    await q.type('B2', ''); await q.settled();
    assert.deepEqual([q.values(0, 4, 4).uncached, q.values(6, 1, 3).uncached, q.get('G1'), q.get('G2')], [0, 0, '156', '52'], 'B2 is cleared');
    await q.undo(); await q.settled(); assert.deepEqual(check(q, 'B2 is back'), before);
    // The array of A4 is not one to rely on now, whatever stands beside it: that alone is said.
    await q.type('A4', '=SEQUENCE(1,3,51)+BESSELJ(1,1)*0'); await q.settled();
    for (const [c, r] of [[0, 3], [2, 3], [1, 1], [6, 0]]) assert.match(q.w.sheets[0].store.whyUnusable(c, r), /^Cell [A-Z]\d is for viewing only \(≈\)\. Its formula, or a cell that it reads, uses a function /);
  }
});

test('the arrays of a saved workbook can be changed when it is opened again, whatever they gave', async () => {
  const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 1, A2: 0, A3: 4}}]));
  // One that starts with an error, one for viewing only, one of more than 250,000 cells, and a plain one.
  const typed = {C1: 'A2:A3/A2', E1: 'CHAR(A1:A3+64)', G1: 'SEQUENCE(700,400)', C5: 'A1:A3*2'};
  for (const [address, formula] of Object.entries(typed)) await p.type(address, '=' + formula);
  await p.settled();
  const saved = await p.save(), q = page(saved.opened); await q.settled();
  assert.deepEqual(arrayRanges(saved.opened), ['C1:C2', 'C5:C7', 'E1:E3', 'G1:OP700']);
  assert.deepEqual(['C1', 'C2', 'C5', 'C7', 'G1', 'OP700'].map(x => q.get(x)), ['#DIV/0!', '#DIV/0!', '2', '8', '1', '280000']);
  for (const [address, formula] of [['C1', '=A1:A3*3'], ['E1', '=A1:A2+1'], ['G1', '=SEQUENCE(2)'], ['C5', '']]) await q.type(address, formula);
  await q.settled();
  assert.deepEqual(['C1', 'C2', 'C3', 'E2', 'E3', 'G2', 'G3', 'C5', 'C6'].map(x => q.get(x)), ['3', '0', '12', '1', '', '2', '', '', '']);
  assert.deepEqual(arrayRanges((await q.save()).opened), ['C1:C3', 'E1:E2', 'G1:G2']);
});

test('a formula that cells share goes round the edge of the worksheet as in Excel, and stays so when another worksheet is renamed', async () => {
  const numbers = {A1: 120, A2: 220, A5: 1, C5: 1000, XFC5: 50, XFD5: 7};
  const p = page(await excelWithResults([{name: 'Data', cells: numbers, shared: {
    'D1:E2': 'IFERROR(XFD1,999)', 'G1:G2': 'IFERROR(A1048576,999)', 'L8:M8': 'SUM(XFD:XFD)', 'D9:F9': 'SUM(XFC5:XFD5)', 'D10:F10': 'SUM($XFC5:XFD5)', 'D11:F11': 'COLUMNS(XFC:XFD)',
    'G9:G11': 'SUM(C1048575:C1048576)', 'H9:H11': 'ROWS(1048575:1048576)', 'J1:K1': 'SUM(XFC1:XFD1)',
  }}, {name: 'Other', cells: {A1: 'x'}}]));
  const wanted = {D1: 0, E1: 120, D2: 0, E2: 220, G1: 0, G2: 120, L8: 7, M8: 120 + 220 + 1, D9: 57, E9: 1058, F9: 1, D10: 57, E10: 1051, F10: 1050, D11: 2, E11: 16384, F11: 2,
    G9: 0, G10: 1000, G11: 0, H9: 2, H10: 1048576, H11: 2, J1: 0, K1: '#CIRCULAR!'};
  const check = (q, when) => { for (const [cell, value] of Object.entries(wanted)) assert.equal(q.get(cell), String(value), `${when}: ${cell} ${q.formula(cell)}`); };
  await p.settled(); check(p, 'opened');
  const read = Object.fromEntries(Object.keys(wanted).map(cell => [cell, p.formula(cell)]));
  assert.deepEqual([read.E1, read.G2, read.M8, read.E9, read.E10, read.E11, read.G10, read.H10], ['IFERROR(A1,999)', 'IFERROR(A1,999)', 'SUM(A:A)', 'SUM(XFD5:A5)', 'SUM($XFC5:A5)', 'COLUMNS(XFD:A)', 'SUM(C1048576:C1)', 'ROWS(1048576:1)']);
  await p.run('renameSheet', 0, 0, 1, 1, {name: 'Info'}, 1); await p.settled(); check(p, 'renamed');
  const q = await reopenedOnce(p); check(q, 'saved');
  // Written one by one now, and again with a change of their own worksheet.
  await q.run('insertRow', 0, 0, 1, 1, {}, 1); await q.type('C5', '2000'); await q.settled();
  Object.assign(wanted, {E9: 2058, F9: 1, E10: 2051, F10: 2050, G10: 2000});
  check(q, 'changed'); check(await reopenedOnce(q), 'changed and saved');
});

test('a formula that cells share, with a space between two ranges, a name in quotation marks, mixed $ and an @, follows what moves', async () => {
  const shared = "SUM('My sheet'!$A1:B$3 'My sheet'!A2:C2)*SUM(@$C$1:$C$9)+A$1-@A1:A3";
  const book = () => excelWithResults([{name: 'Data', cells: {A1: 1, A2: 2, A3: 3, C1: 1, C2: 2, C9: 5}, shared: {'D1:E3': shared}},
    {name: 'My sheet', cells: {A1: 1, B2: 5, C3: 7, D9: 1}}]);
  const texts = async (p, sheet = '') => {
    const all = fileFormulas((await p.save()).opened);
    return Object.fromEntries(Object.entries(all).filter(([cell]) => !sheet || cell.startsWith(sheet)).map(([cell, text]) =>
      [cell.replace(sheet, ''), String(text).replace(/_xlfn\.SINGLE\(([^()]*)\)/g, '@$1')]));
  };
  const after = async (...steps) => {
    const p = page(await book());
    await p.settled();
    for (const step of steps) { await p.run(...step); await p.settled(); }
    return p;
  };
  // Every cell has the references of the first one, moved as far as it lies from it.
  assert.deepEqual(await texts(await after()), {
    D1: "SUM('My sheet'!$A1:B$3 'My sheet'!A2:C2)*SUM(@$C$1:$C$9)+A$1-@A1:A3", D2: "SUM('My sheet'!$A2:B$3 'My sheet'!A3:C3)*SUM(@$C$1:$C$9)+A$1-@A2:A4",
    D3: "SUM('My sheet'!$A3:B$3 'My sheet'!A4:C4)*SUM(@$C$1:$C$9)+A$1-@A3:A5", E1: "SUM('My sheet'!$A1:C$3 'My sheet'!B2:D2)*SUM(@$C$1:$C$9)+B$1-@B1:B3",
    E2: "SUM('My sheet'!$A2:C$3 'My sheet'!B3:D3)*SUM(@$C$1:$C$9)+B$1-@B2:B4", E3: "SUM('My sheet'!$A3:C$3 'My sheet'!B4:D4)*SUM(@$C$1:$C$9)+B$1-@B3:B5"});
  let found = await texts(await after(['insertRow', 0, 1, 1, 1]));
  assert.deepEqual([Object.keys(found).sort().join(' '), found.D1, found.E4], ['D1 D3 D4 E1 E3 E4',
    "SUM('My sheet'!$A1:B$3 'My sheet'!A2:C2)*SUM(@$C$1:$C$10)+A$1-@A1:A4", "SUM('My sheet'!$A3:C$3 'My sheet'!B4:D4)*SUM(@$C$1:$C$10)+B$1-@B4:B6"], 'a row put in on their own worksheet');
  found = await texts(await after(['insertRow', 0, 1, 1, 1, {}, 1]));
  assert.deepEqual([found.D1, found.E3], ["SUM('My sheet'!$A1:B$4 'My sheet'!A3:C3)*SUM(@$C$1:$C$9)+A$1-@A1:A3",
    "SUM('My sheet'!$A4:C$4 'My sheet'!B5:D5)*SUM(@$C$1:$C$9)+B$1-@B3:B5"], 'a row put in on the other one');
  found = await texts(await after(['insertColumn', 1, 0, 1, 1, {}, 1]));
  assert.deepEqual([found.D1, found.E3], ["SUM('My sheet'!$A1:C$3 'My sheet'!A2:D2)*SUM(@$C$1:$C$9)+A$1-@A1:A3",
    "SUM('My sheet'!$A3:D$3 'My sheet'!C4:E4)*SUM(@$C$1:$C$9)+B$1-@B3:B5"], 'a column put in on the other one');
  found = await texts(await after(['renameSheet', 0, 0, 1, 1, {name: "O'Neil 2"}, 1]));
  assert.deepEqual([found.D1, found.E3], ["SUM('O''Neil 2'!$A1:B$3 'O''Neil 2'!A2:C2)*SUM(@$C$1:$C$9)+A$1-@A1:A3",
    "SUM('O''Neil 2'!$A3:C$3 'O''Neil 2'!B4:D4)*SUM(@$C$1:$C$9)+B$1-@B3:B5"], 'the other one renamed');
  // A worksheet that has gone is not found again in one that takes its name later.
  const p = await after(['deleteSheet', 0, 0, 1, 1, {confirmed: true}, 1], ['insertSheet', 0, 0, 1, 1]);
  await p.run('renameSheet', 0, 0, 1, 1, {name: 'My sheet'}, p.w.sheets.findIndex(sheet => sheet.name !== 'Data'));
  await p.type('B2', '5', p.w.sheets.findIndex(sheet => sheet.name === 'My sheet')); await p.settled();
  found = await texts(p, 'Data!');
  assert.deepEqual([p.w.sheets.map(sheet => sheet.name).sort().join(), found.D1, found.E3], ['Data,My sheet', 'SUM(#REF! #REF!)*SUM(@$C$1:$C$9)+A$1-@A1:A3', 'SUM(#REF! #REF!)*SUM(@$C$1:$C$9)+B$1-@B3:B5']);
});

test('spaces inside a reference of a file, and an @ of its own, change nothing: opened, edited and saved', async () => {
  // Whole columns and rows that cells share, as other programs may write them.
  for (const [columns, rows] of [['A : A', '1 : 1'], ['A :A', '1: 1'], ['A: A', '1 :1'], ['A\n:\tA', '1  :\n1'], ['a : a', '01 : 1'], ['A\u00a0: A', '001:01'], ['A:A', '1:1']]) {
    const p = page(await excelWithResults([{name: 'Data', cells: {A1: 10, A2: 40, B1: 20, B2: 50, F5: ['E5*2'], G7: ['E7+1']}, shared: {'D5:E6': `SUM(${columns})`, 'D7:E8': `SUM(${rows})`}}, {name: 'Other', cells: {A1: 'x'}}]));
    const gives = (q, when) => assert.deepEqual(['D5', 'E5', 'D6', 'E6', 'F5', 'D7', 'E7', 'D8', 'E8', 'G7'].map(x => q.get(x)), ['50', '70', '50', '70', '140', '30', '30', '90', '90', '31'], `${JSON.stringify([columns, rows])} ${when}`);
    await p.settled(); gives(p, 'opened');
    await p.run('renameSheet', 0, 0, 1, 1, {name: 'Info'}, 1); await p.settled(); gives(p, 'after a rename');
    const q = await reopenedOnce(p); gives(q, 'saved and opened');
    await q.run('insertColumn', 2, 0, 1, 1); await q.settled();
    const moved = when => r => assert.deepEqual(['E5', 'F5', 'G5', 'E8', 'F8'].map(x => r.get(x)), ['50', '70', '140', '90', '90'], `${JSON.stringify([columns, rows])} ${when}`);
    moved('a column put in')(q); moved('a column put in, saved and opened')(await reopenedOnce(q));
  }
  // Cells that share a formula with zeros before its row, which could be taken for a name.
  const zeros = page(await excelWithResults([{name: 'Home', cells: {A1: 1, A2: 2, A3: 3, B1: 4, B2: 5, B3: 6, G5: ['1.5E-05*A2']}, shared: {'D5:E6': 'A01', 'D7:E8': 'SUM(Data!A01:$A$002)', 'D9:E10': 'SUM(\u00a0A01,\tData!B1)'}}, {name: 'Data', cells: {A1: 10, A2: 40, B1: 20, B2: 50}}]));
  const eight = (q, when) => assert.deepEqual(['D5', 'E5', 'D6', 'E6', 'D7', 'E8', 'D9', 'E10', 'G5'].map(x => q.get(x)), ['1', '4', '2', '5', '50', '90', '21', '5', '0.00003'], 'zeros, ' + when);
  await zeros.settled(); eight(zeros, 'opened'); assert.equal(zeros.formula('G5'), '1.5E-05*A2', 'a number stays as it is written');
  await zeros.run('insertRow', 0, 0, 1, 1, {}, 1); eight(zeros, 'a row put in'); eight(await reopenedOnce(zeros), 'a row put in, saved and opened');
  await zeros.type('G6', '=A01+Data!$A$02'); assert.equal(zeros.get('G6'), '11'); assert.equal((await reopenedOnce(zeros)).get('G6'), '11', 'typed so');
  assert.equal(fileFormulas((await zeros.save()).opened).G6, 'A1+Data!$A$2', 'the file has the plain form');
  // An @ as it is typed, not as Excel keeps it in a file; spaces beside the signs of a reference; an equals sign.
  const cells = {'@Data!A1': 12, 'IFERROR(@Data!A1,9)': 12, 'IFERROR(-@Data!A1,9)': -12, "IFERROR(@ 'Data' ! A1,9)": 12, 'Data !A1': 12, 'Data! A1+1': 13, "'Data' !$A$1": 12, 'SUM(Data!A : A)': 42, 'SUM(Data ! 1 : 1,@Data!A2)': 45, '=Data!A2': 30,
    ' = @ Data ! A2 * 2': 60, 'IF(@Data!A2>2 , "@Data!A1 : 1" , 0)': '@Data!A1 : 1', 'SUM(1,@Data!A2)': 31, '@rate*2': 14, 'SUM(@rate , 1)': 8, 'SUM(first)': 45};
  const texts = Object.keys(cells), at = i => 'BCDEFGH'[i % 7] + (3 + Math.floor(i / 7));
  const p = page(await excelWithResults([{name: 'Home', cells: Object.fromEntries(texts.map((text, i) => [at(i), [text]]))}, {name: 'Data', cells: {A1: 12, A2: 30, B1: 3}}, {name: 'Other', cells: {A1: 'x'}}], {rate: 7, first: 'Data !$1 : $2'}));
  const gives = (q, when) => { for (const [i, text] of texts.entries()) assert.equal(q.get(at(i)), String(cells[text]), `${text} ${when}: ${q.formula(at(i))}`); };
  await p.settled(); gives(p, 'opened');
  await p.run('renameSheet', 0, 0, 1, 1, {name: 'Info'}, 2); gives(p, 'after a rename elsewhere');
  let q = await reopenedOnce(p); gives(q, 'after a rename elsewhere, saved and opened');
  for (const [step, x, y, options, on] of [['insertRow', 0, 0, {}, 1], ['renameSheet', 0, 0, {name: 'New Data'}, 1], ['insertColumn', 0, 0, {}, 1], ['insertRow', 0, 9, {}, 0]]) {
    await q.run(step, x, y, 1, 1, options, on); gives(q, step);
    q = await reopenedOnce(q); gives(q, step + ', saved and opened');
  }
  await q.type('B2', '120', 1); assert.deepEqual([q.get('B3'), q.get('D3')], ['120', '-120'], 'and they follow their cells');
});

test('a formula typed again reads the worksheet that has the name now, whatever stood in the cell before', async () => {
  // A long s is no s: another worksheet may be called so.
  for (const accepted of [true, false]) for (const [renamed, spelled] of [['ſtudy', "'ſtudy'"], ['ſtudy', 'ſtudy'], ['Revised', 'Revised'], ['STUDY', 'study']]) {
    const what = `${renamed}${accepted ? '' : ', on hold'}`;
    const p = page(await excelWithResults([{name: 'Home', cells: {B1: ['IFERROR(Study!A1,0)', 999], C1: ['B1*2', 1998]}}, {name: 'Study', cells: {A1: 44, C5: 1}}]));
    await p.settled();
    if (accepted) await p.act(() => p.calc.accept(p.calc.state.generation));
    if (accepted) assert.deepEqual([p.get('B1'), p.get('C1')], ['44', '88'], what);
    await p.type('B1', '3'); assert.equal(p.get('C1'), '6', what);
    await p.run('renameSheet', 0, 0, 1, 1, {name: renamed}, 1);
    await p.type('B1', `=IFERROR(${spelled}!A1,0)`);
    // The same worksheet under the same name, in other capitals: the formula of the file, on hold as it was, or accepted.
    const same = renamed === 'STUDY';
    assert.equal(p.calc.holds.held.length, same && !accepted ? 1 : 0, what);
    if (same && !accepted) continue;
    assert.deepEqual([p.get('B1'), p.get('C1')], ['44', '88'], what + ', typed again');
    if (same) continue;
    await p.type('A1', '90', 1); assert.deepEqual([p.get('B1'), p.get('C1')], ['90', '180'], what + ', another number');
    const q = await reopenedOnce(p); assert.deepEqual([q.get('B1'), q.get('C1')], ['90', '180'], what + ', saved and opened');
  }
  // Two worksheets with such names, and a formula that goes from one to the other.
  const p = page(await excelWithResults([{name: 'Home', cells: {B1: ['IFERROR(S!A1,0)', 999], C1: ['B1*2', 1998]}}, {name: 'S', cells: {A1: 44, C5: 1}}, {name: 'ſ', cells: {A1: 7, C5: 1}}]));
  await p.settled(); await p.act(() => p.calc.accept(p.calc.state.generation));
  await p.type('B1', '=IFERROR(ſ!A1,0)'); assert.deepEqual([p.get('B1'), p.get('C1')], ['7', '14']);
  await p.type('A1', '8', 2); await p.type('A1', '45', 1); assert.deepEqual([p.get('B1'), p.get('C1')], ['8', '16']);
  await p.undo(); await p.undo(); await p.undo(); assert.deepEqual([p.get('B1'), p.formula('B1')], ['44', 'IFERROR(S!A1,0)']);
  await p.redo(); await p.redo(); await p.redo(); assert.deepEqual([p.get('B1'), p.get('C1')], ['8', '16']);
  // Excel for Mac takes the two names for one, finds the workbook in need of repair, and reads S in the place of ſ.
  await assert.rejects(p.save(), /may take the worksheet names S and ſ for the same name.*Rename one of these worksheets, then save again/);
  await p.run('renameSheet', 0, 0, 1, 1, {name: 'Long'}, 2); assert.equal(p.formula('B1'), 'IFERROR(Long!A1,0)');
  const q = await reopenedOnce(p); assert.deepEqual([q.get('B1'), q.get('C1'), q.formula('B1')], ['8', '16', 'IFERROR(Long!A1,0)']);
  // The name went to another worksheet, or to a new one after the old one was deleted.
  for (const way of ['renamed', 'deleted']) {
    const p = page(await excelWithResults([{name: 'Home', cells: {B1: ['IFERROR(Study!A1,0)', 999], C1: ['B1*2', 1998]}}, {name: 'Study', cells: {A1: 44, C5: 1}}, {name: 'Other', cells: {A1: 7, C5: 1}}]));
    await p.settled(); await p.act(() => p.calc.accept(p.calc.state.generation)); assert.equal(p.get('C1'), '88');
    await p.type('B1', '3');
    if (way === 'renamed') await p.run('renameSheet', 0, 0, 1, 1, {name: 'Older'}, 1); else await p.run('deleteSheet', 0, 0, 1, 1, {confirmed: true}, 1);
    await p.run('renameSheet', 0, 0, 1, 1, {name: 'Study'}, way === 'renamed' ? 2 : 1);
    await p.type('B1', '=IFERROR(Study!A1,0)'); assert.deepEqual([p.get('B1'), p.get('C1')], ['7', '14'], way);
    const q = await reopenedOnce(p); assert.deepEqual([q.get('B1'), q.get('C1')], ['7', '14'], way);
  }
});

test('IRR over several ranges is not typed, also where a name stands for them, and one that the file brings stays as it was', async () => {
  // Names that make one range of payments, as they are used every day, and names that make several.
  const count = 'COUNT(Data!$A:$A)', one = {Payments: `OFFSET(Data!$A$1,0,0,${count},1)`, Alias: 'Payments', Matched: 'OFFSET(Data!$A$1,0,0,MATCH(9.99E+307,Data!$A:$A),1)', Text: `INDIRECT("Data!A1:A"&${count})`, Column: 'INDEX(Data!$A$1:$B$5,0,Data!$C$1)',
    Chosen: 'IF(Data!$C$1=1,Data!$A$1:$A$5,Data!$B$1:$B$5)', Set: 'OFFSET(Data!$A$1,0,0,INDEX(Data!$C$1:$C$2,2))', Let: `_xlfn.LET(_xlpm.n,${count},OFFSET(Data!$A$1,0,0,_xlpm.n))`, Halved: 'OFFSET(Data!$A$1,0,0,INT(INDEX(Data!$C:$C,Data!$C$2)/2)+5)', Last: 'OFFSET(Data!$A$1,0,0,MAX(ROW(Data!$A$1:$A$5)))'};
  const offset = 'OFFSET(Data!$A$1:$A$3,{0,1},0)', several = {Several: offset, Texts: 'INDIRECT({"Data!A1:A3","Data!B1:B3"})', Rows: 'OFFSET(Data!$A$1,ROW(Data!$A$1:$A$3)-1,0)', Again: 'Several', Made: '_xlfn.LET(_xlpm.k,{0,1},OFFSET(Data!$A$1:$A$3,_xlpm.k,0))',
    Sequence: 'OFFSET(Data!$A$1:$A$3,_xlfn.SEQUENCE(2)-1,0)', Rounded: 'OFFSET(Data!$A$1:$A$3,INT({0.5,1}),0)', Inside: `IF(TRUE,${offset})`};
  const older = 'IRR(OFFSET(A1:A3,{0,1},0))', data = await excelWithResults([{name: 'Data', cells: {A1: -100, A2: 30, A3: 40, A4: 50, A5: 60, B1: -90, B2: 30, B3: 80, B4: 1, B5: 2, C1: 1, C2: 5, H40: 1, E1: [older, 0.188819441731], F1: [older, 0.188819441731, 'F1:G1']}}], {...one, ...several});
  const p = page(data), first = fileFormulas(data);
  await p.settled();
  for (const [i, name] of Object.keys(one).entries()) { await p.type('H' + (i + 1), `=IRR(${name})`); assert.ok(Math.abs(Number(p.get('H' + (i + 1))) - 0.24888335662133) < 1e-12, `${name}: ${p.get('H' + (i + 1))}`); }
  for (const name of Object.keys(several)) for (const formula of [`=IRR(${name})`, `=SUM(IRR(${name}))`]) await assert.rejects(p.type('H20', formula), /^Error: IRR takes one range of payments, not several\. Give each range an IRR of its own\.$/, formula);
  // Of those of the file no answer can be used here. They are shown for editing and, entered as they are, stay what they were, also in a save.
  for (const [c, at, shown] of [[4, 'E1', '=IRR(OFFSET(A1:A3,@{0,1},0))'], [5, 'F1', '=' + older]]) {
    const {store} = p.w.sheets[0]; assert.ok(store.whyUnusable(c, 0), at); assert.equal(store.editorText(c, 0), shown, at);
    // (The array of a formula that is not calculated here stays altogether.)
    if (at === 'E1') assert.equal(store.typeFormula(c, 0, shown), false);
    for (const formula of [shown + '+1', `=SUM(${shown.slice(1)})`]) await assert.rejects(p.type(at, formula), at === 'E1' ? /^Error: IRR takes one range/ : /^Error: The array formulas of this worksheet cannot be changed here/, formula);
  }
  const result = await p.save(), saved = result.opened, after = fileFormulas(saved);
  for (const at of ['E1', 'F1']) assert.deepEqual(after[at], first[at], at);
  // The save names the first of them, wherever it is by then, for as long as there is one. (Sources/ExcelHost.swift tells the user.)
  assert.equal(result.severalRates, 'Data!E1');
  const q = page(await excelWithResults([{name: 'Data', cells: {A1: -100, A2: 30, A3: 80, B1: -90, B2: 30, B3: 80, H9: 1, E1: [older, 0.0563], E4: [`SUM(${older})`, 0.1]}}]));
  await q.settled(); await q.run('insertRow', 0, 0, 1, 1); await q.run('renameSheet', 0, 0, 1, 1, {name: 'Rates of return'});
  assert.equal((await q.save()).severalRates, 'Rates of return!E2');
  await q.act(() => q.w.sheets[0].store.clear([[4, 1, '']])); assert.equal((await q.save()).severalRates, 'Rates of return!E5');
  await q.type('E5', '=SUM(IRR(A2:A4))'); assert.equal((await q.save()).severalRates, null);
  const plain = page(await excelWithResults([{name: 'Data', cells: {A1: -100, A2: 30, A3: 80, A9: 1, E1: ['IRR(A1:A3)', 0.0563], F1: ['IRR(OFFSET(A1,0,0,COUNT(A1:A3)))', 0.0563]}}], one));
  await plain.settled(); await plain.type('E2', '=IRR(A1:A3)'); assert.equal((await plain.save()).severalRates, null);
  // Through a name whose own formula has such an IRR. That name is not typed either.
  const through = page(await excelWithResults([{name: 'Data', cells: {A1: -100, A2: 30, A3: 80, B1: -90, B2: 30, B3: 80, C1: 1, H9: 1, E1: ['SUM(Both)', 0.1]}}], {Both: 'IRR(OFFSET(Data!$A$1:$A$3,0,{0,1}))', Sum: 'SUM(Both)', One: 'IRR(Data!$A$1:$A$3)'}));
  await through.settled();
  for (const formula of ['=Both', '=MAX(Both)', '=Sum+1']) await assert.rejects(through.type('H1', formula), /^Error: IRR takes one range of payments, not several/, formula);
  await through.type('H1', '=One'); assert.equal((await through.save()).severalRates, 'Data!E1');
  // Through a function that is a name: it is one where it is given several values, a row among them.
  const moved = {Moved: '_xlfn.LAMBDA(_xlpm.k,IRR(OFFSET(Data!$A$1:$A$3,_xlpm.k,0)))', Same: 'Moved'};
  const given = page(await excelWithResults([{name: 'Data', cells: {A1: -100, A2: 30, A3: 80, A4: 5, B1: 1, B2: 0, H9: 1, E1: ['Moved(B1)', 0.1], E2: ['SUM(Same({0,1}))', 0.1]}}], moved));
  await given.settled();
  for (const formula of ['=Moved({0,1})', '=SUM(Same(B1:B2))', '=LET(f,Moved,f({0,1}))', '=BYROW(A1:B2,Moved)', '=LAMBDA(k,Moved(k))({0,1})']) await assert.rejects(given.type('H1', formula), /^Error: IRR takes one range of payments, not several/, formula);
  for (const formula of ['=Moved(B2)', '=MAP(B1:B2,Moved)', '=BYROW(B1:B2,Same)']) await given.type('H1', formula);
  assert.equal((await given.save()).severalRates, 'Data!E2');
  await given.act(() => given.w.sheets[0].store.clear([[4, 1, '']])); assert.equal((await given.save()).severalRates, null);
  assert.ok(first.E1 && first.F1); assert.deepEqual(saved.sheets[0].formulaRegions, data.sheets[0].formulaRegions); assert.equal(data.sheets[0].formulaRegions.length, 1);
});

test('a range that a changed cell turns into several takes its IRR, and all that reads it, out of use, also once the results of StatsDirect are chosen', async () => {
  // INDEX(B:B,C1) is one cell, and the whole column once C1 is 0 or empty. The file brings a result for each.
  const cells = {A1: -100, A2: 30, A3: 80, B1: 3, B2: 2, C1: 1, H9: 1, E1: ['IRR(OFFSET(A1,0,0,INDEX(B1:B2,C1)))', 0.0564], E2: ['E1*2', 0.1128], E3: ['SUM(IRR(OFFSET(A1,0,0,INDEX(B1:B2,C1))),1)', 1.0564], E4: ['IFERROR(E1,5)+1', 1.0564], F1: ['SUM(A1:A3)', 10]};
  for (const [what, changed] of [['0', '0'], ['empty', '']]) {
    const p = page(await excelWithResults([{name: 'Data', cells}])), store = () => p.w.sheets[0].store;
    await p.settled(); p.calc.accept(p.calc.state.generation); await p.settled();
    const usable = () => ['E1', 'E2', 'E3', 'E4', 'F1'].filter(at => !store().formulaUnavailable(at.charCodeAt(0) - 65, at[1] - 1)).join(' ');
    assert.equal(usable(), 'E1 E2 E3 E4 F1');
    await p.act(() => changed ? store().type([[2, 0, changed]]) : store().clear([[2, 0, '']]));
    for (const when of ['changed', 'chosen', 'saved']) {
      if (when === 'chosen') { p.calc.accept(p.calc.state.generation); await p.settled(); }
      // (Each save says which cell it is, for Excel for Mac.)
      const saved = when === 'saved' && await p.save(); if (saved) assert.equal(saved.severalRates, 'Data!E1', `C1 ${what}`);
      const q = saved ? page(saved.opened) : p;
      await q.settled(); if (when === 'saved') { q.calc.accept(q.calc.state.generation); await q.settled(); }
      const free = ['E1', 'E2', 'E3', 'E4'].filter(at => !q.w.sheets[0].store.formulaUnavailable(at.charCodeAt(0) - 65, at[1] - 1));
      assert.deepEqual(free, [], `C1 ${what}, ${when}`);
      assert.throws(() => q.w.sheets[0].store.csvFile(), /^Error: Cell E1 /, `C1 ${what}, ${when}: a CSV file`);
      for (const row of [0, 1, 2, 3]) {
        const {cells, ...found} = readings(q, {range: {x: 4, y: row, width: 1, height: 1}});
        assert.ok(Object.keys(found).length > 3); for (const [name, answer] of Object.entries(found)) assert.equal(typeof answer, 'string', `C1 ${what}, ${when}: E${row + 1} for ${name}: ${answer}`);
      }
    }
    assert.equal(usable(), 'F1');
    // One cell again: the rate is there again.
    await p.type('C1', '1'); p.calc.accept(p.calc.state.generation); await p.settled();
    assert.equal(usable(), 'E1 E2 E3 E4 F1', `C1 1 after ${what}`); assert.equal((await p.save()).severalRates, null);
  }
});

test('a save names the cell of a typed IRR whose range has become several, wherever it is by then', async () => {
  const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: -100, A2: 30, A3: 80, B1: 3, B2: 2, C1: 1, H9: 1}}])), told = async () => (await p.save()).severalRates;
  await p.type('E1', '=IRR(OFFSET(A1,0,0,INDEX(B:B,C1)))'); await p.type('E2', '=IRR(A1:A3)');
  assert.deepEqual([p.get('E1'), await told()], [p.get('E2'), null]);
  await p.type('C1', '0'); assert.equal(await told(), 'Sheet 1!E1');
  await p.run('insertRow', 0, 0, 1, 1); assert.equal(await told(), 'Sheet 1!E2');
  await p.run('insertSheet', 0, 0, 1, 1); await p.run('renameSheet', 0, 0, 1, 1, {name: 'Rates of return'}, p.w.sheets.findIndex(s => s.name === 'Sheet 1')); assert.equal(await told(), 'Rates of return!E2');
  // Opened again it is known as well, and it goes with the formula, or once the range is one again.
  const q = page((await p.save()).opened), at = q.w.sheets.findIndex(s => s.name === 'Rates of return'); await q.settled(); assert.equal((await q.save()).severalRates, 'Rates of return!E2');
  await q.act(() => q.w.sheets[at].store.type([[2, 1, '1']])); assert.equal((await q.save()).severalRates, null);
  await p.act(() => p.w.sheets[at].store.clear([[4, 1, '']])); assert.equal(await told(), null);
});

test('a choice by the last digit of a calculated number is for viewing only, however the worksheet came to it, and ROUND settles it', async () => {
  // The line through B1:B5 against itself: 1 here, and a hair less in Excel, where OFFSET by it stays at A1. LEAST: what a file of Excel holds, or one of ours.
  const formulas = {C1: 'INDEX(LINEST(B1:B5,B1:B5),1,1)', D1: 'OFFSET(A1,C1,0)', D2: 'IFERROR(N(D1),0)+1', D3: 'OFFSET(A1,ROUND(C1,8),0)', D4: 'IF((0.3-0.2)*10=1,1,2)', D5: 'C1/2'};
  const theirs = {C1: 0.99999999999999989, D1: 3, D2: 4, D3: 8, D4: 1, D5: 0.5}, ours = {...theirs, C1: 1, D1: 8, D2: 9};
  const typed = {A1: 3, A2: 8, A3: 1, B1: 10, B2: 20, B3: 30, B4: 40, B5: 50, F9: 1, H40: 1};
  const free = p => Object.keys(formulas).filter(at => !p.w.sheets[0].store.formulaUnavailable(at.charCodeAt(0) - 65, at[1] - 1)).join(' ');
  const refused = (p, when, ...cells) => {
    for (const at of cells) {
      const row = at.slice(1) - 1;
      const {cells: _, ...found} = readings(p, {range: {x: at.charCodeAt(0) - 65, y: row, width: 1, height: 1}});
      assert.ok(Object.keys(found).length > 3);
      for (const [name, answer] of Object.entries(found)) assert.equal(typeof answer, 'string', `${when}: ${at} for ${name}: ${answer}`);
    }
  };
  for (const [whose, saved] of [['Excel', theirs], ['StatsDirect', ours]]) {
    const cells = {...typed};
    for (const [at, formula] of Object.entries(formulas)) cells[at] = [formula, saved[at]];
    const p = page(await excelWithResults([{name: 'Data', cells}]));
    await p.settled();
    refused(p, `${whose}, opened`, 'D1', 'D2');
    p.calc.accept(p.calc.state.generation); await p.settled();
    assert.equal(free(p), 'C1 D3 D4 D5', `${whose}, chosen`);
    refused(p, `${whose}, chosen`, 'D1', 'D2');
    assert.match(p.w.sheets[0].store.whyUnusable(3, 0), /^Cell D1 is for viewing only \(≈\)\. .* or makes a choice by the last digit of a calculated number: use ROUND on that number\.$/);
    assert.equal(p.w.sheets[0].store.calcPreview.get('3,0'), 8, 'it is shown');
    // The line is no longer that of the numbers themselves, and is again.
    await p.type('B1', '15'); await p.type('B1', '10');
    assert.equal(free(p), 'C1 D3 D4 D5', `${whose}, there and back`);
    await p.type('A2', '9');
    assert.deepEqual(['D1', 'D3'].map(at => p.w.sheets[0].store.calcPreview.get('3,' + (at[1] - 1)) ?? Number(p.get(at))), [9, 9]);
    for (let i = 0; i < 3; i++) await p.undo();
    for (let i = 0; i < 3; i++) await p.redo();
    assert.equal(free(p), 'C1 D3 D4 D5', `${whose}, Undo and Redo`);
    refused(p, `${whose}, Undo and Redo`, 'D1', 'D2');
    const steps = p.steps, again = page((await p.save()).opened);
    await again.settled();
    refused(again, `${whose}, saved`, 'D1', 'D2');
    again.calc.accept(again.calc.state.generation); await again.settled();
    assert.equal(free(again), 'C1 D3 D4 D5', `${whose}, saved and chosen`);
    const back = page(await excelWithResults([{name: 'Data', cells}]), undefined, steps);
    await back.settled();
    refused(back, `${whose}, recovered`, 'D1', 'D2');
  }
  // As many cells as such a number says: neither what is filled here nor what Excel would leave empty may be read.
  const p = page(loose('Untitled', [{name: 'Sheet 1', cells: typed}]));
  await p.type('C1', '=SLOPE(B1:B5,B1:B5)');
  await p.type('E1', '=OFFSET(A1,0,0,3*C1)');
  assert.equal(p.w.sheets[0].store.calcPreview.get('4,2'), 1, 'three cells here');
  refused(p, 'three cells or two', 'E1', 'E2', 'E3');
  await p.type('E1', '=OFFSET(A1,0,0,2*C1)');
  assert.equal(p.w.sheets[0].store.calcPreview.get('4,1'), 8, 'two cells here');
  refused(p, 'two cells or one', 'E1', 'E2');
  await p.type('E1', '=OFFSET(A1,0,0,ROUND(3*C1,9))');
  assert.deepEqual(p.values(4, 1, 3).columns[0].values, ['3', '8', '1']);
});

test('two worksheets that either Excel takes for one are neither named nor saved, and all others are', async () => {
  const {pairs, signs} = JSON.parse(readFileSync(new URL('Fixtures/worksheet-names.json', import.meta.url)));
  assert.deepEqual([pairs.length, signs.length], [65, 23]);
  for (const {first, second, mac, windows} of [...pairs, ...signs]) {
    const one = mac || windows, what = `${first} and ${second}`, named = async (p, index, name) => p.run('renameSheet', 0, 0, 1, 1, {name}, index), p = page();
    await p.run('insertSheet', 0, 0, 1, 1); await named(p, 0, first);
    if (one) await assert.rejects(named(p, 1, second), /^Error: Use (a unique worksheet name|another name: Excel may take)/, what); else await named(p, 1, second);
    assert.deepEqual(p.w.sheets.map(s => s.name), [first, one ? 'Sheet 1' : second], what);
    // Brought by a file. (Where the two are one name in capital letters, the file is not opened.)
    let refused;
    try { await page(await excelWithResults([{name: 'Main', cells: {A1: 1}}, {name: first, cells: {A1: 8}}, {name: second, cells: {A1: 16}}])).save(); } catch (error) { refused = error.message; }
    assert.equal(refused?.includes(first) && refused.includes(second) && /for the same name|the same name in capital letters/.test(refused), one || undefined, `${what}: ${refused}`);
  }
});

test('a save that is refused for its worksheet names leaves the workbook as it was, and nothing beside it', async () => {
  const other = page(); await other.type('A1', '5'); const {path} = await other.save(), folder = dirname(path);
  const p = page(await excelWithResults([{name: 'Home', cells: {B1: ['ſ!A1*2', 14]}}, {name: 'S', cells: {A1: 44}}, {name: 'ſ', cells: {A1: 7}}]));
  const books = () => readdirSync(folder).filter(name => !name.endsWith('.scol')).sort(), source = books().sort((a, b) => parseInt(b) - parseInt(a))[0];
  await p.settled(); await p.type('A2', '=1+1');
  const before = books(), bytes = before.map(name => readFileSync(join(folder, name)));
  // Over the workbook itself, over another one, and under a name of its own.
  for (const name of [source, basename(path), 'New.xlsx']) await assert.rejects(p.save(name), /worksheet names S and ſ/, name);
  assert.deepEqual(books(), before); before.forEach((name, i) => assert.ok(bytes[i].equals(readFileSync(join(folder, name))), name));
  // It is all there to be saved once one of them has another name.
  await p.run('renameSheet', 0, 0, 1, 1, {name: 'Long'}, 2);
  const q = page((await p.save(source)).opened); await q.settled(); assert.deepEqual([q.get('B1'), q.formula('B1'), q.get('A2')], ['14', 'Long!A1*2', '2']);
});

test('a workbook with two worksheets that are one name in capital letters is not opened, and the message names them', async () => {
  for (const [first, second] of [['µ', 'μ'], ['Σ1', 'ς1']])
    await assert.rejects(excelWithResults([{name: first, cells: {A1: 1}}, {name: second, cells: {A1: 2}}]),
      new RegExp(`^Error: This workbook has the worksheets ${first} and ${second}, which are the same name in capital letters\\. Rename one of them`));
});

test('an @ stays in the file where the formula would mean something else without it, and what follows from it stays the same', async () => {
  const p = page(loose('Untitled', [{name: 'Sheet 1', cells: {A1: 3, A2: 8}}]));
  // Beside the range and below it: the formula, and what it gives.
  const typed = {B2: ['IFERROR(@IFS(TRUE,A1:A2),991)', '8'], B4: ['SUM(IFERROR(@IFS(TRUE,A1:A2),900))', '900'], D2: ['IFNA(@IFS(FALSE,1,TRUE,A1:A2),7)', '8'], D4: ['IFERROR(@IFS(TRUE,A1:A2),991)', '991'],
    E2: ['IFERROR(@IF(TRUE,IFS(TRUE,A1:A2)),991)', '8'], E4: ['@IF({TRUE,FALSE},A1:A2,5)', '3'], F2: ['IFERROR(@IF(TRUE,A1:A2),991)', '8'], F4: ['IFERROR(@IF(TRUE,A1:A2),991)', '991'],
    G2: ['IFERROR(IFS(TRUE,A1:A2),991)', '3'], C3: ['B2*2', '16'], C5: ['B4+1', '901']};
  for (const [address, [formula]] of Object.entries(typed)) await p.type(address, '=' + formula);
  const gives = (q, when) => assert.deepEqual(Object.fromEntries(Object.keys(typed).map(x => [x, q.get(x)])), Object.fromEntries(Object.entries(typed).map(([x, [, value]]) => [x, value])), when);
  gives(p, 'typed');
  const first = await p.save(), once = page(first.opened);
  await once.settled(); gives(once, 'opened');
  assert.deepEqual([once.formula('B2'), once.formula('F2')], ['IFERROR(_xlfn.SINGLE(_xlfn.IFS(TRUE,A1:A2)),991)', 'IFERROR(IF(TRUE,A1:A2),991)']);
  assert.deepEqual([once, p].map(x => x.values(2, 3, 5).columns[0].values), [['16', '', '901'], ['16', '', '901']]);
  const twice = page((await once.save()).opened);
  await twice.settled(); gives(twice, 'opened after a second save');
  // An ordinary formula of a file that works through the whole range has its @ before IFERROR, as Excel shows it, and none before the range.
  const file = page(await excelWithResults([{name: 'Data', cells: {A1: 3, A2: 8, B2: ['IFERROR(_xlfn.IFS(TRUE,A1:A2),991)', 3], C2: ['IFERROR(IF(TRUE,A1:A2),991)', 8]}}]));
  await file.settled();
  assert.deepEqual([file.get('B2'), file.get('C2'), file.w.sheets[0].store.editableExpression(1, 1), file.w.sheets[0].store.editableExpression(2, 1)], ['3', '8', '@IFERROR(IFS(TRUE,A1:A2),991)', 'IFERROR(@IF(TRUE,A1:A2),991)']);
});

test('an older formula is entered as Excel shows it, stays what it is where nothing was changed, and is in the file without the @ that Excel shows by itself', async () => {
  const older = {C2: ['ABS(Lst)', 'ABS(@Lst)', '4'], D2: ['IF(A1:A3<0,1,2)', 'IF(@A1:A3<0,1,2)', '1'], E2: ['SUMPRODUCT(A1:A3*1)', 'SUMPRODUCT(A1:A3*1)', '0'], F2: ['VLOOKUP(3,A1:B3,{1,0}+1,0)', 'VLOOKUP(3,A1:B3,@({1,0}+1),0)', '20'],
    G2: ['LARGE(A1:A3,B1:B3/10)', 'LARGE(A1:A3,@B1:B3/10)', '3'], H2: ['SUM(A1:A3)', 'SUM(A1:A3)', '0']};
  const p = page(await excelWithResults([{name: 'Data', cells: {A1: 3, A2: -8, A3: 5, B1: 20, B2: 20, B3: 30, ...Object.fromEntries(Object.entries(older).map(([x, [formula, , value]]) => [x, [formula, Number(value)]]))}}], {Lst: '{4,-7}'}));
  await p.settled();
  const {store} = p.w.sheets[0], at = x => [x.charCodeAt(0) - 65, 1], reads = q => Object.fromEntries(Object.keys(older).map(x => [x, q.get(x)])), values = Object.fromEntries(Object.entries(older).map(([x, [, , value]]) => [x, value]));
  assert.deepEqual(reads(p), values);
  // Return in the editor of each: nothing is a change, and nothing can be taken back.
  for (const [x, [, shown]] of Object.entries(older)) {
    assert.equal(store.editorText(...at(x)), '=' + shown);
    assert.equal(store.type([[...at(x), '=' + shown]]), false, x);
    assert.equal(p.changed(), undefined);
  }
  assert.ok(!p.w.canUndo && !store.authoredFormulas.size);
  assert.deepEqual(Object.fromEntries(Object.entries(fileFormulas((await p.save()).opened))), Object.fromEntries(Object.entries(older).map(([x, [formula]]) => [x, formula])));
  // A change that leaves the form as it was keeps the file's text as Excel writes it; what works through a range for each value becomes a formula that may fill cells.
  await p.type('C2', '=ABS(@Lst)+1'); await p.type('D2', '=IF(@A1:A3<0,1,2)*2'); await p.type('F2', '=VLOOKUP(-8,A1:B3,@({1,0}+1),0)'); await p.type('E2', '=SUMPRODUCT(A1:A3*2)');
  assert.deepEqual(['C2', 'D2', 'E2', 'F2'].map(x => p.get(x)), ['5', '2', '0', '20']);
  const {opened} = await p.save(), q = page(opened); await q.settled();
  assert.deepEqual(['C2', 'D2', 'E2', 'F2', 'G2'].map(x => fileFormulas(opened)[x]), ['ABS(Lst)+1', 'IF(A1:A3<0,1,2)*2', 'SUMPRODUCT(A1:A3*2)', 'VLOOKUP(-8,A1:B3,_xlfn.SINGLE(({1,0}+1)),0)', 'LARGE(A1:A3,B1:B3/10)']);
  assert.deepEqual(['C2', 'D2', 'E2', 'F2'].map(x => q.get(x)), ['5', '2', '0', '20']);
  assert.deepEqual(opened.sheets[0].formulaRegions?.filter(a => a.arrayKind === 'dynamic').map(a => a.firstColumn) ?? [], [4, 5]);
});

test('a file has quotation marks round the name of a worksheet that could be read as something else, however it was typed', async () => {
  for (const [name, round] of [['TRUE', true], ['false', true], ['Q1', true], ['R1C1', true], ['Data.1', true], ['Data', false]]) {
    const p = await excel([{name: 'Src', cells: {A1: 1, C5: 1}}, {name, cells: {A1: 66, A2: 4}}]), held = round ? `'${name}'!` : name + '!';
    await p.settled();
    await p.type('B1', `=${name}!A1`); await p.type('B2', `=SUM(${name}!A1:A2,TRUE)`); await p.type('B3', `='${name}'!A2`);
    const reads = when => assert.deepEqual(['B1', 'B2', 'B3'].map(x => p.get(x)), ['66', '71', '4'], name + when);
    reads('');
    let saved = await p.save();
    assert.deepEqual(fileFormulas(saved.opened), {B1: held + 'A1', B2: `SUM(${held}A1:A2,TRUE)`, B3: `'${name}'!A2`}, name);
    assert.deepEqual(['B1', 'B2', 'B3'].map(x => page(saved.opened).formula(x).replaceAll("'", '')), [`${name}!A1`, `SUM(${name}!A1:A2,TRUE)`, `${name}!A2`]);
    await p.run('insertRow', 0, 0, 1, 1, {}, 1); reads(', a row put in above');
    saved = await p.save();
    assert.deepEqual(fileFormulas(saved.opened), {B1: held + 'A2', B2: `SUM(${held}A2:A3,TRUE)`, B3: `'${name}'!A3`}, name + ', a row put in above');
    const again = page(saved.opened); await again.settled();
    assert.deepEqual(['B1', 'B2', 'B3'].map(x => again.get(x)), ['66', '71', '4'], name + ', opened again');
  }
});

test('a formula stays with its worksheet when another one takes the old name, whatever the new name looks like', async () => {
  const cells = [{name: 'Data', cells: {A1: 17}}, {name: 'Other', cells: {A1: 1, C5: 1}}, {name: 'Third', cells: {A1: 101}}];
  const names = ['_xlfn.Data', '_xlpm.Data', '_xlfn._xlws.Data', '_xlws.Data', '_xleta.Data', 'Q1', 'R1C1', 'LOG10', 'TRUE', "It's", 'a"b', '"Data"', 'Maß', 'µ', 'data.1', '1 + Data', '#REF', 'DATA#', 'Data)'];
  for (const name of names) for (const kind of ['new', 'typed into a file', 'of the file']) {
    const p = kind === 'new' ? page() : await excel(kind === 'of the file' ? cells.with(1, {name: 'Other', cells: {A1: 1, C5: 1, B2: '=Data!A1+3', B3: '=SUM(Data!A1:A2,1)'}}) : cells), what = kind + ', ' + name;
    if (kind === 'new') {
      for (const other of ['Other', 'Third']) await p.run('insertSheet', 0, 0, 1, 1, {name: other}, p.w.sheets.length - 1);
      await p.act(() => { p.w.sheets[0].name = 'Data'; return true; });
      await p.type('A1', '17'); await p.type('A1', '101', 2);
    }
    await p.settled();
    if (kind !== 'of the file') { await p.type('B2', '=Data!A1+3', 1); await p.type('B3', '=SUM(Data!A1:A2,1)', 1); }
    const holds = when => assert.deepEqual([p.get('B2', 1), p.get('B3', 1)], ['20', '18'], what + when);
    holds('');
    await p.run('renameSheet', 0, 0, 1, 1, {name}, 0); holds(', renamed');
    await p.run('renameSheet', 0, 0, 1, 1, {name: 'Data'}, 2); holds(', the old name taken');
    const wanted = `'${name.replaceAll("'", "''")}'!A1`, plain = name + '!A1';
    const reads = p.formula('B2', 1);
    assert.ok(reads === wanted + '+3' || reads === plain + '+3', `${what}: ${reads}`);
    // The same text typed again is the same formula, and the file keeps the worksheet.
    await p.type('B4', '=' + reads, 1); assert.equal(p.get('B4', 1), '20', what + ', typed again');
    // Without quotation marks, where the name may stand so.
    if (/^[\p{L}_][\p{L}\p{Nd}_.]*$/u.test(name) && !/^(Q1|R1C1|LOG10|TRUE)$/.test(name)) { await p.type('B4', `=SUM(${name}!A1,3)`, 1); assert.equal(p.get('B4', 1), '20', what + ', typed plain'); }
    await p.type('A1', '27', 0); assert.deepEqual([p.get('B2', 1), p.get('B3', 1), p.get('B4', 1)], ['30', '28', '30'], what + ', another number');
    const {opened} = await p.save(), again = page(opened);
    await again.settled();
    assert.deepEqual(['B2', 'B3', 'B4'].map(x => again.get(x, 1)), ['30', '28', '30'], what + ', opened again');
    await again.type('A1', '37', 0); await again.type('A1', '1', 2);
    assert.deepEqual(['B2', 'B3', 'B4'].map(x => again.get(x, 1)), ['40', '38', '40'], what + ', another number after opening');
  }
});

test('an array formula that is emptied or replaced gives up its cells at once, whatever becomes of its results', async () => {
  for (const [text, shows] of [['', ''], ['=A1+1', '2'], ['7', '7']]) for (const state of ['its results are awaited', 'the calculation has stopped', 'settled']) for (const rival of [false, true]) {
    const p = page(loose('Untitled', [{name: 'Data', cells: {A1: 1, H9: 1}}])), {store} = p.w.sheets[0], what = `${text || 'emptied'}, ${state}${rival ? ', another array wants the cells' : ''}`;
    await p.type('C1', '=SEQUENCE(4)');
    if (rival) await p.type('B2', '=SEQUENCE(1,3,51)');
    if (state === 'the calculation has stopped') { p.link.send = () => Promise.reject(new Error('gone')); store.type([[0, 0, '1.5']]); p.changed(); await p.settled(); }
    // The editor at the cell with the formula, then one of the cells that the array had filled, without waiting.
    const enter = async (c, r, value) => { store.type([[c, r, value]]); p.changed(); if (state === 'settled') await p.settled(); };
    await enter(2, 0, text);
    assert.equal(store.kind(2, 3), 'blank', what);
    await enter(2, 3, '=1+1'); await enter(2, 2, '9');
    if (!rival) { await enter(2, 1, 'text'); await enter(2, 1, ''); }
    await p.settled();
    const q = page((await p.save()).opened); await q.settled();
    const expected = [state === 'the calculation has stopped' && text.startsWith('=') ? '2.5' : shows, rival ? '52' : '', '9', '2'];
    assert.deepEqual(['C1', 'C2', 'C3', 'C4'].map(x => q.get(x)), expected, what);
    if (state === 'the calculation has stopped') continue;
    assert.deepEqual(['C1', 'C2', 'C3', 'C4'].map(x => p.get(x)), expected, what);
    if (rival) continue;
    // Back to the array, step by step, and forth.
    for (let i = 0; i < 5; i++) await p.undo();
    assert.deepEqual(['C1', 'C4'].map(x => p.get(x)), ['1', '4'], what + ', Undo');
    for (let i = 0; i < 5; i++) await p.redo();
    assert.deepEqual(['C1', 'C2', 'C3', 'C4'].map(x => p.get(x)), expected, what + ', Redo');
  }
});

test('Undo of an array formula gives up its cells at once too', async () => {
  for (const before of ['', '=A1+1', '7']) for (const stopped of [false, true]) {
    const p = page(loose('Untitled', [{name: 'Data', cells: {A1: 1, H9: 1}}])), {store} = p.w.sheets[0], what = `${before || 'empty'} before${stopped ? ', the calculation has stopped' : ''}`;
    await p.type('E1', '=SEQUENCE(2)');
    if (before) await p.type('C1', before);
    await p.type('C1', '=SEQUENCE(4)');
    if (stopped) p.link.send = () => Promise.reject(new Error('gone'));
    p.w.undo(); p.changed();
    if (stopped) await p.settled();
    store.type([[2, 3, '9']]); p.changed(); store.type([[2, 1, '=1+1']]); p.changed();
    await p.settled();
    const q = await reopenedOnce(p);
    for (const [x, when] of stopped ? [[q, 'saved']] : [[p, 'live'], [q, 'saved']])
      assert.deepEqual(['C1', 'C2', 'C3', 'C4', 'E1', 'E2'].map(cell => x.get(cell)), [before.startsWith('=') ? '2' : before, '2', '', '9', '1', '2'], `${what}, ${when}`);
    assert.deepEqual(q.refusals(), ['Data!E2: Spill result. Edit E1 to change this array.'], what);
    if (stopped) continue;
    for (let i = 0; i < 2; i++) await p.undo();
    await p.redo(); await p.undo(); await p.redo(); await p.redo();
    assert.deepEqual(['C2', 'C4', 'E2'].map(cell => p.get(cell)), ['2', '9', '2'], what + ', Undo and Redo');
  }
});

test('a formula that has lost its worksheet or its cells can be edited, replaced and cleared, and the file holds it as Excel does', async () => {
  // Typed here, or in the file already; the worksheet that they read is deleted, or the row and the column of what they read.
  const reads = {B1: 'Data!B2*2', B2: 'SUM(Data!B2:B3,C1)', B3: 'SUM(Data!D2#)', B4: 'COUNT(Data!$B:$B)+COUNT(Data!2:2)', B5: 'IFERROR(Data!$B$2,7)', B6: 'Data!B2:B3*2'};
  const kept = {sheet: ['#REF!B2*2', 'SUM(#REF!B2:B3,C1)', 'SUM(#REF!D2#)', 'COUNT(#REF!$B:$B)+COUNT(#REF!2:2)', 'IFERROR(#REF!$B$2,7)', '#REF!B2:B3*2'],
    cells: ['Data!#REF!*2', 'SUM(Data!#REF!,C1)', 'SUM(Data!#REF!#)', 'COUNT(Data!#REF!)+COUNT(Data!#REF!)', 'IFERROR(Data!#REF!,7)', 'Data!#REF!*2']};
  const data = {name: 'Data', cells: {B2: 5, B3: 6, D2: ['_xlfn.SEQUENCE(2)', 1, 'D2:D3'], D3: 2, F9: 1}};
  for (const typed of [true, false]) for (const lost of ['sheet', 'cells']) {
    const other = {name: 'Other', cells: {C1: 4, H9: 1, ...typed ? {} : {B1: [reads.B1, 10], B2: [reads.B2, 15], B3: ['SUM(_xlfn.ANCHORARRAY(Data!D2))', 3], B4: [reads.B4, 4], B5: [reads.B5, 5], B6: [reads.B6, 10, 'B6:B7'], B7: 12}}};
    const p = page(await excelWithResults([data, other])), what = `${typed ? 'typed' : 'of the file'}, the ${lost} deleted`;
    await p.settled();
    if (typed) for (const [cell, formula] of Object.entries(reads)) await p.type(cell, '=' + formula, 1);
    assert.deepEqual(Object.keys(reads).map(x => p.get(x, 1)), ['10', '15', '3', '4', '5', '10'], what);
    if (lost === 'sheet') await p.run('deleteSheet', 0, 0, 1, 1, {confirmed: true}, 0);
    else { await p.run('deleteRow', 0, 1, 1, 2, {}, 0); await p.run('deleteColumn', 1, 0, 1, 1, {}, 0); }
    await p.settled();
    const at = lost === 'sheet' ? 0 : 1, shows = ['#REF!', '#REF!', '#REF!', '0', '7', '#REF!'], cells = Object.keys(reads);
    const {opened} = await p.save(), written = fileFormulas(opened);
    // In a file the sign # is a function, and #REF! stands without the cells that were lost.
    for (const formula of Object.values(written)) assert.ok(!/#(?!REF!|N\/A|NAME\?)|#REF![$\w#]/.test(formula), `${what}: ${formula}`);
    assert.match(written[(at ? 'Other!' : '') + 'B3'], /^SUM\(_xlfn\.ANCHORARRAY\((?:Data!)?#REF!\)\)$/, what);
    for (const [when, make] of [['live', () => p], ['opened again', () => page(opened)]]) {
      const q = make(), {store} = q.w.sheets[at], told = `${what}, ${when}`; await q.settled();
      assert.deepEqual(cells.map(x => q.get(x, at)), shows, told);
      if (typed && when === 'live') assert.deepEqual(cells.map(x => q.formula(x, at)), kept[lost], told);
      assert.deepEqual(q.refusals(), [], told);
      for (const [r, x] of cells.entries()) {
        // Entered as it is shown it is the same formula, and another one, a value or nothing can take its place.
        const shown = store.editableExpression(1, r); assert.ok(shown?.includes('#REF!'), `${told}: ${x} ${shown}`);
        await q.type(x, '=' + shown, at); assert.equal(q.get(x, at), shows[r], `${told}: ${x} entered again`);
        await q.type(x, `=IFERROR(${shown},"gone")`, at); assert.equal(q.get(x, at), shows[r].replace('#REF!', 'gone'), `${told}: ${x} edited`);
        await q.undo();
        await q.type(x, '', at); assert.equal(q.get(x, at), '', `${told}: ${x} cleared`);
        await q.undo(); assert.equal(q.get(x, at), shows[r], `${told}: ${x} is back`);
        await q.type(x, '5', at); assert.equal(q.get(x, at), '5', `${told}: ${x} replaced`);
      }
    }
  }
});

test('an array of the file that cannot be changed yet, or not here, says why', async () => {
  const sheet = extra => [{name: 'Data', cells: {A1: 1, A2: 2, C4: ['A1:A2*2', 2, 'C4:C5'], C5: 4, H9: 1, ...extra}}];
  const stays = 'The array formulas of this worksheet cannot be changed ', stopped = /^Formula results are on hold\. .* Save the workbook and open it again to calculate\.$/, wait = 'Wait until the worksheet has been calculated, then change this formula.';
  const saved = 'Cell E4 shows the result saved in the file, which StatsDirect cannot check. It is for viewing only (≈).';
  for (const [kind, extra, why] of [
    ['on hold', {E4: ['A1:A2+1', 9, 'E4:E5'], E5: 9}, stays + 'yet. Cell E4 is on hold, because its result here differs from the one saved in the file. Choose Review results to compare them.'],
    ['not calculated', {E4: ['CUBESET("a",{"b";"c"})', 1, 'E4:E5'], E5: 2}, stays + `here. ${saved} Change them in Excel.`],
    ['for viewing only', {E4: ['CODE({"A";"µ"})', 65, 'E4:E5'], E5: 9}, stays + `here. ${saved} Change them in Excel.`]]) {
    for (const state of ['settled', 'awaited', 'stopped']) {
      const p = page(await excelWithResults(sheet(extra))), {store} = p.w.sheets[0]; await p.settled();
      if (state === 'stopped') p.link.send = () => Promise.reject(new Error('gone'));
      if (state !== 'settled') { store.type([[7, 8, '2']]); p.changed(); }
      if (state === 'stopped') await p.settled();
      const message = state === 'settled' ? why : state === 'awaited' ? wait : stopped, told = `${kind}, ${state}`;
      for (const x of [2, 4]) {
        for (const text of ['', '7', '=1+1']) assert.throws(() => store.type([[x, 3, text]]), {message}, `${told}: ${x}, ${text}`);
        assert.throws(() => store.clear([[x, 3, '']]), {message}, told);
        assert.throws(() => store.paste(x, 3, '7'), {message}, told);
        // A cell that it fills names the cell to edit.
        assert.throws(() => store.type([[x, 4, '7']]), {message: x === 4 && kind === 'not calculated' ? 'Cell E5 belongs to a formula that StatsDirect cannot change. Change it in Excel.' : `Spill result. Edit ${'ABCDE'[x]}4 to change this array.`}, told);
      }
      await p.settled();
      if (kind !== 'on hold' || state !== 'settled') continue;
      // With StatsDirect's results in use both can be changed.
      p.calc.accept(p.calc.state.generation); await p.settled();
      assert.deepEqual(p.refusals(), ['Data!C5: Spill result. Edit C4 to change this array.', 'Data!E5: Spill result. Edit E4 to change this array.']);
      await p.type('E4', '=A1:A2+5'); await p.type('C4', ''); await p.type('C5', '3');
      assert.deepEqual(['C4', 'C5', 'E4', 'E5'].map(x => p.get(x)), ['', '3', '6', '7']);
    }
  }
});

test('of a range of worksheets the first name decides, as in Excel: Q1:Q3!A1 begins at the cell Q1, and Jan:Q3!A1 at the worksheet Jan', async () => {
  // (Excel itself writes 'Q1:Q3'!A1 for the worksheets.)
  const cells = {D1: ['SUM(Q1:Q3!A1)', 60], D2: ["SUM('Q1:Q3'!A1)", 60], D3: ['SUM(Jan:Q3!A1)', 60], E1: ['Q1!A1+Q3!A1', 40], E2: ['SUM(Q1!A1:A2)', 11],
    F1: ['SUM(A1:Main!B2)', 1], F2: ['SUM(Main!A1:INDEX(Main!A:A,5):Main!B2)', 1], F3: ["SUM(Q1:'Q3'!A1)", 1], A5: 1};
  const book = () => excelWithResults([{name: 'Main', cells}, {name: 'Q1', cells: {A1: 10, A2: 1}}, {name: 'Q2', cells: {A1: 20}}, {name: 'Q3', cells: {A1: 30}}, {name: 'Jan', cells: {A1: 0}}]);
  // (Apostrophes may stand round any name. A range of worksheets needs them where its first name is a cell's.)
  const plain = text => text.replace(/'(\w+)'!/g, '$1!').replace(/'(\w+:\w+)'!/g, '<$1>!').replace(/\b([A-Za-z]+:\w+)!/g, '<$1>!');
  const reads = async (p, wanted) => {
    await p.settled();
    const saved = fileFormulas((await p.save()).opened);
    for (const [at, text] of Object.entries(wanted)) {
      assert.equal(plain(p.formula(at)), text, `${at} in the worksheet`);
      assert.equal(plain(saved[at]), text, `${at} in the file`);
    }
  };
  const p = page(await book());
  const before = {D1: 'SUM(Q1:Q3!A1)', D2: 'SUM(<Q1:Q3>!A1)', D3: 'SUM(<Jan:Q3>!A1)', E1: 'Q1!A1+Q3!A1', E2: 'SUM(Q1!A1:A2)', F1: 'SUM(A1:Main!B2)', F2: 'SUM(Main!A1:INDEX(Main!A:A,5):Main!B2)', F3: 'SUM(Q1:Q3!A1)'};
  await reads(p, before);
  for (const at of ['D1', 'D2', 'D3', 'F1', 'F3']) assert.ok(p.w.sheets[0].store.formulaUnavailable(at.charCodeAt(0) - 65, at[1] - 1), `${at} is for viewing only`);
  p.run('insertRow', 0, 0, 1, 2);
  await reads(p, {D3: 'SUM(Q3:Q3!A1)', D4: 'SUM(<Q1:Q3>!A1)', D5: 'SUM(<Jan:Q3>!A1)', E3: 'Q1!A1+Q3!A1', E4: 'SUM(Q1!A1:A2)', F3: 'SUM(A3:Main!B4)', F4: 'SUM(Main!A3:INDEX(Main!A:A,5):Main!B4)', F5: 'SUM(Q3:Q3!A1)'});
  p.run('insertColumn', 0, 0, 1, 1);
  await reads(p, {E3: 'SUM(R3:Q3!A1)', E4: 'SUM(<Q1:Q3>!A1)', E5: 'SUM(<Jan:Q3>!A1)', F3: 'Q1!A1+Q3!A1', G3: 'SUM(B3:Main!C4)', G5: 'SUM(R3:Q3!A1)'});
  p.w.undo(); p.changed(); p.w.undo(); p.changed();
  await reads(p, before);
  p.run('insertRow', 0, 0, 1, 1, {}, 3);
  await reads(p, {...before, D1: 'SUM(Q1:Q3!A2)', E1: 'Q1!A1+Q3!A2', F3: 'SUM(Q1:Q3!A2)'});
  p.run('renameSheet', 0, 0, 1, 1, {name: 'Start'}, 1);
  await reads(p, {D1: 'SUM(Q1:Q3!A2)', D2: 'SUM(<Start:Q3>!A1)', D3: 'SUM(<Jan:Q3>!A1)', E1: 'Start!A1+Q3!A2', E2: 'SUM(Start!A1:A2)', F1: 'SUM(A1:Main!B2)', F3: 'SUM(Q1:Q3!A2)'});
  p.run('renameSheet', 0, 0, 1, 1, {name: 'End'}, 3);
  await reads(p, {D1: 'SUM(Q1:End!A2)', D2: 'SUM(<Start:End>!A1)', D3: 'SUM(<Jan:End>!A1)', E1: 'Start!A1+End!A2', F3: 'SUM(Q1:End!A2)'});
});

test('a missing result does not displace a saved disagreement downstream, in either order', async () => {
  for (const [source, saved, local] of [['A1', 0, '1'], ['D1', '', '4']]) {
    const f = saved === 0 ? 'SUM(1E16,A1/2,-1E16)' : 'D1*2';
    const p = page(await excelWithResults([
      {name: 'Data', cells: {[source]: ['1+1'], B1: [f, saved], B2: 12, E1: 8}},
      {name: 'Other', cells: {A1: ['IFERROR(Data!B1,17)', saved], A2: 12}}
    ]));
    const check = async (q, held) => {
      await q.settled();
      assert.equal(q.calc.state.status, held ? 'review' : 'ready');
      for (const [s, x] of [[0, 1], [1, 0]]) {
        const seen = readings(q, {range: {x, y: 0, width: 1, height: 2}}, s);
        for (const reader of ['analysis', 'AI Assist', 'Tutor', 'R list', 'R data frame', 'summary'])
          if (held) assert.match(seen[reader], /hold|Review|stale|saved|calculat|unchecked/i, reader);
          else assert.deepEqual(seen[reader], [[local, '12']], reader);
      }
    };
    await check(p, true);
    const [d] = p.calc.reviewList().differences;
    assert.deepEqual([d.cell, d.previous, d.local], ['Data!B1', String(saved), local]);
    await p.type('E1', '9'); await check(p, true);
    await p.undo(); await check(p, true);
    await p.act(() => p.calc.accept(p.calc.state.generation)); await check(p, false);
    await p.type('E1', '10');
    const q = page((await p.save()).opened); await check(q, true);
    await q.act(() => q.calc.accept(q.calc.state.generation)); await check(q, false);
  }
});

test('a partly saved array checks the results that exist, including a saved empty string', async () => {
  for (const [anchor, child, held] of [[2, undefined, false], [undefined, 3, false], [undefined, 902, true], [2, '', true], [2, '3', true]]) {
    const p = page(await excelWithResults([{name: 'Data', cells: {
      A1: ['1+1'], B1: ['_xlfn.SEQUENCE(2,1,A1)', anchor, 'B1:B2'], ...(child === undefined ? {} : {B2: child}),
      C1: ['IFERROR(B2,17)', 3], D1: 11
    }}]));
    await p.settled();
    assert.equal(p.calc.state.status, held ? 'review' : 'ready');
    assert.equal(p.values(3, 1, 1).uncached, 0);
    if (held) {
      const [d] = p.calc.reviewList().differences;
      assert.deepEqual([d.cell, d.previous, d.local], ['Data!B2 (array at B1)', child === '3' ? '"3"' : String(child), '3']);
      assert.equal(p.values(1, 1, 2).uncached, 2);
      assert.equal(p.values(2, 1, 1).uncached, 1);
      await p.act(() => p.calc.accept(p.calc.state.generation));
    }
    assert.deepEqual(p.values(1, 1, 2).columns[0].values, ['2', '3']);
    assert.deepEqual(p.values(2, 1, 1).columns[0].values, ['3']);
  }
});

test('a saved volatile array checks a conflicting child even when a sibling is missing', async () => {
  for (const saved of [undefined, 2]) {
    const p = page(await excelWithResults([{name:'Data', cells:{
      A1: ['OFFSET(D1,0,0,3,1)', saved, 'A1:A3'], A3: 902,
      B1: ['IFERROR(N(A3),-99)', 4], D1: 2, D2: 3, D3: 4
    }}]));
    await p.settled();
    assert.equal(p.calc.state.status, 'review');
    assert.equal(p.values(0, 1, 3).uncached, 3);
    assert.equal(p.values(1, 1, 1).uncached, 1);
    await p.act(() => p.calc.accept(p.calc.state.generation));
    assert.deepEqual(p.values(0, 1, 3).columns[0].values, ['2', '3', '4']);
    assert.deepEqual(p.values(1, 1, 1).columns[0].values, ['4']);
  }
});

test('the clock and random draws refresh without a question, while a saved reference is checked', async () => {
  for (const changing of ['TODAY()', 'NOW()', 'RAND()', 'RANDBETWEEN(2,5)', '_xlfn.RANDARRAY(1)']) {
    const p = page(await excelWithResults([
      {name: 'Data', cells: {
        A1: [changing, -3], B1: ['A1+1', -2], C1: ['IFERROR(B1,4)', -2],
        D1: ['INDIRECT("A1")', -3], E1: ['OFFSET(A1,0,0)', -3], F1: ['SUM(A1:A3)', -3],
        G1: 5, H1: ['OFFSET(G1,0,0)', 901], I1: ['INDIRECT("G1")', 902],
        J1: ['IF(1,5,RAND())', 903], K1: ['IFERROR(H1,1)', 901],
        L1: ['OFFSET(G1,0,0)', 5], M1: ['INDIRECT("G1")', 5]
      }},
      {name: 'Other', cells: {A1: ['Data!C1', -2], B1: ['SUM(Data!A1:C1)', -7]}}
    ]));
    await p.settled();
    assert.deepEqual(p.calc.reviewList().differences.map(d => d.cell).sort(), ['Data!H1', 'Data!I1', 'Data!J1'], changing);
    const check = () => {
      for (let col = 0; col < 6; col++) assert.equal(p.values(col, 1, 1).uncached, 1, changing);
      for (let col = 0; col < 2; col++) assert.equal(p.values(col, 1, 1, 1).uncached, 1, changing);
      for (const at of ['G1', 'L1', 'M1']) assert.equal(p.get(at), '5', changing);
    };
    check();
    for (let col = 7; col <= 10; col++) assert.equal(p.values(col, 1, 1).uncached, 1, changing);
    await p.act(() => p.calc.accept(p.calc.state.generation));
    check();
    for (const at of ['H1', 'I1', 'J1', 'K1']) assert.equal(p.get(at), '5', changing);
  }
});

test('numeric worksheet inputs retain submillisecond dates and durations after saving', async () => {
  const cells = {}, dates = [], durations = [];
  for (let i = 0; i < 10; i++) {
    dates.push(46000 + i * 2 ** -28);
    durations.push(i * 2 ** -28);
    cells['A' + (i + 1)] = [undefined, dates[i], undefined, 'yyyy-mm-dd hh:mm:ss.000'];
    cells['B' + (i + 1)] = [undefined, durations[i], undefined, '[h]:mm:ss.000'];
  }
  const p = page(await excelWithResults([{name: 'Study', cells}]));
  await p.settled();
  const store = p.w.sheets[0].store, clip = new WorksheetClipboard();
  const text = clip.capture(store, dates.map((_, i) => i), [0, 1], 'time');
  clip.written('time', 17);
  const info = clip.ordinaryCells(store, text, {...clip.textCells(text), changeCount: 17});
  assert.ok(pasteBlock(store, 2, 0, text, undefined, info));
  p.changed(); await p.settled();
  for (const q of [p, await reopenedOnce(p)]) {
    const columns = [0, 1, 2, 3], source = analysisMetadata(q.w, 0, {columns});
    const pending = worksheetInput(source, columns, 1, 10);
    const data = columnValues(q.w, 0, pending.request);
    checkColumnData(data);
    const inputs = worksheetInputFrom(pending, data).columns;
    assert.deepEqual(inputs.map(c => c.serials), [dates, durations, dates, durations]);
    for (const c of inputs) assert.equal(c.values[0], c.values[1], 'one label for two distinct measurements');
  }
});
