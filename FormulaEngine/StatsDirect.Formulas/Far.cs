#nullable enable
using System;
using StatsDirect.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// A number of about 32 figures (Wide) with a power of two beside it, so that no step on the way to an answer is too large or too small
/// for a double when the answer is not. What 1 grows to at interest may be 2^1075, and the payment that it belongs to 1 (fourth review
/// of 1.4.0, finding 8).
/// </summary>
internal readonly struct Far
{
    const double LogOfTwo = 0.69314718055994530942;

    /// <summary>From 1 up to 2 in size, or 0.</summary>
    readonly Wide part;

    public Far(Wide x, double power = 0)
    {
        if (x.Hi == 0) return;
        int unit = Math.ILogB(x.Hi);
        part = new(Math.ScaleB(x.Hi, -unit), Math.ScaleB(x.Lo, -unit));
        Power = power + unit;
    }

    public static implicit operator Far(double x) => new(x);
    public static implicit operator Far(Wide x) => new(x);

    /// <summary>The power of two that is no larger than the number, for one that is not 0.</summary>
    public double Power { get; }
    public bool IsZero => part.Hi == 0;
    public int Sign => part.Hi > 0 ? 1 : part.Hi < 0 ? -1 : 0;
    public Far Size => part.Hi < 0 ? -this : this;

    /// <summary>The nearest double. A number that is not 0 does not become 0 (Value.Scaled).</summary>
    public double Value => Formulas.Value.Scaled(part.Value, Power);

    public static Far operator -(Far a) => new(-a.part, a.Power);
    public static Far operator -(Far a, Far b) => a + -b;
    public static Far operator *(Far a, Far b) => new(a.part * b.part, a.Power + b.Power);
    /// <summary>For a b that is not 0.</summary>
    public static Far operator /(Far a, Far b) => new(a.part / b.part, a.Power - b.Power);

    public static Far operator +(Far a, Far b)
    {
        if (a.IsZero) return b;
        if (b.IsZero) return a;
        if (a.Power < b.Power) (a, b) = (b, a);
        double apart = a.Power - b.Power;
        return apart > 300 ? a : new(a.part + new Wide(Math.ScaleB(b.part.Hi, -(int)apart), Math.ScaleB(b.part.Lo, -(int)apart)), a.Power);
    }

    /// <summary>The natural logarithm of a number above 0; not a number for any other.</summary>
    public double Log
    {
        get
        {
            if (part.Hi <= 0) return IsZero ? double.NegativeInfinity : double.NaN;
            // Near 1 from what it has over 1, whose figures the logarithm of the double would not have.
            if (Power is 0 or -1 && (this - 1) is { Power: < -1 } over) return Base.log1p(over.Value);
            return Math.Log(part.Value) + Power * LogOfTwo;
        }
    }

    /// <summary>x^n for a whole n up to 2^40 in size, by squaring: the last of its 32 figures are lost and not more.</summary>
    static Far Raised(Far x, double n)
    {
        Far result = 1;
        for (double i = Math.Abs(n); i > 0; i = Math.Floor(i / 2))
        {
            if (i % 2 != 0) result *= x;
            if (i > 1) x *= x;
        }
        return n < 0 ? 1 / result : result;
    }

    const double MostSquared = 1L << 40;

    /// <summary>e^x with a power of two of its own. Where that power is beyond 2^40 the doubles have no figures left for the rest.</summary>
    public static Far Exp(double x)
    {
        double power = Math.Round(x / LogOfTwo);
        return new(Math.Abs(power) < MostSquared ? Math.Exp(x - power * LogOfTwo) : 1, power);
    }

    /// <summary>
    /// 1 at a rate for a time, (1 + rate)^periods, and what that has over 1. False for a rate below -1 and periods that are not whole. For
    /// a part of a period, and above 2^40 periods, they are as good as the logarithm of a double.
    /// </summary>
    public static bool Growth(double rate, double periods, out Far growth, out Far over)
    {
        growth = over = default;
        double whole = Math.Floor(periods), rest = periods - whole;
        bool squared = Math.Abs(periods) <= MostSquared;
        if (rate <= -1 && (rest != 0 || !squared)) return false;
        double log = rate > -1 ? Base.log1p(rate) : double.NaN, all = periods * log;
        growth = squared ? Raised(Wide.Sum(1, rate), whole) * (rest == 0 ? 1 : Math.Exp(rest * log)) : Exp(all);
        over = squared && rest == 0 || !(Math.Abs(all) < 1) ? growth - 1 : Math.Abs(all) < 1e-20 ? (Far)periods * log : Base.expm1(all);
        return true;
    }

    /// <summary>x^n, for an x above 0, or below 0 and a whole n.</summary>
    public static Far RaisedTo(double x, double n)
    {
        double whole = Math.Floor(n);
        if (Math.Abs(n) <= MostSquared) return Raised(x, whole) * (n == whole ? 1 : Math.Pow(x, n - whole));
        Far size = Exp(n * Math.Log(Math.Abs(x)));
        return x < 0 && n % 2 != 0 ? -size : size;
    }
}
