#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace StatsDirect.Formulas;

/// <summary>What the place that a part of a formula stands in takes from it (Node.As).</summary>
internal enum Use : byte
{
    /// <summary>The value. Of a reference to one cell that is the cell's value.</summary>
    Whole,
    /// <summary>
    /// The same, except that a reference to one cell stays a reference: a Range value of one cell. A total passes over
    /// a text in a cell that INDEX or IF hands it, as it does in a cell that it names itself: =SUM(INDEX(E1:E8,3)) is
    /// =SUM(E3).
    /// </summary>
    Reference,
    /// <summary>
    /// One value, in an ordinary formula: either side of an operator, an argument of a function of single values. Of
    /// a range that is the cell in the formula's own row or column (EvalContext.CellsFor).
    /// </summary>
    One,
}

/// <summary>One part of a parsed formula.</summary>
internal abstract class Node
{
    /// <summary>The value at the cell the context names. A reference to one cell gives that cell's value.</summary>
    public abstract Value Eval(EvalContext ctx);

    /// <summary>
    /// The value for a place that takes it in its own way. Only what may give a reference, or an array of which Excel
    /// takes one value in some places, has a way of its own.
    /// </summary>
    public virtual Value As(EvalContext ctx, Use use) => Eval(ctx);

    /// <summary>The cells meant, when the node is a reference. Functions that read ranges ask this first (EvalContext.AreaOf).</summary>
    public virtual bool TryArea(EvalContext ctx, out RangeArea area) { area = default; return false; }
}

internal sealed class ConstNode : Node
{
    public readonly Value Value;
    /// <summary>It is written as a number less than any that keeps its figures. Excel takes that for 0, which is for viewing only here (Value.Vanished).</summary>
    readonly bool lost;

    public ConstNode(Value value)
    {
        Value = value;
        if (value.IsNumber && Column.IsLeast(value.Number)) (Value, lost) = (Value.Num(0), true);
        else if (value.Kind == ValueKind.Array)
            foreach (ref double x in value.AsArray.Numbers.AsSpan()) if (Column.IsLeast(x)) (x, lost) = (0, true);
    }

    public override Value Eval(EvalContext ctx)
    {
        if (lost) Value.Unsure++;
        ctx.FoldIn(Value);
        return Value;
    }
}

/// <summary>An argument left out, as the second one in IF(A1,,0).</summary>
internal sealed class MissingNode : Node
{
    public static readonly MissingNode Instance = new();
    public override Value Eval(EvalContext ctx) => Value.Empty;
}

internal sealed class CellRefNode(RefTemplate reference) : Node
{
    public readonly RefTemplate Ref = reference;

    public override Value Eval(EvalContext ctx)
    {
        int row = Ref.Row0Fixed ? Ref.Row0 : ctx.Row + Ref.Row0, col = Ref.Col0Fixed ? Ref.Col0 : ctx.Col + Ref.Col0;
        if ((uint)row >= Sheet.MaxRows || (uint)col >= Sheet.MaxColumns) return Value.Err(ErrorCode.Ref);
        return ctx.ReadCell(Ref.OnSheet ?? ctx.Sheet, row, col);
    }

    public override Value As(EvalContext ctx, Use use) => use == Use.Reference && TryArea(ctx, out var area) ? ctx.CellsFor(area, use) : Eval(ctx);

    public override bool TryArea(EvalContext ctx, out RangeArea area) => Ref.Resolve(ctx.Sheet, ctx.Row, ctx.Col, out area);
}

internal sealed class AreaRefNode(RefTemplate reference) : Node
{
    public readonly RefTemplate Ref = reference;

    public override Value Eval(EvalContext ctx) => As(ctx, Use.Whole);

    public override Value As(EvalContext ctx, Use use) =>
        Ref.Resolve(ctx.Sheet, ctx.Row, ctx.Col, out var area) ? ctx.CellsFor(area, use) : Value.Err(ErrorCode.Ref);

    public override bool TryArea(EvalContext ctx, out RangeArea area) => Ref.Resolve(ctx.Sheet, ctx.Row, ctx.Col, out area);
}

/// <summary>D3#: everything the array formula in D3 fills.</summary>
internal sealed class SpillRefNode(Node anchor) : Node
{
    public override bool TryArea(EvalContext ctx, out RangeArea area)
    {
        if (!anchor.TryArea(ctx, out area)) return false;
        var sheet = area.Sheet;
        var column = sheet.ColOrNull(area.Col0);
        // A cell that holds no formula has no array, so there is no range to give: #REF!. That is an emptied cell, a
        // cell typed over since, and a cell that another formula's array fills.
        if (column == null || area.Row0 >= column.Capacity || !column.HasFormula(area.Row0)) return false;
        if (column.IsDirty(area.Row0)) { ctx.Block(area); return true; }
        // The range is the formula's result as much as the values in it. Where that result is on hold, for viewing
        // only, not calculated or in a ring, so is whatever asks for the range, were it only for its size.
        ctx.NoteCell(column, area.Row0);
        var spill = sheet.Spills.Count == 0 ? null : sheet.SpillAnchoredAt(area.Row0, area.Col0);
        if (spill != null) area = new RangeArea(sheet, spill.Row, spill.Col, spill.Row + spill.Rows - 1, spill.Col + spill.Cols - 1);
        return true;
    }

    public override Value Eval(EvalContext ctx) => As(ctx, Use.Whole);

    public override Value As(EvalContext ctx, Use use)
    {
        if (!TryArea(ctx, out var area)) return Value.Err(ErrorCode.Ref);
        return ctx.Blocked ? Value.Empty : ctx.CellsFor(area, use);
    }
}

/// <summary>
/// @A1:A10: the one cell of the range that shares the formula's row or column. Of anything else @ gives one value as
/// Excel does: of a range that a function gave back, again the cell in the formula's row or column; of an array, its
/// first value. What stands under the @ is worked out as it would be without it: @SUM(A1:A10*2) adds ten products. Of a list of references it
/// takes the first, with all its cells: for viewing only here (Shape.OneCell).
/// </summary>
internal sealed class SingleNode(Node inner) : Node
{
    public readonly Node Inner = inner;
    bool? ofReferences;
    /// <summary>There may be a list of references under it (Shape.MayListReferences).</summary>
    public bool OfReferences => ofReferences ??= Shape.MayListReferences(Inner);

    public override Value Eval(EvalContext ctx) => As(ctx, Use.Whole);

    public override Value As(EvalContext ctx, Use use)
    {
        RangeArea area;
        if (Inner is AreaRefNode or SpillRefNode)
        {
            // Only the one cell is read, and only that cell is waited for.
            if (!Inner.TryArea(ctx, out area)) return Value.Err(ErrorCode.Ref);
            if (ctx.Blocked) return Value.Empty;
        }
        else
        {
            // =LAMBDA(v,@VLOOKUP(2,A1:C5,v,FALSE))(D1:D2): of the columns that cells name, Excel takes the first in one place and the one in the
            // formula's own row in another, in an ordinary formula.
            if (ctx.Ordinary && ValueOnlyNode.Within(Inner) is FuncNode lookup && NameNode.ListsColumns(lookup)
                && ValueOnlyNode.Within(lookup.Args[2]) is LocalNode index && index.TryArea(ctx, out var columns) && !columns.IsSingleCell) ctx.TaintedByInput = true;
            var outside = ctx.UnderAt;
            ctx.UnderAt = ValueOnlyNode.Within(Inner);
            Value v = Inner.As(ctx, use == Use.Reference ? use : Use.Whole);
            ctx.UnderAt = outside;
            if (v.Kind == ValueKind.Array)
            {
                // Typed into Excel, =@IFERROR(1/0,A1:A6) becomes an ordinary formula without the @, which reads the cell of its
                // own row. The same formula from a file is a dynamic one and gives the first cell.
                if (ctx.OfCells && ctx.Kind != FormulaKind.Fixed && (Inner is ValueOnlyNode only ? only.Inner : Inner) is FuncNode { Def.Name: "IFERROR" or "IFNA" })
                    return ctx.Decline("an @ before IFERROR or IFNA that hands on cells");
                if (v.AsArray.OfCells) return ctx.FirstOf(v);
                if (OfReferences) ctx.TaintedByFunction = true;
                return v.AsArray.Count > 0 ? v.AsArray.Get(0) : Value.Empty;
            }
            if (v.Kind != ValueKind.Range || ctx.Blocked) return v;
            area = v.AsRange.Area;
        }
        if (!ctx.Crossing(area, out var cell)) return Value.Err(ErrorCode.Value);
        return ctx.CellsFor(cell, use == Use.Reference ? use : Use.Whole);
    }
}

/// <summary>
/// A name whose definition is a formula. In an ordinary formula, and in an old array formula, Excel works the name's
/// own formula out as an old array formula; where one value is wanted of it, it gives the first of an array and the
/// cell of a range in the formula's row or column. (A dynamic array formula reads it as if it were written there, and
/// so is a name read that is simply a reference or a value: none of these needs this node.)
/// </summary>
internal sealed class NameNode(Node inner, bool apart) : Node
{
    public const string ListOfColumns = "a name that is a VLOOKUP or a HLOOKUP of several columns or rows";

    public Node Inner => inner;
    public bool Apart => apart;

    public override Value Eval(EvalContext ctx) => As(ctx, Use.Whole);

    public override Value As(EvalContext ctx, Use use)
    {
        Value v;
        if (apart)
        {
            var kind = ctx.Kind;
            Zone zone = ctx.Zone, outer = ctx.OuterZone;
            ctx.Kind = FormulaKind.Fixed;
            ctx.Zone = ctx.OuterZone = Zone.Arrays;
            v = inner.As(ctx, use == Use.Reference ? use : Use.Whole);
            ctx.Kind = kind;
            ctx.Zone = zone;
            ctx.OuterZone = outer;
        }
        else v = inner.As(ctx, use);
        // What Excel gives of such a name follows no rule seen here: =SUM(name) takes the first column alone, =SUM(name*1) all.
        if (ListsColumns(inner) && !ctx.Blocked && EvalContext.Several(v)) return ctx.Decline(ListOfColumns);
        return use == Use.One ? ctx.FirstOf(v) : v;
    }

    /// <summary>Whether a name's formula is a lookup that may answer for several columns.</summary>
    public static bool ListsColumns(Node formula) => formula is FuncNode { Def.Name: "VLOOKUP" or "HLOOKUP" };

    public override bool TryArea(EvalContext ctx, out RangeArea area) => inner.TryArea(ctx, out area);
}

internal sealed class UnaryNode(char op, Node operand) : Node
{
    public char Op => op;
    public Node Operand => operand;

    public override Value Eval(EvalContext ctx)
    {
        if (ctx.Depth >= EvalContext.LookFrom && ctx.StackShort()) return ctx.Elsewhere(this);
        ctx.Depth++;
        Value v = ctx.OneOf(operand);
        ctx.Depth--;
        if (op == '+')
        {
            // A plus sign leaves every value as it is, and makes values of a reference: =SUM(+E3) counts TRUE in E3.
            return v.Kind == ValueKind.Range && !ctx.Blocked ? Value.Arr(ctx.ToArray(v)) : v;
        }
        if (v.Kind >= ValueKind.Range)
        {
            char o = op;
            return ctx.Map(v, x => Apply(o, x));
        }
        return Apply(op, v);
    }

    static Value Apply(char op, in Value v)
    {
        if (v.IsError) return v;
        if (!v.TryNumber(out double x)) return Value.NotANumber(v);
        return op == '-' ? Value.Num(-x) : Value.Quotient(x, 100);
    }
}

internal sealed class BinaryNode(char op, Node left, Node right) : Node
{
    public char Op => op;
    public Node Left => left;
    public Node Right => right;
    /// <summary>
    /// The formula's last operation, outside any brackets. Where that is + or -, Excel gives 0 for an answer that is
    /// only a rounding step away from nothing: =0.1+0.2-0.3 is 0, and =(0.1+0.2-0.3) is 5.55E-17 (Value.NearZero).
    /// </summary>
    public bool Last;
    // Only when this very sum is the first argument of ROUND with a known place.
    public int RoundPlace { get; init; } = int.MaxValue;

    public override Value Eval(EvalContext ctx)
    {
        // A sum of thousands of cells is thousands of these, each inside the next: see EvalContext.Depth. This method keeps to what it needs
        // while its two sides are worked out, for it is what fills the stack; what is made of them has one of its own.
        if (ctx.Depth >= EvalContext.LookFrom && ctx.StackShort()) return ctx.Elsewhere(this);
        Sides known = default;
        Begun(ctx, ref known);
        Value l = ctx.OneOf(left);
        Between(ctx, ref known);
        Value r = ctx.OneOf(right);
        return Joined(ctx, l, r, ref known);
    }

    /// <summary>What was known in the formula before the two sides of an operator were worked out, and between them.</summary>
    struct Sides
    {
        public bool Slight, LeftSlight;
        public int Loose, Raw;
        public long Held;
        public (int Made, int Raw, bool Only) Start;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    void Begun(EvalContext ctx, ref Sides known)
    {
        known.Slight = ctx.Slight;
        // A comparison is a choice by what stands on its two sides, and by nothing before them (Weighing.cs).
        if (Compares) ctx.Slight = false;
        known.Held = ctx.Holding.Bytes;
        known.Loose = ctx.Loose;
        known.Start = ctx.Before;
        ctx.Depth++;
    }

    void Between(EvalContext ctx, ref Sides known)
    {
        known.Raw = ctx.Raw;
        if (op != '/') return;
        // Whether a quotient is an error turns on the divisor alone.
        known.LeftSlight = ctx.Slight;
        ctx.Slight = false;
    }

    // A column of numbers against a single numeric threshold. Use the same comparison and
    // choices as Broadcast, also for a look which tries neighbouring figures as equal.
    bool NumericTest(EvalContext ctx, in Value l, in Value r, out Value each)
    {
        each = default;
        if (ctx.Blocked || op is not ('<' or '>' or 'G' or 'L') || !r.IsNumber) return false;
        var area = l.AsRange.Area;
        int n = area.Rows;
        if (area.Cols != 1 || n < 64 || area.Sheet.ColOrNull(area.Col0) is not { } c || c.Capacity <= area.Row1 ||
            c.Kinds.AsSpan(area.Row0, n).ContainsAnyExcept((byte)ValueKind.Number)) return false;

        if (EvalContext.AnyTaint(c, area.Row0, area.Row1)) ctx.TaintedByInput = true;
        bool together = ctx.Turn == EvalContext.Together && ctx.Slight;
        // Count the same space as the range copy and, in this look, the copies for AsFirst.
        ctx.Holding.Take((together ? 27L : 9L) * n);
        var result = new ArrayValue(n, 1);
        Array.Fill(result.Kinds, (byte)ValueKind.Boolean);
        var numbers = c.Numbers;
        double x = r.Number, near = together ? ctx.Nearby(1) : 0;
        ctx.Tick();
        int k = 0;
        if (Vector.IsHardwareAccelerated)
        {
            // Away from the boundary neither fifteen-figure rounding nor AsFirst can change
            // the outcome. The comparisons nearest the boundary still go through Order15.
            var threshold = new Vector<double>(x);
            var close = new Vector<double>(Math.Abs(x) * (2 * Math.Max(near, 1e-14)));
            for (; k <= n - Vector<double>.Count; k += Vector<double>.Count)
            {
                if ((k & 1023) == 0) EvalContext.Look();
                var p = new Vector<double>(numbers, area.Row0 + k);
                if (Vector.LessThanOrEqualAny(Vector.Abs(p - threshold), close))
                {
                    for (int j = k; j < k + Vector<double>.Count; j++) result.Numbers[j] = Answer(numbers[area.Row0 + j]);
                    continue;
                }
                var yes = op is '<' or 'L' ? Vector.LessThan(p, threshold) : Vector.GreaterThan(p, threshold);
                System.Numerics.Vector.ConditionalSelect(yes, Vector<double>.One, Vector<double>.Zero).CopyTo(result.Numbers, k);
            }
        }
        for (; k < n; k++)
        {
            if ((k & 1023) == 0) EvalContext.Look();
            result.Numbers[k] = Answer(numbers[area.Row0 + k]);
        }
        double Answer(double p)
        {
            int order = together && Math.Abs(p - x) <= near * Math.Max(Math.Abs(p), Math.Abs(x)) ? 0 : Value.Order15(p, x);
            return (op switch { '<' => order < 0, '>' => order > 0, 'G' => order >= 0, _ => order <= 0 }) ? 1 : 0;
        }
        each = Value.Arr(result);
        return true;
    }

    bool Compares => op is '=' or 'N' or '<' or '>' or 'L' or 'G';

    static bool Direct(Node node, BinaryNode sum) => ReferenceEquals(node, sum) ||
        node is FuncNode { Def.Name: "ABS", Args: [var term] } && ReferenceEquals(term, sum);

    [MethodImpl(MethodImplOptions.NoInlining)]
    Value Joined(EvalContext ctx, in Value l, Value r, ref Sides known)
    {
        bool compares = Compares, before = known.Slight, divisor = false;
        long held = known.Held;
        int loose = known.Loose, raw = known.Raw;
        var start = known.Start;
        if (op == '/')
        {
            divisor = ctx.Slight;
            ctx.Again(known.LeftSlight);
        }
        ctx.Depth--;
        ctx.FoldIn(op);
        // For a tolerance test such as ABS(x-y)<t both the measured
        // difference and zero can be strictly inside the same boundary.
        if (ctx.UnsettledSum is { } sum && l.IsNumber && r.IsNumber)
        {
            double x = l.Number, y = r.Number;
            if (compares)
            {
                int order = Value.Order15(x, y);
                if (Direct(left, sum) && order == Value.Order15(0, y) ||
                    Direct(right, sum) && order == Value.Order15(x, 0))
                    ctx.UnsettledSum = null;
            }
            else if (op is '+' or '-')
            {
                // Another term can absorb every bit of the residue.
                double term = op == '+' ? y : -y;
                if (Direct(left, sum) && x + term == term || Direct(right, sum) && x + term == x)
                    ctx.UnsettledSum = null;
            }
        }
        if (compares && ctx.Turn == EvalContext.Together && ctx.Comparing && ctx.Slight && !ctx.Blocked)
        {
            if (l.Kind == ValueKind.Range && r.IsNumber) ctx.CheckBoundary(l.AsRange.Area, r.Number);
            if (r.Kind == ValueKind.Range && l.IsNumber) ctx.CheckBoundary(r.AsRange.Area, l.Number);
        }
        if (compares && l.Kind == ValueKind.Range && NumericTest(ctx, l, r, out Value mask))
        {
            mask = ctx.Settled(mask, Way.Holds, op, before, ctx.Around);
            if (ctx.Turn == 0) ctx.Ordered(op, left, l, raw == start.Raw, right, r, raw == ctx.Raw, start);
            ctx.Holding.Keep(held, mask);
            return mask;
        }
        if (compares && ctx.Turn == EvalContext.Together && ctx.Slight) r = l.Kind < ValueKind.Range && r.Kind < ValueKind.Range ? ctx.AsFirst(l, r) : ctx.Map2(l, r, ctx.AsFirst);
        // Two numbers that differ in their last figures alone may be one in Excel, and their difference 0.
        bool together = ctx.Turn == EvalContext.Together && op is '+' or '-' && ctx.Loose != loose;
        if (op is '+' or '-' && ctx.Slight) ctx.NoteDifference();
        if (l.Kind == ValueKind.Number && r.Kind == ValueKind.Number)
        {
            double x = l.Number, y = r.Number;
            switch (op)
            {
                case '+': return Value.Result(together ? ctx.AsOne(x, x + y) : Last ? ctx.LastSum(x, x + y) : ctx.IntermediateSum(x, x + y, RoundPlace, this));
                case '-': return Value.Result(together ? ctx.AsOne(x, x - y) : Last ? ctx.LastSum(x, x - y) : ctx.IntermediateSum(x, x - y, RoundPlace, this));
                case '*': return ctx.ScaledValue(Value.Result(ctx.WorksheetProduct(x, y)), op);

                case '/': return ctx.ScaledValue(ctx.Bordered(Math.Abs(y) < Value.SmallestKept ?
                    Value.Err(ErrorCode.Div0) : Value.Quotient(x, y), '/', divisor && EvalContext.NextToNothing(y)), op);
            }
        }
        // p and m stand for the last + and - of a formula, P and M for the same further from 0 (Value.Further).
        char o = together ? op == '+' ? 'p' : 'm' : !Last || (ctx.PlainSums && ctx.SumsAs == 1) ? op : ctx.PlainSums ? (op == '+' ? 'P' : 'M') : op == '+' ? 'p' : 'm';
        if (l.Kind >= ValueKind.Range || r.Kind >= ValueKind.Range)
        {
            if (together) r = ctx.Map2(l, r, op == '-' ? ctx.AsFirst : ctx.AsOpposite);
            if (divisor && r.Kind == ValueKind.Range && !ctx.Blocked) r = Value.Arr(ctx.ToArray(r));
            Value each = ctx.Broadcast(o, l, r, RoundPlace);
            if (op is '*' or '/') ctx.ScaledValue(each, op);
            if (op == '/') ctx.Bordered(each, '/', divisor && ctx.Turn == 0 && EvalContext.NextToNothing(r));
            if (compares)
            {
                bool rightSame = ctx.Raw == raw;
                each = op is '=' or 'N' ? ctx.Equal(op, l, r, each, before) : ctx.Settled(each, Way.Holds, op, before, ctx.Around);
                if (ctx.Turn == 0) ctx.Ordered(op, left, l, raw == start.Raw, right, r, rightSame, start);
            }
            ctx.Holding.Keep(held, each);
            return each;
        }
        Value result = Apply(ctx, o, l, r, RoundPlace);
        // A power comes from the system's mathematics library, whose last digit differs between machines.
        if (op == '^' && ctx.Nudge != 0 && result.Kind == ValueKind.Number) result = Value.Result(ctx.Move(result.Number, ResultScale.Own));
        if (op == '^') result = ctx.Raised(l, r, result);
        else if (op == '/') ctx.Bordered(result, '/', divisor && EvalContext.NextToNothing(r));
        if (op is '*' or '/') ctx.ScaledValue(result, op);
        if (!compares) return result;
        bool same = ctx.Raw == raw;
        result = op is '=' or 'N' ? ctx.Equal(op, l, r, result, before) : ctx.Settled(result, Way.Holds, op, before, ctx.Around);
        if (ctx.Turn == 0) ctx.Ordered(op, left, l, raw == start.Raw, right, r, same, start);
        return result;
    }

    /// <summary>One operator on two single values. L, G and N stand for &lt;=, &gt;= and &lt;&gt;; p and m for a formula's last + and -.</summary>
    public static Value Apply(EvalContext ctx, char op, in Value l, in Value r, int roundPlace = int.MaxValue)
    {
        switch (op)
        {
            case '+': case '-': case '*': case '/': case '^': case 'p': case 'm': case 'P': case 'M':
                // The left side is read as a number before the right side counts: "abc"-NA() is #VALUE!, as in Excel.
                if (l.IsError) return l;
                if (!l.TryNumber(out double x)) return Value.NotANumber(l);
                if (r.IsError) return r;
                if (!r.TryNumber(out double y)) return Value.NotANumber(r);
                return op switch
                {
                    '+' => Value.Result(ctx.IntermediateSum(x, x + y, roundPlace)),
                    '-' => Value.Result(ctx.IntermediateSum(x, x - y, roundPlace)),
                    'p' => Value.Result(Value.NearZero(x, x + y)),
                    'm' => Value.Result(Value.NearZero(x, x - y)),
                    'P' => Value.Result(Value.Further(x, x + y)),
                    'M' => Value.Result(Value.Further(x, x - y)),
                    '*' => Value.Result(ctx.WorksheetProduct(x, y)),
                    '/' => Math.Abs(y) < Value.SmallestKept ? Value.Err(ErrorCode.Div0) : Value.Quotient(x, y),
                    _ => Power(x, y),
                };
            case '&':
                if (l.IsError) return l;
                if (r.IsError) return r;
                if (l.Kind == ValueKind.Text && l.Text.Length <= 2 && r.Kind == ValueKind.Number)
                    return Value.Str(Value.NumberText(r.Number, 20, l.Text));
                string first = l.ToString(), second = r.ToString();
                // No text is longer than Excel's 32,767 characters: the rest is cut off, as in Excel.
                return Value.Str(first.Length + second.Length > Value.MostText ? Value.Cut(string.Concat(first, second.AsSpan(0, Value.MostText - first.Length))) : string.Concat(first, second));
            default:
                if (l.IsError) return l;
                if (r.IsError) return r;
                if (op is '=' or 'N') return Value.Bool(Value.EqualOp(l, r) == (op == '='));
                if (op == '?') return EvalContext.OrderOf(l, r);
                int c = Value.CompareOp(l, r);
                return Value.Bool(op switch { '<' => c < 0, '>' => c > 0, 'L' => c <= 0, _ => c >= 0 });
        }
    }

    /// <summary>
    /// Excel's power: 0^0 is #NUM! and 0 to a negative power #DIV/0!. A negative number to a fraction is its real root
    /// where one over the power, to fifteen figures, is an odd whole number: (-8)^(1/3) is -2. Otherwise #NUM!.
    /// A negative power is one over the power without its sign: where that is too small to write with all its figures
    /// it counts as nothing, and one over it is #DIV/0!. A negative number has whole powers up to 4,294,967,294 only.
    /// </summary>
    public static Value Power(double x, double y)
    {
        if (x == 0)
        {
            if (y == 0) return Value.Err(ErrorCode.Num);
            if (y < 0) return Value.Err(ErrorCode.Div0);
        }
        if (TooLargeFor(x, y)) return Value.Err(ErrorCode.Num);
        if (y < 0 && VanishesUnder(x, y)) return Value.Err(ErrorCode.Div0);
        if (x >= 0 || y == Math.Truncate(y)) return x == 0 ? Value.Result(Math.Pow(x, y)) : Value.NotNothing(Math.Pow(x, y));
        double root = Value.To15(1 / y);
        return Math.Abs(1 / y) < 2147483646.5 && root == Math.Truncate(root) && root % 2 != 0
            ? Value.NotNothing(-Math.Exp(y * Math.Log(-x))) : Value.Err(ErrorCode.Num);
    }

    /// <summary>A power Excel does not take of a negative number, though it is a whole number.</summary>
    internal static bool TooLargeFor(double x, double y) => x < 0 && Math.Abs(y) >= 4294967295;

    /// <summary>The power without its sign is below the smallest number Excel writes, for a number that may have it.</summary>
    internal static bool VanishesUnder(double x, double y) => (x > 0 || y == Math.Truncate(y)) && Math.Abs(Math.Pow(x, -y)) < 2.2250738585072014E-308;
}

internal sealed class FuncNode(FunctionDef def, Node[] args) : Node
{
    public readonly FunctionDef Def = def;
    public readonly Node[] Args = args;
    /// <summary>
    /// The kept answer last used for each argument, so that a formula filled down a column finds it without a search
    /// (a search for each of 100,000 formulas of two such functions was a third of the time of the whole calculation).
    /// The answer is the cache's, and this only says where it is: it keeps nothing alive. A formula that kept its
    /// answers for itself kept them for as long as the workbook was open, long after another formula stood in its
    /// cell: 33 medians of 100,000 cells, one in the place of the other, held 49 MB (Codex's review of 19080dc2,
    /// finding 21).
    /// </summary>
    public WeakReference<RangeStats>?[]? LastStats;
    /// <summary>
    /// It stands at the top of its formula, with nothing round it but operators and functions of single values
    /// (Parser.MarkTop). IF and its kin ask for this in old array formulas of one cell (FunctionTable.Abreast).
    /// </summary>
    public bool AtTop;
    /// <summary>It is the whole formula of a cell: what it gives goes into the cells, and no function reads it first (Parser.ParseFormula).</summary>
    public bool Alone;
    /// <summary>IFERROR and IFNA as the whole formula of a name or as the calculation of a LAMBDA: what they hand on of cells.</summary>
    public Handing Hands;
    /// <summary>ISFORMULA as the whole formula of a name or as the calculation of a LAMBDA: functions that take ranges get one value of it in Excel.</summary>
    public bool Bare;
    /// <summary>The arguments that may turn out to be a list where the function takes one value; null until they are looked for (FunctionTable.ForEach).</summary>
    public int[]? Open;
    /// <summary>The same where the formula is no dynamic array formula.</summary>
    public int[]? OpenToRows;
    /// <summary>The same call for the rows in use, where it works on whole columns; null until that has been looked for (WholeColumns.Of).</summary>
    public WholeColumns? Whole;

    public override Value Eval(EvalContext ctx) => As(ctx, Use.Whole);

    /// <summary>
    /// The call's answer; and where the function makes a choice by what it is given, that choice, looked at for the numbers whose last
    /// figure may be another in Excel (Weighing.cs). It is told by the function's own arguments: neither what stood before the call in the
    /// formula counts, nor what its own answer is.
    /// </summary>
    public override Value As(EvalContext ctx, Use use)
    {
        if (ctx.Depth >= EvalContext.LookFrom && ctx.StackShort()) return ctx.Elsewhere(this, use);
        if (Def.Whole != null && WholeColumns.Of(this) is { } whole && whole.Answer(ctx, use, this, out Value answer)) return answer;
        bool own = ctx.OfItsOwn, slight = ctx.Slight;
        int raw = ctx.Raw;
        Extent around = ctx.Around;
        ctx.OfItsOwn = false;
        Value result;
        switch (Def.Way)
        {
            case Way.Follows:
                result = Called(ctx, use);
                break;
            case Way.Chooses:
                ctx.Slight = false;
                result = Called(ctx, use);
                ctx.Again(slight);
                break;
            case Way.Counts when !TellsErrors:
                result = Called(ctx, use);
                ctx.Slight = false;
                ctx.Again(slight);
                (ctx.Raw, ctx.Around) = (raw, around);
                break;
            default:
                (ctx.Slight, ctx.Around) = (false, default);
                result = ctx.Settled(Called(ctx, use), Def.Way == Way.Counts ? Way.Holds : Def.Way, Def.Likeness, slight, around);
                break;
        }
        ctx.Again(ctx.OfItsOwn);
        ctx.AgainOfItsOwn(own);
        return result;
    }

    /// <summary>COUNT and TYPE of a calculation: whether that comes to a number or to an error may be a matter of a last figure, as in =COUNT(1/A1).</summary>
    bool TellsErrors => Def.Name is "COUNT" or "TYPE" && !Array.TrueForAll(Args, arg => arg is CellRefNode or AreaRefNode or SpillRefNode or ConstNode or MissingNode);

    Value Called(EvalContext ctx, Use use)
    {
        if (!Def.Checked) ctx.TaintedByFunction = true;
        // What stands inside the brackets is read as this function reads it (see Zone). In an array formula that is
        // always as arrays; the place the function itself stands in differs from that only straight under an @.
        Zone zone = ctx.Zone, outer = ctx.OuterZone, ones = ctx.OnesZone;
        ctx.OuterZone = zone;
        if (ctx.Ordinary)
        {
            ctx.Zone = FunctionTable.Inside(Def.Reads, zone);
            ctx.OnesZone = FunctionTable.InsideOne(Def, zone);
        }
        else ctx.Zone = Zone.Arrays;
        long held = ctx.Holding.Bytes;
        bool list = ctx.ListForCells;
        ctx.ListForCells = false;
        ctx.Depth++;
        ctx.Use = use;
        ctx.Among = false;
        Value result = ctx.Nudge != 0 && Def.Inexact ? Moved(ctx, Def.Call) : Def.Hair && !Def.HairOfEach ? ctx.Shifted(this, Def.Call) : Def.Call(ctx, this);
        ctx.Depth--;
        // COUNTIF and its kin need cells. Of a list, which INDEX, IF or CHOOSE may hand them, Excel for Windows gives an error for
        // each value in an array formula: =SUM(IFERROR(COUNTIF(INDEX({1,2},1,0),1),-1)) is -2. Excel for Mac gave one error where
        // the list came of a name for IFERROR (30 December 2026), and has not been asked about others. What a formula makes of
        // such an error is for viewing only, even if a file has the same: the first value says nothing of how many there are.
        // Nor is the error certain that is made of a number standing for a cell (NumberForCell): of the cell =ROW(F(A1)) is its row, and
        // =ISREF(F(A1)), with F for LAMBDA(x,IFERROR(1/0,x)), is FALSE in Excel for Windows and TRUE in Excel for Mac.
        // An ordinary formula has such a list for OFFSET alone, from a name of LET or a parameter: =LET(v,{3,3},COUNTA(OFFSET(v,0,0))) is 2.
        if ((ctx.ListForCells && (!ctx.Ordinary || Def.Name == "OFFSET") || ctx.NumberForCell) && (result.Kind == ValueKind.Error || Def.Name == "ISREF")
            && FunctionTable.AsksAboutCells(Def)) ctx.TaintedByInput = true;
        ctx.ListForCells = list;
        // Excel has no infinity: a number too large to hold is #NUM! where it arises, alone or in an array, so that no
        // later step of the formula makes an ordinary number of it again (1 divided by it is 0).
        if (result.Kind == ValueKind.Number) { if (!double.IsFinite(result.Number)) result = Value.Err(ErrorCode.Num); }
        else if (result.Kind == ValueKind.Array) result.AsArray.KeepFinite();
        // Nor a text of more than 32,767 characters: #VALUE!, as in Excel (Value.MostText).
        else if (result.Kind == ValueKind.Text && result.Text!.Length > Value.MostText) result = Value.Err(ErrorCode.Value);
        ctx.Holding.Keep(held, result);
        ctx.Zone = zone;
        ctx.OuterZone = outer;
        ctx.OnesZone = ones;
        if (use == Use.One && Def.GivesOne) result = ctx.FirstOf(result);
        // A function as a value comes out of the functions that may hand one on (IF, CHOOSE) and of no other. The
        // parser keeps functions out of every other function's arguments (ValueOnlyNode); this is the second lock.
        if (result.Kind == ValueKind.Error && result.Object != null && !Def.PassesFunctions) result = ctx.Decline(EvalContext.FunctionAsValue);
        // Something inside was not calculated: whatever the rest of the formula makes of it, the formula is not calculated.
        if (result.Kind == ValueKind.Error && result.Number == (double)ErrorCode.Unsupported) { ctx.TaintedByFunction = true; ctx.NotCalculated = true; }
        return result;
    }

    /// <summary>The result moved by a hair, for the second look at a saved result that differs (Calculator.WithinRounding).</summary>
    internal Value Moved(EvalContext ctx, Fn call)
    {
        double scaleOutside = ctx.Scale;
        long termsOutside = ctx.Terms;
        ctx.Scale = 0;
        ctx.Terms = 0;
        Value result = call(ctx, this);
        if (result.Kind == ValueKind.Number) result = Value.Result(ctx.Move(result.Number, Def.Scale));
        ctx.Scale = scaleOutside;
        ctx.Terms = termsOutside;
        return result;
    }
}

/// <summary>
/// How a place in a formula reads a range that stands where one value is wanted.
///
/// A formula that Excel holds as an array formula, old or new, answers for every cell of such a range, and its result
/// is an array: every place in it is an Arrays place. A formula that a file holds as an ordinary formula is read the
/// older way. At its top a range gives the one cell in the formula's own row or column: a Value place. Straight inside
/// SUMPRODUCT, INDEX, MMULT and many more Excel works with whole ranges again: an Arrays place. How deep that goes
/// depends on the functions on the way (Reading). An operator changes nothing: each side of it is read as the operator's
/// own place. A function of single values passes an Arrays place on, and so does every argument of one value. A total,
/// and all else that goes through a list, makes a Shallow place of it: ranges and operators still work with whole
/// ranges, but the arguments of a function that stands there are read in Value places. So =SUMPRODUCT(SUM(A1:A9*2))
/// doubles nine cells, =SUMPRODUCT(SUM(LEN(A1:A9))) takes the length of one, and =SUMPRODUCT(LEN(A1:A9)) of nine. IF,
/// VLOOKUP and their kin read at the formula's row wherever they stand (Row). A Value place stays one until a function
/// with Arrays places comes. Inside the few functions of which Excel's answer is not known the place is Unknown, and a
/// formula that would need the answer is not calculated.
///
/// An array written into the formula, or made in it, is answered for each of its values in every kind of formula. Only
/// of what some functions hand on does a Value place take one value (FunctionDef.GivesOne).
///
/// A range that comes out of SWITCH, IFS, XLOOKUP, TAKE, DROP or REDUCE as the formula is worked out is used whole in a
/// Value place: =SUM(ABS(SWITCH(1,1,A1:A5))) adds five numbers. Only at the top of the formula, and in the arguments of
/// one value on the way down from it, is it read at the formula's row as a range written there is: a Top place. So
/// =ABS(SWITCH(1,1,A1:A5)) is #VALUE! below row 5. IF and its kin, LET and LAMBDA end it: what stands inside them is a
/// Value place. At a Top place N, T and the functions of the former Analysis ToolPak also refuse an array that comes
/// from what may hand a reference on (EvalContext.Refuse); in the arguments of INDEX, TAKE, XLOOKUP and their kin
/// (FunctionDef.FromTop) they take it, though a range is read at the row there too: a Row place.
/// </summary>
internal enum Zone : byte { Arrays, Shallow, Value, Row, Top, Unknown }

/// <summary>Where a formula is being worked out, and what it has met on the way.</summary>
internal sealed partial class EvalContext(Workbook book, Calculator calc)
{
    public readonly Workbook Book = book;
    public readonly Calculator Calc = calc;
    public RangeCache Cache = new(book);
    /// <summary>What the formula being worked out holds in its arrays.</summary>
    public readonly Holding Holding = new();
    public Sheet Sheet = null!;
    public int Row, Col;
    /// <summary>
    /// How Excel reads the part of the formula being worked out: as the formula itself is read, but a name's own
    /// formula as an old array formula (NameNode), and the calculation of a LAMBDA in a name as a dynamic one.
    /// </summary>
    public FormulaKind Kind;
    /// <summary>It is read as an ordinary formula is.</summary>
    public bool Ordinary => Kind == FormulaKind.Ordinary;
    /// <summary>It is read as a dynamic array formula is.</summary>
    public bool Dynamic => Kind == FormulaKind.Dynamic;
    /// <summary>
    /// What the place that the function being worked out stands in takes from it. A function that turns on it reads it
    /// before it works out any of its arguments: each function among them has its own.
    /// </summary>
    public Use Use;
    /// <summary>
    /// The function being worked out answers for one of several values (FunctionTable.ForEach), of which its answer is to
    /// be one value. It reads this as it reads Use.
    /// </summary>
    public bool Among;
    /// <summary>How the place being worked out reads a range where one value is wanted.</summary>
    public Zone Zone;
    /// <summary>The same for the place in which the function being worked out stands. Kept by FuncNode.Eval.</summary>
    public Zone OuterZone;
    /// <summary>The same for the arguments of which the function being worked out takes one value, in an ordinary formula. Kept by FuncNode.Eval.</summary>
    public Zone OnesZone;
    /// <summary>The function being worked out stands where an ordinary formula takes one value of a range.</summary>
    public bool OneWanted => OuterZone is Zone.Value or Zone.Row or Zone.Top;
    /// <summary>
    /// ROW() and ROW(A2) give a list of one number there: in an old array formula, and in an ordinary formula where a function works through arrays.
    /// </summary>
    public bool RowsAreLists => Kind == FormulaKind.Fixed || Ordinary && !OneWanted;
    /// <summary>What IFERROR or IFNA gave last came from cells: a range in the place of an error, or a list that begins with an empty cell (SingleNode).</summary>
    public bool OfCells;
    /// <summary>A name in an ordinary formula has handed on cells of IFERROR or IFNA (Handing.Cells).</summary>
    public bool CellsOfName;
    /// <summary>An argument of the function being worked out was to be cells, and is a list of several values (AreaOf). Kept by FuncNode.As.</summary>
    public bool ListForCells;
    /// <summary>IFERROR or IFNA, as the whole calculation of a LAMBDA, has given a place that takes cells what stands in a cell. Excel may give it the cell.</summary>
    public bool NumberForCell;
    /// <summary>
    /// What is being worked out is the calculation of a LAMBDA that is written in a name, and the formula is an ordinary one. A lookup, or a function that
    /// gives an array, takes the first value of a list alone there in Excel for Windows, and an answer for each in Excel for Mac: with F a name for
    /// =LAMBDA(x,VLOOKUP(x,A1:B5,2,FALSE)) =SUM(F({1,2})) is one value there and the sum of two here (FunctionTable.ForEach). Kept by Call.
    /// </summary>
    public bool OfName;
    /// <summary>The LAMBDA called last is a lookup that has answered for several columns or rows (CallNode).</summary>
    public bool OfColumns;
    /// <summary>What is taken of the cells that the LAMBDA being called hands on (CallNode.Takes).</summary>
    public Handing Takes = Handing.Values;
    /// <summary>What IF, CHOOSE, IFERROR or IFNA gave last is one of its arguments as it is, not an answer to each value of a list (CallNode.First).</summary>
    public bool AsItIs;
    /// <summary>
    /// A function at the top of an ordinary formula refused what it was given: the whole formula is #VALUE!, whatever
    /// stands round the function. =ISNUMBER(N(IF(1,{1,2}))) is #VALUE! and not FALSE.
    /// </summary>
    public bool Refused;
    /// <summary>The formula is an old array formula over several cells. (Set by Calculator.Work.)</summary>
    public bool OverCells;
    /// <summary>The rows that stand for whole columns in what is being worked out (RowsInUseNode), and whether something in it has rows of its own (WholeColumns).</summary>
    public int FirstRow, LastRow;
    public bool RowsDiffer;
    /// <summary>
    /// Some part of the formula was not calculated. Whatever the rest of the formula made of that part, the formula is
    /// not calculated (Calculator.Work): IFERROR does not turn "not calculated" into its second argument.
    /// </summary>
    public bool NotCalculated;
    /// <summary>The formula read a cell whose value is for viewing only.</summary>
    public bool TaintedByInput;
    // Temporary, only during comparison on opening. Follow actual reads, including a range,
    // a reference made at run time and the children of a spill. An unchosen branch is irrelevant.
    internal bool Refreshing, ChangesOnOpen;
    internal Dictionary<Column, byte[]>? Refreshed;

    internal void RememberRefresh(Sheet sheet, int row, int col, int rows, int cols)
    {
        Refreshed ??= [];
        for (int c = col; c < col + cols; c++)
        {
            var column = sheet.Columns[c]!;
            if (!Refreshed.TryGetValue(column, out var marks))
                Refreshed[column] = marks = new byte[column.Capacity];
            else if (marks.Length < row + rows)
            {
                Array.Resize(ref marks, column.Capacity);
                Refreshed[column] = marks;
            }
            marks.AsSpan(row, rows).Fill(1);
        }
    }

    void NoteRefresh(Column column, int first, int last)
    {
        if (!ChangesOnOpen && Refreshed != null && Refreshed.TryGetValue(column, out var marks) &&
            first < marks.Length && marks.AsSpan(first, Math.Min(last + 1, marks.Length) - first).Contains((byte)1))
            ChangesOnOpen = true;
    }

    /// <summary>The formula used a function that is not on the checked list.</summary>
    public bool TaintedByFunction;
    /// <summary>The formula met cells that have to be calculated first. Its result is thrown away and it is tried again after them.</summary>
    public bool Blocked;
    /// <summary>
    /// The formula has read a cell that it does not name: SUMIF and AVERAGEIF give their third range the shape of the
    /// first, and LOOKUP reads its results as far as what it searched (FormulaTable.ReadsBeyond).
    /// </summary>
    public bool ReadBeyond;
    public RangeArea Need;
    /// <summary>The formula read a cell that shows #CIRCULAR!. Whatever it makes of that, its own result is #CIRCULAR!.</summary>
    public bool ReadCircular;
    /// <summary>OFFSET or INDIRECT was given several values, and makes several ranges of them; and an IRR was given such ranges (Workbook.RatesOfSeveral).</summary>
    public bool SeveralReferences, RateOfSeveral;

    /// <summary>
    /// Not 0 only during the second look at a saved result that differs (Calculator.WithinRounding): the share by
    /// which the result of every sum, mean and statistical function inside the formula is moved, up or down by the
    /// pattern, to see how far the formula's answer follows.
    /// </summary>
    public double Nudge;
    public int NudgePattern, NudgeStep;
    /// <summary>
    /// Not 0 only during that second look: 1 where every sum is given as Excel adds it up, one number after another, in place of the
    /// exact total; Further where it is given that many times as far from the exact total as that.
    /// </summary>
    public int SumsAs;
    public const int Further = 8;
    /// <summary>
    /// Set only during that second look: sums are given as plain addition leaves them, without Excel's 0 for a total
    /// a rounding step from nothing. Not every program that saves workbooks follows Excel there.
    /// </summary>
    public bool PlainSums;
    /// <summary>Found while the sums are given as Excel adds them up: one of them is another answer than the exact total (Added.Lost).</summary>
    public bool Lost;

    /// <summary>The answer of a formula's last + or -, <paramref name="a"/> being the number added to.</summary>
    public double LastSum(double a, double r) => !PlainSums ? Value.NearZero(a, r) : SumsAs == 1 ? r : Value.Further(a, r);

    // A non-final sum can keep a residue where a final sum would give zero.
    // A sign test can distinguish them however small the residue. Keep the
    // arithmetic intact. Protect the source and readers unless ROUND removed
    // the residue or a direct comparison had the same outcome either way.
    public BinaryNode? UnsettledSum;
    public double IntermediateSum(double first, double sum, int roundPlace, BinaryNode? source = null)
    {
        if (sum != 0 && Value.NearZero(first, sum) == 0 && !Weighing &&
            (roundPlace == int.MaxValue || !FunctionTable.RoundsAway(sum, roundPlace)))
        {
            if (source == null || UnsettledSum != null) TaintedByInput = true;
            else UnsettledSum = source;
        }
        return sum;
    }
    /// <summary>What the function being worked out read, for that movement: the largest number, and how many.</summary>
    public double Scale;
    public long Terms;

    /// <summary>Called by whatever gathers a function's numbers.</summary>
    public void NoteRead(in Agg read)
    {
        NoteRead(read.Count, read.Min, read.Max);
    }

    public void NoteRead(long count, double min, double max)
    {
        if ((Nudge == 0 && Turn == 0) || count == 0) return;
        Terms += count;
        Scale = Math.Max(Scale, Math.Max(Math.Abs(min), Math.Abs(max)));
    }

    /// <summary>
    /// Called, once what was read is noted, by a function whose answer is made of other numbers than those: payments at what they are worth
    /// now, the two numbers that a percentile lies between. A rounding is a share of these.
    /// </summary>
    public void MadeOf(double a, double b)
    {
        if (Nudge != 0 || Turn != 0) Scale = Math.Max(Math.Abs(a), Math.Abs(b));
    }

    /// <summary>Whether this is the second look: a kept answer is that of the first.</summary>
    public bool Looking => Nudge != 0 || SumsAs != 0;
    /// <summary>A look in which the cells hold the file's own numbers (Calculator.PutTheirs): nothing that was worked out before it is true, and nothing in it is kept.</summary>
    public bool Theirs;

    /// <summary>
    /// A function's result, moved by a share of its size, or of the size its kind of result is uncertain by
    /// (ResultScale): a sum of numbers that cancel is uncertain by a share of the largest of them, and the variance of
    /// numbers that are all the same by the square of that.
    /// </summary>
    public double Move(double x, ResultScale kind)
    {
        // A rounding step for each number added. A plain total or mean is uncertain by no more than that, as a share
        // of the largest number added; every other inexact step by at least the step allowance.
        double share = kind == ResultScale.Total ? Nudge * Math.Max(64.0, Terms) / 4096.0 : Nudge * Math.Max(1.0, Terms / 4096.0);
        bool up = NudgePattern switch { 0 => true, 1 => false, 2 => (NudgeStep & 1) == 0, _ => (NudgeStep & 1) != 0 };
        NudgeStep++;
        if (kind == ResultScale.Root)
        {
            // The whole movement of the second look, there and back, is the allowance for such a rate.
            double within = Nudge / Book.StepAllowance * (Book.RootAllowance / 2) * Math.Max(1.0, Math.Abs(x));
            return up ? x + within : x - within;
        }
        double least = kind switch
        {
            ResultScale.Unit => 1,
            ResultScale.Total or ResultScale.Data or ResultScale.Spread => Scale,
            ResultScale.SpreadSquared => share * Scale * Scale,
            _ => 0,
        };
        double by = share * Math.Max(Math.Abs(x), least);
        if (up) return x + by;
        return kind is ResultScale.Spread or ResultScale.SpreadSquared && x >= 0 ? Math.Max(0, x - by) : x - by;
    }

    public void Begin(Sheet sheet, int row, int col, FormulaKind kind = FormulaKind.Dynamic)
    {
        Sheet = sheet; Row = row; Col = col;
        Kind = kind is FormulaKind.Ordinary or FormulaKind.Fixed ? kind : FormulaKind.Dynamic;
        Zone = OuterZone = Ordinary ? Zone.Top : Zone.Arrays;
        Refused = false;
        UnsettledSum = null;
        NotCalculated = false; TaintedByInput = false; TaintedByFunction = false; Blocked = false; ReadCircular = false;
        ReadBeyond = false; Lost = false; SeveralReferences = false; RateOfSeveral = false;
        OfCells = false; AsItIs = false; CellsOfName = false; ListForCells = false; NumberForCell = false; OfName = false; OfColumns = false; Takes = Handing.Values;
        Locals = null;
        CallDepth = 0;
        Depth = 0;
        calls = 0;
        deadline = 0;
        drawing = false; ChangesOnOpen = false;
        BeginWeighing();
        Holding.Begin();
    }

    /// <summary>The calculation's own number, from which each formula's random numbers come (Draw). Another at every calculation.</summary>
    internal ulong Seed;
    ulong drawn;
    bool drawing;

    /// <summary>
    /// A random number from 0 up to 1, without 1 itself. Every formula has a stream of its own, begun afresh each time
    /// it is worked out: however often it is worked out within one calculation, it draws the same numbers. A list of
    /// random length had another length each time it was looked at, never settled, and showed #CIRCULAR! (the check of
    /// 9b1c951c, finding 5). The numbers are those of SplitMix64 (Steele, Lea and Flood, 2014): 53 bits of each.
    /// </summary>
    public double Draw()
    {
        if (!drawing)
        {
            ChangesOnOpen = true;
            drawing = true;
            drawn = Mixed(Seed ^ Mixed(((ulong)(uint)Sheet.Id << 34 | (ulong)(uint)Row << 14 | (uint)Col) + 0x9E3779B97F4A7C15));
        }
        drawn += 0x9E3779B97F4A7C15;
        return (Mixed(drawn) >> 11) * (1.0 / (1UL << 53));
    }

    internal static ulong Mixed(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }

    /// <summary>
    /// Says that the formula is not calculated here, and why; the reason goes on the workbook's list. The value stands
    /// in for the part that was not calculated.
    /// </summary>
    public Value Decline(string why)
    {
        NotCalculated = true;
        TaintedByFunction = true;
        if (!Weighing) Book.NotCalculated.Add(why);
        return Value.Err(ErrorCode.Unsupported);
    }

    /// <summary>More than one value: a range of several cells, or an array of several elements.</summary>
    public static bool Several(in Value v) =>
        v.Kind == ValueKind.Array ? v.AsArray.Count > 1 : v.Kind == ValueKind.Range && !v.AsRange.Area.IsSingleCell;

    /// <summary>
    /// What stands where one value is wanted: either side of an operator, an argument of a function of single values.
    /// In an array formula that is whatever stands there, and the answer is given for each of its values. An ordinary
    /// formula reads one value of a range, the cell in the formula's own row or column; an array is answered for each
    /// of its values there as well.
    /// </summary>
    public Value OneOf(Node node)
    {
        if (Kind != FormulaKind.Ordinary || Zone is Zone.Arrays or Zone.Shallow) return node.Eval(this);
        if (Zone == Zone.Value) return node.As(this, Use.One);
        if (Zone != Zone.Unknown)
        {
            Value one = node.As(this, Use.One);
            return one.Kind == ValueKind.Range ? FirstOf(one) : one;
        }
        Value v = node.Eval(this);
        if (Blocked || v.Kind < ValueKind.Range) return v;
        return Several(v) ? Decline("several values where one is wanted, inside a function of which Excel's reading in an ordinary formula is not known") : FirstOf(v);
    }

    /// <summary>
    /// What a Value place takes of a value that was worked out whole: of an array the first, of a range the cell in
    /// the formula's own row or column.
    /// </summary>
    public Value FirstOf(in Value v)
    {
        if (Blocked || v.Kind < ValueKind.Range) return v;
        if (v.Kind == ValueKind.Range) return CellsFor(v.AsRange.Area, Use.One);
        var array = v.AsArray;
        // Excel for Mac takes the cell in the formula's own row there: =F(A1:A6) in an ordinary formula, with F for LAMBDA(x,IFERROR(1/0,x)) in a name.
        if (array.OfCells && array.Count > 1) return Decline(CellsOrValues);
        return array.Count == 0 ? Value.Empty : array.Get(0);
    }

    internal const string CellsOrValues = "cells that IFERROR or IFNA hands on in a name or in a LAMBDA, of which Excel for Windows takes the values and Excel for Mac the cells";

    /// <summary>The first value of an array, and the first cell of a range that a function handed on to an ordinary formula.</summary>
    public Value First(in Value v)
    {
        if (Blocked || v.Kind != ValueKind.Range || !Ordinary) return FirstOf(v);
        var area = v.AsRange.Area;
        return ReadCell(area.Sheet, area.Row0, area.Col0);
    }

    /// <summary>What a function gives back when it refuses its arguments at the top of the formula (Refused).</summary>
    public Value Refuse()
    {
        Refused = true;
        return Value.Err(ErrorCode.Value);
    }

    /// <summary>
    /// What cells give the place that a reference to them stands in. Where one value is taken of several cells only
    /// the one cell is read, and only that cell is waited for (the parser has said so: Parser.OneCell).
    /// </summary>
    public Value CellsFor(RangeArea area, Use use)
    {
        if (area.IsSingleCell) return use == Use.Reference ? Value.Range(new RangeRef(area)) : ReadCell(area.Sheet, area.Row0, area.Col0);
        if (use == Use.One) return Intersect(area);
        return Enter(ref area, shaped: true) ? Value.Range(new RangeRef(area)) : Value.Empty;
    }

    /// <summary>
    /// The cells that an argument refers to: it is written as a reference, or a function hands one on, to one cell too
    /// (INDEX, IF, OFFSET). Where it is no reference its value is in <paramref name="v"/>. Whoever reads the cells makes
    /// them ready (Enter), and looks first whether anything waits (Blocked).
    /// </summary>
    public bool AreaOf(Node arg, out RangeArea area, out Value v)
    {
        v = default;
        if (arg.TryArea(this, out area)) return true;
        v = arg.As(this, Use.Reference);
        if (Blocked || v.Kind != ValueKind.Range)
        {
            ListForCells |= Several(v);
            return false;
        }
        area = v.AsRange.Area;
        return true;
    }

    public void Block(in RangeArea area)
    {
        if (Blocked) return;
        Blocked = true;
        Need = area;
    }

    /// <summary>What a formula takes on from a cell whose result it uses without reading its value: the size of the range an array formula fills.</summary>
    public void NoteCell(Column column, int row)
    {
        if (column.Flags != null && (column.Flags[row] & Column.TaintMask) != 0)
        {
            TaintedByInput = true;
            NoteRefresh(column, row, row);
        }
        if (column.Kinds[row] != (byte)ValueKind.Error) return;
        if (column.CircularCount != 0 && column.IsCircular(row)) ReadCircular = true;
        else if (column.NotCalculatedCount != 0 && column.IsNotCalculated(row)) NotCalculated = true;
    }

    /// <summary>
    /// An empty cell that an array formula wants and cannot fill, or could fill and has no result for, is no blank
    /// to rely on (Calculator.InRoom): the formula that reads it takes the array formula's doubt on.
    /// </summary>
    Value EmptyAt(Sheet sheet, int row, int col)
    {
        Take(Book.Calc.DoubtAt(sheet, row, col, this));
        return Value.Empty;
    }

    void Take(Doubt doubt)
    {
        if (doubt == Doubt.None) return;
        TaintedByInput = true;
        if ((doubt & Doubt.NotCalculated) != 0) NotCalculated = true;
        if ((doubt & Doubt.Circular) != 0) ReadCircular = true;
    }

    public Value ReadCell(Sheet sheet, int row, int col)
    {
        Value v = CellAt(sheet, row, col);
        if (folding) FoldIn(v);
        return v;
    }

    Value CellAt(Sheet sheet, int row, int col)
    {
        var column = sheet.ColOrNull(col);
        if (column == null || row >= column.Capacity) return Book.Calc.Rooms == 0 ? Value.Empty : EmptyAt(sheet, row, col);
        var flags = column.Flags;
        if (flags != null)
        {
            byte f = flags[row];
            if (f != 0)
            {
                if ((f & (byte)CellFlags.Dirty) != 0) { Block(new RangeArea(sheet, row, col, row, col)); return Value.Empty; }
                if ((f & Column.TaintMask) != 0)
                {
                    TaintedByInput = true;
                    NoteRefresh(column, row, row);
                }
                if ((f & (byte)CellFlags.Slight) != 0) Slight = true;
            }
        }
        if (Turn != 0 && (column.SlightCount != 0 || column.View != null) && !Calc.Show(this, sheet, col, column, row, row)) return Value.Empty;
        byte kind = column.Kinds[row];
        if (column.HasLeast && column.IsLeast(row)) TaintedByInput = true;
        if (kind == (byte)ValueKind.Number)
            return Nudge != 0 && Calc.Rounded != null ? Value.Num(Calc.TowardsFile(this, sheet, row, col, column.Numbers[row])) : Value.Num(column.Numbers[row]);
        if (kind == 0) return Book.Calc.Rooms == 0 ? Value.Empty : EmptyAt(sheet, row, col);
        if (kind == (byte)ValueKind.Error)
        {
            if (column.CircularCount != 0 && column.IsCircular(row)) ReadCircular = true;
            else if (column.NotCalculatedCount != 0 && column.IsNotCalculated(row)) NotCalculated = true;
        }
        return column.Read(row);
    }

    /// <summary>
    /// Makes a range ready to be read: with nothing in it waiting for calculation, and cut down to the part of the
    /// sheet that has been used. A range that may be read as an array keeps its shape as written instead. False when
    /// something waits; the formula is then tried again later.
    /// </summary>
    public bool Enter(ref RangeArea area, bool shaped = false)
    {
        if (Book.StopAsked) throw new CalculationStopped();
        if (Book.Calc.Rooms != 0) Take(Book.Calc.DoubtIn(area, this));
        if (!shaped) area = area.Used();
        var columns = area.Sheet.Columns;
        int last = Math.Min(area.Col1, columns.Length - 1);
        bool ready = true;
        for (int c = area.Col0; c <= last; c++)
        {
            var column = columns[c];
            if (column == null) continue;
            if (column.DirtyCount != 0 && column.AnyDirty(area.Row0, area.Row1)) { Block(area); return false; }
            // In a look every column of the range is gone through, so that all the cells it waits for are asked for at once.
            if (Turn != 0 && (column.SlightCount != 0 || column.View != null)) ready &= Calc.Show(this, area.Sheet, c, column, area.Row0, area.Row1);
            if (Refreshed != null) NoteRefresh(column, area.Row0, area.Row1);
            if (column.SlightCount != 0 && column.AnySlight(area.Row0, area.Row1)) Slight = true;
            if (column.CircularCount != 0 && column.AnyCircular(area.Row0, area.Row1)) ReadCircular = true;
            if (column.NotCalculatedCount != 0 && column.AnyNotCalculated(area.Row0, area.Row1)) NotCalculated = true;
        }
        if (folding && ready) FoldIn(area);
        return ready;
    }

    /// <summary>Whether any cell in these rows is for viewing only. Whoever reads a range asks this once for what it read.</summary>
    public static bool AnyTaint(Column column, int row0, int row1)
    {
        if (!column.AnyDoubt) return false;
        row1 = Math.Min(row1, column.Capacity - 1);
        for (int r = row0; r <= row1; r++)
            if (column.InDoubt(r)) return true;
        return false;
    }

    /// <summary>The one cell of a range that shares the formula's row or column, as Excel reads a range where one value is wanted.</summary>
    public Value Intersect(in RangeArea area)
    {
        if (area.Col0 == area.Col1 && Row >= area.Row0 && Row <= area.Row1) return ReadCell(area.Sheet, Row, area.Col0);
        if (area.Row0 == area.Row1 && Col >= area.Col0 && Col <= area.Col1) return ReadCell(area.Sheet, area.Row0, Col);
        return Value.Err(ErrorCode.Value);
    }

    /// <summary>The same cell as a reference; a range of one cell is that cell wherever it lies. False where there is none.</summary>
    public bool Crossing(in RangeArea area, out RangeArea cell)
    {
        cell = area;
        if (area.IsSingleCell) return true;
        if (area.Col0 == area.Col1 && Row >= area.Row0 && Row <= area.Row1) cell = new RangeArea(area.Sheet, Row, area.Col0, Row, area.Col0);
        else if (area.Row0 == area.Row1 && Col >= area.Col0 && Col <= area.Col1) cell = new RangeArea(area.Sheet, area.Row0, Col, area.Row0, Col);
        else return false;
        return true;
    }

    /// <summary>A kept answer for a large range, or a fresh one for a small range.</summary>
    public RangeStats Stats(FuncNode call, int arg, in RangeArea area)
    {
        var s = Known(call, arg, area);
        if (s.A.Tainted) TaintedByInput = true;
        return s;
    }

    /// <summary>The same, not yet gone through, for a caller that has asked for itself whether any cell is for viewing only.</summary>
    public RangeStats Known(FuncNode call, int arg, in RangeArea area)
    {
        RangeStats? s;
        if (Theirs || area.Rows * (long)area.Cols < RangeCache.KeepFrom) s = Cache.Fresh(area);
        else if (Turn != 0) s = Cache.Get(area);
        else
        {
            var slots = call.LastStats ??= new WeakReference<RangeStats>?[call.Args.Length];
            var last = slots[arg];
            if (last == null || !last.TryGetTarget(out s) || !s.Area.Equals(area) || !Cache.StillTrue(s))
            {
                s = Cache.Get(area);
                if (last == null) slots[arg] = new WeakReference<RangeStats>(s); else last.SetTarget(s);
            }
        }
        return s;
    }

    // ---- arrays ----

    public ArrayValue ToArray(in Value v)
    {
        if (v.Kind == ValueKind.Array) return v.AsArray;
        if (v.Kind == ValueKind.Range) return RangeToArray(v.AsRange.Area);
        return ArrayValue.Single(v);
    }

    /// <summary>The argument as an array, whatever it is: a range is copied, a single value is an array of one.</summary>
    public ArrayValue? ArrayArg(Node arg)
    {
        if (AreaOf(arg, out var area, out Value v)) return Blocked || !Enter(ref area, shaped: true) ? null : RangeToArray(area);
        return Blocked ? null : ToArray(v);
    }

    /// <summary>
    /// As ArrayArg, for the functions that hand a whole array on (SORT, UNIQUE): an error that is the whole
    /// argument, not an element of an array, is the function's answer, so that ROWS of it is the error and not 1.
    /// Where null comes back, the answer is in whole: the error, or nothing while the formula waits.
    /// </summary>
    public ArrayValue? ArrayArg(Node arg, out Value whole)
    {
        whole = Value.Empty;
        if (AreaOf(arg, out var area, out Value v)) return Blocked || !Enter(ref area, shaped: true) ? null : RangeToArray(area);
        if (Blocked) return null;
        if (v.IsError) { whole = v; return null; }
        return ToArray(v);
    }

    /// <summary>A copy of a range that has been made ready with <see cref="Enter"/>.</summary>
    public ArrayValue RangeToArray(in RangeArea area)
    {
        if (area.TooLargeForArray)
        {
            // More than sixteen whole columns as an array: not calculated here (RangeArea.MostAsArray).
            TaintedByFunction = true;
            NotCalculated = true;
            return ArrayValue.Single(Value.Err(ErrorCode.Unsupported));
        }
        int rows = area.Rows, cols = area.Cols;
        var result = new ArrayValue(rows, cols);
        bool allNumbers = true;
        for (int j = 0; j < cols; j++)
        {
            var column = area.Sheet.ColOrNull(area.Col0 + j);
            int have = column == null ? 0 : Math.Min(rows, column.Capacity - area.Row0);
            if (have < rows) allNumbers = false;
            if (have <= 0) continue;
            if (!TaintedByInput && AnyTaint(column!, area.Row0, area.Row0 + have - 1)) TaintedByInput = true;
            var kinds = column!.Kinds;
            var numbers = column.Numbers;
            if (cols == 1)
            {
                Array.Copy(numbers, area.Row0, result.Numbers, 0, have);
                Array.Copy(kinds, area.Row0, result.Kinds, 0, have);
            }
            else
                for (int i = 0, at = j; i < have; i++, at += cols) { result.Numbers[at] = numbers[area.Row0 + i]; result.Kinds[at] = kinds[area.Row0 + i]; }
            for (int i = 0, at = j; i < have; i++, at += cols)
            {
                byte kind = kinds[area.Row0 + i];
                if (kind == (byte)ValueKind.Number) continue;
                allNumbers = false;
                if (kind == (byte)ValueKind.Text) result.WithTexts()[at] = column.Texts![area.Row0 + i];
            }
        }
        result.AllNumbers = allNumbers;
        return result;
    }

    /// <summary>A function of one value applied to each element.</summary>
    public Value Map(in Value v, Func<Value, Value> f)
    {
        if (Blocked) return Value.Empty;
        var a = ToArray(v);
        var result = new ArrayValue(a.Rows, a.Cols);
        for (int i = 0; i < a.Count; i++)
        {
            Tick();
            Value item = f(a.Get(i));
            // One element that is not calculated: the formula is not, whatever COUNT or IFERROR make of the array.
            if (item.Error == ErrorCode.Unsupported) { TaintedByFunction = true; NotCalculated = true; }
            result.Set(i, item);
        }
        result.DetectNumbers();
        return Value.Arr(result);
    }

    // Apply the same arithmetic replay to scalars, aligned numeric arrays
    // and the mixed/broadcast path. A possible last-bit change is not by
    // itself grounds to withhold every other measurement in a spill.
    public double WorksheetProduct(double x, double y)
    {
        double product = x * y;
        if (product == 0 && x != 0 && y != 0) Value.Unsure++;
        return ProductView(x, y, product);
    }

    // SUMPRODUCT accounts for underflow in its own accurate accumulator.
    public double ProductView(double x, double y, double product)
    {
        double other = Value.OtherProduct(x, y, product);
        if (other == product) return product;

        ProductDiffers = Slight = true;
        return Turn == Totals ? other : product;
    }

    /// <summary>A function of two values applied element by element; a single value, row or column is repeated to fit.</summary>
    public Value Map2(in Value l, in Value r, Func<Value, Value, Value> f)
    {
        if (Blocked) return Value.Empty;
        ArrayValue? a = l.Kind >= ValueKind.Range ? ToArray(l) : null, b = r.Kind >= ValueKind.Range ? ToArray(r) : null;
        int rows = Math.Max(a?.Rows ?? 1, b?.Rows ?? 1), cols = Math.Max(a?.Cols ?? 1, b?.Cols ?? 1);
        var result = new ArrayValue(rows, cols);
        for (int i = 0, k = 0; i < rows; i++)
            for (int j = 0; j < cols; j++, k++)
            {
                Tick();
                Value item = f(Element(a, l, i, j), Element(b, r, i, j));
                if (item.Error == ErrorCode.Unsupported) { TaintedByFunction = true; NotCalculated = true; }
                result.Set(k, item);
            }
        result.DetectNumbers();
        return Value.Arr(result);
    }

    static Value Element(ArrayValue? a, in Value single, int i, int j)
    {
        if (a == null) return single;
        int r = a.Rows == 1 ? 0 : i, c = a.Cols == 1 ? 0 : j;
        return r >= a.Rows || c >= a.Cols ? Value.Err(ErrorCode.NA) : a.Get(r * a.Cols + c);
    }

    static bool Reaches(ArrayValue? a, int i, int j) => a == null || ((a.Rows == 1 || i < a.Rows) && (a.Cols == 1 || j < a.Cols));

    /// <summary>
    /// An operator between arrays, ranges and single values. A place that one of the two does not reach is #N/A, an
    /// error on the other side or not.
    /// </summary>
    public Value Broadcast(char op, in Value l, in Value r, int roundPlace = int.MaxValue)
    {
        if (Blocked) return Value.Empty;
        ArrayValue? a = l.Kind >= ValueKind.Range ? ToArray(l) : null, b = r.Kind >= ValueKind.Range ? ToArray(r) : null;
        int rows = Math.Max(a?.Rows ?? 1, b?.Rows ?? 1), cols = Math.Max(a?.Cols ?? 1, b?.Cols ?? 1);
        if (op is '+' or '-' or 'p' or 'm' && Slight) NoteDifference();
        var result = new ArrayValue(rows, cols);
        bool sameShape = (a == null || (a.Rows == rows && a.Cols == cols)) && (b == null || (b.Rows == rows && b.Cols == cols));
        Tick();
        bool numbers = (a?.AllNumbers ?? l.IsNumber) && (b?.AllNumbers ?? r.IsNumber);
        if (sameShape && numbers && op != '&' && op != '^')
        {
            // The usual case: a column of numbers against a column of numbers or one number.
            double[]? x = a?.Numbers, y = b?.Numbers;
            double xs = l.Number, ys = r.Number;
            var to = result.Numbers;
            var kinds = result.Kinds;
            bool comparison = op is '=' or 'N' or '<' or '>' or 'L' or 'G';
            bool clean = true;
            for (int k = 0; k < to.Length; k++)
            {
                double p = x != null ? x[k] : xs, q = y != null ? y[k] : ys, v;
                switch (op)
                {
                    case '+': v = IntermediateSum(p, p + q, roundPlace); break;
                    case '-': v = IntermediateSum(p, p - q, roundPlace); break;
                    case 'p': v = Value.NearZero(p, p + q); break;
                    case 'm': v = Value.NearZero(p, p - q); break;
                    case 'P': v = Value.Further(p, p + q); break;
                    case 'M': v = Value.Further(p, p - q); break;
                    case '*': v = WorksheetProduct(p, q); break;
                    case '/':
                        if (Math.Abs(q) < Value.SmallestKept) { kinds[k] = (byte)ValueKind.Error; to[k] = (double)ErrorCode.Div0; clean = false; continue; }
                        v = p / q; if (v == 0 && p != 0) Value.Unsure++; break;
                    case '=': v = Value.Order15(p, q) == 0 ? 1 : 0; break;
                    case 'N': v = Value.Order15(p, q) != 0 ? 1 : 0; break;
                    case '<': v = Value.Order15(p, q) < 0 ? 1 : 0; break;
                    case '>': v = Value.Order15(p, q) > 0 ? 1 : 0; break;
                    case 'L': v = Value.Order15(p, q) <= 0 ? 1 : 0; break;
                    case '?': v = Value.Order15(p, q); break;
                    default: v = Value.Order15(p, q) >= 0 ? 1 : 0; break;
                }
                if (!double.IsFinite(v)) { kinds[k] = (byte)ValueKind.Error; to[k] = (double)ErrorCode.Num; clean = false; continue; }
                if (Math.Abs(v) < Value.SmallestKept) v = Value.Vanished(v);
                to[k] = v;
                kinds[k] = comparison ? (byte)ValueKind.Boolean : (byte)ValueKind.Number;
            }
            result.AllNumbers = clean && !comparison;
            return Value.Arr(result);
        }
        for (int i = 0, k = 0; i < rows; i++)
        {
            Tick();
            for (int j = 0; j < cols; j++, k++)
            {
                Value x = Element(a, l, i, j), y = Element(b, r, i, j), item = Reaches(a, i, j) && Reaches(b, i, j) ? BinaryNode.Apply(this, op, x, y, roundPlace) : Value.Err(ErrorCode.NA);
                if (op == '^') item = Raised(x, y, item);
                if (item.Kind == ValueKind.Text) Holding.Take(Holding.Of(item.Text!));
                result.Set(k, item);
            }
        }
        result.DetectNumbers();
        return Value.Arr(result);
    }
}
