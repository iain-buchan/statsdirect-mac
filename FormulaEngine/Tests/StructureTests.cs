using System.Diagnostics;
using System.Globalization;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Rows and columns put into a worksheet and taken out of it, in the engine (Structure.cs). The text of the formulas
/// has its own tests (StructureTextTests); these are about the cells: that values, formulas, array results and the
/// marks a cell keeps arrive where they belong, that every formula which may give another result is worked out again,
/// and that a change taken back leaves the workbook as it was.
///
/// The main check keeps a plain model beside the engine: a table of cells for each worksheet, moved one cell at a
/// time, each formula rewritten by itself. After every step a new workbook is built from the model and calculated,
/// and the engine's workbook must be the same in every cell: value, formula, array size and marks. The engine does
/// none of this cell by cell (it moves blocks, keeps a column of formulas as one formula, and takes over formulas as
/// they were read), so the two ways meet only in the answer. The histories are run with those short cuts on and off,
/// and with the wider marking of readers on and off: the workbook must come out the same every time.
/// </summary>
static partial class StructureTests
{
    public static void All()
    {
        T.Run("rows and columns that move: cases by hand", Cases);
        T.Run("what cannot be done to rows and columns is refused, and nothing changes", Refusals);
        T.Run("values that came with a file move with their cells, on hold or not", SavedValues);
        T.Run("the counts the engine keeps of circular and uncalculated cells move with the cells", Counts);
        T.Run("rows and columns put in and taken out among the cells that a dynamic array fills", ThroughArrays);
        T.Run("an array formula without room is tried again when rows and columns change its room", WithoutRoom);
        T.Run("changes to two worksheets are taken back in any order, though an array of one has grown over the other's", InAnyOrder);
        T.Run("the last rows and columns come back, and ranges read them again", LastLines);
        T.Run("a range that comes to hold every column is written as whole rows, each row by itself", EveryColumn);
        T.Run("an answer kept for a range is not used again after the range's cells moved", KeptAnswers);
        T.Run("a run of rows joins a set of rows as its rows would one by one", RunsOfRows);
        T.Run("every change to rows and columns taken back gives the workbook as it was, to the letter", AllTakenBack);
        T.RunLong("a workbook changed step by step is the workbook built afresh from what it should hold", Histories);
        T.Run("a column of 100,000 formulas is still one formula when rows move", LongColumn);
        T.Run("worksheets renamed, added, deleted, taken out and put back: cases by hand", SheetCases);
        T.Run("what cannot be done to worksheets is refused, and nothing changes", SheetRefusals);
        T.Run("a worksheet's name written with other capitals is kept as written, cell by cell", SheetNameCapitals);
        T.Run("a renamed worksheet leaves the results that came with a file alone", SheetSavedValues);
        T.Run("a worksheet taken out and put back keeps its cells, its changes and its counts", SheetOutAndBack);
        T.Run("a worksheet that is out or deleted holds no formula and takes no edits, and a name that reads it gives #REF!", SheetOutNamesAndEdits);
        T.Run("renames and changes to rows and columns taken back in any order give the workbook as it was", RenamesTakenBack);
        T.RunLong("a workbook whose worksheets change step by step is the workbook built afresh from what it should hold", SheetHistories);
    }

    static string A1(int row, int col) => Tokenizer.ColumnLetters(col) + (row + 1).ToString(CultureInfo.InvariantCulture);

    static void Done(string? why, string what) => T.True(why == null, $"{what} was refused: {why}");

    // ---- by hand ----

    static void Cases()
    {
        var book = new Workbook();
        var s = book.AddSheet("Sheet1");
        var data = book.AddSheet("Data");
        for (int r = 0; r < 5; r++) { s.SetNumber(r, 0, r + 1); data.SetNumber(r, 0, 10 * (r + 1)); }
        s.SetFormula(0, 1, "=SUM(A1:A5)");
        s.SetFormula(1, 1, "=A5");
        s.SetFormula(2, 1, "=ROW()");
        s.SetFormula(3, 1, "=SUM(A:A)");
        s.SetFormula(4, 1, "=Data!A3+A$1");
        data.SetFormula(0, 1, "=SUM(Sheet1!A2:A4)");
        data.SetFormula(1, 1, "=Sheet1!$A$5");
        book.Recalculate();
        Is(s, "B1", "SUM(A1:A5)", 15); Is(s, "B2", "A5", 5); Is(s, "B3", "ROW()", 3); Is(s, "B4", "SUM(A:A)", 15); Is(s, "B5", "Data!A3+A$1", 31);
        Is(data, "B1", "SUM(Sheet1!A2:A4)", 9); Is(data, "B2", "Sheet1!$A$5", 5);

        // A row put in inside the ranges: they stretch, single cells follow, and ROW() says where it now is.
        Done(book.InsertRows(s, 2, 1), "a row before row 3");
        book.Recalculate();
        Is(s, "B1", "SUM(A1:A6)", 15); Is(s, "B2", "A6", 5); Is(s, "B4", "ROW()", 4); Is(s, "B5", "SUM(A:A)", 15); Is(s, "B6", "Data!A3+A$1", 31);
        Is(data, "B1", "SUM(Sheet1!A2:A5)", 9); Is(data, "B2", "Sheet1!$A$6", 5);
        T.True(s.GetValue(2, 0).IsEmpty && s.GetFormula(2, 1) == null, "the row put in is empty");
        s.SetNumber(2, 0, 100);
        book.Recalculate();
        Is(s, "B1", "SUM(A1:A6)", 115); Is(s, "B5", "SUM(A:A)", 115); Is(data, "B1", "SUM(Sheet1!A2:A5)", 109);

        // Rows taken out: a range loses the part that went, a cell that went is #REF!, and what read the rows knows.
        Done(book.DeleteRows(s, 4, 2), "rows 5 and 6 taken out");
        book.Recalculate();
        Is(s, "B1", "SUM(A1:A4)", 106); Error(s, "B2", "#REF!", ErrorCode.Ref); Is(s, "B4", "ROW()", 4);
        Is(data, "B1", "SUM(Sheet1!A2:A4)", 105); Error(data, "B2", "Sheet1!#REF!", ErrorCode.Ref);
        T.True(s.GetFormula(4, 1) == null && s.GetValue(4, 1).IsEmpty, "the formulas in the rows taken out went with them");

        // Taken back: the rows return with what they held, and the references read as they did.
        Done(book.UndoStructure(s), "taking the rows' removal back");
        book.Recalculate();
        Is(s, "B1", "SUM(A1:A6)", 115); Is(s, "B2", "A6", 5); Is(s, "B5", "SUM(A:A)", 115); Is(s, "B6", "Data!A3+A$1", 31);
        Is(data, "B1", "SUM(Sheet1!A2:A5)", 109); Is(data, "B2", "Sheet1!$A$6", 5);
        // And made again, and taken back twice: the workbook of the beginning, with the number entered in between gone
        // with the row that was put in for it.
        Done(book.RedoStructure(s), "taking the rows out again");
        book.Recalculate();
        Is(s, "B1", "SUM(A1:A4)", 106); Error(data, "B2", "Sheet1!#REF!", ErrorCode.Ref);
        Done(book.UndoStructure(s), "taking it back again");
        Done(book.UndoStructure(s), "taking the row put in back");
        book.Recalculate();
        Is(s, "B1", "SUM(A1:A5)", 15); Is(s, "B2", "A5", 5); Is(s, "B3", "ROW()", 3); Is(s, "B4", "SUM(A:A)", 15); Is(s, "B5", "Data!A3+A$1", 31);
        Is(data, "B1", "SUM(Sheet1!A2:A4)", 9); Is(data, "B2", "Sheet1!$A$5", 5);
        T.Same(book.StructureUndoCount(s), 0, "changes left to take back");
        T.Same(book.StructureRedoCount(s), 2, "changes left to make again");
        Check(book, "rows put in and taken out, and all taken back");

        // Columns: the formulas move with their column and read the column that moved.
        Done(book.InsertColumns(s, 0, 2), "two columns before A");
        book.Recalculate();
        Is(s, "D1", "SUM(C1:C5)", 15); Is(s, "D3", "ROW()", 3); Is(s, "D4", "SUM(C:C)", 15); Is(s, "D5", "Data!A3+C$1", 31);
        Is(data, "B1", "SUM(Sheet1!C2:C4)", 9); Is(data, "B2", "Sheet1!$C$5", 5);
        T.Same(book.StructureRedoCount(s), 0, "a new change forgets what could have been made again");
        Done(book.DeleteColumns(s, 2, 1), "the column of numbers taken out");
        book.Recalculate();
        Error(s, "C1", "SUM(#REF!)", ErrorCode.Ref); Is(s, "C3", "ROW()", 3); Error(s, "C4", "SUM(#REF!)", ErrorCode.Ref);
        Error(data, "B1", "SUM(Sheet1!#REF!)", ErrorCode.Ref); Error(data, "B2", "Sheet1!#REF!", ErrorCode.Ref);
        Check(book, "a column taken out");
        Done(book.UndoStructure(s), "taking the column's removal back");
        Done(book.UndoStructure(s), "taking the two columns back");
        book.Recalculate();
        Is(s, "B1", "SUM(A1:A5)", 15); Is(s, "B4", "SUM(A:A)", 15); Is(s, "B5", "Data!A3+A$1", 31); Is(data, "B1", "SUM(Sheet1!A2:A4)", 9);

        // An array formula moves with the cells it fills, and a formula that reads them reads them where they are.
        s.SetFormula(0, 3, "=SEQUENCE(3)*A1");
        s.SetFormula(0, 4, "=SUM(D1:D3)");
        book.Recalculate();
        Is(s, "E1", "SUM(D1:D3)", 6);
        T.Same(Size(s, 0, 3), "3 by 1", "the array's size");
        Done(book.InsertRows(s, 0, 2), "two rows before row 1");
        book.Recalculate();
        Is(s, "E3", "SUM(D3:D5)", 6);
        T.Same(Size(s, 2, 3), "3 by 1", "the array's size where it now stands");
        T.Same(Size(s, 0, 3), "none", "an array where it stood");
        T.Same(s.GetNumber(4, 3), 3.0, "the array's last value");
        T.True(s.GetState(4, 3).Spilled && !s.GetState(1, 3).Spilled, "the marks of the array's cells moved with them");
        s.SetNumber(2, 0, 2);       // A3, the 1 that the array multiplies by
        book.Recalculate();
        Is(s, "E3", "SUM(D3:D5)", 12);
        Done(book.DeleteRows(s, 2, 3), "the array's rows taken out");
        book.Recalculate();
        Is(s, "B3", "SUM(A:A)", 9);                         // the whole column, less the three numbers that went
        Error(s, "B4", "Data!A3+#REF!", ErrorCode.Ref);     // it read A$3, which went
        T.Same(Size(s, 2, 3), "none", "an array where the rows were");
        Check(book, "an array's rows taken out");
        Done(book.UndoStructure(s), "taking the removal back");
        book.Recalculate();
        Is(s, "E3", "SUM(D3:D5)", 12);
        T.Same(Size(s, 2, 3), "3 by 1", "the array, back");
        T.Same(s.GetNumber(4, 3), 6.0, "its last value");
        Is(s, "B6", "SUM(A:A)", 16); Is(s, "B7", "Data!A3+A$3", 32);
        Check(book, "an array's rows back");
    }

    static string Size(Sheet sheet, int row, int col) => sheet.GetSpillSize(row, col) is { } size ? $"{size.Rows} by {size.Cols}" : "none";

    static void Is(Sheet sheet, string a1, string formula, double value)
    {
        var (r, c) = Book.At(a1);
        T.Same(sheet.GetFormula(r, c), formula, $"the formula in {sheet.Name}!{a1}");
        T.Same(Book.Show(sheet.GetValue(r, c)), Book.Show(Value.Num(value)), $"the value of {sheet.Name}!{a1}");
    }

    static void Error(Sheet sheet, string a1, string formula, ErrorCode error)
    {
        var (r, c) = Book.At(a1);
        T.Same(sheet.GetFormula(r, c), formula, $"the formula in {sheet.Name}!{a1}");
        T.Same(Book.Show(sheet.GetValue(r, c)), Book.Show(Value.Err(error)), $"the value of {sheet.Name}!{a1}");
    }

    // ---- what is refused ----

    static void Refusals()
    {
        var book = new Workbook();
        var s = book.AddSheet("Sheet1");
        s.SetNumber(0, 1, 7);
        s.SetFormula(0, 0, "=SEQUENCE(4)*B1", FormulaKind.Fixed, 4, 1);
        s.SetFormula(5, 2, "=SEQUENCE(2,3)", FormulaKind.Fixed, 2, 3);
        book.Recalculate();
        var before = Picture(book);

        void Refused(string? why, string expected, string what)
        {
            T.True(why != null && why.Contains(expected), $"{what}: expected a refusal about \"{expected}\", got {why ?? "none"}");
            Same(Picture(book), before, what + ": the workbook after the refusal");
            T.Same(book.StructureUndoCount(s), 0, what + ": nothing to take back");
        }
        Refused(book.InsertRows(s, 2, 1), "split", "a row inside an array");
        Refused(book.InsertRows(s, 3, 5), "split", "rows before an array's last row");
        Refused(book.DeleteRows(s, 1, 2), "split", "the middle of an array taken out");
        Refused(book.DeleteRows(s, 0, 2), "split", "the top of an array taken out");
        Refused(book.DeleteRows(s, 3, 9), "split", "the foot of one array and all of another taken out");
        Refused(book.InsertColumns(s, 3, 1), "split", "a column inside an array");
        Refused(book.DeleteColumns(s, 4, 3), "split", "part of an array's columns taken out");
        Refused(book.InsertRows(s, 0, 0), "no such rows", "no rows at all");
        Refused(book.InsertRows(s, -1, 1), "no such rows", "a row before the first");
        Refused(book.DeleteRows(s, Sheet.MaxRows, 1), "no such rows", "a row after the last");
        Refused(book.DeleteRows(s, Sheet.MaxRows - 1, 2), "no such rows", "rows past the last");
        Refused(book.InsertColumns(s, Sheet.MaxColumns - 1, 2), "no such columns", "columns past the last");
        Refused(book.UndoStructure(s), "left to take back", "nothing to take back");
        Refused(book.RedoStructure(s), "left to make again", "nothing to make again");

        // Whole arrays may go, and move.
        Done(book.DeleteRows(s, 0, 4), "all of an array's rows taken out");
        Done(book.InsertRows(s, 1, 2), "rows before another array");
        Done(book.DeleteColumns(s, 2, 3), "all of an array's columns taken out");
        book.Recalculate();
        T.Same(Picture(book).Count, 0, "cells left");
        Done(book.UndoStructure(s), "back"); Done(book.UndoStructure(s), "back"); Done(book.UndoStructure(s), "back");
        book.Recalculate();
        Same(Picture(book), before, "all three taken back");

        // No room: something stands in the last rows or columns.
        var full = new Workbook();
        var f = full.AddSheet("Sheet1");
        f.SetNumber(Sheet.MaxRows - 2, 0, 1);
        f.SetText(3, Sheet.MaxColumns - 1, "end");
        full.Recalculate();
        T.True(full.InsertRows(f, 0, 2) is { } rows && rows.Contains("last row"), "two rows where the last but one is in use");
        Done(full.InsertRows(f, 0, 1), "one row where the last is free");
        T.Same(f.GetNumber(Sheet.MaxRows - 1, 0), 1.0, "the number now in the last row");
        T.True(full.InsertRows(f, 5, 1) is { } more && more.Contains("last row"), "one more row");
        T.True(full.InsertColumns(f, 0, 1) is { } cols && cols.Contains("last column"), "a column where the last is in use");
        f.Clear(4, Sheet.MaxColumns - 1);
        Done(full.InsertColumns(f, 0, 1), "a column once the last is empty again");
        Done(full.UndoStructure(f), "back");
        Done(full.UndoStructure(f), "back");
        T.Same(f.GetNumber(Sheet.MaxRows - 2, 0), 1.0, "the number where it was");
        Check(full, "after rows at the very end");
    }

    // ---- values from a file ----

    static void SavedValues()
    {
        foreach (bool readers in new[] { true, false })
        {
            var book = new Workbook { StructureMarksReaders = readers };
            var s = book.AddSheet("Sheet1");
            book.BeginLoad();
            for (int r = 0; r < 8; r++) s.SetNumber(r, 0, r + 1);
            s.LoadFormula(4, 1, "A5*2", Value.Num(11), hasSaved: true, held: true);     // on hold, with a value that is not this engine's
            s.LoadFormula(5, 1, "A6*2", Value.Num(12), hasSaved: true);
            s.LoadFormula(6, 1, "SUM(A1:A8)", Value.Num(36), hasSaved: true);
            book.EndLoad();
            book.Recalculate();
            T.True(s.GetState(4, 1).Held && s.GetNumber(4, 1) == 11, "on hold as loaded");
            T.True(s.GetState(5, 1).FromFile, "from the file as loaded");

            Done(book.InsertRows(s, 1, 2), "two rows before row 2");
            book.Recalculate();
            T.True(s.GetState(6, 1).Held && s.GetNumber(6, 1) == 11, "the value on hold moved with its cell, and is still on hold");
            T.True(!s.GetState(4, 1).Held && s.GetFormula(4, 1) == null, "nothing is on hold where it stood");
            T.Same(s.GetFormula(6, 1), "A7*2", "its formula");
            T.Same(s.GetNumber(7, 1), 12.0, "the saved value below it");
            T.Same(s.GetNumber(8, 1), 36.0, "the sum, whose range was stretched");
            T.True(!s.GetState(8, 1).FromFile, "a formula whose range was stretched is worked out here");
            T.Same(string.Join(" ", book.Holds().Select(h => A1(h.Row, h.Col))), "B7", "the cells on hold");
            Check(book, "values from a file, rows put in");

            Done(book.DeleteRows(s, 6, 1), "the row of the value on hold taken out");
            Check(book, "values from a file, a row taken out, before anything is calculated");
            book.Recalculate();
            Check(book, "values from a file, a row taken out");
            T.Same(book.Holds().Count(), 0, "cells on hold once the row is out");
            T.Same(s.GetNumber(6, 1), 12.0, "the value that moved up");
            Done(book.UndoStructure(s), "the row back");
            book.Recalculate();
            T.True(s.GetState(6, 1).Held && s.GetNumber(6, 1) == 11, "back, on hold, with the file's value");
            T.Same(string.Join(" ", book.Holds().Select(h => A1(h.Row, h.Col))), "B7", "the cells on hold");

            Done(book.DeleteColumns(s, 1, 1), "the column of formulas taken out");
            book.Recalculate();
            T.Same(book.Holds().Count(), 0, "cells on hold once the column is out");
            T.Same(book.FormulaCellCount, 0L, "formulas left");
            Check(book, "values from a file, the column taken out");
            Done(book.UndoStructure(s), "the column back");
            Check(book, "values from a file, the column back, before anything is calculated");
            Done(book.UndoStructure(s), "the two rows taken back");
            book.Recalculate();
            T.True(s.GetState(4, 1).Held && s.GetNumber(4, 1) == 11, "where it began, on hold, with the file's value");
            T.Same(s.GetFormula(4, 1), "A5*2", "its formula");
            T.Same(s.GetNumber(5, 1), 12.0, "the value below it");
            T.Same(s.GetNumber(6, 1), 36.0, "the sum");
            Check(book, "values from a file");
        }
    }

    // ---- rows and columns through a dynamic array ----

    static void ThroughArrays()
    {
        var book = new Workbook();
        var s = book.AddSheet("Sheet1");
        var other = book.AddSheet("Data");
        for (int r = 0; r < 6; r++) { s.SetNumber(r, 0, r + 1); s.SetNumber(r, 1, 10 * (r + 1)); }
        s.SetFormula(0, 3, "=A1:A6+B1:B6");         // D1:D6: 11, 22, ... 66
        s.SetFormula(0, 5, "=SUM(D1:D6)");
        s.SetFormula(1, 5, "=D2");
        s.SetFormula(2, 5, "=SUM(D1#)");
        s.SetFormula(3, 5, "=D6*2");
        other.SetFormula(0, 0, "=SUM(Sheet1!D2:D5)");
        other.SetFormula(1, 0, "=COUNT(Sheet1!D:D)");
        s.SetFormula(8, 3, "=SEQUENCE(2,3)");       // D9:F10
        book.Recalculate();
        Is(s, "F1", "SUM(D1:D6)", 231); Is(s, "F3", "SUM(D1#)", 231); Is(other, "A1", "SUM(Sheet1!D2:D5)", 154);
        var before = Picture(book);

        // An empty row in the middle: the array reads a row more, and fills a row more.
        Done(book.InsertRows(s, 3, 1), "a row through the array");
        book.Recalculate();
        T.Same(Size(s, 0, 3), "7 by 1", "the array with a row more");
        Is(s, "D1", "A1:A7+B1:B7", 11);
        T.Same(s.GetNumber(3, 3), 0.0, "what the array gives for the empty row");
        T.Same(s.GetNumber(6, 3), 66.0, "its last value, a row further down");
        Is(s, "F1", "SUM(D1:D7)", 231); Is(s, "F2", "D2", 22); Is(s, "F3", "SUM(D1#)", 231); Is(s, "F5", "D7*2", 132);
        Is(other, "A1", "SUM(Sheet1!D2:D6)", 154); Is(other, "A2", "COUNT(Sheet1!D:D)", 9);
        s.SetNumber(3, 0, 100);
        book.Recalculate();
        Is(s, "F1", "SUM(D1:D7)", 331); Is(other, "A1", "SUM(Sheet1!D2:D6)", 254);
        Check(book, "a row through an array");
        s.Clear(3, 0);
        Done(book.UndoStructure(s), "that row taken back");
        book.Recalculate();
        Same(Picture(book), before, "a row through the array, taken back");

        // Rows of the middle, then of the foot, taken out.
        Done(book.DeleteRows(s, 1, 2), "two rows of the array");
        book.Recalculate();
        T.Same(Size(s, 0, 3), "4 by 1", "the array with two rows less");
        Is(s, "F1", "SUM(D1:D4)", 176); Is(other, "A1", "SUM(Sheet1!D2:D3)", 99);
        Done(book.DeleteRows(s, 3, 2), "its last row, and one below it");
        book.Recalculate();
        T.Same(Size(s, 0, 3), "3 by 1", "the array with its last row out");
        Is(s, "F1", "SUM(D1:D3)", 110);
        Check(book, "rows of an array taken out");
        Done(book.UndoStructure(s), "the last row back"); Done(book.UndoStructure(s), "the middle back");
        book.Recalculate();
        Same(Picture(book), before, "rows of the array taken out and back");

        // The row of the formula goes, and the array with it; both come back.
        Done(book.DeleteRows(s, 0, 3), "the formula's row and two more");
        book.Recalculate();
        T.Same(Size(s, 0, 3), "none", "an array without its formula");
        T.True(s.GetValue(0, 3).IsEmpty && s.GetValue(2, 3).IsEmpty && !s.GetState(2, 3).Spilled, "the rest of its cells are empty");
        Is(other, "A2", "COUNT(Sheet1!D:D)", 2);
        Check(book, "the formula of an array taken out with some of its rows");
        Done(book.UndoStructure(s), "the formula's row back");
        book.Recalculate();
        Same(Picture(book), before, "the formula's row taken out and back");
        Done(book.RedoStructure(s), "taken out again"); Done(book.UndoStructure(s), "and back again");
        book.Recalculate();
        Same(Picture(book), before, "twice");

        // Columns: one put in, one taken out, and the formula's own.
        Done(book.InsertColumns(s, 4, 1), "a column through the second array");
        book.Recalculate();
        T.Same(Size(s, 8, 3), "2 by 3", "the array fills its columns anew");
        T.Same(s.GetNumber(9, 5), 6.0, "its last value");
        T.True(s.GetValue(9, 6).IsEmpty, "the cell its last column moved to is empty");
        Check(book, "a column through an array");
        Done(book.UndoStructure(s), "the column taken back");
        Done(book.DeleteColumns(s, 4, 1), "a column of the second array");
        book.Recalculate();
        T.Same(Size(s, 8, 3), "2 by 3", "the array with its column out");
        Done(book.UndoStructure(s), "that column back");
        Done(book.DeleteColumns(s, 3, 2), "the column of both formulas");
        book.Recalculate();
        T.Same(Size(s, 8, 3), "none", "an array where the columns were");
        T.True(s.GetValue(9, 3).IsEmpty, "what was its last column is empty");
        Check(book, "the columns of two arrays taken out");
        Done(book.UndoStructure(s), "both columns back");
        book.Recalculate();
        Same(Picture(book), before, "columns through the array, and all taken back");
    }

    // ---- arrays without room ----

    static void WithoutRoom()
    {
        static (Workbook Book, Sheet Sheet) Start(int formulaRow, string formula = "=SEQUENCE(3)")
        {
            var book = new Workbook();
            var s = book.AddSheet("Sheet1");
            if (formula.Contains(",3")) s.SetNumber(0, 2, 99); else s.SetNumber(2, 0, 99);
            s.SetFormula(formulaRow, 0, formula);
            book.Recalculate();
            NoRoom(s, formulaRow, 0, "at the start");
            return (book, s);
        }
        static void NoRoom(Sheet sheet, int row, int col, string when) =>
            T.Same(Book.Show(sheet.GetValue(row, col)), Book.Show(Value.Err(ErrorCode.Spill)), $"{when}: the value of {A1(row, col)}");

        // It moves with its rows, and so does the room it wants: clearing what is in its way there gives it room.
        var (book, s) = Start(0);
        Done(book.InsertRows(s, 0, 2), "two rows above");
        book.Recalculate();
        NoRoom(s, 2, 0, "two rows down");
        T.Same(s.GetNumber(4, 0), 99.0, "what is in its way, two rows down");
        s.Clear(4, 0);
        book.Recalculate();
        T.Same(Size(s, 2, 0), "3 by 1", "the array once its way is clear, two rows down");
        T.Same(s.GetNumber(4, 0), 3.0, "its last value");
        Check(book, "an array without room moved down");

        // A row put in between the formula and what is in its way makes room.
        (book, s) = Start(0);
        Done(book.InsertRows(s, 1, 1), "a row below the formula");
        book.Recalculate();
        T.Same(Size(s, 0, 0), "3 by 1", "the array with a row more of room");
        T.Same(s.GetNumber(3, 0), 99.0, "what was in its way, a row further down");
        Done(book.UndoStructure(s), "that row taken back, through the array");
        book.Recalculate();
        NoRoom(s, 0, 0, "the row taken back");
        T.Same(s.GetNumber(2, 0), 99.0, "what is in its way, back where it was");
        Check(book, "an array given room by a row put in, and without it again");

        // The row of what is in its way taken out makes room too; put back, it is in the way again.
        (book, s) = Start(0);
        Done(book.DeleteRows(s, 2, 1), "the row of what is in its way taken out");
        book.Recalculate();
        T.Same(Size(s, 0, 0), "3 by 1", "the array once that row is out");
        Done(book.UndoStructure(s), "that row put back, through the array");
        book.Recalculate();
        NoRoom(s, 0, 0, "that row put back");
        T.Same(s.GetNumber(2, 0), 99.0, "what is in its way, back in its row");

        // Its own row taken out and put back: it is without room as before, and still wakes when its way is cleared.
        (book, s) = Start(1);
        Done(book.DeleteRows(s, 1, 1), "the formula's row taken out");
        book.Recalculate();
        T.Same(s.GetNumber(1, 0), 99.0, "what was in its way, a row up");
        T.Same(book.FormulaCellCount, 0L, "formulas left");
        Done(book.UndoStructure(s), "the formula's row back");
        book.Recalculate();
        NoRoom(s, 1, 0, "back in its row");
        s.Clear(2, 0);
        book.Recalculate();
        T.Same(Size(s, 1, 0), "3 by 1", "the array once its way is clear");
        Check(book, "an array without room taken out and put back");

        // Columns likewise.
        (book, s) = Start(0, "=SEQUENCE(1,3)");
        Done(book.InsertColumns(s, 0, 1), "a column before");
        book.Recalculate();
        NoRoom(s, 0, 1, "a column to the right");
        s.Clear(0, 3);
        book.Recalculate();
        T.Same(Size(s, 0, 1), "1 by 3", "the array once its way is clear, a column to the right");
        (book, s) = Start(0, "=SEQUENCE(1,3)");
        Done(book.DeleteColumns(s, 1, 1), "a column between the formula and what is in its way taken out");
        book.Recalculate();
        NoRoom(s, 0, 0, "with what is in its way a column nearer");
        Done(book.DeleteColumns(s, 1, 1), "the column of what is in its way taken out");
        book.Recalculate();
        T.Same(Size(s, 0, 0), "1 by 3", "the array once that column is out");
        Check(book, "an array without room and columns");
    }

    // ---- one worksheet and another ----

    static void InAnyOrder()
    {
        var book = new Workbook();
        var s = book.AddSheet("Sheet1");
        var data = book.AddSheet("Data");
        for (int r = 0; r < 3; r++) data.SetNumber(r, 0, r + 1);
        s.SetFormula(0, 3, "=Data!A1:A3");
        book.Recalculate();
        T.Same(Size(s, 0, 3), "3 by 1", "the array at the start");

        Done(book.InsertRows(s, 3, 1), "a row put in below the array");
        Done(book.InsertRows(data, 1, 2), "two rows put in inside what the array reads");
        book.Recalculate();
        T.Same(s.GetFormula(0, 3), "Data!A1:A5", "the array's formula");
        T.Same(Size(s, 0, 3), "5 by 1", "the array, which has grown over the row put in below it");
        var grown = Picture(book);

        // The row on Sheet1 now lies inside the array. Taken back, it goes from under the array, which fills five cells as before.
        Done(book.UndoStructure(s), "the row on Sheet1 taken back while the array lies over it");
        book.Recalculate();
        Same(Picture(book), grown, "the array fills its cells anew");
        Check(book, "a row taken back from under an array");
        Done(book.UndoStructure(data), "and then the rows on Data");
        book.Recalculate();
        T.Same(s.GetFormula(0, 3), "Data!A1:A3", "the array's formula with both taken back");
        T.Same(Size(s, 0, 3), "3 by 1", "the array with both taken back");
        T.Same(s.GetNumber(2, 3), 3.0, "its last value");
        Check(book, "both changes taken back");
    }

    // ---- the last rows and columns ----

    static void LastLines()
    {
        var book = new Workbook();
        var s = book.AddSheet("Sheet1");
        var data = book.AddSheet("Data");
        // Numbers only in the last rows and columns that hold anything: no formula there says how far the worksheet goes.
        for (int r = 0; r < 10; r++) s.SetNumber(r, 0, r + 1);
        s.SetFormula(0, 2, "=SUM(A:A)");
        s.SetFormula(1, 2, "=COUNT(A1:A20)");
        for (int c = 0; c < 6; c++) data.SetNumber(0, c, c + 1);
        data.SetFormula(2, 0, "=SUM(1:1)");
        data.SetFormula(3, 0, "=COUNT(A1:Z1)");
        book.Recalculate();
        Is(s, "C1", "SUM(A:A)", 55); Is(s, "C2", "COUNT(A1:A20)", 10); Is(data, "A3", "SUM(1:1)", 21); Is(data, "A4", "COUNT(A1:Z1)", 6);

        Done(book.DeleteRows(s, 7, 3), "the last three rows that hold anything taken out");
        book.Recalculate();
        Is(s, "C1", "SUM(A:A)", 28); Is(s, "C2", "COUNT(A1:A17)", 7);
        Done(book.UndoStructure(s), "the last three rows back");
        Check(book, "the last rows back, before anything is calculated");
        book.Recalculate();
        Is(s, "C1", "SUM(A:A)", 55); Is(s, "C2", "COUNT(A1:A20)", 10);
        T.Same(s.GetNumber(9, 0), 10.0, "the number in the last row");

        Done(book.DeleteColumns(data, 4, 2), "the last two columns that hold anything taken out");
        book.Recalculate();
        Is(data, "A3", "SUM(1:1)", 10); Is(data, "A4", "COUNT(A1:X1)", 4);
        Done(book.UndoStructure(data), "the last two columns back");
        Check(book, "the last columns back, before anything is calculated");
        book.Recalculate();
        Is(data, "A3", "SUM(1:1)", 21); Is(data, "A4", "COUNT(A1:Z1)", 6);
        T.Same(data.GetNumber(0, 5), 6.0, "the number in the last column");
        Check(book, "the last rows and columns back");
    }

    // ---- every column ----

    static void EveryColumn()
    {
        var book = new Workbook();
        var s = book.AddSheet("Sheet1");
        var data = book.AddSheet("Data");
        for (int r = 0; r < 6; r++) { data.SetNumber(r, 0, r + 1); data.SetNumber(r, 2, 10); }
        // One formula filled down five rows; each reads its own row of Data, from column A to the last column but one.
        for (int r = 1; r < 6; r++) s.SetFormula(r, 0, $"=SUM(Data!A{r + 1}:XFC{r + 1})");
        book.Recalculate();
        T.Same(book.FormulaDefinitionCount, 1, "formulas held for the five rows");
        for (int r = 1; r < 6; r++) Is(s, A1(r, 0), $"SUM(Data!A{r + 1}:XFC{r + 1})", r + 11);

        // A column put in inside the range: it now holds every column, and Excel writes such a range as whole rows.
        // Whole rows do not move with the formula that names them, so the five rows are five formulas.
        Done(book.InsertColumns(data, 1, 1), "a column put in on Data");
        book.Recalculate();
        for (int r = 1; r < 6; r++) Is(s, A1(r, 0), $"SUM(Data!{r + 1}:{r + 1})", r + 11);
        T.Same(book.FormulaDefinitionCount, 5, "formulas held once each row reads whole rows");
        data.SetNumber(3, 7, 100);
        book.Recalculate();
        Is(s, "A4", "SUM(Data!4:4)", 114); Is(s, "A5", "SUM(Data!5:5)", 15);
        Check(book, "a range that came to hold every column");

        // Taken back: the range reads as it was written, to the letter, and is one formula again.
        Done(book.UndoStructure(data), "the column taken back");
        book.Recalculate();
        for (int r = 1; r < 6; r++) Is(s, A1(r, 0), $"SUM(Data!A{r + 1}:XFC{r + 1})", r == 3 ? 114 : r + 11);
        T.Same(book.FormulaDefinitionCount, 1, "formulas held for the five rows after the column was taken back");
        Check(book, "a range that held every column, taken back");
    }

    // ---- kept answers ----

    static void KeptAnswers()
    {
        // A formula whose text no change to the rows alters keeps what it has read: the formula itself is taken over
        // as it was (Formulas.Intern), with the answers it kept for its ranges. The cells of the range are others now.
        foreach (bool adopts in new[] { true, false })
        {
            var book = new Workbook { StructureAdopts = adopts };
            var s = book.AddSheet("Sheet1");
            var data = book.AddSheet("Data");
            for (int r = 0; r < 2000; r++) { s.SetNumber(r, 0, 1); s.SetNumber(r, 1, r % 7); }
            data.SetFormula(0, 0, "=SUM(Sheet1!A:A)");
            data.SetFormula(1, 0, "=AVERAGE(Sheet1!A:A)+COUNT(Sheet1!A:A)");
            data.SetFormula(2, 0, "=SUMIF(Sheet1!B:B,3,Sheet1!A:A)");
            data.SetFormula(3, 0, "=MAX(Sheet1!B:B)+MIN(Sheet1!A:A)");
            data.SetFormula(4, 0, "=MATCH(6,Sheet1!B:B,0)");
            book.Recalculate();
            string way = adopts ? "formulas taken over" : "formulas read anew";
            T.Same(data.GetNumber(0, 0), 2000.0, $"{way}: the sum"); T.Same(data.GetNumber(1, 0), 2001.0, $"{way}: mean and count");
            T.Same(data.GetNumber(2, 0), 286.0, $"{way}: the sum of the rows with a 3"); T.Same(data.GetNumber(4, 0), 7.0, $"{way}: where the first 6 is");

            Done(book.DeleteRows(s, 0, 500), "500 rows taken out");
            book.Recalculate();
            T.Same(data.GetNumber(0, 0), 1500.0, $"{way}: the sum without 500 rows"); T.Same(data.GetNumber(1, 0), 1501.0, $"{way}: mean and count without 500 rows");
            // Rows 501 to 2000 are left. Of the 286 rows with a 3, 71 stood in the first 500 (rows 4, 11, ... 494).
            T.Same(data.GetNumber(2, 0), 215.0, $"{way}: the sum of the rows with a 3, without 500 rows");
            // Row 501 holds 500 % 7 = 3 and is now the first; the first 6 stands three rows further down.
            T.Same(data.GetNumber(4, 0), 4.0, $"{way}: where the first 6 is, without 500 rows");
            Done(book.InsertRows(s, 10, 5), "five rows put in");
            s.SetNumber(12, 0, 1000);
            book.Recalculate();
            T.Same(data.GetNumber(0, 0), 2500.0, $"{way}: the sum with a number in a row put in");
            Done(book.UndoStructure(s), "the five rows taken back");
            Done(book.UndoStructure(s), "the 500 rows back");
            book.Recalculate();
            T.Same(data.GetNumber(0, 0), 2000.0, $"{way}: the sum with all taken back"); T.Same(data.GetNumber(1, 0), 2001.0, $"{way}: mean and count with all taken back");
            T.Same(data.GetNumber(2, 0), 286.0, $"{way}: the sum of the rows with a 3, with all taken back"); T.Same(data.GetNumber(4, 0), 7.0, $"{way}: where the first 6 is, with all taken back");
            Check(book, way + ": kept answers");

            // One formula in two rows, each adding the hundred cells that end in its own row. A formula keeps the
            // last answer it worked out for a range (FuncNode.LastStats): here that of the lower row, rows 60 to 159.
            // Ten rows put in above move the upper formula to where the lower one stood. It now reads rows 60 to 159
            // itself, which hold other numbers than they did; the kept answer names the same range and is not true.
            var w = book.AddSheet("Windows");
            for (int r = 0; r < 400; r++) w.SetNumber(r, 0, r + 1);
            w.SetFormula(149, 1, "=SUM(A50:A149)");
            w.SetFormula(159, 1, "=SUM(A60:A159)");
            book.Recalculate();
            T.Same(book.FormulaDefinitionCount, 6, $"{way}: formulas held (the two rows share one)");
            T.Same(w.GetNumber(149, 1), 9950.0, $"{way}: the hundred cells to row 150"); T.Same(w.GetNumber(159, 1), 10950.0, $"{way}: the hundred cells to row 160");
            Done(book.InsertRows(w, 5, 10), "ten rows put in above the two formulas");
            book.Recalculate();
            Is(w, "B160", "SUM(A60:A159)", 9950); Is(w, "B170", "SUM(A70:A169)", 10950);
            Done(book.DeleteRows(w, 0, 10), "ten rows taken out above the two formulas");
            book.Recalculate();
            // Rows 1 to 5 went, and with them the numbers 1 to 5; the five empty rows left of those put in went too.
            Is(w, "B150", "SUM(A50:A149)", 9950); Is(w, "B160", "SUM(A60:A159)", 10950);
            Done(book.UndoStructure(w), "the ten rows back");
            Done(book.UndoStructure(w), "the ten rows put in taken back");
            book.Recalculate();
            Is(w, "B150", "SUM(A50:A149)", 9950); Is(w, "B160", "SUM(A60:A159)", 10950);
            Check(book, way + ": a kept answer for a range that other cells moved into");
        }
    }

    // ---- counts ----

    static void Counts()
    {
        var book = new Workbook();
        var s = book.AddSheet("Sheet1");
        s.SetFormula(5, 0, "=B6+1");
        s.SetFormula(5, 1, "=A6+1");            // a circle
        s.SetFormula(7, 0, "=NOSUCHFUNCTION(1)");
        s.SetFormula(8, 0, "=A8+1");            // reads what was not calculated, so is not calculated either
        s.SetNumber(300, 0, 5);
        s.SetFormula(300, 1, "=A301*2");
        book.Recalculate();
        int circular = book.CircularCells;
        T.True(circular >= 2, $"cells of the circle counted as circular: {circular}");
        var before = Picture(book);
        Check(book, "circular and uncalculated cells");

        // Far enough for every cell to land in another block of rows, where the counts are kept block by block.
        Done(book.InsertRows(s, 2, 300), "300 rows before row 3");
        Check(book, "300 rows put in, before anything is calculated");
        book.Recalculate();
        Check(book, "300 rows put in");
        T.Same(book.CircularCells, circular, "circular cells after the rows were put in");
        T.Same(s.GetFormula(305, 0), "B306+1", "the circle where it now stands");
        T.Same(s.GetNumber(600, 1), 10.0, "the formula in the last row");

        Done(book.DeleteRows(s, 300, 10), "the rows of the circle taken out");
        Check(book, "the circle's rows taken out, before anything is calculated");
        book.Recalculate();
        T.Same(book.CircularCells, 0, "circular cells once the circle is out");
        Check(book, "the circle's rows taken out");
        Done(book.UndoStructure(s), "the circle's rows back");
        Check(book, "the circle's rows back, before anything is calculated");
        book.Recalculate();
        T.Same(book.CircularCells, circular, "circular cells with the circle back");
        Done(book.DeleteColumns(s, 0, 1), "the first column taken out");
        Check(book, "the first column taken out, before anything is calculated");
        book.Recalculate();
        Check(book, "the first column taken out");
        Done(book.UndoStructure(s), "the first column back");
        Check(book, "the first column back, before anything is calculated");
        Done(book.UndoStructure(s), "the 300 rows taken back");
        book.Recalculate();
        Check(book, "all taken back");
        Same(Picture(book), before, "circular and uncalculated cells, all changes taken back");
    }

    // ---- sets of rows ----

    static void RunsOfRows()
    {
        var random = new Random(11);
        int compared = 0;
        for (int round = 0; round < 400; round++)
        {
            var byRun = new IntervalSet();
            var byRow = new IntervalSet();
            int steps = random.Next(1, 14);
            for (int i = 0; i < steps; i++)
            {
                int start = random.Next(0, 60), end = start + random.Next(0, random.Next(1, 12));
                byRun.AddRun(start, end);
                for (int r = start; r <= end; r++) byRow.Add(r);
                if (random.Next(5) == 0) { int gone = random.Next(0, 70); byRun.Remove(gone); byRow.Remove(gone); }
                T.Same(Runs(byRun), Runs(byRow), $"round {round}, after adding rows {start} to {end}");
                compared++;
            }
        }
        T.True(compared > 2000, "too few sets compared");

        static string Runs(IntervalSet set)
        {
            var parts = new List<string>();
            for (int i = 0; i < set.Count; i++) parts.Add(set.Start(i) + "-" + set.End(i));
            return string.Join(" ", parts) + " (" + set.TotalRows + ")";
        }
    }

    // ---- a model of the workbook ----

    sealed class Cell
    {
        public Value Value;
        /// <summary>The formula as it is kept, without the equals sign; null for a value.</summary>
        public string? Formula;
        public FormulaKind Kind;
        public int Rows = 1, Cols = 1;
    }

    sealed class Rec
    {
        public bool Rows, Insert;
        public int At, Count, LastId;
        public Dictionary<(int Row, int Col), Cell>? Attic;
    }

    sealed class Model(string[] sheetNames)
    {
        // By worksheet, numbered as the worksheets came: a worksheet keeps its number whatever its name and its place.
        public readonly List<string> SheetNames = [.. sheetNames];
        public readonly List<Dictionary<(int Row, int Col), Cell>> Cells = [.. sheetNames.Select(_ => new Dictionary<(int Row, int Col), Cell>())];
        public readonly Dictionary<string, string> Names = [];
        public readonly List<List<Rec>> Done = [.. sheetNames.Select(_ => new List<Rec>())], Undone = [.. sheetNames.Select(_ => new List<Rec>())];
        /// <summary>The worksheets in the workbook, in their order; and those taken out that may be put back.</summary>
        public readonly List<int> Order = [.. Enumerable.Range(0, sheetNames.Length)], Out = [];
        int id;

        public bool Has(string name, int except = -1) => Order.Any(s => s != except && string.Equals(SheetNames[s], name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Every formula there is: in the cells of the worksheets in the workbook and of those taken out, and in what their changes keep.</summary>
        void EveryFormula(Func<string, string> now)
        {
            foreach (string name in Names.Keys.ToArray()) Names[name] = now(Names[name]);
            for (int s = 0; s < Cells.Count; s++)
            {
                foreach (var cell in Cells[s].Values)
                    if (cell.Formula != null) cell.Formula = now(cell.Formula);
                foreach (var rec in Done[s])
                    if (rec.Attic != null)
                        foreach (var cell in rec.Attic.Values)
                            if (cell.Formula != null) cell.Formula = now(cell.Formula);
            }
        }

        public void Rename(int sheet, string name)
        {
            string was = SheetNames[sheet];
            EveryFormula(text => StructureText.Renamed(text, was, name) ?? text);
            SheetNames[sheet] = name;
        }

        public int Insert(int index, string name)
        {
            SheetNames.Add(name);
            Cells.Add([]);
            Done.Add([]);
            Undone.Add([]);
            Order.Insert(index, SheetNames.Count - 1);
            return SheetNames.Count - 1;
        }

        public void TakeOut(int sheet) { Order.Remove(sheet); Out.Add(sheet); }

        public void PutBack(int sheet, int index) { Out.Remove(sheet); Order.Insert(index, sheet); }

        /// <summary>For good: with it go the worksheets that were out, and everything that could be taken back.</summary>
        public void Delete(int sheet)
        {
            string name = SheetNames[sheet];
            Order.Remove(sheet);
            foreach (int gone in Out.Append(sheet)) Cells[gone].Clear();
            Out.Clear();
            for (int s = 0; s < Cells.Count; s++) { Done[s].Clear(); Undone[s].Clear(); }
            EveryFormula(text =>
            {
                string shown = StructureText.Shown(text);
                return StructureText.WithoutSheet(shown, name) ?? shown;
            });
        }

        static string Kept(string text, bool home, in LineChange step, bool ofName = false)
        {
            bool moved = false;
            return StructureText.Rewrite(text, home, step, ofName, ref moved) ?? text;
        }

        public void New(int sheet, bool rows, bool insert, int at, int count)
        {
            var rec = new Rec { Rows = rows, Insert = insert, At = at, Count = count };
            Change(sheet, rec, insert, 0);
            Done[sheet].Add(rec);
            Undone[sheet].Clear();
        }

        public void Undo(int sheet)
        {
            var rec = Done[sheet][^1];
            Change(sheet, rec, !rec.Insert, rec.LastId);
            Done[sheet].RemoveAt(Done[sheet].Count - 1);
            Undone[sheet].Add(rec);
        }

        public void Redo(int sheet)
        {
            var rec = Undone[sheet][^1];
            Change(sheet, rec, rec.Insert, rec.LastId);
            Undone[sheet].RemoveAt(Undone[sheet].Count - 1);
            Done[sheet].Add(rec);
        }

        void Change(int sheet, Rec rec, bool insert, int restore)
        {
            var step = new LineChange(SheetNames[sheet], rec.Rows, insert, rec.At, rec.Count, ++id, restore);
            foreach (string name in Names.Keys.ToArray()) Names[name] = Kept(Names[name], false, step, ofName: true);
            for (int s = 0; s < Cells.Count; s++)
            {
                if (s == sheet) continue;
                foreach (var cell in Cells[s].Values)
                    if (cell.Formula != null) cell.Formula = Kept(cell.Formula, false, step);
                foreach (var other in Done[s])
                    if (other.Attic != null)
                        foreach (var cell in other.Attic.Values)
                            if (cell.Formula != null) cell.Formula = Kept(cell.Formula, false, step);
            }
            var after = new Dictionary<(int Row, int Col), Cell>();
            var attic = new Dictionary<(int Row, int Col), Cell>();
            foreach (var (at, cell) in Cells[sheet])
            {
                int line = rec.Rows ? at.Row : at.Col;
                if (!insert && line >= step.At && line < step.End) { attic[at] = cell; continue; }
                if (cell.Formula != null) cell.Formula = Kept(cell.Formula, true, step);
                int now = step.Moved(line);
                after[rec.Rows ? (now, at.Col) : (at.Row, now)] = cell;
            }
            Cells[sheet] = after;
            if (insert && rec.Attic != null)
            {
                foreach (var (at, cell) in rec.Attic) after[at] = cell;
                rec.Attic = null;
            }
            else if (!insert && !rec.Insert) rec.Attic = attic;
            rec.LastId = step.Id;
        }

        /// <summary>A new workbook that holds what the model says, calculated.</summary>
        public Workbook Fresh()
        {
            var book = new Workbook();
            var sheets = Order.ToDictionary(s => s, s => book.AddSheet(SheetNames[s]));
            foreach (var (name, text) in Names) book.DefineName(name, StructureText.Shown(text));
            foreach (int s in Order)
                foreach (var (at, cell) in Cells[s])
                    if (cell.Formula == null) sheets[s].SetValue(at.Row, at.Col, cell.Value);
            foreach (int s in Order)
                foreach (var (at, cell) in Cells[s].OrderBy(e => e.Key))
                    if (cell.Formula != null) sheets[s].SetFormula(at.Row, at.Col, "=" + StructureText.Shown(cell.Formula), cell.Kind, cell.Rows, cell.Cols);
            book.Recalculate();
            return book;
        }
    }

    /// <summary>Every cell that holds anything, as text: one line a cell, in order.</summary>
    static List<string> Picture(Workbook book)
    {
        var lines = new List<string>();
        foreach (var sheet in book.Sheets)
            for (int r = 0; r < sheet.RowCount; r++)
                for (int c = 0; c < sheet.ColumnCount; c++)
                {
                    var value = sheet.GetValue(r, c);
                    string? formula = sheet.GetFormula(r, c);
                    var state = sheet.GetState(r, c);
                    if (value.IsEmpty && formula == null && state with { Usable = false } == default) continue;
                    var size = sheet.GetSpillSize(r, c);
                    lines.Add($"{sheet.Name}!{A1(r, c)}: {Book.Show(value)}"
                        + (formula == null ? "" : $", ={formula} ({sheet.GetFormulaKind(r, c)})")
                        + (size == null ? "" : $", fills {size.Value.Rows} by {size.Value.Cols}")
                        + (state.FromFile ? ", from the file" : "") + (state.Held ? ", on hold" : "") + (state.Preview ? ", for viewing only" : "") + (state.Spilled ? ", of an array" : ""));
                }
        return lines;
    }

    static void Same(List<string> actual, List<string> expected, string what)
    {
        if (actual.SequenceEqual(expected)) { T.True(true, what); return; }
        var extra = actual.Except(expected).Take(6).ToList();
        var missing = expected.Except(actual).Take(6).ToList();
        T.True(false, $"{what}: {actual.Count} cells where {expected.Count} were expected.\n        has: {string.Join("\n             ", extra)}\n        expected: {string.Join("\n             ", missing)}");
    }

    /// <summary>What the engine keeps beside the cells is true of the cells: its counts, who holds which formula, and the ranges of its arrays.</summary>
    static void Check(Workbook book, string when)
    {
        long cells = 0, circular = 0;
        foreach (var sheet in book.Sheets)
        {
            if (!ReferenceEquals(book.Sheets[sheet.Index], sheet) || !ReferenceEquals(book.FindSheet(sheet.Name), sheet))
                T.True(false, $"{when}: the worksheet {sheet.Name} is not at the place it says, or is not found by its name");
            for (int c = 0; c < sheet.Columns.Length; c++)
            {
                var column = sheet.Columns[c];
                if (column == null) continue;
                int formulas = 0, dirty = 0, taint = 0, circ = 0, notCalculated = 0, lastUsed = -1;
                for (int r = 0; r < column.Capacity; r++)
                {
                    bool has = column.Formulas != null && column.Formulas[r] != 0;
                    if (has)
                    {
                        formulas++;
                        var definition = book.Formulas.Definition(column.Formulas![r] - 1);
                        var placement = definition.FindPlacement(sheet, c);
                        if (placement == null || !placement.Rows.Contains(r)) T.True(false, $"{when}: the formula of {sheet.Name}!{A1(r, c)} does not know that it stands there");
                    }
                    byte f = column.Flags == null ? (byte)0 : column.Flags[r];
                    if ((f & (byte)CellFlags.Dirty) != 0) dirty++;
                    if ((f & Column.TaintMask) != 0) taint++;
                    if (column.IsCircular(r)) circ++;
                    if (column.IsNotCalculated(r)) notCalculated++;
                    if (has || column.Kinds[r] != 0 || (f & (byte)CellFlags.State) != 0) lastUsed = r;
                }
                string where = $"{when}: {sheet.Name}, column {Tokenizer.ColumnLetters(c)}";
                for (int b = 0; b < column.BlockStamps.Length; b++)
                {
                    int first = b << Column.BlockShift, last = Math.Min(column.Capacity - 1, first | Column.BlockMask), d = 0, ci = 0, nc = 0;
                    for (int r = first; r <= last; r++)
                    {
                        if (column.Flags != null && (column.Flags[r] & (byte)CellFlags.Dirty) != 0) d++;
                        if (column.IsCircular(r)) ci++;
                        if (column.IsNotCalculated(r)) nc++;
                    }
                    if ((column.DirtyInBlock?[b] ?? 0) != d || (column.CircularInBlock?[b] ?? 0) != ci || (column.NotCalculatedInBlock?[b] ?? 0) != nc)
                        T.True(false, $"{where}, rows {first + 1} to {last + 1}: counts kept {column.DirtyInBlock?[b] ?? 0}/{column.CircularInBlock?[b] ?? 0}/{column.NotCalculatedInBlock?[b] ?? 0}, counted {d}/{ci}/{nc} (marked, circular, not calculated)");
                }
                if (column.FormulaCount != formulas || column.DirtyCount != dirty || column.TaintCount != taint || column.CircularCount != circ || column.NotCalculatedCount != notCalculated)
                    T.True(false, $"{where}: counts kept {column.FormulaCount}/{column.DirtyCount}/{column.TaintCount}/{column.CircularCount}/{column.NotCalculatedCount}, counted {formulas}/{dirty}/{taint}/{circ}/{notCalculated} (formulas, marked, held or unchecked, circular, not calculated)");
                if (lastUsed >= sheet.RowCount || (lastUsed >= 0 && c >= sheet.ColumnCount))
                    T.True(false, $"{where}: in use to row {lastUsed + 1}, but the worksheet says {sheet.RowCount} rows and {sheet.ColumnCount} columns");
                cells += formulas;
                circular += circ;
            }
            foreach (var area in sheet.Spills)
            {
                if (!sheet.HasFormula(area.Row, area.Col)) T.True(false, $"{when}: an array's range at {sheet.Name}!{A1(area.Row, area.Col)} without its formula");
                for (int i = 0; i < area.Rows; i++)
                    for (int j = 0; j < area.Cols; j++)
                        if ((i > 0 || j > 0) && !sheet.GetState(area.Row + i, area.Col + j).Spilled)
                            T.True(false, $"{when}: {sheet.Name}!{A1(area.Row + i, area.Col + j)} lies in an array's range and is not marked as its own");
            }
        }
        // A worksheet that is out holds its values and no formula: its formulas wait as text, and are its own.
        foreach (var sheet in book.SheetsTakenOut)
        {
            if (sheet.Shelf == null || ReferenceEquals(book.FindSheet(sheet.Name), sheet) || book.Sheets.Contains(sheet))
                T.True(false, $"{when}: the worksheet {sheet.Name} is out, and is still among the worksheets or has no shelf");
            foreach (var column in sheet.Columns)
                if (column != null && (column.FormulaCount != 0 || (column.Formulas != null && column.Formulas.Any(id => id != 0))))
                    T.True(false, $"{when}: the worksheet {sheet.Name} is out, and a cell of it says that it holds a formula");
            foreach (var piece in sheet.Shelf ?? [])
                if (!ReferenceEquals(piece.Sheet, sheet)) T.True(false, $"{when}: a formula that waits with the worksheet {sheet.Name} belongs to another");
            if (sheet.DependentsOfManyColumns.Count != 0 || sheet.Dependents.Any(d => d != null))
                T.True(false, $"{when}: the worksheet {sheet.Name} is out, and formulas are still listed as reading it");
        }
        long placed = 0;
        foreach (var definition in book.Formulas.All)
            foreach (var placement in definition.Placements) placed += placement.Rows.TotalRows;
        T.Same(placed, cells, $"{when}: rows that formulas say they stand in, beside the cells that hold a formula");
        T.Same(book.FormulaCellCount, cells, $"{when}: the workbook's count of formulas");
        T.Same((long)book.CircularCells, circular, $"{when}: the workbook's count of circular cells");
    }

    // ---- a small workbook, and things to do to it ----

    static readonly string[] SheetNames = ["Sheet1", "Data", "Bob's"];
    const int Used = 16;

    /// <summary>Names for worksheets: plain ones, ones that need quotation marks, one that reads like a cell, and one that differs from another by its capitals only.</summary>
    static readonly string[] MoreNames = ["Sheet1", "Data", "Bob's", "New", "My Sheet", "Q1", "Plain_2", "Über", "data", "R1C1"];

    sealed class World
    {
        public readonly Workbook Book = new();
        /// <summary>By worksheet, numbered as the worksheets came (the model's numbers).</summary>
        public readonly List<Sheet> Sheets;
        public readonly Model Model = new(SheetNames);
        public readonly Random Random;
        public int Refused, Steps, Undone, Redone, Edits;
        /// <summary>Worksheets are renamed, added, deleted, taken out and put back among the other things that happen.</summary>
        public bool SheetEvents;
        public int Renamed, Added, TakenOut, PutBack, Deleted, SheetRefused;

        /// <summary>A worksheet's name before a reference, as a formula holds it.</summary>
        string Quoted(int sheet) => StructureText.BeforeMark(Model.SheetNames[sheet]) + "!";
        string Called(int sheet) => Model.SheetNames[sheet];

        public World(int seed, bool adopts, bool readers, bool arrays = true)
        {
            Random = new Random(seed);
            Book.StructureAdopts = adopts;
            Book.StructureMarksReaders = readers;
            Sheets = [.. SheetNames.Select(Book.AddSheet)];
            Name("total", "Data!$B$2:$B$9");
            Name("rate", "Sheet1!$B$1");
            Name("two", "2");
            for (int s = 0; s < 3; s++)
            {
                string other = Quoted((s + 1) % 3);
                for (int r = 0; r < Used; r++)
                {
                    int n = r + 1;
                    Number(s, r, 0, (r * 7 + s * 5) % 19 + 1);
                    Number(s, r, 1, n + s / 2.0);
                    if (r > 0) Formula(s, r, 2, $"A{n}+B{n}");
                    if (r > 0) Formula(s, r, 3, $"SUM(A{n - 1}:A{n})*2");
                    Formula(s, r, 4, (r % 3) switch { 0 => "SUM($A$2:$A$10)", 1 => "ROW()+COLUMN()", _ => $"ROWS($A$2:A{n})" });
                    Formula(s, r, 5, (r % 4) switch { 0 => "INDEX($B$1:$B$12,3)", 1 => "SUM(A:A)", 2 => "MATCH(5,$A$1:$A$16,0)", _ => $"ROW(B{n})" });
                    Formula(s, r, 6, r == Used - 1 ? $"SUM({other}$A$2:$A$9)" : r == Used - 2 ? $"SUM({other}B:B)" : $"{other}B{n}+1");
                    if (r is >= 2 and <= 7) Formula(s, r, 7, $"{other}$A$2:$A$12", FormulaKind.Ordinary);
                    // Running totals: a range from a fixed row to the formula's own. Rows taken out inside it leave
                    // several rows with the same range, which is no longer one formula filled down.
                    if (r > 0) Formula(s, r, 12, $"SUM($A$2:A{n})");
                    if (r > 0) Formula(s, r, 13, $"SUM({other}$A$2:A{n})");
                }
                Formula(s, 9, 7, $"@{other}$B$2:$B$12");
                Text(s, 0, 8, "alpha"); Text(s, 1, 8, "beta");
                Formula(s, 0, 11, "SUM(total)*rate");
                Formula(s, 1, 11, "two+1");
                // Without arrays every row and column can be put in and taken out; with them, many changes are refused.
                if (!arrays) continue;
                Formula(s, 1, 9, "SEQUENCE(3)");
                Formula(s, 6, 9, $"{other}$A$2:$A$4*2");
                Formula(s, 11, 9, "SEQUENCE(ROWS($A$2:$A$4))");
                Formula(s, 2, 11, "A2:A4*10", FormulaKind.Fixed, 3, 1);
            }
            Book.Recalculate();
        }

        void Name(string name, string text) { Book.DefineName(name, text); Model.Names[name] = text; }

        public void Number(int s, int r, int c, double number)
        {
            Sheets[s].SetNumber(r, c, number);
            Model.Cells[s][(r, c)] = new Cell { Value = Value.Num(number) };
        }

        public void Text(int s, int r, int c, string text)
        {
            Sheets[s].SetText(r, c, text);
            Model.Cells[s][(r, c)] = new Cell { Value = Value.Str(text) };
        }

        public void Formula(int s, int r, int c, string text, FormulaKind kind = FormulaKind.Dynamic, int rows = 1, int cols = 1)
        {
            Sheets[s].SetFormula(r, c, "=" + text, kind, rows, cols);
            Model.Cells[s][(r, c)] = new Cell { Formula = text, Kind = kind, Rows = rows, Cols = cols };
        }

        public void Clear(int s, int r, int c)
        {
            Sheets[s].Clear(r, c);
            Model.Cells[s].Remove((r, c));
        }

        /// <summary>The ranges that array formulas fill on a worksheet, as anyone may ask the engine for them.</summary>
        List<(int Row, int Col, int Rows, int Cols)> Arrays(int s)
        {
            var found = new List<(int, int, int, int)>();
            var sheet = Sheets[s];
            for (int r = 0; r < sheet.RowCount; r++)
                for (int c = 0; c < sheet.ColumnCount; c++)
                    if (sheet.GetSpillSize(r, c) is { } size && size.Rows * size.Cols > 1) found.Add((r, c, size.Rows, size.Cols));
            return found;
        }

        /// <summary>
        /// Whether the change would part the cells of some old array formula: some of them moved or taken out, and
        /// others not. A dynamic array fills its cells anew.
        /// </summary>
        bool Parts(int s, bool rows, bool insert, int at, int count)
        {
            foreach (var a in Arrays(s))
            {
                if (Sheets[s].GetFormulaKind(a.Row, a.Col) != FormulaKind.Fixed) continue;
                int first = rows ? a.Row : a.Col, size = rows ? a.Rows : a.Cols, last = first + size - 1;
                if (insert) { if (first < at && last >= at) return true; continue; }
                int taken = Math.Max(0, Math.Min(last, at + count - 1) - Math.Max(first, at) + 1);
                if (taken > 0 && taken < size) return true;
            }
            return false;
        }

        (int Sheet, int Row, int Col, Cell Cell) Pick(Func<Cell, bool> which, int? onSheet = null)
        {
            for (int tries = 0; tries < 50; tries++)
            {
                int s = onSheet ?? Model.Order[Random.Next(Model.Order.Count)];
                var cells = Model.Cells[s];
                if (cells.Count == 0) continue;
                var (at, cell) = cells.ElementAt(Random.Next(cells.Count));
                if (which(cell)) return (s, at.Row, at.Col, cell);
            }
            return (-1, 0, 0, new Cell());
        }

        string Ref(int row, int col, bool fixedRow, bool fixedCol) =>
            (fixedCol ? "$" : "") + Tokenizer.ColumnLetters(col) + (fixedRow ? "$" : "") + (row + 1).ToString(CultureInfo.InvariantCulture);

        /// <summary>A formula for a cell that reads only cells holding values, so that no circle can come of it.</summary>
        (string Text, FormulaKind Kind) RandomFormula(int s, int row, int col)
        {
            var a = Pick(c => c.Formula == null);
            if (a.Sheet < 0) return ("1+1", FormulaKind.Dynamic);
            string q = a.Sheet == s && Random.Next(4) != 0 ? "" : Quoted(a.Sheet);
            bool f1 = Random.Next(2) == 0, f2 = Random.Next(2) == 0, f3 = Random.Next(2) == 0;
            string cell = q + Ref(a.Row, a.Col, f1, f2);
            int to = Math.Max(0, a.Row + Random.Next(-6, 7));
            int lo = Math.Min(a.Row, to), hi = Math.Max(a.Row, to);
            string range = q + Ref(lo, a.Col, f1, f2) + ":" + Ref(hi, a.Col, f3, f2);
            string column = q + Tokenizer.ColumnLetters(a.Col) + ":" + Tokenizer.ColumnLetters(a.Col);
            bool ownColumn = a.Sheet == s && a.Col == col;
            // With worksheets coming and going: a worksheet that may not be there, or not yet. The cells are far from
            // anything, so that no circle can come of it: #REF! while there is no such worksheet, and 1 or 0 once there is.
            string maybe = SheetEvents ? StructureText.BeforeMark(MoreNames[Random.Next(MoreNames.Length)]) + "!" : "";
            switch (Random.Next(SheetEvents ? 17 : 14))
            {
                case 14: return (maybe + "$ZZ$1000+1", FormulaKind.Dynamic);
                case 15: return ($"SUM({maybe}$ZY$999:$ZZ$1000)", FormulaKind.Dynamic);
                case 16: return ($"COUNT({maybe}ZZ:ZZ)+{cell}", FormulaKind.Dynamic);
                case 0: return (cell + "*2", FormulaKind.Dynamic);
                case 1: return ($"SUM({range})", FormulaKind.Dynamic);
                case 2: return (ownColumn ? $"COUNT({range})" : $"SUM({column})", FormulaKind.Dynamic);
                case 3: return (ownColumn ? $"MAX({range})" : $"MAX({column})-COUNT({column})", FormulaKind.Dynamic);
                case 4: return ($"ROW({cell})+COLUMN({cell})", FormulaKind.Dynamic);
                case 5: return ("ROW()*100+COLUMN()", FormulaKind.Dynamic);
                case 6: return ($"ROWS({range})+COLUMNS({range})", FormulaKind.Dynamic);
                case 7: return ($"INDEX({range},{Random.Next(1, 4)})", FormulaKind.Dynamic);
                case 8: return ($"MATCH({Random.Next(1, 12)},{range},0)", FormulaKind.Dynamic);
                case 9: return ($"IF({cell}>5,\"big\",{cell}&\"x\")", FormulaKind.Dynamic);
                case 10: return ($"SUM(total)+rate*two+{cell}", FormulaKind.Dynamic);
                case 11: return (q + Ref(lo, a.Col, true, true) + ":" + Ref(hi, a.Col, true, true), FormulaKind.Ordinary);
                case 12: return ("@" + q + Ref(lo, a.Col, true, true) + ":" + Ref(hi, a.Col, true, true), FormulaKind.Dynamic);
                default: return (ownColumn ? cell + "+1" : $"INDEX({column},{Random.Next(1, 20)})", FormulaKind.Dynamic);
            }
        }

        /// <summary>One thing done to the engine's workbook and to the model. Says what it was.</summary>
        public string Event(bool structureOnly = false)
        {
            // Nothing waits to be calculated, so that what this asks the engine about its arrays is what the engine goes by.
            Book.Recalculate();
            if (SheetEvents && Random.Next(8) == 0) return SheetEvent();
            int kind = Random.Next(100), s = Model.Order[Random.Next(Model.Order.Count)];
            if (structureOnly) kind %= 62;
            if (kind < 30)
            {
                bool rows = Random.Next(5) < 3, insert = Random.Next(20) < 11;
                int at = Random.Next(rows ? Used + 6 : 14), count = Random.Next(1, 4);
                var arrays = Arrays(s);
                if (!insert && arrays.Count > 0 && Random.Next(6) == 0)
                {
                    // Aim at one array, so that whole arrays go often enough.
                    var a = arrays[Random.Next(arrays.Count)];
                    (at, count) = rows ? (a.Row, a.Rows) : (a.Col, a.Cols);
                }
                bool parts = Parts(s, rows, insert, at, count);
                string what = $"{(insert ? "put in" : "take out")} {count} {(rows ? "rows" : "columns")} at {(rows ? (at + 1).ToString() : Tokenizer.ColumnLetters(at))} of {Called(s)}";
                var sheet = Sheets[s];
                string? why = rows ? insert ? Book.InsertRows(sheet, at, count) : Book.DeleteRows(sheet, at, count)
                    : insert ? Book.InsertColumns(sheet, at, count) : Book.DeleteColumns(sheet, at, count);
                T.Same(why != null, parts, what + ": refused" + (why == null ? "" : " (" + why + ")"));
                if (why == null) { Model.New(s, rows, insert, at, count); Steps++; } else Refused++;
                return what;
            }
            if (kind < 50)
            {
                if (Model.Done[s].Count == 0) return "";
                var rec = Model.Done[s][^1];
                bool parts = Parts(s, rec.Rows, !rec.Insert, rec.At, rec.Count);
                string? why = Book.UndoStructure(Sheets[s]);
                T.Same(why != null, parts, $"take back on {Called(s)}: refused" + (why == null ? "" : " (" + why + ")"));
                if (why == null) { Model.Undo(s); Undone++; } else Refused++;
                return "take back on " + Called(s);
            }
            if (kind < 62)
            {
                if (Model.Undone[s].Count == 0) return "";
                var rec = Model.Undone[s][^1];
                bool parts = Parts(s, rec.Rows, rec.Insert, rec.At, rec.Count);
                string? why = Book.RedoStructure(Sheets[s]);
                T.Same(why != null, parts, $"make again on {Called(s)}: refused" + (why == null ? "" : " (" + why + ")"));
                if (why == null) { Model.Redo(s); Redone++; } else Refused++;
                return "make again on " + Called(s);
            }
            Edits++;
            if (kind < 85)
            {
                var v = Pick(c => c.Formula == null);
                if (v.Sheet < 0) return "";
                if (Sheets[v.Sheet].GetState(v.Row, v.Col).Spilled) return "";
                switch (Random.Next(6))
                {
                    case 0: Clear(v.Sheet, v.Row, v.Col); return $"clear {Called(v.Sheet)}!{A1(v.Row, v.Col)}";
                    case 1: Text(v.Sheet, v.Row, v.Col, "t" + Random.Next(9)); return $"text in {Called(v.Sheet)}!{A1(v.Row, v.Col)}";
                    default: Number(v.Sheet, v.Row, v.Col, Random.Next(1, 30)); return $"number in {Called(v.Sheet)}!{A1(v.Row, v.Col)}";
                }
            }
            var f = Pick(c => c.Formula != null && c.Kind != FormulaKind.Fixed);
            if (f.Sheet < 0 || Sheets[f.Sheet].GetSpillSize(f.Row, f.Col) != null) return "";
            if (Random.Next(8) == 0) { Clear(f.Sheet, f.Row, f.Col); return $"clear the formula of {Called(f.Sheet)}!{A1(f.Row, f.Col)}"; }
            var (text, formulaKind) = RandomFormula(f.Sheet, f.Row, f.Col);
            Formula(f.Sheet, f.Row, f.Col, text, formulaKind);
            return $"={text} in {Called(f.Sheet)}!{A1(f.Row, f.Col)}";
        }

        /// <summary>Something done to the worksheets themselves.</summary>
        string SheetEvent()
        {
            var order = Model.Order;
            int what = Random.Next(20);
            if (what < 8)
            {
                int s = order[Random.Next(order.Count)];
                string was = Called(s), name = MoreNames[Random.Next(MoreNames.Length)];
                bool taken = Model.Has(name, except: s);
                string? why = Book.RenameSheet(Sheets[s], name);
                T.Same(why != null, taken, $"rename {was} to {name}: refused" + (why == null ? "" : " (" + why + ")"));
                if (why == null) { Model.Rename(s, name); Renamed++; } else SheetRefused++;
                return $"rename {was} to {name}";
            }
            if (what < 12)
            {
                string name = MoreNames[Random.Next(MoreNames.Length)];
                int index = Random.Next(order.Count + 1);
                bool taken = Model.Has(name);
                string? why = Book.InsertSheet(index, name, out var sheet);
                T.Same(why != null, taken, $"a new worksheet {name}: refused" + (why == null ? "" : " (" + why + ")"));
                if (why != null) { SheetRefused++; return "a new worksheet " + name; }
                int s = Model.Insert(index, name);
                Sheets.Add(sheet!);
                Added++;
                // Something on it, so that what happens later has something to move.
                string other = Quoted(order[Random.Next(order.Count)]);
                for (int r = 0; r < 6; r++)
                {
                    Number(s, r, 0, r + 2);
                    Formula(s, r, 1, $"A{r + 1}*3");
                    Formula(s, r, 2, r == 0 ? "SUM(A:A)" : $"{other}$ZZ$1000+A{r + 1}");
                }
                return $"a new worksheet {name} at {index + 1}";
            }
            // One out, one back: a worksheet is put back as often as one is taken out.
            bool back = what < 19 && Model.Out.Count > 0 && (what >= 15 || Model.Out.Count >= 2);
            if (what < 19 && !back)
            {
                if (order.Count < 2) return "";
                int s = order[Random.Next(order.Count)];
                StructureTests.Done(Book.TakeOutSheet(Sheets[s]), "take out " + Called(s));
                Model.TakeOut(s);
                TakenOut++;
                return "take out the worksheet " + Called(s);
            }
            if (back)
            {
                int s = Model.Out[Random.Next(Model.Out.Count)], index = Random.Next(order.Count + 1);
                bool taken = Model.Has(Called(s));
                string? why = Book.PutBackSheet(Sheets[s], index);
                T.Same(why != null, taken, $"put back {Called(s)}: refused" + (why == null ? "" : " (" + why + ")"));
                if (why == null) { Model.PutBack(s, index); PutBack++; } else SheetRefused++;
                return $"put back the worksheet {Called(s)} at {index + 1}";
            }
            if (order.Count < 2) return "";
            int gone = order[Random.Next(order.Count)];
            string called = Called(gone);
            StructureTests.Done(Book.DeleteSheet(Sheets[gone]), "delete " + called);
            Model.Delete(gone);
            Deleted++;
            return "delete the worksheet " + called;
        }
    }

    // ---- taken back ----

    static void AllTakenBack()
    {
        int steps = 0, refused = 0, waited = 0;
        for (int round = 0; round < 40; round++)
        {
            var world = new World(100 + round, adopts: round % 2 == 0, readers: round % 3 != 0, arrays: round % 4 != 3);
            var before = Picture(world.Book);
            var kept = Kept(world.Book);
            for (int i = 0; i < 25; i++) world.Event(structureOnly: true);
            world.Book.Recalculate();
            Check(world.Book, $"round {round}, after the changes");
            // Every worksheet's changes taken back, the worksheets in any order.
            // One may have to wait for another: an array that reads a second worksheet may have grown into rows put
            // in below it, and those rows cannot go until the change to the second worksheet has been taken back.
            while (true)
            {
                var left = Enumerable.Range(0, 3).Where(s => world.Book.StructureUndoCount(world.Sheets[s]) > 0).ToList();
                if (left.Count == 0) break;
                bool any = false;
                foreach (int s in left.OrderBy(_ => world.Random.Next()))
                {
                    string? why = world.Book.UndoStructure(world.Sheets[s]);
                    if (why == null) { any = true; break; }
                    waited++;
                }
                if (!any) { T.True(false, $"round {round}: no worksheet's latest change can be taken back"); break; }
            }
            world.Book.Recalculate();
            Same(Picture(world.Book), before, $"round {round}: the workbook with every change taken back");
            // To the letter: what the engine keeps of each formula, and of each name, is what it kept at the start.
            T.Same(string.Join("\n", Kept(world.Book)), string.Join("\n", kept), $"round {round}: the formulas as the engine keeps them");
            Check(world.Book, $"round {round}, with every change taken back");
            steps += world.Steps; refused += world.Refused;
        }
        T.Note($"{steps} changes made and taken back in 40 workbooks; {refused} refused because they would have split an array, and {waited} taken back only after another.");
        T.True(steps > 300, "too few changes");

        static List<string> Kept(Workbook book)
        {
            var lines = new List<string>();
            foreach (var sheet in book.Sheets)
                for (int r = 0; r < sheet.RowCount; r++)
                    for (int c = 0; c < sheet.ColumnCount; c++)
                        if (sheet.GetFormulaKept(r, c) is { } text) lines.Add($"{sheet.Name}!{A1(r, c)} {text}");
            foreach (var (name, text) in book.Names.OrderBy(n => n.Key, StringComparer.Ordinal)) lines.Add($"{name} {text}");
            return lines;
        }
    }

    // ---- histories ----

    static void Histories()
    {
        var clock = Stopwatch.StartNew();
        int events = 0, steps = 0, undone = 0, redone = 0, refused = 0, edits = 0;
        const int rounds = 36, length = 48;
        for (int round = 0; round < rounds; round++)
        {
            List<string>? first = null;
            for (int way = 0; way < 4; way++)
            {
                bool adopts = (way & 1) == 0, readers = (way & 2) == 0;
                var world = new World(500 + round, adopts, readers, arrays: round % 2 == 0);
                string how = $"round {round}{(adopts ? "" : ", every formula read afresh")}{(readers ? "" : ", readers of moved cells not marked")}";
                Same(Picture(world.Book), Picture(world.Model.Fresh()), how + ": the workbook at the start");
                for (int i = 0; i < length; i++)
                {
                    string what = world.Event();
                    if (what.Length == 0) continue;
                    world.Book.Recalculate();
                    Same(Picture(world.Book), Picture(world.Model.Fresh()), $"{how}, step {i + 1} ({what})");
                    Check(world.Book, $"{how}, step {i + 1} ({what})");
                    events++;
                }
                // The four ways of working must leave the same workbook.
                var last = Picture(world.Book);
                if (first == null) first = last; else Same(last, first, how + ": the workbook at the end, beside the first way of working");
                steps += world.Steps; undone += world.Undone; redone += world.Redone; refused += world.Refused; edits += world.Edits;
            }
        }
        T.Note($"{events} steps in {rounds} histories, each worked four ways: {steps} changes to rows and columns, {undone} taken back, {redone} made again, {refused} refused, {edits} edits; {clock.Elapsed.TotalSeconds:0.0} s.");
        T.True(steps > 1500 && undone > 600 && redone > 100 && edits > 1500, "too little happened");
    }

    // ---- one long column ----

    static void LongColumn()
    {
        const int n = 100_000;
        var book = new Workbook();
        var s = book.AddSheet("Sheet1");
        book.BeginLoad();
        for (int r = 0; r < n; r++)
        {
            s.SetNumber(r, 0, r % 97 + 1);
            s.LoadFormula(r, 1, $"A{r + 1}*2", default, hasSaved: false);
            s.LoadFormula(r, 2, $"B{r + 1}+A{r + 1}+$A$1", default, hasSaved: false);
            s.LoadFormula(r, 3, "ROW()", default, hasSaved: false);
        }
        book.EndLoad();
        book.Recalculate();
        int definitions = book.FormulaDefinitionCount;
        T.Same(definitions, 3, "formulas held for three columns of 100,000");
        double Expected(int was) => 3.0 * (was % 97 + 1) + 1;      // column C of the row that was row `was`, counted from zero

        var clock = Stopwatch.StartNew();
        Done(book.InsertRows(s, 50_000, 3), "three rows in the middle");
        double moved = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        int worked = book.Recalculate();
        double calculated = clock.Elapsed.TotalMilliseconds;
        T.Same(book.FormulaCellCount, 3L * n, "formula cells after rows were put in");
        T.Same(book.FormulaDefinitionCount, 3, "formulas held after rows were put in");
        T.Same(s.GetFormula(49_999, 2), "B50000+A50000+$A$1", "the formula above the new rows");
        T.Same(s.GetFormula(50_003, 2), "B50004+A50004+$A$1", "the formula below the new rows");
        T.Same(s.GetNumber(50_003, 2), Expected(50_000), "its value");
        T.Same(s.GetNumber(n + 2, 2), Expected(n - 1), "the last value");
        T.Same(s.GetNumber(n + 2, 3), n + 3.0, "ROW() in the last row");
        T.True(s.GetFormula(50_001, 1) == null && s.GetValue(50_001, 1).IsEmpty, "the new rows are empty");
        // The lists of who reads what were made anew: a number changed far down still reaches the formulas beside it,
        // and a number in the first row reaches every row.
        s.SetNumber(90_000, 0, 1000);
        T.Same(book.Recalculate(), 2, "formulas worked out for one number changed far down");
        T.Same(s.GetNumber(90_000, 2), 3001.0, "the formula beside it");
        s.SetNumber(90_000, 0, (90_000 - 3) % 97 + 1);
        book.Recalculate();
        T.Same(s.GetNumber(90_000, 2), Expected(90_000 - 3), "and back");
        s.SetNumber(0, 0, 5);
        T.Same(book.Recalculate(), n + 1, "formulas worked out for the number in the first row, which every row of column C reads");
        T.Same(s.GetNumber(n + 2, 2), Expected(n - 1) + 4, "the last value with 5 in the first row");
        T.Same(s.GetNumber(49_999, 2), Expected(49_999) + 4, "the value above the new rows with 5 in the first row");
        s.SetNumber(0, 0, 1);
        book.Recalculate();
        T.Same(s.GetNumber(n + 2, 2), Expected(n - 1), "and back");

        clock.Restart();
        Done(book.DeleteRows(s, 10, 10), "ten rows near the top taken out");
        double removed = clock.Elapsed.TotalMilliseconds;
        book.Recalculate();
        T.Same(book.FormulaCellCount, 3L * (n - 10), "formula cells after rows were taken out");
        T.Same(book.FormulaDefinitionCount, 3, "formulas held after rows were taken out");
        T.Same(s.GetNumber(10, 2), Expected(20), "the row that moved up");
        T.Same(s.GetNumber(n - 8, 3), n - 7.0, "ROW() in the last row");

        clock.Restart();
        Done(book.UndoStructure(s), "the ten rows back");
        Done(book.UndoStructure(s), "the three rows taken back");
        double back = clock.Elapsed.TotalMilliseconds;
        book.Recalculate();
        T.Same(book.FormulaCellCount, 3L * n, "formula cells with both changes taken back");
        T.Same(book.FormulaDefinitionCount, 3, "formulas held with both changes taken back");
        for (int r = 0; r < n; r += 4999)
        {
            T.Same(s.GetFormula(r, 2), $"B{r + 1}+A{r + 1}+$A$1", $"the formula of row {r + 1}");
            T.Same(s.GetNumber(r, 2), Expected(r), $"the value of row {r + 1}");
            T.Same(s.GetNumber(r, 3), r + 1.0, $"ROW() in row {r + 1}");
        }
        Check(book, "the long column");
        T.Note($"300,000 formulas: three rows put in in {moved:0.0} ms and {worked:N0} formulas worked out again in {calculated:0.0} ms; ten rows taken out in {removed:0.0} ms; both taken back in {back:0.0} ms.");
    }
}
