#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace StatsDirect.Formulas;

/// <summary>What a formula takes on when it reads an empty cell that an array formula without a result could fill.</summary>
[Flags]
internal enum Doubt : byte
{
    None = 0,
    /// <summary>For viewing only: the array formula has no room, is on hold or is for viewing only itself.</summary>
    Viewing = 1,
    /// <summary>The array formula is not calculated.</summary>
    NotCalculated = 2,
    /// <summary>The array formula reads itself.</summary>
    Circular = 4,
}

/// <summary>
/// The empty cells an array formula could fill while its result is not one to rely on (Calculator.SettleDoubt). How
/// large the array would be is then unknown, so the cells are all those it could reach without meeting a cell that
/// holds something: to the right along the formula's row as far as the row is empty, and in each of those columns
/// down to the first cell that holds something, never further down than in the column before. What another dynamic
/// array fills stands in nobody's way: the formula could have those cells, had it come first (Calculator.Reach). So a
/// room turns on nothing but what is entered in the cells. The cells the formula fills now carry their own marks; one of
/// them that is empty has been emptied since, and is no more a blank than the others (an array on hold does not fill it
/// again).
/// </summary>
internal sealed class DoubtRoom : CellSpan
{
    public Doubt Kind;
    /// <summary>The cells the formula's present result fills, its own cell included.</summary>
    public int OwnRows = 1, OwnCols = 1;
    /// <summary>The last column an array could reach.</summary>
    public int ColEnd;
    /// <summary>From column StepCols[i] on, the last row an array could reach is StepRows[i]. The rows never grow.</summary>
    public int[] StepCols = [], StepRows = [];
    /// <summary>A formula has taken the doubt on, so it is worked out again when the cells are blanks like others once more.</summary>
    public bool Read;
    /// <summary>The doubt would not settle: it stays for this calculation, over every cell the array could ever reach (Calculator.SettleDoubt).</summary>
    public bool Fixed;
    /// <summary>The formula fills one range and no other, whatever its result: an old array formula, or one that is not read.</summary>
    public bool OneRange;
    /// <summary>The room goes on through cells that other arrays fill. Those hold something and carry marks of their own: only its empty cells are in doubt.</summary>
    public bool Through;
    /// <summary>A file gives #SPILL! as the result, and nothing says where the cell stands that is in the way: the room is all to the right of the formula and below it.</summary>
    public bool Pending;
    public bool Stale;
    /// <summary>The doubt has its cause in the formula itself, whatever the cells hold that it reads: it rests on no other doubt (Calculator.Rederive).</summary>
    public bool Own;
    public int Index;
    /// <summary>The first column is the deepest.</summary>
    public override int LastRow => StepRows[0];
    public override int LastCol => ColEnd;
    public override int Sort => (int)Kind;
    /// <summary>A formula has taken this doubt on, or read a range over so many like it that they were not marked one by one.</summary>
    public bool WasRead => Read || Group is { AllRead: true };

    public int Limit(int col)
    {
        int i = StepCols.Length - 1;
        while (i > 0 && StepCols[i] > col) i--;
        return StepRows[i];
    }

    public bool Holds(int row, int col) =>
        col >= Col && col <= ColEnd && row >= Row && row <= Limit(col);

    public bool Meets(in RangeArea area)
    {
        int left = Math.Max(area.Col0, Col);
        return left <= Math.Min(area.Col1, ColEnd) && Math.Max(area.Row0, Row) <= Math.Min(area.Row1, Limit(left));
    }

    public bool SameCells(DoubtRoom other)
    {
        if (OwnRows != other.OwnRows || OwnCols != other.OwnCols || ColEnd != other.ColEnd || StepCols.Length != other.StepCols.Length) return false;
        for (int i = 0; i < StepCols.Length; i++)
            if (StepCols[i] != other.StepCols[i] || StepRows[i] != other.StepRows[i]) return false;
        return true;
    }
}

/// <summary>
/// Whether a formula is certain to give one value, whatever its cells hold. Only such a formula casts no doubt on the
/// cells round it while it has no result to rely on (Calculator.SettleDoubt), so a function is named here only where
/// that is certain; one that is left out is taken for one that may give an array, which is the safe side.
/// </summary>
internal static class Shape
{
    /// <summary>One value whatever stands in the brackets.</summary>
    static readonly HashSet<string> totals = new(StringComparer.OrdinalIgnoreCase)
    {
        "SUM", "AVERAGE", "AVERAGEA", "COUNT", "COUNTA", "MAX", "MAXA", "MIN", "MINA", "PRODUCT", "MEDIAN",
        "STDEV", "STDEV.S", "STDEV.P", "STDEVP", "STDEVA", "STDEVPA", "VAR", "VAR.S", "VAR.P", "VARP", "VARA", "VARPA",
        "AND", "OR", "XOR", "SUMSQ", "SUMPRODUCT", "DEVSQ", "AVEDEV", "GEOMEAN", "HARMEAN", "KURT", "SKEW", "SKEW.P",
        "CORREL", "PEARSON", "RSQ", "SLOPE", "INTERCEPT", "STEYX", "COVAR", "COVARIANCE.P", "COVARIANCE.S",
        "SUMX2MY2", "SUMX2PY2", "SUMXMY2", "MODE", "MODE.SNGL", "CONCAT",
        "GCD", "LCM", "MULTINOMIAL", "MDETERM", "IMSUM", "IMPRODUCT", "PERCENTOF", "ISOMITTED",
        "F.TEST", "FTEST", "CHISQ.TEST", "CHITEST",
    };

    /// <summary>One value when they are given one range: of a list of ranges they answer for each (OneRange).</summary>
    static readonly HashSet<string> ofOneRange = new(StringComparer.OrdinalIgnoreCase) { "COUNTBLANK", "ROWS", "COLUMNS", "AREAS", "ISREF", "SHEET", "SHEETS" };

    /// <summary>
    /// One value when every argument is one value: the choices, which hand on what they are given, the functions
    /// without arguments, and functions of single values that the function table does not list as such.
    /// </summary>
    static readonly HashSet<string> singles = new(StringComparer.OrdinalIgnoreCase)
    {
        "IF", "IFS", "SWITCH", "CHOOSE", "IFERROR", "IFNA", "NOT", "TODAY", "NOW", "PI", "RAND", "TRUE", "FALSE", "NA",
        "YEAR", "MONTH", "DAY", "WEEKNUM", "COT", "CSC", "CEILING.MATH", "FLOOR.MATH", "FLOOR.PRECISE", "FIXED", "N", "T", "TYPE", "ERROR.TYPE",
        "ISFORMULA", "FORMULATEXT", "STANDARDIZE", "ADDRESS", "TEXTAFTER", "TEXTBEFORE", "HYPERLINK",
        "COMPLEX", "IMABS", "IMAGINARY", "IMARGUMENT", "IMREAL", "IMCONJUGATE", "IMCOS", "IMCOSH", "IMCOT", "IMCSC", "IMCSCH", "IMDIV", "IMEXP",
        "IMLN", "IMLOG10", "IMLOG2", "IMSEC", "IMSECH", "IMSIN", "IMSINH", "IMSQRT", "IMSUB", "IMTAN",
        "BESSELI", "BESSELJ", "BESSELK", "BESSELY", "DOLLARDE", "DOLLARFR", "EFFECT", "NOMINAL", "CUMIPMT", "CUMPRINC",
        "COUPDAYBS", "COUPDAYS", "COUPDAYSNC", "COUPNCD", "COUPNUM", "COUPPCD", "ACCRINT", "DURATION", "MDURATION", "PRICE", "YIELD",
        "AMORDEGRC", "AMORLINC", "ACCRINTM", "DISC", "INTRATE", "PRICEDISC", "RECEIVED", "YIELDDISC", "PRICEMAT", "YIELDMAT",
        "TBILLEQ", "TBILLPRICE", "TBILLYIELD", "ODDFPRICE", "ODDFYIELD", "ODDLPRICE", "ODDLYIELD",
    };

    /// <summary>
    /// One value when every argument is one value, the ranges they search, count or total apart. The number says
    /// which arguments are ranges by nature: bit i for argument i; OddOnes and EvenOnes for the lists of pairs; Rest
    /// for every argument after the first, FromFifth for the fifth and all after it.
    /// </summary>
    internal const int OddOnes = 1 << 30, EvenOnes = 1 << 29, Rest = 1 << 28, FromFifth = 1 << 27;
    const int Database = 1 << 0 | 1 << 2;
    static readonly Dictionary<string, int> searches = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VLOOKUP"] = 1 << 1, ["HLOOKUP"] = 1 << 1, ["MATCH"] = 1 << 1, ["XMATCH"] = 1 << 1, ["LOOKUP"] = 1 << 1 | 1 << 2,
        ["COUNTIF"] = 1 << 0, ["SUMIF"] = 1 << 0 | 1 << 2, ["AVERAGEIF"] = 1 << 0 | 1 << 2,
        ["COUNTIFS"] = EvenOnes, ["SUMIFS"] = 1 << 0 | OddOnes, ["AVERAGEIFS"] = 1 << 0 | OddOnes, ["MAXIFS"] = 1 << 0 | OddOnes, ["MINIFS"] = 1 << 0 | OddOnes,
        ["LARGE"] = 1 << 0, ["SMALL"] = 1 << 0, ["PERCENTILE"] = 1 << 0, ["PERCENTILE.INC"] = 1 << 0, ["PERCENTILE.EXC"] = 1 << 0,
        ["QUARTILE"] = 1 << 0, ["QUARTILE.INC"] = 1 << 0, ["QUARTILE.EXC"] = 1 << 0,
        ["PERCENTRANK"] = 1 << 0, ["PERCENTRANK.INC"] = 1 << 0, ["PERCENTRANK.EXC"] = 1 << 0, ["TRIMMEAN"] = 1 << 0,
        ["RANK"] = 1 << 1, ["RANK.EQ"] = 1 << 1, ["RANK.AVG"] = 1 << 1, ["ARRAYTOTEXT"] = 1 << 0,
        ["FORECAST"] = 1 << 1 | 1 << 2, ["FORECAST.LINEAR"] = 1 << 1 | 1 << 2, ["T.TEST"] = 1 << 0 | 1 << 1, ["TTEST"] = 1 << 0 | 1 << 1,
        ["Z.TEST"] = 1 << 0, ["ZTEST"] = 1 << 0, ["AGGREGATE"] = 1 << 2, ["CELL"] = 1 << 1,
        ["SUBTOTAL"] = Rest, ["NPV"] = Rest, ["IRR"] = 1 << 0, ["MIRR"] = 1 << 0, ["XIRR"] = 1 << 0 | 1 << 1, ["XNPV"] = 1 << 1 | 1 << 2,
        ["FVSCHEDULE"] = 1 << 1, ["PROB"] = 1 << 0 | 1 << 1, ["SERIESSUM"] = 1 << 3,
        ["DAVERAGE"] = Database, ["DCOUNT"] = Database, ["DCOUNTA"] = Database, ["DGET"] = Database, ["DMAX"] = Database, ["DMIN"] = Database,
        ["DPRODUCT"] = Database, ["DSTDEV"] = Database, ["DSTDEVP"] = Database, ["DSUM"] = Database, ["DVAR"] = Database, ["DVARP"] = Database,
        ["NETWORKDAYS"] = 1 << 2, ["WORKDAY"] = 1 << 2, ["NETWORKDAYS.INTL"] = 1 << 3, ["WORKDAY.INTL"] = 1 << 3,
        ["FORECAST.ETS"] = 1 << 1 | 1 << 2, ["FORECAST.ETS.CONFINT"] = 1 << 1 | 1 << 2,
        ["FORECAST.ETS.SEASONALITY"] = 1 << 0 | 1 << 1, ["FORECAST.ETS.STAT"] = 1 << 0 | 1 << 1,
    };

    /// <summary>Whether bit i of such a number is set.</summary>
    internal static bool Said(int ranges, int i) =>
        (i < 27 && (ranges & 1 << i) != 0) || ((ranges & FromFifth) != 0 && i > 3) || ((ranges & OddOnes) != 0 && (i & 1) == 1) || ((ranges & EvenOnes) != 0 && (i & 1) == 0) || ((ranges & Rest) != 0 && i > 0);

    public static bool OneValue(Node node, int depth = 0)
    {
        if (depth > 64) return false;
        switch (node)
        {
            case ConstNode constant: return constant.Value.Kind != ValueKind.Array && constant.Value.Kind != ValueKind.Range;
            case MissingNode: case CellRefNode: case SingleNode: return true;
            case ElementNode element: return element.Value.Kind < ValueKind.Range;
            case NameNode name: return OneValue(name.Inner, depth + 1);
            case UnaryNode unary: return OneValue(unary.Operand, depth + 1);
            case BinaryNode:
                // A sum of many cells hangs from its left side, one sum inside the next: gone down in a loop, it is no
                // deeper than any other (the check of 9b1c951c, finding 10).
                while (node is BinaryNode binary)
                {
                    if (!"+-*/^pm&=N<>LG".Contains(binary.Op) || !OneValue(binary.Right, depth + 1)) return false;
                    node = binary.Left;
                }
                return OneValue(node, depth + 1);
            case FuncNode call:
                string function = call.Def.Name;
                if (totals.Contains(function)) return true;
                bool cells = needsCells.Contains(function);
                if (ofOneRange.Contains(function)) return Array.TrueForAll(call.Args, given => OneRange(given, depth + 1, cells));
                if (function is "ROW" or "COLUMN") return call.Args.Length == 0 || call.Args[0] is CellRefNode;
                if (function == "TEXTJOIN") return OneValue(call.Args[1], depth + 1);
                if (function == "INDEX") return IndexGivesOne(call, depth);
                if (function == "XLOOKUP") return LookupGivesOne(call, depth);
                // A cell moved by so many rows and columns is a cell; with a height or a width it may be a range.
                if (function == "OFFSET") return call.Args.Length == 3 && call.Args[0] is CellRefNode && OneValue(call.Args[1], depth + 1) && OneValue(call.Args[2], depth + 1);
                int ranges = 0;
                if (!FunctionTable.IsOfSingleValues(call.Def) && !singles.Contains(function) && !searches.TryGetValue(function, out ranges)) return false;
                for (int i = 0; i < call.Args.Length; i++)
                {
                    if (!(Said(ranges, i) ? OneRange(call.Args[i], depth + 1, cells) : OneValue(call.Args[i], depth + 1))) return false;
                }
                return true;
            default: return false;
        }
    }

    /// <summary>
    /// Whether ROW or COLUMN of one cell stands in this part of a formula where it gives a list of one instead of the number
    /// (EvalContext.RowsAreLists): <paramref name="lists"/>, and in the formulas of names always.
    /// </summary>
    public static bool CountsARow(Node node, bool lists, int depth = 0)
    {
        if (depth > 64) return true;
        switch (node)
        {
            case NameNode name: return CountsARow(name.Inner, true, depth + 1);
            case UnaryNode unary: return CountsARow(unary.Operand, lists, depth + 1);
            case BinaryNode:
                while (node is BinaryNode binary)
                {
                    if (CountsARow(binary.Right, lists, depth + 1)) return true;
                    node = binary.Left;
                }
                return CountsARow(node, lists, depth + 1);
            case FuncNode call:
                return lists && call.Def.Name is "ROW" or "COLUMN" || Array.Exists(call.Args, arg => CountsARow(arg, lists, depth + 1));
            default: return false;
        }
    }

    /// <summary>
    /// Whether a formula is certain to fill one cell. It is where its answer is certain to be one value, but for an @ over what may be a list of
    /// references: that takes the first of them, and all its cells. =LEN(@OFFSET(A1,1,0,A1:A3,1)) fills as many cells as the first of the
    /// three ranges has, and =@SORT(OFFSET(A1,1,0,A1:A3,1)) too (Excel for Windows, 30 December 2026).
    /// </summary>
    public static bool OneCell(Node node) => OneValue(node) && !HasSuchAnAt(node, 0);

    static bool HasSuchAnAt(Node node, int depth)
    {
        if (depth > 64) return true;
        switch (node)
        {
            case SingleNode one: return one.OfReferences;
            case NameNode name: return HasSuchAnAt(name.Inner, depth + 1);
            case UnaryNode unary: return HasSuchAnAt(unary.Operand, depth + 1);
            case BinaryNode:
                while (node is BinaryNode binary)
                {
                    if (HasSuchAnAt(binary.Right, depth + 1)) return true;
                    node = binary.Left;
                }
                return HasSuchAnAt(node, depth + 1);
            case FuncNode call: return !totals.Contains(call.Def.Name) && Array.Exists(call.Args, given => HasSuchAnAt(given, depth + 1));
            default: return false;
        }
    }

    /// <summary>
    /// Whether something in it may be a list of references: a function that makes one reference for each value that chooses the cells. (IF and
    /// CHOOSE over a list give values.) What is not known here counts as one.
    /// </summary>
    internal static bool MayListReferences(Node node)
    {
        // A name of LET may be used many times over: so many steps, and then it counts as one.
        int left = 2000;
        return MayList(node, 0, ref left);
    }

    static bool MayList(Node node, int depth, ref int left)
    {
        if (depth > 200 || --left < 0) return true;
        switch (node)
        {
            case ConstNode: case MissingNode: case CellRefNode: case AreaRefNode: case SpillRefNode: case ElementNode: case FunctionNameNode: return false;
            case SingleNode one: return MayList(one.Inner, depth + 1, ref left);
            case NameNode name: return MayList(name.Inner, depth + 1, ref left);
            case ValueOnlyNode only: return MayList(only.Inner, depth + 1, ref left);
            case UnaryNode unary: return MayList(unary.Operand, depth + 1, ref left);
            case BinaryNode:
                while (node is BinaryNode binary)
                {
                    if (MayList(binary.Right, depth + 1, ref left)) return true;
                    node = binary.Left;
                }
                return MayList(node, depth + 1, ref left);
            case LetNode let: return MayList(let.Calculation, depth + 1, ref left);
            // (What a parameter of a LAMBDA is given is looked at where it is given.)
            case LocalNode local: return local.Scope.Values is { } values && (local.Index >= values.Count || MayList(values[local.Index], depth + 1, ref left));
            case LambdaNode lambda: return MayList(lambda.Body, depth + 1, ref left);
            case CallNode given: return MayList(given.Callee, depth + 1, ref left) || AnyMayList(given.Args, depth, ref left);
            case FuncNode call:
                string function = call.Def.Name;
                if (totals.Contains(function)) return false;
                // =INDEX(A1:B6,{1,2},1): each of its references is one cell. A row or a column that is 0, or left out, would be a whole one.
                bool cells = function == "INDEX" && call.Args.Length > 2 && Array.TrueForAll(call.Args[1..], IsPlace);
                if (!cells && function is "OFFSET" or "INDIRECT" or "INDEX" or "XLOOKUP" or "TAKE" or "DROP" or "TRIMRANGE")
                    for (int i = 0; i < call.Args.Length; i++)
                        if (!Said(givesRange[function], i) && !OneValue(call.Args[i])) return true;
                return AnyMayList(call.Args, depth, ref left);
            default: return true;
        }

        static bool AnyMayList(Node[] nodes, int depth, ref int left)
        {
            foreach (var node in nodes)
                if (MayList(node, depth + 1, ref left)) return true;
            return false;
        }

        static bool IsPlace(Node given) => given is ConstNode constant && (constant.Value.Kind == ValueKind.Array
            ? Enumerable.Range(0, constant.Value.AsArray.Count).All(i => constant.Value.AsArray.Get(i) is { IsNumber: true, Number: >= 1 })
            : constant.Value is { IsNumber: true, Number: >= 1 });
    }

    /// <summary>
    /// Whether it gives several ranges at once, OFFSET or INDIRECT with several numbers or texts, as far as its text alone tells. Unlike above, what is
    /// not known counts as one: OFFSET(A1,0,0,INDEX(B:B,C1)) is one range, but where C1 holds 0. The page has the same rule for what is typed
    /// (severalRanges in Grid/formula-entry.mjs). <paramref name="given"/>: a parameter of a LAMBDA counts as several values.
    /// </summary>
    internal static bool ListsReferences(Node? node, int depth = 0, bool given = false) => depth < 64 && Meant(node) switch
    {
        FuncNode { Def.Name: "OFFSET" } call => Array.Exists(call.Args[1..], arg => IsSeveral(arg, depth + 1, given)) || ListsReferences(call.Args[0], depth + 1, given),
        FuncNode { Def.Name: "INDIRECT" } call => Array.Exists(call.Args, arg => IsSeveral(arg, depth + 1, given)),
        FuncNode { Def.Name: "IF" or "CHOOSE" or "IFS" or "SWITCH" } call => Array.Exists(call.Args, arg => ListsReferences(arg, depth + 1, given)),
        _ => false
    };

    /// <summary>Whether it is a function whose IRR takes several ranges where it is given several values: LAMBDA(k,IRR(OFFSET(A1:A9,k,0))).</summary>
    internal static bool TakesRatesOf(Node? node) => Meant(node) is LambdaNode { RatesOfGiven: true };

    internal static bool IsSeveral(Node? node, int depth = 0, bool given = false)
    {
        node = Meant(node);
        if (node == null || depth > 64 || OneValue(node)) return false;
        switch (node)
        {
            case LocalNode: return given;
            case UnaryNode unary: return IsSeveral(unary.Operand, depth + 1, given);
            case BinaryNode binary: return IsSeveral(binary.Left, depth + 1, given) || IsSeveral(binary.Right, depth + 1, given);
            case SingleNode: case LambdaNode: case CallNode: return false;
            case FuncNode { Def.Name: "INDEX" or "OFFSET" or "XLOOKUP" } call: return Array.Exists(call.Args[1..], arg => IsSeveral(arg, depth + 1, given));
            case FuncNode call when call.Def.Name is "IF" or "CHOOSE" or "IFERROR" or "IFNA" || FunctionTable.AnswersForEach(call.Def) == -1:
                return Array.Exists(call.Args, arg => IsSeveral(arg, depth + 1, given));
            default: return true;
        }
    }

    /// <summary>What a name of the workbook or of LET stands for. (A parameter of a LAMBDA stands for itself: it is given where that is called.)</summary>
    static Node? Meant(Node? node)
    {
        for (int i = 0; i < 64; i++)
            switch (node)
            {
                case NameNode name: node = name.Inner; break;
                case ValueOnlyNode only: node = only.Inner; break;
                case LetNode let: node = let.Calculation; break;
                case LocalNode { Scope.Values: { } values } local when local.Index < values.Count: node = values[local.Index]; break;
                default: return node;
            }
        return null;
    }

    /// <summary>
    /// Whether the size of the array that a formula gives turns on nothing but the ranges and constants written in it, whatever the cells
    /// hold: =TEXT(A1:A5,"0") and =A1:A5*RAND() fill five cells. Once such a formula has been worked out here, its values may be in doubt,
    /// but the cells beside it are not (Calculator.DoubtOf). A formula that is not named here may be of another size, which is the safe side.
    /// Every array that Excel was asked for is held against this in FootprintTests.
    /// </summary>
    public static bool CertainSize(Node node, int depth = 0)
    {
        if (depth > 64) return false;
        if (OneCell(node)) return true;
        switch (node)
        {
            case ConstNode constant: return constant.Value.Kind == ValueKind.Array;
            case AreaRefNode area: return !WholeLines(area.Ref);
            case NameNode name: return CertainSize(name.Inner, depth + 1);
            case ValueOnlyNode only: return CertainSize(only.Inner, depth + 1);
            case UnaryNode unary: return CertainSize(unary.Operand, depth + 1);
            case BinaryNode:
                while (node is BinaryNode binary)
                {
                    if (!"+-*/^pm&=N<>LG".Contains(binary.Op) || !CertainSize(binary.Right, depth + 1)) return false;
                    node = binary.Left;
                }
                return CertainSize(node, depth + 1);
            case FuncNode call:
                // How many random numbers there are is written out, or the size is not certain.
                if (call.Def.Name == "RANDARRAY") return Array.TrueForAll(call.Args, given => given is MissingNode or ConstNode { Value.Kind: ValueKind.Number or ValueKind.Boolean });
                // The choices hand on arrays of different sizes, and which one turns on a value.
                bool each = call.Def.Name is "SORT" or "TRANSPOSE" ? call.Args.Length == 1 :
                    FunctionTable.AnswersForEach(call.Def) == -1 && call.Def.Name is not ("IF" or "IFS" or "IFERROR" or "IFNA" or "CHOOSE" or "SWITCH");
                return each && Array.TrueForAll(call.Args, given => given is MissingNode || CertainSize(given, depth + 1));
            default: return false;
        }
    }

    /// <summary>Whole columns or whole rows, of which a calculation reads the used part.</summary>
    static bool WholeLines(in RefTemplate r) =>
        r.Row0Fixed && r.Row1Fixed && r.Row0 == 0 && r.Row1 == Sheet.MaxRows - 1 || r.Col0Fixed && r.Col1Fixed && r.Col0 == 0 && r.Col1 == Sheet.MaxColumns - 1;

    /// <summary>The functions that need cells: of a list they give an error for each value (=COUNTIF({1,2,3},1) is three times #VALUE!).</summary>
    static readonly HashSet<string> needsCells = new(StringComparer.OrdinalIgnoreCase)
    {
        "AREAS", "COUNTBLANK", "COUNTIF", "COUNTIFS", "SUMIF", "SUMIFS", "AVERAGEIF", "AVERAGEIFS", "MAXIFS", "MINIFS", "SUBTOTAL", "RANK", "RANK.EQ", "RANK.AVG", "CELL",
        "DAVERAGE", "DCOUNT", "DCOUNTA", "DGET", "DMAX", "DMIN", "DPRODUCT", "DSTDEV", "DSTDEVP", "DSUM", "DVAR", "DVARP",
    };

    /// <summary>The functions that give back a range, and which of their arguments may be the one they give back. The others choose it.</summary>
    static readonly Dictionary<string, int> givesRange = new(StringComparer.OrdinalIgnoreCase)
    {
        ["OFFSET"] = 1 << 0, ["INDIRECT"] = 0, ["INDEX"] = 1 << 0, ["TAKE"] = 1 << 0, ["DROP"] = 1 << 0, ["TRIMRANGE"] = 1 << 0,
        ["XLOOKUP"] = 1 << 1 | 1 << 2 | 1 << 3, ["IF"] = 1 << 1 | 1 << 2, ["IFS"] = OddOnes, ["CHOOSE"] = Rest, ["IFERROR"] = 1 << 0 | 1 << 1, ["IFNA"] = 1 << 0 | 1 << 1,
        ["SWITCH"] = 0, ["REDUCE"] = 0,
    };

    /// <summary>
    /// Whether an argument is certain to be no list of ranges. OFFSET, INDIRECT and INDEX give one range for each value
    /// that chooses it, and some functions answer for each range of such a list: =SUMIF(INDIRECT(D1:D3),">0") fills three
    /// cells, and so does a running total by SUBTOTAL and OFFSET (the check of 9b1c951c, finding 1). A list of values is
    /// no list of ranges, but where the function needs <paramref name="cells"/> it gets an error for each of them.
    /// </summary>
    static bool OneRange(Node node, int depth, bool cells = false)
    {
        if (depth > 64) return false;
        switch (node)
        {
            case MissingNode: case CellRefNode: case AreaRefNode: case SingleNode: case SpillRefNode: return true;
            case ConstNode: case UnaryNode: case BinaryNode: return !cells || OneValue(node, depth + 1);
            case NameNode name: return OneRange(name.Inner, depth + 1, cells);
            case FuncNode call:
                if (cells && call.Def.Name is "IFERROR" or "IFNA") return OneValue(call, depth + 1);
                if (!givesRange.TryGetValue(call.Def.Name, out int handed)) return !cells || OneValue(call, depth + 1);        // values
                for (int i = 0; i < call.Args.Length; i++)
                {
                    if (!(Said(handed, i) ? OneRange(call.Args[i], depth + 1, cells) : OneValue(call.Args[i], depth + 1))) return false;
                }
                return true;
            default: return false;
        }
    }

    /// <summary>
    /// INDEX gives one cell when it is told a row and a column that are certain to be numbers from 1, or one of the
    /// two for a range of one column or one row. A 0, or a place left out, would give a whole row or column.
    /// </summary>
    static bool IndexGivesOne(FuncNode call, int depth)
    {
        var args = call.Args;
        if (args.Length > 2) return Place(args[1], depth) && Place(args[2], depth) && (args.Length == 3 || Place(args[3], depth));
        if (args.Length != 2 || args[0] is not AreaRefNode area) return false;
        return (OneColumn(area.Ref) || OneRow(area.Ref)) && Place(args[1], depth);
    }

    /// <summary>
    /// XLOOKUP gives one cell when it looks down one column and returns from one column, or along one row and returns
    /// from one row. A return range of several columns or rows would give a whole row or column of it.
    /// </summary>
    static bool LookupGivesOne(FuncNode call, int depth)
    {
        var args = call.Args;
        if (args.Length < 3 || args[1] is not AreaRefNode looked || args[2] is not AreaRefNode returned) return false;
        if (!OneValue(args[0], depth + 1)) return false;
        for (int i = 3; i < args.Length; i++) if (!OneValue(args[i], depth + 1)) return false;
        RefTemplate l = looked.Ref, r = returned.Ref;
        bool lookedColumn = OneColumn(l), lookedRow = OneRow(l);
        // A single cell to look in says nothing of the direction: the return range decides, and may be a row or a column.
        if (lookedColumn && lookedRow) return OneColumn(r) && OneRow(r);
        return (lookedColumn && OneColumn(r)) || (lookedRow && OneRow(r));
    }

    internal static bool OneColumn(in RefTemplate r) => r.Col0 == r.Col1 && r.Col0Fixed == r.Col1Fixed;
    internal static bool OneRow(in RefTemplate r) => r.Row0 == r.Row1 && r.Row0Fixed == r.Row1Fixed;

    /// <summary>A place in a list that is certain to be one number from 1: a number written out, or what MATCH found.</summary>
    static bool Place(Node node, int depth) => node switch
    {
        ConstNode constant => constant.Value.IsNumber && constant.Value.Number >= 1,
        FuncNode call when call.Def.Name is "MATCH" or "XMATCH" => OneValue(call, depth + 1),
        _ => false,
    };
}
internal sealed partial class Calculator
{
    readonly List<DoubtRoom> doubts = [];
    readonly Dictionary<(Sheet Sheet, int Row, int Col), DoubtRoom> doubtOf = [];
    readonly List<int> stepCols = [], stepRows = [];
    /// <summary>Rooms to be measured again, some of them gone since (DoubtRoom.Stale), and rooms met in one search.</summary>
    readonly List<DoubtRoom> stale = [], met = [];
    int staleDoubts;
    /// <summary>How many rooms and wanted ranges were looked at, for a test that their number does not grow with the square of the rows.</summary>
    internal long SpansLookedAt;
    /// <summary>Rooms measured again since the workbook was made, for the same tests.</summary>
    internal long RoomsMeasured;
    /// <summary>A calculation is marking what the changes since the last one reach (DoubtsTouched).</summary>
    bool opening;
    /// <summary>
    /// The cells that arrays fill, or the rooms, have changed since the formulas that make references as they are
    /// worked out were last marked (Recalculate). Such formulas are worked out again until nothing changes any more:
    /// a chain of lists, each made from the size of the one before by INDIRECT, takes a round for every list. That
    /// comes to an end, because each array may change its shape, and its doubt, only so often in one calculation.
    /// </summary>
    bool shapesChanged;
    /// <summary>
    /// How often the doubt of one array formula may change in one calculation. Formulas that read each other's rooms
    /// could hand a doubt round that rests on nothing any more, each letting go of it as the next takes it on. After
    /// this many changes the doubt stays, over all the formula could reach, until the next calculation.
    /// </summary>
    internal int MostDoubtTurns = 16;
    Dictionary<(Sheet Sheet, int Row, int Col), int>? doubtTurns;
    readonly List<DoubtRoom> fixedDoubts = [];
    /// <summary>The array formulas whose doubt was lifted as this calculation started: they are worked out first.</summary>
    readonly List<(Sheet Sheet, int Row, int Col)> reopened = [];

    /// <summary>
    /// Whether the empty cell is one that an array formula wants and cannot fill, or could fill and has no result to
    /// rely on. It is then no blank like others: a result may belong there, and nothing here can say which. Whatever
    /// reads it takes the doubt on.
    /// </summary>
    internal bool InRoom(Sheet sheet, int row, int col) => DoubtAt(sheet, row, col, null) != Doubt.None;

    /// <summary>
    /// What an empty cell's doubt is to the formula that reads it. The formula's own array is no doubt to itself: if
    /// that array fills the cell the formula reads, the two make a ring, and that is found when the array is written;
    /// if it does not, the cell is a blank. Counted, the doubt would keep itself alive when its cause has gone.
    /// </summary>
    internal Doubt DoubtAt(Sheet sheet, int row, int col, EvalContext? reader)
    {
        Doubt found = sheet.Wanted != null && InWantedRange(sheet, row, col, reader) ? Doubt.Viewing : Doubt.None;
        if (sheet.Rooms == null) return found;
        SpansLookedAt += sheet.Rooms.GroupCount;
        foreach (var d in sheet.Rooms.Over(row, row, col, col))
        {
            SpansLookedAt++;
            if (!d.Holds(row, col) || IsReader(reader, d)) continue;
            found |= d.Kind;
            if (reader != null) d.Read = true;
        }
        return found;
    }

    /// <summary>Whether a range holds an empty cell of a room that goes on through what other arrays fill (DoubtRoom.Through).</summary>
    static bool BlankIn(DoubtRoom room, in RangeArea area)
    {
        int first = Math.Max(area.Row0, room.Row), right = Math.Min(area.Col1, room.ColEnd);
        for (int c = Math.Max(area.Col0, room.Col); c <= right; c++)
        {
            int last = Math.Min(area.Row1, room.Limit(c));
            if (first > last) return false;         // nor does the room reach further down in a column to the right
            var column = area.Sheet.ColOrNull(c);
            if (column == null || last >= column.Capacity) return true;
            for (int r = first; r <= last; r++)
            {
                int empty = column.Kinds.AsSpan(r, last - r + 1).IndexOf((byte)0);
                if (empty < 0) break;
                r += empty;
                if (!column.HasFormula(r)) return true;
            }
        }
        return false;
    }

    static bool IsReader(EvalContext? reader, CellSpan span) =>
        reader != null && reader.Row == span.Row && reader.Col == span.Col && ReferenceEquals(reader.Sheet, span.Sheet);

    /// <summary>The doubt of every such cell in a range (DoubtAt). Asked by a formula that reads the range.</summary>
    internal Doubt DoubtIn(in RangeArea area, EvalContext reader)
    {
        Doubt found = area.Sheet.Wanted != null && WantedRangeIn(area, reader) ? Doubt.Viewing : Doubt.None;
        if (area.Sheet.Rooms == null) return found;
        SpansLookedAt += area.Sheet.Rooms.GroupCount;
        SpanGroup? group = null;
        int count = 0;
        var rooms = area.Sheet.Rooms.Over(area.Row0, area.Row1, area.Col0, area.Col1);
        while (rooms.MoveNext())
        {
            SpansLookedAt++;
            var d = rooms.Current;
            if (!d.Meets(area) || IsReader(reader, d) || (d.Through && !BlankIn(d, area))) continue;
            found |= d.Kind;
            d.Read = true;
            // A long range over thousands of rooms, once for every row of a running total: the rooms of a group are all
            // of one kind, so the others add nothing. All of them count as read from now on.
            if (!ReferenceEquals(d.Group, group)) { group = d.Group!; count = 0; }
            if (!group!.AllRead && ++count < 64) continue;
            group.AllRead = true;
            rooms.LeaveGroup();
        }
        return found;
    }

    /// <summary>
    /// A range whose empty cells are no blanks to rely on (InRoom), for the page. Column is that of the formula, which stands
    /// in the first row of the range, or, where the rooms of several formulas were joined, in the nearest row above a cell
    /// that holds one; -1 where no one formula can be named. Known: an array formula wants this range and no other, and
    /// cannot fill it.
    /// </summary>
    internal readonly record struct DoubtfulRange(Sheet Sheet, int Column, int Col, int ColEnd, int Row, int RowEnd, bool Known);

    /// <summary>
    /// Every such range. The page keeps them, because an analysis that reads an empty cell takes it for a missing value
    /// (review of 1.4.0, finding 10). Rooms that lie one below another in the same columns, with their formulas in one
    /// column, are joined: a column of lookups has as many as it has rows. More than <paramref name="most"/> of one kind on
    /// one worksheet are told by their columns (ByColumns).
    /// </summary>
    internal List<DoubtfulRange> DoubtfulRanges(int most = 2000)
    {
        List<DoubtfulRange> ranges = [], given = [];
        foreach (var b in wanting)
            if (b.Sized && b.Sheet.Shelf == null && !b.Sheet.Gone)
                ranges.Add(new(b.Sheet, b.Col, b.Col, Math.Min(b.LastCol, Sheet.MaxColumns - 1), b.Row, Math.Min(b.LastRow, Sheet.MaxRows - 1), true));
        Give(ranges, given, most);
        ranges.Clear();
        foreach (var d in doubts)
        {
            if (d.Sheet.Shelf != null || d.Sheet.Gone) continue;
            for (int i = 0; i < d.StepCols.Length; i++)
            {
                int end = i + 1 < d.StepCols.Length ? d.StepCols[i + 1] - 1 : d.ColEnd;
                // Nothing but the cell of the formula itself.
                if (d.StepRows[i] == d.Row && end == d.Col) continue;
                ranges.Add(new(d.Sheet, d.Col, d.StepCols[i], end, d.Row, d.StepRows[i], false));
            }
        }
        Give(ranges, given, most);
        return given;
    }

    /// <summary>The ranges of one kind in their order, those of unknown size joined, and too many of a worksheet by columns.</summary>
    static void Give(List<DoubtfulRange> ranges, List<DoubtfulRange> given, int most)
    {
        ranges.Sort(static (a, b) =>
        {
            int order = a.Sheet.Index.CompareTo(b.Sheet.Index);
            if (order == 0) order = a.Column.CompareTo(b.Column);
            if (order == 0) order = a.Col.CompareTo(b.Col);
            if (order == 0) order = a.ColEnd.CompareTo(b.ColEnd);
            return order == 0 ? a.Row.CompareTo(b.Row) : order;
        });
        for (int i = 0; i < ranges.Count;)
        {
            var sheet = ranges[i].Sheet;
            int first = given.Count;
            for (; i < ranges.Count && ReferenceEquals(ranges[i].Sheet, sheet); i++)
            {
                var range = ranges[i];
                if (given.Count > first && given[^1] is var last && !range.Known && range.Column == last.Column &&
                    range.Col == last.Col && range.ColEnd == last.ColEnd && range.Row <= last.RowEnd + 1)
                    given[^1] = last with { RowEnd = Math.Max(last.RowEnd, range.RowEnd) };
                else given.Add(range);
            }
            if (given.Count - first <= most) continue;
            var columns = ByColumns(given.GetRange(first, given.Count - first));
            given.RemoveRange(first, given.Count - first);
            given.AddRange(columns);
        }
    }

    /// <summary>
    /// Many ranges of one worksheet and one kind, told by columns: from the first row that one of them has in a column to the
    /// last, neighbouring columns with the same rows together. So every column still ends where its last range does, and a
    /// column beside them is left alone (second review of 1.4.0, finding 7); the cells between two ranges are taken in, which
    /// is the safe side.
    /// </summary>
    static List<DoubtfulRange> ByColumns(List<DoubtfulRange> ranges)
    {
        const int Columns = Sheet.MaxColumns, None = -2;
        // A tree over the columns. A range is entered at the few nodes that make up its columns; a column has all that was
        // entered at its own node and at those above it.
        var nodes = new (int Row, int RowEnd, int Column)[2 * Columns];
        Array.Fill(nodes, (int.MaxValue, -1, None));
        static void Take(ref (int Row, int RowEnd, int Column) all, (int Row, int RowEnd, int Column) one)
        {
            all.Row = Math.Min(all.Row, one.Row);
            all.RowEnd = Math.Max(all.RowEnd, one.RowEnd);
            if (one.Column != None) all.Column = all.Column == None || all.Column == one.Column ? one.Column : -1;
        }
        foreach (var range in ranges)
        {
            // The formula of a range of known size stands in its first row, and here that is the first row of many.
            var one = (range.Row, range.RowEnd, range.Known ? -1 : range.Column);
            for (int a = range.Col + Columns, b = range.ColEnd + Columns + 1; a < b; a >>= 1, b >>= 1)
            {
                if ((a & 1) != 0) Take(ref nodes[a++], one);
                if ((b & 1) != 0) Take(ref nodes[--b], one);
            }
        }
        var joined = new List<DoubtfulRange>();
        for (int c = 0; c < Columns; c++)
        {
            var all = (Row: int.MaxValue, RowEnd: -1, Column: None);
            for (int node = c + Columns; node > 0; node >>= 1) Take(ref all, nodes[node]);
            if (all.RowEnd < 0) continue;
            if (joined.Count > 0 && joined[^1] is var last && last.ColEnd == c - 1 && (last.Row, last.RowEnd, last.Column) == all) joined[^1] = last with { ColEnd = c };
            else joined.Add(new(ranges[0].Sheet, all.Column, c, c, all.Row, all.RowEnd, ranges[0].Known));
        }
        return joined;
    }

    /// <summary>Whether a range holds an empty cell.</summary>
    static bool HoldsBlank(in RangeArea area)
    {
        for (int c = area.Col0; c <= area.Col1; c++)
        {
            var column = area.Sheet.ColOrNull(c);
            if (column == null || area.Row1 >= column.Capacity) return true;
            if (column.Kinds.AsSpan(area.Row0, area.Row1 - area.Row0 + 1).IndexOf((byte)0) >= 0) return true;
        }
        return false;
    }

    void AddDoubt(DoubtRoom room, bool tell = true)
    {
        room.Index = doubts.Count;
        doubts.Add(room);
        doubtOf[(room.Sheet, room.Row, room.Col)] = room;
        (room.Sheet.Rooms ??= new SpanIndex<DoubtRoom>()).Add(room);
        Reach(room, tell);
    }

    /// <summary>The arrays with cells in a room of another formula (Reach), and those of them whose room is gone or another now.</summary>
    readonly HashSet<SpillArea> reached = [];
    readonly List<SpillArea> loose = [], inReach = [];

    /// <summary>
    /// An array formula whose size is not known could reach cells that another array fills. In Excel the first of the two to come
    /// has them, and the other has no room; which was first is not to be seen in the formulas. So the array that fills them here is
    /// for viewing only for as long, as beside one whose size is known (SettleContests), and with it whatever reads it. (Random
    /// workbooks of 30 December 2026: such an array was for use or not calculated, by the order of the edits.) A room that a file's
    /// #SPILL! left open makes no such claim: Excel itself has given its formula no cells.
    /// </summary>
    void Reach(DoubtRoom room, bool tell)
    {
        if (room.Sheet.Spills.Count == 0 || room.OneRange || room.Pending) return;
        foreach (var area in room.Sheet.Spills.Over(room.Row, room.LastRow, room.Col, room.ColEnd))
            if ((area.ReachedBy is not { } other || area.Loose || other.Row == room.Row && other.Col == room.Col) &&
                Reaches(room, area.Row, area.Col, area.Rows, area.Cols) && IsDynamic(area)) inReach.Add(area);
        foreach (var area in inReach) SetReachedBy(area, room, tell);
        inReach.Clear();
    }

    static bool Reaches(DoubtRoom room, int row, int col, int rows, int cols) =>
        (room.Row != row || room.Col != col) && !room.OneRange && !room.Pending && room.Meets(new RangeArea(room.Sheet, row, col, row + rows - 1, col + cols - 1));

    /// <summary>A room of another formula that reaches one of these cells, which an array formula in the first of them fills; null when none does.</summary>
    static DoubtRoom? RoomOver(Sheet sheet, int row, int col, int rows, int cols)
    {
        if (sheet.Rooms == null) return null;
        foreach (var room in sheet.Rooms.Over(row, row + rows - 1, col, col + cols - 1))
            if (Reaches(room, row, col, rows, cols)) return room;
        return null;
    }

    /// <summary>True when the array is for viewing only from now on, or no longer, and its formula has been marked, to be stored again as it now stands.</summary>
    bool SetReachedBy(SpillArea area, DoubtRoom? room, bool tell = true)
    {
        bool was = area.Contested;
        // One takes the place of another: it may rest on this very array (Rederive).
        if (was && room is { Own: false } && !(area.ReachedBy is { } other && other.Row == room.Row && other.Col == room.Col)) lost = true;
        area.ReachedBy = room;
        area.Loose = false;
        if (room != null) reached.Add(area); else reached.Remove(area);
        return tell && was != area.Contested && MarkArray(area);
    }

    /// <summary>
    /// The room is gone, or another now: the arrays that it reached and <paramref name="now"/> does not are worked out again (LookAgain),
    /// also one that another room reaches. That other room may be there only because its formula reads this very array: worked out
    /// again, with whatever reads it, such a doubt finds nothing left to rest on.
    /// </summary>
    void Loosen(DoubtRoom room, DoubtRoom? now = null)
    {
        if (reached.Count == 0) return;
        foreach (var area in room.Sheet.Spills.Over(room.Row, room.LastRow, room.Col, room.ColEnd))
            if (area is { ReachedBy: not null, Loose: false } && Reaches(room, area.Row, area.Col, area.Rows, area.Cols) &&
                (now == null || !Reaches(now, area.Row, area.Col, area.Rows, area.Cols))) { area.Loose = true; loose.Add(area); }
    }

    /// <summary>True when one of them has been marked.</summary>
    bool LookAgain()
    {
        bool marked = false;
        foreach (var area in loose)
        {
            if (!area.Loose) continue;      // reached by the formula's new room, or gone
            SetReachedBy(area, RoomOver(area.Sheet, area.Row, area.Col, area.Rows, area.Cols), tell: false);
            marked |= MarkArray(area);
        }
        loose.Clear();
        return marked;
    }

    /// <summary>
    /// A doubt may rest on nothing but itself by now: its formula was worked out once more while it was cast, and is in doubt still;
    /// or it took the place of another over an array; or a contest for cells has ended (Rederive).
    /// </summary>
    bool lost;
    int rederived;
    long doubtsBefore;

    /// <summary>
    /// Doubts can rest on one another: a formula reads the cells of an array that is for viewing only because the room of that
    /// very formula reaches it. When a calculation starts, whatever is marked casts no doubt until it has been worked out, and such
    /// a ring dissolves (DoubtsTouched). Where what it had rested on may have ended only later, while the calculation ran, every
    /// doubt that could rest on others is taken back once more, and only those come again that rest on something: until the same ones
    /// come as before. True when they have been taken back.
    /// </summary>
    bool Rederive()
    {
        if (!lost) return false;
        lost = false;
        if (reached.Count == 0 && !RoomsRead || doubts.TrueForAll(static d => d.Own)) return false;
        long all = DoubtsAsOne();
        if (rederived != 0 && all == doubtsBefore || ++rederived > MostRederived) return false;
        doubtsBefore = all;
        opening = true;
        foreach (var room in doubts.ToArray())
        {
            if (room.Fixed || room.Own || !doubtOf.TryGetValue((room.Sheet, room.Row, room.Col), out var now) || !ReferenceEquals(now, room)) continue;
            RemoveDoubt(room);
            var column = room.Sheet.ColOrNull(room.Col);
            if (column == null || room.Row >= column.Capacity || !column.HasFormula(room.Row) || PlacementAt(room.Sheet, room.Row, room.Col) is not { } p) continue;
            MarkCell(p, room.Row);
            reopened.Add((room.Sheet, room.Row, room.Col));
        }
        // INDIRECT and OFFSET may read those arrays too, and a ring may go through them: =COUNTBLANK(INDIRECT("E12:F12")).
        MarkRunTimeReaders();
        Propagate();
        opening = false;
        return true;
    }

    /// <summary>The formulas that make their references as they are worked out: nothing says which cells they read.</summary>
    void MarkRunTimeReaders()
    {
        foreach (var definition in book.Formulas.RunTimeReaders)
            foreach (var p in definition.Placements) MarkRows(p, 0, Sheet.MaxRows - 1);
    }

    internal int MostRederived = 5;

    /// <summary>The doubts as one number, whatever the order in which they were cast: another number says that they are others.</summary>
    long DoubtsAsOne()
    {
        long all = 0;
        foreach (var d in doubts)
        {
            long one = Mixed(Mixed(d.Sheet.Index, d.Row), d.Col);
            one = Mixed(Mixed(one, (long)d.Kind), d.ColEnd);
            for (int i = 0; i < d.StepCols.Length; i++) one = Mixed(Mixed(one, d.StepCols[i]), d.StepRows[i]);
            all += one;
        }
        foreach (var area in reached) all += Mixed(Mixed(Mixed(area.Sheet.Index, area.Row), area.Col), -1);
        return all;
        static long Mixed(long a, long b)
        {
            ulong x = unchecked((ulong)a * 0x9E3779B97F4A7C15UL + (ulong)b + 0x632BE59BD9B4E019UL);
            x ^= x >> 29;
            x *= 0xBF58476D1CE4E5B9UL;
            return (long)(x ^ x >> 32);
        }
    }

    bool MarkArray(SpillArea area)
    {
        if (!ReferenceEquals(area.Sheet.SpillAnchoredAt(area.Row, area.Col), area) || PlacementAt(area.Sheet, area.Row, area.Col) is not { } p) return false;
        MarkCell(p, area.Row);
        return true;
    }

    bool IsDynamic(SpillArea area) => PlacementAt(area.Sheet, area.Row, area.Col)?.Definition.Kind == FormulaKind.Dynamic;

    /// <summary>Every room goes, and nobody is told.</summary>
    void ClearDoubts()
    {
        foreach (var d in doubts) d.Sheet.Rooms = null;
        foreach (var area in reached) (area.ReachedBy, area.Loose) = (null, false);
        reached.Clear();
        loose.Clear();
        doubts.Clear();
        doubtOf.Clear();
        stale.Clear();
        staleDoubts = 0;
    }

    /// <summary>A room is to be measured again.</summary>
    void MakeStale(DoubtRoom room)
    {
        if (room.Stale) return;
        room.Stale = true;
        staleDoubts++;
        stale.Add(room);
    }

    /// <summary>
    /// Brings the doubt an array formula casts in line with what its cell shows now. A formula that may give an array
    /// and shows no result to rely on (not calculated, a ring, no room, on hold, for viewing only) may be an array of
    /// any size in Excel, or after its hold is released; so the empty cells it could reach are no blanks to rely on,
    /// and whatever reads one takes the formula's doubt on (second review of 19080dc2, finding 1). It is decided
    /// from what the workbook holds now, never from what the formula filled before, so that a workbook changed step
    /// by step shows what the same workbook built afresh shows.
    /// </summary>
    void SettleDoubt(Sheet sheet, Column column, int row, int col, FormulaDefinition definition)
    {
        // An ordinary formula has one value; an old array formula and one that is not read have the range they came with.
        if (definition.Kind != FormulaKind.Dynamic && !HasRange(sheet, row, col, definition)) return;
        // Marked again while it was being stored: it is settled when it has been worked out again.
        if (column.IsDirty(row)) return;
        Doubt kind = DoubtOf(sheet, column, row, col, definition);
        if (kind != Doubt.None && definition.Kind == FormulaKind.Dynamic && definition.FillsOneCell) kind = Doubt.None;
        doubtOf.TryGetValue((sheet, row, col), out var old);
        if (kind == Doubt.None && old == null) return;
        if (old is { Fixed: true }) return;
        if (kind == Doubt.None && DoubtTurn(sheet, row, col))
        {
            if (RemoveDoubt(old!) || loose.Count != 0) Propagate();
            return;
        }
        var room = Measure(sheet, row, col, kind);
        // On hold, or with a function whose results are for viewing only or that is not calculated, and not because of what it reads. A
        // ring always rests on others.
        room.Own = (kind & Doubt.Circular) == 0 && ((column.Flags![row] & (byte)CellFlags.Held) != 0 || !ctx.TaintedByInput || kind == Doubt.Viewing && ctx.TaintedByFunction);
        if (old != null)
        {
            if (old.Kind == kind && old.SameCells(room))
            {
                old.Through = room.Through;
                if (old.Stale) { old.Stale = false; staleDoubts--; }
                old.Own = room.Own;
                lost |= !room.Own;
                return;
            }
            if (!DoubtTurn(sheet, row, col)) room = FixedRoom(sheet, row, col, kind | old.Kind, room.OwnRows, room.OwnCols);
            lost |= !room.Own;
            RemoveDoubt(old);
        }
        PutDoubt(room);
    }

    void PutDoubt(DoubtRoom room)
    {
        AddDoubt(room);
        shapesChanged = true;
        SpreadDoubt(room);
        Propagate();
    }

    /// <summary>A doubt that has changed too often in this calculation: everything to the right of the formula and below it, until the next one.</summary>
    DoubtRoom FixedRoom(Sheet sheet, int row, int col, Doubt kind, int ownRows, int ownCols)
    {
        var room = new DoubtRoom
        {
            Sheet = sheet, Row = row, Col = col, Kind = kind | Doubt.Viewing, OwnRows = ownRows, OwnCols = ownCols,
            ColEnd = Sheet.MaxColumns - 1, StepCols = [col], StepRows = [Sheet.MaxRows - 1], Fixed = true,
        };
        fixedDoubts.Add(room);
        book.NotCalculated.Add(NoEnd);
        return room;
    }

    /// <summary>
    /// A doubt that would not settle was fixed for the calculation it happened in (SettleDoubt). The next
    /// one starts with the formula's room as it is.
    /// </summary>
    void ReleaseFixedDoubts()
    {
        if (fixedDoubts.Count == 0) return;
        foreach (var d in fixedDoubts)
        {
            if (!doubtOf.TryGetValue((d.Sheet, d.Row, d.Col), out var now) || !ReferenceEquals(now, d)) continue;
            // Taken away here, with its readers marked; the formula is worked out again, and casts its doubt anew if there is one.
            RemoveDoubt(d);
            var column = d.Sheet.ColOrNull(d.Col);
            if (column == null || d.Row >= column.Capacity || !column.HasFormula(d.Row)) continue;
            var p = book.Formulas.Definition(column.Formulas![d.Row] - 1).FindPlacement(d.Sheet, d.Col);
            if (p != null) MarkCell(p, d.Row);
        }
        fixedDoubts.Clear();
    }

    static bool HasRange(Sheet sheet, int row, int col, FormulaDefinition definition) =>
        definition.Kind is FormulaKind.Fixed or FormulaKind.NotRead && sheet.Spills.Count != 0 && sheet.SpillAnchoredAt(row, col) != null;

    /// <summary>Counts a change of the formula's doubt. False when it has changed too often in this calculation.</summary>
    bool DoubtTurn(Sheet sheet, int row, int col)
    {
        doubtTurns ??= [];
        ref int turns = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(doubtTurns, (sheet, row, col), out _);
        return ++turns <= MostDoubtTurns;
    }

    /// <summary>
    /// What a formula's cell says of the array it may give. An array that only lacks room has a size, and that size is
    /// the range it wants (InWantedRange): nothing further is in doubt. One that lacks room and rests on something for
    /// viewing only may be of another size, like any other for viewing only, unless its size is certain (Shape.CertainSize).
    /// </summary>
    Doubt DoubtOf(Sheet sheet, Column column, int row, int col, FormulaDefinition definition)
    {
        if (column.Kinds[row] == (byte)ValueKind.Error)
        {
            if (column.IsCircular(row)) return Doubt.Circular;
            if (column.IsNotCalculated(row)) return Doubt.NotCalculated;
        }
        if (column.Flags == null || (column.Flags[row] & Column.TaintMask) == 0) return Doubt.None;
        // An array that fills cells which another one wants would be of this size, or have no room at all: its own cells are in doubt, and no others.
        if (contested.Count + reached.Count != 0 && sheet.SpillAnchoredAt(row, col) is { Contested: true, Sure: true }) return Doubt.None;
        if (sized != 0 && column.Kinds[row] == (byte)ValueKind.Error && column.Numbers[row] == (double)ErrorCode.Spill &&
            wantingAt.TryGetValue((sheet, row, col), out var b) && b.Sized && b.Sure) return Doubt.None;
        return definition.Kind == FormulaKind.Dynamic && SizedHere(sheet, column, row, col) && definition.SizeIsCertain ? Doubt.None : Doubt.Viewing;
    }

    /// <summary>
    /// The array shows the size that it was found to have here: worked out here, or held against the file's result, which is of the same
    /// size; or it has no room for that many cells. On hold it shows what the file gave it.
    /// </summary>
    bool SizedHere(Sheet sheet, Column column, int row, int col)
    {
        var state = (CellFlags)column.Flags![row];
        if ((state & CellFlags.Held) != 0) return false;
        if (column.Kinds[row] == (byte)ValueKind.Error && column.Numbers[row] == (double)ErrorCode.Spill && wantingAt.TryGetValue((sheet, row, col), out var wants)) return wants.Sized;
        return (state & CellFlags.Saved) == 0 || sheet.SpillAnchoredAt(row, col) is { FromFile: false };
    }

    /// <summary>The formula's doubt is cast no longer. True when a formula had taken it on and has been marked.</summary>
    bool RemoveDoubt(DoubtRoom room)
    {
        var last = doubts[^1];
        doubts[room.Index] = last;
        last.Index = room.Index;
        doubts.RemoveAt(doubts.Count - 1);
        doubtOf.Remove((room.Sheet, room.Row, room.Col));
        bool read = room.WasRead;
        room.Sheet.Rooms!.Remove(room);
        if (room.Sheet.Rooms.Count == 0) room.Sheet.Rooms = null;
        Loosen(room);
        shapesChanged = true;
        if (room.Stale) { room.Stale = false; staleDoubts--; }
        if (!read) return false;
        SpreadDoubt(room);
        return true;
    }

    void RemoveDoubtAt(Sheet sheet, int row, int col)
    {
        if (doubts.Count != 0 && doubtOf.TryGetValue((sheet, row, col), out var room)) RemoveDoubt(room);
    }

    /// <summary>Which cells an array formula at this cell could reach, as the worksheet stands.</summary>
    DoubtRoom Measure(Sheet sheet, int row, int col, Doubt kind)
    {
        var own = sheet.Spills.Count == 0 ? null : sheet.SpillAnchoredAt(row, col);
        var room = new DoubtRoom { Sheet = sheet, Row = row, Col = col, Kind = kind, OwnRows = own?.Rows ?? 1, OwnCols = own?.Cols ?? 1 };
        if (book.Formulas.Definition(sheet.Columns[col]!.Formulas![row] - 1).Kind != FormulaKind.Dynamic)
        {
            // Only a cell of the range that has been emptied since can be in doubt.
            room.ColEnd = col + room.OwnCols - 1;
            room.StepCols = [col];
            room.StepRows = [row + room.OwnRows - 1];
            room.OneRange = true;
            return room;
        }
        // A file gives #SPILL! as its result, and what stands in the way may stand anywhere in the range that it wants: how large
        // that is will be known when it has been worked out here (SavedWithoutRoom).
        if (wantingAt.TryGetValue((sheet, row, col), out var pending) && !pending.Sized)
        {
            room.ColEnd = Sheet.MaxColumns - 1;
            room.StepCols = [col];
            room.StepRows = [Sheet.MaxRows - 1];
            room.Through = room.Pending = true;
            return room;
        }
        stepCols.Clear();
        stepRows.Clear();
        var columns = sheet.Columns;
        int limit = Sheet.MaxRows - 1, c = col;
        bool met = false;
        for (; c < columns.Length; c++)
        {
            var column = columns[c];
            if (column != null)
            {
                bool ownColumn = c < col + room.OwnCols;
                // The formula's row holds something here: no array reaches past it.
                if (!ownColumn && row < column.Capacity && (column.Kinds[row] != 0 || column.HasFormula(row)))
                {
                    if (FilledBy(sheet, column, row, c) == null) { met = true; break; }
                    room.Through = true;
                }
                int first = FirstInTheWay(sheet, column, c, ownColumn ? row + room.OwnRows : row + 1, limit, ref room.Through);
                if (first >= 0) limit = first - 1;
            }
            if (stepRows.Count == 0 || stepRows[^1] != limit) { stepCols.Add(c); stepRows.Add(limit); }
        }
        room.ColEnd = met ? c - 1 : Sheet.MaxColumns - 1;
        room.StepCols = stepCols.ToArray();
        room.StepRows = stepRows.ToArray();
        return room;
    }

    /// <summary>The first row from one to another, both counted, in which the column holds a value or a formula; -1 when none does.</summary>
    static int FirstHeld(Column column, int from, int to)
    {
        if (to >= column.Capacity) to = column.Capacity - 1;
        if (from > to) return -1;
        int first = column.Kinds.AsSpan(from, to - from + 1).IndexOfAnyExcept((byte)0);
        if (first == 0) return from;
        if (column.Formulas != null)
        {
            // A formula not yet worked out holds nothing yet, and stands there all the same.
            int formula = column.Formulas.AsSpan(from, (first < 0 ? to - from + 1 : first)).IndexOfAnyExcept(0);
            if (formula >= 0) return from + formula;
        }
        return first < 0 ? -1 : from + first;
    }

    /// <summary>The dynamic array that fills the cell; null for a cell that holds anything else, the cell of the formula itself among them.</summary>
    SpillArea? FilledBy(Sheet sheet, Column column, int row, int col) =>
        sheet.Spills.Count != 0 && FilledByArray(column, row) && sheet.SpillAt(row, col) is { } area && IsDynamic(area) ? area : null;

    static bool FilledByArray(Column column, int row) => column.Flags != null && (column.Flags[row] & (byte)CellFlags.Spilled) != 0 && !column.HasFormula(row);

    /// <summary>The first row from one to another, both counted, in which the column holds what no array gets past; -1 when none does. Through: cells that a dynamic array fills lie before it.</summary>
    int FirstInTheWay(Sheet sheet, Column column, int col, int from, int to, ref bool through)
    {
        int r = FirstHeld(column, from, to);
        while (r >= 0 && FilledBy(sheet, column, r, col) is { } area)
        {
            through = true;
            int last = Math.Min(area.LastRow, to);
            do r++; while (r <= last && FilledByArray(column, r));
            r = FirstHeld(column, r, to);
        }
        return r;
    }

    /// <summary>Marks whatever reads a cell of the room.</summary>
    void SpreadDoubt(DoubtRoom room)
    {
        var sheet = room.Sheet;
        int last = Math.Min(room.ColEnd, sheet.Dependents.Length - 1);
        for (int c = room.Col; c <= last; c++)
        {
            if (sheet.Dependents[c] == null) continue;
            int first = c < room.Col + room.OwnCols ? room.Row + room.OwnRows : room.Row, end = room.Limit(c);
            if (first <= end) SpreadColumn(sheet, c, first, end);
        }
        // A reference across many columns is listed once for the worksheet: it is asked once here, at the first
        // column of the room it covers, where the room is deepest.
        var many = sheet.DependentsOfManyColumns;
        for (int i = 0; i < many.Count; i++)
        {
            var p = many[i].Placement;
            var reference = p.Definition.Refs[many[i].Ref];
            if (!reference.Columns(p.Col, out int c0, out int c1)) continue;
            int left = Math.Max(c0, room.Col);
            if (left > Math.Min(c1, room.ColEnd)) continue;
            if (reference.DependentRows(p.Col, left, room.Row, room.Limit(left), out int lo, out int hi)) MarkRows(p, lo, hi);
        }
    }

    /// <summary>
    /// Cells have changed or are to be worked out again. When a calculation starts, an array formula among them casts
    /// no doubt until it has been worked out: the formulas that took its doubt on are worked out without it first,
    /// so that a doubt which rests on nothing but itself does not last (a formula that reads what reads a cell of its
    /// own room). Later in the calculation the room stays until the formula is settled again: its readers would
    /// otherwise wake the formula, and the formula them, without end. A room that the cells touch is measured again
    /// when the marking is done.
    /// </summary>
    void DoubtsTouched(Run run)
    {
        if (run.Sheet.Rooms == null) return;
        // The cell below the last one of a room ends it, or the one to its right, and either may be empty now: the
        // search starts a row higher and a column further left.
        SpansLookedAt += run.Sheet.Rooms.GroupCount;
        foreach (var d in run.Sheet.Rooms.Over(Math.Max(run.Row0 - 1, 0), run.Row1, run.Col - 1, run.Col)) met.Add(d);
        SpansLookedAt += met.Count;
        foreach (var d in met)
        {
            if (opening && run.Col == d.Col && run.Row0 <= d.Row)
            {
                var column = d.Sheet.ColOrNull(d.Col);
                bool gone = column == null || d.Row >= column.Capacity || !column.HasFormula(d.Row);
                if (gone || column!.IsDirty(d.Row))
                {
                    if (!gone) reopened.Add((d.Sheet, d.Row, d.Col));
                    RemoveDoubt(d);
                    continue;
                }
            }
            if (d.Stale || d.Fixed || d.OneRange) continue;
            // An empty cell of the room may hold something now, or the cell that ended the room may be empty.
            if (run.Col <= d.ColEnd ? run.Row0 <= d.Limit(run.Col) + 1 : run.Row0 <= d.Row) MakeStale(d);
        }
        met.Clear();
    }

    /// <summary>
    /// The rooms that end at an array's cells, or go on through them, are measured again, as they are when an array fills
    /// cells for the first time: it has filled a cell of its own again that an edit had emptied, which had made the
    /// rooms beside it larger.
    /// </summary>
    void RoomsBeside(Sheet sheet, int row, int col, int rows, int cols)
    {
        for (int j = 0; j < cols; j++) DoubtsTouched(new Run(sheet, col + j, row, row + rows - 1));
        if (staleDoubts != 0 && RefreshDoubts()) Propagate();
    }

    /// <summary>Measures again the rooms that changed cells touch. True when a room has changed and its readers have been marked.</summary>
    bool RefreshDoubts()
    {
        bool spread = false;
        for (int i = 0; i < stale.Count; i++)
        {
            var d = stale[i];
            if (!d.Stale) continue;         // gone since, or settled
            d.Stale = false;
            staleDoubts--;
            var now = Measure(d.Sheet, d.Row, d.Col, d.Kind);
            RoomsMeasured++;
            if (d.SameCells(now)) { d.Through = now.Through; continue; }
            bool read = d.WasRead;
            now.Read = read;
            now.Own = d.Own;
            now.Index = d.Index;
            doubts[d.Index] = now;
            doubtOf[(d.Sheet, d.Row, d.Col)] = now;
            d.Sheet.Rooms!.Remove(d);
            d.Sheet.Rooms.Add(now);
            Loosen(d, now);
            Reach(now, tell: true);
            if (read) SpreadDoubt(d);
            SpreadDoubt(now);
            spread = true;
            shapesChanged = true;
        }
        stale.Clear();
        staleDoubts = 0;
        return spread;
    }

    /// <summary>
    /// Rows, columns or worksheets have changed: the rooms are made anew from what the cells show. Whatever reads a
    /// cell of a room is worked out again; and where a formula had taken a doubt on whose room has moved or gone, so
    /// is every formula, because nothing says which it was.
    /// </summary>
    void RemakeDoubts(Sheet? gone, bool quiet = false)
    {
        bool read = false;
        foreach (var d in doubts) read |= d.WasRead;
        HashSet<SpillArea>? before = reached.Count == 0 ? null : [.. reached];
        ClearDoubts();
        foreach (var definition in book.Formulas.All)
        {
            if (definition.Kind == FormulaKind.Ordinary) continue;
            bool? one = definition.Kind == FormulaKind.Dynamic ? null : false;
            foreach (var p in definition.Placements)
            {
                if (one == true) break;
                if (ReferenceEquals(p.Sheet, gone)) continue;
                var column = p.Sheet.ColOrNull(p.Col);
                if (column == null) continue;
                var rows = p.Rows;
                for (int i = 0; i < rows.Count && one != true; i++)
                    for (int r = rows.Start(i); r <= rows.End(i); r++)
                    {
                        if (r >= column.Capacity || column.IsDirty(r) || (definition.Kind != FormulaKind.Dynamic && !HasRange(p.Sheet, r, p.Col, definition))) continue;
                        Doubt kind = DoubtOf(p.Sheet, column, r, p.Col, definition);
                        if (kind == Doubt.None) continue;
                        one ??= definition.FillsOneCell;
                        if (one == true) break;
                        AddDoubt(Measure(p.Sheet, r, p.Col, kind), tell: false);
                    }
            }
        }
        if (quiet) return;
        if (read) MarkAll();
        else foreach (var d in doubts) SpreadDoubt(d);
        // The arrays that a room reaches from now on, and those that none reaches any longer.
        foreach (var area in reached) if (before?.Remove(area) != true && area.Rival == null) MarkArray(area);
        if (before == null) return;
        foreach (var area in before) if (!area.Contested && !ReferenceEquals(area.Sheet, gone)) MarkArray(area);
    }

    /// <summary>The arrays that fill cells which another array formula wants too, as the last look found them, and the number of that look.</summary>
    readonly List<SpillArea> contested = [];
    int looks;

    /// <summary>
    /// Two array formulas that want the same cells: the first to be worked out has them, as in Excel, and the other has
    /// no room. Which was first is not to be seen in the formulas, only in the order in which they were entered, so
    /// neither result is one to rely on (Codex's second review of 1.4.0, finding 4). The one without room is for
    /// viewing only already, with the blanks it wants. Here the one that fills the cells becomes so too, and with it
    /// whatever reads it, until the other has gone, has moved, or wants others. An array that a typed value or a formula
    /// keeps out as well wants the cells in vain, whoever was first. True when an array's standing has changed: its
    /// formula is marked, to be stored again as it now stands.
    /// </summary>
    bool SettleContests()
    {
        if (sized == 0 && contested.Count == 0) return false;
        int look = ++looks;
        bool changed = false;
        foreach (var b in wanting)
        {
            if (!b.Sized || b.Refused || b.Sheet.Shelf != null || b.Sheet.Gone || b.Sheet.Spills.Count == 0) continue;
            bool competes = false;
            foreach (var area in b.Sheet.Spills.Over(b.Row, b.LastRow, b.Col, b.LastCol))
            {
                if (area.LookedAt == look) continue;
                if (!competes && !(competes = Competes(b))) break;
                area.LookedAt = look;
                bool had = area.Rival != null, was = area.Contested;
                area.Rival = b;
                if (had) continue;
                contested.Add(area);
                if (!was) changed |= MarkArray(area);
            }
        }
        for (int i = contested.Count - 1; i >= 0; i--)
        {
            var area = contested[i];
            if (area.LookedAt == look) continue;
            contested.RemoveAt(i);
            area.Rival = null;
            lost = true;
            changed |= MarkArray(area);
        }
        return changed;
    }

    /// <summary>Whether nothing but what other dynamic arrays fill stands in the range that an array formula wants.</summary>
    bool Competes(Wanting b)
    {
        if (b.LastRow >= Sheet.MaxRows || b.LastCol >= Sheet.MaxColumns) return false;
        for (int c = b.Col; c <= b.LastCol; c++)
        {
            var column = b.Sheet.ColOrNull(c);
            if (column == null) continue;
            for (int r = b.Row + (c == b.Col ? 1 : 0); r <= b.LastRow; r++)
            {
                if ((r = FirstHeld(column, r, b.LastRow)) < 0) break;
                if (column.HasFormula(r) || column.Flags == null || (column.Flags[r] & (byte)CellFlags.Spilled) == 0 || b.Sheet.SpillAt(r, c) is not { } area || !IsDynamic(area)) return false;
                r = area.LastRow;
            }
        }
        return true;
    }

    /// <summary>
    /// Whether an array formula is kept out of the range it wants by a cell that another array fills. The first to be
    /// worked out has the cells then, as in Excel, so such a workbook depends on the order in which it came to hold what
    /// it holds. For tests.
    /// </summary>
    internal bool Contested()
    {
        foreach (var b in wanting)
        {
            if (!b.Sized || b.Refused) continue;
            foreach (var area in b.Sheet.Spills)
                if (area.Row < b.Row + b.Rows && b.Row < area.Row + area.Rows && area.Col < b.Col + b.Cols && b.Col < area.Col + area.Cols) return true;
        }
        return false;
    }

    /// <summary>The ranges that arrays without room want, one line each: for finding a fault.</summary>
    internal IEnumerable<string> WantedNow()
    {
        foreach (var b in wanting)
            yield return $"{b.Sheet.Name}!R{b.Row + 1}C{b.Col + 1} wants {b.Rows}x{b.Cols}{(b.Sized ? "" : " (not known)")}{(b.Sure ? "" : " (not sure)")}{(b.Refused ? " (refused)" : "")}";
    }

    /// <summary>
    /// Before everything is worked out again: no blank is in doubt until an array formula found without a result says
    /// so. Two array formulas that each read a blank the other could fill keep each other in doubt, and the doubt can
    /// outlast its cause; a full calculation starts without it.
    /// </summary>
    void ForgetDoubts()
    {
        ClearDoubts();
        fixedDoubts.Clear();
        for (int i = wanting.Count - 1; i >= 0; i--)
            if (wanting[i] is { Sized: true, Refused: false }) DropWanting(wanting[i]);
    }

    /// <summary>Whether a formula has read a blank that an array formula could fill; whether a doubt would not settle in the last calculation; whether that calculation was given up. For tests.</summary>
    internal bool RoomsRead => doubts.Exists(static d => d.WasRead);
    internal bool Locked => fixedDoubts.Count != 0;
    internal bool GaveUp => givingUp;

    /// <summary>The rooms as they stand, one line each: for tests, and for finding a fault.</summary>
    internal IEnumerable<string> DoubtsNow()
    {
        foreach (var d in doubts)
            yield return $"{d.Sheet.Name}!R{d.Row + 1}C{d.Col + 1} {d.Kind}, own {d.OwnRows}x{d.OwnCols}, to column {d.ColEnd + 1}, down to row {string.Join("/", d.StepRows.Select(r => r + 1))} from column {string.Join("/", d.StepCols.Select(c => c + 1))}{(d.Read ? ", read" : "")}{(d.Stale ? ", stale" : "")}";
    }

    /// <summary>
    /// A file has been read. An array formula that it gives as on hold, or whose saved result nothing here has
    /// confirmed yet, casts its doubt from the start. Nothing is marked: no formula has a result of this engine's yet.
    /// </summary>
    internal void Loaded()
    {
        RemakeDoubts(null, quiet: true);
    }
}
