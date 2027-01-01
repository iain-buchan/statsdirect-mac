#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// A test as COUNTIF and SUMIF write it: "&gt;5", "&lt;&gt;apple", "a*", 12, or an empty text for empty cells.
/// </summary>
internal readonly struct Criterion
{
    enum Test : byte { Number, Text, Pattern, Logical, Error, Blank, Never, Unsure }

    readonly Test test;
    readonly char op;           // = N < > L G
    readonly double number;
    readonly string text;
    readonly bool emptyText;
    // For a test against text: what Excel might take the text for by a region's rules (a number, a date, a time); else null.
    readonly RegionText? region;
    // What Doubt found for each other text met, so that a column of a few age bands is read once each.
    readonly Dictionary<string, bool>? met;
    /// <summary>How far from the number of the test a number may lie and be the same (EvalContext.Nearby); else fifteen figures decide.</summary>
    public readonly double Near;

    Criterion(Test test, char op, double number, string text, bool emptyText = false, RegionText? region = null)
    {
        this.test = test; this.op = op; this.number = number; this.text = text; this.emptyText = emptyText; this.region = region;
        if (region != null && !region.Word) met = [];
    }

    Criterion(in Criterion of, double near) { this = of; Near = near; }

    /// <summary>The same test in a look at numbers whose last figure may be another in Excel (Weighing.cs).</summary>
    public Criterion In(EvalContext ctx) => ctx.Turn != 0 && test == Test.Number && ctx.Nearby(number) is > 0 and var near ? new Criterion(this, near) : this;

    public RegionText? Region => region;

    internal static Criterion Numeric(char op, double value) => new(Test.Number, op, value, "");
    public bool IsNumberTest => test == Test.Number;
    /// <summary>
    /// A test in order against text with a digit in it ("&gt;1/3/2024", "&lt;1 March"). To Excel that may be a date or a
    /// number by the rules of the user's region, and then every answer changes. Not calculated here.
    /// </summary>
    public bool IsUnsure => test == Test.Unsure;
    /// <summary>Whether some cell could make the answer depend on a region's rules (Doubt).</summary>
    public bool CanDoubt => region != null || (test == Test.Number && op == '=');
    /// <summary>
    /// Whether this cell makes the answer depend on a region's rules. Excel reads the text of a test, and for equality
    /// the text of the cells, as numbers, dates and times where its region's rules allow. So there is doubt where the
    /// test is against text that might be a number somewhere and the cell holds a number it might be, or other text
    /// that might be the same number ("1/3/2024" and "01/03/2024"); and where the test is for a number and the cell
    /// holds text that might be that number ("1,234" for 1234). The same text on both sides is equal everywhere, but
    /// passes "&lt;&gt;" only where the text is a number, since a test against a number lets all text through.
    /// </summary>
    public bool Doubt(ValueKind kind, double cellNumber, string? cellText)
    {
        if (region != null)
        {
            if (kind == ValueKind.Number) return region.MightBe(cellNumber);
            if (kind != ValueKind.Text) return false;
            if (TextOrder.Criteria.Equals(cellText, text)) return op == 'N';
            if (op == 'N') return false;
            if (Value.TryReadNumber(cellText, out double read)) return region.MightBe(read);
            // A date with its month by name is compared with other text as text (the README says so).
            if (met == null) return false;
            if (met.TryGetValue(cellText!, out bool known)) return known;
            var other = RegionText.Read(cellText);
            return met[cellText!] = other != null && !other.Word && RegionText.MightBeSame(region, other);
        }
        if (test != Test.Number || op != '=' || kind != ValueKind.Text || Value.TryReadNumber(cellText, out _)) return false;
        var cell = RegionText.Read(cellText);
        return cell != null && cell.MightBe(number);
    }
    public bool IsPlainTextEquality => test == Test.Text && op == '=';
    /// <summary>The test compares texts, and may count in Value.Unsure that Excel elsewhere might have it otherwise (TextOrder).</summary>
    public bool ComparesTexts => test is Test.Text or Test.Pattern;
    /// <summary>For a cell that passes a test for one text: whether Excel elsewhere might have the two for different texts (TextOrder.SameInDoubt).</summary>
    public bool SameInDoubt(string? cellText) => test == Test.Text && cellText != null && TextOrder.SameInDoubt(cellText, text);
    /// <summary>A test for one number or one text: the rows that pass it are in the index of a column (KeyRows).</summary>
    public bool IsForOneValue => op == '=' && (test == Test.Number || test == Test.Text);
    public char Op => op;
    public double Number => number;
    public string Text => text;

    // An ordinary decimal from a text join. The significand and the power
    // of ten are both exact integers in binary64. A single division therefore
    // rounds exactly as parsing the string. Leave longer numbers, exponents
    // and regional spellings to the general reader.
    static bool DecimalLimit(ReadOnlySpan<char> text, out double limit)
    {
        limit = 0;
        bool negative = text[0] == '-';
        if (negative) text = text[1..];
        if (text.Length is < 3 or > 16) return false;
        int point = -1;
        long digits = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int digit = text[i] - '0';
            if ((uint)digit <= 9) digits = digits * 10 + digit;
            else if (text[i] == '.' && point < 0 && i != 0) point = i;
            else return false;
        }
        if (point < 0 || point == text.Length - 1 || digits == 0) return false;
        limit = Value.Of15(negative ? -digits : digits, point + 1 - text.Length);
        return true;
    }

    public static Criterion Parse(in Value v)
    {
        switch (v.Kind)
        {
            case ValueKind.Number: return new Criterion(Test.Number, '=', v.Number, "");
            case ValueKind.Boolean: return new Criterion(Test.Logical, '=', v.Number, "");
            case ValueKind.Error: return new Criterion(Test.Error, '=', v.Number, "");
            // An empty cell as the test, or nothing between the commas, is a test for 0: empty cells do not pass it.
            case ValueKind.Empty: return new Criterion(Test.Number, '=', 0, "0");
        }
        string s = v.Text;
        char op = '=';
        int skip = 0;
        if (s.StartsWith(">=", StringComparison.Ordinal)) { op = 'G'; skip = 2; }
        else if (s.StartsWith("<=", StringComparison.Ordinal)) { op = 'L'; skip = 2; }
        else if (s.StartsWith("<>", StringComparison.Ordinal)) { op = 'N'; skip = 2; }
        else if (s.StartsWith('>')) { op = '>'; skip = 1; }
        else if (s.StartsWith('<')) { op = '<'; skip = 1; }
        else if (s.StartsWith('=')) { op = '='; skip = 1; }
        // A numeric inequality never compares the spelling of its operand.
        // Avoid a second string for every threshold in a filled column.
        if (op is 'G' or 'L' or '<' or '>' && s.Length > skip)
        {
            if (s.Length == skip + 1 && char.IsAsciiDigit(s[skip])) return Numeric(op, s[skip] - '0');
            if (DecimalLimit(s.AsSpan(skip), out double limit) || Value.TryParseNumber(s.AsSpan(skip), out limit))
                return Numeric(op, limit);
        }
        string rest = s[skip..];
        // "", "=" and "<>" with nothing after them are tests for empty cells. ">", "<", ">=" and "<=" with nothing after
        // them (">"&A1 where A1 is empty) let nothing through.
        if (rest.Length == 0 && op is ('>' or '<' or 'G' or 'L')) return new Criterion(Test.Never, op, 0, "");
        if (rest.Length == 0) return new Criterion(Test.Blank, op == 'N' ? 'N' : op, 0, "", emptyText: skip == 0);
        if (Value.TryReadNumber(rest, out double n, asTest: true)) return new Criterion(Test.Number, op, n, rest);
        // Also in wide letters.
        string word = rest.Length is not (4 or 5) || TextOrder.IsPlain(rest) ? rest : TextOrder.SameKey(rest);
        if (rest.Length == 4 && word.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return new Criterion(Test.Logical, op, 1, "");
        if (rest.Length == 5 && word.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return new Criterion(Test.Logical, op, 0, "");
        if (Value.TryParseError(rest, out var code)) return new Criterion(Test.Error, op, (double)code, "");
        // With no * and no ? in it a test is the text itself, a ~ included. In a pattern a ~ at the end, which stands
        // before nothing, is dropped.
        bool pattern = (op is '=' or 'N') && rest.AsSpan().IndexOfAny('*', '?') >= 0;
        if (pattern) return new Criterion(Test.Pattern, op, 0, EndsInMark(rest) ? rest[..^1] : rest);
        var might = RegionText.Read(rest);
        if (op is not ('=' or 'N') && (Formulas.Region.Here != null ? might != null : rest.AsSpan().IndexOfAnyInRange('0', '9') >= 0)) return new Criterion(Test.Unsure, op, 0, rest);
        return new Criterion(Test.Text, op, 0, rest, region: might);
    }

    /// <summary>Whether a cell that holds nothing passes.</summary>
    public bool MatchesEmpty => test == Test.Blank ? op != 'N' && op is '=' : op == 'N';

    public bool Matches(ValueKind kind, double cellNumber, string? cellText)
    {
        switch (test)
        {
            case Test.Blank:
                // "" passes empty cells and empty text; "=" passes empty cells only; "<>" passes whatever holds something.
                if (op == 'N') return kind != ValueKind.Empty;
                if (op != '=') return false;
                return kind == ValueKind.Empty || (emptyText && kind == ValueKind.Text && cellText!.Length == 0);
            case Test.Number:
                // Numbers that agree to fifteen figures are equal, as with the comparison operators. Text that reads as
                // the number passes "="; "<>" passes all text.
                if (kind == ValueKind.Number) return Compare(Near > 0 && Math.Abs(cellNumber - number) <= Near ? 0 : Value.Order15(cellNumber, number));
                if (kind == ValueKind.Text && op == '=' && Value.TryReadNumber(cellText, out double parsed)) return Value.Order15(parsed, number) == 0;
                return op == 'N';
            case Test.Logical:
                if (kind == ValueKind.Boolean) return Compare(cellNumber.CompareTo(number));
                return op == 'N';
            case Test.Error:
                if (kind == ValueKind.Error) return op == '=' ? cellNumber == number : op == 'N' && cellNumber != number;
                return op == 'N';
            case Test.Pattern:
            {
                bool hit = kind == ValueKind.Text && Like(text, cellText!);
                return op == '=' ? hit : !hit;
            }
            case Test.Never: case Test.Unsure: return false;
            default:
                if (kind != ValueKind.Text) return op == 'N';
                // The same or not by the key of COUNTIF and its kin; before or after as text is ordered (TextOrder).
                if (op is '=' or 'N')
                {
                    bool same = TextOrder.Criteria.Equals(cellText, text);
                    if (same ? TextOrder.SameInDoubt(cellText!, text) : TextOrder.JoinedOnWindows(cellText!, text))
                        Value.Unsure++;
                    return same == (op == '=');
                }
                return Compare(TextOrder.Compare(cellText!, text));
        }
    }

    bool Compare(int c) => op switch { '=' => c == 0, 'N' => c != 0, '<' => c < 0, '>' => c > 0, 'L' => c <= 0, _ => c >= 0 };

    /// <summary>Whether a pattern ends in a ~ that stands before nothing.</summary>
    public static bool EndsInMark(ReadOnlySpan<char> pattern) => (pattern.Length - pattern.TrimEnd('~').Length) % 2 != 0;

    /// <summary>
    /// Excel's wildcards: * for any run of characters, ? for one, ~ before a character that is meant literally.
    /// Count uncertain matches and uncertain misses, including differences in the order of accents.
    /// </summary>
    public static bool Like(ReadOnlySpan<char> pattern, ReadOnlySpan<char> s)
    {
        bool hit = Fits(pattern, s, onWindows: false);
        string? alternatePattern = TextOrder.OrderedMarks(pattern), alternateText = TextOrder.OrderedMarks(s);
        if ((alternatePattern != null || alternateText != null || TextOrder.HoldsApart(pattern) || TextOrder.HoldsApart(s))
            && Fits(alternatePattern == null ? pattern : alternatePattern, alternateText == null ? s : alternateText, onWindows: true) != hit)
            Value.Unsure++;
        return hit;
    }

    /// <summary>Whether a text fits a pattern, here or as Excel for Windows has it (TextOrder.SameLetter).</summary>
    public static bool Fits(ReadOnlySpan<char> pattern, ReadOnlySpan<char> s, bool onWindows)
    {
        int p = 0, i = 0, star = -1, mark = 0;
        while (i < s.Length)
        {
            if (p < pattern.Length)
            {
                char c = pattern[p];
                if (c == '*')
                {
                    if (p + 1 == pattern.Length) return true;       // whatever follows
                    star = p++; mark = i;
                    continue;
                }
                bool literal = false;
                if (c == '~' && p + 1 < pattern.Length) { c = pattern[p + 1]; literal = true; }
                if ((!literal && c == '?') || TextOrder.SameLetter(c, s[i], onWindows))
                {
                    p += literal ? 2 : 1;
                    i++;
                    continue;
                }
            }
            if (star < 0) return false;
            p = star + 1;
            i = ++mark;
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }
}

internal static partial class FunctionTable
{
    static Value Spread(RangeStats s, bool sample, bool root)
    {
        long n = s.Count;
        if (n < (sample ? 2 : 1)) return DIV0;
        return Spread(s.Middle, n, sample, root);
    }

    static Value Spread(in Middle m, long n, bool sample, bool root)
    {
        double v = (m.Squares / (sample ? n - 1 : n)).Value;
        return Real(root ? Value.Scaled(Math.Sqrt(v), m.Power) : Value.Scaled(v, 2.0 * m.Power));
    }

    // A short row of measurements is a common calculated key for MAXIFS.
    // Enter the range exactly once. Keep the ordinary path for other arguments
    // and for any row with an error, a gap or a cell held from analysis.
    static Value SampleDeviation(EvalContext ctx, FuncNode call)
    {
        if (call.Args.Length != 1 || call.Args[0] is not AreaRefNode reference ||
            !reference.TryArea(ctx, out var area) || area.Rows != 1 || area.Cols is < 2 or > 16)
        {
            var all = Numbers(ctx, call, out var early);
            return all == null ? early : Spread(all, sample: true, root: true);
        }
        if (ctx.Blocked || !ctx.Enter(ref area)) return Value.Empty;
        int row = area.Row0;
        if (area.Rows == 1 && area.Cols is >= 2 and <= 16)
        {
            Span<double> data = stackalloc double[area.Cols];
            var read = Agg.New();
            for (int j = 0; j < data.Length; j++)
            {
                var column = area.Sheet.ColOrNull(area.Col0 + j);
                if (column == null || column.AnyDoubt || row >= column.Capacity ||
                    column.Kinds[row] != (byte)ValueKind.Number) break;
                read.Add(data[j] = column.Numbers[row]);
            }
            if (read.Count == data.Length)
            {
                ctx.NoteRead(read);
                return Spread(new Middle(data), read.Count, sample: true, root: true);
            }
        }
        var kept = ctx.Stats(call, 0, area);
        if (kept.A.Error != ErrorCode.None) return Value.Err(kept.A.Error);
        ctx.NoteRead(kept.A);
        return Spread(kept, sample: true, root: true);
    }

    /// <summary>The value met most often and, among those met as often, the one that stands first; not a number when none is met twice.</summary>
    static double MostMet(double[] values)
    {
        var counts = new Dictionary<double, int>();
        foreach (double x in values) counts[x] = counts.GetValueOrDefault(x) + 1;
        int best = 1;
        double mode = double.NaN;
        foreach (double x in values)
            if (counts[x] > best) { best = counts[x]; mode = x; }
        return mode;
    }

    static Fn OfNumbers(Func<RangeStats, Value> f) => (ctx, call) =>
    {
        var s = Numbers(ctx, call, out var early);
        return s == null ? early : f(s);
    };

    /// <summary>
    /// How many whole steps k × steps - first come to, and what is left of the next one; below 0 for a number below 0. The share is taken as
    /// it is written: 0.29 of 100 steps are 29, and not 28.999999999999996. One that is no decimal, as 1/6, is multiplied as a double, so
    /// that a sixth of 6 is 1.
    /// </summary>
    static int StepsOf(double k, int steps, int first, out Written rest)
    {
        rest = default;
        if (WrittenTotal.Reads(k))
        {
            Written at = Written.Of(k) * Written.Of(steps) - Written.Of(first);
            return at.Sign < 0 ? -1 : (int)at.Whole(out rest);
        }
        double place = k * steps - first;
        if (!(place >= 0)) return -1;
        rest = Written.Of(place - Math.Floor(place));
        return (int)Math.Floor(place);
    }

    /// <summary>
    /// The value at the place k × steps - first along the sorted numbers, counted from zero (StepsOf); a part place is read between neighbours.
    /// Where next to nothing is left of the two it may be nothing, as with totals (Written.Left).
    /// </summary>
    static Value AtPlace(double[] sorted, double k, int steps, int first = 0)
    {
        int below = StepsOf(k, steps, first, out Written rest);
        if (below < 0 || below > sorted.Length - 1 || (below == sorted.Length - 1 && !rest.IsZero)) return NUM;
        double a = sorted[below], answer = a, size = Math.Abs(a), off = 0;
        if (!rest.IsZero)
        {
            double b = sorted[below + 1];
            size = Math.Max(size, Math.Abs(b));
            answer = Between(a, b, rest.Rounded());
            // What the numbers may be out by, and the place where the share is no decimal.
            off = size / (1L << 51) + (WrittenTotal.Reads(k) ? 0 : Math.Abs(b / 2 - a / 2) * (steps + 1.0) / (1L << 51));
            if (Math.Abs(answer) < size / 1024) answer = Written.Left((Written.Of(a) * (Written.One - rest) + Written.Of(b) * rest).Rounded(), off, [a, b, k]);
        }
        EvalContext.Now?.MadeOf(size, 0);
        if (EvalContext.Now is not { SumsAs: not 0 } looking)
        {
            if (EvalContext.Now is not { } now) return Value.Num(answer);
            // Excel's own answer, to the last figure: the place counted from one, the number there, and the way to the next, each step a double.
            double along = k * steps + (1 - first), whole = Math.Clamp(Math.Floor(along), 1, sorted.Length);
            double x = sorted[(int)whole - 1], y = sorted[Math.Min((int)whole, sorted.Length - 1)];
            return Value.Num(now.Met(answer, x + (y - x) * (along - whole), size));
        }
        // In the second look at a saved result, what the place and the numbers give as doubles.
        double place = Math.Clamp(k * steps - first, 0, sorted.Length - 1);
        int at = (int)Math.Floor(place), next = Math.Min(at + 1, sorted.Length - 1);
        double given = looking.PlainSums ? sorted[at] + (sorted[next] - sorted[at]) * (place - at) : Between(sorted[at], sorted[next], place - at);
        size = Math.Max(size, Math.Max(Math.Abs(sorted[at]), Math.Abs(sorted[next])));
        return Looked(answer, given, lost: Math.Abs(given - answer) > 16 * off + size * (steps + 1.0) / (1L << 49));

        static double Between(double a, double b, double part)
        {
            Wide step = (Wide)b - a;
            // Two numbers of opposite sign near the largest a cell holds: their distance is too large to hold, the value between them is not.
            return double.IsFinite(step.Hi) ? (a + step * part).Value : a * (1 - part) + b * part;
        }
    }

    static Value Percentile(EvalContext ctx, FuncNode call, bool exclusive, bool quartile)
    {
        var s = Numbers(ctx, call, out var early, 0, 1);
        if (s == null) return early;
        if (!Num(ctx, call.Args[1], out double k, out var error)) return error;
        Value result = PercentileOf(s, k, exclusive, quartile);
        if (quartile || call.Args[1] is ConstNode) return result;
        // Beyond the first and the last of the numbers there is an error.
        double place = exclusive ? k * (s.Count + 1) : k, last = exclusive ? s.Count : 1;
        return ctx.Bordered(result, call.Def.Likeness, Math.Abs(place - (exclusive ? 1 : 0)) < 1E-9 || Math.Abs(place - last) < 1E-9 * last);
    }

    /// <summary>The value a share of the way along the numbers, or so many quarters of the way, by either of Excel's two rules.</summary>
    static Value PercentileOf(RangeStats s, double k, bool exclusive, bool quartile)
    {
        if (quartile)
        {
            if (k < 0) return NUM;
            k = Math.Truncate(k);
            if (exclusive ? k < 1 || k > 3 : k > 4) return NUM;
            k /= 4;
        }
        if (s.Count == 0) return NUM;
        var sorted = s.Sorted;
        if (!exclusive) return k < 0 || k > 1 ? NUM : AtPlace(sorted, k, sorted.Length - 1);
        if (k <= 0 || k >= 1) return NUM;
        return AtPlace(sorted, k, sorted.Length + 1, 1);
    }

    static Value Rank(EvalContext ctx, FuncNode call, bool average)
    {
        if (!Num(ctx, call.Args[0], out double x, out var error)) return error;
        // Among cells only: =RANK(3,IF({1},A1:A6)) is #VALUE!.
        if (!Cells(ctx, call.Args[1], out _, out var notCells)) return notCells;
        var s = Numbers(ctx, call, out var early, 1, 1);
        if (s == null) return early;
        double order = 0;
        if (call.Args.Length > 2)
        {
            Value way = One(ctx, call.Args[2]);
            if (ctx.Blocked) return Value.Empty;
            // No text is an order, not even one that reads as a number.
            if (way.IsText) return VALUE;
            if (!ToNum(way, out order, out error)) return error;
        }
        var (below, belowOrEqual) = ctx.Nearby(x) is > 0 and var near ? s.Position(x, near) : s.Position(x);
        ctx.Selected(ctx.Turn == EvalContext.Together && ctx.Comparing && ctx.Slight &&
            s.MaySeparate(x, ctx.ShiftRadius(x)) ? 1 : 0);
        int ties = belowOrEqual - below;
        if (ties == 0) return NA;
        double first = order != 0 ? below + 1 : s.Count - belowOrEqual + 1;
        return Value.Num(average ? first + (ties - 1) / 2.0 : first);
    }

    static Value NthLargest(EvalContext ctx, FuncNode call, bool largest)
    {
        var s = Numbers(ctx, call, out var early, 0, 1);
        if (s == null) return early;
        if (!Num(ctx, call.Args[1], out double k, out var error)) return error;
        return NthOf(ctx, s, k, largest);
    }

    /// <summary>The largest or the smallest of the numbers but so many.</summary>
    static Value NthOf(EvalContext ctx, RangeStats s, double k, bool largest)
    {
        // A place that is not whole: LARGE takes the next one up, SMALL the one below (LARGE(…,1.5) is the second largest). LARGE counts from the other end, so
        // that a place a hair above a whole number is that number, as in Excel: =LARGE(A1:A9,(0.1+0.2)*10) is the third, not the fourth largest of nine.
        if (!(k >= 1 && k <= s.Count)) return NUM;
        var sorted = s.Sorted;
        int index = (int)Math.Floor(largest ? sorted.Length - k + 1 : k) - 1;
        ctx.Selected(index);
        return Value.Num(sorted[index]);
    }

    /// <summary>
    /// The two lists of CORREL, SLOPE and their kin, value beside value; a pair counts where both are numbers.
    /// <paramref name="yFirst"/>: SLOPE(known_ys, known_xs) names the ys first. In what comes back x is the other one.
    /// </summary>
    static PairStats? Pair(EvalContext ctx, Node first, Node second, bool yFirst, out Value early)
    {
        if (!ListArg(ctx, first, out var one, out early) || !ListArg(ctx, second, out var two, out early)) return null;
        if (one.Count != two.Count) { early = NA; return null; }
        PairStats? p;
        if (one.Cells && two.Cells && one.Rows == two.Rows)
        {
            RangeArea fullA = one.Area, fullB = two.Area, a = fullA, b = fullB;
            if (!ctx.Enter(ref a) || !ctx.Enter(ref b)) return null;
            // The two were written with one shape; they are read down to the last used row of either.
            int rows = Math.Max(a.Rows, b.Rows), cols = Math.Max(a.Cols, b.Cols);
            a = new RangeArea(fullA.Sheet, fullA.Row0, fullA.Col0, fullA.Row0 + rows - 1, fullA.Col0 + cols - 1);
            b = new RangeArea(fullB.Sheet, fullB.Row0, fullB.Col0, fullB.Row0 + rows - 1, fullB.Col0 + cols - 1);
            p = yFirst ? ctx.Cache.Pair(b, a) : ctx.Cache.Pair(a, b);
        }
        else
        {
            var left = one.Read(ctx);
            var right = left == null ? null : two.Read(ctx);
            if (left == null || right == null) return null;
            p = PairOf(left, right, yFirst);
        }
        if (p.Tainted) ctx.TaintedByInput = true;
        if (p.Error != ErrorCode.None) { early = Value.Err(p.Error); return null; }
        return p;
    }

    /// <summary>The same of two arrays: the first error, pair after pair and the first list's before the second's, is the answer.</summary>
    static PairStats PairOf(ArrayValue first, ArrayValue second, bool yFirst)
    {
        var p = new PairStats();
        DoubleList xs = new(), ys = new();
        for (int i = 0; i < first.Count; i++)
        {
            byte one = first.Kinds[i], two = second.Kinds[i];
            if (one == (byte)ValueKind.Error || two == (byte)ValueKind.Error)
            {
                p.Error = (one == (byte)ValueKind.Error ? first : second).Get(i).Error;
                return p;
            }
            if (one != (byte)ValueKind.Number || two != (byte)ValueKind.Number) continue;
            (yFirst ? ys : xs).Add(first.Numbers[i]);
            (yFirst ? xs : ys).Add(second.Numbers[i]);
        }
        p.Work(() => (xs, ys));
        return p;
    }

    /// <summary>
    /// STEYX. Of numbers that lie on a line it is 0. Where they do but for their own rounding, it is what that rounding left: Excel shows
    /// what its arithmetic leaves, which is another number, so this one is for viewing only (LINEST may show zero when every row agrees to cell precision).
    /// </summary>
    static Value AboutLine(PairStats p)
    {
        double error = p.AboutLine;
        if (error != 0 && p.OnLine) Value.Unsure++;
        return Real(error);
    }

    /// <summary>
    /// Whether numbers are all the same. Excel works out their mean in plain numbers: that of 3.83 eleven times lies beside 3.83, so that there is a spread, and a
    /// number where the answer here is an error. Unless the mean is certainly the number itself the error is for viewing only, and so is what is made of it.
    /// The same holds of a spread that says no more than how the numbers were rounded.
    /// </summary>
    static bool IsLevel(in Middle m, RangeStats s)
    {
        bool level = m.Squares.Hi == 0;
        if (level ? !EvalContext.IsSame(s.A.Min, s.Count) : m.AllButLevel(s.Count)) Value.Unsure++;
        return level;
    }

    /// <summary>The same for two lists: whether there is no slope, or no correlation.</summary>
    static bool IsLevel(PairStats p, bool either)
    {
        bool level = either ? p.NoCorrelation : p.NoSlope;
        if (p.N > 1 && (level ? !(p.XSame || (either && p.YSame)) : p.X.AllButLevel(p.N) || (either && p.Y.AllButLevel(p.N)))) Value.Unsure++;
        return level;
    }

    static Fn OfPair(bool yFirst, Func<PairStats, Value> f) => (ctx, call) =>
    {
        var p = Pair(ctx, call.Args[0], call.Args[1], yFirst, out var early);
        return p == null ? early : f(p);
    };

    /// <summary>COUNTIF, SUMIF and AVERAGEIF: a test range and, beside it, a range of values, which takes the test range's shape from its own top left cell.</summary>
    static Value CountOrSumIf(EvalContext ctx, FuncNode call, int what)
    {
        var args = call.Args;
        if (!Cells(ctx, args[0], out var full, out var notCells)) return notCells;
        var tests = full;
        if (ctx.Blocked || !ctx.Enter(ref tests)) return Value.Empty;
        Value criterionValue = One(ctx, args[1]);
        if (ctx.Blocked) return Value.Empty;
        if (criterionValue.IsLong) return VALUE;
        var criterion = Criterion.Parse(criterionValue).In(ctx);
        if (criterion.IsUnsure) return NotCalculatedHere;
        bool testMayMove = what != 0 && ctx.Slight;
        bool separate = what != 0 && args.Length > 2;
        if (separate && args[2] is MissingNode) return VALUE;
        RangeArea values = tests;
        if (separate)
        {
            if (!Cells(ctx, args[2], out var given, out notCells)) return notCells;
            // The values take the shape the tests were written with, from the first cell of the range given. As
            // written, not as far as the tests' worksheet has been used: a test may pass on an empty cell (Codex's
            // review of 19080dc2, finding 17).
            values = new RangeArea(given.Sheet, given.Row0, given.Col0, Math.Min(given.Row0 + full.Rows - 1, Sheet.MaxRows - 1), Math.Min(given.Col0 + full.Cols - 1, Sheet.MaxColumns - 1));
            // Cells that the formula does not name (finding 2).
            if (values.Row1 > given.Row1 || values.Col1 > given.Col1) ctx.ReadBeyond = true;
            if (!ctx.Enter(ref values)) return Value.Empty;
        }
        ctx.Selected(SplitGroup(ctx, tests, criterion) ? 1 : 0);
        ctx.Members = null;
        if (RejectedGroup(ctx, call)) return Value.Empty;
        return ctx.GroupAnswer(testMayMove, GroupIf(ctx, call, what, full, tests, values, criterion, criterionValue));
    }

    // LookAt rejects a changed selection even when the two totals agree.
    // Only during that check, after reading all operands of a whole-cell
    // formula, omit the scan whose answer would be discarded. A caller
    // such as IF, a name or another calculation must never see this empty.
    static bool RejectedGroup(EvalContext ctx, FuncNode call) =>
        ctx.Weighing && ctx.Turn != 0 && ctx.Apart && ctx.SelectionInDoubt &&
        !ctx.Blocked && call.Alone && ctx.Depth == 1;

    static Value GroupIf(EvalContext ctx, FuncNode call, int what, in RangeArea full, in RangeArea tests, in RangeArea values, in Criterion criterion, in Value criterionValue)
    {
        bool large = values.Rows * (long)values.Cols >= RangeCache.KeepFrom, sure = false;
        if (large && tests.Col0 == tests.Col1)
        {
            // How many numbers are above or below one: by its place among them. In a look there is no index of the column's rows, and those that are equal are
            // counted in the same way, unless a text among them might be that number.
            if (what == 0 && criterion.IsNumberTest && (criterion.Op is not ('=' or 'N') || ctx.Turn != 0))
            {
                var s = ctx.Stats(call, 0, tests);
                if (criterion.Op != '=' || s.A.Texts == 0)
                {
                    var (below, belowOrEqual) = s.PositionAsTested(criterion.Number, criterion.Near);
                    return Value.Num(criterion.Op switch
                    {
                        '<' => below, 'L' => belowOrEqual, '>' => s.Count - belowOrEqual, 'G' => s.Count - below,
                        '=' => belowOrEqual - below, _ => full.Rows * (long)full.Cols - (belowOrEqual - below),
                    });
                }
            }
            // Text that a region's rules might read as a number or a date: the column as a whole says whether that matters.
            if (criterion.IsPlainTextEquality && criterion.Region is { } might)
            {
                if (RangeCache.RegionDoubt(ctx.Stats(call, 0, tests), might, criterion.Text)) return NotCalculatedHere;
                sure = true;
            }
        }
        bool clean = large && NoneForViewing(tests) && NoneForViewing(values);
        ulong that = clean && what != 0 && full.Cols == 1 ? RowsThat(ctx, 16 + what, full, [tests, values], [criterion], [criterionValue]) : 0;
        if (that != 0 && ctx.Turn != 0 && ctx.Cache.TryGroup(that, [tests, values], out var kept, out long passed) && Totalled(ctx, what, ref kept, passed, out Value same)) return same;
        // The rows that pass, where the column's index knows them. Only for a range written with one column: the tests may
        // have been cut to one because the others were never used, and the values beside those do not stand in the same rows.
        ReadOnlySpan<int> only = default;
        int unsureFrom = 0;
        var keys = clean && full.Cols == 1 ? tests.Sheet.ColOrNull(tests.Col0) : null;
        bool known = keys != null && RowsThatPass(ctx, criterion, sure, keys, tests.Row0, tests.Row0 + values.Rows - 1, out only, out unsureFrom);
        if (known && what == 0)
        {
            int looked = 0;
            for (int i = unsureFrom; i < only.Length; i++)
            {
                EvalContext.Steps(ref looked);
                if (criterion.SameInDoubt(keys!.Texts![only[i]])) { Value.Unsure++; break; }
            }
            return Value.Num(only.Length);
        }
        if (!clean || (known ? only.Length : values.Rows * (long)values.Cols) < RangeCache.KeepTestedFrom)
            return CountOrSumIn(ctx, what, full, tests, values, criterion, sure, known, only, that);
        // Kept: a column of formulas that adds up a few groups goes through the rows once for each.
        var question = new Tested(what, full, [tests, values], criterion.Near > 0 ? [criterionValue, Value.Num(criterion.Near)] : [criterionValue]);
        if (!ctx.Looking && ctx.Cache.TryTested(ctx, question, out Value answer)) return answer;
        int unsure = Value.Unsure;
        var before = ctx.ByItself();
        answer = CountOrSumIn(ctx, what, full, tests, values, criterion, sure, known, only, that);
        if (Value.Unsure == unsure && !ctx.Looking) ctx.Cache.KeepTested(ctx, question, answer);
        ctx.Rejoin(before);
        return answer;
    }

    /// <summary>
    /// The total or the mean of the numbers a test selected. False: the exact total is not certain from the first time they were gone
    /// through, and they are to be gone through again and kept (GroupTotal.Numbers).
    /// </summary>
    static bool TotalOf(EvalContext ctx, ref GroupTotal group, bool mean, out Value answer)
    {
        ctx.Members = (group.Members, group.Added.Count);
        Running r = group.Added;
        answer = default;
        if (group.Numbers is { } numbers) group.Full = InFull(numbers, r.Sum, mean, ctx.SumsAs != 0);
        else ctx.NoteRead(r.Count, group.Min, group.Max);
        if (group.Full is { } full) answer = Give(ctx, full, r.Sum, r.Sum, mean ? r.Count : 1, r.Size);
        else
        {
            double total = 0;
            if (ctx.SumsAs != 0 || !(mean ? Added.QuickMean(r.Sum, r.Low, r.Off, r.Count, r.Size, out total) : Added.Quick(r, out total))) return false;
            answer = Real(ctx.Met(total, mean ? r.Sum / r.Count : r.Sum, r.Size));
        }
        return true;
    }

    static Added InFull(DoubleList numbers, double excel, bool mean, bool compare) =>
        Added.Of(tally => { foreach (double x in numbers.Items.AsSpan(0, numbers.Count)) tally.Number(x); }, excel, mean ? numbers.Count : 1, compare);

    /// <summary>
    /// The rows from <paramref name="row0"/> to <paramref name="row1"/> of a column that pass a test for one value, by the
    /// column's index. False where the cells have to be looked at one by one. <paramref name="unsureFrom"/>: from this one
    /// of the rows on, some of the texts may not be the same as the test's to Excel elsewhere (Criterion.SameInDoubt says of
    /// which row).
    /// </summary>
    static bool RowsThatPass(EvalContext ctx, scoped in Criterion criterion, bool sure, Column column, int row0, int row1, out ReadOnlySpan<int> rows, out int unsureFrom)
    {
        rows = default;
        unsureFrom = 0;
        return criterion.IsForOneValue && ctx.Cache.RowsOf(column, row1 - row0 + 1) is { } index && index.Find(column, criterion, sure, row0, row1, out rows, out unsureFrom);
    }

    /// <summary>Whether none of the range's columns holds a result for viewing only.</summary>
    static bool NoneForViewing(in RangeArea area)
    {
        for (int c = area.Col0; c <= area.Col1; c++)
            if (area.Sheet.ColOrNull(c) is { AnyDoubt: true }) return false;
        return true;
    }

    /// <summary>
    /// Goes through the cells of one test, and through the values beside them: all, or only those rows that are
    /// <paramref name="known"/> to pass. <paramref name="full"/> is the range of the tests as it is written.
    /// </summary>
    static Value CountOrSumIn(EvalContext ctx, int what, in RangeArea full, in RangeArea tests, in RangeArea values, in Criterion criterion, bool sure, bool known, ReadOnlySpan<int> only, ulong that, DoubleList? kept = null)
    {
        bool watch = criterion.CanDoubt && !sure, doubt = false;
        int taken = 0;
        if (what == 0)
        {
            long count = criterion.MatchesEmpty ? full.Rows * (long)full.Cols - tests.Rows * (long)tests.Cols : 0;
            for (int c = tests.Col0; c <= tests.Col1; c++)
            {
                var column = tests.Sheet.ColOrNull(c);
                int last = column == null ? -1 : Math.Min(tests.Row1, column.Capacity - 1);
                if (column != null && EvalContext.AnyTaint(column, tests.Row0, last)) ctx.TaintedByInput = true;
                for (int r = tests.Row0; r <= tests.Row1; r++)
                {
                    if (r > last) { if (criterion.MatchesEmpty) count += tests.Row1 - r + 1; break; }
                    EvalContext.Steps(ref taken);
                    var kind = (ValueKind)column!.Kinds[r];
                    string? cellText = kind == ValueKind.Text ? column.Texts![r] : null;
                    if (watch && criterion.Doubt(kind, column.Numbers[r], cellText)) doubt = true;
                    if (criterion.Matches(kind, column.Numbers[r], cellText)) count++;
                }
            }
            return doubt ? NotCalculatedHere : Value.Num(count);
        }

        // The two are read side by side as far as the values' worksheet has been used. A test cell beyond the part of
        // its own worksheet that has been used is an empty cell.
        if (kept == null && !known && full.Cols == 1 &&
            NumericGroup(ctx, what, tests, criterion, values, null, null, out var group))
        {
            if (!Totalled(ctx, what, ref group, group.Added.Count, out Value fast))
                return CountOrSumIn(ctx, what, full, tests, values, criterion, sure, known, only, that, new DoubleList());
            if (that != 0) ctx.Cache.KeepGroup(that, group, group.Added.Count);
            return fast;
        }
        GroupTotal total = new() { Numbers = kept };
        for (int j = 0; j < values.Cols; j++)
        {
            var tc = tests.Sheet.ColOrNull(tests.Col0 + j);
            var vc = values.Sheet.ColOrNull(values.Col0 + j);
            if (vc == null) continue;
            int lastTest = tc == null ? -1 : Math.Min(tests.Row1, tc.Capacity - 1);
            int have = Math.Min(values.Rows, vc.Capacity - values.Row0);
            if ((tc != null && EvalContext.AnyTaint(tc, tests.Row0, lastTest)) || EvalContext.AnyTaint(vc, values.Row0, values.Row0 + have - 1)) ctx.TaintedByInput = true;
            for (int k = 0; k < (known ? only.Length : have); k++)
            {
                EvalContext.Steps(ref taken);
                int i = known ? only[k] - tests.Row0 : k;
                if (i >= have) break;
                int tr = tests.Row0 + i, vr = values.Row0 + i;
                byte vk = vc.Kinds[vr];
                // A doubt about two texts matters only where the value beside them counts.
                bool counts = vk is (byte)ValueKind.Number or (byte)ValueKind.Error;
                if (!known)
                {
                    var kind = tr > lastTest ? ValueKind.Empty : (ValueKind)tc!.Kinds[tr];
                    string? cellText = kind == ValueKind.Text ? tc!.Texts![tr] : null;
                    double number = kind == ValueKind.Empty ? 0 : tc!.Numbers[tr];
                    if (watch && criterion.Doubt(kind, number, cellText)) doubt = true;
                    if (!counts || !criterion.Matches(kind, number, cellText)) continue;
                }
                else if (!counts) continue;
                else if (criterion.ComparesTexts && criterion.SameInDoubt(tc!.Texts![tr])) Value.Unsure++;
                if (vk == (byte)ValueKind.Error) return Value.Err((ErrorCode)(int)vc.Numbers[vr]);
                total.Add(vc.Numbers[vr], ((ulong)j << 20) + (uint)i);
            }
        }
        if (doubt) return NotCalculatedHere;
        if (!Totalled(ctx, what, ref total, total.Added.Count, out Value answer)) return CountOrSumIn(ctx, what, full, tests, values, criterion, sure, known, only, that, new DoubleList());
        if (that != 0) ctx.Cache.KeepGroup(that, total, total.Added.Count);
        return answer;
    }

    /// <summary>The answer from what so many rows that passed add up to. False: see TotalOf.</summary>
    static bool Totalled(EvalContext ctx, int what, ref GroupTotal total, long rows, out Value answer)
    {
        answer = what switch
        {
            0 => Value.Num(rows),
            2 when rows == 0 => DIV0,
            3 => Value.Num(rows == 0 ? 0 : total.Min),
            4 => Value.Num(rows == 0 ? 0 : total.Max),
            _ => default,
        };
        return what is 0 or 3 or 4 || (what == 2 && rows == 0) || TotalOf(ctx, ref total, mean: what == 2, out answer);
    }

    /// <summary>
    /// Which rows pass the tests, for a formula with numbers whose last figure may be another in Excel (Weighing.cs), as one number: where that is the
    /// same, the same rows pass, and what they add up to is the same. It is told by the place of each test's number in the order of its
    /// column. 0 where it cannot be told, or where what is added up may itself be another number in a look. <paramref name="shape"/>: the first range as it
    /// is written. <paramref name="areas"/>: those of the tests, each of one column, and last that of the values, which counts nothing where rows are counted.
    /// </summary>
    static ulong RowsThat(EvalContext ctx, int what, in RangeArea shape, ReadOnlySpan<RangeArea> areas, ReadOnlySpan<Criterion> criteria, ReadOnlySpan<Value> given)
    {
        if (ctx.Looking || ctx.Theirs || (ctx.Turn == 0 && !ctx.Slight) || RangeCache.Nothing) return 0;
        ulong key = EvalContext.Mixed((ulong)what);
        At(shape);
        if ((what & 15) != 0)
        {
            if (!RangeCache.SameInEveryLook(areas[^1])) return 0;
            At(areas[^1]);
        }
        for (int t = 0; t < criteria.Length; t++)
        {
            var test = criteria[t];
            At(areas[t]);
            key = EvalContext.Mixed(key + test.Op);
            if (!test.IsNumberTest)
            {
                if (!RangeCache.SameInEveryLook(areas[t])) return 0;
                key = EvalContext.Fold(key, given[t]);
                continue;
            }
            var s = ctx.Cache.Get(areas[t]);
            // A text may be the number of the test. And a range that few formulas ask about is not put in order for them.
            if ((test.Op == '=' && s.A.Texts != 0) || s.GoThrough) return 0;
            var upTo = s.RowsUpTo;
            ulong selected;
            if (test.Op is '<' or 'G' or 'L' or '>')
                selected = upTo[s.OneBoundary(test.Number, test.Near, test.Op is 'L' or '>')];
            else
            {
                var (below, belowOrEqual) = s.PositionAsTested(test.Number, test.Near);
                selected = upTo[belowOrEqual] - upTo[below];
            }
            key = EvalContext.Mixed(EvalContext.Mixed(key + upTo[^1]) + selected);
        }
        return key | 1;

        void At(in RangeArea area)
        {
            key = EvalContext.Mixed(key + (ulong)area.Sheet.Id);
            key = EvalContext.Mixed(key + ((ulong)(uint)area.Col0 << 32 | (uint)area.Row0));
            key = EvalContext.Mixed(key + ((ulong)(uint)area.Col1 << 32 | (uint)area.Row1));
        }
    }

    // Opposite changes in membership may leave a count or a mean unchanged.
    // Check for a group whose members can cross separately, even if a handful
    // of sampled recalculations happens to yield the same aggregate.
    static bool SplitGroup(EvalContext ctx, in RangeArea area, in Criterion test)
    {
        if (ctx.Turn is not (EvalContext.Together or EvalContext.CoarseUp or EvalContext.CoarseDown) ||
            !ctx.Comparing || !test.IsNumberTest || area.Rows == 0 || area.Cols == 0) return false;
        double near = ctx.ShiftRadius(test.Number);
        if (near <= 0) return false;
        for (int c = area.Col0; c <= area.Col1; c++)
        {
            var column = area.Sheet.ColOrNull(c);
            if (column == null || column.SlightCount == 0 || !column.AnySlight(area.Row0, area.Row1)) continue;
            var stats = ctx.Cache.Get(area);
            var (first, end) = stats.Position(test.Number, near);
            if (end - first < 2) return false;
            var (left, right) = stats.Position(test.Number);
            return first != left || end != right ||
                ctx.Turn == EvalContext.Together && stats.MaySeparate(test.Number, near);
        }
        return false;
    }

    // Several observations can tie at a boundary on one machine and split on
    // another. Moving the observations separately can leave a duplicate winner
    // each time. Compare the best certain value with the best possible value,
    // allowing all members of the boundary group to move at once.
    // With two calculated tests on a row, both may also have to change for
    // the row to pass. That matters to counts, totals and means as well.
    static bool JointBoundary(EvalContext ctx, ReadOnlySpan<RangeArea> areas, ReadOnlySpan<Criterion> criteria, int what, FuncNode? call = null)
    {
        bool extreme = what is 3 or 4;
        if (!extreme)
            for (int t = 0; t < criteria.Length; t++)
                if (SplitGroup(ctx, areas[t], criteria[t]) &&
                    !ExcludedTies(ctx, call, areas, criteria, what, t)) return true;
        if (ctx.Turn != EvalContext.Together || !ctx.Comparing || !extreme && criteria.Length < 2) return false;
        // One group with several possible winners, or two separate boundaries
        // each with only one candidate, can defeat the one-at-a-time checks.
        int needed = 2;
        Span<bool> uncertain = criteria.Length <= 16 ? stackalloc bool[criteria.Length] : new bool[criteria.Length];
        uncertain.Clear();
        for (int t = 0; t < criteria.Length; t++)
        {
            ref readonly var test = ref criteria[t];
            ref readonly var area = ref areas[t];
            if (test.Near <= 0 || area.Rows == 0 || area.Cols == 0) continue;
            for (int c = area.Col0; c <= area.Col1; c++)
            {
                var column = area.Sheet.ColOrNull(c);
                if (column == null || column.SlightCount == 0 || !column.AnySlight(area.Row0, area.Row1)) continue;
                var (first, end) = ctx.Cache.Get(area).Position(test.Number, test.Near);
                if (end > first)
                {
                    uncertain[t] = true;
                    needed -= extreme && end - first >= 2 ? 2 : 1;
                }
                break;
            }
        }
        if (needed > 0) return false;

        ref readonly var values = ref areas[^1];
        if (extreme && criteria.Length == 1 && uncertain[0] &&
            RangeStats.TryExtreme(ctx, what, areas[0], values, criteria[0], true, out _, out bool changed))
            return changed;

        double definite = double.NegativeInfinity, possible = double.NegativeInfinity;
        int taken = 0;
        for (int j = 0; j < values.Cols; j++)
        {
            var source = values.Sheet.ColOrNull(values.Col0 + j);
            if (source == null) continue;
            int n = Math.Min(values.Rows, source.Capacity - values.Row0);
            for (int i = 0; i < n; i++)
            {
                EvalContext.Steps(ref taken, criteria.Length);
                int vr = values.Row0 + i;
                var type = (ValueKind)source.Kinds[vr];
                if (what != 0 && type is not (ValueKind.Number or ValueKind.Error)) continue;
                double value = what == 3 ? -source.Numbers[vr] : source.Numbers[vr];
                if (extreme && type == ValueKind.Number && value <= definite && !source.InDoubt(vr)) continue;
                int may = 0;
                bool pass = true;
                for (int t = 0; t < criteria.Length; t++)
                {
                    ref readonly var area = ref areas[t];
                    ref readonly var test = ref criteria[t];
                    var column = area.Sheet.ColOrNull(area.Col0 + j);
                    int r = area.Row0 + i;
                    var kind = column == null || r >= column.Capacity ? ValueKind.Empty : (ValueKind)column.Kinds[r];
                    double number = kind == ValueKind.Empty ? 0 : column!.Numbers[r];
                    if (uncertain[t] && kind == ValueKind.Number && Math.Abs(number - test.Number) <= test.Near)
                    {
                        may++;
                        continue;
                    }
                    if (!test.Matches(kind, number, kind == ValueKind.Text ? column!.Texts![r] : null))
                    {
                        pass = false;
                        break;
                    }
                }
                if (!pass) continue;
                if (!extreme)
                {
                    if (may >= 2) return true;
                    continue;
                }
                if (source.InDoubt(vr) || type == ValueKind.Error) return true;
                if (may != 0) possible = Math.Max(possible, value);
                else definite = Math.Max(definite, value);
            }
        }
        return possible > definite;
    }

    /// <summary>COUNTIFS, SUMIFS, AVERAGEIFS, MINIFS, MAXIFS: several tests that must all pass.</summary>
    static Value ManyIfs(EvalContext ctx, FuncNode call, int what)
    {
        var args = call.Args;
        int first = what == 0 ? 0 : 1;
        if ((args.Length - first) % 2 != 0 || args.Length - first < 2) return VALUE;
        int tests = (args.Length - first) / 2;
        if (tests == 1 && what is 3 or 4) return OneExtreme(ctx, call, what);
        // The ranges of the tests, and last that of the values, or once more the first where rows are counted.
        bool nearby = ctx.Nearby(1) > 0;
        var spare = tests == 2 && ctx.Turn != 0 ? ctx.Cache.TakePair(nearby) : default;
        var areas = spare.Areas ?? new RangeArea[tests + 1];
        var criteria = spare.Tests ?? new Criterion[tests];
        int size = nearby ? 2 * tests : tests;
        var given = spare.Values?.Length == size ? spare.Values : new Value[size];
        RangeArea shape = default;
        for (int t = 0; t < tests; t++)
        {
            if (!Cells(ctx, args[first + 2 * t], out var area, out var notCells)) return notCells;
            if (t == 0) shape = area;
            else if (area.Rows != shape.Rows || area.Cols != shape.Cols) return VALUE;
            if (ctx.Blocked || !ctx.Enter(ref area)) return Value.Empty;
            areas[t] = area;
            Value v = One(ctx, args[first + 2 * t + 1]);
            if (ctx.Blocked) return Value.Empty;
            if (v.IsLong) return VALUE;
            criteria[t] = Criterion.Parse(given[t] = v);
        }
        foreach (var c in criteria)
            if (c.IsUnsure) return NotCalculatedHere;
        // The tests for one value come first, whichever way the rows are gone through: a test that depends on the order of
        // texts, which may be in doubt, is then only made in the rows that pass those.
        for (int t = 1, first1 = 0; t < tests; t++)
        {
            while (first1 < t && criteria[first1].IsForOneValue) first1++;
            if (first1 == t || !criteria[t].IsForOneValue) continue;
            (areas[first1], areas[t]) = (areas[t], areas[first1]);
            (criteria[first1], criteria[t]) = (criteria[t], criteria[first1]);
            (given[first1], given[t]) = (given[t], given[first1]);
        }
        bool testMayMove = what != 0 && ctx.Slight;
        RangeArea values = areas[0];
        if (what != 0)
        {
            if (!Cells(ctx, args[0], out values, out var noValues)) return noValues;
            if (values.Rows != shape.Rows || values.Cols != shape.Cols) return VALUE;
            if (!ctx.Enter(ref values)) return Value.Empty;
        }
        areas[tests] = values;
        if (nearby)
        {
            // How near counts too for what is kept of these tests.
            for (int t = 0; t < tests; t++) given[tests + t] = Value.Num((criteria[t] = criteria[t].In(ctx)).Near);
        }
        ctx.Selected(JointBoundary(ctx, areas, criteria, what, call) ? 1 : 0);
        ctx.Members = null;
        if (RejectedGroup(ctx, call)) return Value.Empty;
        return ctx.GroupAnswer(testMayMove, ManyIfsReady(ctx, what, shape, areas, criteria, given));
    }

    // A filled column can ask about the same range thousands of times, including
    // the checks for last-figure changes. Only a scan needs arrays it can retain.
    static Value OneExtreme(EvalContext ctx, FuncNode call, int what)
    {
        var args = call.Args;
        if (!Cells(ctx, args[1], out var keys, out var notCells)) return notCells;
        var shape = keys;
        if (ctx.Blocked || !ctx.Enter(ref keys)) return Value.Empty;
        Value given = One(ctx, args[2]);
        if (ctx.Blocked) return Value.Empty;
        if (given.IsLong) return VALUE;
        var test = Criterion.Parse(given);
        if (test.IsUnsure) return NotCalculatedHere;
        bool testMayMove = ctx.Slight;
        if (!Cells(ctx, args[0], out var values, out var noValues)) return noValues;
        if (values.Rows != shape.Rows || values.Cols != shape.Cols) return VALUE;
        if (!ctx.Enter(ref values)) return Value.Empty;
        bool nearby = ctx.Nearby(1) > 0;
        if (nearby) test = test.In(ctx);
        ctx.Selected(JointBoundary(ctx, [keys, values], [test], what) ? 1 : 0);
        ctx.Members = null;
        if (shape.Cols == 1 && shape.Rows == values.Rows &&
            RangeStats.TryExtreme(ctx, what, keys, values, test, false, out double best, out _))
            return ctx.GroupAnswer(testMayMove, Value.Num(best));
        return ctx.GroupAnswer(testMayMove, ManyIfsReady(ctx, what, shape, [keys, values], [test],
            nearby ? [given, Value.Num(test.Near)] : [given]));
    }

    static Value ManyIfsReady(EvalContext ctx, int what, in RangeArea shape, RangeArea[] areas,
        Criterion[] criteria, Value[] given)
    {
        int tests = criteria.Length;
        ref readonly var values = ref areas[tests];
        int rows = values.Rows, cols = shape.Cols;
        if (what == 0) foreach (var area in areas) rows = Math.Max(rows, area.Rows);
        else
            // The worksheet of the values may have been used less far down than that of a test. No row adds anything there, but
            // a cell for viewing only counts there as it does further up, however far each of the two has been used.
            foreach (var area in areas)
                for (int c = area.Col0; c <= area.Col1 && area.Rows > rows; c++)
                    if (area.Sheet.ColOrNull(c) is { } column && EvalContext.AnyTaint(column, area.Row0 + rows, area.Row1)) rows = area.Rows;
        long looks = rows * (long)cols;
        bool clean = looks >= RangeCache.KeepFrom;
        foreach (var area in areas) clean = clean && NoneForViewing(area);
        ulong that = clean && cols == 1 ? RowsThat(ctx, 32 + what, shape, areas, criteria, given) : 0;
        if (that != 0 && ctx.Turn != 0 && ctx.Cache.TryGroup(that, areas, out var kept, out long passed) && Totalled(ctx, what, ref kept, passed, out Value same))
        {
            if (tests == 2) ctx.Cache.ReturnPair(areas, criteria, given);
            return same;
        }
        // Of the tests for one value whose rows the index of their column knows, the one with the fewest: the others are
        // looked at in those rows alone.
        ReadOnlySpan<int> only = default;
        bool unsureRows = false;
        int by = -1;
        if (clean && cols == 1)
            for (int t = 0; t < tests; t++)
                if (areas[t].Sheet.ColOrNull(areas[t].Col0) is { } column &&
                    RowsThatPass(ctx, criteria[t], false, column, areas[t].Row0, areas[t].Row0 + rows - 1, out var found, out int unsureFrom) &&
                    (by < 0 || found.Length < only.Length)) { only = found; by = t; unsureRows = unsureFrom < found.Length; }
        if (by >= 0) looks = only.Length;
        if (!clean || looks < RangeCache.KeepTestedFrom) return ManyIfsIn(ctx, what, shape, areas, criteria, rows, by, only, unsureRows, that);
        var question = new Tested(3 + what, shape, areas, Array.Exists(criteria, c => c.Near > 0) ? [.. given, .. Array.ConvertAll(criteria, c => Value.Num(c.Near))] : given);
        if (!ctx.Looking && ctx.Cache.TryTested(ctx, question, out Value answer)) return answer;
        int unsure = Value.Unsure;
        var before = ctx.ByItself();
        answer = ManyIfsIn(ctx, what, shape, areas, criteria, rows, by, only, unsureRows, that);
        if (Value.Unsure == unsure && !ctx.Looking) ctx.Cache.KeepTested(ctx, question, answer);
        ctx.Rejoin(before);
        return answer;
    }

    /// <summary>
    /// Goes through the rows of several tests: all, or where <paramref name="by"/> is one of the tests, only those that are known
    /// to pass that one. <paramref name="areas"/> are the ranges of the tests and last that of the values.
    ///
    /// A doubt about two texts (their order, or whether Excel elsewhere has them for the same) counts only in a row
    /// that every other test lets through, and where the value beside it counts: whichever test is written first, and
    /// by the index as cell by cell.
    /// </summary>
    static Value ManyIfsIn(EvalContext ctx, int what, in RangeArea shape, RangeArea[] areas, Criterion[] criteria, int rows, int by, ReadOnlySpan<int> only, bool unsureRows, ulong that, DoubleList? kept = null)
    {
        int tests = criteria.Length, cols = shape.Cols;
        var values = areas[tests];
        if (kept == null && by < 0 && cols == 1 && rows == areas[0].Rows &&
            NumericGroup(ctx, what, areas[0], criteria[0], values, areas, criteria, out var group))
        {
            if (!Totalled(ctx, what, ref group, group.Added.Count, out Value fast))
                return ManyIfsIn(ctx, what, shape, areas, criteria, rows, by, only, unsureRows, that, new DoubleList());
            if (that != 0) ctx.Cache.KeepGroup(that, group, group.Added.Count);
            return fast;
        }
        bool watch = false, doubt = false;
        foreach (var c in criteria) watch |= c.CanDoubt;
        bool texts = false;
        foreach (var c in criteria) texts |= c.ComparesTexts;
        bool allPassEmpty = true;
        foreach (var c in criteria) allPassEmpty &= c.MatchesEmpty;
        GroupTotal total = new() { Numbers = kept };
        long n = 0;
        var tested = new Column?[tests];
        int taken = 0;
        for (int j = 0; j < cols; j++)
        {
            for (int t = 0; t < tests; t++) tested[t] = areas[t].Sheet.ColOrNull(areas[t].Col0 + j);
            var vc = what == 0 ? null : values.Sheet.ColOrNull(values.Col0 + j);
            int reach = by >= 0 ? only.Length : Reach();
            if (what == 0 && allPassEmpty) n += rows - reach;
            for (int k = 0; k < reach; k++)
            {
                EvalContext.Steps(ref taken, tests);
                int i = by >= 0 ? only[k] - areas[by].Row0 : k;
                bool pass = true, inDoubt = false, mightPass = false;
                int before = texts ? Value.Unsure : 0;
                for (int t = 0; t < tests && pass; t++)
                {
                    if (t == by) continue;
                    var column = tested[t];
                    int r = areas[t].Row0 + i;
                    var kind = column == null || r >= column.Capacity ? ValueKind.Empty : (ValueKind)column.Kinds[r];
                    if (column != null && r < column.Capacity && column.InDoubt(r)) ctx.TaintedByInput = true;
                    string? cellText = kind == ValueKind.Text ? column!.Texts![r] : null;
                    // A row in doubt by one test counts as in doubt only if every other test lets it through.
                    if (watch && criteria[t].Doubt(kind, kind == ValueKind.Empty ? 0 : column!.Numbers[r], cellText)) { inDoubt = true; continue; }
                    int asked = texts ? Value.Unsure : 0;
                    pass = criteria[t].Matches(kind, kind == ValueKind.Empty ? 0 : column!.Numbers[r], cellText);
                    if (!pass && texts && Value.Unsure != asked) pass = mightPass = true;
                }
                int vr = values.Row0 + i;
                bool held = what != 0 && vc != null && vr < vc.Capacity;
                // A cell for viewing only makes the answer one, also where it is passed over for what it holds.
                if (pass && held && vc!.InDoubt(vr)) ctx.TaintedByInput = true;
                if (!pass || (what != 0 && (!held || vc!.Kinds[vr] is not ((byte)ValueKind.Number or (byte)ValueKind.Error))))
                {
                    if (texts) Value.Unsure = before;
                    if (pass && inDoubt) doubt = true;
                    continue;
                }
                if (unsureRows && criteria[by].SameInDoubt(tested[by]!.Texts![areas[by].Row0 + i])) Value.Unsure++;
                if (mightPass) continue;
                if (inDoubt) { doubt = true; continue; }
                if (what == 0) { n++; continue; }
                if (vc!.Kinds[vr] == (byte)ValueKind.Error) return Value.Err((ErrorCode)(int)vc.Numbers[vr]);
                total.Add(vc.Numbers[vr], ((ulong)j << 20) + (uint)i);
                n++;
            }

            // How many rows of this column are looked at one by one, so that a whole worksheet takes as long as the
            // cells it keeps. Behind the end of a column whose test an empty cell fails, no row passes; where empty
            // cells pass every test, all rows pass behind the last end. A cell for viewing only further down is
            // looked at as any other is.
            int Reach()
            {
                int to = allPassEmpty ? End(vc, values.Row0) : rows;
                for (int t = 0; t < tests; t++)
                {
                    int end = End(tested[t], areas[t].Row0);
                    if (allPassEmpty) to = Math.Max(to, end);
                    else if (!criteria[t].MatchesEmpty) to = Math.Min(to, end);
                }
                for (int t = 0; t < tests; t++)
                    if (tested[t] is { } column && EvalContext.AnyTaint(column, areas[t].Row0 + to, areas[t].Row0 + rows - 1)) return rows;
                return to;
            }
            int End(Column? column, int from) => column == null ? 0 : Math.Clamp(column.Capacity - from, 0, rows);
        }
        if (what == 0 && allPassEmpty) n += shape.Rows * (long)shape.Cols - rows * (long)cols;
        if (doubt) return NotCalculatedHere;
        if (!Totalled(ctx, what, ref total, n, out Value answer)) return ManyIfsIn(ctx, what, shape, areas, criteria, rows, by, only, unsureRows, that, new DoubleList());
        if (that != 0) ctx.Cache.KeepGroup(that, total, n);
        return answer;
    }

    // SUMPRODUCT((A1:A1000>D1)*B1:B1000) or a second comparison. Keep both comparisons
    // on the normal path (including the checks for a change in a last figure).
    static bool ProductColumn(EvalContext ctx, Node n, out int count)
    {
        count = 0;
        if (n is BinaryNode { Op: '>' or '<' or 'L' or 'G' or '=' or 'N', Right: CellRefNode or ConstNode { Value.IsNumber: true } } test) n = test.Left;
        if (n is not AreaRefNode || !n.TryArea(ctx, out var area) || area.Cols != 1) return false;
        count = area.Rows;
        return count >= 64;
    }

    static Value MaskedProduct(EvalContext ctx, BinaryNode product)
    {
        ctx.Depth++;
        Value left = ctx.OneOf(product.Left);
        Value right = ctx.OneOf(product.Right);
        ctx.Depth--;
        ctx.FoldIn('*');
        if (ctx.Blocked) return Value.Empty;
        ctx.ListForCells = true;
        if (left.Kind != ValueKind.Array || left.AsArray.Kinds.AsSpan().ContainsAnyExcept((byte)ValueKind.Boolean))
            return Other();
        var mask = left.AsArray;
        int count = mask.Count;
        double[] values;
        int offset = 0;
        if (right.Kind == ValueKind.Array && right.AsArray.Count == count && !right.AsArray.Kinds.AsSpan().ContainsAnyExcept((byte)ValueKind.Boolean))
        {
            values = right.AsArray.Numbers;
        }
        else if (right.Kind == ValueKind.Range)
        {
            var area = right.AsRange.Area;
            var c = area.Sheet.ColOrNull(area.Col0);
            if (area.Rows != count || c == null || c.Capacity <= area.Row1 || c.Kinds.AsSpan(area.Row0, count).ContainsAnyExcept((byte)ValueKind.Number)) return Other();
            if (EvalContext.AnyTaint(c, area.Row0, area.Row1)) ctx.TaintedByInput = true;
            offset = area.Row0;
            values = c.Numbers;
            ctx.Holding.Take(9L * count);
        }
        else return Other();
        // Charge the same space as for multiplication, even though the array of products
        // need never exist. Every non-zero factor of the comparison is exactly one.
        ctx.Holding.Take(9L * count);
        ctx.Tick();
        var flags = mask.Numbers;
        if (right.Kind == ValueKind.Array && ctx.SumsAs == 0)
        {
            // Two comparisons: a count of at most one worksheet column, exact in any order.
            int i = 0;
            var sum = Vector<double>.Zero;
            for (; i <= count - Vector<double>.Count; i += Vector<double>.Count)
            {
                if ((i & 1023) == 0) EvalContext.Look();
                sum += new Vector<double>(flags, i) * new Vector<double>(values, i);
            }
            double n = System.Numerics.Vector.Sum(sum);
            for (; i < count; i++) n += flags[i] * values[i];
            ctx.NoteRead((long)n, 0, n == 0 ? 0 : 1);
            return Real(ctx.Met(n, n, n));
        }
        double largest = 0;
        Running r = default;
        for (int i = 0; i < count; i++)
        {
            if ((i & 1023) == 0) EvalContext.Look();
            if (flags[i] == 0) continue;
            double x = values[offset + i];
            if (Math.Abs(x) < Value.SmallestKept) { Value.Vanished(x); continue; }
            r.Add(x);
            largest = Math.Max(largest, Math.Abs(x));
        }
        ctx.NoteRead(r.Count, 0, largest);
        if (ctx.SumsAs == 0 && Added.Quick(r, out double total)) return Real(ctx.Met(total, r.Sum, r.Size));
        return Give(ctx, Added.Of(tally =>
        {
            for (int i = 0; i < count; i++)
                if (flags[i] != 0 && Math.Abs(values[offset + i]) >= Value.SmallestKept) tally.Number(values[offset + i]);
        }, r.Sum, 1, ctx.SumsAs != 0), r.Sum, r.Sum, 1, r.Size);

        Value Other()
        {
            var array = ctx.Broadcast('*', left, right).AsArray;
            for (int i = 0; i < array.Count; i++)
                if (array.Kinds[i] == (byte)ValueKind.Error) return array.Get(i);
            return ProductsInFull(ctx, [array]);
        }
    }

    static Value SumProduct(EvalContext ctx, FuncNode call)
    {
        var args = call.Args;
        if (args.Length == 1 && args[0] is BinaryNode { Op: '*' } productOf && FilteredProduct(ctx, productOf, out var result)) return result;
        if (args.Length == 1 && args[0] is BinaryNode { Op: '*', Left: BinaryNode } pair &&
            (!ctx.Ordinary || ctx.Zone == Zone.Arrays) && ctx.Depth < EvalContext.LookFrom &&
            ProductColumn(ctx, pair.Left, out int rows) && ProductColumn(ctx, pair.Right, out int other) && rows == other)
            return MaskedProduct(ctx, pair);
        if (args.Length == 2 && args[0].TryArea(ctx, out var a) && args[1].TryArea(ctx, out var b) && a.Rows == b.Rows && a.Rows > 1 && a.Cols == b.Cols && a.Cols == 1)
        {
            // Two columns side by side, the usual case: read straight from the sheet.
            if (ctx.Blocked || !ctx.Enter(ref a) || !ctx.Enter(ref b)) return Value.Empty;
            var ca = a.Sheet.ColOrNull(a.Col0);
            var cb = b.Sheet.ColOrNull(b.Col0);
            // Each column is looked at for itself, whether or not the other holds anything (Codex's review of
            // 19080dc2, finding 6): an error in one is the answer, and a result for viewing only makes the answer one.
            if ((ca != null && EvalContext.AnyTaint(ca, a.Row0, a.Row1)) || (cb != null && EvalContext.AnyTaint(cb, b.Row0, b.Row1))) ctx.TaintedByInput = true;
            if (ca != null)
                for (int i = 0; i < Math.Min(a.Rows, ca.Capacity - a.Row0); i++)
                    if (ca.Kinds[a.Row0 + i] == (byte)ValueKind.Error) return Value.Err((ErrorCode)(int)ca.Numbers[a.Row0 + i]);
            if (cb != null)
                for (int i = 0; i < Math.Min(b.Rows, cb.Capacity - b.Row0); i++)
                    if (cb.Kinds[b.Row0 + i] == (byte)ValueKind.Error) return Value.Err((ErrorCode)(int)cb.Numbers[b.Row0 + i]);
            if (ca == null || cb == null) return Value.Num(0);
            int have = Math.Min(Math.Min(a.Rows, b.Rows), Math.Min(ca.Capacity - a.Row0, cb.Capacity - b.Row0));
            Running r = default;
            for (int i = 0; i < have; i++)
                if (ca.Kinds[a.Row0 + i] == (byte)ValueKind.Number && cb.Kinds[b.Row0 + i] == (byte)ValueKind.Number)
                {
                    double x = ca.Numbers[a.Row0 + i], y = cb.Numbers[b.Row0 + i];
                    r.AddProduct(x, y);
                    // The ordinary result uses the full accumulator. Record
                    // whether the worksheet replay may round differently.
                    if (!ctx.ProductDiffers) ctx.ProductView(x, y, x * y);
                }
            if (ctx.Turn != EvalContext.Totals && !ctx.Looking && Added.Quick(r, out double sure)) return Real(ctx.Met(sure, r.Sum, r.Size));
            if (have <= 0) return Value.Num(0);
            ArrayValue Column(in RangeArea of) => ctx.RangeToArray(new RangeArea(of.Sheet, of.Row0, of.Col0, of.Row0 + have - 1, of.Col0));
            return ProductsInFull(ctx, [Column(a), Column(b)]);
        }
        ArrayValue? product = null;
        var arrays = new List<ArrayValue>(args.Length);
        bool plainRanges = SideBySide(ctx, args, out var given, out var problem);
        if (plainRanges && given.Length == 0) return problem;
        for (int n = 0; n < args.Length; n++)
        {
            var array = plainRanges ? given[n] : ctx.ArrayArg(args[n]);
            if (array == null) return Value.Empty;
            // One empty cell by itself is no array: =SUMPRODUCT(A5) is #VALUE!, and =SUMPRODUCT(A5:A6) is a sum.
            if (array.Count == 1 && array.Get(0).IsEmpty && ctx.AreaOf(args[n], out var alone, out _) && alone.IsSingleCell) return VALUE;
            if (product == null) product = array;
            else if (array.Rows != product.Rows || array.Cols != product.Cols)
            {
                // An error in this array or in one after it comes before their shapes, as in Excel.
                for (; ; array = plainRanges ? given[n] : ctx.ArrayArg(args[n]))
                {
                    if (array == null) return Value.Empty;
                    for (int i = 0; i < array.Count; i++)
                        if (array.Kinds[i] == (byte)ValueKind.Error) return array.Get(i);
                    if (++n == args.Length) return VALUE;
                }
            }
            for (int i = 0; i < array.Count; i++)
                if (array.Kinds[i] == (byte)ValueKind.Error) return array.Get(i);
            arrays.Add(array);
        }
        return ProductsInFull(ctx, arrays.ToArray());
    }

    /// <summary>
    /// SUMPRODUCT of arrays of one shape: the products of what stands in the same place in each, added up. What is no number counts as 0.
    /// Excel rounds every product, factor after factor, and then every addition.
    /// </summary>
    static Value ProductsInFull(EvalContext ctx, ArrayValue[] arrays)
    {
        int count = arrays[0].Count;
        var factors = new double[arrays.Length];
        bool Factors(int i)
        {
            for (int k = 0; k < arrays.Length; k++)
                if ((factors[k] = arrays[k].Kinds[i] == (byte)ValueKind.Number ? arrays[k].Numbers[i] : 0) == 0) return false;
            return true;
        }
        Running r = default;
        double excel = 0, largest = 0;
        for (int i = 0; i < count; i++)
        {
            if (!Factors(i)) continue;
            double plain = factors[0];
            if (factors.Length == 1) r.Add(plain);
            else if (factors.Length == 2)
            {
                r.AddProduct(plain, factors[1]);
                plain = ctx.ProductView(plain, factors[1], plain * factors[1]);
            }
            else
            {
                Wide product = plain;
                bool small = false;
                for (int k = 1; k < factors.Length; k++)
                {
                    plain = ctx.ProductView(plain, factors[k], plain * factors[k]);
                    product *= factors[k];
                    small |= Math.Abs(product.Hi) < Running.Vanishing;
                }
                if (small) r.Low = r.Off = double.NaN;
                r.Add(product);
            }
            excel += plain;
            largest = Math.Max(largest, Math.Abs(plain));
        }
        ctx.NoteRead(r.Count, 0, largest);
        if (ctx.SumsAs == 0 && Added.Quick(r, out double total)) return Real(ctx.Met(total, excel, r.Size));
        return Give(ctx, Added.Of(tally => { for (int i = 0; i < count; i++) if (Factors(i)) tally.Product(factors); }, excel, 1, ctx.SumsAs != 0), excel, excel, 1, r.Size);
    }

    /// <summary>
    /// Ranges given side by side to a function in which a cell that is empty in any of them adds nothing. They must
    /// have one shape as written; they are then read no further than the last used row and column of any of them, so
    /// that whole columns can be given. False when an argument is not a plain range. With true, no arrays means that
    /// the function's answer is the problem handed back.
    /// </summary>
    static bool SideBySide(EvalContext ctx, Node[] args, out ArrayValue[] arrays, out Value problem)
    {
        arrays = [];
        problem = Value.Empty;
        var areas = new RangeArea[args.Length];
        int rows = 1, cols = 1;
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].TryArea(ctx, out areas[i])) return false;
            if (areas[i].Rows != areas[0].Rows || areas[i].Cols != areas[0].Cols) { problem = VALUE; return true; }
            var used = areas[i].Used();
            rows = Math.Max(rows, used.Rows);
            cols = Math.Max(cols, used.Cols);
        }
        var read = new ArrayValue[args.Length];
        for (int i = 0; i < args.Length; i++)
        {
            var a = areas[i];
            var part = new RangeArea(a.Sheet, a.Row0, a.Col0, a.Row0 + rows - 1, a.Col0 + cols - 1);
            if (ctx.Blocked || !ctx.Enter(ref part, shaped: true)) return true;
            read[i] = ctx.RangeToArray(part);
        }
        arrays = read;
        return true;
    }

    /// <summary>SUMX2PY2, SUMX2MY2 and SUMXMY2: the sum over the pairs of x² + y², of x² - y² or of (x - y)².</summary>
    enum Squares { Plus, Minus, Difference }

    static Value TwoArrays(EvalContext ctx, FuncNode call, Squares what)
    {
        if (!TwoLists(ctx, call.Args[0], call.Args[1], out var a, out var b, out _, out var early)) return early;
        // An error in the first range comes before any in the second.
        foreach (var cells in (ReadOnlySpan<ArrayValue>)[a, b])
            for (int i = 0; i < cells.Count; i++)
                if (cells.Kinds[i] == (byte)ValueKind.Error) return cells.Get(i);
        Running r = default;
        double excel = 0, largest = 0;
        bool any = false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a.Kinds[i] != (byte)ValueKind.Number || b.Kinds[i] != (byte)ValueKind.Number) continue;
            double x = a.Numbers[i], y = b.Numbers[i];
            any = true;
            largest = Math.Max(largest, Math.Max(Math.Abs(x), Math.Abs(y)));
            if (what == Squares.Difference)
            {
                Wide d = (Wide)x - y, square = d * d;
                excel += (x - y) * (x - y);
                if (square.Hi < Running.Vanishing && d.Hi != 0) r.Low = r.Off = double.NaN;
                r.Add(square);
                continue;
            }
            excel += what == Squares.Plus ? x * x + y * y : x * x - y * y;
            r.AddProduct(x, x);
            r.AddProduct(what == Squares.Plus ? y : -y, y);
        }
        if (!any) return DIV0;
        ctx.NoteRead(r.Count, 0, largest * largest);
        return ctx.SumsAs == 0 && Added.Quick(r, out double total) ? Real(ctx.Met(total, excel, r.Size)) : Give(ctx, InFull(a, b, what, excel, ctx.SumsAs != 0), excel, excel, 1, r.Size);
    }

    static Added InFull(ArrayValue a, ArrayValue b, Squares what, double excel, bool compare) => Added.Of(tally =>
    {
        for (int i = 0; i < a.Count; i++)
        {
            if (a.Kinds[i] != (byte)ValueKind.Number || b.Kinds[i] != (byte)ValueKind.Number) continue;
            double x = a.Numbers[i], y = b.Numbers[i];
            tally.Product(x, x);
            tally.Product(what == Squares.Minus ? -y : y, y);
            if (what != Squares.Difference) continue;
            tally.Product(x, -y);
            tally.Product(x, -y);
        }
    }, excel, 1, compare);

    static void RegisterStatistics()
    {
        Reg("AVERAGE", 1, Any, (ctx, call) =>
        {
            var agg = Agg.New();
            var start = ctx.Here();
            if (!Total(ctx, call, ref agg)) return Value.Empty;
            if (agg.Error != ErrorCode.None) return Value.Err(agg.Error);
            return agg.Count == 0 ? DIV0 : TotalOf(ctx, call, agg, mean: true, start);
        });
        Reg("COUNT", 1, Any, (ctx, call) =>
        {
            var agg = Agg.New();
            return Total(ctx, call, ref agg, counting: true, numbersOnly: true) ? Value.Num(agg.Count) : Value.Empty;
        });
        Reg("COUNTA", 1, Any, (ctx, call) =>
        {
            var agg = Agg.New();
            return Total(ctx, call, ref agg, counting: true) ? Value.Num(agg.Filled) : Value.Empty;
        });
        Reg("COUNTBLANK", 1, 1, (ctx, call) =>
        {
            if (!Cells(ctx, call.Args[0], out var full, out var notCells)) return notCells;
            var area = full;
            if (ctx.Blocked || !ctx.Enter(ref area)) return Value.Empty;
            var s = ctx.Stats(call, 0, area);
            long emptyTexts = 0;
            if (s.A.Texts > 0) emptyTexts = RangeCache.TextCountsOf(s).GetValueOrDefault("");
            return Value.Num(full.Rows * (long)full.Cols - s.A.Filled + emptyTexts);
        });
        Reg("MIN", 1, Any, (ctx, call) =>
        {
            var agg = Agg.New();
            if (!Total(ctx, call, ref agg)) return Value.Empty;
            return agg.Error != ErrorCode.None ? Value.Err(agg.Error) : Value.Num(agg.Count == 0 ? 0 : agg.Min);
        });
        Reg("MAX", 1, Any, (ctx, call) =>
        {
            var agg = Agg.New();
            if (!Total(ctx, call, ref agg)) return Value.Empty;
            return agg.Error != ErrorCode.None ? Value.Err(agg.Error) : Value.Num(agg.Count == 0 ? 0 : agg.Max);
        });
        Reg("STDEV.S|STDEV", 1, Any, SampleDeviation);
        Reg("STDEV.P|STDEVP", 1, Any, OfNumbers(s => Spread(s, sample: false, root: true)));
        Reg("VAR.S|VAR", 1, Any, OfNumbers(s => Spread(s, sample: true, root: false)));
        Reg("VAR.P|VARP", 1, Any, OfNumbers(s => Spread(s, sample: false, root: false)));
        Reg("DEVSQ", 1, Any, OfNumbers(s => s.Count == 0 ? NUM : Real(Value.Scaled(s.Middle.Squares.Value, 2.0 * s.Middle.Power))));
        Reg("AVEDEV", 1, Any, OfNumbers(s => s.Count == 0 ? NUM : Real(s.Kept(1, t =>
        {
            Middle m = t.Middle;
            Adder total = default;
            foreach (double x in t.Values) total.Add(Math.Abs(m.From(x).Value));
            return Value.Scaled(total.Value / t.Count, m.Power);
        }))));
        Reg("GEOMEAN", 1, Any, OfNumbers(s => s.Count == 0 || s.A.Min <= 0 ? NUM : Real(s.Kept(2, t =>
        {
            // Each number as one between 1 and 2 times a power of two: the logarithms of large and small numbers would leave fewer figures.
            double total = 0;
            long powers = 0;
            foreach (double x in t.Values)
            {
                int power = Math.ILogB(x);
                powers += power;
                total += Math.Log(Math.ScaleB(x, -power));
            }
            long whole = Math.DivRem(powers, t.Count, out long over);
            return Value.Scaled(Math.Exp((total + over * Math.Log(2)) / t.Count), whole);
        }))));
        Reg("HARMEAN", 1, Any, OfNumbers(s => s.Count == 0 || s.A.Min <= 0 ? NUM : Real(s.Kept(3, t =>
        {
            // The smallest number over each of them, both taken from the same power of two: no quotient is above 1, however small the
            // numbers are. One that is too large for a double beside the smallest adds nothing that would be seen.
            int power = Math.ILogB(t.A.Min);
            Wide least = Math.ScaleB(t.A.Min, -power), total = default;
            foreach (double x in t.Values)
            {
                double by = Math.ScaleB(x, -power);
                if (double.IsFinite(by)) total += least / by;
            }
            return Value.Scaled((least * t.Count / total).Value, power);
        }))));
        Reg("MEDIAN", 1, Any, OfNumbers(s => s.Count == 0 ? NUM : AtPlace(s.Sorted, 0.5, s.Sorted.Length - 1)));
        Reg("MODE.SNGL|MODE", 1, Any, (ctx, call) =>
        {
            double mode;
            // One range: its mode is kept with what else is known of it.
            if (call.Args.Length == 1 && call.Args[0].TryArea(ctx, out var area) && !area.IsSingleCell)
            {
                if (ctx.Blocked || !ctx.Enter(ref area)) return Value.Empty;
                var s = ctx.Stats(call, 0, area);
                if (s.A.Error != ErrorCode.None) return Value.Err(s.A.Error);
                mode = s.Count == 0 ? double.NaN : ctx.Turn == EvalContext.Together ? MostMet(ctx.Merged(s.Values)) : s.Kept(4, t => MostMet(t.Values));
            }
            else
            {
                var values = ModeNumbers(ctx, call, out var early);
                if (values == null) return early;
                mode = MostMet(ctx.Merged(values));
            }
            return double.IsNaN(mode) ? NA : Value.Num(mode);
        });
        Reg("SKEW", 1, Any, OfNumbers(s =>
        {
            long n = s.Count;
            if (n < 3) return DIV0;
            Middle m = s.Middle;
            if (IsLevel(m, s)) return DIV0;
            return Real(s.Kept(5, t => m.Cubes(t.Values, n - 1) * n / ((n - 1.0) * (n - 2.0))));
        }));
        Reg("SKEW.P", 1, Any, OfNumbers(s =>
        {
            long n = s.Count;
            if (n < 3) return DIV0;
            Middle m = s.Middle;
            if (IsLevel(m, s)) return DIV0;
            return Real(s.Kept(6, t => m.Cubes(t.Values, n) / n));
        }));
        Reg("KURT", 1, Any, OfNumbers(s =>
        {
            long n = s.Count;
            if (n < 4) return DIV0;
            Middle m = s.Middle;
            if (IsLevel(m, s)) return DIV0;
            return Real(s.Kept(7, t => m.Kurtosis(t.Values)));
        }));
        Reg("LARGE", 2, 2, (ctx, call) => NthLargest(ctx, call, largest: true));
        Reg("SMALL", 2, 2, (ctx, call) => NthLargest(ctx, call, largest: false));
        Reg("RANK.EQ|RANK", 2, 3, (ctx, call) => Rank(ctx, call, average: false));
        Reg("RANK.AVG", 2, 3, (ctx, call) => Rank(ctx, call, average: true));
        Reg("PERCENTILE.INC|PERCENTILE", 2, 2, (ctx, call) => Percentile(ctx, call, exclusive: false, quartile: false));
        Reg("PERCENTILE.EXC", 2, 2, (ctx, call) => Percentile(ctx, call, exclusive: true, quartile: false));
        Reg("QUARTILE.INC|QUARTILE", 2, 2, (ctx, call) => Percentile(ctx, call, exclusive: false, quartile: true));
        Reg("QUARTILE.EXC", 2, 2, (ctx, call) => Percentile(ctx, call, exclusive: true, quartile: true));
        Reg("PERCENTRANK.INC|PERCENTRANK", 2, 3, (ctx, call) => PercentRank(ctx, call, exclusive: false));
        Reg("TRIMMEAN", 2, 2, (ctx, call) =>
        {
            var s = Numbers(ctx, call, out var early, 0, 1);
            if (s == null) return early;
            if (!Num(ctx, call.Args[1], out double share, out var error)) return error;
            if (share < 0 || share >= 1 || s.Count == 0) return NUM;
            var sorted = s.Sorted;
            int drop = StepsOf(share, sorted.Length, 0, out _) / 2;
            ctx.MadeOf(sorted[drop], sorted[sorted.Length - 1 - drop]);
            return PlainTotal(ctx, sorted[drop..(sorted.Length - drop)], mean: true);
        });
        Reg("STANDARDIZE", 3, 3, (ctx, call) =>
        {
            if (!Num(ctx, call.Args[0], out double x, out var error) || !Num(ctx, call.Args[1], out double mean, out error) || !Num(ctx, call.Args[2], out double sd, out error)) return error;
            if (sd <= 0) return NUM;
            return Real(Deviations(x, mean, sd));
        });
        Reg("FISHER", 1, 1, F1(x => Math.Abs(x) >= 1 ? NUM : Value.Num(Math.Atanh(x))));
        Reg("FISHERINV", 1, 1, F1(x => Value.Num(Math.Tanh(x))));

        Reg("CORREL|PEARSON", 2, 2, OfPair(false, p => IsLevel(p, either: true) ? DIV0 : Real(p.Correlation)));
        Reg("RSQ", 2, 2, OfPair(true, p => IsLevel(p, either: true) ? DIV0 : Real(p.Explained)));
        Reg("SLOPE", 2, 2, OfPair(true, p => IsLevel(p, either: false) ? DIV0 : Real(p.Slope)));
        Reg("INTERCEPT", 2, 2, OfPair(true, p => IsLevel(p, either: false) ? DIV0 : Real(p.At(0))));
        Reg("COVARIANCE.P|COVAR", 2, 2, OfPair(false, p => p.N == 0 ? DIV0 : Real(p.Covariance(p.N))));
        Reg("COVARIANCE.S", 2, 2, OfPair(false, p => p.N < 2 ? DIV0 : Real(p.Covariance(p.N - 1))));
        Reg("STEYX", 2, 2, OfPair(true, p => p.N < 3 || IsLevel(p, either: false) ? DIV0 : AboutLine(p)));
        Reg("FORECAST.LINEAR|FORECAST", 3, 3, (ctx, call) =>
        {
            if (!Num(ctx, call.Args[0], out double x, out var error)) return error;
            var p = Pair(ctx, call.Args[1], call.Args[2], yFirst: true, out var early);
            if (p == null) return early;
            return IsLevel(p, either: false) ? DIV0 : Real(p.At(x));
        });
        Reg("SUMPRODUCT", 1, Any, SumProduct);
        Reg("SUMXMY2", 2, 2, (ctx, call) => TwoArrays(ctx, call, Squares.Difference));
        Reg("SUMX2MY2", 2, 2, (ctx, call) => TwoArrays(ctx, call, Squares.Minus));
        Reg("SUMX2PY2", 2, 2, (ctx, call) => TwoArrays(ctx, call, Squares.Plus));

        Reg("COUNTIF", 2, 2, (ctx, call) => CountOrSumIf(ctx, call, 0));
        Reg("SUMIF", 2, 3, (ctx, call) => CountOrSumIf(ctx, call, 1));
        Reg("AVERAGEIF", 2, 3, (ctx, call) => CountOrSumIf(ctx, call, 2));
        Reg("COUNTIFS", 2, Any, (ctx, call) => ManyIfs(ctx, call, 0));
        Reg("SUMIFS", 3, Any, (ctx, call) => ManyIfs(ctx, call, 1));
        Reg("AVERAGEIFS", 3, Any, (ctx, call) => ManyIfs(ctx, call, 2));
        Reg("MINIFS", 3, Any, (ctx, call) => ManyIfs(ctx, call, 3));
        Reg("MAXIFS", 3, Any, (ctx, call) => ManyIfs(ctx, call, 4));
    }
}
