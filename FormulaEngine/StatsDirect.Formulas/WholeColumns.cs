#nullable enable
using System;
using System.Collections.Generic;

namespace StatsDirect.Formulas;

// Arithmetic on whole columns: =SUMPRODUCT((A:A="x")*(B:B>5)), =INDEX(C:C,MATCH(1,(A:A=E1)*(B:B=F1),0)).
//
// Excel works such a formula out for each of the 1,048,576 rows, which is why it is slow there, and so did this engine:
// five arrays of a million values, a tenth of a second for each formula. But below the last row in use one row is like
// the next. Every cell read there is empty, and an operator or a function of single values gives the same for the same.
// So the formula is worked out for the rows in use and one row more, which stands for all the rest.
//
// Whether that is the answer turns on what the function round it makes of the rest. One row says to MAX or MATCH what a
// million do; to SUM only when it adds nothing; to AVERAGE only when it holds no number. So the argument is first worked
// out for two of the rows below alone, and where the rest would count, the formula goes through the whole columns
// after all: =SUM((A:A="")*1) counts a million blanks.

/// <summary>What the rows below the last one in use mean to a function that goes through them.</summary>
internal enum Rest : byte
{
    /// <summary>One of them says what all of them do: MAX, AND, MATCH, UNIQUE.</summary>
    Once,
    /// <summary>Nothing, unless they hold a number other than 0: SUM.</summary>
    Added,
    /// <summary>Nothing, unless they hold a number: COUNT, AVERAGE, MEDIAN.</summary>
    Counted,
    /// <summary>Nothing, if one of the arrays holds 0 there, or no number: SUMPRODUCT.</summary>
    Multiplied,
    /// <summary>Nothing, if one of the two arrays holds no number there: CORREL.</summary>
    Paired,
    /// <summary>Nothing, unless they are chosen: FILTER's second argument.</summary>
    Chosen,
    /// <summary>Nothing, unless they hold text: CONCAT, TEXTJOIN.</summary>
    Joined,
    /// <summary>Nothing to LOOKUP, where every number is no more than the one looked for and the rows below hold none: it finds the last.</summary>
    Last,
}

/// <summary>Which arguments of a function may be cut down to the rows in use, and what becomes of the rest.</summary>
/// <param name="Cuts">The arguments (bit 0 for the first; bit 30 for the 31st and all after it).</param>
/// <param name="Bare">A whole column by itself is made an array too (FILTER, UNIQUE). SUM and its kin read only the rows in use of one anyway.</param>
/// <param name="Shapes">The arrays must have one shape: an argument without a whole column cannot stand beside one that is cut.</param>
/// <param name="When">What the other arguments must be.</param>
internal sealed record WholeRule(Rest Rest, int Cuts = -1, bool Bare = false, bool Shapes = false, Func<Node[], bool>? When = null);

/// <summary>A call of a function over arithmetic on whole columns, made ready to be worked out for the rows in use (WholeRule).</summary>
internal sealed class WholeColumns
{
    static readonly WholeColumns none = new([], null!, null, 0);

    /// <summary>The whole columns in the arguments, each once for every time it is written.</summary>
    readonly List<RefTemplate> columns;
    /// <summary>The call with each of them as a RowsInUseNode, and the same arguments for the look at the rest.</summary>
    readonly FuncNode call;
    readonly FuncNode? test;
    /// <summary>How many such looks stand inside one another here. Each works out twice what stands in it.</summary>
    readonly int levels;

    const int MostLevels = 3, MostDeep = 64;

    WholeColumns(List<RefTemplate> columns, FuncNode call, FuncNode? test, int levels) { this.columns = columns; this.call = call; this.test = test; this.levels = levels; }

    /// <summary>Null where a call is no such arithmetic. That never changes for a call, and is looked at once.</summary>
    public static WholeColumns? Of(FuncNode call)
    {
        var known = call.Whole ??= Look(call) ?? none;
        return ReferenceEquals(known, none) ? null : known;
    }

    // ---- made ready ----

    static WholeColumns? Look(FuncNode written)
    {
        var rule = written.Def.Whole!;
        if (!Any(written.Args, out int levels) || (rule.When != null && !rule.When(written.Args))) return null;
        if (rule.Rest != Rest.Once && ++levels > MostLevels) return null;
        var args = (Node[])written.Args.Clone();
        var columns = new List<RefTemplate>();
        int cut = 0;
        bool worked = false;
        for (int i = 0; i < args.Length; i++)
        {
            if ((rule.Cuts >> Math.Min(i, 30) & 1) == 0 || args[i] is MissingNode) continue;
            int before = columns.Count;
            if (Cut(args[i], columns, 0) is not { } made) return null;
            if (columns.Count == before && !rule.Shapes) continue;
            worked |= columns.Count != before && (rule.Bare || args[i] is not AreaRefNode);
            args[i] = made;
            cut |= 1 << Math.Min(i, 30);
        }
        if (!worked) return null;
        var look = rule.Rest == Rest.Once ? null : new FuncNode(written.Def.With((ctx, call) => Value.Bool(Silent(ctx, call, rule.Rest, cut))), args) { Whole = none };
        return new WholeColumns(columns, new FuncNode(written.Def, args) { AtTop = written.AtTop, Whole = none }, look, levels);
    }

    static bool IsWhole(in RefTemplate r) => r.Row0Fixed && r.Row1Fixed && Math.Max(r.Row0, r.Row1) == Sheet.MaxRows - 1 && Math.Min(r.Row0, r.Row1) < Sheet.MaxRows / 2;

    /// <summary>Whether a whole column stands in a calculation in these arguments, and how deep the looks at the rest go inside them.</summary>
    static bool Any(Node[] args, out int levels)
    {
        bool any = false;
        levels = 0;
        var left = new Stack<Node>(args);
        while (left.TryPop(out var node))
            switch (node)
            {
                case AreaRefNode area: any |= IsWhole(area.Ref); break;
                case UnaryNode unary: left.Push(unary.Operand); break;
                case BinaryNode binary: left.Push(binary.Left); left.Push(binary.Right); break;
                case FuncNode inner:
                    if (inner.Def.Whole != null && Of(inner) is { } known) { levels = Math.Max(levels, known.levels); any = true; }
                    else foreach (var arg in inner.Args) left.Push(arg);
                    break;
            }
        return any;
    }

    /// <summary>
    /// The same part of the formula for the rows in use: whole columns become RowsInUseNodes in operators and in the
    /// arguments of one value of functions that answer for each. All else is the same for every row (SameForRowsNode).
    /// Null where it goes too deep.
    /// </summary>
    static Node? Cut(Node node, List<RefTemplate> columns, int depth)
    {
        if (depth > MostDeep) return null;
        int before = columns.Count;
        switch (node)
        {
            case MissingNode or CellRefNode or ConstNode { Value.Kind: < ValueKind.Range }: return node;
            case AreaRefNode area when IsWhole(area.Ref):
                columns.Add(area.Ref);
                return new RowsInUseNode(area.Ref);
            case UnaryNode unary:
                if (Cut(unary.Operand, columns, depth + 1) is not { } operand) return null;
                if (columns.Count != before) return new UnaryNode(unary.Op, operand);
                break;
            case BinaryNode binary:
                if (Cut(binary.Left, columns, depth + 1) is not { } left || Cut(binary.Right, columns, depth + 1) is not { } right) return null;
                if (columns.Count != before) return new BinaryNode(binary.Op, left, right) { Last = binary.Last };
                break;
            case FuncNode call when FunctionTable.AnswersForEach(call.Def) is int each and not 0:
                var args = (Node[])call.Args.Clone();
                for (int i = 0; i < args.Length; i++)
                    if ((each >> FunctionTable.BitOf(i) & 1) != 0)
                    {
                        if (Cut(args[i], columns, depth + 1) is not { } made) return null;
                        args[i] = made;
                    }
                if (columns.Count != before) return new FuncNode(call.Def, args) { AtTop = call.AtTop, Whole = none };
                break;
        }
        return new SameForRowsNode(node);
    }

    // ---- worked out ----

    /// <summary>The call's answer from the rows in use. False where the rest counts, and the call is worked out as it is written.</summary>
    public bool Answer(EvalContext ctx, Use use, FuncNode written, out Value answer)
    {
        answer = Value.Empty;
        // In the second look at a saved result each step is moved by its turn (EvalContext.Move).
        if (ctx.Nudge != 0) return false;
        int first = -1, below = 0;
        foreach (var column in columns)
        {
            if (!column.Resolve(ctx.Sheet, ctx.Row, ctx.Col, out var area) || (first >= 0 && first != area.Row0)) return false;
            // Where an array formula wants the cells of a column, or could fill them, one empty cell is not like the next (EvalContext.EmptyAt).
            if (ctx.Book.Calc.Rooms != 0 && ctx.Book.Calc.DoubtIn(area, ctx) != Doubt.None) return false;
            first = area.Row0;
            var held = area.Sheet.Columns;
            for (int c = area.Col0, end = Math.Min(area.Col1, held.Length - 1); c <= end; c++) below = Math.Max(below, held[c]?.Capacity ?? 0);
        }
        below = Math.Max(below, first + 1);
        if (below > Sheet.MaxRows / 2) return false;

        var outside = (ctx.FirstRow, ctx.LastRow, ctx.RowsDiffer, ctx.NotCalculated, ctx.TaintedByInput, ctx.TaintedByFunction, ctx.ReadCircular, ctx.ReadBeyond, ctx.Refused);
        long bytes = ctx.Holding.Bytes;
        var start = ctx.Here();
        void Forget() => (ctx.NotCalculated, ctx.TaintedByInput, ctx.TaintedByFunction, ctx.ReadCircular, ctx.ReadBeyond, ctx.Refused) =
            (outside.NotCalculated, outside.TaintedByInput, outside.TaintedByFunction, outside.ReadCircular, outside.ReadBeyond, outside.Refused);
        ctx.RowsDiffer = false;
        bool silent = true;
        if (test != null)
        {
            // LOOKUP's numbers are looked at in the rows in use, all others' in two of those below them: with two of
            // them every function answers for several values, as it does for the whole column.
            (ctx.FirstRow, ctx.LastRow) = test.Def.Name == "LOOKUP" ? (first, below) : (below, below + 1);
            // Nor is anything chosen in it: the choices are those of the call itself (Weighing.cs).
            ctx.Comparing = false;
            Value look = test.As(ctx, Use.Whole);
            ctx.BackTo(start);
            silent = look.IsBoolean && look.Number != 0;
            // What it read says nothing yet: LOOKUP itself reads one cell of the results, not all of them.
            if (!ctx.Blocked) Forget();
        }
        if (silent && !ctx.Blocked && !ctx.RowsDiffer)
        {
            (ctx.FirstRow, ctx.LastRow) = (first, below);
            answer = call.As(ctx, use);
        }
        bool differ = ctx.RowsDiffer, done = ctx.Blocked || (silent && !differ);
        (ctx.FirstRow, ctx.LastRow, ctx.RowsDiffer) = (outside.FirstRow, outside.LastRow, outside.RowsDiffer);
        // Something in it has rows of its own (=SUM((A:A="x")*{1;2;3})): not tried again.
        if (differ) written.Whole = none;
        if (done) return true;
        Forget();
        ctx.BackTo(start);
        ctx.Holding.Bytes = bytes;
        return false;
    }

    /// <summary>
    /// Whether the rows below the last one in use change nothing. Worked out for two of them, with the arguments read as
    /// the function itself reads them. An error among them is the answer, or is passed over, however many there are.
    /// </summary>
    static bool Silent(EvalContext ctx, FuncNode call, Rest rest, int cut)
    {
        double[]? product = null;
        bool missing = false;
        double most = double.PositiveInfinity;
        if (rest == Rest.Last)
        {
            Value key = ctx.OneOf(call.Args[0]);
            if (ctx.Blocked || key.Kind != ValueKind.Number) return false;
            most = key.Number;
        }
        for (int i = 0; i < call.Args.Length; i++)
        {
            if ((cut >> Math.Min(i, 30) & 1) == 0) continue;
            var rows = ctx.ArrayArg(call.Args[i]);
            if (rows == null) return false;
            bool number = false, added = false, said = false;
            for (int k = 0; k < rows.Count; k++)
            {
                var kind = (ValueKind)rows.Kinds[k];
                number |= kind == ValueKind.Number;
                added |= kind is ValueKind.Number or ValueKind.Boolean && rows.Numbers[k] != 0;
                said |= kind is ValueKind.Number or ValueKind.Boolean || (kind == ValueKind.Text && rows.Get(k).Text!.Length != 0);
            }
            switch (rest)
            {
                case Rest.Added:
                    for (int k = 0; k < rows.Count; k++)
                        if (rows.Kinds[k] == (byte)ValueKind.Number && rows.Numbers[k] != 0) return false;
                    break;
                case Rest.Counted: if (number) return false; break;
                case Rest.Joined: if (said) return false; break;
                case Rest.Chosen: if (i == 1 && added) return false; break;
                case Rest.Paired: missing |= !number; break;
                case Rest.Multiplied:
                    if (product == null) Array.Fill(product = new double[rows.Count], 1);
                    if (product.Length != rows.Count) return true;      // no one shape: an error, for as many rows as there are
                    for (int k = 0; k < rows.Count; k++) product[k] *= rows.Kinds[k] == (byte)ValueKind.Number ? rows.Numbers[k] : 0;
                    break;
                case Rest.Last:
                    if (rows.Cols != 1) return false;
                    if (i != 1) break;
                    if (rows.Kinds[rows.Count - 1] == (byte)ValueKind.Number) return false;
                    for (int k = 0; k < rows.Count; k++)
                        if (rows.Kinds[k] == (byte)ValueKind.Number && !(rows.Numbers[k] <= most)) return false;
                    break;
            }
        }
        return rest switch
        {
            Rest.Paired => missing,
            Rest.Multiplied => product == null || Array.TrueForAll(product, x => x == 0),
            _ => true,
        };
    }

    // ---- which functions ----

    /// <summary>An argument that is written as this number (FALSE for 0, TRUE for 1), or is left out where that means the same.</summary>
    static bool Is(Node[] args, int i, double value, bool orAbsent) =>
        i >= args.Length ? orAbsent : args[i] is MissingNode ? value == 0 : args[i] is ConstNode { Value.Kind: ValueKind.Number or ValueKind.Boolean } c && c.Value.Number == value;

    public static void Mark(Func<string, FunctionDef> table)
    {
        void For(string names, WholeRule rule) { foreach (string name in names.Split(' ')) table(name).Whole = rule; }

        For("SUM SUMSQ", new(Rest.Added));
        For("SUMPRODUCT", new(Rest.Multiplied, Shapes: true));
        For("MAX MIN AND OR", new(Rest.Once));
        For("COUNT AVERAGE MEDIAN PRODUCT GEOMEAN HARMEAN STDEV STDEV.S STDEV.P STDEVP VAR VAR.S VAR.P VARP DEVSQ AVEDEV SKEW SKEW.P KURT MODE MODE.SNGL", new(Rest.Counted));
        For("LARGE SMALL PERCENTILE PERCENTILE.INC PERCENTILE.EXC QUARTILE QUARTILE.INC QUARTILE.EXC TRIMMEAN PERCENTRANK PERCENTRANK.INC PERCENTRANK.EXC Z.TEST ZTEST", new(Rest.Counted, Cuts: 1));
        For("T.TEST TTEST F.TEST FTEST", new(Rest.Counted, Cuts: 3, Shapes: true));
        For("CORREL PEARSON SLOPE INTERCEPT RSQ STEYX COVAR COVARIANCE.P COVARIANCE.S SUMXMY2 SUMX2MY2 SUMX2PY2", new(Rest.Paired, Cuts: 3, Shapes: true));
        For("FORECAST FORECAST.LINEAR", new(Rest.Paired, Cuts: 6, Shapes: true));
        For("CONCAT", new(Rest.Joined));
        For("TEXTJOIN", new(Rest.Joined, Cuts: ~3, When: args => Is(args, 1, 1, false)));
        // The first that matches exactly; a search by halving goes another way through a longer column.
        For("MATCH", new(Rest.Once, Cuts: 2, When: args => Is(args, 2, 0, false)));
        For("XMATCH", new(Rest.Once, Cuts: 2, When: args => Is(args, 2, 0, true) && Is(args, 3, 1, true)));
        For("XLOOKUP", new(Rest.Once, Cuts: 6, Shapes: true, When: args => Is(args, 4, 0, true) && Is(args, 5, 1, true)));
        For("VLOOKUP", new(Rest.Once, Cuts: 2, When: args => Is(args, 3, 0, false)));
        // =LOOKUP(2,1/(A:A<>""),B:B), the last row that is filled.
        For("LOOKUP", new(Rest.Last, Cuts: 6, Shapes: true));
        For("FILTER", new(Rest.Chosen, Cuts: 3, Bare: true, Shapes: true));
        For("UNIQUE", new(Rest.Once, Cuts: 1, Bare: true, When: args => args.Length == 1));
    }
}

/// <summary>A whole column in such a calculation: its rows in use and one more, or two of those below (WholeColumns.Answer).</summary>
internal sealed class RowsInUseNode(RefTemplate reference) : Node
{
    public override Value Eval(EvalContext ctx) => As(ctx, Use.Whole);

    // Where one value is taken it is the cell in the formula's own row, wherever that lies.
    public override Value As(EvalContext ctx, Use use) =>
        !reference.Resolve(ctx.Sheet, ctx.Row, ctx.Col, out var area) ? Value.Err(ErrorCode.Ref) : ctx.CellsFor(use == Use.One ? area : Rows(ctx, area), use);

    public override bool TryArea(EvalContext ctx, out RangeArea area)
    {
        if (!reference.Resolve(ctx.Sheet, ctx.Row, ctx.Col, out area)) return false;
        area = Rows(ctx, area);
        return true;
    }

    static RangeArea Rows(EvalContext ctx, in RangeArea area) => new(area.Sheet, ctx.FirstRow, area.Col0, ctx.LastRow, area.Col1);
}

/// <summary>A part of such a calculation that names no whole column: the same for every row, so long as it has no rows of its own.</summary>
internal sealed class SameForRowsNode(Node inner) : Node
{
    public override Value Eval(EvalContext ctx) => As(ctx, Use.Whole);

    public override Value As(EvalContext ctx, Use use)
    {
        Value v = inner.As(ctx, use);
        if (v.Kind == ValueKind.Array ? v.AsArray.Rows != 1 : v.Kind == ValueKind.Range && v.AsRange.Area.Rows != 1) ctx.RowsDiffer = true;
        return v;
    }

    public override bool TryArea(EvalContext ctx, out RangeArea area)
    {
        if (!inner.TryArea(ctx, out area)) return false;
        if (area.Rows != 1) ctx.RowsDiffer = true;
        return true;
    }
}
