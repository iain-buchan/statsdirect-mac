#nullable enable
using System;
using System.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// Matrices (MMULT, MINVERSE, MDETERM, MUNIT) and the fitting of lines by least squares (LINEST, LOGEST, TREND,
/// GROWTH).
///
/// A matrix is taken apart, and a line is fitted, in numbers of twice the usual figures (Wide), and the answer is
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
    /// The condition number (the largest column sum of a matrix times that of its inverse) from which a matrix counts
    /// as all but singular: a change in the twelfth figure of one cell would then change the first figure of the answer.
    /// </summary>
    const double WorstCondition = 1e12;

    /// <summary>The most rows a matrix may have and be inverted here: taking apart a larger one in twice the figures takes seconds.</summary>
    const int LargestMatrix = 256;

    /// <summary>
    /// A variable counts as a combination of the ones before it when what is left of it, once they are taken out, is
    /// less than this share of its size. It is R's measure (lm, 1e-7).
    /// </summary>
    const double LeftOfVariable = 1e-7;

    /// <summary>
    /// The sizes between which the numbers of a matrix, or of the data for a line, are worked on. Smaller or larger,
    /// their squares and products leave the range in which twice the figures can be carried, and the answer would be
    /// no better than ordinary arithmetic gives: the formula is not calculated.
    /// </summary>
    const double SmallestScale = 1e-100, LargestScale = 1e100;

    /// <summary>Whether the largest of the numbers, unless all of them are nothing, is of a size that can be worked on.</summary>
    static bool WithinScale(double[] values)
    {
        double largest = 0;
        foreach (double x in values) largest = Math.Max(largest, Math.Abs(x));
        return largest == 0 || (largest >= SmallestScale && largest <= LargestScale);
    }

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

    /// <summary>What a square matrix turned out to be.</summary>
    enum MatrixKind { Sound, Singular, Doubtful }

    /// <summary>A row or a column of nothing but zeros: singular by any arithmetic.</summary>
    static bool HasEmptyLine(double[] m, int n)
    {
        for (int i = 0; i < n; i++)
        {
            bool row = true, column = true;
            for (int j = 0; j < n && (row || column); j++)
            {
                if (m[i * n + j] != 0) row = false;
                if (m[j * n + i] != 0) column = false;
            }
            if (row || column) return true;
        }
        return false;
    }

    /// <summary>The largest sum of the sizes of a column's numbers; not a number when any of them is not.</summary>
    static double LargestColumnSum(double[] m, int n)
    {
        double largest = 0;
        for (int j = 0; j < n; j++)
        {
            double sum = 0;
            for (int i = 0; i < n; i++) sum += Math.Abs(m[i * n + j]);
            if (double.IsNaN(sum)) return sum;
            if (sum > largest) largest = sum;
        }
        return largest;
    }

    /// <summary>
    /// Takes a square matrix apart (row by row, the largest number left in each column as its pivot) and gives its
    /// determinant and its inverse.
    ///
    /// Singular: a row or a column is nothing but zeros, so the determinant is 0 and there is no inverse, whatever
    /// the arithmetic. Doubtful: the matrix is singular or all but singular in some other way, too large, or of
    /// numbers too small or too large to work on. Excel's answer then depends on the order of its own arithmetic: its
    /// description of MDETERM says that the determinant of a singular matrix may differ from zero by 1E-16, and for
    /// 1, 2, 3; 4, 5, 6; 7, 8, 9, whose determinant is 0, the usual elimination gives 6.66E-16.
    /// </summary>
    static MatrixKind TakeApart(double[] matrix, int n, out double determinant, out double[] inverse)
    {
        determinant = 0;
        inverse = [];
        if (HasEmptyLine(matrix, n)) return MatrixKind.Singular;
        if (n > LargestMatrix) return MatrixKind.Doubtful;
        double scale = LargestColumnSum(matrix, n);
        if (!(scale >= SmallestScale && scale <= LargestScale)) return MatrixKind.Doubtful;
        var a = new Wide[n * n];
        for (int i = 0; i < a.Length; i++) a[i] = matrix[i];
        var order = new int[n];
        for (int i = 0; i < n; i++) order[i] = i;
        int sign = 1;
        for (int k = 0; k < n; k++)
        {
            int pivotRow = k;
            double largest = Math.Abs(a[k * n + k].Hi);
            for (int i = k + 1; i < n; i++)
            {
                double size = Math.Abs(a[i * n + k].Hi);
                if (size > largest) { largest = size; pivotRow = i; }
            }
            if (!(largest > 0)) return MatrixKind.Doubtful;         // nothing left to divide by
            if (pivotRow != k)
            {
                for (int j = 0; j < n; j++) (a[k * n + j], a[pivotRow * n + j]) = (a[pivotRow * n + j], a[k * n + j]);
                (order[k], order[pivotRow]) = (order[pivotRow], order[k]);
                sign = -sign;
            }
            Wide pivot = a[k * n + k];
            for (int i = k + 1; i < n; i++)
            {
                if (a[i * n + k].Hi == 0) continue;
                Wide factor = a[i * n + k] / pivot;
                a[i * n + k] = factor;
                for (int j = k + 1; j < n; j++) a[i * n + j] -= factor * a[k * n + j];
            }
        }
        // The inverse, a column at a time: the column of the unit matrix, its rows in the order the pivots left them,
        // down through the multipliers and back up through what is left.
        var found = new double[n * n];
        var column = new Wide[n];
        for (int c = 0; c < n; c++)
        {
            for (int i = 0; i < n; i++)
            {
                Wide s = order[i] == c ? 1 : 0;
                for (int j = 0; j < i; j++) s -= a[i * n + j] * column[j];
                column[i] = s;
            }
            for (int i = n - 1; i >= 0; i--)
            {
                Wide s = column[i];
                for (int j = i + 1; j < n; j++) s -= a[i * n + j] * column[j];
                column[i] = s / a[i * n + i];
            }
            for (int i = 0; i < n; i++) found[i * n + c] = column[i].Value;
        }
        if (!(scale * LargestColumnSum(found, n) < WorstCondition)) return MatrixKind.Doubtful;
        // The determinant is the product of the pivots. Each is taken as a number from 1 up to 2 and a power of two,
        // and so is the product so far, so that no part of it leaves the range of a double before the whole is known.
        Wide product = sign;
        int power = 0;
        for (int i = 0; i < n; i++)
        {
            Wide pivot = a[i * n + i];
            int e = Math.ILogB(pivot.Hi);
            product *= new Wide(Math.ScaleB(pivot.Hi, -e), Math.ScaleB(pivot.Lo, -e));
            int shift = Math.ILogB(product.Hi);
            product = new Wide(Math.ScaleB(product.Hi, -shift), Math.ScaleB(product.Lo, -shift));
            power += e + shift;
        }
        determinant = Math.ScaleB(product.Value, power);
        if (!double.IsFinite(determinant)) return MatrixKind.Doubtful;
        inverse = found;
        return MatrixKind.Sound;
    }

    /// <summary>Known y and x as LINEST, LOGEST, TREND and GROWTH take them.</summary>
    sealed class KnownData
    {
        public int N, K, YRows, YCols;
        /// <summary>y is one row: each row of x is a variable. Otherwise each column is.</summary>
        public bool ByRow;
        public double[] Y = [];
        /// <summary>One array for each variable, N long.</summary>
        public double[][] X = [];
    }

    /// <summary>A line fitted by least squares.</summary>
    sealed class LineFit
    {
        public int N, K, Df;
        public bool Constant;
        /// <summary>One variable that never varies, or is nothing but 0: it explains nothing, and its coefficient is 0.</summary>
        public bool Flat;
        /// <summary>The line goes through every point: what is left over is nothing, or what numbers of twice the figures leave of nothing.</summary>
        public bool Exact;
        /// <summary>The coefficients and their standard errors, in the order of the variables.</summary>
        public double[] M = [], SeM = [];
        public double B, SeB, SsResid, SsReg;
        /// <summary>The coefficients and the means the line was fitted about, in full, for working out values on the line.</summary>
        public Wide[] WideM = [], MeanX = [];
        public Wide MeanY;
        /// <summary>The roots of the squares of y, and of each variable about its mean.</summary>
        public double SizeY;
        public double[] Size = [];
        /// <summary>What a coefficient times the size of its variable may be off by. 0 when they were worked out in whole numbers.</summary>
        public double Off;
        /// <summary>The share that the last figures of Wide make of a sum of as many numbers as there are.</summary>
        public double Rounding;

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
                Wide from = (at == null ? 0 : at[j][point]) - MeanX[j], part = WideM[j] * from;
                if (Off != 0) off += Off / Size[j] * Math.Abs(from.Hi);
                sizes += Math.Abs(part.Hi);
                value += part;
            }
            doubtful = sizes != 0 && !(Math.Abs(value.Hi) > (off + sizes * Rounding) * AllFigures);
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
        // Numbers too small or too large for their squares to be carried in full: not calculated.
        bool workable = WithinScale(data.Y);
        foreach (double[] variable in data.X) workable &= WithinScale(variable);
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
    /// than observations, and when a variable, once the ones before it are taken out of it, is next to nothing: it is
    /// a combination of them or, beside a constant, does not vary. R leaves such a variable out and says so; Excel
    /// leaves one out too, but not always the same one. A single variable that does not vary has the coefficient 0.
    /// </summary>
    static LineFit? Fit(KnownData d, bool constant)
    {
        int n = d.N, k = d.K, found = k + (constant ? 1 : 0);
        if (k == 1 && Array.TrueForAll(d.X[0], x => x == (constant ? d.X[0][0] : 0)))
        {
            var flat = new LineFit { N = n, K = 1, Constant = constant, Flat = true, Exact = n == 1, M = [0], SeM = [0], WideM = new Wide[1], MeanX = new Wide[1] };
            AboutMean(d.Y, constant, out flat.MeanY);
            if (constant) flat.B = Exact.Mean(d.Y);
            return flat;
        }
        if (n < found) return null;
        var fit = new LineFit
        {
            N = n, K = k, Constant = constant, Df = n - found, M = new double[k], SeM = new double[k], WideM = new Wide[k], MeanX = new Wide[k], Size = new double[k],
            Rounding = Math.ScaleB((double)n * k, -104),
        };
        Wide[] y = AboutMean(d.Y, constant, out fit.MeanY);
        var a = new Wide[k][];
        var diagonal = new Wide[k];
        for (int j = 0; j < k; j++) a[j] = AboutMean(d.X[j], constant, out fit.MeanX[j]);
        double closest = 1;         // the least that the variables before it leave of one, as a share of it
        for (int j = 0; j < k; j++)
        {
            // The rows of this column above j already hold its part along the earlier variables; left is the size of
            // the rest, against the size of the variable as it was given.
            Wide left = Wide.Sqrt(SumOfSquares(a[j], j, n));
            double given = 0;
            foreach (double x in d.X[j]) given += x * x;
            if (!(left.Hi > LeftOfVariable * Math.Sqrt(given))) return null;
            fit.Size[j] = Math.Sqrt(SumOfSquares(a[j], 0, n).Hi);
            closest = Math.Min(closest, left.Hi / fit.Size[j]);
            Wide alpha = a[j][j].Hi > 0 ? -left : left;
            a[j][j] -= alpha;
            Wide vv = SumOfSquares(a[j], j, n);
            for (int c = j + 1; c < k; c++) Reflect(a[j], a[c], j, vv);
            Reflect(a[j], y, j, vv);
            diagonal[j] = alpha;
        }
        // What the reflections leave is a triangle: its diagonal is kept apart, and row i of column c stands in a[c][i].
        var m = fit.WideM;
        double size = 0, sizes = 0;
        foreach (double given in d.Y) size += given * given;
        fit.SizeY = Math.Sqrt(size);
        for (int j = k - 1; j >= 0; j--)
        {
            Wide s = y[j];
            for (int c = j + 1; c < k; c++) s -= a[c][j] * m[c];
            m[j] = s / diagonal[j];
            fit.M[j] = m[j].Value;
            sizes += Math.Abs(m[j].Hi) * fit.Size[j];
        }
        // The first k rows of y now hold what the line explains, the rest what it leaves.
        Wide explained = SumOfSquares(y, 0, k), rest = SumOfSquares(y, k, n);
        fit.SsReg = explained.Value;
        fit.SsResid = rest.Value;
        fit.Exact = fit.Df == 0 || !(fit.SsResid > 1e-56 * size);
        // What the last figures of this arithmetic may make of a coefficient: the more, the closer the variables lie together. Where that
        // shows, as where next to nothing is left of a coefficient or of the constant, they are worked out in whole numbers (second
        // review of 1.4.0, finding 10).
        double over = Math.Sqrt(rest.Hi);
        fit.Off = (Math.Sqrt((explained + rest).Hi) + sizes + over / closest) / closest * fit.Rounding;
        bool doubtful = false;
        for (int j = 0; j < k; j++) doubtful |= fit.Off != 0 && !(Math.Abs(m[j].Hi) * fit.Size[j] > fit.Off * AllFigures);
        if (constant)
        {
            fit.B = fit.At(null, 0, out bool constantDoubtful).Value;
            doubtful |= constantDoubtful;
        }
        if (doubtful)
        {
            if (fit.WholeLine(d) is { } whole)
            {
                for (int j = 0; j < k; j++) fit.M[j] = (m[j] = whole.Coefficient(j)).Value;
                if (constant) fit.B = whole.Constant;
                fit.SsReg = whole.Explained;
                fit.Off = 0;
            }
            else Value.Unsure++;
        }
        if (fit.Df > 0)
        {
            // The inverse of the triangle gives the standard errors: the variance of each coefficient is what is left
            // over for each degree of freedom, times the sum of the squares of its row.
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
            Wide variance = rest / fit.Df;
            for (int j = 0; j < k; j++)
            {
                Wide s = default;
                for (int c = j; c < k; c++) s += inverse[j, c] * inverse[j, c];
                fit.SeM[j] = Wide.Sqrt(variance * s).Value;
            }
            if (constant)
            {
                // The constant is the mean of y less each coefficient times its variable's mean.
                Wide s = (Wide)1 / n;
                for (int c = 0; c < k; c++)
                {
                    Wide t = default;
                    for (int i = 0; i <= c; i++) t += inverse[i, c] * fit.MeanX[i];
                    s += t * t;
                }
                fit.SeB = Wide.Sqrt(variance * s).Value;
            }
        }
        return fit;
    }

    /// <summary>A logical argument that may be left out, or left empty between commas, with its usual value.</summary>
    static bool Choice(EvalContext ctx, FuncNode call, int index, bool usual, out bool choice, out Value error)
    {
        choice = usual;
        error = Value.Empty;
        if (index >= call.Args.Length || call.Args[index] is MissingNode) return true;
        // Of a range the first cell (in an ordinary formula the cell in its own row or column).
        Value v = Listed(ctx, call.Args[index]);
        if (v.Kind == ValueKind.Range && !ctx.Blocked) v = FirstCell(ctx, v);
        if (ctx.Blocked) { error = Value.Empty; return false; }
        if (v.Kind == ValueKind.Array) v = Lone(ctx, v, SeveralForOne);
        if (v.IsError) { error = v; return false; }
        if (Truth(v, out choice)) return true;
        error = VALUE;
        return false;
    }

    /// <summary>LINEST and LOGEST: the coefficients, last variable first, then the constant; with statistics, four rows more.</summary>
    static Value LineEstimate(EvalContext ctx, FuncNode call, bool log)
    {
        if (!Choice(ctx, call, 2, true, out bool constant, out var error) || !Choice(ctx, call, 3, false, out bool statistics, out error)) return error;
        var data = Known(ctx, call, log, out var early);
        if (data == null) return early;
        var fit = Fit(data, constant);
        if (fit == null) return NotCalculatedHere;
        int k = fit.K, width = k + 1;
        double total = fit.SsReg + fit.SsResid;
        // With statistics: a line through every point leaves nothing over; the errors are 0, the share explained is 1
        // and F is #NUM!. Excel gives that, or what its own rounding leaves (F of 1E+31): for viewing only. What the
        // rounding of the data leaves, less than 1 part in 10^12 of the spread of y, is not calculated, nor what Excel
        // makes of a variable that does not vary.
        if (statistics)
        {
            if (fit.Flat && fit.N > 1 || !fit.Exact && !(fit.SsResid > 1e-24 * total)) return NotCalculatedHere;
            if (fit.Exact)
            {
                Value.Unsure++;
                fit.SsResid = fit.SeB = 0;
                Array.Clear(fit.SeM);
            }
        }
        var result = new ArrayValue(statistics ? 5 : 1, width);
        for (int j = 0; j < k; j++) result.Set(j, Real(log ? Math.Exp(fit.M[k - 1 - j]) : fit.M[k - 1 - j]));
        result.Set(k, Real(log ? Math.Exp(fit.B) : fit.B));
        if (statistics)
        {
            for (int i = width; i < 5 * width; i++) result.Set(i, NA);
            for (int j = 0; j < k; j++) result.Set(width + j, Real(fit.SeM[k - 1 - j]));
            if (constant) result.Set(width + k, Real(fit.SeB));
            result.Set(2 * width, fit.Exact ? Value.Num(1) : Real(fit.SsReg / total));
            result.Set(2 * width + 1, fit.Exact ? Value.Num(0) : Real(Math.Sqrt(fit.SsResid / fit.Df)));
            result.Set(3 * width, fit.Exact ? NUM : Real(fit.SsReg / k / (fit.SsResid / fit.Df)));
            result.Set(3 * width + 1, Value.Num(fit.Df));
            result.Set(4 * width, Real(fit.SsReg));
            result.Set(4 * width + 1, Real(fit.SsResid));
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
            if (!EveryCellANumber(given, out var problem)) return problem;
            at = new double[k][];
            for (int j = 0; j < k; j++)
            {
                at[j] = new double[points];
                for (int i = 0; i < points; i++) at[j][i] = k == 1 ? given.Numbers[i] : data.ByRow ? given.Numbers[j * given.Cols + i] : given.Numbers[i * given.Cols + j];
            }
        }
        var fit = Fit(data, constant);
        if (fit == null) return NotCalculatedHere;
        var result = new ArrayValue(rows, cols);
        for (int i = 0; i < points; i++)
        {
            // Where little is left of what it is added from, it is worked out in whole numbers, as LINEST's constant is.
            double there = fit.At(at, i, out bool doubtful).Value;
            if (doubtful)
            {
                if (fit.WholeLine(data) is { } whole) there = whole.At(Array.ConvertAll(at, variable => variable[i]));
                else Value.Unsure++;
            }
            result.Set(i, Real(log ? Math.Exp(there) : there));
        }
        result.DetectNumbers();
        return Value.Arr(result);
    }

    /// <summary>
    /// The product of two matrices: each element is the exact total of its products, rounded once (Added). The products of a row are
    /// added side by side in the order of the columns, as Excel adds them, with what that rounds away kept beside; an element that these
    /// do not settle is worked out in full. Matrices of whole numbers whose sums a double holds need none of that.
    ///
    /// Where plain addition gives 0 by chance and nothing shows that the products cancel out, a single number is 0 for viewing only, as
    /// SUMPRODUCT's is. In a larger product (a matrix times its inverse has dozens) the element is its exact total like the others.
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
        for (int i = 0; i < rows; i++)
        {
            var sums = result.Numbers.AsSpan(i * cols, cols);
            Array.Clear(low);
            Array.Fill(off, vanishing ? double.NaN : 0);
            for (int t = 0; t < inner; t++)
            {
                EvalContext.Steps(ref taken, cols);
                double x = a[i * inner + t];
                if (x == 0) continue;
                var by = b.AsSpan(t * cols, cols);
                if (plain) for (int j = 0; j < sums.Length; j++) sums[j] += x * by[j];
                else AddProducts(sums, low, off, x, by);
            }
            for (int j = 0; j < low.Length; j++)
            {
                double excel = sums[j];
                if (ctx.SumsAs == 0 && Added.Quick(excel, low[j], off[j], 0, inner, excel, out double total)) sums[j] = total;
                else
                {
                    EvalContext.Steps(ref taken, inner * 16);
                    Added answer = InFull(a, b, i, j, inner, cols, excel, ctx.SumsAs != 0);
                    if (answer.Unsure && rows * (long)cols > 1) answer = new(answer.Exact);
                    // One sum beyond the largest number, and the whole answer is #NUM!.
                    Value element = Give(ctx, answer, excel, excel);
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
            switch (TakeApart(matrix, size, out _, out double[] inverse))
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
            return TakeApart(matrix, size, out double determinant, out _) switch
            {
                MatrixKind.Singular => Value.Num(0),
                MatrixKind.Doubtful => NotCalculatedHere,
                _ => Value.Num(determinant),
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
