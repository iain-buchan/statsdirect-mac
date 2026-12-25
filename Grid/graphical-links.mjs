// The links of a diagram to worksheet columns, as data. StatsDirect for Windows has the same rules (editor.js: relocate, giveUp
// and linkBook), so that a diagram file holds the same links on both.
const nfc = s => s.normalize('NFC');
// Native dictionaries can return keys in any order.
export const linkKey = ({link: l}) => l && JSON.stringify([l.workbook, l.sheet, l.row, l.column, l.heading]);
export const linkPlace = l => JSON.stringify([nfc(l.workbook), nfc(l.sheet), l.row, l.column]);

// Two links of a diagram never have the same place: Windows refuses a file in which they do. When a column is deleted, the next one
// moves into its place, and this is put before the workbook's name in the link of the deleted one. It is never shown.
export const MISSING = 'Missing column · ';
export const gaveUp = n => !!n.link && n.link.workbook.startsWith(MISSING);
export function linkBook(n) {
  if (!gaveUp(n)) return n.link.workbook;
  const rest = n.link.workbook.slice(MISSING.length), own = n.id + ' · ';
  return rest.startsWith(own) ? rest.slice(own.length) : rest;
}
// Another linked column is now where this link's column was. The link keeps what it says, under a name that no workbook has.
function giveUp(n, places) {
  const book = linkBook(n);
  for (const mark of [MISSING, MISSING + n.id + ' · ']) {
    n.link = {...n.link, workbook: mark + book};
    if (!places.has(linkPlace(n.link))) return;
  }
}

// Takes links to where their columns are now: `moves` holds the new link by the key of the old one. The nodes are changed.
export function relocate(nodes, moves = new Map()) {
  const places = new Set(), stay = [];
  for (const n of nodes) {
    if (!n.link) continue;
    const to = moves.get(linkKey(n));
    if (to) { n.link = {...to}; places.add(linkPlace(to)); } else stay.push(n);
  }
  for (const n of stay) {
    if (places.has(linkPlace(n.link))) giveUp(n, places);
    places.add(linkPlace(n.link));
  }
}

// A name that differs only in capitals, or in how an accented letter is stored, is the same name, and the link keeps its spelling.
const spelt = (name, now) => nfc(name).toUpperCase() === nfc(now).toUpperCase() ? name : now;
// The app's answers about the links of these nodes, one for each in the same order: `places` has them by the key that the link has
// from now on, `moves` the links that are somewhere else, and `moved` how many of those have another worksheet or column. A column
// belongs to one link: a link that gave its place up does not get it back while another link has it.
export function answered(nodes, answers, before = new Map()) {
  const places = new Map(), moves = new Map(), taken = new Set();
  const targets = nodes.map((n, i) => {
    const {state, workbook, sheet, column} = answers[i];
    return state === 'same' ? {...n.link, workbook: spelt(linkBook(n), workbook), sheet: spelt(n.link.sheet, sheet), column} : null;
  });
  nodes.forEach((n, i) => { if (targets[i] && linkPlace(targets[i]) === linkPlace(n.link)) taken.add(linkPlace(n.link)); });
  let moved = 0;
  nodes.forEach((n, i) => {
    const old = linkKey(n), to = targets[i];
    if (!to) places.set(old, answers[i].state === 'unknown' && before.has(old) ? before.get(old) : answers[i]);
    else if (linkPlace(to) === linkPlace(n.link)) places.set(old, answers[i]);
    else if (taken.has(linkPlace(to))) places.set(old, {state: 'changed'});
    else {
      taken.add(linkPlace(to)); moves.set(old, to); places.set(linkKey({link: to}), answers[i]);
      if (to.sheet !== n.link.sheet || to.column !== n.link.column) moved++;
    }
  });
  return {places, moves, moved};
}
