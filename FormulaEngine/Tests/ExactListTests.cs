using System.Globalization;
using System.Text.RegularExpressions;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Lists of numbers that cancel out or lie far apart in size, however unlikely they are, beside answers worked out in whole fractions
/// (exact-lists.py). A result that analyses may use is right to the last figure or two; what the engine cannot vouch for it withholds. The
/// first cases are those of the second review of 1.4.0, findings 8 to 12.
/// </summary>
static class ExactListTests
{
    public static void All()
    {
        T.Run("sums that all but cancel and numbers far apart in size: the cases of the second review", Reviewed);
        T.Run("means, spreads, lines and tests of 300 pairs of lists: the answers of exact fractions", Pairs);
        T.Run("LINEST with its statistics and TREND of 200 sets of variables: the answers of exact fractions", Fits);
    }

    static double Number(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
    static double[] List(string s) => Array.ConvertAll(s.Split(' '), Number);

    static Book Columns(params double[][] columns)
    {
        var b = new Book();
        for (int c = 0; c < columns.Length; c++)
            for (int r = 0; r < columns[c].Length; r++) b.S.SetNumber(r, c, columns[c][r]);
        return b;
    }

    static void Reviewed()
    {
        // Each formula with its answer; ≈ before it: for viewing only, and so is what follows from it.
        void Hold(double[][] columns, params (string Formula, double Answer)[] cases)
        {
            var b = Columns(columns);
            for (int i = 0; i < cases.Length; i++) b.F($"H{i + 1}", "=" + cases[i].Formula.TrimStart('≈')).F($"I{i + 1}", $"=H{i + 1}*2");
            b.Calc();
            for (int i = 0; i < cases.Length; i++)
            {
                var (formula, answer) = cases[i];
                Value v = b.V($"H{i + 1}");
                T.True(v.Kind == ValueKind.Number && Math.Abs(v.Number - answer) <= 3e-14 * Math.Abs(answer), $"{formula}: {v}, not {answer:R}");
                T.Same(b.Usable($"H{i + 1}"), !formula.StartsWith('≈'), $"{formula}: whether analyses may use it");
                T.Same(b.Usable($"I{i + 1}"), !formula.StartsWith('≈'), $"{formula}: whether analyses may use what follows from it");
            }
        }
        const double Paired = 0.102728078858399;
        Hold([[1e200, 1, 2, 3], [1e200, 0, 0, 0]], ("T.TEST(A1:A4,B1:B4,2,1)", Paired), ("TTEST(A1:A4,B1:B4,2,1)", Paired), ("T.TEST(B1:B4,A1:A4,1,1)", Paired / 2));
        Hold([[0, 1, 2, 3], [0, 0, 0, 0]], ("T.TEST(A1:A4,B1:B4,2,1)", Paired));
        // In whatever order the pairs stand.
        foreach (int[] order in new int[][] { [0, 1, 2, 3], [0, 2, 1, 3], [3, 2, 1, 0], [1, 0, 3, 2], [2, 3, 0, 1] })
            Hold([Array.ConvertAll(order, i => new[] { -1e20, 1, 1e20, -1 }[i]), Array.ConvertAll(order, i => new[] { 1e20, 1, 1e20, -1 }[i])],
                ("COVARIANCE.S(A1:A4,B1:B4)", 2.0 / 3), ("COVAR(A1:A4,B1:B4)", 0.5), ("SLOPE(B1:B4,A1:A4)", 1e-40), ("SLOPE(A1:A4,B1:B4)", 2e-40), ("CORREL(A1:A4,B1:B4)", Math.Sqrt(2) * 1e-40));
        Hold([[0, 1, 1e14], [0, 1, 99999999999999]], ("≈STEYX(B1:B3,A1:A3)", 0.707106781186551 * 1e-14), ("SLOPE(B1:B3,A1:A3)", 1 - 1e-14), ("INTERCEPT(A1:A3,A1:A3)", 0), ("STEYX(A1:A3,A1:A3)", 0));
        Hold([[0, 1, 1e32], [0, 2, 1e32]], ("INTERCEPT(B1:B3,A1:A3)", 0.5), ("FORECAST.LINEAR(1,B1:B3,A1:A3)", 1.5), ("≈STEYX(B1:B3,A1:A3)", 0.7071067811865476),
            ("INDEX(LINEST(B1:B3,A1:A3),1,2)", 0.5), ("TREND(B1:B3,A1:A3,1)", 1.5));
        Hold([[1e300, 1e-40, -1e300]], ("Z.TEST(A1:A3,0,1E-40)", 0.2818514308253865), ("ZTEST(A1:A3,0,1E-40)", 0.2818514308253865), ("AVERAGE(A1:A3)", 1e-40 / 3));
        Hold([[0, 1e-170], [0, 1]], ("F.TEST(A1:A2,B1:B2)", 1.2732395447351628e-170), ("FTEST(B1:B2,A1:A2)", 1.2732395447351628e-170));
        // On a line through every point, the residual is 0 and may be used; numbers of one value have none.
        Hold([[1, 2, 3, 1e15], [32, 34, 36, 2e15 + 30]], ("STEYX(B1:B4,A1:A4)", 0), ("RSQ(B1:B4,A1:A4)", 1), ("FORECAST.LINEAR(-15,B1:B4,A1:A4)", 0));
        Hold([[7.3, -7.1]], ("MEDIAN(A1:A2)", 0.10000000000000009), ("QUARTILE.INC(A1:A2,2)", 0.10000000000000009));
        // A sample without any spread beside one whose own is lost in its size.
        var none = Columns([1e170, 1e170], [1, 2]);
        none.F("D1", "=T.TEST(A1:A2,B1:B2,2,3)").F("D2", "=T.TEST(A1:A2,B1:B2,2,2)").F("D3", "=T.TEST(A1:A2,A1:A2,2,3)").Calc();
        T.True(!none.Usable("D1") && !none.Usable("D2"), $"T.TEST where the spread cannot be held: {none.V("D1")}, {none.V("D2")}");
        T.True(none.V("D3").IsError, $"T.TEST of numbers that are all the same: {none.V("D3")}");
    }

    static IEnumerable<string[]> Table(string kind) => File.ReadLines(Path.Combine(AppContext.BaseDirectory, "exact-lists.txt")).Select(line => line.Split('\t')).Where(line => line[0] == kind);

    /// <summary>Whether the engine gives the answer. It may withhold one; a wrong one that analyses may use is a fault.</summary>
    static bool Given(Book b, string cell, string formula, string answer, double tolerance, Func<string> data)
    {
        Value v = b.V(cell);
        bool usable = b.Usable(cell);
        string Where() => $"{formula}: {v}{(usable ? "" : ", for viewing only")}, exactly {answer}; {data()}";
        if (answer == "none") { T.True(v.IsError || !usable, Where()); return true; }
        // The table holds numbers that no double holds: more than 10^308, and those so small that a worksheet shows 0 for them, for viewing only.
        double exact = Number(answer);
        if (double.IsInfinity(exact)) { T.True(v.IsError || !usable, Where()); return true; }
        if (!usable) return false;
        bool least = Math.Abs(exact) < 2.2250738585072e-308 && answer.Split('e', 'E')[0].Any(c => c is >= '1' and <= '9');
        T.True(!least && v.Kind == ValueKind.Number && Math.Abs(v.Number - exact) <= tolerance * Math.Abs(exact), Where());
        return true;
    }

    static void Pairs()
    {
        string[] formulas = Table("formulas").Single()[1..];
        int withheld = 0, all = 0, ordinary = 0;
        var withheldOfOrdinary = new Dictionary<string, int>();
        foreach (string[] line in Table("pair"))
        {
            double[] x = List(line[1]), y = List(line[2]);
            // Lists without a number whose square is near the ends of the range of a double.
            bool plain = x.Concat(y).All(v => v == 0 || Math.Abs(v) is > 1e-120 and < 1e120);
            var b = Columns(x, y, [Number(line[3]), Number(line[4]), Number(line[5])]);
            string Cells(string formula) => Regex.Replace(formula, @"\b(x|y|at|sigma|p)\b", m => m.Value switch { "x" => $"A1:A{x.Length}", "y" => $"B1:B{x.Length}", "at" => "C1", "sigma" => "C2", _ => "C3" });
            for (int f = 0; f < formulas.Length; f++) b.S.SetFormula(9 + f, 4, "=" + Cells(formulas[f]));
            b.Calc();
            for (int f = 0; f < formulas.Length; f++)
            {
                // AVERAGE gives 0 where Excel's last addition does.
                if (formulas[f] == "AVERAGE(x)" && Math.Abs(Number(line[6])) < 1e-12 * x.Max(Math.Abs)) continue;
                all++;
                if (plain) ordinary++;
                if (!Given(b, $"E{10 + f}", formulas[f], line[6 + f], formulas[f].Contains(".TEST(", StringComparison.Ordinal) ? 1e-12 : 5e-16, () => $"x {line[1]}, y {line[2]}, at {line[3]}, sigma {line[4]}, p {line[5]}"))
                {
                    withheld++;
                    if (plain) withheldOfOrdinary[formulas[f]] = withheldOfOrdinary.GetValueOrDefault(formulas[f]) + 1;
                }
            }
        }
        // STEYX next to a line, tests of numbers that differ by their rounding alone, totals of long numbers that all but cancel out, and LINEST and
        // TREND outside their range. Of the others those whose answer, or a step of it, is less than any number. Since 31 December 2026 also what is made of a list
        // whose numbers are all the same, or the same but for their last figures: Excel has an error there, or a number, by the last figure of its mean.
        int some = withheldOfOrdinary.Values.Sum();
        T.Note($"{withheld} of {all} answers are withheld; of lists without very large and very small numbers {some} of {ordinary}: " + string.Join(", ", withheldOfOrdinary.OrderByDescending(w => w.Value).Select(w => $"{w.Key} {w.Value}")));
        T.True(all > 12000 && withheld < 0.13 * all && some < 0.09 * ordinary, $"{withheld} of {all} answers are withheld, {some} of {ordinary} of ordinary lists");
    }

    static void Fits()
    {
        int withheld = 0, all = 0;
        foreach (string[] line in Table("fit"))
        {
            double[] y = List(line[1]), at = List(line[4]);
            double[][] xs = Array.ConvertAll(line[2].Split(';'), List);
            bool constant = line[3] == "True", statistics = line.Any(part => part.StartsWith("2,", StringComparison.Ordinal));
            var b = Columns([y, .. xs]);
            for (int j = 0; j < xs.Length; j++) b.S.SetNumber(19, 1 + j, at[j]);
            char last = (char)('A' + xs.Length);
            string ranges = $"A1:A{y.Length},B1:{last}{y.Length}";
            for (int f = 5; f < line.Length; f++)
            {
                string place = line[f].Split(' ')[0];
                b.S.SetFormula(29 + f, 8, place == "trend" ? $"=TREND({ranges},B20:{last}20,{(constant ? "TRUE" : "FALSE")})" : $"=INDEX(LINEST({ranges},{(constant ? "TRUE" : "FALSE")},{(statistics ? "TRUE" : "FALSE")}),{place})");
            }
            b.Calc();
            for (int f = 5; f < line.Length; f++)
            {
                string[] part = line[f].Split(' ');
                all++;
                if (!Given(b, $"I{30 + f}", $"LINEST or TREND, {part[0]}", part[1], 1e-15, () => $"y {line[1]}, x {line[2]}, constant {line[3]}, at {line[4]}")) withheld++;
            }
        }
        T.True(all > 1500 && withheld < 0.25 * all, $"{withheld} of {all} answers are withheld");
    }
}
