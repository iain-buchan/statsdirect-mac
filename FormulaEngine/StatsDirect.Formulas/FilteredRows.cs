#nullable enable
using System;
using System.Numerics;

namespace StatsDirect.Formulas;

internal sealed partial class RangeStats
{
    // RowsThat needs only one end of PositionAsTested for an inequality.
    // The sorted values belong to this revision of this range. Keep one
    // answer for a fixed second criterion such as "<5".
    (double Number, double Near, bool Upper, int Index, bool Known) boundary;

    internal int OneBoundary(double x, double near, bool upper)
    {
        if (boundary.Known && boundary.Number == x && boundary.Near == near && boundary.Upper == upper)
            return boundary.Index;
        var sorted = Sorted;
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (Value.Order15(sorted[mid], x) < (upper ? 1 : 0)) lo = mid + 1;
            else hi = mid;
        }
        if (near > 0)
        {
            if (upper) lo = Math.Max(lo, Position(x + near).BelowOrEqual);
            else lo = Math.Min(lo, Position(Math.BitDecrement(x - near)).BelowOrEqual);
        }
        boundary = (x, near, upper, lo, true);
        return lo;
    }

    // Repeated cuts of a dense numeric column with an optional fixed filter.
    // The caller has already determined the split using its normal comparison.
    // A key edit discards this RangeStats. Filter edits invalidate only the
    // selected rows. A measure edit invalidates any saved totals.
    sealed record FilteredRows(RangeArea Gate, double Limit, bool Less, long Stamp)
    {
        internal int Uses;
        internal int[]? Counts, Masks;
        internal long Held;
        internal RangeArea Measure;
        internal bool Below;
        internal long Measured;
        internal int Asked;
        internal Subtotal[]? Saved;
    }

    // Only the first pass is shared. The rounding decision and any
    // exact second pass still take place independently for each formula.
    internal struct Subtotal
    {
        internal Running Added;
        internal ulong Members;
        internal double Min, Max;
    }

    FilteredRows? filter;

    // With the same ordered keys and the same fixed second filter, cuts in
    // one direction form nested sets. Equal counts therefore identify the
    // very same rows, including any zero weights. Never share by count
    // across different filters, revisions, directions or measures.
    internal Subtotal[]? RepeatedCut(int rank, bool below, in RangeArea values, int count)
    {
        var f = filter!;
        var prefix = f.Counts!;
        if (Owner == null || count == 0 || prefix[^1] == Area.Rows ||
            (rank == 0 || prefix[rank] != prefix[rank - 1]) &&
            (rank == Area.Rows || prefix[rank] != prefix[rank + 1]) ||
            !RangeCache.SameInEveryLook(values)) return null;
        if (f.Saved == null)
        {
            // Limit extra storage on overlapping ranges and short runs.
            if (++f.Asked < Math.Max(128, prefix[^1] / 8)) return null;
            int entries = Math.Min(prefix[^1] + 1, 16384);
            long charge = entries * 9L;
            if (!Owner.Fits(charge)) return null;
            f.Saved = new Subtotal[entries];
            f.Held += charge;
            Took(charge);
            f.Below = below;
            f.Measure = values;
            f.Measured = Owner.ClockForMasks;
        }
        if (f.Measure != values || f.Below != below) return null;
        if (!RangeCache.Unchanged(values, f.Measured))
        {
            Array.Clear(f.Saved);
            f.Measured = Owner.ClockForMasks;
        }
        return f.Saved;
    }

    // A caller that records a choice supplies its own array. Conditional
    // aggregates without such a record can consume the scratch span immediately.
    internal bool TrySelection(int rank, bool below, in RangeArea gate, double limit, bool less,
        bool countOnly, int[]? destination, out int count, out ReadOnlySpan<int> selected)
    {
        selected = default;
        count = 0;
        int n = Area.Rows;
        bool gated = gate.Sheet != null;
        if (Owner == null || n is <= 0 or > 100_000 || gated && !RangeCache.SameInEveryLook(gate)) return false;
        var f = filter;
        if (f == null || f.Gate != gate || f.Limit != limit || f.Less != less ||
            gated && !RangeCache.Unchanged(gate, f.Stamp))
        {
            if (f != null) Took(-f.Held);
            filter = f = new(gate, limit, less, Owner.ClockForMasks);
        }
        if (f.Counts == null)
        {
            // A handful of related cuts is cheaper to scan. KeepAlways
            // exercises the indexed path from the first question.
            if ((GoneThrough != 0 && ++f.Uses < 65) || !Owner.Fits(n + 1)) return false;
            var rows = KeyRows();
            var keys = Area.Sheet.ColOrNull(Area.Col0)!.Numbers;
            if (!double.IsFinite(keys[Area.Row0 + rows[0]]) ||
                !double.IsFinite(keys[Area.Row0 + rows[n - 1]])) return false;
            var prefix = new int[n + 1];
            var z = gated ? gate.Sheet!.ColOrNull(gate.Col0)!.Numbers.AsSpan(gate.Row0, n) : default;
            for (int k = 0; k < n; k++)
            {
                if ((k & 1023) == 0) EvalContext.Look();
                prefix[k + 1] = prefix[k] + (!gated || (z[rows[k]] < limit) == less ? 1 : 0);
            }
            f.Counts = prefix;
            Took(f.Held = (n + 2) / 2);
        }
        var counts = f.Counts;
        count = below ? counts[rank] : counts[n] - counts[rank];
        if (countOnly) return true;

        // At most 64 cumulative bitmaps. Complete just the partial block
        // for the requested split. Complement within the filter for a suffix.
        int words = (n + 31) / 32, stride = Math.Max(256, (n + 63) / 64);
        int blocks = (n + stride - 1) / stride;
        var order = KeyRows();
        if (f.Masks == null)
        {
            int size = words * (blocks + 2);
            if (!Owner.Fits((size + 1) / 2)) return false;
            var masks = new int[size];
            for (int j = 0; j < blocks; j++)
            {
                var part = masks.AsSpan((j + 1) * words, words);
                masks.AsSpan(j * words, words).CopyTo(part);
                AddRows(part, order, counts, j * stride, Math.Min((j + 1) * stride, n));
            }
            f.Masks = masks;
            f.Held += (size + 1) / 2;
            Took((size + 1) / 2);
        }
        var work = destination != null ? destination.AsSpan() : f.Masks.AsSpan((blocks + 1) * words, words);
        int block = rank / stride;
        f.Masks.AsSpan(block * words, words).CopyTo(work);
        AddRows(work, order, counts, block * stride, rank);
        if (!below)
        {
            var all = f.Masks.AsSpan(blocks * words, words);
            for (int w = 0; w < words; w++) work[w] ^= all[w];
        }
        selected = work;
        return true;
    }

    static void AddRows(Span<int> mask, RowMap order, int[] counts, int start, int end)
    {
        for (int k = start; k < end; k++)
        {
            if ((k & 1023) == 0) EvalContext.Look();
            if (counts[k] == counts[k + 1]) continue;
            int r = order[k];
            mask[r >> 5] |= 1 << (r & 31);
        }
    }
}

internal static partial class FunctionTable
{
    static bool FilteredTotal(EvalContext ctx, int what, in RangeArea keys, int rank, bool below,
        in RangeArea gate, double limit, bool less, in RangeArea values, ReadOnlySpan<double> y, ref GroupTotal total)
    {
        if (what > 2 || ctx.Turn != 0) return false;
        var stats = ctx.Cache.Get(keys);
        if (!stats.TrySelection(rank, below, gate, limit, less, what == 0, null, out int count, out var rows))
            return false;
        if (what == 0) total.Added.Count = count;
        else
        {
            var saved = gate.Sheet != null ? stats.RepeatedCut(rank, below, values, count) : null;
            // For a large range two counts may share a slot. Check the
            // actual count before using it. Empty groups are never saved.
            int slot = count & 16383;
            if (saved != null && saved[slot].Added.Count == count)
            {
                ref var entry = ref saved[slot];
                total.Added = entry.Added;
                total.Members = entry.Members;
                total.Min = entry.Min;
                total.Max = entry.Max;
                return true;
            }
            // Keep the accumulator local while walking the bitmap. This
            // includes zero measures and preserves worksheet order.
            Running added = default;
            double min = 0, max = 0;
            ulong members = 0;
            for (int w = 0; w < rows.Length; w++)
            {
                if ((w & 31) == 0) EvalContext.Look();
                for (uint bits = (uint)rows[w]; bits != 0; bits &= bits - 1)
                {
                    int row = 32 * w + BitOperations.TrailingZeroCount(bits);
                    double x = y[row];
                    if (added.Count == 0) min = max = x;
                    else if (x < min) min = x;
                    else if (x > max) max = x;
                    members += EvalContext.Mixed((uint)row + 1);
                    added.Add(x);
                }
            }
            total.Added = added;
            total.Members = members;
            total.Min = min;
            total.Max = max;
            if (saved != null) saved[slot] = new() { Added = added, Members = members, Min = min, Max = max };
        }
        return true;
    }
}

internal sealed partial class RangeCache
{
    // A repeated precision check can make hundreds of thousands of small
    // temporary arrays. Keep one set per size only on a hit: a miss can
    // retain the actual arrays as part of a Tested key. Nested calls may
    // never borrow buffers still in use by an outer call.
    (RangeArea[]? Areas, Criterion[]? Tests, Value[]? Values) sparePair, spareNearby;

    internal (RangeArea[]? Areas, Criterion[]? Tests, Value[]? Values) TakePair(bool nearby)
    {
        ref var slot = ref (nearby ? ref spareNearby : ref sparePair);
        var result = slot;
        slot = default;
        return result;
    }

    internal void ReturnPair(RangeArea[] areas, Criterion[] tests, Value[] values)
    {
        Array.Clear(areas);
        Array.Clear(tests);
        Array.Clear(values);
        if (values.Length == 4) spareNearby = (areas, tests, values);
        else sparePair = (areas, tests, values);
    }
}
