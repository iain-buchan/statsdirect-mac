namespace StatsDirect.Formulas.Tests;

/// <summary>
/// The spread of numbers that lie close together far from 0, and of very large and very small ones. Adding one number to a whole list, or
/// multiplying the list by a power of two, loses no figure here. So every answer must follow: a spread stays or grows with the numbers, a
/// correlation and a chance stay. The answers for the plain lists are held to R and to exact fractions in FunctionTests.
/// </summary>
static class MiddleTests
{
    public static void All()
    {
        T.Run("lists moved far from 0, made very large or very small keep their spread, line and chance", Moved);
        T.Run("numbers of sixteen figures, on a line and next to one: the answers of exact fractions", Exact);
    }

    static readonly double[] X = [0, 1, 2, 3, 5], Y = [2, 5, 3, 9, 8];

    /// <summary>With x times 2^p and y times 2^q, whatever is added to either, the answer is 2^(p times the first number + q times the second) times as large.</summary>
    static readonly (string Formula, int X, int Y)[] Follow =
    [
        ("VAR.S(x)", 2, 0), ("VAR.P(x)", 2, 0), ("VARA(x)", 2, 0), ("DEVSQ(x)", 2, 0), ("STDEV.S(x)", 1, 0), ("STDEV.P(x)", 1, 0), ("STDEVPA(x)", 1, 0),
        ("SUBTOTAL(7,x)", 1, 0), ("AGGREGATE(11,6,x)", 2, 0), ("AVEDEV(x)", 1, 0), ("SKEW(x)", 0, 0), ("SKEW.P(x)", 0, 0), ("KURT(x)", 0, 0),
        ("STDEV.S(y)", 0, 1), ("COVARIANCE.P(x,y)", 1, 1), ("COVARIANCE.S(x,y)", 1, 1), ("COVARIANCE.S(x+0,y+0)", 1, 1), ("CORREL(x,y)", 0, 0), ("CORREL(x+0,y+0)", 0, 0),
        ("PEARSON(y,x)", 0, 0), ("RSQ(y,x)", 0, 0), ("SLOPE(y,x)", -1, 1), ("STEYX(y,x)", 0, 1), ("Z.TEST(x,A4)", 0, 0),
    ];

    static Book Lists(double[] x, double[] y)
    {
        var b = new Book();
        for (int i = 0; i < x.Length; i++) { b.S.SetNumber(i, 0, x[i]); b.S.SetNumber(i, 1, y[i]); }
        return b;
    }

    static string Over(string formula, int n) => "=" + formula.Replace("x", $"A1:A{n}", StringComparison.Ordinal).Replace("y", $"B1:B{n}", StringComparison.Ordinal);

    static void Moved()
    {
        T.Covers("VAR.S VAR.P DEVSQ STDEV.S STDEV.P AVEDEV SKEW SKEW.P KURT COVARIANCE.P COVARIANCE.S CORREL PEARSON RSQ SLOPE INTERCEPT STEYX FORECAST.LINEAR T.TEST F.TEST Z.TEST");
        var plain = Lists(X, Y);
        double Plain(string formula) => plain.Eval(Over(formula, X.Length)).Number;
        foreach (var (p, c, q, d) in new (int, double, int, double)[]
        {
            (-13, 1e12, 0, 0), (0, 1e15, 0, 0), (-2, 1125899906842624, -3, -562949953421312), (0, 9007199254740980, 0, 9007199254740980), (0, -1e15, 0, 1e15),
            (99, 0, 99, 0), (300, 0, 300, 0), (300, 0, -300, 0), (600, 0, 600, 0), (1020, 0, 0, 0), (1000, 0, 1000, 0),
            (-99, 0, -99, 0), (-300, 0, -300, 0), (-600, 0, 0, 0), (-1000, 0, -1000, 0), (-1000, 0, 20, 0),
        })
        {
            double[] x = Array.ConvertAll(X, v => Math.ScaleB(v, p) + c), y = Array.ConvertAll(Y, v => Math.ScaleB(v, q) + d);
            for (int i = 0; i < X.Length; i++) T.True(x[i] - c == Math.ScaleB(X[i], p) && y[i] - d == Math.ScaleB(Y[i], q), "the test's own numbers lose nothing");
            var b = Lists(x, y);
            void Holds(string formula, double expected)
            {
                Value v = b.Eval(Over(formula, X.Length));
                string where = $"{formula} with x times 2^{p} + {c:R} and y times 2^{q} + {d:R}: {v}, not {expected:R}";
                if (double.IsInfinity(expected)) T.True(v.IsError, where);
                else T.True(v.Kind == ValueKind.Number && Math.Abs(v.Number - expected) <= 1e-13 * Math.Abs(expected) + 1e-307, where);
            }
            foreach (var (formula, dx, dy) in Follow) Holds(formula, Math.ScaleB(Plain(formula), dx * p + dy * q));
            Holds("FORECAST.LINEAR(A4,y,x)", Math.ScaleB(Plain("FORECAST.LINEAR(A4,y,x)"), q) + d);
            if (c == 0) Holds("INTERCEPT(y,x)", Math.ScaleB(Plain("INTERCEPT(y,x)"), q) + d);
            if (p == q) Holds("F.TEST(x,y)", Plain("F.TEST(x,y)"));
            if (p == q && c == d) for (int type = 1; type <= 3; type++) Holds($"T.TEST(x,y,2,{type})", Plain($"T.TEST(x,y,2,{type})"));
            // LINEST and TREND take such lists or give no answer.
            foreach (var (formula, expected) in new[] { ("INDEX(LINEST(y,x),1)", Math.ScaleB(Plain("SLOPE(y,x)"), q - p)), ("TREND(y,x,A4)", Math.ScaleB(Plain("FORECAST.LINEAR(A4,y,x)"), q) + d) })
                if (!b.Eval(Over(formula, X.Length)).IsError) Holds(formula, expected);
        }
    }

    static void Exact()
    {
        // The case of the review of 29 December 2026: a line through every point.
        var b = Lists(Array.ConvertAll(X, k => 1e12 + k / 8192), [-3, -1, 1, 3, 7]);
        b.IsNumber("=SLOPE(B1:B5,A1:A5)", 16384); b.IsNumber("=FORECAST.LINEAR(A5,B1:B5,A1:A5)", 7); b.IsNumber("=CORREL(A1:A5,B1:B5)", 1);
        b.IsNumber("=RSQ(B1:B5,A1:A5)", 1); b.IsNumber("=STEYX(B1:B5,A1:A5)", 0); b.IsNear("=VAR.S(A1:A5)", 5.513429641723633e-8, 4e-16);
        b.F("D1", "=SEQUENCE(3,1,1E80,1E80)").Calc();
        b.IsNumber("=CORREL(D1:D3,D1:D3)", 1); b.IsNumber("=SLOPE(D1:D3,D1:D3)", 1); b.IsNumber("=INTERCEPT(D1:D3,D1:D3)", 0);
        // The differences of a paired test have more figures than one double.
        b = Lists(Array.ConvertAll(X, k => 1e12 + k / 8192), Array.ConvertAll(new double[] { 3, 1, 4, 1, 5 }, k => k * 0.1));
        b.IsNear("=T.TEST(A1:A5,B1:B5,2,1)", b.Eval("=T.DIST.2T(12507386750065.3,4)").Number, 1e-13);
        b = Lists([1e15, 1e15 + 1, 1e15 + 3, 1e15 + 4, 1e15 + 8], Y);
        b.IsNear("=STDEV.S(A1:A5)", 3.1144823004794873934, 4e-16);
        // One number that dwarfs the others.
        b = Lists([1, 2, 3, 4, 1e300], [2, 3, 5, 4, 9]);
        b.IsNear("=SLOPE(B1:B5,A1:A5)", 5.4999999999999997112e-300, 1e-15); b.IsNear("=CORREL(A1:A5,B1:B5)", 0.91036647746260474487, 1e-15); b.IsNear("=STEYX(B1:B5,A1:A5)", 1.2909944487358056284, 1e-15);
        b.IsNear("=STDEV.S(A1:A5)", 4.4721359549995796276e+299, 1e-15); b.IsNear("=SKEW(A1:A5)", 2.2360679774997896964, 1e-14);
        // Next to a line, but not on it.
        b = Lists([1, 2, 3, 4, 5, 6], [.. new double[] { 1, -2, 1, 2, -3, 1 }.Select((e, k) => 3 * (k + 1) + 1 + Math.ScaleB(e, -40))]);
        b.IsNear("=STEYX(B1:B6,A1:A6)", 2.0307846259196280643e-12, 1e-15);
        // On a line but for the rounding of the tenths: next to nothing, and for viewing only, as Excel's own rounding leaves another number.
        b = Lists([1, 2, 3, 4, 5, 6], [0.1, 0.2, 0.30000000000000004, 0.4, 0.5, 0.6000000000000001]);
        b.F("D1", "=STEYX(B1:B6,A1:A6)").F("D2", "=SLOPE(B1:B6,A1:A6)").Calc();
        T.True(b.V("D1").Number is > 0 and < 1e-16 && !b.Usable("D1"), $"STEYX of tenths on a line: {b.V("D1")}");
        T.True(Math.Abs(b.V("D2").Number - 0.1) < 1e-16 && b.Usable("D2"), $"SLOPE of tenths on a line: {b.V("D2")}");
    }
}
