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
type StartFormula = (text:string, caret:number) => boolean;

function withArrowNavigation<T extends GridCell>(provide: ProvideEditorCallback<T>, track?: TrackEdit, startFormula?:StartFormula): ProvideEditorCallback<T> {
  return cell => {
    const supplied = provide(cell);
    if (!supplied) return;
    const options = isObjectEditorCallbackResult(supplied) ? supplied : { editor: supplied };
    const Editor = options.editor;
    const NavigationEditor: ProvideEditorComponent<T> = props => {
      const latest = React.useRef(props);
      latest.current = props;
      const draft = React.useRef<T>();
      const composing = React.useRef(false);
      const transferFormula = (value:T, opening = false) => {
        const text = 'data' in value && value.data;
        if (!startFormula || typeof text !== 'string') return false;
        const active = document.activeElement as HTMLTextAreaElement | null;
        // The editor that a typed character opens has not put its caret behind that character yet.
        const caret = !opening && active?.value === text ? active.selectionStart : text.length;
        if (!startFormula(text,caret)) return false;
        // Glide commits on outside clicks, before the grid can insert a
        // reference. Pass this edit to the formula bar without writing it.
        draft.current = undefined;
        track?.();
        latest.current.onFinishedEditing(undefined,[0,0]);
        return true;
      };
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
        if (draft.current) transferFormula(draft.current, true);
        return () => track();
      }, []);
      const cell = props.value as {data?: unknown; numberFormat?: string};
      const percent = (props.initialValue !== undefined || draft.current) && percentTyped(String(cell.data ?? ''), cell.numberFormat);
      return <div className={percent ? 'percent-entry' : undefined} onCompositionStart={() => { composing.current = true; }}
        onCompositionEnd={() => {
          composing.current = false;
          setTimeout(() => { if (draft.current && !composing.current) transferFormula(draft.current); });
        }} onKeyDownCapture={event => {
        if(/^'?=/.test(String(cell.data??'')) && event.key.startsWith('Arrow'))return;
        const movement = cellMovement(event, false);
        if (!movement) return;
        event.preventDefault();
        event.stopPropagation();
        props.onFinishedEditing(props.value, movement);
      }}><Editor {...props} onChange={value => {
        // An accent and its letter are typed one after the other: moving the caret in between would leave them apart.
        if (!composing.current && transferFormula(value)) return;
        if (track) { draft.current = value; track(finish, true); }
        props.onChange(value);
      }}/></div>;
    };
    return { ...options, editor: NavigationEditor };
  };
}

// A page with cells that take text asks the app for an accent again, once its cell is open for it: see firstKey in build.mjs.
declare global { var statsDirectAccent: (() => undefined) | undefined; }
// A key that ends an accent without a letter, such as Return after Option-E, has both characters as its name in WebKit ("´\r"). It gets
// its own name here, before any other handler hears of it. A cell would otherwise take the Return as a new line.
const endings: Record<string, string> = { '\r': 'Enter', '\t': 'Tab', '\u001b': 'Escape',
  '\uf700': 'ArrowUp', '\uf701': 'ArrowDown', '\uf702': 'ArrowLeft', '\uf703': 'ArrowRight' };
window.addEventListener('keydown', event => {
  const key = event.key.length === 2 ? endings[event.key[1]] : undefined;
  if (key) Object.defineProperty(event, 'key', { value: key });
}, true);

// Retain Glide's parsing, formatting, validation, Tab and Escape behaviour.
export function makeArrowKeyEditor(track?: TrackEdit, startFormula?:StartFormula): ProvideEditorCallback<GridCell> {
  const textEditor = withArrowNavigation(textCellRenderer.provideEditor!, track, startFormula);
  return cell => cell.kind === GridCellKind.Text ? textEditor(cell) : undefined;
}
export const arrowKeyEditor = makeArrowKeyEditor();
