import {displayText, resultText} from './number-format.mjs';
import {hiddenAxes} from './analysis-visibility.mjs';
import {everyColumn} from './array-rooms.mjs';
import {columnName} from './store.mjs';
import {worksheetView} from './worksheet-view.mjs';
export const escapeHTML = value => String(value ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
// Print the chosen cells, or the used rectangle when nothing is selected. Split
// wide ranges into readable page-width bands; never print Glide's canvas viewport.
export function worksheetPrintHTML(store, selection = {}, title = 'Worksheet', date1904 = false) {
  const range = selection.range;
  const view = worksheetView(store);
  const used = range ? undefined : view.visibleBounds();
  // Results that are on their way may reach further than the cells in use do now.
  if (used && store.arraysAwaited(everyColumn(store, hiddenAxes(store)))) throw new Error(store.whyAwaited);
  // Expand only visible indices after checking the area. A whole-row selection
  // from Glide can span a million rows and still contain just a few intervals.
  const printable = (axis, selected, from, n) => {
    if (selected?.length && !selected.items) {
      const indices = selected.filter(i => axis.rank(i + 1) > axis.rank(i));
      return {count: indices.length, indices: () => indices};
    }
    const runs = selected?.length ? selected.items : [[from,from+n]];
    const visible = runs.map(([a,b]) => [axis.rank(a),axis.rank(b)]);
    return {
      count: visible.reduce((total, [a,b]) => total + b - a, 0),
      indices: () => visible.flatMap(([a,b]) => Array.from({length:b-a},(_,i)=>axis.at(a+i)))
    };
  };
  const xs = printable(view.columns,selection.columns,range?.x ?? 0,range?.width ?? Math.max(1,used.columns));
  const ys = printable(view.rows,selection.rows,range?.y ?? 0,range?.height ?? Math.max(1,used.rows));
  if (!xs.count || !ys.count) throw new Error('Select visible cells to print.');
  if (xs.count * ys.count > 250000) throw new Error('This print range is too large. Select a smaller range of cells or columns and choose Print again. No cells have been omitted.');
  const columns = xs.indices(), rows = ys.indices();
  const value=(c,r)=>{
    // A result for viewing only is printed as the worksheet shows it, with its mark.
    const preview=store.localCalculation && !store.formulasStale ? store.calcPreview?.get(c+','+r) : undefined;
    if (preview!==undefined) return '≈ '+resultText(preview,store.numberFormatAt(c,r),date1904);
    if (store.formulaUnavailable(c,r) && !(store.localCalculation && !store.formulasStale))
      throw new Error(store.whyUnusable(c,r) || `Cell ${columnName(c)}${r+1} has a missing or out-of-date formula result. Recalculate and save the workbook in Excel, then reopen it before printing these cells.`);
    return displayText(store.get(c,r),store.kind(c,r),store.formats?.get(c+','+r)?.numberFormat);
  };
  let html = '';
  for(let start=0;start<columns.length;start+=8){
    const band=columns.slice(start,start+8);
    html += `<section><h1>${escapeHTML(title)}</h1><table><thead><tr><th></th>${band.map(c=>`<th>${escapeHTML(store.excelRows?columnName(c):store.columns[c])}</th>`).join('')}</tr></thead><tbody>`;
    for(const r of rows) html += `<tr><th>${r+1}</th>${band.map(c=>`<td>${escapeHTML(value(c,r))}</td>`).join('')}</tr>`;
    html += '</tbody></table></section>';
  }
  return html;
}
export function entryTablePrintHTML(table) {
  if(table.counts.length * table.columnLabels.length > 250000) throw new Error("This entry table is too large to print. Export it and select a smaller print range in the worksheet.");
  return `<h1>Chi-square r × c</h1><table><thead><tr><th></th>${table.columnLabels.map(c=>`<th>${escapeHTML(c)}</th>`).join('')}</tr></thead><tbody>${table.counts.map((row,r)=>`<tr><th>${escapeHTML(table.rowLabels[r])}</th>${row.map(c=>`<td>${escapeHTML(c)}</td>`).join('')}</tr>`).join('')}</tbody></table>`;
}
