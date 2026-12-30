#nullable enable
using System;
using System.Collections.Generic;

namespace StatsDirect.Formulas;

/// <summary>
/// What IFERROR and IFNA hand on of the cells that their second argument refers to. In a cell's formula it is their values:
/// =ISREF(IFERROR(1/0,A5)) is FALSE. As the whole formula of a name it is, in an ordinary formula, the cells themselves, as a
/// reference: where Fallback stands for =IFERROR(1/0,A5) and A5 is empty, =COUNTA(Fallback) is 0 and =ISREF(Fallback) TRUE.
/// In a dynamic array formula Excel for Windows takes their values there too, and COUNTA counts 1, but Excel for Mac the
/// cells (30 December 2026: ISREF, COUNT, COUNTA, PRODUCT and AVERAGEA of an empty cell). There it is calculated only
/// where that makes no difference: for one number, and in a place that takes values. (Excel for Windows stores
/// =COUNTA(Fallback) as an ordinary formula and =LEN(Fallback) as an array formula: Tests/excel-places.txt.)
/// </summary>
internal enum Handing : byte
{
    /// <summary>Not the whole formula of a name or of a LAMBDA, or one that cannot give cells.</summary>
    Plain,
    /// <summary>A name in a dynamic formula: calculated where the values and the cells make no difference.</summary>
    Values,
    /// <summary>A name in an ordinary formula: the cells themselves.</summary>
    Cells,
    /// <summary>
    /// The same, of a name that a dynamic formula uses twice, or through LET or through another name, and of a LAMBDA.
    /// </summary>
    Unsure,
    /// <summary>The calculation of a LAMBDA. What is known of it depends on where the call of it stands (CallNode.Takes).</summary>
    OfLambda,
    /// <summary>The same as Unsure where a function asks about the cells, or inside a LAMBDA: not calculated.</summary>
    Neither,
}

/// <summary>
/// What a function makes of nothing that another hands it. There are two kinds of it, beside the reference to an empty cell.
///
/// An argument left empty: IF, CHOOSE, IFERROR and IFNA hand one on as what it is, and so do LET, a LAMBDA, a plus sign and
/// an @. For the function round them it is an argument left empty of its own: =PRODUCT(IF(A1="",,5),3) is =PRODUCT(,3), which
/// is 3, and =EDATE(IF(A1="",,5),1) is =EDATE(,1), which is #N/A. (IFS and SWITCH make the number 0 of it: Chosen.)
///
/// A blank value: what VLOOKUP finds in an empty cell, or IFERROR and IFNA hand on of one. It counts as 0 or as an empty text
/// where one value is taken, and is #VALUE! where a function takes an array or a range.
///
/// The rules are Excel's own: Excel for Windows 16.0.20625 answered for both kinds in every argument of 492 functions in
/// December 2026.
/// </summary>
internal static partial class FunctionTable
{
    /// <summary>The functions for calls of which an argument may turn out to be nothing (For), by the function as it is.</summary>
    static readonly Dictionary<FunctionDef, FunctionDef> careful = [];
    /// <summary>IF, CHOOSE, IFERROR and IFNA for calls that may hand on an argument left empty.</summary>
    static readonly HashSet<FunctionDef> leaving = [];

    /// <summary>The functions that hand an argument on as it is, left empty too. IF and CHOOSE hand on all but the first, IFERROR and IFNA both.</summary>
    static bool HandsAnyOn(FunctionDef def) => def.Name is "IF" or "CHOOSE" or "IFERROR" or "IFNA";

    /// <summary>
    /// The arguments (BitOf) in which a function takes an array or a range, and a blank value is #VALUE!, and so is an
    /// argument left empty (but for HasOwn). COMPLEX takes a text there that has to be i or j.
    /// </summary>
    static int ArraysOf(string name) => name switch
    {
        "HSTACK" or "VSTACK" or "SUMPRODUCT" or "MAP" => -1,
        "ROWS" or "COLUMNS" or "SHEETS" or "INDEX" or "TAKE" or "DROP" or "CHOOSECOLS" or "CHOOSEROWS" or "TOCOL" or "TOROW" or "TRIMRANGE" or
            "BYROW" or "BYCOL" or "IRR" or "MIRR" => 1 << 0,
        "XMATCH" or "REDUCE" or "SCAN" or "LINEST" or "LOGEST" or "TREND" or "GROWTH" or "RANK" or "RANK.EQ" or "RANK.AVG" => 1 << 1,
        "FREQUENCY" or "FILTER" => 1 << 0 | 1 << 1,
        "LOOKUP" or "XLOOKUP" => 1 << 1 | 1 << 2,
        "AGGREGATE" or "COMPLEX" => 1 << 2,
        _ => 0,
    };

    /// <summary>The functions of ArraysOf with a value of their own for that argument when it is left empty: 1, 2, 3 ... or i.</summary>
    static bool HasOwn(string name) => name is "LINEST" or "LOGEST" or "TREND" or "GROWTH" or "COMPLEX";

    /// <summary>
    /// The function for a call with these arguments. Where none of them may turn out to be nothing, as nearly always, that is
    /// the function as it is, and working the call out costs nothing more.
    /// </summary>
    internal static FunctionDef For(FunctionDef def, List<Node> args)
    {
        // These two make 0 of both kinds themselves (Chosen), and work out no more of their arguments than they need.
        if (def.Name is "IFS" or "SWITCH") return def;
        bool hands = HandsAnyOn(def);
        int arrays = hands ? 0 : ArraysOf(def.Name);
        for (int i = def.Name is "IF" or "CHOOSE" ? 1 : 0; i < args.Count; i++)
            if (MayLeaveOut(args[i]) || (hands ? args[i] is MissingNode : (arrays >> BitOf(i) & 1) != 0 && (args[i] is MissingNode || MayBeBlank(args[i]))))
                return careful.GetValueOrDefault(def, def);
        return def.Name == "MATCH" && args.Count > 2 && OfLambda(args[2]) ? careful.GetValueOrDefault(def, def) : def;
    }

    /// <summary>
    /// What a LAMBDA gives, or REDUCE. Of several cells that one hands MATCH as its type Excel takes one, where of a range written
    /// there it takes each: =MATCH(3,A1:A6,LAMBDA(x,x)(B1:B3)) is one answer. It is not calculated.
    /// </summary>
    static bool OfLambda(Node node) => (node is ValueOnlyNode only ? only.Inner : node) is CallNode or FuncNode { Def.Name: "REDUCE" };

    /// <summary>Whether working the node out may give an argument left empty (EvalContext.LeftOut).</summary>
    static bool MayLeaveOut(Node node) => node switch
    {
        FuncNode { Def.Name: "REDUCE" } reduce => MayGive(reduce.Args[2]),
        FuncNode call => leaving.Contains(call.Def),
        LocalNode local => local.Scope.Values is not { } values || local.Index >= values.Count || values[local.Index] is MissingNode || MayLeaveOut(values[local.Index]),
        ValueOnlyNode only => MayLeaveOut(only.Inner),
        SingleNode one => MayLeaveOut(one.Inner),
        UnaryNode { Op: '+' } plus => MayLeaveOut(plus.Operand),
        LetNode let => MayLeaveOut(let.Calculation),
        NameNode name => MayLeaveOut(name.Inner),
        CallNode call => MayGive(call.Callee),
        _ => false,
    };

    /// <summary>Whether calling the function that the node gives may give one. Of a function that is not written there nothing is known.</summary>
    static bool MayGive(Node function) => function switch
    {
        ValueOnlyNode only => MayGive(only.Inner),
        NameNode name => MayGive(name.Inner),
        LambdaNode lambda => MayLeaveOut(lambda.Body),
        FunctionNameNode => false,
        _ => true,
    };

    /// <summary>
    /// Whether working the node out may give a blank value that is no reference. Names of LET that use one another may lead to
    /// the same parts again and again: after some hundred of them the answer is that it may.
    /// </summary>
    static bool MayBeBlank(Node node)
    {
        int left = 200;
        return May(node, ref left);

        static bool May(Node node, ref int left)
        {
            if (--left < 0) return true;
            switch (node)
            {
                case FuncNode call:
                    switch (call.Def.Name)
                    {
                        case "VLOOKUP" or "HLOOKUP" or "LOOKUP" or "REDUCE": return true;
                        case "IF" or "CHOOSE":
                            for (int i = 1; i < call.Args.Length; i++)
                                if (May(call.Args[i], ref left)) return true;
                            return false;
                        case "IFERROR" or "IFNA": return Array.Exists(call.Args, MayHoldBlank);
                        case "INDEX": return call.Args[0] is not (CellRefNode or AreaRefNode);
                        case "XLOOKUP": return call.Args[2] is not (CellRefNode or AreaRefNode) || call.Args.Length > 3 && May(call.Args[3], ref left);
                        default: return false;
                    }
                case ValueOnlyNode only: return May(only.Inner, ref left);
                case SingleNode one: return one.Inner is not (CellRefNode or AreaRefNode or SpillRefNode);
                case UnaryNode { Op: '+' } plus: return MayHoldBlank(plus.Operand);
                case LetNode let: return May(let.Calculation, ref left);
                case LocalNode local: return local.Scope.Values is not { } values || local.Index >= values.Count || May(values[local.Index], ref left);
                case NameNode name: return May(name.Inner, ref left);
                case CallNode: return true;
                default: return false;
            }
        }
    }

    /// <summary>The same for what makes a value of a reference, and takes the first of a list: nearly anything may be an empty cell.</summary>
    static bool MayHoldBlank(Node node) => node switch
    {
        ConstNode or MissingNode or BinaryNode or UnaryNode { Op: not '+' } => false,
        ValueOnlyNode only => MayHoldBlank(only.Inner),
        _ => true,
    };

    /// <summary>
    /// The function under both rules. An argument that may turn out to be nothing is worked out once, before the others, and goes
    /// to the function as what it turned out to be.
    /// </summary>
    static Fn Careful(Fn fn, int arrays, bool own) => (ctx, call) =>
    {
        Use use = ctx.Use;
        Zone zone = ctx.Zone;
        Node[]? read = null;
        if (call.Def.Name == "TRIMRANGE" && TrimsInstead(ctx, call)) return Value.Empty;
        for (int i = 0; i < call.Args.Length; i++)
        {
            var arg = call.Args[i];
            bool array = (arrays >> BitOf(i) & 1) != 0;
            if (arg is MissingNode && array && !own) return WithoutArray(ctx, call, i);
            bool type = i == 2 && call.Def.Name == "MATCH" && OfLambda(arg);
            if (!type && !MayLeaveOut(arg) && !(array && MayBeBlank(arg))) continue;
            // Only when it is needed: what XLOOKUP and FILTER give where they find nothing.
            if (i == 3 && call.Def.Name == "XLOOKUP" || i == 2 && call.Def.Name == "FILTER") continue;
            if (!array && (arg is ValueOnlyNode only ? only.Inner : arg) is LocalNode local)
            {
                // A name of LET or a parameter holds what it stands for already.
                if (local.LeftOut(ctx)) (read ??= (Node[])call.Args.Clone())[i] = MissingNode.Instance;
                if (ctx.Blocked) return Value.Empty;
                continue;
            }
            if (ctx.Ordinary) ctx.Zone = Inside(call.Def, i, ctx.OuterZone);
            Value v = arg.As(ctx, Use.Reference);
            // An ordinary formula may take one value of several in a way that only the argument itself knows.
            bool again = ctx.Ordinary && ctx.Zone is not (Zone.Arrays or Zone.Shallow) && EvalContext.Several(v);
            ctx.Zone = zone;
            if (ctx.Blocked) return Value.Empty;
            if (type && EvalContext.Several(v)) return ctx.Decline("MATCH with several types that a LAMBDA gives");
            if (array && v.IsEmpty && !(own && v.IsLeftOut)) return WithoutArray(ctx, call, i);
            // =TYPE(IF({1},,5)) is 1 in an ordinary formula, and 64 in the others.
            if (ctx.Ordinary && v.Kind == ValueKind.Array && v.AsArray.Count == 1 && call.Def.Name == "TYPE") return ctx.Decline("TYPE of a list of one value that is left empty");
            if (!again) (read ??= (Node[])call.Args.Clone())[i] = v.IsLeftOut ? MissingNode.Instance : new GivenNode(v);
        }
        ctx.Use = use;
        ctx.Among = false;
        return fn(ctx, read == null ? call : new FuncNode(call.Def, read) { AtTop = call.AtTop, Alone = call.Alone });
    };

    /// <summary>
    /// #VALUE! in the place of an array that is left empty, and for each value where a list stands in an argument that the function answers
    /// for each value of: =AGGREGATE(14,6,,{1,2,3}) fills three cells, for viewing only.
    /// </summary>
    static Value WithoutArray(EvalContext ctx, FuncNode call, int place)
    {
        int each = call.Def.Name == "AGGREGATE" ? 1 << 0 | 1 << 1 | 1 << 3 : call.Def.Spreads ? call.Def.OfEach : 0, rows = 1, cols = 1;
        for (int i = 0; i < call.Args.Length; i++)
        {
            var arg = call.Args[i];
            if (i == place || (each >> BitOf(i) & 1) == 0 || Shape.OneValue(arg)) continue;
            Value v = ctx.OneOf(arg);
            if (ctx.Blocked) return Value.Empty;
            if (v.Kind < ValueKind.Range) continue;
            var values = ctx.ToArray(v);
            if (ctx.Blocked) return Value.Empty;
            rows = Math.Max(rows, values.Rows);
            cols = Math.Max(cols, values.Cols);
        }
        if (rows == 1 && cols == 1) return VALUE;
        ctx.TaintedByFunction = true;
        var errors = new ArrayValue(rows, cols);
        for (int i = 0; i < errors.Count; i++) errors.Set(i, VALUE);
        return Value.Arr(errors);
    }

    /// <summary>In an ordinary formula Excel takes all three values of =TRIMRANGE(IFERROR(1/0,A1:A3)), where IFERROR gives one here: not calculated.</summary>
    static bool TrimsInstead(EvalContext ctx, FuncNode call)
    {
        if (!ctx.Ordinary || call.Args[0] is not FuncNode { Def.Name: "IFERROR" or "IFNA" }) return false;
        ctx.Decline("IFERROR or IFNA in TRIMRANGE, in a formula that is not an array formula");
        return true;
    }

    /// <summary>IFERROR or IFNA that is the whole formula of a name, or the calculation of a LAMBDA, and may give cells; any other node as it is.</summary>
    internal static Node AsWhole(Node node, Handing hands) => node switch
    {
        FuncNode { Def.Name: "IFERROR" or "IFNA" } call when MayBeCells(call.Args[1]) => new FuncNode(call.Def, call.Args) { Hands = hands },
        // One name may stand for another.
        NameNode { Inner: NameNode or FuncNode { Hands: not Handing.Plain } } name => new NameNode(AsWhole(name.Inner, hands), name.Apart),
        _ => node,
    };

    /// <summary>Whether the second argument may be cells. A name such as =IFERROR(A1/B1,0) hands on nothing but values, and has none of these rules.</summary>
    static bool MayBeCells(Node node) => node switch
    {
        CellRefNode or AreaRefNode or FuncNode { Hands: not Handing.Plain } => true,
        ValueOnlyNode only => MayBeCells(only.Inner),
        SingleNode one => MayBeCells(one.Inner),
        UnaryNode { Op: '+' } plus => MayBeCells(plus.Operand),
        _ => MayRefer(node),
    };

    /// <summary>What such a call gives of its second argument, by what it hands on of cells (Handing).</summary>
    static Value HandedOn(EvalContext ctx, FuncNode call, Handing hands, Use use)
    {
        // One name may stand for another.
        Value v = Chosen(ctx, call.Args[1] is FuncNode { Hands: not Handing.Plain } ? AsWhole(call.Args[1], hands) : call.Args[1], Use.Reference);
        ctx.OfCells = v.Kind == ValueKind.Range;
        if (!ctx.OfCells || ctx.Blocked) return Gave(ctx, asItIs: true, v);
        var area = v.AsRange.Area;
        if (hands == Handing.Cells)
        {
            ctx.CellsOfName = true;
            return use == Use.Reference ? v : ctx.CellsFor(area, Use.Whole);
        }
        Value values = area.IsSingleCell ? ctx.CellsFor(area, Use.Whole) : Value.Arr(ctx.ToArray(v));
        // One number is the same to every function that gives an answer, as a value or in its cell. Several are not: BASE and its
        // kin answer for each number of a list, and refuse cells.
        bool same = use != Use.Reference || values.Kind == ValueKind.Number;
        ctx.NumberForCell |= use == Use.Reference;
        return ctx.Blocked || same && hands != Handing.Neither ? Gave(ctx, asItIs: true, values) : ctx.Decline("cells that IFERROR or IFNA hands on as the formula of a name or of a LAMBDA");
    }

    /// <summary>
    /// What a function takes of the cells that a call of a LAMBDA hands on as its last argument (CallNode.Takes). Excel for
    /// Windows gives SUM and the others that pass over what is no number in a cell the cells; Excel for Mac has not been asked.
    /// </summary>
    internal static Handing AsLast(FunctionDef def) => Handing.Unsure;

    /// <summary>The functions that ask about cells, or take nothing else: a number is not the same to them in its cell and as a value.</summary>
    internal static bool AsksAboutCells(FunctionDef def) => def.Name is "ISREF" or "SHEET" or "SHEETS" or "AREAS" or "ROW" or "COLUMN" or "CELL" or "FORMULATEXT" or "ISFORMULA" or
        "OFFSET" or "SUBTOTAL" or "AGGREGATE" or "COUNTIF" or "SUMIF" or "AVERAGEIF" or "COUNTIFS" or "SUMIFS" or "AVERAGEIFS" or "MAXIFS" or "MINIFS" or "COUNTBLANK" or
        "RANK" or "RANK.EQ" or "RANK.AVG" or "PHONETIC" or "TRIMRANGE" or
        "DAVERAGE" or "DCOUNT" or "DCOUNTA" or "DGET" or "DMAX" or "DMIN" or "DPRODUCT" or "DSTDEV" or "DSTDEVP" or "DSUM" or "DVAR" or "DVARP";

    /// <summary>Puts every function under those rules, for the calls that need them.</summary>
    static void MarkCareful()
    {
        foreach (var def in table.Values)
        {
            FunctionDef other;
            if (HandsAnyOn(def)) leaving.Add(other = def.With(def.Call));
            else
            {
                Fn ruled = Careful(def.Call, ArraysOf(def.Name), HasOwn(def.Name));
                if (ofSingleValues.Contains(def.Call)) ofSingleValues.Add(ruled);
                if (ofToolPak.Contains(def.Call)) ofToolPak.Add(ruled);
                other = def.With(ruled);
            }
            other.Whole = def.Whole;
            careful.Add(def, other);
        }
    }
}
