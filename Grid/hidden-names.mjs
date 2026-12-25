import {columnName} from './store.mjs';

// How a message names hidden rows and columns, given as zero-based runs, in the words of Windows (HiddenCells.cs): "row 4",
// "rows 4 to 8 and 12", "rows 2, 4, 6, 8, 10 and 37 more", "columns C to F and H".
const MOST_NAMED = 5;
const runLength = runs => runs.reduce((n,[first,last]) => n+last-first+1,0);
function runNames(noun, runs, name) {
  const total = runLength(runs);
  // Two neighbours are named one by one: "4 and 5", not "4 to 5".
  const parts = runs.flatMap(([first,last]) => last-first===1 ? [[first,first],[last,last]] : [[first,last]]), shown = parts.slice(0,MOST_NAMED);
  const words = shown.map(([first,last]) => first===last ? name(first) : name(first)+' to '+name(last));
  if (parts.length > MOST_NAMED) words.push((total-runLength(shown)).toLocaleString('en-US')+' more');
  return noun+(total===1 ? ' ' : 's ')+(words.length===1 ? words[0] : words.slice(0,-1).join(', ')+' and '+words.at(-1));
}
export const hiddenRowNames = runs => runNames('row', runs, r => String(r+1));
export const hiddenColumnNames = runs => runNames('column', runs, columnName);
// The start of a sentence with its verb: "Row 14 is", "Rows 2 to 9 and column C are". Empty when nothing is hidden.
export function hiddenSubject(rows, columns) {
  const names = [...(rows.length ? [hiddenRowNames(rows)] : []), ...(columns.length ? [hiddenColumnNames(columns)] : [])].join(' and ');
  return names && names[0].toUpperCase()+names.slice(1)+(runLength(rows)+runLength(columns)===1 ? ' is' : ' are');
}
