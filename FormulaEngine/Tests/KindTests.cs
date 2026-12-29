using System.Text;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// How a formula is read by its kind. A file holds three kinds: the ordinary formula, the old array formula (entered
/// with Ctrl+Shift+Enter over a range that it fills exactly) and the dynamic array formula. They differ in what a range
/// means where one value is wanted. The expectations are Excel's rules; ListTests holds some 55,000 formulas to Excel's
/// own answers in the three kinds, and what follows here says the rules one by one.
/// </summary>
static class KindTests
{
    public static void All()
    {
        T.Run("ordinary formulas: a range gives the cell in the formula's row or column", OwnRowOrColumn);
        T.Run("ordinary formulas: totals, SUMPRODUCT, choices and lookups", InsideFunctions);
        T.Run("ordinary formulas: arrays, and lists where one value is taken", ArraysInOneCell);
        T.Run("ordinary formulas: what is not calculated", NotChecked);
        T.Run("ordinary formulas: names", Names);
        T.Run("a range that a function gives back, where a reference is needed", RangesGivenBack);
        T.Run("ordinary formulas: a column read at its own row is not a ring", NoFalseRing);
        T.Run("old array formulas fill exactly their range", OldArrays);
        T.Run("old array formulas from a file", OldArraysFromFile);
        T.Run("not calculated is never turned into a value", NeverSwallowed);
        T.Run("one value wanted, several given", SeveralForOne);
        T.Run("the same formula entered in three ways", ThreeWays);
        T.Run("the @ sign", At);
        T.Run("a long formula far from its cells", LongFormulaFarAway);
        T.Run("formula kinds from the reader's regions", FromRegions);
        T.Run("the range of a formula that is not read", UnreadRanges);
        T.Run("an array formula that cannot be worked out keeps its range", ArrayNotCalculated);
    }

    /// <summary>
    /// A dynamic array formula with a function this engine does not know. Its cells are never left behind as empty
    /// cells or as numbers: they hold the file's results for viewing only, or say not calculated, and a formula that
    /// reads one of them alone is not a result either.
    /// </summary>
    static void ArrayNotCalculated()
    {
        static FormulaSession Open(string cells, int lastRow = 1) => FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(
            "{\"id\":\"x\",\"name\":\"Arrays.xlsx\",\"sheets\":[{\"name\":\"S\",\"rows\":4,\"columns\":6,\"cells\":[" + cells +
            "],\"formulaRegions\":[{\"firstRow\":0,\"lastRow\":" + lastRow + ",\"firstColumn\":2,\"lastColumn\":2,\"arrayKind\":\"dynamic\"}]}],\"calculation\":{\"mode\":\"auto\",\"names\":[]}}"), out _)!;
        static void NotCalculated(Sheet sheet, string what, params (int Row, int Col)[] places)
        {
            foreach (var (row, col) in places)
            {
                var value = sheet.GetValue(row, col);
                T.True(value.IsError && value.Error == ErrorCode.Unsupported && !sheet.IsUsable(row, col), $"{what}: row {row + 1}, column {col + 1} is not calculated, and is not a value: {value}");
            }
        }
        const string numbers = """{"col":0,"row":0,"text":"1","kind":"number"},{"col":0,"row":1,"text":"2","kind":"number"},""";

        // Saved by Excel, with results.
        var session = Open(numbers + """
            {"col":2,"row":0,"text":"10","kind":"number","formula":"NOTKNOWNHERE(A1:A2)"},{"col":2,"row":1,"text":"20","kind":"number"},
            {"col":4,"row":0,"text":"21","kind":"number","formula":"C2+1"},{"col":4,"row":1,"text":"3","kind":"number","formula":"A1+A2"}
            """);
        var sheet = session.Workbook.Sheets[0];
        T.True(sheet.GetSpillSize(0, 2) == (2, 1) && sheet.GetState(1, 2).Spilled, "with results: the range is the formula's own");
        T.True(sheet.GetNumber(0, 2) == 10 && !sheet.IsUsable(0, 2) && sheet.GetNumber(1, 2) == 20 && !sheet.IsUsable(1, 2), "with results: the file's results, for viewing only");
        T.True(sheet.GetNumber(0, 4) == 21 && !sheet.IsUsable(0, 4), "with results: a formula that reads one of them is for viewing only");
        T.True(sheet.GetNumber(1, 4) == 3 && sheet.IsUsable(1, 4), "with results: a formula that reads none of them is confirmed");
        var answer = new System.Buffers.ArrayBufferWriter<byte>();
        session.Handle("""{"action":"edit","cells":[[0,0,0,1,5]]}"""u8, answer);
        string text = Encoding.UTF8.GetString(answer.WrittenSpan);
        // What the formula names has changed: the file's results no longer stand, and its second cell is not left empty.
        NotCalculated(sheet, "with results, after an edit", (0, 2), (1, 2), (0, 4));
        T.True(sheet.GetSpillSize(0, 2) == (2, 1) && text.Contains("\"arrays\":[[0,2,0,1,2]]") && text.Contains("\"formulas\":3"), "with results, after an edit: the range stays the formula's own: " + text);
        T.True(sheet.GetNumber(1, 4) == 7 && sheet.IsUsable(1, 4), "with results, after an edit: other formulas follow");

        // Saved by StatsDirect, which keeps no result of a formula: the file still names the range.
        session = Open(numbers + """
            {"col":2,"row":0,"text":"","kind":"blank","formula":"NOTKNOWNHERE(A1:A2)"},
            {"col":4,"row":0,"text":"","kind":"blank","formula":"C2+1"},{"col":4,"row":1,"text":"","kind":"blank","formula":"A1+A2"}
            """);
        sheet = session.Workbook.Sheets[0];
        NotCalculated(sheet, "without results", (0, 2), (1, 2), (0, 4));
        T.True(sheet.GetSpillSize(0, 2) == (2, 1) && sheet.GetNumber(1, 4) == 3 && sheet.IsUsable(1, 4), "without results: the range is the formula's own, and other formulas are worked out");

        // A formula that can be worked out takes the range of its result, whatever range the file named.
        session = Open(numbers + """
            {"col":2,"row":0,"text":"","kind":"blank","formula":"A1:A2*2"},
            {"col":4,"row":0,"text":"","kind":"blank","formula":"C2+1"},{"col":4,"row":1,"text":"","kind":"blank","formula":"C3+1"}
            """, lastRow: 2);
        sheet = session.Workbook.Sheets[0];
        T.True(sheet.GetNumber(0, 2) == 2 && sheet.GetNumber(1, 2) == 4 && sheet.IsUsable(0, 2) && sheet.IsUsable(1, 2), "worked out: the results");
        T.True(sheet.GetSpillSize(0, 2) == (2, 1) && !sheet.GetState(2, 2).Spilled && sheet.GetValue(2, 2).IsEmpty, "worked out: the range is that of the result, and the cell below is free");
        T.True(sheet.GetNumber(0, 4) == 5 && sheet.IsUsable(0, 4) && sheet.GetNumber(1, 4) == 1 && sheet.IsUsable(1, 4), "worked out: formulas that read the cells");
    }

    /// <summary>
    /// A data table, or an array formula this engine does not read, comes with the results Excel saved in its range.
    /// Nothing here works them out, so they are for viewing only, and so is whatever reads one of them. They never
    /// pass for numbers typed in, and they never turn into empty cells.
    /// </summary>
    static void UnreadRanges()
    {
        // The reader gives "=" for a data table, which has no text in the file; "unknown" is an array formula it could not
        // place. The third workbook is a data table as StatsDirect saves it: without any result.
        foreach (var (kind, formula, values) in new[] { ("dataTable", "=", true), ("unknown", "MMULT(A1:A2,A1)", true), ("dataTable", "=", false) })
        {
            string cells = (values ? """
                  {"col":0,"row":0,"text":"1","kind":"number"},{"col":0,"row":1,"text":"2","kind":"number"},
                  {"col":2,"row":0,"text":"10","kind":"number","formula":"FORMULA"},{"col":3,"row":0,"text":"20","kind":"number"},
                  {"col":2,"row":1,"text":"30","kind":"number"},{"col":3,"row":1,"text":"40","kind":"number"},
                  {"col":5,"row":0,"text":"100","kind":"number","formula":"SUM(C1:D2)"},
                  {"col":5,"row":1,"text":"41","kind":"number","formula":"D2+1"},
                  {"col":5,"row":2,"text":"3","kind":"number","formula":"A1+A2"}
                """ : """
                  {"col":0,"row":0,"text":"1","kind":"number"},{"col":0,"row":1,"text":"2","kind":"number"},
                  {"col":2,"row":0,"text":"","kind":"blank","formula":"FORMULA"},
                  {"col":5,"row":0,"text":"","kind":"blank","formula":"SUM(C1:D2)"},
                  {"col":5,"row":1,"text":"","kind":"blank","formula":"D2+1"},
                  {"col":5,"row":2,"text":"","kind":"blank","formula":"A1+A2"}
                """).Replace("FORMULA", formula);
            string reply = "{\"id\":\"x\",\"name\":\"Table.xlsx\",\"sheets\":[{\"name\":\"S\",\"rows\":3,\"columns\":6,\"cells\":[" + cells +
                "],\"formulaRegions\":[{\"firstRow\":0,\"lastRow\":1,\"firstColumn\":2,\"lastColumn\":3,\"arrayKind\":\"" + kind + "\"}]}],\"calculation\":{\"mode\":\"auto\",\"names\":[]}}";
            byte[] utf8 = Encoding.UTF8.GetBytes(reply);
            var session = FormulaSession.FromReaderReply(utf8, out _)!;
            var sheet = session.Workbook.Sheets[0];
            string what = kind + (values ? "" : " without results");
            (int, int)[] range = [(0, 2), (0, 3), (1, 2), (1, 3)];
            void NotCalculated(params (int Row, int Col)[] places)
            {
                foreach (var (row, col) in places)
                {
                    var value = sheet.GetValue(row, col);
                    T.True(value.IsError && value.Error == ErrorCode.Unsupported && !sheet.IsUsable(row, col), $"{what}: row {row + 1}, column {col + 1} is not calculated, and is not a value: {value}");
                }
            }
            T.Same(sheet.GetFormulaKind(0, 2), FormulaKind.NotRead, what + ": not read");
            T.True(sheet.GetSpillSize(0, 2) == (2, 2), what + ": its range is its own");
            T.True(sheet.GetState(0, 3).Spilled && sheet.GetState(1, 2).Spilled && !sheet.GetState(0, 2).Spilled, what + ": the cells of the range belong to the formula");
            T.Same(session.Differences, 0, what + ": nothing differs from the file");
            var (formulas, same) = SessionTests.BuilderAgainstJson(utf8);
            T.Same(formulas, 4, what + ": formulas handed over in memory");
            T.True(same, what + ": the cells handed over in memory give the same results and marks");
            var answer = new System.Buffers.ArrayBufferWriter<byte>();
            if (!values)
            {
                // Saved without results, the range is not four empty cells: a formula that reads one must not answer 1.
                NotCalculated(range);
                NotCalculated((0, 5), (1, 5));
                T.True(sheet.GetNumber(2, 5) == 3 && sheet.IsUsable(2, 5), what + ": a formula that reads none of them is worked out");
                // The page may tell of such a formula again, with its range (an edit taken back).
                session.Handle("""{"action":"edit","cells":[[0,7,0,0,null,null,"=","n",2,2]]}"""u8, answer);
                string told = Encoding.UTF8.GetString(answer.WrittenSpan);
                T.True(sheet.GetSpillSize(0, 7) == (2, 2) && told.Contains("[0,7,0,2,2]"), what + ": told by an edit, the range is the formula's own: " + told);
                NotCalculated((0, 7), (0, 8), (1, 7), (1, 8));
                continue;
            }
            foreach (var (row, col, saved) in ((int, int, double)[])[(0, 2, 10), (0, 3, 20), (1, 2, 30), (1, 3, 40)])
                T.True(!sheet.IsUsable(row, col) && sheet.GetNumber(row, col) == saved, $"{what}, row {row + 1}, column {col + 1}: the file's result, for viewing only");
            T.True(!sheet.IsUsable(0, 5) && sheet.GetNumber(0, 5) == 100, what + ": a total over the results is for viewing only");
            T.True(!sheet.IsUsable(1, 5) && sheet.GetNumber(1, 5) == 41, what + ": and so is a formula that reads one of them");
            T.True(sheet.IsUsable(2, 5), what + ": a formula that reads none of them is confirmed");
            session.Handle("""{"action":"all"}"""u8, answer);
            string all = Encoding.UTF8.GetString(answer.WrittenSpan);
            T.True(all.Contains("""{"s":0,"r":1,"c":3,"n":40,"preview":true,"saved":true,"spill":true}"""), what + ": a cell of the range is listed as the file's result, not confirmed: " + all);
            T.True(all.Contains("""{"s":0,"r":2,"c":5,"n":3}"""), what + ": a confirmed result carries no mark");

            answer = new System.Buffers.ArrayBufferWriter<byte>();
            session.Handle("""{"action":"edit","cells":[[0,0,0,1,5]]}"""u8, answer);
            string text = Encoding.UTF8.GetString(answer.WrittenSpan);
            T.True(sheet.GetNumber(2, 5) == 7 && sheet.IsUsable(2, 5), what + ": a formula that is read follows the edit");
            T.True(sheet.GetSpillSize(0, 2) == (2, 2) && text.Contains("\"arrays\":[[0,2,0,2,2]]"), what + ": the range stays its own, and the answer names it: " + text);
            if (kind == "dataTable")
            {
                // Nothing says what a data table reads, so its results stay as the file had them, marked as such.
                T.True(sheet.GetNumber(1, 3) == 40 && !sheet.IsUsable(1, 3) && sheet.GetNumber(0, 5) == 100 && !sheet.IsUsable(0, 5), "a data table's results stay, for viewing only");
                continue;
            }
            // A cell this formula names has changed: the file's results no longer stand, and none of them is left behind as a value.
            NotCalculated(range);
            NotCalculated((0, 5), (1, 5));
        }
    }

    /// <summary>A1:A10 holds 1 to 10 and B1:B10 holds 10 to 100.</summary>
    static Book Data()
    {
        var b = new Book();
        for (int r = 1; r <= 10; r++) b.Set("A" + r, r).Set("B" + r, 10 * r);
        return b;
    }

    static void Ordinary(Book b, string at, string formula)
    {
        var (r, c) = Book.At(at);
        b.S.LoadFormula(r, c, formula, default, hasSaved: false, held: false, FormulaKind.Ordinary);
    }

    static void Old(Book b, string at, string formula, int rows, int cols)
    {
        var (r, c) = Book.At(at);
        b.S.LoadFormula(r, c, formula, default, hasSaved: false, held: false, FormulaKind.Fixed, rows, cols);
    }

    static void NotCalculated(Book b, string at, string? what = null)
    {
        b.Error(at, ErrorCode.Unsupported, what);
        T.True(!b.Usable(at), (what ?? at) + ": not calculated is never usable");
    }

    static void OwnRowOrColumn()
    {
        var b = Data();
        for (int c = 0; c < 10; c++) b.S.SetNumber(19, c, 100 + c);          // A20:J20 holds 100 to 109
        Ordinary(b, "D3", "=A1:A10"); Ordinary(b, "D4", "=A1:A10*2"); Ordinary(b, "D12", "=A1:A10"); Ordinary(b, "E5", "=A:A*2");
        Ordinary(b, "E6", "=-A1:A10"); Ordinary(b, "E7", "=A1:A10%"); Ordinary(b, "F2", "=A1:A10+B1:B10"); Ordinary(b, "C22", "=A20:J20");
        Ordinary(b, "L22", "=A20:J20"); Ordinary(b, "D1", "=A1:B10"); Ordinary(b, "F8", "=A1:A10&\"x\""); Ordinary(b, "F9", "=A1:A10=B1:B10/10");
        Ordinary(b, "G4", "=ABS(A1:A10-5)"); Ordinary(b, "G10", "=LEN(A1:A10)"); Ordinary(b, "G5", "=IF(A1:A10>5,\"big\",\"small\")");
        Ordinary(b, "G6", "=IF(A1:A10>5,\"big\",\"small\")"); Ordinary(b, "H3", "=ROW(A1:A10)"); Ordinary(b, "H4", "=COLUMN(B1:D1)");
        Ordinary(b, "H5", "=(A1:A10)"); Ordinary(b, "H6", "=ISNUMBER(A1:A10)"); Ordinary(b, "H7", "=NOT(A1:A10>3)"); Ordinary(b, "H8", "=ROUND(B1:B10/A1:A10,0)");
        b.Calc();
        b.Number("D3", 3, "a column gives the cell in the formula's row");
        b.Number("D4", 8); b.Error("D12", ErrorCode.Value, "a row the range does not reach"); b.Number("E5", 10, "a whole column");
        b.Number("E6", -6); b.Near("E7", 0.07); b.Number("F2", 22); b.Number("C22", 102, "a row gives the cell in the formula's column");
        b.Error("L22", ErrorCode.Value, "a column the range does not reach"); b.Error("D1", ErrorCode.Value, "a block has no one cell");
        b.Text("F8", "8x"); b.Logical("F9", true); b.Number("G4", 1); b.Number("G10", 2); b.Text("G5", "small"); b.Text("G6", "big");
        b.Number("H3", 1, "ROW of a range gives its first row"); b.Number("H4", 2, "COLUMN of a range gives its first column");
        b.Number("H5", 5); b.Logical("H6", true); b.Logical("H7", false); b.Number("H8", 10);
        foreach (string at in (string[])["D3", "D4", "E5", "E6", "E7", "F2", "C22", "F8", "F9", "G4", "G10", "G5", "G6", "H3", "H4", "H5", "H6", "H7", "H8"])
            T.True(b.Usable(at), at + " is calculated and may enter an analysis");
        T.True(!b.State("D3").Spilled && b.S.GetSpillSize(2, 3) == null, "an ordinary formula fills no cell but its own");
        b.Empty("D5", "nothing below an ordinary formula");

        // The same formulas as dynamic array formulas answer for every cell of the range.
        b.F("N1", "=A1:A10*2").F("P3", "=ROW(A1:A10)");
        b.Calc();
        b.Number("N10", 20); b.Number("P12", 10);
        T.Same(b.S.GetSpillSize(0, 13), (10, 1), "a dynamic formula fills the cells below");

        // An edit: only the cell read is the formula's input.
        b.Set("A4", 40);
        T.Same(b.Calc() >= 1, true, "the formula that reads A4 is worked out again");
        b.Number("D4", 80); b.Number("D3", 3);
    }

    static void InsideFunctions()
    {
        var b = Data();
        b.Set("K2", 2).Set("K3", 5).Set("K4", 9);
        Ordinary(b, "D3", "=SUM(A1:A10)"); Ordinary(b, "D4", "=SUM(A1:A10*2)"); Ordinary(b, "D5", "=SUM(A1:A10*B1:B10)"); Ordinary(b, "D6", "=SUMPRODUCT(A1:A10,B1:B10)");
        Ordinary(b, "D7", "=SUMPRODUCT(A1:A10*B1:B10)"); Ordinary(b, "D8", "=SUMPRODUCT((A1:A10>5)*B1:B10)"); Ordinary(b, "D9", "=SUMPRODUCT(--(A1:A10>5))");
        Ordinary(b, "E2", "=SUM(ROW(A1:A10))"); Ordinary(b, "E3", "=SUMPRODUCT(ROW(A1:A10))"); Ordinary(b, "E7", "=SUM(IF(A1:A10>5,B1:B10,0))");
        Ordinary(b, "E4", "=SUM(IF(A1:A10>5,B1:B10,0))"); Ordinary(b, "E5", "=MAX(A1:A10*2)"); Ordinary(b, "E6", "=MEDIAN(ABS(A1:A10-5))");
        Ordinary(b, "F3", "=VLOOKUP(K1:K10,A1:B10,2,FALSE)"); Ordinary(b, "F4", "=INDEX(B1:B10,A1:A10)"); Ordinary(b, "F6", "=MATCH(A1:A10,A1:A10,0)");
        Ordinary(b, "F2", "=LARGE(B1:B10,A1:A10)"); Ordinary(b, "G3", "=COUNTIF(A1:A10,K1:K10)"); Ordinary(b, "G4", "=INDEX(A1:B10,0,2)");
        Ordinary(b, "G5", "=OFFSET(A1,0,1,10,1)"); Ordinary(b, "G6", "=CHOOSE(2,A1:A10,B1:B10)"); Ordinary(b, "G7", "=SUM(CHOOSE(2,A1:A10,B1:B10))");
        Ordinary(b, "G2", "=IFERROR(A1:A10/0,\"none\")"); Ordinary(b, "H3", "=AND(A1:A10>0)"); Ordinary(b, "H4", "=AND(A1:A10>3)"); Ordinary(b, "H2", "=OR(A1:A10>9)");
        Ordinary(b, "H5", "=SUM(INDEX(A1:B10,0,2))"); Ordinary(b, "H6", "=AVERAGE(A1:A10,B1:B10)"); Ordinary(b, "H7", "=SUMPRODUCT(MAX((A1:A10>5)*B1:B10))");
        Ordinary(b, "H9", "=SUM({1,2,3})"); Ordinary(b, "H10", "=VLOOKUP(2,{1,\"a\";2,\"b\"},2,FALSE)");
        b.F("I4", "=AND(A1:A10>3)").F("I2", "=OR(A1:A10>9)").F("I5", "=MAX(A1:A10*2)").F("I6", "=SUM(ROW(A1:A10))").F("I7", "=SUM(A1:A10*2)");
        b.Calc();
        b.Number("D3", 55, "a total reads the whole range");
        b.Number("D4", 8, "a product inside a total is one product, of the cell in the formula's row");
        b.Number("D5", 250); b.Number("D6", 3850); b.Number("D7", 3850, "SUMPRODUCT works with whole ranges"); b.Number("D8", 400); b.Number("D9", 5);
        b.Number("E2", 1, "ROW of a range inside a total is its first row"); b.Number("E3", 55, "and inside SUMPRODUCT every row");
        b.Number("E7", 550, "IF gives back the range, and the total reads all of it"); b.Number("E4", 0); b.Number("E5", 10); b.Number("E6", 1);
        b.Number("F3", 50, "the lookup value is the cell in the formula's row"); b.Number("F4", 40); b.Number("F6", 6); b.Number("F2", 90);
        b.Number("G3", 1); b.Number("G4", 40, "a range that a function gives back shows the cell in the formula's row"); b.Number("G5", 50); b.Number("G6", 60);
        b.Number("G7", 550); b.Text("G2", "none"); b.Logical("H3", true); b.Logical("H4", true); b.Logical("H2", false);
        b.Number("H5", 550); b.Near("H6", 30.25); b.Number("H7", 100); b.Number("H9", 6);
        b.Text("H10", "b");
        b.Logical("I4", false, "as a dynamic formula AND reads every row"); b.Logical("I2", true); b.Number("I5", 20); b.Number("I6", 55); b.Number("I7", 110);
        foreach (string at in (string[])["D3", "D4", "D5", "D6", "D7", "D8", "D9", "E2", "E3", "E7", "E4", "E5", "E6", "F3", "F4", "F6", "F2", "G3", "G4", "G5", "G6", "G7", "G2", "H3", "H5", "H7", "H9"])
            T.True(b.Usable(at), at + " is calculated");
        Ordinary(b, "J3", "=SUMIFS(B1:B10,A1:A10,K1:K10)");
        b.Calc();
        b.Number("J3", 50, "the criterion is the cell in the formula's row");
    }

    /// <summary>
    /// Readings that have not been checked against Excel here. Each must come out as not calculated, in a formula with
    /// no saved result as much as in one whose saved result is kept for viewing.
    /// </summary>
    static void NotChecked()
    {
        var b = Data();
        string[] formulas =
        [
            "=SUMPRODUCT(SUBTOTAL(9,OFFSET(B1,{0;1;2},0)))", "=SUMPRODUCT(N(OFFSET(B1,{0;2;4},0)))", "=SUM((A1:A3,A5))", "=GCD(\"1/1/2020\",4)",
        ];
        for (int i = 0; i < formulas.Length; i++) Ordinary(b, "D" + (i + 1), formulas[i]);
        b.Calc();
        for (int i = 0; i < formulas.Length; i++) NotCalculated(b, "D" + (i + 1), formulas[i]);
        b.Empty("E1", "nothing is filled beside a formula that is not calculated");
        T.True(b.W.NotCalculated.Count > 0, "the workbook says what it did not calculate");

        // With the file's result: it stays, for viewing only, and is no difference.
        var f = new Book();
        f.W.BeginLoad();
        for (int r = 1; r <= 10; r++) f.Set("A" + r, r).Set("B" + r, 10 * r);
        f.S.LoadFormula(0, 3, "=SUM((B1:B3,B5))", Value.Num(110), hasSaved: true, held: false, FormulaKind.Ordinary);
        f.S.LoadFormula(1, 3, "=GCD(\"1/1/2020\",4)", Value.Num(1), hasSaved: true, held: false, FormulaKind.Ordinary);
        f.W.EndLoad();
        T.Same(f.W.VerifySaved().Count, 0, "what is not calculated is not judged");
        f.Calc();
        f.Number("D1", 110); f.Number("D2", 1);
        T.True(!f.Usable("D1") && f.State("D1").Preview && f.State("D1").FromFile && !f.State("D1").Held, "the file's result is shown for viewing only");
        // Something it reads changes: there is no result to show any more.
        f.Set("B1", 1000);
        f.Calc();
        NotCalculated(f, "D1", "after an edit");
        f.Number("D2", 1, "a formula that reads no cell keeps the file's result");
    }

    /// <summary>
    /// An array worked out by an ordinary formula shows its first value; a list where a function takes one value is
    /// answered for each; a range where one value is taken is read in the formula's own row. Excel's answers (28 and 29
    /// December 2026) for formulas of these forms.
    /// </summary>
    static void ArraysInOneCell()
    {
        var b = Data();
        (string Formula, Value Answer)[] cases =
        [
            ("={1,2,3}", Value.Num(1)), ("=SUM({1,2,3}*2)", Value.Num(12)), ("=A1={1,2,3}", Value.Bool(true)), ("=ABS({1,-2})", Value.Num(1)),
            ("=SUM(LARGE(B1:B10,{1,2,3}))", Value.Num(270)), ("=LOOKUP(2,1/(A1:A10>0),B1:B10)", Value.Num(100)), ("=TRANSPOSE(A1:A3)", Value.Err(ErrorCode.Value)),
            ("=SORT(A1:A10)", Value.Num(1)), ("=+A1:A10", Value.Num(9)), ("=N(A1:A10)", Value.Num(1)), ("=T(A1:A10)", Value.Str("")), ("=IFERROR(A1:A10,0)", Value.Num(0)),
            ("=IFNA(A1:A10,0)", Value.Err(ErrorCode.Value)), ("=SUMPRODUCT(IF(A1:A10>5,B1:B10,0))", Value.Err(ErrorCode.Value)), ("=TYPE(A1:A10)", Value.Num(16)),
            ("=SUM(COUNTIF(A1:A10,{1,4,9}))", Value.Num(3)), ("=MATCH(1,(A1:A10>5)*(B1:B10>70),0)", Value.Err(ErrorCode.Value)),
            // Of a list of columns VLOOKUP takes the first here; LARGE takes a range of places whole inside SUMPRODUCT.
            ("=SUM(VLOOKUP(2,A1:B10,{1,2},FALSE))", Value.Num(2)), ("=SUMPRODUCT(LARGE(B1:B10,ROW(A1:A3)))", Value.Num(270)), ("=SEQUENCE(3)", Value.Num(1)),
            ("=IF({1,0},A1,B1)", Value.Num(1)), ("=COUNTIF(A1:A10,\">\"&{2,5})", Value.Num(8)), ("=INDEX(B1:B10,{1,2})", Value.Num(10)),
        ];
        for (int i = 0; i < cases.Length; i++) Ordinary(b, "D" + (i + 1), cases[i].Formula);
        b.Calc();
        for (int i = 0; i < cases.Length; i++)
        {
            string at = "D" + (i + 1);
            Value answer = cases[i].Answer;
            if (answer.IsError) b.Error(at, answer.Error, cases[i].Formula);
            else if (answer.IsText) b.Text(at, answer.Text!, cases[i].Formula);
            else if (answer.IsBoolean) b.Logical(at, answer.Boolean, cases[i].Formula);
            else b.Number(at, answer.Number, cases[i].Formula);
            T.True(b.Usable(at) != answer.IsError, $"{cases[i].Formula}: a value may be used, an error may not");
        }
        b.Empty("E1", "nothing is filled beside an ordinary formula");
    }

    static void Names()
    {
        var b = Data();
        b.W.DefineName("Amount", "Sheet1!$B:$B");
        b.W.DefineName("Block", "Sheet1!$A$1:$B$10");
        b.W.DefineName("Rate", "Sheet1!$A$2/2");
        b.W.DefineName("Doubled", "Sheet1!$A$1:$A$10*2");
        b.W.DefineName("Filled", "OFFSET(Sheet1!$A$1,0,0,COUNTA(Sheet1!$A:$A),1)");
        b.W.DefineName("Three", "3");
        Ordinary(b, "D4", "=Amount*2"); Ordinary(b, "D5", "=SUM(Amount)"); Ordinary(b, "D6", "=VLOOKUP(3,Block,2,FALSE)"); Ordinary(b, "D7", "=A3*Rate");
        Ordinary(b, "D8", "=SUM(Doubled)"); Ordinary(b, "D9", "=SUM(Filled)"); Ordinary(b, "D10", "=Filled*2"); Ordinary(b, "E4", "=Amount"); Ordinary(b, "E5", "=Three*Amount");
        Ordinary(b, "E6", "=Doubled");
        b.F("F8", "=SUM(Doubled)");
        b.Calc();
        b.Number("D4", 80, "a name for a column is read as the column would be"); b.Number("D5", 550); b.Number("D6", 30); b.Number("D7", 3);
        b.Number("D8", 110, "a name that is a formula over a range is worked out as an array"); b.Number("E6", 2, "and shows its first value");
        b.Number("D9", 55, "a name that is a formula and gives a range"); b.Number("D10", 20, "and that range read at the formula's row");
        b.Number("E4", 40); b.Number("E5", 150);
        b.Number("F8", 110, "in a dynamic formula the name answers for every cell");
        foreach (string at in (string[])["D4", "D5", "D6", "D7", "D8", "E4", "E5", "E6"]) T.True(b.Usable(at), at + ": calculated");
    }

    /// <summary>
    /// A function that needs a reference (COUNTIF, SUMIF and their kin, ROW, COLUMN, OFFSET, COUNTBLANK, ISFORMULA, the
    /// functions of two ranges side by side) is given what another function hands back: OFFSET, INDEX, IF, or a name
    /// whose formula is one of these, as a workbook's ranges that grow with the data are. A range of several cells is
    /// a reference there, as in Excel, and so is one cell. Neither is ever #VALUE!, which is what an array worked out
    /// in the formula gives.
    /// </summary>
    static void RangesGivenBack()
    {
        var b = Data();
        b.W.DefineName("Filled", "OFFSET(Sheet1!$A$1,0,0,COUNTA(Sheet1!$A:$A),1)");
        b.W.DefineName("Paid", "OFFSET(Sheet1!$B$1,0,0,COUNTA(Sheet1!$A:$A),1)");
        Ordinary(b, "D1", "=COUNTIF(Filled,\">5\")"); Ordinary(b, "D2", "=SUMIF(Filled,\">5\",Paid)"); Ordinary(b, "D3", "=COUNTIFS(Filled,\">5\",Paid,\"<100\")");
        Ordinary(b, "D4", "=SUMIFS(Paid,Filled,\">=9\")"); Ordinary(b, "D5", "=AVERAGEIF(OFFSET(A1,0,0,4,1),\">1\")"); Ordinary(b, "D6", "=COUNTBLANK(OFFSET(A1,8,0,4,1))");
        Ordinary(b, "D7", "=ROW(OFFSET(A1,4,0,3,1))"); Ordinary(b, "D8", "=SUM(OFFSET(INDEX(A1:B10,0,2),1,0,2,1))"); Ordinary(b, "D9", "=COUNTIF(IF(A1=1,A1:A10,B1:B10),\">5\")");
        Ordinary(b, "D10", "=ISFORMULA(OFFSET(D1,0,0,2,1))"); Ordinary(b, "D11", "=SLOPE(Paid,Filled)"); Ordinary(b, "D12", "=COLUMN(INDEX(A1:B10,0,2))");
        Ordinary(b, "E1", "=ROW(OFFSET(A1,4,0))"); Ordinary(b, "E2", "=COUNTIF(INDEX(A1:A10,3),3)"); Ordinary(b, "E3", "=SUMIF(A1:A10,\">5\",IF(A1=1,B1))");
        b.F("F1", "=COUNTIF(Filled,\">5\")"); b.F("F2", "=SUMIF(OFFSET(A1,0,0,10,1),\">5\",OFFSET(B1,0,0,10,1))"); b.F("F3", "=SUM(ROW(OFFSET(A1,4,0,3,1)))");
        b.F("F4", "=ROW(OFFSET(A1,4,0))"); b.F("F5", "=COUNTIF(A1:A10*1,\">5\")"); b.F("F6", "=ROW(#REF!)"); b.F("F7", "=MAXIFS(Paid,Filled,\"<4\")");
        b.F("F8", "=COUNTIF(CHOOSE(2,A1:A10,B1:B10),\">55\")"); b.F("F9", "=SUM(OFFSET(Filled,1,0,2,1))");
        b.Calc();
        b.Number("D1", 5, "COUNTIF of a name that is OFFSET"); b.Number("D2", 400, "SUMIF of two such names"); b.Number("D3", 4); b.Number("D4", 190);
        b.Number("D5", 3); b.Number("D6", 2, "COUNTBLANK of what OFFSET gives"); b.Number("D7", 5, "ROW of it, in an ordinary formula the first row");
        b.Number("D8", 50, "OFFSET from the column INDEX gives"); b.Number("D9", 5, "COUNTIF of the range IF chooses"); b.Logical("D10", true); b.Number("D11", 10);
        b.Number("D12", 2);
        b.Number("E1", 5, "one cell from OFFSET"); b.Number("E2", 1, "one cell from INDEX"); b.Number("E3", 400, "one cell from IF, the first of those summed");
        b.Number("F1", 5); b.Number("F2", 400); b.Number("F3", 18, "ROW of it in a dynamic formula answers for each row");
        b.Number("F4", 5);
        b.Error("F5", ErrorCode.Value, "an array worked out in the formula is no reference"); b.Error("F6", ErrorCode.Ref, "a lost reference stays #REF!");
        b.Number("F7", 30); b.Number("F8", 5); b.Number("F9", 5);
        foreach (string at in (string[])["D1", "D2", "D3", "D4", "D5", "D6", "D7", "D8", "D9", "D10", "D11", "D12", "E1", "E2", "E3", "F1", "F2", "F3", "F4", "F7", "F8", "F9"])
            T.True(b.Usable(at), at + " is calculated");
        // The names grow with the data.
        b.Set("A11", 11).Set("B11", 110);
        b.Calc();
        b.Number("D1", 6, "a value added below is counted"); b.Number("D2", 510); b.Number("D11", 10); b.Number("F1", 6);
    }

    /// <summary>
    /// A column of formulas that each read one cell of another column, which in turn reads the row above: read as a
    /// whole, the two columns would lean on each other. An ordinary formula reads one cell, and waits for that cell alone.
    /// </summary>
    static void NoFalseRing()
    {
        string[] readers = ["=Next+1", "=$Q:$Q+1", "=ABS(Q:Q)+1", "=IF(Q:Q>0,Q:Q+1,0)", "=SUM(Q:Q+1)", "=STANDARDIZE(Q:Q,-1,1)", "=Q1:Q200+1"];
        foreach (string reader in readers)
        {
            var b = new Book();
            b.W.DefineName("Next", "Sheet1!$Q:$Q");
            b.Set("Q1", 1);
            const int rows = 200;
            for (int r = 1; r <= rows; r++)
            {
                Ordinary(b, "P" + r, reader);
                if (r > 1) Ordinary(b, "Q" + r, "=P" + (r - 1) + "*2");
            }
            b.Calc();
            // P1 = 2, and each row doubles the one above and adds 1: P(r) = 3 * 2^(r-1) - 1.
            b.Number("P1", 2, reader); b.Number("P2", 5, reader); b.Number("P4", 23, reader); b.Number("P50", 3 * Math.Pow(2, 49) - 1, reader);
            T.True(b.Usable("P" + rows) && b.V("P" + rows).IsNumber, reader + ": the foot of the chain is calculated");
            // An edit at the head runs down both columns.
            b.Set("Q1", 2);
            b.Calc();
            b.Number("P3", 15, reader + " after an edit");
        }
        // A formula that does read its own cell through the range is a ring, as in Excel.
        var ring = new Book();
        ring.Set("A1", 1);
        Ordinary(ring, "A3", "=A1:A10+1");
        ring.Calc();
        ring.Error("A3", ErrorCode.Circular, "the cell in the formula's own row is the formula");
    }

    static void OldArrays()
    {
        var b = new Book();
        b.Set("A1", 1).Set("A2", 2).Set("A3", 3).Set("B1", 4).Set("B2", 5).Set("B3", 6);
        Old(b, "D1", "=A1:A3*2", 3, 1); Old(b, "E1", "=SUM(A1:A3*B1:B3)", 1, 1); Old(b, "F1", "=A1:A3*2", 5, 1); Old(b, "H1", "=A1:A3*2", 3, 2);
        Old(b, "K1", "=TRANSPOSE(A1:A3)", 2, 3); Old(b, "O1", "=10", 2, 2); Old(b, "R1", "=A1:A3*2", 2, 1); Old(b, "S1", "=NOSUCH(A1:A3)", 3, 1);
        Old(b, "U1", "=A1:A3*2", 1, 1); Old(b, "V1", "=SUM(ROW(A1:A3))", 1, 1); Old(b, "W1", "=A1:A3*B1:B3", 3, 1);
        b.Calc();
        b.Number("D1", 2); b.Number("D2", 4); b.Number("D3", 6); b.Empty("D4");
        T.Same(b.S.GetSpillSize(0, 3), (3, 1), "the range the file named");
        b.Number("E1", 32, "an array formula in one cell works through the ranges");
        b.Number("F3", 6); b.Error("F4", ErrorCode.NA, "a cell of the range beyond the result"); b.Error("F5", ErrorCode.NA); b.Empty("F6");
        b.Number("H3", 6); b.Number("I1", 2, "a column is repeated across the range"); b.Number("I3", 6);
        b.Number("K1", 1); b.Number("M1", 3); b.Number("K2", 1, "a row is repeated down the range"); b.Number("M2", 3);
        b.Number("O1", 10); b.Number("P2", 10, "one value fills the range");
        b.Number("R1", 2); b.Number("R2", 4); b.Empty("R3", "a result longer than the range stops at the range");
        NotCalculated(b, "S1"); NotCalculated(b, "S2", "every cell of the range says so"); NotCalculated(b, "S3");
        b.Number("U1", 2, "the first value"); b.Number("V1", 6); b.Number("W3", 18);
        T.True(b.Usable("D2") && b.Usable("E1") && b.Usable("H3") && b.Usable("O1") && b.Usable("W2"), "calculated");
        T.True(b.State("D2").Spilled && b.State("F5").Spilled && !b.State("D1").Spilled, "the cells of the range belong to the formula");

        // An edit runs through them, and the range stays the range.
        b.Set("A2", 20).Clear("A3");
        b.Calc();
        b.Number("D2", 40); b.Number("D3", 0, "an empty cell counts as 0"); b.Number("E1", 104); b.Number("I2", 40); b.Number("L1", 20); b.Number("L2", 20);
        T.Same(b.S.GetSpillSize(0, 5), (5, 1), "still five cells");
        // A range too large to hold as an array, or one that runs off the sheet, is not read.
        Old(b, "Y1", "=A1:A3", 1048576, 2); Old(b, "XFD1", "=A1:A3", 1, 2);
        b.Calc();
        NotCalculated(b, "Y1"); NotCalculated(b, "XFD1");
        T.True(b.S.GetFormulaKind(0, 24) == FormulaKind.NotRead && b.S.GetFormulaKind(0, 3) == FormulaKind.Fixed, "the kind the engine holds");
        // Nor is one whose range is not its own to fill: another formula stands in it.
        var taken = new Book();
        taken.Set("A1", 1).Set("A2", 2).Set("A3", 3).F("D2", "=A2*10");
        Old(taken, "D1", "=A1:A3*2", 3, 1);
        taken.Calc();
        NotCalculated(taken, "D1", "an old array formula over another formula");
        taken.Number("D2", 20, "the formula that stood in the range stays"); taken.Empty("D3", "and nothing is filled");
        T.True(taken.S.GetFormulaKind(0, 3) == FormulaKind.NotRead && taken.S.GetSpillSize(0, 3) == null, "not read");
    }

    static void OldArraysFromFile()
    {
        Book Make(double last, Value saved, int rows = 3)
        {
            var f = new Book();
            f.W.BeginLoad();
            f.Set("A1", 1).Set("A2", 2).Set("A3", 3).Set("D2", 4).Set("D3", last);
            f.S.LoadFormula(0, 3, "=A1:A3*2", saved, hasSaved: true, held: false, FormulaKind.Fixed, rows, 1);
            f.S.LoadFormula(0, 5, "=SUM(A1:A3*2)", Value.Num(12), hasSaved: true, held: false, FormulaKind.Fixed, 1, 1);
            f.S.LoadFormula(1, 6, "=SUM(A1:A3*2)", Value.Num(4), hasSaved: true, held: false, FormulaKind.Ordinary);
            f.W.EndLoad();
            f.Calc();
            return f;
        }
        var b = Make(6, Value.Num(2));
        T.Same(b.W.VerifySaved().Count, 0, "the file's values agree");
        T.True(b.Usable("D1") && b.Usable("D2") && b.Usable("D3") && b.Usable("F1") && b.Usable("G2"), "confirmed, the cells of the range with their formula");
        T.True(b.State("D3").Spilled && b.State("D3").FromFile, "the cells belong to the formula");
        b.Set("A3", 30);
        b.Calc();
        b.Number("D3", 60); b.Number("F1", 66); b.Number("G2", 4, "the ordinary formula reads A2 alone");

        // A cell of the range that differs puts the formula on hold; the file's values stay.
        var d = Make(7, Value.Num(2));
        var differences = d.W.VerifySaved();
        T.Same(differences.Count, 1, "one difference");
        T.True(differences[0].Row == 0 && differences[0].Col == 3 && differences[0].AtRow == 2, "reported at the formula, found in its third cell");
        T.True(d.State("D1").Held && !d.Usable("D3") && d.V("D3").Number == 7, "on hold with the file's values");

        // The same formula text saved as an ordinary formula with the array formula's result: a difference, not a pass.
        var w = new Book();
        w.W.BeginLoad();
        w.Set("A1", 1).Set("A2", 2).Set("A3", 3);
        w.S.LoadFormula(1, 6, "=SUM(A1:A3*2)", Value.Num(12), hasSaved: true, held: false, FormulaKind.Ordinary);
        w.W.EndLoad();
        w.Calc();
        T.Same(w.W.VerifySaved().Count, 1, "12 is the array formula's result; the ordinary formula's is 4");
        T.True(w.State("G2").Held, "on hold");
    }

    /// <summary>
    /// A1 holds a text that Excel reads as a number in one region and not in another, so nothing that uses it as a
    /// number is calculated here. Whatever the formula then does with it, the formula is not calculated.
    /// </summary>
    static void NeverSwallowed()
    {
        var b = new Book();
        b.Set("A1", "1,5").Set("A2", 2);
        string[] formulas =
        [
            "=IFERROR(A1*2,0)", "=ISERROR(A1*2)", "=IF(ISNUMBER(A1*2),\"number\",\"not\")", "=COUNT(A1*2,A2)", "=SUM(A2,IFERROR(A1*1,0))", "=ISNUMBER(A1+0)",
            "=IFNA(A1*2,0)", "=IF(ISERR(A1*2),0,1)", "=COUNTA(A1*2)", "=ERROR.TYPE(A1*2)", "=IFERROR(VALUE(A1),0)", "=COUNT(\"1,5\")", "=IFERROR(NOSUCH(A2),7)",
            "=IF(A2>1,A1*2,5)", "=AND(TRUE,ISERROR(A1*2))", "=TEXTJOIN(\",\",TRUE,IFERROR(A1*2,\"\"))", "=SUMPRODUCT(--ISERROR(A1:A2*2))", "=IFERROR(SUM(A:A*2),0)",
            "=IFERROR(\"1,5\"*2,0)", "=ISERROR(\"1,5\"+1)", "=IF(ISERROR(-\"1,5\"),1,2)",
        ];
        for (int i = 0; i < formulas.Length; i++) b.F("C" + (i + 1), formulas[i]);
        b.F("D1", "=IF(A2>1,5,A1*2)").F("D2", "=COUNTA(\"1,5\")").F("D3", "=A1&\"x\"").F("D4", "=ISTEXT(A1)").F("D5", "=IFERROR(1/0,7)").F("D6", "=COUNT(A1:A2)");
        b.F("E1", "=A1:A2*2");
        b.Calc();
        for (int i = 0; i < formulas.Length; i++) NotCalculated(b, "C" + (i + 1), formulas[i]);
        b.Number("D1", 5, "a part that is never worked out raises no doubt"); b.Number("D2", 1); b.Text("D3", "1,5x"); b.Logical("D4", true); b.Number("D5", 7);
        b.Number("D6", 1, "a text in a cell is not counted, in any region");
        T.True(b.Usable("D1") && b.Usable("D2") && b.Usable("D3") && b.Usable("D4") && b.Usable("D5") && b.Usable("D6"), "calculated");
        NotCalculated(b, "E1", "an array with one element not calculated");
        b.Empty("E2", "and it fills nothing");

        // Through cells: what reads a cell that was not calculated is not calculated, however it reads it.
        b.F("G1", "=A1*2").F("G2", "=IFERROR(G1,0)").F("G3", "=COUNT(G1:G2)").F("G4", "=ISERROR(G1)").F("G5", "=COUNTA(G1:G4)").F("G6", "=IF(ISNUMBER(G1),G1,0)");
        b.F("G7", "=SUM(G1:G6)").F("G8", "=COUNTIF(G1:G7,\">0\")").F("G9", "=INDEX(G1:G8,2)").F("G10", "=A2*3").F("G11", "=SUM(G10:G10)").F("G12", "=ROWS(G1:G8)");
        b.Calc();
        for (int r = 1; r <= 9; r++) NotCalculated(b, "G" + r);
        b.Number("G10", 6); b.Number("G11", 6); b.Number("G12", 8, "a formula that only asks where the range lies reads no cell");
        T.True(b.Usable("G10") && b.Usable("G11") && b.Usable("G12"), "what does not read such a cell is untouched");

        // When the cause goes, everything is calculated, and the counts of such cells are back at nothing.
        b.Set("A1", 1.5);
        b.Calc();
        b.Number("G1", 3); b.Number("G2", 3); b.Number("G3", 2); b.Logical("G4", false); b.Number("G5", 4); b.Number("G6", 3); b.Number("C1", 3); b.Logical("C2", false);
        b.Number("E1", 3); b.Number("E2", 4);
        for (int r = 1; r <= 9; r++) T.True(b.Usable("G" + r), "G" + r + " is calculated again");
        b.Set("A1", "1,5");
        b.Calc();
        NotCalculated(b, "G3", "and not calculated again when the text is back"); NotCalculated(b, "E1"); b.Empty("E2");
    }

    /// <summary>
    /// Where a function takes one value and is given several, Excel answers for each of them. This engine does that in
    /// its functions of single values only; elsewhere it must not answer for the first and pass that off.
    /// </summary>
    /// <summary>
    /// Functions inside functions, in a row that the ranges do not reach: Excel's answers as an ordinary formula, as an
    /// array formula of one cell and as a dynamic array formula. In an ordinary formula a range is read whole only where
    /// its function takes an array, and what stands in the place of one value inside another function is one value.
    /// </summary>
    static void ThreeWays()
    {
        var b = new Book();
        for (int i = 1; i <= 6; i++) b.Set($"I{i}", i).Set($"O{i}", 10 * i);
        for (int i = 1; i <= 5; i++) b.Set($"A{i}", i);
        (string Formula, double Ordinary, double Array, double Dynamic)[] cases =
        [
            // A range where one value is taken: the cell in the formula's own row, and there is none (#VALUE!, NaN here).
            ("SUM(ABS(A1:A5))", double.NaN, 15, 15), ("SUMPRODUCT(SUM(ABS(A1:A5)))", double.NaN, 15, 15), ("SUMPRODUCT(ABS(A1:A5))", 15, 15, 15),
            ("SUM(ABS(IFERROR(A1:A5,0)))", 0, 15, 15), ("SUM(IFERROR(1/0,I1:I6))", double.NaN, 21, 21), ("SUM(IFERROR(A1:A5,0))", 0, 15, 15),
            // An array: its first value in an ordinary formula, all of them in the others.
            ("SUM(LEN(ROW(A1:A3)))", 1, 3, 3), ("IF(1,IF({1,0},I1:I6,O1:O6))", 1, 1, 1), ("SUM(IF(1,IF({1,0},I1:I6,O1:O6))*1)", 1, 231, 231),
            // SWITCH, IFS and TAKE hand on cells as cells: read in the formula's row at the top, whole inside SUM.
            ("ABS(SWITCH(1,1,A1:A5))", double.NaN, 1, 1), ("SUM(ABS(SWITCH(1,1,A1:A5)))", 15, 15, 15), ("ABS(TAKE(A1:A5,3))", double.NaN, 1, 1), ("SUM(TAKE(A1:A5,3))", 6, 6, 6),
            // LET's names for cells are read as the cells would be.
            ("LET(z,I1:I6,z*1)", double.NaN, 1, 1), ("LET(x,A1:A5,SUM(x))", 15, 15, 15), ("SUM(LET(z,TAKE(I1:I6,3),ABS(z)))", double.NaN, 6, 6),
            // INDEX and TAKE take a list of places in a dynamic formula; in the others only where it is handed on value by value.
            ("SUM(INDEX(O1:O6,{1,3}))", 10, 10, 40), ("SUM(INDEX(O1:O6,N(IF(1,{1,3}))))", 40, 40, 40), ("SUM(TAKE({1,2;3,4;5,6},{2,3}))", 10, 10, 2), ("SUM(SEQUENCE({2,3}))", 3, 3, 2),
            // N refuses an array that IF hands on at the top of an ordinary formula.
            ("N(IF(1,{3,4}))", double.NaN, 3, 3), ("COUNTIF(A1:A5,N(INDEX({3,4},0)))", double.NaN, 1, 1), ("SUM(AGGREGATE(14,6,A1:A5,IF(1,{1,3})))", 8, 8, 8),
            ("""SUM(HYPERLINK("a",{1,3}))""", 1, 4, 4), ("""SUMPRODUCT(HYPERLINK("a",{1,3}))""", 4, 4, 4),
        ];
        for (int i = 0; i < cases.Length; i++)
        {
            Ordinary(b, $"T{i + 20}", "=" + cases[i].Formula);
            Old(b, $"V{i + 20}", "=" + cases[i].Formula, 1, 1);
            b.F($"X{12 * i + 100}", "=" + cases[i].Formula);             // room for what it fills
        }
        b.Calc();
        for (int i = 0; i < cases.Length; i++)
        {
            var (formula, ordinary, array, dynamic) = cases[i];
            foreach (var (cell, want, kind) in new[] { ($"T{i + 20}", ordinary, "ordinary"), ($"V{i + 20}", array, "array"), ($"X{12 * i + 100}", dynamic, "dynamic") })
            {
                Value v = b.V(cell);
                T.True(double.IsNaN(want) ? v.IsError && v.Error == ErrorCode.Value : v.IsNumber && v.Number == want, $"={formula}, {kind}: Excel has {(double.IsNaN(want) ? "#VALUE!" : want)}, here {Book.Show(v)}");
            }
        }
    }

    static void SeveralForOne()
    {
        var b = Data();
        b.Set("K1", 1).Set("K2", 2).Set("K3", 3);
        (string Formula, string Answers)[] cases =
        [
            ("SUM(LARGE(B1:B10,{1,2,3}))", "{270}"), ("LARGE(B1:B10,K1:K3)", "{100;90;80}"), ("SUM(COUNTIF(A1:A10,{1,4,9}))", "{3}"), ("INDEX(B1:B10,K1:K3)", "{10;20;30}"),
            ("VLOOKUP(K1:K3,A1:B10,2,FALSE)", "{10;20;30}"), ("MATCH(K1:K3,A1:A10,0)", "{1;2;3}"), ("SMALL(B1:B10,{1,2})", "{10,20}"), ("RANK(K1:K3,A1:A10)", "{10;9;8}"),
            ("PERCENTILE(B1:B10,{0.25,0.75})", "{32.5,77.5}"), ("CHOOSE({1,2},A1,B1)", "{1,10}"), ("IFS(A1:A3>1,\"big\",TRUE,\"small\")", "{\"small\";\"big\";\"big\"}"),
            ("SUMIFS(B1:B10,A1:A10,K1:K3)", "{10;20;30}"), ("XLOOKUP(K1:K3,A1:A10,B1:B10)", "{10;20;30}"), ("N(K1:K3)", "{1}"),
        ];
        for (int i = 0; i < cases.Length; i++) b.F("M" + (i + 1), $"=ARRAYTOTEXT({cases[i].Formula},1)");
        // The answers themselves go to the cells beside and below, each of them for use.
        b.F("P1", "=LARGE(B1:B10,K1:K3)").F("Q1", "=SMALL(B1:B10,{1,2})").F("D1", "=OFFSET(A1,K1:K3,0)");
        b.F("F1", "=LARGE(B1:B10,2)").F("F2", "=LARGE(B1:B10,{2})").F("F3", "=LARGE(B1:B10,K2:K2)").F("F4", "=SUM(LARGE(B1:B10,K1))").F("F5", "=INDEX(B1:B10,K3)");
        b.F("F6", "=ABS(K1:K3-2)").F("F9", "=LEN(K1:K3&\"x\")");
        b.Calc();
        for (int i = 0; i < cases.Length; i++) b.Text("M" + (i + 1), cases[i].Answers, cases[i].Formula);
        b.Number("P1", 100); b.Number("P2", 90); b.Number("P3", 80); b.Empty("P4"); b.Number("Q1", 10); b.Number("R1", 20); b.Empty("S1");
        T.True(b.Usable("P1") && b.Usable("P3") && b.Usable("R1"), "each of the answers may be used");
        NotCalculated(b, "D1", "a reference for each of several values");
        b.Number("F1", 90); b.Number("F2", 90, "an array of one value is that value"); b.Number("F3", 90, "and so is a range of one cell"); b.Number("F4", 100); b.Number("F5", 30);
        b.Number("F6", 1); b.Number("F8", 1); b.Number("F11", 2, "a function of single values answers for each of them");
        T.True(b.Usable("F1") && b.Usable("F2") && b.Usable("F3") && b.Usable("F6"), "calculated");
    }

    static void At()
    {
        var b = Data();
        b.F("D4", "=@A1:A10").F("E4", "=@A:A").F("F4", "=@SUM(A1:A10*2)").F("G4", "=@(A1:A10*2)").F("H4", "=@ROW(A1:A10)").F("I4", "=@INDEX(A1:B10,0,2)");
        b.F("J4", "=SUM(@A1:A10)").F("K4", "=@A1:B10").F("L4", "=_xlfn.SINGLE(A1:A10)*2").F("M4", "=@A4").F("N4", "=@{7,8,9}").F("D12", "=@A1:A10");
        b.Calc();
        b.Number("D4", 4, "the cell in the formula's row"); b.Number("E4", 4); b.Number("F4", 110, "what stands under the @ is worked out as without it");
        b.Number("G4", 2, "of an array, the first value"); b.Number("H4", 1); b.Number("I4", 40, "of a range a function gives back, the cell in the formula's row");
        b.Number("J4", 4); b.Error("K4", ErrorCode.Value); b.Number("L4", 8); b.Number("M4", 4); b.Number("N4", 7); b.Error("D12", ErrorCode.Value);
        T.True(b.Usable("D4") && b.Usable("F4") && b.Usable("I4"), "calculated");
        T.True(b.S.GetSpillSize(3, 6) == null, "one value fills one cell");

        // @ before a column reads one cell of it and waits for that cell alone.
        var chain = new Book();
        chain.Set("Q1", 1);
        for (int r = 1; r <= 100; r++)
        {
            chain.F("P" + r, "=@$Q:$Q+1");
            if (r > 1) chain.F("Q" + r, "=P" + (r - 1) + "*2");
        }
        chain.Calc();
        chain.Number("P4", 23); chain.Number("P40", 3 * Math.Pow(2, 39) - 1);
    }

    /// <summary>The key by which a filled formula is recognised writes each reference as a distance, which can be ten times as long as the reference.</summary>
    static void LongFormulaFarAway()
    {
        var b = new Book();
        b.Set("A1", 1);
        var formula = new StringBuilder("=A1");
        for (int i = 1; i < 200; i++) formula.Append("+A1");
        b.F("XFD1048576", formula.ToString()).F("XFC1048576", formula.ToString());
        b.Calc();
        b.Number("XFD1048576", 200); b.Number("XFC1048576", 200);
        T.Same(b.W.FormulaDefinitionCount, 2, "two formulas: the same text at two distances from A1");
    }

    static void FromRegions()
    {
        const string cells = """
              {"col":0,"row":0,"text":"1","kind":"number"},{"col":0,"row":1,"text":"2","kind":"number"},{"col":0,"row":2,"text":"3","kind":"number"},
              {"col":1,"row":0,"text":"2","kind":"number","formula":"A1:A3*2"},{"col":1,"row":1,"text":"4","kind":"number"},{"col":1,"row":2,"text":"6","kind":"number"},
              {"col":2,"row":1,"text":"4","kind":"number","formula":"A1:A3*2"},
              {"col":3,"row":0,"text":"2","kind":"number","formula":"A1:A3*2"},{"col":3,"row":1,"text":"4","kind":"number"},{"col":3,"row":2,"text":"6","kind":"number"},
              {"col":4,"row":0,"text":"6","kind":"number","formula":"SUM(A1:A3)"},
              {"col":5,"row":0,"text":"12","kind":"number","formula":"SUM(A1:A3*2)"},
              {"col":6,"row":0,"text":"SAVED","kind":"number","formula":"SUM(A1:A3*2)"},
              {"col":7,"row":0,"text":"2","kind":"number","formula":"A1:A3*2"},{"col":7,"row":1,"text":"4","kind":"number"},{"col":7,"row":2,"text":"6","kind":"number"},
              {"col":8,"row":2,"text":"6","kind":"number","formula":"A1:A3*2"}
            """;
        const string regions = """
              {"firstRow":0,"lastRow":2,"firstColumn":1,"lastColumn":1,"arrayKind":"fixed"},
              {"firstRow":0,"lastRow":DYNAMICLAST,"firstColumn":3,"lastColumn":3,"arrayKind":"dynamic"},
              {"firstRow":0,"lastRow":0,"firstColumn":4,"lastColumn":4,"arrayKind":"dataTable"},
              {"firstRow":0,"lastRow":0,"firstColumn":5,"lastColumn":5,"arrayKind":"fixed"},
              {"firstRow":0,"lastRow":0,"firstColumn":7,"lastColumn":7,"arrayKind":"dynamic"},
              {"firstRow":2,"lastRow":2,"firstColumn":8,"lastColumn":8,"arrayKind":"unknown"}
            """;
        string Reply(string savedOrdinary = "2", int dynamicLast = 2) =>
            "{\"id\":\"x\",\"name\":\"Kinds.xlsx\",\"sheets\":[{\"name\":\"S\",\"rows\":3,\"columns\":9,\"cells\":[" + cells.Replace("SAVED", savedOrdinary) +
            "],\"formulaRegions\":[" + regions.Replace("DYNAMICLAST", dynamicLast.ToString(System.Globalization.CultureInfo.InvariantCulture)) + "]}],\"calculation\":{\"mode\":\"auto\",\"names\":[]}}";

        byte[] utf8 = Encoding.UTF8.GetBytes(Reply());
        var session = FormulaSession.FromReaderReply(utf8, out _)!;
        var sheet = session.Workbook.Sheets[0];
        T.Same(session.Differences, 1, "every saved result agrees with the formula read by its kind, but the array where the file names one cell");
        T.True(sheet.GetFormulaKind(0, 1) == FormulaKind.Fixed && sheet.GetFormulaKind(1, 2) == FormulaKind.Ordinary && sheet.GetFormulaKind(0, 3) == FormulaKind.Dynamic &&
               sheet.GetFormulaKind(0, 4) == FormulaKind.NotRead && sheet.GetFormulaKind(0, 5) == FormulaKind.Fixed && sheet.GetFormulaKind(0, 6) == FormulaKind.Ordinary &&
               sheet.GetFormulaKind(0, 7) == FormulaKind.Dynamic && sheet.GetFormulaKind(2, 8) == FormulaKind.NotRead, "the kinds");
        foreach (var (row, col) in ((int, int)[])[(0, 1), (1, 1), (2, 1), (1, 2), (0, 3), (2, 3), (0, 5), (0, 6), (1, 7), (2, 7)])
            T.True(sheet.IsUsable(row, col), $"row {row + 1}, column {col + 1} is confirmed");
        T.True(sheet.GetSpillSize(0, 1) == (3, 1) && sheet.GetSpillSize(0, 3) == (3, 1), "the ranges the file names");
        T.True(sheet.GetSpillSize(0, 7) == null && sheet.GetState(0, 7).Held && !sheet.GetState(1, 7).Spilled,
            "a dynamic formula whose range is its own cell: the equal values below are not taken for its own, and its array here is a difference");
        T.True(!sheet.IsUsable(0, 4) && sheet.GetState(0, 4).Preview && sheet.GetNumber(0, 4) == 6, "a formula of a kind not read keeps the file's result, for viewing only");
        T.True(!sheet.IsUsable(2, 8) && sheet.GetNumber(2, 8) == 6, "and so does one whose range the reader could not place");
        // The cells handed over in memory, as the app does it.
        var (formulas, same) = SessionTests.BuilderAgainstJson(utf8);
        T.Same(formulas, 8, "formulas handed over in memory");
        T.True(same, "the cells handed over in memory give the same results and marks");

        // The ordinary formula saved with the array formula's result: a difference.
        var wrong = FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(Reply(savedOrdinary: "12")), out _)!;
        T.Same(wrong.Differences, 2, "an ordinary formula does not pass with an array formula's result");
        T.True(wrong.Workbook.Sheets[0].GetState(0, 6).Held, "on hold");
        // The file says the dynamic formula filled four cells; its result here has three.
        var longer = FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(Reply(dynamicLast: 3)), out _)!;
        T.Same(longer.Differences, 2, "a result of another size than the file's is a difference");
        T.True(longer.Workbook.Sheets[0].GetState(0, 3).Held, "on hold");
        // Without regions every formula of a reader's reply is an ordinary one, unless the caller says otherwise.
        string plain = Reply().Replace("\"formulaRegions\"", "\"other\"");
        var ordinary = ReaderJson.Load(Encoding.UTF8.GetBytes(plain), FormulaKind.Ordinary).Workbook;
        var dynamic = ReaderJson.Load(Encoding.UTF8.GetBytes(plain), FormulaKind.Dynamic).Workbook;
        T.True(ordinary.Sheets[0].GetFormulaKind(0, 1) == FormulaKind.Ordinary && dynamic.Sheets[0].GetFormulaKind(0, 1) == FormulaKind.Dynamic, "as the caller says");
    }
}
