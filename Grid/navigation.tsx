import React from 'react';
import { CompactSelection, GridCellKind, isObjectEditorCallbackResult, textCellRenderer,
  type DataEditorRef, type GridSelection, type Item, type GridCell, type ProvideEditorCallback, type ProvideEditorComponent } from '@glideapps/glide-data-grid';
import { percentTyped } from './typed-entry.mjs';

type Movement = readonly [-1 | 0 | 1, -1 | 0 | 1];
const directions: Record<string, Movement> = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1], Enter: [0, 1] };
export function cellMovement(event: React.KeyboardEvent, includeEnter = true): Movement | undefined {
  if (event.nativeEvent.isComposing || event.shiftKey || event.altKey || event.ctrlKey || event.metaKey) return;
  if (!includeEnter && event.key === 'Enter') return;
  return directions[event.key];
}

// Keep the value field and in-cell editor consistent, without wrapping at an edge.
export function selectAdjacentCell(cell: Item, movement: Movement, columns: number, rows: number, select: (selection: GridSelection) => void, grid: DataEditorRef | null) {
  const [col, row] = cell;
  const nextCol = Math.max(0, Math.min(col + movement[0], columns - 1));
  const nextRow = Math.max(0, Math.min(row + movement[1], rows - 1));
  select({
    columns: CompactSelection.empty(),
    rows: CompactSelection.empty(),
    current: { cell: [nextCol, nextRow], range: { x: nextCol, y: nextRow, width: 1, height: 1 }, rangeStack: [] }
  });
  requestAnimationFrame(() => {
    grid?.scrollTo(nextCol, nextRow);
    grid?.focus();
  });
}

type TrackEdit = (finish?: () => void, pending?: boolean) => void;

function withArrowNavigation<T extends GridCell>(provide: ProvideEditorCallback<T>, track?: TrackEdit): ProvideEditorCallback<T> {
  return cell => {
    const supplied = provide(cell);
    if (!supplied) return;
    const options = isObjectEditorCallbackResult(supplied) ? supplied : { editor: supplied };
    const Editor = options.editor;
    const NavigationEditor: ProvideEditorComponent<T> = props => {
      const latest = React.useRef(props);
      latest.current = props;
      const draft = React.useRef<T>();
      const finish = React.useCallback(() => {
        const value = draft.current;
        // Even a pristine editor is positioned in window coordinates. Closing
        // with undefined removes it without writing or changing the cell type.
        draft.current = undefined;
        track?.();
        latest.current.onFinishedEditing(value, [0, 0]);
      }, []);
      React.useLayoutEffect(() => {
        if (!track) return;
        if (props.initialValue !== undefined) draft.current = props.value;
        track(finish, !!draft.current);
        return () => track();
      }, []);
      const cell = props.value as {data?: unknown; numberFormat?: string};
      const percent = (props.initialValue !== undefined || draft.current) && percentTyped(String(cell.data ?? ''), cell.numberFormat);
      return <div className={percent ? 'percent-entry' : undefined} onKeyDownCapture={event => {
        const movement = cellMovement(event, false);
        if (!movement) return;
        event.preventDefault();
        event.stopPropagation();
        props.onFinishedEditing(props.value, movement);
      }}><Editor {...props} onChange={value => {
        if (track) { draft.current = value; track(finish, true); }
        props.onChange(value);
      }}/></div>;
    };
    return { ...options, editor: NavigationEditor };
  };
}

// Retain Glide's parsing, formatting, validation, Tab and Escape behaviour.
export function makeArrowKeyEditor(track?: TrackEdit): ProvideEditorCallback<GridCell> {
  const textEditor = withArrowNavigation(textCellRenderer.provideEditor!, track);
  return cell => cell.kind === GridCellKind.Text ? textEditor(cell) : undefined;
}
export const arrowKeyEditor = makeArrowKeyEditor();
