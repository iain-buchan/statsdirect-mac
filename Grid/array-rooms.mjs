// The empty cells that an array formula may yet fill. An analysis takes an empty cell for a missing value, and these are none: the
// formula has no room for its results, or no result to rely on, or has not been worked out since the last change (review of 1.4.0,
// finding 10). A room is a range of the worksheet, {firstColumn, lastColumn, firstRow, lastRow}, with `column`, that of the formula,
// which stands in the first row or in the nearest row above a cell that holds one, and `known`: the array wants this very range.
import {firstIndex} from './analysis-visibility.mjs';

const ROWS = 1048576, COLS = 16384, NONE = [];

// The rooms of a worksheet as it stands: those that the formula session named with its results (engine-calculation.mjs), and, while
// results are awaited or Excel is to work them out, all that its dynamic arrays could reach.
export function arrayRooms(store) {
  if (!store.formulasStale) return store.localCalculation ? store.calculationRooms ?? NONE : NONE;
  const {version, formulaRegions: formulas, calculationAreas: areas} = store, count = formulas.length, last = store.reach;
  if (last?.version === version && last.formulas === formulas && last.count === count && last.areas === areas) return last.rooms;
  store.reach = {version, formulas, count, areas, rooms: formulas.some(a => a.arrayKind === 'dynamic') ? reachable(store) : NONE};
  return store.reach.rooms;
}

// The rows of column c in these rooms, as spans sorted by row that neither overlap nor touch. known: those of known size alone.
const indexes = new WeakMap();
export function roomSpans(rooms, c, known = false) {
  let index = indexes.get(rooms);
  if (!index) indexes.set(rooms, index = [new Map(), new Map()]);
  const columns = index[Number(known)];
  if (!columns.has(c)) columns.set(c, joined(rooms.filter(a => a.firstColumn <= c && c <= a.lastColumn && (a.known || !known))));
  return columns.get(c);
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
