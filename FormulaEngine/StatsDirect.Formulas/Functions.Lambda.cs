#nullable enable
using System;
using System.Collections.Generic;

namespace StatsDirect.Formulas;

// The functions that take a function: MAP, REDUCE, SCAN, BYROW, BYCOL and MAKEARRAY; and ISOMITTED.
//
// #N/A stands where a smaller array has no value, and #CALC! where an answer is not one value. An answer that is itself
// a function leaves the formula not calculated, and so does BYROW or BYCOL without its function: what Excel shows there
// has not been seen here.

internal static partial class FunctionTable
{
    static readonly Value CALC = Value.Err(ErrorCode.Calc);

    /// <summary>The function an argument gave, when a call may give it this many arguments; else null.</summary>
    static FunctionValue? Taking(in Value f, int count) => f.IsFunction && f.AsFunction.Takes(count) ? f.AsFunction : null;

    /// <summary>
    /// The values of an argument, one at a time. Of a range each is a reference to its cell, so that the function may
    /// ask where the cell is (ROW, OFFSET) as well as what it holds; of an array the element; one value is one item.
    /// </summary>
    sealed class Items
    {
        public readonly int Rows = 1, Cols = 1;
        readonly ArrayValue? array;
        readonly RangeArea area;
        readonly bool isRange;
        readonly Value single;

        public Items(RangeArea area) { this.area = area; isRange = true; Rows = area.Rows; Cols = area.Cols; }
        public Items(ArrayValue array) { this.array = array; Rows = array.Rows; Cols = array.Cols; }
        public Items(Value single) { this.single = single; }

        public Value At(int r, int c) =>
            isRange ? Cells(area.Row0 + r, area.Col0 + c, area.Row0 + r, area.Col0 + c) : array != null ? array.Get(r * Cols + c) : single;

        /// <summary>A whole row or a whole column: of a range a reference, of anything else an array.</summary>
        public Value Line(int i, bool row)
        {
            if (isRange) return row ? Cells(area.Row0 + i, area.Col0, area.Row0 + i, area.Col1) : Cells(area.Row0, area.Col0 + i, area.Row1, area.Col0 + i);
            if (array == null) return Value.Arr(ArrayValue.Single(single));
            int n = row ? Cols : Rows;
            var line = new ArrayValue(row ? 1 : n, row ? n : 1);
            for (int k = 0; k < n; k++) line.Set(k, row ? array.Get(i * Cols + k) : array.Get(k * Cols + i));
            line.DetectNumbers();
            return Value.Arr(line);
        }

        Value Cells(int row0, int col0, int row1, int col1) => Value.Range(new RangeRef(new RangeArea(area.Sheet, row0, col0, row1, col1)));
    }

    /// <summary>The items of what an argument gave. Null with the answer to give: nothing yet where cells wait, "not calculated" for a range too large to go through.</summary>
    static Items? ItemsOf(EvalContext ctx, in Value v, out Value early)
    {
        early = Value.Empty;
        if (v.Kind == ValueKind.Range)
        {
            var area = v.AsRange.Area;
            if (area.TooLargeForArray) { early = ctx.Decline(TooLarge); return null; }
            return ctx.Enter(ref area, shaped: true) ? new Items(area) : null;
        }
        if (v.Kind == ValueKind.Array) return new Items(v.AsArray);
        return new Items(v.IsLeftOut ? Value.Empty : v);
    }

    /// <summary>
    /// The one value an answer is: itself, or the only element of an array. False for several values, which MAP and
    /// its kin answer with #CALC!. A function as an answer leaves the formula not calculated: an array holds none.
    /// </summary>
    static bool OneAnswer(EvalContext ctx, bool alone, in Value x, out Value one)
    {
        one = x;
        if (x.IsFunction) { one = ctx.Decline(EvalContext.FunctionAsValue); return true; }
        // An argument left empty that the LAMBDA hands on (=MAP(A1:A9,LAMBDA(x,IF(x>1,x,)))) shows as 0 in a cell. To the
        // functions round it Excel makes it now a blank, now #N/A.
        if (x.IsLeftOut) { one = alone ? Value.Empty : ctx.Decline("a LAMBDA that gives an argument left empty, inside another function"); return true; }
        if (x.Kind == ValueKind.Array)
        {
            if (x.AsArray.Count != 1) return false;
            one = x.AsArray.Get(0);
            return true;
        }
        if (x.Kind == ValueKind.Range)
        {
            var area = x.AsRange.Area;
            if (!area.IsSingleCell) return false;
            one = ctx.ReadCell(area.Sheet, area.Row0, area.Col0);
        }
        if (one.IsEmpty && !alone)
        {
            // With A5 empty =SUM(MAP({1},LAMBDA(x,A5))) is 0, and with a name for =IFERROR(1/0,A5) in the place of A5 #N/A.
            if (ctx.CellsOfName) one = ctx.Decline("an empty cell that IFERROR or IFNA hands on as the formula of a name, as the answer of a LAMBDA");
            // It is #N/A for the cell itself too where nothing else stands in its row, or it lies outside the columns in use: with A7:A9 empty
            // =SUM(MAP(A1:A9,LAMBDA(x,x))) is so in Excel for Windows until something stands in rows 7 to 9 (Tests/excel-blank-cells.txt).
            else ctx.TaintedByInput = true;
        }
        return true;
    }

    /// <summary>
    /// REDUCE and SCAN: the value gathered over the array's values row by row, or (SCAN) the array of what each step
    /// gave. Without a starting value the first value starts it, as Microsoft's documentation says. An error where
    /// the array should be is that error, before the function is looked at.
    /// </summary>
    static Value Accumulate(EvalContext ctx, FuncNode call, bool each)
    {
        var args = call.Args;
        Use use = ctx.Use == Use.Reference ? Use.Reference : Use.Whole;
        bool starts = args[0] is not MissingNode;
        Value acc = starts ? ctx.Given(args[0]) : default;
        if (ctx.Blocked) return Value.Empty;
        Value array = ctx.Given(args[1]);
        if (ctx.Blocked) return Value.Empty;
        Value fn = args[2].Eval(ctx);
        if (ctx.Blocked) return Value.Empty;
        if (array.IsError) return array;
        var f = Taking(fn, 2);
        if (f == null) return NoFunction(ctx, fn);
        var items = ItemsOf(ctx, array, out Value early);
        if (items == null) return early;
        int n = items.Rows * items.Cols;
        ArrayValue? steps = each ? new ArrayValue(items.Rows, items.Cols) : null;
        int i = 0;
        if (!starts)
        {
            acc = items.At(0, 0);
            if (steps != null)
            {
                OneAnswer(ctx, call.Alone, acc, out Value first);
                steps.Set(0, first);
            }
            i = 1;
        }
        var pair = new Value[2];
        long held = ctx.Holding.Bytes;
        for (; i < n; i++)
        {
            pair[0] = acc;
            pair[1] = items.At(i / items.Cols, i % items.Cols);
            // What is gathered may be a reference, to one cell too, and is handed on as one. Of IFERROR and IFNA it is values.
            acc = ctx.Call(f, pair, each || f.Lambda?.Body is FuncNode { Hands: Handing.OfLambda } ? Use.Whole : Use.Reference);
            if (ctx.Blocked) return Value.Empty;
            ctx.Holding.Keep(held, acc);
            if (steps == null) continue;
            // SCAN keeps each step: one value, or the whole of it is #CALC!.
            if (!OneAnswer(ctx, call.Alone, acc, out Value one)) return CALC;
            steps.Set(i, one);
            ctx.Holding.Keep(held, one);
            held = ctx.Holding.Bytes;
        }
        if (steps != null)
        {
            steps.DetectNumbers();
            return Value.Arr(steps);
        }
        // Where its LAMBDA is only the call of another that ends in IFERROR or IFNA, a function round REDUCE has the cells themselves.
        if (!call.Alone && f.Lambda?.Body is CallNode && ctx.AsItIs && ctx.OfCells && acc.Kind != ValueKind.Number) return ctx.Decline("cells that a LAMBDA in the LAMBDA of REDUCE hands on");
        if (ctx.OfColumns && f.Lambda?.Body is CallNode && i > 0) return ctx.Decline(CallNode.ListOfColumns);
        // REDUCE gives what the last call gave, or where nothing was called the one value there was.
        if (acc.Kind == ValueKind.Range) return ctx.CellsFor(acc.AsRange.Area, use);
        return acc;
    }

    /// <summary>
    /// What BYROW, BYCOL, REDUCE and SCAN give where something else stands in the place of their function: #VALUE!, and for
    /// several cells or a list one for each value, for viewing only. MAP and MAKEARRAY give one.
    /// </summary>
    static Value NoFunction(EvalContext ctx, in Value given)
    {
        if (!EvalContext.Several(given)) return VALUE;
        var values = ctx.ToArray(given);
        if (ctx.Blocked) return Value.Empty;
        ctx.TaintedByFunction = true;
        var errors = new ArrayValue(values.Rows, values.Cols);
        for (int i = 0; i < errors.Count; i++) errors.Set(i, VALUE);
        return Value.Arr(errors);
    }

    /// <summary>BYROW and BYCOL: the function of each row (a column of answers) or of each column (a row of them).</summary>
    static Fn By(bool row) => (ctx, call) =>
    {
        var args = call.Args;
        if (args[1] is MissingNode) return ctx.Decline(call.Def.Name + " without its function");
        Value x = ctx.Given(args[0]);
        if (ctx.Blocked) return Value.Empty;
        Value fn = args[1].Eval(ctx);
        if (ctx.Blocked) return Value.Empty;
        if (x.IsError) return x;
        var f = Taking(fn, 1);
        if (f == null) return NoFunction(ctx, fn);
        var items = ItemsOf(ctx, x, out Value early);
        if (items == null) return early;
        int n = row ? items.Rows : items.Cols;
        var result = new ArrayValue(row ? n : 1, row ? 1 : n);
        var line = new Value[1];
        long held = ctx.Holding.Bytes;
        for (int i = 0; i < n; i++)
        {
            line[0] = items.Line(i, row);
            Value answer = ctx.Call(f, line);
            if (ctx.Blocked) return Value.Empty;
            if (!OneAnswer(ctx, call.Alone, answer, out Value one)) return CALC;
            result.Set(i, one);
            ctx.Holding.Keep(held, one);
            held = ctx.Holding.Bytes;
        }
        result.DetectNumbers();
        return Value.Arr(result);
    };

    static void RegisterLambda()
    {
        // MAP(array1, ..., function): the function of the arrays' values at each place. Where a smaller array has no
        // value the answer is #N/A, without a call. The first array an error is the answer, before the function is
        // looked at; a later one is #VALUE!, and so is one plain value beside a larger array.
        Reg("MAP", 2, Any, (ctx, call) =>
        {
            var args = call.Args;
            int n = args.Length - 1;
            var given = new Value[n];
            for (int i = 0; i < n; i++)
            {
                given[i] = ctx.Given(args[i]);
                if (ctx.Blocked) return Value.Empty;
            }
            Value fn = args[n].Eval(ctx);
            if (ctx.Blocked) return Value.Empty;
            if (given[0].IsError) return given[0];
            for (int i = 1; i < n; i++)
                if (given[i].IsError) return VALUE;
            var f = Taking(fn, n);
            if (f == null) return VALUE;
            var items = new Items[n];
            int rows = 1, cols = 1;
            for (int i = 0; i < n; i++)
            {
                var one = ItemsOf(ctx, given[i], out Value early);
                if (one == null) return early;
                items[i] = one;
                rows = Math.Max(rows, one.Rows);
                cols = Math.Max(cols, one.Cols);
            }
            if ((long)rows * cols > RangeArea.MostAsArray) return ctx.Decline(TooLarge);
            if (rows > 1 || cols > 1)
                foreach (var one in given)
                    if (one.Kind is not (ValueKind.Range or ValueKind.Array)) return VALUE;
            var result = new ArrayValue(rows, cols);
            var values = new Value[n];
            long held = ctx.Holding.Bytes;
            for (int r = 0, k = 0; r < rows; r++)
                for (int c = 0; c < cols; c++, k++)
                {
                    bool all = true;
                    foreach (var one in items) all &= r < one.Rows && c < one.Cols;
                    if (!all) { result.Set(k, NA); continue; }
                    for (int i = 0; i < n; i++) values[i] = items[i].At(r, c);
                    Value x = ctx.Call(f, values);
                    if (ctx.Blocked) return Value.Empty;
                    if (!OneAnswer(ctx, call.Alone, x, out Value answer)) return CALC;
                    result.Set(k, answer);
                    ctx.Holding.Keep(held, answer);
                    held = ctx.Holding.Bytes;
                }
            result.DetectNumbers();
            return Value.Arr(result);
        });
        Reg("REDUCE", 3, 3, (ctx, call) => Accumulate(ctx, call, each: false));
        Reg("SCAN", 3, 3, (ctx, call) => Accumulate(ctx, call, each: true));
        Reg("BYROW", 2, 2, By(row: true));
        Reg("BYCOL", 2, 2, By(row: false));
        // MAKEARRAY(rows, columns, function): the function of each place's row and column, counted from 1. A size is
        // a whole number from 1; anything else is #VALUE!, 2.7 too.
        Reg("MAKEARRAY", 3, 3, (ctx, call) =>
        {
            var args = call.Args;
            // A size left out between commas is 1.
            double rows = 1, cols = 1;
            if (args[0] is not MissingNode && !Num(ctx, args[0], out rows, out var error)) return error;
            if (args[1] is not MissingNode && !Num(ctx, args[1], out cols, out error)) return error;
            Value fn = args[2].Eval(ctx);
            if (ctx.Blocked) return Value.Empty;
            var f = Taking(fn, 2);
            if (f == null || rows != Math.Floor(rows) || cols != Math.Floor(cols) || rows < 1 || cols < 1) return VALUE;
            if (rows > MostRows || cols > MostRows || rows * cols > RangeArea.MostAsArray) return ctx.Decline(TooLarge);
            var result = new ArrayValue((int)rows, (int)cols);
            var place = new Value[2];
            long held = ctx.Holding.Bytes;
            for (int r = 0, k = 0; r < result.Rows; r++)
                for (int c = 0; c < result.Cols; c++, k++)
                {
                    place[0] = Value.Num(r + 1);
                    place[1] = Value.Num(c + 1);
                    Value x = ctx.Call(f, place);
                    if (ctx.Blocked) return Value.Empty;
                    if (!OneAnswer(ctx, call.Alone, x, out Value answer)) return CALC;
                    result.Set(k, answer);
                    ctx.Holding.Keep(held, answer);
                    held = ctx.Holding.Bytes;
                }
            result.DetectNumbers();
            return Value.Arr(result);
        });
        // ISOMITTED(parameter): the call left the parameter out, as the second one in f(1,). Of anything else FALSE:
        // a blank that was given is not left out, and neither is an error.
        Reg("ISOMITTED", 1, 1, (ctx, call) =>
        {
            Node arg = call.Args[0] is ValueOnlyNode only ? only.Inner : call.Args[0];
            if (arg is MissingNode) return Value.Bool(true);
            if (arg is LocalNode local) return Value.Bool(local.LeftOut(ctx));
            // Worked out all the same, for what it says of the formula: a part that is not calculated stays so.
            call.Args[0].Eval(ctx);
            return ctx.Blocked ? Value.Empty : Value.Bool(false);
        });
    }
}
