#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

namespace StatsDirect.Formulas;

/// <summary>
/// More text functions: CLEAN, the text before and after a delimiter, text split into an array, and values written
/// out as text. Numbers are written as this engine writes them
/// everywhere, with a full stop for the decimal mark; FIXED, DOLLAR and NUMBERVALUE, which turn on a region's
/// marks, are not here.
/// </summary>
internal static partial class FunctionTable
{
    /// <summary>The longest text a cell holds.</summary>
    const int MostText = 32767;

    /// <summary>The argument is there, and not left out between commas.</summary>
    static bool Has(FuncNode call, int index) => index < call.Args.Length && call.Args[index] is not MissingNode;

    /// <summary>The text in lower case, each character at its place.</summary>
    static string LowerInPlace(string s) => string.Create(s.Length, s, static (span, text) =>
    {
        for (int i = 0; i < text.Length; i++) span[i] = char.ToLowerInvariant(text[i]);
    });

    /// <summary>
    /// An argument as an array with the shape it has: of a range, every cell of it, the empty ones beyond the part of
    /// the sheet in use too. Null when the argument is one value, which is then in <paramref name="one"/>, and when
    /// cells wait for calculation (ctx.Blocked says which).
    /// </summary>
    static ArrayValue? GridOf(EvalContext ctx, Node arg, out Value one) => GridOf(ctx, arg, out one, out _);

    /// <summary>The same; <paramref name="nothing"/> says that the argument is one empty cell, or was left out. An array of one empty value is something.</summary>
    static ArrayValue? GridOf(EvalContext ctx, Node arg, out Value one, out bool nothing)
    {
        one = Value.Empty;
        nothing = false;
        if (ctx.AreaOf(arg, out var area, out Value v))
        {
            bool single = area.IsSingleCell;
            var cells = !ctx.Blocked && ctx.Enter(ref area, shaped: true) ? ctx.RangeToArray(area) : null;
            nothing = single && cells != null && cells.Get(0).IsEmpty;
            return cells;
        }
        if (ctx.Blocked) return null;
        if (v.Kind == ValueKind.Array) return v.AsArray;
        one = v;
        nothing = v.IsEmpty;
        return null;
    }

    /// <summary>One value, typed or in a cell, which is then in <paramref name="one"/>, or the values of a list: a range of several cells as it is written, or an array.</summary>
    static ArrayValue? OneOrList(EvalContext ctx, Node arg, out Value one)
    {
        bool cells = ctx.AreaOf(arg, out var area, out one);
        if (ctx.Blocked) return null;
        if (cells)
        {
            if (!area.IsSingleCell) return ctx.Enter(ref area, shaped: true) ? ctx.RangeToArray(area) : null;
            one = ctx.ReadCell(area.Sheet, area.Row0, area.Col0);
            return null;
        }
        return one.Kind >= ValueKind.Range ? ctx.ToArray(one) : null;
    }

    /// <summary>
    /// The same of an argument that is a list of its own accord (the delimiters of TEXTSPLIT, the columns SORT goes by).
    /// Of a range an ordinary formula reads there what the place is read as; which columns CHOOSECOLS takes
    /// (<paramref name="asOnes"/>) it reads as it reads an argument of one value.
    /// </summary>
    static ArrayValue? AllOf(EvalContext ctx, Node arg, out Value one, bool asOnes = false)
    {
        if (!ctx.Ordinary) return OneOrList(ctx, arg, out one);
        one = asOnes ? Listed(ctx, arg) : ctx.OneOf(arg);
        return !ctx.Blocked && one.Kind >= ValueKind.Range ? ctx.ToArray(one) : null;
    }

    /// <summary>
    /// Delimiters as texts: a range or an array gives each of its values, and an error among them is the answer.
    /// Null with that answer (nothing, when cells wait for calculation).
    /// </summary>
    static string[]? Delimiters(EvalContext ctx, Node arg, bool rejectEmpty, out Value error)
    {
        var cells = AllOf(ctx, arg, out Value one);
        if (cells == null)
        {
            if (ctx.Blocked) { error = Value.Empty; return null; }
            if (!ToText(one, out string s, out error)) return null;
            if (rejectEmpty && s.Length == 0) { error = VALUE; return null; }
            return [s];
        }
        error = default;
        var keys = new string[cells.Count];
        for (int i = 0; i < keys.Length; i++)
        {
            if (!ToText(cells.Get(i), out keys[i], out error)) return null;
            if (rejectEmpty && keys[i].Length == 0) { error = VALUE; return null; }
        }
        return keys;
    }

    /// <summary>The first delimiter found from a place on (to the left of it when going back): where it starts and ends.</summary>
    static (int Start, int End)? Nearest(string hay, string[] keys, int p, bool back)
    {
        (int Start, int End)? best = null;
        int taken = 0;
        foreach (string key in keys)
        {
            EvalContext.Steps(ref taken);
            int at = back ? (p < key.Length ? -1 : hay.LastIndexOf(key, p - 1, StringComparison.Ordinal)) : hay.IndexOf(key, p, StringComparison.Ordinal);
            if (at < 0) continue;
            if (best == null || (back ? at + key.Length > best.Value.End : at < best.Value.Start)) best = (at, at + key.Length);
        }
        return best;
    }

    /// <summary>The nth delimiter without overlaps, from the start or (below nothing) from the end. With matchEnd the end of the text, or its start, counts as one more.</summary>
    static (int Start, int End)? Occurrence(string hay, string[] keys, int n, bool matchEnd)
    {
        // Excel finds an empty delimiter at the start (from the end: at the end), whichever one is asked for.
        if (Array.IndexOf(keys, "") >= 0) return n > 0 ? (0, 0) : (hay.Length, hay.Length);
        int p = n > 0 ? 0 : hay.Length, count = Math.Abs(n);
        for (int k = 1; k <= count; k++)
        {
            var found = Nearest(hay, keys, p, n < 0);
            if (found == null) return matchEnd && k == count ? (n > 0 ? (hay.Length, hay.Length) : (0, 0)) : null;
            if (k == count) return found;
            p = n > 0 ? found.Value.End : found.Value.Start;
        }
        return null;
    }

    /// <summary>TEXTAFTER and TEXTBEFORE. Answers for each text of a range or an array of texts.</summary>
    static Fn Around(bool after) => (ctx, call) =>
    {
        var args = call.Args;
        Value texts = Listed(ctx, args[0]);
        if (ctx.Blocked) return Value.Empty;
        bool instanceGiven = Has(call, 2), notFoundGiven = Has(call, 5), failed = false;
        double instance = 1, mode = 0, matchEnd = 0;
        if (!Num(ctx, call, 2, 1, out instance, out var failure) || !Num(ctx, call, 3, 0, out mode, out failure) || !Num(ctx, call, 4, 0, out matchEnd, out failure)) failed = true;
        if (ctx.Blocked) return Value.Empty;
        Value notFound = notFoundGiven ? One(ctx, args[5]) : Value.Empty;
        if (ctx.Blocked) return Value.Empty;
        string[]? keys = null, lowered = null;
        if (!failed)
        {
            keys = Delimiters(ctx, args[1], rejectEmpty: false, out failure);
            if (keys == null)
            {
                if (ctx.Blocked) return Value.Empty;
                failed = true;
            }
        }
        // The instance is rounded down (-1.2 is -2), a hair under a whole number taken for it.
        double n = Math.Floor(instance + Value.WholeTolerance);
        mode = Math.Truncate(mode);
        matchEnd = Math.Truncate(matchEnd);

        Value For(Value one)
        {
            if (!ToText(one, out string text, out var error)) return error;
            if (failed) return failure;
            if (n == 0 || (mode != 0 && mode != 1) || (matchEnd != 0 && matchEnd != 1)) return VALUE;
            bool empty = Array.IndexOf(keys!, "") >= 0;
            if (text.Length == 0 && empty) return Value.Str("");
            // Where every delimiter is longer than the text nothing is found, at the end of the text neither; and once an
            // instance is given that is #VALUE!, like an instance beyond the text's length.
            if (!empty && Array.TrueForAll(keys!, k => k.Length > text.Length))
                return instanceGiven ? VALUE : !notFoundGiven ? NA : ToText(notFound, out string other, out error) ? Value.Str(other) : error;
            if (!empty && Math.Abs(n) > text.Length) return VALUE;
            int which = (int)Math.Clamp(n, -int.MaxValue, int.MaxValue);
            (int Start, int End)? found;
            if (mode != 0)
            {
                lowered ??= Array.ConvertAll(keys!, LowerInPlace);
                found = Occurrence(LowerInPlace(text), lowered, which, matchEnd == 1);
            }
            else found = Occurrence(text, keys!, which, matchEnd == 1);
            // The value for "not found" comes back as text.
            if (found == null) return !notFoundGiven ? NA : ToText(notFound, out string instead, out error) ? Value.Str(instead) : error;
            return Value.Str(after ? text[found.Value.End..] : text[..found.Value.Start]);
        }

        return texts.Kind >= ValueKind.Range ? ctx.Map(texts, For) : For(texts);
    };

    /// <summary>A value as VALUETOTEXT writes it: an error by its name, text in quotes when strict. Excel puts #CALC! in quotes too.</summary>
    static string AsText(in Value v, bool strict) =>
        v.IsError ? (strict && v.Error == ErrorCode.Calc ? "\"#CALC!\"" : Value.ErrorText(v.Error)) : v.Kind == ValueKind.Text ? (strict ? "\"" + v.Text.Replace("\"", "\"\"") + "\"" : v.Text) : v.ToString();

    static void RegisterMoreText()
    {
        // The control characters, the second set of them (128 to 159) too; DEL and the no-break space stay.
        Reg("CLEAN", 1, 1, Each(v =>
        {
            if (!ToText(v[0], out string s, out var e)) return e;
            var kept = new StringBuilder(s.Length);
            foreach (char c in s)
                if (c > '\x1F' && (c < '\x80' || c > '\x9F')) kept.Append(c);
            return Value.Str(kept.ToString());
        }));
        RegisterCounting(bytes: true);
        // Without a double-byte language ASC and DBCS change nothing, JIS is no function, and no cell holds a reading.
        Reg("ASC|DBCS", 1, 1, Each(v => !ToText(v[0], out string s, out var e) ? e : s.Length > Value.MostRead ? VALUE : Value.Str(s)));
        Reg("JIS", 1, 1, (_, _) => Value.Err(ErrorCode.Name));
        Reg("PHONETIC", 1, 1, (_, _) => NA);
        // Letters, digits, the hyphen, the underscore and the full stop stay; every other character is written as its
        // UTF-8 bytes, each as % and two digits.
        Reg("ENCODEURL", 1, 1, Each(v =>
        {
            if (!ToText(v[0], out string s, out var e)) return e;
            for (int i = 0; i < s.Length; i++)
            {
                // Half of a pair on its own has no UTF-8 bytes.
                if (char.IsHighSurrogate(s[i]))
                {
                    if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) return VALUE;
                    i++;
                }
                else if (char.IsLowSurrogate(s[i])) return VALUE;
            }
            const string digits = "0123456789ABCDEF";
            var text = new StringBuilder(s.Length);
            foreach (byte b in Encoding.UTF8.GetBytes(s))
            {
                char c = (char)b;
                if (b < 128 && (char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')) text.Append(c);
                else text.Append('%').Append(digits[b >> 4]).Append(digits[b & 15]);
            }
            return text.Length > MostText - 1 ? VALUE : Value.Str(text.ToString());
        }));
        // The value of the cell is the friendly name as given, a whole list too, else the link as text.
        Reg("HYPERLINK", 1, 2, (ctx, call) =>
        {
            bool one = ctx.Ordinary && ctx.OuterZone is not (Zone.Arrays or Zone.Shallow);
            Value link = One(ctx, call.Args[0]);
            if (ctx.Blocked) return Value.Empty;
            if (link.IsError) return link;
            if (link.IsLong) return VALUE;
            if (call.Args.Length < 2) return Value.Str(link.ToString());
            Value name = call.Args[1] is MissingNode ? Value.Num(0) : ListedInside(ctx, call.Args[1]);
            return one ? ctx.First(name) : name;
        });
        Reg("TEXTAFTER", 2, 6, Around(after: true));
        Reg("TEXTBEFORE", 2, 6, Around(after: false));

        Reg("TEXTSPLIT", 2, 6, (ctx, call) =>
        {
            var args = call.Args;
            Value first = One(ctx, args[0]);
            if (ctx.Blocked) return Value.Empty;
            if (!ToText(first, out string text, out var e)) return e;
            bool ignoreEmpty = false;
            if (Has(call, 3))
            {
                Value ignore = OneItself(ctx, args[3]);
                if (ctx.Blocked) return Value.Empty;
                if (ignore.IsError) return ignore;
                if (!Truth(ignore, out ignoreEmpty)) return VALUE;
            }
            if (!NumberItself(ctx, call, 4, 0, out double mode, out e)) return e;
            if (ctx.Blocked) return Value.Empty;
            mode = Math.Truncate(mode);
            // The column delimiter may be left out (TEXTSPLIT(t,,";")): no columns then. Neither is #VALUE!.
            bool byCols = Has(call, 1), byRows = Has(call, 2);
            if (!byCols && !byRows) return VALUE;
            string[] cols = [], rows = [];
            if (byCols)
            {
                var keys = Delimiters(ctx, args[1], rejectEmpty: true, out e);
                if (keys == null) return e;
                cols = keys;
            }
            if (byRows)
            {
                var keys = Delimiters(ctx, args[2], rejectEmpty: true, out e);
                if (keys == null) return e;
                rows = keys;
            }
            if (mode != 0 && mode != 1) return VALUE;
            // What fills the short rows is one value; an error may be it, and left empty between commas it is a blank. (Of a range an ordinary
            // formula takes the cell in its own row or column.)
            Value pad = NA;
            if (args.Length > 5)
            {
                var cells = ctx.Ordinary ? AllOf(ctx, args[5], out pad) : GridOf(ctx, args[5], out pad);
                if (cells != null)
                {
                    if (cells.Count != 1) return VALUE;
                    pad = cells.Get(0);
                    // (A list of one, {"none"}, is #VALUE! too.)
                    if (args[5] is not (CellRefNode or AreaRefNode)) ctx.TaintedByFunction = true;
                }
                else if (ctx.Blocked) return Value.Empty;
            }
            if (text.Length == 0) return VALUE;

            string hay = text;
            if (mode != 0)
            {
                hay = LowerInPlace(text);
                cols = Array.ConvertAll(cols, LowerInPlace);
                rows = Array.ConvertAll(rows, LowerInPlace);
            }
            var lines = new List<List<string>> { new() };
            int taken = 0;
            for (int p = 0; ;)
            {
                // The earliest delimiter from here on: a column delimiter before a row delimiter at the same place, then the longer.
                int at = -1, length = 0;
                bool row = false;
                foreach (string key in cols)
                {
                    EvalContext.Steps(ref taken);
                    int i = hay.IndexOf(key, p, StringComparison.Ordinal);
                    if (i >= 0 && (at < 0 || i < at || (i == at && key.Length > length))) { at = i; length = key.Length; }
                }
                foreach (string key in rows)
                {
                    EvalContext.Steps(ref taken);
                    int i = hay.IndexOf(key, p, StringComparison.Ordinal);
                    if (i >= 0 && (at < 0 || i < at || (i == at && row && key.Length > length))) { at = i; length = key.Length; row = true; }
                }
                lines[^1].Add(text[p..(at < 0 ? text.Length : at)]);
                if (at < 0) break;
                if (row) lines.Add(new());
                p = at + length;
            }
            if (ignoreEmpty)
            {
                foreach (var line in lines) line.RemoveAll(s => s.Length == 0);
                lines.RemoveAll(line => line.Count == 0);
                if (lines.Count == 0) return CALC;
            }
            if (lines.Count == 0) return VALUE;
            int width = 0;
            foreach (var line in lines) width = Math.Max(width, line.Count);
            var result = new ArrayValue(lines.Count, width);
            for (int r = 0, k = 0; r < lines.Count; r++)
                for (int c = 0; c < width; c++, k++)
                    result.Set(k, c < lines[r].Count ? Value.Str(lines[r][c]) : pad);
            result.DetectNumbers();
            return Value.Arr(result);
        });

        // Format 0 is concise, 1 strict: text in quotes, and an array in braces.
        Reg("VALUETOTEXT", 1, 2, Each(v =>
        {
            double format = 0;
            if (v.Length > 1 && !ToNum(v[1], out format, out var e)) return e;
            format = Value.Down(format);
            return format != 0 && format != 1 ? VALUE : Value.Str(AsText(v[0], format == 1));
        }));
        Reg("ARRAYTOTEXT", 1, 2, (ctx, call) =>
        {
            var cells = GridOf(ctx, call.Args[0], out Value one, out bool nothing);
            if (cells == null)
            {
                if (ctx.Blocked) return Value.Empty;
                if (one.IsError) return one;
            }
            // An error in one cell by itself is the answer too; in a range or an array it is written as text.
            else if (cells.Count == 1 && cells.Get(0).IsError && ctx.AreaOf(call.Args[0], out _, out _)) return cells.Get(0);
            if (!Num(ctx, call, 1, 0, out double format, out var e)) return e;
            if (ctx.Blocked) return Value.Empty;
            if (nothing) return VALUE;
            format = Value.Down(format);
            if (format != 0 && format != 1) return VALUE;
            bool strict = format == 1;
            int rows = cells?.Rows ?? 1, cols = cells?.Cols ?? 1;
            var tooLong = Value.Err(ErrorCode.Calc);
            if ((long)rows * cols > MostText) return tooLong;
            var text = new StringBuilder(strict ? "{" : "");
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    if (r > 0 || c > 0) text.Append(strict ? (c > 0 ? "," : ";") : ", ");
                    text.Append(AsText(cells == null ? one : cells[r, c], strict));
                }
                if (text.Length > MostText) return tooLong;
            }
            if (strict) text.Append('}');
            return text.Length > MostText ? tooLong : Value.Str(text.ToString());
        });
    }
}
