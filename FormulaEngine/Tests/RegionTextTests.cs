using System.Globalization;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Text read as Excel reads it in the region of the person at the computer (Region): against what Excel answered to some 870 texts in
/// twenty-two regions (excel-regions.txt), and where formulas count, add and look up.
/// </summary>
static class RegionTextTests
{
    public static void All()
    {
        T.Run("some 870 texts as Excel reads them in twenty-two regions", Readings);
        T.Run("text dates in counts, sums and lookups, with the region known", Uses);
        T.Run("dates and times written by TEXT, with the region known", Moments);
    }

    /// <summary>The regions of excel-regions.txt by name.</summary>
    public static readonly Dictionary<string, Region> Regions = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "excel-regions.txt"))
        .Where(line => line.StartsWith("region\t", StringComparison.Ordinal)).Select(line => line.Split('\t'))
        .ToDictionary(f => f[1], f => new Region(f[2], f[3] == "month", f[4], f[5], f[6], f[7], f[8] == "behind", f[9].Split(' ')));

    static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    static void Readings()
    {
        var names = Regions.Keys.ToArray();
        var asked = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "excel-regions.txt")).Where(line => line.StartsWith("text\t", StringComparison.Ordinal))
            .Select(line => line.Split('\t')).ToArray();
        T.True(asked.Length > 850 && names.Length == 22, "the table is whole");
        int points = 0, left = 0, same = 0;
        for (int region = 0; region < names.Length; region++)
        {
            var b = new Book { W = { Region = Regions[names[region]] } };
            string[] formulas = ["=A{0}*1", "=VALUE(A{0})", "=DATEVALUE(A{0})", "=TIMEVALUE(A{0})", "=COUNTIF(A{0},B{0})"];
            for (int i = 0; i < asked.Length; i++)
            {
                b.S.SetText(i, 0, asked[i][1]);
                for (int f = 0; f < formulas.Length; f++) b.S.SetFormula(i, f + 1, string.Format(CultureInfo.InvariantCulture, formulas[f], i + 1));
            }
            b.Calc();
            for (int i = 0; i < asked.Length; i++)
            {
                string text = asked[i][1], excel = asked[i][2 + region];
                if (excel == "?") continue;
                string what = $"{names[region]} \"{text}\", Excel {excel}";
                string plain = excel, date = "!";
                if (excel.Split(';') is [var first, var second]) { plain = first; date = second; }
                else if (excel.TrimStart('v') is ['d' or 'y', ..] moment) date = moment;
                bool frontOnly = plain[0] == 'v';
                plain = plain.TrimStart('v');
                bool noYear = date[0] == 'y';
                Value star = b.S.GetValue(i, 1), value = b.S.GetValue(i, 2), day = b.S.GetValue(i, 3), time = b.S.GetValue(i, 4), count = b.S.GetValue(i, 5);
                // Written in a way that is left alone (Region): the 29th of February without its year, which 2026 has not, and what Excel reads oddly.
                if (LeftAlone.Contains(text) && value.Error == ErrorCode.Unsupported) { left++; Left(day, what); Left(time, what); continue; }
                if (Value.TryParseNumber(text, out double point))
                {
                    // A number with a decimal point is that number in every region: StatsDirect writes numbers so.
                    if (plain == "!" || Number(plain.TrimStart('d', 'y')) != point) points++; else same++;
                    Is(star, point, what); Is(value, point, what + " (VALUE)");
                }
                else if (noYear && plain[0] is 'y' or 'd') { left++; Left(frontOnly ? value : star, what); Left(value, what); }
                else if (plain == "!") { same++; None(star, what); None(value, what + " (VALUE)"); }
                else
                {
                    same++;
                    double expected = Number(plain.TrimStart('d'));
                    if (frontOnly) None(star, what);
                    else { Is(star, expected, what); Is(count, 1, what + " (COUNTIF)"); }
                    Is(value, expected, what + " (VALUE)");
                }
                if (date == "!") { None(day, what + " (DATEVALUE)"); None(time, what + " (TIMEVALUE)"); }
                else if (noYear) { Left(day, what + " (DATEVALUE)"); Left(time, what + " (TIMEVALUE)"); }
                else
                {
                    double moment = Number(date[1..]);
                    Is(day, Math.Floor(moment), what + " (DATEVALUE)"); Is(time, moment - Math.Floor(moment), what + " (TIMEVALUE)");
                }
            }
        }
        Console.WriteLine($"  regions: {same} as Excel; {left} name no year and are left; {points} with a decimal point are read so");

        static void Is(in Value v, double expected, string what) =>
            T.True(v.IsNumber && Math.Abs(v.Number - expected) <= 1e-15 * Math.Max(1, Math.Abs(expected)) * 4, $"{what}: got {Book.Show(v)}");
        static void None(in Value v, string what) => T.True(v.Error == ErrorCode.Value, $"{what}: expected #VALUE!, got {Book.Show(v)}");
        static void Left(in Value v, string what) => T.True(v.Error == ErrorCode.Unsupported, $"{what}: should be left uncalculated, got {Book.Show(v)}");
    }

    static readonly HashSet<string> LeftAlone =
        ["29/2", "2/29", "Feb 29", "10:30: 25/12/1979", "1979年12月25日", "12月25日", "1979年12月", "1979/12/25(火)", "昭和54年12月25日", "午後2:05"];

    /// <summary>Formulas that are left uncalculated on purpose: a format's part for text, a date without its year, a part of a complex number with letters in it.</summary>
    static readonly HashSet<string> LeftFormulas =
        ["=TEXT(\"abc\",\"0;0;0;'@'\")", "=TEXT(\"abc\",\"0;0;0;x@y\")", "=TEXT(\"5\",\"0;0;0;x@y\")", "=TEXT(\"\",\"0;0;0;x@\")", "=IMABS(\"Dec 1979\")", "=NUMBERVALUE(\"1 1/2\")"];

    /// <summary>A number goes into a text with a decimal point in every region, as StatsDirect writes numbers.</summary>
    static readonly HashSet<string> WithPoint = ["=1234.5&\"\"", "=ARRAYTOTEXT({1234.5})", "=TEXTJOIN(\",\",TRUE,1234.5)", "=IMSUM(\"1,234\",1)"];

    static void Uses()
    {
        T.Covers("DATEVALUE TIMEVALUE VALUE");
        string[] names = ["en_GB", "en_US", "de_DE", "sv_SE", "de_CH", "da_DK", "pl_PL"];
        var books = names.Select(name => new Book { W = { Region = Regions[name] } }).ToArray();
        var cells = books[0];
        string[] texts = ["25/12/1979", "1979-12-25", "25 Dec 1979", "x"];
        for (int i = 0; i < 5; i++) cells.S.SetNumber(i, 1, 1 << i);
        for (int i = 0; i < 4; i++) cells.S.SetText(i, 0, texts[i]);
        cells.S.SetNumber(4, 0, 29214);
        int same = 0, left = 0;
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "excel-region-uses.txt")))
        {
            if (line.StartsWith('#')) continue;
            var f = line.Split('\t');
            if (f[0] == "cells") Same(cells, f[1], f[2], "Windows");
            else for (int region = 0; region < names.Length; region++) Same(books[region], f[0], f.Length == 2 ? f[1] : f[1 + region], names[region]);
        }
        Console.WriteLine($"  uses: {same} as Excel; {left} left");

        void Same(Book b, string formula, string excel, string where)
        {
            Value v = b.Eval(formula);
            bool english = where is "en_GB" or "en_US" or "Windows";
            if (v.IsError && v.Error == ErrorCode.Unsupported)
            {
                left++;
                T.True(LeftFormulas.Contains(formula) || (!english && (formula.StartsWith("=TEXT(") || formula.StartsWith("=DOLLAR("))), $"{where} {formula}: Excel {excel}, not calculated here");
                return;
            }
            if (WithPoint.Contains(formula) && where is not ("en_GB" or "en_US" or "de_CH")) { T.Same(v.Text, formula.Contains("IMSUM") ? "2.234" : "1234.5", where + " " + formula); return; }
            // Excel takes 1979-12-25i for a day of this year and i.
            if (formula == "=IMAGINARY(\"1979-12-25i\")") { T.True(v.IsError, formula); return; }
            same++;
            T.True(IsExcels(v, excel), $"{where} {formula}: Excel {excel}, got {Book.Show(v)}");
        }
    }

    static bool IsExcels(Value v, string excel) => excel switch
    {
        "TRUE" => v.IsBoolean && v.Boolean, "FALSE" => v.IsBoolean && !v.Boolean,
        ['#', ..] => v.IsError && Value.ErrorText(v.Error) == excel,
        ['"', .. var text] => v.IsText && v.Text == text,
        _ => v.IsNumber && Math.Abs(v.Number - Number(excel)) <= 1e-13 * Math.Max(1, Math.Abs(v.Number)),
    };

    /// <summary>TEXT with yyyy, mmm, h:mm AM/PM and their like.</summary>
    static void Moments()
    {
        var books = new[] { "en_GB", "en_US", "en_CA" }.ToDictionary(name => name, name => new Book { W = { Region = Regions[name] } });
        string[] numbers = [];
        int left = 0;
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "excel-text-dates.txt")))
        {
            var f = line.Split('\t');
            if (line.StartsWith('#')) continue;
            if (f[0] == "numbers") { numbers = f[2..]; continue; }
            foreach (var (name, b) in books)
            {
                if (f[0] is not ("all" or "one") && f[0] != name) continue;
                if (f[1].StartsWith('=')) Same(name, b, f[1], f[2]);
                else for (int i = 0; i < numbers.Length; i++) Same(name, b, $"=TEXT({numbers[i]},\"{f[1].Replace("\"", "\"\"")}\")", f[2 + i]);
            }
        }
        Console.WriteLine($"  dates and times in TEXT: {left} left");

        void Same(string name, Book b, string formula, string excel)
        {
            Value v = b.Eval(formula);
            if (v.IsError && v.Error == ErrorCode.Unsupported)
            {
                left++;
                // Parts of a second, letters that are no code, and AM and PM where Excel was not asked how it writes them.
                T.True(formula.Contains(".0") || formula.Contains("a/p") || formula.Contains("mmmmmm") || formula.Contains('[') || (name == "en_CA" && formula.Contains("am/pm", StringComparison.OrdinalIgnoreCase)), $"{name} {formula}: Excel {excel}, not calculated here");
            }
            else T.True(excel.StartsWith('#') ? v.IsError && Value.ErrorText(v.Error) == excel : v.IsText && v.Text == excel, $"{name} {formula}: Excel {excel}, got {Book.Show(v)}");
        }
    }
}
