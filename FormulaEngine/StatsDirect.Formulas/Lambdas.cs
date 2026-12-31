#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace StatsDirect.Formulas;

// LET and LAMBDA: names that belong to one formula, and functions as values.
//
// Three rules of this engine's own:
//
// - A function is a value only where a function can be used: called, given a name by LET, passed to a call, chosen
//   by IF, IFS, CHOOSE or SWITCH, or handed to MAP and its kin. Anywhere else (under an operator, inside any other
//   function) the formula is not calculated: what Excel shows there has not been seen here.
// - What a name of LET or a parameter is given stays a reference where it is one, to one cell too (EvalContext.Given).
// - Calls inside calls stop at EvalContext.MostCalls with "not calculated", not with #NUM!: Excel's own limit
//   depends on the calculation. Where the stack of the thread that called
//   the engine runs short before that, the calls go on on a thread with a larger one (EvalContext.Elsewhere).

/// <summary>The names one LET gives, or the parameters of one LAMBDA.</summary>
internal sealed class Scope(bool let)
{
    /// <summary>As written, without the marks a file puts before them (_xlpm., _xlop.).</summary>
    public readonly List<string> Names = [];
    /// <summary>Of a LET: what each name stands for, as written. Null for the parameters of a LAMBDA.</summary>
    public readonly List<Node>? Values = let ? [] : null;
    /// <summary>
    /// Of a LET: whether what each name stands for may be a function, found as it is read. (Where names use one another, looking
    /// through them each time comes to the same ones again and again: LET(a,1,b,IF(t,a,a),c,IF(t,b,b),...) with thirty names
    /// took minutes to read, and twice as long with each further name.)
    /// </summary>
    public readonly List<bool> Yields = [];
    /// <summary>Of a LAMBDA: how many parameters a call has to give. Those after them may be left off ([y]; in a file _xlop.y).</summary>
    public int Required;
    /// <summary>The names came with the mark a file puts before them (_xlpm.x): the formula was read from a file, not typed.</summary>
    public bool Marked;

    public bool IsLet => Values != null;

    public int Find(ReadOnlySpan<char> name)
    {
        for (int i = Names.Count - 1; i >= 0; i--)
            if (name.Equals(Names[i], StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}

/// <summary>
/// The values of one LET's names, or of one call's parameters, while a formula is worked out. A reference stays a
/// reference here, to one cell too (a Range value of one cell), so that ROW(x) and COUNTIF(x, ...) see where it is.
/// LocalNode and GivenNode read such a cell before they pass it on, unless the place takes a reference (Use.Reference).
/// </summary>
internal sealed class Locals
{
    public readonly Scope Scope;
    /// <summary>The names in sight around these: of a call, those the LAMBDA could see where it was written.</summary>
    public readonly Locals? Around;
    public readonly Value[] Values;
    /// <summary>Of a LET: which names have been worked out. A name is worked out when it is first read, and once.</summary>
    public readonly bool[]? Ready;
    /// <summary>How the formula was being read where the LET stands (EvalContext.Kind). Its values are read the same way.</summary>
    public readonly FormulaKind Kind;
    /// <summary>What was met as the values were worked out (EvalContext.Slight, Around): whoever reads one has met it too.</summary>
    public bool Slight;
    public double Size;

    public Locals(Scope scope, Locals? around, FormulaKind kind)
    {
        Scope = scope; Around = around; Kind = kind;
        Values = new Value[scope.Names.Count];
        if (scope.IsLet) Ready = new bool[Values.Length];
    }
}

/// <summary>
/// A function as a value: what LAMBDA gives, with the names it could see where it was written, or a worksheet function
/// by its name (SUM in BYROW(A1:C3,SUM)). It travels as an error value that carries it (Value.Fun), so that every
/// part of the engine that knows nothing of functions reads #VALUE!, and never a number.
/// </summary>
internal sealed class FunctionValue
{
    public readonly LambdaNode? Lambda;
    public readonly Locals? Around;
    public readonly FunctionDef? Def;
    /// <summary>How the calculation of the LAMBDA is read: as the formula it is written in, and in a name of the workbook always as a dynamic one.</summary>
    public readonly FormulaKind Kind;

    public FunctionValue(LambdaNode lambda, Locals? around, FormulaKind kind) { Lambda = lambda; Around = around; Kind = kind; }
    public FunctionValue(FunctionDef def) { Def = def; }

    /// <summary>Whether a call may give this many arguments.</summary>
    public bool Takes(int count) =>
        Lambda != null ? count >= Lambda.Scope.Required && count <= Lambda.Scope.Names.Count : count >= Def!.MinArgs && count <= Def.MaxArgs;
}

/// <summary>
/// LET(name, value, ..., calculation). A name is seen by the values after it and by the calculation. In an ordinary
/// formula the values and the calculation are read as the top of the formula is, inside SUMPRODUCT too; where one
/// value is wanted of the whole, it is the first of an array, and the cell of a range in the formula's row or column.
///
/// What IF or CHOOSE makes of cells for a list of tests is not calculated there. Excel for Mac takes its first value. Excel for
/// Windows, which has no @ to say what such a formula means, reads it in its older way: in row 2
/// =LET(x,1,IF({TRUE,FALSE},A1:A6,B1:B6)) is #VALUE!, and so is that plus 1, though SUM of either adds twelve numbers and with
/// single cells in the place of the ranges all is well (Tests/excel-let-lists.txt). Typed, such a formula is an array formula,
/// in which the two agree.
/// </summary>
internal sealed class LetNode(Scope scope, Node calculation) : Node
{
    public Node Calculation => calculation;
    readonly bool ofCells = ListOfCells(calculation);

    /// <summary>Whether a calculation, or what a name of LET in its place stands for, is an IF or CHOOSE that may answer a list of tests with cells.</summary>
    static bool ListOfCells(Node node) => node switch
    {
        FuncNode { Def.Name: "IF" or "CHOOSE" } call => !Shape.OneValue(call.Args[0]) && Array.Exists(call.Args[1..], MayBeCells),
        LetNode let => let.ofCells,
        ValueOnlyNode only => ListOfCells(only.Inner),
        LocalNode { Scope.Values: { } values } local when local.Index < values.Count => ListOfCells(values[local.Index]),
        _ => false,
    };

    static bool MayBeCells(Node node) => node is AreaRefNode || node is ValueOnlyNode only && MayBeCells(only.Inner) || FunctionTable.MayRefer(node);

    public override Value Eval(EvalContext ctx) => As(ctx, Use.Whole);

    public override Value As(EvalContext ctx, Use use)
    {
        var around = ctx.Locals;
        Zone zone = ctx.Zone, outer = ctx.OuterZone;
        long names = ctx.Holding.Names;
        ctx.Locals = new Locals(scope, around, ctx.Kind);
        if (ctx.Ordinary) ctx.Zone = ctx.OuterZone = Zone.Value;
        Value v = calculation.As(ctx, use == Use.Reference ? use : Use.Whole);
        ctx.Zone = zone;
        ctx.OuterZone = outer;
        ctx.Locals = around;
        ctx.Holding.EndLet(names, v);
        if (ofCells && ctx.Ordinary && v.Kind == ValueKind.Array) return ctx.Decline("LET with a list that IF or CHOOSE makes of cells, in an ordinary formula");
        return use == Use.One ? ctx.FirstOf(v) : v;
    }
}

/// <summary>A name that LET gave, or a parameter of a LAMBDA, where it is used.</summary>
internal sealed class LocalNode(Scope scope, int index) : Node
{
    public Scope Scope => scope;
    public int Index => index;

    /// <summary>What the name holds: a reference as a reference, to one cell too.</summary>
    public Value Held(EvalContext ctx)
    {
        for (var at = ctx.Locals; at != null; at = at.Around)
            if (ReferenceEquals(at.Scope, scope))
            {
                Value v = at.Ready == null || at.Ready[index] ? at.Values[index] : ctx.Force(at, index);
                if (v.Kind != ValueKind.Range) ctx.Reads(at.Slight, at.Size, v);
                return v;
            }
        return ctx.Decline("a name of LET or LAMBDA read outside the formula that gave it");
    }

    public override Value Eval(EvalContext ctx) => As(ctx, Use.Whole);

    public override Value As(EvalContext ctx, Use use)
    {
        Value v = Held(ctx);
        if (v.Kind == ValueKind.Range) return ctx.Blocked ? Value.Empty : ctx.CellsFor(v.AsRange.Area, use);
        if (v.Kind == ValueKind.Array && use == Use.One) return ctx.FirstOf(v);
        // An argument left out reads as a blank, and stays one left out where it is handed on (FunctionTable.For).
        return v;
    }

    public override bool TryArea(EvalContext ctx, out RangeArea area)
    {
        Value v = Held(ctx);
        if (v.Kind == ValueKind.Range) { area = v.AsRange.Area; return true; }
        area = default;
        return false;
    }

    /// <summary>ISOMITTED: the call left this parameter out, or LET was given nothing for this name (LET(x,,ISOMITTED(x)) is TRUE in Excel).</summary>
    public bool LeftOut(EvalContext ctx) => Held(ctx).IsLeftOut;
}

/// <summary>
/// LAMBDA(parameter, ..., calculation): a function, with the names in sight where it stands. Written in a name of the
/// workbook (<paramref name="ofName"/>) its calculation is read as a dynamic array formula is, whatever formula uses the name.
/// </summary>
internal sealed class LambdaNode(Scope scope, Node body, bool ofName, bool chooses) : Node
{
    public Scope Scope => scope;
    public Node Body => body;
    /// <summary>The whole calculation is IF, CHOOSE, IFERROR or IFNA, with no brackets round it (CallNode.First).</summary>
    public bool Chooses => chooses;
    /// <summary>An IRR in it takes several ranges where a parameter is several values (Shape.TakesRatesOf).</summary>
    public bool RatesOfGiven;
    // Its calculation is read as that of a dynamic array formula, in an old array formula too:
    // =SUM(LAMBDA(k,INDEX(A1:A9,k))({1,2})) takes two values there, and =SUM(INDEX(A1:A9,{1,2})) one. In an ordinary
    // formula it stays ordinary, unless it stands in a name.
    public override Value Eval(EvalContext ctx) => Value.Fun(new FunctionValue(this, ctx.Locals, ofName || !ctx.Ordinary ? FormulaKind.Dynamic : ctx.Kind));
}

/// <summary>A worksheet function's name without brackets: the function itself, as a value (in a file, _xleta.SUM).</summary>
internal sealed class FunctionNameNode(FunctionDef def) : Node
{
    readonly Value value = Value.Fun(new FunctionValue(def));
    public override Value Eval(EvalContext ctx) => value;
}

/// <summary>
/// A value called as a function: f(1), LAMBDA(x,x*2)(3), Fact(5) where Fact is a name of the workbook. In an ordinary
/// formula what the call is given is read as the top of the formula is: of A1:A5*2 the one product in the formula's
/// row. A range, or an array, that stands there alone is handed on whole.
/// </summary>
internal sealed class CallNode(Node callee, Node[] args) : Node
{
    public const string NotAFunction = "a call of something that is not a function";
    public const string ListOfColumns = "a LAMBDA whose calculation is a VLOOKUP or a HLOOKUP of several columns or rows";
    public Node Callee => callee;
    public Node[] Args => args;
    /// <summary>
    /// What a function takes of cells that IFERROR or IFNA hands on as the whole calculation of the LAMBDA. As its last argument
    /// Excel for Windows gives it the cells themselves: with A5 empty =COUNTA(1,LAMBDA(x,IFERROR(1/0,x))(A5)) is 1, and with the
    /// arguments the other way round 2. Everywhere else it is their values, and there too where the LAMBDA has a name in LET.
    /// Excel for Mac may take them otherwise, as it does of a name (Handing), so nothing but one number is calculated for a last
    /// argument (Unsure), and elsewhere for an argument that may be cells.
    /// </summary>
    public Handing Takes = Handing.Values;
    /// <summary>
    /// The call stands first in a formula that is it and a number, =F(A1:A6)+1, or last in one that is a function which may
    /// have more or fewer arguments, =LEFT(F(A1:A6)). There, and nowhere else in a dynamic formula, Excel takes one value of
    /// several that IF, CHOOSE, IFERROR or IFNA hands on as they are as the whole calculation of the LAMBDA F: with
    /// LAMBDA(x,IF(ROWS(x)>1,x,0)) one value, with LAMBDA(x,IF(x>1,x,0)) an answer for each. Such a formula is not calculated.
    /// </summary>
    public bool First;
    const string TheFirst = "several values from a LAMBDA whose calculation is IF, CHOOSE, IFERROR or IFNA, where Excel takes the first";

    public override Value Eval(EvalContext ctx) => As(ctx, Use.Whole);

    public override Value As(EvalContext ctx, Use use)
    {
        long held = ctx.Holding.Bytes;
        Value v = Called(ctx, use == Use.Reference ? use : Use.Whole);
        ctx.Holding.Keep(held, v);
        return use == Use.One ? ctx.FirstOf(v) : v;
    }

    /// <summary>The calculation is a VLOOKUP or a HLOOKUP, and it is to answer for several columns or rows. (Of several keys every answer is taken.)</summary>
    static bool OfColumns(LambdaNode lambda, Value[] given) =>
        NameNode.ListsColumns(lambda.Body) && ValueOnlyNode.Within(((FuncNode)lambda.Body).Args[2]) is var index
        && (index is LocalNode own && own.Scope == lambda.Scope && own.Index < given.Length ? EvalContext.Several(given[own.Index]) : !Shape.OneValue(index));

    Value Called(EvalContext ctx, Use use)
    {
        Value f = callee.Eval(ctx);
        if (ctx.Blocked) return Value.Empty;
        // An error where the function should be is that error. What Excel shows for a call of a number has not been seen.
        if (!f.IsFunction) return f.IsError ? f : ctx.Decline(NotAFunction);
        var given = new Value[args.Length];
        Zone zone = ctx.Zone, outer = ctx.OuterZone;
        if (ctx.Ordinary) ctx.Zone = ctx.OuterZone = Zone.Value;
        for (int i = 0; i < args.Length && !ctx.Blocked; i++) given[i] = ctx.Given(args[i]);
        ctx.Zone = zone;
        ctx.OuterZone = outer;
        if (ctx.Blocked) return Value.Empty;
        bool named = callee is LocalNode;
        bool cells = f.AsFunction.Lambda?.Body is FuncNode { Hands: Handing.OfLambda }, forCell = use == Use.Reference && ctx.Ordinary;
        if (cells)
        {
            ctx.Takes = named ? Handing.Values : Takes;
            if (ctx.Takes != Handing.Values) use = Use.Reference;
        }
        ctx.OfCells = false;
        Value v = ctx.Call(f.AsFunction, given, use);
        ctx.Takes = Handing.Values;
        if (cells && forCell && ctx.OfCells) ctx.NumberForCell = true;
        // Excel makes a dynamic formula of each that has such a call. What it gives of the cells in an ordinary one is not known.
        if (cells && ctx.Ordinary && ctx.OfCells && !ctx.Blocked && v.Kind != ValueKind.Number) return ctx.Decline("cells that IFERROR or IFNA hands on in a LAMBDA, in a formula that is not an array formula");
        ctx.AsItIs &= f.AsFunction.Lambda is { Chooses: true };
        // As the last argument of SUM, COUNTA or MAX, and in REDUCE, Excel for Windows takes the first column alone, of a name for such a lookup too (NameNode).
        ctx.OfColumns = f.AsFunction.Lambda is { } lookup && OfColumns(lookup, given) && !ctx.Blocked && EvalContext.Several(v);
        if (ctx.OfColumns && Takes != Handing.Values) return ctx.Decline(ListOfColumns);
        return First && !named && ctx.Dynamic && ctx.AsItIs && EvalContext.Several(v) ? ctx.Decline(TheFirst) : v;
    }
}

/// <summary>What a worksheet function called by its name is given: a value, or a reference that is still a reference.</summary>
internal sealed class GivenNode(Value value) : Node
{
    /// <summary>What was met as the value was worked out (Locals.Slight).</summary>
    public bool Slight;
    public double Size;

    public override Value Eval(EvalContext ctx) => As(ctx, Use.Whole);

    public override Value As(EvalContext ctx, Use use)
    {
        if (value.Kind == ValueKind.Range) return ctx.CellsFor(value.AsRange.Area, use);
        ctx.Reads(Slight, Size, value);
        return value;
    }

    public override bool TryArea(EvalContext ctx, out RangeArea area)
    {
        if (value.Kind == ValueKind.Range) { area = value.AsRange.Area; return true; }
        area = default;
        return false;
    }
}

/// <summary>
/// A place that takes a value, holding something that may turn out to be a function: either side of an operator, an
/// argument of a function that does not take functions. The parser puts it there (Parser.Plain), and only there.
/// A function in such a place leaves the formula not calculated.
/// </summary>
internal sealed class ValueOnlyNode(Node inner) : Node
{
    public Node Inner => inner;

    /// <summary>What stands in the place, whether it may turn out to be a function or not.</summary>
    public static Node Within(Node place) => place is ValueOnlyNode only ? only.Inner : place;

    public override Value Eval(EvalContext ctx) => As(ctx, Use.Whole);

    public override Value As(EvalContext ctx, Use use)
    {
        Value v = inner.As(ctx, use);
        return v.IsFunction ? ctx.Decline(EvalContext.FunctionAsValue) : v;
    }

    public override bool TryArea(EvalContext ctx, out RangeArea area) => inner.TryArea(ctx, out area);
}

/// <summary>A name of the workbook whose formula is being read, so that a use of the name inside it is known for what it is.</summary>
internal sealed class NameTrail(string name, NameTrail? up)
{
    public readonly string Name = name;
    public readonly NameTrail? Up = up;
    /// <summary>The worksheet the name belongs to; null for a name of the whole workbook.</summary>
    public Sheet? Scope;
    /// <summary>The name's formula, once it has been read.</summary>
    public Node? Root;
    /// <summary>The name's formula uses a name whose own formula is being read round it: what was read holds only there.</summary>
    public bool Open;
    /// <summary>The name and its worksheet in one word (NameReading.Names).</summary>
    public string Key = "";

    public static string KeyOf(ReadOnlySpan<char> name, Sheet? scope) => string.Concat((scope?.Id ?? -1).ToString(System.Globalization.CultureInfo.InvariantCulture), "!", Capitals.Of(name));
}

/// <summary>What the reading of a name depends on, beside the names and worksheets of the workbook as they are.</summary>
/// <param name="Key">The name and the worksheet it belongs to.</param>
/// <param name="Unqualified">The worksheet that a reference written without one belongs to; null for the formula's.</param>
/// <param name="Apart">Used in an ordinary formula or an old array formula, where a name's own formula is worked out apart (NameNode).</param>
internal readonly record struct NameUse(string Key, Sheet? Unqualified, bool Apart);

/// <summary>
/// What a name of the workbook stands for, read once and used by every formula with that name in it: its tree, and
/// what the parser of such a formula has to know. (Each formula had a tree of its own, with trees of its own of the
/// names inside: thirty names, each made of the two before it, took 1.4 GB in 3,000 different formulas. The check of
/// 9b1c951c, finding 9.) Nothing changes a tree once it is read. FormulaTable.NameReadings holds these, and forgets
/// them when a name or a worksheet comes, goes or changes, or when rows or columns move.
/// </summary>
internal sealed class NameReading
{
    public required Node Node;
    /// <summary>The references in it, each once, and in how many places its cells have to be worked out first (Parser.EagerUses).</summary>
    public required RefTemplate[] Refs;
    public required int[] Uses;
    public bool Volatile, AtRunTime, ComplexText, AsksWhere, Subtotals, NamesMissingSheet, UsesSingle, SpillOnSheet, SeveralRates;
    /// <summary>It uses a name whose whole formula is IFERROR or IFNA and may give cells, or one that does (Handing.Unsure).</summary>
    public bool Built;
    /// <summary>How many readings of names it stands for, how many names deep it goes, itself among them, and how many parts deep.</summary>
    public int Readings, Deep, Parts;
    /// <summary>Why something in it was not read.</summary>
    public List<string>? Reasons;
    /// <summary>Every name in it, itself among them (NameTrail.Key). Where one of them is being read round this use, the name is read afresh.</summary>
    public required HashSet<string> Names;
}

/// <summary>
/// A name of the workbook used inside its own formula, straight or through other names. A LAMBDA may call itself that
/// way (Fact, whose formula is LAMBDA(n,IF(n&lt;2,1,n*Fact(n-1)))); any other name that needs itself is a ring.
/// </summary>
internal sealed class NameAgainNode(NameTrail of) : Node
{
    public override Value Eval(EvalContext ctx)
    {
        if (of.Root is LambdaNode lambda) return Value.Fun(new FunctionValue(lambda, null, FormulaKind.Dynamic));
        // A ring of names is a ring: the formula shows #CIRCULAR! whatever it makes of this, as it does for a ring of
        // cells. IFERROR, ISERROR and COUNT would otherwise turn the mark into an ordinary, usable result.
        ctx.ReadCircular = true;
        return Value.Err(ErrorCode.Circular);
    }
}

/// <summary>Where a formula may hold a function as a value, and which parts of one may give a function.</summary>
internal static class FunctionPlaces
{
    /// <summary>Whether the function takes a function as its argument number <paramref name="i"/> (from 0) of <paramref name="count"/>.</summary>
    public static bool Takes(FunctionDef def, int i, int count) => def.Name switch
    {
        "IF" or "CHOOSE" => i >= 1,
        "IFS" => (i & 1) == 1,
        "SWITCH" => i >= 2 && ((i & 1) == 0 || i == count - 1),
        "MAP" => i >= 1 && i == count - 1,
        "REDUCE" => i == 0 || i == 2,
        "SCAN" or "MAKEARRAY" => i == 2,
        "BYROW" or "BYCOL" => i == 1,
        "GROUPBY" => i == 2,
        "PIVOTBY" => i == 3,
        _ => false,
    };

    /// <summary>The functions that may hand on a function they were given.</summary>
    public static readonly string[] Passing = ["IF", "IFS", "CHOOSE", "SWITCH", "REDUCE"];

    /// <summary>
    /// Whether working the node out may give a function. Everything that takes a value has had its parts wrapped
    /// (ValueOnlyNode) and gives none; only the nodes below can.
    /// </summary>
    public static bool MayYield(Node node) => node switch
    {
        LambdaNode or FunctionNameNode or CallNode or NameAgainNode => true,
        LetNode let => MayYield(let.Calculation),
        LocalNode local => local.Scope.Values == null || local.Scope.Yields[local.Index],
        NameNode name => MayYield(name.Inner),
        FuncNode f => f.Def.PassesFunctions && (f.Def.Name == "REDUCE" || AnyMayYield(f.Args)),
        _ => false,
    };

    static bool AnyMayYield(Node[] args)
    {
        foreach (var arg in args)
            if (MayYield(arg)) return true;
        return false;
    }
}

internal sealed partial class EvalContext
{
    /// <summary>The names in sight where the formula is being worked out: those of the innermost LET or call first.</summary>
    public Locals? Locals;
    /// <summary>How many calls of functions as values are under way, one inside the other.</summary>
    public int CallDepth;
    /// <summary>
    /// How many parts of the formula are being worked out one inside the other: operators, functions, the names of
    /// LET. From LookFrom on, each looks whether the thread's stack still has room, and the work goes on on the thread
    /// with the larger stack when it has not (Elsewhere). A sum of thousands of cells is thousands of parts deep, the
    /// first inside the second; on the app's queue, with half a megabyte of stack, 2,700 of them ended the program
    /// (the second review of 19080dc2, finding 11).
    /// </summary>
    public int Depth;
    public const int LookFrom = 24;
    public const string TooNested = "a formula with more parts one inside the other than this engine follows";
    /// <summary>A formula that takes longer than the workbook allows (Workbook.FormulaTimeLimit).</summary>
    public const string TooLong = "a formula that takes longer to work out than the workbook allows";
    /// <summary>The steps counted for the formula being worked out, and when it has to be done (0 until the clock was first read).</summary>
    long calls, deadline;
    /// <summary>How long a formula may take now, in milliseconds (Calculator.ShareTime); 0 for no limit.</summary>
    internal int TimeLimit;

    /// <summary>The thread's stack is nearly used up.</summary>
    public bool StackShort() => !RuntimeHelpers.TryEnsureSufficientExecutionStack();

    /// <summary>
    /// A step of a formula that may have no end in sight: a call of a function of its own (a million calls, each of a
    /// million numbers, or a function that calls itself twice at each step), and each value that a function of single
    /// values answers (a million, and some functions take a twentieth of a millisecond for one). Every step looks
    /// whether the calculation was asked to stop (Workbook.Stop), and the 1st, 2nd, 4th ... 64th and every 64th after
    /// that looks at the clock: beyond the limit the formula is not calculated (the second review of 19080dc2,
    /// finding 14, and the check of 9b1c951c, finding 4).
    /// </summary>
    internal void Tick()
    {
        if (Book.StopAsked) throw new CalculationStopped();
        long n = ++calls;
        if ((n & (n < 64 ? n - 1 : 63)) == 0) LookAtClock();
    }

    void LookAtClock()
    {
        if (TimeLimit <= 0) return;
        long now = Environment.TickCount64;
        if (deadline == 0) deadline = now + TimeLimit;
        else if (now > deadline) throw new Declining(TooLong);
    }

    /// <summary>
    /// The formula being worked out on this thread (Calculator.Work), for what has no context at hand: an array that
    /// counts itself, a loop inside a function. Null outside a formula, where nothing catches Declining.
    /// </summary>
    [ThreadStatic] internal static EvalContext? Now;

    /// <summary>After so many cells, comparisons or nodes a loop inside a function looks whether it has to end.</summary>
    const int StepsToALook = 4096;

    /// <summary>
    /// Steps of a loop inside one function that may have a great many of them, each too small to look at by itself
    /// (Tick): the cells of a whole worksheet, the comparisons of a sort, the records of a database under each row of
    /// its criteria. <paramref name="taken"/> is the loop's own count.
    /// </summary>
    internal static void Steps(ref int taken, int more = 1)
    {
        if ((taken += more) < StepsToALook) return;
        taken = 0;
        Look();
    }

    internal static void Look()
    {
        if (Now is not { } formula) return;
        if (formula.Book.StopAsked) throw new CalculationStopped();
        formula.LookAtClock();
    }

    /// <summary>
    /// Puts places in order; those that compare as equal keep the order of their numbers. A long sort looks now and
    /// then whether the formula has to end.
    /// </summary>
    internal static void Sort(int[] places, Comparison<int> compare)
    {
        int taken = 0;
        try
        {
            Array.Sort(places, (a, b) =>
            {
                Steps(ref taken);
                int c = compare(a, b);
                return c != 0 ? c : a.CompareTo(b);
            });
        }
        catch (InvalidOperationException e) when (e.InnerException is Declining or CalculationStopped)
        {
            // Array.Sort hands on what a comparison threw inside an exception of its own.
            ExceptionDispatchInfo.Throw(e.InnerException);
        }
    }

    /// <summary>
    /// The most calls one inside the other. Excel stops with #NUM! where its own stack ends: after
    /// some 4,000 calls of a small calculation and 2,000 of one with a LET in it. Up to this number
    /// both go on; beyond it this engine does not say what Excel would.
    /// </summary>
    public const int MostCalls = 1000;
    public const string TooDeep = "a function that calls itself more deeply than this engine follows";
    /// <summary>The stack of the thread on which calls go on when the caller's own runs short: 16 MB.</summary>
    const int DeepStack = 16 * 1024 * 1024;
    /// <summary>The calls under way have already moved to the thread with the larger stack.</summary>
    bool onDeepStack;
    public const string FunctionAsValue = "a function where a value is wanted";

    static readonly object leftOut = new();
    /// <summary>The value of a parameter that the call left out: a blank where it is read, and ISOMITTED tells it from a blank given.</summary>
    public static Value LeftOut => new(ValueKind.Empty, 0, leftOut);

    /// <summary>
    /// What a name of LET or a parameter is given. A reference stays a reference, to one cell too; anything else is
    /// its value. Nothing where the argument was left out.
    /// </summary>
    public Value Given(Node node)
    {
        if (node is MissingNode) return LeftOut;
        if (node.TryArea(this, out var area)) return Blocked ? Value.Empty : Value.Range(new RangeRef(area));
        return node.As(this, Use.Reference);
    }

    /// <summary>
    /// Works out what a name of LET stands for, the first time it is read: where the LET stands, and as the formula was
    /// being read there. In an ordinary formula that is as its top is read, and a range alone stays a range.
    /// </summary>
    public Value Force(Locals at, int index)
    {
        // A name of LET that is another name of LET, and so on, is parts one inside the other as an operator's are (Depth).
        if (Depth >= LookFrom && StackShort()) return onDeepStack ? Decline(TooNested) : OnDeepStack(() => Force(at, index));
        var here = Locals;
        var kind = Kind;
        Zone zone = Zone, outer = OuterZone;
        Locals = at;
        Kind = at.Kind;
        Zone = OuterZone = Ordinary ? Zone.Value : Zone.Arrays;
        long held = Holding.Bytes;
        Depth++;
        var outside = SetAside();
        Value v = Given(at.Scope.Values![index]);
        var (slight, size) = TakeUp(outside);
        at.Slight |= slight;
        at.Size = Math.Max(at.Size, size);
        Depth--;
        Locals = here;
        Kind = kind;
        Zone = zone;
        OuterZone = outer;
        // Cells wait: the formula is tried again, and nothing of this attempt is kept.
        if (Blocked) return Value.Empty;
        Holding.Names += Holding.Bytes - held;
        Holding.Bytes = held;
        at.Values[index] = v;
        at.Ready![index] = true;
        return v;
    }

    /// <summary>
    /// Calls a function with what it is given. The wrong number of arguments is #VALUE! for a LAMBDA, as Microsoft
    /// documents, and #CALC! for a worksheet function called by its name, as Excel gives it.
    /// The calculation of a LAMBDA is read as the formula is in which it is written (FunctionValue.Kind): in an ordinary
    /// formula, of a range that a parameter stands for, the cell in the formula's row where one value goes. A worksheet
    /// function given by its name is read as in a dynamic formula. Of one that takes ranges alone (SUM, MAX) that is the
    /// same in every kind of formula; any other, given several values in an ordinary formula, gives a result for
    /// viewing only.
    /// </summary>
    public Value Call(FunctionValue fn, Value[] given, Use use = Use.Whole)
    {
        if (!fn.Takes(given.Length)) return Value.Err(fn.Lambda != null ? ErrorCode.Value : ErrorCode.Calc);
        if (CallDepth >= MostCalls) return Decline(TooDeep);
        if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) return onDeepStack ? Decline(TooDeep) : OnDeepStack(() => Call(fn, given, use));
        Tick();
        var here = Locals;
        var kind = Kind;
        Zone zone = Zone, outer = OuterZone;
        if (Ordinary && fn.Lambda == null && !FunctionTable.ReadsWhole(fn.Def!))
            foreach (var value in given)
                if (Several(value)) { Value.Unsure++; break; }
        bool ofName = OfName;
        OfName = fn.Kind != FormulaKind.Ordinary && (ofName || kind == FormulaKind.Ordinary && fn.Lambda != null);
        Kind = fn.Kind;
        Zone = OuterZone = Ordinary ? Zone.Value : Zone.Arrays;
        CallDepth++;
        Value result;
        if (fn.Lambda != null)
        {
            var frame = new Locals(fn.Lambda.Scope, fn.Around, fn.Kind) { Slight = Slight, Size = Around };
            for (int i = 0; i < frame.Values.Length; i++) frame.Values[i] = i < given.Length ? given[i] : LeftOut;
            Locals = frame;
            result = fn.Lambda.Body.As(this, use);
        }
        else
        {
            var args = new Node[given.Length];
            bool function = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (given[i].IsFunction) function = true;
                args[i] = given[i].IsLeftOut ? MissingNode.Instance : new GivenNode(given[i]) { Slight = Slight, Size = Around };
            }
            Locals = null;
            result = function ? Decline(FunctionAsValue) : new FuncNode(fn.Def!, args).As(this, use);
        }
        CallDepth--;
        OfName = ofName;
        Locals = here;
        Kind = kind;
        Zone = zone;
        OuterZone = outer;
        return result;
    }

    /// <summary>
    /// The stack of this thread is nearly used up: the call goes on on a thread of its own with a larger stack, and
    /// this one waits for it. How deep a function may call itself then does not turn on the thread the engine was
    /// called on (in the app a queue's thread, with half a megabyte). Nothing else runs meanwhile, so the engine is
    /// still used by one thread at a time. The count of doubts is kept for each thread and is carried back; so is
    /// whatever was thrown. If no such thread can be had, the formula is not calculated.
    /// </summary>
    Value OnDeepStack(Func<Value> work)
    {
        Value result = default;
        ExceptionDispatchInfo? thrown = null;
        int doubts = 0, unsure = 0;
        // What a calculation keeps for its thread goes with it.
        var patterns = ExcelPattern.Now;
        var thread = new Thread(() =>
        {
            ExcelPattern.Now = patterns;
            Now = this;
            try { result = work(); }
            catch (Exception e) { thrown = ExceptionDispatchInfo.Capture(e); }
            doubts = Value.Doubts;
            unsure = Value.Unsure;
        }, DeepStack) { IsBackground = true, Name = "StatsDirect.Formulas: a deep calculation" };
        onDeepStack = true;
        try
        {
            thread.Start();
            thread.Join();
        }
        catch (Exception e) when (e is OutOfMemoryException or ThreadStartException)
        {
            return Decline(TooDeep);
        }
        finally { onDeepStack = false; }
        Value.Doubts += doubts;
        Value.Unsure += unsure;
        thrown?.Throw();
        return result;
    }

    /// <summary>
    /// Works a part of the formula out on the thread with the larger stack, the caller's own being nearly used up
    /// (Depth). Already there, the formula is not calculated.
    /// </summary>
    public Value Elsewhere(Node part, Use use = Use.Whole) => onDeepStack ? Decline(TooNested) : OnDeepStack(() => part.As(this, use));
}
