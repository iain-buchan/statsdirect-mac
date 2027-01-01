#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StatsDirect.Formulas;

internal sealed class FormulaSyntaxException(string message) : Exception(message);

/// <summary>
/// Turns formula text into a tree. References are stored as distances from the formula's own cell unless they are
/// fixed with a dollar sign, so the tree serves every cell the formula is filled into.
/// </summary>
internal ref struct Parser
{
    /// <summary>=1E400: Excel does not take such a formula. Here it is not calculated, and no cell ever holds infinity.</summary>
    const string TooLarge = "A number in the formula is larger than a cell can hold.";
    readonly Workbook book;
    readonly Sheet home;
    readonly int row, col;
    readonly int nameDepth;
    readonly FormulaKind kind;
    /// <summary>
    /// How the place being read takes a range that stands where one value is wanted, as EvalContext.Zone will say when
    /// the formula is worked out. Only an ordinary formula has places other than Arrays.
    /// </summary>
    Zone zone;
    Tokenizer t;
    /// <summary>The names of LET and the parameters of LAMBDA in sight at the place being read, the innermost last.</summary>
    List<(Scope Scope, int Index)>? visible;
    /// <summary>The names of the workbook whose formulas are being read, one inside the other (NameTrail).</summary>
    readonly NameTrail? trail;
    /// <summary>Not 0 inside the calculation of a LAMBDA. In a name's formula that is read as a dynamic array formula is, whatever formula uses the name.</summary>
    int inLambda;

    /// <summary>The text is an ordinary formula. (A name's own formula never is: see <see cref="Defined"/>.)</summary>
    readonly bool Ordinary => kind == FormulaKind.Ordinary;
    /// <summary>What its top is, its names of LET, what it gives a function as a value, and the calculation of a LAMBDA in it.</summary>
    readonly Zone Top => Ordinary ? Zone.Value : Zone.Arrays;

    /// <summary>Every reference in the formula, each once.</summary>
    public List<RefTemplate> Refs;
    /// <summary>
    /// Beside each reference: in how many places the formula needs every cell of it worked out before the formula
    /// itself can be. None means that it is given only to functions that read just the cells they turn out to need
    /// (INDEX, OFFSET) or only where it lies (ROW, ROWS): =ROWS($A$1:A1) in A1 does not read itself.
    /// </summary>
    public List<int> EagerUses;
    public bool Volatile;
    /// <summary>The formula makes a reference as it is worked out (FunctionDef.AtRunTime).</summary>
    public bool AtRunTime;
    /// <summary>The formula uses a function whose result is a complex number as text.</summary>
    public bool ComplexText;
    /// <summary>The formula takes the IRR of several ranges at once, as far as its text tells (Shape.ListsReferences).</summary>
    public bool SeveralRates;
    /// <summary>The LAMBDA that is read has an IRR that would do so where a parameter is several values.</summary>
    bool ratesOfGiven;
    /// <summary>The formula uses a workbook name, or a name the workbook does not define: it must be read again when names change.</summary>
    public bool UsesNames;
    /// <summary>The formula asks where cells are (ROW, COLUMN): its result may change when rows or columns move, though no cell it reads does.</summary>
    public bool AsksWhere;
    /// <summary>
    /// The formula calls SUBTOTAL or AGGREGATE. Those two leave out every cell whose formula does, and such a formula
    /// is worked out again when the engine is told that rows were hidden or shown.
    /// </summary>
    public bool Subtotals;
    /// <summary>The formula names a worksheet the workbook does not have: it must be read again when one of that name appears.</summary>
    public bool NamesMissingSheet;
    /// <summary>The formula uses @, which reads one cell of a range by the row or column the formula stands in, in every kind of formula.</summary>
    public bool UsesSingle;
    /// <summary>
    /// Read in a name's formula: a reference with a row or a column that has no dollar sign. In a name that is a
    /// distance from the cell that uses the name, which this engine does not work out: a formula that uses such a
    /// name is not calculated. The cells it reads are noted all the same, so that the file's result goes when one of
    /// them changes.
    /// </summary>
    bool movesWithCell;
    /// <summary>
    /// The worksheet that a reference written without one belongs to; null for the worksheet the formula stands on.
    /// Inside a name that belongs to a worksheet it is that worksheet, whichever worksheet's formula uses the name
    /// (Codex's review of 19080dc2, finding 13).
    /// </summary>
    Sheet? unqualified;
    /// <summary>
    /// The formula names the array of a cell on a named worksheet (Other!A1#). Where one cell of it is read by the
    /// row or column the formula stands in, the cell read changes when the formula moves (FormulaDefinition.ReadsByPlace).
    /// </summary>
    public bool SpillOnSheet;
    public const string ExcelsOwnName = "a name of Excel's own (Print_Area and its kin) that the workbook reader did not hand on";
    public const string MovesWithCell = "a name with a reference that moves with the cell that uses it";
    /// <summary>The text held something this engine does not read: the tree is "not calculated", and the references after that point were not noted.</summary>
    public bool Failed;
    /// <summary>Why something in the text was not read (Why).</summary>
    List<string>? reasons;
    /// <summary>One of the limits on names and on parts was met: what was read depends on how much had been read before it, and is not kept for others.</summary>
    bool limited;
    /// <summary>
    /// The text is what a user typed: what has to change in it for a file (FormulaEntry), found as it is read. What Excel
    /// does not let a user enter is then not read.
    /// </summary>
    public List<Mark>? Marks;
    /// <summary>The names used in the text, how many names deep they go, and how many parts deep the text went (nesting).</summary>
    HashSet<string>? names;
    int namesDeep, deepest;
    /// <summary>Names that use names deeper than this are not followed.</summary>
    const int MostNamesDeep = 32;

    public Parser(Workbook book, Sheet home, int row, int col, int nameDepth = 0, FormulaKind kind = FormulaKind.Dynamic, NameTrail? trail = null)
    {
        this.book = book; this.home = home; this.row = row; this.col = col; this.nameDepth = nameDepth; this.kind = kind;
        this.trail = trail;
        visible = null;
        inLambda = 0;
        zone = Top;
        Refs = [];
        EagerUses = [];
        Volatile = ComplexText = AtRunTime = SeveralRates = false;
        UsesNames = AsksWhere = NamesMissingSheet = UsesSingle = SpillOnSheet = Failed = false;
        movesWithCell = limited = false;
        reasons = null;
        names = null;
        namesDeep = deepest = 0;
        Marks = null;
        t = default;
    }

    readonly void Put(int at, string mark) { if (mark.Length != 0) Marks?.Add(new Mark(at, 0, mark)); }

    /// <summary>A file has no space between a function and the bracket it opens.</summary>
    readonly void NoSpaceHere() { if (Marks != null && t.Start > t.EndBefore) Marks.Add(new Mark(t.EndBefore, t.Start - t.EndBefore, "")); }

    /// <summary>What a name of the workbook stands for, by itself.</summary>
    public Node NameAlone(string name, Sheet? scope)
    {
        book.NamesRead = 0;
        return Defined(name, scope) ?? Unsupported();
    }

    /// <summary>The tree for the text, or a node that gives #UNSUPPORTED! when the text holds something this engine does not read.</summary>
    public Node ParseFormula(ReadOnlySpan<char> text, bool ofCell = true)
    {
        t = new Tokenizer(text);
        bracketed = null;
        if (nameDepth == 0) book.NamesRead = 0;
        try
        {
            if (t.Kind == TokenKind.End) return Unsupported();
            var node = Comparison();
            if (t.Kind != TokenKind.End) throw new FormulaSyntaxException("Unexpected text after the formula.");
            // (A formula that is typed is a formula all the same: it is not calculated.)
            if (Marks == null && !Settle()) { Why("a name for a formula with cells that IFERROR or IFNA hands on, beside a function that asks about cells"); return Unsupported(); }
            // An ordinary formula that is nothing but a range shows the one cell in its own row or column.
            if (ofCell) OneCell(node);
            if (ofCell && Marks != null && zone == Zone.Value) LeaveOut(node, top: true);
            if (ofCell) MarkTop(node);
            // (A name's own tree serves other formulas too.)
            if (ofCell && !ReferenceEquals(node, ofName))
            {
                if (node is FuncNode whole) whole.Alone = true;
                if (!Ordinary) MarkFirst(node);
            }
            // A cell formula's last + or -, when no brackets stand around the whole of it, gives Excel's 0 for an
            // answer a rounding step from nothing (BinaryNode.Last).
            // (Of a name's formula it is a copy that is marked: the name's own tree serves other formulas too.)
            if (ofCell && node is BinaryNode { Op: '+' or '-' } last && !ReferenceEquals(node, bracketed)) return new BinaryNode(last.Op, last.Left, last.Right) { Last = true };
            return node;
        }
        catch (FormulaSyntaxException)
        {
            Failed = true;
            return Unsupported();
        }
    }

    static Node Unsupported() => new FuncNode(FunctionTable.NotCalculated, []);

    /// <summary>Marks the functions at the top of a formula (FuncNode.AtTop).</summary>
    static void MarkTop(Node node)
    {
        while (true)
            switch (node)
            {
                // A sum of many cells hangs from its left side: gone down in a loop.
                case BinaryNode binary: MarkTop(binary.Right); node = binary.Left; continue;
                case UnaryNode unary: node = unary.Operand; continue;
                case ValueOnlyNode only: node = only.Inner; continue;
                case FuncNode call:
                    call.AtTop = true;
                    if (FunctionTable.IsOfSingleValues(call.Def))
                        foreach (var arg in call.Args) MarkTop(arg);
                    else if (call.Def.Name is "XLOOKUP" or "XMATCH") MarkTop(call.Args[0]);
                    return;
                default: return;
            }
    }

    /// <summary>Marks a call of a LAMBDA that stands where Excel takes only the first of several values (CallNode.First).</summary>
    void MarkFirst(Node top)
    {
        Node? at = top switch
        {
            BinaryNode { Right: ConstNode { Value.Kind: ValueKind.Number } } both => both.Left,
            FuncNode { Args.Length: > 0 } call when call.Def.MinArgs != call.Def.MaxArgs && FunctionTable.TakesOne(call.Def, call.Args.Length - 1) => call.Args[^1],
            _ => null,
        };
        if ((at is ValueOnlyNode only ? only.Inner : at) is CallNode first && !ReferenceEquals(first, ofName)) first.First = true;
    }

    /// <summary>Something is not read here: the workbook says why, once for all its formulas.</summary>
    void Why(string reason)
    {
        // Of a formula that is typed every part is read, but for what stands in the workbook's names.
        if (Marks != null) throw new FormulaSyntaxException(reason);
        book.NotCalculated.Add(reason);
        if (nameDepth > 0 && reasons?.Contains(reason) != true) (reasons ??= []).Add(reason);
    }

    /// <summary>
    /// A range that stands where an ordinary formula reads one cell of it: the formula does not wait for the rest of
    /// the range, so a column of formulas may read its own column a row up (see <see cref="EagerUses"/>). What is read
    /// is settled when the formula is worked out (EvalContext.OneOf); this only spares the waiting.
    /// </summary>
    void OneCell(Node node)
    {
        if (zone != Zone.Value) return;
        if (node is AreaRefNode) ReadAsNeeded(node);
        else if (Marks != null) LeaveOut(node);
    }

    /// <summary>Where the marks of each @ that was typed stand among the Marks: the one that opens SINGLE( and the one that closes it.</summary>
    Dictionary<Node, int>? signs;

    /// <summary>
    /// @ where an ordinary formula reads one cell in any case goes into the file as nothing, as Excel writes it: versions
    /// before 2021 do not know SINGLE. Only before what is certain to be read alike without it: one value, and cells. Of an array
    /// SINGLE is the first value, and an ordinary formula may work through them all; and a range that IFS or SWITCH gives is such
    /// an array to it: =IFERROR(IFS(TRUE,A1:A2),0) is A1 in every row, =IFERROR(@IFS(TRUE,A1:A2),0) the cell of the formula's own.
    /// (At its top an ordinary formula shows the first value of an array. IF and CHOOSE take the first of a list of tests there, and
    /// then the cell of the range that this one chooses.)
    /// </summary>
    readonly void LeaveOut(Node node, bool top = false)
    {
        if (node is not SingleNode single || !(ReadsOne(single.Inner) || top && !Chooses(single.Inner)) || signs?.TryGetValue(node, out int at) != true) return;
        Marks![at] = Marks[at] with { Put = "" };
        Marks[at + 1] = Marks[at + 1] with { Put = "" };

        static bool ReadsOne(Node inner) => Shape.OneValue(inner) || inner switch
        {
            CellRefNode or AreaRefNode => true,
            NameNode name => name.Inner is CellRefNode or AreaRefNode,
            ValueOnlyNode only => ReadsOne(only.Inner),
            FuncNode { Def.Name: "OFFSET" or "INDIRECT" or "INDEX" or "IF" or "CHOOSE" } call => Array.TrueForAll(call.Args, arg => arg is MissingNode || Shape.OneValue(arg) ||
                (call.Def.Name is "IF" or "CHOOSE" ? !ReferenceEquals(arg, call.Args[0]) : ReferenceEquals(arg, call.Args[0])) && ReadsOne(arg)),
            _ => false,
        };
        static bool Chooses(Node inner) => !ReadsOne(inner) && inner switch
        {
            ValueOnlyNode only => Chooses(only.Inner),
            FuncNode { Def.Name: "IF" or "CHOOSE" } => true,
            FuncNode { Def.Name: "IFS" or "SWITCH" } call => Array.Exists(call.Args, Chooses),
            _ => false,
        };
    }

    BinaryNode Binary(char op, Node left, Node right)
    {
        OneCell(left);
        OneCell(right);
        return new BinaryNode(op, Plain(left), Plain(right));
    }

    /// <summary>
    /// What stands where a value is wanted. Should it turn out to be a function when the formula is worked out, the
    /// formula is not calculated (ValueOnlyNode). Nearly nothing can turn out to be one, and nothing else is wrapped.
    /// </summary>
    static Node Plain(Node node) => FunctionPlaces.MayYield(node) ? new ValueOnlyNode(node) : node;

    /// <summary>The last expression that stood in brackets: a formula that is one bracketed expression has this as its whole tree.</summary>
    Node? bracketed;

    // Lowest to highest: comparison, &, + -, * /, ^, sign, %, reference.

    Node Comparison()
    {
        var left = Concat();
        while (t.Kind == TokenKind.Op && t.Op is '=' or '<' or '>' or 'L' or 'G' or 'N')
        {
            if (t.Kind != TokenKind.Op) break;
            char op = t.Op;
            t.Next();
            left = Binary(op, left, Concat());
        }
        return left;
    }

    Node Concat()
    {
        var left = Additive();
        while (t.IsOp('&')) { t.Next(); left = Binary('&', left, Additive()); }
        return left;
    }

    Node Additive()
    {
        var left = Multiplicative();
        while (t.IsOp('+') || t.IsOp('-'))
        {
            char op = t.Op;
            t.Next();
            left = Binary(op, left, Multiplicative());
        }
        return left;
    }

    Node Multiplicative()
    {
        var left = Power();
        while (t.IsOp('*') || t.IsOp('/'))
        {
            char op = t.Op;
            t.Next();
            left = Binary(op, left, Power());
        }
        return left;
    }

    Node Power()
    {
        var left = Sign();
        while (t.IsOp('^')) { t.Next(); left = Binary('^', left, Sign()); }
        return left;
    }

    /// <summary>
    /// How many parts of the formula are being read one inside the other: brackets, what a function is given, signs,
    /// and the formulas of names. Every such part is read through Sign(). Beyond MostNesting the formula is not read:
    /// nobody writes one (Excel takes 64 functions one inside the other), and the reading alone ended the program at
    /// 1,000 brackets on a thread with the stack of the app's queue (the second review of 19080dc2, finding 11).
    /// </summary>
    int nesting;
    public const int MostNesting = 256;
    /// <summary>Of what is typed: 64 functions one inside the other, as Excel, brackets and signs counted with them.</summary>
    const int MostTyped = 65;
    public const string TooNested = "a formula with parts more than 256 deep one inside the other";
    public const string TooManyNames = "names inside names, more of them than the workbook allows for one formula";

    Node Sign()
    {
        if (++nesting > (Marks == null ? MostNesting : MostTyped) || !System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack())
        {
            limited = true;
            Why(TooNested);
            throw new FormulaSyntaxException(TooNested);
        }
        if (nesting > deepest) deepest = nesting;
        var node = SignRead();
        nesting--;
        return node;
    }

    // In Excel a sign binds more tightly than a power: -2^2 is 4.
    Node SignRead()
    {
        if (t.IsOp('-')) { t.Next(); var operand = Sign(); OneCell(operand); return new UnaryNode('-', Plain(operand)); }
        if (t.IsOp('+')) { t.Next(); var operand = Sign(); OneCell(operand); return new UnaryNode('+', Plain(operand)); }
        return Postfix();
    }

    /// <summary>@ and what it stands before: a reference, a name, a call or brackets, or a sign and what this one stands before. What follows is not its.</summary>
    Node At()
    {
        int at = t.Start;
        t.Next();
        var one = Single(t.IsOp('-') || t.IsOp('+') ? Sign() : Called());
        if (Marks != null)
        {
            (signs ??= new(ReferenceEqualityComparer.Instance)).Add(one, Marks.Count);
            Marks.Add(new Mark(at, 1, "_xlfn.SINGLE("));
            Marks.Add(new Mark(t.EndBefore, 0, ")"));
        }
        return one;
    }

    /// <summary>A1#: the array of the cell.</summary>
    SpillRefNode Spill(Node anchor)
    {
        if (anchor is CellRefNode { Ref.OnSheet: not null }) SpillOnSheet = true;
        return new SpillRefNode(anchor);
    }

    /// <summary>@ before a range reads one cell of it in every kind of formula, and waits for that cell alone.</summary>
    Node Single(Node inner)
    {
        UsesSingle = true;
        if (inner is AreaRefNode) ReadAsNeeded(inner);
        return new SingleNode(Plain(inner));
    }

    Node Postfix()
    {
        var node = t.IsOp('@') ? At() : Called();
        while (t.IsOp('%')) { t.Next(); OneCell(node); node = new UnaryNode('%', Plain(node)); }
        return node;
    }

    Node Called()
    {
        bool brackets = t.IsOp('(');
        int start = t.Start;
        var node = Primary();
        // A value called as a function right after it: LAMBDA(x,x*2)(3), f(1)(2), (IF(a,f,g))(x).
        while (t.IsOp('(') && (brackets || node is LambdaNode or LetNode or CallNode or FuncNode))
        {
            NoSpaceHere();
            if (Marks != null && !FunctionPlaces.MayYield(node)) throw new FormulaSyntaxException("What is called is not a function.");
            t.Next();
            node = Call(node, CallArguments());
            brackets = false;
        }
        if (t.IsOp('#') && node is CellRefNode)
        {
            if (Marks != null && brackets) throw new FormulaSyntaxException("# stands right after a cell.");
            SpillSign(start);
            node = Spill(node);
        }
        return node;
    }

    /// <summary>Reads the # after a reference that begins at start. A file has a function in its place, for a lost reference too.</summary>
    void SpillSign(int start)
    {
        Put(start, "_xlfn.ANCHORARRAY(");
        Marks?.Add(new Mark(t.EndBefore, t.Start + 1 - t.EndBefore, ")"));
        t.Next();
    }

    Node Primary()
    {
        switch (t.Kind)
        {
            case TokenKind.Number:
            {
                if (t.IsInteger && TryRowRange(unqualified, false, out var rows)) return rows;
                if (!double.IsFinite(t.Number)) throw new FormulaSyntaxException(TooLarge);
                var node = new ConstNode(Value.Num(t.Number));
                t.Next();
                return node;
            }
            case TokenKind.String:
            {
                var node = new ConstNode(Value.Str(t.StringValue()));
                t.Next();
                return node;
            }
            case TokenKind.Error:
            {
                // #UNSUPPORTED! is this engine's own word for "not calculated": written into a formula it says the same.
                Node node = t.ErrorValue == ErrorCode.Unsupported ? Unsupported() : new ConstNode(Value.Err(t.ErrorValue));
                bool lost = t.ErrorValue == ErrorCode.Ref;
                int start = t.Start, end = start + t.Length;
                t.Next();
                if (lost && t.Start == end) AfterLost(start, end);
                return node;
            }
            case TokenKind.MemoOpen:
                return Remembered();
            case TokenKind.CellRef:
                return CellOrArea(unqualified, false);
            case TokenKind.QuotedName:
            {
                string name = t.QuotedNameValue();
                int start = t.Start;
                t.Next();
                if (!t.IsOp('!')) throw new FormulaSyntaxException("A quoted name must be a worksheet.");
                t.Next();
                return OnSheet(name, start);
            }
            case TokenKind.Name:
                return Name();
            case TokenKind.Op:
                if (t.Op == '(')
                {
                    t.Next();
                    var inner = Comparison();
                    Expect(')');
                    bracketed = inner;
                    return inner;
                }
                if (t.Op == '{') return ArrayLiteral();
                if (t.Op == '$')
                {
                    if (TryColumnRange(unqualified, false, out var columns)) return columns;
                    if (TryRowRange(unqualified, false, out var rows)) return rows;
                }
                break;
        }
        throw new FormulaSyntaxException("Something this engine does not read.");
    }

    void Expect(char op)
    {
        if (!t.IsOp(op)) throw new FormulaSyntaxException("Expected " + op);
        t.Next();
    }

    /// <summary>
    /// What may stand right after #REF!: the cells of a reference to a deleted worksheet (#REF!A5, as Excel shows
    /// it), a second #REF! where the reference was lost before the worksheet was (#REF!#REF!), and the # of a lost
    /// reference to a spilled range (#REF!#). All of it reads #REF!, and a file holds #REF! alone for it: a workbook
    /// with #REF!A5 in a formula is damaged to Excel, which repairs it by taking the formula out.
    /// </summary>
    void AfterLost(int start, int end)
    {
        if (t.Kind == TokenKind.CellRef) CellOrArea(null, true);
        else if (t.Kind == TokenKind.Error && t.ErrorValue == ErrorCode.Ref) t.Next();
        else if (!TryColumnRange(null, true, out _) && !TryRowRange(null, true, out _) && !t.IsOp('#')) return;
        if (t.EndBefore > end) Marks?.Add(new Mark(end, t.EndBefore - end, ""));
        if (t.IsOp('#')) SpillSign(start);
    }

    /// <summary>
    /// A remembered reference (Memo, StructureText). A lost one reads #REF!. Of one cut short, the part that is left
    /// is read; the reference as it stood, which follows, waits for the change to be taken back.
    /// </summary>
    Node Remembered()
    {
        bool cut = t.MemoKind == Memo.Cut;
        t.Next();
        Node node = new ConstNode(Value.Err(ErrorCode.Ref));
        if (cut)
        {
            node = Postfix();
            if (t.Kind != TokenKind.MemoSep) throw new FormulaSyntaxException("A remembered reference this engine does not read.");
            t.Next();
        }
        for (int depth = 1; ; t.Next())
        {
            if (t.Kind == TokenKind.End) throw new FormulaSyntaxException("A remembered reference without its end.");
            if (t.Kind == TokenKind.MemoOpen) depth++;
            else if (t.Kind == TokenKind.MemoClose && --depth == 0) break;
        }
        t.Next();
        return node;
    }

    Node Name()
    {
        var name = t.Span;
        var save = t;
        t.Next();
        if (t.IsOp('('))
        {
            NoSpaceHere();
            t.Next();
            return Call(name, save.Start);
        }
        if (t.IsOp('!'))
        {
            // A file gets the name as a change of the worksheet's name would write it: _xlfn.Data is no mark of a function,
            // and Excel does not read TRUE!A1.
            if (Marks != null && StructureText.BeforeMark(name.ToString()) is { } written && written.Length != name.Length) Marks.Add(new Mark(save.Start, name.Length, written));
            t.Next();
            return OnSheet(name, save.Start);
        }
        if (t.IsOp(':'))
        {
            // A:C is three columns; Sheet1:Sheet3!A1 is a range through worksheets, which this engine does not read.
            t = save;
            if (TryColumnRange(unqualified, false, out var columns)) return columns;
            throw new FormulaSyntaxException("A range this engine does not read.");
        }
        if (name.Equals("TRUE", StringComparison.OrdinalIgnoreCase)) return new ConstNode(Value.Bool(true));
        if (name.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return new ConstNode(Value.Bool(false));
        // A name that LET gave or a parameter of LAMBDA: with the mark a file puts before it, or as it is typed.
        bool marked = Marked(ref name, out _);
        if (Local(name) is { } local) { Put(save.Start, "_xlpm."); return local; }
        if (marked) return new ConstNode(Value.Err(ErrorCode.Name));
        // _xleta.SUM: a worksheet function as a value, as a file writes it.
        if (name.StartsWith("_xleta.", StringComparison.OrdinalIgnoreCase))
        {
            var word = Unprefixed(name[7..]);
            if (FunctionTable.Find(word) is { } named) return FunctionName(named);
            Why(word.ToString().ToUpperInvariant());
            return Unsupported();
        }
        UsesNames = true;
        if (Defined(name) is { } defined) return Marks == null ? defined : new NameNode(defined, false);
        // A function's word that no name defines, without brackets: the function as a value (BYROW(A1:C3,SUM)).
        if (FunctionTable.Find(name) is { } function) { Put(save.Start, "_xleta."); return FunctionName(function); }
        if (IsExcelsOwn(name))
        {
            Why(ExcelsOwnName);
            return Unsupported();
        }
        // A name the workbook does not define: a table column, or a name the reader did not pass on.
        if (Marks != null) throw new FormulaSyntaxException("A name that the workbook does not have.");
        return new ConstNode(Value.Err(ErrorCode.Name));
    }

    /// <summary>
    /// The names Excel gives to what a worksheet prints and filters. The reader hands them on like any other; one that
    /// it did not is not taken for a name that does not exist, which COUNT would pass over (second review of
    /// 19080dc2, smaller points).
    /// </summary>
    internal static bool IsExcelsOwn(ReadOnlySpan<char> name)
    {
        name = WithoutMark(name);
        foreach (string own in excelsOwn)
            if (name.Equals(own, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    static readonly string[] excelsOwn =
        ["Print_Area", "Print_Titles", "_FilterDatabase", "Criteria", "Extract", "Database", "Consolidate_Area", "Sheet_Title"];

    /// <summary>A name without the mark a file puts before Excel's own: _xlnm.Print_Area.</summary>
    internal static ReadOnlySpan<char> WithoutMark(ReadOnlySpan<char> name) =>
        name.StartsWith("_xlnm.", StringComparison.OrdinalIgnoreCase) ? name[6..] : name;

    /// <summary>
    /// What a name of the workbook stands for, read where it is used; null when the workbook has no such name. A name
    /// met inside its own formula is not read again (NameAgainNode): a LAMBDA calls itself that way.
    /// </summary>
    Node? Defined(ReadOnlySpan<char> name, Sheet? on = null)
    {
        // A name that belongs to a worksheet goes before a name of the workbook that is spelt the same: the worksheet
        // written before the name (North!Total), or else the worksheet of the formula. Inside a name's formula there is
        // none but a written one: Excel writes North!Total in a file where it means the worksheet's name, also for a name
        // that belongs to North itself. Total alone is the workbook's there, and #NAME? where only a worksheet has it.
        // (A file in which the workbook's Total stands before North's is read otherwise by Excel itself: there North!Total
        // in a name is the workbook's. Excel writes the worksheets' names first.)
        name = WithoutMark(name);
        if (Marks != null && IsExcelsOwn(name)) return null;
        string? refersTo = null;
        Sheet? scope = null;
        if (on != null) { if (Own(on, name, out refersTo)) scope = on; }
        else if (trail == null && Own(home, name, out refersTo)) scope = home;
        if (scope == null && !book.Names.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out refersTo)) return null;
        for (var at = trail; at != null; at = at.Up)
        {
            if (!ReferenceEquals(at.Scope, scope) || !name.Equals(at.Name, StringComparison.OrdinalIgnoreCase)) continue;
            // The names being read inside that one have been read only as far as they go there.
            for (var open = trail; open != at; open = open!.Up) open!.Open = true;
            return new NameAgainNode(at);
        }
        // A name that was read before, where it would be read the same now.
        string key = NameTrail.KeyOf(name, scope);
        // In an ordinary formula, and in an old array formula, a name's own formula is worked out as an old array
        // formula (NameNode), and in a dynamic one as part of it. The calculation of a LAMBDA in a name is dynamic.
        bool apart = kind is FormulaKind.Ordinary or FormulaKind.Fixed && !(nameDepth > 0 && inLambda > 0);
        var use = new NameUse(key, scope ?? unqualified, apart);
        if (book.StructureAdopts && book.Formulas.NameReadings.TryGetValue(use, out var known) && nameDepth + known.Deep - 1 <= MostNamesDeep &&
            nesting + known.Parts <= MostNesting && book.NamesRead + known.Readings <= book.MostNamesInFormula && !Within(known))
        {
            book.NamesRead += known.Readings;
            return Taken(known);
        }
        // A name that needs itself was caught above. Names that use names this deep are not followed.
        if (nameDepth > MostNamesDeep)
        {
            limited = true;
            Why("names that use names, more than 32 deep");
            return Unsupported();
        }
        // Each use of a name is worked out afresh, so names that use the name before them twice double the work at
        // every step: twelve such names are 8,191 readings, forty a million million. One formula has an allowance of
        // them (Codex's review of 19080dc2, finding 23).
        int before = book.NamesRead;
        if (++book.NamesRead > book.MostNamesInFormula)
        {
            limited = true;
            Why(TooManyNames);
            return Unsupported();
        }
        var entry = new NameTrail(name.ToString(), trail) { Scope = scope, Key = key };
        // A reference without dollar signs in a name is a distance, which a file writes as if the name were used in A1.
        var inner = new Parser(book, home, 0, 0, nameDepth + 1, apart ? FormulaKind.Fixed : FormulaKind.Dynamic, entry);
        // A worksheet's own name means that worksheet's cells where it names no worksheet.
        inner.unqualified = scope ?? unqualified;
        // The name's formula is so many parts deep already.
        inner.nesting = inner.deepest = nesting;
        var node = inner.ParseFormula(refersTo!, ofCell: false);
        if (!ReferenceEquals(node, inner.bracketed)) node = FunctionTable.AsWhole(node, apart ? Handing.Cells : Handing.Values);
        entry.Root = node;
        bool moves = inner.movesWithCell;
        if (moves) { inner.Why(MovesWithCell); node = Unsupported(); }
        // A name for a cell, a range or one value is read where it stands, as if it were written there.
        else if (apart ? node is not (CellRefNode or AreaRefNode or ConstNode { Value.Kind: not ValueKind.Array }) : NameNode.ListsColumns(node)) node = new NameNode(node, apart);
        (inner.names ??= []).Add(key);
        var read = new NameReading
        {
            // (Of a name that moves with the cell the cells are noted, and not waited for: nothing is worked out from them.)
            Node = node, Refs = [.. inner.Refs], Uses = moves ? new int[inner.Refs.Count] : [.. inner.EagerUses], Names = inner.names, Reasons = inner.reasons,
            Volatile = inner.Volatile && !moves, AtRunTime = inner.AtRunTime && !moves, ComplexText = inner.ComplexText && !moves,
            AsksWhere = inner.AsksWhere && !moves, Subtotals = inner.Subtotals && !moves, NamesMissingSheet = inner.NamesMissingSheet && !moves,
            UsesSingle = inner.UsesSingle && !moves, SpillOnSheet = inner.SpillOnSheet && !moves, SeveralRates = inner.SeveralRates && !moves,
            Readings = book.NamesRead - before, Deep = inner.namesDeep + 1, Parts = inner.deepest - nesting, Built = inner.fallbacks != null || inner.built,
        };
        if (inner.limited) limited = true;
        else if (!entry.Open && book.StructureAdopts) book.Formulas.NameReadings[use] = read;
        return Taken(read);
    }

    /// <summary>Whether a name in the reading is one whose formula is being read round this place.</summary>
    readonly bool Within(NameReading read)
    {
        for (var at = trail; at != null; at = at.Up)
            if (read.Names.Contains(at.Key)) return true;
        return false;
    }

    /// <summary>A name's formula becomes a part of what is read here.</summary>
    Node Taken(NameReading read)
    {
        for (int i = 0; i < read.Refs.Length; i++) Note(read.Refs[i], read.Uses[i]);
        Volatile |= read.Volatile;
        AtRunTime |= read.AtRunTime;
        ComplexText |= read.ComplexText;
        AsksWhere |= read.AsksWhere;
        Subtotals |= read.Subtotals;
        NamesMissingSheet |= read.NamesMissingSheet && Marks == null;
        UsesSingle |= read.UsesSingle;
        SpillOnSheet |= read.SpillOnSheet;
        SeveralRates |= read.SeveralRates;
        built |= read.Built;
        if (read.Reasons != null && Marks == null) foreach (string reason in read.Reasons) Why(reason);
        if (nameDepth > 0)
        {
            (names ??= []).UnionWith(read.Names);
            namesDeep = Math.Max(namesDeep, read.Deep);
            deepest = Math.Max(deepest, nesting + read.Parts);
        }
        if (read.Node is not FuncNode { Hands: Handing.Values }) return ofName = read.Node;
        // Each use of such a name has a node of its own, which Settle tells how much is known of what it hands on.
        var use = (FuncNode)FunctionTable.AsWhole(read.Node, inLambda > 0 ? Handing.Neither : nameDepth > 0 ? Handing.Unsure : Handing.Values);
        (fallbacks ??= []).Add(use);
        return use;
    }

    /// <summary>The names used in a dynamic formula whose whole formula is IFERROR or IFNA (Handing).</summary>
    List<FuncNode>? fallbacks;
    /// <summary>A name whose formula uses such a name was used, and a function that asks about cells.</summary>
    bool built, asksAboutCells;

    /// <summary>Whether what those names hand on is known, once the whole formula has been read. False where the formula is not calculated.</summary>
    readonly bool Settle()
    {
        if (asksAboutCells && built) return false;
        if (fallbacks != null)
            foreach (var use in fallbacks)
                if (asksAboutCells) use.Hands = Handing.Neither;
                else if (use.Hands == Handing.Values && (built || fallbacks.Count > 1)) use.Hands = Handing.Unsure;
        return true;
    }

    /// <summary>What was last taken from a name's formula: other formulas have the same tree.</summary>
    Node? ofName;

    /// <summary>What a name that belongs to the worksheet refers to, if the worksheet has a name spelt so.</summary>
    static bool Own(Sheet sheet, ReadOnlySpan<char> name, out string? refersTo)
    {
        refersTo = null;
        return sheet.Names != null && sheet.Names.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out refersTo);
    }

    /// <summary>The use of a name that LET gave or of a parameter, the innermost of that name; null when none is in sight.</summary>
    readonly LocalNode? Local(ReadOnlySpan<char> name)
    {
        if (visible == null) return null;
        for (int i = visible.Count - 1; i >= 0; i--)
        {
            var (scope, index) = visible[i];
            if (name.Equals(scope.Names[index], StringComparison.OrdinalIgnoreCase)) return new LocalNode(scope, index);
        }
        return null;
    }

    /// <summary>
    /// Takes off the mark a file puts before a name of LET or a parameter (_xlpm.x), or before a parameter that a call
    /// may leave out (_xlop.y). True when a mark was there.
    /// </summary>
    static bool Marked(ref ReadOnlySpan<char> name, out bool optional)
    {
        optional = name.StartsWith("_xlop.", StringComparison.OrdinalIgnoreCase);
        if (!optional && !name.StartsWith("_xlpm.", StringComparison.OrdinalIgnoreCase)) return false;
        name = name[6..];
        return true;
    }

    /// <summary>A function's name without the marks a file puts before newer functions: _xlfn.STDEV.S, _xlfn._xlws.FILTER.</summary>
    static ReadOnlySpan<char> Unprefixed(ReadOnlySpan<char> name)
    {
        while (true)
        {
            if (name.StartsWith("_xlfn.", StringComparison.OrdinalIgnoreCase)) name = name[6..];
            else if (name.StartsWith("_xlws.", StringComparison.OrdinalIgnoreCase)) name = name[6..];
            else return name;
        }
    }

    /// <summary>
    /// The name that LET or LAMBDA declares at this token: a word that is no logical value, with a comma after it.
    /// A word that reads as a cell (x1) is not a name to Excel either, and a file never holds one.
    /// </summary>
    readonly bool Declares(out ReadOnlySpan<char> name, out bool optional, out bool marked)
    {
        name = default;
        optional = marked = false;
        if (t.Kind != TokenKind.Name) return false;
        var word = t.Span;
        if (word.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || word.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return false;
        var look = t;
        look.Next();
        if (!look.IsOp(',')) return false;
        marked = Marked(ref word, out optional);
        name = word;
        return true;
    }

    /// <summary>
    /// Whether the word is a name of LET or a parameter in a formula that was typed. A file marks such names
    /// (_xlpm.a), so that A:B in a file is always columns; in a typed formula with the names a and b, a:b may be the
    /// range from one name's cell to the other's.
    /// </summary>
    readonly bool TypedLocal(ReadOnlySpan<char> name)
    {
        if (visible == null) return false;
        for (int i = visible.Count - 1; i >= 0; i--)
        {
            var (scope, index) = visible[i];
            if (name.Equals(scope.Names[index], StringComparison.OrdinalIgnoreCase)) return !scope.Marked;
        }
        return false;
    }

    /// <summary>
    /// LET(name, value, ..., calculation), after its opening bracket. A name is in sight from the end of its value:
    /// in the values after it and in the calculation. A file may leave the calculation off (Excel loads
    /// LET(x,1) as 1): the LET is then what its last name stands for.
    /// </summary>
    Node Let()
    {
        var scope = new Scope(let: true);
        int seen = visible?.Count ?? 0;
        Node? calculation = null;
        Zone outer = zone;
        while (true)
        {
            if (Declares(out var name, out bool optional, out bool marked))
            {
                if (optional || name.IsEmpty) throw new FormulaSyntaxException("A name that LET does not take.");
                if (scope.Find(name) >= 0) throw new FormulaSyntaxException("LET gives one name twice.");
                scope.Marked |= marked;
                Put(t.Start, "_xlpm.");
                t.Next();
                t.Next();
                // A value is read as the top of the formula is (EvalContext.Force), and so is the calculation.
                zone = Top;
                int before = fallbacks?.Count ?? 0;
                Node value = t.IsOp(',') || t.IsOp(')') ? MissingNode.Instance : Comparison();
                zone = outer;
                scope.Names.Add(name.ToString());
                scope.Values!.Add(value);
                scope.Yields.Add(FunctionPlaces.MayYield(value));
                for (int i = before; i < fallbacks?.Count; i++)
                    if (fallbacks[i].Hands == Handing.Values) fallbacks[i].Hands = Handing.Unsure;
                (visible ??= []).Add((scope, scope.Names.Count - 1));
                if (!t.IsOp(',')) break;
                t.Next();
                continue;
            }
            if (scope.Names.Count == 0) throw new FormulaSyntaxException("LET without a name.");
            if (t.IsOp(')')) throw new FormulaSyntaxException("LET without its calculation.");
            zone = Top;
            calculation = Comparison();
            zone = outer;
            break;
        }
        visible!.RemoveRange(seen, visible.Count - seen);
        if (Marks != null && calculation == null) throw new FormulaSyntaxException("LET without its calculation.");
        Expect(')');
        return new LetNode(scope, calculation ?? new LocalNode(scope, scope.Names.Count - 1));
    }

    /// <summary>
    /// LAMBDA(parameter, ..., calculation), after its opening bracket. The parameters are in sight in the
    /// calculation, which is read as the top of the formula is. A parameter that a call may leave out is typed [y]; a
    /// file writes _xlop.y, and that form is the one read here.
    /// </summary>
    Node Lambda()
    {
        var scope = new Scope(let: false);
        bool mayLeaveOut = false;
        while (Declares(out var name, out bool optional, out bool marked))
        {
            scope.Marked |= marked;
            // As Excel: no dot in a parameter's name, no name twice, and no parameter that must be given after one that need not.
            if (name.IsEmpty || name.Contains('.') || scope.Find(name) >= 0 || (mayLeaveOut && !optional))
                throw new FormulaSyntaxException("A parameter that LAMBDA does not take.");
            mayLeaveOut |= optional;
            if (!optional) scope.Required++;
            Put(t.Start, "_xlpm.");
            scope.Names.Add(name.ToString());
            t.Next();
            t.Next();
        }
        if (scope.Names.Count > 253) throw new FormulaSyntaxException("LAMBDA with more than 253 parameters.");
        if (t.IsOp(')') || t.IsOp(',')) throw new FormulaSyntaxException("LAMBDA without its calculation.");
        int seen = visible?.Count ?? 0;
        for (int i = 0; i < scope.Names.Count; i++) (visible ??= []).Add((scope, i));
        Zone outer = zone;
        zone = Top;
        inLambda++;
        bool ratesOutside = ratesOfGiven;
        ratesOfGiven = false;
        Node body = Comparison();
        bool ratesInside = ratesOfGiven;
        ratesOfGiven |= ratesOutside;
        inLambda--;
        zone = outer;
        visible?.RemoveRange(seen, visible.Count - seen);
        Expect(')');
        // The calculation's last + or -, outside brackets, gives Excel's 0 for an answer a rounding step from nothing,
        // as a cell's formula does: =LAMBDA(x,x+0.2-0.3)(0.1) is 0 in Excel, and =LET(x,0.1,x+0.2-0.3) is 5.55E-17.
        if (body is BinaryNode { Op: '+' or '-' } last && !ReferenceEquals(body, bracketed)) last.Last = true;
        bool chooses = !ReferenceEquals(body, bracketed) && body is FuncNode { Def.Name: "IF" or "CHOOSE" or "IFERROR" or "IFNA" };
        if (body is NameNode) body = FunctionTable.AsWhole(body, Handing.Neither);
        else if (chooses && !ReferenceEquals(body, ofName) && body is FuncNode { Hands: Handing.Plain }) body = FunctionTable.AsWhole(body, Handing.OfLambda);
        else if (!ReferenceEquals(body, bracketed) && body is FuncNode { Def.Name: "ISFORMULA" }) body = FunctionTable.AsWhole(body, Handing.OfLambda);
        return new LambdaNode(scope, body, ofName: nameDepth > 0, chooses) { RatesOfGiven = ratesInside };
    }

    /// <summary>A call of what LET, a LAMBDA or a name of the workbook gives.</summary>
    CallNode Call(Node callee, Node[] args)
    {
        if (Shape.TakesRatesOf(callee))
        {
            SeveralRates |= Array.Exists(args, given => Shape.IsSeveral(given));
            ratesOfGiven |= Array.Exists(args, given => Shape.IsSeveral(given, given: true));
        }
        return new CallNode(callee, args);
    }

    /// <summary>What stands between a call's brackets, after the opening one: an empty place is an argument left out.</summary>
    List<Node> Arguments(FunctionDef? def = null, Zone outer = default)
    {
        var args = new List<Node>(4);
        if (t.IsOp(')')) { t.Next(); return args; }
        while (true)
        {
            // Read as the function reads this argument (FuncNode.As and FunctionTable.Listed do the same).
            if (def != null) zone = FunctionTable.Inside(def, args.Count, outer);
            if (t.IsOp(',')) { args.Add(MissingNode.Instance); t.Next(); if (t.IsOp(')')) { args.Add(MissingNode.Instance); t.Next(); break; } continue; }
            args.Add(Comparison());
            // (A function of the former Analysis ToolPak refuses a range, =ERFC(A1:A5) is #VALUE!: there the @ has to stay.)
            if (Marks != null && def != null && zone == Zone.Value && FunctionTable.TakesOne(def, args.Count - 1) && !FunctionTable.HasRange(def, args.Count - 1)) LeaveOut(args[^1]);
            if (t.IsOp(',')) { t.Next(); if (t.IsOp(')')) { args.Add(MissingNode.Instance); t.Next(); break; } continue; }
            Expect(')');
            break;
        }
        return args;
    }

    /// <summary>What a function as a value is called with, read as the top of the formula is (CallNode.As does the same).</summary>
    Node[] CallArguments()
    {
        Zone outer = zone;
        zone = Top;
        var args = Arguments();
        zone = outer;
        return [.. args];
    }

    /// <summary>What the formula has to be known for, because it uses this function.</summary>
    void NoteFunction(FunctionDef def)
    {
        if (def.Volatile) Volatile = true;
        if (def.AtRunTime) AtRunTime = true;
        if (def.ComplexText) ComplexText = true;
        // A cell's address and a formula's text change when rows or columns move, as its row and its column do.
        if (def.Name is "ROW" or "COLUMN" or "CELL" or "FORMULATEXT") AsksWhere = true;
        if (def.Name is "SUBTOTAL" or "AGGREGATE") Subtotals = true;
    }

    Node FunctionName(FunctionDef def)
    {
        NoteFunction(def);
        return new FunctionNameNode(def);
    }

    /// <summary>What follows Sheet1! : a cell, a range, whole columns or whole rows. start: where the worksheet's name begins.</summary>
    Node OnSheet(ReadOnlySpan<char> name, int start)
    {
        var sheet = book.FindSheet(name);
        // No worksheet's name holds [, ] or a colon. A quoted name that does is a reference into another workbook
        // ('[1]Price list'!A1) or through several worksheets ('Jan 2024:Feb 2024'!B2), which this engine does not
        // read, as it does not read them unquoted. #REF! would be an answer, and IFERROR makes a usable 0 of it.
        if (sheet == null && name.IndexOfAny("[]:") >= 0) throw new FormulaSyntaxException("A reference this engine does not read.");
        bool missing = sheet == null;
        if (missing) NamesMissingSheet = true;
        if (t.Kind == TokenKind.CellRef) return CellOrArea(sheet, missing);
        // Sheet1!#REF!: a reference whose cells were deleted, as Excel writes it; with # when it was to a spilled range.
        if (t.Kind == TokenKind.Error && t.ErrorValue == ErrorCode.Ref)
        {
            t.Next();
            if (t.IsOp('#')) SpillSign(start);
            return new ConstNode(Value.Err(ErrorCode.Ref));
        }
        if (TryColumnRange(sheet, missing, out var columns)) return columns;
        if (TryRowRange(sheet, missing, out var rows)) return rows;
        // North!Total: a name that belongs to that worksheet, or a name of the workbook written with a worksheet.
        if (t.Kind == TokenKind.Name && sheet != null)
        {
            var word = t.Span;
            var save = t;
            t.Next();
            if (!t.IsOp('(') && !t.IsOp(':') && !t.IsOp('!'))
            {
                UsesNames = true;
                if (Defined(word, sheet) is { } defined) return Marks == null ? defined : new NameNode(defined, false);
            }
            t = save;
        }
        throw new FormulaSyntaxException("A reference this engine does not read.");
    }

    Node CellOrArea(Sheet? sheet, bool missing)
    {
        int r0 = t.Row, c0 = t.Col;
        bool r0Fixed = t.RowAbs, c0Fixed = t.ColAbs;
        if (nameDepth > 0 && !(r0Fixed && c0Fixed)) movesWithCell = true;
        t.Next();
        if (!t.IsOp(':'))
        {
            if (missing) return new ConstNode(Value.Err(ErrorCode.Ref));
            var one = new RefTemplate(sheet, Down(r0, r0Fixed), r0Fixed, Across(c0, c0Fixed), c0Fixed, Down(r0, r0Fixed), r0Fixed, Across(c0, c0Fixed), c0Fixed);
            Note(one);
            return new CellRefNode(one);
        }
        t.Next();
        if (t.Kind != TokenKind.CellRef) throw new FormulaSyntaxException("A range must end at a cell.");
        int r1 = t.Row, c1 = t.Col;
        bool r1Fixed = t.RowAbs, c1Fixed = t.ColAbs;
        if (nameDepth > 0 && !(r1Fixed && c1Fixed)) movesWithCell = true;
        t.Next();
        var area = new RefTemplate(sheet, Down(r0, r0Fixed), r0Fixed, Across(c0, c0Fixed), c0Fixed, Down(r1, r1Fixed), r1Fixed, Across(c1, c1Fixed), c1Fixed);
        return Area(area, missing);
    }

    /// <summary>
    /// The row of a reference as RefTemplate keeps it: the row itself, or its distance from the formula's. A name used
    /// in A1 finds the cell above it at the other end of the worksheet, XFD1048576: that is one up and one to the left.
    /// </summary>
    readonly int Down(int at, bool isFixed) => isFixed ? at : nameDepth > 0 && at > Sheet.MaxRows / 2 ? at - Sheet.MaxRows : at - row;
    readonly int Across(int at, bool isFixed) => isFixed ? at : nameDepth > 0 && at > Sheet.MaxColumns / 2 ? at - Sheet.MaxColumns : at - col;

    Node Area(RefTemplate area, bool missing)
    {
        if (missing) return new ConstNode(Value.Err(ErrorCode.Ref));
        Note(area);
        return new AreaRefNode(area);
    }

    readonly void Note(RefTemplate reference, int uses = 1)
    {
        for (int i = 0; i < Refs.Count; i++)
            if (Refs[i].Equals(reference)) { EagerUses[i] += uses; return; }
        Refs.Add(reference);
        EagerUses.Add(uses);
    }

    /// <summary>Takes back one use counted by <see cref="Note"/>: the reference stands where a function reads it cell by cell.</summary>
    void ReadAsNeeded(Node argument)
    {
        RefTemplate reference;
        if (argument is CellRefNode cell) reference = cell.Ref;
        else if (argument is AreaRefNode area) reference = area.Ref;
        else return;
        for (int i = 0; i < Refs.Count; i++)
            if (Refs[i].Equals(reference)) { EagerUses[i]--; return; }
    }

    // Whole columns and rows keep their place wherever the formula goes: SUM(B:B) filled down a column is one formula.
    bool TryColumnRange(Sheet? sheet, bool missing, out Node node)
    {
        var save = t;
        node = null!;
        bool fixed0 = t.IsOp('$'), fixed1;
        if (fixed0) t.Next();
        int c0 = t.Kind == TokenKind.Name ? Tokenizer.ColumnNumber(t.Span) : -1;
        if (c0 >= 0)
        {
            bool named = sheet == null && TypedLocal(t.Span);
            t.Next();
            if (t.IsOp(':'))
            {
                t.Next();
                fixed1 = t.IsOp('$');
                if (fixed1) t.Next();
                int c1 = t.Kind == TokenKind.Name ? Tokenizer.ColumnNumber(t.Span) : -1;
                if (c1 >= 0)
                {
                    // In a typed LET(a,A1,b,A5,SUM(a:b)) the range may be the one between the names' cells, not the
                    // columns A to B. Which of the two Excel reads has not been seen: the formula is not calculated.
                    if (named || (sheet == null && TypedLocal(t.Span)))
                        throw new FormulaSyntaxException("A range that may be columns or lie between names of LET or LAMBDA.");
                    t.Next();
                    if (nameDepth > 0 && !(fixed0 && fixed1)) movesWithCell = true;
                    node = Area(new RefTemplate(sheet, 0, true, c0, true, Sheet.MaxRows - 1, true, c1, true), missing);
                    return true;
                }
            }
        }
        t = save;
        return false;
    }

    bool TryRowRange(Sheet? sheet, bool missing, out Node node)
    {
        var save = t;
        node = null!;
        bool fixed0 = t.IsOp('$'), fixed1;
        if (fixed0) t.Next();
        if (t.Kind == TokenKind.Number && t.IsInteger && t.Number >= 1 && t.Number <= Sheet.MaxRows)
        {
            int r0 = (int)t.Number - 1;
            t.Next();
            if (t.IsOp(':'))
            {
                t.Next();
                fixed1 = t.IsOp('$');
                if (fixed1) t.Next();
                if (t.Kind == TokenKind.Number && t.IsInteger && t.Number >= 1 && t.Number <= Sheet.MaxRows)
                {
                    int r1 = (int)t.Number - 1;
                    t.Next();
                    if (nameDepth > 0 && !(fixed0 && fixed1)) movesWithCell = true;
                    node = Area(new RefTemplate(sheet, r0, true, 0, true, r1, true, Sheet.MaxColumns - 1, true), missing);
                    return true;
                }
            }
        }
        t = save;
        return false;
    }

    Node Call(ReadOnlySpan<char> name, int start)
    {
        // Excel writes newer functions with a prefix in the file: _xlfn.STDEV.S, _xlfn._xlws.FILTER.
        name = Unprefixed(name);
        // LET and LAMBDA are not functions: the names they give are read as the formula is read.
        if (name.Equals("LET", StringComparison.OrdinalIgnoreCase)) { Put(start, "_xlfn."); return Let(); }
        if (name.Equals("LAMBDA", StringComparison.OrdinalIgnoreCase)) { Put(start, "_xlfn."); return Lambda(); }
        // _xlpm.f(4): what a name of LET or a parameter holds, called.
        if (Marked(ref name, out _))
        {
            var held = Local(name);
            var given = CallArguments();
            if (held != null) return Call(held, given);
            Why("a call of " + name.ToString() + ", which no LET or LAMBDA gives");
            return Unsupported();
        }
        bool anchorArray = name.Equals("ANCHORARRAY", StringComparison.OrdinalIgnoreCase), single = name.Equals("SINGLE", StringComparison.OrdinalIgnoreCase);
        if (Marks != null && (anchorArray || single)) throw new FormulaSyntaxException("A user types # and @.");
        var def = anchorArray || single ? null : FunctionTable.Find(name);
        if (Marks != null && def?.Name == "ECMA.CEILING") throw new FormulaSyntaxException("Not a function that Excel offers.");
        if (def != null) Put(start, FunctionTable.FileMark(def));
        if (def == null && !anchorArray && !single)
        {
            // No function of that name: a name that LET gave, a parameter, or a name of the workbook, called (Fact(5)).
            // A function's own name calls the function, whatever else bears the name: LET(sum,5,SUM(sum,1)) is 6.
            Node? callee = Local(name);
            if (callee != null) Put(start, "_xlpm.");
            else
            {
                UsesNames = true;
                callee = Defined(name);
            }
            if (Marks != null && (callee == null || !FunctionPlaces.MayYield(callee))) throw new FormulaSyntaxException("What is called is not a function.");
            if (callee != null) return Call(callee, CallArguments());
        }
        // What stands inside the brackets is read as the function reads it. SINGLE is the @ sign as files write it, and
        // ANCHORARRAY the # sign: neither changes how what stands inside is read.
        Zone outer = zone;
        if (Ordinary && def == null && !anchorArray && !single) zone = Zone.Unknown;
        var args = Arguments(Ordinary ? def : null, outer);
        zone = outer;

        if (anchorArray && args.Count == 1 && args[0] is CellRefNode) return Spill(args[0]);
        if (anchorArray && args.Count == 1 && args[0] is ConstNode { Value: { Kind: ValueKind.Error, Error: ErrorCode.Ref } }) return args[0];
        if (single && args.Count == 1) return Single(args[0]);

        if (def == null || args.Count < def.MinArgs || args.Count > def.MaxArgs)
        {
            Why(def == null ? name.ToString().ToUpperInvariant() : def.Name + " with " + args.Count + (args.Count == 1 ? " argument" : " arguments"));
            return Unsupported();
        }
        if (Marks != null && !Enters(def, args)) throw new FormulaSyntaxException("Not what Excel lets a user enter.");
        NoteFunction(def);
        if (def.Name == "IRR")
        {
            SeveralRates |= args.Exists(given => Shape.ListsReferences(given));
            ratesOfGiven |= args.Exists(given => Shape.ListsReferences(given, given: true));
        }
        // A row or a column is several values, and so may be what REDUCE and SCAN begin with. MAP and MAKEARRAY give one at a time.
        else if (def.Name is "BYROW" or "BYCOL" or "REDUCE" or "SCAN" && Shape.TakesRatesOf(args[^1]))
            SeveralRates |= def.Name switch
            {
                "BYROW" => args[0] is not AreaRefNode row || !Shape.OneColumn(row.Ref),
                "BYCOL" => args[0] is not AreaRefNode column || !Shape.OneRow(column.Ref),
                _ => Shape.IsSeveral(args[0])
            };
        asksAboutCells |= FunctionTable.AsksAboutCells(def);
        if (args.Count > 0 && args[^1] is CallNode last && !ReferenceEquals(last, ofName) && !ReferenceEquals(last, bracketed)) last.Takes = FunctionTable.AsLast(def);
        int lazy = FunctionTable.ArgumentsReadAsNeeded(def.Name);
        // The arguments of one value that read one cell of a range where the function stands.
        int one = Ordinary && FunctionTable.InsideOne(def, outer) == Zone.Value ? def.Ones : 0;
        for (int i = 0; i < args.Count; i++)
        {
            if (i < 31 && (lazy >> i & 1) != 0) ReadAsNeeded(args[i]);
            else if ((one == -1 || (i < 31 && (one >> i & 1) != 0)) && args[i] is AreaRefNode) ReadAsNeeded(args[i]);
            // A function where this one takes a value leaves the formula not calculated.
            if (!FunctionPlaces.Takes(def, i, args.Count)) args[i] = Plain(args[i]);
        }
        // A direct ROUND can settle a cancellation before the result is read.
        // Copy the sum node: a defined name can share it with other formulas.
        if (def.Name == "ROUND" && args.Count == 2 && args[0] is BinaryNode { Op: '+' or '-' } sum &&
            args[1] is ConstNode { Value.Kind: ValueKind.Number } digits && Math.Abs(digits.Value.Number) < 32768)
            args[0] = new BinaryNode(sum.Op, sum.Left, sum.Right) { RoundPlace = (int)Value.Whole(digits.Value.Number), Last = sum.Last };
        return new FuncNode(FunctionTable.For(def, args), [.. args]);
    }

    /// <summary>
    /// Whether Excel lets a user enter the function with these arguments: references where it takes nothing else, whole
    /// pairs, and from CELL and HYPERLINK nothing about the computer or the world outside the workbook.
    /// </summary>
    static bool Enters(FunctionDef def, List<Node> args)
    {
        var (first, step) = FunctionTable.Pairs(def);
        if ((args.Count - first) % step != 0) return false;
        int references = FunctionTable.ReferencesOnly(def);
        for (int i = 0; references != 0 && i < args.Count; i++)
            if (Shape.Said(references, i) && !Refers(args[i])) return false;
        string? text = args.Count > 0 && args[0] is ConstNode { Value.Kind: ValueKind.Text } literal ? literal.Value.Text : null;
        return def.Name switch
        {
            "CELL" => text != null && Array.Exists(ofCell, facts => facts.Equals(text, StringComparison.OrdinalIgnoreCase)),
            "HYPERLINK" => text != null && text.StartsWith('#') && new Tokenizer(text.AsSpan(1)) is { Kind: TokenKind.CellRef } cell && cell.Length == text.Length - 1,
            // The k-th largest and its kin take the k and nothing after it.
            // An order with each range but the only one: =SORTBY(A1:A5,B1:B5,1,C1:C5) cannot be entered.
            "SORTBY" => args.Count == 2 || (args.Count & 1) == 1,
            "AGGREGATE" => args.Count == 4 || args[0] is not ConstNode { Value.IsNumber: true } which || which.Value.Number < 14,
            _ => true,
        };
    }

    static readonly string[] ofCell = ["address", "col", "color", "contents", "format", "parentheses", "prefix", "protect", "row", "type", "width"];

    /// <summary>Whether Excel takes the part of a formula for a reference, whatever it turns out to be when it is worked out.</summary>
    static bool Refers(Node node) => node switch
    {
        CellRefNode or AreaRefNode or SpillRefNode or SingleNode or NameNode or NameAgainNode or LocalNode or LetNode or CallNode => true,
        ConstNode constant => constant.Value.Error == ErrorCode.Ref,
        FuncNode call => FunctionTable.HandsReference(call.Def),
        _ => false,
    };

    /// <summary>{1,2;3,4}: commas between columns, semicolons between rows.</summary>
    Node ArrayLiteral()
    {
        t.Next();
        var values = new List<Value>();
        int cols = -1, inRow = 0, rows = 1;
        while (true)
        {
            double sign = 1;
            // (A file with {- 1} is damaged to Excel, although it takes spaces everywhere else between { and }.)
            if (Marks != null && (t.IsOp('-') || t.IsOp('+')) && t.SpaceAfter) throw new FormulaSyntaxException("A space after a sign.");
            if (t.IsOp('-')) { sign = -1; t.Next(); }
            else if (t.IsOp('+')) t.Next();
            else sign = 0;
            if (Marks != null && sign != 0 && t.Kind != TokenKind.Number) throw new FormulaSyntaxException("A sign before a value that is no number.");
            if (sign == 0) sign = 1;
            switch (t.Kind)
            {
                case TokenKind.Number:
                    if (!double.IsFinite(t.Number)) throw new FormulaSyntaxException(TooLarge);
                    values.Add(Value.Num(sign * t.Number));
                    break;
                case TokenKind.String: values.Add(Value.Str(t.StringValue())); break;
                case TokenKind.Error when t.ErrorValue is not (ErrorCode.Unsupported or ErrorCode.Circular): values.Add(Value.Err(t.ErrorValue)); break;
                case TokenKind.Name when t.Span.Equals("TRUE", StringComparison.OrdinalIgnoreCase): values.Add(Value.Bool(true)); break;
                case TokenKind.Name when t.Span.Equals("FALSE", StringComparison.OrdinalIgnoreCase): values.Add(Value.Bool(false)); break;
                default: throw new FormulaSyntaxException("An array may hold only plain values.");
            }
            t.Next();
            inRow++;
            if (t.IsOp(',')) { t.Next(); continue; }
            if (cols < 0) cols = inRow;
            else if (cols != inRow) throw new FormulaSyntaxException("The rows of an array must be equally long.");
            inRow = 0;
            if (t.IsOp(';')) { t.Next(); rows++; continue; }
            Expect('}');
            break;
        }
        var array = new ArrayValue(rows, cols);
        for (int i = 0; i < values.Count; i++) array.Set(i, values[i]);
        array.DetectNumbers();
        return new ConstNode(Value.Arr(array));
    }
}
