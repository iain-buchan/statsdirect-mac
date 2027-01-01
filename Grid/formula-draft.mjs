// Typing aids only. Neither imports nor the store's parser repairs a formula.
import {parseNewEntry, formulaSuggestions} from './formula-entry.mjs';

// Count parentheses outside Excel strings, quoted worksheet names and the
// values that are written out between { and }, where no reference may stand. A
// doubled delimiter is part of the literal, including in O''Brien! references.
function nesting(text) {
  let depth = 0, quote = '', values = false;
  for (let i = 0; i < text.length; ++i) {
    const ch = text[i];
    if (quote) {
      if (ch === quote) {
        if (text[i + 1] === quote) ++i;
        else quote = '';
      }
    } else if (ch === '"' || ch === "'") quote = ch;
    else if (ch === '{') values = true;
    else if (ch === '}') values = false;
    else if (ch === '(') ++depth;
    else if (ch === ')' && --depth < 0) return;
  }
  if (!quote && !values) return depth;
}

// Add a single missing final ) only if the user finished the argument and
// the complete expression passes the same checks as an explicit entry.
export function closeFormula(text, sheets, names) {
  if (!text.startsWith('=') || text.length >= 8192 || /[(,] *$/.test(text) || nesting(text) !== 1) return text;
  const completed = text + ')';
  try { parseNewEntry(completed, sheets, names); return completed; }
  catch { return text; }
}

function wantsOperand(text) {
  return /[=(,<>+*/&^@-] *$/.test(text) && nesting(text) !== undefined;
}

export function referenceSlot(text, start, end) {
  if (!text.startsWith('=') || text.length > 8192 || start < 1 || end < start || end > text.length) return;
  const prefix = text.slice(0,start), suffix = text.slice(end);
  if (!wantsOperand(prefix) || !/^ *(?:[),:%#=<>+*/&^-]|$)/.test(suffix)) return;
  return {prefix, suffix};
}

export function qualifiedReference(address, sheet) {
  return sheet === undefined ? address : "'" + sheet.replaceAll("'", "''") + "'!" + address;
}

// Work with the token at the insertion point. Operators and previous
// arguments, including a leading @, belong to the surrounding expression.
export function functionSlot(text, caret) {
  if (!text.startsWith('=') || text.length > 8192 || caret < 2 || caret > text.length) return;
  const before = text.slice(0,caret), suffix = text.slice(caret);
  if (!/^ *(?:[(),%<>=+*/&^-]|$)/.test(suffix)) return;
  const token = /[A-Za-z][A-Za-z0-9.]*$/.exec(before);
  if (!token) return;
  const prefix = before.slice(0,token.index);
  if (!wantsOperand(prefix)) return;
  const key = token[0].toUpperCase();
  const choices = formulaSuggestions.filter(fn => fn.startsWith(key)).slice(0,6);
  if (choices.length) return {prefix, suffix, choices};
}

export function insertFunction({prefix,suffix}, name) {
  const existing = /^ *\(/.exec(suffix);
  const head = prefix + name;
  if (existing) return {text:head + suffix, caret:head.length + existing[0].length};
  // Don't pre-insert a closing bracket around a yet-to-be-typed argument.
  const entry = head + (/^(TRUE|FALSE|NA|TODAY|NOW|PI|RAND)$/.test(name) ? '()' : '(');
  return {text:entry + suffix, caret:entry.length};
}
