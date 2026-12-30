using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Names of a workbook: names that belong to one worksheet, names that are formulas, and names with a reference that
/// moves with the cell that uses them.
///
/// Which name a formula reads follows Excel's documented rule: a name of the formula's own worksheet goes before a
/// name of the whole workbook spelt the same, and another worksheet's name is read only when the worksheet is written
/// before it (South!Total). Where the rule does not say (a name inside a name of the workbook, where the worksheet has
/// its own name spelt so), the formula is not calculated. Nothing here has been compared with Excel itself yet.
/// </summary>
static class NameTests
{
    public static void All()
    {
        T.Run("names are alike by one rule wherever they are compared", Alike);
        T.Run("names that belong to one worksheet", OfOneWorksheet);
        T.Run("names of one worksheet when rows and worksheets change", Changes);
        T.Run("names that are formulas, and names that move with the cell that uses them", FormulasAndMoving);
    }

    static void NotCalculated(Book b, string at, Sheet sheet, string what)
    {
        Value v = b.V(at, sheet);
        T.True(v.Error == ErrorCode.Unsupported, $"{what}: not calculated (got {Book.Show(v)})");
        T.True(!b.Usable(at, sheet), what + ": not calculated is never usable");
    }

    /// <summary>
    /// A workbook finds its worksheets, functions and names by StringComparer.OrdinalIgnoreCase. Whatever compares names as capitals must
    /// come to the same: for char.ToUpperInvariant a long s is an S. Letters that take two characters stay as they are, which keeps
    /// apart what is one name; what are two names must never be one.
    /// </summary>
    static void Alike()
    {
        var kin = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        int alone = 0;
        for (int at = 0; at <= 0x10FFFF; at++)
        {
            if (at is >= 0xD800 and <= 0xDFFF) continue;
            string letter = char.ConvertFromUtf32(at), capital = Capitals.Of(letter);
            if (kin.TryGetValue(letter, out string? known) && at <= 0xFFFF) T.Same(capital, known, $"U+{at:X4} has the capital of its kin");
            else if (known == null) { kin.Add(letter, capital); T.True(taken.Add(capital), $"U+{at:X4} is nothing else's kin"); alone++; }
        }
        T.True(alone < 0x10FFFF - 0x800 - 1000, "more than a thousand letters have kin");
        T.Same(Capitals.Of("ſum of Straße, ÿ, 𐐨"), "ſUM OF STRAßE, Ÿ, 𐐨", "a name of many letters");

        // Two names that differ in such a letter alone: two names, and two formulas.
        var b = new Book();
        var tab = b.W.AddSheet("S");
        var other = b.W.AddSheet("ſ");
        b.Set("A1", 44, tab); b.Set("A1", 7, other);
        b.W.DefineName("Share", "2"); b.W.DefineName("ſhare", "5");
        b.F("B1", "=S!A1+Share").F("B2", "=ſ!A1+ſhare").F("B3", "=s!A1+share").Calc();
        Is(b, "B1", b.S, 46, "S and Share"); Is(b, "B2", b.S, 12, "ſ and ſhare"); Is(b, "B3", b.S, 46, "s and share");
    }

    static void Is(Book b, string at, Sheet sheet, double expected, string what)
    {
        Value v = b.V(at, sheet);
        T.True(v.IsNumber && v.Number == expected, $"{what}: expected {expected:R}, got {Book.Show(v)}");
        T.True(b.Usable(at, sheet), what + ": may be used");
    }

    static void IsError(Book b, string at, Sheet sheet, ErrorCode expected, string what)
    {
        Value v = b.V(at, sheet);
        T.True(v.Error == expected, $"{what}: expected {expected}, got {Book.Show(v)}");
    }

    /// <summary>
    /// Sheet1 with 1, 2, 3 and South with 10, 20, 30 in A1:A3, and East with nothing. Of the workbook: Rate = 0.5,
    /// All = Sheet1's three cells, Share = Rate*2. Of Sheet1: Total = its three cells, Double = SUM(Total)*2. Of South:
    /// Total = its three cells, Rate = 2.
    /// </summary>
    static (Book B, Sheet South, Sheet East) Three()
    {
        var b = new Book();
        var south = b.W.AddSheet("South");
        var east = b.W.AddSheet("East");
        for (int r = 1; r <= 3; r++) { b.Set("A" + r, r); b.Set("A" + r, 10 * r, south); }
        b.W.DefineName("Rate", "0.5");
        b.W.DefineName("All", "Sheet1!$A$1:$A$3");
        b.W.DefineName("Share", "Rate*2");
        b.W.DefineName("Total", "Sheet1!$A$1:$A$3", b.S);
        // In a file Excel writes the worksheet where a name uses a worksheet's name, its own too.
        b.W.DefineName("Double", "SUM(Sheet1!Total)*2", b.S);
        b.W.DefineName("Total", "South!$A$1:$A$3", south);
        b.W.DefineName("Rate", "2", south);
        b.W.DefineName("Half", "Rate/2", south);
        b.W.DefineName("OwnHalf", "South!Rate/2", south);
        b.W.DefineName("SouthHalf", "South!Rate/2");
        b.W.DefineName("Bare", "SUM(Total)", south);
        return (b, south, east);
    }

    static void OfOneWorksheet()
    {
        var (b, south, east) = Three();
        b.F("C1", "=SUM(Total)").F("C2", "=Rate*10").F("C3", "=SUM(South!Total)").F("C4", "=SUM(All)").F("C5", "=SUM(Sheet1!Total)");
        b.F("C6", "=South!Rate*10").F("C7", "=Sheet1!Rate*10").F("C8", "=Double").F("C9", "=Share").F("C10", "=SUM(total)+SUM(TOTAL)");
        b.F("C1", "=SUM(Total)", south).F("C2", "=Rate*10", south).F("C3", "=SUM(Sheet1!Total)", south).F("C4", "=SUM(All)", south);
        b.F("C5", "=Sheet1!Double", south).F("C6", "=Share", south).F("C7", "=Double", south).F("C8", "=SUM('Sheet1'!Total)+SUM(south!total)", south);
        b.F("C9", "=Half", south).F("C10", "=OwnHalf", south).F("C11", "=SouthHalf+South!Half*10", east).F("C12", "=Bare", south).F("C13", "=OwnHalf*10+Half", south);
        b.F("C1", "=SUM(Total)", east).F("C2", "=Rate*10", east).F("C3", "=SUM(South!Total)+SUM(Sheet1!Total)", east);
        b.F("C4", "=SUM(East!Total)", east).F("C5", "=SUM(Nowhere!Total)", east).F("C6", "=Share", east);
        b.Calc();

        Is(b, "C1", b.S, 6, "the worksheet's own name");
        Is(b, "C2", b.S, 5, "the workbook's name, where the worksheet has none spelt so");
        Is(b, "C3", b.S, 60, "another worksheet's name, written with that worksheet");
        Is(b, "C4", b.S, 6, "a name of the workbook for a range");
        Is(b, "C5", b.S, 6, "the worksheet's own name, written with the worksheet");
        Is(b, "C6", b.S, 20, "another worksheet's own value");
        Is(b, "C7", b.S, 5, "the workbook's name written with a worksheet that has none spelt so");
        Is(b, "C8", b.S, 12, "a name of the worksheet that uses a name of the worksheet");
        Is(b, "C9", b.S, 1, "a name of the workbook that uses a name of the workbook");
        Is(b, "C10", b.S, 12, "names are found whatever the case of their letters");

        Is(b, "C1", south, 60, "South: the worksheet's own name, not the other worksheet's spelt the same");
        Is(b, "C2", south, 20, "South: the worksheet's own Rate goes before the workbook's");
        Is(b, "C3", south, 6, "South: Sheet1's name, written with Sheet1");
        Is(b, "C4", south, 6, "South: a name of the workbook");
        Is(b, "C5", south, 12, "South: inside a name of Sheet1, a name is Sheet1's");
        Is(b, "C6", south, 1, "South: inside a name of the workbook Rate is the workbook's, though South has a Rate of its own");
        IsError(b, "C7", south, ErrorCode.Name, "South: a name that belongs to Sheet1 alone is no name on South");
        Is(b, "C8", south, 66, "South: names written with worksheets, in quotation marks and in small letters");

        // As Excel reads a file (30 December 2026): inside the formula of a name, a name alone is always the workbook's.
        Is(b, "C9", south, 0.25, "South: inside a name of South too, Rate alone is the workbook's");
        Is(b, "C10", south, 1, "South: inside a name, South!Rate is South's");
        Is(b, "C11", east, 3.5, "East: the same two names, used on another worksheet");
        IsError(b, "C12", south, ErrorCode.Name, "South: inside a name, a name alone that only worksheets have is no name");
        Is(b, "C13", south, 10.25, "South: both in one formula");

        IsError(b, "C1", east, ErrorCode.Name, "East: a name that only other worksheets have is no name there");
        Is(b, "C2", east, 5, "East: the workbook's Rate");
        Is(b, "C3", east, 66, "East: two worksheets' names spelt the same, each written with its worksheet");
        NotCalculated(b, "C4", east, "East: a name written with a worksheet that has no such name, where the workbook has none either");
        NotCalculated(b, "C5", east, "East: a name written with a worksheet the workbook does not have");
        Is(b, "C6", east, 1, "East: a name of the workbook that uses Rate, where East has no Rate of its own");

        // A cell changes: what reads it through a name of a worksheet follows, and nothing else does.
        b.Set("A1", 11);
        b.Calc();
        Is(b, "C1", b.S, 16, "after Sheet1!A1 changed: the worksheet's own name");
        Is(b, "C8", b.S, 32, "after Sheet1!A1 changed: a name that uses the name");
        Is(b, "C3", south, 16, "after Sheet1!A1 changed: South reads Sheet1's name");
        Is(b, "C5", south, 32, "after Sheet1!A1 changed: South reads Sheet1's name inside a name");
        Is(b, "C1", south, 60, "after Sheet1!A1 changed: South's own name is as it was");
        Is(b, "C3", east, 76, "after Sheet1!A1 changed: East reads both");
        b.Set("A3", 300, south);
        b.Calc();
        Is(b, "C1", south, 330, "after South!A3 changed: South's own name");
        Is(b, "C3", b.S, 330, "after South!A3 changed: Sheet1 reads South's name");
        Is(b, "C1", b.S, 16, "after South!A3 changed: Sheet1's own name is as it was");

        var other = new Workbook();
        var foreign = other.AddSheet("Sheet1");
        bool refused = false;
        try { b.W.DefineName("Total", "1", foreign); } catch (ArgumentException) { refused = true; }
        T.True(refused, "a name for a worksheet of another workbook is refused");
    }

    static void Changes()
    {
        var (b, south, east) = Three();
        b.F("C1", "=SUM(Total)").F("C3", "=SUM(South!Total)").F("C4", "=Double");
        b.F("C1", "=SUM(Total)", south).F("C3", "=SUM(Sheet1!Total)", south);
        b.F("C3", "=SUM(South!Total)+SUM(Sheet1!Total)", east);
        b.Calc();

        // Two rows put in above the data of Sheet1: its name follows its cells, and so does what reads it from elsewhere.
        T.True(b.W.InsertRows(b.S, 0, 2) == null, "two rows put in at the top of Sheet1");
        b.Calc();
        T.Same(b.S.Names!["Total"], "Sheet1!$A$3:$A$5", "Sheet1's name after the rows");
        T.Same(south.Names!["Total"], "South!$A$1:$A$3", "South's name of the same spelling is as it was");
        Is(b, "C3", b.S, 6, "after the rows: the worksheet's own name");
        Is(b, "C6", b.S, 12, "after the rows: a name that uses the name");
        Is(b, "C3", south, 6, "after the rows: South reads Sheet1's name");
        Is(b, "C3", east, 66, "after the rows: East reads both");
        b.Set("A1", 1000);
        b.Calc();
        Is(b, "C3", b.S, 6, "a number above the name's cells is not in the name");
        b.Clear("A1");
        T.True(b.W.UndoStructure(b.S) == null, "the rows taken back");
        b.Calc();
        T.Same(b.S.Names!["Total"], "Sheet1!$A$1:$A$3", "Sheet1's name after the rows were taken back");
        Is(b, "C1", b.S, 6, "after the rows were taken back: the worksheet's own name");

        // Rows put in on South: only South's name moves.
        T.True(b.W.InsertRows(south, 1, 1) == null, "a row put into South's data");
        b.Calc();
        T.Same(south.Names!["Total"], "South!$A$1:$A$4", "South's name takes the new row in");
        T.Same(b.S.Names!["Total"], "Sheet1!$A$1:$A$3", "Sheet1's name is as it was");
        Is(b, "C1", south, 60, "South's total with an empty row in it");
        Is(b, "C3", b.S, 60, "Sheet1 reads South's name after South's rows moved");

        // South is renamed: what is written with its name reads the new name, and every value stays.
        T.True(b.W.RenameSheet(south, "Sud") == null, "South renamed");
        b.Calc();
        T.Same(south.Names!["Total"], "Sud!$A$1:$A$4", "the worksheet's own name reads the worksheet's new name");
        T.Same((b.S.GetFormula(2, 2) ?? "").TrimStart('='), "SUM(Sud!Total)", "a formula that names the worksheet before a name");
        Is(b, "C3", b.S, 60, "after the rename: Sheet1 reads the renamed worksheet's name");
        Is(b, "C1", south, 60, "after the rename: the worksheet's own name");
        Is(b, "C3", east, 66, "after the rename: East reads both");

        // The renamed worksheet goes out of the workbook and comes back: its names go and come with it.
        T.True(b.W.TakeOutSheet(south) == null, "the worksheet taken out");
        b.Calc();
        Value gone = b.V("C3", b.S);
        T.True(gone.Error is ErrorCode.Ref or ErrorCode.Unsupported, $"while the worksheet is out, what read its name has no number (got {Book.Show(gone)})");
        Is(b, "C1", b.S, 6, "while the worksheet is out: Sheet1's own name");
        T.True(b.W.PutBackSheet(south, 1) == null, "the worksheet put back");
        b.Calc();
        Is(b, "C3", b.S, 60, "after the worksheet came back: Sheet1 reads its name again");
        Is(b, "C1", south, 60, "after the worksheet came back: its own name");

        // Deleted for good: nothing reads its name any more, and the other worksheets' names stay.
        T.True(b.W.DeleteSheet(south) == null, "the worksheet deleted");
        b.Calc();
        gone = b.V("C3", b.S);
        T.True(gone.Error is ErrorCode.Ref or ErrorCode.Unsupported, $"after the worksheet was deleted, what read its name has no number (got {Book.Show(gone)})");
        gone = b.V("C3", east);
        T.True(gone.Error is ErrorCode.Ref or ErrorCode.Unsupported, $"after the worksheet was deleted, East's sum of both has no number (got {Book.Show(gone)})");
        Is(b, "C1", b.S, 6, "after the worksheet was deleted: Sheet1's own name");
        Is(b, "C4", b.S, 12, "after the worksheet was deleted: a name that uses Sheet1's name");
    }

    static void FormulasAndMoving()
    {
        var b = new Book();
        for (int r = 1; r <= 3; r++) b.Set("A" + r, r).Set("B" + r, 10 * r);
        b.Set("H12", 5).Set("I12", 6);
        b.W.DefineName("Grown", "OFFSET(Sheet1!$A$1,0,0,COUNTA(Sheet1!$A:$A),1)");
        b.W.DefineName("Twice", "=_xlfn.LAMBDA(_xlpm.x,_xlpm.x*2)");
        b.W.DefineName("Scaled", "=LAMBDA(x,x*Sheet1!$B$1)");
        b.W.DefineName("ColumnA", "Sheet1!$A:$A");
        b.W.DefineName("RowTwelve", "Sheet1!$12:$12");
        b.W.DefineName("Broken", "#REF!");
        // References without a dollar sign, each in its own kind of name.
        b.W.DefineName("Beside", "Sheet1!XFD1");
        b.W.DefineName("RowFree", "Sheet1!$A1");
        b.W.DefineName("ColumnFree", "Sheet1!A$1");
        b.W.DefineName("Block", "Sheet1!$A$1:A3");
        b.W.DefineName("Columns", "Sheet1!A:A");
        b.W.DefineName("ColumnsHalf", "Sheet1!$A:B");
        b.W.DefineName("Rows", "Sheet1!12:12");
        b.W.DefineName("RowsHalf", "Sheet1!12:$13");
        b.W.DefineName("ScaledFree", "=LAMBDA(x,x*Sheet1!B1)");
        b.W.DefineName("Outer", "Beside+1");
        b.W.DefineName("OuterFixed", "SUM(ColumnA)+1");
        // What the engine does not read.
        b.W.DefineName("Elsewhere", "[1]Sheet1!$A$1");
        b.W.DefineName("Both", "Sheet1!$A$1,Sheet1!$B$1");

        b.F("D1", "=SUM(Grown)").F("D2", "=Twice(A3)").F("D3", "=Scaled(A2)").F("D4", "=SUM(ColumnA)").F("D5", "=SUM(RowTwelve)");
        b.F("D6", "=Broken+1").F("D7", "=OuterFixed");
        b.F("E1", "=Beside*2").F("E2", "=RowFree").F("E3", "=ColumnFree").F("E4", "=SUM(Block)").F("E5", "=SUM(Columns)");
        b.F("E6", "=SUM(ColumnsHalf)").F("E7", "=SUM(Rows)").F("E8", "=SUM(RowsHalf)").F("E9", "=ScaledFree(A2)").F("E10", "=Outer");
        b.F("F1", "=Elsewhere+1").F("F2", "=SUM(Both)").F("F3", "=NoSuchName+1");
        // A typed cell under the formulas of column E: those that are not calculated could be arrays of any size, and
        // would cast their doubt down the column into row 12, which a name here reads (Calculator.SettleDoubt).
        b.Set("E11", "below");
        b.Calc();

        Is(b, "D1", b.S, 6, "a name for a range that grows with the data");
        Is(b, "D2", b.S, 6, "a name that is a function, as a file writes it");
        Is(b, "D3", b.S, 20, "a function of a name that reads a cell with dollar signs");
        Is(b, "D4", b.S, 6, "a name for a whole column with dollar signs");
        Is(b, "D5", b.S, 11, "a name for a whole row with dollar signs");
        IsError(b, "D6", b.S, ErrorCode.Ref, "a name whose cells are gone is #REF!, as the file says");
        Is(b, "D7", b.S, 7, "a name that uses a name with dollar signs");

        NotCalculated(b, "E1", b.S, "a name for the cell beside the one that uses it");
        NotCalculated(b, "E2", b.S, "a name whose row has no dollar sign");
        NotCalculated(b, "E3", b.S, "a name whose column has no dollar sign");
        NotCalculated(b, "E4", b.S, "a name for a range whose far corner has no dollar signs");
        NotCalculated(b, "E5", b.S, "a name for whole columns without dollar signs");
        NotCalculated(b, "E6", b.S, "a name for whole columns, one without a dollar sign");
        NotCalculated(b, "E7", b.S, "a name for whole rows without dollar signs");
        NotCalculated(b, "E8", b.S, "a name for whole rows, one without a dollar sign");
        NotCalculated(b, "E9", b.S, "a function of a name that reads a cell without dollar signs");
        NotCalculated(b, "E10", b.S, "a name that uses a name without dollar signs");
        T.True(b.W.NotCalculated.Contains(Parser.MovesWithCell), "the workbook's list says why");

        NotCalculated(b, "F1", b.S, "a name that reads another workbook");
        NotCalculated(b, "F2", b.S, "a name for two ranges at once");
        IsError(b, "F3", b.S, ErrorCode.Name, "a name the workbook does not have");

        // The data grows: the name that grows with it takes the new cell in.
        b.Set("A4", 4);
        b.Calc();
        Is(b, "D1", b.S, 10, "after a fourth number: the name that grows with the data");
        Is(b, "D4", b.S, 10, "after a fourth number: the whole column");
        NotCalculated(b, "E1", b.S, "after a fourth number: the name for the cell beside is still not worked out");

        // In a formula that is not an array formula the same names hold.
        var (row, col) = Book.At("G1");
        b.S.LoadFormula(row, col, "=SUM(Grown)+Twice(A3)", default, hasSaved: false, held: false, FormulaKind.Ordinary);
        (row, col) = Book.At("G2");
        b.S.LoadFormula(row, col, "=Beside*2", default, hasSaved: false, held: false, FormulaKind.Ordinary);
        b.Calc();
        Is(b, "G1", b.S, 16, "an ordinary formula with a name that grows and a name that is a function");
        NotCalculated(b, "G2", b.S, "an ordinary formula with a name for the cell beside");
    }
}
