import {test} from 'node:test';
import assert from 'node:assert/strict';
import {WorkbookStore} from './workbook.mjs';
import {graphicalPlaces} from './graphical-headings.mjs';
import {answered, gaveUp, linkBook, linkKey, linkPlace, relocate} from './graphical-links.mjs';

const link = (column, heading, workbook = 'Data.xlsx', row = 1) => ({workbook, sheet: 'Sheet1', row, column, heading});
const linked = (...links) => links.map((l, i) => ({id: 'v' + (i + 1), link: l}));
const book = titles => {
  const w = new WorkbookStore();
  w.load({name: 'Data.xlsx', sheets: [{name: 'Sheet1', rows: 9, columns: 6, headerRow: true,
    cells: titles.map((text, col) => ({row: 0, col, text, kind: 'text'}))}]});
  return w;
};
// One look at the worksheet, as the page and the app take it: the answers, and the diagram's links after them.
function look(nodes, titles, before) {
  const w = book(titles), asked = [...new Map(nodes.filter(n => n.link).map(n => [linkKey(n), n])).values()];
  const answers = graphicalPlaces(w, asked.map(n => n.link)).map(p => p ? {state: 'same', workbook: 'Data.xlsx', ...p} : {state: 'changed'});
  const now = answered(asked, answers, before);
  relocate(nodes, now.moves);
  const state = n => (now.places.get(linkKey(n)) ?? {state: gaveUp(n) ? 'changed' : ''}).state;
  return {moved: now.moved, states: nodes.map(state).join(' '), links: nodes.map(n => [n.link.workbook, n.link.column, n.link.heading])};
}
const distinct = nodes => assert.equal(new Set(nodes.filter(n => n.link).map(n => linkPlace(n.link))).size, nodes.filter(n => n.link).length);

test('two linked columns are deleted, one after the other, and come back: the links that Windows 5.4.19 has', () => {
  const nodes = linked(link('A', 'One'), link('B', 'Two'), link('C', 'Three'), link('D', 'Four')), whole = structuredClone(nodes);
  assert.deepEqual(look(nodes, ['One', 'Three', 'Four']), {moved: 2, states: 'same changed same same',
    links: [['Data.xlsx', 'A', 'One'], ['Missing column · Data.xlsx', 'B', 'Two'], ['Data.xlsx', 'B', 'Three'], ['Data.xlsx', 'C', 'Four']]});
  assert.deepEqual(look(nodes, ['One', 'Four']), {moved: 1, states: 'same changed changed same',
    links: [['Data.xlsx', 'A', 'One'], ['Missing column · Data.xlsx', 'B', 'Two'], ['Missing column · v3 · Data.xlsx', 'B', 'Three'], ['Data.xlsx', 'B', 'Four']]});
  distinct(nodes);
  assert.deepEqual(nodes.map(linkBook), Array(4).fill('Data.xlsx'), 'the mark is never part of the name');
  assert.equal(look(nodes, ['One', 'Two', 'Three', 'Four']).states, 'same same same same');
  assert.deepEqual(nodes, whole, 'the links are what they were');
});
test('a lost link keeps its place while no other column is there, and says nothing new at the next look', () => {
  const nodes = linked(link('A', 'One'), link('B', 'Two')), before = structuredClone(nodes);
  for (let i = 0; i < 2; i++) assert.deepEqual([look(nodes, ['One', 'Other']).states, nodes], ['same changed', before]);
});
test('a column belongs to one link: one that gave its place up does not take it back from another', () => {
  // The earlier versions could link two variables to one column. The first keeps it.
  const nodes = linked(link('A', 'One'), link('A', 'One'), link('B', 'Two'));
  relocate(nodes);
  assert.deepEqual(nodes.map(n => n.link.workbook), ['Data.xlsx', 'Missing column · Data.xlsx', 'Data.xlsx']);
  assert.deepEqual([look(nodes, ['One', 'Two']).states, nodes[1].link.workbook], ['same changed same', 'Missing column · Data.xlsx']);
  assert.equal(look(nodes.slice(1), ['One', 'Two']).states, 'same same');
  assert.deepEqual(nodes[1].link, link('A', 'One'), 'it is free again');
});
test('two links to one place under different headings: the one whose heading is there has it, whichever comes first', () => {
  for (const there of ['Old', 'New']) {
    const nodes = linked(link('A', 'Old'), link('A', 'New'));
    relocate(nodes);
    const {states} = look(nodes, [there]);
    assert.equal(states, there === 'Old' ? 'same changed' : 'changed same');
    assert.deepEqual(nodes.map(n => gaveUp(n)), [there !== 'Old', there !== 'New']);
    distinct(nodes);
  }
});
test('names keep their spelling, a new name is taken, and an unread workbook changes nothing', () => {
  const nodes = linked({...link('A', 'One'), workbook: 'DATA.xlsx', sheet: 'SHEET1'}), same = structuredClone(nodes);
  assert.deepEqual([look(nodes, ['One']).states, nodes], ['same', same]);
  const [n] = nodes, renamed = answered([n], [{state: 'same', workbook: 'New.xlsx', sheet: 'Sheet1', column: 'A'}]);
  assert.deepEqual([renamed.moved, [...renamed.moves.values()][0].workbook], [0, 'New.xlsx']);
  const found = {state: 'same'}, before = new Map([[linkKey(n), found]]);
  assert.equal(answered([n], [{state: 'unknown'}], before).places.get(linkKey(n)), found);
  assert.equal(answered([n], [{state: 'unknown'}]).places.get(linkKey(n)).state, 'unknown');
  const here = {state: 'here', workbook: 'Copy.xlsx', sheet: 'Sheet1', column: 'A'}, offer = answered([n], [here]);
  assert.deepEqual([offer.moves.size, offer.places.get(linkKey(n))], [0, here], 'a workbook in front is offered, not taken');
});
