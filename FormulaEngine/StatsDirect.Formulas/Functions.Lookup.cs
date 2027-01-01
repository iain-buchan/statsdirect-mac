#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StatsDirect.Formulas;

internal static partial class FunctionTable
{
    /// <summary>A single row or column to search: cells on a sheet, or values of an array the formula worked out.</summary>
    readonly struct Vector
    {
        public readonly RangeArea Area;
        public readonly ArrayValue? Array;
        public readonly bool Down;
        public readonly int Length;
        readonly int step;

        public Vector(in RangeArea area)
        {
            Area = area; Array = null; Down = area.Col0 == area.Col1; Length = Down ? area.Rows : area.Cols; step = 1;
        }

        /// <summary>The first column of a range, or its first row.</summary>
        public Vector(in RangeArea area, bool down)
        {
            Area = down ? new RangeArea(area.Sheet, area.Row0, area.Col0, area.Row1, area.Col0) : new RangeArea(area.Sheet, area.Row0, area.Col0, area.Row0, area.Col1);
            Array = null; Down = down; Length = down ? area.Rows : area.Cols; step = 1;
        }

        public Vector(ArrayValue array)
        {
            Area = default; Array = array; Down = array.Cols == 1; Length = array.Count; step = 1;
        }

        /// <summary>The first column of a block of values, or its first row.</summary>
        public Vector(ArrayValue array, bool down)
        {
            Area = default; Array = array; Down = down; Length = down ? array.Rows : array.Cols; step = down ? array.Cols : 1;
        }

        public bool IsSheet => Array == null;

        public Value this[int i] => Array != null ? Array.Get(i * step) : Down ? Area.Sheet.GetValue(Area.Row0 + i, Area.Col0) : Area.Sheet.GetValue(Area.Row0, Area.Col0 + i);
    }

    /// <summary>
    /// What a search looks through, read once: a reference as it was written (<paramref name="full"/>) with its part
    /// in use made ready (<paramref name="ready"/>), or the values of an array; anything else, an error too, is in
    /// <paramref name="value"/>. False when cells wait for calculation.
    /// </summary>
    static bool Searched(EvalContext ctx, Node arg, out RangeArea full, out RangeArea ready, out ArrayValue? array, out Value value)
    {
        ready = default; array = null;
        if (!ctx.AreaOf(arg, out full, out value))
        {
            full = default;
            if (ctx.Blocked) return false;
            if (value.Kind == ValueKind.Array) { array = value.AsArray; value = default; }
            return true;
        }
        value = default;
        ready = full;
        return !ctx.Blocked && ctx.Enter(ref ready);
    }

    /// <summary>Notes that a cell among those searched is for viewing only.</summary>
    static void NoteTaint(EvalContext ctx, in RangeArea area)
    {
        for (int c = area.Col0; c <= area.Col1; c++)
        {
            var column = area.Sheet.ColOrNull(c);
            if (column != null && EvalContext.AnyTaint(column, area.Row0, area.Row1)) { ctx.TaintedByInput = true; return; }
        }
    }

    const string NoReference = "INDIRECT with a text that is not read here as a reference";

    /// <summary>
    /// A table given as one value, not as a reference or an array: Excel reads it as a number and finds nothing in it.
    /// MATCH(5,5,0) is #N/A, MATCH(5,"x",0) #VALUE!.
    /// </summary>
    static Value OneValue(in Value given) => given.TryNumber(out _) ? NA : Value.NotANumber(given);

    /// <summary>
    /// A column index or a match type. Written as a value it is that number, or the value's own
    /// error; a reference to a cell that holds no number is #REF!, as in Excel 365. A type left empty between commas
    /// is 0; of a range of several cells a type is its first cell, and in an ordinary formula the cell in the formula's
    /// own row or column, #REF! where there is none. False with what to give back.
    /// </summary>
    static bool IndexArg(EvalContext ctx, Node arg, bool forType, out double n, out Value error)
    {
        n = 0; error = default;
        if (arg is MissingNode)
        {
            if (forType) return true;
            error = VALUE;
            return false;
        }
        if (arg.TryArea(ctx, out var area) && (area.IsSingleCell || forType))
        {
            if (ctx.Blocked) { error = Value.Empty; return false; }
            if (ctx.Ordinary)
            {
                if (!ctx.Crossing(area, out var crossing)) { error = REF; return false; }
                area = crossing;
            }
            Value cell = ctx.ReadCell(area.Sheet, area.Row0, area.Col0);
            if (ctx.Blocked) { error = Value.Empty; return false; }
            if (!cell.IsError && cell.TryNumber(out n)) return true;
            // Text that some region reads as a number is not guessed at: not calculated.
            Value doubt = cell.IsError ? REF : Value.NotANumber(cell);
            error = doubt.Error == ErrorCode.Unsupported ? doubt : REF;
            return false;
        }
        Value v = One(ctx, arg);
        if (ctx.Blocked) { error = Value.Empty; return false; }
        if (v.IsError) { error = v; return false; }
        if (v.TryNumber(out n)) return true;
        error = Value.NotANumber(v);
        return false;
    }

    /// <summary>
    /// The argument as a row or column to search. False, with the error in <paramref name="early"/>, where an error stands
    /// for the whole of it, and with nothing there where it has several rows and columns (or cells wait).
    /// </summary>
    static bool SearchIn(EvalContext ctx, Node arg, out Vector vector, out Value early, out RangeArea full)
    {
        vector = default; early = Value.Empty; full = default;
        if (ctx.AreaOf(arg, out var area, out Value v))
        {
            full = area;
            if (ctx.Blocked || !ctx.Enter(ref area)) return false;
            if (full.Rows > 1 && full.Cols > 1) return false;
            // Cut to the used part only along its length; a search never needs the empty cells beyond.
            vector = new Vector(area);
            for (int c = area.Col0; c <= area.Col1; c++)
            {
                var column = area.Sheet.ColOrNull(c);
                if (column != null && EvalContext.AnyTaint(column, area.Row0, area.Row1)) { ctx.TaintedByInput = true; break; }
            }
            return true;
        }
        if (ctx.Blocked) return false;
        if (v.IsError) { early = v; return false; }
        var array = ctx.ToArray(v);
        if (array.Rows > 1 && array.Cols > 1) return false;
        vector = new Vector(array);
        return true;
    }

    /// <summary>
    /// The place of a key on a line: the first exact match, in which * ? and ~ count as wildcards;
    /// by halving, on data sorted upwards (a mode above 0); or along data sorted downwards (below 0). An empty key is
    /// looked for as 0. -1 when it is not found.
    /// </summary>
    static int Find(EvalContext ctx, FuncNode call, in Vector vector, int size, in Value key, int mode)
    {
        Value k = key.IsEmpty ? Value.Num(0) : key;
        return mode > 0 ? HalvingPlace(vector, size, k) : mode < 0 ? DownwardPlace(vector, k) : ExactPlace(ctx, call, 1, vector, k, passLong: true);
    }
    /// <summary>
    /// Whether MATCH, VLOOKUP, HLOOKUP and LOOKUP pass a value over: it is of another kind than the key, or a text of more
    /// than 255 characters, which they do not see (Value.MostRead).
    /// </summary>
    static bool PassedOver(in Value v, in Value key) => v.Kind != key.Kind || v.IsLong;

    /// <summary>
    /// Whether an exact lookup takes a value of the data for the value looked for: of its kind, and the same. For
    /// text that is TextOrder.SameForLookup, which is not quite what = takes as the same.
    /// </summary>
    static bool Matches(in Value v, in Value lookup, bool wildcards) =>
        v.Kind == lookup.Kind && (v.IsText ? TextOrder.SameForLookup(v.Text, lookup.Text, wildcards) : Value.Compare(v, lookup) == 0);

    /// <summary>The first place that holds exactly the value looked for; -1 when there is none. A large column on a sheet is searched through its kept index.</summary>
    static int ExactPlace(EvalContext ctx, FuncNode call, int slot, in Vector vector, in Value lookup, bool wildcards = true, bool fromEnd = false, bool passLong = false)
    {
        if (lookup.IsText && wildcards && lookup.Text.AsSpan().IndexOfAny('*', '?', '~') >= 0)
        {
            // A ~ at the end, which stands before nothing, is dropped; "~" alone finds nothing.
            string pattern = Criterion.EndsInMark(lookup.Text) ? lookup.Text[..^1] : lookup.Text;
            if (pattern.Length == 0) return -1;
            for (int k = 0; k < vector.Length; k++)
            {
                int i = fromEnd ? vector.Length - 1 - k : k;
                Value v = vector[i];
                if (v.IsText && !(passLong && v.IsLong) && Criterion.Like(pattern, v.Text)) return i;
            }
            return -1;
        }
        // In the look in which numbers that lie side by side are one (Weighing.cs), the first that may be the one looked for.
        double near = lookup.Kind == ValueKind.Number ? ctx.Nearby(lookup.Number) : 0;
        if (vector.IsSheet && !fromEnd && vector.Length >= RangeCache.KeepFrom && ctx.Known(call, slot, vector.Area) is var known && !known.GoThrough)
        {
            var index = RangeCache.IndexOf(known);
            switch (lookup.Kind)
            {
                case ValueKind.Number: return near > 0 ? index.PlaceNear(lookup.Number, near) : index.Numbers.TryGetValue(lookup.Number, out int n) ? n : -1;
                case ValueKind.Text:
                    // A possible earlier Windows match outside the local bucket
                    // must be considered in row order, up to the first local hit.
                    if (TextOrder.CheckOtherRows(lookup.Text, index.MayJoin)) break;
                    return index.PlaceOf(lookup.Text, wildcards);
                case ValueKind.Boolean: return lookup.Boolean ? index.True : index.False;
                default: return -1;
            }
        }
        for (int k = 0; k < vector.Length; k++)
        {
            int i = fromEnd ? vector.Length - 1 - k : k;
            Value v = vector[i];
            if (near > 0 ? v.Kind == ValueKind.Number && Math.Abs(v.Number - lookup.Number) <= near : Matches(v, lookup, wildcards)) return i;
        }
        return -1;
    }

    /// <summary>
    /// The place of a value in a row or column as Excel's search by halving finds it, which is the search it makes
    /// when no exact match is asked for. It runs over the places as they were written, <paramref name="size"/> of
    /// them. At the middle of the part still open, an empty cell, an error or a value of another kind than the key's
    /// (or a long text: PassedOver) is passed over towards the end of that part, and the next value of the key's kind is the one compared; with
    /// none there, the search goes on before the middle. An equal value ends the search at the last of its run. The
    /// answer is the last place whose value was found not above the key, or -1.
    ///
    /// The rule is Excel's own, made out from its answers (Excel for Mac, 28 December 2026): of 10,349 made-up
    /// searches with MATCH on sorted, shuffled and mixed data, with empty cells and errors, in ranges, whole columns
    /// and arrays, it gives Excel's answer in every one whose order of text is not in doubt. On
    /// data that is not sorted the answer means as little as Excel's, and is the same.
    /// </summary>
    static int HalvingPlace(in Vector vector, int size, in Value key)
    {
        int last = vector.Length - 1;
        while (last >= 0 && vector[last].IsEmpty) last--;
        int lo = 0, hi = size - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            int m = mid, to = Math.Min(hi, last);
            while (m <= to && PassedOver(vector[m], key)) m++;
            if (m > to) { hi = mid - 1; continue; }
            int c = Value.Compare(vector[m], key);
            if (c == 0)
            {
                while (m + 1 <= last && vector[m + 1].Kind == key.Kind && Value.Compare(vector[m + 1], key) == 0) m++;
                return m;
            }
            if (c < 0) { found = m; lo = m + 1; }
            else hi = m - 1;
        }
        return found;
    }
    /// <summary>
    /// A match on data sorted downwards (MATCH's type -1), which Excel makes by going along the
    /// line: the first value equal to the key, else the last value before one that is smaller. Empty cells, errors and
    /// values of another kind than the key's are passed over.
    /// </summary>
    static int DownwardPlace(in Vector vector, in Value key)
    {
        int found = -1;
        for (int i = 0; i < vector.Length; i++)
        {
            Value v = vector[i];
            if (PassedOver(v, key)) continue;
            int c = Value.Compare(v, key);
            if (c == 0) return i;
            if (c < 0) break;
            found = i;
        }
        return found;
    }

    /// <summary>
    /// VLOOKUP and HLOOKUP. A list of columns gives a value for each, in the list's own shape. Of the list only the first
    /// column counts for one of several values looked for, and wherever an ordinary formula wants one value: beside an
    /// operator, in a function of single values, and in SUM and its kin too.
    /// </summary>
    static Value Lookup2D(EvalContext ctx, FuncNode call, bool vertical)
    {
        // In Excel's order: the table if it is itself an error, the key, an index written into the call, the way of
        // searching, the search, and only then an index in a cell or left empty, and whether the table has the column
        // asked for. =VLOOKUP(9,A1:B5,7) is #N/A when 9 is not found.
        var args = call.Args;
        bool firstAlone = ctx.Use == Use.One || ctx.Among || (ctx.Ordinary && ctx.OneWanted);
        if (!Searched(ctx, args[1], out var full, out var ready, out var array, out var given)) return Value.Empty;
        if (given.IsError) return given;
        Value key = One(ctx, args[0]);
        if (ctx.Blocked) return Value.Empty;
        if (key.IsError) return key;
        if (key.IsLong) return VALUE;
        // No fourth argument is TRUE; one left empty between commas is FALSE, an exact match, as in Excel.
        Value way = args.Length > 3 ? One(ctx, args[3]) : Value.Bool(true);
        if (ctx.Blocked) return Value.Empty;
        ArrayValue? columns = null;
        bool refused = false;
        var indexArg = args[2];
        bool inCell = indexArg is MissingNode || (indexArg.TryArea(ctx, out var indexAt) && indexAt.IsSingleCell);
        if (!inCell && !ctx.Blocked)
        {
            // As the table: where the function does not stand for one value, a range, or a name, that stands there alone
            // is used whole, and what is worked out there is read at the formula's own row.
            bool atRow = ctx.Ordinary && ctx.OuterZone is not (Zone.Arrays or Zone.Shallow);
            Value list = atRow ? ctx.OneOf(indexArg) : indexArg.Eval(ctx);
            if (atRow && list.Kind == ValueKind.Range) list = ctx.FirstOf(list);
            if (list.Kind >= ValueKind.Range && !ctx.Blocked)
            {
                columns = ctx.ToArray(list);
                // Excel for Mac can take just the first row or column index inside
                // a LAMBDA where Excel for Windows returns the whole list. A saved
                // match cannot establish the shape, even for a scalar consumer.
                if (ctx.CallDepth > 0 && columns.Count > 1 && ctx.UnderAt != call)
                {
                    ctx.TaintedByInput = true;
                    Value.Unsure++;
                }
                if (firstAlone)
                {
                    list = columns.Get(0);
                    // A text that names no column: #VALUE! in an ordinary formula, #REF! in the others, as in a list used whole.
                    refused = !ctx.Ordinary && columns.Count > 1;
                    columns = null;
                }
            }
            indexArg = new ElementNode(list);
        }
        if (ctx.Blocked) return Value.Empty;
        double wanted = 0;
        Value error = default;
        bool indexed = columns != null || IndexArg(ctx, indexArg, forType: false, out wanted, out error);
        if (ctx.Blocked) return Value.Empty;
        if (!indexed && refused && error.Error != ErrorCode.Unsupported) { error = REF; inCell = true; }
        if (!indexed && (error.Error == ErrorCode.Unsupported || !inCell)) return error;
        if (way.IsError) return way;
        if (!Truth(way, out bool sorted)) return VALUE;
        if (array == null && full.Sheet == null) return OneValue(given);
        int place, count;
        if (array != null)
        {
            var vector = new Vector(array, down: vertical);
            place = Find(ctx, call, vector, vector.Length, key, sorted ? 1 : 0);
            count = vertical ? array.Cols : array.Rows;
        }
        else
        {
            var vector = new Vector(ready, down: vertical);
            NoteTaint(ctx, vector.Area);
            place = Find(ctx, call, vector, vertical ? full.Rows : full.Cols, key, sorted ? 1 : 0);
            count = vertical ? full.Cols : full.Rows;
        }
        ctx.Selected(place);
        if (place < 0) return NA;
        if (!indexed) return error;

        // Keep one list of selected positions, not a separate decision per result.
        int[]? picked = columns == null ? null : new int[columns.Count];
        // False with the error of an index that names no column.
        bool Answer(double index, int k, out Value answer)
        {
            index = Value.Whole(index);
            if (!(index >= 1 && index <= count))
            {
                answer = index < 1 && index >= int.MinValue ? VALUE : REF;
                return false;
            }
            int offset = (int)index - 1;
            if (picked == null) ctx.Selected(offset);
            else picked[k] = offset;
            answer = array != null ? vertical ? array[place, offset] : array[offset, place]
                : vertical ? ctx.ReadCell(full.Sheet!, full.Row0 + place, full.Col0 + offset) : ctx.ReadCell(full.Sheet!, full.Row0 + offset, full.Col0 + place);
            return true;
        }

        if (columns == null) { Answer(wanted, 0, out Value one); return one; }
        var answers = new ArrayValue(columns.Rows, columns.Cols);
        for (int k = 0; k < columns.Count; k++)
        {
            ctx.Tick();
            Value column = columns.Get(k);
            // The first index in the list that names no column decides for all of them.
            if (column.IsError || !column.TryNumber(out double index))
            {
                Value doubt = column.IsError ? REF : Value.NotANumber(column);
                return doubt.Error == ErrorCode.Unsupported ? doubt : REF;
            }
            if (!Answer(index, k, out Value answer)) return answer;
            answers.Set(k, answer);
        }
        if (ctx.Blocked) return Value.Empty;
        ctx.Selected(picked!, vertical);
        answers.DetectNumbers();
        return Value.Arr(answers);
    }

    static Value Match(EvalContext ctx, FuncNode call)
    {
        // In this order: what is searched if it is itself an error, the key,
        // the type, the search. No type is 1; one left empty between commas is 0, an exact match, as in Excel.
        var args = call.Args;
        if (!Searched(ctx, args[1], out var full, out var ready, out var array, out var given)) return Value.Empty;
        if (given.IsError) return given;
        Value key = One(ctx, args[0]);
        if (ctx.Blocked) return Value.Empty;
        if (key.IsError) return key;
        if (key.IsLong) return VALUE;
        double type = 1;
        if (args.Length > 2 && !IndexArg(ctx, args[2], forType: true, out type, out var error)) return error;
        if (array == null && full.Sheet == null) return OneValue(given);
        // The type's sign counts, not its whole part: -0.5 is a match on data sorted downwards.
        int mode = double.IsNaN(type) ? 0 : Math.Sign(type), place;
        if (array != null)
        {
            if (array.Rows != 1 && array.Cols != 1) return NA;
            var vector = new Vector(array);
            place = Find(ctx, call, vector, vector.Length, key, mode);
        }
        else
        {
            if (full.Rows != 1 && full.Cols != 1) return NA;
            // A row is read along its columns; a column, and a single cell, down its rows.
            bool down = full.Cols == 1;
            var vector = new Vector(ready, down);
            NoteTaint(ctx, vector.Area);
            place = Find(ctx, call, vector, down ? full.Rows : full.Cols, key, mode);
        }
        return place < 0 ? NA : Value.Num(place + 1);
    }

    /// <summary>
    /// INDEX. Of a reference it gives a reference: one cell, or a whole row or column where the other index is 0 or left
    /// out between commas. One index counts along a single row or down a single column; into a reference of several rows
    /// and columns one index alone is #REF!, while of an array it takes the whole row. What is taken out of an array is
    /// one value where both its row and its column are named, and otherwise an array, were it of one element.
    /// </summary>
    static Value Index(EvalContext ctx, FuncNode call)
    {
        var args = call.Args;
        if (args[0] is MissingNode) return VALUE;
        Use use = ctx.Use;
        bool slight = ctx.Slight;
        ctx.Slight = false;
        Value place = ctx.Placed(Place(), slight);
        if (ctx.Blocked) return Value.Empty;
        if (place.IsError) return place;
        int r = (int)(place.Number / InRow), c = (int)(place.Number % InRow);
        bool oneIndex = args.Length < 3;
        ulong before = ctx.Hairs;
        if (ctx.AreaOf(args[0], out var area, out Value given))
        {
            if (ctx.Blocked) return Value.Empty;
            if (oneIndex && area.Rows > 1 && area.Cols > 1) return REF;
            if (oneIndex && area.Rows == 1) { c = r; r = 1; }
            if (r > area.Rows || c > area.Cols) return REF;
            return ctx.CellsFor(new RangeArea(area.Sheet, r > 0 ? area.Row0 + r - 1 : area.Row0, c > 0 ? area.Col0 + c - 1 : area.Col0,
                r > 0 ? area.Row0 + r - 1 : area.Row1, c > 0 ? area.Col0 + c - 1 : area.Col1), use);
        }
        if (ctx.Blocked) return Value.Empty;
        // So is what is taken out of a single value that is no cell: =SUM(INDEX("12",0)) is 0, for SUM passes over a text in
        // an array, and =SUM(INDEX("12",1)) is 12. An error stays the one value that it is.
        if (given.IsError) return r > 1 || c > 1 ? REF : given;
        var array = ctx.ToArray(given);
        if (oneIndex && array.Rows == 1) { c = r; r = 1; }
        if (r > array.Rows || c > array.Cols) return REF;
        int rows = r > 0 ? 1 : array.Rows, cols = c > 0 ? 1 : array.Cols;
        ctx.TakeOf(array, before, Math.Max(r - 1, 0), rows, Math.Max(c - 1, 0), cols);
        if (r > 0 && c > 0) return array[r - 1, c - 1];
        var slice = new ArrayValue(rows, cols);
        for (int i = 0; i < rows; i++)
            for (int j = 0; j < cols; j++)
                slice.Set(i * cols + j, array[r > 0 ? r - 1 : i, c > 0 ? c - 1 : j]);
        slice.DetectNumbers();
        return Value.Arr(slice);

        // Row and column as one number. Beyond the largest array both are only too large.
        Value Place()
        {
            if (!Num(ctx, call, 1, 0, out double rowNumber, out var error) || !Num(ctx, call, 2, 0, out double colNumber, out error)) return error;
            // Any number below 0, -0.3 too; 0.9 is 0.
            if (!(rowNumber >= 0 && colNumber >= 0)) return VALUE;
            if (rowNumber >= int.MaxValue || colNumber >= int.MaxValue) return REF;
            // Which of several areas: a reference is always one area here (one of several is not read). Left empty between
            // commas it is 0, and there is no area 0.
            if (args.Length > 3)
            {
                if (!Num(ctx, call, 3, 0, out double areaNumber, out error)) return error;
                areaNumber = Math.Truncate(areaNumber);
                if (areaNumber != 1) return areaNumber < 1 ? VALUE : REF;
            }
            return Value.Num(Math.Min(Value.Whole(rowNumber), InRow - 1) * InRow + Math.Min(Value.Whole(colNumber), InRow - 1));
        }
    }

    /// <summary>More than the values that any array holds: a column of INDEX and a row by it make one number.</summary>
    const double InRow = 1 << 25;

    /// <summary>
    /// XLOOKUP. Whether the results have the size of what is searched is judged before the search. A row or column of
    /// the results is given whole; of a reference to cells it is a reference.
    /// </summary>
    static Value XLookup(EvalContext ctx, FuncNode call)
    {
        var args = call.Args;
        Use use = ctx.Use == Use.Reference ? Use.Reference : Use.Whole;
        bool among = ctx.Among;
        Value lookup = One(ctx, args[0]);
        if (ctx.Blocked) return Value.Empty;
        if (lookup.IsError) return lookup;
        if (args[1] is MissingNode || args[2] is MissingNode) return VALUE;
        if (!Num(ctx, call, 4, 0, out double matchMode, out var error) || !Num(ctx, call, 5, 1, out double searchMode, out error)) return error;
        if (!SearchIn(ctx, args[1], out var vector, out var nowhere, out var fullKeys)) return ctx.Blocked || nowhere.IsError ? nowhere : VALUE;
        // A match mode is rounded down, and a mode there is none of is #VALUE!.
        matchMode = Value.Down(matchMode);
        searchMode = Value.Down(searchMode);
        if (!(matchMode is 0 or -1 or 1 or 2 or 3) || !(searchMode is 1 or -1 or 2 or -2)) return VALUE;
        // The row or column searched counts as it was written: a place found may lie beyond its last cell in use.
        bool down = vector.IsSheet ? fullKeys.Col0 == fullKeys.Col1 : vector.Down;
        int size = !vector.IsSheet ? vector.Length : down ? fullKeys.Rows : fullKeys.Cols;
        bool cells = ctx.AreaOf(args[2], out var results, out Value given);
        if (ctx.Blocked) return Value.Empty;
        ArrayValue? array = null;
        if (!cells)
        {
            // An error given for the results is the answer, found or not.
            if (given.IsError) return given;
            array = ctx.ToArray(given);
            if (array.Count == 1 && array.Get(0).IsError) return array.Get(0);
        }
        // One cell or one value searched, and a single row or column of results: found, all of them are the answer.
        bool all = size == 1 && (array == null ? results.Rows == 1 || results.Cols == 1 : array.Rows == 1 || array.Cols == 1);
        if (!all && (array == null ? down ? results.Rows : results.Cols : down ? array.Rows : array.Cols) != size) return VALUE;
        int place = XFind(ctx, call, vector, size, lookup, matchMode, searchMode, out error);
        if (error.IsError) return error;
        ctx.Selected(place);
        if (place < 0)
        {
            if (args.Length < 4 || args[3] is MissingNode) return NA;
            Zone zone = ctx.Zone;
            if (ctx.Ordinary) ctx.Zone = Zone.Value;
            Value otherwise;
            // For one of several values looked for, the first of what is given for those not found; of a reference Excel
            // makes nothing there.
            if (!among) otherwise = args[3].As(ctx, use);
            else if (ctx.AreaOf(args[3], out _, out otherwise)) otherwise = ctx.Blocked ? Value.Empty : ctx.Decline("XLOOKUP of several values with a reference for those not found");
            else otherwise = ctx.FirstOf(otherwise);
            ctx.Zone = zone;
            // Left empty by the function that stands there, it is not given: =XLOOKUP(9,{1,2},{3,4},IF(TRUE,,5)) is #N/A.
            return otherwise.IsLeftOut ? NA : otherwise;
        }
        if (all) return array == null ? ctx.CellsFor(results, use) : array.Count == 1 ? array.Get(0) : Value.Arr(array);
        if (array == null)
            return ctx.CellsFor(down ? new RangeArea(results.Sheet, results.Row0 + place, results.Col0, results.Row0 + place, results.Col1)
                                     : new RangeArea(results.Sheet, results.Row0, results.Col0 + place, results.Row1, results.Col0 + place), use);
        int count = down ? array.Cols : array.Rows;
        if (count == 1) return down ? array[place, 0] : array[0, place];
        var line = down ? new ArrayValue(1, count) : new ArrayValue(count, 1);
        for (int i = 0; i < count; i++) line.Set(i, down ? array[place, i] : array[i, place]);
        line.DetectNumbers();
        return Value.Arr(line);
    }

    /// <summary>A reference worked out while the formula runs, as OFFSET and INDIRECT give, for the place that takes it.</summary>
    static Value Reference(EvalContext ctx, FuncNode call, RangeArea area, Use use)
    {
        if (area.Row0 < 0 || area.Col0 < 0 || area.Row1 >= Sheet.MaxRows || area.Col1 >= Sheet.MaxColumns || area.Row1 < area.Row0 || area.Col1 < area.Col0) return REF;
        ctx.Selected(call, area, use);
        return ctx.CellsFor(area, use);
    }

    static void RegisterLookup()
    {
        Reg("VLOOKUP", 3, 4, (ctx, call) => Lookup2D(ctx, call, vertical: true));
        Reg("HLOOKUP", 3, 4, (ctx, call) => Lookup2D(ctx, call, vertical: false));
        Reg("MATCH", 2, 3, Match);
        Reg("INDEX", 2, 4, Index);
        Reg("XLOOKUP", 3, 6, XLookup);
        Reg("LOOKUP", 2, 3, (ctx, call) =>
        {
            // The search by halving along the first row of a block that is wider than it is tall,
            // else down its first column. With no third argument the answer is the value at that place in the block's
            // last row or column; with one, the value at the same place of the results.
            var args = call.Args;
            if (args[1] is MissingNode) return VALUE;
            if (!Searched(ctx, args[1], out var full, out var ready, out var array, out var given)) return Value.Empty;
            if (given.IsError) return given;
            Value key = One(ctx, args[0]);
            if (ctx.Blocked) return Value.Empty;
            if (key.IsError) return key;
            if (key.IsLong) return VALUE;
            bool three = args.Length > 2;
            RangeArea resultFull = default;
            ArrayValue? results = null;
            if (three)
            {
                if (args[2] is MissingNode) return VALUE;
                if (!Searched(ctx, args[2], out resultFull, out _, out results, out var result)) return Value.Empty;
                if (result.IsError) return result;
                if (results == null && resultFull.Sheet == null) results = ArrayValue.Single(result);
            }
            // One value where the block goes is a block of one.
            if (array == null && full.Sheet == null) array = ArrayValue.Single(given);
            bool wide;
            int place;
            Value k = key.IsEmpty ? Value.Num(0) : key;
            if (array != null)
            {
                wide = array.Cols > array.Rows;
                var vector = new Vector(array, down: !wide);
                place = HalvingPlace(vector, vector.Length, k);
            }
            else
            {
                wide = full.Cols > full.Rows;
                var vector = new Vector(ready, down: !wide);
                NoteTaint(ctx, vector.Area);
                place = HalvingPlace(vector, wide ? full.Cols : full.Rows, k);
            }
            ctx.Selected(place);
            if (place < 0) return NA;
            if (!three)
            {
                if (array != null) return wide ? array[array.Rows - 1, place] : array[place, array.Cols - 1];
                return wide ? ctx.ReadCell(full.Sheet!, full.Row1, full.Col0 + place) : ctx.ReadCell(full.Sheet!, full.Row0 + place, full.Col1);
            }
            if (results != null)
            {
                if (results.Rows > 1 && results.Cols > 1) return NA;
                return place < results.Count ? results.Get(place) : NA;
            }
            if (resultFull.Rows > 1 && resultFull.Cols > 1) return NA;
            // Excel reads on past the end of a shorter result: a column down, a row or a single cell to the right.
            int r = resultFull.Rows > 1 ? resultFull.Row0 + place : resultFull.Row0, c = resultFull.Rows > 1 ? resultFull.Col0 : resultFull.Col0 + place;
            // A cell that the formula does not name (Codex's review of 19080dc2, finding 16).
            if (r > resultFull.Row1 || c > resultFull.Col1) ctx.ReadBeyond = true;
            return r < Sheet.MaxRows && c < Sheet.MaxColumns ? ctx.ReadCell(resultFull.Sheet!, r, c) : Value.Empty;
        });
        // In an old array formula even one row is a list of one, which SUM reads as a list: {=SUM(ROW(A2)>1)} is 0. So it is in an ordinary
        // formula where a function works through arrays, SUMPRODUCT(ROW()*1); in a dynamic array formula it is one number (excel-row-in-arrays.txt).
        static Value Alone(EvalContext ctx, int number) =>
            ctx.RowsAreLists ? Value.Arr(ArrayValue.Single(Value.Num(number))) : Value.Num(number);
        Reg("ROW", 0, 1, (ctx, call) =>
        {
            if (call.Args.Length == 0) return Alone(ctx, ctx.Row + 1);
            if (!Cells(ctx, call.Args[0], out var area, out var notCells)) return notCells;
            // Where one value is wanted of it (in an ordinary formula, or straight under @), ROW gives the first row:
            // =SUM(ROW(A1:A10)) entered as an ordinary formula is 1, and as an array formula 55.
            if (area.Rows > 1 && UnknownInLambda(ctx)) return ctx.Decline(RangeInLambda);
            if (area.Rows == 1 || ctx.OneWanted) return Alone(ctx, area.Row0 + 1);
            if (ctx.OuterZone == Zone.Unknown) return ctx.Decline("ROW of a range inside a function that takes ranges");
            if (area.Rows > RangeArea.MostAsArray) return Value.Err(ErrorCode.Unsupported);
            var rows = new ArrayValue(area.Rows, 1, allNumbers: true);
            for (int i = 0; i < area.Rows; i++) rows.Numbers[i] = area.Row0 + i + 1;
            return Value.Arr(rows);
        });
        Reg("COLUMN", 0, 1, (ctx, call) =>
        {
            if (call.Args.Length == 0) return Alone(ctx, ctx.Col + 1);
            if (!Cells(ctx, call.Args[0], out var area, out var notCells)) return notCells;
            if (area.Cols > 1 && UnknownInLambda(ctx)) return ctx.Decline(RangeInLambda);
            if (area.Cols == 1 || ctx.OneWanted) return Alone(ctx, area.Col0 + 1);
            if (ctx.OuterZone == Zone.Unknown) return ctx.Decline("COLUMN of a range inside a function that takes ranges");
            var cols = new ArrayValue(1, area.Cols, allNumbers: true);
            for (int j = 0; j < area.Cols; j++) cols.Numbers[j] = area.Col0 + j + 1;
            return Value.Arr(cols);
        });
        // An error that is the whole argument is the answer: =IFERROR(ROWS(FILTER(...)),0) counts no match as 0, not as 1.
        static Value RowsOrColumns(EvalContext ctx, FuncNode call, bool rows)
        {
            if (ctx.AreaOf(call.Args[0], out var area, out Value v)) return Value.Num(rows ? area.Rows : area.Cols);
            if (ctx.Blocked) return Value.Empty;
            if (v.IsError) return v;
            var array = ctx.ToArray(v);
            return Value.Num(rows ? array.Rows : array.Cols);
        }
        Reg("ROWS", 1, 1, (ctx, call) => RowsOrColumns(ctx, call, rows: true));
        Reg("COLUMNS", 1, 1, (ctx, call) => RowsOrColumns(ctx, call, rows: false));
        Reg("OFFSET", 3, 5, (ctx, call) =>
        {
            var args = call.Args;
            Use use = ctx.Use;
            if (!Cells(ctx, args[0], out var start, out var notCells)) return notCells;
            if (!NumberItself(ctx, call, 1, 0, out double rows, out var error) || !NumberItself(ctx, call, 2, 0, out double cols, out error)) return error;
            if (!NumberItself(ctx, call, 3, start.Rows, out double height, out error) || !NumberItself(ctx, call, 4, start.Cols, out double width, out error)) return error;
            if (ctx.Blocked) return Value.Empty;
            if (height == 0 || width == 0) return REF;
            // Half a row is cut off to none, and in Excel a reference of no rows has the last row before the first: it is the
            // two of them. So it is of columns.
            long r0 = start.Row0 + (long)Math.Truncate(rows), c0 = start.Col0 + (long)Math.Truncate(cols);
            long r1 = r0 + (int)height - Math.Sign(height), c1 = c0 + (int)width - Math.Sign(width);
            if (r1 < r0) (r0, r1) = (r1, r0);
            if (c1 < c0) (c0, c1) = (c1, c0);
            if (r0 < 0 || c0 < 0 || r1 >= Sheet.MaxRows || c1 >= Sheet.MaxColumns) return REF;
            return Reference(ctx, call, new RangeArea(start.Sheet, (int)r0, (int)c0, (int)r1, (int)c1), use);
        });
        Reg("INDIRECT", 1, 2, (ctx, call) =>
        {
            Use use = ctx.Use;
            Value text = OneItself(ctx, call.Args[0], refers: true);
            if (text.IsError) return text;
            if (!text.IsText) return REF;
            // Left empty between commas it is FALSE: =INDIRECT("A2",) is #REF!.
            if (call.Args.Length > 1)
            {
                Value a1 = OneItself(ctx, call.Args[1], refers: true);
                if (!Truth(a1, out bool style)) return VALUE;
                if (!style) return ctx.Decline("INDIRECT with a reference in the R1C1 style");
            }
            if (ctx.Blocked) return Value.Empty;
            // Text that begins with = is no reference to Excel.
            if (text.Text.StartsWith('=')) return REF;
            var parser = new Parser(ctx.Book, ctx.Sheet, ctx.Row, ctx.Col);
            var node = parser.ParseFormula(text.Text);
            // Text this engine does not read may well be a reference to Excel where it names a table's column, another
            // workbook or several worksheets: not calculated. #REF! is for what is certainly no reference, because
            // IFERROR makes a usable 0 of it.
            if (parser.Failed) return text.Text.AsSpan().IndexOfAny("[]!") >= 0 ? ctx.Decline(NoReference) : REF;
            if (node is NameNode or SpillRefNode)
            {
                // A name, or the cells an array formula fills ("A1#").
                if (node.TryArea(ctx, out var named)) return Reference(ctx, call, named, use);
                return ctx.Blocked ? Value.Empty : node is SpillRefNode ? REF : ctx.Decline(NoReference);
            }
            if (node is ConstNode or UnaryNode or FuncNode) return REF;
            if (node is not (CellRefNode or AreaRefNode)) return ctx.Decline(NoReference);
            if (!node.TryArea(ctx, out var area)) return REF;
            return Reference(ctx, call, area, use);
        });
        Volatile("OFFSET INDIRECT");
        AtRunTime("OFFSET INDIRECT");
    }

    // ---- arrays that fill the cells below and beside the formula ----

    static int CompareForSort(in Value a, in Value b)
    {
        // Numbers, then text, then logical values, then errors; empty cells last.
        static int Order(in Value v) => v.Kind switch { ValueKind.Number => 0, ValueKind.Text => 1, ValueKind.Boolean => 2, ValueKind.Error => 3, _ => 4 };
        int ka = Order(a), kb = Order(b);
        if (ka != kb) return ka.CompareTo(kb);
        return ka switch
        {
            0 or 2 => a.Number.CompareTo(b.Number),
            1 => TextOrder.Compare(a.Text, b.Text),
            // Errors in the order of ERROR.TYPE's numbers (#DIV/0! before #N/A), as SORT orders them.
            3 => ErrorRank(a.Error).CompareTo(ErrorRank(b.Error)),
            _ => 0,
        };
    }

    /// <summary>An error's number in ERROR.TYPE; 0 for this engine's own two.</summary>
    static int ErrorRank(ErrorCode error) => error switch
    {
        ErrorCode.Spill => 9, ErrorCode.Calc => 14, ErrorCode.Circular or ErrorCode.Unsupported => 0, _ => (int)error,
    };

    /// <summary>
    /// The numbers of an argument that is a list of its own accord (the columns SORT sorts by), 1 where there is none.
    /// False with what to give back.
    /// </summary>
    static bool NumbersOf(EvalContext ctx, FuncNode call, int index, out double[] numbers, out Value error)
    {
        numbers = [1];
        error = default;
        if (!Has(call, index)) return true;
        var list = AllOf(ctx, call.Args[index], out Value one);
        if (ctx.Blocked) return false;
        list ??= ArrayValue.Single(one);
        numbers = new double[list.Count];
        for (int i = 0; i < numbers.Length; i++)
        {
            Value v = list.Get(i);
            if (v.IsError || !v.TryNumber(out numbers[i])) { error = v.IsError ? v : Value.NotANumber(v); return false; }
        }
        return true;
    }

    /// <summary>
    /// A setting of a function that sorts or picks out (SORT's by columns, the order in SORTBY, the ways of UNIQUE). Of a list an ordinary
    /// formula, and an old array formula in one cell, take the first value. What the others make of it has no sense to be
    /// found in Excel's answers: not calculated.
    /// </summary>
    static Value FirstWhereAlone(EvalContext ctx, Node arg)
    {
        Value v = Listed(ctx, arg);
        return ctx.Blocked || v.Kind < ValueKind.Range ? v
            : ctx.Dynamic || ctx.OverCells || HandsOn(arg) != Hands.First ? ctx.Decline("SORT, SORTBY or UNIQUE with a list of settings") : FirstCell(ctx, v);
    }

    // Compare row positions in the same array that the text-key path reads.
    // Its round-trip numbers distinguish both signs of zero. Hash the two
    // halves separately so cancelling bit patterns do not all share a bucket.
    sealed class NumericRows(ArrayValue data) : IEqualityComparer<int>
    {
        long Bits(int index) => BitConverter.DoubleToInt64Bits(data.Numbers[index]);

        public int GetHashCode(int row)
        {
            if (data.Cols == 1)
            {
                long bits = Bits(row);
                return HashCode.Combine((int)bits, (int)(bits >> 32));
            }
            var hash = new HashCode();
            hash.AddBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(
                data.Numbers.AsSpan(row * data.Cols, data.Cols)));
            return hash.ToHashCode();
        }

        public bool Equals(int a, int b)
        {
            int cols = data.Cols;
            for (int j = 0; j < cols; j++)
                if (Bits(a * cols + j) != Bits(b * cols + j)) return false;
            return true;
        }
    }

    static int[] FirstNumericRows(ArrayValue alike, bool once)
    {
        var seen = new HashSet<int>(Math.Min(1024, alike.Rows), new NumericRows(alike));
        var first = new List<int>();
        var repeated = once ? new bool[alike.Rows] : null;
        int taken = 0;
        for (int i = 0; i < alike.Rows; i++)
        {
            EvalContext.Steps(ref taken, alike.Cols);
            if (seen.Add(i)) first.Add(i);
            else if (repeated != null && seen.TryGetValue(i, out int earlier)) repeated[earlier] = true;
        }
        if (repeated != null) first.RemoveAll(i => repeated[i]);
        return [.. first];
    }

    static int[] FirstRows(ArrayValue work, ArrayValue alike, bool once)
    {
        int cols = work.Cols;
        var seen = new Dictionary<string, (int First, int Count)>(StringComparer.Ordinal);
        var keys = new string[work.Rows];
        var key = new System.Text.StringBuilder();
        bool checkWindows = false;
        int taken = 0;
        for (int i = 0; i < work.Rows; i++)
        {
            EvalContext.Steps(ref taken, cols);
            key.Clear();
            for (int j = 0; j < cols; j++)
            {
                Value v = work.Get(i * cols + j);
                if (!checkWindows && v.IsText) checkWindows = TextOrder.MayJoinOnWindows(v.Text);
                key.Append((char)('0' + (int)v.Kind)).Append(v.IsText ? KeyOfText(v.Text) : v.IsEmpty ? "" : Value.RoundTrip(alike.Numbers[i * cols + j])).Append('\u0001');
            }
            string k = keys[i] = key.ToString();
            if (!seen.TryGetValue(k, out var had)) { seen[k] = (i, 1); continue; }
            seen[k] = (had.First, had.Count + 1);
            for (int j = 0; j < cols; j++) SameKeyInDoubt(work.Get(i * cols + j), work.Get(had.First * cols + j));
        }
        // Windows can also join two rows that are distinct here. Include the earlier
        // ordinary spelling and check the entire row before applying exactly_once.
        if (checkWindows && seen.Count > 1)
        {
            var windows = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in seen.Values)
            {
                EvalContext.Steps(ref taken, cols);
                key.Clear();
                for (int j = 0; j < cols; j++)
                {
                    int at = row.First * cols + j;
                    Value v = work.Get(at);
                    string part = v.IsText ? TextOrder.WindowsKey(v.Text) : v.IsEmpty ? "" : Value.RoundTrip(alike.Numbers[at]);
                    // Sort keys can contain separator characters.
                    key.Append((char)('0' + (int)v.Kind)).Append(part.Length).Append(':').Append(part);
                }
                if (!windows.Add(key.ToString())) { Value.Unsure++; break; }
            }
        }
        var keep = new List<int>();
        for (int i = 0; i < work.Rows; i++)
        {
            var (first, count) = seen[keys[i]];
            if (first == i && (!once || count == 1)) keep.Add(i);
        }
        return [.. keep];
    }

    static ArrayValue Rows(ArrayValue source, int[] order)
    {
        int cols = source.Cols;
        var result = new ArrayValue(order.Length, cols);
        if (source.AllNumbers)
        {
            for (int i = 0; i < order.Length; i++) Array.Copy(source.Numbers, order[i] * cols, result.Numbers, i * cols, cols);
            Array.Fill(result.Kinds, (byte)ValueKind.Number);
            result.AllNumbers = true;
            return result;
        }
        for (int i = 0; i < order.Length; i++)
            for (int j = 0; j < cols; j++) result.Set(i * cols + j, source.Get(order[i] * cols + j));
        result.DetectNumbers();
        return result;
    }

    static ArrayValue Transposed(ArrayValue a)
    {
        var result = new ArrayValue(a.Cols, a.Rows);
        for (int i = 0; i < a.Rows; i++)
            for (int j = 0; j < a.Cols; j++) result.Set(j * a.Rows + i, a.Get(i * a.Cols + j));
        result.AllNumbers = a.AllNumbers;
        return result;
    }

    static void RegisterArrays()
    {
        Reg("SEQUENCE", 1, 4, (ctx, call) =>
        {
            if (!Num(ctx, call, 0, 1, out double r, out var error) || !Num(ctx, call, 1, 1, out double c, out error)) return error;
            if (!Num(ctx, call, 2, 1, out double start, out error) || !Num(ctx, call, 3, 1, out double step, out error)) return error;
            long rows = (long)Value.Down(r), cols = (long)Value.Down(c);
            if (rows < 0 || cols < 0) return VALUE;
            if (rows == 0 || cols == 0) return Value.Err(ErrorCode.Calc);
            if (rows > MostRows || cols > MostRows) return VALUE;
            if (rows * cols > RangeArea.MostAsArray) return Value.Err(ErrorCode.Unsupported);
            var result = new ArrayValue((int)rows, (int)cols, allNumbers: true);
            var numbers = result.Numbers;
            for (int i = 0; i < numbers.Length; i++) numbers[i] = start + step * i;
            return Value.Arr(result);
        });
        Reg("FILTER", 2, 3, (ctx, call) =>
        {
            if (call.Args[0] is MissingNode || call.Args[1] is MissingNode) return VALUE;
            var source = ctx.ArrayArg(call.Args[0]);
            var include = ctx.ArrayArg(call.Args[1]);
            if (source == null || include == null) return Value.Empty;
            bool byRow = include.Cols == 1 && include.Rows == source.Rows;
            bool byCol = !byRow && include.Rows == 1 && include.Cols == source.Cols;
            if (!byRow && !byCol) return VALUE;
            var keep = new List<int>(include.Count);
            for (int i = 0; i < include.Count; i++)
            {
                Value v = include.Get(i);
                if (v.IsError) return v;
                if (v.IsText) return VALUE;
                if (v.Number != 0) keep.Add(i);
            }
            int[] selected = [.. keep];
            ctx.Selected(selected, byCol, Way.Holds);
            if (keep.Count == 0)
            {
                // What is given for nothing found: values, and never a range; 0 for one empty cell. An ordinary formula takes the
                // cell of a range in its own row, inside SUMPRODUCT too. Left empty, by another function too, it is not given.
                if (call.Args.Length < 3 || call.Args[2] is MissingNode) return Value.Err(ErrorCode.Calc);
                if (ctx.Ordinary) ctx.Zone = ctx.OuterZone = Zone.Value;
                Value otherwise = call.Args[2].As(ctx, ctx.Ordinary ? Use.One : Use.Whole);
                if (ctx.Blocked) return Value.Empty;
                return otherwise.IsLeftOut ? Value.Err(ErrorCode.Calc) : otherwise.IsEmpty ? Value.Num(0) : otherwise.Kind == ValueKind.Range ? Value.Arr(ctx.ToArray(otherwise)) : otherwise;
            }
            if (byRow) return Value.Arr(Rows(source, selected));
            return Value.Arr(Transposed(Rows(Transposed(source), selected)));
        });
        // The columns to sort by, one or a list of them, each with its order or all with one.
        Reg("SORT", 1, 4, (ctx, call) =>
        {
            var source = ctx.ArrayArg(call.Args[0], out var whole);
            if (source == null) return whole;
            if (!NumbersOf(ctx, call, 1, out double[] indices, out var error) || !NumbersOf(ctx, call, 2, out double[] directions, out error)) return error;
            bool byCol = false;
            if (call.Args.Length > 3 && call.Args[3] is not MissingNode && !Truth(FirstWhereAlone(ctx, call.Args[3]), out byCol)) return VALUE;
            for (int i = 0; i < directions.Length; i++)
                if ((directions[i] = Value.Down(directions[i])) is not (1 or -1)) return VALUE;
            var work = byCol ? Transposed(source) : source;
            var given = work;
            work = ctx.Merged(work);
            if (indices.Length > work.Cols || (directions.Length != 1 && directions.Length != indices.Length)) return VALUE;
            var by = Array.ConvertAll(indices, index => (int)Value.Whole(index) - 1);
            foreach (int column in by)
                if (column < 0 || column >= work.Cols) return VALUE;
            int key = by[0];
            double direction = directions[0];
            var order = new int[work.Rows];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            int cols = work.Cols;
            if (by.Length > 1)
                EvalContext.Sort(order, (a, b) =>
                {
                    for (int k = 0; k < by.Length; k++)
                    {
                        Value x = work.Get(a * cols + by[k]), y = work.Get(b * cols + by[k]);
                        int c = x.IsEmpty || y.IsEmpty || directions[directions.Length > 1 ? k : 0] > 0 ? CompareForSort(x, y) : CompareForSort(y, x);
                        if (c != 0) return c;
                    }
                    return 0;
                });
            else if (work.AllNumbers)
            {
                var keys = new double[order.Length];
                for (int i = 0; i < keys.Length; i++) keys[i] = work.Numbers[i * cols + key];
                // A sort that keeps equal values in their first order, as Excel's does.
                if (direction > 0) EvalContext.Sort(order, (a, b) => keys[a].CompareTo(keys[b]));
                else EvalContext.Sort(order, (a, b) => keys[b].CompareTo(keys[a]));
            }
            else
                EvalContext.Sort(order, (a, b) =>
                {
                    Value x = work.Get(a * cols + key), y = work.Get(b * cols + key);
                    return x.IsEmpty || y.IsEmpty || direction > 0 ? CompareForSort(x, y) : CompareForSort(y, x);
                });
            ctx.Selected(order, byCol);
            var sorted = Rows(given, order);
            return Value.Arr(byCol ? Transposed(sorted) : sorted);
        });
        Reg("UNIQUE", 1, 3, (ctx, call) =>
        {
            var source = ctx.ArrayArg(call.Args[0], out var whole);
            if (source == null) return whole;
            bool byCol = false, once = false;
            if (call.Args.Length > 1 && call.Args[1] is not MissingNode && !Truth(FirstWhereAlone(ctx, call.Args[1]), out byCol)) return VALUE;
            if (call.Args.Length > 2 && call.Args[2] is not MissingNode && !Truth(FirstWhereAlone(ctx, call.Args[2]), out once)) return VALUE;
            var work = byCol ? Transposed(source) : source;
            var alike = ctx.Merged(work);
            int[] selected;
            if (!RangeCache.Nothing && work.Rows >= 64 &&
                !work.Kinds.AsSpan().ContainsAnyExcept((byte)ValueKind.Number) &&
                !Array.Exists(alike.Numbers, static x => !double.IsFinite(x)))
                selected = FirstNumericRows(alike, once);
            else
                selected = FirstRows(work, alike, once);
            if (selected.Length == 0) return Value.Err(ErrorCode.Calc);
            ctx.Selected(selected, byCol);
            var unique = Rows(work, selected);
            return Value.Arr(byCol ? Transposed(unique) : unique);
        });
        // One value stays one value, and an empty cell is 0. An ordinary formula reads of a range the one cell in its own
        // row or column, wherever TRANSPOSE stands.
        Reg("TRANSPOSE", 1, 1, (ctx, call) =>
        {
            Value given = Listed(ctx, call.Args[0]);
            if (ctx.Blocked) return Value.Empty;
            if (given.Kind < ValueKind.Range) return given.IsEmpty ? Value.Num(0) : given;
            return Value.Arr(Transposed(ctx.ToArray(given)));
        });
    }
}
