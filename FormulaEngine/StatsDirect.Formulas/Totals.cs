#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace StatsDirect.Formulas;

/// <summary>
/// Numbers, or products of numbers, added one after another as Excel adds them, and beside that sum what each addition rounds away.
/// From the two together the exact total, rounded once, is nearly always known for certain (Added.Quick).
/// </summary>
internal struct Running
{
    /// <summary>The sum as it stands after each addition has been rounded: Excel's.</summary>
    public double Sum;
    /// <summary>What the additions rounded away, and the same without signs. Where nothing was, Sum is exact.</summary>
    public double Low, Off;
    /// <summary>What Low may be out by for another reason than its own additions.</summary>
    public double Beside;
    /// <summary>The numbers added up without their signs.</summary>
    public double Size;
    public long Count;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(double x)
    {
        double t = Sum + x, z = t - Sum, left = (Sum - (t - z)) + (x - z);
        Low += left; Off += Math.Abs(left);
        Size += Math.Abs(x);
        Sum = t;
        Count++;
    }

    /// <summary>x times y, rounded as Excel rounds it. What that rounds away is kept too.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void AddProduct(double x, double y)
    {
        double p = x * y, left = Math.FusedMultiplyAdd(x, y, -p);
        // Next to the smallest number a double holds, what a product rounds away is no longer a double.
        if (Math.Abs(p) < Vanishing && x != 0 && y != 0) left = double.NaN;
        Low += left; Off += Math.Abs(left);
        Add(p);
    }

    /// <summary>A number of 32 figures that may be out by its last few.</summary>
    public void Add(Wide x)
    {
        Low += x.Lo; Off += Math.Abs(x.Lo);
        Beside += Math.Abs(x.Hi) * LastOfWide;
        Add(x.Hi);
    }

    /// <summary>2^-960: above it the product of two doubles and what it rounds away are both doubles.</summary>
    public const double Vanishing = 1.0261342003245941E-289;
    /// <summary>2^-100: more than a few steps of Wide are ever out by.</summary>
    const double LastOfWide = 1.0 / (1L << 50) / (1L << 50);
}

/// <summary>Takes numbers and products of numbers to add them up. What is told to one can be told to another.</summary>
internal abstract class Tally
{
    public abstract void Number(double x);
    public abstract void Product(double x, double y);
    public abstract void Product(ReadOnlySpan<double> factors);
}

/// <summary>
/// The exact total of doubles and of products of doubles: one long whole number in units of 2^-2176, in digits of 32 binary figures,
/// long enough for the product of any two doubles (Kulisch's accumulator). It is rounded once, when it is asked for, so it does not
/// depend on the order in which the numbers came.
/// </summary>
internal sealed class ExactTotal : Tally
{
    const int Unit = -2176, Length = 136;
    readonly long[] digits = new long[Length];
    int added;
    /// <summary>Products of three numbers and more, in units of 2^restUnit: they may lie outside the digits.</summary>
    BigInteger rest;
    int restUnit;

    /// <summary>
    /// How far the total may lie from the one that is meant, if each number is the double nearest to what is meant. A whole number up to
    /// 2^53 is itself, and so is a larger one that a double holds as it is written (1E16).
    /// </summary>
    public double Doubt { get; private set; }

    internal static double HalfStep(double x)
    {
        double size = Math.Abs(x);
        return size == Math.Floor(size) && (size < WrittenTotal.WholeNumbersEnd || WrittenTotal.IsAsWritten(size)) ? 0 : (Math.BitIncrement(size) - size) / 2;
    }

    static ulong Whole(double x, out int power)
    {
        ulong bits = BitConverter.DoubleToUInt64Bits(x), whole = bits & ((1UL << 52) - 1);
        power = (int)(bits >> 52) & 0x7FF;
        if (power == 0) power = 1; else whole |= 1UL << 52;
        power -= 1075;
        return whole;
    }

    void Put(ulong high, ulong low, int power, bool negative)
    {
        int at = power - Unit, i = at >> 5, by = at & 31;
        ulong a = (ulong)(uint)low << by, b = (low >> 32) << by, c = (ulong)(uint)high << by, d = (high >> 32) << by;
        long d0 = (uint)a, d1 = (long)((a >> 32) + (uint)b), d2 = (long)((b >> 32) + (uint)c), d3 = (long)((c >> 32) + (uint)d), d4 = (long)(d >> 32);
        var to = digits.AsSpan(i, 5);
        if (negative) { to[0] -= d0; to[1] -= d1; to[2] -= d2; to[3] -= d3; to[4] -= d4; }
        else { to[0] += d0; to[1] += d1; to[2] += d2; to[3] += d3; to[4] += d4; }
        if (++added == 1 << 28) Carry();
    }

    public override void Number(double x)
    {
        if (x == 0) return;
        Doubt += HalfStep(x);
        Put(0, Whole(x, out int power), power, x < 0);
    }

    public override void Product(double x, double y)
    {
        if (x == 0 || y == 0) return;
        Doubt += Math.Abs(x) * HalfStep(y) + Math.Abs(y) * HalfStep(x);
        Add(x, y);
    }

    /// <summary>The product of two numbers, where nobody will ask for the doubt.</summary>
    public void Add(double x, double y)
    {
        ulong high = Math.BigMul(Whole(x, out int p), Whole(y, out int q), out ulong low);
        Put(high, low, p + q, x < 0 != y < 0);
    }

    /// <summary>Back to nothing.</summary>
    public void Clear()
    {
        Array.Clear(digits);
        (added, rest, restUnit, Doubt) = (0, BigInteger.Zero, 0, 0);
    }

    /// <summary>The total to the figures of Wide. It is spent afterwards.</summary>
    public Wide InFull()
    {
        double first = Rounded();
        if (!double.IsFinite(first)) return first;
        Add(-first, 1);
        return new(first, Rounded());
    }

    public override void Product(ReadOnlySpan<double> factors)
    {
        if (factors.Length == 1) { Number(factors[0]); return; }
        if (factors.Length == 2) { Product(factors[0], factors[1]); return; }
        BigInteger product = 1;
        int power = 0;
        foreach (double x in factors)
        {
            if (x == 0) return;
            product *= Whole(x, out int p);
            power += p;
            if (x < 0) product = -product;
        }
        Doubt += DoubtOf(factors);
        if (rest.IsZero) (rest, restUnit) = (product, power);
        else
        {
            if (power < restUnit) (rest, restUnit) = (rest << (restUnit - power), power);
            rest += product << (power - restUnit);
        }
    }

    /// <summary>How far a product may lie from the one that is meant.</summary>
    internal static double DoubtOf(ReadOnlySpan<double> factors)
    {
        double size = 1, share = 0;
        foreach (double x in factors)
        {
            if (x == 0) return 0;
            size *= Math.Abs(x);
            share += HalfStep(x) / Math.Abs(x);
        }
        return size * share;
    }

    /// <summary>Hands on what each digit holds beyond its 32 figures. The last one keeps the sign.</summary>
    void Carry()
    {
        long carry = 0;
        for (int i = 0; i < Length - 1; i++)
        {
            long v = digits[i] + carry;
            digits[i] = (uint)v;
            carry = v >> 32;
        }
        digits[Length - 1] += carry;
        added = 0;
    }

    /// <summary>The total divided by a whole number, rounded once: to the nearest double, of two as near to the even one.</summary>
    public double Rounded(long by = 1)
    {
        Carry();
        bool negative = digits[Length - 1] < 0;
        Span<uint> size = stackalloc uint[Length];
        long carry = negative ? 1 : 0;
        for (int i = 0; i < Length; i++)
        {
            long v = (negative ? ~digits[i] & 0xFFFFFFFF : digits[i]) + carry;
            size[i] = (uint)v;
            carry = v >> 32;
        }
        if (!rest.IsZero || by > uint.MaxValue)
        {
            var whole = new BigInteger(System.Runtime.InteropServices.MemoryMarshal.AsBytes(size), isUnsigned: true);
            if (negative) whole = -whole;
            int unit = rest.IsZero ? Unit : Math.Min(Unit, restUnit);
            return Exact.Ratio((whole << (Unit - unit)) + (rest.IsZero ? rest : rest << (restUnit - unit)), by, unit);
        }
        ulong over = 0;
        if (by != 1)
            for (int i = Length - 1; i >= 0; i--)
            {
                ulong v = over << 32 | size[i];
                size[i] = (uint)(v / (ulong)by);
                over = v % (ulong)by;
            }
        int top = Length - 1;
        while (top >= 0 && size[top] == 0) top--;
        if (top < 0 && over == 0) return 0;
        // The least there is stands for a total that is smaller, but not 0 (Value.Scaled).
        double least = negative ? -double.Epsilon : double.Epsilon;
        if (top < 2) return least;
        UInt128 head = (UInt128)size[top] << 64 | (ulong)size[top - 1] << 32 | size[top - 2];
        bool below = over != 0;
        for (int i = top - 3; i >= 0 && !below; i--) below = size[i] != 0;
        int power = 32 * (top - 2) + Unit, cut = Math.Max(128 - (int)UInt128.LeadingZeroCount(head) - 53, -1074 - power);
        if (cut >= 128) return least;
        UInt128 kept = head >> cut, left = head - (kept << cut), half = UInt128.One << (cut - 1);
        if (left > half || (left == half && (below || (kept & 1) != 0))) kept++;
        double value = Math.ScaleB((double)(ulong)kept, power + cut);
        return value == 0 ? least : negative ? -value : value;
    }
}

/// <summary>
/// How far a total may lie from the one that is meant (ExactTotal.Doubt), without the numbers that stand against each other: x and -x
/// cancel out for certain, whatever x is meant to be.
/// </summary>
internal sealed class UnpairedDoubt : Tally
{
    readonly Dictionary<(double, double), long> left = [];
    double rest;

    void Note(double a, double b, bool negative)
    {
        var key = a > b ? (a, b) : (b, a);
        left[key] = left.GetValueOrDefault(key) + (negative ? -1 : 1);
    }

    public override void Number(double x)
    {
        if (x != 0) Note(Math.Abs(x), 1, x < 0);
    }

    public override void Product(double x, double y)
    {
        if (x != 0 && y != 0) Note(Math.Abs(x), Math.Abs(y), x < 0 != y < 0);
    }

    public override void Product(ReadOnlySpan<double> factors)
    {
        if (factors.Length == 1) { Number(factors[0]); return; }
        if (factors.Length == 2) { Product(factors[0], factors[1]); return; }
        rest += ExactTotal.DoubtOf(factors);
    }

    public double Doubt
    {
        get
        {
            double doubt = rest;
            foreach (var ((a, b), times) in left) doubt += Math.Abs(times) * (a * ExactTotal.HalfStep(b) + b * ExactTotal.HalfStep(a));
            return doubt;
        }
    }
}

/// <summary>
/// The total of numbers as they are written: each read to fifteen figures, which is how Excel writes a number, and a whole number in
/// full, and added up in tenths, hundredths and so on, with nothing rounded. Where this gives 0, the numbers cancel out, whatever the
/// binary fractions nearest to them leave.
/// </summary>
internal sealed class WrittenTotal : Tally
{
    /// <summary>2^53: up to here a whole number is held to its last figure, and is read so.</summary>
    public const double WholeNumbersEnd = 9007199254740992;
    /// <summary>
    /// A number of up to thirteen figures is taken for one that somebody wrote, or that comes from such numbers and is out by its rounding,
    /// where it is asked how fine the numbers are (Least): of the numbers that arithmetic leaves, one in a hundred reads so by chance.
    /// </summary>
    const long LongFrom = 10000000000000;

    /// <summary>The total in units of 10^unit: in <c>near</c> while that holds it, and in <c>far</c> from then on.</summary>
    Int128 near;
    BigInteger far;
    int unit;
    bool isFar;

    /// <summary>
    /// Every number is the double nearest to its fifteen figures, or a whole number below 2^53. One that only comes near to a short number
    /// (0.1+0.2 to 0.3, 1+2^-52 to 1, 1E16+2 to 1E16) may be what it is.
    /// </summary>
    public bool AsWritten { get; private set; } = true;
    /// <summary>Every number is whole and below 2^63, as identity numbers are, and may well be exact.</summary>
    public bool AllWhole { get; private set; } = true;
    /// <summary>How many of the numbers are short, and the place of the last figure that any of these has; the sizes of the others.</summary>
    long shortOnes;
    int shortUnit;
    readonly DoubleList longOnes = new();

    static readonly Int128[] Tens = Powers();
    static Int128[] Powers()
    {
        var tens = new Int128[38];
        tens[0] = 1;
        for (int i = 1; i < tens.Length; i++) tens[i] = tens[i - 1] * 10;
        return tens;
    }

    /// <summary>The figures of a number above 0 without the zeros at their end: the number is figures × 10^power, as it is written.</summary>
    static long Read(double size, out int power)
    {
        if (size < WholeNumbersEnd && size == Math.Floor(size)) { power = 0; return (long)size; }
        double hundredths = Math.Round(size * 100);
        long figures;
        if (hundredths < 1e13 && hundredths / 100 == size) (figures, power) = ((long)hundredths, -2);
        else
        {
            Value.Figures15(size, out figures, out int exponent);
            power = exponent - 14;
        }
        while (figures % 10 == 0) { figures /= 10; power++; }
        return figures;
    }

    /// <summary>Whether a number above 0 is exactly its fifteen figures, or fewer: 1E16 is, and 1E23, which lies between two doubles, is not.</summary>
    public static bool IsAsWritten(double size)
    {
        long figures = Read(size, out int power);
        return power >= 0 && power <= 60 && figures * BigInteger.Pow(10, power) == new BigInteger(size);
    }

    /// <summary>Whether a number can be one that somebody wrote (AsWritten).</summary>
    public static bool Reads(double x)
    {
        double size = Math.Abs(x);
        if (size == 0 || (size < WholeNumbersEnd && size == Math.Floor(size))) return true;
        long figures = Read(size, out int power);
        return Value.Of15(figures, power) == size;
    }

    long Note(double x, out int power, out bool whole)
    {
        double size = Math.Abs(x);
        long figures = Read(size, out power);
        whole = size < WholeNumbersEnd && size == Math.Floor(size);
        if (!whole && Value.Of15(figures, power) != size) AsWritten = false;
        AllWhole &= size == Math.Floor(size) && size < 1UL << 63;
        return x < 0 ? -figures : figures;
    }

    static bool Below(Int128 x, int tens) => tens >= 0 && x < Tens[tens] && x > -Tens[tens];

    void Put(Int128 figures, int power)
    {
        if (!isFar)
        {
            if (near == 0) { (near, unit) = (figures, power); return; }
            if (power < unit && Below(near, 37 - (unit - power))) (near, unit) = (near * Tens[unit - power], power);
            if (power >= unit && Below(figures, 37 - (power - unit)) && Below(near, 37)) { near += figures * Tens[power - unit]; return; }
            (far, isFar) = ((BigInteger)near, true);
        }
        Put((BigInteger)figures, power);
    }

    void Put(BigInteger figures, int power)
    {
        if (!isFar) (far, isFar) = ((BigInteger)near, true);
        if (far.IsZero) { (far, unit) = (figures, power); return; }
        if (power < unit) (far, unit) = (far * BigInteger.Pow(10, unit - power), power);
        far += power == unit ? figures : figures * BigInteger.Pow(10, power - unit);
    }

    public override void Number(double x)
    {
        if (x == 0) return;
        long figures = Note(x, out int power, out bool whole);
        if (whole || Math.Abs(figures) < LongFrom) { shortOnes++; shortUnit = Math.Min(shortUnit, power); }
        else longOnes.Add(Math.Abs(x));
        Put(figures, power);
    }

    public override void Product(double x, double y)
    {
        if (x == 0 || y == 0) return;
        Int128 figures = (Int128)Note(x, out int p, out bool one) * Note(y, out int q, out bool two);
        Count(one && two, Math.Abs(x * y));
        Put(figures, p + q);
    }

    public override void Product(ReadOnlySpan<double> factors)
    {
        BigInteger product = 1;
        int power = 0;
        double size = 1;
        bool whole = true;
        foreach (double x in factors)
        {
            if (x == 0) return;
            product *= Note(x, out int p, out bool one);
            power += p;
            size *= Math.Abs(x);
            whole &= one;
        }
        Count(whole, size);
        Put(product, power);
    }

    void Count(bool whole, double size)
    {
        if (whole) shortOnes++; else longOnes.Add(size);
    }

    /// <summary>
    /// Two totals of these numbers are two answers from this difference on: a thousandth of the last place that the short ones have, or a
    /// millionth of the smallest of the others. A kind of number that makes up less than a twentieth of them is left out, and so is the
    /// smallest twentieth of the long ones, for a long number may be nothing but what other arithmetic rounded.
    /// </summary>
    public double Least()
    {
        long count = shortOnes + longOnes.Count;
        double least = shortOnes * 20 >= count ? Math.Pow(10, shortUnit) / 1024 : double.PositiveInfinity;
        if (longOnes.Count * 20L < count) return least;
        double[] sizes = longOnes.ToArray();
        Array.Sort(sizes);
        return Math.Min(least, sizes[sizes.Length / 20] / (1 << 20));
    }

    /// <summary>The total divided by a whole number, rounded once.</summary>
    public double Rounded(long by = 1)
    {
        BigInteger total = isFar ? far : near;
        return total.IsZero ? 0 : unit >= 0 ? Exact.Ratio(total * BigInteger.Pow(10, unit), by, 0) : Exact.Ratio(total, BigInteger.Pow(10, -unit) * by, 0);
    }
}

/// <summary>
/// The answer of a function that adds numbers or products of numbers: the exact total of the numbers as the cells hold them, rounded
/// once. It does not depend on their order, and nothing is lost of it where large ones cancel out: SUM(1E16,1,-1E16) is 1.
///
/// Excel adds one number after another and rounds each time, which gives 0 there. On a column of ordinary numbers the two differ in the
/// last figures at most. Where the total comes to no more than the numbers' own last figures, their exact total says nothing, and the
/// numbers as they are written decide: 0.1, 0.2 and -0.3 cancel out, although the nearest binary fractions leave 2.8E-17, so the answer
/// is 0. Where they are not numbers that somebody wrote (a third, the distances from a mean, 0.30000000000000004), nobody can tell what is
/// left from nothing: the answer is 0, for viewing only. So is that of whole numbers beyond 2^53 that are not as somebody writes them
/// (1E16+2), but their exact total is shown. None of this hangs on their order either, as Excel's own 0 does (Value.NearZero).
/// </summary>
internal readonly struct Added(double value, bool unsure = false, bool lost = false, double exact = 0)
{
    public readonly double Value = value;
    /// <summary>The exact total where the value is a 0 for viewing only.</summary>
    public readonly double Exact = exact;
    /// <summary>For viewing only: 0, though nothing shows that the numbers cancel out.</summary>
    public readonly bool Unsure = unsure;
    /// <summary>
    /// Excel's way of adding loses the answer: the two differ by more than shows in the numbers' own figures (WrittenTotal.Least). A saved
    /// result that is Excel's is then another answer, and not this one rounded otherwise. Known only when it is asked for.
    /// </summary>
    public readonly bool Lost = lost;

    /// <summary>2^-52: twice what one addition rounds away at most, as a share of what it gives.</summary>
    const double Step = 1.0 / (1L << 52);

    /// <summary>
    /// A total of up to sixteen times what the numbers may be out by, if each is the double nearest to what is meant, may be nothing: so far
    /// from it Excel gives 0 for the last of two numbers. Clear is that as a share of the numbers' sizes, with some to spare: 2^-48.
    /// </summary>
    const double InDoubt = 16, Clear = 1.0 / (1L << 48);

    /// <summary>
    /// The exact total rounded once, where what the additions rounded away tells it for certain and there is no question whether it is 0.
    /// False: it is to be worked out in full (Of). <paramref name="size"/>: the numbers added up without their signs, or more.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool Quick(double sum, double low, double off, double beside, long count, double size, out double total)
    {
        total = sum;
        if (off != 0 || beside != 0)
        {
            double t = sum + low, z = t - sum, left = (sum - (t - z)) + (low - z), last = Math.Abs(t);
            if (!(Math.Abs(left) + off * count * Step + beside < (last - Math.BitDecrement(last)) / 2)) return false;
            total = t;
        }
        return total == 0 || Math.Abs(total) > size * Clear;
    }

    public static bool Quick(in Running r, out double total) => Quick(r.Sum, r.Low, r.Off, r.Beside, r.Count, r.Size, out total);

    /// <summary>The same for the mean: the exact total over the count, rounded once.</summary>
    public static bool QuickMean(double sum, double low, double off, long count, double size, out double mean)
    {
        mean = 0;
        if (!Quick(sum, low, off, 0, count, size, out _)) return false;
        double t = sum + low, z = t - sum, left = (sum - (t - z)) + (low - z), q = t / count;
        // What the quotient leaves over is a double, as long as it is far from the smallest there is.
        if (!(Math.Abs(t) > Running.Vanishing)) { mean = q; return t == 0 && left == 0; }
        double more = (Math.FusedMultiplyAdd(-q, count, t) + left) / count;
        mean = q + more;
        double over = more - (mean - q), last = Math.Abs(mean);
        return Math.Abs(over) + off * Step + Math.Abs(more) * Step * 4 < (last - Math.BitDecrement(last)) / 2;
    }

    /// <summary>
    /// The answer in full. The numbers are told to whatever adds them up, as often as it is needed. The total is divided by
    /// <paramref name="by"/> before it is rounded, so that a mean of numbers whose total is too large for a double is still a mean.
    /// Whether Excel, which makes <paramref name="excel"/> of the numbers, loses the answer is found where <paramref name="compare"/> asks for it.
    /// </summary>
    public static Added Of(Action<Tally> numbers, double excel, long by = 1, bool compare = false)
    {
        var exact = new ExactTotal();
        numbers(exact);
        double total = exact.Rounded(), answer = by == 1 ? total : exact.Rounded(by);
        if (total != 0 && double.IsFinite(total) && Math.Abs(total) <= InDoubt * exact.Doubt && Math.Abs(total) <= InDoubt * Told(new UnpairedDoubt()).Doubt)
        {
            // It is what the decimals leave that the numbers stand for, down to nothing. Where the numbers are not decimals nothing tells.
            var read = Told(new WrittenTotal());
            if (!read.AsWritten) return new(read.AllWhole ? answer : 0, unsure: true, exact: answer);
            (total, answer) = (read.Rounded(), read.Rounded(by));
        }
        if (!compare || total == excel) return new(answer);
        // Excel's total is another answer where it is none, or 0 beside this one, or further off than shows in the numbers' own figures.
        if (!double.IsFinite(excel) || excel == 0) return new(answer, lost: true);
        double apart = Math.Abs(total - excel);
        return new(answer, lost: apart > 4 * exact.Doubt && apart >= Told(new WrittenTotal()).Least());

        T Told<T>(T tally) where T : Tally
        {
            numbers(tally);
            return tally;
        }
    }

    /// <summary>The exact total of some numbers, rounded once, without a question whether it is 0.</summary>
    public static double Total(ReadOnlySpan<double> numbers)
    {
        Running r = default;
        foreach (double x in numbers) r.Add(x);
        return Quick(r.Sum, r.Low, r.Off, 0, r.Count, 0, out double total) ? total : Holds(numbers) ? All(numbers).Rounded() : r.Sum;
    }

    /// <summary>The exact mean of some numbers, rounded once.</summary>
    public static double Mean(ReadOnlySpan<double> numbers)
    {
        Running r = default;
        foreach (double x in numbers) r.Add(x);
        return QuickMean(r.Sum, r.Low, r.Off, r.Count, 0, out double mean) ? mean : Holds(numbers) ? All(numbers).Rounded(numbers.Length) : r.Sum;
    }

    /// <summary>Whether all of them are numbers. What a formula has worked out may be too large to be one.</summary>
    static bool Holds(ReadOnlySpan<double> numbers)
    {
        foreach (double x in numbers) if (!double.IsFinite(x)) return false;
        return true;
    }

    static ExactTotal All(ReadOnlySpan<double> numbers)
    {
        var exact = new ExactTotal();
        foreach (double x in numbers) exact.Number(x);
        return exact;
    }
}
