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

    /// <summary>
    /// A standard error of less than this share of the mean says no more than how the data were rounded: R's t.test then refuses, because the
    /// data are essentially constant, and Excel shows what its own arithmetic leaves. Such a result is for viewing only.
    /// </summary>
    const double RoundingOfData = 10.0 / (1L << 52);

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
            DoubleList first = new(), second = new();
            for (int i = 0; i < a.Count; i++)
            {
                if (a.Kinds[i] == (byte)ValueKind.Error) return a.Get(i);
                if (b.Kinds[i] == (byte)ValueKind.Error) return b.Get(i);
                // A number whose partner is none is passed over with it.
                if (a.Kinds[i] == (byte)ValueKind.Number && b.Kinds[i] == (byte)ValueKind.Number) { first.Add(a.Numbers[i]); second.Add(b.Numbers[i]); }
            }
            int n = first.Count;
            if (n < 2) return DIV0;
            // The differences in full: of large numbers a double would lose the figures that tell them apart.
            ReadOnlySpan<double> one = first.Items.AsSpan(0, n), two = second.Items.AsSpan(0, n);
            var differences = new Wide[n];
            Wide sum = default, squares = default;
            double largest = 0;
            for (int i = 0; i < n; i++)
            {
                sum += differences[i] = (Wide)one[i] - two[i];
                largest = Math.Max(largest, Math.Abs(differences[i].Hi));
            }
            Wide mean = sum / n;
            foreach (Wide d in differences) squares += (d - mean) * (d - mean);
            // In whole numbers where a double cannot hold the squares, and where the differences are all but the same: whether they are is a
            // matter of every figure (second review of 1.4.0, finding 8).
            if (largest is > 1e-100 and < 1e100 && !Exact.Doubtful(squares.Hi, largest * largest, n)) t = mean.Value / Math.Sqrt((squares / (n - 1) / n).Value);
            else if (double.IsNaN(t = Exact.PairedT(one, two)))
            {
                if (differences[0].Lo != 0 || !EvalContext.IsSame(differences[0].Hi, n)) Value.Unsure++;
                return DIV0;
            }
            df = n - 1;
            foreach (double x in one) largest = Math.Max(largest, Math.Abs(x));
            Beside(ctx, largest, Math.Abs(mean.Value / t));
            if (Math.Abs(t) > 1 / RoundingOfData) Value.Unsure++;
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
            // Both lists in the units of the one that holds the larger numbers.
            Middle one = x.Middle, two = y.Middle;
            int power = Math.Max(one.Power, two.Power);
            double difference = (one.Mean.Times(one.Power - power) - two.Mean.Times(two.Power - power)).Value;
            double squares1 = one.Squares.Times(2 * (one.Power - power)).Value, squares2 = two.Squares.Times(2 * (two.Power - power)).Value;
            double variance;        // of the difference
            if (type == 2)
            {
                df = n1 + n2 - 2;
                variance = (squares1 + squares2) / df * (1 / n1 + 1 / n2);
            }
            else
            {
                // Welch's test, with Satterthwaite's degrees of freedom as they come: not rounded to a whole number.
                double v1 = squares1 / (n1 - 1) / n1, v2 = squares2 / (n2 - 1) / n2;
                variance = v1 + v2;
                df = variance * variance / (v1 * v1 / (n1 - 1) + v2 * v2 / (n2 - 1));
            }
            if (one.Squares.Hi == 0 && two.Squares.Hi == 0)
            {
                if (!EvalContext.IsSame(x.A.Min, x.Count) || !EvalContext.IsSame(y.A.Min, y.Count)) Value.Unsure++;
                return DIV0;
            }
            // A spread that all but vanishes beside the numbers of the other list is none that this arithmetic holds.
            if (variance < 1e-290) return NotCalculatedHere;
            double error = Math.Sqrt(variance);
            t = difference / error;
            Beside(ctx, Math.Max(Math.Abs(one.Mean.Times(one.Power - power).Hi), Math.Abs(two.Mean.Times(two.Power - power).Hi)), error);
            if (error < RoundingOfData * Math.Max(Math.Abs(one.Mean.Times(one.Power - power).Hi), Math.Abs(two.Mean.Times(two.Power - power).Hi))) Value.Unsure++;
        }
        return Worked(tails * PDF.TProbability(Math.Abs(t), df), above: true);
    }

    /// <summary>
    /// How large numbers are beside the standard error that is made of them. As many figures are lost of a probability, and twice as many where a variance is the
    /// difference of two sums of squares, as Excel has it (Weighing.cs).
    /// </summary>
    static void Beside(EvalContext ctx, double largest, double error)
    {
        double times = error > 0 ? largest / error : 0;
        if (ctx.Turn != 0 && double.IsFinite(times)) ctx.Scale = Math.Max(ctx.Scale, Math.Min(1E15, times * Math.Max(1, times)));
    }

    static Value FTest(EvalContext ctx, FuncNode call)
    {
        var x = Sample(ctx, call, 0, out var early);
        if (x == null) return early;
        var y = Sample(ctx, call, 1, out early);
        if (y == null) return early;
        if (x.Count < 2 || y.Count < 2) return DIV0;
        Middle one = x.Middle, two = y.Middle;
        if (one.Squares.Hi == 0 || two.Squares.Hi == 0)
        {
            if (!(one.Squares.Hi == 0 && EvalContext.IsSame(x.A.Min, x.Count)) && !(two.Squares.Hi == 0 && EvalContext.IsSame(y.A.Min, y.Count))) Value.Unsure++;
            return DIV0;
        }
        foreach (var (m, n) in ((Middle, long)[])[(one, x.Count), (two, y.Count)]) Beside(ctx, Math.Abs(m.Mean.Hi), Math.Sqrt(m.Squares.Hi / n) / Math.Sqrt(Math.Sqrt(n)));
        // The ratio of the variances may lie outside the range of a double where its probability does not (second review of 1.4.0, finding 12).
        double ratio = (one.Squares / (x.Count - 1) / (two.Squares / (y.Count - 1))).Value;
        int power = 2 * (one.Power - two.Power);
        double f = Math.ScaleB(ratio, power);
        if (f <= 1e-250) return Worked(2 * FarBelow(ratio, power, x.Count - 1, y.Count - 1), above: true);
        if (f >= 1e250) return Worked(2 * FarBelow(1 / ratio, -power, y.Count - 1, x.Count - 1), above: true);
        double above = PDF.FProbability(f, x.Count - 1, y.Count - 1), below = PDF.FProbability(f, x.Count - 1, y.Count - 1, lowerTail: true);
        return Worked(2 * Math.Min(above, below), above: true);
    }

    /// <summary>
    /// The area of the F distribution below ratio × 2^power, which is 10^-250 at the most: the first term of the series for the incomplete
    /// beta function, beside which all others are nothing. From three degrees of freedom above the line on, a double cannot hold it.
    /// </summary>
    static double FarBelow(double ratio, int power, double above, double below)
    {
        double a = above / 2, x = ratio * (above / below);
        if (a > 1) return 0;
        // The power of two is even, and a is a half or 1.
        int even = Math.ILogB(x) & ~1;
        return Math.ScaleB(Math.Pow(Math.ScaleB(x, -even), a), (int)((even + power) * a)) / (a * Math.Exp(PDF.LogBeta(a, below / 2)));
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
            double e = expected.Numbers[i], d = counts.Numbers[i] - e, square = d * d;
            any = true;
            if (e == 0) nothing = true;
            else sum.Add(square is > 1e-290 and < 1e290 ? square / e : d / e * d);
        }
        if (nothing || !any) return DIV0;
        if (sum.Value < 0) return NUM;
        // The degrees of freedom come from the shape in which the counts are written, whatever that of the expected ones.
        int rows = written.Rows, cols = written.Cols;
        double df = rows > 1 && cols > 1 ? (rows - 1.0) * (cols - 1) : written.Count - 1;
        return Worked(PDF.chivalp(sum.Value, df), above: true);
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
        Middle m = sample.Middle;
        if (!given)
        {
            if (IsLevel(m, sample)) return DIV0;
            sigma = Math.Sqrt((m.Squares / (n - 1)).Value);
        }
        else if (sigma <= 0) return NUM;
        double from = m.From(x).Value;
        Beside(ctx, Math.Max(Math.Abs(x), Math.Max(Math.Abs(sample.A.Min), Math.Abs(sample.A.Max))), Math.ScaleB(sigma, given ? 0 : m.Power) / Math.Sqrt(n));
        // A spread that is given may be next to nothing beside the numbers, and so may what is left of them (second review of 1.4.0, finding 11).
        if (given && (m.Power != 0 || Exact.Doubtful(from, Math.Max(Math.Abs(x), Math.Max(Math.Abs(sample.A.Min), Math.Abs(sample.A.Max))), (int)n)))
            return Worked(PDF.alnorm(-Exact.FromMean(sample.Values, x, sigma)), above: true);
        return Worked(PDF.alnorm(from == 0 ? 0 : from / (sigma / Math.Sqrt(n))), above: true);
    }

    static void RegisterHypothesisTests()
    {
        Reg("T.TEST|TTEST", 4, 4, TTest);
        Reg("F.TEST|FTEST", 2, 2, FTest);
        Reg("CHISQ.TEST|CHITEST", 2, 2, ChiSquareTest);
        Reg("Z.TEST|ZTEST", 2, 3, ZTest);
    }
}
