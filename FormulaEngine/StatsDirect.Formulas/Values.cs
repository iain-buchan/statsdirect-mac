#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace StatsDirect.Formulas;

/// <summary>What a cell or an intermediate result holds.</summary>
public enum ValueKind : byte { Empty = 0, Number = 1, Text = 2, Boolean = 3, Error = 4, Range = 5, Array = 6 }

/// <summary>Excel's error values, and two of our own for results that Excel would show differently.</summary>
public enum ErrorCode : byte
{
    None = 0, Null = 1, Div0 = 2, Value = 3, Ref = 4, Name = 5, Num = 6, NA = 7, Spill = 8, Calc = 9,
    /// <summary>The formula reads its own result. Excel warns and shows 0.</summary>
    Circular = 10,
    /// <summary>The formula uses something this engine does not calculate.</summary>
    Unsupported = 11,
    // Excel's errors that this engine has no rule for. They come from files only, in cells and as saved results: no
    // formula here gives one, and whatever reads one is not calculated (Column.IsNotCalculated).
    GettingData = 12, Connect = 13, Blocked = 14, Unknown = 15, Field = 16, Busy = 17, Python = 18, Timeout = 19, External = 20,
    /// <summary>
    /// A label in a file that is none of the above. It shows as "not calculated" and is kept apart from it: Unsupported
    /// as a saved result is this engine's own mark, and no result of Excel's to hold a calculation against; a label
    /// from elsewhere is one, whatever it meant (Calculator.Store).
    /// </summary>
    Foreign = 21,
}

/// <summary>
/// One value: a number, text, a logical value, an error, or (only while a formula is being worked out) a range or an array.
/// A number, a logical value and an error code all travel in <see cref="Number"/>, so that no value needs memory of its own.
/// </summary>
public readonly struct Value
{
    public readonly double Number;
    public readonly object? Object;
    public readonly ValueKind Kind;

    internal Value(ValueKind kind, double number, object? obj) { Kind = kind; Number = number; Object = obj; }

    public static Value Empty => default;
    /// <summary>A number. Excel has no minus zero: -0 is 0 here too, so that UNIQUE, ATAN2 and text do not tell the two apart.</summary>
    public static Value Num(double d) => new(ValueKind.Number, d + 0.0, null);
    public static Value Str(string s) => new(ValueKind.Text, 0, s);
    /// <summary>
    /// The most characters a text has in Excel. A formula that would make a longer one gives #VALUE!, as Excel does:
    /// tested where an operator or a function hands a text on, and where one goes into an array (Limits.cs).
    /// </summary>
    public const int MostText = 32767;

    /// <summary>
    /// The longest text that Excel's older functions look for, or read a number, a character or a way of writing from.
    /// MATCH, VLOOKUP, HLOOKUP, LOOKUP, SEARCH and the tests of COUNTIF and its kin answer #VALUE! to a longer one, and to
    /// arithmetic it is no number (Excel's own answers, 29 December 2026). XLOOKUP, XMATCH, FIND and = have no such limit.
    /// </summary>
    public const int MostRead = 255;
    public bool IsLong => Kind == ValueKind.Text && Text.Length > MostRead;
    public static Value Bool(bool b) => new(ValueKind.Boolean, b ? 1 : 0, null);
    public static Value Err(ErrorCode e) => new(ValueKind.Error, (double)e, null);
    internal static Value Range(RangeRef r) => new(ValueKind.Range, 0, r);
    internal static Value Arr(ArrayValue a) => new(ValueKind.Array, 0, a);
    /// <summary>
    /// A function as a value (LAMBDA, or a worksheet function by its name). It is #VALUE! that carries the function:
    /// whatever in the engine knows nothing of functions reads an error, and never takes one for a number or a text.
    /// </summary>
    internal static Value Fun(FunctionValue f) => new(ValueKind.Error, (double)ErrorCode.Value, f);
    internal bool IsFunction => Kind == ValueKind.Error && Object != null;
    internal FunctionValue AsFunction => (FunctionValue)Object!;
    /// <summary>A parameter that the call left out (EvalContext.LeftOut): a blank that ISOMITTED can tell.</summary>
    internal bool IsLeftOut => Kind == ValueKind.Empty && Object != null;

    /// <summary>The smallest number Excel keeps in full; anything nearer to nothing is nothing.</summary>
    public const double SmallestKept = 2.2250738585072014e-308;

    /// <summary>
    /// A number that came out of arithmetic: Excel shows #NUM! where the result is not finite, and 0 where it is too
    /// small to keep in full. That 0 is for viewing only: the answer is another.
    /// </summary>
    public static Value Result(double d) =>
        !double.IsFinite(d) ? Err(ErrorCode.Num) : new(ValueKind.Number, Math.Abs(d) < SmallestKept ? Vanished(d) : d, null);

    /// <summary>What Excel makes of a number too small to keep in full: 0. Unless it was 0 before, the loss is counted (Unsure).</summary>
    internal static double Vanished(double d)
    {
        if (d != 0) Unsure++;
        return 0;
    }

    /// <summary>The same for an answer that is not 0 itself, though a double may hold nothing so small: EXP(-800).</summary>
    internal static Value NotNothing(double d)
    {
        if (d == 0) Unsure++;
        return Result(d);
    }

    // Rounding a product to 64 significant bits before 53 can choose the
    // even neighbour of an odd result. E.g. Excel on Windows and Mac
    // disagree for .7 * (1 - 5 / 1e15). A 64-bit rounding bin extends
    // 1/4096 of a double step to either side of its centre. FMA recovers
    // the residual without a second rounding of the product.
    internal static double OtherProduct(double x, double y, double product)
    {
        if ((BitConverter.DoubleToInt64Bits(product) & 1) == 0 || !double.IsFinite(product)) return product;
        double residual = Math.FusedMultiplyAdd(x, y, -product);
        if (residual == 0) return product;
        double neighbour = residual > 0 ? Math.BitIncrement(product) : Math.BitDecrement(product);
        return Math.Abs(residual) >= (2047.0 / 4096) * Math.Abs(neighbour - product) ? neighbour : product;
    }

    public static Value Product(double x, double y)
    {
        double p = x * y;
        return p == 0 && x != 0 && y != 0 ? NotNothing(p) : Result(p);
    }

    /// <summary>x / y, for a y that is not 0.</summary>
    public static Value Quotient(double x, double y)
    {
        double q = x / y;
        return q == 0 && x != 0 ? NotNothing(q) : Result(q);
    }

    /// <summary>
    /// x times 2^power. A number that is not 0 does not become 0 here: the least that a double holds stands for one that is smaller still, and
    /// is counted where the answer is given back (Result).
    /// </summary>
    internal static double Scaled(double x, double power) => Kept(Math.ScaleB(x, (int)Math.Clamp(power, -5000, 5000)), x);

    /// <summary>What rounding made of a number, or the least there is where it made 0 of one that is not: <paramref name="of"/> has its sign.</summary>
    internal static double Kept(double rounded, double of) => rounded == 0 && of != 0 ? Math.CopySign(Lost, of) : rounded;

    /// <summary>What stands for a number too small for a double: it can still be made some ten million times larger or smaller before it is taken for a number, or for 0.</summary>
    const double Lost = 3e-316;

    public bool IsEmpty => Kind == ValueKind.Empty;
    public bool IsNumber => Kind == ValueKind.Number;
    public bool IsText => Kind == ValueKind.Text;
    public bool IsBoolean => Kind == ValueKind.Boolean;
    public bool IsError => Kind == ValueKind.Error;
    public ErrorCode Error => Kind == ValueKind.Error ? (ErrorCode)(int)Number : ErrorCode.None;
    public string Text => (string)Object!;
    public bool Boolean => Number != 0;
    internal RangeRef AsRange => (RangeRef)Object!;
    internal ArrayValue AsArray => (ArrayValue)Object!;

    static readonly string[] ErrorTexts =
        ["", "#NULL!", "#DIV/0!", "#VALUE!", "#REF!", "#NAME?", "#NUM!", "#N/A", "#SPILL!", "#CALC!", "#CIRCULAR!", "#UNSUPPORTED!",
         "#GETTING_DATA", "#CONNECT!", "#BLOCKED!", "#UNKNOWN!", "#FIELD!", "#BUSY!", "#PYTHON!", "#TIMEOUT!", "#EXTERNAL!", "#UNSUPPORTED!"];

    public static string ErrorText(ErrorCode e) => ErrorTexts[(int)e];

    /// <summary>An error as it is written in a formula, typed into a cell or given as a criterion: the errors this engine has rules for.</summary>
    public static bool TryParseError(ReadOnlySpan<char> text, out ErrorCode code)
    {
        for (int i = 1; i <= (int)ErrorCode.Unsupported; i++)
            if (text.Equals(ErrorTexts[i], StringComparison.OrdinalIgnoreCase)) { code = (ErrorCode)i; return true; }
        code = ErrorCode.None;
        return false;
    }

    /// <summary>
    /// The error that an error cell of a file stands for. Excel has more labels than this engine has rules for
    /// (#FIELD!, #BUSY!, #GETTING_DATA and others): such a cell keeps its label, and whatever reads it is not
    /// calculated. A label nobody knows is "not calculated" itself. It is never text: ISERROR is true of it in Excel,
    /// and COUNT and SUM do not pass it over.
    /// </summary>
    public static Value ErrorOfRecord(ReadOnlySpan<char> label)
    {
        for (int i = 1; i < ErrorTexts.Length; i++)
            if (label.Equals(ErrorTexts[i], StringComparison.OrdinalIgnoreCase)) return Err((ErrorCode)i);
        return Err(ErrorCode.Foreign);
    }

    /// <summary>The value as Excel joins it to text: numbers with up to fifteen significant figures.</summary>
    public override string ToString() => Kind switch
    {
        ValueKind.Empty => "",
        ValueKind.Number => NumberText(Number),
        ValueKind.Text => Text,
        ValueKind.Boolean => Boolean ? "TRUE" : "FALSE",
        ValueKind.Error => ErrorText(Error),
        ValueKind.Range => "(range)",
        _ => "(array)",
    };

    /// <summary>All seventeen figures where they are needed to give the number back exactly; used for results passed to the grid.</summary>
    public static string RoundTrip(double d) => RoundTripNumber.Text(d);

    /// <summary>
    /// A number as Excel writes it when it joins a number to text: fifteen significant figures, in plain digits where
    /// those take twenty characters at most, otherwise with an exponent. The parts of a complex number are written in
    /// plain digits up to 21 characters (<paramref name="most"/>).
    /// </summary>
    public static string NumberText(double d, int most = 20) => NumberText(d, most, "");

    // Formatting a comparison such as "<="&D1 should allocate just the joined
    // text. Keep the usual fifteen figures, including exact half-way rounding.
    internal static string NumberText(double d, int most, string prefix)
    {
        if (d == 0) return prefix.Length == 0 ? "0" : prefix + "0";
        if (most >= 15 && Math.Abs(d) < 1e15 && d == Math.Truncate(d))
        {
            Span<char> wholeDigits = stackalloc char[16];
            ((long)d).TryFormat(wholeDigits, out int count, default, CultureInfo.InvariantCulture);
            return string.Concat(prefix.AsSpan(), wholeDigits[..count]);
        }
        Figures15(Math.Abs(d), out long figures, out int exponent, out double alternative);
        // General number-to-text conversion. Complex components (width 21)
        // have their own Excel spelling and are not numeric criteria.
        if (most == 20 && alternative != 0) Unsure++;
        Span<char> digits = stackalloc char[20];
        figures.TryFormat(digits, out int n, default, CultureInfo.InvariantCulture);
        while (n > 1 && digits[n - 1] == '0') n--;
        int plain = exponent < 0 ? 1 - exponent + n : n <= exponent + 1 ? exponent + 1 : n + 1;
        Span<char> text = stackalloc char[plain > most ? 24 : plain + 1];
        int used = 0;
        if (d < 0) text[used++] = '-';
        if (plain > most)
        {
            text[used++] = digits[0];
            if (n > 1)
            {
                text[used++] = '.';
                digits[1..n].CopyTo(text[used..]);
                used += n - 1;
            }
            text[used++] = 'E';
            text[used++] = exponent < 0 ? '-' : '+';
            Math.Abs(exponent).TryFormat(text[used..], out int count, "D2", CultureInfo.InvariantCulture);
            used += count;
        }
        else if (exponent < 0)
        {
            text[used++] = '0';
            text[used++] = '.';
            text.Slice(used, -exponent - 1).Fill('0');
            used += -exponent - 1;
            digits[..n].CopyTo(text[used..]);
            used += n;
        }
        else
        {
            int whole = exponent + 1;
            if (n <= whole)
            {
                digits[..n].CopyTo(text[used..]);
                text.Slice(used + n, whole - n).Fill('0');
                used += whole;
            }
            else
            {
                digits[..whole].CopyTo(text[used..]);
                text[used + whole] = '.';
                digits[whole..n].CopyTo(text[(used + whole + 1)..]);
                used += n + 1;
            }
        }
        return string.Concat(prefix.AsSpan(), text[..used]);
    }

    /// <summary>A text cut off at the longest there is: never within a character that is held as a pair, such as an emoji.</summary>
    public static string Cut(string text) => char.IsHighSurrogate(text[^1]) ? text[..^1] : text;

    /// <summary>
    /// Text as a number, the way Excel coerces "12", " 3.5 " or "45%" in arithmetic. Always with a decimal point.
    /// Excel takes spaces off the ends and nothing else: with a tab, a line break or a no-break space there the text
    /// is no number (a familiar trouble with figures copied from web pages), and it is none here.
    /// </summary>
    public static bool TryParseNumber(ReadOnlySpan<char> text, out double number)
    {
        number = 0;
        if (text.Length > MostRead) return false;
        text = text.Trim(' ');
        if (text.Length == 0) return false;
        bool percent = text[^1] == '%';
        if (percent) text = text[..^1].TrimEnd(' ');
        // (NumberStyles.Float would let a tab or a line break through at either end.)
        if (!double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out number)
            || !double.IsFinite(number)) return false;
        // "Infinity" and "NaN" are words to Excel, not numbers.
        char first = text[0] == '-' || text[0] == '+' ? (text.Length > 1 ? text[1] : ' ') : text[0];
        if (!(char.IsAsciiDigit(first) || first == '.')) return false;
        // Excel keeps the first fifteen significant figures of a number it reads from text, as of one written into a
        // formula: IMREAL("1.23456789012345678+2i") is 1.23456789012345.
        if (text.Length > 15) number = Tokenizer.ReadFifteen(text);
        // Nor does it read what is above the largest number that can be typed, or too near to nothing.
        double size = Math.Abs(number);
        if (size > 9.99999999999999e307 || (size < 1e-307 && !ReadsAsNothing(text, size))) return false;
        if (size < SmallestKept) number = Vanished(size);
        if (percent) number /= 100;
        return true;
    }

    /// <summary>
    /// For a text that TryParseNumber refuses: whether it is written as a number is everywhere, and only its size is out of
    /// Excel's reach ("1E309"). Then it is certain that it is no number.
    /// </summary>
    internal static bool IsOutOfReach(ReadOnlySpan<char> text) =>
        double.TryParse(text.Trim(' ').TrimEnd('%'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out _);

    /// <summary>
    /// Whether Excel reads a number that is nothing, or next to it: down to 1E-309, which is 0 there, and "0" itself with a
    /// power of ten of up to 308. "1E-310" and "0E-309" are texts to it.
    /// </summary>
    static bool ReadsAsNothing(ReadOnlySpan<char> text, double size)
    {
        int e = text.IndexOfAny('E', 'e');
        if (e < 0) return true;
        if (text[..e].IndexOfAnyInRange('1', '9') >= 0) return size >= 1e-309;
        return int.TryParse(text[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int power) && power is >= -308 and <= 308;
    }

    /// <summary>What a text is that might be a date in the one form that every region reads alike.</summary>
    internal enum Written { Otherwise, Date, NoSuchDate }

    /// <summary>
    /// Text that is a date written as 2026-12-29, also with a time of day after it (2026-12-29 10:30, 10:30:15). Excel
    /// reads this one form of date alike in every region, wherever it makes a number of a text; one that the calendar
    /// does not have (2026-02-30), or before 1900, is no number to it. Any other date in text ("29/12/2026") turns on the
    /// region, and so does what Excel makes of spaces around one: it is left alone (NotANumber). The dates of a text file
    /// are text in the worksheet.
    /// </summary>
    internal static Written IsoDate(ReadOnlySpan<char> text, out double number)
    {
        number = 0;
        if (text.Length is not (10 or 16 or 19) || text[4] != '-' || text[7] != '-') return Written.Otherwise;
        if (!Figures(text[..4], out int year) || !Figures(text[5..7], out int month) || !Figures(text[8..10], out int day)) return Written.Otherwise;
        int hour = 0, minute = 0, second = 0;
        if (text.Length > 10)
        {
            if (text[10] != ' ' || text[13] != ':' || !Figures(text[11..13], out hour) || !Figures(text[14..16], out minute)) return Written.Otherwise;
            if (text.Length > 16 && (text[16] != ':' || !Figures(text[17..19], out second))) return Written.Otherwise;
            if (hour > 23 || minute > 59 || second > 59) return Written.Otherwise;
        }
        // DATE takes the thirtieth of February for the second of March: the parts must come back as they went in.
        if (year < 1900 || month is 0 or > 12 || day == 0 || !DateSerial.FromParts(year, month, day, out double serial)
            || !DateSerial.ToParts(serial, out int y, out int m, out int d) || y != year || m != month || d != day) return Written.NoSuchDate;
        number = serial + (hour * 3600 + minute * 60 + second) / 86400.0;
        return Written.Date;

        static bool Figures(ReadOnlySpan<char> figures, out int value)
        {
            value = 0;
            foreach (char c in figures)
            {
                if (!char.IsAsciiDigit(c)) return false;
                value = value * 10 + (c - '0');
            }
            return true;
        }
    }

    /// <summary>
    /// Text as the number that Excel makes of it where a formula wants one, and where COUNTIF and its kin compare: a plain number,
    /// a date written as 2026-12-29, or whatever the rules of the region make of it, if the region is known (Region).
    /// </summary>
    internal static bool TryReadNumber(string? text, out double number, bool spaceInFront = false, bool asTest = false)
    {
        if (TryParseNumber(text, out number) || IsoDate(text, out number) == Written.Date) return true;
        if (Region.Here is { } region && text != null && region.Read(text, out number, spaceInFront, asTest) is Region.Reading.Number or Region.Reading.Date) return true;
        number = 0;
        return false;
    }

    /// <summary>The value as a number for arithmetic. False when it is text that is not a number; errors are the caller's to pass on.</summary>
    public bool TryNumber(out double number)
    {
        switch (Kind)
        {
            case ValueKind.Number: case ValueKind.Boolean: number = Number; return true;
            case ValueKind.Empty: number = 0; return true;
            case ValueKind.Text: return TryReadNumber(Text, out number);
            default: number = 0; return false;
        }
    }

    /// <summary>
    /// Excel's ordering: numbers before text before logical values; text as a language orders it, without regard to
    /// case (TextOrder, which counts an order that Excel may have otherwise in <see cref="Unsure"/>). An empty cell
    /// takes the kind of what it is compared with.
    /// </summary>
    public static int Compare(in Value a, in Value b)
    {
        ValueKind ka = a.Kind, kb = b.Kind;
        if (ka == ValueKind.Empty && kb == ValueKind.Empty) return 0;
        if (ka == ValueKind.Empty) ka = kb;
        if (kb == ValueKind.Empty) kb = ka;
        if (ka != kb) return Order(ka).CompareTo(Order(kb));
        switch (ka)
        {
            case ValueKind.Number: case ValueKind.Boolean:
                double x = a.Kind == ValueKind.Empty ? 0 : a.Number, y = b.Kind == ValueKind.Empty ? 0 : b.Number;
                return x < y ? -1 : x > y ? 1 : 0;
            case ValueKind.Text:
                string s = a.Kind == ValueKind.Empty ? "" : a.Text, t = b.Kind == ValueKind.Empty ? "" : b.Text;
                return TextOrder.Compare(s, t);
            default: return 0;
        }
        static int Order(ValueKind k) => k switch { ValueKind.Number => 1, ValueKind.Text => 2, ValueKind.Boolean => 3, _ => 4 };
    }

    // ---- Excel's arithmetic at the edge of rounding ----
    // These rules were measured in Excel. They decide what a formula shows, not only its last digits: without them
    // =0.1+0.2=0.3 is FALSE and =0.1+0.2-0.3 is 5.55E-17.

    /// <summary>
    /// The order the comparison operators (=, &lt;, &gt; and the rest) use. It is <see cref="Compare"/>, except that two
    /// numbers that agree to fifteen significant figures are equal, as in Excel: 0.1+0.2=0.3 is TRUE. Lookups, sorting
    /// and UNIQUE compare exactly.
    /// </summary>
    public static int CompareOp(in Value a, in Value b)
    {
        ValueKind ka = a.Kind, kb = b.Kind;
        if ((ka == ValueKind.Number && (kb == ValueKind.Number || kb == ValueKind.Empty)) || (ka == ValueKind.Empty && kb == ValueKind.Number))
            return Order15(ka == ValueKind.Empty ? 0 : a.Number, kb == ValueKind.Empty ? 0 : b.Number);
        return Compare(a, b);
    }

    /// <summary>
    /// Whether = holds: <see cref="CompareOp"/> without its order. Two texts are the same or they are not, whatever
    /// their order, so nothing here is unsure but what TextOrder.SameInDoubt names: a soft hyphen, µ beside the Greek μ.
    /// </summary>
    public static bool EqualOp(in Value a, in Value b)
    {
        int unsure = Unsure;
        bool same = CompareOp(a, b) == 0;
        if (Unsure != unsure && !(a.IsText && b.IsText && TextOrder.SameInDoubt(a.Text, b.Text))) Unsure = unsure;
        return same;
    }

    /// <summary>The order of two numbers read to fifteen significant figures.</summary>
    public static int Order15(double x, double y)
    {
        if (x == y) return 0;
        // Further apart than one unit in the fifteenth figure: no rounding makes them equal, and rounding keeps their order.
        if (Math.Abs(x - y) > Math.Max(Math.Abs(x), Math.Abs(y)) * 1e-14) return x < y ? -1 : 1;
        double a = To15(x), b = To15(y);
        return a < b ? -1 : a > b ? 1 : 0;
    }

    /// <summary>A number to fifteen significant figures, halves away from zero.</summary>
    public static double To15(double x) => To15(x, out _);

    internal static double To15(double x, out double alternative)
    {
        alternative = 0;
        if (x == 0 || !double.IsFinite(x)) return x;
        double a = Math.Abs(x);
        if (a < 1e15 && a == Math.Truncate(a)) return x;
        // A count of hundredths is its own rounding too (74.5, 0.07): the usual case, and it needs no text.
        double hundredths = Math.Round(a * 100);
        if (hundredths < 1e13 && hundredths / 100 == a) return x;
        Figures15(a, out long figures, out int exponent, out alternative);
        if (x < 0) alternative = -alternative;
        double rounded = Of15(figures, exponent - 14);
        return x < 0 ? -rounded : rounded;
    }

    /// <summary>
    /// The double nearest to so many figures, fifteen at most, times a power of ten. Fifteen figures are a whole number a double holds
    /// exactly, and so is a power of ten up to 22: one multiplication or division then gives it. Further out, the text is read.
    /// </summary>
    internal static double Of15(long figures, int power) =>
        power == 0 ? figures : power > 0 && power <= 22 ? figures * PowersOfTen[power] : power < 0 && power >= -22 ? figures / PowersOfTen[-power]
            : double.Parse(string.Concat(figures.ToString(CultureInfo.InvariantCulture), "E", power.ToString(CultureInfo.InvariantCulture)), NumberStyles.Float, CultureInfo.InvariantCulture);

    static readonly double[] PowersOfTen = [1, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22];

    /// <summary>
    /// The fifteen significant figures of a number above 0, halves up, as one whole number, and the power of ten of the
    /// first of them: 0.1+0.2 is 300000000000000 and -1.
    /// </summary>
    internal static void Figures15(double a, out long figures, out int exponent)
        => Figures15(a, out figures, out exponent, out _);

    // Excel builds have made opposite text and ROUND choices on the same
    // binary input (e.g. 1 + 22517998136875 / 2^52). For a decision within
    // 1/128 of one binary step of the decimal midpoint, also report the
    // other 15-digit result. This covers the observed differences up to
    // 0.00201 steps with margin. Do not change direct numeric comparisons.
    static void Figures15(double a, out long figures, out int exponent, out double alternative)
    {
        alternative = 0;
        // Numeric comparisons in a filled column can ask for these same
        // figures millions of times. For this interval the decimal scale
        // is an exact integer and the binary denominator is 2^3 to 2^56.
        // The product has at most 103 bits. Adding half the denominator
        // before the shift gives the same exact half-up result.
        if (a >= 0.1 && a < 1e15)
        {
            int lo = 0, hi = 15;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (a >= PowersOfTen[mid]) lo = mid + 1; else hi = mid;
            }
            exponent = lo - 1;
            ulong bits = BitConverter.DoubleToUInt64Bits(a);
            int shift = 1075 - (int)(bits >> 52);
            ulong mantissa = (bits & 0xFFFFFFFFFFFFFUL) | (1UL << 52);
            UInt128 product = Math.BigMul(mantissa, (ulong)PowersOfTen[14 - exponent]);
            long half = 1L << (shift - 1);
            long remainder = (long)(product & (ulong)(2 * half - 1)) - half;
            figures = (long)((product + (ulong)half) >> shift);
            if (Math.Abs(remainder) <= (long)PowersOfTen[14 - exponent] / 128)
                alternative = Of15(figures + (remainder < 0 ? 1 : -1), exponent - 14);
            if (figures == 1000000000000000) { figures = 100000000000000; exponent++; }
            return;
        }

        // Seventeen figures, correctly rounded, are quick to write. The two beyond the fifteenth say which way to go,
        // unless they read 50: then the number is within half a step of the half-way point, and exact arithmetic decides.
        Span<char> text = stackalloc char[32];          // d.dddddddddddddddd E+ddd
        a.TryFormat(text, out int length, "E16", CultureInfo.InvariantCulture);
        figures = text[0] - '0';
        for (int i = 2; i < 16; i++) figures = figures * 10 + (text[i] - '0');
        exponent = 0;
        for (int i = 20; i < length; i++) exponent = exponent * 10 + (text[i] - '0');
        if (text[19] == '-') exponent = -exponent;
        int beyond = (text[16] - '0') * 10 + (text[17] - '0');
        bool close = false;
        bool up = beyond > 50 || (beyond == 50 && AtLeastHalf(a, figures, exponent, out close));
        if (close) alternative = Of15(up ? figures : figures + 1, exponent - 14);
        if (up && ++figures == 1000000000000000) { figures = 100000000000000; exponent++; }
    }

    /// <summary>Whether a is at least the number half way between the fifteen figures given and the next: worked out exactly.</summary>
    static bool AtLeastHalf(double a, long figures, int exponent, out bool close)
    {
        long bits = BitConverter.DoubleToInt64Bits(a);
        int binary = (int)((bits >> 52) & 0x7FF);
        long mantissa = bits & 0xFFFFFFFFFFFFFL;
        if (binary == 0) binary = 1; else mantissa |= 1L << 52;
        binary -= 1075;                                                   // a is mantissa times 2^binary
        System.Numerics.BigInteger left = mantissa, right = figures * 10 + 5;   // half way is right times 10^(exponent - 15)
        int power = exponent - 15;
        if (binary >= 0) left <<= binary; else right <<= -binary;
        if (power >= 0) right *= System.Numerics.BigInteger.Pow(10, power); else left *= System.Numerics.BigInteger.Pow(10, -power);
        // One binary step in these units is left / mantissa.
        close = (System.Numerics.BigInteger.Abs(left - right) * mantissa << 7) <= left;
        return left >= right;
    }

    /// <summary>Excel's tolerance of a whole-number argument: a number less than 2^-22 short of a whole number is that whole number.</summary>
    public const double WholeTolerance = 1.0 / (1 << 22);

    /// <summary>
    /// A whole-number argument as Excel reads most of them (LEFT, INDEX, ROUND's digits): toward zero, after the
    /// tolerance is added to its size. LEFT("abc",0.9999999) is "a".
    /// </summary>
    public static double Whole(double x, double tolerance = WholeTolerance) => x < 0 ? -Math.Truncate(tolerance - x) : Math.Truncate(x + tolerance);

    /// <summary>A whole-number argument as DATE and TIME read theirs: rounded down, after the tolerance is added. -0.5 is -1.</summary>
    public static double Down(double x) => Math.Floor(x + WholeTolerance);

    /// <summary>
    /// The numbers that text which is not a number here would be by a region's rules for plain numbers: "1,234" is 1234
    /// where the comma groups thousands and 1.234 where it is the decimal mark; "$5" and "(5)" are 5 and -5. Gives how
    /// many there are: 0 for text that is no plain number anywhere (a word, a date, a time), -1 for text that looks
    /// like a number in a way this does not work out (an exponent). Dates, times and fractions are RegionText's.
    /// </summary>
    public static int ReadingsSomewhere(ReadOnlySpan<char> text, out double first, out double second)
    {
        first = second = 0;
        text = text.Trim();
        if (text.Length == 0 || text.Length > 48) return 0;
        bool negative = false, percent = false, digit = false;
        if (text.Length > 2 && text[0] == '(' && text[^1] == ')') { negative = true; text = text[1..^1].Trim(); }
        Span<char> core = stackalloc char[text.Length];
        int n = 0, points = 0, commas = 0, lastPoint = -1, lastComma = -1;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsAsciiDigit(c)) { core[n++] = c; digit = true; }
            else if (c == '.') { lastPoint = n; points++; core[n++] = c; }
            else if (c == ',') { lastComma = n; commas++; core[n++] = c; }
            else if (c is ' ' or '\u00A0' or '\u202F' or '\'' or '\u2019' || char.GetUnicodeCategory(c) == UnicodeCategory.CurrencySymbol) { }
            else if (c == '%') percent = true;
            else if (c is '+' or '-' && (!digit || i == text.Length - 1)) { if (c == '-') negative = !negative; }
            else if (c is 'E' or 'e') return digit ? -1 : 0;
            else return 0;                      // a letter, or the / : - of a date or a time
        }
        if (!digit) return 0;
        int count = 0;
        Span<char> plain = stackalloc char[n];
        double value;
        // The point as the decimal mark, commas between thousands.
        if (points <= 1 && lastComma < (points == 0 ? n : lastPoint) && Reading(core[..n], plain, ',', out value)) { first = value; count = 1; }
        // The comma as the decimal mark, points between thousands.
        if (commas == 1 && lastPoint < lastComma && Reading(core[..n], plain, '.', out value) && !(count == 1 && value == first))
        {
            if (count == 0) first = value; else second = value;
            count++;
        }
        if (count == 0) return 0;
        double scale = (negative ? -1 : 1) * (percent ? 0.01 : 1);
        first *= scale; second *= scale;
        return count;

        static bool Reading(ReadOnlySpan<char> core, Span<char> plain, char grouping, out double value)
        {
            int k = 0;
            foreach (char c in core)
                if (c != grouping) plain[k++] = c == ',' ? '.' : c;
            return double.TryParse(plain[..k], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        }
    }

    /// <summary>
    /// What arithmetic makes of a value that is not a number. Text with a digit in it may be a number to Excel by the
    /// rules of the user's region ("1,234", "$5", "12:00", "1/2"). This engine does not guess: it says that it has not
    /// calculated, and the result is for viewing only. Text that is a number by no region's rules ("&lt;0.1", "5 kg",
    /// "P01") gives #VALUE!, as in Excel. Where the region is known, only a date without its year is left ("5/6").
    /// </summary>
    public static Value NotANumber(in Value v)
    {
        if (v.Kind != ValueKind.Text || v.IsLong || v.Text.AsSpan().IndexOfAnyInRange('0', '9') < 0) return Err(ErrorCode.Value);
        if (Region.Here is { } region)
        {
            // What the region makes a number of comes here from functions that read plain numbers only: Excel was not asked what they do.
            if (region.Read(v.Text, out _) == Region.Reading.None) return Err(ErrorCode.Value);
        }
        else if (IsOutOfReach(v.Text) || IsoDate(v.Text, out _) == Written.NoSuchDate || (v.Text.Length <= 64 && !MayBeMoney(v.Text) && RegionText.Read(v.Text) == null)) return Err(ErrorCode.Value);
        Doubts++;
        return Err(ErrorCode.Unsupported);
    }

    /// <summary>
    /// Whether letters that are some region's money stand at either end of the text: "5 kr", "Fr. 5", "R 5" and "R$ 5" are
    /// 5 there. (RegionText takes text with such letters in it for no number.)
    /// </summary>
    static bool MayBeMoney(ReadOnlySpan<char> text)
    {
        foreach (char c in text)
            if (char.GetUnicodeCategory(c) == UnicodeCategory.CurrencySymbol) return true;
        text = text.Trim().Trim("-+().");
        foreach (string money in MoneyBefore)
            if (text.Length > money.Length && text.StartsWith(money, StringComparison.OrdinalIgnoreCase) && !char.IsLetter(text[money.Length])) return true;
        foreach (string money in MoneyAfter)
            if (text.Length > money.Length && text.EndsWith(money, StringComparison.OrdinalIgnoreCase) && !char.IsLetter(text[^(money.Length + 1)])) return true;
        return false;
    }

    static readonly string[] MoneyAfter = ["kr", "fr", "ft", "rs", "rm", "tl", "rp", "km", "bs", "gs"];
    static readonly string[] MoneyBefore = [.. MoneyAfter, "r", "p", "q", "l", "k", "s/", "b/"];

    /// <summary>
    /// How often, on this thread, <see cref="NotANumber"/> has said that something was not calculated. It is said
    /// deep inside arithmetic, where nothing knows which formula is being worked out; whoever works a formula out
    /// compares the count before and after (Calculator.Work). A formula in which any part was not calculated is not
    /// calculated, whatever the rest of it made of that part: IFERROR does not turn "not calculated" into its
    /// second argument, and ISNUMBER does not turn it into FALSE.
    /// </summary>
    [ThreadStatic] internal static int Doubts;

    /// <summary>
    /// How often, on this thread, two texts were put in an order that Excel may have otherwise (TextOrder.Compare):
    /// one that turns on a sign such as a hyphen, or on writing other than Latin, Greek and Cyrillic. It is counted
    /// like <see cref="Doubts"/>, deep inside a sort or a lookup. Whoever works a formula out compares the count
    /// before and after, and a formula whose answer rests on such an order gives a result for viewing only.
    /// </summary>
    [ThreadStatic] internal static int Unsure;

    /// <summary>
    /// Excel's answer to the last addition of a formula, and of SUM: 0 where the answer <paramref name="r"/> is below
    /// 2^(e-49), e being the power of two of the number added to, <paramref name="a"/> (2^e ≤ |a| &lt; 2^(e+1)). That
    /// is eight steps in the last place of a: what is left when two numbers that should cancel differ by rounding.
    /// </summary>
    public static double NearZero(double a, double r)
    {
        double x = Math.Abs(a), y = Math.Abs(r);
        if (y == 0 || y * 281474976710656.0 >= x) return r;                 // 2^48: at or above the bound whatever a's digits
        if (!double.IsFinite(x)) return r;
        double power = Math.ScaleB(1.0, Math.ILogB(x));
        return y * 562949953421312.0 < power ? 0 : r;                       // 2^49
    }

    /// <summary>For the second look at a saved result (Calculator.AddedAsSaved): so many times as far from 0 as the plain sum lies, where Excel gives 0.</summary>
    public static double Further(double a, double r) => NearZero(a, r) == 0 ? r * EvalContext.Further : r;
}

/// <summary>A rectangle of cells on one worksheet. Rows and columns count from zero; both corners belong to it.</summary>
internal readonly record struct RangeArea(Sheet Sheet, int Row0, int Col0, int Row1, int Col1)
{
    public int Rows => Row1 - Row0 + 1;
    public int Cols => Col1 - Col0 + 1;
    public bool IsSingleCell => Row0 == Row1 && Col0 == Col1;

    /// <summary>The part that can hold anything: a whole-column reference stops at the last used row.</summary>
    public RangeArea Used()
    {
        int lastRow = Math.Max(Row0, Math.Min(Row1, Sheet.RowCount - 1));
        int lastCol = Math.Max(Col0, Math.Min(Col1, Sheet.ColumnCount - 1));
        return lastRow == Row1 && lastCol == Col1 ? this : new RangeArea(Sheet, Row0, Col0, lastRow, lastCol);
    }

    /// <summary>
    /// The most values an array may have: sixteen whole columns. An array keeps the shape of the range as it was written,
    /// so that =A1:A10 fills ten cells whatever they hold, and =SUM((A:A="x")*B:B) goes through all 1,048,576 rows, as in
    /// Excel. Functions that take a range as a range (SUM, COUNTIF, VLOOKUP and the like) read only the part of it that
    /// is in use.
    /// </summary>
    public const int MostAsArray = 16 * Sheet.MaxRows;
    /// <summary>The most cells a formula may fill: one whole column. Each of them is kept, sent to the page and drawn.</summary>
    public const int MostToFill = Sheet.MaxRows;
    public bool TooLargeForArray => (long)Rows * Cols > MostAsArray;
}

/// <summary>A range as a value handed from one part of a formula to another.</summary>
internal sealed class RangeRef(RangeArea area)
{
    public readonly RangeArea Area = area;
}

/// <summary>A rectangle of values that belongs to no worksheet: the result of SEQUENCE, FILTER, SORT, or of arithmetic on ranges.</summary>
public sealed class ArrayValue
{
    public readonly int Rows, Cols;
    internal readonly double[] Numbers;
    internal readonly byte[] Kinds;
    internal string?[]? Texts;
    /// <summary>Every element is a number, so loops need not look at <see cref="Kinds"/>.</summary>
    internal bool AllNumbers;
    /// <summary>
    /// The values of cells that IFERROR or IFNA hands on as the formula of a name or as the calculation of a LAMBDA. Excel for Mac hands the
    /// cells themselves on there: whoever would treat those otherwise does not calculate (FunctionTable.HandedOn).
    /// </summary>
    internal bool OfCells;
    /// <summary>What the values add to the key of a calculation that reads them (EvalContext.LikenessOf).</summary>
    internal Likeness? Likeness;
    /// <summary>
    /// In a look at a formula, where a function has given several numbers of unknown last figures: the key of each (HairSets.One; 0 for one that is known), and
    /// what stands behind all of them. Whoever takes one of the numbers leaves the others (EvalContext.TakeOf).
    /// </summary>
    internal ulong[]? Hairs;
    internal ulong Behind;

    public const string TooLarge = "an array of more values than sixteen whole columns hold";
    public const string TooManyToFill = "an array formula that would fill more cells than a whole column has";

    internal ArrayValue(int rows, int cols, bool allNumbers = false)
    {
        // No array of more values than this is made, whatever asks for it. Two short vectors can ask for a rectangle
        // of any size (SEQUENCE(5000)+SEQUENCE(1,5000)), and a sum would take it before any cell showed it: the
        // formula is not calculated (Calculator.Work; Codex's review of 19080dc2, finding 22).
        if ((long)rows * cols > RangeArea.MostAsArray) throw new Declining(TooLarge);
        if (rows * cols >= Counted) EvalContext.Now?.Holding.Take(9L * rows * cols);
        Rows = rows; Cols = cols;
        Numbers = new double[(long)rows * cols];
        Kinds = new byte[Numbers.Length];
        AllNumbers = allNumbers;
        if (allNumbers) Array.Fill(Kinds, (byte)ValueKind.Number);
    }

    public int Count => Numbers.Length;
    public Value this[int row, int col] => Get(row * Cols + col);

    /// <summary>From how many values on an array is counted among what a formula holds (Holding).</summary>
    const int Counted = 64;

    /// <summary>The place for texts, made when the first one comes.</summary>
    internal string?[] WithTexts()
    {
        if (Texts != null) return Texts;
        if (Count >= Counted) EvalContext.Now?.Holding.Take(8L * Count);
        return Texts = new string?[Count];
    }

    /// <summary>What the array holds with its texts, in bytes; not more than the number given, which is what was taken for it and for all else.</summary>
    internal long Size(long most)
    {
        long size = 9L * Count;
        if (Texts == null || size >= most) return Math.Min(size, most);
        size += 8L * Count;
        foreach (string? text in Texts)
        {
            if (size >= most) return most;
            if (text != null) size += Holding.Of(text);
        }
        return Math.Min(size, most);
    }

    /// <summary>
    /// Excel has no infinity: a number too large to hold is #NUM! wherever it arises, and one too small to hold is 0,
    /// for viewing only. Called on what a function hands on and on what a formula leaves in its cells, so that no later
    /// step meets a number that is not one.
    /// </summary>
    internal void KeepFinite()
    {
        var numbers = Numbers;
        int k = 0;
        // Dense IF results commonly alternate normal values and zeros. Test both in one pass.
        while (k < numbers.Length && ((numbers[k] == 0) | double.IsNormal(numbers[k]))) k++;
        if (k == numbers.Length) return;
        var kinds = Kinds;
        for (; k < numbers.Length; k++)
        {
            if (kinds[k] != (byte)ValueKind.Number) continue;
            if (double.IsFinite(numbers[k])) { if (Math.Abs(numbers[k]) < Value.SmallestKept) numbers[k] = Value.Vanished(numbers[k]); continue; }
            kinds[k] = (byte)ValueKind.Error;
            numbers[k] = (double)ErrorCode.Num;
            AllNumbers = false;
        }
    }

    internal Value Get(int i) => (ValueKind)Kinds[i] switch
    {
        ValueKind.Number => Value.Num(Numbers[i]),
        ValueKind.Text => Value.Str(Texts![i]!),
        ValueKind.Boolean => Value.Bool(Numbers[i] != 0),
        ValueKind.Error => Value.Err((ErrorCode)(int)Numbers[i]),
        _ => Value.Empty,
    };

    /// <summary>Fills one element while the array is being made. An array is not changed once it has been handed on.</summary>
    internal void Set(int i, in Value v)
    {
        if (v.Kind >= ValueKind.Range)
        {
            // An array inside an array: Excel gives its first value.
            Set(i, v.Kind == ValueKind.Array && v.AsArray.Count > 0 ? v.AsArray.Get(0) : Value.Err(ErrorCode.Value));
            return;
        }
        // No text is longer than Excel's: the element is #VALUE!, as the single result would be (Value.MostText).
        if (v.Kind == ValueKind.Text && v.Text!.Length > Value.MostText) { Kinds[i] = (byte)ValueKind.Error; Numbers[i] = (double)ErrorCode.Value; return; }
        Kinds[i] = (byte)v.Kind;
        Numbers[i] = v.Number;
        if (v.Kind == ValueKind.Text) WithTexts()[i] = v.Text;
        else if (v.Kind == ValueKind.Error && v.Object != null)
        {
            // An array does not hold a function. The element says "not calculated", and the formula is not
            // calculated whatever reads the array afterwards (Value.Doubts): COUNT would pass the element over.
            Numbers[i] = (double)ErrorCode.Unsupported;
            Value.Doubts++;
        }
    }

    internal void DetectNumbers() => AllNumbers = Kinds.AsSpan().IndexOfAnyExcept((byte)ValueKind.Number) < 0;

    internal static ArrayValue Single(in Value v)
    {
        var a = new ArrayValue(1, 1);
        a.Set(0, v);
        a.AllNumbers = v.Kind == ValueKind.Number;
        return a;
    }
}
