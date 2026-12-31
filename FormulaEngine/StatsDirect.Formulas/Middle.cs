#nullable enable
using System;

namespace StatsDirect.Formulas;

/// <summary>
/// The mean of a list and the squares about it, under VAR, STDEV, SKEW, CORREL, SLOPE, T.TEST and their kin. Every number is measured
/// exactly from the double nearest the mean, the sums are carried as two doubles, and what that double is off the mean is taken out of
/// them. So numbers that lie close together far from 0, such as identity numbers of 16 figures, have the spread they have, where one
/// double for the mean would be off by a good part of it.
/// </summary>
internal readonly struct Middle
{
    // 2^100 and 2^-100: between them squares, and products of their sums, stay far inside the range of a double.
    const double Large = 1267650600228229401496703205376.0, Small = 1 / Large;

    /// <summary>The numbers are looked at divided by 2^Power, which changes none of their figures. 0 but for very large and very small ones; far below it where all are 0.</summary>
    public readonly int Power;
    /// <summary>2^-Power.</summary>
    public readonly double Factor;
    public readonly Wide Mean, Squares;
    readonly double near;
    readonly Wide rest;

    public Middle(ReadOnlySpan<double> list)
    {
        Factor = 1;
        if (list.IsEmpty) return;
        Adder sum = default;
        double min = list[0], max = min;
        foreach (double x in list)
        {
            sum.Add(x);
            if (x < min) min = x;
            if (x > max) max = x;
        }
        double size = Math.Max(Math.Abs(min), Math.Abs(max));
        if (size == 0) Power = int.MinValue / 8;
        else if (size is > Large or < Small)
        {
            Power = Math.Max(Math.ILogB(size), -1000);
            Factor = Math.ScaleB(1, -Power);
            sum = default;
            foreach (double x in list) sum.Add(x * Factor);
        }
        near = min == max ? min * Factor : sum.Value / list.Length;
        Wide left = default, squares = default;
        foreach (double x in list)
        {
            Wide d = (Wide)(x * Factor) - near;
            left += d;
            squares += d * d;
        }
        rest = left / list.Length;
        Mean = near + rest;
        Squares = squares - left * rest;
    }

    /// <summary>How far a number lies from the mean.</summary>
    public Wide From(double x) => (Wide)(x * Factor) - near - rest;

    /// <summary>The products of the distances of two lists from their means, pair after pair. Sizes: what all that went into them adds up to without signs.</summary>
    public static Wide Products(in Middle x, ReadOnlySpan<double> xs, in Middle y, ReadOnlySpan<double> ys, out double sizes)
    {
        Wide sum = default;
        double sizesX = 0, sizesY = 0;
        sizes = 0;
        for (int i = 0; i < xs.Length; i++)
        {
            Wide dx = (Wide)(xs[i] * x.Factor) - x.near, dy = (Wide)(ys[i] * y.Factor) - y.near, product = dx * dy;
            sum += product;
            sizes += Math.Abs(product.Hi);
            sizesX += Math.Abs(dx.Hi);
            sizesY += Math.Abs(dy.Hi);
        }
        sizes += sizesX * Math.Abs(y.rest.Hi) + sizesY * Math.Abs(x.rest.Hi);
        return sum - x.rest * y.rest * xs.Length;
    }

    /// <summary>
    /// The cubes of the distances from the mean over the cube of the root of (the squares / by). Of numbers that lie evenly round their mean
    /// next to nothing is left, which is worked out in whole numbers.
    /// </summary>
    public double Cubes(ReadOnlySpan<double> list, long by)
    {
        Wide sum = default;
        double sizes = 0;
        foreach (double x in list)
        {
            Wide d = From(x), cube = d * d * d;
            sum += cube;
            sizes += Math.Abs(cube.Hi);
        }
        if (Exact.Doubtful(sum.Hi, sizes, list.Length)) return Exact.Cubes(list, by);
        Wide sd = Wide.Sqrt(Squares / by);
        return (sum / (sd * sd * sd)).Value;
    }

    /// <summary>The answer of KURT, of four numbers or more that are not all the same: a difference, which may be next to nothing or 0.</summary>
    /// <summary>A spread of less than ten units of the last figure of the mean says no more than how the numbers were rounded.</summary>
    public bool AllButLevel(long n) => Squares.Hi / n < Mean.Hi * Mean.Hi * (10.0 / (1L << 52)) * (10.0 / (1L << 52));

    public double Kurtosis(ReadOnlySpan<double> list)
    {
        double n = list.Length;
        Wide fourths = default;
        foreach (double x in list)
        {
            Wide d = From(x), square = d * d;
            fourths += square * square;
        }
        Wide first = fourths / (Squares * Squares) * n * (n + 1) * (n - 1), second = (Wide)(n - 1) * (n - 1) * 3, left = first - second;
        return Exact.Doubtful(left.Hi, second.Hi, list.Length) ? Exact.Kurtosis(list) : (left / ((Wide)(n - 2) * (n - 3))).Value;
    }
}

/// <summary>Two lists read side by side, as CORREL and SLOPE need them. Rows where either cell is not a number are left out.</summary>
internal sealed class PairStats
{
    public long Stamp, N;
    public ErrorCode Error;
    public bool Tainted;
    public Middle X, Y;
    /// <summary>The two lists, for what is worked out in whole numbers after all. Asked for before anything changes.</summary>
    Func<(DoubleList X, DoubleList Y)> lists = null!;
    Wide products, slope, left;
    /// <summary>How much larger than what is left of them the products were that went into the slope.</summary>
    double doubt;
    ExactLine? exact;

    /// <summary>Whether the squares of y about the line are less than 10^-24 of those about its mean: the numbers lie on a line, but for their own rounding.</summary>
    public bool OnLine => exact != null ? exact.Unexplained <= 1e-24 : !(left.Hi > 1e-24 * Y.Squares.Hi);

    public void Work(Func<(DoubleList X, DoubleList Y)> given)
    {
        lists = given;
        var (listX, listY) = given();
        ReadOnlySpan<double> xs = listX.Items.AsSpan(0, listX.Count), ys = listY.Items.AsSpan(0, listY.Count);
        N = xs.Length;
        if (N == 0) return;
        X = new(xs);
        Y = new(ys);
        XSame = X.Squares.Hi == 0 && EvalContext.IsSame(xs[0], N);
        YSame = Y.Squares.Hi == 0 && EvalContext.IsSame(ys[0], N);
        products = Middle.Products(X, xs, Y, ys, out double sizes);
        // Products that all but cancel out, such as those of numbers with nothing to do with one another, are taken without any rounding.
        // So are those that come to next to nothing: the numbers of a list may be so far apart in size that products of the small ones vanish.
        if (!NoCorrelation && (Math.Abs(products.Hi) < Vanishing || Exact.Doubtful(products.Hi, sizes, xs.Length))) { exact = new(xs, ys); return; }
        if (NoSlope) return;
        doubt = products.Hi == 0 ? 0 : sizes / Math.Abs(products.Hi);
        slope = products / X.Squares;
        left = Y.Squares - products * slope;
        if (left.Hi > 1e-12 * Y.Squares.Hi) return;
        // Next to a line the difference of the two would lose its figures: the distances from the line themselves.
        left = default;
        for (int i = 0; i < xs.Length; i++)
        {
            Wide d = Y.From(ys[i]) - slope * X.From(xs[i]);
            left += d * d;
        }
        // Whether the numbers lie on the line, and how far off it they lie where that is next to nothing, is a matter of every figure.
        if (OnLine) exact = new(xs, ys);
    }

    /// <summary>The last binary figure of Wide, with some to spare.</summary>
    const double Last = 1.0 / (1L << 50) / (1L << 50);

    /// <summary>2^-600. Lists whose numbers are all but the same give products of 2^-306 and more; what vanishes beside this is less than 2^-900.</summary>
    static readonly double Vanishing = Math.ScaleB(1, -600);

    /// <summary>The list is one number again and again, and its mean that number however one works it out.</summary>
    public bool XSame, YSame;
    public bool NoSlope => N == 0 || X.Squares.Hi == 0;
    public bool NoCorrelation => NoSlope || Y.Squares.Hi == 0;
    public double Correlation => exact?.Correlation ?? Math.Clamp((products / Wide.Sqrt(X.Squares * Y.Squares)).Value, -1, 1);
    public double Explained => exact?.Explained ?? Value.Kept(Math.Min((products / X.Squares * (products / Y.Squares)).Value, 1), Math.Abs(products.Hi));
    public double Covariance(long by) => exact?.Covariance(by) ?? Value.Scaled((products / by).Value, X.Power + Y.Power);
    public double Slope => exact?.Slope ?? Value.Scaled(slope.Value, Y.Power - X.Power);
    /// <summary>The standard error of y about the line.</summary>
    public double AboutLine => exact?.AboutLine ?? Value.Scaled(Math.Sqrt((left / (N - 2)).Value), Y.Power);

    /// <summary>The size of the numbers of y: what the line's y at an x is worked out from.</summary>
    public double SizeOfY => Value.Scaled(Math.Abs(Y.Mean.Hi) + Math.Sqrt(Y.Squares.Hi), Y.Power);

    /// <summary>
    /// The line's y at an x. Where little is left of the two parts it is made of, down to nothing at all, it is worked out in whole numbers.
    /// </summary>
    public double At(double x)
    {
        EvalContext.Now?.MadeOf(SizeOfY, 0);
        if (exact != null) return exact.At(x);
        Wide part = slope * X.From(x), value = Y.Mean + part;
        // What the mean of y, the distance from the mean of x and the slope may be off by, all taken together.
        double off = (Math.Abs(Y.Mean.Hi) + Math.Sqrt(Y.Squares.Hi) + Math.Abs(part.Hi) * (1 + doubt)) * N * Last;
        if (Math.Abs(value.Hi) > off * (1L << 53)) return Value.Scaled(value.Value, Y.Power);
        if (inFull == null)
        {
            var (xs, ys) = lists();
            inFull = new(xs.Items.AsSpan(0, xs.Count), ys.Items.AsSpan(0, ys.Count));
        }
        return inFull.At(x);
    }

    /// <summary>For At alone. Other formulas share these pairs, and what they are told must not hang on whether this one was asked before them.</summary>
    ExactLine? inFull;
}
