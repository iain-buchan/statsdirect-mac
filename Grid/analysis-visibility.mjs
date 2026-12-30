// Store intervals and screen positions are physical and zero based. A form or record uses
// one-based worksheet rows, even when there are gaps. Do not expand a selection to its
// individual rows until a calculation needs the values.
// The smallest index i below n for which after(i) holds, or n: a binary search over a condition that, once it holds, holds
// for every later index.
export function firstIndex(n, after) {
  let low = 0, high = n;
  while (low < high) {
    const middle = (low + high) >>> 1;
    if (after(middle)) high = middle; else low = middle + 1;
  }
  return low;
}

function hiddenAxis(spans) {
  const ranges = [];
  for (const {first,last} of spans.sort((a,b)=>a.first-b.first)) {
    const previous = ranges.at(-1);
    if (previous && first <= previous.last + 1) previous.last = Math.max(previous.last,last);
    else ranges.push({first,last});
  }
  const lower = i => firstIndex(ranges.length, k => ranges[k].last >= i);
  function containing(i) {
    const span = ranges[lower(i)];
    return span && span.first <= i ? span : null;
  }
  function intersects(first,last) {
    const span = ranges[lower(first)];
    return first <= last && !!span && span.first <= last;
  }
  function* visible(first,last) {
    let start = first;
    for (let i = lower(start); i < ranges.length && ranges[i].first <= last; i++) {
      if (ranges[i].first > start) yield [start,ranges[i].first-1];
      start = ranges[i].last+1;
    }
    if (start <= last) yield [start,last];
  }
  // The hidden runs between two positions, cut to them.
  function gaps(first,last) {
    const found = [];
    for (let i = lower(first); i < ranges.length && ranges[i].first <= last; i++) found.push([Math.max(first,ranges[i].first),Math.min(last,ranges[i].last)]);
    return found;
  }
  let skipped=0;
  for (const gap of ranges) {
    gap.offset=gap.first-skipped;
    skipped+=gap.last-gap.first+1;
    gap.skipped=skipped;
  }
  // rank counts visible positions strictly before i. at maps a display index back
  // to its place in the sheet. Both also work beyond the current grid dimensions.
  function rank(i) {
    if (!ranges.length) return i;
    const gap=ranges[firstIndex(ranges.length,k=>ranges[k].first>i)-1];
    return gap ? Math.max(gap.offset,i-gap.skipped) : i;
  }
  function at(j) {
    if (!ranges.length) return j;
    const gap=ranges[firstIndex(ranges.length,k=>ranges[k].offset>j)-1];
    return j+(gap?.skipped??0);
  }
  function count(first,last) { return Math.max(0,rank(last+1)-rank(first)); }
  function end(first,n) { return n>0 ? at(rank(first)+n-1) : first-1; }
  function next(i) { const span=containing(i); return span ? span.last+1 : i; }
  function previous(i) { const span=containing(i); return span ? span.first-1 : i; }
  return {any:!!ranges.length, hidden:i=>!!containing(i), intersects, next, previous, visible, gaps, count, end, rank, at};
}
const clear = hiddenAxis([]);
export function hiddenAxes(source) {
  const spans = source?.hiddenSpans;
  if (!spans?.length) return {rows:clear, columns:clear};
  return {rows:hiddenAxis(spans.filter(s=>!s.columns)), columns:hiddenAxis(spans.filter(s=>s.columns))};
}

// A compact column only needs an explicit row map when a hidden row intersects this span.
export function physicalRows(rows, first, last) {
  if (!rows.intersects(first-1,last-1)) return undefined;
  const visible = [];
  for (const [a,b] of rows.visible(first-1,last-1)) for(let r=a; r<=b; r++) visible.push(r+1);
  return visible;
}

// Require the same rows, including their order. A new filter can preserve
// the count while changing which observations were included.
export function matchesVisibleRows(rows,first,last,map) {
  if (map===undefined) return !rows.intersects(first-1,last-1);
  if (!Array.isArray(map) || !map.length || map.length!==rows.count(first-1,last-1)) return false;
  let i=0;
  for (const [a,b] of rows.visible(first-1,last-1))
    for (let r=a; r<=b; r++) if (map[i++]!==r+1) return false;
  return true;
}

// A formula cell with a missing or stale cached value still sets the end of the data.
// Ignore its hidden rows without iterating the intervening blank cells of a sparse sheet.
// An empty cell that an array formula may still fill (GridStore.doubtfulRow) is one of them down to row `data`, that of the last
// value read, and wherever the array wants this very cell. Where the data reach is not for a formula of unknown size to say.
export function unavailableRow(store,c,rows,first,last,backwards=false,data=last) {
  let found=-1;
  const earlier = r => found < 0 || (backwards ? r>found : r<found);
  for (const r of store.cols[c]?.formula.keys() ?? [])
    if (r>=first && r<=last && earlier(r) && !rows.hidden(r) && store.formulaUnavailable(c,r)) found=r;
  for (const span of store.filledSpans(c)) {
    if (span.firstRow > last) break;
    if (span.lastRow < first) continue;
    for (const [a,b] of rows.visible(Math.max(first,span.firstRow),Math.min(last,span.lastRow))) {
      if (!earlier(backwards?b:a)) continue;
      const r=store.unavailableResultRow(c,a,b,backwards);
      if (r>=0 && earlier(r)) found=r;
    }
  }
  for (const [from,to,known] of [[first,Math.min(data,last),false],[Math.max(first,data+1),last,true]]) {
    if (store.doubtfulRow(c,from,to,backwards,known)<0) continue;
    for (const [a,b] of rows.visible(from,to)) {
      const r=store.doubtfulRow(c,a,b,backwards,known);
      if (r>=0 && earlier(r)) found=r;
    }
  }
  return found;
}

// The first row in view, from one row to another, whose empty cell in column c an array formula may still fill (GridStore.doubtfulRow), or -1.
export function doubtInView(store, c, rows, first, last) {
  if (store.doubtfulRow(c, first, last) >= 0) for (const [a, b] of rows.visible(first, last)) {
    const r = store.doubtfulRow(c, a, b);
    if (r >= 0) return r;
  }
  return -1;
}
// Whether one of them is in view whose results are on their way or have been stopped (GridStore.arraysAwaited).
export const awaitedInView = (store, columns, rows, first, last) =>
  store.arraysAwaited(columns, first, last) && columns.some(c => doubtInView(store, c, rows, first, last) >= 0);

// "2–31", or "2–31, without 1 hidden row": the one-based worksheet rows that an analysis reads.
export function rowRangeText(source, first, last) {
  const hidden = last-first+1 - hiddenAxes(source).rows.count(first-1,last-1);
  return first+'–'+last+(hidden>0 ? ', without '+hidden.toLocaleString()+' hidden '+(hidden===1 ? 'row' : 'rows') : '');
}
