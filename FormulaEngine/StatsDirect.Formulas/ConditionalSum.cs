#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace StatsDirect.Formulas;

internal static partial class FunctionTable
{
    // SUM(IF(keys > threshold, amounts, 0)). The threshold is one of the keys.
    // No other use of IF, implicit intersection or calculated amount comes here.
    static bool SumFilteredColumn(EvalContext ctx, FuncNode choice, out Value result)
    {
        result = default;
        if (!ctx.Dynamic || ctx.Depth != 1 || ctx.Looking || ctx.Theirs || RangeCache.Nothing ||
            choice.Args is not [BinaryNode { Op: '<' or '>' or 'L' or 'G', Left: AreaRefNode, Right: CellRefNode } test,
                var amounts, ConstNode { Value.IsNumber: true, Value.Number: 0 } otherwise] ||
            !test.Left.TryArea(ctx, out var keys) || keys.Cols != 1 || keys.Rows < 256 ||
            !test.Right.TryArea(ctx, out var cell) || cell.Sheet != keys.Sheet || cell.Col0 != keys.Col0 ||
            cell.Row0 < keys.Row0 || cell.Row0 > keys.Row1 ||
            keys.Sheet.ColOrNull(keys.Col0) is not { AnyDoubt: false } column || column.Capacity <= keys.Row1 ||
            (column.View is { Shown: not 0 } view ? view.Kinds : column.Kinds)
                .AsSpan(keys.Row0, keys.Rows).ContainsAnyExcept((byte)ValueKind.Number)) return false;

        double unit = amounts is ConstNode { Value.IsNumber: true } c ? c.Value.Number : 0;
        bool constant = unit is >= 1 and <= 100_000_000 && unit == Math.Truncate(unit);
        // Under a tight array budget use the original evaluation. It can
        // take less space for a scalar branch than for a range of amounts.
        if (constant && ctx.Holding.Most - ctx.Holding.Bytes - ctx.Holding.Names < 36L * keys.Rows) return false;
        RangeArea values = default;
        if (!constant && (amounts is not AreaRefNode || !amounts.TryArea(ctx, out values) ||
            !FixedNumbers(values, keys.Rows))) return false;

        // A column of unique cutoffs does not need a table of different
        // answers. Each formula can still use its own first selection during
        // the independent checks, if the same rows qualify.
        var original = column.View is { Shown: not 0 } shown ? shown.Numbers : column.Numbers;
        bool repeated = !constant && ctx.Cache.Get(keys).RepeatedKeys(original.AsSpan(keys.Row0, keys.Rows));
        if (!repeated && keys.Rows > 100_000) return false;

        // Read the whole expression on a cache hit too. In particular a pending
        // amount, a disputed spill or a new value of the pivot must still count.
        Value source = ctx.OneOf(test.Left), threshold = ctx.OneOf(test.Right);
        ctx.FoldIn(test.Op);
        bool moving = ctx.Slight;
        Chosen(ctx, amounts, Use.Whole, nought: true);
        Chosen(ctx, otherwise, Use.Whole, nought: true);
        if (ctx.Blocked) return true;
        if (!threshold.IsNumber || source.Kind != ValueKind.Range || column.AnyDoubt ||
            column.Kinds.AsSpan(keys.Row0, keys.Rows).ContainsAnyExcept((byte)ValueKind.Number))
        {
            ctx.TaintedByFunction = true;
            result = NotCalculatedHere;
            return true;
        }
        int n = keys.Rows;
        ctx.Holding.Take((moving ? 36L : 27L) * n);
        ctx.Tick();
        double x = threshold.Number, near = moving ? ctx.Nearby(1) : 0;
        if (moving && ctx.Turn == EvalContext.Together && ctx.Comparing) ctx.CheckBoundary(keys, x);
        var stats = ctx.Cache.Get(keys);
        var numbers = constant ? null : values.Sheet.ColOrNull(values.Col0)!.Numbers;
        int words = (n + 31) / 32;
        var first = ctx.OriginalFilter(words);
        bool below = test.Op is '<' or 'L';
        bool indexed = first == null && stats.Owner != null && !stats.GoThrough;
        int rank = 0;
        double cut = indexed ? ProductCut(stats, test.Op, x, near, out rank) : 0;
        bool keep = indexed && repeated;
        (int[] Rows, Agg Total) group;
        var prior = ctx.FirstSum;
        if (indexed && prior != null && ctx.SameFilter(prior.Rows) && prior.Keys == keys &&
            prior.Values == values && prior.Unit == unit && prior.Below == below && prior.Rank == rank &&
            (constant || RangeCache.Unchanged(values, prior.Stamp)) &&
            stats.InOrder(prior.Order, column.Numbers, keys.Row0, n))
            group = (prior.Rows, prior.Total);
        else if (!keep || !stats.TryConditional(values, below, cut, out group))
        {
            int[] rows = first ?? new int[words];
            Agg total = Agg.New();
            if (indexed && ctx.Turn == 0 &&
                stats.TrySelection(rank, below, default, 0, false, false, rows, out int count, out _))
            {
                bool trailingZero = (rows[^1] & (1 << ((n - 1) & 31))) == 0;
                if (constant)
                {
                    // The positive integer bound above keeps every partial
                    // sum exact. Record the zeros and the final addition too.
                    total.Sum = unit * count;
                    total.Before = trailingZero ? total.Sum : total.Sum - unit;
                    total.Min = count == n ? unit : 0;
                    total.Max = count == 0 ? 0 : unit;
                }
                else
                {
                    // One zero per gap suffices for the extrema. Include
                    // a trailing zero for Excel's final addition, then
                    // restore the full count used by the accuracy checks.
                    for (int w = 0; w < words; w++)
                    {
                        if ((w & 31) == 0) EvalContext.Look();
                        for (uint bits = (uint)rows[w]; bits != 0; bits &= bits - 1)
                        {
                            int i = 32 * w + BitOperations.TrailingZeroCount(bits);
                            if (total.Count < i) { total.Add(0); total.Count = i; }
                            total.Add(numbers![values.Row0 + i]);
                        }
                    }
                    if (trailingZero) total.Add(0);
                }
                total.Count = total.Filled = n;
            }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    if ((i & 1023) == 0) EvalContext.Look();
                    bool selected;
                    if (first == null)
                    {
                        double key = column.Numbers[keys.Row0 + i];
                        selected = (indexed ? key < cut : Lower(key, test.Op, x, near)) == below;
                        if (selected) rows[i >> 5] |= 1 << (i & 31);
                    }
                    else selected = (rows[i >> 5] & (1 << (i & 31))) != 0;
                    // Even a trailing zero can affect Excel's last addition.
                    total.Add(selected ? (constant ? unit : numbers![values.Row0 + i]) : 0);
                }
            }
            group = (rows, total);
            if (keep) stats.KeepConditional(cut, group);
        }
        ctx.Selected(group.Rows, columns: false, Way.Groups);
        if (!repeated && indexed && ctx.Turn == 0 && moving && stats.Owner != null && stats.FrequentSum())
            ctx.FirstSum = new(keys, values, unit, below, rank, stats.Owner.ClockForMasks,
                stats.KeyRows(), group.Rows, group.Total);
        Agg a = group.Total;
        ctx.NoteRead(a);
        if (!Quick(ctx, a, false, out result))
        {
            var rows = group.Rows;
            result = Give(ctx, Added.Of(tally =>
            {
                for (int i = 0; i < n; i++)
                    tally.Number((rows[i >> 5] & (1 << (i & 31))) != 0 ? (constant ? unit : numbers![values.Row0 + i]) : 0);
            }, a.ByExcel), a.ByExcel, a.Sum, 1, a.Size);
        }
        return true;
    }
}

internal sealed partial class EvalContext
{
    internal sealed record SumCheck(RangeArea Keys, RangeArea Values, double Unit, bool Below, int Rank,
        long Stamp, RangeStats.RowMap Order, int[] Rows, Agg Total);
    internal SumCheck? FirstSum;
}

internal sealed partial class RangeStats
{
    int sums;
    internal bool FrequentSum() => sums >= 64 || ++sums >= 64;

    sealed record Conditional(RangeArea Values, bool Below, long Stamp)
    {
        internal readonly Dictionary<double, (int[] Rows, Agg Total)> Totals = [];
        internal long Held;
    }
    Conditional? conditional;
    bool? repeatingKeys;

    internal bool RepeatedKeys(ReadOnlySpan<double> numbers)
    {
        if (repeatingKeys is bool known) return known;
        Span<double> sample = stackalloc double[Math.Min(numbers.Length, 512)];
        numbers[..sample.Length].CopyTo(sample);
        sample.Sort();
        int repeats = 0;
        for (int i = 1; i < sample.Length; i++)
            if (sample[i] == sample[i - 1]) repeats++;
        bool keep = repeats >= sample.Length / 4;
        repeatingKeys = keep;
        return keep;
    }

    internal bool TryConditional(in RangeArea values, bool below, double cut, out (int[] Rows, Agg Total) group)
    {
        if (conditional == null || conditional.Values != values || conditional.Below != below ||
            !RangeCache.Unchanged(values, conditional.Stamp))
        {
            if (conditional != null) Took(-conditional.Held);
            conditional = new(values, below, Owner!.ClockForMasks);
        }
        return conditional.Totals.TryGetValue(cut, out group);
    }

    internal void KeepConditional(double cut, (int[] Rows, Agg Total) group)
    {
        long cost = 32 + (group.Rows.Length + 1) / 2;
        if (conditional == null || Owner == null || conditional.Totals.Count >= 4096 ||
            conditional.Held + cost > 1_000_000 || !Owner.Fits(cost)) return;
        if (conditional.Totals.TryAdd(cut, group))
        {
            Took(cost);
            conditional.Held += cost;
        }
    }
}
