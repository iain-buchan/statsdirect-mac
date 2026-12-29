using System.Diagnostics;

namespace StatsDirect.Formulas.Tests;

// Worksheets renamed, added, deleted, taken out and put back (StructureSheets.cs): cases by hand, what is refused,
// and histories in which these happen among changes to rows and columns and edits. The histories are checked as
// those of rows and columns are (StructureTests.cs): after every step the engine's workbook must be the workbook
// built afresh from a plain model, in which each formula is reworded by itself.
static partial class StructureTests
{
    static string Order(Workbook book) => string.Join(", ", book.Sheets.Select(s => s.Index + 1 + " " + s.Name));

    // ---- by hand ----

    static void SheetCases()
    {
        var book = new Workbook();
        var s = book.AddSheet("Sheet1");
        var data = book.AddSheet("Data");
        for (int r = 0; r < 6; r++) { s.SetNumber(r, 0, r + 1); data.SetNumber(r, 0, 10 * (r + 1)); }
        book.DefineName("total", "Data!$A$1:$A$3");
        s.SetFormula(0, 1, "=Data!A1+Sheet1!A2");
        s.SetFormula(1, 1, "=SUM(total)");
        s.SetFormula(2, 1, "=Later!A1+1");
        s.SetFormula(3, 1, "=SUM('Data'!A:A)+data!$A$6");
        s.SetFormula(4, 1, "=Data!A5+1");
        data.SetFormula(0, 1, "=SUM(Sheet1!A1:A6)");
        for (int r = 0; r < 6; r++) data.SetFormula(r, 2, $"=Sheet1!A{r + 1}*2");
        book.Recalculate();
        Is(s, "B1", "Data!A1+Sheet1!A2", 12); Is(s, "B2", "SUM(total)", 60); Error(s, "B3", "Later!A1+1", ErrorCode.Ref);
        Is(s, "B4", "SUM('Data'!A:A)+data!$A$6", 270); Is(s, "B5", "Data!A5+1", 51);
        Is(data, "B1", "SUM(Sheet1!A1:A6)", 21); Is(data, "C6", "Sheet1!A6*2", 12);
        int held = book.FormulaDefinitionCount;
        T.Same(held, 7, "formulas held: a column filled down is one");

        // Renamed: every reference reads the new name, and no value changes.
        Done(book.RenameSheet(data, "My Data"), "Data renamed");
        T.Same(Order(book), "1 Sheet1, 2 My Data", "the worksheets");
        T.True(book.FindSheet("Data") == null && ReferenceEquals(book.FindSheet("my data"), data), "found by its new name only");
        T.Same(data.Name, "My Data", "its name");
        Check(book, "renamed, before anything is calculated");
        T.Same(book.Recalculate(), 1, "formulas worked out after a rename: only the one that names a worksheet which is not there");
        Is(s, "B1", "'My Data'!A1+Sheet1!A2", 12); Is(s, "B2", "SUM(total)", 60); Error(s, "B3", "Later!A1+1", ErrorCode.Ref);
        Is(s, "B4", "SUM('My Data'!A:A)+'My Data'!$A$6", 270); Is(s, "B5", "'My Data'!A5+1", 51);
        Is(data, "B1", "SUM(Sheet1!A1:A6)", 21);
        T.Same(book.Names["total"], "'My Data'!$A$1:$A$3", "the name");
        T.Same(book.FormulaDefinitionCount, held, "formulas held after the rename");
        // What reads the renamed worksheet still hears of its numbers.
        data.SetNumber(0, 0, 11);
        T.Same(book.Recalculate(), 3, "formulas worked out for a number changed on the renamed worksheet");
        Is(s, "B1", "'My Data'!A1+Sheet1!A2", 13); Is(s, "B2", "SUM(total)", 61); Is(s, "B4", "SUM('My Data'!A:A)+'My Data'!$A$6", 271);
        data.SetNumber(0, 0, 10);
        book.Recalculate();

        // A name that a formula was waiting for: the formula reads the worksheet from now on, whatever it is called later.
        Done(book.RenameSheet(data, "Later"), "renamed to the name a formula was waiting for");
        T.Same(book.Recalculate(), 1, "formulas worked out: the one that was waiting");
        Is(s, "B3", "Later!A1+1", 11); Is(s, "B1", "Later!A1+Sheet1!A2", 12);
        Done(book.RenameSheet(data, "later"), "its capitals changed");
        T.True(ReferenceEquals(book.FindSheet("LATER"), data) && data.Name == "later", "found whatever the capitals");
        Is(s, "B3", "later!A1+1", 11);
        Done(book.RenameSheet(data, "later"), "renamed to the name it has");
        Done(book.RenameSheet(data, "Data"), "renamed back");
        T.Same(book.Recalculate(), 0, "formulas worked out after the last renames");
        Is(s, "B1", "Data!A1+Sheet1!A2", 12); Is(s, "B3", "Data!A1+1", 11); Is(s, "B5", "Data!A5+1", 51);
        // The name is written as the worksheet has it: no quotation marks where none are needed.
        Is(s, "B4", "SUM(Data!A:A)+Data!$A$6", 270);
        T.Same(book.Names["total"], "Data!$A$1:$A$3", "the name, back");
        Check(book, "renamed back");

        // What a formula remembers for the taking back of a change is renamed with the rest, and so is a formula
        // that waits with rows taken out.
        Done(book.DeleteRows(data, 3, 2), "rows 4 and 5 of Data taken out");
        book.Recalculate();
        Error(s, "B5", "Data!#REF!+1", ErrorCode.Ref);
        Is(s, "B4", "SUM(Data!A:A)+Data!$A$4", 180);
        Done(book.RenameSheet(data, "New one"), "renamed while a reference is lost");
        Done(book.RenameSheet(s, "First"), "the other worksheet renamed while formulas that read it are out with their rows");
        book.Recalculate();
        Error(s, "B5", "'New one'!#REF!+1", ErrorCode.Ref);
        Is(data, "C4", "First!A6*2", 12);
        Done(book.UndoStructure(data), "the rows back, on the renamed worksheet");
        book.Recalculate();
        Is(s, "B5", "'New one'!A5+1", 51);
        Is(s, "B4", "SUM('New one'!A:A)+'New one'!$A$6", 270);
        Is(data, "C4", "First!A4*2", 8); Is(data, "C5", "First!A5*2", 10); Is(data, "C6", "First!A6*2", 12);
        Is(data, "B1", "SUM(First!A1:A6)", 21);
        T.Same(book.FormulaDefinitionCount, held, "formulas held: the column that was parted is one formula again");
        Check(book, "rows back after two renames");

        // A new worksheet: a formula that named it before it was there reads it.
        s.SetFormula(5, 1, "=Extra!A1+Extra!B2+5");
        book.Recalculate();
        Error(s, "B6", "Extra!A1+Extra!B2+5", ErrorCode.Ref);
        Done(book.InsertSheet(1, "Extra", out var extra), "a worksheet put between the two");
        T.Same(Order(book), "1 First, 2 Extra, 3 New one", "the worksheets");
        T.True(ReferenceEquals(book.FindSheet("extra"), extra) && extra!.RowCount == 0, "the new worksheet, empty");
        Check(book, "a worksheet added, before anything is calculated");
        T.Same(book.Recalculate(), 1, "formulas worked out: the one that was waiting for the worksheet");
        Is(s, "B6", "Extra!A1+Extra!B2+5", 5);
        extra!.SetNumber(0, 0, 7);
        extra.SetFormula(1, 1, "=SUM('New one'!A1:A2)");
        book.Recalculate();
        Is(s, "B6", "Extra!A1+Extra!B2+5", 42);
        // Rows still move on every worksheet, and what was added reads on.
        Done(book.InsertRows(data, 0, 1), "a row put in at the top of the last worksheet");
        book.Recalculate();
        Is(extra, "B2", "SUM('New one'!A2:A3)", 30); Is(s, "B1", "'New one'!A2+First!A2", 12);
        Done(book.UndoStructure(data), "taken back");
        book.Recalculate();
        Is(extra, "B2", "SUM('New one'!A1:A2)", 30);

        // Deleted: #REF! where the name stood, in formulas and in names; for good.
        Done(book.DeleteRows(s, 5, 1), "a row of the first worksheet taken out before a worksheet is deleted");
        T.Same(book.StructureUndoCount(s), 1, "changes that could be taken back");
        Done(book.DeleteSheet(data), "the last worksheet deleted");
        T.Same(Order(book), "1 First, 2 Extra", "the worksheets");
        T.True(book.FindSheet("New one") == null, "not found any more");
        Check(book, "a worksheet deleted, before anything is calculated");
        book.Recalculate();
        Error(s, "B1", "#REF!A1+First!A2", ErrorCode.Ref);
        Error(s, "B2", "SUM(total)", ErrorCode.Ref);
        T.Same(book.Names["total"], "#REF!$A$1:$A$3", "the name");
        Error(s, "B4", "SUM(#REF!A:A)+#REF!$A$6", ErrorCode.Ref);
        Error(s, "B5", "#REF!A5+1", ErrorCode.Ref);
        Error(extra, "B2", "SUM(#REF!A1:A2)", ErrorCode.Ref);
        T.Same(book.StructureUndoCount(s), 0, "changes that can be taken back once a worksheet is deleted");
        T.True(book.UndoStructure(s) is { } none && none.Contains("left to take back"), "nothing to take back");
        Check(book, "a worksheet deleted");
        // What is left works on.
        s.SetNumber(1, 0, 20);
        extra.SetFormula(2, 1, "=First!A2+A1");
        book.Recalculate();
        Is(extra, "B3", "First!A2+A1", 27);
        Done(book.InsertRows(s, 0, 2), "rows put in after a worksheet was deleted");
        book.Recalculate();
        Is(extra, "B3", "First!A4+A1", 27);
        Done(book.UndoStructure(s), "and taken back");
        book.Recalculate();
        Is(extra, "B3", "First!A2+A1", 27);
        Check(book, "after everything");
    }

    static void SheetRefusals()
    {
        var book = new Workbook();
        var s = book.AddSheet("Sheet1");
        var data = book.AddSheet("Data");
        s.SetNumber(0, 0, 1);
        s.SetFormula(0, 1, "=Data!A1+A1");
        data.SetNumber(0, 0, 5);
        book.Recalculate();
        var before = Picture(book);

        void Refused(string? why, string expected, string what)
        {
            T.True(why != null && why.Contains(expected), $"{what}: expected a refusal about \"{expected}\", got {why ?? "none"}");
            Same(Picture(book), before, what + ": the workbook after the refusal");
            T.Same(Order(book), "1 Sheet1, 2 Data", what + ": the worksheets after the refusal");
        }
        Refused(book.RenameSheet(data, ""), "1 to 31", "no name");
        Refused(book.RenameSheet(data, "   "), "1 to 31", "a name of spaces");
        Refused(book.RenameSheet(data, new string('x', 32)), "1 to 31", "a name of 32 characters");
        Refused(book.RenameSheet(data, "'Data"), "apostrophe", "an apostrophe first");
        Refused(book.RenameSheet(data, "Data'"), "apostrophe", "an apostrophe last");
        foreach (string bad in new[] { "a[b", "a]b", "a:b", "a*b", "a?b", "a/b", "a\\b", "a\tb" })
            Refused(book.RenameSheet(data, bad), "cannot hold", "the name " + bad.Replace("\t", "(tab)"));
        Refused(book.RenameSheet(data, "sheet1"), "Another worksheet", "the name of another worksheet, whatever its capitals");
        Refused(book.InsertSheet(0, "DATA", out var none), "Another worksheet", "a new worksheet with a name in use");
        T.True(none == null, "no worksheet is given when it is refused");
        Refused(book.InsertSheet(3, "New", out _), "no such place", "a new worksheet after the place behind the last");
        Refused(book.InsertSheet(-1, "New", out _), "no such place", "a new worksheet before the first");
        Refused(book.InsertSheet(0, "a:b", out _), "cannot hold", "a new worksheet with a name that cannot be");
        T.Same(book.SheetNameRefused(new string('x', 31)), null, "a name of 31 characters");
        T.Same(book.SheetNameRefused("it's"), null, "an apostrophe inside a name");
        T.Same(book.SheetNameRefused("Data", except: data), null, "a worksheet's own name");

        // The last worksheet stays.
        Done(book.TakeOutSheet(data), "one of two worksheets taken out");
        before = Picture(book);
        T.True(book.TakeOutSheet(s) is { } last && last.Contains("at least one"), "the last worksheet taken out");
        T.True(book.DeleteSheet(s) is { } only && only.Contains("at least one"), "the last worksheet deleted");
        Same(Picture(book), before, "the workbook after the refusals");
        // A worksheet that is out can be given nothing to do, and its place must be one there is.
        T.True(Throws(() => book.RenameSheet(data, "Other")), "a worksheet that is out cannot be renamed");
        T.True(Throws(() => book.InsertRows(data, 0, 1)), "nor have rows put in");
        T.True(Throws(() => book.TakeOutSheet(data)), "nor be taken out again");
        T.True(Throws(() => book.DeleteSheet(data)), "nor be deleted");
        T.True(book.PutBackSheet(data, 2) is { } place && place.Contains("no such place"), "put back after the place behind the last");
        T.True(book.PutBackSheet(s, 0) is { } here && here.Contains("cannot be put back"), "a worksheet that is in the workbook put back");
        // Its name may be taken meanwhile: then it cannot come back until the name is free.
        Done(book.RenameSheet(s, "Data"), "the other worksheet given the name of the one that is out");
        T.True(book.PutBackSheet(data, 1) is { } taken && taken.Contains("Another worksheet"), "put back while its name is in use");
        Done(book.RenameSheet(s, "Sheet1"), "renamed back");
        Done(book.PutBackSheet(data, 1), "put back once the name is free");
        book.Recalculate();
        T.Same(Order(book), "1 Sheet1, 2 Data", "the worksheets");
        // The formula read the worksheet that had the name meanwhile, and follows that one.
        Is(s, "B1", "Sheet1!A1+A1", 2);
        Check(book, "after the refusals");

        // A worksheet of another workbook.
        var other = new Workbook().AddSheet("Sheet1");
        T.True(Throws(() => book.RenameSheet(other, "X")), "a worksheet of another workbook renamed");
        T.True(Throws(() => book.DeleteSheet(other)), "a worksheet of another workbook deleted");

        static bool Throws(Action action)
        {
            try { action(); return false; }
            catch (ArgumentException) { return true; }
        }
    }

    // ---- a name written in several ways ----

    static void SheetNameCapitals()
    {
        var book = new Workbook();
        var s = book.AddSheet("Sheet1");
        var data = book.AddSheet("Data");
        data.SetNumber(0, 0, 10);
        s.SetFormula(0, 1, "=data!$A$1+1");
        s.SetFormula(1, 1, "=Data!$A$1+1");
        s.SetFormula(2, 1, "=DATA!$A$1+1");
        s.SetFormula(3, 1, "=Data!$A$1+1");
        s.SetFormula(4, 1, "='Data'!$A$1+1");
        book.Recalculate();
        Is(s, "B1", "data!$A$1+1", 11); Is(s, "B2", "Data!$A$1+1", 11); Is(s, "B3", "DATA!$A$1+1", 11); Is(s, "B4", "Data!$A$1+1", 11); Is(s, "B5", "'Data'!$A$1+1", 11);
        T.Same(book.FormulaDefinitionCount, 4, "formulas held: one for each way the name is written");
        // After a change that seats every formula again, each still reads as it was written.
        Done(book.InsertRows(s, 0, 1), "a row put in");
        book.Recalculate();
        Is(s, "B2", "data!$A$1+1", 11); Is(s, "B3", "Data!$A$1+1", 11); Is(s, "B4", "DATA!$A$1+1", 11); Is(s, "B5", "Data!$A$1+1", 11); Is(s, "B6", "'Data'!$A$1+1", 11);
        Done(book.InsertSheet(0, "Front", out _), "a worksheet added");
        Is(s, "B2", "data!$A$1+1", 11); Is(s, "B4", "DATA!$A$1+1", 11);
        // Renamed, all read the new name alike, and are one formula.
        Done(book.RenameSheet(data, "Results"), "renamed");
        book.Recalculate();
        Is(s, "B2", "Results!$A$1+1", 11); Is(s, "B4", "Results!$A$1+1", 11); Is(s, "B6", "Results!$A$1+1", 11);
        T.Same(book.FormulaDefinitionCount, 1, "formulas held after the rename");
        Check(book, "a name written in several ways");
    }

    // ---- values from a file ----

    static void SheetSavedValues()
    {
        var book = new Workbook();
        var s = book.AddSheet("Sheet1");
        var data = book.AddSheet("Data");
        book.BeginLoad();
        for (int r = 0; r < 4; r++) { s.SetNumber(r, 0, r + 1); data.SetNumber(r, 0, 10 * (r + 1)); }
        s.LoadFormula(0, 1, "Data!A1*2", Value.Num(21), hasSaved: true, held: true);        // on hold, with a value that is not this engine's
        s.LoadFormula(1, 1, "Data!A2*2", Value.Num(40), hasSaved: true);
        s.LoadFormula(2, 1, "SUM(Data!A1:A4)", Value.Num(100), hasSaved: true);
        s.LoadFormula(3, 1, "Later!A1+1", Value.Err(ErrorCode.Ref), hasSaved: true);
        data.LoadFormula(0, 1, "Sheet1!A1+1", Value.Num(2), hasSaved: true);
        book.EndLoad();
        book.Recalculate();
        string States() => string.Join(" ", new[] { (s, 0), (s, 1), (s, 2), (s, 3), (data, 0) }.Select(at =>
        {
            var state = at.Item1.GetState(at.Item2, 1);
            return state.Held ? "hold" : state.FromFile ? "file" : "here";
        }));
        string start = States();
        T.Same(start, "hold file file file file", "as loaded: one on hold, the others with the file's results");

        Done(book.RenameSheet(data, "Results"), "renamed");
        T.Same(book.Recalculate(), 1, "formulas worked out after the rename: the one that names a worksheet which is not there");
        T.Same(States(), "hold file file here file", "after the rename: the file's results stand, but for the formula that was looked at again");
        T.Same(s.GetFormula(0, 1), "Results!A1*2", "the formula on hold reads the new name");
        T.True(s.GetNumber(0, 1) == 21, "and keeps the file's value");
        T.Same(s.GetFormula(2, 1), "SUM(Results!A1:A4)", "the sum reads the new name");
        Done(book.RenameSheet(data, "Data"), "renamed back");
        book.Recalculate();
        T.Same(States(), "hold file file here file", "after the rename back");
        T.Same(string.Join(" ", book.Holds().Select(h => A1(h.Row, h.Col))), "B1", "the cells on hold");

        // A new worksheet leaves them alone too.
        Done(book.InsertSheet(0, "Front", out _), "a worksheet added");
        book.Recalculate();
        T.Same(States(), "hold file file here file", "after a worksheet was added");
        Check(book, "values from a file, worksheets renamed and added");

        // Deleted: what read the worksheet is worked out here, and gives #REF!. A value on hold stays on hold.
        Done(book.DeleteSheet(data), "the worksheet that the formulas read deleted");
        book.Recalculate();
        T.Same(s.GetFormula(1, 1), "#REF!A2*2", "a formula that read it");
        T.True(s.GetValue(1, 1).IsError && !s.GetState(1, 1).FromFile, "worked out here: an error");
        T.True(s.GetValue(2, 1).IsError && !s.GetState(2, 1).FromFile, "and the sum");
        T.Same(s.GetFormula(0, 1), "#REF!A1*2", "the formula that was on hold");
        Check(book, "values from a file, a worksheet deleted");
    }

    // ---- out and back ----

    static void SheetOutAndBack()
    {
        foreach (bool adopts in new[] { true, false })
        {
            var book = new Workbook { StructureAdopts = adopts };
            var s = book.AddSheet("Sheet1");
            var data = book.AddSheet("Data");
            for (int r = 0; r < 5; r++) { s.SetNumber(r, 0, r + 1); data.SetNumber(r, 0, 10 * (r + 1)); }
            s.SetFormula(0, 1, "=SUM(Data!A1:A5)");
            s.SetFormula(1, 1, "=B1+1");
            s.SetFormula(2, 1, "=SUM(A1:A5)");
            s.SetFormula(0, 3, "=Data!C1:C3");
            data.SetFormula(0, 1, "=SUM(Sheet1!A1:A5)");
            data.SetFormula(1, 1, "=A2*2");
            data.SetFormula(0, 2, "=SEQUENCE(3)");
            data.SetFormula(0, 4, "=E2");
            data.SetFormula(1, 4, "=E1");
            for (int r = 0; r < 5; r++) data.SetFormula(r, 5, $"=Sheet1!A{r + 1}+A{r + 1}");
            Done(book.InsertRows(data, 4, 1), "a row put into Data before it goes out");
            book.Recalculate();
            Is(s, "B1", "SUM(Data!A1:A6)", 150); Is(s, "B2", "B1+1", 151); Is(s, "D3", null!, 3);
            T.Same(Size(s, 0, 3), "3 by 1", "an array that reads the other worksheet");
            T.Same(book.CircularCells, 2, "circular cells");
            long cells = book.FormulaCellCount;
            int held = book.FormulaDefinitionCount;
            var before = Picture(book);

            // Out: what named it gives #REF! and keeps its text; the rest is as it was.
            Done(book.TakeOutSheet(data), "Data taken out");
            T.Same(Order(book), "1 Sheet1", "the worksheets");
            T.True(book.FindSheet("Data") == null && book.SheetsTakenOut.Count == 1 && ReferenceEquals(book.SheetsTakenOut[0], data), "out, and kept");
            Check(book, "taken out, before anything is calculated");
            T.Same(book.Recalculate(), 3, "formulas worked out: the two that read it, and the one that reads one of them");
            Error(s, "B1", "SUM(Data!A1:A6)", ErrorCode.Ref); Error(s, "B2", "B1+1", ErrorCode.Ref); Is(s, "B3", "SUM(A1:A5)", 15);
            Error(s, "D1", "Data!C1:C3", ErrorCode.Ref);
            T.Same(Size(s, 0, 3), "none", "the array that read it, now one cell");
            T.True(s.GetValue(1, 3).IsEmpty && s.GetValue(2, 3).IsEmpty, "its other cells are empty");
            T.Same(book.CircularCells, 0, "circular cells while the worksheet with the circle is out");
            T.Same(book.FormulaCellCount, 4L, "formula cells while it is out");
            Check(book, "taken out");

            // Meanwhile: rows move on the worksheet that stays, it is renamed, and its numbers change.
            Done(book.InsertRows(s, 0, 2), "two rows put in at the top of the worksheet that stays");
            Done(book.RenameSheet(s, "Main"), "which is renamed");
            s.SetNumber(2, 0, 100);
            book.Recalculate();
            Is(s, "B5", "SUM(A3:A7)", 114);
            Check(book, "changed while the other is out");

            // Back: its formulas read what the workbook now holds, and what named it reads it again.
            Done(book.PutBackSheet(data, 0), "put back, first");
            T.Same(Order(book), "1 Data, 2 Main", "the worksheets");
            T.Same(book.SheetsTakenOut.Count, 0, "worksheets out");
            Check(book, "put back, before anything is calculated");
            book.Recalculate();
            Is(data, "B1", "SUM(Main!A3:A7)", 114); Is(data, "B2", "A2*2", 40);
            Is(data, "F1", "Main!A3+A1", 110); Is(data, "F2", "Main!A4+A2", 22); Is(data, "F6", "Main!A7+A6", 55);
            Is(s, "B3", "SUM(Data!A1:A6)", 150); Is(s, "B4", "B3+1", 151);
            T.Same(Size(s, 2, 3), "3 by 1", "the array reads it again");
            T.Same(s.GetNumber(4, 3), 3.0, "its last cell");
            T.Same(Size(data, 0, 2), "3 by 1", "the array on the worksheet that was out");
            T.Same(book.CircularCells, 2, "circular cells, back");
            T.Same(book.FormulaCellCount, cells, "formula cells, back");
            T.Same(book.FormulaDefinitionCount, held, "formulas held, back");
            Check(book, "put back");

            // Its own change can still be taken back, and so can the other's.
            T.Same(book.StructureUndoCount(data), 1, "changes of the worksheet that was out");
            Done(book.UndoStructure(data), "the row of Data taken back");
            Done(book.UndoStructure(s), "the rows of the other taken back");
            Done(book.RenameSheet(s, "Sheet1"), "renamed back");
            s.SetNumber(0, 0, 1);
            Done(book.TakeOutSheet(s), "the other one out");
            Done(book.PutBackSheet(s, 0), "and back in its old place");
            book.Recalculate();
            Is(s, "B1", "SUM(Data!A1:A5)", 150); Is(data, "B1", "SUM(Sheet1!A1:A5)", 15);
            T.Same(Order(book), "1 Sheet1, 2 Data", "the worksheets");
            Done(book.RedoStructure(data), "the row of Data made again");
            book.Recalculate();
            Same(Picture(book), before, "the workbook as it was before any worksheet went out");
            Check(book, "at the end");

            // A worksheet deleted while another is out: the one that is out cannot come back.
            Done(book.InsertSheet(2, "Third", out var third), "a third worksheet");
            Done(book.TakeOutSheet(third!), "taken out");
            Done(book.DeleteSheet(data), "another deleted");
            T.Same(book.SheetsTakenOut.Count, 0, "worksheets that may be put back");
            T.True(book.PutBackSheet(third!, 0) is { } why && why.Contains("cannot be put back"), "the one that was out put back");
            Check(book, "after a deletion");
        }
    }

    // ---- out or deleted: names that read the worksheet, and what the worksheet itself still does ----

    static void SheetOutNamesAndEdits()
    {
        var book = new Workbook();
        var s = book.AddSheet("Sheet1");
        var data = book.AddSheet("Data");
        for (int r = 0; r < 3; r++) { s.SetNumber(r, 0, r + 1); data.SetNumber(r, 0, 10 * (r + 1)); }
        book.DefineName("total", "Data!$A$1:$A$3");
        book.DefineName("mine", "Sheet1!$A$1:$A$3");
        s.SetFormula(0, 1, "=SUM(total)");              // reads Data, through a name only
        s.SetFormula(1, 1, "=SUM(mine)");               // uses a name, and reads nothing of Data
        s.SetFormula(2, 1, "=B1+B2");
        data.SetFormula(0, 1, "=SUM(mine)+SUM(total)");
        data.SetFormula(1, 1, "=SEQUENCE(2)");
        book.Recalculate();
        Is(s, "B1", "SUM(total)", 60); Is(s, "B2", "SUM(mine)", 6); Is(s, "B3", "B1+B2", 66); Is(data, "B1", "SUM(mine)+SUM(total)", 66);
        T.Same(Size(data, 1, 1), "2 by 1", "the array on the worksheet that will go out");

        Done(book.TakeOutSheet(data), "Data taken out");
        Check(book, "out, before anything is calculated");
        // Every formula that uses a name is worked out again: the name might be one of the worksheet's own, which
        // goes with it, and such a name need not read the worksheet (Codex's review of 19080dc2, finding 14).
        T.Same(book.Recalculate(), 3, "formulas worked out: the two that use a name, and the one that reads the first of them");
        Error(s, "B1", "SUM(total)", ErrorCode.Ref); Is(s, "B2", "SUM(mine)", 6); Error(s, "B3", "B1+B2", ErrorCode.Ref);
        T.Same(book.Names["total"], "Data!$A$1:$A$3", "the name keeps its text while the worksheet is out");

        // The worksheet that is out: its values stay, no cell of it says that it holds a formula, and it takes no edits.
        T.True(!data.HasFormula(0, 1) && data.GetFormula(0, 1) == null && data.GetFormulaKind(0, 1) == null && !data.GetState(0, 1).HasFormula,
            "no cell of the worksheet that is out says that it holds a formula");
        T.Same(data.GetNumber(0, 0), 10.0, "a number of the worksheet that is out");
        T.Same(data.GetNumber(0, 1), 66.0, "a result of it, as it was when the worksheet went out");
        T.True(Refuses(() => data.SetNumber(0, 0, 1)), "a number put into a worksheet that is out");
        T.True(Refuses(() => data.Clear(0, 1)), "a cell of it emptied");
        T.True(Refuses(() => data.SetFormula(5, 0, "=1+1")), "a formula put into it");
        T.True(Refuses(() => data.LoadSpill(1, 1, 2, 1)), "an array's range declared on it");
        T.Same(data.GetNumber(0, 0), 10.0, "its number after the refusals");
        Check(book, "out, after the refusals");

        // Meanwhile the name that reads the worksheet that stays moves with its rows, and so does the formula that waits.
        Done(book.InsertRows(s, 0, 1), "a row put in at the top of the worksheet that stays");
        s.SetNumber(1, 0, 5);
        book.Recalculate();
        T.Same(book.Names["mine"], "Sheet1!$A$2:$A$4", "the name that reads the worksheet that stays");
        Is(s, "B3", "SUM(mine)", 10);

        Done(book.PutBackSheet(data, 1), "Data put back");
        Check(book, "back, before anything is calculated");
        book.Recalculate();
        Is(s, "B2", "SUM(total)", 60); Is(s, "B3", "SUM(mine)", 10); Is(s, "B4", "B2+B3", 70);
        Is(data, "B1", "SUM(mine)+SUM(total)", 70);
        T.Same(Size(data, 1, 1), "2 by 1", "the array on the worksheet that was out");
        data.SetNumber(0, 0, 11);
        book.Recalculate();
        Is(s, "B2", "SUM(total)", 61); Is(data, "B1", "SUM(mine)+SUM(total)", 71);
        Check(book, "back");

        // Deleted: the same, for good.
        Done(book.DeleteSheet(data), "Data deleted");
        book.Recalculate();
        Error(s, "B2", "SUM(total)", ErrorCode.Ref);
        T.True(!data.HasFormula(0, 1) && data.GetFormula(0, 1) == null && data.GetFormulaKind(0, 1) == null, "no cell of the deleted worksheet says that it holds a formula");
        T.True(Refuses(() => data.SetNumber(0, 0, 1)), "a number put into a deleted worksheet");
        T.True(Refuses(() => data.SetFormula(0, 3, "=1+1")), "a formula put into a deleted worksheet");
        T.True(Refuses(() => data.LoadSpill(1, 1, 2, 1)), "an array's range declared on a deleted worksheet");
        T.Same(book.FormulaCellCount, 3L, "the workbook's formulas, none of them new");
        T.Same(book.Recalculate(), 0, "formulas worked out after the refusals");
        Check(book, "after the deletion");

        static bool Refuses(Action action)
        {
            try { action(); return false; }
            catch (InvalidOperationException) { return true; }
        }
    }

    // ---- taken back ----

    static void RenamesTakenBack()
    {
        int steps = 0, renames = 0;
        for (int round = 0; round < 30; round++)
        {
            var world = new World(300 + round, adopts: round % 2 == 0, readers: round % 3 != 0, arrays: round % 4 != 3);
            var before = Picture(world.Book);
            var kept = KeptLines(world.Book);
            var names = new Stack<(int Sheet, string Was)>();
            for (int i = 0; i < 30; i++)
            {
                if (world.Random.Next(4) != 0) { world.Event(structureOnly: true); continue; }
                int s = world.Random.Next(3);
                string name = MoreNames[world.Random.Next(MoreNames.Length)], was = world.Model.SheetNames[s];
                if (world.Model.Has(name, except: s) || name == was) continue;
                world.Book.Recalculate();
                Done(world.Book.RenameSheet(world.Sheets[s], name), $"round {round}: rename {was} to {name}");
                world.Model.Rename(s, name);
                names.Push((s, was));
                renames++;
            }
            world.Book.Recalculate();
            Same(Picture(world.Book), Picture(world.Model.Fresh()), $"round {round}: the workbook after the changes");
            Check(world.Book, $"round {round}, after the changes");
            // Everything taken back: the changes to rows and columns worksheet by worksheet, and the renames last
            // made first, the two kinds in any order.
            while (true)
            {
                var left = Enumerable.Range(0, 3).Where(s => world.Book.StructureUndoCount(world.Sheets[s]) > 0).ToList();
                if (left.Count == 0 && names.Count == 0) break;
                if (names.Count > 0 && (left.Count == 0 || world.Random.Next(3) == 0))
                {
                    var (sheet, was) = names.Pop();
                    // A name may be in use by a worksheet whose own rename has not been taken back yet: only where
                    // two worksheets changed names with each other, which the order of taking back undoes.
                    Done(world.Book.RenameSheet(world.Sheets[sheet], was), $"round {round}: rename back to {was}");
                    continue;
                }
                bool any = false;
                foreach (int s in left.OrderBy(_ => world.Random.Next()))
                    if (world.Book.UndoStructure(world.Sheets[s]) == null) { any = true; break; }
                if (!any && names.Count == 0) { T.True(false, $"round {round}: no worksheet's latest change can be taken back"); break; }
            }
            world.Book.Recalculate();
            Same(Picture(world.Book), before, $"round {round}: the workbook with every change and every rename taken back");
            T.Same(string.Join("\n", KeptLines(world.Book)), string.Join("\n", kept), $"round {round}: the formulas as the engine keeps them");
            Check(world.Book, $"round {round}, with everything taken back");
            steps += world.Steps;
        }
        T.Note($"{steps} changes to rows and columns and {renames} renames, all taken back in 30 workbooks.");
        T.True(steps > 150 && renames > 100, "too little happened");
    }

    /// <summary>Every formula and every name as the engine keeps it, with what it remembers.</summary>
    static List<string> KeptLines(Workbook book)
    {
        var lines = new List<string>();
        foreach (var sheet in book.Sheets)
            for (int r = 0; r < sheet.RowCount; r++)
                for (int c = 0; c < sheet.ColumnCount; c++)
                    if (sheet.GetFormulaKept(r, c) is { } text) lines.Add($"{sheet.Name}!{A1(r, c)} {text}");
        foreach (var (name, text) in book.Names.OrderBy(n => n.Key, StringComparer.Ordinal)) lines.Add($"{name} {text}");
        return lines;
    }

    // ---- histories ----

    static void SheetHistories()
    {
        var clock = Stopwatch.StartNew();
        int events = 0, steps = 0, undone = 0, redone = 0, refused = 0, edits = 0, renamed = 0, added = 0, takenOut = 0, putBack = 0, deleted = 0, sheetRefused = 0, most = 0;
        const int rounds = 40, length = 60;
        for (int round = 0; round < rounds; round++)
        {
            List<string>? first = null;
            for (int way = 0; way < 4; way++)
            {
                bool adopts = (way & 1) == 0, readers = (way & 2) == 0;
                var world = new World(900 + round, adopts, readers, arrays: round % 2 == 0) { SheetEvents = true };
                string how = $"round {round}{(adopts ? "" : ", every formula read afresh")}{(readers ? "" : ", readers of moved cells not marked")}";
                for (int i = 0; i < length; i++)
                {
                    string what = world.Event();
                    if (what.Length == 0) continue;
                    world.Book.Recalculate();
                    Same(Picture(world.Book), Picture(world.Model.Fresh()), $"{how}, step {i + 1} ({what})");
                    Check(world.Book, $"{how}, step {i + 1} ({what})");
                    T.Same(Order(world.Book), string.Join(", ", world.Model.Order.Select((s, at) => at + 1 + " " + world.Model.SheetNames[s])), $"{how}, step {i + 1} ({what}): the worksheets");
                    events++;
                }
                // The four ways of working must leave the same workbook.
                var last = Picture(world.Book);
                if (first == null) first = last; else Same(last, first, how + ": the workbook at the end, beside the first way of working");
                steps += world.Steps; undone += world.Undone; redone += world.Redone; refused += world.Refused; edits += world.Edits;
                renamed += world.Renamed; added += world.Added; takenOut += world.TakenOut; putBack += world.PutBack; deleted += world.Deleted; sheetRefused += world.SheetRefused;
                most = Math.Max(most, world.Book.Sheets.Count);
            }
        }
        T.Note($"{events} steps in {rounds} histories, each worked four ways: {renamed} worksheets renamed, {added} added, {takenOut} taken out, {putBack} put back, {deleted} deleted, {sheetRefused} such steps refused; "
            + $"among {steps} changes to rows and columns, {undone} taken back, {redone} made again, {refused} refused, and {edits} edits; up to {most} worksheets; {clock.Elapsed.TotalSeconds:0.0} s.");
        T.True(renamed > 200 && added > 80 && takenOut > 100 && putBack > 80 && deleted > 20 && steps > 1200 && edits > 1500, "too little happened");
    }
}
