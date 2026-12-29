// Excel's number formats, as far as the worksheet needs them: the class of a format, by which a typed entry is read and keeps
// or replaces it (typed-entry.mjs), and the text of a number in it. A code that is not understood in full, such as one with a
// condition, shows the number as it is stored.
import {durationText, shownDuration} from './serial.mjs';

const GENERAL = Object.freeze({kind: 'general'});
const parsed = new Map();
export function numberFormat(code) {
  if (!code || code === 'General') return GENERAL;
  let format = parsed.get(code);
  if (!format) {
    if (parsed.size === 1000) parsed.clear();
    parsed.set(code, format = Object.freeze(parse(code)));
  }
  return format;
}
function parse(code) {
  const kind = classify(code);
  if (kind === 'text') return {kind};
  if (kind === 'time') return /\[[hms]+\]/i.test(tokens(code)) ? {kind, elapsed: true} : {kind};     // elapsed: hours that go on after 24
  if (kind === 'date') return {kind, day: !/[hs]/i.test(tokens(code))};       // day: a date without a time
  // The fourth section of a code is for text.
  const parts = kind !== 'fraction' ? sections(code).slice(0, 3).map(section) :
    /^# (\?{1,3})\/\1$/.test(code) ? [{fraction: 10 ** ((code.length - 3) / 2) - 1}] : [];
  return {kind, ...(parts.length && parts.every(Boolean) ? {parts, grouped: !!parts[0].grouped} : {})};
}
// The code without what it only shows: quoted and escaped text, padding, colours, conditions and locales.
const tokens = code => code.replace(/"[^"]*"?|\\.|[_*]./gs, '').replace(/\[(?!(?:h+|m+|s+)\])[^\]]*\]?/gi, '').replace(/General/gi, '');
function classify(code) {
  const text = tokens(code);
  if (text.trim() === '@') return 'text';
  if (/\[[hms]+\]/i.test(text)) return 'time';
  if (/[yd]|m{3}/i.test(text)) return 'date';
  if (/[hs]/i.test(text)) return 'time';
  if (/m/i.test(text)) return 'date';
  if (text.includes('%')) return 'percent';
  if (/[#0?]E[+-]/i.test(text)) return 'scientific';
  if (/\[\$[^\]-]|\p{Sc}/u.test(code.replace(/\[\$-[^\]]*\]/g, ''))) return 'currency';
  return /[#0?]\/[#0?\d]/.test(text) ? 'fraction' : 'number';
}
function sections(code) {
  const list = [''];
  for (const [part] of code.matchAll(/"[^"]*"?|\\.|[_*].|\[[^\]]*\]?|./gs)) part === ';' ? list.push('') : list[list.length - 1] += part;
  return list;
}
// One section: the text before and after the digits, and how the digits are written.
const COLOUR = /^(?:black|blue|cyan|green|magenta|red|white|yellow|color ?\d{1,2})$/i;
function section(code) {
  let before = '', after = '', digits, colour = false;
  for (const [part] of code.matchAll(/"[^"]*"?|\\.|[_*].|\[[^\]]*\]?|[#0?,]*[#0?](?:\.[#0?]*)?(?:E[+-]0+)?|\.[#0?]+|./gs)) {
    let text = '';
    if (part[0] === '"') { if (part.length < 2 || !part.endsWith('"')) return; text = part.slice(1, -1); }
    else if (part[0] === '\\') text = part.slice(1);
    else if (part[0] === '_' || part[0] === '*') continue;                     // room for a character, or one that fills the cell
    else if (part[0] === '[') {
      const inside = part.slice(1, -1);
      if (inside[0] === '$') text = inside.slice(1).split('-')[0]; else if (COLOUR.test(inside)) colour = true; else return;
    }
    else if (/[#0?]/.test(part)) { if (digits !== undefined) return; digits = part; continue; }
    else if (/[-+$/():!^&'~{}<>= %]|\p{Sc}/u.test(part)) text = part;
    else return;
    if (digits === undefined) before += text; else after += text;
  }
  if (digits === undefined) return;
  const [, whole, decimals = '', power] = /^([#0?,]*)(?:\.([#0?]*))?(?:E([+-]0+))?$/.exec(digits);
  if (whole.endsWith(',') || whole.startsWith(',')) return;                    // thousands left out
  if (power && !/^0$/.test(whole)) return;
  const least = decimals.replace(/#+$/, '').length;
  return {before, after, colour, grouped: whole.includes(','), percent: /%/.test(tokens(code)), power,
    options: {minimumIntegerDigits: Math.max(1, (whole.match(/0/g) ?? []).length), minimumFractionDigits: least, maximumFractionDigits: decimals.length,
      useGrouping: whole.includes(',')}, bare: !whole.includes('0')};
}
const writers = new Map();
function write(value, options) {
  const key = Object.values(options).join();
  let writer = writers.get(key);
  if (!writer) writers.set(key, writer = new Intl.NumberFormat('en-US', options));
  return writer.format(value);
}
function numberText(number, format) {
  const {parts} = numberFormat(format);
  if (!parts || !Number.isFinite(number)) return;
  const own = number < 0 && parts.length > 1, part = parts[number < 0 && own ? 1 : number === 0 && parts.length > 2 ? 2 : 0];
  // Excel rounds the 15 digits that it holds: 0.06555 is 6.56% although its double lies just below.
  const value = Number(((own ? -number : number) * (part.percent ? 100 : 1)).toPrecision(15)) || 0;
  if (Math.abs(value) >= 1e21) return;
  if (part.fraction) return fractionText(value, part.fraction);
  let text;
  if (part.power) {
    let [size, power] = value.toExponential(14).split('e');
    if (Math.abs(size = write(Number(size), part.options)) >= 10) { size = write(Number(size) / 10, part.options); power = Number(power) + 1; }
    power = Number(power);
    text = size + 'E' + (power < 0 ? '-' : part.power[0] === '+' ? '+' : '') + String(Math.abs(power)).padStart(part.power.length - 1, '0');
  } else {
    text = write(value, part.options);
    if (part.bare) text = text.replace(/^(-?)0(?=\.|$)/, '$1');                // # and ? show no zero of their own
  }
  // Only a colour tells a negative number in 0.00;[Red]0.00, and the worksheet does not draw it: the number keeps its minus sign.
  const minus = text[0] === '-' || own && part.colour && ['before','after'].every(side => part[side].trim() === parts[0][side].trim());
  return ((minus ? '-' : '') + part.before + text.replace(/^-/, '') + part.after).trim() || undefined;
}
// The nearest fraction with a denominator of one, two or three figures, as in 1 1/2.
function fractionText(value, largest) {
  const size = Math.abs(value);
  let whole = Math.floor(size), over = 0, under = 1;
  for (let d = 1, best = Infinity; d <= largest; d++) {
    const n = Math.round((size - whole) * d), miss = Math.abs(size - whole - n / d);
    if (miss < best - 1e-12) { best = miss; over = n; under = d; }
  }
  if (over === under) { whole++; over = 0; }
  return (value < 0 && (whole || over) ? '-' : '') + (over ? (whole ? whole + ' ' : '') + over + '/' + under : whole);
}
// A number that its cell shows as a percentage: 0.065 as 6.50%.
export const percentage = format => !!numberFormat(format).parts?.[0].percent;

function calendarDate(serial, date1904) {
  const day = Math.floor(serial);
  if (day < 0 || day > 2958465) return undefined;
  if (!date1904 && day === 60) return '1900-02-29'; // Excel's retained leap-day convention
  const epoch = date1904 ? Date.UTC(1904,0,1) : Date.UTC(1899,11,day > 60 ? 30 : 31);
  const date = new Date(epoch + 86400000 * day);
  return date.getUTCFullYear() <= 9999 ? date.toISOString().slice(0,10) : undefined;
}
// Whether a number in a cell of this format is a date ('datetime') or a time ('timespan'), by the rules of the workbook reader (WorkbookIO.cs,
// TryDateTimeText), so that a formula's result reads the same when the workbook is opened again. `otherwise`: for any other format.
export function timeKind(value, format, otherwise) {
  const {kind, elapsed} = numberFormat(format);
  if (kind === 'date') return 'datetime';
  if (kind !== 'time') return otherwise;
  return elapsed || (value >= 0 && value < 1) ? 'timespan' : value < 0 ? undefined : 'datetime';
}
// The worksheet's text for a number that is a date or a time, as the workbook reader gives it; null where none stands for the number,
// which then stays a number.
export function timeText(value, kind, date1904 = false) {
  if (kind === 'datetime') {
    const ms = Math.round(value * 86400000), day = Math.floor(ms / 86400000);
    if (!Number.isSafeInteger(ms) || (date1904 ? ms < 0 || day > 2957003 : day < 1 || day > 2958465)) return null;
    const iso = new Date(Date.UTC(date1904 ? 1904 : 1899, date1904 ? 0 : 11, date1904 ? 1 : day > 60 ? 30 : 31) + ms).toISOString();
    return (day === 60 && !date1904 ? '1900-02-29' : iso.slice(0, 10)) + ' ' + iso.slice(11, 23).replace(/\.000$/, '');
  }
  const ms = Math.round(Math.abs(value) * 86400000);
  if (kind !== 'timespan' || !Number.isSafeInteger(ms) || (ms === 0 && value !== 0) || Math.abs(value) > (date1904 ? 2957003 : 2958465)) return null;
  return (value < 0 ? '-' : '') + durationText(ms);
}
// Formatting is a presentation choice. Never round the data, formula bar, R or AI reads. Dates keep the ISO form, whatever their
// format, so that the day cannot be taken for the month.
export function displayText(text, kind, format, date1904 = false) {
  if (kind === 'timespan') return shownDuration(text);
  if (!format || text === '') return text;
  if (kind === 'datetime') return numberFormat(format).day ? text.slice(0,10) : text;
  if (kind !== 'number') return text;
  const n = Number(text);
  return (format === 'yyyy-mm-dd' ? calendarDate(n,date1904) : numberText(n,format)) ?? text;
}
// A result for viewing only, which is kept beside its cell, as the cell would show it: =TODAY() in a cell of dates is a date.
export function resultText(value, format, date1904 = false) {
  if (typeof value !== 'number') return typeof value === 'boolean' ? String(value).toUpperCase() : value;
  const kind = timeKind(value,format), text = timeText(value,kind,date1904);
  return text === null ? displayText(String(value),'number',format,date1904) : displayText(text,kind,format);
}
