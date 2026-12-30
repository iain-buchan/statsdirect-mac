// What an entry typed in the worksheet stands for. A date, a time, a percentage, an amount of money, a fraction, 1,234.5 or (5) is that
// value, as in Excel and on Windows, and its cell takes the number format that goes with it, so that it is analysed and saved as a value
// and not as text. An entry that is not recognised stays as it was typed. Tests/verification.md lists where this differs from Windows.
import {numberFormat, percentage, shownAsTime, timeText} from './number-format.mjs';
import {dateSerial, dateText, durationDays, durationText} from './serial.mjs';

export const NUMERIC = /^[+-]?(?:\d+(?:\.\d*)?|\.\d+)(?:[eE][+-]?\d+)?$/;
const LEADING_ZERO = /^[+-]?0\d/;
const isNumeric = text => NUMERIC.test(text) && Number.isFinite(Number(text));
// Digits that a number would lose stay text when typed or pasted, as CSV import keeps them (csv.mjs csvKind): the zeros in front of an
// identifier, and whole numbers beyond the integers a double holds exactly (above 9007199254740991 in size). As numbers the latter would
// be saved and read back as the double's shortest form, so 1000000000000000128 would return as 1000000000000000100, +9007199254740992
// would lose its sign and 1000000000000000000000 would become 1e+21 (reliability audit A6). Decimals and exponents are numbers.
export const keepsDigits = text => LEADING_ZERO.test(text) || /^[+-]?\d+$/.test(text) && !Number.isSafeInteger(Number(text));

// How the Mac's region writes dates, decimals and money, as the application gives it (Sources/WorksheetRegion.swift). Without the
// application it is the browser's region, which has no currency sign and no names of months.
let browser;
const currentRegion = () => globalThis.statsDirectRegion ?? (browser ??= browserRegion());
function browserRegion() {
  const date = new Intl.DateTimeFormat().formatToParts(new Date(2020, 10, 22));
  return {order: date.map(part => part.type[0]).filter(type => 'dmy'.includes(type)).join(''), separator: date.find(part => part.type === 'literal')?.value.trim(),
    decimalComma: Intl.NumberFormat().formatToParts(1.1).find(part => part.type === 'decimal')?.value === ','};
}

const hundredth = number => Number((number / 100).toPrecision(15));
// A number with what can be typed around it: a sign or brackets, a currency sign, a percent sign, separators of thousands. The signs are
// the region's own and the euro's. One made of letters needs a space, so that R1 is still a name where money is in R.
const amounts = new Map();
function amountPattern(currency = '') {
  let pattern = amounts.get(currency);
  if (!pattern) {
    const signs = [...new Set([currency, '€'])].filter(Boolean), quoted = sign => sign.replace(/[\\^$.*+?()[\]{}|]/g, '\\$&');
    const before = signs.map(sign => quoted(sign) + (/\p{L}\.?$/u.test(sign) ? '\\s' : '\\s?')).join('|');
    const after = signs.map(sign => (/^\p{L}/u.test(sign) ? '\\s' : '\\s?') + quoted(sign)).join('|');
    amounts.set(currency, pattern = new RegExp(`^([+-]?)(%?)(?:(${before})([+-]?))?([\\d.,]+(?:e[+-]?\\d+)?)(?:\\s?(%))?(${after})?$`, 'i'));
  }
  return pattern;
}
function readAmount(text, region) {
  const brackets = /^\((.+)\)$/.exec(text), m = amountPattern(region.currency).exec(brackets ? brackets[1].trim() : text);
  if (!m) return;
  const [, sign, percentBefore, before, inner, written, percentAfter, after] = m, percent = !!(percentBefore || percentAfter);
  if (brackets && (sign || inner) || sign && inner || percentBefore && percentAfter || before && after || percent && (before || after)) return;
  let digits = written;
  // Where the region writes a decimal comma, 3,5, 1.234,5 and 1.234.567 are numbers and 1,234 is 1.234. The worksheet itself writes a
  // decimal point, so 1.234 is 1.234 in every region.
  if (region.decimalComma && /^(?:(?:\d+|[1-9]\d{0,2}(?:\.\d{3})+),\d+|[1-9]\d{0,2}(?:\.\d{3}){2,})$/.test(digits)) digits = digits.replaceAll('.', '').replace(',', '.');
  else if (/^[1-9]\d{0,2}(?:,\d{3})+(?:\.\d*)?$/.test(digits)) digits = digits.replaceAll(',', '');
  if (!isNumeric(digits) || !percent && keepsDigits(digits)) return;
  return {value: Number(digits) * (brackets || sign === '-' || inner === '-' ? -1 : 1), percent, currency: (before ?? after)?.trim(), after: !!after,
    brackets: !!brackets, separated: written !== digits, grouped: written.length > digits.length, decimals: /\.\d/.test(digits), power: /e/i.test(digits)};
}
// Excel's formats for money, with the sign where it was typed.
function money({currency, after, decimals}) {
  const sign = '"' + currency + '"', amount = '#,##0' + (decimals ? '.00' : '');
  return after ? `${amount}\\ ${sign};[Red]\\-${amount}\\ ${sign}` : `${sign}${amount}_);[Red]\\(${sign}${amount}\\)`;
}

const MONTHS = ['january','february','march','april','may','june','july','august','september','october','november','december'];
function monthOf(name, region) {
  const word = name.toLowerCase().replace(/\.$/, '');
  const month = word === 'sept' ? 8 : MONTHS.findIndex(month => word === month || word === month.slice(0, 3));
  return (month < 0 ? (region.months ?? []).indexOf(word) % 12 : month) + 1;
}
// Two-figure years as Help says: 00 to 29 are 2000 to 2029 and the others are 19XX.
const fullYear = digits => Number(digits) + (digits.length > 2 ? 0 : Number(digits) < 30 ? 2000 : 1900);
const NUMBERS = /^(\d{1,4})\s*([/.-])\s*(\d{1,2})\s*\2\s*(\d{1,4})$/, NO_YEAR = /^(\d{1,2})\s*([/.-])\s*(\d{1,2})\2?$/, NO_DAY = /^(\d{1,2})\s*[/-]\s*((?:19|20)\d\d)$/;
const DAY_FIRST = /^(\d{1,2})\.?[ /-]+(\p{L}{3,}\.?)(?:[ ,/-]+(\d{4}|\d{2}))?$/u, MONTH_FIRST = /^(\p{L}{3,}\.?)[ ,/-]+(\d{4}|\d{1,2})(?:[ ,/-]+(\d{4}|\d{2}))?$/u;
// The day that an entry names, as [year, month, day, format], and the same entry read in another way where the first reading is no day.
// Without a year the parts are in the region's order, as in Excel and on Windows from 5.4.24: 5/6 is 5 June where the day is written first.
// There 5/13, which is no such day, is May 2013, and Jun-20 is June 2020. Letters that touch digits are no date: SEPT2 and MARCH1 are genes.
function readDays(text, region, today) {
  const thisYear = String(today.getFullYear());
  let m = NO_YEAR.exec(text);
  if (m) {
    const [, a, sign, b] = m;
    // 5.6 is a number everywhere, so where dates are written with points a day and a month end with one: 5.6.
    if (sign === '.' && (region.separator !== '.' || !text.endsWith('.'))) return [];
    if (region.order !== 'dmy') return [[thisYear, a, b, 'd-mmm']];
    return [[thisYear, b, a, 'd-mmm'], ...(Number(b) > 12 ? [[b, a, 1, 'mmm-yy']] : [])];
  }
  if ((m = NO_DAY.exec(text))) return [[m[2], m[1], 1, 'mmm-yy']];
  if ((m = NUMBERS.exec(text))) {
    const [, a, sign, b, c] = m;
    if (sign === '.' && region.separator !== '.') return [];
    if (a.length > 2) return a.length === 4 && c.length < 3 ? [[a, b, c, 'mm-dd-yy']] : [];
    if (c.length === 3 || region.order === 'ymd' && c.length === 4) return [];
    return [region.order === 'dmy' ? [c, b, a, 'mm-dd-yy'] : region.order === 'mdy' ? [c, a, b, 'mm-dd-yy'] : [a, b, c, 'mm-dd-yy']];
  }
  if ((m = DAY_FIRST.exec(text))) return [[m[3] ?? thisYear, monthOf(m[2], region), m[1], m[3] ? 'd-mmm-yy' : 'd-mmm']];
  if ((m = MONTH_FIRST.exec(text))) {
    const month = monthOf(m[1], region), [, , number, year] = m;
    if (number.length === 4) return year ? [] : [[number, month, 1, 'mmm-yy']];
    if (year) return [[year, month, number, 'd-mmm-yy']];
    return [...(region.order === 'dmy' ? [] : [[thisYear, month, number, 'd-mmm']]), [number, month, 1, 'mmm-yy']];
  }
  return [];
}
function readClock(text, region) {
  const m = /^(\d{1,4}):(\d{1,2})(?::(\d{1,2})(?:([.,])(\d{1,3}))?)?(?: ?([ap])\.?m\.?)?$/i.exec(text) ?? /^(\d{1,2})()()()() ([ap])\.?m\.?$/i.exec(text);
  if (!m || m[4] === ',' && !region.decimalComma) return;
  const [hour, minute, second] = m.slice(1, 4).map(part => Number(part || 0)), half = m[6]?.toLowerCase();
  if (minute > 59 || second > 59 || half && hour > 12) return;
  const hours = half ? hour % 12 + (half === 'p' ? 12 : 0) : hour;
  return {ms: ((hours * 60 + minute) * 60 + second) * 1000 + Number((m[5] || '').padEnd(3, '0')),
    format: hours > 23 ? '[h]:mm:ss' : m[5] ? 'mm:ss.0' : 'h:mm' + (m[3] ? ':ss' : '') + (half ? ' AM/PM' : '')};
}
function readMoment(text, region, date1904, today) {
  const clock = readClock(text, region);
  if (clock) return {text: durationText(clock.ms), kind: 'timespan', format: clock.format};
  // The time of day is after the date or before it.
  const after = /^(.*\S) +(\d{1,2}:.*)$/.exec(text), before = !after && /^(\d{1,2}:\S*(?: ?[ap]\.?m\.?)?) +(\S.*)$/i.exec(text);
  const [date, hour] = after ? [after[1], after[2]] : before ? [before[2], before[1]] : [text];
  const time = hour && readClock(hour, region);
  if (hour && !(time?.ms < 86_400_000)) return;
  for (const [year, month, day, format] of readDays(date, region, today)) {
    const moment = dateText(fullYear(String(year)), month, day, time?.ms);
    if (dateSerial(moment, date1904) !== null) return {text: moment, kind: 'datetime', format: time ? 'm/d/yy h:mm' : format};
  }
}

// A date, a time or both typed in a form, in the way the engine reads them in every region: 2026-03-01, 10:00:00 or the two. It is read as in
// the worksheet. What is not recognised here goes as it was typed, and the engine reads it or refuses it.
export function dateEntry(text, {region = currentRegion(), today = new Date()} = {}) {
  const moment = readMoment(String(text).trim(), region, false, today);
  return moment && (moment.kind === 'datetime' || durationDays(moment.text) < 1) ? moment.text : text;
}

// As in Excel, a cell in a plain number format keeps it whatever is typed, and so does a cell that shows the same kind of value. A
// percentage, money, a date and a time bring their own format to any other cell, and a number with thousands, an exponent or a fraction
// to a cell of dates or times.
const FIRM = new Set(['percent', 'currency', 'date', 'time']);
function takes(cell, format) {
  const {kind} = numberFormat(format);
  return cell === 'general' || cell !== 'number' && cell !== kind && (FIRM.has(kind) || cell === 'date' || cell === 'time');
}
// {text, kind, format} of an entry typed in a cell with this number format, `format` only where the cell changes to it, and `number` where a
// number is a date. Undefined for a plain
// number and for text, which the store reads as before. Text that is pasted is read as if it had been typed, as on Windows, except that a
// number among percentages is the number itself: only the editor adds the sign.
export function readEntry(text, cellFormat, {region = currentRegion(), date1904 = false, today = new Date(), pasted = false} = {}) {
  if (text[0] === "'" && text.length > 1) return {text: text.slice(1), kind: 'text'};
  const written = text.trim(), cell = numberFormat(cellFormat).kind, percent = !pasted && percentage(cellFormat);
  if (!written || cell === 'text') return;
  if (/^(?:true|false)$/i.test(written)) return {text: written.toUpperCase(), kind: 'boolean'};
  const number = (value, format) => ({text: String(value), kind: 'number', ...(format && takes(cell, format) ? {format} : {})});
  const read = readAmount(written, region);
  if (read) {
    const {value, currency, decimals} = read;
    // A plain number typed where the worksheet shows percentages is that percentage too: 6 is 6% and 0.4 is 0.4%.
    if (read.percent || percent && !currency) return number(hundredth(value), decimals ? '0.00%' : '0%');
    if (currency) return number(value, money(read));
    if (read.power) return number(value, '0.00E+00');
    if (read.grouped) return number(value, decimals ? '#,##0.00' : '#,##0');
    // A plain number typed over a date or a time is that number and no date, so the cell no longer shows dates. Among dates of the form
    // 2026-03-01, as the worksheet writes them, it is the day with that number.
    if (shownAsTime(value, cellFormat)) {
      const day = cellFormat === 'yyyy-mm-dd' ? timeText(value, 'datetime', date1904) : null;
      return day ? {text: day.replace(/ 00:00:00$/, ''), kind: 'datetime', number: value} :
        {text: read.brackets || read.separated ? String(value) : written, kind: 'number', format: 'General'};
    }
    return read.brackets || read.separated ? number(value) : undefined;
  }
  // 1/2 alone is a date, except in a cell that shows numbers or percentages.
  const m = /^([+-]?)(?:(\d+) +)?(\d{1,3})\/(\d{1,3})$/.exec(written);
  if (m && Number(m[4]) && (m[2] ? Number.isSafeInteger(Number(m[2])) : cell === 'number' || cell === 'fraction' || cell === 'percent')) {
    const value = (Number(m[2] ?? 0) + Number(m[3]) / Number(m[4])) * (m[1] === '-' ? -1 : 1), figures = '?'.repeat(Math.max(m[3].length, m[4].length));
    return percent ? number(hundredth(value)) : number(value, '# ' + figures + '/' + figures);
  }
  const moment = readMoment(written, region, date1904, today);
  if (!moment) return;
  if (cell === 'number') return number(moment.kind === 'datetime' ? dateSerial(moment.text, date1904) : durationDays(moment.text));
  const {format, ...value} = moment;
  return takes(cell, format) ? moment : value;
}
// The sign that an editor adds to a number typed where the worksheet shows percentages.
export function percentTyped(text, format, region = currentRegion()) {
  const read = percentage(format) && readAmount(text.trim(), region);
  return !!read && !read.percent && !read.currency;
}
// The number that pasted text is in the way its cell shows numbers: 6% among percentages, 1,234.5 where thousands are grouped, £5 among
// amounts of money. As text it would look like the numbers around it, and an analysis would refuse the column. One pasted without the
// sign is the number itself.
export function pastedNumber(text, format, region = currentRegion()) {
  const cell = numberFormat(format), read = cell.parts && readAmount(text.trim(), region);
  if (!read || read.power || read.brackets && cell.kind !== 'currency') return;
  if (percentage(format)) return read.percent ? hundredth(read.value) : undefined;
  if (read.percent || read.currency && !(cell.kind === 'currency' && format.includes(read.currency))) return;
  if (read.currency || cell.grouped && read.separated) return read.value;
}
// 1-2, 1/2 and 1:40 are often labels, such as an age band or a titre. What the worksheet says when it has read one as a date or a time.
export function readingNote(text, kind, shown) {
  const written = text.trim();
  if (kind !== 'datetime' && kind !== 'timespan' || !/^\d+[-/:]\d+$/.test(written)) return;
  return `${written} became the ${kind === 'datetime' ? 'date' : 'time'} ${shown}. To keep it as text, type an apostrophe first: '${written}`;
}
