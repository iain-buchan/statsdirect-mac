#nullable enable
using System;
using StatsDirect.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// The tests of significance: T.TEST, F.TEST, CHISQ.TEST and Z.TEST with their older names. Each gives a probability
/// from StatsDirect's own tail areas. What Excel makes of texts, empty cells and samples of one was asked of it in
/// December 2026 (Tests/excel-lists.txt).
/// </summary>
internal static partial class FunctionTable
{
    /// <summary>
    /// The numbers of a sample, by the rule for totals: numbers count, text, logical values and empty cells do not, an
    /// error is the answer. One value is a sample of one; a single empty cell is #VALUE!.
    /// </summary>
    static RangeStats? Sample(EvalContext ctx, FuncNode call, int index, out Value early)
    {
        if (!ListArg(ctx, call.Args[index], out var given, out early)) return null;
        RangeStats sample;
        if (given.Cells)
        {
            var area = given.Area;
            if (!ctx.Enter(ref area)) return null;
            sample = ctx.Stats(call, index, area);
        }
        else
        {
            var agg = Agg.New();
            var list = new DoubleList();
            Scanner.Scan(ctx.ToArray(given.Value), ref agg, list);
            sample = new RangeStats(list, agg);
        }
        if (sample.A.Error != ErrorCode.None) { early = Value.Err(sample.A.Error); return null; }
        ctx.NoteRead(sample.A);
        return sample;
    }

    /// <summary>The mean of a list and the sum of squared distances from it: the mean first, put right by what is left over, then the distances.</summary>
    static void MeanAndSquares(DoubleList list, out double mean, out double squares)
    {
        int n = list.Count;
        var sum = new Adder();
        for (int i = 0; i < n; i++) sum.Add(list.Items[i]);
        mean = sum.Value / n;
        var rest = new Adder();
        for (int i = 0; i < n; i++) rest.Add(list.Items[i] - mean);
        mean += rest.Value / n;
        var total = new Adder();
        for (int i = 0; i < n; i++) { double d = list.Items[i] - mean; total.Add(d * d); }
        squares = total.Value;
    }

    static Value TTest(EvalContext ctx, FuncNode call)
    {
        if (!Num(ctx, call.Args[2], out double tailsGiven, out var e) || !Num(ctx, call.Args[3], out double typeGiven, out e)) return e;
        double tails = Value.Whole(tailsGiven), type = Value.Whole(typeGiven);
        bool refused = (tails != 1 && tails != 2) || type < 1 || type > 3;
        double t, df;
        if (type == 1)
        {
            if (!TwoLists(ctx, call.Args[0], call.Args[1], out var a, out var b, out _, out var early)) return early;
            if (refused) return NUM;
            var differences = new DoubleList();
            for (int i = 0; i < a.Count; i++)
            {
                if (a.Kinds[i] == (byte)ValueKind.Error) return a.Get(i);
                if (b.Kinds[i] == (byte)ValueKind.Error) return b.Get(i);
                // A number whose partner is none is passed over with it.
                if (a.Kinds[i] == (byte)ValueKind.Number && b.Kinds[i] == (byte)ValueKind.Number) differences.Add(a.Numbers[i] - b.Numbers[i]);
            }
            int n = differences.Count;
            if (n < 2) return DIV0;
            MeanAndSquares(differences, out double mean, out double squares);
            if (squares == 0) return DIV0;
            t = mean / Math.Sqrt(squares / (n - 1) / n);
            df = n - 1;
        }
        else
        {
            var x = Sample(ctx, call, 0, out var early);
            if (x == null) return early;
            var y = Sample(ctx, call, 1, out early);
            if (y == null) return early;
            if (refused) return NUM;
            double n1 = x.Count, n2 = y.Count;
            // With one number in a sample the test of unequal variances has no answer. The test of equal variances has
            // one in mathematics, which R gives; Excel gives none for it either.
            if (n1 < 2 || n2 < 2) return DIV0;
            double difference = x.Centre - y.Centre;
            if (type == 2)
            {
                double pooled = (x.SumSquares + y.SumSquares) / (n1 + n2 - 2);
                if (pooled == 0) return DIV0;
                t = difference / Math.Sqrt(pooled * (1 / n1 + 1 / n2));
                df = n1 + n2 - 2;
            }
            else
            {
                // Welch's test, with Satterthwaite's degrees of freedom as they come: not rounded to a whole number.
                double v1 = x.SumSquares / (n1 - 1) / n1, v2 = y.SumSquares / (n2 - 1) / n2, both = v1 + v2;
                if (both == 0) return DIV0;
                t = difference / Math.Sqrt(both);
                df = both * both / (v1 * v1 / (n1 - 1) + v2 * v2 / (n2 - 1));
            }
        }
        return Worked(tails * PDF.TProbability(Math.Abs(t), df));
    }

    static Value FTest(EvalContext ctx, FuncNode call)
    {
        var x = Sample(ctx, call, 0, out var early);
        if (x == null) return early;
        var y = Sample(ctx, call, 1, out early);
        if (y == null) return early;
        if (x.Count < 2 || y.Count < 2) return DIV0;
        double v1 = x.SumSquares / (x.Count - 1), v2 = y.SumSquares / (y.Count - 1);
        if (v1 == 0 || v2 == 0) return DIV0;
        double f = v1 / v2, above = PDF.FProbability(f, x.Count - 1, y.Count - 1), below = PDF.FProbability(f, x.Count - 1, y.Count - 1, lowerTail: true);
        return Worked(2 * Math.Min(above, below));
    }

    static Value ChiSquareTest(EvalContext ctx, FuncNode call)
    {
        if (!TwoLists(ctx, call.Args[0], call.Args[1], out var counts, out var expected, out var written, out var early)) return early;
        if (written.Count == 1) return NA;
        foreach (var cells in (ReadOnlySpan<ArrayValue>)[counts, expected])
            for (int i = 0; i < cells.Count; i++)
                if (cells.Kinds[i] == (byte)ValueKind.Error) return cells.Get(i);
        var sum = new Adder();
        bool any = false, nothing = false;
        for (int i = 0; i < counts.Count; i++)
        {
            // A count beside something that is no number is passed over, though it stays in the degrees of freedom.
            if (counts.Kinds[i] != (byte)ValueKind.Number || expected.Kinds[i] != (byte)ValueKind.Number) continue;
            double e = expected.Numbers[i], d = counts.Numbers[i] - e;
            any = true;
            if (e == 0) nothing = true;
            else sum.Add(d * d / e);
        }
        if (nothing || !any) return DIV0;
        if (sum.Value < 0) return NUM;
        // The degrees of freedom come from the shape in which the counts are written, whatever that of the expected ones.
        int rows = written.Rows, cols = written.Cols;
        double df = rows > 1 && cols > 1 ? (rows - 1.0) * (cols - 1) : written.Count - 1;
        return Worked(PDF.chivalp(sum.Value, df));
    }

    static Value ZTest(EvalContext ctx, FuncNode call)
    {
        // The value and the spread are looked at before the sample, of which one value is read as a number.
        if (!Num(ctx, call.Args[1], out double x, out var e)) return e;
        bool given = call.Args.Length > 2;
        double sigma = 0;
        if (given && call.Args[2] is not MissingNode && !Num(ctx, call.Args[2], out sigma, out e)) return e;
        var sample = Numbers(ctx, call, out var early, 0, 1);
        if (sample == null) return early;
        long n = sample.Count;
        if (n == 0) return NA;
        if (n == 1) return DIV0;
        if (!given)
        {
            double squares = sample.SumSquares;
            if (squares == 0) return DIV0;
            sigma = Math.Sqrt(squares / (n - 1));
        }
        else if (sigma <= 0) return NUM;
        return Worked(PDF.alnorm(-(sample.Centre - x) / (sigma / Math.Sqrt(n))));
    }

    static void RegisterHypothesisTests()
    {
        Reg("T.TEST|TTEST", 4, 4, TTest);
        Reg("F.TEST|FTEST", 2, 2, FTest);
        Reg("CHISQ.TEST|CHITEST", 2, 2, ChiSquareTest);
        Reg("Z.TEST|ZTEST", 2, 3, ZTest);
    }
}
