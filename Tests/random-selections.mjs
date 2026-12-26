// The worksheet's side of test_random_selections.py. Each line of standard input is a request in JSON and gets one line in answer:
//   {"build": seed}            a new worksheet of random values, with what every cell was given as a number
//   {"prompt", "given", "rows"} the form's answer to the engine's request for data, from the selection `given` and, if the user typed them, the rows
// The answer takes the way of the analysis form: the metadata of the selection, the rows that the form proposes, the request, the read of the
// cells and the answer. The numbers for comparison are worked out here, without the code of the app.
import readline from 'node:readline';
import {analysisMetadata, columnValues, readRevision} from '../Grid/analysis-source.mjs';
import {worksheetInput, worksheetInputFrom, worksheetRows} from '../Grid/operation-data.mjs';
import {WorkbookStore} from '../Grid/workbook.mjs';
import {pasteBlock} from '../Grid/worksheet-clipboard.mjs';

globalThis.statsDirectRegion = {order: 'dmy', separator: '/', decimalComma: false, currency: '£'};

let state = 1;
const random = () => {   // mulberry32: the same worksheets on every computer
  state = state + 0x6D2B79F5 | 0;
  let t = Math.imul(state ^ state >>> 15, 1 | state);
  t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t;
  return ((t ^ t >>> 14) >>> 0) / 4294967296;
};
const whole = (from, to) => from + Math.floor(random() * (to - from + 1));
const pick = list => list[whole(0, list.length - 1)];
const pad = number => String(number).padStart(2, '0');
const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const day = (y, m, d) => (Date.UTC(y, m - 1, d) - Date.UTC(1899, 11, 30)) / 864e5;   // Excel's day number

// One value of each kind: [its number, its text and kind in a file, the entry that a user types or pastes for it].
const VALUES = {
  number() {
    const n = Number(((random() - .3) * 1000).toFixed(whole(0, 3)));
    return [n, String(n), 'number', n < 0 && random() < .5 ? `(${-n})` : String(n)];
  },
  thousands() {
    const n = whole(1000, 9999999);
    return [n, String(n), 'number', n.toLocaleString('en-GB')];
  },
  percent() {
    const n = whole(1, 150);
    return [n / 100, String(n / 100), 'number', n + '%'];
  },
  money() {
    const n = whole(1, 9000) / 100;
    return [n, String(n), 'number', '£' + n.toFixed(2)];
  },
  date() {
    const y = whole(1930, 2029), m = whole(1, 12), d = whole(1, 28), iso = `${y}-${pad(m)}-${pad(d)}`, yy = pad(y % 100);
    return [day(y, m, d), `${iso} 00:00:00`, 'datetime', pick([`${d}/${m}/${y}`, `${pad(d)}/${pad(m)}/${yy}`, `${d} ${MONTHS[m - 1]} ${y}`, iso, `${d}-${MONTHS[m - 1]}-${yy}`])];
  },
  moment() {
    const y = whole(1930, 2029), m = whole(1, 12), d = whole(1, 28), h = whole(0, 23), min = whole(0, 59);
    return [day(y, m, d) + (h * 60 + min) / 1440, `${y}-${pad(m)}-${pad(d)} ${pad(h)}:${pad(min)}:00`, 'datetime', `${d}/${m}/${y} ${h}:${pad(min)}`];
  },
  duration() {
    const h = whole(0, 40), min = whole(0, 59), s = whole(0, 59), days = h > 23 ? Math.floor(h / 24) + '.' : '';
    return [(h * 3600 + min * 60 + s) / 86400, `${days}${pad(h % 24)}:${pad(min)}:${pad(s)}`, 'timespan', `${h}:${pad(min)}:${pad(s)}`];
  }
};

let workbook;
function build(seed) {
  state = seed;
  const rows = whole(8, 32), heading = random() < .8, top = heading ? 1 : 0, cells = [], edits = [], hidden = [], spans = [];
  const truth = Array.from({length: 4}, () => Array(rows + 4).fill(null));
  if (random() < .45) for (let n = whole(1, 3); n--;) {
    const first = whole(top, rows - 1), last = Math.min(rows - 1, first + whole(0, 2));
    if (hidden.some(row => row >= first - 1 && row <= last + 1)) continue;   // spans that touch are one span
    spans.push({columns: false, first, last});
    for (let row = first; row <= last; row++) hidden.push(row);
  }
  spans.sort((a, b) => a.first - b.first);
  for (let col = 0; col < 4; col++) {
    if (heading) cells.push({col, row: 0, text: `V${col + 1}`, kind: 'text'});
    const value = VALUES[pick(Object.keys(VALUES))], way = pick(['loaded', 'typed', 'pasted', 'mixed']), last = whole(Math.floor(rows / 2), rows - 1), block = [];
    for (let row = top; row <= last; row++) {
      const blank = random() < .12, [number, text, kind, entry] = value();
      block.push(blank ? '' : entry);
      if (blank) continue;
      truth[col][row] = number;
      if (way === 'loaded' || way === 'mixed' && random() < .5) cells.push({col, row, text, kind});
      else if (way !== 'pasted') edits.push(store => store.type([[col, row, entry]]));
    }
    if (way === 'pasted') edits.push(store => pasteBlock(store, col, top, block.join('\n')));
  }
  workbook = new WorkbookStore();
  workbook.load({name: 'Random.xlsx', sheets: [{name: 'Data', columns: 5, rows: rows + 4, headerRow: heading, cells}]});
  const store = workbook.sheets[0].store;
  for (const edit of edits) edit(store);
  store.hiddenSpans = spans;
  workbook.changed();
  return {heading, hidden, truth};
}

function answer({prompt, given, rows}) {
  const selection = {columns: given.range ? [] : given.columns, range: given.range ?? null, revision: readRevision(workbook, workbook.sheets[0])};
  const source = analysisMetadata(workbook, 0, selection), columns = source.selection;
  const shown = rows ?? worksheetRows(source, columns, prompt.length, prompt.matchedRows);
  if (shown.none) return {refused: 'no rows'};
  const pending = worksheetInput(source, columns, shown.first, shown.last);
  const value = worksheetInputFrom(pending, columnValues(workbook, 0, pending.request));
  delete value.worksheetWriteTarget;   // for the page alone
  return {value, columns, first: shown.first, last: shown.last};
}

for await (const line of readline.createInterface({input: process.stdin})) {
  const request = JSON.parse(line);
  let reply;
  try { reply = request.build ? build(request.build) : answer(request); }
  catch (error) { reply = {refused: error.message}; }
  console.log(JSON.stringify(reply));
}
