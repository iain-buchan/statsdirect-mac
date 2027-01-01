#nullable enable
using System;
using System.Collections.Generic;

namespace StatsDirect.Formulas;

// GROUPBY and PIVOTBY: the rows of the data grouped by their row fields (and by their column fields across), each
// group's values given to a function, with totals, sorting and a filter.
//
// The rules are those of Microsoft's documentation, with the open points settled by Excel for Mac. A
// group's values go to the function as a column; a function of two parameters (PERCENTOF) gets the values of the
// total it is relative to as the second. Groups are told apart as UNIQUE tells values apart (text in any case) and
// sorted as SORT sorts; a cell the summary leaves empty is empty text.
//
// Several functions at once (HSTACK(SUM,AVERAGE)) are not calculated here, because an array holds no function in this
// engine. With three or more fields every row of the summary has each field's value.

internal static partial class FunctionTable
{
    static class Grouping
    {
        static readonly Value EmptyText = Value.Str("");

        /// <summary>What an argument is read as: a grid of cells, the function, or one number.</summary>
        enum Reads : byte { Grid, Function, Number }

        static readonly Reads[] GroupByReads =
            [Reads.Grid, Reads.Grid, Reads.Function, Reads.Number, Reads.Number, Reads.Grid, Reads.Grid, Reads.Number];
        static readonly Reads[] PivotByReads =
            [Reads.Grid, Reads.Grid, Reads.Grid, Reads.Function, Reads.Number, Reads.Number, Reads.Grid, Reads.Number, Reads.Grid, Reads.Grid, Reads.Number];

        sealed class Given
        {
            public ArrayValue?[] Grids = [];
            public double?[] Numbers = [];
            public Value Function;
        }

        /// <summary>
        /// The arguments, read in this order: those given as single values before those given as ranges
        /// or arrays, so that the same error comes first. A field or the values left out between commas is #VALUE!;
        /// an option left out is not given. Null with the answer to give (nothing, when cells wait).
        /// </summary>
        static Given? Read(EvalContext ctx, FuncNode call, Reads[] reads, int needed, out Value early)
        {
            var args = call.Args;
            var raw = new Value[reads.Length];
            for (int i = 0; i < reads.Length; i++)
            {
                if (i >= args.Length || args[i] is MissingNode) { raw[i] = EvalContext.LeftOut; continue; }
                raw[i] = reads[i] == Reads.Function ? args[i].Eval(ctx) : ctx.Given(args[i]);
                if (ctx.Blocked) { early = Value.Empty; return null; }
            }
            var given = new Given { Grids = new ArrayValue?[reads.Length], Numbers = new double?[reads.Length] };
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < reads.Length; i++)
                {
                    Value v = raw[i];
                    bool late = v.Kind is ValueKind.Range or ValueKind.Array;
                    if (late != (pass == 1)) continue;
                    if (reads[i] == Reads.Function) { given.Function = v; continue; }
                    if (v.IsLeftOut)
                    {
                        // Excel gives a summary without what is left out here; how it looks has been seen in its first cell only.
                        if (i < needed) { early = ctx.Decline("the fields or the values of GROUPBY or PIVOTBY left out"); return null; }
                        continue;
                    }
                    if (v.IsFunction) { early = ctx.Decline(EvalContext.FunctionAsValue); return null; }
                    if (reads[i] == Reads.Grid)
                    {
                        if (v.IsError) { early = v; return null; }
                        var grid = GridFrom(ctx, v, out early);
                        if (grid == null) return null;
                        given.Grids[i] = grid;
                        continue;
                    }
                    Value one = Lone(ctx, v, SeveralForOne);
                    if (ctx.Blocked) { early = Value.Empty; return null; }
                    if (!ToNum(one, out double x, out early)) return null;
                    given.Numbers[i] = x;
                }
            early = default;
            return given;
        }

        /// <summary>What an argument gave as an array with its own shape: a range's cells, an array, or one value as an array of one.</summary>
        static ArrayValue? GridFrom(EvalContext ctx, in Value v, out Value early)
        {
            early = Value.Empty;
            if (v.Kind == ValueKind.Range)
            {
                var area = v.AsRange.Area;
                if (area.TooLargeForArray) { early = ctx.Decline(TooLarge); return null; }
                return ctx.Enter(ref area, shaped: true) ? ctx.RangeToArray(area) : null;
            }
            return v.Kind == ValueKind.Array ? v.AsArray : ArrayValue.Single(v);
        }

        /// <summary>A whole-number option from its argument (null for one not given); one not whole is NaN, which no option takes (#VALUE!).</summary>
        static double? Option(double? n) => n == null ? null : n.Value == Math.Floor(n.Value) ? n : double.NaN;

        /// <summary>What is summarised, once the arguments have been looked at.</summary>
        sealed class Summary(EvalContext ctx, ArrayValue values, FunctionValue function)
        {
            public readonly ArrayValue Values = values;
            /// <summary>The value columns.</summary>
            public readonly int M = values.Cols;
            /// <summary>The function takes the values it is relative to as a second argument (PERCENTOF).</summary>
            readonly bool two = function.Takes(2) && !function.Takes(1);
            /// <summary>The first row of the data is headers, and the summary shows them.</summary>
            public bool Has, Show;
            /// <summary>The first data row: 1 below headers.</summary>
            public int Start;
            /// <summary>The data rows the filter keeps, counted from the first data row.</summary>
            public List<int> Rows = [];
            /// <summary>The summary cannot go on: cells wait (the answer is nothing).</summary>
            public bool Stopped;
            public Value Answer;

            /// <summary>A value column at the rows, as an array.</summary>
            Value Column(int col, List<int> rows)
            {
                var column = new ArrayValue(rows.Count, 1);
                for (int i = 0; i < rows.Count; i++) column.Set(i, Values.Get((Start + rows[i]) * M + col));
                column.DetectNumbers();
                return Value.Arr(column);
            }

            /// <summary>The function of a value column at the rows, relative to the rows of a total.</summary>
            public Value Aggregate(List<int> rows, int col, List<int> total)
            {
                long held = ctx.Holding.Bytes;
                Value[] given = two ? [Column(col, rows), Column(col, total)] : [Column(col, rows)];
                Value x = ctx.Call(function, given);
                ctx.Holding.Keep(held, x);
                if (ctx.Blocked) { Stopped = true; Answer = Value.Empty; return Value.Empty; }
                // An array, of one value too, is not one value here, as Excel for Mac answers LAMBDA(x,TAKE(x,1)) (MAP takes it).
                if (x.Kind == ValueKind.Array || !OneAnswer(ctx, false, x, out Value one)) { Value.Unsure++; return CALC; }
                return one;
            }
        }

        /// <summary>
        /// The headers of the data: whether its first row is headers, and whether the summary shows them. Left out,
        /// as Excel for Mac answers: where the first row field and the first value are
        /// text, the first row is headers, not shown, and the call is #VALUE! if there is text among the values under
        /// it; elsewhere there are none. False for #VALUE!.
        /// </summary>
        static bool Headers(double? mode, ArrayValue fields, Summary s)
        {
            if (mode == null)
            {
                if (!fields.Get(0).IsText || !s.Values.Get(0).IsText) return true;
                for (int i = s.Values.Cols; i < s.Values.Count; i++)
                {
                    Value v = s.Values.Get(i);
                    if (v.IsText || v.IsError) return false;
                }
                s.Has = true;
                return true;
            }
            if (mode is not (0 or 1 or 2 or 3)) return false;
            s.Has = mode is 1 or 3;
            s.Show = mode >= 2;
            return true;
        }

        /// <summary>
        /// The data rows a filter keeps (all without one): a column of logical values or numbers as long as the
        /// data, with its headers or without, or one value for every row; anything else is #VALUE!, and so is a filter
        /// that keeps nothing.
        /// </summary>
        static bool Kept(ArrayValue? filter, int n, Summary s, out Value error)
        {
            error = VALUE;
            int count = n - s.Start;
            if (filter == null)
            {
                for (int i = 0; i < count; i++) s.Rows.Add(i);
                return true;
            }
            bool one = filter.Count == 1;
            if (!one && (filter.Cols != 1 || (filter.Rows != n && filter.Rows != count))) return false;
            int from = filter.Rows == n ? s.Start : 0;
            for (int i = 0; i < count; i++)
            {
                Value v = filter.Get(one ? 0 : from + i);
                if (v.IsError) { error = v; return false; }
                if (v.IsText) return false;
                if ((v.IsBoolean || v.IsNumber) && v.Number != 0) s.Rows.Add(i);
            }
            return s.Rows.Count > 0;
        }

        /// <summary>
        /// The sort keys of a sort order: whole column numbers from 1, a negative one downwards. 0 or one past the
        /// columns is #VALUE!, and so are several keys with a measured column among them (Microsoft's documentation
        /// takes several only of the fields).
        /// </summary>
        static bool SortKeys(ArrayValue? order, int columns, int fields, out List<(int At, bool Down)> keys, out Value error)
        {
            keys = [];
            error = VALUE;
            if (order == null) return true;
            for (int i = 0; i < order.Count; i++)
            {
                Value v = order.Get(i);
                if (v.IsError) { error = v; return false; }
                if (!v.IsNumber) return false;
            }
            bool measured = false;
            for (int i = 0; i < order.Count; i++)
            {
                double n = order.Get(i).Number;
                if (n != Math.Floor(n) || n == 0 || Math.Abs(n) > columns) return false;
                int at = (int)Math.Abs(n) - 1;
                if (keys.Exists(key => key.At == at)) return false;
                keys.Add((at, n < 0));
                measured |= at >= fields;
            }
            return !(keys.Count > 1 && measured);
        }

        /// <summary>The depth of totals: left out, the grand total alone; past the fields' levels #VALUE!.</summary>
        static bool Depth(double? n, int levels, bool table, out int depth)
        {
            double d = n ?? 1;
            depth = 0;
            if (double.IsNaN(d) || Math.Abs(d) > levels || (table && Math.Abs(d) > 1)) return false;
            depth = (int)d;
            return true;
        }

        /// <summary>A value's identity for the groups, as UNIQUE tells values apart: by kind, text in any case.</summary>
        static string KeyOf(in Value v) => v.Kind switch
        {
            ValueKind.Text => "t" + KeyOfText(v.Text),
            ValueKind.Number => "n" + Value.RoundTrip(v.Number == 0 ? 0 : v.Number),
            ValueKind.Boolean => v.Number != 0 ? "b1" : "b0",
            ValueKind.Error => "e" + (int)v.Error,
            _ => "",
        };

        /// <summary>The order of two values as SORT sorts them; downwards the other way round, but a blank is last either way.</summary>
        static int Order(in Value a, in Value b, bool down) =>
            a.IsEmpty || b.IsEmpty || !down ? CompareForSort(a, b) : CompareForSort(b, a);

        sealed class Group
        {
            /// <summary>The values of the fields down to this group's own.</summary>
            public Value[] Keys = [];
            public List<int> Rows = [];
            public List<Group> Children = [];
            /// <summary>What the function gave for this group's rows, by value column: worked out when groups are sorted by it.</summary>
            public Value[]? Measured;
        }

        enum LineKind : byte { Item, Sub, Total }

        /// <summary>A line of the summary, down or across: a group, a subtotal or the grand total, with its rows and those of the line it belongs to.</summary>
        sealed class Line(LineKind kind, Value[] keys, List<int> rows, List<int> parent)
        {
            public readonly LineKind Kind = kind;
            public readonly Value[] Keys = keys;
            public readonly List<int> Rows = rows, Parent = parent;
            HashSet<int>? set, parentSet;
            public HashSet<int> Set => set ??= [.. Rows];
            public HashSet<int> ParentSet => parentSet ??= [.. Parent];
        }

        /// <summary>
        /// The groups of the rows by the fields' values, field by field, in the order of <paramref name="rows"/>:
        /// the first row of a group there spells its key. A group's rows stay in the data's order, as the function
        /// gets them.
        /// </summary>
        static List<Group> Groups(ArrayValue fields, int start, List<int> rows, int depth, int k, Value[] above)
        {
            var list = new List<Group>();
            var byKey = new Dictionary<string, Group>(StringComparer.Ordinal);
            bool checkWindows = false;
            int taken = 0;
            foreach (int r in rows)
            {
                EvalContext.Steps(ref taken);
                Value v = fields.Get((start + r) * fields.Cols + depth);
                string key = KeyOf(v);
                if (!byKey.TryGetValue(key, out var g))
                {
                    if (!checkWindows && v.IsText) checkWindows = TextOrder.MayJoinOnWindows(v.Text);
                    var keys = new Value[above.Length + 1];
                    above.CopyTo(keys, 0);
                    keys[^1] = v;
                    byKey[key] = g = new Group { Keys = keys };
                    list.Add(g);
                }
                else SameKeyInDoubt(v, g.Keys[^1]);
                g.Rows.Add(r);
            }
            // Check only siblings on this axis. A matching name under a different
            // parent or in an excluded row cannot combine these observations.
            if (checkWindows && list.Count > 1)
            {
                var windows = new HashSet<string>(StringComparer.Ordinal);
                foreach (var g in list)
                {
                    EvalContext.Steps(ref taken);
                    Value v = g.Keys[^1];
                    if (v.IsText && !windows.Add(TextOrder.WindowsKey(v.Text))) { Value.Unsure++; break; }
                }
            }
            foreach (var g in list)
            {
                if (depth + 1 < k) g.Children = Groups(fields, start, g.Rows, depth + 1, k, g.Keys);
                g.Rows.Sort();
            }
            return list;
        }

        /// <summary>The groups of the last field, at one level (the table relationship).</summary>
        static List<Group> Leaves(List<Group> list)
        {
            var leaves = new List<Group>();
            foreach (var g in list)
                if (g.Children.Count > 0) leaves.AddRange(Leaves(g.Children));
                else leaves.Add(g);
            return leaves;
        }

        /// <summary>
        /// The lines of an axis, its groups sorted: by the sort keys at each level (a field's own value at its
        /// level, a measured column by the function of the group's rows), the fields left as they are upwards
        /// after them; the subtotals of the levels the depth takes after their groups (or before), the grand total
        /// last (or first). Null when the summary has stopped.
        /// </summary>
        static List<Line>? Lines(Summary s, ArrayValue fields, int k, int depth, bool table, List<(int At, bool Down)> sort)
        {
            int start = s.Start, width = fields.Cols;
            // The rows in the order of their fields, as sorted (upwards where the sort leaves a field): a group's
            // first row there spells its key (West and west show as the one that sorts first).
            var byFields = new List<(int At, bool Down)>();
            foreach (var key in sort)
                if (key.At < k) byFields.Add(key);
            for (int at = 0; at < k; at++) byFields.Add((at, false));
            var all = s.Rows;
            var place = Ints(0, all.Count);
            EvalContext.Sort(place, (x, y) =>
            {
                foreach (var (at, down) in byFields)
                {
                    int c = Order(fields.Get((start + all[x]) * width + at), fields.Get((start + all[y]) * width + at), down);
                    if (c != 0) return c;
                }
                return 0;
            });
            var inOrder = new List<int>(place.Length);
            foreach (int p in place) inOrder.Add(all[p]);
            var nested = Groups(EvalContext.Now?.Merged(fields) ?? fields, start, inOrder, 0, k, []);
            var top = table ? Leaves(nested) : nested;

            var keys = new List<(int At, bool Down)>(sort);
            for (int at = 0; at < k; at++) keys.Add((at, false));
            int subs = Math.Abs(depth) - 1;
            bool atTop = depth < 0;
            var lines = new List<Line>();
            var totalKeys = new Value[k];
            Array.Fill(totalKeys, EmptyText);
            totalKeys[0] = Value.Str(subs > 0 ? "Grand Total" : "Total");
            var total = new Line(LineKind.Total, totalKeys, all, all);
            if (depth != 0 && atTop) lines.Add(total);
            if (!Visit(top, 0, all)) return null;
            if (depth != 0 && !atTop) lines.Add(total);
            return lines;

            // A level's groups in their order. With one group nothing is compared, and nothing measured.
            bool Sorted(List<Group> list, int level)
            {
                if (list.Count < 2) return true;
                foreach (var (at, _) in sort)
                {
                    if (at < k) continue;
                    foreach (var g in list)
                    {
                        g.Measured ??= new Value[s.M];
                        g.Measured[at - k] = s.Aggregate(g.Rows, at - k, all);
                        if (s.Stopped) return false;
                    }
                }
                var order = Ints(0, list.Count);
                var groups = list.ToArray();
                EvalContext.Sort(order, (x, y) =>
                {
                    foreach (var (at, down) in keys)
                    {
                        int c;
                        if (at >= k) c = Order(groups[x].Measured![at - k], groups[y].Measured![at - k], down);
                        else if (table || at == level) c = Order(groups[x].Keys[at], groups[y].Keys[at], down);
                        else continue;
                        if (c != 0) return c;
                    }
                    return 0;
                });
                for (int i = 0; i < order.Length; i++) list[i] = groups[order[i]];
                return true;
            }

            bool Visit(List<Group> list, int level, List<int> parent)
            {
                if (!Sorted(list, level)) return false;
                foreach (var g in list)
                {
                    bool leaf = table || level == k - 1;
                    bool subtotal = !leaf && level < subs;
                    Line? sub = null;
                    if (subtotal)
                    {
                        var padded = new Value[k];
                        Array.Fill(padded, EmptyText);
                        g.Keys.CopyTo(padded, 0);
                        sub = new Line(LineKind.Sub, padded, g.Rows, parent);
                    }
                    if (subtotal && atTop) lines.Add(sub!);
                    if (leaf) lines.Add(new Line(LineKind.Item, g.Keys, g.Rows, parent));
                    else if (!Visit(g.Children, level + 1, g.Rows)) return false;
                    if (subtotal && !atTop) lines.Add(sub!);
                }
                return true;
            }
        }

        /// <summary>The rows of <paramref name="a"/> that are also in <paramref name="b"/>.</summary>
        static List<int> Meet(List<int> a, HashSet<int> b)
        {
            var both = new List<int>();
            foreach (int r in a)
                if (b.Contains(r)) both.Add(r);
            return both;
        }

        /// <summary>The headers of fields: their own first row, or made up as Row Field 1 and so on.</summary>
        static Value FieldHeader(ArrayValue fields, bool has, string word, int c) =>
            has ? fields.Get(c) : Value.Str(word + " " + (c + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));

        /// <summary>
        /// The first part of both functions: the function, the rows of the fields against the values', the headers
        /// and the filter, in that order. Null with the answer to give.
        /// </summary>
        static Summary? Begin(EvalContext ctx, Given given, ArrayValue[] fields, ArrayValue values, double? mode, ArrayValue? filter, out Value early)
        {
            early = VALUE;
            Value f = given.Function;
            if (!f.IsFunction)
            {
                if (f.IsError) early = f;
                return null;
            }
            int n = values.Rows;
            foreach (var field in fields)
                if (field.Rows != n) return null;
            if (!f.AsFunction.Takes(1) && !f.AsFunction.Takes(2)) return null;
            var s = new Summary(ctx, values, f.AsFunction);
            if (!Headers(Option(mode), fields[0], s)) return null;
            if (s.Has) s.Start = 1;
            return Kept(filter, n, s, out early) ? s : null;
        }

        /// <summary>
        /// A summary's cells: the row lines down, the column lines across (GROUPBY has one line across, over every
        /// row), each meeting's values given to the function; an empty cell where no row meets. With headers shown,
        /// the column fields' headers above their keys, joined in one cell, and the row fields' beside the values'
        /// own. With several value columns the total columns stay empty, as Excel for Mac leaves them.
        /// </summary>
        static Value Layout(EvalContext ctx, Summary s, ArrayValue rowFields, ArrayValue? colFields, List<Line> rowLines, List<Line> colLines, int relativeTo)
        {
            int k = rowFields.Cols, j = colFields?.Cols ?? 0, m = s.M;
            int headerRows = (s.Show && colFields != null ? 1 : 0) + j + (s.Show ? 1 : 0);
            long rows = headerRows + rowLines.Count, cols = k + (long)colLines.Count * m;
            // A summary without a row is #VALUE!.
            if (rows == 0) return VALUE;
            if (rows > MostRows || cols > MostCols || rows * cols > RangeArea.MostAsArray) return ctx.Decline(TooLarge);
            var result = new ArrayValue((int)rows, (int)cols);
            int at = 0;
            void Corner()
            {
                for (int i = 0; i < k; i++) result.Set(at++, EmptyText);
            }
            if (s.Show && colFields != null)
            {
                var names = new System.Text.StringBuilder();
                for (int c = 0; c < j; c++)
                {
                    Value header = FieldHeader(colFields, s.Has, "Column Field", c);
                    if (header.IsError) return ctx.Decline("an error among the headers of the column fields");
                    if (!ToText(header, out string text, out Value failure)) return failure;
                    if (c > 0) names.Append(", ");
                    names.Append(text);
                }
                Corner();
                for (int c = 0; c < colLines.Count; c++)
                    for (int i = 0; i < m; i++) result.Set(at++, c == 0 && i == 0 ? Value.Str(names.ToString()) : EmptyText);
            }
            for (int level = 0; level < j; level++)
            {
                Corner();
                foreach (var c in colLines)
                    for (int i = 0; i < m; i++) result.Set(at++, c.Keys[level]);
            }
            if (s.Show)
            {
                for (int c = 0; c < k; c++) result.Set(at++, FieldHeader(rowFields, s.Has, "Row Field", c));
                for (int c = 0; c < colLines.Count; c++)
                    for (int i = 0; i < m; i++)
                        result.Set(at++, s.Has ? s.Values.Get(i) : Value.Str("Value " + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            foreach (var r in rowLines)
            {
                foreach (Value key in r.Keys) result.Set(at++, key);
                foreach (var c in colLines)
                    for (int i = 0; i < m; i++)
                    {
                        if (m > 1 && c.Kind != LineKind.Item) { result.Set(at++, EmptyText); continue; }
                        var here = j > 0 ? Meet(r.Rows, c.Set) : r.Rows;
                        if (here.Count == 0) { result.Set(at++, EmptyText); continue; }
                        // The total a function of two parameters is relative to: the column's, the row's, the grand, a parent's.
                        var total = relativeTo switch
                        {
                            0 => c.Rows,
                            1 => r.Rows,
                            2 => s.Rows,
                            3 => Meet(r.Rows, c.ParentSet),
                            _ => Meet(c.Rows, r.ParentSet),
                        };
                        Value cell = s.Aggregate(here, i, total);
                        if (s.Stopped) return s.Answer;
                        result.Set(at++, cell);
                    }
            }
            result.DetectNumbers();
            return Value.Arr(result);
        }

        /// <summary>
        /// GROUPBY(row fields, values, function, [headers], [total depth], [sort order], [filter], [relationship]).
        /// </summary>
        public static Value GroupBy(EvalContext ctx, FuncNode call)
        {
            var given = Read(ctx, call, GroupByReads, 2, out Value early);
            if (given == null) return early;
            ArrayValue rowFields = given.Grids[0]!, values = given.Grids[1]!;
            int k = rowFields.Cols;
            double relationship = Option(given.Numbers[7]) ?? 0;
            bool table = relationship == 1 && k > 1;
            // Sorted by a column of results, a summary by several fields shows the totals of the first ones too, unless told otherwise.
            double? totals = Option(given.Numbers[4]);
            if (totals == null && k > 1 && !table && given.Grids[5] is { Count: 1 } by && by.Get(0) is { IsNumber: true } column && Math.Abs(column.Number) > k)
            {
                totals = 2;
                if (k > 2) Value.Unsure++;
            }
            bool depthFits = Depth(totals, k, table, out int depth);
            var s = Begin(ctx, given, [rowFields], values, given.Numbers[3], given.Grids[6], out early);
            if (s == null) return early;
            bool sortFits = SortKeys(given.Grids[5], k + s.M, k, out var sort, out Value sortError);
            if (relationship != 0 && relationship != 1) return VALUE;
            if (!depthFits) return VALUE;
            if (!sortFits) return sortError;
            var lines = Lines(s, rowFields, k, depth, table, sort);
            if (lines == null) return s.Answer;
            // One line across, over every row, without column fields.
            var across = new List<Line> { new(LineKind.Item, [], s.Rows, s.Rows) };
            return Layout(ctx, s, rowFields, null, lines, across, 0);
        }

        /// <summary>
        /// PIVOTBY(row fields, column fields, values, function, [headers], [row total depth], [row sort order],
        /// [column total depth], [column sort order], [filter], [relative to]).
        /// </summary>
        public static Value PivotBy(EvalContext ctx, FuncNode call)
        {
            var given = Read(ctx, call, PivotByReads, 3, out Value early);
            if (given == null) return early;
            ArrayValue rowFields = given.Grids[0]!, colFields = given.Grids[1]!, values = given.Grids[2]!;
            int k = rowFields.Cols, j = colFields.Cols;
            var s = Begin(ctx, given, [rowFields, colFields], values, given.Numbers[4], given.Grids[9], out early);
            if (s == null) return early;
            double relativeTo = Option(given.Numbers[10]) ?? 0;
            bool rowDepthFits = Depth(Option(given.Numbers[5]), k, false, out int rowDepth);
            bool colDepthFits = Depth(Option(given.Numbers[7]), j, false, out int colDepth);
            bool rowSortFits = SortKeys(given.Grids[6], k + s.M, k, out var rowSort, out Value rowSortError);
            bool colSortFits = SortKeys(given.Grids[8], j + s.M, j, out var colSort, out Value colSortError);
            if (!(relativeTo >= 0 && relativeTo <= 4)) return VALUE;
            if (!rowDepthFits || !colDepthFits) return VALUE;
            if (!rowSortFits) return rowSortError;
            if (!colSortFits) return colSortError;
            var down = Lines(s, rowFields, k, rowDepth, false, rowSort);
            if (down == null) return s.Answer;
            var across = Lines(s, colFields, j, colDepth, false, colSort);
            if (across == null) return s.Answer;
            return Layout(ctx, s, rowFields, colFields, down, across, (int)relativeTo);
        }
    }

    static void RegisterGrouping()
    {
        Reg("GROUPBY", 3, 8, Grouping.GroupBy);
        Reg("PIVOTBY", 4, 11, Grouping.PivotBy);
    }
}
