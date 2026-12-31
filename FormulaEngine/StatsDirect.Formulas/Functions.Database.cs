#nullable enable
using System;
using System.Collections.Generic;

namespace StatsDirect.Formulas;

/// <summary>
/// The database functions (DSUM and its kin). As in Excel: the records are the rows under a row of headers; the rows
/// of the criteria are alternatives, and the conditions within a row must all hold; text without a comparison before
/// it matches the values that begin with it.
/// </summary>
internal static partial class FunctionTable
{
    /// <summary>
    /// A block of cells as these functions read it: its size as written, the rows that are passed over (all of them;
    /// of a range that runs to the foot of the sheet, those of the sheet in use), and its cells. Past the part of the
    /// sheet in use every cell is empty. Cells of a sheet are read where they stand: a database may be larger than an
    /// array may be. Only cells will do: where the database or the criteria are an array or one value, Excel gives
    /// #VALUE! (Excel for Mac 16.118; an array written out as the database it does not take as a formula at all).
    /// </summary>
    sealed class Table
    {
        public int Rows, Cols, Height;
        RangeArea area;

        public Value At(int row, int col) =>
            row < area.Rows && col < area.Cols ? area.Sheet.GetValue(area.Row0 + row, area.Col0 + col) : Value.Empty;

        /// <summary>Null when cells wait for calculation (ctx.Blocked), and when the argument is an error or was left out: the error is then in <paramref name="error"/>.</summary>
        public static Table? Of(EvalContext ctx, Node arg, out Value error)
        {
            error = default;
            if (arg is MissingNode) { error = VALUE; return null; }
            bool reference = ctx.AreaOf(arg, out var area, out Value v);
            if (ctx.Blocked) return null;
            if (!reference) { error = v.IsError ? v : VALUE; return null; }
            int rows = area.Rows, cols = area.Cols;
            int height = area.Row1 == Sheet.MaxRows - 1 ? Math.Max(area.Sheet.RowCount, area.Row0 + 1) - area.Row0 : rows;
            if (!ctx.Enter(ref area)) return null;
            for (int c = area.Col0; c <= area.Col1; c++)
            {
                var column = area.Sheet.ColOrNull(c);
                if (column == null) continue;
                int last = Math.Min(area.Row1, column.Capacity - 1);
                if (last >= area.Row0 && EvalContext.AnyTaint(column, area.Row0, last)) ctx.TaintedByInput = true;
            }
            return new Table { Rows = rows, Cols = cols, Height = height, area = area };
        }
    }

    /// <summary>A value as the text a header is known by: a number as it is shown, a logical value as its word, nothing as no text.</summary>
    static string HeaderWord(in Value v) => v.Kind switch
    {
        ValueKind.Text => v.Text,
        ValueKind.Number => Value.NumberText(v.Number),
        ValueKind.Boolean => v.Boolean ? "TRUE" : "FALSE",
        _ => "",
    };

    /// <summary>
    /// The first column whose header reads as the name, in any case: a header is always a name, 45688 too, and the
    /// text "true" names a header TRUE. An error names a header that holds the same error. -1 when there is none.
    /// </summary>
    static int NamedColumn(Table table, in Value name)
    {
        string? wanted = name.IsError ? null : HeaderWord(name).ToLowerInvariant();
        for (int c = 0; c < table.Cols; c++)
        {
            Value header = table.At(0, c);
            if (wanted == null ? header.IsError && header.Error == name.Error : !header.IsError && HeaderWord(header).ToLowerInvariant() == wanted) return c;
        }
        return -1;
    }

    /// <summary>One condition of a criteria row: the column of the database (-1: it can never hold), the test, and the test that says whether a record is in doubt.</summary>
    readonly record struct Condition(int Col, Criterion Test, Criterion DoubtBy, bool Watch);

    /// <summary>
    /// A cell of the criteria as a test. A number, a logical value or an error is a test for that value; text with a
    /// comparison before it is the test COUNTIF would make of it; an empty text that a formula gave passes any text;
    /// other text passes the values that begin with it, unless it reads as a number, a logical value or an error.
    /// </summary>
    static Condition DatabaseTest(int col, in Value v, ref bool unsure)
    {
        Criterion test;
        if (!v.IsText) test = Criterion.Parse(v);
        else
        {
            string s = v.Text;
            if (s.Length == 0) test = Criterion.Parse(Value.Str("*"));
            else if (s[0] is '<' or '>' or '=') test = Criterion.Parse(v);
            else
            {
                var plain = Criterion.Parse(v);
                if (Value.TryReadNumber(s, out _, asTest: true) || s.Equals("TRUE", StringComparison.OrdinalIgnoreCase) || s.Equals("FALSE", StringComparison.OrdinalIgnoreCase) ||
                    Value.TryParseError(s, out _))
                    test = plain;
                else
                {
                    // With no * and no ? in it the text is taken as it is, a ~ included. In a pattern a ~ at the end, which
                    // stands before nothing, is dropped.
                    string begins = s.AsSpan().IndexOfAny('*', '?') < 0 ? s.Replace("~", "~~", StringComparison.Ordinal) : Criterion.EndsInMark(s) ? s[..^1] : s;
                    test = Criterion.Parse(Value.Str(begins + "*"));
                    if (plain.Region is { } region)
                    {
                        // Text that a region's rules might make a number, a date or a time: Excel then compares with that
                        // and matches no beginning, so nothing is calculated here. A date with its month by name is taken
                        // as text, as everywhere in this engine: only a number it might be puts a record in doubt.
                        if (!region.Word) unsure = true;
                        return new Condition(col, test, plain, true);
                    }
                }
            }
        }
        if (test.IsUnsure) unsure = true;
        return new Condition(col, test, test, test.CanDoubt);
    }

    enum Db { Average, Count, CountA, Get, Max, Min, Product, StDev, StDevP, Sum, Var, VarP }

    static Fn Database(Db what) => (ctx, call) =>
    {
        var db = Table.Of(ctx, call.Args[0], out Value error);
        if (db == null) return ctx.Blocked ? Value.Empty : error;
        var criteria = Table.Of(ctx, call.Args[2], out error);
        if (criteria == null) return ctx.Blocked ? Value.Empty : error;

        // The field. Left out between the commas, DCOUNT and DCOUNTA count the records themselves, and the other
        // functions are #VALUE!. Otherwise a value, or one cell, where an error is #VALUE!. A range of several cells is
        // #VALUE!, in an ordinary formula too. Of an array of fields each has its answer.
        Node fieldArg = call.Args[1];
        if (fieldArg is MissingNode) return what is Db.Count or Db.CountA ? DatabaseAnswer(ctx, what, db, criteria, Value.Empty, noField: true) : VALUE;
        bool reference = fieldArg.TryArea(ctx, out var at);
        if (ctx.Blocked) return Value.Empty;
        if (reference && !at.IsSingleCell) return VALUE;
        Value field = Listed(ctx, fieldArg);
        if (ctx.Blocked) return Value.Empty;
        if (field.Kind == ValueKind.Range)
        {
            var cell = field.AsRange.Area;
            if (!cell.IsSingleCell) return VALUE;
            field = ctx.ReadCell(cell.Sheet, cell.Row0, cell.Col0);
            if (ctx.Blocked) return Value.Empty;
            reference = true;
        }
        if (field.IsError && field.Error == ErrorCode.Unsupported) return field;
        if (reference && field.IsError) return VALUE;
        if (field.Kind != ValueKind.Array) return DatabaseAnswer(ctx, what, db, criteria, field, false);
        var fields = field.AsArray;
        var answers = new ArrayValue(fields.Rows, fields.Cols);
        for (int k = 0; k < fields.Count; k++)
        {
            Value item = DatabaseAnswer(ctx, what, db, criteria, fields.Get(k), false);
            if (item.Error == ErrorCode.Unsupported) { ctx.TaintedByFunction = true; ctx.NotCalculated = true; }
            answers.Set(k, item);
        }
        answers.DetectNumbers();
        return Value.Arr(answers);
    };

    /// <summary>The answer for one field: a number is the column's place, anything else its header. Without a field every selected record counts as 0.</summary>
    static Value DatabaseAnswer(EvalContext ctx, Db what, Table db, Table criteria, in Value field, bool noField)
    {
        int col = -1;
        if (!noField)
        {
            if (field.IsError) return field;
            if (field.IsEmpty) return VALUE;
            if (field.IsNumber || field.IsBoolean)
            {
                double i = Value.Whole(field.Number);
                if (!(i >= 1 && i <= db.Cols)) return VALUE;
                col = (int)i - 1;
            }
            else if ((col = NamedColumn(db, field)) < 0) return VALUE;
        }
        if (db.Rows < 2 || criteria.Rows < 2) return VALUE;

        // The rows of the criteria, each its conditions. Under a header that names no field only TRUE holds (a
        // criterion that a formula works out). A row with nothing in it passes every record; past the cells the sheet
        // has in use every row is such a row.
        var rows = new List<Condition[]>();
        var named = new int[criteria.Cols];
        Array.Fill(named, -2);
        bool unsure = false, everything = false;
        var row = new List<Condition>();
        int taken = 0;
        for (int r = 1, end = Math.Min(criteria.Rows, criteria.Height + 1); r < end && !everything; r++)
        {
            EvalContext.Steps(ref taken, criteria.Cols);
            row.Clear();
            for (int c = 0; c < criteria.Cols; c++)
            {
                Value v = criteria.At(r, c);
                if (v.IsEmpty) continue;
                if (named[c] == -2) named[c] = NamedColumn(db, criteria.At(0, c));
                if (named[c] >= 0)
                {
                    var condition = DatabaseTest(named[c], v, ref unsure);
                    row.Add(condition with { Test = condition.Test.In(ctx) });
                }
                else if (!(Truth(v, out bool holds) && holds)) row.Add(new Condition(-1, default, default, false));
            }
            if (row.Count == 0) everything = true;
            else rows.Add(row.ToArray());
        }
        if (unsure) return NotCalculatedHere;

        var numbers = new DoubleList();
        var agg = Agg.New();
        long count = 0;
        Value found = Value.Empty, firstError = Value.Empty;
        // Record the field and one bit for each selected record. A different set can
        // change the answer by only a last figure, amplified by a later calculation.
        int[]? included = null;
        if (ctx.Slight || ctx.Comparing)
        {
            int size = 1 + ((db.Height + 31) >> 5);
            ctx.Holding.Take(24L + 4L * size);
            included = new int[size];
            included[0] = col;
        }
        bool several = false, anyDoubt = false;
        for (int r = 1; r < db.Height; r++)
        {
            bool selected = everything, inDoubt = false;
            if (!selected)
                foreach (var tests in rows)
                {
                    EvalContext.Steps(ref taken);
                    bool pass = true, doubt = false;
                    foreach (var t in tests)
                    {
                        if (t.Col < 0) { pass = false; break; }
                        Value cell = db.At(r, t.Col);
                        var kind = cell.Kind;
                        double number = kind == ValueKind.Empty ? 0 : cell.Number;
                        string? text = kind == ValueKind.Text ? cell.Text : null;
                        // A record in doubt by one test counts as in doubt only if every other test of the row lets it through.
                        if (t.Watch && t.DoubtBy.Doubt(kind, number, text)) { doubt = true; continue; }
                        if (!t.Test.Matches(kind, number, text)) { pass = false; break; }
                    }
                    if (!pass) continue;
                    if (doubt) { inDoubt = true; continue; }
                    selected = true;
                    break;
                }
            if (!selected) { anyDoubt |= inDoubt; continue; }
            if (included != null) included[1 + (r >> 5)] |= 1 << (r & 31);
            Value v = col < 0 ? Value.Num(0) : db.At(r, col);
            switch (what)
            {
                case Db.Count: if (v.IsNumber) count++; break;                  // DCOUNT passes over errors
                case Db.CountA: if (!v.IsEmpty) count++; break;
                case Db.Get:
                    if (v.IsEmpty) break;
                    if (count++ > 0) several = true; else found = v;
                    break;
                default:
                    if (v.IsNumber)
                    {
                        numbers.Add(v.Number);
                        agg.Add(v.Number);
                    }
                    else if (v.IsError && !firstError.IsError) firstError = v;
                    break;
            }
        }
        ctx.Selected(included ?? [], columns: false, Way.Holds);
        if (anyDoubt) return NotCalculatedHere;
        if (firstError.IsError) return firstError;
        long n = agg.Count;
        ctx.NoteRead(agg);
        return what switch
        {
            Db.Count or Db.CountA => Value.Num(count),
            // One record's value, whatever it is; of several #NUM!, of none #VALUE!.
            Db.Get => several ? NUM : count == 0 ? VALUE : found,
            Db.Average => n == 0 ? DIV0 : PlainTotal(ctx, numbers.ToArray(), mean: true),
            Db.Max => Value.Num(n == 0 ? 0 : agg.Max),
            Db.Min => Value.Num(n == 0 ? 0 : agg.Min),
            Db.Product => n == 0 ? Value.Num(0) : Real(ProductOf(numbers.ToArray(), ctx)),
            Db.Sum => PlainTotal(ctx, numbers.ToArray()),
            Db.StDev => Spread(new RangeStats(numbers, agg), sample: true, root: true),
            Db.StDevP => Spread(new RangeStats(numbers, agg), sample: false, root: true),
            Db.Var => Spread(new RangeStats(numbers, agg), sample: true, root: false),
            _ => Spread(new RangeStats(numbers, agg), sample: false, root: false),
        };
    }

    static bool IsOfDatabase(FunctionDef def) => def.Name is "DAVERAGE" or "DCOUNT" or "DCOUNTA" or "DGET" or "DMAX" or "DMIN" or "DPRODUCT" or "DSTDEV" or "DSTDEVP" or "DSUM" or "DVAR" or "DVARP";

    static void RegisterDatabase()
    {
        Reg("DAVERAGE", 3, 3, Database(Db.Average));
        Reg("DCOUNT", 3, 3, Database(Db.Count));
        Reg("DCOUNTA", 3, 3, Database(Db.CountA));
        Reg("DGET", 3, 3, Database(Db.Get));
        Reg("DMAX", 3, 3, Database(Db.Max));
        Reg("DMIN", 3, 3, Database(Db.Min));
        Reg("DPRODUCT", 3, 3, Database(Db.Product));
        Reg("DSTDEV", 3, 3, Database(Db.StDev));
        Reg("DSTDEVP", 3, 3, Database(Db.StDevP));
        Reg("DSUM", 3, 3, Database(Db.Sum));
        Reg("DVAR", 3, 3, Database(Db.Var));
        Reg("DVARP", 3, 3, Database(Db.VarP));
    }
}
