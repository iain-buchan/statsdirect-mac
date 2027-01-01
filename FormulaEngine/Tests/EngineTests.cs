using System.Globalization;
using System.Buffers;
using System.Text;
using System.Text.Json;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>How the engine reads formulas, decides what to calculate, and keeps track of where each result stands.</summary>
static class EngineTests
{
    public static void All()
    {
        T.Run("arithmetic and precedence", Arithmetic);
        T.Run("references", References);
        T.Run("shared formulas and what is recalculated", SharedAndIncremental);
        T.Run("moving and growing ranges", MovingRanges);
        T.Run("formulas that read themselves", Cycles);
        T.Run("arrays that fill cells", Spills);
        T.Run("whole columns", WholeColumns);
        T.Run("saved results, differences and holds", SavedResults);
        T.Run("saved results that differ by rounding alone", RoundingAlone);
        T.Run("saved arrays", SavedArrays);
        T.Run("what Excel and StatsDirect leave in a file", FileShapes);
        T.Run("results for viewing only", ViewingOnly);
        T.Run("kept answers for whole ranges", KeptAnswers);
        T.Run("workbook names", Names);
        T.Run("numbers joined to text", NumbersAsText);
        T.Run("dates and other texts where a number is wanted, as Excel reads them", TextsReadAsNumbers);
        T.Run("fifteen figures, against exact arithmetic", FifteenFigures);
        T.Run("tests that a region's rules would decide", RegionTests);
        T.Run("text with white space at its ends", SpacesAtTheEnds);
        T.Run("a chain 200,000 cells long", LongChain);
        T.Run("the reader's JSON", ReaderReply);
    }

    static void Arithmetic()
    {
        var b = new Book();
        b.IsNumber("=1+2*3", 7);
        b.IsNumber("=(1+2)*3", 9);
        b.IsNumber("=-2^2", 4);             // Excel's rule: the minus sign binds first
        b.IsNumber("=2^3^2", 64);           // and powers go left to right
        b.IsNumber("=10%", 0.1);
        b.IsNumber("=50%*8", 4);
        b.IsNumber("=--3", 3);
        b.IsNumber("=2*-3", -6);
        b.IsNumber("=1E3+1", 1001);
        b.IsNumber("=1.5e-3*2", 0.003);
        b.IsNumber("= 1 + 2 ", 3);
        b.IsNumber("=0.1+0.2", 0.1 + 0.2);
        b.IsNumber("=7/2", 3.5);
        b.IsText("""="a"&"b"&1""", "ab1");
        b.IsText("=\"say \"\"hi\"\"\"", "say \"hi\"");
        b.IsLogical("=1<2", true);
        b.IsLogical("=2<=2", true);
        b.IsLogical("=3<>3", false);
        b.IsLogical("=3>=4", false);
        b.IsLogical("""="a"="A" """.Trim(), true);
        b.IsLogical("""="a"<"b" """.Trim(), true);
        b.IsLogical("""=1<"a" """.Trim(), true);        // any number sorts before any text
        b.IsLogical("""=TRUE>"z" """.Trim(), true);     // and logical values after text
        b.IsError("=1/0", ErrorCode.Div0);
        b.IsError("""="x"+1""", ErrorCode.Value);
        b.IsNumber("""="3"+1""", 4);
        b.IsNumber("=TRUE+1", 2);
        b.IsNumber("=A1+1", 1);              // an empty cell is nothing
        b.IsNumber("=A1", 0);
        b.IsLogical("=A1=0", true);
        b.IsLogical("""=A1="" """.Trim(), true);
        b.IsError("=0^0", ErrorCode.Num);
        b.IsError("=0^-1", ErrorCode.Div0);
        b.IsError("=1E308*10", ErrorCode.Num);
        b.IsError("=#N/A", ErrorCode.NA);
        b.IsError("=1+#REF!", ErrorCode.Ref);
        // What the engine cannot read or does not know is said to be so, not guessed at.
        b.IsError("=1+", ErrorCode.Unsupported);
        b.IsError("=NOSUCHFUNCTION(1)", ErrorCode.Unsupported);
        b.IsError("=nosuchname*2", ErrorCode.Name);
        b.IsNumber("=SUM({1,2;3,4})", 10);
        b.IsNumber("=_xlfn.STDEV.S(2,4)*0+3", 3);
    }

    static void References()
    {
        var b = new Book();
        var other = b.W.AddSheet("Other Data");
        b.Set("A1", 5).Set("A2", 7).Set("B1", 2).Set("B2", 3);
        b.Set("A1", 100, other).Set("A2", 200, other);
        b.F("C1", "=A1*B1").F("C2", "=$A$1+A2").F("C3", "='Other Data'!A1+1").F("C4", "=SUM(A:A)").F("C5", "=SUM(A1:B2)");
        b.F("C6", "=SUM(1:1)").F("C7", "=Sheet1!A2*2").F("C8", "=SUM('Other Data'!A1:A3)").F("C9", "=Nowhere!A1").F("C10", "=SUM(B:B,A1)");
        b.F("B1", "=Sheet1!A1+'Other Data'!A2", other);
        b.Calc();
        b.Number("C1", 10); b.Number("C2", 12); b.Number("C3", 101); b.Number("C4", 12); b.Number("C5", 17);
        b.Number("C6", 17);                 // row 1 holds 5, 2 and C1 itself, which is 10
        b.Number("C7", 14); b.Number("C8", 300); b.Error("C9", ErrorCode.Ref); b.Number("C10", 10);
        T.True(other.GetValue(0, 1).Number == 205, "a formula on another sheet");

        b.Set("A1", 6);
        int n = b.Calc();
        b.Number("C1", 12); b.Number("C2", 13); b.Number("C4", 13); b.Number("C5", 18); b.Number("C6", 20); b.Number("C10", 11);
        T.True(other.GetValue(0, 1).Number == 206, "a change reaches a formula on another sheet");
        T.Same(n, 7, "cells worked out after one change");

        b.Set("A1", 1000, other);
        b.Calc();
        b.Number("C3", 1001); b.Number("C8", 1200);
        T.Same(b.S.GetFormula(0, 2), "A1*B1", "the formula as the cell holds it");
        T.Same(b.S.GetFormula(1, 2), "$A$1+A2", "the formula as the cell holds it");
    }

    static void SharedAndIncremental()
    {
        var b = new Book();
        const int rows = 1000;
        for (int r = 0; r < rows; r++)
        {
            b.S.SetNumber(r, 0, r + 1);
            b.S.SetFormula(r, 1, $"=A{r + 1}*2");
            b.S.SetFormula(r, 2, $"=SUM(A$1:A$1000)-A{r + 1}");
            b.S.SetFormula(r, 3, "=SUM(A:A)");
        }
        T.Same(b.W.FormulaCellCount, 3000L, "formula cells");
        T.Same(b.W.FormulaDefinitionCount, 3, "distinct formulas: a formula filled down a column is kept once");
        T.Same(b.Calc(), 3000, "cells worked out the first time");
        b.Number("B500", 1000); b.Number("C1", 500499); b.Number("D7", 500500); b.Number("C1000", 499500);
        T.Same(b.S.GetFormula(499, 1), "A500*2", "a shared formula read back in row 500");
        T.Same(b.S.GetFormula(499, 2), "SUM(A$1:A$1000)-A500", "a shared formula read back in row 500");

        T.Same(b.Calc(), 0, "nothing changed, nothing worked out");
        b.Set("A5", 5);
        T.Same(b.Calc(), 0, "the same value typed again changes nothing");

        b.Set("A5", 1000);
        T.Same(b.Calc(), 2001, "one input: its own row's formula, and the two columns that read the whole column");
        b.Number("B5", 2000); b.Number("B6", 12); b.Number("C1", 501494); b.Number("C5", 500495); b.Number("D1000", 501495);

        // A formula replaced by a number, and a number by a formula.
        b.Set("B5", 1);
        b.F("A6", "=B5+10");
        b.Calc();
        b.Number("A6", 11); b.Number("B6", 22); b.Number("D1", 501495 - 6 + 11);
        T.Same(b.W.FormulaCellCount, 3000L, "one formula gone and one come");
        T.True(b.S.GetFormula(4, 1) == null, "the cell typed over holds no formula");
    }

    static void MovingRanges()
    {
        var b = new Book();
        const int rows = 2000;
        for (int r = 0; r < rows; r++) b.S.SetNumber(r, 0, r + 1);
        for (int r = 0; r < rows - 2; r++)
        {
            b.S.SetFormula(r, 1, $"=SUM(A{r + 1}:A{r + 3})");      // three rows that move with the formula
            b.S.SetFormula(r, 2, $"=B{r + 1}+1");
        }
        for (int r = 0; r < rows; r++) b.S.SetFormula(r, 3, $"=SUM(A$1:A{r + 1})");   // a running total
        T.Same(b.W.FormulaDefinitionCount, 3, "distinct formulas");
        b.Calc();
        b.Number("B1", 6); b.Number("B1998", 1998 + 1999 + 2000); b.Number("C10", 10 + 11 + 12 + 1); b.Number("D2000", 2001000);

        b.Set("A1000", 0);
        int n = b.Calc();
        T.Same(n, 3 + 3 + 1001, "one input: three windows, the three cells that read them, and the running totals from that row down");
        b.Number("B998", 998 + 999); b.Number("B999", 999 + 1001); b.Number("B1000", 1001 + 1002); b.Number("B1001", 1001 + 1002 + 1003);
        b.Number("C998", 998 + 999 + 1); b.Number("D999", 499500); b.Number("D1000", 499500); b.Number("D2000", 2000000);

        // Rows added below are read by whole-column formulas and by nothing else.
        b.F("F1", "=COUNT(A:A)").F("F2", "=SUM(A1:A5000)");
        b.Calc();
        b.Number("F1", 2000); b.Number("F2", 2000000);
        b.Set("A2001", 5);
        T.Same(b.Calc(), 2, "a new row below");
        b.Number("F1", 2001); b.Number("F2", 2000005);
    }

    static void Cycles()
    {
        var b = new Book();
        b.F("A1", "=B1").F("B1", "=A1+1");
        b.Calc();
        b.Error("A1", ErrorCode.Circular); b.Error("B1", ErrorCode.Circular);
        b.F("C1", "=C1+1").F("D1", "=SUM(D1:D5)").F("E1", "=INDEX(E1:E3,1)").F("F1", "=OFFSET(F2,-1,0)");
        b.F("G1", "=G2").F("G2", "=G3").F("G3", "=G1").F("H1", "=G1+1");
        b.Calc();
        b.Error("C1", ErrorCode.Circular); b.Error("D1", ErrorCode.Circular); b.Error("E1", ErrorCode.Circular); b.Error("F1", ErrorCode.Circular);
        b.Error("G1", ErrorCode.Circular); b.Error("G2", ErrorCode.Circular); b.Error("G3", ErrorCode.Circular); b.Error("H1", ErrorCode.Circular);
        T.True(!b.Usable("A1"), "a circular result may not enter an analysis");

        // Breaking the circle puts it right.
        b.Set("A1", 5);
        b.Set("G3", 2);
        b.Calc();
        b.Number("B1", 6); b.Number("G1", 2); b.Number("G2", 2); b.Number("H1", 3);
        T.Same(b.Calc(), 1, "settled, but for the formula with OFFSET, which is worked out every time");

        // Every cell of a ring says so, and so does every cell that reads one of them, whichever is worked out first
        // and whatever its formula would make of the error: nothing that depends on a ring is a result.
        foreach (bool reversed in new[] { false, true })
        {
            var ring = new Book();
            string[] cells = ["A1", "A2", "A3", "B1", "B2"];
            string[] formulas = ["=COUNTBLANK(A2)+1", "=A3*2", "=A1+1", "=COUNTBLANK(A1)+5", "=A2+1"];
            for (int i = 0; i < cells.Length; i++) { int k = reversed ? cells.Length - 1 - i : i; ring.F(cells[k], formulas[k]); }
            ring.Calc();
            ring.Error("A1", ErrorCode.Circular); ring.Error("A2", ErrorCode.Circular); ring.Error("A3", ErrorCode.Circular);
            ring.Error("B1", ErrorCode.Circular); ring.Error("B2", ErrorCode.Circular);
        }
        var reads = new Book();
        reads.F("A1", "=A2").F("A2", "=A1").Set("A3", 4).Set("A4", 6);
        reads.F("B1", "=IFERROR(A1,0)").F("B2", "=ISNUMBER(A2)+1").F("B3", "=COUNT(A1:A4)").F("B4", "=IF(FALSE,A1,7)").F("B5", "=SUM(A3:A4)");
        reads.F("B6", "=INDEX(A1:A4,3)").F("B7", "=INDEX(A1:A4,1)").F("B8", "=ROWS(A1:A4)").F("B9", "=B1+1").F("B10", "=COUNTIF(A:A,\">5\")");
        reads.Calc();
        foreach (string cell in new[] { "B1", "B2", "B3", "B4", "B7", "B9", "B10" }) reads.Error(cell, ErrorCode.Circular);
        reads.Number("B5", 10); reads.Number("B6", 4); reads.Number("B8", 4);
        reads.Set("A2", 2);
        reads.Calc();
        reads.Number("B1", 2); reads.Number("B2", 2); reads.Number("B3", 4); reads.Number("B4", 7); reads.Number("B7", 2); reads.Number("B9", 3); reads.Number("B10", 1);
        T.Same(reads.W.CircularCells, 0, "none left");

        // A reference handed to a function that reads only the cells it turns out to need, or only where the reference
        // lies, does not make a ring because the formula's own cell is inside it.
        var c = new Book();
        for (int r = 1; r <= 5; r++) c.F("A" + r, $"=ROWS($A$1:A{r})");
        c.F("B1", "=ROW(B1)*10+COLUMN(B1)").F("E1", "=ISFORMULA(E1)").F("D1", "=INDEX(D1:D3,2)").Set("D2", 7).Set("F1", 4).F("F2", "=SUM(OFFSET(F2,-1,0,1,1))");
        c.Set("C1", 1);
        for (int r = 2; r <= 300; r++) c.F("C" + r, "=INDEX(C:C,ROW()-1)+1");
        c.F("G1", "=XLOOKUP(2,A1:A5,G1:G5)").Set("G2", 9);
        c.Calc();
        c.Number("A1", 1); c.Number("A5", 5); c.Number("B1", 12); c.Logical("E1", true); c.Number("D1", 7); c.Number("F2", 4);
        c.Number("C2", 2); c.Number("C300", 300); c.Number("G1", 9);
        c.Set("C1", 11);
        T.Same(c.Calc(), 300, "the cells below follow, and the formula with OFFSET is worked out every time");
        c.Number("C300", 310);
        c.Set("D2", 8).Set("G2", 10);
        c.Calc();
        c.Number("D1", 8); c.Number("G1", 10);

        // After a ring, a calculation of everything still reaches its cells.
        var e = new Book();
        e.F("C1", "=C2").F("C2", "=C3").F("C3", "=C1");
        e.W.RecalculateAll();
        e.Error("C1", ErrorCode.Circular);
        e.W.BeginLoad(); e.Set("C3", 2); e.W.EndLoad();
        e.W.RecalculateAll();
        e.Number("C1", 2); e.Number("C2", 2);
    }

    static void Spills()
    {
        var b = new Book();
        b.F("A1", "=SEQUENCE(3)").F("C1", "=SUM(A1#)").F("D1", "=A1#*10");
        b.Calc();
        b.Number("A1", 1); b.Number("A2", 2); b.Number("A3", 3); b.Empty("A4");
        T.True(b.State("A2").Spilled && !b.State("A1").Spilled, "the cells below the formula are marked as filled by it");
        b.Number("C1", 6); b.Number("D1", 10); b.Number("D2", 20); b.Number("D3", 30);

        // An array that grows and shrinks with an input, and a formula that reads one of its cells.
        b.Set("F1", 5).F("G1", "=SEQUENCE(F1)").F("R1", "=G4*2").F("R2", "=SUM(G1#)").F("R3", "=COUNT(G:G)");
        b.Calc();
        b.Number("G5", 5); b.Number("R1", 8); b.Number("R2", 15); b.Number("R3", 5);
        b.Set("F1", 2);
        b.Calc();
        b.Number("G2", 2); b.Empty("G3"); b.Empty("G5"); b.Number("R1", 0); b.Number("R2", 3); b.Number("R3", 2);
        b.Set("F1", 6);
        b.Calc();
        b.Number("G6", 6); b.Number("R1", 8); b.Number("R2", 21); b.Number("R3", 6);

        // No room.
        b.Set("H2", 99).F("H1", "=SEQUENCE(3)");
        b.Calc();
        b.Error("H1", ErrorCode.Spill); b.Number("H2", 99); b.Empty("H3");
        b.Clear("H2");
        b.Calc();
        b.Number("H1", 1); b.Number("H2", 2); b.Number("H3", 3);
        // Typing over one of the filled cells: the typed value stays, the array gives way.
        b.Set("H2", 7);
        b.Calc();
        b.Error("H1", ErrorCode.Spill); b.Number("H2", 7); b.Empty("H3");

        // One of the filled cells is emptied: the array fills it again, and what reads it is worked out after that. (The array
        // in S1 wants the same cells and reads T1, which reads one of them, so that T1 is worked out before the array in S2.)
        var again = new Book();
        again.F("S2", "=SEQUENCE(6)").F("T1", "=S4*10+1").F("S1", "=T1:T5").F("U1", "=S4+100");
        again.Calc();
        again.Number("T1", 31); again.Number("U1", 103);
        T.True(again.Usable("T1") && again.Usable("U1"), "before a filled cell is emptied");
        again.Clear("S4");
        again.Calc();
        again.Number("S4", 3); again.Number("T1", 31); again.Number("U1", 103);
        T.True(again.Usable("T1") && again.Usable("U1"), "what reads a cell that an array fills again");
        T.True(!b.State("H2").Spilled, "the typed cell is an ordinary cell again");

        // Across and down, arithmetic on a range, and the one-cell reading of a range.
        b.F("J1", "=SEQUENCE(2,3)");
        b.Set("N1", 1).Set("N2", 2).Set("N3", 3).F("O1", "=N1:N3*2").F("P2", "=@N1:N3").F("Q1", "=SUM(N1:N3*N1:N3)");
        b.Calc();
        b.Number("J1", 1); b.Number("K1", 2); b.Number("L1", 3); b.Number("J2", 4); b.Number("K2", 5); b.Number("L2", 6);
        b.Number("O1", 2); b.Number("O2", 4); b.Number("O3", 6); b.Number("P2", 2); b.Number("Q1", 14);
        b.Set("N2", 10);
        b.Calc();
        b.Number("O2", 20); b.Number("P2", 10); b.Number("Q1", 110);

        // A range written out keeps its shape, empty cells and all.
        b.F("S1", "=N1:N5");
        b.Calc();
        b.Number("S3", 3); b.Number("S4", 0); b.Number("S5", 0); b.Empty("S6");

        // Replacing an array formula by a value clears what it filled. A cell that holds a value has no array: #REF!.
        b.Set("A1", 42);
        b.Calc();
        b.Number("A1", 42); b.Empty("A2"); b.Empty("A3"); b.Error("C1", ErrorCode.Ref); b.Error("D1", ErrorCode.Ref); b.Empty("D2");
        // A formula that gives one value has that one cell.
        b.F("A1", "=40+2");
        b.Calc();
        b.Number("C1", 42); b.Number("D1", 420);
    }

    static void WholeColumns()
    {
        var b = new Book();
        for (int r = 1; r <= 5; r++) b.Set("A" + r, r).Set("B" + r, 2).Set("C" + r, 1);
        // A function that takes a range reads the part of a whole column that is in use.
        b.IsNumber("=SUM(A:A)", 15); b.IsNumber("=COUNTIF(A:A,\">2\")", 3); b.IsNumber("=SUM(INDEX(A:C,0,2))", 10);
        b.IsNumber("=ROWS(A:A)", 1048576); b.IsNumber("=COUNTBLANK(A:A)", 1048571); b.IsNumber("=COLUMNS(1:1)", 16384);
        b.IsNumber("=SUMPRODUCT(A:A,B:B)", 30); b.IsNumber("=SUMPRODUCT(A:A,B:B,C:C)", 30); b.IsNumber("=SUMXMY2(A:A,B:B)", 15);
        b.IsNumber("=SUMPRODUCT(A:B,B:C)", 40); b.IsNumber("=VLOOKUP(4,A:C,2,FALSE)", 2); b.IsError("=A2:A1048576", ErrorCode.Spill);
        // As an array: up to sixteen whole columns, of which one can be filled in.
        b.F("E1", "=SUM(A:A*B:B)").F("E2", "=IFERROR(SUM(A:A*2),0)").F("E3", "=SUM(A1:A5*B1:B5)").F("G1", "=A:A").F("H1", "=FILTER(A:A,A:A>3)").F("I1", "=SUM(ROW(A:A))").F("J1", "=A:B");
        b.F("M1", "=SUM(SEQUENCE(1048576,16))").F("M2", "=SUM(SEQUENCE(1048576,17))").F("M3", "=IFERROR(SUM(SEQUENCE(1048576,17)),0)");
        b.Calc();
        b.Number("E1", 30); b.Number("E2", 30); b.Number("E3", 30); b.Number("G1", 1); b.Number("G5", 5); b.Number("G6", 0, "an empty cell"); b.Number("G1048576", 0, "the last of them");
        b.Number("H1", 4); b.Number("H2", 5); b.Empty("H3"); b.Number("I1", 549756338176); b.Number("M1", 140737496743936);
        T.True(b.Usable("E1") && b.Usable("E2") && b.Usable("E3") && b.Usable("G1") && b.Usable("H2") && b.Usable("I1") && b.Usable("M1"), "whole columns: for use");
        // More than that is not calculated here, and never passed off as calculated.
        b.Error("J1", ErrorCode.Unsupported); b.Error("M2", ErrorCode.Unsupported); b.Error("M3", ErrorCode.Unsupported); b.Empty("K2");
        T.True(!b.Usable("J1") && !b.Usable("M2") && !b.Usable("M3"), "beyond the limits: not for use");
        b.IsNumber("=SUM(FILTER(A1:A5,A1:A5>3))", 9); b.IsNumber("=SUM(ROW(A1:A3))", 6); b.IsError("=SEQUENCE(1048576)", ErrorCode.Spill);
    }

    /// <summary>
    /// Another program adds a column in another order, and its mean comes out with other last digits. A value less that
    /// mean, close to it, then differs in its first digits. That is rounding, and is told from a real difference.
    /// </summary>
    static void RoundingAlone()
    {
        const int n = 5000;
        var data = new double[n];
        double seed = 4711;
        decimal total = 0;
        for (int r = 0; r < n; r++)
        {
            seed = (seed * 1103515245 + 12345) % 2147483648;
            data[r] = Math.Floor((50 + 50 * (seed / 2147483648)) * 10 + 0.5) / 10;
            total += (decimal)data[r];
        }
        double mean = (double)(total / n);
        string means = $"AVERAGE(A$1:A${n})", spread = $"STDEV.S(A$1:A${n})";
        Book Make(double share, out IReadOnlyList<Difference> found)
        {
            var b = new Book();
            for (int r = 0; r < n; r++) b.S.SetNumber(r, 0, data[r]);
            double sd = b.Eval($"=STDEV.S(A1:A{n})", "H1").Number;
            b.Clear("H1");
            double theirs = mean * (1 + share);
            for (int r = 0; r < n; r++)
                b.Saved($"B{r + 1}", $"(A{r + 1}-{means})/{spread}", Value.Num((data[r] - theirs) / sd));
            found = b.W.VerifySaved();
            return b;
        }

        // A mean 270 steps in the last place away: the order of adding 5,000 numbers can do that.
        var book = Make(3e-14, out var differences);
        T.Same(differences.Count, 0, "differences when the other program's mean differs in its last digits");
        T.True(book.W.ConfirmedAsRounding > 10, $"values close to the mean needed the second look ({book.W.ConfirmedAsRounding})");
        int usable = 0;
        for (int r = 0; r < n; r++) if (book.S.IsUsable(r, 1)) usable++;
        T.Same(usable, n, "every saved value is confirmed");
        // A confirmed cell holds the number worked out here: that is the one that was checked, and the one its readers use.
        double here = book.Eval($"=(A8-AVERAGE(A$1:A${n}))/STDEV.S(A$1:A${n})", "H1").Number;
        T.Same(book.S.GetValue(7, 1).Number, here, "the cell takes the number worked out here");
        T.True(book.S.GetValue(7, 1).Number != (data[7] - mean * (1 + 3e-14)) / book.Eval($"=STDEV.S(A1:A{n})", "H2").Number, "which is not the file's number");

        // A mean out in the tenth figure is not rounding: nothing is confirmed.
        book = Make(1e-10, out differences);
        T.Same(differences.Count, n, "differences when the other mean is out in the tenth figure");

        // The same by the functions that take their function by its number.
        means = $"SUBTOTAL(1,A$1:A${n})";
        spread = $"AGGREGATE(7,4,A$1:A${n})";
        book = Make(3e-14, out differences);
        T.True(differences.Count == 0 && book.W.ConfirmedAsRounding > 10, $"SUBTOTAL and AGGREGATE: {differences.Count} differences, {book.W.ConfirmedAsRounding} values needed the second look");
        book = Make(1e-10, out differences);
        T.Same(differences.Count, n, "SUBTOTAL and AGGREGATE: differences when the other mean is out in the tenth figure");
        T.Same(book.W.ConfirmedAsRounding, 0, "nothing passes the second look");

        // The second look can be switched off; then the values close to the mean are differences.
        var strict = new Book();
        strict.W.StepAllowance = 0;
        for (int r = 0; r < n; r++) strict.S.SetNumber(r, 0, data[r]);
        double sdStrict = strict.Eval($"=STDEV.S(A1:A{n})", "H1").Number;
        strict.Clear("H1");
        for (int r = 0; r < n; r++)
            strict.Saved($"B{r + 1}", $"(A{r + 1}-AVERAGE(A$1:A${n}))/STDEV.S(A$1:A${n})", Value.Num((data[r] - mean * (1 + 3e-14)) / sdStrict));
        int without = strict.W.VerifySaved().Count;
        T.True(without > 10 && without < n / 10, $"without the second look the values close to the mean are held ({without})");

        // An answer that jumps is another answer, not the same answer rounded.
        var jump = new Book();
        jump.Set("A1", 1).Set("A2", 2).Set("A3", 3).Saved("B1", "IF(AVERAGE(A1:A3)>2,100,200)", Value.Num(100));
        T.Same(jump.W.VerifySaved().Count, 1, "an IF that would change sides");
        T.True(!jump.Usable("B1"), "it is on hold");

        // Sums next to nothing. Excel gives 0 for the last + or - of a formula and for SUM; the plain answer of a
        // program that does not follow Excel there is the same answer. In brackets Excel itself gives the plain answer,
        // so a 0 there is another answer.
        var plain = new Book();
        plain.Set("A1", 0.1).Set("A2", 0.2).Set("A3", -0.3)
            .Saved("B1", "A1+A2+A3", Value.Num(0))
            .Saved("B2", "A1+A2+A3", Value.Num(5.551115123125783e-17))
            .Saved("B3", "(A1+A2+A3)", Value.Num(5.551115123125783e-17))
            .Saved("B4", "(A1+A2+A3)", Value.Num(0))
            .Saved("B5", "SUM(A1:A3)", Value.Num(0))
            .Saved("B6", "SUM(A1:A3)", Value.Num(5.551115123125783e-17))
            .Saved("B7", "SUM(A1:A3)", Value.Num(2.7755575615628914e-17))       // the true total, as a program that adds exactly gives it
            .Saved("B8", "SUM(A1:A3)", Value.Num(1e-9))
            .Saved("B9", "A1+A2+A3", Value.Num(1e-9));
        var held = plain.W.VerifySaved();
        foreach (string cell in new[] { "B1", "B2", "B5", "B6", "B7" }) T.True(plain.Usable(cell), cell + " is confirmed");
        // The saved answer agrees, but in signed ranks it would count as an extra positive observation.
        T.True(plain.V("B3").Number == Math.ScaleB(1, -54) && !plain.Usable("B3"), "the parenthesised residue is for display");
        foreach (string cell in new[] { "B4", "B8", "B9" }) T.True(!plain.Usable(cell), cell + " is on hold");

        // The spread of numbers that are all the same is 0 here. A program that takes the mean as the total over the
        // count, and then the distances from it, gives next to nothing instead: the same answer. A spread that is small
        // but real is another answer.
        foreach (double value in new[] { 0.1, 1.1, 74.3, 0.7 })
        {
            const int count = 7;
            double sum = 0;
            for (int i = 0; i < count; i++) sum += value;
            double theirMean = sum / count, squares = 0, distances = 0;
            for (int i = 0; i < count; i++) { squares += (value - theirMean) * (value - theirMean); distances += Math.Abs(value - theirMean); }
            var same = new Book();
            for (int r = 0; r < count; r++) same.S.SetNumber(r, 0, value);
            same.Saved("B1", "STDEV.S(A1:A7)", Value.Num(Math.Sqrt(squares / (count - 1))))
                .Saved("B2", "VAR.S(A1:A7)", Value.Num(squares / (count - 1)))
                .Saved("B3", "STDEV.P(A1:A7)", Value.Num(Math.Sqrt(squares / count)))
                .Saved("B4", "DEVSQ(A1:A7)", Value.Num(squares))
                .Saved("B5", "AVEDEV(A1:A7)", Value.Num(distances / count))
                .Saved("B6", "SQRT(VAR.P(A1:A7))", Value.Num(Math.Sqrt(squares / count)))
                .Saved("B7", "STDEV.S(A1:A7)/AVERAGE(A1:A7)", Value.Num(Math.Sqrt(squares / (count - 1)) / theirMean))
                .Saved("C1", "STDEV.S(A1:A7)", Value.Num(value * 1e-9))
                .Saved("C2", "VAR.S(A1:A7)", Value.Num(value * value * 1e-18))
                .Saved("C3", "AVEDEV(A1:A7)", Value.Num(value * 1e-9))
                .Saved("C4", "IF(STDEV.S(A1:A7)>0,1,2)", Value.Num(1));
            same.W.VerifySaved();
            foreach (string cell in new[] { "B1", "B2", "B3", "B4", "B5", "B6", "B7" }) T.True(same.Usable(cell), $"{cell} of seven times {value} is confirmed");
            foreach (string cell in new[] { "C1", "C2", "C3", "C4" }) T.True(!same.Usable(cell), $"{cell} of seven times {value} is on hold");
            if (squares > 0) T.True(same.W.ConfirmedAsRounding >= 5, $"the second look confirmed them ({same.W.ConfirmedAsRounding}, {value})");
        }
        T.Same(held.Count, 3, "differences among the sums next to nothing");
    }

    static void SavedResults()
    {
        var b = new Book();
        b.W.BeginLoad();
        b.Set("A1", 10).Set("A2", 20);
        b.Saved("B1", "=A1+A2", Value.Num(30));             // the same here
        b.Saved("B2", "=A1*A2", Value.Num(999));            // different here
        b.Saved("B3", "=NOSUCH(A1)", Value.Num(5));         // not calculated here
        b.Saved("B4", "=B1*2", Value.Num(60));              // reads a confirmed result
        b.Saved("B5", "=B2+1", Value.Num(1000));            // reads the different one
        b.Saved("B6", "=B3+1", Value.Num(6));               // reads the one not calculated
        b.Saved("B7", "=1/3", Value.Num(0.33333333333333298));   // Excel's last digits may differ
        b.Saved("B8", """=IF(A1>5,"big","small")""", Value.Str("big"));
        b.Saved("B9", "=A1/0", Value.Err(ErrorCode.Div0));
        b.W.EndLoad();

        T.Same(b.Calc(), 0, "opening a file calculates nothing: the saved results are shown as they are");
        b.Number("B1", 30); b.Number("B2", 999);
        T.True(b.State("B1").FromFile && b.State("B1").Preview && !b.Usable("B1"), "a saved result is for viewing only until it has been checked");

        var differences = b.W.VerifySaved();
        T.Same(differences.Count, 1, "differences found");
        T.True(differences[0].Row == 1 && differences[0].Col == 1 && differences[0].Saved.Number == 999 && differences[0].Local.Number == 200, "the difference is B2: 999 saved, 200 here");
        T.True(b.Usable("B1") && b.State("B1").FromFile, "a result that agrees is confirmed and keeps the file's value");
        b.Number("B2", 999);
        T.True(b.State("B2").Held && !b.Usable("B2"), "a result that differs keeps the file's value, on hold");
        b.Number("B3", 5);
        T.True(b.State("B3").Preview && !b.State("B3").Held && !b.Usable("B3"), "a formula not calculated here stays for viewing only");
        T.True(b.Usable("B4"), "a result that reads a confirmed result is confirmed");
        b.Number("B5", 1000);
        T.True(b.State("B5").Preview && !b.State("B5").Held, "a result that reads a result on hold is for viewing only, and is not itself a difference");
        T.True(!b.Usable("B6"), "a result that reads an unconfirmed result is for viewing only");
        b.Number("B7", 1.0 / 3);
        T.True(b.Usable("B7"), "a difference in the last digits is no difference, and the cell takes the number worked out here");
        T.True(b.Usable("B8"), "text agrees");
        T.True(b.State("B9").FromFile && !b.State("B9").Preview && !b.Usable("B9"), "an error agrees, and an error never enters an analysis");
        T.Same(b.W.Holds().Count(), 1, "cells on hold");
        T.Same(b.W.VerifySaved().Count, 0, "checking again finds nothing new");

        // An input changes. What depends on it is worked out here; the result on hold stays as the file had it.
        b.Set("A1", 11);
        b.Calc();
        b.Number("B1", 31); b.Number("B4", 62);
        T.True(b.Usable("B1") && !b.State("B1").FromFile && b.Usable("B4"), "recalculated here by checked means");
        b.Number("B2", 999);
        T.True(b.State("B2").Held, "still on hold after its input changed");
        b.Number("B5", 1000);
        T.True(!b.Usable("B5"), "still for viewing only");
        b.Error("B3", ErrorCode.Unsupported, "a stale saved result is not shown once its input has changed");

        T.Same(b.W.ReleaseHolds(), 2, "taking the hold off works out the cell and what reads it");
        b.Number("B2", 220); b.Number("B5", 221);
        T.True(b.Usable("B2") && b.Usable("B5"), "released results are this engine's own");
        T.Same(b.W.Holds().Count(), 0, "nothing on hold");

        // A hold that was saved with the file comes back as a hold, without being looked at again.
        var c = new Book();
        c.W.BeginLoad();
        c.Set("A1", 1);
        c.Saved("B1", "=A1+1", Value.Num(50), held: true);
        c.W.EndLoad();
        T.Same(c.W.VerifySaved().Count, 0, "a saved hold is not a new difference");
        c.Set("A1", 2);
        c.Calc();
        c.Number("B1", 50);
        T.True(c.State("B1").Held && !c.Usable("B1"), "the saved hold survives reopening and an edit");
        c.W.ReleaseHolds();
        c.Number("B1", 3);

        // The owner's switch: off by default, a result from an unchecked function stays for viewing only even when it
        // agrees with the file; on, agreement counts.
        foreach (bool counts in new[] { false, true })
        {
            var d = new Book();
            d.W.AgreementCountsAsChecked = counts;
            d.W.BeginLoad();
            d.Set("A1", 1234.5);
            d.Saved("B1", """=LEN(TEXT(A1,"0.00"))""", Value.Num(7));
            d.W.EndLoad();
            T.Same(d.W.VerifySaved().Count, 0, "agrees");
            T.Same(d.Usable("B1"), counts, "agreement of an unchecked function counts only when the owner says so");
        }
    }

    static void FileShapes()
    {
        // An array without room, and what reads it, as Excel saved them. (Excel writes #SPILL! into the cell as #VALUE!
        // and records the real error apart; the workbook reader hands the real one over, so here it is #SPILL!.)
        var b = new Book();
        b.W.BeginLoad();
        b.Set("A1", 3);
        b.Saved("D3", "=SEQUENCE(A1,2,1,1)", Value.Err(ErrorCode.Spill));
        b.Set("E4", "in the way");
        b.Saved("B1", "=SUM(D3#)", Value.Err(ErrorCode.Spill));
        b.Saved("H3", "=FILTER(D3#,MOD(INDEX(D3#,0,1),2)=1,\"empty\")", Value.Err(ErrorCode.Spill));
        b.Saved("G1", "=A1+\"x\"", Value.Err(ErrorCode.Value));
        // A plain #VALUE! is never taken for #SPILL!: these two are differences.
        b.Saved("K3", "=SEQUENCE(A1,2,1,1)", Value.Err(ErrorCode.Value));
        b.Set("L4", "in the way");
        b.Saved("G2", "=SUM(D3#)", Value.Err(ErrorCode.Value));
        b.W.EndLoad();
        var differences = b.W.VerifySaved();
        T.Same(differences.Count, 2, "differences: the two plain #VALUE! where #SPILL! is worked out");
        T.True(differences.Any(d => d.Row == 2 && d.Col == 10) && differences.Any(d => d.Row == 1 && d.Col == 6), "they are K3 and G2");
        b.Error("D3", ErrorCode.Spill, "the array without room");
        b.Error("B1", ErrorCode.Spill, "what reads it");
        b.Error("H3", ErrorCode.Spill, "and so through a second formula");
        T.True(!b.State("D3").Held && !b.State("B1").Held && !b.State("H3").Held, "none of them is on hold");
        T.True(b.State("D3").Preview && b.State("B1").Preview && b.State("H3").Preview, "an array without room and what reads it are for viewing only");
        b.Error("G1", ErrorCode.Value, "a real #VALUE! stays #VALUE!");
        T.True(!b.State("G1").Held, "and agrees");
        b.Error("K3", ErrorCode.Value, "the file's #VALUE! is kept");
        T.True(b.State("K3").Held && b.State("G2").Held, "on hold");
        T.Same(b.W.Holds().Count(), 2, "two cells on hold");
        // Room is made: the array fills its cells and what reads it follows.
        b.Clear("E4");
        b.Calc();
        b.Number("D3", 1); b.Number("E5", 6); b.Number("B1", 21); b.Number("H3", 1); b.Number("I4", 4);
        T.True(b.Usable("B1") && b.Usable("E5"), "worked out here by checked means");

        // StatsDirect saves no value for a result on hold. The hold comes back, on the result worked out here; the
        // result follows its inputs, and stays out of an analysis until the hold is taken off.
        var c = new Book();
        c.W.BeginLoad();
        c.Set("A1", 2).Set("A2", 5);
        c.S.LoadFormula(0, 1, "=A1+A2", default, hasSaved: false, held: true);
        c.S.LoadFormula(1, 1, "=B1*10", default, hasSaved: false);
        c.S.LoadFormula(0, 3, "=SEQUENCE(A1)*A2", default, hasSaved: false, held: true);
        c.Saved("F1", "=A1+A2", Value.Num(7));
        c.W.EndLoad();
        c.Calc();
        T.Same(c.W.VerifySaved().Count, 0, "a hold that was saved is not a new difference");
        c.Number("B1", 7, "the result on hold is worked out");
        T.True(c.State("B1").Held && !c.Usable("B1") && !c.State("B1").FromFile, "and is on hold");
        c.Number("B2", 70);
        T.True(c.State("B2").Preview && !c.State("B2").Held && !c.Usable("B2"), "what reads it is for viewing only");
        c.Number("D1", 5); c.Number("D2", 10);
        T.True(c.State("D1").Held && c.State("D2").Spilled && c.State("D2").Preview && !c.State("D2").Held && !c.Usable("D2"),
            "an array formula on hold fills its cells, for viewing only");
        T.True(c.Usable("F1"), "a result that is not on hold is not touched by any of this");
        T.Same(c.W.Holds().Count(), 2, "two cells on hold, for a save to mark again");
        c.Set("A2", 6);
        c.Calc();
        c.Number("B1", 8, "the result on hold follows its inputs"); c.Number("B2", 80); c.Number("D2", 12);
        T.True(c.State("B1").Held && c.State("D1").Held && !c.Usable("B2") && !c.Usable("D2"), "and the holds stay");
        c.Set("A1", 3);
        c.Calc();
        c.Number("D3", 18, "the array on hold grows with its input");
        T.True(c.State("D1").Held && c.State("D3").Preview, "still on hold");
        T.Same(c.W.Holds().Count(), 2, "still two cells on hold");
        c.W.ReleaseHolds();
        c.Number("B1", 9); c.Number("B2", 90); c.Number("D3", 18);
        T.True(c.Usable("B1") && c.Usable("B2") && c.Usable("D1") && c.Usable("D3"), "with the holds taken off, the results are this engine's own");
        T.Same(c.W.Holds().Count(), 0, "nothing on hold");
    }

    static void SavedArrays()
    {
        // A file names the cells each of its array formulas filled. Where it names none, the formula filled its own
        // cell: an array worked out here is a difference, and the cells below are not the formula's, equal or not.
        var n = new Book();
        n.W.BeginLoad();
        n.Saved("A1", "=SEQUENCE(3)", Value.Num(1));
        n.Set("A2", 2).Set("A3", 3);
        n.Saved("C1", "=SEQUENCE(1)", Value.Num(1));
        n.Set("C2", 2);
        n.F("E1", "=A3+C2");
        n.W.EndLoad();
        var unnamed = n.W.VerifySaved();
        T.Same(unnamed.Count, 1, "an array where the file names one cell");
        T.True(unnamed[0].Col == 0 && unnamed[0].Row == 0 && unnamed[0].AtRow == 1 && unnamed[0].Saved.Number == 2 && unnamed[0].Local.Number == 2,
               "reported at the first cell the array would fill, with what the file has there");
        T.True(n.State("A1").Held && !n.State("A2").Spilled && n.Usable("A2") && n.Usable("A3"), "the cells below stay typed data");
        T.True(n.Usable("C1") && n.Usable("C2"), "a result of one value agrees");
        n.Calc();
        n.Number("E1", 5); T.True(n.Usable("E1"), "what reads the typed cells is usable");

        // Cells that came with no such ranges at all (Workbook.InfersSavedArrays): the cells below and beside that hold
        // what the formula gives are taken to be its own.
        var b = new Book();
        b.W.InfersSavedArrays = true;
        b.W.BeginLoad();
        b.Saved("A1", "=SEQUENCE(3)", Value.Num(1));
        b.Set("A2", 2).Set("A3", 3);
        b.Saved("C1", "=SEQUENCE(3)", Value.Num(1));
        b.Set("C2", 2).Set("C3", 99);
        b.Set("E1", 4);
        b.Saved("F1", "=SEQUENCE(E1)", Value.Num(1));
        b.Set("F2", 2).Set("F3", 3).Set("F4", 4);
        b.S.LoadSpill(0, 5, 4, 1);          // the file says which cells the array fills
        b.W.EndLoad();
        var differences = b.W.VerifySaved();
        T.Same(differences.Count, 1, "differences");
        T.True(differences[0].Col == 2 && differences[0].Row == 0 && differences[0].AtRow == 2 && differences[0].Saved.Number == 99 && differences[0].Local.Number == 3,
               "the array whose third cell is not what the formula gives: reported at C3, 99 saved and 3 here");
        T.True(b.State("A2").Spilled && b.Usable("A1") && b.Usable("A2") && b.Usable("A3"), "a saved array that agrees is taken as the formula's own");
        T.True(b.State("C1").Held && b.V("C3").Number == 99, "a saved array that differs is held as the file had it");
        T.True(b.State("F3").Spilled && b.Usable("F4"), "an array the file marked is confirmed");
        b.F("H1", "=SUM(A1#)+SUM(F1#)");
        b.Calc();
        b.Number("H1", 16);

        // An array that had no room when the file was saved: the same here, and it fills its cells once there is room.
        var c = new Book();
        c.W.BeginLoad();
        c.Saved("A1", "=SEQUENCE(3)", Value.Err(ErrorCode.Spill));
        c.Set("A3", 50);
        c.Saved("C1", "=SEQUENCE(2)", Value.Err(ErrorCode.Spill));          // the file says no room, but there is room here
        c.Saved("E1", "=A1:A3*1", Value.Err(ErrorCode.Spill));
        c.Set("E2", "in the way");
        c.W.EndLoad();
        var found = c.W.VerifySaved();
        T.Same(found.Count, 1, "differences among the arrays without room");
        T.True(found[0].Col == 2 && found[0].Saved.Error == ErrorCode.Spill && found[0].Local.Number == 1, "the array that has room here after all");
        c.Error("A1", ErrorCode.Spill);
        T.True(c.State("A1").FromFile && c.State("A1").Preview && !c.State("A1").Held, "an array without room agrees with the file, and is no result to use");
        c.Clear("A3");
        c.Calc();
        c.Number("A1", 1); c.Number("A3", 3); c.Error("E1", ErrorCode.Spill, "still no room for the second array");
        c.Clear("E2");
        c.Calc();
        c.Number("E1", 1); c.Number("E3", 3);

        // The same without the check: an array that had no room fills its cells when room is made.
        var d = new Book();
        d.W.BeginLoad();
        d.Saved("B2", "=SEQUENCE(2,2)", Value.Err(ErrorCode.Spill));
        d.Set("C3", 5);
        d.W.EndLoad();
        T.Same(d.Calc(), 0, "nothing worked out at opening");
        d.Clear("C3");
        d.Calc();
        d.Number("B2", 1); d.Number("C3", 4);
        b.Set("E1", 2);
        b.Calc();
        b.Number("F2", 2); b.Empty("F3"); b.Empty("F4"); b.Number("H1", 9);

        // Something entered into a range whose results are on hold, as when a workbook is recovered in which it was typed after a release:
        // the formula keeps the file's result of its own cell, and gives up the others.
        var e = new Book();
        e.W.BeginLoad();
        e.Set("E1", 3);
        e.Saved("F1", "=SEQUENCE(E1)", Value.Num(901));
        e.Set("F2", 902).Set("F3", 903);
        e.S.LoadSpill(0, 5, 3, 1);
        e.W.EndLoad();
        e.W.VerifySaved();
        e.F("H1", "=SUM(F2:F3)");
        e.Set("F2", 77);
        e.Calc();
        T.True(e.State("F1").Held && e.V("F1").Number == 901 && e.S.GetSpillSize(0, 5) == null, "on hold still, with the file's result of its own cell");
        e.Number("F2", 77); e.Empty("F3"); e.Number("H1", 77);
        T.True(e.Usable("F2") && e.Usable("H1"), "what was entered is for use, and what reads it");
        e.W.ReleaseHolds();
        e.Error("F1", ErrorCode.Spill, "released, it has no room");
        e.Clear("F2");
        e.Calc();
        e.Number("F1", 1); e.Number("F3", 3); e.Number("H1", 5);
        T.True(e.Usable("H1"), "and has when the value is gone");
    }

    static void ViewingOnly()
    {
        var b = new Book();
        b.Set("A1", 4);
        b.F("B1", "=NOSUCH(A1)").F("B2", "=IFERROR(B1,7)").F("B3", "=A1*2").F("B4", "=B2+B3").F("B5", "=IFERROR(NOSUCH(A1),7)");
        b.F("B6", """=LEN(TEXT(A1,"0.00"))""").F("B7", "=1/0").F("B8", "=SUM(B2:B3)").F("B9", "=COUNT(B1:B3)");
        b.Calc();
        b.Error("B1", ErrorCode.Unsupported);
        // What leans on something not calculated is not calculated either, however it is wrapped: there is no value to
        // work with, and IFERROR's 7 would be a number made up here.
        b.Error("B2", ErrorCode.Unsupported);
        T.True(!b.Usable("B1") && !b.Usable("B2"), "never usable");
        T.True(b.Usable("B3"), "an ordinary result may enter an analysis");
        b.Error("B4", ErrorCode.Unsupported); b.Error("B8", ErrorCode.Unsupported); b.Error("B9", ErrorCode.Unsupported);
        T.True(!b.Usable("B4") && !b.Usable("B8") && !b.Usable("B9"), "what reads a result that was not calculated is not calculated");
        b.Error("B5", ErrorCode.Unsupported);
        T.True(!b.Usable("B5"), "the same inside one formula");
        b.Number("B6", 4);
        T.True(!b.Usable("B6") && b.State("B6").Preview, "a function that is not on the checked list");
        T.True(!b.Usable("B7"), "an error is never usable");

        // When the cause goes, so does the mark.
        b.F("B1", "=A1+1");
        b.Calc();
        b.Number("B1", 5); b.Number("B2", 5); b.Number("B4", 13);
        T.True(b.Usable("B1") && b.Usable("B2") && b.Usable("B4") && b.Usable("B8") && b.Usable("B9"), "cleared");
    }

    static void KeptAnswers()
    {
        var b = new Book();
        const int rows = 5000;
        var a = new double[rows];
        uint seed = 12345;
        for (int r = 0; r < rows; r++)
        {
            seed = seed * 1103515245u + 12345u;
            a[r] = (seed >> 8) % 100000 / 10.0;
            b.S.SetNumber(r, 0, a[r]);
            int n = r + 1;
            b.S.SetFormula(r, 1, $"=(A{n}-AVERAGE(A$1:A$5000))/STDEV.S(A$1:A$5000)");
            b.S.SetFormula(r, 2, $"=RANK(A{n},A$1:A$5000)");
            b.S.SetFormula(r, 3, $"=COUNTIF(A$1:A$5000,\">\"&A{n})");
            b.S.SetFormula(r, 4, $"=A{n}/SUM(A$1:A$5000)");
            b.S.SetFormula(r, 5, $"=MATCH(A{n},A$1:A$5000,0)");
            b.S.SetFormula(r, 6, $"=PERCENTILE(A$1:A$5000,{((n % 100) / 100.0).ToString("0.00", CultureInfo.InvariantCulture)})+MEDIAN(A:A)");
        }
        T.Same(b.Calc(), rows * 6, "cells worked out");
        Compare();

        a[0] = 99999.5; b.S.SetNumber(0, 0, a[0]);
        T.Same(b.Calc(), rows * 6, "one input that every row reads");
        Compare();

        a[2500] = -3; b.S.SetNumber(2500, 0, a[2500]);
        b.Calc();
        Compare();

        void Compare()
        {
            double sum = 0;
            foreach (double v in a) sum += v;
            double mean = sum / rows, squares = 0;
            foreach (double v in a) squares += (v - mean) * (v - mean);
            double sd = Math.Sqrt(squares / (rows - 1));
            var sorted = (double[])a.Clone();
            Array.Sort(sorted);
            double median = (sorted[rows / 2 - 1] + sorted[rows / 2]) / 2;
            var first = new Dictionary<double, int>();
            for (int r = rows - 1; r >= 0; r--) first[a[r]] = r + 1;
            for (int r = 0; r < rows; r += 37)
            {
                int greater = 0;
                foreach (double v in a) if (v > a[r]) greater++;
                T.Near(b.S.GetNumber(r, 1), (a[r] - mean) / sd, 1e-11, $"z in row {r + 1}");
                T.Same(b.S.GetNumber(r, 2), greater + 1.0, $"rank in row {r + 1}");
                T.Same(b.S.GetNumber(r, 3), (double)greater, $"count of larger values in row {r + 1}");
                T.Near(b.S.GetNumber(r, 4), a[r] / sum, 1e-12, $"share in row {r + 1}");
                T.Same(b.S.GetNumber(r, 5), (double)first[a[r]], $"first place in row {r + 1}");
                double k = (r + 1) % 100 / 100.0, place = k * (rows - 1);
                int below = (int)Math.Floor(place);
                double percentile = below + 1 < rows ? sorted[below] + (place - below) * (sorted[below + 1] - sorted[below]) : sorted[below];
                T.Near(b.S.GetNumber(r, 6), percentile + median, 1e-12, $"percentile in row {r + 1}");
            }
        }
    }

    static void Names()
    {
        var b = new Book();
        b.Set("A1", 1).Set("A2", 2).Set("A3", 3).Set("B1", 0.2);
        b.W.DefineName("Rate", "Sheet1!$B$1");
        b.W.DefineName("Weights", "=Sheet1!$A$1:$A$3");
        b.W.DefineName("Total", "SUM(Weights)");
        b.F("C1", "=100*Rate").F("C2", "=SUM(Weights)").F("C3", "=Total*rate").F("C4", "=AVERAGE(weights)+Unknown");
        b.Calc();
        b.Number("C1", 20); b.Number("C2", 6); b.Number("C3", 6 * 0.2); b.Error("C4", ErrorCode.Name);
        b.Set("B1", 0.5).Set("A3", 30);
        T.Same(b.Calc(), 4, "a change to what a name refers to reaches the formulas that use the name");
        b.Number("C1", 50); b.Number("C2", 33); b.Number("C3", 16.5);
    }

    static void NumbersAsText()
    {
        var b = new Book();
        b.IsText("""=1/3&"" """.Trim(), "0.333333333333333");
        b.IsText("""=2/3&"" """.Trim(), "0.666666666666667");
        b.IsText("""=0.1+0.2&"" """.Trim(), "0.3");
        b.IsText("""=1234.5&"" """.Trim(), "1234.5");
        b.IsText("""=-0.000001234&"" """.Trim(), "-0.000001234");
        // In plain digits where those take twenty characters at most, the sign aside; otherwise with an exponent.
        b.IsText("""=1E+20&"" """.Trim(), "1E+20");
        b.IsText("""=1E+19&"" """.Trim(), "10000000000000000000");
        b.IsText("""=1E-10&"" """.Trim(), "0.0000000001");
        b.IsText("""=100000000000000&"" """.Trim(), "100000000000000");
        b.IsText("""=1E+15&"" """.Trim(), "1000000000000000");
        b.IsText("""=2^52&"" """.Trim(), "4503599627370500");
        b.IsText("""=1/7*1E+10&"" """.Trim(), "1428571428.57143");
        b.IsText("""=1/7*1E-5&"" """.Trim(), "1.42857142857143E-06");
        b.IsText("""=-1/7*1E-5&"" """.Trim(), "-1.42857142857143E-06");
        b.IsText("""=1E+21&"" """.Trim(), "1E+21");
        // A number written into a formula keeps its first fifteen figures; the rest are zeros.
        b.IsText("""=123456789012345678&"" """.Trim(), "123456789012345000");
        b.IsNumber("=0.30000000000000004", 0.3);
        b.IsNumber("=123456789012345678-123456789012345000", 0);
        b.IsNumber("=1.99999999999999999", 1.99999999999999);
        b.IsText("""=TRUE&"" """.Trim(), "TRUE");
        b.IsText("""=100&"%" """.Trim(), "100%");
        b.IsNumber("""="1e3"*1""", 1000);
        b.IsNumber("""=" 12.5 "+0""", 12.5);
        b.IsNumber("""="45%"*2""", 0.9);
        // Text that only a region's rules could make a number is never guessed at: not calculated, for viewing only.
        b.IsError("""="1,5"+0""", ErrorCode.Unsupported);
        b.IsError("""="$5"+1""", ErrorCode.Unsupported);
        b.IsError("""="12:00"+0""", ErrorCode.Unsupported);
        b.IsError("""=-"3 apples" """.Trim(), ErrorCode.Unsupported);
        b.IsError("""="abc"+0""", ErrorCode.Value);
        b.Set("A1", "1,234").F("B1", "=A1*2").F("C1", "=B1+1").F("D1", "=SUM(A1:A1)");
        b.Calc();
        T.True(b.State("B1").Preview && !b.Usable("B1"), "what is made of such text is for viewing only");
        T.True(b.State("C1").Preview && !b.Usable("C1"), "and so is what reads it");
        b.Number("D1", 0);                                   // in a range, text is not counted, as ever
    }

    /// <summary>
    /// What Excel makes of these texts in a cell where a formula wants a number: its own answers (Excel for Mac, region
    /// United Kingdom, 29 December 2026), null for #VALUE!. A date in the one form that every region reads alike is that
    /// date here too, and a text that is no number in any region is an error of its own cell. What only some region reads
    /// is not calculated.
    /// </summary>
    static void TextsReadAsNumbers()
    {
        (string Text, double? Excel)[] read =
        [
            ("2026-12-29", 46385), ("2026-12-29 10:30", 46385.4375), ("2026-12-29 10:30:15", 46385.437673611108), ("2026-12-29 23:59:59", 46385.999988425923),
            ("1900-01-01", 1), ("1900-02-28", 59), ("1900-02-29", 60), ("1900-03-01", 61), ("1960-02-29", 21975), ("9999-12-31", 2958465),
            ("2026-02-30", null), ("2026-00-10", null), ("2026-13-01", null), ("1899-12-31", null), ("2026-12-29T10:30", null), ("2026-12-29x", null),
            ("<0.1", null), (">5", null), ("5 kg", null), ("5 mg", null), ("=C2+1", null), ("a=1", null), ("120/80", null), ("10^5", null), ("~5", null),
            ("12.5*", null), ("12.5 H", null), ("5?", null), ("A12", null), ("#1", null), ("1_000", null), ("5!", null), ("0.5 (H)", null),
        ];
        // The first of these are numbers by the region this Excel had, or with a space where a formula and VALUE differ; the
        // others are none there, and are where they are money or a sign may stand behind.
        string[] left = ["2026-12-29 24:00", " 2026-12-29 ", "2026-12-29 9:05", "2026-1-5", "2026/12/29", "25/12/1979", "1:40", "5-6", "£5",
            "$5", "5 kr", "R 5", "R$ 5", "3+", "3-", "Week 1", "12 weeks"];
        var b = new Book();
        for (int i = 0; i < read.Length + left.Length; i++) b.S.SetText(i, 0, i < read.Length ? read[i].Text : left[i - read.Length]);
        for (int i = 0; i < read.Length; i++)
        {
            string cell = "A" + (i + 1);
            foreach (string formula in (string[])[$"={cell}*1", $"=-{cell}*-1", $"=VALUE({cell})", $"=DAYS({cell},0)"])
                if (formula.StartsWith("=DAYS", StringComparison.Ordinal) && read[i].Excel is { } day) b.IsNumber(formula, Math.Floor(day));
                else if (read[i].Excel is { } number) b.IsNumber(formula, number);
                else b.IsError(formula, ErrorCode.Value);
        }
        for (int i = 0; i < left.Length; i++) b.IsError($"=A{read.Length + i + 1}*1", ErrorCode.Unsupported);
        // In a range such a text is text, as every other.
        b.IsNumber("=SUM(A1:A10)", 0); b.IsNumber("=COUNT(A1:A10)", 0); b.IsNumber("=MAX(A1:A10)", 0); b.IsNumber("=SUM(--A1:A3)", 46385 + 46385.4375 + 46385.437673611108);
        b.IsNumber("=YEAR(A9)", 1960); b.IsText("=TEXT(A2,\"0.0\")", "46385.4"); b.IsNumber("=DATEDIF(A9,A1,\"y\")", 66); b.IsNumber("=IF(A1>50000,1,0)", 1);
        // One such text in a column is an error of its own row.
        b.IsNumber("=SUM(IFERROR(A17:A18*1,-1))", -2); b.IsNumber("=IFERROR(A17*1,-1)", -1);
    }

    /// <summary>The fifteen significant figures of a number above 0, halves up, by exact arithmetic alone.</summary>
    static (System.Numerics.BigInteger Figures, int Exponent) ExactFifteen(double a)
    {
        long bits = BitConverter.DoubleToInt64Bits(a);
        int binary = (int)((bits >> 52) & 0x7FF);
        System.Numerics.BigInteger mantissa = bits & 0xFFFFFFFFFFFFFL;
        if (binary == 0) binary = 1; else mantissa |= System.Numerics.BigInteger.One << 52;
        binary -= 1075;
        // a = mantissa * 2^binary = top / bottom
        System.Numerics.BigInteger top = mantissa, bottom = 1;
        if (binary >= 0) top <<= binary; else bottom <<= -binary;
        int exponent = (int)Math.Floor(Math.Log10(a));
        for (int step = 0; step < 3; step++)
        {
            // figures = round half up (a / 10^(exponent - 14))
            System.Numerics.BigInteger n = top, d = bottom;
            int power = exponent - 14;
            if (power >= 0) d *= System.Numerics.BigInteger.Pow(10, power); else n *= System.Numerics.BigInteger.Pow(10, -power);
            var figures = (2 * n + d) / (2 * d);
            if (figures >= System.Numerics.BigInteger.Pow(10, 15)) { exponent++; continue; }
            if (figures < System.Numerics.BigInteger.Pow(10, 14)) { exponent--; continue; }
            return (figures, exponent);
        }
        throw new Failed($"no fifteen figures for {a:R}");
    }

    static void FifteenFigures()
    {
        int checkedNumbers = 0, ties = 0;
        void Check(double x)
        {
            if (x == 0 || !double.IsFinite(x)) return;
            double a = Math.Abs(x);
            var (figures, exponent) = ExactFifteen(a);
            string text = figures.ToString() + "E" + (exponent - 14).ToString(CultureInfo.InvariantCulture);
            double expected = double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (x < 0) expected = -expected;
            double actual = Value.To15(x);
            checkedNumbers++;
            if (actual != expected) throw new Failed($"To15({x:R}) gave {actual:R}; exact arithmetic gives {expected:R}");
        }

        // Any double at all.
        var rnd = new Random(1227);
        for (int i = 0; i < 200000; i++)
        {
            double x = BitConverter.Int64BitsToDouble(rnd.NextInt64());
            if (double.IsFinite(x) && Math.Abs(x) >= 2.3e-308) Check(x);
        }
        // Everyday sizes, and the results of everyday arithmetic.
        for (int i = 0; i < 200000; i++)
        {
            double x = (rnd.NextDouble() - 0.5) * Math.Pow(10, rnd.Next(-12, 18));
            Check(x); Check(Math.Round(x, 2)); Check(x / 3); Check(0.1 * rnd.Next(1, 1000) + 0.2);
        }
        // On and beside the half-way point between two fifteen-figure numbers. Sixteen figures that end in 5 are a
        // double exactly when the number is a multiple of a power of two small enough: m / 2^k with few digits.
        for (int k = 1; k <= 40; k++)
            for (int i = 0; i < 2000; i++)
            {
                double x = rnd.NextInt64(1, 1L << 50) / Math.Pow(2, k);
                var (figures, exponent) = ExactFifteen(x);
                // Is x exactly half way? Then its sixteen figures end in 5 and it has no more.
                string r = x.ToString("E16", CultureInfo.InvariantCulture);
                if (r[16] == '5' && r[17] == '0') ties++;
                Check(x); Check(Math.BitIncrement(x)); Check(Math.BitDecrement(x)); Check(-x);
            }
        // Built half-way points: fifteen figures and a 5, as near as a double comes, and its neighbours.
        for (int i = 0; i < 100000; i++)
        {
            long figures = rnd.NextInt64(100000000000000, 1000000000000000);
            double x = double.Parse(figures.ToString(CultureInfo.InvariantCulture) + "5E" + rnd.Next(-30, 10).ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
            Check(x); Check(Math.BitIncrement(x)); Check(Math.BitDecrement(x));
        }
        T.True(checkedNumbers > 1000000, $"numbers checked ({checkedNumbers})");
        T.True(ties > 100, $"exact half-way points among them ({ties})");
        // Known cases.
        T.Same(Value.To15(0.1 + 0.2), 0.3, "0.1+0.2");
        T.Same(Value.To15(1 + 1.0 / 32768), 1.00003051757813, "1+1/32768 is half way: up");
        T.Same(Value.To15(-(1 + 1.0 / 32768)), -1.00003051757813, "and away from zero below it");
        T.Same(Value.To15(74.5), 74.5, "a count of hundredths");
        T.Same(Value.To15(123456789012345678.0), 123456789012346000.0, "past fifteen whole figures");
        T.Same(Value.To15(9.999999999999999e22), 1e23, "a carry into a new figure");
    }

    /// <summary>
    /// Excel takes spaces off the ends of text before it reads a number, and nothing else. Text with a tab, a line
    /// break or a no-break space at an end is #VALUE! in arithmetic there. Here it is not calculated (it holds a digit,
    /// and a no-break space stands between thousands in some regions); it must never be read as the number.
    /// </summary>
    static void SpacesAtTheEnds()
    {
        var b = new Book();
        b.Set("A1", " 12 ").Set("A2", "\u00a012").Set("A3", "12\u00a0").Set("A4", "\t12").Set("A5", "12\n").Set("A6", "\r12").Set("A7", "\u200312").Set("A8", " 45 % ").Set("A9", "45\u00a0%");
        b.Set("A10", "\u00a0x");
        for (int r = 1; r <= 10; r++) b.F("B" + r, "=A" + r + "+0");
        b.F("C1", "=VALUE(A1)").F("C2", "=VALUE(A2)").F("C3", "=SUM(\"\t12\",1)").F("C4", "=SUM(\" 12\",1)").F("C5", "=A2=12").F("C6", "=COUNTIF(A1:A9,12)").F("C7", "=IMREAL(A4)");
        b.F("C8", "=IMREAL(\" 3+4i \")").F("C9", "=A10+0").F("C10", "=N(A2)");
        b.Calc();
        b.Number("B1", 12, "spaces at the ends are taken off");
        T.True(b.Usable("B1"), "and the result is usable");
        for (int r = 2; r <= 7; r++)
        {
            b.Error("B" + r, ErrorCode.Unsupported, $"row {r}: other white space at an end is not taken off");
            T.True(!b.Usable("B" + r), $"row {r}: and nothing usable comes of it");
        }
        b.Number("B8", 0.45, "spaces round a percent sign");
        b.Error("B9", ErrorCode.Unsupported, "a no-break space before a percent sign");
        b.Number("C1", 12, "VALUE with spaces");
        b.Error("C2", ErrorCode.Unsupported, "VALUE with a no-break space");
        b.Error("C3", ErrorCode.Unsupported, "a tab before a number given to SUM");
        b.Number("C4", 13, "a space before a number given to SUM");
        b.Logical("C5", false, "text is not equal to a number, whatever it holds");
        b.Error("C7", ErrorCode.Unsupported, "a complex number with a tab before it");
        b.Number("C8", 3, "a complex number with spaces round it");
        b.Error("C9", ErrorCode.Value, "a no-break space and a word: no number anywhere");
        b.Number("C10", 0, "N of text is 0");
    }

    static void RegionTests()
    {
        var b = new Book();
        // Excel reads the text of a test, and for equality the text of the cells, as numbers, dates and times by the rules
        // of the user's region. The engine does not guess: where that reading could change the answer it does not calculate.
        // Text against the same text is equal everywhere, and no region makes one date of two age bands: they are counted.
        b.Set("A1", "12-14").Set("A2", "12-14").Set("A3", "15-17").Set("A4", "18+");
        b.F("C1", """=COUNTIF(A1:A4,"12-14")""").F("C2", """=COUNTIF(A1:A4,"<>12-14")""").F("C3", """=COUNTIFS(A1:A4,"12-14",A1:A4,"<>18+")""");
        // In order, text with a digit may be a date or a number to Excel: every answer would change.
        b.F("C4", """=COUNTIF(A1:A4,">1/3/2024")""").F("C5", """=SUMIF(A1:A4,"<1 March 2024",A1:A4)""").F("C6", """=COUNTIFS(A1:A4,">=12-14")""")
         .F("C7", """=IF(COUNTIF(A1:A4,">1/3/2024")>0,1,2)""").F("C8", """=COUNTIF(A1:A4,">b")""");
        // The same text against a range with numbers in it: only a number that is one of the dates it might be is in doubt
        // (14 December of a year from 2000 on, 12 October, the first of December 2014 or of October 2012).
        b.Set("B1", 45000).Set("B2", "12-14").Set("B3", 3).Set("B4", "x").Set("B5", 46370);
        b.F("D1", """=COUNTIF(B1:B4,"12-14")""").F("D2", "=COUNTIF(B1:B5,3)").F("D3", """=SUMIF(B1:B4,"12-14",B1:B4)""")
         .F("D4", """=COUNTIF(B1:B4,"x")""").F("D5", """=COUNTIFS(B1:B4,"12-14",A1:A4,"18+")""").F("D6", """=COUNTIFS(B1:B4,"12-14",A1:A4,"12-14")""")
         .F("D7", """=COUNTIF(B1:B5,"12-14")""").F("D8", """=SUMIF(B1:B5,"12-14",B1:B5)""").F("D9", "=COUNTIF(B1:B5,41974)").F("D10", "=COUNTIF(B1:B5,46370)");
        // Dates: 3 January 2024 is 45294 and 1 March 2024 is 45352; "1/3/2024" is one in some regions and the other elsewhere.
        b.Set("H1", 45294).Set("H2", 45352).Set("H3", 45353).Set("H4", "01/03/2024");
        b.F("I1", """=COUNTIF(H1:H3,"1/3/2024")""").F("I2", """=COUNTIF(H3,"1/3/2024")""").F("I3", """=COUNTIF(H4,"1/3/2024")""").F("I4", "=COUNTIF(H4,45352)")
         .F("I5", "=COUNTIF(H4,5)").F("I6", """=COUNTIF(H1:H3,"3 January 2024")""").F("I7", """=COUNTIF(H2:H3,"3 January 2024")""").F("I8", """=COUNTIF(H4,"01/03/2024")""")
         .F("I9", """=COUNTIF(H1:H3,"<>1/3/2024")""").F("I10", """=COUNTIF(H3:H4,"<>01/03/2024")""").F("I11", """=SUMIFS(H1:H3,H1:H3,"1/3/2024")""")
         .F("I12", """=COUNTIF(H3,"<>1/3/2024")""");
        // Times of day: 6:30 is 6.5/24.
        b.Set("J1", "6:30").Set("J2", "7:45").Set("J3", "06:30").Set("J4", 6.5 / 24);
        b.F("K1", """=COUNTIF(J1:J2,"6:30")""").F("K2", """=COUNTIF(J1:J3,"6:30")""").F("K3", """=COUNTIF(J4,"6:30")""").F("K4", "=COUNTIF(J1:J2,0.5)")
         .F("K5", "=COUNTIF(J1,6.5/24)").F("K6", """=COUNTIF(J1:J2,"6:30 PM")""").F("K7", """=COUNTIF(J2:J3,"6:30 am")""");
        // A number against text that only a region's rules read as that number, and such text against numbers.
        b.Set("E1", "1,234").Set("E2", 1234).Set("E3", "1234").Set("E4", "abc").Set("E5", "$7").Set("E6", "(8)").Set("E7", 1.234);
        b.F("F1", "=COUNTIF(E1:E7,1234)").F("F2", "=COUNTIF(E2:E7,1234)").F("F3", """=COUNTIF(E1:E7,">1000")""").F("F4", """=COUNTIF(E1:E7,"<>1234")""")
         .F("F5", "=SUMIF(E1:E7,1234,E1:E7)").F("F6", "=SUMIF(E2:E7,1234,E2:E7)").F("F7", "=COUNTIF(E1:E7,5)").F("F8", "=COUNTIF(E1:E7,7)")
         .F("F9", "=COUNTIF(E1:E7,-8)").F("F10", "=COUNTIF(E1:E6,1.234)").F("F11", """=COUNTIF(E4:E6,"1,234")""").F("F12", """=COUNTIF(E2:E4,"1,234")""")
         .F("F13", """=COUNTIF(E7,"1,234")""").F("F14", """=COUNTIF(E1,"1,234")""");
        b.Calc();
        b.Number("C1", 2); b.Number("C3", 2); b.Number("C8", 0);
        // "<>12-14" passes the cells that hold that text where it is a date (a test against a number lets all text through), and not elsewhere.
        foreach (string cell in new[] { "C2", "C4", "C5", "C6", "C7", "D7", "D8", "D9", "D10", "F1", "F5", "F8", "F9", "F10", "F12", "F13", "I1", "I3", "I4", "I6", "I9", "I10", "I11", "K2", "K3", "K5", "K7" })
        {
            b.Error(cell, ErrorCode.Unsupported, cell);
            T.True(b.State(cell).Preview && !b.Usable(cell), cell + " is for viewing only");
        }
        b.Number("D1", 1, "neither number there is a date that 12-14 might be"); b.Number("D3", 0); b.Number("D6", 1);
        b.Number("D2", 1, "12-14 is 3 nowhere"); b.Number("D4", 1);
        b.Number("D5", 0, "no row passes both tests anywhere");
        b.Number("F2", 2, "text that reads as the number passes"); b.Number("F3", 1, "in order, only numbers pass"); b.Number("F4", 6, "all text passes <>, and the other number");
        b.Number("F6", 1234); b.Number("F7", 0, "no reading of any text there is 5");
        b.Number("F11", 0, "no number there that the text might be"); b.Number("F14", 1, "text against the same text");
        b.Number("I2", 0, "2 March 2024 is neither date"); b.Number("I5", 0, "a date in 2024 is not 5"); b.Number("I7", 0, "neither is a third of the month in 2024");
        b.Number("I8", 1, "the same text"); b.Number("I12", 1, "a number that the text is nowhere");
        b.Number("K1", 1, "7:45 is another time everywhere"); b.Number("K4", 0, "neither time is noon"); b.Number("K6", 0, "half past six in the evening is neither");
        foreach (string cell in new[] { "C1", "C3", "C8", "D1", "D2", "D3", "D4", "D5", "D6", "F2", "F3", "F4", "F6", "F7", "F11", "F14", "I2", "I5", "I7", "I8", "I12", "K1", "K4", "K6" })
            T.True(b.Usable(cell), cell + " may be used");

        // What text might be, piece by piece.
        static bool Might(string text, double x) => RegionText.Read(text) is { } r && r.MightBe(x);
        static bool Same(string one, string other) => RegionText.Read(one) is { } a && RegionText.Read(other) is { } c && RegionText.MightBeSame(a, c);
        foreach (string none in new[] { "apple", "A12", "B2", "ID7", "HbA1c", "v1.2", "1st", "Q1 2024", "Week 1 score", "555-1234", "12-14-16-18", "2024-25", "2023/24", "5 mg", "#12", "12_3", "", "March" })
            T.True(RegionText.Read(none) == null, $"a number nowhere: {none}");
        T.True(Might("1,234", 1234) && Might("1,234", 1.234) && !Might("1,234", 5), "1,234");
        T.True(Might("1 1/2", 1.5) && Might("-2 3/4", -2.75) && Might("$1 1/2", 1.5) && !Might("1 1/2", 2), "a whole number and a fraction");
        T.True(Might("1 1/2", 37257), "which is also the first of January 2002");
        T.True(Might("1/3/2024", 45294) && Might("1/3/2024", 45352) && !Might("1/3/2024", 45353) && !Might("1/3/2024", 45294.5), "1/3/2024");
        T.True(Might("1/3/2024", 45294 - 1462), "in a workbook that counts from 1904");
        T.True(Might("1/3/2024 6:30", 45294.5) && Might("6:30 1/3/2024", 45352) && !Might("1/3/2024 6:30", 45353.5), "a date and a time");
        T.True(Might("2024-03-01", 45352) && !Might("2024-03-01", 45294), "year, month, day");
        T.True(Might("1.3.2024", 45352) && Might("1. 3. 24", 45352) && Might("1/3/24", 45294), "points, and a year of two figures");
        T.True(Might("3 March 2024", 45354) && Might("March 3, 2024", 45354) && Might("3-Mar-24", 45354) && !Might("3 March 2024", 45355), "a month by name");
        T.True(Might("3 mars 2024", 45354) && Might("3. März 2024", 45354) && Might("3 de marzo de 2024", 45354) && Might("2024年3月3日", 45354), "in other languages");
        T.True(Might("March 2024", 45352) && Might("3/2024", 45352) && Might("2024-03", 45352) && !Might("March 2024", 45353), "a month and a year");
        T.True(Might("12-14", 46370) && Might("12-14", 41974) && !Might("12-14", 45000) && !Might("12-14", 3), "12-14");
        T.True(Might("Visit 3", 46025) && !Might("Visit 3", 3) && !Might("Visit 3", 46026), "a word and a number might be the third of a month");
        T.True(Might("6:30", 6.5 / 24) && !Might("6:30", 0.5) && Might("6:30 PM", 18.5 / 24) && Might("18:30", 18.5 / 24) && Might("6 pm", 0.75) && Might("12 am", 0), "times of day");
        T.True(Might("25:00", 25.0 / 24) && Might("6:", 0.25) && Might("6:30:15", (6 * 3600 + 30 * 60 + 15) / 86400.0) && Might("6:30.5", (6 * 60 + 30.5) / 86400), "hours past 24, an hour alone, seconds");
        T.True(Might("1,5E3", 7) && Might("١٢٣", 7), "an exponent after a decimal comma, digits of another script: any number");
        T.True(Same("1/3/2024", "01/03/2024") && Same("1/3/2024", "3 Jan 2024") && Same("1/3/24", "2024-03-01") && !Same("1/3/2024", "2/3/2024"), "two dates");
        T.True(!Same("12-14", "15-17") && !Same("0-4", "5-9") && Same("5-9", "05/09"), "age bands");
        T.True(Same("6:30", "06:30") && !Same("6:30", "7:45") && Same("6:30 PM", "18:30") && !Same("6:30", "1/3/2024"), "two times");
        T.True(Same("1,5", "1,50") && Same("1,234", "1 234") && !Same("1,234", "$7"), "two numbers");

        T.Same(Value.ReadingsSomewhere("1,234", out double one, out double two), 2, "two readings of 1,234");
        T.True(one == 1234 && two == 1.234, $"1234 and 1.234 ({one}, {two})");
        T.Same(Value.ReadingsSomewhere("1.234.567,5", out one, out _), 1, "one reading of 1.234.567,5"); T.Same(one, 1234567.5, "its value");
        T.Same(Value.ReadingsSomewhere("1 234", out one, out _), 1, "a space between thousands"); T.Same(one, 1234.0, "its value");
        T.Same(Value.ReadingsSomewhere("(5 %)", out one, out _), 1, "brackets and a percent sign"); T.Same(one, -0.05, "its value");
        T.Same(Value.ReadingsSomewhere("€ 12,50", out one, out two), 2, "a price"); T.True(one == 1250 && two == 12.5, $"1250 and 12.5 ({one}, {two})");
        foreach (string none in new[] { "12-14", "3/1/2024", "6:30", "apple", "A12", "", "-", "1 March 2024" })
            T.Same(Value.ReadingsSomewhere(none, out _, out _), 0, $"no plain number: {none}");
        T.Same(Value.ReadingsSomewhere("1,5E3", out _, out _), -1, "an exponent is not worked out");

        // The same rules on a range large enough for the kept answers (sums by group, counts by place).
        var large = new Book();
        const int n = 600;
        for (int r = 0; r < n; r++)
        {
            large.S.SetNumber(r, 0, r % 3 == 0 ? 0.1 + 0.2 : r % 3 == 1 ? 0.3 : 0.7);
            large.S.SetNumber(r, 1, 1);
            large.S.SetNumber(r, 3, r % 2 == 0 ? 5 : 6);
            large.S.SetNumber(r, 4, 1);
        }
        large.S.SetText(n, 0, "0.3"); large.S.SetNumber(n, 1, 1);
        large.S.SetText(n, 3, "1,234"); large.S.SetNumber(n, 4, 1);
        large.F("G1", $"=SUMIF(A1:A{n + 1},0.3,B1:B{n + 1})").F("G2", $"=COUNTIF(A1:A{n + 1},0.3)").F("G3", $"=SUMIF(A1:A{n + 1},\"0.3\",B1:B{n + 1})")
             .F("G4", $"=AVERAGEIF(A1:A{n + 1},0.3,B1:B{n + 1})").F("G5", $"=SUMIF(D1:D{n + 1},5,E1:E{n + 1})").F("G6", $"=SUMIF(D1:D{n},5,E1:E{n})")
             .F("G7", $"=COUNTIF(A1:A{n},\"<=0.3\")").F("G8", $"=SUMIF(D1:D{n + 1},1234,E1:E{n + 1})").F("G9", $"=AVERAGEIF(D1:D{n + 1},1.234,E1:E{n + 1})");
        large.Calc();
        large.Number("G1", 401, "0.1+0.2 and the text 0.3 pass a test for 0.3");
        large.Number("G2", 401); large.Number("G3", 401); large.Number("G4", 1); large.Number("G7", 400);
        large.Number("G5", 300, "no reading of the key 1,234 is 5");
        large.Number("G6", 300);
        large.Error("G8", ErrorCode.Unsupported, "a key that a region's rules read as 1234");
        large.Error("G9", ErrorCode.Unsupported, "and another region's as 1.234");

        // Labels and age bands down a long column: counted and added by the kept answers, with no doubt.
        var tall = new Book();
        string[] bands = ["12-14", "15-17", "18+"];
        for (int r = 0; r < n; r++)
        {
            tall.S.SetText(r, 0, "Visit " + (r % 3 + 1));
            tall.S.SetText(r, 1, bands[r % 3]);
            tall.S.SetNumber(r, 2, 2);
            tall.S.SetText(r, 4, "Visit " + (r % 3 + 1));
            tall.S.SetText(r, 5, bands[r % 3]);
        }
        // Column E as A with one number in it that is the third of a month in 2026; column F as B with the same day written another way.
        tall.S.SetNumber(n, 4, 46025);
        tall.S.SetText(n, 5, "14/12");
        tall.S.SetNumber(n, 2, 2);
        tall.F("H1", $"=COUNTIF(A1:A{n},\"Visit 1\")").F("H2", $"=SUMIF(A1:A{n},\"Visit 3\",C1:C{n})").F("H3", $"=COUNTIF(B1:B{n},\"12-14\")")
            .F("H4", $"=SUMIF(B1:B{n},\"12-14\",C1:C{n})").F("H5", $"=AVERAGEIF(B1:B{n},\"18+\",C1:C{n})").F("H6", $"=COUNTIF(B1:B{n},\"<>12-14\")")
            .F("H7", $"=COUNTIF(E1:E{n + 1},\"Visit 1\")").F("H8", $"=COUNTIF(E1:E{n + 1},\"Visit 3\")").F("H9", $"=SUMIF(E1:E{n + 1},\"Visit 3\",C1:C{n + 1})")
            .F("H10", $"=COUNTIF(F1:F{n + 1},\"12-14\")").F("H11", $"=SUMIF(F1:F{n + 1},\"12-14\",C1:C{n + 1})").F("H12", $"=COUNTIF(F1:F{n + 1},\"15-17\")")
            .F("H13", $"=COUNTIF(E1:E{n + 1},46025)").F("H14", $"=COUNTIF(E1:E{n + 1},46027)").F("H15", $"=COUNTIF(F1:F{n + 1},\"14/12\")");
        tall.Calc();
        tall.Number("H1", 200); tall.Number("H2", 400); tall.Number("H3", 200); tall.Number("H4", 400); tall.Number("H5", 2);
        tall.Number("H7", 200, "the number is no first of a month"); tall.Number("H12", 200, "15-17 is the same as no other text there");
        tall.Number("H14", 0, "the fifth of January 2026 is none of the visits there");
        foreach (string cell in new[] { "H1", "H2", "H3", "H4", "H5", "H7", "H12", "H14" }) T.True(tall.Usable(cell), cell + " may be used");
        foreach (string cell in new[] { "H6", "H8", "H9", "H10", "H11", "H13", "H15" })
        {
            tall.Error(cell, ErrorCode.Unsupported, cell);
            T.True(!tall.Usable(cell), cell + " is for viewing only");
        }

        // Twenty thousand different labels, each counted in its own row: the range is looked through once, not once a row.
        var ids = new Book();
        const int many = 20000;
        for (int r = 0; r < many; r++)
        {
            ids.S.SetText(r, 0, "Patient " + (r + 1));
            ids.S.SetText(r, 2, bands[r % 3]);
            ids.S.SetFormula(r, 1, $"=COUNTIF(A$1:A${many},A{r + 1})");
            ids.S.SetFormula(r, 3, $"=COUNTIF(C$1:C${many},C{r + 1})");
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        ids.Calc();
        T.Note($"{2 * many:N0} counts of labels and age bands down {many:N0} rows in {clock.Elapsed.TotalMilliseconds:F0} ms");
        T.True(clock.Elapsed.TotalSeconds < 20 * T.Slower, "counted from kept answers");
        for (int r = 0; r < many; r += 997)
        {
            T.Same(ids.S.GetNumber(r, 1), 1.0, $"B{r + 1}");
            T.True(ids.S.IsUsable(r, 1), $"B{r + 1} may be used");
            T.Same(ids.S.GetNumber(r, 3), (double)(many / 3 + (r % 3 < many % 3 ? 1 : 0)), $"D{r + 1}");
        }
    }

    static void LongChain()
    {
        var b = new Book();
        const int rows = 200_000;
        b.S.SetNumber(0, 0, 1);
        // Placed from the foot upwards, so that the first cell asked for is the last of the chain.
        for (int r = rows - 1; r >= 1; r--) b.S.SetFormula(r, 0, $"=A{r}+1");
        T.Same(b.W.FormulaDefinitionCount, 1, "one formula");
        T.Same(b.Calc(), rows - 1, "cells worked out");
        T.Same(b.S.GetNumber(rows - 1, 0), (double)rows, "the foot of the chain");
        b.S.SetNumber(0, 0, 11);
        T.Same(b.Calc(), rows - 1, "all of it again after the head changes");
        T.Same(b.S.GetNumber(rows - 1, 0), rows + 10.0, "the foot of the chain");
    }

    static void ReaderReply()
    {
        const string json = """
            {"id":"x","name":"Example.xlsx","sheets":[
              {"name":"Trial","rows":4,"columns":4,"hidden":false,"cells":[
                {"col":0,"row":0,"text":"Weight \"kg\"","kind":"text","formula":""},
                {"col":0,"row":1,"text":"70.5","kind":"number","formula":""},
                {"col":0,"row":2,"text":"82","kind":"number","formula":""},
                {"col":1,"row":1,"text":"1950-01-10 00:00:00","kind":"datetime","formula":""},
                {"col":2,"row":1,"text":"152.5","kind":"number","formula":"SUM(A2:A3)"},
                {"col":2,"row":2,"text":"","kind":"blank","formula":"A2*2"},
                {"col":2,"row":3,"text":"#DIV/0!","kind":"error","formula":"A2/0"},
                {"col":3,"row":1,"text":"0.5","kind":"number","formula":"Half*Summary!A1","percent":true},
                {"col":3,"row":2,"text":"high","kind":"text","formula":"IF(A3>80,\"high\",\"low\")"}
              ],"count":9,"formulaCount":5,"arrayMetadata":true},
              {"name":"Summary","rows":1,"columns":1,"cells":[{"col":0,"row":0,"text":"1","kind":"number","formula":""}]}
            ],"calculation":{"mode":"auto","names":[{"name":"Half","formula":"Summary!$A$1/2"}],"tables":[]},"formulaCount":5,"cellCount":10}
            """;
        var report = ReaderJson.Load(Encoding.UTF8.GetBytes(json), FormulaKind.Ordinary);
        var book = report.Workbook;
        var sheet = book.Sheets[0];
        T.Same(report.Cells, 10, "cells"); T.Same(report.Formulas, 5, "formulas"); T.Same(report.SavedResults, 4, "saved results"); T.Same(report.Names, 1, "names");
        T.Same(book.Sheets.Count, 2, "sheets");
        T.Same(sheet.GetValue(0, 0).Text, "Weight \"kg\"", "text with an escape");
        T.Same(sheet.GetValue(1, 0).Number, 70.5, "a number");
        T.Same(sheet.GetValue(1, 1).Number, 18273.0, "a date becomes Excel's day number");
        T.Same(sheet.GetFormula(1, 2), "SUM(A2:A3)", "a formula");
        T.Same(sheet.GetValue(1, 2).Number, 152.5, "its saved result");
        T.True(!sheet.IsUsable(1, 2), "not usable before it is checked");
        T.Same(book.Recalculate(), 1, "only the formula that came without a result is worked out at opening");
        T.Same(sheet.GetValue(2, 2).Number, 141.0, "worked out here");
        T.Same(book.VerifySaved().Count, 0, "differences");
        T.True(sheet.IsUsable(1, 2) && sheet.IsUsable(1, 3) && sheet.IsUsable(2, 3), "confirmed");
        T.Same(sheet.GetValue(3, 2).Error, ErrorCode.Div0, "a saved error");

        sheet.SetNumber(2, 0, 60);
        book.Recalculate();
        var buffer = new ArrayBufferWriter<byte>();
        int written = ReaderJson.WriteChanges(book, buffer);
        using var changes = JsonDocument.Parse(buffer.WrittenMemory);
        var cells = changes.RootElement.GetProperty("cells");
        T.Same(cells.GetArrayLength(), written, "cells written");
        bool sawSum = false, sawText = false;
        foreach (var cell in cells.EnumerateArray())
        {
            int r = cell.GetProperty("r").GetInt32(), c = cell.GetProperty("c").GetInt32();
            if (r == 1 && c == 2) sawSum = cell.GetProperty("n").GetDouble() == 130.5;
            if (r == 2 && c == 3) sawText = cell.GetProperty("t").GetString() == "low";
        }
        T.True(sawSum && sawText, "the changed results are in what the page is sent");

        // The short form: which cells changed, and the values of the part of the sheet that is on screen.
        buffer.ResetWrittenCount();
        int runs = ReaderJson.WriteChangedRuns(book, buffer);
        using var changed = JsonDocument.Parse(buffer.WrittenMemory);
        T.Same(changed.RootElement.GetProperty("runs").GetArrayLength(), runs, "runs written");
        bool sumRun = false;
        foreach (var run in changed.RootElement.GetProperty("runs").EnumerateArray())
            if (run[0].GetInt32() == sheet.Index && run[1].GetInt32() == 2 && run[2].GetInt32() <= 1 && run[3].GetInt32() >= 1) sumRun = true;
        T.True(sumRun, "the run that holds the changed sum");
        buffer.ResetWrittenCount();
        ReaderJson.WriteWindow(sheet, 0, 0, 5, 4, buffer);
        using var window = JsonDocument.Parse(buffer.WrittenMemory);
        var values = window.RootElement.GetProperty("values");
        T.Same(values.GetArrayLength(), 5, "rows of the window");
        T.Same(values[1].GetArrayLength(), 4, "columns of the window");
        T.Same(values[1][2].GetDouble(), 130.5, "a number in the window");
        T.Same(values[2][3].GetString(), "low", "a text in the window");
        T.Same(values[3][2].GetProperty("e").GetString(), "#DIV/0!", "an error in the window");
        T.True(values[4][0].ValueKind == JsonValueKind.Null, "an empty cell in the window");
        for (int r = 0; r < 5; r++)
            for (int c = 0; c < 4; c++)
            {
                var shown = values[r][c];
                Value held = sheet.GetValue(r, c);
                bool same = held.IsEmpty ? shown.ValueKind == JsonValueKind.Null : held.IsNumber ? shown.GetDouble() == held.Number : held.IsText ? shown.GetString() == held.Text
                    : held.IsError ? shown.GetProperty("e").GetString() == Value.ErrorText(held.Error) : shown.GetBoolean() == held.Boolean;
                T.True(same, $"the window at row {r}, column {c}");
            }
        var book2 = new Book();
        book2.Set("A1", 1).Saved("B1", "A1+1", Value.Num(2)).Saved("B2", "A1+2", Value.Num(99));
        book2.W.VerifySaved();
        buffer.ResetWrittenCount();
        ReaderJson.WriteWindow(book2.S, 0, 0, 2, 2, buffer);
        using var marked = JsonDocument.Parse(buffer.WrittenMemory);
        var marks = marked.RootElement.GetProperty("marks");
        T.Same(marks.GetArrayLength(), 1, "one cell is marked");
        T.True(marks[0][0].GetInt32() == 1 && marks[0][1].GetInt32() == 1 && marks[0][2].GetInt32() == 2, "the formula on hold is marked as such");
    }
}
