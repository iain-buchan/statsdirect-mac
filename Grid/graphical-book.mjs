// Workbook models are private to the current grid. They are deliberately absent
// from the sheet objects used for analysis, AI, printing and tabular exports.
import {validate} from '../Content/GraphicalModels/model.mjs';
import {columnName, MAX_COLS, MAX_ROWS} from './store.mjs';
import {columnIndex, columnOrigin, graphicalHeadings, headingGuard} from './graphical-headings.mjs';
import {linkKey, MISSING, relocate} from './graphical-links.mjs';

const state = new WeakMap();
const format = 'StatsDirect-Workbook-DAG';
const damaged = 'This workbook contains unreadable graphical models. Its worksheets can be viewed, but it cannot be resaved here.';
const same = (a,b) => typeof a === 'string' && typeof b === 'string' && a.normalize('NFC') === b.normalize('NFC');
const id = () => crypto.randomUUID().replaceAll('-','');

function requireValid(ok, message = damaged) {
  if (!ok) throw new Error(message);
}
function checkSize(envelope) {
  requireValid(new TextEncoder().encode(JSON.stringify(envelope)).length <= 4 * 1024 * 1024,
    'The graphical models exceed the 4 MiB workbook limit.');
}

function locate(workbook, target) {
  if (!target || !Number.isInteger(target.row) || target.row < 1 || target.row > MAX_ROWS ||
      typeof target.column !== 'string' || !/^[A-Z]{1,3}$/.test(target.column)) return null;
  const sheets = workbook.sheets.filter(sheet => same(target.sheet,sheet.name));
  const c = columnIndex(target.column);
  if (c >= MAX_COLS || sheets.length !== 1) return null;
  const [sheet] = sheets;
  return {sheet, row:target.row, ...columnOrigin(c, sheet.store.inserts)};
}

// Positions from the engine are absolute references, never the addresses in the
// diagram's saved labels. Keep insert ownership until the workbook is reopened.
function current(workbook, anchor) {
  if (!anchor || !workbook.sheets.includes(anchor.sheet)) return null;
  const {sheet, row, insertion} = anchor;
  const changes = sheet.store.inserts;
  const step = insertion ? changes.indexOf(insertion) : -1;
  if (insertion && step < 0) return null;
  let c = anchor.c;
  for (let i = step+1; i < changes.length; i++) if (c >= changes[i].col) c += changes[i].count;
  if (c >= MAX_COLS) return null;
  return {sheet,row,c};
}

export function loadGraphicalModels(workbook, input) {
  state.delete(workbook);
  const raw = input.graphicalModels;
  if (!input.graphicalModelsWarning && raw == null) return;
  try {
    requireValid(!input.graphicalModelsWarning && raw?.format === format && raw.version === 1 &&
      Array.isArray(raw.models) && raw.models.length > 0 && raw.models.length <= 32);
    checkSize(raw);
    const ids = new Set(), locations = new Map();
    const models = raw.models.map(entry => {
      const {id, anchors} = entry;
      requireValid(typeof id === 'string' && /^[0-9a-f]{32}$/.test(id) && !ids.has(id));
      ids.add(id);
      const diagram = validate(entry.diagram);
      requireValid(anchors && typeof anchors === 'object' && !Array.isArray(anchors));
      for (const [key, name] of Object.entries(anchors)) {
        requireValid(diagram.nodes.some(n => n.id === key && n.link) &&
          typeof name === 'string' && /^_SDGM_[0-9a-f]{32}$/.test(name) && !locations.has(name));
        locations.set(name, locate(workbook, input.graphicalAnchors?.[name]));
      }
      return {id, diagram, anchors:{...anchors}};
    });
    requireValid(ids.has(raw.active));
    state.set(workbook,{active:raw.active, models, locations});
  } catch {
    state.set(workbook,{warning:damaged});
    return damaged;
  }
}

function materialize(workbook, data, workbookName, forEditor) {
  requireValid(!data.warning);
  const graphicalAnchors = {};
  const models = data.models.map(entry => {
    const {id, anchors} = entry, confirmed = [], diagram = validate(entry.diagram);
    for (const n of diagram.nodes) {
      if (!Object.hasOwn(anchors,n.id)) continue;
      const name = anchors[n.id];
      const address = current(workbook,data.locations.get(name));
      if (!address) continue; // Name stays reserved. Never use a stale column as a fallback.
      const {sheet, row, c} = address;
      const column = columnName(c);
      const sourceRow = n.link.row === 0 ? 0 : row;
      graphicalAnchors[name] = {sheet:sheet.name, row:sourceRow || 1, column};
      if (headingGuard(sheet,sourceRow)(c)) continue;
      // Reopen against this workbook. Only a user-confirmed read can replace
      // the saved heading. Never fetch the cell under a moved anchor here.
      n.link = {...n.link, workbook:workbookName, sheet:sheet.name, row:sourceRow, column};
      confirmed.push(n.id);
    }
    if (forEditor) {
      // A link whose column is gone is marked, and never has a place that another column has now (Windows GraphicalWorkbook.Resolve).
      const linked = diagram.nodes.filter(n => n.link && Object.hasOwn(anchors,n.id));
      for (const n of linked) if (!confirmed.includes(n.id)) n.link = {...n.link, workbook:MISSING + workbookName};
      relocate(diagram.nodes, new Map(linked.filter(n => confirmed.includes(n.id)).map(n => [linkKey(n),n.link])));
    }
    const saved = {id, diagram:validate(diagram), anchors:{...anchors}};
    return forEditor ? {...saved, confirmed} : saved;
  });
  const graphicalModels = {format, version:1, active:data.active, models};
  if (!forEditor) checkSize(graphicalModels);
  return {graphicalModels, graphicalAnchors};
}

export function graphicalBook(workbook, workbookName = workbook.name) {
  const data = state.get(workbook);
  return data ? materialize(workbook,data,workbookName,true).graphicalModels : null;
}

export function graphicalSnapshot(workbook, workbookName = workbook.name) {
  const data = state.get(workbook);
  return data ? materialize(workbook,data,workbookName,false) : {};
}

// CSV and R can still export the cells, but an export must not retire dirty
// XLSX changes or switch future saves to a format that cannot keep a diagram.
// Even a scratch workbook has this restriction once a model has been attached.
export function canSaveTabularDocument(workbook, type) {
  if (state.has(workbook) || workbook.backed || workbook.formulaCount) return false;
  // A data-only copy cannot retain hidden coordinates or pending layout edits.
  if (workbook.sheets.some(sheet => sheet.hiddenSpans?.length) || workbook.worksheetEdits()?.length) return false;
  if (type === 'rdata') return true;
  if (workbook.sheets.length !== 1) return false;
  return type === 'rds' || (type === 'csv' && !workbook.sheets[0].rColumns);
}

function checkHeading(workbook, workbookName, link) {
  const target = locate(workbook, {...link, row:link.row || 1});
  const stale = 'The worksheet or heading changed. Read the headings again before linking.';
  requireValid(target && same(workbookName,link.workbook), stale);
  const index = workbook.sheets.indexOf(target.sheet);
  const [entry] = graphicalHeadings(workbook,index,link.row,link.column,link.column).entries;
  requireValid(!entry.skipped && entry.heading === link.heading, stale);
  return target;
}

// No longer called by the editor: from Windows 5.4.17 and Mac 1.2.10 a diagram is kept as a file of its own, and the
// diagrams in a workbook are shown and written back as they were (graphicalSnapshot). It stays as the writer of the format
// that earlier versions used: the tests build their stored libraries with it.
export function storeGraphicalModel(workbook, request) {
  const data = state.get(workbook) ?? {models:[], locations:new Map()};
  requireValid(!data.warning);
  const {workbookName = workbook.name, confirmed = [], retain = []} = request;
  const diagram = validate(request.diagram);
  const prior = data.models.find(entry => entry.id === request.id);
  requireValid(prior || request.id === '', 'The model is no longer in this workbook.');
  requireValid(prior || data.models.length < 32, 'A workbook can contain up to 32 graphical models.');
  for (const group of [confirmed, retain]) requireValid(Array.isArray(group) && new Set(group).size === group.length &&
      group.every(key => diagram.nodes.some(n => n.id === key && n.link)), 'Check the worksheet links before saving.');
  const anchors = new Map(), locations = new Map(data.locations);
  const active = prior?.id ?? id();
  for (const n of diagram.nodes) {
    const existing = prior && Object.hasOwn(prior.anchors,n.id) ? prior.anchors[n.id] : null;
    if (confirmed.includes(n.id)) {
      const name = existing || '_SDGM_' + id();
      locations.set(name,checkHeading(workbook,workbookName,n.link));
      anchors.set(n.id,name);
    } else if (retain.includes(n.id)) {
      requireValid(existing, 'Review the link before saving.');
      anchors.set(n.id,existing);
      n.link = prior.diagram.nodes.find(v => v.id === n.id).link;
    }
  }
  if (prior) for (const [key,name] of Object.entries(prior.anchors)) {
    if (!anchors.has(key)) locations.delete(name);
  }
  const next = {id:active, diagram, anchors:Object.fromEntries(anchors)};
  const models = prior ? data.models.map(item => item === prior ? next : item) : [...data.models,next];
  const updated = {active, models, locations};
  materialize(workbook,updated,workbookName,false); // Validate the whole package before replacing anything.
  const reply = materialize(workbook,updated,workbookName,true).graphicalModels;
  state.set(workbook,updated);
  return reply;
}
