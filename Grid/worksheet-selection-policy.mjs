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

// Legacy selected-area clients can operate on one kind of selection at a time.
export function singleWorksheetSelection(selection) {
  return hasMultipleWorksheetAreas(selection) ? {multipleAreas: true} : {
    columns: selection.columns.toArray(),
    rows: selection.rows.toArray(),
    range: selection.current?.range,
  };
}
