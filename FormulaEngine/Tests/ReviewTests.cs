using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace StatsDirect.Formulas.Tests;

// The findings of the review of commit 19080dc2 (28 December 2026), each as a case. They are about what a caller may
// read as usable: a result that an edit left behind, a value that a spill took or gave up, a saved value let through.
// The numbers in the names are the review's.
static class ReviewTests
{
    public static void All()
    {
        T.Run("review 1: a saved array formula and the typed cell below it", SavedArrayBesideTypedCell);
        T.Run("review 9: two claims on one cell, in either order", TwoClaims);
        T.Run("review 2: a conditional sum reads the cells its criteria range makes it read", ConditionalSumReach);
        T.Run("review 3: a saved number let through does not stand in for the number worked out", SavedNumberLetThrough);
        T.Run("review 5: an error among the cells a long conditional sum selects", ConditionalSumError);
        T.Run("review 6: paired statistics beside a column that holds nothing", PairedBesideNothing);
        T.Run("review 5: totals kept of a long range follow the standing of its cells", KeptTotalsFollowStanding);
        T.Run("review 7: the size of an array on hold", SizeOfHeldArray);
        T.Run("review 8: an array without room, and the cells it had filled", ArrayWithoutRoom);
        T.Run("review 10: names that refer to each other in a ring", RingOfNames);
        T.Run("review 12: a number too large to hold", NumberTooLarge);
        T.Run("review 19: an error label this engine has no rule for", ForeignErrorLabel);
        T.Run("review 11: spaces in a formula are kept, and two formulas that differ by one are two", SpacesAreKept);
        T.Run("review 13: a worksheet's own name when rows and columns move", LocalNameWhenLinesMove);
        T.Run("review 14: a worksheet's own name when the worksheet goes", LocalNameWhenSheetGoes);
        T.Run("review 15: one cell of an array, chosen by where the formula stands, when the formula moves", IntersectionThatMoves);
        T.Run("review 16: LOOKUP with a shorter result vector", LookupBeyondResults);
        T.Run("review 17: a conditional sum over a criteria range that is mostly empty", ConditionalSumBlanks);
        T.Run("review 18: the array of a cell that has none", ArrayOfPlainCell);
        T.Run("review 20: a result that waits for a calculation", WaitingResult);
        T.Run("review 22: two short vectors that make a large rectangle", LargeRectangle);
        // The second review of 19080dc2 (Claude, 28 December 2026), by its own numbers.
        T.Run("second review 5: a saved number that is out by its whole size", OutByItsWholeSize);
        T.Run("second review 8: no result is infinity", NoInfinity);
        T.Run("second review 2: a quoted reference to another workbook or through several worksheets", QuotedReferenceNotRead);
        T.Run("second review 3: INDIRECT with text this engine does not read", IndirectNotRead);
        T.Run("second review 4: one element of an array that is not calculated", ElementNotCalculated);
        T.Run("second review 6: ROWS and COLUMNS of an error", RowsOfAnError);
        T.Run("second review 7: no minus zero", NoMinusZero);
        T.Run("second review 12 and 13: LCM and VDB end", LcmAndVdbEnd);
        T.Run("second review 1: the cells an array without a result could fill", CellsAnArrayCouldFill);
        T.Run("review 4: a cell that an array newly fills, read by a reference made at run time", SpillReachedAtRunTime);
        T.Run("second review 9: a formula that is not read, entered with a range", RangeOfFormulaNotRead);
        T.Run("review 21: a formula put in another's place lets go of what that one kept", ReplacedFormulaLetsGo);
        T.RunLong("review 21: answers kept for ranges that each formula asks about once", GrowingRanges);
        T.Run("review 23: names that use a name twice over", NamesTwiceOver);
        T.RunLong("review 24: a pattern given up in one workbook is tried in the next", PatternTriedAgain);
        T.Run("second review 11: a long formula and a deep one, on a small stack", LongAndDeep);
        T.RunLong("second review 14: a formula without an end in sight is given up, and a calculation can be stopped", CalculationStops);
        T.Run("second review 15: no text is longer than Excel's 32,767 characters", TextHasItsLimit);
        T.Run("second review 16: an edit that names a range larger than a sheet or an array", HugeRangeRefused);
        T.Run("second review, smaller points: Excel's own names, and random numbers on several threads", OwnNamesAndRandom);
        RoomTests.All();
        CheckTests.All();
    }

    static JsonElement Ask(FormulaSession session, string request)
    {
        var reply = new ArrayBufferWriter<byte>();
        session.Handle(Encoding.UTF8.GetBytes(request), reply);
        using var document = JsonDocument.Parse(reply.WrittenMemory);
        return document.RootElement.Clone();
    }

    static string Show(Sheet sheet, string a1)
    {
        var (row, col) = Book.At(a1);
        return Book.Show(sheet.GetValue(row, col)) + (sheet.IsUsable(row, col) ? "" : " (not usable)");
    }

    static void Is(Sheet sheet, string a1, double expected, bool usable, string what)
    {
        var (row, col) = Book.At(a1);
        Value v = sheet.GetValue(row, col);
        T.True(v.IsNumber && v.Number == expected && sheet.IsUsable(row, col) == usable,
            $"{what}: {a1} should be {expected.ToString(CultureInfo.InvariantCulture)}{(usable ? "" : ", not usable")}, and is {Show(sheet, a1)}");
    }

    static void SavedArrayBesideTypedCell()
    {
        // B1 is a dynamic array formula whose range, as the file names it, is its own cell; B2 is a number typed in.
        foreach (string below in new[] { "2", "99", "" })
        {
            string b2 = below.Length == 0 ? "" : $$"""{"col":1,"row":1,"text":"{{below}}","kind":"number","formula":""},""";
            string c1 = below.Length == 0 ? "121" : (int.Parse(below, CultureInfo.InvariantCulture) + 121).ToString(CultureInfo.InvariantCulture);
            string reply = $$"""
                {"id":"x","name":"t.xlsx","sheets":[{"name":"S","rows":2,"columns":3,"hidden":false,"cells":[
                  {"col":0,"row":0,"text":"2","kind":"number","formula":""},
                  {"col":1,"row":0,"text":"1","kind":"number","formula":"SEQUENCE(A1)"},{{b2}}
                  {"col":2,"row":0,"text":"{{c1}}","kind":"number","formula":"B2+121"}],
                  "formulaRegions":[{"firstRow":0,"lastRow":0,"firstColumn":1,"lastColumn":1,"arrayKind":"dynamic"}]}],
                 "calculation":{"mode":"auto","names":[]} }
                """;
            // With an input of one the formula gives one value, as the file says: no difference, nothing on hold.
            var one = FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(reply.Replace("{\"col\":0,\"row\":0,\"text\":\"2\"", "{\"col\":0,\"row\":0,\"text\":\"1\"", StringComparison.Ordinal)), out _)!;
            {
                var o = one.Workbook.Sheets[0];
                T.Same(one.Differences, 0, "one value where the file names one cell");
                T.True(o.GetNumber(0, 0) == 1 && o.IsUsable(0, 1) && !o.GetState(0, 1).Held, "and it is usable: " + Show(o, "B1"));
            }
            var session = FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(reply), out _)!;
            var s = session.Workbook.Sheets[0];
            string what = below.Length == 0 ? "nothing below" : below + " below";
            T.Same(session.Differences, 1, what + ": an array of two where the file names one cell is a difference");
            T.True(s.GetState(0, 1).Held, what + ": the formula is on hold");
            T.True(!s.GetState(1, 1).Spilled, what + ": the cell below is not the formula's");
            double typed = below.Length == 0 ? 0 : double.Parse(below, CultureInfo.InvariantCulture);
            if (below.Length != 0) Is(s, "B2", typed, true, what + ", at opening");
            // With nothing below, the empty cell is one the array on hold would fill: what reads it is for viewing only
            // (second review, finding 1). A typed cell is read as before.
            Is(s, "C1", typed + 121, below.Length != 0, what + ", at opening");
            // The input changes: the formula on hold is not worked out, and the typed cell stays.
            Ask(session, """{"action":"edit","cells":[[0,0,0,1,1]]}""");
            if (below.Length != 0) Is(s, "B2", typed, true, what + ", after the input changed");
            Is(s, "C1", typed + 121, below.Length != 0, what + ", after the input changed");
            // The results worked out here are chosen: one value now, and the typed cell stays.
            Ask(session, """{"action":"release"}""");
            Is(s, "B1", 1, true, what + ", the formula worked out here");
            if (below.Length != 0) Is(s, "B2", typed, true, what + ", after the release");
            // Two again: with a typed cell below there is no room, and nothing is taken; with none the array fills it.
            Ask(session, """{"action":"edit","cells":[[0,0,0,1,2]]}""");
            if (below.Length != 0)
            {
                T.True(s.GetValue(0, 1).IsError && s.GetValue(0, 1).Error == ErrorCode.Spill, what + ": no room, and B1 shows " + Show(s, "B1"));
                Is(s, "B2", typed, true, what + ", with the array wanting its cell");
                Is(s, "C1", typed + 121, true, what + ", with the array wanting the cell it reads");
            }
            else
            {
                Is(s, "B2", 2, true, "nothing below: the array fills the cell");
                Is(s, "C1", 123, true, "nothing below: what reads the filled cell");
            }
        }
    }

    static void TwoClaims()
    {
        string[] outcome = new string[2];
        for (int order = 0; order < 2; order++)
        {
            var builder = new FormulaSession.Builder();
            var s = builder.AddSheet("S");
            builder.AddCell(s, 2, 0, 1, 999, null, null);
            void Array() => builder.AddCell(s, 0, 0, 1, 11, null, "SEQUENCE(3,1,11)", formulaKind: FormulaKind.Fixed, rows: 3, cols: 1);
            void Inside() => builder.AddCell(s, 1, 0, 1, 12, null, "6+6");
            if (order == 0) { Array(); Inside(); } else { Inside(); Array(); }
            builder.AddCell(s, 0, 1, 0, double.NaN, null, "A3+1");
            var session = builder.Finish();
            outcome[order] = string.Join("; ", new[] { "A1", "A2", "A3", "B1" }.Select(at => at + " " + Show(s, at))) + "; differences " + session.Differences;
            string what = order == 0 ? "array first" : "array second";
            Is(s, "A3", 999, false, what + ": the number in the disputed range is kept, for viewing only");
            Is(s, "B1", 1000, false, what + ": what reads it");
            T.True(!s.IsUsable(0, 0), what + ": the array formula is not usable, and shows " + Show(s, "A1"));
            Is(s, "A2", 12, true, what + ": the formula inside the range is a formula like any other");
            Ask(session, """{"action":"release"}""");
            Is(s, "A3", 999, false, what + ", after a release");
        }
        T.Same(outcome[0], outcome[1], "the order of the cells in the file");

        // Two ranges that cross, a third beside them that is its own, in each of the six orders.
        var seen = new HashSet<string>();
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        foreach (int[] turn in orders)
        {
            var builder = new FormulaSession.Builder();
            var s = builder.AddSheet("S");
            for (int r = 0; r < 3; r++) for (int c = 0; c < 6; c++) if (!(r == 0 && c is 0 or 4) && !(r == 0 && c == 1)) builder.AddCell(s, r, c, 1, 10 * r + c, null, null);
            foreach (int which in turn)
                switch (which)
                {
                    case 0: builder.AddCell(s, 0, 0, 1, 0, null, "SEQUENCE(3,3,0)", formulaKind: FormulaKind.Dynamic, rows: 3, cols: 3); break;
                    case 1: builder.AddCell(s, 0, 1, 1, 1, null, "SEQUENCE(2,1,1,10)", formulaKind: FormulaKind.Dynamic, rows: 2, cols: 1); break;
                    default: builder.AddCell(s, 0, 4, 1, 4, null, "SEQUENCE(3,2,4)", formulaKind: FormulaKind.Dynamic, rows: 3, cols: 2); break;
                }
            var session = builder.Finish();
            seen.Add(string.Join("; ", new[] { "A1", "B1", "B2", "C3", "E1", "F3" }.Select(at => at + " " + Show(s, at) + (s.GetState(Book.At(at).Row, Book.At(at).Col).Spilled ? " filled" : ""))));
            T.True(s.GetState(2, 5).Spilled, "the range that stands alone is its formula's own");
            T.True(!s.GetState(2, 2).Spilled && !s.IsUsable(2, 2) && s.GetValue(2, 2).Number == 22, "a cell of the range that another formula's cell stands in: " + Show(s, "C3"));
        }
        T.Same(seen.Count, 1, "one outcome whatever the order: " + string.Join(" | ", seen));
    }

    static void Usable(Book b, string a1, bool expected, string what)
    {
        T.True(b.Usable(a1) == expected, $"{what}: {a1} should {(expected ? "" : "not ")}be usable, and holds {Book.Show(b.V(a1))}");
    }

    static void ConditionalSumReach()
    {
        var b = new Book();
        var costs = b.W.AddSheet("Costs");
        for (int r = 0; r < 3; r++) { b.S.SetNumber(r, 0, 1); costs.SetNumber(r, 1, 10 * (r + 1)); }
        b.F("B1", "=SUMIF(A1:A3,1,Costs!B1)").F("B2", "=AVERAGEIF(A1:A3,1,Costs!B1)").F("C1", "=B1*2");
        b.Calc();
        b.Number("B1", 60); b.Number("B2", 20); b.Number("C1", 120);
        costs.SetNumber(1, 1, 90);
        b.Calc();
        b.Number("B1", 130, "the sum after a cost changed"); b.Near("B2", 130.0 / 3, 1e-15, "the mean after a cost changed"); b.Number("C1", 260);
        // The cost becomes a result that is not calculated here: the sums cannot stand.
        costs.SetFormula(1, 1, "=NOSUCHFUNCTION(1)");
        b.Calc();
        Usable(b, "B1", false, "a cost that is not calculated"); Usable(b, "B2", false, "a cost that is not calculated"); Usable(b, "C1", false, "what reads the sum");
        costs.SetNumber(1, 1, 20);
        b.Calc();
        b.Number("B1", 60); Usable(b, "B1", true, "the cost put right");
        costs.SetFormula(2, 1, "=1/0");
        b.Calc();
        b.Error("B1", ErrorCode.Div0, "the last cost an error"); b.Error("B2", ErrorCode.Div0, "the last cost an error"); b.Error("C1", ErrorCode.Div0, "what reads the sum");
        costs.SetFormula(2, 1, "=BESSELJ(8,3)+30");
        b.Calc();
        Usable(b, "B1", false, "the last cost a result for viewing only"); Usable(b, "B2", false, "the last cost a result for viewing only"); Usable(b, "C1", false, "what reads the sum");
        costs.SetNumber(2, 1, 30);
        b.Calc();
        b.Number("B1", 60); b.Number("B2", 20); b.Number("C1", 120); Usable(b, "C1", true, "the last cost put right");

        // A sum range written to the criteria range's size, which a new row then outgrows.
        var c = new Book();
        var other = c.W.AddSheet("Costs");
        for (int r = 0; r < 4; r++) { c.S.SetNumber(r, 0, 1); other.SetNumber(r, 1, 10 * (r + 1)); }
        c.S.Clear(3, 0);
        c.F("D1", "=SUMIF(A1:A3,1,Costs!B1:B3)");
        c.Calc();
        c.Number("D1", 60);
        T.True(c.W.InsertRows(c.S, 1, 1) == null, "a row is inserted");
        c.S.SetNumber(1, 0, 1);
        c.Calc();
        c.Number("D1", 100, "the criteria range is one row longer, and so is what is added");
        other.SetNumber(3, 1, 400);
        c.Calc();
        c.Number("D1", 460, "the fourth cost changed");
        T.True(c.W.UndoStructure(c.S) == null, "the row is taken out again");
        c.Calc();
        c.Number("D1", 60, "the row taken out again");
        other.SetNumber(2, 1, 35);
        c.Calc();
        c.Number("D1", 65, "the third cost changed, the row taken out");
        T.True(c.W.RedoStructure(c.S) == null, "the row is put in again");
        c.Calc();
        c.Number("D1", 445, "the row put in again: the first, third and fourth costs");
        other.SetNumber(3, 1, 500);
        c.Calc();
        c.Number("D1", 545, "the fourth cost changed, the row put in again");
        // A neighbour written with the two ranges alike is told of its own cells only, and is right all the same.
        c.F("E1", "=SUMIF(A1:A4,1,Costs!B1:B4)");
        c.Calc();
        c.Number("E1", 545);
        other.SetNumber(0, 1, 11);
        c.Calc();
        c.Number("E1", 546); c.Number("D1", 546);
    }

    static void SavedNumberLetThrough()
    {
        // Whole numbers that the formula gives exactly: a saved value one away, or eight, is another number.
        foreach (double saved in new[] { 1000000000000.0, 999999999992.0, 1000000000002.0, 1000000000001.0 })
        {
            var b = new Book();
            b.W.BeginLoad();
            b.Set("A1", 1000000000000.0);
            b.Saved("B1", "=A1+1", Value.Num(saved));
            b.S.LoadFormula(0, 2, "=B1-A1", default, hasSaved: false);
            b.S.LoadFormula(0, 3, "=IF(B1>A1,1,0)", default, hasSaved: false);
            b.W.EndLoad();
            b.Calc();
            int differences = b.W.VerifySaved().Count;
            b.Calc();
            string what = "saved as " + saved.ToString("R", CultureInfo.InvariantCulture);
            if (b.Usable("C1")) b.Number("C1", 1, what + ": the difference");
            if (b.Usable("D1")) b.Number("D1", 1, what + ": the comparison");
            if (b.Usable("B1")) b.Number("B1", 1000000000001.0, what + ": the sum itself");
            bool exact = saved == 1000000000001.0;
            T.Same(differences, exact ? 0 : 1, what + ": differences");
            T.True(b.State("B1").Held != exact && b.Usable("B1") == exact && b.Usable("C1") == exact && b.Usable("D1") == exact, what + ": on hold unless it is the same whole number");
            b.W.ReleaseHolds();
            b.Calc();
            b.Number("B1", 1000000000001.0, what + ", worked out here"); b.Number("C1", 1, what + ", worked out here"); b.Number("D1", 1, what + ", worked out here");
            T.True(b.Usable("B1") && b.Usable("C1") && b.Usable("D1"), what + ": usable once worked out here");
        }
        // A saved number that agrees without being the same number: the cell takes the number worked out here, and
        // what reads it is worked out from that, not from the file's digits.
        var r = new Book();
        r.W.BeginLoad();
        r.Set("A1", 1);
        r.Saved("B1", "=A1/3", Value.Num(0.33333333333334));
        r.S.LoadFormula(0, 2, "=B1*3E15", default, hasSaved: false);
        r.S.LoadFormula(0, 3, "=IF(B1>0.333333333333337,1,0)", default, hasSaved: false);
        r.Saved("E1", "=B1-0.25", Value.Num(0.33333333333334 - 0.25));
        r.Saved("F1", "=B1-0.3333", Value.Num(0.33333333333334 - 0.3333));
        r.Saved("G1", "=IF(B1>0.333333333333337,\"over\",\"under\")", Value.Str("over"));
        r.Saved("H1", "=A1*2", Value.Num(2));
        r.W.EndLoad();
        r.Calc();
        var found = r.W.VerifySaved();
        r.Calc();
        T.True(r.V("B1").Number == 1.0 / 3 && r.Usable("B1") && r.State("B1").FromFile, "the cell holds the number worked out here: " + Book.Show(r.V("B1")));
        T.True(r.V("C1").Number == 1.0 / 3 * 3E15 && r.Usable("C1"), "a product is worked out from it: " + Book.Show(r.V("C1")));
        T.True(r.V("D1").Number == 0 && r.Usable("D1"), "a comparison is made with it: " + Book.Show(r.V("D1")));
        T.True(r.V("E1").Number == 1.0 / 3 - 0.25 && r.Usable("E1"), "a saved result that reads it agrees, and is worked out from it: " + Book.Show(r.V("E1")));
        T.True(r.V("F1").Number == 1.0 / 3 - 0.3333 && r.Usable("F1"), "one that turns its last digits into first digits differs by rounding alone: " + Book.Show(r.V("F1")));
        T.True(found.Count == 1 && found[0].Col == 6 && r.State("G1").Held && r.V("G1").Text == "over", "a saved result that would go the other way with the number worked out here is a difference: " + found.Count);
        T.True(r.Usable("H1") && r.V("H1").Number == 2, "a result that is the same number is untouched");
        // A saved value further off is held, as before.
        var c = new Book();
        c.W.BeginLoad();
        c.Set("A1", 1000000000000.0);
        c.Saved("B1", "=A1+1", Value.Num(1000000000020.0));
        c.W.EndLoad();
        T.Same(c.W.VerifySaved().Count, 1, "a saved value twenty away is a difference");
    }

    static void ConditionalSumError()
    {
        foreach (int last in new[] { 63, 64, 65, 200 })
        {
            var b = new Book();
            b.Set("A1", 1).Set("A2", 1).Set("A" + last, 1).Set("B1", 10).Set("B2", 20).Set("B" + last, 5);
            b.F("D1", $"=SUMIF(A1:A{last},1,B1:B{last})").F("D2", $"=AVERAGEIF(A1:A{last},1,B1:B{last})").F("D3", $"=SUMIFS(B1:B{last},A1:A{last},1)").F("D4", $"=AVERAGEIFS(B1:B{last},A1:A{last},1)");
            b.Calc();
            b.Number("D1", 35, $"to row {last}"); b.Near("D2", 35.0 / 3, 1e-15, $"to row {last}");
            b.F("B2", "=1/0");
            b.Calc();
            foreach (string at in new[] { "D1", "D2", "D3", "D4" }) b.Error(at, ErrorCode.Div0, $"{b.S.GetFormula(Book.At(at).Row, Book.At(at).Col)}");
            b.W.RecalculateAll();
            foreach (string at in new[] { "D1", "D2", "D3", "D4" }) b.Error(at, ErrorCode.Div0, $"calculated afresh, {b.S.GetFormula(Book.At(at).Row, Book.At(at).Col)}");
            // An error among the cells that are not selected does not count.
            b.Set("B2", 20).Set("B3", 7).F("B3", "=1/0");
            b.Calc();
            b.Number("D1", 35, $"an error that is not selected, to row {last}");
            // Two errors among the cells selected: the first in the range is the answer.
            b.F("B2", "=NA()").F("B" + last, "=1/0");
            b.Calc();
            b.Error("D1", ErrorCode.NA, $"two errors selected, to row {last}"); b.Error("D2", ErrorCode.NA, $"two errors selected, to row {last}");
            b.Set("B2", 20);
            b.Calc();
            b.Error("D1", ErrorCode.Div0, $"the first error put right, to row {last}");
            b.Set("B" + last, 5);
            b.Calc();
            b.Number("D1", 35, $"both put right, to row {last}"); Usable(b, "D1", true, $"both put right, to row {last}");
        }
    }

    static void KeptTotalsFollowStanding()
    {
        var b = new Book();
        for (int r = 1; r <= 100; r++) b.Set("A" + r, 1).Set("B" + r, r).Set("C" + r, 2 * r + r % 3);
        // On hold with the very value that is worked out here: nothing but the cell's standing changes at the release.
        b.Saved("B50", "=25*2", Value.Num(50), held: true);
        string[] formulas = ["=SUMIF(A1:A100,1,B1:B100)", "=AVERAGEIF(A1:A100,1,B1:B100)", "=CORREL(B1:B100,C1:C100)", "=SUMPRODUCT(B1:B100,C1:C100)", "=SUM(B1:B100)", "=MEDIAN(B1:B100)", "=COUNTIF(B1:B100,\">0\")", "=VLOOKUP(60,B1:C100,2,FALSE)"];
        for (int i = 0; i < formulas.Length; i++) b.F("E" + (i + 1), formulas[i]);
        b.Calc();
        b.Number("E1", 5050, "the file's value stands while it is on hold");
        for (int i = 0; i < formulas.Length - 1; i++) Usable(b, "E" + (i + 1), false, formulas[i] + " over a range with a result on hold");
        b.W.ReleaseHolds();
        b.Calc();
        b.Number("E1", 5050, "the hold released"); b.Near("E2", 50.5, 1e-13, "the hold released");
        for (int i = 0; i < formulas.Length; i++) Usable(b, "E" + (i + 1), true, formulas[i] + ", the hold released");
        // A cell of the range becomes a result for viewing only with the value it had, and a result to use again.
        b.F("B10", "=BESSELJ(8,3)*0+10");
        b.Calc();
        b.Number("E1", 5050, "a result for viewing only with the same value");
        for (int i = 0; i < formulas.Length - 1; i++) Usable(b, "E" + (i + 1), false, formulas[i] + " over a range with a result for viewing only");
        b.Set("B10", 10);
        b.Calc();
        for (int i = 0; i < formulas.Length; i++) Usable(b, "E" + (i + 1), true, formulas[i] + ", the result typed in its place");
    }

    static void PairedBesideNothing()
    {
        string[] formulas = ["=CORREL(A1:B2,C1:D2)", "=SLOPE(A1:B2,C1:D2)", "=INTERCEPT(A1:B2,C1:D2)", "=CORREL(C1:D2,A1:B2)", "=SLOPE(C1:D2,A1:B2)", "=RSQ(C1:D2,A1:B2)"];
        foreach (bool allocated in new[] { false, true })
        {
            var b = new Book();
            b.Set("A1", 1).Set("A2", 2).F("B1", "=1/0").Set("C1", 10).Set("C2", 20);
            if (allocated) b.Set("D50", 3);
            for (int i = 0; i < formulas.Length; i++) b.F("F" + (i + 1), formulas[i]);
            b.Calc();
            for (int i = 0; i < formulas.Length; i++) b.Error("F" + (i + 1), ErrorCode.Div0, formulas[i] + (allocated ? " beside a column in use" : " beside a column never used"));

            var v = new Book();
            v.Set("A1", 1).Set("A2", 2).F("B1", "=BESSELJ(8,3)").Set("C1", 10).Set("C2", 20);
            if (allocated) v.Set("D50", 3);
            for (int i = 0; i < formulas.Length; i++) v.F("F" + (i + 1), formulas[i]);
            v.Calc();
            for (int i = 0; i < formulas.Length; i++) Usable(v, "F" + (i + 1), false, formulas[i] + " beside a result for viewing only" + (allocated ? ", column in use" : ", column never used"));
            // The input put right: the answers are as if it had never been there.
            v.Clear("B1");
            v.Calc();
            v.Number("F1", 1, "CORREL, the input cleared"); v.Near("F2", 0.1, 1e-15, "SLOPE, the input cleared"); v.Number("F3", 0, "INTERCEPT, the input cleared"); v.Number("F4", 1, "CORREL the other way round");
            for (int i = 0; i < formulas.Length; i++) Usable(v, "F" + (i + 1), true, formulas[i] + ", the input cleared" + (allocated ? ", column in use" : ", column never used"));
        }
        var s = new Book();
        s.F("A1", "=1/0").Set("A2", 2).Set("A3", 3);
        s.F("F1", "=SUMPRODUCT(A1:A3,B1:B3)");
        s.Calc();
        s.Error("F1", ErrorCode.Div0, "SUMPRODUCT with an error beside a column never used");
        s.F("F2", "=SUMPRODUCT(B1:B3,A1:A3)").F("A2", "=BESSELJ(8,3)").Set("A1", 1);
        s.Calc();
        Usable(s, "F1", false, "SUMPRODUCT with a result for viewing only beside a column never used"); Usable(s, "F2", false, "the same, the other way round");
        s.Set("A2", 2);
        s.Calc();
        s.Number("F1", 0); Usable(s, "F1", true, "SUMPRODUCT, the input put right"); Usable(s, "F2", true, "the same, the other way round");
    }

    static void SizeOfHeldArray()
    {
        var b = new Book();
        b.W.BeginLoad();
        b.Set("A2", 2).Set("A3", 3);
        b.S.LoadFormula(0, 0, "=SEQUENCE(5)", Value.Num(1), hasSaved: true, held: false, FormulaKind.Dynamic, 3, 1);
        b.S.LoadFormula(0, 1, "=ROWS(A1#)", default, hasSaved: false);
        b.S.LoadFormula(0, 2, "=B1+1", default, hasSaved: false);
        b.S.LoadFormula(0, 3, "=SUM(A1#)", default, hasSaved: false);
        b.S.LoadFormula(0, 4, "=INDEX(A1:A9,ROWS(A1#))", default, hasSaved: false);
        b.W.EndLoad();
        b.W.VerifySaved();
        b.Calc();
        T.True(b.State("A1").Held, "the array whose size differs from the file's is on hold");
        Usable(b, "D1", false, "the sum of an array on hold");
        Usable(b, "B1", false, "the count of rows of an array on hold");
        Usable(b, "C1", false, "what reads that count");
        Usable(b, "E1", false, "a cell chosen by that count");

        var c = new Book();
        c.F("A1", "=SEQUENCE(IF(BESSELJ(Z1,3)<0,3,2))").F("B1", "=ROWS(A1#)").F("C1", "=INDEX(F1:F9,ROWS(A1#))").Set("F2", 7);
        c.Calc();
        Usable(c, "A1", false, "an array whose size rests on a function for viewing only");
        Usable(c, "B1", false, "its count of rows");
        Usable(c, "C1", false, "a cell chosen by that count");
    }

    static void ArrayWithoutRoom()
    {
        var b = new Book();
        b.Set("A1", 3).F("B1", "=SEQUENCE(A1)").Set("B5", 555);
        b.F("D1", "=IFERROR(SUM(B1#),781)").F("D2", "=IFERROR(B3,778)").F("D3", "=IFERROR(ROWS(B1#),779)").F("D4", "=B3+1").F("D5", "=COUNT(B1:B4)");
        b.Calc();
        b.Number("D1", 6); b.Number("D2", 3); b.Number("D3", 3); Usable(b, "D2", true, "with room");
        b.Set("A1", 6);
        b.Calc();
        b.Error("B1", ErrorCode.Spill);
        Usable(b, "D1", false, "the fallback for the sum of an array without room");
        Usable(b, "D2", false, "a cell the array had filled");
        Usable(b, "D3", false, "the fallback for its count of rows");
        Usable(b, "D4", false, "arithmetic on a cell the array had filled");
        Usable(b, "D5", false, "a count over cells the array would fill");
        // What stands in the way is typed data, and so is everything outside the range the array wants.
        b.Set("B8", 8).Set("C2", 22);
        b.F("F1", "=B5+1").F("F2", "=SUM(B5:B5)").F("F3", "=A1*2").F("F4", "=SUM(C1:C6)").F("F5", "=COUNT(B7:B9)").F("F6", "=COUNT(B5:B8)").F("F7", "=B7+1");
        b.Calc();
        T.True(b.Usable("B5") && b.Usable("A1") && b.Usable("C2") && b.Usable("B8"), "the typed cells stay usable");
        b.Number("F1", 556); b.Number("F2", 555); b.Number("F3", 12); b.Number("F4", 22); b.Number("F5", 1); b.Number("F7", 1);
        foreach (string at in new[] { "F1", "F2", "F3", "F4", "F5", "F7" }) Usable(b, at, true, "beside an array without room");
        Usable(b, "F6", false, "a count that takes in an empty cell the array wants");
        T.True(!b.S.IsUsable(2, 1) && b.S.IsUsable(6, 1), "an empty cell the array wants is no blank to use; one beyond it is");
        // Room again: everything stands.
        b.Clear("B5");
        b.Calc();
        b.Number("D1", 21); b.Number("D2", 3); b.Number("D3", 6); b.Number("D4", 4); b.Number("F6", 3);
        foreach (string at in new[] { "D1", "D2", "D3", "D4", "D5", "F6" }) Usable(b, at, true, "room again");
        // The formula goes while it has no room: the cells it wanted are blanks like any other.
        b.Set("B5", 555);
        b.Calc();
        Usable(b, "D2", false, "no room once more");
        b.Clear("B1");
        b.Calc();
        b.Number("D2", 0); b.Number("D4", 1);
        foreach (string at in new[] { "D2", "D4", "D5", "F6" }) Usable(b, at, true, "the formula without room is gone");
        T.True(b.S.IsUsable(2, 1), "and its cells are blanks again");
        // Rows put in above the cell in the way: the array has room, and what read the cells it wanted follows.
        var r = new Book();
        r.Set("A1", 4).F("B1", "=SEQUENCE(A1)").Set("B3", 33).F("D1", "=COUNT(B1:B2)").F("D2", "=B2+1");
        r.Calc();
        r.Error("B1", ErrorCode.Spill); Usable(r, "D1", false, "no room"); Usable(r, "D2", false, "no room");
        // One row put in above the cell in the way: still no room, and the cells the array wants are still no blanks.
        T.True(r.W.InsertRows(r.S, 2, 1) == null, "one row put in");
        r.Calc();
        r.Error("B1", ErrorCode.Spill, "still no room"); r.Number("B4", 33);
        Usable(r, "D1", false, "one row in"); Usable(r, "D2", false, "one row in");
        T.True(!r.S.IsUsable(2, 1) && r.S.IsUsable(4, 1), "the new empty cell lies in the range the array wants; the one below the range does not");
        string? refusal = r.W.UndoStructure(r.S);
        T.True(refusal == null, "and taken out again: " + refusal);
        r.Calc();
        r.Error("B1", ErrorCode.Spill, "no room after the undo"); r.Number("B3", 33);
        Usable(r, "D1", false, "after the undo"); Usable(r, "D2", false, "after the undo");
        T.True(!r.S.IsUsable(1, 1) && r.S.IsUsable(4, 1), "the range the array wants is where it was");
        refusal = r.W.RedoStructure(r.S);
        T.True(refusal == null, "and put in once more: " + refusal);
        r.Calc();
        r.Error("B1", ErrorCode.Spill, "no room after the redo");
        Usable(r, "D1", false, "after the redo"); Usable(r, "D2", false, "after the redo");
        // Two more: room.
        T.True(r.W.InsertRows(r.S, 2, 2) == null, "two more rows put in");
        r.Calc();
        r.Number("B1", 1); r.Number("B4", 4); r.Number("B6", 33); r.Number("D1", 2); r.Number("D2", 3);
        Usable(r, "D1", true, "room after the rows came in"); Usable(r, "D2", true, "room after the rows came in");

        // The row of the cell in the way goes: room, and what read the cells the array wanted follows.
        var q = new Book();
        q.Set("A1", 4).F("B1", "=SEQUENCE(A1)").Set("B3", 33).F("D1", "=COUNT(B1:B2)").F("D2", "=B2+1").F("D5", "=B6+1").F("D6", "=B4+1");
        q.Calc();
        Usable(q, "D2", false, "no room"); Usable(q, "D5", true, "below the range the array wants"); Usable(q, "D6", false, "the last cell the array wants");
        T.True(q.W.DeleteRows(q.S, 2, 1) == null, "the row taken out");
        q.Calc();
        q.Number("B1", 1); q.Number("B4", 4); q.Number("D1", 2); q.Number("D2", 3); q.Number("D4", 1); q.Number("D5", 4);
        foreach (string at in new[] { "D1", "D2", "D4", "D5" }) Usable(q, at, true, "room after the row went");
    }

    static void RingOfNames()
    {
        var b = new Book();
        b.W.DefineName("LoopA", "=LoopB+1");
        b.W.DefineName("LoopB", "=LoopA+1");
        b.F("A1", "=LoopA").F("B1", "=IFERROR(LoopA,99)").F("C1", "=ISERROR(LoopB)").F("D1", "=COUNT(LoopA)").F("F1", "=B1+1").F("G1", "=IFERROR(A1,99)");
        b.Calc();
        b.Error("A1", ErrorCode.Circular);
        b.Error("G1", ErrorCode.Circular, "the ring read through a cell");
        foreach (string at in new[] { "B1", "C1", "D1", "F1" }) Usable(b, at, false, "a ring of names");
        b.Error("B1", ErrorCode.Circular, "the ring read through a name inside IFERROR");
        // A name that needs itself, a ring in a branch that is not taken, and a function that calls itself and ends.
        b.W.DefineName("Self", "=Self+1");
        b.W.DefineName("Fact", "=LAMBDA(n,IF(n<2,1,n*Fact(n-1)))");
        b.F("A3", "=IFERROR(Self,5)").F("B3", "=IF(TRUE,1,LoopA)").F("C3", "=Fact(5)").F("D3", "=IF(FALSE,1,LoopA)");
        b.Calc();
        b.Error("A3", ErrorCode.Circular, "a name that needs itself");
        b.Number("B3", 1); Usable(b, "B3", true, "a ring in the branch that is not taken");
        b.Number("C3", 120); Usable(b, "C3", true, "a function that calls itself and ends");
        b.Error("D3", ErrorCode.Circular, "a ring in the branch that is taken");
        // The same formulas in a workbook whose names make no ring: ordinary results. (The engine takes its names
        // before its formulas, as a file gives them; a name defined again later is not a case it has.)
        b = new Book();
        b.W.DefineName("LoopA", "=LoopB+1");
        b.W.DefineName("LoopB", "=5");
        b.F("A1", "=LoopA").F("B1", "=IFERROR(LoopA,99)").F("C1", "=ISERROR(LoopB)").F("D1", "=COUNT(LoopA)").F("F1", "=B1+1").F("G1", "=IFERROR(A1,99)").F("D3", "=IF(FALSE,1,LoopA)");
        b.Calc();
        b.Number("A1", 6); b.Number("B1", 6); b.Number("D1", 1); b.Number("F1", 7); b.Number("G1", 6); b.Number("D3", 6);
        foreach (string at in new[] { "A1", "B1", "C1", "D1", "F1", "G1", "D3" }) Usable(b, at, true, "no ring");
    }

    static void OutByItsWholeSize()
    {
        // A total of numbers that cancel: the file says 0, and it is 0.02. Three numbers added are out by a rounding
        // step each, not by a share of the largest that the statistical functions are allowed.
        var b = new Book();
        b.Set("A1", 98765432109.87).Set("A2", -98765432109.87).Set("A3", 0.02);
        b.Set("C1", 1E+15).Set("C2", -1E+15).Set("C3", 1);
        b.Saved("B1", "=SUM(A1:A3)", Value.Num(0));
        b.Saved("B2", """=IF(ROUND(B1,2)=0,"balanced","out by "&ROUND(B1,2))""", Value.Str("balanced"));
        b.Saved("D1", "=SUM(C1:C3)", Value.Num(500));
        b.Saved("D2", "=AVERAGE(C1:C3)", Value.Num(100));
        var found = b.W.VerifySaved();
        T.Same(found.Count, 3, "differences: the two totals and the mean");
        foreach (string at in new[] { "B1", "D1", "D2" }) T.True(b.State(at).Held && !b.Usable(at), at + " is on hold");
        Usable(b, "B2", false, "what reads the total on hold");
        b.W.ReleaseHolds();
        b.Number("B1", 0.02); b.Number("D1", 1); b.Number("D2", 1.0 / 3);
        b.Text("B2", "out by 0.02", "the conclusion drawn from the total");
        foreach (string at in new[] { "B1", "B2", "D1", "D2" }) Usable(b, at, true, "worked out here after the release");

        // A sum of squares less the squared mean loses most of its figures in any program. The file's 0.13 for what is
        // 0.1 is still another answer: a difference, and what reads it waits with it.
        b = new Book();
        for (int r = 0; r < 5; r++) b.S.SetNumber(r, 4, 100000.1 + r * 0.1);
        b.Saved("F1", "=SUMSQ(E1:E5)-5*AVERAGE(E1:E5)^2", Value.Num(0.13));
        b.Saved("G1", "=SQRT(F1/4)", Value.Num(Math.Sqrt(0.13 / 4)));
        found = b.W.VerifySaved();
        T.True(found.Count == 1 && b.State("F1").Held, $"the file's 0.13 is a difference ({found.Count})");
        Usable(b, "G1", false, "what reads the number on hold");
        b.W.ReleaseHolds();
        double here = b.Eval("=SUMSQ(E1:E5)-5*AVERAGE(E1:E5)^2", "Z1").Number;
        T.True(Math.Abs(here - 0.1) < 0.001, "worked out here it is 0.1 or close to it: " + here);
        T.Same(b.V("F1").Number, here, "after the release F1 holds the number worked out here");
        T.Same(b.V("G1").Number, Math.Sqrt(here / 4), "and G1 is worked out from it");
        foreach (string at in new[] { "F1", "G1" }) Usable(b, at, true, "worked out here");

        // A saved number that does pass the second look: a mean less a number close to it, saved a rounding step of
        // the mean away. The number that counts is the one worked out here, in the cell and for whatever reads it; a
        // test that falls on the other side with the file's number is a difference, not a silent change.
        b = new Book();
        for (int r = 0; r < 5; r++) b.S.SetNumber(r, 4, 100000.1 + r * 0.1);
        double mid = b.Eval("=(AVERAGE(E1:E5)-100000.3)*1", "Z1").Number;
        b.Clear("Z1");
        double theirs = mid + 1E-9;
        T.True(Math.Abs(mid) < 1E-10, "the mean less 100000.3 is next to nothing: " + mid);
        b.Saved("F1", "=(AVERAGE(E1:E5)-100000.3)*1", Value.Num(theirs));
        b.Saved("G1", "=F1*1E9", Value.Num(theirs * 1E9));
        b.Saved("I1", "=IF(F1>5E-10,1,0)", Value.Num(1));
        b.F("H1", "=IF(F1>5E-10,1,0)");
        found = b.W.VerifySaved();
        T.True(found.Count == 1 && found[0].Col == 8 && b.State("I1").Held, $"one difference, the test that falls on the other side ({found.Count})");
        T.Same(b.V("F1").Number, mid, "F1 holds the number worked out here, not the file's");
        T.Same(b.V("G1").Number, mid * 1E9, "G1 is worked out from it, and its saved number passes as rounding too");
        b.Number("H1", 0);
        foreach (string at in new[] { "F1", "G1", "H1" }) Usable(b, at, true, "confirmed, with the number worked out here");
        T.True(b.W.ConfirmedAsRounding >= 2, $"both passed by the second look ({b.W.ConfirmedAsRounding})");
    }
    /// <summary>Each formula is not calculated: an error that is "not calculated", and not usable.</summary>
    static void NotCalculated(Book b, string[] formulas, string column)
    {
        for (int i = 0; i < formulas.Length; i++) b.F(column + (i + 1), formulas[i]);
        b.Calc();
        for (int i = 0; i < formulas.Length; i++)
        {
            Value v = b.V(column + (i + 1));
            T.True(v.IsError && v.Error == ErrorCode.Unsupported && !b.Usable(column + (i + 1)), $"{formulas[i]}: expected not calculated, got {Book.Show(v)}{(b.Usable(column + (i + 1)) ? ", usable" : "")}");
        }
    }

    static void QuotedReferenceNotRead()
    {
        var b = new Book();
        b.Set("A1", 5).Set("A2", 6);
        NotCalculated(b,
        [
            "=IFERROR(VLOOKUP(A1,'[1]Price list'!$A$1:$B$9,2,FALSE),0)",
            """=IF(ISNUMBER(MATCH(A2,'[1]Price list'!$A$1:$A$9,0)),"listed","not listed")""",
            "=IFERROR(SUM('Jan 2024:Feb 2024'!B2),0)",
            "=COUNT('Jan 2024:Feb 2024'!B2)",
            "=ISERROR('[Budget 2024.xlsx]Sheet1'!A1)",
            "=IFERROR(VLOOKUP(A1,[1]Prices!$A$1:$B$9,2,FALSE),0)",
            "=IFERROR(SUM(Jan:Mar!A1),0)",
            "=IFERROR(SUM('January:Mar'!A1),0)",
            "=IFERROR('[1]Price list'!$A$1:$A$3,0)",
        ], "C");
        // A worksheet that is not there is #REF!, as in Excel, and IFERROR may answer for it.
        b.F("E1", "=IFERROR('No such sheet'!A1,7)").F("E2", "=IFERROR(Nowhere!A1,7)");
        b.Calc();
        b.Number("E1", 7); b.Number("E2", 7);
        // A saved 0 is not confirmed, and a saved price is not put on hold to become 0 on release.
        b.Saved("G1", "=IFERROR(VLOOKUP(A1,'[1]Price list'!$A$1:$B$9,2,FALSE),0)", Value.Num(0));
        b.Saved("G2", "=IFERROR(VLOOKUP(A1,'[1]Price list'!$A$1:$B$9,2,FALSE),0)", Value.Num(12.5));
        var found = b.W.VerifySaved();
        T.Same(found.Count, 0, "differences");
        foreach (string at in new[] { "G1", "G2" }) T.True(!b.Usable(at) && b.State(at).Preview && !b.State(at).Held, at + " keeps the file's value, for viewing only");
        b.Number("G1", 0); b.Number("G2", 12.5);
        b.W.ReleaseHolds();
        b.Number("G2", 12.5, "after a release");
        T.True(!b.Usable("G2"), "and it is still for viewing only");
    }

    static void IndirectNotRead()
    {
        var b = new Book();
        b.F("A1", "=SEQUENCE(3)").Set("B1", 40);
        b.F("C1", """=IFERROR(SUM(INDIRECT("A1#")),0)""").F("C2", """=COUNT(INDIRECT("A1#"))""").F("C3", """=INDIRECT("A2")""").F("C4", """=INDIRECT("=A1")""");
        b.F("C5", """=IFERROR(INDIRECT("'No such sheet'!A1"),7)""").F("C6", """=IFERROR(INDIRECT("12"),7)""").F("C7", """=IFERROR(INDIRECT("B1#"),7)""").F("C8", """=IFERROR(INDIRECT("SUM(A1:A3)"),7)""");
        b.Calc();
        b.Number("C1", 6); b.Number("C2", 3); b.Number("C3", 2); b.Error("C4", ErrorCode.Ref);
        b.Number("C5", 7, "a worksheet that is not there"); b.Number("C6", 7, "a number is no reference"); b.Number("C7", 7, "the array of a cell that has no formula"); b.Number("C8", 7, "a formula is no reference");
        NotCalculated(b,
        [
            """=IFERROR(SUM(INDIRECT("Table1[Age]")),0)""",
            """=IFERROR(INDIRECT("[Book2.xlsx]Sheet1!A1"),0)""",
            """=IFERROR(INDIRECT("'[Book2.xlsx]Sheet 1'!A1"),0)""",
            """=COUNT(INDIRECT("Table1[#All]"))""",
        ], "E");
    }

    static void ElementNotCalculated()
    {
        var b = new Book();
        b.Set("A1", 3).Set("A2", 0).Set("A3", 4);
        // The density at 0 where its limit is not nothing: Excel shows 0 there, which it is not.
        NotCalculated(b,
        [
            "=WEIBULL.DIST(A2,1,3,FALSE)",
            "=COUNT(WEIBULL.DIST(A1:A3,1,3,FALSE))",
            "=SUM(IFERROR(WEIBULL.DIST(A1:A3,1,3,FALSE),0))",
            "=COUNT(WEIBULL.DIST({0,2},1,3,FALSE))",
            "=SUM(IFERROR(BETA.DIST({2,3},1,3,FALSE,2,6),0))",
            "=COUNT(WEIBULL.DIST(A1:A3,{1,1},3,FALSE))",
        ], "C");
        b.F("E1", "=SUM(COMBINA({3,4},2))").F("E2", "=SUM(-A1:A3)").F("E3", "=COUNT(COMBINA(A1:A3,2))").F("E4", "=SUM(IFERROR(COMBINA(A1:A3,2),0))");
        b.Calc();
        // Of nothing no two can be taken: #NUM! for that element, which COUNT passes over and IFERROR replaces.
        b.Number("E1", 16); b.Number("E2", -7); b.Number("E3", 2); b.Number("E4", 16);
        foreach (string at in new[] { "E1", "E2", "E3", "E4" }) Usable(b, at, true, "every element is calculated");
    }

    static void RowsOfAnError()
    {
        var b = new Book();
        b.Set("A2", "a").Set("A3", "b").Set("A4", "a").Set("B2", 30).Set("B3", 41).Set("B4", 52);
        b.F("D1", """=ROWS(FILTER(B2:B4,A2:A4="c"))""").F("D2", """=IFERROR(ROWS(FILTER(B2:B4,A2:A4="c")),0)""").F("D3", "=IFERROR(ROWS(UNIQUE(FILTER(A2:A4,B2:B4>60))),0)");
        b.F("D4", "=IFERROR(COLUMNS(NA()),0)").F("D5", "=COLUMNS(1/0)").F("D6", """=ROWS(FILTER(B2:B4,A2:A4="a"))""").F("D7", "=ROWS(B2:B4)").F("D8", "=COLUMNS({1,2,3})");
        b.F("D9", "=ROWS({#N/A})").F("D10", "=ROWS(5)").F("D11", "=COLUMNS(B2:C2*2)").F("D12", "=IFERROR(ROWS(SORT(NA())),0)").F("D13", "=IFERROR(COLUMNS(TRANSPOSE(1/0)),0)").F("D14", "=ROWS(SORT({3;#N/A;1}))");
        b.Set("F1", 1).F("F2", "=1/0").F("F3", "=ROWS(F2)").F("F4", "=ROWS(F1:F2)");
        b.Calc();
        b.Error("D1", ErrorCode.Calc); b.Number("D2", 0); b.Number("D3", 0); b.Number("D4", 0); b.Error("D5", ErrorCode.Div0);
        b.Number("D6", 2); b.Number("D7", 3); b.Number("D8", 3); b.Number("D9", 1, "an array of one error is an array"); b.Number("D10", 1); b.Number("D11", 2);
        b.Number("D12", 0); b.Number("D13", 0); b.Number("D14", 3, "an error among the elements is an element");
        b.Number("F3", 1, "a cell that holds an error is one row"); b.Number("F4", 2);
        foreach (string at in new[] { "D2", "D3", "D4", "D6", "D7", "D8" }) Usable(b, at, true, "an ordinary result");
    }

    static void NoMinusZero()
    {
        var b = new Book();
        b.Set("A1", 0).Set("A2", 4);
        b.F("B1", "=-A1").F("B2", "=A1*2").F("B3", "=-A2").F("B4", "=ROUND(-0.3,0)");
        b.F("C1", "=ROWS(UNIQUE(B1:B4))").F("C2", "=COUNT(UNIQUE(B1:B2))").F("C3", "=ATAN2(-1,B1)").F("C4", "=ATAN2(-1,B2)").F("C5", """=B1&"|"&B4""").F("C6", "=1/B1");
        b.F("C7", "=ROWS(UNIQUE(A1:A2*-1))").F("C8", "=ROWS(UNIQUE({0;0;0}*{1;-1;2}))").F("C9", "=SUM(ATAN2(-1,A1:A1*{-1,1}))");
        b.F("E1", "={4;0}*-1").F("G1", "=A1*-1").F("G2", "=0/-5").F("G3", "=-0").F("G4", "=CEILING(-0.5,1)").F("G5", "=TRUNC(-0.2)").F("G6", "=PRODUCT(-1,0)").F("G7", "=MIN(-A1,0)");
        b.Calc();
        b.Number("C1", 2); b.Number("C2", 1); b.Number("C3", Math.PI); b.Number("C4", Math.PI); b.Text("C5", "0|0"); b.Error("C6", ErrorCode.Div0);
        b.Number("C7", 2); b.Number("C8", 1); b.Number("C9", 2 * Math.PI);
        foreach (string at in new[] { "B1", "B2", "B4", "E2", "G1", "G2", "G3", "G4", "G5", "G6", "G7" })
        {
            var (row, col) = Book.At(at);
            T.True(b.V(at).IsNumber && b.V(at).Number == 0, at + " is 0: " + Book.Show(b.V(at)));
            T.True(BitConverter.DoubleToInt64Bits(b.S.GetNumber(row, col)) == 0, at + " holds 0, not minus zero");
        }
    }

    static void NotCalculatedAt(Book b, string a1, string what)
    {
        Value v = b.V(a1);
        T.True(v.IsError && v.Error == ErrorCode.Unsupported && !b.Usable(a1), $"{what}: {a1} should be not calculated, and holds {Book.Show(v)}{(b.Usable(a1) ? " (usable)" : "")}");
    }

    static void CellsAnArrayCouldFill()
    {
        // (a) The array is not calculated: the cells it filled are no blanks to count or total.
        var a = new Book();
        a.Set("A1", 3).Set("A2", 1).Set("A3", 2).F("B1", "=SORT(A1:A3*2)");
        a.F("C1", "=SUM(B2:B3)").F("C2", "=COUNT(B2:B3)").F("C3", "=IF(B3=\"\",\"two at most\",\"three\")");
        // Beside it: cells below the first cell that holds something, another column, and the typed cell itself.
        a.Set("B6", 60).F("E1", "=COUNT(B7:B9)").F("E2", "=SUM(D2:D3)").F("E3", "=B6+1").F("E4", "=IF(B8=\"\",\"empty\",\"held\")");
        // References made as the formula is worked out: nothing names the cells they read.
        a.F("G1", "=SUM(INDIRECT(\"B2:B3\"))").F("G2", "=COUNT(OFFSET(B1,1,0,2,1))").F("G3", "=COUNT(INDIRECT(\"B7:B9\"))");
        a.Calc();
        a.Number("G1", 10); a.Number("G2", 2); a.Number("G3", 0);
        foreach (string at in new[] { "G1", "G2", "G3" }) Usable(a, at, true, "a reference made at run time, beside an array with a result");
        a.Number("C1", 10); a.Number("C2", 2); a.Text("C3", "three");
        foreach (string at in new[] { "C1", "C2", "C3", "E1", "E2", "E3", "E4" }) Usable(a, at, true, "an array with a result");
        a.Set("A1", "1,5");
        a.Calc();
        NotCalculatedAt(a, "B1", "SORT of an array that holds an error");
        foreach (string at in new[] { "C1", "C2", "C3" }) NotCalculatedAt(a, at, "what reads the cells an array that is not calculated had filled");
        foreach (string at in new[] { "G1", "G2" }) NotCalculatedAt(a, at, "a reference made at run time to those cells, in the same calculation");
        a.Number("G3", 0); Usable(a, "G3", true, "a reference made at run time to cells the array could not reach");
        a.Number("E1", 0); a.Number("E2", 0); a.Number("E3", 61); a.Text("E4", "empty");
        foreach (string at in new[] { "E1", "E2", "E3", "E4" }) Usable(a, at, true, "beside an array that is not calculated");
        T.True(!a.Usable("B2") && !a.Usable("B5") && a.Usable("B6") && a.Usable("B7") && a.Usable("D2"), "the empty cells down to the first cell that holds something are no blanks to use");
        // A typed cell in the way shortens what the array could reach; taken away again, it is as before.
        a.Set("B3", 33);
        a.Calc();
        NotCalculatedAt(a, "C1", "a total over an empty cell the array could reach and a typed one");
        a.Text("C3", "three"); Usable(a, "C3", true, "a typed cell is read as it is");
        T.True(!a.Usable("B2") && a.Usable("B3") && a.Usable("B4") && a.Usable("B5"), "the array could reach no further than the typed cell");
        a.F("E5", "=COUNT(B4:B5)");
        a.Calc();
        a.Number("E5", 0); Usable(a, "E5", true, "below the typed cell");
        a.Clear("B3");
        a.Calc();
        NotCalculatedAt(a, "E5", "the typed cell gone, the array could reach these cells again");
        NotCalculatedAt(a, "C3", "and this one");
        // The doubt goes when the array has a result again.
        a.Set("A1", 3);
        a.Calc();
        a.Number("B1", 2); a.Number("C1", 10); a.Number("C2", 2); a.Text("C3", "three"); a.Number("E5", 0); a.Number("G1", 10); a.Number("G2", 2);
        Usable(a, "G1", true, "a reference made at run time, with a result again"); Usable(a, "G2", true, "another, with a result again");
        foreach (string at in new[] { "B1", "B2", "B3", "B4", "C1", "C2", "C3", "E1", "E5" }) Usable(a, at, true, "with a result again");
        // Rows put in above: the doubt moves with the formula.
        a.Set("A1", "1,5");
        a.Calc();
        T.True(a.W.InsertRows(a.S, 0, 2) == null, "two rows put in above");
        a.Calc();
        NotCalculatedAt(a, "B3", "the array, two rows further down");
        NotCalculatedAt(a, "C3", "what reads the cells it could fill, after the rows");
        a.Number("E3", 0); Usable(a, "E3", true, "beside it, after the rows");
        T.True(a.Usable("B1") && a.Usable("B2") && !a.Usable("B4") && a.Usable("B8"), "the cells above the formula are blanks to use; those below it are not");
        T.True(a.W.UndoStructure(a.S) == null, "the rows taken out again");
        a.Calc();
        NotCalculatedAt(a, "C1", "after Undo");
        T.True(!a.Usable("B2") && a.Usable("B6") && a.Usable("B7"), "after Undo the doubt is where it was");

        // (b) An array on hold, and an edit that would make it longer.
        var b = new Book();
        b.W.BeginLoad();
        b.Set("C1", 1).Set("C2", 1).Set("C3", 0).Set("C4", 0).Set("D1", 10).Set("D2", 20).Set("D3", 30).Set("D4", 40).Set("A2", 20);
        b.S.LoadFormula(0, 0, "=FILTER(D1:D4,C1:C4=1)", Value.Num(11), hasSaved: true, held: false, FormulaKind.Dynamic, 2, 1);
        b.S.LoadFormula(0, 5, "=SUM(A3:A4)", default, hasSaved: false);
        b.S.LoadFormula(1, 5, "=SUM(E3:E4)", default, hasSaved: false);
        b.S.LoadFormula(0, 6, "=COUNT(A3:A4)", Value.Num(0), hasSaved: true);
        b.S.LoadFormula(1, 6, "=COUNT(E3:E4)", Value.Num(0), hasSaved: true);
        b.W.EndLoad();
        b.W.VerifySaved();
        b.Calc();
        T.True(b.State("A1").Held, "the array whose first value differs from the file's is on hold");
        b.Number("G1", 0); Usable(b, "G1", false, "a saved count of the cells below an array that went on hold");
        b.Number("G2", 0); Usable(b, "G2", true, "a saved count of empty cells in another column");
        b.Set("C3", 1).Set("C4", 1);
        b.Calc();
        b.Number("A1", 11); b.Number("F1", 0);
        Usable(b, "F1", false, "a total over the cells an array on hold would fill");
        b.Number("F2", 0); Usable(b, "F2", true, "a total over empty cells in another column");
        b.W.ReleaseHolds();
        b.Number("A1", 10); b.Number("A4", 40); b.Number("F1", 70); b.Number("G1", 2);
        Usable(b, "F1", true, "with the results worked out here");
        Usable(b, "G1", true, "the count, with the results worked out here");

        // An array formula that the file gives as on hold, and one whose saved result nothing has confirmed yet.
        foreach (bool held in new[] { true, false })
        {
            var f = new Book();
            f.W.BeginLoad();
            f.Set("A2", 2);
            f.S.LoadFormula(0, 0, "=SEQUENCE(2)", Value.Num(1), hasSaved: true, held, FormulaKind.Dynamic, 2, 1);
            f.S.LoadFormula(0, 2, "=SUM(A3:A4)", default, hasSaved: false);
            f.S.LoadFormula(1, 2, "=SUM(D3:D4)", default, hasSaved: false);
            f.W.EndLoad();
            string what = held ? "an array the file gives as on hold" : "an array whose saved result is not confirmed yet";
            T.True(!f.Usable("A3") && f.Usable("D3"), what + ": the cells below it are no blanks to use from the start");
            f.Calc();
            f.Number("C1", 0); Usable(f, "C1", false, "a total below " + what);
            f.Number("C2", 0); Usable(f, "C2", true, "a total in another column, beside " + what);
            f.W.VerifySaved();
            f.Calc();
            T.True(f.State("A1").Held == held, what + ": on hold after the comparison only if the file said so");
            Usable(f, "C1", !held, "after the comparison, a total below " + what);
            f.W.ReleaseHolds();
            f.Number("A2", 2); f.Number("C1", 0); Usable(f, "C1", true, "after the release, a total below " + what);
        }

        // (c) The size rests on a result on hold.
        var c = new Book();
        c.W.BeginLoad();
        c.S.LoadFormula(0, 1, "=1+4", Value.Num(2), hasSaved: true, held: false);
        c.W.EndLoad();
        c.W.VerifySaved();
        c.F("A1", "=SEQUENCE(B1)").F("C1", "=SUM(A3:A6)").F("C2", "=SUM(D3:D6)");
        c.Calc();
        T.True(c.State("B1").Held, "the sum that differs from the file's is on hold");
        c.Number("A2", 2); c.Number("C1", 0);
        Usable(c, "C1", false, "a total below an array whose size rests on a result on hold");
        Usable(c, "C2", true, "a total in another column");
        c.W.ReleaseHolds();
        c.Number("B1", 5); c.Number("A5", 5); c.Number("C1", 12);
        Usable(c, "C1", true, "with the results worked out here");

        // (d) The size rests on a result for viewing only.
        var d = new Book();
        d.F("B1", "=YEAR(TODAY())-YEAR(TODAY())+2").F("A1", "=SEQUENCE(B1)").F("C1", "=IF(A3=\"\",\"two at most\",\"more\")").F("C2", "=IF(D3=\"\",\"empty\",\"held\")");
        d.Calc();
        d.Number("A2", 2); d.Text("C1", "two at most");
        Usable(d, "C1", false, "a test of the cell below an array whose size is for viewing only");
        d.Text("C2", "empty"); Usable(d, "C2", true, "a test of an empty cell in another column");
        // A formula that is certain to give one value casts no doubt, whatever it rests on.
        d.F("E1", "=YEAR(TODAY())-YEAR(TODAY())+2").F("G1", "=IF(E2=\"\",\"empty\",\"held\")").F("G2", "=COUNT(E2:F9)");
        d.Calc();
        Usable(d, "E1", false, "a single value for viewing only");
        d.Text("G1", "empty"); Usable(d, "G1", true, "below a formula that gives one value");
        d.Number("G2", 0); Usable(d, "G2", true, "a count below and beside it");
        // The size no longer rests on it: the doubt goes.
        d.Set("B1", 2);
        d.Calc();
        d.Text("C1", "two at most"); Usable(d, "C1", true, "the size typed in");

        // (e) The array reads what reads the cells it fills.
        var e = new Book();
        e.Set("A1", 3).F("B1", "=SEQUENCE(A1)*C1").F("C1", "=B2+1").F("D1", "=B3+1").F("E1", "=F3+1");
        e.Calc();
        e.Error("B1", ErrorCode.Circular); e.Error("C1", ErrorCode.Circular); e.Error("D1", ErrorCode.Circular);
        e.Number("E1", 1); Usable(e, "E1", true, "beside the ring");
        // Again, to the same end.
        e.Set("A1", 3);
        e.Calc();
        e.Error("B1", ErrorCode.Circular); e.Error("C1", ErrorCode.Circular); e.Error("D1", ErrorCode.Circular);
        // One value: no cell of the array is read any more, and the ring is gone.
        e.Set("A1", 1);
        e.Calc();
        e.Number("B1", 1); e.Number("C1", 1); e.Number("D1", 1);
        foreach (string at in new[] { "B1", "C1", "D1" }) Usable(e, at, true, "the ring gone");
    }

    static void LcmAndVdbEnd()
    {
        var b = new Book();
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        b.F("A1", "=LCM(SEQUENCE(700))").F("A2", "=LCM(1E+308,1E+10,7)").F("A3", "=LCM(4,6)").F("A4", "=LCM(SEQUENCE(20))").F("A5", "=LCM(2^52,3)").F("A6", "=LCM(2^52,2)");
        b.F("B1", "=VDB(100000,1,1E+100,1E+15,1E+15,2958465)").F("B2", "=VDB(100000,1,1E+9,1E+9-1,1E+9)").F("B3", "=VDB(2400,300,10,0,1)");
        b.Calc();
        double seconds = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalSeconds;
        b.Error("A1", ErrorCode.Num); b.Error("A2", ErrorCode.Num); b.Number("A3", 12); b.Number("A4", 232792560); b.Error("A5", ErrorCode.Num); b.Number("A6", 4503599627370496);
        foreach (string at in new[] { "B1", "B2" }) T.True(b.V(at).IsError && b.V(at).Error == ErrorCode.Unsupported, at + " is not calculated: " + Book.Show(b.V(at)));
        b.Number("B3", 480);
        T.True(seconds < 2 * T.Slower, $"they end at once ({seconds:0.00} s)");
    }

    static void NoInfinity()
    {
        var b = new Book();
        b.Set("A1", 1E+308);
        string[] formulas =
        [
            "=DEGREES(1E+308)", "=SQRTPI(1E+308)", "=QUOTIENT(100000,1E-307)", "=MAX(SEQUENCE(3,1,,1E+308))", "=1/DEGREES(1E+308)",
            "=DEGREES(A1)", "=IFERROR(1/DEGREES(A1),7)*0+1/DEGREES(A1)", "=SUM(1/SEQUENCE(3,1,,1E+308))", "=SUM(DEGREES(A1:A1)*{1,2})",
            "=COUNT(1/DEGREES(A1:A1))", "=A1*10", "=A1+A1", "=-A1*10", "=A1^2", "=EXP(710)", "=FACT(170)*1000", "=SUMSQ(A1,A1)", "=PRODUCT(A1,10)",
        ];
        for (int i = 0; i < formulas.Length; i++) b.F("C" + (i + 1), formulas[i]);
        b.F("E1", "=MEDIAN(1E+308,-1E+308)").F("E2", "=MEDIAN(1E+308,9E+307)").F("E3", "=AVERAGE(1E+308,1E+308)").F("E4", "=QUARTILE({1E+308,-1E+308},2)");
        b.F("G1", "=SEQUENCE(3,1,,1E+308)");
        b.Calc();
        for (int i = 0; i < formulas.Length; i++)
        {
            string at = "C" + (i + 1);
            Value v = b.V(at);
            T.True(!(v.IsNumber && !double.IsFinite(v.Number)), formulas[i] + " leaves no number that is not one");
            if (i != 9) T.True(v.IsError && v.Error == ErrorCode.Num, $"{formulas[i]}: expected #NUM!, got {Book.Show(v)}");
        }
        b.Number("C10", 0);
        b.Number("E1", 0); b.Number("E2", 9.5E+307); b.Number("E3", 1E+308); b.Number("E4", 0);
        b.Number("G1", 1); b.Number("G2", 1E+308); b.Error("G3", ErrorCode.Num);

        // Through a session: the reply to such an edit can be written, and the other cells of the edit are answered too.
        var builder = new FormulaSession.Builder();
        var s = builder.AddSheet("S");
        builder.AddCell(s, 0, 0, 1, 1E+308, null, null);
        builder.AddCell(s, 3, 0, 1, 1, null, null);
        builder.AddCell(s, 3, 1, 0, 0, null, "A4*2");
        var session = builder.Finish();
        var reply = Ask(session, """{"action":"edit","cells":[[0,0,3,1,21],[0,2,0,0,null,null,"DEGREES(A1)","d"]]}""");
        T.True(!reply.TryGetProperty("error", out _), "the edit is answered: " + reply.GetRawText()[..Math.Min(200, reply.GetRawText().Length)]);
        T.True(s.GetNumber(3, 0) == 21 && s.GetNumber(3, 1) == 42 && s.IsUsable(3, 1), "A4 and what reads it: " + Show(s, "A4") + ", " + Show(s, "B4"));
        T.True(s.GetValue(0, 2).IsError && s.GetValue(0, 2).Error == ErrorCode.Num, "C1: " + Show(s, "C1"));
    }

    static void NumberTooLarge()
    {
        var b = new Book();
        b.W.BeginLoad();
        b.Saved("A1", "=1E400", Value.Num(123));
        b.Saved("A2", "=-1E400", Value.Num(123));
        b.Saved("A3", "=1E308*10", Value.Num(123));
        b.Saved("A4", "=1E308", Value.Num(1E308));
        b.Saved("A5", "=12345678901234567890123456789E380", Value.Num(123));
        b.Saved("A6", "=VALUE(\"1E400\")", Value.Num(123));
        b.Saved("A7", "=\"1E400\"+0", Value.Num(123));
        b.Saved("A8", "=1E-400", Value.Num(0));
        b.W.EndLoad();
        b.Calc();
        b.W.VerifySaved();
        b.Calc();
        foreach (string at in new[] { "A1", "A2", "A3", "A5", "A6", "A7" })
        {
            Usable(b, at, false, "a saved 123 beside a number too large to hold");
            T.True(!(b.V(at).IsNumber && !double.IsFinite(b.V(at).Number)), at + " holds no number that is not a number");
        }
        Usable(b, "A4", true, "a large number that can be held");
        b.F("C1", "=1E400").F("C2", "=1/C1").F("C3", "=IFERROR(C1,5)").F("C4", "=1E308*10").F("C5", "=IFERROR(1/C4,7)");
        b.Calc();
        foreach (string at in new[] { "C1", "C2", "C3" }) Usable(b, at, false, "typed in, a number too large to hold");
        b.Error("C4", ErrorCode.Num); b.Number("C5", 7);

        // Through a session: one edit of three cells, the first of them a plain number.
        var builder = new FormulaSession.Builder();
        var s = builder.AddSheet("S");
        builder.AddCell(s, 0, 0, 1, 2, null, null);
        var session = builder.Finish();
        var reply = Ask(session, """{"action":"edit","cells":[[0,0,1,1,5],[0,1,0,0,null,null,"1E400","d"],[0,2,0,0,null,null,"1/B1","d"]]}""");
        T.True(!reply.TryGetProperty("error", out _), "the edit is answered, not refused half done: " + reply.GetRawText()[..Math.Min(200, reply.GetRawText().Length)]);
        T.True(s.GetNumber(1, 0) == 5 && !s.IsUsable(0, 1) && !s.IsUsable(0, 2), "the plain number is in, and neither formula is a result to use: " + Show(s, "B1") + ", " + Show(s, "C1"));
        var window = Ask(session, """{"action":"window","sheet":0,"row":0,"col":0,"rows":2,"cols":3}""");
        T.True(!window.TryGetProperty("error", out _), "and the cells can be read afterwards");
    }

    static void ForeignErrorLabel()
    {
        foreach (string label in new[] { "#GETTING_DATA", "#FIELD!", "#BUSY!", "#CONNECT!", "#BLOCKED!", "#UNKNOWN!", "#PYTHON!", "#TIMEOUT!", "#EXTERNAL!", "#NOSUCH!" })
            foreach (bool json in new[] { false, true })
            {
                FormulaSession session;
                if (json)
                {
                    string reply = $$"""
                        {"id":"x","name":"t.xlsx","sheets":[{"name":"S","rows":3,"columns":5,"hidden":false,"cells":[
                          {"col":0,"row":0,"text":"{{label}}","kind":"error","formula":""},
                          {"col":0,"row":1,"text":"2","kind":"number","formula":""},
                          {"col":0,"row":2,"text":"{{label}}","kind":"text","formula":""},
                          {"col":1,"row":0,"text":"","kind":"blank","formula":"ISERROR(A1)"},
                          {"col":2,"row":0,"text":"","kind":"blank","formula":"SUM(A1:A2)"},
                          {"col":3,"row":0,"text":"","kind":"blank","formula":"COUNT(A1:A2)"},
                          {"col":4,"row":0,"text":"","kind":"blank","formula":"IFERROR(A1,7)"},
                          {"col":1,"row":1,"text":"{{label}}","kind":"error","formula":"A2*1"},
                          {"col":1,"row":2,"text":"","kind":"blank","formula":"ISTEXT(A3)"},
                          {"col":2,"row":2,"text":"","kind":"blank","formula":"LEN(A3)"},
                          {"col":2,"row":1,"text":"","kind":"blank","formula":"A1+1"}]}],
                         "calculation":{"mode":"auto","names":[]} }
                        """;
                    session = FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(reply), out _)!;
                }
                else
                {
                    var builder = new FormulaSession.Builder();
                    var sheet = builder.AddSheet("S");
                    builder.AddCell(sheet, 0, 0, 6, double.NaN, label, null);
                    builder.AddCell(sheet, 1, 0, 1, 2, null, null);
                    builder.AddCell(sheet, 2, 0, 2, double.NaN, label, null);
                    builder.AddCell(sheet, 0, 1, 0, double.NaN, null, "ISERROR(A1)");
                    builder.AddCell(sheet, 0, 2, 0, double.NaN, null, "SUM(A1:A2)");
                    builder.AddCell(sheet, 0, 3, 0, double.NaN, null, "COUNT(A1:A2)");
                    builder.AddCell(sheet, 0, 4, 0, double.NaN, null, "IFERROR(A1,7)");
                    builder.AddCell(sheet, 1, 1, 6, double.NaN, label, "A2*1");
                    builder.AddCell(sheet, 2, 1, 0, double.NaN, null, "ISTEXT(A3)");
                    builder.AddCell(sheet, 2, 2, 0, double.NaN, null, "LEN(A3)");
                    builder.AddCell(sheet, 1, 2, 0, double.NaN, null, "A1+1");
                    session = builder.Finish();
                }
                var s = session.Workbook.Sheets[0];
                string what = label + (json ? " from a reader's reply" : " handed over in memory");
                T.True(s.GetValue(0, 0).IsError && !s.IsUsable(0, 0), what + ": the cell is an error: " + Show(s, "A1"));
                string shown = Value.ErrorText(s.GetValue(0, 0).Error);
                T.True(shown == (label == "#NOSUCH!" ? "#UNSUPPORTED!" : label), what + ": shown as " + shown);
                foreach (string at in new[] { "B1", "C1", "D1", "E1", "C2" })
                    T.True(!s.IsUsable(Book.At(at).Row, Book.At(at).Col), what + ": " + at + " is no result to use, and holds " + Show(s, at));
                T.True(!s.IsUsable(1, 1), what + ": a formula saved with it is not confirmed: " + Show(s, "B2"));
                T.True(s.GetValue(2, 0).IsText && s.IsUsable(2, 0), what + ": the same characters as text are text");
                T.True(s.GetValue(2, 1).IsBoolean && s.GetValue(2, 1).Boolean && s.IsUsable(2, 1) && s.GetNumber(2, 2) == label.Length && s.IsUsable(2, 2), what + ": and read as text");
                var all = Ask(session, """{"action":"window","sheet":0,"row":0,"col":0,"rows":3,"cols":5}""");
                T.True(!all.TryGetProperty("error", out _) && all.GetRawText().Contains(shown, StringComparison.Ordinal), what + ": the page is given the label");
            }
        // A label the engine knows keeps its ordinary meaning.
        var known = new FormulaSession.Builder();
        var k = known.AddSheet("S");
        known.AddCell(k, 0, 0, 6, double.NaN, "#DIV/0!", null);
        known.AddCell(k, 0, 1, 0, double.NaN, null, "IFERROR(A1,7)");
        known.Finish();
        T.True(k.GetNumber(0, 1) == 7 && k.IsUsable(0, 1), "IFERROR of #DIV/0! is an ordinary result");
    }

    static string FormulaAt(Sheet sheet, string a1)
    {
        var (row, col) = Book.At(a1);
        return (sheet.GetFormula(row, col) ?? "(no formula)").TrimStart('=');
    }

    static void SpacesAreKept()
    {
        // The space between two ranges is Excel's sign for the cells they share (here A2). This engine does not read
        // it: the formula keeps its text and gives no result to use, whatever formula was read before it.
        foreach (int order in new[] { 0, 1, 2 })
        {
            string what = order switch { 0 => " (the name alone entered first)", 1 => " (the two ranges entered first)", _ => " (the two ranges alone)" };
            var b = new Book();
            b.W.DefineName("Female", "Sheet1!$A$1:$A$2");
            b.W.DefineName("Adults", "Sheet1!$A$2:$A$3");
            b.W.DefineName("FemaleAdults", "Sheet1!$A$3");
            b.Set("A1", 3).Set("A2", 20).Set("A3", 20);
            if (order == 0) b.F("B1", "=SUM(FemaleAdults)").F("B2", "=SUM(Female Adults)");
            else if (order == 1) b.F("B2", "=SUM(Female Adults)").F("B1", "=SUM(FemaleAdults)");
            else b.F("B2", "=SUM(Female Adults)");
            b.Calc();
            b.Set("A3", 50);
            b.Calc();
            for (int pass = 0; pass < 3; pass++)
            {
                string when = pass switch { 0 => "", 1 => ", a row put in above", _ => ", the row taken out again" } + what;
                string first = pass == 1 ? "B2" : "B1", second = pass == 1 ? "B3" : "B2";
                if (order != 2)
                {
                    b.Number(first, 50, "the name alone" + when);
                    T.Same(FormulaAt(b.S, first), "SUM(FemaleAdults)", "the formula with the name alone" + when);
                }
                T.Same(FormulaAt(b.S, second), "SUM(Female Adults)", "the formula with the two ranges" + when);
                Value v = b.V(second);
                T.True(!b.Usable(second) || (v.IsNumber && v.Number == 20), "the two ranges" + when + ": no result to use, or 20, and is " + Show(b.S, second));
                if (pass == 0) T.True(b.W.InsertRows(b.S, 0, 1) == null, "a row is put in");
                else if (pass == 1) T.True(b.W.UndoStructure(b.S) == null, "the row is taken out again");
                b.Calc();
            }
        }
        // Spaces that change nothing are kept as they were written, in whatever order the formulas come.
        foreach (bool spacedFirst in new[] { false, true })
        {
            var c = new Book();
            var data = c.W.AddSheet("My Data");
            data.SetNumber(0, 0, 7);
            c.Set("A1", 1).Set("A2", 2).Set("A3", 3);
            (string At, string Formula, double Is)[] plain = [("B1", "A1+A2", 3), ("B3", "SUM(A1:A3)", 6), ("B5", "'My Data'!A1+1", 8), ("B7", "IF(A1=1,\"a\"\"b\",0)", double.NaN)];
            (string At, string Formula, double Is)[] spaced = [("C1", "A1 + A2", 3), ("C3", "SUM(A1 : A3)", 6), ("C5", "'My Data'!A1 + 1", 8), ("C7", "IF(A1=1,\"a\" \"b\",0)", double.NaN)];
            foreach (var (at, formula, _) in spacedFirst ? spaced : plain) c.F(at, "=" + formula);
            foreach (var (at, formula, _) in spacedFirst ? plain : spaced) c.F(at, "=" + formula);
            c.Calc();
            foreach (var (at, formula, expected) in plain.Concat(spaced))
            {
                T.Same(FormulaAt(c.S, at), formula, "the formula as it was written" + (spacedFirst ? " (spaced first)" : " (plain first)"));
                if (!double.IsNaN(expected)) c.Number(at, expected, formula);
            }
            c.Text("B7", "a\"b", "a quotation mark written twice inside text");
            T.True(!c.Usable("C7") && !c.V("C7").IsText, "two texts with a space between are no formula Excel takes: C7 holds " + Show(c.S, "C7"));
        }
    }

    static void LocalNameWhenLinesMove()
    {
        foreach (bool qualified in new[] { false, true })
            foreach (bool columns in new[] { false, true })
            {
                string what = (qualified ? " (the name written with its worksheet" : " (the name written without a worksheet") + (columns ? ", columns)" : ", rows)");
                var b = new Book();
                var other = b.W.AddSheet("Other");
                // The name's cell is B2; C3 holds what would take its place if the row or the column went.
                b.W.DefineName("Scaling", qualified ? "Sheet1!$B$2" : "$B$2", b.S);
                b.Set("B2", 20).Set("B3", 50).Set("C2", 60).Set("C3", 70);
                other.SetNumber(1, 1, 7);
                b.F("E1", "=Scaling").F("F1", "=2*E1");
                other.SetFormula(0, 4, "=Sheet1!Scaling+1");
                b.Calc();
                b.Number("E1", 20, "at first" + what); b.Number("F1", 40, "at first" + what);
                T.True(other.GetNumber(0, 4) == 21, "a formula on another worksheet reads the name's own worksheet" + what + ": " + Show(other, "E1"));

                // The row or column of the name's cell is deleted: the name has lost its cell.
                T.True((columns ? b.W.DeleteColumns(b.S, 1, 1) : b.W.DeleteRows(b.S, 1, 1)) == null, "deleted");
                b.Calc();
                string e = columns ? "D1" : "E1", f = columns ? "E1" : "F1";
                T.True(!b.V(e).IsNumber, "the name's cell deleted" + what + ": " + e + " is no number, and holds " + Show(b.S, e));
                T.True(!b.V(f).IsNumber, "the name's cell deleted" + what + ": " + f + " is no number, and holds " + Show(b.S, f));
                T.True(!other.GetValue(0, 4).IsNumber, "the name's cell deleted" + what + ": the other worksheet's formula is no number, and holds " + Show(other, "E1"));
                T.True(b.W.UndoStructure(b.S) == null, "the deletion taken back");
                b.Calc();
                b.Number("E1", 20, "the deletion taken back" + what); b.Number("F1", 40, "the deletion taken back" + what);
                T.True(other.GetNumber(0, 4) == 21, "the deletion taken back" + what + ": " + Show(other, "E1"));

                // A row or column is put in before the name's cell: the name follows its cell.
                T.True((columns ? b.W.InsertColumns(b.S, 1, 1) : b.W.InsertRows(b.S, 1, 1)) == null, "put in");
                b.Calc();
                e = columns ? "F1" : "E1"; f = columns ? "G1" : "F1";
                b.Number(e, 20, "a line put in before the name's cell" + what); b.Number(f, 40, "a line put in before the name's cell" + what);
                T.True(other.GetNumber(0, 4) == 21, "a line put in before the name's cell" + what + ": " + Show(other, "E1"));
                T.True(b.W.UndoStructure(b.S) == null, "the insertion taken back");
                b.Calc();
                b.Number("E1", 20, "the insertion taken back" + what); b.Number("F1", 40, "the insertion taken back" + what);
                T.True(b.W.RedoStructure(b.S) == null, "the insertion made again");
                b.Calc();
                b.Number(e, 20, "the insertion made again" + what); b.Number(f, 40, "the insertion made again" + what);
                T.True(other.GetNumber(0, 4) == 21, "the insertion made again" + what + ": " + Show(other, "E1"));
            }
    }

    static void LocalNameWhenSheetGoes()
    {
        foreach (bool constant in new[] { true, false })
        {
            string what = constant ? " (the name is the number 2)" : " (the name is a cell of a third worksheet)";
            var b = new Book();
            var other = b.W.AddSheet("Other");
            var third = b.W.AddSheet("Third");
            third.SetNumber(0, 0, 2);
            b.W.DefineName("Rate", constant ? "2" : "Third!$A$1", other);
            b.F("A1", "=Other!Rate*3").F("B1", "=A1+4");
            b.Calc();
            b.Number("A1", 6, "at first" + what); b.Number("B1", 10, "at first" + what);
            T.True(b.W.TakeOutSheet(other) == null, "the worksheet taken out");
            b.Calc();
            T.True(!b.V("A1").IsNumber || !b.Usable("A1"), "the worksheet out" + what + ": A1 is no number to use, and holds " + Show(b.S, "A1"));
            T.True(!b.V("B1").IsNumber || !b.Usable("B1"), "the worksheet out" + what + ": B1 is no number to use, and holds " + Show(b.S, "B1"));
            T.True(b.W.PutBackSheet(other, 1) == null, "the worksheet put back");
            b.Calc();
            b.Number("A1", 6, "the worksheet back" + what); b.Number("B1", 10, "the worksheet back" + what);
            Usable(b, "B1", true, "the worksheet back" + what);
        }
    }

    static void IntersectionThatMoves()
    {
        // Down a column: the formula reads the array's cell in its own row.
        var b = new Book();
        var other = b.W.AddSheet("Other");
        other.SetFormula(0, 0, "=SEQUENCE(5,1,7)");
        b.F("C2", "=@Other!A1#").F("D2", "=C2+1").F("F2", "=@Other!A1:A5");
        b.Calc();
        b.Number("C2", 8, "at first"); b.Number("D2", 9, "at first"); b.Number("F2", 8, "at first, the range written out");
        T.True(b.W.InsertRows(b.S, 1, 1) == null, "a row is put in");
        b.Calc();
        b.Number("C3", 9, "a row put in above the formula"); b.Number("D3", 10, "a row put in above the formula"); b.Number("F3", 9, "the range written out");
        T.True(b.W.UndoStructure(b.S) == null, "the row taken out again");
        b.Calc();
        b.Number("C2", 8, "the row taken out again"); b.Number("D2", 9, "the row taken out again");
        T.True(b.W.RedoStructure(b.S) == null, "the row put in again");
        b.Calc();
        b.Number("C3", 9, "the row put in again"); b.Number("D3", 10, "the row put in again");

        // Along a row: the formula reads the array's cell in its own column.
        var c = new Book();
        var across = c.W.AddSheet("Other");
        across.SetFormula(2, 0, "=SEQUENCE(1,5,7)");
        c.F("B5", "=@Other!A3#").F("B6", "=B5+1");
        c.Calc();
        c.Number("B5", 8, "at first, along a row"); c.Number("B6", 9, "at first, along a row");
        T.True(c.W.InsertColumns(c.S, 1, 1) == null, "a column is put in");
        c.Calc();
        c.Number("C5", 9, "a column put in before the formula"); c.Number("C6", 10, "a column put in before the formula");
        T.True(c.W.UndoStructure(c.S) == null, "the column taken out again");
        c.Calc();
        c.Number("B5", 8, "the column taken out again"); c.Number("B6", 9, "the column taken out again");
        T.True(c.W.RedoStructure(c.S) == null, "the column put in again");
        c.Calc();
        c.Number("C5", 9, "the column put in again"); c.Number("C6", 10, "the column put in again");
    }

    static void LookupBeyondResults()
    {
        var b = new Book();
        for (int r = 0; r < 3; r++) { b.S.SetNumber(r, 0, r + 1); b.S.SetNumber(r, 1, 10 * (r + 1)); }
        b.F("C1", "=LOOKUP(3,A1:A3,B1:B2)").F("D1", "=C1*2");
        b.Calc();
        Value first = b.V("C1");
        b.Set("B3", 75);
        b.Calc();
        Value edited = b.V("C1"), editedTwice = b.V("D1");
        b.W.RecalculateAll();
        T.True(Book.Show(edited) == Book.Show(b.V("C1")) && Book.Show(editedTwice) == Book.Show(b.V("D1")),
            $"after B3 changed the edit gives {Book.Show(edited)} and a calculation of everything {Book.Show(b.V("C1"))} (before the edit: {Book.Show(first)})");
        b.F("B3", "=1/0");
        b.Calc();
        edited = b.V("C1");
        b.W.RecalculateAll();
        T.True(Book.Show(edited) == Book.Show(b.V("C1")), $"after B3 became an error the edit gives {Book.Show(edited)} and a calculation of everything {Book.Show(b.V("C1"))}");
        b.Error("C1", ErrorCode.Div0, "the cell beyond the results an error"); b.Error("D1", ErrorCode.Div0, "what reads the answer");
        b.Set("B3", 75);
        b.Calc();
        b.Number("C1", 75, "the cell beyond the results"); b.Number("D1", 150, "what reads the answer"); Usable(b, "D1", true, "what reads the answer");

        // Along a row, and a key that comes to select the cell beyond the results only later.
        var c = new Book();
        for (int k = 0; k < 3; k++) { c.S.SetNumber(4, k, k + 1); c.S.SetNumber(5, k, 10 * (k + 1)); }
        c.Set("F1", 1).F("G1", "=LOOKUP(F1,A5:C5,A6:B6)").F("H1", "=G1*2").F("G2", "=LOOKUP(F1,A5:C5,A6:C6)");
        c.Calc();
        c.Number("G1", 10); c.Number("H1", 20);
        c.Set("C6", 31);
        c.Calc();
        c.Number("G1", 10, "the cell beyond the results changed, and is not the one selected");
        c.Set("F1", 3);
        c.Calc();
        c.Number("G1", 31, "the key now selects the cell beyond the results"); c.Number("H1", 62); c.Number("G2", 31);
        c.Set("C6", 75);
        c.Calc();
        c.Number("G1", 75, "the cell beyond the results changed"); c.Number("H1", 150); c.Number("G2", 75);
        c.F("C6", "=BESSELJ(8,3)");
        c.Calc();
        Usable(c, "G1", false, "the cell beyond the results for viewing only"); Usable(c, "H1", false, "what reads the answer");
    }

    static void ConditionalSumBlanks()
    {
        foreach (bool elsewhere in new[] { false, true })
        {
            var b = new Book();
            var flags = b.W.AddSheet("Flags");
            var costs = b.W.AddSheet("Costs");
            flags.SetNumber(0, 0, 1);
            if (elsewhere) flags.SetNumber(2, 10, 5);
            for (int r = 0; r < 3; r++) costs.SetNumber(r, 1, 10 * (r + 1));
            b.F("A1", "=SUMIF(Flags!A1:A3,\"\",Costs!B1:B3)").F("A2", "=AVERAGEIF(Flags!A1:A3,\"\",Costs!B1:B3)").F("A3", "=COUNTIF(Flags!A1:A3,\"\")").F("A4", "=SUMIFS(Costs!B1:B3,Flags!A1:A3,\"\")");
            b.Calc();
            string what = elsewhere ? " (another cell of the sheet in use)" : " (nothing else on the sheet)";
            b.Number("A3", 2, "blanks counted" + what); b.Number("A4", 50, "SUMIFS" + what);
            b.Number("A1", 50, "SUMIF over blanks" + what); b.Number("A2", 25, "AVERAGEIF over blanks" + what);
            // Whole columns, several columns with nothing in the last of them, and a test that is not for blanks.
            costs.SetNumber(0, 2, 1); costs.SetNumber(1, 2, 2); costs.SetNumber(2, 2, 3);
            b.F("B1", "=SUMIF(Flags!A:A,\"\",Costs!B:B)").F("B2", "=SUMIF(Flags!A1:C3,\"\",Costs!B1:D3)").F("B3", "=SUMIF(Flags!A1:A3,1,Costs!B1:B3)").F("B4", "=SUMIF(Flags!A1:A3,\"<>\",Costs!B1:B3)");
            b.Calc();
            b.Number("B1", 50, "whole columns" + what); b.Number("B2", 56, "three columns" + what); b.Number("B3", 10, "a test for 1" + what); b.Number("B4", 10, "a test for cells that hold something" + what);
            // Another cell of the criteria's worksheet comes into use, and goes again: nothing changes.
            flags.SetNumber(2, 10, 5);
            b.Calc();
            b.Number("A1", 50, "SUMIF over blanks, a far cell in use" + what); b.Number("B1", 50, "whole columns, a far cell in use" + what); b.Number("B2", 56, "three columns, a far cell in use" + what);
            flags.Clear(2, 10);
            b.Calc();
            b.Number("A1", 50, "SUMIF over blanks, the far cell cleared" + what); b.Number("A2", 25, "AVERAGEIF over blanks, the far cell cleared" + what);
            // A blank that is filled is a blank no longer.
            flags.SetNumber(1, 0, 7);
            b.Calc();
            b.Number("A1", 30, "a blank filled" + what); b.Number("A4", 30, "SUMIFS, a blank filled" + what); b.Number("B1", 30, "whole columns, a blank filled" + what);
        }
        // A range long enough for the totals to be kept: the criteria's worksheet holds one cell.
        var k = new Book();
        var marks = k.W.AddSheet("Flags");
        var sums = k.W.AddSheet("Costs");
        marks.SetNumber(0, 0, 1);
        for (int r = 0; r < 100; r++) sums.SetNumber(r, 1, r + 1);
        k.F("A1", "=SUMIF(Flags!A1:A100,\"\",Costs!B1:B100)").F("A2", "=AVERAGEIF(Flags!A1:A100,\"\",Costs!B1:B100)").F("A3", "=SUMIFS(Costs!B1:B100,Flags!A1:A100,\"\")").F("A4", "=SUMIF(Flags!A1:A100,1,Costs!B1:B100)");
        k.Calc();
        k.Number("A1", 5049, "a long range"); k.Number("A2", 51, "a long range"); k.Number("A3", 5049, "SUMIFS, a long range"); k.Number("A4", 1, "a long range, a test for 1");
        marks.SetNumber(49, 0, 1);
        k.Calc();
        k.Number("A1", 4999, "a long range, a blank filled"); k.Number("A4", 51, "a long range, a test for 1, a blank filled");
    }

    static void ArrayOfPlainCell()
    {
        var b = new Book();
        b.Set("A1", 3).F("B1", "=SEQUENCE(A1)").F("C1", "=SUM(B1#)").F("D1", "=C1*2");
        b.Calc();
        b.Number("C1", 6);
        b.Clear("B1");
        b.Calc();
        b.Error("C1", ErrorCode.Ref, "the array of an emptied cell"); Usable(b, "D1", false, "what reads it");
        b.Set("B1", 43);
        b.Calc();
        b.Error("C1", ErrorCode.Ref, "the array of a cell that holds a number");
        b.W.RecalculateAll();
        b.Error("C1", ErrorCode.Ref, "the same, everything calculated afresh");
        // A formula that gives one value has an array of one.
        b.F("B1", "=SEQUENCE(1)");
        b.Calc();
        b.Number("C1", 1, "an array of one cell");
        b.F("B1", "=40+2");
        b.Calc();
        b.Number("C1", 42, "a formula that gives one value");
    }

    static void WaitingResult()
    {
        var b = new Book();
        b.Set("A1", 2).F("B1", "=A1+1").F("C1", "=B1*2");
        b.Calc();
        Usable(b, "B1", true, "calculated");
        b.Set("A1", 100);
        Usable(b, "B1", false, "an input changed and nothing has been calculated yet");
        Usable(b, "C1", false, "what reads it, likewise");
        Usable(b, "A1", true, "the number typed in");
        T.True(!b.State("B1").Usable && b.State("A1").Usable, "the cell's state says the same");
        b.Calc();
        b.Number("B1", 101); Usable(b, "B1", true, "calculated again"); Usable(b, "C1", true, "calculated again");
        T.True(b.State("B1").Usable, "and so does the cell's state");
        // An array's cells wait with their formula.
        b.Set("E1", 2).F("F1", "=SEQUENCE(E1)");
        b.Calc();
        Usable(b, "F2", true, "a cell an array fills");
        b.Set("E1", 3);
        Usable(b, "F2", false, "a cell an array fills, before the calculation");
        b.Calc();
        Usable(b, "F3", true, "after it");

        // A session asked for cells between a change made past it and the calculation gives the cells as they stand after it.
        var builder = new FormulaSession.Builder();
        var s = builder.AddSheet("S");
        builder.AddCell(s, 0, 0, 1, 2, null, null);
        builder.AddCell(s, 0, 1, 0, double.NaN, null, "A1+1");
        var session = builder.Finish();
        s.SetNumber(0, 0, 100);
        T.True(!s.IsUsable(0, 1), "changed past the session: the result waits");
        var marked = new ArrayBufferWriter<byte>();
        ReaderJson.WriteWindow(s, 0, 0, 1, 2, marked);
        T.True(Encoding.UTF8.GetString(marked.WrittenSpan).Contains("\"marks\":[[0,1,1]]", StringComparison.Ordinal), "the cells written out as they are mark the result that waits: " + Encoding.UTF8.GetString(marked.WrittenSpan));
        var window = Ask(session, """{"action":"window","sheet":0,"row":0,"col":0,"rows":1,"cols":2}""");
        T.True(window.GetProperty("values")[0][1].GetDouble() == 101 && !window.TryGetProperty("marks", out _), "the session works it out before it answers: " + window.GetRawText());
        T.True(s.IsUsable(0, 1), "and the result is usable");
    }

    static void SpillReachedAtRunTime()
    {
        // The array's own formula reads a cell that the array comes to fill: a ring, from the edit that makes it one.
        foreach (bool readersFirst in new[] { false, true })
        {
            string order = readersFirst ? " (readers entered first)" : " (array entered first)";
            var b = new Book();
            b.Set("A1", 1);
            if (readersFirst) b.F("H1", "=SUM(E1#)").F("I1", "=H1+1");
            b.F("E1", "=SEQUENCE(A1,1,INDIRECT(\"E3\")+1,1)");
            if (!readersFirst) b.F("H1", "=SUM(E1#)").F("I1", "=H1+1");
            b.Calc();
            b.Number("E1", 1, "one row" + order); b.Number("H1", 1, "one row" + order); b.Number("I1", 2, "one row" + order);
            b.Set("A1", 3);
            b.Calc();
            foreach (string at in new[] { "E1", "H1", "I1" }) b.Error(at, ErrorCode.Circular, "the array reads a cell that it fills, at the edit that makes it so" + order);
            b.W.RecalculateAll();
            foreach (string at in new[] { "E1", "H1", "I1" }) b.Error(at, ErrorCode.Circular, "the same, everything calculated" + order);
            // The ring is broken, made again, and broken again.
            b.Set("A1", 2);
            b.Calc();
            b.Number("E1", 1, "two rows" + order); b.Number("E2", 2, "two rows" + order); b.Number("H1", 3, "two rows" + order); b.Number("I1", 4, "two rows" + order);
            Usable(b, "I1", true, "two rows" + order);
            b.Set("A1", 3);
            b.Calc();
            foreach (string at in new[] { "E1", "H1", "I1" }) b.Error(at, ErrorCode.Circular, "the ring made again" + order);
            b.Set("A1", 1);
            b.Calc();
            b.Number("E1", 1, "one row again" + order); b.Number("H1", 1, "one row again" + order); b.Number("I1", 2, "one row again" + order);
            Usable(b, "I1", true, "one row again" + order);
        }
        // No ring: readers by INDIRECT and by OFFSET see the cell the array newly fills, in the same calculation.
        foreach (bool readersFirst in new[] { false, true })
        {
            string order = readersFirst ? " (readers entered first)" : " (array entered first)";
            var c = new Book();
            var other = c.W.AddSheet("Other");
            c.Set("A1", 1);
            if (!readersFirst) c.F("E1", "=SEQUENCE(A1,1,1,1)");
            c.F("G1", "=INDIRECT(\"E3\")").F("G2", "=OFFSET(E1,2,0)").F("G3", "=G1+G2").F("G4", "=COUNT(INDIRECT(\"E1:E5\"))");
            other.SetFormula(0, 0, "=INDIRECT(\"Sheet1!E3\")+1");
            if (readersFirst) c.F("E1", "=SEQUENCE(A1,1,1,1)");
            c.Calc();
            c.Number("G1", 0, "one row" + order); c.Number("G2", 0, "one row" + order); c.Number("G3", 0, "one row" + order); c.Number("G4", 1, "one row" + order);
            c.Set("A1", 3);
            c.Calc();
            c.Number("G1", 3, "INDIRECT of a cell the array newly fills" + order); c.Number("G2", 3, "OFFSET to it" + order); c.Number("G3", 6, "what reads the two" + order);
            c.Number("G4", 3, "a range by INDIRECT over the array" + order);
            T.True(other.GetNumber(0, 0) == 4 && other.IsUsable(0, 0), "a reader on another worksheet" + order + ": " + Show(other, "A1"));
            c.Set("A1", 2);
            c.Calc();
            c.Number("G1", 0, "the array shorter again" + order); c.Number("G2", 0, "the array shorter again" + order); c.Number("G3", 0, "the array shorter again" + order); c.Number("G4", 2, "the array shorter again" + order);
            T.True(other.GetNumber(0, 0) == 1, "a reader on another worksheet, the array shorter again" + order + ": " + Show(other, "A1"));
            Usable(c, "G3", true, "the array shorter again" + order);
        }
    }

    static void RangeOfFormulaNotRead()
    {
        foreach (int how in new[] { 0, 1, 2 })
        {
            var builder = new FormulaSession.Builder();
            var sheet = builder.AddSheet("S");
            for (int r = 0; r < 3; r++) builder.AddCell(sheet, r, 0, 1, r + 1, null, null);
            builder.AddCell(sheet, 0, 1, 0, double.NaN, null, "SUM(A2:A3)");
            builder.AddCell(sheet, 1, 1, 0, double.NaN, null, "A3*2");
            builder.AddCell(sheet, 2, 1, 0, double.NaN, null, "COUNT(A1:A3)");
            var session = builder.Finish();
            var s = session.Workbook.Sheets[0];
            Is(s, "B1", 5, true, "before the edit"); Is(s, "B2", 6, true, "before the edit"); Is(s, "B3", 3, true, "before the edit");
            // [sheet, column, row, kind, number, text, formula, how it is read, rows, columns]
            string cells = how switch
            {
                0 => """[0,0,0,0,null,null,"TABLE(,D1)","n",3,1]""",
                1 => """[0,0,0,0,null,null,"TABLE(,D1)","n",3,1],[0,0,1,1,2],[0,0,2,1,3]""",
                _ => """[0,0,0,0,null,null,"TABLE(,D1)","n",3,1],[0,0,1,1,20],[0,0,2,1,30]""",
            };
            string what = how switch { 0 => "", 1 => " (the range's values sent after the formula)", _ => " (other values sent after the formula)" };
            var reply = Ask(session, "{\"action\":\"edit\",\"cells\":[" + cells + "]}");
            T.True(!reply.TryGetProperty("error", out _), "the edit is taken" + what + ": " + reply.GetRawText());
            T.True(!s.IsUsable(0, 0) && !s.IsUsable(1, 0) && !s.IsUsable(2, 0), "the cells of the range are the formula's own" + what + ": " + Show(s, "A1") + ", " + Show(s, "A2") + ", " + Show(s, "A3"));
            foreach (string at in new[] { "B1", "B2", "B3" })
                T.True(!s.IsUsable(Book.At(at).Row, Book.At(at).Col), "what reads the range is no result to use" + what + ": " + at + " holds " + Show(s, at));
            // A number typed into a cell of the range afterwards is a number somebody typed.
            reply = Ask(session, """{"action":"edit","cells":[[0,0,2,1,9]]}""");
            T.True(!reply.TryGetProperty("error", out _), "a later edit is taken" + what + ": " + reply.GetRawText());
            T.True(s.GetNumber(2, 0) == 9 && s.IsUsable(2, 0), "a number typed into the range afterwards" + what + ": " + Show(s, "A3"));
            Is(s, "B2", 18, true, "what reads the typed number" + what);
            // The formula goes: the typed number stays, and nothing of the range passes for typed.
            reply = Ask(session, """{"action":"edit","cells":[[0,0,0,1,1]]}""");
            T.True(!reply.TryGetProperty("error", out _), "the formula is replaced" + what + ": " + reply.GetRawText());
            T.True(s.GetNumber(0, 0) == 1 && s.IsUsable(0, 0), "the cell that held the formula" + what + ": " + Show(s, "A1"));
            T.True(s.GetValue(1, 0).IsEmpty || !s.IsUsable(1, 0), "a cell the formula had held, once the formula is gone" + what + ": " + Show(s, "A2"));
            Is(s, "B2", 18, true, "what reads the typed number, the formula gone" + what);
        }
        // An old array formula that came with its range fills the range itself: values sent after it are not typed.
        var fixedOne = new FormulaSession.Builder();
        var f = fixedOne.AddSheet("S");
        for (int r = 0; r < 3; r++) fixedOne.AddCell(f, r, 0, 1, r + 1, null, null);
        fixedOne.AddCell(f, 0, 4, 0, double.NaN, null, "SUM(C1:C3)");
        var second = fixedOne.Finish();
        var edit = Ask(second, """{"action":"edit","cells":[[0,2,0,0,null,null,"A1:A3*2","f",3,1],[0,2,1,1,4],[0,2,2,1,60]]}""");
        T.True(!edit.TryGetProperty("error", out _), "an old array formula with values after it: " + edit.GetRawText());
        var sh = second.Workbook.Sheets[0];
        Is(sh, "C1", 2, true, "an old array formula, its own cell"); Is(sh, "C2", 4, true, "its second cell"); Is(sh, "C3", 6, true, "its third cell, whatever value was sent"); Is(sh, "E1", 12, true, "what reads the array");
    }

    static long Live()
    {
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        return GC.GetTotalMemory(true);
    }

    static void ReplacedFormulaLetsGo()
    {
        var b = new Book();
        for (int r = 0; r < 100000; r++) b.S.SetNumber(r, 0, r + 1);
        // A second formula of the first one's wording stays the whole time, and must go on answering.
        b.F("B1", "=PERCENTILE.INC($A$1:$A$100000,0/100)").F("C5", "=PERCENTILE.INC($A$1:$A$100000,0/100)").F("C1", "=PERCENTILE.INC($A$1:$A$100000,0.25)");
        b.Calc();
        long baseline = Live();
        for (int i = 0; i <= 32; i++)
        {
            b.F("B1", "=PERCENTILE.INC($A$1:$A$100000," + i + "/100)");
            b.Set("A1", i + 1);
            b.Calc();
        }
        long held = Live() - baseline;
        T.True(held < 8_000_000, $"33 formulas, each in the place of the one before: {held / 1048576.0:0.0} MB more are held than after the first");
        // A1 is 33 now: the numbers in order are 2 to 33, 33 again, and 34 to 100000.
        b.Near("C1", 25000.75, 1e-6, "the formula that stayed"); T.True(b.Usable("C1"), "the formula that stayed is a result to use");
        b.Number("C5", 2, "the formula of the first one's wording that stayed");
        b.Near("B1", 32000.68, 1e-6, "the last formula put in");
        b.Clear("B1").Clear("C1").Clear("C5");
        b.Calc();
        held = Live() - baseline;
        T.True(held < 4_000_000, $"the last of them cleared: {held / 1048576.0:0.0} MB more are held than after the first");
    }

    static void GrowingRanges()
    {
        // The usual way to number the times a value has come up, to find where it first stood, and to add up what
        // went with it so far: a formula in every row over the rows down to its own. Every row asks about ranges of
        // its own, once. The answers kept for 4,096 such ranges took 1.2 to 7 GB at 20,000 rows.
        const int n = 6000;
        var b = new Book();
        var key = new int[n];
        for (int r = 0; r < n; r++)
        {
            key[r] = r * 7919 % 2003;
            b.S.SetNumber(r, 0, key[r]);
            b.S.SetNumber(r, 1, r % 7);
            b.S.SetText(r, 2, "t" + key[r] % 1500);
        }
        b.Calc();
        long baseline = Live();
        for (int r = 2; r <= n; r++)
            b.F("D" + r, $"=COUNTIF($A$1:A{r},A{r})").F("E" + r, $"=MATCH(A{r},$A$1:A{r},0)").F("F" + r, $"=SUMIF($A$1:A{r},A{r},$B$1:B{r})")
             .F("G" + r, $"=MEDIAN($A$1:A{r})").F("H" + r, $"=COUNTIF($C$1:C{r},C{r})");
        b.Calc();
        long held = Live() - baseline;
        T.True(held < 170_000_000, $"{n - 1} rows of five formulas, each over the rows down to its own: {held / 1048576.0:0} MB are held");
        long kept = b.W.Calc.Cache.HeldNow;
        T.True(kept is > 0 and < 9_000_000, $"the kept answers hold {kept:N0} numbers");
        foreach (int r in new[] { 2, 70, 2004, 4500, n })
        {
            int count = 0, first = 0, texts = 0; double sum = 0;
            for (int i = 0; i < r; i++)
            {
                if (key[i] % 1500 == key[r - 1] % 1500) texts++;
                if (key[i] != key[r - 1]) continue;
                count++; sum += i % 7;
                if (first == 0) first = i + 1;
            }
            var sorted = key[..r]; Array.Sort(sorted);
            b.Number("D" + r, count, "how often the value has come up, row " + r);
            b.Number("E" + r, first, "where it first stood, row " + r);
            b.Number("F" + r, sum, "what went with it so far, row " + r);
            b.Number("G" + r, r % 2 == 1 ? sorted[r / 2] : (sorted[r / 2 - 1] + sorted[r / 2]) / 2.0, "the median so far, row " + r);
            b.Number("H" + r, texts, "how often the text has come up, row " + r);
            T.True(b.Usable("D" + r) && b.Usable("E" + r) && b.Usable("F" + r) && b.Usable("G" + r) && b.Usable("H" + r), "and all five are results to use, row " + r);
        }
        // A change at the top makes every one of them stale; worked out again, they hold no more than before.
        b.Set("A1", 5);
        b.Calc();
        held = Live() - baseline;
        kept = b.W.Calc.Cache.HeldNow;
        T.True(held < 170_000_000 && kept is > 0 and < 9_000_000, $"after a change in the first row: {held / 1048576.0:0} MB are held, {kept:N0} numbers of them in kept answers");
        b.Number("E" + n, key[n - 1] == 5 ? 1 : Array.IndexOf(key, key[n - 1], 1) + 1, "where the last value first stood, after the change");
    }

    static void NamesTwiceOver()
    {
        var b = new Book();
        b.W.DefineName("Level0", "1"); b.W.DefineName("Twice0", "1");
        // Names inside names are followed 32 deep, so thirty of each.
        for (int i = 1; i <= 30; i++) { b.W.DefineName("Level" + i, $"Level{i - 1}+Level{i - 1}"); b.W.DefineName("Twice" + i, $"Twice{i - 1}*2"); }
        b.F("A1", "=Level12").F("A2", "=Twice12").F("A3", "=Level30").F("A4", "=A3+1").F("A5", "=Twice30");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long before = GC.GetAllocatedBytesForCurrentThread();
        b.Calc();
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        T.True(clock.Elapsed.TotalSeconds < 10 * T.Slower && used < 400_000_000, $"read and worked out in {clock.Elapsed.TotalSeconds:0.0} s with {used / 1_000_000} MB");
        b.Number("A1", 4096, "a name that uses the name before it twice, twelve deep"); T.True(b.Usable("A1"), "and it is a result to use");
        b.Number("A2", 4096, "a name that doubles the name before it, twelve deep"); T.True(b.Usable("A2"), "and it is a result to use");
        b.Error("A3", ErrorCode.Unsupported, "thirty deep: two thousand million names to read");
        T.True(!b.Usable("A4"), "what reads it is no result to use: " + Book.Show(b.V("A4")));
        b.Number("A5", Math.Pow(2, 30), "thirty names, each used once");
        T.True(b.W.NotCalculated.Contains(Parser.TooManyNames), "the workbook says why: " + string.Join("; ", b.W.NotCalculated));

        // With a small allowance the twelve are too many, and the names used once are not.
        b = new Book();
        b.W.MostNamesInFormula = 100;
        b.W.DefineName("Level0", "1"); b.W.DefineName("Twice0", "1");
        for (int i = 1; i <= 12; i++) { b.W.DefineName("Level" + i, $"Level{i - 1}+Level{i - 1}"); b.W.DefineName("Twice" + i, $"Twice{i - 1}*2"); }
        b.W.DefineName("Fact", "LAMBDA(n,IF(n<2,1,n*Fact(n-1)))");
        b.F("A1", "=Level12").F("A2", "=A1+1").F("A3", "=Twice12").F("A4", "=Fact(10)").F("A5", "=LET(x,2,y,x+x,z,y+y,z+z)").F("A6", "=Level5");
        b.Calc();
        b.Error("A1", ErrorCode.Unsupported, "more names than the allowance");
        T.True(!b.Usable("A2"), "what reads it is no result to use: " + Book.Show(b.V("A2")));
        b.Number("A3", 4096, "names used once each, within the allowance");
        b.Number("A4", 3628800, "a LAMBDA that calls itself by its name is one name");
        b.Number("A5", 16, "the names of LET are no names of the workbook");
        b.Number("A6", 32, "63 names, within the allowance");
    }

    static void PatternTriedAgain()
    {
        // A pattern of this test's own: the patterns read are kept for every workbook.
        const string pattern = "^(b|bb)+$";
        var first = new Book();
        first.Set("A1", "bbb").F("C1", "=REGEXTEST(A1,\"" + pattern + "\")");
        first.Calc();
        first.Logical("C1", true, "a short text, before any search was given up");
        var second = new Book();
        second.Set("A1", "bbb").F("C1", "=REGEXTEST(REPT(\"b\",60)&\"c\",\"" + pattern + "\")").F("C2", "=REGEXTEST(A1,\"" + pattern + "\")");
        second.Calc();
        second.Error("C1", ErrorCode.Unsupported, "a search that takes too long");
        var third = new Book();
        third.Set("A1", "bbb").F("C1", "=REGEXTEST(A1,\"" + pattern + "\")");
        third.Calc();
        third.Logical("C1", true, "the short text in another workbook, after the search was given up in the second");
        // In the workbook that gave up, the short text is searched at the next calculation.
        second.Clear("C1").Set("A1", "bb");
        second.Calc();
        second.Logical("C2", true, "the short text in the same workbook, at the next calculation");
        // Two workbooks at the same time.
        Exception? thrown = null;
        var threads = new Thread[2];
        for (int k = 0; k < 2; k++)
        {
            bool slow = k == 0;
            threads[k] = new Thread(() =>
            {
                try
                {
                    for (int round = 0; round < 3; round++)
                    {
                        var w = new Book();
                        w.Set("A1", "bbbb").F("C1", "=REGEXTEST(" + (slow ? "REPT(\"b\",60)&\"c\"" : "A1") + ",\"" + pattern + "\")");
                        w.Calc();
                        if (slow) w.Error("C1", ErrorCode.Unsupported, "the long search, beside another workbook");
                        else w.Logical("C1", true, "the short search, beside a workbook that gives the long one up");
                    }
                }
                catch (Exception e) { thrown = e; }
            });
        }
        foreach (var thread in threads) thread.Start();
        foreach (var thread in threads) thread.Join();
        if (thrown != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(thrown).Throw();
    }

    /// <summary>Runs on a thread with the stack of the app's queue, half a megabyte.</summary>
    static void OnSmallStack(Action body)
    {
        Exception? thrown = null;
        var thread = new Thread(() => { try { body(); } catch (Exception e) { thrown = e; } }, 512 * 1024);
        thread.Start();
        thread.Join();
        if (thrown != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(thrown).Throw();
    }

    static string Repeated(string part, int count, string before = "", string after = "")
    {
        var text = new StringBuilder(before, before.Length + part.Length * count + after.Length);
        for (int i = 0; i < count; i++) text.Append(part);
        return text.Append(after).ToString();
    }

    static void LongAndDeep() => OnSmallStack(() =>
    {
        var b = new Book();
        b.Set("A1", 1);
        // Long: one part after the other, as a sum of many cells is. Excel takes 8,192 characters; a file may hold more.
        b.IsNumber(Repeated("+A1", 2699, "=A1"), 2700);
        // Require the exact sum well beyond Excel's entry limit. At 40,000 terms the
        // instrumented runtime can exhaust the larger stack. Check refusal and readers below.
        b.IsNumber(Repeated("+A1", 19999, "=A1"), 20000);
        b.IsNumber(Repeated("*1", 5000, "=A1"), 1);
        b.IsNumber("=LEN(" + Repeated("&\"a\"", 2999, "\"a\"") + ")", 3000);
        b.IsNumber("=--(" + Repeated("=TRUE", 3000, "TRUE") + ")", 1);
        // Rows put in above: the long formula is written again, and still answers.
        b.F("C1", Repeated("+A1", 2699, "=A1"));
        b.Calc();
        T.True(b.W.InsertRows(b.S, 0, 1) == null, "a row put in above the long formula");
        b.Calc();
        b.Number("C2", 2700, "the long formula, a row down");
        T.True(b.W.UndoStructure(b.S) == null, "the row taken out again");
        b.Calc();
        // Deep, within what anybody writes: 64 functions one inside the other is Excel's limit.
        b.IsNumber("=" + Repeated("IF(A1=1,", 64) + "7" + Repeated(",0)", 64), 7);
        b.IsNumber("=" + Repeated("(", 100) + "A1" + Repeated(")", 100), 1);
        b.IsNumber("=" + Repeated("1+(", 100) + "A1" + Repeated(")", 100), 101);
        b.IsNumber("=" + Repeated("ABS(", 64) + "-5" + Repeated(")", 64), 5);
        b.IsNumber("=" + Repeated("LET(x,A1+1,", 60) + "x" + Repeated(")", 60), 2);
        b.IsNumber("=" + Repeated("-", 40) + "A1", 1);
        b.IsNumber("=10000" + Repeated("%", 2), 1);
        // Deeper than anybody writes: not calculated, or the right answer; and the program goes on.
        foreach (var (formula, right) in new[]
        {
            ("=" + Repeated("(", 1000) + "A1" + Repeated(")", 1000), 1.0),
            ("=" + Repeated("(", 4000) + "A1" + Repeated(")", 4000), 1.0),
            ("=" + Repeated("1+(", 2000) + "A1" + Repeated(")", 2000), 2001.0),
            ("=" + Repeated("ABS(", 3000) + "A1" + Repeated(")", 3000), 1.0),
            ("=" + Repeated("-", 5000) + "A1", 1.0),
            ("=1" + Repeated("%", 5000), 0.0),
            ("=" + Repeated("LET(x,A1+1,", 2000) + "x" + Repeated(")", 2000), 2.0),
            ("=" + Repeated("@", 5000) + "A1", 1.0),
            ("=SUM(" + Repeated("{1,", 1) + "2}" + Repeated("+{1,2}", 3000) + ")", 9003.0),
            (Repeated("+A1", 39999, "=A1"), 40000.0),
            (Repeated("+A1", 299999, "=A1"), 300000.0),
        })
        {
            Value v = b.Eval(formula, "H1");
            string shown = formula.Length > 40 ? formula[..40] + "..." : formula;
            // A hundredth of a hundredth 5,000 times over is less than any number: 0 for viewing only.
            T.True((v.IsNumber && v.Number == right && b.Usable("H1") == (right != 0)) || (v.IsError && v.Error == ErrorCode.Unsupported && !b.Usable("H1")),
                $"{shown} ({formula.Length} characters): the answer {right}, or not calculated; got {Book.Show(v)}");
            b.F("H2", "=H1+1");
            b.Calc();
            T.True(b.Usable("H2") == b.Usable("H1"), $"{shown}: what reads it stands as it does");
        }
        // A pattern of brackets inside brackets, made as the formula is worked out.
        Value found = b.Eval("=REGEXTEST(\"a\",REPT(\"(\",3000)&\"a\"&REPT(\")\",3000))", "H1");
        T.True(!b.Usable("H1"), "a pattern 3,000 brackets deep: " + Book.Show(found));
        found = b.Eval("=REGEXTEST(\"a\",REPT(\"(\",20)&\"a\"&REPT(\")\",20))", "H1");
        T.True(found.Kind == ValueKind.Boolean && found.Number == 1, "a pattern 20 brackets deep: " + Book.Show(found));
        // A function that calls itself, with a deep calculation of its own, on the small stack.
        b.W.DefineName("Down", "LAMBDA(n,IF(n<1,0," + Repeated("(", 30) + "1+Down(n-1)" + Repeated(")", 30) + "))");
        b.IsNumber("=Down(500)", 500);
    });

    static void CalculationStops()
    {
        // A million calls, each of a million numbers: every part is within the engine's limits, and the whole would take most of an hour.
        const string endless = "=SUM(MAKEARRAY(1000,1000,LAMBDA(r,c,SUM(SEQUENCE(1000,1000)))))";
        var b = new Book();
        b.W.FormulaTimeLimit = 300;
        b.Set("A1", 2).F("B1", endless).F("B2", "=B1+1").F("B3", "=A1*3");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        b.Calc();
        T.True(clock.Elapsed.TotalSeconds < 10 * T.Slower, $"given up in good time ({clock.Elapsed.TotalSeconds:0.0} s)");
        b.Error("B1", ErrorCode.Unsupported, "the formula without an end in sight");
        T.True(!b.Usable("B2"), "what reads it is no result to use: " + Book.Show(b.V("B2")));
        b.Number("B3", 6, "the formula beside it"); T.True(b.Usable("B3"), "the formula beside it is a result to use");
        T.True(b.W.NotCalculated.Contains(EvalContext.TooLong), "the workbook says why: " + string.Join("; ", b.W.NotCalculated));
        b.IsNumber("=SUM(MAKEARRAY(30,30,LAMBDA(r,c,SUM(SEQUENCE(10,10)))))", 4545000);
        // A function that calls itself twice at each step, with no array in it.
        b.W.DefineName("Fib", "LAMBDA(n,IF(n<2,n,Fib(n-1)+Fib(n-2)))");
        b.IsNumber("=Fib(15)", 610);
        clock.Restart();
        Value slow = b.Eval("=Fib(60)", "D1");
        T.True(clock.Elapsed.TotalSeconds < 10 * T.Slower && slow.IsError && slow.Error == ErrorCode.Unsupported, $"Fib(60): {Book.Show(slow)} after {clock.Elapsed.TotalSeconds:0.0} s");

        // Stopped from outside, with no limit of time.
        b = new Book();
        b.W.FormulaTimeLimit = 0;
        b.Set("A1", 2).F("B1", endless).F("B2", "=B1+1").F("B3", "=A1*3");
        var book = b.W;
        var stopper = new Thread(() => { Thread.Sleep(300); book.Stop(); });
        bool stopped = false;
        clock.Restart();
        stopper.Start();
        try { b.Calc(); }
        catch (CalculationStopped) { stopped = true; }
        stopper.Join();
        T.True(stopped && clock.Elapsed.TotalSeconds < 10 * T.Slower, $"the calculation stopped when asked ({clock.Elapsed.TotalSeconds:0.0} s)");
        T.True(!b.Usable("B1") && !b.Usable("B2"), "what was not worked out is no result to use: " + Book.Show(b.V("B1")) + ", " + Book.Show(b.V("B2")));
        // The formula taken away, the next calculation runs to its end.
        b.Clear("B1");
        b.Calc();
        b.Number("B2", 1, "after the stop, what read the formula that went"); b.Number("B3", 6, "after the stop, the formula beside it");
        T.True(b.Usable("B2") && b.Usable("B3"), "and both are results to use");
        // Asked to stop while nothing runs: the next calculation is not the one meant.
        b.W.Stop();
        b.Set("A1", 5);
        b.Calc();
        b.Number("B3", 15, "a calculation after a stop that met none");
    }

    static void TextHasItsLimit()
    {
        var b = new Book();
        // The & sign cuts the text off at the limit; a function whose text would be longer is #VALUE!, CONCAT and TEXTJOIN #CALC!.
        void Is(string f, Value expected)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Value v = b.Eval(f, "H1");
            long used = GC.GetAllocatedBytesForCurrentThread() - before;
            T.True(expected.IsError ? v.IsError && v.Error == expected.Error : v.IsNumber && v.Number == expected.Number, $"{f}: expected {Book.Show(expected)}, got {Book.Show(v)}");
            T.True(used < 50_000_000, $"{f}: {used / 1_000_000} MB were taken on the way");
        }
        foreach (string f in new[]
        {
            "=LEN(REPT(\"a\",32767)&\"b\")", "=LEN(REDUCE(\"x\",SEQUENCE(24),LAMBDA(a,b,a&a)))", "=LEN(INDEX(REPT(\"a\",20000)&REPT(\"b\",SEQUENCE(3,1,12766)),3))",
            "=LEN(UPPER(REPT(\"a\",32767)&\"b\"))", "=LEN(CONCATENATE(REPT(\"a\",32767),\"b\"))",
        }) Is(f, Value.Num(32767));
        foreach (string f in new[]
        {
            "=LEN(REPLACE(REPT(\"a\",32767),1,0,\"b\"))", "=LEN(SUBSTITUTE(REPT(\"a\",3000),\"a\",REPT(\"b\",3000)))", "=LEN(SUBSTITUTE(REPT(\"a\",32767),\"a\",REPT(\"b\",32767)))",
            "=LEN(INDEX(SUBSTITUTE(REPT(\"a\",SEQUENCE(2,1,16383)),\"a\",\"bb\"),2))", "=LEN(SUBSTITUTE(REPT(\"a\",32767),\"a\",\"bb\",1))",
        }) Is(f, Value.Err(ErrorCode.Value));
        // The longest text there is, is a text still.
        b.IsNumber("=LEN(REPT(\"a\",32766)&\"b\")", 32767);
        b.IsNumber("=LEN(REPLACE(REPT(\"a\",32767),1,1,\"b\"))", 32767);
        b.IsNumber("=LEN(SUBSTITUTE(REPT(\"a\",16383),\"a\",\"bb\"))", 32766);
        b.IsNumber("=LEN(INDEX(REPT(\"a\",20000)&REPT(\"b\",SEQUENCE(3,1,12766)),2))", 32767);
        b.IsNumber("=LEN(INDEX(SUBSTITUTE(REPT(\"a\",SEQUENCE(2,1,16383)),\"a\",\"bb\"),1))", 32766);
        // A text joined to itself down a column: the calculation runs to its end.
        b.Set("A1", "x");
        for (int r = 1; r < 40; r++) b.S.SetFormula(r, 0, "=A" + r + "&A" + r);
        b.Calc();
        Value last = b.V("A15");
        T.True(last.Kind == ValueKind.Text && last.Text!.Length == 16384 && b.Usable("A15"), "the fifteenth doubling is a text of 16,384 characters");
        foreach (string at in new[] { "A16", "A40" }) T.True(b.V(at).Kind == ValueKind.Text && b.V(at).Text!.Length == 32767, $"{at}: from the sixteenth on, 32,767 characters");
        // Many long cells joined: the joining stops where the limit is passed.
        string thirty = new('c', 30000);
        for (int r = 0; r < 2000; r++) b.S.SetText(r, 2, thirty);
        Is("=LEN(CONCAT(C1:C2000))", Value.Err(ErrorCode.Calc)); Is("=LEN(TEXTJOIN(\",\",TRUE,C1:C2000))", Value.Err(ErrorCode.Calc)); Is("=LEN(C1&C2)", Value.Num(32767));
        // An error among the cells is that error, whatever the length.
        b.S.SetFormula(1999, 2, "=NA()");
        Value na = b.Eval("=LEN(CONCAT(C1:C2000))", "H1");
        T.True(na.IsError && na.Error == ErrorCode.NA, "an error after the limit was passed: " + Book.Show(na));
    }

    static void OwnNamesAndRandom()
    {
        var b = new Book();
        var other = b.W.AddSheet("Other");
        b.Set("A1", 1).Set("A2", 2).Set("A3", 4).Set("A1", 10, other);
        b.W.DefineName("_xlnm.Print_Area", b.S.Name + "!$A$1:$A$3", b.S);
        b.W.DefineName("Print_Area", "Other!$A$1:$A$2", other);
        b.F("C1", "=SUM(Print_Area)").F("C2", "=COUNT(_xlnm.Print_Area)").F("C3", "=SUM(Other!Print_Area)").F("C4", "=COUNT(Print_Titles)").F("C5", "=COUNT(Print_Zone)");
        other.SetFormula(0, 2, "=SUM(Print_Area)");
        b.Calc();
        void Is(string at, Value value, bool usable) =>
            T.True(b.V(at).Kind == value.Kind && b.V(at).Number.Equals(value.Number) && b.Usable(at) == usable, $"{at}: {Book.Show(b.V(at))}, {(b.Usable(at) ? "" : "not ")}usable");
        Is("C1", Value.Num(7), true); Is("C2", Value.Num(3), true); Is("C3", Value.Num(10), true);
        T.True(other.GetNumber(0, 2) == 10 && other.IsUsable(0, 2), "the other worksheet's own print area");
        // One the reader did not hand on is not calculated; a name nobody defined is Excel's #NAME?, which COUNT passes over.
        Is("C4", Value.Err(ErrorCode.Unsupported), false); Is("C5", Value.Num(0), true);
        T.True(b.W.NotCalculated.Contains(Parser.ExcelsOwnName), "the reason is on the workbook's list");

        // Eight workbooks drawing random numbers at once: Random is not made for that, and falls silent at 0.
        System.Threading.Tasks.Parallel.For(0, 8, _ =>
        {
            var w = new Book();
            for (int r = 0; r < 20000; r++) w.S.SetFormula(r, 0, "=RAND()");
            for (int k = 0; k < 5; k++) { w.W.Calc.MarkEverything(); w.W.Recalculate(); }
            int zeros = 0;
            for (int r = 0; r < 20000; r++) if (w.S.GetNumber(r, 0) == 0) zeros++;
            lock (b) T.True(zeros < 3, $"{zeros} of 20,000 random numbers are 0");
        });
    }

    static void HugeRangeRefused()
    {
        var builder = new FormulaSession.Builder();
        var sheet = builder.AddSheet("S");
        builder.AddCell(sheet, 0, 0, 1, 1, null, null);
        builder.AddCell(sheet, 0, 1, 0, double.NaN, null, "A1*10");
        var session = builder.Finish();
        var s = session.Workbook.Sheets[0];
        Is(s, "B1", 10, true, "before any edit");
        // [sheet, column, row, kind, number, text, formula, how it is read, rows, columns]
        foreach (string cell in new[]
        {
            """[0,3,0,0,null,null,"A1+1","f",1048576,16000]""", """[0,3,0,0,null,null,"TABLE(,E1)","n",1048576,16000]""",
            """[0,3,5,0,null,null,"A1+1","f",1048576,1]""", """[0,16380,0,0,null,null,"A1+1","f",1,10]""", """[0,3,0,0,null,null,"A1+1","f",1025,1024]""",
        })
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var reply = Ask(session, "{\"action\":\"edit\",\"cells\":[[0,0,0,1,5]," + cell + "]}");
            long used = GC.GetAllocatedBytesForCurrentThread() - before;
            string text = reply.GetRawText();
            T.True(reply.TryGetProperty("error", out _) && !reply.TryGetProperty("lost", out _), cell + ": refused before anything is changed: " + (text.Length > 200 ? text[..200] : text));
            T.True(used < 50_000_000, $"{cell}: {used / 1_000_000} MB were taken");
            Is(s, "A1", 1, true, cell + ": the cell changed in the same request stands as it stood");
            Is(s, "B1", 10, true, cell + ": and so does what reads it");
        }
        var after = Ask(session, """{"action":"edit","cells":[[0,0,0,1,5],[0,3,0,0,null,null,"A1+{1;2}","f",2,1]]}""");
        T.True(!after.TryGetProperty("error", out _), "an edit with a range that fits is taken: " + after.GetRawText());
        Is(s, "B1", 50, true, "what reads the changed cell"); Is(s, "D1", 6, true, "the array formula's first cell"); Is(s, "D2", 7, true, "its second cell");
    }

    static void LargeRectangle()
    {
        var b = new Book();
        b.IsNumber("=SUM(SEQUENCE(128)+SEQUENCE(1,128))", 2113536);
        foreach (string f in new[] { "=SUM(SEQUENCE(5000)+SEQUENCE(1,5000))", "=SUM(MOD(SEQUENCE(5000),SEQUENCE(1,5000)))", "=SUM(IF(SEQUENCE(5000)>SEQUENCE(1,5000),1,0))", "=SUM(SEQUENCE(1000000)*SEQUENCE(1,16384))", "=SUM(LEN(SEQUENCE(5000)&SEQUENCE(1,5000)))", "=SUM(LEN(TEXT(SEQUENCE(5000),SEQUENCE(1,5000))))" })
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Value v = b.Eval(f, "H1");
            long used = GC.GetAllocatedBytesForCurrentThread() - before;
            T.True(v.IsError && v.Error == ErrorCode.Unsupported, $"{f}: expected not calculated, got {Book.Show(v)}");
            T.True(used < 50_000_000, $"{f}: {used / 1_000_000} MB were taken before the size was looked at");
        }
    }
}
