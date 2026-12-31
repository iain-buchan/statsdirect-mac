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

const table = workbook([['a', 2, 1, null], ['b', null, 3, 1]]);
assert.equal(told((await run('Detabulate', {data: selected(table, rows([0, 1], 2, 4)).data})).frames), 'Row Category 1,1,2,2,2,2,3 | Column Category 1,1,1,2,2,2,2');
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
passed('child growth: each score beside its own child');
end();
