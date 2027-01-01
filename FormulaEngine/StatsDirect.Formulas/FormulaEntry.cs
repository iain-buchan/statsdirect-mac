#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace StatsDirect.Formulas;

/// <summary>
/// A formula as a user typed it, made into the text a file holds. The page checks what is typed as it is typed
/// (Grid/formula-entry.mjs); this is the second look, by the engine's own reader, before the text goes into a file. A
/// file writes some things in its own way: a mark before each newer function (_xlfn.STDEV.S), before the names of LET
/// and LAMBDA (_xlpm.x) and before a function that is handed over (_xleta.SUM), and @ and # as functions. What is not
/// read here, and what Excel does not take in a file, is refused: for one such formula Excel calls the whole workbook
/// damaged. (Excel for Mac 16.118, December 2026: 110,000 formulas it took and 2,400 it did not.)
/// </summary>
public sealed class FormulaEntry
{
    /// <summary>The longest formula a cell can hold, without its =.</summary>
    const int MostCharacters = 8191;
    /// <summary>The longest that Excel can hold of one as it is kept in memory, in bytes, less a little (Size). It took a sum of 2,040 cells and not one of 2,100.</summary>
    const int MostBytes = 16000;
    readonly Workbook book = new();
    internal Workbook Book => book;

    /// <param name="names">The names of the workbook: what each refers to, and the worksheet it belongs to, if to one.</param>
    public FormulaEntry(IEnumerable<string> sheets, IEnumerable<(string Name, string RefersTo, string? Sheet)>? names = null)
    {
        foreach (string name in sheets) book.AddSheet(name);
        foreach (var (name, refersTo, sheet) in names ?? [])
            if (sheet == null) book.DefineName(name, refersTo);
            else if (book.FindSheet(sheet) is { } scope) book.DefineName(name, refersTo, scope);
    }

    /// <summary>
    /// The worksheets as they are now, each with the name it had in the file (null for one that was added). The names of
    /// the workbook follow, as they do in the file. False when the worksheets cannot be named so.
    /// </summary>
    public bool Worksheets(IReadOnlyList<(string? Before, string Now)> now)
    {
        var were = book.Sheets.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
        var kept = new List<(Sheet Sheet, string Name)>();
        foreach (var (before, name) in now)
            if (before == null) continue;
            else if (!were.Remove(before, out var sheet)) return false;
            else kept.Add((sheet, name));
        // Two worksheets can have changed names with each other, and a new one can have the name of one that is gone: each
        // first takes a name that no other has. Those that are gone go last, as a workbook keeps at least one worksheet.
        var taken = now.Select(n => n.Now).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string Free(Sheet sheet)
        {
            string name = "~" + sheet.Id;
            while (taken.Contains(name) || book.FindSheet(name) != null) name = "~" + name;
            return name;
        }
        foreach (var sheet in kept.Where(k => k.Sheet.Name != k.Name).Select(k => k.Sheet).Concat(were.Values))
            if (book.RenameSheet(sheet, Free(sheet)) != null) return false;
        foreach (var (sheet, name) in kept)
            if (sheet.Name != name && book.RenameSheet(sheet, name) != null) return false;
        foreach (var (before, name) in now)
            if (before == null && book.InsertSheet(book.Sheets.Count, name, out _) != null) return false;
        foreach (var gone in were.Values)
            if (book.DeleteSheet(gone) != null) return false;
        return true;
    }

    /// <summary>
    /// The file's text of a formula that was typed, without its =, on this worksheet; null when it is not one that can
    /// be entered. "dynamic": it is written as a dynamic array formula, which may fill cells.
    /// </summary>
    public string? ToFile(string typed, string sheet, bool dynamic)
    {
        if (typed.Length is 0 or > MostCharacters || !Typed(typed)) return null;
        var marks = new List<Mark>();
        if (!Read(typed, sheet, dynamic, marks)) return null;
        // The marks were found in the order in which the parts were read, a function after what stands in its brackets. What opens
        // a function comes before a name that is replaced at the same place.
        var file = new StringBuilder(typed.Length + 16);
        int from = 0;
        foreach (var mark in marks.OrderBy(m => m.At).ThenBy(m => m.Over))
        {
            file.Append(typed, from, mark.At - from).Append(mark.Put);
            from = mark.At + mark.Over;
        }
        file.Append(typed, from, typed.Length - from);
        return file.Length > MostCharacters ? null : file.ToString();
    }

    /// <summary>Whether the engine reads the formula, as a file holds it. One that it does not read is not written over.</summary>
    public bool Reads(string text, string sheet, bool dynamic) => text.Length is > 0 and <= MostCharacters && Read(text, sheet, dynamic, null);

    /// <summary>Whether a formula, as a file holds it, takes the IRR of several ranges at once. Excel for Mac may close when it works that out.</summary>
    public bool SeveralRates(string text, string sheet)
    {
        if (text.Length is 0 or > MostCharacters || book.FindSheet(sheet) is not { } home) return false;
        var parser = new Parser(book, home, 0, 0, 0, FormulaKind.Dynamic);
        parser.ParseFormula(text);
        return parser.SeveralRates;
    }

    bool Read(string text, string sheet, bool dynamic, List<Mark>? marks)
    {
        if (book.FindSheet(sheet) is not { } home) return false;
        var parser = new Parser(book, home, 0, 0, 0, dynamic ? FormulaKind.Dynamic : FormulaKind.Ordinary) { Marks = marks };
        parser.ParseFormula(text);
        return !parser.Failed && !(marks != null && parser.NamesMissingSheet);
    }

    /// <summary>
    /// What the page has to know of the names of a workbook, to check a formula that uses one: "call" for one that may be a
    /// function, "one" for a single value, "cells" for a "column", a "row" or an "area" of cells (or a range of one "cell"), and nothing for
    /// any other formula. A single value is to Excel a cell, a text, TRUE, FALSE, an error or a number with one sign at most: (5), 5%, --5 and
    /// a name for another name are calculations, whatever they give, and so are cells in brackets. "whole" is a whole number from 1 on, which INDEX takes for one row or
    /// column; "leads" the range that a calculation begins with in Excel's memory, where each function stands after its arguments: XLOOKUP
    /// takes it for all of it. A formula with NOW, OFFSET or the like begins there with a word that says so. (Asked of Excel for Windows:
    /// excel-shown.txt, -5 and -6.) "ranges" is said of a name that stands for several ranges at once, as OFFSET gives them for a list of
    /// rows: IRR is not typed over it; "rates" of one whose own formula takes such an IRR, which is not typed at all; "ratesOf" of a function that would do
    /// so where it is given several values. Excel's own names (Print_Area) are left out: they are not typed here.
    /// </summary>
    internal static void WriteNames(System.Text.Json.Utf8JsonWriter writer, Workbook book)
    {
        if (book.Names.Count == 0 && book.Sheets.All(s => s.Names == null)) return;
        writer.WriteStartArray("names");
        foreach (string name in book.Names.Keys) Write(name, null);
        foreach (var sheet in book.Sheets)
            if (sheet.Names != null) foreach (string name in sheet.Names.Keys) Write(name, sheet);
        writer.WriteEndArray();

        void Write(string name, Sheet? scope)
        {
            if (Parser.IsExcelsOwn(name)) return;
            // A name of the workbook is read on a worksheet that has none of its own spelt the same.
            var home = scope ?? book.Sheets.FirstOrDefault(s => s.Names?.ContainsKey(name) != true);
            if (home == null) return;
            var parser = new Parser(book, home, 0, 0);
            var node = parser.NameAlone(name, scope);
            writer.WriteStartObject();
            writer.WriteString("name", name);
            if (scope != null) writer.WriteString("sheet", scope.Name);
            string text = (scope?.Names ?? book.Names)[name];
            bool ofName = BeginsWithName(text), direct = !ofName && !text.TrimStart().StartsWith('(');
            if (FunctionPlaces.MayYield(node)) writer.WriteBoolean("call", true);
            else if (direct && node is AreaRefNode area) writer.WriteString("cells", Kind(area));
            else if (direct && IsOne(node, text))
            {
                writer.WriteBoolean("one", true);
                if ((node is UnaryNode { Op: '+' } sign ? sign.Operand : node) is ConstNode { Value: { IsNumber: true, Number: >= 1 and <= Sheet.MaxRows and var n } } && n == Math.Floor(n))
                    writer.WriteBoolean("whole", true);
            }
            else if (!ofName && !parser.Volatile && First(node) is { } first) writer.WriteString("leads", Kind(first));
            if (!parser.Failed && Shape.ListsReferences(node)) writer.WriteBoolean("ranges", true);
            if (parser.SeveralRates) writer.WriteBoolean("rates", true);
            if (!parser.Failed && Shape.TakesRatesOf(node)) writer.WriteBoolean("ratesOf", true);
            writer.WriteEndObject();
        }

        static string Kind(AreaRefNode area) => (Shape.OneColumn(area.Ref), Shape.OneRow(area.Ref)) switch
        {
            (true, true) => "cell",
            (true, false) => "column",
            (false, true) => "row",
            _ => "area",
        };

        // Whether another name stands first, after signs, brackets and functions. (The reader has put its cells there already.)
        static bool BeginsWithName(string text)
        {
            for (var t = new Tokenizer(text); ;)
            {
                if (t.Kind == TokenKind.Op && t.Op is '+' or '-' or '(') { t.Next(); continue; }
                bool word = Word(t);
                t.Next();
                if (word && t.Kind == TokenKind.Op && t.Op == '(') { t.Next(); continue; }
                if (t.Kind == TokenKind.Op && t.Op == '!') { t.Next(); word = Word(t); t.Next(); }
                return word && !(t.Kind == TokenKind.Op && t.Op == ':');
            }
        }
        static bool Word(Tokenizer t) => t.Kind == TokenKind.Name && !t.Span.Equals("TRUE", StringComparison.OrdinalIgnoreCase) && !t.Span.Equals("FALSE", StringComparison.OrdinalIgnoreCase);

        static bool IsOne(Node node, string text) => node switch
        {
            ConstNode constant => constant.Value.Kind != ValueKind.Array,
            CellRefNode => true,
            UnaryNode { Op: '-' or '+', Operand: ConstNode { Value.IsNumber: true } } => !text.Contains('('),
            _ => false,
        };

        static AreaRefNode? First(Node node) => node switch
        {
            AreaRefNode area => area,
            UnaryNode unary => First(unary.Operand),
            BinaryNode binary => First(binary.Left),
            FuncNode { Args.Length: > 0 } call => First(call.Args[0]),
            _ => null,
        };
    }

    /// <summary>
    /// What a file may hold and a user may not type: line breaks, and characters that do not show; the file's own marks;
    /// a number of more than fifteen figures, which Excel would cut without a word, and one that no cell can hold; a text
    /// longer than Excel takes; and more than Excel holds.
    /// </summary>
    static bool Typed(string text)
    {
        foreach (var rune in text.EnumerateRunes())
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ||
                rune == Rune.ReplacementChar) return false;
        int bytes = 0, end = 0;
        bool joined = false;
        for (var t = new Tokenizer(text); t.Kind != TokenKind.End; t.Next())
        {
            if (text.AsSpan(end, t.Start - end).ContainsAnyExcept(' ') || (end == 0 && t.IsOp('='))) return false;
            bool joins = t.IsOp(':') || t.IsOp('!');
            if (t.Start > end && (joined || joins)) return false;
            end = t.Start + t.Length;
            joined = joins;
            bytes += Size(t);
            switch (t.Kind)
            {
                case TokenKind.Bad or TokenKind.MemoOpen or TokenKind.MemoSep or TokenKind.MemoClose: return false;
                case TokenKind.Name when t.Span.StartsWith("_xl", StringComparison.OrdinalIgnoreCase) && !t.Before('!'): return false;
                case TokenKind.String when t.StringValue().Length > 255: return false;
                case TokenKind.Number when !Kept(t.Span): return false;
                case TokenKind.Error when t.ErrorValue > ErrorCode.NA: return false;
            }
        }
        return end > 0 && bytes <= MostBytes && !text.AsSpan(end).ContainsAnyExcept(' ');
    }

    /// <summary>How many bytes a part of a formula takes in Excel's memory, or a few more.</summary>
    static int Size(in Tokenizer t) => t.Kind switch
    {
        TokenKind.Number => t.IsInteger && t.Number <= 65535 ? 3 : 9,
        TokenKind.String => 4 + 2 * t.Length,
        TokenKind.Name => t.Before('(') ? 16 : 7,
        TokenKind.CellRef or TokenKind.QuotedName => 7,
        TokenKind.Error => 2,
        _ => 1,
    };

    static bool Kept(ReadOnlySpan<char> written)
    {
        int power = written.IndexOfAny('E', 'e');
        var figures = (power < 0 ? written : written[..power]).ToString().Replace(".", "").Trim('0');
        double number = double.Parse(written, NumberStyles.Float, CultureInfo.InvariantCulture);
        if (figures.Length == 0) return power < 0 || (int.TryParse(written[(power + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int zeros) && Math.Abs(zeros) <= 308);
        return figures.Length <= 15 && number is > 2.2250738585072014e-308 and <= 9.99999999999999e307;
    }
}

/// <summary>A change that makes typed text the file's text: at a place, how many characters go, and what is put there.</summary>
internal readonly record struct Mark(int At, int Over, string Put);

internal static partial class FunctionTable
{
    /// <summary>The functions that a file writes with a mark before their names: all that came with Excel 2010 and after.</summary>
    static readonly HashSet<string> newer = new(Newer.Split(' '), StringComparer.OrdinalIgnoreCase);
    const string Newer =
        "ACOT ACOTH AGGREGATE ARABIC ARRAYTOTEXT BASE BETA.DIST BETA.INV BINOM.DIST BINOM.DIST.RANGE BINOM.INV BITAND BITLSHIFT BITOR BITRSHIFT BITXOR " +
        "BYCOL BYROW CEILING.MATH CEILING.PRECISE CHISQ.DIST CHISQ.DIST.RT CHISQ.INV CHISQ.INV.RT CHISQ.TEST CHOOSECOLS CHOOSEROWS COMBINA CONCAT " +
        "CONFIDENCE.NORM CONFIDENCE.T COT COTH COVARIANCE.P COVARIANCE.S CSC CSCH DAYS DECIMAL DROP ENCODEURL ERF.PRECISE ERFC.PRECISE EXPAND EXPON.DIST " +
        "F.DIST F.DIST.RT F.INV F.INV.RT F.TEST FILTERXML FLOOR.MATH FLOOR.PRECISE FORECAST.ETS FORECAST.ETS.CONFINT FORECAST.ETS.SEASONALITY " +
        "FORECAST.ETS.STAT FORECAST.LINEAR FORMULATEXT GAMMA GAMMA.DIST GAMMA.INV GAMMALN.PRECISE GAUSS GROUPBY HSTACK HYPGEOM.DIST IFNA IFS IMCOSH IMCOT " +
        "IMCSC IMCSCH IMSEC IMSECH IMSINH IMTAN ISFORMULA ISOMITTED ISOWEEKNUM LOGNORM.DIST LOGNORM.INV MAKEARRAY MAP MAXIFS MINIFS MODE.MULT MODE.SNGL " +
        "MUNIT NEGBINOM.DIST NORM.DIST NORM.INV NORM.S.DIST NORM.S.INV NUMBERVALUE PDURATION PERCENTILE.EXC PERCENTILE.INC PERCENTOF PERCENTRANK.EXC " +
        "PERCENTRANK.INC PERMUTATIONA PHI PIVOTBY POISSON.DIST QUARTILE.EXC QUARTILE.INC RANDARRAY RANK.AVG RANK.EQ REDUCE REGEXEXTRACT REGEXREPLACE " +
        "REGEXTEST RRI SCAN SEC SECH SEQUENCE SHEET SHEETS SKEW.P SORTBY STDEV.P STDEV.S SWITCH T.DIST T.DIST.2T T.DIST.RT T.INV T.INV.2T T.TEST TAKE " +
        "TEXTAFTER TEXTBEFORE TEXTJOIN TEXTSPLIT TOCOL TOROW TRIMRANGE UNICHAR UNICODE UNIQUE VALUETOTEXT VAR.P VAR.S VSTACK WEIBULL.DIST WRAPCOLS " +
        "WRAPROWS XLOOKUP XMATCH XOR Z.TEST";

    /// <summary>What a file writes before the function's name.</summary>
    internal static string FileMark(FunctionDef def) => def.Name is "FILTER" or "SORT" ? "_xlfn._xlws." : newer.Contains(def.Name) ? "_xlfn." : "";

    /// <summary>
    /// The arguments that Excel takes only as references to cells, in the way of Shape's lists: =COUNTIF({1,2},1) cannot be
    /// entered, and a file that holds it is damaged to Excel. (Excel for Mac 16.118, December 2026.)
    /// </summary>
    internal static int ReferencesOnly(FunctionDef def) => def.Name switch
    {
        "AREAS" or "COLUMN" or "COUNTBLANK" or "COUNTIF" or "FORMULATEXT" or "ISFORMULA" or "OFFSET" or "PHONETIC" or "ROW" => 1,
        "CELL" or "RANK" or "RANK.AVG" or "RANK.EQ" => 2,
        "AVERAGEIF" or "SUMIF" => 1 | 4,
        "COUNTIFS" => Shape.EvenOnes,
        "AVERAGEIFS" or "MAXIFS" or "MINIFS" or "SUMIFS" => 1 | Shape.OddOnes,
        "DAVERAGE" or "DCOUNT" or "DCOUNTA" or "DGET" or "DMAX" or "DMIN" or "DPRODUCT" or "DSTDEV" or "DSTDEVP" or "DSUM" or "DVAR" or "DVARP" => 1,
        "SUBTOTAL" => Shape.Rest,
        "AGGREGATE" => Shape.FromFifth,
        _ => 0,
    };

    /// <summary>The functions that Excel takes for a reference where it takes nothing else: they may hand one on.</summary>
    internal static bool HandsReference(FunctionDef def) => handReference.Contains(def.Name);
    static readonly HashSet<string> handReference =
        ["INDEX", "OFFSET", "INDIRECT", "CHOOSE", "IF", "IFS", "SWITCH", "XLOOKUP", "TAKE", "DROP", "TRIMRANGE", "REDUCE"];

    /// <summary>How many arguments go together after the first ones: a range and what is looked for in it.</summary>
    internal static (int First, int Step) Pairs(FunctionDef def) => def.Name switch
    {
        "COUNTIFS" or "IFS" => (0, 2),
        "AVERAGEIFS" or "MAXIFS" or "MINIFS" or "SUMIFS" => (1, 2),
        _ => (0, 1),
    };

    /// <summary>
    /// The table that the page's check goes by, as Grid/formula-functions.json holds it (there with one part more, from excel-places.txt: how
    /// Excel decides in which form a typed formula is stored; EntryTests.PageTable): for each function the least and the
    /// most arguments, the file's mark (0 none, 1 _xlfn., 2 _xlfn._xlws.), whether it may hand a reference on (1), and which arguments
    /// must be references.
    /// </summary>
    internal static string PageTable()
    {
        var text = new StringBuilder("{\n");
        foreach (var def in table.Values.Where(d => d.Name != "ECMA.CEILING").OrderBy(d => d.Name, StringComparer.Ordinal))
        {
            string mark = FileMark(def);
            text.Append(CultureInfo.InvariantCulture, $"\"{def.Name}\":[{def.MinArgs},{def.MaxArgs},{(mark.Length == 0 ? 0 : mark.Length == 6 ? 1 : 2)},{(HandsReference(def) ? 1 : 0)},{ReferencesOnly(def)}],\n");
        }
        text.Length -= 2;
        return text.Append("\n}\n").ToString();
    }
}
