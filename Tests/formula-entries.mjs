// formula-entries.mjs DRIVER ENGINE : formulas that Excel for Windows answered, typed in the page. The page decides whether a formula is stored as an
// ordinary one or as one that may fill cells, and with that what it means in the file. So each is typed as a user types it, and what is
// for use must be what Excel gave for it when it was typed there (the last answer of its line in excel-handed-on.txt, the first in
// excel-lambda-forms.txt and excel-named-lookups.txt). The formulas stand in row 2, as they did in Excel, twelve columns apart. ENTRIES (4:
// every fourth formula), ENTRY (0: from which on), LISTS.
// The page has to store each formula in the form in which Excel stores it, and to show an older one as Excel shows it.
import assert from 'node:assert/strict';
import {readFileSync, writeFileSync} from 'node:fs';
import test from 'node:test';
import {page, excelWithResults} from './formula-page.mjs';
import {editableFormula, parseNewEntry, visibleFormula} from '../Grid/formula-entry.mjs';
import functions from '../Grid/formula-functions.json' with {type: 'json'};

const every = Number(process.env.ENTRIES ?? 4), from = Number(process.env.ENTRY ?? 0), apart = 12, first = 700, abreast = 180;
const lists = (process.env.LISTS ?? 'excel-handed-on.txt excel-lambda-forms.txt excel-named-lookups.txt').split(' ');
const letters = c => c < 26 ? String.fromCharCode(65 + c) : letters(Math.floor(c / 26) - 1) + String.fromCharCode(65 + c % 26);
const plain = text => text.slice(1, -1).replace(/\\(.)/g, '$1');
const content = v => v.startsWith('"') ? plain(v) : /^(?:TRUE|FALSE)$|^[=#]/.test(v) ? [v.replace(/^=/, ''), undefined] : Number(v);
// The formula of a name as a file holds it. (The names of LET and LAMBDA are small letters in the lists, and nothing else is.)
const held = formula => (/\b(?:LAMBDA|LET)\(/.test(formula) ? formula.replace('[n]', '_xlop.n').replace(/(?<![\w.$])[a-z]\b/g, '_xlpm.$&') : formula)
  .replace(/(?<![\w.])[A-Z][A-Z0-9.]*(?=\()/g, name => ['', '_xlfn.', '_xlfn._xlws.'][/^(?:LAMBDA|LET)$/.test(name) ? 1 : functions[name]?.[2] ?? 0] + name);

/** The worksheets of a list: what stands in the cells, the names, and each formula with Excel's answers. */
function recorded(list) {
  const sections = [];
  let note = '';
  for (const line of readFileSync(new URL('../FormulaEngine/Tests/' + list, import.meta.url), 'utf8').split('\n')) {
    if (line[0] === '#') note = line;
    if (!line || line[0] === '#') continue;
    const [what, ...answers] = line.split('\t'), head = /^(cell|name) (.+)/.exec(what);
    if (!head) { sections.at(-1).asked.push([what, ...answers]); continue; }
    // (Of formulas that were placed as ordinary ones Excel was not asked how it stores them.)
    if (!sections.length || sections.at(-1).asked.length) sections.push({cells: {}, names: {}, asked: [], placed: /\(placed as ordinary formulas\b/.test(note)});
    if (head[1] === 'name') sections.at(-1).names[head[2]] = held(answers[0]);
    else sections.at(-1).cells[head[2]] = content(answers[0]);
  }
  return sections;
}

/** {1,"a";2,TRUE} as rows of answers; any other answer is one. */
const table = answer => answer[0] !== '{' ? [[answer]] : [...answer.slice(1, -1).matchAll(/((?:"(?:[^"\\]|\\.)*"|[^,;"])+)([,;]?)/g)].reduce((rows, [, one, after]) => {
  rows.at(-1).push(one); if (after === ';') rows.push([]); return rows;
}, [[]]);

/** What stands in the page where Excel gave this answer, if it is something else. With one row and one column more than Excel filled: nothing may stand there. */
function otherwise(p, c, answer) {
  const rows = table(answer), shown = [], {store} = p.w.sheets[0];
  let same = true;
  for (let r = 0; r <= rows.length; r++) for (let i = 0; i <= Math.min(rows[0].length, apart - 1); i++) {
    const there = rows[r]?.[i], here = p.get(letters(c + i) + (r + 2)), number = store.numberAt(c + i, r + 1);
    if (here !== '') shown.push(here);
    same &&= there === undefined || there === '""' ? here === '' : there[0] === '"' ? here === plain(there) : /^[T#F]/.test(there) ? here === there :
      Math.abs(number - Number(there)) <= 1e-13 * Math.abs(Number(there));
  }
  return same ? null : `Excel ${answer}, here ${shown.join(' ')}`;
}

test('typed in the page, a formula gives what it gives in Excel, or is for viewing only', async () => {
  let typed = 0, used = 0, n = 0;
  const wrong = [];
  // (The lines of the other lists begin with the form in which Excel stores the formula, and the answer in that form comes first.)
  for (const {cells, names, asked, placed} of lists.flatMap(recorded)) {
    // (What tells its own place would tell another one here.)
    const own = asked.map(([form, ...line]) => !/^(?:array|ordinary)$/.test(form) ? [form, line.at(-1)] : placed ? [line[0], line[1], line.at(-1)] : line.slice(0, 2))
      .filter(([formula]) => n++ % every === from && !formula.includes('COLUMN()'));
    for (let k = 0; k < own.length; k += abreast) {
      const p = page(await excelWithResults([{name: Object.values(names).some(name => name.includes('S1!')) ? 'S1' : 'Sheet1', cells: {...cells, [letters(first + (abreast + 1) * apart) + '60']: 'end'}}], names)), {store} = p.w.sheets[0], entered = [];
      await p.settled();
      await p.act(() => {
        for (const [i, [formula, answer, asArray]] of own.slice(k, k + abreast).entries()) {
          const c = first + i * apart;
          // Some that Excel takes are not taken here, with the reason: a number of 17 figures, a union.
          try { store.type([[c, 1, '=' + formula]]); entered.push([c, formula, asArray && store.authoredFormulas.get(c + ',1').startsWith('~D~') ? asArray : answer]); } catch { }
        }
        return true;
      });
      for (let i = 0; i < 80 && store.formulasStale; i++) await p.settled();
      assert.ok(!store.formulasStale);
      for (const [c, formula, answer] of entered) {
        typed++;
        if (store.formulaUnavailable(c, 1)) continue;
        used++;
        const found = otherwise(p, c, answer);
        if (found) wrong.push(`=${formula}: ${found}`);
      }
      await p.save();
    }
  }
  assert.deepEqual(wrong, []);
  assert.ok(typed > n / every * .97 && used > typed * .5, `${typed} formulas typed, ${used} for use`);
  console.log(`${typed} formulas typed, ${used} of them for use`);
});

/** What the engine tells the page of the names. */
const told = async names => page(await excelWithResults([{name: 'S1', cells: {A1: 1}}, {name: 'Data', cells: {A1: 1}}], names)).w.sheets[0].store.formulaNames;
const sheets = ['S1', 'Sheet1'];

test('a formula is stored in the form in which Excel stores it, and what Excel does not take is refused', async () => {
  // Excel closes when it opens an ordinary formula of its own in which the whole calculation of a LAMBDA is one of these functions with an @ before
  // it, which Excel does not write into the file. Such a formula goes into the file as an array formula, which reads the same.
  const closes = formula => {
    const text = formula.replace(/"(?:[^"]|"")*"/g, given => '"'.padEnd(given.length, '_'));
    return [...text.matchAll(/\bLAMBDA\(/g)].some(({index}) => {
      let depth = 1, from = index + 7, at = from;
      for (; at < text.length; at++) {
        if (/[({]/.test(text[at])) depth++; else if (/[)}]/.test(text[at])) { if (--depth === 0) break; } else if (text[at] === ',' && depth === 1) from = at + 1;
      }
      const call = /^ *@ *(?:ROW|COLUMN|CELL|FORMULATEXT|ISFORMULA|FILTERXML|IFERROR|IFNA)(?=\()/.exec(text.slice(from, at));
      if (!call) return false;
      let inner = 0, end = from + call[0].length;
      do { if (text[end] === '(') inner++; else if (text[end] === ')') inner--; end++; } while (inner);
      return !text.slice(end, at).trim();
    });
  };
  const count = {array: 0, ordinary: 0, refused: 0}, wrong = [], taken = [];
  let safe = 0;
  for (const list of ['excel-stored-as.txt', 'excel-stored-places.txt', 'excel-shown.txt', 'excel-shown-5.txt', 'excel-shown-6.txt', 'excel-at.txt',
    'excel-errors-and-lists.txt', 'excel-inside-others.txt', 'excel-row-in-arrays.txt', 'excel-list-of-one.txt', 'excel-lambda-forms.txt', 'excel-named-lookups.txt', 'excel-near-whole.txt'])
    for (const {names, asked, placed} of recorded(list)) {
      if (placed) continue;
      const known = await told(names);
      for (const [what, formula, , form] of asked) {
        // (A name for a reference that is gone stands for several cells to Excel, and is the error here. The result is the error in both forms.)
        const stored = /^(?:array|ordinary|-)$/.test(what) ? what : /^(?:array|ordinary)$/.test(form) && form;
        if (!stored || /\bLost\b/.test(formula)) continue;
        let entry = null;
        try { entry = parseNewEntry('=' + formula, sheets, known); } catch { }
        if (stored === '-') { if (entry) taken.push(formula); continue; }
        const as = entry ? entry.dynamic ? 'array' : 'ordinary' : 'refused';
        count[as]++;
        const instead = stored === 'ordinary' && closes(formula) && 'array';
        if (entry && instead) safe++;
        if (entry && (as !== (instead || stored) || entry.body !== formula)) wrong.push(`=${formula}: ${stored} in Excel, ${as} here`);
      }
    }
  assert.deepEqual(wrong.slice(0, 20), [], wrong.length + ' otherwise');
  assert.deepEqual(taken, []);
  // Refused with the reason: numbers of 17 figures, links to other places, unions and the like.
  assert.ok(count.array > 53000 && count.ordinary > 45700 && count.refused < 2300, JSON.stringify(count));
  assert.ok(safe > 240 && safe < 260, safe + ' as array formulas, for Excel\'s sake');
  console.log(`the form of ${count.array + count.ordinary} formulas is Excel's, but for ${safe}`);
});

test('an older formula is shown for editing as Excel shows it', async () => {
  let same = 0, not = 0;
  const wrong = [];
  for (const list of ['excel-at.txt', 'excel-shown.txt', 'excel-shown-5.txt', 'excel-shown-6.txt'])
    for (const {names, asked} of recorded(list)) {
      const known = await told(names);
      for (const [what, formula, first, second] of asked) {
        if (!/^(?:entered|both)$/.test(what)) continue;
        const excel = list === 'excel-at.txt' ? second : first, here = editableFormula(formula, sheets, known);
        if (here === null) { not++; if (!NOT_EDITED.test(formula)) wrong.push(`=${formula}: not shown`); continue; }
        // (Excel leaves out a + before a number in INDEX, and it takes a name for a reference that is gone for several cells.)
        if (/INDEX\(A1:A3,\+1\)/.test(formula) || /\bLost\b/.test(formula)) continue;
        if (here === excel) same++; else wrong.push(`=${formula}: ${excel} in Excel, ${here} here`);
      }
    }
  if (process.env.SHOWN) writeFileSync(process.env.SHOWN, [...wrong, ''].join('\n'));
  assert.deepEqual(wrong.slice(0, 20), [], wrong.length + ' otherwise');
  assert.ok(same > 29000 && not < 400, `${same} shown as in Excel, ${not} not for editing`);
  console.log(`${same} older formulas are shown as in Excel, ${not} are not for editing`);
});
// Numbers of 17 figures, links to other places, properties of a cell that a formula typed here cannot ask for, a function that the workbook has not,
// and a lookup in what LET gives.
const NOT_EDITED = /\d\.?\d{15}|\d{16}|HYPERLINK\(|CELL\(|\bFB\(|^LET\(.*XLOOKUP\(7,q,/;

/** Types each formula in a row of its own page, and gives what the file then holds of it, or null where it is not taken. */
async function typedAndSaved(p, formulas) {
  const {store} = p.w.sheets[0], taken = [];
  await p.act(() => {
    for (const [i, formula] of formulas.entries()) try { store.type([[first + i * apart, 1, '=' + formula]]); taken.push(i); } catch { }
    return true;
  });
  for (let i = 0; i < 80 && store.formulasStale; i++) await p.settled();
  const sheet = (await p.save()).opened.sheets[0], held = new Map(sheet.cells.filter(x => x.row === 1 && x.formula).map(x => [x.col, x.formula])),
    arrays = new Set(sheet.formulaRegions?.filter(a => a.arrayKind === 'dynamic').map(a => a.firstColumn));
  return formulas.map((_, i) => taken.includes(i) ? {file: held.get(first + i * apart), array: arrays.has(first + i * apart)} : null);
}
const ending = {[letters(first + (abreast + 1) * apart) + '60']: 'end'};

test('typed with an @, a formula stands in the file as Excel writes it', async () => {
  const typed = recorded('excel-at.txt').flatMap(({asked}) => asked.filter(([what]) => what === 'typed')), wrong = [];
  let n = 0;
  for (let k = 0; k < typed.length; k += abreast) {
    const part = typed.slice(k, k + abreast), p = page(await excelWithResults([{name: 'S1', cells: ending}]));
    await p.settled();
    for (const [i, found] of (await typedAndSaved(p, part.map(([, formula]) => formula))).entries()) {
      const [, formula, , form, file] = part[i];
      if (!found) continue;
      n++;
      if (found.file !== file || found.array !== (form === 'array')) wrong.push(`=${formula}: ${file} (${form}) in Excel, ${found.file}${found.array ? ' (array)' : ''} here`);
    }
  }
  if (process.env.TYPED) writeFileSync(process.env.TYPED, [...wrong, ''].join('\n'));
  assert.deepEqual(wrong.slice(0, 20), [], wrong.length + ' otherwise');
  assert.ok(n > 1400, n + ' formulas typed');
});

test('an older formula entered again as it is shown gives what it gave, and is in the file what it was', async () => {
  const wrong = [], other = [];
  let n = 0, both = 0, used = 0, several = 0;
  for (const list of ['excel-shown.txt', 'excel-shown-5.txt', 'excel-shown-6.txt'])
    for (const {cells, names, asked} of recorded(list)) {
      const known = await told(names), own = [];
      for (const [what, formula] of asked) if (/^(?:entered|both)$/.test(what) && n++ % every === from) {
        const shown = editableFormula(formula, sheets, known);
        if (shown !== null) own.push([formula, shown]);
      }
      for (let k = 0; k < own.length; k += abreast) {
        const part = own.slice(k, k + abreast), place = i => letters(first + i * apart) + '2';
        const older = page(await excelWithResults([{name: 'S1', cells: {...cells, ...ending, ...Object.fromEntries(part.map(([formula], i) => [place(i), [formula, undefined]]))}}], names));
        const p = page(await excelWithResults([{name: 'S1', cells: {...cells, ...ending}}], names)), {store} = p.w.sheets[0], was = older.w.sheets[0].store;
        await Promise.all([older.settled(), p.settled()]);
        const files = await typedAndSaved(p, part.map(([, shown]) => shown));
        for (const [i, [formula, shown]] of part.entries()) {
          const c = first + i * apart, at = place(i);
          both++;
          if (!files[i] && SEVERAL.test(formula)) { several++; continue; }
          // (An @ of the file's own may be one that Excel shows there in any case.)
          if (!files[i] || !files[i].array && !formula.includes('@') && visibleFormula(files[i].file) !== formula) other.push(`=${formula}: ${files[i]?.file} from =${shown}`);
          if (store.formulaUnavailable(c, 1) || was.formulaUnavailable(c, 1)) continue;
          used++;
          if (older.get(at) !== p.get(at) && !DIFFERENT.test(formula)) wrong.push(`=${formula}: ${older.get(at)}, and ${p.get(at)} as =${shown}`);
        }
      }
    }
  if (process.env.AGAIN) writeFileSync(process.env.AGAIN, [...wrong, '--', ...other, ''].join('\n'));
  assert.deepEqual(wrong.slice(0, 20), [], wrong.length + ' otherwise');
  assert.deepEqual(other.slice(0, 20), [], other.length + ' otherwise in the file');
  assert.ok(every > 1 || several === 25, `${several} with the IRR of several ranges`);
  console.log(`${both} older formulas entered again, ${used} of them for use in both ways`);
});
// Not taken when they are typed: Excel for Mac may close on them (Grid/formula-entry.test.mjs). In the cell that holds one it stays as it is.
const SEVERAL = /\bIRR\((?:\{-100,230,-132\},)?(?:OFFSET|INDIRECT)\(/;
// Excel too gives something else for these in the form in which it stores what is typed (excel-again.txt).
const DIFFERENT = /IFERROR\(SEQUENCE\(3\)\/0,|^AGGREGATE\(14,6,-A1:B3,D1:D3\)$|INDEX\(A1:[AB]3,ERFC\(Data\)/;

test('an older formula and what it is entered again as give what they give in Excel, and so does an @ before a sign', async () => {
  const wrong = [];
  let n = 0, used = 0;
  for (const {cells, names, asked} of recorded('excel-again.txt')) {
    const known = await told(names);
    for (let k = 0; k < asked.length; k += abreast) {
      const part = asked.slice(k, k + abreast).map(([what, formula, ...answers]) => what === 'typed' ? {formula, text: formula, form: answers[0], holds: answers[1], file: answers[2]} :
        {formula, was: answers[0], text: answers[1], form: answers[2], holds: answers[3]});
      const older = page(await excelWithResults([{name: 'S1', cells: {...cells, ...ending, ...Object.fromEntries(part.flatMap(({formula, was}, i) => was === undefined ? [] : [[letters(first + i * apart) + '2', [formula, undefined]]]))}}], names));
      const p = page(await excelWithResults([{name: 'S1', cells: {...cells, ...ending}}], names));
      await Promise.all([older.settled(), p.settled()]);
      const files = await typedAndSaved(p, part.map(({text}) => text));
      for (const [i, {formula, was, text, form, holds, file}] of part.entries()) {
        const c = first + i * apart;
        n++;
        if (was !== undefined && editableFormula(formula, sheets, known) !== text) wrong.push(`=${formula}: shown as =${editableFormula(formula, sheets, known)}, in Excel =${text}`);
        if (!files[i]) { wrong.push(`=${text} is not taken`); continue; }
        if (files[i].array !== (form === 'array')) wrong.push(`=${text}: ${form} in Excel`);
        if (file !== undefined && files[i].file !== file) wrong.push(`=${text}: ${file} in Excel's file, ${files[i].file} here`);
        for (const [q, answer] of [[older, was], [p, holds]]) {
          if (answer === undefined || q.w.sheets[0].store.formulaUnavailable(c, 1)) continue;
          used++;
          const found = otherwise(q, c, answer);
          if (found) wrong.push(`=${q === p ? text : formula}: ${found}`);
        }
      }
    }
  }
  if (process.env.ONCE) writeFileSync(process.env.ONCE, [...wrong, ''].join('\n'));
  assert.deepEqual(wrong, []);
  assert.ok(n > 240 && used > n, `${n} formulas, ${used} answers for use`);
});
