#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace StatsDirect.Formulas;

internal static partial class FunctionTable
{
    // One calculated comparison, one fixed filter, and optionally a fixed
    // measure. Never move an addition or treat a zero weight as an exclusion.
    static bool FilteredProduct(EvalContext ctx, BinaryNode expression, out Value answer)
    {
        answer = default;
        if (ctx.Blocked || ctx.Theirs || ctx.Looking || ctx.Depth >= EvalContext.LookFrom - 2 ||
            ctx.Ordinary && ctx.Zone != Zone.Arrays) return false;
        bool sum = expression.Right is AreaRefNode;
        // A positive integer repeated once per selected worksheet row has
        // an exact running sum up to this bound, including a full column.
        double factor = expression.Right is ConstNode { Value.IsNumber: true } m ? m.Value.Number : 0;
        bool scaled = factor is >= 1 and <= 100_000_000 && factor == Math.Truncate(factor);
        if ((sum || scaled ? expression.Left : expression) is not BinaryNode { Op: '*', Left: BinaryNode key, Right: BinaryNode fixedTest } ||
            key.Op is not ('G' or 'L' or '>' or '<') || fixedTest.Op is not ('G' or 'L' or '>' or '<') ||
            key.Left is not AreaRefNode || key.Right is not CellRefNode || fixedTest.Left is not AreaRefNode ||
            fixedTest.Right is not ConstNode { Value.IsNumber: true } literal ||
            !key.Left.TryArea(ctx, out var keys) || keys.Cols != 1 || keys.Rows < 64 ||
            !key.Right.TryArea(ctx, out var cell) || cell.Sheet != keys.Sheet || cell.Col0 != keys.Col0 ||
            cell.Row0 < keys.Row0 || cell.Row0 > keys.Row1 ||
            !fixedTest.Left.TryArea(ctx, out var gate) || !FixedNumbers(gate, keys.Rows)) return false;
        var weights = gate;
        if (sum && (!expression.Right.TryArea(ctx, out weights) || !FixedNumbers(weights, keys.Rows))) return false;
        if (keys.Sheet.ColOrNull(keys.Col0) is not { AnyDoubt: false } column || column.Capacity <= keys.Row1 ||
            (column.View is { Shown: not 0 } shown ? shown.Kinds : column.Kinds)
                .AsSpan(keys.Row0, keys.Rows).ContainsAnyExcept((byte)ValueKind.Number)) return false;
        if (sum)
        {
            ref readonly var limits = ref ctx.Cache.Get(weights).A;
            if (limits.Min <= -1E14 || limits.Max >= 1E14) return false;
        }
        // Read every operand even if the filter passes no rows. In particular
        // this waits for the same precedents and records disputed room reads.
        bool before = ctx.Slight;
        ctx.Slight = false;
        var source = ctx.OneOf(key.Left);
        var limit = ctx.OneOf(key.Right);
        ctx.FoldIn(key.Op);
        bool moving = ctx.Slight;
        ctx.OneOf(fixedTest.Left);
        ctx.OneOf(literal);
        ctx.FoldIn(fixedTest.Op);
        ctx.FoldIn('*');
        if (sum || scaled) { ctx.OneOf(expression.Right); ctx.FoldIn('*'); }
        ctx.Again(before);
        if (ctx.Blocked) { answer = Value.Empty; return true; }
        if (!limit.IsNumber || source.Kind != ValueKind.Range || column.AnyDoubt ||
            column.Kinds.AsSpan(keys.Row0, keys.Rows).ContainsAnyExcept((byte)ValueKind.Number))
        {
            ctx.TaintedByFunction = true;
            answer = NotCalculatedHere;
            return true;
        }
        ctx.ListForCells = true;
        int n = keys.Rows;
        // Match the original peak. Both comparisons hold their result
        // while the product is formed. Together also budgets for AsFirst.
        ctx.Holding.Take((moving && ctx.Turn == EvalContext.Together ? 36L : 27L) * n);
        ctx.Tick();
        var stats = ctx.Cache.Get(keys);
        double x = limit.Number, near = moving ? ctx.Nearby(1) : 0;
        var filter = Criterion.Numeric(fixedTest.Op, literal.Value.Number);
        if (near > 0 && ctx.Comparing && stats.MaySeparate(x, ctx.ShiftRadius(x)) &&
            !OutsideFilter(ctx, keys, cell, x, ctx.ShiftRadius(x), gate, filter))
        {
            ctx.Apart = ctx.SelectionInDoubt = true;
            ctx.Comparing = false;
        }
        bool below = key.Op is '<' or 'L', less = fixedTest.Op is '<' or 'L';
        var fixedStats = ctx.Cache.Get(gate);
        int words = (n + 31) / 32;
        var first = ctx.OriginalFilter(words);
        bool index = first == null && !RangeCache.Nothing && stats.Owner != null && !stats.GoThrough && !fixedStats.GoThrough;
        int rank = 0;
        double cut = index ? ProductCut(stats, key.Op, x, near, out rank) : 0;
        double end = index ? ProductCut(fixedStats, fixedTest.Op, filter.Number, 0, out _) : 0;
        var values = weights.Sheet.ColOrNull(weights.Col0)!.Numbers;
        var gates = gate.Sheet.ColOrNull(gate.Col0)!.Numbers;
        var numbers = column.Numbers;
        var previous = ctx.FirstFilter;
        RangeStats.Mask group;
        if (index && previous != null && ctx.SameFilter(previous.Group.Rows) && previous.Keys == keys && previous.Gate == gate &&
            previous.Weights == weights && previous.Sum == sum && previous.Below == below &&
            previous.Less == less && previous.End == end && previous.Rank == rank &&
            RangeCache.Unchanged(gate, previous.Stamp) && RangeCache.Unchanged(weights, previous.Stamp) &&
            stats.InOrder(previous.Order, numbers, keys.Row0, n))
            group = previous.Group;
        else if (!index || !stats.TryMask(gate, weights, below, less, sum, cut, end, out group))
        {
            int[] rows = first ?? new int[words];
            Running total = default;
            double largest = 0;
            int passed = 0;
            if (index && ctx.Turn == 0 &&
                stats.TrySelection(rank, below, gate, end, less, false, rows, out int count, out _))
            {
                passed = count;
                if (sum)
                {
                    for (int w = 0; w < words; w++)
                    {
                        if ((w & 31) == 0) EvalContext.Look();
                        for (uint bits = (uint)rows[w]; bits != 0; bits &= bits - 1)
                        {
                            int i = 32 * w + BitOperations.TrailingZeroCount(bits);
                            double weight = values[weights.Row0 + i];
                            if (weight == 0) continue;
                            total.Add(weight);
                            largest = Math.Max(largest, Math.Abs(weight));
                        }
                    }
                }
            }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    if ((i & 1023) == 0) EvalContext.Look();
                    if (first == null)
                    {
                        double k = numbers[keys.Row0 + i], g = gates[gate.Row0 + i];
                        if (index ? ((k < cut) != below) | ((g < end) != less) :
                            Lower(k, key.Op, x, near) != below || Lower(g, fixedTest.Op, filter.Number, 0) != less) continue;
                        rows[i >> 5] |= 1 << (i & 31);
                    }
                    else if ((first[i >> 5] & (1 << (i & 31))) == 0) continue;
                    passed++;
                    if (!sum) continue;
                    double weight = values[weights.Row0 + i];
                    if (weight == 0) continue;
                    total.Add(weight);
                    largest = Math.Max(largest, Math.Abs(weight));
                }
            }
            group = new(rows, passed, total, largest);
            if (index) stats.RememberMask(cut, group);
        }
        // Membership is a choice in its own right. A count, a total or
        // even both can stay unchanged when two observations trade places.
        ctx.Selected(group.Rows, columns: false, Way.Groups);
        if (index && ctx.Turn == 0 && moving && n <= 100_000 && stats.Owner != null && stats.ManyMasks)
            ctx.FirstFilter = new(keys, gate, weights, below, less, sum, end, rank, stats.Owner.ClockForMasks,
                stats.KeyRows(), group);
        if (!sum)
        {
            double unit = scaled ? factor : 1;
            double value = group.Count * unit;
            ctx.NoteRead(group.Count, 0, group.Count == 0 ? 0 : unit);
            answer = Real(ctx.Met(value, value, value));
            return true;
        }
        var r = group.Total;
        ctx.NoteRead(r.Count, 0, group.Largest);
        if (Added.Quick(r, out double exact))
            answer = Real(ctx.Met(exact, r.Sum, r.Size));
        else
        {
            var of = weights.Row0;
            answer = Give(ctx, Added.Of(tally =>
            {
                for (int i = 0; i < n; i++)
                    if ((group.Rows[i >> 5] & (1 << (i & 31))) != 0 && values[of + i] != 0)
                        tally.Number(values[of + i]);
            }, r.Sum), r.Sum, r.Sum, 1, r.Size);
        }
        return true;
    }

    // A formula below the data, or one replaced by a literal, leaves
    // storage for flags and formulas in the column. Inspect just the range.
    static bool FixedNumbers(in RangeArea area, int n) =>
        area.Cols == 1 && area.Rows == n &&
        area.Sheet.ColOrNull(area.Col0) is { HasLeast: false } c && c.Capacity > area.Row1 &&
        (c.Flags == null || !c.Flags.AsSpan(area.Row0, n).ContainsAnyExcept((byte)0)) &&
        (c.Formulas == null || !c.Formulas.AsSpan(area.Row0, n).ContainsAnyExcept(0)) &&
        !c.Kinds.AsSpan(area.Row0, n).ContainsAnyExcept((byte)ValueKind.Number);

    // A different count is a different selection. For sums of literal weights
    // the same rows can differ by roundoff only. If M is the largest magnitude,
    // n additions have error at most gamma(n) * n * M. Allow 1e-14 per step
    // (more than 40 binary64 epsilons) on the entire range, even for a mean.
    // A larger gap requires review immediately. Never use this bound to accept
    // a result, or for a calculation surrounding the aggregate.
    internal static bool NeedsFilterReview(EvalContext ctx, Node root, double gap)
    {
        if (root is not FuncNode f) return false;
        Node measure;
        var args = f.Args;
        switch (f.Def.Name)
        {
            // Ranks are whole or half positions. At the default precision the
            // percent rank of a member of the actual range changes in steps
            // of .001. A different position requires review, not a new set
            // of rounding trials on every member of the range. Leave
            // interpolated percentiles and explicit precision to those trials.
            case "RANK" or "RANK.EQ" or "RANK.AVG":
                return gap >= 0.5;
            case "PERCENTRANK" or "PERCENTRANK.INC" or "PERCENTRANK.EXC":
                return gap >= 0.0005 && args is [AreaRefNode set, CellRefNode point] &&
                    set.TryArea(ctx, out var data) && point.TryArea(ctx, out var member) &&
                    data.Sheet == member.Sheet && data.Cols == 1 && member.Col0 == data.Col0 &&
                    member.Row0 >= data.Row0 && member.Row0 <= data.Row1 &&
                    data.Sheet.ColOrNull(data.Col0) is { } source && member.Row0 < source.Capacity &&
                    source.Kinds[member.Row0] == (byte)ValueKind.Number;
            case "MATCH" or "XMATCH" or "COUNTIF" or "COUNTIFS":
                return gap >= 1;
            case "SUMIFS" or "AVERAGEIFS" when args.Length >= 3:
                measure = args[0];
                break;
            case "SUMIF" or "AVERAGEIF" when args.Length == 3:
                measure = args[2];
                break;
            case "SUMPRODUCT" when args is [BinaryNode { Op: '*' } pair]:
                if (Test(pair.Left) && Test(pair.Right)) return gap >= 1;
                if (pair.Left is BinaryNode { Op: '*' } masks && Test(masks.Left) && Test(masks.Right) &&
                    pair.Right is ConstNode { Value.IsNumber: true } m && m.Value.Number is >= 1 and <= 100_000_000 &&
                    m.Value.Number == Math.Truncate(m.Value.Number)) return gap >= 1;
                if (pair.Left is not BinaryNode { Op: '*', Left: BinaryNode left, Right: BinaryNode right } ||
                    !Test(left) || !Test(right) || !left.Left.TryArea(ctx, out var keys1) || keys1.Cols != 1 ||
                    !right.Left.TryArea(ctx, out var keys2) || keys2.Cols != 1 || keys1.Rows != keys2.Rows ||
                    pair.Right is not AreaRefNode || !pair.Right.TryArea(ctx, out var column) || column.Rows != keys1.Rows)
                    return false;
                measure = pair.Right;
                break;
            default:
                return false;
        }
        if (measure is not AreaRefNode || !measure.TryArea(ctx, out var area) ||
            area.Rows < 64 || !FixedNumbers(area, area.Rows)) return false;
        if (f.Def.Name is "SUMIF" or "AVERAGEIF" &&
            (args[0] is not AreaRefNode || !args[0].TryArea(ctx, out var keys) || keys.Cols != 1 || keys.Rows != area.Rows))
            return false;
        ref readonly var a = ref ctx.Cache.Get(area).A;
        double max = Math.Max(Math.Abs(a.Min), Math.Abs(a.Max));
        return gap > 1e-14 * area.Rows * area.Rows * max;

        static bool Test(Node node) => node is BinaryNode { Op: 'G' or 'L' or '<' or '>', Left: AreaRefNode, Right: ConstNode or CellRefNode };
    }

    // As in BinaryNode.NumericTest, including its relative equality band.
    static double ProductCut(RangeStats stats, char op, double x, double near, out int rank)
    {
        var a = stats.Sorted;
        int lo = 0, hi = a.Length;
        while (lo < hi)
        {
            int k = (lo + hi) >>> 1;
            if (Lower(a[k], op, x, near)) lo = k + 1;
            else hi = k;
        }
        rank = lo;
        return lo == a.Length ? double.PositiveInfinity : a[lo];
    }

    static bool Lower(double p, char op, double x, double near)
    {
        int order = near > 0 && Math.Abs(p - x) <= near * Math.Max(Math.Abs(p), Math.Abs(x)) ? 0 : Value.Order15(p, x);
        return order < 0 || order == 0 && op is 'L' or '>';
    }

    // The two inequalities retain their order in ManyIfs. Require the
    // actual source address of the cutoff and a constant companion test.
    // Never infer the source from a matching cached or rounded number.
    static bool ExcludedTies(EvalContext ctx, FuncNode? call, ReadOnlySpan<RangeArea> areas,
        ReadOnlySpan<Criterion> criteria, int what, int t)
    {
        if (call == null || criteria.Length != 2 || criteria[t].Op is not ('G' or 'L' or '>' or '<') ||
            criteria[1 - t].Op is not ('G' or 'L' or '>' or '<')) return false;
        int first = what == 0 ? 0 : 1;
        if (call.Args[first + 2 * (1 - t) + 1] is not ConstNode ||
            call.Args[first + 2 * t + 1] is not BinaryNode { Op: '&', Left: ConstNode prefix, Right: CellRefNode pivot } ||
            !prefix.Value.IsText || prefix.Value.Text is not (">" or ">=" or "<" or "<=") ||
            !pivot.TryArea(ctx, out var cell) || cell.Sheet.ColOrNull(cell.Col0) is not { } c ||
            cell.Row0 >= c.Capacity || c.Kinds[cell.Row0] != (byte)ValueKind.Number) return false;
        double p = c.Numbers[cell.Row0];
        if (Value.To15(p, out double alternative) != criteria[t].Number || alternative != 0) return false;
        return OutsideFilter(ctx, areas[t], cell, p, ctx.ShiftRadius(p), areas[1 - t], criteria[1 - t]);
    }

    // Only the row of the cutoff itself can still participate. That
    // comparison is checked as usual. All other rows in the uncertainty
    // interval fail the independent fixed filter, including in a tie.
    static bool OutsideFilter(EvalContext ctx, in RangeArea keys, in RangeArea cell, double x,
        double near, in RangeArea gate, in Criterion filter)
    {
        if (keys.Cols != 1 || !filter.IsNumberTest || !FixedNumbers(gate, keys.Rows) ||
            cell.Sheet != keys.Sheet || cell.Col0 != keys.Col0 || cell.Row0 < keys.Row0 || cell.Row0 > keys.Row1)
            return false;
        var stats = ctx.Cache.Get(keys);
        if (stats.Count != keys.Rows) return false;
        var values = gate.Sheet.ColOrNull(gate.Col0)!.Numbers;
        // Include the whole fifteen-digit tie and the relative comparison
        // band even when the magnitude of a candidate exceeds that of x.
        near = Math.BitIncrement(2 * Math.Max(near, 1e-14 * Math.Abs(x)));
        var plain = Criterion.Numeric(filter.Op, filter.Number);
        bool scan = RangeCache.Nothing || stats.Owner == null || stats.GoThrough;
        var (first, end) = scan ? (0, keys.Rows) : stats.Position(x, near);
        var order = scan ? null : stats.KeyRows();
        var numbers = keys.Sheet.ColOrNull(keys.Col0)!.Numbers;
        for (int k = first; k < end; k++)
        {
            if ((k & 1023) == 0) EvalContext.Look();
            int offset = order == null ? k : order[k];
            if (offset + keys.Row0 == cell.Row0) continue;
            if (scan && (numbers[keys.Row0 + offset] < x - near || numbers[keys.Row0 + offset] > x + near)) continue;
            double value = values[gate.Row0 + offset];
            if (value != filter.Number && Math.Abs(value - filter.Number) <=
                1e-12 * Math.Max(Math.Abs(value), Math.Abs(filter.Number))) return false;
            if (plain.Matches(ValueKind.Number, value, null) || filter.Matches(ValueKind.Number, value, null)) return false;
        }
        return true;
    }
}

internal sealed partial class EvalContext
{
    // One entry for this formula. Only a replay of the very same selection
    // may use it. Other choices and turns use the ordinary mask calculation.
    internal sealed record FirstMask(RangeArea Keys, RangeArea Gate, RangeArea Weights, bool Below,
        bool Less, bool Sum, double End, int Rank, long Stamp, RangeStats.RowMap Order, RangeStats.Mask Group);
    internal FirstMask? FirstFilter;

    internal bool SameFilter(int[] rows)
    {
        if (Turn == 0 || !Comparing || next >= made.Count) return false;
        var first = made[next];
        return first.At == choices && first.By == ByRows && ReferenceEquals(first.Positions, rows);
    }

    // Chose returns the first comparison in the coarse looks. Use those
    // same rows for the summation too: a changed count could otherwise
    // conceal a different OFFSET choice in the surrounding expression.
    internal int[]? OriginalFilter(int words)
    {
        if (Turn is not (CoarseUp or CoarseDown) || !Comparing || next >= made.Count) return null;
        var first = made[next];
        return first.At == choices && first.By == ByRows && first.Positions?.Length == words ? first.Positions : null;
    }
}

internal sealed partial class RangeStats
{
    internal readonly record struct Mask(int[] Rows, int Count, Running Total, double Largest);
    sealed record Masks(RangeArea Gate, RangeArea Weights, bool Below, bool Less, bool Sum, double End, long Stamp)
    {
        internal readonly Dictionary<double, Mask> Results = new();
        internal long Held;
    }
    Masks? masks;
    internal bool ManyMasks => masks?.Results.Count >= 64;

    // A rank alone does not identify a set of rows. Check that the original
    // permutation also sorts this look's keys. Equal cuts then select exactly
    // the same prefix or suffix, even with ties. RangeStats expires with its
    // keys. Remember only the last comparison and never keep an old map alive.
    WeakReference<RowMap>? checkedOrder;
    bool sameOrder;
    internal bool InOrder(RowMap order, double[] values, int start, int n)
    {
        if (checkedOrder != null && checkedOrder.TryGetTarget(out var last) && ReferenceEquals(order, last))
            return sameOrder;
        if (checkedOrder == null) checkedOrder = new(order);
        else checkedOrder.SetTarget(order);
        sameOrder = false;
        for (int k = 1; k < n; k++)
        {
            if ((k & 1023) == 0) EvalContext.Look();
            if (values[start + order[k - 1]] > values[start + order[k]]) return false;
        }
        return sameOrder = true;
    }

    internal bool TryMask(in RangeArea gate, in RangeArea weights, bool below, bool less, bool sum,
        double cut, double end, out Mask group)
    {
        group = default;
        if (Owner == null || RangeCache.Nothing) return false;
        if (masks == null || masks.Gate != gate || masks.Weights != weights || masks.Below != below ||
            masks.Less != less || masks.Sum != sum || masks.End != end || !RangeCache.Unchanged(gate, masks.Stamp) ||
            !RangeCache.Unchanged(weights, masks.Stamp))
        {
            if (masks != null) Took(-masks.Held);
            masks = new(gate, weights, below, less, sum, end, Owner.ClockForMasks);
        }
        return masks.Results.TryGetValue(cut, out group);
    }

    internal void RememberMask(double cut, Mask group)
    {
        if (masks == null || Owner == null || RangeCache.Nothing) return;
        long cost = 32 + (group.Rows.Length + 1) / 2;
        if (masks.Results.Count >= 4096 || masks.Held + cost > 1_000_000 || !Owner.Fits(cost)) return;
        if (masks.Results.TryAdd(cut, group))
        {
            Took(cost);
            masks.Held += cost;
        }
    }
}
