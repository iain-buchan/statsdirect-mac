#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace StatsDirect.Formulas;

/// <summary>
/// How a region writes dates, numbers and money. Excel reads a text by these rules wherever a formula wants a number:
/// "25/12/1979" is Christmas 1979 in the United Kingdom and no number in the United States. Whoever opens a workbook gives
/// the settings of the person at the computer (the workbook itself does not say); without them only text that every region
/// reads alike is a number, and what turns on the region is not calculated (<see cref="RegionText"/>).
///
/// The rules are Excel's own answers to 865 texts in twenty-two regions (Tests/excel-regions.txt), not a description of them.
/// Two things are left out on purpose. A date without its year ("25 Dec", "5/6") is a date of the year in which Excel
/// happens to work it out, so that the same workbook gives something else next year: it is not calculated. And a number
/// with a decimal point is that number in every region, because StatsDirect writes numbers so (Value.TryParseNumber comes
/// before this).
/// </summary>
public sealed class Region
{
    /// <summary>The order in which the region writes day, month and year.</summary>
    public enum Orders { DayFirst, MonthFirst, YearFirst }

    readonly Orders order;
    readonly bool monthFirstInWords;            // December 25, 1979
    readonly bool points;                       // dates are written with points: 25.12.1979
    readonly char decimalMark, groupMark;
    readonly string currency;
    readonly bool currencyBehind;
    readonly string[] months;                   // the names in lower case, twelve or several times twelve, or none
    readonly bool eastAsian;                    // the months are named in Chinese, Japanese or Korean writing

    /// <summary>
    /// <paramref name="order"/>: "dmy", "mdy" or "ymd" of a short date. <paramref name="monthFirstInWords"/>: whether the region
    /// writes "December 25, 1979" and not "25 December 1979" (Canada does, beside 1979-12-25). <paramref name="dateMark"/>: what
    /// stands between the parts of a short date. <paramref name="groupMark"/>: what stands between thousands.
    /// <paramref name="currency"/>: the region's sign for its money, and whether it is written behind the amount.
    /// <paramref name="months"/>: the names of the twelve months; the same twelve in other forms (the short names) may follow.
    /// </summary>
    public Region(string order, bool monthFirstInWords, string dateMark, string decimalMark, string groupMark, string currency, bool currencyBehind, IEnumerable<string> months)
    {
        this.order = order switch { "mdy" => Orders.MonthFirst, "ymd" => Orders.YearFirst, _ => Orders.DayFirst };
        this.monthFirstInWords = monthFirstInWords;
        points = dateMark is ['.', ..];
        this.decimalMark = decimalMark is [',', ..] ? ',' : '.';
        this.groupMark = groupMark is [var mark, ..] && mark != this.decimalMark ? char.IsWhiteSpace(mark) ? ' ' : mark == '\u2019' ? '\'' : mark : '\0';
        this.currency = (currency ?? "").Trim();
        this.currencyBehind = currencyBehind;
        var names = (months ?? []).Select(name => name.Trim().TrimEnd('.').ToLowerInvariant()).ToArray();
        eastAsian = names.Any(name => name.Any(c => c >= '\u2E80'));
        this.months = names.Length % 12 == 0 && names.All(name => name.Length > 0 && name.All(char.IsLetter)) ? names : [];
    }

    /// <summary>The mark before the decimals and the mark between thousands ('\0' for none).</summary>
    internal char DecimalMark => decimalMark;
    internal char GroupMark => groupMark;
    /// <summary>The sign that DOLLAR puts in front of an amount, or null: Excel was asked only in the United Kingdom and the United States how a negative amount looks.</summary>
    internal string? MoneyInFront => !currencyBehind && (currency == "£" || (currency == "$" && order == Orders.MonthFirst)) ? currency : null;
    /// <summary>Whether the region's Excel knows the format codes by their English letters: yyyy, dd, General.</summary>
    internal bool EnglishCodes => decimalMark == '.' && months.Length > 0 && months[0] == "january";

    /// <summary>
    /// A format for numbers with the English marks in place of the region's, or null when it holds an English mark that means
    /// something else here: "0,00" in Germany is "0.00" in England, and "0.00" is not calculated there.
    /// </summary>
    internal string? InEnglish(string format)
    {
        var plain = format.ToCharArray();
        for (int i = 0; i < plain.Length; i++)
            if (plain[i] == decimalMark) plain[i] = '.';
            else if (plain[i] == groupMark) plain[i] = ',';
            else if (plain[i] is '.' or ',') return null;
        return new string(plain);
    }

    /// <summary>A number written with the English marks, as the region writes it.</summary>
    internal string AsWritten(string number)
    {
        if (decimalMark == '.' && groupMark == ',') return number;
        var text = new System.Text.StringBuilder(number.Length);
        foreach (char c in number)
            if (c == '.') text.Append(decimalMark);
            else if (c != ',') text.Append(c);
            else if (groupMark != '\0') text.Append(groupMark);
        return text.ToString();
    }

    /// <summary>The region by which the formula is read that is being worked out on this thread; null where nobody gave one (Workbook.Region).</summary>
    internal static Region? Here => EvalContext.Now?.Book.Region;

    /// <summary>What a text is by the rules of the region.</summary>
    internal enum Reading
    {
        /// <summary>No number.</summary>
        None,
        /// <summary>A plain number, a percentage, a fraction or an amount of the region's money.</summary>
        Number,
        /// <summary>A date, a time of day, a length of time, or a date with a time.</summary>
        Date,
        /// <summary>A date without its year: another number next year. The number that goes with it is that of the day in the year 2000.</summary>
        WithoutYear,
        /// <summary>Written in a way that is not worked out here.</summary>
        Unsure,
    }

    /// <summary>
    /// What Excel makes of a text where a formula wants a number. A space in front of a date or a time keeps arithmetic from
    /// reading it, but not VALUE, DATEVALUE and TIMEVALUE (<paramref name="spaceInFront"/>). As the test of a COUNTIF
    /// (<paramref name="asTest"/>) an amount in euros is a number only as the region writes its own money.
    /// </summary>
    internal Reading Read(ReadOnlySpan<char> text, out double number, bool spaceInFront = false, bool asTest = false)
    {
        number = 0;
        if (text.Length == 0 || text.Length > Longest) return Reading.None;
        var written = text.Trim(' ');
        if (written.IndexOfAnyInRange('0', '9') < 0) return Reading.None;
        if (Foreign(written)) return Reading.Unsure;
        var amount = Amount(written, asTest, out number);
        if (amount != Reading.None) return amount;
        if (text[0] == ' ' && !spaceInFront) return Reading.None;
        return Moment(written, out number);
    }

    /// <summary>What DATEVALUE and TIMEVALUE make of a text: a date or a time, and never a number ("12.1979" in Germany is both).</summary>
    internal Reading ReadDate(ReadOnlySpan<char> text, out double number)
    {
        number = 0;
        if (text.Length == 0 || text.Length > Longest) return Reading.None;
        text = text.Trim(' ');
        return text.IndexOfAnyInRange('0', '9') < 0 ? Reading.None : Foreign(text) ? Reading.Unsure : Moment(text, out number);
    }

    /// <summary>
    /// Figures of another script, and in East Asia dates in its own writing (1979年12月25日): Excel for Mac reads none of them, but
    /// Excel for Windows was not asked.
    /// </summary>
    bool Foreign(ReadOnlySpan<char> text)
    {
        foreach (char c in text)
            if (c > 127 && (char.IsDigit(c) || (eastAsian && c >= '\u2E80'))) return true;
        return false;
    }

    /// <summary>Longer than any date or amount: a time, a date with the month's name, and the spaces between them.</summary>
    const int Longest = 64;

    // ---- numbers, percentages, fractions and money ----

    /// <summary>
    /// A number with what may stand around it: one sign or a pair of brackets, one percent sign, the region's money sign on
    /// its own side, thousands grouped; or a whole number and a fraction ("1 1/2").
    /// </summary>
    Reading Amount(ReadOnlySpan<char> text, bool asTest, out double number)
    {
        number = 0;
        bool negative = false, signed = false, percent = false, money = false;
        // A sign in front or a pair of brackets round it, a percent sign and the money sign, each once.
        while (true)
        {
            text = text.Trim(' ');
            if (text.Length == 0) return Reading.None;
            int front = 0, back = 0;
            if (text[0] is '+' or '-') { if (signed) return Reading.None; signed = true; negative = text[0] == '-'; front = 1; }
            else if (text[0] == '%' || text[^1] == '%') { if (percent) return Reading.None; percent = true; if (text[0] == '%') front = 1; else back = 1; }
            else if (!currencyBehind && currency.Length > 0 && text.StartsWith(currency, StringComparison.Ordinal)) { if (money) return Reading.None; money = true; front = currency.Length; }
            else if (currencyBehind && currency.Length > 0 && text.EndsWith(currency, StringComparison.Ordinal)) { if (money) return Reading.None; money = true; back = currency.Length; }
            else if (!asTest && (text[0] == '€' || text[^1] == '€')) { if (money) return Reading.None; money = true; if (text[0] == '€') front = 1; else back = 1; }
            else if (text[0] == '(') { if (signed || text[^1] != ')') return Reading.None; signed = negative = true; front = back = 1; }
            else break;
            text = text[front..^back];
        }
        if (money && percent) return Reading.None;
        int space = text.LastIndexOf(' ');
        if (space > 0 && text[space..].Contains('/'))
        {
            var part = text[(space + 1)..];
            int slash = part.IndexOf('/');
            // Where a space parts the thousands, "1 100/3" is no fraction.
            if (text[..space].IndexOfAny(decimalMark, 'E', 'e') >= 0 || !Grouped(text[..space], out number) || !Digits(part[..slash], out double above)
                || !Digits(part[(slash + 1)..], out double below) || above > 32767 || below is 0 or > 32767 || (groupMark == ' ' && slash >= 3)) { number = 0; return Reading.None; }
            number += above / below;
        }
        else if (!Grouped(text, out number)) { number = 0; return Reading.None; }
        if (percent) number /= 100;
        if (negative) number = -number;
        return Reading.Number;
    }

    static bool Digits(ReadOnlySpan<char> text, out double number)
    {
        number = 0;
        if (text.Length is 0 or > 15) return false;
        foreach (char c in text)
        {
            if (!char.IsAsciiDigit(c)) return false;
            number = number * 10 + (c - '0');
        }
        return true;
    }

    /// <summary>
    /// Digits with the region's marks. Behind a mark of thousands stand three digits or more: Excel takes "1,2345" for 12345 and
    /// refuses "1,23", "1,234,56" and "0,123". Where a space parts the thousands it is the ordinary space, not one that keeps a line
    /// together.
    /// </summary>
    bool Grouped(ReadOnlySpan<char> text, out double number)
    {
        number = 0;
        if (text.Length == 0) return false;
        Span<char> plain = stackalloc char[text.Length];
        int n = 0, since = -1, digits = 0, i = 0;            // since: digits behind the last mark of thousands, -1 before the first
        for (; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsAsciiDigit(c)) { plain[n++] = c; digits++; if (since >= 0) since++; }
            else if (groupMark != '\0' && c == groupMark)
            {
                if (since is >= 0 and < 3 || plain[..n].Trim('0').IsEmpty) return false;
                since = 0;
            }
            else break;
        }
        if (since is >= 0 and < 3) return false;
        if (i < text.Length && text[i] == decimalMark)
        {
            plain[n++] = '.'; i++;
            for (; i < text.Length && char.IsAsciiDigit(text[i]); i++) { plain[n++] = text[i]; digits++; }
        }
        if (digits == 0) return false;
        if (i < text.Length && text[i] is 'E' or 'e')
        {
            plain[n++] = 'E'; i++;
            if (i < text.Length && text[i] is '+' or '-') plain[n++] = text[i++];
            int from = i;
            for (; i < text.Length && char.IsAsciiDigit(text[i]); i++) plain[n++] = text[i];
            if (i == from) return false;
        }
        return i == text.Length && Value.TryParseNumber(plain[..n], out number);
    }

    // ---- dates and times ----

    Reading Moment(ReadOnlySpan<char> text, out double number)
    {
        number = 0;
        if (Clock(text, out double time)) { number = time; return Reading.Date; }
        // A date and a time of day, in either order, with spaces between them.
        for (int i = text.IndexOf(' '); i > 0 && i < text.Length; i++)
        {
            if (text[i] != ' ' || text[i - 1] == ' ') continue;
            var before = text[..i]; var after = text[i..].TrimStart(' ');
            if (Clock(after, out time))
            {
                var day = Day(before, out number);
                if (day != Reading.None) { number += time; return day; }
            }
            if (Clock(before, out time))
            {
                if (before[^1] is ':' or '.') return Reading.Unsure;  // Excel makes 10:30:25 on 1 December of "10:30: 25/12/1979"
                var day = Day(after, out number);
                if (day != Reading.None) { number += time; return day; }
            }
        }
        var alone = Day(text, out number);
        if (alone != Reading.None || !points) return alone;
        // Where dates are written with points, Excel passes over a point behind the time and the part of a second after it, but only
        // beside a date: "25.12.1979 10:30:15.25" is 10:30:15, and "10:30:15.25" is nothing.
        int point = text.LastIndexOf('.');
        return point > text.IndexOf(':') && text.Contains(':') && point < text.Length - 1 && text[(point + 1)..].IndexOfAnyExceptInRange('0', '9') < 0
            && text[..point].Contains(' ') ? Moment(text[..point], out number) : Reading.None;
    }

    /// <summary>
    /// A time as Excel reads it, in days: "10:30", "10:30:15", "10:30:15.25", "10:30.5" (minutes and seconds), "10:", "2 PM", "2:05 p", "10:30.".
    /// One of its parts may be more than a clock shows ("25:30", "1:99"). AM and PM stand behind a space.
    /// </summary>
    bool Clock(ReadOnlySpan<char> text, out double days)
    {
        days = 0;
        bool afternoon = false, half = false;
        if (text.Length > 1 && text[^1] == '.' && (points || decimalMark == '.')) text = text[..^1];
        int space = text.LastIndexOf(' ');
        if (space > 0)
        {
            var last = text[(space + 1)..];
            if (last.Equals("a", StringComparison.OrdinalIgnoreCase) || last.Equals("am", StringComparison.OrdinalIgnoreCase)) half = true;
            else if (last.Equals("p", StringComparison.OrdinalIgnoreCase) || last.Equals("pm", StringComparison.OrdinalIgnoreCase)) half = afternoon = true;
            if (half) text = text[..space].TrimEnd(' ');
        }
        Span<double> part = stackalloc double[3];
        int parts = 0, colons = 0, i = 0;
        double fraction = 0;
        bool decimals = false;
        while (true)
        {
            int from = i, value = 0;
            for (; i < text.Length && char.IsAsciiDigit(text[i]); i++) if (value < 100000) value = value * 10 + (text[i] - '0');
            if (i == from)
            {
                // A colon with nothing behind it: "10:" is ten o'clock.
                if (parts == 0 || colons != parts || i != text.Length) return false;
                break;
            }
            // 100 minutes are read, 030 are not.
            if (parts == 3 || i - from > 4 || (i - from > 2 && text[from] == '0')) return false;
            part[parts++] = value;
            if (i < text.Length && text[i] == decimalMark && colons >= 1 && !(points && decimalMark == '.'))
            {
                // To the nearest thousandth of a second.
                int start = ++i, thousandths = 0;
                for (; i < text.Length && char.IsAsciiDigit(text[i]); i++)
                    if (i - start < 3) thousandths = thousandths * 10 + (text[i] - '0');
                    else if (i - start == 3 && text[i] >= '5') thousandths++;
                if (i == start || i != text.Length) return false;
                for (int n = i - start; n < 3; n++) thousandths *= 10;
                fraction = thousandths / 1000.0;
                decimals = true;
                break;
            }
            int next = i;
            while (next < text.Length && text[next] == ' ') next++;
            if (next == text.Length) { if (next != i) return false; break; }
            if (text[next] != ':') return false;
            colons++;
            i = next + 1;
            while (i < text.Length && text[i] == ' ') i++;
        }
        if (colons == 0 && !half) return false;
        double hours = part[0], minutes = parts > 1 ? part[1] : 0, seconds = parts > 2 ? part[2] : 0;
        if (decimals && parts == 2) { seconds = minutes; minutes = hours; hours = 0; }
        if (half)
        {
            if (hours > 12 || minutes > 59 || seconds > 59) return false;
            hours = hours % 12 + (afternoon ? 12 : 0);
        }
        if (minutes > 59 && seconds > 59 || hours > 23 && (minutes > 59 || seconds > 59)) return false;
        days = (hours * 3600 + minutes * 60 + seconds + fraction) / 86400;
        return true;
    }

    /// <summary>A date alone.</summary>
    Reading Day(ReadOnlySpan<char> text, out double number)
    {
        number = 0;
        // The parts of the date and what stands between them, spaces left out unless nothing else is there.
        Span<int> value = stackalloc int[3], length = stackalloc int[3];
        Span<char> mark = stackalloc char[3];                // before part 1 and part 2
        int parts = 0, word = -1, month = 0, i = 0;
        bool comma = false, commaAndSpace = false;
        while (i < text.Length)
        {
            char between = '\0';
            while (i < text.Length && !char.IsLetterOrDigit(text[i]))
            {
                char c = text[i++];
                if (c == ' ') { if (between == '\0') between = ' '; continue; }
                if (between is not ('\0' or ' ')) return Reading.None;        // two marks
                if (c is not ('/' or '-' or ',') && !(c == '.' && points)) return Reading.None;
                between = c;
            }
            if (i == text.Length) return Reading.None;                        // a mark at the end
            if (parts == 0) { if (i > 0) return Reading.None; }
            else
            {
                if (parts == 3) return Reading.None;
                if (between == ',')
                {
                    if (comma) return Reading.None;
                    comma = true; commaAndSpace = text[i - 1] == ' ';
                }
                mark[parts] = between;
            }
            int start = i;
            if (char.IsAsciiDigit(text[i]))
            {
                int v = 0;
                for (; i < text.Length && char.IsAsciiDigit(text[i]); i++) if (v < 100000) v = v * 10 + (text[i] - '0');
                value[parts] = v; length[parts] = i - start; parts++;
            }
            else
            {
                while (i < text.Length && char.IsLetter(text[i])) i++;
                if (word >= 0 || i - start < 3) return Reading.None;
                month = MonthOf(text[start..i]);
                if (month == 0) return Reading.None;
                word = parts; length[parts] = 0; parts++;
            }
        }
        if (word < 0) return comma ? Reading.None : Numbers(value, length, mark, parts, out number);
        if (parts < 2) return Reading.None;
        if (word == 1 && parts == 3 && length[0] <= 2)
        {
            // 25 Dec 1979, 25-Dec-79, 25Dec1979; the comma behind the month where the region writes the day first.
            if (mark[1] == ',' || (mark[2] == ',' && (monthFirstInWords || !commaAndSpace))) return Reading.None;
            return Year(value[2], length[2], out int year) ? Date(year, month, value[0], out number) : Reading.None;
        }
        if (word == 0 && parts == 3 && monthFirstInWords)
        {
            // Dec 25, 1979: only so, with the comma and the space.
            if (mark[1] != ' ' || mark[2] != ',' || !commaAndSpace || length[1] > 2) return Reading.None;
            return Year(value[2], length[2], out int year) ? Date(year, month, value[1], out number) : Reading.None;
        }
        if (word == 0 && parts == 2 && !comma)
        {
            // Dec 1979 and Dec-79 are the first of that month; Dec 25 is a day only where the month is written before the day.
            if (order != Orders.DayFirst && length[1] <= 2 && InSomeYear(month, value[1], out number)) return Reading.WithoutYear;
            return Year(value[1], length[1], out int year) ? Date(year, month, 1, out number) : Reading.None;
        }
        return word == 1 && parts == 2 && !comma && length[0] <= 2 && InSomeYear(month, value[0], out number) ? Reading.WithoutYear : Reading.None;
    }

    /// <summary>A date in figures: three parts, or two of which one may be the year.</summary>
    Reading Numbers(ReadOnlySpan<int> value, ReadOnlySpan<int> length, ReadOnlySpan<char> mark, int parts, out double number)
    {
        number = 0;
        for (int i = 1; i < parts; i++) if (mark[i] is ' ' or '\0') return Reading.None;
        if (parts == 3)
        {
            // Four figures in front are the year in every region.
            if (length[0] == 4) return length[1] <= 2 && length[2] <= 2 && value[0] >= 1900 ? Date(value[0], value[1], value[2], out number) : Reading.None;
            var (d, m, y) = order switch { Orders.DayFirst => (0, 1, 2), Orders.MonthFirst => (1, 0, 2), _ => (2, 1, 0) };
            if (length[d] > 2 || length[m] > 2 || (order == Orders.YearFirst && length[y] > 2)) return Reading.None;
            return Year(value[y], length[y], out int year) ? Date(year, value[m], value[d], out number) : Reading.None;
        }
        if (parts != 2) return Reading.None;
        int a = value[0], b = value[1];
        if (length[0] <= 2 && length[1] <= 2)
        {
            // A day and a month of the year in which it is read, if there is such a day.
            if (order == Orders.DayFirst ? InSomeYear(b, a, out number) : InSomeYear(a, b, out number)) return Reading.WithoutYear;
            if (order == Orders.YearFirst && InSomeYear(b, a, out number)) return Reading.WithoutYear;
        }
        // Otherwise a month and its year, the year first where the region writes it so.
        var (month, of, figures, its) = order == Orders.YearFirst ? (b, a, length[0], length[1]) : (a, b, length[1], length[0]);
        if (its > 2 || (of == 0 && order != Orders.MonthFirst) || !Year(of, figures, out int inYear)) return Reading.None;
        return Date(inYear, month, 1, out number);
    }

    /// <summary>The year that one, two or four figures name: 00 to 29 are 2000 to 2029, 30 to 99 are 1930 to 1999.</summary>
    static bool Year(int figures, int length, out int year)
    {
        year = length <= 2 ? figures + (figures < 30 ? 2000 : 1900) : figures;
        return length is 1 or 2 || (length == 4 && figures >= 1900);
    }

    /// <summary>Whether some year has this day of this month, and its number in the year 2000.</summary>
    static bool InSomeYear(int month, int day, out double number) => Date(2000, month, day, out number) == Reading.Date;

    static Reading Date(int year, int month, int day, out double number)
    {
        number = 0;
        // DATE takes the thirtieth of February for the second of March: the parts must come back as they went in.
        if (year > 9999 || month is < 1 or > 12 || day is < 1 or > 31 || !DateSerial.FromParts(year, month, day, out double serial)
            || !DateSerial.ToParts(serial, out int y, out int m, out int d) || y != year || m != month || d != day) return Reading.None;
        number = serial;
        return Reading.Date;
    }

    /// <summary>The month that a word names, by its first three letters or more: the first that begins so ("3 jui 2020" is in June in France); 0 for none.</summary>
    int MonthOf(ReadOnlySpan<char> word)
    {
        for (int i = 0; i < months.Length; i++)
            if (months[i].AsSpan().StartsWith(word, StringComparison.OrdinalIgnoreCase)) return i % 12 + 1;
        // Short names that Excel knows besides: Mrz in German, Jun and Jul in French.
        if (months.Length > 0 && months[2] == "märz" && word.Equals("mrz", StringComparison.OrdinalIgnoreCase)) return 3;
        if (months.Length > 0 && months[6] == "juillet" && word.Equals("jun", StringComparison.OrdinalIgnoreCase)) return 6;
        if (months.Length > 0 && months[6] == "juillet" && word.Equals("jul", StringComparison.OrdinalIgnoreCase)) return 7;
        return 0;
    }
}
