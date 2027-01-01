#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace StatsDirect.Formulas;

/// <summary>
/// The rows of one column in which each number and each text stands, from the top down. COUNTIFS, SUMIFS and their kin
/// find the rows that pass a test for one value here and look at the other tests in those rows alone. Without it every
/// formula goes through every row of its ranges, and 100,000 formulas over 100,000 rows take minutes. One index serves
/// every range of the column, so that a count in the rows above (=COUNTIF(A$1:A5,A5)) takes it too.
/// </summary>
internal sealed class KeyRows
{
    /// <summary>More texts than this that a region's rules might read as numbers are not looked through at every test for a number.</summary>
    const int MostDoubtful = 100;

    public long Stamp;
    /// <summary>What it holds, as RangeCache counts it.</summary>
    public long Held;
    /// <summary>The cells that were looked at one by one since the column last changed.</summary>
    public long Asked;

    // The rows, group after group; where each group begins; and the group of each number and of each text. A text that
    // reads as a number is in two: a test for that number lets it through.
    int[]? rows;
    int[] begins = [];
    readonly Dictionary<double, int> numbers = [];
    double[]? sorted;
    readonly Dictionary<string, int> texts = new(TextOrder.Criteria);
    // The texts that hold a character which is passed over: a test for one of them, or for its like, may be unsure (TextOrder).
    HashSet<string>? passedOver;
    // Where the column holds µ or a space that does not break: which of a group's rows is the first with a text that Excel
    // for Windows tells from that of the group's first row (TextOrder.ApartOnWindows); 0 where none is.
    int[]? apartFrom;
    bool mayJoin;
    readonly List<(int Group, RegionText Might)> doubtful = [];
    bool tooManyDoubtful;

    public bool Made => rows != null;

    public void Forget(long clock)
    {
        rows = null;
        begins = [];
        numbers.Clear();
        sorted = null;
        texts.Clear();
        passedOver = null;
        apartFrom = null;
        mayJoin = false;
        doubtful.Clear();
        tooManyDoubtful = false;
        Held = Asked = 0;
        Stamp = clock;
    }

    public void Make(Column column)
    {
        // A calculation that was stopped may have left a part of it.
        Forget(Stamp);
        int n = column.Capacity, groups = 0, taken = 0;
        var sizes = new int[64];
        var group = new int[n];                                 // of each row, counted from 1
        List<(int Row, int Group)>? also = null;
        bool apart = false;
        for (int r = 0; r < n; r++)
        {
            EvalContext.Steps(ref taken);
            switch ((ValueKind)column.Kinds[r])
            {
                case ValueKind.Number:
                    // A test for a number is at fifteen figures, so the numbers are grouped as their fifteen figures.
                    group[r] = Join(ref CollectionsMarshal.GetValueRefOrAddDefault(numbers, Value.To15(column.Numbers[r]), out _));
                    break;
                case ValueKind.Text:
                    string text = column.Texts![r]!;
                    ref int known = ref CollectionsMarshal.GetValueRefOrAddDefault(texts, text, out bool seen);
                    group[r] = Join(ref known);
                    if (TextOrder.HoldsPassedOver(text)) (passedOver ??= new(TextOrder.Criteria)).Add(text);
                    apart = apart || TextOrder.HoldsApart(text);
                    mayJoin |= TextOrder.MayJoinOnWindows(text);
                    if (Value.TryReadNumber(text, out double read))
                        (also ??= []).Add((r, Join(ref CollectionsMarshal.GetValueRefOrAddDefault(numbers, Value.To15(read), out _))));
                    else if ((!seen || !Ascii.IsValid(text)) && !tooManyDoubtful && RegionText.Read(text) is { } might)
                    {
                        if (doubtful.Count == MostDoubtful) tooManyDoubtful = true;
                        else doubtful.Add((group[r] - 1, might));
                    }
                    break;
            }
        }
        begins = new int[groups + 1];
        for (int g = 0; g < groups; g++) begins[g + 1] = begins[g] + sizes[g];
        var next = begins.AsSpan(0, groups).ToArray();
        var made = new int[begins[groups]];
        int second = 0;
        if (apart) apartFrom = new int[groups];
        for (int r = 0; r < n; r++)
        {
            if (apart && (ValueKind)column.Kinds[r] == ValueKind.Text)
            {
                EvalContext.Steps(ref taken);
                int g = group[r] - 1, at = next[g] - begins[g];
                if (at > 0 && apartFrom![g] == 0 && TextOrder.ApartOnWindows(column.Texts![made[begins[g]]]!, column.Texts[r]!)) apartFrom[g] = at;
            }
            if (group[r] != 0) made[next[group[r] - 1]++] = r;
            if (also != null && second < also.Count && also[second].Row == r) made[next[also[second++].Group - 1]++] = r;
        }
        rows = made;
        Held = (made.Length + begins.Length + (apartFrom?.Length ?? 0)) / 2 + 4L * (numbers.Count + texts.Count);

        int Join(ref int number)
        {
            if (number == 0)
            {
                number = ++groups;
                if (groups > sizes.Length) Array.Resize(ref sizes, 2 * sizes.Length);
            }
            sizes[number - 1]++;
            return number;
        }
    }

    /// <summary>
    /// The rows from <paramref name="row0"/> to <paramref name="row1"/> that pass a test for one value. False where a region's rules
    /// might matter to the test, and the cells have to be looked at one by one; <paramref name="sure"/> says that the caller
    /// knows they do not. <paramref name="unsureFrom"/>: from this one of the rows found on, the text may not be the same to
    /// Excel elsewhere (Criterion.SameInDoubt says of which row); past the last where it is the same in all.
    /// </summary>
    public bool Find(Column column, scoped in Criterion test, bool sure, int row0, int row1, out ReadOnlySpan<int> found, out int unsureFrom)
    {
        found = default;
        unsureFrom = 0;
        int group;
        if (test.IsNumberTest)
        {
            if (tooManyDoubtful) return false;
            foreach (var (other, might) in doubtful)
                if (might.MightBe(test.Number) && !Within(other, row0, row1).IsEmpty) return false;
            if (test.Near > 0) found = Around(test.Number, test.Near, row0, row1);
            else if (!numbers.TryGetValue(Value.To15(test.Number), out group)) return true;
            else found = Within(group - 1, row0, row1);
            unsureFrom = found.Length;
        }
        else
        {
            if (test.Region != null && !sure) return false;
            // A row which Excel includes may not be in this bucket at all.
            // Let the ordinary scan apply the other criteria to those rows.
            if (TextOrder.CheckOtherRows(test.Text, mayJoin)) return false;
            if (!texts.TryGetValue(test.Text, out group)) return true;
            found = Within(group - 1, row0, row1);
            if ((passedOver != null && passedOver.Contains(test.Text)) || TextOrder.HoldsPassedOver(test.Text)) return true;
            int first = begins[group - 1];
            // A test that Excel for Windows tells from the group's first text: any of its rows may be another text there.
            if (TextOrder.ApartOnWindows(column.Texts![rows![first]]!, test.Text)) return true;
            int from = apartFrom?[group - 1] ?? 0;
            unsureFrom = from == 0 ? found.Length : Math.Clamp(from - Before(rows.AsSpan(first, begins[group] - first), row0), 0, found.Length);
        }
        return true;
    }

    /// <summary>The rows of all numbers that lie as near as this to one.</summary>
    ReadOnlySpan<int> Around(double x, double near, int row0, int row1)
    {
        sorted ??= FirstIndex.InOrder(numbers.Keys);
        var keys = FirstIndex.Near(sorted, x, near);
        if (keys.Length == 0) return default;
        if (keys.Length == 1) return Within(numbers[keys[0]] - 1, row0, row1);
        var all = new List<int>();
        foreach (double key in keys) all.AddRange(Within(numbers[key] - 1, row0, row1));
        all.Sort();
        return CollectionsMarshal.AsSpan(all);
    }

    ReadOnlySpan<int> Within(int group, int row0, int row1)
    {
        var all = rows.AsSpan(begins[group], begins[group + 1] - begins[group]);
        int from = Before(all, row0);
        return all[from..Before(all, row1 + 1)];
    }

    /// <summary>How many of the rows lie above this one.</summary>
    static int Before(ReadOnlySpan<int> all, int row)
    {
        int lo = 0, hi = all.Length;
        while (lo < hi) { int mid = (lo + hi) >>> 1; if (all[mid] < row) lo = mid + 1; else hi = mid; }
        return lo;
    }
}

/// <summary>What COUNTIF, SUMIFS or one of their kin was asked: which of them, of which ranges and with which tests.</summary>
internal readonly struct Tested : IEquatable<Tested>
{
    readonly int what, hash;
    readonly RangeArea shape;
    public readonly RangeArea[] Areas;
    readonly Value[] tests;

    /// <param name="what">The function.</param>
    /// <param name="shape">The first range as it is written, further than the worksheet has been used too.</param>
    /// <param name="areas">The ranges of the tests, and that of the values.</param>
    /// <param name="tests">The tests as they were given.</param>
    public Tested(int what, in RangeArea shape, RangeArea[] areas, Value[] tests)
    {
        this.what = what;
        this.shape = shape;
        Areas = areas;
        this.tests = tests;
        var all = new HashCode();
        all.Add(what);
        all.Add(shape);
        foreach (var area in areas) all.Add(area);
        foreach (var test in tests) { all.Add((byte)test.Kind); if (test.IsText) all.Add(test.Text, StringComparer.Ordinal); else all.Add(test.Number); }
        hash = all.ToHashCode();
    }

    public bool Equals(Tested other)
    {
        if (hash != other.hash || what != other.what || !shape.Equals(other.shape) || !Areas.AsSpan().SequenceEqual(other.Areas) || tests.Length != other.tests.Length) return false;
        for (int i = 0; i < tests.Length; i++)
        {
            Value one = tests[i], two = other.tests[i];
            if (one.Kind != two.Kind || (one.IsText ? !string.Equals(one.Text, two.Text) : one.Number != two.Number)) return false;
        }
        return true;
    }

    public override bool Equals(object? other) => other is Tested t && Equals(t);
    public override int GetHashCode() => hash;
}

internal sealed partial class RangeCache
{
    /// <summary>An index of a column is made when the cells looked at one by one since the column last changed are so many times the column.</summary>
    static int WorthAnIndex = 16;
    /// <summary>The most answers of COUNTIFS and its kin that are kept, and from how many cells to look at one is.</summary>
    const int MostTested = 4096;
    public static int KeepTestedFrom { get; private set; } = 256;

    readonly Dictionary<Column, KeyRows> columns = [];
    readonly Dictionary<Tested, (Value Answer, long Stamp, bool Slight, Extent Size, (ulong Key, long Count)? Members)> tested = [];

    /// <summary>
    /// The index of a column (KeyRows), or null where the caller has to look at its cells one by one: the column has
    /// not been read often enough since it last changed, or holds a result for viewing only, which must show in every
    /// answer that looks at it. <paramref name="cells"/>: how many cells the caller is about to look at.
    /// </summary>
    public KeyRows? RowsOf(Column column, int cells)
    {
        if (column.AnyDoubt) return null;
        // In a look (Weighing.cs) a column without slight cells is as it always is. In any other the cells are looked at one by one.
        if (under != null) return column.SlightCount != 0 || column.View != null ? null : under.RowsOf(column, cells);
        if (!columns.TryGetValue(column, out var index)) columns[column] = index = new KeyRows { Stamp = book.Clock };
        else if (column.Stamp > index.Stamp)
        {
            held -= index.Held;
            index.Forget(book.Clock);
        }
        if (index.Made) return index;
        if ((index.Asked += cells) < WorthAnIndex * (long)column.Capacity) return null;
        Room(0);
        index.Make(column);
        columns[column] = index;                                // room may have been made by letting everything go
        held += index.Held;
        return index;
    }

    /// <summary>
    /// The answer to the same question before, if nothing in its ranges has been written since: a column of formulas
    /// that counts a few groups goes through the rows once for each group. An answer in doubt is not kept.
    /// </summary>
    public bool TryTested(EvalContext ctx, in Tested question, out Value answer)
    {
        answer = default;
        if (!tested.TryGetValue(question, out var kept)) return false;
        foreach (var area in question.Areas)
            if (kept.Stamp < trustFrom || !Unchanged(area, kept.Stamp)) return false;
        answer = kept.Answer;
        ctx.Members = kept.Members;
        ctx.OfItsOwn |= kept.Slight;
        ctx.Around = ctx.Around.With(kept.Size);
        return true;
    }

    readonly Dictionary<ulong, (GroupTotal Total, long Rows, long Stamp)> groups = [];

    /// <summary>
    /// What the rows that passed some tests add up to, by which rows these are (FunctionTable.RowsThat): in nearly every look at numbers whose last figure may
    /// be another in Excel (Weighing.cs) the same rows pass as at first. A column about which thousands of formulas ask is not gone through once more in each
    /// look at each of them. <paramref name="areas"/> are the ranges read: nothing may have been written since in those that are the same in every look.
    /// </summary>
    public bool TryGroup(ulong rows, ReadOnlySpan<RangeArea> areas, out GroupTotal total, out long count)
    {
        if (under != null) return under.TryGroup(rows, areas, out total, out count);
        bool known = groups.TryGetValue(rows, out var one) && one.Stamp >= trustFrom;
        foreach (var area in areas) known = known && (!SameInEveryLook(area) || Unchanged(area, one.Stamp));
        (total, count) = known ? (one.Total, one.Rows) : default;
        return known;
    }

    public void KeepGroup(ulong rows, in GroupTotal total, long count)
    {
        if (under != null) { under.KeepGroup(rows, total, count); return; }
        if (groups.Count >= MostTested) groups.Clear();
        groups[rows] = (total with { Numbers = null }, count, book.Clock);
    }

    /// <summary>Of a range of one column: it holds no number whose last figure may be another in Excel.</summary>
    public static bool SameInEveryLook(in RangeArea area) => area.Sheet.ColOrNull(area.Col0) is not { } column || (column.SlightCount == 0 && column.View == null);

    public void KeepTested(EvalContext ctx, in Tested question, in Value answer)
    {
        if (tested.Count >= MostTested) tested.Clear();
        tested[question] = (answer, book.Clock, ctx.OfItsOwn, ctx.Around, ctx.Members);
    }
}
