// Glide keeps completed rectangles in gesture order, with the rectangle being edited separate.
export function worksheetAreas(selection) {
  const current = selection.current;
  return current?.range ? [...(current.rangeStack ?? []), current.range] : [];
}

// Windows 5.4.17 (Range.DataAreas, SelectedAreas): a selection of several areas that begins with a single cell and also
// holds an area of more than one cell was made by adding to the cell where the cursor stood, with Command held from the
// first click. That cell is the cursor, not a column of one row, and the readers of the selection leave it out: the
// analyses, AI Assist's reads and cards, the worksheet's data for R and the headings for Graphical models. A single cell
// added later was chosen, and stays, as do selections of single cells only. Editing commands act on the whole selection.
//
// The grid library keeps rectangles in the order they were made, but whole columns and whole rows apart from them, so the
// order of a cell and a column heading is not in the selection itself. The cell that was the whole selection when areas
// began to be added is remembered here, per selection, for as long as it stays the first rectangle.
const leads = new WeakMap(), read = new WeakMap();
const singleCell = area => !!area && area.width === 1 && area.height === 1;

// Called for every selection the grid takes, with the one before it.
export function noteSelection(prior, next) {
  if (!next || leads.has(next)) return next;
  const areas = worksheetAreas(next), first = areas[0];
  if (!singleCell(first)) return next;
  const lead = prior && prior !== next ? leads.get(prior) : undefined;
  if (areas.length === 1 && !next.columns.length && !next.rows.length) leads.set(next, {x: first.x, y: first.y});
  else if (lead && lead.x === first.x && lead.y === first.y) leads.set(next, lead);
  return next;
}

// The selection as its readers take it: without the cell where the cursor stood, when areas were added to that cell.
export function dataSelection(selection) {
  const lead = selection && leads.get(selection);
  if (!lead) return selection;
  if (read.has(selection)) return read.get(selection);
  const current = selection.current, areas = worksheetAreas(selection);
  const wider = areas.slice(1).some(area => !singleCell(area)) || selection.columns.length > 0 || selection.rows.length > 0;
  let result = selection;
  if (wider) {
    const stack = current.rangeStack ?? [];
    result = {...selection, current: stack.length ? {...current, rangeStack: stack.slice(1)} : undefined};
  }
  read.set(selection, result);
  return result;
}

function mixesSelectionKinds(selection) {
  return Number(!!selection.current?.range) + Number(!!selection.columns.length) + Number(!!selection.rows.length) > 1;
}

export function hasMultipleWorksheetAreas(selection) {
  return !!selection.current?.rangeStack?.length || mixesSelectionKinds(selection);
}

export function requireOneWorksheetArea(selection, action) {
  if (hasMultipleWorksheetAreas(selection)) throw new Error(`Select one worksheet area to ${action}.`);
}

// The grid library leaves the selection as it is when a plain press lands on the cell that is already active, so a
// drag from there would keep every earlier area. This is the active range on its own, for a plain press on that cell
// to start again from, as a plain press on any other cell does. Null when there is no other area to drop.
export function activeAreaAlone(selection) {
  const current = selection.current;
  return current?.range && hasMultipleWorksheetAreas(selection) ? {...current, rangeStack: []} : null;
}

export function analysisWorksheetSelection(selection, revision) {
  const range = selection.current?.range;
  const stack = selection.current?.rangeStack;
  const columns = selection.columns.toArray();
  const rowCount = selection.rows.length;
  return {
    columns,
    range,
    ...(range && stack?.length ? {areas: worksheetAreas(selection)} : {}),
    ...(rowCount ? {rowCount} : {}),
    ...(mixesSelectionKinds(selection) || (!range && stack?.length) ? {selectionConflict: true} : {}),
    revision,
  };
}

// Runs of consecutive indexes in a sorted list, as [first, last] pairs.
export function indexRuns(list) {
  const runs = [];
  for (const value of list) {
    if (runs.length && runs.at(-1)[1] === value - 1) runs.at(-1)[1] = value;
    else runs.push([value, value]);
  }
  return runs;
}

// Every selected area of a compound selection, for a client that reads the areas as they are selected or names them:
// the rectangles in the order selected, then whole columns in runs, then whole rows. Whole rows can number a million,
// so their indexes are never listed: their count, and their ends where the grid gives them.
function selectedAreas(selection) {
  const areas = worksheetAreas(selection).map(({x, y, width, height}) => ({x, y, width, height}));
  for (const [first, last] of indexRuns(selection.columns.toArray())) areas.push({wholeColumns: true, x: first, width: last - first + 1});
  const rows = selection.rows;
  if (rows.length) {
    const first = rows.first?.(), last = rows.last?.();
    areas.push({wholeRows: true, count: rows.length, ...(Number.isInteger(first) && last - first + 1 === rows.length ? {y: first, height: rows.length} : {})});
  }
  return areas;
}

// Legacy selected-area clients can operate on one kind of selection at a time. `areas` is for the AI read (tutor-data.mjs).
export function singleWorksheetSelection(selection) {
  return hasMultipleWorksheetAreas(selection) ? {multipleAreas: true, areas: selectedAreas(selection)} : {
    columns: selection.columns.toArray(),
    rows: selection.rows.toArray(),
    range: selection.current?.range,
  };
}
