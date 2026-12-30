using System.Globalization;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// What every function of lists of numbers must hold to, whatever the numbers are. Its answer does not hang on the other formulas that
/// read the same cells, on which of them was worked out first, on the order of the rows, or on the size in which the numbers are given:
/// a list times a power of two loses no figure, and its mean, its spread and its line grow with it. The lists are such as wear an
/// arithmetic out: numbers of every size side by side, large ones that cancel, products that vanish, points on a line and next to one.
/// </summary>
static class CompanyTests
{
    public static void All()
    {
        T.Run("no answer hangs on the formulas beside it, nor on which of them came first", Company);
        T.Run("lists made larger or smaller by a power of two give answers larger or smaller by one", Sizes);
        T.Run("no answer hangs on the order of the rows", Rows);
    }

    /// <summary>
    /// A formula of the list x, or of x and y. With x times 2^p and y times 2^q its answer is 2^(X p + Y q) times as large.
    /// Positive: only for numbers above 0. Same: only where both lists grow alike. Order: the answer belongs to the rows as they stand.
    /// </summary>
    readonly record struct Asked(string Formula, double X, double Y = 0, bool Positive = false, bool Same = false, bool Order = false);

    static readonly Asked[] All1 =
    [
        new("SUM(x)", 1), new("SUMSQ(x)", 2), new("AVERAGE(x)", 1), new("AVERAGEA(x)", 1), new("MIN(x)", 1), new("MAX(x)", 1), new("MINA(x)", 1), new("MAXA(x)", 1),
        new("MEDIAN(x)", 1), new("LARGE(x,2)", 1), new("SMALL(x,2)", 1), new("QUARTILE.INC(x,1)", 1), new("QUARTILE.EXC(x,1)", 1), new("PERCENTILE.INC(x,0.3)", 1),
        new("PERCENTILE.EXC(x,0.3)", 1), new("STDEV.S(x)", 1), new("STDEV.P(x)", 1), new("VAR.S(x)", 2), new("VAR.P(x)", 2), new("STDEVA(x)", 1), new("VARPA(x)", 2),
        new("DEVSQ(x)", 2), new("AVEDEV(x)", 1), new("GEOMEAN(x)", 1, Positive: true), new("HARMEAN(x)", 1, Positive: true), new("TRIMMEAN(x,0.5)", 1),
        new("SKEW(x)", 0), new("SKEW.P(x)", 0), new("KURT(x)", 0), new("PERCENTRANK.INC(x,A2)", 0), new("PERCENTRANK.EXC(x,A2)", 0), new("RANK.EQ(A2,x)", 0, Order: true),
        new("Z.TEST(x,A2)", 0, Order: true), new("Z.TEST(x,A2,ABS(A3))", 0, Order: true), new("STANDARDIZE(A2,AVERAGE(x),STDEV.S(x))", 0, Order: true),
        new("SUMIF(x,\">0\")", 1), new("SUMIF(x,\"<0\")", 1), new("AVERAGEIF(x,\">0\")", 1), new("SUMIFS(x,x,\"<>0\")", 1), new("AVERAGEIFS(x,x,\"<>0\")", 1), new("MAXIFS(x,x,\"<>0\")", 1), new("MINIFS(x,x,\"<>0\")", 1),
        new("SUBTOTAL(1,x)", 1), new("SUBTOTAL(7,x)", 1), new("SUBTOTAL(9,x)", 1), new("SUBTOTAL(10,x)", 2), new("AGGREGATE(1,6,x)", 1), new("AGGREGATE(8,6,x)", 1), new("AGGREGATE(9,6,x)", 1),
        new("AGGREGATE(11,6,x)", 2), new("AGGREGATE(12,6,x)", 1), new("AGGREGATE(16,6,x,0.4)", 1), new("AGGREGATE(17,6,x,3)", 1), new("AGGREGATE(18,6,x,0.4)", 1),
        new("NPV(0.1,x)", 1, Order: true), new("MIRR(x,0.1,0.2)", 0, Order: true), new("SERIESSUM(0.5,1,1,x)", 1, Order: true), new("SUMPRODUCT(x)", 1), new("SUMPRODUCT(x,x)", 2), new("SUMPRODUCT(x*1)", 1),
        new("MMULT(TRANSPOSE(x),x)", 2), new("INDEX(LINEST(x),1)", 1, Order: true), new("INDEX(LINEST(x),2)", 1, Order: true), new("INDEX(TREND(x),2)", 1, Order: true), new("PERCENTOF(A1:A2,x)", 0, Order: true),
        new("SUM(SORT(x))", 1), new("VAR.S(x+0)", 2), new("AVERAGE(x+0)", 1), new("STDEV.S(x,A1)", 1, Order: true), new("SUM(x,A1)", 1, Order: true), new("INDEX(FREQUENCY(x,A2),1)", 0, Order: true),
    ];

    static readonly Asked[] All2 =
    [
        new("COVARIANCE.P(x,y)", 1, 1), new("COVARIANCE.S(x,y)", 1, 1), new("COVARIANCE.S(y,x)", 1, 1), new("CORREL(x,y)", 0), new("CORREL(y,x)", 0), new("PEARSON(x,y)", 0), new("RSQ(y,x)", 0), new("RSQ(x,y)", 0),
        new("SLOPE(y,x)", -1, 1), new("SLOPE(x,y)", 1, -1), new("INTERCEPT(y,x)", 0, 1), new("INTERCEPT(x,y)", 1, 0), new("STEYX(y,x)", 0, 1), new("FORECAST.LINEAR(A2,y,x)", 0, 1, Order: true),
        new("FORECAST.LINEAR(A1,y,x)", 0, 1, Order: true), new("INDEX(LINEST(y,x),1)", -1, 1), new("INDEX(LINEST(y,x),2)", 0, 1), new("INDEX(LINEST(y,x,FALSE),1)", -1, 1), new("TREND(y,x,A2)", 0, 1, Order: true),
        new("INDEX(LINEST(y,x,TRUE,TRUE),2,1)", -1, 1), new("INDEX(LINEST(y,x,TRUE,TRUE),3,1)", 0), new("INDEX(LINEST(y,x,TRUE,TRUE),3,2)", 0, 1), new("INDEX(LINEST(y,x,TRUE,TRUE),5,2)", 0, 2),
        new("SUMPRODUCT(x,y)", 1, 1), new("MMULT(TRANSPOSE(x),y)", 1, 1), new("SUMX2MY2(x,y)", 2, Same: true), new("SUMX2PY2(x,y)", 2, Same: true), new("SUMXMY2(x,y)", 2, Same: true),
        new("SUMIF(x,\">0\",y)", 0, 1), new("AVERAGEIF(x,\">0\",y)", 0, 1), new("T.TEST(x,y,2,1)", 0, Same: true), new("T.TEST(x,y,2,2)", 0, Same: true), new("T.TEST(x,y,1,3)", 0, Same: true), new("F.TEST(x,y)", 0, Same: true),
        new("SUM(x,y)", 1, Same: true), new("AVERAGE(x,y)", 1, Same: true), new("STDEV.S(x,y)", 1, Same: true), new("GROWTH(y,x,A2)", 0, 1, Positive: true, Order: true), new("INDEX(LOGEST(y,x),2)", 0, 1, Positive: true),
    ];

    static IEnumerable<Asked> For(double[] x, double[] y)
    {
        bool positive = x.All(v => v > 0) && y.All(v => v > 0);
        return All1.Concat(All2).Where(a => positive || !a.Positive);
    }

    static string Over(string formula, int n) => "=" + formula.Replace("x", $"A1:A{n}", StringComparison.Ordinal).Replace("y", $"B1:B{n}", StringComparison.Ordinal);

    /// <summary>Two lists of as many numbers, of one of ten kinds.</summary>
    static (double[] X, double[] Y) Lists(Random any, int kind)
    {
        int n = 4 + any.Next(5);
        double Plain() => Math.Round(any.NextDouble() * 200 - 100, 2);
        double Sized(int most) => (any.NextDouble() + 1) * Math.ScaleB(any.Next(2) * 2 - 1, any.Next(-most, most + 1));
        double[] x = new double[n], y = new double[n];
        for (int i = 0; i < n; i++)
            (x[i], y[i]) = kind switch
            {
                0 => (Plain(), Plain()),
                1 => (Math.Abs(Plain()) + 0.5, Math.Abs(Plain()) + 0.5),
                2 => (Sized(500), Sized(500)),
                3 => (Math.Abs(Sized(400)), Math.Abs(Sized(400))),
                4 => (i + 1, 3 * i - 7),
                5 => (i * 0.1, i * 0.3 + 0.7),
                6 => (1e9 + i, 2e9 - i * 2 + any.Next(3)),
                7 => (Sized(60), any.Next(3) == 0 ? 0 : Sized(300)),
                _ => (any.Next(-3, 4), any.Next(-3, 4)),
            };
        // Large numbers of both signs, each where the other list has nothing, as in the third review of 1.4.0.
        if (kind == 7 || kind == 9)
        {
            double a = Math.ScaleB(1 + any.NextDouble(), any.Next(100, 700)), b = Math.ScaleB(1 + any.NextDouble(), any.Next(100, 700));
            (x[0], x[1], x[2], x[3], y[0], y[1], y[2], y[3]) = (a, -a, 0, 0, 0, 0, b, -b);
            // Beside them a pair around nothing: both means are 0, and all that is left are products too small to be seen beside the others.
            if (kind == 9 && n >= 6 && any.Next(2) == 0)
            {
                Array.Clear(x, 4, n - 4); Array.Clear(y, 4, n - 4);
                double c = Sized(3), d = Sized(3);
                (x[4], x[5], y[4], y[5]) = (c, -c, d, -d);
            }
        }
        // Numbers that cancel out but for the small ones among them.
        if (kind == 8) for (int i = 0; i + 1 < n; i += 3) { x[i] = Sized(300); x[i + 1] = -x[i]; }
        return (x, y);
    }

    static Book With(double[] x, double[] y)
    {
        var b = new Book();
        for (int i = 0; i < x.Length; i++) { b.S.SetNumber(i, 0, x[i]); b.S.SetNumber(i, 1, y[i]); }
        return b;
    }

    static (Value Value, bool Usable) Alone(double[] x, double[] y, string formula)
    {
        var b = With(x, y);
        b.S.SetFormula(0, 5, formula);
        b.Calc();
        return (b.S.GetValue(0, 5), b.S.IsUsable(0, 5));
    }

    static string Show(double[] list) => string.Join(" ", list.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));

    static bool Same((Value Value, bool Usable) a, (Value Value, bool Usable) b) =>
        a.Usable == b.Usable && a.Value.Kind == b.Value.Kind && (a.Value.IsNumber ? a.Value.Number.Equals(b.Value.Number) || a.Value.Number == b.Value.Number : a.Value.Error == b.Value.Error);

    static int Rounds(int plain) => int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_MORE"), out int more) ? plain * more : plain;
    static int First => int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_SKIP"), out int skip) ? skip : 0;

    static void Report(List<string> wrong, int asked, string what)
    {
        if (Environment.GetEnvironmentVariable("COMPANY_DIFFERENCES") is { Length: > 0 } to) File.AppendAllLines(to, wrong);
        T.Note($"{asked} answers {what}, {wrong.Count} not.");
        T.True(wrong.Count == 0, $"{wrong.Count} of {asked}: " + string.Join("; ", wrong.Take(6)));
    }

    static void Company()
    {
        // The lists of the third review of 1.4.0: what INTERCEPT works out in full has to be there for the formula before it, too.
        foreach (string[] formulas in (string[][])[["COVARIANCE.S(A1:A64,B1:B64)", "INTERCEPT(B1:B64,A1:A64)", "COVARIANCE.S(A1:A64,B1:B64)"], ["INTERCEPT(B1:B64,A1:A64)", "COVARIANCE.S(A1:A64,B1:B64)", "COVARIANCE.S(A1:A64,B1:B64)"],
            ["COVARIANCE.S(A1:A64,B1:B64)", "COVARIANCE.S(A1:A64,B1:B64)", "INTERCEPT(B1:B64,A1:A64)"]])
        {
            double[] x = new double[64], y = new double[64];
            (x[0], x[1], x[4], x[5], y[2], y[3], y[4], y[5]) = (1e170, -1e170, 1, -1, 1e170, -1e170, 1, -1);
            var b = With(x, y);
            for (int k = 0; k < 3; k++) b.S.SetFormula(k, 2, "=" + formulas[k]);
            b.Calc();
            for (int time = 0; time < 2; time++)
            {
                for (int k = 0; k < 3; k++) b.Number($"C{k + 1}", formulas[k][0] == 'I' ? 0 : 2.0 / 63);
                b.Set("A5", 3).Calc();
                b.Set("A5", 1).Calc();
            }
            b.IsNumber("=COVARIANCE.S(A1:A6,B1:B6)", 0.4); b.IsNumber("=COVARIANCE.P(A1:A6,B1:B6)", 1.0 / 3);
        }
        {
            var b = With([1e300, -1e300, 1e-100, -1e-100], [0, 0, 1e100, -1e100]);
            b.IsNumber("=SLOPE(A1:A4,B1:B4)", 1e-200); b.IsNumber("=INTERCEPT(A1:A4,B1:B4)", 0); b.IsNumber("=COVARIANCE.P(A1:A4,B1:B4)", 0.5);
        }

        var wrong = new List<string>();
        int asked = 0;
        for (int round = 0; round < Rounds(60); round++)
        {
            var any = new Random(First + round);
            var (x, y) = Lists(any, round % 10);
            string[] formulas = [.. For(x, y).Select(a => Over(a.Formula, x.Length))];
            var alone = formulas.Select(f => Alone(x, y, f)).ToArray();
            for (int way = 0; way < 4; way++)
            {
                int[] order = [.. Enumerable.Range(0, formulas.Length)];
                if (way == 1) Array.Reverse(order); else if (way > 1) any.Shuffle(order);
                RangeCache.KeepAlways(way != 2);
                try
                {
                    var b = With(x, y);
                    for (int k = 0; k < order.Length; k++) b.S.SetFormula(k, 5, formulas[order[k]]);
                    b.Calc();
                    Look("");
                    // Another number and the first one again: what was kept is made anew, and in another order where only some ask.
                    b.S.SetNumber(1, 0, x[1] == 5 ? 6 : 5);
                    b.Calc();
                    b.S.SetNumber(1, 0, x[1]);
                    b.S.SetNumber(2, 1, y[2]);
                    b.Calc();
                    Look(" after an edit and back");

                    void Look(string when)
                    {
                        for (int k = 0; k < order.Length; k++)
                        {
                            asked++;
                            var there = (b.S.GetValue(k, 5), b.S.IsUsable(k, 5));
                            if (!Same(there, alone[order[k]]))
                                wrong.Add($"round {First + round}{when}: {formulas[order[k]]} alone {Book.Show(alone[order[k]].Value)}{(alone[order[k]].Usable ? "" : " (≈)")}, in company {Book.Show(there.Item1)}{(there.Item2 ? "" : " (≈)")}; x {Show(x)}, y {Show(y)}");
                        }
                    }
                }
                finally { RangeCache.KeepAlways(false); }
            }
        }
        Report(wrong, asked, "are the same alone and in company");
    }

    static readonly string[] Fitted = ["LINEST", "LOGEST", "TREND", "GROWTH"], ByLogarithms = ["LOGEST", "GROWTH", "TEST("], ByExcelsSteps = ["NPV(", "MIRR("];

    static void Sizes()
    {
        var wrong = new List<string>();
        int asked = 0, refused = 0, open = 0;
        int[] powers = [1, -1, 40, -40, 101, -101, 300, -300, 512, -512, 700, -700, 900, -900, 1000, -1000];
        for (int round = 0; round < Rounds(60); round++)
        {
            var any = new Random(First + round + 500);
            var (x, y) = Lists(any, round % 10);
            var plain = For(x, y).Select(a => (Asked: a, Given: Alone(x, y, Over(a.Formula, x.Length)))).ToArray();
            foreach (int p in powers)
            {
                int q = powers[any.Next(powers.Length)];
                if (!Holds(x, p, out double[] xs)) continue;
                foreach (var (a, given) in plain)
                {
                    int by = a.Same ? p : q;
                    if (!Holds(y, by, out double[] ys)) continue;
                    asked++;
                    var there = Alone(xs, ys, Over(a.Formula, x.Length));
                    double power = a.X * p + a.Y * by;
                    bool right;
                    string expected;
                    // LINEST and its kin take lists of a common size alone, and say so of others.
                    // LOGEST and GROWTH work on the logarithms of y, whose last figure is a larger share of the answer the larger y is.
                    if (Fitted.Any(name => a.Formula.Contains(name, StringComparison.Ordinal)) && (Refused(there.Value) || Refused(given.Value))) { refused++; continue; }
                    // A total of next to nothing is told where its numbers are whole or decimals, and is 0 for viewing only where they are neither:
                    // 1, 1 and -2 are, and a hundredth power of two of each is not.
                    if (Open(there) != Open(given))
                    {
                        // Or it is less than any number in the one size.
                        double size = Open(there) && given.Value.IsNumber ? Math.ScaleB(given.Value.Number, (int)power) : there.Value.IsNumber ? Math.ScaleB(there.Value.Number, -(int)power) : 1;
                        if (Math.Abs(size) >= 2.3e-308) open++;
                        continue;
                    }
                    if (!given.Value.IsNumber)
                    {
                        // The answer may be too large for a double with the one list and not with the other.
                        right = there.Value.Kind == given.Value.Kind ? there.Value.Error == given.Value.Error
                            : given.Value.Error == ErrorCode.Num && !double.IsFinite(Math.ScaleB(there.Value.Number, -(int)power));
                        expected = Book.Show(given.Value);
                    }
                    else if (given.Value.Number == 0 && there.Value.IsNumber && there.Value.Number != 0)
                    {
                        // Or too small.
                        right = Math.Abs(Math.ScaleB(there.Value.Number, -(int)power)) < 2.3e-308;
                        expected = "0";
                    }
                    else
                    {
                        double number = Math.ScaleB(given.Value.Number, (int)power);
                        expected = number.ToString("R", CultureInfo.InvariantCulture);
                        right = double.IsInfinity(number) ? there.Value.IsError
                            : there.Value.IsNumber && (there.Usable == given.Usable || OneIsGone(a.Formula, there.Usable ? (x, y) : (xs, ys), there.Usable ? (xs, ys) : (x, y))) && Math.Abs(there.Value.Number - number) <= (ByLogarithms.Any(name => a.Formula.Contains(name, StringComparison.Ordinal)) ? 1e-11 : ByExcelsSteps.Any(name => a.Formula.Contains(name, StringComparison.Ordinal)) ? 1e-13 : 1e-15) * Math.Abs(number) + 2.3e-308;
                    }
                    if (!right) wrong.Add($"round {First + round}: {Over(a.Formula, x.Length)} with x times 2^{p} and y times 2^{by}: {Book.Show(there.Value)}{(there.Usable ? "" : " (≈)")}, not {expected}{(given.Usable ? "" : " (≈)")}; x {Show(x)}, y {Show(y)}");
                }
            }
        }
        T.Note($"{refused} answers of LINEST and its kin are refused for numbers so large or so small.");
        T.Note($"{open} totals of next to nothing are told in the one size alone.");
        T.True(open <= 2 + asked / 5000, "few of them are");
        Report(wrong, asked - refused - open, "grow with their numbers");
        static bool Open((Value Value, bool Usable) a) => a.Value.IsNumber && a.Value.Number == 0 && !a.Usable;

        // #NUM! where one of the figures that LINEST gives together is too large for a double.
        static bool Refused(Value v) => v.IsError && v.Error is ErrorCode.Unsupported or ErrorCode.Num;

        // The whole array is for viewing only where one of its numbers is less than any in the one size, and none is so in the other.
        static bool OneIsGone(string formula, (double[] X, double[] Y) marked, (double[] X, double[] Y) plain)
        {
            if (!formula.StartsWith("INDEX(", StringComparison.Ordinal)) return false;
            string all = "SUM(--(" + formula["INDEX(".Length..(formula.LastIndexOf(')', formula.Length - 2) + 1)] + "=0))";
            double Nothings((double[] X, double[] Y) at) => Alone(at.X, at.Y, Over(all, at.X.Length)).Value.Number;
            return Nothings(marked) > Nothings(plain);
        }

        static bool Holds(double[] list, int power, out double[] scaled)
        {
            scaled = Array.ConvertAll(list, v => Math.ScaleB(v, power));
            return scaled.Zip(list).All(v => v.Second == 0 || (double.IsNormal(v.First) && Math.ScaleB(v.First, -power) == v.Second));
        }
    }

    static void Rows()
    {
        var wrong = new List<string>();
        int asked = 0;
        for (int round = 0; round < Rounds(100); round++)
        {
            var any = new Random(First + round + 900);
            var (x, y) = Lists(any, round % 10);
            var plain = For(x, y).Where(a => !a.Order && !a.Formula.Contains("A2", StringComparison.Ordinal)).Select(a => (a.Formula, Given: Alone(x, y, Over(a.Formula, x.Length)))).ToArray();
            for (int turn = 0; turn < 6; turn++)
            {
                int[] order = [.. Enumerable.Range(0, x.Length)];
                any.Shuffle(order);
                double[] xs = [.. order.Select(i => x[i])], ys = [.. order.Select(i => y[i])];
                foreach (var (formula, given) in plain)
                {
                    asked++;
                    var there = Alone(xs, ys, Over(formula, x.Length));
                    bool right = there.Usable == given.Usable && there.Value.Kind == given.Value.Kind &&
                        (given.Value.IsNumber ? Math.Abs(there.Value.Number - given.Value.Number) <= 1e-15 * Math.Abs(given.Value.Number) : there.Value.Error == given.Value.Error);
                    if (!right) wrong.Add($"round {First + round}: {Over(formula, x.Length)}: {Book.Show(given.Value)}{(given.Usable ? "" : " (≈)")}, and {Book.Show(there.Value)}{(there.Usable ? "" : " (≈)")} with the rows {string.Join(" ", order)}; x {Show(x)}, y {Show(y)}");
                }
            }
        }
        Report(wrong, asked, "are the same in every order of the rows");
    }
}
