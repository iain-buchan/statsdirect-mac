#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace StatsDirect.Formulas;

internal delegate Value Fn(EvalContext ctx, FuncNode call);

internal sealed class FunctionDef(string name, int minArgs, int maxArgs, Fn call)
{
    public readonly string Name = name;
    public readonly int MinArgs = minArgs, MaxArgs = maxArgs;
    public readonly Fn Call = call;
    /// <summary>
    /// On the checked list: its results here have been compared with R or with a closed form in this project's tests.
    /// A result that used a function off the list is shown for viewing only.
    /// </summary>
    public bool Checked;
    /// <summary>Worked out at every calculation, whatever has changed.</summary>
    public bool Volatile;
    /// <summary>Makes a reference as it is worked out (INDIRECT, OFFSET): which cells it reads, the formula does not say.</summary>
    public bool AtRunTime;
    /// <summary>Its result is a complex number written as text ("3+4i"): see Calculator.ComplexTextAgrees.</summary>
    public bool ComplexText;
    /// <summary>
    /// Two correct programs may give this function's result with different last digits: it adds many numbers, or it
    /// comes from a series or from the system's mathematics library. See Calculator.WithinRounding.
    /// </summary>
    public bool Inexact;
    /// <summary>What "next to nothing" means for its result, when that result is moved for the second look.</summary>
    public ResultScale Scale;
    /// <summary>How an ordinary formula reads what stands inside this function's brackets.</summary>
    public Reading Reads;
    /// <summary>
    /// An ordinary formula reads its arguments of one value at the formula's own row or column wherever the function
    /// stands, inside SUMPRODUCT too (FunctionTable.OnesAtRow).
    /// </summary>
    public bool AtRow;
    /// <summary>What becomes of the top of a formula in those arguments (see Zone): Top, Row, or Value where that ends it.</summary>
    public Zone FromTop = Zone.Row;
    /// <summary>The arguments (bit 0 for the first, -1 for all) of which it takes one value (FunctionTable.ArgumentsOfOneValue).</summary>
    public int Ones;
    /// <summary>May hand on a function it was given as a value: IF, IFS, CHOOSE, SWITCH, REDUCE (FunctionPlaces).</summary>
    public bool PassesFunctions;
    /// <summary>
    /// Hands on what it is given or points to. Where an ordinary formula takes one value, that is the first of an array
    /// and the cell of a range in the formula's own row or column: IF, CHOOSE, INDEX, OFFSET, INDIRECT, TRIMRANGE.
    /// Of every other function's array Excel uses each value there.
    /// </summary>
    public bool GivesOne;
    /// <summary>
    /// The arguments (FunctionTable.BitOf) of which it takes one value and answers for each value of a list
    /// (FunctionTable.MarkLists). 0 for a function of single values, which does so in every argument.
    /// </summary>
    public int OfEach;

    /// <summary>It does so with every value of a list in every kind of formula (Lists.Every).</summary>
    public bool Spreads;

    /// <summary>
    /// The arguments in which a list makes Excel answer for each of its values, whether that is calculated here or not: OfEach and more
    /// (FunctionTable.MarkErrors).
    /// </summary>
    public int Lifts;

    /// <summary>
    /// What it makes of a list goes on value by value, in an ordinary formula too: N, T and the functions of the former
    /// Analysis ToolPak (FunctionTable.HandsOn).
    /// </summary>
    public bool HandsOn;

    /// <summary>What it makes of whole columns below the last row in use; null where every row has to be gone through.</summary>
    public WholeRule? Whole;

    /// <summary>What it makes of a number whose last figure may be another in Excel (Weighing.cs).</summary>
    public Way Way;
    /// <summary>Its own answer is such a number, and nobody knows Excel's; it is a function of single values, for each of which it has an answer of its own.</summary>
    public bool Hair, HairOfEach;
    /// <summary>How far Excel's answer may lie from the one here.</summary>
    public Leeway Leeway = Leeway.Usual;
    /// <summary>One number for all the names of one function: what they give of the same is the same.</summary>
    public ulong Likeness;
    /// <summary>Where it has no answer beyond 0 or 1 (EvalContext.Bordered).</summary>
    public Border? Border;

    /// <summary>The same function under a further rule.</summary>
    public FunctionDef With(Fn ruled) => new(Name, MinArgs, MaxArgs, ruled)
    {
        Checked = Checked, Volatile = Volatile, AtRunTime = AtRunTime, ComplexText = ComplexText, Inexact = Inexact, Scale = Scale, Reads = Reads, PassesFunctions = PassesFunctions,
        GivesOne = GivesOne, OfEach = OfEach, Spreads = Spreads, Lifts = Lifts, AtRow = AtRow, FromTop = FromTop, Ones = Ones, HandsOn = HandsOn,
        Way = Way, Hair = Hair, HairOfEach = HairOfEach, Leeway = Leeway, Likeness = Likeness, Border = Border,
    };
}

/// <summary>
/// How an ordinary formula reads what stands inside a function's brackets (see Zone; the steps are in
/// FunctionTable.Inside). A function that goes through lists has arguments of one value too (LARGE's second): those are
/// read as a function of single values reads its own (Zone, FunctionTable.InsideOne).
/// </summary>
internal enum Reading : byte
{
    /// <summary>Not settled: a range that would have to give one value there leaves the formula not calculated.</summary>
    Unknown,
    /// <summary>One value for one value (ABS, LEN): as the place is read that the function itself stands in.</summary>
    Single,
    /// <summary>A function that goes through all it is given (SUM, AND, MATCH's list): a step nearer to one value than its own place.</summary>
    Whole,
    /// <summary>As an array formula reads it, whatever place the function stands in: SUMPRODUCT, INDEX's first.</summary>
    Arrays,
    /// <summary>At the formula's own row or column, whatever place the function stands in: IF, VLOOKUP.</summary>
    Row,
}

/// <summary>
/// The size an inexact function's result is uncertain by, as a share. Of itself, for most. But a total of numbers
/// that cancel, or the spread of numbers that are all the same, is next to nothing and still uncertain by a share of
/// the numbers that went in.
/// </summary>
internal enum ResultScale : byte
{
    /// <summary>A share of the result itself.</summary>
    Own,
    /// <summary>The result has no unit and is of the order of 1 at most (a correlation, a skewness).</summary>
    Unit,
    /// <summary>
    /// A plain total or mean (SUM, AVERAGE). In the units of the numbers read, like Data, but two correct programs
    /// differ by a rounding step for each number added and no more: a saved total that is out by a larger share of
    /// its largest number is another answer, not the same answer rounded.
    /// </summary>
    Total,
    /// <summary>In the units of the numbers read: a mean of another kind, a percentile.</summary>
    Data,
    /// <summary>As Data, and never below 0: a standard deviation.</summary>
    Spread,
    /// <summary>In the square of those units, and never below 0: a variance. Its uncertainty is the square of the mean's.</summary>
    SpreadSquared,
    /// <summary>
    /// A rate found by stepping towards it (RATE, IRR, XIRR, YIELD): two correct programs stop within the tolerance of
    /// their searches of each other, which is far more than rounding (Workbook.RootAllowance).
    /// </summary>
    Root,
}

/// <summary>The worksheet functions this engine calculates.</summary>
internal static partial class FunctionTable
{
    const int Any = 255;
    static readonly Dictionary<string, FunctionDef> table = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The arguments (bit 0 for the first) in which a reference is not read as a whole: the function reads the cells it
    /// turns out to need, or only where the reference lies. A formula does not wait for such a reference, and does not
    /// count as reading itself because its own cell lies inside it.
    /// </summary>
    public static int ArgumentsReadAsNeeded(string name) => name switch
    {
        "INDEX" or "OFFSET" or "ROW" or "COLUMN" or "ROWS" or "COLUMNS" or "ISFORMULA" or "FORMULATEXT" => 1,
        "XLOOKUP" => 4,
        "CELL" => 2,
        _ => 0,
    };

    /// <summary>
    /// The arguments (bit 0 for the first, -1 for all) of which the function takes one value. In an ordinary formula
    /// a range that stands there gives the one cell in the formula's own row or column, and the formula does not wait
    /// for the rest of the range. This list only spares that waiting; what is read is decided when the formula is
    /// worked out (Listed, EvalContext.OneOf).
    /// </summary>
    public static int ArgumentsOfOneValue(FunctionDef def)
    {
        if (ofSingleValues.Contains(def.Call) || def.Name == "HYPERLINK") return -1;
        return def.Name switch
        {
            "IF" or "NOT" or "CHOOSE" or "LOOKUP" or "FORECAST" or "FORECAST.LINEAR" => 1,
            "SWITCH" or "IFERROR" or "IFNA" or "TRANSPOSE" or "TEXTSPLIT" => 1,
            "IFS" => 0x15555555,                                                             // every second argument from the first on
            "EXPAND" => 2 | 4 | 8,
            "TOCOL" or "TOROW" or "TAKE" or "DROP" or "WRAPROWS" or "WRAPCOLS" or "UNIQUE" => 2 | 4,
            "CHOOSEROWS" or "CHOOSECOLS" => 0x3FFFFFFE,
            "SORT" => 8,
            "SORTBY" => 0x15555554,                                                          // every second argument from the third on
            "SEQUENCE" or "RANDARRAY" => 31,
            "MAKEARRAY" => 1 | 2,
            "TEXTJOIN" => 2,                                                                 // (several delimiters are used in turn)
            "COUNTIFS" => 0x2AAAAAAA,                                                        // every second argument from the second on
            "SUMIFS" or "AVERAGEIFS" or "MAXIFS" or "MINIFS" => 0x55555554,                  // every second argument from the third on
            "VLOOKUP" or "HLOOKUP" => 1 | 8,
            "MATCH" => 1 | 4,
            "XLOOKUP" => 1 | 16 | 32,
            "INDEX" => 2 | 4 | 8,
            "OFFSET" => 2 | 4 | 8 | 16,
            "INDIRECT" => 1 | 2,
            "COUNTIF" or "SUMIF" or "AVERAGEIF" or "LARGE" or "SMALL" or "TRIMMEAN" => 2,
            "PERCENTILE" or "PERCENTILE.INC" or "PERCENTILE.EXC" or "QUARTILE" or "QUARTILE.INC" or "QUARTILE.EXC" => 2,
            "PERCENTRANK" or "PERCENTRANK.INC" => 2 | 4,
            "RANK" or "RANK.EQ" or "RANK.AVG" => 1 | 4,
            "STANDARDIZE" => 7,
            "T.TEST" or "TTEST" => 4 | 8,
            "Z.TEST" or "ZTEST" => 2 | 4,
            "PERCENTRANK.EXC" => 2 | 4,
            "PROB" => 4 | 8,
            "SERIESSUM" => 1 | 2 | 4,
            "MUNIT" => 1,
            "LINEST" or "LOGEST" => 4 | 8,
            "TREND" or "GROWTH" => 8,
            "NETWORKDAYS" or "WORKDAY" => 1 | 2,
            "NETWORKDAYS.INTL" or "WORKDAY.INTL" => 1 | 2 | 4,
            "NPV" or "XNPV" or "FVSCHEDULE" => 1,
            "IRR" => 2,
            "MIRR" => 2 | 4,
            "XIRR" => 4,
            "XMATCH" => 1 | 4 | 8,
            "SUBTOTAL" or "ERROR.TYPE" => 1,
            "AGGREGATE" => 1 | 2,
            "DAVERAGE" or "DCOUNT" or "DCOUNTA" or "DGET" or "DMAX" or "DMIN" or "DPRODUCT" or "DSTDEV" or "DSTDEVP" or "DSUM" or "DVAR" or "DVARP" => 2,
            _ => 0,
        };
    }

    /// <summary>The functions made by F1, F2, Each and Is: every argument of theirs is one value.</summary>
    static readonly HashSet<Fn> ofSingleValues = [];

    static Fn OfSingleValues(Fn fn)
    {
        ofSingleValues.Add(fn);
        return fn;
    }

    /// <summary>Whether the function gives one value when each of its arguments is one value (Shape.OneValue).</summary>
    internal static bool IsOfSingleValues(FunctionDef def) => ofSingleValues.Contains(def.Call);

    /// <summary>
    /// The arguments (BitOf) for each value of which a function gives an answer that turns on nothing else, neither on
    /// where the value stands nor on when it is asked. 0 for none, and for the former ToolPak's, which refuse a range.
    /// </summary>
    internal static int AnswersForEach(FunctionDef def) =>
        def.Volatile || def.AtRunTime || ofToolPak.Contains(def.Call) ? 0 :
        IsOfSingleValues(def) || def.Name is "IF" or "IFS" or "IFERROR" or "IFNA" or "CHOOSE" or "SWITCH" or "NOT" ? -1 : def.Spreads ? def.OfEach : 0;

    /// <summary>The totals: each reads every value of the ranges it is given and answers with one.</summary>
    static readonly string[] totals =
        ["SUM", "AVERAGE", "COUNT", "COUNTA", "MAX", "MIN", "PRODUCT", "MEDIAN", "STDEV", "STDEV.S", "STDEV.P", "STDEVP", "VAR", "VAR.S", "VAR.P", "VARP", "AND", "OR"];

    static readonly HashSet<string> readsWhole =
        [.. totals, "ARRAYTOTEXT", "CONCAT", "MODE", "MODE.SNGL", "GEOMEAN", "HARMEAN", "SUMSQ", "DEVSQ", "AVEDEV", "SKEW", "SKEW.P", "KURT",
         "AVERAGEA", "MAXA", "MINA", "STDEVA", "STDEVPA", "VARA", "VARPA", "COUNTBLANK", "ROWS", "COLUMNS"];

    /// <summary>Whether a function reads the whole of every range it is given and has no place that takes one value.</summary>
    public static bool ReadsWhole(FunctionDef def) => readsWhole.Contains(def.Name);

    /// <summary>The functions inside which an ordinary formula, too, works with whole ranges (Reading.Arrays).</summary>
    const string TakeArrays =
        "SUMPRODUCT SUMXMY2 SUMX2MY2 SUMX2PY2 MDETERM MINVERSE MMULT AGGREGATE CORREL PEARSON COVAR COVARIANCE.P COVARIANCE.S FORECAST FORECAST.LINEAR " +
        "FREQUENCY GROWTH TREND LINEST LOGEST INTERCEPT SLOPE RSQ STEYX MODE MODE.SNGL MODE.MULT PROB T.TEST TTEST F.TEST FTEST CHISQ.TEST CHITEST " +
        "COLUMNS ROWS LOOKUP XMATCH XLOOKUP INDEX SORT SORTBY UNIQUE FILTER TAKE DROP EXPAND HSTACK VSTACK TOCOL TOROW WRAPROWS WRAPCOLS CHOOSEROWS CHOOSECOLS " +
        "IRR MIRR ARRAYTOTEXT ISREF MAP REDUCE SCAN BYROW BYCOL GROUPBY";

    /// <summary>
    /// The functions of which an ordinary formula reads everything at its own row or column wherever they stand, inside
    /// SUMPRODUCT too (Reading.Row): =SUMPRODUCT(IF(A1:A10>5,B1:B10)) tests one cell. A range that stands alone where
    /// such a function hands a value on, or searches a table, is still the whole range.
    /// </summary>
    const string TakeRow =
        "IF IFS CHOOSE SWITCH IFERROR IFNA VLOOKUP HLOOKUP SEQUENCE RANDARRAY MAKEARRAY MUNIT TRANSPOSE TEXTSPLIT REGEXEXTRACT";

    /// <summary>The functions of which it so reads the arguments of one value (FunctionDef.AtRow).</summary>
    const string OnesAtRow =
        TakeRow + " INDEX XLOOKUP SORT SORTBY UNIQUE TAKE DROP EXPAND TOCOL TOROW WRAPROWS WRAPCOLS CHOOSEROWS CHOOSECOLS TREND GROWTH LINEST LOGEST";

    /// <summary>
    /// How an ordinary formula reads what stands inside each function (Reading), as Excel for Mac 16.118 answered in
    /// December 2026 (Tests/excel-lists.txt). In =SUM(A1:A10*2), entered as an ordinary formula, Excel multiplies one
    /// cell, the one in the formula's row; in =SUMPRODUCT(SUM(A1:A10*2)) all ten; and in =SUMPRODUCT(SUM(LEN(A1:A10)))
    /// it takes the length of one. Inside the functions of TakeArrays Excel works with whole ranges. Of the few that
    /// make a reference as they are worked out, or whose answers in Excel could not be used, the reading stays Unknown.
    /// </summary>
    static void MarkReadings()
    {
        foreach (var def in table.Values)
        {
            def.Ones = ArgumentsOfOneValue(def);
            def.Reads = def.Ones == -1 || def.Name is "NOT" or "N" or "T" ? Reading.Single
                : def.Name is "OFFSET" or "INDIRECT" or "PIVOTBY" or "CELL" || def.Name.StartsWith("FORECAST.ETS", StringComparison.Ordinal) ? Reading.Unknown
                : Reading.Whole;
        }
        foreach (string name in TakeArrays.Split(' ')) table[name].Reads = Reading.Arrays;
        foreach (string name in TakeRow.Split(' ')) table[name].Reads = Reading.Row;
        foreach (string name in OnesAtRow.Split(' ')) table[name].AtRow = true;
        foreach (string name in "IF IFS CHOOSE SWITCH IFERROR IFNA TRANSPOSE CHOOSEROWS CHOOSECOLS".Split(' ')) table[name].FromTop = Zone.Value;
        table["VLOOKUP"].FromTop = table["HLOOKUP"].FromTop = Zone.Top;
    }

    /// <summary>How a function that stands in a place read so has its own arguments read, in an ordinary formula (see Zone).</summary>
    internal static Zone Inside(Reading reads, Zone outer) => reads switch
    {
        Reading.Arrays => Zone.Arrays,
        Reading.Row => Zone.Value,
        Reading.Single => outer == Zone.Shallow ? Zone.Value : outer,
        Reading.Whole => outer switch { Zone.Arrays => Zone.Shallow, Zone.Unknown => outer, _ => Zone.Value },
        _ => Zone.Unknown,
    };

    /// <summary>The same for the arguments of which the function takes one value.</summary>
    internal static Zone InsideOne(FunctionDef def, Zone outer) =>
        def.AtRow ? outer is Zone.Top or Zone.Row ? (Zone)Math.Min((byte)outer, (byte)def.FromTop) : Zone.Value : def.Reads == Reading.Unknown && outer == Zone.Shallow ? Zone.Arrays : Inside(Reading.Single, outer);

    /// <summary>Whether a function takes one value of the argument with this number, the first being 0.</summary>
    internal static bool TakesOne(FunctionDef def, int argument) => def.Ones == -1 || argument < 31 && (def.Ones >> argument & 1) != 0;

    /// <summary>
    /// Whether an ordinary formula too hands the function a range there as it is, though it takes one value: the functions of the former
    /// Analysis ToolPak and the database functions refuse it, and MATCH has the type in its first cell. A file needs the @ that is typed before one.
    /// </summary>
    internal static bool HasRange(FunctionDef def, int argument) =>
        def.HandsOn || def.Name == "MATCH" && argument == 2 || IsOfDatabase(def) && argument == 1;

    /// <summary>The same for the argument with this number, the first being 0.</summary>
    internal static Zone Inside(FunctionDef def, int argument, Zone outer) =>
        TakesOne(def, argument) ? InsideOne(def, outer) : Inside(def.Reads, outer);

    /// <summary>Stands in for anything the engine does not read or calculate.</summary>
    public static readonly FunctionDef NotCalculated = new("#UNSUPPORTED!", 0, Any, (_, _) => Value.Err(ErrorCode.Unsupported));

    static FunctionTable()
    {
        RegisterMath();
        RegisterLogic();
        RegisterStatistics();
        RegisterLookup();
        RegisterArrays();
        RegisterText();
        RegisterDates();
        RegisterDistributions();
        RegisterMoreDistributions();
        RegisterHypothesisTests();
        RegisterMoreStatistics();
        RegisterMatrices();
        RegisterMoreMaths();
        RegisterMoreDates();
        RegisterMoreText();
        RegisterShaping();
        RegisterFinancial();
        RegisterEngineering();
        RegisterDatabase();
        RegisterNumberText();
        RegisterSubtotal();
        RegisterCellFacts();
        RegisterLambda();
        RegisterGrouping();
        RegisterRegex();
        RegisterXml();
        RegisterEts();
        foreach (string name in FunctionPlaces.Passing) table[name].PassesFunctions = true;
        foreach (string name in (string[])["IF", "CHOOSE", "INDEX", "OFFSET", "INDIRECT", "TRIMRANGE", "HYPERLINK"]) table[name].GivesOne = true;
        MarkToolPak();
        MarkErrorOrder();
        MarkChecked();
        MarkInexact();
        MarkWays();
        MarkReadings();
        MarkLists();
        MarkErrors();
        WholeColumns.Mark(name => table[name]);
        MarkCareful();
    }

    public static FunctionDef? Find(ReadOnlySpan<char> name) =>
        table.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out var def) ? def : null;

    /// <summary>The names of all functions.</summary>
    public static IEnumerable<(string Name, bool Checked)> All
    {
        get
        {
            foreach (var pair in table.OrderBy(p => p.Key, StringComparer.Ordinal)) yield return (pair.Key, pair.Value.Checked);
        }
    }

    /// <summary>Several names separated by a bar are the same function: STDEV.S|STDEV.</summary>
    static FunctionDef Reg(string names, int min, int max, Fn fn)
    {
        FunctionDef? first = null;
        ulong likeness = EvalContext.Fold(0, names.Split('|')[0]);
        foreach (string name in names.Split('|'))
        {
            var def = new FunctionDef(name, min, max, fn) { Likeness = likeness };
            table[name] = def;
            first ??= def;
        }
        return first!;
    }

    static void Volatile(string names)
    {
        foreach (string name in names.Split(' ')) table[name].Volatile = true;
    }

    static void AtRunTime(string names)
    {
        foreach (string name in names.Split(' ')) table[name].AtRunTime = true;
    }

    /// <summary>The answer would depend on a region's rules for reading text as a number: not calculated, for viewing only.</summary>
    static readonly Value NotCalculatedHere = Value.Err(ErrorCode.Unsupported);
    static readonly Value VALUE = Value.Err(ErrorCode.Value), NUM = Value.Err(ErrorCode.Num), DIV0 = Value.Err(ErrorCode.Div0), NA = Value.Err(ErrorCode.NA), REF = Value.Err(ErrorCode.Ref);

    // ---- reading arguments ----

    const string SeveralForOne = "several values where a function takes one";

    /// <summary>
    /// What stands in an argument of which the function takes one value: that value, or a list of them. Of a range an
    /// ordinary formula reads there the cell in its own row or column, unless the function stands where it works with
    /// whole ranges (InsideOne).
    /// </summary>
    static Value Listed(EvalContext ctx, Node arg)
    {
        if (!ctx.Ordinary) return arg.Eval(ctx);
        Zone inside = ctx.Zone;
        ctx.Zone = ctx.OnesZone;
        Value v = ctx.OneOf(arg);
        ctx.Zone = inside;
        return v;
    }

    /// <summary>The same for an argument that ends the top of a formula: a range that a function hands on stays a range (Zone).</summary>
    static Value ListedInside(EvalContext ctx, Node arg)
    {
        Zone inside = ctx.Zone;
        if (ctx.Ordinary) ctx.Zone = Zone.Value;
        Value v = ctx.OneOf(arg);
        ctx.Zone = inside;
        return v;
    }

    /// <summary>
    /// One value from an argument of which the function takes one value. Lists have been taken apart before the function
    /// is called (ForEach); of several values that come here all the same the formula is not calculated.
    /// </summary>
    static Value One(EvalContext ctx, Node arg)
    {
        Value v = Listed(ctx, arg);
        return v.Kind < ValueKind.Range ? v : Lone(ctx, v, SeveralForOne);
    }

    /// <summary>
    /// One value for the places where Excel makes something else of a list than of the value, be it a list of one: OFFSET and INDIRECT give a list
    /// of references, of which hardly a function reads the cells (SUMPRODUCT(OFFSET(A1,ROW()-1,0)) is 0, and with ABS round the OFFSET #VALUE!),
    /// TRIMRANGE(A1:C5,{3}) is #VALUE!, and TEXTSPLIT keeps the first of its texts. What comes of a list there is for viewing only.
    /// <paramref name="refers"/>: for OFFSET or INDIRECT.
    /// </summary>
    static Value OneItself(EvalContext ctx, Node arg, bool refers = false)
    {
        Value v = Listed(ctx, arg);
        if (refers && EvalContext.Several(v)) ctx.SeveralReferences = true;
        if (v.Kind == ValueKind.Array) ctx.TaintedByFunction = true;
        return v.Kind < ValueKind.Range ? v : Lone(ctx, v, SeveralForOne);
    }

    /// <summary>The same for a number, with what it is where nothing is given. False with the error to give back.</summary>
    static bool NumberItself(EvalContext ctx, FuncNode call, int index, double otherwise, out double x, out Value error)
    {
        x = otherwise;
        error = default;
        if (index >= call.Args.Length || call.Args[index] is MissingNode) return true;
        Value v = OneItself(ctx, call.Args[index], refers: call.Def.Name == "OFFSET");
        if (!v.IsError && v.TryNumber(out x)) return true;
        error = v.IsError ? v : Value.NotANumber(v);
        return false;
    }

    /// <summary>
    /// The cells of an argument that has to be a reference: one written out, or one that a function gave back (OFFSET,
    /// INDEX, IF, a name whose formula is one of these). False with the answer in <paramref name="otherwise"/>: nothing
    /// yet where cells wait; the error the argument is; else #VALUE!.
    /// </summary>
    static bool Cells(EvalContext ctx, Node arg, out RangeArea area, out Value otherwise)
    {
        otherwise = default;
        if (ctx.AreaOf(arg, out area, out Value v)) return true;
        otherwise = ctx.Blocked ? Value.Empty : v.IsError ? v : VALUE;
        return false;
    }

    /// <summary>The value itself, the only cell of a range or the only element of an array. Of several the formula is not calculated.</summary>
    static Value Lone(EvalContext ctx, in Value v, string why)
    {
        if (v.Kind == ValueKind.Array)
        {
            var array = v.AsArray;
            if (array.Count == 1) return array.Get(0);
            return array.Count == 0 ? Value.Empty : ctx.Decline(why);
        }
        if (v.Kind != ValueKind.Range) return v;
        var area = v.AsRange.Area;
        return area.IsSingleCell ? ctx.ReadCell(area.Sheet, area.Row0, area.Col0) : ctx.Decline(why);
    }

    /// <summary>An argument that must be one number. False with the error to give back.</summary>
    static bool Num(EvalContext ctx, Node arg, out double x, out Value error)
    {
        Value v = One(ctx, arg);
        if (v.IsError) { x = 0; error = v; return false; }
        if (v.TryNumber(out x)) { error = default; return true; }
        error = Value.NotANumber(v);
        return false;
    }

    static bool Num(EvalContext ctx, FuncNode call, int index, double otherwise, out double x, out Value error)
    {
        if (index >= call.Args.Length || call.Args[index] is MissingNode) { x = otherwise; error = default; return true; }
        return Num(ctx, call.Args[index], out x, out error);
    }

    static bool Truth(in Value v, out bool truth)
    {
        switch (v.Kind)
        {
            case ValueKind.Boolean: case ValueKind.Number: truth = v.Number != 0; return true;
            case ValueKind.Empty: truth = false; return true;
            case ValueKind.Text:
                if (v.Text.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) { truth = true; return true; }
                if (v.Text.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) { truth = false; return true; }
                break;
        }
        truth = false;
        return false;
    }

    static Value On(in Value a, Func<double, Value> f) => a.IsError ? a : a.TryNumber(out double x) ? f(x) : Value.NotANumber(a);

    static Value OnToolPak(in Value a, Func<double, Value> f) => a.IsBoolean ? VALUE : On(a, f);

    /// <summary>
    /// Which error a call shows when several of its arguments hold one, as measured in Excel 365: one written into the
    /// call before one found in cells, unless the error of some argument comes before every other. Looked at only when
    /// the function has given an error.
    /// </summary>
    static void MarkErrorOrder()
    {
        InErrorOrder("WRAPROWS WRAPCOLS SORT SORTBY XIRR LOOKUP ARRAYTOTEXT HLOOKUP VLOOKUP", [0]);
        InErrorOrder("MATCH", [0], numbers: ~1);
        InErrorOrder("TEXTSPLIT", [0, 1]);
        InErrorOrder("XLOOKUP", [], numbers: 1 << 4 | 1 << 5, notFound: 3);
        InErrorOrder("XMATCH", [], numbers: 1 << 2 | 1 << 3);
        InErrorOrder("TEXTJOIN", [1]);
        InErrorOrder("AGGREGATE SUMPRODUCT SUMXMY2 SUMX2MY2 SUMX2PY2 XNPV", [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
        InErrorOrder("TEXTAFTER TEXTBEFORE", [0, 1, 2, 3, 4], notFound: 5);
        InErrorOrder("TAKE DROP INDEX MIRR", [1, 2, 3, 0], numbers: ~1);
        InErrorOrder("EXPAND", [0, 1, 2], numbers: ~1);
        InErrorOrder("SERIESSUM", [0, 1, 2, 3], numbers: ~0);
        InErrorOrder("GROUPBY PIVOTBY", [], numbers: ~7);
        InErrorOrder("TOCOL TOROW LARGE SMALL PERCENTILE PERCENTILE.EXC PERCENTILE.INC PERCENTRANK PERCENTRANK.EXC PERCENTRANK.INC QUARTILE QUARTILE.EXC QUARTILE.INC TRIMMEAN", [], numbers: ~1);
        InErrorOrder("TREND GROWTH LINEST LOGEST PERCENTOF AVERAGEA MAXA MINA STDEVA STDEVPA VARA VARPA", [], numbers: ~0);
        InErrorOrder("CONCAT MODE.MULT TRIMRANGE DAVERAGE DCOUNT DCOUNTA DGET DMAX DMIN DPRODUCT DSTDEV DSTDEVP DSUM DVAR DVARP", []);
    }

    /// <summary>
    /// <paramref name="first"/> are the arguments whose error comes before every other, in this order;
    /// <paramref name="numbers"/> has a bit for each argument where text that is no number is an error too. An error
    /// that is only what to give when nothing is found (<paramref name="notFound"/>) hides none:
    /// =XLOOKUP(2.5,{1,2,3},{4,5,6},#N/A,1,3) is #VALUE!, for there is no search of the kind 3.
    /// </summary>
    static void InErrorOrder(string names, int[] first, int numbers = 0, int notFound = -1)
    {
        foreach (string name in names.Split(' '))
        {
            var def = table[name];
            Fn inner = def.Call, ordered = (ctx, call) =>
            {
                Value result = inner(ctx, call);
                if (!result.IsError || ctx.Blocked || result.Error is ErrorCode.Unsupported or ErrorCode.Circular || call.Args.Length < 2) return result;
                // The arguments are worked out again. What was chosen in them has been looked at the first time (Weighing.cs).
                var here = ctx.Here();
                ctx.Comparing = false;
                result = FirstError(ctx, call, result);
                ctx.BackTo(here);
                return result;
            };
            if (ofSingleValues.Contains(inner)) ofSingleValues.Add(ordered);
            table[name] = def.With(ordered);
        }

        Value FirstError(EvalContext ctx, FuncNode call, Value result)
        {
            foreach (int i in first)
                if (i < call.Args.Length && Failed(ctx, call, i, (numbers >> Math.Min(i, 30) & 1) != 0, out Value error)) return error;
            for (int i = 0; i < call.Args.Length; i++)
                if (i != notFound && call.Args[i] is not (CellRefNode or AreaRefNode) && Failed(ctx, call, i, (numbers >> Math.Min(i, 30) & 1) != 0, out Value error)) return error;
            return result;
        }

        // The argument is read as the function read it (Zone).
        static bool Failed(EvalContext ctx, FuncNode call, int i, bool number, out Value error)
        {
            error = default;
            if (call.Args[i] is MissingNode) return false;
            Zone inside = ctx.Zone;
            if (ctx.Ordinary) ctx.Zone = Inside(call.Def, i, ctx.OuterZone);
            Value v = call.Args[i].Eval(ctx);
            ctx.Zone = inside;
            if (ctx.Blocked || v.IsFunction) return false;
            if (!v.IsError && !(number && v.IsText && !v.TryNumber(out _))) return false;
            error = v.IsError ? v : Value.NotANumber(v);
            return true;
        }
    }

    /// <summary>
    /// The two numbers are read in their order, and the first that is none is the answer. An error written into the
    /// call (<paramref name="secondStated"/>: the second argument is no reference) comes before both.
    /// </summary>
    static Value On(in Value a, in Value b, Func<double, double, Value> f, bool secondStated = true, bool toolPak = false)
    {
        if (a.IsError) return a;
        if (toolPak && a.IsBoolean) return VALUE;
        if (b.IsError && secondStated) return b;
        if (!a.TryNumber(out double x)) return Value.NotANumber(a);
        if (b.IsError) return b;
        if (toolPak && b.IsBoolean) return VALUE;
        return b.TryNumber(out double y) ? f(x, y) : Value.NotANumber(b);
    }

    /// <summary>
    /// A function of one number. Given a range or an array it answers for each element. One of the former Analysis
    /// ToolPak (<paramref name="toolPak"/>) refuses a logical value.
    /// </summary>
    static Fn F1(Func<double, Value> f, bool toolPak = false) => OfSingleValues((ctx, call) =>
    {
        Value a = ctx.OneOf(call.Args[0]);
        return a.Kind < ValueKind.Range ? ctx.Shifted(call.Def, toolPak ? OnToolPak(a, f) : On(a, f), a)
            : UnaryArray(ctx, call, f, toolPak, a);
    });

    // Only the array paths need delegates that capture the arguments of this call.
    static Value UnaryArray(EvalContext ctx, FuncNode call, Func<double, Value> f, bool toolPak, in Value a)
    {
        if (toolPak) return ctx.Map(a, v => ctx.Shifted(call.Def, OnToolPak(v, f), v));
        return ctx.Map(a, v => ctx.Shifted(call.Def, On(v, f), v));
    }

    /// <summary>A function of two numbers; the second may be left off where a default is given. Left empty between commas it is 0.</summary>
    static Fn F2(Func<double, double, Value> f, double? second = null, bool toolPak = false) => F2(_ => f, second, toolPak);

    /// <summary>As F2, for a function that asks the context for something (a random number).</summary>
    static Fn F2(Func<EvalContext, Func<double, double, Value>> of, double? second = null, bool toolPak = false) => OfSingleValues((ctx, call) =>
    {
        var f = of(ctx);
        Value a = ctx.OneOf(call.Args[0]);
        Value b = call.Args.Length < 2 ? Value.Num(second ?? 0) : call.Args[1] is MissingNode ? Value.Num(0) : ctx.OneOf(call.Args[1]);
        bool stated = call.Args.Length < 2 || call.Args[1] is not (CellRefNode or AreaRefNode);
        return a.Kind < ValueKind.Range && b.Kind < ValueKind.Range ? ctx.Shifted(call.Def, On(a, b, f, stated, toolPak), a, b)
            : BinaryArray(ctx, call, f, toolPak, a, b);
    });

    static Value BinaryArray(EvalContext ctx, FuncNode call, Func<double, double, Value> f, bool toolPak, in Value a, in Value b) =>
        ctx.Map2(a, b, (x, y) => ctx.Shifted(call.Def, On(x, y, f, secondStated: false, toolPak), x, y));

    static Value Real(double x) => Value.Result(x);

    /// <summary>
    /// The answer of a function that adds. In the second look at a saved result that differs, what Excel's way of adding makes of the
    /// numbers instead, or a step that way beyond it (Calculator.WithinRounding). <paramref name="size"/>: that of the numbers.
    /// </summary>
    static Value Give(EvalContext ctx, in Added answer, double excel, double plain, long by = 1, double size = 0)
    {
        if (ctx.SumsAs != 0)
        {
            if (answer.Lost) ctx.Lost = true;
            double other = (ctx.PlainSums ? plain : excel) / by;
            return Real(ctx.SumsAs == 1 ? other : answer.Value + ctx.SumsAs * (other - answer.Value));
        }
        if (answer.Unsure) Value.Unsure++;
        return Real(ctx.Met(answer.Value, excel / by, size));
    }

    /// <summary>The total or the mean of numbers that Excel adds up as they stand, without its 0 for what is next to nothing.</summary>
    static Value PlainTotal(EvalContext ctx, double[] numbers, bool mean = false)
    {
        Running r = default;
        foreach (double x in numbers) r.Add(x);
        if (ctx.SumsAs == 0 && (mean ? Added.QuickMean(r.Sum, r.Low, r.Off, r.Count, r.Size, out double total) : Added.Quick(r, out total)))
            return Real(ctx.Met(total, mean ? r.Sum / r.Count : r.Sum, r.Size));
        long by = mean ? numbers.Length : 1;
        return Give(ctx, Added.Of(tally => { foreach (double x in numbers) tally.Number(x); }, r.Sum, by, ctx.SumsAs != 0), r.Sum, r.Sum, by, r.Size);
    }

    /// <summary>The total of the real or the imaginary parts of some complex numbers. Excel adds them as they stand.</summary>
    static double PartTotal(double[] parts)
    {
        Running r = default;
        foreach (double x in parts) r.Add(x);
        if (Added.Quick(r, out double total)) return total;
        Added answer = Added.Of(tally => { foreach (double x in parts) tally.Number(x); }, r.Sum);
        if (answer.Unsure) Value.Unsure++;
        return answer.Value;
    }

    /// <summary>The total or the mean of the numbers of a call that have just been read (Total), from <paramref name="start"/> on.</summary>
    static Value TotalOf(EvalContext ctx, FuncNode call, in Agg agg, bool mean, in EvalContext.Mark start)
    {
        if (Quick(ctx, agg, mean, out Value answer)) return answer;
        long terms = ctx.Terms;
        ctx.BackTo(start);          // and so were the choices in them
        var numbers = Numbers(ctx, call, out _)!;
        ctx.Terms = terms;          // they were noted when they were read first
        return Give(ctx, numbers.InFull(mean, ctx.SumsAs != 0), agg.ByExcel, agg.Sum, mean ? agg.Count : 1, agg.Size);
    }

    static bool Quick(EvalContext ctx, in Agg agg, bool mean, out Value answer)
    {
        double total = 0;
        bool sure = ctx.SumsAs == 0 && (mean ? Added.QuickMean(agg.Sum, agg.Low, agg.Off, agg.Count, agg.Size, out total) : Added.Quick(agg.Sum, agg.Low, agg.Off, 0, agg.Count, agg.Size, out total));
        answer = sure ? Real(ctx.Met(total, mean ? agg.ByExcel / agg.Count : agg.ByExcel, agg.Size)) : default;
        return sure;
    }

    /// <summary>
    /// Numbers multiplied one after another. The product so far is carried as a number and a power of two, so that it does not leave the
    /// range of a double before the last one is in: 1E-200, 1E-200 and 1E300 make 1E-100.
    /// </summary>
    static double ProductOf(ReadOnlySpan<double> numbers, EvalContext? ctx = null)
    {
        const double large = 3.2733906078961419E150, small = 1 / large;     // 2^500
        double product = 1;
        long power = 0;
        foreach (double x in numbers)
        {
            if (x == 0) return 0;
            double by = x;
            if (Math.Abs(by) is > large or < small) { int e = Math.ILogB(by); by = Math.ScaleB(by, -e); power += e; }
            // PRODUCT is subject to the same per-factor rounding as *.
            // Retain the scaled calculation, substituting only in a replay.
            double next = product * by;
            product = ctx == null ? next : ctx.ProductView(product, by, next);
            if (Math.Abs(product) is > large or < small) { int e = Math.ILogB(product); product = Math.ScaleB(product, -e); power += e; }
        }
        return Value.Scaled(product, power);
    }

    /// <summary>The same of numbers that are at hand.</summary>
    static Value TotalOf(EvalContext ctx, RangeStats s, bool mean)
    {
        ref readonly Agg agg = ref s.A;
        return Quick(ctx, agg, mean, out Value answer) ? answer : Give(ctx, s.InFull(mean, ctx.SumsAs != 0), agg.ByExcel, agg.Sum, mean ? agg.Count : 1, agg.Size);
    }

    /// <summary>
    /// Reads every argument by the rule for totals. A range or array counts its numbers only; a value written into the
    /// formula counts if it can be read as a number, and is an error if it cannot. Such an error comes before those in
    /// ranges and arrays: =SUM(A1:A3,1/0) is #DIV/0! whatever A1:A3 holds. False when cells must be calculated first, in
    /// which case the result is thrown away.
    /// </summary>
    static bool Total(EvalContext ctx, FuncNode call, ref Agg agg, DoubleList? numbers = null, int from = 0, bool counting = false, bool numbersOnly = false)
    {
        var args = call.Args;
        var stated = ErrorCode.None;
        for (int i = from; i < args.Length; i++)
        {
            if (ctx.AreaOf(args[i], out var area, out Value v))
            {
                if (ctx.Blocked || !ctx.Enter(ref area)) return false;
                // The kept answer serves where the range is the first thing added. After other numbers the range is
                // read afresh, so that every number is added in turn, as Excel adds them.
                if (numbers == null && agg.Count == 0) agg.Merge(ctx.Stats(call, i, area).A);
                else Scanner.Scan(area, ref agg, numbers);
                continue;
            }
            if (ctx.Blocked) return false;
            switch (v.Kind)
            {
                case ValueKind.Number: case ValueKind.Boolean: agg.Add(v.Number); numbers?.Add(v.Number); break;
                case ValueKind.Empty: agg.Add(0); numbers?.Add(0); break;
                case ValueKind.Text:
                    if (Value.TryReadNumber(v.Text, out double parsed)) { agg.Add(parsed); numbers?.Add(parsed); }
                    else if (!counting) { var none = Value.NotANumber(v).Error; if (stated == ErrorCode.None) stated = none; }
                    else
                    {
                        // COUNT counts a text written into the formula when Excel can read it as a number. Whether it
                        // can read this one depends on where Excel runs ("1,5"): NotANumber says so, and counts the doubt.
                        if (numbersOnly) Value.NotANumber(v);
                        agg.Filled++;
                    }
                    break;
                case ValueKind.Error: if (stated == ErrorCode.None) stated = v.Error; agg.Filled++; break;
                case ValueKind.Array: Scanner.Scan(v.AsArray, ref agg, numbers); break;
            }
        }
        if (stated != ErrorCode.None) agg.Error = stated;
        if (agg.Tainted) ctx.TaintedByInput = true;
        ctx.NoteRead(agg);
        return true;
    }

    /// <summary>Which error is the answer when several arguments of a list hold one.</summary>
    enum Errors : byte
    {
        /// <summary>One written into the call comes before those in cells and arrays: most functions.</summary>
        StatedFirst,
        /// <summary>As the arguments stand: GCD and LCM.</summary>
        AsTheyStand,
        /// <summary>Those of single cells and those written into the call as they stand, then those of ranges and arrays, and last text that is no number: MODE.</summary>
        RangesLast,
    }

    /// <summary>
    /// The numbers of the arguments from <paramref name="from"/> on, with what is known about them. One large range
    /// gives the kept answer for that range; anything else is gathered afresh. Null with the value to give back when
    /// there is an error or cells must be calculated first.
    /// </summary>
    static RangeStats? Numbers(EvalContext ctx, FuncNode call, out Value early, int from = 0, int count = Any, Errors order = Errors.StatedFirst)
    {
        var args = call.Args;
        int to = Math.Min(args.Length, from + count);
        early = Value.Empty;
        // An argument that stands alone is looked at here, and only here.
        RangeArea area = default;
        Value v = default;
        bool alone = to - from == 1;
        var once = alone ? args[from] as OnceNode : null;
        if (once?.Stats is { } known)
        {
            once.Noted(ctx);
            ctx.NoteRead(known.A);
            return known;
        }
        bool cells = alone && ctx.AreaOf(args[from], out area, out v);
        if (ctx.Blocked) return null;
        if (cells)
        {
            if (!ctx.Enter(ref area)) return null;
            var kept = ctx.Stats(call, from, area);
            if (kept.A.Error != ErrorCode.None) { early = Value.Err(kept.A.Error); return null; }
            ctx.NoteRead(kept.A);
            return kept;
        }
        var agg = Agg.New();
        var list = new DoubleList();
        ErrorCode stated = ErrorCode.None, texts = ErrorCode.None;
        void Note(ErrorCode error)
        {
            if (order == Errors.AsTheyStand) agg.NoteError(error);
            else if (stated == ErrorCode.None) stated = error;
        }
        for (int i = from; i < to; i++)
        {
            if (!alone && ctx.AreaOf(args[i], out area, out v))
            {
                if (ctx.Blocked || !ctx.Enter(ref area)) return null;
                if (order == Errors.RangesLast && area.IsSingleCell)
                {
                    var before = agg.Error;
                    agg.Error = ErrorCode.None;
                    Scanner.Scan(area, ref agg, list);
                    if (agg.Error != ErrorCode.None) Note(agg.Error);
                    agg.Error = before;
                }
                else Scanner.Scan(area, ref agg, list);
                continue;
            }
            if (ctx.Blocked) return null;
            switch (v.Kind)
            {
                case ValueKind.Number: case ValueKind.Boolean: agg.Add(v.Number); list.Add(v.Number); break;
                case ValueKind.Empty: agg.Add(0); list.Add(0); break;
                case ValueKind.Text:
                    if (Value.TryReadNumber(v.Text, out double parsed)) { agg.Add(parsed); list.Add(parsed); }
                    else if (order != Errors.RangesLast) Note(Value.NotANumber(v).Error);
                    else if (texts == ErrorCode.None) texts = Value.NotANumber(v).Error;
                    break;
                case ValueKind.Error: Note(v.Error); break;
                case ValueKind.Array: Scanner.Scan(v.AsArray, ref agg, list); break;
            }
        }
        if (stated != ErrorCode.None) agg.Error = stated;
        else if (agg.Error == ErrorCode.None) agg.Error = texts;
        if (agg.Tainted) ctx.TaintedByInput = true;
        if (agg.Error != ErrorCode.None) { early = Value.Err(agg.Error); return null; }
        ctx.NoteRead(agg);
        var gathered = new RangeStats(list, agg);
        if (once != null) once.Stats = gathered;
        return gathered;
    }

    // ---- mathematics ----

    /// <summary>
    /// Rounding as Excel does it: on the number as its fifteen significant figures show it, halves away from zero.
    /// ROUND(2.675, 2) is 2.68, though the nearest double to 2.675 lies just below it.
    /// </summary>
    static Value Round(double x, double places, int mode)
    {
        // ROUND reads its digits with Excel's tolerance of whole numbers; ROUNDUP, ROUNDDOWN and TRUNC cut them off.
        double wanted = mode == 0 ? Value.Whole(places) : Math.Truncate(places);
        if (x == 0) return Value.Num(0);
        if (mode == 1 && wanted < -308) return NUM;
        x = Value.To15(x, out double alternative);
        Value result = RoundFigures(x, wanted, mode);
        if (alternative != 0)
        {
            Value other = RoundFigures(alternative, wanted, mode);
            if (result.Kind != other.Kind || result.Number != other.Number) Value.Unsure++;
        }
        return result;
    }

    internal static bool RoundsAway(double x, int places) =>
        Round(x, places, 0) is { Kind: ValueKind.Number, Number: 0 };

    static Value RoundFigures(double x, double wanted, int mode)
    {
        // Every one of the number's fifteen figures stands before that place: it is its own rounding (ROUND(2.15,400) is 2.15).
        if (wanted >= 16 - Math.Floor(Math.Log10(Math.Abs(x)))) return Value.Num(x);
        int digits = (int)Math.Max(-400, Math.Min(400, wanted));
        if (Math.Abs(x) >= 7e27 || Math.Abs(x) < 1e-27 || digits > 27 || digits < -27)
        {
            double scale = Math.Pow(10, digits), scaled = x * scale;
            // The place stands beyond every figure a number can have: nothing is left (ROUNDUP has answered #NUM! above).
            if (scale == 0) return Value.Num(0);
            if (digits > 0 && !(double.IsFinite(scale) && double.IsFinite(scaled))) return Value.Num(x);
            double r = mode switch { 0 => Math.Round(scaled, MidpointRounding.AwayFromZero), 1 => x < 0 ? Math.Floor(scaled) : Math.Ceiling(scaled), _ => Math.Truncate(scaled) };
            return Real(r / scale);
        }
        decimal d = (decimal)x;
        decimal result;
        if (digits >= 0)
            result = mode switch
            {
                0 => Math.Round(d, digits, MidpointRounding.AwayFromZero),
                1 => Math.Round(d, digits, MidpointRounding.ToPositiveInfinity) is var up && d < 0 ? Math.Round(d, digits, MidpointRounding.ToNegativeInfinity) : up,
                _ => Math.Round(d, digits, MidpointRounding.ToZero),
            };
        else
        {
            decimal unit = 1;
            for (int i = 0; i < -digits; i++) unit *= 10;
            decimal q = d / unit;
            q = mode switch { 0 => Math.Round(q, 0, MidpointRounding.AwayFromZero), 1 => d < 0 ? Math.Floor(q) : Math.Ceiling(q), _ => Math.Truncate(q) };
            result = q * unit;
        }
        return Value.Num((double)result);
    }

    /// <summary>
    /// CEILING and FLOOR and their kin: so many whole steps. Excel sees the quotient to fifteen figures before it
    /// rounds it: 1.5 / 0.1 is 15, though the division gives a hair less.
    /// </summary>
    static Value Steps(double x, double step, bool up)
    {
        double steps = Value.To15(x / step);
        // A part of a step that is less than any number: it is none to Excel, and in truth one step up or down.
        if (steps == 0 && x != 0) Value.Unsure++;
        return Real((up ? Math.Ceiling(steps) : Math.Floor(steps)) * step);
    }

    /// <summary>MROUND. Excel rounds a quotient up from a hair below one half (5E-15 below).</summary>
    static Value MRound(double x, double step)
    {
        if (step == 0 || x == 0) return Value.Num(0);
        if ((x > 0) != (step > 0)) return NUM;
        double q = x / step, k = Math.Floor(q);
        return Real((q - k >= 0.5 - 5e-15 ? k + 1 : k) * step);
    }

    /// <summary>MOD: the remainder with the divisor's sign, exact. Excel gives #NUM! where the quotient reaches 1,125,900,000,000.</summary>
    static Value Mod(double n, double d)
    {
        if (d == 0) return DIV0;
        if (Math.Abs(n / d) >= 1125900000000.0) return NUM;
        EvalContext.Now?.Divided(n);
        double r = n % d;
        if (r != 0 && (r < 0) != (d < 0)) r += d;
        // A hair less than the divisor, which no double is: 0 in Excel.
        return r == d ? Value.NotNothing(0) : Real(r);
    }

    /// <summary>n!, multiplied out in numbers of twice the figures and rounded once; over once it is beyond the largest number.</summary>
    static double Factorial(double n)
    {
        Wide r = 1;
        for (double i = 2; i <= n && double.IsFinite(r.Hi); i++) r *= i;
        return r.Value;
    }

    static double Gcd(double a, double b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }

    static void RegisterMath()
    {
        Reg("SUM", 1, Any, (ctx, call) =>
        {
            if (call.Args is [FuncNode { Def.Name: "IF" } choice] && call.Alone &&
                SumFilteredColumn(ctx, choice, out Value selected)) return selected;
            var agg = Agg.New();
            var start = ctx.Here();
            if (!Total(ctx, call, ref agg)) return Value.Empty;
            return agg.Error != ErrorCode.None ? Value.Err(agg.Error) : TotalOf(ctx, call, agg, mean: false, start);
        });
        Reg("PRODUCT", 1, Any, (ctx, call) =>
        {
            // An argument left empty between commas is no factor (SUM adds a 0 for it).
            if (Array.Exists(call.Args, arg => arg is MissingNode))
            {
                var there = Array.FindAll(call.Args, arg => arg is not MissingNode);
                if (there.Length == 0) return Value.Num(0);
                call = new FuncNode(call.Def, there);
            }
            var s = Numbers(ctx, call, out var early);
            if (s == null) return early;
            return s.Count == 0 ? Value.Num(0) : Real(ProductOf(s.Values, ctx));
        });
        Reg("SUMSQ", 1, Any, (ctx, call) =>
        {
            var s = Numbers(ctx, call, out var early);
            if (s == null) return early;
            Running r = default;
            foreach (double x in s.Values) r.AddProduct(x, x);
            if (ctx.SumsAs == 0 && Added.Quick(r, out double total)) return Real(ctx.Met(total, r.Sum, r.Size));
            var numbers = s.Values;
            return Give(ctx, Added.Of(tally => { foreach (double x in numbers) tally.Product(x, x); }, r.Sum, 1, ctx.SumsAs != 0), r.Sum, r.Sum, 1, r.Size);
        });
        Reg("ABS", 1, 1, F1(x => Value.Num(Math.Abs(x))));
        Reg("SQRT", 1, 1, F1(x => x < 0 ? NUM : Value.Num(Math.Sqrt(x))));
        Reg("EXP", 1, 1, F1(x => Value.NotNothing(Math.Exp(x))));
        Reg("LN", 1, 1, F1(x => x <= 0 ? NUM : Value.Num(Math.Log(x))));
        Reg("LOG10", 1, 1, F1(x => x <= 0 ? NUM : Value.Num(Math.Log10(x))));
        Reg("LOG", 1, 2, F2((x, b) => x <= 0 || b <= 0 ? NUM : b == 1 ? DIV0 : b == 10 ? Value.Num(Math.Log10(x)) : Real(Math.Log(x) / Math.Log(b)), 10));
        Reg("POWER", 2, 2, F2(BinaryNode.Power));
        Reg("MOD", 2, 2, F2(Mod));
        // Beyond fifteen digits, converting to decimal can change even
        // the units digit. Keep Excel's INT(4.1*100) = 410 below it.
        Reg("INT", 1, 1, F1(x => Value.Num(Math.Floor(Math.Abs(x) >= 1E15 ? x : Value.To15(x)))));
        Reg("SIGN", 1, 1, F1(x => Value.Num(Math.Sign(x))));
        Reg("PI", 0, 0, (_, _) => Value.Num(Math.PI));
        // Beyond 32,767 places Excel counts them wrong: ROUND(1234.5,1E+10) is 0 there.
        static Func<double, double, Value> Rounded(int mode) => (x, d) => Math.Abs(d) < 32768 ? Round(x, d, mode) : NotCalculatedHere;
        Reg("ROUND", 2, 2, F2(Rounded(0)));
        Reg("ROUNDUP", 2, 2, F2(Rounded(1)));
        Reg("ROUNDDOWN", 2, 2, F2(Rounded(2)));
        Reg("TRUNC", 1, 2, F2(Rounded(2), 0));
        Reg("CEILING", 2, 2, F2((x, s) => s == 0 ? Value.Num(0) : x > 0 && s < 0 ? NUM : Steps(x, s, true)));
        Reg("FLOOR", 2, 2, F2((x, s) => s == 0 ? (x == 0 ? Value.Num(0) : DIV0) : x > 0 && s < 0 ? NUM : Steps(x, s, false)));
        Reg("MROUND", 2, 2, F2(MRound, toolPak: true));
        Reg("EVEN", 1, 1, F1(x => Value.Num(Math.Sign(x) * Math.Ceiling(Math.Abs(x) / 2) * 2)));
        Reg("ODD", 1, 1, F1(x => { double up = Math.Ceiling(Math.Abs(x)); return Value.Num(x == 0 ? 1 : Math.Sign(x) * (up % 2 == 0 ? up + 1 : up)); }));      // 3 and the last figure is 5
        // Excel gives #NUM! for sine, cosine and tangent from 2^27 on.
        Reg("SIN", 1, 1, F1(x => Math.Abs(x) >= 134217728 ? NUM : Value.Num(Math.Sin(x))));
        Reg("COS", 1, 1, F1(x => Math.Abs(x) >= 134217728 ? NUM : Value.Num(Math.Cos(x))));
        Reg("TAN", 1, 1, F1(x => Math.Abs(x) >= 134217728 ? NUM : Real(Math.Tan(x))));
        Reg("ASIN", 1, 1, F1(x => Math.Abs(x) > 1 ? NUM : Value.Num(Math.Asin(x))));
        Reg("ACOS", 1, 1, F1(x => Math.Abs(x) > 1 ? NUM : Value.Num(Math.Acos(x))));
        Reg("ATAN", 1, 1, F1(x => Value.Num(Math.Atan(x))));
        Reg("ATAN2", 2, 2, F2((x, y) => x == 0 && y == 0 ? DIV0 : Value.Result(Value.Kept(Math.Atan2(y, x), y))));
        // #NUM! from where e to that power is too large to hold, though the answer itself would still fit.
        Reg("SINH", 1, 1, F1(x => Math.Abs(x) > 709.782712893384 ? NUM : Real(Math.Sinh(x))));
        Reg("COSH", 1, 1, F1(x => Math.Abs(x) > 709.782712893384 ? NUM : Real(Math.Cosh(x))));
        Reg("TANH", 1, 1, F1(x => Value.Num(Math.Tanh(x))));
        Reg("DEGREES", 1, 1, F1(x => Value.Product(x, 180 / Math.PI)));
        Reg("RADIANS", 1, 1, F1(x => Value.Product(x, Math.PI / 180)));
        Reg("SQRTPI", 1, 1, F1(x => x < 0 ? NUM : Real(Math.Sqrt(x * Math.PI)), toolPak: true));
        Reg("FACT", 1, 1, F1(x => x < 0 || Value.Whole(x) > 170 ? NUM : Value.Num(Factorial(Value.Whole(x)))));
        Reg("COMBIN", 2, 2, F2((n, k) =>
        {
            n = Math.Floor(n); k = Math.Floor(k);
            if (n < 0 || k < 0 || k > n || n > LargestCount) return NUM;
            // In twice the figures and rounded once; and over as soon as the product is beyond the largest number,
            // where the loop that stood here ran on for as many steps as were chosen.
            return Real(Choose(n, k));
        }));
        Reg("PERMUT", 2, 2, F2((n, k) =>
        {
            n = Math.Floor(n); k = Math.Floor(k);
            if (n <= 0 || k < 0 || k > n || n > LargestCount) return NUM;
            Wide r = 1;
            for (double i = 0; i < k && double.IsFinite(r.Hi); i++) r *= n - i;
            return Real(r.Value);
        }));
        Reg("QUOTIENT", 2, 2, F2((n, d) => d == 0 ? DIV0 : Value.Num(Math.Truncate(n / d)), toolPak: true));
        Reg("GCD", 1, Any, (ctx, call) =>
        {
            var numbers = WholeNumbers(ctx, call, out var early);
            if (numbers == null) return early;
            double g = 0;
            foreach (double x in numbers) g = Gcd(g, x);
            return Value.Num(g);
        });
        Reg("LCM", 1, Any, (ctx, call) =>
        {
            var numbers = WholeNumbers(ctx, call, out var early);
            if (numbers == null) return early;
            double l = 1;
            foreach (double x in numbers)
            {
                if (x == 0) return Value.Num(0);
                l = l / Gcd(l, x) * x;
                // Above 2^53 Excel gives #NUM!. Past the largest number a cell holds, the search for a common divisor
                // would never end.
                if (!(l <= 9007199254740992)) return NUM;
            }
            return Value.Num(l);
        });
        Reg("RAND", 0, 0, (ctx, _) => Value.Num(ctx.Draw()));
        Reg("RANDBETWEEN", 2, 2, F2(ctx => (lo, hi) => lo > hi ? NUM : Value.Num(Math.Ceiling(lo) + Math.Floor(ctx.Draw() * (Math.Floor(hi) - Math.Ceiling(lo) + 1))), toolPak: true));
        Volatile("RAND RANDBETWEEN");
    }

    // ---- logic and information ----

    /// <summary>
    /// The argument that a function hands on. One left empty stays one where IF, CHOOSE, IFERROR or IFNA hands it on:
    /// =LEN(IF(TRUE,,5)) is 0 (Functions.HandedOn.cs). IFS and SWITCH, and every function among its answers to a list, make
    /// the number 0 of it and of a blank value; a reference to an empty cell stays one.
    /// </summary>
    static Value Chosen(EvalContext ctx, Node arg, Use use, bool nought = false)
    {
        if (arg is MissingNode) return nought ? Value.Num(0) : EvalContext.LeftOut;
        if (nought)
        {
            Value v = arg.As(ctx, Use.Reference);
            if (v.IsEmpty && !ctx.Blocked) return Value.Num(0);
            return v.Kind == ValueKind.Range && use != Use.Reference && !ctx.Blocked ? ctx.CellsFor(v.AsRange.Area, use) : v;
        }
        // Another IF or CHOOSE with a list of tests is worked out whole there, and the first of its answers taken, where
        // at the top of an ordinary formula it reads its ranges at the formula's row: =IF(TRUE,IF({1,0},A1:A3,B1:B3)) is A1.
        if (use == Use.One && (arg is ValueOnlyNode only ? only.Inner : arg) is FuncNode { Def.Name: "IF" or "CHOOSE" } inner && !Shape.OneValue(inner.Args[0]))
            return ctx.FirstOf(arg.As(ctx, Use.Reference));
        return arg.As(ctx, use);
    }

    /// <summary>
    /// What Excel makes of ROW, COLUMN, IFERROR and IFNA of several cells in the calculation of a LAMBDA in an ordinary
    /// formula is not known: its answers were #NUM! while its other answers of that kind could not be trusted.
    /// </summary>
    static bool UnknownInLambda(EvalContext ctx) => ctx.Ordinary && ctx.CallDepth > 0;
    const string RangeInLambda = "a range inside a LAMBDA of an ordinary formula";

    /// <summary>
    /// The parts of a call that are answered for side by side, a list among them. The answer has the shape that covers
    /// them all; where a list does not reach, its value is #N/A.
    /// </summary>
    sealed class Abreast
    {
        readonly List<(ArrayValue? Array, Value Single)> parts = [];
        int rows = 1, cols = 1;
        public int Count => parts.Count;

        /// <summary>False where cells wait, and for a function as a value, which no array holds (Not).</summary>
        public bool Add(EvalContext ctx, in Value v)
        {
            if (ctx.Blocked || v.IsFunction) return false;
            var array = v.Kind >= ValueKind.Range ? ctx.ToArray(v) : null;
            if (array != null)
            {
                rows = Math.Max(rows, array.Rows);
                cols = Math.Max(cols, array.Cols);
            }
            parts.Add((array, v));
            return true;
        }

        public bool NumericIf(EvalContext ctx, out Value result)
        {
            result = default;
            if (parts[0].Array is not { Count: >= 64 } tests || tests.Rows != rows || tests.Cols != cols ||
                parts[1].Array is not { AllNumbers: true } yes || yes.Rows != rows || yes.Cols != cols ||
                !parts[2].Single.IsNumber || tests.Kinds.AsSpan().ContainsAnyExcept((byte)ValueKind.Boolean)) return false;
            // A range was copied for this call alone in Add. Its private copy can hold
            // the result in place; charge the same space as if the result were separate.
            bool copied = parts[1].Single.Kind == ValueKind.Range;
            var values = copied ? yes : new ArrayValue(rows, cols, true);
            if (copied) ctx.Holding.Take(9L * values.Count);
            double no = parts[2].Single.Number;
            int i = 0;
            var otherwise = new Vector<double>(no);
            for (; i <= values.Count - Vector<double>.Count; i += Vector<double>.Count)
            {
                if ((i & 1023) == 0) EvalContext.Look();
                var noHere = System.Numerics.Vector.Equals(new Vector<double>(tests.Numbers, i), Vector<double>.Zero);
                System.Numerics.Vector.ConditionalSelect(noHere, otherwise, new Vector<double>(yes.Numbers, i)).CopyTo(values.Numbers, i);
            }
            for (; i < values.Count; i++)
            {
                if ((i & 1023) == 0) EvalContext.Look();
                values.Numbers[i] = tests.Numbers[i] != 0 ? yes.Numbers[i] : no;
            }
            result = Value.Arr(values);
            return true;
        }

        public static Value Not(EvalContext ctx) => ctx.Blocked ? Value.Empty : ctx.Decline(EvalContext.FunctionAsValue);

        public Value At(int part, int row, int col) => Pick(parts[part].Array, parts[part].Single, row, col);

        /// <summary>
        /// The answers. An empty cell among them is the number 0, as in Excel: AVERAGE(IF(A1:A9=1,B1:B9)) counts a
        /// missing value as 0. Only at the top of an array formula of one cell does it stay empty.
        /// </summary>
        public Value Each(EvalContext ctx, FuncNode call, Func<int, int, Value> answer)
        {
            bool stay = call.AtTop && !ctx.Ordinary && !ctx.Dynamic && !ctx.OverCells;
            var result = new ArrayValue(rows, cols);
            for (int i = 0, k = 0; i < rows; i++)
                for (int j = 0; j < cols; j++, k++)
                {
                    ctx.Tick();
                    Value item = answer(i, j);
                    if (item.Error == ErrorCode.Unsupported) { ctx.TaintedByFunction = true; ctx.NotCalculated = true; }
                    result.Set(k, item.IsEmpty && !stay ? Value.Num(0) : item);
                }
            result.DetectNumbers();
            return Value.Arr(result);
        }
    }

    /// <summary>
    /// IF. A list of tests is answered for each, in the shape that covers the tests and both values, chosen or not.
    /// Where an ordinary formula takes one value the first test decides alone (FunctionDef.GivesOne).
    /// </summary>
    static Value If(EvalContext ctx, FuncNode call)
    {
        var args = call.Args;
        Use use = ctx.Use;
        Value test = Listed(ctx, args[0]);
        bool ofList = test.Kind == ValueKind.Array;
        if (use == Use.One) test = ctx.First(test);
        if (ctx.Blocked) return Value.Empty;
        test = Decided(ctx, test);
        if (test.Kind < ValueKind.Range)
        {
            if (test.IsError) return test;
            if (!Truth(test, out bool truth)) return VALUE;
            return Gave(ctx, asItIs: true, Taken(ctx, truth ? Chosen(ctx, args[1], use) : args.Length > 2 ? Chosen(ctx, args[2], use) : Value.Bool(false), ofList));
        }
        return ConditionalArray(ctx, call, test);
    }

    static Value ConditionalArray(EvalContext ctx, FuncNode call, in Value test)
    {
        var args = call.Args;
        var parts = new Abreast();
        if (!parts.Add(ctx, test) || !parts.Add(ctx, Chosen(ctx, args[1], Use.Whole, nought: true)) ||
            !parts.Add(ctx, args.Length > 2 ? Chosen(ctx, args[2], Use.Whole, nought: true) : Value.Bool(false))) return Abreast.Not(ctx);
        if (parts.NumericIf(ctx, out var numbers)) return Gave(ctx, asItIs: false, numbers);
        return Gave(ctx, asItIs: false, parts.Each(ctx, call, (i, j) =>
        {
            Value t = parts.At(0, i, j);
            return t.IsError ? t : Truth(t, out bool truth) ? parts.At(truth ? 1 : 2, i, j) : VALUE;
        }));
    }

    /// <summary>Tells a call of a LAMBDA whether what it gave is one of the arguments of IF, CHOOSE, IFERROR or IFNA as it is, or an answer to each value of a list.</summary>
    static Value Gave(EvalContext ctx, bool asItIs, in Value v)
    {
        ctx.AsItIs = asItIs;
        return v;
    }

    /// <summary>What is chosen by the first value of a list: an empty cell is 0 there, as it is among the answers to the whole list (Abreast.Each).</summary>
    static Value Taken(EvalContext ctx, in Value v, bool ofList) => ofList && v.IsEmpty && !ctx.Blocked ? Value.Num(0) : v;

    static Value Pick(ArrayValue? a, in Value single, int i, int j)
    {
        if (a == null) return single;
        int r = a.Rows == 1 ? 0 : i, c = a.Cols == 1 ? 0 : j;
        return r >= a.Rows || c >= a.Cols ? NA : a.Get(r * a.Cols + c);
    }

    /// <summary>
    /// AND, OR and XOR: logical values, numbers and the words TRUE and FALSE count, and an argument left empty between
    /// commas is FALSE; other text and empty cells do not count, and with nothing that counts the answer is #VALUE!. An
    /// error written into the call comes before those in ranges and arrays.
    /// </summary>
    static Value Logical(EvalContext ctx, FuncNode call, int kind)
    {
        int trues = 0, seen = 0;
        Value stated = Value.Empty, found = Value.Empty;
        foreach (var arg in call.Args)
        {
            if (arg is MissingNode) { seen++; continue; }
            if (ctx.AreaOf(arg, out var area, out Value v))
            {
                if (ctx.Blocked || !ctx.Enter(ref area)) return Value.Empty;
                Count(ctx.RangeToArray(area));
                continue;
            }
            if (ctx.Blocked) return Value.Empty;
            if (v.Kind >= ValueKind.Range) { Count(ctx.ToArray(v)); continue; }
            if (v.IsError) { if (stated.IsEmpty) stated = v; continue; }
            // A blank value that is no reference is FALSE: what VLOOKUP finds in an empty cell, or IFERROR hands on of one.
            if (!Truth(v, out bool truth)) continue;
            seen++;
            if (truth) trues++;
        }

        void Count(ArrayValue array)
        {
            for (int i = 0; i < array.Count && found.IsEmpty; i++)
            {
                var kindOf = (ValueKind)array.Kinds[i];
                if (kindOf == ValueKind.Error) found = array.Get(i);
                else if (kindOf is ValueKind.Number or ValueKind.Boolean) { seen++; if (array.Numbers[i] != 0) trues++; }
            }
        }

        if (stated.IsError) return stated;
        if (found.IsError) return found;
        if (seen == 0) return VALUE;
        return Value.Bool(kind switch { 0 => trues == seen, 1 => trues > 0, _ => (trues & 1) == 1 });
    }

    static Fn Is(Func<Value, bool> test) => OfSingleValues((ctx, call) =>
    {
        Value v = ctx.OneOf(call.Args[0]);
        return v.Kind < ValueKind.Range ? Value.Bool(test(v)) : ctx.Map(v, x => Value.Bool(test(x)));
    });

    /// <summary>
    /// IFS goes through its tests in order, and the first that holds decides. From a list of tests on it answers for
    /// each of its values, in the shape that covers every test and value from there on, chosen or not.
    /// </summary>
    static Value Ifs(EvalContext ctx, FuncNode call)
    {
        var args = call.Args;
        Use use = ctx.Use == Use.Reference ? Use.Reference : Use.Whole;
        for (int i = 0; i + 1 < args.Length; i += 2)
        {
            Value test = Listed(ctx, args[i]);
            if (ctx.Blocked) return Value.Empty;
            test = Decided(ctx, test);
            if (test.Kind < ValueKind.Range)
            {
                if (test.IsError) return test;
                if (!Truth(test, out bool truth)) return VALUE;
                if (truth) return Chosen(ctx, args[i + 1], use, nought: true);
                continue;
            }
            var parts = new Abreast();
            for (int k = i; k + 1 < args.Length; k += 2)
                if (!parts.Add(ctx, k == i ? test : Decided(ctx, Listed(ctx, args[k]))) || !parts.Add(ctx, Chosen(ctx, args[k + 1], Use.Whole, nought: true))) return Abreast.Not(ctx);
            return parts.Each(ctx, call, (row, col) =>
            {
                for (int k = 0; k < parts.Count; k += 2)
                {
                    Value t = parts.At(k, row, col);
                    if (t.IsError) return t;
                    if (!Truth(t, out bool truth)) return VALUE;
                    if (truth) return parts.At(k + 1, row, col);
                }
                return NA;
            });
        }
        return NA;
    }

    /// <summary>
    /// SWITCH: the value that stands beside the first candidate equal to what is looked for. With a list among what is
    /// looked for and the candidates it answers for each, in the shape that covers all its arguments, passed over or not.
    /// </summary>
    static Value Switch(EvalContext ctx, FuncNode call)
    {
        // An empty cell is 0 on either side: it matches 0 and not "". Values of one kind match where = holds (0.1+0.2
        // matches 0.3).
        static Value Key(in Value v) => v.IsEmpty ? Value.Num(0) : v;

        var args = call.Args;
        Use use = ctx.Use == Use.Reference ? Use.Reference : Use.Whole;
        var known = new Value[args.Length];
        known[0] = Listed(ctx, args[0]);
        if (ctx.Blocked) return Value.Empty;
        if (known[0].IsError) return known[0];
        int i = 1;
        if (known[0].Kind < ValueKind.Range)
        {
            Value v = Key(known[0]);
            for (; i + 1 < args.Length; i += 2)
            {
                Value candidate = known[i] = Listed(ctx, args[i]);
                if (ctx.Blocked) return Value.Empty;
                if (candidate.Kind >= ValueKind.Range) break;
                if (candidate.IsError) return candidate;
                if (Matches(ctx, v, Key(candidate))) return Chosen(ctx, args[i + 1], use, nought: true);
            }
            if (i + 1 >= args.Length) return i < args.Length ? Chosen(ctx, args[i], use, nought: true) : NA;
            i += 2;
        }
        var parts = new Abreast();
        for (int k = 0; k < args.Length; k++)
        {
            bool candidate = (k & 1) == 1 && k + 1 < args.Length;
            Value part = k == 0 || (candidate && k < i) ? known[k] : candidate ? Listed(ctx, args[k]) : Chosen(ctx, args[k], Use.Whole, nought: true);
            if (!parts.Add(ctx, part)) return Abreast.Not(ctx);
        }
        return parts.Each(ctx, call, (row, col) =>
        {
            Value v = parts.At(0, row, col);
            if (v.IsError) return v;
            v = Key(v);
            int k = 1;
            for (; k + 1 < parts.Count; k += 2)
            {
                Value candidate = parts.At(k, row, col);
                if (candidate.IsError) return candidate;
                if (Matches(ctx, v, Key(candidate))) return parts.At(k + 1, row, col);
            }
            return k < parts.Count ? parts.At(k, row, col) : NA;
        });
    }

    /// <summary>
    /// CHOOSE. A list of places is answered for each, in the shape that covers the places and all the values, chosen or
    /// not. Where an ordinary formula takes one value the first place decides alone (FunctionDef.GivesOne).
    /// </summary>
    static Value ChooseOne(EvalContext ctx, FuncNode call)
    {
        // Which value is meant, counted from 1; 0 with the error to give back.
        static int Place(in Value n, int count, out Value error)
        {
            error = n;
            if (n.IsError) return 0;
            if (!n.TryNumber(out double x)) { error = Value.NotANumber(n); return 0; }
            error = VALUE;
            x = Math.Truncate(x);
            return x >= 1 && x < count ? (int)x : 0;
        }

        var args = call.Args;
        Use use = ctx.Use;
        Value index = Listed(ctx, args[0]);
        bool ofList = index.Kind == ValueKind.Array;
        if (use == Use.One) index = ctx.First(index);
        if (ctx.Blocked) return Value.Empty;
        index = PlaceDecided(ctx, index);
        if (index.Kind < ValueKind.Range)
        {
            int place = Place(index, args.Length, out Value error);
            return place == 0 ? error : Gave(ctx, asItIs: true, Taken(ctx, Chosen(ctx, args[place], use), ofList));
        }
        var parts = new Abreast();
        for (int i = 0; i < args.Length; i++)
            if (!parts.Add(ctx, i == 0 ? index : Chosen(ctx, args[i], Use.Whole, nought: true))) return Abreast.Not(ctx);
        return Gave(ctx, asItIs: false, parts.Each(ctx, call, (row, col) =>
        {
            int place = Place(parts.At(0, row, col), parts.Count, out Value error);
            return place == 0 ? error : parts.At(place, row, col);
        }));
    }

    /// <summary>
    /// IFERROR and IFNA: the second argument in the place of what the first may not be. Several values are answered for
    /// each, in the shape that covers both. An ordinary formula reads the first argument at its own row or column
    /// wherever the function stands, and unless that is a place of whole ranges the answer is one value: the first of an
    /// array, and of a range that SWITCH or TAKE handed on.
    /// </summary>
    static Fn Instead(Func<Value, bool> of) => (ctx, call) =>
    {
        Use use = ctx.Use;
        bool one = ctx.Ordinary && ctx.OneWanted;
        // What a LAMBDA hands on is asked for by the call of it; what is worked out from here on has its own.
        Handing hands = call.Hands == Handing.OfLambda ? ctx.Takes : call.Hands;
        ctx.Takes = Handing.Values;
        if (call.Args[0] is MissingNode) return EvalContext.LeftOut;
        Value v = Listed(ctx, call.Args[0]);
        bool ofList = v.Kind == ValueKind.Array;
        if (one) v = ctx.First(v);
        if (ctx.Blocked) return Value.Empty;
        if (v.Kind < ValueKind.Range)
        {
            if (!Decided(ctx, of(v))) return v;
            // In the place of the first value of a list an argument left empty is 0, as it is among the answers to the whole list.
            if (ofList && call.Args[1] is MissingNode) return Value.Num(0);
            if (hands != Handing.Plain && !one) return HandedOn(ctx, call, hands, use);
            bool unknown = one && (call.Hands == Handing.OfLambda || UnknownInLambda(ctx));
            Value other = Chosen(ctx, call.Args[1], unknown ? Use.Reference : one ? Use.One : Use.Whole);
            if (unknown && other.Kind == ValueKind.Range && !other.AsRange.Area.IsSingleCell) return ctx.Decline(RangeInLambda);
            ctx.OfCells = other.Kind == ValueKind.Range;
            if (one) return ctx.FirstOf(other);
            // Values, and never a reference: =ISREF(IFERROR(1/0,A1:A9)) is FALSE.
            return Gave(ctx, asItIs: true, ctx.OfCells && !ctx.Blocked ? Value.Arr(ctx.ToArray(other)) : other);
        }
        if (ctx.Ordinary && ctx.OuterZone == Zone.Unknown) return ctx.Decline(call.Def.Name + " of several values, inside a function of which Excel's reading in an ordinary formula is not known");
        var parts = new Abreast();
        Value instead = Chosen(ctx, call.Args[1], Use.Whole, nought: true);
        if (!parts.Add(ctx, v) || !parts.Add(ctx, instead)) return Abreast.Not(ctx);
        Value Answer(int row, int col)
        {
            Value x = parts.At(0, row, col);
            return Decided(ctx, of(x)) ? parts.At(1, row, col) : x;
        }
        ctx.OfCells = call.Args[0] is ConstNode ? instead.Kind == ValueKind.Range || Answer(0, 0).IsEmpty : call.Args[0] is FuncNode && !MayRefer(call.Args[0]) && Answer(0, 0).IsEmpty;
        return Gave(ctx, asItIs: false, parts.Each(ctx, call, Answer));
    };

    /// <summary>
    /// N and T: of a range they read the first cell, in every kind of formula; of an array each value. At the top of an
    /// ordinary formula they refuse an array that comes from what may hand a reference on, as the functions of the
    /// former Analysis ToolPak do: =N(IF(1,{5,6})) is #VALUE!, and =SUM(N(IF(1,{5,6}))) is 11. A text of more than 255
    /// characters is #VALUE! to them; standing in a cell it is none (T gives an empty text).
    /// </summary>
    static Fn OfFirst(Func<Value, Value> given) => (ctx, call) =>
    {
        Value f(Value x) => x.IsLong ? VALUE : given(x);
        if (ctx.AreaOf(call.Args[0], out var area, out Value v))
        {
            if (ctx.Blocked) return Value.Empty;
            v = ctx.ReadCell(area.Sheet, area.Row0, area.Col0);
            if (v.IsLong) v = Value.Str("");
        }
        if (ctx.Blocked) return Value.Empty;
        if (v.Kind != ValueKind.Array) return f(v);
        return ctx.OuterZone == Zone.Top && MayRefer(call.Args[0]) ? ctx.Refuse() : ctx.Map(v, f);
    };

    static void RegisterLogic()
    {
        Reg("IF", 2, 3, If);
        Reg("IFS", 2, Any, Ifs);
        Reg("AND", 1, Any, (ctx, call) => Logical(ctx, call, 0));
        Reg("OR", 1, Any, (ctx, call) => Logical(ctx, call, 1));
        Reg("XOR", 1, Any, (ctx, call) => Logical(ctx, call, 2));
        Reg("NOT", 1, 1, (ctx, call) =>
        {
            Value v = ctx.OneOf(call.Args[0]);
            static Value Not(Value x) => x.IsError ? x : Truth(x, out bool truth) ? Value.Bool(!truth) : VALUE;
            return v.Kind < ValueKind.Range ? Not(v) : ctx.Map(v, Not);
        });
        Reg("TRUE", 0, 0, (_, _) => Value.Bool(true));
        Reg("FALSE", 0, 0, (_, _) => Value.Bool(false));
        Reg("IFERROR", 2, 2, Instead(v => v.IsError));
        Reg("IFNA", 2, 2, Instead(v => v.Error == ErrorCode.NA));
        Reg("SWITCH", 3, Any, Switch);
        Reg("CHOOSE", 2, Any, ChooseOne);

        Reg("ISNUMBER", 1, 1, Is(v => v.IsNumber));
        Reg("ISTEXT", 1, 1, Is(v => v.IsText));
        Reg("ISNONTEXT", 1, 1, Is(v => !v.IsText));
        Reg("ISLOGICAL", 1, 1, Is(v => v.IsBoolean));
        Reg("ISBLANK", 1, 1, Is(v => v.IsEmpty));
        Reg("ISERROR", 1, 1, Is(v => v.IsError));
        Reg("ISERR", 1, 1, Is(v => v.IsError && v.Error != ErrorCode.NA));
        Reg("ISNA", 1, 1, Is(v => v.Error == ErrorCode.NA));
        Reg("ISEVEN", 1, 1, F1(x => Value.Bool(Value.Whole(x, 1e-10) % 2 == 0), toolPak: true));
        Reg("ISODD", 1, 1, F1(x => Value.Bool(Value.Whole(x, 1e-10) % 2 != 0), toolPak: true));
        Reg("ISFORMULA", 1, 1, (ctx, call) =>
        {
            if (!Cells(ctx, call.Args[0], out var area, out var notCells)) return notCells;
            // Of several cells an answer for each (the check of 9b1c951c, finding 2); the first alone where one value is
            // wanted of it, as ROW has it.
            if (area.IsSingleCell || ctx.OneWanted) return Value.Bool(HoldsFormula(area.Sheet, area.Row0, area.Col0));
            if (ctx.OuterZone == Zone.Unknown) return ctx.Decline("ISFORMULA of a range inside a function that takes ranges");
            if (area.TooLargeForArray) return NotCalculatedHere;
            // With a name for =ISFORMULA(A1:A3), or for =LAMBDA(x,ISFORMULA(x)), COUNTA counts one value of the three in Excel for Windows, and TEXTJOIN joins one.
            if (call.Bare) ctx.TaintedByInput = true;
            var answers = new ArrayValue(area.Rows, area.Cols);
            for (int i = 0, k = 0; i < area.Rows; i++)
                for (int j = 0; j < area.Cols; j++) answers.Set(k++, Value.Bool(HoldsFormula(area.Sheet, area.Row0 + i, area.Col0 + j)));
            return Value.Arr(answers);
        });
        Reg("NA", 0, 0, (_, _) => NA);
        Reg("N", 1, 1, OfFirst(v => v.IsNumber || v.IsError ? v : Value.Num(v.IsBoolean ? v.Number : 0)));
        Reg("T", 1, 1, OfFirst(v => v.IsText || v.IsError ? v : Value.Str("")));
        Reg("TYPE", 1, 1, (ctx, call) =>
        {
            Value v = ctx.OneOf(call.Args[0]);
            if (ctx.Blocked) return Value.Empty;
            return Value.Num(v.Kind switch { ValueKind.Number or ValueKind.Empty => 1, ValueKind.Text => v.IsLong ? 64 : 2, ValueKind.Boolean => 4, ValueKind.Error => 16, _ => 64 });
        });
        Reg("ERROR.TYPE", 1, 1, (ctx, call) =>
        {
            Value v = One(ctx, call.Args[0]);
            if (v.IsLong) return Value.Num(3);
            if (!v.IsError) return NA;
            return v.Error switch
            {
                ErrorCode.Null => Value.Num(1), ErrorCode.Div0 => Value.Num(2), ErrorCode.Value => Value.Num(3), ErrorCode.Ref => Value.Num(4),
                ErrorCode.Name => Value.Num(5), ErrorCode.Num => Value.Num(6), ErrorCode.NA => Value.Num(7), ErrorCode.Spill => Value.Num(9),
                ErrorCode.Calc => Value.Num(14), _ => NA,
            };
        });
    }
}
