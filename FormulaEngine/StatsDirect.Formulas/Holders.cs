#nullable enable
using System.Collections.Generic;

namespace StatsDirect.Formulas;

/// <summary>
/// Which of two array formulas that want the same cells has them, once a change has been taken back.
///
/// The first of the two to be worked out has the cells, as in Excel (SettleContests). When the one that has them is
/// cleared, the other moves in; and when that is taken back, both formulas are there again as they were, but the cells
/// are the other one's now, for nothing in the formulas says who came first. Whoever takes the change back knows which
/// cells every array filled before it, and says so here (Session: "holders"). The same is needed where a workbook is made
/// again from the changes to it (Codex's third review of 1.4.0, finding 11).
///
/// Every array is named, not only one whose cells another wants: C5, =SEQUENCE(1,5), fills E5, and E3,
/// =IFERROR(C5,SEQUENCE(5)), is one value. While something stands in the way of C5, E3 fills E5, and keeps C5 out from
/// then on, though before nothing was to be seen of two arrays that want the same cell.
///
/// It settles whose turn comes first and no more: neither of two that want the same cells is one to rely on, whoever
/// has them, and what an array fills is what its formula gives now.
/// </summary>
internal sealed partial class Calculator
{
    /// <summary>Cells kept free for an array formula until the calculation is done.</summary>
    readonly record struct Kept(Sheet Sheet, int Row, int Col, int Rows, int Cols)
    {
        public bool IsFor(Sheet sheet, int row, int col) => ReferenceEquals(Sheet, sheet) && row == Row && col == Col;
        public bool Meets(Sheet sheet, int row, int col, int rows, int cols) =>
            ReferenceEquals(Sheet, sheet) && row < Row + Rows && Row < row + rows && col < Col + Cols && Col < col + cols;
    }

    readonly List<Kept> kept = [];

    /// <summary>
    /// The dynamic array formula in this cell filled these cells, its own first, and is to have them again: the other dynamic
    /// arrays that fill some of them now give their cells up, and in the next calculation nothing else fills them until
    /// everything has been worked out. (Not only until this formula has: how large it is may depend on another that
    /// comes later, or on one of those that want its cells.) Where something else stands there, a result on hold of the
    /// file's or an array that has its cells for good, nobody is moved.
    /// </summary>
    internal void GiveBack(Sheet sheet, int row, int col, int rows, int cols)
    {
        if (PlacementAt(sheet, row, col) is not { Definition.Kind: FormulaKind.Dynamic } holder || IsFilesOnHold(sheet, row, col)) return;
        if (Fills(sheet, row, col, rows, cols))
        {
            // It has them still. But it may be worked out again itself, and another that wants them may come before it.
            kept.Add(new Kept(sheet, row, col, rows, cols));
            return;
        }
        List<(SpillArea Area, Placement Formula)>? others = null;
        if (sheet.Spills.Count != 0)
            foreach (var area in sheet.Spills.Over(row, row + rows - 1, col, col + cols - 1))
            {
                if (area.Row == row && area.Col == col) continue;
                if (PlacementAt(sheet, area.Row, area.Col) is not { Definition.Kind: FormulaKind.Dynamic } other || IsFilesOnHold(sheet, area.Row, area.Col)) return;
                (others ??= []).Add((area, other));
            }
        foreach (var (area, other) in others ?? [])
        {
            ClearSpill(sheet, area);
            MarkCell(other, area.Row);
        }
        MarkCell(holder, row);
        kept.Add(new Kept(sheet, row, col, rows, cols));
    }

    /// <summary>Whether the array formula in this cell fills all of a range that begins there.</summary>
    static bool Fills(Sheet sheet, int row, int col, int rows, int cols) =>
        sheet.Spills.Count != 0 && sheet.SpillAnchoredAt(row, col) is { } own && own.Rows >= rows && own.Cols >= cols;

    static bool IsFilesOnHold(Sheet sheet, int row, int col) =>
        sheet.ColOrNull(col)?.Flags is { } flags && row < flags.Length && (flags[row] & FileValueOnHold) == FileValueOnHold;

    /// <summary>Whether some of the cells an array would fill are kept for another.</summary>
    bool KeptForAnother(Sheet sheet, int row, int col, int rows, int cols)
    {
        foreach (var k in kept)
            if (k.Meets(sheet, row, col, rows, cols) && !k.IsFor(sheet, row, col)) return true;
        return false;
    }

    /// <summary>
    /// Everything has been worked out with those cells kept, the doubts too (Rederive). What an array does not fill of them is
    /// free from now on, and the formulas that want it are tried again. True when there is one. (A calculation that is broken off does not come
    /// here: the cells stay kept for the next.)
    /// </summary>
    bool LetGo()
    {
        int before = runs.Count;
        var all = kept.ToArray();
        kept.Clear();
        rederived = 0;
        foreach (var (sheet, row, col, rows, cols) in all)
            if (!Fills(sheet, row, col, rows, cols))
                for (int c = col; c < col + cols; c++) WakeWanting(new Run(sheet, c, row, row + rows - 1));
        return runs.Count != before;
    }
}
