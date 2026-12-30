#nullable enable
using System;
using System.Numerics;

namespace StatsDirect.Formulas;

internal static partial class FunctionTable
{
    // An explicit list of powers of the same column is a polynomial in the original
    // observations. A supplied matrix, even one that looks just like it, is data in its own right.
    static bool InlinePowers(EvalContext ctx, Node x, int k)
    {
        if (x is BinaryNode { Op: '^', Left: AreaRefNode column, Right: ConstNode powers } &&
            powers.Value.Kind == ValueKind.Array && column.TryArea(ctx, out var cells) && cells.Cols == 1)
        {
            var a = powers.Value.AsArray;
            if (a.Rows != 1 || a.Cols != k) return false;
            for (int j = 0; j < k; j++)
                if (a.Kinds[j] != (byte)ValueKind.Number || a.Numbers[j] != j + 1) return false;
            return true;
        }
        if (x is not FuncNode stack || stack.Def.Name != "HSTACK" || stack.Args.Length != k) return false;
        AreaRefNode? first = null;
        for (int j = 0; j < k; j++)
        {
            Node part = stack.Args[j];
            if (part is BinaryNode { Op: '^', Left: AreaRefNode basis, Right: ConstNode exponent } &&
                exponent.Value.IsNumber && exponent.Value.Number == j + 1) part = basis;
            else if (j != 0) return false;
            if (part is not AreaRefNode area || first != null && !first.Ref.Equals(area.Ref)) return false;
            first = area;
        }
        return first != null && first.TryArea(ctx, out var areaOfX) && areaOfX.Cols == 1;
    }

    static bool SuccessivePowers(KnownData d, double[][] xcols)
    {
        int n = xcols[0].Length, k = d.K;
        for (int i = 0; i < n; i++)
        {
            double x = Math.ScaleB(xcols[0][i], d.UnitX[0]), y = x;
            for (int j = 1; j < k; j++)
            {
                y *= x;
                double given = Math.ScaleB(xcols[j][i], d.UnitX[j]);
                if (x == 0 ? given != 0 : !double.IsNormal(y) || Math.Abs(given - y) > Math.Abs(y) * (j + 1) * 2e-15)
                    return false;
            }
        }
        return true;
    }

    // Only after the general rank check refused the model. A full-rank polynomial can lose a
    // term in ordinary arithmetic (NIST StRD Filip). Keep the result for viewing only, even when
    // a saved value agrees. Neither the rank rule nor the path into analysis is relaxed.
    static Value PolynomialView(EvalContext ctx, KnownData d, FuncNode call, bool constant, bool statistics,
        double[][]? at = null, int rows = 0, int cols = 0)
    {
        int n = d.N, k = d.K, p = k + 1, df = n - p;
        if (!constant || d.ByRow || k < 2 || p > 12 || df <= 0 ||
            (long)n * p * p > 250_000 || (long)rows * cols * p > 250_000) return NotCalculatedHere;
        bool powers = InlinePowers(ctx, call.Args[1], k);
        // For stored columns, require successive powers to within rounding of their
        // construction. This test never changes any of the values used in the solve.
        if (!SuccessivePowers(d, d.X)) return NotCalculatedHere;
        // Each column is a column of integers times a power of two. When the formula itself
        // raises x, keep x^j in full until the last rounding. Do not replace typed predictors.
        var z = new BigInteger[p][];
        var units = new int[p];
        int uy = Exact.Unit(d.Y);
        if (Exact.Figures(d.Y, uy) > 256) return NotCalculatedHere;
        for (int j = 0; j < k; j++)
        {
            bool extend = powers && j > 0;
            int u = Exact.Unit(d.X[j]);
            if (Exact.Figures(d.X[j], u) > 128) return NotCalculatedHere;
            units[j] = extend ? units[0] * (j + 1) : d.UnitX[j] + u;
            z[j] = new BigInteger[n];
            for (int i = 0; i < n; i++)
                z[j][i] = extend ? z[j - 1][i] * z[0][i] : Exact.Whole(d.X[j][i], u);
        }
        z[k] = new BigInteger[n];
        Array.Fill(z[k], BigInteger.One);
        // Fraction-free elimination on [X'X | X'y | I] gives det, the numerators of
        // the coefficients and the adjugate. No floating-point normal equations.
        var a = new BigInteger[p, 2 * p + 1];
        var cross = new BigInteger[p];
        var norm = new BigInteger[p];
        BigInteger yy = 0;
        for (int i = 0; i < n; i++)
        {
            BigInteger y = Exact.Whole(d.Y[i], uy);
            yy += y * y;
            for (int j = 0; j < p; j++)
            {
                for (int l = j; l < p; l++) a[j, l] += z[j][i] * z[l][i];
                cross[j] += z[j][i] * y;
            }
        }
        uy += d.UnitY;
        for (int j = 0; j < p; j++)
        {
            norm[j] = a[j, j];
            for (int l = 0; l < j; l++) a[j, l] = a[l, j];
            a[j, p] = cross[j];
            a[j, p + 1 + j] = 1;
        }
        BigInteger det = 1;
        for (int j = 0; j < p; j++)
        {
            BigInteger pivot = a[j, j];
            if (pivot.Sign <= 0) return NotCalculatedHere;
            for (int l = 0; l < p; l++)
            {
                if (l == j) continue;
                BigInteger by = a[l, j];
                for (int c = 0; c <= 2 * p; c++)
                    a[l, c] = (pivot * a[l, c] - by * a[j, c]) / det;
            }
            det = pivot;
        }
        BigInteger residual = det * yy;
        for (int j = 0; j < p; j++)
        {
            // Even a preview must have separation from each other column taken together.
            // Reject if the column norm is over 2^34 times its orthogonal remainder.
            if (norm[j] * a[j, p + 1 + j] > (det << 68)) return NotCalculatedHere;
            residual -= cross[j] * a[j, p];
        }
        BigInteger total = (n * yy - cross[k] * cross[k]) * det, explained = total - n * residual;
        if (residual.Sign < 0 || explained.Sign <= 0 || residual * n * BigInteger.Pow(10, 24) <= total)
            return NotCalculatedHere;
        ctx.TaintedByInput = true;
        Value.Unsure++;
        if (at != null)
        {
            var result = new ArrayValue(rows, cols);
            bool training = ReferenceEquals(at, d.X);
            bool expand = !training && InlinePowers(ctx, call.Args[2], k);
            if (expand && !SuccessivePowers(d, at)) return NotCalculatedHere;
            // At a new point align the integer predictors with the units used in the fit.
            // A smaller point can need finer units than the observations did.
            var shift = new int[k];
            var u = new int[k];
            int finer = 0;
            if (!training)
                for (int j = 0; j < k; j++)
                {
                    u[j] = Exact.Unit(at[j]);
                    if (Exact.Figures(at[j], u[j]) > 128) return NotCalculatedHere;
                    int power = expand ? (u[0] + d.UnitX[0]) * (j + 1) : u[j] + d.UnitX[j];
                    shift[j] = power - units[j];
                    finer = Math.Max(finer, -shift[j]);
                }
            for (int i = 0; i < rows * cols; i++)
            {
                BigInteger sum = a[k, p] << finer;
                BigInteger x = expand ? Exact.Whole(at[0][i], u[0]) : BigInteger.Zero;
                BigInteger power = 1;
                for (int j = 0; j < k; j++)
                {
                    if (expand) power *= x;
                    BigInteger term = training ? z[j][i] : expand ? power : Exact.Whole(at[j][i], u[j]);
                    sum += (a[j, p] * term) << (shift[j] + finer);
                }
                double value = Exact.Ratio(sum, det, uy - finer);
                if (!sum.IsZero && !double.IsNormal(value)) return NotCalculatedHere;
                result.Set(i, Real(value));
            }
            result.DetectNumbers();
            return Value.Arr(result);
        }
        var table = new ArrayValue(statistics ? 5 : 1, p);
        for (int j = p; j < table.Count; j++) table.Set(j, NA);
        for (int j = 0; j < p; j++)
        {
            int column = j == k ? k : k - j - 1;
            double beta = Exact.Ratio(a[j, p], det, uy - units[j]);
            if (!a[j, p].IsZero && !double.IsNormal(beta)) return NotCalculatedHere;
            table.Set(column, Real(beta));
            if (!statistics) continue;
            double se = Exact.Root(residual * a[j, p + 1 + j], det * det * df, uy - units[j]);
            if (!double.IsNormal(se)) return NotCalculatedHere;
            table.Set(p + column, Real(se));
        }
        if (statistics)
        {
            double[] summary = [Exact.Ratio(explained, total, 0), Exact.Root(residual, det * df, uy),
                Exact.Ratio(explained * df, n * k * residual, 0), df,
                Exact.Ratio(explained, det * n, 2 * uy), Exact.Ratio(residual, det, 2 * uy)];
            for (int i = 0; i < summary.Length; i++)
            {
                if (!double.IsNormal(summary[i])) return NotCalculatedHere;
                table.Set((2 + i / 2) * p + i % 2, Real(summary[i]));
            }
        }
        table.DetectNumbers();
        return Value.Arr(table);
    }
}
