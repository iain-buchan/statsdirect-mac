#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StatsDirect.Formulas;

/// <summary>A formula column that reads something, and which of its references does so.</summary>
internal readonly record struct Dependent(Placement Placement, int Ref);

/// <summary>
/// Who reads one worksheet column. References with a few fixed rows, or rows that move with the formula, are listed
/// under the blocks of 256 rows they reach; the rest are in one list that every change in the column looks through.
/// </summary>
internal sealed class DependentsOfColumn
{
    public List<Dependent>?[] Blocks = new List<Dependent>?[4];
    public readonly List<Dependent> Wide = [];

    public List<Dependent> Block(int block)
    {
        if (block >= Blocks.Length) Array.Resize(ref Blocks, Math.Max(block + 1, Blocks.Length * 2));
        return Blocks[block] ??= new List<Dependent>(2);
    }
}

/// <summary>
/// Decides what has to be calculated and in which order.
///
/// A change is a run of rows in one column. From each run the calculator finds the formula columns that read it and
/// marks the rows concerned, a run at a time, so that a column of 100,000 formulas costs a handful of steps to mark,
/// not 100,000. Marked cells are then worked out in the order they were marked; a cell that reads cells still marked
/// waits on a stack while those are done first. Nothing recurses, so a chain a million cells long is safe.
/// </summary>
internal sealed partial class Calculator
{
    /// <summary>A reference to fixed rows is listed by block when it spans fewer than this many blocks.</summary>
    public const int FewBlocks = 8;
    /// <summary>A reference across this many columns or more is listed once for the worksheet.</summary>
    public const int ManyColumns = 64;
    const byte Dirty = (byte)CellFlags.Dirty, Waiting = (byte)CellFlags.Waiting;
    /// <summary>A result on hold that still shows the file's value: it is kept as the file had it, and not worked out.</summary>
    const byte FileValueOnHold = (byte)(CellFlags.Held | CellFlags.Saved);

    readonly record struct Run(Sheet Sheet, int Col, int Row0, int Row1);

    int ringMarks;
    /// <summary>While saved results are checked: arrays whose cells were recognised, or put in doubt, after other formulas may have read them.</summary>
    List<(Sheet Sheet, int Row, int Col, int Rows, int Cols)>? lateAreas;

    struct Frame
    {
        public Sheet Sheet;
        public int Row, Col;            // the cell, or the top left of the area
        public int Row1, Col1;          // the bottom right of the area
        public int NextRow, NextCol;    // where the search of the area goes on
        public bool IsArea;
        public bool ThroughFilledCell;  // an array formula that is being worked out because a cell it fills was asked for
    }

    readonly Workbook book;
    readonly EvalContext ctx;
    List<Run> runs = [], lastRuns = [];
    int propagated;
    Frame[] frames = new Frame[64];
    int depth;
    /// <summary>An array formula that has no room, and the range it wants.</summary>
    internal sealed class Wanting : CellSpan
    {
        public int Rows, Cols;
        public override int LastRow => Row + Rows - 1;
        public override int LastCol => Col + Cols - 1;
        /// <summary>The range is the one its result needs, not the rest of the sheet (a formula loaded with #SPILL! and not yet worked out here).</summary>
        public bool Sized;
        /// <summary>The size is one to rely on, worked out by checked functions from results that count (SettleDoubt).</summary>
        public bool Sure;
        /// <summary>A file names the range, and it is not the formula's to fill: the formula is not read, and nothing changes that (Workbook.SettleClaims).</summary>
        public bool Refused;
        public int Index;

        /// <summary>Whether the range holds the cell, the formula's own apart.</summary>
        public bool Holds(int row, int col) =>
            row >= Row && row - Row < Rows && col >= Col && col - Col < Cols && (row != Row || col != Col);
    }

    /// <summary>The array formulas that have no room, in no order, and the same by their cells. By rows: Sheet.Wanted.</summary>
    readonly List<Wanting> wanting = [];
    readonly Dictionary<(Sheet Sheet, int Row, int Col), Wanting> wantingAt = [];
    readonly List<Wanting> woken = [];
    /// <summary>How many of them have a range that is known: see <see cref="InWantedRange"/>.</summary>
    int sized;
    /// <summary>
    /// How many ranges hold empty cells that are no blanks to rely on: those that an array formula wants and cannot
    /// fill, and those that one without a result could fill (Doubts.cs). Nothing asks about a cell while there are none.
    /// </summary>
    internal int Rooms => sized + doubts.Count;
    Dictionary<(int Sheet, int Row, int Col), int>? spillTurns;
    bool verifying, calculating;
    /// <summary>
    /// How many more results this calculation may store before it is given up as one that would never end. Each way in
    /// which an array changes what others read has a limit of its own (spillTurns, doubtTurns, MostRounds); this is
    /// the last lock, and nothing known reaches it.
    /// </summary>
    long storesLeft;
    /// <summary>For tests: how many results a calculation may store for each formula before it is given up (storesLeft).</summary>
    internal int StoresForEach = 1000;
    /// <summary>The last lock was reached: every formula that still waits is not calculated.</summary>
    bool givingUp;
    const string NoEnd = "array formulas that change what one another read without end";
    /// <summary>The time that formulas given up in this calculation took, in milliseconds.</summary>
    long timeGiven;
    /// <summary>The least time any formula has, however many were given up before it.</summary>
    const int LeastTime = 10;
    /// <summary>The differences from the file that were found and not yet told (VerifySaved).</summary>
    List<Difference> differences = [];
    /// <summary>
    /// The comparison with the file's results has begun and has not run to its end: it was stopped. The next
    /// calculation finishes it before anything else, so that no result counts that differs from the file's, and
    /// nobody was told (the check of 9b1c951c, finding 7).
    /// </summary>
    bool comparing;

    public Calculator(Workbook book)
    {
        this.book = book;
        ctx = new EvalContext(book, this);
    }

    public IReadOnlyList<(Sheet Sheet, int Col, int Row0, int Row1)> LastRuns
    {
        get
        {
            var list = new List<(Sheet, int, int, int)>(lastRuns.Count);
            foreach (var run in lastRuns) list.Add((run.Sheet, run.Col, run.Row0, run.Row1));
            return list;
        }
    }

    internal RangeCache Cache => ctx.Cache;

    // ---- who reads what ----

    static DependentsOfColumn DependentsOf(Sheet sheet, int col)
    {
        if (col >= sheet.Dependents.Length) Array.Resize(ref sheet.Dependents, Math.Max(col + 1, sheet.Dependents.Length * 2));
        return sheet.Dependents[col] ??= new DependentsOfColumn();
    }

    /// <summary>Enters a formula column in the lists of the columns it reads. Called once, when the formula first appears in the column.</summary>
    public void Register(Placement p)
    {
        var refs = p.Definition.Refs;
        for (int i = 0; i < refs.Length; i++)
        {
            ref readonly var t = ref refs[i];
            var sheet = t.OnSheet ?? p.Sheet;
            if (!t.Columns(p.Col, out int c0, out int c1)) continue;
            if (c1 - c0 >= ManyColumns) { sheet.DependentsOfManyColumns.Add(new Dependent(p, i)); continue; }
            switch (p.Definition.Reach[i])
            {
                case RefReach.Fixed:
                    int b0 = Math.Min(t.Row0, t.Row1) >> Column.BlockShift, b1 = Math.Max(t.Row0, t.Row1) >> Column.BlockShift;
                    for (int c = c0; c <= c1; c++)
                        for (int b = b0; b <= b1; b++) DependentsOf(sheet, c).Block(b).Add(new Dependent(p, i));
                    break;
                case RefReach.Wide:
                    for (int c = c0; c <= c1; c++) DependentsOf(sheet, c).Wide.Add(new Dependent(p, i));
                    break;
            }
        }
    }

    /// <summary>A formula has been placed in one more row: enters its moving references under any block they newly reach.</summary>
    public void RowAdded(Placement p, int row)
    {
        var moving = p.Definition.MovingRefs;
        if (moving.Length == 0) return;
        if (p.EnteredFrom == null)
        {
            p.EnteredFrom = new int[moving.Length];
            p.EnteredTo = new int[moving.Length];
            Array.Fill(p.EnteredFrom, int.MaxValue);
            Array.Fill(p.EnteredTo, -1);
        }
        var refs = p.Definition.Refs;
        for (int m = 0; m < moving.Length; m++)
        {
            ref readonly var t = ref refs[moving[m]];
            int top = row + Math.Min(t.Row0, t.Row1), bottom = row + Math.Max(t.Row0, t.Row1);
            if (bottom < 0 || top >= Sheet.MaxRows) continue;
            int b0 = Math.Max(top, 0) >> Column.BlockShift, b1 = Math.Min(bottom, Sheet.MaxRows - 1) >> Column.BlockShift;
            int from = p.EnteredFrom[m], to = p.EnteredTo![m];
            if (b0 >= from && b1 <= to) continue;
            if (to < 0) { Enter(p, moving[m], b0, b1); p.EnteredFrom[m] = b0; p.EnteredTo[m] = b1; continue; }
            // Keep one unbroken stretch of blocks, so that a later row between two stretches is never missed.
            if (b0 < from) { Enter(p, moving[m], b0, from - 1); p.EnteredFrom[m] = b0; }
            if (b1 > to) { Enter(p, moving[m], to + 1, b1); p.EnteredTo[m] = b1; }
        }
    }

    static void Enter(Placement p, int reference, int b0, int b1)
    {
        ref readonly var t = ref p.Definition.Refs[reference];
        if (!t.Columns(p.Col, out int c0, out int c1) || c1 - c0 >= ManyColumns) return;
        var sheet = t.OnSheet ?? p.Sheet;
        for (int c = c0; c <= c1; c++)
        {
            var dependents = DependentsOf(sheet, c);
            for (int b = b0; b <= b1; b++) dependents.Block(b).Add(new Dependent(p, reference));
        }
    }

    // ---- marking ----

    public void CellChanged(Sheet sheet, int row, int col) => AddRun(sheet, col, row, row);

    /// <summary>
    /// Something has changed and the results have not been worked out again, or the last calculation broke off before
    /// its end. A change marks the results that depend on it only when the calculation starts, so until one has run
    /// to its end no result counts as the result of what the workbook holds now (Sheet.IsUsable).
    /// </summary>
    internal bool Pending => runs.Count != 0 || book.SubtotalsStale;

    /// <summary>
    /// Cells whose saved number agreed with the number worked out here without being the same number, with both. The
    /// cell holds the one worked out here (Verify). The file's is kept for one purpose: a formula that reads such a
    /// cell was saved with a result that rests on the file's number, and the second look at that result
    /// (WithinRounding) moves the cell towards the file's number to see whether the result follows evenly. Forgotten
    /// when rows, columns or worksheets move; an entry counts only while the cell still holds that number.
    /// </summary>
    internal Dictionary<(Sheet Sheet, int Row, int Col), (double File, double Local)>? Rounded;

    /// <summary>A cell's number as the second look reads it: moved towards the file's number, or away from it, by the share of the look.</summary>
    internal double TowardsFile(EvalContext ctx, Sheet sheet, int row, int col, double x)
    {
        if (!Rounded!.TryGetValue((sheet, row, col), out var was) || was.Local != x) return x;
        bool up = ctx.NudgePattern switch { 0 => true, 1 => false, 2 => (ctx.NudgeStep & 1) == 0, _ => (ctx.NudgeStep & 1) != 0 };
        ctx.NudgeStep++;
        double by = ctx.Nudge / book.StepAllowance * (was.File - x);
        return up ? x + by : x - by;
    }

    public void MarkCell(Placement p, int row)
    {
        if (p.Sheet.Columns[p.Col]!.SetDirty(row)) AddRun(p.Sheet, p.Col, row, row);
    }

    void AddRun(Sheet sheet, int col, int row0, int row1)
    {
        int n = runs.Count;
        if (n > propagated)
        {
            var last = runs[n - 1];
            if (last.Col == col && last.Row1 + 1 == row0 && ReferenceEquals(last.Sheet, sheet)) runs[n - 1] = last with { Row1 = row1 };
            else runs.Add(new Run(sheet, col, row0, row1));
        }
        else runs.Add(new Run(sheet, col, row0, row1));
        if (sheet.Spills.Count > 0) MarkSpillsAnchoredIn(sheet, col, row0, row1);
    }

    /// <summary>When an array formula is marked, the cells it fills are marked with it, and so is whatever reads them.</summary>
    void MarkSpillsAnchoredIn(Sheet sheet, int col, int row0, int row1)
    {
        foreach (var area in sheet.Spills.Over(row0, row1, col, col))
        {
            if (area.Col != col || area.Row < row0) continue;
            if (!sheet.Columns[col]!.IsDirty(area.Row)) continue;
            for (int j = 0; j < area.Cols; j++)
            {
                var column = sheet.Columns[area.Col + j]!;
                int first = area.Row + (j == 0 ? 1 : 0), last = area.Row + area.Rows - 1;
                if (first > last) continue;
                for (int r = first; r <= last; r++) column.SetDirty(r);
                runs.Add(new Run(sheet, area.Col + j, first, last));
            }
        }
    }

    /// <summary>Cells of a column have changed in a way no single write says: whatever reads them is worked out again.</summary>
    internal void RowsChanged(Sheet sheet, int col, int row0, int row1) => AddRun(sheet, col, row0, row1);

    /// <summary>
    /// Rows or columns are about to go through the cells that these dynamic arrays fill. The cells are emptied first,
    /// so that nothing moves with the lines that no formula gives. Nothing waits to be calculated before or after: who
    /// read the cells is told once they have moved (Workbook.FillAgain).
    /// </summary>
    internal void EmptyForLines(Sheet sheet, List<SpillArea> areas)
    {
        if (runs.Count != 0) throw new InvalidOperationException("Rows and columns move only when nothing waits to be calculated.");
        foreach (var area in areas) ClearSpill(sheet, area);
        runs.Clear();
    }

    /// <summary>
    /// Rows or columns of a worksheet have moved, and every formula has been seated anew. What the calculator kept
    /// by position no longer holds. An array formula that had no room moves with its rows and columns; where the
    /// room it wanted has changed, it is tried again.
    /// </summary>
    internal void LinesMoved(Sheet sheet, bool rows, bool insert, int at, int count)
    {
        if (runs.Count != 0) throw new InvalidOperationException("Rows and columns move only when nothing waits to be calculated.");
        lastRuns.Clear();
        Rounded = null;
        spillTurns?.Clear();
        ctx.Cache.Forget();
        MoveWithoutPattern(sheet, rows, insert, at, count);
        var waited = wanting.ToArray();
        foreach (var b in waited) b.Sheet.Wanted = null;
        wanting.Clear();
        wantingAt.Clear();
        sized = 0;
        foreach (var b in waited)
        {
            if (!ReferenceEquals(b.Sheet, sheet)) { AddWanting(b); continue; }
            int first = rows ? b.Row : b.Col;
            long size = rows ? b.Rows : b.Cols;
            if (first >= at + (insert ? 0 : count))
            {
                // It moves with everything it wanted.
                int now = insert ? first + count : first - count;
                if (rows) b.Row = now; else b.Col = now;
                if (!b.Sized) (b.Rows, b.Cols) = (Sheet.MaxRows - b.Row, Sheet.MaxColumns - b.Col);
                AddWanting(b);
                continue;
            }
            if (first + size <= at) { AddWanting(b); continue; }
            if (b.Refused && first < at)
            {
                // The range a file names is the formula's for good: it is as much longer or shorter as the lines inside it.
                long length = insert ? size + count : size - (Math.Min(first + size, at + (long)count) - at);
                if (rows) b.Rows = (int)Math.Min(length, Sheet.MaxRows - b.Row); else b.Cols = (int)Math.Min(length, Sheet.MaxColumns - b.Col);
                AddWanting(b);
                continue;
            }
            if (b.Sized)
            {
                // The range it wanted is cut or gone: what read a cell of it is worked out again, wherever that cell is now.
                long reach = size + count + Math.Max(0, first - at);
                int from = Math.Min(first, at);
                if (rows) SpreadRoom(sheet, from, b.Col, (int)Math.Min(reach, Sheet.MaxRows - from), b.Cols, whole: true);
                else SpreadRoom(sheet, b.Row, from, b.Rows, (int)Math.Min(reach, Sheet.MaxColumns - from), whole: true);
            }
            if (first >= at) continue;
            var column = sheet.ColOrNull(b.Col);
            if (column == null || b.Row >= column.Capacity || !column.HasFormula(b.Row)) continue;
            if (KeepsUnknownSize(b, column)) { AddWanting(b); continue; }
            var p = book.Formulas.Definition(column.Formulas![b.Row] - 1).FindPlacement(sheet, b.Col);
            if (p != null) MarkCell(p, b.Row);
        }
        RemakeDoubts(null);
    }

    /// <summary>
    /// A worksheet has been renamed, added or removed, and every formula has been seated anew. Nothing has moved
    /// within a worksheet, so an array formula without room waits where it did; one on a worksheet that has gone
    /// waits no longer.
    /// </summary>
    internal void SheetsChanged(Sheet? gone)
    {
        if (runs.Count != 0) throw new InvalidOperationException("Worksheets change only when nothing waits to be calculated.");
        lastRuns.Clear();
        Rounded = null;
        spillTurns?.Clear();
        ctx.Cache.Forget();
        RemakeDoubts(gone);
        if (gone == null) return;
        foreach (var f in withoutPattern) causeGone |= f.Cause && ReferenceEquals(f.Sheet, gone);
        withoutPattern.RemoveAll(f => ReferenceEquals(f.Sheet, gone));
        for (int i = wanting.Count - 1; i >= 0; i--)
            if (ReferenceEquals(wanting[i].Sheet, gone)) DropWanting(wanting[i]);
    }

    internal void MarkRows(Placement p, int lo, int hi)
    {
        var rows = p.Rows;
        if (rows.Count == 0) return;
        if (p.AllDirty) return;
        bool whole = lo <= rows.First && hi >= rows.Last;
        var column = p.Sheet.Columns[p.Col]!;
        var flags = column.Flags!;
        var counts = column.DirtyInBlock!;
        for (int i = rows.FirstEndingAtOrAfter(lo); i < rows.Count && rows.Start(i) <= hi; i++)
        {
            int from = Math.Max(rows.Start(i), lo), to = Math.Min(rows.End(i), hi), start = -1;
            for (int r = from; r <= to; r++)
            {
                if ((flags[r] & Dirty) != 0)
                {
                    if (start >= 0) { AddRun(p.Sheet, p.Col, start, r - 1); start = -1; }
                    // Every row of the block is marked: a running total marks the same rows again for every cell above them.
                    if ((r & Column.BlockMask) == 0 && counts[r >> Column.BlockShift] > Column.BlockMask) r |= Column.BlockMask;
                    continue;
                }
                flags[r] |= Dirty;
                counts[r >> Column.BlockShift]++;
                column.DirtyCount++;
                if (start < 0) start = r;
            }
            if (start >= 0) AddRun(p.Sheet, p.Col, start, to);
        }
        if (whole) p.AllDirty = true;
    }

    /// <summary>From every run not yet looked at, marks the formulas that read it; their runs are looked at in turn.</summary>
    void Propagate()
    {
        bool more;
        do
        {
            while (propagated < runs.Count)
            {
                var run = runs[propagated++];
                Spread(run.Sheet, run.Col, run.Row0, run.Row1);
                if (wanting.Count > 0) WakeWanting(run);
                if (doubts.Count > 0) DoubtsTouched(run);
            }
            more = staleDoubts != 0 && RefreshDoubts();
            if (loose.Count != 0) more |= LookAgain();
        }
        while (more);
    }

    void Spread(Sheet sheet, int col, int row0, int row1)
    {
        SpreadColumn(sheet, col, row0, row1);
        var many = sheet.DependentsOfManyColumns;
        for (int i = 0; i < many.Count; i++) Reach(many[i], col, row0, row1);
    }

    /// <summary>Marks the formulas that read these cells through a reference to few columns.</summary>
    void SpreadColumn(Sheet sheet, int col, int row0, int row1)
    {
        if (col >= sheet.Dependents.Length || sheet.Dependents[col] is not { } dependents) return;
        var blocks = dependents.Blocks;
        int lastBlock = Math.Min(row1 >> Column.BlockShift, blocks.Length - 1);
        for (int b = row0 >> Column.BlockShift; b <= lastBlock; b++)
        {
            var list = blocks[b];
            if (list == null) continue;
            int from = Math.Max(row0, b << Column.BlockShift), to = Math.Min(row1, (b << Column.BlockShift) | Column.BlockMask);
            for (int i = 0; i < list.Count; i++) Reach(list[i], col, from, to);
        }
        var wide = dependents.Wide;
        for (int i = 0; i < wide.Count; i++) Reach(wide[i], col, row0, row1);
    }

    void Reach(Dependent dependent, int col, int row0, int row1)
    {
        var p = dependent.Placement;
        if (p.Definition.Refs[dependent.Ref].DependentRows(p.Col, col, row0, row1, out int lo, out int hi)) MarkRows(p, lo, hi);
    }

    /// <summary>Everything is to be worked out again, as in a workbook just typed in.</summary>
    public void MarkEverything()
    {
        ForgetDoubts();
        MarkAll();
    }

    void MarkAll()
    {
        foreach (var definition in book.Formulas.All)
            foreach (var p in definition.Placements) MarkRows(p, 0, Sheet.MaxRows - 1);
    }

    // ---- formulas coming and going ----

    public void FormulaRemoved(Sheet sheet, Column column, int row, int col)
    {
        var definition = book.Formulas.Definition(column.Formulas![row] - 1);
        definition.FindPlacement(sheet, col)?.Rows.Remove(row);
        column.Formulas[row] = 0;
        column.FormulaCount--;
        book.Formulas.CellCount--;
        var area = sheet.Spills.Count == 0 ? null : sheet.SpillAnchoredAt(row, col);
        if (area != null) ClearSpill(sheet, area);
        if (TakeWanting(sheet, row, col) is { Sized: true } b) SpreadRoom(sheet, row, col, b.Rows, b.Cols);
        RemoveDoubtAt(sheet, row, col);
    }

    /// <summary>
    /// Whether the cell lies in the range that an array formula wants and cannot fill. While such a cell is empty it
    /// is not a blank like others: a result belongs there, and nothing here can say which. Whatever reads it is for
    /// viewing only until the array has its room or its formula is gone. What stands in the array's way is typed
    /// data as before. (InRoom asks this and about the arrays that have no result at all.)
    /// </summary>
    bool InWantedRange(Sheet sheet, int row, int col, EvalContext? reader)
    {
        SpansLookedAt += sheet.Wanted!.GroupCount;
        foreach (var b in sheet.Wanted.Over(row, row, col, col))
        {
            SpansLookedAt++;
            if (b.Sized && b.Holds(row, col) && !IsReader(reader, b)) return true;
        }
        return false;
    }

    /// <summary>Whether a range holds an empty cell that an array formula without room wants (InWantedRange).</summary>
    bool WantedRangeIn(in RangeArea area, EvalContext reader)
    {
        int full = 0;
        SpansLookedAt += area.Sheet.Wanted!.GroupCount;
        foreach (var b in area.Sheet.Wanted.Over(area.Row0, area.Row1, area.Col0, area.Col1))
        {
            SpansLookedAt++;
            if (!b.Sized || IsReader(reader, b)) continue;
            if (++full == 64 && !HoldsBlank(area)) return false;
            int c0 = Math.Max(area.Col0, b.Col), c1 = Math.Min(area.Col1, b.Col + b.Cols - 1);
            for (int c = c0; c <= c1; c++)
            {
                int r0 = Math.Max(area.Row0, b.Row + (c == b.Col ? 1 : 0)), r1 = Math.Min(area.Row1, b.Row + b.Rows - 1);
                if (r0 > r1) continue;
                var column = area.Sheet.ColOrNull(c);
                if (column == null || r1 >= column.Capacity) return true;
                for (int r = r0; r <= r1; r++)
                {
                    int empty = column.Kinds.AsSpan(r, r1 - r + 1).IndexOf((byte)0);
                    if (empty < 0) break;
                    r += empty;
                    if (!column.HasFormula(r)) return true;
                }
            }
        }
        return false;
    }

    void AddWanting(Wanting b)
    {
        b.Index = wanting.Count;
        wanting.Add(b);
        wantingAt[(b.Sheet, b.Row, b.Col)] = b;
        (b.Sheet.Wanted ??= new SpanIndex<Wanting>()).Add(b);
        if (b.Sized) sized++;
    }

    void DropWanting(Wanting b)
    {
        var last = wanting[^1];
        wanting[b.Index] = last;
        last.Index = b.Index;
        wanting.RemoveAt(wanting.Count - 1);
        wantingAt.Remove((b.Sheet, b.Row, b.Col));
        b.Sheet.Wanted!.Remove(b);
        if (b.Sheet.Wanted.Count == 0) b.Sheet.Wanted = null;
        if (b.Sized) sized--;
    }

    /// <summary>What the formula of this cell waited for, if it did, taken off the list. Nobody is told: that is SettleWanting's to do.</summary>
    Wanting? TakeWanting(Sheet sheet, int row, int col)
    {
        if (wanting.Count == 0 || !wantingAt.TryGetValue((sheet, row, col), out var b)) return null;
        DropWanting(b);
        return b;
    }

    /// <summary>
    /// Brings the list of arrays without room in line with a result just stored: the formula wanted one range before
    /// and wants another now (of no rows: it wants none). The empty cells of a wanted range are no blanks to rely on
    /// (InRoom), so when the range changes, whatever reads a cell of the one or the other is worked out again.
    ///
    /// Two rules keep this from going round for ever. A formula that wants the range it wanted before tells nobody:
    /// one that reads a cell of its own range (=SORT(B5:B9) in B1), or two that stand in each other's, would mark
    /// themselves or each other each time they were worked out. And the readers are told last, when the formula's own
    /// result is written, because it may be one of them and is then worked out once more. (The check of the array
    /// repair, 1 and 4, 28 December 2026.)
    /// </summary>
    void SettleWanting(Sheet sheet, int row, int col, Wanting? before, int rows, int cols, bool sure, bool refused = false)
    {
        if (before != null && (before.Refused || (before.Sized && before.Rows == rows && before.Cols == cols)))
        {
            before.Sure = sure;
            AddWanting(before);
            return;
        }
        if (before is { Sized: false }) before = null;
        if (before == null && rows == 0) return;
        shapesChanged = true;
        if (before != null) SpreadRoom(sheet, row, col, before.Rows, before.Cols);
        if (rows != 0) SpreadRoom(sheet, row, col, rows, cols);
        Propagate();
        // Entered in the list only now, so that its own readers do not wake it.
        if (rows != 0) AddWanting(new Wanting { Sheet = sheet, Row = row, Col = col, Rows = rows, Cols = cols, Sized = true, Sure = sure, Refused = refused });
    }

    /// <summary>
    /// How large the refused range of a formula is now, and its size when it was entered where nothing is known: rows
    /// and columns put into it or taken out of it since have made it larger or smaller (LinesMoved).
    /// </summary>
    internal (int Rows, int Cols) RefusedSize(Sheet sheet, int row0, int row1, int col, FormulaDefinition definition)
    {
        int rows = 0, cols = 0;
        for (int r = row0; r <= row1; r++)
            if (wantingAt.TryGetValue((sheet, r, col), out var b) && b.Refused) { rows = Math.Max(rows, b.Rows); cols = Math.Max(cols, b.Cols); }
        return rows == 0 ? (definition.FixedRows, definition.FixedCols) : (rows, cols);
    }

    /// <summary>
    /// A formula that is not read, and the range a file names for it that is not its to fill (Workbook.SettleClaims).
    /// What the range holds is for viewing only, and its empty cells are no blanks to rely on: a result of the
    /// formula's may belong there.
    /// </summary>
    internal void RangeRefused(Sheet sheet, int row, int col, int rows, int cols)
    {
        TakeWanting(sheet, row, col);
        AddWanting(new Wanting { Sheet = sheet, Row = row, Col = col, Rows = rows, Cols = cols, Sized = true, Refused = true });
    }

    /// <summary>Marks whatever reads a cell of the range an array formula wants (its own cell apart, unless the whole range is meant).</summary>
    void SpreadRoom(Sheet sheet, int row, int col, int rows, int cols, bool whole = false)
    {
        int last = Math.Min(row + rows, Sheet.MaxRows) - 1;
        for (int j = 0; j < cols && col + j < Sheet.MaxColumns; j++)
        {
            int first = row + (j == 0 && !whole ? 1 : 0);
            if (first <= last) Spread(sheet, col + j, first, last);
        }
    }

    /// <summary>
    /// A formula loaded with #SPILL! as its saved result. How large its array is will be known only when it has been
    /// worked out here, so until then anything that changes below or to the right of it wakes it.
    /// </summary>
    public void SavedWithoutRoom(Sheet sheet, int row, int col)
    {
        TakeWanting(sheet, row, col);
        AddWanting(new Wanting { Sheet = sheet, Row = row, Col = col, Rows = Sheet.MaxRows - row, Cols = Sheet.MaxColumns - col });
    }

    /// <summary>
    /// Something is entered into a cell that an array formula fills: the formula is worked out again, with that in its way.
    /// A dynamic one on hold is not, for it shows the file's results; without this cell it no longer can, and keeps its own
    /// alone. (The page lets nobody type there, but the value may be older than the hold: it was typed after a release, and
    /// the workbook, recovered since, has its holds back.)
    /// </summary>
    public void SpillMemberOverwritten(Sheet sheet, int row, int col)
    {
        var area = sheet.SpillAt(row, col);
        if (area == null) return;
        var column = sheet.Columns[area.Col]!;
        if (!column.HasFormula(area.Row)) return;
        var definition = book.Formulas.Definition(column.Formulas![area.Row] - 1);
        if (!book.Loading && definition.Kind == FormulaKind.Dynamic && (column.Flags![area.Row] & FileValueOnHold) == FileValueOnHold)
        {
            ClearSpill(sheet, area);
            return;
        }
        var p = definition.FindPlacement(sheet, area.Col);
        if (p != null) MarkCell(p, area.Row);
    }

    /// <summary>The cells of a saved array formula, as a file gives them: the values are already in the cells.</summary>
    public void LoadSpill(Sheet sheet, int row, int col, int rows, int cols)
    {
        if (rows * (long)cols <= 1) return;
        var area = new SpillArea { Sheet = sheet, Row = row, Col = col, Rows = rows, Cols = cols, FromFile = true };
        sheet.Spills.Add(area);
        // Recognised as an array only when its formula was checked (Verify), it may lie in reach of an array formula of unknown size.
        if (sheet.Rooms != null && IsDynamic(area) && RoomOver(sheet, row, col, rows, cols) is { } room) SetReachedBy(area, room, tell: false);
        for (int j = 0; j < cols; j++)
        {
            var column = sheet.Col(col + j);
            column.Ensure(row + rows);
            column.EnsureFlags();
            for (int i = j == 0 ? 1 : 0; i < rows; i++) column.SetState(row + i, CellFlags.Spilled | CellFlags.Saved | CellFlags.Unchecked);
        }
        sheet.Extend(row + rows - 1);
        // A formula that came without a result waits to be worked out, and was marked before its range was known: the cells
        // of the range wait with it, and so does whatever reads one of them.
        if (sheet.Columns[col]!.IsDirty(row)) MarkSpillsAnchoredIn(sheet, col, row, row);
    }

    /// <summary>
    /// An edit has made cells a formula's own without changing what they hold (a formula that is not read, entered
    /// with a range): what they hold is for viewing only from now on, so whatever read them is worked out again
    /// (the second review of 19080dc2, finding 9).
    /// </summary>
    internal void RangeTaken(Sheet sheet, int row, int col, int rows, int cols)
    {
        if (rows * (long)cols <= 1) return;
        long clock = ++book.Clock;
        for (int j = 0; j < cols; j++)
        {
            int first = j == 0 ? 1 : 0;
            if (first >= rows) continue;
            sheet.Col(col + j).TouchRows(row + first, row + rows - 1, clock);
            AddRun(sheet, col + j, row + first, row + rows - 1);
        }
    }

    // ---- calculating ----

    public int Recalculate()
    {
        if (calculating) throw new InvalidOperationException("A calculation is already running.");
        return comparing ? Compare() : Calculate();
    }

    int Calculate()
    {
        calculating = true;
        // A stop asked for while no calculation ran is not meant for this one.
        book.StopAsked = false;
        patterns.Patterns.Clear();
        ExcelPattern.Now = patterns;
        ctx.Seed = (ulong)Random.Shared.NextInt64(long.MinValue, long.MaxValue);
        timeGiven = 0;
        ctx.TimeLimit = book.FormulaTimeLimit;
        ctx.Moment = book.Today ?? DateTime.Now;
        givingUp = false;
        try
        {
            if (propagated == 0 && runs.Count > 32) JoinRuns();
            foreach (var definition in book.Formulas.Volatiles)
                foreach (var p in definition.Placements) MarkRows(p, 0, Sheet.MaxRows - 1);
            if (book.SubtotalsStale)
            {
                // Rows were hidden or shown, or the engine no longer knows which are: SUBTOTAL and AGGREGATE answer anew.
                book.SubtotalsStale = false;
                foreach (var definition in book.Formulas.Subtotals)
                    foreach (var p in definition.Placements) MarkRows(p, 0, Sheet.MaxRows - 1);
            }
            opening = true;
            lost = false;
            rederived = 0;
            ReleaseFixedDoubts();
            Propagate();
            PatternsAgain();
            opening = false;
            // Whatever changed before this point, the formulas that make references as they go are marked already.
            shapesChanged = false;
            spillTurns?.Clear();
            doubtTurns?.Clear();
            storesLeft = StoresForEach * (book.Formulas.CellCount + 1000);
            int count = Reopened();
            for (int i = 0; ; i++)
            {
                if (i >= runs.Count)
                {
                    // The cells that arrays fill, or the cells in doubt beside an array formula, changed while this
                    // calculation ran. A formula that makes its references as it is worked out (INDIRECT, OFFSET) was
                    // not marked by that, for nothing says which cells it reads: such formulas are worked out once
                    // more, until nothing changes (Codex's review of 19080dc2, finding 4; the second review, 1).
                    // Two arrays that want the same cells are looked for in the same place, when all of them are written,
                    // and an array that is for viewing only from now on, or no longer, has such readers too. The cells
                    // that were kept for an array (Holders.cs) are kept until no doubt is worked out again: beside one it
                    // may have filled none of them yet.
                    bool more = SettleContests(), marked = false;
                    if (Rederive())
                    {
                        more = marked = true;
                        shapesChanged = false;
                        count += Reopened();
                    }
                    else if (kept.Count != 0) more |= LetGo();
                    if ((shapesChanged || more && !marked) && book.Formulas.RunTimeReaders.Count != 0)
                    {
                        shapesChanged = false;
                        more = true;
                        MarkRunTimeReaders();
                    }
                    if (!more) break;
                    Propagate();
                    if (i >= runs.Count) break;
                }
                var run = runs[i];
                var column = run.Sheet.ColOrNull(run.Col);
                if (column == null || column.DirtyCount == 0) continue;
                for (int row = column.NextDirty(run.Row0, run.Row1); row >= 0; row = column.NextDirty(row + 1, run.Row1))
                    count += Evaluate(run.Sheet, row, run.Col);
            }
            (runs, lastRuns) = (lastRuns, runs);
            runs.Clear();
            propagated = 0;
            // The record of what was calculated names every cell once: a cell that an array fills is marked with its
            // formula and again when the array is written, and was listed twice.
            if (lastRuns.Count > 1) Join(lastRuns);
            return count;
        }
        catch
        {
            // The cells that were being worked out stop waiting for one another. They stay marked, and so does whatever
            // was not reached: nothing counts as calculated until a calculation has run to its end (Pending).
            for (int i = 0; i < depth; i++)
            {
                if (frames[i].IsArea) continue;
                var flags = frames[i].Sheet.ColOrNull(frames[i].Col)?.Flags;
                if (flags != null && frames[i].Row < flags.Length) flags[frames[i].Row] &= unchecked((byte)~Waiting);
            }
            depth = 0;
            throw;
        }
        finally { calculating = false; opening = false; reopened.Clear(); ExcelPattern.Now = null; EvalContext.Now = null; ForgetViews(); ctx.ForgetChoices(); }
    }

    /// <summary>
    /// An array formula whose doubt was lifted is worked out before the formulas that read the cells beside it: they then find
    /// its doubt as it is now, and are not worked out twice (DoubtsTouched).
    /// </summary>
    int Reopened()
    {
        int count = 0;
        for (int i = 0; i < reopened.Count; i++)
        {
            var (sheet, row, col) = reopened[i];
            var column = sheet.ColOrNull(col);
            if (column != null && row < column.Capacity && column.IsDirty(row)) count += Evaluate(sheet, row, col);
        }
        reopened.Clear();
        return count;
    }

    /// <summary>The patterns whose search was given up in the calculation under way.</summary>
    readonly ExcelPattern.GivenUp patterns = new();
    /// <summary>The formulas that are not calculated for that reason: their own text took too long (Cause), or another's before it.</summary>
    readonly List<(Sheet Sheet, int Row, int Col, bool Cause)> withoutPattern = [];
    /// <summary>One whose own text took too long has gone with its row, column or worksheet.</summary>
    bool causeGone;

    /// <summary>
    /// A formula that was not worked out only because its pattern had been given up on another text is worked out
    /// again once the formula with that text has changed or gone. Nothing else would tell it: it does not read that
    /// text (the check of 9b1c951c, finding 6). While that formula stands as it was there is nothing to try.
    /// </summary>
    void PatternsAgain()
    {
        if (withoutPattern.Count == 0) { causeGone = false; return; }
        bool again = causeGone;
        foreach (var (sheet, row, col, cause) in withoutPattern) again |= cause && !Stands(sheet, row, col);
        if (again)
            foreach (var (sheet, row, col, cause) in withoutPattern)
                if (!cause && Stands(sheet, row, col) && PlacementAt(sheet, row, col) is { } p) MarkCell(p, row);
        withoutPattern.RemoveAll(f => again || !Stands(f.Sheet, f.Row, f.Col));
        causeGone = false;
        if (again) Propagate();

        static bool Stands(Sheet sheet, int row, int col) =>
            sheet.ColOrNull(col) is { } column && row < column.Capacity && column.HasFormula(row) && !column.IsDirty(row);
    }

    Placement? PlacementAt(Sheet sheet, int row, int col) =>
        sheet.ColOrNull(col) is { } column && row < column.Capacity && column.HasFormula(row)
            ? book.Formulas.Definition(column.Formulas![row] - 1).FindPlacement(sheet, col) : null;

    /// <summary>Rows or columns have moved: the list of those formulas moves with them.</summary>
    void MoveWithoutPattern(Sheet sheet, bool rows, bool insert, int at, int count)
    {
        for (int i = withoutPattern.Count - 1; i >= 0; i--)
        {
            var f = withoutPattern[i];
            int line = rows ? f.Row : f.Col;
            if (!ReferenceEquals(f.Sheet, sheet) || line < at) continue;
            if (!insert && line < at + count) { causeGone |= f.Cause; withoutPattern.RemoveAt(i); continue; }
            line += insert ? count : -count;
            withoutPattern[i] = rows ? f with { Row = line } : f with { Col = line };
        }
    }

    /// <summary>
    /// A formula ran into the time limit. Formulas given up in one calculation have twice the workbook's limit
    /// between them, each half of what is left: forty of them would otherwise take forty times the limit, at opening
    /// and whenever a row is put in (the check of 9b1c951c, finding 4). A formula that comes after them and is done in
    /// the time it has is worked out like any other.
    /// </summary>
    void ShareTime()
    {
        timeGiven += ctx.TimeLimit;
        ctx.TimeLimit = (int)Math.Max(Math.Min(LeastTime, book.FormulaTimeLimit), book.FormulaTimeLimit - timeGiven / 2);
    }

    /// <summary>
    /// Cells marked one at a time, row by row across several columns, leave one run for every cell. Sorted and joined
    /// they are a handful: less to go through, and far less to keep as the record of what was calculated.
    /// </summary>
    void JoinRuns() => Join(runs);

    /// <summary>Sorts the runs by sheet, column and row, and makes one of those that overlap or follow on in a column.</summary>
    static void Join(List<Run> runs)
    {
        runs.Sort(static (a, b) =>
            a.Sheet.Index != b.Sheet.Index ? a.Sheet.Index.CompareTo(b.Sheet.Index) : a.Col != b.Col ? a.Col.CompareTo(b.Col) : a.Row0.CompareTo(b.Row0));
        int n = 0;
        for (int i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            if (n > 0 && runs[n - 1].Col == run.Col && run.Row0 <= runs[n - 1].Row1 + 1 && ReferenceEquals(runs[n - 1].Sheet, run.Sheet))
                runs[n - 1] = runs[n - 1] with { Row1 = Math.Max(runs[n - 1].Row1, run.Row1) };
            else runs[n++] = run;
        }
        runs.RemoveRange(n, runs.Count - n);
        if (runs.Capacity > 4 * n + 64) runs.TrimExcess();
    }

    // The session opens at today's date and with a fresh stream of random numbers. Those
    // results and the cells that use them are for viewing only. A change in such a value
    // is expected. OFFSET and INDIRECT also recalculate, but their answers must be compared.
    internal IReadOnlyList<Difference> CheckOpening()
    {
        if (book.Formulas.Volatiles.Count == 0) return VerifySaved();
        ctx.Refreshing = true;
        try { return VerifySaved(); }
        finally { ctx.Refreshing = false; ctx.Refreshed = null; }
    }

    public IReadOnlyList<Difference> VerifySaved()
    {
        if (calculating) throw new InvalidOperationException("A calculation is already running.");
        if (!comparing) book.ConfirmedAsRounding = 0;
        Compare();
        var found = differences;
        differences = [];
        return found;
    }

    /// <summary>Works out every formula that still shows the file's result, and compares the two (Verify); works out again what is for viewing only. Stopped, it is taken up again at the next calculation.</summary>
    int Compare()
    {
        comparing = true;
        // Also those that were worked out since the file was read and are for viewing only: from the file's results, perhaps, which
        // nothing had confirmed then. Two of them that read each other's cells would otherwise keep each other so.
        const byte unconfirmed = (byte)CellFlags.Unchecked, mask = (byte)(CellFlags.Unchecked | CellFlags.Held);
        foreach (var definition in book.Formulas.All)
            foreach (var p in definition.Placements)
            {
                var column = p.Sheet.Columns[p.Col]!;
                var flags = column.Flags!;
                for (int i = 0; i < p.Rows.Count; i++)
                    for (int r = p.Rows.Start(i); r <= p.Rows.End(i); r++)
                        if ((flags[r] & mask) == unconfirmed && column.SetDirty(r)) AddRun(p.Sheet, p.Col, r, r);
            }
        verifying = true;
        lateAreas ??= [];
        try
        {
            int count = Calculate();
            if (lateAreas.Count > 0)
            {
                // The file did not say which cells its array formulas fill, so some were recognised only when their
                // formula was checked, and a formula that reads one of those cells may have been checked before that,
                // as if the cell held typed data. Whatever reads them is looked at once more.
                foreach (var a in lateAreas)
                    for (int j = 0; j < a.Cols; j++)
                    {
                        int first = a.Row + (j == 0 ? 1 : 0), last = a.Row + a.Rows - 1;
                        if (first <= last) runs.Add(new Run(a.Sheet, a.Col + j, first, last));
                    }
                lateAreas.Clear();
                count += Calculate();
            }
            comparing = false;
            lateAreas = null;
            return count;
        }
        finally { verifying = false; }
    }

    public void ReleaseHolds()
    {
        foreach (var definition in book.Formulas.All)
            foreach (var p in definition.Placements)
            {
                var column = p.Sheet.Columns[p.Col]!;
                var flags = column.Flags!;
                for (int i = 0; i < p.Rows.Count; i++)
                    for (int r = p.Rows.Start(i); r <= p.Rows.End(i); r++)
                    {
                        if ((flags[r] & (byte)CellFlags.Held) == 0) continue;
                        column.SetState(r, CellFlags.None);
                        // The cell's standing has changed, whatever it comes to hold: totals kept of a range with it
                        // in (RangeCache) must not outlive the hold.
                        column.Touch(r, ++book.Clock);
                        flags[r] |= (byte)CellFlags.Released;
                        MarkCell(p, r);
                    }
            }
        // The choice is for every result in question, those whose formula has been replaced or taken out with its rows or columns too.
        book.Replaced.Release();
        foreach (var sheet in book.Sheets)
            foreach (var change in sheet.StructureDone) change.Attic?.Release();
    }

    public IEnumerable<(Sheet Sheet, int Row, int Col)> Holds(CellFlags mark = CellFlags.Held)
    {
        foreach (var definition in book.Formulas.All)
            foreach (var p in definition.Placements)
            {
                var column = p.Sheet.Columns[p.Col]!;
                for (int i = 0; i < p.Rows.Count; i++)
                    for (int r = p.Rows.Start(i); r <= p.Rows.End(i); r++)
                        if ((column.Flags![r] & (byte)mark) != 0) yield return (p.Sheet, r, p.Col);
            }
    }

    void PushCell(Sheet sheet, int row, int col)
    {
        if ((sheet.Columns[col]!.Flags![row] & Waiting) != 0) { BreakCycle(sheet, row, col, throughFilledCell: false); return; }
        if (depth == frames.Length) Array.Resize(ref frames, depth * 2);
        frames[depth++] = new Frame { Sheet = sheet, Row = row, Col = col };
    }

    void PushArea(in RangeArea area)
    {
        if (depth == frames.Length) Array.Resize(ref frames, depth * 2);
        frames[depth++] = new Frame
        {
            Sheet = area.Sheet, Row = area.Row0, Col = area.Col0, Row1 = area.Row1, Col1 = area.Col1,
            NextRow = area.Row0, NextCol = area.Col0, IsArea = true,
        };
    }

    static bool NextInArea(ref Frame f, out int row, out int col)
    {
        var columns = f.Sheet.Columns;
        while (f.NextCol <= f.Col1 && f.NextCol < columns.Length)
        {
            var column = columns[f.NextCol];
            if (column != null && column.DirtyCount > 0)
            {
                int found = column.NextDirty(f.NextRow, f.Row1);
                if (found >= 0) { row = found; col = f.NextCol; f.NextRow = found + 1; return true; }
            }
            f.NextCol++;
            f.NextRow = f.Row;
        }
        row = col = 0;
        return false;
    }

    static bool AreaDirty(ref RangeArea area)
    {
        area = area.Used();
        var columns = area.Sheet.Columns;
        int last = Math.Min(area.Col1, columns.Length - 1);
        for (int c = area.Col0; c <= last; c++)
        {
            var column = columns[c];
            if (column != null && column.DirtyCount != 0 && column.AnyDirty(area.Row0, area.Row1)) return true;
        }
        return false;
    }

    /// <summary>
    /// A formula that reads its own result, directly or through others. Excel warns and shows 0; here the cell shows
    /// #CIRCULAR!, and so does every formula that reads one that does: nothing that depends on such a formula is a
    /// result. The cell found waiting for itself is on the work stack, and so is every cell between it and the top,
    /// each waiting for the next: those are marked here. Whatever else belongs to the ring, or depends on it, reads one
    /// of them sooner or later and is marked then (see <see cref="ReadsCircular"/>). The cells that end up marked are
    /// therefore the same whichever cell the calculation starts with: all that lead back to themselves, and all that
    /// read those.
    ///
    /// A ring that runs through a cell which an array formula fills is another matter: it is there only while the
    /// array fills that cell. Then the array formula alone shows #CIRCULAR! and fills nothing, which leaves the other
    /// formulas of the ring with nothing circular to read: they are worked out as usual. (Marking them too would not
    /// last: the next calculation of any of them would find the filled cell empty and give a result.)
    /// </summary>
    void BreakCycle(Sheet sheet, int row, int col, bool throughFilledCell)
    {
        int from = depth - 1;
        while (from >= 0 && (frames[from].IsArea || frames[from].Row != row || frames[from].Col != col || !ReferenceEquals(frames[from].Sheet, sheet))) from--;
        if (from < 0) { MarkCircular(sheet, row, col); return; }

        int lowest = throughFilledCell ? from : -1;
        for (int i = depth - 1; i > from; i--)
            if (!frames[i].IsArea && frames[i].ThroughFilledCell) lowest = lowest < 0 ? i : Math.Min(lowest, i);
        if (lowest < 0)
        {
            for (int i = depth - 1; i >= from; i--)
                if (!frames[i].IsArea) MarkCircular(frames[i].Sheet, frames[i].Row, frames[i].Col);
            return;
        }

        for (int i = depth - 1; i >= lowest; i--)
        {
            if (frames[i].IsArea) continue;
            if (i == from ? throughFilledCell : frames[i].ThroughFilledCell) MarkCircular(frames[i].Sheet, frames[i].Row, frames[i].Col);
        }
        // What the lowest of those array formulas was waiting for is no longer wanted by it. Those cells stay marked
        // for calculation and are reached later, as cells in their own right.
        while (depth > lowest + 1)
        {
            ref Frame f = ref frames[--depth];
            if (f.IsArea) continue;
            var flags = f.Sheet.Columns[f.Col]!.Flags!;
            flags[f.Row] &= unchecked((byte)~Waiting);
        }
    }

    void MarkCircular(Sheet sheet, int row, int col)
    {
        var column = sheet.Columns[col]!;
        if (!column.HasFormula(row) || !column.IsDirty(row)) return;
        ctx.Begin(sheet, row, col);
        slight = false;
        Store(sheet, row, col, book.Formulas.Definition(column.Formulas![row] - 1), Value.Err(ErrorCode.Circular));
        ringMarks++;
    }

    /// <summary>
    /// Whether the formula reads a cell that shows #CIRCULAR!, going by the references written in it. A reference that
    /// is read only as needed (see <see cref="Parser.EagerUses"/>) does not count here; the cells actually read
    /// through it do, when they are read.
    /// </summary>
    static bool ReadsCircular(FormulaDefinition definition, Sheet sheet, int row, int col)
    {
        var refs = definition.Refs;
        var eager = definition.Waits;
        for (int i = 0; i < refs.Length; i++)
        {
            if (!eager[i] || !refs[i].Resolve(sheet, row, col, out var area)) continue;
            var columns = area.Sheet.Columns;
            int last = Math.Min(area.Col1, columns.Length - 1);
            for (int c = area.Col0; c <= last; c++)
            {
                var column = columns[c];
                if (column != null && column.CircularCount != 0 && column.AnyCircular(area.Row0, area.Row1)) return true;
            }
        }
        return false;
    }

    /// <summary>Works out one marked cell, and first whatever it reads that is still marked.</summary>
    int Evaluate(Sheet startSheet, int startRow, int startCol)
    {
        int done = 0;
        ringMarks = 0;
        depth = 0;
        PushCell(startSheet, startRow, startCol);
        while (depth > 0)
        {
            ref Frame f = ref frames[depth - 1];
            if (f.IsArea)
            {
                if (!NextInArea(ref f, out int r, out int c)) { depth--; continue; }
                PushCell(f.Sheet, r, c);
                continue;
            }
            var sheet = f.Sheet;
            int row = f.Row, col = f.Col;
            var column = sheet.Columns[col]!;
            byte flags = column.Flags![row];
            if ((flags & Dirty) == 0) { depth--; continue; }

            if (!column.HasFormula(row))
            {
                // A cell filled by an array formula is brought up to date by that formula's own cell.
                var spill = (flags & (byte)CellFlags.Spilled) != 0 ? sheet.SpillAt(row, col) : null;
                if (spill != null && (spill.Row != row || spill.Col != col))
                {
                    var anchor = sheet.Columns[spill.Col]!;
                    if (anchor.IsDirty(spill.Row))
                    {
                        if ((anchor.Flags![spill.Row] & Waiting) != 0) BreakCycle(sheet, spill.Row, spill.Col, throughFilledCell: true);
                        else { f.Row = spill.Row; f.Col = spill.Col; f.ThroughFilledCell = true; }
                        continue;
                    }
                }
                column.ClearDirty(row);
                depth--;
                continue;
            }

            var definition = book.Formulas.Definition(column.Formulas![row] - 1);
            if ((flags & FileValueOnHold) == FileValueOnHold)
            {
                // A value of the file's on hold is not calculated; what reads it is, and is shown for viewing only.
                column.ClearDirty(row);
                var held = definition.FindPlacement(sheet, col);
                if (held != null) held.AllDirty = false;
                // Something it reads has changed: how large its array would be now, nothing says (SettleDoubt).
                SettleDoubt(sheet, column, row, col, definition);
                depth--;
                continue;
            }

            if (book.CircularCells != 0 && ReadsCircular(definition, sheet, row, col))
            {
                // It reads a formula that reads itself: there is nothing to work out, whatever else it reads.
                ctx.Begin(sheet, row, col);
                slight = false;
                Store(sheet, row, col, definition, Value.Err(ErrorCode.Circular));
                done++;
                depth--;
                continue;
            }
            var refs = definition.Refs;
            var eager = definition.Waits;
            bool waits = false;
            for (int i = 0; i < refs.Length; i++)
            {
                if (!eager[i] || !refs[i].Resolve(sheet, row, col, out var area) || !AreaDirty(ref area)) continue;
                column.Flags[row] |= Waiting;
                PushArea(area);
                waits = true;
                break;
            }
            if (waits) continue;

            slight = false;
            Value result = Work(definition, sheet, row, col);
            if (ctx.RateOfSeveral) book.RatesOfSeveral[(sheet, row, col)] = definition;
            else if (book.RatesOfSeveral.Count != 0) book.RatesOfSeveral.Remove((sheet, row, col));
            if (ctx.ReadCircular) result = Value.Err(ErrorCode.Circular);
            else if (ctx.Blocked)
            {
                var need = ctx.Need;
                if (AreaDirty(ref need))
                {
                    column.Flags![row] |= Waiting;
                    PushArea(need);
                    continue;
                }
                result = Value.Err(ErrorCode.Calc);
            }
            else if (ctx.Slight || ctx.AnyChoice) Weigh(definition, sheet, row, col, result);
            Store(sheet, row, col, definition, result);
            done++;
            depth--;
        }
        return done + ringMarks;
    }

    /// <summary>
    /// Works a formula out as its kind is read, where the context stands (a second look sets the context up first).
    /// A range that is the result is given as an array. A formula is either calculated as a whole or not calculated:
    /// when any part of it was not calculated, or it read a cell that was not, the result is "not calculated",
    /// whatever the rest of the formula made of that part. IFERROR must not turn "not calculated" into its second
    /// argument, ISNUMBER must not turn it into FALSE, and COUNT must not pass over it. An array result with one such
    /// element is not calculated as a whole either: where a sort or a filter stood before it, no place in the array
    /// can be trusted.
    /// </summary>
    Value Work(FormulaDefinition definition, Sheet sheet, int row, int col)
    {
        ctx.Begin(sheet, row, col, definition.Kind);
        int doubts = Value.Doubts, unsure = Value.Unsure;
        if (book.StopAsked) throw new CalculationStopped();
        if (givingUp) return ctx.Decline(NoEnd);
        ctx.Holding.Most = book.FormulaMemoryLimit > 0 ? book.FormulaMemoryLimit : long.MaxValue;
        EvalContext.Now = ctx;
        Value result;
        // An ordinary formula shows one value. So does an old array formula in one cell; it matters only to a lookup of
        // several columns, of which Excel then looks at the first alone.
        bool one = ctx.Ordinary || (definition.Kind == FormulaKind.Fixed && definition.FixedRows == 1 && definition.FixedCols == 1 && NameNode.ListsColumns(definition.Root));
        ctx.OverCells = definition.Kind == FormulaKind.Fixed && definition.FixedRows * (long)definition.FixedCols > 1;
        try { result = definition.Root.As(ctx, one ? Use.One : Use.Whole); }
        catch (Declining why)
        {
            // The formula asked for more than the engine gives (Limits.cs). Where it was only waiting for a cell it
            // is tried again, as any formula is; otherwise it is not calculated, and the calculation goes on.
            result = ctx.Blocked || ctx.ReadCircular ? Value.Empty : ctx.Decline(why.Message);
            if (why.Message == EvalContext.TooLong && !ctx.Weighing) ShareTime();
        }
        catch (OutOfMemoryException)
        {
            // The limit on what a formula holds keeps it from this, unless the machine has less to give than that.
            ctx.Cache.Clear();
            result = ctx.Blocked || ctx.ReadCircular ? Value.Empty : ctx.Decline(Holding.TooMuch);
        }
        EvalContext.Now = null;
        ctx.Holding.Most = long.MaxValue;
        if (patterns.Here || patterns.Before)
        {
            if (!ctx.Blocked && !ctx.Weighing) withoutPattern.Add((sheet, row, col, patterns.Here));
            patterns.Here = patterns.Before = false;
        }
        if (ctx.ReadBeyond && !ctx.Weighing) book.Formulas.ReadsBeyond(definition);
        // An answer that rests on an order of text that Excel may have otherwise is for viewing only (TextOrder).
        if (Value.Unsure != unsure) ctx.TaintedByFunction = true;
        // A saved result can reproduce exactly the same false sign.
        if (ctx.UnsettledSum != null) ctx.TaintedByInput = true;
        if (ctx.Blocked || ctx.ReadCircular) return result;
        // A LAMBDA that is not called shows #CALC!, as Microsoft documents. What Excel shows for a worksheet
        // function's name alone (=SUM) has not been seen here.
        if (result.IsFunction) result = result.AsFunction.Lambda != null ? Value.Err(ErrorCode.Calc) : ctx.Decline("a function's name alone, without brackets");
        if (result.Kind == ValueKind.Range)
        {
            var area = result.AsRange.Area;
            result = ctx.Ordinary || area.IsSingleCell ? ctx.CellsFor(area, Use.One) : Value.Arr(ctx.RangeToArray(area));
            if (ctx.Blocked || ctx.ReadCircular) return result;
        }
        bool calculated = !ctx.NotCalculated && Value.Doubts == doubts && !(result.Kind == ValueKind.Error && result.Number == (double)ErrorCode.Unsupported);
        if (calculated && result.Kind == ValueKind.Array && !result.AsArray.AllNumbers)
        {
            var array = result.AsArray;
            byte[] kinds = array.Kinds;
            double[] numbers = array.Numbers;
            for (int k = 0; k < array.Count; k++)
                if (kinds[k] == (byte)ValueKind.Error && numbers[k] == (double)ErrorCode.Unsupported) { calculated = false; break; }
        }
        if (calculated) return ctx.Refused ? Value.Err(ErrorCode.Value) : ctx.Ordinary ? ctx.FirstOf(result) : result;
        ctx.NotCalculated = true;
        ctx.TaintedByFunction = true;
        return Value.Err(ErrorCode.Unsupported);
    }

    /// <summary>
    /// The result of an old array formula as its range shows it. The range is the formula's own, whatever the size of
    /// the result: one value fills every cell; one row is repeated down the range and one column across it; a cell
    /// beyond the result shows #N/A. A formula in a single cell shows the first value.
    /// </summary>
    static Value Shaped(Value result, int rows, int cols)
    {
        ArrayValue? from = null;
        if (result.Kind == ValueKind.Array)
        {
            from = result.AsArray;
            if (from.Count == 0) { from = null; result = Value.Err(ErrorCode.Calc); }
            else if (from.Count == 1) { result = from.Get(0); from = null; }
        }
        if (rows == 1 && cols == 1) return from == null ? result : from.Get(0);
        if (from != null && from.Rows == rows && from.Cols == cols) return result;
        var shaped = new ArrayValue(rows, cols);
        for (int i = 0, k = 0; i < rows; i++)
            for (int j = 0; j < cols; j++, k++)
            {
                if (from == null) { shaped.Set(k, result); continue; }
                int r = from.Rows == 1 ? 0 : i, c = from.Cols == 1 ? 0 : j;
                shaped.Set(k, r < from.Rows && c < from.Cols ? from.Get(r * from.Cols + c) : Value.Err(ErrorCode.NA));
            }
        shaped.DetectNumbers();
        return Value.Arr(shaped);
    }

    void Store(Sheet sheet, int row, int col, FormulaDefinition definition, Value result)
    {
        if (--storesLeft < 0)
        {
            // The last lock. This formula and all that still wait are given up: each of them says "not calculated"
            // once, and with that nothing changes any more. What was worked out from none of them stands. (An error
            // here took the whole workbook with it: the check of 9b1c951c, finding 8.)
            givingUp = true;
            if (storesLeft < -100L * (book.Formulas.CellCount + 1000)) throw new InvalidOperationException("The calculation goes round without coming to an end.");
            if (!(result.IsError && result.Error is ErrorCode.Unsupported or ErrorCode.Circular)) result = ctx.Decline(NoEnd);
        }
        var column = sheet.Columns[col]!;
        ArrayValue? spill = null;
        if (result.Kind == ValueKind.Range)
        {
            var area = result.AsRange.Area;
            result = area.IsSingleCell ? ctx.ReadCell(area.Sheet, area.Row0, area.Col0) :
                (long)area.Rows * area.Cols > RangeArea.MostToFill ? ctx.Decline(ArrayValue.TooManyToFill) : Value.Arr(ctx.RangeToArray(area));
        }
        // An error that stands for the whole formula (a ring, not calculated) shows in every cell of an old array formula too.
        if (definition.Kind == FormulaKind.Fixed) result = Shaped(result, definition.FixedRows, definition.FixedCols);
        if (result.Kind == ValueKind.Array)
        {
            var array = result.AsArray;
            array.KeepFinite();
            if (array.Count == 0) result = Value.Err(ErrorCode.Calc);
            else
            {
                result = array.Get(0);
                if (array.Count > RangeArea.MostToFill) result = ctx.Decline(ArrayValue.TooManyToFill);
                else if (array.Count > 1) spill = array;
            }
        }
        if (result.IsEmpty) result = Value.Num(0);
        // Excel has no infinity: a number too large to hold is #NUM!. Every function's result is looked at where it
        // is handed on (FuncNode); this is the last lock, so that no cell ever holds a number that is not one.
        else if (result.Kind == ValueKind.Number && !double.IsFinite(result.Number)) result = Value.Err(ErrorCode.Num);

        var placement = definition.FindPlacement(sheet, col);
        if (placement != null) placement.AllDirty = false;
        var before = column.State(row);
        // Never waive an explicit hold or a change in an array's footprint. Ignore only an
        // expected change that would still be ineligible on a fresh calculation.
        if (verifying && ctx.Refreshing && ctx.ChangesOnOpen && (ctx.TaintedByFunction || ctx.TaintedByInput) &&
            (before & CellFlags.Held) == 0 && !(result.IsError && result.Error == ErrorCode.Unsupported))
        {
            var was = sheet.Spills.Count == 0 ? null : sheet.SpillAnchoredAt(row, col);
            if ((was?.Rows ?? 1) == (spill?.Rows ?? 1) && (was?.Cols ?? 1) == (spill?.Cols ?? 1))
            {
                before &= ~CellFlags.Saved;
                ctx.RememberRefresh(sheet, row, col, was?.Rows ?? 1, was?.Cols ?? 1);
            }
        }
        // "Not calculated" as a saved result is this engine's own mark: the file holds no result of Excel's for the
        // formula. When it is worked out here now, there is nothing to hold the result against, and it is stored as
        // any result is. (A formula that read an empty cell beside an array formula without a result was saved so; in
        // the file it is looked at before that array formula is, and again after: Calculator.SettleDoubt.) An array
        // result is left to the comparison, which knows the cells a file gave the formula.
        if (verifying && (before & (CellFlags.Saved | CellFlags.Held)) == CellFlags.Saved && spill == null &&
            column.Kinds[row] == (byte)ValueKind.Error && column.Numbers[row] == (double)ErrorCode.Unsupported &&
            !(result.IsError && result.Error == ErrorCode.Unsupported) && (sheet.Spills.Count == 0 || sheet.SpillAnchoredAt(row, col) == null))
            before &= ~CellFlags.Saved;
        if (verifying && (before & CellFlags.Saved) != 0)
        {
            Verify(sheet, column, row, col, definition, result, spill);
            SettleDoubt(sheet, column, row, col, definition);
            MarkSlight(sheet, column, row, col);
            return;
        }

        var old = sheet.Spills.Count == 0 ? null : sheet.SpillAnchoredAt(row, col);
        // A formula that is not calculated here keeps the range a file gave it: one that is not read, and an array
        // formula that nothing here has worked out since the file was read. When something it names has changed, the
        // file's results go and every cell of the range says not calculated: emptied, the cells would pass for blanks,
        // and a formula that reads one of them alone for a result. A range that came from a result worked out here is
        // not kept: what a workbook shows must not depend on how it came to hold what it holds. A formula that is not
        // read asks for its range again when something typed into it has gone.
        bool notCalculated = result.IsError && result.Error == ErrorCode.Unsupported;
        bool keeps = false;
        int rangeRows = 1, rangeCols = 1;
        if (definition.Kind == FormulaKind.NotRead) { if (!definition.Refused) (rangeRows, rangeCols) = (definition.FixedRows, definition.FixedCols); }
        else if (notCalculated && old is { FromFile: true }) (rangeRows, rangeCols) = (old.Rows, old.Cols);
        if (spill == null && rangeRows * (long)rangeCols > 1 && Shaped(result, rangeRows, rangeCols) is { Kind: ValueKind.Array } whole)
        {
            spill = whole.AsArray;
            keeps = true;
        }
        // Off the list while its cells are written, which would wake it; what it wants now is settled at the end.
        var wanted = TakeWanting(sheet, row, col);
        int wantRows = 0, wantCols = 0;
        if (spill != null && !CanSpill(sheet, row, col, spill.Rows, spill.Cols, old))
        {
            wantRows = spill.Rows; wantCols = spill.Cols;
            result = Value.Err(ErrorCode.Spill);
            spill = null;
        }
        if (definition.Refused)
        {
            wantRows = Math.Min(definition.FixedRows, Sheet.MaxRows - row);
            wantCols = Math.Min(definition.FixedCols, Sheet.MaxColumns - col);
        }
        // An array without room has no result yet: #SPILL! is for viewing only, like the empty cells of the range it
        // wants, so that no formula turns the one or the other into an answer (IFERROR, a count of blanks). Nor is the
        // array one to rely on that fills cells which such a one wants (SettleContests), or one of unknown size could reach.
        bool sure = !ctx.TaintedByInput && !ctx.TaintedByFunction;
        bool inReachOfRoom = spill != null && definition.Kind == FormulaKind.Dynamic && RoomOver(sheet, row, col, spill.Rows, spill.Cols) != null;
        var now = !sure || wantRows != 0 || inReachOfRoom || (spill != null && old is { Rival: not null }) ? CellFlags.Unchecked : CellFlags.None;
        // A hold that came without a value of the file's stays on the result worked out here: StatsDirect saves no
        // value for a result on hold, so there is nothing to keep but the hold itself. The cells such an array formula
        // fills are for viewing only.
        bool holdKept = (before & (CellFlags.Held | CellFlags.Saved)) == CellFlags.Held;
        if (holdKept) now |= CellFlags.Held;
        bool changed = !column.Same(row, result);
        if (changed) column.Write(row, result);
        column.ClearDirty(row);
        if (changed || before != now)
        {
            column.SetState(row, now);
            column.Touch(row, ++book.Clock);
        }
        if (spill != null)
        {
            WriteSpill(sheet, row, col, spill, old, holdKept ? CellFlags.Unchecked : now);
            if (old != null && !keeps) old.FromFile = false;      // the range is that of a result worked out here now
            if (sheet.SpillAnchoredAt(row, col) is { } filled)
            {
                filled.Sure = sure && !holdKept && !keeps;
                if (inReachOfRoom || filled.ReachedBy != null) SetReachedBy(filled, inReachOfRoom ? RoomOver(sheet, row, col, filled.Rows, filled.Cols) : null, tell: false);
            }
        }
        else if (old != null) { ClearSpill(sheet, old); Propagate(); }
        if (wanted != null || wantRows != 0) SettleWanting(sheet, row, col, wanted, wantRows, wantCols, sure, definition.Refused);
        SettleDoubt(sheet, column, row, col, definition);
        MarkSlight(sheet, column, row, col);
    }

    /// <summary>
    /// The file's result against the result worked out here. Agreement confirms the result. Where the two numbers
    /// agree without being the same number, the cell takes the one worked out here: that is the number that was
    /// checked, and whatever reads the cell is worked out from it (Codex's review of 19080dc2, finding 3). A
    /// difference puts the cell on hold with the file's value still in it. A formula this engine cannot work out is
    /// left as it was: shown, for viewing only.
    /// </summary>
    void Verify(Sheet sheet, Column column, int row, int col, FormulaDefinition definition, Value local, ArrayValue? spill)
    {
        column.ClearDirty(row);
        // What an earlier look in this comparison found stands only where this one finds it too: that the array's result is
        // one to rely on, and the range that an array without room wants.
        if (sheet.Spills.Count != 0 && sheet.SpillAnchoredAt(row, col) is { } filled) filled.Sure = false;
        if (wanting.Count != 0 && wantingAt.TryGetValue((sheet, row, col), out var found) && !found.Refused) found.Sure = false;
        // What is not calculated here cannot be judged: it stays as the file had it, for viewing only.
        bool unjudged = local.IsError && local.Error == ErrorCode.Unsupported;
        if (unjudged && spill == null)
        {
            // Confirmed earlier in this comparison, and looked at again because something beside it has no result
            // after all: it is confirmed no longer.
            if (column.State(row) == CellFlags.Saved)
            {
                column.SetState(row, CellFlags.Saved | CellFlags.Unchecked);
                column.Touch(row, ++book.Clock);
            }
            SettleSavedSpill(sheet, row, col);
            return;
        }
        Value saved = column.Read(row);
        if (saved.IsError && saved.Error == ErrorCode.Circular && !(local.IsError && local.Error == ErrorCode.Circular))
        {
            // #CIRCULAR! in a file is this engine's own mark. One formula and the saved values it reads do not always
            // lead to it again (an array formula shows it when filling its cells would close a ring), so it is not
            // judged here: it stays, for viewing only, until something the formula reads changes.
            SettleSavedSpill(sheet, row, col);
            return;
        }
        var old = sheet.Spills.Count == 0 ? null : sheet.SpillAnchoredAt(row, col);
        bool noRoom = false;
        if (spill != null && old == null && saved.IsError && saved.Error == ErrorCode.Spill &&
            !CanSpill(sheet, row, col, spill.Rows, spill.Cols, null))
        {
            // The file says the array had no room, and something stands in its way here too.
            SettleWanting(sheet, row, col, TakeWanting(sheet, row, col), spill.Rows, spill.Cols, sure: !ctx.TaintedByInput && !ctx.TaintedByFunction);
            local = Value.Err(ErrorCode.Spill);
            spill = null;
            noRoom = true;
        }
        // One value, #SPILL! read from elsewhere: it is no array that wants room.
        else if (spill == null && local is { IsError: true, Error: ErrorCode.Spill } && wantingAt.TryGetValue((sheet, row, col), out var pending) && !pending.Sized)
            TakeWanting(sheet, row, col);
        // A declared array may be only partly cached. No result was recorded at an absent
        // position. Empty text has its own value and is still checked, as are shape and ownership.
        bool incomplete = old != null && saved.IsEmpty;
        bool agrees = unjudged || incomplete || Agrees(saved, local) ||
            WithinRounding(definition, sheet, row, col, 0, saved, local);
        int secondLooks = 0;
        bool recognisedHere = false;
        int atRow = row, atCol = col;
        if (agrees && spill != null)
        {
            // The cells the array would fill must hold the same values, whether or not the file said they belong to it.
            if (row + spill.Rows > Sheet.MaxRows || col + spill.Cols > Sheet.MaxColumns) agrees = false;
            if (old != null && (old.Rows != spill.Rows || old.Cols != spill.Cols)) agrees = false;
            // A file names the cells each of its array formulas filled. One for which it names none filled its own cell
            // and no other, so an array worked out here is another result than the file's, and the cells it would fill
            // are not the formula's, whatever they hold: equal values are no sign of that (Workbook.InfersSavedArrays).
            if (agrees && old == null && !book.InfersSavedArrays)
            {
                // Reported at the first cell the array would fill, with what the file has there.
                agrees = false;
                atRow = row + 1 / spill.Cols; atCol = col + 1 % spill.Cols;
                saved = sheet.GetValue(atRow, atCol);
                local = spill.Get(1);
                if (local.IsEmpty) local = Value.Num(0);
            }
            for (int k = 1; agrees && k < spill.Count; k++)
            {
                int r = row + k / spill.Cols, c = col + k % spill.Cols;
                Value there = sheet.GetValue(r, c), element = spill.Get(k);
                if (element.IsEmpty) element = Value.Num(0);
                if (element.IsError && element.Error == ErrorCode.Unsupported && !sheet.HasFormula(r, c)) { unjudged = true; continue; }
                if (old != null && there.IsEmpty && !sheet.HasFormula(r, c)) { incomplete = true; continue; }
                if (!sheet.HasFormula(r, c) && (Agrees(there, element) ||
                    (secondLooks++ < 16 && WithinRounding(definition, sheet, row, col, k, there, element)))) continue;
                // The difference is reported where it lies; the hold goes on the formula.
                agrees = false;
                atRow = r; atCol = c; saved = there; local = element;
            }
            if (agrees && old == null) { LoadSpill(sheet, row, col, spill.Rows, spill.Cols); recognisedHere = true; }
            old = sheet.Spills.Count == 0 ? null : sheet.SpillAnchoredAt(row, col);
        }
        else if (agrees && old != null) agrees = false;
        if (!agrees)
        {
            column.SetState(row, CellFlags.Saved | CellFlags.Unchecked | CellFlags.Held);
            column.Touch(row, ++book.Clock);
            differences.Add(new Difference(sheet, row, col, saved, local, atRow, atCol));
            if (spill != null && old == null && book.InfersSavedArrays) DoubtCellsUnder(sheet, row, col, spill.Rows, spill.Cols);
            SettleSavedSpill(sheet, row, col);
            return;
        }
        bool confirmed = !unjudged && !noRoom && !ctx.TaintedByInput &&
            (!ctx.TaintedByFunction || book.AgreementCountsAsChecked && !incomplete);
        if (old != null)
        {
            old.Sure = confirmed;
            // The array has been worked out here now, and it is of this size: nothing but the file's own word is kept when it is not calculated later (Store).
            if (!unjudged) old.FromFile = false;
        }
        if (!confirmed)
        {
            if (column.State(row) != (CellFlags.Saved | CellFlags.Unchecked))
            {
                column.SetState(row, CellFlags.Saved | CellFlags.Unchecked);
                column.Touch(row, ++book.Clock);
            }
            if (recognisedHere) lateAreas?.Add((sheet, row, col, old!.Rows, old.Cols));
            SettleSavedSpill(sheet, row, col);
            return;
        }
        // An array whose cells another one wants is as the file has it, and is for viewing only all the same (SettleContests).
        var stands = old is { Contested: true } ? CellFlags.Unchecked : CellFlags.Saved;
        column.SetState(row, stands);
        column.Touch(row, ++book.Clock);
        TakeLocal(sheet, column, row, col, local);
        if (old == null) return;
        long clock = ++book.Clock;
        for (int j = 0; j < old.Cols; j++)
        {
            var member = sheet.Columns[old.Col + j]!;
            for (int i = j == 0 ? 1 : 0; i < old.Rows; i++)
            {
                int r = old.Row + i;
                member.ClearDirty(r);
                member.SetState(r, CellFlags.Spilled | stands);
                Value element = spill!.Get(i * old.Cols + j);
                TakeLocal(sheet, member, r, old.Col + j, element.IsEmpty ? Value.Num(0) : element);
            }
            member.TouchRows(old.Row, old.Row + old.Rows - 1, clock);
        }
        // Its cells were data like any other until now, and data ends a room. What an array fills does not.
        if (recognisedHere && doubts.Count != 0) RoomsBeside(sheet, old.Row, old.Col, old.Rows, old.Cols);
    }

    /// <summary>
    /// A confirmed cell takes the value worked out here where the file's is not the very same. The number that counts,
    /// in the cell, for whatever reads it and in an analysis, is the one that was checked; the file's number, which
    /// only agreed with it, is remembered for the second look at the formulas that read the cell (Rounded).
    /// </summary>
    void TakeLocal(Sheet sheet, Column column, int row, int col, in Value local)
    {
        if (column.Same(row, local)) return;
        if (local.IsNumber && column.Kinds[row] == (byte)ValueKind.Number)
            (Rounded ??= [])[(sheet, row, col)] = (column.Numbers[row], local.Number);
        column.Write(row, local);
    }

    /// <summary>
    /// A second look at a saved number that differs from the number worked out here. Sums, means and statistical
    /// functions give two correct programs different last digits, and a formula that then takes one large number from
    /// another (a value less its column's mean) turns those last digits into the first digits of its answer. So the
    /// result of each such step inside the formula is moved by a hair, up and down, and the formula is worked out
    /// again. If the answer follows the movement evenly, and the file's value lies within what the movement gives, the
    /// two values differ by rounding alone. A formula whose answer jumps (an IF that changes sides, a lookup that finds
    /// another row) does not pass: there the file's value is another answer, not the same answer rounded.
    /// </summary>
    bool WithinRounding(FormulaDefinition definition, Sheet sheet, int row, int col, int element, in Value saved, in Value local)
    {
        if (saved.IsText && local.IsText) return ComplexTextAgrees(definition, saved.Text, local.Text);
        if (!saved.IsNumber || !local.IsNumber || !(book.StepAllowance > 0)) return false;
        bool byInput = ctx.TaintedByInput, byFunction = ctx.TaintedByFunction;
        try
        {
            double gap = Math.Abs(saved.Number - local.Number);
            if (FunctionTable.NeedsFilterReview(ctx, definition.Root, gap)) return false;
            if (AddedAsSaved(definition, sheet, row, col, element, saved, local.Number, out bool lost)) { book.ConfirmedAsRounding++; return true; }
            if (lost && !SameAnswer(saved.Number, local.Number)) return false;
            double full = Spread(definition, sheet, row, col, element, local.Number, book.StepAllowance);
            if (!(full > 0) || gap > 2 * full + book.RelativeAllowance * Math.Max(Math.Abs(saved.Number), Math.Abs(local.Number))) return false;
            // Half the movement gives half the answer's movement where the answer follows evenly, and a quarter where it
            // follows the square (the variance of numbers that are all the same). A jump gives all of it or none.
            double half = Spread(definition, sheet, row, col, element, local.Number, book.StepAllowance / 2);
            if (!(half >= 0.2 * full && half <= 0.65 * full)) return false;
            book.ConfirmedAsRounding++;
            return true;
        }
        finally
        {
            ctx.Nudge = 0; ctx.Scale = 0; ctx.Terms = 0; ctx.SumsAs = 0; ctx.PlainSums = false;
            ctx.Begin(sheet, row, col, definition.Kind);
            ctx.TaintedByInput = byInput; ctx.TaintedByFunction = byFunction;
        }
    }

    /// <summary>
    /// Whether the saved number is what comes of the formula when its sums are added up one number after another, as Excel does, where
    /// this engine gives the exact total: with Excel's 0 for a total a rounding step from nothing, or without it. The formula is then
    /// worked out once more with those sums eight times as far from the exact ones. An answer that follows is out by about as many times
    /// as much, or by the square of it. One that jumps (an IF that changes sides) is not, and is another answer.
    ///
    /// It is another answer too where Excel's way of adding loses one of the sums (<paramref name="lost"/>: Added.Lost), so that =SUM(1E16,1,-1E16)
    /// shows 0 there and 1 here, unless the two answers are the same to nine figures all the same (SameAnswer).
    /// </summary>
    bool AddedAsSaved(FormulaDefinition definition, Sheet sheet, int row, int col, int element, in Value saved, double local, out bool lost)
    {
        bool same = false;
        lost = false;
        // First with the numbers of the cells as they are here, then with those of the file: it may hold a number that agreed with the one
        // worked out here without being the very same, and its total rests on that one.
        for (int way = 0; way < (Rounded == null ? 2 : 4) && !same; way++)
        {
            ctx.PlainSums = (way & 1) == 1;
            double there = Look(1, way >= 2);
            lost |= ctx.Lost;
            double by = Math.Abs(there - local);
            if (double.IsNaN(there) || there == local || !Agrees(saved, Value.Num(there)) || (lost && !SameAnswer(there, local))) continue;
            double far = Math.Abs(Look(EvalContext.Further, way >= 2) - local);
            same = far >= by * (EvalContext.Further / 2) && far <= by * (EvalContext.Further * EvalContext.Further * 2);
        }
        ctx.SumsAs = 0; ctx.PlainSums = false;
        return same;

        double Look(int times, bool theirs)
        {
            ctx.SumsAs = times;
            if (!theirs) return Again(definition, sheet, row, col, element);
            var changed = PutTheirs(definition, sheet, row, col, times);
            if (changed == null) return double.NaN;
            // Nothing that is worked out from these numbers may be kept.
            var kept = ctx.Cache;
            ctx.Cache = new RangeCache(book);
            ctx.Theirs = true;
            try { return Again(definition, sheet, row, col, element); }
            finally
            {
                ctx.Theirs = false;
                ctx.Cache = kept;
                foreach (var (column, at, ours) in changed) column.Numbers[at] = ours;
            }
        }
    }

    /// <summary>
    /// For the length of a look, the cells that the formula reads hold the numbers of the file where those agreed with the ones worked out
    /// here without being the same (Rounded), or numbers as many times as far from them. Gives the cells with what they held, null for none.
    /// </summary>
    List<(Column Column, int Row, double Ours)>? PutTheirs(FormulaDefinition definition, Sheet sheet, int row, int col, int times)
    {
        List<(Column, int, double)>? changed = null;
        foreach (var reference in definition.Refs)
        {
            if (!reference.Resolve(sheet, row, col, out var area)) continue;
            if (area.Rows * (long)area.Cols > Rounded!.Count)
            {
                foreach (var ((at, r, c), was) in Rounded)
                    if (at == area.Sheet && r >= area.Row0 && r <= area.Row1 && c >= area.Col0 && c <= area.Col1) Put(at, r, c, was);
            }
            else
                for (int c = area.Col0; c <= area.Col1; c++)
                    for (int r = area.Row0; r <= area.Row1; r++)
                        if (Rounded.TryGetValue((area.Sheet, r, c), out var was)) Put(area.Sheet, r, c, was);
        }
        return changed;

        void Put(Sheet at, int r, int c, (double File, double Local) was)
        {
            var column = at.Columns[c];
            if (column == null || column.Kinds[r] != (byte)ValueKind.Number || column.Numbers[r] != was.Local) return;
            column.Numbers[r] = times == 1 ? was.File : was.Local + times * (was.File - was.Local);
            (changed ??= []).Add((column, r, was.Local));
        }
    }

    /// <summary>Two numbers that are the same to nine figures, and not two whole numbers: of those a double holds every unit.</summary>
    static bool SameAnswer(double a, double b) =>
        Math.Abs(a - b) <= 5e-9 * Math.Abs(b) && !(Math.Abs(b) < WrittenTotal.WholeNumbersEnd && Math.Floor(a) == a && Math.Floor(b) == b);

    /// <summary>
    /// A complex number is text, each part written to fifteen figures ("0.833730025131149-0.988897705762865i"), and two
    /// correct programs may write different last digits. Where the formula uses a function that gives such text, a
    /// saved text and the text worked out here are the same answer when both are complex numbers with the same letter
    /// and neither part differs by more than the allowance for numbers, as a share of the larger number. Other text
    /// is the same only letter for letter: digits that are not a complex function's (a number in base 2) never pass.
    /// </summary>
    bool ComplexTextAgrees(FormulaDefinition definition, string saved, string local)
    {
        if (!definition.ComplexText) return false;
        if (!FunctionTable.ToComplex(Value.Str(saved), out var a, out _) || !FunctionTable.ToComplex(Value.Str(local), out var b, out _)) return false;
        if (a.Unit != b.Unit && a.Unit != '\0' && b.Unit != '\0') return false;
        double size = Math.Max(Math.Max(Math.Abs(a.Re), Math.Abs(a.Im)), Math.Max(Math.Abs(b.Re), Math.Abs(b.Im)));
        if (Math.Max(Math.Abs(a.Re - b.Re), Math.Abs(a.Im - b.Im)) > book.RelativeAllowance * size) return false;
        book.ConfirmedAsRounding++;
        return true;
    }

    /// <summary>
    /// How far the formula's answer moves when the result of every inexact step inside it is moved by the given share:
    /// the widest of four patterns of up and down. NaN where an answer is not a number.
    /// </summary>
    double Spread(FormulaDefinition definition, Sheet sheet, int row, int col, int element, double local, double step)
    {
        double widest = 0;
        for (int pattern = 0; pattern < 4; pattern++)
        {
            ctx.Nudge = step; ctx.NudgePattern = pattern; ctx.NudgeStep = 0; ctx.Scale = 0; ctx.Terms = 0;
            double moved = Again(definition, sheet, row, col, element);
            ctx.Nudge = 0;
            if (double.IsNaN(moved)) return double.NaN;
            widest = Math.Max(widest, Math.Abs(moved - local));
        }
        return widest;
    }

    /// <summary>The formula worked out once more as the context is set up; of an array, the given element. NaN where that is not a number.</summary>
    double Again(FormulaDefinition definition, Sheet sheet, int row, int col, int element)
    {
        Value v = Work(definition, sheet, row, col);
        if (ctx.Blocked || ctx.ReadCircular) return double.NaN;
        if (definition.Kind == FormulaKind.Fixed) v = Shaped(v, definition.FixedRows, definition.FixedCols);
        if (v.Kind == ValueKind.Array)
        {
            var array = v.AsArray;
            if (element >= array.Count) return double.NaN;
            v = array.Get(element);
        }
        else if (element != 0) return double.NaN;
        if (v.IsEmpty) v = Value.Num(0);
        return v.IsNumber ? v.Number : double.NaN;
    }

    /// <summary>
    /// An array formula is on hold, and the file did not say which cells it had filled. The values that lie where it
    /// would write here may be its old results, so they are shown for viewing only; they are not taken to be the
    /// formula's own cells, because they may as well be typed data that is in its way.
    /// </summary>
    void DoubtCellsUnder(Sheet sheet, int row, int col, int rows, int cols)
    {
        rows = Math.Min(rows, Sheet.MaxRows - row);
        cols = Math.Min(cols, Sheet.MaxColumns - col);
        bool any = false;
        long clock = ++book.Clock;
        for (int j = 0; j < cols; j++)
        {
            var column = sheet.ColOrNull(col + j);
            if (column == null) continue;
            int last = Math.Min(row + rows, column.Capacity) - 1;
            for (int r = row + (j == 0 ? 1 : 0); r <= last; r++)
            {
                if (column.Kinds[r] == 0 || column.HasFormula(r)) continue;
                column.EnsureFlags();
                if ((column.Flags![r] & (byte)(CellFlags.Spilled | CellFlags.Unchecked)) != 0) continue;
                column.SetState(r, column.State(r) | CellFlags.Unchecked);
                column.Touch(r, clock);
                any = true;
            }
        }
        if (any) lateAreas?.Add((sheet, row, col, rows, cols));
    }

    /// <summary>
    /// A saved array formula has been looked at and not confirmed. Its cells stop waiting, and where they were
    /// confirmed at an earlier look in the same comparison they are so no longer, any more than the formula's own
    /// (the check of the array repair, 3).
    /// </summary>
    void SettleSavedSpill(Sheet sheet, int row, int col)
    {
        var area = sheet.Spills.Count == 0 ? null : sheet.SpillAnchoredAt(row, col);
        if (area == null) return;
        const CellFlags confirmed = CellFlags.Spilled | CellFlags.Saved;
        for (int j = 0; j < area.Cols; j++)
        {
            var member = sheet.Columns[area.Col + j]!;
            bool lost = false;
            for (int i = j == 0 ? 1 : 0; i < area.Rows; i++)
            {
                int r = area.Row + i;
                member.ClearDirty(r);
                if (member.State(r) != confirmed) continue;
                member.SetState(r, confirmed | CellFlags.Unchecked);
                lost = true;
            }
            if (lost) member.TouchRows(area.Row, area.Row + area.Rows - 1, ++book.Clock);
        }
    }

    /// <summary>
    /// Whether a saved value and a value worked out here count as the same. Numbers may differ in the last digits,
    /// because two programs add in a different order; anything larger is a difference.
    /// </summary>
    public bool Agrees(in Value saved, in Value local)
    {
        const double WholeNumbersEnd = 9007199254740992;    // 2^53: up to here every whole number is held exactly
        if (saved.Kind != local.Kind)
            return (saved.IsEmpty && local.IsText && local.Text.Length == 0) || (saved.IsText && saved.Text.Length == 0 && local.IsEmpty) ||
                   (saved.IsEmpty && local.IsNumber && local.Number == 0);
        switch (saved.Kind)
        {
            case ValueKind.Number:
                double a = saved.Number, b = local.Number;
                // A number that is not finite is no number of Excel's, and nothing agrees with it.
                if (!double.IsFinite(a) || !double.IsFinite(b)) return false;
                if (a == b) return true;
                if (a == 0 || b == 0) return Math.Abs(a + b) <= book.ZeroAllowance;
                // Two whole numbers that differ are two answers: adding in another order never makes 7 of 8, and the
                // allowance below would pass 1000000000000 for 1000000000001.
                if (Math.Abs(a) < WholeNumbersEnd && Math.Abs(b) < WholeNumbersEnd && a == Math.Floor(a) && b == Math.Floor(b)) return false;
                return Math.Abs(a - b) <= book.RelativeAllowance * Math.Max(Math.Abs(a), Math.Abs(b));
            case ValueKind.Text: return string.Equals(saved.Text, local.Text, StringComparison.Ordinal);
            default: return saved.Number == local.Number;
        }
    }

    bool CanSpill(Sheet sheet, int row, int col, int rows, int cols, SpillArea? own)
    {
        if (row + rows > Sheet.MaxRows || col + cols > Sheet.MaxColumns) return false;
        if (kept.Count != 0 && KeptForAnother(sheet, row, col, rows, cols)) return false;
        for (int j = 0; j < cols; j++)
        {
            var column = sheet.ColOrNull(col + j);
            if (column == null) continue;
            int last = Math.Min(row + rows, column.Capacity) - 1;
            var kinds = column.Kinds;
            var flags = column.Flags;
            for (int r = row + (j == 0 ? 1 : 0); r <= last; r++)
            {
                if (flags != null && (flags[r] & (byte)CellFlags.Spilled) != 0)
                {
                    if (own == null || !own.Contains(r, col + j)) return false;
                    continue;
                }
                if (kinds[r] != 0 || column.HasFormula(r)) return false;
            }
        }
        return true;
    }

    void WriteSpill(Sheet sheet, int row, int col, ArrayValue spill, SpillArea? old, CellFlags state)
    {
        int rows = spill.Rows, cols = spill.Cols;
        bool sameShape = old != null && old.Rows == rows && old.Cols == cols;
        if (!sameShape)
        {
            // An array whose size depends on what it fills would never settle.
            var key = (sheet.Id, row, col);
            spillTurns ??= [];
            int turns = spillTurns.GetValueOrDefault(key) + 1;
            spillTurns[key] = turns;
            if (turns > 16)
            {
                sheet.Columns[col]!.SetDirty(row);
                MarkCircular(sheet, row, col);
                return;
            }
        }
        long clock = ++book.Clock;
        byte want = (byte)(CellFlags.Spilled | state);
        bool refilled = false;
        for (int j = 0; j < cols; j++)
        {
            var column = sheet.Col(col + j);
            column.Ensure(row + rows);
            column.EnsureFlags();
            var numbers = column.Numbers;
            var kinds = column.Kinds;
            var flags = column.Flags!;
            bool plain = column.Texts == null;
            for (int i = j == 0 ? 1 : 0, k = (j == 0 ? cols : 0) + j; i < rows; i++, k += cols)
            {
                int r = row + i;
                byte kind = spill.Kinds[k];
                // A cell of the array that was emptied since holds something again (RoomsBeside).
                refilled |= kinds[r] == (byte)ValueKind.Empty;
                if (kind == (byte)ValueKind.Empty)
                {
                    // An empty place in an array shows as 0 in the cell it fills, as in Excel.
                    if (plain && kinds[r] != (byte)ValueKind.Error) { numbers[r] = 0; kinds[r] = (byte)ValueKind.Number; }
                    else column.Write(r, Value.Num(0));
                }
                // An error, coming or going, is written by Column.Write, which counts the cells that show #CIRCULAR! or "not calculated".
                else if (plain && kind != (byte)ValueKind.Text && kind != (byte)ValueKind.Error && kinds[r] != (byte)ValueKind.Error) { numbers[r] = spill.Numbers[k] + 0.0; kinds[r] = kind; }   // no minus zero in a cell
                else column.Write(r, spill.Get(k));
                if (flags[r] != want) { column.ClearDirty(r); column.SetState(r, CellFlags.Spilled | state); }
            }
            column.TouchRows(row, row + rows - 1, clock);
        }
        sheet.Extend(row + rows - 1);
        if (old == null) sheet.Spills.Add(new SpillArea { Sheet = sheet, Row = row, Col = col, Rows = rows, Cols = cols });
        else
        {
            if (!sameShape)
            {
                ClearCells(sheet, old, keepRows: rows, keepCols: cols);
                sheet.Spills.Resize(old, rows, cols);
            }
        }
        if (sameShape && !refilled) return;
        if (sameShape && doubts.Count != 0) RoomsBeside(sheet, row, col, rows, cols);
        shapesChanged = true;
        // The area is new or has changed shape: whoever reads these cells was not marked when the formula was. And what reads a
        // cell of the array that was emptied may have been worked out before the array filled it again.
        for (int j = 0; j < cols; j++) runs.Add(new Run(sheet, col + j, row + (j == 0 ? 1 : 0), row + rows - 1));
        Propagate();
    }

    /// <summary>Empties the cells of an area that lie outside the first keepRows rows and keepCols columns.</summary>
    void ClearCells(Sheet sheet, SpillArea area, int keepRows, int keepCols)
    {
        long clock = ++book.Clock;
        for (int j = 0; j < area.Cols; j++)
        {
            var column = sheet.Columns[area.Col + j]!;
            int first = j < keepCols ? keepRows : 0;
            if (j == 0 && first == 0) first = 1;
            if (first >= area.Rows) continue;
            for (int i = first; i < area.Rows; i++)
            {
                int r = area.Row + i;
                // A cell that has been typed over since is no longer the array's to empty.
                if ((column.Flags![r] & (byte)CellFlags.Spilled) == 0) continue;
                column.Write(r, Value.Empty);
                column.ClearDirty(r);
                column.SetState(r, CellFlags.None);
                column.SetSlight(r, false);
            }
            column.TouchRows(area.Row + first, area.Row + area.Rows - 1, clock);
            runs.Add(new Run(sheet, area.Col + j, area.Row + first, area.Row + area.Rows - 1));
            shapesChanged = true;
        }
    }

    void ClearSpill(Sheet sheet, SpillArea area)
    {
        ClearCells(sheet, area, keepRows: 0, keepCols: 0);
        sheet.Spills.Remove(area);
        if (area.ReachedBy != null) SetReachedBy(area, null, tell: false);
    }

    /// <summary>
    /// On hold a formula keeps the file's #SPILL!, and with that the unknown size, whatever is typed beside it and whichever
    /// rows and columns are put in or taken out there (a review of the code, 30 December 2026).
    /// </summary>
    static bool KeepsUnknownSize(Wanting b, Column column) =>
        !b.Sized && column.HasFormula(b.Row) && (column.Flags![b.Row] & FileValueOnHold) == FileValueOnHold;

    /// <summary>
    /// An array formula that had no room is tried again when something in the room it wanted changes. The range stays
    /// on the list until the formula has been worked out again: its empty cells are in doubt for as long.
    /// </summary>
    void WakeWanting(Run run)
    {
        if (run.Sheet.Wanted == null) return;
        // A cell with a formula stands in an array's way whatever the formula gives.
        if (run.Sheet.ColOrNull(run.Col) is { Formulas: { } formulas } && run.Row1 < formulas.Length &&
            formulas.AsSpan(run.Row0, run.Row1 - run.Row0 + 1).IndexOf(0) < 0) return;
        SpansLookedAt += run.Sheet.Wanted.GroupCount;
        foreach (var b in run.Sheet.Wanted.Over(run.Row0, run.Row1, run.Col, run.Col))
        {
            SpansLookedAt++;
            if (!b.Refused) woken.Add(b);
        }
        foreach (var b in woken)
        {
            var column = b.Sheet.Columns[b.Col]!;
            if (KeepsUnknownSize(b, column)) continue;
            if (!b.Sized) DropWanting(b);
            if (!column.HasFormula(b.Row) || column.IsDirty(b.Row)) continue;
            var p = book.Formulas.Definition(column.Formulas![b.Row] - 1).FindPlacement(b.Sheet, b.Col);
            if (p == null) continue;
            MarkCell(p, b.Row);
            // Worked out first, before what reads the cells it may fill now (Recalculate).
            if (opening) reopened.Add((b.Sheet, b.Row, b.Col));
        }
        woken.Clear();
    }
}
