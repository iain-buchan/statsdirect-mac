// formula-spellings.mjs DRIVER ENGINE : formulas as other programs may write them into a file, with spaces, tabs and line breaks inside
// references, zeros before a row's number, capitals or none, an @ or an equals sign of their own, and without Excel's marks before
// newer functions and the names of LET and LAMBDA. Three readers must see the same
// references in them: the engine, the reader that moves the formulas which cells share, and the parser that rewrites formulas when a
// workbook is saved after a change. So one workbook is made twice, in Excel's spelling and in such a one, and both go through the same
// changes, saves and openings: every result must be the same. SPELLINGS (24 workbooks), SPELLING_SEED (1).
import assert from 'node:assert/strict';
import test from 'node:test';
import {page, excelWithResults} from './formula-page.mjs';

const workbooks = Number(process.env.SPELLINGS ?? 24);
let seed = Number(process.env.SPELLING_SEED ?? 1);
const random = () => { seed = (seed * 1103515245 + 12345) % 2147483648; return seed / 2147483648; }, pick = list => list[Math.floor(random() * list.length)];

// Marks for the places where another spelling may differ.
const GAP = '\u0001', SINGLE = '\u0002', ZEROS = '\u0003';
const excels = formula => formula.replaceAll(GAP, '').replaceAll(SINGLE, '').replaceAll(ZEROS, '');      // an @ before one cell changes nothing
const another = formula => {
  let text = (random() < .5 ? formula.replace(/_xl(fn|pm)\./g, '') : formula).replaceAll(GAP, () => random() < .5 ? '' : pick([' ', ' ', '  ', '\n', '\t ', '\u00a0'])).replaceAll(SINGLE, '@').replaceAll(ZEROS, () => random() < .85 ? '' : pick(['0', '00', '0000000']));
  if (random() < .3) text = text.replace(/"[^"]*"|'[^']*'|[^"']+/g, part => /^["']/.test(part) ? part : part.toLowerCase());
  return (random() < .1 ? pick([' ', '=', '= ', '+']) : '') + text;
};

const held = () => random() < .3 ? '$' : '', letter = () => pick(['A', 'B', 'C']), row = () => ZEROS + (1 + Math.floor(random() * 4)), cell = () => held() + letter() + held() + row();
const sheet = always => !always && random() < .55 ? '' : pick(['Data', "'Data'", 'data', 'Other', "'Two words'"]) + GAP + '!' + GAP;
// Whole columns and rows only of other worksheets: those of its own would read the formulas.
const range = () => sheet(true) + pick([() => cell() + GAP + ':' + GAP + cell(), () => held() + letter() + GAP + ':' + GAP + held() + letter(), () => held() + row() + GAP + ':' + GAP + held() + row(), cell])();
const single = () => pick(['', SINGLE + GAP, SINGLE + GAP, '-', '-' + SINGLE]) + sheet() + cell();
const formula = () => pick([() => `SUM(${range()})`, () => `SUM(${range()},${range()})`, () => `IFERROR(${single()},9)`, single, () => `${single()}+COUNT(${range()})`, () => `1+${single()}*2`,
  () => `ROWS(${range()})&"A : A"&COLUMNS(${range()})`, () => `IF(${single()}>2 , SUM(${range()}) , "@Data!A01 : 1")`, () => `COUNTIF(${range()},">1")`, () => `1.5E-05*${single()}`,
  () => `_xlfn.LET(_xlpm.n,${single()},_xlpm.all,COUNT(${range()}),_xlpm.n+_xlpm.all*2)`, () => `SUM(_xlfn.MAP(${range()},_xlfn.LAMBDA(_xlpm.v,_xlpm.v*2+${single()})))`])();

const addresses = Array.from({length: 22 * 14}, (_, i) => String.fromCharCode(65 + i % 14) + (1 + Math.floor(i / 14)));
const all = (p, what) => Object.fromEntries(p.w.sheets.flatMap(({name}, i) => addresses.map(a => [`${name}!${a}`, what(a, i)])).filter(([, v]) => v !== undefined && v !== null && v !== ''));
const changes = [['renameSheet', 0, 0, {name: 'Info'}, 3], ['renameSheet', 0, 0, {name: 'New Data'}, 1], ['renameSheet', 0, 0, {name: 'Q1'}, 2], ['insertRow', 0, 0, {}, 1], ['insertRow', 0, 2, {}, 1], ['insertColumn', 0, 0, {}, 1],
  ['insertColumn', 1, 0, {}, 1], ['deleteRow', 0, 1, {}, 1], ['deleteColumn', 1, 0, {}, 1], ['insertRow', 0, 0, {}, 0], ['insertColumn', 1, 0, {}, 0], ['deleteSheet', 0, 0, {confirmed: true}, 3], ['deleteSheet', 0, 0, {confirmed: true}, 2]];

test('formulas of a file mean the same however another program spelled them: opened, changed, saved and opened again', async () => {
  let compared = 0;
  for (let k = 0; k < workbooks; k++) {
    const started = seed, own = Array.from({length: 7}, formula), shared = Array.from({length: 3}, formula), steps = [pick(changes), pick(changes)], spelled = [];
    const make = spell => {
      const cells = {};
      for (let r = 1; r <= 4; r++) for (const [c, l] of ['A', 'B', 'C'].entries()) cells[l + r] = (r * 7 + c * 3) % 11 + 1;
      return excelWithResults([{name: 'Home', cells: {...cells, ...Object.fromEntries(own.map((f, i) => ['E' + (8 + i), [spell(f)]]))}, shared: Object.fromEntries(shared.map((f, i) => [`G${8 + 3 * i}:H${9 + 3 * i}`, spell(f)]))},
        {name: 'Data', cells}, {name: 'Other', cells: Object.fromEntries(Object.entries(cells).map(([a, v]) => [a, v * 10]))}, {name: 'Two words', cells: {A1: 5, B2: 6}}]);
    };
    let pair = [page(await make(excels)), page(await make(f => spelled.push(another(f)) && spelled.at(-1)))];
    const same = when => {
      const [wanted, found] = pair.map(p => all(p, p.get));
      for (const at of new Set([...Object.keys(wanted), ...Object.keys(found)])) {
        compared++;
        if (wanted[at] !== found[at]) assert.fail(`SPELLING_SEED=${started}, ${when}: ${at} is ${found[at]} instead of ${wanted[at]}: ${pair.map(p => JSON.stringify(all(p, p.formula)[at])).join(' and ')}, from ${JSON.stringify(spelled)}`);
      }
    };
    for (const p of pair) await p.settled();
    same('opened');
    for (const [command, x, y, options, on] of steps) {
      if (command === 'deleteSheet' && pair[0].w.sheets.length <= on) continue;
      for (const p of pair) { await p.run(command, x, y, 1, 1, options, Math.min(on, p.w.sheets.length - 1)); await p.settled(); }
      same(command);
      pair = await Promise.all(pair.map(async p => page((await p.save()).opened)));
      for (const p of pair) await p.settled();
      same(command + ', saved and opened');
    }
  }
  assert.ok(compared > workbooks * 60, `${compared} results compared`);
});
