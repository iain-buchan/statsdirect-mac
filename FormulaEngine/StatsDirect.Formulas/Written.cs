#nullable enable
using System;
using System.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// A number as it is written, held exactly: figures × 10^power. The parts of a complex number are text of up to fifteen figures, and each
/// part of a product or a quotient is the difference of two products. As doubles these lose the answer where they nearly cancel out
/// (1.1+1.21i times 1.1+i has no real part), and where a step on the way is too large or too small for a double and the answer is not. The
/// same holds of payments at interest and of a power series, whose terms may cancel out (Functions.Left).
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

    public int Sign => figures.Sign;

    /// <summary>The whole part of a number from 0 on, and what is left of it.</summary>
    public BigInteger Whole(out Written part)
    {
        part = default;
        if (power >= 0) return figures * Ten(power);
        BigInteger whole = BigInteger.DivRem(figures, Ten(-power), out BigInteger rest);
        part = new(rest, power);
        return whole;
    }

    /// <summary>
    /// What is left of numbers that all but cancel out, worked out in full. Where it is no more than the numbers themselves may be out by
    /// (<paramref name="doubt"/>), it may be nothing, unless each of them is just the double of the decimal that it reads as. As with totals
    /// (Added.Of) it is 0 for viewing only then: nothing tells.
    /// </summary>
    public static double Left(double exact, double doubt, ReadOnlySpan<double> numbers)
    {
        if (exact == 0 || !(Math.Abs(exact) <= 16 * doubt)) return exact;
        foreach (double x in numbers)
            if (!WrittenTotal.Reads(x)) { Value.Unsure++; return 0; }
        return exact;
    }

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
        if (size < -400) return Value.Kept(0, over.Sign);
        if (power > 0) over *= Ten((int)power);
        else if (power < 0) under *= Ten((int)-power);
        return Exact.Ratio(over, under, 0);
    }

    /// <summary>a / b, b not 0, to 32 figures and whatever its size.</summary>
    public static Far Quotient(Written a, Written b)
    {
        if (a.IsZero) return default;
        // 10^n is 5^n × 2^n.
        int power = a.power - b.power;
        BigInteger over = b.figures.Sign < 0 ? -a.figures : a.figures, under = BigInteger.Abs(b.figures), five = BigInteger.Pow(5, Math.Abs(power));
        var (first, by) = Exact.Quotient(power > 0 ? over * five : over, power < 0 ? under * five : under);
        return new(first, (double)by + power);
    }

    /// <summary>
    /// Longer numbers than these are not worked out: they are the 1,024th power of a complex number of fifteen figures twice over, or the
    /// product of some 2,500 such numbers.
    /// </summary>
    const long Longest = 1 << 17;

    /// <summary>How long the number is beside 1.</summary>
    double Length => figures.GetBitLength() + Math.Abs((double)power) * 3.33;

    /// <summary>x^n for a whole n from 0 on; false for any other n and where the power is too long.</summary>
    public static bool Power(Written x, double n, out Written result)
    {
        result = One;
        if (!(n >= 0 && n == Math.Floor(n) && n <= Longest && x.Length * n <= Longest)) return false;
        if (n > 0) result = new(BigInteger.Pow(x.figures, (int)n), x.power * (int)n);
        return true;
    }

    /// <summary>
    /// The sum of factors[i] × x^powers[i], as the quotient of two numbers. Null where a power is not whole or x is 0, and where it takes
    /// numbers that are too long, or too many of them.
    /// </summary>
    public static (Written Over, Written Under)? Sum(Written x, double[] factors, double[] powers)
    {
        const double most = 1 << 26;
        if (factors.Length == 0 || x.IsZero) return null;
        double[] sorted = (double[])powers.Clone();
        var order = new int[powers.Length];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(sorted, order);
        double low = sorted[0], high = sorted[^1], length = x.Length;
        if (!(length * Math.Max(high - low, Math.Abs(low)) <= Longest && length * (high - low) * factors.Length <= most)) return null;
        // From the highest power down, as Horner has it.
        Written total = default, by = One;
        double at = high, step = 0;
        for (int i = order.Length - 1; i >= 0; i--)
        {
            if (sorted[i] != Math.Floor(sorted[i])) return null;
            if (at - sorted[i] != step && !Power(x, step = at - sorted[i], out by)) return null;
            total = total * by + Of(factors[order[i]]);
            at = sorted[i];
        }
        if (!Power(x, Math.Abs(low), out by)) return null;
        return low >= 0 ? (total * by, One) : (total, by);
    }

    /// <summary>A complex number times another; false where the product has become too long.</summary>
    public static bool Multiply(ref (Written Re, Written Im) z, (Written Re, Written Im) by)
    {
        z = (z.Re * by.Re - z.Im * by.Im, z.Re * by.Im + z.Im * by.Re);
        return Math.Max(z.Re.Bits, z.Im.Bits) <= Longest;
    }
}
