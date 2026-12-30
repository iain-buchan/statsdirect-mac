#nullable enable
using System;
using System.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// Sums and products of doubles in whole numbers, where nothing is rounded before the answer is. A double is a whole number times a
/// power of two, so the numbers of a list are all whole in units of the smallest such power. This is slow beside Wide and is used where
/// the 32 figures of Wide may not do: where next to nothing is left of a sum beside what went into it, or where numbers lie so far
/// apart in size that squares of the small ones vanish (second review of 1.4.0, findings 8 to 12).
/// </summary>
internal static class Exact
{
    /// <summary>
    /// Whether what is left of a sum of n products is to be worked out again here. Each step of Wide keeps more than 100 binary figures
    /// of the sizes that went into it, so above this limit at least 55 of them are left in the sum.
    /// </summary>
    public static bool Doubtful(double left, double sizes, int n) => sizes > 0 && !(Math.Abs(left) > sizes * n * Limit);
    const double Limit = 1.0 / (1L << 44);

    /// <summary>A number taken apart: whole × 2^power, the whole one odd. 0 has no last figure.</summary>
    static (long Whole, int Power) Parts(double x)
    {
        long bits = BitConverter.DoubleToInt64Bits(x), whole = bits & ((1L << 52) - 1);
        int power = (int)(bits >> 52) & 0x7FF;
        if (power == 0) power = 1;
        else whole |= 1L << 52;
        int zeros = BitOperations.TrailingZeroCount(whole);
        whole >>= zeros;
        return (bits < 0 ? -whole : whole, power - 1075 + zeros);
    }

    /// <summary>The largest power of two in whose units every number of the lists is whole.</summary>
    public static int Unit(ReadOnlySpan<double> list, double beside = 0)
    {
        int unit = beside == 0 ? int.MaxValue : Parts(beside).Power;
        foreach (double x in list) if (x != 0) unit = Math.Min(unit, Parts(x).Power);
        return unit == int.MaxValue ? 0 : unit;
    }

    /// <summary>The number in units of 2^unit.</summary>
    public static BigInteger Whole(double x, int unit)
    {
        if (x == 0) return BigInteger.Zero;
        var (whole, power) = Parts(x);
        return (BigInteger)whole << (power - unit);
    }

    /// <summary>a / b, b above 0: its first 32 figures, times 2^power. The power is even, so that a root can be taken.</summary>
    public static (Wide First, int Power) Quotient(BigInteger a, BigInteger b)
    {
        if (a.IsZero) return default;
        BigInteger size = BigInteger.Abs(a);
        int shift = 108 - (int)(size.GetBitLength() - b.GetBitLength());
        shift += shift & 1;
        BigInteger q = BigInteger.DivRem(shift > 0 ? size << shift : size, shift < 0 ? b << -shift : b, out var over);
        // What is left over still says on which side of a middle the number lies.
        if (!over.IsZero) q |= BigInteger.One;
        int low = (int)q.GetBitLength() - 53;
        BigInteger first = q >> low;
        // The second half is cut to what a double holds, its last figure telling whether there was more: nothing is rounded twice.
        long second = (long)(q - (first << low));
        second = (second & ~31L) | ((second & 31) != 0 ? 32L : 0);
        Wide value = (Wide)Math.ScaleB((double)(long)first, low) + (double)second;
        return (a.Sign < 0 ? -value : value, -shift);
    }

    /// <summary>a / b × 2^power, b above 0, rounded once.</summary>
    public static double Ratio(BigInteger a, BigInteger b, int power)
    {
        var (first, by) = Quotient(a, b);
        return Value.Scaled(first.Value, by + power);
    }

    /// <summary>The same to the figures of Wide.</summary>
    public static Wide RatioInFull(BigInteger a, BigInteger b, int power)
    {
        var (first, by) = Quotient(a, b);
        return first.Times(by + power);
    }

    /// <summary>The root of a / b, times 2^power.</summary>
    public static double Root(BigInteger a, BigInteger b, int power)
    {
        var (first, by) = Quotient(a, b);
        return Value.Scaled(Wide.Sqrt(first).Value, by / 2 + power);
    }

    /// <summary>
    /// Student's t of paired numbers: the sum of the differences over the root of (n × their squares less the square of their sum) / (n − 1).
    /// Not a number when the differences are all the same.
    /// </summary>
    public static double PairedT(ReadOnlySpan<double> a, ReadOnlySpan<double> b)
    {
        int unit = Math.Min(Unit(a), Unit(b)), n = a.Length;
        BigInteger sum = 0, squares = 0;
        for (int i = 0; i < n; i++)
        {
            BigInteger d = Whole(a[i], unit) - Whole(b[i], unit);
            sum += d;
            squares += d * d;
        }
        BigInteger spread = n * squares - sum * sum;
        return spread.IsZero ? double.NaN : sum.Sign * Root(sum * sum * (n - 1), spread, 0);
    }

    /// <summary>How far the mean of the numbers lies above x, in units of sigma / √n.</summary>
    public static double FromMean(ReadOnlySpan<double> list, double x, double sigma)
    {
        int unit = Unit(list, x), n = list.Length, unitOfSigma = Unit([sigma]);
        BigInteger sum = 0;
        foreach (double v in list) sum += Whole(v, unit);
        var (first, by) = Quotient(sum - n * Whole(x, unit), Whole(sigma, unitOfSigma));
        return Value.Scaled(first.Value / Math.Sqrt(n), by + unit - unitOfSigma);
    }

    /// <summary>The sum of the cubes about the mean over the cube of the root of (the squares about the mean / by): the heart of SKEW.</summary>
    public static double Cubes(ReadOnlySpan<double> list, long by)
    {
        int unit = Unit(list), n = list.Length;
        var whole = new BigInteger[n];
        BigInteger sum = 0, squares = 0, cubes = 0;
        for (int i = 0; i < n; i++) sum += whole[i] = Whole(list[i], unit);
        foreach (BigInteger x in whole)
        {
            BigInteger d = n * x - sum;
            squares += d * d;
            cubes += d * d * d;
        }
        // Each distance was taken n times over, which goes out of the ratio.
        var (top, power) = Quotient(cubes, BigInteger.One);
        var (below, half) = Quotient(squares, by);
        Wide sd = Wide.Sqrt(below);
        return Value.Scaled((top / (sd * sd * sd)).Value, power - half / 2 * 3);
    }

    /// <summary>The answer of KURT.</summary>
    public static double Kurtosis(ReadOnlySpan<double> list)
    {
        int unit = Unit(list);
        BigInteger n = list.Length, sum = 0, squares = 0, fourths = 0;
        foreach (double x in list) sum += Whole(x, unit);
        foreach (double x in list)
        {
            BigInteger d = n * Whole(x, unit) - sum, square = d * d;
            squares += square;
            fourths += square * square;
        }
        BigInteger by = squares * squares;
        return Ratio((n - 1) * (n * (n + 1) * fourths - 3 * (n - 1) * by), by * (n - 2) * (n - 3), 0);
    }

    /// <summary>The mean.</summary>
    public static double Mean(ReadOnlySpan<double> list)
    {
        int unit = Unit(list);
        BigInteger sum = 0;
        foreach (double x in list) sum += Whole(x, unit);
        return Ratio(sum, list.Length, unit);
    }

    /// <summary>How many binary figures the largest number of the list has in units of 2^unit.</summary>
    public static int Figures(ReadOnlySpan<double> list, int unit)
    {
        double largest = 0;
        foreach (double x in list) largest = Math.Max(largest, Math.Abs(x));
        return largest == 0 ? 0 : Math.ILogB(largest) - unit + 1;
    }
}

/// <summary>The line through pairs of numbers, y on x, and what stands behind it, in whole numbers.</summary>
internal sealed class ExactLine
{
    readonly int n, unitX, unitY;
    /// <summary>The sums, and n times the squares and the products about the means.</summary>
    readonly BigInteger sumX, sumY, squaresX, squaresY, products;
    /// <summary>The squares of y about the line, times squaresX: 0 where the numbers lie on a line and nowhere else.</summary>
    readonly BigInteger left;

    public ExactLine(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys)
    {
        n = xs.Length;
        unitX = Exact.Unit(xs);
        unitY = Exact.Unit(ys);
        BigInteger xx = 0, yy = 0, xy = 0;
        int figuresX = Exact.Figures(xs, unitX), figuresY = Exact.Figures(ys, unitY);
        if (Math.Max(Math.Abs(unitX), Math.Abs(unitY)) <= 1000 && Math.Max(figuresX, figuresY) <= 62 && 2 * Math.Max(figuresX, figuresY) + BitOperations.Log2((uint)n) + 1 <= 126)
        {
            // Numbers of a few figures, such as those of a planned design: some twenty times as fast.
            double byX = Math.ScaleB(1, -unitX), byY = Math.ScaleB(1, -unitY);
            Int128 sX = 0, sY = 0, sXX = 0, sYY = 0, sXY = 0;
            for (int i = 0; i < n; i++)
            {
                long x = (long)(xs[i] * byX), y = (long)(ys[i] * byY);
                sX += x; sY += y;
                sXX += (Int128)x * x; sYY += (Int128)y * y; sXY += (Int128)x * y;
            }
            sumX = (BigInteger)sX; sumY = (BigInteger)sY; xx = (BigInteger)sXX; yy = (BigInteger)sYY; xy = (BigInteger)sXY;
        }
        else
            for (int i = 0; i < n; i++)
            {
                BigInteger x = Exact.Whole(xs[i], unitX), y = Exact.Whole(ys[i], unitY);
                sumX += x; sumY += y;
                xx += x * x; yy += y * y; xy += x * y;
            }
        squaresX = n * xx - sumX * sumX;
        squaresY = n * yy - sumY * sumY;
        products = n * xy - sumX * sumY;
        left = squaresX * squaresY - products * products;
    }

    public double Covariance(long by) => Exact.Ratio(products, n * (BigInteger)by, unitX + unitY);
    public double Slope => Exact.Ratio(products, squaresX, unitY - unitX);
    public double Correlation => products.Sign * Exact.Root(products * products, squaresX * squaresY, 0);
    public double Explained => Exact.Ratio(products * products, squaresX * squaresY, 0);
    /// <summary>What the squares of y about the line are to those about its mean.</summary>
    public double Unexplained => Exact.Ratio(left, squaresX * squaresY, 0);
    /// <summary>The standard error of y about the line.</summary>
    public double AboutLine => Exact.Root(left, squaresX * n * (n - 2), unitY);

    public double At(double x)
    {
        int unit = Exact.Unit([x], 0), finer = x != 0 && unit < unitX ? unitX - unit : 0;
        BigInteger from = n * Exact.Whole(x, unitX - finer) - (sumX << finer);
        return Exact.Ratio(((sumY * squaresX) << finer) + products * from, (n * squaresX) << finer, unitY);
    }
}

/// <summary>
/// The least-squares line of LINEST in whole numbers: the normal equations, taken apart without fractions (Bareiss 1968).
/// </summary>
internal sealed class ExactFit
{
    readonly int k, unitY;
    readonly int[] units;
    /// <summary>
    /// Coefficient j is top[j] / below × 2^(unitY − units[j]), and the constant, where there is one, comes last. Every answer is given
    /// times a power of two (by), which takes it into the units of the cells at once: in those of the data it can be too small for a double.
    /// </summary>
    readonly BigInteger[] top;
    /// <summary>For each variable the products with y, about the means where there is a constant, and then n times.</summary>
    readonly BigInteger[] products;
    /// <summary>The diagonal of the inverse of the equations, times below, and the squares of y about the line, times below.</summary>
    readonly BigInteger[] spread;
    readonly BigInteger below, times, left;

    ExactFit(int k, int unitY, int[] units, BigInteger[] top, BigInteger[] products, BigInteger[] spread, BigInteger below, BigInteger times, BigInteger left)
    {
        this.k = k; this.unitY = unitY; this.units = units;
        this.top = top; this.products = products; this.spread = spread; this.below = below; this.times = times; this.left = left;
    }

    /// <summary>Null when the equations have no one answer.</summary>
    public static ExactFit? Of(double[][] xs, double[] ys, bool constant)
    {
        int k = xs.Length, size = k + (constant ? 1 : 0), unitY = Exact.Unit(ys);
        var units = new int[k];
        for (int j = 0; j < k; j++) units[j] = Exact.Unit(xs[j]);
        // The equations, y beside them, and then a 1 for each on the diagonal, which becomes their inverse.
        var m = new BigInteger[size, 2 * size + 1];
        var row = new BigInteger[size + 1];
        BigInteger squares = BigInteger.Zero;
        for (int i = 0; i < ys.Length; i++)
        {
            for (int j = 0; j < k; j++) row[j] = Exact.Whole(xs[j][i], units[j]);
            if (constant) row[k] = BigInteger.One;
            row[size] = Exact.Whole(ys[i], unitY);
            for (int a = 0; a < size; a++)
                for (int b = a; b <= size; b++) m[a, b] += row[a] * row[b];
            squares += row[size] * row[size];
        }
        var withY = new BigInteger[size];
        for (int a = 0; a < size; a++)
        {
            for (int b = 0; b < a; b++) m[a, b] = m[b, a];
            withY[a] = m[a, size];
            m[a, size + 1 + a] = BigInteger.One;
        }
        var products = new BigInteger[k];
        for (int j = 0; j < k; j++) products[j] = constant ? ys.Length * m[j, size] - m[j, k] * m[k, size] : m[j, size];
        BigInteger before = BigInteger.One;
        for (int p = 0; p < size; p++)
        {
            BigInteger pivot = m[p, p];
            if (pivot.IsZero) return null;
            for (int a = 0; a < size; a++)
            {
                if (a == p) continue;
                BigInteger by = m[a, p];
                // (Columns of the inverse that no equation has reached yet are still nothing but their 1.)
                for (int b = 0; b <= 2 * size; b++)
                    if (!m[a, b].IsZero || !m[p, b].IsZero) m[a, b] = (pivot * m[a, b] - by * m[p, b]) / before;
            }
            before = pivot;
        }
        BigInteger[] top = new BigInteger[size], spread = new BigInteger[size];
        BigInteger left = before * squares;
        for (int j = 0; j < size; j++)
        {
            top[j] = m[j, size];
            spread[j] = m[j, size + 1 + j];
            left -= withY[j] * top[j];
        }
        return new ExactFit(k, unitY, units, top, products, spread, before, constant ? ys.Length : 1, left);
    }

    /// <summary>Whether the line goes through every point.</summary>
    public bool Through => left.IsZero;

    /// <summary>The squares of y about the line.</summary>
    public Wide LeftOver(int by) => Exact.RatioInFull(left, below, 2 * unitY + by);

    /// <summary>The standard error of coefficient j, or of the constant (j = the number of variables), for so many degrees of freedom.</summary>
    public double Error(int j, int df, int by) => Exact.Root(left * spread[j], below * below * df, unitY - (j < k ? units[j] : 0) + by);

    public Wide Coefficient(int j, int by) => Exact.RatioInFull(top[j], below, unitY - units[j] + by);

    public Wide Constant(int by) => top.Length > k ? Exact.RatioInFull(top[k], below, unitY + by) : 0;

    /// <summary>Whether a coefficient is 0, and not only too small for a double.</summary>
    public bool IsNothing(int j) => top[j].IsZero;

    /// <summary>The squares that the line explains.</summary>
    public Wide Explained(int by)
    {
        BigInteger sum = 0;
        for (int j = 0; j < k; j++) sum += top[j] * products[j];
        return Exact.RatioInFull(sum, below * times, 2 * unitY + by);
    }

    /// <summary>The line's y at the point whose numbers are given, one for each variable.</summary>
    public Wide At(ReadOnlySpan<double> point, int by)
    {
        // Each number in units of its own variable, or in finer ones, all by the same power.
        int finer = 0;
        for (int j = 0; j < k; j++) if (point[j] != 0) finer = Math.Max(finer, units[j] - Exact.Unit([point[j]]));
        BigInteger sum = top.Length > k ? top[k] << finer : BigInteger.Zero;
        for (int j = 0; j < k; j++) sum += top[j] * Exact.Whole(point[j], units[j] - finer);
        return Exact.RatioInFull(sum, below << finer, unitY + by);
    }
}
