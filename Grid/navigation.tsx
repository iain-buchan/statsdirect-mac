import React from 'react';
import { flushSync } from 'react-dom';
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

// Return, Tab and Escape in an open cell: where the selection goes, and whether the entry is kept. Shift-Return begins a new line in the
// cell, and a key that belongs to an accent or to a word being composed ends nothing.
function leaving(event: React.KeyboardEvent): {movement: Movement, keep: boolean} | undefined {
  if (event.nativeEvent.isComposing || event.keyCode === 229) return;
  if (event.key === 'Enter' && !event.shiftKey) return {movement: [0, 1], keep: true};
  if (event.key === 'Tab') return {movement: [event.shiftKey ? -1 : 1, 0], keep: true};
  if (event.key === 'Escape') return {movement: [0, 0], keep: false};
}

// Keep the value field and in-cell editor consistent, without wrapping at an edge.
export function selectAdjacentCell(cell: Item, movement: Movement, columns: number, rows: number, select: (selection: GridSelection) => void, grid: DataEditorRef | null) {
  const [col, row] = cell;
  const nextCol = Math.max(0, Math.min(col + movement[0], columns - 1));
  const nextRow = Math.max(0, Math.min(row + movement[1], rows - 1));
  // The next key belongs to the next cell, however soon it comes: by the next frame another cell or the formula bar may be open. The move
  // is drawn before the grid has the focus, for a grid without a selection then selects its first cell.
  flushSync(() => select({
    columns: CompactSelection.empty(),
    rows: CompactSelection.empty(),
    current: { cell: [nextCol, nextRow], range: { x: nextCol, y: nextRow, width: 1, height: 1 }, rangeStack: [] }
  }));
  grid?.focus();
  requestAnimationFrame(() => grid?.scrollTo(nextCol, nextRow));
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
      // What was typed so far, undefined in a cell that was only opened: leaving that one writes nothing.
      const typed = React.useRef<T | undefined>(props.initialValue !== undefined ? props.value : undefined);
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
        const movement = cellMovement(event, false), leave = movement ? undefined : leaving(event);
        if (!movement && !leave) return;
        event.preventDefault();
        event.stopPropagation();
        // Glide itself ends an entry in a later step. A key that came before that step still met the old editor: the first digit of the
        // next cell was lost, or stood behind the number of the last one.
        if (movement) props.onFinishedEditing(props.value, movement);
        else props.onFinishedEditing(leave!.keep ? typed.current : undefined, leave!.movement);
      }}><Editor {...props} onChange={value => {
        // An accent and its letter are typed one after the other: moving the caret in between would leave them apart.
        if (!composing.current && transferFormula(value)) return;
        typed.current = value;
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

// Where each grid last heard that it was scrolled to. A worksheet moves with its selection at once, but the grid hears of it with the next frame.
// A key that came before that met a grid that took the new cell to be out of view, and was lost. So the grid hears of it before the key does.
const heard = new WeakMap<Element, readonly [number, number]>();
window.addEventListener('scroll', ({ target }) => {
  if (target instanceof Element && target.matches('.dvn-scroller')) heard.set(target, [target.scrollLeft, target.scrollTop]);
}, true);
window.addEventListener('keydown', () => {
  for (const scroller of document.querySelectorAll('.dvn-scroller')) {
    const [left, top] = heard.get(scroller) ?? [0, 0];
    if (scroller.scrollLeft !== left || scroller.scrollTop !== top) flushSync(() => { scroller.dispatchEvent(new Event('scroll')); });
  }
}, true);

// Retain Glide's parsing, formatting and validation.
export function makeArrowKeyEditor(track?: TrackEdit, startFormula?:StartFormula): ProvideEditorCallback<GridCell> {
  const textEditor = withArrowNavigation(textCellRenderer.provideEditor!, track, startFormula);
  return cell => cell.kind === GridCellKind.Text ? textEditor(cell) : undefined;
}
export const arrowKeyEditor = makeArrowKeyEditor();
