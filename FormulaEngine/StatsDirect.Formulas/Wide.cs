#nullable enable
using System;

namespace StatsDirect.Formulas;

/// <summary>
/// A number carried as two doubles, the second holding what the first rounded away: about 32 significant figures
/// (Dekker 1971; Hida, Li and Bailey 2001). Matrices are taken apart and lines are fitted in these, so that what each
/// step of the arithmetic rounds away lies far below the last figure of the double that is given back. A matrix whose
/// inverse an ordinary program gets right to six figures is here right to the last one.
/// </summary>
internal readonly struct Wide
{
    public readonly double Hi, Lo;

    public Wide(double hi, double lo = 0) { Hi = hi; Lo = lo; }

    public static implicit operator Wide(double x) => new(x);

    /// <summary>The nearest double.</summary>
    public double Value => double.IsFinite(Hi) ? Hi + Lo : Hi;

    /// <summary>This number times a power of two. What is not 0 stays so (Value.Scaled).</summary>
    public Wide Times(int power) => power == 0 ? this : new(Formulas.Value.Kept(Math.ScaleB(Hi, power), Hi), Math.ScaleB(Lo, power));

    /// <summary>a + b exactly, as a double and what it rounded away. The first must not be the smaller in size.</summary>
    static Wide Fast(double a, double b) { double s = a + b; return new(s, b - (s - a)); }

    /// <summary>a + b exactly, whichever is larger.</summary>
    public static Wide Sum(double a, double b) { double s = a + b, v = s - a; return new(s, (a - (s - v)) + (b - v)); }

    /// <summary>a times b exactly: the product and, by one fused step, what it rounded away.</summary>
    static Wide Product(double a, double b) { double p = a * b; return new(p, Math.FusedMultiplyAdd(a, b, -p)); }

    public static Wide operator +(Wide a, Wide b)
    {
        Wide s = Sum(a.Hi, b.Hi), t = Sum(a.Lo, b.Lo);
        Wide v = Fast(s.Hi, s.Lo + t.Hi);
        return Fast(v.Hi, v.Lo + t.Lo);
    }

    public static Wide operator -(Wide a) => new(-a.Hi, -a.Lo);

    public static Wide operator -(Wide a, Wide b) => a + -b;

    public static Wide operator *(Wide a, Wide b)
    {
        Wide p = Product(a.Hi, b.Hi);
        return Fast(p.Hi, p.Lo + (a.Hi * b.Lo + a.Lo * b.Hi));
    }

    public static Wide operator /(Wide a, Wide b)
    {
        double first = a.Hi / b.Hi;
        Wide rest = a - b * first;
        double second = rest.Hi / b.Hi;
        rest -= b * second;
        double third = rest.Hi / b.Hi;
        return Fast(first, second) + third;
    }

    public static Wide Sqrt(Wide a)
    {
        if (!(a.Hi > 0)) return a.Hi == 0 ? default : new Wide(double.NaN);
        // One step of Newton's rule from the double's root (Karp and Markstein).
        double x = 1 / Math.Sqrt(a.Hi), root = a.Hi * x;
        Wide rest = a - Product(root, root);
        return Sum(root, rest.Hi * (x * 0.5));
    }
}
