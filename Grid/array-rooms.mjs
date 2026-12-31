// The empty cells that an array formula may yet fill. An analysis takes an empty cell for a missing value, and these are none: the
// formula has no room for its results, or no result to rely on, or has not been worked out since the last change (review of 1.4.0,
// finding 10). A room is a range of the worksheet, {firstColumn, lastColumn, firstRow, lastRow}, with `column`, that of the formula,
// which stands in the first row or in the nearest row above a cell that holds one, or -1, and `known`: the array wants this very range.
import {firstIndex} from './analysis-visibility.mjs';

const ROWS = 1048576, COLS = 16384, NONE = [];

// The rooms of a worksheet as it stands: those that the formula session named with its results (engine-calculation.mjs). Without results
// that stand they are looked for here: where StatsDirect calculates, beyond(); where Excel is to work them out, reachable().
// Which of these ranges have a cell in common with another one of them.
export function meeting(ranges) {
  const columns = new Map(), met = new Set();
  for (const a of ranges) for (let c = a.firstColumn; c <= a.lastColumn; c++) columns.has(c) ? columns.get(c).push(a) : columns.set(c, [a]);
  for (const list of columns.values()) {
    let far = null;
    for (const a of list.sort((a, b) => a.firstRow - b.firstRow)) {
      if (far && a.firstRow <= far.lastRow) met.add(a).add(far);
      if (!far || a.lastRow > far.lastRow) far = a;
    }
  }
  return met;
}
export function arrayRooms(store) {
  const {localCalculation: local} = store;
  if (!store.formulasStale) return local ? store.calculationRooms ?? NONE : NONE;
  const {version, formulaRegions: formulas, calculationAreas: areas} = store, count = formulas.length, last = store.reach;
  if (last?.version === version && last.formulas === formulas && last.count === count && last.areas === areas && last.local === local) return last.rooms;
  const dynamic = formulas.filter(a => a.arrayKind === 'dynamic');
  store.reach = {version, formulas, count, areas, local, rooms: !dynamic.length ? NONE : local ? beyond(dynamic) : reachable(store)};
  return store.reach.rooms;
}

// The rooms of column c, by their first rows. Columns between which no room begins or ends share them.
const indexes = new WeakMap();
function ofColumn(rooms, c) {
  let index = indexes.get(rooms);
  if (!index) indexes.set(rooms, index = {cuts: [...new Set(rooms.flatMap(a => [a.firstColumn, a.lastColumn + 1]))].sort((a, b) => a - b), pieces: new Map()});
  const {cuts, pieces} = index, piece = firstIndex(cuts.length, i => cuts[i] > c);
  if (!pieces.has(piece)) {
    const here = rooms.filter(a => a.firstColumn <= c && c <= a.lastColumn).sort((a, b) => a.firstRow - b.firstRow);
    pieces.set(piece, {here, all: joined(here), known: joined(here.filter(a => a.known))});
  }
  return pieces.get(piece);
}
// The rows of column c in these rooms, as spans sorted by row that neither overlap nor touch. known: those of known size alone.
export const roomSpans = (rooms, c, known = false) => ofColumn(rooms, c)[known ? 'known' : 'all'];
// The room of a cell: of several, the one that begins nearest above it.
export function roomAt(rooms, c, r) {
  const {here} = ofColumn(rooms, c);
  for (let i = firstIndex(here.length, k => here[k].firstRow > r); i-- > 0;) if (here[i].lastRow >= r) return here[i];
}
// The columns of the worksheet, and beyond the last of them those that array formulas may still bring: with results that are on their way or
// have been stopped, and, `known`, in cells that they want and have no room for. Nothing stands there, so of each room the first and the last
// such column in view do. Every reader of whole rows or of the worksheet asks about these: the formula itself may be out of sight.
export function everyColumn(store, axes, known = false) {
  const width = store.columns.length, beyond = new Set();
  for (const a of arrayRooms(store)) if (a.lastColumn >= width && (a.known || !known)) {
    const first = axes.columns.next(Math.max(a.firstColumn, width)), last = axes.columns.previous(a.lastColumn);
    if (first <= last) beyond.add(first).add(last);
  }
  return [...store.columns.keys(), ...[...beyond].sort((a, b) => a - b)];
}
function joined(ranges) {
  const spans = [];
  for (const {firstRow, lastRow} of ranges.sort((a, b) => a.firstRow - b.firstRow)) {
    const last = spans.at(-1);
    if (last && firstRow <= last.lastRow + 1) last.lastRow = Math.max(last.lastRow, lastRow);
    else spans.push({firstRow, lastRow});
  }
  return spans;
}

// Every cell to the right of a dynamic array formula and below it. While its next result is awaited, and once the calculation has
// stopped, nothing says how large the array will be; and one that finds no room wants cells beyond those that stand in its way. The
// formulas are where they stand now, moved with their rows, columns and cells.
function beyond(dynamic) {
  const rooms = [];
  let top = ROWS;
  for (const {firstColumn, firstRow} of dynamic.sort((a, b) => a.firstColumn - b.firstColumn || a.firstRow - b.firstRow))
    if (firstRow < top) rooms.push({firstColumn, lastColumn: COLS - 1, firstRow: top = firstRow, lastRow: ROWS - 1, column: firstColumn, known: false});
  return rooms;
}

// All that the dynamic arrays could fill: to the right as far as the formula's row is empty, and in each of those columns down to the
// next cell in use, never further than in the column before, as the engine measures it (Doubts.cs). What arrays fill now is in
// nobody's way, for each of them may change.
function reachable(store) {
  const dynamic = (store.calculationRegions ?? store.formulaRegions).filter(a => a.arrayKind === 'dynamic'), columns = new Map(), rooms = [];
  const column = c => {
    if (!columns.has(c)) {
      const {chunks, formula} = store.cols[c];
      columns.set(c, {
        chunks: [...chunks].sort((a, b) => a[0] - b[0]), formulas: Int32Array.from(formula.keys()).sort(),
        filled: joined(dynamic.filter(a => a.firstColumn <= c && c <= a.lastColumn).map(a => ({firstRow: a.firstRow + (a.firstColumn === c ? 1 : 0), lastRow: a.lastRow}))
          .filter(a => a.firstRow <= a.lastRow)),
      });
    }
    return columns.get(c);
  };
  // The first row from one to another that holds a value or a formula, or -1.
  const held = ({chunks, formulas}, from, to) => {
    const next = formulas[firstIndex(formulas.length, i => formulas[i] >= from)];
    if (next <= to) to = next;
    for (let i = firstIndex(chunks.length, k => (chunks[k][0] + 1) * chunks[k][1].kind.length > from); i < chunks.length; i++) {
      const [index, {kind}] = chunks[i], base = index * kind.length;
      for (let r = Math.max(from, base), end = Math.min(to, base + kind.length - 1); r <= end; r++) if (kind[r - base]) return r;
      if (base + kind.length > to) break;
    }
    return next <= to ? next : -1;
  };
  const inUse = (c, from, to) => {
    const col = column(c);
    while (from <= to) {
      const row = held(col, from, to), i = row < 0 ? -1 : firstIndex(col.filled.length, k => col.filled[k].lastRow >= row);
      if (row < 0 || !(col.filled[i]?.firstRow <= row)) return row;
      from = col.filled[i].lastRow + 1;
    }
    return -1;
  };
  for (const {arrayKind, firstColumn, firstRow} of store.formulaRegions) {
    if (arrayKind !== 'dynamic') continue;
    let limit = ROWS - 1, room;
    for (let c = firstColumn; c < store.cols.length; c++) {
      if (c > firstColumn && inUse(c, firstRow, firstRow) >= 0) break;
      const next = inUse(c, firstRow + 1, limit);
      if (next >= 0) limit = next - 1;
      if (room?.lastRow === limit) room.lastColumn = c;
      else rooms.push(room = {firstColumn: c, lastColumn: c, firstRow, lastRow: limit, column: firstColumn, known: false});
      if (c === store.cols.length - 1) room.lastColumn = COLS - 1;
    }
  }
  return rooms;
}
