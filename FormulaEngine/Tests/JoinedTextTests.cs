namespace StatsDirect.Formulas.Tests;

static class JoinedTextTests
{
    public static void All()
    {
        T.Run("Windows text choices in criteria, searches, first matches and readers", Decisions);
        T.Run("UNIQUE and grouped summaries retain local rows when Excel for Windows joins them", Joined);
    }

    static void Decisions()
    {
        foreach (int n in new[] { 2, 320 })
        foreach ((string a, string b, bool split) in new[]
        {
            ("Ａ", "a", true), ("x²", "x2", true), ("ſ", "s", true), ("µ", "μ", true),
            ("あ", "ア", true), ("ϐ", "β", true), ("æ", "ae", false), ("œ", "oe", false), ("þ", "th", false)
        })
        {
            var book = new Book();
            var other = book.W.AddSheet("Other");
            book.Set("A1", a).Set("A2", b).Set("B1", 3).Set("B2", 8);
            for (int i = 3; i <= n; i++) book.Set("A" + i, "item" + i).Set("B" + i, i + 10);
            string all = $"A1:A{n}", values = $"B1:B{n}";
            book.F("D1", $"=XMATCH(A2,{all})").F("D2", $"=XLOOKUP(A2,{all},{values})")
                .F("D3", $"=COUNTIF({all},A2)").F("D4", $"=SUMIF({all},A2,{values})")
                .F("D5", "=IF(A1=A2,1,0)").F("D6", "=IFERROR(XMATCH(A2,A1:A1),-7)")
                .F("D7", "=IFERROR(N(D2),-9)").F("D8", "=ROWS(UNIQUE(A1:A2))")
                .F("D9", "=IFERROR(N(Sheet1!D7),-5)", other);
            book.F("E1", $"=MATCH(A2,{all},0)").F("E2", $"=VLOOKUP(A2,A1:B{n},2,FALSE)")
                .F("E3", "=IFERROR(SEARCH(A2,A1),-7)").F("E4", "=COUNTIF(A1:A2,A2&\"*\")");
            book.F("F1", $"=XMATCH(A2,{all},0,-1)").F("F2", $"=XMATCH(A1,{all})")
                .F("F3", $"=SUMIFS({values},{all},A2,{values},8)").F("F4", $"=COUNTIFS({values},8,{all},A2)");
            book.Calc();
            book.Number("D1", split ? 1 : 2);
            book.Number("D2", split ? 3 : 8);
            for (int i = 1; i <= 8; i++) T.True(!book.Usable("D" + i), $"disputed {a}/{b} D{i} with {n} rows");
            T.True(!book.Usable("D9", other), "cross-sheet IFERROR cannot release a disputed selection");
            // The older functions count characters and distinguish ae from æ on both platforms.
            for (int i = 1; i <= 4; i++) T.True(book.Usable("E" + i) == !split, $"legacy {a}/{b} E{i}");
            int row = 0;
            foreach (int expected in new[] { 2, 1, 8, 1 })
            {
                string cell = "F" + ++row;
                book.Number(cell, expected);
                T.True(book.Usable(cell), $"unchanged choice {cell} {a}/{b}");
            }
            book.Set("A1", "other").Calc();
            book.Number("D2", 8);
            T.True(book.Usable("D9", other), "the reader recovers after the earlier match is removed");
            book.Set("A1", a).Calc();
            T.True(!book.Usable("D9", other), "the disputed match returns");
        }

        var order = new Book();
        order.Set("A1", "Zoé").Set("A2", "Zoë").Set("A3", "ä").Set("A4", "å");
        order.F("B1", "=IF(A1<A2,1,0)").F("B2", "=IF(A3<A4,1,0)").F("B3", "=IFERROR(N(B2),-9)").Calc();
        order.Number("B1", 1);
        T.True(order.Usable("B1"), "acute before diaeresis on both desktops");
        T.True(!order.Usable("B2") && !order.Usable("B3"), "ring and diaeresis can change order");

        var marks = new Book();
        marks.Set("A1", "e\u0301\u0302").Set("A2", "e\u0302\u0301");
        marks.F("B1", "=IFERROR(SEARCH(A1,A2),-7)").F("B2", "=COUNTIF(A1:A2,A1&\"*\")");
        marks.Set("C1", "résumé").Set("C2", "x\u00ady").Set("C3", "re\u0301sume\u0301");
        marks.F("D1", "=COUNTIF(C1:C2,C3)").Calc();
        T.True(!marks.Usable("B1") && !marks.Usable("B2"), "combining accents may also turn a miss into a hit");
        marks.Number("D1", 1);
        T.True(marks.Usable("D1"), "a soft hyphen in an unrelated row does not change the answer");
    }

    static void Joined()
    {
        (string Left, string Right)[] pairs =
        [
            ("ae", "æ"), ("oe", "œ"), ("th", "þ"),
            ("e\u0301\u0302", "e\u0302\u0301"), ("e\u0301\u0302", "ế")
        ];
        foreach (var (x, y) in pairs)
        {
            Check(x, y);
            Check(y, x);
        }
    }

    static void Check(string left, string right)
    {
        string pair = $"{left} and {right}";
        var b = new Book();
        b.Set("A1", left).Set("A2", right).Set("B1", 1).Set("B2", 1);
        b.Set("C1", 10).Set("C2", 20).Set("D1", "North").Set("D2", "North");
        b.Set("E1", left).Set("E2", right);
        b.F("G1", "=ROWS(UNIQUE(A1:A2))");
        b.F("G2", "=ROWS(UNIQUE(A1:B2))");
        b.F("G3", "=ROWS(UNIQUE(A1:A2,,TRUE))");
        b.F("G4", "=COLUMNS(UNIQUE(TRANSPOSE(A1:B2),TRUE))");
        b.F("G5", "=ROWS(GROUPBY(D1:E2,C1:C2,SUM,0,0))");
        b.F("G6", "=ROWS(PIVOTBY(A1:A2,B1:B2,C1:C2,SUM,0,0,,0))");
        b.F("G7", "=COLUMNS(PIVOTBY(B1:B2,A1:A2,C1:C2,SUM,0,0,,0))");
        b.F("G8", "=IFERROR(N(G1),-7)");
        b.F("I1", "=UNIQUE(A1:A2)");
        b.F("J1", "=IFERROR(LEN(I2),-7)");
        b.Calc();

        b.Text("I1", left, pair);
        b.Text("I2", right, pair);
        for (int i = 1; i <= 8; i++)
        {
            string at = "G" + i;
            b.Number(at, i is 6 or 7 ? 3 : 2, pair + " " + at);
            T.True(!b.Usable(at), $"{pair} at {at}: Windows joins locally distinct groups");
        }
        foreach (string at in new[] { "I1", "I2", "J1" })
            T.True(!b.Usable(at), $"{pair} at {at}: protect the spill and its readers");

        // The second column keeps these rows distinct on both platforms.
        b.Set("B2", 2);
        b.Calc();
        foreach (string at in new[] { "G2", "G4" })
        {
            b.Number(at, 2, pair + " " + at);
            T.True(b.Usable(at), $"{pair} at {at}: different numeric keys");
        }
        T.True(!b.Usable("G1"), pair + ": the single field is still disputed");
        b.Set("A2", left);
        b.Calc();
        b.Number("G1", 1, pair);
        T.True(b.Usable("G1"), pair + ": identical spelling after edit");
    }
}
