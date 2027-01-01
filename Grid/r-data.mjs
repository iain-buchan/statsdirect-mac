import { kindIndex, MAX_ROWS } from './store.mjs';
import { hiddenAxes, physicalRows, unavailableRow } from './analysis-visibility.mjs';
import { everyColumn } from './array-rooms.mjs';
import { columnEnd } from './analysis-source.mjs';

// Tables for R data files. For each sheet: a manifest (object name and shape, row names,
// and each column's name, type, factor levels, ordering and time zone) and typed column
// records for snapshot.mjs holding every data row's text or number, with `extras` carrying
// the R markers of cells loaded from an R file and not edited since: `rMissing` (an NA, as
// distinct from an empty string), `rNaLevel` (a member of a factor's NA level, which shows as an
// empty cell too but is a level, not a missing value) and `rRaw` (the original Date or time
// number when its formatted text does not reproduce it exactly). The application turns the snapshot into
// R's bulk exchange files; nothing is serialised per cell, so a table of Excel's full
// height costs only its data.
//
// A datetime cell on 1900-02-29, the day Excel's 1900 date system counts (serial 60) but the
// calendar does not have, is missing: an NA, marked rMissing so that a character column holds NA
// rather than empty text. R cannot read that date, and the worksheet R import makes it NA too.
const NONEXISTENT_DAY = '1900-02-29', MISSING = JSON.stringify({rMissing: true});

// As on Windows (RDataFiles.cs), an R table with explicit row names, members of a factor's NA level (which look the same as
// missing values here) or timestamps that look identical but differ beyond displayed precision is saved as R data only while
// it is unchanged since it was opened: once edited, its row names could go to the wrong rows (an appended row lost them all),
// and the other two could not be told apart. Such a table is fingerprinted when opened (workbook.mjs) and an edited one is
// refused, with the reason, before anything is written (reliability audit R3 and R4).
export function rTableGuarded(sheet) {
  return !!(sheet.rRowNames?.length || sheet.rNaLevelMembers || sheet.rAmbiguousDates);
}
// A digest of the table as rDataTables reads it: its size and every cell's kind and text, the headings included.
export function rTableFingerprint(store) {
  const start = store.headerRow ? 1 : 0, end = Math.max(store.csvRows, store.usedRows()), width = store.columns.length;
  let h1 = 0xdeadbeef, h2 = 0x41c6ce57;
  const add = text => {
    for (let i = 0; i < text.length; i++) {
      const ch = text.charCodeAt(i);
      h1 = Math.imul(h1 ^ ch, 2654435761); h2 = Math.imul(h2 ^ ch, 1597334677);
    }
  };
  add(`${start},${end},${width};`);
  for (let c = 0; c < width; c++) for (let r = 0; r < end; r++) { const text = store.get(c, r); add(`${store.kind(c, r)}:${text.length}:${text}`); }
  h1 = Math.imul(h1 ^ (h1 >>> 16), 2246822507); h1 ^= Math.imul(h2 ^ (h2 >>> 13), 3266489909);
  h2 = Math.imul(h2 ^ (h2 >>> 16), 2246822507); h2 ^= Math.imul(h1 ^ (h1 >>> 13), 3266489909);
  return (h2 >>> 0).toString(16).padStart(8, '0') + (h1 >>> 0).toString(16).padStart(8, '0');
}
function refuseEdited(sheet) {
  if (!rTableGuarded(sheet)) return;
  if (sheet.rFingerprint !== undefined && rTableFingerprint(sheet.store) === sheet.rFingerprint) return;
  if (sheet.rRowNames?.length) throw new Error('This R table has explicit row names. To avoid assigning them to the wrong rows after editing or sorting, save the edited data as Excel, or export a copy with automatic row names.');
  if (sheet.rAmbiguousDates) throw new Error('This R table has timestamps that look identical but differ beyond displayed precision. Save the edited data as Excel, or edit these values in R to preserve their exact timestamps.');
  throw new Error("This R table has values in a factor's NA level, which look the same as missing values here. Save the edited data as Excel, or edit these values in R to keep them apart.");
}

export function rDataTables(workbook, currentSheet) {
  // Select by physical tab index before excluding hidden sheets. Hidden data
  // must not enter the R manifest, integrity checks or snapshot records.
  const sheets = currentSheet === undefined ? workbook.sheets.filter(sheet => !sheet.hidden)
    : Number.isInteger(currentSheet) ? [workbook.sheets[currentSheet]] : [];
  if (!sheets.length || !sheets[0] || sheets[0].hidden) throw new Error('Select a visible worksheet to export as R data.');
  const tables = [], records = [];
  for (const sheet of sheets) refuseEdited(sheet);
  for (const sheet of sheets) {
    const store = sheet.store, start = store.headerRow ? 1 : 0;
    const axes = hiddenAxes(store);
    let end=store.csvRows;
    const visible = [];
    for(let c=0;c<store.columns.length;c++) if(!axes.columns.hidden(c)) {
      visible.push(c);
      end=Math.max(end,columnEnd(store,c,axes));
    }
    if(!visible.length) throw new Error('Show at least one column before exporting this worksheet as R data.');
    // A formula, or an array, spill or data-table result, that holds no usable value is refused wherever it is: one below
    // the last value is no row of the table, which would otherwise be saved without it and without a word.
    for(const c of [...visible, ...everyColumn(store,axes,!store.awaitingArrayRanges).slice(store.columns.length)]) {
      if (store.arraysAwaited([c],start)) throw new Error(store.whyAwaited);
      const r=unavailableRow(store,c,axes.rows,start,MAX_ROWS-1,false,end-1);
      if(r>=0) throw new Error(store.whyUnusable(c,r) || 'Recalculate formula results in Excel before saving this table as R data.');
    }
    const kept=physicalRows(axes.rows,start+1,end), n=kept?.length ?? Math.max(0, end-start);
    const columns = [], data = [];
    visible.forEach((c,index) => {
      const col = store.cols[c], markers = (col?.extra.size ?? 0) > 0;
      const rows = new Uint32Array(n), kinds = new Uint8Array(n), nums = new Float64Array(n), texts = new Map(), extras = new Map();
      const seen = new Set(); let hasTime = false;
      for (let i = 0; i < n; i++) {
        const r = kept ? kept[i]-1 : i + start, text = store.get(c, r), kind = store.kind(c, r);
        if (store.formulaUnavailable(c, r)) throw new Error(store.whyUnusable(c, r) || 'Recalculate formula results in Excel before saving this table as R data.');
        rows[i] = i;
        const nonexistent = kind === 'datetime' && text.startsWith(NONEXISTENT_DAY);
        const k = text === '' || nonexistent ? 0 : kindIndex(kind);
        kinds[i] = k;
        const num = k === 1 ? col.numAt(r) : NaN;
        nums[i] = num;
        if (k !== 0 && Number.isNaN(num)) texts.set(i, text);
        if (k !== 0) { seen.add(kind); if (kind === 'datetime' && /[ T]\d\d:/.test(text)) hasTime = true; }
        if (nonexistent) extras.set(i, MISSING);
        else if (markers) {
          const original = store.loaded(c, r);
          if (original && original.text === text && (original.rMissing === true || original.rNaLevel === true || original.rRaw)) {
            const extra = {};
            if (original.rNaLevel === true) extra.rNaLevel = true;
            else if (original.rMissing === true) extra.rMissing = true;
            if (original.rRaw) extra.rRaw = original.rRaw;
            extras.set(i, JSON.stringify(extra));
          }
        }
      }
      const inferred = seen.size === 1 && seen.has('number') ? 'double' : seen.size === 1 && seen.has('boolean') ? 'logical'
        : seen.size === 1 && seen.has('datetime') ? (hasTime ? 'POSIXct' : 'Date') : 'character';
      const metadata = store.headerRow ? col?.rMetadata : undefined, type = metadata?.type ?? inferred;
      // R reads a time in every value of a column of date-times. A date typed without one is that day at midnight.
      if (type === 'POSIXct') for (const [i, text] of texts) if (kinds[i] === kindIndex('datetime') && text.length === 10) texts.set(i, text + ' 00:00:00');
      columns.push({name: store.columnTitle(c,axes), type, levels: metadata?.levels ?? [], naLevel: metadata?.naLevel ?? 0, ordered: metadata?.ordered ?? false, tzone: metadata?.tzone ?? 'UTC'});
      data.push({col: index, rows, kinds, nums, texts, formulas: new Map(), extras});
    });
    const rowNames=kept && sheet.rRowNames?.length ? kept.map(r=>sheet.rRowNames[r-1-start]) : sheet.rRowNames ?? [];
    tables.push({name: sheet.rObjectName ?? sheet.name, shape: sheet.rObjectType ?? 'data.frame', rowNames, rowNamesType: sheet.rRowNamesType ?? 'character', rows: n, columns});
    records.push({name: sheet.name, columns: data});
  }
  return {tables, sheets: records};
}
