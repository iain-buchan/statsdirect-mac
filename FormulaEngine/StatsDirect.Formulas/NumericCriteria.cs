#nullable enable
using System;

namespace StatsDirect.Formulas;

internal static partial class FunctionTable
{
    // For a one-sided test on a numeric column the answers change at most once in
    // sorted order. Find the actual break with the ordinary criterion, including
    // fifteen-figure equality and this particular recalculation's allowance.
    // No rounded copies of the cells or totals survive a change to the range.
    static bool Cut(EvalContext ctx, in RangeArea area, in Criterion test, out double boundary, out bool below, out int rank)
    {
        boundary = 0;
        rank = 0;
        below = test.Op is '<' or 'L';
        if (!test.IsNumberTest || !below && test.Op is not ('>' or 'G')) return false;
        var stats = ctx.Cache.Get(area);
        if (stats.GoThrough || stats.Count != area.Rows) return false;
        var ordered = stats.CutOrder;
        int low = 0, high = ordered.Length;
        while (low < high)
        {
            int mid = (low + high) >>> 1;
            if (test.Matches(ValueKind.Number, ordered[mid], null) == below) low = mid + 1;
            else high = mid;
        }
        rank = low;
        boundary = low == ordered.Length ? double.PositiveInfinity : ordered[low];
        return true;
    }

    // Only dense numeric columns with no disputed cells take this route. The
    // comparisons become single comparisons of doubles. Keep the worksheet order
    // of addition, the rounding check and the same fallback to a full exact sum.
    static bool NumericGroup(EvalContext ctx, int what, in RangeArea keys, in Criterion first,
        in RangeArea values, RangeArea[]? areas, Criterion[]? criteria, out GroupTotal total)
    {
        total = default;
        int rows = keys.Rows;
        if (rows < RangeCache.KeepTestedFrom || keys.Cols != 1 || values.Cols != 1 || values.Rows != rows ||
            ctx.Looking || ctx.Theirs || RangeCache.Nothing || criteria is { Length: > 2 } ||
            !NoneForViewing(keys) || !NoneForViewing(values) ||
            !Cut(ctx, keys, first, out double limit, out bool below, out int rank) ||
            what != 0 && keys != values && ctx.Cache.Get(values).Count != rows) return false;

        var x = keys.Sheet.ColOrNull(keys.Col0)!.Numbers.AsSpan(keys.Row0, rows);
        var y = values.Sheet.ColOrNull(values.Col0)!.Numbers.AsSpan(values.Row0, rows);
        int taken = 0;
        if (criteria is { Length: 2 })
        {
            ref readonly var other = ref areas![1];
            if (other.Cols != 1 || other.Rows != rows || !NoneForViewing(other) ||
                !Cut(ctx, other, criteria[1], out double right, out bool less, out _)) return false;
            var z = other.Sheet.ColOrNull(other.Col0)!.Numbers.AsSpan(other.Row0, rows);
            if (FilteredTotal(ctx, what, keys, rank, below, other, right, less, values, y, ref total))
                return true;
            for (int i = 0; i < rows; i++)
            {
                EvalContext.Steps(ref taken, 2);
                if (((x[i] < limit) == below) & ((z[i] < right) == less)) Take(ref total, what, y[i], i);
            }
        }
        else
        {
            if (FilteredTotal(ctx, what, keys, rank, below, default, 0, false, values, y, ref total)) return true;
            for (int i = 0; i < rows; i++)
            {
                EvalContext.Steps(ref taken);
                if ((x[i] < limit) == below) Take(ref total, what, y[i], i);
            }
        }
        return true;

        // The group cache is keyed by operation. A count or an extremum does
        // not use the sum. A sum or mean also needs the extrema for NoteRead.
        static void Take(ref GroupTotal group, int operation, double number, int row)
        {
            if (operation is 1 or 2) group.Add(number, (uint)row);
            else if (operation == 0) group.Added.Count++;
            else
            {
                if (group.Added.Count++ == 0) group.Min = group.Max = number;
                else if (number < group.Min) group.Min = number;
                else if (number > group.Max) group.Max = number;
            }
        }
    }
}
