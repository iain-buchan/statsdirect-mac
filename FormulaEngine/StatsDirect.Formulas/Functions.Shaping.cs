#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace StatsDirect.Formulas;

/// <summary>
/// Functions that give an array another shape (CHOOSECOLS, CHOOSEROWS, TAKE, DROP, EXPAND, HSTACK, VSTACK, TOCOL,
/// TOROW, WRAPROWS, WRAPCOLS), SORTBY, XMATCH, and what a formula can ask about references and sheets (ADDRESS,
/// AREAS, ISREF, SHEET, SHEETS).
/// </summary>
internal static partial class FunctionTable
{
    const int MostRows = 1048576, MostCols = 16384;
    const string TooLarge = ArrayValue.TooLarge;

    /// <summary>Excel has no empty arrays: an answer with nothing in it is #CALC!.</summary>
    static readonly Value NoArray = Value.Err(ErrorCode.Calc);

    /// <summary>
    /// An argument as an array with its own shape; one value is an array of one. An error given as a value is the
    /// answer (an error in a cell is one of the values). Null with that answer (nothing, when cells wait).
    /// </summary>
    static ArrayValue? Grid(EvalContext ctx, Node arg, out Value error)
    {
        var cells = GridOf(ctx, arg, out Value one);
        error = default;
        if (cells != null) return cells;
        if (ctx.Blocked) { error = Value.Empty; return null; }
        if (one.IsError) { error = one; return null; }
        return ArrayValue.Single(one);
    }

    static bool Zero(out double x)
    {
        x = 0;
        return true;
    }

    static int[] Ints(int from, int to)
    {
        var ints = new int[to - from];
        for (int i = 0; i < ints.Length; i++) ints[i] = from + i;
        return ints;
    }

    /// <summary>The rows and columns of an array, in the order given.</summary>
    static Value Select(ArrayValue a, int[] rows, int[] cols)
    {
        var result = new ArrayValue(rows.Length, cols.Length);
        for (int i = 0, k = 0; i < rows.Length; i++)
            for (int j = 0; j < cols.Length; j++, k++)
                result.Set(k, a[rows[i], cols[j]]);
        result.DetectNumbers();
        return Value.Arr(result);
    }

    /// <summary>CHOOSECOLS and CHOOSEROWS: numbers (an array gives each of its values), below nothing from the end; 0 or beyond the end is #VALUE!.</summary>
    static Fn Chosen(bool columns) => (ctx, call) =>
    {
        var grid = Grid(ctx, call.Args[0], out var e);
        if (grid == null) return e;
        int n = columns ? grid.Cols : grid.Rows;
        var picked = new List<int>();
        for (int i = 1; i < call.Args.Length; i++)
        {
            var cells = AllOf(ctx, call.Args[i], out Value one, asOnes: true);
            if (cells == null && ctx.Blocked) return Value.Empty;
            int count = cells?.Count ?? 1;
            for (int k = 0; k < count; k++)
            {
                // One value on its own is read as a number; in a list nothing but a number is one.
                Value place = cells == null ? one : cells.Get(k);
                if (cells != null && !place.IsNumber && !place.IsError) return VALUE;
                if (!ToNum(place, out double x, out e)) return e;
                double at = Math.Truncate(x);
                if (at == 0 || Math.Abs(at) > n) return VALUE;
                picked.Add(at > 0 ? (int)at - 1 : n + (int)at);
            }
        }
        if ((long)picked.Count * (columns ? grid.Rows : grid.Cols) > RangeArea.MostAsArray) return ctx.Decline(TooLarge);
        int[] selected = picked.ToArray();
        ctx.Selected(selected, columns);
        return columns ? Select(grid, Ints(0, grid.Rows), selected) : Select(grid, selected, Ints(0, grid.Cols));
    };

    /// <summary>TAKE and DROP: the first (below nothing: the last) n of a size, as the span from one place up to another.</summary>
    static (int From, int To) Part(int size, double n, bool given, bool take)
    {
        if (!given) return (0, size);
        int k = (int)Math.Min(Math.Abs(Math.Truncate(n)), size);
        if (take) return n >= 0 ? (0, k) : (size - k, size);
        return n >= 0 ? (k, size) : (0, size - k);
    }

    /// <summary>TAKE and DROP: of a reference a reference, of an array an array.</summary>
    static Fn TakeDrop(bool take) => (ctx, call) =>
    {
        var args = call.Args;
        if (args[0] is MissingNode) return VALUE;
        Use use = ctx.Use;
        bool among = ctx.Among;
        bool rowsGiven = Has(call, 1), colsGiven = Has(call, 2);
        double rows = 0, cols = 0;
        Value e = default;
        if ((rowsGiven && !Num(ctx, args[1], out rows, out e)) || (colsGiven && !Num(ctx, args[2], out cols, out e))) return e;
        if (ctx.Blocked) return Value.Empty;
        bool reference = ctx.AreaOf(args[0], out var area, out Value x);
        if (ctx.Blocked) return Value.Empty;
        if (!reference && x.IsError) return x;
        if (reference && among) return ctx.Decline("TAKE or DROP of a range with several sizes");
        var grid = reference ? null : ctx.ToArray(x);
        if (take && ((rowsGiven && Math.Truncate(rows) == 0) || (colsGiven && Math.Truncate(cols) == 0))) return NoArray;
        var (r0, r1) = Part(reference ? area.Rows : grid!.Rows, rows, rowsGiven, take);
        var (c0, c1) = Part(reference ? area.Cols : grid!.Cols, cols, colsGiven, take);
        if (r1 <= r0 || c1 <= c0) return NoArray;
        if (reference)
        {
            var part = new RangeArea(area.Sheet, area.Row0 + r0, area.Col0 + c0, area.Row0 + r1 - 1, area.Col0 + c1 - 1);
            ctx.Selected(call, part, use);
            return ctx.CellsFor(part, use == Use.Reference ? Use.Reference : Use.Whole);
        }
        ctx.Selected(r0);
        ctx.Selected(r1);
        ctx.Selected(c0);
        ctx.Selected(c1);
        return Select(grid!, Ints(r0, r1), Ints(c0, c1));
    };

    /// <summary>
    /// HSTACK and VSTACK: arrays side by side, or one under another, the shorter ones filled out with #N/A. An error
    /// given as a value is the answer (the first in order); an error in a cell is stacked. An argument left out
    /// between commas is #VALUE!.
    /// </summary>
    static Fn Stack(bool across) => (ctx, call) =>
    {
        var parts = new List<ArrayValue>();
        foreach (var arg in call.Args)
        {
            if (arg is MissingNode) return VALUE;
            var cells = GridOf(ctx, arg, out Value one);
            if (cells == null)
            {
                if (ctx.Blocked) return Value.Empty;
                if (one.IsError) return one;
                cells = ArrayValue.Single(one);
            }
            parts.Add(cells);
        }
        long rows = 0, cols = 0;
        foreach (var part in parts)
        {
            rows = across ? Math.Max(rows, part.Rows) : rows + part.Rows;
            cols = across ? cols + part.Cols : Math.Max(cols, part.Cols);
        }
        // More rows, or more columns, than a sheet has rows are #NUM!.
        if (rows > MostRows || cols > MostRows) return NUM;
        if (rows * cols > RangeArea.MostAsArray) return ctx.Decline(TooLarge);
        var result = new ArrayValue((int)rows, (int)cols);
        for (int i = 0; i < result.Count; i++) result.Set(i, NA);
        int at = 0;
        foreach (var part in parts)
        {
            for (int r = 0; r < part.Rows; r++)
                for (int c = 0; c < part.Cols; c++)
                    result.Set((across ? r : at + r) * (int)cols + (across ? at + c : c), part[r, c]);
            at += across ? part.Cols : part.Rows;
        }
        result.DetectNumbers();
        return Value.Arr(result);
    };

    /// <summary>TOCOL and TOROW: the values of an array row by row (or column by column), without the empty ones (1), the errors (2) or both (3).</summary>
    static Fn Flatten(bool column) => (ctx, call) =>
    {
        var args = call.Args;
        if (args[0] is MissingNode) return VALUE;
        double ignore = 0;
        bool byCol = false;
        if (Has(call, 1))
        {
            if (!Num(ctx, args[1], out ignore, out var e)) return e;
            ignore = Math.Truncate(ignore);
        }
        if (Has(call, 2))
        {
            Value by = One(ctx, args[2]);
            if (by.IsError) return by;
            if (!Truth(by, out byCol)) return VALUE;
        }
        if (ctx.Blocked) return Value.Empty;
        bool valid = ignore >= 0 && ignore <= 3, skipEmpty = valid && ((int)ignore & 1) != 0, skipErrors = valid && ((int)ignore & 2) != 0;
        // Without its empty cells a range is read no further than the part of the sheet in use: a whole column can be given.
        Value one;
        var cells = skipEmpty ? CellsOf(ctx, args[0], out one, out _) : GridOf(ctx, args[0], out one);
        if (cells == null)
        {
            if (ctx.Blocked) return Value.Empty;
            if (one.IsError) return one;
            cells = ArrayValue.Single(one);
        }
        if (!valid) return VALUE;
        var values = new List<Value>();
        int outer = byCol ? cells.Cols : cells.Rows, inner = byCol ? cells.Rows : cells.Cols;
        for (int i = 0; i < outer; i++)
            for (int j = 0; j < inner; j++)
            {
                Value x = byCol ? cells[j, i] : cells[i, j];
                if ((x.IsEmpty && skipEmpty) || (x.IsError && skipErrors)) continue;
                values.Add(x);
            }
        if (values.Count == 0) return NoArray;
        if (values.Count > MostRows) return NUM;
        var result = column ? new ArrayValue(values.Count, 1) : new ArrayValue(1, values.Count);
        for (int i = 0; i < values.Count; i++) result.Set(i, values[i]);
        result.DetectNumbers();
        return Value.Arr(result);
    };

    /// <summary>
    /// WRAPROWS and WRAPCOLS: a row or a column cut into rows (columns) of n, the last filled out (with #N/A unless
    /// told otherwise). Fewer values than n make one line of their own length, not filled out.
    /// </summary>
    static Fn Wrap(bool rows) => (ctx, call) =>
    {
        var grid = GridOf(ctx, call.Args[0], out Value one, out bool nothing);
        if (ctx.Blocked) return Value.Empty;
        if (one.IsError) return one;
        grid ??= ArrayValue.Single(one);
        if (!Num(ctx, call.Args[1], out double count, out Value e)) return e;
        Value pad = Has(call, 2) ? One(ctx, call.Args[2]) : NA;
        if (ctx.Blocked) return Value.Empty;
        if (nothing || grid.Rows > 1 && grid.Cols > 1) return VALUE;
        if (Math.Truncate(count) < 1) return NUM;
        int length = grid.Count, n = (int)Math.Min(Math.Truncate(count), length), lines = (length + n - 1) / n;
        var result = rows ? new ArrayValue(lines, n) : new ArrayValue(n, lines);
        for (int i = 0; i < lines; i++)
            for (int j = 0; j < n; j++)
                result.Set(rows ? i * n + j : j * lines + i, i * n + j < length ? grid.Get(i * n + j) : pad);
        result.DetectNumbers();
        return Value.Arr(result);
    };

    /// <summary>
    /// An empty key finds the first empty cell (from the end: the last), beyond the part of the sheet in use too:
    /// <paramref name="size"/> is the length of the row or column as it was written.
    /// </summary>
    static int BlankPlace(in Vector vector, int size, double searchMode)
    {
        int n = vector.Length;
        if (searchMode < 0 && size > n) return size - 1;
        for (int j = 0; j < n; j++)
        {
            int i = searchMode > 0 ? j : n - 1 - j;
            if (vector[i].IsEmpty) return i;
        }
        return searchMode > 0 && size > n ? n : -1;
    }

    /// <summary>
    /// Excel's search by halving (search mode 2, or -2 on data sorted downwards) over every place of the row or
    /// column: it compares at the middle of the places left, across the kinds of value (numbers, then text, then
    /// logical values), an empty cell or an error being above any key. An equal value is the match, the first of its
    /// run (the last, downwards); otherwise match mode -1 takes the next smaller value and 1 the next larger, as far
    /// as the search came. On data that is not sorted the answer means as little as Excel's, and is the same.
    ///
    /// A key that is an empty cell is above every value, an error too, and equal to an empty cell, beyond the part of
    /// the sheet in use as well: so Excel answered in every such search of the comparison of 28 December 2026.
    /// </summary>
    static int BinaryPlace(in Vector vector, int size, in Value key, double matchMode, bool downwards)
    {
        int lo = 0, hi = size - 1, found = -1;
        bool emptyKey = key.IsEmpty;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            Value v = mid < vector.Length ? vector[mid] : Value.Empty;
            int c = emptyKey ? (v.IsEmpty ? 0 : -1) : v.IsEmpty || v.IsError ? 1 : Value.Compare(v, key);
            if (c == 0)
            {
                found = mid;
                if (downwards) lo = mid + 1; else hi = mid - 1;
            }
            else if ((c < 0) != downwards) lo = mid + 1;
            else hi = mid - 1;
        }
        if (found >= 0 || matchMode == 0) return found;
        // The search ends between hi and lo: the smaller value is at hi upwards, at lo downwards.
        int j = (matchMode == -1) != downwards ? hi : lo;
        return j >= 0 && j < size ? j : -1;
    }

    /// <summary>
    /// The place of a key in a row or column as XLOOKUP and XMATCH find it, from 0; -1 when it is not there. Match
    /// modes 0 (exact), -1 (or the next smaller), 1 (or the next larger) and 2 (wildcards); search modes 1 and -1 (from
    /// the start, from the end), 2 and -2 (by halving, which takes no wildcards: #VALUE! in <paramref name="error"/>).
    /// Match mode 3 is a regular expression (PatternPlace).
    /// </summary>
    static int XFind(EvalContext ctx, FuncNode call, in Vector vector, int size, in Value key, double matchMode, double searchMode, out Value error)
    {
        error = default;
        if (matchMode == 3) return PatternPlace(ctx, vector, size, key, searchMode, out error);
        bool fromEnd = searchMode < 0;
        if (Math.Abs(searchMode) == 2)
        {
            // Wildcards with a search by halving are #VALUE!, for an empty key too (Excel's own answer).
            if (matchMode != 2) return BinaryPlace(vector, size, key, matchMode, fromEnd);
            error = VALUE;
            return -1;
        }
        if (key.IsEmpty)
        {
            int empty = BlankPlace(vector, size, searchMode);
            if (empty >= 0 || matchMode != -1) return empty;
            // No empty cell: an empty key is above everything, so the next smaller value is the largest there is,
            // an error above logical values, those above text, text above numbers (Excel's own answers).
            int largest = -1, rank = 0;
            for (int j = 0; j < vector.Length; j++)
            {
                int i = fromEnd ? vector.Length - 1 - j : j;
                Value v = vector[i];
                int r = v.Kind switch { ValueKind.Error => 4, ValueKind.Boolean => 3, ValueKind.Text => 2, ValueKind.Number => 1, _ => 0 };
                if (r > rank || (r == rank && r is > 0 and < 4 && Value.Compare(v, vector[largest]) > 0)) { largest = i; rank = r; }
            }
            return largest;
        }
        if (matchMode == 0 || matchMode == 2) return ExactPlace(ctx, call, 1, vector, key, wildcards: matchMode == 2, fromEnd);
        // An exact match if there is one; otherwise the nearest value on the side asked for, across the kinds of
        // value (numbers, then text, then logical values).
        int place = ExactPlace(ctx, call, 1, vector, key, wildcards: false, fromEnd);
        if (place >= 0) return place;
        Value best = default;
        for (int j = 0; j < vector.Length; j++)
        {
            int i = fromEnd ? vector.Length - 1 - j : j;
            Value v = vector[i];
            if (v.IsEmpty || v.IsError) continue;
            int c = Value.Compare(v, key);
            if (c == 0) return i;
            if (matchMode == -1 ? c < 0 && (place < 0 || Value.Compare(v, best) > 0) : c > 0 && (place < 0 || Value.Compare(v, best) < 0)) { place = i; best = v; }
        }
        if (place >= 0 || matchMode != 1) return place;
        // Nothing larger: Excel takes an error for larger than any value (its own answers, 28 December 2026), and an
        // empty cell, which comes last in data sorted upwards, for the largest of all.
        for (int j = 0; j < vector.Length; j++)
        {
            int i = fromEnd ? vector.Length - 1 - j : j;
            if (vector[i].IsError) return i;
        }
        return BlankPlace(vector, size, searchMode);
    }

    static string ColumnLetters(int col)
    {
        var letters = new StringBuilder(3);
        for (int n = col + 1; n > 0; n = (n - 1) / 26) letters.Insert(0, (char)('A' + (n - 1) % 26));
        return letters.ToString();
    }

    /// <summary>A name that reads as an address on the sheet, as a reference by row and column numbers, or as a logical value.</summary>
    static bool ReadsAsReference(string s)
    {
        int letters = 0;
        while (letters < s.Length && char.IsAsciiLetter(s[letters])) letters++;
        if (letters is >= 1 and <= 3 && letters < s.Length && s.AsSpan(letters).IndexOfAnyExceptInRange('0', '9') < 0)
        {
            int col = 0;
            for (int i = 0; i < letters; i++) col = col * 26 + (char.ToUpperInvariant(s[i]) - 'A' + 1);
            if (!double.TryParse(s.AsSpan(letters), NumberStyles.None, CultureInfo.InvariantCulture, out double row)) return false;
            return col <= MostCols && row >= 1 && row <= MostRows;
        }
        if (s.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || s.Equals("FALSE", StringComparison.OrdinalIgnoreCase)) return true;
        // R, C or RC alone, or followed by a digit.
        string upper = s.ToUpperInvariant();
        int at = upper.StartsWith("RC", StringComparison.Ordinal) ? 2 : upper.StartsWith('R') || upper.StartsWith('C') ? 1 : 0;
        if (at == 0) return false;
        return at == upper.Length || char.IsAsciiDigit(upper[at]);
    }

    static bool PlainSheetName(string s)
    {
        if (s.Length == 0 || !(char.IsLetter(s[0]) || s[0] == '_')) return false;
        foreach (char c in s)
            if (!(char.IsLetter(c) || char.IsNumber(c) || c == '_' || c == '.')) return false;
        return true;
    }

    /// <summary>
    /// A sheet's name before the exclamation mark as ADDRESS writes it: in quotation marks unless it is empty, or plain
    /// and not to be read as a reference. Null for a workbook's plain name in square brackets before a plain sheet
    /// name: the example in Excel's documentation ('[Book1]Sheet1'!R2C3) has quotation marks that the rule would not
    /// give, so it is not calculated here until Excel has been asked.
    /// </summary>
    static string? SheetPrefix(string s)
    {
        if (s.Length == 0 || (PlainSheetName(s) && !ReadsAsReference(s))) return s;
        if (s.Length > 2 && s[0] == '[')
        {
            int close = s.IndexOf(']');
            if (close > 1 && close < s.Length - 1)
            {
                bool simple = true;
                for (int i = 1; i < close; i++)
                    if (!(char.IsLetter(s[i]) || char.IsNumber(s[i]) || s[i] == '_' || s[i] == '.')) simple = false;
                string sheet = s[(close + 1)..];
                if (simple && PlainSheetName(sheet) && !ReadsAsReference(sheet)) return null;
            }
        }
        return StructureText.Quoted(s);
    }

    static void RegisterShaping()
    {
        Reg("CHOOSECOLS", 2, Any, Chosen(columns: true));
        Reg("CHOOSEROWS", 2, Any, Chosen(columns: false));
        Reg("TAKE", 2, 3, TakeDrop(take: true));
        Reg("DROP", 2, 3, TakeDrop(take: false));
        Reg("HSTACK", 1, Any, Stack(across: true));
        Reg("VSTACK", 1, Any, Stack(across: false));
        Reg("TOCOL", 1, 3, Flatten(column: true));
        Reg("TOROW", 1, 3, Flatten(column: false));
        Reg("WRAPROWS", 2, 3, Wrap(rows: true));
        Reg("WRAPCOLS", 2, 3, Wrap(rows: false));
        // The rows or the columns left out stay as they are; what fills the new cells is #N/A unless told otherwise.
        Reg("EXPAND", 2, 4, (ctx, call) =>
        {
            var args = call.Args;
            var grid = Grid(ctx, args[0], out var e);
            if (grid == null) return e;
            double rows = grid.Rows, cols = grid.Cols;
            if (Has(call, 1))
            {
                if (!Num(ctx, args[1], out rows, out e)) return e;
                rows = Math.Truncate(rows);
            }
            if (Has(call, 2))
            {
                if (!Num(ctx, args[2], out cols, out e)) return e;
                cols = Math.Truncate(cols);
            }
            Value pad = args.Length > 3 ? (args[3] is MissingNode ? Value.Empty : ListedInside(ctx, args[3])) : NA;
            if (ctx.Blocked) return Value.Empty;
            if (pad.Kind >= ValueKind.Range) return VALUE;
            if (rows < grid.Rows || cols < grid.Cols) return VALUE;
            if (rows * cols > RangeArea.MostAsArray) return ctx.Decline(TooLarge);
            var result = new ArrayValue((int)rows, (int)cols);
            for (int i = 0, k = 0; i < result.Rows; i++)
                for (int j = 0; j < result.Cols; j++, k++)
                    result.Set(k, i < grid.Rows && j < grid.Cols ? grid[i, j] : pad);
            result.DetectNumbers();
            return Value.Arr(result);
        });

        // A reference without its empty rows and columns at the start (1), at the end (2) or both (3, the default) of
        // each way; an array is as it is, and one value an array of one. An empty cell holds nothing: a formula's empty
        // text is not empty.
        Reg("TRIMRANGE", 1, 3, (ctx, call) =>
        {
            var args = call.Args;
            Use use = ctx.Use;
            double rows, cols;
            Value e;
            if (TrimsInstead(ctx, call)) return Value.Empty;
            // Left out between commas a way keeps its default, both ends, as in Excel: COLUMNS(TRIMRANGE(A1:P5,,))
            // is without an empty column P, and ROWS(TRIMRANGE(D1:D10,,2)) without the empty rows.
            if (!NumberItself(ctx, call, 1, 3, out rows, out e) || !NumberItself(ctx, call, 2, 3, out cols, out e)) return e;
            if (ctx.Blocked) return Value.Empty;
            bool reference = ctx.AreaOf(args[0], out var area, out Value x);
            if (ctx.Blocked) return Value.Empty;
            if (!reference && x.IsError) return x;
            if (!(rows is 0 or 1 or 2 or 3) || !(cols is 0 or 1 or 2 or 3)) return VALUE;
            if (!reference) return Value.Arr(ctx.ToArray(x));
            var used = area;
            if (!ctx.Enter(ref used)) return Value.Empty;
            if (used.TooLargeForArray) return ctx.Decline(TooLarge);
            var cells = ctx.RangeToArray(used);
            int r1 = int.MaxValue, r2 = -1, c1 = int.MaxValue, c2 = -1;
            for (int r = 0; r < cells.Rows; r++)
                for (int c = 0; c < cells.Cols; c++)
                {
                    if (cells[r, c].IsEmpty) continue;
                    r1 = Math.Min(r1, r); r2 = Math.Max(r2, r);
                    c1 = Math.Min(c1, c); c2 = Math.Max(c2, c);
                }
            if (r2 < 0) return REF;
            int byRows = (int)rows, byCols = (int)cols;
            return Reference(ctx, call, new RangeArea(area.Sheet,
                (byRows & 1) != 0 ? area.Row0 + r1 : area.Row0, (byCols & 1) != 0 ? area.Col0 + c1 : area.Col0,
                (byRows & 2) != 0 ? area.Row0 + r2 : area.Row1, (byCols & 2) != 0 ? area.Col0 + c2 : area.Col1), use);
        });

        // Rows, columns, the least and the most (0 and 1 unless told otherwise), and whether whole numbers are wanted.
        Reg("RANDARRAY", 0, 5, (ctx, call) =>
        {
            if (!Num(ctx, call, 0, 1, out double r, out var e) || !Num(ctx, call, 1, 1, out double c, out e) || !Num(ctx, call, 2, 0, out double least, out e) || !Num(ctx, call, 3, 1, out double most, out e)) return e;
            bool whole = false;
            if (Has(call, 4))
            {
                Value w = One(ctx, call.Args[4]);
                if (w.IsError) return w;
                if (!Truth(w, out whole)) return VALUE;
            }
            if (ctx.Blocked) return Value.Empty;
            if (least > most || (whole && (least != Math.Floor(least) || most != Math.Floor(most)))) return VALUE;
            double rows = Value.Down(r), cols = Value.Down(c);
            if (rows < 0 || cols < 0 || rows > MostRows || cols > MostRows) return VALUE;
            if (rows == 0 || cols == 0) return NoArray;
            if (rows * cols > RangeArea.MostAsArray) return ctx.Decline(TooLarge);
            var result = new ArrayValue((int)rows, (int)cols, allNumbers: true);
            var numbers = result.Numbers;
            for (int i = 0; i < numbers.Length; i++)
                numbers[i] = whole ? least + Math.Floor(ctx.Draw() * (most - least + 1)) : least + ctx.Draw() * (most - least);
            return Value.Arr(result);
        });
        Volatile("RANDARRAY");

        // The array, then arrays to sort by, each with its order (1 upwards, -1 downwards). Each of those is one
        // column as long as the array's rows, or one row as long as its columns: the first decides which.
        Reg("SORTBY", 2, Any, (ctx, call) =>
        {
            var args = call.Args;
            var grids = new List<ArrayValue>();
            var orders = new List<Value>();
            Value failure = default;
            bool failed = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (i >= 2 && i % 2 == 0)
                {
                    // An order left out is upwards.
                    Value order = args[i] is MissingNode ? Value.Num(1) : FirstWhereAlone(ctx, args[i]);
                    if (ctx.Blocked) return Value.Empty;
                    if (order.IsError && !failed) { failed = true; failure = order; }
                    orders.Add(order);
                    continue;
                }
                Value one = Value.Empty;
                var cells = args[i] is MissingNode ? null : GridOf(ctx, args[i], out one);
                if (ctx.Blocked) return Value.Empty;
                if (cells == null)
                {
                    if (one.IsError && !failed) { failed = true; failure = one; }
                    cells = ArrayValue.Single(one);
                }
                // One value to sort by that is an error is the answer, in a cell too.
                if (i > 0 && !failed && cells.Count == 1 && cells.Get(0).IsError) { failed = true; failure = cells.Get(0); }
                grids.Add(cells);
            }
            if (failed) return failure;
            var source = grids[0];
            int keys = grids.Count - 1;
            var descending = new bool[keys];
            for (int k = 0; k < keys; k++)
            {
                if (k >= orders.Count) continue;
                if (!ToNum(orders[k], out double order, out var e)) return e;
                order = Value.Down(order);
                if (order != 1 && order != -1) return VALUE;
                descending[k] = order == -1;
            }
            bool Fits(ArrayValue by, bool across) => across ? by.Rows == 1 && by.Cols == source.Cols : by.Cols == 1 && by.Rows == source.Rows;
            bool byCol = !Fits(grids[1], false);
            for (int k = 1; k <= keys; k++)
                if (!Fits(grids[k], byCol)) return VALUE;
            var work = byCol ? Transposed(source) : source;
            var lines = Ints(0, work.Rows);
            for (int k = 1; k <= keys; k++) grids[k] = ctx.Merged(grids[k]);
            // Equal lines keep their first order; an empty value comes last whichever way the order runs.
            EvalContext.Sort(lines, (a, b) =>
            {
                for (int k = 0; k < keys; k++)
                {
                    Value x = grids[k + 1].Get(a), y = grids[k + 1].Get(b);
                    int c = x.IsEmpty || y.IsEmpty || !descending[k] ? CompareForSort(x, y) : CompareForSort(y, x);
                    if (c != 0) return c;
                }
                return 0;
            });
            ctx.Selected(lines, byCol);
            var sorted = Rows(work, lines);
            return Value.Arr(byCol ? Transposed(sorted) : sorted);
        });

        // Match modes 0 exact, -1 or the next smaller, 1 or the next larger, 2 with wildcards; search modes 1 from the
        // start, -1 from the end, 2 and -2 by halving. A regular expression (match mode 3) is not calculated here.
        Reg("XMATCH", 2, 4, (ctx, call) =>
        {
            var args = call.Args;
            Value keys = Listed(ctx, args[0]);
            if (ctx.Blocked) return Value.Empty;
            if (args[1] is MissingNode) return VALUE;
            bool table = args[1].TryArea(ctx, out var whole) && whole.Rows > 1 && whole.Cols > 1;
            if (ctx.Blocked) return Value.Empty;
            Vector vector = default;
            RangeArea full = default;
            if (!table && !SearchIn(ctx, args[1], out vector, out var early, out full))
            {
                if (ctx.Blocked) return Value.Empty;
                if (early.IsError) return early;
                table = true;
            }
            if (!Num(ctx, call, 2, 0, out double matchMode, out var error) || !Num(ctx, call, 3, 1, out double searchMode, out error)) return error;
            if (ctx.Blocked) return Value.Empty;
            matchMode = Value.Down(matchMode);
            searchMode = Value.Down(searchMode);
            int size = table ? 0 : !vector.IsSheet ? vector.Length : full.Col0 == full.Col1 ? full.Rows : full.Cols;

            Value For(Value key)
            {
                if (key.IsError) return key;
                if (table || !(matchMode is 0 or -1 or 1 or 2 or 3) || !(searchMode is 1 or -1 or 2 or -2)) return VALUE;
                int place = XFind(ctx, call, vector, size, key, matchMode, searchMode, out var failure);
                return failure.IsError ? failure : place < 0 ? NA : Value.Num(place + 1);
            }

            return keys.Kind >= ValueKind.Range ? ctx.Map(keys, For) : For(keys);
        });

        // Row and column numbers; 1 both fixed (the default), 2 the row, 3 the column, 4 neither; in the A1 style
        // unless told otherwise; with a sheet's name before it when one is given.
        Reg("ADDRESS", 2, 5, EachOf((v, call) =>
        {
            if (!ToNum(v[0], out double r, out var e) || !ToNum(v[1], out double c, out e)) return e;
            // The row may be left empty between commas (0), the column may not.
            if (Omitted(v, call, 1)) return VALUE;
            double abs = 1;
            bool a1 = true;
            string? sheet = null;
            if (!Omitted(v, call, 2))
            {
                if (!ToNum(v[2], out abs, out e)) return e;
                abs = Value.Whole(abs);
            }
            if (!Omitted(v, call, 3))
            {
                if (v[3].IsError) return v[3];
                if (!Truth(v[3], out a1)) return VALUE;
            }
            if (!Omitted(v, call, 4))
            {
                if (!ToText(v[4], out string name, out e)) return e;
                sheet = name;
            }
            r = Value.Whole(r);
            c = Value.Whole(c);
            bool absRow = abs <= 2, absCol = abs % 2 == 1;
            // A fixed row or column is counted from 1; one that is not, in the R1C1 style, is a step from the formula's cell.
            if (abs < 1 || abs > 4 || r < (a1 || absRow ? 1 : 1 - MostRows) || r > MostRows || c < (a1 || absCol ? 1 : 1 - MostCols) || c > MostCols) return VALUE;
            string Step(double n) => n == 0 ? "" : "[" + n.ToString(CultureInfo.InvariantCulture) + "]";
            string text = a1
                ? (absCol ? "$" : "") + ColumnLetters((int)c - 1) + (absRow ? "$" : "") + r.ToString(CultureInfo.InvariantCulture)
                : "R" + (absRow ? r.ToString(CultureInfo.InvariantCulture) : Step(r)) + "C" + (absCol ? c.ToString(CultureInfo.InvariantCulture) : Step(c));
            if (sheet == null) return Value.Str(text);
            string? prefix = SheetPrefix(sheet);
            return prefix == null ? NotCalculatedHere : Value.Str(prefix + "!" + text);
        }));
        // This engine has no reference of several areas: a reference is one area, anything else #VALUE!.
        Reg("AREAS", 1, 1, (ctx, call) =>
        {
            bool reference = ctx.AreaOf(call.Args[0], out _, out Value v);
            return ctx.Blocked ? Value.Empty : reference ? Value.Num(1) : v.IsError ? v : VALUE;
        });
        Reg("ISREF", 1, 1, (ctx, call) =>
        {
            bool reference = ctx.AreaOf(call.Args[0], out _, out _);
            return ctx.Blocked ? Value.Empty : Value.Bool(reference);
        });
        // The number of a reference's sheet, of a sheet by its name, or of the formula's own.
        Reg("SHEET", 0, 1, (ctx, call) =>
        {
            if (call.Args.Length == 0) return Value.Num(ctx.Sheet.Index + 1);
            bool reference = ctx.AreaOf(call.Args[0], out var area, out Value v);
            if (ctx.Blocked) return Value.Empty;
            if (reference) return Value.Num(area.Sheet.Index + 1);
            if (v.IsError) return v;
            if (v.Kind != ValueKind.Text) return NA;
            var sheet = ctx.Book.FindSheet(v.Text);
            return sheet == null ? NA : Value.Num(sheet.Index + 1);
        });
        // The sheets a reference covers (one: this engine has no reference across sheets), or the workbook's.
        Reg("SHEETS", 0, 1, (ctx, call) =>
        {
            if (!Has(call, 0)) return Value.Num(ctx.Book.Sheets.Count);
            bool reference = ctx.AreaOf(call.Args[0], out _, out Value v);
            return ctx.Blocked ? Value.Empty : reference ? Value.Num(1) : v.IsError ? v : NA;
        });
        // A sheet put in, taken out or moved changes these without any cell changing.
        Volatile("SHEET SHEETS");
    }
}
