#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StatsDirect.Formulas;

/// <summary>
/// A reference as a formula writes it. Each of the four edges is either a fixed position (written with a dollar sign,
/// or a whole column or row) or a distance from the formula's own cell, so that one parsed formula serves every cell it
/// has been filled into.
/// </summary>
internal readonly struct RefTemplate : IEquatable<RefTemplate>
{
    /// <summary>The worksheet named in the reference; null for the worksheet the formula is on.</summary>
    public readonly Sheet? OnSheet;
    public readonly int Row0, Col0, Row1, Col1;
    readonly byte fixedEdges;

    public RefTemplate(Sheet? sheet, int row0, bool row0Fixed, int col0, bool col0Fixed, int row1, bool row1Fixed, int col1, bool col1Fixed)
    {
        OnSheet = sheet; Row0 = row0; Col0 = col0; Row1 = row1; Col1 = col1;
        fixedEdges = (byte)((row0Fixed ? 1 : 0) | (col0Fixed ? 2 : 0) | (row1Fixed ? 4 : 0) | (col1Fixed ? 8 : 0));
    }

    public bool Row0Fixed => (fixedEdges & 1) != 0;
    public bool Col0Fixed => (fixedEdges & 2) != 0;
    public bool Row1Fixed => (fixedEdges & 4) != 0;
    public bool Col1Fixed => (fixedEdges & 8) != 0;
    /// <summary>One cell, wherever the formula stands.</summary>
    public bool OneCell => Row0 == Row1 && Col0 == Col1 && Row0Fixed == Row1Fixed && Col0Fixed == Col1Fixed;
    public bool RowsFixed => (fixedEdges & 5) == 5;
    public bool RowsMove => (fixedEdges & 5) == 0;

    /// <summary>The cells meant by the reference in a formula at the given cell. False when they fall off the sheet.</summary>
    public bool Resolve(Sheet home, int row, int col, out RangeArea area)
    {
        int r0 = Row0Fixed ? Row0 : row + Row0, r1 = Row1Fixed ? Row1 : row + Row1;
        int c0 = Col0Fixed ? Col0 : col + Col0, c1 = Col1Fixed ? Col1 : col + Col1;
        if (r0 > r1) (r0, r1) = (r1, r0);
        if (c0 > c1) (c0, c1) = (c1, c0);
        if (r0 < 0 || c0 < 0 || r1 >= Sheet.MaxRows || c1 >= Sheet.MaxColumns) { area = default; return false; }
        area = new RangeArea(OnSheet ?? home, r0, c0, r1, c1);
        return true;
    }

    /// <summary>The columns meant by the reference in a formula in the given column.</summary>
    public bool Columns(int col, out int c0, out int c1)
    {
        c0 = Col0Fixed ? Col0 : col + Col0;
        c1 = Col1Fixed ? Col1 : col + Col1;
        if (c0 > c1) (c0, c1) = (c1, c0);
        return c0 >= 0 && c1 < Sheet.MaxColumns;
    }

    /// <summary>
    /// Which rows of a formula column are reached by a change. Given that rows r0 to r1 of column c changed, the rows of
    /// the formula column at <paramref name="formulaCol"/> whose reference covers any of them run from lo to hi.
    /// </summary>
    public bool DependentRows(int formulaCol, int c, int r0, int r1, out int lo, out int hi)
    {
        lo = 0; hi = -1;
        if (!Columns(formulaCol, out int c0, out int c1) || c < c0 || c > c1) return false;
        const int last = Sheet.MaxRows - 1;
        if (RowsFixed)
        {
            if (Math.Max(Row0, Row1) < r0 || Math.Min(Row0, Row1) > r1) return false;
            hi = last;
            return true;
        }
        if (RowsMove)
        {
            lo = r0 - Math.Max(Row0, Row1);
            hi = r1 - Math.Min(Row0, Row1);
        }
        else
        {
            // One edge stays, one moves with the formula: the reference covers everything between the two.
            int stays = Row0Fixed ? Row0 : Row1, distance = Row0Fixed ? Row1 : Row0;
            if (stays >= r0 && stays <= r1) hi = last;
            else if (stays < r0) { lo = r0 - distance; hi = last; }
            else hi = r1 - distance;
        }
        if (lo < 0) lo = 0;
        if (hi > last) hi = last;
        return lo <= hi;
    }

    public bool Equals(RefTemplate other) =>
        ReferenceEquals(OnSheet, other.OnSheet) && Row0 == other.Row0 && Col0 == other.Col0 && Row1 == other.Row1 &&
        Col1 == other.Col1 && fixedEdges == other.fixedEdges;
    public override bool Equals(object? obj) => obj is RefTemplate other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(OnSheet, Row0, Col0, Row1, Col1, fixedEdges);
}

/// <summary>How a reference is entered in the lists of who reads what.</summary>
internal enum RefReach : byte
{
    /// <summary>Fixed rows that fit in a few blocks: entered under those blocks once.</summary>
    Fixed,
    /// <summary>Rows that move with the formula: entered under the blocks its cells reach, as cells are added.</summary>
    Moving,
    /// <summary>Anything else: a whole column, a long range, a range with one edge fixed. Looked at on every change in the column.</summary>
    Wide,
}

/// <summary>One formula on one worksheet column: the rows where it has been placed.</summary>
internal sealed class Placement(FormulaDefinition definition, Sheet sheet, int col)
{
    public readonly FormulaDefinition Definition = definition;
    public readonly Sheet Sheet = sheet;
    public readonly int Col = col;
    public readonly IntervalSet Rows = new();
    /// <summary>Every row is marked for calculation, so marking them again can stop at once.</summary>
    public bool AllDirty;
    /// <summary>For each moving reference, the blocks of rows under which this placement has been entered.</summary>
    public int[]? EnteredFrom, EnteredTo;
}

/// <summary>
/// A formula as parsed once. Cells that hold the same formula apart from position share it: a column of 100,000 body
/// mass indexes is one definition and one run of rows.
/// </summary>
internal sealed class FormulaDefinition
{
    public int Id;
    public string Text = "";
    public int HomeRow, HomeCol;
    public Node Root = null!;
    Node? sizedAs, filledAs;
    bool sizeIsCertain, fillsOneCell;
    /// <summary>The size of the array that the formula gives turns on its text alone (Shape.CertainSize).</summary>
    public bool SizeIsCertain
    {
        get
        {
            if (!ReferenceEquals(sizedAs, Root)) (sizedAs, sizeIsCertain) = (Root, Shape.CertainSize(Root));
            return sizeIsCertain;
        }
    }
    /// <summary>The formula fills one cell, whatever the others hold (Shape.OneCell).</summary>
    public bool FillsOneCell
    {
        get
        {
            if (!ReferenceEquals(filledAs, Root)) (filledAs, fillsOneCell) = (Root, Shape.OneCell(Root));
            return fillsOneCell;
        }
    }
    public RefTemplate[] Refs = [];
    /// <summary>Beside each reference: the formula waits until every cell of it has been worked out. See <see cref="Parser.EagerUses"/>.</summary>
    public bool[] Waits = [];
    public RefReach[] Reach = [];
    /// <summary>The numbers of the references whose rows move with the formula.</summary>
    public int[] MovingRefs = [];
    /// <summary>Calculated at every Recalculate: NOW, TODAY, RAND, and references made at run time.</summary>
    public bool Volatile;
    /// <summary>
    /// Makes a reference as it is worked out (INDIRECT, OFFSET). Nothing says which cells such a formula reads, so it
    /// is worked out again when the cells that arrays fill change in the course of a calculation (Calculator.Recalculate).
    /// </summary>
    public bool AtRunTime;
    /// <summary>The formula uses a function whose result is a complex number as text ("3+4i"): see Calculator.ComplexTextAgrees.</summary>
    public bool ComplexText;
    /// <summary>How Excel reads the formula, and for an old array formula, or one that is not read, the size of the range it came with.</summary>
    public FormulaKind Kind;
    public int FixedRows = 1, FixedCols = 1;
    /// <summary>That range is not the formula's to fill (Workbook.SettleClaims): the formula is not read, and the empty cells of the range are no blanks to rely on.</summary>
    public bool Refused;
    /// <summary>What the parser noted about the formula: see the fields of the same names in <see cref="Parser"/>.</summary>
    public bool UsesNames, AsksWhere, NamesMissingSheet;
    /// <summary>The formula was seen to read cells that it does not name (FormulaTable.ReadsBeyond).</summary>
    public bool ReadBeyond;
    /// <summary>The formula calls SUBTOTAL or AGGREGATE: see <see cref="Parser.Subtotals"/>.</summary>
    public bool Subtotals;
    /// <summary>
    /// The formula may read one cell of a range on a named worksheet by the row or column it stands in. When rows or
    /// columns move on either worksheet the cell it reads may be another, though its reference names the same cells
    /// as before. (On one worksheet the formula and the range move together, or the range is cut and says so.)
    /// </summary>
    public bool ReadsByPlace;

    readonly List<Placement> placements = new(1);
    Placement? last;
    Dictionary<(int Sheet, int Col), Placement>? lookup;

    public IReadOnlyList<Placement> Placements => placements;

    public Placement? FindPlacement(Sheet sheet, int col)
    {
        var p = last;
        if (p != null && p.Col == col && ReferenceEquals(p.Sheet, sheet)) return p;
        if (lookup != null) return lookup.TryGetValue((sheet.Id, col), out p) ? last = p : null;
        foreach (var candidate in placements)
            if (candidate.Col == col && ReferenceEquals(candidate.Sheet, sheet)) return last = candidate;
        return null;
    }

    public Placement Place(Sheet sheet, int col)
    {
        var p = FindPlacement(sheet, col);
        if (p != null) return p;
        p = new Placement(this, sheet, col);
        placements.Add(p);
        if (lookup != null) lookup[(sheet.Id, col)] = p;
        else if (placements.Count > 12)
        {
            lookup = [];
            foreach (var each in placements) lookup[(each.Sheet.Id, each.Col)] = each;
        }
        sheet.Workbook.Calc.Register(p);
        return last = p;
    }

    /// <summary>The formula as it reads in the given cell.</summary>
    public string TextAt(int row, int col) =>
        row == HomeRow && col == HomeCol ? Text : FormulaKey.Shifted(Text, row - HomeRow, col - HomeCol);
}

internal sealed class FormulaTable(Workbook book)
{
    Dictionary<string, FormulaDefinition> byKey = new(StringComparer.Ordinal);
    List<FormulaDefinition> all = [];
    internal readonly List<FormulaDefinition> Volatiles = [];
    internal readonly List<FormulaDefinition> RunTimeReaders = [];
    /// <summary>The formulas that call SUBTOTAL or AGGREGATE: worked out again when rows are hidden or shown (Workbook.SubtotalsStale).</summary>
    internal readonly List<FormulaDefinition> Subtotals = [];
    /// <summary>The names of the workbook as they were read, for the formulas to come (NameReading).</summary>
    internal readonly Dictionary<NameUse, NameReading> NameReadings = [];
    char[] buffer = new char[512];
    char[] ownBuffer = new char[512];

    public long CellCount;
    public int Count => all.Count;
    public FormulaDefinition Definition(int id) => all[id];
    public IReadOnlyList<FormulaDefinition> All => all;

    /// <summary>
    /// Starts the table again, when rows or columns have moved and every formula is seated anew. The formulas of the
    /// table as it was are returned by their keys: Intern takes one over as it was read when it comes back unchanged.
    /// </summary>
    public Dictionary<string, FormulaDefinition> StartAgain()
    {
        var former = byKey;
        NameReadings.Clear();
        byKey = new(StringComparer.Ordinal);
        all = [];
        Volatiles.Clear();
        RunTimeReaders.Clear();
        Subtotals.Clear();
        CellCount = 0;
        return former;
    }

    /// <summary>
    /// The formula has read cells that it does not name. Nothing tells such a formula when one of those cells changes,
    /// so from now on it is worked out at every calculation, and again within one when the cells that arrays fill
    /// change (Codex's review of 19080dc2, findings 2 and 16).
    /// </summary>
    internal void ReadsBeyond(FormulaDefinition definition)
    {
        if (definition.ReadBeyond) return;
        definition.ReadBeyond = true;
        if (!definition.Volatile) { definition.Volatile = true; Volatiles.Add(definition); }
        if (!definition.AtRunTime) { definition.AtRunTime = true; RunTimeReaders.Add(definition); }
    }

    public FormulaDefinition Intern(ReadOnlySpan<char> text, Sheet sheet, int row, int col,
        FormulaKind kind = FormulaKind.Dynamic, int rows = 1, int cols = 1, bool refused = false, Dictionary<string, FormulaDefinition>? former = null)
    {
        var key = FormulaKey.Build(text, row, col, ref buffer, kind, rows, cols, refused);
        var lookup = byKey.GetAlternateLookup<ReadOnlySpan<char>>();
        if (lookup.TryGetValue(key, out var found)) return found;
        // Cells that hold the same formula share what was read of it, on whatever worksheet they stand. Where
        // worksheets have names of their own, a formula that uses a name may mean one thing on one worksheet and
        // another on the next: such a formula is kept for each worksheet apart, under the key with the worksheet's
        // number after it. (A formula that uses no name is still shared by all.)
        ReadOnlySpan<char> own = default;
        if (book.OwnNames)
        {
            if (ownBuffer.Length < key.Length + 16) ownBuffer = new char[key.Length * 2 + 16];
            key.CopyTo(ownBuffer);
            ownBuffer[key.Length] = '\u0001';
            sheet.Id.TryFormat(ownBuffer.AsSpan(key.Length + 1), out int digits, default, System.Globalization.CultureInfo.InvariantCulture);
            own = ownBuffer.AsSpan(0, key.Length + 1 + digits);
            if (lookup.TryGetValue(own, out found)) return found;
        }

        string source = text.Trim().ToString();
        if (source.StartsWith('=')) source = source[1..];
        var definition = new FormulaDefinition { Id = all.Count, Text = source, HomeRow = row, HomeCol = col, Kind = kind };
        if (kind is FormulaKind.Fixed or FormulaKind.NotRead) { definition.FixedRows = rows; definition.FixedCols = cols; definition.Refused = refused; }
        // A formula of the table as it was before rows or columns moved, the same but for where it stands: what was
        // read of it then still holds. Not one that uses a name: what the name refers to may have moved.
        if (former != null && former.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(key, out var was) && !was.UsesNames)
        {
            definition.Root = was.Root;
            definition.Refs = was.Refs;
            definition.Waits = was.Waits;
            definition.Reach = was.Reach;
            definition.MovingRefs = was.MovingRefs;
            definition.Volatile = was.Volatile;
            definition.AtRunTime = was.AtRunTime;
            definition.ComplexText = was.ComplexText;
            definition.AsksWhere = was.AsksWhere;
            definition.Subtotals = was.Subtotals;
            definition.NamesMissingSheet = was.NamesMissingSheet;
            definition.ReadsByPlace = was.ReadsByPlace;
            all.Add(definition);
            byKey[key.ToString()] = definition;
            if (definition.Volatile) Volatiles.Add(definition);
            if (definition.AtRunTime) RunTimeReaders.Add(definition);
            if (definition.Subtotals) Subtotals.Add(definition);
            return definition;
        }
        var parser = new Parser(book, sheet, row, col, kind: kind);
        definition.Root = parser.ParseFormula(source);
        // Not read: the references are kept, so that a change in what the formula reads still takes the file's result away.
        if (kind == FormulaKind.NotRead) definition.Root = new FuncNode(FunctionTable.NotCalculated, []);
        definition.Refs = [.. parser.Refs];
        definition.Waits = [.. parser.EagerUses.Select(uses => uses > 0)];
        definition.Volatile = parser.Volatile;
        definition.AtRunTime = parser.AtRunTime;
        definition.ComplexText = parser.ComplexText;
        definition.UsesNames = parser.UsesNames;
        definition.AsksWhere = parser.AsksWhere;
        definition.Subtotals = parser.Subtotals;
        definition.NamesMissingSheet = parser.NamesMissingSheet;
        if (kind == FormulaKind.Ordinary || parser.UsesSingle)
        {
            foreach (var t in definition.Refs)
                if (t.OnSheet != null && !t.OneCell) { definition.ReadsByPlace = true; break; }
            // The array of a cell is named by one cell, and is a range all the same (Codex's review of 19080dc2, finding 15).
            if (parser.SpillOnSheet) definition.ReadsByPlace = true;
        }
        definition.Reach = new RefReach[definition.Refs.Length];
        var moving = new List<int>();
        for (int i = 0; i < definition.Refs.Length; i++)
        {
            ref readonly var t = ref definition.Refs[i];
            RefReach reach = RefReach.Wide;
            if (t.RowsFixed)
            {
                if ((Math.Max(t.Row0, t.Row1) >> Column.BlockShift) - (Math.Min(t.Row0, t.Row1) >> Column.BlockShift) < Calculator.FewBlocks)
                    reach = RefReach.Fixed;
            }
            else if (t.RowsMove && Math.Abs(t.Row1 - t.Row0) < (Calculator.FewBlocks - 1) << Column.BlockShift)
            {
                reach = RefReach.Moving;
                moving.Add(i);
            }
            definition.Reach[i] = reach;
        }
        definition.MovingRefs = [.. moving];
        all.Add(definition);
        byKey[(book.OwnNames && definition.UsesNames ? own : key).ToString()] = definition;
        if (definition.Volatile) Volatiles.Add(definition);
        if (definition.AtRunTime) RunTimeReaders.Add(definition);
        if (definition.Subtotals) Subtotals.Add(definition);
        return definition;
    }
}
