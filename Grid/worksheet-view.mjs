import {columnName, scanDelimited, CSV_FILE_LIMIT, utf8Length} from './store.mjs';
import {columnEnd} from './analysis-source.mjs';
import {hiddenAxes} from './analysis-visibility.mjs';

// Copy includes manually hidden rows. For a local filter the
// previous exclusions are still manual, even where adjacent gaps merged.
// An Excel filter without that provenance must keep every hidden row out.
export function filteredRowSpans(store) {
  if (!store.filterRowsBlocked && !store.autoFilter) return [];
  const gaps=(store.hiddenSpans ?? []).filter(s=>!s.columns);
  const previous=store.autoFilter?.previousSpans;
  if (store.filterRowsBlocked || !Array.isArray(previous)) return gaps;
  const manual=hiddenAxes({hiddenSpans:previous}).rows;
  const filtered=[];
  for (const gap of gaps) for (const [first,last] of manual.visible(gap.first,gap.last))
    filtered.push({first,last});
  return filtered;
}

// Glide has contiguous indices. All store, analysis and host addresses are physical,
// including the ends of a rectangle spanning a hidden or filtered interval.
// Use the same interval index as analysis. Its binary searches also work
// outside the displayed area, for instance for a paste that grows a sheet.
function axis(size, {at, rank, any}) {
  const count = rank(size);
  function displayRange(first, end) {
    const start = rank(Math.max(first, 0)), stop = rank(Math.min(end, size));
    return stop > start ? [start, stop] : undefined;
  }
  function physicalRange(start, stop) {
    const a = Math.max(start, 0), b = Math.min(stop, count);
    return b > a ? [at(a), at(b - 1) + 1] : undefined;
  }
  return {size, count, at, rank, displayRange, physicalRange, hasHidden:any};
}

// Glide 6 stores [start, end) runs in items, also used by ai-selection.mjs.
// Keep an entire row selection compact. Never call toArray() on a million rows.
function compactRuns(compact) {
  if (compact.items) return compact.items;
  if (!compact.length) return [];
  if (compact.last() - compact.first() + 1 === compact.length) return [[compact.first(), compact.last() + 1]];
  const runs = [];
  for (const i of compact) {
    if (runs.at(-1)?.[1] === i) runs.at(-1)[1]++;
    else runs.push([i, i + 1]);
  }
  return runs;
}

function mapCompact(compact, mapRange) {
  if (!compact.length) return compact;
  let result = compact.constructor.empty();
  for (const [start, stop] of compactRuns(compact)) {
    const run = mapRange(start, stop);
    if (run) result = result.add(run);
  }
  return result;
}

function mapSelection(s, mapX, mapY, mapCell) {
  const output = {columns: mapCompact(s.columns, mapX), rows: mapCompact(s.rows, mapY)};
  if (!s.current) return output;
  const rectangle = ({x, y, width, height}) => {
    const cols = mapX(x, x + width), rows = mapY(y, y + height);
    if (!cols || !rows) return undefined;
    return {x: cols[0], y: rows[0], width: cols[1] - cols[0], height: rows[1] - rows[0]};
  };
  const range = rectangle(s.current.range);
  if (range) {
    const [c, r] = mapCell(s.current.cell);
    output.current = {
      cell: [Math.min(range.x + range.width - 1, Math.max(c, range.x)), Math.min(range.y + range.height - 1, Math.max(r, range.y))],
      range, rangeStack: s.current.rangeStack.map(rectangle).filter(Boolean)
    };
  }
  return output;
}

export function worksheetView(store) {
  const axes = hiddenAxes(store);
  const columns = axis(store.columns.length, axes.columns), rows = axis(store.rows, axes.rows);
  const physical = ([c, r]) => [columns.at(c), rows.at(r)];
  const display = ([c, r]) => [columns.rank(c), rows.rank(r)];
  const hidden = columns.hasHidden || rows.hasHidden;
  // Implicit ranges end at the last visible data, not at a distant hidden
  // value. Explicit rectangles keep every selected visible blank. Compute
  // this on demand so the view remains useful after ordinary cell edits.
  // A formula whose first result is still on its way holds no value, and yet
  // belongs to the data: printing then refuses by name what it would leave out.
  function visibleBounds() {
    const awaited = store.localCalculation && store.formulasStale;
    const used = awaited ? store.columns.keys() : store.usedColumns();
    if (!hidden && !awaited) return {rows:store.usedRows(), columns:(used.at(-1) ?? -1)+1};
    let bottom = 0, right = 0;
    for (const col of used) {
      const end = columnEnd(store,col,axes);
      if (end > 0) { bottom = Math.max(bottom,end); right = col + 1; }
    }
    return {rows:bottom, columns:right};
  }
  const visibleUsedRows = () => hidden ? visibleBounds().rows : store.usedRows();
  return {
    columns, rows, hidden, physical, display, visibleBounds, visibleUsedRows,
    toWorksheet: s => hidden ? mapSelection(s, columns.physicalRange, rows.physicalRange, physical) : s,
    toGrid: s => hidden ? mapSelection(s, columns.displayRange, rows.displayRange, display) : s,
    // Destinations are consecutive physical cells, including hidden positions.
    pasteAt: (c, r, range) => ({col: i => c+i, row: i => r+i, range})
  };
}

// First calculate the visible area, only then expand its indices for a bounded
// copy, cut or clear. Hidden cells between disjoint row or column runs stay out.
export function visibleCells(view, selection, usedRows, action, limitMessage) {
  const range = selection.current?.range;
  function runs(compact, axis, start, length) {
    const intervals = compact.length ? compactRuns(compact) : [[start, start + length]];
    return intervals.map(([a, b]) => axis.displayRange(a, b)).filter(Boolean);
  }
  const xs = runs(selection.columns, view.columns, range?.x ?? 0, range?.width ?? view.columns.size);
  if (view.hidden && !range && !selection.rows.length) usedRows = view.visibleUsedRows();
  const ys = runs(selection.rows, view.rows, range?.y ?? 0, range?.height ?? Math.max(1, usedRows));
  if (!xs.length || !ys.length) throw new Error('Select visible cells to ' + action + '.');
  const length = runs => runs.reduce((sum, [a, b]) => sum + b - a, 0);
  if (length(xs) * length(ys) > 100000) throw new Error(limitMessage ?? (action[0].toUpperCase() + action.slice(1)) + ' at most 100,000 cells at a time.');
  const list = (runs, axis) => runs.flatMap(([a, b]) => Array.from({length:b-a}, (_, i) => axis.at(a+i)));
  return {cols: list(xs, view.columns), rows: list(ys, view.rows)};
}

// Whole columns must line up even when copied independently. Use the
// worksheet's physical extent, except for a tail held only in filtered rows.
// A formula can have an empty cached result and still belong to the copy.
function clipboardEnd(store, filtered) {
  let end=store.usedRows();
  if (end && filtered.rows.hidden(end-1)) {
    end=0;
    for (const c of store.usedColumns()) end=Math.max(end,columnEnd(store,c,filtered));
  }
  for (const col of store.cols) for (const r of col.formula.keys())
    if (r>=end && !filtered.rows.hidden(r)) end=r+1;
  return end;
}

// Match delimitedText's UTF-8 payload without building quoted copies of
// potentially large fields, or joining them into a single string.
function fieldBytes(text) {
  let bytes=utf8Length(text);
  if (/[\t\n\r"]/.test(text)) {
    bytes+=2;
    for (let i=text.indexOf('"');i!==-1;i=text.indexOf('"',i+1)) bytes++;
  }
  return bytes;
}

// Only Copy and Cut include manually hidden positions. Printing, clearing
// and all data reads still use the ordinary visibility index.
export function clipboardCells(store, selection, all=false) {
  const hidden=hiddenAxes(store);
  const filtered=hiddenAxes({hiddenSpans:filteredRowSpans(store)});
  // Select All is drawn to the last visible value. Recompute its bounds
  // here only, without changing the selection or expanding explicit blocks.
  const source=all ? {rows:[],columns:[]} : selection;
  const range=source.current?.range;
  if (range && (!hidden.rows.count(range.y,range.y+range.height-1) ||
                !hidden.columns.count(range.x,range.x+range.width-1)))
    throw new Error('Select visible cells to copy.');
  const end=range || source.rows.length ? 0 : clipboardEnd(store,filtered);
  const projection={columns:axis(store.columns.length,filtered.columns),rows:axis(store.rows,filtered.rows)};
  const {rows,cols}=visibleCells(projection,source,end,'copy',
    'Copy at most 100,000 cells at a time, including rows and columns hidden by hand. Select a smaller range.');

  const hiddenCols=new Set(cols.filter(c=>hidden.columns.hidden(c)));
  const populatedCols=new Set();
  let includesHiddenRows=false, hiddenRows=0;
  // One tab or newline between every two fields. A final empty one-column
  // row needs an extra newline so the recipient can distinguish it.
  let bytes=rows.length*cols.length-1;
  for (const r of rows) {
    const manual=hidden.rows.hidden(r);
    if (manual) includesHiddenRows=true;
    let populated=false;
    for (const c of cols) {
      const value=store.get(c,r);
      bytes+=fieldBytes(value);
      if (!value && cols.length===1 && r===rows.at(-1)) bytes++;
      if (bytes>CSV_FILE_LIMIT) throw new Error('The copied text would exceed 50 MiB. Select a smaller range.');
      if ((manual || hiddenCols.has(c)) && (value || store.formula(c,r))) {
        populated=true;
        if (hiddenCols.has(c)) populatedCols.add(c);
      }
    }
    if (manual && populated) hiddenRows++;
  }
  return {rows,cols,hiddenRows,hiddenColumns:populatedCols.size,includesHiddenRows,includesHiddenColumns:hiddenCols.size>0};
}

// Count the fields first. Repeat only a rectangle that tiles the exact
// selection. Keep a single paste streaming and bound all repeated copies
// before creating any edits. The warning and both paste paths share this plan.
export function pasteFootprint(x,y,text,range,visit) {
  let fields=0;
  const {cols,rows}=scanDelimited(text,'\t',(c,r)=>{ fields++; visit?.(c,r); });
  if (!cols || !rows || fields!==rows*cols || !range || range.x!==x || range.y!==y ||
      !Number.isSafeInteger(range.width) || !Number.isSafeInteger(range.height) ||
      range.width<cols || range.height<rows || (range.width===cols && range.height===rows) ||
      range.width%cols!==0 || range.height%rows!==0)
    return {cols,rows,repeats:1};
  const count=range.width*range.height;
  if (count>100000) throw new Error('Paste at most 100,000 repeated cells at a time.');
  const repeats=count/fields;
  if (utf8Length(text)*repeats>CSV_FILE_LIMIT) throw new Error('The repeated paste is too large. Select a smaller range.');
  return {cols:range.width,rows:range.height,repeats};
}

// Only prompt if an actual field will be pasted in a gap. In particular a
// quoted tab is one field and a short row does not cover later columns.
export function hiddenPasteAddress(view,x,y,text,range) {
  if (!view.hidden || typeof text!=='string') return undefined;
  let hits=false;
  const {cols,rows,repeats}=pasteFootprint(x,y,text,range,(c,r)=>{
    if (hits) return;
    const col=x+c, row=y+r;
    hits=view.columns.rank(col)===view.columns.rank(col+1) || view.rows.rank(row)===view.rows.rank(row+1);
  });
  if (repeats>1) hits=view.columns.rank(x+cols)-view.columns.rank(x)<cols || view.rows.rank(y+rows)-view.rows.rank(y)<rows;
  if (hits) {
    const first=columnName(x)+(y+1);
    return cols===1 && rows===1 ? first : first+':'+columnName(x+cols-1)+(y+rows);
  }
}
