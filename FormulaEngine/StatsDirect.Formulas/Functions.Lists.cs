#nullable enable
using System;
using System.Collections.Generic;

namespace StatsDirect.Formulas;

/// <summary>An argument that has been worked out already: the value whose turn it is, of a list that a function answers for value by value.</summary>
internal sealed class ElementNode(Value value) : Node
{
    public Value Value = value;
    public override Value Eval(EvalContext ctx)
    {
        ctx.FoldIn(Value);
        return Value;
    }
}

/// <summary>
/// An argument beside such a list: worked out the first time the function asks for it, and once. A reference stays a
/// reference (EvalContext.Given).
/// </summary>
internal sealed class OnceNode(Node inner) : Node
{
    bool ready;
    Value held;
    /// <summary>What is known of its numbers, where it is an array: gathered once, not again for every value of the list (FunctionTable.Numbers).</summary>
    public RangeStats? Stats;
    /// <summary>What was met as it was worked out (Locals.Slight).</summary>
    bool slight;
    Extent size;

    Value Held(EvalContext ctx)
    {
        if (!ready)
        {
            var outside = ctx.SetAside();
            Value v = ctx.Given(inner);
            (slight, size) = ctx.TakeUp(outside);
            if (ctx.Blocked) return Value.Empty;
            ready = true;
            held = v;
        }
        Noted(ctx);
        return held;
    }

    /// <summary>It is read, or what is known of its numbers is.</summary>
    public void Noted(EvalContext ctx) { if (held.Kind != ValueKind.Range) ctx.Reads(slight, size, held); }

    public override Value Eval(EvalContext ctx) => As(ctx, Use.Whole);

    public override Value As(EvalContext ctx, Use use)
    {
        Value v = Held(ctx);
        if (v.Kind == ValueKind.Range) return ctx.CellsFor(v.AsRange.Area, use);
        return v.Kind == ValueKind.Array && use == Use.One ? ctx.FirstOf(v) : v;
    }

    public override bool TryArea(EvalContext ctx, out RangeArea area)
    {
        Value v = Held(ctx);
        area = v.Kind == ValueKind.Range ? v.AsRange.Area : default;
        return v.Kind == ValueKind.Range;
    }
}

/// <summary>
/// A list where a function takes one value: =LARGE(B1:B10,{1,2,3}), =COUNTIF(A1:A9,A1:A9), =INDEX(A1:A9,{1,3}). Excel
/// calls the function for each value of the list, and the answers make an array. The rules are Excel's own, as Excel for
/// Mac 16.118 answered some 55,000 formulas in December 2026 (Tests/excel-lists.txt, excel-nested.txt).
/// </summary>
internal static partial class FunctionTable
{
    /// <summary>What becomes of a list where a function takes one value.</summary>
    enum Lists : byte
    {
        /// <summary>There is an answer for each value, in every kind of formula.</summary>
        Every,
        /// <summary>
        /// The lookups. So it is in a dynamic array formula, and in an old array formula over several cells. An ordinary
        /// formula, and an old array formula in one cell, take the first value alone, unless the list is handed on value
        /// by value (HandsOn).
        /// </summary>
        Handed,
        /// <summary>
        /// The functions whose answer is an array of its own. Of the answer to each value only the first value is taken;
        /// an ordinary formula, and an old array formula in one cell, look at the first value of the list alone and keep
        /// its whole answer, unless the list is handed on value by value.
        /// </summary>
        First,
    }

    /// <summary>The bit that stands for an argument in a set of arguments. From the 28th on they go in pairs, as those of COUNTIFS and SUMIFS do.</summary>
    internal static int BitOf(int argument) => argument < 28 ? argument : 28 + (argument & 1);

    /// <summary>
    /// The function called for each value of the lists that stand in the arguments <paramref name="each"/> (a bit for
    /// each). Several lists are gone through side by side, a single row or column being repeated; a place that a list
    /// does not reach is #N/A there. An argument in <paramref name="reference"/> is the function's own affair where it is
    /// a reference. A list in the argument <paramref name="own"/> alone the function answers for itself, and quicker.
    /// </summary>
    static Fn ForEach(Fn fn, int each, Lists lists = Lists.Every, int reference = 0, int own = -1) => (ctx, call) =>
    {
        int[] open = ctx.Dynamic ? call.Open ??= OpenTo(call, each, rows: false) : call.OpenToRows ??= OpenTo(call, each, rows: true);
        if (open.Length == 0) return fn(ctx, call);
        Use use = ctx.Use;
        bool every = lists == Lists.Every || ctx.Dynamic || ctx.OverCells;
        var args = (Node[])call.Args.Clone();
        List<(ElementNode Place, ArrayValue Values)>? parts = null;
        int rows = 1, cols = 1;
        foreach (int i in open)
        {
            var arg = args[i];
            if ((reference >> BitOf(i) & 1) != 0 && arg.TryArea(ctx, out _))
            {
                if (ctx.Blocked) return Value.Empty;
                continue;
            }
            Value v = Listed(ctx, arg);
            if (ctx.Blocked) return Value.Empty;
            // Cells and their values are two things here, and which of them a name for IFERROR hands on the two Excels do not agree on.
            if ((reference >> BitOf(i) & 1) != 0 && v.Kind == ValueKind.Array && v.AsArray.OfCells) return ctx.Decline(EvalContext.CellsOrValues);
            // Which of the two Excels is right turns on nothing that is in the formula: for viewing only.
            if (ctx.OfName && lists != Lists.Every && EvalContext.Several(v)) ctx.TaintedByInput = true;
            // Nor does a list make sense for const or stats of LINEST, LOGEST, TREND and GROWTH (the only ones of their kind that take cells there). Excel for
            // Windows gives an answer for each of its values where it comes from a name of LET or a parameter, in an ordinary formula too.
            if (lists == Lists.First && reference != 0 && EvalContext.Several(ctx.Ordinary ? arg.As(ctx, Use.Whole) : v)) ctx.TaintedByInput = true;
            if (v.Kind >= ValueKind.Range && !every)
            {
                var hands = HandsOn(arg);
                if (hands == Hands.Mixed) return ctx.Decline("a list of which only a part is handed on value by value");
                if (hands != Hands.Each) v = FirstCell(ctx, v);
                if (ctx.Blocked) return Value.Empty;
            }
            var place = new ElementNode(v);
            args[i] = place;
            if (v.Kind < ValueKind.Range) continue;
            var values = ctx.ToArray(v);
            rows = Math.Max(rows, values.Rows);
            cols = Math.Max(cols, values.Cols);
            (parts ??= []).Add((place, values));
        }
        var given = new FuncNode(call.Def, args) { LastStats = call.LastStats ??= new WeakReference<RangeStats>?[args.Length] };
        if (parts == null || (parts.Count == 1 && own >= 0 && own < args.Length && ReferenceEquals(args[own], parts[0].Place)))
        {
            ctx.Use = use;
            ctx.Among = false;
            return fn(ctx, given);
        }
        // A list of references, one for each value, is handed on by these: what Excel makes of it in an old array
        // formula over several cells is not known.
        if (ctx.OverCells && use == Use.Reference && call.Def.Name is "INDEX" or "XLOOKUP" or "TAKE" or "DROP")
            return ctx.Decline("a list of references in an array formula over several cells");
        for (int i = 0; i < args.Length; i++)
            if (args[i] is not (ElementNode or ConstNode or MissingNode or CellRefNode or AreaRefNode)) args[i] = new OnceNode(args[i]);
        var result = new ArrayValue(rows, cols);
        for (int r = 0, k = 0; r < rows; r++)
            for (int c = 0; c < cols; c++, k++)
            {
                ctx.Tick();
                foreach (var (place, values) in parts) place.Value = Pick(values, default, r, c);
                ctx.Use = Use.Whole;
                ctx.Among = true;
                Value item = ctx.Nudge != 0 && call.Def.Inexact ? given.Moved(ctx, fn) : call.Def.Hair && !call.Def.HairOfEach ? ctx.Shifted(given, fn) : fn(ctx, given);
                if (!ctx.Blocked && item.Kind >= ValueKind.Range) item = FirstCell(ctx, item);
                if (ctx.Blocked)
                {
                    WaitForAll(ctx, call, result.Count);
                    return Value.Empty;
                }
                if (item.Kind == ValueKind.Number) { if (!double.IsFinite(item.Number)) item = NUM; }
                else if (item.Kind == ValueKind.Text)
                {
                    if (item.Text!.Length > Value.MostText) item = VALUE;
                    else ctx.Holding.Take(Holding.Of(item.Text));
                }
                else if (item.IsFunction) return ctx.Decline(EvalContext.FunctionAsValue);
                if (item.Error == ErrorCode.Unsupported) { ctx.TaintedByFunction = true; ctx.NotCalculated = true; }
                result.Set(k, item);
            }
        ctx.Among = false;
        ctx.EachMoved = call.Def.Hair && !call.Def.HairOfEach;
        result.DetectNumbers();
        return Value.Arr(result);
    };

    /// <summary>
    /// Which of these arguments may turn out to be a list. That never changes for a call, and is looked at once: for dynamic array formulas, and
    /// for the others, in which <paramref name="rows"/> what ROW and COLUMN give may be a list of one.
    /// </summary>
    static int[] OpenTo(FuncNode call, int each, bool rows)
    {
        List<int>? open = null;
        for (int i = 0; i < call.Args.Length; i++)
            if ((each >> BitOf(i) & 1) != 0 && call.Args[i] is not ElementNode && (!Shape.OneValue(call.Args[i]) || Shape.CountsARow(call.Args[i], rows))) (open ??= []).Add(i);
        return open == null ? [] : [.. open];
    }

    /// <summary>The first value of an array. Of a range the first cell, but in an ordinary formula the cell in the formula's own row or column.</summary>
    static Value FirstCell(EvalContext ctx, in Value v)
    {
        if (v.Kind != ValueKind.Range || ctx.Ordinary) return ctx.FirstOf(v);
        var area = v.AsRange.Area;
        return ctx.ReadCell(area.Sheet, area.Row0, area.Col0);
    }

    /// <summary>
    /// INDEX and XLOOKUP wait only for the cells they turn out to need, one at a time. For a long list, which begins
    /// afresh each time, that would be as many beginnings as it has values: it waits for the whole range, if the
    /// formula does not stand in it.
    /// </summary>
    static void WaitForAll(EvalContext ctx, FuncNode call, int values)
    {
        int at = call.Def.Name switch { "INDEX" => 0, "XLOOKUP" => 2, _ => -1 };
        if (values < 100 || at < 0 || call.Args[at] is not AreaRefNode written || !written.TryArea(ctx, out var area)) return;
        area = area.Used();
        if (!(ReferenceEquals(area.Sheet, ctx.Sheet) && ctx.Row >= area.Row0 && ctx.Row <= area.Row1 && ctx.Col >= area.Col0 && ctx.Col <= area.Col1)) ctx.Need = area;
    }

    enum Hands : byte
    {
        /// <summary>One value, whatever it is worked out from.</summary>
        One,
        /// <summary>A list, of which the lookup takes the first value.</summary>
        First,
        /// <summary>A list that is handed on value by value.</summary>
        Each,
        /// <summary>Both, in one expression: what Excel makes of that is not known.</summary>
        Mixed,
    }

    /// <summary>
    /// Whether an ordinary formula, or an old array formula in one cell, hands a list on value by value to a lookup or to
    /// a function that gives an array. It does so with N, T or a function of the former Analysis ToolPak round what may be
    /// a reference, or round another such call: =INDEX(A1:A9,N(IF(1,{1,3}))) gives two values where =INDEX(A1:A9,{1,3})
    /// gives the first, a trick as old as array formulas. Operators, functions of single values and the arguments of one
    /// value of all the others hand on what stands in them.
    /// </summary>
    static Hands HandsOn(Node node)
    {
        var hands = Hands.One;
        void Join(Hands more)
        {
            if (hands == Hands.One) hands = more;
            else if (more != Hands.One && more != hands) hands = Hands.Mixed;
        }
        while (true)
            switch (node)
            {
                case ValueOnlyNode only: node = only.Inner; continue;
                case UnaryNode unary: node = unary.Operand; continue;
                // A sum of many cells hangs from its left side: gone down in a loop.
                case BinaryNode binary: Join(HandsOn(binary.Right)); node = binary.Left; continue;
                case FuncNode { Def.HandsOn: true } call:
                    if (Shape.OneValue(call)) return hands;
                    bool each = false;
                    foreach (var arg in call.Args) each |= MayRefer(arg) && !Shape.OneValue(arg) || arg is FuncNode { Def.HandsOn: true } inner && HandsOn(inner) == Hands.Each;
                    Join(each ? Hands.Each : Hands.First);
                    return hands;
                case FuncNode call when IsOfSingleValues(call.Def) || call.Def.OfEach != 0:
                    for (int i = 0; i < call.Args.Length; i++)
                        if (IsOfSingleValues(call.Def) || (call.Def.OfEach >> BitOf(i) & 1) != 0) Join(HandsOn(call.Args[i]));
                    return hands;
                default:
                    Join(Shape.OneValue(node) ? Hands.One : Hands.First);
                    return hands;
            }
    }

    /// <summary>Every second argument: from the second on in COUNTIFS, from the third on in SUMIFS.</summary>
    const int EvenOnes = 0x2AAAAAAA, OddOnes = 0x55555554;

    /// <summary>Which arguments of which functions take one value, and what becomes of a list there.</summary>
    static void MarkLists()
    {
        static void Mark(string names, int each, Lists lists = Lists.Every, int reference = 0, int own = -1)
        {
            foreach (string name in names.Split(' '))
            {
                var def = table[name];
                Fn spread = ForEach(def.Call, each, lists, reference, own);
                if (ofSingleValues.Contains(def.Call)) ofSingleValues.Add(spread);
                table[name] = def.With(spread);
                table[name].OfEach = table[name].Lifts = each;
                table[name].Spreads = lists == Lists.Every;
            }
        }

        Mark("LARGE SMALL PERCENTILE PERCENTILE.INC PERCENTILE.EXC QUARTILE QUARTILE.INC QUARTILE.EXC TRIMMEAN COUNTIF SUMIF AVERAGEIF IRR TEXTJOIN ARRAYTOTEXT", 1 << 1);
        Mark("PERCENTRANK PERCENTRANK.INC PERCENTRANK.EXC Z.TEST ZTEST MIRR", 1 << 1 | 1 << 2);
        Mark("RANK RANK.EQ RANK.AVG", 1 << 0 | 1 << 2);
        Mark("COUNTIFS", EvenOnes);
        Mark("SUMIFS AVERAGEIFS MAXIFS MINIFS", OddOnes);
        Mark("MATCH", 1 << 0 | 1 << 2, reference: 1 << 2);
        Mark("LOOKUP FORECAST FORECAST.LINEAR NPV SUBTOTAL ERROR.TYPE", 1 << 0);
        Mark("XMATCH", 1 << 0 | 1 << 2 | 1 << 3, own: 0);
        Mark("STANDARDIZE", 1 << 0 | 1 << 1 | 1 << 2);
        Mark("T.TEST TTEST PROB", 1 << 2 | 1 << 3);
        Mark("AGGREGATE", 1 << 0 | 1 << 1);
        Mark("TEXTBEFORE TEXTAFTER", 1 << 0 | 1 << 2 | 1 << 3 | 1 << 4 | 1 << 5, own: 0);

        Mark("VLOOKUP HLOOKUP", 1 << 0 | 1 << 3, Lists.Handed);
        Mark("XLOOKUP", 1 << 0 | 1 << 4 | 1 << 5, Lists.Handed);
        Mark("INDEX", 1 << 1 | 1 << 2, Lists.Handed);

        Mark("SEQUENCE", 15, Lists.First);
        Mark("RANDARRAY", 31, Lists.First);
        Mark("MUNIT TEXTSPLIT HYPERLINK", 1 << 0, Lists.First);
        Mark("REGEXEXTRACT", 15, Lists.First);
        Mark("MAKEARRAY", 1 << 0 | 1 << 1, Lists.First);
        Mark("EXPAND TOCOL TOROW TAKE DROP", 1 << 1 | 1 << 2, Lists.First);
        Mark("WRAPROWS WRAPCOLS", 1 << 1 | 1 << 2, Lists.First);
        Mark("TREND GROWTH", 1 << 3, Lists.First, reference: 1 << 3);
        Mark("LINEST LOGEST", 1 << 2 | 1 << 3, Lists.First, reference: 1 << 2 | 1 << 3);

        // Those of the former Analysis ToolPak look at what they are given before a list is gone through: their ToolPak
        // rule stands round ForEach, where each is registered.
        foreach (var (names, each) in ((string, int)[])[("NETWORKDAYS WORKDAY", 3), ("NETWORKDAYS.INTL WORKDAY.INTL SERIESSUM", 7), ("XNPV FVSCHEDULE", 1), ("XIRR", 4)])
            foreach (string name in names.Split(' ')) table[name].OfEach = table[name].Lifts = each;
    }

    /// <summary>
    /// The functions that answer for each value of a list in more arguments than MarkLists names: not calculated for one there (the numbers of
    /// OFFSET, the ways of SORT and UNIQUE), or going through it themselves (the places of AGGREGATE). An error in another argument, met
    /// first, is the answer for each of those values too.
    /// </summary>
    static void MarkErrors()
    {
        static void Mark(string names, int each, bool alone = true)
        {
            foreach (string name in names.Split(' '))
            {
                var def = table[name];
                Fn ruled = ErrorForEach(def.Call, alone);
                table[name] = def.With(ruled);
                table[name].Lifts = def.Lifts | each;
            }
        }

        Mark("AGGREGATE", 1 << 3);
        Mark("DAVERAGE DCOUNT DCOUNTA DGET DMAX DMIN DPRODUCT DSTDEV DSTDEVP DSUM DVAR DVARP", 1 << 1 | 1 << 2);
        Mark("XMATCH", 0);
        Mark("OFFSET", 1 << 1 | 1 << 2 | 1 << 3 | 1 << 4);
        Mark("INDIRECT", 1 << 0 | 1 << 1);
        Mark("TRIMRANGE", 1 << 1 | 1 << 2);
        Mark("TEXTSPLIT", 1 << 3 | 1 << 4);
        Mark("FORECAST.ETS", 1 << 0 | 1 << 3 | 1 << 4 | 1 << 5);
        Mark("FORECAST.ETS.CONFINT", 1 << 0 | 1 << 3 | 1 << 4 | 1 << 5 | 1 << 6);
        Mark("FORECAST.ETS.SEASONALITY", 1 << 2 | 1 << 3);
        Mark("FORECAST.ETS.STAT", 1 << 2 | 1 << 3 | 1 << 4 | 1 << 5);
        // Of a list there an ordinary formula, and an old array formula in one cell, take the first value alone.
        Mark("INDEX", 1 << 3, alone: false);
        Mark("SORT", 1 << 3, alone: false);
        Mark("UNIQUE", 1 << 1 | 1 << 2, alone: false);
    }

    /// <summary>
    /// The function, and where its answer is an error, or holds nothing but errors, that answer once for each value of its lists:
    /// =OFFSET(A1,#N/A,{1,2,3}) fills three cells. With <paramref name="alone"/> also in an ordinary formula, and in an old array formula
    /// in one cell.
    /// </summary>
    static Fn ErrorForEach(Fn fn, bool alone) => (ctx, call) =>
    {
        Value v = fn(ctx, call);
        if (ctx.Blocked || !(alone || ctx.Dynamic || ctx.OverCells)) return v;
        bool nothingElse = v.Kind == ValueKind.Array ? OnlyErrors(v.AsArray) : v.IsError && v.Error != ErrorCode.Unsupported;
        return nothingElse ? OncePerValue(ctx, call, call.Def.Lifts, v) : v;
    };

    static bool OnlyErrors(ArrayValue array)
    {
        for (int i = 0; i < array.Count; i++)
            if (array.Get(i) is not { IsError: true, Error: not ErrorCode.Unsupported }) return false;
        return array.Count > 0;
    }

    /// <summary>
    /// An answer that is an error, or holds nothing else, once for each value of the lists that stand in the arguments <paramref name="each"/>:
    /// for viewing only where that makes it larger, since Excel may give another error for some of the values.
    /// </summary>
    static Value OncePerValue(EvalContext ctx, FuncNode call, int each, in Value answer, int but = -1)
    {
        int rows = 1, cols = 1;
        for (int i = 0; i < call.Args.Length; i++)
        {
            var arg = call.Args[i];
            if (i == but || (each >> BitOf(i) & 1) == 0 || Shape.OneValue(arg)) continue;
            Value v = Listed(ctx, arg);
            if (ctx.Blocked) return Value.Empty;
            // The database functions refuse cells there, however many, and AGGREGATE takes the first of them for the place.
            if (v.Kind < ValueKind.Range || v.Kind == ValueKind.Range && (IsOfDatabase(call.Def) || i == 3 && call.Def.Name == "AGGREGATE")) continue;
            var values = ctx.ToArray(v);
            if (ctx.Blocked) return Value.Empty;
            rows = Math.Max(rows, values.Rows);
            cols = Math.Max(cols, values.Cols);
        }
        var had = answer.Kind == ValueKind.Array ? answer.AsArray : null;
        if (rows <= (had?.Rows ?? 1) && cols <= (had?.Cols ?? 1)) return answer;
        ctx.TaintedByFunction = true;
        if ((long)rows * cols > RangeArea.MostAsArray) return ctx.Decline(TooLarge);
        var errors = new ArrayValue(rows, cols);
        for (int r = 0, k = 0; r < rows; r++)
            for (int c = 0; c < cols; c++, k++) errors.Set(k, Pick(had, answer, r, c));
        return Value.Arr(errors);
    }
}
