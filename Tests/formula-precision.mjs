// Run with the same workbook driver and formula engine as typed-formulas.mjs.
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {page, loose, excelWithResults} from './formula-page.mjs';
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

// What a double cannot hold, and what nearly cancels out: the cells, the formula, its right value, and what Mac 1.4.0 gave for use before its fourth review.
// An answer for use is the right one, and so is all that reads it. What is for viewing only takes all its readers with it: undefined stands for that.
// Where Excel has 0 for the right answer, or may have a rest where that is 0, a choice by it is for viewing only (IN_DOUBT).
const whole = {A1: '=1E16+2', A2: '=-1E16'}, tiny = {C1: '=1E-160', C2: '=2E-160', C3: '=3E-160', C4: '=4E-160'}, T = '=2^-550', square = {
  A1: T, B1: '=A1', C1: '=A1', D1: 0, E1: 1, A2: 0, B2: 1, C2: 0, D2: '=A1', E2: 0, A3: 0, B3: 0, C3: 1, D3: '=-(2^-611)', E3: 0, A4: 0, B4: 0, C4: 0, D4: '=A1', E4: 0, A5: 0, B5: 0, C5: 0, D5: 0, E5: 1};
const large = {A1: '=2^1022', B1: '=A1', A2: '=A1', B2: '=-A1'}, small = {A1: '=2^-512', B1: 0, A2: 0, B2: '=2^-512'};
const LOST = [
  [{}, 'ERF(1,1)', 0], [{A1: 0, A2: 0}, 'ERF(A1,A2)', 0],
  [whole, 'SUM(A1:A2)', undefined, 0], [whole, 'AVERAGE(A1:A2)', undefined, 0], [whole, 'IF(SUM(A1:A2)=0,999,1)', undefined, 999], [whole, 'SUMIF(A1:A2,"<>x")', undefined, 0], [whole, 'SUMPRODUCT(A1:A2)', undefined, 0],
  [whole, 'INDEX(MMULT({1,1},A1:A2),1,1)', undefined, 0], [whole, 'INDEX(TREND(A1:A2,{1;1},1),1,1)', undefined, 0], [whole, 'SUM(A1/2,A2/2)*2', 2], [{}, 'SUM(1+2^-52,-1)*2^52', undefined, 0],
  [{}, 'SUM(0.1,0.2,-0.3)', 0], [{}, 'SUM(1E16,1,-1E16)', 1],
  [square, 'INDEX(MINVERSE(A1:E5),1,4)', undefined, 0], [square, '(D2+D3)/A1', 1],
  [large, 'INDEX(MINVERSE(A1:B2),1,1)', undefined, 0], [large, 'INDEX(MMULT(A1:B2,MINVERSE(A1:B2)),1,1)', undefined, 0], [small, 'MDETERM(A1:B2)', undefined, 0], [small, 'MDETERM(A1:B2)/A1/B2', undefined, 0],
  [{H1: '=2^-1022'}, 'AVERAGE(H1,0)/H1', undefined, 0], [tiny, 'COVARIANCE.S(C1:C4,C1:C4)/C1/C1', undefined, 0], [tiny, 'SUMPRODUCT(C1:C4,C1:C4)/C1/C1', undefined, 0],
  [{}, 'PPMT(1,1024,1025,4)', -1, 0], [{}, 'PMT(1,1025,4)', -4], [{}, 'IPMT(1,1024,1025,4)', -3], [{}, 'FV(-0.5,1075,0,-(2^1023))*2^52', 1, 0], [{}, 'NPV(1,VSTACK(SEQUENCE(1023,1,0,0),2^1023))', 0.5, 0],
  [{}, 'XNPV(1,HSTACK(-0.25,2^1023),{40000,413760})', 0.25, -0.25], [{}, 'SERIESSUM(1E-200,2,1,{1E300})*1E100', 1, 0], [{}, 'SERIESSUM(0.1,322,1,{1E300})*1E22', 1, 0.9881312916824931],
  [{}, 'MIRR(VSTACK(-1E200,SEQUENCE(399,1,0,0),1E-200),0,0)', -0.9, -1],
  [{}, 'NPV(0.01,97,-97.97)', 0], [{}, 'NPV(0.01,9.7E307,-9.797E307)', 0, -1.99584030953472e292],
  [{}, 'PMT(0,1,1000000000000.01,-1000000000000)*100', -1], [{}, 'PPMT(0,1,1,1000000000000.01,-1000000000000)*100', -1], [{}, 'FV(0,1,1000000000000.01,-1000000000000)*100', -1],
];
const IN_DOUBT = ['SUM(A1/2,A2/2)*2', 'SUM(1E16,1,-1E16)', 'NPV(0.01,97,-97.97)', 'FV(-0.5,1075,0,-(2^1023))*2^52', 'SERIESSUM(1E-200,2,1,{1E300})*1E100'];
const readers = {J2: '=IFERROR(J1,654)', J3: '=J1+0', J4: '=IF(J1=0,999,1)', J5: '=SUM(J1,J1)', J7: '=J1*{1,1}'}, read = x => ({J1: x, J2: x, J3: x, J4: x === 0 ? 999 : 1, J5: 2 * x, J7: x, K7: x, there: x});
const placed = address => [address.charCodeAt(0) - 65, Number(address.slice(1)) - 1];
function told(book, k, right) {
  const {sheets} = book.w, found = {}, places = Object.keys(read(0)).map(at => [at, ...(at === 'there' ? [sheets.at(-1).store, 0, k] : [sheets[k].store, ...placed(at)])]);
  for (const [at, store, c, r] of places) found[at] = store.whyUnusable(c, r) ? undefined : Number(store.numberAt(c, r) ?? store.get(c, r));
  const wanted = read(right ?? NaN);
  if (IN_DOUBT.includes(LOST[k][1])) { assert.equal(found.J4, undefined, `${LOST[k][1]}: the choice J4 is for viewing only`); delete wanted.J4; }
  for (const at in wanted) if (right === undefined) assert.equal(found[at], undefined, `${LOST[k][1]}: ${at} is for viewing only`);
    else assert.ok(Math.abs(found[at] - wanted[at]) <= 2e-14 * Math.abs(wanted[at]), `${LOST[k][1]}: ${at} is ${found[at]}, not ${wanted[at]}`);
}

test('what a double loses is right or for viewing only, with its readers, after a save and a recovery', async () => {
  const start = () => loose('Lost', [...LOST.map((_, k) => ({name: 'Case' + (k + 1), more: {columns: 12}, cells: {}})), {name: 'Readers', more: {rows: 99}, cells: {}}]), p = page(start());
  for (const [k, [cells, formula]] of LOST.entries()) {
    for (const [at, value] of Object.entries({...cells, J1: '=' + formula, ...readers})) await p.type(at, String(value), k);
    await p.type('A' + (k + 1), `=IFERROR(Case${k + 1}!J1,654)`, LOST.length);
  }
  const {opened} = await p.save();
  for (const book of [() => p, () => page(opened), () => page(start(), undefined, p.steps)].map(open => open())) {
    await book.settled();
    for (const [k, [, , right]] of LOST.entries()) told(book, k, right);
  }
});

test('a saved result that had lost its answer goes on hold, with all that reads it', async () => {
  const wrong = [...LOST.entries()].filter(([, x]) => x.length > 3), file = text => String(text).replace(/^=/, '').replace(/\b(VSTACK|HSTACK|SEQUENCE|COVARIANCE\.S)\(/g, '_xlfn.$1(');
  const p = page(await excelWithResults([...LOST.map(([cells, formula, , was], k) => ({name: 'Case' + (k + 1), cells: was === undefined ? {A1: 1} : {
    ...Object.fromEntries(Object.entries(cells).map(([at, value]) => [at, typeof value === 'number' ? value : [file(value)]])), J1: [file(formula), was],
    ...Object.fromEntries(Object.entries(readers).filter(([at]) => at !== 'J7').map(([at, text]) => [at, [file(text), read(was)[at]]]))}})),
  {name: 'Readers', cells: Object.fromEntries(wrong.map(([k, x]) => ['A' + (k + 1), [`IFERROR(Case${k + 1}!J1,654)`, x[3]]]))}]));
  await p.settled();
  const q = page((await p.save()).opened);
  await q.settled();
  for (const book of [p, q]) for (const [k, x] of wrong) for (const at of ['J1', 'J2', 'J3', 'J5', 'there']) {
    const [store, c, r] = at === 'there' ? [book.w.sheets.at(-1).store, 0, k] : [book.w.sheets[k].store, ...placed(at)];
    assert.ok(store.whyUnusable(c, r), `${x[1]} saved as ${x[3]}: ${at} may not be used`);
  }
});
