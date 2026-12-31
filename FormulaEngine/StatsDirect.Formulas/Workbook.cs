#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StatsDirect.Formulas;

/// <summary>What the engine knows about a cell besides its value. One byte per cell, kept only in columns that need it.</summary>
[Flags]
internal enum CellFlags : byte
{
    None = 0,
    /// <summary>Must be calculated again before anything reads it.</summary>
    Dirty = 1,
    /// <summary>On the work stack, waiting for cells it reads.</summary>
    Waiting = 2,
    /// <summary>The value came with the file and has not been calculated here since.</summary>
    Saved = 4,
    /// <summary>On hold: it differed from the file's value, or was on hold when the workbook was saved.</summary>
    Held = 8,
    /// <summary>Filled by the array formula of another cell.</summary>
    Spilled = 16,
    /// <summary>
    /// For viewing only: a saved value that has not been confirmed here, a result that this engine does not vouch for,
    /// or a result that reads such a cell.
    /// </summary>
    Unchecked = 32,
    /// <summary>
    /// Was on hold, and the user chose the result worked out here for this session. The choice vouches for nothing
    /// beyond the session: a save still carries the hold (FormulaSession, "holds"). It stays while the formula stays.
    /// </summary>
    Released = 64,
    /// <summary>
    /// It holds a number whose last figure may be another in Excel, or a result that rests on one: a root, the slope of a line, a total of
    /// decimals. A formula that makes a choice by it is looked at more closely (Weighing.cs).
    /// </summary>
    Slight = 128,

    /// <summary>The bits that say where a value stands, as opposed to the two that the calculation uses while it works.</summary>
    State = Saved | Held | Spilled | Unchecked,
}

/// <summary>
/// How Excel reads a formula. A file says which of these each of its formulas is; a formula typed into the worksheet
/// is a dynamic one.
/// </summary>
public enum FormulaKind : byte
{
    /// <summary>Ranges and arrays are worked through element by element, and a result of several values fills the cells below and beside.</summary>
    Dynamic,
    /// <summary>
    /// The formula of earlier Excel versions, and of every formula a file holds without saying more: one value at a
    /// time. A range where one value belongs means its one cell in the formula's own row or column, and of a result of
    /// several values the first is shown.
    /// </summary>
    Ordinary,
    /// <summary>An old array formula (entered with Ctrl+Shift+Enter): worked out as arrays, and filling exactly the range it was entered in.</summary>
    Fixed,
    /// <summary>A formula this engine does not read (a data table, an array formula whose record is damaged): never calculated.</summary>
    NotRead,
}

/// <summary>
/// What a caller may ask about a cell. Usable says whether the value may enter an analysis: calculated here by checked
/// means, or saved in the file and confirmed here, and not waiting to be worked out again. A saved value alone is never
/// enough, and an error never is. It is the answer of Sheet.IsUsable.
/// </summary>
public readonly record struct CellState(bool HasFormula, bool FromFile, bool Held, bool Preview, bool Spilled, bool Usable);

/// <summary>
/// One worksheet column. Numbers, logical values and error codes share one array of doubles; the kind of each cell is a
/// byte beside it. Text, formulas and flags have arrays only in columns that hold any.
/// </summary>
internal sealed class Column(Workbook book)
{
    public const int BlockShift = 8, BlockMask = 255;
    public const byte TaintMask = (byte)(CellFlags.Held | CellFlags.Unchecked);
    const byte WorkMask = (byte)(CellFlags.Dirty | CellFlags.Waiting);
    const double CircularCode = (double)ErrorCode.Circular;
    const double NotCalculatedCode = (double)ErrorCode.Unsupported;

    public double[] Numbers = [];
    public byte[] Kinds = [];
    /// <summary>
    /// The texts, by row. The array reaches only as far as the last row that has held a text, so that a column of
    /// numbers under a heading does not carry a place for a text in every row. Read it only where Kinds says text.
    /// </summary>
    public string?[]? Texts;
    /// <summary>Formula definition number plus one; zero where the cell has no formula.</summary>
    public int[]? Formulas;
    public byte[]? Flags;
    /// <summary>The workbook's clock at the last write into each block of 256 rows, and into the column.</summary>
    public long[] BlockStamps = [];
    public long Stamp;
    public int[]? DirtyInBlock;
    public int DirtyCount, TaintCount, FormulaCount;
    /// <summary>How many cells show #CIRCULAR!, in the column and in each block of 256 rows. No array in a column that has none.</summary>
    public int CircularCount;
    public int[]? CircularInBlock;
    /// <summary>
    /// How many cells hold "not calculated" (#UNSUPPORTED!), in the column and in each block of 256 rows. A formula
    /// that reads such a cell is not calculated either, whatever it would have made of the cell: there is no value
    /// there to work with (EvalContext.ReadCell, EvalContext.Enter).
    /// </summary>
    public int NotCalculatedCount;
    public int[]? NotCalculatedInBlock;
    /// <summary>How many cells are Slight (CellFlags), and what the column is where their last figures are others (Weighing.cs).</summary>
    public int SlightCount;
    public ColumnView? View;

    public int Capacity => Kinds.Length;

    public void Ensure(int rows)
    {
        if (rows <= Kinds.Length) return;
        View = null;
        int n = Math.Max(rows, Math.Max(16, Kinds.Length + (Kinds.Length >> 1)));
        n = Math.Min(Math.Max(n, rows), Sheet.MaxRows);
        Array.Resize(ref Numbers, n);
        Array.Resize(ref Kinds, n);
        if (Formulas != null) Array.Resize(ref Formulas, n);
        if (Flags != null) Array.Resize(ref Flags, n);
        int blocks = ((n - 1) >> BlockShift) + 1;
        Array.Resize(ref BlockStamps, blocks);
        if (DirtyInBlock != null) Array.Resize(ref DirtyInBlock, blocks);
        if (CircularInBlock != null) Array.Resize(ref CircularInBlock, blocks);
        if (NotCalculatedInBlock != null) Array.Resize(ref NotCalculatedInBlock, blocks);
    }

    /// <summary>Makes room for exactly this many rows, where Ensure would take half as much again.</summary>
    public void EnsureExactly(int rows)
    {
        if (rows <= Kinds.Length) return;
        View = null;
        Array.Resize(ref Numbers, rows);
        Array.Resize(ref Kinds, rows);
        if (Formulas != null) Array.Resize(ref Formulas, rows);
        if (Flags != null) Array.Resize(ref Flags, rows);
        int blocks = ((rows - 1) >> BlockShift) + 1;
        Array.Resize(ref BlockStamps, blocks);
        if (DirtyInBlock != null) Array.Resize(ref DirtyInBlock, blocks);
        if (CircularInBlock != null) Array.Resize(ref CircularInBlock, blocks);
        if (NotCalculatedInBlock != null) Array.Resize(ref NotCalculatedInBlock, blocks);
    }

    /// <summary>
    /// Puts empty rows in before a row: what stood there and below moves down. Rows from <paramref name="used"/> on
    /// hold nothing, and neither does what would pass the sheet's last row (the caller has looked). The formula
    /// numbers and the counts are not kept right here: the caller seats every formula anew and calls Recount.
    /// </summary>
    public void InsertRows(int at, int count, int used)
    {
        int live = Math.Min(Kinds.Length, used);
        if (at >= live) return;
        EnsureExactly(Math.Min(Sheet.MaxRows, live + count));
        int moving = Math.Min(live, Sheet.MaxRows - count) - at;
        Open(Numbers, at, count, moving);
        Open(Kinds, at, count, moving);
        if (Flags != null) Open(Flags, at, count, moving);
        if (Texts == null || at >= Texts.Length) return;
        int liveTexts = Math.Min(Texts.Length, live);
        if (liveTexts + count > Texts.Length) Array.Resize(ref Texts, Math.Min(Sheet.MaxRows, liveTexts + count));
        Open(Texts, at, count, Math.Min(liveTexts, Sheet.MaxRows - count) - at);
    }

    static void Open<T>(T[] cells, int at, int count, int moving)
    {
        if (moving > 0) Array.Copy(cells, at, cells, at + count, moving);
        Array.Clear(cells, at, Math.Min(count, cells.Length - at));
    }

    /// <summary>Takes rows out: what stood below moves up. As with InsertRows, the caller sets the rest right.</summary>
    public void DeleteRows(int at, int count)
    {
        Close(Numbers, at, count);
        Close(Kinds, at, count);
        if (Flags != null) Close(Flags, at, count);
        if (Texts != null) Close(Texts, at, count);
    }

    static void Close<T>(T[] cells, int at, int count)
    {
        if (at >= cells.Length) return;
        int end = Math.Min(at + count, cells.Length), tail = cells.Length - end;
        if (tail > 0) Array.Copy(cells, end, cells, at, tail);
        Array.Clear(cells, at + tail, end - at);
    }

    /// <summary>
    /// Counts again what the column keeps counts of, after its cells have been moved as a block, and says that
    /// every part of it has changed. The count of formulas is set by whoever seats them.
    /// </summary>
    public void Recount(long clock)
    {
        Array.Fill(BlockStamps, clock);
        Stamp = clock;
        View = null;
        int blocks = BlockStamps.Length, dirty = 0, taint = 0, slight = 0;
        if (Flags != null)
        {
            DirtyInBlock ??= new int[blocks];
            Array.Clear(DirtyInBlock);
            var flags = Flags;
            for (int r = 0; r < flags.Length; r++)
            {
                byte f = flags[r];
                if (f == 0) continue;
                if ((f & (byte)CellFlags.Waiting) != 0) flags[r] = f = (byte)(f & ~(byte)CellFlags.Waiting);
                if ((f & (byte)CellFlags.Dirty) != 0) { dirty++; DirtyInBlock[r >> BlockShift]++; }
                if ((f & TaintMask) != 0) taint++;
                if ((f & (byte)CellFlags.Slight) != 0) slight++;
            }
        }
        DirtyCount = dirty;
        TaintCount = taint;
        SlightCount = slight;
        int circular = 0, notCalculated = 0;
        if (CircularInBlock != null) Array.Clear(CircularInBlock);
        if (NotCalculatedInBlock != null) Array.Clear(NotCalculatedInBlock);
        var kinds = Kinds;
        var numbers = Numbers;
        for (int r = 0; r < kinds.Length; r++)
        {
            if (kinds[r] != (byte)ValueKind.Error) continue;
            if (numbers[r] == CircularCode) { circular++; (CircularInBlock ??= new int[blocks])[r >> BlockShift]++; }
            else if (numbers[r] >= NotCalculatedCode) { notCalculated++; (NotCalculatedInBlock ??= new int[blocks])[r >> BlockShift]++; }
        }
        book.CircularCells += circular - CircularCount;
        CircularCount = circular;
        NotCalculatedCount = notCalculated;
    }

    /// <summary>Whether any of these rows holds a value, a formula, or a mark that a cell keeps (on hold, from the file, filled by an array).</summary>
    public bool HoldsAnything(int row0, int row1)
    {
        int last = Math.Min(row1, Kinds.Length - 1);
        for (int r = row0; r <= last; r++)
        {
            if (Kinds[r] != (byte)ValueKind.Empty) return true;
            if (Formulas != null && Formulas[r] != 0) return true;
            if (Flags != null && (Flags[r] & ~WorkMask) != 0) return true;
        }
        return false;
    }

    /// <summary>A copy of the cells of some rows, for putting back: values and the marks a cell keeps. The formulas are kept apart, as text.</summary>
    public AtticCells Take(int col, int at, int count)
    {
        var cells = new AtticCells { Col = col, Numbers = Numbers.AsSpan(at, count).ToArray(), Kinds = Kinds.AsSpan(at, count).ToArray() };
        if (Texts != null && at < Texts.Length) cells.Texts = Texts.AsSpan(at, Math.Min(count, Texts.Length - at)).ToArray();
        if (Flags != null)
        {
            cells.Flags = Flags.AsSpan(at, count).ToArray();
            for (int i = 0; i < count; i++) cells.Flags[i] &= unchecked((byte)~WorkMask);
        }
        return cells;
    }

    /// <summary>Puts cells back in rows that hold nothing. As with InsertRows, the caller sets the counts right.</summary>
    public void PutBack(int at, AtticCells cells)
    {
        int count = cells.Kinds.Length;
        EnsureExactly(at + count);
        cells.Numbers.CopyTo(Numbers, at);
        cells.Kinds.CopyTo(Kinds, at);
        if (cells.Texts != null)
        {
            if (Texts == null || Texts.Length < at + cells.Texts.Length) Array.Resize(ref Texts, at + cells.Texts.Length);
            cells.Texts.CopyTo(Texts, at);
        }
        if (cells.Flags != null)
        {
            EnsureFlags();
            cells.Flags.CopyTo(Flags!, at);
        }
    }

    /// <summary>The column leaves the worksheet for a while: its formulas are kept apart as text, and nothing in it waits to be calculated.</summary>
    public void PutAway()
    {
        if (Formulas != null) Array.Clear(Formulas);
        FormulaCount = 0;
        if (Flags != null)
            for (int r = 0; r < Flags.Length; r++) Flags[r] &= unchecked((byte)~WorkMask);
        if (DirtyInBlock != null) Array.Clear(DirtyInBlock);
        DirtyCount = 0;
    }

    /// <summary>Gives back the room that growing left over, once a file has been read.</summary>
    public void Trim(int rows)
    {
        rows = Math.Max(rows, 1);
        if (Kinds.Length <= rows + (rows >> 4) + 16) return;
        View = null;
        Array.Resize(ref Numbers, rows);
        Array.Resize(ref Kinds, rows);
        if (Texts != null && Texts.Length > rows) Array.Resize(ref Texts, rows);
        if (Formulas != null) Array.Resize(ref Formulas, rows);
        if (Flags != null) Array.Resize(ref Flags, rows);
        int blocks = ((rows - 1) >> BlockShift) + 1;
        Array.Resize(ref BlockStamps, blocks);
        if (DirtyInBlock != null) Array.Resize(ref DirtyInBlock, blocks);
        if (CircularInBlock != null) Array.Resize(ref CircularInBlock, blocks);
        if (NotCalculatedInBlock != null) Array.Resize(ref NotCalculatedInBlock, blocks);
    }

    public void EnsureFlags()
    {
        Flags ??= new byte[Kinds.Length];
        DirtyInBlock ??= new int[BlockStamps.Length];
    }

    public void EnsureFormulas()
    {
        Formulas ??= new int[Kinds.Length];
        EnsureFlags();
    }

    public void Touch(int row, long clock)
    {
        BlockStamps[row >> BlockShift] = clock;
        Stamp = clock;
        View?.Forget(row, row);
    }

    public void TouchRows(int row0, int row1, long clock)
    {
        for (int b = row0 >> BlockShift; b <= row1 >> BlockShift; b++) BlockStamps[b] = clock;
        Stamp = clock;
        View?.Forget(row0, row1);
    }

    /// <summary>Whether anything in these rows has been written since the given moment.</summary>
    public bool ChangedSince(long clock, int row0, int row1)
    {
        if (Stamp <= clock) return false;
        int last = Math.Min(row1 >> BlockShift, BlockStamps.Length - 1);
        for (int b = row0 >> BlockShift; b <= last; b++)
            if (BlockStamps[b] > clock) return true;
        return false;
    }

    public Value Read(int row) => (ValueKind)Kinds[row] switch
    {
        ValueKind.Number => Value.Num(Numbers[row]),
        ValueKind.Text => Value.Str(Texts![row]!),
        ValueKind.Boolean => Value.Bool(Numbers[row] != 0),
        ValueKind.Error => Value.Err((ErrorCode)(int)Numbers[row]),
        _ => Value.Empty,
    };

    /// <summary>
    /// Some cell here has held a number less than the least that keeps all its figures (Value.SmallestKept). Excel takes it for 0. What reads such a
    /// cell is for viewing only: what is left of the number may be wrong in every figure.
    /// </summary>
    public bool HasLeast;

    public static bool IsLeast(double x) => x != 0 && Math.Abs(x) < Value.SmallestKept;
    public bool IsLeast(int row) => Kinds[row] == (byte)ValueKind.Number && IsLeast(Numbers[row]);

    /// <summary>Whether any cell of the column can make what reads it one for viewing only, and whether this one does.</summary>
    public bool AnyDoubt => TaintCount != 0 || HasLeast;
    public bool InDoubt(int row) => (Flags != null && (Flags[row] & TaintMask) != 0) || (HasLeast && IsLeast(row));

    public void Write(int row, in Value v)
    {
        if (v.Kind == ValueKind.Number && IsLeast(v.Number)) HasLeast = true;
        if (CircularCount != 0 && IsCircular(row)) CountCircular(row, -1);
        if (NotCalculatedCount != 0 && IsNotCalculated(row)) CountNotCalculated(row, -1);
        if (Texts != null && Kinds[row] == (byte)ValueKind.Text) Texts[row] = null;
        Kinds[row] = (byte)v.Kind;
        Numbers[row] = v.Number;
        if (v.Kind == ValueKind.Text)
        {
            if (Texts == null || row >= Texts.Length)
                Array.Resize(ref Texts, Math.Min(Kinds.Length, Math.Max(row + 1, (Texts?.Length ?? 0) + ((Texts?.Length ?? 0) >> 1))));
            Texts[row] = v.Text;
        }
        else if (v.Kind == ValueKind.Error && v.Number == CircularCode) CountCircular(row, 1);
        else if (v.Kind == ValueKind.Error && v.Number >= NotCalculatedCode) CountNotCalculated(row, 1);
    }

    /// <summary>"Not calculated", or one of Excel's errors that this engine has no rule for (ErrorCode): whatever reads the cell is not calculated.</summary>
    public bool IsNotCalculated(int row) => Kinds[row] == (byte)ValueKind.Error && Numbers[row] >= NotCalculatedCode;

    void CountNotCalculated(int row, int by)
    {
        (NotCalculatedInBlock ??= new int[BlockStamps.Length])[row >> BlockShift] += by;
        NotCalculatedCount += by;
    }

    /// <summary>Whether any cell in these rows holds "not calculated".</summary>
    public bool AnyNotCalculated(int row0, int row1)
    {
        if (NotCalculatedCount == 0) return false;
        if (row1 >= Kinds.Length) row1 = Kinds.Length - 1;
        var counts = NotCalculatedInBlock!;
        for (int b = row0 >> BlockShift; b <= row1 >> BlockShift; b++)
        {
            if (counts[b] == 0) continue;
            int first = b << BlockShift, lo = Math.Max(row0, first), hi = Math.Min(row1, first + BlockMask);
            for (int r = lo; r <= hi; r++)
                if (IsNotCalculated(r)) return true;
        }
        return false;
    }

    public bool IsCircular(int row) => Kinds[row] == (byte)ValueKind.Error && Numbers[row] == CircularCode;

    void CountCircular(int row, int by)
    {
        (CircularInBlock ??= new int[BlockStamps.Length])[row >> BlockShift] += by;
        CircularCount += by;
        book.CircularCells += by;
    }

    /// <summary>
    /// Whether any cell in these rows shows #CIRCULAR! and is not waiting to be worked out again. (One that waits may
    /// turn out differently: the ring it was in may just have been broken.)
    /// </summary>
    public bool AnyCircular(int row0, int row1)
    {
        if (CircularCount == 0) return false;
        if (row1 >= Kinds.Length) row1 = Kinds.Length - 1;
        var counts = CircularInBlock!;
        var flags = Flags;
        for (int b = row0 >> BlockShift; b <= row1 >> BlockShift; b++)
        {
            if (counts[b] == 0) continue;
            int first = b << BlockShift, lo = Math.Max(row0, first), hi = Math.Min(row1, first + BlockMask);
            for (int r = lo; r <= hi; r++)
                if (IsCircular(r) && (flags == null || (flags[r] & (byte)CellFlags.Dirty) == 0)) return true;
        }
        return false;
    }

    public bool Same(int row, in Value v)
    {
        if (Kinds[row] != (byte)v.Kind) return false;
        return v.Kind == ValueKind.Text
            ? string.Equals(Texts![row], v.Text, StringComparison.Ordinal)
            : BitConverter.DoubleToInt64Bits(Numbers[row]) == BitConverter.DoubleToInt64Bits(v.Number);
    }

    public bool IsDirty(int row) => Flags != null && (Flags[row] & (byte)CellFlags.Dirty) != 0;
    public bool HasFormula(int row) => Formulas != null && Formulas[row] != 0;
    public CellFlags State(int row) => Flags == null ? CellFlags.None : (CellFlags)Flags[row] & CellFlags.State;

    /// <summary>Marks a cell for calculation. False when it was marked already.</summary>
    public bool SetDirty(int row)
    {
        if ((Flags![row] & (byte)CellFlags.Dirty) != 0) return false;
        Flags[row] |= (byte)CellFlags.Dirty;
        DirtyInBlock![row >> BlockShift]++;
        DirtyCount++;
        return true;
    }

    public void ClearDirty(int row)
    {
        byte f = Flags![row];
        if ((f & WorkMask) == 0) return;
        Flags[row] = (byte)(f & ~WorkMask);
        if ((f & (byte)CellFlags.Dirty) == 0) return;
        DirtyInBlock![row >> BlockShift]--;
        DirtyCount--;
    }

    /// <summary>Sets where the cell's value stands, leaving the calculation's own two bits alone.</summary>
    public void SetState(int row, CellFlags state)
    {
        byte old = Flags![row];
        byte now = (byte)((old & (WorkMask | (byte)(CellFlags.Released | CellFlags.Slight))) | (byte)(state & CellFlags.State));
        if (old == now) return;
        bool was = (old & TaintMask) != 0, isNow = (now & TaintMask) != 0;
        if (was != isNow) TaintCount += isNow ? 1 : -1;
        Flags[row] = now;
    }

    /// <summary>Says of a cell whether it is Slight.</summary>
    public void SetSlight(int row, bool on)
    {
        if (Flags == null)
        {
            if (!on) return;
            EnsureFlags();
        }
        if ((Flags![row] & (byte)CellFlags.Slight) != 0 == on) return;
        Flags[row] ^= (byte)CellFlags.Slight;
        SlightCount += on ? 1 : -1;
    }

    public bool AnySlight(int row0, int row1)
    {
        if (SlightCount == 0) return false;
        row1 = Math.Min(row1, Kinds.Length - 1);
        return row0 <= row1 && Flags.AsSpan(row0, row1 - row0 + 1).IndexOfAnyInRange((byte)CellFlags.Slight, byte.MaxValue) >= 0;
    }

    /// <summary>Whether any cell in these rows waits for calculation.</summary>
    public bool AnyDirty(int row0, int row1)
    {
        if (DirtyCount == 0) return false;
        if (row1 >= Kinds.Length) row1 = Kinds.Length - 1;
        if (row0 > row1) return false;
        var flags = Flags!;
        var counts = DirtyInBlock!;
        for (int b = row0 >> BlockShift; b <= row1 >> BlockShift; b++)
        {
            if (counts[b] == 0) continue;
            int from = Math.Max(row0, b << BlockShift), to = Math.Min(row1, (b << BlockShift) | BlockMask);
            if (from == b << BlockShift && to == ((b << BlockShift) | BlockMask)) return true;
            for (int r = from; r <= to; r++)
                if ((flags[r] & (byte)CellFlags.Dirty) != 0) return true;
        }
        return false;
    }

    /// <summary>The first row at or after the given one, and no later than the last, that waits for calculation; -1 when none.</summary>
    public int NextDirty(int row, int last)
    {
        if (DirtyCount == 0) return -1;
        if (last >= Kinds.Length) last = Kinds.Length - 1;
        var flags = Flags!;
        var counts = DirtyInBlock!;
        while (row <= last)
        {
            int b = row >> BlockShift;
            if (counts[b] == 0) { row = (b + 1) << BlockShift; continue; }
            int to = Math.Min(last, (b << BlockShift) | BlockMask);
            for (; row <= to; row++)
                if ((flags[row] & (byte)CellFlags.Dirty) != 0) return row;
        }
        return -1;
    }
}

/// <summary>A set of row numbers kept as runs. A formula filled down a column is one run.</summary>
internal sealed class IntervalSet
{
    int[] starts = new int[2], ends = new int[2];
    int count;

    public int Count => count;
    public int Start(int i) => starts[i];
    public int End(int i) => ends[i];
    public int First => count == 0 ? int.MaxValue : starts[0];
    public int Last => count == 0 ? -1 : ends[count - 1];

    public long TotalRows
    {
        get { long n = 0; for (int i = 0; i < count; i++) n += ends[i] - starts[i] + 1; return n; }
    }

    /// <summary>The first run that ends at or after the row; Count when there is none.</summary>
    public int FirstEndingAtOrAfter(int row)
    {
        if (count == 0 || ends[count - 1] < row) return count;
        if (ends[0] >= row) return 0;
        int lo = 0, hi = count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (ends[mid] < row) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    public bool Contains(int row)
    {
        int i = FirstEndingAtOrAfter(row);
        return i < count && starts[i] <= row;
    }

    public void Add(int row)
    {
        if (count == 0) { InsertAt(0, row, row); return; }
        int last = count - 1;
        if (row == ends[last] + 1) { ends[last] = row; return; }
        if (row > ends[last]) { InsertAt(count, row, row); return; }
        int i = FirstEndingAtOrAfter(row);
        if (starts[i] <= row) return;
        bool joinsPrevious = i > 0 && ends[i - 1] == row - 1, joinsNext = starts[i] == row + 1;
        if (joinsPrevious && joinsNext) { ends[i - 1] = ends[i]; RemoveAt(i); }
        else if (joinsPrevious) ends[i - 1] = row;
        else if (joinsNext) starts[i] = row;
        else InsertAt(i, row, row);
    }

    /// <summary>Adds a run of rows. Runs that it touches or overlaps become one with it.</summary>
    public void AddRun(int start, int end)
    {
        if (count == 0 || start > ends[count - 1] + 1) { InsertAt(count, start, end); return; }
        if (start == ends[count - 1] + 1) { ends[count - 1] = end; return; }
        int i = FirstEndingAtOrAfter(start - 1);
        if (i == count || starts[i] > end + 1) { InsertAt(i, start, end); return; }
        int j = i, last = end;
        while (j < count && starts[j] <= end + 1) last = Math.Max(last, ends[j++]);
        starts[i] = Math.Min(start, starts[i]);
        ends[i] = last;
        int removed = j - i - 1;
        if (removed == 0) return;
        Array.Copy(starts, j, starts, i + 1, count - j);
        Array.Copy(ends, j, ends, i + 1, count - j);
        count -= removed;
    }

    public void Remove(int row)
    {
        int i = FirstEndingAtOrAfter(row);
        if (i >= count || starts[i] > row) return;
        if (starts[i] == row && ends[i] == row) RemoveAt(i);
        else if (starts[i] == row) starts[i]++;
        else if (ends[i] == row) ends[i]--;
        else { int end = ends[i]; ends[i] = row - 1; InsertAt(i + 1, row + 1, end); }
    }

    void InsertAt(int i, int start, int end)
    {
        if (count == starts.Length) { Array.Resize(ref starts, count * 2); Array.Resize(ref ends, count * 2); }
        Array.Copy(starts, i, starts, i + 1, count - i);
        Array.Copy(ends, i, ends, i + 1, count - i);
        starts[i] = start; ends[i] = end; count++;
    }

    void RemoveAt(int i)
    {
        count--;
        Array.Copy(starts, i + 1, starts, i, count - i);
        Array.Copy(ends, i + 1, ends, i, count - i);
    }
}

public sealed class Sheet
{
    public const int MaxRows = 1_048_576, MaxColumns = 16_384;

    public Workbook Workbook { get; }
    /// <summary>The worksheet's name, and its place among the worksheets counted from zero. Workbook.RenameSheet changes the one; adding and removing worksheets changes the other.</summary>
    public string Name { get; internal set; }
    public int Index { get; internal set; }
    /// <summary>A number the worksheet keeps whatever its name and its place: what is kept by worksheet is kept by this.</summary>
    internal readonly int Id;
    /// <summary>The worksheet's formulas as text, while the worksheet is out of the workbook (Workbook.TakeOutSheet); null while it is in.</summary>
    internal List<FormulaPiece>? Shelf;
    /// <summary>The worksheet has been deleted.</summary>
    internal bool Gone;
    /// <summary>The names that belong to this worksheet alone, and what each refers to; null when it has none (Workbook.DefineName).</summary>
    internal Dictionary<string, string>? Names;
    /// <summary>One more than the last row and column that have held anything.</summary>
    public int RowCount { get; internal set; }
    public int ColumnCount { get; internal set; }

    internal Column?[] Columns = new Column?[8];
    internal readonly SpillAreas Spills = new();
    /// <summary>The empty cells in doubt beside array formulas without a result (Calculator.SettleDoubt), and the ranges of those without room. Null when there are none.</summary>
    internal SpanIndex<DoubtRoom>? Rooms;
    internal SpanIndex<Calculator.Wanting>? Wanted;
    /// <summary>Who reads each column of this sheet. See <see cref="Calculator"/>.</summary>
    internal DependentsOfColumn?[] Dependents = new DependentsOfColumn?[8];
    internal readonly List<Dependent> DependentsOfManyColumns = [];
    /// <summary>The changes to this sheet's rows and columns that stand, oldest first, and those taken back, for making again.</summary>
    internal readonly List<StructureRecord> StructureDone = [], StructureUndone = [];

    /// <summary>
    /// The rows that are hidden, and whether a filter is at work on the worksheet: what SUBTOTAL and AGGREGATE leave
    /// out. The engine is told this and never guesses. Until it has been told, and again once rows have been put in or
    /// taken out, HiddenRowsKnown is false and a formula that turns on hidden rows is not calculated.
    /// </summary>
    internal IntervalSet? HiddenRows;
    internal bool Filtered;
    public bool HiddenRowsKnown { get; private set; }

    /// <summary>
    /// Tells the engine which rows of the worksheet are hidden: runs from a first row to a last one, counted from
    /// zero, in any order; and whether a filter is at work on the worksheet. Formulas that turn on it are worked out
    /// again at the next Recalculate.
    /// </summary>
    public void SetHiddenRows(IReadOnlyList<(int First, int Last)> runs, bool filtered)
    {
        IntervalSet? hidden = null;
        foreach (var (first, last) in runs)
        {
            if (first < 0 || last < first || last >= MaxRows) throw new ArgumentOutOfRangeException(nameof(runs));
            (hidden ??= new IntervalSet()).AddRun(first, last);
        }
        bool same = HiddenRowsKnown && Filtered == filtered && (hidden?.Count ?? 0) == (HiddenRows?.Count ?? 0);
        for (int i = 0; same && hidden != null && i < hidden.Count; i++)
            same = hidden.Start(i) == HiddenRows!.Start(i) && hidden.End(i) == HiddenRows.End(i);
        HiddenRows = hidden;
        Filtered = filtered;
        HiddenRowsKnown = true;
        // What a file is opened with is what its saved results were worked out under: nothing is out of date then.
        if (!same && !Workbook.Loading) Workbook.SubtotalsStale = true;
    }

    /// <summary>Rows have moved: only the worksheet's keeper can say which rows are hidden now.</summary>
    internal void ForgetHiddenRows()
    {
        if (!HiddenRowsKnown) return;
        HiddenRows = null;
        Filtered = false;
        HiddenRowsKnown = false;
        Workbook.SubtotalsStale = true;
    }

    internal Sheet(Workbook workbook, string name, int index, int id) { Workbook = workbook; Name = name; Index = index; Id = id; }

    /// <summary>A worksheet that has been deleted, or is out of the workbook, takes no edits: nothing would hear of them.</summary>
    void InWorkbook()
    {
        if (Gone || Shelf != null) throw new InvalidOperationException("The worksheet is not in the workbook.");
    }

    internal Column Col(int col)
    {
        if (col >= Columns.Length) Array.Resize(ref Columns, Math.Min(MaxColumns, Math.Max(col + 1, Columns.Length * 2)));
        if (col >= ColumnCount) ColumnCount = col + 1;
        return Columns[col] ??= new Column(Workbook);
    }

    internal Column? ColOrNull(int col) => col < Columns.Length ? Columns[col] : null;

    internal void Extend(int row) { if (row >= RowCount) RowCount = row + 1; }

    public Value GetValue(int row, int col)
    {
        var column = ColOrNull(col);
        return column == null || row >= column.Capacity ? Value.Empty : column.Read(row);
    }

    /// <summary>The cell's number, or NaN when it holds anything else.</summary>
    public double GetNumber(int row, int col)
    {
        var column = ColOrNull(col);
        return column != null && row < column.Capacity && column.Kinds[row] == (byte)ValueKind.Number ? column.Numbers[row] : double.NaN;
    }

    public bool HasFormula(int row, int col)
    {
        var column = ColOrNull(col);
        return column != null && row < column.Capacity && column.HasFormula(row);
    }

    /// <summary>The cell's formula without the equals sign, as it reads in that cell; null when it has none.</summary>
    public string? GetFormula(int row, int col)
    {
        var column = ColOrNull(col);
        if (column == null || row >= column.Capacity || !column.HasFormula(row)) return null;
        return StructureText.Shown(Workbook.Formulas.Definition(column.Formulas![row] - 1).TextAt(row, col));
    }

    /// <summary>
    /// The cell's formula as the engine keeps it: with what it remembers of references that deleted rows or columns
    /// took away (Memo), so that taking the deletion back gives them back.
    /// </summary>
    internal string? GetFormulaKept(int row, int col)
    {
        var column = ColOrNull(col);
        if (column == null || row >= column.Capacity || !column.HasFormula(row)) return null;
        return Workbook.Formulas.Definition(column.Formulas![row] - 1).TextAt(row, col);
    }

    /// <summary>How the cell's formula is read; null when the cell has no formula.</summary>
    public FormulaKind? GetFormulaKind(int row, int col)
    {
        var column = ColOrNull(col);
        if (column == null || row >= column.Capacity || !column.HasFormula(row)) return null;
        return Workbook.Formulas.Definition(column.Formulas![row] - 1).Kind;
    }

    public CellState GetState(int row, int col)
    {
        var column = ColOrNull(col);
        if (column?.Flags == null || row >= column.Capacity) return new CellState(false, false, false, false, false, IsUsable(row, col));
        var f = (CellFlags)column.Flags[row];
        return new CellState(column.HasFormula(row), (f & CellFlags.Saved) != 0, (f & CellFlags.Held) != 0,
            (f & CellFlags.Unchecked) != 0, (f & CellFlags.Spilled) != 0, IsUsable(row, col));
    }

    /// <summary>Whether the cell's value may enter an analysis. An error value never may.</summary>
    public bool IsUsable(int row, int col)
    {
        var column = ColOrNull(col);
        if (column == null || row >= column.Capacity) return Workbook.Calc.Rooms == 0 || !Workbook.Calc.InRoom(this, row, col);
        if (column.Kinds[row] == (byte)ValueKind.Error) return false;
        if (column.Flags != null)
        {
            byte f = column.Flags[row];
            if ((f & (Column.TaintMask | (byte)CellFlags.Dirty)) != 0) return false;
            // A change marks the results that depend on it only when the calculation starts. Until one has run to its
            // end, no result counts as the result of what the workbook holds now (Calculator.Pending).
            if (Workbook.Calc.Pending && ((f & (byte)CellFlags.Spilled) != 0 || column.HasFormula(row))) return false;
        }
        // An empty cell that an array formula without room wants is no blank to rely on (Calculator.InRoom).
        return column.Kinds[row] != 0 || Workbook.Calc.Rooms == 0 || !Workbook.Calc.InRoom(this, row, col);
    }

    public void SetNumber(int row, int col, double number) => SetValue(row, col, Value.Num(number));
    public void SetText(int row, int col, string text) => SetValue(row, col, Value.Str(text));
    public void SetBoolean(int row, int col, bool value) => SetValue(row, col, Value.Bool(value));
    public void Clear(int row, int col) => SetValue(row, col, Value.Empty);

    /// <summary>Puts a plain value into a cell, as typing does. What reads the cell is calculated again at the next Recalculate.</summary>
    public void SetValue(int row, int col, in Value value)
    {
        if ((uint)row >= MaxRows || (uint)col >= MaxColumns) throw new ArgumentOutOfRangeException(nameof(row));
        if (value.Kind > ValueKind.Error) throw new ArgumentException("A cell holds one value.", nameof(value));
        InWorkbook();
        if (value.IsEmpty && (col >= Columns.Length || Columns[col] == null || row >= Columns[col]!.Capacity)) return;
        var column = Col(col);
        column.Ensure(row + 1);
        bool plain = column.Flags == null || (column.Flags[row] == 0 && !column.HasFormula(row));
        if (plain && column.Same(row, value)) return;
        if (!plain) Unseat(column, row, col);
        column.Write(row, value);
        column.Touch(row, ++Workbook.Clock);
        if (!value.IsEmpty) Extend(row);
        if (!Workbook.Loading) Workbook.Calc.CellChanged(this, row, col);
    }

    /// <summary>
    /// A result as the page holds it for a cell in the range of a formula that is not read (a data table's), told in
    /// the same edit as the formula: the cell stays the formula's own and for viewing only, as when a file is read.
    /// </summary>
    internal void SetResultInRange(int row, int col, in Value value)
    {
        InWorkbook();
        var column = Col(col);
        column.Ensure(row + 1);
        if (column.Same(row, value)) return;
        column.Write(row, value);
        column.Touch(row, ++Workbook.Clock);
        if (!value.IsEmpty) Extend(row);
        if (!Workbook.Loading) Workbook.Calc.CellChanged(this, row, col);
    }

    /// <summary>Puts a formula into a cell, with or without the leading equals sign, read as a formula typed today is: a dynamic array formula.</summary>
    public void SetFormula(int row, int col, string text) => PlaceFormula(row, col, Memo.Outside(text), default, hasSaved: false, held: false, FormulaKind.Dynamic, 1, 1);

    /// <summary>
    /// Puts a formula into a cell as an edit does, read as the kind says. An old array formula comes with the size of
    /// the range it fills: the cells of that range become its own, whatever plain values they held, as when the
    /// formula is entered over a selected range. Where that range holds another formula or part of another array, or
    /// is off the sheet, the formula is not read.
    /// </summary>
    public void SetFormula(int row, int col, string text, FormulaKind kind, int rows = 1, int cols = 1)
    {
        bool sized = kind == FormulaKind.Fixed || kind == FormulaKind.NotRead;
        PlaceFormula(row, col, Memo.Outside(text), default, hasSaved: false, held: false, kind, sized ? rows : 1, sized ? cols : 1);
    }

    /// <summary>
    /// A formula as a file holds it: with the result Excel saved, and perhaps the mark of a result on hold. A saved
    /// result is shown as it is, for viewing only, until <see cref="Workbook.VerifySaved"/> has confirmed it or one of
    /// its inputs changes. A result on hold that comes with a value keeps that value and is not worked out; one that
    /// comes without (StatsDirect saves none for a result on hold) is worked out here and stays on hold.
    /// The kind says how Excel reads the formula. An old array formula comes with the size of the range it fills, and
    /// fills exactly that. A dynamic one may come with the size of the range it filled when the file was saved; the
    /// cells of that range, loaded before as plain cells, then belong to the formula, and a result of another size is
    /// a difference from the file.
    /// </summary>
    public void LoadFormula(int row, int col, ReadOnlySpan<char> text, in Value saved, bool hasSaved, bool held = false,
        FormulaKind kind = FormulaKind.Dynamic, int rows = 1, int cols = 1) =>
        PlaceFormula(row, col, Memo.Outside(text), saved, hasSaved, held, kind, rows, cols);

    void PlaceFormula(int row, int col, ReadOnlySpan<char> text, in Value saved, bool hasSaved, bool held, FormulaKind kind, int rows, int cols, bool refused = false)
    {
        if ((uint)row >= MaxRows || (uint)col >= MaxColumns) throw new ArgumentOutOfRangeException(nameof(row));
        InWorkbook();
        var column = Col(col);
        column.Ensure(row + 1);
        column.EnsureFormulas();
        // While a file is read, the ranges its formulas say they fill wait until every cell is there, and are settled
        // together (Workbook.SettleClaims): which cells a formula may take as its own must not turn on the order in
        // which the file lists them.
        bool waits = Workbook.Loading && !Workbook.Settling;
        // A formula given again for the same cell stands in place of the first, range and all.
        if (waits && Workbook.Claims.Count != 0) Workbook.Claims.Remove((this, row, col));
        Unseat(column, row, col);
        bool onSheet = rows >= 1 && cols >= 1 && row + rows <= MaxRows && col + cols <= MaxColumns;
        long cells = rows * (long)cols;
        // A range of more cells than an array may fill is no array's to fill. One that a file names is refused, with
        // what it holds, when the file has been read (SettleClaims).
        bool fills = onSheet && cells > 1 && (waits || (cells <= RangeArea.MostToFill && FreeForArray(row, col, rows, cols)));
        // An old array formula fills exactly the range the file names. One whose range cannot be held as an array, or
        // is not its own to fill, is not read.
        if (kind == FormulaKind.Fixed && (!onSheet || cells > RangeArea.MostToFill || (cells > 1 && !fills))) kind = FormulaKind.NotRead;
        // A range that is not the formula's own, or runs off the worksheet, belongs to the formula all the same: a
        // result may stand in any cell of it, so none that is empty is a blank to rely on.
        if (cells > 1 && (refused || (kind == FormulaKind.NotRead && !fills) || (!onSheet && kind == FormulaKind.Dynamic)))
        {
            kind = FormulaKind.NotRead;
            refused = true;
            rows = Math.Clamp(rows, 1, MaxRows - row);
            cols = Math.Clamp(cols, 1, MaxColumns - col);
        }
        // A formula that is not read (a data table, an array formula too large to hold) keeps the range the file gives
        // it, with the results saved there or with none. The cells are its own all the same: nothing here vouches for
        // them, so they are for viewing only, and whatever reads one of them is too. Left as plain cells, saved results
        // would pass for numbers typed in, and cells saved without a result (StatsDirect saves none) for empty ones.
        // A dynamic array formula read from a file has the range the file names even where the file saved no result
        // (StatsDirect saves none): the cells are the formula's own until it has been worked out, and stay so, saying
        // not calculated, if it cannot be.
        fills &= !refused && (kind == FormulaKind.Fixed || kind == FormulaKind.NotRead || (kind == FormulaKind.Dynamic && (hasSaved || Workbook.Loading)));
        // The very formula that stood in this cell before something else was put there: Undo brought it back, and it is
        // again all that it was.
        var mark = CellFlags.None;
        if (!Workbook.Loading && Workbook.Replaced.Find(this, row, col, text, kind, out string kept, out mark)) text = kept;
        var definition = Workbook.Formulas.Intern(text, this, row, col, kind, rows, cols, refused);
        column.Formulas![row] = definition.Id + 1;
        column.FormulaCount++;
        Workbook.Formulas.CellCount++;
        var placement = definition.Place(this, col);
        placement.Rows.Add(row);
        Workbook.Calc.RowAdded(placement, row);
        Extend(row);
        var state = held ? CellFlags.Held : mark & CellFlags.Held;
        if (hasSaved)
        {
            column.Write(row, saved);
            state |= CellFlags.Saved | CellFlags.Unchecked;
            if (saved.IsError && saved.Error == ErrorCode.Spill) Workbook.Calc.SavedWithoutRoom(this, row, col);
        }
        else column.Write(row, Value.Empty);
        column.SetState(row, state);
        if ((mark & CellFlags.Released) != 0) column.Flags![row] |= (byte)CellFlags.Released;
        column.Touch(row, ++Workbook.Clock);
        if (!hasSaved) Workbook.Calc.MarkCell(placement, row);
        else
        {
            placement.AllDirty = false;         // this cell is not marked for calculation
            if (!Workbook.Loading) Workbook.Calc.CellChanged(this, row, col);
        }
        // Otherwise it is entered, and its readers told, when the formula is worked out (Calculator.Store).
        if (refused && (hasSaved || Workbook.Loading)) Workbook.Calc.RangeRefused(this, row, col, rows, cols);
        if (!fills) return;
        if (waits) { Workbook.Claims[(this, row, col)] = (rows, cols); return; }
        // From a file the cells of the range already hold the array's values, and only have to be marked as its own.
        // Entered by an edit, the formula takes the range over: what plain values stood there go, their readers are
        // told, and the array is written into the room as any new array is.
        // A formula that is not read fills nothing: its range is marked, and says not calculated once it is worked out.
        if (hasSaved || Workbook.Loading || kind == FormulaKind.NotRead)
        {
            Workbook.Calc.LoadSpill(this, row, col, rows, cols);
            if (!Workbook.Loading) Workbook.Calc.RangeTaken(this, row, col, rows, cols);
        }
        else EmptyForArray(row, col, rows, cols);
    }

    /// <summary>Empties the cells an array formula is about to fill, other than its own.</summary>
    void EmptyForArray(int row, int col, int rows, int cols)
    {
        for (int j = 0; j < cols; j++)
        {
            var column = ColOrNull(col + j);
            if (column == null) continue;
            int last = Math.Min(row + rows, column.Capacity) - 1;
            for (int r = row + (j == 0 ? 1 : 0); r <= last; r++)
                if (column.Kinds[r] != (byte)ValueKind.Empty || (column.Flags != null && column.Flags[r] != 0)) SetValue(r, col + j, Value.Empty);
        }
    }

    /// <summary>Whether the cells a formula is said to fill, other than its own, hold no formula and belong to no other array.</summary>
    bool FreeForArray(int row, int col, int rows, int cols)
    {
        for (int j = 0; j < cols; j++)
        {
            var column = ColOrNull(col + j);
            if (column == null) continue;
            int last = Math.Min(row + rows, column.Capacity) - 1;
            for (int r = row + (j == 0 ? 1 : 0); r <= last; r++)
                if (column.HasFormula(r) || (column.Flags != null && (column.Flags[r] & (byte)CellFlags.Spilled) != 0)) return false;
        }
        return true;
    }

    /// <summary>
    /// Whether the cells a file's formula says it fills, other than its own, are free for it: none holds a formula,
    /// none belongs to the range of another formula, and none lies in a range that was refused before. A range of
    /// another formula that this one runs into is given up too, and added to the list of those refused.
    /// </summary>
    internal bool ClaimIsFree(int row, int col, int rows, int cols, List<(Sheet Sheet, int Row, int Col, int Rows, int Cols)> refused)
    {
        bool free = true;
        for (int j = 0; j < cols; j++)
        {
            var column = ColOrNull(col + j);
            if (column == null) continue;
            int last = Math.Min(row + rows, column.Capacity) - 1;
            for (int r = row + (j == 0 ? 1 : 0); r <= last; r++)
            {
                if (column.HasFormula(r)) { free = false; continue; }
                if (column.Flags == null) continue;
                byte f = column.Flags[r];
                if ((f & (byte)CellFlags.Spilled) != 0)
                {
                    free = false;
                    var other = SpillAt(r, col + j);
                    if (other == null) continue;
                    Spills.Remove(other);
                    refused.Add((this, other.Row, other.Col, other.Rows, other.Cols));
                    DoubtRange(other.Row, other.Col, other.Rows, other.Cols);
                }
                else if ((f & (byte)CellFlags.Unchecked) != 0) free = false;
            }
        }
        return free;
    }

    /// <summary>
    /// The cells of a range that a file's formula named and that is not the formula's to fill, its own cell apart:
    /// what they hold stays as it is, for viewing only. They may be the formula's saved results or data of their own,
    /// and the file does not say which. A cell that holds a formula keeps its formula.
    /// </summary>
    internal void DoubtRange(int row, int col, int rows, int cols)
    {
        long clock = ++Workbook.Clock;
        for (int j = 0; j < cols; j++)
        {
            var column = ColOrNull(col + j);
            if (column == null) continue;
            int last = Math.Min(row + rows, column.Capacity) - 1, first = row + (j == 0 ? 1 : 0);
            if (first > last) continue;
            column.EnsureFlags();
            for (int r = first; r <= last; r++)
                if (!column.HasFormula(r)) { column.ClearDirty(r); column.SetState(r, CellFlags.Unchecked); }
            column.TouchRows(first, last, clock);
        }
    }

    /// <summary>
    /// The empty cells of a refused range were marked only so that a range which comes later would find them taken.
    /// They are in doubt for as long as the formula stands (Calculator.RangeRefused), and carry no mark of their own.
    /// </summary>
    internal void UnmarkBlanks(int row, int col, int rows, int cols)
    {
        for (int j = 0; j < cols; j++)
        {
            var column = ColOrNull(col + j);
            if (column?.Flags == null) continue;
            int last = Math.Min(row + rows, column.Capacity) - 1;
            for (int r = row + (j == 0 ? 1 : 0); r <= last; r++)
                if (column.Kinds[r] == 0 && column.Flags[r] == (byte)CellFlags.Unchecked && !column.HasFormula(r)) column.SetState(r, CellFlags.None);
        }
    }

    /// <summary>
    /// The formula of this cell is not read after all, because the range the file names is not its to fill
    /// (Workbook.SettleClaims): it keeps its text and, where it had one, the result the file saved, for viewing only.
    /// </summary>
    internal void NotReadAfterAll(int row, int col, int rows, int cols)
    {
        var column = ColOrNull(col);
        if (column == null || row >= column.Capacity || !column.HasFormula(row)) return;
        string text = GetFormula(row, col)!;
        var state = column.State(row);
        bool hasSaved = (state & CellFlags.Saved) != 0;
        Value saved = hasSaved ? column.Read(row) : default;
        PlaceFormula(row, col, text, saved, hasSaved, (state & CellFlags.Held) != 0, FormulaKind.NotRead, rows, cols, refused: true);
    }

    /// <summary>Takes away what the engine knew about a cell that is about to be overwritten.</summary>
    void Unseat(Column column, int row, int col)
    {
        if (column.Flags == null) return;
        if (column.HasFormula(row))
        {
            if (!Workbook.Loading)
                Workbook.Replaced.Add(this, row, col, Workbook.Formulas.Definition(column.Formulas![row] - 1), (CellFlags)column.Flags[row] & (CellFlags.Held | CellFlags.Released));
            Workbook.Calc.FormulaRemoved(this, column, row, col);
        }
        else if ((column.Flags[row] & (byte)CellFlags.Spilled) != 0) Workbook.Calc.SpillMemberOverwritten(this, row, col);
        column.ClearDirty(row);
        column.SetState(row, CellFlags.None);
        column.SetSlight(row, false);
        // A formula entered anew is no longer the one that was in question (unless it is the same: PlaceFormula).
        column.Flags[row] &= unchecked((byte)~(byte)CellFlags.Released);
    }

    /// <summary>
    /// Says that the cells below and beside a loaded formula were filled by it when the file was saved. Their values are
    /// loaded as plain cells first; this marks them as belonging to the formula.
    /// </summary>
    public void LoadSpill(int row, int col, int rows, int cols)
    {
        InWorkbook();
        Workbook.Calc.LoadSpill(this, row, col, rows, cols);
    }

    /// <summary>How many rows and columns the array formula in this cell fills, its own cell included; null when it fills none but its own.</summary>
    public (int Rows, int Cols)? GetSpillSize(int row, int col)
    {
        var area = Spills.Count == 0 ? null : SpillAnchoredAt(row, col);
        return area == null ? null : (area.Rows, area.Cols);
    }

    internal SpillArea? SpillAt(int row, int col)
    {
        return Spills.At(row, col);
    }

    internal SpillArea? SpillAnchoredAt(int row, int col)
    {
        return Spills.AnchoredAt(row, col);
    }
}

/// <summary>A saved result and the result worked out here, where the two are not the same.</summary>
public readonly record struct Difference(Sheet Sheet, int Row, int Col, Value Saved, Value Local, int AtRow, int AtCol);

/// <summary>
/// A workbook that calculates. Values and formulas are set on its worksheets; <see cref="Recalculate"/> then works out
/// only what the changes since the last call can have altered.
/// </summary>
public sealed partial class Workbook
{
    readonly List<Sheet> sheets = [];
    readonly Dictionary<string, Sheet> byName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// How the person at the computer writes dates, numbers and money: by this a formula reads text as Excel would there. Null
    /// where nobody said so: what turns on the region is then not calculated. To be set before anything is calculated.
    /// </summary>
    public Region? Region { get; set; }

    internal long Clock;
    /// <summary>
    /// What SUBTOTAL and AGGREGATE answered may no longer hold: the engine was told that rows were hidden or shown, or
    /// rows moved and it no longer knows which are hidden. The next Recalculate works those formulas out again.
    /// </summary>
    internal bool SubtotalsStale;
    /// <summary>How many cells show #CIRCULAR!. While there are none, nothing looks for them.</summary>
    internal int CircularCells;
    internal bool Loading;
    internal readonly FormulaTable Formulas;
    internal readonly Calculator Calc;
    /// <summary>What an Undo may bring back.</summary>
    internal readonly ReplacedFormulas Replaced;
    /// <summary>The names of the whole workbook. A name that belongs to one worksheet is kept by the worksheet (Sheet.Names).</summary>
    internal readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Some worksheet has a name of its own: a formula that uses a name is then read for each worksheet apart (FormulaTable.Intern).</summary>
    internal bool OwnNames;

    /// <summary>Every table of names: the workbook's own, and that of each worksheet that has one, in the workbook or out of it.</summary>
    internal IEnumerable<Dictionary<string, string>> NameTables()
    {
        yield return Names;
        foreach (var sheet in sheets.Concat(shelved))
            if (sheet.Names != null) yield return sheet.Names;
    }

    public Workbook()
    {
        Formulas = new FormulaTable(this);
        Calc = new Calculator(this);
        Replaced = new ReplacedFormulas(this);
    }

    public IReadOnlyList<Sheet> Sheets => sheets;

    /// <summary>The cells the worksheets have room for: how large the workbook is, as RangeCache needs to know it.</summary>
    internal long CellRoom()
    {
        long cells = 0;
        foreach (var sheet in sheets)
            foreach (var column in sheet.Columns)
                if (column != null) cells += column.Capacity;
        return cells;
    }

    /// <summary>
    /// The formulas that gave an IRR several ranges when they were last worked out, as =IRR(OFFSET(A1,0,0,INDEX(B1:B9,C1))) does once C1 is 0 or empty.
    /// Excel for Mac 16.118 closes when it works that out, and it works out every formula of a workbook that was saved here.
    /// </summary>
    internal readonly Dictionary<(Sheet Sheet, int Row, int Col), FormulaDefinition> RatesOfSeveral = [];

    /// <summary>The first of them by worksheet, row and column. (One that was typed over or moved since is passed over.)</summary>
    public (Sheet Sheet, int Row, int Col)? FirstRateOfSeveral()
    {
        (Sheet Sheet, int Row, int Col)? first = null;
        foreach (var (at, definition) in RatesOfSeveral)
        {
            var column = sheets.Contains(at.Sheet) ? at.Sheet.ColOrNull(at.Col) : null;
            if (column?.Formulas == null || at.Row >= column.Capacity || column.Formulas[at.Row] == 0 || !ReferenceEquals(Formulas.Definition(column.Formulas[at.Row] - 1), definition)) continue;
            if (first is not { } f || (at.Sheet.Index, at.Row, at.Col).CompareTo((f.Sheet.Index, f.Row, f.Col)) < 0) first = at;
        }
        return first;
    }

    /// <summary>What the workbook's formulas asked for that this engine does not calculate: function names, for telling the user.</summary>
    public SortedSet<string> NotCalculated { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a saved result that this engine cannot vouch for counts as checked when the engine's own value agrees
    /// with it. Off: such a result stays for viewing only. This is a decision for the owner, not for the engine.
    /// </summary>
    public bool AgreementCountsAsChecked { get; set; }

    /// <summary>
    /// A file names the cells that each of its array formulas filled when it was saved. A dynamic array formula for
    /// which it names none filled its own cell and no other: what stands below and beside it is not the formula's,
    /// whatever it holds, and a larger result worked out here is a difference from the file. On: for cells that came
    /// some other way, with no such ranges (another program's results, listed cell by cell), the cells below and
    /// beside a saved array formula that hold what the formula gives here are taken to be its own. Off unless whoever
    /// loads the cells says so: values that happen to be equal are no sign of whose a cell is.
    /// </summary>
    public bool InfersSavedArrays { get; set; }

    /// <summary>
    /// The ranges that the formulas of a file say they fill, by the cell that holds the formula, while the file is
    /// read (BeginLoad to EndLoad).
    /// </summary>
    internal readonly Dictionary<(Sheet Sheet, int Row, int Col), (int Rows, int Cols)> Claims = [];
    internal bool Settling;

    /// <summary>
    /// Settles the ranges that a file's formulas say they fill, when every cell of the file is there. A range is the
    /// formula's own when none of its other cells holds a formula and none lies in the range of another formula as
    /// well. Otherwise the file does not say one thing about those cells: the formula is not read, and what the
    /// cells of its range hold stays as it is, for viewing only, with whatever reads it. Nothing is emptied, and the
    /// outcome does not turn on the order in which the file lists its cells.
    /// </summary>
    void SettleClaims()
    {
        if (Claims.Count == 0) return;
        Settling = true;
        try
        {
            var refused = new List<(Sheet Sheet, int Row, int Col, int Rows, int Cols)>();
            foreach (var ((sheet, row, col), (rows, cols)) in Claims)
            {
                // Asked of a range too large for an array as well: another that it runs into is given up with it.
                if (sheet.ClaimIsFree(row, col, rows, cols, refused) && rows * (long)cols <= RangeArea.MostToFill)
                {
                    Calc.LoadSpill(sheet, row, col, rows, cols);
                    continue;
                }
                refused.Add((sheet, row, col, rows, cols));
                // At once: a range that comes later and shares a cell with this one finds the cell marked.
                sheet.DoubtRange(row, col, rows, cols);
            }
            foreach (var (sheet, row, col, rows, cols) in refused)
            {
                sheet.NotReadAfterAll(row, col, rows, cols);
                sheet.UnmarkBlanks(row, col, rows, cols);
            }
        }
        finally
        {
            Settling = false;
            Claims.Clear();
        }
    }

    /// <summary>
    /// How far a saved number and the number worked out here may lie apart and still count as the same, as a share of
    /// the larger. Two programs that add the same numbers in a different order differ in the last digits.
    /// </summary>
    public double RelativeAllowance { get; set; } = 1e-11;

    /// <summary>
    /// How far from nothing a number may be when the other one is exactly nothing. None by default. Where Excel itself
    /// gives 0 for a sum a rounding step from nothing, this engine gives 0 too if the numbers cancel out as they are written
    /// (Added); where a sum, a mean or a statistical function inside the formula explains the difference, the second look finds it. A
    /// fixed allowance would take no account of how large the numbers in the workbook are.
    /// </summary>
    public double ZeroAllowance { get; set; }

    /// <summary>
    /// How far the result of a sum, a mean or a statistical function inside a formula may differ between two correct
    /// programs, as a share of it (for a sum or a mean: of the largest number added). Used only when a saved number
    /// differs from the number worked out here by more than RelativeAllowance: the difference then counts as rounding
    /// if moving every such step by this share explains it (Calculator.WithinRounding). A long column counts for more:
    /// the share grows with the count of numbers added beyond 4,096. 0 switches the second look off.
    /// </summary>
    public double StepAllowance { get; set; } = 1.0 / (1L << 40);

    /// <summary>
    /// How far a rate that a function finds by stepping towards it (RATE, IRR, XIRR, YIELD, ODDFYIELD) may differ
    /// between two correct programs: each stops when its steps are smaller than its own tolerance. Excel's
    /// documentation gives 0.00001 percent for IRR and a ten-millionth for RATE. The allowance is this for a rate up to
    /// 1 and this share of a larger one, and it is used as StepAllowance is: only on the second look at a saved number
    /// that differs.
    /// </summary>
    public double RootAllowance { get; set; } = 1e-7;

    /// <summary>How many saved results the last VerifySaved confirmed on the second look.</summary>
    public int ConfirmedAsRounding { get; internal set; }

    /// <summary>
    /// A new worksheet after the others, as a file gives them. In a workbook that is in use, InsertSheet looks at
    /// the name first and tells the formulas that named a worksheet which was not there.
    /// </summary>
    public Sheet AddSheet(string name)
    {
        var sheet = new Sheet(this, name, sheets.Count, sheetIds++);
        sheets.Add(sheet);
        byName[name] = sheet;
        Formulas.NameReadings.Clear();
        return sheet;
    }

    public Sheet? FindSheet(string name) => byName.GetValueOrDefault(name);
    internal Sheet? FindSheet(ReadOnlySpan<char> name) =>
        byName.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out var s) ? s : null;

    /// <summary>
    /// A name and what it refers to, as formula text without the equals sign. With a worksheet the name belongs to
    /// that worksheet alone, as a file says with localSheetId: the worksheet's formulas read it before a name of the
    /// whole workbook that is spelt the same, and the formulas of another worksheet read it only when they write
    /// the worksheet before it (North!Total). Names are given before the formulas that use them, as a file is
    /// opened: a formula that was read before a name was given keeps what it read then.
    /// </summary>
    public void DefineName(string name, string refersTo, Sheet? scope = null)
    {
        string text = Memo.Outside(refersTo.TrimStart('=')).ToString();
        name = Parser.WithoutMark(name).ToString();
        Formulas.NameReadings.Clear();
        if (scope == null) Names[name] = text;
        else if (!ReferenceEquals(scope.Workbook, this)) throw new ArgumentException("The worksheet belongs to another workbook.", nameof(scope));
        else
        {
            (scope.Names ??= new(StringComparer.OrdinalIgnoreCase))[name] = text;
            OwnNames = true;
        }
    }

    /// <summary>
    /// Between BeginLoad and EndLoad cells are filled as a file gives them: nothing is marked for calculation except
    /// formulas that came without a saved result.
    /// </summary>
    public void BeginLoad() => Loading = true;
    public void EndLoad()
    {
        SettleClaims();
        Loading = false;
        foreach (var sheet in sheets)
            foreach (var column in sheet.Columns) column?.Trim(sheet.RowCount);
        Calc.Loaded();
    }

    /// <summary>
    /// How long one formula may take, in milliseconds. A formula that takes longer is not calculated, and the
    /// workbook says why; the calculation goes on with the next. 0 for no limit. Formulas given up in the same
    /// calculation have twice this time between them: the first the whole of it, the next half, and so on
    /// (Calculator.ShareTime). The clock is read where a formula answers for many values or calls functions
    /// (EvalContext.Tick).
    /// </summary>
    public int FormulaTimeLimit = 30_000;
    /// <summary>The time that TODAY and NOW give; null for the clock's. Tests that hold Excel's answers give the day on which Excel was asked.</summary>
    public DateTime? Today;
    /// <summary>
    /// What the arrays of one formula may hold while it is worked out, their texts among them, in bytes (Holding). A
    /// formula that needs more is not calculated. 0 for no limit.
    /// </summary>
    public long FormulaMemoryLimit = 400_000_000;
    /// <summary>
    /// How many times names of the workbook may be read for one formula, a name inside a name counted every time it
    /// is used (Parser.Defined). A formula that needs more is not calculated: a name is read once for all who use
    /// it, but it is worked out in every place where it is used.
    /// </summary>
    public int MostNamesInFormula = 20_000;
    internal int NamesRead;
    internal volatile bool StopAsked;

    /// <summary>
    /// Asks the calculation that is running to stop. It may be called from another thread, and is the one thing that
    /// may. The calculation ends with CalculationStopped: what it had not worked out is still to be worked out, and
    /// no formula's result counts as calculated until a calculation has run to its end. Asked while none runs, it
    /// does nothing.
    /// </summary>
    public void Stop() => StopAsked = true;

    /// <summary>Calculates what has to be calculated. Returns the number of formula cells worked out.</summary>
    public int Recalculate() => Calc.Recalculate();

    /// <summary>Calculates every formula, whatever the file said. Results on hold stay on hold.</summary>
    public int RecalculateAll() { Calc.MarkEverything(); return Calc.Recalculate(); }

    /// <summary>
    /// Works out every formula that still shows the file's result and compares the two. A result that agrees is
    /// confirmed; one that differs keeps the file's value, goes on hold and is returned. Nothing else changes.
    /// </summary>
    public IReadOnlyList<Difference> VerifySaved() => Calc.VerifySaved();

    /// <summary>Takes every result off hold and calculates it here.</summary>
    public int ReleaseHolds() { Calc.ReleaseHolds(); return Calc.Recalculate(); }

    /// <summary>The cells on hold, for a save to mark them in the file.</summary>
    public IEnumerable<(Sheet Sheet, int Row, int Col)> Holds() => Calc.Holds();

    /// <summary>The formulas that were on hold until the user chose the results worked out here (CellFlags.Released).</summary>
    public IEnumerable<(Sheet Sheet, int Row, int Col)> ReleasedHolds() => Calc.Holds(CellFlags.Released);

    /// <summary>The cells that the last Recalculate worked out, in the order it marked them.</summary>
    public IReadOnlyList<(Sheet Sheet, int Col, int Row0, int Row1)> LastRecalculated => Calc.LastRuns;

    /// <summary>Formula cells, and the distinct formulas they share.</summary>
    public long FormulaCellCount => Formulas.CellCount;
    public int FormulaDefinitionCount => Formulas.Count;

    /// <summary>The functions this engine calculates, and whether each is on the checked list.</summary>
    public static IEnumerable<(string Name, bool Checked)> Functions => FunctionTable.All;
}
