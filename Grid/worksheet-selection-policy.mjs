// Glide keeps completed rectangles in gesture order, with the rectangle being edited separate.
export function worksheetAreas(selection) {
  const current = selection.current;
  return current?.range ? [...(current.rangeStack ?? []), current.range] : [];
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
