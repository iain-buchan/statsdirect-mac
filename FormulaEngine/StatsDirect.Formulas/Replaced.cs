#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace StatsDirect.Formulas;

/// <summary>
/// The formulas that something else was put in the place of, for as long as an Undo may bring one back, and what their
/// text does not say of them: what a formula remembers of references that deleted rows or columns took away (Memo),
/// and whether its result was on hold or released from a hold. Whether the file or this engine is right about a result
/// on hold is still the user's to settle when the formula comes back.
///
/// An Undo is told as any edit is: a formula comes into a cell. It is the one that stood there if it comes into the
/// same cell, reads the same, and the rows and columns of the workbook stand as they stood then. So there is one list
/// for each change of rows or columns that stands, of what was replaced after that change, and only the last is looked
/// in: before a change is taken back, every edit made after it has been, and the list goes with the change. A change
/// made again begins a new list, because what the formulas remember is numbered anew.
/// </summary>
internal sealed class ReplacedFormulas
{
    /// <summary>A formula that stood in a cell, and those that stood there before it.</summary>
    sealed class Was(FormulaKind kind, string reads, string kept, CellFlags mark, Was? before)
    {
        public readonly FormulaKind Kind = kind;
        public readonly string Reads = reads, Kept = kept;
        public CellFlags Mark = mark;
        public Was? Before = before;
    }

    readonly List<(StructureRecord? Since, Dictionary<(Sheet Sheet, int Row, int Col), Was> Cells)> lists = [(null, [])];

    /// <summary>The formula of this cell is about to go. Only one with something to remember is kept: any other is all in its text.</summary>
    public void Add(Sheet sheet, int row, int col, FormulaDefinition formula, CellFlags mark)
    {
        if (mark == 0 && !Memo.In(formula.Text)) return;
        string kept = formula.TextAt(row, col), reads = Reading(StructureText.Shown(kept));
        var cells = lists[^1].Cells;
        cells.TryGetValue((sheet, row, col), out var before);
        cells[(sheet, row, col)] = new Was(formula.Kind, reads, kept, mark, Without(before, formula.Kind, reads));
    }

    static Was? Without(Was? list, FormulaKind kind, string reads)
    {
        if (list == null) return null;
        if (list.Kind == kind && list.Reads == reads) return list.Before;
        list.Before = Without(list.Before, kind, reads);
        return list;
    }

    /// <summary>Whether the formula that comes into this cell stood there before. Then: its text as the engine kept it, and whether its result was on hold or released.</summary>
    public bool Find(Sheet sheet, int row, int col, ReadOnlySpan<char> text, FormulaKind kind, out string kept, out CellFlags mark)
    {
        kept = ""; mark = 0;
        var cells = lists[^1].Cells;
        if (cells.Count == 0 || !cells.TryGetValue((sheet, row, col), out var was)) return false;
        string reads = Reading(text);
        for (; was != null; was = was.Before)
        {
            if (was.Kind != kind || was.Reads != reads) continue;
            (kept, mark) = (was.Kept, was.Mark);
            return true;
        }
        return false;
    }

    /// <summary>Rows or columns have been put in or taken out, or that has been done again.</summary>
    public void Begin(StructureRecord change) => lists.Add((change, []));

    /// <summary>The change has been taken back.</summary>
    public void End(StructureRecord change)
    {
        int at = lists.FindLastIndex(x => ReferenceEquals(x.Since, change));
        if (at > 0) lists.RemoveAt(at);
    }

    /// <summary>The user has chosen the results worked out here: the choice is for every result in question, those whose formula is away too.</summary>
    public void Release()
    {
        foreach (var (_, cells) in lists)
            foreach (var first in cells.Values)
                for (var was = first; was != null; was = was.Before)
                    if (was.Mark != 0) was.Mark = CellFlags.Released;
    }

    /// <summary>No edit can be taken back any more.</summary>
    public void Clear()
    {
        lists.Clear();
        lists.Add((null, []));
    }

    /// <summary>
    /// The formula without what may be spelt differently and reads alike: capitals, whether a worksheet's name is in
    /// quotation marks, which corners of a range are named, and the marks that a file puts before the names of newer
    /// functions. The worksheet page knows a formula as the file or the user gave it, until a change makes it read
    /// differently. Here every worksheet's name is in quotation marks, so that it stays apart from the signs beside it:
    /// '-Data'!A1 is a cell of the worksheet -Data, and -Data!A1 the negative of one of Data.
    /// </summary>
    internal static string Reading(ReadOnlySpan<char> formula)
    {
        var s = new StringBuilder(formula.Length);
        int copied = 0;
        var reader = new ReferenceReader(formula);
        while (reader.Next(out var found))
        {
            Words(s, formula[copied..found.Start]);
            var r = found.Ref;
            if (r.HasSheet) { SheetName(s, formula.Slice(r.SheetStart, r.SheetLength), r.SheetQuoted); s.Append('!'); }
            StructureText.Encode(s, r);
            if (r.Spill) s.Append('#');
            copied = found.End;
        }
        Words(s, formula[copied..]);
        return s.ToString();

        static void Words(StringBuilder s, ReadOnlySpan<char> text)
        {
            int end = -1;
            for (var t = new Tokenizer(text); t.Kind != TokenKind.End; end = t.Start + t.Length, t.Next())
            {
                if (end >= 0) s.Append(text[end..t.Start]);
                switch (t.Kind)
                {
                    case TokenKind.String: s.Append(t.Span); break;
                    case TokenKind.QuotedName: SheetName(s, t.Span, quoted: true); break;
                    case TokenKind.Name when t.Before('!'): SheetName(s, t.Span, quoted: false); break;
                    case TokenKind.Name:
                        var name = t.Span;
                        while (name.Length > 6 && name[0] == '_' && name[5] == '.' &&
                               (name.StartsWith("_xlfn", StringComparison.OrdinalIgnoreCase) || name.StartsWith("_xlws", StringComparison.OrdinalIgnoreCase) || name.StartsWith("_xlpm", StringComparison.OrdinalIgnoreCase)))
                            name = name[6..];
                        Upper(s, name);
                        break;
                    default: Upper(s, t.Span); break;
                }
            }
        }

        // An apostrophe in the name is doubled between quotation marks, and cannot stand in one without them.
        static void SheetName(StringBuilder s, ReadOnlySpan<char> name, bool quoted)
        {
            if (!quoted) s.Append('\'');
            Upper(s, name);
            if (!quoted) s.Append('\'');
        }

        static void Upper(StringBuilder s, ReadOnlySpan<char> text)
        {
            foreach (char c in text) s.Append(char.ToUpperInvariant(c));
        }
    }
}
