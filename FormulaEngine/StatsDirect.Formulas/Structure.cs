#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace StatsDirect.Formulas;

// Rows and columns put into a worksheet and taken out of it.
//
// The cells move as blocks, each with its value and the marks it keeps. Every formula in the workbook is then seated
// anew: its text is written as it now reads (StructureText), and a column of formulas that was one formula before is
// one formula after, wherever the change leaves it so. The table of formulas and the lists of who reads what start
// again; a formula that reads exactly as before, but for where it stands, is taken over as it was read. Whatever may
// now give another result is marked, and worked out at the next Recalculate.
//
// A change can be taken back and made again. Rows and columns taken out wait in the change's record with all they
// held, and come back as they were; a reference that the change cut or lost comes back as it stood (Memo). Each
// worksheet has its own changes, taken back in the order opposite to the one they were made in. Changes to other
// worksheets in between do not disturb that: the formulas that wait in a record are rewritten with all the others.
//
// What is not brought back is the state "saved in the file and not yet looked at": a formula that comes back, or that
// may give another result, is worked out here like any other. A value on hold stays on hold.

/// <summary>
/// A change to the rows or columns of a worksheet that stands, or one that has been taken back and may be made again.
/// </summary>
internal sealed class StructureRecord
{
    public bool Rows, Insert;
    public int At, Count;
    /// <summary>The number of the change last made with this record: the step itself, or its latest taking back or making again.</summary>
    public int LastId;
    /// <summary>What the rows or columns taken out held, while they are out.</summary>
    public Attic? Attic;
    /// <summary>How far the worksheet was in use before the rows or columns were taken out.</summary>
    public int RowCountBefore, ColumnCountBefore;
}

/// <summary>The cells of one column in rows taken out.</summary>
internal sealed class AtticCells
{
    public int Col;
    public double[] Numbers = [];
    public byte[] Kinds = [];
    public string?[]? Texts;
    public byte[]? Flags;
}

/// <summary>What rows or columns taken out held: cells, whole columns, formulas as text, and the ranges that array formulas filled.</summary>
internal sealed class Attic
{
    public readonly List<AtticCells> Cells = [];
    public readonly List<(int Col, Column Column)> Columns = [];
    public List<FormulaPiece> Formulas = [];
    public readonly List<SpillArea> Areas = [];

    /// <summary>The user has chosen the results worked out here (Calculator.ReleaseHolds). The formulas in here are worked out again when they come back.</summary>
    public void Release()
    {
        foreach (var cells in Cells)
            for (int i = 0; i < cells.Flags?.Length; i++)
                if ((cells.Flags[i] & (byte)CellFlags.Held) != 0) cells.Flags[i] = (byte)((cells.Flags[i] & ~(int)CellFlags.State) | (int)CellFlags.Released);
        foreach (var (_, column) in Columns)
            for (int r = 0; r < column.Flags?.Length; r++)
                if ((column.Flags[r] & (byte)CellFlags.Held) != 0) { column.SetState(r, CellFlags.None); column.Flags[r] |= (byte)CellFlags.Released; }
    }
}

/// <summary>
/// A run of rows in one column that holds one formula, written as it reads in the first of them.
/// </summary>
internal struct FormulaPiece
{
    public Sheet Sheet;
    public int Col, Row0, Row1;
    public string Text;
    public FormulaKind Kind;
    public int FixedRows, FixedCols;
    public bool Refused;
    /// <summary>The text is as it was entered, not as this engine would spell it: it is seated first, so that its spelling is the one kept.</summary>
    public bool AsWritten;
    /// <summary>The formula may give another result than before.</summary>
    public bool Mark;
    /// <summary>The formula was seen to read cells that it does not name (FormulaTable.ReadsBeyond), and is one that does wherever it stands and however it reads now.</summary>
    public bool ReadBeyond;
    /// <summary>The formula the run was lifted from. Not kept with a run that waits in a record or on a shelf.</summary>
    public FormulaDefinition? From;
}

public sealed partial class Workbook
{
    int structureChanges;
    /// <summary>For tests. Off: every formula is read afresh after a change, none taken over as it was read, and every name afresh wherever it is used.</summary>
    internal bool StructureAdopts = true;
    /// <summary>
    /// Whatever reads a cell that moved is worked out again, though by the rules of StructureText its result cannot
    /// have changed. It costs little and guards against a rule that was not thought of. The tests also run with it
    /// off, and must still agree with a workbook built afresh.
    /// </summary>
    internal bool StructureMarksReaders = true;

    /// <summary>
    /// Puts empty rows in before a row, counted from zero. Null when it is done; otherwise why it cannot be done, and
    /// nothing has changed. What it changes is worked out at the next Recalculate.
    /// </summary>
    public string? InsertRows(Sheet sheet, int row, int count) => NewChange(sheet, rows: true, insert: true, row, count);

    /// <summary>Takes rows out, with all they hold. Null when it is done; otherwise why not, and nothing has changed.</summary>
    public string? DeleteRows(Sheet sheet, int row, int count) => NewChange(sheet, rows: true, insert: false, row, count);

    /// <summary>Puts empty columns in before a column, counted from zero. Null when it is done; otherwise why not, and nothing has changed.</summary>
    public string? InsertColumns(Sheet sheet, int col, int count) => NewChange(sheet, rows: false, insert: true, col, count);

    /// <summary>Takes columns out, with all they hold. Null when it is done; otherwise why not, and nothing has changed.</summary>
    public string? DeleteColumns(Sheet sheet, int col, int count) => NewChange(sheet, rows: false, insert: false, col, count);

    /// <summary>How many changes to the worksheet's rows and columns can be taken back, and how many made again.</summary>
    public int StructureUndoCount(Sheet sheet) => sheet.StructureDone.Count;
    public int StructureRedoCount(Sheet sheet) => sheet.StructureUndone.Count;

    /// <summary>
    /// The change to the worksheet's rows or columns that would be taken back next, and the one that would be made
    /// again, each as it was first made: whether it is of rows, whether it put them in, where, and how many. Null
    /// when there is none.
    /// </summary>
    public (bool Rows, bool Insert, int At, int Count)? StructureToUndo(Sheet sheet) => Latest(sheet.StructureDone);
    public (bool Rows, bool Insert, int At, int Count)? StructureToRedo(Sheet sheet) => Latest(sheet.StructureUndone);

    static (bool Rows, bool Insert, int At, int Count)? Latest(List<StructureRecord> records) =>
        records.Count == 0 ? null : (records[^1].Rows, records[^1].Insert, records[^1].At, records[^1].Count);

    /// <summary>
    /// Takes back the latest change to the worksheet's rows or columns that stands. Rows and columns that it took out
    /// come back with all they held, and references that it cut or lost read as they did. Null when it is done.
    /// </summary>
    public string? UndoStructure(Sheet sheet)
    {
        if (sheet.StructureDone.Count == 0) return "No change to the rows or columns of this worksheet is left to take back.";
        var record = sheet.StructureDone[^1];
        string? why = Change(sheet, record, !record.Insert, record.LastId);
        if (why != null) return why;
        sheet.StructureDone.RemoveAt(sheet.StructureDone.Count - 1);
        sheet.StructureUndone.Add(record);
        Replaced.End(record);
        return null;
    }

    /// <summary>Makes again the change to the worksheet's rows or columns that was last taken back. Null when it is done.</summary>
    public string? RedoStructure(Sheet sheet)
    {
        if (sheet.StructureUndone.Count == 0) return "No change to the rows or columns of this worksheet is left to make again.";
        var record = sheet.StructureUndone[^1];
        string? why = Change(sheet, record, record.Insert, record.LastId);
        if (why != null) return why;
        sheet.StructureUndone.RemoveAt(sheet.StructureUndone.Count - 1);
        sheet.StructureDone.Add(record);
        Replaced.Begin(record);
        return null;
    }

    /// <summary>The changes taken back can no longer be made again: something else has been done to the worksheet since.</summary>
    public void ForgetStructureRedo(Sheet sheet) => sheet.StructureUndone.Clear();

    /// <summary>No change to the worksheet's rows and columns can be taken back or made again any more. What its records kept is let go.</summary>
    public void ForgetStructureHistory(Sheet sheet)
    {
        sheet.StructureDone.Clear();
        sheet.StructureUndone.Clear();
    }

    string? NewChange(Sheet sheet, bool rows, bool insert, int at, int count)
    {
        var record = new StructureRecord { Rows = rows, Insert = insert, At = at, Count = count };
        string? why = Change(sheet, record, insert, restore: 0);
        if (why != null) return why;
        sheet.StructureDone.Add(record);
        sheet.StructureUndone.Clear();
        Replaced.Begin(record);
        return null;
    }

    /// <summary>
    /// Makes the change of a record, or its opposite. <paramref name="restore"/> is the number of the change that
    /// this one takes back or makes again, or 0: what that change remembered in the formulas opens again.
    /// </summary>
    string? Change(Sheet sheet, StructureRecord record, bool insert, int restore)
    {
        Own(sheet);
        if (Loading) throw new InvalidOperationException("Rows and columns move only once the workbook has been read.");
        bool rows = record.Rows;
        int at = record.At, count = record.Count, limit = rows ? Sheet.MaxRows : Sheet.MaxColumns;
        if (at < 0 || count < 1 || at >= limit || count > limit - at) return rows ? "The worksheet has no such rows." : "The worksheet has no such columns.";
        // Nothing waits to be calculated while cells move: what the calculator keeps by position starts again.
        Calc.Recalculate();
        List<SpillArea>? parted = null;
        string? why = (insert ? NoRoom(sheet, rows, count) : null) ?? SplitsArray(sheet, rows, insert, at, count, ref parted);
        if (why != null) return why;
        if (parted != null) Calc.EmptyForLines(sheet, parted);

        var step = new LineChange(sheet.Name, rows, insert, at, count, ++structureChanges, restore);
        // Lines put in to take a change back come out again without a trace: whoever filled them fills them again.
        bool keeps = !insert && !record.Insert;
        var attic = insert ? null : new Attic();
        var pieces = Lift(sheet, step, attic);
        if (!insert) { record.RowCountBefore = sheet.RowCount; record.ColumnCountBefore = sheet.ColumnCount; }
        MoveCells(sheet, step, keeps ? attic : null);
        if (insert && record.Attic != null)
        {
            PutBack(sheet, step, record, record.Attic, pieces);
            record.Attic = null;
        }
        else if (keeps) record.Attic = attic;
        long clock = ++Clock;
        foreach (var column in sheet.Columns) column?.Recount(clock);

        var marks = Seat(pieces);
        Calc.LinesMoved(sheet, rows, insert, at, count);
        foreach (var (placement, row0, row1) in marks) Calc.MarkRows(placement, row0, row1);
        foreach (var definition in Formulas.All)
        {
            // Where cells are, which cell of a range on another worksheet stands in the formula's row or column, and
            // what a name refers to: none of these shows in the references themselves.
            if (!definition.AsksWhere && !definition.ReadsByPlace && !definition.UsesNames) continue;
            foreach (var placement in definition.Placements) Calc.MarkRows(placement, 0, Sheet.MaxRows - 1);
        }
        if (parted != null)
            foreach (var area in parted) FillAgain(sheet, step, area);
        if (StructureMarksReaders)
            for (int c = rows ? 0 : at; c < sheet.Columns.Length; c++)
                if (sheet.Columns[c] != null) Calc.RowsChanged(sheet, c, rows ? at : 0, Sheet.MaxRows - 1);
        if (rows) sheet.ForgetHiddenRows();
        record.LastId = step.Id;
        return null;
    }

    // ---- what cannot be done ----

    static string? NoRoom(Sheet sheet, bool rows, int count)
    {
        if (rows)
        {
            if (sheet.RowCount <= Sheet.MaxRows - count) return null;
            foreach (var column in sheet.Columns)
                if (column != null && column.HoldsAnything(Sheet.MaxRows - count, Sheet.MaxRows - 1))
                    return "There is no room: this would move cells past the last row of the worksheet.";
            return null;
        }
        for (int c = Sheet.MaxColumns - count; c < sheet.Columns.Length; c++)
            if (sheet.Columns[c] is { } column && column.HoldsAnything(0, Sheet.MaxRows - 1))
                return "There is no room: this would move cells past the last column of the worksheet.";
        return null;
    }

    /// <summary>
    /// The range that an old array formula fills moves whole or goes whole: rows or columns put inside it, or taken
    /// out of part of it, would leave an array that is no formula's result. A dynamic array gives way, as in Excel:
    /// its cells are emptied, and it fills them anew from where its formula then stands. It gives way only where its
    /// results were worked out here; what a file saved, and nothing here has confirmed, would be lost.
    /// </summary>
    /// <param name="parted">The dynamic arrays that the change goes through.</param>
    static string? SplitsArray(Sheet sheet, bool rows, bool insert, int at, int count, ref List<SpillArea>? parted)
    {
        foreach (var area in sheet.Spills)
        {
            int first = rows ? area.Row : area.Col, last = first + (rows ? area.Rows : area.Cols) - 1;
            bool splits = insert ? at > first && at <= last : at <= last && at + count > first && !(at <= first && at + count > last);
            if (!splits) continue;
            if (sheet.GetFormulaKind(area.Row, area.Col) != FormulaKind.Dynamic ||
                (sheet.Columns[area.Col]!.State(area.Row) & (CellFlags.Saved | CellFlags.Held)) != 0)
                return "This would split the results of an array formula.";
            (parted ??= []).Add(area);
        }
        return null;
    }

    /// <summary>
    /// An array that the change went through, given as it stood before: its formula is to be worked out again, if it is
    /// still there, and so is whatever read a cell that the array filled, wherever that cell is now.
    /// </summary>
    void FillAgain(Sheet sheet, in LineChange step, SpillArea area)
    {
        int row0 = area.Row, row1 = area.Row + area.Rows - 1, col0 = area.Col, col1 = area.Col + area.Cols - 1;
        int line = step.Rows ? area.Row : area.Col;
        bool stays = step.Insert || line < step.At || line >= step.End;
        if (step.Rows) (row0, row1) = Now(step, row0, row1); else (col0, col1) = Now(step, col0, col1);
        for (int c = col0; c <= col1 && row0 <= row1; c++) Calc.RowsChanged(sheet, c, row0, row1);
        if (!stays) return;     // it waits with its rows or columns, and is worked out when they come back
        int row = step.Rows ? step.Moved(area.Row) : area.Row, col = step.Rows ? area.Col : step.Moved(area.Col);
        var definition = Formulas.Definition(sheet.Columns[col]!.Formulas![row] - 1);
        Calc.MarkRows(definition.FindPlacement(sheet, col)!, row, row);

        // From the first line of the array to its last: with the lines put in between, or without those taken out.
        static (int First, int Last) Now(in LineChange step, int first, int last) => step.Insert
            ? (step.Moved(first), Math.Min(step.Moved(last), step.Limit - 1))
            : (Math.Min(first, step.At), last < step.End ? step.At - 1 : last - step.Count);
    }

    // ---- the formulas, as text ----

    /// <summary>
    /// Every formula of the workbook as it reads after the change, in runs of rows that hold one formula. The formulas
    /// in rows or columns that go are put in the attic as they stand. The workbook's names, and the formulas that wait
    /// in the records of other worksheets or on the shelf of a worksheet that is out, are rewritten where they are.
    /// Without a worksheet: every formula as it stands, and nothing rewritten.
    /// </summary>
    List<FormulaPiece> Lift(Sheet? sheet, in LineChange step, Attic? attic)
    {
        var breaks = new List<int>();
        if (sheet != null)
        {
            foreach (var names in NameTables())
            {
                // A worksheet's own name means that worksheet's cells where it names no worksheet (Parser.Defined).
                bool own = ReferenceEquals(names, sheet.Names);
                foreach (string name in names.Keys.ToArray())
                {
                    bool moved = false;
                    string? now = StructureText.Rewrite(names[name], home: own, step, ofName: true, ref moved);
                    if (now != null) names[name] = now;
                }
            }
            foreach (var other in sheets.Concat(shelved))
            {
                if (ReferenceEquals(other, sheet)) continue;
                if (other.Shelf != null) other.Shelf = Rewritten(other.Shelf, step, breaks);
                foreach (var record in other.StructureDone)
                    if (record.Attic != null && record.Attic.Formulas.Count > 0) record.Attic.Formulas = Rewritten(record.Attic.Formulas, step, breaks);
            }
        }

        var pieces = new List<FormulaPiece>();
        // A name with an apostrophe is written with two in a formula, so the name as it is would not be found there.
        bool alwaysLook = sheet != null && step.SheetName.Contains('\'');
        foreach (var d in Formulas.All)
        {
            bool mentions = sheet != null && (alwaysLook || d.Text.Contains(step.SheetName, StringComparison.OrdinalIgnoreCase));
            int asWritten = -1;
            foreach (var p in d.Placements)
            {
                int look = sheet == null ? 0 : ReferenceEquals(p.Sheet, sheet) ? 2 : mentions ? 1 : 0;
                var runs = p.Rows;
                for (int i = 0; i < runs.Count; i++)
                {
                    int a = runs.Start(i), b = runs.End(i);
                    if (p.Col == d.HomeCol && d.HomeRow >= a && d.HomeRow <= b)
                    {
                        // The cell the formula was first read in keeps its text as entered; the others read as this
                        // engine spells them. Where the two differ, that cell goes by itself.
                        if (asWritten < 0) asWritten = d.Text == FormulaKey.Shifted(d.Text, 0, 0) ? 0 : 1;
                        if (asWritten == 1)
                        {
                            if (d.HomeRow > a) Run(a, d.HomeRow - 1, false, p, look, step, breaks, pieces, attic);
                            Run(d.HomeRow, d.HomeRow, true, p, look, step, breaks, pieces, attic);
                            if (d.HomeRow < b) Run(d.HomeRow + 1, b, false, p, look, step, breaks, pieces, attic);
                            continue;
                        }
                    }
                    Run(a, b, false, p, look, step, breaks, pieces, attic);
                }
            }
        }
        return pieces;

        static List<FormulaPiece> Rewritten(List<FormulaPiece> waiting, in LineChange step, List<int> breaks)
        {
            var kept = new List<FormulaPiece>(waiting.Count);
            foreach (var piece in waiting) Split(piece, home: false, step, breaks, kept, null);
            return kept;
        }

        // look: 0, a formula on another worksheet that does not name this one, and reads as before; 1, one on
        // another worksheet that may name this one; 2, one on this worksheet.
        static void Run(int row0, int row1, bool written, Placement placement, int look, in LineChange step, List<int> breaks, List<FormulaPiece> pieces, Attic? attic)
        {
            var definition = placement.Definition;
            var (rows, cols) = (definition.FixedRows, definition.FixedCols);
            if (definition.Refused) (rows, cols) = placement.Sheet.Workbook.Calc.RefusedSize(placement.Sheet, row0, row1, placement.Col, definition);
            var piece = new FormulaPiece
            {
                Sheet = placement.Sheet, Col = placement.Col, Row0 = row0, Row1 = row1,
                Text = definition.TextAt(row0, placement.Col),
                Kind = definition.Kind, FixedRows = rows, FixedCols = cols, Refused = definition.Refused, AsWritten = written,
                ReadBeyond = definition.ReadBeyond, From = definition,
            };
            if (look == 0) pieces.Add(piece);
            else Split(piece, look == 2, step, breaks, pieces, attic);
        }
    }

    /// <summary>
    /// One run of a formula after the change: where it now stands and how it now reads. The run is parted where the
    /// change may treat its rows differently (StructureText.Breaks); a part whose last row reads as its first row
    /// would there is still one formula, and of any other part each row is rewritten by itself.
    /// </summary>
    /// <param name="home">The run stands on the worksheet that changes.</param>
    /// <param name="attic">Where the formulas in rows or columns taken out go.</param>
    static void Split(in FormulaPiece piece, bool home, in LineChange step, List<int> breaks, List<FormulaPiece> output, Attic? attic)
    {
        int col = piece.Col;
        if (home && !step.Rows)
        {
            if (!step.Insert && col >= step.At && col < step.End) { attic!.Formulas.Add(piece with { From = null }); return; }
            col = step.Moved(col);
        }
        int a = piece.Row0, b = piece.Row1;
        if (a == b) { Part(piece, a, a, col, home, step, output, attic); return; }
        breaks.Clear();
        StructureText.Breaks(piece.Text, a, home, step, breaks);
        breaks.Sort();
        int p = a;
        for (int i = 0; i <= breaks.Count && p <= b; i++)
        {
            int next = i < breaks.Count ? Math.Min(breaks[i], b + 1) : b + 1;
            if (next <= p) continue;
            Part(piece, p, next - 1, col, home, step, output, attic);
            p = next;
        }
    }

    static void Part(in FormulaPiece piece, int p, int q, int col, bool home, in LineChange step, List<FormulaPiece> output, Attic? attic)
    {
        string textP = p == piece.Row0 ? piece.Text : FormulaKey.Shifted(piece.Text, p - piece.Row0, 0);
        if (home && step.Rows && !step.Insert && p >= step.At && p < step.End)
        {
            // Rows taken out take their formulas with them, as they stand. (The run was parted at the first row that stays.)
            attic!.Formulas.Add(piece with { Row0 = p, Row1 = q, Text = textP, From = null });
            return;
        }
        int shift = home && step.Rows ? step.Moved(p) - p : 0;
        bool movedP = false;
        string newP = StructureText.Rewrite(textP, home, step, false, ref movedP) ?? textP;
        if (q > p)
        {
            string textQ = FormulaKey.Shifted(piece.Text, q - piece.Row0, 0);
            bool movedQ = false;
            string newQ = StructureText.Rewrite(textQ, home, step, false, ref movedQ) ?? textQ;
            if (newQ != FormulaKey.Shifted(newP, q - p, 0))
            {
                for (int r = p; r <= q; r++)
                {
                    string textR = r == p ? textP : r == q ? textQ : FormulaKey.Shifted(piece.Text, r - piece.Row0, 0);
                    bool moved = false;
                    string newR = StructureText.Rewrite(textR, home, step, false, ref moved) ?? textR;
                    output.Add(piece with { Col = col, Row0 = r + shift, Row1 = r + shift, Text = newR, Mark = piece.Mark || moved });
                }
                return;
            }
            movedP |= movedQ;
        }
        output.Add(piece with { Col = col, Row0 = p + shift, Row1 = q + shift, Text = newP, Mark = piece.Mark || movedP });
    }

    // ---- the cells ----

    /// <summary>
    /// Moves the cells of the worksheet, and the ranges that array formulas fill. What rows or columns taken out held
    /// goes to the attic when there is one. The formula numbers in the columns are not kept right: Seat writes them.
    /// </summary>
    void MoveCells(Sheet sheet, in LineChange step, Attic? attic)
    {
        int at = step.At, count = step.Count;
        var areas = sheet.Spills;
        if (step.Rows)
        {
            int used = sheet.RowCount;
            if (step.Insert)
            {
                foreach (var column in sheet.Columns) column?.InsertRows(at, count, used);
                if (at < used) sheet.RowCount = Math.Min(Sheet.MaxRows, used + count);
                areas.Move(area => { if (area.Row >= at) area.Row += count; return true; });
                return;
            }
            for (int c = 0; c < sheet.Columns.Length; c++)
            {
                var column = sheet.Columns[c];
                if (column == null || column.Capacity <= at) continue;
                int n = Math.Min(count, column.Capacity - at);
                if (attic != null && column.HoldsAnything(at, at + n - 1)) attic.Cells.Add(column.Take(c, at, n));
                column.DeleteRows(at, count);
            }
            if (at < used) sheet.RowCount = used - Math.Min(count, used - at);
            areas.Move(area =>
            {
                if (area.Row >= at + count) area.Row -= count;
                else if (area.Row >= at) { attic?.Areas.Add(area); return false; }
                return true;
            });
            return;
        }

        var columns = sheet.Columns;
        if (step.Insert)
        {
            int used = Math.Min(columns.Length, sheet.ColumnCount);
            if (at < used)
            {
                int length = Math.Min(Sheet.MaxColumns, used + count);
                if (length > columns.Length) { Array.Resize(ref sheet.Columns, length); columns = sheet.Columns; }
                int moving = Math.Min(used, Sheet.MaxColumns - count) - at;
                Array.Copy(columns, at, columns, at + count, moving);
                Array.Clear(columns, at, count);
            }
            if (at < sheet.ColumnCount) sheet.ColumnCount = Math.Min(Sheet.MaxColumns, sheet.ColumnCount + count);
            areas.Move(area => { if (area.Col >= at) area.Col += count; return true; });
            return;
        }
        if (at < columns.Length)
        {
            int end = Math.Min(at + count, columns.Length), tail = columns.Length - end;
            for (int c = at; c < end; c++)
            {
                var column = columns[c];
                if (column == null) continue;
                CircularCells -= column.CircularCount;
                column.PutAway();
                attic?.Columns.Add((c, column));
            }
            Array.Copy(columns, end, columns, at, tail);
            Array.Clear(columns, at + tail, end - at);
        }
        if (at < sheet.ColumnCount) sheet.ColumnCount -= Math.Min(count, sheet.ColumnCount - at);
        areas.Move(area =>
        {
            if (area.Col >= at + count) area.Col -= count;
            else if (area.Col >= at) { attic?.Areas.Add(area); return false; }
            return true;
        });
    }

    /// <summary>
    /// Rows or columns that a change took out stand empty in the worksheet again: what they held comes back. The
    /// formulas come back as text, to be seated with the others and worked out again.
    /// </summary>
    void PutBack(Sheet sheet, in LineChange step, StructureRecord record, Attic attic, List<FormulaPiece> pieces)
    {
        foreach (var cells in attic.Cells) sheet.Col(cells.Col).PutBack(step.At, cells);
        foreach (var (col, column) in attic.Columns)
        {
            if (col >= sheet.Columns.Length) Array.Resize(ref sheet.Columns, Math.Min(Sheet.MaxColumns, Math.Max(col + 1, sheet.Columns.Length * 2)));
            sheet.Columns[col] = column;
            CircularCells += column.CircularCount;
        }
        foreach (var area in attic.Areas) sheet.Spills.Add(area);
        sheet.RowCount = Math.Max(sheet.RowCount, record.RowCountBefore);
        sheet.ColumnCount = Math.Max(sheet.ColumnCount, record.ColumnCountBefore);
        foreach (var piece in attic.Formulas) pieces.Add(piece with { Mark = true });
    }

    // ---- seating ----

    /// <summary>
    /// Starts the table of formulas and the lists of who reads what again, and enters every formula where it now
    /// stands. Returns the runs to mark for calculation, which can only be done once the calculator has been told.
    /// </summary>
    /// <param name="readAnew">The formulas that are not taken over as they were read, though their text is as it was.</param>
    List<(Placement Placement, int Row0, int Row1)> Seat(List<FormulaPiece> pieces, Func<FormulaDefinition, bool>? readAnew = null)
    {
        var former = Formulas.StartAgain();
        if (readAnew != null)
        {
            var again = new List<string>();
            foreach (var (key, definition) in former)
                if (readAnew(definition)) again.Add(key);
            foreach (string key in again) former.Remove(key);
        }
        foreach (var sheet in sheets)
        {
            sheet.Dependents = new DependentsOfColumn?[8];
            sheet.DependentsOfManyColumns.Clear();
            foreach (var column in sheet.Columns)
            {
                if (column?.Formulas == null) continue;
                Array.Clear(column.Formulas);
                column.FormulaCount = 0;
            }
        }
        var marks = new List<(Placement, int, int)>();
        Seat(pieces, written: true, StructureAdopts ? former : null, marks);
        Seat(pieces, written: false, StructureAdopts ? former : null, marks);
        return marks;
    }

    void Seat(List<FormulaPiece> pieces, bool written, Dictionary<string, FormulaDefinition>? former, List<(Placement, int, int)> marks)
    {
        for (int i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            if (piece.AsWritten != written) continue;
            var column = piece.Sheet.Col(piece.Col);
            column.EnsureExactly(piece.Row1 + 1);
            column.EnsureFormulas();
            var definition = Formulas.Intern(piece.Text, piece.Sheet, piece.Row0, piece.Col, piece.Kind, piece.FixedRows, piece.FixedCols, piece.Refused, former);
            if (piece.ReadBeyond) Formulas.ReadsBeyond(definition);
            int n = piece.Row1 - piece.Row0 + 1;
            Array.Fill(column.Formulas!, definition.Id + 1, piece.Row0, n);
            column.FormulaCount += n;
            Formulas.CellCount += n;
            var placement = definition.Place(piece.Sheet, piece.Col);
            placement.Rows.AddRun(piece.Row0, piece.Row1);
            Calc.RowAdded(placement, piece.Row0);
            if (n > 1) Calc.RowAdded(placement, piece.Row1);
            piece.Sheet.Extend(piece.Row1);
            if (piece.Mark) marks.Add((placement, piece.Row0, piece.Row1));
        }
    }
}
