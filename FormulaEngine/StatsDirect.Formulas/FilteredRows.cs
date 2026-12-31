#nullable enable
using System;
using System.Numerics;

namespace StatsDirect.Formulas;

internal sealed partial class RangeStats
{
    // Repeated cuts of a dense numeric column with an optional fixed filter.
    // The caller has already determined the split using its normal comparison.
    // A key edit discards this RangeStats. Filter edits invalidate only the
    // selected rows. No measure or sum is kept here.
    sealed record FilteredRows(RangeArea Gate, double Limit, bool Less, long Stamp)
    {
        internal int Uses;
        internal int[]? Counts, Masks;
        internal long Held;
    }

    FilteredRows? filter;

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
        in RangeArea gate, double limit, bool less, ReadOnlySpan<double> y, ref GroupTotal total)
    {
        if (what > 2 || ctx.Turn != 0 ||
            !ctx.Cache.Get(keys).TrySelection(rank, below, gate, limit, less, what == 0, null, out int count, out var rows))
            return false;
        if (what == 0) total.Added.Count = count;
        else
        {
            // Add every selected measure, including zero, in worksheet order.
            for (int w = 0; w < rows.Length; w++)
            {
                if ((w & 31) == 0) EvalContext.Look();
                for (uint bits = (uint)rows[w]; bits != 0; bits &= bits - 1)
                {
                    int row = 32 * w + BitOperations.TrailingZeroCount(bits);
                    total.Add(y[row], (uint)row);
                }
            }
        }
        return true;
    }
}

internal sealed partial class RangeCache
{
    // A repeated precision check can make hundreds of thousands of small
    // temporary arrays. Reuse one set only on a group hit: a miss can
    // retain the actual arrays as part of a Tested key. Nested calls may
    // never borrow buffers still in use by an outer call.
    (RangeArea[]? Areas, Criterion[]? Tests, Value[]? Values) sparePair;

    internal (RangeArea[]? Areas, Criterion[]? Tests, Value[]? Values) TakePair()
    {
        var result = sparePair;
        sparePair = default;
        return result;
    }

    internal void ReturnPair(RangeArea[] areas, Criterion[] tests, Value[] values)
    {
        Array.Clear(areas);
        Array.Clear(tests);
        Array.Clear(values);
        sparePair = (areas, tests, values);
    }
}
