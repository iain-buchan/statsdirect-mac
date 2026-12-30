// formula-entries.mjs DRIVER ENGINE : formulas that Excel for Windows answered, typed in the page. The page decides whether a formula is stored as an
// ordinary one or as one that may fill cells, and with that what it means in the file. So each is typed as a user types it, and what is
// for use must be what Excel gave for it when it was typed there (the last answer of its line in excel-handed-on.txt). The formulas stand
// in row 2, as they did in Excel, twelve columns apart. ENTRIES (4: every fourth formula), ENTRY (0: from which on).
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import test from 'node:test';
import {page, excelWithResults} from './formula-page.mjs';

const every = Number(process.env.ENTRIES ?? 4), from = Number(process.env.ENTRY ?? 0), apart = 12, first = 700, abreast = 180;
const letters = c => c < 26 ? String.fromCharCode(65 + c) : letters(Math.floor(c / 26) - 1) + String.fromCharCode(65 + c % 26);
const plain = text => text.slice(1, -1).replace(/\\(.)/g, '$1');
const content = v => v.startsWith('"') ? plain(v) : /^(?:TRUE|FALSE)$|^[=#]/.test(v) ? [v.replace(/^=/, ''), undefined] : Number(v);
// The formula of a name as a file holds it.
const held = formula => (formula.includes('LAMBDA') ? formula.replace('[n]', '_xlop.n').replace(/(?<![\w.$])[xnwa]\b(?!\()/g, '_xlpm.$&') : formula)
  .replace(/(?<![\w.])(?:LAMBDA|LET|MAP|IFNA|IFS|ISOMITTED)(?=\()/g, '_xlfn.$&');

/** The worksheets of the file: what stands in the cells, the names, and each formula with Excel's answers. */
function recorded() {
  const sections = [];
  for (const line of readFileSync(new URL('../FormulaEngine/Tests/excel-handed-on.txt', import.meta.url), 'utf8').split('\n')) {
    if (!line || line[0] === '#') continue;
    const [what, ...answers] = line.split('\t');
    if (what.startsWith('name ')) { sections.at(-1).names[what.slice(5)] = held(answers[0]); continue; }
    if (!what.startsWith('cell ')) { sections.at(-1).asked.push([what, answers.at(-1)]); continue; }
    if (!sections.length || sections.at(-1).asked.length) sections.push({cells: {}, names: {}, asked: []});
    sections.at(-1).cells[what.slice(5)] = content(answers[0]);
  }
  return sections;
}

/** {1,"a";2,TRUE} as rows of answers; any other answer is one. */
const table = answer => answer[0] !== '{' ? [[answer]] : [...answer.slice(1, -1).matchAll(/((?:"(?:[^"\\]|\\.)*"|[^,;"])+)([,;]?)/g)].reduce((rows, [, one, after]) => {
  rows.at(-1).push(one); if (after === ';') rows.push([]); return rows;
}, [[]]);

test('typed in the page, a formula gives what it gives in Excel, or is for viewing only', async () => {
  let typed = 0, used = 0, n = 0;
  const wrong = [];
  for (const {cells, names, asked} of recorded()) {
    // (What tells its own place would tell another one here.)
    const own = asked.filter(([formula]) => n++ % every === from && !formula.includes('COLUMN()'));
    for (let k = 0; k < own.length; k += abreast) {
      const p = page(await excelWithResults([{name: 'Sheet1', cells: {...cells, [letters(first + (abreast + 1) * apart) + '60']: 'end'}}], names)), {store} = p.w.sheets[0], entered = [];
      await p.settled();
      await p.act(() => {
        for (const [i, [formula, answer]] of own.slice(k, k + abreast).entries()) {
          const c = first + i * apart;
          // Some that Excel takes are not taken here, with the reason: a number of 17 figures, @ before a sign, a union.
          try { store.type([[c, 1, '=' + formula]]); entered.push([c, formula, answer]); } catch { }
        }
        return true;
      });
      for (let i = 0; i < 80 && store.formulasStale; i++) await p.settled();
      assert.ok(!store.formulasStale);
      for (const [c, formula, answer] of entered) {
        typed++;
        const rows = table(answer), shown = [];
        if (store.formulaUnavailable(c, 1)) continue;
        used++;
        let same = true;
        // With one row and one column more than Excel filled: nothing may stand there.
        for (let r = 0; r <= rows.length; r++) for (let i = 0; i <= Math.min(rows[0].length, apart - 1); i++) {
          const there = rows[r]?.[i], here = p.get(letters(c + i) + (r + 2)), number = store.numberAt(c + i, r + 1);
          if (here !== '') shown.push(here);
          same &&= there === undefined || there === '""' ? here === '' : there[0] === '"' ? here === plain(there) : /^[T#F]/.test(there) ? here === there :
            Math.abs(number - Number(there)) <= 1e-13 * Math.abs(Number(there));
        }
        if (!same) wrong.push(`=${formula}: Excel ${answer}, here ${shown.join(' ')}`);
      }
      await p.save();
    }
  }
  assert.deepEqual(wrong, []);
  assert.ok(typed > n / every * .97 && used > typed * .5, `${typed} formulas typed, ${used} for use`);
  console.log(`${typed} formulas typed, ${used} of them for use`);
});
