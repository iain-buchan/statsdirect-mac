// What every reader of a worksheet makes of one selection, each as the app asks for it: R's data frame and list, AI Assist and the Tutor, the
// local summary, an analysis with its form, a small table, groups, and the cards for two columns. For formula-readers.mjs and typed-formulas.mjs.
import {hiddenAxes} from '../Grid/analysis-visibility.mjs';
import {analysisMetadata, checkColumnData, columnEnd, columnValues, pickedGroupRanges} from '../Grid/analysis-source.mjs';
import {worksheetInput, worksheetRows} from '../Grid/operation-data.mjs';
import {measurementColumns, pairedDifferencePlot} from '../Grid/measurement-columns.mjs';
import {copilotSelection, localSummaryData, tutorData, worksheetAIData} from '../Grid/tutor-data.mjs';
import {worksheetRImport} from '../Grid/worksheet-r.mjs';

const span = (from, count) => Array.from({length: Math.max(0, count)}, (_, i) => from + i);
// Whole columns or rows as the worksheet itself has them selected (Glide's CompactSelection).
const compact = (list = []) => ({length: list.length, first: () => list[0], last: () => list.at(-1), hasIndex: i => list.includes(i), toArray: () => list, [Symbol.iterator]: () => list[Symbol.iterator]()});
export const onScreen = ({range, columns, rows}) => ({current: range && {cell: [range.x, range.y], range, rangeStack: []}, columns: compact(columns), rows: compact(rows)});

// Data as texts, column by column, without the headings ("Item A"), which some readers of selected cells take along, and without the blank rows above
// and below them, which only some readers leave out; null for no data at all.
export function texts(columns) {
  const cells = columns.map(values => Array.from(values, x => String(x ?? '').replace(/^Item [A-Z]$/, ''))), held = cells.flatMap(column => column.flatMap((x, r) => x === '' ? [] : [r]));
  return held.length ? cells.map(column => span(Math.min(...held), Math.max(...held) - Math.min(...held) + 1).map(r => column[r] ?? '')) : null;
}
const usable = data => { checkColumnData(data); return data.columns.map(c => c.values); }, refuse = text => { throw Error(text); };
// That there is nothing to read, or that this reader takes no such selection, is no refusal of what the cells hold.
const NOTHING = / (is|are) hidden, and hidden |^(Select (the )?two visible |Select worksheet cells, columns or rows to import\.|The worksheet contains no data\.|Select a range containing data\.|Enter a valid first and last worksheet row\.|Select visible worksheet columns|Choose at least one column\.|Select at least one visible data row\.|Choose a nonempty data range|This selection is a single cell\.|Select at least one complete pair to plot\.|All the selected)/;

// {name: the data, or the text of a refusal} for a selection: {range}, whole {columns} or {rows}, or {all: true}. `cells` is no reader but the
// cells themselves: whether each of them that is in view and asked for can be used, and what they hold, below the headings. Whole columns go to
// their last value, unless arrays are being worked out, when nothing says where that is. Whole rows go across as far as R's data frame has them.
export function readings(p, {range, columns, rows, all}, sheet = 0) {
  const {w} = p, {store} = w.sheets[sheet], axes = hiddenAxes(store), found = {}, picked = all ? {} : {range, columns: columns ?? [], rows: rows ?? []}, scope = all ? 'entire' : 'selected';
  const ask = (name, work) => { try { const columns = work(), data = columns && texts(columns); if (data) found[name] = data; } catch (e) { if (!NOTHING.test(e.message)) found[name] = e.message; } };
  const sent = data => data.selectionError ? undefined : data.unavailableCell ? refuse(data.unavailableReason) : data.columns.map(c => c.values);
  const shown = (columns ?? (range ? span(range.x, range.width) : [])).filter(c => !axes.columns.hidden(c));
  // R takes the names from the first row where the import proposes that.
  const forR = list => worksheetRImport(w, sheet, picked, scope, {list, headings: worksheetRImport(w, sheet, picked)[scope]?.suggestHeadings}).columns.map(c => c.values);
  ask('R data frame', () => forR(false));
  ask('R list', () => forR(true));
  if (range || columns) ask('cells', () => {
    if (columns && store.arraysAwaited(shown)) refuse(store.whyAwaited);
    const end = Math.max(0, ...shown.map(c => columnEnd(store, c, axes))), asked = (range ? span(range.y, range.height) : span(0, end)).filter(r => !axes.rows.hidden(r) && !(store.headerRow && r === 0));
    return shown.map(c => asked.map(r => store.arraysAwaited([c], r, r) || store.formulaUnavailable(c, r) ? refuse(store.whyUnusable(c, r) || 'awaited') : store.get(c, r)));
  });
  else if (found['R data frame']) found.cells = found['R data frame'];
  // For one cell AI Assist takes what is around it, and for columns apart the whole worksheet.
  if (range ? range.width * range.height > 1 : !columns?.some((c, i) => c !== columns[0] + i)) ask('AI Assist', () => {
    const area = copilotSelection(w, sheet, picked);
    if (area.empty || area.blocked || !all && area.whole) return;
    return sent(worksheetAIData(w, sheet, picked, {columns: area.columns, firstRow: area.firstRow, lastRow: area.lastRow, sheetIndex: sheet}, all ? {allRows: true} : {}));
  });
  ask('Tutor', () => sent(tutorData(w, sheet, picked, {})));
  if (!all) ask('summary', () => { const data = localSummaryData(w, sheet, picked); return data.empty || data.blocked ? undefined : data.hasStaleFormulas ? refuse('stale') : data.columns.map(c => c.values); });
  if (range || columns) ask('analysis', () => {
    const source = analysisMetadata(w, sheet, {range, columns}), {first, last} = worksheetRows(source, source.selection);
    return source.selection.length ? usable(columnValues(w, sheet, worksheetInput(source, source.selection, first, last).request)) : undefined;
  });
  if (shown.length === 2 && (range || columns.length === 2)) {
    const area = onScreen({range, columns});
    ask('two samples', () => { const {error, samples} = measurementColumns(w, sheet, area, 'independent'); return error ? refuse(error) : samples.map(s => s.values); });
    ask('plot', () => { const {error, plot} = pairedDifferencePlot(w, sheet, area); return [error ? refuse(error) : plot.values]; });
  }
  if (range) {
    ask('Tutor, asked for the rows', () => sent(tutorData(w, sheet, {}, {columns: shown, firstRow: range.y + 1, lastRow: range.y + range.height})));
    ask('small table', () => { const {screen, screenError} = analysisMetadata(w, sheet, {range, columns: []}); return screenError ? refuse(screenError) : screen?.length ? screen[0].map((_, c) => screen.map(row => row[c])) : undefined; });
    ask('groups', () => usable(columnValues(w, sheet, {groupRanges: pickedGroupRanges(w, sheet, {range, columns: [], revision: {workbook: w.contentRevision ?? w.revision, sheet: store.version, headerRow: !!store.headerRow}})})));
  }
  return found;
}

// In what the readers differ from the cells themselves: some give data and others refuse, or they give other data. '' where all agree. R's list and
// the two samples come without blanks, and the plot has the differences of the pairs. For whole `rows`, and for the whole worksheet, a reader may
// leave out blank columns. The Tutor reads all columns in use for these, and may refuse a cell to the right of what R's data frame takes.
export function disagreement({cells, ...found}, {rows, all}) {
  const short = columns => columns.map(values => values.filter(x => x !== '')), wide = columns => rows || all ? columns.filter(values => values.some(x => x !== '')) : columns;
  const differences = ([a, b]) => [a.flatMap((x, i) => x === '' || b[i] === '' ? [] : [String(x - b[i])])], plain = columns => columns;
  const forms = {'R list': [short, short], 'two samples': [short, short], plot: [differences, plain]};
  return Object.entries(found).flatMap(([name, answer]) => {
    if (typeof cells === 'string') return typeof answer === 'string' ? [] : [name + ' gives data'];
    if (!cells) return Array.isArray(answer) ? [name + ' gives data'] : [];
    if (typeof answer === 'string') return (rows || all) && name === 'Tutor' ? [] : [name + ' refuses: ' + answer];
    const [of, as] = forms[name] ?? [plain, plain], right = JSON.stringify(wide(of(cells))), given = JSON.stringify(wide(as(answer)));
    return given === right ? [] : [`${name} gives ${given}`];
  }).join(', ');
}
