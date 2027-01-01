#nullable enable
using System;
using System.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// Matrices (MMULT, MINVERSE, MDETERM, MUNIT) and the fitting of lines by least squares (LINEST, LOGEST, TREND,
/// GROWTH).
///
/// A matrix is taken apart (Inverse), and a line is fitted, in numbers of twice the usual figures (Wide), and the answer is
/// rounded once at the end. Ordinary arithmetic loses a figure of an inverse for every factor of ten in the matrix's
/// condition number, and as many of a fitted line when its variables nearly repeat each other; R and Excel do. Here
/// the inverse of a matrix with a condition number of ten thousand million is right to the last figure (the tests
/// hold it to inverses that are known exactly), and a fit agrees with R wherever R itself is good to that many figures.
///
/// Where the answer would be decided by the last figures of what the cells hold (a matrix that is all but singular, a
/// variable that all but repeats the others), and where Excel's answer is not known for certain, the formula is not
/// calculated; the README lists those cases under "Edges to ask Excel".
/// </summary>
internal static partial class FunctionTable
{
    /// <summary>
    /// A variable counts as a combination of the others when what is left of it, once they are taken out, is less than this share of
    /// its size, and so does the constant beside them. The share is R's (lm, 1e-7), which takes out the variables before it alone, so
    /// that there the order of them decides.
    /// </summary>
    const double LeftOfVariable = 1e-7;

    /// <summary>
    /// Puts the numbers in units of the power of two below the largest of them. That rounds nothing, and their squares and products then
    /// stay within the range of a double whatever they were measured in. False where the least of them would lose figures.
    /// </summary>
    static bool InUnits(double[] values, out int unit)
    {
        double largest = 0;
        foreach (double x in values) largest = Math.Max(largest, Math.Abs(x));
        unit = largest == 0 ? 0 : Math.ILogB(largest);
        return InUnitsOf(values, unit);
    }

    static bool InUnitsOf(double[] values, int unit)
    {
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] == 0) continue;
            values[i] = Math.ScaleB(values[i], -unit);
            if (!(Math.Abs(values[i]) is >= 2.2250738585072014E-308 and <= double.MaxValue)) return false;
        }
        return true;
    }

    /// <summary>The number whose logarithm is given. (Of the logarithm of a large number a double holds too few figures after the point.)</summary>
    static double Exp(Wide log) => Math.Exp(log.Hi) * (1 + log.Lo);

    /// <summary>A matrix, row after row. The first thing in it that is no number is the answer: an error itself, anything else #VALUE!.</summary>
    static double[]? MatrixOf(EvalContext ctx, in AsList given, out Value early)
    {
        early = Value.Empty;
        var cells = given.Read(ctx);
        if (cells == null) return null;
        var numbers = new double[cells.Count];
        for (int i = 0; i < numbers.Length; i++)
        {
            byte kind = cells.Kinds[i];
            if (kind != (byte)ValueKind.Number) { early = kind == (byte)ValueKind.Error ? cells.Get(i) : VALUE; return null; }
            numbers[i] = cells.Numbers[i];
        }
        return numbers;
    }

    /// <summary>The one argument of MINVERSE and MDETERM: a square matrix.</summary>
    static double[]? SquareOf(EvalContext ctx, Node arg, out int size, out Value early)
    {
        size = 0;
        if (!ListArg(ctx, arg, out var given, out early)) return null;
        var numbers = MatrixOf(ctx, given, out early);
        if (numbers == null) return null;
        if (given.Rows != given.Cols) { early = VALUE; return null; }
        size = given.Rows;
        return numbers;
    }

    /// <summary>Known y and x as LINEST, LOGEST, TREND and GROWTH take them.</summary>
    sealed class KnownData
    {
        public int N, K, YRows, YCols;
        /// <summary>y is one row: each row of x is a variable. Otherwise each column is.</summary>
        public bool ByRow;
        /// <summary>y, in units of 2^UnitY.</summary>
        public double[] Y = [];
        /// <summary>One array for each variable, N long, in units of 2^UnitX of its own.</summary>
        public double[][] X = [];
        public int UnitY;
        public int[] UnitX = [];
    }

    /// <summary>A line fitted by least squares.</summary>
    sealed class LineFit
    {
        public int N, K, Df;
        public bool Constant;
        /// <summary>
        /// One variable that never varies, or is nothing but 0: it explains nothing. Any line through the mean of y at that one x fits as
        /// well as any other, so the data tell nothing but that mean. As Excel does, the coefficient is given as 0, for viewing only
        /// (third review of 1.4.0, finding 4).
        /// </summary>
        public bool Flat;
        /// <summary>The line goes through every point: what is left over is nothing, or what numbers of twice the figures leave of nothing.</summary>
        public bool Exact;
        /// <summary>The standard errors of the coefficients, in the order of the variables.</summary>
        public double[] SeM = [];
        public double SeB;
        // Form ratios and the residual standard deviation before rounding either sum of squares.
        public Wide SsResid, SsReg;
        /// <summary>The coefficients in the order of the variables, the constant, and the means the line was fitted about.</summary>
        public Wide[] M = [], MeanX = [];
        public Wide B, MeanY;
        /// <summary>The roots of the squares of y, and of each variable, as they were given.</summary>
        public double SizeY;
        public double[] Size = [];
        /// <summary>What a coefficient times the size of its variable may be off by. 0 when they were worked out in whole numbers.</summary>
        public double Off;
        /// <summary>The share that the last figures of Wide make of a sum of as many numbers as there are.</summary>
        public double Rounding;

        /// <summary>The mean of y, in the units of the cells, for a variable that does not vary.</summary>
        public double Mean;
        /// <summary>The line in whole numbers, where the coefficients were taken from it.</summary>
        public ExactFit? InWhole;
        /// <summary>One of those is so small that a double in the units of the data does not hold its figures.</summary>
        public bool Tiny;

        ExactFit? whole;
        /// <summary>The same line in whole numbers. Null where that would be too much work.</summary>
        public ExactFit? WholeLine(KnownData d) => (long)N * (K + 2) * (K + 2) > MostProducts || K > MostVariables ? null : whole ??= ExactFit.Of(d.X, d.Y, Constant);

        /// <summary>
        /// The line's y at a point, or at 0: about the means, where the line was fitted, the mean of y and each coefficient times the
        /// distance from its variable's mean. Doubtful when what it may be off by is seen in the figures of a double.
        /// </summary>
        public Wide At(double[][]? at, int point, out bool doubtful)
        {
            Wide value = MeanY;
            double sizes = SizeY, off = 0;
            for (int j = 0; j < K; j++)
            {
                Wide from = (at == null ? 0 : at[j][point]) - MeanX[j], part = M[j] * from;
                if (Off != 0) off += Off / Size[j] * Math.Abs(from.Hi);
                sizes += Math.Abs(part.Hi);
                value += part;
            }
            doubtful = Tiny || sizes != 0 && !(Math.Abs(value.Hi) > (off + sizes * Rounding) * AllFigures);
            return value;
        }
    }

    /// <summary>Every cell of the data must hold a number. Anything else is #VALUE!, an error too.</summary>
    static bool EveryCellANumber(ArrayValue cells, out Value problem)
    {
        problem = Value.Empty;
        for (int i = 0; i < cells.Count; i++)
        {
            if (cells.Kinds[i] != (byte)ValueKind.Number) { problem = VALUE; return false; }
        }
        return true;
    }

    /// <summary>
    /// Reads known y and known x. One column of y takes each column of x as a variable, one row each row; y and x of
    /// one shape with several rows and columns are one variable, cell beside cell. Without x the variable is 1, 2, 3
    /// and so on, row after row. x of another shape than that is #REF!; then a cell that is not a number is #VALUE!;
    /// then, for the logarithm, a y of nothing or less is #NUM!.
    /// </summary>
    static KnownData? Known(EvalContext ctx, FuncNode call, bool log, out Value early)
    {
        var ys = ctx.ArrayArg(call.Args[0], out early);
        if (ys == null) return null;
        ArrayValue? xs = null;
        if (call.Args.Length > 1 && call.Args[1] is not MissingNode)
        {
            xs = ctx.ArrayArg(call.Args[1], out early);
            if (xs == null) return null;
        }
        // A single y that is no number is #VALUE! whatever the shapes are.
        if (ys.Count == 1 && !EveryCellANumber(ys, out early)) return null;
        int n = ys.Count, k = 1;
        bool byRow = ys.Rows == 1 && ys.Cols > 1, byColumn = ys.Cols == 1;
        bool together = xs != null && !byRow && !byColumn && ys.Rows == xs.Rows && ys.Cols == xs.Cols;
        if (xs != null && !together)
        {
            if (!byRow && !byColumn || (byColumn ? xs.Rows : xs.Cols) != n) { early = REF; return null; }
            k = byColumn ? xs.Cols : xs.Rows;
        }
        if (!EveryCellANumber(ys, out early) || (xs != null && !EveryCellANumber(xs, out early))) return null;
        var data = new KnownData { N = n, K = k, YRows = ys.Rows, YCols = ys.Cols, ByRow = byRow, Y = new double[n], X = new double[k][] };
        for (int j = 0; j < k; j++) data.X[j] = new double[n];
        for (int i = 0; i < n; i++)
        {
            double y = ys.Numbers[i];
            if (log && y <= 0) { early = NUM; return null; }
            data.Y[i] = log ? Math.Log(y) : y;
            if (xs == null) data.X[0][i] = i + 1;
            else if (together) data.X[0][i] = xs.Numbers[i];
            else
                for (int j = 0; j < k; j++) data.X[j][i] = byColumn ? xs.Numbers[i * xs.Cols + j] : xs.Numbers[j * xs.Cols + i];
        }
        data.UnitX = new int[k];
        bool workable = InUnits(data.Y, out data.UnitY);
        for (int j = 0; j < k; j++) workable &= InUnits(data.X[j], out data.UnitX[j]);
        if (!workable) { early = NotCalculatedHere; return null; }
        return data;
    }

    /// <summary>The numbers less their mean (or as they are), in full.</summary>
    static Wide[] AboutMean(double[] values, bool centre, out Wide mean)
    {
        int n = values.Length;
        mean = default;
        if (centre && Array.TrueForAll(values, x => x == values[0])) mean = values[0];
        else if (centre)
        {
            Wide sum = default;
            for (int i = 0; i < n; i++) sum += values[i];
            mean = sum / n;
        }
        var result = new Wide[n];
        for (int i = 0; i < n; i++) result[i] = values[i] - mean;
        return result;
    }

    static Wide SumOfSquares(Wide[] values, int from, int to)
    {
        Wide sum = default;
        for (int i = from; i < to; i++) sum += values[i] * values[i];
        return sum;
    }

    /// <summary>Reflects a column in the plane across v, which stands in the rows from <paramref name="from"/> on of the column it was made from.</summary>
    static void Reflect(Wide[] v, Wide[] column, int from, Wide vv)
    {
        Wide dot = default;
        for (int i = from; i < v.Length; i++) dot += v[i] * column[i];
        if (dot.Hi == 0) return;
        Wide factor = (dot + dot) / vv;
        for (int i = from; i < v.Length; i++) column[i] -= factor * v[i];
    }

    /// <summary>The figures of a double: what is off by less than one part in as many is right to the last of them.</summary>
    const double AllFigures = 1L << 53;

    /// <summary>The most products, and variables, from which a line is worked out in whole numbers.</summary>
    const long MostProducts = 10_000_000;
    const int MostVariables = 40;

    /// <summary>
    /// The least-squares line, by Householder's reflections. With a constant, y and every variable are taken about
    /// their means and the constant comes back from the means afterwards. Null when there are more numbers to find
    /// than observations, and when a variable, once the others are taken out of it, is next to nothing: it is
    /// a combination of them or, beside a constant, does not vary. R leaves such a variable out and says so; Excel
    /// leaves one out too, but not always the same one. A single variable that does not vary has the coefficient 0.
    /// With <paramref name="errors"/> also what is left over and the standard errors.
    /// </summary>
    static LineFit? Fit(KnownData d, bool constant, bool errors = false)
    {
        int n = d.N, k = d.K, found = k + (constant ? 1 : 0);
        if (k == 1 && Array.TrueForAll(d.X[0], x => x == (constant ? d.X[0][0] : 0)))
        {
            var flat = new LineFit { N = n, K = 1, Constant = constant, Flat = true, Exact = n == 1, SeM = [0], M = new Wide[1], MeanX = new Wide[1] };
            if (constant)
            {
                Added mean = Added.Of(tally => { foreach (double y in d.Y) tally.Number(Math.ScaleB(y, d.UnitY)); }, 0, n);
                if (mean.Unsure) Value.Unsure++;
                flat.Mean = mean.Value;
            }
            return flat;
        }
        if (n < found) return null;
        var fit = new LineFit
        {
            N = n, K = k, Constant = constant, Df = n - found, M = new Wide[k], SeM = new double[k], MeanX = new Wide[k], Size = new double[k],
            Rounding = Math.ScaleB((double)n * k, -104),
        };
        Wide[] y = AboutMean(d.Y, constant, out fit.MeanY);
        var a = new Wide[k][];
        var diagonal = new Wide[k];
        for (int j = 0; j < k; j++) a[j] = AboutMean(d.X[j], constant, out fit.MeanX[j]);
        for (int j = 0; j < k; j++)
        {
            // The rows of this column above j already hold its part along the earlier variables; left is the size of
            // the rest, against the size of the variable as it was given.
            Wide left = Wide.Sqrt(SumOfSquares(a[j], j, n));
            double given = 0;
            foreach (double x in d.X[j]) given += x * x;
            fit.Size[j] = Math.Sqrt(given);
            if (!(left.Hi > LeftOfVariable * fit.Size[j])) return null;
            Wide alpha = a[j][j].Hi > 0 ? -left : left;
            a[j][j] -= alpha;
            Wide vv = SumOfSquares(a[j], j, n);
            for (int c = j + 1; c < k; c++) Reflect(a[j], a[c], j, vv);
            Reflect(a[j], y, j, vv);
            diagonal[j] = alpha;
        }
        // What the reflections leave is a triangle: its diagonal is kept apart, and row i of column c stands in a[c][i]. Its inverse says
        // what is left of each variable beside all the others, before and after it: 1 over the root of the squares of its row. Many
        // variables that are each a little apart from the one before can together be next to nothing apart (Codex, 30 December 2026).
        var inverse = new Wide[k, k];
        for (int j = k - 1; j >= 0; j--)
        {
            inverse[j, j] = (Wide)1 / diagonal[j];
            for (int i = j - 1; i >= 0; i--)
            {
                Wide s = default;
                for (int c = i + 1; c <= j; c++) s += a[c][i] * inverse[c, j];
                inverse[i, j] = -s / diagonal[i];
            }
        }
        var spread = new Wide[k];
        double closest = 1;         // the least that the others leave of a variable, as a share of its size
        for (int j = 0; j < k; j++)
        {
            for (int c = j; c < k; c++) spread[j] += inverse[j, c] * inverse[j, c];
            double left = 1 / Math.Sqrt(spread[j].Hi) / fit.Size[j];
            if (!(left > LeftOfVariable)) return null;
            closest = Math.Min(closest, left);
        }
        Wide spreadOfConstant = default;
        double parts = 0;
        if (constant)
        {
            // The constant is the mean of y less each coefficient times its variable's mean.
            spreadOfConstant = (Wide)1 / n;
            for (int c = 0; c < k; c++)
            {
                Wide t = default;
                for (int i = 0; i <= c; i++)
                {
                    Wide part = inverse[i, c] * fit.MeanX[i];
                    t += part;
                    parts += Math.Abs(part.Hi);
                }
                spreadOfConstant += t * t;
            }
            // A column of ones is as much a variable as the others.
            if (!(1 / Math.Sqrt(spreadOfConstant.Hi * n) > LeftOfVariable)) return null;
        }
        var m = fit.M;
        double size = 0, sizes = 0;
        foreach (double given in d.Y) size += given * given;
        fit.SizeY = Math.Sqrt(size);
        for (int j = k - 1; j >= 0; j--)
        {
            Wide s = y[j];
            for (int c = j + 1; c < k; c++) s -= a[c][j] * m[c];
            m[j] = s / diagonal[j];
            sizes += Math.Abs(m[j].Hi) * fit.Size[j];
        }
        // The first k rows of y now hold what the line explains, the rest what it leaves.
        Wide explained = SumOfSquares(y, 0, k), rest = SumOfSquares(y, k, n);
        fit.SsReg = explained;
        fit.SsResid = rest;
        fit.Exact = fit.Df == 0 || !(fit.SsResid.Value > 1e-56 * size);
        // What the last figures of this arithmetic may make of a coefficient times the size of its variable: the more, the closer the
        // variables lie together. Where that shows, as where next to nothing is left of a coefficient, of the constant or of the distances
        // from the line, all of it is worked out in whole numbers (second review of 1.4.0, finding 10).
        double over = Math.Sqrt(rest.Hi), sum = fit.SizeY + sizes, sumToo = sum + k * over / closest;
        fit.Off = sumToo / closest * fit.Rounding;
        bool doubtful = false;
        for (int j = 0; j < k; j++) doubtful |= fit.Off != 0 && !(Math.Abs(m[j].Hi) * fit.Size[j] > fit.Off * AllFigures);
        if (constant)
        {
            fit.B = fit.At(null, 0, out bool constantDoubtful);
            doubtful |= constantDoubtful;
        }
        if (errors && fit.Df > 0)
        {
            // The same of the squares that the line leaves and explains, and of the standard errors.
            double least = 2 * AllFigures * fit.Rounding;
            doubtful |= !(over > sum * least) || !(Math.Sqrt(explained.Hi) > sumToo * least) || !(closest > k * least)
                || constant && !(Math.Sqrt(spreadOfConstant.Hi) > parts * k / closest * least);
        }
        if (doubtful)
        {
            if (fit.WholeLine(d) is { } whole)
            {
                fit.InWhole = whole;
                for (int j = 0; j < k; j++)
                {
                    m[j] = whole.Coefficient(j, 0);
                    fit.Tiny |= Math.Abs(m[j].Hi) < 1e-270 && !whole.IsNothing(j);
                }
                if (constant) fit.B = whole.Constant(0);
                fit.SsReg = whole.Explained(0);
                fit.SsResid = whole.LeftOver(0);
                fit.Exact = fit.Df == 0 || !(fit.SsResid.Value > 1e-56 * size);
                fit.Off = 0;
            }
            else Value.Unsure++;
        }
        if (errors && fit.Df > 0 && fit.InWhole == null)
        {
            // The variance of each coefficient is what is left over for each degree of freedom, times the sum of the squares of its row.
            Wide variance = rest / fit.Df;
            for (int j = 0; j < k; j++) fit.SeM[j] = Wide.Sqrt(variance * spread[j]).Value;
            if (constant) fit.SeB = Wide.Sqrt(variance * spreadOfConstant).Value;
        }
        return fit;
    }

    /// <summary>A logical argument that may be left out, or left empty between commas, with its usual value.</summary>
    static bool Choice(EvalContext ctx, FuncNode call, int index, bool usual, out bool choice, out Value error)
    {
        choice = usual;
        error = Value.Empty;
        if (index >= call.Args.Length || call.Args[index] is MissingNode) return true;
        // Of several cells the first counts where the function is the whole formula. In another function Excel for Windows does not keep to that
        // in every row of the answer, and Excel for Mac does (30 December 2026): not calculated.
        Value v = Listed(ctx, call.Args[index]);
        if (v.Kind == ValueKind.Range && !ctx.Blocked) v = Lone(ctx, v, SeveralForOne);
        if (ctx.Blocked) { error = Value.Empty; return false; }
        if (v.Kind == ValueKind.Array) v = Lone(ctx, v, SeveralForOne);
        if (v.IsError) { error = v; return false; }
        if (Truth(v, out choice)) return true;
        error = VALUE;
        return false;
    }

    /// <summary>
    /// Is there one line compatible with the rounding of every row? Only called for statistics which
    /// would otherwise be refused. A large observation cannot pay for a discrepancy in a small one.
    /// Work in the same power-of-two units as Fit. The displayed coefficients are never replaced.
    /// </summary>
    static bool FitsCellPrecision(KnownData d, LineFit fit, bool log)
    {
        int n = d.N, k = d.K;
        if (!double.IsFinite(fit.SsResid.Value) || !(fit.SsResid.Value > 0) || fit.Tiny) return false;
        double logUnit = log ? Math.ScaleB(1.0, -d.UnitY) : 0;
        // Each input can be off by one part in 2^53. For log(y), allow the relative error of y
        // as an absolute error in its log, plus the rounding of the logarithm.
        double Scale(int i, Wide[] m)
        {
            double s = log ? logUnit + 2 * Math.Abs(d.Y[i]) : Math.Abs(d.Y[i]);
            for (int j = 0; j < k; j++) s += Math.Abs((m[j] * d.X[j][i]).Value);
            return s;
        }
        Wide Difference(int i, Wide[] m, Wide b)
        {
            Wide r = d.Y[i] - b;
            for (int j = 0; j < k; j++) r -= m[j] * d.X[j][i];
            return r;
        }
        bool Covers(Wide[] m, Wide b)
        {
            // With an intercept, every row gives an interval for a change in that intercept.
            // A common point of all the intervals suffices. Recheck in Wide after moving it.
            double low = fit.Constant ? double.NegativeInfinity : 0;
            double high = fit.Constant ? double.PositiveInfinity : 0;
            for (int i = 0; i < n; i++)
            {
                double s = Math.ScaleB(Scale(i, m), -53);
                Wide r = Difference(i, m, b);
                if (!double.IsFinite(s) || !double.IsFinite(r.Value)) return false;
                low = Math.Max(low, (r - s).Value);
                high = Math.Min(high, (r + s).Value);
                if (low > high) return false;
            }
            if (low <= 0 && high >= 0) return true;
            b += (low + high) / 2;
            for (int i = 0; i < n; i++)
                if (!(Math.Abs(Difference(i, m, b).Value) <= Math.ScaleB(Scale(i, m), -53))) return false;
            return true;
        }
        if (Covers(fit.M, fit.B)) return true;

        // Ordinary least squares can move a residual onto a small row. Seek a witness by fitting
        // the residuals with each row weighted in its own units. This is only a check. A poor
        // second fit or a single row outside the allowance still means no result.
        if ((long)n * (k + 2) * (k + 2) > MostProducts || k > MostVariables) return false;
        bool adjustConstant = fit.Constant;
        double budget = 0;
        for (int i = 0; i < n; i++)
        {
            double s = Scale(i, fit.M);
            budget += s * s;
            // A zero at the origin fixes the intercept exactly.
            if (s == 0) adjustConstant = false;
        }
        if (!double.IsFinite(budget) || fit.SsResid.Value > Math.ScaleB(budget, -106)) return false;
        int p = k + (adjustConstant ? 1 : 0);
        var test = new KnownData { N = n, K = p, X = new double[p][], Y = new double[n], UnitX = new int[p] };
        for (int j = 0; j < p; j++) test.X[j] = new double[n];
        Wide offset = adjustConstant ? fit.B : default;
        for (int i = 0; i < n; i++)
        {
            double s = Scale(i, fit.M);
            if (s == 0) continue;
            test.Y[i] = Difference(i, fit.M, offset).Value / s;
            for (int j = 0; j < k; j++) test.X[j][i] = d.X[j][i] / s;
            if (adjustConstant) test.X[k][i] = 1 / s;
        }
        if (!InUnits(test.Y, out test.UnitY)) return false;
        for (int j = 0; j < p; j++) if (!InUnits(test.X[j], out test.UnitX[j])) return false;
        LineFit? change = Fit(test, false);
        if (change == null || change.Flat || change.Tiny) return false;
        var slopes = new Wide[k];
        for (int j = 0; j < k; j++) slopes[j] = fit.M[j] + change.M[j].Times(test.UnitY - test.UnitX[j]);
        if (adjustConstant) offset += change.M[k].Times(test.UnitY - test.UnitX[k]);
        return Covers(slopes, offset);
    }

    // A line can pass through the shortest round-trip decimals exactly but not the stored binary
    // numbers. Prove this distinction only for the view of LINEST with statistics. This method
    // neither changes the observations nor supplies coefficients or predictions to other fits.
    static double[]? DecimalLine(KnownData data, bool constant)
    {
        int n = data.N, k = data.K, p = k + (constant ? 1 : 0);
        if (n <= p || p > 12 || (long)n * (p + 1) * (p + 1) > 250_000) return null;
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var row = new BigInteger[p + 1][];
        var scale = new BigInteger[p + 1];
        if (constant)
        {
            row[k] = new BigInteger[n];
            Array.Fill(row[k], BigInteger.One);
            scale[k] = BigInteger.One;
        }
        // One power of ten per column. Read all digits, including exponents, without a second
        // conversion to floating point. Undo the exact power-of-two scaling used in Fit.
        var parts = new (long digits, int power)[n];
        for (int j = 0; j <= p; j++)
        {
            if (constant && j == k) continue;
            double[] col = j == p ? data.Y : data.X[j];
            int unit = j == p ? data.UnitY : data.UnitX[j], least = 0;
            for (int i = 0; i < n; i++)
            {
                double x = Math.ScaleB(col[i], unit);
                if (!double.IsFinite(x)) return null;
                string token = x.ToString("R", culture);
                int e = token.IndexOf('E'), power = 0;
                if (e >= 0) { power = int.Parse(token.AsSpan(e + 1), culture); token = token[..e]; }
                int dot = token.IndexOf('.');
                if (dot >= 0) { power -= token.Length - dot - 1; token = token.Remove(dot, 1); }
                parts[i] = (long.Parse(token, culture), power);
                least = Math.Min(least, power);
            }
            scale[j] = BigInteger.Pow(10, -least);
            row[j] = new BigInteger[n];
            for (int i = 0; i < n; i++) row[j][i] = parts[i].digits * BigInteger.Pow(10, parts[i].power - least);
        }
        // Fraction-free elimination of the Gram matrix of [X | y]. Full rank of X gives
        // positive pivots. The last entry vanishes exactly if y is in its column space.
        var a = new BigInteger[p + 1, p + 1];
        for (int j = 0; j <= p; j++)
            for (int l = j; l <= p; l++)
            {
                BigInteger sum = 0;
                for (int i = 0; i < n; i++) sum += row[j][i] * row[l][i];
                a[j, l] = a[l, j] = sum;
            }
        BigInteger explained = constant ? n * a[p, p] - a[k, p] * a[k, p] : a[p, p];
        if (explained.Sign <= 0) return null;
        BigInteger previous = BigInteger.One;
        for (int j = 0; j < p; j++)
        {
            BigInteger pivot = a[j, j];
            if (pivot.Sign <= 0) return null;
            for (int l = 0; l <= p; l++)
            {
                if (l == j) continue;
                BigInteger by = a[l, j];
                for (int c = 0; c <= p; c++) a[l, c] = (a[l, c] * pivot - a[j, c] * by) / previous;
            }
            previous = pivot;
        }
        if (!a[p, p].IsZero) return null;
        var values = new double[k + 2];
        for (int j = 0; j < p; j++)
        {
            values[j] = Exact.Ratio(a[j, p] * scale[j], previous * scale[p], 0);
            if (!a[j, p].IsZero && !double.IsNormal(values[j])) return null;
        }
        values[k + 1] = Exact.Ratio(explained, scale[p] * scale[p] * (constant ? n : 1), 0);
        return double.IsNormal(values[k + 1]) && values[k + 1] > 0 ? values : null;
    }

    /// <summary>LINEST and LOGEST: the coefficients, last variable first, then the constant; with statistics, four rows more.</summary>
    static Value LineEstimate(EvalContext ctx, FuncNode call, bool log)
    {
        if (!Choice(ctx, call, 2, true, out bool constant, out var error) || !Choice(ctx, call, 3, false, out bool statistics, out error)) return error;
        var data = Known(ctx, call, log, out var early);
        if (data == null) return early;
        var fit = Fit(data, constant, statistics);
        if (fit == null) return log ? NotCalculatedHere : PolynomialView(ctx, data, call, constant, statistics);
        ctx.MadeOf(Value.Scaled(fit.SizeY, data.UnitY), 0);
        // Neither the coefficient of a variable that does not vary is known nor, beside it, the constant.
        if (fit.Flat) { ctx.TaintedByInput = true; Value.Unsure++; }
        int k = fit.K, width = k + 1;
        Wide total = fit.SsReg + fit.SsResid;
        double[]? shown = null;
        // Back from the units of the data to those of the cells.
        Value Coefficient(int j)
        {
            if (shown != null) return Real(shown[j]);
            int unit = data.UnitY - data.UnitX[j];
            Wide x = fit.InWhole is { } whole ? whole.Coefficient(j, unit) : fit.M[j].Times(unit);
            return log ? Value.NotNothing(Exp(x)) : Real(x.Value);
        }
        Wide alone = fit.Flat ? fit.Mean : fit.InWhole is { } all ? all.Constant(data.UnitY) : fit.B.Times(data.UnitY);
        Value InUnitsOfY(double x, int times) => Real(Value.Scaled(x, times * data.UnitY));
        // The standard error of a coefficient, or of the constant, which comes last.
        Value ErrorOf(int j, double given)
        {
            int unit = data.UnitY - (j < k ? data.UnitX[j] : 0);
            return Real(fit.Exact ? 0 : fit.InWhole is { } whole ? whole.Error(j, fit.Df, unit) : Value.Scaled(given, unit));
        }
        // On a line there is no finite F. A tiny residual alone cannot prove
        // a perfect fit. Retain the per-cell precision check for ordinary lines
        // and growth curves. In several predictors an exact decimal solution
        // is required before rounding can be taken to explain the residual.
        if (statistics)
        {
            if (fit.Flat && fit.N > 1) return NotCalculatedHere;
            bool unresolved = fit.Exact && !fit.Flat && fit.Df > 0 && !log && fit.InWhole is not { Through: true };
            if (unresolved || !fit.Exact && !(fit.SsResid.Value > 1e-24 * total.Value))
            {
                if (log || k == 1 && !unresolved)
                {
                    if (!FitsCellPrecision(data, fit, log)) return NotCalculatedHere;
                }
                else
                {
                    shown = DecimalLine(data, constant);
                    if (shown == null) return NotCalculatedHere;
                    alone = shown[k];
                }
                fit.Exact = true;
            }
            if (fit.Exact)
            {
                // A matching cache cannot validate an undefined F or the decimal interpretation.
                ctx.TaintedByInput = true;
                Value.Unsure++;
                fit.SsResid = 0;
            }
        }
        var result = new ArrayValue(statistics ? 5 : 1, width);
        for (int j = 0; j < k; j++) result.Set(j, Coefficient(k - 1 - j));
        result.Set(k, log ? Value.NotNothing(Exp(alone)) : Real(alone.Value));
        if (statistics)
        {
            for (int i = width; i < 5 * width; i++) result.Set(i, NA);
            for (int j = 0; j < k; j++) result.Set(width + j, ErrorOf(k - 1 - j, fit.SeM[k - 1 - j]));
            if (constant) result.Set(width + k, ErrorOf(k, fit.SeB));
            result.Set(2 * width, fit.Exact ? Value.Num(1) : Real((fit.SsReg / total).Value));
            result.Set(2 * width + 1, fit.Exact ? Value.Num(0) : InUnitsOfY(Wide.Sqrt(fit.SsResid / fit.Df).Value, 1));
            result.Set(3 * width, fit.Exact ? NUM : Real((fit.SsReg / k / (fit.SsResid / fit.Df)).Value));
            result.Set(3 * width + 1, Value.Num(fit.Df));
            result.Set(4 * width, shown != null ? Real(shown[k + 1]) : fit.InWhole is { } line ? Real(line.Explained(2 * data.UnitY).Value) : InUnitsOfY(fit.SsReg.Value, 2));
            result.Set(4 * width + 1, !fit.Exact && fit.InWhole is { } about ? Real(about.LeftOver(2 * data.UnitY).Value) : InUnitsOfY(fit.SsResid.Value, 2));
        }
        result.DetectNumbers();
        return Value.Arr(result);
    }

    /// <summary>TREND and GROWTH: the fitted line at new x, or at the known x when no new x are given.</summary>
    static Value LineAt(EvalContext ctx, FuncNode call, bool log)
    {
        if (!Choice(ctx, call, 3, true, out bool constant, out var error)) return error;
        var data = Known(ctx, call, log, out var early);
        if (data == null) return early;
        int k = data.K, rows = data.YRows, cols = data.YCols, points = data.N;
        double[][] at = data.X;
        if (call.Args.Length > 2 && call.Args[2] is not MissingNode)
        {
            var given = ctx.ArrayArg(call.Args[2], out Value whole);
            if (given == null) return whole;
            if (k == 1) { rows = given.Rows; cols = given.Cols; points = given.Count; }
            else
            {
                // Several variables: the new x must have a column (or, for y in a row, a row) for each.
                if ((data.ByRow ? given.Rows : given.Cols) != k) return REF;
                points = data.ByRow ? given.Cols : given.Rows;
                rows = data.ByRow ? 1 : points;
                cols = data.ByRow ? points : 1;
            }
            if (!EveryCellANumber(given, out var problem))
            {
                // Excel does not give one error for all of them: =TREND(A1:A5,L1:L5,G1:G3,{TRUE,TRUE}) shows the value for G1 though G2 is #N/A.
                // What it gives for the others has not been asked.
                ctx.TaintedByFunction = true;
                return problem;
            }
            at = new double[k][];
            for (int j = 0; j < k; j++)
            {
                at[j] = new double[points];
                for (int i = 0; i < points; i++) at[j][i] = k == 1 ? given.Numbers[i] : data.ByRow ? given.Numbers[j * given.Cols + i] : given.Numbers[i * given.Cols + j];
                if (!InUnitsOf(at[j], data.UnitX[j])) return NotCalculatedHere;
            }
        }
        var fit = Fit(data, constant);
        if (fit == null) return log ? NotCalculatedHere : PolynomialView(ctx, data, call, constant, false, at, rows, cols);
        ctx.MadeOf(Value.Scaled(fit.SizeY, data.UnitY), 0);
        var result = new ArrayValue(rows, cols);
        for (int i = 0; i < points; i++)
        {
            // Where little is left of what it is added from, it is worked out in whole numbers, as LINEST's constant is.
            Wide there = fit.At(at, i, out bool doubtful).Times(data.UnitY);
            // Where the variable does not vary, y is known at that one x alone.
            if (fit.Flat)
            {
                there = fit.Mean;
                if (at[0][i] != (constant ? data.X[0][0] : 0)) { ctx.TaintedByInput = true; Value.Unsure++; }
            }
            else if (doubtful)
            {
                if (fit.WholeLine(data) is { } whole) there = whole.At(Array.ConvertAll(at, variable => variable[i]), data.UnitY);
                else Value.Unsure++;
            }
            result.Set(i, log ? Value.NotNothing(Exp(there)) : Real(there.Value));
        }
        result.DetectNumbers();
        return Value.Arr(result);
    }

    /// <summary>
    /// The product of two matrices: each element is the exact total of its products, rounded once (Added). The products of a row are
    /// added side by side in the order of the columns, as Excel adds them, with what that rounds away kept beside; an element that these
    /// do not settle is worked out in full. Matrices of whole numbers whose sums a double holds need none of that.
    ///
    /// Where nobody can tell from the products whether anything is left of them, a single number is 0 for viewing only, as SUMPRODUCT's is.
    /// In a larger product (a matrix times its inverse has dozens of such elements) the element is its exact total like the others.
    /// </summary>
    static Value Multiplied(EvalContext ctx, double[] a, double[] b, int rows, int inner, int cols)
    {
        var result = new ArrayValue(rows, cols, allNumbers: true);
        var (whole, largest, least) = SizesOf(a);
        var (wholeToo, largestToo, leastToo) = SizesOf(b);
        bool plain = whole && wholeToo && largest * largestToo * inner < WrittenTotal.WholeNumbersEnd;
        // What a product rounds away is a double unless the product is next to nothing.
        bool vanishing = least * leastToo < Running.Vanishing;
        double[] low = new double[plain ? 0 : cols], off = new double[low.Length];
        int taken = 0;
        double size = rows * (long)cols == 1 ? largest * largestToo * inner : 0;
        // Only the Windows replay needs the alternate row sums. In the
        // ordinary calculation stop looking as soon as we know a second
        // product rounding can change a term. Keep the accurate dot product.
        double[]? extended = !plain && ctx.Turn == EvalContext.Totals ? new double[cols] : null;
        for (int i = 0; i < rows; i++)
        {
            var sums = result.Numbers.AsSpan(i * cols, cols);
            Array.Clear(low);
            Array.Fill(off, vanishing ? double.NaN : 0);
            if (extended != null) Array.Clear(extended);
            for (int t = 0; t < inner; t++)
            {
                EvalContext.Steps(ref taken, cols);
                double x = a[i * inner + t];
                if (x == 0) continue;
                var by = b.AsSpan(t * cols, cols);
                if (plain) for (int j = 0; j < sums.Length; j++) sums[j] += x * by[j];
                else
                {
                    if (extended != null)
                    {
                        for (int j = 0; j < cols; j++)
                            extended[j] += ctx.ProductView(x, by[j], x * by[j]);
                    }
                    else if (!ctx.ProductDiffers)
                    {
                        for (int j = 0; j < cols && !ctx.ProductDiffers; j++)
                            ctx.ProductView(x, by[j], x * by[j]);
                    }
                    AddProducts(sums, low, off, x, by);
                }
            }
            for (int j = 0; j < low.Length; j++)
            {
                double excel = extended == null ? sums[j] : extended[j];
                if (ctx.SumsAs == 0 && Added.Quick(sums[j], low[j], off[j], 0, inner, size, out double total)) sums[j] = ctx.Met(total, excel, largest * largestToo * inner);
                else
                {
                    EvalContext.Steps(ref taken, inner * 16);
                    Added answer = InFull(a, b, i, j, inner, cols, excel, ctx.SumsAs != 0);
                    if (answer.Unsure && answer.Exact != 0 && rows * (long)cols > 1) answer = new(answer.Exact);
                    // One sum beyond the largest number, and the whole answer is #NUM!.
                    Value element = Give(ctx, answer, excel, excel, 1, largest * largestToo * inner);
                    if (element.IsError) return element;
                    sums[j] = element.Number;
                }
            }
        }
        return Value.Arr(result);
    }

    static Added InFull(double[] a, double[] b, int i, int j, int inner, int cols, double excel, bool compare) =>
        Added.Of(tally => { for (int t = 0; t < inner; t++) tally.Product(a[i * inner + t], b[t * cols + j]); }, excel, 1, compare);

    /// <summary>Whether all are whole numbers, the largest size, and the least but for 0.</summary>
    static (bool Whole, double Largest, double Least) SizesOf(double[] numbers)
    {
        bool whole = true;
        double largest = 0, least = double.PositiveInfinity;
        foreach (double x in numbers)
        {
            double size = Math.Abs(x);
            whole &= size == Math.Floor(size);
            largest = Math.Max(largest, size);
            if (size != 0) least = Math.Min(least, size);
        }
        return (whole, largest, least);
    }

    /// <summary>x times each of a row's numbers added to the sum beside it, and what that rounds away to <paramref name="low"/> and <paramref name="off"/> (Running.AddProduct).</summary>
    static void AddProducts(Span<double> sums, Span<double> low, Span<double> off, double x, ReadOnlySpan<double> by)
    {
        int j = 0, width = Vector<double>.Count;
        var xs = new Vector<double>(x);
        for (; j <= sums.Length - width; j += width)
        {
            Vector<double> y = new(by[j..]), sum = new(sums[j..]);
            Vector<double> p = xs * y, lost = System.Numerics.Vector.FusedMultiplyAdd(xs, y, -p);
            Vector<double> t = sum + p, z = t - sum, left = (sum - (t - z)) + (p - z);
            t.CopyTo(sums[j..]);
            (new Vector<double>(low[j..]) + lost + left).CopyTo(low[j..]);
            (new Vector<double>(off[j..]) + System.Numerics.Vector.Abs(lost) + System.Numerics.Vector.Abs(left)).CopyTo(off[j..]);
        }
        for (; j < sums.Length; j++)
        {
            double y = by[j], sum = sums[j], p = x * y, lost = Math.FusedMultiplyAdd(x, y, -p), t = sum + p, z = t - sum, left = (sum - (t - z)) + (p - z);
            sums[j] = t;
            low[j] = low[j] + lost + left;
            off[j] = off[j] + Math.Abs(lost) + Math.Abs(left);
        }
    }

    static void RegisterMatrices()
    {
        Reg("MMULT", 2, 2, (ctx, call) =>
        {
            if (!ListArg(ctx, call.Args[0], out var left, out var early) || !ListArg(ctx, call.Args[1], out var right, out early)) return early;
            var a = MatrixOf(ctx, left, out early);
            if (a == null) return early;
            var b = MatrixOf(ctx, right, out early);
            if (b == null) return early;
            int rows = left.Rows, inner = left.Cols, cols = right.Cols;
            if (inner != right.Rows) return VALUE;
            if ((long)rows * cols > RangeArea.MostAsArray) return NotCalculatedHere;
            return Multiplied(ctx, a, b, rows, inner, cols);
        });
        Reg("MINVERSE", 1, 1, (ctx, call) =>
        {
            var matrix = SquareOf(ctx, call.Args[0], out int size, out var early);
            if (matrix == null) return early;
            switch (Inverse.Of(matrix, size, out double[] inverse))
            {
                case MatrixKind.Singular: return NUM;
                case MatrixKind.Doubtful: return NotCalculatedHere;
            }
            var result = new ArrayValue(size, size, allNumbers: true);
            Array.Copy(inverse, result.Numbers, inverse.Length);
            return Value.Arr(result);
        });
        Reg("MDETERM", 1, 1, (ctx, call) =>
        {
            var matrix = SquareOf(ctx, call.Args[0], out int size, out var early);
            if (matrix == null) return early;
            return Inverse.Determinant(matrix, size, out double determinant) switch
            {
                MatrixKind.Singular => Value.Num(0),
                MatrixKind.Doubtful => NotCalculatedHere,
                _ => Real(determinant),
            };
        });
        Reg("MUNIT", 1, 1, (ctx, call) =>
        {
            if (!Num(ctx, call.Args[0], out double size, out var error)) return error;
            if (size < 1) return VALUE;
            size = Math.Floor(size);
            if (size * size > RangeArea.MostAsArray) return NotCalculatedHere;
            int n = (int)size;
            var result = new ArrayValue(n, n, allNumbers: true);
            for (int i = 0; i < n; i++) result.Numbers[i * n + i] = 1;
            return Value.Arr(result);
        });
        Reg("LINEST", 1, 4, (ctx, call) => LineEstimate(ctx, call, log: false));
        Reg("LOGEST", 1, 4, (ctx, call) => LineEstimate(ctx, call, log: true));
        Reg("TREND", 1, 4, (ctx, call) => LineAt(ctx, call, log: false));
        Reg("GROWTH", 1, 4, (ctx, call) => LineAt(ctx, call, log: true));
    }
}
