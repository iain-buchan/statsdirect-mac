import {
  AllCellRenderers, markerCellRenderer, type MarkerCell, type DataEditorCoreProps
} from '@glideapps/glide-data-grid';

// The built-in “both” marker preserves hover, Shift/Command-click and row checkboxes.
// Give its renderer the real one-based row for drawing and accessibility alike.
export function worksheetRenderers(rows: {at: (i: number) => number; hasHidden: boolean}): DataEditorCoreProps['renderers'] {
  if (!rows.hasHidden) return AllCellRenderers;
  const physicalRow = (cell: MarkerCell) => ({...cell, row: rows.at(cell.row - 1) + 1});
  const marker: typeof markerCellRenderer = {
    ...markerCellRenderer,
    getAccessibilityString: cell => markerCellRenderer.getAccessibilityString(physicalRow(cell)),
    draw: (args, cell) => {
      const mapped = physicalRow(cell);
      markerCellRenderer.draw({...args, cell: mapped}, mapped);
    },
  };
  return AllCellRenderers.map(renderer => renderer.kind === marker.kind ? marker : renderer) as DataEditorCoreProps['renderers'];
}
