using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Excel's answers at the edges of its rules: some 26,000 made-up formulas in excel-edges.txt, each entered in the
/// ordinary way, as an array formula of one cell and as a dynamic array formula. What this engine gives for use in an analysis must be Excel's
/// answer; the few that differ are listed below, each with its reason, and the test fails when one differs that is not
/// on the list and when one on the list no longer differs. Of the rest (errors, results for viewing only and what is
/// not calculated here) it is counted how many are not Excel's, and the test fails when a count grows.
/// </summary>
static partial class EdgeTests
{
    /// <summary>Numbers may differ by this share: the last figures of what is worked out in many steps.</summary>
    internal const double LastFigures = 1e-12;

    /// <summary>What is found by a search is as good as the search: Excel stops its own earlier than this engine does.</summary>
    internal static double Allowed(string formula) =>
        formula.Contains("XIRR(", StringComparison.Ordinal) ? 1e-7 :
        formula.Contains("YIELD(", StringComparison.Ordinal) || formula.Contains("RATE(", StringComparison.Ordinal) || formula.Contains("IRR(", StringComparison.Ordinal) ? 1e-8 : LastFigures;

    /// <summary>
    /// Answers given for use that are not Excel's, by their reason. This engine is more accurate in each, or says that
    /// it has no answer where Excel shows one that is none.
    /// </summary>
    static readonly Dictionary<string, string> Differ = Listed(
        ("the mean or the spread of the true total: Excel rounds each sum on the way",
        [
            "AVERAGE(G1:H3)", "SUBTOTAL(1,G1:H3)", "SUBTOTAL(101,G1:H3)", "SUBTOTAL(1,G1:G3,H1:H3)", "_xlfn.AGGREGATE(1,0,G1:H3)", "_xlfn.AGGREGATE(1,1,G1:H3)",
            "_xlfn.AGGREGATE(1,2,G1:H3)", "_xlfn.AGGREGATE(1,3,G1:H3)", "_xlfn.AGGREGATE(1,4,G1:H3)", "_xlfn.AGGREGATE(1,5,G1:H3)", "_xlfn.AGGREGATE(1,6,G1:H3)",
            "_xlfn.AGGREGATE(1,7,G1:H3)", "_xlfn.STDEV.S(0.1,0.1,0.1)", "_xlfn.VAR.S(1000000000000000+0.3,1000000000000000+0.3,1000000000000000+0.3)",
            """AVERAGEIF(C1:C3,"<>9")""", """AVERAGEIFS(C1:C3,C1:C3,"<>9")""",
        ]),
        ("the exact total of the numbers: Excel loses what is small beside the largest of them",
        [
            "SUM(10000000000000000,1,-10000000000000000)", "SUM(G1:H3)", "SUM(G1:G3,H1:H3)", "SUM(G1:H1,G2:H2,G3:H3)", "SUBTOTAL(9,G1:H3)", "SUBTOTAL(109,G1:H3)", "SUBTOTAL(9,G1:G3,H1:H3)",
            "_xlfn.AGGREGATE(9,0,G1:H3)", "_xlfn.AGGREGATE(9,1,G1:H3)", "_xlfn.AGGREGATE(9,2,G1:H3)", "_xlfn.AGGREGATE(9,3,G1:H3)", "_xlfn.AGGREGATE(9,4,G1:H3)", "_xlfn.AGGREGATE(9,5,G1:H3)",
            "_xlfn.AGGREGATE(9,6,G1:H3)", "_xlfn.AGGREGATE(9,7,G1:H3)", "_xlfn.LET(_xlpm.a,G1:G3,SUM(_xlpm.a))", "IMSUM(C1:C3)",
        ]),
        ("the numbers cancel out as they are written: Excel shows what the binary fractions nearest to them leave",
        [
            """IMSUM("0.1+0.2i","0.3-0.7i","-0.4+0.5i")""",
        ]),
        ("Excel loses figures to a rate close to nothing, or over very many periods",
        [
            "EFFECT(0.05,10000000000)", "FV(0.0000000001,10,-100,-500,1)", "PV(0.0000000001,10,-100,1000)", "PV(0.000000001,10,-100,1000,1)", "DDB(2400,300,1000000,500000)",
        ]),
        ("the difference of the two prices as they are written: Excel keeps eleven figures of it",
        [
            "YIELDMAT(DATE(2008,2,15),DATE(2008,4,13),DATE(2007,11,11),0,100.0123,1)",
        ]),
        ("there is such a yield: Excel gives its search up",
        [
            "YIELD(DATE(2008,2,15),DATE(2016,11,15),0.0575,1000000,100,2,0)",
        ]),
        ("beyond the largest number: Excel shows a number that is not the answer",
        [
            """IMEXP("750+i")""", """IMEXP("1E+10+i")""", """IMEXP("12345678901234567890+i")""",
        ]),
        ("a part of the answer is known to no figure at all (the argument is too far from nothing): Excel shows 0",
        [
            """_xlfn.IMCOT("134217728")""", """_xlfn.IMCOT("9.99999999999999E+307")""",
        ]),
        ("Excel shows an interval of no width where it finds none",
        [
            "_xlfn.FORECAST.ETS.CONFINT(7.5,{3,1,4,1,5,9,2,6},{1,2,3,4,5,6,7,8})",
        ]),
        ("a complex number whose parts are very small or very large: Excel loses it on the way",
        [
            """_xlfn.IMCOT("1E-300i")""", """_xlfn.IMCOT("1E-160+1E-160i")""", """_xlfn.IMCSC("1E-300i")""", """_xlfn.IMCSC("1E-160+1E-160i")""",
            """_xlfn.IMCSCH("1E-300i")""", """_xlfn.IMCSCH("1E-160+1E-160i")""", """IMLN("1E+154+1E+154i")""", """IMLN("1E-160+1E-160i")""",
            """IMLOG10("1E+154+1E+154i")""", """IMLOG10("1E-160+1E-160i")""", """IMLOG2("1E+154+1E+154i")""", """IMLOG2("1E-160+1E-160i")""",
            """IMSIN("1E-300i")""", """IMSIN("1E-160+1E-160i")""", """IMSQRT("1E-300")""", """IMSQRT("1E-300i")""",
            """IMSQRT("9.99999999999999E+307")""", """IMSQRT("1E+154+1E+154i")""", """IMSQRT("1E-160+1E-160i")""",
            """IMPRODUCT("1E+200","1E+200","1E-200i")""",
        ]),
        ("a complex number: right to the last figure here, and to eight to fifteen figures in Excel",
        [
            """_xlfn.IMCOT("0.001-0.002i")""", """_xlfn.IMCOT("1E-5-1E-5i")""", """_xlfn.IMCOT("0.0001i")""", """_xlfn.IMCSC("0.001-0.002i")""",
            """_xlfn.IMCSC("1E-5-1E-5i")""", """_xlfn.IMCSC("0.0001i")""", """_xlfn.CONCAT(_xlfn.IMCSC({"1+i","2-i"}))""",
            """_xlfn.CONCAT(_xlfn.IMCSCH({"1+i","2-i"}))""", """IMSIN("1E-5-1E-5i")""", """IMPOWER("1+i",100)""", """IMPOWER("i",2)""",
            """IMPOWER("0.5+0.5i",1000)""", """IMPOWER("1+i",-100)""", """IMPOWER("1.0000001",1000000000)""",
            """_xlfn.CONCAT(IMPOWER("1+i",{1,2,3}))""",
        ]));

    internal static Dictionary<string, string> Listed(params (string Reason, string[] Formulas)[] groups) =>
        groups.SelectMany(g => g.Formulas.Select(f => (f, g.Reason))).ToDictionary(p => p.f, p => p.Reason, StringComparer.Ordinal);

    /// <summary>The most answers that may be otherwise than Excel's among those that are not for use: as many as there are now.</summary>
    static readonly Dictionary<Judged, int> Most = new() { [Judged.OtherError] = 215, [Judged.NotCalculated] = 1207, [Judged.Viewing] = 190, [Judged.Other] = 176 };

    public static void All() => T.Run("Excel's answers at the edges of its rules", Edges);

    sealed record Case(Sheet Sheet, int Row, string Formula, string[] Answers);

    internal enum Judged { Same, Close, Other, OtherError, NotCalculated, ErrorHere, Viewing }

    static void Edges()
    {
        // As in Excel's own workbook: ZX, ZZ, and a place of its own with room to fill for each dynamic one.
        static int Column(int kind, int row) => kind switch { 0 => 699, 1 => 701, _ => 710 + 20 * ((row + 1) % 12) };
        var book = new Workbook();
        var cases = new List<Case>();
        Sheet? sheet = null;
        var names = new List<(string Name, string RefersTo)>();
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "excel-edges.txt")))
        {
            if (line[0] == '#') continue;
            string[] parts = line.Split('\t');
            if (parts[0] == "name") names.Add((parts[1], parts[2]));
            else if (parts[0] == "sheet") { sheet = book.AddSheet(parts[1]); sheet.SetHiddenRows([], false); }
            else if (char.IsAsciiDigit(parts[0][0])) cases.Add(new Case(sheet!, int.Parse(parts[0], CultureInfo.InvariantCulture) - 1, parts[1], parts.Length == 3 ? [parts[2], parts[2], parts[2]] : parts[2..]));
            else
            {
                var (row, col) = Book.At(parts[0]);
                if (parts[1][0] == '=') sheet!.SetFormula(row, col, parts[1]);
                else sheet!.SetValue(row, col, Read(parts[1]));
            }
        }
        foreach (var (name, refersTo) in names) book.DefineName(name, "=" + refersTo);
        foreach (var c in cases)
        {
            c.Sheet.SetFormula(c.Row, Column(0, c.Row), "=" + c.Formula, FormulaKind.Ordinary);
            c.Sheet.SetFormula(c.Row, Column(1, c.Row), "=" + c.Formula, FormulaKind.Fixed, 1, 1);
            c.Sheet.SetFormula(c.Row, Column(2, c.Row), "=" + c.Formula, FormulaKind.Dynamic);
        }
        book.Recalculate();

        int asked = 0, again = 0, usable = 0;
        var counts = new int[7];
        var unexpected = new List<string>();
        var listed = new HashSet<string>(StringComparer.Ordinal);
        var lines = new List<string>();
        foreach (var c in cases)
        {
            for (int kind = 0; kind < 3; kind++)
            {
                int col = Column(kind, c.Row);
                string there = c.Answers[kind];
                if (there == "?") { again++; continue; }
                // The sign of a currency is the region's: Excel ran in one that writes £, and this engine writes $.
                if (c.Formula.Contains("DOLLAR(", StringComparison.Ordinal)) there = there.Replace('£', '$');
                asked++;
                Value here = c.Sheet.GetValue(c.Row, col);
                bool forUse = c.Sheet.GetState(c.Row, col).Usable;
                if (forUse) usable++;
                var judged = Judge(here, there, Allowed(c.Formula));
                // Formerly approved as a more accurate yield. The computed number is
                // still required, but no reader may use it where Excel took an error.
                if (c.Formula.StartsWith("YIELD(", StringComparison.Ordinal) && Differ.ContainsKey(c.Formula))
                {
                    T.True(here.IsNumber && !forUse && judged == Judged.Viewing, $"Expected a held yield, Excel {there}, here {Book.Show(here)}");
                    listed.Add(c.Formula);
                    continue;
                }
                if (!forUse || judged is Judged.Same or Judged.Close or Judged.ErrorHere) counts[(int)judged]++;
                if (judged is Judged.Same or Judged.Close) continue;
                string what = $"{c.Sheet.Name}!{c.Row + 1} ={c.Formula}{(kind == 0 ? "" : kind == 1 ? " (array)" : " (dynamic)")}: Excel {there}, here {Book.Show(here)}";
                lines.Add($"{judged}{(forUse ? " for use" : "")}\t{what}");
                if (!forUse && judged != Judged.ErrorHere) continue;
                if (Differ.ContainsKey(c.Formula)) listed.Add(c.Formula);
                else unexpected.Add(what);
            }
        }
        if (Environment.GetEnvironmentVariable("EDGE_DIFFERENCES") is { Length: > 0 } file) File.WriteAllLines(file, lines);
        T.Note($"{cases.Count} formulas, {asked} answers of Excel's ({again} where Excel gives none): {counts[0]} the same to fifteen figures, {counts[1]} close; " +
               $"{usable} given for use, of which {listed.Count} formulas differ for a listed reason; not Excel's and not for use: {counts[(int)Judged.OtherError]} another error, " +
               $"{counts[(int)Judged.NotCalculated]} not calculated here, {counts[(int)Judged.Viewing]} a value for viewing only where Excel has an error, {counts[(int)Judged.Other]} another value for viewing only.");
        T.True(unexpected.Count == 0, $"{unexpected.Count} answers are not Excel's: " + string.Join("; ", unexpected.Take(12)));
        var stale = Differ.Keys.Where(k => !listed.Contains(k)).ToList();
        T.True(stale.Count == 0, "listed as differing, but they agree now: " + string.Join("; ", stale));
        foreach (var (what, most) in Most) T.True(counts[(int)what] <= most, $"{what}: {counts[(int)what]} answers that are not for use are not Excel's, where there were {most}");
    }

    /// <summary>A value as the file writes it: a number, TRUE or FALSE, text in quotation marks, an error.</summary>
    internal static Value Read(string text) => text switch
    {
        "TRUE" or "FALSE" => Value.Bool(text == "TRUE"),
        ['"', ..] => Value.Str(Quoted(text)),
        ['#', ..] when Value.TryParseError(text, out var code) => Value.Err(code),
        _ => Value.Num(double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)),
    };

    /// <summary>A text as the file writes it, as JSON does; half of an emoji too, which the reader of .NET refuses.</summary>
    static string Quoted(string text) => text.Contains("\\ud", StringComparison.OrdinalIgnoreCase)
        ? Escapes().Replace(text[1..^1], m => m.Value[1] switch { 'u' => ((char)Convert.ToInt32(m.Value[2..], 16)).ToString(), 'n' => "\n", 'r' => "\r", 't' => "\t", 'b' => "\b", 'f' => "\f", char c => c.ToString() })
        : JsonSerializer.Deserialize<string>(text)!;

    [GeneratedRegex(@"\\(u[0-9a-fA-F]{4}|.)")]
    private static partial Regex Escapes();

    /// <summary>
    /// Whether two numbers differ by no more than this share. Of a rate that is nothing Excel shows how far off its search ended, as
    /// -4.3E-10 for RATE(12,-100,1200), and this engine shows 0.
    /// </summary>
    static bool Near(double here, double there, double allowed) =>
        Math.Abs(here - there) <= allowed * Math.Max(Math.Abs(here), Math.Abs(there)) || allowed > LastFigures && here == 0 && Math.Abs(there) <= 1e-8;

    internal static Judged Judge(Value here, string there, double allowed)
    {
        if (here.IsError)
        {
            if (Value.ErrorText(here.Error) == there) return Judged.Same;
            return here.Error == ErrorCode.Unsupported ? Judged.NotCalculated : there[0] == '#' ? Judged.OtherError : Judged.ErrorHere;
        }
        if (there[0] == '#') return Judged.Viewing;
        Value want = Read(there);
        if (want.IsNumber && here.IsNumber)
        {
            if (here.Number == want.Number || Value.To15(here.Number) == Value.To15(want.Number)) return Judged.Same;
            return Near(here.Number, want.Number, allowed) ? Judged.Close : Judged.Other;
        }
        if (want.IsBoolean) return here.IsBoolean && here.Boolean == want.Boolean ? Judged.Same : Judged.Other;
        if (!want.IsText || !(here.IsText || here.IsEmpty)) return Judged.Other;
        string text = here.IsEmpty ? "" : here.Text;
        if (text == want.Text) return Judged.Same;
        // A list written out by ARRAYTOTEXT: its numbers may differ in their last figures as numbers in cells may.
        if (text.StartsWith('{') && want.Text.StartsWith('{')) return SameLists(text, want.Text, allowed) ? Judged.Close : Judged.Other;
        // A complex number is text: its parts may differ in their last figures as numbers may.
        if (!Complex(text, out double re1, out double im1, out char unit1) || !Complex(want.Text, out double re2, out double im2, out char unit2) || unit1 != unit2) return Judged.Other;
        double size = Math.Max(Math.Max(Math.Abs(re1), Math.Abs(im1)), Math.Max(Math.Abs(re2), Math.Abs(im2)));
        return Math.Max(Math.Abs(re1 - re2), Math.Abs(im1 - im2)) <= allowed * size ? Judged.Close : Judged.Other;
    }

    [GeneratedRegex(@"-?\d+(\.\d+)?(E[+-]?\d+)?")]
    private static partial Regex Figures();

    static bool SameLists(string here, string there, double allowed)
    {
        if (Figures().Replace(here, "0") != Figures().Replace(there, "0")) return false;
        var ours = Figures().Matches(here);
        var theirs = Figures().Matches(there);
        for (int i = 0; i < ours.Count; i++)
        {
            double x = double.Parse(ours[i].Value, CultureInfo.InvariantCulture), y = double.Parse(theirs[i].Value, CultureInfo.InvariantCulture);
            if (!Near(x, y, allowed)) return false;
        }
        return true;
    }

    /// <summary>The parts of complex text: a, bi or a+bi, with i or j.</summary>
    static bool Complex(string s, out double re, out double im, out char unit)
    {
        re = im = 0;
        unit = ' ';
        if (s.Length == 0) return false;
        static bool Part(string t, out double x)
        {
            x = t is "" or "+" ? 1 : -1;
            return t is "" or "+" or "-" || double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out x);
        }
        if (s[^1] is not ('i' or 'j')) return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out re);
        unit = s[^1];
        string body = s[..^1];
        int at = -1;
        for (int i = body.Length - 1; i > 0 && at < 0; i--)
            if (body[i] is '+' or '-' && body[i - 1] != 'E') at = i;
        return at < 0 ? Part(body, out im) : double.TryParse(body[..at], NumberStyles.Float, CultureInfo.InvariantCulture, out re) && Part(body[at..], out im);
    }
}
