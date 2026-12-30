// Run with the same workbook driver and formula engine as typed-formulas.mjs.
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {page, excelWithResults} from './formula-page.mjs';
import {worksheetRImport} from '../Grid/worksheet-r.mjs';

test('equal measurements stay equal on the page, at analysis, in R and across a save', async () => {
  const p = page(), x = 2 ** -25;
  await p.type('A1', String(x));
  await p.type('A2', '=1/33554432');
  await p.type('B1', '=STDEV.S(A1:A2)');
  await p.type('B2', '=IF(B1>0,999,1)');
  await p.type('B3', '=IFERROR(B2,77)');
  const q = page((await p.save()).opened);
  await q.settled();
  for (const book of [q, p]) {
    book.w.sheets[0].store.headerRow = false;
    assert.deepEqual(book.values(1, 1, 3).columns[0].values.map(Number), [0, 1, 1]);
    assert.deepEqual(book.values(0, 1, 2).columns[0].values.map(Number), [x, x]);
    const range = {x: 0, y: 0, width: 1, height: 2};
    const [column] = worksheetRImport(book.w, 0, {range}, 'selected').columns;
    assert.deepEqual(column.values, ['0x1.0000000000000p-25', '0x1.0000000000000p-25']);
  }
});

test('a .NET shortest decimal can read back as the neighbour below a power of two', async () => {
  const p = page(), powers = [];
  for (let e = -1022; e <= 1023; ++e) powers.push(2 ** e, -(2 ** e));
  await p.act(() => p.w.sheets[0].store.type(powers.map((x, r) => [0, r, x.toExponential(17)])));
  const {path, opened} = await p.save();
  const xml = execFileSync('unzip', ['-p', path, 'xl/worksheets/sheet1.xml'], {encoding: 'utf8'});
  const cells = [...xml.matchAll(/<c r="A(\d+)"[^>]*><v>([^<]+)<\/v>/g)];
  assert.equal(cells.length, powers.length);
  const q = page(opened);
  await q.settled();
  for (const [,row,text] of cells) {
    assert.equal(Number(text), powers[row - 1], 'saved number in A' + row);
    assert.equal(Number(q.get('A' + row)), powers[row - 1], 'reopened number in A' + row);
  }
});

test('single and mixed formula replies preserve both signs, including the values on either side', async () => {
  const bits = new DataView(new ArrayBuffer(8)), cells = {}, numbers = [];
  for (const e of [-958, -25]) for (const sign of [1, -1]) for (const step of [-1n, 0n, 1n]) {
    bits.setFloat64(0, 2 ** e);
    bits.setBigUint64(0, bits.getBigUint64(0) + step);
    const x = sign * bits.getFloat64(0), row = numbers.push(x);
    cells['A' + row] = x;
    cells['B' + row] = ['A' + row];
    cells['C' + row] = ['IFERROR(B' + row + ',77)'];
  }
  // Less than half numeric forces the mixed text/number block. C stays a binary column.
  for (let i = 1; i <= numbers.length + 1; i++) cells['B' + (numbers.length + i)] = ['"end"'];
  const p = page(await excelWithResults([{name: 'Data', cells}]));
  await p.settled();
  const q = page((await p.save()).opened);
  await q.settled();
  for (const book of [p, q]) for (const c of [0, 1, 2]) {
    const read = book.values(c, 1, numbers.length);
    assert.equal(read.uncached, 0);
    assert.deepEqual(read.columns[0].values.map(Number), numbers);
  }
  const {reply} = await p.link.ask({action: 'window', rows: numbers.length, cols: 3});
  assert.deepEqual(reply.values, numbers.map(x => [x, x, x]));
  const t = page();
  for (const e of [-958, -25]) {
    await t.type('A1', '=2^(' + e + ')');
    assert.equal(Number(t.get('A1')), 2 ** e);
  }
});
