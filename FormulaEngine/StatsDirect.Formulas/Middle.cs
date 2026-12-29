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

    /// <summary>The products of the distances of two lists from their means, pair after pair.</summary>
    public static Wide Products(in Middle x, ReadOnlySpan<double> xs, in Middle y, ReadOnlySpan<double> ys)
    {
        Wide sum = default;
        for (int i = 0; i < xs.Length; i++) sum += ((Wide)(xs[i] * x.Factor) - x.near) * ((Wide)(ys[i] * y.Factor) - y.near);
        return sum - x.rest * y.rest * xs.Length;
    }
}

/// <summary>Two lists read side by side, as CORREL and SLOPE need them. Rows where either cell is not a number are left out.</summary>
internal sealed class PairStats
{
    public long Stamp, N;
    public ErrorCode Error;
    public bool Tainted;
    public Middle X, Y;
    Wide products, slope, left;

    /// <summary>What the squares of y about the line are to those about its mean, where that is less than 10^-24: the numbers lie on a line, but for their own rounding.</summary>
    public bool OnLine => !(left.Hi > 1e-24 * Y.Squares.Hi);

    public void Work(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys)
    {
        N = xs.Length;
        if (N == 0) return;
        X = new(xs);
        Y = new(ys);
        products = Middle.Products(X, xs, Y, ys);
        if (NoSlope) return;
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
        // The last figures of this arithmetic: the numbers lie on the line.
        if (left.Hi <= 1e-56 * Y.Squares.Hi) left = default;
    }

    public bool NoSlope => N == 0 || X.Squares.Hi == 0;
    public bool NoCorrelation => NoSlope || Y.Squares.Hi == 0;
    public double Correlation => Math.Clamp((products / Wide.Sqrt(X.Squares * Y.Squares)).Value, -1, 1);
    public double Explained => Math.Min((products * products / (X.Squares * Y.Squares)).Value, 1);
    public double Covariance(long by) => Math.ScaleB((products / by).Value, X.Power + Y.Power);
    public double Slope => Math.ScaleB(slope.Value, Y.Power - X.Power);
    /// <summary>The standard error of y about the line.</summary>
    public double AboutLine => Math.ScaleB(Math.Sqrt((left / (N - 2)).Value), Y.Power);

    /// <summary>The line's y at an x. Next to nothing beside the two parts it is made of, it is 0, as LINEST's constant is.</summary>
    public double At(double x)
    {
        Wide part = slope * X.From(x), value = Y.Mean + part;
        return Math.Abs(value.Hi) <= 1e-28 * Math.Max(Math.Abs(Y.Mean.Hi), Math.Abs(part.Hi)) ? 0 : Math.ScaleB(value.Value, Y.Power);
    }
}
