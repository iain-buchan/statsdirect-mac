// Native receives a bounded, in-memory record alongside the ordinary changed event.
// Record committed typed cells and formula expressions, never a draft or cached answer.
// Unsupported operations retire the entire journal, not just the offending step.
import { KINDS, MAX_COLS, MAX_ROWS, columnName, valueFormats, utf8Length } from './store.mjs';
import { hasArrays } from './formula-session.mjs';

const check = ok => { if (!ok) throw Error('Worksheet recovery could not verify every edit.'); };
const position = (x, limit) => Number.isInteger(x) && x >= 0 && x < limit;
const isTime = kind => KINDS[kind] === 'datetime' || KINDS[kind] === 'timespan';
const limit = 1024 * 1024;

// The host owns the baseline and checks the final count. Including the sequence and
// sheet in each opaque step also detects skipped or reordered steps during replay.
function encode(index, {name,store}, sequence) {
  const {step,verb} = store.recoveryAction;
  const pack = (...fields) => {
    const payload = JSON.stringify([index,verb,sequence,name,...fields]);
    check(utf8Length(payload) <= limit);
    return payload;
  };
  check(!step.inserts?.length && (verb === 'edit' || verb === 'undo' || verb === 'redo'));
  if (step.authoredFormula) {
    const {col,row,previous,formula} = step.authoredFormula;
    check(store.formulaAuthoring && step.bytes <= limit && position(col,MAX_COLS) && position(row,MAX_ROWS));
    check(typeof formula === 'string' && formula.trim() && !formula.startsWith('='));
    check(previous === null || typeof previous === 'string' && previous.length > 0);
    check(!step.patches.length && !step.metadata?.valueEdits);
    check((store.formula(col,row) || null) === (verb === 'undo' ? previous : formula.replace(/^~[CD]~/,'') || null));
    if (verb !== 'undo') check(store.authoredFormulas.get(col+','+row) === formula);
    // Go To can extend the grid without committing a value edit. A later
    // expression must replay against that extent, including on an empty sheet.
    if (verb === 'edit') return pack('formula',col,row,previous,formula,store.rows,store.columns.length);
    return pack('formula',col,row,previous,formula);
  }
  check(!step.metadata || step.metadata.valueEdits);
  if (verb !== 'edit') return pack();
  check(step.bytes <= limit && step.patches.length <= 10000 && step.oldRows !== undefined);
  let cells = 0;
  const patches = step.patches.map(({col, rows, after}) => {
    cells += rows.length;
    check(cells <= 10000);
    return [col, Array.from(rows, (row,i) => {
      const n = after.num[i], numeric = !Number.isNaN(n), time = isTime(after.kind[i]);
      check(!numeric || Number.isFinite(n) && !Object.is(n,-0));
      // A date or a time is its text, with the number beneath it where that is known.
      return [row,after.kind[i],numeric && !time ? n : after.text.get(i) ?? '',after.input?.[i] ?? null,...(numeric && time ? [n] : [])];
    })];
  });
  const formats = step.metadata?.valueEdits?.map(([key,,value]) => [key,value.numberFormat]) ?? [];
  // The formulas that went with the step (GridStore.formulasTaken), by their cells. What took their places is among the patches.
  if (step.copies) {
    const copies = step.copies.map(({c,r,body,array})=>[c,r,body,array]);
    return pack(step.newRows,step.newCols,patches,formats,step.taken ?? null,copies);
  }
  if (step.taken) {
    check(step.taken.length <= 10000);
    return pack(step.newRows,step.newCols,patches,formats,step.taken);
  }
  return pack(step.newRows,step.newCols,patches,formats);
}

function replay(w, payload, sequence) {
  check(typeof payload === 'string' && utf8Length(payload) <= limit);
  const record = JSON.parse(payload);
  check(Array.isArray(record));
  const [index,verb,ordinal,name,...body] = record;
  check(position(index,w.sheets.length) && ordinal === sequence && name === w.sheets[index].name);
  const {store} = w.sheets[index];
  if (verb === 'undo') check(w.undoSheet() === index && w.undo() === index);
  else if (verb === 'redo') check(w.redoSheet() === index && w.redo() === index);
  else if (verb === 'edit' && body[0] === 'formula') {
    const [,col,row,previous,formula,rows,cols] = body;
    check(body.length === 7 && store.formulaAuthoring);
    check(Number.isInteger(rows) && rows >= store.rows && rows <= MAX_ROWS && position(row,rows));
    check(Number.isInteger(cols) && cols >= store.columns.length && cols <= MAX_COLS && position(col,cols));
    check(previous === (store.formula(col,row) || null));
    check(typeof formula === 'string' && formula.trim() && !formula.startsWith('='));
    store.rows = rows;
    store.growColumns(cols);
    // Never install a serialized formula directly. Use the current edit policy, which
    // may now refuse a protected target, spill, unsafe expression or stale reference.
    const draft=formula==='~C~'?'':formula.startsWith('~D~')?'='+formula.slice(3):'='+formula;
    check(store.type([[col,row,draft]]) && store.recoveryAction?.step.authoredFormula?.formula===formula);
  } else {
    const [rows,cols,patches,formats,taken,copies] = body;
    check(verb === 'edit' && position(rows-1,MAX_ROWS) && position(cols-1,MAX_COLS));
    check(taken === undefined || taken === null && copies || Array.isArray(taken) && taken.length > 0 && taken.every(([c,r]) => store.formula(c,r)));
    let cells = 0;
    const batches = patches.map(([col,entries]) => {
      cells += entries.length;
      check(position(col,cols) && cells <= 10000);
      const b = {col,rows:[],nums:[],texts:new Map(),kinds:[],recoveryInputs:[]};
      for (const [row,kind,value,input,number=NaN] of entries) {
        check(position(row,rows) && position(kind,KINDS.length));
        check(input === null || position(input,KINDS.length+1));
        check(typeof value === 'string' || Number.isFinite(value) && KINDS[kind] === 'number');
        check(Number.isNaN(number) || Number.isFinite(number) && isTime(kind) && typeof value === 'string');
        if (typeof value === 'string') b.texts.set(b.rows.length,value);
        b.nums.push(typeof value === 'number' ? value : number);
        b.kinds.push(KINDS[kind]);
        b.rows.push(row);
        b.recoveryInputs.push(input);
      }
      return b;
    });
    const metadata = store.changeEntries('formats', formats.map(([key,numberFormat]) => {
      const [col,row] = key.split(',').map(Number);
      check(key === col+','+row && position(col,cols) && position(row,rows) && typeof numberFormat === 'string');
      return [key,{...store.formats.get(key),numberFormat}];
    }), valueFormats);
    let placed;
    if (copies) {
      check(store.formulaAuthoring && Array.isArray(copies) && copies.length>0 && copies.length<=cells);
      placed = new Map(copies.map(([c,r,body,dynamic])=>{
        check(position(c,cols) && position(r,rows) && typeof body==='string' && typeof dynamic==='boolean');
        return [c+','+r,{body,dynamic}];
      }));
    }
    check(store.applyBatches(batches,rows,cols,[],metadata,false,placed ? true : taken && new Set(taken.map(x => x.join(','))),placed));
  }
  // Verify the patches made by the normal store, including its protected-cell,
  // formula and history checks, before exposing the new document.
  check(encode(index,w.sheets[index],sequence) === payload);
  return index;
}

export class WorksheetJournal {
  begin(w, token, steps) {
    this.token = token;
    this.count = this.bytes = 0;
    this.sheets = null;
    if (!token) { check(steps == null); return; }
    for (const {store} of w.sheets) store.recoveryEnabled = true;
    let last;
    if (steps != null) {
      check(Array.isArray(steps) && steps.length > 0 && steps.length <= 512);
      // Once and for all: later, a cell that an array no longer fills may hold what was typed there.
      for(const {store} of w.sheets){store.retireSavedArrays();store.engineRetired=true;}
      for (const payload of steps) {
        check(typeof payload === 'string' && payload.length <= limit);
        this.bytes += utf8Length(payload);
        check(this.bytes <= 4*limit);
        last = replay(w,payload,this.count+1);
        ++this.count;
        // Of two arrays that want the same cells the first to come has them. So once there is an array formula, the formula session goes
        // through the steps one by one, as it did before.
        if (this.count < steps.length && w.sheets.some(({store}) => hasArrays(store, 1))) w.changed();
      }
      // The recovered book is explicitly dirty even if its final edit was Undo.
      w.changed();
    }
    this.sheets = w.sheets.map(({store,name}) => {
      store.recoveryAction = undefined;
      return {store, name, version:store.version};
    });
    this.revision = w.revision;
    return last === undefined || w.sheets[last].hidden ? undefined : last;
  }

  record(w) {
    if (!this.sheets) return {};
    try {
      check(this.count < 512 && w.revision === this.revision+1 && w.sheets.length === this.sheets.length);
      let payload;
      for (const [i,previous] of this.sheets.entries()) {
        const {store,name} = w.sheets[i];
        check(previous.store === store && previous.name === name);
        if (store.version === previous.version) continue;
        check(!payload && store.version === previous.version+1 && store.recoveryAction?.version === store.version);
        payload = encode(i,w.sheets[i],this.count+1);
        previous.version = store.version;
        store.recoveryAction = undefined;
      }
      check(payload);
      this.bytes += utf8Length(payload);
      check(this.bytes <= 4*limit);
      this.revision = w.revision;
      return {recoveryToken:this.token,recoverySequence:++this.count,recoveryStep:payload};
    } catch {
      // A failed journal must never cancel or delay the user's actual edit.
      for (const {store} of this.sheets) {
        store.recoveryEnabled = false;
        store.recoveryAction = undefined;
      }
      this.sheets = null;
      return {};
    }
  }
}
