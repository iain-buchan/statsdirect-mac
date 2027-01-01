#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace StatsDirect.Formulas;

/// <summary>Excel's day numbers: day 1 is 1 January 1900, and there is a 29 February 1900 that never was.</summary>
public static class DateSerial
{
    static readonly DateTime Origin = new(1899, 12, 30);
    /// <summary>31 December 9999.</summary>
    public const double Last = 2958465;

    public static double FromDate(DateTime date)
    {
        double serial = (date - Origin).TotalDays;
        // Before 1 March 1900 Excel's count is one behind, because of the day that never was.
        return serial < 61 ? serial - 1 : serial;
    }

    /// <summary>Half a second as a part of a day.</summary>
    public const double HalfSecond = 0.5 / 86400;

    /// <summary>The day of a moment. Excel rounds the moment to the second first: 0.4 seconds before midnight it is the next day.</summary>
    public static double DayOf(double moment) => Math.Floor(moment + HalfSecond);

    /// <summary>
    /// The day number of a year, month and day. Months and days may run over: month 14 is February of the next year. As
    /// in Excel each is rounded down (-0.5 is -1), there is no month beyond 32766 or before -32767, and every day that
    /// 16 bits do not hold, too large or too small, is day 32767.
    /// </summary>
    public static bool FromParts(double year, double month, double day, out double serial)
    {
        serial = 0;
        double down = Value.Down(year), monthDown = Value.Down(month), dayDown = Value.Down(day);
        if (!(down >= 0 && down <= 9999 && monthDown >= -32767 && monthDown <= 32766)) return false;
        long y = (long)down, m = (long)monthDown, d = dayDown is >= -32768 and <= 32767 ? (long)dayDown : 32767;
        if (y < 1900) y += 1900;
        long months = y * 12 + (m - 1);
        y = Math.DivRem(months, 12, out long rest);
        if (rest < 0) { rest += 12; y--; }
        if (y < 1900 || y > 9999) return false;
        // The first of the month on Excel's calendar, then the days on from it: DATE(1900, 1, 60) is its 29 February.
        double first = (new DateTime((int)y, (int)rest + 1, 1) - Origin).TotalDays;
        if (y == 1900 && rest < 2) first -= 1;
        serial = first + d - 1;
        return serial >= 0 && serial <= Last;
    }

    /// <summary>The year, month and day of a day number, rounded down. Day 60 is Excel's 29 February 1900 and day 0 its "0 January 1900".</summary>
    public static bool ToParts(double serial, out int year, out int month, out int day)
    {
        year = month = day = 0;
        if (!(serial >= 0)) return false;
        double whole = Math.Floor(serial);
        if (!(whole <= Last)) return false;
        if (whole == 60) { year = 1900; month = 2; day = 29; return true; }
        if (whole == 0) { year = 1900; month = 1; day = 0; return true; }
        var date = Origin.AddDays(whole < 60 ? whole + 1 : whole);
        year = date.Year; month = date.Month; day = date.Day;
        return true;
    }

    public static int DaysInMonth(int year, int month) => year == 1900 && month == 2 ? 29 : DateTime.DaysInMonth(year, month);

    const double MillisecondsInDay = 86_400_000;

    static bool Digits(ReadOnlySpan<char> text, out int value)
    {
        value = 0;
        if (text.IsEmpty) return false;
        foreach (char c in text)
        {
            if (c < '0' || c > '9') return false;
            value = value * 10 + (c - '0');
        }
        return true;
    }

    /// <summary>The milliseconds that the digits after a second's decimal point stand for: "25" is 250. Seven digits count.</summary>
    static double FractionMilliseconds(ReadOnlySpan<char> digits)
    {
        long value = 0;
        for (int i = 0; i < 7; i++) value = value * 10 + (i < digits.Length ? digits[i] - '0' : 0);
        return value / 10_000.0;
    }

    /// <summary>
    /// The day number of a date as the worksheet holds it, in text: "2026-01-05", "2026-01-05 10:30" or
    /// "2026-01-05 10:30:15.25". It undoes what the workbook reader did to a number that Excel shows as a date, and is
    /// the worksheet page's own reading (Grid/serial.mjs, dateSerial), to the last bit. False for text that is not such
    /// a date, and for a date before the first day of the workbook's calendar, which Excel cannot hold as a date.
    /// </summary>
    public static bool TryFromSheetText(ReadOnlySpan<char> text, bool date1904, out double serial)
    {
        serial = 0;
        if (text.Length < 10 || text[4] != '-' || text[7] != '-') return false;
        if (!Digits(text[..4], out int year) || !Digits(text.Slice(5, 2), out int month) || !Digits(text.Slice(8, 2), out int day)) return false;
        int hour = 0, minute = 0, second = 0, at = 10;
        double milliseconds = 0;
        if (at < text.Length && text[at] != 'Z')
        {
            if ((text[at] != ' ' && text[at] != 'T') || text.Length < at + 6 || text[at + 3] != ':') return false;
            if (!Digits(text.Slice(at + 1, 2), out hour) || !Digits(text.Slice(at + 4, 2), out minute)) return false;
            at += 6;
            if (at < text.Length && text[at] == ':')
            {
                if (text.Length < at + 3 || !Digits(text.Slice(at + 1, 2), out second)) return false;
                at += 3;
                if (at < text.Length && text[at] == '.')
                {
                    int first = ++at;
                    while (at < text.Length && text[at] >= '0' && text[at] <= '9') at++;
                    if (at == first) return false;
                    milliseconds = Math.Truncate(FractionMilliseconds(text[first..at]));
                }
            }
        }
        if (at < text.Length && text[at] == 'Z') at++;
        if (at != text.Length) return false;
        bool leapDay = !date1904 && year == 1900 && month == 2 && day == 29;
        if (year < 1899 || hour > 23 || minute > 59 || second > 59) return false;
        double days;
        if (leapDay) days = 61;     // Excel's 29 February 1900 stands where 1 March 1900 does; one is taken off below
        else
        {
            if (month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month)) return false;
            days = (new DateTime(year, month, day) - Origin).Days;
        }
        double clock = ((hour * 60 + minute) * 60 + second) * 1000 + milliseconds;
        // Whole days are taken off before the division: 4.52 less 1 would not be the number nearest to 3.52.
        if (date1904) days -= 1462;
        else if (days < 61 || leapDay) days--;
        serial = (days * MillisecondsInDay + clock) / MillisecondsInDay;
        return serial >= (date1904 ? 0 : 1);
    }

    /// <summary>
    /// The days of a time of day or a duration as the worksheet holds it, in text: "10:30:00", "25:30:00.5",
    /// "1.01:30:00" for a day and an hour and a half, "-00:00:01". The page's own reading (Grid/serial.mjs, durationDays).
    /// </summary>
    public static bool TryDurationDays(ReadOnlySpan<char> text, out double days)
    {
        days = 0;
        bool negative = text.Length > 0 && text[0] == '-';
        if (negative) text = text[1..];
        int at = 0;
        while (at < text.Length && text[at] >= '0' && text[at] <= '9') at++;
        if (at == 0 || at == text.Length) return false;
        double wholeDays = 0;
        bool counted = text[at] == '.';      // after a number of days there are no more than 23 hours
        if (counted)
        {
            wholeDays = double.Parse(text[..at], NumberStyles.None, CultureInfo.InvariantCulture);
            text = text[(at + 1)..];
            at = 0;
            while (at < text.Length && text[at] >= '0' && text[at] <= '9') at++;
            if (at == 0 || at == text.Length) return false;
        }
        if (text[at] != ':') return false;
        double hours = double.Parse(text[..at], NumberStyles.None, CultureInfo.InvariantCulture);
        text = text[(at + 1)..];
        // mm:ss, each from 00 to 59, then perhaps a decimal point and one to seven digits
        if (text.Length < 5 || text[2] != ':' || !Digits(text[..2], out int minutes) || !Digits(text.Slice(3, 2), out int seconds)) return false;
        if (minutes > 59 || seconds > 59 || (counted && hours > 23)) return false;
        double fraction = 0;
        if (text.Length > 5)
        {
            var digits = text[6..];
            if (text[5] != '.' || digits.Length is 0 or > 7 || !Digits(digits, out _)) return false;
            fraction = FractionMilliseconds(digits);
        }
        double value = (wholeDays * MillisecondsInDay + ((hours * 60 + minutes) * 60 + seconds) * 1000 + fraction) / MillisecondsInDay;
        days = negative ? -value : value;
        return true;
    }
}

internal static partial class FunctionTable
{
    static bool ToNum(in Value v, out double x, out Value error)
    {
        if (v.IsError) { x = 0; error = v; return false; }
        if (v.TryNumber(out x)) { error = default; return true; }
        error = Value.NotANumber(v);
        return false;
    }

    /// <summary>
    /// The date, the time of day or both that a text holds, for DATEVALUE and TIMEVALUE, and nothing to give back; or what to
    /// give back: #VALUE! for all else, a number and a text that is one included, and "not calculated" where the region is not
    /// known or the text names no year.
    /// </summary>
    static Value DateText(in Value v, out double number)
    {
        number = 0;
        if (v.IsError) return v;
        if (!v.IsText || v.IsLong) return VALUE;
        if (Region.Here is { } region)
        {
            var read = region.ReadDate(v.Text, out number);
            if (read == Region.Reading.Date) return Value.Empty;
            if (read == Region.Reading.None) return VALUE;
        }
        else
        {
            if (Value.IsoDate(v.Text, out number) == Value.Written.Date) return Value.Empty;
            // "12.1979" is a month in some regions.
            if (!Value.TryParseNumber(v.Text, out _)) return Value.NotANumber(v);
            if (!v.Text.Contains('.')) return VALUE;
        }
        Value.Doubts++;
        return Value.Err(ErrorCode.Unsupported);
    }

    static bool ToText(in Value v, out string s, out Value error)
    {
        if (v.IsError) { s = ""; error = v; return false; }
        s = v.ToString();
        error = default;
        return true;
    }

    /// <summary>
    /// A function of single values. Given ranges or arrays it answers for each element, a single value, row or column
    /// being repeated to fit. An argument left out arrives as an empty value.
    /// </summary>
    static Fn Each(Func<Value[], Value> f) => EachOf((v, _) => f(v));

    /// <summary>
    /// As Each; the function is handed the call too, to tell an argument left out between commas from an empty cell
    /// (Omitted). With <paramref name="firstOfMany"/> a function that answers single values with several (a row of
    /// matches) gives the first of them for each element of an array: an array holds no arrays. In the arguments of
    /// <paramref name="full"/> (BitOf) an empty element of an array is #VALUE!, where an empty cell is nothing given.
    /// </summary>
    static Fn EachOf(Func<Value[], FuncNode, Value> f, bool firstOfMany = false, int full = 0) => OfSingleValues((ctx, call) =>
    {
        var args = call.Args;
        var values = new Value[args.Length];
        bool arrays = false;
        for (int i = 0; i < args.Length; i++)
        {
            values[i] = ctx.OneOf(args[i]);
            if (ctx.Blocked) return Value.Empty;
            if (values[i].Kind >= ValueKind.Range) arrays = true;
        }
        if (!arrays) return ctx.Shifted(call.Def, f(values, call), values);
        var parts = new ArrayValue?[args.Length];
        int rows = 1, cols = 1;
        for (int i = 0; i < args.Length; i++)
        {
            if (values[i].Kind < ValueKind.Range) continue;
            var part = parts[i] = ctx.ToArray(values[i]);
            rows = Math.Max(rows, part.Rows);
            cols = Math.Max(cols, part.Cols);
        }
        var result = new ArrayValue(rows, cols);
        var one = new Value[args.Length];
        for (int r = 0, k = 0; r < rows; r++)
            for (int c = 0; c < cols; c++, k++)
            {
                for (int i = 0; i < one.Length; i++)
                {
                    one[i] = Pick(parts[i], values[i], r, c);
                    if (one[i].IsEmpty && parts[i] != null && (full >> BitOf(i) & 1) != 0) one[i] = VALUE;
                }
                ctx.Tick();
                Value item = ctx.Shifted(call.Def, f(one, call), one);
                if (firstOfMany && item.Kind == ValueKind.Array) item = item.AsArray.Get(0);
                if (item.Kind == ValueKind.Text && Made(one, item.Text!)) ctx.Holding.Take(Holding.Of(item.Text!));
                if (item.Error == ErrorCode.Unsupported) { ctx.TaintedByFunction = true; ctx.NotCalculated = true; }
                result.Set(k, item);
            }
        result.DetectNumbers();
        return Value.Arr(result);
    });

    /// <summary>Whether a text is the function's own work; one that it was given and hands on is held already.</summary>
    static bool Made(Value[] given, string text)
    {
        foreach (var v in given)
            if (v.Kind == ValueKind.Text && ReferenceEquals(v.Text, text)) return false;
        return true;
    }

    static bool Given(Value[] v, int i) => i < v.Length && !v[i].IsEmpty;

    /// <summary>The argument is not there at all, or was left out between commas: the function's own default applies. (An empty cell is another matter.)</summary>
    static bool Omitted(Value[] v, FuncNode call, int i) => i >= v.Length || call.Args[i] is MissingNode;

    /// <summary>The key by which UNIQUE, GROUPBY and PIVOTBY tell texts apart (TextOrder.SameKey).</summary>
    static string KeyOfText(string s)
    {
        if (TextOrder.HoldsPassedOver(s)) Value.Unsure++;
        return TextOrder.SameKey(s);
    }

    /// <summary>Two values that have one key here (KeyOfText): where Excel for Windows tells the two texts apart, the formula's result is for viewing only.</summary>
    static void SameKeyInDoubt(in Value a, in Value b)
    {
        if (a.IsText && b.IsText && TextOrder.ApartOnWindows(a.Text, b.Text)) Value.Unsure++;
    }

    static string Proper(string s)
    {
        var text = new StringBuilder(s.Length);
        bool start = true;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            text.Append(start ? CapitalLetter(c == 'İ' ? 'i' : c) : LowerLetter(s, i));
            start = !char.IsLetter(c);
        }
        return text.ToString();
    }

    /// <summary>
    /// A letter's capital as UPPER and PROPER write it: each letter's own, by Unicode's table of single letters. .NET
    /// leaves the Turkish dotless ı alone, which that table makes I; Excel leaves the micro sign alone, and takes the
    /// accent off ΐ and ΰ.
    /// </summary>
    static char CapitalLetter(char c)
    {
        if (c < 128) return char.ToUpperInvariant(c);
        return c switch { 'ı' => 'I', '\u00B5' => c, 'ΐ' => 'Ϊ', 'ΰ' => 'Ϋ', _ => char.ToUpperInvariant(c) };
    }

    /// <summary>
    /// The text, for UPPER, LOWER and PROPER. Excel for Mac was asked for all 2,795 letters that have a capital or a small
    /// letter: it does as is done here for Latin, Greek, Cyrillic and Armenian letters, and has no capitals for the
    /// rest (late additions to those, archaic Greek, other writing). There the result is for viewing only.
    /// </summary>
    static string CaseKnown(string s)
    {
        if (Ascii.IsValid(s)) return s;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c < '\u023f' ? c != 'ſ' : c is >= '\u0241' and <= '\u024f' or >= '\u0386' and <= '\u03ce' or >= '\u0400' and <= '\u0513' or
                >= '\u0531' and <= '\u0587' or >= '\u1e00' and <= '\u1e9a' or >= '\u1e9e' and <= '\u1ef9') continue;
            bool hasCase = char.IsHighSurrogate(c) ? CharUnicodeInfo.GetUnicodeCategory(s, i) is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
                : !char.IsSurrogate(c) && (char.ToUpperInvariant(c) != c || char.ToLowerInvariant(c) != c);
            if (!hasCase) continue;
            Value.Unsure++;
            break;
        }
        return s;
    }

    /// <summary>
    /// The capitals of the small Greek letters with an accent, as UPPER writes them in Excel for Mac: without it. PROPER
    /// keeps it. No other Excel was asked, so the result is for viewing only.
    /// </summary>
    static string WithoutAccents(string upper, string s)
    {
        if (s.AsSpan().IndexOfAny("άέήίόύώ") < 0) return upper;
        Value.Unsure++;
        return string.Create(s.Length, (upper, s), static (to, from) =>
        {
            for (int i = 0; i < to.Length; i++)
                to[i] = from.s[i] switch { 'ά' => 'Α', 'έ' => 'Ε', 'ή' => 'Η', 'ί' => 'Ι', 'ό' => 'Ο', 'ύ' => 'Υ', 'ώ' => 'Ω', _ => from.upper[i] };
        });
    }

    static string Upper(string s)
    {
        if (Ascii.IsValid(s)) return s.ToUpperInvariant();
        return string.Create(s.Length, s, static (to, from) =>
        {
            // Letters beyond the first 65,536 come as two halves, and .NET maps those as a pair only.
            from.ToUpperInvariant().CopyTo(to);
            for (int i = 0; i < from.Length; i++)
                if (from[i] is 'ı' or '\u00B5' or 'ΐ' or 'ΰ') to[i] = CapitalLetter(from[i]);
        });
    }

    /// <summary>
    /// A letter's small letter as LOWER and PROPER write it: each letter's own, by Unicode's table of single letters;
    /// the Turkish capital İ gives a plain i; the capital ẞ stays as it is. A capital sigma before a letter, a digit or an
    /// accent of its own gives σ, and before anything else, at the end or alone ς.
    /// </summary>
    static char LowerLetter(string s, int i)
    {
        char c = s[i];
        if (c < 128) return char.ToLowerInvariant(c);
        if (c == 'İ') return 'i';
        if (c == 'ẞ') return c;
        if (c != 'Σ') return char.ToLowerInvariant(c);
        return i + 1 < s.Length && (char.IsLetterOrDigit(s[i + 1]) || char.GetUnicodeCategory(s[i + 1]) is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark) ? 'σ' : 'ς';
    }

    static string Lower(string s)
    {
        if (Ascii.IsValid(s)) return s.ToLowerInvariant();
        return string.Create(s.Length, s, static (to, from) =>
        {
            // Letters beyond the first 65,536 come as two halves, and .NET maps those as a pair only.
            from.ToLowerInvariant().CopyTo(to);
            for (int i = 0; i < from.Length; i++)
                if (from[i] is 'İ' or 'ẞ' or 'Σ') to[i] = LowerLetter(from, i);
        });
    }

    /// <summary>Excel's TRIM: no spaces at either end, and one space where there was a run of them. Only the plain space counts.</summary>
    static string TrimSpaces(string s)
    {
        var text = new StringBuilder(s.Length);
        bool pending = false;
        foreach (char c in s)
        {
            if (c == ' ') { pending = text.Length > 0; continue; }
            if (pending) { text.Append(' '); pending = false; }
            text.Append(c);
        }
        return text.ToString();
    }

    /// <summary>Joins what the arguments hold, ranges and arrays read row by row.</summary>
    static Value Join(EvalContext ctx, FuncNode call, int from, string[] delimiters, bool skipEmpty)
    {
        var text = new StringBuilder();
        int turn = 0;
        bool any = false, tooLong = false;
        for (int i = from; i < call.Args.Length; i++)
        {
            var array = ctx.ArrayArg(call.Args[i]);
            if (array == null) return Value.Empty;
            for (int k = 0; k < array.Count; k++)
            {
                Value v = array.Get(k);
                if (v.IsError) return v;
                // Past Excel's 32,767 characters nothing more is joined on: a million long cells would be gigabytes.
                // Only an error among the rest can still change the answer.
                if (tooLong) continue;
                string s = v.ToString();
                if (skipEmpty && s.Length == 0) continue;
                if (any) { text.Append(delimiters[turn]); turn = (turn + 1) % delimiters.Length; }
                text.Append(s);
                any = true;
                tooLong = text.Length > Value.MostText;
            }
        }
        return tooLong ? Value.Err(ErrorCode.Calc) : Value.Str(text.ToString());
    }

    /// <summary>
    /// The place of a text in another for SEARCH, from <paramref name="start"/> on; -1 when it is not there. Where Excel for
    /// Windows can find another place, a new match or no match, count the uncertainty in Value.Unsure.
    /// </summary>
    static int SearchFrom(string find, string within, int start)
    {
        int at = SearchFrom(find, within, start, onWindows: false);
        string? pattern = TextOrder.OrderedMarks(find), source = TextOrder.OrderedMarks(within);
        if ((pattern != null || source != null || TextOrder.HoldsApart(find) || TextOrder.HoldsApart(within))
            && SearchFrom(pattern ?? find, source ?? within, start, onWindows: true) != at) Value.Unsure++;
        return at;
    }

    static int SearchFrom(string find, string within, int start, bool onWindows)
    {
        // A ~ at the end, which stands before nothing, is dropped.
        if (Criterion.EndsInMark(find)) find = find[..^1];
        if (find.AsSpan().IndexOfAny('*', '?', '~') < 0)
        {
            if (TextOrder.IsPlain(find) && TextOrder.IsPlain(within)) return within.IndexOf(find, start, StringComparison.OrdinalIgnoreCase);
            for (int i = start; i + find.Length <= within.Length; i++)
            {
                int k = 0;
                while (k < find.Length && TextOrder.SameLetter(find[k], within[i + k], onWindows)) k++;
                if (k == find.Length) return i;
            }
            return -1;
        }
        string pattern = find + "*";
        // What stands before the first * decides where a match may begin. Where that part fits and the rest is not
        // found after it, the rest is not found after any later place either, for there is less text there: the text
        // is read once and not once for every place in it (the check of 9b1c951c, finding 4).
        int star = 0;
        while (star < find.Length && find[star] != '*') star += find[star] == '~' && star + 1 < find.Length ? 2 : 1;
        string? first = star < find.Length ? find[..star] + "*" : null;
        for (int i = start; i <= within.Length; i++)
        {
            if (first != null && !Criterion.Fits(first, within.AsSpan(i), onWindows)) continue;
            if (Criterion.Fits(pattern, within.AsSpan(i), onWindows)) return i;
            if (first != null) return -1;
        }
        return -1;
    }

    /// <summary>
    /// TEXT of a number, by the region's marks: Excel reads the codes of a format as the region writes numbers, "0,00" in Germany,
    /// and knows those for days and times by the region's letters. Only the English ones are worked out here.
    /// </summary>
    static Value Shown(double x, string format)
    {
        bool quoted = false, moment = false;
        foreach (char c in format)
            if (c == '"') quoted = !quoted;
            else if (!quoted && char.ToLowerInvariant(c) is 'd' or 'm' or 'y' or 'h' or 's') moment = true;
        if (Region.Here is not { } region) return moment ? Value.Err(ErrorCode.Unsupported) : FormatNumber(x, format);
        bool general = format.Equals("General", StringComparison.OrdinalIgnoreCase);
        if ((moment || general) && !region.EnglishCodes) return Value.Err(ErrorCode.Unsupported);
        if (moment) return FormatMoment(x, format, region);
        string? plain = general ? format : region.InEnglish(format);
        if (plain == null) return Value.Err(ErrorCode.Unsupported);
        Value shown = FormatNumber(x, plain);
        return shown.IsText ? Value.Str(region.AsWritten(shown.Text)) : shown;
    }

    static readonly string[] MonthNames = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
    static readonly string[] DayNames = ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"];

    /// <summary>
    /// TEXT with the codes for days and times: yyyy-mm-dd, d mmm yy, dddd, h:mm AM/PM, [h]:mm. By whole seconds, to which Excel
    /// rounds. Parts of a second, several sections and letters that are no code are not calculated.
    /// </summary>
    static Value FormatMoment(double x, string format, Region region)
    {
        double left = x + DateSerial.HalfSecond, day = Math.Floor(left);
        if (!(x >= 0 && day <= DateSerial.Last) || !DateSerial.ToParts(day, out int y, out int m, out int d)) return VALUE;
        // What the format is made of: a code letter (H and M for hours and minutes that run on, a for AM/PM) and how often it stands there, or text.
        var parts = new List<(char Code, int Count, string Text)>();
        for (int i = 0; i < format.Length;)
        {
            char c = char.ToLowerInvariant(format[i]);
            int from = i;
            if (c is 'y' or 'm' or 'd' or 'h' or 's')
            {
                while (i < format.Length && char.ToLowerInvariant(format[i]) == c) i++;
                parts.Add((c, i - from, ""));
            }
            else if (format.AsSpan(i).StartsWith("am/pm", StringComparison.OrdinalIgnoreCase)) { parts.Add(('a', 1, "")); i += 5; }
            else if (format.AsSpan(i).StartsWith("[h]", StringComparison.OrdinalIgnoreCase)) { parts.Add(('H', 1, "")); i += 3; }
            else if (format.AsSpan(i).StartsWith("[mm]", StringComparison.OrdinalIgnoreCase)) { parts.Add(('M', 2, "")); i += 4; }
            else if (c == '"' && format.IndexOf('"', i + 1) is >= 0 and var end) { parts.Add(('"', 0, format[(i + 1)..end])); i = end + 1; }
            else if (c is ' ' or '/' or '-' or ':' or '.' or ',' || format[i] == 'T') { parts.Add(('"', 0, format[i].ToString())); i++; }
            else return Value.Err(ErrorCode.Unsupported);
        }
        left = (left - day) * 24;
        int hour = (int)left;
        left = (left - hour) * 60;
        int minute = (int)left, second = (int)((left - minute) * 60);
        // Excel writes "am" in the United Kingdom and "AM" in the United States; it was not asked elsewhere.
        bool half = parts.Exists(p => p.Code == 'a');
        if (half && region.MoneyInFront == null) return Value.Err(ErrorCode.Unsupported);
        int shownHour = half ? (hour + 11) % 12 + 1 : hour;
        string weekday = DayNames[(int)((day + 6) % 7)];
        var text = new StringBuilder();
        for (int i = 0; i < parts.Count; i++)
        {
            var (code, count, literal) = parts[i];
            // m is the minutes behind the hours and before the seconds, whatever stands between them.
            if (code == 'm' && count <= 2)
            {
                int before = i - 1, after = i + 1;
                while (before >= 0 && parts[before].Code == '"') before--;
                while (after < parts.Count && parts[after].Code == '"') after++;
                if ((before >= 0 && parts[before].Code is 'h' or 'H') || (after < parts.Count && parts[after].Code == 's')) { text.Append(minute.ToString(count == 1 ? "0" : "00", CultureInfo.InvariantCulture)); continue; }
            }
            switch (code)
            {
                case '"': text.Append(literal); break;
                case 'y': text.Append(count < 3 ? (y % 100).ToString("00", CultureInfo.InvariantCulture) : y.ToString(CultureInfo.InvariantCulture)); break;
                case 'm' when count > 5: return Value.Err(ErrorCode.Unsupported);
                case 'm' when count == 5: text.Append(MonthNames[m - 1][0]); break;
                case 'm' when count > 2: text.Append(count == 3 ? MonthNames[m - 1][..3] : MonthNames[m - 1]); break;
                case 'm': text.Append(m.ToString(count == 1 ? "0" : "00", CultureInfo.InvariantCulture)); break;
                case 'd' when count > 2: text.Append(count == 3 ? weekday[..3] : weekday); break;
                case 'd': text.Append(d.ToString(count == 1 ? "0" : "00", CultureInfo.InvariantCulture)); break;
                case 'h': text.Append(shownHour.ToString(count == 1 ? "0" : "00", CultureInfo.InvariantCulture)); break;
                case 's': text.Append(second.ToString(count == 1 ? "0" : "00", CultureInfo.InvariantCulture)); break;
                case 'H': text.Append((day * 24 + hour).ToString("0", CultureInfo.InvariantCulture)); break;
                case 'M': text.Append(((day * 24 + hour) * 60 + minute).ToString("00", CultureInfo.InvariantCulture)); break;
                case 'a': text.Append(region.MoneyInFront == "£" ? hour < 12 ? "am" : "pm" : hour < 12 ? "AM" : "PM"); break;
            }
        }
        return Value.Str(text.ToString());
    }

    /// <summary>
    /// TEXT for the plain number formats: 0, 0.00, #,##0, #,##0.00, 0%, 0.0%, 0.00E+00 and General. Anything else is
    /// not calculated here.
    /// </summary>
    static Value FormatNumber(double x, string format)
    {
        if (format.Length == 0) return Value.Str("");
        if (format.Equals("General", StringComparison.OrdinalIgnoreCase) || format == "@") return Value.Str(Value.NumberText(x));
        bool percent = format.EndsWith('%');
        string body = percent ? format[..^1] : format;
        int exponentAt = body.IndexOf("E+", StringComparison.Ordinal);
        string mantissa = exponentAt >= 0 ? body[..exponentAt] : body;
        bool grouped = mantissa.StartsWith("#,##", StringComparison.Ordinal);
        if (grouped) mantissa = mantissa[4..];
        int point = mantissa.IndexOf('.');
        string whole = point >= 0 ? mantissa[..point] : mantissa, decimals = point >= 0 ? mantissa[(point + 1)..] : "";
        if (whole.Length == 0 || whole.AsSpan().IndexOfAnyExcept('0') >= 0 || decimals.AsSpan().IndexOfAnyExcept('0') >= 0) return Value.Err(ErrorCode.Unsupported);
        if (exponentAt >= 0)
        {
            string exponent = body[(exponentAt + 2)..];
            if (grouped || percent || whole.Length != 1 || exponent.Length == 0 || exponent.AsSpan().IndexOfAnyExcept('0') >= 0) return Value.Err(ErrorCode.Unsupported);
            string e = x.ToString((decimals.Length == 0 ? "0" : "0." + decimals) + "E+" + exponent, CultureInfo.InvariantCulture);
            return Value.Str(e);
        }
        if (percent) x *= 100;
        // Rounded as Excel shows numbers: on the fifteen figures, halves away from zero.
        Value rounded = Round(x, decimals.Length, 0);
        if (rounded.IsError) return rounded;
        string digits = Math.Abs(rounded.Number).ToString((grouped ? "#,##" : "") + whole + (decimals.Length == 0 ? "" : "." + decimals), CultureInfo.InvariantCulture);
        bool negative = rounded.Number < 0;
        return Value.Str((negative ? "-" : "") + digits + (percent ? "%" : ""));
    }

    /// <summary>The place in a text where the character stands that comes n characters after a place; pairs: whether some of its characters are held as pairs.</summary>
    static int After(string s, int from, double n, bool pairs)
    {
        if (!pairs) return from + (int)Math.Min(n, s.Length - from);
        for (; n >= 1 && from < s.Length; n--) from += from + 1 < s.Length && char.IsSurrogatePair(s[from], s[from + 1]) ? 2 : 1;
        return from;
    }
    /// <summary>How many characters there are before a place in a text.</summary>
    static int CharactersTo(string s, int place, bool pairs)
    {
        if (!pairs) return place;
        int n = 0;
        for (int i = 0; i < place; n++) i += i + 1 < s.Length && char.IsSurrogatePair(s[i], s[i + 1]) ? 2 : 1;
        return n;
    }

    /// <summary>
    /// The functions that count characters; or the same with a B at the end of their names, which count bytes: without a
    /// double-byte language one for a character.
    ///
    /// An emoji, or any other character beyond the first 65,536, is held as a pair. LEFT and RIGHT take it for one. So do
    /// LEN, MID, REPLACE, FIND and SEARCH in workbooks of Excel's Compatibility Version 2, the usual one for new workbooks
    /// since 2026; in older ones they count two. The version of a file is not read here: these five count one, and what
    /// they make of a text with such characters is for viewing only (Value.Unsure). LENB, MIDB, REPLACEB, FINDB and SEARCHB
    /// count two in every version, and LEFTB and RIGHTB one.
    /// </summary>
    static void RegisterCounting(bool bytes)
    {
        string b = bytes ? "B" : "";
        static bool HasPairs(string s) => s.AsSpan().ContainsAnyInRange('\uD800', '\uDBFF');
        bool Paired(string s)
        {
            if (bytes || !HasPairs(s)) return false;
            Value.Unsure++;
            return true;
        }
        Reg("LEN" + b, 1, 1, Each(v => ToText(v[0], out string s, out var e) ? Value.Num(CharactersTo(s, s.Length, Paired(s))) : e));
        Reg("LEFT" + b, 1, 2, Each(v =>
        {
            if (!ToText(v[0], out string s, out var e)) return e;
            double n = 1;
            if (v.Length > 1 && !ToNum(v[1], out n, out e)) return e;
            if (n < 0) return VALUE;
            n = Value.Whole(n);
            return Value.Str(n >= s.Length ? s : s[..After(s, 0, n, HasPairs(s))]);
        }));
        Reg("RIGHT" + b, 1, 2, Each(v =>
        {
            if (!ToText(v[0], out string s, out var e)) return e;
            double n = 1;
            if (v.Length > 1 && !ToNum(v[1], out n, out e)) return e;
            if (n < 0) return VALUE;
            n = Value.Whole(n);
            bool pairs = HasPairs(s);
            int all = CharactersTo(s, s.Length, pairs);
            return Value.Str(n >= all ? s : s[After(s, 0, all - n, pairs)..]);
        }));
        Reg("MID" + b, 3, 3, Each(v =>
        {
            if (!ToText(v[0], out string s, out var e) || !ToNum(v[1], out double start, out e) || !ToNum(v[2], out double n, out e)) return e;
            // Both are cut off, 0.9999999 to 0; neither may be more than 31 bits hold.
            if (start < 1 || n < 0 || start - 1 >= 2147483648 || n >= 2147483648) return VALUE;
            bool pairs = Paired(s);
            int from = After(s, 0, Math.Floor(start) - 1, pairs);
            return Value.Str(s[from..After(s, from, n, pairs)]);
        }));
        Reg("REPLACE" + b, 4, 4, Each(v =>
        {
            if (!ToText(v[0], out string s, out var e) || !ToNum(v[1], out double start, out e) || !ToNum(v[2], out double n, out e) || !ToText(v[3], out string with, out e)) return e;
            start = Value.Whole(start); n = Value.Down(n);
            if (start < 1 || n < 0 || start > MostText || n > MostText) return VALUE;
            bool pairs = Paired(s);
            int from = After(s, 0, start - 1, pairs);
            return Value.Str(string.Concat(s.AsSpan(0, from), with, s.AsSpan(After(s, from, n, pairs))));
        }));
        Reg("FIND" + b, 2, 3, Each(v =>
        {
            if (!ToText(v[0], out string find, out var e) || !ToText(v[1], out string within, out e)) return e;
            double start = 1;
            if (v.Length > 2 && !ToNum(v[2], out start, out e)) return e;
            start = Value.Whole(start);
            bool pairs = Paired(within);
            if (start < 1 || start > CharactersTo(within, within.Length, pairs) + (find.Length == 0 ? 1 : 0)) return VALUE;
            int at = within.IndexOf(find, After(within, 0, start - 1, pairs), StringComparison.Ordinal);
            return at < 0 ? VALUE : Value.Num(CharactersTo(within, at, pairs) + 1);
        }));
        Reg("SEARCH" + b, 2, 3, Each(v =>
        {
            if (!ToText(v[0], out string find, out var e) || !ToText(v[1], out string within, out e)) return e;
            double start = 1;
            if (v.Length > 2 && !ToNum(v[2], out start, out e)) return e;
            start = Value.Whole(start);
            bool pairs = Paired(within);
            // An empty text is found where the search starts, but not after the last character, as FIND finds it. A ? stands
            // for half of a pair, in every version.
            if (find.Length > Value.MostRead || start < 1 || start > CharactersTo(within, within.Length, pairs)) return VALUE;
            int at = SearchFrom(find, within, After(within, 0, start - 1, pairs));
            return at < 0 ? VALUE : Value.Num(CharactersTo(within, at, pairs) + 1);
        }));
    }

    static void RegisterText()
    {
        RegisterCounting(bytes: false);
        Reg("UPPER", 1, 1, Each(v => ToText(v[0], out string s, out var e) ? Value.Str(WithoutAccents(Upper(CaseKnown(s)), s)) : e));
        Reg("LOWER", 1, 1, Each(v => ToText(v[0], out string s, out var e) ? Value.Str(Lower(CaseKnown(s))) : e));
        Reg("PROPER", 1, 1, Each(v => ToText(v[0], out string s, out var e) ? Value.Str(Proper(CaseKnown(s))) : e));
        Reg("TRIM", 1, 1, Each(v => ToText(v[0], out string s, out var e) ? Value.Str(TrimSpaces(s)) : e));
        Reg("CONCATENATE", 1, Any, Each(v =>
        {
            var text = new StringBuilder();
            foreach (var part in v)
            {
                if (part.IsError) return part;
                text.Append(part.ToString());
            }
            // Cut off at Excel's longest text, as & does.
            return Value.Str(text.Length > Value.MostText ? Value.Cut(text.ToString(0, Value.MostText)) : text.ToString());
        }));
        Reg("CONCAT", 1, Any, (ctx, call) => Join(ctx, call, 0, [""], skipEmpty: false));
        // Several delimiters are used in turn. They are read whole in every kind of formula, a range too.
        Reg("TEXTJOIN", 3, Any, (ctx, call) =>
        {
            var several = GridOf(ctx, call.Args[0], out Value delimiter);
            if (ctx.Blocked) return Value.Empty;
            // Whether empty texts are passed over: left empty between commas yes, and by an empty cell no.
            Value skip = call.Args[1] is MissingNode ? Value.Bool(true) : One(ctx, call.Args[1]);
            if (ctx.Blocked) return Value.Empty;
            var delimiters = new string[several?.Count ?? 1];
            for (int i = 0; i < delimiters.Length; i++)
                if (!ToText(several == null ? delimiter : several.Get(i), out delimiters[i], out var e)) return e;
            if (skip.IsError) return skip;
            if (!Truth(skip, out bool skipEmpty)) return VALUE;
            return Join(ctx, call, 2, delimiters, skipEmpty);
        });
        Reg("SUBSTITUTE", 3, 4, Each(v =>
        {
            if (!ToText(v[0], out string s, out var e) || !ToText(v[1], out string old, out e) || !ToText(v[2], out string with, out e)) return e;
            if (v.Length < 4)
            {
                if (old.Length == 0) return Value.Str(s);
                // How long the result would be, before it is made: every letter of 32,767 replaced by 32,767 letters
                // would be two gigabytes. Beyond Excel's 32,767 characters it is #VALUE!, as in Excel.
                if (with.Length > old.Length && s.Length + (long)(s.Length / old.Length) * (with.Length - old.Length) > Value.MostText)
                {
                    long length = s.Length;
                    for (int found = s.IndexOf(old, StringComparison.Ordinal); found >= 0; found = s.IndexOf(old, found + old.Length, StringComparison.Ordinal))
                        if ((length += with.Length - old.Length) > Value.MostText) return VALUE;
                }
                return Value.Str(s.Replace(old, with, StringComparison.Ordinal));
            }
            // Which of them: a logical value is no number here, and one left empty is 0, which none is.
            if (!ToolPakNum(v[3], out double which, out e)) return e;
            which = Value.Whole(which);
            if (which < 1 || which >= int.MaxValue) return VALUE;
            if (old.Length == 0) return Value.Str(s);
            int at = -1;
            for (int n = 0; n < (int)which; n++)
            {
                at = s.IndexOf(old, at + 1, StringComparison.Ordinal);
                if (at < 0) return Value.Str(s);
            }
            return Value.Str(string.Concat(s.AsSpan(0, at), with, s.AsSpan(at + old.Length)));
        }));
        Reg("REPT", 2, 2, Each(v =>
        {
            if (!ToText(v[0], out string s, out var e) || !ToNum(v[1], out double n, out e)) return e;
            if (n < 0 || s.Length * Math.Floor(n) > 32767 || s.Length > Value.MostRead) return VALUE;
            return Value.Str(new StringBuilder().Insert(0, s, (int)n).ToString());
        }));
        Reg("EXACT", 2, 2, Each(v =>
            ToText(v[0], out string a, out var e) && ToText(EvalContext.Now is { } now ? now.AsFirst(v[0], v[1]) : v[1], out string b, out e)
                ? Value.Bool(string.Equals(a, b, StringComparison.Ordinal)) : e));
        Reg("VALUE", 1, 1, Each(v =>
        {
            if (v[0].IsError || v[0].IsNumber) return v[0];
            if (v[0].IsEmpty) return Value.Num(0);
            if (v[0].IsBoolean) return VALUE;
            return Value.TryReadNumber(v[0].Text, out double x, spaceInFront: true) ? Value.Num(x) : Value.NotANumber(v[0]);
        }));
        // The day and the time of day in a text that is a date or a time, and in nothing else: a number is no date here.
        Reg("DATEVALUE", 1, 1, Each(v => DateText(v[0], out double x) is { IsEmpty: false } none ? none : Value.Num(Math.Floor(x))));
        Reg("TIMEVALUE", 1, 1, Each(v => DateText(v[0], out double x) is { IsEmpty: false } none ? none : Value.Num(x - Math.Floor(x))));
        Reg("TEXT", 2, 2, Each(v =>
        {
            if (v[0].IsError) return v[0];
            if (v[0].IsLong) return VALUE;
            if (!ToText(v[1], out string format, out var e)) return e;
            if (v[0].IsBoolean) return Value.Str(v[0].ToString());
            double x = v[0].Number;
            // A text that arithmetic reads as a number is shown as that number; any other goes through the format's part for text.
            if (v[0].IsText && !Value.TryReadNumber(v[0].Text, out x))
                return Value.NotANumber(v[0]) is { Error: ErrorCode.Unsupported } unsure ? unsure
                    : (format.Contains('@') && format != "@") || format.Count(c => c == ';') > 2 || (Region.Here is { EnglishCodes: false } && format.Equals("General", StringComparison.OrdinalIgnoreCase))
                        ? Value.Err(ErrorCode.Unsupported) : v[0];
            Value shown = Shown(x, format);
            return shown.IsText && shown.Text.Length > 255 ? VALUE : shown;
        }));
        Reg("CHAR", 1, 1, Each(v =>
        {
            if (!ToNum(v[0], out double n, out var e)) return e;
            int code = (int)Value.Whole(n);
            if (code < 1 || code > 255) return VALUE;
            // Above 127 the character depends on the computer's own character set.
            return code < 128 ? Value.Str(((char)code).ToString()) : Value.Err(ErrorCode.Unsupported);
        }));
        Reg("CODE", 1, 1, Each(v =>
        {
            if (!ToText(v[0], out string s, out var e)) return e;
            if (s.Length is 0 or > Value.MostRead) return VALUE;
            return s[0] < 128 ? Value.Num(s[0]) : Value.Err(ErrorCode.Unsupported);
        }));
        Reg("UNICHAR", 1, 1, Each(v =>
        {
            if (!ToNum(v[0], out double n, out var e)) return e;
            if (!(n >= 1 && n < 2147483648)) return VALUE;
            int code = (int)n;
            // Half of a pair, and the places that are kept free for ever: the last two of each 65,536, and 32 more.
            if ((code & 0xFFFE) == 0xFFFE || code is >= 0xD800 and <= 0xDFFF or >= 0xFDD0 and <= 0xFDEF) return NA;
            if (code > 0x10FFFF) return VALUE;
            return Value.Str(char.ConvertFromUtf32(code));
        }));
        Reg("UNICODE", 1, 1, Each(v =>
        {
            if (!ToText(v[0], out string s, out var e)) return e;
            if (s.Length is 0 or > Value.MostRead || (char.IsSurrogate(s[0]) && (s.Length < 2 || !char.IsSurrogatePair(s[0], s[1])))) return VALUE;
            return Value.Num(char.ConvertToUtf32(s, 0));
        }));
    }

    // ---- dates and times ----

    static Fn OfDate(Func<int, int, int, double, Value> f) => Each(v =>
    {
        if (!ToNum(v[0], out double serial, out var e)) return e;
        return serial >= 0 && DateSerial.ToParts(DateSerial.DayOf(serial), out int y, out int m, out int d) ? f(y, m, d, serial) : NUM;
    });

    /// <summary>
    /// The hour, minute and second of a moment, rounded to the second. In Excel's own steps, on which its answers turn at
    /// the half second: that is added first, then hours, minutes and seconds are taken off one after another.
    /// </summary>
    static bool Clock(in Value v, out int hour, out int minute, out int second, out Value error)
    {
        hour = minute = second = 0;
        if (!ToNum(v, out double moment, out error)) return false;
        double left = moment + DateSerial.HalfSecond;
        if (!(moment >= 0 && left < DateSerial.Last + 1)) { error = NUM; return false; }
        left = (left - Math.Floor(left)) * 24;
        hour = (int)left;
        left = (left - hour) * 60;
        minute = (int)left;
        second = (int)((left - minute) * 60);
        return true;
    }


    static Value MonthsOn(Value[] v, bool endOfMonth)
    {
        // A date that is none is seen before the months are read.
        if (!ToolPakNum(v[0], out double serial, out var e)) return e;
        if (!DateSerial.ToParts(serial, out int y, out int m, out int d)) return NUM;
        if (!ToolPakNum(v[1], out double months, out e)) return e;
        long count = y * 12L + (m - 1) + (long)Math.Truncate(months);
        long year = Math.DivRem(count, 12, out long month);
        if (year < 1900 || year > 9999) return NUM;
        // EDATE and EOMONTH know no 29 February 1900, which the calendar of Excel's dates has.
        int days = year == 1900 && month == 1 ? 28 : DateSerial.DaysInMonth((int)year, (int)month + 1);
        return DateSerial.FromParts(year, month + 1, endOfMonth ? days : Math.Min(d, days), out double result) ? Value.Num(result) : NUM;
    }

    static void RegisterDates()
    {
        Reg("DATE", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double y, out var e) || !ToNum(v[1], out double m, out e) || !ToNum(v[2], out double d, out e)) return e;
            return DateSerial.FromParts(y, m, d, out double serial) ? Value.Num(serial) : NUM;
        }));
        Reg("YEAR", 1, 1, OfDate((y, _, _, _) => Value.Num(y)));
        Reg("MONTH", 1, 1, OfDate((_, m, _, _) => Value.Num(m)));
        Reg("DAY", 1, 1, OfDate((_, _, d, _) => Value.Num(d)));
        Reg("WEEKDAY", 1, 2, Each(v =>
        {
            if (!ToNum(v[0], out double serial, out var e)) return e;
            double type = 1;
            if (v.Length > 1 && !ToNum(v[1], out type, out e)) return e;
            double day = DateSerial.DayOf(serial);
            if (!(serial >= 0 && day <= DateSerial.Last)) return NUM;
            // Day 1 is a Sunday on Excel's calendar.
            int sundayFirst = (int)((day + 6) % 7);         // 0 for Sunday
            int t = (int)Value.Whole(type);
            switch (t)
            {
                case 1: case 17: return Value.Num(sundayFirst + 1);
                case 2: case 11: return Value.Num((sundayFirst + 6) % 7 + 1);
                case 3: return Value.Num((sundayFirst + 6) % 7);
                case >= 12 and <= 16: return Value.Num((sundayFirst + 7 - (t - 10)) % 7 + 1);
                default: return NUM;
            }
        }));
        Reg("DATEDIF", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double from, out var e) || !ToNum(v[1], out double to, out e) || !ToText(v[2], out string unit, out e)) return e;
            // Days are counted from the moments rounded down; years and months are those of the moments rounded to the second.
            double fromDay = DateSerial.DayOf(from), toDay = DateSerial.DayOf(to);
            from = Math.Floor(from); to = Math.Floor(to);
            if (from > to || !(from >= 0)) return NUM;
            if (!DateSerial.ToParts(fromDay, out int y1, out int m1, out int d1) || !DateSerial.ToParts(toDay, out int y2, out int m2, out int d2)) return NUM;
            // Whole months: the day of the month must have come round.
            int months = (y2 - y1) * 12 + (m2 - m1) - (d2 < d1 ? 1 : 0);
            switch (unit.ToUpperInvariant())
            {
                case "D": return Value.Num(to - from);
                case "M": return Value.Num(months);
                case "Y": return Value.Num(months / 12);
                case "YM": return Value.Num(months % 12);
                // "MD" and "YD" are the two Excel itself warns about. They count from the start's day of the month as
                // Excel does: "MD" may be below nothing.
                case "MD":
                {
                    if (d2 >= d1) return Value.Num(d2 - d1);
                    var (year, month) = AddMonths(y2, m2, -1);
                    return Value.Num(d2 - d1 + LastDayExcel(year, month));
                }
                case "YD":
                {
                    // From before March 1900 Excel counts its 29 February 1900 in a way not made out here.
                    if (fromDay < 61) Value.Unsure++;
                    var (year, month) = AddMonths(y1, m1, months % 12);
                    int tail = d2 - d1;
                    if (tail < 0)
                    {
                        var (lastYear, lastMonth) = AddMonths(y2, m2, -1);
                        tail += LastDayExcel(lastYear, lastMonth);
                    }
                    return Value.Num(SerialExcel(year, month, d1) - fromDay + tail);
                }
                default: return NUM;
            }
        }));
        Reg("DAYS", 2, 2, Each(v =>
            v[0].IsError ? v[0] : v[1].IsError ? v[1]
            : Day(v[0], toolPak: false, out double end, out var e) && Day(v[1], toolPak: false, out double start, out e) ? Value.Num(end - start) : e));
        Reg("EDATE", 2, 2, Each(v => MonthsOn(v, endOfMonth: false)));
        Reg("EOMONTH", 2, 2, Each(v => MonthsOn(v, endOfMonth: true)));
        Reg("HOUR", 1, 1, Each(v => Clock(v[0], out int h, out _, out _, out var e) ? Value.Num(h) : e));
        Reg("MINUTE", 1, 1, Each(v => Clock(v[0], out _, out int m, out _, out var e) ? Value.Num(m) : e));
        Reg("SECOND", 1, 1, Each(v => Clock(v[0], out _, out _, out int s, out var e) ? Value.Num(s) : e));
        Reg("TIME", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double h, out var e) || !ToNum(v[1], out double m, out e) || !ToNum(v[2], out double s, out e)) return e;
            h = Value.Down(h); m = Value.Down(m); s = Value.Down(s);
            double seconds = h * 3600 + m * 60 + s;
            if (seconds < 0 || Math.Abs(h) > 32767 || Math.Abs(m) > 32767 || Math.Abs(s) > 32767) return NUM;
            return Value.Num(seconds % 86400 / 86400);
        }));
        Reg("TODAY", 0, 0, (ctx, _) => { ctx.ChangesOnOpen = true; return Value.Num(Math.Floor(DateSerial.FromDate(ctx.Moment))); });
        Reg("NOW", 0, 0, (ctx, _) => { ctx.ChangesOnOpen = true; return Value.Num(DateSerial.FromDate(ctx.Moment)); });
        Volatile("TODAY NOW");
    }
}
