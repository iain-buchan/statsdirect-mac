#nullable enable
using System;
using StatsDirect.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// FORECAST.ETS, FORECAST.ETS.CONFINT, FORECAST.ETS.SEASONALITY and FORECAST.ETS.STAT; the model itself is in
/// ExcelEts. They are not on the checked
/// list: Excel's own answers have not been seen, R has no function that does the same, and so their results are for
/// viewing only.
///
/// As elsewhere in this engine a target, a season or another single argument given several values is not calculated.
/// </summary>
static partial class FunctionTable
{
    const string EtsShapes = "values and a timeline of different shapes";

    static void RegisterEts()
    {
        Reg("FORECAST.ETS", 3, 6, (ctx, call) => Ets(ctx, call, 0));
        Reg("FORECAST.ETS.CONFINT", 3, 7, (ctx, call) => Ets(ctx, call, 1));
        Reg("FORECAST.ETS.SEASONALITY", 2, 4, (ctx, call) => Ets(ctx, call, 2));
        Reg("FORECAST.ETS.STAT", 3, 6, (ctx, call) => Ets(ctx, call, 3));
    }

    /// <summary>
    /// The values or the timeline: a range or an array, a single value as a grid of one. Of a range only the part
    /// that can hold anything is read, so that whole columns (B:B beside A:A) cost no more than their used rows; its
    /// size and shape stay those of the range as written. Null when the formula cannot go on, with what to give back:
    /// an error value written as the argument itself (one found in a cell is another matter, and is met later, cell
    /// by cell).
    /// </summary>
    static EtsCells? EtsGrid(EvalContext ctx, Node arg, out Value early)
    {
        early = Value.Empty;
        bool reference = ctx.AreaOf(arg, out var area, out Value v);
        if (ctx.Blocked) return null;
        if (!reference)
        {
            if (v.IsError)
            {
                early = v;
                return null;
            }
            var cells = ctx.ToArray(v);
            return new EtsCells(cells, cells.Rows, cells.Cols);
        }
        long rows = area.Rows, cols = area.Cols;
        var used = area;
        if (!ctx.Enter(ref used)) return null;
        if (used.TooLargeForArray)
        {
            early = ctx.Decline(TooLarge);
            return null;
        }
        return new EtsCells(ctx.RangeToArray(used), rows, cols);
    }

    /// <summary>which: 0 the forecast, 1 its confidence interval, 2 the season found, 3 a statistic of the fit.</summary>
    static Value Ets(EvalContext ctx, FuncNode call, int which)
    {
        var args = call.Args;
        int at = 0;
        double target = 0, level = 0.95, type = 0, season = 1;
        // The arguments in their order: the first error among them is the answer.
        if (which <= 1 && !Num(ctx, args[at++], out target, out var error)) return error;
        if (EtsGrid(ctx, args[at++], out error) is not { } values) return error;
        if (EtsGrid(ctx, args[at++], out error) is not { } timeline) return error;
        if (which == 1 && !Num(ctx, call, at++, 0.95, out level, out error)) return error;
        if (which == 3 && !Num(ctx, args[at++], out type, out error)) return error;
        if (which != 2 && !Num(ctx, call, at++, 1, out season, out error)) return error;
        if (!Num(ctx, call, at++, 1, out double completion, out error)) return error;
        if (!Num(ctx, call, at, 1, out double aggregation, out error)) return error;

        if (values.Count != timeline.Count) return NA;
        if (which == 1 && !(level >= 0 && level < 1)) return NUM;
        if (which == 3 && (!(type >= 1 && type <= 8) || type != Math.Truncate(type))) return NUM;
        if (completion != 0 && completion != 1) return NUM;
        if (!(aggregation >= 1 && aggregation <= 7) || aggregation != Math.Truncate(aggregation)) return NUM;
        if (!(season >= 0 && season <= ExcelEts.MaxSeason) || season != Math.Truncate(season)) return NUM;
        // As many values as times, but in different shapes of which one is a block of rows and columns: which value
        // goes with which time has not been checked.
        if (!values.SameShapeAs(timeline) && (values.IsBlock || timeline.IsBlock)) return ctx.Decline(EtsShapes);
        if (ExcelEts.Places(values, timeline) > RangeArea.MostAsArray) return ctx.Decline(TooLarge);
        try
        {
            ExcelEts.Begin();
            var s = ExcelEts.SeriesOf(values, timeline, completion == 1, (int)aggregation, out error);
            if (s == null) return error;
            // Squares and their sums stay within a number's range.
            foreach (double y in s.Y)
                if (!(Math.Abs(y) <= 1e100)) return ctx.Decline(ExcelEts.TooLarge);
            int m = ExcelEts.SeasonOf(s.Y, season);
            if (which == 2) return Value.Num(m);
            var fit = ExcelEts.FitOf(s.Y, m);
            if (which == 3)
                return Real(type switch { 1 => fit.Alpha, 2 => fit.Beta, 3 => fit.Gamma, 4 => fit.Mase, 5 => fit.Smape, 6 => fit.Mae, 7 => fit.Rmse, _ => s.Step });
            if (!ExcelEts.HorizonOf(s, target, out double h)) return NUM;
            if (which == 0) return Real(ExcelEts.Forecast(fit, s.Y.Length, h));
            if (h <= 0) return NUM;
            double squares = 0;
            foreach (double e in fit.Errors) squares += e * e;
            double mse = squares / fit.Errors.Length;
            // (the inverse of the normal distribution is StatsDirect's own, as in NORM.S.INV)
            double p = (1 + level) / 2;
            double z = p == 0.5 ? 0 : PDF.gauinv(p);
            return Real(z * Math.Sqrt(mse * ExcelEts.Spread(fit, m, h)));
        }
        catch (ExcelEts.Declined declined)
        {
            return ctx.Decline(declined.Why);
        }
        // The model was written in a language where a place outside a list is no error but a value that is not a
        // number. Should a series lead to a step here that was not foreseen, this one formula is not calculated
        // and says why; the rest of the workbook is worked out as ever. (No such series is known: the 2,348 of
        // the tests are all calculated.)
        catch (Exception e) when (e is IndexOutOfRangeException or OverflowException or ArgumentException or InvalidOperationException or OutOfMemoryException)
        {
            return ctx.Decline(ExcelEts.Unforeseen);
        }
    }
}
