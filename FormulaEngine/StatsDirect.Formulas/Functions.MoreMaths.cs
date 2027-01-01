#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace StatsDirect.Formulas;

/// <summary>
/// More everyday mathematics, by Excel's rules at the edges as far as they have been seen (STATUS.md). The inverse
/// hyperbolic functions are the framework's own, which keep their figures where the usual logarithm formulas lose them
/// (ASINH of a large negative number, ACOSH close to 1, ATANH close to 0), and R is their referee.
/// </summary>
internal static partial class FunctionTable
{
    /// <summary>Excel gives #NUM! for sine, cosine and their kin from 2^27 on.</summary>
    const double LargestAngle = 134217728;

    /// <summary>The step from 1 to the next number above it, 2^-52.</summary>
    const double OneStep = 2.220446049250313e-16;

    /// <summary>The largest number of things COMBIN, PERMUT and their kin choose among: one below 2^31 - 1.</summary>
    const double LargestCount = 2147483646;

    /// <summary>The bit functions work on whole numbers of 48 bits.</summary>
    const double LargestBits = 281474976710655;

    /// <summary>A number as the functions of the former Analysis ToolPak take it: a logical value is #VALUE!.</summary>
    static bool ToolPakNum(in Value v, out double x, out Value error)
    {
        if (v.Kind == ValueKind.Boolean) { x = 0; error = VALUE; return false; }
        return ToNum(v, out x, out error);
    }

    /// <summary>1 over a sine, cosine or tangent: #NUM! from 2^27 on, #DIV/0! at 0 where the function has a pole there.</summary>
    static Fn OverTrig(Func<double, double> f, bool poleAtZero) => F1(x =>
        Math.Abs(x) >= LargestAngle ? NUM : poleAtZero && x == 0 ? DIV0 : Real(f(x)));

    static bool BitsValid(double x) => x == Math.Floor(x) && x >= 0 && x <= LargestBits;

    static Value Bitwise(double a, double b, Func<long, long, long> op) =>
        BitsValid(a) && BitsValid(b) ? Value.Num(op((long)a, (long)b)) : NUM;

    /// <summary>Nothing shifts to nothing; a shift of more than 53 bits is #NUM!, to the left of more than 48 bits 0, a result past 48 bits #NUM!.</summary>
    static Value BitShift(double n, double by)
    {
        if (!BitsValid(n)) return NUM;
        double s = Math.Truncate(by);
        if (n == 0) return Value.Num(0);
        if (Math.Abs(s) > 53) return NUM;
        if (s < 0) return Value.Num(Math.Floor(n / Math.Pow(2, -s)));
        if (s > 48) return Value.Num(0);
        double r = n * Math.Pow(2, s);
        return r > LargestBits ? NUM : Value.Num(r);
    }

    /// <summary>CEILING.MATH and FLOOR.MATH: the step taken as positive; any mode but 0 turns the rounding of numbers below nothing.</summary>
    static Value StepsMath(double x, double step, double mode, bool up)
    {
        double s = Math.Abs(step);
        if (s == 0) return Value.Num(0);
        return Steps(x, s, mode != 0 && x < 0 ? !up : up);
    }

    /// <summary>
    /// A function of a number, a step that may be left out, between commas too (1), and, where it is taken, a mode that
    /// may be left out (0). An empty cell as the step is a step of 0.
    /// </summary>
    static Fn OfSteps(bool up, bool mode) => EachOf((v, call) =>
    {
        if (!ToNum(v[0], out double x, out var e)) return e;
        double step = 1, turned = 0;
        if (!Omitted(v, call, 1) && !ToNum(v[1], out step, out e)) return e;
        if (mode && v.Length > 2 && !ToNum(v[2], out turned, out e)) return e;
        return StepsMath(x, step, turned, up);
    });

    static readonly (string Symbol, int Value)[] RomanNumerals = [("M", 1000), ("D", 500), ("C", 100), ("L", 50), ("X", 10), ("V", 5), ("I", 1)];

    /// <summary>The pairs in which a smaller numeral is taken from a larger: form 0 is the classic one, each further form adds pairs with a smaller first numeral.</summary>
    static readonly (string Symbol, int Value)[][] RomanPairs =
    [
        [("CM", 900), ("CD", 400), ("XC", 90), ("XL", 40), ("IX", 9), ("IV", 4)],
        [("LM", 950), ("LD", 450), ("VC", 95), ("VL", 45)],
        [("XM", 990), ("XD", 490), ("IC", 99), ("IL", 49)],
        [("VM", 995), ("VD", 495)],
        [("IM", 999), ("ID", 499)],
    ];

    /// <summary>Roman numerals of a form, the largest numeral or pair that fits taken each time.</summary>
    static string Roman(int n, int form)
    {
        var symbols = new List<(string Symbol, int Value)>(RomanNumerals);
        for (int i = 0; i <= form; i++) symbols.AddRange(RomanPairs[i]);
        symbols.Sort((a, b) => b.Value.CompareTo(a.Value));         // no two are worth the same
        var text = new StringBuilder();
        for (int rest = n; rest > 0;)
            foreach (var (symbol, value) in symbols)
                if (value <= rest) { text.Append(symbol); rest -= value; break; }
        return text.ToString();
    }

    static int RomanValue(char numeral) => numeral switch { 'M' => 1000, 'D' => 500, 'C' => 100, 'L' => 50, 'X' => 10, 'V' => 5, 'I' => 1, _ => 0 };

    static int DigitValue(char ch) => ch is >= '0' and <= '9' ? ch - '0' : ch is >= 'a' and <= 'z' ? ch - 'a' + 10 : ch is >= 'A' and <= 'Z' ? ch - 'A' + 10 : 99;

    /// <summary>PERCENTOF's sum: a range or an array gives its numbers, and an error in it is #NUM!; a single value is read as a number.</summary>
    static bool PercentSum(EvalContext ctx, Node arg, out double sum, out Value error)
    {
        sum = 0;
        var cells = CellsOf(ctx, arg, out Value one, out _);
        if (cells == null)
        {
            if (ctx.Blocked) { error = Value.Empty; return false; }
            return ToNum(one, out sum, out error);
        }
        var numbers = new DoubleList();
        for (int i = 0; i < cells.Count; i++)
        {
            Value item = cells.Get(i);
            if (item.IsError) { error = NUM; return false; }
            if (item.Kind == ValueKind.Number) numbers.Add(item.Number);
        }
        error = PlainTotal(ctx, numbers.ToArray());
        sum = error.Number;
        return !error.IsError;
    }

    /// <summary>
    /// What may hand a reference on, or an array in the place of one: the functions that do, LET and its names, a call of
    /// a function, a name of the workbook. Where one value is wanted Excel takes what these give in one way, and what
    /// any other part of a formula gives in another.
    /// </summary>
    internal static bool MayRefer(Node arg) =>
        arg is LetNode or CallNode or LocalNode or GivenNode or NameNode or NameAgainNode or SpillRefNode
        || (arg is ValueOnlyNode only && MayRefer(only.Inner))
        || (arg is FuncNode f && f.Def.Name is "IF" or "IFS" or "CHOOSE" or "SWITCH" or "INDEX" or "OFFSET" or "INDIRECT" or "XLOOKUP" or "TAKE" or "DROP" or "TRIMRANGE" or "REDUCE");

    /// <summary>
    /// The argument rules of the former Analysis ToolPak's functions, as measured in Excel 365. A required argument left
    /// out between commas is #N/A (one that may be left out is then simply not given: each function sees to that). A
    /// range of several cells where the function takes one value is #VALUE! in every kind of formula, whichever way it
    /// comes there, though an array is answered for each of its values; <paramref name="refused"/> has a bit for each
    /// argument this holds for (bit 0 for the first). At a Top place (Zone) an ordinary formula refuses an array too, if
    /// it comes from what may hand a reference on: =EDATE(IF(TRUE,{1,2}),1) is #VALUE!, and
    /// =SUM(EDATE(IF(TRUE,{1,2}),1)) adds two dates. <paramref name="mayOmit"/>
    /// has a bit for each argument that may be left out between commas though it stands before a required one (the par
    /// value of ACCRINT). Beside a list in another argument, one of <paramref name="each"/>, there is an answer for each
    /// of its values: =EDATE(,{3;4;7}) is three times #N/A. Beside a range of several cells only the first of them is
    /// known. Then Excel hands the cells' values on, one place late: =QUOTIENT(A1:A2,{2;3;4}) for 10 and 20 is #VALUE!,
    /// 3 and 5.
    /// </summary>
    static Fn ToolPak(int required, Fn fn, int refused = -1, bool list = false, int mayOmit = 0, int? each = null)
    {
        Fn wrapped = (ctx, call) =>
        {
            var args = call.Args;
            bool leftOut = false;
            Node[]? read = null;
            for (int i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (arg is MissingNode)
                {
                    if (i < required && (mayOmit >> i & 1) == 0) return ErrorBefore(ctx, args, i, NA);
                    leftOut = true;
                    continue;
                }
                if ((refused >> Math.Min(i, 30) & 1) == 0) continue;
                // What a function hands on is looked at once, and goes to the function as what it turned out to be.
                // (Of a name for =IFERROR(1/0,A1:A9) Excel for Windows takes the values in a dynamic formula, and gives nine answers; Excel for Mac
                // takes the cells, and gives one #VALUE!: not calculated.)
                bool handed = MayRefer(arg) || HandsCells(arg);
                RangeArea area;
                Value v = default;
                bool cells = handed ? ctx.AreaOf(arg, out area, out v) : arg.TryArea(ctx, out area);
                if (ctx.Blocked) return Value.Empty;
                if (cells && !area.IsSingleCell) return ErrorBefore(ctx, args, i, VALUE);
                if (v.Kind == ValueKind.Array && ctx.OuterZone == Zone.Top) return ctx.Refuse();
                if (handed) (read ??= (Node[])args.Clone())[i] = new GivenNode(cells ? Value.Range(new RangeRef(area)) : v);
            }
            // A function over a list is given the list without what was left out of it.
            if (leftOut && list) read = Array.FindAll(read ?? args, a => a is not MissingNode);
            return fn(ctx, read == null ? call : new FuncNode(call.Def, read));
        };
        if (ofSingleValues.Contains(fn)) ofSingleValues.Add(wrapped);
        ofToolPak.Add(wrapped);
        return wrapped;

        // The first error among the arguments before this one, or what is wrong with this one; where others hold lists, one for each value.
        Value ErrorBefore(EvalContext ctx, Node[] args, int place, Value wrong)
        {
            int refusedPlace = place;
            for (int j = 0; j < place; j++)
            {
                if (args[j] is MissingNode) continue;
                Value before = args[j].Eval(ctx);
                if (ctx.Blocked) return Value.Empty;
                if (before.IsError) (place, wrong) = (j, before);
            }
            if (list) return wrong;
            var lists = new ArrayValue?[args.Length];
            int rows = 1, cols = 1;
            for (int j = 0; j < args.Length; j++)
            {
                if (j == refusedPlace || args[j] is MissingNode || ((each ?? refused) >> Math.Min(j, 30) & 1) == 0 || Shape.OneValue(args[j]) && !Shape.CountsARow(args[j], !ctx.Dynamic)) continue;
                Value v = ctx.OneOf(args[j]);
                if (ctx.Blocked) return Value.Empty;
                // (Another range of several cells is refused as this one is.)
                if (v.Kind < ValueKind.Range || v.Kind == ValueKind.Range && (refused >> Math.Min(j, 30) & 1) != 0) continue;
                var values = lists[j] = ctx.ToArray(v);
                rows = Math.Max(rows, values.Rows);
                cols = Math.Max(cols, values.Cols);
            }
            if (rows == 1 && cols == 1) return wrong;
            var result = new ArrayValue(rows, cols);
            for (int r = 0, k = 0; r < rows; r++)
                for (int c = 0; c < cols; c++, k++)
                {
                    ctx.Tick();
                    Value item = wrong;
                    for (int j = 0; j < place; j++)
                        if (lists[j] != null && Pick(lists[j], default, r, c) is { IsError: true } before) { item = before; break; }
                    result.Set(k, k > 0 && args[refusedPlace] is not MissingNode ? NotCalculatedHere : item);
                }
            if (args[refusedPlace] is not MissingNode) ctx.TaintedByFunction = ctx.NotCalculated = true;
            return Value.Arr(result);
        }
    }

    /// <summary>The functions under those rules.</summary>
    static readonly HashSet<Fn> ofToolPak = [];

    /// <summary>Puts functions registered earlier under those rules.</summary>
    static void AsToolPak(string names, int refused = -1, int required = -1, bool list = false)
    {
        foreach (string name in names.Split(' '))
        {
            var def = table[name];
            table[name] = def.With(ToolPak(required < 0 ? def.MinArgs : required, def.Call, refused, list));
        }
    }

    /// <summary>The functions of the former Analysis ToolPak that this engine had before those rules were written down.</summary>
    static void MarkToolPak()
    {
        AsToolPak("EDATE EOMONTH ERF.PRECISE ERFC ERFC.PRECISE FACTDOUBLE ISEVEN ISODD MROUND QUOTIENT SQRTPI");
        AsToolPak("ERF", required: 2);                            // the upper limit may be left off, but not left out between commas
        AsToolPak("SERIESSUM", refused: 1 | 2 | 4);               // the coefficients are a list
        AsToolPak("GCD LCM MULTINOMIAL", refused: 0, list: true); // these take lists
        AsToolPak("RANDBETWEEN");
        foreach (var def in table.Values) def.HandsOn = ofToolPak.Contains(def.Call) || def.Name is "N" or "T";
    }

    static void RegisterMoreMaths()
    {
        Reg("ACOSH", 1, 1, F1(x => Real(Math.Acosh(x))));
        Reg("ASINH", 1, 1, F1(x => Real(Math.Asinh(x))));
        Reg("ATANH", 1, 1, F1(x => Real(Math.Atanh(x))));
        // In (0, pi), and exact for a large number: ACOT(1E+10) is 1E-10.
        Reg("ACOT", 1, 1, F1(x => Real(Math.Atan2(1, x))));
        // Near 1 by x - 1, which is exact: 1 / x would lose its figures.
        Reg("ACOTH", 1, 1, F1(x => Real(Math.Abs(x) is > 1 and < 2 ? Math.Log((x + 1) / (x - 1)) / 2 : Math.Atanh(1 / x))));
        Reg("COT", 1, 1, OverTrig(x => 1 / Math.Tan(x), poleAtZero: true));
        Reg("CSC", 1, 1, OverTrig(x => 1 / Math.Sin(x), poleAtZero: true));
        Reg("SEC", 1, 1, OverTrig(x => 1 / Math.Cos(x), poleAtZero: false));
        Reg("COTH", 1, 1, F1(x => x == 0 ? DIV0 : Real(1 / Math.Tanh(x))));
        // 1 over the hyperbolic sine keeps the figures of a small number: CSCH(1E-12) is 1E+12.
        Reg("CSCH", 1, 1, F1(x => x == 0 ? DIV0 : Value.NotNothing(1 / Math.Sinh(x))));
        Reg("SECH", 1, 1, F1(x => Value.NotNothing(1 / Math.Cosh(x))));

        Reg("CEILING.MATH", 1, 3, OfSteps(up: true, mode: true));
        Reg("FLOOR.MATH", 1, 3, OfSteps(up: false, mode: true));
        Reg("CEILING.PRECISE|ISO.CEILING", 1, 2, OfSteps(up: true, mode: false));
        Reg("FLOOR.PRECISE", 1, 2, OfSteps(up: false, mode: false));
        Reg("ECMA.CEILING", 2, 2, F2((x, s) => s == 0 ? Value.Num(0) : x > 0 && s < 0 ? NUM : Steps(x, s, true)));

        Reg("BITAND", 2, 2, F2((a, b) => Bitwise(a, b, (x, y) => x & y)));
        Reg("BITOR", 2, 2, F2((a, b) => Bitwise(a, b, (x, y) => x | y)));
        Reg("BITXOR", 2, 2, F2((a, b) => Bitwise(a, b, (x, y) => x ^ y)));
        Reg("BITLSHIFT", 2, 2, F2((n, s) => BitShift(n, s)));
        Reg("BITRSHIFT", 2, 2, F2((n, s) => BitShift(n, -s)));

        // Excel reads the second number first: its error, or its text, is the answer.
        Reg("DELTA", 1, 2, ToolPak(1, Each(v =>
        {
            double b = 0;
            if (Given(v, 1) && !ToolPakNum(v[1], out b, out var e)) return e;
            if (!ToolPakNum(v[0], out double a, out e)) return e;
            if (EvalContext.Now is { } now)
            {
                b = now.AsFirst(Value.Num(a), Value.Num(b)).Number;
                now.Compared(a, b);
            }
            return Value.Num(a == b ? 1 : 0);
        })));
        Reg("GESTEP", 1, 2, ToolPak(1, Each(v =>
        {
            double step = 0;
            if (Given(v, 1) && !ToolPakNum(v[1], out step, out var e)) return e;
            if (!ToolPakNum(v[0], out double n, out e)) return e;
            if (EvalContext.Now is { } now) n = now.AsFirst(Value.Num(step), Value.Num(n)).Number;
            return Value.Num(n >= step ? 1 : 0);
        })));

        Reg("BASE", 2, 3, EachOf((v, call) =>
        {
            if (!ToNum(v[0], out double n, out var e) || !ToNum(v[1], out double radix, out e)) return e;
            double least = 0;
            bool given = !Omitted(v, call, 2);
            if (given && !ToNum(v[2], out least, out e)) return e;
            double x = Math.Truncate(n), r = Math.Truncate(radix), length = Math.Truncate(least);
            if (n < 0 || x >= 9007199254740992 || r < 2 || r > 36 || least < 0 || length > 255) return NUM;
            long whole = (long)x, by = (long)r;
            var digits = new StringBuilder();
            do { digits.Insert(0, "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"[(int)(whole % by)]); whole /= by; } while (whole > 0);
            // The number 0 with a least length of 0 has no digit at all; without a least length it has one.
            return Value.Str(x == 0 && given && length == 0 ? "" : digits.ToString().PadLeft((int)length, '0'));
        }));
        // Spaces before the digits are passed over, spaces after them are not: DECIMAL(" FF",16) is 255, "FF " is #NUM!.
        Reg("DECIMAL", 2, 2, Each(v =>
        {
            if (!ToText(v[0], out string text, out var e) || !ToNum(v[1], out double radix, out e)) return e;
            double r = Math.Truncate(radix);
            if (text.Length > 255) return VALUE;
            if (r < 2 || r > 36) return NUM;
            double n = 0;
            // Excel also reads x1F, 0x1F and 1Fh to the base 16, and 101b to the base 2.
            var digits = text.AsSpan().TrimStart(' ').TrimStart('0');
            bool marked = r == 16 && digits.Length > 0 && digits[0] is 'x' or 'X';
            if (marked) digits = digits[1..];
            if (digits.Length > (marked ? 0 : 1) && (r == 16 && digits[^1] is 'h' or 'H' || r == 2 && digits[^1] is 'b' or 'B')) digits = digits[..^1];
            foreach (char ch in digits)
            {
                int digit = DigitValue(ch);
                if (digit >= r) return NUM;
                n = n * r + digit;
            }
            return Real(n);
        }));
        // The form is a number from 0 to 4; TRUE is 0 and FALSE is 4.
        Reg("ROMAN", 1, 2, Each(v =>
        {
            if (!ToNum(v[0], out double n, out var e)) return e;
            double form = 0;
            if (Given(v, 1))
            {
                if (v[1].Kind == ValueKind.Boolean) form = v[1].Number != 0 ? 0 : 4;
                else if (!ToNum(v[1], out form, out e)) return e;
                else form = Math.Truncate(form);
            }
            double x = Math.Truncate(n);
            return x < 0 || x > 3999 || form < 0 || form > 4 ? VALUE : Value.Str(Roman((int)x, (int)form));
        }));
        // Any run of numerals, a smaller one before a larger taken away; spaces around it and a minus sign are allowed.
        Reg("ARABIC", 1, 1, Each(v =>
        {
            if (!ToText(v[0], out string text, out var e)) return e;
            if (text.Length > 255) return VALUE;
            string s = text.Trim().ToUpperInvariant();
            int sign = 1;
            if (s.StartsWith('-'))
            {
                sign = -1;
                s = s[1..];
                if (s.Length == 0) return NUM;
            }
            double n = 0;
            for (int i = 0; i < s.Length; i++)
            {
                int value = RomanValue(s[i]);
                if (value == 0) return VALUE;
                int next = i + 1 < s.Length ? RomanValue(s[i + 1]) : 0;
                n += value < next ? -value : value;
            }
            return Value.Num(sign * n);
        }));

        Reg("PERCENTOF", 2, 2, (ctx, call) =>
        {
            if (!PercentSum(ctx, call.Args[0], out double part, out var e)) return e;
            if (!PercentSum(ctx, call.Args[1], out double all, out e)) return e;
            return ctx.Bordered(all == 0 ? DIV0 : Value.Quotient(part, all), call.Def.Likeness, EvalContext.NextToNothing(all));
        });
    }
}
