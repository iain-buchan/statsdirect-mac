#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace StatsDirect.Formulas;

/// <summary>
/// One change to the rows or columns of a worksheet, as the text of formulas sees it: rows or columns put in before a
/// line, or taken out from it on.
/// </summary>
internal readonly struct LineChange
{
    /// <summary>The worksheet whose rows or columns move.</summary>
    public readonly string SheetName;
    public readonly bool Rows, Insert;
    /// <summary>The first row or column put in or taken out, counted from zero, and how many.</summary>
    public readonly int At, Count;
    /// <summary>The number of this change. A reference that the change cannot give back by itself carries it (<see cref="Memo"/>).</summary>
    public readonly int Id;
    /// <summary>The number of the change this one takes back, or 0. What that change put away comes back as it stood.</summary>
    public readonly int Restore;

    public LineChange(string sheetName, bool rows, bool insert, int at, int count, int id, int restore = 0)
    {
        SheetName = sheetName; Rows = rows; Insert = insert; At = at; Count = count; Id = id; Restore = restore;
    }

    public int End => At + Count;
    public int Limit => Rows ? Sheet.MaxRows : Sheet.MaxColumns;

    /// <summary>The change that takes this one back: the same lines taken out again, or put in again.</summary>
    public LineChange Back(int id) => new(SheetName, Rows, !Insert, At, Count, id, Id);

    /// <summary>Where a row or column that stays is after the change.</summary>
    public int Moved(int line) => line < At ? line : Insert ? line + Count : line - Count;
}

internal enum RefShape : byte { Cell, Area, Columns, Rows }

/// <summary>One edge of a reference: a row or a column counted from zero, and whether a dollar sign holds it.</summary>
internal readonly struct RefEdge(int at, bool held)
{
    public readonly int At = at;
    public readonly bool Held = held;
}

/// <summary>A reference found in formula text: where it stands, the worksheet it names, and its edges in order.</summary>
internal struct RefParts
{
    /// <summary>The whole reference in the text: the worksheet's name, the cells, and the # of a spilled range.</summary>
    public int Start, End;
    /// <summary>Where the cells begin, after the worksheet's name and its exclamation mark.</summary>
    public int BodyStart;
    /// <summary>The worksheet's name as written; no length when the reference names none.</summary>
    public int SheetStart, SheetLength;
    public bool SheetQuoted;
    public RefShape Shape;
    /// <summary>
    /// The edges of each direction in order, each with its own dollar sign: Excel orders the rows and the columns of
    /// B$5:A1 apart, and writes A1:B$5.
    /// </summary>
    public RefEdge RowLo, RowHi, ColLo, ColHi;
    /// <summary>A1#: the range that the formula in the cell fills.</summary>
    public bool Spill;

    public readonly bool HasSheet => SheetLength > 0;
}

/// <summary>What <see cref="ReferenceReader"/> found: a reference, or a remembered reference (<see cref="Memo"/>).</summary>
internal struct FoundReference
{
    public int Start, End;
    /// <summary>The reference; for a remembered reference of which part is left, the part that is left.</summary>
    public RefParts Ref;
    public bool IsMemo;
    public char MemoKind;
    public int MemoId;
    /// <summary>Within a remembered reference: the reference as it stood.</summary>
    public int OriginalStart, OriginalEnd;
}

/// <summary>
/// Finds the references in formula text, one after another, as the parser reads them: a cell, a range, whole columns,
/// whole rows, each with or without a worksheet's name, and a cell with # for the range its formula fills. What the
/// parser does not read is left alone: a table's columns in square brackets, a reference into another workbook, and a
/// range through worksheets (Sheet1:Sheet3!A1).
/// </summary>
internal ref struct ReferenceReader
{
    readonly ReadOnlySpan<char> text;
    Tokenizer t;
    int brackets;
    /// <summary>
    /// The last token was a closing square bracket, or the colon after a worksheet's name (Jan:Mar!B2), not after cells
    /// (A1:Data!B2) or a function: a worksheet's name that follows is not a reference to a worksheet of this workbook.
    /// The first name decides, as in Excel: Q1:Q3!A1 begins at the cell Q1, also where a worksheet is called Q1.
    /// </summary>
    bool joined;
    /// <summary>The last token was a word, also one in apostrophes, or a number as in 2024:2026!B2, that is no part of a reference.</summary>
    bool word;
    /// <summary>Where the last #REF! ended. Cells that follow at once are those of a deleted worksheet (#REF!A5), and no reference.</summary>
    int lostEnd;

    public ReferenceReader(ReadOnlySpan<char> formula)
    {
        text = formula;
        t = new Tokenizer(formula);
        brackets = 0;
        joined = word = false;
        lostEnd = -1;
    }

    public bool Next(out FoundReference found)
    {
        found = default;
        while (t.Kind != TokenKind.End)
        {
            if (t.Kind == TokenKind.Bad)
            {
                char c = text[t.Start];
                if (c == '[') brackets++;
                else if (c == ']' && brackets > 0) brackets--;
                joined = c == ']';
                word = false;
                t.Next();
                continue;
            }
            if (brackets > 0) { t.Next(); continue; }
            if (t.Kind == TokenKind.MemoOpen)
            {
                joined = word = false;
                if (ReadMemo(out found)) return true;
                t.Next();
                continue;
            }
            if (t.Kind is TokenKind.Name or TokenKind.QuotedName or TokenKind.CellRef || t.IsOp('$') || (t.Kind == TokenKind.Number && t.IsInteger))
            {
                if (TryReference(ref t, out var parts))
                {
                    bool elsewhere = (joined && parts.HasSheet) || (!parts.HasSheet && parts.Start == lostEnd);
                    joined = word = false;
                    if (elsewhere) continue;
                    found.Ref = parts; found.Start = parts.Start; found.End = parts.End;
                    return true;
                }
            }
            joined = word && t.IsOp(':');
            word = t.Kind is TokenKind.Name or TokenKind.QuotedName or TokenKind.Number;
            if (t.Kind == TokenKind.Error && t.ErrorValue == ErrorCode.Ref) lostEnd = t.Start + t.Length;
            t.Next();
        }
        return false;
    }

    /// <summary>A reference that begins at the token, read to its end; otherwise the tokenizer stays where it was.</summary>
    internal static bool TryReference(ref Tokenizer t, out RefParts r)
    {
        var save = t;
        r = default;
        r.Start = t.Start;
        if (t.Kind is TokenKind.Name or TokenKind.QuotedName)
        {
            var look = t;
            look.Next();
            if (look.IsOp('!'))
            {
                r.SheetStart = t.Start; r.SheetLength = t.Length; r.SheetQuoted = t.Kind == TokenKind.QuotedName;
                look.Next();
                t = look;
            }
            else if (t.Kind == TokenKind.QuotedName) return false;
        }
        r.BodyStart = t.Start;
        if (t.Kind == TokenKind.CellRef)
        {
            RefEdge row = new(t.Row, t.RowAbs), col = new(t.Col, t.ColAbs);
            r.RowLo = r.RowHi = row; r.ColLo = r.ColHi = col;
            r.End = t.Start + t.Length;
            t.Next();
            if (t.IsOp(':'))
            {
                var look = t;
                look.Next();
                if (look.Kind == TokenKind.CellRef)
                {
                    r.Shape = RefShape.Area;
                    RefEdge row1 = new(look.Row, look.RowAbs), col1 = new(look.Col, look.ColAbs);
                    if (row1.At < row.At) r.RowLo = row1; else r.RowHi = row1;
                    if (col1.At < col.At) r.ColLo = col1; else r.ColHi = col1;
                    r.End = look.Start + look.Length;
                    look.Next();
                    t = look;
                }
            }
            if (r.Shape == RefShape.Cell && t.IsOp('#')) { r.Spill = true; r.End = t.Start + 1; t.Next(); }
            return true;
        }
        if (WholeColumns(ref t, ref r) || WholeRows(ref t, ref r)) return true;
        t = save;
        return false;
    }

    static bool WholeColumns(ref Tokenizer t, ref RefParts r)
    {
        var look = t;
        bool held0 = false, held1 = false;
        if (look.IsOp('$')) { held0 = true; look.Next(); }
        int c0 = look.Kind == TokenKind.Name ? Tokenizer.ColumnNumber(look.Span) : -1;
        if (c0 < 0) return false;
        look.Next();
        if (!look.IsOp(':')) return false;
        look.Next();
        if (look.IsOp('$')) { held1 = true; look.Next(); }
        int c1 = look.Kind == TokenKind.Name ? Tokenizer.ColumnNumber(look.Span) : -1;
        if (c1 < 0) return false;
        int end = look.Start + look.Length;
        look.Next();
        // A:C!B5 would be a range through worksheets named A and C.
        if (look.IsOp('!')) return false;
        RefEdge first = new(c0, held0), second = new(c1, held1);
        r.Shape = RefShape.Columns;
        (r.ColLo, r.ColHi) = second.At < first.At ? (second, first) : (first, second);
        r.RowLo = new RefEdge(0, true); r.RowHi = new RefEdge(Sheet.MaxRows - 1, true);
        r.End = end;
        t = look;
        return true;
    }

    static bool WholeRows(ref Tokenizer t, ref RefParts r)
    {
        var look = t;
        bool held0 = false, held1 = false;
        if (look.IsOp('$')) { held0 = true; look.Next(); }
        if (!RowNumber(look, out int r0)) return false;
        look.Next();
        if (!look.IsOp(':')) return false;
        look.Next();
        if (look.IsOp('$')) { held1 = true; look.Next(); }
        if (!RowNumber(look, out int r1)) return false;
        int end = look.Start + look.Length;
        look.Next();
        if (look.IsOp('!')) return false;
        RefEdge first = new(r0, held0), second = new(r1, held1);
        r.Shape = RefShape.Rows;
        (r.RowLo, r.RowHi) = second.At < first.At ? (second, first) : (first, second);
        r.ColLo = new RefEdge(0, true); r.ColHi = new RefEdge(Sheet.MaxColumns - 1, true);
        r.End = end;
        t = look;
        return true;
    }

    static bool RowNumber(in Tokenizer t, out int row)
    {
        row = -1;
        if (t.Kind != TokenKind.Number || !t.IsInteger || !(t.Number >= 1) || !(t.Number <= Sheet.MaxRows)) return false;
        row = (int)t.Number - 1;
        return true;
    }

    /// <summary>A remembered reference, from its opening mark to its close.</summary>
    bool ReadMemo(out FoundReference found)
    {
        found = default;
        var look = t;
        found.IsMemo = true; found.MemoKind = look.MemoKind; found.MemoId = look.MemoId; found.Start = look.Start;
        int after = look.Start + look.Length;
        look.Next();
        if (found.MemoKind == Memo.Cut)
        {
            if (!TryReference(ref look, out found.Ref) || look.Kind != TokenKind.MemoSep) return false;
            after = look.Start + 1;
            look.Next();
        }
        found.OriginalStart = after;
        for (int depth = 1; ; look.Next())
        {
            if (look.Kind == TokenKind.End) return false;
            if (look.Kind == TokenKind.MemoOpen) depth++;
            else if (look.Kind == TokenKind.MemoClose && --depth == 0) break;
        }
        found.OriginalEnd = look.Start;
        found.End = look.Start + 1;
        look.Next();
        t = look;
        return true;
    }
}

/// <summary>
/// The text of formulas when rows or columns are put in or taken out, and when a worksheet is renamed or deleted.
///
/// References follow the cells they name, by Excel's rules: a reference before the line stays, one after it moves, a range
/// across it grows or shrinks, and one whose cells are all taken out is lost and reads #REF!. A reference that has not
/// changed keeps its spelling; one that has is written as Excel writes it.
///
/// Taking a change back must give every formula back exactly, though the user sees #REF! in between. So a reference
/// that the opposite change would not write back as it stood is remembered inside the formula's text
/// (<see cref="Memo"/>): the lost reference whole, or the reference that is left together with the one that stood.
/// The change that takes a change back names it, and opens what it remembered. Changes to one worksheet are taken back
/// in the opposite order to the order they were made in, so what is remembered needs no rewriting in between: when its
/// turn comes, the rows and columns stand as they stood. Changes to other worksheets do not touch it.
/// </summary>
internal static class StructureText
{
    enum Fate : byte { Same, Changed, Lost }

    /// <summary>
    /// The formula text after the change, or null when it stays as it is.
    /// </summary>
    /// <param name="home">The formula stands on the worksheet that changes: its references without a worksheet's name are to that worksheet.</param>
    /// <param name="ofName">
    /// The text is what a workbook name refers to. An edge without a dollar sign is a distance from the cell that uses
    /// the name, and stays; an edge with one moves, by itself when the other edge is a distance.
    /// </param>
    /// <param name="moved">
    /// Set when the formula may give another result: some reference no longer names simply the cells it named. Left
    /// alone otherwise.
    /// </param>
    public static string? Rewrite(ReadOnlySpan<char> text, bool home, in LineChange step, bool ofName, ref bool moved)
    {
        StringBuilder? result = null;
        int copied = 0;
        var reader = new ReferenceReader(text);
        while (reader.Next(out var found))
        {
            string? put = found.IsMemo ? MemoAfter(text, found, home, step, ofName, ref moved) : RefAfter(text, found.Ref, home, step, ofName, ref moved);
            if (put == null) continue;
            result ??= new StringBuilder(text.Length + 24);
            result.Append(text[copied..found.Start]).Append(put);
            copied = found.End;
        }
        return result?.Append(text[copied..]).ToString();
    }

    static string? RefAfter(ReadOnlySpan<char> text, in RefParts r, bool home, in LineChange step, bool ofName, ref bool moved)
    {
        if (!On(text, r, home, step.SheetName)) return null;
        var next = r;
        Fate fate = Apply(ref next, step, ofName, ref moved);
        var was = text[r.Start..r.End];
        if (fate == Fate.Lost) { moved = true; return Wrap(Memo.Dead, step.Id, default, was); }
        // A reference the change leaves as it is may still be one the opposite change would move: a range from the
        // first deleted row to the sheet's last row stays, but rows put in at its first row push it down.
        if (fate == Fate.Same) return GivenBack(r, null, was, step, ofName) ? null : Wrap(Memo.Cut, step.Id, was, was);
        string now = Written(text, r, next);
        return GivenBack(r, now, was, step, ofName) ? now : Wrap(Memo.Cut, step.Id, now, was);
    }

    static string? MemoAfter(ReadOnlySpan<char> text, in FoundReference memo, bool home, in LineChange step, bool ofName, ref bool moved)
    {
        // The change being taken back remembered this reference: it comes back as it stood.
        if (step.Restore != 0 && memo.MemoId == step.Restore) { moved = true; return text[memo.OriginalStart..memo.OriginalEnd].ToString(); }
        // A lost reference waits for its own change to be taken back. Until then nothing moves it.
        if (memo.MemoKind == Memo.Dead) return null;
        if (!On(text, memo.Ref, home, step.SheetName)) return null;
        // Of a reference cut short, the part that is left follows the cells like any reference.
        var next = memo.Ref;
        Fate fate = Apply(ref next, step, ofName, ref moved);
        var whole = text[memo.Start..memo.End];
        if (fate == Fate.Lost) { moved = true; return Wrap(Memo.Dead, step.Id, default, whole); }
        var was = text[memo.Ref.Start..memo.Ref.End];
        if (fate == Fate.Same) return GivenBack(memo.Ref, null, was, step, ofName) ? null : Wrap(Memo.Cut, step.Id, was, whole);
        string now = Written(text, memo.Ref, next);
        return GivenBack(memo.Ref, now, was, step, ofName)
            ? Wrap(Memo.Cut, memo.MemoId, now, text[memo.OriginalStart..memo.OriginalEnd])
            : Wrap(Memo.Cut, step.Id, now, whole);
    }

    /// <summary>
    /// Whether the opposite change, applied to the reference as it now reads, writes it exactly as it stood.
    /// <paramref name="now"/> is the reference's new text, or null when the change left it as it was
    /// (<paramref name="r"/>). The new text is read back as the opposite change will read it: a range that has come
    /// to cover every row is written as whole columns, and whole columns are not moved by rows.
    /// </summary>
    static bool GivenBack(in RefParts r, string? now, ReadOnlySpan<char> was, in LineChange step, bool ofName)
    {
        bool ignored = false;
        var opposite = step.Back(0);
        if (now == null)
        {
            var stays = r;
            return Apply(ref stays, opposite, ofName, ref ignored) == Fate.Same;
        }
        var t = new Tokenizer(now);
        if (!ReferenceReader.TryReference(ref t, out var read) || t.Kind != TokenKind.End) return false;
        var back = read;
        return Apply(ref back, opposite, ofName, ref ignored) == Fate.Changed && was.SequenceEqual(Written(now, read, back));
    }

    /// <summary>Moves the edges of a reference on the changed worksheet. The reference's shape and other direction stay.</summary>
    static Fate Apply(ref RefParts r, in LineChange step, bool ofName, ref bool moved)
    {
        // Whole columns hold every row and whole rows every column: the text stays, though the cells inside move.
        if (step.Rows ? r.Shape == RefShape.Columns : r.Shape == RefShape.Rows) { moved = true; return Fate.Same; }
        RefEdge lo = step.Rows ? r.RowLo : r.ColLo, hi = step.Rows ? r.RowHi : r.ColHi;
        if (ofName && !(lo.Held && hi.Held))
        {
            if (!lo.Held && !hi.Held) return Fate.Same;
            RefEdge held = lo.Held ? lo : hi, distance = lo.Held ? hi : lo;
            int a = held.At, b = held.At;
            if (!Span(ref a, ref b, step, cell: false)) return Fate.Lost;
            if (a == held.At) return Fate.Same;
            held = new RefEdge(a, true);
            (lo, hi) = held.At <= distance.At ? (held, distance) : (distance, held);
        }
        else
        {
            int a = lo.At, b = hi.At;
            if (!Span(ref a, ref b, step, r.Shape == RefShape.Cell)) return Fate.Lost;
            // The same cells, where they now are: wholly before the line, or wholly after it and moved as one.
            bool same = hi.At < step.At || (step.Insert ? lo.At >= step.At && a == lo.At + step.Count && b == hi.At + step.Count
                : lo.At >= step.End && a == lo.At - step.Count && b == hi.At - step.Count);
            if (!same) moved = true;
            if (a == lo.At && b == hi.At) return Fate.Same;
            lo = new RefEdge(a, lo.Held); hi = new RefEdge(b, hi.Held);
        }
        if (step.Rows) { r.RowLo = lo; r.RowHi = hi; } else { r.ColLo = lo; r.ColHi = hi; }
        return Fate.Changed;
    }

    static bool Span(ref int lo, ref int hi, in LineChange step, bool cell) =>
        step.Insert ? InsertSpan(ref lo, ref hi, step.At, step.Count, step.Limit, cell) : DeleteSpan(ref lo, ref hi, step.At, step.Count, step.Limit, cell);

    /// <summary>One direction of a reference after lines are put in before a line. False when it leaves the sheet.</summary>
    internal static bool InsertSpan(ref int lo, ref int hi, int at, int count, int limit, bool cell)
    {
        if (!cell && lo == 0 && hi == limit - 1) return true;
        int a = lo >= at ? lo + count : lo, b = hi >= at ? hi + count : hi;
        if (a > limit - 1 || (cell && b > limit - 1)) return false;
        lo = a; hi = Math.Min(b, limit - 1);
        return true;
    }

    /// <summary>One direction of a reference after lines are taken out. False when nothing of it is left.</summary>
    internal static bool DeleteSpan(ref int lo, ref int hi, int at, int count, int limit, bool cell)
    {
        int end = at + count;
        if (lo >= at && hi < end) return false;
        if (cell)
        {
            if (lo >= at) { lo -= count; hi = lo; }
            return true;
        }
        int a = lo < at ? lo : lo >= end ? lo - count : at;
        // A range that ends on the sheet's last line goes on ending there.
        int b = hi == limit - 1 ? hi : hi < at ? hi : hi >= end ? hi - count : at - 1;
        if (a > b) return false;
        lo = a; hi = b;
        return true;
    }

    /// <summary>Whether the reference is to the named worksheet.</summary>
    static bool On(ReadOnlySpan<char> text, in RefParts r, bool home, ReadOnlySpan<char> sheetName) =>
        r.HasSheet ? SameSheet(text.Slice(r.SheetStart, r.SheetLength), r.SheetQuoted, sheetName) : home;

    internal static bool SameSheet(ReadOnlySpan<char> written, bool quoted, ReadOnlySpan<char> name)
    {
        if (!quoted) return written.Equals(name, StringComparison.OrdinalIgnoreCase);
        var inner = written[1..^1];
        if (!inner.Contains('\'')) return inner.Equals(name, StringComparison.OrdinalIgnoreCase);
        return inner.ToString().Replace("''", "'").AsSpan().Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The reference with new edges: the worksheet's name as it was written, then the cells as Excel writes them.</summary>
    static string Written(ReadOnlySpan<char> text, in RefParts was, in RefParts now)
    {
        var s = new StringBuilder(was.End - was.Start + 8);
        s.Append(text[was.Start..was.BodyStart]);
        Encode(s, now);
        if (was.Spill) s.Append('#');
        return s.ToString();
    }

    /// <summary>
    /// The cells of a reference as Excel writes them: a range over every row is whole columns (A:A), and one over
    /// every column whole rows (1:1).
    /// </summary>
    internal static void Encode(StringBuilder s, in RefParts r)
    {
        if (r.Shape == RefShape.Cell) { Col(s, r.ColLo); Row(s, r.RowLo); return; }
        if (r.ColLo.At == 0 && r.ColHi.At == Sheet.MaxColumns - 1) { Row(s, r.RowLo); s.Append(':'); Row(s, r.RowHi); return; }
        if (r.RowLo.At == 0 && r.RowHi.At == Sheet.MaxRows - 1) { Col(s, r.ColLo); s.Append(':'); Col(s, r.ColHi); return; }
        Col(s, r.ColLo); Row(s, r.RowLo); s.Append(':'); Col(s, r.ColHi); Row(s, r.RowHi);

        static void Col(StringBuilder s, RefEdge e) { if (e.Held) s.Append('$'); s.Append(Tokenizer.ColumnLetters(e.At)); }
        static void Row(StringBuilder s, RefEdge e) { if (e.Held) s.Append('$'); s.Append((e.At + 1).ToString(CultureInfo.InvariantCulture)); }
    }

    static string Wrap(char kind, int id, ReadOnlySpan<char> now, ReadOnlySpan<char> was)
    {
        var s = new StringBuilder(now.Length + was.Length + 16);
        s.Append(Memo.Open).Append(kind).Append(id.ToString(CultureInfo.InvariantCulture)).Append(Memo.Break);
        if (kind == Memo.Cut) s.Append(now).Append(Memo.Break);
        return s.Append(was).Append(Memo.Close).ToString();
    }

    /// <summary>
    /// The formula as the user reads it: a lost reference reads #REF! after the worksheet name it was written with,
    /// and a reference cut short reads as what is left of it.
    /// </summary>
    public static string Shown(string text)
    {
        if (!Memo.In(text)) return text;
        var s = new StringBuilder(text.Length);
        int copied = 0;
        var reader = new ReferenceReader(text);
        while (reader.Next(out var found))
        {
            if (!found.IsMemo) continue;
            s.Append(text, copied, found.Start - copied);
            AppendShown(s, text.AsSpan(found.Start, found.End - found.Start));
            copied = found.End;
        }
        return s.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>What one remembered reference reads as.</summary>
    static void AppendShown(StringBuilder s, ReadOnlySpan<char> memo)
    {
        var reader = new ReferenceReader(memo);
        if (!reader.Next(out var found) || !found.IsMemo) { s.Append("#REF!"); return; }
        if (found.MemoKind == Memo.Cut) { s.Append(memo[found.Ref.Start..found.Ref.End]); return; }
        // Lost: the worksheet's name as the reference had it, then #REF!, and the # of a spilled range.
        var stood = memo[found.OriginalStart..found.OriginalEnd];
        var inner = new ReferenceReader(stood);
        if (!inner.Next(out var last)) { s.Append("#REF!"); return; }
        if (last.IsMemo && last.MemoKind == Memo.Dead) { AppendShown(s, stood[last.Start..last.End]); return; }
        s.Append(stood[last.Ref.Start..last.Ref.BodyStart]).Append("#REF!");
        if (last.Ref.Spill) s.Append('#');
    }

    /// <summary>
    /// For a formula filled down a column, as it reads in one of its rows: the rows at which a change may begin to
    /// treat the formula in another way. Between two such rows next to each other every row is treated alike, so the
    /// formula after the change is again one formula filled down, unless an edge has been cut to a fixed row.
    /// A change to columns treats every row alike but for the way a rewritten range is written.
    /// </summary>
    public static void Breaks(ReadOnlySpan<char> text, int row, bool home, in LineChange step, List<int> breaks)
    {
        if (step.Rows && home) { breaks.Add(step.At); breaks.Add(step.End); }
        var reader = new ReferenceReader(text);
        while (reader.Next(out var found))
        {
            if (found.IsMemo && (found.MemoKind == Memo.Dead || (step.Restore != 0 && found.MemoId == step.Restore))) continue;
            var r = found.Ref;
            if (r.Shape is not (RefShape.Cell or RefShape.Area) || !On(text, r, home, step.SheetName)) continue;
            Edge(r.RowLo, r.RowHi, row, step, breaks);
            if (r.Shape == RefShape.Area) Edge(r.RowHi, r.RowLo, row, step, breaks);
        }

        // An edge that moves with the formula is at edge.At in this row, and at edge.At + d in the row d further down.
        static void Edge(RefEdge edge, RefEdge other, int row, in LineChange step, List<int> breaks)
        {
            if (edge.Held) return;
            int shift = row - edge.At;
            // A range written again has its rows in order, and is written as whole columns when it holds every row:
            // so where the edge passes a held one, and where it stands on the sheet's first row or its last.
            if (other.Held) Around(other.At + shift, breaks);
            Around(shift, breaks);
            Around(Sheet.MaxRows - 1 + shift, breaks);
            if (!step.Rows) return;
            Around(step.At + shift, breaks);
            Around(step.End + shift, breaks);
            Around(Sheet.MaxRows - step.Count + shift, breaks);
        }

        static void Around(int row, List<int> breaks) { breaks.Add(row - 1); breaks.Add(row); breaks.Add(row + 1); }
    }

    /// <summary>A worksheet's name as a reference holds it: in quotation marks, each apostrophe inside doubled.</summary>
    internal static string Quoted(string sheetName) => "'" + sheetName.Replace("'", "''") + "'";

    /// <summary>
    /// A worksheet's name as it stands before the exclamation mark: plain where Excel writes it plain, in quotation
    /// marks otherwise. Quotation marks are right for every name, so a name gets them unless it is beyond doubt that
    /// it needs none: letters of the English alphabet, digits and underscores, beginning with a letter, and nothing
    /// that could be read as a cell (Q1, RC, R1C1) or as TRUE or FALSE.
    /// </summary>
    internal static string BeforeMark(string sheetName) => IsPlain(sheetName) ? sheetName : Quoted(sheetName);

    static bool IsPlain(ReadOnlySpan<char> name)
    {
        if (name.Length == 0 || !char.IsAsciiLetter(name[0])) return false;
        foreach (char c in name)
            if (!char.IsAsciiLetterOrDigit(c) && c != '_') return false;
        // A1 and its like: up to three letters, then digits to the end. More letters name no column.
        int letters = 0;
        while (letters < name.Length && char.IsAsciiLetter(name[letters])) letters++;
        if (letters <= 3 && letters < name.Length)
        {
            int digits = letters;
            while (digits < name.Length && char.IsAsciiDigit(name[digits])) digits++;
            if (digits == name.Length) return false;
        }
        // R1C1 and its like: R, C, RC, R5, C7, R5C7.
        int i = 0;
        if (name[i] is 'R' or 'r') { i++; while (i < name.Length && char.IsAsciiDigit(name[i])) i++; }
        if (i < name.Length && name[i] is 'C' or 'c') { i++; while (i < name.Length && char.IsAsciiDigit(name[i])) i++; }
        if (i == name.Length) return false;
        return !name.Equals("TRUE", StringComparison.OrdinalIgnoreCase) && !name.Equals("FALSE", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The text with a worksheet's new name wherever a reference names the worksheet, also inside what is remembered;
    /// null when nothing names it. The new name is written as Excel writes it: plain where it may be (BeforeMark),
    /// in quotation marks otherwise.
    /// </summary>
    public static string? Renamed(ReadOnlySpan<char> text, ReadOnlySpan<char> from, string to)
    {
        StringBuilder? result = null;
        int copied = 0;
        bool afterBracket = false;
        var t = new Tokenizer(text);
        while (t.Kind != TokenKind.End)
        {
            bool external = afterBracket;
            afterBracket = t.Kind == TokenKind.Bad && text[t.Start] == ']';
            if (t.Kind is not (TokenKind.Name or TokenKind.QuotedName) || external) { t.Next(); continue; }
            var name = t;
            t.Next();
            if (t.IsOp('!'))
            {
                if (name.Kind == TokenKind.QuotedName && Through(name.QuotedNameValue(), from, to) is { } through)
                {
                    result ??= new StringBuilder(text.Length + 16);
                    result.Append(text[copied..name.Start]).Append(Quoted(through));
                    copied = name.Start + name.Length;
                }
                else if (SameSheet(name.Span, name.Kind == TokenKind.QuotedName, from))
                {
                    result ??= new StringBuilder(text.Length + 16);
                    result.Append(text[copied..name.Start]).Append(BeforeMark(to));
                    copied = name.Start + name.Length;
                }
                continue;
            }
            // Sheet1:Sheet3!A1, a range through worksheets: its ends are renamed too.
            if (name.Kind != TokenKind.Name || !t.IsOp(':')) continue;
            var look = t;
            look.Next();
            if (look.Kind != TokenKind.Name) continue;
            var last = look;
            look.Next();
            if (!look.IsOp('!')) continue;
            if (Through(string.Concat(name.Span, ":", last.Span), from, to) is { } both)
            {
                result ??= new StringBuilder(text.Length + 16);
                result.Append(text[copied..name.Start]).Append(Quoted(both));
                copied = last.Start + last.Length;
            }
            t = look;
        }
        return result?.Append(text[copied..]).ToString();

        // 'Sheet1:Sheet3' with one end renamed, or null.
        static string? Through(string name, ReadOnlySpan<char> from, string to)
        {
            int colon = name.IndexOf(':');
            if (colon <= 0 || name.Contains('[')) return null;
            ReadOnlySpan<char> first = name.AsSpan(0, colon), last = name.AsSpan(colon + 1);
            bool a = first.Equals(from, StringComparison.OrdinalIgnoreCase), b = last.Equals(from, StringComparison.OrdinalIgnoreCase);
            return a || b ? string.Concat(a ? to : first, ":", b ? to : last) : null;
        }
    }

    /// <summary>
    /// The text after a worksheet has been deleted: every reference to it has #REF! where the worksheet's name stood
    /// (#REF!A5), as Excel writes it, and a reference already lost on it reads #REF!#REF!. Null when nothing names
    /// the worksheet. Nothing is remembered: deleting a worksheet is not taken back.
    /// </summary>
    public static string? WithoutSheet(ReadOnlySpan<char> text, ReadOnlySpan<char> name)
    {
        StringBuilder? result = null;
        int copied = 0;
        bool afterBracket = false;
        var t = new Tokenizer(text);
        while (t.Kind != TokenKind.End)
        {
            bool external = afterBracket;
            afterBracket = t.Kind == TokenKind.Bad && text[t.Start] == ']';
            if (t.Kind is not (TokenKind.Name or TokenKind.QuotedName) || external) { t.Next(); continue; }
            var sheet = t;
            t.Next();
            if (!t.IsOp('!') || !SameSheet(sheet.Span, sheet.Kind == TokenKind.QuotedName, name)) continue;
            result ??= new StringBuilder(text.Length + 8);
            result.Append(text[copied..sheet.Start]).Append("#REF!");
            copied = t.Start + 1;
            t.Next();
        }
        return result?.Append(text[copied..]).ToString();
    }
}
