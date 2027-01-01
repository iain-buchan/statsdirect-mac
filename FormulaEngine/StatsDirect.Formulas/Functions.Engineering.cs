#nullable enable
using System;
using System.Collections.Generic;
using StatsDirect.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// The engineering functions: numbers in other bases, Bessel functions, complex numbers as text, and CONVERT.
/// The Bessel functions are a port of bessel 1.0.2 (Copyright (C) 2013-present SheetJS, Apache License 2.0) and the
/// formulas of IMCOS to IMTAN, IMPOWER and IMSQRT come from formula.js 4.6.1 (Copyright (c) 2014 Sutoiku, Inc., MIT
/// License). Both were translated into C# and changed to give what Excel gives; see ../THIRD-PARTY-NOTICES.txt.
/// </summary>
internal static partial class FunctionTable
{
    // ---- numbers in bases 2, 8 and 16: ten digits, the upper half of them negative ----

    const int RadixDigits = 10;

    /// <summary>The value of ten digits at most in a base (letters of either case), negative from half of base^10 up. A number is read as its text, an empty cell as 0; a logical value is #VALUE!, anything else #NUM!.</summary>
    static bool ReadRadix(in Value v, int radix, out double n, out Value error)
    {
        n = 0;
        error = default;
        if (v.IsError) { error = v; return false; }
        if (v.IsBoolean) { error = VALUE; return false; }
        string s = v.IsEmpty ? "" : v.IsNumber ? Value.NumberText(v.Number) : v.Text;
        if (s.Length > RadixDigits) { error = NUM; return false; }
        foreach (char ch in s)
        {
            int digit = ch is >= '0' and <= '9' ? ch - '0' : ch is >= 'a' and <= 'z' ? ch - 'a' + 10 : ch is >= 'A' and <= 'Z' ? ch - 'A' + 10 : 99;
            if (digit >= radix) { error = NUM; return false; }
            n = n * radix + digit;
        }
        double full = Math.Pow(radix, RadixDigits);
        if (s.Length == RadixDigits && n >= full / 2) n -= full;
        return true;
    }

    /// <summary>A whole number in a base, in capitals; a negative one takes all ten digits. With a count of places (1 to 10, checked as it is read) the digits are filled up with zeros, and too many digits are #NUM!.</summary>
    static Value WriteRadix(double n, int radix, double places)
    {
        double full = Math.Pow(radix, RadixDigits);
        if (n < -full / 2 || n >= full / 2) return NUM;
        if (n < 0) return Value.Str(Convert.ToString((long)(full + n), radix).ToUpperInvariant());
        string s = Convert.ToString((long)n, radix).ToUpperInvariant();
        if (double.IsNaN(places)) return Value.Str(s);
        return s.Length > places ? NUM : Value.Str(s.PadLeft((int)places, '0'));
    }

    /// <summary>Excel reads the count of places first: a logical value is #VALUE!, a count outside 1 to 10 #NUM!, before the number is looked at.</summary>
    static bool PlacesRead(int i, double[] x) => i != 1 || (x[1] >= 1 && x[1] <= RadixDigits);

    // ---- Bessel functions, by the approximations Excel uses ----

    /// <summary>Steps of a recurrence allowed: enough for any order below Excel's limit for J and Y; beyond it #NUM! and no long loop.</summary>
    const double MostBesselSteps = 1.5e8;

    /// <summary>The logarithm of the smallest number Excel keeps: below it the answer is 0.</summary>
    static readonly double LogOfSmallest = Math.Log(Value.SmallestKept);

    /// <summary>A polynomial from its coefficients, the constant first.</summary>
    static double Horner(double[] c, double v)
    {
        double z = 0;
        for (int i = c.Length - 1; i >= 0; i--) z = v * z + c[i];
        return z;
    }

    /// <summary>The recurrence upwards from orders 0 and 1 (sign -1 for J and Y, +1 for K); it stops once it overflows.</summary>
    static double BesselForward(double x, double n, double f0, double f1, double sign)
    {
        if (n == 0) return f0;
        if (n == 1 || (f0 == 0 && f1 == 0)) return f1;
        if (n > MostBesselSteps) return double.NaN;
        double tdx = 2 / x, f2 = f1;
        for (double o = 1; o < n && double.IsFinite(f2); ++o)
        {
            f2 = f1 * o * tdx + sign * f0;
            f0 = f1;
            f1 = f2;
        }
        return f2;
    }

    /// <summary>Whether (x/2)^n / n! times e^extra, which bounds J (extra 0) and I (extra x), is below the smallest number Excel keeps.</summary>
    static bool BesselUnderflows(double x, double n, double extra) => n * Math.Log(x / 2) - PDF.alogam(n + 1) + extra < LogOfSmallest;

    const double BesselW = 0.636619772;
    static readonly double[] J0A1 = [57568490574.0, -13362590354.0, 651619640.7, -11214424.18, 77392.33017, -184.9052456];
    static readonly double[] J0A2 = [57568490411.0, 1029532985.0, 9494680.718, 59272.64853, 267.8532712, 1.0];
    static readonly double[] J0B1 = [1.0, -0.1098628627e-2, 0.2734510407e-4, -0.2073370639e-5, 0.2093887211e-6];
    static readonly double[] J0B2 = [-0.1562499995e-1, 0.1430488765e-3, -0.6911147651e-5, 0.7621095161e-6, -0.934935152e-7];
    static readonly double[] J1A1 = [72362614232.0, -7895059235.0, 242396853.1, -2972611.439, 15704.4826, -30.16036606];
    static readonly double[] J1A2 = [144725228442.0, 2300535178.0, 18583304.74, 99447.43394, 376.9991397, 1.0];
    static readonly double[] J1B1 = [1.0, 0.183105e-2, -0.3516396496e-4, 0.2457520174e-5, -0.240337019e-6];
    /// <summary>Excel's J1 above 8 has the coefficient of y squared twice; its Y1 has it once.</summary>
    static readonly double[] J1B1Excel = [1.0, 0.183105e-2, -0.3516396496e-4, -0.3516396496e-4, 0.2457520174e-5, -0.240337019e-6];
    static readonly double[] J1B2 = [0.04687499995, -0.2002690873e-3, 0.8449199096e-5, -0.88228987e-6, 0.105787412e-6];
    static readonly double[] Y0A1 = [-2957821389.0, 7062834065.0, -512359803.6, 10879881.29, -86327.92757, 228.4622733];
    static readonly double[] Y0A2 = [40076544269.0, 745249964.8, 7189466.438, 47447.2647, 226.1030244, 1.0];
    static readonly double[] Y0B2 = [-0.1562499995e-1, 0.1430488765e-3, -0.6911147651e-5, 0.7621095161e-6, -0.934945152e-7];
    static readonly double[] Y1A1 = [-0.4900604943e13, 0.127527439e13, -0.5153438139e11, 0.7349264551e9, -0.4237922726e7, 0.8511937935e4];
    static readonly double[] Y1A2 = [0.249958057e14, 0.4244419664e12, 0.3733650367e10, 0.2245904002e8, 0.102042605e6, 0.3549632885e3, 1];
    static readonly double[] I0A = [1.0, 3.5156229, 3.0899424, 1.2067492, 0.2659732, 0.360768e-1, 0.45813e-2];
    static readonly double[] I0B = [0.39894228, 0.1328592e-1, 0.225319e-2, -0.157565e-2, 0.916281e-2, -0.2057706e-1, 0.2635537e-1, -0.1647633e-1, 0.392377e-2];
    static readonly double[] I1A = [0.5, 0.87890594, 0.51498869, 0.15084934, 0.2658733e-1, 0.301532e-2, 0.32411e-3];
    static readonly double[] I1B = [0.39894228, -0.3988024e-1, -0.362018e-2, 0.163801e-2, -0.1031555e-1, 0.2282967e-1, -0.2895312e-1, 0.1787654e-1, -0.420059e-2];
    static readonly double[] K0A = [-0.57721566, 0.4227842, 0.23069756, 0.348859e-1, 0.262698e-2, 0.1075e-3, 0.74e-5];
    static readonly double[] K0B = [1.25331414, -0.7832358e-1, 0.2189568e-1, -0.1062446e-1, 0.587872e-2, -0.25154e-2, 0.53208e-3];
    static readonly double[] K1A = [1.0, 0.15443144, -0.67278579, -0.18156897, -0.1919402e-1, -0.110404e-2, -0.4686e-4];
    static readonly double[] K1B = [1.25331414, 0.23498619, -0.365562e-1, 0.1504268e-1, -0.780353e-2, 0.325614e-2, -0.68245e-3];

    static double BesselJ0(double x)
    {
        if (x < 8) return Horner(J0A1, x * x) / Horner(J0A2, x * x);
        double xx = x - 0.785398164, y = 64 / (x * x);
        return Math.Sqrt(BesselW / x) * (Math.Cos(xx) * Horner(J0B1, y) - Math.Sin(xx) * Horner(J0B2, y) * 8 / x);
    }

    static double BesselJ1(double x)
    {
        double ax = Math.Abs(x);
        if (ax < 8) return x * Horner(J1A1, x * x) / Horner(J1A2, x * x);
        double xx = ax - 2.356194491, y = 64 / (x * x);
        double a = Math.Sqrt(BesselW / ax) * (Math.Cos(xx) * Horner(J1B1Excel, y) - Math.Sin(xx) * Horner(J1B2, y) * 8 / ax);
        return x < 0 ? -a : a;
    }

    static double BesselJ(double x, double n)
    {
        if (x < 0) return (n % 2 != 0 ? -1 : 1) * BesselJ(-x, n);
        if (n == 0) return BesselJ0(x);
        if (n == 1) return BesselJ1(x);
        if (x == 0) return 0;
        if (x > n) return BesselForward(x, n, BesselJ0(x), BesselJ1(x), -1);
        if (BesselUnderflows(x, n, 0)) return 0;
        if (n > MostBesselSteps) return double.NaN;
        // Miller's recurrence downwards, made to scale by J0 + 2(J2 + J4 + ...) = 1.
        double m = 2 * Math.Floor((n + Math.Floor(Math.Sqrt(40 * n))) / 2);
        bool jsum = false;
        double bjp = 0, sum = 0, bj = 1, ret = 0, tox = 2 / x;
        for (double j = m; j > 0; j--)
        {
            double bjm = j * tox * bj - bjp;
            bjp = bj;
            bj = bjm;
            if (Math.Abs(bj) > 1e10)
            {
                bj *= 1e-10;
                bjp *= 1e-10;
                ret *= 1e-10;
                sum *= 1e-10;
            }
            if (jsum) sum += bj;
            jsum = !jsum;
            if (j == n) ret = bjp;
        }
        return ret / (2 * sum - bj);
    }

    static double BesselY0(double x)
    {
        if (x < 8) return Horner(Y0A1, x * x) / Horner(Y0A2, x * x) + BesselW * BesselJ0(x) * Math.Log(x);
        double xx = x - 0.785398164, y = 64 / (x * x);
        return Math.Sqrt(BesselW / x) * (Math.Sin(xx) * Horner(J0B1, y) + Math.Cos(xx) * Horner(Y0B2, y) * 8 / x);
    }

    static double BesselY1(double x)
    {
        if (x < 8) return x * Horner(Y1A1, x * x) / Horner(Y1A2, x * x) + BesselW * (BesselJ1(x) * Math.Log(x) - 1 / x);
        double xx = x - 2.356194491, y = 64 / (x * x);
        return Math.Sqrt(BesselW / x) * (Math.Sin(xx) * Horner(J1B1, y) + Math.Cos(xx) * Horner(J1B2, y) * 8 / x);
    }

    static double BesselI0(double x)
    {
        double ax = Math.Abs(x);
        if (ax < 3.75) return Horner(I0A, x * x / (3.75 * 3.75));
        return Math.Exp(ax) / Math.Sqrt(ax) * Horner(I0B, 3.75 / ax);
    }

    static double BesselI1(double x)
    {
        double ax = Math.Abs(x);
        if (ax < 3.75) return x * Horner(I1A, x * x / (3.75 * 3.75));
        return (x < 0 ? -1 : 1) * Math.Exp(ax) * Horner(I1B, 3.75 / ax) / Math.Sqrt(ax);
    }

    static double BesselI(double x, double n)
    {
        if (n == 0) return BesselI0(x);
        if (n == 1) return BesselI1(x);
        double ax = Math.Abs(x);
        if (ax == 0) return 0;
        if (BesselUnderflows(ax, n, ax)) return 0;
        if (n > MostBesselSteps) return double.NaN;
        // Miller's recurrence downwards, made to scale by I0.
        double m = 2 * (n + Math.Floor(Math.Sqrt(40 * n)));
        double tox = 2 / ax, bip = 0, bi = 1, ret = 0;
        for (double j = m; j > 0; j--)
        {
            double bim = j * tox * bi + bip;
            bip = bi;
            bi = bim;
            if (Math.Abs(bi) > 1e10)
            {
                bi *= 1e-10;
                bip *= 1e-10;
                ret *= 1e-10;
            }
            if (j == n) ret = bip;
        }
        ret *= BesselI0(x) / bi;
        return x < 0 && n % 2 != 0 ? -ret : ret;
    }

    static double BesselK0(double x)
    {
        if (x <= 2) return -Math.Log(x / 2) * BesselI0(x) + Horner(K0A, x * x / 4);
        return Math.Exp(-x) / Math.Sqrt(x) * Horner(K0B, 2 / x);
    }

    static double BesselK1(double x)
    {
        if (x <= 2) return Math.Log(x / 2) * BesselI1(x) + 1 / x * Horner(K1A, x * x / 4);
        return Math.Exp(-x) / Math.Sqrt(x) * Horner(K1B, 2 / x);
    }

    /// <summary>A Bessel function of (x, order): the order is cut to a whole number, an order below 0 is #NUM!.</summary>
    static Fn Bessel(Func<double, bool> refused, Func<double, double, double> f) => ToolPak(2, Each(v =>
    {
        if (!ToolPakNum(v[0], out double x, out var e) || !ToolPakNum(v[1], out double n, out e)) return e;
        return refused(x) || n < 0 ? NUM : Real(f(x, Math.Truncate(n)));
    }));

    // ---- complex numbers, held as text ----

    /// <summary>A complex number and the letter its text ended in (none: '\0').</summary>
    internal readonly record struct Cx(double Re, double Im, char Unit);

    /// <summary>Where complex text splits into its real and imaginary parts: the last sign after the first character that is not an exponent's, or -1.</summary>
    static int SplitAt(ReadOnlySpan<char> s)
    {
        for (int i = s.Length - 1; i > 0; i--)
            if ((s[i] == '+' || s[i] == '-') && s[i - 1] != 'e' && s[i - 1] != 'E') return i;
        return -1;
    }

    /// <summary>
    /// A part of complex text as a number: 1 when it is one, 0 when it is none, -1 when it has digits that only the
    /// rules of a region could make a number (this engine reads a decimal point and no other form, and does not guess).
    /// </summary>
    static int PartNumber(ReadOnlySpan<char> t, out double n)
    {
        if (Value.TryParseNumber(t, out n)) return 1;
        if (t.IndexOfAnyInRange('0', '9') < 0 || Value.IsOutOfReach(t)) return 0;
        if (Region.Here is not { } region) return -1;
        // With the region known a part is read as arithmetic reads a text, but Excel takes no name of a month here, and a hyphen parts two numbers.
        var read = region.Read(t, out n);
        if (read == Region.Reading.None) return 0;
        foreach (char c in t) if (c == '-' || char.IsLetter(c)) return -1;
        return read is Region.Reading.Number or Region.Reading.Date ? 1 : -1;
    }

    /// <summary>The same for a part that may begin with spaces and a sign of its own: one, for "-+2-3i" is no complex number.</summary>
    static int FirstNumber(ReadOnlySpan<char> t, out double n)
    {
        t = t.TrimStart(' ');
        bool negative = false;
        if (t.Length > 0 && (t[0] == '+' || t[0] == '-'))
        {
            negative = t[0] == '-';
            t = t[1..];
            if (t.Length > 0 && t[0] is '+' or '-') { n = 0; return 0; }
        }
        int kind = PartNumber(t, out n);
        if (kind == 1 && negative) n = -n;
        return kind;
    }

    /// <summary>
    /// An argument as a complex number. A number is real, an empty cell 0, a logical value #VALUE!. Text is a real
    /// number, or complex text as Excel reads it: a, bi, a+bi or a-bi with i or j (i alone is 1i), spaces around it;
    /// anything else is #NUM!. In a+-bi b has a sign of its own, but a+-i is none: "1++i" and "1-+i" are #NUM!.
    /// </summary>
    internal static bool ToComplex(in Value v, out Cx z, out Value error)
    {
        z = default;
        error = default;
        if (v.IsError) { error = v; return false; }
        if (v.IsBoolean) { error = VALUE; return false; }
        if (v.IsEmpty) return true;
        if (v.IsNumber) { z = new Cx(v.Number, 0, '\0'); return true; }
        if (v.IsLong) { error = VALUE; return false; }
        string text = v.Text;
        var whole = text.AsSpan().Trim();
        double re = 0, im = 0;
        // No sign after the first character: a real number, if it is a number at all.
        if (!(whole.Length > 1 && whole[1..].IndexOfAny('+', '-') >= 0) && Value.TryParseNumber(text, out re) && Math.Abs(re) < 1e308)
        {
            z = new Cx(re + 0, 0, '\0');
            return true;
        }
        var s = text.AsSpan().Trim(' ');
        char unit = s.Length > 0 ? s[^1] : ' ';
        int first, second = 1;
        if (unit != 'i' && unit != 'j')
        {
            first = SplitAt(s) < 0 ? FirstNumber(s, out re) : 0;
            im = 0;
            unit = '\0';
        }
        else
        {
            var body = s[..^1];
            int at = SplitAt(body);
            // a+-b: the imaginary part's own sign follows the one that splits.
            if (at > 1 && (body[at - 1] == '+' || body[at - 1] == '-')) at--;
            re = 0;
            first = at < 0 ? 1 : FirstNumber(body[..at], out re);
            var coefficient = at < 0 ? body : body[(at + 1)..];
            double sign = at >= 0 && body[at] == '-' ? -1 : 1;
            if (coefficient.Length == 0 || at < 0 && coefficient is "+") im = 1;
            else if (at < 0 && coefficient is "-") im = -1;
            else second = at < 0 ? FirstNumber(coefficient, out im) : PartNumber(coefficient, out im);
            im *= sign;
        }
        if (first == 0 || second == 0) { error = NUM; return false; }
        if (first < 0 || second < 0)
        {
            // Out of Excel's reach ("1E309"), it is no complex number either.
            error = Value.NotANumber(v);
            if (error.Error == ErrorCode.Value) error = NUM;
            return false;
        }
        // -0 is 0: IMARGUMENT("-1-0i") is pi.
        z = new Cx(re + 0, im + 0, unit);
        return true;
    }

    /// <summary>The letter of a result: the arguments' own, i when none has one; '\0' when they mix i and j.</summary>
    static char UnitOf(IEnumerable<Cx> zs)
    {
        char unit = ' ';
        foreach (var z in zs)
        {
            if (z.Unit == '\0') continue;
            if (unit != ' ' && z.Unit != unit) return '\0';
            unit = z.Unit;
        }
        return unit == ' ' ? 'i' : unit;
    }

    /// <summary>The text of re + im i: each part to fifteen figures, in plain digits up to 21 characters. A part that overflows is #NUM!.</summary>
    static Value ComplexText(double re, double im, char unit)
    {
        Value r = Real(re), i = Real(im);
        if (r.IsError) return r;
        if (i.IsError) return i;
        double x = r.Number, y = i.Number;
        if (y == 0) return Value.Str(Value.NumberText(x, 21));
        string part = Value.NumberText(y, 21);
        string imaginary = part == "1" ? unit.ToString() : part == "-1" ? "-" + unit : part + unit;
        return Value.Str(x == 0 ? imaginary : Value.NumberText(x, 21) + (y > 0 ? "+" : "") + imaginary);
    }

    /// <summary>The numbers that the two parts stand for, held exactly.</summary>
    static (Written Re, Written Im) InFull(double re, double im) => (Written.Of(re), Written.Of(im));

    /// <summary>a / b, each part rounded once; nothing for b = 0.</summary>
    static (double Re, double Im)? ComplexDivide((Written Re, Written Im) a, (Written Re, Written Im) b)
    {
        Written size = b.Re * b.Re + b.Im * b.Im;
        return size.IsZero ? null : (Written.Ratio(a.Re * b.Re + a.Im * b.Im, size), Written.Ratio(a.Im * b.Re - a.Re * b.Im, size));
    }

    /// <summary>sinh and cosh through exp: they overflow at 710 as Excel's do, and sinh is exact near 0.</summary>
    static double Sh(double x) => (Base.expm1(x) - Base.expm1(-x)) / 2;
    static double Ch(double x) => (Math.Exp(x) + Math.Exp(-x)) / 2;
    static (double Re, double Im) ComplexSin(double x, double y) => (Math.Sin(x) * Ch(y), Math.Cos(x) * Sh(y));
    static (double Re, double Im) ComplexCos(double x, double y) => (Math.Cos(x) * Ch(y), -Math.Sin(x) * Sh(y));
    static (double Re, double Im) ComplexSinh(double x, double y) => (Math.Cos(y) * Sh(x), Math.Sin(y) * Ch(x));
    static (double Re, double Im) ComplexCosh(double x, double y) => (Math.Cos(y) * Ch(x), Math.Sin(y) * Sh(x));

    /// <summary>
    /// 1 / sin z from sin x, cos x and y. |sin z|² is sin² x + sinh² y: a sum, so no figures are lost near a pole, and
    /// the larger of the two is divided out first, so nothing underflows. Beyond |y| = 22 sinh and cosh are the same
    /// number. The other functions that divide are this one or the next with the arguments turned.
    /// </summary>
    static (double Re, double Im)? OverSine(double sin, double cos, double y)
    {
        if (Math.Abs(y) > 22)
        {
            double e = 2 * Math.Exp(-Math.Abs(y));
            return (Value.Kept(sin * e, sin), -Math.Sign(y) * Value.Kept(cos * e, cos));
        }
        double sh = Sh(y), m = Math.Max(Math.Abs(sin), Math.Abs(sh));
        if (m == 0) return null;
        double a = sin / m, b = sh / m, d = (a * a + b * b) * m;
        return (a * Ch(y) / d, -cos * b / d);
    }

    /// <summary>cos z / sin z from sin x, cos x and y, in the same way.</summary>
    static (double Re, double Im)? CosineOverSine(double sin, double cos, double y)
    {
        if (Math.Abs(y) > 22) return (Value.Kept(4 * sin * cos * Math.Exp(-2 * Math.Abs(y)), sin * cos), -Math.Sign(y));
        double sh = Sh(y), m = Math.Max(Math.Abs(sin), Math.Abs(sh));
        if (m == 0) return null;
        if (Math.Abs(y) > 1)
        {
            // Here the double angle loses nothing, and has fewer roundings.
            double twice = Ch(2 * y) - (cos - sin) * (cos + sin);
            return (2 * sin * cos / twice, -Sh(2 * y) / twice);
        }
        double a = sin / m, b = sh / m, d = (a * a + b * b) * m;
        return (a * cos / d, -b * Ch(y) / d);
    }

    /// <summary>tan z is -cot(z + pi/2).</summary>
    static (double Re, double Im)? ComplexTan(double x, double y) => CosineOverSine(Math.Cos(x), -Math.Sin(x), y) is { } w ? (-w.Re, -w.Im) : null;

    /// <summary>ln z. Near |z| = 1 the logarithm of the modulus is worked out from what |z|² has over 1, which is nothing for 0.6+0.8i.</summary>
    static (double Re, double Im)? ComplexLog(double x, double y)
    {
        if (x == 0 && y == 0) return null;
        // A real number is taken as LN takes it: as the double it is.
        double size = double.Hypot(x, y), over = 1;
        if (y != 0 && size is > 0.7 and < 1.3)
        {
            var (re, im) = InFull(x, y);
            over = (re * re + im * im - Written.One).Rounded();
        }
        return (Math.Abs(over) < 0.5 ? Base.log1p(over) / 2 : Math.Log(size), Angle(y, x));
    }

    /// <summary>The angle of a complex number, which is 0 only on the axis (Value.Kept).</summary>
    static double Angle(double y, double x) => Value.Kept(Math.Atan2(y, x), y);

    /// <summary>The square root with its real part not below 0: each part from a sum, so sqrt(-1) is i.</summary>
    static (double Re, double Im) ComplexSqrt(double x, double y)
    {
        if (x == 0 && y == 0) return (0, 0);
        // Tiny and huge parts are brought to the middle of the range first, by a power of 4.
        double size = Math.Max(Math.Abs(x), Math.Abs(y)), scale = size < 1e-290 ? Math.ScaleB(1, -200) : size > 1e290 ? Math.ScaleB(1, 40) : 1;
        double beside = Math.Abs(y);
        (x, y) = (x / scale, Value.Kept(y / scale, y));
        double t = Math.Sqrt((Math.Abs(x) + double.Hypot(x, y)) / 2), u = Value.Kept(Math.Abs(y) / (2 * t), beside), root = Math.Sqrt(scale);
        return x >= 0 ? (t * root, (y < 0 ? -u : u) * root) : (u * root, (y < 0 ? -t : t) * root);
    }

    /// <summary>
    /// z^n. A whole power is multiplied out by squaring, and nothing is rounded on the way, as long as the numbers do not become too
    /// long (up to the 1,024th they do not). Any other power goes by the modulus and the angle in half turns, whose sine and cosine are
    /// exact at the quarters. The error of both grows with the power, and a part that is next to nothing beside the other may be all
    /// error: such answers are for viewing only.
    /// </summary>
    static (double Re, double Im)? ComplexPower(double x, double y, double n)
    {
        if (y == 0 && (x > 0 || n == Math.Truncate(n))) return (Value.Kept(Math.Pow(x, n), 1), 0);
        if (n == Math.Truncate(n) && Math.Abs(n) <= int.MaxValue)
        {
            (Written Re, Written Im) power = (Written.One, default), square = InFull(x, y);
            bool all = true;
            for (int k = (int)Math.Abs(n); all; )
            {
                if ((k & 1) != 0) all = Written.Multiply(ref power, square);
                if ((k >>= 1) == 0) break;
                all &= Written.Multiply(ref square, square);
            }
            if (all) return n < 0 ? ComplexDivide((Written.One, default), power) : (power.Re.Rounded(), power.Im.Rounded());
        }
        double size = Math.Pow(double.Hypot(x, y), n), turns = double.Atan2Pi(y, x) * n, re = double.CosPi(turns), im = double.SinPi(turns);
        bool quarter = x == 0 || y == 0 || Math.Abs(x) == Math.Abs(y);
        if (Math.Abs(n) > 64 || !quarter && Math.Min(Math.Abs(re), Math.Abs(im)) < 1e-6) Value.Unsure++;
        return (Value.Kept(size * re, re), Value.Kept(size * im, im));
    }

    /// <summary>A function of one complex number that gives complex text; #NUM! where it has no value. <paramref name="limited"/> names the part Excel holds below 2^27: 1 the real part, 2 the imaginary.</summary>
    static Fn ComplexFn(Func<double, double, (double Re, double Im)?> f, int limited = 0) => ToolPak(1, Each(v =>
    {
        if (!ToComplex(v[0], out var z, out var e)) return e;
        if (limited != 0 && Math.Abs(limited == 1 ? z.Re : z.Im) >= LargestAngle)
        {
            // Of an angle beyond that nothing is known; far enough from the axis the answer does not turn on it (or is too large).
            if (Math.Abs(limited == 1 ? z.Im : z.Re) < 800) return NUM;
            z = limited == 1 ? z with { Re = 1 } : z with { Im = 1 };
        }
        var w = f(z.Re, z.Im);
        return w == null ? NUM : ComplexText(w.Value.Re, w.Value.Im, z.Unit == '\0' ? 'i' : z.Unit);
    }));

    /// <summary>A function of one complex number that gives a number.</summary>
    static Fn ComplexPart(Func<Cx, Value> f) => ToolPak(1, Each(v => ToComplex(v[0], out var z, out var e) ? f(z) : e));

    /// <summary>An operation on two complex numbers; letters that differ are #NUM!.</summary>
    static Fn ComplexPair(Func<Cx, Cx, (double Re, double Im)?> f) => ToolPak(2, Each(v =>
    {
        if (!ToComplex(v[0], out var a, out var e) || !ToComplex(v[1], out var b, out e)) return e;
        char unit = UnitOf([a, b]);
        if (unit == '\0') return NUM;
        var w = f(a, b);
        return w == null ? NUM : ComplexText(w.Value.Re, w.Value.Im, unit);
    }));

    /// <summary>
    /// A function of all the complex numbers of its arguments and ranges, in order; empty cells count as 0. An error
    /// or text that is no complex number ends it; letters that differ are #VALUE!.
    /// </summary>
    static Fn ComplexOverAll(Func<List<Cx>, char, Value> f) => ToolPak(1, (ctx, call) =>
    {
        // The arguments in their order: the first that is no complex number, or holds an error, is the answer. Among
        // the cells of a range an error comes before text that is no complex number.
        var values = new List<Value>();
        foreach (Node arg in call.Args)
        {
            long cells = arg.TryArea(ctx, out var area) && !ctx.Blocked ? (long)area.Rows * area.Cols : 0;
            var list = CellsOf(ctx, arg, out Value one, out _);
            if (ctx.Blocked) return Value.Empty;
            if (list == null)
            {
                if (!ToComplex(one, out _, out var none)) return none;
                values.Add(one);
                continue;
            }
            for (int i = 0; i < list.Count; i++)
            {
                Value v = list.Get(i);
                if (v.IsError) return v;
                values.Add(v);
            }
            for (int i = 0; i < list.Count; i++)
                if (!ToComplex(list.Get(i), out _, out var none)) return none;
            // The empty cells beyond the part of the sheet in use count once: in a sum or a product they act alike.
            if (cells > list.Count) values.Add(Value.Empty);
        }
        var zs = new List<Cx>(values.Count);
        foreach (Value v in values)
        {
            if (!ToComplex(v, out var z, out var e)) return e;
            zs.Add(z);
        }
        char unit = UnitOf(zs);
        return unit == '\0' ? VALUE : f(zs, unit);
    }, refused: 0, list: true);

    // ---- CONVERT ----

    const double Inch = 0.0254, Foot = 0.3048, PoundForce = 4.4482216152605, Teaspoon = 4.92892159375e-6, LightYear = 9460730472580800, Mile = 1609.344, NauticalMile = 1852;
    const double PicaPoint = Inch / 72;

    sealed record Unit(string Quantity, int PrefixPower, double Factor);

    /// <summary>Excel's units by their symbols; a prefix power of 0 means the unit takes no prefix.</summary>
    static readonly Dictionary<string, Unit> Units = MakeUnits();

    static Dictionary<string, Unit> MakeUnits()
    {
        var units = new Dictionary<string, Unit>(StringComparer.Ordinal);
        void Add(string quantity, int power, double factor, params string[] symbols)
        {
            foreach (string symbol in symbols) units[symbol] = new Unit(quantity, power, factor);
        }
        Add("mass", 1, 1, "g");
        Add("mass", 0, PoundForce / Foot * 1000, "sg");
        Add("mass", 0, 453.59237, "lbm");
        Add("mass", 1, 1.660538782e-24, "u");
        Add("mass", 0, 28.349523125, "ozm");
        Add("mass", 0, 0.06479891, "grain");
        Add("mass", 0, 45359.237, "cwt", "shweight");
        Add("mass", 0, 50802.34544, "uk_cwt", "lcwt", "hweight");
        Add("mass", 0, 6350.29318, "stone");
        Add("mass", 0, 907184.74, "ton");
        Add("mass", 0, 1016046.9088, "uk_ton", "LTON", "brton");
        Add("length", 1, 1, "m");
        Add("length", 0, Mile, "mi");
        Add("length", 0, NauticalMile, "Nmi");
        Add("length", 0, Inch, "in");
        Add("length", 0, Foot, "ft");
        Add("length", 0, 0.9144, "yd");
        Add("length", 1, 1e-10, "ang");
        Add("length", 0, 1.143, "ell");
        Add("length", 1, LightYear, "ly");
        Add("length", 1, 30856775812815532, "parsec", "pc");
        Add("length", 0, PicaPoint, "Picapt", "Pica");
        Add("length", 0, Inch / 6, "pica");
        Add("length", 0, 5280.0 * 1200 / 3937, "survey_mi");
        Add("time", 0, 31557600, "yr");
        Add("time", 0, 86400, "day", "d");
        Add("time", 0, 3600, "hr");
        Add("time", 0, 60, "mn", "min");
        Add("time", 1, 1, "sec", "s");
        Add("pressure", 1, 1, "Pa", "p");
        Add("pressure", 1, 101325, "atm", "at");
        Add("pressure", 1, 133.322, "mmHg");
        Add("pressure", 0, PoundForce / (Inch * Inch), "psi");
        Add("pressure", 0, 101325.0 / 760, "Torr");
        Add("force", 1, 1, "N");
        Add("force", 1, 1e-5, "dyn", "dy");
        Add("force", 0, PoundForce, "lbf");
        Add("force", 1, 0.00980665, "pond");
        Add("energy", 1, 1, "J");
        Add("energy", 1, 1e-7, "e");
        Add("energy", 1, 4.184, "c");
        Add("energy", 1, 4.1868, "cal");
        Add("energy", 1, 1.602176487e-19, "eV", "ev");
        Add("energy", 0, 550 * PoundForce * Foot * 3600, "HPh", "hh");
        Add("energy", 1, 3600, "Wh", "wh");
        Add("energy", 0, PoundForce * Foot, "flb");
        Add("energy", 0, 1055.05585262, "BTU", "btu");
        Add("power", 0, 550 * PoundForce * Foot, "HP", "h");
        Add("power", 0, 735.49875, "PS");
        Add("power", 1, 1, "W", "w");
        Add("magnetism", 1, 1, "T");
        Add("magnetism", 1, 1e-4, "ga");
        Add("volume", 0, Teaspoon, "tsp");
        Add("volume", 0, 5e-6, "tspm");
        Add("volume", 0, Teaspoon * 3, "tbs");
        Add("volume", 0, Teaspoon * 6, "oz");
        Add("volume", 0, Teaspoon * 48, "cup");
        Add("volume", 0, Teaspoon * 96, "pt", "us_pt");
        // Excel takes a prefix on the U.K. pint: CONVERT(1,"kuk_pt","l") is 568.26125.
        Add("volume", 1, 0.00056826125, "uk_pt");
        Add("volume", 0, Teaspoon * 192, "qt");
        Add("volume", 0, 0.0011365225, "uk_qt");
        Add("volume", 0, Teaspoon * 768, "gal");
        Add("volume", 0, 0.00454609, "uk_gal");
        Add("volume", 1, 0.001, "l", "L", "lt");
        Add("volume", 3, 1e-30, "ang3", "ang^3");
        Add("volume", 0, 0.158987294928, "barrel");
        Add("volume", 0, 0.03523907016688, "bushel");
        Add("volume", 0, Math.Pow(Foot, 3), "ft3", "ft^3");
        Add("volume", 0, Math.Pow(Inch, 3), "in3", "in^3");
        Add("volume", 0, Math.Pow(LightYear, 3), "ly3", "ly^3");
        Add("volume", 3, 1, "m3", "m^3");
        Add("volume", 0, Math.Pow(Mile, 3), "mi3", "mi^3");
        Add("volume", 0, Math.Pow(0.9144, 3), "yd3", "yd^3");
        Add("volume", 0, Math.Pow(NauticalMile, 3), "Nmi3", "Nmi^3");
        Add("volume", 0, Math.Pow(PicaPoint, 3), "Picapt3", "Picapt^3", "Pica3", "Pica^3");
        Add("volume", 0, 100 * Math.Pow(Foot, 3), "GRT", "regton");
        Add("volume", 0, 40 * Math.Pow(Foot, 3), "MTON");
        Add("area", 0, 4046.8564224, "uk_acre");
        Add("area", 0, 160 * Math.Pow(5280.0 * 1200 / 3937 / 320, 2), "us_acre");
        Add("area", 2, 1e-20, "ang2", "ang^2");
        Add("area", 1, 100, "ar");
        Add("area", 0, Math.Pow(Foot, 2), "ft2", "ft^2");
        Add("area", 0, 10000, "ha");
        Add("area", 0, Math.Pow(Inch, 2), "in2", "in^2");
        Add("area", 0, Math.Pow(LightYear, 2), "ly2", "ly^2");
        Add("area", 2, 1, "m2", "m^2");
        Add("area", 0, 2500, "Morgen");
        Add("area", 0, Math.Pow(Mile, 2), "mi2", "mi^2");
        Add("area", 0, Math.Pow(NauticalMile, 2), "Nmi2", "Nmi^2");
        Add("area", 0, Math.Pow(PicaPoint, 2), "Picapt2", "Pica2", "Pica^2", "Picapt^2");
        Add("area", 0, Math.Pow(0.9144, 2), "yd2", "yd^2");
        Add("information", 1, 1, "bit");
        Add("information", 1, 8, "byte");
        Add("speed", 0, 6080 * Foot / 3600, "admkn");
        Add("speed", 0, NauticalMile / 3600, "kn");
        Add("speed", 1, 1.0 / 3600, "m/h", "m/hr");
        Add("speed", 1, 1, "m/s", "m/sec");
        // Excel takes a prefix on miles an hour: CONVERT(1,"kmph","m/s") is 447.04.
        Add("speed", 1, 0.44704, "mph");
        // Temperatures: the factor is not used.
        Add("temperature", 1, 1, "K", "kel");
        Add("temperature", 0, 1, "C", "cel", "F", "fah", "Rank", "Reau");
        return units;
    }

    static readonly Dictionary<string, double> DecimalPrefixes = new(StringComparer.Ordinal)
    {
        ["Y"] = 1e24, ["Z"] = 1e21, ["E"] = 1e18, ["P"] = 1e15, ["T"] = 1e12, ["G"] = 1e9, ["M"] = 1e6, ["k"] = 1e3, ["h"] = 1e2, ["da"] = 1e1, ["e"] = 1e1,
        ["d"] = 1e-1, ["c"] = 1e-2, ["m"] = 1e-3, ["u"] = 1e-6, ["n"] = 1e-9, ["p"] = 1e-12, ["f"] = 1e-15, ["a"] = 1e-18, ["z"] = 1e-21, ["y"] = 1e-24,
    };

    static readonly Dictionary<string, double> BinaryPrefixes = new(StringComparer.Ordinal)
    {
        ["Yi"] = Math.ScaleB(1, 80), ["Zi"] = Math.ScaleB(1, 70), ["Ei"] = Math.ScaleB(1, 60), ["Pi"] = Math.ScaleB(1, 50),
        ["Ti"] = Math.ScaleB(1, 40), ["Gi"] = Math.ScaleB(1, 30), ["Mi"] = Math.ScaleB(1, 20), ["ki"] = Math.ScaleB(1, 10),
    };

    /// <summary>A unit by its symbol, exactly or after a binary or a decimal prefix (da before d).</summary>
    static bool FindUnit(string text, out Unit unit, out string symbol, out double scale)
    {
        symbol = text;
        scale = 1;
        if (Units.TryGetValue(text, out unit!)) return true;
        if (text.Length > 2 && BinaryPrefixes.TryGetValue(text[..2], out double binary) && Units.TryGetValue(text[2..], out unit!) && unit.Quantity == "information")
        {
            symbol = text[2..];
            scale = binary;
            return true;
        }
        foreach (int length in (int[])[2, 1])
        {
            if (text.Length <= length || !DecimalPrefixes.TryGetValue(text[..length], out double multiple) || !Units.TryGetValue(text[length..], out unit!) || unit.PrefixPower == 0) continue;
            symbol = text[length..];
            scale = Math.Pow(multiple, unit.PrefixPower);
            return true;
        }
        return false;
    }

    static string Temperature(string symbol) => symbol switch { "kel" => "K", "cel" => "C", "fah" => "F", _ => symbol };

    // Excel's own steps by way of kelvins, which leave a trace of what is nothing: a saved result is compared with them (Looked).
    static double ToKelvin(string symbol, double x) => symbol switch
    {
        "C" => x + 273.15,
        "F" => (x - 32) * 5 / 9 + 273.15,
        "Rank" => x * 5 / 9,
        "Reau" => x * 5 / 4 + 273.15,
        _ => x,
    };

    static double FromKelvin(string symbol, double k) => symbol switch
    {
        "C" => k - 273.15,
        "F" => (k - 273.15) * 9 / 5 + 32,
        "Rank" => k * 9 / 5,
        "Reau" => (k - 273.15) * 4 / 5,
        _ => k,
    };

    /// <summary>A scale's degrees above absolute nothing: so many of them there at its own 0, and their share of a kelvin as a fraction.</summary>
    static (Written Zero, int Over, int Under) Scale(string symbol) => symbol switch
    {
        "C" => (Written.Of(273.15), 1, 1),
        "F" => (Written.Of(459.67), 5, 9),
        "Rank" => (default, 5, 9),
        "Reau" => (Written.Of(218.52), 5, 4),
        _ => (default, 1, 1),
    };

    /// <summary>
    /// A temperature on another scale, from the number as it is written and rounded once. Near absolute nothing and where a scale has its own
    /// 0 the parts nearly cancel out: -218.52 degrees of Réaumur are 0 kelvins, of which steps in doubles leave -5.7E-14 (Written.Left).
    /// </summary>
    static Value OnScale(double x, string from, double scaleFrom, string to, double scaleTo)
    {
        if (!double.IsFinite(x * scaleFrom)) return NUM;
        var (zero, over, under) = Scale(from);
        var (other, otherOver, otherUnder) = Scale(to);
        Written degrees = Written.Of(x) * Written.Of(scaleFrom), by = Written.Of(over * otherUnder), share = Written.Of(under * otherOver), one = share * Written.Of(scaleTo);
        double size = (Math.Abs(degrees.Rounded()) + zero.Rounded()) * over * otherUnder / (under * otherOver) + other.Rounded();
        double exact = Written.Left(Written.Ratio((degrees + zero) * by - other * share, one), size / scaleTo / (1L << 53), [x]);
        return Looked(exact, FromKelvin(to, ToKelvin(from, x * scaleFrom)) / scaleTo, lost: false);
    }

    static void RegisterEngineering()
    {
        (string Name, int Radix)[] radixes = [("BIN", 2), ("OCT", 8), ("DEC", 10), ("HEX", 16)];
        foreach (var (from, radixFrom) in radixes)
            foreach (var (to, radixTo) in radixes)
            {
                if (from == to) continue;
                string name = from + "2" + to;
                if (from == "DEC")
                    Reg(name, 1, 2, ToolPak(1, EachOf((v, call) =>
                    {
                        if (!Atp("xj", v, call, out var a, out var e, first: 1, check: PlacesRead)) return e;
                        return WriteRadix(Math.Truncate(a[0]), radixTo, a[1]);
                    })));
                else if (to == "DEC")
                    Reg(name, 1, 1, ToolPak(1, Each(v => ReadRadix(v[0], radixFrom, out double n, out var e) ? Value.Num(n) : e)));
                else
                    Reg(name, 1, 2, ToolPak(1, EachOf((v, call) =>
                    {
                        if (!Atp("vj", v, call, out var a, out var e, first: 1, check: PlacesRead)) return e;
                        return ReadRadix(v[0], radixFrom, out double n, out e) ? WriteRadix(n, radixTo, a[1]) : e;
                    })));
            }

        Reg("BESSELI", 2, 2, Bessel(_ => false, BesselI));
        Reg("BESSELJ", 2, 2, Bessel(x => Math.Abs(x) > LargestAngle, BesselJ));
        Reg("BESSELK", 2, 2, Bessel(x => x <= 0, (x, n) => BesselForward(x, n, BesselK0(x), BesselK1(x), 1)));
        Reg("BESSELY", 2, 2, Bessel(x => x <= 0 || x > LargestAngle, (x, n) => BesselForward(x, n, BesselY0(x), BesselY1(x), -1)));

        // Excel reads the letter first: one that is not i, j or nothing is #VALUE!, whatever the parts are.
        Reg("COMPLEX", 2, 3, ToolPak(2, EachOf((v, call) =>
        {
            char unit = 'i';
            if (!Omitted(v, call, 2))
            {
                Value letter = v[2];
                if (letter.IsError) return letter;
                if (!(letter.IsEmpty || (letter.IsText && letter.Text is "" or "i" or "j"))) return VALUE;
                if (letter.IsText && letter.Text == "j") unit = 'j';
            }
            return Atp("xx", v, call, out var a, out var e) ? ComplexText(a[0], a[1], unit) : e;
        }, full: 1 << 2)));
        Reg("IMABS", 1, 1, ComplexPart(z => Real(double.Hypot(z.Re, z.Im))));
        Reg("IMAGINARY", 1, 1, ComplexPart(z => Real(z.Im)));
        Reg("IMARGUMENT", 1, 1, ComplexPart(z => z.Re == 0 && z.Im == 0 ? DIV0 : Real(Angle(z.Im, z.Re))));
        Reg("IMREAL", 1, 1, ComplexPart(z => Real(z.Re)));
        Reg("IMCONJUGATE", 1, 1, ComplexFn((x, y) => (x, -y)));
        Reg("IMCOS", 1, 1, ComplexFn((x, y) => ComplexCos(x, y), 1));
        Reg("IMCOSH", 1, 1, ComplexFn((x, y) => ComplexCosh(x, y), 2));
        Reg("IMCOT", 1, 1, ComplexFn((x, y) => CosineOverSine(Math.Sin(x), Math.Cos(x), y), 1));
        Reg("IMCSC", 1, 1, ComplexFn((x, y) => OverSine(Math.Sin(x), Math.Cos(x), y), 1));
        // csch z is i csc(iz), and sech z is sec(iz).
        Reg("IMCSCH", 1, 1, ComplexFn((x, y) => OverSine(-Math.Sin(y), Math.Cos(y), x) is { } w ? (-w.Im, w.Re) : null, 2));
        Reg("IMDIV", 2, 2, ComplexPair((a, b) => ComplexDivide(InFull(a.Re, a.Im), InFull(b.Re, b.Im))));
        Reg("IMEXP", 1, 1, ComplexFn((x, y) => (Value.Kept(Math.Exp(x) * Math.Cos(y), Math.Cos(y)), Value.Kept(Math.Exp(x) * Math.Sin(y), Math.Sin(y))), 2));
        Reg("IMLN", 1, 1, ComplexFn(ComplexLog));
        foreach (var (name, of) in (ReadOnlySpan<(string, double)>)[("IMLOG10", Math.Log(10)), ("IMLOG2", Math.Log(2))])
            Reg(name, 1, 1, ComplexFn((x, y) => ComplexLog(x, y) is { } w ? (Value.Kept(w.Re / of, w.Re), Value.Kept(w.Im / of, w.Im)) : null));
        Reg("IMPOWER", 2, 2, ToolPak(2, Each(v =>
        {
            if (!ToComplex(v[0], out var z, out var e) || !ToolPakNum(v[1], out double n, out e)) return e;
            char unit = z.Unit == '\0' ? 'i' : z.Unit;
            if (z.Re == 0 && z.Im == 0) return n > 0 ? Value.Str("0") : NUM;
            // Excel's sine and cosine take angles up to here only: "-1" has no power above 42,722,829.
            if (Math.Abs(double.Atan2(z.Im, z.Re) * n) >= 134217727) return NUM;
            if (n < 0 && Math.Pow(double.Hypot(z.Re, z.Im), -n) < 2.2250738585072014E-308) return NUM;
            return ComplexPower(z.Re, z.Im, n) is { } w ? ComplexText(w.Re, w.Im, unit) : NUM;
        })));
        Reg("IMPRODUCT", 1, Any, ComplexOverAll((zs, unit) =>
        {
            (Written Re, Written Im) product = (Written.One, default);
            bool all = true;
            foreach (var z in zs) if (!(all = Written.Multiply(ref product, InFull(z.Re, z.Im)))) break;
            double re = 1, im = 0;
            if (all) (re, im) = (product.Re.Rounded(), product.Im.Rounded());
            else
            {
                // Too many numbers to be multiplied out: for viewing only, as Excel works them out.
                Value.Unsure++;
                foreach (var z in zs) (re, im) = (re * z.Re - im * z.Im, re * z.Im + im * z.Re);
            }
            // Excel: a product that overflows is #VALUE!.
            return double.IsFinite(re) && double.IsFinite(im) ? ComplexText(re, im, unit) : VALUE;
        }));
        // sec z is csc(z + pi/2).
        Reg("IMSEC", 1, 1, ComplexFn((x, y) => OverSine(Math.Cos(x), -Math.Sin(x), y), 1));
        Reg("IMSECH", 1, 1, ComplexFn((x, y) => OverSine(Math.Cos(y), Math.Sin(y), x), 2));
        Reg("IMSIN", 1, 1, ComplexFn((x, y) => ComplexSin(x, y), 1));
        Reg("IMSINH", 1, 1, ComplexFn((x, y) => ComplexSinh(x, y), 2));
        Reg("IMSQRT", 1, 1, ComplexFn((x, y) => ComplexSqrt(x, y)));
        Reg("IMSUB", 2, 2, ComplexPair((a, b) => (a.Re - b.Re, a.Im - b.Im)));
        Reg("IMSUM", 1, Any, ComplexOverAll((zs, unit) =>
        {
            var re = new DoubleList();
            var im = new DoubleList();
            foreach (var z in zs) { re.Add(z.Re); im.Add(z.Im); }
            return ComplexText(PartTotal(re.ToArray()), PartTotal(im.ToArray()), unit);
        }));
        Reg("IMTAN", 1, 1, ComplexFn(ComplexTan, 1));

        foreach (string name in (string[])["COMPLEX", "IMCONJUGATE", "IMCOS", "IMCOSH", "IMCOT", "IMCSC", "IMCSCH", "IMDIV", "IMEXP", "IMLN", "IMLOG10", "IMLOG2", "IMPOWER",
            "IMPRODUCT", "IMSEC", "IMSECH", "IMSIN", "IMSINH", "IMSQRT", "IMSUB", "IMSUM", "IMTAN"])
            table[name].ComplexText = true;

        // A logical value for a unit is #VALUE!; a unit that is not text, not known, or of another kind of quantity is #N/A.
        Reg("CONVERT", 3, 3, ToolPak(3, Each(v =>
        {
            if (!ToolPakNum(v[0], out double x, out var e)) return e;
            if (v[1].IsError) return v[1];
            if (v[2].IsError) return v[2];
            if (v[1].IsBoolean || v[2].IsBoolean) return VALUE;
            if (!v[1].IsText || !v[2].IsText) return NA;
            if (!FindUnit(v[1].Text, out var from, out string symbolFrom, out double scaleFrom) || !FindUnit(v[2].Text, out var to, out string symbolTo, out double scaleTo)
                || from.Quantity != to.Quantity) return NA;
            if (from.Quantity == "temperature")
            {
                // Excel leaves the prefix of a kelvin out of account beside Rank and Reau: CONVERT(68,"Reau","mK") is 358.15
                // there and 358150 here. The right number is shown, and is for viewing only.
                string one = Temperature(symbolFrom), other = Temperature(symbolTo);
                if ((scaleFrom != 1 || scaleTo != 1) && (one is "Rank" or "Reau" || other is "Rank" or "Reau")) Value.Unsure++;
                return OnScale(x, one, scaleFrom, other, scaleTo);
            }
            return Times(x * from.Factor * scaleFrom / (to.Factor * scaleTo), [x, from.Factor, scaleFrom], to.Factor * scaleTo);
        })));
    }
}
