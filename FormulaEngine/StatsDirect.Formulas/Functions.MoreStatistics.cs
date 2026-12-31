#nullable enable
using System;
using System.Collections.Generic;

namespace StatsDirect.Formulas;

/// <summary>
/// More statistics: the functions that count logical values and text (AVERAGEA and its kin), FREQUENCY, MODE.MULT,
/// the two percent ranks and PROB; the counting functions COMBINA, PERMUTATIONA, FACTDOUBLE and MULTINOMIAL; SERIESSUM.
/// As in the distributions, a case in which Excel's answer is not known for certain is not calculated, and the README
/// lists it under "Edges to ask Excel".
/// </summary>
internal static partial class FunctionTable
{
    /// <summary>
    /// The cells of an argument that is a range (no further than the part of the sheet in use) or an array. Null when
    /// the argument is one value, which is then in <paramref name="one"/>, and when cells wait for calculation
    /// (ctx.Blocked says which). <paramref name="reference"/> says that the cells are cells of a sheet, not an array
    /// that was written out or worked out.
    /// </summary>
    static ArrayValue? CellsOf(EvalContext ctx, Node arg, out Value one, out bool reference)
    {
        one = Value.Empty;
        reference = ctx.AreaOf(arg, out var area, out Value v);
        if (ctx.Blocked) return null;
        if (reference) return ctx.Enter(ref area) ? ctx.RangeToArray(area) : null;
        if (v.Kind == ValueKind.Array) return v.AsArray;
        one = v;
        return null;
    }

    /// <summary>An argument of a function that works on lists: the cells of a range, an array, or one value as a list of one.</summary>
    readonly record struct AsList(bool Cells, RangeArea Area, Value Value)
    {
        public int Rows => Cells ? Area.Rows : Value.Kind == ValueKind.Array ? Value.AsArray.Rows : 1;
        public int Cols => Cells ? Area.Cols : Value.Kind == ValueKind.Array ? Value.AsArray.Cols : 1;
        public long Count => Rows * (long)Cols;

        /// <summary>Its values as written; null while cells wait.</summary>
        public ArrayValue? Read(EvalContext ctx)
        {
            if (!Cells) return ctx.ToArray(Value);
            var area = Area;
            return ctx.Enter(ref area, shaped: true) ? ctx.RangeToArray(area) : null;
        }
    }

    /// <summary>
    /// Looks at such an argument. An error that is the whole of it, in a single cell too, is the function's answer, and
    /// so is #VALUE! for a single cell with nothing in it, and for an argument left empty: false then, with the answer
    /// in <paramref name="early"/>, and with nothing there while cells wait.
    /// </summary>
    static bool ListArg(EvalContext ctx, Node arg, out AsList list, out Value early)
    {
        list = default;
        early = Value.Empty;
        bool cells = ctx.AreaOf(arg, out var area, out Value v);
        if (ctx.Blocked) return false;
        if (cells && area.IsSingleCell)
        {
            cells = false;
            v = ctx.ReadCell(area.Sheet, area.Row0, area.Col0);
            if (ctx.Blocked) return false;
        }
        if (!cells && v.IsError) early = v;
        else if (!cells && v.Kind == ValueKind.Empty) early = VALUE;
        else { list = new AsList(cells, area, v); return true; }
        return false;
    }

    /// <summary>
    /// Two lists taken value beside value: as many in each, else #N/A, in the order in which they are written, row after
    /// row, whatever their shapes. Two ranges of one shape are read no further than their worksheets have been used.
    /// </summary>
    static bool TwoLists(EvalContext ctx, Node first, Node second, out ArrayValue a, out ArrayValue b, out AsList written, out Value early)
    {
        a = b = null!;
        written = default;
        if (!ListArg(ctx, first, out var one, out early) || !ListArg(ctx, second, out var two, out early)) return false;
        written = one;
        if (one.Count != two.Count) { early = NA; return false; }
        if (one.Cells && two.Cells && one.Rows == two.Rows)
        {
            RangeArea x = one.Area, y = two.Area, usedX = x.Used(), usedY = y.Used();
            int rows = Math.Max(1, Math.Max(usedX.Rows, usedY.Rows)), cols = Math.Max(1, Math.Max(usedX.Cols, usedY.Cols));
            one = one with { Area = new RangeArea(x.Sheet, x.Row0, x.Col0, x.Row0 + rows - 1, x.Col0 + cols - 1) };
            two = two with { Area = new RangeArea(y.Sheet, y.Row0, y.Col0, y.Row0 + rows - 1, y.Col0 + cols - 1) };
        }
        var left = one.Read(ctx);
        var right = left == null ? null : two.Read(ctx);
        if (left == null || right == null) return false;
        a = left;
        b = right;
        return true;
    }

    /// <summary>
    /// The values of the arguments as AVERAGEA and its kin count them. In a range a number is itself, TRUE is 1, FALSE
    /// and any text are 0, and an empty cell is passed over. Written in the formula, a logical value counts and so
    /// does text that reads as a number; other text is #VALUE!. In an array that is not a range (written out, or
    /// worked out) logical values are passed over, and so is text, but not by AVERAGEA (<paramref name="texts"/>),
    /// which counts it as 0.
    /// </summary>
    static RangeStats? CountingAll(EvalContext ctx, FuncNode call, bool texts, out Value early)
    {
        early = Value.Empty;
        var agg = Agg.New();
        var list = new DoubleList();
        foreach (var arg in call.Args)
        {
            var cells = CellsOf(ctx, arg, out Value one, out bool reference);
            if (cells == null)
            {
                if (ctx.Blocked) return null;
                switch (one.Kind)
                {
                    case ValueKind.Number: case ValueKind.Boolean: agg.Add(one.Number); list.Add(one.Number); break;
                    case ValueKind.Empty: agg.Add(0); list.Add(0); break;
                    case ValueKind.Text:
                        if (!Value.TryReadNumber(one.Text, out double parsed)) { early = Value.NotANumber(one); return null; }
                        agg.Add(parsed); list.Add(parsed);
                        break;
                    default: early = one; return null;
                }
                continue;
            }
            for (int i = 0; i < cells.Count; i++)
            {
                var kind = (ValueKind)cells.Kinds[i];
                if (kind == ValueKind.Number) { agg.Add(cells.Numbers[i]); list.Add(cells.Numbers[i]); continue; }
                if (kind == ValueKind.Error) { early = cells.Get(i); return null; }
                if (kind == ValueKind.Text && (reference || texts)) { agg.Add(0); list.Add(0); }
                else if (kind == ValueKind.Boolean && reference) { double truth = cells.Numbers[i] != 0 ? 1 : 0; agg.Add(truth); list.Add(truth); }
            }
        }
        ctx.NoteRead(agg);
        return new RangeStats(list, agg);
    }

    static Fn OfAll(Func<EvalContext, RangeStats, Value> f, bool texts = false) => (ctx, call) =>
    {
        var s = CountingAll(ctx, call, texts, out var early);
        return s == null ? early : f(ctx, s);
    };

    /// <summary>
    /// The ways of choosing k of n, multiplied out in numbers of twice the figures and rounded once. Each step
    /// multiplies by a quotient of 2 or more, so that the product is beyond the largest number, and the work over,
    /// within some 1,030 steps.
    /// </summary>
    static double Choose(double n, double k)
    {
        k = Math.Min(k, n - k);
        Wide ways = 1;
        for (double i = 1; i <= k && double.IsFinite(ways.Hi); i++) ways *= (Wide)(n - k + i) / i;
        return ways.Value;
    }

    /// <summary>
    /// PERCENTRANK.INC and PERCENTRANK.EXC: where x stands among the numbers, read between two of them when it is not
    /// one of them, and cut off (not rounded) at the places asked for. The inclusive rank runs from 0 at the smallest
    /// number to 1 at the largest; the exclusive one leaves room for one more number at each end.
    /// </summary>
    static Value PercentRank(EvalContext ctx, FuncNode call, bool exclusive)
    {
        var s = Numbers(ctx, call, out var early, 0, 1);
        if (s == null) return early;
        if (!Num(ctx, call.Args[1], out double x, out var error)) return error;
        if (!Num(ctx, call, 2, 3, out double places, out error)) return error;
        if (s.Count == 0) return NA;
        if (places < 1) return NUM;
        var sorted = s.Sorted;
        if (x < sorted[0] || x > sorted[^1]) return NA;
        int n = sorted.Length;
        // One number, and x is that number.
        if (n == 1) return Value.Num(1);
        // Ten to that power is no number any more: Excel divides by it.
        if (places >= 309) return DIV0;
        var (below, belowOrEqual) = s.Position(x);
        // The place of x counted from 0: that of the first number equal to it, or between its two neighbours.
        double place = below;
        if (belowOrEqual == below)
        {
            double lower = sorted[below - 1], upper = sorted[below];
            // Each half of a difference that is too large itself is a number.
            place = below - 1 + (double.IsFinite(upper - lower) ? (x - lower) / (upper - lower) : (x / 2 - lower / 2) / (upper / 2 - lower / 2));
        }
        double share = exclusive ? (place + 1) / (n + 1) : place / (n - 1);
        // A part number of places is cut down; no more places than the fifteen figures a number is read to.
        double scale = 1;
        for (int i = 0; i < Math.Min(Math.Truncate(places), 15); i++) scale *= 10;
        // The product is read to fifteen figures, as Excel reads it: 0.285 times 1000 is 285.
        double cut = Math.Floor(Value.To15(share * scale));
        // Between neighbours that are close together a double has lost figures of the place, and next to a whole number that matters.
        if (belowOrEqual == below)
        {
            double lower = sorted[below - 1], upper = sorted[below];
            if (Math.Abs(share * scale - Math.Round(share * scale)) <= scale * ((Math.Abs(lower) + Math.Abs(upper)) / (upper - lower) + 4) / (1L << 50))
            {
                Written from = Written.Of(lower), width = Written.Of(upper) - from, places15 = Written.Of(scale);
                Written over = (Written.Of(exclusive ? below : below - 1) * width + Written.Of(x) - from) * places15, under = width * Written.Of(exclusive ? n + 1 : n - 1);
                if ((over - under * Written.Of(cut)).Sign < 0 || (over - under * Written.Of(cut + 1)).Sign >= 0) Value.Unsure++;
            }
        }
        // Moving groups of calculated numbers together need not put x at both ends
        // of a near tie. Check the cut at both ends, including in the coarse looks
        // where apparently equal numbers can separate. An exact tie that stays
        // together has one place, that of its first member.
        bool disputed = false;
        if ((ctx.Turn is EvalContext.Together or EvalContext.CoarseUp or EvalContext.CoarseDown) && ctx.ShiftRadius(x) is > 0 and var near)
        {
            var (first, end) = s.Position(x, near);
            if (end > first && (first != below || end != belowOrEqual ||
                ctx.Turn == EvalContext.Together && s.MaySeparate(x, near)))
            {
                double At(int i) => Math.Floor(Value.To15((exclusive ? (i + 1.0) / (n + 1) : (double)i / (n - 1)) * scale));
                disputed = At(first) != cut || At(end - 1) != cut;
            }
        }
        // A change of cut is a discrete choice, even inside an expression that rounds it away.
        ctx.Selected(disputed ? 1 : 0);
        return Value.Num(cut / scale);
    }

    /// <summary>
    /// How many of the numbers fall to each bin: above the next smaller bin and not above this one, each count beside its
    /// bin whatever order they are written in, and at the end what lies above every bin. Of bins that are the same the
    /// first has them all. What is no number is passed over among the data and among the bins (an error too, among these);
    /// with no bin left there is one, 0.
    /// </summary>
    static Value Frequency(EvalContext ctx, FuncNode call)
    {
        if (call.Args[0] is MissingNode || call.Args[1] is MissingNode) return VALUE;
        var cells = CellsOf(ctx, call.Args[0], out Value one, out _);
        if (ctx.Blocked) return Value.Empty;
        if (one.IsError) return one;
        var written = ctx.ArrayArg(call.Args[1], out Value whole);
        if (written == null) return whole;
        var data = cells ?? ArrayValue.Single(one);
        var bins = new List<double>();
        for (int i = 0; i < written.Count; i++)
            if (written.Kinds[i] == (byte)ValueKind.Number) bins.Add(written.Numbers[i]);
        if (bins.Count == 0) bins.Add(0);
        // Where each bin stands once they are in their order of size: the first of those that are the same.
        var places = new int[bins.Count];
        for (int i = 0; i < places.Length; i++) places[i] = i;
        EvalContext.Sort(places, (i, j) => bins[i] != bins[j] ? bins[i].CompareTo(bins[j]) : i.CompareTo(j));
        var result = new ArrayValue(places.Length + 1, 1, allNumbers: true);
        int taken = 0;
        for (int i = 0; i < data.Count; i++)
        {
            EvalContext.Steps(ref taken);
            if (data.Kinds[i] == (byte)ValueKind.Error) return data.Get(i);
            if (data.Kinds[i] != (byte)ValueKind.Number) continue;
            double x = data.Numbers[i];
            int low = 0, high = places.Length;
            while (low < high)
            {
                int middle = (low + high) >>> 1;
                if (x <= bins[places[middle]]) high = middle; else low = middle + 1;
            }
            result.Numbers[low < places.Length ? places[low] : low]++;
        }
        return Value.Arr(result);
    }

    /// <summary>
    /// The numbers of MODE, in the order in which they stand, a block row after row. What is no number is passed over,
    /// written in the formula too. An argument left out is #VALUE!, and so is a single cell with nothing in it. An error
    /// that is a whole argument comes before one in a range or an array.
    /// </summary>
    static double[]? ModeNumbers(EvalContext ctx, FuncNode call, out Value early)
    {
        early = Value.Empty;
        Value inside = Value.Empty;
        var numbers = new List<double>();
        foreach (var arg in call.Args)
        {
            if (!ListArg(ctx, arg, out var list, out Value whole))
            {
                if (ctx.Blocked) return null;
                if (early.Kind == ValueKind.Empty) early = whole;
                continue;
            }
            if (list.Cells) list = list with { Area = list.Area.Used() };
            var cells = list.Read(ctx);
            if (cells == null) { early = Value.Empty; return null; }
            for (int i = 0; i < cells.Count; i++)
                if (cells.Kinds[i] == (byte)ValueKind.Number) numbers.Add(cells.Numbers[i]);
                else if (cells.Kinds[i] == (byte)ValueKind.Error && inside.Kind == ValueKind.Empty) inside = cells.Get(i);
        }
        if (early.Kind == ValueKind.Empty) early = inside;
        return early.Kind == ValueKind.Empty ? [.. numbers] : null;
    }

    /// <summary>
    /// The numbers of GCD, LCM and MULTINOMIAL, whole. Text that reads as a number is that number, in a cell and in an
    /// array too; other text and a logical value are #VALUE!, and the first value of that kind, or error, in the order in
    /// which they stand is the answer. A single empty cell is passed over, but of several cells the empty ones count as 0;
    /// where nothing is left the answer is #VALUE!. Then a number below 0, or above 2^53, is #NUM!.
    /// </summary>
    static List<double>? WholeNumbers(EvalContext ctx, FuncNode call, out Value early)
    {
        early = Value.Empty;
        var numbers = new List<double>();
        foreach (var arg in call.Args)
        {
            if (arg is MissingNode) continue;
            bool reference = ctx.AreaOf(arg, out var area, out Value one);
            if (ctx.Blocked) return null;
            ArrayValue cells;
            if (reference)
            {
                var full = area;
                if (!ctx.Enter(ref area)) return null;
                cells = ctx.RangeToArray(area);
                if (full.IsSingleCell && cells.Kinds[0] == (byte)ValueKind.Empty) continue;
                if (full.Rows > area.Rows || full.Cols > area.Cols) numbers.Add(0);
            }
            else cells = ctx.ToArray(one);
            for (int i = 0; i < cells.Count; i++)
            {
                Value v = cells.Get(i);
                if (v.IsError) { early = v; return null; }
                if (v.Kind == ValueKind.Boolean || !v.TryNumber(out double x)) { early = v.Kind == ValueKind.Boolean ? VALUE : Value.NotANumber(v); return null; }
                numbers.Add(x);
            }
        }
        if (numbers.Count == 0) { early = VALUE; return null; }
        for (int i = 0; i < numbers.Count; i++)
        {
            if (numbers[i] < 0 || Math.Floor(numbers[i]) > 9007199254740992) { early = NUM; return null; }
            numbers[i] = Math.Floor(numbers[i]);
        }
        return numbers;
    }

    static void RegisterMoreStatistics()
    {
        // ---- counting logical values and text ----
        Reg("AVERAGEA", 1, Any, OfAll((ctx, s) => s.Count == 0 ? DIV0 : TotalOf(ctx, s, mean: true), texts: true));
        Reg("MAXA", 1, Any, OfAll((_, s) => Value.Num(s.Count == 0 ? 0 : s.A.Max)));
        Reg("MINA", 1, Any, OfAll((_, s) => Value.Num(s.Count == 0 ? 0 : s.A.Min)));
        Reg("STDEVA", 1, Any, OfAll((_, s) => Spread(s, sample: true, root: true)));
        Reg("STDEVPA", 1, Any, OfAll((_, s) => Spread(s, sample: false, root: true)));
        Reg("VARA", 1, Any, OfAll((_, s) => Spread(s, sample: true, root: false)));
        Reg("VARPA", 1, Any, OfAll((_, s) => Spread(s, sample: false, root: false)));

        // ---- how the numbers are spread ----
        Reg("FREQUENCY", 2, 2, Frequency);
        Reg("MODE.MULT", 1, Any, (ctx, call) =>
        {
            var values = ModeNumbers(ctx, call, out var early);
            if (values == null) return early;
            values = ctx.Merged(values);
            var counts = new Dictionary<double, int>();
            int most = 1;
            foreach (double x in values)
            {
                int met = counts.GetValueOrDefault(x) + 1;
                counts[x] = met;
                if (met > most) most = met;
            }
            if (most < 2) return NA;
            // Every value met that often, in the order in which each first stands.
            var modes = new List<double>();
            foreach (double x in values)
                if (counts[x] == most) { modes.Add(x); counts[x] = 0; }
            var result = new ArrayValue(modes.Count, 1, allNumbers: true);
            for (int i = 0; i < modes.Count; i++) result.Numbers[i] = modes[i];
            return Value.Arr(result);
        });
        Reg("PERCENTRANK.EXC", 2, 3, (ctx, call) => PercentRank(ctx, call, exclusive: true));
        Reg("PROB", 3, 4, (ctx, call) =>
        {
            if (!Num(ctx, call.Args[2], out double low, out var error)) return error;
            // An upper limit left empty between the commas is none; one in an empty cell is 0.
            if (!Num(ctx, call, 3, low, out double high, out error)) return error;
            if (!TwoLists(ctx, call.Args[0], call.Args[1], out var xs, out var ps, out _, out var early)) return early;
            var agg = Agg.New();
            Adder total = default, inside = default;
            long pairs = 0;
            for (int i = 0; i < xs.Count; i++)
            {
                if (xs.Kinds[i] == (byte)ValueKind.Error) return xs.Get(i);
                if (ps.Kinds[i] == (byte)ValueKind.Error) return ps.Get(i);
                // A value without a probability, or a probability without a value, is passed over.
                if (xs.Kinds[i] != (byte)ValueKind.Number || ps.Kinds[i] != (byte)ValueKind.Number) continue;
                double p = ps.Numbers[i];
                pairs++;
                // Excel's description says #NUM! for a probability below 0 or above 1; Excel works on. For viewing only.
                if (p < 0 || p > 1) Value.Unsure++;
                total.Add(p);
                agg.Add(p);
                if (xs.Numbers[i] >= low && xs.Numbers[i] <= high) inside.Add(p);
            }
            if (pairs == 0) return DIV0;
            // The probabilities must add up to 1, to fifteen figures.
            if (Value.To15(total.Value) != 1) return NUM;
            ctx.NoteRead(agg);
            return Value.Num(inside.Value);
        });

        // ---- counting ----
        Reg("COMBINA", 2, 2, F2((nGiven, kGiven) =>
        {
            double n = Math.Truncate(nGiven), k = Math.Truncate(kGiven);
            // Excel works it out as COMBIN of n + k - 1.
            if (nGiven < 0 || kGiven < 0 || n + k - 1 > LargestCount) return NUM;
            if (k == 0) return Value.Num(1);
            return n == 0 ? NUM : Real(Choose(n + k - 1, k));
        }));
        Reg("PERMUTATIONA", 2, 2, F2((nGiven, kGiven) =>
        {
            double n = Math.Truncate(nGiven), k = Math.Truncate(kGiven);
            if (nGiven < 0 || k < 0 || n > LargestCount || k > LargestCount) return NUM;      // -0.5 is refused as the first and 0 as the second
            if (n == 0) return Value.Num(k == 0 ? 1 : 0);
            if (n == 1) return Value.Num(1);
            Wide ways = 1;
            for (double i = 0; i < k && double.IsFinite(ways.Hi); i++) ways *= n;
            return Real(ways.Value);
        }));
        Reg("FACTDOUBLE", 1, 1, F1(x =>
        {
            if (x < -1) return NUM;
            if (x >= 301) return NUM;                       // 300!! is the last below the largest number
            // In numbers of twice the figures, so that the product is right to the last figure of the result.
            Wide product = 1;
            for (double k = Math.Truncate(x); k > 1; k -= 2) product *= k;
            return Real(product.Value);
        }, toolPak: true));
        Reg("MULTINOMIAL", 1, Any, (ctx, call) =>
        {
            var counts = WholeNumbers(ctx, call, out var early);
            if (counts == null) return early;
            // The ways of arranging the first lot among itself, times those of choosing places for each further lot,
            // in numbers of twice the figures.
            double total = 0;
            Wide ways = 1;
            foreach (double k in counts)
            {
                total += k;
                // Excel's description gives the quotient of factorials, and 171! is beyond the largest number.
                if (total > 170) return NUM;
                for (double i = 1; i <= k; i++) ways *= (Wide)(total - k + i) / i;
            }
            return Real(ways.Value);
        });

        // ---- a power series ----
        Reg("SERIESSUM", 4, 4, ForEach((ctx, call) =>
        {
            if (!Plain(0, out double x, out var error) || !Plain(1, out double first, out error) || !Plain(2, out double step, out error)) return error;
            bool Plain(int i, out double number, out Value wrong)
            {
                number = 0;
                wrong = Value.Empty;
                Value v = One(ctx, call.Args[i]);
                return !ctx.Blocked && ToolPakNum(v, out number, out wrong);
            }
            // The coefficients, row after row. An empty cell is no coefficient: the next one takes the power it might have
            // had. One value is read as a number; in a range or an array what is none is #VALUE!, and a logical value anywhere.
            bool cells = ctx.AreaOf(call.Args[3], out var area, out Value one);
            if (ctx.Blocked) return Value.Empty;
            if (cells && area.IsSingleCell)
            {
                cells = false;
                one = ctx.ReadCell(area.Sheet, area.Row0, area.Col0);
                if (ctx.Blocked) return Value.Empty;
            }
            if (!cells && one.Kind == ValueKind.Text)
            {
                if (!Value.TryReadNumber(one.Text, out double parsed)) return Value.NotANumber(one);
                one = Value.Num(parsed);
            }
            if (cells && !ctx.Enter(ref area)) return Value.Empty;
            var given = cells ? ctx.RangeToArray(area) : ctx.ToArray(one);
            var agg = Agg.New();
            DoubleList terms = new(), factors = new(), powers = new();
            // The powers are counted from the first where that is not whole: x^first then stands outside.
            bool whole = first == Math.Floor(first), plain = true;
            double power = first, further = whole ? first : 0, size = 0, gone = 0;
            Far total = default, sizes = default;
            for (int i = 0; i < given.Count; i++)
            {
                var kind = (ValueKind)given.Kinds[i];
                if (kind == ValueKind.Error) return given.Get(i);
                if (kind == ValueKind.Empty) continue;
                if (kind != ValueKind.Number) return VALUE;
                // Nothing to the power of nothing or less.
                if (x == 0 && power <= 0) return NUM;
                // A negative number to a power that is not whole: Excel counts 0 for that. For viewing only.
                bool real = x >= 0 || power == Math.Floor(power);
                if (!real) Value.Unsure++;
                else if (BinaryNode.TooLargeFor(x, power) || power < 0 && BinaryNode.VanishesUnder(x, power)) return NUM;
                double raised = real ? Math.Pow(x, power) : 0, term = given.Numbers[i] * raised;
                terms.Add(term);
                agg.Add(term);
                if (real)
                {
                    factors.Add(given.Numbers[i]);
                    powers.Add(further);
                    if (given.Numbers[i] != 0 && x != 0)
                    {
                        plain &= Middling(given.Numbers[i]) && Middling(raised);
                        Far part = given.Numbers[i] * Far.RaisedTo(x, power);
                        // Below the smallest number that a double holds in full a power loses its figures, and its term with it.
                        if (!Middling(raised)) gone += raised == 0 ? part.Size.Value : Math.Abs(given.Numbers[i]) * double.Epsilon;
                        total += part;
                        sizes += part.Size;
                    }
                }
                size += Math.Abs(term);
                power += step;
                further += step;
            }
            ctx.NoteRead(agg);
            // Excel's own steps lose as much (Loss.Data, of which a unit is a share of 2 to the power of -52).
            if (!plain && ctx.Turn != 0) ctx.MadeOf(Math.Max(sizes.Value, Math.ScaleB(gone, 51)), 0);
            double[] all = factors.ToArray();
            double? InFull() => Written.Sum(Written.Of(x), all, powers.ToArray()) is not var (over, under) ? null
                : whole ? Written.Ratio(over, under) : (Written.Quotient(over, under) * Far.RaisedTo(x, first)).Value;
            return plain ? Left(Added.Total(terms.ToArray()), size, 0, [x, .. all], InFull) : Left(total, sizes, 0, [x, .. all], InFull);
        }, 1 | 2 | 4));
    }
}
