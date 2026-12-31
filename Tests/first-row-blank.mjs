// Columns that start with a blank cell, or have one below, from the page's read of the worksheet through the engine to the page's cells:
//   node Tests/first-row-blank.mjs Tests/operation-driver FullEngine/publish/StatsDirectEngine.dylib
// Every result stands beside the row that it comes from, and the rows of columns that were selected together stay together.
// The cases of Windows (tests/Learning/FirstRowBlank.cs), whose columns moved up by one row before 5.4.35.
import assert from 'node:assert/strict';
import {column, connect, put, rows, selected, workbook} from './page-engine.mjs';

const {run, end} = connect(...process.argv.slice(2)), passed = what => console.log('PASS: ' + what);
const told = frames => frames.map(frame => Array.from({length: frame.columns}, (_, c) => {
  const own = new Map(frame.cells.filter(cell => cell.col === c).map(cell => [cell.row, cell.kind === 'text' && cell.row ? `'${cell.text}'` : cell.text]));
  return own.get(0) + ' ' + Array.from({length: frame.lengths[c]}, (_, r) => own.get(r + 1) || '.').join(',');
}).join(' | ')).join('; ');

// A column with blank cells at its start, within it and below it, beside a longer column that is not selected.
const wide = [null, 5, 0.25, 9, null, 2, null, null], share = [null, 0.5, 0.25, 0.9, null, 0.2, null, null], names = wide.map((_, r) => 'p' + r);
const COMMANDS = {
  TransformLog: {c: 0}, TransformLog10: {c: 0}, TransformLogit: {discrete: 'proportion'}, TransformProbit: {discrete: 'proportion'}, TransformAngular: {discrete: 'proportion'},
  TransformZSD: {}, TransformECDF: {}, TransformCumulate: {}, Rank: {'tie-correction': '1'}, Normal: {method: 'vdW'}, Standardize: {mode: 'msd'}, LadderPowers: {c: 0}
};
for (const [operation, answers] of Object.entries(COMMANDS)) {
  const values = answers.discrete ? share : wide, results = [];
  for (const [given, last] of [[values, 9], [values, 7], [values.filter(v => v !== null), 5]]) {
    const book = workbook([['x', ...given], ['id', ...names]]), input = selected(book, rows([0], 2, last)), {frames} = await run(operation, {...answers, data: input.data});
    put(book, frames, input, 'LastColumn');
    results.push(Array.from({length: frames[0].columns}, (_, c) => column(book, 2 + c, 9)));
  }
  const [whole, part, dense] = results;
  assert.deepEqual(part, whole, operation + ': the blank cells below the data make no difference');
  whole.forEach((result, c) => {
    assert.deepEqual([1, 5, 7, 8].map(r => result[r]), ["'*'", "'*'", '.', '.'], `${operation}: a blank cell has no result, ${result.join(' ')}`);
    assert.deepEqual([2, 3, 4, 6].map(r => result[r]), dense[c].slice(1, 5), `${operation}: the results beside their rows, ${result.join(' ')}`);
    assert.ok(dense[c].slice(1, 5).every(v => Number.isFinite(Number(v))), operation);
  });
}
passed(Object.keys(COMMANDS).length + ' transformations, ranks and scores: each result beside its own row');

const grouped = workbook([['Group', 'p', 'q', 'p', 'q', 'p'], ['x', null, 2, 3, 4, 5], ['y', 1, 2, 3, 4, null]]), of = (...area) => selected(grouped, rows(...area)).data;
assert.equal(told((await run('GroupSplit', {gids: of([0], 2, 6), data: of([1, 2], 2, 6)})).frames), 'x~Group=p .,3,5 | y~Group=p 1,3,. | x~Group=q 2,4 | y~Group=q 2,4');
assert.equal(told((await run('Sort', {data: of([2], 2, 6), sort: 'desc', link: true, linkdata: of([1], 2, 6)})).frames), 'Sort: y (by x) 4,3,2');
passed('columns split by a group and sorted by another column keep their rows together');

// A blank cell at the end of a column of groups is a missing group, as one within it is, also where the selection goes on below the data.
const ends = [null, 'a', 'a', 'b', 'b', 'c', 'c'], halves = [null, 'x', 'y', 'x', 'y', 'x', 'y'], numbers = [null, 1, 2, 3, 4, 5, 6], notes = Array.from({length: 12}, (_, r) => 'n' + r);
const last = (column, name) => [name, ...column.slice(1, 6), null], whole = (column, name) => [name, ...column.slice(1)];
for (const end of [7, 12]) {
  const split = workbook([last(ends, 'G'), whole(numbers, 'V'), notes]), cells = (book, c) => selected(book, rows([c], 2, end)).data;
  assert.equal(told((await run('GroupSplit', {gids: cells(split, 0), data: cells(split, 1)})).frames), 'V~G=a 1,2 | V~G=b 3,4 | V~G=c 5 | V~G=* (missing) 6');
  for (const table of [[last(ends, 'G'), whole(halves, 'H')], [whole(ends, 'G'), last(halves, 'H')]]) {
    const book = workbook([...table, notes]);
    assert.equal(told((await run('Tabulate', {rows: cells(book, 0), columns: cells(book, 1)})).frames), "undefined '(n = 5)','G:a','G:b','G:c' | undefined 'H:x','1','1','1' | undefined 'H:y','1','1','0'");
  }
  // The same rows, with the one that has no second group last and in the middle.
  const order = [0, 1, 2, 6, 3, 4, 5], second = last(halves, 'H'), crossed = async places => {
    const book = workbook([places.map(r => whole(ends, 'G')[r]), places.map(r => second[r]), notes]);
    return (await run('Crosstabs', {c1: cells(book, 0), c2: cells(book, 1)})).html.replace(/Book[^<]*/g, '');
  };
  assert.equal(await crossed([0, 1, 2, 3, 4, 5, 6]), await crossed(order));
}
passed('a blank cell at the end of a column of groups is a missing group');

const table = workbook([['a', 2, 1, null], ['b', null, 3, 1]]);
assert.equal(told((await run('Detabulate', {data: selected(table, rows([0, 1], 2, 4)).data})).frames), 'Row Category 1,1,2,2,2,2,3 | Column Category 1,1,1,2,2,2,2');
// An empty heading beside another one is a heading too, in separate ranges as in one rectangle.
const uneven = heading => workbook([['Count', 1, 2, null], [heading, 4, 5, 6]]), apart = [{column: 0, firstRow: 1, lastRow: 4}, {column: 1, firstRow: 1, lastRow: 4}];
const counted = async (book, areas) => told((await run('Detabulate', {data: selected(book, areas, undefined, 'NumericPreserveRows').data})).frames);
for (const areas of [rows([0, 1], 2, 4), apart]) for (const heading of ['Other', null])
  assert.equal(await counted(uneven(heading), areas), 'Row Category 1,1,1,1,1,2,2,2,2,2,2,2,3,3,3,3,3,3 | Column Category 1,2,2,2,2,1,1,2,2,2,2,2,2,2,2,2,2,2');
// The same above the rows of the column that it goes with: separate ranges of whole columns.
const pair = workbook([['Y', 3, 5, 4, 8, 9], [null, 1, 2, 3, 4, 5]]), y = selected(pair, [{column: 0, firstRow: 1, lastRow: 6}], undefined, 'NumericPreserveRows').data;
const line = x => run('SimpleLinearRegression', {y, x}).then(({html}) => html.replace(/<[^>]+>/g, ' ').match(/=\s*-?[\d.]+/g).slice(0, 6).join(' '));
const typed = selected(pair, [{column: 1, firstRow: 2, lastRow: 6}], undefined, 'NumericPreserveRows').data;
assert.equal(await line(selected(pair, [{column: 1, firstRow: 1, lastRow: 6}], undefined, 'NumericPreserveRows', {first: 2, last: 6}).data), await line(typed));
const holes = workbook([['a', 12, 5, 3, 6], ['b', null, 9, 4, 2], ['c', 7, 8, 11, null]]);
await assert.rejects(run('ExactChiRbyC', {data: selected(holes, rows([0, 1, 2], 2, 5)).data}), /missing values|Invalid data/);
const full = [['a', 12, 5, 3, 6], ['b', 1, 9, 4, 2], ['c', 7, 8, 11, 5]], report = async (book, last) => (await run('ExactChiRbyC', {data: selected(book, rows([0, 1, 2], 2, last)).data})).html.replace(/Book[^<]*/g, '');
assert.equal(await report(workbook([...full, ['id', ...names]]), 9), await report(workbook(full), 5));
passed('tables with a blank cell: counted where they stand, or refused; the empty rows below a table are no part of it');

// A second preference that is not given is the first one again.
const choices = second => workbook([['Places', 1, 2, 1, null], ['First', 2, 1, 3, 2], ['Second', second, 2, 1, 3]]);
const placed = async second => { const book = choices(second); return (await run('Preferences', {seed: 5, capacities: selected(book, rows([0], 2, 4)).data, preferences: selected(book, rows([1, 2], 2, 5)).data})).html.replace(/Book[^<]*/g, ''); };
assert.equal(await placed(null), await placed(2));
passed('a preference that is not given is the one before it');

// The first child was not measured, and one has no age. The z score of each other child is that of the same child without them.
const children = [['Height', null, 110, 120, 130, 135, null, null], ['Age', 5, 5, 7, null, 9.5, null, null], ['Sex', '1', '1', '0', '1', '0', null, null], ['Notes', 'p', 'q', 'r', 's', 't', 'u', 'v']];
async function growth(columns, last) {
  const book = workbook(columns), input = selected(book, rows([0], 2, last));
  const {frames} = await run('ChildGrowth', {standardisation: 'standing-height|age|cdc2000,uk1990', standard: 'uk1990', 'age-unit': 'year', 'sex-coding': 'f0m1', 'z-correction': 'all', 'include-centiles': false,
    measure: input.data, x: selected(book, rows([1], 2, last)).data, sex: selected(book, rows([2], 2, last)).data});
  put(book, frames, input, 'LastColumn');
  return column(book, columns.length, 8).slice(1);
}
const grown = await growth(children, 6), alone = await growth(children.slice(0, 3).map(column => [0, 2, 3, 5].map(r => column[r])), 4);
assert.deepEqual([grown[1], grown[2], grown[4]], alone.slice(0, 3)); assert.deepEqual([grown[0], grown[3], ...grown.slice(5)], ["'*'", "'*'", '.', '.']);
assert.ok(alone.slice(0, 3).every(z => Math.abs(Number(z)) < 4), alone.join(' '));
// The last child has no code for the sex: no score, where versions before 5.4.35 took a girl.
const unknown = children.map((column, c) => c === 2 ? [...column.slice(0, 5), null, null, null] : column);
for (const end of [6, 8]) assert.deepEqual((await growth(unknown, end)).slice(0, 5), [...grown.slice(0, 4), "'*'"].map((z, r) => r === 4 ? z : grown[r]));
// Weeks of pregnancy correct an age: they are asked for where the standard goes by age, and not where it goes by height.
for (const [standardisation, standard, weeks] of [['weight|age|cdc2000,uk1990,who2007,whoPreTerm,whoTerm', 'uk1990', true], ['weight|height|cdc2000,who2007', 'who2007', false]]) {
  const asked = [], book = workbook([['Weight', 14, 15], ['X', 95, 97], ['Sex', '1', '0']]), given = {standardisation, standard, 'age-unit': 'month', 'sex-coding': 'f0m1',
    ...Object.fromEntries(['measure', 'x', 'sex'].map((name, c) => [name, selected(book, rows([c], 2, 3)).data]))};
  await run('ChildGrowth', new Proxy(given, {has: (answers, name) => (asked.push(name), name in answers)}));
  assert.equal(asked.includes('gestational-age'), weeks, asked.join(' '));
}
passed('child growth: each score beside its own child');

// Selecting blank rows below a label or classifier does not allow it to start a row late. Check either selection extended,
// with a hidden row inside the data as well as without. The extra column keeps the blank ends within the worksheet.
for (const hiddenSpans of [[], [{columns: false, first: 3, last: 3}]]) {
  const book = workbook([['Height', 110, 120, 130, 125, 135, 141, 139], ['Age', 5, 6, 7, 8, 9, 10, 11], ['Sex', 1, 0, 1, 0, 1, 0, 1],
    ['Group', 'a', 'a', 'a', 'b', 'b', 'b', 'b'], ['Site', 'x', 'y', 'x', 'y', 'x', 'y', 'x'], notes], {hiddenSpans});
  const read = (c, first, last) => selected(book, rows([c], first, last)).data;
  const scores = sex => run('ChildGrowth', {standardisation: 'standing-height|age|cdc2000,uk1990', standard: 'uk1990', 'age-unit': 'year',
    'sex-coding': 'f0m1', 'z-correction': 'all', 'include-centiles': false, measure: read(0, 2, 8), x: read(1, 2, 8), sex}).then(s => told(s.frames));
  assert.equal(await scores(read(2, 2, 10)), await scores(read(2, 2, 8)));
  for (const last of [9, 10]) await assert.rejects(scores(read(2, 3, last)), /column C provides data from rows 3 to 9/);
  const cross = (c1, c2) => run('Crosstabs', {c1, c2}).then(s => s.html.replace(/Book[^<]*/g, ''));
  const right = await cross(read(3, 2, 8), read(4, 2, 8));
  for (const last of [8, 10]) {
    assert.equal(await cross(read(3, 2, last), read(4, 2, 10)), right);
    for (const tail of [9, 10]) await assert.rejects(cross(read(3, 2, last), read(4, 3, tail)), /column E provides data from rows 3 to 9/);
  }
}
passed('trailing blanks in labels and classifiers preserve the matching worksheet rows');

// The last selection can be shorter when labels are padded beside missing measurements. The worksheet uses this last
// selection as the destination. Choosing only the five labels must place each score beside the same child as choosing all seven rows.
for (const hiddenSpans of [[], [{columns: false, first: 6, last: 6}]]) {
  const scores = async last => {
    const fromFive = (heading, ...values) => [heading, null, null, null, ...values];
    const book = workbook([fromFive('Height', 110, 120, 130, 125, 135), fromFive('Age', 5, 6, 7, 8, 9, 10, 11), fromFive('Sex', 1, 0, 1, 0, 1)], {hiddenSpans});
    const sex = selected(book, rows([2], 5, last));
    const {frames} = await run('ChildGrowth', {standardisation: 'standing-height|age|cdc2000,uk1990', standard: 'uk1990', 'age-unit': 'year',
      'sex-coding': 'f0m1', 'z-correction': 'all', 'include-centiles': false,
      measure: selected(book, rows([0], 5, 11)).data, x: selected(book, rows([1], 5, 11)).data, sex: sex.data});
    put(book, frames, sex, 'LastColumn');
    return column(book, 3, 11);
  };
  const whole = await scores(11);
  assert.deepEqual(whole.slice(1, 4), ['.', '.', '.']);
  for (let r = 4; r <= 8; r++) {
    if (r === 6 && hiddenSpans.length) assert.equal(whole[r], '.');
    else assert.ok(Number.isFinite(Number(whole[r])));
  }
  assert.deepEqual(whole.slice(9), ["'*'", "'*'"]);
  assert.deepEqual(await scores(9), whole);
}
passed('short labels preserve the worksheet rows of the scores');
end();
