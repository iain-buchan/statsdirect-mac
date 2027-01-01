// The form in which Excel stores a typed formula: "array" (t="array" with cm="1") or "ordinary". Excel decides by the text
// alone and never by the values. The rule was found by typing formulas into Excel for Windows; excel-places.txt holds what
// each function's arguments take and explains the words used here. For reference; nothing in the program uses it.
//   storedAs('LEN(A1:A3)', { QE: 'IF(TRUE,,5)' }, readPlaces(text of excel-places.txt))      without the = in front
//   node excel-form.mjs excel-stored-as.txt excel-stored-places.txt                          compares it with Excel's forms
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

// A class of argument: the kinds that make the formula an array formula in the plain zone, and inside a place for arrays.
const EVERY = 'range list worked several spill open union unsure';
const CLASSES = {
  V: [EVERY, 'range list worked several spill open'],
  X: ['list worked several open unsure', 'list worked'],
  C: ['list worked several open unsure', ''],
  W: ['range worked open', 'range worked open'],
  L: ['list worked', 'list worked'],
  P: [EVERY, ''],
  H: [EVERY, 'range worked open'],
  N: ['', ''],
};
const LATE = new Set(['P', 'H']);                                        // these see a place for arrays only right inside it
const makes = (letter, zone, kind) => CLASSES[letter][zone === 'plain' || zone === 'once' && LATE.has(letter) ? 0 : 1].split(' ').includes(kind);
const within = (zone, letter) => letter === 'a' ? 'arrays' : letter === 'p' || zone !== 'arrays' ? 'plain' : letter === 's' ? 'arrays' : 'once';
const IN_PAIRS = new Set(['AVERAGEIFS', 'COUNTIFS', 'IFS', 'MAXIFS', 'MINIFS', 'SORTBY', 'SUMIFS']);

export function readPlaces(text) {
  const places = new Map();
  for (const line of text.split(/\r?\n/)) {
    const [name, gives, places_] = line.split('\t');
    if (gives && !line.startsWith('#')) places.set(name, { gives, places: places_ ? places_.split(' ') : [] });
  }
  return places;
}

export function storedAs(formula, names, places) {
  const defined = kindsOf(names || {});
  let array = false;                                                    // set by the first place that finds too much
  const kind = kindOf(read(formula), 'plain', defined);
  return array || !['one', 'maybe', 'union', 'unsure'].includes(kind) ? 'array' : 'ordinary';

  function kindOf(node, zone, known) {
    switch (node.is) {
      case 'number': case 'constant': case 'cell': case 'nothing': return 'one';
      case 'area': return 'range';
      case 'list': return 'list';
      case 'spill': return 'spill';                                       // A1#
      case 'brackets': return kindOf(node.of, zone, known);
      case 'name': return known[node.name]?.kind ?? (places.has(node.name) ? 'one' : 'open');
      case 'union': {                                                     // (A1,B1); a + in front of a part counts for nothing
        const kinds = node.of.map((part) => kindOf(part.sign === '+' && part.of.length === 1 ? part.of[0] : part, 'plain', known));
        return kinds.every((kind) => ['one', 'maybe', 'range', 'union', 'spill'].includes(kind)) ? 'union' : 'unsure';
      }
      case 'between': node.of.forEach((part) => kindOf(part, 'plain', known)); return 'range';
      case 'crossing': return node.of.some((part) => part.is === 'cell') ? 'one' : 'range';
      case 'at': kindOf(node.of, node.of.is === 'call' ? 'at' : 'plain', known); return 'one';
      case 'operator': {
        const kinds = node.of.map((part) => kindOf(part, zone, known));
        if (kinds.some((kind) => makes('V', 'arrays', kind))) array = true;
        return kinds.some((kind) => ['maybe', 'union', 'unsure'].includes(kind)) ? 'maybe' : 'one';
      }
      case 'invoke':                                                      // LAMBDA(…)(…), or a name for one
        node.args.forEach((part) => kindOf(part, 'plain', known));
        kindOf(node.of, 'plain', known);
        return 'open';
      default: return kindOfCall(node, zone, known);
    }
  }

  function kindOfCall(node, zone, known) {
    const { name, args } = node;
    if (name === 'LET') {
      const inner = { ...known };
      for (let i = 0; i + 1 < args.length; i += 2) {
        const kind = kindOf(args[i + 1], 'plain', inner);
        inner[args[i].name] = { kind: kind === 'maybe' ? 'one' : kind === 'one' || kind === 'range' ? kind : 'open', whole: whole(args[i + 1], inner) };
      }
      const kind = kindOf(args[args.length - 1], 'plain', inner);
      return kind === 'maybe' ? 'one' : kind === 'one' || kind === 'range' ? kind : 'open';
    }
    if (name === 'LAMBDA') {
      const inner = { ...known };
      for (const parameter of args.slice(0, -1)) inner[parameter.name] = { kind: 'open' };
      kindOf(args[args.length - 1], 'plain', inner);
      return 'one';                                                       // what a call of it gives is open
    }
    if (name === 'SINGLE') { kindOf(args[0], args[0].is === 'call' ? 'at' : 'plain', known); return 'one'; }
    const own = places.get(name);
    if (!own) {                                                            // a name for a LAMBDA; or GETPIVOTDATA, CUBESET and their kin
      args.forEach((part) => kindOf(part, 'plain', known));
      return known[name] ? 'open' : 'one';
    }
    if (own.gives === 'worked' && (zone === 'plain' || zone === 'once')) array = true;          // CELL and FILTERXML
    let maybe = false;
    const kinds = args.map((part, index) => {
      const [letter, passes] = placeOf(name, own.places, index, args.length);
      const kind = kindOf(part, within(zone, passes), known);
      if (makes(letter, zone, kind)) array = true;
      else if (letter !== 'N' && (kind === 'maybe' || makes(letter, 'plain', kind))) maybe = true;
      return kind;
    });
    if (own.gives !== 'own') return own.gives === 'one' && maybe ? 'maybe' : own.gives;
    const [first = 'one', second = 'one', third = 'one', fourth = 'one'] = kinds;
    const many = (kind) => kind !== 'one' && kind !== 'maybe';
    switch (name) {
      case 'IF': case 'CHOOSE': return first !== 'one' ? 'open' : together(kinds.slice(1));
      case 'IFERROR': case 'IFNA': return kinds.some(many) ? 'worked' : 'one';
      case 'ROW': case 'COLUMN': case 'ISFORMULA': case 'FORMULATEXT': return many(first) ? 'worked' : 'one';
      case 'VLOOKUP': case 'HLOOKUP': return many(third) ? 'worked' : 'one';
      case 'HYPERLINK': return many(second) ? 'worked' : 'one';
      case 'INDEX': {
        const indexes = args.slice(1, 3).map((part) => whole(part, known));
        if (first === 'one') return 'one';
        if (first === 'unsure') return args.length === 2 ? 'open' : 'one';
        const reference = first === 'range' || first === 'union';
        if (args.length === 2) return indexes[0] && reference ? 'one' : reference ? 'range' : 'open';
        return indexes.every(Boolean) ? 'one' : reference ? 'range' : 'open';
      }
      case 'OFFSET': {
        const single = (part) => part?.is === 'number' && Number(part.text) === 1;
        if (args.length === 3) return first === 'one' ? 'one' : 'range';
        if (args.length === 4) return first === 'one' && single(args[3]) ? 'one' : 'range';
        return single(args[3]) && single(args[4]) ? 'one' : 'range';
      }
      case 'XLOOKUP': {
        const uncertain = (kind) => ['open', 'list', 'several', 'worked'].includes(kind);
        if (uncertain(third) || uncertain(fourth)) return 'several';
        if (fourth !== 'one') return 'spill';
        if (third === 'one') return 'one';
        const looked = size(args[1], known), given = size(args[2], known);
        return looked && given && looked.rows !== looked.columns && !(given.rows && given.columns) ? 'one' : 'spill';
      }
      default: return 'one';
    }
  }
}

// What the workbook's names stand for: one value, a range, or a calculation, which is open whatever it gives.
const READ = new WeakMap();
function kindsOf(names) {
  if (READ.has(names)) return READ.get(names);
  const defined = {};
  for (const [name, text] of Object.entries(names)) {
    let node = read(text);
    while (node.is === 'brackets') node = node.of;
    const kind = ['number', 'constant', 'cell'].includes(node.is) ? 'one' : node.is === 'area' ? 'range' : 'open';
    defined[name.toUpperCase()] = { kind, whole: whole(node, {}), size: size(node, {}) };
  }
  READ.set(names, defined);
  return defined;
}

// What IF and CHOOSE hand on, taken together.
function together(kinds) {
  const others = kinds.filter((kind) => kind !== 'one' && kind !== 'maybe');
  return !others.length ? 'one' : others.every((kind) => ['range', 'spill', 'union'].includes(kind)) ? 'range' : 'open';
}

function placeOf(name, places, index, count) {
  if (name === 'SWITCH' && index > 0) return places[index % 2 && index < count - 1 ? 1 : 2];
  while (index >= places.length) index = IN_PAIRS.has(name) ? index - 2 : places.length - 1;
  return places[index];
}

// An index that Excel sees to be one row or column: a whole number from 1 on as it is typed, MATCH(…), or a name for either.
function whole(node, known) {
  if (!node) return false;
  if (node.is === 'brackets' || node.is === 'operator' && node.sign === '+' && node.of.length === 1) return whole(Array.isArray(node.of) ? node.of[0] : node.of, known);
  if (node.is === 'number') { const n = Number(node.text); return Number.isInteger(n) && n >= 1 && n <= 1048576; }
  if (node.is === 'name') return !!known[node.name]?.whole;
  if (node.is !== 'call') return false;
  if (node.name !== 'LET') return node.name === 'MATCH';
  const last = node.args[node.args.length - 1];
  return last.is === 'name' && node.args.some((part, i) => i % 2 === 0 && i + 1 < node.args.length && part.name === last.name && whole(node.args[i + 1], known));
}

// Whether a range has several rows and several columns, where its text or its name says so.
function size(node, known) {
  if (!node) return null;
  if (node.is === 'brackets') return size(node.of, known);
  if (node.is === 'name') return known[node.name]?.size ?? null;
  if (node.is === 'cell') return { rows: false, columns: false };
  if (node.is !== 'area') return null;
  const [a, b] = node.text.slice(node.text.lastIndexOf('!') + 1).replace(/\$/g, '').toUpperCase().split(':');
  const parts = (text) => [text.replace(/\d+/, ''), text.replace(/[A-Z]+/, '')];
  const [[c1, r1], [c2, r2]] = [parts(a), parts(b)];
  return { rows: r1 !== r2 || !r1, columns: c1 !== c2 || !c1 };
}

// Reading a formula, without its =.
const SHEET = String.raw`(?:(?:'(?:[^']|'')*'|[\p{L}_][\p{L}\p{N}_.]*)!)?`;
const TOKEN = new RegExp([
  String.raw`(?<text>"(?:[^"]|"")*")`,
  String.raw`(?<error>${SHEET}#(?:NULL!|DIV/0!|VALUE!|REF!|NAME\?|NUM!|N/A|SPILL!|CALC!|GETTING_DATA))`,
  String.raw`(?<area>${SHEET}(?:\$?[A-Za-z]{1,3}\$?\d+:\$?[A-Za-z]{1,3}\$?\d+|\$?[A-Za-z]{1,3}:\$?[A-Za-z]{1,3}|\$?\d+:\$?\d+)(?![\p{L}\p{N}_.(]))`,
  String.raw`(?<cell>${SHEET}\$?[A-Za-z]{1,3}\$?\d+(?![\p{L}\p{N}_.(]))`,
  String.raw`(?<number>(?:\d+\.?\d*|\.\d+)(?:[Ee][+-]?\d+)?)`,
  String.raw`(?<word>${SHEET}[\p{L}_\\][\p{L}\p{N}_.\\?]*)`,
  String.raw`(?<sign><=|>=|<>|[-+*/^&=<>%@#:(){},;\[\]])`,
].join('|'), 'uy');

function read(formula) {
  const tokens = [];
  for (let at = 0; at < formula.length;) {
    const space = /[ \t\r\n]+/y;
    space.lastIndex = at;
    const gap = space.exec(formula);
    if (gap) { at = space.lastIndex; if (tokens.length) tokens[tokens.length - 1].gap = true; continue; }
    TOKEN.lastIndex = at;
    const found = TOKEN.exec(formula);
    if (!found) throw new Error(`cannot read ${formula.slice(at, at + 20)}`);
    const [kind, text] = Object.entries(found.groups).find(([, value]) => value !== undefined);
    tokens.push({ kind, text });
    at = TOKEN.lastIndex;
  }
  let next = 0;
  const is = (...signs) => tokens[next]?.kind === 'sign' && signs.includes(tokens[next].text);
  const expect = (sign) => { if (!is(sign)) throw new Error(`${sign} expected in ${formula}`); next++; };
  const ORDER = [['=', '<', '>', '<=', '>=', '<>'], ['&'], ['+', '-'], ['*', '/'], ['^']];
  const node = binary(0);
  if (next < tokens.length) throw new Error(`left over: ${tokens[next].text} in ${formula}`);
  return node;

  function binary(level) {
    if (level === ORDER.length) return signed();
    let left = binary(level + 1);
    while (is(...ORDER[level])) { const sign = tokens[next++].text; left = { is: 'operator', sign, of: [left, binary(level + 1)] }; }
    return left;
  }
  function signed() {
    if (is('+', '-')) { const sign = tokens[next++].text; return { is: 'operator', sign, of: [signed()] }; }
    let value = reference();
    while (is('%')) { next++; value = { is: 'operator', sign: '%', of: [value] }; }
    return value;
  }
  function reference() {
    if (is('@')) { next++; return { is: 'at', of: is('+', '-') ? signed() : reference() }; }
    let value = after(primary());
    for (;;) {
      if (is(':')) { next++; value = { is: 'between', of: [value, after(primary())] }; }
      else if (tokens[next - 1]?.gap && next < tokens.length && (['cell', 'area', 'word'].includes(tokens[next].kind) || is('('))) value = { is: 'crossing', of: [value, after(primary())] };
      else return value;
    }
  }
  function after(value) {
    for (;;) {
      if (is('#')) { next++; value = { is: 'spill', of: value }; }
      else if (is('(') && !tokens[next - 1].gap && ['call', 'invoke', 'brackets'].includes(value.is)) value = { is: 'invoke', of: value, args: list() };
      else return value;
    }
  }
  function list() {
    expect('(');
    const parts = [];
    if (is(')')) { next++; return parts; }
    for (;;) {
      parts.push(is(',', ')') ? { is: 'nothing' } : is('[') ? optional() : binary(0));
      if (is(',')) { next++; continue; }
      expect(')');
      return parts;
    }
  }
  function optional() { expect('['); const name = tokens[next++].text.toUpperCase(); expect(']'); return { is: 'name', name }; }
  function primary() {
    const token = tokens[next++];
    if (!token) throw new Error(`too short: ${formula}`);
    if (token.kind === 'number') return { is: 'number', text: token.text };
    if (token.kind === 'text' || token.kind === 'error') return { is: 'constant' };
    if (token.kind === 'cell' || token.kind === 'area') return { is: token.kind, text: token.text };
    if (token.kind === 'word') {
      const name = token.text.slice(token.text.lastIndexOf('!') + 1).toUpperCase();
      if (is('(') && !token.gap) return { is: 'call', name, args: list() };
      return name === 'TRUE' || name === 'FALSE' ? { is: 'constant' } : { is: 'name', name };
    }
    if (token.text === '{') { while (!is('}')) next++; next++; return { is: 'list' }; }
    if (token.text === '(') {
      const parts = [binary(0)];
      while (is(',')) { next++; parts.push(binary(0)); }
      expect(')');
      return parts.length > 1 ? { is: 'union', of: parts } : { is: 'brackets', of: parts[0] };
    }
    throw new Error(`cannot read ${token.text} in ${formula}`);
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const places = readPlaces(readFileSync(new URL('excel-places.txt', import.meta.url), 'utf8'));
  for (const file of process.argv.slice(2)) {
    let names = {}, asked = false, right = 0;
    const wrong = [];
    for (const line of readFileSync(file, 'utf8').split(/\r?\n/)) {
      const [form, formula] = line.split('\t');
      if (/^(cell|name) /.test(form)) {                                   // a new worksheet with names of its own
        if (asked) { names = {}; asked = false; }
        if (form.startsWith('name ')) names[form.slice(5)] = formula;
      }
      if (form !== 'array' && form !== 'ordinary') continue;
      asked = true;
      if (storedAs(formula, names, places) === form) right++; else wrong.push(`${form}\t${formula}`);
    }
    console.log(`${file}: ${right} as Excel, ${wrong.length} not${wrong.slice(0, 20).map((line) => `\n  ${line}`).join('')}`);
  }
}
