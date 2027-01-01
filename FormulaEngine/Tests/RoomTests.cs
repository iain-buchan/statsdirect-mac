using System.Globalization;
using System.Text;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Array formulas that have no room, are on hold or have no result, and what reads the cells round them. The numbered
/// cases are those of the check of the array repair (Claude, 28 December 2026); the crowded worksheets are its method:
/// arrays packed so closely that they stand in their own way and in each other's.
/// </summary>
static class RoomTests
{
    public static void All()
    {
        T.Run("array check 1: arrays that stand in their own way or in each other's come to an end", InTheirOwnWay);
        T.Run("array check 2: an array in a file with more cells than an array may have", LargerThanAnArray);
        T.Run("array check 3: an array confirmed at first and not at the second look", ConfirmedNoLonger);
        T.Run("array check 4: an array stopped by its own data has room again", RoomAgain);
        T.Run("array check 5: an emptied cell of an array on hold", EmptiedCellOfHeldArray);
        T.Run("array check 6: OFFSET into the range an array wants, worked out in full", OffsetIntoWantedRange);
        // The check of a5d52ca1, 53b07ee5 and 57d06221 (Claude, 28 December 2026), by its own numbers.
        T.Run("third check 1: a formula that reads further than it says, when rows, columns or a worksheet's name change", ReadsFurtherAfterMoves);
        T.Run("third check 2: INDIRECT and OFFSET when an array loses its room", RunTimeReadersOfLostRoom);
        T.Run("third check 3: an emptied cell of an old array formula on hold, and of a data table", EmptiedCellOfFixedRange);
        T.Run("third check 4: a chain of lists, each made from the size of the one before by INDIRECT", ChainOfLists);
        T.RunLong("third check 5: time that grows with the rows and not with their square", ManyRooms);
        T.Run("the index of arrays by their cells finds what a plain list finds", CellIndex);
        T.Run("third check 6: an array formula whose range the file does not say, or says in two ways", RangeTheFileDoesNotSay);
        T.Run("third check 7: a data table typed over, when a row is put in", DataTableTypedOver);
        T.Run("a range refused to its formula, when rows, columns and worksheets go and come back", RefusedRangeMoves);
        T.Run("an array of unknown size could have the cells that another one fills, and the blanks behind them", ReachedPast);
        T.Run("an array that one of unknown size could reach is for viewing only, whichever of the two was entered first", ReachedInAnyOrder);
        T.Run("arrays that read each other's cells: no doubt stays that rests on nothing but itself", NoDoubtOfItsOwn);
        T.Run("arrays that read each other's cells by INDIRECT: no doubt stays that rests on nothing but itself", RingByIndirect);
        T.Run("an array whose size its ranges alone decide puts no cell beside it in doubt", CertainSizes);
        T.Run("an @ takes the first of a list of references, with all its cells", FirstOfReferences);
        T.Run("the cells such an array fills carry its own marks, and not another array's", FilledCellsOnTheWay);
        T.Run("two arrays that want the same cells, and INDIRECT and OFFSET", RunTimeReadersOfRivals);
        T.Run("of two arrays that want the same cells the one that had them has them again when a change is taken back", CellsBack);
        // FORMULA_TEST_MORE=n: n times as many; FORMULA_TEST_SKIP=n: leaving out that many worksheets at the start.
        int more = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_MORE"), out int asked) && asked > 0 ? asked : 1;
        int skip = int.TryParse(Environment.GetEnvironmentVariable("FORMULA_TEST_SKIP"), out int left) && left > 0 ? left : 0;
        T.RunLong("crowded worksheets: every calculation ends, and no result is usable that is not one", () => Crowded(1 + skip, skip + 400 * more, 24, 16));
        T.Run("crowded worksheets: a change taken back shows again what was there, and so does one made again",
            () => TakenBack(1 + skip, skip + 250 * more, 30));
        // The last lock on a doubt handed round and round (Calculator.SettleDoubt), which nothing here needs with the
        // sixteen changes it allows: with none allowed the lock is used all the time.
        T.Run("crowded worksheets with the lock on doubts used at once", () => Crowded(500001 + skip, 500000 + skip + 150 * more, 20, 0));
        // Those of a wider run (29 December 2026) in which a blank or a result was offered that was not one to use, or in
        // which a doubt went round without settling. In 520095 an array without room kept a size that a second look at
        // the file's results had not found again; in 1092321 D4 stands in C8's way only while C8 has no result, and C8
        // has one only while D4 stands in nobody's way.
        T.Run("crowded worksheets that once showed a fault", () =>
        {
            foreach (int seed in new[] { 21082, 22772, 40065, 40618, 41401, 43434, 60837, 61035, 81237, 102064, 102360, 103572, 120196, 121370,
                                         140210, 140502, 141252, 141451, 161561, 201355, 202724, 220880, 221410, 222429, 241627, 1092321 }) Crowded(seed, seed, 24, 16, tell: false);
            foreach (int seed in new[] { 520095, 680350 }) Crowded(seed, seed, 20, 0, tell: false);
            TakenBack(2731130, 2731130, 30, tell: false);
            TakenBack(5560031, 5560031, 30, tell: false);
            // An array that still has its cells is worked out again after another that wants them.
            TakenBack(7713365, 7713365, 30, tell: false);
        });
    }

    static void Shows(Book b, string at, Value expected, bool usable, string what)
    {
        T.True(Same(b.V(at), expected), $"{what}, {at}: expected {Book.Show(expected)}, got {Book.Show(b.V(at))}");
        T.True(b.Usable(at) == usable, $"{what}, {at} ({Book.Show(b.V(at))}): {(usable ? "expected a result to use" : "it is a result to use")}");
    }

    static readonly Value NoRoom = Value.Err(ErrorCode.Spill), NotCalculated = Value.Err(ErrorCode.Unsupported);
    static Value N(double x) => Value.Num(x);
    static bool Same(in Value a, in Value b) =>
        a.Kind == b.Kind && (a.Kind == ValueKind.Text ? a.Text == b.Text : a.Kind == ValueKind.Empty || a.Number.Equals(b.Number));

    /// <summary>Works everything out again, as the first calculation of the same cells would.</summary>
    static void InFull(Workbook book)
    {
        book.Calc.MarkEverything();
        book.Recalculate();
    }

    static void InTheirOwnWay()
    {
        // A file as Excel saves it: the sorted list would reach the first of its own numbers.
        var b = new Book();
        b.W.BeginLoad();
        b.Set("B5", 3).Set("B6", 1).Set("B7", 2).Set("B8", 5).Set("B9", 4);
        b.Saved("B1", "=SORT(B5:B9)", NoRoom);
        b.W.EndLoad();
        T.Same(b.W.VerifySaved().Count, 0, "a file with SORT in its own data's way: differences");
        for (int round = 0; round < 2; round++)
        {
            Shows(b, "B1", NoRoom, usable: false, round == 0 ? "opened" : "worked out in full");
            InFull(b.W);
        }
        // With B5 empty the list has room, and would fill a cell that it reads.
        b.Clear("B5").Calc();
        for (int round = 0; round < 2; round++)
        {
            Shows(b, "B1", Value.Err(ErrorCode.Circular), usable: false, "the first number is gone");
            InFull(b.W);
        }
        b.Set("B5", 3).Calc();
        Shows(b, "B1", NoRoom, usable: false, "the first number is back");

        // Opened without saved results: each of two arrays wants the other's cells.
        b = new Book();
        b.W.BeginLoad();
        foreach (var (row, text) in new[] { (0, "=SEQUENCE(6)"), (3, "=B9+1"), (7, "=SEQUENCE(6)"), (10, "=B2+1") })
            b.S.LoadFormula(row, 1, text, default, hasSaved: false);
        b.W.EndLoad();
        b.W.VerifySaved();
        for (int round = 0; round < 2; round++)
        {
            Shows(b, "B1", NoRoom, usable: false, "two arrays, each with a formula in its way");
            Shows(b, "B4", N(1), usable: false, "what reads the second one's range");
            Shows(b, "B8", NoRoom, usable: false, "two arrays, each with a formula in its way");
            Shows(b, "B11", N(1), usable: false, "what reads the first one's range");
            InFull(b.W);
        }

        // Typed one after the other.
        b = new Book();
        b.F("B1", "=SEQUENCE(6)").Calc();
        b.F("B3", "=B2+C3").Calc();
        b.F("A3", "=SEQUENCE(1,4)").Calc();
        for (int round = 0; round < 2; round++)
        {
            Shows(b, "B1", NoRoom, usable: false, "a formula typed into the array's range");
            Shows(b, "B3", N(0), usable: false, "which reads the ranges of both arrays");
            Shows(b, "A3", NoRoom, usable: false, "an array across the first one");
            InFull(b.W);
        }
        // They still meet in B3, and one of the two has it: nothing but the order says which, so neither is for use.
        b.Clear("B3").Calc();
        bool first = Same(b.V("B1"), N(1));
        for (int round = 0; round < 2; round++)
        {
            Shows(b, first ? "B1" : "A3", N(1), usable: false, "the formula between them taken away");
            Shows(b, first ? "A3" : "B1", NoRoom, usable: false, "the formula between them taken away");
            Shows(b, "B3", N(first ? 3 : 2), usable: false, "the cell where they meet");
            InFull(b.W);
        }
        // With one of them gone the other is.
        b.Clear(first ? "A3" : "B1").Calc();
        Shows(b, first ? "B1" : "A3", N(1), usable: true, "the other array taken away");
        Shows(b, "B3", N(first ? 3 : 2), usable: true, "the cell where they met");
        InFull(b.W);

        // Two lists side by side that grow into the shares below them.
        b = new Book();
        for (int i = 1; i <= 5; i++) b.Set("A" + (9 + i), i);
        b.Set("D1", 3).Set("E1", 3);
        b.F("A1", "=TAKE(A10:A14,D1)").F("B1", "=TAKE(A10:A14,E1)*2").F("A4", "=COUNT(A2:A3)/COUNT(A2:B3)").F("B4", "=COUNT(B2:B3)/COUNT(A2:B3)");
        b.Calc();
        Shows(b, "A4", N(0.5), usable: true, "both lists have room"); Shows(b, "B4", N(0.5), usable: true, "both lists have room");
        b.Set("D1", 5).Calc();
        Shows(b, "A1", NoRoom, usable: false, "the first list too long"); Shows(b, "A4", N(0), usable: false, "the first list too long");
        b.Set("E1", 5).Calc();
        for (int round = 0; round < 2; round++)
        {
            Shows(b, "A1", NoRoom, usable: false, "both lists too long"); Shows(b, "B1", NoRoom, usable: false, "both lists too long");
            Shows(b, "A4", Value.Err(ErrorCode.Div0), usable: false, "both lists too long"); Shows(b, "B4", Value.Err(ErrorCode.Div0), usable: false, "both lists too long");
            InFull(b.W);
        }
        b.Set("D1", 3).Set("E1", 2).Calc();
        Shows(b, "A4", Value.Num(2.0 / 3), usable: true, "both short enough again"); Shows(b, "B1", N(2), usable: true, "both short enough again");
    }

    static void LargerThanAnArray()
    {
        // A1:A3 are data; B1 fills columns B and C from top to bottom in the file, with a wrong result in B3.
        foreach (var (text, kind, rows) in new[]
                 {
                     ("=A:A*{2,3}", FormulaKind.Dynamic, Sheet.MaxRows), ("=A:A*{2,3}", FormulaKind.Fixed, Sheet.MaxRows),
                     ("=SEQUENCE(600000,2,A1)*2", FormulaKind.Dynamic, 600000),
                 })
        {
            string what = $"{text} over {rows} rows, {kind}";
            var b = new Book();
            b.W.BeginLoad();
            b.Set("A1", 1).Set("A2", 2).Set("A3", 3).Set("B2", 4).Set("B3", 999);
            b.S.LoadFormula(0, 1, text, N(2), hasSaved: true, held: false, kind, rows, 2);
            b.Saved("E1", "=SUM(B2:B3)", N(1003)).Saved("E2", "=B7+1", N(1)).Saved("E3", "=COUNTBLANK(B5:C9)", N(10));
            b.W.EndLoad();
            b.W.VerifySaved();
            for (int round = 0; round < 3; round++)
            {
                string when = what + (round == 0 ? ", opened" : round == 1 ? ", A2 changed" : ", worked out in full");
                foreach (string at in new[] { "B1", "B2", "B3", "E1", "E2", "E3" })
                    T.True(!b.Usable(at), $"{when}: {at} ({Book.Show(b.V(at))}) is a result to use");
                if (round == 0) b.Set("A2", 50).Calc(); else InFull(b.W);
            }
            T.True(Same(b.V("B1"), NotCalculated), $"{what}: B1 says it is not calculated, not {Book.Show(b.V("B1"))}");
            // A number typed into the range is the user's own; and with the formula gone the empty cells are blanks like others.
            b.Set("B2", 7).F("E4", "=B2*2").Calc();
            Shows(b, "E4", N(14), usable: true, what + ", a number typed into the range");
            b.Clear("B1").Calc();
            Shows(b, "E3", N(10), usable: true, what + ", the formula taken away");
            Shows(b, "E2", N(1), usable: true, what + ", the formula taken away");
        }

        // Rows put into the range and taken out of it: its empty cells stay in doubt.
        {
            var b = new Book();
            b.W.BeginLoad();
            b.Set("A1", 1);
            b.S.LoadFormula(0, 1, "=SEQUENCE(1000001,1,A1)", N(1), hasSaved: true, held: false, FormulaKind.Dynamic, 1000001, 1);
            b.S.LoadFormula(0, 3, "=B40+1", N(1), hasSaved: true);
            b.W.EndLoad();
            b.W.VerifySaved();
            b.W.InsertRows(b.S, 10, 5);
            b.Calc(); InFull(b.W);
            T.True(!b.Usable("D1"), $"rows put into the range: D1 ({Book.Show(b.V("D1"))}, {b.S.GetFormula(0, 3)}) is a result to use");
            b.W.DeleteRows(b.S, 10, 20);
            b.Calc(); InFull(b.W);
            T.True(!b.Usable("D1"), $"rows taken out of the range: D1 ({Book.Show(b.V("D1"))}, {b.S.GetFormula(0, 3)}) is a result to use");
        }
    }

    static void ConfirmedNoLonger()
    {
        // B1 is confirmed before D1 is found to want D2, which B1 reads: then nothing vouches for B1 or C1 any more.
        var b = new Book();
        b.W.BeginLoad();
        b.Set("D3", 7).Set("C1", 5);
        b.Saved("D1", "=SEQUENCE(3)", NoRoom);
        b.S.LoadFormula(0, 1, "=HSTACK(D3,D2+5)", N(7), hasSaved: true, held: false, FormulaKind.Dynamic, 1, 2);
        b.Saved("E1", "=C1*2", N(10)).Saved("E2", "=SUM(B1:C1)", N(12));
        b.W.EndLoad();
        T.Same(b.W.VerifySaved().Count, 0, "differences from the file");
        for (int round = 0; round < 2; round++)
        {
            string when = round == 0 ? "opened" : "worked out in full";
            Shows(b, "B1", N(7), usable: false, when); Shows(b, "C1", N(5), usable: false, when);
            Shows(b, "E1", N(10), usable: false, when); Shows(b, "E2", N(12), usable: false, when);
            InFull(b.W);
        }
        b.Clear("D3").Calc();
        // D1 has its room now, and D2 and D3 are its second and third numbers.
        Shows(b, "C1", N(7), usable: true, "the array has room"); Shows(b, "E1", N(14), usable: true, "the array has room");
    }

    static void RoomAgain()
    {
        var b = new Book();
        b.Set("B5", 3).Set("B6", 1).Set("B7", 2).Set("B8", 5).Set("B9", 4);
        b.F("B1", "=FILTER(B5:B9,B5:B9>0)").F("D1", "=SUM(B1:B4)");
        b.Calc();
        Shows(b, "B1", NoRoom, usable: false, "five numbers, and room for four");
        b.Set("B6", -1).Calc();
        Shows(b, "B1", N(3), usable: true, "four numbers left"); Shows(b, "B2", N(2), usable: true, "four numbers left");
        Shows(b, "B3", N(5), usable: true, "four numbers left"); Shows(b, "B4", N(4), usable: true, "four numbers left");
        Shows(b, "D1", N(14), usable: true, "four numbers left");
        b.Set("B6", 1).Calc();
        Shows(b, "B1", NoRoom, usable: false, "five again"); Shows(b, "B2", Value.Empty, usable: false, "five again");
        b.Set("B8", -5).Calc();
        Shows(b, "B1", N(3), usable: true, "four again"); Shows(b, "D1", N(10), usable: true, "four again");
    }

    static void EmptiedCellOfHeldArray()
    {
        var b = new Book();
        b.W.BeginLoad();
        b.Set("A2", 2).Set("A3", 4);
        b.S.LoadFormula(0, 0, "=SEQUENCE(3)", N(1), hasSaved: true, held: false, FormulaKind.Dynamic, 3, 1);
        b.W.EndLoad();
        T.Same(b.W.VerifySaved().Count, 1, "the file has 4 where the third number is 3");
        b.F("C1", "=A2+1").F("C2", "=COUNTBLANK(A1:A3)").F("C3", "=COUNTBLANK(A2:A2)").F("C4", "=COUNTA(A2:B2)");
        b.Calc();
        Shows(b, "C1", N(3), usable: false, "on hold");
        b.Clear("A2").Calc();
        for (int round = 0; round < 2; round++)
        {
            foreach (string at in new[] { "A1", "A2", "A3", "C1", "C2", "C3", "C4" })
                T.True(!b.Usable(at), $"a cell of the array emptied{(round == 0 ? "" : ", worked out in full")}: {at} ({Book.Show(b.V(at))}) is a result to use");
            InFull(b.W);
        }
        b.W.ReleaseHolds();
        b.Calc();
        Shows(b, "A2", N(2), usable: true, "the hold released"); Shows(b, "A3", N(3), usable: true, "the hold released");
        Shows(b, "C1", N(3), usable: true, "the hold released"); Shows(b, "C2", N(0), usable: true, "the hold released");
        Shows(b, "C3", N(0), usable: true, "the hold released"); Shows(b, "C4", N(1), usable: true, "the hold released");
    }

    static void OffsetIntoWantedRange()
    {
        var b = new Book();
        b.Set("C5", 9).F("C1", "=SEQUENCE(6)").F("A1", "=SUM(OFFSET(C1,1,0,2,1))").F("A2", "=COUNTBLANK(INDIRECT(\"C2:C4\"))");
        b.Calc();
        for (int round = 0; round < 3; round++)
        {
            Shows(b, "A1", N(0), usable: false, "round " + round); Shows(b, "A2", N(3), usable: false, "round " + round);
            InFull(b.W);
        }
        b.Clear("C5").Calc();
        Shows(b, "A1", N(5), usable: true, "the array has room"); Shows(b, "A2", N(0), usable: true, "the array has room");
        b.Set("C5", 9).Calc();
        Shows(b, "A1", N(0), usable: false, "none again");
    }

    static void ReadsFurtherAfterMoves()
    {
        // The table's place, the formulas' place, and what is done between them.
        foreach (string move in new[] { "none", "row between", "rows between out", "row above the formulas", "column between", "renamed", "undone" })
        {
            var b = new Book();
            var table = move is "row above the formulas" or "renamed" ? b.W.AddSheet("Data") : b.S;
            string at = ReferenceEquals(table, b.S) ? "" : "Data!";
            for (int r = 1; r <= 4; r++) b.Set("A" + r, 1, table);
            b.Set("B1", 10, table).Set("B2", 20, table).Set("B3", 31, table).Set("B4", 40, table);
            string[] cells = ["D10", "D11", "D12", "E10"];
            b.F("D10", $"=SUMIF({at}A1:A4,1,{at}B1)").F("D11", $"=AVERAGEIF({at}A1:A4,1,{at}B1)").F("D12", $"=LOOKUP(9,{at}A1:A4,{at}B1:B2)").F("E10", "=D10*2");
            b.Calc();
            Shows(b, "D10", N(101), usable: true, move + ", before");
            string? refused = null;
            switch (move)
            {
                case "row between": case "undone": refused = b.W.InsertRows(b.S, 6, 1); cells = ["D11", "D12", "D13", "E11"]; break;
                case "rows between out": refused = b.W.DeleteRows(b.S, 6, 2); cells = ["D8", "D9", "D10", "E8"]; break;
                case "row above the formulas": refused = b.W.InsertRows(b.S, 2, 1); cells = ["D11", "D12", "D13", "E11"]; break;
                case "column between": refused = b.W.InsertColumns(b.S, 2, 1); cells = ["E10", "E11", "E12", "F10"]; break;
                case "renamed": refused = b.W.RenameSheet(table, "Trial data"); break;
            }
            T.True(refused == null, move + ": " + refused);
            b.Calc();
            if (move == "undone")
            {
                T.True(b.W.UndoStructure(b.S) == null, "the row taken out again by Undo");
                cells = ["D10", "D11", "D12", "E10"];
                b.Calc();
            }
            Shows(b, cells[0], N(101), usable: true, move);
            b.Set("B4", 400, table).Calc();
            Shows(b, cells[0], N(461), usable: true, move + ", then B4 is 400"); Shows(b, cells[1], N(115.25), usable: true, move + ", then B4 is 400");
            Shows(b, cells[2], N(400), usable: true, move + ", then B4 is 400"); Shows(b, cells[3], N(922), usable: true, move + ", then B4 is 400");
        }
    }

    static void RunTimeReadersOfLostRoom()
    {
        foreach (bool one in new[] { true, false })
        {
            var b = new Book();
            b.Set("D1", one ? 1 : 3).Set("C5", 9).F("C1", "=SEQUENCE(D1)");
            b.F("F1", "=SUM(C2:C3)").F("F2", "=SUM(INDIRECT(\"C2:C3\"))").F("F3", "=SUM(OFFSET(C1,1,0,2,1))").F("F4", "=COUNTBLANK(INDIRECT(\"C2:C3\"))");
            b.Calc();
            foreach (string at in new[] { "F1", "F2", "F3" }) Shows(b, at, N(one ? 0 : 5), usable: true, "the array has room");
            Shows(b, "F4", N(one ? 2 : 0), usable: true, "the array has room");
            b.Set("D1", 6).Calc();
            for (int round = 0; round < 2; round++)
            {
                Shows(b, "C1", NoRoom, usable: false, "six rows and room for four");
                foreach (string at in new[] { "F1", "F2", "F3" }) Shows(b, at, N(0), usable: false, "six rows and room for four");
                Shows(b, "F4", N(2), usable: false, "six rows and room for four");
                InFull(b.W);
            }
            b.Set("D1", 2).Calc();
            foreach (string at in new[] { "F1", "F2", "F3" }) Shows(b, at, N(2), usable: true, "two rows");
            Shows(b, "F4", N(1), usable: true, "two rows");
        }
    }

    static void EmptiedCellOfFixedRange()
    {
        foreach (bool table in new[] { false, true })
        {
            string what = table ? "a data table" : "an old array formula on hold";
            var b = new Book();
            b.W.BeginLoad();
            b.Set("A2", 2).Set("A3", 4).Set("D9", 5);
            b.S.LoadFormula(0, 0, table ? "=TABLE(,D9)" : "={1;2;3}", N(1), hasSaved: true, held: false, table ? FormulaKind.NotRead : FormulaKind.Fixed, 3, 1);
            b.W.EndLoad();
            b.W.VerifySaved();
            b.F("C1", "=A2+1").F("C2", "=COUNT(A2)").F("C3", "=COUNTBLANK(A1:A3)").F("C4", "=AVERAGE(A1:A3)").F("C5", "=A5+1");
            b.Calc();
            foreach (string at in new[] { "C1", "C2", "C3", "C4" }) T.True(!b.Usable(at), $"{what}: {at} ({Book.Show(b.V(at))}) is a result to use");
            b.Clear("A2").Calc();
            for (int round = 0; round < 2; round++)
            {
                foreach (string at in new[] { "A2", "C1", "C2", "C3", "C4" }) T.True(!b.Usable(at), $"{what}, a cell of it emptied: {at} ({Book.Show(b.V(at))}) is a result to use");
                Shows(b, "C5", N(1), usable: true, what + ": the cell below its range");
                InFull(b.W);
            }
            b.Clear("A1").Calc();
            Shows(b, "C1", N(1), usable: true, what + " taken away"); Shows(b, "C2", N(0), usable: true, what + " taken away");
        }
    }

    static void ChainOfLists()
    {
        foreach (int lists in new[] { 9, 10, 12, 40 })
            foreach (bool lastFirst in new[] { true, false })
            {
                var b = new Book();
                b.Set("A1", 1);
                for (int k = 0; k < lists; k++)
                {
                    int i = lastFirst ? lists - 1 - k : k;
                    // B1 fills down from A1; every other list has one row more than the list to its left has below its first.
                    b.S.SetFormula(0, 1 + i, i == 0 ? "=SEQUENCE(A1)" : $"=SEQUENCE(COUNT(INDIRECT(\"{Letters(i)}2:{Letters(i)}9\"))+1)");
                }
                b.F("AZ1", $"=SUM(INDIRECT(\"{Letters(lists)}1:{Letters(lists)}9\"))");
                b.Calc();
                string what = $"{lists} lists, {(lastFirst ? "the last" : "the first")} entered first";
                Shows(b, "AZ1", N(1), usable: true, what);
                b.Set("A1", 3).Calc();
                Shows(b, "AZ1", N(6), usable: true, what + ", three rows");
                b.Set("A1", 1).Calc();
                Shows(b, "AZ1", N(1), usable: true, what + ", one row again");
            }
        static string Letters(int col) => col < 26 ? ((char)('A' + col)).ToString() : ((char)('A' + col / 26 - 1)).ToString() + (char)('A' + col % 26);
    }

    static void ManyRooms()
    {
        // Each case at two sizes: how many rooms and ranges were looked at for every formula worked out.
        foreach (string kind in new[]
        {
            "a function that is not known", "one that is not known, beside data with a gap", "one that is not known, and other doubts",
            "arrays that stop each other", "arrays that stop each other, a total over them", "an array on every row",
        })
        {
            bool unknown = kind.Contains("not known", StringComparison.Ordinal), stopped = kind.StartsWith("arrays", StringComparison.Ordinal);
            double[] share = new double[2];
            for (int k = 0; k < 2; k++)
            {
                int n = k == 0 ? 2000 : 16000;
                var b = new Book();
                for (int r = 0; r < n; r++)
                {
                    b.S.SetNumber(r, 0, r + 1);
                    b.S.SetFormula(r, 1, unknown ? $"=MYUDF(A{r + 1})" : stopped ? $"=SEQUENCE(3)*A{r + 1}" : $"=SEQUENCE(1,3)*A{r + 1}");
                    if (kind.EndsWith("a gap", StringComparison.Ordinal) && r != 40) b.S.SetNumber(r, 3, r % 17);
                    b.S.SetFormula(r, 5, $"=SUM(C{r + 1}:D{r + 1})");
                    b.S.SetFormula(r, 6, $"=COUNT(C$1:C{r + 1})");
                    b.S.SetFormula(r, 7, $"=COUNT(D$1:D{r + 1})");
                    if (kind.EndsWith("over them", StringComparison.Ordinal)) b.S.SetFormula(r, 8, $"=COUNT(B$1:B{r + 1})");
                }
                if (kind.EndsWith("other doubts", StringComparison.Ordinal)) b.F("B7", "=SORT(B7:B8)").F("B9", "=SORT(C6:C7)").F("B11", "=TRANSPOSE(A1:A4)").F("K1", "=SEQUENCE(3)").Set("K2", 1);
                long done = b.Calc();
                b.S.SetNumber(n / 2, 0, 7);
                done += b.Calc();
                T.Same(b.W.DeleteRows(b.S, n / 2, 1), null, kind + ": one row taken out");
                done += b.Calc();
                share[k] = b.W.Calc.SpansLookedAt / (double)done;
            }
            T.True(share[1] < 1.5 * share[0] + 8, $"{kind}: {share[0]:0.0} rooms looked at for every formula of 2,000 rows, {share[1]:0.0} of 16,000");
        }

        // Two hundred arrays for viewing only, side by side, and at their left others that could reach past all of them: an
        // edit changes the two hundred, and the rooms are measured again for all of them at once.
        foreach (int rows in new[] { 50, 400 })
        {
            var b = new Book();
            b.Set("A1", 1);
            for (int c = 0; c < 200; c++) b.S.SetFormula(1, 5 + c, $"=SEQUENCE({rows + 1})+CODE(\"a\")+$A$1");
            for (int r = 0; r < rows; r++) b.S.SetFormula(2 + r, 2, "=SEQUENCE(1,1)+CODE(\"a\")");
            b.Calc();
            long before = b.W.Calc.RoomsMeasured;
            T.Same(b.Set("A1", 2).Calc(), 200, "formulas worked out");
            long measured = b.W.Calc.RoomsMeasured - before;
            T.True(measured <= 4 * (rows + 200), $"two hundred arrays side by side and {rows} rooms beside them: {measured} rooms measured after an edit");
        }
    }

    sealed class PlainSpan : CellSpan
    {
        public int Last, Right, Of;
        public override int LastRow => Last;
        public override int LastCol => Right;
        public override int Sort => Of;
        public bool Meets(int row0, int row1, int col0, int col1) => Row <= row1 && Last >= row0 && Col <= col1 && Right >= col0;
    }

    static void CellIndex()
    {
        for (int round = 0; round < 60; round++)
        {
            var random = new Random(9000 + round);
            int rows = (round % 4) switch { 0 => 40, 1 => 3000, 2 => 200_000, _ => Sheet.MaxRows }, cols = (round % 3) switch { 0 => 3, 1 => 12, _ => 400 };
            var index = new SpanIndex<PlainSpan>();
            var plain = new List<PlainSpan>();
            int Length() { int most = 1 << random.Next(21); return random.Next(Math.Min(most, rows)); }
            for (int step = 0; step < 1200; step++)
            {
                if (plain.Count == 0 || random.Next(100) < (step < 700 ? 65 : 30))
                {
                    var one = new PlainSpan { Row = random.Next(rows), Col = random.Next(cols), Of = random.Next(6) == 0 ? 1 : 0 };
                    one.Last = Math.Min(one.Row + Length(), rows - 1);
                    one.Right = Math.Min(one.Col + (random.Next(3) == 0 ? random.Next(cols) : random.Next(2)), cols - 1);
                    plain.Add(one);
                    index.Add(one);
                }
                else
                {
                    int at = random.Next(plain.Count);
                    index.Remove(plain[at]);
                    plain.RemoveAt(at);
                }
                T.Same(index.Count, plain.Count, $"round {round}, step {step}: spans in the index");
                if (step % 4 != 0) continue;
                int row0 = random.Next(rows), row1 = Math.Min(row0 + (random.Next(3) == 0 ? 0 : Length()), rows - 1);
                int col0 = random.Next(cols), col1 = Math.Min(col0 + (random.Next(2) == 0 ? 0 : random.Next(cols)), cols - 1);
                var found = new HashSet<PlainSpan>();
                foreach (var one in index.Over(row0, row1, col0, col1))
                    T.True(found.Add(one), "a span found twice");
                var wanted = plain.FindAll(one => one.Meets(row0, row1, col0, col1));
                T.True(found.SetEquals(wanted), $"round {round}, step {step}: {found.Count} spans found over R{row0}:{row1}C{col0}:{col1}, {wanted.Count} are there");
                // One of each group is enough: the rest of the group is passed over, and no other.
                var groups = new HashSet<SpanGroup>();
                var search = index.Over(row0, row1, col0, col1);
                while (search.MoveNext())
                {
                    T.True(groups.Add(search.Current.Group!), "a group come back to after it was left");
                    search.LeaveGroup();
                }
                T.Same(groups.Count, new HashSet<(int, int, int)>(wanted.ConvertAll(one => (one.Col, one.Right, one.Of))).Count, $"round {round}, step {step}: groups");
            }
        }
    }

    static void RangeTheFileDoesNotSay()
    {
        // B1 gives 5, 6, 7 now; the file's third number is wrong, and nothing in it says that B2 and B3 are the formula's.
        string[] ranges =
        [
            """{"firstRow":0,"firstColumn":1,"lastColumn":1,"arrayKind":"dynamic"}""",
            """{"firstRow":0,"lastRow":2,"firstColumn":1,"lastColumn":1,"arrayKind":"dynamic"},{"firstRow":0,"lastRow":1,"firstColumn":1,"lastColumn":1,"arrayKind":"dynamic"}""",
        ];
        foreach (string range in ranges)
        {
            string reply = """
                {"id":"x","name":"t.xlsx","sheets":[{"name":"S","rows":3,"columns":6,"hidden":false,"cells":[
                  {"col":0,"row":0,"text":"3","kind":"number","formula":""},
                  {"col":1,"row":0,"text":"5","kind":"number","formula":"SEQUENCE(A1,1,5)"},
                  {"col":1,"row":1,"text":"6","kind":"number","formula":""},
                  {"col":1,"row":2,"text":"99","kind":"number","formula":""},
                  {"col":3,"row":0,"text":"105","kind":"number","formula":"SUM(B2:B3)"},
                  {"col":3,"row":1,"text":"1","kind":"number","formula":"B9+1"},
                  {"col":3,"row":2,"text":"6","kind":"number","formula":"A1*2"}],
                  "formulaRegions":[RANGE]}],
                 "calculation":{"mode":"auto","names":[]} }
                """.Replace("RANGE", range);
            var session = FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(reply), out _)!;
            var s = session.Workbook.Sheets[0];
            for (int round = 0; round < 2; round++)
            {
                foreach (string at in new[] { "B1", "B2", "B3", "D1", "D2" })
                    T.True(!s.IsUsable(Book.At(at).Row, Book.At(at).Col), $"{range}: {at} ({Book.Show(s.GetValue(Book.At(at).Row, Book.At(at).Col))}) is a result to use{(round == 0 ? "" : ", worked out in full")}");
                T.True(s.IsUsable(0, 0) && s.GetNumber(0, 0) == 3, range + ": A1, to the left of the formula, is a number that was typed");
                T.True(s.IsUsable(2, 3) && s.GetNumber(2, 3) == 6, $"{range}: D3 reads nothing of it, and is {Book.Show(s.GetValue(2, 3))}");
                InFull(session.Workbook);
            }
        }
    }

    static void DataTableTypedOver()
    {
        foreach (int row in new[] { 0, 6, 20 })
        {
            var b = new Book();
            b.W.BeginLoad();
            b.Set("A9", 3).Set("C3", 5).Set("C4", 6);
            b.S.LoadFormula(1, 2, "=TABLE(,A9)", N(4), hasSaved: true, held: false, FormulaKind.NotRead, 3, 1);
            b.W.EndLoad();
            b.W.VerifySaved();
            b.F("E9", "=AVERAGE(C3:C4)").F("E10", "=C3").Calc();
            T.True(!b.Usable("E9") && !b.Usable("E10"), "a data table is for viewing only");
            // The table has no room any more, so its other cell is empty, and no blank to rely on. (Excel refuses the typing.)
            b.Set("C3", 50).Calc();
            Shows(b, "C2", NoRoom, usable: false, "a data table with a cell typed over");
            Shows(b, "E10", N(50), usable: true, "a number typed over one of its cells"); Shows(b, "E9", N(50), usable: false, "with another cell of the table");
            T.Same(b.W.InsertRows(b.S, row, 1), null, "a row put in at " + row);
            b.Calc();
            int moved = row <= 8 ? 1 : 0, table = row <= 1 ? 1 : 0;
            for (int round = 0; round < 2; round++)
            {
                T.True(!b.Usable("E" + (9 + moved)), $"a row put in at {row}: the mean of the typed number and of the table's ({Book.Show(b.V("E" + (9 + moved)))}) is a result to use");
                T.True(!b.Usable("C" + (4 + table)), $"a row put in at {row}: the table's other cell ({Book.Show(b.V("C" + (4 + table)))}) is a blank to use");
                InFull(b.W);
            }
            // The typed number is taken away: the cells are the table's again.
            b.Clear("C" + (3 + table)).Calc();
            foreach (int r in new[] { 2, 3, 4 }) Shows(b, "C" + (r + table), NotCalculated, usable: false, $"a row put in at {row}, the typed number taken away");
            T.True(!b.Usable("E" + (10 + moved)), $"a row put in at {row}, the typed number taken away: a reader of the table's cell is a result to use");
        }
    }

    /// <summary>
    /// The file gives B2 the range B2:B5 and A3 the range A3:C3. Both hold B3, so neither is its formula's to fill;
    /// B4 and B5 are empty, and no blanks to rely on for as long as B2's formula stands, wherever it stands.
    /// </summary>
    static void RefusedRangeMoves()
    {
        const string reply = """
            {"id":"x","name":"t.xlsx","sheets":[{"name":"S","rows":9,"columns":8,"hidden":false,"cells":[
              {"col":1,"row":1,"text":"1","kind":"number","formula":"SEQUENCE(4)*G1"},
              {"col":0,"row":2,"text":"7","kind":"number","formula":"SEQUENCE(1,3)*G1"},
              {"col":1,"row":2,"text":"8","kind":"number","formula":""},
              {"col":6,"row":0,"text":"1","kind":"number","formula":""},
              {"col":7,"row":7,"text":"2","kind":"number","formula":"COUNTBLANK(B4:B5)"},
              {"col":7,"row":8,"text":"1","kind":"number","formula":"COUNTBLANK(B6)"}],
              "formulaRegions":[{"firstRow":1,"lastRow":4,"firstColumn":1,"lastColumn":1,"arrayKind":"dynamic"},
                                {"firstRow":2,"lastRow":2,"firstColumn":0,"lastColumn":2,"arrayKind":"dynamic"}]},
              {"name":"T","rows":1,"columns":1,"hidden":false,"cells":[{"col":0,"row":0,"text":"2","kind":"number","formula":"COUNTBLANK(S!B4:B5)"}]}],
             "calculation":{"mode":"auto","names":[]} }
            """;
        foreach (string move in new[] { "none", "row above", "row inside", "its row", "its column", "the row below its last", "the first rows", "row inside, then its row" })
        {
            var w = FormulaSession.FromReaderReply(Encoding.UTF8.GetBytes(reply), out _)!.Workbook;
            var s = w.Sheets[0];
            var other = w.Sheets[1];
            w.Recalculate();
            void Reads(int row, int col, int blanks, bool usable, string when)
            {
                for (int round = 0; round < 2; round++)
                {
                    T.True(s.GetValue(row, col) is { IsNumber: true } v && v.Number == blanks, $"{move}, {when}: {Book.Show(s.GetValue(row, col))} blanks counted, not {blanks}");
                    T.True(s.IsUsable(row, col) == usable, $"{move}, {when}: the count of blanks is {(usable ? "not " : "")}a result to use{(round == 0 ? "" : ", worked out in full")}");
                    InFull(w);
                }
            }
            Reads(7, 7, 2, usable: false, "as read");
            Reads(8, 7, 1, usable: true, "the cell below the range, as read");
            T.True(!other.IsUsable(0, 0), move + ": the count on the other worksheet");
            void Do(string? refused, string what) { T.True(refused == null, $"{move}: {what}: {refused}"); w.Recalculate(); }
            switch (move)
            {
                case "row above":
                    Do(w.InsertRows(s, 0, 1), "a row put in"); Reads(8, 7, 2, usable: false, "a row further down"); Reads(9, 7, 1, usable: true, "the cell below");
                    Do(w.UndoStructure(s), "taken out again"); break;
                case "row inside":
                    Do(w.InsertRows(s, 4, 1), "a row put in"); Reads(8, 7, 3, usable: false, "a row longer"); Reads(9, 7, 1, usable: true, "the cell below");
                    Do(w.UndoStructure(s), "taken out again"); break;
                case "its row":
                    Do(w.DeleteRows(s, 1, 1), "its row taken out"); Reads(6, 7, 2, usable: true, "the formula gone"); Reads(7, 7, 1, usable: true, "the cell below");
                    Do(w.UndoStructure(s), "put back"); break;
                case "its column":
                    Do(w.DeleteColumns(s, 1, 1), "its column taken out"); T.True(s.GetValue(7, 6).IsError, move + ": the reference has gone");
                    Do(w.UndoStructure(s), "put back"); break;
                case "the row below its last":
                    Do(w.DeleteRows(s, 5, 1), "the row below the range taken out"); Reads(6, 7, 2, usable: false, "the range as it was");
                    Do(w.UndoStructure(s), "put back"); break;
                case "the first rows":
                    Do(w.DeleteRows(s, 0, 4), "the first four rows taken out"); Reads(3, 7, 1, usable: true, "the formula gone");
                    Do(w.UndoStructure(s), "put back"); break;
                case "row inside, then its row":
                    Do(w.InsertRows(s, 4, 1), "a row put in"); Do(w.DeleteRows(s, 1, 1), "its row taken out"); Reads(7, 7, 3, usable: true, "the formula gone");
                    Do(w.UndoStructure(s), "put back"); Reads(8, 7, 3, usable: false, "a row longer"); Reads(9, 7, 1, usable: true, "the cell below");
                    Do(w.UndoStructure(s), "taken out again"); break;
            }
            Reads(7, 7, 2, usable: false, "at the end");
            Reads(8, 7, 1, usable: true, "the cell below the range, at the end");
            // The worksheet out and back.
            Do(w.RenameSheet(s, "Renamed"), "renamed"); Reads(7, 7, 2, usable: false, "renamed");
            Do(w.TakeOutSheet(s), "the worksheet taken out");
            Do(w.PutBackSheet(s, 0), "the worksheet put back");
            Reads(7, 7, 2, usable: false, "the worksheet back"); Reads(8, 7, 1, usable: true, "the cell below, the worksheet back");
            T.True(!other.IsUsable(0, 0), move + ": the count on the other worksheet, the worksheet back");
            // The formula goes: the cells are blanks like others.
            s.SetNumber(1, 1, 5);
            w.Recalculate();
            Reads(7, 7, 2, usable: true, "a number typed over the formula");
        }
        // Entered by an edit over a range that holds another formula: the same.
        foreach (var kind in new[] { FormulaKind.Fixed, FormulaKind.NotRead })
        {
            var b = new Book();
            b.F("B3", "=1+1").F("D1", "=COUNTBLANK(B2:B4)").F("D2", "=B3").F("D3", "=COUNTBLANK(B5)");
            b.Calc();
            Shows(b, "D1", N(2), usable: true, "before the array formula");
            b.S.SetFormula(0, 1, "=SEQUENCE(4)", kind, 4, 1);
            b.Calc();
            for (int round = 0; round < 2; round++)
            {
                Shows(b, "B1", NotCalculated, usable: false, kind + " over another formula"); Shows(b, "D1", N(2), usable: false, kind + " over another formula");
                Shows(b, "D2", N(2), usable: true, kind + " over another formula: that formula"); Shows(b, "D3", N(1), usable: true, kind + ": the cell below its range");
                InFull(b.W);
            }
            b.Clear("B1").Calc();
            Shows(b, "D1", N(2), usable: true, kind + " taken away");
        }
    }

    // ---- crowded worksheets ----

    const int Rows = 12, Cols = 6;

    /// <summary>What is typed into a cell: a formula when it starts with =, a number, or text.</summary>
    sealed class Model
    {
        public readonly SortedDictionary<(int Row, int Col), string> Cells = [];
        public readonly List<string> Log = [];

        public Workbook Build()
        {
            var book = new Workbook();
            book.AddSheet("S");
            foreach (var ((r, c), text) in Cells) Put(book, r, c, text);
            return book;
        }

        public static void Put(Workbook book, int r, int c, string text)
        {
            var sheet = book.Sheets[0];
            if (text.StartsWith('=')) sheet.SetFormula(r, c, text);
            else if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double x)) sheet.SetNumber(r, c, x);
            else sheet.SetText(r, c, text);
        }

        public void Type(Workbook book, int r, int c, string? text)
        {
            Log.Add($"{At(r, c)} {text ?? "cleared"}");
            if (text == null) { Cells.Remove((r, c)); book.Sheets[0].Clear(r, c); }
            else { Cells[(r, c)] = text; Put(book, r, c, text); }
        }
    }

    static string At(int r, int c) => (char)('A' + c) + (r + 1).ToString(CultureInfo.InvariantCulture);

    sealed class Dice(ulong seed)
    {
        ulong state = seed * 0x9E3779B97F4A7C15UL + 0x9876543;
        public int Next(int below)
        {
            state ^= state << 13; state ^= state >> 7; state ^= state << 17;
            return (int)((state >> 11) % (ulong)below);
        }
        public string Cell() => At(Next(Rows), Next(Cols));
        public string Area()
        {
            int r = Next(Rows), c = Next(Cols), down = 1 + Next(5), across = Next(4) == 0 ? 2 : 1;
            return At(r, c) + ":" + At(Math.Min(r + down, Rows - 1), Math.Min(c + across - 1, Cols - 1));
        }
        public string Input() => Next(20) switch { 0 => "x", 1 => "1,5", _ => (Next(9) - 2).ToString(CultureInfo.InvariantCulture) };

        /// <summary>A formula that may fill several cells, more often than not one whose size is known.</summary>
        public string Array()
        {
            int n = 2 + Next(5);
            switch (Next(6))
            {
                case 0 or 1: return $"=SEQUENCE({n})";
                case 2: return $"=SEQUENCE(1,{n})";
                case 3: return $"=SEQUENCE({2 + Next(3)},2,{Cell()})";
            }
            string text;
            do text = Formula(); while (!MayGiveAnArray(text));
            return text;
        }

        public string Formula()
        {
            string a = Area(), b = Area(), c = Cell(), d = Cell();
            int n = 2 + Next(5);
            return Next(33) switch
            {
                0 or 1 or 2 => $"=SEQUENCE({n})",
                3 => $"=SEQUENCE(1,{n})",
                4 => $"=SEQUENCE({2 + Next(3)},2)",
                5 => $"=SEQUENCE(COUNT({a})+1)",
                6 => $"=SEQUENCE(ABS({c})+1)",
                7 or 8 => $"=SORT({a})",
                9 => $"=FILTER({a},{a}>0,9)",
                10 => $"=TAKE({a},ABS({c})+1)",
                11 or 12 => $"={a}*2",
                13 => $"=TRANSPOSE({a})",
                14 => $"=UNIQUE({a})",
                15 => $"=HSTACK({c},{d}+5)",
                16 => $"=VSTACK({c},{a})",
                17 => $"=IF(ISERROR({c}),SEQUENCE({n}),1)",
                18 => $"=IFERROR({c},SEQUENCE({n}))",
                19 => $"=BESSELJ({c},1)",
                20 => $"=SEQUENCE({n})+BESSELJ({c},1)",
                21 => $"={c}+1",
                22 => $"={c}+{d}",
                23 => $"=SUM({a})",
                24 => $"=COUNT({a})/COUNT({b})",
                25 => $"=COUNTBLANK({a})",
                26 => $"=SUM({c}#)",
                27 => $"=ROWS({c}#)",
                28 => $"=SUM(OFFSET({c},1,0,2,1))",
                29 => $"=COUNTBLANK(INDIRECT(\"{a}\"))",
                30 => $"=IF({c}=\"\",\"none\",{c})",
                31 => $"={c}*2",
                _ => $"=MAX({a})+ISBLANK({c})",
            };
        }
    }

    /// <summary>
    /// How large the array of B6 is nobody knows, so it could reach along row 6, over the cells that the array of C4 fills as well: in
    /// Excel the first of the two to come has them. So C4 is for viewing only for as long, and the blanks behind it are in doubt. (Random
    /// workbooks of 30 December 2026: C4 and those blanks were for use, or not, by the order of the edits.) The number in D4 keeps C4
    /// itself out of the columns behind it.
    /// </summary>
    static void ReachedPast()
    {
        void Say(Book b, bool usable, double last, string what)
        {
            for (int round = 0; round < 2; round++)
            {
                T.True(b.Usable("E6") == usable && b.Usable("D8") == usable, $"{what}, round {round}: the blanks behind it are {(usable ? "in doubt" : "offered for use")}");
                Shows(b, "F3", N(1), usable, $"{what}, round {round}"); Shows(b, "F4", N(6), usable, $"{what}, round {round}");
                Shows(b, "C4", N(1), usable, $"{what}, round {round}"); Shows(b, "F5", N(last), usable, $"{what}, round {round}");
                InFull(b.W);
            }
        }
        const string unknown = "=SEQUENCE(1,1)+BESSELJ(1,1)";
        Book With(Book b) => b.Set("D4", 8).F("B6", unknown).F("F3", "=E6+1").F("F4", "=COUNTBLANK(D7:E9)").F("F5", "=C6");

        foreach (bool heldInFile in new[] { false, true })
        {
            // The file's third number is another than the one worked out here: found so at the opening, or saved so.
            var held = new Book();
            held.W.BeginLoad();
            held.Set("C5", 2).Set("C6", 4);
            held.S.LoadFormula(3, 2, "=SEQUENCE(3)", N(1), hasSaved: true, held: heldInFile, FormulaKind.Dynamic, 3, 1);
            held.W.EndLoad();
            held.W.VerifySaved();
            T.True(held.State("C4").Held, "the array is on hold");
            With(held).Calc();
            Say(held, false, 4, "an array on hold in the way");
            held.W.ReleaseHolds();
            held.Calc();
            Say(held, false, 3, "the hold released");
            held.Clear("B6").Calc();
            Say(held, true, 3, "the array of unknown size gone");
        }

        var b = With(new Book()).F("C4", "=SEQUENCE(3)+BESSELJ(1,1)*0");
        b.Calc();
        Say(b, false, 3, "an array for viewing only in the way");
        b.F("C4", "=SEQUENCE(3)").Calc();
        Say(b, false, 3, "an array to rely on in the way");
        b.F("B6", "=1").Calc();
        Say(b, true, 3, "one value in B6");
        b.F("B6", unknown).Calc();
        Say(b, false, 3, "an array of unknown size again");
        // The range of an old array formula is its own, whatever stands beside it, and no array gets past it.
        b.Clear("C4").S.SetFormula(3, 2, "=SEQUENCE(3)", FormulaKind.Fixed, 3, 1);
        b.Calc();
        Say(b, true, 3, "an old array formula in the way");
        b.Clear("C4").F("C4", "=SEQUENCE(3)").Calc();
        Say(b, false, 3, "a dynamic one in its place");
        // A5 wants C5 too, and was not the first.
        b.F("A5", "=SEQUENCE(1,3)").Calc();
        Shows(b, "A5", NoRoom, usable: false, "an array across it");
        Say(b, false, 3, "an array in the way whose cells another one wants as well");
        b.Clear("B6").Calc();
        Shows(b, "C4", N(1), usable: false, "only the other one is left"); Shows(b, "F3", N(1), usable: true, "only the other one is left");
        b.Clear("A5").Calc();
        Say(b, true, 3, "both gone");
    }

    /// <summary>B2 is an array of unknown size, in four ways, and could reach down over B4, which A4 fills. Whatever the order in which they came, neither A4 nor what reads its cells or the blanks beside them is for use.</summary>
    static void ReachedInAnyOrder()
    {
        (string At, string Formula)[] readers = [("F1", "=SUM(A4#)"), ("G1", "=B4"), ("H1", "=ISBLANK(B5)"), ("I1", "=COUNT(A4:C4)"), ("J1", "=A4")];
        void Say(Book b, bool usable, string what)
        {
            for (int round = 0; round < 2; round++)
            {
                foreach (string at in new[] { "A4", "C4", "B5", "F1", "G1", "H1", "I1", "J1" }) T.True(b.Usable(at) == usable, $"{what}, round {round}, {at} ({Book.Show(b.V(at))}): {(usable ? "expected a result to use" : "it is a result to use")}");
                if (usable)
                    foreach (var (at, value) in new[] { ("A4", N(1)), ("C4", N(3)), ("F1", N(6)), ("G1", N(2)), ("H1", Value.Bool(true)), ("I1", N(3)), ("J1", N(1)) }) Shows(b, at, value, usable: true, $"{what}, round {round}");
                InFull(b.W);
            }
        }
        foreach (string unknown in new[] { "=NOSUCH(1)", "=SEQUENCE(3)+BESSELJ(1,1)", "=IFERROR(COUNTIF(INDEX(SEQUENCE(8),0),20),-1)", "=SEQUENCE(B2)" })
            foreach (string order in new[] { "BAR", "BRA", "ABR", "ARB", "RBA", "RAB" })
                foreach (bool eachAlone in new[] { false, true })
                {
                    var b = new Book();
                    foreach (char one in order)
                    {
                        if (one == 'B') b.F("B2", unknown);
                        else if (one == 'A') b.F("A4", "=SEQUENCE(1,3)");
                        else foreach (var (at, formula) in readers) b.F(at, formula);
                        if (eachAlone) b.Calc();
                    }
                    b.Calc();
                    string what = $"{unknown}, {order}{(eachAlone ? ", worked out after each" : "")}";
                    Say(b, false, what);
                    b.Set("B3", 7).Calc();
                    Say(b, true, what + ", a number before the array");
                    b.Clear("B3").Calc();
                    Say(b, false, what + ", and the number gone");
                    b.Clear("B2").Calc();
                    Say(b, true, what + ", and the array of unknown size gone");
                }
    }

    static void NoDoubtOfItsOwn()
    {
        // E3 wants F3, which F1 fills, so F1 is for viewing only; E5 reads it, and is so too; and as nobody knows then how large E5 is, it could
        // reach F5, which F1 fills. With E3 gone the last two rest on nothing but each other.
        var b = new Book();
        b.F("F1", "=SEQUENCE(6)").F("E5", "=UNIQUE(F3:F6)").Calc();
        void Say(bool usable, string what)
        {
            for (int round = 0; round < 2; round++) { Shows(b, "F1", N(1), usable, $"{what}, round {round}"); Shows(b, "F6", N(6), usable, $"{what}, round {round}"); Shows(b, "E5", N(3), usable, $"{what}, round {round}"); Shows(b, "E8", N(6), usable, $"{what}, round {round}"); if (usable) InFull(b.W); }
        }
        Say(true, "two arrays");
        for (int time = 0; time < 2; time++)
        {
            b.F("E3", "=SEQUENCE(1,6)").Calc();
            Shows(b, "E3", NoRoom, usable: false, "a third one across the first"); Say(false, "a third one across the first");
            b.Clear("E3").Calc();
            Say(true, "the third one gone");
        }

        // The file has no result for B1. It is worked out before the results of the file have been checked, from D1, which is not yet one to use
        // then, and could reach it. The check finds D1 as the file has it, and with that B1 as well.
        foreach (bool inOne in new[] { false, true })
        {
            b = new Book();
            b.W.BeginLoad();
            b.Set("D2", 2).Set("D3", 3);
            b.S.LoadFormula(0, 3, "=SEQUENCE(3)", N(1), hasSaved: true, held: false, FormulaKind.Dynamic, 3, 1);
            b.S.LoadFormula(0, 1, "=SORT(D1:D3,,-1)", default, hasSaved: false, held: false, FormulaKind.Dynamic, 1, 1);
            b.W.EndLoad();
            if (!inOne) b.Calc();
            T.Same(b.W.VerifySaved().Count, 0, "differences from the file");
            b.Calc();
            Shows(b, "D1", N(1), usable: true, "after the check"); Shows(b, "D3", N(3), usable: true, "after the check");
            Shows(b, "B1", N(3), usable: true, "after the check"); Shows(b, "B3", N(1), usable: true, "after the check");
        }
    }

    /// <summary>
    /// While F11 is empty E11 wants the cells that D12 fills, and both are for viewing only, with C7, which counts blanks among those cells, F5,
    /// which sorts C7, and so E11, which begins with F5. When F11 is filled again E11 has no room, whatever it holds: nothing is in doubt. (Nothing
    /// tells which cells INDIRECT reads: C7 was looked at only after E11 had been found in doubt once more. Crowded worksheet 2731130.)
    /// </summary>
    static void RingByIndirect()
    {
        var b = new Book();
        b.F("C7", "=COUNTBLANK(INDIRECT(\"E12:F12\"))"); b.F("F5", "=SORT(C5:C10)"); b.F("D12", "=SEQUENCE(1,2)");
        b.F("F11", "=SEQUENCE(2,2,C4)"); b.F("E11", "=SEQUENCE(2,2,F5)");
        b.Calc();
        T.True(b.Usable("C7") && b.Usable("F5") && b.Usable("E12"), "with no room for E11 nothing is in doubt");
        for (int i = 0; i < 2; i++)
        {
            b.Clear("F11"); b.Calc();
            T.True(!b.Usable("E12") && !b.Usable("C7") && !b.Usable("F5"), "two arrays want E12");
            b.F("F11", "=SEQUENCE(2,2,C4)"); b.Calc();
            T.True(b.Usable("E12") && b.Usable("C7") && b.Usable("F5"), "and when E11 has no room again nothing is in doubt");
        }
    }

    /// <summary>
    /// Excel for Windows fills three cells with each of the first formulas, as many as the first of the references has (30 December 2026). Here
    /// they are not calculated, or give one value: that is for viewing only, and so are the blanks below. (The app's own saved workbooks,
    /// opened in Excel, showed it.)
    /// </summary>
    static void FirstOfReferences()
    {
        static Book Start(string formula)
        {
            var b = new Book();
            double[] first = [3, 8, 1, 9, 4, 5];
            for (int i = 0; i < 6; i++) b.Set("A" + (i + 1), first[i]).Set("B" + (i + 1), 10 * i + 10);
            b.F("D2", formula).F("K1", "=ISBLANK(D3)").F("K2", "=COUNTBLANK(D4:D9)").Calc();
            return b;
        }
        const string Several = "OFFSET(A1,1,0,A1:A3,1)";
        foreach (string made in new[] { "SORT(#)", "UNIQUE(#)", "SORTBY(#,B1:B3)", "EXPAND(#,10)", "WRAPCOLS(#,2)", "WRAPROWS(#,2)", "#", "LET(x,#,SORT(x))", "LAMBDA(x,SORT(x))(#)", "INDEX(A1:B6,0,{1,2})", "XLOOKUP({3,8},A1:A6,A1:B6)" })
            foreach (string round in new[] { "=@#", "=LEN(@#)", "=1+@#", "=LEN(@@#)" })
            {
                string formula = round.Replace("#", made.Replace("#", Several));
                var b = Start(formula);
                foreach (string at in new[] { "D2", "D3", "D4", "K1", "K2" }) T.True(!b.Usable(at), $"{formula}: {at} is offered for use");
            }
        // The first of these is one cell, or one value, and nothing below is in doubt.
        foreach (string formula in new[] { "=@INDEX(A1:B6,{1,2},1)", "=@INDEX(A1:B6,{1,2},{1,2})", "=LEN(@IF({TRUE,FALSE},A1:A6,B1:B6))", "=@CHOOSE({1,2},A1:A6,B1:B6)", "=@SORT(A1:A6)", "=@OFFSET(A1,1,0,3,1)", "=@LET(x,A1:A6,x+x)" })
        {
            var b = Start(formula);
            foreach (string at in new[] { "D2", "D3", "K1", "K2" }) T.True(b.Usable(at), $"{formula}: {at} is not offered for use");
        }
        // One value however many it adds, and a name of LET that is used over and over.
        Book one = Start("=SUM(@" + Several + ")"), many = Start("=@LET(a,A1:A6," + string.Concat(Enumerable.Range('b', 20).Select(c => $"{(char)c},{(char)(c - 1)}+{(char)(c - 1)},")) + "u*0+1)");
        T.True(!one.Usable("D2") && one.Usable("D3") && one.Usable("K1"), "the blanks below a total");
        Shows(many, "D2", N(1), many.Usable("D2"), "a name used over and over");
    }

    /// <summary>
    /// =TEXT(A1:A5,"0") fills five cells in Excel whatever the format makes of the numbers. Its texts are for viewing only; that D2 and C7 are
    /// empty is not in doubt, and the array of A8, which goes below it, is one to rely on.
    /// </summary>
    static void CertainSizes()
    {
        static Book Start(string formula, bool named = false)
        {
            var b = new Book();
            for (int i = 1; i <= 5; i++) b.Set("A" + i, i);
            if (named) b.W.DefineName("scores", "=Sheet1!$A$1:$A$5");
            b.F("A8", "=SEQUENCE(1,8)").F("K1", "=ISBLANK(D3)").F("K2", "=COUNTBLANK(C20:F30)").F("K3", "=SUM(A8:H8)").F("C2", formula).Calc();
            return b;
        }
        void Beside(Book b, bool usable, string what, bool calculated = true)
        {
            for (int round = 0; round < 2; round++)
            {
                T.True(!b.Usable("C2"), $"{what}: C2 is offered for use");
                T.True(b.Usable("D3") == usable && b.Usable("C20") == usable, $"{what}, round {round}: the blanks beside it are {(usable ? "in doubt" : "offered for use")}");
                Value none = Value.Err(ErrorCode.Unsupported);
                Shows(b, "K1", calculated ? Value.Bool(true) : none, usable, $"{what}, round {round}"); Shows(b, "K2", calculated ? N(44) : none, usable, $"{what}, round {round}");
                Shows(b, "C8", N(3), usable, $"{what}, round {round}"); Shows(b, "K3", N(36), usable, $"{what}, round {round}");
                if (round == 0) b.F("J40", "=A1+A5").Calc();
            }
        }
        // Fills C2:C6, or the size told.
        foreach (var (formula, size) in new (string, (int, int))[]
        {
            ("=TEXT(A1:A5,\"0\")", (5, 1)), ("=A1:A5*RAND()", (5, 1)), ("=RANDARRAY(5)", (5, 1)), ("=RANDARRAY(4,,1,6,TRUE)", (4, 1)), ("=ROUND(RANDARRAY(5)*100,0)", (5, 1)),
            ("=SORT(A1:A5*RAND())", (5, 1)), ("=TRANSPOSE(TEXT(A1:E1,\"0\"))", (5, 1)), ("=-TEXT(+A1:A5,\"0\")%", (5, 1)), ("=A1:A3+{1;2;3;4}*RAND()", (4, 1)),
            ("=TEXT($A$1:$A$5,\"0\")&LEFT(\"abc\",A1:A5)", (5, 1)), ("=TEXT(scores,\"0\")", (5, 1)),
        })
        {
            var b = Start(formula, formula.Contains("scores"));
            T.Same(b.S.GetSpillSize(1, 2), size, formula);
            Beside(b, usable: true, formula);
        }
        // A size that turns on a value, on a choice, or on how far a column goes.
        foreach (string formula in new[]
        {
            "=SEQUENCE(5+0*RAND())", "=RANDARRAY(A5)", "=RANDARRAY(5+0*RAND())", "=UNIQUE(TEXT(A1:A5,\"0\"))", "=FILTER(A1:A5,A1:A5*RAND()>=0)", "=IF(RAND()<2,A1:A5)", "=CHOOSE(1+0*RAND(),A1:A5,1)",
            "=IFERROR(TEXT(A1:A5,\"0\"),0)", "=TAKE(TEXT(A1:A5,\"0\"),5)", "=SORT(TEXT(A1:A5,\"0\"),1+0*RAND())", "=LET(x,A1:A5,TEXT(x,\"0\"))", "=OFFSET(A1,0,0,5+0*RAND())", "=BESSELJ(A1:A5,1)",
        })
            Beside(Start(formula), usable: false, formula);

        // Not calculated, nothing says how large it is here; without room it wants its five cells and no more.
        var c = Start("=TEXT(A1:A5,\"0\")");
        c.F("A3", "=NOSUCHFUNCTION(1)").Calc(); Beside(c, usable: false, "it reads a cell that is not calculated", calculated: false);
        c.Set("A3", 3).Calc(); Beside(c, usable: true, "the cell is typed over");
        c.Set("C4", 9).Calc();
        Shows(c, "C2", NoRoom, usable: false, "no room"); Beside(c, usable: true, "no room");
        T.True(!c.Usable("C3") && !c.Usable("C6"), "the blanks that it wants are offered for use");
        c.Clear("C4").Calc(); Beside(c, usable: true, "room again");
        // Beside another array that wants one of its cells, its own are in doubt, as they are anyhow; what lies behind both is not.
        c.F("B4", "=SEQUENCE(1,3)").Calc(); Beside(c, usable: true, "a contest for a cell");
        T.True(!c.Usable("D4"), "a cell that the other wants is offered for use");

        // From a file: until it has been worked out here, only the file says how large it is. A result on hold may be another's.
        foreach (bool agrees in new[] { true, false })
        {
            var b = new Book();
            b.W.BeginLoad();
            for (int i = 1; i <= 5; i++) b.Set("A" + i, i);
            for (int i = 2; i <= 5; i++) b.S.SetText(i, 2, (agrees ? i : 9 - i).ToString());
            b.S.LoadFormula(1, 2, "=TEXT(A1:A5,\"0\")", Value.Str("1"), hasSaved: true, held: false, FormulaKind.Dynamic, 5, 1);
            b.W.EndLoad();
            T.Same(b.W.VerifySaved().Count, agrees ? 0 : 1, "differences from the file");
            b.Calc();
            T.True(b.Usable("D3") == agrees && b.Usable("C20") == agrees && !b.Usable("C3"), agrees ? "after the check" : "on hold");
            if (agrees) continue;
            b.W.ReleaseHolds(); b.Calc();
            T.True(b.Usable("D3") && b.Usable("C20") && !b.Usable("C3"), "the hold is released");
        }
    }

    /// <summary>E1 reads itself, and could reach down past what D3 fills. Whatever reads the filled cells alone has nothing to do with that ring.</summary>
    static void FilledCellsOnTheWay()
    {
        var b = new Book();
        b.F("E1", "=SEQUENCE(E1)").F("D3", "=SEQUENCE(2,2)+BESSELJ(1,1)*0").F("H9", "=SUM(D3:E4)").F("H10", "=SUM(E3:E5)").F("H11", "=E5");
        b.Calc();
        for (int round = 0; round < 2; round++)
        {
            Shows(b, "E1", Value.Err(ErrorCode.Circular), usable: false, "round " + round);
            Shows(b, "H9", N(10), usable: false, "round " + round);
            Shows(b, "H10", Value.Err(ErrorCode.Circular), usable: false, "round " + round);
            Shows(b, "H11", Value.Err(ErrorCode.Circular), usable: false, "round " + round);
            InFull(b.W);
        }
        b.F("E1", "=1").Calc();
        Shows(b, "H10", N(6), usable: false, "the ring gone"); Shows(b, "H11", N(0), usable: false, "the ring gone, and the array of D3 could reach further");
        b.F("D3", "=SEQUENCE(2,2)").Calc();
        Shows(b, "H9", N(10), usable: true, "an array to rely on"); Shows(b, "H10", N(6), usable: true, "an array to rely on"); Shows(b, "H11", N(0), usable: true, "an array to rely on");
    }

    /// <summary>That A4 fills a cell which B2 wants too is found when both are written: a formula that reads through INDIRECT or OFFSET has to hear of it then.</summary>
    static void RunTimeReadersOfRivals()
    {
        var b = new Book();
        b.Set("B5", 1).F("B2", "=SEQUENCE(5)").F("A4", "=SEQUENCE(1,2)").F("F5", "=A5+B4").F("D8", "=F5*3");
        b.F("D9", "=SUM(INDIRECT(\"F5\"))").F("D10", "=SUM(OFFSET(F4,1,0))").F("D11", "=D9+1").F("D12", "=SUM(INDIRECT(\"A4:B4\"))");
        void Say(bool usable, string what)
        {
            for (int round = 0; round < 2; round++)
            {
                foreach (var (at, value) in new[] { ("B4", 2), ("F5", 2), ("D8", 6), ("D9", 2), ("D10", 2), ("D11", 3), ("D12", 3) }) Shows(b, at, N(value), usable, $"{what}, round {round}");
                if (usable) InFull(b.W);        // the first to be worked out has the cells they both want
            }
        }
        b.Calc();
        Say(true, "a typed number keeps B2 out");
        b.Clear("B5").Calc();
        Say(false, "nothing but A4 keeps B2 out");
        b.Clear("B2").Calc();
        Say(true, "B2 gone");
    }

    /// <summary>
    /// B1 and A2 both want B2 (Codex's third review of 1.4.0, finding 11). The first to be entered has it. Cleared, it
    /// leaves the cells to the other; and when that is taken back, whoever takes it back says who had them.
    /// </summary>
    static void CellsBack()
    {
        const string column = "=SEQUENCE(4,1,31)", row = "=SEQUENCE(1,4,51)";
        static void Back(Book b, string at, int rows, int cols) { var (r, c) = Book.At(at); b.W.Calc.GiveBack(b.S, r, c, rows, cols); }
        static string Size(Book b, string at) { var (r, c) = Book.At(at); return b.S.GetSpillSize(r, c) is var (rows, cols) ? rows + "x" + cols : "one cell"; }
        void Says(Book b, bool ofColumn, bool both, string what)
        {
            for (int round = 0; round < 2; round++)
            {
                Shows(b, "B2", N(ofColumn ? 32 : 52), usable: !both, what);
                Shows(b, "G1", N(ofColumn ? 33 : 53), usable: !both, what + ", read by another formula");
                T.Same(Size(b, ofColumn ? "B1" : "A2"), ofColumn ? "4x1" : "1x4", what + ": the cells of the one that has them");
                if (both) Shows(b, ofColumn ? "A2" : "B1", NoRoom, usable: false, what + ": the other");
                b.Set("H1", round).Calc();          // something else is typed: nothing changes hands
            }
        }
        foreach (bool ofColumn in new[] { true, false })
        {
            var (first, second) = ofColumn ? ("B1", "A2") : ("A2", "B1");
            var (its, theirs) = ofColumn ? (column, row) : (row, column);
            var (rows, cols) = ofColumn ? (4, 1) : (1, 4);
            var b = new Book();
            b.F(first, its).Calc();
            b.F(second, theirs).Calc();
            b.F("G1", "=B2+1").Calc();
            Says(b, ofColumn, both: true, first + " entered first");
            for (int again = 0; again < 2; again++)
            {
                b.Clear(first).Calc();
                Says(b, !ofColumn, both: false, first + " cleared");
                b.F(first, its);
                Back(b, first, rows, cols);
                b.Calc();
                Says(b, ofColumn, both: true, first + " back");
            }
            // Asked for again, with nothing to change.
            Back(b, first, rows, cols);
            T.Same(b.Calc(), 0, "nothing to work out where it has its cells already");
            Says(b, ofColumn, both: true, first + " asked for again");
            // Without a word who had them the other keeps them.
            b.Clear(first).Calc();
            b.F(first, its).Calc();
            Says(b, !ofColumn, both: true, first + " entered anew");
        }

        // The one that has its cells back reads its rival, which is worked out first then: it finds them kept.
        var reads = new Book();
        reads.F("B1", "=SEQUENCE(4,1,31+ISERROR(A2))").Calc();
        reads.F("A2", row).Calc();
        Shows(reads, "B2", N(33), usable: false, "B1 reads A2, which has no room");
        reads.Clear("B1").Calc();
        Shows(reads, "B2", N(52), usable: true, "B1 cleared");
        reads.F("B1", "=SEQUENCE(4,1,31+ISERROR(A2))");
        Back(reads, "B1", 4, 1);
        reads.Calc();
        Shows(reads, "B2", N(33), usable: false, "B1 back"); Shows(reads, "A2", NoRoom, usable: false, "B1 back");

        // It needs fewer cells than it had: the others have the rest, each as far as it has room.
        var fewer = new Book();
        fewer.Set("E1", 1).F("B1", "=SEQUENCE(E1)").F("A2", row).F("A4", "=SEQUENCE(1,3,71)").Calc();
        Back(fewer, "B1", 4, 1);
        fewer.Calc();
        Shows(fewer, "B1", N(1), usable: true, "one value"); Shows(fewer, "B2", N(52), usable: true, "one value"); Shows(fewer, "B4", N(72), usable: true, "one value");
        fewer.Set("E1", 3);
        Back(fewer, "B1", 4, 1);
        fewer.Calc();
        Shows(fewer, "B2", N(2), usable: false, "three values"); Shows(fewer, "A2", NoRoom, usable: false, "three values"); Shows(fewer, "B4", N(72), usable: true, "three values");

        // Something typed stands in its way: the other has the cells as before.
        var typed = new Book();
        typed.F("A2", row).Calc();
        typed.Set("B3", 9).F("B1", column);
        Back(typed, "B1", 4, 1);
        typed.Calc();
        Shows(typed, "B1", NoRoom, usable: false, "9 in B3"); Shows(typed, "B2", N(52), usable: true, "9 in B3");

        // Neither moves an array on hold, nor is it moved: it shows the cells that the file gave it until its results are taken.
        var held = new Book();
        held.W.BeginLoad();
        held.Saved("B1", column, N(901)).Set("B2", 902).Set("B3", 903).Set("B4", 904).S.LoadSpill(0, 1, 4, 1);
        held.Saved("A2", row, NoRoom).Saved("G1", "=B2+1", N(903));
        held.W.EndLoad();
        held.W.VerifySaved();
        foreach (string at in (string[])["A2", "B1", "A2"])
        {
            Back(held, at, at == "B1" ? 4 : 1, at == "B1" ? 1 : 4);
            held.Calc();
            T.True(held.State("B1").Held && held.V("B2").Number == 902 && held.V("G1").Number == 903 && Size(held, "B1") == "4x1" && !held.Usable("B2") && !held.Usable("G1"), at + " named beside an array on hold");
            Shows(held, "A2", NoRoom, usable: false, at + " named beside an array on hold");
        }
        held.W.ReleaseHolds();
        held.Calc();
        Says(held, ofColumn: true, both: true, "taken from hold");

        // An old array formula has its cells for good, and what is no dynamic array has none to have back.
        var old = new Book();
        old.S.SetFormula(1, 0, row, FormulaKind.Fixed, 1, 4);
        old.F("B1", column).Set("F1", 5).S.SetFormula(1, 5, "=F1+1", FormulaKind.Ordinary);
        old.Calc();
        Back(old, "B1", 4, 1); Back(old, "F1", 2, 2); Back(old, "F2", 3, 1); Back(old, "J9", 2, 2); Back(old, "A2", 1, 4);
        T.Same(old.Calc(), 0, "nobody is moved");
        Shows(old, "B1", NoRoom, usable: false, "an old array formula in A2:D2"); Shows(old, "B2", N(52), usable: true, "an old array formula in A2:D2");
        Shows(old, "F2", N(6), usable: true, "an ordinary formula");

        // Two at once, each with a rival of its own, and one rival between two.
        var two = new Book();
        two.F("A2", row).F("A6", row).F("B1", column).F("C5", column).F("B4", "=SEQUENCE(1,3,91)").Calc();
        Shows(two, "B2", N(52), usable: true, "two rows"); Shows(two, "C6", N(53), usable: false, "two rows"); Shows(two, "B4", N(91), usable: true, "two rows");
        Back(two, "B1", 3, 1); Back(two, "C5", 4, 1);
        two.Calc();
        Shows(two, "B1", NoRoom, usable: false, "B4 stands in the way of B1"); Shows(two, "B2", N(52), usable: true, "B4 stands in the way of B1");
        Shows(two, "C6", N(32), usable: false, "C5 has its cells"); Shows(two, "A6", NoRoom, usable: false, "C5 has its cells");
    }

    /// <summary>What a crowded worksheet showed, and which cells its arrays filled.</summary>
    sealed class Shown
    {
        public readonly Value[,] Values = new Value[Rows + 14, Cols + 10];
        public readonly bool[,] Use = new bool[Rows + 14, Cols + 10];
        public readonly List<(int Row, int Col, int Rows, int Cols)> Arrays = [];
        public readonly bool Contested, InDoubt;

        public Shown(Workbook book)
        {
            var sheet = book.Sheets[0];
            for (int r = 0; r < Values.GetLength(0); r++)
                for (int c = 0; c < Values.GetLength(1); c++) (Values[r, c], Use[r, c]) = (sheet.GetValue(r, c), sheet.IsUsable(r, c));
            foreach (var area in sheet.Spills)
            {
                Arrays.Add((area.Row, area.Col, area.Rows, area.Cols));
                Contested |= area.Contested;
            }
            Arrays.Sort();
            InDoubt = Rings(book) || book.Calc.RoomsRead;
        }
    }

    /// <summary>
    /// Every change is taken back at some time, and some are made again. Whoever does so says which cells the arrays filled
    /// (Calculator.GiveBack), and the worksheet shows what it showed then, cell for cell, for use or for viewing. The two
    /// exceptions are those of SameShown.
    /// </summary>
    static void TakenBack(int from, int to, int moves, bool tell = true)
    {
        int back = 0, contested = 0, apart = 0, moved = 0;
        for (int seed = from; seed <= to; seed++)
        {
            var dice = new Dice((ulong)seed + 7_000_000);
            var model = new Model();
            for (int i = 0; i < 4; i++) model.Cells[(dice.Next(Rows), dice.Next(Cols))] = dice.Input();
            for (int i = 0; i < 5; i++) model.Cells[(dice.Next(Rows), dice.Next(Cols))] = dice.Array();
            var book = model.Build();
            Calculate(book, seed, model, "at first");
            var steps = new List<(int Row, int Col, string? Before, string? After)>();
            var states = new List<Shown> { new(book) };
            int now = 0;
            for (int move = 1; move <= moves; move++)
            {
                int what = dice.Next(100);
                if (now > 0 && what < 35 || now < steps.Count && what < 60)
                {
                    bool undo = now > 0 && what < 35;
                    var step = steps[undo ? --now : now++];
                    var was = states[now];
                    model.Type(book, step.Row, step.Col, undo ? step.Before : step.After);
                    var had = book.Sheets[0].Spills;
                    foreach (var (r, c, rows, cols) in was.Arrays)
                    {
                        if (had.AnchoredAt(r, c) is not { } own || own.Rows != rows || own.Cols != cols) moved++;
                        book.Calc.GiveBack(book.Sheets[0], r, c, rows, cols);
                    }
                    string when = $"move {move}, {(undo ? "taken back" : "made again")}";
                    Calculate(book, seed, model, when);
                    StandsAlone(book, seed, model, when, locked: book.Calc.Locked);
                    BlanksStand(book, seed, model, when);
                    apart += SameAgain(book, was, seed, model, when);
                    back++;
                    if (was.Contested) contested++;
                    continue;
                }
                steps.RemoveRange(now, steps.Count - now);
                states.RemoveRange(now + 1, states.Count - now - 1);
                // As in the app nothing is typed into a cell that an array fills. What is there already is changed as often as not.
                int row = dice.Next(Rows), col = dice.Next(Cols);
                for (int k = 0; k < 9 && book.Sheets[0].GetState(row, col).Spilled; k++) (row, col) = (dice.Next(Rows), dice.Next(Cols));
                if ((what > 80 || what % 2 == 0) && model.Cells.Count > 0) (row, col) = model.Cells.Keys.ElementAt(dice.Next(model.Cells.Count));
                string? before = model.Cells.GetValueOrDefault((row, col)), text = what > 80 ? null : what > 75 ? dice.Input() : what % 3 == 0 ? dice.Formula() : dice.Array();
                model.Type(book, row, col, text);
                Calculate(book, seed, model, "move " + move);
                steps.Add((row, col, before, text));
                states.Add(new(book));
                now++;
            }
        }
        if (tell) T.Note($"{back} changes of crowded worksheets taken back or made again, {contested} of them to arrays that want the same cells, " +
               $"{moved} arrays that did not fill the cells they had filled; {apart} cells in doubt then or now that showed something else.");
        if (from == 1) T.True(contested > 300 && moved > 300, $"the worksheets have arrays that want the same cells ({contested}) and that go and come back ({moved})");
    }

    static int SameAgain(Workbook book, Shown was, int seed, Model model, string when)
    {
        var now = new Shown(book);
        bool doubt = now.InDoubt || was.InDoubt;
        int apart = 0;
        for (int r = 0; r < was.Values.GetLength(0); r++)
            for (int c = 0; c < was.Values.GetLength(1); c++)
            {
                Value a = now.Values[r, c], b = was.Values[r, c];
                bool use = now.Use[r, c], used = was.Use[r, c], same = Same(a, b);
                if (same && use == used) continue;
                if (doubt && !(use && used)) { apart++; continue; }
                throw new Failed($"{Where(seed, model, when)}: {At(r, c)} is {Book.Show(a)}, {(use ? "to use" : "for viewing")}; before it was {Book.Show(b)}, {(used ? "to use" : "for viewing")}. {Cells(model)}");
            }
        if (!doubt && !now.Arrays.SequenceEqual(was.Arrays)) throw new Failed($"{Where(seed, model, when)}: the arrays fill other cells. {Cells(model)}");
        T.Checks++;
        return apart;
    }

    /// <summary>
    /// What must be true of a workbook however it came to hold what it holds: every result it offers for use is what
    /// its formula gives on the values shown (<see cref="StandsAlone"/>), and no blank it offers for use is one that
    /// an array formula could still fill (<see cref="BlanksStand"/>). Beside that it is compared with the same cells
    /// typed into an empty workbook: what both offer must be the same. Where two arrays want the same cells, the first
    /// to come has them, as in Excel, and another order of coming can show other results; none of those is for use.
    /// </summary>
    static void Crowded(int from, int to, int steps, int doubtTurns, bool tell = true)
    {
        int calculations = 0, contested = 0, reopened = 0, shown = 0, apart = 0, locks = 0;
        int[] cautious = new int[2], cautiousReopened = new int[2], cautiousRivals = new int[2];     // cells the first workbook, then the other, is more cautious about
        long alone = 0, blanks = 0;
        void Examine(Workbook b, int seed, Model model, string when)
        {
            if (b.Calc.Locked && doubtTurns != 0) locks++;
            if (b.Calc.GaveUp) throw new Failed($"{Where(seed, model, when)}: the calculation was given up. {Cells(model)}");
            alone += StandsAlone(b, seed, model, when, locked: b.Calc.Locked);
            blanks += BlanksStand(b, seed, model, when);
        }
        for (int seed = from; seed <= to; seed++)
        {
            var dice = new Dice((ulong)seed);
            var model = new Model();
            for (int i = 0; i < 14; i++) model.Cells[(dice.Next(Rows), dice.Next(Cols))] = dice.Input();
            for (int i = 0; i < 6; i++) model.Cells[(dice.Next(Rows), dice.Next(Cols))] = dice.Formula();
            var book = model.Build();
            book.Calc.MostDoubtTurns = doubtTurns;
            Calculate(book, seed, model, "at first");
            for (int step = 1; step <= steps; step++)
            {
                int r = dice.Next(Rows), c = dice.Next(Cols), what = dice.Next(100);
                if (what < 25 && model.Cells.Count > 0) { var at = model.Cells.Keys.ElementAt(dice.Next(model.Cells.Count)); model.Type(book, at.Row, at.Col, null); }
                else if (what < 55) model.Type(book, r, c, dice.Input());
                else model.Type(book, r, c, dice.Formula());
                Calculate(book, seed, model, "step " + step);
                calculations++;

                var fresh = model.Build();
                Calculate(fresh, seed, model, "afresh, step " + step);
                Examine(book, seed, model, "step " + step);
                bool rivals = book.Calc.Contested() || fresh.Calc.Contested();
                if (rivals) contested++;
                Compare(book, fresh, seed, model, $"step {step} against the same cells typed afresh", rivals ? cautiousRivals : cautious);
                if (step % 4 == 0)
                {
                    InFullEnds(book, seed, model, step);
                    Examine(book, seed, model, $"step {step} worked out in full");
                    Compare(book, fresh, seed, model, $"step {step} worked out in full against the same cells typed afresh", rivals ? cautiousRivals : cautious);
                }
                if (step % 6 == 0)
                {
                    var file = Reopen(book, model);
                    try { file.VerifySaved(); }
                    catch (InvalidOperationException e) { throw new Failed(Where(seed, model, $"step {step}, opened as a file") + ": " + e.Message); }
                    Examine(file, seed, model, $"step {step}, opened as a file");
                    Compare(file, fresh, seed, model, $"step {step}, opened as a file against the same cells typed afresh", rivals ? cautiousRivals : cautiousReopened);
                    // As the app itself saves it: the formulas without their results, and the range that each array filled.
                    var bare = Reopen(book, model, results: false);
                    Calculate(bare, seed, model, $"step {step}, opened as a file without results");
                    Examine(bare, seed, model, $"step {step}, opened as a file without results");
                    Compare(bare, fresh, seed, model, $"step {step}, opened as a file without results against the same cells typed afresh", rivals ? cautiousRivals : cautiousReopened);
                    if (doubtTurns != 0 && !Rings(book) && !Rings(bare)) { apart += SameShown(bare, book, seed, model, $"step {step}, opened as a file without results"); shown++; }
                    reopened++;
                }
            }
        }
        if (tell) T.Note($"{calculations} edits of crowded worksheets, {contested} of them with arrays that want the same cells; {reopened} opened as files, {shown} of them without results and then showing the same everywhere, but for {apart} cells beside arrays in doubt; {locks} times a doubt would not settle; {alone} results worked out alone, {blanks} blanks in doubt. " +
               $"Cells one is more cautious about than the other: edited {cautious[0]}, typed afresh {cautious[1]}; opened as a file {cautiousReopened[0]}, typed afresh {cautiousReopened[1]}; with arrays that want the same cells {cautiousRivals[0]} and {cautiousRivals[1]}.");
    }

    static string Where(int seed, Model model, string when) => $"seed {seed}, {when}, after {string.Join("; ", model.Log.TakeLast(5))}";

    static void Calculate(Workbook book, int seed, Model model, string when)
    {
        try { book.Recalculate(); }
        catch (Exception e) when (e is not Failed) { throw new Failed(Where(seed, model, when) + ": " + e.Message); }
        T.Checks++;
    }

    static void InFullEnds(Workbook book, int seed, Model model, int step)
    {
        book.Calc.MarkEverything();
        Calculate(book, seed, model, $"step {step} worked out in full");
    }

    /// <summary>
    /// Every result offered for use, worked out again by its formula alone among the values shown, typed in. A cell
    /// that is not offered for use, an empty one included, holds a value there that no formula can read and be used.
    /// Locked: a doubt that was fixed covers every blank below the formula and to its right, for others; the formula
    /// itself reads them as blanks.
    /// </summary>
    static int StandsAlone(Workbook book, int seed, Model model, string when, bool locked)
    {
        var sheet = book.Sheets[0];
        int looked = 0;
        foreach (var ((r, c), text) in model.Cells)
        {
            if (!text.StartsWith('=') || !sheet.IsUsable(r, c)) continue;
            var (down, across) = sheet.GetSpillSize(r, c) ?? (1, 1);
            var only = Alone(sheet, r, c, text, ownBlanks: locked);
            var size = only.GetSpillSize(r, c) ?? (1, 1);
            if (size != (down, across))
                throw new Failed($"{Where(seed, model, when)}: {At(r, c)} ({text}) fills {down}x{across}; alone it fills {size.Item1}x{size.Item2} and shows {Book.Show(only.GetValue(r, c))}. {Cells(model)}");
            for (int j = c; j < c + across; j++)
                for (int i = r; i < r + down; i++)
                {
                    // One value of an array need not be a result to use where another is (an error of this engine's in it).
                    if (!sheet.IsUsable(i, j) || (only.IsUsable(i, j) && Same(sheet.GetValue(i, j), only.GetValue(i, j)))) continue;
                    throw new Failed($"{Where(seed, model, when)}: {At(i, j)} of {At(r, c)} ({text}) is {Book.Show(sheet.GetValue(i, j))}, to use; alone it is " +
                                     $"{Book.Show(only.GetValue(i, j))}{(only.IsUsable(i, j) ? "" : ", for viewing")}. {Cells(model)}");
                }
            looked++;
        }
        T.Checks += looked;
        return looked;
    }

    /// <summary>
    /// A worksheet of the values this one shows, typed in, with one formula worked out among them in the place of one
    /// that stands there now. OwnBlanks: the blanks right of the formula and below it are blanks, in doubt or not: to
    /// learn how large an array is that reads the range it wants.
    /// </summary>
    static Sheet Alone(Sheet sheet, int r, int c, string text, bool ownBlanks = false)
    {
        int rows = Math.Max(sheet.RowCount, Rows) + 6, cols = Math.Max(sheet.ColumnCount, Cols) + 6;
        var (down, across) = sheet.GetSpillSize(r, c) ?? (1, 1);
        var alone = new Workbook();
        var only = alone.AddSheet("S");
        for (int j = 0; j < cols; j++)
            for (int i = 0; i < rows; i++)
            {
                if (i >= r && i < r + down && j >= c && j < c + across) continue;
                Value v = sheet.GetValue(i, j);
                if (ownBlanks && v.IsEmpty && i >= r && j >= c) continue;
                if (v.IsError ? Doubtful(sheet, i, j) : !sheet.IsUsable(i, j)) only.SetValue(i, j, NotCalculated);
                else if (!v.IsEmpty) only.SetValue(i, j, v);
            }
        // C4# is the range the array of C4 fills.
        string formula = System.Text.RegularExpressions.Regex.Replace(text, "([A-Z])([0-9]+)#", m =>
        {
            int row = int.Parse(m.Groups[2].ValueSpan, CultureInfo.InvariantCulture) - 1, col = m.Groups[1].Value[0] - 'A';
            if (!sheet.HasFormula(row, col)) return m.Value;
            var (h, w) = sheet.GetSpillSize(row, col) ?? (1, 1);
            return At(row, col) + ":" + At(row + h - 1, col + w - 1);
        });
        only.SetFormula(r, c, formula);
        alone.Recalculate();
        return only;
    }

    /// <summary>Whether what a formula's cell shows is no result to rely on. An error is no result to use, but what a formula makes of one can be.</summary>
    static bool Doubtful(Sheet sheet, int r, int c)
    {
        var state = sheet.GetState(r, c);
        return state.Preview || state.Held || sheet.GetValue(r, c) is { IsError: true, Error: ErrorCode.Unsupported or ErrorCode.Circular };
    }

    /// <summary>
    /// No blank is offered for use that an array formula could still fill: one whose result is not to be relied on
    /// could fill everything to the right of it and below up to what stands in its way; one that is known to have no
    /// room wants the range its size says, and so does one whose size its ranges alone decide (SizeByText). What stands in
    /// its way is typed or a formula. What another array fills is not, and that array is not for use then: had this one come
    /// first, the other would have no room. Looked at cell by cell, from the values shown alone.
    /// </summary>
    static int BlanksStand(Workbook book, int seed, Model model, string when)
    {
        var sheet = book.Sheets[0];
        int found = 0;
        bool InTheWay(int i, int j) => sheet.HasFormula(i, j) || !sheet.GetValue(i, j).IsEmpty && sheet.SpillAt(i, j) == null;
        void MustBeInDoubt(int i, int j, int r, int c, string text, bool inVain = false)
        {
            if (InTheWay(i, j) || sheet.SpillAt(i, j) is { } other && (inVain || (other.Row, other.Col) == (r, c))) return;
            if (sheet.IsUsable(i, j))
                throw new Failed($"{Where(seed, model, when)}: {(sheet.GetValue(i, j).IsEmpty ? "the blank" : "the filled cell")} {At(i, j)} is offered for use, and {At(r, c)} ({text}, {Book.Show(sheet.GetValue(r, c))}) could fill it. {Cells(model)}");
            found++;
        }
        // The range that an array without room wants. A typed value or a formula in it keeps the array out whoever comes first: then the others that fill its cells may count.
        void Wants(int r, int c, int rows, int cols, string text)
        {
            bool inVain = false;
            for (int j = c; j < c + cols; j++)
                for (int i = r; i < r + rows; i++) inVain |= (i, j) != (r, c) && InTheWay(i, j);
            for (int j = c; j < c + cols; j++)
                for (int i = r; i < r + rows; i++) MustBeInDoubt(i, j, r, c, text, inVain);
        }
        foreach (var ((r, c), text) in model.Cells)
        {
            if (!text.StartsWith('=') || !MayGiveAnArray(text) || !Doubtful(sheet, r, c)) continue;
            // One that fills cells another wants, and would count but for that, has the size it has.
            if (sheet.SpillAnchoredAt(r, c) is { Contested: true, Sure: true }) continue;
            Value shown = sheet.GetValue(r, c);
            if (SizeByText(text) is { } size && !sheet.GetState(r, c).Held && !(shown is { IsError: true, Error: ErrorCode.Unsupported or ErrorCode.Circular }))
            {
                bool noRoom = shown is { IsError: true, Error: ErrorCode.Spill };
                if (!noRoom && (sheet.GetSpillSize(r, c) ?? (1, 1)) != size) throw new Failed($"{Where(seed, model, when)}: {At(r, c)} ({text}) fills {sheet.GetSpillSize(r, c)}, not {size}. {Cells(model)}");
                if (noRoom) Wants(r, c, size.Rows, size.Cols, text);
                continue;
            }
            if (shown is { IsError: true, Error: ErrorCode.Spill })
            {
                var high = Alone(sheet, r, c, $"=ROWS({text[1..]})", ownBlanks: true);
                var wide = Alone(sheet, r, c, $"=COLUMNS({text[1..]})", ownBlanks: true);
                if (high.IsUsable(r, c) && wide.IsUsable(r, c) && high.GetValue(r, c).IsNumber && wide.GetValue(r, c).IsNumber)
                {
                    Wants(r, c, (int)high.GetValue(r, c).Number, (int)wide.GetValue(r, c).Number, text);
                    continue;
                }
            }
            var (down, across) = sheet.GetSpillSize(r, c) ?? (1, 1);
            int last = Rows + 12;
            for (int j = c; j < Cols + 8; j++)
            {
                for (int i = r; i <= last; i++)
                {
                    bool own = i < r + down && j < c + across;
                    if (!own && InTheWay(i, j)) { last = i - 1; break; }
                    MustBeInDoubt(i, j, r, c, text);
                }
                if (last < r) break;
            }
        }
        T.Checks++;
        return found;
    }

    /// <summary>The size of an array whose ranges alone decide it, whatever the cells hold, for the formulas made here.</summary>
    static (int Rows, int Cols)? SizeByText(string text)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text, @"^=(SORT\(|TRANSPOSE\(|)([A-Z]+[0-9]+):([A-Z]+[0-9]+)(\)|\*2)$");
        if (!m.Success) return null;
        var ((r0, c0), (r1, c1)) = (Book.At(m.Groups[2].Value), Book.At(m.Groups[3].Value));
        var (rows, cols) = (Math.Abs(r1 - r0) + 1, Math.Abs(c1 - c0) + 1);
        return m.Groups[1].Value == "TRANSPOSE(" ? (cols, rows) : (rows, cols);
    }

    /// <summary>Of the formulas made here, those whose result may have more than one value.</summary>
    static bool MayGiveAnArray(string text) =>
        System.Text.RegularExpressions.Regex.IsMatch(text, @"^=(SEQUENCE|SORT|FILTER|TAKE|TRANSPOSE|UNIQUE|HSTACK|VSTACK|IFERROR|IF\(ISERROR|[A-Z][0-9]+:[A-Z][0-9]+\*)");

    /// <summary>
    /// What both workbooks offer for use must be the same. A cell that only one of them offers is counted: two array
    /// formulas without a result that each read a blank the other could fill keep each other in doubt, and whether
    /// they do depends on which was worked out first.
    /// </summary>
    static void Compare(Workbook a, Workbook b, int seed, Model model, string when, int[] cautious)
    {
        Sheet x = a.Sheets[0], y = b.Sheets[0];
        for (int c = 0; c < Math.Max(x.ColumnCount, y.ColumnCount); c++)
            for (int r = 0; r < Math.Max(x.RowCount, y.RowCount); r++)
            {
                bool usable = x.IsUsable(r, c), usableThere = y.IsUsable(r, c);
                Value v = x.GetValue(r, c), w = y.GetValue(r, c);
                if (usable != usableThere) cautious[usable ? 1 : 0]++;
                else if (usable && !Same(v, w))
                {
                    RandomTests.Dump(a, b);
                    throw new Failed($"{Where(seed, model, when)}: {At(r, c)} is {Book.Show(v)}, to use; there {Book.Show(w)}, to use. {Cells(model)}");
                }
            }
        T.Checks++;
    }

    static string Cells(Model model) => string.Join(" | ", model.Cells.Select(p => At(p.Key.Row, p.Key.Col) + " " + p.Value));

    static bool Rings(Workbook book)
    {
        var sheet = book.Sheets[0];
        for (int c = 0; c < sheet.ColumnCount; c++)
            for (int r = 0; r < sheet.RowCount; r++)
                if (sheet.GetValue(r, c) is { IsError: true, Error: ErrorCode.Circular }) return true;
        return false;
    }

    /// <summary>
    /// The ranges in the file say which of two arrays has the cells that both want, so the workbook opened again shows what it
    /// showed, for use or for viewing. Only a ring depends on where the calculation starts; and array formulas without a
    /// result that read blanks in one another's rooms can keep each other in doubt until everything is worked out again
    /// (Calculator.ForgetDoubts). Such a cell is more cautious in one of the two, and is counted.
    /// </summary>
    static int SameShown(Workbook a, Workbook b, int seed, Model model, string when)
    {
        Sheet x = a.Sheets[0], y = b.Sheets[0];
        bool rooms = a.Calc.RoomsRead || b.Calc.RoomsRead;
        int apart = 0;
        for (int c = 0; c < Math.Max(x.ColumnCount, y.ColumnCount); c++)
            for (int r = 0; r < Math.Max(x.RowCount, y.RowCount); r++)
            {
                Value now = x.GetValue(r, c), was = y.GetValue(r, c);
                bool use = x.IsUsable(r, c), used = y.IsUsable(r, c), same = Same(now, was);
                if (same && use == used) continue;
                bool none = !use && (now.IsEmpty || Same(now, NotCalculated)) || !used && (was.IsEmpty || Same(was, NotCalculated));
                if (rooms && !(use && used) && (same || none)) { apart++; continue; }
                throw new Failed($"{Where(seed, model, when)}: {At(r, c)} is {Book.Show(now)}, {(use ? "to use" : "for viewing")}; before it was {Book.Show(was)}, {(used ? "to use" : "for viewing")}. {Cells(model)}");
            }
        T.Checks++;
        return apart;
    }

    /// <summary>
    /// The workbook as Excel would save it and the app's reader hand it over: typed cells, formulas with their results, and the range of
    /// every array; or as the app saves it, without the results.
    /// </summary>
    static Workbook Reopen(Workbook from, Model model, bool results = true)
    {
        var book = new Workbook();
        var sheet = book.AddSheet("S");
        var old = from.Sheets[0];
        book.BeginLoad();
        for (int c = 0; c < old.ColumnCount; c++)
            for (int r = 0; r < old.RowCount; r++)
            {
                if (old.HasFormula(r, c)) continue;
                Value v = old.GetValue(r, c);
                // The app's own words for no result are not Excel's: such a cell is saved without one.
                if (v.IsEmpty || (v.IsError && v.Error == ErrorCode.Unsupported)) continue;
                if (model.Cells.TryGetValue((r, c), out string? text)) Model.Put(book, r, c, text);
                else if (results) sheet.SetValue(r, c, v);
            }
        foreach (var ((r, c), text) in model.Cells)
        {
            if (!text.StartsWith('=')) continue;
            Value v = old.GetValue(r, c);
            var size = old.GetSpillSize(r, c) ?? (1, 1);
            bool result = results && !(v.IsError && v.Error is ErrorCode.Unsupported or ErrorCode.Circular);
            sheet.LoadFormula(r, c, text, result ? v : default, hasSaved: result, held: false, FormulaKind.Dynamic, size.Item1, size.Item2);
        }
        book.EndLoad();
        return book;
    }
}
