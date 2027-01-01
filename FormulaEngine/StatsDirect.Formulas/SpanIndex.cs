#nullable enable
using System;
using System.Collections.Generic;

namespace StatsDirect.Formulas;

/// <summary>Cells that belong to one array formula: those it fills, those it wants and cannot fill, or those it could fill.</summary>
internal abstract class CellSpan
{
    public Sheet Sheet = null!;
    /// <summary>The cell of the formula. Nothing of the span lies above it or to the left of it.</summary>
    public int Row, Col;
    public abstract int LastRow { get; }
    public abstract int LastCol { get; }
    /// <summary>Spans of different sorts are kept apart, so that a search which needs one of each sort can leave the others.</summary>
    public virtual int Sort => 0;

    // Where it stands in the worksheet's SpanIndex.
    internal SpanGroup? Group;
    internal int Level, Block0, Block1, Place, Place0, Place1;
}

/// <summary>The cells one array formula fills, its own among them.</summary>
internal sealed class SpillArea : CellSpan
{
    public int Rows, Cols;
    /// <summary>The range is the one a file named, and no result worked out here has replaced it.</summary>
    public bool FromFile;
    /// <summary>The array formula that wants some of these cells too, and would have them had it come first (Calculator.SettleContests); null when none does.</summary>
    public CellSpan? Rival;
    /// <summary>An array formula of unknown size that could reach some of these cells, and would have them had it come first (Calculator.Reach); null when none could.</summary>
    public DoubtRoom? ReachedBy;
    public bool Contested => Rival != null || ReachedBy != null;
    /// <summary>The result that fills the cells is one to rely on, but for such a contest.</summary>
    public bool Sure;
    /// <summary>The room that reached the cells is gone or another now, and the array is to be looked at again (Calculator.LookAgain).</summary>
    public bool Loose;
    internal int Index, LookedAt;
    public override int LastRow => Row + Rows - 1;
    public override int LastCol => Col + Cols - 1;
    public bool Contains(int row, int col) => row >= Row && row < Row + Rows && col >= Col && col < Col + Cols;
}

/// <summary>
/// The areas that the array formulas of a worksheet fill, by the cell of the formula and by the cells they fill: every
/// formula worked out asks for its own, and a column of formulas that each fill a few cells makes one for every row.
/// </summary>
internal sealed class SpillAreas
{
    readonly List<SpillArea> all = [];
    readonly Dictionary<(int Row, int Col), SpillArea> byFormula = [];
    SpanIndex<SpillArea> byCells = new();

    public int Count => all.Count;
    public List<SpillArea>.Enumerator GetEnumerator() => all.GetEnumerator();
    public SpanIndex<SpillArea>.Found Over(int row0, int row1, int col0, int col1) => byCells.Over(row0, row1, col0, col1);

    public void Add(SpillArea area)
    {
        area.Index = all.Count;
        all.Add(area);
        byFormula[(area.Row, area.Col)] = area;
        byCells.Add(area);
    }

    public void Remove(SpillArea area)
    {
        var last = all[^1];
        all[area.Index] = last;
        last.Index = area.Index;
        all.RemoveAt(all.Count - 1);
        if (byFormula.TryGetValue((area.Row, area.Col), out var at) && ReferenceEquals(at, area)) byFormula.Remove((area.Row, area.Col));
        byCells.Remove(area);
    }

    public void Resize(SpillArea area, int rows, int cols)
    {
        byCells.Remove(area);
        area.Rows = rows;
        area.Cols = cols;
        byCells.Add(area);
    }

    /// <summary>Rows or columns have moved: each area is looked at once, moved by the caller, and goes when it says so.</summary>
    public void Move(Func<SpillArea, bool> stays)
    {
        var before = all.ToArray();
        all.Clear();
        byFormula.Clear();
        byCells = new SpanIndex<SpillArea>();
        foreach (var area in before) if (stays(area)) Add(area);
    }

    /// <summary>The area whose formula is in this cell.</summary>
    public SpillArea? AnchoredAt(int row, int col) => byFormula.GetValueOrDefault((row, col));

    /// <summary>The area the cell lies in.</summary>
    public SpillArea? At(int row, int col)
    {
        foreach (var area in byCells.Over(row, row, col, col)) return area;
        return null;
    }
}

/// <summary>The spans of one sort that lie over the same columns.</summary>
internal abstract class SpanGroup
{
    public int Col, LastCol, Sort, Index, Count;
    /// <summary>For the caller: one read a range over so many of these spans that they were not marked one by one.</summary>
    public bool AllRead;
}

/// <summary>
/// The spans of one worksheet, to be found by the cells they lie over. A formula this engine does not know, filled
/// down a long column, makes one for every row, and every empty cell and every range that is read asks which of them
/// it meets: going through all of them took 22 seconds for 100,000 rows (the check of a5d52ca1, 28 December 2026).
///
/// Spans over the same columns are kept together: formulas filled down make few such groups, and a search passes over
/// the groups beside it. In a group the rows are cut into blocks of five sizes, from 16 rows to the whole worksheet.
/// A span is kept in the smallest size that is as long as itself, so it lies in one block or in two; and a row lies in
/// one block of each size. A search over more blocks than there are spans of a size goes through those spans instead.
/// </summary>
internal sealed class SpanIndex<T> where T : CellSpan
{
    const int Levels = 5;
    static int Shift(int level) => 4 * (level + 1);

    sealed class Spans : SpanGroup
    {
        public readonly Level?[] Levels = new Level?[SpanIndex<T>.Levels];
    }

    sealed class Level
    {
        public readonly List<T> All = [];
        public readonly Dictionary<int, List<T>> Blocks = [];
        public int Lowest, Highest;
    }

    readonly Dictionary<(int Col, int LastCol, int Sort), Spans> byColumns = [];
    readonly List<Spans> groups = [];
    public int Count { get; private set; }
    /// <summary>What every search goes through before it looks at a span.</summary>
    public int GroupCount => groups.Count;
    public IEnumerable<SpanGroup> Groups => groups;

    public void Add(T span)
    {
        var key = (span.Col, span.LastCol, span.Sort);
        if (!byColumns.TryGetValue(key, out var group))
        {
            byColumns[key] = group = new Spans { Col = span.Col, LastCol = span.LastCol, Sort = span.Sort, Index = groups.Count };
            groups.Add(group);
        }
        int length = Math.Max(span.LastRow - span.Row, 0), n = 0;
        while (n < Levels - 1 && length >> Shift(n) != 0) n++;
        var level = group.Levels[n] ??= new Level();
        span.Group = group;
        span.Level = n;
        span.Block0 = span.Row >> Shift(n);
        span.Block1 = (span.Row + length) >> Shift(n);
        if (level.All.Count == 0) { level.Lowest = span.Block0; level.Highest = span.Block1; }
        else { level.Lowest = Math.Min(level.Lowest, span.Block0); level.Highest = Math.Max(level.Highest, span.Block1); }
        span.Place = level.All.Count;
        level.All.Add(span);
        span.Place0 = Put(level, span.Block0, span);
        span.Place1 = span.Block1 == span.Block0 ? span.Place0 : Put(level, span.Block1, span);
        group.Count++;
        Count++;
    }

    static int Put(Level level, int block, T span)
    {
        if (!level.Blocks.TryGetValue(block, out var list)) level.Blocks[block] = list = new List<T>(1);
        list.Add(span);
        return list.Count - 1;
    }

    public void Remove(T span)
    {
        var group = (Spans)span.Group!;
        var level = group.Levels[span.Level]!;
        var other = level.All[^1];
        level.All[span.Place] = other;
        other.Place = span.Place;
        level.All.RemoveAt(level.All.Count - 1);
        Take(level, span.Block0, span.Place0);
        if (span.Block1 != span.Block0) Take(level, span.Block1, span.Place1);
        span.Group = null;
        Count--;
        if (--group.Count != 0) return;
        byColumns.Remove((group.Col, group.LastCol, group.Sort));
        var last = groups[^1];
        groups[group.Index] = last;
        last.Index = group.Index;
        groups.RemoveAt(groups.Count - 1);
    }

    static void Take(Level level, int block, int place)
    {
        var list = level.Blocks[block];
        var last = list[^1];
        list[place] = last;
        if (last.Block0 == block) last.Place0 = place;
        if (last.Block1 == block) last.Place1 = place;
        list.RemoveAt(list.Count - 1);
        if (list.Count == 0) level.Blocks.Remove(block);
    }

    /// <summary>
    /// The spans that lie over at least one of these rows and one of these columns, each once, group by group. Nothing
    /// may be added or taken away while they are gone through.
    /// </summary>
    public Found Over(int row0, int row1, int col0, int col1) => new(this, row0, row1, col0, col1);

    public struct Found(SpanIndex<T> index, int row0, int row1, int col0, int col1)
    {
        int group = -1, number = Levels, block, last = -1, first, place;
        Level? level;
        List<T>? list;
        bool all;
        public T Current { get; private set; } = null!;
        public readonly Found GetEnumerator() => this;

        /// <summary>Goes on to the spans over other columns, or of another sort.</summary>
        public void LeaveGroup()
        {
            number = Levels;
            level = null;
            list = null;
        }

        public bool MoveNext()
        {
            while (true)
            {
                if (list != null)
                {
                    while (++place < list.Count)
                    {
                        var span = list[place];
                        if (span.Row > row1 || span.LastRow < row0) continue;
                        // One that lies in two of the blocks looked at was met in the first of them.
                        if (!all && block > first && span.Block0 != block) continue;
                        Current = span;
                        return true;
                    }
                    list = null;
                }
                if (level != null)
                {
                    while (++block <= last && !level.Blocks.TryGetValue(block, out list)) { }
                    place = -1;
                    if (list != null) continue;
                    level = null;
                }
                if (number >= Levels - 1)
                {
                    // The next group over these columns.
                    while (++group < index.groups.Count && (index.groups[group].Col > col1 || index.groups[group].LastCol < col0)) { }
                    if (group >= index.groups.Count) { group--; number = Levels; return false; }
                    number = -1;
                }
                if (index.groups[group].Levels[++number] is not { All.Count: > 0 } next) continue;
                first = Math.Max(row0 >> Shift(number), next.Lowest);
                last = Math.Min(row1 >> Shift(number), next.Highest);
                if (first > last) continue;
                all = next.All.Count <= last - first + 1;
                place = -1;
                if (all) list = next.All;
                else { level = next; block = first - 1; }
            }
        }
    }
}
