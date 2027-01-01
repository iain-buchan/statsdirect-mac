#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace StatsDirect.Formulas;

internal enum TokenKind : byte { End, Number, String, Error, Name, QuotedName, CellRef, Op, Bad, MemoOpen, MemoSep, MemoClose }

/// <summary>
/// The marks of a remembered reference. When rows or columns are deleted, a reference into them is lost to the user
/// (it reads #REF!), but the formula keeps what stood there, so that taking the deletion back gives the reference back
/// exactly (StructureText). A remembered reference is written into the formula's text between three characters that no
/// file and no keyboard gives: the opening, with a letter for the kind and the number of the change that made it; a
/// break between its parts; and the close. No text that comes from outside holds these characters
/// (<see cref="Outside"/>).
/// </summary>
internal static class Memo
{
    public const char Open = '\u0002', Close = '\u0003', Break = '\u0004';
    /// <summary>Nothing of the reference is left: it reads #REF!. One part: the reference as it stood.</summary>
    public const char Dead = 'D';
    /// <summary>Part of the reference is left. Two parts: the reference as it reads now, and as it stood.</summary>
    public const char Cut = 'C';

    public static bool In(ReadOnlySpan<char> text) => text.IndexOfAnyInRange(Open, Break) >= 0;

    /// <summary>
    /// Formula text from a file or a keyboard: should it hold any of the three characters where a formula is read
    /// (inside quotation marks they are text like any other), they are made harmless.
    /// </summary>
    public static ReadOnlySpan<char> Outside(ReadOnlySpan<char> text)
    {
        if (!In(text)) return text;
        char[]? clean = null;
        for (var t = new Tokenizer(text); t.Kind != TokenKind.End; t.Next())
        {
            if (t.Kind is not (TokenKind.MemoOpen or TokenKind.MemoSep or TokenKind.MemoClose or TokenKind.Bad) || text[t.Start] is < Open or > Break) continue;
            // The opening mark is a token of several characters, and ends with the break.
            for (int i = t.Start; i < t.Start + t.Length; i++)
                if (text[i] is >= Open and <= Break) (clean ??= text.ToArray())[i] = '\uFFFD';
        }
        return clean ?? text;
    }
}

/// <summary>
/// Cuts formula text into tokens. It is used twice: to write the key by which formulas that differ only in position
/// are recognised as one, and by the parser.
/// </summary>
internal ref struct Tokenizer
{
    readonly ReadOnlySpan<char> text;
    int pos;

    public TokenKind Kind;
    public int Start, Length;
    public double Number;
    /// <summary>A number written with digits only, which may be a row number in 1:5.</summary>
    public bool IsInteger;
    /// <summary>For a cell reference: row and column counted from zero, and whether each has a dollar sign.</summary>
    public int Row, Col;
    public bool RowAbs, ColAbs;
    /// <summary>The operator. Two-character operators have a letter: L for &lt;=, G for &gt;=, N for &lt;&gt;.</summary>
    public char Op;
    public ErrorCode ErrorValue;
    /// <summary>For the opening of a remembered reference: its kind and the number of the change that made it.</summary>
    public char MemoKind;
    public int MemoId;

    public Tokenizer(ReadOnlySpan<char> formula)
    {
        text = formula;
        pos = 0;
        Kind = TokenKind.End;
        while (pos < text.Length && char.IsWhiteSpace(text[pos])) pos++;
        if (pos < text.Length && text[pos] == '=') pos++;
        Next();
    }

    public readonly ReadOnlySpan<char> Span => text.Slice(Start, Length);
    /// <summary>Whether this sign comes next, spaces apart.</summary>
    public readonly bool Before(char sign) => text[(Start + Length)..].TrimStart(' ') is [var next, ..] && next == sign;
    /// <summary>Whether a space follows this part.</summary>
    public readonly bool SpaceAfter => Start + Length < text.Length && text[Start + Length] == ' ';
    /// <summary>Where the part before this one ends.</summary>
    public readonly int EndBefore
    {
        get
        {
            int end = Start;
            while (end > 0 && char.IsWhiteSpace(text[end - 1])) end--;
            return end;
        }
    }
    public readonly bool IsOp(char op) => Kind == TokenKind.Op && Op == op;

    /// <summary>The text between the quotation marks, with doubled marks made single.</summary>
    public readonly string StringValue()
    {
        var inner = text.Slice(Start + 1, Length - 2);
        return inner.Contains('"') ? inner.ToString().Replace("\"\"", "\"") : inner.ToString();
    }

    public readonly string QuotedNameValue()
    {
        var inner = text.Slice(Start + 1, Length - 2);
        return inner.Contains('\'') ? inner.ToString().Replace("''", "'") : inner.ToString();
    }

    static bool IsNameStart(char c) => char.IsLetter(c) || c == '_' || c == '\\';
    static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '\\' || c == '?';

    public void Next()
    {
        while (pos < text.Length && char.IsWhiteSpace(text[pos])) pos++;
        Start = pos;
        if (pos >= text.Length) { Kind = TokenKind.End; Length = 0; return; }
        char c = text[pos];

        if (char.IsAsciiDigit(c) || (c == '.' && pos + 1 < text.Length && char.IsAsciiDigit(text[pos + 1]))) { ReadNumber(); return; }
        if (c == '"') { ReadQuoted('"', TokenKind.String); return; }
        if (c == '\'') { ReadQuoted('\'', TokenKind.QuotedName); return; }
        if (c == '#' && ReadError()) return;
        if (c is >= Memo.Open and <= Memo.Break && ReadMemo(c)) return;
        if (c == '$' || IsNameStart(c))
        {
            if (ReadCellRef()) return;
            if (c == '$') { Single('$'); return; }
            while (pos < text.Length && IsNameChar(text[pos])) pos++;
            Kind = TokenKind.Name; Length = pos - Start;
            return;
        }
        if (pos + 1 < text.Length)
        {
            char d = text[pos + 1];
            char two = c == '<' && d == '=' ? 'L' : c == '>' && d == '=' ? 'G' : c == '<' && d == '>' ? 'N' : '\0';
            if (two != '\0') { Kind = TokenKind.Op; Op = two; pos += 2; Length = 2; return; }
        }
        if ("+-*/^&=<>%(),;:!{}@#".Contains(c)) { Single(c); return; }
        Kind = TokenKind.Bad; pos++; Length = 1;
    }

    void Single(char op) { Kind = TokenKind.Op; Op = op; pos++; Length = 1; }

    bool ReadMemo(char c)
    {
        if (c == Memo.Break) { Kind = TokenKind.MemoSep; pos++; Length = 1; return true; }
        if (c == Memo.Close) { Kind = TokenKind.MemoClose; pos++; Length = 1; return true; }
        int i = pos + 1;
        if (i >= text.Length || text[i] is not (Memo.Dead or Memo.Cut)) return false;
        char kind = text[i++];
        int id = 0, digits = 0;
        while (i < text.Length && char.IsAsciiDigit(text[i]) && digits < 9) { id = id * 10 + (text[i] - '0'); i++; digits++; }
        if (digits == 0 || i >= text.Length || text[i] != Memo.Break) return false;
        Kind = TokenKind.MemoOpen; MemoKind = kind; MemoId = id; Length = i + 1 - pos; pos = i + 1;
        return true;
    }

    void ReadNumber()
    {
        int i = pos;
        bool integer = true;
        while (i < text.Length && char.IsAsciiDigit(text[i])) i++;
        if (i < text.Length && text[i] == '.') { integer = false; i++; while (i < text.Length && char.IsAsciiDigit(text[i])) i++; }
        if (i < text.Length && (text[i] == 'E' || text[i] == 'e'))
        {
            int j = i + 1;
            if (j < text.Length && (text[j] == '+' || text[j] == '-')) j++;
            if (j < text.Length && char.IsAsciiDigit(text[j]))
            {
                integer = false;
                while (j < text.Length && char.IsAsciiDigit(text[j])) j++;
                i = j;
            }
        }
        Kind = TokenKind.Number; Length = i - pos; IsInteger = integer;
        Number = ReadFifteen(text.Slice(pos, Length));
        pos = i;
    }

    /// <summary>
    /// A number written into a formula. Excel keeps its first fifteen significant figures and makes the rest zeros:
    /// 0.30000000000000004 is 0.3 and 123456789012345678 is 123456789012345000.
    /// </summary>
    internal static double ReadFifteen(ReadOnlySpan<char> written)
    {
        int significant = 0, cut = -1;
        for (int i = 0; i < written.Length; i++)
        {
            char c = written[i];
            if (c is 'E' or 'e') break;
            if (!char.IsAsciiDigit(c) || (significant == 0 && c == '0')) continue;
            if (++significant > 15 && c != '0' && cut < 0) cut = i;
        }
        if (cut < 0) return double.Parse(written, NumberStyles.Float, CultureInfo.InvariantCulture);
        Span<char> kept = written.Length <= 64 ? stackalloc char[written.Length] : new char[written.Length];
        written.CopyTo(kept);
        for (int i = cut; i < kept.Length && kept[i] is not ('E' or 'e'); i++)
            if (char.IsAsciiDigit(kept[i])) kept[i] = '0';
        return double.Parse(kept, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    void ReadQuoted(char quote, TokenKind kind)
    {
        int i = pos + 1;
        while (i < text.Length)
        {
            if (text[i] == quote)
            {
                if (i + 1 < text.Length && text[i + 1] == quote) { i += 2; continue; }
                break;
            }
            i++;
        }
        if (i >= text.Length) { Kind = TokenKind.Bad; Length = text.Length - pos; pos = text.Length; return; }
        Kind = kind; Length = i + 1 - pos; pos = i + 1;
    }

    bool ReadError()
    {
        var rest = text[pos..];
        for (var code = ErrorCode.Null; code <= ErrorCode.Unsupported; code++)
        {
            string name = Value.ErrorText(code);
            if (rest.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            {
                Kind = TokenKind.Error; ErrorValue = code; Length = name.Length; pos += name.Length;
                return true;
            }
        }
        return false;
    }

    /// <summary>A1, $A1, A$1 or $A$1, when what follows shows that it is not the start of a longer name.</summary>
    bool ReadCellRef()
    {
        int i = pos;
        bool colAbs = false, rowAbs = false;
        if (i < text.Length && text[i] == '$') { colAbs = true; i++; }
        int col = 0, letters = 0;
        while (i < text.Length && char.IsAsciiLetter(text[i]) && letters < 4) { col = col * 26 + (char.ToUpperInvariant(text[i]) - 'A' + 1); i++; letters++; }
        if (letters == 0 || letters > 3) return false;
        if (i < text.Length && text[i] == '$') { rowAbs = true; i++; }
        int row = 0, digits = 0;
        while (i < text.Length && char.IsAsciiDigit(text[i]) && digits < 8) { row = row * 10 + (text[i] - '0'); i++; digits++; }
        if (digits == 0 || digits > 7 || row == 0 || row > Sheet.MaxRows || col > Sheet.MaxColumns) return false;
        if (i < text.Length && (IsNameChar(text[i]) || text[i] == '(' || text[i] == '!')) return false;
        Kind = TokenKind.CellRef; Length = i - pos; pos = i;
        Row = row - 1; Col = col - 1; RowAbs = rowAbs; ColAbs = colAbs;
        return true;
    }

    /// <summary>Column letters as a number from zero, or -1 when the text is not one to three letters within the sheet.</summary>
    public static int ColumnNumber(ReadOnlySpan<char> letters)
    {
        if (letters.Length is 0 or > 3) return -1;
        int col = 0;
        foreach (char c in letters)
        {
            if (!char.IsAsciiLetter(c)) return -1;
            col = col * 26 + (char.ToUpperInvariant(c) - 'A' + 1);
        }
        return col <= Sheet.MaxColumns ? col - 1 : -1;
    }

    public static string ColumnLetters(int col)
    {
        Span<char> buffer = stackalloc char[3];
        int at = 3;
        for (col++; col > 0; col = (col - 1) / 26) buffer[--at] = (char)('A' + (col - 1) % 26);
        return new string(buffer[at..]);
    }
}

/// <summary>
/// Capitals as names are compared in a workbook, those of worksheets, functions and its own (StringComparer.OrdinalIgnoreCase): letter by
/// letter, and no letter beyond ASCII as one of ASCII. For ToUpperInvariant alone a long s (ſ) is an S, and the worksheets S and ſ one.
/// </summary>
internal static class Capitals
{
    public static void Write(ReadOnlySpan<char> name, Span<char> to)
    {
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i], capital = char.ToUpperInvariant(c);
            to[i] = capital < 128 && c >= 128 ? c : capital;
        }
    }

    public static string Of(ReadOnlySpan<char> name)
    {
        if (name.Length == 0) return "";
        Span<char> to = name.Length <= 128 ? stackalloc char[name.Length] : new char[name.Length];
        Write(name, to);
        return to.ToString();
    }
}

/// <summary>
/// The key by which a formula is recognised wherever it has been filled: the formula's text with every cell reference
/// written as a distance from the formula's own cell. B2/(C2/100)^2 in F2 and B3/(C3/100)^2 in F3 have one key.
/// The same text read as another kind of formula is another formula.
/// </summary>
internal static class FormulaKey
{
    public static ReadOnlySpan<char> Build(ReadOnlySpan<char> formula, int row, int col, ref char[] buffer,
        FormulaKind kind = FormulaKind.Dynamic, int rows = 1, int cols = 1, bool refused = false)
    {
        // A reference of two characters (A1) may take twenty in the key: R[-1048575]C[-16383].
        if (buffer.Length < formula.Length * 10 + 64) buffer = new char[formula.Length * 10 + 64];
        int n = 0, nameAt = -1, nameFrom = 0, end = -1;
        var t = new Tokenizer(formula);
        for (; t.Kind != TokenKind.End; end = t.Start + t.Length, t.Next())
        {
            // The spaces between two parts are part of the formula: between two ranges a space is Excel's sign for the
            // cells they share, so SUM(Female Adults) is not SUM(FemaleAdults), and "a" "b" is not "a""b". Kept as
            // they were written, every cell also shows its formula as it was entered (Codex's review of 19080dc2,
            // finding 11).
            if (end >= 0 && t.Start > end) { formula[end..t.Start].CopyTo(buffer.AsSpan(n)); n += t.Start - end; }
            switch (t.Kind)
            {
                case TokenKind.CellRef:
                    buffer[n++] = 'R'; Part(buffer, ref n, t.RowAbs, t.Row, row);
                    buffer[n++] = 'C'; Part(buffer, ref n, t.ColAbs, t.Col, col);
                    nameAt = -1;
                    break;
                case TokenKind.Name:
                    nameAt = n; nameFrom = t.Start;
                    Capitals.Write(t.Span, buffer.AsSpan(n)); n += t.Length;
                    break;
                default:
                    // A worksheet's name keeps its capitals in the key, as one in quotation marks does: Data!A1 and
                    // data!A1 read the same cell, but are two formulas, so that each cell shows what was written in it.
                    if (nameAt >= 0 && t.IsOp('!')) formula.Slice(nameFrom, n - nameAt).CopyTo(buffer.AsSpan(nameAt));
                    nameAt = -1;
                    t.Span.CopyTo(buffer.AsSpan(n)); n += t.Length;
                    break;
            }
        }
        if (kind != FormulaKind.Dynamic)
        {
            buffer[n++] = '\u0001';
            buffer[n++] = kind switch { FormulaKind.Ordinary => 'O', FormulaKind.Fixed => 'F', _ => 'N' };
            if (kind == FormulaKind.Fixed || (kind == FormulaKind.NotRead && (rows != 1 || cols != 1)))
            {
                rows.TryFormat(buffer.AsSpan(n), out int written, default, CultureInfo.InvariantCulture); n += written;
                buffer[n++] = refused ? '!' : 'x';
                cols.TryFormat(buffer.AsSpan(n), out written, default, CultureInfo.InvariantCulture); n += written;
            }
        }
        return buffer.AsSpan(0, n);
    }

    static void Part(char[] buffer, ref int n, bool absolute, int value, int home)
    {
        if (!absolute) { buffer[n++] = '['; value -= home; }
        value.TryFormat(buffer.AsSpan(n), out int written, default, CultureInfo.InvariantCulture);
        n += written;
        if (!absolute) buffer[n++] = ']';
    }

    /// <summary>
    /// The formula as it reads in another cell: relative references moved by the distance between the two cells.
    /// Everything else stays as it is written, the spaces too (a space between two ranges is Excel's sign for the
    /// cells they share).
    /// </summary>
    public static string Shifted(ReadOnlySpan<char> formula, int rows, int cols)
    {
        var result = new System.Text.StringBuilder(formula.Length + 8);
        var t = new Tokenizer(formula);
        int copied = t.Start;
        for (; t.Kind != TokenKind.End; t.Next())
        {
            if (t.Kind != TokenKind.CellRef) continue;
            result.Append(formula[copied..t.Start]);
            copied = t.Start + t.Length;
            int row = t.RowAbs ? t.Row : t.Row + rows, col = t.ColAbs ? t.Col : t.Col + cols;
            if (row < 0 || col < 0 || row >= Sheet.MaxRows || col >= Sheet.MaxColumns) { result.Append("#REF!"); continue; }
            if (t.ColAbs) result.Append('$');
            result.Append(Tokenizer.ColumnLetters(col));
            if (t.RowAbs) result.Append('$');
            result.Append(row + 1);
        }
        result.Append(formula[copied..]);
        return result.ToString();
    }
}
