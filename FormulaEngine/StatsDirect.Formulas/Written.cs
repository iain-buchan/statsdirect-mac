#nullable enable
using System;
using System.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// A number as it is written, held exactly: figures × 10^power. The parts of a complex number are text of up to fifteen figures, and each
/// part of a product or a quotient is the difference of two products. As doubles these lose the answer where they nearly cancel out
/// (1.1+1.21i times 1.1+i has no real part), and where a step on the way is too large or too small for a double and the answer is not.
/// </summary>
internal readonly struct Written(BigInteger figures, int power)
{
    readonly BigInteger figures = figures;
    readonly int power = power;

    public bool IsZero => figures.IsZero;
    /// <summary>How long the number is.</summary>
    public long Bits => figures.GetBitLength();

    static BigInteger Ten(int power) => BigInteger.Pow(10, power);

    /// <summary>The number of up to fifteen figures that this double stands for, or else the double itself, which is a decimal of more figures.</summary>
    public static Written Of(double x)
    {
        double size = Math.Abs(x);
        if (size == 0) return default;
        if (size < WrittenTotal.WholeNumbersEnd && size == Math.Floor(size)) return new(new BigInteger(x), 0);
        Value.Figures15(size, out long first, out int exponent);
        int power = exponent - 14;
        if (Value.Of15(first, power) == size)
        {
            while (first % 10 == 0) { first /= 10; power++; }
            return new(x < 0 ? -first : first, power);
        }
        int unit = Exact.Unit([x]);
        BigInteger whole = Exact.Whole(x, unit);
        // 2^-n is 5^n × 10^-n.
        return unit >= 0 ? new(whole << unit, 0) : new(whole * BigInteger.Pow(5, -unit), unit);
    }

    public static Written operator *(Written a, Written b) => a.IsZero || b.IsZero ? default : new(a.figures * b.figures, a.power + b.power);
    public static Written operator -(Written a) => new(-a.figures, a.power);
    public static Written operator -(Written a, Written b) => a + -b;
    public static Written operator +(Written a, Written b)
    {
        if (a.IsZero) return b;
        if (b.IsZero) return a;
        return a.power <= b.power ? new(a.figures + b.figures * Ten(b.power - a.power), a.power) : new(a.figures * Ten(a.power - b.power) + b.figures, b.power);
    }

    public static readonly Written One = new(BigInteger.One, 0);

    /// <summary>The number as a double, rounded once.</summary>
    public double Rounded() => Ratio(this, One);

    /// <summary>a / b, b not 0, rounded once.</summary>
    public static double Ratio(Written a, Written b)
    {
        if (a.IsZero) return 0;
        BigInteger over = b.figures.Sign < 0 ? -a.figures : a.figures, under = BigInteger.Abs(b.figures);
        long power = (long)a.power - b.power;
        // Far beyond what a double holds the size alone gives the answer.
        double size = (a.Bits - b.Bits) * 0.30103 + power;
        if (size > 400) return over.Sign < 0 ? double.NegativeInfinity : double.PositiveInfinity;
        if (size < -400) return 0;
        if (power > 0) over *= Ten((int)power);
        else if (power < 0) under *= Ten((int)-power);
        return Exact.Ratio(over, under, 0);
    }

    /// <summary>
    /// Longer numbers than these are not worked out: they are the 1,024th power of a complex number of fifteen figures twice over, or the
    /// product of some 2,500 such numbers.
    /// </summary>
    const long Longest = 1 << 17;

    /// <summary>A complex number times another; false where the product has become too long.</summary>
    public static bool Multiply(ref (Written Re, Written Im) z, (Written Re, Written Im) by)
    {
        z = (z.Re * by.Re - z.Im * by.Im, z.Re * by.Im + z.Im * by.Re);
        return Math.Max(z.Re.Bits, z.Im.Bits) <= Longest;
    }
}
