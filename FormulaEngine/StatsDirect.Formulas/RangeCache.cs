#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace StatsDirect.Formulas;

/// <summary>
/// A running sum that keeps what each addition rounds away, so that the total is the nearest number to the true
/// total. It is used for sums of distances from a mean (the spread of a column, its skewness, the sums behind a
/// regression line), where adding one number after another drifts in the last few digits.
///
/// SUM and its kin do not use it: their answer is the exact total of the numbers, rounded once (Added).
/// </summary>
internal struct Adder
{
    double high, low;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(double x)
    {
        double t = high + x, z = t - high;
        low += (high - (t - z)) + (x - z);
        high = t;
    }

    public readonly double Value => double.IsFinite(high) ? high + low : high;
}

/// <summary>What one pass over a range finds: how many numbers, their sum, the smallest and largest, and the first error.</summary>
internal struct Agg
{
    public long Count;
    /// <summary>The numbers added one after another in the order they stand, as Excel adds them.</summary>
    public double Sum;
    /// <summary>The sum as it stood before the last number was added. Excel's SUM gives 0 where that last addition leaves next to nothing.</summary>
    public double Before;
    /// <summary>What the additions rounded away, and the same without signs: from these the exact total is known (Added).</summary>
    public double Low, Off;
    public double Min, Max;
    /// <summary>Cells that hold anything at all.</summary>
    public long Filled;
    public long Texts, Logicals;
    public ErrorCode Error;
    /// <summary>Some cell read is for viewing only.</summary>
    public bool Tainted;

    public static Agg New() => new() { Min = double.PositiveInfinity, Max = double.NegativeInfinity };

    public void Add(double x)
    {
        Count++; Filled++;
        double t = Sum + x, z = t - Sum, left = (Sum - (t - z)) + (x - z);
        Low += left; Off += Math.Abs(left);
        Before = Sum; Sum = t;
        if (x < Min) Min = x;
        if (x > Max) Max = x;
    }

    /// <summary>Excel's SUM: the numbers added in turn, the last addition giving 0 where Excel's does (Value.NearZero).</summary>
    public readonly double ByExcel => Count == 0 ? 0 : Value.NearZero(Before, Sum);

    /// <summary>The numbers added up without their signs, or more.</summary>
    public readonly double Size => Count == 0 ? 0 : Math.Max(Math.Abs(Min), Math.Abs(Max)) * Count;

    /// <summary>
    /// Excel reports the first error it meets: argument after argument, and within a range row by row, which is the
    /// order the Scanner reads in. So the first error noted stays, whatever stands in a later argument
    /// (PRODUCT(A1:A3,B1:B3) gives the error of A2 though B1 holds another).
    /// </summary>
    public void NoteError(ErrorCode e) { if (Error == ErrorCode.None) Error = e; }

    /// <summary>Takes in what a range's kept answer found, as numbers that come after the ones already here.</summary>
    public void Merge(in Agg other)
    {
        if (other.Count != 0)
        {
            if (Count == 0) { Sum = other.Sum; Before = other.Before; Low = other.Low; Off = other.Off; }
            else
            {
                // Not number by number. A caller that needs Excel's own total reads the range afresh instead (FunctionTable.Total).
                double t = Sum + other.Sum, z = t - Sum, left = (Sum - (t - z)) + (other.Sum - z);
                Before = Sum; Low += other.Low + left; Off += other.Off + Math.Abs(left); Sum = t;
            }
        }
        Count += other.Count; Filled += other.Filled; Texts += other.Texts; Logicals += other.Logicals;
        if (other.Min < Min) Min = other.Min;
        if (other.Max > Max) Max = other.Max;
        if (Error == ErrorCode.None) Error = other.Error;
        Tainted |= other.Tainted;
    }
}

/// <summary>A growing list of numbers.</summary>
internal sealed class DoubleList(int capacity = 16)
{
    public double[] Items = new double[capacity];
    public int Count;

    public void Add(double x)
    {
        if (Count == Items.Length) Array.Resize(ref Items, Count * 2);
        Items[Count++] = x;
    }

    public void Reserve(int more)
    {
        if (Count + more > Items.Length) Array.Resize(ref Items, Math.Max(Count + more, Items.Length * 2));
    }

    public double[] ToArray() => Items.AsSpan(0, Count).ToArray();
}

/// <summary>
/// The columns of a block, for what reads it row after row as Excel does. A column drops out behind its last row, so
/// that a whole worksheet takes as long as the cells it keeps, and not as long as its rows times its columns.
/// </summary>
internal sealed class BlockRows
{
    readonly Column[] columns;
    int count, next;
    public readonly int LastRow = -1;

    public BlockRows(in RangeArea area)
    {
        columns = new Column[area.Cols];
        next = area.Row0;
        for (int c = area.Col0; c <= area.Col1; c++)
        {
            if (area.Sheet.ColOrNull(c) is not { } column || column.Capacity <= area.Row0) continue;
            columns[count++] = column;
            LastRow = Math.Max(LastRow, Math.Min(area.Row1, column.Capacity - 1));
        }
    }

    /// <summary>The columns that reach this row, from left to right. The rows are asked for as they rise.</summary>
    public ReadOnlySpan<Column> At(int row)
    {
        if (row < next) return columns.AsSpan(0, count);
        int kept = 0;
        next = int.MaxValue;
        for (int i = 0; i < count; i++)
        {
            var column = columns[i];
            if (column.Capacity <= row) continue;
            next = Math.Min(next, column.Capacity);
            columns[kept++] = column;
        }
        count = kept;
        return columns.AsSpan(0, count);
    }
}

/// <summary>Reads ranges and arrays by Excel's rule for totals: numbers count, text and logical values in cells do not, an error stops it.</summary>
internal static class Scanner
{
    /// <summary>A range that has been made ready with EvalContext.Enter.</summary>
    public static void Scan(in RangeArea area, ref Agg agg, DoubleList? numbers = null)
    {
        var sheet = area.Sheet;
        if (area.Col0 == area.Col1)
        {
            var column = sheet.ColOrNull(area.Col0);
            if (column != null) ScanColumn(column, area.Row0, Math.Min(area.Row1, column.Capacity - 1), ref agg, numbers);
            return;
        }
        // Several columns are read row by row, so that a sum adds in the order Excel reads a range.
        var block = new BlockRows(area);
        if (!agg.Tainted)
            foreach (var column in block.At(area.Row0))
                if (EvalContext.AnyTaint(column, area.Row0, area.Row1)) { agg.Tainted = true; break; }
        int taken = 0;
        for (int r = area.Row0; r <= block.LastRow; r++)
        {
            var columns = block.At(r);
            EvalContext.Steps(ref taken, columns.Length);
            foreach (var column in columns)
            {
                byte kind = column.Kinds[r];
                if (kind == (byte)ValueKind.Number) { agg.Add(column.Numbers[r]); numbers?.Add(column.Numbers[r]); }
                else if (kind != 0) Other(kind, column.Numbers[r], ref agg);
            }
        }
    }

    static void ScanColumn(Column column, int row0, int last, ref Agg agg, DoubleList? list)
    {
        if (last < row0) return;
        var kinds = column.Kinds;
        var numbers = column.Numbers;
        long count = 0;
        double sum = agg.Sum, before = agg.Before, low = agg.Low, off = agg.Off, min = agg.Min, max = agg.Max;
        list?.Reserve(last - row0 + 1);
        for (int r = row0; r <= last; r++)
        {
            byte kind = kinds[r];
            if (kind == (byte)ValueKind.Number)
            {
                double x = numbers[r];
                // The sum as Excel adds it, and beside it what each addition rounded away.
                double t = sum + x, z = t - sum, left = (sum - (t - z)) + (x - z);
                low += left; off += Math.Abs(left);
                before = sum; sum = t;
                count++;
                if (x < min) min = x;
                if (x > max) max = x;
                if (list != null) list.Items[list.Count++] = x;
            }
            else if (kind != 0) Other(kind, numbers[r], ref agg);
        }
        agg.Sum = sum; agg.Before = before; agg.Low = low; agg.Off = off;
        agg.Min = min; agg.Max = max; agg.Count += count; agg.Filled += count;
        if (!agg.Tainted && EvalContext.AnyTaint(column, row0, last)) agg.Tainted = true;
    }

    static void Other(byte kind, double number, ref Agg agg)
    {
        agg.Filled++;
        if (kind == (byte)ValueKind.Error) agg.NoteError((ErrorCode)(int)number);
        else if (kind == (byte)ValueKind.Text) agg.Texts++;
        else agg.Logicals++;
    }

    public static void Scan(ArrayValue array, ref Agg agg, DoubleList? numbers = null)
    {
        var kinds = array.Kinds;
        var values = array.Numbers;
        numbers?.Reserve(values.Length);
        for (int i = 0; i < values.Length; i++)
        {
            byte kind = kinds[i];
            if (kind == (byte)ValueKind.Number) { agg.Add(values[i]); numbers?.Add(values[i]); }
            // A place with nothing in it counts for COUNTA, unlike an empty cell.
            else if (kind == 0) agg.Filled++;
            else Other(kind, values[i], ref agg);
        }
    }
}

/// <summary>The numbers a test selected, for SUMIF, AVERAGEIF, MINIFS and their kin.</summary>
internal struct GroupTotal
{
    public Running Added;
    public double Min, Max;
    /// <summary>The numbers themselves, for the second time they are gone through: where their exact total is not certain after the first.</summary>
    public DoubleList? Numbers;
    /// <summary>What came of that.</summary>
    public Added? Full;

    // Use the same row codes as RowsUpTo, with a disjoint block for
    // each column. The key depends on membership, not summation order.
    public ulong Members;
    public void Add(double x, ulong position)
    {
        Members += EvalContext.Mixed(position + 1);
        if (Added.Count == 0) Min = Max = x;
        else if (x < Min) Min = x;
        else if (x > Max) Max = x;
        Added.Add(x);
        Numbers?.Add(x);
    }
}

/// <summary>Where each value first stands in a row or column, for MATCH, VLOOKUP and XLOOKUP when the match must be exact.</summary>
internal sealed class FirstIndex
{
    public readonly Dictionary<double, int> Numbers = [];
    double[]? sorted;
    public int True = -1, False = -1;

    public static double[] InOrder(ICollection<double> numbers)
    {
        var all = new double[numbers.Count];
        numbers.CopyTo(all, 0);
        Array.Sort(all);
        return all;
    }

    /// <summary>Those that lie as near as this to one.</summary>
    public static ReadOnlySpan<double> Near(double[] sorted, double x, double near)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi) { int mid = (lo + hi) >>> 1; if (sorted[mid] < x - near) lo = mid + 1; else hi = mid; }
        int from = lo;
        while (lo < sorted.Length && sorted[lo] <= x + near) lo++;
        return sorted.AsSpan(from, lo - from);
    }

    /// <summary>The first place of a number that lies as near as this to one; -1 when there is none.</summary>
    public int PlaceNear(double x, double near)
    {
        int first = -1;
        foreach (double key in Near(sorted ??= InOrder(Numbers.Keys), x, near))
            if (Numbers[key] is var place && (first < 0 || place < first)) first = place;
        return first;
    }

    /// <summary>The room the index takes, as RangeCache counts what its answers hold: four numbers for each entry.</summary>
    public long Size => 4L * (Numbers.Count + plain.Count + (others?.Count ?? 0));

    /// <summary>The texts of printable ASCII, nearly all there are: for those, the same without regard to case is the same in the order of text.</summary>
    readonly Dictionary<string, int> plain = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The other texts, each distinct one with the place where it first stands, under the number the order of text gives it (TextOrder.Hash).</summary>
    Dictionary<int, List<(string Text, int Place)>>? others;
    /// <summary>Every text that way: made when a text beyond ASCII is first looked for, which may be the same as one of ASCII (a wide Ａ is A).</summary>
    Dictionary<int, List<(string Text, int Place)>>? all;

    public bool MayJoin { get; private set; }

    public void Add(string text, int place)
    {
        MayJoin |= TextOrder.MayJoinOnWindows(text);
        if (TextOrder.IsPlain(text)) plain.TryAdd(text, place);
        else Add(others ??= [], text, place);
    }

    static void Add(Dictionary<int, List<(string Text, int Place)>> table, string text, int place)
    {
        int hash = TextOrder.Hash(text);
        if (!table.TryGetValue(hash, out var list)) table[hash] = list = [];
        foreach (var (other, _) in list)
            if (string.Equals(other, text)) return;
        list.Add((text, place));
    }

    /// <summary>The first place of a text that an exact lookup takes for this one (TextOrder.SameForLookup); -1 when there is none.</summary>
    public int PlaceOf(string text, bool wildcards)
    {
        if (TextOrder.IsPlain(text))
        {
            int place = plain.TryGetValue(text, out int p) ? p : -1;
            // Of the others only those that stand before it matter, and only their likeness can put the answer in doubt.
            int other = others == null ? -1 : First(others, text, wildcards, place < 0 ? int.MaxValue : place);
            return other < 0 ? place : other;
        }
        if (all == null)
        {
            all = [];
            foreach (var (ascii, place) in plain) Add(all, ascii, place);
            if (others != null)
                foreach (var list in others.Values)
                    foreach (var (other, place) in list) Add(all, other, place);
            foreach (var list in all.Values) list.Sort((one, two) => one.Place.CompareTo(two.Place));
        }
        return First(all, text, wildcards, int.MaxValue);
    }

    /// <summary>The first place before the one given at which a text is the same; -1 when there is none. The places of a list rise.</summary>
    static int First(Dictionary<int, List<(string Text, int Place)>> table, string text, bool wildcards, int before)
    {
        if (table.TryGetValue(TextOrder.Hash(text), out var list))
            foreach (var (other, place) in list)
            {
                if (place >= before) break;
                if (TextOrder.SameForLookup(other, text, wildcards)) return place;
            }
        return -1;
    }
}

/// <summary>
/// What is known about one range. For a large range it is kept and used again by every formula that reads the same
/// range, until something in the range is written: a formula in each of 100,000 rows that asks for the mean of the same
/// column works that mean out once.
/// </summary>
internal sealed partial class RangeStats
{
    public RangeArea Area;
    public long Stamp;
    Agg a;
    bool scanned;
    internal bool Prepared(bool ordered) => scanned && (!ordered || sorted != null);
    double[]? values, sorted;
    bool hasMiddle;
    Middle middle;
    Dictionary<int, double>? memo;
    public FirstIndex? First;
    public Dictionary<string, int>? TextCounts;
    public RegionTexts? Region;
    /// <summary>What its numbers add to the key of a calculation that reads them (EvalContext.FoldIn).</summary>
    public Likeness? Likeness;

    public RangeStats() { }

    /// <summary>What one pass over the range finds, made when it is first asked for.</summary>
    public ref readonly Agg A
    {
        get
        {
            if (!scanned)
            {
                a = Agg.New();
                if (Owner == null || !Owner.ScanPrefix(Area, ref a)) Scanner.Scan(Area, ref a);
                scanned = true;
            }
            return ref a;
        }
    }

    /// <summary>
    /// How many questions about a range are answered by going through it, before it is put in order or indexed. The
    /// ranges of a running window (=RANK(A5,A$1:A5), =MATCH(A5,A$1:A5,0)) are asked about once each.
    /// </summary>
    internal static int GoneThrough = 4;
    int asked;
    public bool GoThrough => sorted == null && First == null && ++asked <= GoneThrough;

    /// <summary>The cache that keeps this answer, while it keeps it, and how much the answer holds by the cache's count (RangeCache.Holds).</summary>
    internal RangeCache? Owner;
    internal long Held;

    /// <summary>The answer holds this much more: so many numbers, or what takes the room of so many.</summary>
    internal void Took(long numbers)
    {
        if (Owner == null) return;
        Held += numbers;
        Owner.Holds(numbers);
    }

    /// <summary>For numbers gathered from several arguments.</summary>
    public RangeStats(DoubleList numbers, in Agg agg)
    {
        values = numbers.ToArray();
        a = agg;
        scanned = true;
    }

    public long Count => A.Count;

    Added?[]? full;

    /// <summary>The numbers added up in full, or their mean: for where one pass over them does not tell the exact total for certain (Added.Quick).</summary>
    public Added InFull(bool mean, bool compare)
    {
        ref Added? known = ref (full ??= new Added?[4])[(mean ? 1 : 0) + (compare ? 2 : 0)];
        if (known is { } kept) return kept;
        var numbers = Values;
        Added answer = Added.Of(tally => { foreach (double x in numbers) tally.Number(x); }, A.ByExcel, mean ? numbers.Length : 1, compare);
        known = answer;
        return answer;
    }

    /// <summary>The numbers in the order they stand.</summary>
    public double[] Values
    {
        get
        {
            if (values != null) return values;
            var list = new DoubleList((int)Math.Max(A.Count, 1));
            var again = Agg.New();
            Scanner.Scan(Area, ref again, list);
            values = list.Count == list.Items.Length ? list.Items : list.ToArray();
            Took(values.Length);
            return values;
        }
    }

    public double[] Sorted
    {
        get
        {
            if (sorted != null) return sorted;
            // While an extrema index is warming up, a dense key column needs
            // only the sorted copy. Keep the input order in the sheet itself.
            var copy = extremes != null && values == null && Area.Cols == 1 && Count == Area.Rows
                ? Area.Sheet.ColOrNull(Area.Col0)!.Numbers.AsSpan(Area.Row0, Area.Rows).ToArray()
                : (double[])Values.Clone();
            Array.Sort(copy);
            Took(copy.Length);
            return sorted = copy;
        }
    }

    // Preserve the original numbers and their full precision. A position within
    // the range fits in two bytes up to and including 65,536 rows.
    internal sealed class RowMap
    {
        readonly ushort[]? small;
        readonly int[]? large;

        internal RowMap(int n)
        {
            if (n <= 65_536) small = new ushort[n];
            else large = new int[n];
        }

        internal int Size => small != null ? (small.Length + 3) / 4 : (large!.Length + 1) / 2;

        public int this[int index]
        {
            get => small != null ? small[index] : large![index];
            set { if (small != null) small[index] = (ushort)value; else large![index] = value; }
        }

        internal void Sort(Span<double> keys)
        {
            for (int i = 0; i < keys.Length; i++) this[i] = i;
            if (small != null) keys.Sort(small.AsSpan());
            else keys.Sort(large.AsSpan());
        }
    }

    internal readonly ref struct CutValues(ReadOnlySpan<double> numbers, RowMap? order)
    {
        readonly ReadOnlySpan<double> keys = numbers;
        internal int Length => keys.Length;
        internal double this[int index] => keys[order == null ? index : order[index]];
    }

    RowMap? keyRows;
    long sortNumber;

    // Both the ordinary scans during warm-up and the indexed comparisons
    // use exactly the same keys. A change to a key discards this RangeStats.
    internal CutValues CutOrder
    {
        get
        {
            if (sorted != null) return new(sorted, null);
            if (extremes == null || Owner == null || Area.Cols != 1 || Count != Area.Rows)
                return new(Sorted, null);
            var rows = KeyRows();
            var ordered = Owner.LastSort(sortNumber, Area.Rows);
            return ordered.IsEmpty
                ? new(Area.Sheet.ColOrNull(Area.Col0)!.Numbers.AsSpan(Area.Row0, Area.Rows), rows)
                : new(ordered, null);
        }
    }

    internal RowMap KeyRows()
    {
        if (keyRows != null) return keyRows;
        int n = Area.Rows;
        var order = new RowMap(n);
        var work = Owner!.ExtremeWork(n, out sortNumber);
        Area.Sheet.ColOrNull(Area.Col0)!.Numbers.AsSpan(Area.Row0, n).CopyTo(work);
        order.Sort(work);
        Took(order.Size);
        return keyRows = order;
    }

    // One index per key range and comparison direction. Changing the values
    // invalidates the winning rows but leaves the order of the keys intact.
    sealed record Extremes(RangeArea Area, long Stamp, bool Minimum, bool Ascending)
    {
        public int Asked;
        public RowMap? Best;
    }
    Extremes? extremes;
    bool avoidExtremes;

    internal static bool TryExtreme(EvalContext ctx, int what, in RangeArea keys, in RangeArea values,
        in Criterion test, bool checkBoundary, out double answer, out bool uncertain)
    {
        answer = 0;
        uncertain = false;
        int n = keys.Rows;
        if (what is not (3 or 4) || n < RangeCache.KeepTestedFrom || n > 100_000 ||
            keys.Cols != 1 || values.Cols != 1 || values.Rows != n ||
            ctx.Looking || ctx.Theirs || RangeCache.Nothing || !test.IsNumberTest ||
            test.Op is not ('<' or 'L' or '>' or 'G') ||
            keys.Sheet.ColOrNull(keys.Col0) is not { AnyDoubt: false } keyColumn ||
            values.Sheet.ColOrNull(values.Col0) is not { AnyDoubt: false, FormulaCount: 0, Flags: null } valueColumn ||
            !RangeCache.SameInEveryLook(values)) return false;

        var score = ctx.Cache.Get(keys);
        if (score.GoThrough) return false;
        bool minimum = what == 3, ascending = test.Op is '<' or 'L';
        var kept = score.extremes;
        if (kept != null && (kept.Area != values || kept.Minimum != minimum || kept.Ascending != ascending)) return false;
        const int promoteAt = 65;
        var measure = ctx.Cache.Get(values);
        if (measure.avoidExtremes || score.Owner == null) return false;
        if (kept == null || kept.Stamp != measure.Stamp)
        {
            if (kept?.Best != null) score.Took(-kept.Best.Size);
            // A value edit invalidates every winner but the key order is still available.
            // Avoid another round of scans only if this exact query shape already paid for the index.
            bool promoted = kept?.Best != null;
            score.extremes = kept = new Extremes(values, measure.Stamp, minimum, ascending)
                { Asked = promoted ? promoteAt - 1 : 0 };
        }
        if (kept.Best == null)
        {
            // A few questions do not repay a sort, especially for overlapping
            // windows with one shared column of values. Count once per answer,
            // starting again when keys change or no winner index was built. KeepAlways tests both paths.
            if (GoneThrough != 0 && (checkBoundary || ++kept.Asked < promoteAt)) return false;
            if (score.Count != n || measure.Count != n) return false;
            var order = score.KeyRows();
            var winners = new RowMap(n);
            double high = double.NegativeInfinity;
            int winner = 0, steps = 0;
            for (int i = 0; i < n; i++)
            {
                EvalContext.Steps(ref steps);
                int offset = order[ascending ? i : n - i - 1];
                double v = valueColumn.Numbers[values.Row0 + offset];
                if (!double.IsFinite(v) || v == 0 && double.IsNegative(v))
                {
                    // Preserve the scan's tie order for signed zeros.
                    measure.avoidExtremes = true;
                    return false;
                }
                double candidate = minimum ? -v : v;
                if (candidate > high) { high = candidate; winner = offset; }
                winners[i] = winner;
            }
            score.Took(winners.Size);
            kept.Best = winners;
        }

        // Use the same fifteen-figure comparison as the scan, including its tolerance.
        var sorted = score.CutOrder;
        int lo = 0, hi = n;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (test.Matches(ValueKind.Number, sorted[mid], null) == ascending) lo = mid + 1;
            else hi = mid;
        }
        int count = ascending ? lo : n - lo;
        var best = kept.Best;
        var candidates = valueColumn.Numbers.AsSpan(values.Row0, n);
        if (count > 0) answer = candidates[best[count - 1]];
        if (!checkBoundary) return true;

        // JointBoundary compares the best definite winner with the best possible
        // winner. Match its subtraction exactly, even when x +/- near rounds.
        int cut = lo;
        double x = test.Number, near = test.Near;
        if (!(near > 0) || !double.IsFinite(x) || !double.IsFinite(near)) return false;
        lo = 0;
        hi = n;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            double p = sorted[mid];
            if (p < x && Math.Abs(p - x) > near) lo = mid + 1;
            else hi = mid;
        }
        int first = lo;
        hi = n;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            double p = sorted[mid];
            if (p > x && Math.Abs(p - x) > near) hi = mid;
            else lo = mid + 1;
        }
        if (cut < first || cut > lo) return false;
        int possible = ascending ? lo : n - first, definite = ascending ? first : n - lo;
        uncertain = possible > 0 && (definite == 0 ||
            candidates[best[possible - 1]] != candidates[best[definite - 1]]);
        return true;
    }

    ulong[]? rowsUpTo;

    /// <summary>
    /// For a range of one column: the rows that hold its numbers, added up in the order of the numbers, each row as a number drawn for it. What lies between
    /// two places is the same as between two places of another order only where the same rows lie there (FunctionTable.RowsThat).
    /// </summary>
    public ulong[] RowsUpTo
    {
        get
        {
            if (rowsUpTo != null) return rowsUpTo;
            var column = Area.Sheet.ColOrNull(Area.Col0);
            int last = column == null ? -1 : Math.Min(Area.Row1, column.Capacity - 1), n = 0;
            for (int r = Area.Row0; r <= last; r++) if (column!.Kinds[r] == (byte)ValueKind.Number) n++;
            var numbers = new double[n];
            var rows = new ulong[n];
            n = 0;
            for (int r = Area.Row0; r <= last; r++)
                if (column!.Kinds[r] == (byte)ValueKind.Number) (numbers[n], rows[n++]) = (column.Numbers[r], EvalContext.Mixed((ulong)r + 1));
            Array.Sort(numbers, rows);
            if (sorted == null) { sorted = numbers; Took(n); }
            var upTo = new ulong[n + 1];
            for (int i = 0; i < n; i++) upTo[i + 1] = upTo[i] + rows[i];
            Took(n + 1);
            return rowsUpTo = upTo;
        }
    }

    /// <summary>
    /// How many of the numbers lie below the one of a test, and how many below it or equal to it: equal to fifteen figures, or as near as this
    /// (Criterion.Matches).
    /// </summary>
    public (int Below, int BelowOrEqual) PositionAsTested(double x, double near)
    {
        var (below, to) = Position15(x);
        if (near <= 0) return (below, to);
        var (from, upTo) = Position(x, near);
        return (Math.Min(below, from), Math.Max(to, upTo));
    }

    /// <summary>The mean in full and the squares about it.</summary>
    public ref readonly Middle Middle
    {
        get
        {
            if (!hasMiddle) (middle, hasMiddle) = (new(Values), true);
            return ref middle;
        }
    }

    /// <summary>An answer that depends on the numbers alone, worked out once.</summary>
    public double Kept(int key, Func<RangeStats, double> compute)
    {
        memo ??= [];
        if (!memo.TryGetValue(key, out double v)) memo[key] = v = compute(this);
        return v;
    }

    /// <summary>
    /// How many of the numbers lie below x, and how many below it or equal to it, read to fifteen figures as COUNTIF
    /// and the comparison operators read them.
    /// </summary>
    public (int Below, int BelowOrEqual) Position15(double x) => GoThrough ? Counted(x, fifteen: true) : Position15(Sorted, x);

    /// <summary>The same by going through the numbers as they stand.</summary>
    (int Below, int BelowOrEqual) Counted(double x, bool fifteen)
    {
        int below = 0, same = 0, taken = 0;
        void Count(double n)
        {
            int c = fifteen ? Value.Order15(n, x) : n < x ? -1 : n > x ? 1 : 0;
            if (c < 0) below++; else if (c == 0) same++;
        }
        if (values != null) foreach (double n in values) Count(n);
        else
            for (int c = Area.Col0; c <= Area.Col1; c++)
            {
                if (Area.Sheet.ColOrNull(c) is not { } column) continue;
                int last = Math.Min(Area.Row1, column.Capacity - 1);
                for (int r = Area.Row0; r <= last; r++)
                {
                    EvalContext.Steps(ref taken);
                    if (column.Kinds[r] == (byte)ValueKind.Number) Count(column.Numbers[r]);
                }
            }
        return (below, below + same);
    }

    public static (int Below, int BelowOrEqual) Position15(double[] s, double x)
    {
        int lo = 0, hi = s.Length;
        while (lo < hi) { int mid = (lo + hi) >>> 1; if (Value.Order15(s[mid], x) < 0) lo = mid + 1; else hi = mid; }
        int below = lo;
        hi = s.Length;
        while (lo < hi) { int mid = (lo + hi) >>> 1; if (Value.Order15(s[mid], x) <= 0) lo = mid + 1; else hi = mid; }
        return (below, lo);
    }

    // A group of equal calculated numbers can come from different inputs.
    // The finite set of trial shifts may move all its members in lockstep.
    // Keep their existing calculation keys for this look only. Exact literals,
    // or repetitions of the very same calculation, still tie.
    Dictionary<double, ulong>? origins;

    public bool MaySeparate(double x, double near)
    {
        static ulong Origin(Column c, int row) =>
            c.Flags != null && (c.Flags[row] & (byte)CellFlags.Slight) != 0
                ? c.View?.Hairs[row] ?? HairSets.Many : 0;

        // One question per window is common. Do not sort or build a table
        // for each prefix, or build a table larger than a worksheet column.
        if (Area.Sheet != null && (GoThrough || (long)Area.Rows * Area.Cols > 1_048_576))
        {
            bool found = false;
            ulong origin = 0;
            double value = 0;
            int taken = 0;
            for (int col = Area.Col0; col <= Area.Col1; col++)
            {
                var c = Area.Sheet.ColOrNull(col);
                if (c == null) continue;
                int last = Math.Min(Area.Row1, c.Capacity - 1);
                for (int row = Area.Row0; row <= last; row++)
                {
                    EvalContext.Steps(ref taken);
                    if (c.Kinds[row] != (byte)ValueKind.Number) continue;
                    double number = c.Numbers[row];
                    if (number < x - near || number > x + near) continue;
                    ulong key = Origin(c, row);
                    if (found && (number != value || key != origin || key == HairSets.Many)) return true;
                    (found, value, origin) = (true, number, key);
                }
            }
            return false;
        }
        var (first, end) = Position(x, near);
        if (end - first < 2) return false;
        var sorted = Sorted;
        if (sorted[first] != sorted[end - 1]) return true;
        if (Area.Sheet == null) return false;
        if (origins == null)
        {
            var keys = new Dictionary<double, ulong>();
            int taken = 0;
            for (int col = Area.Col0; col <= Area.Col1; col++)
            {
                var c = Area.Sheet.ColOrNull(col);
                if (c == null) continue;
                int last = Math.Min(Area.Row1, c.Capacity - 1);
                for (int row = Area.Row0; row <= last; row++)
                {
                    EvalContext.Steps(ref taken);
                    if (c.Kinds[row] != (byte)ValueKind.Number) continue;
                    double number = c.Numbers[row];
                    ulong key = Origin(c, row);
                    if (!keys.TryAdd(number, key) && keys[number] != key) keys[number] = HairSets.Many;
                }
            }
            Took(6L * keys.Count);
            origins = keys;
        }
        return origins.TryGetValue(sorted[first], out ulong group) && group == HairSets.Many;
    }

    /// <summary>How many of the numbers are below x, and how many are below or equal, where those as near as this are equal.</summary>
    public (int Below, int BelowOrEqual) Position(double x, double near)
    {
        double before = Math.BitDecrement(x - near), last = x + near;
        if (keyRows == null || Owner == null || sorted != null)
            return (Position(before).BelowOrEqual, Position(last).BelowOrEqual);

        // The extrema order includes all equal keys. Avoid a second sort just
        // to count the possible ties. Preserve both original rounded cuts.
        var order = CutOrder;
        return (Through(order, before), Through(order, last));

        static int Through(CutValues order, double value)
        {
            int lo = 0, hi = order.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >>> 1;
                if (order[mid] <= value) lo = mid + 1; else hi = mid;
            }
            return lo;
        }
    }

    /// <summary>How many of the numbers are below x, and how many are below or equal.</summary>
    public (int Below, int BelowOrEqual) Position(double x)
    {
        if (GoThrough) return Counted(x, fifteen: false);
        var s = Sorted;
        int lo = 0, hi = s.Length;
        while (lo < hi) { int mid = (lo + hi) >>> 1; if (s[mid] < x) lo = mid + 1; else hi = mid; }
        int below = lo;
        hi = s.Length;
        while (lo < hi) { int mid = (lo + hi) >>> 1; if (s[mid] <= x) lo = mid + 1; else hi = mid; }
        return (below, lo);
    }
}

/// <param name="under">Of a look at numbers whose last figure may be another in Excel (Weighing.cs): the answers of the calculation, true of every range without such a number.</param>
internal sealed partial class RangeCache(Workbook book, RangeCache? under = null)
{
    /// <summary>Ranges with fewer cells than this are read afresh each time; keeping them would cost more than it saves.</summary>
    public static int KeepFrom { get; private set; } = 64;
    /// <summary>For the tests: what is kept for long ranges is kept for every range, from the first look at it on, or again only where it is worth it.</summary>
    internal static void KeepAlways(bool on) => (KeepFrom, KeepTestedFrom, WorthAnIndex, RangeStats.GoneThrough, Nothing) = on ? (1, 1, 0, 0, false) : (64, 256, 16, 4, false);
    /// <summary>For the tests: every formula goes through every cell itself, and is worked out in full in every look (Weighing.cs).</summary>
    internal static void KeepNothing() => (KeepFrom, KeepTestedFrom, WorthAnIndex, RangeStats.GoneThrough, Nothing) = (int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue, true);
    public static bool Nothing { get; private set; }
    const int Most = 4096;

    readonly record struct AreaKey(int Sheet, int Row0, int Col0, int Row1, int Col1)
    {
        public AreaKey(in RangeArea a) : this(a.Sheet.Id, a.Row0, a.Col0, a.Row1, a.Col1) { }
    }

    readonly Dictionary<AreaKey, RangeStats> kept = [];
    readonly Dictionary<(AreaKey, AreaKey), PairStats> pairs = [];

    public int KeptCount => kept.Count + pairs.Count + columns.Count + tested.Count;

    // At most one temporary key column per cache. Sorting is synchronous,
    // overwrites the entire span and publishes only an independent row map.
    double[]? extremeWork;
    // While one range is queried repeatedly its sorted keys are already in
    // the buffer. The next sort cancels this shortcut before touching the buffer.
    long sortNumber;
    internal ReadOnlySpan<double> LastSort(long number, int rows) =>
        number == sortNumber ? extremeWork.AsSpan(0, rows) : default;

    internal Span<double> ExtremeWork(int rows, out long number)
    {
        number = ++sortNumber;
        if (extremeWork == null || extremeWork.Length < rows)
        {
            int before = extremeWork?.Length ?? 0;
            extremeWork = new double[Math.Max(rows, Math.Min(100_000, before * 2))];
            Holds(extremeWork.Length - before);
        }
        return extremeWork.AsSpan(0, rows);
    }

    // A growing sum can be visited backwards when a later formula asks
    // about earlier results. Remember the exact state after each stripe,
    // so that resuming a scan always reads the numbers in worksheet order.
    // Only one literal column is kept, and only on a repeated request.
    // A spill child can have flags without a formula. Exclude those columns too.
    const int Stripe = 256;
    Column? prefixColumn;
    long prefixStamp;
    int prefixStart, prefixCount;
    Agg[]? prefix;

    internal bool ScanPrefix(in RangeArea area, ref Agg result)
    {
        if (under != null || area.Cols != 1 || area.Rows < Stripe ||
            area.Sheet.ColOrNull(area.Col0) is not { Formulas: null, Flags: null, AnyDoubt: false } column || area.Row1 >= column.Capacity) return false;
        if (prefixColumn != column || prefixStamp != column.Stamp || prefixStart != area.Row0)
        {
            prefixColumn = column;
            prefixStamp = column.Stamp;
            prefixStart = area.Row0;
            prefixCount = 0;
            return false;
        }
        int blocks = area.Rows / Stripe;
        if (prefix == null || prefix.Length < blocks)
        {
            int old = prefix?.Length ?? 0;
            int wanted = Math.Max(blocks, Math.Min(2 * old, Sheet.MaxRows / Stripe));
            // Account for the whole Agg, including its flags and padding.
            long extra = (wanted - old) * ((Unsafe.SizeOf<Agg>() + 7L) / 8);
            if (!Fits(extra)) return false;
            Array.Resize(ref prefix, wanted);
            Holds(extra);
        }
        int done = Math.Min(prefixCount, blocks);
        if (done > 0) result = prefix[done - 1];
        int row = area.Row0 + done * Stripe;
        for (; done < blocks; done++, row += Stripe)
        {
            Scanner.Scan(area with { Row0 = row, Row1 = row + Stripe - 1 }, ref result);
            prefix[done] = result;
        }
        prefixCount = Math.Max(blocks, prefixCount);
        if (row <= area.Row1) Scanner.Scan(area with { Row0 = row }, ref result);
        return true;
    }

    public void Clear()
    {
        prefix = null;
        prefixColumn = null;
        prefixCount = 0;
        extremeWork = null;
        // An answer that is let go may still be in a function's hands: what it takes from now is not counted here.
        foreach (var s in kept.Values) s.Owner = null;
        kept.Clear(); pairs.Clear(); columns.Clear(); tested.Clear(); groups.Clear();
        held = 0;
    }

    /// <summary>
    /// What the kept answers hold, counted in numbers of eight bytes: the numbers of a range as they stand and in
    /// order, four for each entry of an index or of a count of texts, half a number for each row of an index. A limit on how
    /// many answers are kept is no limit on what they hold. A formula filled down 20,000 rows that counts, ranks or
    /// looks up in the rows above its own (=COUNTIF($A$1:A5,A5), =MATCH(A5,$A$1:A5,0)) asks about 20,000 ranges, each
    /// one once, and the answers kept for 4,096 of them took 1.2 to 7 GB. All are let go when they hold more than 64
    /// MB and more than four numbers for each cell the workbook has room for. Answers that many formulas share are
    /// then made once more, which costs no more than making the answers that filled the room did. (A workbook whose
    /// formulas all need, each of them, more shared answers than that at once would make them again and again: twelve
    /// or more different ranges of a million cells in one formula, say, on a sheet that holds little else.)
    /// </summary>
    long held;
    long mayHold = under == null ? HoldAtLeast : HoldAtLeast / 8;
    const long HoldAtLeast = 8_000_000;

    internal void Holds(long numbers) => held += numbers;
    internal long HeldNow => held;
    internal bool Fits(long extra) => extra <= mayHold - held;

    /// <summary>Before another answer is kept: all are let go when there are too many of its kind, or when together they hold too much.</summary>
    void Room(int count)
    {
        if (count < Most)
        {
            if (held <= mayHold) return;
            mayHold = Math.Max(HoldAtLeast, 4 * book.CellRoom()) >> (under == null ? 0 : 3);
            if (held <= mayHold) return;
        }
        Clear();
    }

    /// <summary>
    /// Rows or columns have moved: no answer worked out before is true of the cells that now stand in its range.
    /// </summary>
    public void Forget() { Clear(); trustFrom = ++book.Clock; }
    long trustFrom;

    public RangeStats Fresh(in RangeArea area)
    {
        return new RangeStats { Area = area, Stamp = book.Clock };
    }

    static bool AnySlight(in RangeArea area)
    {
        var columns = area.Sheet.Columns;
        int last = Math.Min(area.Col1, columns.Length - 1);
        for (int c = area.Col0; c <= last; c++)
            if (columns[c] is { SlightCount: not 0 } column && column.AnySlight(area.Row0, area.Row1)) return true;
        return false;
    }

    // A proof during verification should neither enlist a new range nor
    // advance its index threshold. Consult only a current, ready result.
    internal RangeStats? Prepared(in RangeArea area, bool ordered) =>
        kept.TryGetValue(new AreaKey(area), out var s) && s.Prepared(ordered) && StillTrue(s) ? s : null;

    internal FirstIndex? PreparedIndex(in RangeArea area) =>
        kept.TryGetValue(new AreaKey(area), out var s) && s.First != null && StillTrue(s) ? s.First : null;

    public RangeStats Get(in RangeArea area)
    {
        if (under != null && !AnySlight(area)) return under.Get(area);
        var key = new AreaKey(area);
        if (kept.TryGetValue(key, out var s))
        {
            if (StillTrue(s)) return s;
            held -= s.Held;
            s.Owner = null;
            kept.Remove(key);
        }
        Room(kept.Count);
        s = Fresh(area);
        s.Owner = this;
        return kept[key] = s;
    }

    /// <summary>Whether nothing in the range has been written since the answer was worked out.</summary>
    public bool StillTrue(RangeStats s) => s.Stamp >= trustFrom && Unchanged(s.Area, s.Stamp);

    internal long ClockForMasks => book.Clock;
    internal static bool Unchanged(in RangeArea area, long stamp)
    {
        var columns = area.Sheet.Columns;
        int last = Math.Min(area.Col1, columns.Length - 1);
        for (int c = area.Col0; c <= last; c++)
        {
            var column = columns[c];
            if (column != null && column.ChangedSince(stamp, area.Row0, area.Row1)) return false;
        }
        return true;
    }

    /// <summary>Both ranges made ready and of the same shape.</summary>
    public PairStats Pair(in RangeArea x, in RangeArea y)
    {
        if (under != null && !AnySlight(x) && !AnySlight(y)) return under.Pair(x, y);
        var key = (new AreaKey(x), new AreaKey(y));
        bool keep = x.Rows * (long)x.Cols >= KeepFrom;
        if (keep && pairs.TryGetValue(key, out var p) && Unchanged(x, p.Stamp) && Unchanged(y, p.Stamp)) return p;
        p = new PairStats { Stamp = book.Clock };
        int rows = x.Rows, cols = x.Cols;
        for (int j = 0; j < cols; j++)
        {
            var cx = x.Sheet.ColOrNull(x.Col0 + j);
            var cy = y.Sheet.ColOrNull(y.Col0 + j);
            // Each range is looked at for itself, whether or not the column beside it holds anything. The error
            // that stands highest is the answer, whichever range it is in.
            bool found = p.Error != ErrorCode.None;     // in a column before this one
            int highest = rows;
            foreach (var (column, from) in (ReadOnlySpan<(Column?, int)>)[(cx, x.Row0), (cy, y.Row0)])
            {
                if (column == null) continue;
                if (EvalContext.AnyTaint(column, from, from + rows - 1)) p.Tainted = true;
                for (int i = 0; !found && i < Math.Min(highest, column.Capacity - from); i++)
                    if (column.Kinds[from + i] == (byte)ValueKind.Error) { p.Error = (ErrorCode)(int)column.Numbers[from + i]; highest = i; }
            }
        }
        if (p.Error == ErrorCode.None)
        {
            RangeArea one = x, two = y;
            p.Work(() => Pairs(one, two));
        }
        if (keep)
        {
            Room(pairs.Count);
            pairs[key] = p;
        }
        return p;
    }

    /// <summary>The numbers of two ranges, value beside value, where both hold one.</summary>
    static (DoubleList X, DoubleList Y) Pairs(in RangeArea x, in RangeArea y)
    {
        DoubleList xs = new(), ys = new();
        for (int j = 0; j < x.Cols; j++)
        {
            var cx = x.Sheet.ColOrNull(x.Col0 + j);
            var cy = y.Sheet.ColOrNull(y.Col0 + j);
            if (cx == null || cy == null) continue;
            int have = Math.Min(x.Rows, Math.Min(cx.Capacity - x.Row0, cy.Capacity - y.Row0));
            for (int i = 0; i < have; i++)
            {
                if (cx.Kinds[x.Row0 + i] != (byte)ValueKind.Number || cy.Kinds[y.Row0 + i] != (byte)ValueKind.Number) continue;
                xs.Add(cx.Numbers[x.Row0 + i]);
                ys.Add(cy.Numbers[y.Row0 + i]);
            }
        }
        return (xs, ys);
    }

    /// <summary>Where each value first stands in a single row or column.</summary>
    public static FirstIndex IndexOf(RangeStats s)
    {
        if (s.First != null) return s.First;
        var index = new FirstIndex();
        var area = s.Area;
        bool down = area.Col0 == area.Col1;
        int n = down ? area.Rows : area.Cols;
        for (int i = 0; i < n; i++)
        {
            var column = area.Sheet.ColOrNull(down ? area.Col0 : area.Col0 + i);
            int row = down ? area.Row0 + i : area.Row0;
            if (column == null || row >= column.Capacity) { if (down) break; continue; }
            switch ((ValueKind)column.Kinds[row])
            {
                case ValueKind.Number: index.Numbers.TryAdd(column.Numbers[row], i); break;
                case ValueKind.Text: index.Add(column.Texts![row]!, i); break;
                case ValueKind.Boolean:
                    if (column.Numbers[row] != 0) { if (index.True < 0) index.True = i; }
                    else if (index.False < 0) index.False = i;
                    break;
            }
        }
        s.Took(index.Size);
        return s.First = index;
    }

    /// <summary>The distinct texts of the range that a region's rules might make numbers, worked out once.</summary>
    public static RegionTexts RegionTextsOf(RangeStats s)
    {
        if (s.Region != null) return s.Region;
        var texts = new RegionTexts();
        var plain = new List<double>();
        foreach (string text in TextCountsOf(s).Keys)
        {
            if (Value.TryReadNumber(text, out double number)) { plain.Add(number); continue; }
            if (texts.TooMany) continue;
            var might = RegionText.Read(text);
            if (might == null || might.Word) continue;
            if (texts.Possible.Count == RegionTexts.Most) texts.TooMany = true; else texts.Possible.Add((text, might));
        }
        plain.Sort();
        texts.Plain = [.. plain];
        s.Took(texts.Plain.Length + 4L * texts.Possible.Count);
        return s.Region = texts;
    }

    /// <summary>
    /// Whether a test for equality with text that might be a number somewhere is in doubt over this range: it holds a
    /// number that the text might be, or other text that might be the same number (Criterion.Doubt, cell by cell).
    /// </summary>
    public static bool RegionDoubt(RangeStats s, RegionText region, string text)
    {
        if (region.Any) return s.A.Count > 0 || s.A.Texts > 0;
        if (s.A.Count > 0 && AnyMightBe(s.Sorted, region)) return true;
        if (s.A.Texts == 0) return false;
        var texts = RegionTextsOf(s);
        if (AnyMightBe(texts.Plain, region)) return true;
        // A date with its month by name is compared with other text as text (the README says so).
        if (region.Word) return false;
        if (texts.TooMany) return true;
        foreach (var (other, might) in texts.Possible)
            if (!TextOrder.Criteria.Equals(other, text) && RegionText.MightBeSame(region, might)) return true;
        return false;
    }

    static bool AnyMightBe(double[] sorted, RegionText region)
    {
        if (sorted.Length == 0) return false;
        foreach (double x in region.Numbers)
        {
            var (below, to) = RangeStats.Position15(sorted, x);
            if (to > below) return true;
        }
        if (!region.HasDates) return false;
        // Dates are whole numbers up to 31 December 9999; none that this text might be is below region.Earliest.
        int lo = 0, hi = sorted.Length;
        double from = Math.Max(0, region.Earliest);
        while (lo < hi) { int mid = (lo + hi) >>> 1; if (sorted[mid] < from) lo = mid + 1; else hi = mid; }
        for (int i = lo; i < sorted.Length && sorted[i] <= DateSerial.Last + 1; i++)
            if (region.MightBe(sorted[i])) return true;
        return false;
    }

    /// <summary>How often each text stands in the range, capitals and small letters taken as the same.</summary>
    public static Dictionary<string, int> TextCountsOf(RangeStats s)
    {
        if (s.TextCounts != null) return s.TextCounts;
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var area = s.Area;
        for (int c = area.Col0; c <= area.Col1; c++)
        {
            var column = area.Sheet.ColOrNull(c);
            if (column?.Texts == null) continue;
            int last = Math.Min(area.Row1, column.Capacity - 1);
            for (int r = area.Row0; r <= last; r++)
                if (column.Kinds[r] == (byte)ValueKind.Text)
                {
                    string text = column.Texts[r]!;
                    counts[text] = counts.GetValueOrDefault(text) + 1;
                }
        }
        s.Took(4L * counts.Count);
        return s.TextCounts = counts;
    }
}

/// <summary>What RangeCache.RegionTextsOf keeps for a range.</summary>
internal sealed class RegionTexts
{
    /// <summary>More distinct texts than this are not looked through at every call: the test is then not calculated.</summary>
    public const int Most = 1000;
    /// <summary>Texts that might be numbers, dates or times somewhere, other than dates with a month by name.</summary>
    public readonly List<(string Text, RegionText Might)> Possible = [];
    public bool TooMany;
    /// <summary>The texts that are plain numbers here, in order.</summary>
    public double[] Plain = [];
}
