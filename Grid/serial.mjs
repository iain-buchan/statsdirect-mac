// Dates, times and durations as the worksheet holds them, as text, and their serial numbers in Excel.
const DAY = 86_400_000;
const DATE = /^(\d{4})-(\d\d)-(\d\d)(?:[ T](\d\d):(\d\d)(?::(\d\d)(?:\.(\d{1,7})\d*)?)?)?Z?$/;
const DURATION = /^(-)?(?:(\d+)\.)?(\d+):([0-5]\d):([0-5]\d)(?:\.(\d{1,7}))?$/;
// Milliseconds from the digits after the decimal point of the seconds.
const fraction = digits => digits ? Number(digits.padEnd(7, '0')) / 10_000 : 0;

// The serial number of the grid's date text, the inverse of what the workbook loader did (WorkbookIO.cs, TryDateSerial): days
// from the first day of the workbook's date system, with Excel's own 29 February 1900. Null for a date before that first day,
// which Excel cannot hold as a date and the grid saves as text.
export function dateSerial(text, date1904 = false) {
  const m = DATE.exec(text);
  if (!m) return null;
  const [year, month, day, hour, minute, second] = m.slice(1, 7).map(part => Number(part ?? 0));
  const leapDay = !date1904 && year === 1900 && month === 2 && day === 29;
  const midnight = leapDay ? Date.UTC(1900, 2, 1) : Date.UTC(year, month - 1, day), read = new Date(midnight);
  if (year < 1899 || hour > 23 || minute > 59 || second > 59) return null;
  if (!leapDay && (read.getUTCFullYear() !== year || read.getUTCMonth() !== month - 1 || read.getUTCDate() !== day)) return null;
  const clock = ((hour * 60 + minute) * 60 + second) * 1000 + Math.trunc(fraction(m[7])), ms = midnight - Date.UTC(1899, 11, 30) + clock;
  // Whole days are taken off before the division: 4.52 less 1 would not be the number nearest to 3.52.
  const serial = (ms - (date1904 ? 1462 : leapDay || ms < 61 * DAY ? 1 : 0) * DAY) / DAY;
  return serial >= (date1904 ? 0 : 1) ? serial : null;
}
// The days of a duration or a time of day, [-][d.]hh:mm:ss[.fffffff]. After a number of days there are no more than 23 hours.
export function durationDays(text) {
  const m = DURATION.exec(text);
  if (!m || (m[2] !== undefined && Number(m[3]) > 23)) return null;
  const [days, hours, minutes, seconds] = m.slice(2, 6).map(part => Number(part ?? 0));
  const value = (days * DAY + ((hours * 60 + minutes) * 60 + seconds) * 1000 + fraction(m[6])) / DAY;
  return m[1] ? -value : value;
}
const two = n => String(n).padStart(2, '0');
// The worksheet's text for a date, with its time if there is one, and for a time of day or a duration (WorkbookIO.cs, DateText and
// ClockText). Milliseconds count from midnight.
const clock = ms => {
  const second = Math.floor(ms / 1000);
  return [Math.floor(second / 3600), Math.floor(second / 60) % 60, second % 60].map(two).join(':');
};
export function dateText(year, month, day, ms) {
  const date = String(year).padStart(4, '0') + '-' + two(month) + '-' + two(day), part = ms % 1000;
  if (ms === undefined) return date;
  return date + ' ' + clock(ms) + (part ? ('.' + String(part).padStart(3, '0')).replace(/0+$/, '') : '');
}
export function durationText(ms) {
  const days = Math.floor(ms / DAY), rest = ms % DAY, part = rest % 1000;
  return (days ? days + '.' : '') + clock(rest) + (part ? '.' + String(part).padStart(3, '0') + '0000' : '');
}
// How the worksheet shows a duration: 25:30:00 for 1.01:30:00, as Excel does, and no zeros at the end of a second's fraction.
export function shownDuration(text) {
  const m = DURATION.exec(text);
  if (!m) return text;
  const digits = (m[6] ?? '').replace(/0+$/, '');
  return (m[1] ?? '') + String(Number(m[2] ?? 0) * 24 + Number(m[3])).padStart(2, '0') + ':' + m[4] + ':' + m[5] + (digits ? '.' + digits : '');
}
