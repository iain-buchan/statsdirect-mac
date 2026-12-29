#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace StatsDirect.Formulas;

/// <summary>
/// Text that is not a number to this engine, but that Excel may take for a number, a date or a time by the rules of
/// the user's region: "1,234", "$5", "1 1/2", "1/3/2024", "3 March 2024", "6:30 pm". Excel reads such text when it
/// counts and adds by a test (COUNTIF, SUMIF and their kin): a cell that holds "01/03/2024" as text passes a test for
/// that date. This engine never guesses what such text is. It asks only whether the text might be a given number
/// somewhere, or two texts the same number, so that a count or a total that would turn on the answer is not calculated.
///
/// What it takes to be possible is wide on purpose: any order of day, month and year, any word of three letters or more
/// as the name of a month, either mark as the decimal one. Text with other letters or signs in it is no number
/// anywhere: "A12", "Week 1 score", "555-1234 ext".
/// </summary>
public sealed class RegionText
{
    /// <summary>Written in a way that is not worked out here (an exponent, digits of another script): it might be any number.</summary>
    public bool Any { get; private set; }

    // The plain numbers and times of day it might be.
    readonly double[] numbers = new double[4];
    int numberCount;
    // The dates it might be: day, month and year, -1 for any; a year below 100 is the end of a year.
    readonly (int Day, int Month, int Year)[] dates = new (int, int, int)[6];
    int dateCount;
    // A time of day stands beside the date: the number need not be whole.
    bool withTime;

    /// <summary>The dates rest on a word that may name a month ("3 March 2024", and "Visit 3" as far as this can tell).</summary>
    public bool Word { get; private set; }
    public bool HasDates => dateCount > 0;
    /// <summary>The plain numbers and times of day it might be.</summary>
    public ReadOnlySpan<double> Numbers => numbers.AsSpan(0, numberCount);
    /// <summary>No date it might be is a number below this.</summary>
    public double Earliest { get; private set; } = double.PositiveInfinity;

    RegionText() { }

    RegionText? OrNothing() => Any || numberCount > 0 || dateCount > 0 ? this : null;

    void Number(double x)
    {
        if (numberCount < numbers.Length) numbers[numberCount++] = x; else Any = true;
    }

    void Date(int day, int month, int year)
    {
        if (day != -1 && (day < 1 || day > 31)) return;
        if (month != -1 && (month < 1 || month > 12)) return;
        if (year != -1 && !(year >= 0 && (year <= 99 || (year >= 1900 && year <= 9999)))) return;
        if (dateCount < dates.Length) dates[dateCount++] = (day, month, year); else Any = true;
        // A date without its year is of a year from 2000 on (DateFits); two figures may end any year. Less 1,462 for
        // a workbook that counts its days from 1904.
        double first = 0;
        if (year < 0) first = 36526 - 1462;
        else if (year > 99 && DateSerial.FromParts(year, 1, 1, out double serial)) first = Math.Max(0, serial - 1462);
        if (first < Earliest) Earliest = first;
    }

    /// <summary>Whether Excel might take the text for this number by some region's rules.</summary>
    public bool MightBe(double x)
    {
        if (Any) return true;
        for (int i = 0; i < numberCount; i++)
            if (Value.Order15(numbers[i], x) == 0) return true;
        if (dateCount == 0 || !(x >= 0 && x <= DateSerial.Last + 1)) return false;
        double whole = Math.Floor(x);
        if (!withTime && whole != x) return false;
        // A workbook that counts its days from 1904 has every date 1,462 lower.
        return DateFits(whole) || DateFits(whole + 1462);
    }

    bool DateFits(double serial)
    {
        if (!DateSerial.ToParts(serial, out int year, out int month, out int day)) return false;
        for (int i = 0; i < dateCount; i++)
        {
            var (d, m, y) = dates[i];
            // A date written without its year is of the year in which Excel reads it: not before this engine was written.
            if ((d < 0 || d == day) && (m < 0 || m == month) && (y < 0 ? year >= 2000 : y > 99 ? y == year : y == year % 100)) return true;
        }
        return false;
    }

    /// <summary>Whether Excel might take two different texts for the same number.</summary>
    public static bool MightBeSame(RegionText a, RegionText b)
    {
        if (a.Any || b.Any) return true;
        for (int i = 0; i < a.numberCount; i++)
            if (b.MightBe(a.numbers[i])) return true;
        for (int i = 0; i < b.numberCount; i++)
            if (a.MightBe(b.numbers[i])) return true;
        for (int i = 0; i < a.dateCount; i++)
            for (int j = 0; j < b.dateCount; j++)
            {
                var (d1, m1, y1) = a.dates[i];
                var (d2, m2, y2) = b.dates[j];
                if ((d1 < 0 || d2 < 0 || d1 == d2) && (m1 < 0 || m2 < 0 || m1 == m2)
                    && (y1 < 0 || y2 < 0 || (y1 > 99 && y2 > 99 ? y1 == y2 : y1 % 100 == y2 % 100))) return true;
            }
        return false;
    }

    /// <summary>
    /// What text that is not a number here might be elsewhere; null when it is a number nowhere. Text that
    /// Value.TryParseNumber reads is not for this: it is a number here.
    /// </summary>
    public static RegionText? Read(ReadOnlySpan<char> text)
    {
        // Where the region is known, it decides: only what it leaves open might be one number or another.
        if (Region.Here is { } region)
        {
            switch (region.Read(text, out double number))
            {
                case Region.Reading.None: return null;
                case Region.Reading.Number: case Region.Reading.Date:
                    var known = new RegionText();
                    known.Number(number);
                    return known;
                case Region.Reading.WithoutYear when DateSerial.ToParts(Math.Floor(number), out _, out int month, out int day) && (month, day) != (2, 29):
                    var ofAnyYear = new RegionText { withTime = number != Math.Floor(number) };
                    ofAnyYear.Date(day, month, -1);
                    return ofAnyYear;
                default: return Somewhere(text) ?? new RegionText { Any = true };
            }
        }
        return Somewhere(text);
    }

    /// <summary>What the text might be in some region.</summary>
    static RegionText? Somewhere(ReadOnlySpan<char> text)
    {
        text = text.Trim();
        if (text.Length == 0 || text.Length > 64) return null;
        bool digit = false;
        foreach (char c in text)
        {
            if (char.IsAsciiDigit(c)) digit = true;
            else if (c > 127 && char.IsDigit(c)) return new RegionText { Any = true };
        }
        if (!digit) return null;

        // The text as tokens: N a run of digits, W a word, F a word of another script, P for AM or PM, and the marks
        // themselves. Runs of spaces are one.
        Span<char> kinds = stackalloc char[text.Length];
        Span<int> values = stackalloc int[text.Length];
        Span<int> lengths = stackalloc int[text.Length];
        int n = 0;
        for (int i = 0; i < text.Length;)
        {
            char c = text[i];
            if (char.IsAsciiDigit(c))
            {
                int start = i, v = 0;
                while (i < text.Length && char.IsAsciiDigit(text[i]))
                {
                    if (v < 100000) v = v * 10 + (text[i] - '0');
                    i++;
                }
                kinds[n] = 'N'; values[n] = v; lengths[n] = i - start; n++;
            }
            else if (char.IsLetter(c))
            {
                int start = i;
                bool ascii = true;
                while (i < text.Length && char.IsLetter(text[i]))
                {
                    if (text[i] > 127) ascii = false;
                    i++;
                }
                var run = text[start..i];
                if (!ascii) kinds[n++] = 'F';
                else if (Filler(run)) { }
                else if (run.Length >= 3) kinds[n++] = 'W';
                else if (Meridiem(run, out int pm)) { kinds[n] = 'P'; values[n] = pm; n++; }
                else if (run.Length == 1 && (run[0] | 0x20) == 'e' && start > 0 && char.IsAsciiDigit(text[start - 1]) && i < text.Length
                         && (char.IsAsciiDigit(text[i]) || (text[i] is '+' or '-' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]))))
                    return new RegionText { Any = true };
                else return null;
            }
            else
            {
                char k = c switch
                {
                    ' ' or '\u00A0' or '\u202F' or '\u2009' => ' ',
                    '/' or '-' or '.' or ',' or ':' or '+' or '(' or ')' or '%' => c,
                    '\'' or '\u2019' => '\'',
                    _ => char.GetUnicodeCategory(c) == UnicodeCategory.CurrencySymbol ? '$' : '\0',
                };
                if (k == '\0') return null;
                i++;
                if (k == ' ' && n > 0 && kinds[n - 1] == ' ') continue;
                kinds[n++] = k;
            }
        }
        ReadOnlySpan<char> tokens = kinds[..n];
        var result = new RegionText();

        // A plain number: "1,234" is 1234 where the comma groups thousands and 1.234 where it is the decimal mark.
        if (tokens.IndexOfAny('W', 'F', 'P') < 0)
        {
            int count = Value.ReadingsSomewhere(text, out double first, out double second);
            if (count < 0) { result.Any = true; return result; }
            if (count >= 1) result.Number(first);
            if (count == 2) result.Number(second);
            result.Fraction(tokens, values);
        }

        // A time of day: numbers joined by colons, or a number before AM or PM. "6:30", "6:30:15 pm", "6 pm", "25:00",
        // "6:", and minutes and seconds with decimals, "6:30.5".
        int from = 0, to = n;
        int colon = tokens.IndexOf(':'), meridiem = tokens.IndexOf('P');
        bool time = false;
        if (colon >= 0 || meridiem >= 0)
        {
            int s = (colon >= 0 ? colon : meridiem) - 1;
            if (s >= 0 && tokens[s] == ' ') s--;
            if (s < 0 || tokens[s] != 'N') return result.OrNothing();
            Span<double> part = stackalloc double[3];
            int parts = 0, e = s + 1;
            part[parts++] = values[s];
            bool open = false;          // a colon with nothing after it
            while (!open)
            {
                int j = e;
                if (j < n && tokens[j] == ' ') j++;
                if (j >= n || tokens[j] != ':') break;
                j++;
                int after = j;
                if (j < n && tokens[j] == ' ') j++;
                if (j < n && tokens[j] == 'N' && parts < 3) { part[parts++] = values[j]; e = j + 1; }
                else { open = true; e = after; }
            }
            bool decimals = false;
            if (!open && parts >= 2 && e + 1 < n && tokens[e] is '.' or ',' && tokens[e + 1] == 'N')
            {
                if (lengths[e + 1] > 5) { result.Any = true; return result; }
                part[parts - 1] += values[e + 1] / Math.Pow(10, lengths[e + 1]);
                decimals = true;
                e += 2;
            }
            int pm = -1;
            {
                int j = e;
                if (j < n && tokens[j] == ' ') j++;
                if (j < n && tokens[j] == 'P') { pm = values[j]; e = j + 1; }
            }
            if ((meridiem >= 0 && pm < 0) || tokens[e..].IndexOfAny(':', 'P') >= 0) return result.OrNothing();
            double h, m = 0, sec = 0;
            if (pm >= 0)
            {
                if (decimals && parts == 2) return result.OrNothing();
                h = part[0];
                if (parts > 1) m = part[1];
                if (parts > 2) sec = part[2];
                if (h > 12 || m >= 60 || sec >= 60) return result.OrNothing();
                h = h % 12 + 12 * pm;
            }
            else if (parts == 3) { h = part[0]; m = part[1]; sec = part[2]; }
            else if (parts == 2 && decimals) { h = 0; m = part[0]; sec = part[1]; }
            else if (parts == 2) { h = part[0]; m = part[1]; }
            else h = part[0];
            time = true;
            // The date, if there is one, stands before the time or after it.
            int before = s, afterTime = e;
            if (before > 0 && tokens[before - 1] == ' ') before--;
            if (afterTime < n && tokens[afterTime] == ' ') afterTime++;
            if (before > 0 && afterTime < n) return result.OrNothing();
            if (before > 0) { from = 0; to = before; } else { from = afterTime; to = n; }
            if (from >= to)
            {
                result.Number((h * 3600 + m * 60 + sec) / 86400);
                return result;
            }
        }

        // A date: two or three numbers, or one or two beside a word that may name a month.
        var date = tokens[from..to];
        if (date.Length > 0)
        {
            Span<int> number = stackalloc int[4];
            int found = 0, words = 0, foreign = 0;
            bool fits = date[0] is 'N' or 'W' or 'F' && date[^1] is 'N' or 'W' or 'F' or '.';
            for (int i = 0; fits && i < date.Length; i++)
            {
                switch (date[i])
                {
                    case 'N':
                        if (lengths[from + i] > 4 || found == 4) fits = false; else number[found++] = values[from + i];
                        break;
                    case 'W': words++; break;
                    case 'F': foreign++; break;
                    case ' ' or '/' or '-' or '.': break;
                    case ',':
                        // A comma between two numbers groups thousands or marks decimals; after a day it is a date's: "March 1, 2024".
                        if (i > 0 && i + 1 < date.Length && date[i - 1] == 'N' && date[i + 1] == 'N') fits = false;
                        break;
                    default: fits = false; break;
                }
            }
            if (fits && words <= 1 && found is >= 1 and <= 3)
            {
                int a = number[0], b = number[1], c = number[2];
                // A word of another script may name the month or only mark the parts ("2024年3月1日").
                bool word = words == 1 || foreign == 1;
                result.Word = words == 1;
                // Beside a month, a number that can be a day of it is the day; only one that cannot be is a year:
                // "March 12" is the twelfth, "March 32" is March 1932. Day 29 to 31 is not a day of every month.
                if (word && found == 1) { result.Date(a, -1, -1); if (a > 28) result.Date(1, -1, a); }
                if (word && found == 2) { result.Date(a, -1, b); result.Date(b, -1, a); }
                // Two numbers are a day and a month, in either order; where one cannot be a month's number or a day
                // beside the other, it is a year: "12-14" is 14 December, or December 2014.
                if (words == 0 && found == 2)
                {
                    result.Date(a, b, -1); result.Date(b, a, -1);
                    if (b > 12) result.Date(1, a, b);
                    if (a > 12) result.Date(1, b, a);
                }
                if (words == 0 && found == 3) { result.Date(a, b, c); result.Date(b, a, c); result.Date(c, b, a); }
            }
        }
        if (time)
        {
            // A time beside something that is no date is no number.
            if (result.dateCount == 0 && !result.Any) return null;
            result.withTime = true;
        }
        return result.OrNothing();
    }

    /// <summary>A whole number and a fraction: "1 1/2", "-2 3/4", "$1 1/2".</summary>
    void Fraction(ReadOnlySpan<char> tokens, ReadOnlySpan<int> values)
    {
        int from = 0, to = tokens.Length;
        bool negative = false;
        if (to - from >= 2 && tokens[from] == '(' && tokens[to - 1] == ')') { negative = true; from++; to--; }
        while (from < to && tokens[from] is '$' or ' ') from++;
        while (to > from && tokens[to - 1] is '$' or ' ') to--;
        if (from < to && tokens[from] is '-' or '+')
        {
            if (tokens[from] == '-') negative = !negative;
            from++;
        }
        if (to - from != 5 || tokens[from] != 'N' || tokens[from + 1] != ' ' || tokens[from + 2] != 'N' || tokens[from + 3] != '/' || tokens[from + 4] != 'N' || values[from + 4] == 0) return;
        double x = values[from] + (double)values[from + 2] / values[from + 4];
        Number(negative ? -x : x);
    }

    /// <summary>Small words that stand in a long date without naming anything: "1 de marzo de 2024".</summary>
    static bool Filler(ReadOnlySpan<char> run) =>
        run.Equals("de", StringComparison.OrdinalIgnoreCase) || run.Equals("d", StringComparison.OrdinalIgnoreCase) || run.Equals("of", StringComparison.OrdinalIgnoreCase)
        || run.Equals("den", StringComparison.OrdinalIgnoreCase) || run.Equals("del", StringComparison.OrdinalIgnoreCase) || run.Equals("do", StringComparison.OrdinalIgnoreCase)
        || run.Equals("da", StringComparison.OrdinalIgnoreCase);

    static bool Meridiem(ReadOnlySpan<char> run, out int pm)
    {
        char first = (char)(run[0] | 0x20);
        pm = first == 'p' ? 1 : 0;
        if (first != 'a' && first != 'p') return false;
        return run.Length == 1 || (run.Length == 2 && (run[1] | 0x20) == 'm');
    }
}
