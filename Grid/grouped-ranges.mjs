import {columnName} from './store.mjs';
import {sliceHeading} from './operation-data.mjs';

// Acquisition order follows the Windows group-ID prompts. The engine takes data, identifiers,
// an optional block, then the outcomes. Keep roles explicit even when two ranges are in one column.
export function groupRangeRoles(prompt) {
  const mode = prompt.groupIdentifiers;
  const blocked = mode === 'treatmentAndBlock' || mode === 'groupAndSubgroup';
  const covariance = mode === 'covariance';
  const roles = [{key:'id', label:prompt.identifierLabels?.first ?? (blocked ? 'Treatment identifier' : 'Group identifiers'),
    max:blocked ? 1 : covariance ? 10 : 20}];
  if (blocked) roles.push({key:'block', label:prompt.identifierLabels?.second ?? 'Block identifier', max:1});
  if (covariance) roles.push({key:'outcome', label:'Outcome (Y)', max:200});
  roles.push({key:'data', label:covariance ? 'Predictor (X)' : 'Values', max:1});
  return roles;
}

export function rangeAddress(range) {
  const col = columnName(range.column);
  return `${range.sheetName}!${col}${range.firstRow}:${col}${range.lastRow}`;
}

export function groupHeadingMode(role) {
  return role === 'data' || role === 'outcome' ? 'NumericPreserveRows' : 'CategoryCombineAllColumns';
}

export function groupedRangeInput(source, ranges, prompt) {
  const roles = groupRangeRoles(prompt);
  if (ranges.some(range=>!roles.some(role=>role.key === range.role))) throw new Error('Choose a role for each selected range.');
  const byRole = Object.fromEntries(roles.map(role=>{
    const chosen = ranges.filter(r=>r.role === role.key);
    if (!chosen.length || chosen.length > role.max)
      throw new Error(`Choose ${role.max === 1 ? 'one range' : '1–'+role.max+' ranges'} for ${role.label}.`);
    return [role.key,chosen];
  }));
  const ordered = [...byRole.data, ...byRole.id, ...(byRole.block ?? []), ...(byRole.outcome ?? [])];
  const selections = ordered.map(r=>({
    role:r.role, sheetIndex:r.sheetIndex, sheetName:r.sheetName, revision:r.revision,
    column:r.column, firstRow:r.firstRow, lastRow:r.lastRow, heading:sliceHeading(r,groupHeadingMode(r.role),r.heading),
  }));
  return {lazy:true, source:source.name, workbook:source.workbook, sheet:source.sheet, sheetName:source.sheetName,
    layout:{mode:prompt.groupIdentifiers, identifiers:byRole.id.length, block:!!byRole.block, outcomes:byRole.outcome?.length ?? 0},
    request:{groupRanges:selections}};
}
