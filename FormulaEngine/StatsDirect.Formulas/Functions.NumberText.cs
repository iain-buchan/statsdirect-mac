#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace StatsDirect.Formulas;

/// <summary>
/// Numbers written out as text and read back from it: FIXED, DOLLAR, NUMBERVALUE and BAHTTEXT.
/// And the list of Excel's functions that this
/// engine knows and leaves alone.
/// </summary>
internal static partial class FunctionTable
{
    /// <summary>
    /// Excel's functions that this engine knows and does not calculate, each with what it would need. A formula that
    /// uses one is not calculated, like one that uses a name the engine has never heard of: it keeps the file's result,
    /// for viewing only.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> NotHere = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["CUBEKPIMEMBER"] = Cube, ["CUBEMEMBER"] = Cube, ["CUBEMEMBERPROPERTY"] = Cube, ["CUBERANKEDMEMBER"] = Cube, ["CUBESET"] = Cube,
        ["CUBESETCOUNT"] = Cube, ["CUBEVALUE"] = Cube,
        ["RTD"] = "live data from another program",
        ["WEBSERVICE"] = "a web service", ["IMAGE"] = "a picture from the web",
        ["STOCKHISTORY"] = "Microsoft's service for share prices", ["TRANSLATE"] = Translation, ["DETECTLANGUAGE"] = Translation,
        ["CALL"] = AddIn, ["REGISTER.ID"] = AddIn, ["EUROCONVERT"] = "the Euro Currency Tools add-in",
        ["GETPIVOTDATA"] = "the workbook's pivot tables, which the engine is not told of",
        ["NUMBERSTRING"] = "the number spelling of East Asian editions of Excel",
        ["INFO"] = "the computer and the copy of Excel that last worked the file out",
    };

    const string Cube = "a connection to a data cube", Translation = "Microsoft's translation service", AddIn = "code in an add-in";

    /// <summary>The longest text a cell shows: longer text from FIXED or DOLLAR is #VALUE!, as TEXT's is.</summary>
    const int MostShown = 255;

    /// <summary>
    /// A number that is not negative, already rounded to k decimals, written out in full: its fifteen figures, and zeros
    /// where a number has no more (1152921504606850000 for 2^60).
    /// </summary>
    static string Positional(double abs, int k)
    {
        // below 10^(15-k) the text has fifteen figures at most: the usual case
        if (abs < Math.Pow(10, 15 - k))
        {
            if (k <= 100) return abs.ToString("F" + k.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            // past a hundred decimals a number has no further digits
            Value hundred = Round(abs, 100, 0);
            return (hundred.IsNumber ? hundred.Number : abs).ToString("F100", CultureInfo.InvariantCulture) + new string('0', k - 100);
        }
        Value.Figures15(abs, out long figures, out int e);
        string digits = figures.ToString(CultureInfo.InvariantCulture);
        string whole, rest;
        if (e < 0) { whole = "0"; rest = new string('0', -e - 1) + digits; }
        else if (e + 1 >= digits.Length) { whole = digits + new string('0', e + 1 - digits.Length); rest = ""; }
        else { whole = digits[..(e + 1)]; rest = digits[(e + 1)..]; }
        return k > 0 ? whole + "." + rest.PadRight(k, '0') : whole;
    }

    /// <summary>
    /// FIXED and DOLLAR: the number rounded at that many decimals (left of the point for a negative count, halves away
    /// from zero on the number as it is written), its digits in threes or not. The marks are the region's, the English ones
    /// without a region. An amount of money is written only as Excel was seen to write it, with £ or $ in front of it.
    /// </summary>
    static Value NumberAsText(double x, double decimals, bool grouped, bool dollar)
    {
        if (decimals > 127) return VALUE;
        Value rounded = Round(x, decimals, 0);
        if (rounded.IsError) return rounded;
        string text = Positional(Math.Abs(rounded.Number), (int)Math.Max(decimals, 0));
        bool zero = text.AsSpan().IndexOfAnyExcept('0', '.') < 0;
        int point = text.IndexOf('.');
        int wholeLength = point < 0 ? text.Length : point;
        if (grouped && wholeLength > 3)
        {
            var threes = new StringBuilder(text.Length + wholeLength / 3);
            int lead = wholeLength % 3;
            threes.Append(text, 0, lead);
            for (int i = lead; i < wholeLength; i += 3)
            {
                if (threes.Length > 0) threes.Append(',');
                threes.Append(text, i, 3);
            }
            threes.Append(text, wholeLength, text.Length - wholeLength);
            text = threes.ToString();
        }
        string? sign = "$";
        if (Region.Here is { } region) { text = region.AsWritten(text); sign = region.MoneyInFront; }
        if (dollar && sign == null) return NotCalculatedHere;
        if (!dollar)
        {
            // the minus is dropped from an amount rounded to nothing
            if (x < 0 && !zero) text = "-" + text;
            return text.Length > MostShown ? VALUE : Value.Str(text);
        }
        // A negative amount stands in brackets, one rounded to nothing too unless it was rounded to tens or more; a
        // positive one keeps room for the bracket.
        if (x >= 0 || (zero && decimals < 0)) return text.Length + 1 > MostShown - 1 ? VALUE : Value.Str(sign + text);
        return text.Length + 3 > MostShown ? VALUE : Value.Str("(" + sign + text + ")");
    }

    /// <summary>
    /// NUMBERVALUE: text read as a number with the marks the formula names. Marks between thousands go first (after
    /// the decimal mark they are #VALUE!), the decimal mark becomes a point, and each % at the end divides by 100.
    /// The marks that the formula does not name are the region's. Without a region the decimal mark is the point, and text
    /// that holds a mark between thousands is not calculated, like any text with a digit in it that is no plain number.
    /// What is left may be a date, a time or an amount of money, as in a text that arithmetic reads.
    /// </summary>
    static Value NumberValue(string text, char? decimalMark, char? groupMark)
    {
        var region = Region.Here;
        if (region != null) { decimalMark ??= region.DecimalMark; groupMark ??= region.GroupMark; }
        char d = decimalMark ?? '.';
        if (d == groupMark) return VALUE;
        var kept = new StringBuilder(text.Length);
        foreach (char c in text)
            if (c is not (' ' or '\t' or '\n' or '\r')) kept.Append(c);
        if (kept.Length == 0) return Value.Num(0);
        int percents = 0;
        while (kept.Length > 0 && kept[^1] == '%') { kept.Length--; percents++; }
        string s = kept.ToString();
        int at = s.IndexOf(d);
        string rest = at < 0 ? "" : s[(at + 1)..];
        if (rest.Contains(d) || (groupMark != null && rest.Contains(groupMark.Value))) return region == null ? VALUE : InWords();
        string whole = at < 0 ? s : s[..at];
        if (groupMark != null) whole = whole.Replace(groupMark.Value.ToString(), "");
        // A point that is neither of the formula's marks is some region's decimal mark and another's mark between thousands.
        if (d != '.' && (whole.Contains('.') || rest.Contains('.'))) return region == null ? NotCalculatedHere : InWords();
        string plain = at < 0 ? whole : whole + "." + rest;
        if (plain.Length == 0) return Value.Num(0);         // nothing but marks between thousands and % signs
        if (!Value.TryParseNumber(plain, out double n)) return region == null ? Value.NotANumber(Value.Str(plain)) : InWords();
        return Percent(n);

        Value Percent(double x) { for (int k = 0; k < percents; k++) x /= 100; return Real(x); }

        Value InWords() => region.Read(s, out double x) switch
        {
            Region.Reading.None => VALUE,
            Region.Reading.Number or Region.Reading.Date => Percent(x),
            _ => NotCalculatedHere,
        };
    }

    static readonly string[] ThaiDigits = ["ศูนย์", "หนึ่ง", "สอง", "สาม", "สี่", "ห้า", "หก", "เจ็ด", "แปด", "เก้า"];
    static readonly string[] ThaiPlaces = ["", "สิบ", "ร้อย", "พัน", "หมื่น", "แสน"];

    /// <summary>Up to six digits in Thai: ten is สิบ, twenty ยี่สิบ, a final one after other digits เอ็ด.</summary>
    static void ThaiGroup(StringBuilder text, long n, bool after)
    {
        string digits = n.ToString(CultureInfo.InvariantCulture);
        for (int i = 0; i < digits.Length; i++)
        {
            int d = digits[i] - '0', place = digits.Length - 1 - i;
            if (d == 0) continue;
            if (place == 1) text.Append(d == 1 ? "" : d == 2 ? "ยี่" : ThaiDigits[d]).Append(ThaiPlaces[1]);
            else if (place == 0) text.Append(d == 1 && (after || n > 9) ? "เอ็ด" : ThaiDigits[d]);
            else text.Append(ThaiDigits[d]).Append(ThaiPlaces[place]);
        }
    }

    /// <summary>A whole number in Thai, in groups of six digits joined by ล้าน (million).</summary>
    static void ThaiWords(StringBuilder text, BigInteger n)
    {
        if (n < 1_000_000) { ThaiGroup(text, (long)n, false); return; }
        BigInteger rest = n % 1_000_000;
        ThaiWords(text, n / 1_000_000);
        text.Append("ล้าน");
        if (rest != 0) ThaiGroup(text, (long)rest, true);
    }

    /// <summary>
    /// BAHTTEXT: an amount in Thai words, in baht and hundredths (satang), of the fifteen figures a number has.
    /// </summary>
    static Value BahtText(double x)
    {
        double amount = Value.To15(Math.Abs(x));
        BigInteger cents;
        if (amount < 9e13)
        {
            Value rounded = Round(amount, 2, 0);
            if (rounded.IsError) return rounded;
            cents = new BigInteger(Math.Round(rounded.Number * 100, MidpointRounding.AwayFromZero));
        }
        else
        {
            string figures = amount.ToString("E14", CultureInfo.InvariantCulture);          // d.dddddddddddddde+xxx
            cents = BigInteger.Parse(string.Concat(figures.AsSpan(0, 1), figures.AsSpan(2, 14)), CultureInfo.InvariantCulture)
                    * BigInteger.Pow(10, int.Parse(figures.AsSpan(17), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture) - 12);
        }
        BigInteger baht = cents / 100, satang = cents % 100;
        var text = new StringBuilder();
        // the minus stays on an amount rounded to nothing
        if (x < 0) text.Append("ลบ");
        if (cents == 0) return Value.Str(text.Append(ThaiDigits[0]).Append("บาทถ้วน").ToString());
        if (baht != 0) { ThaiWords(text, baht); text.Append("บาท"); }
        if (satang != 0) { ThaiGroup(text, (long)satang, false); text.Append("สตางค์"); }
        else text.Append("ถ้วน");
        return Value.Str(text.ToString());
    }

    static void RegisterNumberText()
    {
        // The marks are those of English: a comma between thousands, a point before decimals, a dollar sign. Another
        // region's Excel writes its own, so the results are for viewing only.
        Reg("FIXED", 1, 3, EachOf((v, call) =>
        {
            if (!ToNum(v[0], out double x, out var e)) return e;
            double decimals = 2;
            // Left out between the commas it is 2 as well; an empty cell is 0.
            if (!Omitted(v, call, 1) && !ToNum(v[1], out decimals, out e)) return e;
            bool plain = false;
            if (v.Length > 2 && !Truth(v[2], out plain)) return v[2].IsError ? v[2] : VALUE;
            return NumberAsText(x, Value.Whole(decimals), !plain, dollar: false);
        }));
        Reg("DOLLAR", 1, 2, Each(v =>
        {
            if (!ToNum(v[0], out double x, out var e)) return e;
            double decimals = 2;
            if (v.Length > 1 && !ToNum(v[1], out decimals, out e)) return e;
            return NumberAsText(x, Value.Whole(decimals), true, dollar: true);
        }));
        Reg("NUMBERVALUE", 1, 3, Each(v =>
        {
            if (!ToText(v[0], out string text, out var e)) return e;
            string? decimalMark = null, groupMark = null;
            if (v.Length > 1 && !ToText(v[1], out decimalMark, out e)) return e;
            if (v.Length > 2 && !ToText(v[2], out groupMark, out e)) return e;
            if (decimalMark is "" || groupMark is "") return VALUE;
            return NumberValue(text, decimalMark?[0], groupMark?[0]);
        }));
        Reg("BAHTTEXT", 1, 1, Each(v => ToNum(v[0], out double x, out var e) ? BahtText(x) : e));
    }
}
