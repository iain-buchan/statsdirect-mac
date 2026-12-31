#nullable enable
using System;

namespace StatsDirect.Formulas;

/// <summary>
/// SUBTOTAL and AGGREGATE: one of the statistical functions over the cells of the references that count. A cell whose
/// own formula calls either of the two is left out, so that a total of totals does not count twice. Hidden rows are left
/// out by rule: SUBTOTAL 101 to 111 and AGGREGATE's options 1, 3, 5 and 7 leave out every one, SUBTOTAL 1 to 11 only
/// on a worksheet with a filter at work (its own or a table's), and then rows hidden by hand as well, AGGREGATE's even
/// options none. Hidden columns count. AGGREGATE's options 2, 3, 6 and 7 leave out errors as well,
/// and its functions 14 to 19 take an array too, which has no rows to hide.
///
/// Which rows are hidden the engine is told (Sheet.SetHiddenRows); it never guesses. Where the rule turns on them
/// and the engine has not been told, the formula is not calculated.
/// </summary>
internal static partial class FunctionTable
{
    /// <summary>What becomes of hidden rows: they count, they are left out on a worksheet with a filter at work, they are left out.</summary>
    enum Hidden : byte { Counted, LeftOutWhenFiltered, LeftOut }

    const string HiddenRowsNotTold = "SUBTOTAL or AGGREGATE on a worksheet whose hidden rows the engine has not been told";

    /// <summary>What one call has read: the numbers in the order they stand, and what else was met.</summary>
    sealed class Counted
    {
        public Agg A = Agg.New();
        public readonly DoubleList Numbers = new();
    }

    /// <summary>
    /// Reads a range row after row, as a total adds it, without what the rule leaves out. False when the rule turns on
    /// hidden rows and the engine has not been told which rows of that worksheet are hidden. The range has been made
    /// ready with EvalContext.Enter.
    /// </summary>
    static bool ScanCounted(EvalContext ctx, in RangeArea area, bool nested, Hidden hidden, bool errors, Counted into)
    {
        var sheet = area.Sheet;
        IntervalSet? leftOut = null;
        if (hidden != Hidden.Counted)
        {
            if (!sheet.HiddenRowsKnown) return false;
            if (hidden == Hidden.LeftOut || sheet.Filtered) leftOut = sheet.HiddenRows;
        }
        var formulas = ctx.Book.Formulas;
        var block = new BlockRows(area);
        int run = leftOut == null ? 0 : leftOut.FirstEndingAtOrAfter(area.Row0), taken = 0;
        for (int r = area.Row0; r <= block.LastRow; r++)
        {
            if (leftOut != null)
            {
                while (run < leftOut.Count && leftOut.End(run) < r) run++;
                // A run of hidden rows is passed over in one step.
                if (run < leftOut.Count && leftOut.Start(run) <= r) { r = leftOut.End(run); continue; }
            }
            var columns = block.At(r);
            EvalContext.Steps(ref taken, columns.Length);
            foreach (var column in columns)
            {
                byte kind = column.Kinds[r];
                if (kind == 0) continue;
                if (nested && column.HasFormula(r) && formulas.Definition(column.Formulas![r] - 1).Subtotals) continue;
                if (column.InDoubt(r)) into.A.Tainted = true;
                double x = column.Numbers[r];
                if (kind == (byte)ValueKind.Number) { into.A.Add(x); into.Numbers.Add(x); }
                else if (kind == (byte)ValueKind.Error)
                {
                    // An error of Excel's is left out where errors are. What this engine could not work out is no such
                    // error: the cell may hold a number.
                    var code = (ErrorCode)(int)x;
                    if (errors && code != ErrorCode.Unsupported && code != ErrorCode.Circular) continue;
                    into.A.Filled++;
                    into.A.NoteError(code);
                }
                else into.A.Filled++;
            }
        }
        return true;
    }

    /// <summary>An array worked out in the formula: nothing in it is hidden, and nothing in it is a total.</summary>
    static void ScanCounted(ArrayValue array, bool errors, Counted into)
    {
        for (int i = 0; i < array.Count; i++)
        {
            byte kind = array.Kinds[i];
            if (kind == 0) continue;
            double x = array.Numbers[i];
            if (kind == (byte)ValueKind.Number) { into.A.Add(x); into.Numbers.Add(x); }
            else if (kind == (byte)ValueKind.Error)
            {
                var code = (ErrorCode)(int)x;
                if (errors && code != ErrorCode.Unsupported && code != ErrorCode.Circular) continue;
                into.A.Filled++;
                into.A.NoteError(code);
            }
            else into.A.Filled++;
        }
    }

    /// <summary>
    /// Reads the arguments from one place up to another. Only references count there, and where <paramref name="arrays"/>
    /// says so an array: anything else is its own error, or #VALUE!. Null, with the value to give back, when there is
    /// nothing to work out: cells wait to be calculated, an argument is no reference, or hidden rows are not known.
    /// </summary>
    static Counted? ReadCounted(EvalContext ctx, FuncNode call, int from, int to, bool nested, Hidden hidden, bool errors, bool arrays, out Value early)
    {
        early = Value.Empty;
        var read = new Counted();
        for (int i = from; i < to; i++)
        {
            if (!ctx.AreaOf(call.Args[i], out var area, out Value v))
            {
                if (ctx.Blocked) return null;
                if (arrays && !v.IsError) { ScanCounted(ctx.ToArray(v), errors, read); continue; }
                early = v.IsError ? v : VALUE;
                return null;
            }
            if (ctx.Blocked || !ctx.Enter(ref area)) return null;
            if (!ScanCounted(ctx, area, nested, hidden, errors, read)) { early = ctx.Decline(HiddenRowsNotTold); return null; }
        }
        if (read.A.Tainted) ctx.TaintedByInput = true;
        return read;
    }

    /// <summary>The functions as SUBTOTAL and AGGREGATE number them, from 1.</summary>
    static readonly string[] Numbered =
    [
        "", "AVERAGE", "COUNT", "COUNTA", "MAX", "MIN", "PRODUCT", "STDEV.S", "STDEV.P", "SUM", "VAR.S", "VAR.P", "MEDIAN", "MODE.SNGL", "LARGE", "SMALL",
        "PERCENTILE.INC", "QUARTILE.INC", "PERCENTILE.EXC", "QUARTILE.EXC",
    ];

    /// <summary>The function's result; in the second look at a saved result that differs, moved by a hair as the function of that name has it moved (FuncNode.Moved).</summary>
    static Value Statistic(EvalContext ctx, int function, Counted read, double k)
    {
        var def = table[Numbered[function]];
        if (ctx.Nudge == 0 || !def.Inexact)
            return def.Hair ? ctx.Shifted(def, new RangeStats(read.Numbers, read.A), () => StatisticOf(ctx, function, read, k)) : StatisticOf(ctx, function, read, k);
        double scaleOutside = ctx.Scale;
        long termsOutside = ctx.Terms;
        ctx.Scale = 0;
        ctx.Terms = 0;
        ctx.NoteRead(read.A);
        Value result = StatisticOf(ctx, function, read, k);
        if (result.Kind == ValueKind.Number) result = Value.Result(ctx.Move(result.Number, table[Numbered[function]].Scale));
        ctx.Scale = scaleOutside;
        ctx.Terms = termsOutside;
        return result;
    }

    /// <summary>
    /// The statistical function of a number from 1 to 19, as SUBTOTAL and AGGREGATE number them, of what was read:
    /// AVERAGE, COUNT, COUNTA, MAX, MIN, PRODUCT, STDEV.S, STDEV.P, SUM, VAR.S, VAR.P, MEDIAN, MODE.SNGL, LARGE, SMALL,
    /// PERCENTILE.INC, QUARTILE.INC, PERCENTILE.EXC, QUARTILE.EXC. Each with its own rule for no numbers. The two counts
    /// are given whatever errors were met; every other function gives the first error.
    /// </summary>
    static Value StatisticOf(EvalContext ctx, int function, Counted read, double k)
    {
        ref readonly Agg a = ref read.A;
        if (function == 2) return Value.Num(a.Count);
        if (function == 3) return Value.Num(a.Filled);
        if (a.Error != ErrorCode.None) return Value.Err(a.Error);
        switch (function)
        {
            case 1 when a.Count == 0: return DIV0;
            case 4: return Value.Num(a.Count == 0 ? 0 : a.Max);
            case 5: return Value.Num(a.Count == 0 ? 0 : a.Min);
        }
        var s = new RangeStats(read.Numbers, a);
        if (function is 1 or 9) return TotalOf(ctx, s, mean: function == 1);
        switch (function)
        {
            case 6:
            {
                if (s.Count == 0) return Value.Num(0);
                return Real(ProductOf(s.Values, ctx));
            }
            case 7: return Spread(s, sample: true, root: true);
            case 8: return Spread(s, sample: false, root: true);
            case 10: return Spread(s, sample: true, root: false);
            case 11: return Spread(s, sample: false, root: false);
            case 12: return s.Count == 0 ? NUM : AtPlace(s.Sorted, 0.5, s.Sorted.Length - 1);
            case 13:
            {
                double mode = s.Count == 0 ? double.NaN : MostMet(ctx.Merged(s.Values));
                return double.IsNaN(mode) ? NA : Value.Num(mode);
            }
            case 14: return NthOf(ctx, s, k, largest: true);
            case 15: return NthOf(ctx, s, k, largest: false);
            case 16: return PercentileOf(s, k, exclusive: false, quartile: false);
            case 17: return PercentileOf(s, k, exclusive: false, quartile: true);
            case 18: return PercentileOf(s, k, exclusive: true, quartile: false);
            default: return PercentileOf(s, k, exclusive: true, quartile: true);
        }
    }

    /// <summary>A place that is no number is #VALUE!, whichever error it is. What this engine could not work out stays that.</summary>
    static Value NoPlace(in Value error) => error.Error is ErrorCode.Unsupported or ErrorCode.Circular ? error : VALUE;

    static void RegisterSubtotal()
    {
        Reg("SUBTOTAL", 2, Any, (ctx, call) =>
        {
            if (!Num(ctx, call.Args[0], out double code, out var error)) return error;
            if (ctx.Blocked) return Value.Empty;
            double t = Value.Whole(code);
            if (call.Args[0] is not ConstNode) t = ctx.Placed(Value.Num(t), ctx.Slight).Number;
            double c = t > 100 ? t - 100 : t;
            if (c < 1 || c > 11 || (t > 11 && t < 101)) return VALUE;
            var read = ReadCounted(ctx, call, 1, call.Args.Length, nested: true, t > 100 ? Hidden.LeftOut : Hidden.LeftOutWhenFiltered,
                errors: false, arrays: false, out var early);
            return read == null ? early : Statistic(ctx, (int)c, read, 0);
        });
        Reg("AGGREGATE", 3, Any, (ctx, call) =>
        {
            if (!Num(ctx, call.Args[0], out double code, out var error)) return error;
            if (!Num(ctx, call.Args[1], out double option, out error)) return error;
            if (ctx.Blocked) return Value.Empty;
            double c = Value.Whole(code), o = Math.Floor(option);
            if (c < 1 || c > 19 || o < 0 || o > 7) return VALUE;
            bool nested = o < 4, errors = o % 4 >= 2;
            var hidden = o % 2 == 1 ? Hidden.LeftOut : Hidden.Counted;
            int function = (int)c;
            if (function <= 13)
            {
                var all = ReadCounted(ctx, call, 2, call.Args.Length, nested, hidden, errors, arrays: false, out var early);
                return all == null ? early : Statistic(ctx, function, all, 0);
            }
            // LARGE to QUARTILE.EXC: one reference or array, and a place in it. A range written as the place gives its
            // first cell, and in an ordinary formula the cell in the formula's own row or column; an array of places
            // gives an answer for each.
            if (call.Args.Length != 4 || call.Args[2] is MissingNode) return VALUE;
            var place = call.Args[3];
            Value kv;
            if (place is MissingNode) kv = Value.Num(0);         // left empty between commas
            else if (place.TryArea(ctx, out var at))
            {
                if (ctx.Blocked) return Value.Empty;
                if (!ctx.Ordinary) kv = ctx.ReadCell(at.Sheet, at.Row0, at.Col0);
                else if (ctx.Crossing(at, out var crossing)) kv = ctx.ReadCell(crossing.Sheet, crossing.Row0, crossing.Col0);
                else return VALUE;
            }
            else
            {
                // What may hand a reference on is taken whole, an array too; anything else as one value is.
                kv = MayRefer(place) ? place.Eval(ctx) : Listed(ctx, place);
                if (kv.Kind == ValueKind.Range) { var given = kv.AsRange.Area; kv = ctx.Ordinary ? ctx.FirstOf(kv) : ctx.ReadCell(given.Sheet, given.Row0, given.Col0); }
            }
            if (ctx.Blocked) return Value.Empty;
            if (kv.Kind == ValueKind.Array)
            {
                if (ctx.OuterZone == Zone.Top && MayRefer(place)) return ctx.Refuse();
                var places = kv.AsArray;
                var read = ReadCounted(ctx, call, 2, 3, nested, hidden, errors, arrays: true, out var early);
                if (read == null) return early;
                var result = new ArrayValue(places.Rows, places.Cols);
                for (int i = 0; i < places.Count; i++)
                    result.Set(i, ToNum(places.Get(i), out double rank, out var bad) ? Statistic(ctx, function, read, rank) : NoPlace(bad));
                result.DetectNumbers();
                return Value.Arr(result);
            }
            if (kv.IsError) return kv;
            if (!ToNum(kv, out double k, out var notNumber)) return NoPlace(notNumber);
            var one = ReadCounted(ctx, call, 2, 3, nested, hidden, errors, arrays: true, out var first);
            return one == null ? first : Statistic(ctx, function, one, k);
        });
    }
}
