#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace StatsDirect.Formulas;

/// <summary>What a square matrix turned out to be.</summary>
internal enum MatrixKind { Sound, Singular, Doubtful }

/// <summary>
/// The inverse and the determinant of a square matrix (MINVERSE, MDETERM).
///
/// The rows and columns are brought to one size by powers of two, which rounds nothing, so that it does not matter in what units each of
/// them was measured. Then the matrix is taken apart in numbers of twice the usual figures (Wide), with the largest number that is left
/// anywhere as the pivot of each step. (With the largest of its column, as is usual, the numbers can double at every step: a matrix of
/// 1 and -1 with 108 rows then loses every figure. Third review of 1.4.0, finding 3.)
///
/// Two questions are then asked, each by itself.
/// Is the arithmetic right? The matrix times the inverse found is taken from the unit matrix without any rounding. What is left corrects
/// the inverse once more, and says how far each element may still be off: if AX = I - R, then the inverse of A is X(I + R) but for what
/// |X||R||R| and the products after it come to. An element that comes to nothing is 0 where that can be proved (AreNothing). For the
/// determinant the bound is the usual one for the errors of the elimination (Higham 2002, theorem 9.3).
/// Do the cells tell the answer? Where the twelfth figure of a cell would change the first of the answer, they do not.
/// If either answer is no, the matrix is Doubtful, and nothing is given.
/// </summary>
internal static class Inverse
{
    /// <summary>
    /// The condition number from which a matrix counts as all but singular: a change in the twelfth figure of one cell would then change
    /// the first figure of the answer.
    /// </summary>
    const double WorstCondition = 1e12;

    /// <summary>The most rows a matrix may have here: taking apart a larger one in twice the figures takes seconds.</summary>
    public const int LargestMatrix = 256;

    /// <summary>What one step of Wide may be off by, as a share of its answer, with some to spare; and what it may lose of numbers near nothing.</summary>
    const double Step = 1.0 / (1L << 50) / (1L << 52), Least = 1e-321;

    /// <summary>What an element may be off by, as a share of it: an eighth of the last figure of a double.</summary>
    const double Settled = 1.0 / (1L << 56);

    /// <summary>
    /// Singular: a row or a column holds nothing but zeros. The determinant is 0 then and there is no inverse, whatever the arithmetic. Of
    /// a matrix that is singular in another way Excel's answer depends on the order of its own arithmetic: its description of MDETERM says
    /// that the determinant may differ from zero by 1E-16, and for 1, 2, 3; 4, 5, 6; 7, 8, 9 the usual elimination gives 6.66E-16.
    /// </summary>
    public static MatrixKind Of(double[] matrix, int n, out double[] inverse)
    {
        inverse = [];
        var kind = TakenApart(matrix, n, out var m);
        if (kind != MatrixKind.Sound) return kind;
        if (Sensitive(m)) return MatrixKind.Doubtful;
        // What is left of the unit matrix, without rounding, a column at a time as the inverse is kept.
        var left = new Wide[n * n];
        var total = new ExactTotal();
        int taken = 0;
        for (int c = 0; c < n; c++)
        {
            var column = m.X.AsSpan(c * n, n);
            for (int i = 0; i < n; i++)
            {
                EvalContext.Steps(ref taken, n);
                total.Clear();
                if (i == c) total.Add(1, 1);
                var row = m.A.AsSpan(i * n, n);
                for (int k = 0; k < row.Length; k++)
                {
                    if (row[k] == 0) continue;
                    total.Add(-row[k], column[k].Hi);
                    total.Add(-row[k], column[k].Lo);
                }
                left[c * n + i] = total.InFull();
            }
        }
        double[] sizes = Array.ConvertAll(m.X, x => Math.Abs(x.Hi)), rests = Array.ConvertAll(left, r => Math.Abs(r.Hi));
        double[] rows = new double[n], columns = new double[n], least = new double[n];
        Array.Fill(least, double.PositiveInfinity);
        double worst = 0;
        for (int c = 0; c < n; c++)
        {
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                double size = sizes[c * n + i];
                rows[i] += size;
                columns[c] += size;
                if (size != 0) least[i] = Math.Min(least[i], size);
                sum += rests[c * n + i];
            }
            worst = Math.Max(worst, sum);
        }
        if (!(worst < 0.5)) return MatrixKind.Doubtful;
        // By how much each element may be off before that corrects it, |X||R| + |X||R||R| and so on, and what the correction may leave of
        // it, which is the same without the first. These are taken element by element, as many as it needs until what follows is nothing
        // beside the least of a row: in the inverse of a matrix of distances some of 1E-200 stand beside one of 1.
        double[] before = Products(sizes, rests, n), term = before, after = new double[n * n], further = new double[n];
        for (int round = 0; round < 12; round++)
        {
            term = Products(term, rests, n);
            Array.Clear(further);
            for (int i = 0; i < term.Length; i++)
            {
                after[i] += term[i];
                further[i % n] = Math.Max(further[i % n], term[i]);
            }
            bool enough = true;
            for (int i = 0; i < n; i++) enough &= (further[i] *= 2 * worst) <= least[i] * Settled / 16;
            if (enough) break;
        }
        var found = new double[n * n];
        List<(int Row, int Column, double Size)> nothing = [];
        var more = new Wide[n];
        for (int c = 0; c < n; c++)
        {
            Array.Clear(more);
            for (int k = 0; k < n; k++)
            {
                EvalContext.Steps(ref taken, n);
                Wide by = left[c * n + k];
                if (by.Hi == 0) continue;
                var column = m.X.AsSpan(k * n, n);
                for (int i = 0; i < column.Length; i++) more[i] += column[i] * by;
            }
            for (int i = 0; i < n; i++)
            {
                Wide element = m.X[c * n + i] + more[i];
                double size = Math.Abs(element.Hi), off = (n + 4) * Step * before[c * n + i] + 1.01 * after[c * n + i] + further[i] + n * Least * (1 + rows[i]);
                if (m.Lost) off += rows[i] * columns[c] * Least;
                if (!(off <= size * Settled))
                {
                    if (!(size <= 2 * off)) return MatrixKind.Doubtful;
                    nothing.Add((i, c, size + off));
                    continue;
                }
                double x = Value.Scaled(element.Value, -(m.Column[i] + m.Row[c]));
                if (!double.IsFinite(x)) return MatrixKind.Doubtful;
                found[i * n + c] = Value.Result(x).Number;
            }
        }
        if (nothing.Count > 0 && !AreNothing(m, nothing)) return MatrixKind.Doubtful;
        inverse = found;
        return MatrixKind.Sound;
    }

    /// <summary>The product of two matrices of sizes, each kept column after column.</summary>
    static double[] Products(double[] a, double[] b, int n)
    {
        var product = new double[n * n];
        int taken = 0;
        for (int c = 0; c < n; c++)
        {
            var column = product.AsSpan(c * n, n);
            for (int k = 0; k < n; k++)
            {
                EvalContext.Steps(ref taken, n);
                double by = b[c * n + k];
                if (by == 0) continue;
                var of = a.AsSpan(k * n, n);
                for (int i = 0; i < column.Length; i++) column[i] += of[i] * by;
            }
        }
        return product;
    }

    public static MatrixKind Determinant(double[] matrix, int n, out double determinant)
    {
        determinant = 0;
        var kind = TakenApart(matrix, n, out var m);
        if (kind != MatrixKind.Sound) return kind;
        // How a small change of the cells, and what the elimination rounded away, change it: both by the inverse.
        double cells = 0, steps = 0;
        var sizes = new double[n];
        for (int i = 0; i < n; i++)
        {
            Array.Clear(sizes);
            for (int k = 0; k <= i; k++)
            {
                double by = k == i ? 1 : Math.Abs(m.Parts[i * n + k].Hi);
                if (by != 0) for (int j = k; j < n; j++) sizes[j] += by * Math.Abs(m.Parts[k * n + j].Hi);
            }
            for (int j = 0; j < n; j++)
            {
                double of = Math.Abs(m.X[m.RowOf[i] * n + m.ColumnOf[j]].Hi);
                steps += of * sizes[j];
                cells += of * Math.Abs(m.A[m.RowOf[i] * n + m.ColumnOf[j]]);
                if (m.Lost) steps += of * Least / Step;
            }
        }
        if (!(cells < WorstCondition) || !(steps * (n + 2) * Step < 1e-14)) return MatrixKind.Doubtful;
        // The determinant is the product of the pivots. Each is taken as a number from 1 up to 2 and a power of two, and so is the product
        // so far, so that no part of it leaves the range of a double before the whole is known.
        Wide product = m.Sign;
        int power = 0;
        for (int i = 0; i < n; i++)
        {
            Wide pivot = m.Parts[i * n + i];
            int e = Math.ILogB(pivot.Hi);
            product *= pivot.Times(-e);
            int shift = Math.ILogB(product.Hi);
            product = product.Times(-shift);
            power += e + shift + m.Row[i] + m.Column[i];
        }
        determinant = Value.Scaled(product.Value, power);
        return double.IsFinite(determinant) ? MatrixKind.Sound : MatrixKind.Doubtful;
    }

    /// <summary>A matrix, its rows and columns brought to one size, and what taking it apart gave.</summary>
    sealed class Taken
    {
        /// <summary>The matrix, row after row: each number is the one of the cell over 2^(Row + Column).</summary>
        public double[] A = [];
        /// <summary>The numbers as the cells have them. Which of them are 0 is to be asked here: one that is none may have become 0 in A (Lost).</summary>
        public double[] Cells = [];
        public int[] Row = [], Column = [];
        /// <summary>Some number is so small beside the others of its row and its column that figures of it are lost.</summary>
        public bool Lost;
        /// <summary>The multipliers below the diagonal and what is left on it and above, the rows and columns in the order of the pivots.</summary>
        public Wide[] Parts = [];
        public int[] RowOf = [], ColumnOf = [];
        public int Sign = 1;
        /// <summary>The inverse of A as the elimination gives it, column after column.</summary>
        public Wide[] X = [];
    }

    static MatrixKind TakenApart(double[] matrix, int n, out Taken taken)
    {
        var t = taken = new Taken { Cells = matrix, A = new double[n * n], Row = new int[n], Column = new int[n], RowOf = new int[n], ColumnOf = new int[n] };
        const int nothing = int.MinValue;
        Array.Fill(t.Row, nothing);
        Array.Fill(t.Column, nothing);
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++) if (matrix[i * n + j] != 0) t.Row[i] = Math.Max(t.Row[i], Math.ILogB(matrix[i * n + j]));
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++) if (matrix[i * n + j] != 0) t.Column[j] = Math.Max(t.Column[j], Math.ILogB(matrix[i * n + j]) - t.Row[i]);
        if (Array.IndexOf(t.Row, nothing) >= 0 || Array.IndexOf(t.Column, nothing) >= 0) return MatrixKind.Singular;
        if (n > LargestMatrix) return MatrixKind.Doubtful;
        var a = t.Parts = new Wide[n * n];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                double x = matrix[i * n + j];
                if (x == 0) continue;
                int power = t.Row[i] + t.Column[j];
                double y = Math.ScaleB(x, -power);
                t.Lost |= Math.ScaleB(y, power) != x;
                a[i * n + j] = t.A[i * n + j] = y;
            }
        for (int i = 0; i < n; i++) t.RowOf[i] = t.ColumnOf[i] = i;
        int steps = 0;
        for (int k = 0; k < n; k++)
        {
            int row = k, column = k;
            double largest = 0;
            for (int i = k; i < n; i++)
                for (int j = k; j < n; j++)
                {
                    double size = Math.Abs(a[i * n + j].Hi);
                    if (size > largest) { largest = size; row = i; column = j; }
                }
            if (!(largest > 0)) return MatrixKind.Doubtful;         // nothing left to divide by
            if (row != k)
            {
                for (int j = 0; j < n; j++) (a[k * n + j], a[row * n + j]) = (a[row * n + j], a[k * n + j]);
                (t.RowOf[k], t.RowOf[row]) = (t.RowOf[row], t.RowOf[k]);
                t.Sign = -t.Sign;
            }
            if (column != k)
            {
                for (int i = 0; i < n; i++) (a[i * n + k], a[i * n + column]) = (a[i * n + column], a[i * n + k]);
                (t.ColumnOf[k], t.ColumnOf[column]) = (t.ColumnOf[column], t.ColumnOf[k]);
                t.Sign = -t.Sign;
            }
            Wide pivot = a[k * n + k];
            var above = a.AsSpan(k * n, n);
            for (int i = k + 1; i < n; i++)
            {
                EvalContext.Steps(ref steps, n - k);
                var below = a.AsSpan(i * n, n);
                if (below[k].Hi == 0) continue;
                Wide factor = below[k] / pivot;
                below[k] = factor;
                for (int j = k + 1; j < below.Length; j++) if (above[j].Hi != 0) below[j] -= factor * above[j];
            }
        }
        // The inverse, a column at a time: the column of the unit matrix, its rows in the order of the pivots, down through the
        // multipliers and back up through what is left.
        t.X = new Wide[n * n];
        var y0 = new Wide[n];
        for (int r = 0; r < n; r++)
        {
            Array.Clear(y0, 0, r);
            for (int i = r; i < n; i++)
            {
                EvalContext.Steps(ref steps, i - r + 1);
                var row = a.AsSpan(i * n, n);
                Wide s = i == r ? 1 : 0;
                for (int j = r; j < i; j++) s -= row[j] * y0[j];
                y0[i] = s;
            }
            for (int i = n - 1; i >= 0; i--)
            {
                EvalContext.Steps(ref steps, n - i);
                var row = a.AsSpan(i * n, n);
                Wide s = y0[i];
                for (int j = i + 1; j < row.Length; j++) s -= row[j] * y0[j];
                y0[i] = s / row[i];
            }
            for (int i = 0; i < n; i++) t.X[t.RowOf[r] * n + t.ColumnOf[i]] = y0[i];
        }
        return MatrixKind.Sound;
    }

    /// <summary>
    /// Whether the last figures of the cells decide the inverse: its condition number, which is taken in that scaling of the rows and
    /// columns in which it is least (Bauer 1963: the largest eigenvalue of |X||A|, approached here from above).
    /// </summary>
    static bool Sensitive(Taken m)
    {
        int n = m.Row.Length;
        double[] v = new double[n], u = new double[n], w = new double[n];
        Array.Fill(v, 1);
        for (int round = 0; round < 2 * n + 10; round++)
        {
            Array.Clear(u);
            Array.Clear(w);
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++) u[i] += Math.Abs(m.A[i * n + j]) * v[j];
            for (int c = 0; c < n; c++)
                for (int i = 0; i < n; i++) w[i] += Math.Abs(m.X[c * n + i].Hi) * u[c];
            double worst = 0, largest = 0;
            for (int i = 0; i < n; i++)
            {
                if (!double.IsFinite(w[i])) return true;
                worst = Math.Max(worst, w[i] / v[i]);
                largest = Math.Max(largest, w[i]);
            }
            if (worst < WorstCondition) return false;
            for (int i = 0; i < n; i++) v[i] = Math.Max(w[i] / largest, 1e-200);
        }
        return true;
    }

    /// <summary>
    /// Whether elements of the inverse of A that come to next to nothing are 0; <paramref name="elements"/> says how large each may be. A 0
    /// modulo one prime does not prove it (fourth review of 1.4.0, finding 6: an element of 2^61 - 1 units is 0 modulo that number). These do:
    /// 1. The zeros of the cells alone leave nothing there, as in a triangle. With the columns in an order in which no row holds 0 on the diagonal,
    ///    the inverse is a sum of powers of the matrix, and a power holds a number only where a way leads from cell to cell.
    /// 2. An element is a determinant of the other rows and columns over that of A. In units of the last figure of each row it is a whole
    ///    number. One that is less than 1 is 0, and so is one that is less than the product of some primes and a multiple of each.
    /// </summary>
    static bool AreNothing(Taken m, List<(int Row, int Column, double Size)> elements)
    {
        int n = m.Row.Length, words = (n + 63) / 64, steps = 0;
        if (Matched(m.Cells, n) is { } rowOf)
        {
            var ways = new ulong[n * words];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++) if (m.Cells[i * n + j] != 0) ways[i * words + rowOf[j] / 64] |= 1UL << rowOf[j];
            for (int k = 0; k < n; k++)
            {
                EvalContext.Steps(ref steps, n * words);
                for (int i = 0; i < n; i++)
                    if (i != k && (ways[i * words + k / 64] >> k & 1) != 0) for (int w = 0; w < words; w++) ways[i * words + w] |= ways[k * words + w];
            }
            elements.RemoveAll(x => x.Column != rowOf[x.Row] && (ways[rowOf[x.Row] * words + x.Column / 64] >> x.Column & 1) == 0);
        }
        if (elements.Count == 0) return true;
        // In a matrix that has lost figures the units say nothing of the cells.
        if (m.Lost) return false;
        var units = new int[n];
        double all = 2;                     // a little more than the logarithm to base 2 of the determinant in these units
        for (int i = 0; i < n; i++)
        {
            units[i] = Exact.Unit(m.A.AsSpan(i * n, n));
            all += Math.Log2(Math.Abs(m.Parts[i * n + i].Hi)) - units[i];
        }
        double most = double.NegativeInfinity;
        foreach (var x in elements) most = Math.Max(most, all + units[x.Column] + Math.Log2(x.Size));
        if (most < 0) return true;
        const double bits = 61.9;
        double primes = Math.Floor(most / bits) + 1;
        if (!(primes * n * n * n <= MostResidues)) return false;
        var number = (UInt64)1 << 62;
        for (int found = 0; found < primes; )
        {
            do number--; while (!Residues.IsPrime(number));
            var inverse = InverseIn(new Residues(number), m.A, n);
            if (inverse == null) continue;  // the prime divides the determinant
            foreach (var x in elements) if (inverse[x.Row * n + x.Column] != 0) return false;
            found++;
        }
        return true;
    }

    /// <summary>More steps than these, about a second, are not taken for a proof that some elements are 0.</summary>
    const double MostResidues = 3e8;

    /// <summary>For each column a row of its own that holds a number there, or null where that cannot be had (Berge's ways to one more).</summary>
    static int[]? Matched(double[] a, int n)
    {
        int[] rowOf = new int[n], columnOf = new int[n], reached = new int[n], queue = new int[n];
        Array.Fill(rowOf, -1);
        Array.Fill(columnOf, -1);
        for (int start = 0; start < n; start++)
        {
            Array.Fill(reached, -1);
            int end = -1, tail = 1;
            queue[0] = start;
            for (int head = 0; head < tail && end < 0; head++)
                for (int row = queue[head], j = 0; j < n; j++)
                {
                    if (a[row * n + j] == 0 || reached[j] >= 0) continue;
                    reached[j] = row;
                    if (rowOf[j] < 0) { end = j; break; }
                    queue[tail++] = rowOf[j];
                }
            if (end < 0) return null;
            for (int j = end; j >= 0; )
            {
                int row = reached[j], next = columnOf[row];
                (columnOf[row], rowOf[j]) = (j, row);
                j = next;
            }
        }
        return rowOf;
    }

    /// <summary>
    /// The whole numbers modulo a prime below 2^62, each kept times 2^64 (Montgomery 1985). Every double has a place among them, as every
    /// power of two has.
    /// </summary>
    readonly struct Residues
    {
        readonly ulong prime, inverse, square;

        public Residues(ulong number)
        {
            prime = inverse = number;                                       // one over it modulo 2^64: right to 3 bits
            for (int i = 0; i < 5; i++) inverse *= 2 - number * inverse;    // and to twice as many
            square = (ulong)((UInt128.MaxValue % number + 1) % number);
        }

        public ulong Of(ulong x) => Times(x % prime, square);
        public ulong Minus(ulong x) => x == 0 ? 0 : prime - x;
        public ulong Plus(ulong a, ulong b) { ulong sum = a + b; return sum >= prime ? sum - prime : sum; }

        public ulong Times(ulong a, ulong b)
        {
            ulong high = Math.BigMul(a, b, out ulong low), less = Math.BigMul(low * inverse, prime, out _);
            return high >= less ? high - less : high - less + prime;
        }

        ulong Power(ulong x, ulong n)
        {
            ulong power = Of(1);
            for (; n != 0; n >>= 1, x = Times(x, x)) if ((n & 1) != 0) power = Times(power, x);
            return power;
        }

        /// <summary>One over x, which is x to the power of the prime less 2.</summary>
        public ulong Over(ulong x) => Power(x, prime - 2);

        /// <summary>Whether a number below 2^64 is prime: no more than the first twelve primes need be asked (Sorenson and Webster 2015).</summary>
        public static bool IsPrime(ulong number)
        {
            if (number % 2 == 0) return false;
            var r = new Residues(number);
            ulong one = r.Of(1), last = r.Minus(one);
            int twos = BitOperations.TrailingZeroCount(number - 1);
            foreach (ulong a in (ReadOnlySpan<ulong>)[2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37])
            {
                ulong x = r.Power(r.Of(a), number - 1 >> twos);
                if (x == one) continue;
                for (int i = 1; i < twos && x != last; i++) x = r.Times(x, x);
                if (x != last) return false;
            }
            return true;
        }
    }

    /// <summary>The inverse of a matrix of numbers up to 2 in size, modulo a prime; null where it has none there.</summary>
    static ulong[]? InverseIn(Residues r, double[] matrix, int n)
    {
        // The powers of a half.
        var halves = new ulong[1100];
        halves[0] = r.Of(1);
        ulong half = r.Over(r.Of(2));
        for (int i = 1; i < halves.Length; i++) halves[i] = r.Times(halves[i - 1], half);
        var m = new ulong[n * n];
        for (int i = 0; i < m.Length; i++)
        {
            if (matrix[i] == 0) continue;
            ulong bits = BitConverter.DoubleToUInt64Bits(matrix[i]), whole = bits & (1UL << 52) - 1;
            int power = (int)(bits >> 52) & 0x7FF;
            if (power == 0) power = 1; else whole |= 1UL << 52;
            whole = r.Times(r.Of(whole), halves[1075 - power]);
            m[i] = matrix[i] < 0 ? r.Minus(whole) : whole;
        }
        var from = new int[n];
        int steps = 0;
        for (int k = 0; k < n; k++)
        {
            int row = k;
            while (row < n && m[row * n + k] == 0) row++;
            if (row == n) return null;
            from[k] = row;
            if (row != k) for (int j = 0; j < n; j++) (m[k * n + j], m[row * n + j]) = (m[row * n + j], m[k * n + j]);
            ulong one = r.Over(m[k * n + k]);
            m[k * n + k] = halves[0];
            var pivot = m.AsSpan(k * n, n);
            for (int j = 0; j < n; j++) pivot[j] = r.Times(pivot[j], one);
            for (int i = 0; i < n; i++)
            {
                EvalContext.Steps(ref steps, n);
                ulong by = m[i * n + k];
                if (i == k || by == 0) continue;
                by = r.Minus(by);
                m[i * n + k] = 0;
                var other = m.AsSpan(i * n, n);
                for (int j = 0; j < other.Length; j++) if (pivot[j] != 0) other[j] = r.Plus(other[j], r.Times(pivot[j], by));
            }
        }
        for (int k = n - 1; k >= 0; k--)
            if (from[k] != k) for (int i = 0; i < n; i++) (m[i * n + k], m[i * n + from[k]]) = (m[i * n + from[k]], m[i * n + k]);
        return m;
    }
}
